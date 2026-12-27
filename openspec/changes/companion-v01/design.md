# Companion v0.1 technical design

Status: broader live design with remaining review/validation gates. Version 0.1, 2026-10-25. The authorized manual route/loot slice and updated novice behavior are specified in ../novice-route-loot; its design supersedes this document only within that bounded scope.

## Goal and scope

Provide destination and equipment choices in a separate Windows floating window, then enable real-time dodge cues only for individually validated attacks. The pilot covers normal expeditions and the standard Tricephalos encounter. Keyboard/mouse and XInput controllers, including Steam Input mappings that expose XInput, have equal acceptance requirements.

Excluded from v0.1: full-game attack coverage, exact GPS navigation without a verified traversability graph, a universal DPS optimizer, automated gameplay, accounts, cloud sync, and video-based reverse-engineering. No existing workbench or game file is changed.

## Architecture

Use C# / .NET 10 / WPF, Windows x64, with a pure managed decision core. Install the official .NET 10 SDK only when the implementation gate opens. OS API availability is checked at runtime rather than inferred from the presence of the SDK.

The host owns one non-activating topmost window. It has compact display and explicit editing modes. Compact display does not consume pointer input. A registered hotkey enters editing mode; Esc returns to compact mode. An explicit Show action and tray menu recover a hidden window. Borderless/windowed gameplay is the supported pilot arrangement; if an exclusive display prevents the window from appearing, use an ordinary side window and report that display limitation.

Use Windows.Graphics.Capture with the user's window picker for screen input. Keep a bounded latest-frame queue in RAM, with one recognition job and no frame backlog. Screen pixels are not written to disk. Route and equipment OCR run on request, not continuously during combat. A future local recognizer may use ONNX Runtime CPU inference; no game-specific model ships with the bootstrap. Its provenance, training inputs, and independent validation are gates before enabling a cue.

Input support uses RegisterHotKey for application commands and XInputGetState for supported controllers. Do not synthesize key events or call controller vibration APIs. Default commands are Ctrl+Alt+N for show/hide and Ctrl+Alt+E for edit/confirm. A controller chord, Back+Start held for 600 ms and released before retriggering, controls show/hide; A confirms and B returns only while the companion editor owns focus. Detect conflicts during the hardware trial; remapping lives in the compact setup dialog. Controller observation does not suppress the same buttons in the game, so editing is performed only at a player-chosen safe moment.

## Minimum interfaces

These are design contracts, not implemented symbols.

| Contract | Input | Output and required metadata |
| --- | --- | --- |
| ResearchPackageImporter | User-selected local package | Validated static catalog, schema version, source/build fingerprint, typed gaps |
| StateProvider | Session identity and selected observation source | Immutable StateSnapshot with monotonic timestamp, revision, field-level origin/confidence, and availability |
| AdviceEngine | Research catalog, compatible StateSnapshot, player objective | Destination/build advice with reason, prerequisites, source references, gaps, and input revision |
| CueScheduler | Validated move profile, fresh action observation, input calibration | At most one cue per attack occurrence, or an explicit suppression reason |
| InputObserver | Keyboard/mouse or supported XInput input | Application commands; local timestamped calibration events only when calibration is active |

A snapshot groups expedition/map, character/target, owned equipment/effects, and combat observation. Each field can be known, unknown, stale, or conflicting. A source reference retains package identity, source category, table identity plus physical row when applicable, and the specific field. Native IDs alone do not distinguish duplicate rows.

Use one monotonic session clock; retain native animation time separately. Do not compare UTC timestamps with native animation time. Every advice or cue result carries session ID and input revision. Results from a previous session, source, target, or revision are discarded.

## Static data import

Import only local paths selected for this project. Verify the package schema, declared relative paths, hashes, and table shape before using any rule. Reject traversal, symlinks escaping the package, duplicate ambiguous identities, missing dependencies, and schema mismatches without partially activating the import. Keep the last validated catalog for offline inspection; it does not authorize live advice for a different game version.

