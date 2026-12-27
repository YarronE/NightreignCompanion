using System.Collections.Immutable;
using NightreignCompanion.Core;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

// A planning score orders complementary uses. It is never a DPS, stack or activation estimate.
internal sealed record RelicBenefit(string Id, string Group, string Title, string Note, int Priority);
internal sealed record RelicAssessment(OwnedRelic Item, RelicBenefit[] Benefits, string Block)
{
    internal bool Eligible => Block.Length == 0 && Benefits.Length > 0;
}
internal sealed record RelicSet(VesselChoice Vessel, RelicAssessment?[] Slots, int Score)
{
    internal IEnumerable<RelicAssessment> Items => Slots.OfType<RelicAssessment>();
    internal ImmutableHashSet<string> Effects => Items.SelectMany(x => x.Benefits).Select(x => x.Id)
        .Where(CommunityLibrary.Traits.ContainsKey).ToImmutableHashSet();
    internal string Summary => string.Join(" / ", Slots.Select(r => r?.Benefits[0].Title ?? "空槽"));
}
internal sealed record RelicPlan(VesselChoice Vessel, RelicSet[] Sets, RelicAssessment[] Collection, Trait[] Goals)
{
    internal int BestScore => Sets.FirstOrDefault()?.Score ?? 0;
    internal int Blocked => Collection.Count(r => r.Block.Length > 0);
    internal IEnumerable<Trait> Missing(RelicSet? set) => Goals.Where(g => set?.Effects.Contains(g.Id) != true);
    internal RelicRecommendation Recommendation()
    {
        var first = Sets.FirstOrDefault();
        if (first == null) return new([null, null, null], ["暂缺合用的遗物，请核对收藏、槽色和词条条件。"], true);
        return new([.. first.Slots.Select(s => s?.Item)], [.. first.Items.Select(r => r.Benefits[0].Note)], true);
    }
}

internal sealed record RelicIntent(BuildSpec Build, string Nightlord, bool Team)
{
    internal string Counter => BuildGuide.Lords.GetValueOrDefault(Nightlord) ?? "";
    internal bool Casting => Build.Style == "施法" || Build.Family is "staff" or "seal";
    internal bool Guarding => Build.Family == "shield" || Build.Partner == "shield";
    internal Trait[] Priorities()
    {
        var ids = (Build.ForParty(Team).Goals ?? []).Where(id => Team || !CommunityLibrary.Traits[id].TeamOnly).ToList();
        var opening = Counter switch { "圣" => "startHoly", "雷" => "startLight", "火" => "startFire", "中毒" => "poison", _ => "" };
        // Do not displace the starting effect a player explicitly selected for a status build.
        if (opening.Length > 0 && BuildGuide.Starters.GetValueOrDefault(Build.Role).Family == Build.Family &&
            !Casting && !ids.Any(id => CommunityLibrary.Traits[id].StartingAffinity.Length > 0))
            ids.Insert(Math.Min(2, ids.Count), opening);
        foreach (var id in new[] { "hp", Casting ? "fp" : "regen", "ult" })
            if (ids.Count < 4 && !ids.Contains(id)) ids.Add(id);
        return [.. ids.Select(id => CommunityLibrary.Traits[id])];
    }
}

