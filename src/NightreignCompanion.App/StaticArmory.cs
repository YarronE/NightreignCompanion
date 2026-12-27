using System.IO;
using System.Text.Json;
using NightreignCompanion.Data;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

// Private compact projection of the existing verified offline bundle. Building it
// is an offline operation so play mode does not load all tables while capturing.
internal static class StaticArmory
{
    internal sealed record Reference(int Row, int Rarity, bool Holy, bool Fire, bool Lightning, bool Magic)
    {
        // Community progression references, distinct from a visible level gate.
        internal int SuggestedLevel => Rarity switch { 1 => 3, 2 => 7, 3 => 10, _ => 1 };
        internal bool Supports(string tag) => tag switch
        {
            "圣" => Holy,
            "火" => Fire,
            "雷" => Lightning,
            "魔力" => Magic,
            _ => false
        };
    }
    internal sealed record Expedition(int Row, int Id, int NameId, int Affinity, int Other);
    private sealed record Index(int Version, BundleBuild Client, string Build, string Catalog, string Bundle,
        Dictionary<string, Reference> Weapons, Expedition[] Expeditions);

    // Name keys and elemental meanings are companion annotations. Matching
    // records of the same named expedition must agree, including variants.
    private static readonly Dictionary<string, int> MenuLabels = new()
    {
        ["三头野兽"] = 131050, ["碎身巨颚"] = 131051, ["慧心虫"] = 131052, ["征兆"] = 131053,
        ["平衡律法的魔物"] = 131054, ["暗中飞驰的猎人"] = 131055, ["雾中裂缝"] = 131056,
        ["黑夜化形者"] = 131057, ["安定者们"] = 131058, ["废弃物之王"] = 131059
    };
    internal static string? SharedAffinity(string lord, IEnumerable<Expedition> rows, string? guide)
    {
        if (!MenuLabels.TryGetValue(lord, out var id)) return null;
        var candidates = rows.Where(r => r.NameId == id).ToArray();
        if (candidates.Length == 0 || candidates.Any(r => r.Affinity != candidates[0].Affinity || r.Other != 0)) return null;
        var tag = candidates[0].Affinity switch
        {
            2 => "火", 3 => "雷", 4 => "圣", 5 => "中毒", 10 => "催眠", 11 => "发狂", _ => null
        };
        return tag == guide ? tag : null;
    }

    private static Expedition[] ReadExpeditions(OfflineBundle bundle)
    {
        var source = bundle.Sources.Single(s => s.Id == "expedition" && s.Path == "sources/expedition.json");
        var table = source.Tables.Single(t => t.Table == "NightBossMenuParam" && t.JsonPointer == "/tables/NightBossMenuParam/rows");
        var file = Path.Combine(Root, "offline-bundle", "sources", "expedition.json");
        if (source.Length != new FileInfo(file).Length || source.Length > 48_000_000) throw new InvalidDataException("Expedition source size changed.");
        var bytes = File.ReadAllBytes(file);
        if (!Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes)).Equals(source.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Expedition source checksum changed.");
        using var json = JsonDocument.Parse(bytes);
        var rows = json.RootElement.GetProperty("tables").GetProperty(table.Table).GetProperty("rows");
        if (rows.GetArrayLength() != table.PhysicalRows || table.PhysicalRows is < 1 or > 128)
            throw new InvalidDataException("Unexpected expedition rows.");
        return rows.EnumerateArray().Select((row, ordinal) =>
        {
            if (row.GetProperty("ordinal").GetInt32() != ordinal) throw new InvalidDataException("Menu physical row changed.");
            var f = row.GetProperty("fields");
            return new Expedition(ordinal, row.GetProperty("id").GetInt32(), f.GetProperty("expeditionNameId").GetInt32(),
                f.GetProperty("effectiveAffinity1").GetInt32(), f.GetProperty("effectiveAffinity2").GetInt32());
        }).ToArray();
    }

    internal static BundleBuild? ExpectedBuild => Local.Value?.Client;
    internal static string? VerifiedAffinity(string lord) =>
        InstalledClient.Current.Verified && Local.Value is { } index ?
            SharedAffinity(lord, index.Expeditions, BuildGuide.Lords.GetValueOrDefault(lord)) : null;

    internal static int ClientReport()
    {
        var check = InstalledClient.Begin().GetAwaiter().GetResult();
        var report = Path.Combine(RepositoryPaths.FindRoot(), "local", "validation", "client-status.json");
        Directory.CreateDirectory(Path.GetDirectoryName(report)!);
        var matched = MenuLabels.Keys.Where(name => VerifiedAffinity(name) is not null).ToArray();
        File.WriteAllText(report, JsonSerializer.Serialize(new
        {
            status = check.Status.ToString(), check.Build, check.CheckedAt,
            weapons = check.Verified ? Local.Value!.Weapons.Count : 0,
            expeditionRows = check.Verified ? Local.Value!.Expeditions.Length : 0, confirmed = matched,
            evidence = "Static installation and curated menu mapping. No current loadout or live coordinates."
        }, new JsonSerializerOptions { WriteIndented = true }));
        return check.Verified ? 0 : 2;
    }
    private static readonly Lazy<Index?> Local = new(Read);
    private static string Root => Path.Combine(RepositoryPaths.FindRoot(), "local", "knowledge");
    private static string Filename => Path.Combine(Root, "route-armory.json");

