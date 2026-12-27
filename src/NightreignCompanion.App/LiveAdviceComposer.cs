using System.Collections.Immutable;
using System.Text;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

/// <summary>Qualitative guidance from visible facts and explicitly assigned physical hand slots.</summary>
internal static class LiveAdviceComposer
{
    internal static string Compose(ObservedWeapon candidate, string character, IReadOnlyList<LiveOwned> owned, string preferredFamily = "")
    {
        ArgumentNullException.ThrowIfNull(candidate); ArgumentNullException.ThrowIfNull(owned);
        var output = new StringBuilder();
        output.AppendLine(candidate.DisplayName);
        var family = candidate.WeaponFamily;
        var current = owned.FirstOrDefault(item => item.Position == "主手" && item.Weapon.Target == candidate.Target);
        var offhand = owned.FirstOrDefault(item => item.Position == "副手" && item.Weapon.Target == candidate.Target);
        if (!string.IsNullOrWhiteSpace(preferredFamily))
        {
            var matches = !string.IsNullOrWhiteSpace(family) && string.Equals(family, preferredFamily.Trim(), StringComparison.OrdinalIgnoreCase);
            output.AppendLine(matches ? $"符合本轮想玩的{FamilyName(preferredFamily)}方向。" : $"本轮想玩{FamilyName(preferredFamily)}；当前候选还未确认符合这个方向。");
        }
        if (!candidate.IsResolved)
            output.AppendLine(candidate.PossibleCatalogIds.Length > 1 ? "这个名称仍对应多个物品 ID，暂不确认具体武器或换装结论。" : "名称与实际物品尚未完成确认，暂不作换装结论。");
        output.AppendLine(current is null ? "当前主手待确认；先记录实际手持武器，再比较候选。" : $"当前主手为{current.Weapon.DisplayName}。先对照实际强化和可用词条。");

        if (string.IsNullOrWhiteSpace(family))
            output.AppendLine("武器类别也待确认，保留原文校正后再选择打法。");
        else if (character == "追踪者" && family == "greatsword")
        {
            var currentSlot = current?.SlotId; var offhandSlot = offhand?.SlotId;
            var dualReady = InHandGreatsword(current) && InHandGreatsword(offhand)
                && !string.IsNullOrWhiteSpace(currentSlot) && !string.IsNullOrWhiteSpace(offhandSlot)
                && !currentSlot.StartsWith("detail:", StringComparison.Ordinal) && !offhandSlot.StartsWith("detail:", StringComparison.Ordinal)
                && currentSlot != offhandSlot;
            if (dualReady)
                output.AppendLine("已确认双持两把大剑。可沿用双大剑方向，等目标动作结束后尝试跳劈，留精力退出；候选是否替换仍看实际强化和词条。");
            else
                output.AppendLine("可考虑追踪者的大剑。先用单把大剑，等敌人收招后打一击，留精力翻滚。");
        }
        else if (character == "追踪者" && family == "colossal_sword")
            output.AppendLine("这件属于特大剑，不能据此确认双大剑组合。先确认实际操作与角色适用条件，再比较是否替换。");
        else if (character == "追踪者" && family == "curved_sword" && candidate.IsResolved && current?.Weapon is { IsResolved: true, WeaponFamily: "greatsword" })
            output.AppendLine("先保留当前大剑方向。这件曲剑暂不直接替换已确认的主手；等实际强化与词条条件核对后，再考虑是否改变打法。");
        else if (character == "铁眼" && family is "bow" or "light_bow")
            output.AppendLine("可按铁眼的弓类方向观察这件武器。保持退路，留意目标转火后再输出；没有确认的挂状态与射击词条不计入判断。");
        else if (character is "隐士" or "复仇者" && family is "staff" or "seal" or "glintstone_staff" or "sacred_seal")
            output.AppendLine("先比较触媒实际能用的法术、角色适用条件和当前输出手段。法术未展示时，暂不建议替换已经可用的触媒。");
        else
            output.AppendLine($"已显示{FamilyName(family)}类别方向；当前缺少足够的角色打法依据，暂缓替换建议。");

        AppendVisibleAffixes(output, candidate, current?.Weapon);
        AppendLiteralRollingAttackEvidence(output, candidate, character, current?.Weapon);
        output.Append("词条的生效位置、触发条件与叠加关系仍需核对；显示在物品上不等于当前已经生效。面板攻击数值和升降箭头不能直接换算成最终伤害；此处不计算 DPS，也不按稀有度直接判定替换。");
        return output.ToString();
    }

