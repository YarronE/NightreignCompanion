# NightreignCompanion

An open-source Windows companion for newcomers to ELDEN RING NIGHTREIGN.

**Status: design review. There is no runnable companion, game connection, or verified dodge support in this revision.**

The first pilot targets normal expeditions and the standard Tricephalos encounter. It is intended for personal use and a small group of new players.

## Planned experience

- Choose the next destination from confirmed points of interest, with alternatives and a short reason.
- Compare the equipment and effects actually held by the player in the context of character, relics, and the expedition target.
- Test real-time visual and audio dodge cues for a small, explicitly validated set of attacks.

The companion will run in a separate desktop window. Normal online play is a requirement. Read-only process access is an optional, unverified data source; screen observation and manual confirmation are the fallback. The design does not require injection, game writes, automated input, or changing protection and launch settings. It makes no anti-cheat compatibility guarantee.

## Review the design

- [Proposal](openspec/changes/companion-v01/proposal.md)
- [Behavior specification](openspec/changes/companion-v01/specs/companion/spec.md)
- [Technical design](openspec/changes/companion-v01/design.md)
- [Implementation and validation tasks](openspec/changes/companion-v01/tasks.md)
- [Current status](docs/STATUS.md)
- [Contribution and publication boundaries](docs/PUBLICATION.md)

The planned stack is C# / .NET 10 / WPF on Windows. The product UI will be in Chinese; code, comments, development documentation, and commits are in English. Keyboard/mouse and XInput controllers (including compatible Steam Input mappings) share the pilot acceptance criteria.

## Data and reproducibility

The repository contains original documents and, when implemented, original code and synthetic fixtures. It does not distribute game assets, extracted tables, models, screenshots, runtime memory dumps, or local settings.

Actual research data remains local. A future importer will verify package provenance and version compatibility before enabling dependent advice. A fresh clone currently reproduces the design documents only.

[CombatLens](https://github.com/YarronE/CombatLens) is an upstream research tool, not a runtime dependency in this bootstrap. Existing workbench files are not modified by this project.

## License

Original repository content is licensed under [MIT](LICENSE). The license does not grant rights to the game, its assets, or third-party dependencies. This is an independent project and is not affiliated with the game's developers or publisher.
