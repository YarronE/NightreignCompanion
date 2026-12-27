using NightreignCompanion.Core;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

// Compare one feasible set per branch. The comparison deliberately carries no
// equipped effects, claimed vessel unlock, weapon, or ability to change a save.
internal sealed record OpeningFit(BuildSpec Build, RelicPlan Plan, Trait[] Present, Trait[] Focus,
    int Merit, bool TeamOnly)
{
    internal bool Supported => Focus.Length > 0 && !TeamOnly;
    internal bool ConditionalOnly => Supported && Focus.All(t => t.Id is "holy" or "fire" or "light" or "arcane" or "element" or "added");
    internal string Highlights => string.Join("、", (Focus.Length > 0 ? Focus : Present).Select(t => t.Title).Take(3));
    internal string Coverage => $"{Present.Length} / {Plan.Goals.Length}";
    internal string Detail => Plan.Vessel.Display + " · 首选组合\n" +
        (Present.Length == 0 ? "未覆盖优先项" : "可配 " + string.Join("、", Present.Select(t => t.Title))) +
        (Present.Length == Plan.Goals.Length ? "" : "\n缺少 " + string.Join("、", Plan.Goals.Except(Present).Select(t => t.Title)));
    internal string Why => TeamOnly ? "这套更适合组队。" : ConditionalOnly ? "只有属性增伤，还要有对应伤害来源。" :
        Supported ? "可配" + Highlights + "。" :
        Present.Length > 0 ? "只匹配通用词条，先按武器和夜王选。" : "当前供具下，没有合用的优先词条。";

    internal string CompareWith(OpeningFit? other, string lord)
    {
        if (!Supported || ConditionalOnly || other is not { Supported: true }) return "";
        var extra = Focus.Except(other.Focus).FirstOrDefault();
        var advantage = extra != null ? $"相比{other.Build.Name}，这套还能用上{extra.Title}。" :
            Focus.Length > 0 && Build.Goals?.FirstOrDefault() == Focus[0].Id ? $"首要词条「{Focus[0].Title}」已经能配到。" : "";
        var counter = BuildGuide.Lords.GetValueOrDefault(lord);
        if (!string.IsNullOrEmpty(counter) && counter == Build.Affinity && counter != other.Build.Affinity)
            advantage += counter is "圣" or "雷" or "火" or "魔力"
                ? $"{lord}弱{counter}，先核对武器有没有{counter}伤。"
                : $"打{lord}时先找能造成{counter}的装备。";
        return advantage;
    }

    private static bool General(string id) => id is "hp" or "fp" or "st" or "regen" or "heal" or "armor" or "ult"
        or "runes" or "shop" or "cool" or "phys" or "hitSt" or "killUlt" or "bag";

    internal static OpeningFit[] Compare(string role, string boss, bool team, Func<BuildSpec, RelicPlan> choose)
    {
        var builds = BuildGuide.Builds.Where(b => b.Role == role).Select(b => b.ForParty(team)).ToArray();
        var counter = BuildGuide.Lords.GetValueOrDefault(boss);
        OpeningFit Rate(BuildSpec spec, int order)
        {
            var plan = choose(spec);
            var effects = plan.Sets.FirstOrDefault()?.Effects;
            var present = plan.Goals.Where(t => effects?.Contains(t.Id) == true).ToArray();
            var authored = spec.Goals ?? [];
            // Avoid recommending eight equally "supported" builds on universal healing,
            // a boss-specific extra priority, or the same generic stat on several stones.
            var focus = present.Where(t => authored.Contains(t.Id) && !General(t.Id)).ToArray();
            var support = !team && BuildGuide.TeamSpecialist(spec);
            int merit = (order == 0 ? 10 : 0) + (counter?.Length > 0 && spec.Affinity == counter ? 25 : 0);
            foreach (var trait in focus)
            {
                var useCount = builds.Count(s => s.Goals?.Contains(trait.Id) == true);
                merit += 30 - 3 * Array.IndexOf(authored, trait.Id) + (useCount <= 2 ? 10 : 0);
            }
            merit += Math.Min(3, present.Length - focus.Length) * 3;
            return new(spec, plan, present, focus, merit, support);
        }
        return [.. builds.Select(Rate).OrderByDescending(x => x.Supported).ThenBy(x => x.ConditionalOnly).ThenBy(x => x.TeamOnly)
            .ThenByDescending(x => x.Merit).ThenByDescending(x => x.Plan.BestScore)];
    }

    internal static OpeningFit[] ForRole(OpeningRelics state, string role, string boss, bool team, RelicCatalog? catalog)
    {
        if (state.Owned.IsEmpty || RelicVessels.Hero(role) <= 0) return [];
        var vessels = RelicVessels.For(state, role, catalog);
        if (vessels.FirstOrDefault(v => v.Recorded) is { } known) vessels = [known];
        // Compensate for alias vessels with exactly the same color layout.
        vessels = vessels.DistinctBy(v => (v.Slots[0], v.Slots[1], v.Slots[2])).ToArray();
        return Compare(role, boss, team, spec => RelicFit.Compare(state, new(spec, boss, team), vessels, catalog)[0]);
    }
}
