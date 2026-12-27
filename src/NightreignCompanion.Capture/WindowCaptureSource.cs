using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using NightreignCompanion.Vision;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;

namespace NightreignCompanion.Capture;

public sealed record CaptureDiagnostics(long Callbacks, long PollAttempts, long PolledFrames, long BusyCallbacks, long RejectedSourceCallbacks, long EmptyPoolReads,
    long GeometryRejections, long ThrottledFrames, long StaleNativeFrames, long CopiedFrames, int LastContentWidth, int LastContentHeight, double LastNativeAgeMilliseconds, string Stage);

/// <summary>Captures only a caller-selected HWND. Keeps one immutable client-area snapshot.</summary>
public sealed class WindowCaptureSource : IDisposable
{
    private readonly object _sync = new();
    private readonly object _lifecycle = new();
    private Direct3DInterop? _graphics;
    private GraphicsCaptureItem? _item;
    private Direct3D11CaptureFramePool? _pool;
    private GraphicsCaptureSession? _session;
    private Timer? _watchdog;
    private PixelFrame? _latest;
    private CaptureIdentity? _target;
    private PhysicalRect? _clientBounds;
    private string? _lastFault;
    private nint _hwnd;
    private long _generation;
    private long _revision;
    private SizeInt32 _poolSize;
    private int _busy;
    private long _lastCopyTimestamp;
    private int _copyIntervalMs = 250;
    // The caller may opt into a slower cadence on a recognized idle screen.
    // Geometry, source lifetime and freshness checks still run on incoming frames.
    public int CopyIntervalMs { get { lock (_sync) return _copyIntervalMs; } }
    public void SetIdle(bool idle) { lock (_sync) _copyIntervalMs = idle ? 700 : 250; }
    private bool _disposed;
    private long _callbacks, _busyCallbacks, _rejectedSourceCallbacks, _emptyPoolReads, _geometryRejections, _throttledFrames, _copiedFrames;
    private long _pollAttempts, _polledFrames, _staleNativeFrames, _lastNativeFrameTicks;
    private double _lastNativeAgeMilliseconds;
    private int _lastContentWidth, _lastContentHeight;
    private string _stage = "Disconnected";

    public bool IsRunning { get { lock (_sync) return _session is not null; } }
    public CaptureIdentity? CurrentTarget { get { lock (_sync) return _target; } }
    public PhysicalRect? ClientBounds { get { lock (_sync) return _clientBounds; } }
    public string? LastFault { get { lock (_sync) return _lastFault; } }
    public CaptureDiagnostics Diagnostics
    {
        get
        {
            lock (_sync) return new(Interlocked.Read(ref _callbacks), Interlocked.Read(ref _pollAttempts), _polledFrames, Interlocked.Read(ref _busyCallbacks), _rejectedSourceCallbacks,
                _emptyPoolReads, _geometryRejections, _throttledFrames, _staleNativeFrames, _copiedFrames, _lastContentWidth, _lastContentHeight, _lastNativeAgeMilliseconds, _stage);
        }
    }
    public static bool IsSupported => GraphicsCaptureSession.IsSupported();

