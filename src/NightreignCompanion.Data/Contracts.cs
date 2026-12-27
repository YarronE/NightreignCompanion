using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NightreignCompanion.Data;

public enum StaticFactKind { Weapon, Effect, Hero, Pattern, Shop, Enemy, Spell, Guide, ItemLot, Correction }
public sealed record BundleBuild(string SteamBuild, string ExecutableVersion, string RegulationVersion, string RegulationSha256, string ExecutableSha256);
public sealed record SourceTable(string Table, string JsonPointer, int PhysicalRows);
public sealed record BundleFile(string Path, long Length, string Sha256);
public sealed record BundleSource(string Id, string Path, long Length, string Sha256, string OriginalPath, string Kind, ImmutableArray<SourceTable> Tables);
public sealed record SourceLocator(string SourceId, string Table, int PhysicalRow, string NativeId);
public sealed record StaticFact
{
    public required string Id { get; init; }
    public required StaticFactKind Kind { get; init; }
    public required string NativeId { get; init; }
    public required string Name { get; init; }
    public string? Family { get; init; }
    public string LabelKind { get; init; } = "unresolved_identifier";
    public ImmutableArray<string> Aliases { get; init; } = [];
    public required SourceLocator Source { get; init; }
    public ImmutableArray<SourceLocator> RelatedSources { get; init; } = [];
    public ImmutableDictionary<string, JsonElement> Fields { get; init; } = ImmutableDictionary<string, JsonElement>.Empty;
    public ImmutableArray<string> Gaps { get; init; } = [];
}
public sealed record BundleManifest
{
    public required int SchemaVersion { get; init; }
    public required string BundleKind { get; init; }
    public required BundleBuild Build { get; init; }
    public required string Fingerprint { get; init; }
    public required ImmutableArray<BundleSource> Sources { get; init; }
    public required ImmutableArray<BundleFile> Payloads { get; init; }
    public ImmutableArray<string> Gaps { get; init; } = [];
}
public sealed record FactPayload(int SchemaVersion, ImmutableArray<StaticFact> Facts);
public sealed record OfflineBundle(BundleBuild Build, string Fingerprint, ImmutableArray<StaticFact> Facts,
    ImmutableArray<BundleSource> Sources, ImmutableArray<string> Gaps, bool OriginalSourcesVerified)
{
    public ImmutableArray<StaticFact> Search(string? query, StaticFactKind? kind = null, int limit = 100)
    {
        if (limit is < 1 or > 500) throw new ArgumentOutOfRangeException(nameof(limit));
        var normalized = query?.Normalize().Trim() ?? "";
        return [.. Facts.Where(fact => (!kind.HasValue || fact.Kind == kind) && (normalized.Length == 0
            || fact.Name.Contains(normalized, StringComparison.OrdinalIgnoreCase)
            || fact.NativeId.Contains(normalized, StringComparison.OrdinalIgnoreCase)
            || fact.Aliases.Any(alias => alias.Contains(normalized, StringComparison.OrdinalIgnoreCase))
            || fact.Family?.Contains(normalized, StringComparison.OrdinalIgnoreCase) == true)).Take(limit)];
    }
}
public sealed record BundleImportResult(OfflineBundle? Bundle, ImmutableArray<string> Errors)
{
    public bool IsValid => Bundle is not null && Errors.IsEmpty;
}
public sealed class OfflineBundleStore
{
    public OfflineBundle? Current { get; private set; }
    public BundleImportResult TryLoad(string manifestPath, IEnumerable<string>? allowedOriginalRoots = null)
    {
        var result = BundleImporter.Load(manifestPath, allowedOriginalRoots);
        if (result.IsValid) Current = result.Bundle;
        return result;
    }
}
public static class BundleJson
{
    public static JsonSerializerOptions Options { get; } = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter() },
        MaxDepth = 64, WriteIndented = true
    };
}
