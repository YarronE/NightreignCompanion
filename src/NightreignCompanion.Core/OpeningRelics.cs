using System.Collections.Immutable;
using System.Text;

namespace NightreignCompanion.Core;

public enum RelicColor { Unknown, Red, Blue, Yellow, Green, Universal }
public sealed record OwnedRelic(string Id, string Name, RelicColor Color, ImmutableArray<string> Effects);
public sealed record OpeningRelics
{
    public int Version { get; init; } = 1;
    public string Character { get; init; } = "追踪者";
    public string VesselName { get; init; } = "";
    public string Style { get; init; } = "稳健";
    public ImmutableArray<RelicColor> Slots { get; init; } = [RelicColor.Unknown, RelicColor.Unknown, RelicColor.Unknown];
    public ImmutableArray<OwnedRelic> Owned { get; init; } = [];
}
public sealed record EffectReading(string Category, int Priority, string Advice, bool Drawback = false);
public sealed record RelicRecommendation(ImmutableArray<OwnedRelic?> Slots, ImmutableArray<string> Reasons, bool Ready);

/// <summary>Qualitative novice policy. Priorities are not game stats or a damage model.</summary>
public static class OpeningRelicAdvisor
{
    public const int MaximumCandidates = 60;
    public static string Normalize(string value) => string.Concat(value.Normalize(NormalizationForm.FormKC).Where(c => !char.IsWhiteSpace(c)))
        .Replace(',', '，').Replace('“', '"').Replace('”', '"');
    public static string Priorities(string role, string style) => role switch
    {
        "追踪者" => "先找钩爪次数或大剑追加攻击，再补血量、精力。只有准备使用大剑时才考虑大剑专属追加攻击。",
        "铁眼" or "铁之眼" => "优先标记次数与弱点持续时间，再补血量和精力。保持射线，空精力前停手。",
        "隐士" => "优先稳定施法与专注值续航，再补血量。法术未确定时先保留通用生存词条。",
        _ => "先补血量和精力，再选与你实际使用的技能、武器和动作相符的词条。"
    } + (style == "跳跃攻击" ? " 跳跃词条只在实际跳攻时有用。" : style == "翻滚攻击" ? " 翻滚词条只在翻滚后接攻击时有用。" : "");

