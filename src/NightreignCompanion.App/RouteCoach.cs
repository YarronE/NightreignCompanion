using System.Collections.Immutable;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

// Explain the winning path only. No predicted drop, arrival, purchase or
// level-up changes the evidence used by the search on the following frame.
internal static class RouteCoach
{
    internal static ImmutableArray<JourneyStep> Explain(LiveJourney map, JourneyNeeds n,
        NormalizedPoint player, ImmutableArray<JourneyStep> route)
    {
        if (route.IsEmpty) return route;
        var explained = ImmutableArray.CreateBuilder<JourneyStep>(route.Length);
        var from = player;
        var castles = n.Level < 5 ? map.Points.Where(p => p.Kind == PoiKind.Castle).Select(p => p.Position).ToArray() : [];
        bool afterFight = map.ExploredSite, passedStone = false, passedGrace = false;
        for (int i = 0; i < route.Length; i++)
        {
            var step = route[i];
            var next = i + 1 < route.Length ? route[i + 1] : null;
            var distance = LiveJourney.Distance(from, step.Point);
            var extra = next == null ? 0 : distance + LiveJourney.Distance(step.Point, next.Point)
                - LiveJourney.Distance(from, next.Point);
            bool along = next != null && extra < .016;
            var close = distance < .052;
            var caution = castles.Length > 0 && ExpeditionRoute.NearCastle(from, step.Point, castles)
                ? "连线靠近城堡，等级低先沿外围走。" : "";
            string why, skip;
            if (step.Index < 0)
            {
                why = "你在" + (map.Circle is { Manual: true } ? "手标圈" : map.Circle is { Blue: true } ? "蓝圈" : "白圈") + "外，继续搜装备会挤占进圈时间。";
                explained.Add(step with { Why = why });
                from = step.Point;
                continue;
            }
            var point = map.Points[step.Index];
            var counter = BuildGuide.CounterTag(n.CounterGoal);
            var weakness = n.Boss.Length > 0 && counter.Length > 0 ?
                (counter is "圣" or "火" or "雷" or "魔力" ? n.Boss + "弱" + counter : "打" + n.Boss + "可用" + counter) : "";
            var detour = along ? "去" + next!.Name + "顺路，" : close ? "这里离你近，" : "";
            var end = step.Index == map.Endpoint;
            bool offMatch = point.Affinity.Length > 0 && counter.Length > 0 && point.Affinity != counter && point.Affinity != n.StyleAffinity;
            skip = "";
            if (end && step.Action == "抵达终点")
            {
                explained.Add(step with { Why = caution + (i > 0 ? "沿途补给已排在前面。" : ""), Skip = "圈线有变或遇到断崖就改道。" });
                from = step.Point;
                continue;
            }
            switch (point.Kind)
            {
                case PoiKind.Grace when n.Recovery && !passedGrace:
                    why = n.Flasks == 0 ? "药瓶已空，接战前先补满。" : "血量偏低，继续接战容易倒地。";
                    step = step with { Hint = n.EstimatedLevel && RuneBudget.Affordable(n.Level, n.Runes) is { } ready
                        ? $"到赐福补血补药。{n.Runes:N0}卢恩预计能升到{ready.Level}级。"
                        : n.CanLevel ? "到赐福补血补药，顺便把卢恩换成等级。"
                        : "先离开敌群，到赐福休整，恢复血量和药瓶次数。" };
                    break;
                case PoiKind.Grace:
                    if (n.Level < n.EquipmentLevel && n.ResolvedCounter.Length > 0)
                        why = n.ResolvedCounter + "已到手，按基础品质先以" + n.EquipmentLevel + "级为目标。";
                    else if (n.EstimatedLevel && RuneBudget.Affordable(n.Level, n.Runes) is { } available) why = $"{n.Runes:N0}卢恩预计能升到{available.Level}级，升完还剩{available.Remaining:N0}。";
                    else if (n.CanLevel) why = "你已确认卢恩够升级，先升一级，阵亡时能少丢些卢恩。";
                    else if (n.NeedsLevels)
                        why = (afterFight ? "前面收集的卢恩可换等级。" : "到赐福才能把卢恩换成等级。")
                            + (n.ManualLevelTarget ? "你定的目标是" : "建议这阶段先到") + n.Target + "级。";
                    else why = "赐福能补满血量和药瓶，方便接下一场战斗。";
                    step = step with { Hint = n.CanLevel ? "升级后再考虑买装备。" :
                        n.NeedsLevels ? "够升几级就先升几级。" : "休整后再出发。" };
                    if (!n.CanLevel && n.NeedsLevels) skip = "不够就补附近小怪，别守着赐福等。";
                    break;
                case PoiKind.Evergaol:
                    why = n.PrioritizeGaol ? "你带了监牢遗物，击败囚犯才能叠加攻击力。" :
                        "已有石剑钥匙，这座监牢在圈内，可以用它换一次挑战机会。";
                    step = step with { Hint = "先清石像周围的小怪，再用钥匙解封。" };
                    skip = "血量不足或快缩圈就留着钥匙。";
                    break;
                case PoiKind.Church:
                    why = detour + (n.Flasks is <= 1 ? "剩余药瓶很少。" :
                        n.Solo ? "单人多一次回血，失误后更容易活下来。" : "多一次回血能减少中途折返。");
                    step = step with { Hint = "到祭坛拿圣杯，增加药瓶使用次数。" };
                    skip = "已经拿过或要缩圈就跳过。";
                    break;
                case PoiKind.Tunnel:
                    why = n.HasWeapon ? (n.HasPreferredWeapon ? "已有" + n.WeaponGoal : "已有过渡武器") + "，还没确认强化材料。" : "矿洞能找强化材料，先确认主武器。";
                    step = step with { Hint = "进矿洞找锻造石，拿到后再找锻造台。" };
                    skip = "守卫难打或圈远就撤。";
                    break;
                case PoiKind.Township:
                    why = n.HasStone ? "已有锻造石，去锻造台强化常用武器。" :
                        passedStone ? "矿洞里若拿到锻造石，这里能接着强化。" :
                        n.SupplyGoal.Length > 0 ? "流派还缺" + n.SupplyGoal + "，商店值得顺路看一眼。" :
                        "升级后有余钱，再顺路看商店。";
                    if (!n.HasStone && !passedStone) skip = "没货就走。";
                    break;
                case PoiKind.Destination:
                    why = "这是你指定的终点，前面只安排了绕路较少的补给。";
                    step = step with { Hint = "对照地形找入口。" };
                    skip = "遇到断崖或圈线变化就重新选点。";
                    break;
                default:
                    if (point.Affinity == counter && counter.Length > 0)
                        why = (weakness.Length > 0 ? weakness + "。" : "") + "这里有" + counter + "标记，值得先查装备。";
                    else if (point.Kind == PoiKind.Tower)
                        why = n.WeaponGoal == "法杖" ? "去塔里找法杖，顺便看附带法术。" : n.Growth.HasFlag(OpeningGrowth.Tower) ? "已选的开局遗物能从解塔获益。" : "先看解塔要花多少时间。";
                    else if (n.Level is <= 2 && n.NeedsLevels && !passedGrace)
                        why = (n.RuneGap is > 0 ? n.Budget + "。" : "现在" + n.Level + "级。") +
                            (close ? point.Name + "离得近，" : "") + "先打小怪攒卢恩。";
                    else if (n.NeedsLevels && n.EquipmentLevel > n.Level)
                        why = "装备已经拿到，先攒卢恩升到" + n.EquipmentLevel + "级，再核对能否使用。";
                    else if (n.NeedKey && !n.HasPreferredWeapon)
                        why = detour + "先找能用的" + n.WeaponGoal + "，不必等" + n.KeyGoal + "。";
                    else if (n.NeedKey && n.HasPreferredWeapon)
                        why = detour + "已有过渡" + n.WeaponGoal + "，顺便找" + n.KeyGoal + "。";
                    else if (n.NeedsLevels && !passedGrace)
                        why = detour + "离" + n.Target + "级还差" + (n.Target - n.Level) + "级，先攒卢恩。";
                    else if (n.Boss.Length == 0)
                        why = "夜王还没确定，先拿通用装备和卢恩。";
                    else why = detour + (n.HasKey ? "核心装备已找到，顺路补强即可。" : "这里能同时找装备和攒卢恩。");

                    // Affinity is a reason to prefer a stop, never proof of a
                    // drop. Explain the distinct roles of an early farm, a
                    // chosen status build and a Nightlord-specific counter.
                    var hinted = point.Affinity.Length > 0;
                    if (offMatch)
                    {
                        why = (n.RuneGap > 0 ? n.Budget + "。" : "") +
                            (n.NeedsLevels ? "顺路攒卢恩。" : "顺路看过渡装备。") + "这里标记" + point.Affinity + "，" +
                            counter + "对策另找。";
                    }
                    else if (hinted && point.Affinity == n.StyleAffinity && point.Affinity != counter)
                        why = "你选的" + n.BuildName + "需要" + point.Affinity + "，这里有对应标记。";
                    if (!hinted && i == 0 && !end && n.Level <= 2 && counter.Length > 0 && point.Kind != PoiKind.Tower)
                    {
                        var alternative = map.Points.Select((p, id) => (Poi: p, Index: id))
                            .Where(x => x.Poi.Affinity.Length > 0 && x.Poi.Affinity != counter && x.Poi.Affinity != n.StyleAffinity &&
                                !map.Excluded.ContainsKey(x.Index) && !map.Completed.Contains(x.Index) && !map.Visited.Contains(x.Index) &&
                                (map.Circle == null || map.Circle.Contains(x.Poi.Position)) &&
                                LiveJourney.Distance(player, x.Poi.Position) <= Math.Min(.06, distance + .012))
                            .OrderBy(x => LiveJourney.Distance(player, x.Poi.Position)).FirstOrDefault().Poi;
                        if (alternative != null && !route.Any(s => s.Point == alternative.Position))
                            why += "附近的" + alternative.Name + "先略过。";
                    }
                    if (counter.Length > 0 && point.Kind != PoiKind.Tower && point.Affinity != counter)
                    {
                        var gap = n.BackUp.Length > 0 ? n.BackUp + "只能临时用" : n.BaseGap;
                        var cause = weakness.Length > 0 ? weakness + (gap.Length > 0 ? "，" : "。") : "";
                        if (gap.Length > 0) cause += gap + "。";
                        if (cause.Length > 0 && why.Length + cause.Length < 70) why += cause;
                        else if (weakness.Length > 0) why += weakness + "。";
                    }
                    if (!step.Hint.Contains("才加") && !step.Hint.Contains("才有") && !step.Hint.Contains("解开塔"))
                    {
                        string look = point.Kind switch
                        {
                            PoiKind.Ruins => "找地下入口看宝箱",
                            PoiKind.GreatChurch when !n.HasStoneswordKey => "在祭坛后找宝箱，看看有没有石剑钥匙",
                            PoiKind.Fort when !n.HasStoneswordKey => "上要塞顶层开宝箱，留意石剑钥匙",
                            PoiKind.GreatChurch => "已有钥匙，安全再搜地下室",
                            PoiKind.Fort => "先搜要塞外围",
                            PoiKind.Camp => "先清营地边缘的小怪",
                            PoiKind.Tower => "先找塔外的机关",
                            _ => "先看外围宝箱"
                        };
                        step = step with { Hint = look + (point.Kind == PoiKind.Ruins && point.Affinity == counter && counter is "圣" or "火" or "魔力" or "雷" ? "，留意" + counter + "属性武器。" : "。") };
                        skip = n.Level <= 2 && point.Kind is PoiKind.GreatChurch or PoiKind.Fort ? "强敌挡路就撤。" :
                            n.NeedsLevels && n.HasKey ? "够升级就走。" :
                            point.Kind == PoiKind.Tower ? "解不开就先走。" : "没出合适的就走。";
                    }
                    else skip = "打不过就撤。";
                    break;
            }
            if (caution.Length > 0) why = caution + why;
            if (end && point.Kind != PoiKind.Destination && !n.Recovery) why = "你选的终点。" + why;
            explained.Add(step with { Why = why, Skip = skip });
            from = step.Point;
            afterFight |= ExpeditionRoute.IsRuneSite(point);
            passedStone |= point.Kind == PoiKind.Tunnel;
            passedGrace |= point.Kind == PoiKind.Grace;
        }
        return explained.MoveToImmutable();
    }
}
