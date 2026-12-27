# Companion v0.1 proposal

Status: broader live design retains its review gates. The owner's 2026-10-25 continuation request authorizes the bounded manual route/loot slice in ../novice-route-loot. That change supersedes the implementation hold for its scope only; this proposal does not claim game capability or cue approval.

## Why

New players need to decide where to go, which equipment to keep, and when to respond to attacks while already handling a timed cooperative expedition. An independent desktop companion can reduce the information they must recall if its recommendations explain their inputs and refuse unsupported timing claims.

## Change

Introduce a separate Windows application with three functions: destination advice, actual-inventory build advice, and an experimental cue system for a small set of standard Tricephalos attacks. Import local static research from CombatLens without changing that project. Support normal online sessions and both keyboard/mouse and XInput controllers.

## Impact

Only the new repository and its private local data directory are affected. No game modification, input automation, changes to launch/protection settings, shared workbench mutation, cloud account, or remote telemetry service is required.

The initial public revision is documentation only. Capability probing precedes player-facing implementation. Route/build advice may be piloted while dodge timing remains unavailable.

## Acceptance

The behavior scenarios in specs/companion/spec.md and acceptance gates in design.md are the source of truth. Separate documentary checks, synthetic software tests, hardware observations, and live-session validation in every report. The pilot cannot be marked complete while a required capability has only a mock result.
