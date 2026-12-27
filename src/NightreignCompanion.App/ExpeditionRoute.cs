using System.Collections.Immutable;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

// Bounded orienteering over visible opportunities. All weights express preferences,
// never travel seconds, rune income, a drop probability, or completion of an action.
internal static class ExpeditionRoute
{
    private const int Width = 48;
    [Flags]
    private enum Opportunity
    {
        None = 0, Supply = 1, Loot = 2, MoreLoot = 4, Level = 8, Stone = 16, Merchant = 32, Counter = 64, Specialty = 128, Runes = 256, Style = 512, KeySearch = 1024, Gaol = 2048
    }
    private readonly record struct Path(ImmutableArray<int> Indices, NormalizedPoint End, Opportunity Seen, double Length, double Value);
    private readonly record struct Benefit(double Value, Opportunity Adds, string Action, string Hint);

    internal static ImmutableArray<JourneyStep> Search(LiveJourney map, JourneyNeeds n, NormalizedPoint start,
        int[] available, int recovery, int keep)
    {
        var points = map.Points;
        var stops = ImmutableArray.CreateBuilder<JourneyStep>();
        if (n.Urgent) return [];
        if (n.Recovery)
        {
            if (recovery < 0) return [];
            var grace = points[recovery];
            stops.Add(new(recovery, grace.Position, grace.Name, "先休整", LiveJourney.Distance(start, grace.Position) <= .012
                ? "已靠近赐福，先休整，再看下一站。" : n.LowHealth ? "血量偏低，先到赐福休整。" : "药瓶用完，先到赐福休整。"));
            start = grace.Position;
        }
        if (recovery >= 0 && recovery == map.Endpoint) return stops.ToImmutable();
        var waiting = map.PendingPrison(n);
        var end = waiting ? -1 : map.Endpoint;

        var outside = map.Circle is { } ring && !ring.Contains(start);
        var churchTaken = map.Completed.Any(i => points[i].Kind == PoiKind.Church);
        var wantsStone = n.EquipmentLevel < 7 && !n.Upgraded && !n.HasStone && n.HasWeapon && n.Level is not (<= 1)
            && (n.Focus == "strengthen" || churchTaken || n.Flasks >= 4 || n.HasPreferredWeapon && (!n.NeedKey || n.Level >= 4));
        var needsGear = n.WeaponGoal.Length > 0 && (!n.HasPreferredWeapon || n.NeedKey);
        var needsLevels = n.NeedsLevels || n.Level is null && n.Target is not null;
        var low = n.Level is <= 2;
        var needsIncome = n.RuneGap > 0 && !n.CanLevel;
        var earlyCastles = n.Level < 5 ? map.Points.Where(p => p.Kind == PoiKind.Castle).Select(p => p.Position).ToArray() : [];
        var shortSupply = n.Focus == "supply" || n.Flasks is <= 1;
        var counter = BuildGuide.CounterTag(n.CounterGoal);

        var maxDistance = map.Circle is null ? .28 : Math.Clamp(map.Circle.Radius * 1.65, .075, .25);
        if (outside) maxDistance += LiveJourney.Distance(start, map.Circle!.Center) - map.Circle.Radius;
        if (end >= 0)
        {
            // The chosen end is mandatory while safe. The extra travel allowance
            // bounds sideways trips and scales with the size of the direct leg.
            var direct = LiveJourney.Distance(start, points[end].Position);
            maxDistance = direct + Math.Min(.065, .012 + direct * .40);
        }
        bool Fits(int i, NormalizedPoint from, double used) =>
            used + LiveJourney.Distance(from, points[i].Position) +
            (end >= 0 ? LiveJourney.Distance(points[i].Position, points[end].Position) : 0) <= maxDistance + 1e-8;
        var close = available.Where(i => Fits(i, start, 0)).ToArray();
        var nearbyPrison = !map.GaolVisitedWithKey && map.Circle != null && close.Any(i =>
            points[i].Kind == PoiKind.Evergaol && LiveJourney.Distance(start, points[i].Position) <= .138);
        var lookForKey = !n.HasStoneswordKey && (nearbyPrison || waiting && map.Circle != null) &&
            !shortSupply && !n.Recovery && !outside;
        var hasSites = close.Any(i => IsRuneSite(points[i]) &&
            (points[i].Kind != PoiKind.FireSite || counter == "火" && n.HasWeapon && !low));
        var graces = close.Where(i => points[i].Kind == PoiKind.Grace).ToArray();
        var hasGrace = graces.Length > 0;
        var hasTown = close.Any(i => points[i].Kind == PoiKind.Township);
        var levelNow = n.CanLevel && recovery < 0 && hasGrace;
        // For the first spending lesson, favor a reachable outer camp or ruins
        // when short on runes. Never create a point or override a chosen end.
        bool Outer(int i) => points[i].Kind is PoiKind.Camp or PoiKind.Ruins &&
            LiveJourney.Distance(start, points[i].Position) is > .012 and <= .105 &&
            (earlyCastles.Length == 0 || !NearCastle(start, points[i].Position, earlyCastles));
        var gather = n.CoachSpending && needsIncome && !n.Recovery && !shortSupply && !outside &&
            map.Circle != null && map.Endpoint < 0 && close.Any(Outer);
        var initial = new Path([], start, recovery >= 0 ? Opportunity.Level : Opportunity.None, 0, 0);
        var frontier = new List<Path> { initial };
        var best = initial;
        var bestValue = end >= 0 ? double.NegativeInfinity : 0d;
        var next = new List<Path>();
        for (var depth = 0; depth < 5 - stops.Count; depth++)
        {
            next.Clear();
            foreach (var path in frontier)
            {
                var localGrace = graces.Any(i => Fits(i, path.End, path.Length));
                foreach (var index in close)
                {
                    if (index == recovery || path.Indices.Contains(index)) continue;
                    if (points[index].Kind == PoiKind.Evergaol && (waiting || end >= 0 &&
                        points[end].Kind == PoiKind.Evergaol && index != end)) continue;
                    var point = points[index];
                    if (depth == 0 && levelNow && point.Kind != PoiKind.Grace) continue;
                    if (depth == 0 && gather && !Outer(index)) continue;
                    var distance = LiveJourney.Distance(path.End, point.Position);
                    if (path.Length + distance > maxDistance) continue;
                    if (end >= 0 && index != end && path.Length + distance + LiveJourney.Distance(point.Position, points[end].Position) > maxDistance) continue;
                    var benefit = Step(index, path.Seen, localGrace);
                    if (benefit.Value <= 0) continue;

                    // Marginal cost discourages loops, long cross-map detours and chains of tiny benefits.
                    var value = path.Value + benefit.Value * (1 - .055 * depth) - distance * 215 - 4;
                    if (depth == 0 && index == keep) value += 3;
                    // A dense enemy hub on the straight leg is a warning,
                    // not a known impassable tile. Shorten the unbanked part
                    // of the opening especially while the player is alone.
                    if (earlyCastles.Length > 0 && NearCastle(path.End, point.Position, earlyCastles))
                        value -= n.Solo || !n.PartyKnown ? 32 : 20;
                    if (low && !path.Seen.HasFlag(Opportunity.Level))
                    {
                        if (depth == 0 && needsLevels && !shortSupply && !n.CanLevel &&
                            distance < .055 && IsRuneSite(point)) value += 6;
                        if (point.Kind == PoiKind.Grace && Earned(path.Seen) && distance < .065) value += 7;
                        if (Earned(path.Seen)) value -= Math.Max(0, distance - .055) * 112;
                    }
                    if (depth == 0 && outside)
                    {
                        var center = map.Circle!.Center;
                        var extra = distance + LiveJourney.Distance(point.Position, center) - LiveJourney.Distance(start, center);
                        value -= Math.Max(0, extra) * 120;
                    }
                    if (depth > 0)
                    {
                        var before = depth == 1 ? start : points[path.Indices[^2]].Position;
                        var retrace = distance + LiveJourney.Distance(before, path.End) - LiveJourney.Distance(before, point.Position);
                        value -= retrace * 90;
                    }
                    var step = new Path(path.Indices.Add(index), point.Position, path.Seen | benefit.Adds, path.Length + distance, value);
                    if (index != end) next.Add(step);
                    if (end >= 0 && index != end) continue;
                    var finished = value;
                    if (step.Seen == Opportunity.Level && !needsLevels && !n.CanLevel && !n.Recovery) finished -= 28;
                    if (needsLevels && hasGrace && Earned(step.Seen) && !step.Seen.HasFlag(Opportunity.Level)) finished -= 19;
                    if (hasTown && step.Seen.HasFlag(Opportunity.Stone) && !step.Seen.HasFlag(Opportunity.Merchant)) finished -= 8;
                    if (finished > bestValue) { best = step; bestValue = finished; }
                }
            }
            if (next.Count == 0) break;
            // Stable sort also makes ties deterministic on successive captures.
            frontier = next.OrderByDescending(p => p.Value).Take(Width).ToList();
        }
        var plan = initial.Seen;
        foreach (var index in best.Indices)
        {
            var point = points[index];
            var benefit = Step(index, plan);
            stops.Add(new(index, point.Position, point.Name, benefit.Action, benefit.Hint));
            plan |= benefit.Adds;
        }
        return stops.ToImmutable();

        Benefit Step(int index, Opportunity seen, bool localGrace = false)
        {
            var use = Evaluate(points[index], seen, localGrace);
            if (index != end) return use;
            return new(1, use.Adds, use.Value > 0 ? "终点 · " + use.Action : "抵达终点",
                use.Value > 0 ? use.Hint : "这是你在地图上的终点。注意实际道路和圈线。");
        }
        Benefit Evaluate(JourneyPoi p, Opportunity seen, bool localGrace)
        {
            var loot = seen.HasFlag(Opportunity.Loot);
            var earned = Earned(seen);
            var leveled = seen.HasFlag(Opportunity.Level);
            var stone = n.HasStone || seen.HasFlag(Opportunity.Stone);
            var matching = counter.Length > 0 && p.Affinity == counter && !seen.HasFlag(Opportunity.Counter);
            var styleMatch = n.StyleAffinity.Length > 0 && p.Affinity == n.StyleAffinity && !seen.HasFlag(Opportunity.Style);
            switch (p.Kind)
            {
                case PoiKind.Evergaol:
                    if (!n.CanTryGaol || map.GaolVisitedWithKey || seen.HasFlag(Opportunity.Gaol) ||
                        outside || map.Circle == null || LiveJourney.Distance(start, p.Position) > .138 ||
                        n.CanLevel && localGrace && !leveled) return default;
                    return new(n.PrioritizeGaol ? 105 : 78, Opportunity.Gaol | Opportunity.Runes,
                        "用石剑钥匙解封", "到石像前用钥匙，击败囚犯拿奖励。");
                case PoiKind.Grace:
                    if (leveled || needsIncome && !earned ||
                        needsLevels && hasSites && !earned && !n.CanLevel && !map.ExploredSite) return default;
                    if (!needsLevels && !n.CanLevel && !earned) return default;
                    if (!n.CanLevel && map.Visited.Any(i => points[i].Kind == PoiKind.Grace && LiveJourney.Distance(p.Position, points[i].Position) < .009)) return default;
                    var value = n.CanLevel ? 90 : needsLevels && map.ExploredSite ? 44 : needsLevels && loot ? 36 : needsLevels ? 16 : loot ? 13 : 6;
                    return new(value, Opportunity.Level, needsLevels || n.CanLevel ? "升级" : "整备",
                        n.CanLevel ? "卢恩已够，先升级，再看下一站。" : "到赐福核对卢恩，够了就升级，顺便休整。");
                case PoiKind.Church:
                    if (seen.HasFlag(Opportunity.Supply) || churchTaken && !shortSupply) return default;
                    return new(shortSupply ? 65 : n.Flasks >= 4 ? 8 : n.Solo || !n.PartyKnown ? 44 : 34, Opportunity.Supply, "加药瓶",
                        "进教堂找圣杯，增加药瓶次数。敌人挡路就先绕开。");
                case PoiKind.Tunnel:
                    if (!wantsStone || stone || seen.HasFlag(Opportunity.Merchant)) return default;
                    return new(n.Focus == "strengthen" ? 61 : 40, Opportunity.Stone, "找锻造石",
                        "主武器可用，进矿洞找锻造石。先看守卫和圈线。");
                case PoiKind.Township:
                    if (seen.HasFlag(Opportunity.Merchant)) return default;
                    if (!stone && n.Runes is { } funds && !earned &&
                        (funds == 0 || leveled && funds <= RuneBudget.ToNext(n.Level))) return default;
                    var discount = n.Growth.HasFlag(OpeningGrowth.Shop);
                    if (n.SupplyGoal.Length > 0 && n.SupplyGoal != "召咒魂铃")
                        return new(discount ? 60 : 53, Opportunity.Merchant, "找" + n.SupplyGoal + (stone ? "、锻造" : ""),
                            (discount ? "有折扣，" : "") + "核对商店有没有" + n.SupplyGoal + "，留够升级卢恩。" + (stone ? "有锻造石再看锻造台。" : ""));
                    if (stone) return new(34, Opportunity.Merchant, "找锻造台", "拿到石头再找锻造台，核对主武器和材料等级。");
                    // A shop visit costs time and competes with the first
                    // level. Avoid spending an unconfirmed future reward.
                    if (needsIncome && !earned || low && needsLevels && (!leveled || needsIncome) && !n.CanLevel && hasSites) return default;
                    if (!needsGear && (counter.Length == 0 || seen.HasFlag(Opportunity.Counter))) return default;
                    var target = needsGear ? n.Loot : counter + "属性道具";
                    return new(loot ? 15 : 41, Opportunity.Merchant, "看商店", "升级后还有余钱再看" + target + "，商店库存以现场为准。");
                case PoiKind.FireSite when (!matching && !styleMatch) || !n.HasWeapon: return default;
            }

            if (!IsSite(p)) return default;
            var specialty = n.WeaponGoal switch
            {
                "法杖" => p.Kind is PoiKind.Fort or PoiKind.Tower,
                "圣印记" => p.Kind == PoiKind.GreatChurch,
                _ => false
            };
            var growth = p.Kind switch
            {
                PoiKind.Camp when n.Growth.HasFlag(OpeningGrowth.Camp) => "击败大型营地强敌才加精力",
                PoiKind.GreatChurch when n.Growth.HasFlag(OpeningGrowth.GreatChurch) => "击败大教堂强敌才加血量",
                PoiKind.Tower when n.Growth.HasFlag(OpeningGrowth.Tower) => "解开塔的机关才加专注值",
                PoiKind.Fort when n.Growth.HasFlag(OpeningGrowth.Fort) => "击败小型要塞强敌才有额外收益",
                _ => ""
            };
            if (p.Kind == PoiKind.Tower && (!specialty || !needsGear) && growth.Length == 0) return default;
            if (loot && growth.Length == 0 && !styleMatch && !matching && (seen.HasFlag(Opportunity.MoreLoot) ||
                (!needsLevels || leveled) && (!specialty || seen.HasFlag(Opportunity.Specialty)))) return default;
            if ((low && earned || map.ExploredSite && needsLevels && !needsIncome || n.CanLevel) && !leveled && localGrace) return default;
            if (p.Kind == PoiKind.FireSite && low && !leveled) return default;
            var add = loot ? Opportunity.MoreLoot : Opportunity.Loot;
            var score = (needsGear ? 20 : 0) + (needsLevels && !leveled && IsRuneSite(p) ? 22 : 0) + (counter.Length > 0 && !seen.HasFlag(Opportunity.Counter) ? 9 : 0);
            if (loot) score = needsLevels && !leveled ? 13 : 3;
            if (IsRuneSite(p)) add |= Opportunity.Runes;
            if (specialty && !seen.HasFlag(Opportunity.Specialty) && needsGear) { score += 24; add |= Opportunity.Specialty; }
            if (styleMatch) { score += matching ? 7 : 39; add |= Opportunity.Style; }
            if (matching) { score += n.BackUp.Length > 0 ? 19 : 41; add |= Opportunity.Counter; }
            if (low && !leveled && p.Kind is PoiKind.GreatChurch or PoiKind.Fort) score -= 6;
            if (low && !leveled && p.Kind == PoiKind.Camp) score += 6;
            if (counter.Length > 0 && p.Affinity.Length > 0 && !matching && !styleMatch) score -= 8;
            if (growth.Length > 0) score += low && !leveled ? 4 : 17;
            var search = lookForKey && p.Kind is (PoiKind.GreatChurch or PoiKind.Fort) && !seen.HasFlag(Opportunity.KeySearch);
            if (search)
            {
                add |= Opportunity.KeySearch;
                score += waiting ? 60 : n.PrioritizeGaol ? 31 : low && !leveled ? 3 : 13;
            }
            if (score <= 0) return default;
            var find = matching ? counter + "对策" : styleMatch ? n.StyleAffinity + "装备" : needsGear ? n.Loot : counter.Length > 0 ? counter + "对策" : "卢恩";
            // A generic camp is an opportunity to search, never a specific drop table.
            if (!matching && !styleMatch && needsGear && n.NeedKey && n.HasPreferredWeapon)
                find = n.WeaponGoal + "或词条";
            var where = p.Kind switch
            {
                PoiKind.Ruins => "看遗迹地下宝箱",
                PoiKind.GreatChurch => "先清大教堂外围，安全再搜地下室",
                PoiKind.Fort => specialty ? "找要塞里的法杖" : "先搜要塞外围",
                PoiKind.Camp => "先清营地外围",
                PoiKind.Tower => "顺路解塔找法杖",
                _ => "只搜外围宝箱"
            };
            var runes = needsLevels && !leveled && p.Kind != PoiKind.Tower;
            if (search && (waiting || n.PrioritizeGaol || !matching && !styleMatch && !specialty && growth.Length == 0))
                return new(score, add, find == "卢恩" ? "搜钥匙、攒卢恩" : "找" + find + "、搜钥匙",
                    p.Kind == PoiKind.GreatChurch ? "去祭坛后找宝箱。" : "到要塞顶层找宝箱。");
            if (growth.Length > 0 && find == "卢恩")
                return new(score, add, p.Kind == PoiKind.Tower ? "解塔补专注值" : "顺路打强敌", growth + "。时间紧就跳过。");
            return new(score, add, find == "卢恩" ? "刷卢恩" : "找" + find + (runes ? "、攒卢恩" : ""),
                where + (find == "卢恩" ? "，打小怪攒卢恩。" : "，留意" + find + (runes ? "，顺手攒卢恩。" : "。"))
                + (growth.Length > 0 ? growth + "。" : ""));
        }
    }

    internal static bool NearCastle(NormalizedPoint from, NormalizedPoint to, NormalizedPoint[] castles)
    {
        double dx = to.X - from.X, dy = (to.Y - from.Y) * .5625;
        double length2 = dx * dx + dy * dy;
        foreach (var c in castles)
        {
            double x = c.X - from.X, y = (c.Y - from.Y) * .5625;
            // Leaving the area should not make every escape path expensive.
            if (x * x + y * y < .028 * .028 && LiveJourney.Distance(c, to) > .028) continue;
            var t = length2 > 0 ? Math.Clamp((x * dx + y * dy) / length2, 0, 1) : 0;
            double u = x - dx * t, v = y - dy * t;
            if (u * u + v * v <= .028 * .028) return true;
        }
        return false;
    }

    private static bool Earned(Opportunity seen) => seen.HasFlag(Opportunity.Runes);
    internal static bool IsRuneSite(JourneyPoi p) => IsSite(p) && p.Kind != PoiKind.Tower;
    internal static bool IsSite(JourneyPoi p) => p.Kind is PoiKind.Camp or PoiKind.Ruins or PoiKind.Fort or PoiKind.GreatChurch or PoiKind.Tower or PoiKind.FireSite;
}
