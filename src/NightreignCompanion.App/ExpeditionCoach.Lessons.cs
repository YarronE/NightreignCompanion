namespace NightreignCompanion.App;

internal sealed partial class ExpeditionCoach
{
    private CoachDecision Following(CoachMoment m, MapIconGuide.Direction? d)
    {
        if (Meeting is not { } meeting || d is null)
        {
            var ask = $"follow/{_handoff}";
            Start(m, ask);
            return new(m, CoachPriority.Meeting, "朋友带路", _separated ?
                "请朋友再标一下集合点" : "先看朋友在游戏里的标记")
            {
                Key = ask, CanAsk = true, Silent = !m.Map || m.Now >= _explainUntil,
                Explanation = Question == CoachQuestion.None ? "" :
                    _separated ? "可以问「我跟丢了，下一个点能再标一下吗？」" : "有约定地点时，右键点地图。只在这台电脑上显示。"
            };
        }
        var p = meeting.Point;
        var name = p.Kind == PoiKind.Destination ? "约定地点" : p.Name;
        var here = d.Journey.Nearby(d.ReferencePlayer);
        var nearby = p.Kind == PoiKind.Destination ? LiveJourney.Distance(p.Position, d.ReferencePlayer) <= .009 :
            here >= 0 && SameSite(d.Journey.Points[here], p);
        var altar = nearby && p.Kind == PoiKind.Church && !m.JustRefilled;
        var key = $"meeting/{_handoff}/{nearby}/{altar}";
        Start(m, key);
        var lead = altar ? "找祭坛，查看互动提示" : nearby ? "到了约定地点，先等队友" : $"跟队去{name}";
        var reason = p.Kind == PoiKind.Church ? "走到祭坛前，看你自己的互动提示。拿到圣杯后再核对药瓶次数。" :
            "这里只是约定的会合地点。看游戏里的标记，跟朋友确认下一步。";
        return new(m, CoachPriority.Meeting, "集合 · " + name, lead)
        {
            Key = key, Flag = p, CanAsk = true, CanLocate = true,
            Detail = !nearby && m.Map && m.Now < _explainUntil ? "看蓝旗，路上听朋友的。" : "",
            Explanation = Question switch { CoachQuestion.None => "", CoachQuestion.Landmark when !nearby => Landmark(d, p), _ => reason },
            Silent = !m.Map && (!nearby || key != _travelKey)
        };
    }

