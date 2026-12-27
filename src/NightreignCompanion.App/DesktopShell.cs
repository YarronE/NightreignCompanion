using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace NightreignCompanion.App;

internal readonly record struct DesktopShortcut(ModifierKeys Modifiers, Key Key)
{
    internal static DesktopShortcut Parse(string text)
    {
        if (!TryParse(text, out var shortcut)) throw new ArgumentException("快捷键需要 Ctrl、Alt 或 Win，以及一个字母、数字或功能键。", nameof(text));
        return shortcut;
    }
    internal static bool TryParse(string? text, out DesktopShortcut shortcut)
    {
        shortcut = default; if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var modifiers = ModifierKeys.None; Key key = Key.None;
        foreach (var part in parts)
        {
            var modifier = part.ToUpperInvariant() switch { "CTRL" or "CONTROL" => ModifierKeys.Control, "ALT" => ModifierKeys.Alt, "SHIFT" => ModifierKeys.Shift, "WIN" or "WINDOWS" => ModifierKeys.Windows, _ => ModifierKeys.None };
            if (modifier != ModifierKeys.None) { if ((modifiers & modifier) != 0) return false; modifiers |= modifier; }
            else if (key != Key.None || !Enum.TryParse(part, true, out key) || !Enum.IsDefined(key)) return false;
        }
        if ((modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) == 0
            || !((key >= Key.A && key <= Key.Z) || (key >= Key.D0 && key <= Key.D9) || (key >= Key.F1 && key <= Key.F24))) return false;
        shortcut = new(modifiers, key); return true;
    }
    internal bool IsValid => TryParse(ToString(), out var parsed) && parsed == this;
    public override string ToString() => string.Join("+", new[] {
        Modifiers.HasFlag(ModifierKeys.Control) ? "Ctrl" : null, Modifiers.HasFlag(ModifierKeys.Alt) ? "Alt" : null,
        Modifiers.HasFlag(ModifierKeys.Shift) ? "Shift" : null, Modifiers.HasFlag(ModifierKeys.Windows) ? "Win" : null, Key.ToString() }.Where(value => value is not null));
}

internal sealed record DesktopShellOptions
{
    public bool EnableGlobalHotkeys { get; init; } = true;
    public bool EnableTray { get; init; } = true;
    public bool EnableController { get; init; }
    public DesktopShortcut ToggleShortcut { get; init; } = DesktopShortcut.Parse("Ctrl+Alt+N");
    public DesktopShortcut EditShortcut { get; init; } = DesktopShortcut.Parse("Ctrl+Alt+E");
    internal void Validate()
    {
        if (!ToggleShortcut.IsValid || !EditShortcut.IsValid || ToggleShortcut == EditShortcut)
            throw new ArgumentException("显隐和编辑快捷键须有效且不同。请使用设置按钮重新配置。");
    }
}

/// <summary>One process-wide recoverable desktop service. It observes input and controls only companion windows.</summary>
internal sealed class DesktopShell : IDisposable
{
    private const int ToggleId = 0x4E11, EditId = 0x4E12, TrayCallback = 0x8000 + 71;
    private static DesktopShell? _lease;
    private readonly Window _owner;
    private readonly Action _recover, _edit, _hide;
    private readonly Action? _toggle;
    private readonly HwndSource _source;
    private readonly nint _handle;
    private readonly uint _taskbarCreated;
    private DesktopShellOptions _options;
    private XInputInputObserver? _controller;
    private bool _toggleRegistered, _editRegistered, _trayAdded, _disposed;
    private string _hotkeyStatus = "", _trayStatus = "", _actionStatus = "";
    internal string Status { get; private set; } = "";
    internal bool IsDisposed => _disposed;
    internal bool HasTray => _trayAdded;
    internal bool ControllerPolling => _controller?.IsPolling == true;
    internal bool ToggleRegistered => _toggleRegistered;
    internal bool EditRegistered => _editRegistered;
    internal event EventHandler? StatusChanged;
    internal event EventHandler? ConfirmRequested;

    internal DesktopShell(Window owner, Action recover, Action edit, Action hide, DesktopShellOptions? options = null, Action? toggle = null)
    {
        ArgumentNullException.ThrowIfNull(owner); ArgumentNullException.ThrowIfNull(recover); ArgumentNullException.ThrowIfNull(edit); ArgumentNullException.ThrowIfNull(hide);
        owner.Dispatcher.VerifyAccess();
        if (_lease is { IsDisposed: false }) throw new InvalidOperationException("桌面控制已由另一个工作区持有；请从现有工作区恢复。");
        _options = options ?? new(); _options.Validate();
        _owner = owner; _recover = recover; _edit = edit; _hide = hide; _toggle = toggle;
        _handle = new WindowInteropHelper(owner).EnsureHandle();
        _source = HwndSource.FromHwnd(_handle) ?? throw new InvalidOperationException("无法建立桌面命令窗口。");
        _taskbarCreated = DesktopNative.RegisterWindowMessage("TaskbarCreated");
        _source.AddHook(Hook); _owner.Closed += OwnerClosed; _owner.PreviewKeyDown += OwnerKeyDown;
        _lease = this;
        ApplyOptions(_options);
    }

