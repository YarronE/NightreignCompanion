# Agent guide

Read README.md, ETHAN.md, docs/STATUS.md, and the active OpenSpec change before work.

## Scope and review

The implemented work branch covers the offline workspace, selected-window observation, game-attached companion, ordinary relic planning, expedition route and build guidance. See [live expedition](openspec/changes/live-expedition/spec.md) and [community builds](openspec/changes/community-relic-builds/spec.md). Preserve the separate per-move and hardware validation gates. A successful replay establishes behavior on its fixture only.

Keep the project independent of CombatLens. Do not change the game, its launch or protection settings, or the upstream workbench. Do not inject, write process memory, install bypass drivers, or generate gameplay input. Ordinary read-only access may be investigated only within the approved capability test.

## Evidence

Keep static configuration, live observations, manually confirmed values, and inferred recommendations distinct. Preserve source/build identity, table physical row, timestamp, confidence, and evidence gaps. Candidate pools are not owned effects. Animation events are not verified safe dodge windows. Missing data is unknown, not zero.

## Development and validation

Use English for development material and Chinese for the player UI. Work branches use codex/. Follow the behavior scenarios and acceptance gates in openspec/changes/companion-v01. Test keyboard/mouse and XInput controllers separately. Do not claim a runnable feature, online compatibility, or a supported attack without recorded evidence.

Stage explicit paths. Inspect the actual Git index and release contents as described in docs/PUBLICATION.md. Never commit real research packages, game assets, credentials, machine settings, or memory snapshots.

## ETHAN collaboration

Read ETHAN.md for local project integration. When the optional knowledge vault is available, read its general collaboration rules and relevant unprocessed transfer records. Preserve project review constraints. External contributors can work from the public specification without access to the owner's vault. Do not publish private vault contents as part of an engineering change.
