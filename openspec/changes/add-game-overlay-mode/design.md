# Game overlay mode design

## Scope and authority
The owner's explicit display correction authorizes this focused change to existing WPF presentation. Reuse the approved dark/cool-blue card and calibrated route. No renderer injection, game writes, synthesized gameplay, process reader or publication is introduced. This is a small retained UI workflow change; use OpenSpec in order without a new Plan-mode approval gate.

## D1. Separate setup from play
Keep OfflineWorkspaceWindow and LivePilotWindow as editors. Add **叠加到游戏** as the primary workspace command and **进入游戏叠加** in the live setup. The first opens/uses one live instance, transfers only supported manual context, resolves a unique Nightreign target or respects explicit selection, then connects and enters game mode. Hide editors only after capture and tray/shortcut recovery succeed. Explicit entry may request game foreground once; a denied focus request waits for the owner to switch back. Polling never activates the game. Existing **连接** remains the calibration/testing path.

The normal double-click launcher passes --game-overlay and makes one startup attempt after desktop recovery is initialized. A unique game is selected automatically only for this explicit game-mode intent; no game or multiple matches leaves setup available. Launching the executable normally or scripts/Start.ps1 without -GameOverlay still opens the offline editor. Automatic entry never selects an unrelated window. Settings recovery must be through a registered edit command or tray, since a toggle-only command now controls presentation rather than opening the editor.

## D2. Independent window following and visibility policy
Add a disposable 150 ms UI timer, active only in game mode. Recheck HWND/PID/title, visible geometry, current capture identity and foreground HWND on each tick. Geometry follows even if OCR is busy. An in-memory pure policy covers enabled/source/foreground/edit/pause gates. Old source pixels cannot provide card advice after a target generation/profile changes. Capture/watchdog logic remains authoritative for freshness; unready data yields a generic status card, never old loot. No game detection is inferred from a hotkey.

The existing capture provider deliberately stops on minimize/unavailability. After observing that transition, the follower may make one resume attempt only when the exact selected HWND/PID/title is visible and foreground again. It clears old pixel observations/calibration and creates a new source generation. Failure blocks further automatic retries until explicit play entry; window replacement is never searched as an automatic substitute.

## D3. Compact card on the existing transparent surface
Extend LiveOverlay with a typed title/body/detail/help card; preserve its legacy Present callers and normalized route rendering. Clamp card bounds to the client, use Chinese player-facing text and expose corner/opacity/scale in existing local settings. Ordinary play shows character and a manually sourced next-destination label where available. Loot/inventory use the existing conservative composer condensed to the decisive direction plus unknown-effect status. Full evidence remains in setup. Map projection failure suppresses only geometry, retaining an actionable calibration card in game mode.

## D4. Commands and lifecycle
Allow DesktopShell an optional toggle callback so a hidden editor is not confused with a hidden overlay. In game mode Ctrl+Alt+N/XInput chord toggles only overlay visibility; Ctrl+Alt+E restores live setup. Standard tray recovery opens the workspace/settings. Direct --live mode uses the same commands. Closing/disconnecting live setup stops game mode and follows existing cleanup. Main-window shutdown closes the owned live host and overlay. Hide setup only with a recovery channel; otherwise leave the normal taskbar editor.

## Validation
Add pure visibility/content/freshness/bounds cases and actual own-window surface checks for styles, focus preservation, physical client movement, foreground hide and native hit testing. Reuse existing map/OCR regressions. No running game is required for implementation. A real game trial is still required for exclusive-fullscreen behavior, focus transitions, HUD occlusion and multi-monitor DPI. Supported presentation is ordinary borderless/windowed desktop composition; unavailable overlay presentation keeps the side-window fallback.

Native references: https://learn.microsoft.com/en-us/windows/win32/winmsg/extended-window-styles ; https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowpos ; https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setforegroundwindow .

## Field repair for missing map and equipment cards

Publish completed OCR and pixels together. Distinguish the equipment footer from the discard command and prefer a few bounded, high-contrast menu anchors. On a stable map, prefer manual geometry. Otherwise compare private owner-labelled player and church icon signatures with current map pixels. A unique player and a visible church permit a single straight directional segment. Never claim traversability, availability, or a combat outcome. Missing or ambiguous evidence shows text only. On equipment screens, distinguish an empty slot and an unreadable selection from ordinary gameplay. Exercise both surfaces against the current selected game and retained captures.

## Zoom repair

A pair of fixed map-only layer controls may confirm the map on bright backgrounds. Determine route endpoints in the current viewport. Match stationary map landmarks when zoom or pan changes and clip a partly visible segment at the panel boundary. Require current source identity and independent landmark agreement before reusing a route. Check the owner-provided zoom views, inventory and closed-map negatives.