    public static EffectReading Read(string caption, string role, string style)
    {
        var text = Normalize(caption); role = role == "铁眼" ? "铁之眼" : role;
        if (text.StartsWith('【') && text.IndexOf('】') is var end && end > 0)
        {
            if (text[1..end] != role) return new("", 0, "其他角色专属，本角色不生效。");
            text = text[(end + 1)..];
            if (text == "技艺的使用次数+1" && role is "追踪者" or "铁之眼") return new("skill", 12, "增加一次技艺机会，留一次用于追击或脱身。");
            if (role == "铁之眼" && text == "延长弱点显露的时间") return new("mark-duration", 10, "有安全射线时持续攻击弱点，目标转火先拉开。");
            if (role == "无赖" && text == "在技艺发动期间，受到攻击时，能提升攻击力与精力上限") return new("skill-response", 8, "词条在技艺期间受击后生效；先练熟技艺时机，不要为了触发而硬吃连击。");
            if (role == "无赖" && text == "在技艺发动期间，受到攻击时能提升攻击力与精力上限") return new("skill-response", 8, "词条在技艺期间受击后生效；先练熟技艺时机，不要为了触发而硬吃连击。");
            if (role == "追踪者" && text == "发动绝招时，能燃起火焰、蔓延周围") return new("ultimate", 8, "在敌人停留的空档发动绝招，避免追着位移目标浪费火焰。");
            if (role == "追踪者" && text == "发动技艺时，轻攻击能使出缠绕火焰的追加攻击(仅限大剑)")
                return style == "大剑" ? new("skill-followup", 10, "大剑钩爪接轻攻击，先确认落点安全。") : new("", 0, "需要大剑，当前打法未确认该前提。");
        }
        if (text.Contains("降低") || text.Contains("减少血量") || text.Contains("陷入异常状态") || text.Contains("损失") || text.Contains("受到的伤害增加"))
            return new("drawback", 0, "带有代价，新手自动组合暂缓采用。", true);
        // Exact matching avoids turning conditional/negative captions into unconditional buffs.
        var stem = text;
        if (stem.Length > 2 && stem[^2] == '+' && stem[^1] is >= '1' and <= '4') stem = stem[..^2];
        return stem switch
        {
            "提升血量上限" or "提升生命力" or "生命力" => new("health", 9, "提高生存余量，仍需正常躲避。"),
            "提升精力上限" or "提升耐力" or "耐力" => new("stamina", 7, "连击后留精力撤退。"),
            "提升精力恢复速度" => new("stamina-recovery", 7, "精力回转更快，连击后仍要留出撤退余量。"),
            "持续恢复血量" => new("health-recovery", 9, "可补充战斗间的血量，危险时仍应及时用药。"),
            "缩短技艺的冷却时间" => new("skill-cooldown", 6, "技艺回转更快，按当前角色的用途安排控制、追击或脱身。"),
            "自然累积绝招量表" => new("ultimate-generation", 6, "绝招量表会自然积累，留意是否已能用于下一场战斗。"),
            "攻击命中时，能恢复精力" => new("stamina-on-hit", 6, "命中后恢复精力，空挥时仍有消耗，先确认攻击能打中。"),
            "受到损伤的当下，能通过攻击恢复部分血量" => new("health-on-response", 3, "受伤后只有安全反击时再回血，敌人继续连击就先躲开。"),
            "打倒敌人时，恢复血量" => new("health-on-kill", 4, "清理小怪后补血，单独对战强敌时不要依赖击杀回血。"),
            "防御成功时，能累积绝招量表" => style == "防御反击"
                ? new("ultimate-on-guard", 7, "挡住能承受的一击再积累量表，先检查精力余量。")
                : new("", 0, "需要成功防御，当前打法尚未确认这个条件。"),
            "力气" or "灵巧" or "智力" or "信仰" or "感应" or "提升灵巧" => new("", 0, "属性收益取决于实际武器补正，当前配装不单独计入这条收益。"),
            "提升物理减伤率" => new("physical-defense", 8, "面对物理攻击多一份容错，不能替代闪避。"),
            "提升魔力属性减伤率" => new("magic-defense", 5, "只针对魔力伤害，不能据此判断物理攻击也更安全。"),
            "提升火属性减伤率" => new("fire-defense", 5, "只针对火属性伤害，对照准备挑战的敌人选择。"),
            "提升雷属性减伤率" => new("lightning-defense", 5, "只针对雷属性伤害，对照准备挑战的敌人选择。"),
            "提升圣属性减伤率" => new("holy-defense", 5, "只针对圣属性伤害，对照准备挑战的敌人选择。"),
            "提升魔力属性攻击力" => new("", 0, "需要实际造成魔力伤害，先核对当前武器或法术，未确认时不计这条收益。"),
            "提升火属性攻击力" => new("", 0, "需要实际造成火属性伤害，先核对当前武器或法术，未确认时不计这条收益。"),
            "提升雷属性攻击力" => new("", 0, "需要实际造成雷属性伤害，先核对当前武器或法术，未确认时不计这条收益。"),
            "提升圣属性攻击力" => new("", 0, "需要实际造成圣属性伤害，先核对当前武器或法术，未确认时不计这条收益。"),
            "提升属性减伤率" => new("element-defense", 6, "用于属性伤害防护，具体数值仍需核对。"),
            "提升专注值上限" or "提升集中力" or "集中力" => role == "隐士" || style == "施法" ? new("fp", 8, "先保证常用法术的续航。") : new("fp", 1, "仅在使用消耗专注值的手段时有帮助。"),
            "强化跳跃攻击" => style == "跳跃攻击" ? new("action", 8, "敌人收招后跳攻，落地留精力撤退。") : new("", 0, "只有跳跃攻击获益，当前打法不优先。"),
            "强化翻滚攻击" => style == "翻滚攻击" ? new("action", 8, "翻滚避开后接一击。") : new("", 0, "只有翻滚后攻击获益，当前打法不优先。"),
            "强化防御反击" => style == "防御反击" ? new("action", 8, "挡下可承受的一击后反击，先看精力余量。") : new("", 0, "需要实际使用防御反击。"),
            "提升物理攻击力" => style == "施法" ? new("", 0, "法术收益未核对。") : new("physical", 5, "适用于物理输出，不能据此推算最终伤害。"),
            "强化魔法" => style == "施法" ? new("spell", 7, "先确认实际使用的魔法和消耗。") : new("", 0, "需要使用魔法。"),
            "强化祷告" => new("", 0, "需要实际使用祷告，当前尚未确认祷告配置。"),
            "出击时，会持有\"雷油脂\"" => new("starting-lightning-grease", 2, "出击后检查雷油脂，在适合的武器和战斗前使用。"),
            "出击时，会持有\"坚盾油脂\"" => new("", 0, "出击后会持有坚盾油脂，需要可用盾牌；未确认盾牌配置时不计这条收益。"),
            "涂抹油脂类道具时，能额外提升物理攻击力" => new("", 0, "需要涂抹油脂并使用适用武器，未确认涂抹条件时不计这条收益。"),
            "道具效用能扩及我方人物" => new("", 0, "道具效用可扩及队友，先核对具体道具和队友情况，未确认时不计这条收益。"),
            "提升投掷小刀的攻击力" => new("", 0, "只有实际使用投掷小刀才有收益，当前未确认投掷道具配置。"),
            "在出击期间，减少于商店购物时所需的卢恩" => new("shop-discount", 3, "购买前核对商店售价和持有卢恩，折扣不能代替升级与整备。"),
            "出击时的武器，附加火属性攻击力" => new("starting-fire", 2, "只确认出击时武器的火属性，换武器后重新核对。"),
            "出击时，武器战技改为\"忍耐\"※仅限能使用的武器类别" => new("drawback", 0, "会替换可用武器的战技，先确认是否准备使用忍耐，自动组合暂缓采用。", true),
            "出击时，武器战技改为\"寒气冻雾\"※仅限能使用的武器类别" => new("drawback", 0, "会替换可用武器的战技，先确认是否准备使用寒气冻雾，自动组合暂缓采用。", true),
            "以戟攻击时，恢复血量" => new("", 0, "只有实际使用戟攻击才回血；当前未确认使用戟，不计这条收益。"),
            "以重刺剑攻击时，恢复血量" => new("", 0, "只有实际使用重刺剑攻击才回血；当前未确认使用重刺剑，不计这条收益。"),
            _ => new("unknown", 0, "条件或效果尚未建规则，保留原文核对。")
        };
    }

