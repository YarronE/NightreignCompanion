using System.Collections.Immutable;
using System.Globalization;

namespace NightreignCompanion.Core;

public static class EquipmentAdvisor
{
    internal sealed record Evaluation(double? Score, ImmutableArray<string> Reasons, ImmutableArray<string> Gaps, bool IsComplete);

    public static EquipmentAdvice Evaluate(SessionDocument session)
    {
        var errors = SessionImporter.Validate(session);
        if (!errors.IsEmpty) return new() { Gaps = errors };
        var commonGaps = Evidence.Gaps(session).ToList();
        var current = session.Inventory.SingleOrDefault(i => i.Position == EquipmentPosition.MainHand);
        var baseline = current is null ? new Evaluation(null, [], ["当前主手物品未确认，无法比较替换收益。"], false)
            : EvaluateLoadout(session, current, session.Inventory);
        commonGaps.AddRange(baseline.Gaps);
        var comparisons = new List<EquipmentComparison>();
        foreach (var candidate in session.OrbCandidates)
        {
            if (!candidate.Confirmed || candidate.IsPoolOnly)
            {
                comparisons.Add(new() { ItemId = candidate.Id, Name = candidate.Name, Decision = AdviceDecision.Unresolved, Gaps = [candidate.IsPoolOnly ? "这只是候选掉落池，尚未确认实体武器和实际词条。" : "球体物品尚未确认，不能给出换装指令。"] });
                continue;
            }
            var capacityKnown = session.InventoryCapacity.HasValue && Evidence.Reliable(session, session.InventoryCapacitySourceIds);
            var dropsPrevious = capacityKnown && session.Inventory.Length >= session.InventoryCapacity && current is not null;
            var proposed = session.Inventory.Where(item => !dropsPrevious || item.Id != current!.Id).Select(item => item.Position == EquipmentPosition.MainHand ? item with { Position = EquipmentPosition.Carried } : item)
                .Append(candidate with { Position = EquipmentPosition.MainHand }).ToImmutableArray();
            var evaluation = EvaluateLoadout(session, candidate, proposed);
            var tactic = candidate.Tactics.FirstOrDefault(t => t.CharacterId == session.Intent.CharacterId && t.Condition == ConditionState.Satisfied && Evidence.Reliable(session, t.SourceIds))
                ?? candidate.Tactics.FirstOrDefault(t => t.CharacterId == "*" && t.Condition == ConditionState.Satisfied && Evidence.Reliable(session, t.SourceIds));
            var gaps = evaluation.Gaps.ToList();
            if (tactic is null) gaps.Add("没有该角色适用、条件已满足且来源明确的打法；请先确认所需武器、操作和条件。");
            var fitsCapacity = capacityKnown && (session.Inventory.Length < session.InventoryCapacity || dropsPrevious);
            if (!fitsCapacity) gaps.Add(capacityKnown ? "背包已满且当前主手未知，无法明确替换哪件物品。" : "背包容量未确认，不能假设有位置保留旧武器。");
            var ready = evaluation.Score.HasValue && baseline.Score.HasValue && evaluation.IsComplete && baseline.IsComplete && tactic is not null && fitsCapacity;
            if (!evaluation.IsComplete || !baseline.IsComplete) gaps.Add("当前或候选方案有可能改变比较结果的词条/对策未知；只显示已知部分，换装结论待确认。");
            var decision = !ready ? AdviceDecision.Unresolved : evaluation.Score > baseline.Score ? AdviceDecision.Replace : AdviceDecision.Keep;
            var reasons = evaluation.Reasons.ToList();
            if (ready) reasons.Insert(0, $"已知组件比较：当前 {F(baseline.Score!.Value)} → 候选方案 {F(evaluation.Score!.Value)}。{(decision == AdviceDecision.Replace ? "建议替换主手" : "保留当前主手")}；{(dropsPrevious ? $"背包已满，方案会丢弃 {current!.Name}，其词条不再计入" : "旧主手转为携带位置后重新核对词条")}。 ");
            reasons.Add("这是已确认规划组件的比较，不代表实测伤害；未知词条没有加成。");
            comparisons.Add(new()
            {
                ItemId = candidate.Id, Name = candidate.Name, Score = evaluation.Score, CurrentScore = baseline.Score,
                Decision = decision, DropsPreviousMain = dropsPrevious, ReplacedItemId = current?.Id ?? "", Tactic = tactic is null ? "" : $"{tactic.Text} 条件：{tactic.Conditions} {Evidence.Label(tactic.SourceIds)}",
                Reasons = [.. reasons], Gaps = [.. gaps.Distinct()]
            });
        }
        var best = comparisons.Where(c => c.Decision == AdviceDecision.Replace).OrderByDescending(c => c.Score).ThenBy(c => c.ItemId, StringComparer.Ordinal).FirstOrDefault();
        if (best is not null) comparisons = comparisons.Select(c => c with { IsRecommended = c.ItemId == best.ItemId }).ToList();
        if (session.OrbCandidates.IsEmpty) commonGaps.Add("没有已确认的球体候选，请在交互后录入实际看到的物品。");
        return new() { Candidates = [.. comparisons.OrderByDescending(c => c.IsRecommended).ThenByDescending(c => c.Score).ThenBy(c => c.ItemId, StringComparer.Ordinal)], Gaps = [.. commonGaps.Distinct()] };
    }

