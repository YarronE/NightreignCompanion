using System.Collections.Immutable;
using System.IO;
using System.Security.Cryptography;
using NightreignCompanion.Core;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed record VesselChoice(string Name, ImmutableArray<RelicColor> Slots, bool Recorded = false, bool Simulation = false)
{
    internal string Display => Name + "   " + string.Join(" · ", Slots.Select(RelicVessels.Label)) + (Recorded ? "    已记录" : "");
    internal bool Fits(int index, RelicColor color) => Slots[index] == RelicColor.Universal || color == Slots[index];
}

internal static class RelicVessels
{
    private static readonly string[] Heroes = ["", "追踪者", "守护者", "铁眼", "女爵", "无赖", "复仇者", "隐士", "执行者", "学者", "送葬者"];
    internal static int Hero(string? name) => Array.IndexOf(Heroes, name == "铁之眼" ? "铁眼" : name);
    internal static string Label(RelicColor color) => color switch
    {
        RelicColor.Red => "红",
        RelicColor.Blue => "蓝",
        RelicColor.Yellow => "黄",
        RelicColor.Green => "绿",
        RelicColor.Universal => "通用",
        _ => "待确认"
    };
    internal static RelicColor Translate(ObservedRelicColor color) => color switch
    {
        ObservedRelicColor.Red => RelicColor.Red,
        ObservedRelicColor.Blue => RelicColor.Blue,
        ObservedRelicColor.Yellow => RelicColor.Yellow,
        ObservedRelicColor.Green => RelicColor.Green,
        ObservedRelicColor.Universal => RelicColor.Universal,
        _ => RelicColor.Unknown
    };

    internal static RelicCatalog Load(string? expectedBuild = null)
    {
        var folder = Path.Combine(RepositoryPaths.FindRoot(), "local", "knowledge", "relic-observation");
        var catalog = Path.Combine(folder, "catalog.json");
        var sources = Path.Combine(folder, "sources.json");
        if (!File.Exists(catalog) || !File.Exists(sources)) throw new ArgumentException("缺少本机遗物目录。");
        if (new FileInfo(catalog).Length > 2_000_000 || new FileInfo(sources).Length > 1_000_000)
            throw new ArgumentException("遗物目录过大。");
        var data = RelicCatalog.Load(File.ReadAllText(catalog));
        if (!Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(sources))).Equals(data.SourceFingerprint, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("遗物来源记录不匹配。");
        if (!string.IsNullOrWhiteSpace(expectedBuild) && expectedBuild != data.Build)
            throw new ArgumentException("供具与物品目录版本不一致。");
        return data;
    }

    internal static VesselChoice[] For(OpeningRelics collection, string role, RelicCatalog? catalog)
    {
        var options = new List<VesselChoice>();
        var hero = Hero(role);
        if (hero <= 0) return [];
        if (Hero(collection.Character) == hero && !collection.Slots.Contains(RelicColor.Unknown))
            options.Add(new(collection.VesselName.Length > 0 ? collection.VesselName : "手动记录的供具", collection.Slots, true));
        if (catalog != null)
        {
            foreach (var vessel in catalog.Vessels.Where(v => v.Hero == hero || v.Hero is 0 or 11))
            {
                var name = vessel.Aliases[0];
                var slots = vessel.Slots.Select(c => Translate((ObservedRelicColor)c)).ToImmutableArray();
                if (!options.Any(o => o.Name == name && o.Slots.SequenceEqual(slots))) options.Add(new(name, slots));
            }
        }
        if (options.Count == 0)
            options.Add(new("模拟试配", [RelicColor.Universal, RelicColor.Universal, RelicColor.Universal], Simulation: true));
        return [.. options];
    }
}