internal static class RelicFit
{
    private static int Weight(Trait t, RelicIntent intent, Trait[] priorities)
    {
        var spec = intent.Build;
        if (t.Role != null && t.Role != spec.Role || t.TeamOnly && !intent.Team) return 0;
        var order = Array.FindIndex(priorities, p => p.Id == t.Id);
        if (order >= 0) return 55 - 6 * order;
        if (t.Family != null) return spec.Family == t.Family ? 23 : spec.Partner == t.Family ? 13 : 0;
        if (t.Role != null) return t.Id switch
        {
            "spellBlade" => 0,
            "hookHit" when spec.Family != "greatsword" && spec.Partner != "greatsword" => 0,
            "gust" when spec.Family != "halberd" && spec.Partner != "halberd" => 0,
            "daggerLast" when spec.Family != "dagger" && spec.Partner != "dagger" => 0,
            "toxic" or "chargedPoison" when intent.Counter != "中毒" => 6,
            "mark" or "hook" or "replay" or "family" or "reset" => 26,
            _ => 13
        };
        return t.Id switch
        {
            "hp" or "heal" or "regen" => 18,
            "st" or "armor" or "hitSt" => 14,
            "cool" or "ult" => 13,
            "fp" => intent.Casting ? 16 : 3,
            "prayer" when spec.Family == "seal" || spec.Partner == "seal" => 18,
            "magic" when spec.Family == "staff" || spec.Partner == "staff" => 18,
            "fpSave" when intent.Casting => 14,
            "phys" when !intent.Casting => 11,
            "melee" when !intent.Casting && spec.Family is not ("bow" or "greatbow" or "shield") => 10,
            "rally" or "stability" when !intent.Casting => 6,
            "guardArt" or "block" or "guardHeal" or "shieldGrease" when intent.Guarding => 14,
            "bowFp" or "bowHp" when spec.Family == "bow" => 15,
            "halberdHp" when spec.Family == "halberd" || spec.Partner == "halberd" => 12,
            "heavyHp" when spec.Family == "heavy_thrusting_sword" => 12,
            "dual" when spec.Pair => 21,
            "jump" when spec.Style == "跳跃攻击" => 21,
            "roll" when spec.Style == "翻滚攻击" => 20,
            "guard" when spec.Style == "防御反击" => 20,
            "holy" when intent.Counter == "圣" || spec.Affinity == "圣" => 12,
            "fire" when intent.Counter == "火" || spec.Affinity == "火" => 12,
            "light" when intent.Counter == "雷" || spec.Affinity == "雷" => 12,
            "arcane" when spec.Affinity == "魔力" => 12,
            "element" when spec.Affinity is "圣" or "魔力" or "雷" or "火" => 8,
            "share" when intent.Team => spec.Role == "学者" ? 18 : 5,
            "knifeCrystal" when spec.Goals?.Contains("knife") == true => 18,
            "frenzyDef" when intent.Counter == "发狂" || spec.Affinity == "发狂" => 15,
            "pot" when spec.KeyItems?.Any(x => x.EndsWith('壶')) == true => 18,
            "bag" or "shop" when spec.KeyItems != null || spec.Role == "学者" => 14,
            "shop" or "killUlt" or "runes" or "fort" or "camp" or "church" => 7,
            "afterKill" or "elementDef" or "magicDef" or "holyDef" or "fireDef" or "lightDef" => 6,
            "critSt" when spec.Goals?.Contains("crit") == true => 11,
            "flaskTeam" when intent.Team => 11,
            "thrustHeal" when spec.Goals?.Contains("thrust") == true => 14,
            "guardPower" when spec.Style == "防御反击" => 15,
            "fpRegen" when intent.Casting || spec.Goals?.Contains("skillAtk") == true => 18,
            "comboFp" when spec.Goals?.Contains("combo") == true || intent.Casting => 12,
            "added" when spec.Affinity is "火" or "圣" or "雷" or "魔力" => 11,
            "toxinZone" when spec.Affinity == "中毒" => 16,
            "frostHide" when spec.Affinity == "冻伤" => 8,
            "tower" when intent.Casting => 10,
            "lowHp" => 5,
            _ => 0
        };
    }