    /// <summary>Accept only an observed physical candidate. The caller then recomputes every view.</summary>
    public static SessionDocument AcceptCandidate(SessionDocument session, string itemId)
    {
        var errors = SessionImporter.Validate(session);
        if (!errors.IsEmpty) throw new ArgumentException(string.Join(" ", errors), nameof(session));
        var candidate = session.OrbCandidates.SingleOrDefault(i => i.Id == itemId)
            ?? throw new ArgumentException("候选物品不存在。", nameof(itemId));
        if (!candidate.Confirmed || candidate.IsPoolOnly) throw new InvalidOperationException("只能接收已确认的实体候选物品。");
        if (!session.InventoryCapacity.HasValue || !Evidence.Reliable(session, session.InventoryCapacitySourceIds))
            throw new InvalidOperationException("请先确认背包容量；不能假定有空位保留旧主手。");
        var current = session.Inventory.SingleOrDefault(item => item.Position == EquipmentPosition.MainHand);
        var dropsPrevious = session.Inventory.Length >= session.InventoryCapacity;
        if (dropsPrevious && current is null) throw new InvalidOperationException("背包已满且当前主手未知，无法明确替换哪件物品。");
        return session with
        {
            Inventory = [.. session.Inventory.Where(item => !dropsPrevious || item.Id != current!.Id).Select(item => item.Position == EquipmentPosition.MainHand ? item with { Position = EquipmentPosition.Carried } : item), candidate with { Position = EquipmentPosition.MainHand }],
            OrbCandidates = []
        };
    }