    private CoachDecision Spending(CoachMoment m, string condition, JourneyStep? leg, JourneyPoi? reached)
    {
        var d = m.Fix!;
        var n = m.Needs;
        var proposing = Owner == GuideOwner.Player;
        var arrived = reached != null;
        var key = $"spend/{Owner}/{_visit}/{condition}/{leg?.Name}/{arrived}/{n.HasStoneswordKey}";
        var local = leg != null ? d.Journey.Points[leg.Index] : null;
        Start(m, key, local);
        var mode = _once ? CoachHelp.Direct : !proposing ? Preference : _offeredClue ? CoachHelp.Clue : CoachHelp.Independent;
        var enough = n.CanLevel;
        var at = reached?.Name ?? local?.Name ?? "";
        var facts = "你已确认卢恩够升级";
        var math = "按你确认的余额判断。最终费用看赐福菜单。";
        if (n.Level is int level && n.Runes is int amount && RuneBudget.ToNext(level) is { } cost)
        {
            facts = $"{level} 级    ·    {amount:N0} 卢恩    ·    升一级约需 {cost:N0}";
            math = enough ? $"手里有 {amount:N0} 卢恩，升一级约花 {cost:N0}，还剩 {amount - cost:N0}。" :
                $"手里有 {amount:N0} 卢恩，升一级约需 {cost:N0}，还差 {cost - amount:N0}。";
            math += "实际费用看赐福菜单。";
        }
        var clue = "手里的卢恩，够升一级吗？";
        var lead = arrived ? enough ? "在赐福休整，核对升级费用" : $"{at}附近，先看有没有落单的小怪" :
            leg == null ? enough ? "开图找圈内赐福" : "先看附近有没有落单的小怪" :
            (enough && n.HasStoneswordKey ? "钥匙先留着，" : "") + Travel(d, leg.Point, enough ? at : at + "外围");
        var reason = enough ? "够升一级，先把卢恩换成等级。" : "卢恩还不够。只打能单独引出来的小怪，不好打就走。";
        if (leg == null && !arrived)
            reason = enough ? "卢恩够升一级。还没定位到合适的赐福。" : "还不够升级。看不清敌人就先别接战。";
        var arrival = enough ? "在赐福菜单确认费用，升级后看自己的等级。" : "从外围观察。能单独引出来再打，之后看卢恩够不够。";
        var explain = Question switch
        {
            CoachQuestion.Why => math,
            CoachQuestion.Arrival => arrival,
            CoachQuestion.Landmark => local != null ? Landmark(d, local) :
                !arrived ? "缩小地图，先确认自己和圈线。" : enough ?
                    "就在蓝色箭头附近，走到赐福旁看互动提示。" : $"看蓝色箭头附近的{at}图标，留在外围就行。",
            _ => ""
        };
        var assisted = mode == CoachHelp.Direct;
        var title = proposing ? "我来提议下一站" : "铁眼 · " + ModeName(mode);
        var answer = mode switch
        {
            CoachHelp.Clue => clue,
            CoachHelp.Independent => proposing ? "这一站，你想怎么跟朋友说？" : "这一站你来选",
            _ => lead
        };
        if (!proposing && Proposal is { } attempt && !assisted)
        {
            answer = attempt == SpendChoice.Spend ? "你想先去赐福" : "你想先攒卢恩";
            explain = "想听建议时，再对照你的选择。";
        }
        if (proposing && Proposal is { } proposal && !assisted)
        {
            var say = proposal == SpendChoice.Spend ? "我想先去赐福，看看能不能升级。" : "我想先打外围的小怪，攒点卢恩。";
            answer = "可以跟朋友说";
            explain = Question == CoachQuestion.None ? "“" + say + "”" : explain;
        }
        if (proposing && assisted)
        {
            var sentence = enough ? "我这边够升一级，能先去赐福吗？" : "我还不够升级，能先打外围的小怪吗？";
            if (Question == CoachQuestion.None) explain = "可以说「" + sentence + "」";
        }

        var comparison = !_comparing || Proposal is null ? "" : (Proposal, enough) switch
        {
            (SpendChoice.Spend, true) => "你选了赐福，正好能先升这一级。",
            (SpendChoice.Earn, false) => "先攒卢恩可以。看看外围有没有能单独引出来的小怪。",
            (SpendChoice.Spend, false) => "赐福能补药。想升级，还得再攒一点。",
            _ => "继续打也行。先升一级，可以少带些卢恩去冒险。"
        };

        // Walking never starts a new lesson, including when the balance changes.
        // Facts in independent mode are rendered only on the explicitly opened panel.
        var show = m.Map || assisted && _travelKey == key && (leg != null || arrived);
        return new(m, CoachPriority.Lesson, title, answer)
        {
            Key = key, Topic = CoachPreferences.Topic, Help = mode,
            Facts = facts, Explanation = explain, Comparison = comparison,
            Detail = m.Map && assisted && (m.Now < _explainUntil || _once) ? reason : "",
            Leg = assisted && show ? leg : null,
            CanReveal = !assisted, CanAsk = assisted, CanLocate = assisted,
            CanCorrect = n.RuneGap.HasValue, CanPlan = !proposing && assisted && d.Journey.HasNext,
            CanCompare = !arrived && n.RuneGap.HasValue && (!assisted || proposing),
            CanMarkSite = !proposing && arrived && assisted,
            Silent = !show || mode == CoachHelp.Independent || mode == CoachHelp.Clue && m.Now >= _explainUntil
        };
    }
}