Do not copy real packages into the public repository. Store private derived indexes under local/. Bind every enabled rule to the exact compatible research/build identity. A future patch requires revalidation, not an automatic nearest-version match.

Current research can establish configuration references and some static animation events. It does not yet establish a navigable world graph, actual loot probabilities, all effect scope/stacking, or safe live dodge windows. Preserve those gaps explicitly.

## Obtaining session state

Start with manual confirmation, then screen observation. Process reading is optional and disabled by default. Its capability probe may use documented ordinary read permissions only after approval of the probe. It must not request debug privilege, install a driver, inject code, change launch/protection settings, or force access after denial.

A successful read is not evidence that an address or field has the claimed meaning. The reader needs a version-bound field map, independent plausibility checks, and verified semantics. No such map exists in this bootstrap.

The setup dialog collects character, target, day, current objective, and input type. The player can open the in-game map or equipment menu, request capture, and confirm ambiguous observations. Confirmation pins a value only until an observable change or explicit update. It does not turn a screen-derived guess into a configuration fact.

Map changes, a new day, equipment changes, or changed relics invalidate their dependent advice. When information conflicts, ask for confirmation through a short inline prompt. Never overwrite a confirmed value silently with lower-confidence OCR. A stale map cannot keep producing a confident next destination.

Provider loss cancels pending cues immediately. The floating window shows the last manual values as needing refresh, with confirmation still available. Source recovery creates a new revision; it cannot resurrect an old cue.

## Destination advice

The player confirms the current place and revealed destinations. Treat the loaded static pattern as possible configuration until observations identify the current expedition. Unknown coordinate frames never get stitched by visual proximity.

Use a lexicographic priority, not an unexplained numeric score:
1. Remove visited, explicitly unreachable, expired, or incompatible destinations.
2. Prefer a verified destination that addresses the player's selected immediate deficit: recovery, usable equipment, or upgrade.
3. Prefer lower verified encounter burden among equally useful candidates.
4. Use travel cost only for a measured, compatible graph. Otherwise preserve the player's confirmed adjacency/order and show ties as alternatives.

Show one recommended destination and at most two alternatives. A short sequence of up to three stops requires verified edges or player-confirmed adjacency and is labeled accordingly. Without that evidence, show separate destinations without connecting path lines, time estimates, or an optimal-route claim. After reaching or skipping a destination, revise advice from the new state. Unknown reward contents are displayed as unknown, not inferred from pool membership.

## Equipment and build advice

Require the actual item and rolled effects to be confirmed before comparing them. Relics, character, target, and relevant equipment form the context. Resolve readable names through a versioned local dictionary; unresolved names remain IDs with a confirmation request and are not silently translated.

Each recommendation is one of use-as-main, keep-for-effect, offer-to-teammate, or unresolved. First check known applicability and effect scope. Prefer improvements supported by explicit rules and the player's stated deficit. A recommendation to keep an item for its effect requires evidence that the effect works in the intended held/equipped slot; it cannot follow merely from ownership. A teammate suggestion requires supplied teammate context.

Display the decisive reason and any required condition. Unknown stacking, conditional triggers, or weapon usability produce an unresolved comparison. Do not add candidate-pool entries together, count all inventory effects as active, or present an unverified damage multiplier as DPS. Replacing an item recomputes all recommendations that depended on it.

## Dodge cue lifecycle

The local candidate list begins with two static animation samples from the standard Tricephalos body. Exact IDs and provenance remain in the private research register. They are candidates, not supported attacks. Other variants, split bodies, and unknown phases do not inherit support.

A MoveProfile must specify validated identity, phase recognition method, start and continuation signals, timing model, supported speed/distance conditions, cancellation signals, calibration, and supporting trial IDs. Enabling it requires both resource evidence and independent live runtime timing evidence. Static TAE windows alone are insufficient. Screen recognition can identify a candidate phase but cannot create missing ground truth.

