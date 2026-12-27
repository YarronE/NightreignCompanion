# Expedition coaching

**Current live scope · 2026-12-27.** Explain the current stop and the highlighted weapon during ordinary Ironeye play. A player can start from the [regular launcher](../../../Start-Companion.cmd) with no collection, drill, persistent setting or earlier outing. Keep the [existing expedition](../live-expedition/spec.md), [build rules](../community-relic-builds/spec.md) and [evidence limits](../../../docs/VALIDATION.md).

## In-game decisions

A player should be able to answer “where now and why?” on the map, then “what should I take and why?” at a drop. No lesson order, automatic reduction in help or assumed skill. Only current evidence drives the answer. Every outing follows the same rules. An optional friend meeting is a routing choice.

| Trigger | Required result |
| --- | --- |
| A registered map as Ironeye | Name the first reachable stop, give a reason using this player's resources and explain the relevant item to look for when useful. Do not guarantee a drop. Show the same decision in the panel and overlay. A shorter route display cannot select a different destination. |
| Balance missing or expired | Discard the calculation. A usable site or equipment objective can survive. A rejected estimate must never reappear as an instruction to spend. Circle, urgency, player loss, manual endpoints and exclusions keep precedence. |
| A supported weapon in a grounded detail, reward group or equipment slot | Identify the item. Give one take, keep, defer or pass recommendation with a concrete tradeoff against the current weapon, style or opponent. Explain how a regular bow, greatbow, status bow and elemental counter differ. Distinguish a suggested level from actual usability. When only a name is available do not assert a skill or damage improvement. |
| Another candidate, incomplete recognition, cost or full bag | Retire stale advice. Compare only supported options in the same open group, identify a better option by name when warranted, and preserve the only counter and main hand. A shop needs a current matching price and balance. Do not infer ownership, spending or discards. |
| Player inspects a named weapon through the panel | Show the same explanation without writing a slot. Only separate acquisition evidence updates loadout and routing. An ambiguous current weapon remains unknown. |
| Physical inventory evidence or explicit correction | Remove satisfied searches, keep an interim usable bow when relevant, and explain the new goal on the next map. Replacing or removing a weapon must restore the gap. A new outing inherits no item, destination or teaching state. |

Exercise a single continuous path through opening, map, highlighted weapon, cancellation, accepted slot, map and replacement. Include a same-map resource change, role changes, missing observations, a locked style and stale selection. Keep the isolated historical demonstration separate from play. It cannot influence advice, store evidence, or require a new player to rehearse.

## 1. Establish what is known

| Fact | Decision contract |
| --- | --- |
| Party | Resolve to unknown, solo or team with provenance. An explicit correction outranks a stable departure reading. Keep a disagreement visible in the panel. No fallback Boolean may turn unknown into a team advantage. An observed party count does not locate any teammate. |
| Guide | Use the companion or follow an agreed meeting. A friend needs no software. Store a meeting point only when the player selects one in this outing. Never infer the choice from a password, party count, voice or game marker. |
| Loadout | Distinguish a preview, a confirmed physical slot, the hand in use and known usability. A shield in the other hand, an unlocated item, a locked-out weapon or a matching family alone cannot prove readiness. Accept a usable primary or explicit confirmation of the current attack option. Invalidate it on replacement or conflicting evidence. |
| Spending | Use a current level with a same-level, same-source balance and the ordinary cost estimate. Respect disabled estimation and manual overrides. Missing or expired evidence yields no numeric claim. A player correction immediately retires that estimate. Require an explicit reset or a materially changed, newly confirmed input before retrying. |
| Position | Respect every existing source, registration, boundary, exclusion, focus and deadline check. A destination is a bearing only. A recent chest report can survive a bearing without reviving it. Reaching a site never establishes acquisition, combat, a clear or understanding. |

Apply these rules in [party resolution](../../../src/NightreignCompanion.App/ExpeditionParty.cs), [journey inputs](../../../src/NightreignCompanion.App/LivePilotWindow.Journey.cs) and [readiness](../../../src/NightreignCompanion.App/LiveJourney.cs) before [itinerary search](../../../src/NightreignCompanion.App/ExpeditionRoute.cs). Use the same result in labels and [site tasks](../../../src/NightreignCompanion.App/WaypointCoach.cs). Preserve the distinct build and consumable keys.

Defer an optional Evergaol if party, supplies or the player's attack option are unknown. Keep the current solo floor of level 4 and two flask uses. For a confirmed team, level 3 is a planning floor only. Require sufficient supplies and an explicit decision to attempt the challenge together before suggesting a group detour. Start testing with two uses for either party size. These are conservative tuning choices. The game can permit earlier attempts. All existing recovery, circle, urgency, key, reachability and route-benefit checks still apply.

## 2. Pick one next action

Explain the accepted route, respecting target identity, outing, current evidence, expiry and priority. The full route and compact view share the same first-stop explanation. Re-evaluate expiry on the UI clock between OCR updates.

