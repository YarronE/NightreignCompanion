using NightreignCompanion.Core;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal enum RiteTone { Inspect, Keep, Change, Caution }
internal enum RiteArea { Inline, Slots, Vessel }
internal sealed record RiteCell(int Number, string Color, string Label, bool Focus, bool Inspected);
internal sealed record RiteHint(string Action, string Reason, string Next, RiteTone Tone, RiteCell[] Cells,
    RiteArea Area = RiteArea.Inline);

// These are observations within one visit, not a claim about equipped bonuses.
// Only the freshly verified left side of a comparison can be used as its baseline.
internal sealed class RiteVisit
{
    internal OwnedRelic?[] Slots { get; } = new OwnedRelic?[3];
    internal void Reset() => Array.Clear(Slots);
    internal void Inspect(int slot, OwnedRelic item)
    {
        if (slot is >= 1 and <= 3) Slots[slot - 1] = item;
    }
    internal int Unseen => Array.FindIndex(Slots, r => r == null) + 1;
}

internal static class RitualCoach
{
    internal static OwnedRelic? Stone(RelicScreenObservation? observed) => observed is { Complete: true, IsDepthSlot: false }
        ? new("screen:" + observed.ItemKey, observed.Name, RelicVessels.Translate(observed.Color), observed.Effects) : null;

    private static string Benefit(RelicAssessment? fit) => fit?.Benefits.FirstOrDefault()?.Title ?? "";
    private static bool IsBonus(RelicBenefit? b) => b?.Id is "holy" or "fire" or "light" or "arcane" or "element" or "added";
    private static string Limitation(RelicAssessment fit, RelicIntent intent)
    {
        // The native role prefix scopes one line only. Other benefits on the same roll still count.
        foreach (var raw in fit.Item.Effects)
        {
            string line = OpeningRelicAdvisor.Normalize(raw);
            if (line.StartsWith('【') && line.IndexOf('】') is > 1 and < 7)
            {
                var role = line[1..line.IndexOf('】')];
                if (role == "铁之眼") role = "铁眼";
                if (RelicVessels.Hero(role) > 0 && role != intent.Build.Role)
                    return $"{role}专属词条对{intent.Build.Role}无效。";
            }
        }
        if (!intent.Team && fit.Item.Effects.SelectMany(CommunityLibrary.Identify).Any(t => t.TeamOnly))
            return "单人用不上队友增益。";
        foreach (var raw in fit.Item.Effects)
        {
            var line = OpeningRelicAdvisor.Normalize(raw);
            if (line == "强化调香术") return "右边要用调香术才有加成。";
            if (line.StartsWith('以') && line.IndexOf("攻击时，恢复", StringComparison.Ordinal) is > 1 and <= 12)
            {
                var weapon = line[1..line.IndexOf("攻击时，", StringComparison.Ordinal)];
                var effect = line[(line.IndexOf('，') + 1)..];
                if (effect is "恢复专注值" or "恢复血量" or "恢复精力")
                    return $"右边要用{weapon}攻击才能{effect}。";
            }
            if (line.StartsWith("强化", StringComparison.Ordinal) && line.Length <= 16 &&
                (line.EndsWith("的魔法", StringComparison.Ordinal) || line.EndsWith("的祷告", StringComparison.Ordinal)))
                return $"右边加成只适用于{line[2..]}。";
            if (line == "装备三把以上类别为槌的武器，能提升攻击力") return "增伤要同时带三把槌。";
            if (line == "食用苔药等等道具时，能恢复血量") return "吃苔药等道具时才能触发这条回血。";
        }
        return "";
    }

    private static string Retained(RelicAssessment prior, OwnedRelic right)
    {
        var known = right.Effects.SelectMany(CommunityLibrary.Identify).Select(t => t.Id).ToHashSet();
        var gain = prior.Benefits.FirstOrDefault(b => !known.Contains(b.Id)
            && !right.Effects.Any(r => OpeningRelicAdvisor.Normalize(r) == OpeningRelicAdvisor.Normalize(b.Title)));
        return gain?.Id switch
        {
            "duration" => "左边能延长弱点，标记后可以多射几箭。",
            "mark" => "左边多一次标记，能留一次脱身。",
            "startHoly" => "左边让开局武器带圣伤。",
            "ult" => "左边赶路时也能攒绝招。",
            null => "",
            _ => $"左边能保留「{gain.Title}」。"
        };
    }

