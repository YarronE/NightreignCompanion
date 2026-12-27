using System.Collections.Immutable;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal enum PoiKind { Church, Grace, Tunnel, Township, FireSite, Camp, Ruins, Fort, GreatChurch, Tower, Destination, Castle, Evergaol }
internal sealed record JourneyPoi(PoiKind Kind, NormalizedPoint Position, string Tag = "")
{
    internal string Affinity => Kind == PoiKind.FireSite ? "火" : Tag;
    internal string Name => (Affinity.Length > 0 ? Affinity : "") + (Kind switch
    {
        PoiKind.Church => "教堂",
        PoiKind.Grace => "赐福",
        PoiKind.Tunnel => "矿洞",
        PoiKind.Township => "村落",
        PoiKind.Camp => "营地",
        PoiKind.Ruins => "遗迹",
        PoiKind.Fort => "要塞",
        PoiKind.GreatChurch => "大教堂",
        PoiKind.Tower => "魔法师塔",
        PoiKind.Castle => "城堡",
        PoiKind.Evergaol => "封印监牢",
        PoiKind.Destination => "指定终点",
        _ => "据点"
    });
}

[Flags]
internal enum OpeningGrowth { None = 0, Camp = 1, GreatChurch = 2, Tower = 4, Fort = 8, Shop = 16 }

