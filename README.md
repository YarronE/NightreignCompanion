# NightreignCompanion

An open-source Windows companion for newcomers to ELDEN RING NIGHTREIGN.

## Start playing

[中文版实机步骤](docs/FIELD-TEST.md) · **Ctrl+Alt+E** 本局面板 · **Ctrl+B** 遗物与流派 · **Ctrl+Enter** 回到游戏

- First outing as Ironeye? Open [Practice-Ironeye.cmd](Practice-Ironeye.cmd) for three interactive examples without the game or a relic collection. Start with a key and a level to buy, follow a friend's meeting point, then suggest the next stop with a different map and purse.
- In [Start-Companion.cmd](Start-Companion.cmd), open **Ctrl+Alt+E** and choose **开启铁眼带练**. Use **直接带路**, **只给线索** or **自己试** for the spending decision. **朋友带路** suspends independent routing. **关闭带练** returns to the regular planner. See [how the handoff works](docs/GAME-OVERLAY.md#ironeye-coaching).

### Regular planner and optional builds

- For more choices open **遗物与流派** in the play panel or [Plan-Build.cmd](Plan-Build.cmd) offline. **我的收藏** shows the recorded ordinary relics. Compare feasible three-slot sets or use **比较所有角色**. Choose **用这套推演** for a saved map or **带入本局计划** for play.
- At the Roundtable, open **遗物仪式**. Highlight your vessel in **变更供具** and inspect the ordinary slots. A compact card explains what to keep, why and where to look next. In the picker, compare the current left roll with the right preview. The [relic guide](docs/OPENING-RELICS.md) explains which details must be visible.
- Open **Ctrl+Alt+E** for the actual slot list, suggested opening and two alternatives. Equip in game, then confirm only the displayed rolls you have equipped. **撤销装备确认** removes their assumed benefits while preserving the build preference and collection. Merely visiting a menu never grants equipment.
- A chosen opening stays flexible. A confirmed weapon, pair or key item can change the current loadout and stops. Losing it restores the best supported plan. **锁定这套打法** opts out of switching. The [planner and guide](docs/COMMUNITY-BUILDS.md) cover 80 tactics, ten characters and 300 references including 120 videos. Browsing works offline. External links open on demand.
- Inspect the selected weapon on the equipment page and open the full map. The chosen first leg is gold. Numbered later stops show what to look for on the way. Use **Ctrl+Alt+E** to see the plan, confirm missed equipment, a skill or a consumable, exclude an unsafe stop, set a destination with the right mouse button or draw a smaller circle. **Ctrl+Alt+N** toggles the overlay. Tray recovery and remapped keys remain supported.
- At a site, follow the current objective. A Church offers a flask increase. A Great Church or Fort may have a Stonesword Key. If the nearby Great Church or Fort was identified, **Ctrl+Alt+E** can still report a missed chest or confirm the key for 30 seconds after the last fix, even with the map closed. A missed search excludes that site. A verified key and sufficient preparation can promote one nearby in-circle Evergaol. Closing the map leaves a short-lived compass tip based on the last map position. It cannot establish a new position or set a native pin.
- Open [Plan-Route.cmd](Plan-Route.cmd) for an isolated rehearsal. Change the level, rune balance, flask count, weapon or Nightlord. Zoom with the wheel, drag with the middle button and double-click it to reset. Left-click for a simulated start, right-click for the goal. Full 16∶9 images work directly. A paired local replay can align a crop to its overview.
- [Practice-Dodge.cmd](Practice-Dodge.cmd) opens six qualitative tells for ordinary Tricephalos and an independent timing exercise. A field reference can be pinned for that matchup. Live move cues remain disabled pending per-attack evidence.
- During live play the current map, level, flask count, wallet and selected weapons come from the screen or explicit corrections. In parallel the assistant checks installed Steam files against a private static index to qualify base properties. See [the evidence model](docs/BUILD-GUIDE.md). No game process access, save parsing or input is needed.

See the [play controls](docs/GAME-OVERLAY.md), [decision model, setup and sources](docs/BUILD-GUIDE.md), [validation record](docs/VALIDATION.md) and [expedition scenarios](openspec/changes/live-expedition/spec.md). Routes show opportunities in order. Check actual paths, enemies, time and equipment requirements in the game. Default and zoomed coverage depends on the visible player, landmarks and optional local templates.

## Offline workspace

**遗物与流派 → 我的收藏** connects a saved ordinary-relic roster to the live plan. Compare slot colors, actual effects, the target and party size, or view desired relics and acquisition paths before recording a collection. Independent orb passives, shop affordability, exact discard replacement and confirmed live POI exclusions are described in [opening and choice workflows](docs/OPENING-RELICS.md). Whole-collection relic OCR and exact terrain routing remain incomplete. Automatic ring recognition is limited to supported views.

Run `scripts/Start.ps1` without `-GameOverlay`, or launch the executable normally, for the offline workspace. The normal double-click launcher instead attempts game mode and falls back to setup. Create an empty outing or explicitly choose the synthetic demonstration; author destinations/confirmed connections, readiness, actual inventory and ground/shop/orb candidates. Unknown timing produces destination choices without a fabricated line or ETA. Explicit acquisition honors physical instances, held positions, capacity and an actual discard choice.

Record actual relics, sourced build conditions and optional teammate context under **遗物与配装条件**. **保存会话** exports one versioned workspace file containing both the legacy-compatible session and its build context; **打开会话** also accepts old session-only JSON with its missing context stated. A local source browser verifies every private payload and dependency before activation. The prepared local bundle contains 21,706 static facts and remains ignored, with original data required on other machines. See [offline data](docs/OFFLINE-DATA.md) and [usage/acceptance](docs/OFFLINE-WORKSPACE.md).

Global show/hide/edit commands and tray recovery belong to the active main window. Optional read-only XInput observation supports the release-latched Back+Start chord; real hardware/game-focus acceptance is pending. Use `scripts/Check-Offline.ps1` for the complete software checks. `--live` opens the capture view directly and `--manual` retains the older manual editor.

The first live pilot used a normal expedition against Tricephalos. Planning entries now cover ten characters and ten Nightlords. It is intended for personal use and a small group of new players.

## Current pilot

The opening planner now collects complete visible relic details and selected vessel colors while browsing Relic Rites, with a matching game-overlay card. See [automatic relic setup and limits](docs/OPENING-RELICS.md). No full unseen inventory or final game acceptance is implied.

- Select one application window for Windows.Graphics.Capture and local Windows OCR. Configure map, loot and inventory regions against its preview.
- Automatic map guidance uses fixed landmarks and terrain to follow pan and zoom. A lost player suspends movement and arrival updates. The separate manual calibration mode uses three non-collinear landmarks and suppresses stale geometry when its view changes.
- Resolve visible weapon/effect names with an optional private source/build-bound catalog. Observe inventory details or a configured six-slot name list, confirm pickup and held position, and receive limited character/family-based qualitative advice.
- Retain the v0.2 manual workbench: three-stop route planning, novice feasibility filtering and confirmed inventory/orb comparisons with declared numeric inputs.

The overlay is a separate click-through, nonactivating window. This pilot has no process attachment, game-memory reader, injection, game writes or generated gameplay input. Game recognition accuracy, normal-online compatibility, focus/DPI behavior and performance still require field evidence.

## Build and run

Requires Windows x64, supported Windows screen-capture/local OCR facilities and the official [.NET 10 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/10.0). The Windows projects target `net10.0-windows10.0.19041.0`. Scripts prefer an optional SDK at `local/tooling/dotnet`, otherwise an installed SDK. Restore uses Microsoft's Windows SDK .NET targeting pack and its WinRT projections; see [capture dependencies](src/NightreignCompanion.Capture/README.md).

```powershell
pwsh -File scripts/Build.ps1
pwsh -File scripts/Check-Offline.ps1
pwsh -File scripts/Start.ps1 -GameOverlay
```

Launch without **-GameOverlay** for the workspace. From the workspace, **设置与校准** opens the live setup, while **叠加到游戏** enters normal play. For manual selection choose the game window and matching installed OCR language, then follow [the field-test steps](docs/FIELD-TEST.md). Chinese UI requires a Chinese Windows OCR recognizer; the app reports its absence and does not install one.

The first game trial required focused OCR for translucent menu text. Small configured map/equipment regions now use deterministic preprocessing and selected names/effects are read separately, with source coordinates and unknown confidence preserved. Default full-frame regions still require setup. A stable results screen clears old-outing observations and calibration. Authorized operators can use the optional [local field-test bridge](docs/FIELD-TEST-BRIDGE.md).

Double-click [Start-Companion.cmd](Start-Companion.cmd) for normal desktop play. The launcher builds the host on first use. Run the build script again after updating source.

A clean checkout includes the original recommendation rules, source links, manual mode, WPF host, calibration tools and synthetic tests. Private item catalogs, symbol profiles, screen captures, extracted tables and optional OCR weights stay outside Git. Where coverage is missing the assistant can ask for confirmation or calibration. A source build alone does not recreate an owner's live recognition setup.

The **手动规划工作台** button opens the retained manual editor. Its original fixture is explicitly synthetic and cannot be overlaid on a captured game map. The live view accepts only a valid manual route with confirmed connections and coordinates. A changed workspace revision invalidates pending observations and geometry; reopening the unchanged view preserves its calibration. Global desktop commands do not constitute automatic game-menu detection.

The optional guide adapter and manual session format are described in [manual input and guidance](docs/MANUAL-INPUT.md). The prepared local pilot reads `local/knowledge/live-item-catalog.json` and keeps provenance in `live-source-index.json`. Those files and `novice-guide-evidence.json` are private inputs, absent from a fresh public clone. Missing catalogs remain an explicit gap.

## Specifications and validation

- [Ironeye coaching and acceptance cases](openspec/changes/expedition-coaching/spec.md)
- [Current offline completion](openspec/changes/complete-offline-companion/proposal.md)
- [Retained live-screen pilot](openspec/changes/live-screen-pilot/proposal.md)
- [Live-screen implementation design](openspec/changes/live-screen-pilot/design.md)
- [Field-test instructions](docs/FIELD-TEST.md)
- [Manual route/loot v0.2](openspec/changes/novice-route-loot/proposal.md)
- [Manual route/loot behavior](openspec/changes/novice-route-loot/specs/planner/spec.md)
- The v0.1 documents below retain the broader live-validation and per-move dodge gates. The current bounded screen pilot does not complete them.
- [Proposal](openspec/changes/companion-v01/proposal.md)
- [Behavior specification](openspec/changes/companion-v01/specs/companion/spec.md)
- [Technical design](openspec/changes/companion-v01/design.md)
- [Implementation and validation tasks](openspec/changes/companion-v01/tasks.md)
- [Current status](docs/STATUS.md)
- [Contribution and publication boundaries](docs/PUBLICATION.md)

The stack is C# / .NET 10 / WPF on Windows. The product UI is Chinese; development material is English. Keyboard/mouse and XInput controllers (including compatible Steam Input mappings) retain separate future pilot acceptance criteria.

## Data and reproducibility

The repository contains original code, documents and synthetic fixtures. Game assets, extracted lookup data, selected-window diagnostics and machine settings remain local and ignored.

Capture frames and landmark patches stay in memory by default. **保存诊断画面** explicitly saves one selected-window image and OCR metadata under `local/diagnostics/`; settings and confirmed name bindings are stored under `local/settings/`. Only visible or explicitly confirmed items can enter observed inventory. A dictionary of possible effects does not establish rolled effects or ownership.

The manual session importer validates structure, references and provenance labels atomically. The live label catalog preserves build/source identity and physical rows; it is not the stricter research-package importer planned in v0.1. Static labels do not establish drop rates, damage, usability or encounter success. See [validation evidence and limits](docs/VALIDATION.md).

[CombatLens](https://github.com/YarronE/CombatLens) is an upstream research tool, not a runtime dependency in this bootstrap. Existing workbench files are not modified by this project.

## License

Original repository content is licensed under [MIT](LICENSE). The license does not grant rights to the game, its assets, or third-party dependencies. This is an independent project and is not affiliated with the game's developers or publisher.
