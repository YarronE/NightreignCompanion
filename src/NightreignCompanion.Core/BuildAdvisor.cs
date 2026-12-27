using System.Collections.Immutable;

namespace NightreignCompanion.Core;

public enum BuildAction { UseAsMain, UseAsOffHand, KeepForEffect, OfferToTeammate, KeepCurrent, Unresolved }
public sealed record NativeItemIdentity(string NativeId, string Table, int PhysicalRow, string SourceFingerprint);
public sealed record RelicContext
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public bool Confirmed { get; init; }
    public bool IsPoolOnly { get; init; }
    public ImmutableArray<RolledEffect> Effects { get; init; } = [];
    public ImmutableArray<string> SourceIds { get; init; } = [];
}
public sealed record BuildRule
{
    public string Id { get; init; } = "";
    public string CharacterId { get; init; } = "";
    public string TargetTag { get; init; } = "";
    public string MainFamily { get; init; } = "";
    public string OffHandFamily { get; init; } = "";
    public ImmutableArray<string> RequiredActiveEffectKeys { get; init; } = [];
    public ConditionState Condition { get; init; }
    public double? Utility { get; init; }
    public string Tactic { get; init; } = "";
    public ImmutableArray<string> SourceIds { get; init; } = [];
}
public sealed record TeammateBuildContext
{
    public string Id { get; init; } = "";
    public bool Confirmed { get; init; }
    public PlayerIntent Intent { get; init; } = new();
    public ImmutableArray<EquipmentItem> Inventory { get; init; } = [];
    public int? InventoryCapacity { get; init; }
    public ImmutableArray<string> CapacitySourceIds { get; init; } = [];
    public bool RelicsConfirmed { get; init; }
    public ImmutableArray<RelicContext> Relics { get; init; } = [];
    public ImmutableArray<string> SourceIds { get; init; } = [];
}
public sealed record BuildContext
{
    public bool RelicsConfirmed { get; init; }
    public ImmutableArray<string> RelicConfirmationSourceIds { get; init; } = [];
    public ImmutableArray<RelicContext> Relics { get; init; } = [];
    public ImmutableArray<BuildRule> Rules { get; init; } = [];
    public ImmutableArray<TeammateBuildContext> Teammates { get; init; } = [];
    public ImmutableDictionary<string, NativeItemIdentity> CatalogIdentities { get; init; } = ImmutableDictionary<string, NativeItemIdentity>.Empty;
    public ImmutableDictionary<string, AcquisitionContext> Acquisition { get; init; } = ImmutableDictionary<string, AcquisitionContext>.Empty;
    public string? DiscardItemId { get; init; }
}
public sealed record BuildSuggestion
{
    public string CandidateId { get; init; } = "";
    public BuildAction Action { get; init; }
    public EquipmentPosition Position { get; init; }
    public string? DiscardItemId { get; init; }
    public string? TeammateId { get; init; }
    public CandidateOrigin Origin { get; init; }
    public bool? Affordable { get; init; }
    public double? Score { get; init; }
    public double? CurrentScore { get; init; }
    public string Tactic { get; init; } = "";
    public ImmutableArray<string> Reasons { get; init; } = [];
    public ImmutableArray<string> Gaps { get; init; } = [];
    public ImmutableArray<string> SourceIds { get; init; } = [];
}
public sealed record BuildAdvice(ImmutableArray<BuildSuggestion> Suggestions, ImmutableArray<string> Gaps);

