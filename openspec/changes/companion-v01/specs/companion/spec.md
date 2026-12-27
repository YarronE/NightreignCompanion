# Companion behavior specification

Status: broader live specification. The 2026-10-25 manual route/loot change in ../../../novice-route-loot implements a bounded subset; automatic observation, controllers, live encounters and cues remain open. Consult that change and docs/STATUS.md for current evidence.

## ADDED Requirements

### Requirement: Independent operation and normal online use

The companion SHALL run outside the game and SHALL NOT modify game files, generate gameplay input, inject code, or change launch/protection settings.

- WHEN ordinary process access is denied or unsupported THEN disable that provider without repeated forced attempts; retain manual route/build workflows.
- WHEN the game exits or the provider stops THEN cancel pending cues and show that observations need refresh.
- WHEN a normal-online trial succeeds THEN report its exact tested scope without asserting future or official compatibility.

### Requirement: Evidence-bound local import

- WHEN a package is imported THEN verify schema, source/build fingerprint, referenced files, physical row identity, and dependency integrity before activating advice.
- WHEN the game or package identity mismatches THEN disable dependent live rules and preserve offline inspection.
- WHEN a candidate pool contains multiple effects THEN expose them as candidates, never as concurrently owned or active effects.
- WHEN two records share a native ID THEN preserve their distinct physical rows.

### Requirement: Confirmable state

- WHEN screen recognition is ambiguous or conflicts with a confirmed value THEN request correction before issuing dependent advice.
- WHEN the day, location, inventory, relics, or target changes THEN invalidate dependent results.
- WHEN old work completes after a session/revision change THEN discard it.
- WHEN capture is unavailable THEN permit explicit manual entry with source labels.

### Requirement: Destination decisions

- WHEN confirmed destinations can address a selected need THEN show one primary suggestion, at most two alternatives, and the decisive reason.
- WHEN edge connectivity or cost is unknown THEN show destination choices without a precise route or arrival time.
- WHEN a destination is completed or skipped THEN recompute the remaining advice.
- WHEN current location or map identity is uncertain THEN require confirmation before an automatic recommendation.

### Requirement: Actual-equipment comparisons

- WHEN equipment and actual effects are confirmed THEN evaluate them against character, relics, target, and objective.
- WHEN the effect's active slot, stacking, condition, or applicability is unresolved THEN mark that comparison unresolved instead of producing a numeric DPS claim.
- WHEN recommending an item for a teammate THEN require that teammate's relevant context.
- WHEN an item is replaced THEN remove results that relied on its effects.

### Requirement: Validated, cancellable cues

- WHEN a profile has only static event timing THEN keep it disabled for live cues.
- WHEN a validated profile and a fresh eligible observation agree THEN schedule at most one cue for that occurrence.
- WHEN the action is cancelled, obscured, stale, ambiguous, out of calibrated conditions, or from an unsupported variant THEN remain silent and cancel scheduled output.
- WHEN latency leaves no usable reaction lead time THEN suppress the cue.
- WHEN validation is incomplete for either keyboard/mouse or controller THEN do not describe both as supported.
- WHEN no live timing ground truth is available THEN report the dodge feature unavailable, while allowing independent route/build delivery.

### Requirement: Recoverable floating UI

- WHEN compact mode is active THEN the companion SHALL NOT steal focus or block pointer input.
- WHEN the user enters editing mode THEN provide explicit confirmation/cancellation and a return to compact mode.
- WHEN a hotkey conflicts or a controller disconnects THEN keep recovery available through the tray/menu.
- WHEN display mode prevents an overlay THEN provide a normal side-window fallback without injecting into the renderer.

### Requirement: Local data and truthful status

- WHEN processing live frames THEN keep a bounded in-memory queue and discard obsolete frames.
- WHEN persisting settings or validation events THEN exclude frame recordings, memory dumps, and secrets from public Git and releases.
- WHEN showing a demonstration THEN label synthetic data and distinguish it from tested live features.