    internal static Evaluation EvaluateLoadout(SessionDocument session, EquipmentItem main, ImmutableArray<EquipmentItem> items)
    {
        var reasons = new List<string>();
        var gaps = new List<string>();
        var complete = true;
        if (!main.BaseUtility.HasValue || !Evidence.Reliable(session, main.SourceIds))
            return new(null, [], ["主手基础评价未知、来源未确认或存在冲突，无法给出比较分数。"], false);
        var fits = main.CharacterUtilities.Where(v => v.Key == session.Intent.CharacterId && Evidence.Reliable(session, v.SourceIds)).ToArray();
        if (fits.Length == 0) return new(null, [], [$"缺少角色 {session.Intent.CharacterId} 使用 {main.Name} 的适性依据。"], false);
        var score = main.BaseUtility.Value + fits.Sum(v => v.Value);
        reasons.Add($"基础 {F(main.BaseUtility.Value)}，角色 {session.Intent.CharacterId} 适性 {F(fits.Sum(v => v.Value))}。 {Evidence.Label(main.SourceIds.Concat(fits.SelectMany(v => v.SourceIds)).Distinct())}");
        void AddUtility(ImmutableArray<SourcedValue> values, string key, string label)
        {
            if (string.IsNullOrWhiteSpace(key)) { gaps.Add($"{label}未选择，未计该组件。"); return; }
            var known = values.Where(v => v.Key == key && Evidence.Reliable(session, v.SourceIds)).ToArray();
            if (known.Length == 0) { complete = false; gaps.Add($"{main.Name} 缺少 {label} {key} 的评价依据，未知不按已确认无效处理。"); return; }
            var weight = label == "目标对策" && session.Intent.Objective == PlanningObjective.BossCounter || label == "偏好武器" && session.Intent.Objective == PlanningObjective.PreferredWeapon ? 4 : 1;
            var value = known.Sum(v => v.Value) * weight;
            score += value;
            reasons.Add($"{label} {key} +{F(value)}。 {Evidence.Label(known.SelectMany(v => v.SourceIds).Distinct())}");
        }
        AddUtility(main.CounterUtilities, session.Intent.TargetTag, "目标对策");
        AddUtility(main.WeaponUtilities, session.Intent.PreferredWeaponFamily, "偏好武器");
        var active = new List<(EquipmentItem Item, RolledEffect Effect)>();
        foreach (var item in items)
        foreach (var effect in item.Effects)
        {
            if (!item.Confirmed || item.IsPoolOnly || !effect.Confirmed)
            { complete = false; gaps.Add($"{item.Name} / {effect.Name} 未确认实际拥有，不计词条。"); continue; }
            if (!Evidence.Reliable(session, item.SourceIds) || !Evidence.Reliable(session, effect.SourceIds))
            { complete = false; gaps.Add($"{item.Name} / {effect.Name} 来源未确认或有冲突，不计词条。"); continue; }
            if (effect.Scope == ActivationScope.Unknown || effect.Condition == ConditionState.Unknown || effect.Stacking == StackingMode.Unknown || !effect.Utility.HasValue)
            { complete = false; gaps.Add($"{item.Name} / {effect.Name} 的生效位置、条件、叠加或评价未知，不加分。"); continue; }
            if (effect.Condition == ConditionState.NotSatisfied)
            { reasons.Add($"{item.Name} / {effect.Name} 条件未满足，不生效。"); continue; }
            if (!string.IsNullOrEmpty(effect.CharacterId) && effect.CharacterId != session.Intent.CharacterId || !string.IsNullOrEmpty(effect.TargetTag) && effect.TargetTag != session.Intent.TargetTag)
            { reasons.Add($"{item.Name} / {effect.Name} 当前角色或目标不匹配，不生效。"); continue; }
            var applies = effect.Scope switch
            {
                ActivationScope.InHand => item.Position is EquipmentPosition.MainHand or EquipmentPosition.OffHand,
                ActivationScope.Equipped => item.Position is EquipmentPosition.MainHand or EquipmentPosition.OffHand or EquipmentPosition.Equipped,
                ActivationScope.Carried => item.Position is EquipmentPosition.MainHand or EquipmentPosition.OffHand or EquipmentPosition.Equipped or EquipmentPosition.Carried,
                _ => false
            };
            if (!applies) { reasons.Add($"{item.Name} / {effect.Name} 需要 {ScopeText(effect.Scope)}，当前为 {PositionText(item.Position)}，不生效。"); continue; }
            active.Add((item, effect));
        }
        foreach (var group in active.GroupBy(pair => pair.Effect.StackingKey, StringComparer.Ordinal))
        {
            if (group.Select(pair => pair.Effect.Stacking).Distinct().Count() > 1)
            { complete = false; gaps.Add($"词条组 {group.Key} 的叠加声明冲突，整组暂不计分。"); continue; }
            var used = group.First().Effect.Stacking == StackingMode.Unique ? group.OrderByDescending(pair => pair.Effect.Utility).Take(1) : group;
            foreach (var (item, effect) in used)
            {
                score += effect.Utility!.Value;
                reasons.Add($"{item.Name} / {effect.Name} 在 {PositionText(item.Position)} 生效 +{F(effect.Utility.Value)}。 {Evidence.Label(effect.SourceIds)}");
            }
        }
        return new(score, [.. reasons], [.. gaps.Distinct()], complete);
    }

    private static string F(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
    private static string ScopeText(ActivationScope scope) => scope switch { ActivationScope.InHand => "手持", ActivationScope.Equipped => "装备", ActivationScope.Carried => "携带", _ => "未知位置" };
    private static string PositionText(EquipmentPosition position) => position switch { EquipmentPosition.MainHand => "主手", EquipmentPosition.OffHand => "副手持有", EquipmentPosition.Equipped => "装备位", EquipmentPosition.Carried => "背包携带", _ => "未持有" };
}
