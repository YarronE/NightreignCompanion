using System.Collections.Immutable;

namespace NightreignCompanion.App;

// Two independent maps. Keep answers in this window only, and do not show
// the first comparison as a hint on the second map.
internal sealed class SoloPractice
{
    internal sealed record Example(SpendChoice Choice, CoachDecision Answer);
    private readonly CoachPractice _scene = new();
    private readonly List<Example> _answers = [];
    internal bool RichFirst { get; }
    internal bool Reviewing => _answers.Count == 2;
    internal int Index { get; private set; }
    internal SpendChoice? Choice { get; private set; }
    internal string Note { get; private set; } = "";
    internal CoachDecision View => Reviewing ? _answers[Index].Answer : _scene.View!;
    internal MapIconGuide.Direction Map => View.Input.Fix!;
    internal Example Answer(int index) => _answers[index];

    internal SoloPractice(bool richFirst)
    {
        RichFirst = richFirst;
        _scene.Begin(2, richFirst, solo: true);
    }

    internal static ImmutableArray<JourneyPoi> Layout(int layout) => layout == 0 ?
        [new(PoiKind.Grace, new(.65, .525)), new(PoiKind.Camp, new(.714, .681)),
            new(PoiKind.Church, new(.783, .593)), new(PoiKind.GreatChurch, new(.747, .433))] :
        [new(PoiKind.Grace, new(.790, .576)), new(PoiKind.Camp, new(.738, .427)),
            new(PoiKind.Church, new(.681, .655)), new(PoiKind.GreatChurch, new(.656, .493))];

    internal void Pick(int id)
    {
        if (Reviewing || id < 0 || id >= Map.Journey.Points.Length) return;
        var point = Map.Journey.Points[id];
        if (point.Kind is PoiKind.Camp or PoiKind.Grace)
            Select(point.Kind == PoiKind.Grace ? SpendChoice.Spend : SpendChoice.Earn);
        else
        {
            Choice = null;
            Note = "你想去" + point.Name + "。如果先考虑升到 3 级，你打算先升级还是攒卢恩？";
        }
    }
    internal void Select(SpendChoice choice)
    {
        if (Reviewing) return;
        Choice = choice;
        Note = choice == SpendChoice.Spend ? "你选了先去赐福。" : "你选了先攒卢恩。";
    }
    internal void Help(CoachHelp mode)
    {
        if (Reviewing) return;
        _scene.Session.Choose(mode);
        _scene.Refresh();
    }
    internal void Next()
    {
        if (Reviewing || Choice is not { } choice) return;
        Help(CoachHelp.Independent);
        _scene.Session.Suggest(choice, View);
        if (!_scene.Session.Compare(View)) return;
        _scene.Refresh();
        _answers.Add(new(choice, View));
        Choice = null;
        Note = "";
        if (Reviewing) Index = 0;
        else
        {
            Index = 1;
            _scene.Begin(2, alternate: true, solo: true);
        }
    }
    internal void Inspect(int index)
    {
        if (Reviewing && index is 0 or 1) Index = index;
    }
}
