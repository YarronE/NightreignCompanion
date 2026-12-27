using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

// An arrival prompt describes work still to do, even after proximity has
// advanced the numbered path. Only evidence from the kit can change the fork.
internal sealed record WaypointNote(string Heading, string Action, string Branch, string Reason,
    int Alternative = -1, string Label = "", int Searched = -1);

// The site itself remains identifiable for a short report after the
// geometry has expired. No bearings, player position or waypoints here.
internal sealed record ChestRecall(int Index, string Name, bool GreatChurch, bool Missed,
    DateTimeOffset ObservedAt)
{
    internal string Task => Missed ? "没找到钥匙，跳过监牢" : WaypointCoach.SearchAction(GreatChurch);
    internal string FollowUp(bool canLevel)
    {
        var fallback = GreatChurch ? "路过要塞再搜顶层" : "路过大教堂再搜祭坛后";
        return Missed ? (canLevel ? "有卢恩先去赐福升级。" : "") + fallback + "。" :
            (canLevel ? "没找到就先去赐福升级，" : "没找到就走，") + fallback + "。";
    }
}

internal static class WaypointCoach
{
    internal static string SearchAction(bool greatChurch) => (greatChurch ? "祭坛后" : "顶层") + "开宝箱找石剑钥匙";

    internal static ChestRecall? RecentChest(MapIconGuide.Direction last, DateTimeOffset now)
    {
        if (!last.PlayerVisible || last.NeedsBoundary || last.Journey.Returning ||
            (now - last.LastPlayerAt).TotalSeconds is < 0 or > 30) return null;
        var plan = last.Journey;
        if (plan.Circle?.Contains(last.ReferencePlayer) == false) return null;
        var failed = plan.SearchedHere(last.ReferencePlayer);
        var id = plan.Nearby(last.ReferencePlayer);
        if (id < 0) id = failed;
        if (id < 0 || plan.Points[id].Kind is not (PoiKind.GreatChurch or PoiKind.Fort) ||
            plan.Circle?.Contains(plan.Points[id].Position) == false ||
            id != failed && plan.DecisionNeeds is not { Urgent: false, Recovery: false, HasStoneswordKey: false }) return null;
        return new(id, plan.Points[id].Name, plan.Points[id].Kind == PoiKind.GreatChurch, id == failed, last.LastPlayerAt);
    }

    internal static int Alternative(LiveJourney plan, NormalizedPoint here, int local, params PoiKind[] kinds)
    {
        if (plan.Circle == null || !plan.Circle.Contains(here)) return -1;
        var choices = Enumerable.Range(0, plan.Points.Length)
            .Where(i => i != local && kinds.Contains(plan.Points[i].Kind) && !plan.Completed.Contains(i) &&
                !plan.Visited.Contains(i) && !plan.Excluded.ContainsKey(i) && plan.Circle.Contains(plan.Points[i].Position))
            .Select(i => (Id: i, Distance: LiveJourney.Distance(here, plan.Points[i].Position)))
            .Where(x => x.Distance <= .138)
            .OrderBy(x => x.Distance);
        return choices.Select(x => x.Id).FirstOrDefault(-1);
    }

    internal static string KeyCondition(JourneyNeeds n)
    {
        if (n.Urgent) return "留好钥匙，先回圈";
        if (n.Recovery) return "留好钥匙，先休整";
        if (!n.PartyKnown) return "人数待确认，先留好钥匙";
        if (!n.Solo && !n.GaolAgreed) return "先和队友商量要不要打";
        if (n.Level == null) return "先核对等级再进监牢";
        if (n.Level < n.GaolLevel) return $"建议到{n.GaolLevel}级再打监牢";
        if (!n.HasWeapon) return "先在装备页确认主武器";
        if (n.Flasks is null or < 2) return "先确认至少有两瓶药";
        return "优先看圈内封印监牢";
    }

