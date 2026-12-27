using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

// Nothing in this rehearsal knows a live window, a relic collection, a save
// file or an OCR reader. Public examples are hand-authored situations.
internal sealed class CoachPractice
{
    private static readonly CaptureIdentity Example = new("lesson", "ironeye", 0, 1280, 720);
    internal ExpeditionCoach Session { get; } = new();
    internal int Chapter { get; private set; }
    internal bool Ended { get; private set; }
    internal bool AtGrace => _at == 1 && Chapter == 0 && !Ended;
    internal bool AtChurch => _at == 3 && Chapter == 1;
    internal int Funds { get; private set; }
    internal int Level { get; private set; }
    internal string Reply { get; private set; } = "";
    internal CoachDecision? View { get; private set; }
    internal MapIconGuide.Direction Map { get; private set; } = null!;
    internal string Situation => Chapter switch
    {
        0 when Ended => "刚刚模拟升了一级。换一局，试试和朋友一起走。",
        0 when AtGrace => "你到了赐福旁。在菜单里核对花费，再决定是否升级。",
        0 => "你在大教堂拿到了石剑钥匙。点地图上的地点，选你想先去的一站。",
        1 when AtChurch => "你到了教堂。朋友已经走了，这个圣杯可以先不拿。",
        1 when Session.Meeting != null => "蓝旗是你们约好的地点。跟朋友走，看看到了要做什么。",
        1 => "朋友说「我们在普通教堂集合」。点地图标出约定地点，或用右侧的按钮。",
        _ when Ended => "这段已经交回朋友。换一张图，再按自己的余额想一想。",
        _ => "朋友问「下一站你想去哪儿？」先说你的想法，想核对时再看建议。"
    };
    private int _at, _round, _layout;
    private bool _solo;
    private long _revision;
    private DateTimeOffset Now => DateTimeOffset.UnixEpoch.AddDays(1).AddSeconds(_revision);
    private static readonly NormalizedPoint Origin = new(.72, .55);

    internal CoachPractice()
    {
        Session.Enable(true);
        Begin(0);
    }

    internal void Begin(int chapter, bool alternate = false, bool solo = false)
    {
        Chapter = chapter;
        _solo = solo && chapter == 2;
        Ended = false;
        _layout = alternate ? 1 - _layout : 0;
        _round++;
        _revision++;
        Reply = "";
        _at = chapter == 0 ? 0 : -1;
        Level = 2;
        Funds = Chapter switch { 0 => 11302, 1 => 5000, _ => _layout == 0 ? 5000 : 9000 };
        Session.Reset();
        if (_solo) Session.Choose(CoachHelp.Independent);
        else if (chapter > 0) Session.Follow(chapter == 1 ? GuideOwner.Friend : GuideOwner.Player);
        var route = new LiveJourney
        {
            Circle = new(Origin, .097, Manual: true),
            Points = chapter == 0 ?
                [new(PoiKind.GreatChurch, Origin), new(PoiKind.Grace, new(.72, .434)),
                    new(PoiKind.Camp, new(.657, .537)), new(PoiKind.Church, new(.777, .611)),
                    new(PoiKind.Evergaol, new(.687, .665))] :
                _solo ? SoloPractice.Layout(_layout) : _layout == 0 ?
                [new(PoiKind.GreatChurch, new(.676, .635)), new(PoiKind.Grace, new(.77, .46)),
                    new(PoiKind.Camp, new(.664, .476)), new(PoiKind.Church, new(.782, .611))] :
                [new(PoiKind.GreatChurch, new(.764, .461)), new(PoiKind.Grace, new(.66, .584)),
                    new(PoiKind.Camp, new(.77, .638)), new(PoiKind.Church, new(.688, .431))]
        };
        Map = new(Origin, Origin, route) { ReferencePlayer = Origin };
        Refresh();
    }
    internal void Refresh()
    {
        if (Ended) { View = null; return; }
        _revision++;
        Session.AcceptConfirmed(Example, _round, Level, Funds, Now, false);
        var opt = new LiveSettings { Character = "铁眼", CurrentLevel = Level, PartyKnown = true, TeamPlay = Chapter != 0 && !_solo,
            Nightlord = GladiusPractice.Nightlord, Kit = Chapter == 0 ? [StoneswordKey.Name] : [] };
        var advice = BuildGuide.Rank(opt, []);
        var can = !Session.Corrected && RuneBudget.EstimateGap(Level, Funds) == 0;
        var needs = JourneyNeeds.FromBuild(opt, advice, true, true, Level, 4, false) with
        {
            CoachSpending = true, Runes = Session.Corrected ? null : Funds, EstimatedLevel = can, CanLevel = can
        };
        var here = _at < 0 ? Origin : Map.Journey.Points[_at].Position;
        Map = (Map with { Player = here, ReferencePlayer = here, LastPlayerAt = Now, CircleAt = Now }).Plan(needs, Now);
        View = Session.Decide(new(Example, _round, _revision, _revision, Now, Now, needs, Map, true)
        {
            BalanceAt = Now, LevelAt = Now, FlasksAt = Now
        });
    }