    private static bool InHandGreatsword(LiveOwned? item) => item is not null && item.Weapon.IsResolved && item.Weapon.WeaponFamily == "greatsword" && item.Position is "主手" or "副手";
    private static void AppendLiteralRollingAttackEvidence(StringBuilder output, ObservedWeapon candidate, string character, ObservedWeapon? current)
    {
        const string caption = "强化翻滚攻击";
        var literal = ItemCatalog.Normalize(caption);
        var observed = candidate.VisibleAffixes.Any(affix => ItemCatalog.Normalize(affix.Name) == literal)
            || candidate.UnknownAffixText.Any(evidence => ItemCatalog.Normalize(evidence.Text) == literal);
        if (!observed) return;
        output.AppendLine("实际看见“强化翻滚攻击”；词条档位、生效位置及触发条件仍未知。");
        if (character == "追踪者" && (candidate.WeaponFamily == "greatsword" || current is { IsResolved: true, WeaponFamily: "greatsword" }))
            output.AppendLine("这行没有确认跳跃攻击加成，不据此增加双大剑跳劈收益。");
        output.AppendLine("尚未确认只放背包是否生效，不把它当作已经激活的携带被动。");
    }
    private static void AppendVisibleAffixes(StringBuilder output, ObservedWeapon candidate, ObservedWeapon? current)
    {
        var candidateNames = candidate.VisibleAffixes.Select(affix => affix.Name).Distinct(StringComparer.Ordinal).ToArray();
        var currentNames = current?.VisibleAffixes.Select(affix => affix.Name).Distinct(StringComparer.Ordinal).ToArray() ?? [];
        output.AppendLine(candidateNames.Length > 0 ? "候选实际看见的词条有" + string.Join("、", candidateNames) + "。" : "候选词条尚未完整识别，无法据此判定提升。");
        if (current is not null)
        {
            output.AppendLine(currentNames.Length > 0 ? "当前主手实际看见的词条有" + string.Join("、", currentNames) + "。" : "当前主手的完整词条未知，不能当作没有词条。");
            var common = candidateNames.Where(name => currentNames.Any(old => ItemCatalog.Normalize(old) == ItemCatalog.Normalize(name))).ToArray();
            if (common.Length > 0) output.AppendLine("两边画面均已确认" + string.Join("、", common) + "；具体效果和生效条件还要核对。");
            var candidateOnly = candidateNames.Where(name => !currentNames.Any(old => ItemCatalog.Normalize(old) == ItemCatalog.Normalize(name))).ToArray();
            if (candidateOnly.Length > 0) output.AppendLine("目前只在候选画面确认" + string.Join("、", candidateOnly) + "；旧武器未展示的词条仍然未知，不能据此认定会失去效果。");
        }
        var unknownRows = candidate.UnknownAffixText.Length + (current?.UnknownAffixText.Length ?? 0);
        if (unknownRows > 0) output.AppendLine($"还有 {unknownRows} 行实际可见词条待核对，暂不用于换装结论。");
    }
    internal static string FamilyName(string family) => family.Trim().ToLowerInvariant() switch
    {
        "greatsword" => "大剑", "colossal_sword" => "特大剑", "curved_sword" => "曲剑", "curved_greatsword" => "大曲剑", "bow" or "light_bow" => "弓", "staff" or "glintstone_staff" => "法杖",
        "colossal_weapon" => "特大武器", "thrusting_sword" => "刺剑", "hammer" => "锤", "greatbow" => "大弓",
        "fist" => "拳头", "claw" => "钩爪", "spear" => "矛", "great_spear" => "大矛", "heavy_thrusting_sword" => "重刺剑",
        "straight_sword" => "直剑", "reaper" => "镰刀", "twinblade" => "双头剑", "axe" => "斧",
        "greataxe" => "大斧", "dagger" => "短剑", "great_hammer" => "大槌", "halberd" => "戟", "seal" or "sacred_seal" => "圣印记", "shield" => "盾", "katana" => "刀", _ => family.Trim()
    };
    internal static string SourceNote(IEnumerable<string> titles)
    {
        var names = titles.Where(title => !string.IsNullOrWhiteSpace(title)).Select(title => title.Trim()).Distinct(StringComparer.Ordinal).Take(4).ToArray();
        return names.Length > 0 ? "打法方向参考" + string.Join("、", names) + "。版本与实际适用条件仍待核对。" : "本轮尚未提供可核对的打法来源，保留为待验证方向。";
    }

