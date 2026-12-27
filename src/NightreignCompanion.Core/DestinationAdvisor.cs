using System.Collections.Immutable;

namespace NightreignCompanion.Core;

public enum DestinationNeed { Overall, Recovery, Upgrade, BossCounter, PreferredWeapon }
public sealed record DestinationChoice(string NodeId, string Name, ImmutableArray<string> Reasons);
public sealed record DestinationAdvice
{
    public DestinationChoice? Primary { get; init; }
    public ImmutableArray<DestinationChoice> Alternatives { get; init; } = [];
    public RoutePlan Route { get; init; } = new();
    public ImmutableArray<string> Gaps { get; init; } = [];
    public ImmutableArray<ExcludedNode> Withheld { get; init; } = [];
    public bool HasTimedRoute => Route.Stops.Length > 0;
}

/// <summary>Destination usefulness survives missing timing; unknown evidence never creates a line.</summary>
public static class DestinationAdvisor
{
    public static DestinationAdvice Plan(SessionDocument session, DestinationNeed need = DestinationNeed.Overall)
    {
        var errors = SessionImporter.Validate(session);
        if (!errors.IsEmpty) return new() { Gaps = errors };
        if (!Enum.IsDefined(need)) return new() { Gaps = ["未知目的地需求。"] };
        var current = session.Nodes.First(node => node.Id == session.CurrentNodeId);
        if (!Evidence.Reliable(session, current.SourceIds)) return new() { Gaps = [.. Evidence.Gaps(session), "当前地点和地图身份尚未可靠确认，暂不自动推荐目的地。"] };
        var withheld = new List<ExcludedNode>();
        var choices = new List<(MapNode Node, double Score, bool NeedMatch, ImmutableArray<string> Reasons)>();
        foreach (var node in session.Nodes.Where(node => node.Id != session.CurrentNodeId && node.IsRewardStop))
        {
            var reason = session.CompletedNodeIds.Contains(node.Id) ? "已完成，不重复取奖励。" : session.SkippedNodeIds.Contains(node.Id) ? "玩家已跳过奖励。" : RoutePlanner.FeasibilityReason(session, node);
            if (reason is null && !Evidence.Reliable(session, node.SourceIds)) reason = "节点来源未确认或存在冲突。";
            if (reason is not null) { withheld.Add(new(node.Id, node.Name, reason)); continue; }
            double Known(ImmutableArray<SourcedValue> values, string? key = null) => values.Where(value => (key is null || value.Key == key) && Evidence.Reliable(session, value.SourceIds)).Sum(value => value.Value);
            var broad = Known(node.Rewards);
            var counter = string.IsNullOrWhiteSpace(session.Intent.TargetTag) ? 0 : Math.Max(0, Known(node.CounterUtilities, session.Intent.TargetTag) - RoutePlanner.HeldCoverage(session, session.Intent.TargetTag, true));
            var weapon = string.IsNullOrWhiteSpace(session.Intent.PreferredWeaponFamily) ? 0 : Math.Max(0, Known(node.WeaponUtilities, session.Intent.PreferredWeaponFamily) - RoutePlanner.HeldCoverage(session, session.Intent.PreferredWeaponFamily, false));
            var recovery = node.Tags.Contains("recovery"); var upgrade = node.Tags.Contains("upgrade");
            var details = new List<string>();
            foreach (var rule in session.GuidanceRules.Where(rule => Evidence.Reliable(session, rule.SourceIds) && (string.IsNullOrEmpty(rule.CharacterId) || rule.CharacterId == session.Intent.CharacterId)))
            {
                var applies = rule.Kind switch
                {
                    GuidanceKind.LowHealingStop => session.Player.Flasks.HasValue && session.Player.Flasks < rule.Threshold && node.Tags.Contains(rule.MatchTag),
                    GuidanceKind.MissingCounter => rule.MatchTag == session.Intent.TargetTag && counter > 0 && RoutePlanner.HeldCoverage(session, rule.MatchTag, true) <= 0,
                    GuidanceKind.PreferredFamily => rule.MatchTag == session.Intent.PreferredWeaponFamily && weapon > 0 && RoutePlanner.HeldCoverage(session, rule.MatchTag, false) <= 0,
                    _ => false
                };
                if (!applies) continue;
                if (rule.Kind == GuidanceKind.LowHealingStop) recovery = true;
                broad += rule.UtilityBonus;
                details.Add($"{rule.Explanation} {Evidence.Label(rule.SourceIds)}");
            }
            var needMatch = need switch { DestinationNeed.Recovery => recovery, DestinationNeed.Upgrade => upgrade, DestinationNeed.BossCounter => counter > 0, DestinationNeed.PreferredWeapon => weapon > 0, _ => false };
            if (broad <= 0 && counter <= 0 && weapon <= 0 && !needMatch) { withheld.Add(new(node.Id, node.Name, "没有可支持当前选择的已确认收益或用途，暂不推断奖励。")); continue; }
            var counterWeight = session.Intent.Objective == PlanningObjective.BossCounter ? 4 : 1;
            var weaponWeight = session.Intent.Objective == PlanningObjective.PreferredWeapon ? 4 : 1;
            var score = broad + counter * counterWeight + weapon * weaponWeight;
            if (needMatch) details.Insert(0, "符合本轮明确选择的当前需求，先比较它。 ");
            details.Add(node.HasEncounter ? "当前状态满足已列出的新手战斗条件，不保证打赢。" : "没有声明战斗门槛；不据此推断未记录的战斗。 ");
            details.Add($"使用已确认的规划优先级比较用途，数值不代表掉率或最终伤害。 {Evidence.Label(node.SourceIds)}");
            choices.Add((node, score, needMatch, [.. details]));
        }
        var ranked = choices.OrderByDescending(choice => choice.NeedMatch).ThenByDescending(choice => choice.Score)
            .ThenBy(choice => choice.Node.HasEncounter ? choice.Node.Requirements!.NoviceBurden : 0).ThenBy(choice => choice.Node.Id, StringComparer.Ordinal).ToArray();
        var gaps = Evidence.Gaps(session).ToList();
        if (ranked.Length == 0) return new() { Gaps = [.. gaps, "没有符合当前条件且有明确用途的目的地。"], Withheld = [.. withheld] };
        var unknownTiming = !session.TimeBudgetSeconds.HasValue || !session.ReserveSeconds.HasValue || ranked.Any(choice => !choice.Node.ClearanceSeconds.HasValue)
            || session.Edges.Any(edge => !edge.Confirmed || !edge.TravelSeconds.HasValue || !Evidence.Reliable(session, edge.SourceIds));
        var route = unknownTiming ? new RoutePlan() : RoutePlanner.Plan(session);
        if (route.Stops.Length > 0 && !ranked.Any(choice => choice.Node.Id == route.Stops[0].NodeId)) route = new();
        if (need != DestinationNeed.Overall && route.Stops.Length > 0 && !ranked.First(choice => choice.Node.Id == route.Stops[0].NodeId).NeedMatch && ranked.Any(choice => choice.NeedMatch))
            route = new();
        if (route.Stops.IsEmpty) gaps.Add("连接或行程条件不足，只给目的地选择；不绘制路线、不估计到达时间，也不声明最优路线。");
        else gaps.AddRange(route.Gaps);
        var primaryId = route.Stops.IsEmpty ? ranked[0].Node.Id : route.Stops[0].NodeId;
        DestinationChoice Choice((MapNode Node, double Score, bool NeedMatch, ImmutableArray<string> Reasons) choice) => new(choice.Node.Id, choice.Node.Name, choice.Reasons);
        return new()
        {
            Primary = Choice(ranked.First(choice => choice.Node.Id == primaryId)), Alternatives = [.. ranked.Where(choice => choice.Node.Id != primaryId).Take(2).Select(Choice)],
            Route = route, Gaps = [.. gaps.Distinct()], Withheld = [.. withheld]
        };
    }
}