internal sealed record JourneyNeeds(bool LowHealth, int? Flasks, int? Level, bool HasWeapon, string WeaponGoal,
    string CounterGoal, bool HasPreferredWeapon = false, string Focus = "auto", string BuildName = "",
    string KeyGoal = "", bool HasKey = false, string Boss = "", string BackUp = "", int? Target = null,
    bool HasStone = false, bool Upgraded = false, bool CanLevel = false, bool Urgent = false, string ResolvedCounter = "", int EquipmentLevel = 1, string StyleAffinity = "",
    string SupplyGoal = "", string HeldSupply = "", OpeningGrowth Growth = OpeningGrowth.None,
    bool Solo = false, string BaseGap = "", bool MenuVerified = false, bool ManualLevelTarget = false, int? Runes = null, bool EstimatedLevel = false)
{
    internal string Pivot { get; init; } = "";
    internal string IroneyeGoal { get; init; } = "";
    internal bool HasStoneswordKey { get; init; }
    internal bool PrioritizeGaol { get; init; }
    internal bool PartyKnown { get; init; } = true;
    internal bool CoachSpending { get; init; }
    internal bool GaolAgreed { get; init; }
    internal int GaolLevel => Solo || !PartyKnown ? 4 : 3;
    internal bool CanTryGaol => HasStoneswordKey && !Recovery && !Urgent && Level >= GaolLevel &&
        PartyKnown && (Solo || GaolAgreed) && HasWeapon && Flasks >= 2;
    internal string KeyStatus => CanTryGaol ? "钥匙已备" : HasStoneswordKey ? "留好石剑钥匙" : "";
    // Soft milestones shared by the live panel and isolated screenshot rehearsal.
    internal static JourneyNeeds FromBuild(LiveSettings opt, BuildAdvice advice, bool hasWeapon,
        bool hasPreferred, int? level, int? flasks, bool lowHealth, bool upgraded = false, bool urgent = false)
    {
        var build = advice.Active;
        var milestone = opt.LevelTarget ?? (level is { } actual && actual < advice.EquipmentLevel ?
            advice.EquipmentLevel : level is null or < 5 ? 5 : level < 9 ? 9 : 12);
        var growth = OpeningGrowth.None;
        foreach (var effect in opt.OpeningTraits)
            growth |= effect switch
            {
                "camp" => OpeningGrowth.Camp,
                "church" => OpeningGrowth.GreatChurch,
                "tower" => OpeningGrowth.Tower,
                "fort" => OpeningGrowth.Fort,
                "shop" => OpeningGrowth.Shop,
                _ => OpeningGrowth.None
            };
        var partner = build.NeedsPartner && (build.HasKey || build.Spec.Keys.Length == 0);
        var family = partner ? build.Spec.PartnerName : build.Spec.FamilyName;
        return new(lowHealth, flasks, level, hasWeapon, family,
            advice.MissingCounter, hasPreferred && !partner, opt.RouteFocus, build.Spec.Name,
            build.Spec.Keys.Length > 0 || build.Spec.Pair ? build.Spec.Search : "", build.HasKey, advice.Nightlord,
            advice.CounterItem, milestone, opt.Kit.Contains(BuildGuide.Materials[0]),
            build.Upgraded || opt.Kit.Contains(BuildGuide.Materials[1]) || upgraded,
            opt.Kit.Contains(BuildGuide.Materials[2]), urgent, advice.CounterWeapon, advice.EquipmentLevel, build.HasKey ? "" : build.Spec.Affinity,
            build.HeldItem.Length > 0 ? "" : build.ItemGoal, build.HeldItem, growth, opt.PartyKnown && !opt.TeamPlay, advice.BaseGap, advice.MenuVerified, opt.LevelTarget.HasValue)
        {
            PartyKnown = opt.PartyKnown,
            GaolAgreed = opt.GaolAgreed,
            Pivot = advice.PivotNote,
            IroneyeGoal = IroneyeAdvice.MapGoal(advice),
            HasStoneswordKey = opt.Kit.Contains(StoneswordKey.Name),
            PrioritizeGaol = opt.OpeningTraits.Contains("gaol")
        };
    }

    internal bool Recovery => LowHealth || Flasks == 0;
    internal int? RuneGap => RuneBudget.EstimateGap(Level, Runes);
    internal string Budget => RuneGap is not { } gap ? "" : gap == 0 && RuneBudget.Affordable(Level, Runes) is { } affordable ? $"预计可到{affordable.Level}级" : $"升{Level + 1}级约差{gap:N0}卢恩";
    internal bool NeedsLevels => Level is not null && Level < Target;
    internal bool NeedKey => KeyGoal.Length > 0 && !HasKey;
    internal string Loot => NeedKey && HasPreferredWeapon ? KeyGoal : WeaponGoal.Length > 0 ? WeaponGoal : "主武器";
    internal string Objective => string.Join(" · ", new[] { BuildName.Length > 0 ? BuildName : WeaponGoal,
        Boss.Length > 0 ? Boss : BuildName.Length > 0 ? "夜王待定" : "",
        Level is null ? (BuildName.Length > 0 ? "等级待识别" : "") :
        NeedsLevels ? $"Lv.{Level} → {Target}" : $"Lv.{Level}" }.Where(v => v.Length > 0));
    internal string Readiness
    {
        get
        {
            var needs = new List<string>();
            if (Recovery) needs.Add("先休整");
            if (CanLevel) needs.Add(EstimatedLevel ? "预计可升级" : "可升级");
            else if (NeedsLevels) needs.Add("差" + (Target - Level) + "级");
            if (!HasPreferredWeapon && WeaponGoal.Length > 0) needs.Add(WeaponGoal + "待确认");
            else if (NeedKey) needs.Add("找" + KeyGoal);
            else if (HasPreferredWeapon && (ResolvedCounter.Length == 0 || Upgraded)) needs.Add(WeaponGoal + (Upgraded ? "已强化" : "已见"));
            if (SupplyGoal.Length > 0) needs.Add(SupplyGoal == "召咒魂铃" ? "核对魂铃" : "找" + SupplyGoal);
            if (HeldSupply.Length > 0 && (HeldSupply != BackUp || CounterGoal.Length == 0)) needs.Add("已备" + HeldSupply);
            if (CounterGoal.Length > 0) needs.Add(BackUp.Length > 0 ? BackUp + "临时备用" : CounterGoal + "对策待补");
            else if (ResolvedCounter.Length > 0) needs.Add(ResolvedCounter + (Level < EquipmentLevel || Level is null && EquipmentLevel > 1 ? "已拿到" : "已备"));
            if (Level < EquipmentLevel) needs.Add("先升到" + EquipmentLevel + "级");
            if (!Recovery && Flasks <= 1) needs.Add("药瓶少");
            if (KeyStatus.Length > 0) needs.Add(KeyStatus);
            return string.Join(" · ", needs);
        }
    }
}

