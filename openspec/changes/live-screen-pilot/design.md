# Live screen pilot design

Version 0.3. Agent-delegated technical decisions implement the owner's explicit 2026-10-25 live-screen request. Reuse the existing black/cool-blue editor and transparent route line; add one focused connection/calibration window.

## Modules

- Capture: Windows-targeted .NET 10 library using Windows.Graphics.Capture for a selected HWND and Windows.Media.Ocr locally. A bounded latest BGRA frame replaces older frames; recognition runs serially at a modest configurable cadence. Raw D3D11 staging is independent of the game. No process reader, renderer injection or gameplay input exists.
- Vision: pure managed immutable frame/OCR models, capture identity/generation/freshness, scene classification/hysteresis, exact catalog/alias resolution, visible-loot occurrence deduplication and affine geometry/calibration checks. Tests use invented OCR and geometry.
- App: window selection, live preview, recognition profile/region setup, character/target choices, observed names/details, inline correction, map calibration and root-owned Core bridge. It alone changes WPF session views.

Use the Windows SDK WinRT projections with a Windows 10.0.19041 target. Restore official SDK packages only as needed; record versions and licenses. Missing Chinese OCR language is an explicit setup fault, not an empty successful recognition. Capture/OCR resources are disposed on cancellation and shutdown. Unknown API/HDR/display limitations are reported.

## Recognition and state

Start with configurable Chinese/English text anchors in normalized regions. The defaults are pilot hypotheses, not measured game recognition. Require stable multi-frame positive evidence and immediate loss/stale suppression. Recognition profiles can be calibrated against the live preview before the first game run. Window identity, frame dimensions and capture generation accompany every OCR result. Results completing after a profile/source change are discarded.

Resolve actual visible names using a local source/build-bound catalog. A dictionary of possible effects supplies labels and semantics only; it never creates actual rolled effects. Partial weapon details and inventory slot coverage are recorded separately. A newly seen loot panel is a candidate, not ownership. Confirming an observed item pins that observation; changing character/target/inventory invalidates its dependent advice. No synthetic session is reused as real state.

Basic source-bound weapon/tactic guidance can use verified extracted weapon families and reviewed community advice. Do not fabricate numerical DPS or turn an unvalidated weapon score into a live recommendation. If the stricter v0.2 numerical engine lacks enough actual inputs, provide a qualitative sourced recommendation and explain the missing comparison data.

## Alignment and route inputs

The selected-window source reports physical client bounds. Calibration uses three non-collinear source map coordinates and their observed positions in the captured client frame. Store map/source identity, reference frame size and calibrated transform. The overlay occupies the selected client rectangle converted to DIPs, with only its route/labels opaque.

Before displaying each route, verify stable map state and calibration validity. A user can pan or zoom the game map; the original transform cannot remain trusted merely because window dimensions match. Reference landmark patches or explicit map-view-lock confirmation are needed; movement/change suppresses the line pending recalibration. No fabricated automatic map registration is claimed if patches cannot be matched. Unknown map connectivity remains an obstacle to automated full-map navigation.

For the first field test, expose a real-frame landmark editor so the player can mark/confirm current position and useful stops. Runtime marks and pixel patches are ephemeral; only recognition rectangles and name bindings persist. It must not draw the old synthetic route on a real game picture. Imported source-bound real geometry may be used only in its own declared coordinate frame. Straight landmark connections remain labeled as such; no terrain trace is inferred. Starting another current-view marking clears old-view points; imported route marking instead rebinds known source coordinates.

## Diagnostics and acceptance

Default persistence contains local settings only, without frames or process data. Current OCR text is shown locally in the editor. An explicit Save diagnostic action stores a single selected-window frame and OCR metadata locally for follow-up OCR/calibration fixes. The project remains independent of upstream research repositories; read local data without modifying them.

Validate pure scene/calibration/catalog logic, source-loss/stale-result handling, existing core regression checks, WPF host behavior and actual capture/OCR of the app's own labeled window. Inspect the field-test build contents. The owner's subsequent game trial must cover actual map open/close, pan/zoom, orb transitions and inventory selection before claiming those recognizers validated. Controller/game-performance/normal-online and live dodge gates remain separate.

Official references: [capture overview](https://learn.microsoft.com/en-us/windows/apps/develop/media-authoring-processing/screen-capture), [Win32 capture interop](https://learn.microsoft.com/en-us/windows/win32/api/windows.graphics.capture.interop/nf-windows-graphics-capture-interop-igraphicscaptureiteminterop-createforwindow), [Windows OCR](https://learn.microsoft.com/en-us/uwp/api/windows.media.ocr.ocrengine), [capture exclusion](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowdisplayaffinity).

## Owner-assisted real-game trial

The owner's next request on 2026-10-25 authorizes connecting the running game, checking map visibility/alignment before inventory/orb advice, and directly repairing observed problems. An opt-in field-test entry point accepts an exact enumerated HWND, PID and title; it never chooses a similarly named different window. Rebuild/restart only this companion, never the game. The player performs in-game map, inventory and orb interactions.

An optional same-user local file bridge under ignored `local/field-test/` supplies bounded text status and explicit profile, calibration and single-frame diagnostic requests to this app. It is disabled on normal launch, serves no network endpoint, accepts no arbitrary file paths or method invocation, and never generates gameplay input. Snapshot metadata must identify the exact saved frame and associated OCR; mismatched pending OCR is reported instead of paired silently. Real captures remain private. A finite target-bound capture probe may diagnose this same selected game HWND independently of the UI.

Record observed transitions, target identity, actual screen evidence and unresolved steps separately. A map currently open is not proof of a close/reopen test; a label lookup is not proof of successful orb advice. Do not mark a user interaction tested until that actual state appears. Field-test continuation can require the player's next game action without invalidating completed fixes.

The owner's 2026-11-04 continuation allows ground-weapon inspection and shop selection to exercise the shared candidate/advice logic while no orb is available. Those sources do not validate the orb-specific UI transition. Focus configured candidate controls before unrelated title crops, preserve exact visible names/effects and do not convert preview/purchase into ownership. Shop prices, affordability and actual acquisition remain separate evidence. An opt-in confirm-position command may assign an existing observed slot after owner confirmation; it cannot create an item or refresh its observation timestamp.
