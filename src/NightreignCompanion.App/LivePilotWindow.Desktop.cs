namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private DesktopShell? _desktopShell;
    internal void EnableDesktopShell(DesktopShellOptions? options = null)
    {
        var configured = options ?? new();
        if (_desktopShell is not null) { _desktopShell.ApplyOptions(configured); SetOverlayShortcuts(configured.ToggleShortcut.ToString(), configured.EditShortcut.ToString(), _desktopShell.ToggleRegistered, _desktopShell.EditRegistered, _desktopShell.HasTray); return; }
        var shell = _desktopShell = new(this, RecoverDesktop, ShowOverlaySettings, Hide, options, () => { if (IsGameOverlayMode) ToggleGameOverlay(); else if (IsVisible) Hide(); else RecoverDesktop(); });
        shell.StatusChanged += (_, _) => _status.Text = shell.Status;
        SetOverlayShortcuts(configured.ToggleShortcut.ToString(), configured.EditShortcut.ToString(), shell.ToggleRegistered, shell.EditRegistered, shell.HasTray);
        _status.Text = shell.Status;
        Closed += (_, _) => shell.Dispose();
    }
    private void RecoverDesktop()
    {
        if(_board is not null) {ShowOverlaySettings();return;}
        Show(); if (WindowState == System.Windows.WindowState.Minimized) WindowState = System.Windows.WindowState.Normal; Activate();
    }
}
