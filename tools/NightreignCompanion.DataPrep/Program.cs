using System.Collections.Immutable;
using System.Text.Json;
using NightreignCompanion.Data;

if (args.Length != 4 || args[0] != "--config" || args[2] != "--output")
    throw new ArgumentException("Usage: DataPrep --config <private-inputs.json> --output <new-repository-local-folder>");
var root = FindRoot();
var local = Path.GetFullPath(Path.Combine(root, "local"));
var output = Path.GetFullPath(args[3]);
if (!output.StartsWith(local + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) || Directory.Exists(output) || File.Exists(output))
    throw new InvalidOperationException("Choose a new output directory inside this repository local/. Existing bundles are never overwritten.");
NoReparse(local); NoReparse(Path.GetDirectoryName(output)!);
if (new FileInfo(args[1]).Length > 1_048_576) throw new InvalidOperationException("Preparation config exceeds 1 MiB.");
var configBytes = File.ReadAllBytes(args[1]);
var config = JsonSerializer.Deserialize<PreparationConfig>(configBytes, BundleJson.Options) ?? throw new InvalidOperationException("Missing config.");
if (config.SchemaVersion != 1 || config.Inputs.IsDefaultOrEmpty || config.Inputs.Length > 60) throw new InvalidOperationException("Invalid preparation config schema/count.");
var staging = output + ".preparing-" + Guid.NewGuid().ToString("N");
Directory.CreateDirectory(Path.Combine(staging, "sources")); Directory.CreateDirectory(Path.Combine(staging, "facts"));
var sources = ImmutableArray.CreateBuilder<BundleSource>();
var facts = ImmutableArray.CreateBuilder<StaticFact>();
var documents = new Dictionary<string, JsonDocument>(StringComparer.Ordinal);
try
{
    foreach (var input in config.Inputs)
    {
        if (string.IsNullOrWhiteSpace(input.Id) || input.Id.Any(character => !char.IsAsciiLetterOrDigit(character) && character != '-')) throw new InvalidOperationException("Unsafe preparation input ID.");
        NoReparse(input.Path);
        using var stream = new FileStream(input.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length is <= 0 or > BundleImporter.MaximumFileBytes) throw new InvalidOperationException("Preparation input exceeds file boundary: " + input.Id);
        var bytes = new byte[(int)stream.Length]; stream.ReadExactly(bytes);
        var relative = "sources/" + input.Id + (input.Format == "binary" ? ".bin" : ".json");
        File.WriteAllBytes(Path.Combine(staging, relative), bytes);
        var tables = ImmutableArray.CreateBuilder<SourceTable>();
        if (input.Format != "binary") documents.Add(input.Id, JsonDocument.Parse(bytes, new() { MaxDepth = 64 }));
        if (input.Format == "table") tables.Add(new(input.Table ?? throw new InvalidOperationException("Table name required."), "", documents[input.Id].RootElement.GetArrayLength()));
        else if (input.Format == "labels")
            foreach (var kind in new[] { "weapons", "effects" }) tables.Add(new(kind, "/" + kind, documents[input.Id].RootElement.GetProperty(kind).GetArrayLength()));
        else if (input.Format == "expedition")
            foreach (var table in documents[input.Id].RootElement.GetProperty("tables").EnumerateObject())
                tables.Add(new(table.Name, "/tables/" + table.Name + "/rows", table.Value.GetProperty("rows").GetArrayLength()));
        else if (input.Format == "guide") tables.Add(new("GuideRule", "/rules", documents[input.Id].RootElement.GetProperty("rules").GetArrayLength()));
        else if (input.Format is not ("document" or "binary" or "build_receipt")) throw new InvalidOperationException("Unsupported input format.");
        sources.Add(new(input.Id, relative, bytes.LongLength, BundleImporter.Hash(bytes), Path.GetFullPath(input.Path), input.Format == "guide" ? "community_guidance" : input.Format, tables.ToImmutable()));
    }
    var labelInput = config.Inputs.SingleOrDefault(input => input.Format == "labels");
    var labels = new Dictionary<(string Kind, string Id), (JsonElement Row, int Index)>();
    if (labelInput is not null)
    {
        var catalog = documents[labelInput.Id].RootElement;
        if (catalog.GetProperty("schemaVersion").GetInt32() != 1 || catalog.GetProperty("build").GetString() != $"steam{config.Build.SteamBuild}-exe{config.Build.ExecutableVersion}-reg{config.Build.RegulationVersion}") throw new InvalidOperationException("Label catalog schema/build does not match selected source snapshot.");
        foreach (var kind in new[] { "weapons", "effects" })
        {
            var index = 0;
            foreach (var row in catalog.GetProperty(kind).EnumerateArray())
            {
                if (!labels.TryAdd((kind, Id(row.GetProperty("id"))), (row, index++))) throw new InvalidOperationException("Duplicate label identity.");
            }
        }
    }
    foreach (var input in config.Inputs)
    {
        if (input.Format == "table")
        {
            var kind = input.Kind ?? throw new InvalidOperationException("Fact kind required."); var index = 0;
            foreach (var row in documents[input.Id].RootElement.EnumerateArray())
            {
                var id = Id(row.GetProperty("id")); var table = input.Table!; var aliases = ImmutableArray<string>.Empty;
                var name = table + " #" + id; string? family = null; var labelKind = "unresolved_identifier";
                var related = ImmutableArray<SourceLocator>.Empty;
                // Native IDs are scoped to PARAM tables. A custom-weapon template ID is
                // not a base weapon ID, even when the same integer occurs in both tables.
                var group = table == "EquipParamWeapon" ? "weapons" : table == "AttachEffectParam" ? "effects" : "";
                if (labelInput is not null && labels.TryGetValue((group, id), out var label))
                {
                    aliases = [.. label.Row.GetProperty("aliases").EnumerateArray().Select(value => value.GetString()!).Where(value => !string.IsNullOrWhiteSpace(value))];
                    name = Text(label.Row, "nameZhHans") ?? Text(label.Row, "nameEnglish") ?? name;
                    family = aliases.IsEmpty ? null : Text(label.Row, "family"); labelKind = aliases.IsEmpty ? "unresolved_identifier" : Text(label.Row, "labelKind") ?? labelKind;
                    related = [new(labelInput.Id, group, label.Index, id)];
                }
                else if (Text(row, "name") is { } annotation) { name = annotation; labelKind = "tool_annotation"; }
                facts.Add(new()
                {
                    Id = input.Id + "." + index, Kind = kind, NativeId = id, Name = name, Family = family, LabelKind = labelKind,
                    Aliases = aliases, Source = new(input.Id, table, index, id), RelatedSources = related,
                    Fields = row.GetProperty("fields").EnumerateObject().ToImmutableDictionary(field => field.Name, field => field.Value.Clone()),
                    Gaps = ["Static configuration only; field names are reader annotations. No ownership, active effect, complete damage formula, drop probability or encounter success is inferred."]
                }); index++;
            }
        }
        else if (input.Format == "expedition")
        {
            var tables = documents[input.Id].RootElement.GetProperty("tables");
            var flags = tables.GetProperty("LotResultMapPatternFlag").GetProperty("rows").EnumerateArray().ToArray();
            var spots = tables.GetProperty("LotResultSmallBaseAndSpot").GetProperty("rows").EnumerateArray().ToArray();
            var index = 0;
            foreach (var row in tables.GetProperty("LotResultPlayAreaParam").GetProperty("rows").EnumerateArray())
            {
                var id = Id(row.GetProperty("id")); var pattern = row.GetProperty("fields").GetProperty("patternId").GetInt32();
                var relevantFlags = flags.Where(item => item.GetProperty("fields").GetProperty("patternId").GetInt32() == pattern).ToArray();
                var relevantSpots = spots.Where(item => item.GetProperty("fields").GetProperty("patternId").GetInt32() == pattern).ToArray();
                var related = relevantFlags.Select(item => new SourceLocator(input.Id, "LotResultMapPatternFlag", item.GetProperty("ordinal").GetInt32(), Id(item.GetProperty("id"))))
                    .Concat(relevantSpots.Select(item => new SourceLocator(input.Id, "LotResultSmallBaseAndSpot", item.GetProperty("ordinal").GetInt32(), Id(item.GetProperty("id"))))).ToImmutableArray();
                var fields = row.GetProperty("fields").EnumerateObject().ToImmutableDictionary(field => field.Name, field => field.Value.Clone())
                    .Add("_patternFlags", JsonSerializer.SerializeToElement(relevantFlags)).Add("_placements", JsonSerializer.SerializeToElement(relevantSpots));
                facts.Add(new() { Id = input.Id + "." + index, Kind = StaticFactKind.Pattern, NativeId = id, Name = "Pattern " + pattern, Source = new(input.Id, "LotResultPlayAreaParam", index, id), RelatedSources = related, Fields = fields,
                    Gaps = ["Explicit pattern-ID joins describe candidate static templates; current expedition identity, global transform, walkable connectivity and travel/clearance durations are unknown."] }); index++;
            }
        }
        else if (input.Format == "guide")
        {
            var index = 0;
            foreach (var row in documents[input.Id].RootElement.GetProperty("rules").EnumerateArray())
            {
                var id = row.GetProperty("id").GetString()!;
                facts.Add(new() { Id = input.Id + "." + index, Kind = StaticFactKind.Guide, NativeId = id,
                    Name = row.GetProperty("recommendation").GetString()!, LabelKind = "community_guidance", Source = new(input.Id, "GuideRule", index, id),
                    Fields = row.EnumerateObject().ToImmutableDictionary(field => field.Name, field => field.Value.Clone()),
                    Gaps = ["Community advice has unknown version coverage and no novice success/duration threshold; conflicts remain in the copied source catalog."] }); index++;
            }
        }
    }
    var payloads = ImmutableArray.CreateBuilder<BundleFile>();
    foreach (var group in facts.GroupBy(fact => fact.Kind))
    {
        var payloadBytes = CanonicalBytes(new FactPayload(1, [.. group]));
        if (payloadBytes.LongLength > BundleImporter.MaximumFileBytes) throw new InvalidOperationException("A fact-kind payload exceeds 64 MiB; reduce or split the selected input explicitly.");
        var payload = new BundleFile("facts/" + group.Key.ToString().ToLowerInvariant() + ".json", payloadBytes.LongLength, BundleImporter.Hash(payloadBytes));
        File.WriteAllBytes(Path.Combine(staging, payload.Path), payloadBytes); payloads.Add(payload);
    }
    var manifest = new BundleManifest { SchemaVersion = 1, BundleKind = "private_static_facts", Build = config.Build, Fingerprint = "", Sources = sources.ToImmutable(), Payloads = payloads.ToImmutable(),
        Gaps = ["Static templates are not the current outing, owned inventory, rolled effects or walkable routes.", "Unknown effect activation/stacking, conditional modifiers and final combat damage remain unresolved.", "Native hero status rows contain level knots, not an independently verified interpolation formula.", "Missing native names remain identifier labels; no translated spell or hero names are guessed."] };
    manifest = manifest with { Fingerprint = BundleImporter.ComputeFingerprint(manifest) };
    var manifestPath = Path.Combine(staging, "manifest.json");
    File.WriteAllBytes(manifestPath, JsonSerializer.SerializeToUtf8Bytes(manifest, BundleJson.Options));
    var allowed = config.Inputs.Select(input => Path.GetDirectoryName(Path.GetFullPath(input.Path))!).Distinct().ToArray();
    var verified = BundleImporter.Load(manifestPath, allowed);
    if (!verified.IsValid) throw new InvalidOperationException(string.Join(" ", verified.Errors));
    Directory.Move(staging, output);
    Console.WriteLine(JsonSerializer.Serialize(new { manifest = Path.Combine(output, "manifest.json"), facts = facts.Count, sources = sources.Count, manifest.Fingerprint, originalSourcesVerified = verified.Bundle!.OriginalSourcesVerified, kinds = facts.GroupBy(fact => fact.Kind).ToDictionary(group => group.Key.ToString(), group => group.Count()) }, BundleJson.Options));
}
finally { foreach (var document in documents.Values) document.Dispose(); }

