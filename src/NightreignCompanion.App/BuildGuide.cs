using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

// Strategy templates, not guaranteed drops or data-mined damage estimates.
// Source notes and local label checks are recorded in docs/BUILD-GUIDE.md.
internal sealed record SoloPlan(string? Tactic = null, string? Early = null, string? Fallback = null,
    string[]? Support = null, string[]? Goals = null);

internal sealed record BuildSpec(string Role, string Name, string Family, string[] Keys,
    string[] Support, string Tactic, string Affinity = "", string Style = "", bool Pair = false, string[]? KeyItems = null,
    string? Partner = null, string[]? Goals = null, string[]? Sources = null, string Early = "", string Fallback = "", string[]? Examples = null,
    SoloPlan? Solo = null, string Technique = "")
{
    internal BuildSpec ForParty(bool team) => team || Solo == null ? this : this with
    {
        Tactic = Solo.Tactic ?? Tactic,
        Early = Solo.Early ?? Early,
        Fallback = Solo.Fallback ?? Fallback,
        Support = Solo.Support ?? Support,
        Goals = Solo.Goals ?? Goals
    };
    internal IEnumerable<string> Candidates => Keys.Concat(Examples ?? []);
    internal string FamilyName => LiveAdviceComposer.FamilyName(Family);
    internal string PartnerName => Partner == null ? "" : LiveAdviceComposer.FamilyName(Partner);
    internal bool Complements(ObservedWeapon w) => Partner != null && w.IsResolved && ExpeditionBuild.Family(w.WeaponFamily) == Partner;
    internal string Equipment => Pair ? "两把" + FamilyName : FamilyName + (Partner == null ? "" : " + " + PartnerName);
    internal bool Fits(ObservedWeapon w) => w.IsResolved && ExpeditionBuild.Family(w.WeaponFamily) == Family;
    internal bool Candidate(ObservedWeapon w) => Fits(w) && (Keys.Contains(BuildGuide.Label(w))
        || Affinity.Length > 0 && BuildGuide.Matches(w, Affinity));
    internal bool IsKey(ObservedWeapon w) => Technique.Length == 0 && Candidate(w);
    internal bool IsKey(LiveOwned o) => Technique.Length > 0
        ? Fits(o.Weapon) && o.Techniques.Contains(Technique)
        : IsKey(o.Weapon);
    internal string Search => Technique.Length > 0 ? "带" + Technique + "的" + FamilyName : Pair ? "第二把" + FamilyName : Keys.Length > 0 ? Keys[0] : FamilyName;
}

internal sealed record BuildOption(BuildSpec Spec, int Score, string Key, string Support, bool HasFamily, bool Upgraded,
    string ItemGoal = "", string HeldItem = "", bool HasPartner = false, string OpeningBenefit = "")
{
    // Only equipment in the observed bag and confirmed key supplies may override an opening.
    internal string Enabler { get; init; } = "";
    internal int EquipmentScore { get; init; }
    internal string EnablerAffinity { get; init; } = "";
    internal int PairLevel { get; init; } = 1;
    internal bool HasKey => Key.Length > 0;
    internal string Search => ItemGoal.Length > 0 ? ItemGoal : Spec.Search;
    internal string Inspect { get; init; } = "";
    internal string Status => Inspect.Length > 0 ? $"核对{Inspect}是否有{Spec.Technique}" :
        ItemGoal.Length > 0 ? (HeldItem.Length > 0 ? "已备" + HeldItem : "找" + ItemGoal) :
        HasKey ? (Spec.Technique.Length > 0 ? Key + " · 已核对" + Spec.Technique : "已见" + Key) + (NeedsPartner ? "，补" + Spec.PartnerName : "") :
        !HasFamily ? "先找" + Spec.FamilyName + (Spec.Keys.Length > 0 ? "，留意" + Spec.Search : "") :
        Spec.Keys.Length > 0 || Spec.Pair ? "可过渡，找" + Spec.Search :
        NeedsPartner ? "补" + Spec.PartnerName : "已有" + Spec.FamilyName + "，核对词条";
    internal bool NeedsPartner => Spec.Partner != null && HasFamily && !HasPartner;
    internal string Evidence => string.Join(" · ", new[] { Status, Support, OpeningBenefit }.Where(s => s.Length > 0));
}

