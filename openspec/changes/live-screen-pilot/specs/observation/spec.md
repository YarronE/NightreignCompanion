# Live observation requirements

## ADDED Requirements

### Selected-window input

- WHEN the user connects a listed window THEN acquire that window through Windows.Graphics.Capture, without process memory access, game modification or generated input.
- WHEN minimized, closed, inaccessible, resized incompatibly or stale THEN withhold observations and hide dependent overlay/advice.
- WHEN the source is replaced or disconnected THEN cancel its recognition job; results from an older capture generation cannot update the current session.
- WHEN the overlay is shown THEN exclude companion windows from capture where supported and maintain nonactivation and click-through styles.

### Automatic scene transitions

- WHEN repeated fresh observations satisfy the selected map profile THEN enter map state automatically and permit aligned route rendering only with valid calibration.
- WHEN map anchors disappear, other scene anchors appear or observations age out THEN hide the route; a hotkey must not be the detector.
- WHEN loot/inventory anchors and visible names stabilize THEN extract a new candidate/owned-item observation with its frame identity, regions and uncertainty.
- WHEN the same orb panel persists THEN update the existing advice instead of repeatedly accepting or duplicating an item.
- WHEN OCR cannot resolve an item or actual rolled effects THEN request correction and never substitute all possible effects from a catalog.
- WHEN only one selected inventory item's details are visible THEN state that coverage; do not claim a complete refreshed six-slot inventory.
- WHEN loot is observed THEN do not mark it owned until a later inventory observation or an explicit player confirmation.

### Route alignment

- WHEN at least three non-collinear known map-to-frame anchors are confirmed THEN solve and validate an affine mapping with finite coordinates, residual/error bounds and capture/map identity.
- WHEN the map is moved/zoomed, the window is resized, or anchor matching becomes unreliable THEN withhold the route and request/recover alignment; never leave stale line geometry.
- WHEN game-client physical coordinates are mapped to WPF DIPs THEN account for monitor DPI and selected client bounds.
- WHEN real map nodes/connectivity are absent THEN provide an explicit first-map calibration/point-entry workflow; do not align the old synthetic diagram on the game.
- WHEN only ordered manually confirmed landmarks are available THEN label the displayed line as a landmark connection, with no terrain-path or optimality claim.

### Advice and field testing

- WHEN a physical loot item, selected character, confirmed current inventory and sufficient sourced rules resolve THEN automatically show weapon/tactic advice, without requiring the player to import a JSON on every orb.
- WHEN contextual rules or item details are missing THEN show usable partial identification and the specific missing input, with manual correction available.
- WHEN a live scene closes or the capture is lost THEN hide or mark its advice stale; no old recommendation remains presented as current loot.
- WHEN the user requests a diagnostic snapshot THEN save only that selected-window image into an ignored local diagnostics folder, with timestamp/size/version text; no continuous recording or cloud upload.
- WHEN software checks pass THEN report their exact scope separately from the owner's upcoming game trial.

### Real-frame OCR corrections and outing boundaries

- WHEN full-frame OCR misses configured small menu/name regions THEN perform bounded focused passes over the same immutable frame, using deterministic native, contrast-inverted or Otsu light-text processing; preserve original target/generation/frame/time/coordinates and unknown confidence.
- WHEN focused and full-page results have different provenance THEN reject merging; an empty crop must not erase existing visible evidence.
- WHEN an actual stable results header appears THEN hide dependent advice and clear prior-outing owned observations and map calibration once.
- WHEN the player explicitly confirms the current fresh loot occurrence THEN acknowledge that occurrence; after two distinct spaced fresh closed observations, a later identical item can form a new occurrence. One occluded, stale or repeated frame cannot rearm it, and an unconfirmed candidate remains unowned.

### Field snapshot pairing

An explicitly requested diagnostic snapshot may use the last completed, fresh frame/OCR pair while a newer recognition pass is running. Require exact target, capture revision, capture timestamp and profile revision, plus the existing current-source and freshness gates. A busy recognizer alone does not invalidate a completed pair. Mismatched or stale evidence must remain rejected; no unrequested image persistence is added.
