using NightreignCompanion.Core;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed record GearChoice(string Action, string Reason, string DeferredWeapon = "");

internal static class ExpeditionBuild
{
    internal static string Family(string? value) => value switch
    {
        "light_bow" => "bow",
        "glintstone_staff" => "staff",
        "sacred_seal" => "seal",
        _ => value ?? ""
    };

    internal static bool AttackFamily(string? family) =>
        Family(family) is not ("" or "unknown" or "shield" or "small_shield" or "greatshield" or "medium_shield");

    // Ownership alone says nothing about the active hand. A conservative
    // equipment reference can delay a suggestion, never establish ownership.
    internal static bool HasAttack(IEnumerable<LiveOwned> items, int? level) =>
        items.Any(o => o.Position == "主手" && o.Weapon.IsResolved && !InventoryCursor.Empty(o.Weapon) &&
            AttackFamily(o.Weapon.WeaponFamily) && MeetsLevel(level, StaticArmory.Find(o.Weapon)?.SuggestedLevel));

    internal static bool MeetsLevel(int? level, int? minimum) =>
        minimum is null or <= 1 || level >= minimum;

    // A novice preference, never a restriction on what a character can equip.
    internal static string Goal(string role, string preferred) => preferred.Length > 0 ? Family(preferred) : role switch
    {
        "追踪者" => "greatsword",
        "铁眼" or "铁之眼" => "bow",
        "隐士" => "staff",
        "守护者" => "shield",
        "执行者" => "katana",
        "复仇者" => "seal",
        "女爵" => "dagger",
        "无赖" => "colossal_weapon",
        "学者" => "thrusting_sword",
        "送葬者" => "hammer",
        _ => ""
    };

    private static IEnumerable<EffectReading> Effects(ObservedWeapon weapon, string role, string style)
    {
        foreach (var source in weapon.VisibleAffixes.Select(a => a.Name).Concat(weapon.UnknownAffixText.Select(a => a.Text)))
        {
            var reading = OpeningRelicAdvisor.Read(source, role, style);
            // "Reduce the target's attack" and "reduce FP consumption" are not player penalties.
            if (reading.Drawback && source.Contains("降低") &&
                (source.Contains("降低对方") || source.Contains("降低敌人") || source.Contains("降低攻击对象") ||
                 source.Contains("降低消耗") || source.Contains("消耗降低")) &&
                !source.Contains("为代价") && !source.Contains("血量") && !source.Contains("受到的伤害增加")) continue;
            if (source.Contains("以自己的血量为代价") || source.Contains("受到损伤时，会累积"))
                yield return new("drawback", 0, "有生命或异常累积代价，核对效果后再决定是否使用。", true);
            else yield return reading;
        }
    }

    internal static bool NeedsReview(ObservedWeapon weapon, string role) =>
        (weapon.VisibleAffixes.Length > 0 || weapon.UnknownAffixText.Length > 0) &&
        Effects(weapon, role, "").Any(e => e.Drawback);