internal sealed record JourneyStep(int Index, NormalizedPoint Point, string Name, string Action, string Hint)
{
    public string Why { get; init; } = "";
    public string Skip { get; init; } = "";
    internal string Guidance => Why + Hint + Skip;
}

// All visit identities, distances, circles and decisions live in the registered map.
// Reaching an icon never credits a reward or increments the player's level.
internal sealed record LiveJourney
{
    internal ImmutableArray<JourneyPoi> Points { get; init; } = [];
    internal ImmutableHashSet<int> Visited { get; init; } = [];
    internal ImmutableHashSet<int> Completed { get; init; } = [];
    internal ImmutableDictionary<int, string> Excluded { get; init; } = ImmutableDictionary<int, string>.Empty;
    internal MapCircle? Circle { get; init; }
    internal ImmutableArray<JourneyStep> Steps { get; init; } = [];
    internal bool Returning => HasNext && Next < 0;
    internal bool HasNext => !Steps.IsEmpty;
    internal NormalizedPoint Destination => Steps[0].Point;
    internal int Next => HasNext ? Steps[0].Index : -1;
    internal int Goal => HasNext ? Steps[^1].Index : -1;
    internal int Endpoint { get; init; } = -1;
    internal int Near { get; init; } = -1;
    internal LiveJourney WithCircle(MapCircle? circle) => this with { Circle = circle, Steps = [], Near = -1, DecisionNeeds = null };
    internal LiveJourney WithEndpoint(int index)
    {
        if (index < -1 || index >= Points.Length || Excluded.ContainsKey(index) || Completed.Contains(index)) return this;
        if (index >= 0 && Circle is not null && !Circle.Contains(Points[index].Position)) return this;
        return this with { Endpoint = index, Visited = Visited.Remove(index), Steps = [], Near = -1, DecisionNeeds = null };
    }
    // Arrival is not proof of a clear. Do not send one observed key to a
    // second prison without seeing it leave the kit and a new one arrive.
    internal bool GaolVisitedWithKey { get; init; }
    internal bool ExploredSite { get; init; }
    private NormalizedPoint DecisionPosition { get; init; }
    internal JourneyNeeds? DecisionNeeds { get; private init; }
    internal bool PendingPrison(JourneyNeeds needs) => Endpoint >= 0 && Endpoint < Points.Length &&
        Points[Endpoint].Kind == PoiKind.Evergaol && (Circle == null || !needs.CanTryGaol || GaolVisitedWithKey);
    internal bool PlannedFor(JourneyNeeds needs) => DecisionNeeds == needs;
    internal LiveJourney PauseArrival() => Near < 0 ? this : this with { Near = -1, NearSince = default, LastObserved = default };
    private MapCircle? DecisionCircle { get; init; }
    private ImmutableArray<JourneyPoi> ObservedPoints { get; init; } = [];
    internal DateTimeOffset NearSince { get; init; }
    internal DateTimeOffset LastObserved { get; init; }
    internal string Objective { get; init; } = "";
    internal string Readiness { get; init; } = "";
    internal string Reason { get; init; } = "";
    internal string GoalName => Goal >= 0 ? Points[Goal].Name : "";
    internal string NextName => HasNext ? Steps[0].Name : "";
    internal const string SearchedWithoutKey = "已搜未获钥匙";
    internal int SearchedHere(NormalizedPoint player) => Excluded
        .Where(kv => kv.Value == SearchedWithoutKey && kv.Key >= 0 && kv.Key < Points.Length &&
            Points[kv.Key].Kind is PoiKind.GreatChurch or PoiKind.Fort &&
            Circle?.Contains(Points[kv.Key].Position) != false && Distance(player, Points[kv.Key].Position) <= .012)
        .OrderBy(kv => Distance(player, Points[kv.Key].Position)).Select(kv => kv.Key).FirstOrDefault(-1);