| First applicable condition | Display and cancellation |
| --- | --- |
| Hidden, wrong target, stale frame, lost focus, title or system notice | Suppress live teaching and directions. Honor existing recovery and background behavior. |
| Confirmed end | Stop all live advice. Clear route, inventory observations, agreement and price correction once. |
| Return reserve or verified outside | Remove detours and site tasks. Show only a valid return bearing or ask for a current circle fix. Never use pre-loss geometry. |
| Immediate recovery or confirmed level loss | Suppress pinned notes, upgrade and loot suggestions. If hurt or empty, disengage first. On loss, invalidate the old fix immediately and request orientation before resuming. A later fresh fix may establish a return. |
| Unsupported scene or insufficient evidence | Remove dependent directions and reasons. Offer one recovery step only if relevant. An uncertain idle frame cannot establish that it is safe to teach. |
| Explicit help, meeting point or current site | Honor the player's current question or the party agreement. A confirmed nearby task precedes the next travel leg. Show pinned reference only when still applicable. |
| Ordinary map choice, then quiet travel | Make the first useful action prominent. The full itinerary remains available on demand. On the field, give at most the existing short-lived bearing or site task. No unsolicited new lesson in combat. |

Invalidate geometry **before** priority selection. Never show a bearing or a retained reason when its supporting fact has expired. In particular, a loss and return reserve together may require a text-only circle check. Recompute from present evidence after interruption. Never drain a queue of old cards.

## 3. Live presentation

Keep the rationale in view with the current action. Allow a compact view of just the first leg, individual follow-up questions, route corrections and an optional friend meeting. Hide the independent line while following a friend. The play panel never asks the player to take a test, remember a help level or provide a proposal before receiving advice. Keep the existing visibility and recovery shortcuts. A stale button must not change the wrong item or stop.

The separate offline walkthrough contains constructed examples from the earlier design. Its clue, choice, recap and comparison controls are confined to that window. No live setting reads its answers. A future human evaluation would require observations beyond these software checks.

## 4. Acceptance sequence

The rows below describe software checks. They may be exercised independently. They impose no order on the player. Recorded solo windows and controlled examples test the software. They cannot establish how quickly someone learns.

| Check | Fixture or action | Pass condition |
| --- | --- | --- |
| A1 | Use the [seven-site fixture](../../../src/NightreignCompanion.App/LivePilotWindow.WaypointChecks.cs) at the Great Church with a confirmed key. Cross unknown, explicit solo and explicit team with levels 2/3/4, uses unknown/0/1/4, and absent/unknown hand/usable primary. Hold health, role, circle, time and incentives fixed. | All 108 combinations agree across surfaces. The 36 unknown-party inputs produce no proactive Evergaol. Inspect the full itinerary. Repeat a ready solo case at 4 with 4 uses and a useful detour, then substitute a shield alone. Only the former can recommend it. Separately test manual override, cost of detouring and team consent. |
| A2 | Feed two stable level 4 observations followed by two at 3 from the same source. Repeat with pinned notes, then cross into the return reserve between frames. | The former bearing is gone in every case. Pinned reference cannot eclipse reorientation. The deadline takes priority without a new OCR result. |
| B1 | Open the map as Ironeye without a collection. At level 2 vary the balance from 5,000 to 9,000 on the same layout. Repeat with no balance, expired funds, an expired circle and a disputed price. | Use an eligible stop. Favor a nearby grace when appropriate. Pause unsupported calculations and invalid bearings. A correction persists when the route is expanded or collapsed and affects shop budgeting. |
| B2 | Compare the ordinary view and the compact view. Ask why, ask where the icon is and return to the full route. | Use the same planner and retain the first useful action. Keep the reason visible. No question or proposal is required. |
| C | Highlight a melee drop, two kinds of bow, an unresolved item, an item with a drawback and two alternatives in an orb. Inspect a shop item then change selection. | Explain the tradeoff. No unverified skill, cost, upgrade advantage, purchase or ownership. A quote belongs to one selection. Cancel without changing the bag. |
| D | Preview a counter, acquire it, view the same physical slot, replace it and reopen the map. Repeat with a full bag and a locked style. | Count a verified item once. Protect the actual main hand. Keep a usable interim weapon. Explain the closed gap and restore the missing objective if its last source disappears. A locked preference remains selected. |
| E | Follow an agreed meeting, change it and lose player position. Return to ordinary guidance, change role, end the outing and restart. | No invented teammate location or acquisition. No live quiz, recap, saved help level, stale route or inherited weapon. |

### Reproducible checks

- [Readiness](../../../src/NightreignCompanion.App/LivePilotWindow.CoachingChecks.cs) and [guidance](../../../src/NightreignCompanion.App/LivePilotWindow.GuidanceChecks.cs) cover provenance, recovery, correction and reset.
- [Ironeye play](../../../src/NightreignCompanion.App/LivePilotWindow.IroneyeChecks.cs) exercises one continuous map, weapon, orb, shop and inventory sequence with controlled evidence.
- [Window controls](../../../src/NightreignCompanion.App/LivePilotWindow.PracticeChecks.cs) check the live entry and the separate offline example. [Route](../../../src/NightreignCompanion.App/LivePilotWindow.CoachReplay.cs) and [inventory](../../../src/NightreignCompanion.App/LivePilotWindow.ArrivalReplay.cs) replays use an isolated window. The second bow uses synthetic text in the absence of a recorded acquisition.

Run [offline checks](../../../scripts/Check-Offline.ps1) and consult the [validation record](../../../docs/VALIDATION.md#ironeye-coaching) for window coverage. Do not infer player ability from a click, a level change or silence. No network service, voice capture, session profile, game writes or gameplay input is needed.
