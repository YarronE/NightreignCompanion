using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal enum GuideOwner { Companion, Friend, Player }
internal enum CoachQuestion { None, Why, Landmark, Arrival }
internal enum CoachPriority { Quiet, Orient, Lesson, Site, Meeting, Recovery, Return }
internal enum SpendChoice { Spend, Earn }

internal sealed record MeetingPoint(MapViewLandmarks? Reference, JourneyPoi Point);
internal sealed record CoachMoment(CaptureIdentity Source, long Outing, long Revision, long Context,
    DateTimeOffset At, DateTimeOffset Now, JourneyNeeds Needs, MapIconGuide.Direction? Fix, bool Map)
{
    internal bool LevelLoss { get; init; }
    internal bool Pinned { get; init; }
    internal bool JustLeveled { get; init; }
    internal bool JustRefilled { get; init; }
    internal bool Estimates { get; init; } = true;
    internal DateTimeOffset BalanceAt { get; init; }
    internal DateTimeOffset LevelAt { get; init; }
    internal DateTimeOffset FlasksAt { get; init; }
    internal DateTimeOffset? ReserveAt { get; init; }
    internal ChestRecall? Chest { get; init; }
    internal bool Fresh => (Now - At).TotalSeconds is >= 0 and <= 2.5;
    internal bool Located => Fix is { Journey.Circle: not null } d && d.CanGuideAt(Now);
    internal DateTimeOffset Expiry
    {
        get
        {
            var end = At.AddSeconds(2.5);
            void Until(DateTimeOffset t) { if (t >= Now && t < end) end = t; }
            if (Needs.Runes.HasValue) Until(BalanceAt.AddSeconds(4));
            if (Needs.Level.HasValue) Until(LevelAt.AddSeconds(90));
            if (Needs.Flasks.HasValue) Until(FlasksAt.AddSeconds(20));
            if (ReserveAt is { } due) Until(due);
            if (Located && Fix is { } d)
            {
                Until(d.LastPlayerAt.AddSeconds(20));
                if (d.Journey.Circle is { Manual: false }) Until(d.CircleAt.AddSeconds(6));
            }
            return end;
        }
    }
}

// A single authorized view. The unabridged itinerary stays in the planner.
// Renderers receive only this leg or the separate, player-chosen flag.
internal sealed record CoachDecision(CoachMoment Input, CoachPriority Priority, string Title, string Action)
{
    internal string Detail { get; init; } = "";
    internal string Comparison { get; init; } = "";
    internal string Facts { get; init; } = "";
    internal string Explanation { get; init; } = "";
    internal string Key { get; init; } = "";
    internal string Topic { get; init; } = "";
    internal CoachHelp Help { get; init; }
    internal JourneyStep? Leg { get; init; }
    internal JourneyPoi? Flag { get; init; }
    internal bool CanAsk { get; init; }
    internal bool CanLocate { get; init; }
    internal bool CanCorrect { get; init; }
    internal bool CanReveal { get; init; }
    internal bool CanCompare { get; init; }
    internal bool CanPlan { get; init; }
    internal bool CanMarkSite { get; init; }
    internal bool Silent { get; init; }
    internal DateTimeOffset Expires => Input.Expiry;
    internal bool Urgent => Priority is CoachPriority.Return or CoachPriority.Recovery;

    internal MapIconGuide.Direction Filter(MapIconGuide.Direction source) => source with
    {
        Coaching = true, Meeting = Flag, PreviousStops = [],
        PlayerVisible = source.PlayerVisible && Input.Fix?.PlayerVisible == true &&
            (Input.Now - source.LastPlayerAt).TotalSeconds is >= 0 and <= 20,
        NeedsBoundary = source.NeedsBoundary || !Input.Located,
        Destination = Leg is { } leg ? source.Mapping.Apply(leg.Point) : source.Player,
        Journey = source.Journey with { Steps = Leg is null ? [] : [Leg], Objective = Title, Reason = Detail, Readiness = Facts }
    };
}

internal sealed partial class ExpeditionCoach
{
    internal bool Enabled { get; private set; }
    internal CoachHelp? Saved { get; private set; }
    internal CoachHelp Preference { get; private set; }
    internal GuideOwner Owner { get; private set; }
    internal MeetingPoint? Meeting { get; private set; }
    internal SpendChoice? Proposal { get; private set; }
    internal CoachQuestion Question { get; private set; }
    internal bool Paused { get; private set; }
    internal bool Corrected => _conflict.HasValue;
    internal bool Revealed => _once;
    internal string? Recap { get; private set; }
    internal int Introductions => _introduced.Count;
    private readonly HashSet<string> _introduced = [];
    private readonly CoachPreferences _preferences;
    private (int Level, bool Enough, DateTimeOffset At)? _conflict;
    private (CaptureIdentity Source, long Outing, int Level, DateTimeOffset At)? _before;
    private (int From, int To)? _increase;
    private string _activeKey = "", _travelKey = "";
    private DateTimeOffset _explainUntil;
    private bool _once, _separated, _offeredClue, _promptRequested;
    private int _handoff, _visit;
    private JourneyPoi? _visited;
    private string? _proposalCondition;
    private JourneyPoi? _proposedSite, _destination;
    private int? _loanVisit;
    private bool _comparing;

