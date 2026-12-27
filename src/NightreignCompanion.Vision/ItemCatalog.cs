using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace NightreignCompanion.Vision;

public sealed record CatalogSource(string Table, int PhysicalRow, string? Labels = null, string? SourceId = null, string? Location = null, int? TextId = null);
public sealed record CatalogEntry
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string? Family { get; init; }
    public string? RawFamilyCode { get; init; }
    public string LabelKind { get; init; } = "tool_annotation";
    public ImmutableArray<string> Aliases { get; init; } = [];
    public ImmutableArray<string> VerifiedAliases { get; init; } = [];
    public CatalogSource Source { get; init; } = new("", 0);
    public CatalogSource? LocalizationSource { get; init; }
    public CatalogSource? EnglishLocalizationSource { get; init; }
    public string? FamilySourceId { get; init; }
    public string? FamilyRaw { get; init; }
}
public enum CatalogMatchKind { Unknown, Ambiguous, Unverified, Verified }
public sealed record CatalogMatch(CatalogMatchKind Kind, CatalogEntry? Entry, ImmutableArray<string> PossibleIds, string? VisibleUpgradeSuffix = null, bool HumanConfirmed = false);
public sealed record CatalogLoadResult(ItemCatalog? Catalog, ImmutableArray<string> Errors) { public bool IsValid => Catalog is not null && Errors.IsEmpty; }

public sealed class ItemCatalog
{
    public string? Build { get; }
    public string SourceFingerprint { get; }
    public ImmutableArray<CatalogEntry> Weapons { get; }
    public ImmutableArray<CatalogEntry> Effects { get; }
    private readonly ImmutableDictionary<string, ImmutableArray<CatalogEntry>> _weaponAliases;
    private readonly ImmutableDictionary<string, ImmutableArray<CatalogEntry>> _effectAliases;
    private readonly ImmutableDictionary<string, string> _confirmedWeaponBindings = ImmutableDictionary<string, string>.Empty;

    public ItemCatalog(string? build, string sourceFingerprint, ImmutableArray<CatalogEntry> weapons, ImmutableArray<CatalogEntry> effects)
    {
        if (string.IsNullOrWhiteSpace(sourceFingerprint) || weapons.IsDefault || effects.IsDefault || weapons.Length > 20000 || effects.Length > 100000)
            throw new ArgumentException("Catalog identity/collections are invalid.");
        ValidateEntries(weapons); ValidateEntries(effects);
        Build = build; SourceFingerprint = sourceFingerprint; Weapons = weapons; Effects = effects;
        _weaponAliases = Index(weapons); _effectAliases = Index(effects);
    }
    private ItemCatalog(ItemCatalog previous, ImmutableArray<CatalogEntry> weapons, ImmutableDictionary<string, string> confirmedBindings)
        : this(previous.Build, previous.SourceFingerprint, weapons, previous.Effects)
    { _confirmedWeaponBindings = confirmedBindings; }
    public static ItemCatalog Empty { get; } = new(null, "empty-no-item-evidence", [], []);

    private static void ValidateEntries(ImmutableArray<CatalogEntry> entries)
    {
        if (entries.Any(e => e is null || string.IsNullOrWhiteSpace(e.Id) || string.IsNullOrWhiteSpace(e.Name) || e.Aliases.IsDefault || e.VerifiedAliases.IsDefault || e.Source is null || e.Source.PhysicalRow < 0 || string.IsNullOrWhiteSpace(e.Source.Table)) || entries.Select(e => e.Id).Distinct(StringComparer.Ordinal).Count() != entries.Length)
            throw new ArgumentException("Catalog entries require unique IDs, names, aliases and source rows.");
        foreach (var entry in entries)
            if (entry.Aliases.Any(a => string.IsNullOrWhiteSpace(a)) || entry.VerifiedAliases.Any(a => !entry.Aliases.Any(alias => Normalize(alias) == Normalize(a)) || string.IsNullOrWhiteSpace(a)))
                throw new ArgumentException("Verified aliases must be explicit nonempty aliases.");
    }
    private static ImmutableDictionary<string, ImmutableArray<CatalogEntry>> Index(ImmutableArray<CatalogEntry> entries) => entries
        .SelectMany(entry => entry.Aliases.Select(alias => (Alias: Normalize(alias), Entry: entry))).Where(pair => pair.Alias.Length > 0)
        .GroupBy(pair => pair.Alias, StringComparer.Ordinal).ToImmutableDictionary(group => group.Key, group => group.Select(pair => pair.Entry).DistinctBy(e => e.Id).ToImmutableArray(), StringComparer.Ordinal);

