# Actual self-window capture checks

Build the project with the official .NET 10 SDK, using its normal Windows SDK registry access. Run the generated apphost executable with `DOTNET_ROOT` set when using the repository-local runtime:

```powershell
if (Test-Path -LiteralPath './local/tooling/dotnet/dotnet.exe') {
    $env:DOTNET_ROOT = (Resolve-Path -LiteralPath './local/tooling/dotnet').Path
}
Start-Process -FilePath './tests/NightreignCompanion.Capture.Checks/bin/Debug/net10.0-windows10.0.19041.0/NightreignCompanion.Capture.Checks.exe' -WindowStyle Hidden -Wait
```

The harness captures only HWNDs it creates in its own process. It first tries an offscreen WPF source; DWM may not present useful frames there. Its fallback briefly displays its own synthetic window, without activation, with four controlled corner patches and English/Chinese text. The fallback is topmost and moves by one pixel to ensure DWM presentation. All test windows close on completion or failure.

This is real Windows.Graphics.Capture, native D3D11 staging and Windows.Media.Ocr. It does not use RenderTargetBitmap, mocked frames, game input, a game process, or another application's pixels. The test records actual installed recognizer languages and checks the languages that are installed; it never installs one. It validates source geometry/colors, recurrent bounded snapshots, actual recognized anchors, normalized crop coordinates, cancellation, replacement, resize, minimize, close, reconnect and explicit Stop.

The small text report is written to ignored `local/validation/capture-smoke.txt`. Diagnostic PNGs contain only the actual captured synthetic test window and are written to `local/validation/capture-own-window-*.png`. A restricted execution token may deny the Windows Runtime capability check before capture begins; use the normal desktop execution context for this authorized self-test.

A pass establishes self-window capture/OCR transport. It does not establish actual game UI recognition, map alignment, game performance, HDR, controller behavior or online compatibility.