    internal ExpeditionCoach(CoachPreferences? preferences = null)
    {
        _preferences = preferences ?? new(null);
        Saved = _preferences.Read();
        Preference = Saved ?? CoachHelp.Direct;
    }

    internal void Enable(bool value)
    {
        if (Enabled == value) return;
        Reset();
        Enabled = value;
    }

    internal void Reset(bool keepRecap = false)
    {
        if (!keepRecap) Recap = null;
        _introduced.Clear();
        _before = null;
        _increase = null;
        _conflict = null;
        _visited = null;
        _visit = _handoff = 0;
        Preference = Saved ?? CoachHelp.Direct;
        Follow(GuideOwner.Companion);
    }

    internal void Choose(CoachHelp mode)
    {
        Preference = mode;
        Paused = false;
        ClearRequest();
        Proposal = null;
        _proposedSite = null;
        _promptRequested = true;
        _travelKey = "";
    }
    internal bool Remember(CoachHelp? mode)
    {
        if (!_preferences.Save(mode)) return false;
        Saved = mode;
        Choose(mode ?? CoachHelp.Direct);
        return true;
    }

    internal void Follow(GuideOwner owner, MeetingPoint? meeting = null, bool separated = false)
    {
        Owner = owner;
        Meeting = owner == GuideOwner.Friend ? meeting : null;
        Proposal = null;
        _loanVisit = null;
        _proposedSite = null;
        _proposalCondition = null;
        _offeredClue = false;
        _separated = separated;
        _handoff++;
        Paused = false;
        Interrupt();
    }

    internal void Interrupt()
    {
        ClearRequest();
        _travelKey = _activeKey = "";
        _destination = null;
        Proposal = null;
    }
    private void ClearRequest(bool keepPrompt = false)
    {
        if (!keepPrompt) _promptRequested = false;
        Question = CoachQuestion.None;
        _once = _comparing = false;
        _explainUntil = default;
    }

    internal void Ask(CoachQuestion question)
    {
        Question = question == Question ? CoachQuestion.None : question;
    }

    internal void Reveal()
    {
        Paused = false;
        _once = _promptRequested = true;
        Question = CoachQuestion.None;
    }

    internal void Clue()
    {
        _offeredClue = true;
        Paused = false;
        ClearRequest();
        _promptRequested = true;
    }

    internal void Pause(bool value)
    {
        Paused = value;
        ClearRequest();
        _promptRequested = !value;
        _travelKey = "";
    }

    internal void Suggest(SpendChoice choice, CoachDecision current)
    {
        if (!current.CanCompare || current.Key != _activeKey) return;
        Proposal = choice;
        var map = current.Input.Fix?.Journey;
        _proposedSite = map is { Next: >= 0 } && (choice == SpendChoice.Spend ?
            map.Points[map.Next].Kind == PoiKind.Grace : ExpeditionRoute.IsRuneSite(map.Points[map.Next]))
            ? map.Points[map.Next] : null;
        ClearRequest();
    }

    internal bool Compare(CoachDecision current)
    {
        if (Proposal is null || current.Key != _activeKey || !current.CanCompare || current.Input.Needs.RuneGap == null)
            return false;
        Reveal();
        _comparing = true;
        Question = CoachQuestion.Why;
        return true;
    }

    internal bool Reject(CoachDecision current)
    {
        var input = current.Input;
        if (!current.CanCorrect || input.Needs is not { Level: int level, RuneGap: int gap }) return false;
        _conflict = (level, gap == 0, input.BalanceAt);
        _before = null;
        Interrupt();
        if (Owner == GuideOwner.Player) Follow(GuideOwner.Friend);
        return true;
    }
    internal void RestoreEstimate() { _conflict = null; Interrupt(); }

    // A second OCR revision, or a fluctuation on the same side of the price,
    // is not a reason to contradict the player.
    internal void Accept(CaptureIdentity source, long outing, RunReadings read, DateTimeOffset now, bool estimates)
    {
        if (!Enabled || !read.BelongsTo(source) || read.Level is not int level || read.LevelAt != now) return;
        var funds = estimates && read.RunesAt == now ? read.RecentRunes(now, level) : null;
        AcceptConfirmed(source, outing, level, funds, now, read.LevelUpAt == now);
    }

    // The isolated walkthrough supplies explicitly simulated observations here.
    internal void AcceptConfirmed(CaptureIdentity source, long outing, int level, int? funds, DateTimeOffset now, bool increased)
    {
        var gap = RuneBudget.EstimateGap(level, funds);
        if (_conflict is { } old && now > old.At && (level != old.Level || gap.HasValue && (gap == 0) != old.Enough))
            RestoreEstimate();
        if (_before is { } before && (before.Source != source || before.Outing != outing || level < before.Level))
            _before = null;
        if (_before is { } start && level > start.Level && increased && now > start.At)
        {
            _increase ??= (start.Level, level);
            _before = null;
        }
        if (!Corrected && gap == 0 && _increase is null) _before ??= (source, outing, level, now);
    }
    internal void Finish()
    {
        Recap = Enabled && _increase is { } change ? $"{change.From} 级 → {change.To} 级" : null;
        Reset(keepRecap: true);
    }
    internal void DismissRecap() => Recap = null;
}
