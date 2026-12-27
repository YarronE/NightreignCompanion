using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NightreignCompanion.Data;

public static class BundleImporter
{
    public const int MaximumManifestBytes = 1_048_576;
    public const long MaximumFileBytes = 67_108_864;
    public const long MaximumTotalBytes = 268_435_456;

    public static BundleImportResult Load(string manifestPath, IEnumerable<string>? allowedOriginalRoots = null)
    {
        try
        {
            var fullManifest = Path.GetFullPath(manifestPath);
            var root = Path.GetDirectoryName(fullManifest)!;
            CheckChain(root); CheckChain(fullManifest);
            var manifestBytes = ReadBounded(fullManifest, MaximumManifestBytes);
            using var manifestTree = ParseStrict(manifestBytes, "manifest");
            var manifest = manifestTree.RootElement.Deserialize<BundleManifest>(BundleJson.Options) ?? throw Invalid("Manifest is empty.");
            Require(manifest.SchemaVersion == 1 && manifest.BundleKind == "private_static_facts", "Unsupported bundle schema or kind.");
            Require(manifest.Build is not null && !string.IsNullOrWhiteSpace(manifest.Build.SteamBuild)
                && !string.IsNullOrWhiteSpace(manifest.Build.ExecutableVersion) && !string.IsNullOrWhiteSpace(manifest.Build.RegulationVersion)
                && IsHash(manifest.Build.RegulationSha256) && IsHash(manifest.Build.ExecutableSha256), "Missing exact source build identity/hashes.");
            Require(!manifest.Sources.IsDefaultOrEmpty && manifest.Sources.Length <= 64 && !manifest.Payloads.IsDefaultOrEmpty && manifest.Payloads.Length <= 16 && !manifest.Gaps.IsDefault, "Invalid source/payload collections.");
            Require(manifest.Sources.All(source => source is not null) && manifest.Payloads.All(payload => payload is not null)
                && manifest.Gaps.All(gap => !string.IsNullOrWhiteSpace(gap)), "Null dependency or invalid evidence gap.");
            Require(IsHash(manifest.Fingerprint) && manifest.Fingerprint == ComputeFingerprint(manifest), "Manifest fingerprint does not match dependencies/build.");
            var declaredPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Path.GetFileName(fullManifest) };
            var sourceRows = new Dictionary<(string Source, string Table), ImmutableArray<SourceRow>>();
            var sourceIds = new HashSet<string>(StringComparer.Ordinal);
            var buildReceipts = 0;
            long total = manifestBytes.Length;
            var originals = allowedOriginalRoots?.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (originals is not null) Require(originals.Length > 0, "Original verification requires explicit allowed roots.");
            foreach (var source in manifest.Sources)
            {
                Require(source is not null && IsId(source.Id) && sourceIds.Add(source.Id) && !string.IsNullOrWhiteSpace(source.Kind)
                    && !string.IsNullOrWhiteSpace(source.OriginalPath) && !source.Tables.IsDefault && source.Tables.Length <= 64, "Invalid/duplicate source identity.");
                var bytes = Dependency(root, source.Path, source.Length, source.Sha256, declaredPaths, ref total);
                if (originals is not null)
                {
                    var original = Path.GetFullPath(source.OriginalPath);
                    Require(Path.IsPathFullyQualified(source.OriginalPath) && originals.Any(allowed => IsInside(original, allowed)), "Original source is outside the explicitly allowed roots: " + source.Id);
                    CheckChain(original);
                    var originalBytes = ReadBounded(original, MaximumFileBytes);
                    Require(originalBytes.LongLength == source.Length && Hash(originalBytes) == source.Sha256, "Original source changed: " + source.Id);
                }
                if (source.Tables.IsEmpty && source.Kind is not ("build_receipt" or "document")) continue;
                using var document = ParseStrict(bytes, "source " + source.Id);
                if (source.Kind == "build_receipt")
                {
                    var game = document.RootElement.GetProperty("game");
                    Require(game.GetProperty("steamBuild").GetString() == manifest.Build.SteamBuild
                        && game.GetProperty("executableVersion").GetString() == manifest.Build.ExecutableVersion
                        && game.GetProperty("regulationVersion").GetString() == manifest.Build.RegulationVersion
                        && game.GetProperty("regulationSha256").GetString() == manifest.Build.RegulationSha256
                        && game.GetProperty("executableSha256").GetString() == manifest.Build.ExecutableSha256, "Build receipt and manifest identities disagree.");
                    buildReceipts++;
                }
                foreach (var table in source.Tables)
                {
                    Require(table is not null && IsId(table.Table) && table.PhysicalRows is >= 0 and <= 200_000 && table.JsonPointer is not null, "Invalid source table layout.");
                    var rows = Pointer(document.RootElement, table.JsonPointer);
                    Require(rows.ValueKind == JsonValueKind.Array && rows.GetArrayLength() == table.PhysicalRows, "Source table row count mismatch: " + source.Id + "/" + table.Table);
                    var ids = ImmutableArray.CreateBuilder<SourceRow>(); var ordinal = 0;
                    foreach (var row in rows.EnumerateArray())
                    {
                        Require(row.ValueKind == JsonValueKind.Object && row.TryGetProperty("id", out _), "Source row lacks native ID.");
                        var id = NativeId(row.GetProperty("id"));
                        if (row.TryGetProperty("ordinal", out var physical)) Require(physical.TryGetInt32(out var supplied) && supplied == ordinal, "Source physical ordinal mismatch.");
                        ids.Add(new(id, row.Clone())); ordinal++;
                    }
                    Require(sourceRows.TryAdd((source.Id, table.Table), ids.ToImmutable()), "Duplicate source table identity.");
                }
            }
            Require(buildReceipts == 1, "Exactly one source-bound build receipt is required.");
            var facts = ImmutableArray.CreateBuilder<StaticFact>();
            var factIds = new HashSet<string>(StringComparer.Ordinal);
            var primaryRows = new HashSet<(string Source, string Table, int Row)>();
            foreach (var payload in manifest.Payloads)
            {
                Require(payload is not null, "Null payload.");
                var bytes = Dependency(root, payload.Path, payload.Length, payload.Sha256, declaredPaths, ref total);
                using var payloadTree = ParseStrict(bytes, "payload " + payload.Path);
                var data = payloadTree.RootElement.Deserialize<FactPayload>(BundleJson.Options) ?? throw Invalid("Empty fact payload.");
                Require(data.SchemaVersion == 1 && !data.Facts.IsDefault && data.Facts.Length <= 25_000, "Invalid fact payload schema/count.");
                foreach (var fact in data.Facts)
                {
                    Require(fact is not null && IsId(fact.Id) && factIds.Add(fact.Id) && Enum.IsDefined(fact.Kind)
                        && !string.IsNullOrWhiteSpace(fact.Name) && fact.Name.Length <= 4096 && !string.IsNullOrWhiteSpace(fact.NativeId)
                        && !fact.Aliases.IsDefault && fact.Aliases.Length <= 64 && fact.Aliases.All(alias => !string.IsNullOrWhiteSpace(alias) && alias.Length <= 4096)
                        && !fact.RelatedSources.IsDefault && fact.RelatedSources.Length <= 512 && !fact.Gaps.IsDefault && fact.Fields is not null && fact.Fields.Count <= 2048, "Invalid or duplicate static fact.");
                    var originalRow = ValidateLocator(fact.Source, sourceRows);
                    Require(fact.NativeId == fact.Source.NativeId && primaryRows.Add((fact.Source.SourceId, fact.Source.Table, fact.Source.PhysicalRow)), "Duplicate physical fact row or inconsistent native identity.");
                    foreach (var related in fact.RelatedSources) ValidateLocator(related, sourceRows);
                    Require(fact.Fields.All(field => !string.IsNullOrWhiteSpace(field.Key) && field.Key.Length <= 256 && field.Value.ValueKind != JsonValueKind.Undefined), "Invalid raw fact fields.");
                    var originalFields = originalRow.TryGetProperty("fields", out var fields) ? fields : originalRow;
                    ValidateLabel(fact, originalRow, originalFields, sourceRows);
                    foreach (var field in originalFields.EnumerateObject())
                        Require(fact.Fields.TryGetValue(field.Name, out var copied) && JsonElement.DeepEquals(copied, field.Value), "Fact altered or omitted native field: " + fact.Id + "/" + field.Name);
                    foreach (var extra in fact.Fields.Where(field => !originalFields.TryGetProperty(field.Key, out _)))
                    {
                        Require(fact.Kind == StaticFactKind.Pattern && extra.Key is "_patternFlags" or "_placements" && extra.Value.ValueKind == JsonValueKind.Array, "Unsupported derived fact field.");
                        var table = extra.Key == "_patternFlags" ? "LotResultMapPatternFlag" : "LotResultSmallBaseAndSpot";
                        foreach (var joined in extra.Value.EnumerateArray())
                        {
                            var locator = new SourceLocator(fact.Source.SourceId, table, joined.GetProperty("ordinal").GetInt32(), NativeId(joined.GetProperty("id")));
                            Require(fact.RelatedSources.Contains(locator) && JsonElement.DeepEquals(joined, ValidateLocator(locator, sourceRows))
                                && joined.GetProperty("fields").GetProperty("patternId").GetInt32() == originalFields.GetProperty("patternId").GetInt32(), "Unproven pattern association.");
                        }
                    }
                    facts.Add(fact);
                    Require(facts.Count <= 50_000, "Bundle fact count exceeds boundary.");
                }
            }
            return new(new(manifest.Build, manifest.Fingerprint, facts.ToImmutable(), manifest.Sources,
                originals is null ? manifest.Gaps.Add("Original source paths were not reread; copied source snapshots and payloads were verified.") : manifest.Gaps, originals is not null), []);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException or InvalidOperationException or OverflowException or NotSupportedException or KeyNotFoundException or FormatException)
        { return new(null, [error.Message]); }
    }

    public static string ComputeFingerprint(BundleManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        Require(manifest.Build is not null && !manifest.Sources.IsDefault && !manifest.Payloads.IsDefault
            && manifest.Sources.All(source => source is not null && !source.Tables.IsDefault && source.Tables.All(table => table is not null))
            && manifest.Payloads.All(payload => payload is not null), "Cannot fingerprint incomplete source/payload metadata.");
        // Canonical descriptors bind row interpretation as well as bytes. JSON escaping
        // prevents ambiguous separators in user-supplied metadata strings.
        var descriptor = new
        {
            manifest.SchemaVersion, manifest.BundleKind, manifest.Build,
            Sources = manifest.Sources.OrderBy(source => source.Id, StringComparer.Ordinal).Select(source => new
            {
                source.Id, source.Path, source.Length, source.Sha256, source.Kind,
                Tables = source.Tables.OrderBy(table => table.Table, StringComparer.Ordinal).ThenBy(table => table.JsonPointer, StringComparer.Ordinal).ThenBy(table => table.PhysicalRows)
                    .Select(table => new { table.Table, table.JsonPointer, table.PhysicalRows }).ToArray()
            }).ToArray(),
            Payloads = manifest.Payloads.OrderBy(payload => payload.Path, StringComparer.Ordinal).Select(payload => new { payload.Path, payload.Length, payload.Sha256 }).ToArray()
        };
        return Hash(JsonSerializer.SerializeToUtf8Bytes(descriptor));
    }
    private static JsonDocument ParseStrict(byte[] bytes, string context)
    {
        var document = JsonDocument.Parse(bytes, new() { MaxDepth = 64 });
        try { CheckUniqueProperties(document.RootElement, context + "$"); return document; }
        catch { document.Dispose(); throw; }
    }
    private static void CheckUniqueProperties(JsonElement element, string path)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                Require(names.Add(property.Name), "Duplicate JSON property: " + path + "/" + property.Name);
                CheckUniqueProperties(property.Value, path + "/" + property.Name);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var item in element.EnumerateArray()) CheckUniqueProperties(item, path + "/" + index++);
        }
    }
    public static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    private static bool IsHash(string? value) => value is not null && Regex.IsMatch(value, "^[0-9a-f]{64}$", RegexOptions.CultureInvariant);
    private static string NativeId(JsonElement value)
    {
        var id = value.ValueKind == JsonValueKind.String ? value.GetString()
            : value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
        Require(!string.IsNullOrWhiteSpace(id) && id.Length <= 192, "Native row ID must be a bounded string or integer.");
        return id;
    }
    private static bool IsId(string? value) => value is not null && Regex.IsMatch(value, "^[A-Za-z0-9][A-Za-z0-9_.:-]{0,191}$", RegexOptions.CultureInvariant);
    private static bool IsInside(string path, string root) => path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    private sealed record SourceRow(string Id, JsonElement Row);
    private static void ValidateLabel(StaticFact fact, JsonElement originalRow, JsonElement originalFields,
        Dictionary<(string Source, string Table), ImmutableArray<SourceRow>> sources)
    {
        string? Text(JsonElement row, string property) => row.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString()) ? value.GetString() : null;
        if (fact.LabelKind == "native_localization")
        {
            var labels = fact.RelatedSources.Select(locator => ValidateLocator(locator, sources))
                .Where(row => row.TryGetProperty("aliases", out _) && NativeId(row.GetProperty("id")) == fact.NativeId).ToArray();
            Require(labels.Length == 1, "Native label requires exactly one source catalog row.");
            var label = labels[0]; var source = label.GetProperty("source");
            Require(source.GetProperty("table").GetString() == fact.Source.Table && source.GetProperty("physicalRow").GetInt32() == fact.Source.PhysicalRow
                && Text(label, "labelKind") == "native_localization" && fact.Name == (Text(label, "nameZhHans") ?? Text(label, "nameEnglish"))
                && fact.Family == Text(label, "family") && fact.Aliases.SequenceEqual(label.GetProperty("aliases").EnumerateArray().Select(alias => alias.GetString()!)), "Native label/alias/family does not match its exact parameter namespace and label source.");
        }
        else if (fact.LabelKind == "tool_annotation")
            Require(fact.Name == Text(originalRow, "name") && fact.Aliases.IsEmpty && fact.Family is null, "Tool annotation is not supported by its source row.");
        else if (fact.LabelKind == "community_guidance")
            Require(fact.Kind == StaticFactKind.Guide && fact.Name == Text(originalRow, "recommendation") && fact.Aliases.IsEmpty && fact.Family is null, "Community label is not supported by its source rule.");
        else
            Require(fact.LabelKind == "unresolved_identifier" && fact.Aliases.IsEmpty && fact.Family is null
                && (fact.Name == fact.Source.Table + " #" + fact.NativeId || fact.Kind == StaticFactKind.Pattern && fact.Name == "Pattern " + originalFields.GetProperty("patternId").GetInt32()), "Unresolved labels cannot carry guessed names, aliases or families.");
    }
    private static JsonElement ValidateLocator(SourceLocator? locator, Dictionary<(string Source, string Table), ImmutableArray<SourceRow>> sources)
    {
        Require(locator is not null && sources.TryGetValue((locator.SourceId, locator.Table), out _), "Unresolved source/table locator.");
        var rows = sources[(locator.SourceId, locator.Table)];
        Require(locator.PhysicalRow >= 0 && locator.PhysicalRow < rows.Length && rows[locator.PhysicalRow].Id == locator.NativeId, "Physical row/native ID locator mismatch.");
        return rows[locator.PhysicalRow].Row;
    }
    private static byte[] Dependency(string root, string relative, long length, string hash, HashSet<string> seen, ref long total)
    {
        Require(!string.IsNullOrWhiteSpace(relative) && !Path.IsPathRooted(relative) && !relative.Contains(':') && !relative.Any(char.IsControl), "Dependency paths must be relative and contain no streams.");
        var parts = relative.Split(['/', '\\']);
        Require(parts.All(part => part.Length > 0 && part is not ("." or "..") && !part.EndsWith('.') && !part.EndsWith(' ') && part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0), "Unsafe dependency path component.");
        var normalized = Path.Combine(parts);
        Require(seen.Add(normalized), "Duplicate dependency path.");
        var full = Path.GetFullPath(Path.Combine(root, normalized));
        Require(IsInside(full, root) && length is > 0 and <= MaximumFileBytes && IsHash(hash), "Invalid dependency path/length/hash.");
        total = checked(total + length); Require(total <= MaximumTotalBytes, "Bundle byte limit exceeded.");
        CheckChain(full);
        var bytes = ReadBounded(full, length);
        Require(bytes.LongLength == length && Hash(bytes) == hash, "Dependency length/hash mismatch: " + relative);
        return bytes;
    }
    private static byte[] ReadBounded(string path, long limit)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        Require(stream.Length > 0 && stream.Length <= limit, "File exceeds declared/bounded length: " + Path.GetFileName(path));
        var bytes = new byte[checked((int)stream.Length)]; stream.ReadExactly(bytes); CheckChain(path); return bytes;
    }
    private static void CheckChain(string path)
    {
        var current = Path.GetFullPath(path);
        while (!string.IsNullOrEmpty(current))
        {
            Require((File.GetAttributes(current) & FileAttributes.ReparsePoint) == 0, "Reparse/symbolic paths are not accepted: " + current);
            var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(current));
            if (parent == current) break;
            current = parent;
        }
    }
    private static JsonElement Pointer(JsonElement root, string pointer)
    {
        if (pointer.Length == 0) return root;
        Require(pointer.StartsWith('/'), "Invalid source JSON pointer.");
        foreach (var part in pointer[1..].Split('/'))
        {
            Require(root.ValueKind == JsonValueKind.Object, "Source table pointer is not an object path.");
            Require(root.TryGetProperty(part.Replace("~1", "/").Replace("~0", "~"), out root), "Source table pointer is missing.");
        }
        return root;
    }
    private static InvalidOperationException Invalid(string message) => new(message);
    private static void Require([DoesNotReturnIf(false)] bool condition, string message) { if (!condition) throw Invalid(message); }
}