internal sealed record BuildAdvice(BuildOption Active, BuildOption[] Ranked, string Nightlord, string Counter,
    string CounterWeapon, string CounterItem, bool Pinned, int EquipmentLevel = 1,
    int? CurrentLevel = null, int CounterLevel = 1)
{
    internal bool MenuVerified { get; init; }
    internal ObservedWeapon[] HeldForReview { get; init; } = [];
    internal string CostNote => HeldForReview.Length == 0 ? "" :
        string.Join("、", HeldForReview.Select(BuildGuide.Label).Distinct()) + "有代价，暂不据此改路线。";
    internal string Preference { get; init; } = "";
    internal bool FromCollection { get; init; }
    internal bool Switched => Preference.Length > 0 && Active.Spec.Name != Preference;
    internal string Label => Pinned ? "已锁定" : Switched ? "转用" : FromCollection ? "按遗物推荐" : Preference.Length > 0 ? "倾向" : "推荐";
    internal string PivotNote
    {
        get
        {
            if (!Switched) return "";
            var why = Active.EnablerAffinity switch
            {
                "圣" or "火" or "雷" or "魔力" => Active.Enabler + "可补" + Active.EnablerAffinity + "伤",
                "中毒" or "出血" or "冻伤" => Active.Enabler + "能打" + Active.EnablerAffinity,
                _ => "已有" + Active.Enabler
            };
            if (Active.Spec.Technique.Length > 0) why = Active.Enabler + "已核对" + Active.Spec.Technique;
            return $"{why}，从{Preference}转用{Active.Spec.Name}。";
        }
    }
    internal string BaseGap { get; init; } = "";
    internal bool CounterReady => CounterWeapon.Length > 0;
    internal bool Temporary => !CounterReady && CounterItem.Length > 0;
    internal string MissingCounter => CounterReady ? "" : Counter;
    internal string Matchup => Counter.Length == 0 ? (Nightlord.Length > 0 ? Nightlord + " · 通用发育" : "夜王待定") : (Nightlord.Length > 0 ? Nightlord + " · " : "")
        + (CounterReady ? CounterWeapon + (CurrentLevel < CounterLevel ? "已拿到，先升级" : CurrentLevel is null && CounterLevel > 1 ? "待核对等级" : "已备") : Temporary ? CounterItem + "备用" : "缺" + Counter + "对策");
}

internal static class BuildGuide
{
    private sealed record Starter(string Name, string Family, string Offhand = "");
    private sealed record ExpeditionRules(Dictionary<string, string> Lords, Dictionary<string, string> Supplies,
        Dictionary<string, Starter> Starters);
    private static readonly ExpeditionRules Rules = CommunityLibrary.Read<ExpeditionRules>("Expedition");
    internal static readonly Dictionary<string, string> Lords = Rules.Lords;
    internal static readonly Dictionary<string, string> Supplies = Rules.Supplies;
    internal static readonly string[] Materials = ["锻造石", "可升级的主武器已强化", "卢恩够升一级"];
    internal static readonly BuildSpec[] Builds = CommunityLibrary.Load<BuildSpec>("Builds");