    internal void Pick(int index)
    {
        if (Ended || View == null || index < 0 || index >= Map.Journey.Points.Length) return;
        var point = Map.Journey.Points[index];
        if (Chapter == 0)
        {
            Reply = point.Kind switch
            {
                PoiKind.Grace => "到了赐福，看看升一级要多少。",
                PoiKind.Camp => "去营地还能攒卢恩。手里这些，已经够升一级了吗？",
                PoiKind.Church => "教堂能增加药瓶次数。想把手里的卢恩换成等级，再看看别的地点。",
                PoiKind.Evergaol => "钥匙先留着。我们才 2 级，先别挑战监牢。",
                _ => "你已在大教堂拿到钥匙。接下来想拿卢恩做什么？"
            };
            if (point.Kind == PoiKind.Grace) _at = 1;
        }
        else if (Chapter == 1)
        {
            if (Session.Owner == GuideOwner.Companion) Session.Follow(GuideOwner.Friend);
            if (Session.Meeting?.Point == point && point.Kind == PoiKind.Church) _at = index;
            else if (Session.Meet(View.Input, point.Position)) _at = -1;
            Reply = point.Kind == PoiKind.Church ? "" : "你标的是" + point.Name + "。朋友刚才说的是普通教堂，可以换标。";
        }
        else
        {
            if (Session.Owner == GuideOwner.Player && point.Kind is PoiKind.Grace or PoiKind.Camp)
            {
                Session.Suggest(point.Kind == PoiKind.Grace ? SpendChoice.Spend : SpendChoice.Earn, View);
                Reply = "";
            }
            else Reply = "可以先说说你想在这里做什么，再拿自己的余额对照一下。";
        }
        Refresh();
    }

    internal void MoveToChurch()
    {
        if (Session.Meeting?.Point.Kind == PoiKind.Church) Pick(3);
    }
    internal void Spend()
    {
        if (!AtGrace || RuneBudget.ToNext(Level) is not int cost || Funds < cost || Session.Corrected) return;
        Funds -= cost; Level++; _revision++;
        Session.AcceptConfirmed(Example, _round, Level, Funds, Now, true);
        Session.Finish();
        Ended = true;
        Reply = $"模拟花了 {cost:N0} 卢恩，还剩 {Funds:N0}。";
        View = null;
    }
    internal void Compare()
    {
        if (Chapter != 2 || View is not { CanCompare: true } || Session.Proposal == null) return;
        if (!Session.Compare(View)) return;
        Refresh();
        Reply = View?.Comparison ?? "";
    }

    internal void PanelChanged()
    {
        Reply = "";
        if (Chapter == 1 && Session.Owner == GuideOwner.Player) { Begin(2); return; }
        if (Chapter == 2 && Session.Owner == GuideOwner.Friend)
        {
            Ended = true;
            Session.Finish();
        }
        Refresh();
    }
}
