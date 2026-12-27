# Novice route and loot behavior

## ADDED Requirements

### Requirement: Novice feasibility before route value

- WHEN an encounter requires more confirmed levels, weapon upgrades or healing charges than the supplied player state THEN exclude it with an actionable reason.
- WHEN required encounter conditions or player readiness are unknown THEN withhold that encounter; never infer a success probability.
- WHEN a branch is marked expert-only, visited, skipped, unreachable or for a different day THEN exclude it.
- WHEN the current state satisfies every stated prerequisite THEN say it meets those prerequisites, without promising a win.
- WHEN remaining time or any traversal/clearance cost is unknown THEN do not produce a timed optimal-route claim.

### Requirement: Bounded connected sequence

- WHEN map identity, current location, eligible nodes and compatible confirmed edges are present THEN search sequences of at most three stops within the supplied time budget, including encounter cost and a reserve.
- WHEN an intermediate stop is infeasible THEN never draw a segment through it to reach a valuable later stop.
- WHEN a completed node lies on a confirmed connection THEN allow cleared transit without awarding its reward or encounter cost again. A skipped node has no reward and retains its original encounter prerequisites and clearance cost.
- WHEN edge evidence or coordinates are missing THEN return destination choices without a connecting line.
- WHEN objective changes between total value, boss counter and preferred weapon THEN rerank eligible sequences using transparent component scores. These are planning priorities, not game payouts, drop probabilities or DPS.
- WHEN a destination repeats an already covered counter or weapon preference THEN reduce that repeated objective bonus. Do not award unobserved future loot to current combat readiness.
- WHEN a stop is completed or skipped, or day/target/inventory changes THEN recompute from the new revision.

### Requirement: Evidence and private input

- WHEN guidance originates in a guide or social/video transcript THEN retain source title, local source/URL, locator, version or its absence, novice applicability and confirmation status.
- WHEN a guide and extracted configuration disagree THEN preserve both and expose the unresolved condition; a guide cannot silently overwrite a native parameter.
- WHEN a package has duplicate identities, malformed values, incompatible schema or invalid references THEN reject it atomically and keep the previous document.
- WHEN example data is active THEN show a persistent synthetic label; importing a manual session shows a manual-source label. No synthetic map is presented as the game map.

### Requirement: Orb interaction and actual inventory

- WHEN the player opens the loot panel after interacting with an orb THEN compare actual confirmed candidates against actual confirmed held items using the selected character and target.
- WHEN a weapon is hypothetical pool membership or not yet confirmed THEN withhold the actionable comparison.
- WHEN an effect is known to require the weapon in hand or equipped THEN count it only for the matching position. Merely being owned does not activate it.
- WHEN an effect scope, condition or stacking relationship is unknown THEN flag it and do not add an assumed multiplier.
- WHEN a candidate's or replaced main weapon's unresolved effects could change the comparison THEN withhold the actionable replacement advice while showing known components separately.
- WHEN carrying the candidate would exceed a confirmed capacity THEN compare an explicit swap that removes the previous main weapon and its effects; label that discard before confirmation. Unknown capacity cannot imply an extra slot.
- WHEN a tactic's equipment/operation conditions have not been confirmed satisfied THEN keep its recommendation unresolved.
- WHEN a recommendation is possible THEN show keep/replace/unresolved, the decisive difference and a short usable tactic with relevant conditions.
- WHEN a candidate is accepted THEN move it into the held inventory, remove the replaced main weapon from the active position and clear the stale candidate set.

### Requirement: Recoverable manual overlay

- WHEN the player explicitly confirms the map is open THEN show the planned polyline only for a confirmed connected map in the companion's coordinate frame.
- WHEN the map closes, editing begins or inputs change THEN hide stale route geometry.
- WHEN the overlay is visible THEN it does not take focus or intercept pointer input. A normal editor window remains recoverable.
- WHEN automatic map detection is unavailable THEN state that the map display is manual. Do not label a hotkey as automatic detection.
- WHEN registration of a shortcut fails THEN display the failure and retain a button-based recovery path.
