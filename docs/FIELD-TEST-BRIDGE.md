# Opt-in local field-test bridge

`LiveFieldTestBridge.cs` exposes bounded commands so an authorized field-test operator can configure the companion without automating the game UI. It reads one fixed request file, writes text status/responses, and saves a selected-window image only for an explicit snapshot command. It has no game-input, process-memory, network, arbitrary-file or method-reflection endpoint.

## Arrival and field replay

A temporary trial accepts `finish-trial` in the usual versioned command envelope only when the connected target still matches, settings are temporary and `payload.appProcessId` matches this companion instance. It closes the companion after scheduling the response. It never closes the game. A normal play launch has no such command channel.

The fifteen-input `--window-replay` path expects private filenames under `local/field-test`. Use a solo departure, landing HUD, overview, detail, closed HUD, panned Church, new boundary, field view, alternate zoom, two rotating views, key notice over the map, first weapon with key in the consumable strip, post-loss HUD and results. All evidence images stay ignored. A local WPF fixture drives Windows.Graphics.Capture. The test uses explicit simulated branches on the same observation, then two generated text panels for an offer and slot changes. It postpones encoding the intervening screenshots until the same-frame button checks finish. The regular freshness limits stay in effect.

After disconnect the test resamples selected captures at seven widths. Each check concerns symbol geometry or heading consistency only. An OCR result for a scaled native game, a new hardware configuration or a real combat timing claim requires separate evidence.

## Relic Rites checks

A finite diagnostic uses a separate collection and the normal selected-window capture and foreground rules. Start with the exact title, decimal window handle and process ID. The optional snapshot is a reconstruction of the current card on the captured client, even if the game is in the background.

```text
NightreignCompanion.App.exe --rite-window-check --window-hwnd <handle> --window-pid <pid> --window-title "ELDEN RING NIGHTREIGN" [--snapshot]
```

This command does not open the file command bridge. It checks the binding on every iteration and exits after six stable readings or the ten-second observation budget. It requires at least two valid readings. Inspect `local/validation/rite-window-check.txt` for actual foreground and presentation state. A background run can verify correct suppression only. An optional PNG beside the report is private.

For offline inspection use `--rite-walkthrough` followed by 1–24 private PNG filenames from `local/validation/relic-reference/`. An optional first argument `--width-1280`, `--width-1366`, `--width-1600` or `--width-1920` rescales the input before reading the scene. The replay redraws the actual WPF panel and overlay into ignored local files. It supplies two simulated observations per image, so it cannot measure live update latency.

The existing `--window-replay` also accepts a fourteen-image fixture. Use the eight original session images, then a vessel, a red roll, a blue roll, a yellow roll, the matching blue comparison and a depth slot. The last six images come from the private reference folder. This path checks real capture of the fixture window, the play panel's selector, confirmation and withdrawal, simulated gear changes and re-planning. No command here sends game input.

## Enable one exact target

Build with `scripts/Build.ps1`. The normal launch stays unchanged; the bridge requires all four CLI arguments:

```text
NightreignCompanion.App.exe --field-test --window-hwnd <authorized-decimal-HWND> --window-pid <expected-PID> --window-title "<exact-authorized-title>"
```

Use current, independently inspected top-level window metadata. HWND, process ID and title must all match. The app selects only that exact window and calls its existing capture connection method; it does not select a similarly named window or start/control the game. The initial field-test window uses `ShowActivated=false`. Normal desktop capture capabilities and the apphost DPI manifest are still required; use the built `.exe` rather than hosting its DLL directly.

When using the optional project-local runtime, dot-source `scripts/Common.ps1` first so its normal `DOTNET_ROOT` configuration is available. Set the working directory to the repository root. The Release apphost is under `src/NightreignCompanion.App/bin/Release/net10.0-windows10.0.19041.0/`.

## Files and request identity

All bridge files are fixed under ignored `local/field-test/`:

| File | Meaning |
| --- | --- |
| `request.json` | Operator-written version 1 request, at most 64 KiB |
| `status.json` | Text-only state refreshed about once per second |
| `response.json` | Latest consumed request ID and success/result or error |
| `transitions-<time>-<app-pid>.jsonl` | Changed scene/overlay/source states only; capped at 8 MiB per app session |
| `snapshot-<time>-<id>.png` / `.json` | Explicit single-frame snapshot and matching OCR metadata |

Write requests using a temporary file in the same directory, then atomically replace `request.json`. Status and responses also use same-directory temporary-file replacement. A partially written or malformed request produces a status fault and no successful action.

Every request has `{ "version": 1, "id": "unique-id", "action": "...", "payload": { ... } }`. IDs contain 1–64 ASCII letters, digits, `_` or `-`. Each ID is consumed once, including failed actions; retry with a new ID. An existing request at app startup is registered but not executed. A run accepts at most 256 IDs. The bridge timer stops after the app closes.

