# Offline companion behavior

## ADDED Requirements

### Requirement: Offline end-to-end workspace
The assistant SHALL start without a game window and offer session setup, destination planning, equipment/candidate inspection, private source browsing and test readiness. It MUST label constructed demonstrations and keep them out of live map overlays.

#### Scenario: Complete an authored outing
- WHEN the player starts an empty outing, supplies actual/manual observations, selects character, target, objective and readiness, and adds destinations/equipment
- THEN the assistant computes supported advice, allows progress and acquisition confirmation, and can save/reload the local session without changing provenance into game observations.

#### Scenario: Demonstration and live capture
- WHEN a demonstration is selected
- THEN its synthetic status is persistent and its coordinates are never sent to a real map.
- WHEN the player opens the game connection view
- THEN the retained real-window observation/calibration workflow remains available and synthetic state is not silently transferred.

### Requirement: Verifiable private research bundle
The assistant SHALL validate the complete selected bundle before activation, retaining source/build identity, file hashes, distinct physical rows and evidence gaps.

#### Scenario: Valid static material
- WHEN a manifest and all required source/payload files have compatible schema, identity, lengths and hashes
- THEN the complete bundle becomes available for offline search/inspection and records its verification result.
- AND static weapon/effect/pattern records do not establish ownership, active effects, exact drops or traversal.

#### Scenario: Invalid or changed material
- WHEN any dependency is missing, changed, escapes its allowed root, duplicates an identity ambiguously, or fails its schema/row checks
- THEN activation fails atomically with an actionable report and the previous valid offline state remains usable.

### Requirement: Destination advice with evidence gaps
The assistant SHALL consider newcomer feasibility before reward utility and provide a primary destination with at most two alternatives when destination evidence supports a choice.

#### Scenario: No measured graph
- WHEN useful confirmed destinations exist but an edge or travel/clearance duration is unknown
- THEN show supported destination choices with reasons and missing evidence, without a precise connected route, arrival time or optimality claim.
- AND unknown encounter readiness remains withheld rather than treated as easy.

#### Scenario: Progress and context change
- WHEN the player arrives, completes, skips or restores a destination or changes day, map, target, readiness or equipment
- THEN dependent advice is recomputed from a new state revision and previous geometry/pending cues are invalidated.
- AND completing a destination alone does not fabricate its reward or a level gain.

### Requirement: Actual equipment and candidate workflow
The assistant SHALL support explicit physical inventory instances and common ground/shop/orb candidate evaluation, preserving actual effects and unknown scope/stacking/conditions.

#### Scenario: Candidate inspection and acquisition
- WHEN a player selects an actual candidate
- THEN show its source and role/weapon intent/target fit, existing comparison evidence, unknowns and a conditional usable tactic.
- WHEN acquisition or replacement is explicitly confirmed
- THEN update the correct physical item and active position, honor known capacity, and invalidate prior candidate advice.
- AND a shop candidate without known price/currency does not establish affordability or an automatic purchase decision.

### Requirement: Cancellable evidence-gated cue runtime
The assistant SHALL implement occurrence deduplication, revision and source binding, monotonic-time freshness/deadline checks, cancellation and device-specific profile gates.

#### Scenario: Unsupported profile
- WHEN only static events exist or either required identity, timing, calibration or validation evidence is absent
- THEN live output remains disabled with the missing evidence stated.

#### Scenario: Eligible occurrence and interruption
- WHEN a completely validated synthetic test profile and fresh eligible observation agree
- THEN schedule at most one output for that occurrence.
- WHEN the source/revision/target changes, cancellation/occlusion occurs, time regresses or the reaction deadline is missed
- THEN cancel output; recovery cannot resurrect the prior occurrence.

### Requirement: Recoverable desktop control
The assistant SHALL provide show/hide and edit/recovery commands, tray access, explicit shortcut failure status and optional read-only XInput observation.

#### Scenario: Desktop recovery
- WHEN the workspace is hidden, a shortcut conflicts, or a controller disconnects
- THEN a normal application/tray recovery path remains available and no game input is generated or intercepted.
- WHEN the assistant closes
- THEN polling, hooks, hotkeys, tray resources and owned windows are disposed.

### Requirement: Truthful acceptance status
The assistant SHALL separate software checks, static source verification and actual game/device/display/performance acceptance.

#### Scenario: Prepared offline build
- WHEN the owner inspects readiness
- THEN list implemented workflows and pending real-menu recognition, pan/zoom, backpack/orb, focus/DPI, real-controller and performance checks without converting synthetic or replay evidence into live passes.
