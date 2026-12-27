using System.IO;
using System.Windows.Controls;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    // The six-frame solo departure exposes the complete map. Simulate a
    // friend choosing a church without asserting that any teammate exists.
    private async Task CheckOpeningCoachAsync(Func<Func<bool>, string, Task> until, Action<bool, string> check, Action<string> log)
    {
        var board = _board!;
        Press(board, "只看下一站");
        await until(() => GameCard(true).Coach is { Input.Needs: { Level: 1, Runes: 0, Solo: true },
            Priority: CoachPriority.Lesson, Help: CoachHelp.Direct }, "the first full map needs no recorded inventory or relic");
        var d = GameCard(true).Coach!;
        check(d.Leg == d.Input.Fix?.Journey.Steps[0] && d.Detail.Contains("黄金树弓"),
            "compact and expanded routes explain the same first stop and missing bow");
        check(_owned.Count == 0 && d.Input.Needs.RuneGap == 3698 && !d.Input.Needs.HasWeapon &&
            d.Leg?.Name != "赐福" && !d.Action.Contains("监牢"),
            "a zero wallet supports an earning opportunity without granting a weapon or a prison");
        Press(board, "为什么");
        check(GameCard(true).Coach!.Explanation.Contains($"{3698:N0}"), "the first comparison uses the level-one cost");
        log("Opening. " + GameCard(true).Body + " / " + GameCard(true).Coach!.Explanation);
        Press(board, "展开整条路线");
    }

    private async Task CheckOpeningMeetingAsync(string folder, Func<Func<bool>, string, Task> until, Action<bool, string> check)
    {
        var board = _board!;
        Press(board, "只看下一站");
        Press(board, "朋友带路");
        await until(() => GameCard(true).Coach is { Input: { Located: true, Map: true }, Priority: CoachPriority.Meeting } &&
            (DateTimeOffset.UtcNow - _frame!.CapturedAt).TotalSeconds < 1.2, "the solo overview accepts a simulated friend handoff");
        var d = GameCard(true).Coach!;
        var fix = d.Input.Fix!;
        var church = fix.Journey.Points.First(p => p.Kind == PoiKind.Church && fix.Journey.Circle!.Contains(p.Position)
            && MapViewLandmarks.Panel.Contains(fix.Mapping.Apply(p.Position)));
        var great = fix.Journey.Points.First(p => p.Kind == PoiKind.GreatChurch && fix.Journey.Circle!.Contains(p.Position)
            && MapViewLandmarks.Panel.Contains(fix.Mapping.Apply(p.Position)));
        MeetFriend(d, fix.Mapping.Apply(church.Position));
        Press(board, "到了怎么做");
        var flag = GameCard(true).Coach!;
        var geometry = flag.Filter(fix).Geometry(_frame!.Revision);
        check(flag is { Flag.Kind: PoiKind.Church, Leg: null } && flag.Explanation.Contains("祭坛") &&
            geometry.Marks is [_, { Meeting: true }] && geometry.Projection.Segments.IsEmpty && _party.Observed == 1,
            "an ordinary church on the full map receives a flag and optional altar help without changing solo mode");
        var before = _frame!.Revision;
        SavePlayPreview(Path.Combine(folder, "meeting.png"));
        await until(() => _frame!.Revision > before && GameCard(true).Coach is { Flag.Kind: PoiKind.Church, Input.Located: true } &&
            (DateTimeOffset.UtcNow - _frame!.CapturedAt).TotalSeconds < 1.2, "the same meeting survives a new registered frame");
        var current = GameCard(true).Coach!;
        MeetFriend(current, current.Input.Fix!.Mapping.Apply(great.Position));
        check(GameCard(true).Coach is { Flag.Kind: PoiKind.GreatChurch, Leg: null, Explanation: "" },
            "changing from church to Great Church on a real map retires the previous altar explanation");
    }

    // Runs only on the local 15-frame window fixture. The map, purse and
    // pickup are captured. All help requests and agreements below are simulated.
    private async Task CheckCoachReplayAsync(string folder, Func<Func<bool>, string, Task> until,
        Action<bool, string> check, Action<string> log)
    {
        var board = _board!;
        Press(board, "只看下一站");
        await until(() => GameCard(true).Coach is { Input.Needs.Runes: 11302, Leg.Name: "赐福" },
            "on the registered Great Church frame coaching keeps one affordable grace");
        void Click(string text) => Press(board, text);
        var before = _frame!.Revision;
        var guide = GameCard(true).Coach!;
        var overlay = guide.Filter(guide.Input.Fix!).Geometry(before);
        check(overlay.Projection.Segments.Length == 1 && overlay.Marks.Length == 2 &&
            guide.Action.Contains("钥匙") && guide.Action.Contains("北"), "the captured map has one northern leg and no alternative");
        Click("为什么");
        var why = GameCard(true).Coach!;
        check(why.Detail.Contains($"{3380:N0}") && why.Explanation.Contains($"{7922:N0}") &&
            !why.Explanation.Contains($"{3380:N0}") && !why.Explanation.Contains($"{11302:N0}"),
            "the expanded reason adds the cost without repeating the balance or remainder");
        log("Ironeye replay. " + GameCard(true).Body + " / " + GameCard(true).Coach!.Explanation);
        var proof = PrepareRouteProof(folder, "coach", false);
        SavePlayPreview(Path.Combine(folder, "board.png"));
        proof();
        await until(() => _frame!.Revision > before && GameCard(true).Coach is { Leg.Name: "赐福" } &&
            (DateTimeOffset.UtcNow - _frame.CapturedAt).TotalSeconds < 1.4, "the same decision survives a fresh window reading");
        check(GameCard(true).Body == guide.Action && GameCard(true).Detail.Contains($"{3380:N0}"),
            "the compact rationale stays visible without a teaching timer");
        Click("你看错了");
        check(GameCard(true).Coach is { Leg: null, Facts: "", Explanation: "" }, "a disputed price retires the drawn line immediately");
        before = _frame!.Revision;
        await until(() => _frame!.Revision > before && _mapDirection != null && _coach.Corrected &&
            GameCard(true).Coach is { Leg: null, Facts: "" }, "unchanged captured readings do not reinstate the price");
        Click("展开整条路线");
        check(_coach.Corrected && !GameCard(true).Detail.Contains($"{3380:N0}") &&
            _mapDirection?.Journey.DecisionNeeds?.Runes == null,
            "the expanded route respects the disputed estimate on the same visible map");
        Click("只看下一站");
        check(_coach.Corrected && GameCard(true).Coach is { Leg: null },
            "the hidden price stays withdrawn after collapsing later legs");
        Click("恢复估算");
        Click("朋友带路");
        check(GameCard(true).Coach is { Leg: null, Flag: null, Priority: CoachPriority.Meeting },
            "simulated friend leadership cancels the route without changing observed solo size");
        var m = GameCard(true).Coach!.Input;
        var point = m.Fix!.Journey.Points.Where(p => p.Kind == PoiKind.Church && m.Fix.Journey.Circle!.Contains(p.Position))
            .Select(p => m.Fix.Mapping.Apply(p.Position)).FirstOrDefault(MapViewLandmarks.Panel.Contains);
        if (MapViewLandmarks.Panel.Contains(point))
        {
            MeetFriend(GameCard(true).Coach, point);
            check(GameCard(true).Coach is { Leg: null, Flag.Kind: PoiKind.Church }, "a manually selected ordinary church is a meeting only");
        }
        else
        {
            // The zoomed map can omit all ordinary churches. Use the visible
            // Great Church and verify that the flag cannot produce altar advice.
            var icon = m.Fix!.Journey.Points[m.Fix.Journey.Nearby(m.Fix.ReferencePlayer)];
            MeetFriend(GameCard(true).Coach, m.Fix.Mapping.Apply(icon.Position));
            log($"Selected {icon.Kind} icon. Meeting: {_coach.Meeting?.Point.Kind}. {GameCard(true).Body}");
            check(GameCard(true).Coach is { Leg: null, Flag.Kind: PoiKind.GreatChurch } great &&
                !great.Action.Contains("祭坛"), "the visible Great Church can be a meeting, never an ordinary altar");
        }
        Click("到了怎么做");
        Click("队伍走了");
        check(GameCard(true).Coach is { Flag: null, Leg: null, Explanation: "" },
            "releasing a meeting clears its reason on the same window frame");
        Click("助手带路");
        check(GameCard(true).Coach is { Leg.Name: "赐福", CanCompare: false },
            "returning from a meeting immediately restores guidance without a test");
        Click("展开整条路线");
        check(_frame!.Target == m.Source && _party.Observed == 1 && !_coach.Enabled &&
            GameCard(true).Coach == null && _mapDirection!.Journey.DecisionNeeds!.HasStoneswordKey,
            "expanding the route restores the normal plan and keeps the captured key and party");
    }

    private async Task CheckConfirmedBowAsync(Func<Func<bool>, string, Task> until, Action<bool, string> check)
    {
        var board = _board!;
        var manual = Controls(board).OfType<Expander>().Single(e => e.Header as string == "补录装备与道具");
        manual.IsExpanded = true;
        board.UpdateLayout();
        var selector = Controls(manual).OfType<ComboBox>().Single(b => b.Items.Contains("选择关键武器"));
        var count = _owned.Count;
        selector.SelectedItem = "黄金树弓";
        check(_owned.Count == count && !BuildGuide.Rank(RunSettings(), _owned).CounterReady &&
            Controls(manual).OfType<TextBlock>().Any(t => t.Text.Contains("仅比较") && t.Text.Contains("圣伤")),
            "the board can explain an unclaimed holy bow without granting it or changing route");
        selector.SelectedItem = BuildGuide.Label(_owned.Single(i => i.SlotId == "list-0").Weapon);
        Press(board, "我能用这把主手武器");
        check(_mapDirection?.Journey.DecisionNeeds?.HasWeapon == true, "confirming the observed bow on the board makes it the attack option");
        Press(board, "取消主手确认");
        check(_mapDirection?.Journey.DecisionNeeds?.HasWeapon == false, "removing confirmation retires readiness immediately");
        Press(board, "我能用这把主手武器");
        manual.IsExpanded = false;
        Press(board, "只看下一站");
        Press(board, "我没拿到钥匙");
        var before = _frame!.Revision;
        check(GameCard(true).Coach is { Input.Needs.HasStoneswordKey: false, Priority: CoachPriority.Site } missed &&
            missed.Action.Contains("宝箱"), "withdrawing the key returns to the visible chest");
        await until(() => _frame!.Revision > before && GameCard(true).Coach is { Input.Needs.HasStoneswordKey: false } &&
            (DateTimeOffset.UtcNow - _frame.CapturedAt).TotalSeconds < 1.4,
            "the same captured pickup cannot overrule a correction");
        Press(board, "撤销更正，我有钥匙");
        check(GameCard(true).Coach is { Input.Needs.HasStoneswordKey: true, Leg.Name: "赐福" },
            "undo explicitly restores the key and re-evaluates the leg");
        Press(board, "我没拿到钥匙");
        Press(board, "展开整条路线");
    }
}