    // Suggest a use for each known piece without claiming hands or hidden rolls.
    internal static string Loadout(BuildAdvice advice, IEnumerable<LiveOwned> owned, int? level, string deferredWeapon = "")
    {
        var spec = advice.Active.Spec;
        var here = owned.Where(o => o.Weapon.IsResolved && !InventoryCursor.Empty(o.Weapon) &&
            !advice.HeldForReview.Contains(o.Weapon)).ToArray();
        string Name(LiveOwned o) => BuildGuide.Label(o.Weapon);
        int Tier(LiveOwned o) => StaticArmory.Find(o.Weapon)?.SuggestedLevel ?? 1;
        bool Later(LiveOwned o) => !MeetsLevel(level, Tier(o)) && o.Position is not ("主手" or "副手");
        bool Counter(LiveOwned o) => advice.Counter.Length > 0 && Name(o) == advice.CounterWeapon;
        int Fit(LiveOwned o) => (spec.IsKey(o) ? 40 : 0) + (o.Position == "主手" ? 12 : 0) +
            (Counter(o) ? 8 : 0) + (o.Weapon.VisibleUpgradeSuffix?.Length > 0 ? 4 : 0) +
            (o.Weapon.VisibleAffixes.Any(a => spec.Support.Contains(ItemCatalog.Normalize(a.Name))) ? 7 : 0);
        var matching = here.Where(o => spec.Fits(o.Weapon)).OrderByDescending(Fit).ToArray();
        var usable = matching.Where(o => !Later(o)).ToArray();
        var first = usable.FirstOrDefault();
        var future = here.Where(o => Later(o) && Name(o) != deferredWeapon && (spec.IsKey(o) || Counter(o)))
            .OrderBy(Tier).FirstOrDefault();
        var result = new List<string>();
        if (first is not null)
        {
            var other = here.FirstOrDefault(o => !Later(o) && spec.Complements(o.Weapon));
            if (other is not null)
            {
                var reverse = spec.Family is "shield" or "seal" or "staff";
                result.Add("主手建议" + Name(reverse ? other : first) + "，副手" + Name(reverse ? first : other));
            }
            else if (spec.Pair && (level != null || advice.Active.PairLevel == 1) &&
                BuildGuide.PhysicalPieces(usable).Take(2).ToArray() is [var x, var y])
                result.Add("可双持" + Name(x) + (Name(x) == Name(y) ? " × 2" : "和" + Name(y)));
            else result.Add((spec.Family == "shield" ? "副手建议" : "先用") + Name(first));
        }
        else if (here.FirstOrDefault(o => o.Position == "主手") is { } current) result.Add("先留主手" + Name(current));
        if (spec.Pair && advice.Active is { HasKey: true, PairLevel: > 1 } && (level is null || level < advice.Active.PairLevel) &&
            !here.Any(o => Name(o) == deferredWeapon && spec.Fits(o.Weapon) && Tier(o) == advice.Active.PairLevel))
            result.Add("留好两把" + spec.FamilyName + (level == null ? "，核对等级后再双持" : $"，{advice.Active.PairLevel}级再核对双持要求"));
        else if (future is not null) result.Add("留好" + Name(future) + "，" + Tier(future) + "级再核对要求");
        var reserve = here.FirstOrDefault(o => !Later(o) && Counter(o) && o != first);
        if (reserve is not null) result.Add("对王备选" + Name(reserve));
        else if (advice.Temporary) result.Add(advice.CounterItem + "临时备用");
        if (advice.Active.HeldItem.Length > 0 && (!advice.Temporary || advice.Active.HeldItem != advice.CounterItem))
            result.Add((advice.Active.HeldItem.EndsWith('壶') ? "投掷留" : "道具留") + advice.Active.HeldItem);
        if (level == null && first is not null && Tier(first) > 1 && !spec.Pair) result.Add("先核对等级要求");
        return string.Join("。", result) + (result.Count > 0 ? "。" : "");
    }

