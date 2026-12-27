using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

// The same tactical gap appears on the map, in the weapon detail and after a
// confirmed pickup. Inspecting an offer never supplies a slot or a stat.
internal static class IroneyeAdvice
{
    internal static bool Applies(BuildAdvice build) =>
        build.Active.Spec is { Role: "铁眼", Family: "bow" or "greatbow" };

    private static bool Element(string tag) => tag is "圣" or "火" or "雷" or "魔力";
    internal static string Benefit(string tag) => Element(tag) ? tag + "伤" : tag;
    private static string Match(string boss, string tag) =>
        boss.Length == 0 ? "这局想补" + Benefit(tag) :
        Element(tag) ? boss + "弱" + tag : "打" + boss + "可用" + tag;

    // Names are examples from the active guide. A site label cannot identify loot.
    internal static string LookFor(BuildAdvice build)
    {
        if (!Applies(build)) return "";
        var active = build.Active;
        var spec = active.Spec;
        var tag = build.MissingCounter;
        if (tag.Length > 0)
        {
            var example = tag switch
            {
                "圣" => "黄金树弓", "中毒" => "蛇弓", "雷" or "火" or "魔力" => "带" + tag + "伤的武器",
                _ => "能打出" + tag + "的装备"
            };
            var wanted = build.Pinned && spec.Affinity != tag ? "沿途可另留" : "沿途留意";
            var reserve = build.Temporary ? build.CounterItem + "只能临时用。" : "";
            return reserve + Match(build.Nightlord, tag) + "，" + wanted + example + "。";
        }
        if (build.CounterReady)
        {
            var use = build.CurrentLevel < build.CounterLevel ? $"约{build.CounterLevel}级再核对能否用" :
                build.CurrentLevel == null && build.CounterLevel > 1 ? "先核对装备等级" : "不用再绕路找同类武器";
            return "已有" + build.CounterWeapon + "补" + Benefit(build.Counter) + "，" + use + "。";
        }
        if (active.HasKey) return "已有" + active.Key + "，先留意药瓶和强化材料。";
        if (spec.Technique.Length > 0) return "看弓的战技栏，确认有没有" + spec.Technique + "。";
        if (spec.Family == "greatbow") return "留意大弓，短空档还用普通弓。";
        if (spec.Affinity.Length > 0)
            return spec.Keys.Length > 0 ? "留意" + spec.Search + "，用来补" + Benefit(spec.Affinity) + "。" :
                "看弓上能否打出" + Benefit(spec.Affinity) + "，只加伤害的词条不提供属性。";
        if (spec.Name == "持续射击") return "留意黑弓或滑轮弓，拉开距离持续射击。";
        return "先用普通弓，留出闪避的精力。";
    }

    internal static string MapGoal(BuildAdvice build)
    {
        var goal = LookFor(build);
        if (goal.Length == 0 || !build.Switched) return goal;
        if (build.CounterReady && build.CounterWeapon == build.Active.Enabler)
            return build.PivotNote + (ExpeditionBuild.MeetsLevel(build.CurrentLevel, build.CounterLevel)
                ? "" : $"先用现装，约{build.CounterLevel}级再核对要求。");
        return build.PivotNote + (build.MissingCounter.Length > 0 ? goal : "");
    }

    internal static string Opening(BuildAdvice build)
    {
        if (!Applies(build)) return "";
        if (build.Active is { HasFamily: false, HasKey: false } && !build.CounterReady)
            return "初始弓能隔开距离打小怪。" + LookFor(build);
        return LookFor(build);
    }