    public static void Validate(OpeningRelics state)
    {
        if (state.Version != 1 || state.VesselName is null || state.VesselName.Length > 100 || string.IsNullOrWhiteSpace(state.Character) || state.Character.Length > 30 ||
            state.Style is not ("稳健" or "大剑" or "跳跃攻击" or "翻滚攻击" or "防御反击" or "施法") ||
            state.Slots.IsDefault || state.Slots.Length != 3 || state.Slots.Any(c => !Enum.IsDefined(c)) ||
            state.Owned.IsDefault || state.Owned.Length > MaximumCandidates) throw new ArgumentException($"遗物配置格式无效，普通容器需三个槽，最多保存 {MaximumCandidates} 件候选遗物。");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var relic in state.Owned)
            if (relic is null || string.IsNullOrWhiteSpace(relic.Id) || relic.Id.Length > 80 || !ids.Add(relic.Id) ||
                string.IsNullOrWhiteSpace(relic.Name) || relic.Name.Length > 100 || relic.Color is not (RelicColor.Red or RelicColor.Blue or RelicColor.Yellow or RelicColor.Green) ||
                relic.Effects.IsDefaultOrEmpty || relic.Effects.Length > 3 || relic.Effects.Any(e => string.IsNullOrWhiteSpace(e) || e.Length > 300))
                throw new ArgumentException("请核对每件遗物的独立编号、名称、实物颜色和一至三条实际词条。");
    }

    public static RelicRecommendation Recommend(OpeningRelics state)
    {
        Validate(state);
        if (state.Slots.Contains(RelicColor.Unknown)) return new([], ["请在遗物仪式中打开更换容器，停在要使用的容器上，自动识别三个槽色。"], false);
        var readings = state.Owned.ToDictionary(r => r.Id, r => r.Effects.Select(e => Read(e, state.Character, state.Style)).ToArray());
        // Unknown effects can hide a cost or an incompatibility; retain them for review, not automatic equip.
        var usable = state.Owned.Where(r => readings[r.Id].All(e => !e.Drawback && e.Category != "unknown") && readings[r.Id].Any(e => e.Priority > 0)).ToArray();
        var chosen = new OwnedRelic?[3]; var best = new OwnedRelic?[3]; int bestScore = 0, bestCount = 0;
        void Search(int slot)
        {
            if (slot == 3)
            {
                var effects = chosen.Where(r => r is not null).SelectMany(r => readings[r!.Id]).Where(e => e.Priority > 0);
                var score = effects.GroupBy(e => e.Category).Sum(g => g.Max(e => e.Priority));
                var count = chosen.Count(r => r is not null);
                if (score > bestScore || score == bestScore && count < bestCount) { bestScore = score; bestCount = count; Array.Copy(chosen, best, 3); }
                return;
            }
            chosen[slot] = null; Search(slot + 1);
            foreach (var relic in usable)
            {
                if (state.Slots[slot] != RelicColor.Universal && relic.Color != state.Slots[slot] || chosen.Take(slot).Any(r => r?.Id == relic.Id)) continue;
                chosen[slot] = relic; Search(slot + 1);
            }
            chosen[slot] = null;
        }
        Search(0);
        var reasons = best.Where(r => r is not null).SelectMany(r => readings[r!.Id]).Where(e => e.Priority > 0).Select(e => e.Advice).Distinct().ToList();
        if (best.Any(r => r is null)) reasons.Add("空槽暂缺可确认的合用遗物，继续核对收藏中的实际词条。");
        reasons.Add("同类效果只计一次用途，不推定重复叠加或具体数值。请在游戏中手动装备。");
        return new([..best], [..reasons], true);
    }
}