public static class BuildAdvisor
{
    public static ImmutableArray<string> ValidateContext(SessionDocument session, BuildContext context)
    {
        var errors = new List<string>();
        if (context is null || context.Relics.IsDefault || context.Rules.IsDefault || context.Teammates.IsDefault || context.CatalogIdentities is null || context.Acquisition is null) return ["构筑上下文或列表不可为空。"];
        if (context.Relics.Length > 64 || context.Rules.Length > 256 || context.Teammates.Length > 8) return ["构筑上下文超出软件集合上限。"];
        bool Refs(ImmutableArray<string> refs) => !refs.IsDefaultOrEmpty && refs.All(session.Sources.ContainsKey);
        void Relic(RelicContext relic)
        {
            if (relic is null || string.IsNullOrWhiteSpace(relic.Id) || string.IsNullOrWhiteSpace(relic.Name) || !Refs(relic.SourceIds) || relic.Effects.IsDefault) { errors.Add("遗物身份或来源无效。"); return; }
            foreach (var effect in relic.Effects)
                if (effect is null || string.IsNullOrWhiteSpace(effect.Id) || string.IsNullOrWhiteSpace(effect.Name) || effect.CharacterId is null || effect.TargetTag is null || !Refs(effect.SourceIds) || !Enum.IsDefined(effect.Scope) || !Enum.IsDefined(effect.Condition) || !Enum.IsDefined(effect.Stacking) || effect.Stacking != StackingMode.Unknown && string.IsNullOrWhiteSpace(effect.StackingKey) || effect.Utility is { } value && (!double.IsFinite(value) || value is < 0 or > 1_000_000)) errors.Add("遗物实际词条字段或来源无效。");
            if (relic.Effects.Select(effect => effect?.Id).Distinct().Count() != relic.Effects.Length) errors.Add("遗物词条实体 ID 重复。");
        }
        if (context.RelicsConfirmed && !Refs(context.RelicConfirmationSourceIds)) errors.Add("遗物完整性确认缺少来源。");
        foreach (var relic in context.Relics) Relic(relic);
        if (context.Relics.Select(relic => relic?.Id).Distinct().Count() != context.Relics.Length || context.Relics.Any(relic => relic is not null && session.Inventory.Concat(session.OrbCandidates).Any(item => item.Id == relic.Id))) errors.Add("遗物实体 ID 重复或与武器实体冲突。");
        foreach (var rule in context.Rules)
            if (rule is null || string.IsNullOrWhiteSpace(rule.Id) || rule.CharacterId is null || rule.TargetTag is null || rule.MainFamily is null || rule.OffHandFamily is null || rule.RequiredActiveEffectKeys.IsDefault || rule.RequiredActiveEffectKeys.Any(string.IsNullOrWhiteSpace) || !Enum.IsDefined(rule.Condition) || rule.Utility is { } value && (!double.IsFinite(value) || value is < 0 or > 1_000_000) || !Refs(rule.SourceIds)) errors.Add("构筑规则字段或来源无效。");
        if (context.Rules.Select(rule => rule?.Id).Distinct().Count() != context.Rules.Length) errors.Add("构筑规则 ID 重复。");
        foreach (var (physicalId, identity) in context.CatalogIdentities)
            if (!session.Inventory.Concat(session.OrbCandidates).Any(item => item.Id == physicalId) || identity is null || string.IsNullOrWhiteSpace(identity.NativeId) || string.IsNullOrWhiteSpace(identity.Table) || identity.PhysicalRow < 0 || string.IsNullOrWhiteSpace(identity.SourceFingerprint)) errors.Add("原生记录映射必须绑定当前实体和明确物理行。");
        foreach (var (physicalId, acquisition) in context.Acquisition)
            if (!session.Inventory.Concat(session.OrbCandidates).Any(item => item.Id == physicalId) || acquisition is null || !Enum.IsDefined(acquisition.Origin) || acquisition.Price is < 0 or > 1_000_000_000_000 || acquisition.AvailableCurrency is < 0 or > 1_000_000_000_000 || acquisition.FinancialSourceIds.IsDefault) errors.Add("获取上下文的实体、场景或货币字段无效。");
        foreach (var member in context.Teammates)
        {
            if (member is null || string.IsNullOrWhiteSpace(member.Id) || member.Intent is null || member.Inventory.IsDefault || member.Relics.IsDefault || !Refs(member.SourceIds)) { errors.Add("队友上下文无效。"); continue; }
            foreach (var relic in member.Relics) Relic(relic);
            var memberSession = session with { Intent = member.Intent, Inventory = member.Inventory, InventoryCapacity = member.InventoryCapacity, InventoryCapacitySourceIds = member.CapacitySourceIds, OrbCandidates = [] };
            if (!SessionImporter.Validate(memberSession).IsEmpty) errors.Add($"队友 {member.Id} 的实际背包/角色/容量无效。");
        }
        if (context.Teammates.Select(member => member?.Id).Distinct().Count() != context.Teammates.Length) errors.Add("队友身份重复。");
        return [.. errors];
    }
    private static ImmutableArray<EquipmentItem> RelicItems(ImmutableArray<RelicContext> relics) => [.. relics.Select(relic => new EquipmentItem { Id = relic.Id, Name = relic.Name, WeaponFamily = "relic-context", Confirmed = relic.Confirmed, IsPoolOnly = relic.IsPoolOnly, Position = EquipmentPosition.Equipped, Effects = relic.Effects, SourceIds = relic.SourceIds })];
    private sealed record RulesEvaluation(double Utility, bool Complete, string Tactic, ImmutableArray<string> Reasons);
    private static RulesEvaluation Rules(SessionDocument session, BuildContext context, ImmutableArray<EquipmentItem> loadout)
    {
        var main = loadout.FirstOrDefault(item => item.Position == EquipmentPosition.MainHand); var off = loadout.FirstOrDefault(item => item.Position == EquipmentPosition.OffHand);
        var keys = loadout.Where(item => item.Confirmed && !item.IsPoolOnly && Evidence.Reliable(session, item.SourceIds))
            .SelectMany(item => item.Effects.Where(effect => effect.Confirmed && effect.Condition == ConditionState.Satisfied && effect.Stacking != StackingMode.Unknown && Evidence.Reliable(session, effect.SourceIds)
                && (string.IsNullOrEmpty(effect.CharacterId) || effect.CharacterId == session.Intent.CharacterId)
                && (string.IsNullOrEmpty(effect.TargetTag) || effect.TargetTag == session.Intent.TargetTag)
                && (effect.Scope switch
                {
                    ActivationScope.Carried => item.Position is EquipmentPosition.MainHand or EquipmentPosition.OffHand or EquipmentPosition.Equipped or EquipmentPosition.Carried,
                    ActivationScope.Equipped => item.Position is EquipmentPosition.MainHand or EquipmentPosition.OffHand or EquipmentPosition.Equipped,
                    ActivationScope.InHand => item.Position is EquipmentPosition.MainHand or EquipmentPosition.OffHand,
                    _ => false
                }))).Select(effect => effect.StackingKey).ToHashSet(StringComparer.Ordinal);
        var reasons = new List<string>(); var utility = 0d; var complete = true; var tactic = "";
        foreach (var rule in context.Rules.Where(rule => (string.IsNullOrEmpty(rule.CharacterId) || rule.CharacterId == session.Intent.CharacterId) && (string.IsNullOrEmpty(rule.TargetTag) || rule.TargetTag == session.Intent.TargetTag)
            && (string.IsNullOrEmpty(rule.MainFamily) || main?.WeaponFamily == rule.MainFamily) && (string.IsNullOrEmpty(rule.OffHandFamily) || off?.WeaponFamily == rule.OffHandFamily) && rule.RequiredActiveEffectKeys.All(keys.Contains)))
        {
            if (!Evidence.Reliable(session, rule.SourceIds) || rule.Condition != ConditionState.Satisfied || !rule.Utility.HasValue) { complete = false; reasons.Add($"规则 {rule.Id} 的来源、操作条件或评价未确认。"); continue; }
            utility += rule.Utility.Value; reasons.Add($"规则 {rule.Id} 使用已声明规划值 +{rule.Utility.Value:0.##}。 {Evidence.Label(rule.SourceIds)}");
            if (!string.IsNullOrWhiteSpace(rule.Tactic)) tactic = rule.Tactic + " " + Evidence.Label(rule.SourceIds);
        }
        return new(utility, complete, tactic, [.. reasons]);
    }

