# Desktop command checks

This package-free WPF harness links only the desktop service/input source. It opens its own nonactivating offscreen window, never selects or captures a game window, and sends no keyboard/controller gameplay input. It tests the pure 600 ms controller chord latch, reconnect/focus/edge rules, shortcut configuration, actual native hotkey registration and collision reporting, tray creation, taskbar fallback and resource disposal/reacquisition.

```powershell
. ./scripts/Common.ps1
& $script:CompanionDotnet run --project tests/NightreignCompanion.Desktop.Checks --configuration Release
```

The report is ignored `local/validation/desktop-checks.txt`. Optional XInput polling runs briefly to verify observer start/stop; an absent physical controller is reported. Pure button-state checks do not establish real-controller compatibility, focus behavior in a game, Steam Input mappings or display support. These remain separate owner acceptance checks.
