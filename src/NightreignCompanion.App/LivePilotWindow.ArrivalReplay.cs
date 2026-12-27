using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    // The fixture feeds captured screens into the ordinary WGC loop. All
    // counterfactual gear, levels and key removals are local to this run.
    private async Task CheckArrivalReplayAsync(Image image, BitmapFrame[] frames, Func<Func<bool>, string, Task> until,
        Action<bool, string> check, Action<string> log, string folder, bool coaching)
    {
        _settings = _settings with { Temporary = true };
        ApplyOpening(new("铁眼", "三头野兽", "", false, null));
        await until(() => _preparation == Preparation.Departure && _party.Observed == 1 &&
            _document != null && ExpeditionParty.Highlight(_document) == "三头野兽",
            "the highlighted target and one-person departure control are independently readable");
        check(!CanRecord && _readings.Boss.Length == 0, "previewing Gladius does not establish a run");
        image.Source = frames[1];
        await until(() => ActiveHud && _readings.Level == 1 && _readings.Flasks == 3 &&
            _readings.RecentRunes(_frame!.CapturedAt, 1) == 0, "the landed player has three flasks and no runes");
        image.Source = frames[2];
        await until(() => _mapDirection is { PlayerVisible: true, Journey.Steps.Length: >= 3 } &&
            _mapDirection.Journey.Points.Count(p => p.Kind == PoiKind.Evergaol) == 4 &&
            _mapDirection.Journey.DecisionNeeds is { LowHealth: true, Runes: 15000, Solo: true },
            "first map resolves the player, four prison disks and a solo emergency");
        check(_mapDirection!.Journey.Steps.Take(3).Select(s => s.Name).SequenceEqual(new[] { "赐福", "教堂", "要塞" }) &&
            GameCard(true).Detail.Contains("升到3级"), "the first route banks runes, then adds a flask and searches a fort");
        SaveRouteProof(folder, "landing");
        image.Source = frames[3];
        await until(() => _mapDirection is { Mapping.Scale: > 2.7, PlayerVisible: true, Journey.NextName: "赐福" },
            "a detailed map keeps the same first destination");
        image.Source = frames[4];
        await until(() => ActiveHud && GameCard(true).Pin is { Name: "赐福", Turn: > 29 and < 42 },
            "a closed map projects the grace to the right of the current compass heading");
        SaveRouteProof(folder, "compass");
        image.Source = frames[5];
        await until(() => _mapDirection is { Mapping.Scale: > 2.7, PlayerVisible: true } &&
            _readings.RecentRunes(_frame!.CapturedAt, 2) == 11302 && GameCard(true).Title.StartsWith("教堂") &&
            (GameCard(true).Body + GameCard(true).Readiness).Contains("圣杯"), "a panned deep zoom resolves the church and its specific flask action");
        log($"church: {GameCard(true).Body} / {GameCard(true).Readiness} / boundary expired={_mapDirection!.NeedsBoundary}");
        SaveRouteProof(folder, "church");
        image.Source = frames[6];
        await until(() => _mapDirection is { Mapping.Scale: < 1.1, Journey.Returning: true } &&
            _readings.Flasks == 4 && GameCard(true).Body.Contains("白圈"),
            "the fourth flask and changed boundary give immediate priority to returning");
        SaveRouteProof(folder, "return");
        image.Source = frames[7];
        await until(() => ActiveHud && GameCard(true).Pin is { Turn: < -40, Name: "回白圈内" },
            "the closed map points left toward the last safe entry");
        image.Source = frames[8];
        await until(() => _mapDirection is { Mapping.Scale: > 1.6, Journey.Returning: true },
            "opening a different magnification updates the entry leg");
        image.Source = frames[9];
        await until(() => ActiveHud && GameCard(true).Pin is { Turn: < -10 and > -30 }, "turning to the north brings the entry closer");
        image.Source = frames[10];
        await until(() => ActiveHud && GameCard(true).Pin is { Turn: > 5 and < 24 }, "rotating past the bearing moves the tip to the opposite side");
        check(!RunSettings().Kit.Contains(StoneswordKey.Name), "no preview or earlier map granted a key");
        image.Source = frames[11];
        await until(() => _mapDirection is { Journey.Returning: false, Task.Heading: "大教堂" } &&
            _mapDirection.Journey.DecisionNeeds is { HasStoneswordKey: true, Runes: 11302, Level: 2 },
            "pickup notice in the zoomed map establishes the key without opening inventory");
        var first = GameCard(true);
        log(first.Body + " / " + first.Readiness + " / " + first.Detail);
        check(first.Body.Contains("钥匙") && first.Readiness.Contains("3级") && first.Detail.Contains("4级") &&
            _mapDirection!.Journey.Steps.All(s => s.Name != "封印监牢"), "the key is held in reserve while underlevelled");
        if (coaching) await CheckCoachReplayAsync(folder, until, check, log);
        SaveRouteProof(folder, "held");
        image.Source = frames[12];
        await until(() => _update.StableScene == VisionScene.Inventory &&
            _owned.Any(i => i.SlotId == "list-0" && BuildGuide.StarterRole(i.Weapon) == "铁眼") &&
            StoneswordKey.Evidence(_frame!, _update, _document!) == "item-0",
            "the starter bow is selected while the key remains visible in the first consumable slot");
        check(GameCard(true).Detail.Contains("黄金树弓") && GameCard(true).Detail.Contains("圣"), "equipment advice explains the missing holy counter");
        SaveRouteProof(folder, "inventory");
        image.Source = frames[11];
        await until(() => _mapDirection is { Task.Heading: "大教堂", Journey.DecisionNeeds.HasStoneswordKey: true },
            "reopening the same map retains the key after the equipment view");
        check(_mapDirection?.Journey.DecisionNeeds?.HasWeapon == false,
            "inspecting the physical slot alone cannot confirm the attack option");
        if (coaching) await CheckConfirmedBowAsync(until, check);
        else check(SetOwnedPosition("list-0", "主手"),
            "simulation explicitly confirms the starter bow as primary after inspecting its slot");
        var before = _frame!.Revision;
        _carried.Dismiss(StoneswordKey.Name);
        SetRun(_settings with { LevelOverride = 5, PreferredBuild = "异常弓" });
        check(_frame.Revision == before && _mapDirection?.Task is { Action: var action, Branch: var miss } &&
            action.Contains("宝箱") && miss.Contains("没找到") && !_mapDirection.Journey.Steps.Any(s => s.Name == "封印监牢"),
            "simulated missing key on the unchanged frame offers a fallback instead of a prison");
        var saveMissing = PrepareRouteProof(folder, "simulated-missing", true);
        var searchPlan = _mapDirection!;
        var searched = searchPlan.ActionIndex;
        void UpdateBoard()
        {
            var opt = RunSettings();
            _board!.Render(opt, BuildGuide.Rank(opt, _owned), [.. _owned], _mapDirection, GameCard(true));
        }
        UpdateBoard();
        check(_board!.SiteProgress.IsEnabled && _board.SiteProgress.Content.ToString()!.Contains("没找到"),
            "the local action refers to the chest even though the itinerary has moved on");
        _board.SiteProgress.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        UpdateBoard();
        check(_mapDirection!.Task?.Searched == searched && _mapDirection.Journey.Excluded.ContainsKey(searched) &&
            !_mapDirection.Journey.Completed.Contains(searched) && _mapDirection.Journey.Steps.All(s => s.Index != searched) &&
            _board.SiteProgress.Visibility == Visibility.Collapsed && _board.KeyCorrection.Visibility == Visibility.Visible,
            "reporting a missed chest neither clears the site nor consumes the next leg");
        var saveSearched = PrepareRouteProof(folder, "simulated-searched", true);
        log($"Age before correction {(DateTimeOffset.UtcNow - _frame!.CapturedAt).TotalMilliseconds:F0} ms, recording={CanRecord}");
        _board.KeyCorrection.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        check(_settings.Kit.Contains(StoneswordKey.Name) && _mapDirection.Journey.Steps.Count(s => s.Name == "封印监牢") == 1,
            "a later manual correction can promote one prison without a new frame");
        // Replay the alternate fork from the original unmarked search.
        _lastMapDirection = _mapDirection = searchPlan;
        SetRun(_settings with { Kit = _settings.Kit.Add(StoneswordKey.Name) });
        check(_mapDirection!.Journey.Steps.Count(s => s.Name == "封印监牢") == 1 &&
            _mapDirection.Journey.Steps.All(s => _mapDirection.Journey.Circle!.Contains(s.Point)),
            "simulated level five with starter bow and one key routes to one in-circle prison");
        log(string.Join(" > ", _mapDirection.Journey.Steps.Select(s => s.Name)));
        // PNG encoding can outlive the captured pose. Keep the real expiry
        // checks active and defer encoding until both outdoor actions are done.
        var saveReady = PrepareRouteProof(folder, "simulated-ready", true);
        // Reuse the outdoor HUD to exercise both actions after closing the
        // map. The chest outcome and age in this branch are counterfactual.
        var prepared = _mapDirection!;
        _lastMapDirection = _mapDirection = searchPlan;
        _carried.Dismiss(StoneswordKey.Name);
        SetRun(_settings with { Kit = _settings.Kit.Remove(StoneswordKey.Name) });
        log($"Before closing: age={(ObservationTime - _frame.CapturedAt).TotalSeconds:F2}s, player={_lastMapDirection?.PlayerVisible}, boundary={_lastMapDirection?.NeedsBoundary}, chest={WaypointCoach.RecentChest(searchPlan, ObservationTime)?.Name}");
        image.Source = frames[10];
        await until(() => ActiveHud && FieldChest(RunSettings()) is { Missed: false, Name: "大教堂" },
            "closing the map retains access to the last nearby great church");
        var original = FieldChest(RunSettings())!;
        _lastMapDirection = _lastMapDirection! with { LastPlayerAt = ObservationTime.AddSeconds(-22) };
        ReplanCurrentFrame();
        UpdateBoard();
        var recalled = GameCard(true);
        check(_mapDirection == null && _fieldJourney == null && recalled.Pin == null && recalled.Placement == OverlayPlacement.Field && recalled.Body.Contains("祭坛后") &&
            recalled.Detail.Contains("要塞") && _board.SiteProgress.IsEnabled &&
            _board.KeyCorrection.Visibility == Visibility.Visible,
            "after geometry expires the outdoor card retains only the chest task and a conditional fallback");
        ReportEmptyChest(original);
        check(!_lastMapDirection.Journey.Excluded.ContainsKey(searched), "a report from a different sighting is rejected");
        var closedProof = PrepareRouteProof(folder, "simulated-closed", true);
        _board.SiteProgress.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        UpdateBoard();
        check(_lastMapDirection.Journey.Excluded.GetValueOrDefault(searched) == LiveJourney.SearchedWithoutKey &&
            !_lastMapDirection.Journey.Completed.Contains(searched) && _board.SiteProgress.Visibility == Visibility.Collapsed &&
            _board.KeyCorrection.Visibility == Visibility.Visible && GameCard(true).Body.Contains("跳过监牢"),
            "reporting a miss outdoors excludes the observed chest without advancing the next destination");
        _board.KeyCorrection.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        UpdateBoard();
        check(_settings.Kit.Contains(StoneswordKey.Name) && FieldChest(RunSettings()) == null &&
            _board.KeyCorrection.Visibility == Visibility.Collapsed && _fieldJourney == null && GameCard(true).Pin == null &&
            GameCard(true).Placement == OverlayPlacement.Field && GameCard(true).Body.Contains("石剑钥匙") && GameCard(true).Detail.Contains("监牢"),
            "correcting a missed pickup outdoors cannot restore obsolete geometry");
        var confirmProof = PrepareRouteProof(folder, "simulated-report", true);
        saveMissing();
        saveSearched();
        saveReady();
        closedProof();
        confirmProof();
        _lastMapDirection = prepared;
        image.Source = frames[11];
        // Encoding full-size PNGs can outlast the production freshness
        // limit. Test the next decision on a new observation of the same map.
        await until(() => _frame!.Revision > before && _mapDirection is { PlayerVisible: true } fresh &&
            fresh.Journey.Steps.Count(s => s.Name == "封印监牢") == 1 &&
            (DateTimeOffset.UtcNow - _frame.CapturedAt).TotalSeconds < 1.8,
            "a fresh map still carries one prison after the key decision");
        before = _frame!.Revision;
        check(ConfirmKey("黄金树弓", _boundTarget!) && _frame.Revision == before &&
            _mapDirection?.Journey.DecisionNeeds is { HasKey: true, BuildName: "圣弓", CounterGoal: "" } &&
            BuildGuide.Rank(RunSettings(), _owned).Switched && GameCard(true).Detail.Contains("从异常弓转用圣弓"),
            "simulated Erdtree Bow changes an unlocked status build and clears the holy gap on that frame");
        SaveRouteProof(folder, "simulated-pivot", true);
        check(ForgetWeapon(_owned.Single(i => BuildGuide.Label(i.Weapon) == "黄金树弓")),
            "clear the manual test copy before exercising automatic recognition");
        RenderInventory();
        // No screenshot exists for a second acquired weapon in this outing.
        // Test the automatic optical path with text-only synthetic evidence
        // through the same capture window, profile and two-frame slot gate.
        var w = frames[0].PixelWidth; var h = frames[0].PixelHeight;
        image.Source = ItemTestPanel(w, h, "黄金树弓", false);
        await until(() => _update is { RawScene: VisionScene.Loot, StableScene: VisionScene.Loot,
                SelectedWeapon.IsResolved: true } && ItemCatalog.Normalize(_update.SelectedWeapon.DisplayName) == "黄金树弓",
            "synthetic ground name is optically recognized through WGC");
        check(!BuildGuide.Rank(RunSettings(), _owned).Switched && _owned.Count == 1,
            "a holy weapon offered on the ground cannot silently pivot a build");
        log("synthetic ground: " + GameCard(true).Body + " / " + GameCard(true).Detail);
        check(GameCard(true).Body.Contains("拿到后可转圣弓") && GameCard(true).Detail.Contains("三头野兽") &&
            GameCard(true).Detail.Contains("圣"), "the ground suggestion names the matchup before any acquisition");
        var previewProof = PrepareRouteProof(folder, "gear-preview", true);
        image.Source = ItemTestPanel(w, h, "黄金树弓", true);
        await until(() => _update is { StableScene: VisionScene.Inventory, ConfirmedInventorySlot: "list-1" } &&
            _owned.Count == 2 && _owned.Any(i => i.SlotId == "list-1" && !i.Weapon.NameHumanConfirmed &&
                BuildGuide.Label(i.Weapon) == "黄金树弓") &&
            BuildGuide.Rank(RunSettings(), _owned) is { Switched: true, Active.Spec.Name: "圣弓", CounterReady: true },
            "synthetic physical second slot alone triggers the automatic switch after confirmation");
        var held = GameCard(true);
        log("synthetic inventory: " + held.Body + " / " + held.Detail);
        check(held.Body.Contains("先别换") && held.Detail.Contains("铁之眼的弓") &&
            held.Detail.Contains("从异常弓转用圣弓") && held.Detail.Split("7级").Length == 2,
            "the pivot names the interim weapon and states its estimated requirement once");
        var acquiredProof = PrepareRouteProof(folder, "gear-held", true);
        image.Source = frames[11];
        await until(() => _mapDirection is { Journey.DecisionNeeds.BuildName: "圣弓" } &&
            GameCard(true).Detail.Contains("黄金树弓"), "the optical switch reaches the actual map planner and visible rationale");
        var routeProof = PrepareRouteProof(folder, "gear-route", true);
        image.Source = ItemTestPanel(w, h, "蛇弓", true);
        await until(() => _update.ConfirmedInventorySlot == "list-1" && _owned.Count == 2 &&
            _owned.Any(i => i.SlotId == "list-1" && BuildGuide.Label(i.Weapon) == "蛇弓") &&
            BuildGuide.Rank(RunSettings(), _owned) is { Switched: false, Active.Spec.Name: "异常弓", MissingCounter: "圣" },
            "an optical replacement in that same slot restores the original build and missing counter");
        image.Source = frames[11];
        await until(() => _mapDirection is { Journey.DecisionNeeds.BuildName: "异常弓", Journey.DecisionNeeds.CounterGoal: "圣" },
            "reopening the map after losing the holy bow restores the separate matchup gap");
        var replaced = GameCard(true);
        log("replacement map: " + replaced.Body + " / " + replaced.Detail + " / " + replaced.Readiness);
        var replacementProof = PrepareRouteProof(folder, "gear-replaced", true);
        previewProof();
        acquiredProof();
        routeProof();
        replacementProof();
        check(replaced.Detail.Contains("留意黄金树弓"),
            "the visible map explains what to look for again after the slot replacement");
        SetRun(_settings with { LevelOverride = null, PreferredBuild = "", Kit = [] });
        _carried = new(); // Test the dim field cell independently of the earlier inventory and pickup.
        if (coaching)
        {
            ChangeCoach(true);
            _showGladiusNotes = true;
        }
        image.Source = frames[13];
        await until(() => ActiveHud && _readings.Level == 1 && _readings.RecentRunes(_frame!.CapturedAt, 1) == 0 &&
            _lastMapDirection is { PlayerVisible: false } && GameCard(true).Pin == null,
            "a verified level loss revokes the stale pre-respawn position and compass");
        await until(() => ActiveHud && RunSettings().Kit.Contains(StoneswordKey.Name) && GameCard(true).Pin == null,
            "two dim quick-slot readings establish possession without a map, toast or inventory selection");
        check(!GameCard(true).Body.Contains("监牢") && !GameCard(true).Detail.Contains("优先看圈内"),
            "a respawn takes precedence over a newly visible key");
        if (coaching) check(GameCard(true).Coach is { Priority: CoachPriority.Recovery, Leg: null, Flag: null },
            "the actual replayed loss clears coaching geometry and outranks pinned notes");
        image.Source = frames[14];
        await until(() => _update.StableScene == VisionScene.Results && _owned.Count == 0 &&
            _lastMapDirection == null && RunSettings().Kit.Count == 0, "the results screen clears the route, simulation and carried key");
    }

    // Resampling checks isolate the visual primitives. They do not establish
    // acceptance on other physical displays or native game resolutions.
    private static void CheckArrivalScales(BitmapFrame[] frames, Action<bool, string> check)
    {
        foreach (var width in new[] { 1280, 1366, 1536, 1600, 1920, 2560, 3840 })
        {
            int height = (int)Math.Round(width * 9d / 16);
            var source = new CaptureIdentity("arrival-scale", "replay", 1, width, height);
            var bytes = new byte[checked(width * height * 4)];
            PixelFrame Sample(int index)
            {
                BitmapSource bitmap = frames[index];
                if (bitmap.PixelWidth != width)
                    bitmap = new TransformedBitmap(bitmap, new ScaleTransform((double)width / bitmap.PixelWidth,
                        (double)height / bitmap.PixelHeight));
                new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0).CopyPixels(bytes, width*4, 0);
                return new(width, height, width*4, bytes, index+1, DateTimeOffset.UtcNow, source);
            }
            var points = EvergaolDetector.Locate(Sample(2));
            check(points.Count == 4 && EvergaolDetector.Locate(Sample(6)).Count == 4 &&
                new[] { new NormalizedPoint(.633,.378), new(.872,.495), new(.701,.593), new(.806,.685) }
                    .All(goal => points.Any(p => LiveJourney.Distance(goal,p) < .003)), $"both overviews retain their four prison disks at width {width}");
            var poses = new[] { (4, 133d), (7, 62d), (9, 359d), (10, 326d) };
            check(poses.All(p =>
            {
                var screen = Sample(p.Item1);
                return HudCompass.Heading(screen) is { } yaw && Math.Abs(HudCompass.Wrap(yaw - p.Item2)) < 2 &&
                    EvergaolDetector.Locate(screen).Count == 0 && !StoneswordKey.PickupIcon(screen) &&
                    !StoneswordKey.Shape(screen, 217, 1130, 1, true);
            }), $"four bearings are consistent without phantom prisons or keys at width {width}");
            var receipt = Sample(11);
            var inventory = Sample(12);
            check(ExpeditionHud.Visible(receipt) && StoneswordKey.PickupIcon(receipt) &&
                InventoryCursor.Locate(inventory) == "list-0" && StoneswordKey.Shape(inventory,140,823,1) &&
                StoneswordKey.Shape(Sample(13),217,1130,1,true),
                $"receipt, separate inventory cell and dim quick slot remain distinguishable at width {width}");
        }
    }

    private static BitmapSource ItemTestPanel(int w, int h, string name, bool inventory)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(w / 1920d, h / 1080d));
            dc.DrawRectangle(Palette.Background, null, new Rect(0, 0, 1920, 1080));
            void Caption(string text, int x, int y, double size) =>
                dc.DrawText(new FormattedText(text, System.Globalization.CultureInfo.GetCultureInfo("zh-CN"),
                    FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), size, Brushes.White, 1), new Point(x, y));
            Caption("识别测试样本", 800, 40, 20);
            if (inventory)
            {
                Caption("装备", 255, 128, 24);
                Caption(name, 741, 299, 23);
                Caption("关闭", 110, 990, 22);
                Caption("详细信息", 320, 990, 22);
                dc.DrawRectangle(Palette.Panel, new Pen(Brushes.White, 4), new Rect(210, 263, 92, 104));
            }
            else
            {
                Caption("捡拾道具", 934, 864, 23);
                Caption(name, 352, 412, 24);
            }
            dc.Pop();
        }
        var result = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        result.Render(visual);
        result.Freeze();
        return result;
    }

    private void SaveRouteProof(string folder, string stage, bool simulated = false) =>
        PrepareRouteProof(folder, stage, simulated)();

    // Capture the current presentation immediately, but allow slower PNG
    // encoding after a burst of same-frame button presses has finished.
    private Action PrepareRouteProof(string folder, string stage, bool simulated)
    {
        if (_frame == null) throw new InvalidOperationException("No observed frame for this proof.");
        var scene = GameCard(true);
        if (simulated) scene = scene with { Title = scene.Placement == OverlayPlacement.Field
            ? "推演 · " + scene.Title.Replace("上次 · ", "") : "推演   /   " + scene.Title };
        if (_update.StableScene == VisionScene.Inventory) scene = scene with { Placement = OverlayPlacement.Equipment };
        var shown = scene.Coach is { } focus ? focus.Input.Fix is { } fix ? focus.Filter(fix) : null : _mapDirection;
        var overlay = shown?.Geometry(_frame.Revision);
        var drawing = new LiveOverlay.LiveOverlayDrawing();
        drawing.Update(overlay?.Projection, overlay?.Marks ?? [], null, scene, _settings.OverlayScale, _settings.OverlayOpacity, _settings.OverlayCorner);
        int w = _frame.Width, h = _frame.Height;
        drawing.Measure(new Size(w, h));
        drawing.Arrange(new Rect(0,0,w,h));
        drawing.UpdateLayout();
        var image = new DrawingVisual();
        using (var dc = image.RenderOpen()) dc.DrawImage(Bitmap(_frame), new Rect(0, 0, w, h));
        var preview = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        preview.Render(image); preview.Render(drawing);
        return () =>
        {
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(preview));
            using var file = File.Create(Path.Combine(folder, "window-arrival-" + stage + ".png"));
            png.Save(file);
        };
    }
}