    internal static string Label(ObservedWeapon w) => ItemCatalog.Normalize(w.DisplayName).Split('+', '＋')[0];
    internal static readonly Dictionary<string, (string Name, string Family)> Starters =
        Rules.Starters.ToDictionary(x => x.Key, x => (x.Value.Name, x.Value.Family));
    internal static string StartingShield(string role) => Rules.Starters.GetValueOrDefault(role)?.Offhand ?? "";
    internal static Dictionary<string, string> AvailableWeapons(string role)
    {
        var options = new Dictionary<string, string>();
        foreach (var spec in Builds.Where(b => b.Role == role))
        {
            foreach (var name in spec.Candidates) options[name] = spec.Family;
            if (spec.Partner == null) continue;
            var sample = spec.Partner switch
            {
                "shield" => "黄铜盾",
                "halberd" => "失乡骑士戟",
                "staff" => "辉石杖",
                "seal" => "指头圣印记",
                "hammer" => "石槌",
                "dagger" => "慈悲短剑",
                "greatsword" => "骑士大剑",
                "thrusting_sword" => "细剑",
                _ => ""
            };
            if (sample.Length > 0) options[sample] = spec.Partner;
        }
        return options;
    }
    internal static string StarterRole(ObservedWeapon w) => !w.IsResolved ? "" :
        Starters.FirstOrDefault(x => x.Value.Name == Label(w)).Key ?? "";
    // Only the main starter is eligible for a confirmed starting affinity. An initial
    // shield can support a style, but cannot by itself count as a new pickup.
    internal static bool IsStartingKit(string role, ObservedWeapon w) =>
        Rules.Starters.TryGetValue(role, out var kit) && w.IsResolved &&
        (Label(w) == kit.Name || kit.Offhand.Length > 0 && Label(w) == kit.Offhand);
    internal static string CounterTag(string input) => input.Trim().ToLowerInvariant() switch
    {
        "holy" or "圣属性" or "神圣" => "圣",
        "fire" or "火焰" or "火属性" => "火",
        "lightning" or "雷电" or "雷属性" => "雷",
        "poison" or "毒" => "中毒",
        "madness" => "发狂",
        "sleep" => "催眠",
        _ => input.Trim()
    };
    internal static bool Matches(ObservedWeapon w, string tag)
    {
        if (!w.IsResolved || tag.Length == 0 || w.WeaponFamily is "seal" or "staff" or "shield") return false;
        var name = Label(w);
        // A damage reduction or a bonus to a damage type does not grant it.
        if (w.VisibleAffixes.Any(e => ItemCatalog.Normalize(e.Name) == "附加异常状态" + tag)) return true;
        if (tag is "圣" or "火" or "雷" or "魔力" && StaticArmory.Find(w) is { } baseline)
            return baseline.Supports(tag);
        return tag switch
        {
            "圣" => name.StartsWith("神圣", StringComparison.Ordinal) || name is "黄金树弓" or "黄金树大弓" or "黄金戟" or "黄金律法大剑" or "神躯化剑" or "黄金墓碑",
            "火" => name.StartsWith("火焰", StringComparison.Ordinal) || name is "亵渎圣剑" or "尸山血海",
            "雷" => name.StartsWith("雷电", StringComparison.Ordinal),
            "中毒" => name is "蛇弓" or "蛇骨刀" || name.StartsWith('毒') && !name.StartsWith("毒蛇", StringComparison.Ordinal),
            "魔力" => name.StartsWith("魔力", StringComparison.Ordinal) || name is "名刀月隐" or "铁陨石刀",
            "出血" => name is "尸山血海" or "逆刺" or "长牙" or "打刀",
            "冻伤" => name.StartsWith("寒冷", StringComparison.Ordinal) || name == "结冰针",
            _ => false
        };
    }

    internal static IEnumerable<LiveOwned> PhysicalPieces(IEnumerable<LiveOwned> items) =>
        items.Where(o => o.SlotId?.StartsWith("list-", StringComparison.Ordinal) == true).DistinctBy(o => o.SlotId);

    internal static bool TeamSpecialist(BuildSpec spec) => spec.Name is "团队共享" or "分析增援" or "旋风护队";

