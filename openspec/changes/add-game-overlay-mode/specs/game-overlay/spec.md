# Game-attached presentation

## ADDED Requirements

### Requirement: Enter and recover game mode
The app SHALL provide a primary overlay command. It SHALL bind only an explicitly selected window or a uniquely identified Nightreign window. Successful connection SHALL hide setup and display the attached surface when the game is foreground. Failure SHALL retain usable settings and an actionable message.

#### Scenario: Play and edit
- WHEN overlay connection succeeds and recovery is available
- THEN setup windows are hidden and a compact card remains available over the selected game.
- WHEN the edit shortcut or tray recovery is used
- THEN settings can be reopened without ending capture or losing unchanged calibration.
- WHEN no game or multiple unselected matching games exist
- THEN no arbitrary window is connected and setup remains visible.

### Requirement: Target-bound, nonactivating display
The overlay SHALL remain click-through, nonactivating, absent from the taskbar and limited to the selected game client. It SHALL follow movement independently of OCR and SHALL NOT repeatedly activate the game.

#### Scenario: Visibility and lifecycle
- WHEN another app becomes foreground, the selected window is minimized/closed, identity changes, capture stops or the player hides the overlay
- THEN the overlay hides and no old card or route covers another app.
- WHEN the same eligible game returns foreground
- THEN the enabled overlay returns at its current client bounds.
- WHEN the assistant closes
- THEN overlay following and capture stop and the surface is closed.

### Requirement: Fresh concise content
The card SHALL show connection/character and next supported action during ordinary play, map/calibration status on the map, and fresh visible equipment/candidate guidance in their scenes. Source gaps SHALL stay explicit. Route lines still require valid real calibration.

#### Scenario: Stale or unrecognized screen
- WHEN current observations are missing, stale, mismatched, paused or being edited
- THEN no candidate recommendation or route is reused as current; only a truthful waiting/status card may appear where eligible.
- WHEN a map is uncalibrated or projection fails
- THEN the line is withheld while the card gives the calibration action.

### Requirement: Controllable presentation
The app SHALL retain a settings entry for card position, opacity and scale, with bounded validated values saved locally. The show/hide shortcut SHALL control the overlay while game mode is active, and edit SHALL recover settings. Recovery failures SHALL retain a normal taskbar path.

#### Scenario: Hotkey and layout
- WHEN an overlay toggle command arrives
- THEN its enabled state changes once and capture continues.
- WHEN a configured position/scale would exceed client size
- THEN the card fits within the client instead of drawing offscreen.
