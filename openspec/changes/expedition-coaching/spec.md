# Expedition coaching

**Working implementation · 2026-12-27.** The readiness fixes apply to normal play. Use the [Ironeye walkthrough](../../../Practice-Ironeye.cmd) or enable the spending lesson in the [play panel](../../../docs/GAME-OVERLAY.md#ironeye-coaching). Keep [live expedition](../live-expedition/spec.md), [community builds](../community-relic-builds/spec.md) and the [per-move validation requirements](../companion-v01/specs/companion/spec.md) in force. The [current validation record](../../../docs/VALIDATION.md) describes the existing build.

## Outcome

A beginner can make one useful proposal to a party after a change in circumstances. A companion can first identify a place, then explain one relevant fact, then get out of the way. The player can always ask for the same help again. Start with one ordinary expedition as Ironeye. The first lesson is whether to spend runes on a level now or gather more first. A friend chooses the route in the second example.

Keep the current optimizer, observed opportunities, manual plans and isolated map rehearsal. Apply the same eligibility rules before ranking a route. A single presentation decision then governs the panel, map, field card and compass. Do not let a second teaching script compute a competing route.

## 1. Establish what is known

| Fact | Decision contract |
| --- | --- |
| Party | Resolve to unknown, solo or team with provenance. An explicit correction outranks a stable departure reading. Keep a disagreement visible in the panel. No fallback Boolean may turn unknown into a team advantage. An observed party count does not locate any teammate. |
| Guide | Independently choose companion, follow a friend or propose this leg. A friend needs no software. Store a meeting point only when the player selects one in this outing. Never infer the choice from a password, party count, voice or game marker. |
| Loadout | Distinguish a preview, a confirmed physical slot, the hand in use and known usability. A shield in the other hand, an unlocated item, a locked-out weapon or a matching family alone cannot prove readiness. Accept a usable primary or explicit confirmation of the current attack option. Invalidate it on replacement or conflicting evidence. |
| Spending | Use a current level with a same-level, same-source balance and the ordinary cost estimate. Respect disabled estimation and manual overrides. Missing or expired evidence yields no numeric claim. A player correction immediately retires that estimate. Require an explicit reset or a materially changed, newly confirmed input before retrying. |
| Position | Respect every existing source, registration, boundary, exclusion, focus and deadline check. A destination is a bearing only. A recent chest report can survive a bearing without reviving it. Reaching a site never establishes acquisition, combat, a clear or understanding. |

Apply these rules in [party resolution](../../../src/NightreignCompanion.App/ExpeditionParty.cs), [journey inputs](../../../src/NightreignCompanion.App/LivePilotWindow.Journey.cs) and [readiness](../../../src/NightreignCompanion.App/LiveJourney.cs) before [itinerary search](../../../src/NightreignCompanion.App/ExpeditionRoute.cs). Use the same result in labels and [site tasks](../../../src/NightreignCompanion.App/WaypointCoach.cs). Preserve the distinct build and consumable keys.

For beginner coaching, defer an optional Evergaol if party, supplies or the player's attack option are unknown. Keep the current solo floor of level 4 and two flask uses. For a confirmed team, level 3 is a planning floor only. Require sufficient supplies and an explicit decision to attempt the challenge together before suggesting a group detour. Start testing with two uses for either party size. These are conservative tuning choices. The game can permit earlier attempts. All existing recovery, circle, urgency, key, reachability and route-benefit checks still apply.

## 2. Pick one next action

Derive one immutable display decision from the accepted state. Include target identity, outing generation, context revision, reason, evidence references, expiry, optional bearing, priority, topic and support level. Re-evaluate expiry on the UI clock between OCR updates. The same result supplies all live surfaces.

| First applicable condition | Display and cancellation |
| --- | --- |
| Hidden, wrong target, stale frame, lost focus, title or system notice | Suppress live teaching and directions. Honor existing recovery and background behavior. |
| Confirmed end | Stop all live advice. Apply the reset and optional recap below once. |
| Return reserve or verified outside | Remove detours and site tasks. Show only a valid return bearing or ask for a current circle fix. Never use pre-loss geometry. |
| Immediate recovery or confirmed level loss | Suppress pinned notes, upgrade and loot suggestions. If hurt or empty, disengage first. On loss, invalidate the old fix immediately and request orientation before resuming. A later fresh fix may establish a return. |
| Unsupported scene or insufficient evidence | Remove dependent directions and reasons. Offer one recovery step only if relevant. An uncertain idle frame cannot establish that it is safe to teach. |
| Explicit help, meeting point or current site | Honor the player's current question or the party agreement. A confirmed nearby task precedes the next travel leg. Show pinned reference only when still applicable. |
| Ordinary map choice, then quiet travel | Make the first useful action prominent. The full itinerary remains available on demand. On the field, give at most the existing short-lived bearing or site task. No unsolicited new lesson in combat. |

Invalidate geometry **before** priority selection. Never show a bearing or a retained reason when its supporting fact has expired. In particular, a loss and return reserve together may require a text-only circle check. Recompute from present evidence after interruption. Never drain a queue of old cards.

## 3. Control how much to reveal

The first run works with an empty relic library. Let players keep the existing build desk and manual itinerary. Use the [current panel and visibility shortcuts](../../../docs/GAME-OVERLAY.md) with remapping and tray recovery. Preserve a click-through overlay, user focus, partial edits and selection during polling. Do not push a dialog, play a cue, intercept gameplay input or assign a new shortcut.

| Choice in the panel | Example for an affordable level | Geometry |
| --- | --- | --- |
| 直接带路 | “先去北边赐福。手上的卢恩够升一级。” | Show one supported leg. Keep the remaining itinerary in the expanded plan. |
| 只给线索 | “看看手里的卢恩，够升一级吗？” | Suppress the solution, its highlighted choice, ordered stops and compass pointer on the default surface. |
| 自己试 | Show only requested neutral facts such as balance and estimated cost. | No automatic answer. Preserve a valid meeting point or urgent return. |
| 这次直接告诉我 | Restore the current answer once. If the player is lost, give one verifiable landmark. | Revalidate the latest position. Retain the topic preference for the next decision. |

A topic is a decision such as “spend now”, independent of the site name. Keep a reason available on request. It must refer to the **current** calculation. A new observation revision establishes freshness. It cannot retrigger a lesson on its own. Refresh figures in place. Key unsolicited teaching by outing, topic, objective, site visit and material condition such as crossing a cost threshold. Coalesce short dropouts. A dismissal holds through menu toggles and re-registration of that same site. A fresh explicit request can repeat an explanation. On expiry, cancel old work including expanded details and geometry. A late computation cannot overwrite user edits or a newer decision.

### Friend leading

1. Selecting 朋友带路 cancels the companion's independent route. Do not send a meeting point through the optimized-destination path with intermediate detours. Without an agreed point, invite the player to check the in-game marker once, then stay quiet.
2. A manually agreed ordinary church permits a distinct meeting symbol and an arrival action. No independent gold line. A Great Church, an ambiguous symbol or an unfixed map cannot trigger the altar task. A friend taking an item does not confirm the player's pickup.
3. If the party leaves, release the task. If separated, offer one short request to regroup. The player decides whether to speak. An unsafe, canceled or replaced agreement must immediately lose its symbol and explanation.
4. “我来提议下一站” lends the decision to the player for one leg. Start with neutral facts unless help was requested. A proposal can reference only the player's balance. Never imply team consensus. Completion, cancellation or a replacement hands control back. Recovery always preempts teaching.

### End and restart

On the first accepted results or a validated return via the existing [run boundary](../../../src/NightreignCompanion.App/LivePilotWindow.cs), extract at most one neutral observation before reset. An earlier affordable level and a later confirmed increase in the same outing can support “2 级 → 3 级”. The evidence cannot prove which action caused the change. Never infer a victory, cause of death, rescued ally or acquired skill.

Keep a single ephemeral summary until dismissed or the next outing, target change, disconnect or close. Offer it quietly in the hub panel. Skip on ambiguous or unsupported endings. Keep all existing reset semantics, including source isolation, and clear guidance owner, goals, corrections, deduplication and help history. Optional local persistence is restricted to explicit topic preferences. Provide review, restore and clear. Unsupported or corrupt data defaults to normal assistance. Silence, visits, wins, failed attempts and drill performance never adjust the preference automatically.

## 4. Acceptance sequence

Rows A1–D have executable checks for this slice. E and F remain future work. A selected-window replay covers a subset of A–D. Live play, physical devices and transfer to an independent decision on another outing remain separate gates. Use a deterministic clock, synthetic fixtures and a clean profile before checking approved private replays. Preserve the separation between a rehearsal, a real capture and a human learning observation.

| Order | Fixture or action | Pass condition |
| --- | --- | --- |
| A1 | Use the [seven-site fixture](../../../src/NightreignCompanion.App/LivePilotWindow.WaypointChecks.cs) at the Great Church with a confirmed key. Cross unknown, explicit solo and explicit team with levels 2/3/4, uses unknown/0/1/4, and absent/unknown hand/usable primary. Hold health, role, circle, time and incentives fixed. | All 108 combinations agree across surfaces. The 36 unknown-party inputs produce no proactive Evergaol. Inspect the full itinerary. Repeat a ready solo case at 4 with 4 uses and a useful detour, then substitute a shield alone. Only the former can recommend it. Separately test manual override, cost of detouring and team consent. |
| A2 | Feed two stable level 4 observations followed by two at 3 from the same source. Repeat with pinned notes, then cross into the return reserve between frames. | The former bearing is gone in every case. Pinned reference cannot eclipse reorientation. The deadline takes priority without a new OCR result. |
| B1 | At level 2 compare 9,000 available with 5,000 on a different layout, then repeat with expired balance, disabled estimates, no valid boundary and a reported price conflict. | With the ordinary estimate and a suitable site, favor spending in the first case. For the second give a conditional low-risk earning option. Unsupported facts cannot trigger an exact number or old route. A missing map fix does not invent a camp. |
| B2 | Return a stable decision 61 times at 300 ms spacing, then jitter the balance within one band. Expand “为什么”, change the target during calculation, type in a field, reset and deliver a stale response. | One unsolicited explanation. No focus loss or stale panel, arrow or reason. Data ages according to the original reader limits. Test dismissal, one-off help, restoration and all three support levels. |
| C | Follow with no target, set an ordinary church, replace it while moving, leave without collecting, hand off a leg, then lose position. | No independent detour, invented acquisition, automatic communication or direction after loss. Explicitly chosen meeting information is distinguishable without color. |
| D | Test accepted results, a brief hub glimpse, repeated revisions, a qualified hub return, an unrelated source, restarting and corrupt preferences. | Zero or one supported recap. The next outing inherits only opted-in support preferences. Rehearsal leaves live data untouched. |
| E | Later slice: inspect a second bow, switch orb selection, cancel, acquire, replace a full slot and check usability. | No mutations during inspection. One verified acquisition. Verify live transitions separately before scaling across roles. |
| F | Later slice: request one marking or rescue reminder. Try losing focus during a practice drill. | Manual reference stays optional. No unverified automatic ally, enemy, attack or dodge claim. Keep the independent keyboard/mouse and physical controller gates. |

### Reproducible checks

- [Readiness fixtures](../../../src/NightreignCompanion.App/LivePilotWindow.CoachingChecks.cs) cover party, supply, hand and level combinations plus positive controls. [Decision fixtures](../../../src/NightreignCompanion.App/LivePilotWindow.GuidanceChecks.cs) exercise a synthetic clock, corrections, expiry, recovery, handoff and reset.
- [WPF checks](../../../src/NightreignCompanion.App/LivePilotWindow.PracticeChecks.cs) use the actual buttons for the three scenes and two optional solo maps in either order. Both choices remain private in the practice window. Delayed feedback uses the same price and route calculations as live help.
- [Recorded window checks](../../../src/NightreignCompanion.App/LivePilotWindow.CoachReplay.cs) replay a private solo sequence. Handoffs, menu corrections and confirmations in this test are simulated.

Run [offline checks](../../../scripts/Check-Offline.ps1) and the affected WPF and replay suites per slice. For a small paired pilot, change both the map and a relevant resource condition. Record who proposed a suitable action first, what help preceded it, repeated explanations by the guide and any misleading suggestion. Keep no-opportunity and interrupted cases separate. Do not score silence or use run completion as evidence of learning.

Ship each slice behind a reversible setting until reviewed. Turning off teaching restores the existing workflow while retaining verified correctness fixes. No network service, voice access, session recording, tracking, game writes, additional capture target or gameplay control is needed.