Read the response ID before treating a result as current. No command can change the authorized HWND/PID/title. A closed, minimized, replaced or mismatching target withholds the action.

## Snapshot

```json
{"version":1,"id":"map-snapshot-01","action":"snapshot"}
```

The frame must be fresh, from the selected target/current capture generation, and paired with an OCR document for the same frame revision and profile revision. An in-flight OCR operation returns a retryable busy/error response rather than saving an old document against a newer picture.

The result contains `png`, `metadata`, `targetId`, `generation`, `referenceFrameRevision` and `mapOpen`. Filenames are generated inside the fixed directory; the request supplies no path. The immutable frame is retained as the single latest calibration reference while live capture continues. A subsequent successful snapshot replaces that reference.

## Profile

`action: "profile"` accepts these optional payload fields:

| Field | Allowed value |
| --- | --- |
| `regions.mapRegion`, `lootRegion`, `inventoryRegion`, `lootNameRegion`, `inventoryNameRegion` | Normalized `{x,y,width,height}` rectangle inside the full captured client |
| `regions.lootAffixRegion`, `inventoryAffixRegion`, `inventoryListRegion` | Such a rectangle, or `null` to clear it |
| `mapKeywords`, `lootKeywords`, `inventoryKeywords` | Nonempty strings, up to 512 characters; alternatives separated by `|` |
| `character` | One of the app's current character choices |
| `language` | An actually installed OCR language tag |
| `inventoryColumns` | Integer from 1 through 3 |
| `trainMapHeader` | If true, train the configured map-title region from the latest saved reference frame |

For example, changing keywords alone needs no coordinates:

```json
{"version":1,"id":"profile-01","action":"profile","payload":{"mapKeywords":"地图|MAP","character":"追踪者","language":"zh-Hans-CN"}}
```

`trainMapHeader: true` additionally requires `targetId`, `generation` and `referenceFrameRevision` copied from the latest snapshot result. Its reference must still match the current capture identity. This explicit operator action supplies the training context; native menu words alone do not prove that the reference is a map.

The complete candidate profile is validated before committing settings. Applying it saves local settings, cancels old OCR work, rebuilds the vision profile and hides the old overlay pending fresh recognition. Header/landmark pixels remain in memory.

## Calibrate actual saved map points

`action: "calibrate"` requires a payload with `targetId`, `generation`, `referenceFrameRevision` and `points`. Each point is `{ "name": "optional label", "x": <normalized X>, "y": <normalized Y> }` measured from the actual saved client-area PNG. Supply 3–8 points; the first three must be non-collinear, away from the image edge and contain usable texture. Their order is the operator-confirmed route connection order. Do not copy coordinates from a synthetic fixture.

Both the saved reference and current stable scene must be an open map on the same target/generation. The request revision identifies the saved reference, **not** the constantly advancing live frame. Before committing, a temporary tracker trains on the reference and checks all three landmarks against the latest fresh frame and projection gates. A changed/panned/zoomed view is rejected. Success trains the real tracker, replaces any imported route with these actual captured-view marks, and lets the normal overlay gates decide whether to show the line.

The result reports reference/current frame revisions, mark count, overlay visibility and `CurrentCapturedView` coordinate space. These are supplied straight connections, not automatically discovered terrain, safe paths or scored POIs. Re-snapshot and remeasure when correspondence fails.

## Status and evidence limits

An explicit snapshot can use the last completed frame/OCR pair while the next OCR pass is busy. Source identity, revision, capture timestamp, profile revision and the 2.5-second freshness bound still apply. A busy recognizer alone is not a mismatch. The bridge does not persist frames without an explicit request.

`action: "confirm-position"` accepts `payload: {slotId, position, expectedObservationRevision}`. The slot must exist uniquely, be resolved, match the current authorized capture identity and still have that observation revision. `position` is exactly `主手`, `副手` or `携带`. This records an owner's explicit position confirmation; it cannot add an item or refresh its weapon timestamp. `positionConfirmedAt` is reported separately. Missing, duplicated, stale or unsupported inputs are rejected before mutation.

Profile payloads may also set `candidateContext` to `unknown`, `ground`, `shop` or `orb`. This is configured context, not automatic proof of that source or ownership. Shop price, affordability and purchase are independent. Status now includes `previewPaused`, `ocrBusy` and each existing position confirmation time. Successful profile application resumes preview and replaces obsolete pause-status text.

Status includes the requested identity, capture/frame/document revisions and timestamps, raw/stable scene, OCR lines/rectangles, current profile regions, observed candidate/inventory, calibration/marks, last request/snapshot and fault. Frame and document revisions are reported separately because OCR can be in flight. It never serializes native pointers or pixel buffers into status.

Record field outcomes against their actual snapshot/profile/frame identities. A successful command proves that the requested operation completed under its guards; it does not by itself validate game-scene accuracy, complete inventory/affix coverage, map navigation, game performance, HDR, online compatibility or dodge timing. User-confirmed pickup and held position remain separate from seeing a loot candidate.
