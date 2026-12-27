using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace NightreignCompanion.App;

internal enum DesktopCommand { ToggleVisibility, Confirm, Back }

/// <summary>Pure, release-latched application-command recognition; never synthesizes game input.</summary>
internal sealed class ControllerCommandMachine
{
    internal const ushort Start = 0x0010, Back = 0x0020, A = 0x1000, B = 0x2000;
    private const ushort Chord = Start | Back;
    private ushort _previous;
    private bool _connected, _latched;
    private TimeSpan? _holdStarted, _lastTime;
    internal static TimeSpan HoldDuration => TimeSpan.FromMilliseconds(600);

    internal ImmutableArray<DesktopCommand> Process(bool connected, ushort buttons, bool editorForeground, TimeSpan now)
    {
        if (now < TimeSpan.Zero || (_lastTime is { } last && now < last))
        { Reset(); return []; }
        _lastTime = now;
        if (!connected) { _connected = false; _previous = 0; _holdStarted = null; _latched = false; return []; }
        if (!_connected)
        {
            // A held button at startup/reconnect is not a new application command.
            _connected = true; _previous = buttons; _latched = (buttons & Chord) != 0; return [];
        }
        var commands = ImmutableArray.CreateBuilder<DesktopCommand>();
        if ((buttons & Chord) == Chord)
        {
            if (!_latched)
            {
                _holdStarted ??= now;
                if (now - _holdStarted.Value >= HoldDuration)
                { commands.Add(DesktopCommand.ToggleVisibility); _latched = true; _holdStarted = null; }
            }
        }
        else
        {
            _holdStarted = null;
            if ((buttons & Chord) == 0) _latched = false;
            if (editorForeground)
            {
                if ((buttons & B) != 0 && (_previous & B) == 0) commands.Add(DesktopCommand.Back);
                else if ((buttons & A) != 0 && (_previous & A) == 0) commands.Add(DesktopCommand.Confirm);
            }
        }
        _previous = buttons;
        return commands.ToImmutable();
    }

    internal void Reset() { _connected = false; _previous = 0; _latched = false; _holdStarted = null; _lastTime = null; }
}

/// <summary>Optional read-only polling. Official API: https://learn.microsoft.com/windows/win32/api/xinput/nf-xinput-xinputgetstate .</summary>
internal sealed partial class XInputInputObserver : IDisposable
{
    private readonly DispatcherTimer _timer;
    private readonly ControllerCommandMachine _machine = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Func<bool> _editorForeground;
    private readonly Action<DesktopCommand> _command;
    private bool _legacy, _disposed;
    private uint? _selected;
    internal string Status { get; private set; } = "手柄观察已开启 · 等待 XInput 手柄";
    internal event EventHandler? StatusChanged;
    internal bool IsPolling => _timer.IsEnabled;

    internal XInputInputObserver(Dispatcher dispatcher, Func<bool> editorForeground, Action<DesktopCommand> command)
    {
        _editorForeground = editorForeground; _command = command;
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Background, Poll, dispatcher);
        _timer.Start();
    }

    private void Poll(object? sender, EventArgs args)
    {
        if (_disposed) return;
        try
        {
            uint selected = _selected ?? 0; XInputState state = default; var found = false;
            if (_selected.HasValue && Read(selected, out state) == 0) found = true;
            else
            {
                // Reset the latch when the physical controller identity changes.
                if (_selected.HasValue) { _machine.Reset(); _selected = null; }
                for (uint index = 0; index < 4; index++)
                    if (Read(index, out state) == 0) { selected = index; found = true; break; }
            }
            _selected = found ? selected : null;
            SetStatus(found ? $"手柄 {selected + 1} · Back + Start 按住 600 ms 显隐 · A/B 仅编辑器前台生效" : "手柄未连接 · 仍可用任务栏、托盘或快捷键恢复");
            foreach (var command in _machine.Process(found, found ? state.Gamepad.Buttons : (ushort)0, _editorForeground(), _clock.Elapsed)) _command(command);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        { _timer.Stop(); _machine.Reset(); SetStatus("XInput 不可用 · 请使用任务栏、托盘或快捷键"); }
    }

    private uint Read(uint index, out XInputState state)
    {
        if (_legacy) return XInputGetStateLegacy(index, out state);
        try { return XInputGetState(index, out state); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        { _legacy = true; return XInputGetStateLegacy(index, out state); }
    }
    private void SetStatus(string value) { if (Status == value) return; Status = value; StatusChanged?.Invoke(this, EventArgs.Empty); }
    public void Dispose()
    { if (_disposed) return; _disposed = true; _timer.Stop(); _timer.Tick -= Poll; _machine.Reset(); _clock.Stop(); }

    [StructLayout(LayoutKind.Sequential)]
    private struct XInputGamepad { internal ushort Buttons; internal byte LeftTrigger, RightTrigger; internal short LeftX, LeftY, RightX, RightY; }
    [StructLayout(LayoutKind.Sequential)]
    private struct XInputState { internal uint PacketNumber; internal XInputGamepad Gamepad; }
    [LibraryImport("xinput1_4.dll", EntryPoint = "XInputGetState")]
    private static partial uint XInputGetState(uint index, out XInputState state);
    [LibraryImport("xinput9_1_0.dll", EntryPoint = "XInputGetState")]
    private static partial uint XInputGetStateLegacy(uint index, out XInputState state);
}