static string Id(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();
static byte[] CanonicalBytes(FactPayload payload)
{
    using var output = new MemoryStream();
    using (var writer = new Utf8JsonWriter(output, new() { Indented = true }))
        Write(JsonSerializer.SerializeToElement(payload, BundleJson.Options), writer);
    return output.ToArray();
    static void Write(JsonElement element, Utf8JsonWriter writer)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            writer.WriteStartObject();
            foreach (var property in element.EnumerateObject().OrderBy(property => property.Name, StringComparer.Ordinal))
            { writer.WritePropertyName(property.Name); Write(property.Value, writer); }
            writer.WriteEndObject();
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            writer.WriteStartArray(); foreach (var value in element.EnumerateArray()) Write(value, writer); writer.WriteEndArray();
        }
        else element.WriteTo(writer);
    }
}
static string? Text(JsonElement row, string name) => row.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString() : null;
static string FindRoot()
{
    var directory = new DirectoryInfo(Environment.CurrentDirectory);
    while (directory is not null) { if (File.Exists(Path.Combine(directory.FullName, "AGENTS.md")) && Directory.Exists(Path.Combine(directory.FullName, "src"))) return directory.FullName; directory = directory.Parent; }
    throw new InvalidOperationException("Run the preparation tool from this repository.");
}
static void NoReparse(string path)
{
    var current = Path.GetFullPath(path);
    while (!string.IsNullOrEmpty(current))
    {
        if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new InvalidOperationException("Preparation paths cannot traverse reparse points.");
        current = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(current));
    }
}
internal sealed record PreparationInput(string Id, string Path, string Format, string? Table = null, StaticFactKind? Kind = null);
internal sealed record PreparationConfig(int SchemaVersion, BundleBuild Build, ImmutableArray<PreparationInput> Inputs);