    internal void ApplyOptions(DesktopShellOptions options)
    {
        _owner.Dispatcher.VerifyAccess(); ObjectDisposedException.ThrowIf(_disposed, this); options.Validate();
        ReleaseHotkeys(); _controller?.Dispose(); _controller = null; _options = options;
        if (options.EnableGlobalHotkeys)
        {
            _toggleRegistered = DesktopNative.RegisterHotKey(_handle, ToggleId, (uint)options.ToggleShortcut.Modifiers | 0x4000, (uint)KeyInterop.VirtualKeyFromKey(options.ToggleShortcut.Key));
            var toggleError = _toggleRegistered ? 0 : Marshal.GetLastPInvokeError();
            _editRegistered = DesktopNative.RegisterHotKey(_handle, EditId, (uint)options.EditShortcut.Modifiers | 0x4000, (uint)KeyInterop.VirtualKeyFromKey(options.EditShortcut.Key));
            var editError = _editRegistered ? 0 : Marshal.GetLastPInvokeError();
            _hotkeyStatus = (_toggleRegistered ? options.ToggleShortcut + " 显隐" : options.ToggleShortcut + $" 注册失败（{toggleError}）") + " · "
                + (_editRegistered ? options.EditShortcut + " 编辑" : options.EditShortcut + $" 注册失败（{editError}）");
        }
        else _hotkeyStatus = "全局快捷键已关闭";
        if (options.EnableTray) AddTray(); else { RemoveTray(); _trayStatus = "托盘已关闭 · 可从任务栏恢复"; }
        if (options.EnableController)
        {
            _controller = new(_owner.Dispatcher, EditorOwnsForeground, DispatchCommand);
            _controller.StatusChanged += ControllerStatusChanged;
        }
        RefreshStatus();
    }