    internal static RelicAssessment Assess(OwnedRelic relic, RelicIntent intent, Trait[]? goals = null)
    {
        goals ??= intent.Priorities();
        var benefits = new List<RelicBenefit>();
        var changes = 0;
        var replacements = 0;
        RelicAssessment Skip(string why) => new(relic, [], why);
        foreach (var caption in relic.Effects)
        {
            var traits = CommunityLibrary.Identify(caption).ToArray();
            if (traits.Length == 0)
            {
                var read = OpeningRelicAdvisor.Read(caption, intent.Build.Role, intent.Build.Style);
                if (read.Drawback || read.Category == "unknown" || caption.Contains("为代价"))
                    return Skip(read.Drawback ? "含代价，手动取舍" : "有待核对的词条");
                if (read.Priority > 0)
                    benefits.Add(new(read.Category, read.Category, caption, read.Advice, read.Priority * 100 + CommunityLibrary.Tier(caption)));
                continue;
            }
            var trait = traits.MaxBy(t => Weight(t, intent, goals))!;
            var priority = Weight(trait, intent, goals);
            if (trait.StartingAffinity.Length > 0)
            {
                if (priority == 0) return Skip("初始属性与当前计划不符");
                if (++changes > 1) return Skip("初始属性冲突");
            }
            if (trait.Id == "spellBlade" && priority == 0) return Skip("会替换开局魔法，需手动取舍");
            if (trait.ReplacesSkill)
            {
                if (priority == 0) return Skip("会替换初始战技，需手动取舍");
                if (++replacements > 1) return Skip("初始战技冲突");
            }
            // Up to nine observed tiers break ties without outweighing one point of strategy.
            int tier = CommunityLibrary.Tier(caption);
            // Attribute points and direct maximum-resource tiers are not the same unit.
            var label = OpeningRelicAdvisor.Normalize(caption);
            if (tier > 0) label = label[..^2];
            var title = label is "耐力" or "生命力" or "集中力" ? label : trait.Title;
            if (priority > 0) benefits.Add(new(trait.Id, trait.Group, title + (tier > 0 ? " +" + tier : ""),
                trait.Tip(intent.Team), priority * 100 + tier));
        }
        return new(relic, [.. benefits.OrderByDescending(b => b.Priority).DistinctBy(b => b.Group)], "");
    }

    internal static RelicAssessment[] Review(OpeningRelics collection, RelicIntent intent, RelicCatalog? catalog)
    {
        var goals = intent.Priorities();
        var names = catalog?.Relics.SelectMany(r => r.Aliases.Select(a => (Name: ItemCatalog.Normalize(a), Row: r)))
            .ToLookup(p => p.Name, p => p.Row);
        return collection.Owned.Select(relic =>
        {
            if (names != null)
            {
                var matching = names[ItemCatalog.Normalize(relic.Name)].ToArray();
                if (matching.Length > 0 && matching.All(r => r.Deep)) return new RelicAssessment(relic, [], "深层遗物不进普通槽");
                if (matching.Length > 0 && matching.All(r => r.Deep || RelicVessels.Translate((ObservedRelicColor)r.Color) != relic.Color ||
                    r.EffectCount > 0 && r.EffectCount != relic.Effects.Length))
                    return new RelicAssessment(relic, [], "核对遗物颜色或词条数量");
            }
            var fixedItem = CommunityLibrary.Fixed(relic.Name);
            if (fixedItem != null)
            {
                if (fixedItem.Caution != null)
                    return new RelicAssessment(relic, [], "手动取舍 · " + fixedItem.Caution);
                if (fixedItem.Color != RelicVessels.Label(relic.Color) || relic.Effects.Length < (fixedItem.Focus?.Length ?? 0))
                    return new RelicAssessment(relic, [], "核对固定遗物的颜色与完整词条");
            }
            return Assess(relic, intent, goals);
        }).ToArray();
    }

    internal static RelicPlan[] Compare(OpeningRelics collection, RelicIntent intent, VesselChoice[] vessels, RelicCatalog? catalog = null)
    {
        OpeningRelicAdvisor.Validate(collection);
        var goals = intent.Priorities();
        var readings = Review(collection, intent, catalog);
        var usable = readings.Where(r => r.Eligible).ToArray();
        return vessels.Where(v => v.Slots.Length == 3 && !v.Slots.Contains(RelicColor.Unknown))
            .Select(v => new RelicPlan(v, Solve(v, usable), readings, goals))
            .OrderByDescending(p => p.BestScore).ThenByDescending(p => p.Vessel.Recorded).ToArray();
    }

