using System.Collections.Immutable;
using System.Text.Json;
using NightreignCompanion.Data;

var working = Path.Combine(Environment.CurrentDirectory, "local", "validation", "data-checks-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(working); var passed = 0;
void Check(bool result, string label) { if (!result) throw new InvalidOperationException(label); Console.WriteLine("PASS " + label); passed++; }
Fixture Create(string name) => new(Path.Combine(working, name));
bool Rejected(Fixture fixture) => !BundleImporter.Load(fixture.ManifestPath).IsValid;
var valid = Create("valid"); var loaded = BundleImporter.Load(valid.ManifestPath);
Check(loaded.IsValid && loaded.Bundle!.Facts.Length == 2 && !loaded.Bundle.OriginalSourcesVerified, "source snapshots and facts activate together with explicit original-verification gap");
Check(loaded.Bundle!.Facts.Select(fact => fact.NativeId).Distinct().Count() == 1 && loaded.Bundle.Facts.Select(fact => fact.Source.PhysicalRow).Distinct().Count() == 2, "duplicate native IDs retain distinct physical source rows");
Check(loaded.Bundle.Search("fixture", StaticFactKind.Weapon).Length == 2 && loaded.Bundle.Search("7").Length == 2 && loaded.Bundle.Search("absent").IsEmpty, "offline search resolves explicit labels/native IDs without inventing records");
Check(BundleImporter.Load(valid.ManifestPath, [valid.OriginalRoot]).Bundle?.OriginalSourcesVerified == true, "explicit allowed original roots verify original bytes too");
var metadata = valid.Manifest;
Check(new[]
{
    metadata with { Sources = metadata.Sources.SetItem(0, metadata.Sources[0] with { Kind = "different-interpretation" }) },
    metadata with { Sources = metadata.Sources.SetItem(0, metadata.Sources[0] with { Tables = [new("WeaponTable", "/different-array", 2)] }) },
    metadata with { Sources = metadata.Sources.SetItem(0, metadata.Sources[0] with { Tables = [new("DifferentNamespace", "", 2)] }) },
    metadata with { Sources = metadata.Sources.SetItem(0, metadata.Sources[0] with { Tables = [new("WeaponTable", "", 1)] }) }
}.All(changedMetadata => BundleImporter.ComputeFingerprint(changedMetadata) != BundleImporter.ComputeFingerprint(metadata)), "source kind table namespace pointer and physical count are bound into bundle identity");
var orderedMetadata = metadata with { Sources = metadata.Sources.SetItem(0, metadata.Sources[0] with { Tables = [new("WeaponTable", "", 2), new("AdditionalTable", "", 2)] }) };
var reorderedMetadata = orderedMetadata with { Sources = [.. orderedMetadata.Sources.Reverse().Select(source => source with { Tables = [.. source.Tables.Reverse()] })] };
Check(BundleImporter.ComputeFingerprint(orderedMetadata) == BundleImporter.ComputeFingerprint(reorderedMetadata), "equivalent source and table descriptor ordering has a deterministic fingerprint");
var repeatedManifest = Create("duplicate-json-manifest");
File.WriteAllText(repeatedManifest.ManifestPath, File.ReadAllText(repeatedManifest.ManifestPath).Replace("\"schemaVersion\": 1", "\"schemaVersion\": 2, \"schemaVersion\": 1", StringComparison.Ordinal));
Check(BundleImporter.Load(repeatedManifest.ManifestPath).Errors.Any(error => error.Contains("Duplicate JSON property", StringComparison.Ordinal)), "manifest conflicting duplicate property rejects before last-property-wins deserialization");
var repeatedPayload = Create("duplicate-json-payload");
repeatedPayload.RewritePayloadBytes(System.Text.Encoding.UTF8.GetBytes(File.ReadAllText(repeatedPayload.PayloadPath).Replace("\"nativeId\": \"7\"", "\"nativeId\": \"8\", \"nativeId\": \"7\"", StringComparison.Ordinal)));
Check(BundleImporter.Load(repeatedPayload.ManifestPath).Errors.Any(error => error.Contains("Duplicate JSON property", StringComparison.Ordinal)), "rehashed payload rejects duplicate nested native identity properties");
var repeatedSource = Create("duplicate-json-source-native-id");
repeatedSource.RewriteSourceBytes("rows", System.Text.Encoding.UTF8.GetBytes(File.ReadAllText(repeatedSource.SourcePath).Replace("\"id\":7", "\"id\":8,\"id\":7", StringComparison.Ordinal)));
Check(BundleImporter.Load(repeatedSource.ManifestPath).Errors.Any(error => error.Contains("Duplicate JSON property", StringComparison.Ordinal)), "rehashed source native ID rejects ambiguity even when the last ID matches the exact fact");
var repeatedReceipt = Create("duplicate-json-source-receipt");
var receiptPath = Path.Combine(repeatedReceipt.Root, "sources", "build.json");
repeatedReceipt.RewriteSourceBytes("build", System.Text.Encoding.UTF8.GetBytes(File.ReadAllText(receiptPath).Replace("\"steamBuild\":\"synthetic-build\"", "\"steamBuild\":\"different-first\",\"steamBuild\":\"synthetic-build\"", StringComparison.Ordinal)));
Check(BundleImporter.Load(repeatedReceipt.ManifestPath).Errors.Any(error => error.Contains("Duplicate JSON property", StringComparison.Ordinal)), "duplicate properties in nested source receipts reject before identity reads");
var outside = Create("original-root");
Check(!BundleImporter.Load(outside.ManifestPath, [working + "-sibling"]).IsValid, "original verification refuses an unrelated root before reading its sources");
var store = new OfflineBundleStore(); store.TryLoad(valid.ManifestPath); var prior = store.Current;
var changed = Create("changed"); File.AppendAllText(changed.PayloadPath, " ");
Check(!store.TryLoad(changed.ManifestPath).IsValid && ReferenceEquals(store.Current, prior), "changed payload fails atomically and keeps previous valid state");
var sourceChanged = Create("source-changed"); File.AppendAllText(sourceChanged.SourcePath, " "); Check(Rejected(sourceChanged), "changed copied source cannot activate unchanged facts");
var originalChanged = Create("original-changed"); File.AppendAllText(Path.Combine(originalChanged.OriginalRoot, "rows.json"), " ");
Check(!BundleImporter.Load(originalChanged.ManifestPath, [originalChanged.OriginalRoot]).IsValid, "current original source change is detected when requested");
var missing = Create("missing"); File.Delete(missing.SourcePath); Check(Rejected(missing), "missing required source rejects the whole bundle");
var traversal = Create("traversal"); traversal.Rewrite(manifest => manifest with { Payloads = [manifest.Payloads[0] with { Path = "../outside.json" }] }); Check(Rejected(traversal), "parent traversal is rejected even with a recomputed manifest fingerprint");
var rooted = Create("rooted"); rooted.Rewrite(manifest => manifest with { Payloads = [manifest.Payloads[0] with { Path = rooted.PayloadPath }] }); Check(Rejected(rooted), "absolute payload paths cannot escape the bundle root");
var stream = Create("stream"); stream.Rewrite(manifest => manifest with { Payloads = [manifest.Payloads[0] with { Path = "facts/data.json:stream" }] }); Check(Rejected(stream), "alternate data streams are rejected");
var schema = Create("schema"); schema.Rewrite(manifest => manifest with { SchemaVersion = 2 }); Check(Rejected(schema), "unsupported manifest schema rejects activation");
var payloadSchema = Create("payload-schema"); payloadSchema.RewritePayload(new(2, payloadSchema.Facts)); Check(Rejected(payloadSchema), "unsupported payload schema rejects activation");
var duplicate = Create("duplicate"); duplicate.RewritePayload(new(1, [duplicate.Facts[0], duplicate.Facts[0]])); Check(Rejected(duplicate), "duplicate fact identities cannot activate");
var physical = Create("physical"); physical.RewritePayload(new(1, [physical.Facts[0], physical.Facts[1] with { Source = physical.Facts[0].Source }])); Check(Rejected(physical), "two fact IDs cannot claim the same physical source row");
var native = Create("native"); native.RewritePayload(new(1, [native.Facts[0] with { NativeId = "8", Source = native.Facts[0].Source with { NativeId = "8" } }])); Check(Rejected(native), "physical row locator must match its original native ID");
var raw = Create("raw-fields"); raw.RewritePayload(new(1, [raw.Facts[0] with { Fields = raw.Facts[0].Fields.SetItem("attack", JsonSerializer.SerializeToElement(999)) }])); Check(Rejected(raw), "rehashed payload cannot alter native parameter values");
var omitted = Create("omitted"); omitted.RewritePayload(new(1, [omitted.Facts[0] with { Fields = ImmutableDictionary<string, JsonElement>.Empty }])); Check(Rejected(omitted), "omitted raw source fields cannot silently become unknown or zero");
var label = Create("label"); label.RewritePayload(new(1, [label.Facts[0] with { Name = "invented native name", LabelKind = "native_localization", Aliases = ["invented native name"] }])); Check(Rejected(label), "rehashed facts cannot invent native names or aliases without exact source rows");
var table = Create("table"); table.Rewrite(manifest => manifest with { Sources = [manifest.Sources[0] with { Tables = [new("WeaponTable", "", 1)] }, manifest.Sources[1]] }); Check(Rejected(table), "declared physical row counts are checked against source arrays");
var build = Create("build"); build.Rewrite(manifest => manifest with { Build = manifest.Build with { SteamBuild = "different" } }); Check(Rejected(build), "manifest build must match the copied hashed build receipt");
var bounds = Create("bounds"); bounds.Rewrite(manifest => manifest with { Payloads = [manifest.Payloads[0] with { Length = BundleImporter.MaximumFileBytes + 1 }] }); Check(Rejected(bounds), "oversize dependencies reject before allocation");
var nullEntry = Create("null-entry"); nullEntry.Rewrite(manifest => manifest with { Sources = [null!] }); Check(Rejected(nullEntry), "null dependency entries produce an atomic validation error");
var duplicatePath = Create("duplicate-path"); duplicatePath.Rewrite(manifest => manifest with { Payloads = [manifest.Payloads[0], manifest.Payloads[0]] }); Check(Rejected(duplicatePath), "duplicate dependency paths cannot be counted as independent evidence");
var linked = Create("reparse"); var link = Path.Combine(linked.Root, "linked");
try
{
    Directory.CreateSymbolicLink(link, Path.GetDirectoryName(linked.PayloadPath)!);
    linked.Rewrite(manifest => manifest with { Payloads = [manifest.Payloads[0] with { Path = "linked/data.json" }] });
    Check(Rejected(linked), "reparse/symlink dependency directories are rejected");
}
catch (Exception error) when (error is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
{
    if (OperatingSystem.IsWindows())
    {
        var start = new System.Diagnostics.ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        start.ArgumentList.Add("/c"); start.ArgumentList.Add("mklink"); start.ArgumentList.Add("/J"); start.ArgumentList.Add(link); start.ArgumentList.Add(Path.GetDirectoryName(linked.PayloadPath)!);
        using var process = System.Diagnostics.Process.Start(start)!;
        if (!process.WaitForExit(5000)) { process.Kill(); throw new InvalidOperationException("Bounded junction fixture creation timed out."); }
        if (process.ExitCode != 0) throw new InvalidOperationException("Cannot create reparse fixture: " + process.StandardError.ReadToEnd());
        linked.Rewrite(manifest => manifest with { Payloads = [manifest.Payloads[0] with { Path = "linked/data.json" }] });
        Check(Rejected(linked), "junction dependency directories are rejected");
    }
    else throw new InvalidOperationException("Cannot create required symlink fixture.", error);
}
if (args.Length == 2 && args[0] == "--actual")
{
    var actual = BundleImporter.Load(args[1]);
    Check(actual.IsValid && actual.Bundle!.Facts.Length > 0, "actual private bundle snapshots pass the same public importer");
    Console.WriteLine("ACTUAL " + actual.Bundle!.Fingerprint + " facts=" + actual.Bundle.Facts.Length + " originalsReread=" + actual.Bundle.OriginalSourcesVerified);
}
Console.WriteLine("RESULT PASS " + passed + " checks; fixture root " + working);

sealed class Fixture
{
    public string Root { get; }
    public string ManifestPath => Path.Combine(Root, "manifest.json");
    public string PayloadPath => Path.Combine(Root, "facts", "data.json");
    public string SourcePath => Path.Combine(Root, "sources", "rows.json");
    public string OriginalRoot => Path.Combine(Root, "originals");
    public ImmutableArray<StaticFact> Facts { get; }
    private BundleManifest _manifest;
    public BundleManifest Manifest => _manifest;
    public Fixture(string root)
    {
        Root = root; Directory.CreateDirectory(Path.Combine(root, "sources")); Directory.CreateDirectory(Path.Combine(root, "facts")); Directory.CreateDirectory(OriginalRoot);
        var rows = JsonSerializer.SerializeToUtf8Bytes(new[] { new { id = 7, ordinal = 0, name = "fixture weapon", fields = new { attack = 10 } }, new { id = 7, ordinal = 1, name = "fixture weapon", fields = new { attack = 12 } } });
        File.WriteAllBytes(SourcePath, rows); File.WriteAllBytes(Path.Combine(OriginalRoot, "rows.json"), rows);
        var build = new BundleBuild("synthetic-build", "fixture-1", "1", new('a', 64), new('b', 64));
        var receipt = JsonSerializer.SerializeToUtf8Bytes(new { game = new { steamBuild = build.SteamBuild, executableVersion = build.ExecutableVersion, regulationVersion = build.RegulationVersion, regulationSha256 = build.RegulationSha256, executableSha256 = build.ExecutableSha256 } });
        File.WriteAllBytes(Path.Combine(root, "sources", "build.json"), receipt); File.WriteAllBytes(Path.Combine(OriginalRoot, "build.json"), receipt);
        Facts = [.. Enumerable.Range(0, 2).Select(index => new StaticFact { Id = "fixture-" + index, Kind = StaticFactKind.Weapon, NativeId = "7", Name = "fixture weapon", LabelKind = "tool_annotation", Source = new("rows", "WeaponTable", index, "7"), Fields = ImmutableDictionary<string, JsonElement>.Empty.Add("attack", JsonSerializer.SerializeToElement(index == 0 ? 10 : 12)) })];
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new FactPayload(1, Facts), BundleJson.Options); File.WriteAllBytes(PayloadPath, bytes);
        _manifest = new() { SchemaVersion = 1, BundleKind = "private_static_facts", Build = build, Fingerprint = "", Sources = [new("rows", "sources/rows.json", rows.Length, BundleImporter.Hash(rows), Path.Combine(OriginalRoot, "rows.json"), "synthetic", [new("WeaponTable", "", 2)]), new("build", "sources/build.json", receipt.Length, BundleImporter.Hash(receipt), Path.Combine(OriginalRoot, "build.json"), "build_receipt", [])], Payloads = [new("facts/data.json", bytes.Length, BundleImporter.Hash(bytes))], Gaps = ["Synthetic fixture; no live game claim."] };
        Rewrite(manifest => manifest);
    }
    public void Rewrite(Func<BundleManifest, BundleManifest> change)
    {
        _manifest = change(_manifest);
        // Invalid null inputs are deliberately serialized without invoking the fingerprint helper.
        _manifest = _manifest with { Fingerprint = _manifest.Sources.Any(source => source is null) ? new('c', 64) : BundleImporter.ComputeFingerprint(_manifest) };
        File.WriteAllBytes(ManifestPath, JsonSerializer.SerializeToUtf8Bytes(_manifest, BundleJson.Options));
    }
    public void RewritePayload(FactPayload payload)
    {
        RewritePayloadBytes(JsonSerializer.SerializeToUtf8Bytes(payload, BundleJson.Options));
    }
    public void RewritePayloadBytes(byte[] bytes)
    {
        File.WriteAllBytes(PayloadPath, bytes);
        Rewrite(manifest => manifest with { Payloads = [manifest.Payloads[0] with { Length = bytes.Length, Sha256 = BundleImporter.Hash(bytes) }] });
    }
    public void RewriteSourceBytes(string sourceId, byte[] bytes)
    {
        var source = _manifest.Sources.Single(source => source.Id == sourceId);
        File.WriteAllBytes(Path.Combine(Root, source.Path), bytes);
        Rewrite(manifest => manifest with { Sources = [.. manifest.Sources.Select(item => item.Id == sourceId ? item with { Length = bytes.Length, Sha256 = BundleImporter.Hash(bytes) } : item)] });
    }
}