    private static string Explain(RelicAssessment fit, RelicIntent intent)
    {
        if (fit.Block.Length > 0) return fit.Block == "有待核对的词条" && Limitation(fit, intent) is { Length: > 0 } why
            ? why + "其他词条还需核对。" : fit.Block + "。";
        if (!fit.Eligible)
        {
            var traits = fit.Item.Effects.SelectMany(CommunityLibrary.Identify).ToArray();
            if (!intent.Team && traits.Any(t => t.TeamOnly)) return "单人用不上这项队友增益。";
            if (traits.FirstOrDefault(t => t.Role != null && t.Role != intent.Build.Role)?.Role is { } other)
                return $"这是{other}的专用效果，{intent.Build.Role}用不上。";
            return $"这件没补到{intent.Build.Name}的主要需求。";
        }
        var best = fit.Benefits[0];
        return best.Id switch
        {
            "mark" => "标记多一次，被追时可以留一次脱身。",
            "duration" => "弱点会多留一会儿，标记后有时间连续射击。",
            "holy" => "能加强圣伤，不能让普通武器附圣。",
            "ult" => "赶路时也能攒绝招，开局就用得上。",
            _ => best.Note.Split('。', '；', '\n')[0].TrimEnd('。') + "。"
        };
    }

    // Compare only benefits that this stone adds over the other inspected slots.
    // Duplicate utility groups and mutually exclusive starting effects follow RelicFit.
    private static int Marginal(RelicAssessment item, RelicAssessment[] others)
    {
        var gains = others.Where(x => x.Eligible).SelectMany(x => x.Benefits).ToArray();
        static bool Affinity(RelicBenefit b) => CommunityLibrary.Traits.GetValueOrDefault(b.Id)?.StartingAffinity.Length > 0;
        static bool Replaces(RelicBenefit b) => CommunityLibrary.Traits.GetValueOrDefault(b.Id)?.ReplacesSkill == true;
        if (item.Benefits.Any(Affinity) && gains.Any(Affinity) || item.Benefits.Any(Replaces) && gains.Any(Replaces)) return -1;
        return item.Benefits.Sum(b => Math.Max(0, b.Priority -
            gains.Where(t => t.Group == b.Group).Select(t => t.Priority).DefaultIfEmpty().Max()));
    }

    internal static RiteHint Focus(RelicScreenObservation? observed, string edit)
    {
        var slot = observed?.Slot is >= 1 and <= 3 ? $"第 {observed.Slot} 槽" : "这件";
        var manual = edit + "  手动核对";
        return observed?.Problem switch
        {
            RelicReadProblem.Layout or RelicReadProblem.Catalog =>
                new("暂时无法识别", observed.Gap, manual, RiteTone.Caution, []),
            RelicReadProblem.Role => new("先看角色", "停在能看到角色名和遗物的页面。", "", RiteTone.Inspect, []),
            RelicReadProblem.Effects => new(observed.IsComparisonCandidate ? "先别换" : slot + "还没读全",
                "切换显示，展开完整词条。", manual, RiteTone.Inspect, []),
            RelicReadProblem.Color => new("再看一次" + slot, "名称和图标颜色还没对上。", manual, RiteTone.Caution, []),
            RelicReadProblem.Detail => new("查看单件详情", "遇到空槽，可以从右边选一件。", "切换显示，展开词条", RiteTone.Inspect, []),
            RelicReadProblem.Ambiguous => new("这件先手动核对", "深层或同名遗物还不能自动试配。", manual, RiteTone.Inspect, []),
            _ => new(observed?.IsComparisonCandidate == true ? "正在核对左右两件" :
                observed?.Slot > 0 ? "正在核对" + slot : "查看遗物详情", "", "", RiteTone.Inspect, [])
        };
    }