    public CatalogMatch ResolveWeapon(string visibleText)
    {
        CatalogMatch Exact(string text)
        {
            if (_confirmedWeaponBindings.TryGetValue(Normalize(text), out var selectedId))
            {
                var selected = Weapons.Single(entry => entry.Id == selectedId);
                return new(CatalogMatchKind.Verified, selected, [selected.Id], HumanConfirmed: true);
            }
            return Resolve(text, _weaponAliases);
        }
        var exact = Exact(visibleText);
        if (exact.Kind != CatalogMatchKind.Unknown) return exact;
        var normalized = Normalize(visibleText);
        var suffix = Regex.Match(normalized, @"\+[0-9]{1,2}$", RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(20));
        if (!suffix.Success || suffix.Index == 0) return exact;
        var basis = Exact(normalized[..suffix.Index]);
        return basis with { VisibleUpgradeSuffix = suffix.Value };
    }
    public CatalogMatch ResolveEffect(string visibleText) => Resolve(visibleText, _effectAliases);
    private static CatalogMatch Resolve(string text, ImmutableDictionary<string, ImmutableArray<CatalogEntry>> index)
    {
        var normalized = Normalize(text);
        if (!index.TryGetValue(normalized, out var entries)) return new(CatalogMatchKind.Unknown, null, []);
        if (entries.Length > 1) return new(CatalogMatchKind.Ambiguous, null, [.. entries.Select(e => e.Id).Order(StringComparer.Ordinal)]);
        var entry = entries[0];
        return new(entry.VerifiedAliases.Any(alias => Normalize(alias) == normalized) ? CatalogMatchKind.Verified : CatalogMatchKind.Unverified, entry, [entry.Id]);
    }
    public ItemCatalog WithConfirmedWeaponAlias(string id, string actualVisibleAlias)
    {
        if (string.IsNullOrWhiteSpace(actualVisibleAlias) || !Weapons.Any(e => e.Id == id)) throw new ArgumentException("Select an existing item ID and exact visible label.");
        var weapons = Weapons.Select(entry => entry.Id != id ? entry : entry with
        {
            Aliases = entry.Aliases.Any(a => Normalize(a) == Normalize(actualVisibleAlias)) ? entry.Aliases : entry.Aliases.Add(actualVisibleAlias),
            VerifiedAliases = entry.VerifiedAliases.Any(a => Normalize(a) == Normalize(actualVisibleAlias)) ? entry.VerifiedAliases : entry.VerifiedAliases.Add(actualVisibleAlias)
        }).ToImmutableArray();
        return new(this, weapons, _confirmedWeaponBindings.SetItem(Normalize(actualVisibleAlias), id));
    }
    public static string Normalize(string? value)
    {
        if (string.IsNullOrEmpty(value)) return "";
        var result = new StringBuilder();
        foreach (var rune in value.Normalize(NormalizationForm.FormKC).EnumerateRunes())
            if (!Rune.IsWhiteSpace(rune) && Rune.GetUnicodeCategory(rune) != UnicodeCategory.Control) result.Append(Rune.ToUpperInvariant(rune));
        return result.ToString();
    }

    /// <summary>Reads labels only. It does not follow paths or activate effects from candidate pools.</summary>
    public static CatalogLoadResult Load(string json)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(json) || json.Length > 32_000_000) return new(null, ["物品字典为空或超过原型大小限制。"]);
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 24 });
            var root = document.RootElement;
            if (root.GetProperty("schemaVersion").GetInt32() != 1) return new(null, ["物品字典版本不兼容。"]);
            string? Text(JsonElement value, string name) => value.TryGetProperty(name, out var property) && property.ValueKind == JsonValueKind.String ? property.GetString() : null;
            CatalogSource ParseSource(JsonElement value, string defaultTable) => new(Text(value, "table") ?? defaultTable, value.GetProperty("physicalRow").GetInt32(), Text(value, "labels"), Text(value, "sourceId"), Text(value, "location"), value.TryGetProperty("textId", out var textId) && textId.TryGetInt32(out var parsedId) ? parsedId : null);
            ImmutableArray<CatalogEntry> ParseEntries(string name)
            {
                if (!root.TryGetProperty(name, out var array)) return [];
                var entries = ImmutableArray.CreateBuilder<CatalogEntry>();
                foreach (var item in array.EnumerateArray())
                {
                    var source = item.GetProperty("source");
                    var chinese = Text(item, "nameZhHans");
                    var english = Text(item, "nameEnglish") ?? Text(item, "toolLabel") ?? Text(item, "name");
                    var labelKind = Text(item, "labelKind") ?? "tool_annotation";
                    var aliases = item.TryGetProperty("aliases", out var aliasesNode) ? aliasesNode.EnumerateArray().Where(a => a.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(a.GetString())).Select(a => a.GetString()!).ToImmutableArray() : [];
                    if (!string.IsNullOrWhiteSpace(chinese) && !aliases.Contains(chinese)) aliases = aliases.Add(chinese);
                    if (string.IsNullOrWhiteSpace(chinese) && string.IsNullOrWhiteSpace(english) && aliases.IsEmpty) continue;
                    var display = chinese ?? english ?? aliases[0];
                    if (string.IsNullOrWhiteSpace(display)) display = aliases.FirstOrDefault() ?? "未命名标签";
                    var verified = item.TryGetProperty("verifiedAliases", out var verifiedNode) ? verifiedNode.EnumerateArray().Select(a => a.GetString()!).ToImmutableArray()
                        : labelKind is "game_localization" or "native_localization" or "manual-confirmed" ? aliases : [];
                    entries.Add(new()
                    {
                        Id = item.GetProperty("id").ToString(), Name = display, Family = Text(item, "family"),
                        RawFamilyCode = item.TryGetProperty("familyCode", out var familyCode) ? familyCode.ToString() : null,
                        LabelKind = labelKind, Aliases = aliases, VerifiedAliases = verified,
                        Source = ParseSource(source, ""), FamilySourceId = Text(item, "familySourceId"), FamilyRaw = Text(item, "familyRaw"),
                        LocalizationSource = item.TryGetProperty("localizationSource", out var localization) ? ParseSource(localization, "native-localization") : null,
                        EnglishLocalizationSource = item.TryGetProperty("englishLocalizationSource", out var englishLocalization) ? ParseSource(englishLocalization, "native-localization") : null
                    });
                }
                return entries.ToImmutable();
            }
            return new(new(Text(root, "build"), root.GetProperty("sourceFingerprint").GetString() ?? "", ParseEntries("weapons"), ParseEntries("effects")), []);
        }
        catch (Exception exception) when (exception is JsonException or ArgumentException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
        { return new(null, [$"物品字典被拒绝：{exception.Message}"]); }
    }
}