    internal static void RunSmokeChecks(Action<bool, string> check)
    {
        var target = new CaptureIdentity("composer-synthetic", "invented test", 0, 100, 100);
        ObservedWeapon Weapon(string id, string family) => new() { CatalogId = id, DisplayName = "合成" + id, AliasVerified = true, WeaponFamily = family, Target = target, Fingerprint = id, PossibleCatalogIds = [id] };
        var candidate = Weapon("candidate", "greatsword"); var main = new LiveOwned(Weapon("main", "greatsword"), "主手", "physical-1"); var off = new LiveOwned(Weapon("off", "greatsword"), "副手", "physical-2");
        check(Compose(candidate, "追踪者", [main, off]).Contains("已确认双持两把大剑", StringComparison.Ordinal), "two distinct confirmed in-hand greatswords enable conditional dual-greatsword direction");
        check(!Compose(candidate, "追踪者", [main, off with { Weapon = Weapon("colossal", "colossal_sword") }]).Contains("已确认双持两把大剑", StringComparison.Ordinal), "colossal sword cannot satisfy a greatsword pair");
        check(!Compose(candidate, "追踪者", [main, off with { SlotId = main.SlotId }]).Contains("已确认双持两把大剑", StringComparison.Ordinal), "one physical slot cannot count twice for dual wield readiness");
        check(!Compose(candidate, "追踪者", [main, off with { SlotId = null }]).Contains("已确认双持两把大剑", StringComparison.Ordinal), "unbound detail observations cannot prove two physical items");
        check(!Compose(candidate, "追踪者", [main, off with { SlotId = "detail:unlocated" }]).Contains("已确认双持两把大剑", StringComparison.Ordinal), "a detail-only summary cannot prove a second physical hand slot");
        check(Compose(candidate, "追踪者", [], "greatsword").Contains("符合本轮想玩的大剑方向", StringComparison.Ordinal), "explicit preferred weapon family appears in advice");
        var visible = candidate with { VisibleAffixes = [new("effect", "合成实际词条", new("合成实际词条", new(0, 0, 1, 1), null))] };
        var compared = Compose(visible, "追踪者", [main]);
        check(compared.Contains("旧武器未展示的词条仍然未知", StringComparison.Ordinal) && compared.Contains("生效位置", StringComparison.Ordinal), "visible affix differences do not invent loss or activation");
        check(Compose(candidate with { CatalogId = null, AliasVerified = false, PossibleCatalogIds = ["a", "b"] }, "追踪者", [main]).Contains("暂不确认具体武器或换装结论", StringComparison.Ordinal), "ambiguous item can describe direction without a resolved replacement verdict");
        check(Compose(Weapon("staff", "staff"), "隐士", [main]).Contains("法术未展示时，暂不建议替换", StringComparison.Ordinal), "caster direction waits for actual spell details");
        var curved = Weapon("ground-candidate", "curved_sword");
        check(Compose(curved, "追踪者", [main]).Contains("先保留当前大剑方向", StringComparison.Ordinal), "curved-sword candidate does not displace an established confirmed greatsword direction");
        check(!Compose(candidate, "追踪者", [main, off with { Weapon = curved }]).Contains("已确认双持两把大剑", StringComparison.Ordinal), "greatsword and curved sword do not prove a dual-greatsword pair");
        var rawRolling = curved with { UnknownAffixText = [new("强 化 翻 滚 攻 击", new(0, 0, 1, 1), null)] };
        var rawAdvice = Compose(rawRolling, "追踪者", [main]);
        check(rawAdvice.Contains("实际看见“强化翻滚攻击”", StringComparison.Ordinal) && rawAdvice.Contains("没有确认跳跃攻击加成", StringComparison.Ordinal)
            && rawAdvice.Contains("不把它当作已经激活的携带被动", StringComparison.Ordinal), "literal visible rolling caption is evidence without inferred jump benefit or active passive");
        var verifiedRolling = curved with { VisibleAffixes = [new("synthetic-effect-id", "强化翻滚攻击", new("强化翻滚攻击", new(0, 0, 1, 1), null))] };
        check(Compose(verifiedRolling, "追踪者", [main]).Contains("词条档位、生效位置及触发条件仍未知", StringComparison.Ordinal), "resolved effect caption does not invent effect tier or activation scope");
        check(!Compose(curved with { UnknownAffixText = [new("强化翻滚攻击力", new(0, 0, 1, 1), null)] }, "追踪者", [main]).Contains("实际看见“强化翻滚攻击”", StringComparison.Ordinal), "similar raw effect text is not promoted to the exact rolling caption");
        check(!Compose(curved, "追踪者", [main with { Weapon = main.Weapon with { AliasVerified = false } }]).Contains("先保留当前大剑方向", StringComparison.Ordinal), "unresolved current weapon cannot establish confirmed greatsword direction");
    }
}