    // These changes are observable on the HUD even if the last map no
    // longer supports navigation. Never claim the player reached a site,
    // found a chalice, cleared a fight or is still inside the ring.
    internal static (string Action, string Why)? Progress(JourneyNeeds n, bool sawKey, bool leveled, bool refilled)
    {
        if (n.Recovery || n.Urgent) return null;
        if (n.HasStoneswordKey && (sawKey || leveled || refilled))
        {
            var action = sawKey ? "已拿到石剑钥匙" : leveled ? $"已升到{n.Level}级，留好钥匙" : $"药瓶现有{n.Flasks}次，留好钥匙";
            if (!n.PartyKnown || !n.Solo && !n.GaolAgreed)
                return (action, (n.CanLevel ? "先到赐福升级。" : "") + KeyCondition(n) + "。");
            if (n.EstimatedLevel && RuneBudget.Affordable(n.Level, n.Runes) is { } upgrade)
                return (action, $"先到赐福，预计可升到{upgrade.Level}级。" + (upgrade.Level < n.GaolLevel ?
                    $"建议{n.GaolLevel}级再打监牢。" : "再看圈内监牢。"));
            if (n.CanLevel) return (action, "先到赐福升级，再看圈内监牢。");
            if (n.Level < n.GaolLevel)
                return (action, "先清小怪攒卢恩，" + KeyCondition(n) + "。");
            return (action, n.CanTryGaol ? "留意圈内封印监牢。清掉石像旁的小怪再解封。" : KeyCondition(n) + "。");
        }
        if (leveled && n.Level != null)
        {
            var next = n.CanLevel ? "卢恩还够升级，先在赐福用掉。" :
                n.Level < n.EquipmentLevel && n.ResolvedCounter.Length > 0 ?
                    $"留好{n.ResolvedCounter}，约{n.EquipmentLevel}级再核对装备要求。" :
                n.Level >= n.EquipmentLevel && n.EquipmentLevel > 1 && n.ResolvedCounter.Length > 0 ?
                    $"可以检查{n.ResolvedCounter}的装备要求了。" :
                n.Flasks <= 3 ? "路过教堂就去祭坛取圣杯，多一次回血。" :
                "继续清附近的小怪，顺路找" + n.Loot + "。";
            return ($"已升到{n.Level}级", next);
        }
        if (refilled && n.Flasks != null)
            return ($"药瓶现有{n.Flasks}次", n.CanLevel ? "卢恩够升级，优先去赐福。" :
                "下一处大教堂搜祭坛后的宝箱，要塞搜顶层。留意石剑钥匙。");
        return null;
    }