    public static BuildAdvice Evaluate(SessionDocument session, BuildContext? context = null)
    {
        context ??= new();
        var errors = SessionImporter.Validate(session).AddRange(ValidateContext(session, context));
        if (!errors.IsEmpty) return new([], errors);
        var gaps = Evidence.Gaps(session).ToList();
        var relicsKnown = context.RelicsConfirmed && Evidence.Reliable(session, context.RelicConfirmationSourceIds) && context.Relics.All(relic => relic.Confirmed && !relic.IsPoolOnly && Evidence.Reliable(session, relic.SourceIds));
        if (!relicsKnown) gaps.Add("遗物上下文尚未完整确认，依赖完整构筑的替换结论保持待确认。");
        var current = session.Inventory.FirstOrDefault(item => item.Position == EquipmentPosition.MainHand);
        if (current is null) return new([], [.. gaps, "当前主手未确认，无法比较完整构筑。"]);
        var relicItems = RelicItems(context.Relics);
        var baseline = EquipmentAdvisor.EvaluateLoadout(session, current, session.Inventory.AddRange(relicItems));
        var baselineRules = Rules(session, context, session.Inventory.AddRange(relicItems));
        var suggestions = new List<BuildSuggestion>();
        foreach (var candidate in session.OrbCandidates)
        foreach (var position in new[] { EquipmentPosition.MainHand, EquipmentPosition.OffHand, EquipmentPosition.Carried })
        {
            var itemGaps = new List<string>(); var reasons = new List<string>();
            if (!candidate.Confirmed || candidate.IsPoolOnly || !Evidence.Reliable(session, candidate.SourceIds))
            {
                suggestions.Add(new() { CandidateId = candidate.Id, Action = BuildAction.Unresolved, Position = position, Gaps = ["候选未确认实际实体或仍是候选池，不形成实际构筑比较。"] });
                continue;
            }
            var knownCapacity = session.InventoryCapacity.HasValue && Evidence.Reliable(session, session.InventoryCapacitySourceIds);
            var inventory = session.Inventory.Where(item => item.Id != context.DiscardItemId).ToImmutableArray();
            var discardValid = context.DiscardItemId is null || session.Inventory.Any(item => item.Id == context.DiscardItemId);
            var fits = knownCapacity && inventory.Length < session.InventoryCapacity && discardValid;
            if (!fits) itemGaps.Add("容量或丢弃选择未确认；满背包必须明确指定实际丢弃实体。");
            if (position is EquipmentPosition.MainHand or EquipmentPosition.OffHand) inventory = [.. inventory.Select(item => item.Position == position ? item with { Position = EquipmentPosition.Carried } : item)];
            inventory = inventory.Add(candidate with { Position = position });
            var proposedMain = inventory.FirstOrDefault(item => item.Position == EquipmentPosition.MainHand);
            if (proposedMain is null) { itemGaps.Add("此方案移除了唯一主手且没有替代主手。"); suggestions.Add(new() { CandidateId = candidate.Id, Action = BuildAction.Unresolved, Position = position, Gaps = [.. itemGaps] }); continue; }
            var loadout = inventory.AddRange(relicItems);
            var evaluation = EquipmentAdvisor.EvaluateLoadout(session, proposedMain, loadout);
            var rules = Rules(session, context, loadout);
            var tactic = rules.Tactic;
            if (string.IsNullOrWhiteSpace(tactic))
            {
                var supported = proposedMain.Tactics.FirstOrDefault(t => (t.CharacterId == session.Intent.CharacterId || t.CharacterId == "*") && t.Condition == ConditionState.Satisfied && Evidence.Reliable(session, t.SourceIds));
                if (supported is not null) tactic = supported.Text + " 条件：" + supported.Conditions + " " + Evidence.Label(supported.SourceIds);
            }
            if (string.IsNullOrWhiteSpace(tactic)) itemGaps.Add("没有条件已满足且来源明确的当前打法。");
            var actual = candidate.Confirmed && !candidate.IsPoolOnly && Evidence.Reliable(session, candidate.SourceIds);
            if (!actual) itemGaps.Add("候选未确认实际实体或仍是候选池，不能推荐获取。");
            itemGaps.AddRange(evaluation.Gaps); itemGaps.AddRange(baseline.Gaps);
            context.Acquisition.TryGetValue(candidate.Id, out var acquisition);
            var origin = candidate.Origin ?? acquisition?.Origin ?? CandidateOrigin.Manual;
            var originMatches = !candidate.Origin.HasValue || acquisition is null || candidate.Origin == acquisition.Origin;
            if (!originMatches) itemGaps.Add("候选已记录场景与比较上下文冲突，不能按另一来源获取。");
            bool? affordable = null;
            if (origin == CandidateOrigin.Shop)
            {
                if (acquisition is null || !acquisition.Price.HasValue || !acquisition.AvailableCurrency.HasValue) itemGaps.Add("商店价格或货币未知，比较方案不代表买得起或已购买。");
                else if (acquisition.FinancialSourceIds.IsDefaultOrEmpty || !Evidence.Reliable(session, acquisition.FinancialSourceIds)) itemGaps.Add("价格/货币来源未确认，不判断可购买性。");
                else { affordable = acquisition.AvailableCurrency >= acquisition.Price; if (affordable == false) itemGaps.Add("已知货币不足；即使方案有用也不能据此确认购买。"); }
            }
            var complete = actual && fits && relicsKnown && originMatches && baseline.IsComplete && evaluation.IsComplete && baselineRules.Complete && rules.Complete && !string.IsNullOrWhiteSpace(tactic);
            var score = evaluation.Score + rules.Utility; var oldScore = baseline.Score + baselineRules.Utility;
            var improves = score.HasValue && oldScore.HasValue && score > oldScore;
            var action = !complete ? BuildAction.Unresolved : !improves ? BuildAction.KeepCurrent : position switch { EquipmentPosition.MainHand => BuildAction.UseAsMain, EquipmentPosition.OffHand => BuildAction.UseAsOffHand, _ => BuildAction.KeepForEffect };
            reasons.AddRange(evaluation.Reasons); reasons.AddRange(rules.Reasons);
            if (action == BuildAction.KeepForEffect) reasons.Insert(0, "在已确认携带生效规则下保留当前主手；没有把手持限定词条算作背包被动。");
            reasons.Add("仅比较已声明规划组件；没有计算最终 DPS，也没有自动获取或购买。 ");
            suggestions.Add(new() { CandidateId = candidate.Id, Action = action, Position = position, DiscardItemId = context.DiscardItemId, Origin = origin, Affordable = affordable, Score = score, CurrentScore = oldScore, Tactic = tactic, Reasons = [.. reasons], Gaps = [.. itemGaps.Distinct()], SourceIds = candidate.SourceIds });
        }
        foreach (var teammate in context.Teammates.Where(member => member.Confirmed && member.RelicsConfirmed && Evidence.Reliable(session, member.SourceIds)))
        {
            var memberSession = session with { Intent = teammate.Intent, Inventory = teammate.Inventory, InventoryCapacity = teammate.InventoryCapacity, InventoryCapacitySourceIds = teammate.CapacitySourceIds };
            var candidateIds = memberSession.OrbCandidates.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
            // Origin belongs to the shared candidate. Wallet, discard and physical item
            // mappings belong to the owner and cannot establish a teammate's purchase state.
            var memberAcquisition = context.Acquisition.Where(pair => candidateIds.Contains(pair.Key))
                .ToImmutableDictionary(pair => pair.Key, pair => new AcquisitionContext { Origin = pair.Value.Origin });
            var memberContext = context with
            {
                Teammates = [], RelicsConfirmed = teammate.RelicsConfirmed, Relics = teammate.Relics, RelicConfirmationSourceIds = teammate.SourceIds,
                CatalogIdentities = ImmutableDictionary<string, NativeItemIdentity>.Empty, Acquisition = memberAcquisition, DiscardItemId = null
            };
            var advice = Evaluate(memberSession, memberContext);
            foreach (var suggestion in advice.Suggestions.Where(suggestion => suggestion.Action is BuildAction.UseAsMain or BuildAction.UseAsOffHand or BuildAction.KeepForEffect))
                suggestions.Add(suggestion with { Action = BuildAction.OfferToTeammate, TeammateId = teammate.Id, Reasons = suggestion.Reasons.Add("仅因已提供该队友实际构筑才建议交给队友；未自动转移所有权。") });
        }
        return new([.. suggestions.OrderBy(suggestion => suggestion.CandidateId, StringComparer.Ordinal).ThenBy(suggestion => suggestion.Position).ThenBy(suggestion => suggestion.TeammateId, StringComparer.Ordinal)], [.. gaps.Distinct()]);
    }
}
