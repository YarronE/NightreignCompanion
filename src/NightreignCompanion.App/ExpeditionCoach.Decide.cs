using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class ExpeditionCoach
{
    internal static string ModeName(CoachHelp help) => help switch
    {
        CoachHelp.Clue => "只给线索", CoachHelp.Independent => "自己试", _ => "直接带路"
    };

    // An agreement is a reference-space flag, never an endpoint for Search.
    // A free point may be used for meeting but cannot acquire a site action.
    internal bool Meet(CoachMoment m, NormalizedPoint? view = null)
    {
        if (Owner == GuideOwner.Companion || !m.Map || !m.Fresh || !m.Located || m.Fix is not { } d ||
            m.Needs.Recovery || m.Needs.Urgent || m.LevelLoss || d.Journey.Returning) return false;
        var plan = d.Journey;
        var point = view is { } v ? d.ToReference(v) : default;
        if (view is { } pixel && (!MapViewLandmarks.Panel.Contains(pixel) || !plan.Circle!.Contains(point))) return false;
        var candidates = Enumerable.Range(0, plan.Points.Length).Where(i =>
            plan.Points[i].Kind != PoiKind.Destination && (view is null ?
            plan.Points[i].Kind == PoiKind.Church && plan.Circle!.Contains(plan.Points[i].Position) :
            LiveJourney.Distance(plan.Points[i].Position, point) * d.Mapping.Scale <= .012)).ToArray();
        if (candidates.Length > 1 || candidates.Length == 0 && view is null) return false;
        if (candidates is [var index] && (plan.Excluded.ContainsKey(index) || plan.Completed.Contains(index))) return false;
        var agreed = candidates.Length == 1 ? plan.Points[candidates[0]] : new JourneyPoi(PoiKind.Destination, point);
        if (!plan.Circle!.Contains(agreed.Position)) return false;
        Follow(GuideOwner.Friend, new(d.Reference, agreed));
        return true;
    }

    private static bool SameSite(JourneyPoi a, JourneyPoi b) =>
        a.Kind == b.Kind && LiveJourney.Distance(a.Position, b.Position) < .008;

    private static bool ValidMeeting(MapIconGuide.Direction d, MeetingPoint meeting)
    {
        if (!ReferenceEquals(meeting.Reference, d.Reference) || d.Journey.Circle?.Contains(meeting.Point.Position) != true)
            return false;
        if (meeting.Point.Kind == PoiKind.Destination) return true;
        var map = d.Journey;
        var matches = Enumerable.Range(0, map.Points.Length).Where(i => SameSite(map.Points[i], meeting.Point)).ToArray();
        return matches is [var id] && !map.Completed.Contains(id) && !map.Excluded.ContainsKey(id) &&
            map.Circle.Contains(map.Points[id].Position);
    }

    private void Visit(MapIconGuide.Direction d)
    {
        var near = d.Journey.Nearby(d.ReferencePlayer);
        if (near < 0)
        {
            if (_visited is { } last && LiveJourney.Distance(d.ReferencePlayer, last.Position) > .023) _visited = null;
            return;
        }
        var site = d.Journey.Points[near];
        if (_visited is not null && SameSite(_visited, site)) return;
        _visited = site;
        _visit++;
    }

    private void Start(CoachMoment m, string key, JourneyPoi? destination = null)
    {
        if (key != _activeKey || destination != null && _destination != null && !SameSite(destination, _destination))
        {
            ClearRequest(keepPrompt: true);
            Proposal = null;
            _activeKey = key;
            _destination = destination;
        }
        if (!m.Map) { _explainUntil = default; return; }
        if (Paused) return;
        _travelKey = key;
        if (_introduced.Add(key) || _promptRequested) _explainUntil = m.Now.AddSeconds(6);
        _promptRequested = false;
    }

    private CoachDecision Block(CoachMoment m, CoachPriority priority, string action, string detail = "", JourneyStep? leg = null)
    {
        Interrupt();
        if (Owner == GuideOwner.Player && (priority is CoachPriority.Recovery or CoachPriority.Return || m.LevelLoss))
            Follow(GuideOwner.Friend);
        var title = priority switch
        {
            CoachPriority.Recovery => "先稳住", CoachPriority.Return => "先看安全圈", _ => "铁眼"
        };
        return new(m, priority, title, action)
        {
            Detail = detail, Leg = leg, Silent = priority == CoachPriority.Quiet || !m.Map && priority == CoachPriority.Orient
        };
    }

    internal CoachDecision Decide(CoachMoment m) => Decide(m, playing: false);
    internal CoachDecision InGame(CoachMoment m) => Decide(m, playing: true);

    private CoachDecision Decide(CoachMoment m, bool playing)
    {
        if (!Enabled || !m.Fresh) return Block(m, CoachPriority.Quiet, "等待当前画面");
        var n = m.Needs;
        var fix = m.Located ? m.Fix : null;
        var plan = fix?.Journey;
        if (Meeting is { } agreed && fix != null && !ValidMeeting(fix, agreed)) Follow(GuideOwner.Friend);
        if (n.Urgent || plan?.Returning == true)
        {
            var back = plan is { Returning: true } ? plan.Steps[0] : null;
            return Block(m, CoachPriority.Return, back is null ? "停止绕路，先看圈线" : "先回圈，沿途不接战",
                back is null ? "打开地图，核对自己和安全圈的位置。" : Bearing(fix!, back.Point) + "进圈，注意实际地形。", back);
        }
        if (n.Recovery)
            return Block(m, CoachPriority.Recovery, n.LowHealth ? "血量偏低，先脱离战斗" : "药瓶已空，先脱离战斗",
                "安全后到圈内赐福补药。教堂增加次数，赐福补满药瓶。");
        if (m.LevelLoss)
            return Block(m, CoachPriority.Recovery, "等级下降，先确认复活位置", "开图找蓝色箭头，再看圈线。");
        if (Paused) return Block(m, CoachPriority.Quiet, "普通提醒已暂停");
        if (!m.Map && m.Pinned)
            return new(m, CoachPriority.Site, "普通三头野兽 · 手动速查", "看剑和嘴，留体力闪避") { Detail = GladiusPractice.ShortHelp };
        if (Owner == GuideOwner.Friend && Meeting == null)
            return Following(m, null);
        if (fix is null || plan is null)
        {
            if (Owner == GuideOwner.Companion && m is { Map: false, Chest: { } chest } &&
                (m.Now - chest.ObservedAt).TotalSeconds is >= 0 and <= 30)
            {
                Interrupt();
                return new(m, CoachPriority.Site, "上次查看 · " + chest.Name, chest.Task) { CanMarkSite = true };
            }
            return Block(m, CoachPriority.Orient, m.Map ?
                m.Fix is { PlayerVisible: true } ? "缩小地图，先确认圈线" : "缩小地图，找到蓝色箭头" :
                "开图后再看下一站");
        }
        if (m.Map) Visit(fix);
        if (Owner == GuideOwner.Friend) return Following(m, fix);
        if (playing) return CurrentStop(m, fix);

        var at = plan.Nearby(fix.ReferencePlayer);
        var site = at >= 0 && plan.Circle!.Contains(plan.Points[at].Position) ? plan.Points[at] : null;
        var next = plan.Steps.FirstOrDefault();
        var kind = next is { Index: >= 0 } ? plan.Points[next.Index].Kind : (PoiKind?)null;
        var condition = $"{n.Level}/{(n.CanLevel ? "spend" : n.RuneGap > 0 ? "earn" : "unknown")}";
        if (Owner == GuideOwner.Player)
        {
            _loanVisit ??= _visit;
            if (_loanVisit != _visit || _proposalCondition != null && (n.RuneGap.HasValue || n.CanLevel) && _proposalCondition != condition ||
                _proposedSite != null && site != null && SameSite(_proposedSite, site))
            {
                Follow(GuideOwner.Friend);
                return Following(m, null);
            }
            if (n.RuneGap.HasValue || n.CanLevel) _proposalCondition ??= condition;
        }

        if (Owner == GuideOwner.Companion && site != null)
        {
            if (site.Kind == PoiKind.Church && !m.JustRefilled)
                return AtSite(m, site, "走到祭坛前，查看互动提示", "取圣杯可以增加药瓶次数。", "互动后看自己的药瓶次数，队友拿过也可以去看。");
            if (site.Kind is PoiKind.GreatChurch or PoiKind.Fort && !n.HasStoneswordKey && !plan.GaolVisitedWithKey)
                return AtSite(m, site, WaypointCoach.SearchAction(site.Kind == PoiKind.GreatChurch),
                    "拿到钥匙再考虑监牢。没找到就先走。", site.Kind == PoiKind.GreatChurch ?
                    "从祭坛旁边绕到后面，找宝箱。大教堂和加药次数的教堂是两种地方。" : "沿楼梯上到顶层看宝箱。敌人多就先走。");
            if (site.Kind == PoiKind.Evergaol && n.CanTryGaol && fix.Task is { } prison)
                return AtSite(m, site, prison.Action, "先看圈线和剩余药量，时间不够就走。", "在石像前确认是否要消耗石剑钥匙。");
        }
        if (Corrected && !n.CanLevel)
            return Block(m, CoachPriority.Orient, "按你看到的费用来", "先到游戏菜单核对。想重新计算时点「恢复估算」。");
        if (n.RuneGap is null && !n.CanLevel)
        {
            if (m.JustLeveled && site?.Kind == PoiKind.Grace)
                return Block(m, CoachPriority.Quiet, "等级已更新，先看圈线");
            return Block(m, CoachPriority.Orient, m.Estimates ? "先核对手里的卢恩" : "按游戏里的升级费用判断",
                m.Estimates ? "等等级和余额稳定，再打开地图。" : "可手动勾选「卢恩够升级」。");
        }
        if (plan.Endpoint >= 0 && Owner == GuideOwner.Companion)
            return ManualLeg(m, next);
        var here = n.CanLevel ? site?.Kind == PoiKind.Grace : site?.Kind is PoiKind.Camp or PoiKind.Ruins;
        var supported = n.CanLevel ? kind == PoiKind.Grace : kind is PoiKind.Camp or PoiKind.Ruins or PoiKind.Fort or PoiKind.GreatChurch;
        return Spending(m, condition, !here && supported ? next : null, here ? site : null);
    }

    // Compact play and the expanded itinerary explain the exact same stop.
    // Asking for detail never changes the optimizer or starts a lesson.
    private CoachDecision CurrentStop(CoachMoment m, MapIconGuide.Direction fix)
    {
        var needs = m.Needs;
        if (Corrected && !needs.CanLevel)
            return Block(m, CoachPriority.Orient, "按你看到的费用来", "升级估算已暂停。核对后可恢复。");
        if (IroneyeRoute.Read(fix, needs, m.JustLeveled, m.JustRefilled) is not { } stop)
            return Block(m, CoachPriority.Orient, fix.Lead, fix.Guidance);
        var here = stop.AtSite;
        var leg = stop.Leg;
        var id = leg?.Index ?? fix.Journey.Nearby(fix.ReferencePlayer);
        var poi = id >= 0 ? fix.Journey.Points[id] : null;
        var key = $"live/{_visit}/{id}/{needs.Level}/{needs.CanLevel}/{needs.HasStoneswordKey}/{needs.IroneyeGoal}/{stop.Action}";
        Start(m, key, poi);
        // The main line already shows either the shortfall or the balance left.
        var math = needs.Level is int level && needs.Runes is int amount && RuneBudget.ToNext(level) is { } cost
            ? (needs.CanLevel && stop.Why.Contains("卢恩") ? "" : $"现有{amount:N0}卢恩，") +
                $"从{level}升到{level + 1}级约需{cost:N0}卢恩。"
            : "";
        var extra = leg?.Skip.Length > 0 ? leg.Skip : stop.Here;
        if (needs.HasStoneswordKey && !needs.CanTryGaol && needs.CanLevel)
            extra = WaypointCoach.KeyCondition(needs) + "。";
        if (math.Length == 0) extra = leg?.Guidance ?? stop.Here;
        return new(m, here ? CoachPriority.Site : CoachPriority.Lesson, here ? poi?.Name ?? "到了附近" : "铁眼 · 下一站", stop.Action)
        {
            Key = key, Detail = stop.Why, Leg = leg, CanAsk = true, CanLocate = poi != null,
            CanCorrect = math.Length > 0, CanPlan = fix.Journey.HasNext, CanMarkSite = here || fix.Task?.Searched >= 0,
            Explanation = Question switch
            {
                CoachQuestion.Why => math + extra,
                CoachQuestion.Arrival => stop.Here,
                CoachQuestion.Landmark when poi != null => Landmark(fix, poi),
                _ => ""
            },
            Silent = !m.Map && key != _travelKey
        };
    }

    private static string Bearing(MapIconGuide.Direction d, NormalizedPoint p) =>
        LiveJourney.Bearing(d.ReferencePlayer, p).Split(' ')[^1];
    private static string Travel(MapIconGuide.Direction d, NormalizedPoint point, string name)
    {
        var direction = Bearing(d, point);
        return direction == "就在附近" ? name + "就在附近" :
            (direction.StartsWith('向') ? direction : "往" + direction) + "去" + name;
    }
    private static string Landmark(MapIconGuide.Direction fix, JourneyPoi point)
    {
        var where = Bearing(fix, point.Position) switch
        {
            "向东" => "右", "向西" => "左", "向北" => "上", "向南" => "下", "东北" => "右上",
            "西北" => "左上", "东南" => "右下", "西南" => "左下", _ => ""
        };
        if (where == "") return "就在蓝色箭头附近，放大地图核对图标。";
        var label = point.Kind == PoiKind.Destination ? "约定旗标" : point.Name + "图标";
        return $"从蓝色箭头往{where}看，找{label}。" +
            (MapViewLandmarks.Panel.Contains(fix.Mapping.Apply(point.Position)) ? "" : "在当前画面外，先缩小地图。");
    }

    private CoachDecision ManualLeg(CoachMoment m, JourneyStep? step)
    {
        if (step == null) return Block(m, CoachPriority.Orient, "核对手选终点和圈线");
        var key = $"manual/{_visit}/{step.Index}/{m.Needs.Level}";
        Start(m, key, m.Fix!.Journey.Points[step.Index]);
        if (Preference != CoachHelp.Direct && !_once)
            return new(m, CoachPriority.Lesson, "已保留手选终点", Preference == CoachHelp.Clue ?
                "途中要先升级吗？" : "这段路你来选")
            {
                Key = key, Topic = CoachPreferences.Topic, Help = Preference, CanReveal = true,
                Silent = !m.Map || Preference == CoachHelp.Independent || m.Now >= _explainUntil
            };
        return new(m, CoachPriority.Lesson, "手选终点", Travel(m.Fix!, step.Point, step.Name))
        {
            Key = key, Leg = step, Silent = !m.Map && key != _travelKey, CanPlan = true,
            CanAsk = true, CanLocate = true, Explanation = Question switch
            {
                CoachQuestion.Landmark => Landmark(m.Fix!, m.Fix!.Journey.Points[step.Index]),
                CoachQuestion.Arrival => step.Action, CoachQuestion.Why => step.Why, _ => ""
            }
        };
    }

    private CoachDecision AtSite(CoachMoment m, JourneyPoi site, string action, string reason, string where)
    {
        var key = $"site/{_visit}/{site.Kind}/{m.Needs.HasStoneswordKey}";
        Start(m, key);
        return new(m, CoachPriority.Site, site.Name, action)
        {
            Key = key, Topic = "site", Detail = m.Map && m.Now < _explainUntil ? reason : "",
            CanAsk = true, CanLocate = true, CanMarkSite = true,
            Explanation = Question switch { CoachQuestion.Why => reason, CoachQuestion.None => "", _ => where },
            Silent = !m.Map && key != _travelKey
        };
    }
}
