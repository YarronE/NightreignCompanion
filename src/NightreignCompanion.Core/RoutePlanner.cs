using System.Collections.Immutable;
using System.Globalization;

namespace NightreignCompanion.Core;

/// <summary>Three reward stops, supplied directed connections, fixed current readiness.</summary>
public static class RoutePlanner
{
    internal static string? FeasibilityReason(SessionDocument session, MapNode node) => ExclusionReason(session, node);
    private sealed record Leg(MapNode Destination, ImmutableArray<string> Path, double Seconds, double Burden);
    private sealed record SearchState(ImmutableArray<MapNode> Stops, ImmutableArray<string> Path, ImmutableArray<double> Arrivals, double Seconds, double Burden);
    private sealed record ScoreBreakdown(double Score, double Broad, double Counter, double Weapon, ImmutableArray<string> Rules);

    public static RoutePlan Plan(SessionDocument session)
    {
        var validation = SessionImporter.Validate(session);
        if (!validation.IsEmpty) return new() { Gaps = validation, Reasons = ["输入无效，请修正后重新计算。"] };
        var current = session.Nodes.First(node => node.Id == session.CurrentNodeId);
        if (!Evidence.Reliable(session, current.SourceIds)) return new() { Gaps = [.. Evidence.Gaps(session), "当前位置及地图身份尚未可靠确认，不能生成连接路线或预计时间。"] };
        var gaps = Evidence.Gaps(session).ToList();
        var exclusions = new List<ExcludedNode>();
        var nodes = session.Nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);
        var usable = new HashSet<string>(StringComparer.Ordinal) { session.CurrentNodeId };

        foreach (var node in session.Nodes.Where(n => n.Id != session.CurrentNodeId))
        {
            if (session.CompletedNodeIds.Contains(node.Id) && node.Day == session.Day && Evidence.Reliable(session, node.SourceIds))
            {
                nodes[node.Id] = node with { IsRewardStop = false, HasEncounter = false, Requirements = null, ClearanceSeconds = 0, Rewards = [], CounterUtilities = [], WeaponUtilities = [] };
                usable.Add(node.Id);
                exclusions.Add(new(node.Id, node.Name, "已完成，只按确认连接通行，不再计奖励或清理耗时。"));
                continue;
            }
            var reason = ExclusionReason(session, node);
            if (reason is null && !node.ClearanceSeconds.HasValue) reason = "清理或互动耗时未知，无法纳入限时路线。";
            if (reason is null && !Evidence.Reliable(session, node.SourceIds)) reason = "节点来源尚未确认或存在冲突，暂不纳入路线。";
            if (reason is not null)
            {
                exclusions.Add(new(node.Id, node.Name, reason));
            }
            else
            {
                usable.Add(node.Id);
                if (session.SkippedNodeIds.Contains(node.Id))
                {
                    nodes[node.Id] = node with { IsRewardStop = false, Rewards = [], CounterUtilities = [], WeaponUtilities = [] };
                    exclusions.Add(new(node.Id, node.Name, "已跳过奖励；只有仍满足战斗条件时才允许按连接通行，并计入清理耗时。"));
                }
            }
        }
        foreach (var edge in session.Edges)
            if (!edge.Confirmed || !edge.TravelSeconds.HasValue || !Evidence.Reliable(session, edge.SourceIds))
                gaps.Add($"连接 {edge.From} → {edge.To} 的确认、耗时或来源不完整，未用于路线。");
        if (!session.TimeBudgetSeconds.HasValue || !session.ReserveSeconds.HasValue)
        {
            foreach (var node in nodes.Values.Where(n => n.Id != session.CurrentNodeId && usable.Contains(n.Id) && n.IsRewardStop))
                exclusions.Add(new(node.Id, node.Name, "当前条件可供比较，但剩余时间或安全预留未知，未生成连线路线。"));
            return new() { Alternatives = [.. exclusions], Gaps = [.. gaps, "剩余时间和安全预留必须明确；未知不按零处理。"], Reasons = ["先确认剩余时间，再规划最多三个目的地。"] };
        }

