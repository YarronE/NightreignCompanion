# Game overlay tasks

- [x] Inspect existing overlay/capture/desktop commands and record ordered Proposal, Spec, Design and Tasks.
- [x] Add typed compact card, bounded layout and saved presentation settings (D3). Overlay checks cover all corners, scaling limits, stale/conflicting content and uncalibrated maps; rendered own-window preview inspected.
- [x] Add explicit entry, source-bound follower and visibility/freshness gates (D1/D2). Exact-title/own-process filtering and fresh unbound-source rejection checked; native fixture confirms physical geometry, movement, minimize and close behavior.
- [x] Integrate workspace/direct-live shortcuts and recoverable settings (D4). Explicit toggle callback is independent of editor visibility; missing recovery retains setup and does not capture. Launcher uses one --game-overlay attempt.
- [x] Add meaningful policy/content/native-window checks, build and run relevant regressions. Final full suite 320 = prior 285 +35 overlay checks; zero Release warnings/errors, ignored local/validation/game-overlay-regression-20261104.txt and overlay-smoke.txt.
- [x] Inspect rendered card, document actual evidence/remaining game checks, synchronize behavior and audit local commit/release contents. Constructed preview inspected, capability synchronized to openspec/specs/game-overlay, 28 original text paths and 15 runtime files reviewed. No private inputs, screenshots or binaries are staged; local commit only. Receipt: ignored local/validation/game-overlay-index-release-audit-20261104.json.

Own-window checks do not pass real-game focus/click routing, HUD occlusion, exclusive fullscreen, multi-monitor DPI or performance. Those remain in docs/FIELD-TEST.md for the next owner trial. No game was connected during this change's automated checks.
