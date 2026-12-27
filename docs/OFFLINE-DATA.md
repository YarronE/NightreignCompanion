# Offline research data

The managed `NightreignCompanion.Data` component imports immutable private source snapshots and derived searchable facts. It runs without a game process or graphics stack. Source data, preparation configuration, native reader libraries and generated bundles stay under ignored `local/` or the owner's existing external research roots. No game data or third-party reader is distributed with the original tool.

## Contracts

`BundleImporter.Load(manifestPath, allowedOriginalRoots: null)` returns `BundleImportResult` with `IsValid`, `Bundle` and `Errors`. `OfflineBundleStore.TryLoad` activates a complete valid result and preserves its previous bundle after failure. A failed load never returns partial facts.

`OfflineBundle` exposes `Build`, `Fingerprint`, `Facts`, `Sources`, `Gaps`, `OriginalSourcesVerified` and `Search(query, kind, limit)`. Search is case-insensitive substring search over explicit names, aliases, IDs and families, capped at 500 results. It returns every matching fact in source order and does not resolve ambiguous aliases into one native ID.

Each `StaticFact` retains a distinct `Id`, `Kind`, `NativeId`, `Name`, `Family`, `LabelKind`, aliases, one primary `SourceLocator`, related locators, raw `Fields` and gaps. A locator is `(SourceId, Table, PhysicalRow, NativeId)`. Physical rows are zero-based. Duplicate native IDs remain separate rows; duplicate fact IDs or duplicate primary physical-row claims are rejected. Native IDs from different PARAM tables never share an implicit namespace.

`LabelKind` distinguishes `native_localization`, `tool_annotation`, `community_guidance` and `unresolved_identifier`. Missing names use generated table/ID labels. They do not gain guessed translations or native aliases. Raw field names come from reader definitions and carry no blanket guarantee that their runtime semantics are understood.

## Manifest and validation

Schema 1 manifests have `bundleKind: private_static_facts`, exact build/version hashes, `sources`, `payloads`, a deterministic dependency fingerprint and explicit gaps. Sources declare a copied relative path, byte length, SHA-256, original path, kind and source-table layouts. Layouts use object-only JSON pointers to row arrays and declare their physical counts. Payload files contain `{schemaVersion:1,facts:[...]}`.

The dependency fingerprint binds source kind and ordered table/layout descriptors as well as build, file paths, lengths and hashes. A physical-row interpretation cannot change while retaining the advertised bundle identity. Duplicate JSON property names are rejected before interpreting manifests, payloads or table-source records; last-property-wins parsing cannot choose between conflicting native IDs.

The importer checks the complete selected dependency set before activation. Its limits are 1 MiB per manifest, 64 MiB per dependency, 256 MiB total, 64 sources, 16 payloads and 50,000 facts. Relative paths reject root paths, parent/current components, alternate streams, invalid names, duplicate paths and reparse/junction/symbolic-link ancestors. Source rows must match their declared count, ordinal and native ID. Raw fact fields must exactly match their original row, including unknown fields. Only explicit pattern-ID joins can add the two inspected placement/flag arrays; their values and locators are checked against the same source rows. Native names/aliases/families must match their exact related catalog row and original PARAM namespace/physical row. One copied build receipt must agree with the manifest build.

The default import verifies copied snapshots and payloads. It explicitly reports that original paths were not reread. Passing a nonempty list of trusted original roots additionally checks every original file's current length/hash, after rejecting paths outside those roots. A manifest cannot grant itself extra original-file access. Original-file verification does not establish that the game is currently running or that runtime behavior has been validated. Fingerprints detect content differences; they are not a signature or publisher-authentication mechanism.

## Preparation

Run from the repository root with the installed .NET SDK, or use the repository-local runtime selected by `scripts/Common.ps1`.

```powershell
dotnet run --project tools/NightreignCompanion.DataPrep --configuration Release -- --config local/knowledge/offline-inputs.json --output local/knowledge/offline-bundle
dotnet run --project tests/NightreignCompanion.Data.Checks --configuration Release -- --actual local/knowledge/offline-bundle/manifest.json
```

The config has `schemaVersion`, `build` and `inputs`. Each input declares `id`, absolute `path`, `format` and, for row-array inputs, `table` and `kind`. Supported formats are `table`, `labels`, `expedition`, `guide`, `build_receipt`, `document` and `binary`. The original source adapter copies exact bytes and writes facts to a new staging directory; it verifies the resulting bundle and all explicitly selected originals before moving the directory into place. Output must be a new directory inside this repository's `local/`. Existing bundles and upstream files are never overwritten. A failed preparation can leave an ignored `.preparing-*` directory for diagnosis; it is not an activated bundle.

The private config is intentionally absent from Git. It references the owner's reviewed exports. Public clones can run the synthetic checks without those exports or the game. Do not copy the private config or a prepared bundle into a release directory.

`Prepare-NativeSupplement.ps1` optionally reads existing independent PARAM copies using already installed Smithbox libraries. Supply `RegulationDirectory`, `DefinitionsDirectory`, `ReaderDirectory`, `OutputDirectory` and `RegulationVersion`. It writes only a new repository-local directory and preserves native row ordinals, source/definition hashes, row lengths and gaps. It first calls `GetFilteredParamdefForRegulationVersion`, then checks the actual row length before applying the definition. It does not perform a new game unpack, download readers, modify source files or access a game process.

## Reproducing a local audit

Use your own build-matched exports. Verify the original files on your machine before preparing a bundle. Keep input paths, exported rows, identifiers from play sessions and the resulting manifest outside Git. The public checks use synthetic sources. If a verified local manifest exists the same script also exercises that importer.

## Functional limits

- Weapon attack/scaling/requirements, reinforcement references, effect flags/values/compatibility IDs and shop values are inspectable configuration facts. They do not prove final DPS, activation scope, universal stacking, affordability or what an item actually rolled.
- Hero status exports contain native level knots including 1, 2, 12 and 15. The importer does not invent intermediate values or an engine interpolation formula.
- Current selected labels localize weapons and effects. Native hero/spell descriptions are not exported by this adapter; those records retain generated IDs. A later targeted localization adapter can add sourced text without guessed translations.
- Pattern/flag/placement joins are source-ID associations. Native tile positions, circle hour/minute fields and static weights do not establish a stitched terrain graph, a wall-clock storm schedule, navigable connections, travel times or the current outing template.
- Native enemy parameters and correction tables can support further static comparisons, with explicit unresolved application rules. They cannot establish a new player's success probability or universal level/upgrade thresholds.
- Guide applicability remains qualitative and version-unknown. Four isolated guide conflicts remain in the copied catalog; an A/B/C value grade is not combat difficulty. Derived notes and their original transcript are not independent evidence.
- Source integrity and offline checks do not complete game OCR, current inventory, candidate acquisition, map registration, controller, focus/DPI or performance acceptance. No live dodge profile is enabled by imported events or labels.
