using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using NightreignCompanion.App;

namespace NightreignCompanion.Desktop.Checks;

internal static class Program
{
    private static readonly List<string> Results = [];
    private static int _exitCode = 1;
    [STAThread]
    private static int Main()
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false);
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try { PureChecks(); await OwnWindowChecks(); _exitCode = 0; }
            catch (Exception ex) { Results.Add("FAIL " + ex); }
            finally
            {
                foreach (var window in app.Windows.Cast<Window>().ToArray()) window.Close();
                Results.Add("INFO Real game/controller focus, physical input and display trials remain untested.");
                Results.Add("RESULT " + (_exitCode == 0 ? "PASS" : "FAIL"));
                var folder = Path.Combine(FindRoot(), "local", "validation"); Directory.CreateDirectory(folder);
                File.WriteAllLines(Path.Combine(folder, "desktop-checks.txt"), Results);
                foreach (var line in Results) Console.WriteLine(line);
                app.Shutdown(_exitCode);
            }
        };
        app.Run(); return _exitCode;
    }
    private static void Check(bool value, string name) { if (!value) throw new InvalidOperationException(name); Results.Add("PASS " + name); }
    private static TimeSpan Ms(double value) => TimeSpan.FromMilliseconds(value);
    private static void PureChecks()
    {
        Check(DesktopShortcut.TryParse("Ctrl+Alt+N", out var toggle) && toggle.ToString() == "Ctrl+Alt+N", "Configured keyboard shortcut parses and round-trips.");
        Check(DesktopShortcut.TryParse("CTRL + SHIFT + F23", out var shifted) && shifted.IsValid, "Explicit alternate modifier/function-key shortcut is supported.");
        Check(!DesktopShortcut.TryParse("N", out _) && !DesktopShortcut.TryParse("Shift+N", out _) && !DesktopShortcut.TryParse("Ctrl+Ctrl+N", out _) && !DesktopShortcut.TryParse("Ctrl+Alt+LeftCtrl", out _), "Bare gameplay keys, duplicate modifiers and modifier-only bindings are rejected.");
        var duplicateRejected = false;
        try { new DesktopShellOptions { ToggleShortcut = toggle, EditShortcut = toggle }.Validate(); } catch (ArgumentException) { duplicateRejected = true; }
        Check(duplicateRejected, "Conflicting application command bindings fail validation before native registration.");
        var machine = new ControllerCommandMachine();
        const ushort chord = ControllerCommandMachine.Back | ControllerCommandMachine.Start;
        Check(machine.Process(true, 0, false, Ms(0)).IsEmpty, "Initial connected released state does not issue a command.");
        Check(machine.Process(true, chord, false, Ms(10)).IsEmpty && machine.Process(true, chord, false, Ms(609)).IsEmpty, "A held chord shorter than 600 ms stays silent.");
        Check(machine.Process(true, chord, false, Ms(610)).SequenceEqual([DesktopCommand.ToggleVisibility]), "A continuous 600 ms Back+Start chord issues one application visibility command.");
        Check(machine.Process(true, chord, false, Ms(5000)).IsEmpty, "Holding a latched chord cannot repeatedly toggle the workspace.");
        machine.Process(true, ControllerCommandMachine.Back, false, Ms(5010));
        Check(machine.Process(true, chord, false, Ms(5700)).IsEmpty && machine.Process(true, chord, false, Ms(6500)).IsEmpty, "Partial chord release does not rearm the toggle.");
        machine.Process(true, 0, false, Ms(6600)); machine.Process(true, chord, false, Ms(6610));
        Check(machine.Process(true, chord, false, Ms(7210)).SequenceEqual([DesktopCommand.ToggleVisibility]), "Both chord buttons must release before the next hold can fire.");
        machine.Process(false, 0, false, Ms(7300));
        Check(machine.Process(true, chord, false, Ms(7400)).IsEmpty && machine.Process(true, chord, false, Ms(9000)).IsEmpty, "Reconnect while the chord is held requires a new release and cannot resurrect an old hold.");
        machine.Process(true, 0, false, Ms(9010));
        Check(machine.Process(true, ControllerCommandMachine.A, false, Ms(9020)).IsEmpty, "A is ignored while another application owns the foreground.");
        Check(machine.Process(true, ControllerCommandMachine.A, true, Ms(9030)).IsEmpty, "Changing focus while A remains held does not fabricate a confirmation edge.");
        machine.Process(true, 0, true, Ms(9040));
        Check(machine.Process(true, ControllerCommandMachine.A, true, Ms(9050)).SequenceEqual([DesktopCommand.Confirm]) && machine.Process(true, ControllerCommandMachine.A, true, Ms(9060)).IsEmpty, "A confirms once per press only in the focused editor.");
        machine.Process(true, 0, true, Ms(9070));
        Check(machine.Process(true, ControllerCommandMachine.A | ControllerCommandMachine.B, true, Ms(9080)).SequenceEqual([DesktopCommand.Back]), "B takes cancellation priority over simultaneous A confirmation.");
        Check(machine.Process(true, chord, true, Ms(100)).IsEmpty, "A monotonic-time regression invalidates controller command history.");
        Check(machine.Process(true, chord, true, Ms(2000)).IsEmpty, "A held chord after a clock reset cannot replay an earlier command.");
    }

    private static async Task OwnWindowChecks()
    {
        var owner = new Window { Title = "NightreignCompanion own desktop check", Width = 420, Height = 180, Left = -16000, Top = -16000,
            ShowActivated = false, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.Manual, Content = new TextBlock { Text = "Own-window desktop service check; no game capture.", TextWrapping = TextWrapping.Wrap } };
        owner.Show();
        var recovered = 0; var hidden = 0;
        var options = new DesktopShellOptions { ToggleShortcut = DesktopShortcut.Parse("Ctrl+Alt+Shift+F23"), EditShortcut = DesktopShortcut.Parse("Ctrl+Alt+Shift+F24") };
        var shell = new DesktopShell(owner, () => { recovered++; owner.Show(); }, () => { recovered++; owner.Show(); }, () => { hidden++; owner.Hide(); }, options);
        Check(shell.ToggleRegistered && shell.EditRegistered, "Both alternate hotkeys registered against the harness's own HWND.");
        Check(shell.HasTray || shell.Status.Contains("托盘创建失败", StringComparison.Ordinal), "Tray creation is either native-successful or an explicit recoverable failure.");
        Results.Add("INFO Native tray created=" + shell.HasTray);
        var other = new Window(); var duplicateRejected = false;
        try { using var duplicate = new DesktopShell(other, () => { }, () => { }, () => { }, options); } catch (InvalidOperationException) { duplicateRejected = true; }
        other.Close();
        Check(duplicateRejected, "A second host cannot take the process-wide desktop registration lease.");
        shell.DispatchCommand(DesktopCommand.ToggleVisibility); shell.DispatchCommand(DesktopCommand.ToggleVisibility);
        Check(hidden == 1 && recovered == 1 && owner.IsVisible, "Application visibility commands hide and recover the own editor without sending keyboard input.");
        var invalidRejected = false;
        try { shell.ApplyOptions(options with { EditShortcut = options.ToggleShortcut }); } catch (ArgumentException) { invalidRejected = true; }
        Check(invalidRejected && shell.ToggleRegistered && shell.EditRegistered, "Invalid remapping keeps the previous working shortcuts intact.");
        var confirmed = 0; shell.ConfirmRequested += (_, _) => confirmed++;
        if (DesktopNative.GetForegroundWindow() != new WindowInteropHelper(owner).Handle)
        {
            shell.DispatchCommand(DesktopCommand.Confirm); shell.DispatchCommand(DesktopCommand.Back);
            Check(confirmed == 0 && owner.IsVisible, "Desktop dispatch independently rejects A/B commands when the own editor is not the foreground window.");
        }
        shell.ApplyOptions(options with { EnableController = true });
        Check(shell.ControllerPolling, "Optional read-only controller observer starts bounded polling.");
        await Task.Delay(85);
        Results.Add("INFO Controller observation status=" + shell.Status);
        shell.ApplyOptions(options with { EnableGlobalHotkeys = false, EnableTray = false });
        shell.DispatchCommand(DesktopCommand.ToggleVisibility);
        Check(owner.IsVisible && owner.WindowState == WindowState.Minimized && owner.ShowInTaskbar && shell.Status.Contains("任务栏", StringComparison.Ordinal), "Without recovery hotkeys or tray, hide minimizes into the normal taskbar instead of orphaning the window.");
        shell.Dispose(); shell.Dispose();
        Check(shell.IsDisposed && !shell.ToggleRegistered && !shell.EditRegistered && !shell.HasTray && !shell.ControllerPolling, "Idempotent disposal releases hotkeys, tray, hook ownership and controller polling.");
        owner.WindowState = WindowState.Normal;
        var blocker = new Window(); var blockerHandle = new WindowInteropHelper(blocker).EnsureHandle();
        var blockedShortcut = options.ToggleShortcut;
        Check(DesktopNative.RegisterHotKey(blockerHandle, 0x4E31, (uint)blockedShortcut.Modifiers | 0x4000, (uint)System.Windows.Input.KeyInterop.VirtualKeyFromKey(blockedShortcut.Key)), "An independent own-window hotkey reservation creates a real native collision.");
        try
        {
            using var conflict = new DesktopShell(owner, () => { }, () => { }, () => { }, options);
            Check(!conflict.ToggleRegistered && conflict.EditRegistered && conflict.Status.Contains("注册失败", StringComparison.Ordinal), "Native shortcut conflict is explicit while the independent edit recovery shortcut remains registered.");
        }
        finally { _ = DesktopNative.UnregisterHotKey(blockerHandle, 0x4E31); blocker.Close(); }
        using var replacement = new DesktopShell(owner, () => { }, () => { }, () => { }, options);
        Check(replacement.ToggleRegistered && replacement.EditRegistered, "Released native hotkeys and the process lease can be reacquired after disposal.");
        owner.Close();
        Check(replacement.IsDisposed && !replacement.ControllerPolling && !replacement.HasTray, "Closing the actual owner disposes the desktop service automatically.");
    }
    private static string FindRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "AGENTS.md")) && Directory.Exists(Path.Combine(folder.FullName, "openspec"))) return folder.FullName;
        throw new InvalidOperationException("Repository root not found.");
    }
}
