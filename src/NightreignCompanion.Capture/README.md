# Selected-window capture boundary

This Windows-only library targets `net10.0-windows10.0.19041.0`. It references the pure managed Vision project and the official SDK WinRT targeting pack; it has no third-party capture dependency.

`WindowCatalog.Enumerate()` reads ordinary visible top-level window titles, HWNDs, process IDs and physical client rectangles. It never opens a process. `TryGetGeometry` temporarily uses per-monitor DPI awareness on the calling thread and restores the previous context.

`WindowCaptureSource.StartAsync(hwnd)` synchronously creates an HWND capture item, a free-threaded two-buffer frame pool and a D3D11 device. `TryGetLatestFrame(out frame)` returns one immutable client-area BGRA snapshot. Frame-arrival events and a bounded 250 ms pool poll use the same drain/busy guard. Polling can only acquire actual new WGC frames; it never replays the CPU snapshot. GPU readback is throttled to at most four times per second, after draining/discarding older frames.

`CapturedAt` uses the frame's compositor QPC time converted to UTC at retrieval, before GPU transfer. Duplicate native timestamps and compositor frames older than two seconds are withheld; a slow transfer cannot make an old observation appear newly captured. A small compositor prediction lead is clamped to current UTC. This transport freshness check is not validated game-event timing. The source never writes frames to disk. `Diagnostics` distinguishes real callbacks, polling attempts, polled frames, rejected geometry, throttling and native timestamp age.

The source crops a captured window into its physical client area only when the captured size matches the client, DWM frame or Win32 window rectangle exactly. A mismatch is withheld instead of estimating a scale or border. Every start and size change changes the capture generation. The physical client position is refreshed independently of image changes. Minimized, hidden, closed or replaced windows clear the snapshot and release capture resources. `ClientBounds`, `CurrentTarget`, `LastFault` and `IsRunning` support the host's state display.

`WindowsOcrRecognizer.InstalledLanguages` reports actual installed recognizer language tags. Pass an exact selected tag to `RecognizeAsync(frame, crop, languageTag, cancellationToken)`. The default chooses an installed Chinese recognizer, then English; the host must still report missing Chinese support when the game UI is Chinese. The library never installs an OS language or sends an image to a network service.

OCR regions and returned line rectangles use full-client normalized coordinates. Large crops are reduced to the OCR engine's maximum dimension before recognition, and coordinates are mapped back to the original frame. Confidence remains unknown because Windows OCR does not supply calibrated line confidence. Jobs are serialized, older requested revisions are discarded, and `Reset()` cancels outstanding work when the recognition profile changes. The host must also compare capture identity, frame revision and the profile revision captured before awaiting; `OcrDocument.ProfileRevision` defaults to one until the host supplies its own captured profile revision.

Optional trailing `treatment` and `scale` parameters keep `Native`/1 as the original default. `HighContrastInverted` and `OtsuLightText` transform only a copied crop; scale is finite, positive and at most 3, with output bounded by the OCR engine limit. Processed coordinates map back to the original client and captured timestamp. The first private actual-game replay read the map title with Otsu/2, equipment title with contrast inversion/1 and full weapon name with native/1. These recorded examples are not a universal recognition guarantee. No generated spelling, lookup word or confidence is injected into OCR output.

Capture and OCR failures are explicit exceptions/status, not successful empty identification. Actual game text accuracy, HDR, device loss, protected content, foreground input, performance and multimonitor alignment require field evidence. A capture of the host's own labeled window establishes this transport only.

## Primary implementation references

The ABI implementation is original code written against documented Windows APIs. No sample source or third-party interop package was copied.

- [Microsoft capture overview](https://learn.microsoft.com/en-us/windows/apps/develop/media-authoring-processing/screen-capture)
- [HWND capture interop](https://learn.microsoft.com/en-us/windows/win32/api/windows.graphics.capture.interop/nf-windows-graphics-capture-interop-igraphicscaptureiteminterop-createforwindow)
- [Free-threaded frame pool](https://learn.microsoft.com/en-us/uwp/api/windows.graphics.capture.direct3d11captureframepool.createfreethreaded)
- [Compositor QPC timestamp](https://learn.microsoft.com/en-us/uwp/api/windows.graphics.capture.direct3d11captureframe.systemrelativetime)
- [Direct3D surface interop](https://learn.microsoft.com/en-us/windows/win32/api/windows.graphics.directx.direct3d11.interop/nf-windows-graphics-directx-direct3d11-interop-idirect3ddxgiinterfaceaccess-getinterface)
- [D3D11 texture description](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/ns-d3d11-d3d11_texture2d_desc)
- [D3D11 resource mapping](https://learn.microsoft.com/en-us/windows/win32/api/d3d11/nf-d3d11-id3d11devicecontext-map)
- [Windows local OCR](https://learn.microsoft.com/en-us/uwp/api/windows.media.ocr.ocrengine)

The SDK selected by .NET 10.0.402 restored `Microsoft.Windows.SDK.NET.Ref` version `10.0.19041.57`, under the [Microsoft Windows SDK license](https://aka.ms/WinSDKLicenseURL). Its SDK-provided WinRT runtime/projection assemblies are not original project code. Review and preserve their distribution terms when packaging or publishing.