The scheduler progresses idle -> candidate -> tracking -> cued -> recovery. An occurrence ID prevents duplicate cues. Loss of visibility, ambiguity, phase/target change, cancellation, provider failure, or a missed deadline returns to idle without a cue. Combat observations older than 100 ms are suppressed initially; this is a conservative implementation bound to validate, not a measured game property.

The UI may display a preparation signal only for a validated profile and may emit a short beep at the calibrated response point. It does not promise invulnerability. Calibrate human response and acquisition/output latency separately for keyboard/mouse and controller. Cancel if the measured latency leaves no usable lead time. Record issue-to-output latency independently of the predicted impact timestamp.

No supported profiles are shipped by default. If independent live timing cannot be obtained under normal online conditions, retain the feature as unavailable, document the blocker, and continue route/build work. Do not substitute a rehearsal timer and report the real-time goal as complete.

## Persistence and failure behavior

Store local settings and confirmed expedition notes in an ignored, versioned local directory. Write atomically. Save explicit player choices; do not persist frame buffers or process snapshots. A new expedition starts with combat state cleared and asks before reusing manually entered character/relic context.

Invalid configuration opens the setup dialog with defaults and preserves the corrupt file for local inspection. An unavailable capture API leaves manual functions usable. Game exit or a closed capture window releases capture resources and clears cues. Closing the companion terminates background polling and releases hotkeys.

## Acceptance gates

| Gate | Required evidence |
| --- | --- |
| Bootstrap | Explicit staged-file audit, valid local document links, MIT file, no private data, matching local/remote main SHA |
| Capability probe | Actual normal-launch observations, source failure behavior, available/missing fields, exact versions; no inferred EAC approval |
| Route/build pilot | Actual-input versus pool distinction, changing-day/map/equipment invalidation, ambiguous OCR correction, source loss, duplicate IDs and mismatched package rejection |
| Per-move cue | At least 50 independent live occurrences per move, including at least 25 per input class; an additional 30-minute negative trial with unsupported/occluded/cancelled moves |
| Device and display | Keyboard/mouse plus a real XInput/Steam Input controller; focus, hide/recover, unplug/reconnect, alt-tab, 1080p and 1440p/DPI changes |
| Performance | Record the host/hardware and capture/output latency; compare matched normal gameplay with the companion on/off and report median/P95 frame time |

Proposed per-move release thresholds are precision >= 98%, recall >= 80% within the declared eligible conditions, no known stale or post-deadline cues, and no more than one false cue in the 30-minute negative trial. Report denominators, ineligible cases, and uncertainty. These are pilot targets, not measured achievements or guarantees. Timing truth must be recorded independently through the allowed runtime evidence method; absent that evidence, the gate fails.

Initial performance targets are capture-to-cue P95 <= 100 ms and <= 5% increase in median/P95 game frame time in a matched test. If game frame timing cannot be measured reliably, mark performance unverified rather than passing it. Avoid claiming zero impact.

## Rollout and review

Bootstrap publishes documents only. After approval of this design, implement the capability probe and a synthetic host demonstration, then route/build, then each validated move. Keep experimental cues disabled until their gates pass. Do not cut a player release from a documentation or synthetic-only milestone.

The owner's local visual sketch reviews compact display, manual confirmation, and unavailable-cue states. It is a labeled design artifact, not evidence of a working overlay.

Technical references: [Windows capture](https://learn.microsoft.com/en-us/windows/apps/develop/media-authoring-processing/screen-capture), [ReadProcessMemory](https://learn.microsoft.com/en-us/windows/win32/api/memoryapi/nf-memoryapi-readprocessmemory), [XInput](https://learn.microsoft.com/en-us/windows/win32/xinput/getting-started-with-xinput), and [.NET support](https://learn.microsoft.com/en-us/dotnet/core/releases-and-support).