        var edges = session.Edges.Where(e => e.Confirmed && e.TravelSeconds.HasValue && Evidence.Reliable(session, e.SourceIds))
            .GroupBy(e => e.From).ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.Ordinal);
        var available = session.TimeBudgetSeconds.Value - session.ReserveSeconds.Value;
        var initial = new SearchState([], [session.CurrentNodeId], [], 0, 0);
        var best = initial;
        var bestScore = Score(session, best.Stops).Score;
        var reachable = new HashSet<string>(StringComparer.Ordinal);
        var explored = 0;
        var searchLimited = false;

        void Search(SearchState state)
        {
            if (++explored > 100_000) { searchLimited = true; return; }
            if (state.Stops.Length == 3) return;
            foreach (var leg in NextLegs(state, nodes, edges, usable, available - state.Seconds))
            {
                reachable.Add(leg.Destination.Id);
                var next = new SearchState(state.Stops.Add(leg.Destination), state.Path.AddRange(leg.Path.Skip(1)), state.Arrivals.Add(state.Seconds + leg.Seconds), state.Seconds + leg.Seconds, state.Burden + leg.Burden);
                var score = Score(session, next.Stops).Score;
                if (score > bestScore + 0.000001 || Math.Abs(score - bestScore) <= 0.000001 && BetterTie(next, best))
                { best = next; bestScore = score; }
                Search(next);
                if (searchLimited) return;
            }
        }
        Search(initial);
        if (searchLimited) gaps.Add("到达原型搜索上限；结果为已找到的可行方案，不声明全局最优。");
        foreach (var node in nodes.Values.Where(n => n.IsRewardStop && n.Id != session.CurrentNodeId && usable.Contains(n.Id)))
            if (!reachable.Contains(node.Id)) exclusions.Add(new(node.Id, node.Name, "没有已确认且可在预算内通过的连接；不能跨越未通过的新手条件。"));
            else if (best.Stops.All(stop => stop.Id != node.Id)) exclusions.Add(new(node.Id, node.Name, "可作为备选；当前三站范围和时间预算下，组合收益较低。"));

        var stops = ImmutableArray.CreateBuilder<RouteStop>();
        for (var index = 0; index < best.Stops.Length; index++)
        {
            var node = best.Stops[index];
            var before = Score(session, best.Stops.Take(index));
            var after = Score(session, best.Stops.Take(index + 1));
            var stopSources = node.SourceIds.Concat(node.Requirements?.SourceIds ?? [])
                .Concat(node.Rewards.Concat(node.CounterUtilities).Concat(node.WeaponUtilities).Where(v => Evidence.Reliable(session, v.SourceIds)).SelectMany(v => v.SourceIds)).Distinct();
            var details = new List<string>
            {
                $"通用价值 +{F(after.Broad - before.Broad)}；目标对策 +{F(after.Counter - before.Counter)}；偏好武器 +{F(after.Weapon - before.Weapon)}。",
                node.HasEncounter ? $"当前已确认状态满足该点列出的最低条件；新手负担 {F(node.Requirements!.NoviceBurden!.Value)}。不保证打赢。" : "该点没有声明战斗门槛，按已确认的互动耗时计入。",
                $"累计耗时 {F(best.Arrivals[index])} 秒，另留 {F(session.ReserveSeconds.Value)} 秒。 {Evidence.Label(stopSources)}"
            };
            details.AddRange(after.Rules.Except(before.Rules));
            stops.Add(new(node.Id, node.Name, best.Arrivals[index], after.Score - before.Score, [.. details]));
        }
        var drawable = best.Stops.Length > 0 && best.Path.All(id => nodes[id].Position is not null);
        if (best.Stops.Length > 0 && !drawable) gaps.Add("路径节点缺少已确认坐标，只显示目的地与连接依据，不绘制路线。 ");
        if (session.Nodes.Any(n => n.Rewards.Concat(n.CounterUtilities).Concat(n.WeaponUtilities).Any(v => !Evidence.Reliable(session, v.SourceIds)))) gaps.Add("部分奖励组件来源未确认或存在冲突，未计入分数。");
        var weights = Weights(session.Intent.Objective);
        return new()
        {
            Stops = stops.ToImmutable(), PathNodeIds = drawable ? best.Path : [], HasDrawablePath = drawable,
            TotalSeconds = best.Seconds + (best.Stops.Length > 0 ? session.ReserveSeconds.Value : 0), Score = bestScore,
            Reasons = [best.Stops.Length > 0 ? "只使用当前状态能满足已知条件的连接，最多规划三个奖励点。" : "目前没有可推荐的限时路线，请查看缺口与备选说明。",
                $"分数权重：通用价值 ×{F(weights.Broad)}、目标对策 ×{F(weights.Counter)}、偏好武器 ×{F(weights.Weapon)}。分数是规划单位，不是掉率或伤害。",
                "同一目标对策与武器偏好取覆盖增量，重复奖励减分；沿途未获得的物品不会提高后续战斗能力。"],
            Gaps = [.. gaps.Distinct()], Alternatives = [.. exclusions]
        };
    }

    private static bool BetterTie(SearchState candidate, SearchState old) => candidate.Burden < old.Burden - 0.000001 || Math.Abs(candidate.Burden - old.Burden) <= 0.000001 && (candidate.Seconds < old.Seconds - 0.000001 || Math.Abs(candidate.Seconds - old.Seconds) <= 0.000001 && string.CompareOrdinal(string.Join("/", candidate.Path), string.Join("/", old.Path)) < 0);

    private static IEnumerable<Leg> NextLegs(SearchState state, Dictionary<string, MapNode> nodes, Dictionary<string, MapEdge[]> edges, HashSet<string> usable, double remaining)
    {
        var origin = state.Path[^1];
        var forbidden = state.Path.ToHashSet(StringComparer.Ordinal);
        var distance = new Dictionary<string, (double Time, double Burden, ImmutableArray<string> Path)>(StringComparer.Ordinal) { [origin] = (0, 0, [origin]) };
        var queue = new PriorityQueue<string, (double, double, string)>();
        queue.Enqueue(origin, (0, 0, origin));
        var settled = new HashSet<string>(StringComparer.Ordinal);
        while (queue.TryDequeue(out var id, out _))
        {
            if (!settled.Add(id)) continue;
            var current = distance[id];
            if (id != origin && nodes[id].IsRewardStop) { yield return new(nodes[id], current.Path, current.Time, current.Burden); continue; }
            if (!edges.TryGetValue(id, out var outgoing)) continue;
            foreach (var edge in outgoing.OrderBy(e => e.To, StringComparer.Ordinal))
            {
                if (!usable.Contains(edge.To) || forbidden.Contains(edge.To) || settled.Contains(edge.To)) continue;
                var node = nodes[edge.To];
                var time = current.Time + edge.TravelSeconds!.Value + node.ClearanceSeconds!.Value;
                var burden = current.Burden + (node.HasEncounter ? node.Requirements!.NoviceBurden!.Value : 0);
                if (time > remaining + 0.000001) continue;
                if (distance.TryGetValue(edge.To, out var old) && (old.Time < time - 0.000001 || Math.Abs(old.Time - time) <= 0.000001 && old.Burden <= burden)) continue;
                distance[edge.To] = (time, burden, current.Path.Add(edge.To));
                queue.Enqueue(edge.To, (time, burden, edge.To));
            }
        }
    }

    private static string? ExclusionReason(SessionDocument session, MapNode node)
    {
        if (node.Day != session.Day) return "不在当前日数。";
        foreach (var rule in session.GuidanceRules.Where(r => r.Kind == GuidanceKind.EncounterAvoidance && MatchesCharacter(session, r) && node.HasEncounter && node.Tags.Contains(r.MatchTag) && Evidence.Reliable(session, r.SourceIds)))
            return $"新手指导排除：{rule.Explanation} {Evidence.Label(rule.SourceIds)}";
        if (!node.HasEncounter) return null;
        var req = node.Requirements;
        if (req is null || !req.MinimumLevel.HasValue || !req.MinimumUpgrade.HasValue || !req.MinimumFlasks.HasValue || !req.NoviceBurden.HasValue || !req.ExpertOnly.HasValue)
            return "战斗最低等级、强化、治疗、新手负担或高手限制未知，暂不推荐。";
        if (!Evidence.Reliable(session, req.SourceIds)) return "战斗条件的来源未确认或存在冲突，暂不推荐。";
        if (req.ExpertOnly.Value) return "高手路线变体，不纳入新手路线。";
        var player = session.Player;
        if (!player.Level.HasValue || !player.Upgrade.HasValue || !player.Flasks.HasValue || !player.MaxNoviceBurden.HasValue) return "玩家等级、强化、治疗或可承受负担未确认。";
        if (player.Level < req.MinimumLevel) return $"等级不足：当前 {player.Level}，该点建议至少 {req.MinimumLevel}。";
        if (player.Upgrade < req.MinimumUpgrade) return $"武器强化不足：当前 {player.Upgrade}，该点建议至少 {req.MinimumUpgrade}。";
        if (player.Flasks < req.MinimumFlasks) return $"治疗不足：当前 {player.Flasks}，该点建议至少 {req.MinimumFlasks}。";
        if (player.MaxNoviceBurden < req.NoviceBurden) return $"新手战斗负担超出当前确认范围：{F(req.NoviceBurden.Value)} > {F(player.MaxNoviceBurden.Value)}。";
        foreach (var tag in req.RequiredCounterTags)
            if (HeldCoverage(session, tag, counter: true) <= 0) return $"缺少当前已持有且可用的伤害/对策条件：{tag}；等级达标仍暂不推荐。";
        return null;
    }

    private static ScoreBreakdown Score(SessionDocument session, IEnumerable<MapNode> stops)
    {
        var list = stops.ToArray();
        double Known(ImmutableArray<SourcedValue> values, string? key = null) => values.Where(v => (key is null || v.Key == key) && Evidence.Reliable(session, v.SourceIds)).Sum(v => v.Value);
        var broad = list.Sum(n => Known(n.Rewards));
        var counter = string.IsNullOrWhiteSpace(session.Intent.TargetTag) ? 0 : Math.Max(0, list.Select(n => Known(n.CounterUtilities, session.Intent.TargetTag)).DefaultIfEmpty(0).Max() - HeldCoverage(session, session.Intent.TargetTag, true));
        var weapon = string.IsNullOrWhiteSpace(session.Intent.PreferredWeaponFamily) ? 0 : Math.Max(0, list.Select(n => Known(n.WeaponUtilities, session.Intent.PreferredWeaponFamily)).DefaultIfEmpty(0).Max() - HeldCoverage(session, session.Intent.PreferredWeaponFamily, false));
        var rules = new List<string>();
        foreach (var rule in session.GuidanceRules.Where(r => MatchesCharacter(session, r) && Evidence.Reliable(session, r.SourceIds)))
        {
            var applies = rule.Kind switch
            {
                GuidanceKind.LowHealingStop => session.Player.Flasks.HasValue && session.Player.Flasks < rule.Threshold && list.Any(n => n.Tags.Contains(rule.MatchTag)),
                GuidanceKind.MissingCounter => session.Intent.TargetTag == rule.MatchTag && HeldCoverage(session, rule.MatchTag, true) <= 0 && list.Any(n => Known(n.CounterUtilities, rule.MatchTag) > 0),
                GuidanceKind.PreferredFamily => session.Intent.PreferredWeaponFamily == rule.MatchTag && HeldCoverage(session, rule.MatchTag, false) <= 0 && list.Any(n => Known(n.WeaponUtilities, rule.MatchTag) > 0),
                _ => false
            };
            if (!applies) continue;
            broad += rule.UtilityBonus;
            rules.Add($"指导规则 {rule.Id} +{F(rule.UtilityBonus)}：{rule.Explanation} {Evidence.Label(rule.SourceIds)}");
        }
        var weights = Weights(session.Intent.Objective);
        return new(broad * weights.Broad + counter * weights.Counter + weapon * weights.Weapon, broad, counter, weapon, [.. rules]);
    }

    private static bool MatchesCharacter(SessionDocument session, GuidanceRule rule) => string.IsNullOrEmpty(rule.CharacterId) || rule.CharacterId == session.Intent.CharacterId;

    internal static double HeldCoverage(SessionDocument session, string key, bool counter) => session.Inventory
        .Where(i => i.Confirmed && !i.IsPoolOnly && (counter ? i.Position is EquipmentPosition.MainHand or EquipmentPosition.OffHand or EquipmentPosition.Equipped : i.Position != EquipmentPosition.None) && Evidence.Reliable(session, i.SourceIds))
        .SelectMany(i => counter ? i.CounterUtilities : i.WeaponUtilities)
        .Where(v => v.Key == key && Evidence.Reliable(session, v.SourceIds)).Select(v => v.Value).DefaultIfEmpty(0).Max();

    private static (double Broad, double Counter, double Weapon) Weights(PlanningObjective objective) => objective switch
    {
        PlanningObjective.BossCounter => (1, 4, 1), PlanningObjective.PreferredWeapon => (1, 1, 4), _ => (1, 1, 1)
    };
    private static string F(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
