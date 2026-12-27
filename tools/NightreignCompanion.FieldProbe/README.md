# Finite selected-window field probe

This diagnostic console tool does not change the companion or the game. `--list` reads ordinary window metadata only. Capture requires all three explicit identifiers: HWND, PID and exact window title. The tool checks them before starting and checks the returned frame identity before saving or OCR. A different target is rejected.

```powershell
if (Test-Path -LiteralPath './local/tooling/dotnet/dotnet.exe') {
    $env:DOTNET_ROOT = (Resolve-Path -LiteralPath './local/tooling/dotnet').Path
}
& ./tools/NightreignCompanion.FieldProbe/bin/Debug/net10.0-windows10.0.19041.0/NightreignCompanion.FieldProbe.exe --list
```

After the user has authorized capture and the exact target has been confirmed, run the apphost with `--hwnd <decimal-or-hex> --pid <pid> --expected-title '<exact title>' --language <installed language tag>`. `--timeout` bounds acquisition to 1–30 seconds, default 12. The source stops immediately after one fresh immutable client frame is acquired; local OCR runs on that snapshot. No frame stream is recorded.

Add `--snapshot` only for an explicitly authorized diagnostic image. JSON reports and optional PNGs use unique names under ignored `local/field-test/`. The PNG contains that selected client snapshot only. Without the flag no image is written. Output contains source identity, geometry, compositor-frame timestamp, pixel summary, actual capture counters, installed OCR languages and actual OCR lines with normalized bounds. An empty OCR result is not a scene-identification claim.

`--crop x,y,width,height` selects normalized client coordinates. `--additional-crops 'header:0.1,0.1,0.05,0.04;name:0.3,0.2,0.2,0.05'` evaluates additional named regions from the same single immutable frame. `--variants` records native 1×, bilinear 2×/3×, grayscale percentile contrast inversion, and Otsu light-text threshold inversion. These are deterministic pixel transforms; no vocabulary or expected answer is injected. Every result retains full-frame normalized OCR bounds and the original source timestamp. These experiments are diagnostic evidence, not an automatic scene detector.

`--replay local/field-test/snapshot.png` instead loads an already saved private field-test PNG and its same-name JSON sidecar. It validates pixel dimensions and the original HWND/PID/title against the explicit arguments, starts no capture, and labels the report `saved-frame-replay`. It keeps the original captured timestamp, generation and revision. Replay is limited to this checkout's `local/field-test` directory. A replay result does not establish that the game is currently in that scene. JSON and console text use UTF-8.

`--treatment Native|HighContrastInverted|OtsuLightText --scale <positive-number-at-most-3>` uses the production `WindowsOcrRecognizer` preprocessing API for the main region results. The optional experimental `--variants` still records the independent exploratory implementation separately. Engine maximum image dimensions limit output allocation; recognized bounds always map back to the full original client frame. Treatment and scale do not change the frame identity or timestamp.

Exit code 0 means a real frame was acquired and the local OCR operation completed; it does not imply that text or a game scene was recognized. Exit code 2 means no acceptable target frame, 3 means a frame was acquired but OCR failed, and 1 means an invalid invocation or tool-level failure. Inspect the JSON rather than inferring game support from the exit code.

This tool sends no game input, opens no process, changes no game/protection/display setting and performs no cloud upload. Capturing a protected, minimized, closed or incompatible surface can fail explicitly. The current capture transport uses BGRA8; HDR tone mapping and actual game recognition quality need field evidence.
