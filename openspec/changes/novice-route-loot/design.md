# Manual novice prototype design

Version 0.2. Implementation is authorized for the manual prototype by the owner's 2026-10-25 continuation request. No new visual theme is introduced: reuse the v0.1 black/cool-blue float and map emphasis. This is an engineering extension of the existing local sketch.

## Scope and sequence

Build route and equipment decisions as .NET 10 libraries first, then an independent WPF editor and transparent topmost display. Use package-free console acceptance checks to avoid adding dependency downloads just for a test framework. The SDK is installed from Microsoft into ignored local/tooling, with its published SHA512 checked; no machine-wide installation is required.

The map drawing is a normalized, manually confirmed diagram. A line between confirmed endpoints represents their supplied connection; it is not turn-by-turn navigation or an exact in-game terrain trace. Importing game-map pixel geometry and calibrating it to the real map are future work. Position/resize the separate overlay to inspect the supplied diagram; the prototype must label its source. It must not fabricate a real map background.

The WPF host has a conventional recoverable editor and a separate click-through overlay. Ctrl+Alt+N toggles manually confirmed map visibility, Ctrl+Alt+E restores the editor, and Esc closes the displayed overlay while the editor is focused. Changing input invalidates overlay geometry. Native window styles enforce non-activation and pointer transparency; WPF visual hit testing alone is insufficient. Unregister hotkeys and close the overlay at shutdown. No global gameplay key interception is used.

## Inputs and contracts

The core owns immutable records and pure engines; the host adapts form controls to them. A single session JSON document includes schema version, source mode (synthetic/manual), map identity, day, current node, confirmed directed edges, normalized positions, node reward components, prerequisite evidence, player readiness, selected character and target, held equipment, orb candidates, and source references. Use an explicit source dictionary with per-rule references. Reject unknown schema versions, duplicate IDs, missing source references, nonfinite/out-of-range geometry, negative times/values and invalid graph endpoints. The importer reads JSON only and follows no filesystem references.

Version/build strings can be unknown for community guidance and manual observations. That absence is a visible gap and prevents claiming current-patch validation. This prototype has no extracted-package activation and does not stand in for the stricter v0.1 research importer.

## Route policy

Filter feasibility before search. For every encounter use known minimum level, upgrade and healing prerequisites, a known novice burden, and any expert-only restriction. Those conditions are evidence-backed suggestions, not guarantees or universal game thresholds. Unknown prerequisites mean the node is not recommended. Current readiness stays fixed throughout the plan: the engine never assumes a weapon drops or awards future resources to unlock a later fight.

Enumerate connected simple paths of up to three eligible reward stops. Account for supplied travel seconds, clearance seconds and a reserve; all must be known to form a timed plan. Unvisited transit nodes with encounters must pass the same feasibility conditions. Unknown connections yield unconnected alternatives. Global search may choose a lower immediate reward when its follow-up is more useful. A bounded three-stop horizon avoids an expert full-map itinerary.

The implementation searches reward sequences using the shortest confirmed feasible transit connection for each next stop. It does not enumerate every longer alternative transit path, so no exhaustive dense-graph optimum is claimed. Completed nodes can carry a connection without repeat reward/clearance; skipped nodes have no reward and retain original fight conditions and cost.

Calculate an additive transparent planning score from broad value (explicit node component sum), target-counter utility and preferred-weapon utility. Use different declared weights for the three objectives. Cap repeated tag benefits across the route and against actual held coverage. Lower verified encounter burden and time break ties. Values are authored planning units, not extracted drop rates. Node weights and community heuristics must be tuned through actual novice play later.

## Equipment policy

Evaluate only confirmed physical items and rolled effects. Candidate pools never become inventory. Compare weapon base utility, selected character fit, counter coverage and the desired weapon family. Every scored component must be supplied and source-bound; the engine does not infer universal damage from weapon names. Treat a main-hand candidate as held for the proposed comparison and keep other item activation positions explicit. Effects may activate in hand, equipped or carried only when that scope is explicitly confirmed. Unknown stacking/conditions remain gaps.

Show a concrete, source-bound short tactic from the candidate's character-appropriate play-style record. Do not invent a combo based on a score. If no supported tactic exists, request confirmation and leave that part unresolved. Keep a useful old item for a passive only if the active position is supported; no teammate recommendation without teammate context.

InventoryCapacity and its source references must be confirmed independently of the software collection-size limit. With a free slot, moving the old main weapon to carried position triggers full effect recalculation. With a full confirmed inventory, the bounded prototype compares dropping the old main weapon and adding the candidate, removing all old-weapon effects; the editor labels that discard explicitly. It does not choose a different item to discard. Unknown capacity leaves replacement unresolved. A tactic has a separate Condition field; descriptive condition text is insufficient to assert it is satisfied.

## Verification and remaining work

Synthetic tests cover hard fights defeating reward, unknown prerequisites, disconnected edges, expert exclusion, time budget, target/preference switches, duplicate objective rewards, fixed readiness, actual versus pooled loot, inactive effects, unknown stacking and importer rejection. Host checks cover editor load, changing inputs, route/map toggles, candidate acceptance and window styles. Distinguish an in-process WPF smoke test from a real desktop/game trial.

Automatic map/orb detection, real map alignment, OCR, real controller input, static package import, full character/effect semantics, online trials and successful novice runs remain unvalidated. Dodge cues remain unavailable. Do not mark the full v0.1 pilot complete.

Official implementation references: [WPF topmost windows](https://learn.microsoft.com/en-us/dotnet/api/system.windows.window.topmost?view=windowsdesktop-10.0), [layered window styles](https://learn.microsoft.com/en-us/windows/win32/winmsg/extended-window-styles), [.NET downloads](https://dotnet.microsoft.com/en-us/download/dotnet/10.0).
