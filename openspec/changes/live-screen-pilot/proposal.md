# Live screen field-test pilot

Version 0.3, 2026-10-25. The owner explicitly requested a basic build that connects to the real game picture, recognizes map visibility, visible orb rewards and current inventory, aligns the route on the map, and gives equipment/tactic advice after orb interaction. The owner will enter the game for field testing after development. This request authorizes screen capture and this implementation slice; it does not authorize process access, game writes, input synthesis, online-compatibility claims, dodge cues or publication.

## Change and value

Replace the manual-only observation boundary with a user-selected window capture source, local OCR, a conservative scene/state observer and a calibrated overlay. Keep the existing decision core and manual fallback. Deliver a launchable basic field-test build with an in-app connection/calibration workflow and local diagnostics, rather than claiming an untested universal recognizer.

First-time setup may select language, capture window, OCR regions and map anchors. Recognition is automatic after setup; low-confidence names and map correspondence remain confirmable. Hidden inventory/effects cannot be reconstructed from a single picture. Only actual visible item details or prior confirmed observations can enter current-state advice.

## Scope

Windows.Graphics.Capture of one explicitly selected application window; Windows local OCR; scene hysteresis for map, loot, inventory and unknown; visible item catalog resolution; short advice display; affine map alignment to supplied real route coordinates; invalidation on stale frames, resize, changed content/map transform and source loss. Screens stay in memory by default. Local settings and text diagnostics are ignored; saving a diagnostic image is a deliberate user action.

The first field trial must establish actual Chinese game UI anchors and item/affix OCR quality. The build exposes correction/calibration tools for those unknowns. Synthetic scene/OCR tests and capture of the application's own test window do not establish game recognition or online compatibility.