    internal static WaypointNote? At(LiveJourney plan, NormalizedPoint here)
    {
        if (plan.DecisionNeeds is not { Urgent: false } n || plan.Returning ||
            plan.Circle?.Contains(here) == false) return null;
        var id = plan.Nearby(here);
        if (id < 0 && !n.Recovery && !n.HasStoneswordKey && plan.SearchedHere(here) is var missed && missed >= 0)
        {
            var upcoming = plan.Steps.FirstOrDefault(s => s.Index >= 0);
            var second = plan.Steps.FirstOrDefault(s => s.Index >= 0 &&
                plan.Points[s.Index].Kind is PoiKind.Fort or PoiKind.GreatChurch);
            var heading = plan.Points[missed].Name;
            var move = upcoming == null ? "别在这里等" : "先去" + upcoming.Name;
            var direction = upcoming == null ? "先确认圈线" :
                LiveJourney.Bearing(here, upcoming.Point) + "  " + upcoming.Name + "  ·  " + upcoming.Action;
            var fallback = second == null ? "下次路过大教堂搜祭坛后，路过要塞搜顶层。" :
                (second == upcoming ? "" : "之后") + (plan.Points[second.Index].Kind == PoiKind.Fort ?
                    "搜要塞顶层的宝箱。" : "搜另一处大教堂祭坛后的宝箱。");
            return new(heading, "没找到钥匙，" + move, direction,
                fallback + "没拿到就跳过监牢。", Searched: missed);
        }
        if (id < 0 || plan.Circle?.Contains(plan.Points[id].Position) == false) return null;
        var point = plan.Points[id];
        var next = plan.Steps.FirstOrDefault(s => s.Index >= 0 && s.Index != id);
        var after = next == null ? "别为搜刮耽误进圈" : "下一站 " + Here(next.Point, next.Name);
        string Here(NormalizedPoint p, string name) => LiveJourney.Bearing(here, p) + " " + name;
        string To(int i) => Here(plan.Points[i].Position, plan.Points[i].Name);
        string loot = string.IsNullOrWhiteSpace(n.Loot) ? "主武器" : n.Loot;
        var levelUp = n.EstimatedLevel && RuneBudget.Affordable(n.Level, n.Runes) is { } can
            ? $"预计能升到{can.Level}级" : n.CanLevel ? "卢恩够升级" : "";
        if (n.Recovery && point.Kind != PoiKind.Grace)
        {
            if (point.Kind != PoiKind.Church) return null;
            return new("教堂", n.LowHealth ? "先回血，再取圣杯" : "先避敌，到祭坛取圣杯",
                after, "圣杯能增加药瓶次数。血量危险时先退到安全处。");
        }
        switch (point.Kind)
        {
            case PoiKind.Grace:
                return new("赐福", levelUp != "" ? "先休整，" + levelUp : "休整补满药瓶",
                    after, levelUp != "" ? "把卢恩换成等级，阵亡时能少丢一些。" :
                    n.RuneGap > 0 ? n.Budget + "。先打附近的小怪。" : "有足够卢恩就升级，再考虑购物。");
            case PoiKind.Church:
                return new("教堂", "去祭坛取圣杯", after, "增加一次药瓶使用次数。找钥匙去大教堂或要塞。");
            case PoiKind.GreatChurch:
            case PoiKind.Fort:
                if (n.HasStoneswordKey)
                {
                    var prison = plan.GaolVisitedWithKey || !n.PartyKnown || !n.Solo && !n.GaolAgreed ? -1 : Alternative(plan, here, id, PoiKind.Evergaol);
                    var routeIncludes = prison >= 0 && plan.Steps.Any(s => s.Index == prison);
                    var explanation = !n.PartyKnown || !n.Solo && !n.GaolAgreed ? KeyCondition(n) + "。" :
                        prison < 0 ? "附近没有已定位的可用监牢，钥匙先留着。" :
                        !n.CanTryGaol ? KeyCondition(n) + "。之后看" + To(prison) + "。" :
                        routeIncludes ? "用钥匙开启挑战。先看圈线和剩余药量。" : "监牢不在当前路线上，先按计划走。";
                    var heading = next != null && plan.Points[next.Index].Kind == PoiKind.Grace && levelUp != ""
                        ? "钥匙已拿，先去赐福" : "已拿到石剑钥匙";
                    return new(point.Name, heading, after + (next != null && plan.Points[next.Index].Kind == PoiKind.Grace && levelUp != "" ? "  ·  " + levelUp : ""), explanation,
                        !n.CanTryGaol ? prison : -1, n.Level < n.GaolLevel ? $"建议{n.GaolLevel}级后" : "整备后");
                }
                bool church = point.Kind == PoiKind.GreatChurch;
                int other = Alternative(plan, here, id, church ? PoiKind.Fort : PoiKind.GreatChurch);
                if (other < 0) other = Alternative(plan, here, id, point.Kind);
                var follow = plan.Steps.FirstOrDefault(s => s.Index >= 0 && s.Index != id && s != next &&
                    plan.Points[s.Index].Kind is PoiKind.Fort or PoiKind.GreatChurch);
                var backup = n.CanLevel && next != null && plan.Points[next.Index].Kind == PoiKind.Grace
                    ? "没找到就先升级  " + Here(next.Point, next.Name)
                    : next != null && follow != null && plan.Points[next.Index].Kind == PoiKind.Grace
                        ? "没找到就去赐福，再搜" + (plan.Points[follow.Index].Kind == PoiKind.Fort ? "要塞顶层" : "大教堂祭坛后")
                    : other >= 0 ? "没找到就去 " + To(other) + (plan.Points[other].Kind == PoiKind.Fort ? "顶层" : "祭坛后")
                    : next != null ? "没找到就走  " + Here(next.Point, next.Name) : "没找到就走，别在圈边等";
                return new(point.Name, SearchAction(church), backup,
                    "石剑钥匙能开封印监牢。宝箱里未必有，顺手找" + loot + "。",
                    backup.StartsWith("没找到就去 ") ? other : -1, "备选");
            case PoiKind.Evergaol:
                if (!n.HasStoneswordKey)
                {
                    int source = Alternative(plan, here, id, PoiKind.GreatChurch, PoiKind.Fort);
                    return new(point.Name, "先找石剑钥匙", source >= 0 ? "可以去 " + To(source) : after,
                        "有钥匙才能解封。留意大教堂祭坛后的宝箱和要塞顶层。", source, "搜钥匙");
                }
                if (!n.CanTryGaol) return new(point.Name, KeyCondition(n), after, "钥匙先留着，解封会开始战斗。");
                return new(point.Name, "清掉周围小怪再解封", "到石像前用石剑钥匙", n.PrioritizeGaol ?
                    "击败囚犯后，监牢遗物才能增加攻击力。" : "先看圈线，来不及就留着钥匙。");
            case PoiKind.Camp:
                return new(point.Name, "先清外围，再找" + loot, after, "分开引小怪，打开宝箱。强敌打不过就撤。");
            case PoiKind.Ruins:
                return new(point.Name, "找下行楼梯，开地下宝箱", after,
                    "留意" + (point.Affinity.Length > 0 ? point.Affinity + "属性装备" : loot) + "，没出就走。");
            case PoiKind.Tunnel:
                return new(point.Name, "找锻造石", after, "有材料再去锻造台，优先强化常用武器。");
            case PoiKind.Township:
                return new(point.Name, n.HasStone ? "去锻造台看主武器" : "看商店有没有" + (n.SupplyGoal.Length > 0 ? n.SupplyGoal : loot),
                    after, "先留够升级用的卢恩。买不到就走。");
            case PoiKind.Tower:
                return new(point.Name, "先在塔外找机关", after, "解开封印再去塔顶。时间紧直接走。");
            default: return null;
        }
    }
}