    public Task StartAsync(nint hwnd)
    {
        lock (_lifecycle)
        {
            Stop();
            try
            {
              lock (_sync)
              {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _lastFault = null;
                _callbacks = 0; _busyCallbacks = 0; _rejectedSourceCallbacks = 0; _emptyPoolReads = 0;
                _geometryRejections = 0; _throttledFrames = 0; _copiedFrames = 0; _lastContentWidth = 0; _lastContentHeight = 0;
                _pollAttempts = 0; _polledFrames = 0; _staleNativeFrames = 0; _lastNativeFrameTicks = 0; _lastNativeAgeMilliseconds = 0;
                _stage = "Starting";
                if (!GraphicsCaptureSession.IsSupported()) throw new InvalidOperationException("当前 Windows 或显示设备不支持窗口捕获。");
                if (!WindowCatalog.TryGetWindow(hwnd, out var selected)) throw new InvalidOperationException("所选窗口已关闭、最小化或没有可捕获的客户端区域。");
                _hwnd = hwnd;
                _target = new CaptureIdentity(hwnd.ToString("X"), selected!.Title, selected.ProcessId, selected.ClientBounds.Width, selected.ClientBounds.Height, ++_generation);
                _clientBounds = selected.ClientBounds;
                _graphics = new Direct3DInterop();
                _item = Direct3DInterop.CreateForWindow(hwnd);
                _poolSize = _item.Size;
                if (_poolSize.Width <= 0 || _poolSize.Height <= 0) throw new InvalidOperationException("所选窗口当前没有有效画面。");
                _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_graphics.Device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _poolSize);
                _pool.FrameArrived += FrameArrived;
                _item.Closed += ItemClosed;
                _session = _pool.CreateCaptureSession(_item);
                _session.IsCursorCaptureEnabled = false;
                _session.StartCapture();
                _lastCopyTimestamp = 0;
                _copyIntervalMs = 250;
                _watchdog = new Timer(CheckWindow, null, 250, 250);
                _stage = "Waiting for WGC frame";
                return Task.CompletedTask;
              }
            }
            catch (Exception ex)
            {
                CaptureResources resources;
                lock (_sync)
                {
                    resources = DetachCore();
                    _lastFault = "未能连接所选窗口。" + ex.Message;
                }
                ReleaseResources(resources);
                return Task.FromException(new InvalidOperationException(_lastFault, ex));
            }
        }
    }

    public bool TryGetLatestFrame([NotNullWhen(true)] out PixelFrame? frame)
    {
        lock (_sync)
        {
            frame = null;
            if (_session is null || _target is null || _latest is null) return false;
            if (!NativeWindows.IsWindow(_hwnd) || NativeWindows.IsIconic(_hwnd) || !NativeWindows.IsWindowVisible(_hwnd))
            {
                FailAndRelease("捕获窗口已关闭、隐藏或最小化，请重新连接。");
                return false;
            }
            if (DateTimeOffset.UtcNow - _latest.CapturedAt > TimeSpan.FromSeconds(2)) return false;
            frame = _latest;
            return true;
        }
    }

    public void Stop()
    {
        lock (_lifecycle)
        {
            CaptureResources resources;
            lock (_sync) resources = DetachCore();
            ReleaseResources(resources);
        }
    }

    private void FrameArrived(Direct3D11CaptureFramePool sender, object args)
    {
        Interlocked.Increment(ref _callbacks);
        ProcessFrames(sender, false);
    }

    private void ProcessFrames(Direct3D11CaptureFramePool sender, bool polling)
    {
        if (polling) Interlocked.Increment(ref _pollAttempts);
        if (Interlocked.Exchange(ref _busy, 1) != 0) { Interlocked.Increment(ref _busyCallbacks); return; }
        try
        {
            lock (_sync)
            {
                if (!ReferenceEquals(sender, _pool) || _session is null || _graphics is null || _target is null)
                { _rejectedSourceCallbacks++; _stage = "Callback source rejected"; return; }
                Direct3D11CaptureFrame? frame = null;
                for (var drain = 0; drain < 8; drain++)
                {
                    var next = sender.TryGetNextFrame();
                    if (next is null) break;
                    frame?.Dispose();
                    frame = next;
                }
                if (frame is null) { _emptyPoolReads++; _stage = "Frame pool was empty"; return; }
                try
                {
                    if (!WindowCatalog.TryGetGeometry(_hwnd, out var geometry))
                    {
                        FailAndRelease("捕获窗口已关闭、隐藏或最小化，请重新连接。");
                        return;
                    }
                    var size = frame.ContentSize;
                    _lastContentWidth = size.Width; _lastContentHeight = size.Height;
                    if (size.Width <= 0 || size.Height <= 0) { _latest = null; return; }
                    if (size.Width != _poolSize.Width || size.Height != _poolSize.Height)
                    {
                        _latest = null;
                        _stage = "Recreating resized frame pool";
                        _poolSize = size;
                        _target = _target with { ClientWidth = geometry!.ClientBounds.Width, ClientHeight = geometry.ClientBounds.Height, Generation = ++_generation };
                        _clientBounds = geometry.ClientBounds;
                        frame.Dispose(); frame = null;
                        sender.Recreate(_graphics.Device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
                        return;
                    }
                    var client = geometry!.ClientBounds;
                    _clientBounds = client;
                    if (_target.ClientWidth != client.Width || _target.ClientHeight != client.Height)
                        _target = _target with { ClientWidth = client.Width, ClientHeight = client.Height, Generation = ++_generation };
                    if (!TryClientCrop(geometry, size.Width, size.Height, out var crop))
                    {
                        _latest = null;
                        _geometryRejections++; _stage = "Client geometry mismatch";
                        _lastFault = "画面尺寸与窗口客户端边界未对应，已隐藏依赖画面的建议。请停止调整窗口后重连。";
                        return;
                    }
                    var now = Stopwatch.GetTimestamp();
                    if (_lastCopyTimestamp != 0 && Stopwatch.GetElapsedTime(_lastCopyTimestamp, now) < TimeSpan.FromMilliseconds(_copyIntervalMs))
                    { _throttledFrames++; _stage = "Readback throttled"; return; }
                    var nativeTime = frame.SystemRelativeTime;
                    var nativeAge = (double)now / Stopwatch.Frequency - nativeTime.TotalSeconds;
                    _lastNativeAgeMilliseconds = nativeAge * 1000;
                    if (nativeTime.Ticks <= _lastNativeFrameTicks || nativeAge is < -.05 or > 2)
                    {
                        _staleNativeFrames++; _stage = "Stale compositor frame withheld";
                        _latest = null;
                        return;
                    }
                    _lastNativeFrameTicks = nativeTime.Ticks;
                    _lastCopyTimestamp = now;
                    var renderedAt = DateTimeOffset.UtcNow - TimeSpan.FromSeconds(Math.Max(0, nativeAge));
                    _stage = "D3D staging copy";
                    using var surface = frame.Surface;
                    var pixels = _graphics.CopyClient(surface, size.Width, size.Height, crop);
                    _latest = new PixelFrame(crop.Width, crop.Height, checked(crop.Width * 4), pixels, ++_revision, renderedAt, _target);
                    _copiedFrames++; _stage = "Snapshot published";
                    if (polling) _polledFrames++;
                    _lastFault = null;
                }
                finally { frame?.Dispose(); }
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or ArgumentException or OverflowException)
        {
            lock (_sync) FailAndRelease("窗口捕获中断。" + ex.Message);
        }
        finally { Volatile.Write(ref _busy, 0); }
    }

    private static bool TryClientCrop(WindowGeometry geometry, int width, int height, out PhysicalRect crop)
    {
        var client = geometry.ClientBounds;
        if (client.Width == width && client.Height == height)
        {
            crop = new PhysicalRect(0, 0, width, height);
            return true;
        }
        foreach (var frame in new[] { geometry.FrameBounds, geometry.WindowBounds })
        {
            if (frame.Width != width || frame.Height != height) continue;
            var x = client.X - frame.X; var y = client.Y - frame.Y;
            if (x < 0 || y < 0 || x + client.Width > width || y + client.Height > height) continue;
            crop = new PhysicalRect(x, y, client.Width, client.Height);
            return true;
        }
        crop = default;
        return false;
    }

    private void ItemClosed(GraphicsCaptureItem sender, object args)
    {
        lock (_sync)
        {
            if (ReferenceEquals(sender, _item)) FailAndRelease("所选窗口已关闭，请重新连接。");
        }
    }

    private void CheckWindow(object? state)
    {
        Direct3D11CaptureFramePool? pool;
        lock (_sync)
        {
            if (_session is null || _target is null) return;
            _ = NativeWindows.GetWindowThreadProcessId(_hwnd, out var pid);
            if (!NativeWindows.IsWindow(_hwnd) || NativeWindows.IsIconic(_hwnd) || !NativeWindows.IsWindowVisible(_hwnd) || pid != _target.ProcessId)
            {
                FailAndRelease("所选窗口不可用，已停止捕获并清除旧画面。请重新连接。");
                return;
            }
            if (WindowCatalog.TryGetGeometry(_hwnd, out var geometry))
            {
                _clientBounds = geometry.ClientBounds;
                if (_target.ClientWidth != geometry.ClientBounds.Width || _target.ClientHeight != geometry.ClientBounds.Height)
                {
                    _latest = null;
                    _target = _target with { ClientWidth = geometry.ClientBounds.Width, ClientHeight = geometry.ClientBounds.Height, Generation = ++_generation };
                }
            }
            pool = _pool;
        }
        if (pool is not null) ProcessFrames(pool, true);
    }

    private void FailAndRelease(string message)
    {
        _latest = null;
        _lastFault = message;
        _stage = "Capture fault";
        var failedGeneration = _target?.Generation;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            lock (_lifecycle)
            {
                CaptureResources? resources = null;
                lock (_sync)
                {
                    if (failedGeneration == _target?.Generation)
                    {
                        resources = DetachCore();
                        _lastFault = message;
                    }
                }
                if (resources is not null) ReleaseResources(resources);
            }
        });
    }

    private sealed record CaptureResources(GraphicsCaptureSession? Session, Direct3D11CaptureFramePool? Pool, GraphicsCaptureItem? Item, Direct3DInterop? Graphics, Timer? Watchdog);

    private CaptureResources DetachCore()
    {
        var resources = new CaptureResources(_session, _pool, _item, _graphics, _watchdog);
        _session = null; _pool = null; _item = null; _graphics = null; _watchdog = null;
        _latest = null; _target = null; _clientBounds = null; _hwnd = 0;
        ++_generation;
        _stage = "Disconnected";
        return resources;
    }

    private void ReleaseResources(CaptureResources resources)
    {
        // Closing a frame pool may wait for its callbacks. Never hold _sync here.
        void Release(Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is COMException or InvalidOperationException or ObjectDisposedException) { }
        }
        Release(() => resources.Watchdog?.Dispose());
        if (resources.Pool is not null) Release(() => resources.Pool.FrameArrived -= FrameArrived);
        if (resources.Item is not null) Release(() => resources.Item.Closed -= ItemClosed);
        Release(() => resources.Session?.Dispose());
        Release(() => resources.Pool?.Dispose());
        Release(() => resources.Graphics?.Dispose());
    }

    public void Dispose()
    {
        lock (_lifecycle)
        {
            CaptureResources resources;
            lock (_sync)
            {
                if (_disposed) return;
                _disposed = true;
                resources = DetachCore();
            }
            ReleaseResources(resources);
        }
    }
}
