using NightreignCompanion.Core;

namespace NightreignCompanion.App;

// A target has no physical identity. It cannot enter the inventory or the confirmed-opening path.
internal sealed record TargetSlot(RelicColor Slot, GuideReference? Source, Trait[] Uses)
{
    internal string Name => Source?.Title ?? "找「" + Uses[0].Title + "」词条";
    internal string Color => Source?.Color ?? (Slot == RelicColor.Universal ? "任选" : RelicVessels.Label(Slot));
}

internal sealed record TargetLoadout(VesselChoice Vessel, TargetSlot[] Slots, int Merit)
{
    internal IEnumerable<string> Covered => Slots.SelectMany(x => x.Uses.Select(t => t.Id)).Distinct();

    internal static TargetLoadout Find(RelicIntent intent, IEnumerable<VesselChoice> choices)
    {
        var priorities = intent.Priorities();
        var named = CommunityLibrary.Reading.Values
            .Where(r => r.Color != null && r.Caution == null && r.Focus != null && (r.Role == "" || r.Role == intent.Build.Role))
            .Select(r => (Source: r, Uses: priorities.Where(p => r.Focus!.Contains(p.Id)).ToArray()))
            .Where(x => x.Uses.Length > 0 && x.Source.Focus!.All(id =>
                CommunityLibrary.Traits[id].StartingAffinity.Length == 0 || priorities.Any(t => t.Id == id)))
            .ToArray();
        TargetLoadout? best = null;
        foreach (var vessel in choices)
        {
            var candidates = vessel.Slots.Select(color =>
                named.Where(n => color == RelicColor.Universal || n.Source.Color == RelicVessels.Label(color))
                    .Select(n => new TargetSlot(color, n.Source, n.Uses))
                    .Concat(priorities.Select(p => new TargetSlot(color, null, [p]))).ToArray()).ToArray();
            var slots = new TargetSlot[3];
            void Choose(int index, int covered, int merit)
            {
                if (index == slots.Length)
                {
                    if (best == null || merit > best.Merit)
                        best = new(vessel, [.. slots], merit);
                    return;
                }
                foreach (var slot in candidates[index])
                {
                    int mask = 0;
                    int gain = 0;
                    foreach (var effect in slot.Uses)
                    {
                        var rank = Array.IndexOf(priorities, effect);
                        int bit = 1 << rank;
                        if ((covered & bit) == 0) gain += 110 - rank * 16;
                        mask |= bit;
                    }
                    if (gain == 0) continue;
                    // Only recommend each capability once. Do not waste a slot on an overlapping copy.
                    if ((covered & mask) != 0) continue;
                    slots[index] = slot;
                    int bonus = slot.Source == null ? 0 : 9 + (slot.Source.Role.Length > 0 ? 4 : 0);
                    Choose(index + 1, covered | mask, merit + gain + bonus);
                }
            }
            Choose(0, 0, vessel.Recorded ? 2 : 0);
        }
        return best ?? throw new InvalidOperationException("At least three priority groups and a planning vessel are required.");
    }
}