    private bool EditorOwnsForeground() => _owner.IsVisible && _owner.IsActive && DesktopNative.GetForegroundWindow() == _handle;
    private void OwnerKeyDown(object sender, KeyEventArgs args)
    { if (args.Key == Key.Escape && EditorOwnsForeground()) { HideSafely(); args.Handled = true; } }
    private void ControllerStatusChanged(object? sender, EventArgs args) => RefreshStatus();
    internal void DispatchCommand(DesktopCommand command)
    {
        if (_disposed) return;
        switch (command)
        {
            case DesktopCommand.ToggleVisibility: if (_toggle is not null) Execute(_toggle); else if (_owner.IsVisible && _owner.WindowState != WindowState.Minimized) HideSafely(); else Execute(_recover); break;
            case DesktopCommand.Confirm: if (EditorOwnsForeground()) Execute(() => ConfirmRequested?.Invoke(this, EventArgs.Empty)); break;
            case DesktopCommand.Back: if (EditorOwnsForeground()) HideSafely(); break;
        }
    }
    private void HideSafely()
    {
        if (_trayAdded || _toggleRegistered || _editRegistered) { Execute(_hide); return; }
        _owner.ShowInTaskbar = true; if (!_owner.IsVisible) _owner.Show(); _owner.WindowState = WindowState.Minimized;
        _actionStatus = "恢复快捷键和托盘不可用，已最小化到任务栏。"; RefreshStatus();
    }
    private void Execute(Action action)
    { try { action(); _actionStatus = ""; } catch (Exception ex) { _actionStatus = "操作未完成：" + ex.Message; } RefreshStatus(); }
    private nint Hook(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (_disposed) return 0;
        if ((uint)message == _taskbarCreated && _taskbarCreated != 0 && _options.EnableTray) { _trayAdded = false; AddTray(); RefreshStatus(); }
        if (message == 0x0312)
        {
            if ((int)wParam == ToggleId) { DispatchCommand(DesktopCommand.ToggleVisibility); handled = true; }
            if ((int)wParam == EditId) { Execute(_edit); handled = true; }
        }
        if (message == TrayCallback)
        {
            if ((int)lParam is 0x0202 or 0x0203) Execute(_recover);
            if ((int)lParam is 0x0205 or 0x007B) TrayMenu();
            handled = true;
        }
        return 0;
    }
    private void AddTray()
    {
        if (_trayAdded) return;
        var data = TrayData(); _trayAdded = DesktopNative.ShellNotifyIcon(0, ref data);
        _trayStatus = _trayAdded ? "托盘可恢复窗口" : "托盘创建失败 · 请保留任务栏窗口";
    }
    private DesktopNative.NotifyIconData TrayData() => new()
    {
        Size = (uint)Marshal.SizeOf<DesktopNative.NotifyIconData>(), Window = _handle, Id = 1, Flags = 1 | 2 | 4,
        CallbackMessage = TrayCallback, Icon = DesktopNative.LoadIcon(0, new nint(32512)), Tip = "NightreignCompanion · 显示、编辑或退出", Info = "", InfoTitle = ""
    };
    private void RemoveTray() { if (!_trayAdded) return; var data = TrayData(); _ = DesktopNative.ShellNotifyIcon(2, ref data); _trayAdded = false; }
    private void TrayMenu()
    {
        var menu = DesktopNative.CreatePopupMenu(); if (menu == 0) { _actionStatus = "托盘菜单不可用，请从任务栏恢复。"; RefreshStatus(); return; }
        try
        {
            _ = DesktopNative.AppendMenu(menu, 0, 1, "显示工作区"); _ = DesktopNative.AppendMenu(menu, 0, 2, "进入编辑");
            if (_toggle is not null) _ = DesktopNative.AppendMenu(menu, 0, 5, "显示/隐藏助手");
            _ = DesktopNative.AppendMenu(menu, 0, 3, "隐藏窗口"); _ = DesktopNative.AppendMenu(menu, 0x0800, 0, ""); _ = DesktopNative.AppendMenu(menu, 0, 4, "退出辅助工具");
            _ = DesktopNative.GetCursorPos(out var cursor); _ = DesktopNative.SetForegroundWindow(_handle);
            var selected = DesktopNative.TrackPopupMenu(menu, 0x0100 | 0x0002, cursor.X, cursor.Y, 0, _handle, 0);
            _ = DesktopNative.PostMessage(_handle, 0, 0, 0);
            if (selected == 1) Execute(_recover); else if (selected == 2) Execute(_edit); else if (selected == 3) HideSafely(); else if (selected == 4) Execute(_owner.Close); else if (selected == 5 && _toggle is not null) Execute(_toggle);
        }
        finally { _ = DesktopNative.DestroyMenu(menu); }
    }
    private void RefreshStatus()
    {
        var value = string.Join(" · ", new[] { _hotkeyStatus, _trayStatus, _controller?.Status ?? "手柄观察已关闭", _actionStatus }.Where(part => !string.IsNullOrEmpty(part)));
        if (Status == value) return; Status = value; StatusChanged?.Invoke(this, EventArgs.Empty);
    }
    private void ReleaseHotkeys()
    { if (_toggleRegistered) _ = DesktopNative.UnregisterHotKey(_handle, ToggleId); if (_editRegistered) _ = DesktopNative.UnregisterHotKey(_handle, EditId); _toggleRegistered = false; _editRegistered = false; }
    private void OwnerClosed(object? sender, EventArgs args) => Dispose();
    public void Dispose()
    {
        if (_disposed) return; _owner.Dispatcher.VerifyAccess(); _disposed = true;
        _controller?.Dispose(); _controller = null; ReleaseHotkeys(); RemoveTray();
        _source.RemoveHook(Hook); _owner.Closed -= OwnerClosed; _owner.PreviewKeyDown -= OwnerKeyDown;
        if (ReferenceEquals(_lease, this)) _lease = null;
        Status = "桌面控制已停止 · 快捷键、托盘和手柄轮询已释放"; StatusChanged?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>Official APIs: https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-registerhotkey
/// and https://learn.microsoft.com/windows/win32/api/shellapi/nf-shellapi-shell_notifyiconw . All handles belong to this companion.</summary>
internal static partial class DesktopNative
{
    [StructLayout(LayoutKind.Sequential)] internal struct Point { internal int X, Y; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct NotifyIconData
    {
        internal uint Size; internal nint Window; internal uint Id, Flags, CallbackMessage; internal nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Tip;
        internal uint State, StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] internal string Info;
        internal uint TimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] internal string InfoTitle;
        internal uint InfoFlags; internal Guid Guid; internal nint BalloonIcon;
    }
    [LibraryImport("user32.dll", SetLastError = true)] [return: MarshalAs(UnmanagedType.Bool)] internal static partial bool RegisterHotKey(nint window, int id, uint modifiers, uint key);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static partial bool UnregisterHotKey(nint window, int id);
    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)] internal static extern bool ShellNotifyIcon(uint message, ref NotifyIconData data);
    [LibraryImport("user32.dll", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)] internal static partial uint RegisterWindowMessage(string message);
    [LibraryImport("user32.dll", EntryPoint = "LoadIconW")] internal static partial nint LoadIcon(nint instance, nint name);
    [LibraryImport("user32.dll")] internal static partial nint GetForegroundWindow();
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static partial bool SetForegroundWindow(nint window);
    [LibraryImport("user32.dll")] internal static partial nint CreatePopupMenu();
    [LibraryImport("user32.dll", EntryPoint = "AppendMenuW", StringMarshalling = StringMarshalling.Utf16)] [return: MarshalAs(UnmanagedType.Bool)] internal static partial bool AppendMenu(nint menu, uint flags, nuint id, string text);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static partial bool GetCursorPos(out Point point);
    [LibraryImport("user32.dll", EntryPoint = "TrackPopupMenu")] internal static partial uint TrackPopupMenu(nint menu, uint flags, int x, int y, int reserved, nint owner, nint rect);
    [LibraryImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] internal static partial bool DestroyMenu(nint menu);
    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")] [return: MarshalAs(UnmanagedType.Bool)] internal static partial bool PostMessage(nint window, uint message, nint wParam, nint lParam);
}