    // Evaluate only the items in the current group. A pivot is the existing
    // planner's hypothetical result and never becomes the current build here.
    internal static GearChoice Choose(ObservedWeapon item, bool inventory, LiveOwned[] held, BuildAdvice build,
        IReadOnlyList<ObservedWeapon>? group, Func<ObservedWeapon, BuildOption?> afterTaking,
        BuildOption? pivot, BuildOption? verify, bool key, string? support, string? cost)
    {
        var spec = build.Active.Spec;
        var tag = build.Counter;
        var boss = build.Nightlord;
        var family = ExpeditionBuild.Family(item.WeaponFamily);
        var name = BuildGuide.Label(item);
        var bow = family == "bow";
        var great = family == "greatbow";
        var match = BuildGuide.Matches(item, tag);
        var newCounter = match && !build.CounterReady;
        var level = StaticArmory.Find(item)?.SuggestedLevel;
        var later = level is > 1 && (build.CurrentLevel is null || build.CurrentLevel < level);
        var current = held.FirstOrDefault(h => h.Position == "主手" && !build.HeldForReview.Contains(h.Weapon));
        bool Usable(LiveOwned h) => !build.HeldForReview.Contains(h.Weapon) &&
            ExpeditionBuild.MeetsLevel(build.CurrentLevel, StaticArmory.Find(h.Weapon)?.SuggestedLevel);
        var interim = held.FirstOrDefault(h => h == current && Usable(h)) ??
            held.FirstOrDefault(h => ExpeditionBuild.Family(h.Weapon.WeaponFamily) == "bow" &&
                h.Weapon.CatalogId != item.CatalogId && Usable(h));
        var keep = interim == null ? "现装" : BuildGuide.Label(interim.Weapon);
        var primary = current == null || !Usable(current) ? keep : BuildGuide.Label(current.Weapon);
        var warning = later ? $"先用{keep}，约{level}级再核对要求。" : "换上前看装备要求。";
        var equippedMatch = inventory && build.CounterReady && build.CounterWeapon == name;
        var full = !inventory && held.Length >= 6;
        var retain = "先留" + primary;
        var advantage = match || equippedMatch ? Match(boss, tag) + "，这把能补" + Benefit(tag) + "。" : "";
        if (inventory && build.Switched && build.Active.Enabler == name && build.Active.EnablerAffinity == tag)
            advantage = boss.Length > 0 ? Match(boss, tag) + "。" : "";

        int Value(ObservedWeapon w)
        {
            if (ExpeditionBuild.NeedsReview(w, "铁眼")) return -1;
            var fit = spec.Fits(w);
            var different = !held.Any(h => h.Weapon.CatalogId == w.CatalogId);
            var counter = !build.CounterReady && BuildGuide.Matches(w, tag);
            return (counter ? 80 : 0) + (fit ? 14 : 0) + (spec.IsKey(w) && !build.Active.HasKey ? 36 : 0) +
                (afterTaking(w) != null ? 24 : 0) + (different && fit ? 2 : 0) +
                (fit && w.VisibleAffixes.Any(a => spec.Support.Contains(ItemCatalog.Normalize(a.Name))) ? 6 : 0);
        }
        if (!inventory && group is { Count: > 1 })
        {
            var best = group.Where(w => w.Target == item.Target && w.IsResolved && !InventoryCursor.Empty(w) &&
                    (w.Fingerprint != item.Fingerprint || w.CatalogId != item.CatalogId || w.VisibleUpgradeSuffix != item.VisibleUpgradeSuffix))
                .Select(w => (Weapon: w, Score: Value(w))).OrderByDescending(x => x.Score).FirstOrDefault();
            if (best.Weapon is { } other && best.Score > 0 && best.Score > Value(item))
            {
                var label = BuildGuide.Label(other);
                var otherLevel = StaticArmory.Find(other)?.SuggestedLevel;
                var limit = otherLevel is > 1 && (build.CurrentLevel is null || build.CurrentLevel < otherLevel)
                    ? $"约{otherLevel}级再核对要求。" : "先核对装备要求。";
                var why = !build.CounterReady && BuildGuide.Matches(other, tag) ?
                    Match(boss, tag) + "，" + label + "能补" + Benefit(tag) + "。" :
                    spec.Fits(other) && !spec.Fits(item) ? "用弓能拉开距离连续射击，保留闪避余地。" :
                    Use(other, afterTaking(other)?.Spec ?? spec);
                var which = label == name ? "另一把" + label + other.VisibleUpgradeSuffix : label;
                return new("优先看" + which, why + limit + (full ? "背包已满，别丢主手和唯一能打夜王弱点的武器。" : ""));
            }
        }
        if (cost != null) return new("先保留现装，核对代价", cost);
        if (!inventory && current != null && current.Weapon.CatalogId == item.CatalogId && !newCounter)
        {
            var suffix = (current.Weapon.VisibleUpgradeSuffix, item.VisibleUpgradeSuffix) switch
            {
                ({ Length: > 0 } a, { Length: > 0 } b) when a != b => $"主手{a}，眼前这把{b}。",
                _ => ""
            };
            return new((full ? "背包已满，" : "同名武器，") + retain,
                suffix + "同名也可能有不同战技和词条。先对照常用效果，再决定要不要换。");
        }
        if (full)
        {
            var wanted = newCounter || key && !build.Active.HasKey || pivot != null;
            var why = newCounter ? advantage : wanted ? Use(item, pivot?.Spec ?? spec) :
                "这件没有补上当前的主要缺口。";
            return new(wanted ? "值得留，先腾出一个武器格" : "背包已满，" + retain,
                why + "只考虑换下不用的备用装备，保留主手和唯一能打夜王弱点的武器。");
        }
        if (!inventory && pivot != null)
        {
            var missing = !match && build.MissingCounter.Length > 0 ?
                "打" + (boss.Length == 0 ? "夜王" : boss) + "仍要补" + Benefit(tag) + "。" : "";
            return new($"先留{name}，拿到后可转{pivot.Spec.Name}",
                (match ? advantage : Use(item, pivot.Spec)) + missing + warning);
        }
        if (verify != null && !key && !newCounter)
            return new($"先看{name}有没有{verify.Spec.Technique}",
                "只有战技栏写着" + verify.Spec.Technique + "，才能按这套打法用。没看清就先用" + keep + "。");
        if (later && (key || match || great || bow))
            return new($"留好{name}，先别换", (match ? advantage : Use(item, spec)) + warning, name);
        if (newCounter || match && inventory || equippedMatch)
        {
            if (great) return new("留作远射备选，保留快弓", advantage + "大弓出手慢，敌人停稳时再用。");
            if (!bow) return new("留作" + Benefit(tag) + "备选，别换掉弓", advantage + "平时仍用弓拉开距离。");
            return new(inventory ? $"保留{name}，用它打{(boss.Length > 0 ? boss : "夜王")}" : "优先拿" + name,
                advantage + (build.Pinned && !key ? "原打法已锁定，留作备用。" : "还能保持弓的射程。" + (inventory ? "确认能用再切换。" : warning)));
        }
        if (great)
            return new((inventory ? "保留" : "可留") + name + "，别丢普通弓",
                "大弓出手慢，适合敌人停稳时远射。被追时用普通弓边退边打。" + (inventory ? "" : warning));
        if (!bow)
        {
            if (family is "shield" or "medium_shield" or "greatshield" or "small_shield")
                return new("需要防御再留盾，主手留弓", "盾能挡招，不能代替弓远射。没空位就先略过。");
            return new(inventory ? retain : "先略过，" + retain, "这件不能代替弓的远射。" + LookFor(build));
        }
        if (!inventory && !newCounter && match && build.CounterReady && !key)
            return new("已有" + build.CounterWeapon + "，先不换", "已经能应对" + Benefit(tag) + "需求。只有战技或常用词条更合适才值得换。");
        if (key && !BuildGuide.IsStartingKit("铁眼", item))
        {
            var gap = build.MissingCounter.Length > 0 ? "打" + (boss.Length > 0 ? boss : "夜王") + "还缺" + Benefit(tag) + "。" : "";
            return new((inventory ? "保留" : "优先拿") + name + (inventory ? "" : "，看要求再换"), Use(item, spec) + gap);
        }
        if (support != null)
            return new("有空位可留" + name, "看到了「" + support + "」，适合" + spec.Name + "。先核对生效条件再换。");
        if (!inventory && build.Active.HasKey && !key &&
            held.FirstOrDefault(h => BuildGuide.Label(h.Weapon) == build.Active.Key) is { } existing)
            return new("先留" + build.Active.Key, Use(existing.Weapon, spec) +
                "这把暂时没有更合适的依据。");
        var context = build.BaseGap.StartsWith(name, StringComparison.Ordinal) ? build.BaseGap + "。" : "";
        var reason = context + LookFor(build);
        if (inventory && BuildGuide.IsStartingKit("铁眼", item))
        {
            if (build.Active.HasKey && build.Active.Key != name && build.EquipmentLevel > 1 &&
                build.CurrentLevel >= build.EquipmentLevel)
                return new("留作备用，先看" + build.Active.Key + "的要求", reason);
            return new("先用" + name + "过渡", "保持距离就能射击。" + reason);
        }
        if (!inventory && !build.Active.HasFamily)
            return new("缺弓可以先拿" + name, "能在外围拉开距离射击。" + reason);
        return new(inventory ? "保留" + name + "作备选" : retain + "，先比两把弓的词条", reason);
    }

    private static string Use(ObservedWeapon weapon, BuildSpec spec)
    {
        var name = BuildGuide.Label(weapon);
        if (ExpeditionBuild.Family(weapon.WeaponFamily) == "greatbow") return "大弓出手慢，敌人停稳时再射。被追时还用普通弓。";
        if (BuildGuide.Matches(weapon, "中毒")) return "用" + name + "连续命中，能累积中毒。";
        if (BuildGuide.Matches(weapon, "圣")) return name + "能在远处打出圣伤。";
        if (spec.Technique.Length > 0) return "敌人停稳时再用" + spec.Technique + "，留出闪避的精力。";
        if (spec.Affinity.Length > 0 && BuildGuide.Matches(weapon, spec.Affinity))
            return name + "能在远处补" + Benefit(spec.Affinity) + "。";
        return "这把弓适合拉开距离连续射击，别耗尽闪避的精力。";
    }
}
