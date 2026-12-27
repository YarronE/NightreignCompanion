using System.Collections.Immutable;
using NightreignCompanion.Core;

namespace NightreignCompanion.App;

// Read-only reference to the specific set the player chose. Never a source of
// equipped effects. A new scan can give an item another id or expire the old one.
internal sealed record OpeningChecklist(string Role, VesselChoice Vessel, ImmutableArray<OwnedRelic?> Slots)
{
    internal static OpeningChecklist? For(string role, RelicSet? set) =>
        set == null || set.Vessel.Simulation || !set.Items.Any() ? null :
            new(role, set.Vessel, [.. set.Slots.Select(s => s?.Item)]);

    internal static bool SameRoll(OwnedRelic a, OwnedRelic b)
    {
        static string Key(string label) => OpeningRelicAdvisor.Normalize(label);
        return a.Color == b.Color && Key(a.Name) == Key(b.Name) &&
            a.Effects.Select(Key).Order().SequenceEqual(b.Effects.Select(Key).Order());
    }

    internal string Identify(OwnedRelic observed)
    {
        for (int i = 0; i < Slots.Length; i++)
            if (Slots[i] is { } planned && SameRoll(planned, observed)) return $"计划第 {i + 1} 槽";
        return Slots.Any(s => s?.Name == observed.Name) ? "同名，颜色或词条不符" : "";
    }

    internal int Count => Slots.Count(s => s != null);

    internal Review Check(OpeningRelics? collection)
    {
        var matches = ImmutableArray.CreateBuilder<OwnedRelic>();
        var lines = new List<string>();
        for (int i = 0; i < Slots.Length; i++)
        {
            if (Slots[i] is not { } item) continue;
            var match = collection?.Owned.FirstOrDefault(r => !matches.Any(m => m.Id == r.Id) && SameRoll(item, r));
            if (match != null) matches.Add(match);
            var color = RelicVessels.Label(item.Color);
            var effects = string.Join("、", item.Effects);
            lines.Add($"{i + 1}  {color}   {item.Name}    {effects}" + (match == null ? "   ·   待核对" : ""));
        }
        var vesselMatches = collection != null && !Vessel.Simulation &&
            RelicVessels.Hero(collection.Character) == RelicVessels.Hero(Role) &&
            collection.Slots.SequenceEqual(Vessel.Slots) &&
            (collection.VesselName.Length == 0 || Vessel.Name == "手动记录的供具" || Vessel.Name == collection.VesselName);
        var reason = matches.Count != Count ? "逐件查看待核对的遗物详情" :
            !vesselMatches ? "在遗物仪式选中供具，核对槽色" : "装好后再确认";
        return new(matches.ToImmutable(), string.Join("\n", lines), reason,
            Count > 0 && matches.Count == Count && vesselMatches);
    }

    internal sealed record Review(ImmutableArray<OwnedRelic> Matched, string Lines, string Hint, bool Ready);
}
