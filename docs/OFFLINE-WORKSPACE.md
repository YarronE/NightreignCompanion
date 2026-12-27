# Offline workspace and acceptance

Version 0.4, 2026-11-04. This build is prepared locally for the owner's later game trial. Source-level workflows are implemented; only recorded field evidence establishes game recognition, display behavior or encounter usefulness.

## Running without the game

Launch the executable normally or use `scripts/Start.ps1` without `-GameOverlay` for the complete workspace. Since v0.5, the normal `Start-Companion.cmd` launcher instead attempts game mode and keeps setup if no unique game is found. **新建空白局** starts without owned weapons, candidates, known readiness or a confirmed location. **体验合成演示** explicitly opens invented values and a diagram; a saved demonstration is not automatically resumed as a real outing.

1. Under **路线与本局**, confirm character, map/day, target tag, preferred weapon, known readiness, time/reserve and actual capacity. Empty numeric fields mean unknown. The current initial scope is newcomer normal expeditions with source-supported standard Tricephalos guidance; `holy` is a guide counter tag, not a universal boss rule.
2. Add actual destinations with their evidence and known encounter conditions. Unknown combat requirements withhold that encounter. Manually entered planning priorities are preferences, not native rewards, probabilities or success thresholds. Confirm current location through **我已到达**. Add only genuinely confirmed directional connections.
3. The planner shows at most three timed stops when required evidence exists. Missing graph/time instead yields one useful destination and at most two alternatives, without a line or ETA. Complete, skip or restore locations separately; completion does not grant assumed drops, levels or flasks. Changing map/day clears old location/edge/progress records.
4. Under **背包与选择**, record actual physical items, positions and visible effects. A native catalog selection retains a separate native ID/table/physical-row/fingerprint binding. Same-name physical weapons remain distinct. Unknown complete effect coverage blocks a confident numeric replacement.
5. Set ground/shop/orb context before adding a candidate. Known per-item origin survives save/load and cannot be changed to evade purchase confirmation. **已获得，记录到背包** is an explicit acknowledgement of a completed game action; the app never buys, picks up or discards a game item. Unknown capacity rejects acquisition, and full capacity requires the exact discarded instance. Unknown shop money is not affordability evidence.
6. **遗物与配装条件** stages actual relics, sourced conditional tactics and optional teammate context. Unknown relic scope/stacking/condition remains unresolved. Advanced main/offhand/carried/team advice is separate from the limited known-component comparison. A tactic's activation state can be corrected through the item's details.
7. **保存会话** writes a complete `.workspace.json` with session and build context together. **打开会话** validates everything before replacing the current workspace; old manual JSON remains importable with its missing build context stated. Local auto-resume uses a session plus canonically hash-bound context sidecar. Invalid local sessions/settings are preserved where readable and fall back visibly.

## Static evidence

The **配置与攻略** tab validates a selected private manifest, then searches native labels/IDs/families and exposes raw fields with table/physical-row provenance. **查看已整理攻略依据** opens the existing local guide catalog. The optional guide-to-session adapter is still documented in [manual input](MANUAL-INPUT.md); its declared planning weights do not become extracted game values.

The prepared bundle has 21,706 facts and 37 dependency snapshots. Source hashes and physical fields/labels are verified, including version-filtered ItemLot exports. Default UI import verifies copied snapshots and expressly does not reread arbitrary original paths. It does not identify the current expedition, actual loot, effect activation, a traversable world graph or final DPS. See [offline data](OFFLINE-DATA.md).

## Desktop and live connection

Ctrl+Alt+N toggles the workspace and Ctrl+Alt+E opens editing. The tray provides recovery/exit; shortcut failures are visible and no-recovery hiding falls back to the taskbar. Remapping and optional XInput observation are saved locally. The Back+Start chord requires 600 ms and release before reuse. A/B are application commands only while the editor is foreground. No gameplay input, button suppression or vibration is generated.

**设置与校准** opens the retained real-window capture view; **叠加到游戏** hides setup and enters the attached play surface. A valid manually confirmed route is transferred for three-landmark calibration; synthetic coordinates are withheld. Session dependency changes invalidate the old observation/occurrence and geometry. Reopening an unchanged view preserves calibration. Escape/cancel restores staged map editing; undo removes the last landmark. The live view's candidate source is explicitly selected by the player, not inferred as truth. See [game-overlay controls](GAME-OVERLAY.md) for the context-sensitive shortcuts.

**读取已确认的实机背包** merges only observations with explicitly assigned held/carried positions after confirmation that they belong to this outing. It retains original frame times and partial-coverage gaps, does not delete unseen old items and preserves detail-only identity limitations.

## Verification and next trial

Run `pwsh -File scripts/Check-Offline.ps1`. It builds Release, checks Core/Vision/private-data/desktop behavior, and exercises the retained manual/live host and complete workspace. When the prepared manifest exists, actual static bundle validation is included. Own-window tray/hotkey and synthetic input checks do not validate a physical controller or a game menu.

The **准备实测** tab and [field test](FIELD-TEST.md) retain pending fresh map close/reopen and pan/zoom, changed inventory, an actual resolved ground/shop/orb acquisition, focus/DPI/multimonitor, real controller and performance checks. Only existing selected starter-weapon/Results observations and the owner's earlier static map alignment confirmation are live evidence so far.

The cue scheduler is implemented and tested for evidence gates, exact context, occurrence deduplication, cancellation, freshness and reaction deadlines. Production profiles are empty. Static animation events do not enable a live sound. Per-move independent live timing/calibration trials remain mandatory; do not describe the unavailable production cue as a completed dodge feature.
