# Project integration

Project ID: nightreign-companion

| Field | Project agreement |
| --- | --- |
| Authorization | The owner requested implementation of the repository-first plan on 2026-10-25. Bootstrap is authorized; complete feature design v0.1 remains pending review under that plan. |
| Local root | Y:/NightreignCompanion |
| Repository | https://github.com/YarronE/NightreignCompanion |
| Visibility and license | Public, MIT for original repository content |
| Branches | Initial main; subsequent development on codex/ branches |
| Sync policy | Publish this reviewed-scope bootstrap to main and verify the remote commit. No standing automatic publication or merge authorization for future changes is inferred. |
| Tracked scope | Original source, engineering documentation, and synthetic fixtures only |
| Validation | docs/PUBLICATION.md and the active OpenSpec acceptance scenarios |
| Recovery | GitHub restores tracked content only. Private data backup and a full recovery rehearsal are not configured for this project. |
| Current state | See docs/STATUS.md; repository publication evidence is recorded in the local project dashboard after the remote SHA is verified. |

## Optional local vault

The owner's vault is Y:/Ethans. These are local authoring references, not build dependencies.

- General collaboration: 00_System/新项目通用协作规范.md
- Personal style: 00_System/Context/05_Personal-Style.md
- Transfer policy: 00_System/跨项目协作/instructions.md
- Project registry: 00_System/跨项目协作/项目登记表.md
- Product intent and local evidence: 20_Projects/AI-Tech/NightreignCompanion/NightreignCompanion-完整设计-v0.1.md
- Project status and publication receipt: 20_Projects/AI-Tech/NightreignCompanion/_NightreignCompanion_Dashboard.md

Engineering behavior and implementation decisions are authoritative in the active OpenSpec change. The vault contains product review, visual sketches, local provenance, and validation receipts; it must not duplicate the engineering specification.

## Received guidance

Reviewed on 2026-10-25. Adoption does not imply implementation.

| Record | Disposition | Application |
| --- | --- | --- |
| 2026-09-26-51d0c348 | Adopted | No video-based reverse-engineering or frame-by-frame timing measurements. Live screen input is an explicitly requested product source, not timing ground truth. |
| 2026-09-26-bbc76995 | Adopted | Limit the initial UI to the three requested player tasks. |
| 2026-09-26-eed55b0d | Adopted | Separate project identity and explicit publication scope. |
| 2026-09-27-96e15d64 | Adopted | Review a labeled visual sketch before implementing the floating UI. |
| 2026-09-29-ba67e302 | Adopted | Preserve approved scope and unrelated projects. |
| 2026-10-04-d172def2 | Adopted | Produce the complete design before requesting feature implementation review. |
| 2026-10-05-3dec4511 / 43c75600 / 4dbea197 | Adopted | Report completed milestones and end-to-end estimates with uncertainty. |
| 2026-10-06-eeff4f28 | Adopted | Keep UI objects tied to concrete player actions. |
| 2026-10-14-7c8acdde | Adopted | Verify instance parameters rather than event names alone. |
| 2026-10-15-3b1d51cf | Adopted | Keep source clock validation separate from rendered sampling. |
| 8aa159c0-b215-447b-8847-8341d730d093 | Adopted | Resolve routine choices autonomously within the confirmed design and scope. |

The Unity-specific transfers dated 2026-09-28 through 2026-10-07 are not applicable to this documentation bootstrap. Image-generation and parallel-design guidance was considered; this bootstrap uses an original HTML sketch and one writer. Reassess relevant records when implementation starts.
