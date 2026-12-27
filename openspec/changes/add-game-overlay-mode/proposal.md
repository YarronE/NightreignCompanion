# Make the game overlay the normal play surface

## Why
On 2026-11-04 the owner clarified that the assistant should display directly over the game. The v0.4 workspace is a standalone editor; the existing transparent surface appears only for a calibrated map or a loot scene. Entering normal play leaves the owner looking at setup windows instead of an attached assistant.

## What changes
- Add a primary game-overlay entry that connects the selected game, hides setup windows and displays a compact in-game status/advice card.
- Follow the selected game client bounds independently of OCR; hide on another foreground application, minimize, close, identity loss or manual toggle.
- Reuse the validated map projection and fresh loot/inventory observations, with concise card content and no stale recommendations.
- Route global show/hide and editing commands to the attached overlay and recoverable settings respectively. Retain manual/offline authoring and publication boundaries.

## Acceptance
The owner can enter overlay mode without leaving a large editor over the game. Overlay windows do not activate or consume pointer input. Target movement and loss are covered by own-window checks; real game/display acceptance remains explicit.