    internal static int Prepare()
    {
        var report = Path.Combine(RepositoryPaths.FindRoot(), "local", "validation", "armory.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(report)!);
        try
        {
            var catalogPath = Path.Combine(Root, "live-item-catalog.json");
            if (new FileInfo(catalogPath).Length > 32_000_000) throw new InvalidDataException("Catalog too large.");
            var catalog = ItemCatalog.Load(File.ReadAllText(catalogPath)).Catalog ?? throw new InvalidDataException("Label catalog invalid.");
            var imported = BundleImporter.Load(Path.Combine(Root, "offline-bundle", "manifest.json"));
            var bundle = imported.Bundle ?? throw new InvalidDataException(string.Join(" ", imported.Errors));
            var build = bundle.Build;
            var expected = $"steam{build.SteamBuild}-exe{build.ExecutableVersion}-reg{build.RegulationVersion}";
            if (expected != catalog.Build) throw new InvalidDataException("Catalog and source builds differ.");
            var facts = bundle.Facts.Where(f => f.Kind == StaticFactKind.Weapon && f.Source.Table == "EquipParamWeapon")
                .ToDictionary(f => (f.NativeId, f.Source.PhysicalRow));
            var rows = new Dictionary<string, Reference>();
            foreach (var entry in catalog.Weapons)
            {
                if (entry.Source.Table != "EquipParamWeapon" || !facts.TryGetValue((entry.Id, entry.Source.PhysicalRow), out var fact))
                    throw new InvalidDataException("Name and row identity differ.");
                int Value(string key) => fact.Fields[key].GetInt32();
                var tier = Value("rarity");
                if (tier is < 0 or > 3) throw new InvalidDataException("Unknown baseline rarity.");
                rows.Add(entry.Id, new(entry.Source.PhysicalRow, tier, Value("attackBaseDark") > 0, Value("attackBaseFire") > 0,
                    Value("attackBaseThunder") > 0, Value("attackBaseMagic") > 0));
            }
            if (rows.Count == 0) throw new InvalidDataException("No matched weapon rows.");
            var index = new Index(2, build, expected, catalog.SourceFingerprint, bundle.Fingerprint, rows, ReadExpeditions(bundle));
            File.WriteAllText(Filename + ".tmp", JsonSerializer.Serialize(index));
            File.Move(Filename + ".tmp", Filename, true);
            var names = catalog.Weapons.Select(e => e.Name).ToHashSet();
            var unverified = BuildGuide.Starters.Keys.SelectMany(r => BuildGuide.AvailableWeapons(r).Keys).Distinct().Where(n => !names.Contains(n));
            File.WriteAllText(report, $"Validated {rows.Count} catalog labels against physical weapon records and {index.Expeditions.Length} menu rows. Build {expected}. Static configuration only.\nUnmatched build keys: " + string.Join(", ", unverified));
            return 0;
        }
        catch (Exception e) { File.WriteAllText(report, e.ToString()); return 1; }
    }

    private static Index? Read()
    {
        try
        {
            if (!File.Exists(Filename) || new FileInfo(Filename).Length > 2_000_000) return null;
            var data = JsonSerializer.Deserialize<Index>(File.ReadAllText(Filename));
            if (data is not { Version: 2, Client: not null, Build.Length: > 0, Catalog.Length: 64, Bundle.Length: 64,
                    Expeditions.Length: > 0 and <= 128, Weapons.Count: > 0 and < 10000 } ||
                data.Expeditions.Where((r, n) => r is null || r.Row != n).Any() ||
                data.Build != $"steam{data.Client.SteamBuild}-exe{data.Client.ExecutableVersion}-reg{data.Client.RegulationVersion}"
                || data.Weapons.Any(p => p.Value is not { Row: >= 0, Rarity: >= 0 and <= 3 })) return null;
            var manifest = Path.Combine(Root, "offline-bundle", "manifest.json");
            if (new FileInfo(manifest).Length > BundleImporter.MaximumManifestBytes) return null;
            using var doc = JsonDocument.Parse(File.ReadAllBytes(manifest));
            if (!doc.RootElement.TryGetProperty("fingerprint", out var hash) || hash.GetString() != data.Bundle ||
                !doc.RootElement.TryGetProperty("build", out var build)) return null;
            var source = build.Deserialize<BundleBuild>(new JsonSerializerOptions(JsonSerializerDefaults.Web));
            return source != null && InstalledClient.Matches(data.Client, source) ? data : null;
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException or UnauthorizedAccessException) { return null; }
    }

    internal static Reference? Find(ObservedWeapon weapon)
    {
        if (!InstalledClient.Current.Verified || !weapon.IsResolved || weapon.CatalogBuild is null || weapon.CatalogFingerprint.Length != 64) return null;
        var data = Local.Value;
        return data != null && data.Build == weapon.CatalogBuild && data.Catalog == weapon.CatalogFingerprint
            ? data.Weapons.GetValueOrDefault(weapon.CatalogId!) : null;
    }
}