    internal static GearChoice Decide(ObservedWeapon item, LiveSettings settings, IReadOnlyList<LiveOwned> owned,
        bool inventory, IReadOnlyList<ObservedWeapon>? alternatives = null)
    {
        if (!item.IsResolved) return new("名称待确认，先保留现装", "展开武器详情，停留到名称稳定。");
        var role = settings.Character;
        var here = owned.Where(i => i.Weapon.Target == item.Target && i.Weapon.IsResolved && !InventoryCursor.Empty(i.Weapon)).ToArray();
        var recommendation = BuildGuide.Rank(settings, here);
        var branch = recommendation.Active;
        var spec = branch.Spec;
        var desired = spec.Family;
        var family = Family(item.WeaponFamily);
        var fit = desired.Length > 0 && family == desired;
        var main = here.FirstOrDefault(i => i.Position == "主手");
        var off = here.FirstOrDefault(i => i.Position == "副手");
        var mainFits = main != null && Family(main.Weapon.WeaponFamily) == desired;
        var goalName = LiveAdviceComposer.FamilyName(desired);
        var name = ItemCatalog.Normalize(item.DisplayName);
        var style = spec.Style.Length > 0 && settings.CombatStyle == "稳健" ? spec.Style : settings.CombatStyle;
        EffectReading? BestEffect(ObservedWeapon weapon) => Effects(weapon, role, style)
            .Where(e => e.Drawback || e.Priority >= 5 || e.Category == "action")
            .OrderByDescending(e => e.Drawback).ThenByDescending(e => e.Priority).FirstOrDefault();
        var effect = BestEffect(item);
        if (effect?.Drawback == true && !IroneyeAdvice.Applies(recommendation)) return new("先保留现装，核对代价", effect.Advice);
        // Evaluate a hypothetical *new* cell in a private copy. In a full bag the new
        // piece must replace something without losing the hand, pair or only counter.
        BuildOption? AfterTaking(ObservedWeapon w)
        {
            if (inventory || recommendation.Pinned || !w.IsResolved || w.Target != item.Target ||
                !recommendation.Ranked.Any(o => o.Spec != spec && !o.HasKey &&
                    (o.Spec.IsKey(w) || o.Spec.Pair && o.HasFamily && o.Spec.Fits(w)))) return null;
            var candidate = new LiveOwned(w, "候选", "list-preview");
            BuildOption? TryBag(IEnumerable<LiveOwned> remaining)
            {
                var after = BuildGuide.Rank(settings, remaining.Append(candidate));
                var next = after.Active;
                if (next.Spec == spec || recommendation.CounterReady && !after.CounterReady) return null;
                if (next.Spec.Pair && next.HasKey && next.Spec.Fits(w) &&
                    recommendation.Ranked.Any(o => o.Spec == next.Spec && !o.HasKey)) return next;
                return next.Enabler == BuildGuide.Label(w) ? next : null;
            }
            if (here.Length < 6) return TryBag(here);
            if (here.Length > 6) return null;
            foreach (var spare in here.Where(o => o.Position is not ("主手" or "副手") && !spec.IsKey(o)
                && !(spec.Pair && spec.Fits(o.Weapon))))
                if (TryBag(here.Where(o => !ReferenceEquals(o, spare))) is { } viable) return viable;
            return null;
        }
        var pivot = AfterTaking(item);
        var target = recommendation.Counter;
        var counters = BuildGuide.Matches(item, target);
        var inspected = inventory ? here.FirstOrDefault(o => o.Weapon == item ||
            o.Weapon.CatalogId == item.CatalogId && o.Weapon.Fingerprint == item.Fingerprint) : null;
        var key = inspected != null ? spec.IsKey(inspected) : spec.IsKey(item);
        var verify = recommendation.Ranked.Where(o => o.Spec.Technique.Length > 0 && !o.HasKey &&
            o.Spec.Candidate(item) && (!recommendation.Pinned || o.Spec == spec))
            .OrderByDescending(o => o.Spec == spec).FirstOrDefault();
        var partner = spec.Complements(item) && !branch.HasPartner;
        var pairPiece = spec.Pair && fit && !branch.HasKey && branch.HasFamily;
        var supports = spec.Support.FirstOrDefault(s => item.VisibleAffixes.Any(a => ItemCatalog.Normalize(a.Name) == s));
        var savedMain = mainFits && main is not null ? ItemCatalog.Normalize(main.Weapon.DisplayName) : goalName;
        var boss = recommendation.Nightlord.Length > 0 ? recommendation.Nightlord : "目标";
        if (IroneyeAdvice.Applies(recommendation))
            return IroneyeAdvice.Choose(item, inventory, here, recommendation, alternatives, AfterTaking,
                pivot, verify, key, supports, effect?.Drawback == true ? effect.Advice : null);
        if (!inventory && here.Length >= 6)
        {
            var priority = key || partner || pairPiece || pivot != null || counters && !recommendation.CounterReady;
            return new(priority ? "值得留，先腾出一个武器格" : "背包已满，先保留现装",
                (pivot != null ? $"拿到后可转{pivot.Spec.Name}。" : key ? spec.Name + "的关键武器。" : counters ? $"可以补{target}对策。" : "") + "别丢主手和唯一的对策武器。");
        }
        if (alternatives is not null)
        {
            int Priority(ObservedWeapon w)
            {
                var useful = BestEffect(w);
                if (useful?.Drawback == true) return -1;
                return (spec.Fits(w) ? 15 : 0) + (spec.IsKey(w) && !branch.HasKey ? 35 : 0)
                    + (spec.Complements(w) && !branch.HasPartner ? 26 : 0)
                    + (!recommendation.CounterReady && BuildGuide.Matches(w, target) ? 32 : 0)
                    + (AfterTaking(w) != null ? 28 : 0)
                    + (useful?.Category == "action" ? 8 : 0);
            }
            var better = alternatives.Where(w => w.Target == item.Target && w.IsResolved && (w.CatalogId != item.CatalogId || w.VisibleUpgradeSuffix != item.VisibleUpgradeSuffix || w.Fingerprint != item.Fingerprint))
                .OrderByDescending(Priority).FirstOrDefault();
            if (better is not null && Priority(better) > Priority(item))
                return new("优先看" + BuildGuide.Label(better), !recommendation.CounterReady && BuildGuide.Matches(better, target)
                    ? $"{boss}需要{target}对策。核对可用等级和实际效果再选。"
                    : AfterTaking(better) is { } next ? $"拿到后可转{next.Spec.Name}，先核对等级和词条。"
                    : BestEffect(better)?.Advice ?? $"更适合{spec.Name}。核对可用等级和词条再选。");
        }
        var baseline = StaticArmory.Find(item);
        if (pivot != null)
        {
            var tier = Math.Max(pivot.PairLevel, baseline?.SuggestedLevel ?? 1);
            var level = tier > 1 && settings.CurrentLevel < tier ? $"先用现装，约{tier}级再核对要求。" : "";
            var gap = !counters && recommendation.MissingCounter.Length > 0 ? $"打{boss}仍要补{target}对策。" : "";
            var reason = pivot.Spec.Pair ? "确认两把武器分占两个不同的武器格，再考虑双持。" :
                counters && !recommendation.CounterReady ? $"打{boss}正好缺{target}{(target is "圣" or "火" or "雷" or "魔力" ? "伤" : "手段")}。" : "在背包里确认后再改路线。";
            return new($"拿到后可转{pivot.Spec.Name}", $"先留{BuildGuide.Label(item)}，" + reason + level + gap);
        }
        if (verify != null && !key && !partner)
        {
            var candidate = verify.Spec;
            var keep = counters ? $"这件武器可补{target}对策。" : "";
            var when = inventory ? "在本局装备里核对后再调整路线。" : "拿到后在本局装备里核对。";
            return new($"先看{BuildGuide.Label(item)}有没有{candidate.Technique}",
                $"{candidate.Name}需要{candidate.Technique}，只看武器名还不能确定。" + keep + when);
        }
        if ((key || counters || fit || partner) && baseline is { SuggestedLevel: > 1 } && settings.CurrentLevel < baseline.SuggestedLevel)
            return new($"留好{BuildGuide.Label(item)}，先别换",
                $"按基础品质，{baseline.SuggestedLevel}级再核对装备要求。" +
                (counters && !(inventory && recommendation.Switched && branch.Enabler == BuildGuide.Label(item)) ? $"可留给{boss}。" : ""),
                BuildGuide.Label(item));
        if (key && counters)
            return new(inventory ? $"保留{BuildGuide.Label(item)}，补足{target}对策" : $"优先留，适合{spec.Name}",
                $"可应对{boss}。先看可用等级、强化和战技，再决定手位。");
        if (counters && (!recommendation.CounterReady || inventory))
            return new($"留作{target}对策，先别丢主手", $"对付{boss}时考虑切换。平时继续用{savedMain}。");
        if (partner)
            return new("留作" + spec.Name + "的搭配", "和" + spec.FamilyName + "配合使用。" + spec.Tactic);
        if (!inventory && pairPiece)
            return new("可留作第二把" + spec.FamilyName, "核对两格确实是不同武器，再考虑双持。" + spec.Tactic);
        if (key && !spec.Pair)
            return new(inventory ? $"保留，适合{spec.Name}" : $"{spec.Name}关键武器，值得留",
                recommendation.MissingCounter.Length > 0 ? $"仍需{recommendation.MissingCounter}对策，留一个备用武器格。" : spec.Tactic);
        if (supports is not null) return new($"留作{spec.Name}的备选", supports + "。先核对生效手位和代价。");
        if (fit && branch.HasKey && !key && !spec.Pair)
            return new("先留" + branch.Key + "，比较强化和词条", effect?.Advice ?? spec.Tactic);
        if (fit && !key && spec.Keys.Length > 0 && family == "bow" && branch.HasFamily)
            return new(inventory ? "先用这把弓过渡" : "先比较现有弓的强化和词条",
                (recommendation.Temporary ? recommendation.CounterItem + "可临时应对，先核对使用条件。" : "")
                + (recommendation.BaseGap.Length > 0 && recommendation.BaseGap.StartsWith(BuildGuide.Label(item), StringComparison.Ordinal)
                    ? recommendation.BaseGap + "，附加效果另看面板。" : "")
                + $"留意{spec.Search}。" + (target.Length > 0 && !recommendation.CounterReady && !recommendation.Temporary ?
                    $"打{boss}还缺{target}对策。" : ""));
        var tactic = effect?.Advice ?? OrbReview.Tactic(item, role, desired, here);
        bool rolling = item.VisibleAffixes.Any(a => ItemCatalog.Normalize(a.Name) == "强化翻滚攻击")
            || item.UnknownAffixText.Any(a => ItemCatalog.Normalize(a.Text) == "强化翻滚攻击");
        GearChoice choice;
        if (fit && family == "shield")
            choice = new("留作副手，搭配单手武器", effect?.Advice ?? "先确认防御时的精力消耗，挡住最后一下再反击。");
        else if (fit && family is "staff" or "seal")
            choice = new("先看法术，再选触媒", "保留能稳定命中的低消耗法术，再比较属性和专注值消耗。");
        else if (fit && family == "greatsword" && mainFits && off?.Weapon.WeaponFamily != "greatsword" && !inventory)
            choice = new("留作第二把大剑，先别换主手", effect?.Advice ?? "装备到副手后再试双剑跳劈，留精力翻滚。");
        else if (fit && family == "greatsword" && here.Any(w => w.Weapon.WeaponFamily == family && w.Weapon.CatalogId != item.CatalogId))
            choice = new("可搭双大剑，核对两个手位", tactic);
        else if (fit && mainFits && main!.Weapon.CatalogId != item.CatalogId)
            choice = new("保留主手，比较这件的强化和词条", tactic);
        else if (fit)
            choice = new(inventory ? $"保留{goalName}，优先作主手" : $"值得留，{goalName}可作主手", effect?.Advice ?? (family switch
            {
                "dagger" => "敌人收招时贴近打短连击，别耗尽精力。",
                "great_hammer" => "留给长空档打重击，出手后预留翻滚精力。",
                "katana" => "先用短连击试探，敌人转身就停手。",
                _ => tactic
            }));
        else if (family == "shield" && off is null)
            choice = new("可留作副手，主手先不换", effect?.Advice ?? "需要防御时再切盾，先核对精力消耗。");
        else if (effect is { Category: "action" })
            choice = new($"符合{style}，先作备选", effect.Advice + "核对生效手位。");
        else
            choice = new(mainFits ? "保留主手" + ItemCatalog.Normalize(main!.Weapon.DisplayName) : "先不换主手",
                rolling ? "强化翻滚攻击只适合翻滚后接招，先别为这条换掉主武器。" : effect?.Advice ?? (goalName.Length > 0 ? $"优先找{goalName}。再看「{name}」的战技和词条。" : tactic));
        return choice;
    }
}
