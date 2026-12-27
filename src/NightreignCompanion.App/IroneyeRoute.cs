namespace NightreignCompanion.App;

// Explain the accepted leg, never rank a second route to illustrate a rule.
internal sealed record IroneyeRoute(string Action, string Why, string Here, JourneyStep? Leg, bool AtSite)
{
    internal static IroneyeRoute? Read(MapIconGuide.Direction fix, JourneyNeeds n,
        bool leveled = false, bool refilled = false)
    {
        if (!fix.PlayerVisible || fix.NeedsBoundary || fix.Journey is not { Circle: { } circle, Returning: false } map ||
            !circle.Contains(fix.ReferencePlayer) || n.Recovery || n.Urgent || n.IroneyeGoal.Length == 0) return null;
        var stop = map.Steps.FirstOrDefault();
        var local = map.Nearby(fix.ReferencePlayer);
        var site = local >= 0 && circle.Contains(map.Points[local].Position) ? map.Points[local] : null;
        var kind = stop is { Index: >= 0 } ? map.Points[stop.Index].Kind : (PoiKind?)null;
        bool banking = kind == PoiKind.Grace && n.CanLevel;
        bool leaveSite = site?.Kind switch
        {
            PoiKind.GreatChurch or PoiKind.Fort => n.HasStoneswordKey,
            PoiKind.Grace => leveled && !n.CanLevel,
            PoiKind.Church => refilled,
            PoiKind.Camp or PoiKind.Ruins => banking,
            _ => false
        };
        if (!leaveSite && fix.Task is { Searched: < 0 } task && site != null)
        {
            var detail = site.Kind switch
            {
                PoiKind.Camp or PoiKind.Ruins => n.CanLevel ? "卢恩够升一级，附近有赐福就先升级。" :
                    (n.RuneGap > 0 ? n.Budget + "。" : "") + "先引落单的小怪。" + n.IroneyeGoal,
                PoiKind.GreatChurch or PoiKind.Fort => "钥匙能打开封印监牢。宝箱未必有，没找到就走。",
                PoiKind.Grace when n.CanLevel => Budget(n) + "升级后再考虑买装备。",
                _ => task.Reason
            };
            return new(task.Action, detail, task.Branch, null, true);
        }
        if (stop is not { Index: >= 0 } || !circle.Contains(stop.Point)) return null;
        var point = map.Points[stop.Index];
        var dir = LiveJourney.Bearing(fix.ReferencePlayer, stop.Point).Split(' ')[^1];
        var edge = point.Kind is PoiKind.Camp or PoiKind.Ruins && n.Level is <= 2 ? "外围" : "";
        var label = dir == "就在附近" ? point.Name + "就在附近" :
            (dir.StartsWith('向') ? dir : "往" + dir) + "去" + point.Name + edge;
        if (fix.Offscreen) label += "（图外）";
        if (banking && n.HasStoneswordKey) label = "钥匙先留着，" + label;
        var gear = n.IroneyeGoal;
        string reason;
        if (map.Endpoint == stop.Index)
            reason = "这是你指定的终点。" + stop.Hint;
        else if (point.Kind == PoiKind.Evergaol)
            reason = "有钥匙，监牢也在圈内。" + gear;
        else if (banking)
            reason = Budget(n) + (n.Level < n.EquipmentLevel && n.ResolvedCounter.Length > 0 ? gear :
                "先升级，打下一波更稳。");
        else if (point.Kind is PoiKind.Camp or PoiKind.Ruins or PoiKind.Fort or PoiKind.GreatChurch or PoiKind.FireSite)
        {
            var why = point.Affinity.Length > 0 && point.Affinity == n.CounterGoal ?
                "这里有" + point.Affinity + "标记，值得顺路搜装备。" :
                point.Affinity.Length > 0 && point.Affinity == n.StyleAffinity ?
                    "这里的" + point.Affinity + "标记适合" + n.BuildName + "。" :
                n.RuneGap > 0 ? n.Budget + "，先打落单的小怪。" :
                n.NeedsLevels ? "先清外围小怪攒卢恩。" : "顺路搜装备，没合适的就走。";
            if (!n.HasStoneswordKey && point.Kind is PoiKind.Fort or PoiKind.GreatChurch &&
                stop.Action.Contains("钥匙")) why = n.RuneGap > 0 ? n.Budget + "，清外围小怪时顺手找钥匙。" : "宝箱里可能有开监牢的钥匙。";
            if (stop.Why.StartsWith("连线靠近城堡")) why = "靠近城堡，走外围。" + why;
            reason = why + gear;
        }
        else reason = stop.Why.Length > 0 ? stop.Why : stop.Hint;
        var next = banking ? "在赐福核对实际费用，升级后再考虑购物。" :
            stop.Hint.Length > 0 ? stop.Hint : stop.Action;
        return new(label, reason, next, stop, false);
    }

    internal static string Budget(JourneyNeeds n)
    {
        if (n.Runes is int amount && RuneBudget.ToNext(n.Level) is int cost)
            return amount >= cost ? $"有{amount:N0}卢恩，升一级约剩{amount - cost:N0}。" : $"升一级约差{cost - amount:N0}卢恩。";
        return n.CanLevel ? "你已确认卢恩够升级。" : "";
    }
}
