using System.IO;
using System.Windows;
using System.Windows.Controls;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private OutingFixture ReadyLesson()
    {
        ResetExpedition();
        _settings = new() { Character = "铁眼", AutoRole = false, Temporary = true, Nightlord = GladiusPractice.Nightlord,
            Kit = [StoneswordKey.Name] };
        _returnBy = null; _autoRunes = true; _preparation = Preparation.None;
        _runEndObserved = false;
        _coach.Enable(true);
        _coach.Choose(CoachHelp.Direct);
        _owned.Clear();
        _mapDirection = _lastMapDirection = null;
        _party.ManualTeam = false;
        var sim = new OutingFixture(this);
        _owned.Add(sim.Item("主手"));
        sim.Feed(2, 4, 9000);
        return sim;
    }

    private void CheckGuidance(Action<bool, string> check)
    {
        var sim = ReadyLesson();
        var m = sim.MapMoment();
        var first = _coach.Decide(m);
        var firstMap = first.Filter(m.Fix!);
        var firstCard = CoachCard(first);
        check(first is { Leg.Name: "赐福", CanPlan: true, Detail.Length: > 0 } && first.Action.Contains("北") &&
            firstMap.Geometry(1).Projection.Segments.Length == 1 && firstMap.Geometry(1).Marks.Length == 2 &&
            firstCard.Route?.Length == 1 && firstCard.Body == first.Action && m.Fix!.Journey.Steps.Length > 1,
            "9000 at level 2 selects a single northern grace in the card and geometry without deleting the full itinerary");
        _coach.Ask(CoachQuestion.Why);
        check(_coach.Decide(m).Explanation.Contains($"{1078:N0}"), "the current ordinary price leaves 1078");
        var edit = _correction.Text = "未输入完";
        for (var i = 1; i <= 61; i++)
        {
            sim.Feed(2, 4, 9000, 1);
            m = sim.MapMoment();
            first = _coach.Decide(m);
        }
        check(_coach.Introductions == 1 && first.Detail == "" && first.Explanation.Contains($"{1078:N0}") &&
            _correction.Text == edit, "61 refreshes at 300 ms give one introduction, preserving a requested reason and pending text");
        sim.Feed(2, 4, 9004);
        m = sim.MapMoment();
        check(_coach.Decide(m).Explanation.Contains($"{1082:N0}") && _coach.Introductions == 1,
            "small balance changes update the arithmetic without repeating the lesson");
        _coach.Interrupt();
        check(_coach.Decide(m) is { Detail: "", Explanation: "" } && _coach.Introductions == 1,
            "a menu dropout cannot replay an unsolicited explanation");
        _coach.Choose(CoachHelp.Clue);
        var clue = _coach.Decide(m);
        check(!clue.Silent && _coach.Introductions == 1, "a requested clue is visible even after the original explanation expired");
        sim.Feed(2, 4, 9004, 21);
        m = sim.MapMoment();
        check(_coach.Decide(m) is { Silent: true, Priority: CoachPriority.Lesson } && _coach.Introductions == 1,
            "a requested clue expires without creating a new unsolicited lesson");
        var clues = clue.Filter(m.Fix!).Geometry(1);
        check(clue is { CanPlan: false, Leg: null, CanLocate: false } && !clue.Action.Contains("赐福") &&
            clues.Projection.Segments.IsEmpty && clues.Marks.Length == 1 && CoachCard(clue).Route is not { Length: > 0 } &&
            CoachCard(_coach.Decide(m with { Map = false })) is { Silent: true, Pin: null },
            "a clue reveals neither the selected stop nor its alternate, gold line, ordered list or compass pin");
        _coach.Choose(CoachHelp.Independent);
        var quiet = _coach.Decide(m);
        check(quiet is { Leg: null, Silent: true, CanPlan: false } && quiet.Facts.Contains($"{7922:N0}") &&
            !quiet.Facts.Contains("够"), "self-directed view keeps the comparison neutral");
        _coach.Suggest(SpendChoice.Earn, quiet);
        var pick = _coach.Decide(m);
        check(pick is { Leg: null, Comparison: "" } && _coach.Compare(pick) &&
            _coach.Decide(m).Comparison.Contains("少带"), "a solo player can choose first and explicitly compare the trade-off");
        _coach.Reveal();
        var once = _coach.Decide(m);
        var field = CoachCard(_coach.Decide(m with { Map = false }));
        check(once.Leg?.Name == "赐福" && _coach.Preference == CoachHelp.Independent &&
            field.Pin?.Name == once.Leg.Name, "a direct request lends one bearing across map close without changing the saved mode");

        var other = sim.Map with { Points = [new(PoiKind.Grace, new(.792, .548)), new(PoiKind.Camp, new(.665, .496)),
            new(PoiKind.Ruins, new(.95, .669)), new(PoiKind.Township, new(.77, .532))] };
        sim.Feed(2, 4, 5000);
        var poor = sim.MapMoment(other);
        check(_coach.Decide(poor) is { Leg: null, Help: CoachHelp.Independent } && !_coach.Revealed,
            "a changed price band retires one-shot guidance");
        _coach.Choose(CoachHelp.Direct);
        var earn = _coach.Decide(poor);
        check(earn.Leg?.Name == "营地" && earn.Input.Fix?.Journey.NextName == "营地" &&
            earn.Input.Fix.Journey.Circle!.Contains(earn.Leg.Point), "a short purse favors a reachable in-circle earning opportunity on another map");
        _coach.Ask(CoachQuestion.Why);
        check(_coach.Decide(poor).Explanation.Contains($"{2922:N0}"), "the new calculation is short by 2922");
        var camp = sim.MapMoment(other, other.Points[1].Position);
        var local = _coach.Decide(camp);
        check(local is { Leg: null, CanMarkSite: true, Explanation: "" } && local.Action.Contains("落单") &&
            local.Detail.Contains("不好打就走") && camp.Fix!.Journey.Completed.IsEmpty &&
            CoachCard(_coach.Decide(camp with { Map = false })) is { Pin: null, Silent: false },
            "near the camp, consider a single enemy without presuming a clear or rushing to the next stop");
        _coach.Ask(CoachQuestion.Landmark);
        check(_coach.Decide(camp).Explanation.Contains("营地") && !_coach.Decide(camp).Explanation.Contains("赐福"),
            "an earning site has its own landmark");
        _coach.Choose(CoachHelp.Independent);
        check(_coach.Decide(camp) is { Leg: null, Silent: true, CanMarkSite: false },
            "arriving near a camp cannot leak the choice in independent mode");
        sim.Feed(2, 4, 9000);
        _coach.Choose(CoachHelp.Direct);
        check(_coach.Decide(sim.MapMoment(other, other.Points[1].Position)).Leg?.Name == "赐福",
            "an affordable wallet replaces the local task with a grace without inferring a kill");
        sim.Feed(2, 4, 5000);
        earn = _coach.Decide(sim.MapMoment(other));
        check(_coach.Reject(earn), "a player can retire the disputed estimate");
        sim.Feed(2, 4, 5000);
        check(_coach.Decide(sim.MapMoment(other)) is { Leg: null, Explanation: "", Facts: "" } && _coach.Corrected,
            "two fresh identical reads cannot reinstate a rejected estimate");
        sim.Feed(2, 4, 5010);
        check(sim.MapMoment(other).Needs.Runes == null && _coach.Corrected,
            "small OCR drift on the same side of the threshold does not override a correction");
        sim.Feed(2, 4, 9000, 1);
        check(_coach.Corrected, "a single opposite reading is insufficient");
        sim.Feed(2, 4, 9000, 1);
        var richer = sim.MapMoment(other);
        check(!_coach.Corrected && _coach.Decide(richer).Leg?.Name == "赐福", "a newly confirmed threshold crossing can restore a calculation");
        _coach.Pause(true);
        _coach.Interrupt();
        check(_coach.Decide(sim.MapMoment(other)) is { Silent: true, Leg: null }, "pause survives re-registration and menu changes");
        _coach.Pause(false);
        _coach.Ask(CoachQuestion.Why);
        var aged = richer with { Now = sim.Now.AddSeconds(2.6) };
        check(_coach.Decide(aged) is { Silent: true, Leg: null, Explanation: "" }, "expired pixels retire geometry and the open answer");
        var noRing = sim.MapMoment(other.WithCircle(null));
        check(_coach.Decide(noRing) is { Leg: null, Facts: "", Priority: CoachPriority.Orient },
            "an unverified circle cannot produce a camp or grace");
        var oldRing = richer with { Fix = richer.Fix! with { CircleAt = sim.Now.AddSeconds(-6.1) } };
        check(_coach.Decide(oldRing).Leg == null, "a stale automatic circle cannot outlive its six-second limit");
        var manual = richer.Fix! with { Journey = richer.Fix.Journey with { Circle = richer.Fix.Journey.Circle! with { Manual = true } } };
        var oldFix = richer with { Map = false, Fix = manual with { LastPlayerAt = sim.Now.AddSeconds(-20.01) } };
        check(CoachCard(_coach.Decide(oldFix)) is { Pin: null, Silent: true }, "even a manually bounded bearing expires after twenty seconds");
        var chest = new ChestRecall(0, "大教堂", true, false, sim.Now.AddSeconds(-22));
        check(_coach.Decide(oldFix with { Chest = chest }) is { Leg: null, CanMarkSite: true } &&
            !_coach.Decide(oldFix with { Chest = chest with { ObservedAt = sim.Now.AddSeconds(-31) } }).CanMarkSite,
            "the 30-second chest report cannot resurrect a 20-second bearing");

        _autoRunes = false;
        check(_coach.Decide(sim.MapMoment(other)) is { Facts: "", Leg: null } && !CanBankRunes(RunSettings()),
            "disabled estimation removes dependent claims");
        _autoRunes = true;
        _settings = _settings with { LevelOverride = 2 };
        check(_coach.Decide(sim.MapMoment(other)).Leg == null, "manual level does not borrow an observed wallet");
        _settings = _settings with { Kit = _settings.Kit.Add(BuildGuide.Materials[2]) };
        check(_coach.Decide(sim.MapMoment(other)) is { Leg.Name: "赐福", CanCorrect: false } choice &&
            !choice.Facts.Any(char.IsDigit), "explicit affordability supports a grace without claiming any price");
        _settings = _settings with { LevelOverride = null, Kit = [StoneswordKey.Name] };
        sim.Feed(2, 4, null, 7);
        var same = sim.MapMoment(other);
        check(_coach.Decide(same).Leg?.Name == "赐福", "a fresh same-level wallet survives a brief menu interruption");
        var later = Moment(RunSettings(), _frame!, _document!, sim.Now.AddSeconds(2), true);
        check(_coach.Decide(later) is { Facts: "", Leg: null, Explanation: "" } && later.Fresh,
            "the wallet expires between OCR passes even with a fresh frame");
        _returnBy = sim.Now.AddSeconds(31);
        var reserve = Moment(RunSettings(), _frame!, _document!, sim.Now.AddSeconds(1), true);
        check(_coach.Decide(reserve) is { Priority: CoachPriority.Return, Leg: null },
            "the 30-second return reserve takes effect independently of the frame clock");
        _returnBy = null;
        CheckHandoff(check, sim);
    }
    private void CheckHandoff(Action<bool, string> check, OutingFixture sim)
    {
        sim.Feed(2, 4, 9000);
        var m = sim.MapMoment();
        var solo = _party.Team;
        _coach.Follow(GuideOwner.Friend);
        var waiting = _coach.Decide(m);
        check(_party.Team == solo && waiting is { Flag: null, Leg: null } && !waiting.Action.Contains("赐福"),
            "a friend with no target suppresses the independent route without changing party size");
        check(_coach.Meet(m), "the owner explicitly chooses the single ordinary church");
        var flag = _coach.Decide(m);
        var draw = flag.Filter(m.Fix!).Geometry(42);
        check(flag is { Flag.Kind: PoiKind.Church, Leg: null } && draw.Marks is [_, { Meeting: true, LandmarkOnly: true }] &&
            draw.Projection.Segments.IsEmpty && m.Fix!.Journey.Endpoint < 0 &&
            CoachCard(_coach.Decide(m with { Map = false })) is { Pin: null, Silent: true },
            "the agreed flag is a distinct symbol, never a gold route, endpoint, detour or field pin");
        _coach.Ask(CoachQuestion.Arrival);
        check(_coach.Decide(m).Explanation.Contains("祭坛"), "a player can ask about the altar before reaching it");
        check(_coach.Meet(m, OutingFixture.Here) && _coach.Decide(m) is { Flag.Kind: PoiKind.GreatChurch, Explanation: "" } changed &&
            !changed.Action.Contains("祭坛"), "replacement clears old explanation and does not conflate the two churches");
        var ambiguous = sim.Map with { Points = sim.Map.Points.Add(new(PoiKind.Church, new(.81, .52))) };
        check(!_coach.Meet(sim.MapMoment(ambiguous)), "ambiguous church names require explicit map selection");
        check(!_coach.Meet(m with { Fix = null }) && !_coach.Meet(m, new(.92, .23)), "unfixed and out-of-circle targets cannot be agreed");
        _coach.Meet(m);
        var at = sim.MapMoment(player: sim.Map.Points[5].Position);
        var arrival = _coach.Decide(at);
        check(arrival.Action.Contains("祭坛") && at.Fix!.Journey.Completed.Count == 0 &&
            !_owned.Any(x => x.Weapon.DisplayName.Contains("圣杯")), "arrival gives an interaction, no clear or pickup");
        _coach.Follow(GuideOwner.Friend, separated: true);
        check(_coach.Decide(at) is { Flag: null, Leg: null } ask && ask.Action.Contains("再标") &&
            _coach.Decide(at with { At = sim.Now.AddSeconds(7), Now = sim.Now.AddSeconds(7) }).Silent,
            "separation suggests one voluntary request and then falls quiet");
        _coach.Meet(m);
        var unsafeMap = sim.Map.WithCircle(new(OutingFixture.Here, .041));
        check(_coach.Decide(sim.MapMoment(unsafeMap)) is { Flag: null, Leg: null } && _coach.Meeting == null,
            "a changed circle permanently releases the unsafe flag");
        _coach.Follow(GuideOwner.Player);
        var question = _coach.Decide(m);
        check(question is { Leg: null, Help: CoachHelp.Independent, CanPlan: false } && _coach.Preference == CoachHelp.Direct,
            "the player borrows just this decision with neutral facts");
        _coach.Suggest(SpendChoice.Spend, question);
        check(_coach.Decide(m).Explanation.Contains("我想") && !_coach.Decide(m).Explanation.Contains("我们"),
            "the proposal speaks only for the player");
        var grace = sim.MapMoment(player: sim.Map.Points[4].Position);
        check(_coach.Decide(grace).Leg == null && _coach.Owner == GuideOwner.Friend && _coach.Proposal == null,
            "arriving at the proposed point returns the lead without asserting an upgrade");
        _coach.Follow(GuideOwner.Player);
        _coach.Decide(m);
        _coach.Reveal();
        check(_coach.Decide(m).Leg?.Name == "赐福" && _coach.Meet(m) && _coach.Owner == GuideOwner.Friend && !_coach.Revealed,
            "a replacement agreement ends the loan");
        _coach.Pause(true);
        var hurt = m with { Needs = m.Needs with { LowHealth = true }, Pinned = true };
        var empty = m with { Needs = m.Needs with { Flasks = 0 }, Pinned = true };
        check(_coach.Decide(hurt) is { Priority: CoachPriority.Recovery, Leg: null, Flag: null } &&
            _coach.Decide(empty).Action.Contains("脱离"), "low health and empty flasks outrank pause, pin and the flag");
        var outside = sim.MapMoment(player: new(.596, .68));
        check(_coach.Decide(outside) is { Priority: CoachPriority.Return, Leg.Index: -1, Flag: null },
            "an observed outside position allows only the current circle entry");
        _coach.Follow(GuideOwner.Player);
        _coach.Decide(m);
        _showGladiusNotes = true;
        sim.Feed(4, 4, 9000);
        sim.MapMoment();
        sim.Feed(3, 4, 9000);
        var lost = Moment(RunSettings(), _frame!, _document!, sim.Now, false);
        check(_coach.Decide(lost) is { Priority: CoachPriority.Recovery, Leg: null, Flag: null } &&
            _coach.Owner == GuideOwner.Friend && _lastMapDirection is { PlayerVisible: false } &&
            _mapDirection == null && _fieldJourney == null && _compassFrame == null,
            "four to three invalidates the old fix and proposal even when reference notes were pinned");
        var urgent = lost with { Needs = lost.Needs with { Urgent = true } };
        check(_coach.Decide(urgent) is { Priority: CoachPriority.Return, Leg: null, Flag: null },
            "simultaneous reserve and loss requests a circle check without reusing the old bearing");
    }

    private void CheckGuidanceReset(Action<bool, string> check)
    {
        var sim = ReadyLesson();
        _coach.Follow(GuideOwner.Friend);
        _coach.Meet(sim.MapMoment());
        _coach.Choose(CoachHelp.Independent);
        sim.Feed(3, 4, null);
        _update = _update with { RawScene = VisionScene.Results };
        ObserveRunBoundary();
        check(!_runEndObserved && _coach.Recap == null && _coach.Meeting != null, "one unstable result does not end the outing");
        _update = _update with { StableScene = VisionScene.Results };
        _boundTarget = sim.Target with { Generation = 92 };
        ObserveRunBoundary();
        _boundTarget = sim.Target;
        _update = _update with { FrameRevision = _frame!.Revision - 1 };
        ObserveRunBoundary();
        check(!_runEndObserved && _coach.Recap == null && _coach.Meeting != null,
            "a foreign window or an older result revision cannot finish the current outing");
        _update = _update with { FrameRevision = _frame.Revision };
        ObserveRunBoundary();
        var epoch = _expeditionRevision;
        ObserveRunBoundary();
        check(_coach.Recap == "2 级 → 3 级" && epoch == _expeditionRevision &&
            _coach.Owner == GuideOwner.Companion && _coach.Meeting == null && !_coach.Corrected && _coach.Introductions == 0 &&
            _coach.Preference == (_coach.Saved ?? CoachHelp.Direct) && _owned.Count == 0 &&
            _lastMapDirection == null && RunSettings().Kit.Count == 0,
            "accepted results extract at most one supported fact and reset the outing once");
        sim.Feed(2, 4, null);
        ObserveRunBoundary();
        check(_coach.Recap == null && !_runEndObserved, "a verified new outing dismisses the old recap");
        _coach.Finish();
        check(_coach.Recap == null, "an outing without comparable observations produces no story");
        sim = ReadyLesson();
        sim.Feed(3, 3, 0);
        sim.MapMoment();
        _update = _update with { MapIsOpen = true, StableScene = VisionScene.Map, RawScene = VisionScene.Map };
        ObserveRunBoundary();
        void Home()
        {
            sim.Now = sim.Now.AddMilliseconds(350);
            var previous = _frame!;
            _frame = new(previous.Width, previous.Height, previous.Stride, previous.Bgra.ToArray(), previous.Revision + 1, sim.Now, previous.Target);
            _update = new() { RawScene = VisionScene.Unknown, StableScene = VisionScene.Unknown, Accepted = true, FrameRevision = _frame.Revision };
            _preparation = Preparation.Roundtable;
            _mapDirection = null;
            ObserveRunBoundary();
        }
        Home();
        check(!_runEndObserved && _coach.Recap == null, "a passing hub glimpse cannot publish a recap");
        Home(); Home();
        check(_runEndObserved && _coach.Recap == "2 级 → 3 级", "a qualified hub return can recover a single observation without results");
        _coach.DismissRecap(); Home();
        check(_coach.Recap == null, "dismissed recaps cannot reappear with repeated hub frames");
        sim = ReadyLesson();
        var other = sim.Target with { Generation = 2 };
        _coach.AcceptConfirmed(other, _expeditionRevision, 3, null, sim.Now.AddSeconds(1), true);
        _coach.Finish();
        check(_coach.Recap == null, "a foreign source cannot supply the far side of a level change");
        sim = ReadyLesson();
        sim.Feed(3, 4, null);
        _coach.Finish();
        BindFrameTarget(other);
        check(_coach.Recap == null && _owned.Count == 0 && _party.Team == null,
            "changing capture identity removes the recap and party");
        sim = ReadyLesson();
        sim.Feed(3, 4, null);
        _coach.Finish();
        Disconnect();
        check(_coach.Recap == null && _coach.Meeting == null, "disconnect clears the ephemeral fact and guide state");
    }

    private static void CheckSavedAssistance(Action<bool, string> check)
    {
        var folder = Directory.CreateTempSubdirectory("NightreignCompanion-Coach-");
        var path = Path.Combine(folder.FullName, "coach.json");
        var preferences = new CoachPreferences(path);
        try
        {
            var session = new ExpeditionCoach(preferences);
            session.Enable(true);
            session.Choose(CoachHelp.Independent);
            session.Finish();
            check(!File.Exists(path) && session.Preference == CoachHelp.Direct,
                "no preference or learning history is written by default");
            check(session.Remember(CoachHelp.Clue), "a player can explicitly remember one topic");
            session.Follow(GuideOwner.Player);
            session.Reveal();
            session.Finish();
            var fresh = new ExpeditionCoach(preferences);
            check(fresh is { Saved: CoachHelp.Clue, Preference: CoachHelp.Clue, Recap: null, Owner: GuideOwner.Companion } &&
                !fresh.Revealed && !fresh.Enabled && File.ReadAllText(path).Length < 64,
                "a restart recovers only the chosen help level, not a role, result, loan or answer");
            check(fresh.Remember(null) && !File.Exists(path) && fresh.Preference == CoachHelp.Direct,
                "restore defaults clears the saved topic");
            foreach (var content in new[] { "{", "[]", "{\"version\":9,\"ironeye.spend\":\"Clue\"}",
                "{\"version\":1,\"ironeye.spend\":\"99\"}", new string('x', 513) })
            {
                File.WriteAllText(path, content);
                check(new ExpeditionCoach(preferences).Preference == CoachHelp.Direct, "unsupported local preference falls back safely");
            }
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
            folder.Delete();
        }
    }
}