    internal static RiteHint Depth(int slot, RiteVisit visit) => new(
        $"第 {slot} 槽是深层槽", "只在深夜模式生效，普通征战用前 3 槽。",
        visit.Unseen > 0 ? $"接着看第 {visit.Unseen} 槽" : "回到普通槽核对配装", RiteTone.Inspect, []);

    internal static RiteHint Decide(RelicIntent intent, RelicScreenObservation observed, bool stable,
        OwnedRelic? current, RiteVisit visit, RelicPlan? plan, OpeningChecklist? checklist,
        ConfirmedOpening? confirmed, RelicCatalog? catalog, string edit, string issue = "")
    {
        var slot = observed.Slot;
        var vessel = plan?.Vessel.Recorded == true ? plan.Vessel : null;
        var suggested = plan?.Sets.FirstOrDefault();
        var hero = intent.Build.Role;
        var item = stable ? Stone(observed) : null;
        var pick = observed.IsComparisonCandidate;
        var old = pick ? current : item;
        // Only the player's actual selection can override a new automatic suggestion.
        var list = checklist?.Role == hero ? checklist : null;
        var equipped = confirmed?.Role == hero ? confirmed : null;
        bool pinned = list != null;
        bool sameLayout = !pinned || vessel == null ||
            list!.Vessel.Slots.SequenceEqual(vessel.Slots) && (list.Vessel.Name == vessel.Name ||
                vessel.Name == "手动记录的供具" || list.Vessel.Name == "手动记录的供具");
        OwnedRelic? Target(int index) => pinned ? list!.Slots[index] :
            vessel != null ? suggested?.Slots[index]?.Item : null;
        var slotKnown = slot is >= 1 and <= 3;
        var target = slotKnown ? Target(slot - 1) : null;
        bool Same(OwnedRelic? a, OwnedRelic? b) => a != null && b != null && OpeningChecklist.SameRoll(a,b);
        var checkedItems = new List<RelicAssessment>(plan?.Collection ?? []);
        RelicAssessment Assess(OwnedRelic stone)
        {
            if (checkedItems.FirstOrDefault(e => Same(e.Item, stone)) is { } known) return known;
            var fit = RelicFit.Review(new OpeningRelics { Character = hero, Owned = [stone] }, intent, catalog)[0];
            checkedItems.Add(fit);
            return fit;
        }
        var cells = Enumerable.Range(0, 3).Select(i =>
        {
            var seen = visit.Slots[i];
            var wanted = Target(i);
            var actual = wanted ?? seen;
            var color = actual != null ? RelicVessels.Label(actual.Color) :
                vessel != null ? RelicVessels.Label(vessel.Slots[i]) : "";
            var label = actual != null ? Benefit(Assess(actual)) :
                color switch { "" => "待查看", "通用" => "通用槽", _ => color + "色槽" };
            if (label.Length == 0) label = actual!.Name;
            return new RiteCell(i+1, color, label, i+1 == slot, seen != null && (wanted == null || Same(seen, wanted)));
        }).ToArray();
        RiteHint Show(string action, string reason, string next, RiteTone tone = RiteTone.Inspect) =>
            new(action, reason, next, tone, cells);
        string Panel() => edit + "  查看配装";
        string Next()
        {
            if (equipped != null)
            {
                if (vessel != null && vessel.Name != equipped.Vessel || old != null && !equipped.Items.Any(r => Same(r, old)))
                    return "换过遗物就重新确认  ·  " + edit;
                return "可以出击了  ·  落地后打开地图";
            }
            if (!sameLayout) return "核对供具  ·  " + list!.Vessel.Name;
            if (visit.Unseen > 0)
            {
                var move = $"接着看第 {visit.Unseen} 槽";
                if (Target(visit.Unseen - 1) is { } wanted)
                    return move + "  ·  核对" + Benefit(Assess(wanted));
                var goals = (plan?.Goals ?? intent.Priorities()).Where(t => !visit.Slots.OfType<OwnedRelic>()
                    .Any(r => Assess(r).Benefits.Any(b => b.Id == t.Id)));
                return goals.FirstOrDefault() is { } goal ? move + "  ·  留意" + goal.Title : move;
            }
            if (vessel == null) return "打开「变更供具」核对槽色";
            if (suggested == null && list == null) return Panel();
            var missing = cells.FirstOrDefault(c => !c.Inspected && Target(c.Number - 1) != null);
            if (missing != null) return $"再看第 {missing.Number} 槽  ·  {missing.Label}";
            return edit + "  装好后确认";
        }
        if (issue.Length > 0) return Show("先核对收藏", issue, Panel(), RiteTone.Caution);
        if (observed.IsDepthSlot)
            return Depth(slot, visit);
        if (observed.IsVesselMenu)
        {
            if (!stable || vessel == null) return Show("停在想用的供具上", "等选中框稳定。", "");
            if (!sameLayout) return Show("先找" + list!.Vessel.Name, "当前供具和刚才的配装不同。", Panel());
            if (suggested == null)
                return Show("先看第 1 槽", plan?.Collection.Length > 0 ? "还没找到颜色和效果都合适的组合。" : "依次查看前三件遗物，就能开始试配。",
                    "选好供具，回到遗物详情");
            var covered = plan!.Goals.Where(g => suggested.Effects.Contains(g.Id)).Select(g => g.Title).Take(2);
            var why = string.Join("、", covered);
            return Show("可配" + intent.Build.Name, why.Length > 0 ? "这组能配出「" + why + "」。" : "先用已有的通用加成过渡。", Next(), RiteTone.Keep);
        }
        if (!stable || item == null)
            return observed.Problem == RelicReadProblem.None ? Focus(observed, edit) with { Cells = cells } : Focus(observed, edit);
        var fit = Assess(item);
        var slotLabel = slotKnown ? $"第 {slot} 槽" : "这件";
        if (vessel != null && slotKnown && old != null && !vessel.Fits(slot - 1, old.Color))
            return Show("先核对供具", $"左边的{RelicVessels.Label(old.Color)}色遗物和上次记录的槽色不同。", "打开「变更供具」", RiteTone.Caution);
        if (pick && vessel != null && slotKnown && !vessel.Fits(slot - 1, item.Color))
            return Show("这件放不进" + slotLabel, $"这里要用{RelicVessels.Label(vessel.Slots[slot-1])}色遗物。", "继续看下一件", RiteTone.Caution);
        if (pick && (old == null || !slotKnown))
            return Show("先别换", "左侧原件或槽位还没读清。", "回到左边查看当前遗物");
        if (pick && (fit.Block.Length > 0 || !fit.Eligible) && old!.Color == item.Color &&
            !Same(old, item) && sameLayout && (!pinned || Same(old, target)) && Assess(old) is { Eligible: true } baseline &&
            Retained(baseline, item) is { Length: > 0 } kept)
        {
            var uncertain = fit.Block == "有待核对的词条";
            var limit = fit.Block.Length == 0 || uncertain ? Limitation(fit, intent) : "";
            var why = kept + (limit.Length > 0 ? limit :
                uncertain ? $"右边的词条还需核对，先按{intent.Build.Name}来配。" : Explain(fit, intent));
            var warn = fit.Block.Length > 0 && (!uncertain || limit.Length == 0);
            return Show(warn ? "先别换" : "保留左边", why, warn ? "再看下一件" : Next(),
                warn ? RiteTone.Caution : RiteTone.Keep);
        }
        if (fit.Block.Length > 0)
            return Show(pick ? "先别换" : "这件先手动核对", Explain(fit, intent), pick ? "再看下一件" : Next(), RiteTone.Caution);
        if (!sameLayout) return Show("先核对供具", "这组槽色和你的计划不同。", "计划用 " + list!.Vessel.Name);
        if (pinned && vessel == null && target != null && !list!.Vessel.Fits(slot - 1, item.Color))
            return Show("先核对供具", "这件的颜色与计划槽位不同。", "计划用 " + list.Vessel.Name);
        var others = visit.Slots.Where((r,i) => i+1 != slot && r != null).Select(r => Assess(r!)).ToArray();
        if (!pick)
        {
            if (pinned && target != null && !Same(item,target))
                return Show(item.Name == target.Name ? "同名，词条不同" : "再找" + target.Name,
                    "计划里要用" + Benefit(Assess(target)) + "。", Panel(), RiteTone.Inspect);
            if (target != null && !Same(item, target) && equipped == null && Assess(target) is { Eligible: true } alternative &&
                fit.Benefits.FirstOrDefault()?.Id != "mark" && !IsBonus(alternative.Benefits[0]) &&
                Marginal(alternative, others) > Math.Max(0, Marginal(fit, others)))
                return Show(slotLabel + "可换一件", "看看" + target.Name + "的" + Benefit(alternative) + "。", Panel(), RiteTone.Change);
            var strong = fit.Eligible && intent.Priorities().Any(g => fit.Benefits.Any(b => b.Id == g.Id));
            return Show(!fit.Eligible ? "这件可以再找" : IsBonus(fit.Benefits.FirstOrDefault()) ? "先看武器属性" :
                strong ? "保留" + slotLabel : "这件先过渡", Explain(fit,intent), Next(), fit.Eligible ? RiteTone.Keep : RiteTone.Inspect);
        }
        if (Same(item,old))
            return Show("不用换", "两件的颜色和可见效果相同。", Next(), RiteTone.Keep);
        var prior = Assess(old!);
        if (prior.Block.Length > 0)
            return Show("先别换", "左侧原件还需核对。" + prior.Block, Panel(), RiteTone.Caution);
        if (vessel == null && old!.Color != item.Color)
            return Show("先核对槽色", "两件颜色不同，先确认能否放进同一槽。", "打开「变更供具」");
        if (pinned && Same(old,target))
            return Show("保留左边", "这件符合你的计划，换掉会失去" + Benefit(prior) + "。", Next(), RiteTone.Keep);
        if (pinned && target != null && !Same(item,target))
            return Show("先别换", item.Name == target.Name ? "同名遗物的词条和计划不同。" :
                "这槽计划用" + target.Name + "。", Panel());
        if (!fit.Eligible) return Show("先别换", Explain(fit,intent), "继续看下一件", RiteTone.Keep);
        var before = Marginal(prior, others);
        var after = Marginal(fit, others);
        if (after < 0) return Show("先别换", "会和其他槽的初始属性或战技冲突。", Panel(), RiteTone.Caution);
        if (after == 0 || visit.Slots.Where((_,i) => i+1 != slot).Any(r => Same(item,r)))
            return Show("先别换", "其他槽已有相同效果，先找缺的词条。", Panel(), RiteTone.Inspect);
        if (IsBonus(fit.Benefits[0]) && !prior.Benefits.Any(b => b.Id == fit.Benefits[0].Id))
            return Show("先看武器属性", Explain(fit,intent), "确认伤害来源后再换");
        if (after > before || pinned && Same(item,target))
        {
            var reason = !prior.Eligible ? Explain(fit,intent) :
                $"用{Benefit(prior)}换{Benefit(fit)}，更适合{intent.Build.Name}。";
            return Show("可换右边这件", reason, equipped != null ? edit + "  换后重新确认" : "换好再看左侧词条", RiteTone.Change);
        }
        var reasonToKeep = prior.Benefits.FirstOrDefault()?.Id == "mark" && !fit.Benefits.Any(b => b.Id == "mark")
            ? $"右边有{Benefit(fit)}，但会少一次标记。" :
            before == after ? "两件对当前打法的帮助接近。" :
            $"比起{Benefit(fit)}，优先保留{Benefit(prior)}。";
        return Show("保留左边", reasonToKeep, Next(), RiteTone.Keep);
    }
}
