# Novice route and orb-loot prototype

Version 0.2, 2026-10-25. Authorized scope: the owner's current request to continue development, with route overlays for newcomers and orb-loot recommendations using character and actual inventory. The agent selects the reversible manual prototype as the first implementation slice. This is delegated implementation judgment, not a claim that the owner reviewed each technical detail.

## Why

Destination lists do not answer which sequence to follow. Newcomers also cannot reliably convert a high-reward route or a strong weapon into a successful expedition. The planner must constrain combat burden before comparing rewards, and explain equipment in terms of an achievable play style.

## Changes

Implement a pure managed route/equipment core, a WPF desktop editor with a separate non-activating route overlay, synthetic fixtures, and explicit local JSON input. The player manually confirms map visibility, map geometry, progression, inventory and orb rewards. Opening/closing the map is an explicit companion command in this slice; automatic in-game detection is a later capability gate.

Route objectives cover broad value, target counter coverage, and a preferred weapon family. Retain the broad value contribution for all objectives. Community guidance and extracted facts remain separate evidence inputs. Expert-only branches are excluded from the novice candidate set. Unknown difficulty is withheld, rather than scored as easy.

The equipment workflow compares confirmed orb candidates with confirmed held items. It accounts for character suitability, target coverage, desired weapon, rolled effects and activation position, and returns a concrete tactic. Unsupported effect stacking remains unresolved.

## Impact and delivery

Only NightreignCompanion and its own vault design/status are changed. Existing research repositories are read-only references. No game attachment, process reader, capture, gameplay input, cue support, network service or telemetry is introduced. No push, merge or player release is authorized by this change.

Deliver source, build/run commands, executable build if the available SDK permits it, and meaningful synthetic verification. A synthetic demonstration establishes software behavior, not game map alignment, successful encounters or online compatibility.