    internal static BuildAdvice Rank(LiveSettings settings, IEnumerable<LiveOwned> observed)
    {
        var seen = observed.Where(x => x.Weapon.IsResolved && Label(x.Weapon) != "徒手").ToArray();
        var review = seen.Where(o => ExpeditionBuild.NeedsReview(o.Weapon, settings.Character))
            .Select(o => o.Weapon).ToArray();
        var owned = review.Length == 0 ? seen : seen.Where(o => !review.Contains(o.Weapon)).ToArray();
        var nightlord = Lords.ContainsKey(settings.Nightlord) ? settings.Nightlord : "";
        var confirmed = StaticArmory.VerifiedAffinity(nightlord);
        var tag = settings.Nightlord == "unknown" ? "" : confirmed ?? Lords.GetValueOrDefault(nightlord) ?? (settings.RouteFocus == "fire" ? "火" : CounterTag(settings.ManualCounter));
        var opening = settings.OpeningTraits;
        var initial = opening.Select(id => CommunityLibrary.Traits[id].StartingAffinity).FirstOrDefault(s => s.Length > 0);
        // A teammate can drop an identically named weapon. Only trust the particular confirmed cell.
        bool StarterHas(LiveOwned o, string element) => element.Length > 0 && initial == element &&
            o.ConfirmedInitial == element && o.SlotId?.StartsWith("list-", StringComparison.Ordinal) == true &&
            StarterRole(o.Weapon) == settings.Character && seen.Count(x => StarterRole(x.Weapon) == settings.Character) == 1;
        var held = owned.Where(o => Matches(o.Weapon, tag) || tag == "火" && o.ConfirmedFire || StarterHas(o, tag))
            .OrderBy(o => StaticArmory.Find(o.Weapon)?.SuggestedLevel ?? 1).FirstOrDefault();
        var item = settings.Kit.FirstOrDefault(i => tag.Length > 0 && Supplies.GetValueOrDefault(i) == tag) ?? "";
        var options = Builds.Where(b => b.Role == settings.Character).ToList();
        var requested = ExpeditionBuild.Family(settings.PreferredFamily);
        if (options.Count == 0 || requested.Length > 0 && options.All(b => b.Family != requested))
        {
            var family = ExpeditionBuild.Goal(settings.Character, requested);
            options.Add(new(settings.Character, LiveAdviceComposer.FamilyName(family) + "过渡", family,
                [], [], "先确认可用等级、强化与战技，再更换当前主手。"));
        }

        BuildOption Evaluate(BuildSpec spec, int index)
        {
            spec = spec.ForParty(settings.TeamPlay);
            var equipped = owned.Where(o => spec.Fits(o.Weapon)).ToArray();
            var acquired = equipped.FirstOrDefault(o => !IsStartingKit(settings.Character, o.Weapon) && spec.IsKey(o));
            var key = acquired ?? equipped.FirstOrDefault(o => spec.IsKey(o) ||
                spec.Technique.Length == 0 && StarterHas(o, spec.Affinity) && spec.Family is not ("seal" or "staff"));
            var inspect = spec.Technique.Length > 0 && key == null
                ? equipped.FirstOrDefault(o => spec.Candidate(o.Weapon)) : null;
            var partner = owned.Any(o => spec.Complements(o.Weapon));
            var benefits = (spec.Goals ?? []).Where(id => opening.Contains(id) &&
                (settings.TeamPlay || !CommunityLibrary.Traits[id].TeamOnly)).ToArray();
            // With three or more copies, use the two earliest usable physical cells.
            var pieces = spec.Pair ? PhysicalPieces(equipped).Select(o => StaticArmory.Find(o.Weapon)?.SuggestedLevel ?? 1)
                .Order().Take(2).ToArray() : [];
            var pair = pieces.Length == 2;
            var support = spec.Support.FirstOrDefault(s => settings.Kit.Contains(s) || settings.PassiveNames.Contains(s)
                || equipped.Any(o => o.Weapon.VisibleAffixes.Any(a => ItemCatalog.Normalize(a.Name) == s))) ?? "";
            // A tactical supply can enable a branch but never counts as a weapon, spell or permanent counter.
            var supplies = spec.KeyItems ?? [];
            var matched = supplies.Where(i => tag.Length > 0 && Supplies.GetValueOrDefault(i) == tag).ToArray();
            var knives = spec.Goals?.Contains("knife") == true;
            var eligible = matched.Length > 0 ? matched : supplies;
            var heldItem = eligible.FirstOrDefault(settings.Kit.Contains) ??
                (knives ? supplies.FirstOrDefault(settings.Kit.Contains) : null) ?? "";
            var itemGoal = eligible.Length switch { 0 => "", 1 => eligible[0], _ => knives ? "投掷小刀" : "投掷壶" };
            var known = pair ? "两件" + spec.FamilyName : key is not null ? Label(key.Weapon) : "";
            var upgraded = equipped.Any(o => !string.IsNullOrWhiteSpace(o.Weapon.VisibleUpgradeSuffix));
            // Only bag and equipped-relic evidence can change a chosen opener. Keep matchup,
            // default order and play-style bonuses for recommendations with no chosen intent.
            var keySupply = supplies.FirstOrDefault(settings.Kit.Contains) ?? "";
            int evidence = (equipped.Length > 0 ? 12 : 0) + (known.Length > 0 ? 64 : 0)
                + (support.Length > 0 ? 24 : 0) + (partner && equipped.Length > 0 ? 10 : 0)
                + (benefits.Length > 0 ? 12 + Math.Min(2, benefits.Length - 1) * 6 : 0)
                - (!settings.TeamPlay && TeamSpecialist(spec) ? 72 : 0);
            // A likely carrier can suggest what to inspect for an uncommitted player,
            // but cannot supply a rolled skill, complete a key or displace an opening.
            int score = evidence + (inspect != null ? 22 : 0) + (index == 0 ? 12 : 0) + (spec.Affinity.Length > 0 && tag == spec.Affinity ? 28 : 0)
                + (spec.Style.Length > 0 && settings.CombatStyle == spec.Style ? 18 : 0)
                + (requested.Length > 0 && requested == spec.Family ? 200 : 0);
            if (heldItem.Length > 0) score += matched.Contains(heldItem) ? 68 : 44;
            return new(spec, score, known, support, equipped.Length > 0, upgraded, itemGoal, heldItem, partner,
                benefits.Length == 0 ? "" : "遗物 · " + CommunityLibrary.Traits[benefits[0]].Title)
            {
                Enabler = pair ? known : acquired != null ? Label(acquired.Weapon) : keySupply,
                PairLevel = pair ? pieces[1] : 1,
                Inspect = inspect != null ? Label(inspect.Weapon) : "",
                EnablerAffinity = acquired != null && Matches(acquired.Weapon, spec.Affinity) ? spec.Affinity : "",
                EquipmentScore = evidence + (keySupply.Length > 0 ? 44 : 0)
            };
        }
        var evaluated = options.Select(Evaluate).ToArray();
        var ranked = evaluated.OrderByDescending(o => o.Score).ToArray();
        var manual = ranked.FirstOrDefault(x => x.Spec.Name == settings.PreferredBuild);
        var preferred = manual ?? ranked.FirstOrDefault(x => x.Spec.Name == settings.CollectionBuild);
        var locked = manual != null && settings.BuildLocked;
        var active = preferred ?? ranked[0];
        if (preferred != null && !locked)
        {
            // Recompute from the bag on every change. A new key can displace an opener,
            // but a different opponent, synergy, duplicate, or unclaimed drop alone cannot.
            // Keep the choice on near ties, especially if its own key is already present.
            var margin = preferred.Enabler.Length == 0 ? 12 : 24;
            var alternative = evaluated.Where(o => o.Enabler.Length > 0 &&
                o.Enabler != preferred.Enabler && o.EquipmentScore >= preferred.EquipmentScore + margin)
                .MaxBy(o => o.EquipmentScore);
            if (alternative != null) active = alternative;
        }
        var keyLevel = active.Spec.Pair ? active.PairLevel :
            owned.Where(o => active.Spec.IsKey(o)).Select(o => StaticArmory.Find(o.Weapon)?.SuggestedLevel ?? 1)
            .DefaultIfEmpty(1).Min();
        var counterLevel = held is not null ? StaticArmory.Find(held.Weapon)?.SuggestedLevel ?? 1 : 1;
        var baseline = held is null && tag is ("圣" or "火" or "雷" or "魔力")
            ? owned.FirstOrDefault(o => active.Spec.Fits(o.Weapon) && o.Weapon.WeaponFamily is not ("seal" or "staff" or "shield") &&
                StaticArmory.Find(o.Weapon) is { } facts && !facts.Supports(tag)) : null;
        return new(active, ranked, nightlord, tag, held is null ? "" : Label(held.Weapon), item, locked,
            Math.Max(keyLevel, counterLevel), settings.CurrentLevel, counterLevel)
        {
            MenuVerified = confirmed != null,
            HeldForReview = review,
            Preference = preferred?.Spec.Name ?? "",
            FromCollection = manual == null && preferred != null,
            BaseGap = baseline is null ? "" : Label(baseline.Weapon) + "本身不带" + tag + "伤"
        };
    }
}
