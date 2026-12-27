using System.Collections.Immutable;
using NightreignCompanion.Core;

namespace NightreignCompanion.App;

internal sealed record ConfirmedOpening(string Role, string Vessel, ImmutableArray<OwnedRelic> Items, ImmutableHashSet<string> Traits)
{
    internal static ConfirmedOpening From(string role, RelicSet set) =>
        From(role, set.Vessel.Name, [.. set.Items.Select(i => i.Item)]);

    internal static ConfirmedOpening From(string role, string vessel, ImmutableArray<OwnedRelic> items) =>
        new(role, vessel, items,
            items.SelectMany(i => i.Effects).SelectMany(CommunityLibrary.Identify)
                .Where(t => t.Role == null || t.Role == role).Select(t => t.Id).ToImmutableHashSet());
    internal bool StillPresent(OpeningRelics collection) => Items.All(item => collection.Owned.Any(other =>
        other.Id == item.Id && other.Name == item.Name && other.Color == item.Color && other.Effects.SequenceEqual(item.Effects)));
}

internal sealed record OpeningSelection(string Role, string Nightlord, string Preference, bool Team, ConfirmedOpening? Confirmed, bool PartyChosen = true, bool Locked = false,
    OpeningChecklist? Checklist = null);