    // At most 60 candidates, 3 effects each. Bit masks identify physical instances, not names.
    // Keep only the best use per group. Test marginal utility to avoid filler and permuted copies.
    private readonly record struct Entry(int Index, int Conflicts, (int Key, int Weight)[] Values);
    private readonly record struct Pick(ulong Mask, int Score, int Count, int First, int Second, int Third);
    private static RelicSet[] Solve(VesselChoice vessel, RelicAssessment[] eligible)
    {
        if (eligible.Length == 0) return [];
        var groups = eligible.SelectMany(a => a.Benefits.Select(x => x.Group)).Distinct()
            .Select((g, i) => (g, i)).ToDictionary(p => p.g, p => p.i);
        var entries = eligible.Select((a, i) => new Entry(i,
            (a.Benefits.Any(x => CommunityLibrary.Traits.GetValueOrDefault(x.Id)?.StartingAffinity.Length > 0) ? 1 : 0) |
            (a.Benefits.Any(x => CommunityLibrary.Traits.GetValueOrDefault(x.Id)?.ReplacesSkill == true) ? 2 : 0),
            [.. a.Benefits.Select(x => (groups[x.Group], x.Priority))])).ToArray();
        var pool = Enumerable.Range(0, 3).Select(i => entries.Where(e => vessel.Fits(i, eligible[e.Index].Item.Color)).ToArray()).ToArray();
        var weights = new int[groups.Count];
        var selected = new int[3];
        var best = new Pick[3];
        void Save(ulong mask, int score, int count)
        {
            if (score == 0 || score < best[2].Score) return;
            int place = -1;
            for (int i = 0; i < best.Length; i++)
            {
                if (best[i].Mask == mask) return;
                if (place < 0 && (score > best[i].Score || score == best[i].Score && count < best[i].Count)) place = i;
            }
            if (place < 0) return;
            // A stone that adds no unique value must not consume a slot, even in alternatives.
            foreach (var index in selected)
            {
                if (index < 0) continue;
                bool useful = false;
                foreach (var (key, value) in entries[index].Values)
                {
                    if (weights[key] != value) continue;
                    bool tied = false;
                    foreach (var other in selected)
                    {
                        if (other < 0 || other == index) continue;
                        foreach (var extra in entries[other].Values)
                            if (extra.Key == key && extra.Weight >= value) tied = true;
                    }
                    if (!tied) { useful = true; break; }
                }
                if (!useful) return;
            }
            for (int i = best.Length - 1; i > place; i--) best[i] = best[i - 1];
            best[place] = new(mask, score, count, selected[0], selected[1], selected[2]);
        }
        void Visit(int slot, ulong mask, int conflicts, int score, int count)
        {
            if (slot == 3) { Save(mask, score, count); return; }
            Span<int> previous = stackalloc int[3];
            foreach (var entry in pool[slot])
            {
                var bit = 1UL << entry.Index;
                if ((mask & bit) != 0 || (conflicts & entry.Conflicts) != 0) continue;
                int gain = 0, n = 0;
                foreach (var (key, weight) in entry.Values)
                {
                    previous[n++] = weights[key];
                    if (weight <= weights[key]) continue;
                    gain += weight - weights[key];
                    weights[key] = weight;
                }
                if (gain > 0)
                {
                    selected[slot] = entry.Index;
                    Visit(slot + 1, mask | bit, conflicts | entry.Conflicts, score + gain, count + 1);
                }
                for (int i = n - 1; i >= 0; i--) weights[entry.Values[i].Key] = previous[i];
            }
            selected[slot] = -1;
            Visit(slot + 1, mask, conflicts, score, count);
        }
        Visit(0, 0, 0, 0, 0);
        RelicAssessment? At(int index) => index < 0 ? null : eligible[index];
        return best.Where(p => p.Score > 0).Select(p => new RelicSet(vessel, [At(p.First), At(p.Second), At(p.Third)], p.Score)).ToArray();
    }
}
