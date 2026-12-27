# Manual session and guide inputs

## Source boundary

The public synthetic sample uses invented identities, rewards, thresholds and timings. None are game parameters. The empty manual template supplies no game observations and must be completed with actual confirmed data. Importing it does not create a real route. Do not change a synthetic document's sourceMode to manual.

The editor can change progression/intent and mark known stops completed or skipped. Map geometry, directed connections, encounter prerequisites, actual rolled effects and source-bound tactics currently enter through a selected JSON session. The UI is therefore a prototype for evaluating the decision workflow, not a complete in-game data-entry replacement.

The strict core importer rejects unknown schema/properties, duplicate identities/properties, invalid numbers, dangling references and synthetic/manual evidence mixing. Import failure does not replace the last valid session. Location strings in source records are informational; the importer does not follow them. Community version unknown is shown as a gap rather than treated as a patch match.

## Guide adapter

The private evidence catalog contains reviewed local transcript summaries and unresolved conflicts. The optional adapter maps only known machine keys to explicit core GuidanceRules; natural-language rules are never executed. It does not resolve unknown weapon names or translate guide ratings into probabilities.

```powershell
pwsh -File scripts/Merge-GuideEvidence.ps1 `
  -SessionPath local/my-confirmed-session.json `
  -EvidencePath local/knowledge/novice-guide-evidence.json `
  -LowHealingThreshold 5 `
  -PlanningBonus 10 `
  -OutputPath local/knowledge/my-guided-session.json
```

The threshold and bonus above are example player planning choices, not guide-derived game thresholds. Omitting LowHealingThreshold leaves the healing rule inactive. The adapter only accepts a manual schemaVersion 1 document and only creates a new file beneath this repository's ignored local/ directory. It never overwrites an existing file. Import its result in the app to run strict core validation before activation.

Supported mappings:

| Catalog machine key | Core behavior and required manual annotation |
| --- | --- |
| low_healing_church | LowHealingStop; node tag church and an explicit desired-healing threshold |
| missing_target_counter | MissingCounter; selected target tag and matching source-bound node CounterUtilities |
| avoid_expert_branch | EncounterAvoidance; encounter node tagged expert_detour |
| avoid_early_red | EncounterAvoidance; encounter node explicitly tagged early_red for the current stage |

The general expert-only exclusion and unknown-prerequisite gate apply independently of guide bonuses. A source marked unconfirmed or carrying unresolved ConflictsWith cannot support an activated component. The catalog's four known mixed-object/numeric/rating conflicts are not mapped into scoring rules. Safe qualitative suggestions do not turn their authors into verified current-patch sources.

Character tactics, exact effect scope, initial-camp stage guidance, castle rewards and entity-specific counters remain review material unless an actual session supplies confirmed matching item/node fields and sources. Do not infer them from weapon names or a screenshot rating.

## Graph and equipment semantics

Coordinates are normalized within one declared manual map. Confirmed directed edges represent supplied connections; no reverse edge is invented. Supplied travel/clearance seconds and a reserve constrain the bounded search. Missing geometry prevents drawing; missing times or connectivity produces destination alternatives without a timed route. A polyline is a connection diagram, not a calibrated terrain path.

Requirements are guide conditions, not win guarantees. Level, upgrade, flasks, known encounter burden and declared matchup requirements must be satisfied before a fight is considered. Future rewards never improve readiness within the plan.

Only actual confirmed inventory and orb items participate in equipment advice. A proposed candidate is evaluated in the main-hand position, with other effect positions retained. A carried weapon's in-hand effect stays inactive. Unknown activation/stacking and unavailable character tactics are explicit gaps. The authored score is planning utility, not DPS.

InventoryCapacity requires its own source references. If there is a confirmed free slot, the old main weapon remains carried. If full, the prototype compares an explicitly labeled swap that discards the old main and all of its effects. It does not optimize which other inventory item to discard. Unknown capacity prevents assuming an extra slot. PlayTactic.Condition must be Satisfied before advice can present that tactic as usable; free-text Conditions are retained as the explanation.

## No inferred live capability

Manual map visibility does not observe the game's map menu. The display has no automatic alignment, OCR, controller support or process provider. Unknown sources, map relationships, tactic conditions and game versions remain visible. Live novice trials are still required to evaluate whether recommendations improve successful expeditions.
