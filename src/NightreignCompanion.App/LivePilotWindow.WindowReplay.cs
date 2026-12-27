using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NightreignCompanion.Capture;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private void BeginReplayCollection(string root)
    {
        _openingRelics.Changed -= RecheckOpening;
        _openingRelics = new(Path.Combine(root, "opening-relics.json"));
        _openingRelics.Changed += RecheckOpening;
        _relicEvidenceFolder = Path.Combine(root, "receipts");
    }

    private async Task CheckReplayOpeningAsync(Image image, BitmapFrame[] images, Func<Func<bool>, string, Task> until,
        Action<bool, string> check, Action<string> log)
    {
        await until(() => _preparation == Preparation.Title && SuppressPreparationOverlay && !CanRecord,
            "title hides live guidance and disables run items");
        image.Source = images[5];
        await until(() => _preparation == Preparation.Roundtable && !SuppressPreparationOverlay && !CanRecord,
            "hub is ready for a build without a phantom map or run inventory");
        check(_capture.CopyIntervalMs == 700, "the idle hub uses fewer readbacks");
        ApplyOpening(new("铁眼", "三头野兽", "", false, null));
        var card = GameCard(true);
        check(card.Title.Contains("单人计划") && card.Body.Contains("三头野兽") && card.Body.Contains("圣弓") &&
            _settings.Opening == null && _readings.Boss == "" && _owned.Count == 0,
            "solo Ironeye starts with a provisional holy plan, no observed boss, gear or equipped relic");
        if (images.Length < 12) return;
        image.Source = images[8];
        await until(() => _relicStable && _update.StableScene == VisionScene.Relics &&
            _openingRelics.Read() is { Character: "铁眼", VesselName: "铁之眼杯盅" } && !CanRecord,
            "relic vessel is read from the menu into the isolated collection");
        for (var i = 9; i <= 11; i++)
        {
            image.Source = images[i];
            var count = i - 8 + (images.Length == 14 && i == 11 ? 1 : 0);
            await until(() => _relicStable && _relicObservation is { Complete: true } &&
                _openingRelics.Read().Owned.Length == count && _settings.Opening == null, $"visible relic {count} saved once, never auto-equipped");
            log(GameCard(true).Title + " / " + GameCard(true).Body);
            if (i != 10 || images.Length != 14) continue;
            var guidance = GameCard(true).Rite;
            check(guidance is { Area: RiteArea.Slots, Tone: RiteTone.Keep } && guidance.Action.Contains("第 2 槽") &&
                guidance.Next.Contains("第 3 槽") && guidance.Cells.Count(c => c.Inspected) == 2 &&
                _board!.UseSuggestion.Visibility == Visibility.Visible && _board.UseSuggestion.Content.ToString()!.Contains("我已装备"),
                "two real details explain the second roll, highlight the third and expose direct acknowledgement");
            _board!.BranchChoice.SelectedItem = "异常弓";
            check(_settings.PreferredBuild == "异常弓" && !_settings.BuildLocked &&
                _settings.Opening == null && _settings.Checklist?.Role == "铁眼" && GameCard(true).Title.Contains("异常弓"),
                "changing the branch through the real selector updates the ritual immediately without assuming equipment");
            _board.BranchChoice.SelectedIndex = 0;
            check(_settings.PreferredBuild == "" && _settings.Checklist == null && GameCard(true).Title.Contains("圣弓") &&
                _board.UseSuggestion.Content.ToString()!.Contains("我已装备"),
                "automatic choice restores the matching two-slot offer without losing this visit");
            _board.RememberOpeningPress(_board.UseSuggestion);
            _offers = null;
            RefreshExpedition();
            _board.UseSuggestion.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            check(_settings.Opening == null && _settings.Checklist == null && _status.Text.Contains("刚刚更新"),
                "an offer replaced during a press cannot turn into a different acknowledgement");
            _board.UseSuggestion.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            check(_settings.Opening is { Items.Length: 2 } quick && quick.Traits.Contains("mark") &&
                _settings.PreferredBuild == "圣弓" && !_settings.BuildLocked, "one deliberate board click binds only the two inspected rolls without locking the build");
            check(_board.ReopenStones.Visibility == Visibility.Visible && GameCard(true).Rite?.Next.Contains("落地后打开地图") == true,
                "confirmed rolls point to the first map and can be reconsidered directly in the board");
            SavePlayPreview(Path.Combine(RepositoryPaths.FindRoot(), "local", "validation", "window-rite-accepted.png"));
            _board.ReopenStones.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            check(_settings.Opening == null && _settings.Checklist == null && _settings.OpeningTraits.Count == 0 &&
                _settings.PreferredBuild == "圣弓" && _openingRelics.Read().Owned.Length == 2 && _riteVisit.Slots.All(s => s == null),
                "undoing a confirmation clears bonuses and inspected slots while preserving the collection and build");
            _board.BranchChoice.SelectedIndex = 0;
            image.Source = images[12];
            await until(() => _relicStable && _relicObservation is { IsComparisonCandidate: true } &&
                GameCard(true).Rite is { Area: RiteArea.Slots, Action: "保留左边" } result && result.Reason.Contains("少一次标记"),
                "right candidate and real left item produce one concrete trade-off");
            check(_settings.Opening == null && _openingRelics.Read().Owned.Length == 3 &&
                _riteVisit.Slots[1]?.Name == _currentRiteItem?.Name && _currentRiteItem?.Name != _relicObservation!.Name,
                "the inspected slot keeps its left item and browsing never equips the right preview");
            SavePlayPreview(Path.Combine(RepositoryPaths.FindRoot(), "local", "validation", "window-rite-compare.png"));
            image.Source = images[13];
            await until(() => GameCard(true).Rite?.Action.Contains("深层槽") == true && _relicObservation?.Slot == 5 &&
                _openingRelics.Read().Owned.Length == 3 && !_relicStable, "the fifth slot withholds swaps and contributes no ordinary roll");
        }
        var collection = _openingRelics.Read();
        var vessel = RelicVessels.For(collection, "铁眼", null).Single(v => v.Recorded);
        var intent = new RelicIntent(BuildGuide.Rank(RunSettings(), []).Active.Spec, "三头野兽", false);
        var set = RelicFit.Compare(collection, intent, [vessel], _relicCatalog)[0].Sets.First();
        var equipped = ConfirmedOpening.From("铁眼", set);
        check(equipped.Items.Length > 0 && equipped.StillPresent(collection) && _settings.Opening == null,
            "the ranked set is a compatible suggestion until confirmed");
        log($"simulated confirmation: {equipped.Vessel} / " + string.Join(", ", equipped.Items.Select(x => x.Name)));
        var recommendation = Offers(RunSettings()).First;
        check(recommendation?.Build.Name == "圣弓" && recommendation.Plan.Vessel.Recorded &&
            recommendation.Focus.Any(t => t.Id == "mark") && _settings.Opening == null,
            "the isolated collection offers a compatible opening before any equipped bonus");
        check(RunSettings().CollectionBuild == recommendation!.Build.Name && _settings.PreferredBuild.Length == 0 &&
            BuildGuide.Rank(RunSettings(), []).FromCollection && _settings.Opening == null,
            "reading the collection changes the default opening without committing a choice");
        ChooseRunBuild(recommendation!.Build.Name);
        check(_settings.Checklist?.Check(collection).Ready == true && _settings.Opening == null,
            "a quick choice also carries a compatible checklist and no bonuses");
        ChooseRunBuild("");
        check(_settings.Checklist == null && RunSettings().CollectionBuild == recommendation.Build.Name,
            "returning to automatic clears the tentative checklist and revives collection suggestions");
        var checklist = OpeningChecklist.For("铁眼", set)!;
        ApplyOpening(new("铁眼", "三头野兽", recommendation!.Build.Name, false, null, Checklist: checklist));
        check(_settings.Checklist == checklist && _settings.Opening == null && _settings.OpeningTraits.Count == 0 &&
            GameCard(true).Detail.Contains("计划用" + equipped.Vessel),
            "the selected slot list reaches Relic Rites without granting equipment");
        image.Source = images[9 + collection.Owned.IndexOf(equipped.Items[0])];
        await until(() => _relicStable && GameCard(true).Body.Contains("计划第") &&
            _board!.ConfirmStones.Visibility == Visibility.Visible,
            "revisiting the correct roll shows its slot and the separate confirmation action");
        SavePlayPreview(Path.Combine(RepositoryPaths.FindRoot(), "local", "validation", "window-relic-checklist.png"));
        // Invalidate a visible action in this isolated replay store before dispatching the click.
        _openingRelics.Update(current => current with { Owned = [.. current.Owned.Where(r => r.Id != equipped.Items[0].Id)] });
        ConfirmChecklist(checklist);
        check(_settings.Opening == null && _settings.Checklist == checklist &&
            _board!.ConfirmStones.Visibility == Visibility.Collapsed,
            "a stale click after losing a record retains the checklist and grants no effects");
        _openingRelics.Update(_ => collection);
        RefreshExpedition();
        _board!.ConfirmStones.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        check(_settings.Opening is { } manual && manual.StillPresent(collection) && manual.Traits.SetEquals(equipped.Traits) &&
            _board.ConfirmStones.Visibility == Visibility.Collapsed, "only the explicit click confirms the matching physical rolls");
        equipped = _settings.Opening!;
        ChooseRunBuild("异常弓");
        check(ReferenceEquals(_settings.Checklist, checklist) && _settings.Opening == equipped,
            "changing only the preferred tactic does not swap a confirmed set");
        ChooseRunBuild(recommendation.Build.Name);
        image.Source = images[5];
        await until(() => _preparation == Preparation.Roundtable && GameCard(true).Detail.Contains(equipped.Vessel) &&
            _settings.Opening == equipped && !BuildGuide.Rank(RunSettings(), _owned).CounterReady,
            "simulated confirmation changes the hub summary but does not prove a holy weapon");
        check(_settings.PreferredBuild == "圣弓" && !_settings.BuildLocked && _settings.Opening == equipped,
            "accepting the opening stores an adaptable intent and an independent confirmed set");
    }

    private async Task CheckReplayResultsAsync(Image image, BitmapFrame[] images, Func<Func<bool>, string, Task> until,
        Action<bool, string> check)
    {
        image.Source = images[7];
        await until(() => _update.RawScene == VisionScene.Results && _update.StableScene == VisionScene.Results &&
            _runEndObserved && !CanRecord && GameCard(true).Title.Contains("本局已结束"),
            "results close the outing");
        check(_owned.Count == 0 && _mapDirection == null && _lastMapDirection == null && _fieldJourney == null &&
            _settings is { Opening: null, Checklist: null, PreferredBuild.Length: 0, BuildLocked: false, Nightlord.Length: 0, TeamPlay: true, Kit.Count: 0 } &&
            _readings.Boss == "" && _readings.Level == null, "results clear the route, level, held items, intent and equipped relics");
        image.Source = images[5];
        await until(() => _preparation == Preparation.Roundtable && GameCard(true).Body.Contains("夜王待定") && !CanRecord,
            "returning to the hub keeps the previous matchup and equipment out of the next plan");
        if (images.Length >= 12)
        {
            var next = RunSettings();
            check(next.CollectionBuild.Length > 0 && BuildGuide.Rank(next, _owned) is { FromCollection: true, Switched: false } &&
                next.PreferredBuild.Length == 0 && next.OpeningTraits.Count == 0 && !CanRecord && _owned.Count == 0,
                "the next hub recommends from the retained collection without reactivating previous gear or combat edits");
            SavePlayPreview(Path.Combine(RepositoryPaths.FindRoot(), "local", "validation", "window-next-opening.png"));
        }
        ApplyOpening(new("铁眼", "unknown", "", false, null));
        image.Source = images[0];
        await until(() => _update.StableScene == VisionScene.Inventory && CanRecord && _owned.Any(x => x.SlotId == "list-0"),
            "a new outing accepts a fresh inventory");
        image.Source = images[1];
        await until(() => _mapDirection is { Journey.Steps.Length: >= 2 } && _readings.Boss == "三头野兽",
            "a fresh map can recognize a boss independently of the user choice");
        check(_mapDirection!.Journey.Excluded.Count == 0 && BuildGuide.Rank(RunSettings(), _owned) is
                { Counter: "", Nightlord: "" } && _settings.Opening == null, "unknown future nightlord cannot inherit the previous counter or exclusions");
        image.Source = images[5];
        await until(() => _preparation == Preparation.Roundtable && _runEndObserved && _owned.Count == 0 &&
            _lastMapDirection == null && _settings.Nightlord.Length == 0 && _readings.Boss.Length == 0,
            "a sustained return to the hub also clears a registered outing if results were skipped");
        ApplyOpening(new("铁眼", "三头野兽", "", false, null));
        var at = _frame!.CapturedAt;
        await until(() => _frame!.CapturedAt - at > TimeSpan.FromSeconds(1) &&
            _settings.Nightlord == "三头野兽" && !_settings.TeamPlay && GameCard(true).Body.Contains("圣弓"),
            "continued hub observations preserve the next pre-expedition choice");
    }

    private async Task CheckSoloZoomAsync(Image image, BitmapFrame[] images, Func<Func<bool>, string, Task> until,
        Action<bool, string> check, Action<string> log, string folder, bool coaching)
    {
        await until(() => _preparation == Preparation.Departure && _party.Observed == 1 &&
            !RunSettings().TeamPlay && !CanRecord, "only the departure row establishes a solo expedition");
        check(GameCard(true).Title.Contains("单人") && !GameCard(true).Body.Contains("打开地图") &&
            _document!.Lines.All(l => !ItemCatalog.Normalize(l.Text).Contains("暗号")),
            "matching settings show the plan and omit password controls");
        image.Source = images[1];
        await until(() => _preparation == Preparation.None && _party.Observed == 1 && CanRecord &&
            ActiveHud && _readings.Level == 1 && _readings.RecentRunes(_frame!.CapturedAt, 1) == 0,
            "the solo reading survives flight and confirms level one with zero runes");
        check(_owned.Count == 0 && GameCard(true).Detail.Contains("3,698") && GameCard(true).Body.Contains("开图"),
            "the first HUD explains the next level before any map or gear observation");
        image.Source = images[2];
        await until(() => _mapDirection is { PlayerVisible: true, Journey.Steps.Length: >= 3 } &&
            _readings.Boss == "三头野兽" && _readings.Level == 1 && _readings.Flasks == 3,
            "a solo map establishes the target, level, flasks and intermediate stops");
        string Stops() => string.Join(" → ", _mapDirection!.Journey.Steps.Select(s => s.Name + " " + s.Why));
        log(Stops());
        check(_owned.Count == 0 && _mapDirection!.Journey.Steps[0].Why.Contains("卢恩") &&
            _mapDirection.Journey.Steps.Any(s => s.Name == "教堂" && s.Why.Contains("单人")),
            "newcomer advice explains the first fight and solo value of the church");
        if (coaching)
        {
            // Simulate the ordinary character selector before inventory can identify a role.
            ChangePlayRole("铁眼");
            await until(() => _mapDirection?.Journey.DecisionNeeds?.IroneyeGoal.Length > 0 &&
                GameCard(true).Detail.Contains("黄金树弓"), "normal play explains which bow to look for without opening a lesson");
            await CheckOpeningCoachAsync(until, check, log);
        }
        image.Source = images[3];
        await until(() => _update.StableScene == VisionScene.Inventory &&
            _owned.Any(i => i.SlotId == "list-0" && BuildGuide.Label(i.Weapon) == "铁之眼的弓"),
            "the bright inventory resolves the actual starter in slot one");
        var evidence = await InstalledClient.Begin();
        log("Client verification: " + evidence.Status);
        check(!evidence.Verified || BuildGuide.Rank(RunSettings(), _owned) is { MenuVerified: true, BaseGap.Length: > 0 } &&
            GameCard(true).Detail.Contains("不带圣伤"), "only matched client facts explain the base damage gap");
        image.Source = images[2];
        await until(() => _mapDirection is { PlayerVisible: true, Journey.Steps.Length: >= 3 } &&
            _mapDirection.Journey.Readiness.Contains("黄金树弓") && _mapDirection.Guidance.Contains("三头野兽弱圣"),
            "the full map responds to the inventory and keeps the boss explanation");
        log(Stops());
        var firstMap = _mapDirection!.Journey;
        check(firstMap.Points.Any(p => p.Kind == PoiKind.Castle) && firstMap.Points.Count(p => p.Name == "中毒遗迹") == 2 &&
            firstMap.Steps[0].Name == "大教堂" && firstMap.Steps[1].Name == "赐福" &&
            !firstMap.Steps.Any(s => s.Name == "村落") && firstMap.Reason.Contains("中毒遗迹"),
            "the matching full map puts nearby experience and levelling ahead of buying gear or crossing the castle");
        SavePlayPreview(Path.Combine(folder, "window-solo-overview.png"));
        SetRun(_settings with { PreferredBuild = "异常弓" });
        if (_mapDirection != null) log(Stops());
        await until(() => _mapDirection is { PlayerVisible: true, Journey.NextName: "中毒遗迹" } &&
            _mapDirection.Journey.Steps[0].Action.Contains("中毒") && _mapDirection.Journey.Readiness.Contains("圣"),
            "switching the build changes the first stop on the same screenshot without erasing the boss weakness");
        SavePlayPreview(Path.Combine(folder, "window-solo-poison.png"));
        var selectedFrame = _frame!.Revision;
        check(ConfirmKey("黄金树弓", _boundTarget!) &&
            BuildGuide.Rank(RunSettings(), _owned) is { Switched: true, Active.Spec.Name: "圣弓", CounterReady: true } &&
            _settings.PreferredBuild == "异常弓" && !_settings.BuildLocked && _frame.Revision == selectedFrame &&
            _mapDirection is { Journey.DecisionNeeds.HasKey: true, Journey.DecisionNeeds.BuildName: "圣弓" } &&
            !_mapDirection.Journey.Readiness.Contains("蛇弓"), "a confirmed counter key pivots this same map away from the poison search");
        log("after Erdtree Bow: " + Stops());
        SavePlayPreview(Path.Combine(folder, "window-solo-adapted.png"));
        SetRun(_settings with { BuildLocked = true });
        check(_mapDirection?.Journey.DecisionNeeds is { BuildName: "异常弓", CounterGoal: "" } &&
            BuildGuide.Rank(RunSettings(), _owned) is { Pinned: true, Switched: false }, "lock changes tactic, not the separate holy reserve");
        SetRun(_settings with { BuildLocked = false });
        check(_mapDirection?.Journey.DecisionNeeds?.BuildName == "圣弓", "unlock re-evaluates current weapons");
        check(ForgetWeapon(_owned.Single(i => BuildGuide.Label(i.Weapon) == "黄金树弓")), "remove the simulated holy bow");
        RenderInventory();
        check(_mapDirection?.Journey is { NextName: "中毒遗迹", DecisionNeeds.BuildName: "异常弓", DecisionNeeds.CounterGoal: "圣" } &&
            _settings.PreferredBuild == "异常弓", "loss restores both the old first stop and the boss gap before panning");
        if (coaching) await CheckOpeningMeetingAsync(folder, until, check);
        image.Source = images[4];
        if (coaching)
        {
            await until(() => _mapDirection is { PlayerVisible: false, Mapping.Scale: > 3 } &&
                GameCard(true).Coach is { Flag: null, Leg: null, Explanation: "" },
                "a panned map without a player removes the old meeting, route and explanation");
            Press(_board!, "展开整条路线");
            await until(() => _mapDirection is { PlayerVisible: false, Mapping.Scale: > 3, Journey.HasNext: false },
                "changing planning mode without a player cannot resurrect the old itinerary");
            image.Source = images[2];
            await until(() => _mapDirection is { PlayerVisible: true, Mapping.Scale: 1, Journey.NextName: "中毒遗迹" },
                "recentring on the player restores a newly computed regular route");
            image.Source = images[4];
        }
        await until(() => _mapDirection is { PlayerVisible: false, Mapping.Scale: > 3, Offscreen: true, Journey.NextName: "中毒遗迹" } &&
            GameCard(true).Body.Contains("在图外"), "the zoomed poison route flags its missing first stop without a stale bearing");
        SavePlayPreview(Path.Combine(folder, "window-solo-offscreen.png"));
        image.Source = images[2];
        await until(() => _mapDirection is { PlayerVisible: true, Mapping.Scale: 1, Journey.NextName: "中毒遗迹" },
            "the overview re-locates the player without changing the opening preference");
        SetRun(_settings with { PreferredBuild = "" });
        await until(() => _mapDirection is { PlayerVisible: true, Journey.NextName: "大教堂", Journey.Steps.Length: >= 3 },
            "automatic planning returns to the opening sequence on the same map");
        var full = _mapDirection!;
        log(full.Guidance);
        var visits = full.Journey.Visited;
        image.Source = images[4];
        await until(() => _mapDirection is { PlayerVisible: false, Mapping.Scale: > 3 and < 3.25, Offscreen: false } &&
            _mapDirection.Journey.Steps.SequenceEqual(full.Journey.Steps),
            "zooming far beyond the player preserves the three locations in preview mode");
        var detail = _mapDirection!;
        check(detail.RecentBoundary && detail.ProjectedBoundary is { Blue: true, Manual: false } &&
            GameCard(true).Readiness.Contains("上次蓝圈"), "a brief map crop labels the recent blue ring as remembered");
        var geometry = detail.Geometry(_frame!.Revision);
        check(GameCard(true).Route is [{ Name: "大教堂" }, { Name: "赐福 · 图外" }, { Name: "教堂" }] &&
            detail.Journey.Steps[1].Name == "赐福", "an off-screen intermediate grace is labeled without changing its route identity");
        var large = geometry.Marks.Single(m => m.Name == "大教堂").Point;
        check(Math.Abs(large.X - .608) < .005 && Math.Abs(large.Y - .53) < .009 &&
            !GameCard(true).Body.Contains("东南"), "the projected Great Church stays aligned and old movement is hidden");
        var temple = geometry.Marks.Single(m => m.Name == "教堂").Point;
        check(geometry.Marks[0].Hidden && Math.Abs(temple.X - .754) < .004 && Math.Abs(temple.Y - .359) < .009 &&
            !GameCard(true).Body.Contains("向北") && detail.ChooseEndpoint(temple) == null,
            "the church remains aligned to its visible icon, with no stale bearing or stale origin");
        SavePlayPreview(Path.Combine(folder, "window-solo-preview.png"));
        // Measure CPU during repeated visible zoom frames without any process
        // affinity restriction. WPF fixture rendering counts toward this cost.
        using var process = Process.GetCurrentProcess();
        var cpustart = process.TotalProcessorTime;
        var rev = _frame.Revision;
        var watch = Stopwatch.StartNew();
        await until(() => _mapDirection is { PlayerVisible: false, NeedsBoundary: true } && _frame!.Revision > rev + 4,
            "after six seconds without a ring, the preview asks to check it");
        process.Refresh();
        var processors = Environment.ProcessorCount;
        log($"Zoom interval: {watch.Elapsed.TotalSeconds:F2}s, {(_frame.Revision - rev)} revisions, " +
            $"{(process.TotalProcessorTime - cpustart).TotalSeconds:F2} CPU seconds including the fixture. Runtime processor count {processors}.");
        check(_mapDirection is { Journey.HasNext: false, ProjectedBoundary: null } && _mapDirection.Journey.Visited.SetEquals(visits),
            "long browsing cannot grant an arrival or an out-of-date next step");
        image.Source = images[5];
        await until(() => _mapDirection is { PlayerVisible: false, NeedsBoundary: false, Journey.Circle.Blue: false,
            Journey.Circle.Radius: > .086 and < .10, Journey.HasNext: false } && _mapDirection.Guidance.Contains("白圈"),
            "a partial white arc retires the unsafe route without a player location");
        check(_mapDirection!.Guidance.Contains("大教堂") && _mapDirection.Geometry(_frame!.Revision).Marks
            .Any(m => m.LandmarkOnly && m.Name.Contains("教堂") && m.Name.Contains("圈外")),
            "the named cancelled stop and outside church survive extended browsing as non-directional labels");
        log(_mapDirection!.Guidance);
        SavePlayPreview(Path.Combine(folder, "window-solo-arc.png"));
        image.Source = images[2];
        await until(() => _mapDirection is { PlayerVisible: true, Mapping.Scale: 1, Journey.Returning: true, Journey.Circle.Blue: false },
            "returning to the overview resumes from the player and keeps the recent forecast");
        check(_mapDirection!.Journey.Steps.All(s => _mapDirection.Journey.Circle!.Contains(s.Point)) &&
            _mapDirection.Journey.Visited.SetEquals(visits), "every revised stop is inside the forecast and arrivals are unchanged");
        check(_mapDirection.ProjectedBoundary is { Blue: false, Manual: false } &&
            GameCard(true).Readiness.Contains("上次白圈"), "the forecast projected on a larger blue ring is explicitly labelled as recent");
        SavePlayPreview(Path.Combine(folder, "window-solo-recenter.png"));
        _showGladiusNotes = true;
        check(GameCard(true).Placement == OverlayPlacement.Map, "manual boss notes cannot cover the map");
        image.Source = images[1];
        await until(() => ActiveHud && GameCard(true).Title.Contains("手动速查") &&
            GameCard(true).Detail.Contains("紫光"), "opt-in normal Gladius notes appear on a field HUD only");
        SetRun(_settings with { Nightlord = "unknown" });
        check(!_showGladiusNotes && !GameCard(true).Title.Contains("速查"),
            "an unknown future opponent immediately unpins Gladius notes");
    }

    // WGC integration check. Only captures this process's own WPF
    // fixture. It does not start a game, read a game window or change preferences.
    internal async Task RunWindowReplayAsync(string[] files, string report, bool coaching = false)
    {
        File.WriteAllText(report, "Private WGC replay of owner screenshots in a local test window.\n");
        void Log(string s) => File.AppendAllText(report, s + Environment.NewLine);
        void Check(bool ok, string text)
        {
            if (!ok) throw new InvalidOperationException(text);
            Log("PASS " + text);
        }
        if (files.Length is not (4 or 6 or 8 or 12 or 14 or 15) || _board == null)
            throw new ArgumentException("Supply four route frames, six solo zoom frames, eight expedition frames, twelve including relics, fourteen with comparison and deep slot or fifteen with a pickup and a return to results.");
        var arrival = files.Length == 15;
        var extended = files.Length >= 8 && !arrival;
        var images = files.Select((file, index) =>
        {
            if (Path.GetFileName(file) != file || file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
               !file.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("Expected PNG filename.");
            var folder = arrival || index < 8 ? "field-test" : Path.Combine("validation", "relic-reference");
            using var source = File.OpenRead(Path.Combine(RepositoryPaths.FindRoot(), "local", folder, file));
            var frame = BitmapFrame.Create(source, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            frame.Freeze();
            return frame;
        }).ToArray();
        if (images.Any(f => f.PixelWidth > 4096 || f.PixelHeight > 2160 ||
            f.PixelWidth * images[0].PixelHeight != images[0].PixelWidth * f.PixelHeight) ||
            images.Take(4).Any(f => f.PixelWidth != images[0].PixelWidth))
            throw new ArgumentException("Expected same-size map group and matching aspect ratio.");
        for (int i = 4; i < images.Length; i++)
            if (images[i].PixelWidth != images[0].PixelWidth)
                Log($"Input {i + 1}: WPF scales {images[i].PixelWidth}×{images[i].PixelHeight} to {images[0].PixelWidth}×{images[0].PixelHeight}.");
        var image = new Image { Source = images[extended ? 4 : 0], Stretch = Stretch.Fill };
        var pulse = new Border { Width = 8, Height = 8, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var screen = new Grid(); screen.Children.Add(image); screen.Children.Add(pulse);
        var fixture = new Window
        {
            Title = "NightreignCompanion WGC replay fixture",
            AllowsTransparency = true,
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStyle = WindowStyle.None,
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -9000,
            Top = -9000,
            ResizeMode = ResizeMode.NoResize,
            Content = screen
        };
        var ticker = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
        ticker.Tick += (_, _) => pulse.Background = pulse.Background == Brushes.Black ? Brushes.Gray : Brushes.Black;
        var elapsed = Stopwatch.StartNew();
        async Task Until(Func<bool> condition, string scenario)
        {
            var start = elapsed.Elapsed;
            while (!condition() && elapsed.Elapsed - start < TimeSpan.FromSeconds(9)) await Task.Delay(100);
            Log($"{scenario} {(elapsed.Elapsed - start).TotalMilliseconds:N0} ms, frame {_frame?.Revision} {_state.Text}, {_status.Text}, {_capture.LastFault}");
            if (!condition()) Log(_preparation + " / " + _relicNotice + " / " + _relicObservation?.Gap + " / " + _capture.Diagnostics + " / " + _update.RawScene + " / " + _update.SelectedWeapon?.DisplayName +
                " / received frame " + _frame?.Revision + " / HUD " + ActiveHud + " / usable player " +
                _lastMapDirection?.PlayerVisible + " / key " + RunSettings().Kit.Contains(StoneswordKey.Name) +
                " / field " + GameCard(true).Body);
            Check(condition(), scenario);
        }
        string Route() => string.Join(" → ", _mapDirection!.Journey.Steps.Select(s => s.Name + " " + s.Action));
        var scratch = Directory.CreateTempSubdirectory("NightreignCompanion-Fixture-");
        try
        {
            // Capture the disconnected entry first. The replay itself always starts with an isolated collection.
            SavePlayPreview(Path.Combine(Path.GetDirectoryName(report)!, "window-opening-home.png"));
            BeginReplayCollection(scratch.FullName);
            fixture.Show();
            var dpi = VisualTreeHelper.GetDpi(fixture);
            fixture.Width = images[0].PixelWidth / dpi.DpiScaleX;
            fixture.Height = images[0].PixelHeight / dpi.DpiScaleY;
            // A totally off-monitor WPF window is occlusion-throttled by DWM.
            // Keep only the outer corner of the artificial pulse inside the desktop.
            fixture.Left = SystemParameters.PrimaryScreenWidth - 6;
            fixture.Top = SystemParameters.PrimaryScreenHeight - 6;
            if (PresentationSource.FromVisual(fixture) is HwndSource { CompositionTarget: { } surface })
                surface.RenderMode = RenderMode.SoftwareOnly;
            fixture.UpdateLayout();
            await Task.Delay(200);
            var handle = new WindowInteropHelper(fixture).Handle;
            Check(WindowCatalog.TryGetWindow(handle, out var window) && window.ProcessId == Environment.ProcessId
                && window.ClientBounds.Width == images[0].PixelWidth && window.ClientBounds.Height == images[0].PixelHeight,
                "source is the exact-size local fixture");
            Log($"corner={window!.ClientBounds} at {dpi.DpiScaleX}");
            ticker.Start();
            _settings = _settings with { Temporary = true, AutoRole = true, PreferredFamily = "", RouteFocus = "auto", Nightlord = "", PreferredBuild = "" };
            await _capture.StartAsync(handle);
            _windowHandle = handle; _connected = true; _runId++;
            _status.Text = "本机窗口回放 · 仅核对地图、装备和提示。";
            if (arrival)
            {
                await CheckArrivalReplayAsync(image, images, Until, Check, Log, Path.GetDirectoryName(report)!, coaching);
                Disconnect();
                Check(_party.Observed == null && _owned.Count == 0 && _lastMapDirection == null, "disconnect clears the pickup trial");
                CheckArrivalScales(images, Check);
                return;
            }
            if (files.Length == 6)
            {
                await CheckSoloZoomAsync(image, images, Until, Check, Log, Path.GetDirectoryName(report)!, coaching);
                Disconnect();
                Check(_party.Observed == null && _owned.Count == 0 && _lastMapDirection == null, "disconnect clears the solo trial");
                return;
            }
            if (extended)
            {
                await CheckReplayOpeningAsync(image, images, Until, Check, Log);
                image.Source = images[0];
            }
            await Until(() => _owned.Any(x => x.SlotId == "list-0" && BuildGuide.StarterRole(x.Weapon) == "铁眼"), "inventory reaches a physical starter slot");
            Check(_capture.CopyIntervalMs == 250, "inventory restores full readback cadence");
            image.Source = images[1];
            await Until(() => _mapDirection is { Journey.Steps.Length: >= 2 } && _readings.Boss == "三头野兽" && _readings.Level == 1,
                "the game loop resolves the overview, player, level and matchup");
            Log(Route());
            _status.Text = "本机窗口回放 · 测试画面";
            SavePlayPreview(Path.Combine(Path.GetDirectoryName(report)!, "window-overview.png"));
            if (extended)
            {
                var owned = _owned.Select(x => (x.SlotId, x.Weapon.DisplayName)).ToArray();
                image.Source = images[6];
                await Until(() => _update.RawScene == VisionScene.Loot && _update.StableScene == VisionScene.Loot &&
                    _update.SelectedWeapon is { IsResolved: true } && GameCard(true).Title.Contains("弯刃大刀"),
                    "ground inspection reaches the real equipment advisor");
                Log(GameCard(true).Title + " / " + GameCard(true).Body);
                Check(_mapDirection == null && _owned.Select(x => (x.SlotId, x.Weapon.DisplayName)).SequenceEqual(owned) &&
                    !BuildGuide.Rank(RunSettings(), _owned).CounterReady,
                    "inspecting a drop neither acquires it nor removes the missing counter");
                image.Source = images[1];
                await Until(() => _mapDirection is { Journey.Steps.Length: >= 2 }, "the route reopens after the drop");
            }
            var before = _frame!.Revision;
            var focused = _mapDirection!;
            var region = focused.MarkCircle(focused.Journey.Circle!.Center, focused.Mapping.Apply(
                focused.Journey.Circle.Center with { X = focused.Journey.Circle.Center.X + .09 }));
            Check(region != null, "a manually drawn sub-circle fits inside the confirmed safe area");
            _lastMapDirection = region;
            ReplanCurrentFrame(); RefreshExpedition();
            Check(_mapDirection?.Journey.Circle is { Manual: true } manual && _mapDirection.Journey.Steps.All(s => manual.Contains(s.Point)),
                "the play panel constrains the current itinerary to a manual boundary");
            SavePlayPreview(Path.Combine(Path.GetDirectoryName(report)!, "window-boundary.png"));
            _lastMapDirection = _mapDirection!.RestoreCircle(_frame.CapturedAt);
            ReplanCurrentFrame(); RefreshExpedition();
            Check(_mapDirection?.Journey.Circle == focused.Journey.Circle && _mapDirection.Journey.HasNext,
                "automatic bounds and useful stops recover on the same frame");
            var source = _boundTarget!;
            Check(ConfirmKey("黄金树弓", source) && !ConfirmKey("黄金树弓", source), "explicit acquisition is counted exactly once");
            Check(_frame.Revision == before && _mapDirection?.Journey.Readiness.Contains("黄金树弓已拿到") == true &&
                _mapDirection.Journey.Steps.All(s => !s.Action.Contains("找弓")), "same-frame replan after a key pickup");
            Log(Route());
            SavePlayPreview(Path.Combine(Path.GetDirectoryName(report)!, "window-key.png"));
            var corrected = _owned.Single(x => x.Weapon.Fingerprint.StartsWith("manual:", StringComparison.Ordinal));
            _settings = _settings with { Kit = _settings.Kit.Add(BuildGuide.Materials[1]) };
            Check(ForgetWeapon(corrected), "the same removal path as the play panel removes the simulated weapon");
            RenderInventory();
            Check(_frame.Revision == before && !BuildGuide.Rank(RunSettings(), _owned).CounterReady &&
                !_settings.Kit.Contains(BuildGuide.Materials[1]) && _mapDirection?.Journey.Readiness.Contains("找黄金树弓") == true &&
                _mapDirection.Journey.Steps.Any(s => s.Action.Contains("找弓") || s.Action.Contains("圣对策")),
                "losing the key immediately restores both the holy and weapon gaps without inheriting an upgrade");
            if (images.Length >= 12)
            {
                var stillEquipped = _settings.Opening;
                Check(stillEquipped != null && _settings.PreferredBuild == "圣弓" && ConfirmKey("蛇弓", source),
                    "the real relic-screen sequence leads into a simulated status key confirmation");
                var changedBuild = BuildGuide.Rank(RunSettings(), _owned);
                Check(changedBuild is { Active.Spec.Name: "异常弓", Active.Enabler: "蛇弓", Switched: true, MissingCounter: "圣" }
                    && _mapDirection?.Journey.DecisionNeeds is { BuildName: "异常弓", HasKey: true, CounterGoal: "圣" }
                    && _settings.Opening == stillEquipped, "the confirmed set stays equipped as the key changes the goal");
                Log("serpent pivot " + Route());
                SavePlayPreview(Path.Combine(Path.GetDirectoryName(report)!, "window-relic-pivot.png"));
                Check(ForgetWeapon(_owned.Single(i => BuildGuide.Label(i.Weapon) == "蛇弓")), "undo the simulated status key");
                RenderInventory();
                Check(_mapDirection?.Journey.DecisionNeeds is { BuildName: "圣弓", NeedKey: true } &&
                    _settings.Opening == stillEquipped, "losing the enabler returns to the collection opener");
            }
            SetRun(_settings with { PreferredBuild = "异常弓" });
            Log("preferred " + Route());
            Check(_mapDirection!.Journey.Steps.Any(s => s.Action.Contains("中毒")), "manual build changes the ordered stops on this map");
            SavePlayPreview(Path.Combine(Path.GetDirectoryName(report)!, "window-status-bow.png"));
            SetRun(_settings with { PreferredBuild = "" });
            var prior = _mapDirection!;
            var end = prior.Journey.Points.First(p => p.Kind == PoiKind.Township);
            PickEndpoint(prior.Mapping.Apply(end.Position));
            Log("target " + Route());
            Check(_mapDirection!.Journey is { Endpoint: >= 0 } selected && selected.Goal == selected.Endpoint && selected.Steps.Length > 1,
                "the preview pins a destination with useful intermediate stops");
            SavePlayPreview(Path.Combine(Path.GetDirectoryName(report)!, "window-goal.png"));
            PickEndpoint(null);
            image.Source = images[2];
            await Until(() => _mapDirection is { Journey.Returning: true, Journey.Steps.Length: > 1 }, "ring entry leads into a new route");
            Log(Route());
            SavePlayPreview(Path.Combine(Path.GetDirectoryName(report)!, "window-ring.png"));
            image.Source = images[3];
            await Until(() => _mapDirection is { Mapping.Scale: > 1.5, Journey.Returning: false, Journey.HasNext: true }, "zoom retains the registered itinerary");
            Log(Route());
            var current = _mapDirection!;
            var index = current.Journey.Next;
            before = _frame!.Revision;
            Log($"Exclusion preflight: index={index} visible={current.PlayerVisible} fresh={CurrentOverlayObservation(_frame, DateTimeOffset.UtcNow)} " +
                $"age={(DateTimeOffset.UtcNow-_frame.CapturedAt).TotalMilliseconds:0}ms raw={_update.RawScene} " +
                $"boundary={current.NeedsBoundary} points={current.Journey.Points.Length} revision={_frame.Revision}");
            MarkPlayStep(index, current, "危险");
            Log($"Exclusion result: {_status.Text} committed={_lastMapDirection?.Journey.Excluded.ContainsKey(index)} displayed={_mapDirection != null}");
            Check(_mapDirection?.Journey.Excluded.ContainsKey(index) == true && !_mapDirection.Journey.Steps.Any(s => s.Index == index),
                "the live board removes an unsafe stop immediately");
            await Until(() => _frame!.Revision > before + 4 && _mapDirection?.Journey.Excluded.ContainsKey(index) == true,
                "subsequent screenshots cannot undo an exclusion");
            Log(Route());
            image.Source = images[0];
            await Until(() => _update.StableScene == VisionScene.Inventory && _update.RawScene == VisionScene.Inventory &&
                !_update.MapIsOpen && _mapDirection == null, "inventory switch clears all map geometry");
            image.Source = images[2];
            await Until(() => _mapDirection is { Journey.Returning: true } && _mapDirection.Journey.Excluded.ContainsKey(index),
                "reopening the map retains the exclusion and detects the ring again");
            Log(Route());
            if (extended) await CheckReplayResultsAsync(image, images, Until, Check);
        }
        finally
        {
            ticker.Stop(); Disconnect(); fixture.Close();
            _openingRelics.Changed -= RecheckOpening;
            scratch.Delete(recursive: true);
        }
        Check(_owned.Count == 0 && _mapDirection == null && _lastMapDirection == null && _readings.Boss == "" && _settings.Kit.Count == 0,
            "disconnect clears this run");
    }
}