    internal LiveJourney Mark(int index, string reason)
    {
        if (index < 0 || index >= Points.Length) return this;
        var cleared = this with { Steps = [], Near = -1, DecisionNeeds = null, Endpoint = index == Endpoint ? -1 : Endpoint,
            GaolVisitedWithKey = GaolVisitedWithKey || reason == "complete" && Points[index].Kind == PoiKind.Evergaol };
        return reason == "complete" ? cleared with { Completed = Completed.Add(index), ExploredSite = Points[index].Kind != PoiKind.Grace && (ExploredSite || ExpeditionRoute.IsRuneSite(Points[index])) }
            : cleared with { Excluded = Excluded.SetItem(index, reason) };
    }

    internal static double Distance(NormalizedPoint a, NormalizedPoint b)
        => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow((a.Y - b.Y) * .5625, 2));

    internal static string Bearing(NormalizedPoint from, NormalizedPoint to)
    {
        if (Distance(from, to) < .009) return "就在附近";
        var octant = (int)Math.Round(Math.Atan2((to.Y - from.Y) * .5625, to.X - from.X) * 4 / Math.PI);
        return ((octant + 8) % 8) switch
        {
            0 => "→ 向东",
            1 => "↘ 东南",
            2 => "↓ 向南",
            3 => "↙ 西南",
            4 => "← 向西",
            5 => "↖ 西北",
            6 => "↑ 向北",
            _ => "↗ 东北"
        };
    }

    internal int Nearby(NormalizedPoint player)
    {
        // Multi-building POIs have a wider footprint than a grace. An
        // elemental badge is a property of a site, not its own room.
        var id = -1;
        double best = double.MaxValue;
        for (int i = 0; i < Points.Length; i++)
        {
            var p = Points[i];
            if (p.Kind is PoiKind.Destination or PoiKind.FireSite or PoiKind.Castle || Excluded.ContainsKey(i) || Completed.Contains(i)) continue;
            var radius = p.Kind switch
            {
                PoiKind.GreatChurch or PoiKind.Fort or PoiKind.Camp or PoiKind.Ruins => .012,
                PoiKind.Grace => .005,
                _ => .009
            };
            var d = Distance(player, p.Position);
            if (d <= radius && d < best) { best = d; id = i; }
        }
        return id;
    }

    internal LiveJourney Advance(NormalizedPoint player, JourneyNeeds needs, DateTimeOffset at, bool observeArrival = true)
    {
        bool Eligible(int i) => !Excluded.ContainsKey(i) && (Circle is null || Circle.Contains(Points[i].Position));
        var visited = Visited;
        var near = observeArrival && Next >= 0 && Eligible(Next) && !visited.Contains(Next) &&
            Distance(player, Points[Next].Position) <= .009 ? Next : -1;
        var local = Nearby(player);
        if (observeArrival && near < 0 && local >= 0 && Eligible(local) && !visited.Contains(local) &&
            (Points[local].Kind is PoiKind.GreatChurch or PoiKind.Fort or PoiKind.Church ||
             Points[local].Kind == PoiKind.Evergaol && needs.CanTryGaol))
            near = local;
        var since = near >= 0 && near == Near && at > LastObserved && at - LastObserved <= TimeSpan.FromSeconds(3) ? NearSince : at;
        if (near >= 0 && at - since >= TimeSpan.FromMilliseconds(500)) visited = visited.Add(near);
        var outside = Circle is { } c && !c.Contains(player);
        var same = DecisionNeeds == needs && DecisionCircle == Circle && Returning == outside && (ObservedPoints == Points || ObservedPoints.SequenceEqual(Points));
        if (same && visited == Visited && (Distance(player, DecisionPosition) <= .006 || near >= 0))
            return observeArrival ? this with { Near = near, NearSince = since, LastObserved = at } : this;

        var all = Enumerable.Range(0, Points.Length).Where(Eligible).ToArray();
        var endpoint = Endpoint >= 0 && Eligible(Endpoint) && !visited.Contains(Endpoint) && !Completed.Contains(Endpoint) ? Endpoint : -1;
        var gaolVisited = needs.HasStoneswordKey && (GaolVisitedWithKey ||
            near >= 0 && visited.Contains(near) && Points[near].Kind == PoiKind.Evergaol);
        var available = all.Where(i => (i == endpoint ||
            !(i == local && Points[i].Kind is PoiKind.GreatChurch or PoiKind.Fort && (!needs.Recovery || needs.HasStoneswordKey))) &&
            (needs.CanLevel && Points[i].Kind == PoiKind.Grace ||
            !visited.Contains(i) && !Completed.Contains(i)) &&
            (Points[i].Kind != PoiKind.Destination || i == endpoint)).ToArray();
        var recovery = needs.Recovery ? all.Where(i => Points[i].Kind == PoiKind.Grace)
            .OrderBy(i => Distance(player, Points[i].Position) * (i == Next ? .9 : 1)).FirstOrDefault(-1) : -1;
        bool explored = ExploredSite;
        if (visited != Visited && near >= 0)
        {
            if (ExpeditionRoute.IsRuneSite(Points[near])) explored = true;
            if (Points[near].Kind == PoiKind.Grace) explored = false;
        }
        var route = ExpeditionRoute.Search(this with { ExploredSite = explored, Endpoint = endpoint, GaolVisitedWithKey = gaolVisited }, needs, player, available, recovery, same ? Next : -1);
        if (outside)
        {
            // Intersect the line to the first useful stop with the inner rim.
            // A waypoint marks the entrance, never an invitation to fight outside.
            var circle = Circle!;
            var inside = route.IsEmpty ? circle.Center : route[0].Point;
            var lo = 0d;
            var hi = 1d;
            NormalizedPoint Along(double t) => new(player.X + (inside.X - player.X) * t, player.Y + (inside.Y - player.Y) * t);
            for (int k = 0; k < 18; k++)
            {
                var mid = (lo + hi) / 2;
                if (Distance(Along(mid), circle.Center) <= circle.Radius * .94) hi = mid;
                else lo = mid;
            }
            var label = circle.Manual ? "进手标圈" : circle.Blue ? "回蓝圈内" : "回白圈内";
            route = route.Insert(0, new(-1, Along(hi), label, "先进圈", route.IsEmpty ? "先回圈，避开沿途战斗。" : "沿线进圈，暂不接战。进圈后先去" + route[0].Name + "。"));
        }

        route = RouteCoach.Explain(this, needs, player, route);
        var pending = endpoint >= 0 && Points[endpoint].Kind == PoiKind.Evergaol &&
            (Circle == null || !needs.CanTryGaol || gaolVisited);
        var pause = !pending ? "" : Circle == null ? "先确认圈线，再去指定监牢。" :
            gaolVisited ? "已到过一座监牢，先核对还有没有钥匙。" :
            !needs.HasStoneswordKey ? "指定的监牢需要石剑钥匙。优先搜大教堂祭坛后或要塞顶层。" :
            WaypointCoach.KeyCondition(needs) + "。";
        if (pending && !outside && !needs.Recovery && !needs.Urgent && !route.IsEmpty)
            route = route.SetItem(0, route[0] with { Why = pause + route[0].Why });
        return this with
        {
            Steps = route,
            Visited = visited,
            ExploredSite = explored,
            GaolVisitedWithKey = gaolVisited,
            Endpoint = endpoint,
            DecisionPosition = player,
            DecisionNeeds = needs,
            DecisionCircle = Circle,
            ObservedPoints = Points,
            Near = near,
            NearSince = since,
            LastObserved = observeArrival ? at : LastObserved,
            Objective = needs.Objective,
            Readiness = needs.Readiness,
            Reason = !route.IsEmpty ? route[0].Guidance : needs.Urgent ? "预留返程时间已到，停止绕路，留在圈内。"
                : needs.Recovery ? "附近未定位到可用赐福，先脱离战斗。"
                : pending ? pause
                : Circle is not null ? "圈内未找到值得绕路的目标，留在安全区。" : "放大或移动地图，查看其他据点。"
        };
    }
}
