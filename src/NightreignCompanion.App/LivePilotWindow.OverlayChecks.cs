using System.Collections.Immutable;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NightreignCompanion.Capture;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    internal async Task<string> RunOverlaySmokeAsync()
    {
        var result = new StringBuilder(); var checks = 0;
        void Check(bool success, string label) { if (!success) throw new InvalidOperationException(label); result.AppendLine("PASS " + label); checks++; }
        CheckExpeditions(Check); CheckLiveJourney(Check); CheckOpeningRelics(Check); CheckRelicResume(Check);
        CheckCommunity(Check);
        CheckWaypointTasks(Check); CheckKeyEvidence(Check);
        CheckCoaching(Check);
        CheckFieldDocumentPairing(Check);
        var timing=new NightreignCompanion.Core.FramePractice(60,90,12);
        timing.Record(TimeSpan.FromSeconds(1.45));
        timing.Record(TimeSpan.FromSeconds(3.01));
        timing.Advance(TimeSpan.FromSeconds(4.33));
        var trainer=new FramePracticeWindow { ShowActivated=false,ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-16000,Top=-16000 };
        trainer.SetPreview(timing);
        trainer.Show(); trainer.UpdateLayout();
        try
        {
            var area=(FrameworkElement)trainer.Content;
            Check(area.ActualWidth>=530 && area.ActualHeight>520 && timing.Prompt,"practice window renders an independent visual lead cue");
            var reference=new RenderTargetBitmap((int)area.ActualWidth,(int)area.ActualHeight,96,96,PixelFormats.Pbgra32);
            reference.Render(area);
            var proof=new PngBitmapEncoder();proof.Frames.Add(BitmapFrame.Create(reference));
            using var file=File.Create(Path.Combine(RepositoryPaths.FindRoot(),"local","validation","frame-practice.png"));proof.Save(file);
            trainer.Modes.SelectedIndex = 1;
            trainer.UpdateLayout();
            Check(trainer.Tells is { Revealed: 6, Recalling: false } && trainer.Tells.IsVisible,
                "six normal Gladius tells are separate from simulated timing");
            var page = new RenderTargetBitmap((int)area.ActualWidth,(int)area.ActualHeight,96,96,PixelFormats.Pbgra32);
            page.Render(area);
            var capture = new PngBitmapEncoder(); capture.Frames.Add(BitmapFrame.Create(page));
            using var guide = File.Create(Path.Combine(RepositoryPaths.FindRoot(),"local","validation","gladius-practice.png"));
            capture.Save(guide);
            trainer.Tells.ShowAnswers(false);
            Check(trainer.Tells is { Revealed: 0, Recalling: true }, "recall practice hides all six responses");
            trainer.Tells.ShowAnswers(true);
            Check(trainer.Tells.Revealed == 6 && timing.Recorded == 2, "looking up responses cannot score a timing input");
        }
        finally {trainer.Close();}
        var source = new CaptureIdentity("orb-fixture","orb-fixture",1,640,360);
        var round = new OrbReview(source);
        var bow = new ObservedWeapon { Target=source,CatalogId="test-bow",AliasVerified=true,WeaponFamily="bow",DisplayName="测试弓",Fingerprint="a" };
        var sword = bow with {CatalogId="test-sword",WeaponFamily="greatsword",DisplayName="测试大剑",Fingerprint="b",
            UnknownAffixText=[new("强化翻滚攻击",default,null)]};
        Check(round.Add(bow) && round.Add(sword) && !round.Add(sword) && round.Choices.Count==2,"stable candidates stay distinct and repeated frames do not duplicate them");
        Check(round.Compare(bow,"追踪者","").Contains("测试大剑") && round.Compare(sword,"铁眼","bow").Contains("测试弓"),"orb comparison uses the inspected alternatives and current role or preference");
        Check(OrbReview.Tactic(sword,"追踪者","",[]).Contains("翻滚") && !round.Finish(source with {Generation=2},bow)
            && !round.Finish(source,sword with {DisplayName="unseen"}),"actual affix drives tactic; wrong generation or unlisted item cannot complete a review");
        Check(round.Finish(source,sword) && !round.Finish(source,bow) && !round.Add(bow),"one acquisition closes the review exactly once");
        var cancelled = new OrbReview(source);
        Check(cancelled.Add(bow) && cancelled.Finish(source,null) && !cancelled.Finish(source,bow),"cancellation cannot later acquire a viewed candidate");
        var beforeOrbSettings = _settings;
        _settings = _settings with { PreferredFamily="bow", RouteFocus="fire" };
        var orbPixels = new PixelFrame(640,360,2560,new byte[640*360*4],1,DateTimeOffset.UtcNow,source);
        var orbDocument = new OcrDocument(source,1,orbPixels.CapturedAt,[]);
        var untouched = JourneyState(orbPixels,orbDocument);
        var obtained = new OrbReview(source); obtained.Add(bow);
        Check(!untouched.HasPreferredWeapon && untouched.CounterGoal=="火" && _owned.Count==0,
            "inspection and cancellation leave both route needs unmet");
        Check(RecordOrbAcquisition(obtained,source,bow,true) && !RecordOrbAcquisition(obtained,source,bow,true)
            && _owned.Count==1 && JourneyState(orbPixels,orbDocument) is {HasPreferredWeapon:true, CounterGoal:""},
            "confirmed acquisition satisfies the preferred weapon and explicitly verified counter exactly once");
        _owned.Clear(); _settings=beforeOrbSettings;
        var passiveReview=new OrbReview(source); var passive=new OrbPassive("测试被动",["提升血量上限"],source);
        Check(passiveReview.AddPassive(passive) && passiveReview.Add(bow) && !RecordPassive(passiveReview,source with {Generation=2},passive)
            && RecordPassive(passiveReview,source,passive) && !RecordOrbAcquisition(passiveReview,source,bow,false) && _owned.Count==0 && _passives.Count==1,
            "passive acquisition shares the one-choice gate without adding a weapon");
        _passives.Clear();
        _passives.Add(new("测试跳跃被动",["强化跳跃攻击"],source));
        var styleBefore=_settings; _settings=_settings with {CombatStyle="跳跃攻击"};
        Check(OwnedPassiveTactic(source)?.Contains("跳攻")==true && OwnedPassiveTactic(source with {Generation=2}) is null,
            "confirmed action passive contributes tactics only to its source and matching style");
        _settings=_settings with {CombatStyle="稳健"};
        Check(OwnedPassiveTactic(source) is null,"passive does not imply a playstyle the player has not chosen");
        _settings=styleBefore; _passives.Clear();
        for(int i=0;i<6;i++) _owned.Add(new(bow,"携带","slot"+i));
        var replacement=new OrbReview(source); replacement.Add(sword); var discarded=_owned[2];
        Check(!RecordOrbAcquisition(replacement,source,sword,false) && !replacement.Closed && _owned.Count==6
            && !RecordOrbAcquisition(replacement,source,sword,false,discarded with {SlotId="absent"})
            && RecordOrbAcquisition(replacement,source,sword,false,discarded) && _owned.Count==6 && !_owned.Contains(discarded),
            "full bag rejects absent discard without consuming choice and replaces actual instance atomically");
        _owned.Clear();
        var oldUpdate=_update; _update=new() {LootOccurrenceId="shop-test"};
        _quote=new(source,CurrentOccurrence!,bow.Fingerprint,100,99);
        Check(!Affordable(bow) && ShopAdvice(bow).Contains("不足"),"shop cannot recommend unaffordable purchase");
        _quote=_quote with {Runes=120};
        Check(Affordable(bow) && !Affordable(sword),"affordability belongs only to the confirmed candidate");
        _update=_update with {LootOccurrenceId="next-shop"};
        Check(!Affordable(bow),"old quote cannot cross a loot occurrence"); _update=oldUpdate; _quote=null;
        var relicWindow=new RelicPlannerWindow {ShowInTaskbar=false, ShowActivated=false}; relicWindow.Show(); relicWindow.UpdateLayout();
        Check(relicWindow.ActualWidth>=760 && relicWindow.Content is ScrollViewer,"opening relic UI renders without a running game");
        var relicBitmap=new RenderTargetBitmap((int)relicWindow.ActualWidth,(int)relicWindow.ActualHeight,96,96,PixelFormats.Pbgra32); relicBitmap.Render(relicWindow);
        var relicPng=new PngBitmapEncoder(); relicPng.Frames.Add(BitmapFrame.Create(relicBitmap));
        using(var file=File.Create(Path.Combine(RepositoryPaths.FindRoot(),"local","validation","opening-relics.png"))) relicPng.Save(file);
        relicWindow.Close();
        Check(RelicPlannerWindow.Parse("{}").Owned.IsEmpty,"empty opening settings never invent owned relics");
        foreach(var invalidJson in new[]{"{\"Version\":1,\"Version\":2}","{\"Owned\":null}","{\"Slots\":[1,2,3]}","{\"Style\":\"unsupported\"}"})
        {
            bool rejected=false; try {RelicPlannerWindow.Parse(invalidJson);} catch(Exception ex) when(ex is ArgumentException or System.Text.Json.JsonException) {rejected=true;}
            Check(rejected,"malformed relic archive is rejected before mutation: "+invalidJson);
        }
        Check(GameOverlayPresentation.ShouldShow(true, true, true, false, false), "eligible foreground game permits the requested overlay");
        var ownCandidate = new CaptureWindow(new nint(1), "ELDEN RING NIGHTREIGN", Environment.ProcessId, new(0, 0, 640, 360));
        Check(!IsAutoGameWindow(ownCandidate) && !IsAutoGameWindow(ownCandidate with { ProcessId = Environment.ProcessId + 1, Title = "NightreignCompanion · 设置" }), "automatic game entry cannot capture this app or another companion by substring");
        Check(IsAutoGameWindow(ownCandidate with { ProcessId = Environment.ProcessId + 1 }) && !IsAutoGameWindow(ownCandidate with { ProcessId = Environment.ProcessId + 1, Title = "ELDEN RING NIGHTREIGN - Browser" }), "automatic connection accepts known game titles and rejects unrelated title suffixes");
        Check(!GameOverlayPresentation.ShouldShow(false, true, true, false, false), "manual hiding suppresses the surface without ending capture");
        Check(!GameOverlayPresentation.ShouldShow(true, false, true, false, false), "lost or mismatched target suppresses the overlay");
        Check(!GameOverlayPresentation.ShouldShow(true, true, false, false, false), "another foreground application suppresses the overlay");
        Check(!GameOverlayPresentation.ShouldShow(true, true, true, true, false) && !GameOverlayPresentation.ShouldShow(true, true, true, false, true), "editing and frozen previews cannot retain the play overlay");
        Check(GameOverlayPresentation.ShouldResume(true, false, false, true, true), "restored same foreground target may resume stopped capture once");
        Check(!GameOverlayPresentation.ShouldResume(false, false, false, true, true) && !GameOverlayPresentation.ShouldResume(true, true, false, true, true)
            && !GameOverlayPresentation.ShouldResume(true, false, false, false, true), "unobserved transitions, a failed resume or a replacement target cannot trigger automatic retries");
        foreach (var corner in Enum.GetValues<OverlayCorner>())
        {
            var rect = GameOverlayPresentation.CardBounds(640, 360, 1.6, corner);
            Check(rect.X >= 0 && rect.Y >= 0 && rect.Right <= 640 && rect.Bottom <= 360, "scaled " + corner + " card stays inside a small client");
        }
        foreach (var width in new[] { 1280, 1366, 1536, 1600, 1920, 2560, 3840 })
        {
            double height = width * 9d / 16;
            var field = GameOverlayPresentation.FieldBounds(width, height, 1);
            var note = GameOverlayPresentation.FieldBounds(width, height, 1, 2);
            var large = GameOverlayPresentation.FieldBounds(width, height, 1.6, 2);
            var wallet = GameOverlayPresentation.CardBounds(width, height, .8, OverlayCorner.RightTop);
            Check(field.X == note.X && field.Y == note.Y && note.Top > .13 * height && large.Bottom < .29 * height &&
                wallet.Top > .095 * height, $"at {width} the task stays under the compass and the upper card clears the wallet");
        }
        var tiny = GameOverlayPresentation.CardBounds(20, 18, 1, OverlayCorner.RightTop);
        Check(tiny.Right <= 20 && tiny.Bottom <= 18, "tiny client cannot create an offscreen or negative card");
        foreach (var size in new[] { (Width: 1920d, Height: 1080d), (Width: 2560d, Height: 1440d) })
        {
            var left = GameOverlayPresentation.CardBounds(size.Width, size.Height, 1.6, OverlayCorner.RightTop, OverlayPlacement.RelicDetail);
            var right = GameOverlayPresentation.CardBounds(size.Width, size.Height, .8, OverlayCorner.LeftBottom, OverlayPlacement.RelicCandidate);
            Check(left.Top >= size.Height * .875 && left.Bottom < size.Height * .92 && left.X == size.Width * .125,
                "relic strip sits below the effect region and above controls at " + size.Height);
            Check(right.X == size.Width * .5625 && right.Right < size.Width && right.Top == left.Top,
                "comparison advice follows the right detail instead of the configured corner at " + size.Height);
        }
        var wrappedDetail = GameOverlayPresentation.CardBounds(2560,1440,1,OverlayCorner.RightTop,OverlayPlacement.RelicDetail,.886);
        Check(wrappedDetail.Top > .886*1440 && wrappedDetail.Bottom < .92*1440,
            "wrapped third captions move the strip down without covering the footer");
        var invalid = false; try { GameOverlayPresentation.Validate(double.NaN, .9, OverlayCorner.RightTop); } catch (ArgumentException) { invalid = true; }
        Check(invalid, "nonfinite presentation settings are rejected");
        Check(!await EnterGameOverlayAsync(false) && !_connected && !_gameOverlayMode && IsVisible, "missing settings recovery retains setup and never starts arbitrary capture");
        _gameOverlayMode = true; _gameOverlayEnabled = true; ToggleGameOverlay(); var hidden = !_gameOverlayEnabled; ToggleGameOverlay();
        Check(hidden && _gameOverlayEnabled && _gameOverlayMode, "show-hide toggles play presentation while retaining the mode"); StopGameOverlay();
        var old = _update;
        _update = new() { Accepted = true, StableScene = VisionScene.Loot, RawScene = VisionScene.Loot, SelectedWeapon = new() { DisplayName = "过期合成候选", Target = new("fixture", "fixture", Environment.ProcessId, 640, 360) } };
        var waiting = GameCard(false); Check(!waiting.Title.Contains("过期", StringComparison.Ordinal) && waiting.Body.Contains("等待", StringComparison.Ordinal), "stale recognition produces status rather than an old candidate");
        var ambiguous = _update; _update = _update with { SelectedWeapon = _update.SelectedWeapon! with { CatalogId = null, AliasVerified = false, WeaponFamily = "greatsword", PossibleCatalogIds = ["fixture-a", "fixture-b"] } };
        Check(GameCard(true).Body.Contains("名称待确认", StringComparison.Ordinal), "condensed guidance retains unresolved identity even when a weapon family is known"); _update = ambiguous;
        var conflicted = _update; _update = _update with { RawScene = VisionScene.Unknown };
        Check(GameCard(true).Body.Contains("切换", StringComparison.Ordinal), "a conflicting raw scene cannot keep a stable loot recommendation"); _update = conflicted;
        var frame = new PixelFrame(8, 8, 32, new byte[256], 1, DateTimeOffset.UtcNow, new("unbound-fixture", "fixture", Environment.ProcessId, 8, 8));
        Check(!CurrentOverlayObservation(frame, DateTimeOffset.UtcNow), "fresh pixels without a current capture source cannot enable advice or map geometry");
        _update = new() { Accepted = true, MapIsOpen = true, StableScene = VisionScene.Map, RawScene = VisionScene.Map };
        var missingMap = GameCard(true);
        Check(missingMap.Route is null && missingMap.Body.Contains("缩小地图") && missingMap.Body.Contains("蓝色箭头") &&
            !missingMap.Body.Contains("教堂") && missingMap.Detail.Contains("校准"),
            "a missing map fix explains how to recover without inventing a destination");
        _update = old;
        var fixture = new Window { Title = "NightreignCompanion own overlay fixture", Width = 960, Height = 620, Left = 80, Top = 80, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, Topmost = true, Background = Palette.Input, Content = new TextBlock { Text = "构造的窗口背景 · 非游戏画面", Foreground = Palette.Muted, Margin = new(25), FontSize = 22 }, ShowInTaskbar = false, ShowActivated = false };
        var surface = new LiveOverlay();
        var surfaceActivated = false;
        surface.Activated += (_, _) => surfaceActivated = true;
        try
        {
            fixture.Show(); await Task.Delay(100); var fixtureHandle = new WindowInteropHelper(fixture).Handle;
            // Do not change the user's foreground window in order to test focus preservation.
            // Let pending window creation settle before taking the baseline.
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Check(WindowCatalog.TryGetGeometry(fixtureHandle, out var initial), "own target exposes physical client geometry");
            var foreground = DesktopNative.GetForegroundWindow();
            var card = new GameOverlayCard("征战助手 · 追踪者", "下一站 · 已确认补给点", "构造预览 · 实际路线需要地图校准", "Ctrl+Alt+N 显隐 · Ctrl+Alt+E 设置");
            surface.Present(initial!.ClientBounds, null, [], null, card); surface.UpdateLayout();
            var immediatelyAfterShow = DesktopNative.GetForegroundWindow();
            await Task.Delay(70);
            var afterLayout = DesktopNative.GetForegroundWindow();
            var handle = new WindowInteropHelper(surface).Handle;
            Check((NativeWindow.GetWindowLong(handle, NativeWindow.ExStyleIndex) & NativeWindow.RequiredOverlayStyles) == NativeWindow.RequiredOverlayStyles, "actual surface has transparent layered noactivate tool-window styles");
            Check(!surface.ShowActivated && !surface.ShowInTaskbar && !surface.IsHitTestVisible && !surface.Focusable, "surface has no pointer interaction or taskbar/editor focus");
            if (foreground == 0 || foreground != immediatelyAfterShow || foreground != afterLayout || surfaceActivated)
                throw new InvalidOperationException($"Focus changed during overlay check. Before={foreground}, show={immediatelyAfterShow}, settled={afterLayout}, fixture={fixtureHandle}, overlay={handle}, activated={surfaceActivated}.");
            Check(!surface.IsActive && foreground != handle, "showing the actual overlay preserves foreground focus");
            Check(WindowCatalog.TryGetGeometry(handle, out var shown) && shown!.ClientBounds == initial.ClientBounds, "actual overlay exactly covers selected physical client bounds");
            var rect = GameOverlayPresentation.CardBounds(surface.ActualWidth, surface.ActualHeight, 1, OverlayCorner.RightTop);
            var point = surface.PointToScreen(new Point(rect.X + 10, rect.Y + 10));
            var hit = NativeWindow.WindowFromPoint(new() { X = (int)point.X, Y = (int)point.Y });
            var hitRoot = NativeWindow.GetAncestor(hit, 2);
            System.IO.File.WriteAllText(Path.Combine(RepositoryPaths.FindRoot(), "local", "validation", "overlay-hit-debug.txt"), $"fixture={fixtureHandle}; surface={handle}; hit={hit}; root={hitRoot}; point={point}; before={initial.ClientBounds}; foreground={DesktopNative.GetForegroundWindow()}; surfaceSize={surface.ActualWidth}x{surface.ActualHeight}; dpi={NativeWindow.GetDpiForWindow(handle)}");
            Check(hit == fixtureHandle || hitRoot == fixtureHandle, "native hit testing reaches the selected fixture through the visible card");
            RenderOverlayPreview(fixture, surface);
            var inlineCard = card with { Title = "开局遗物 · 测试角色 · 测试供具", Body = "测试遗物\n先确认安全空档，再使用当前技能。",
                Detail = "槽1 · 测试红石  槽2 · 测试蓝石\n构造的配装", Placement = OverlayPlacement.RelicDetail, DetailBottom = .82 };
            surface.Present(initial.ClientBounds, null, [], null, inlineCard); await Task.Delay(70);
            RenderOverlayPreview(fixture, surface, "relic-inline-own-window.png");
            var inlineRect = GameOverlayPresentation.CardBounds(surface.ActualWidth,surface.ActualHeight,1,OverlayCorner.RightTop,inlineCard.Placement,inlineCard.DetailBottom);
            var inlinePoint = surface.PointToScreen(new Point(inlineRect.X+10,inlineRect.Y+10));
            var inlineHit = NativeWindow.WindowFromPoint(new() { X=(int)inlinePoint.X,Y=(int)inlinePoint.Y });
            Check(inlineHit==fixtureHandle || NativeWindow.GetAncestor(inlineHit,2)==fixtureHandle,
                "native hit testing passes through the relocated relic strip");
            fixture.Left += 115; fixture.Top += 65; await Task.Delay(70);
            Check(WindowCatalog.TryGetGeometry(fixtureHandle, out var moved), "moved own window exposes updated physical bounds");
            surface.Present(moved!.ClientBounds, null, [], null, card); await Task.Delay(70);
            Check(WindowCatalog.TryGetGeometry(handle, out var following) && following!.ClientBounds == moved.ClientBounds, "overlay can follow window movement without a new OCR result");
            Check(!surfaceActivated, "no transient overlay activation during show, redraw or movement");
            surface.Hide(); Check(!surface.IsVisible, "surface hides immediately on visibility suppression");
            fixture.WindowState = WindowState.Minimized; await Task.Delay(70);
            Check(!WindowCatalog.TryGetGeometry(fixtureHandle, out _), "minimized selected window is unavailable to the follower");
            fixture.Close(); Check(!WindowCatalog.TryGetGeometry(fixtureHandle, out _), "closed selected window cannot retain geometry");
        }
        finally { surface.Close(); fixture.Close(); }
        var toggles = 0;
        using (var shell = new DesktopShell(this, () => { }, () => { }, () => { }, new() { EnableGlobalHotkeys = false, EnableTray = false }, () => toggles++))
        {
            shell.DispatchCommand(DesktopCommand.ToggleVisibility); shell.DispatchCommand(DesktopCommand.ToggleVisibility);
            Check(toggles == 2, "desktop toggle can control the overlay independently of editor visibility");
        }
        StopGameOverlay(); Check(!_overlayFollow.IsEnabled && !_overlay.IsVisible, "stopping play mode releases following and hides the owned surface");
        result.AppendLine($"{checks} overlay checks passed. Own windows and constructed content only; real game/fullscreen/DPI acceptance remains pending."); return result.ToString();
    }
    private static void CheckFieldDocumentPairing(Action<bool,string> check)
    {
        var at = DateTimeOffset.UtcNow;
        var target = new CaptureIdentity("snapshot-fixture","Own fixture",1,960,540);
        var frame = new PixelFrame(960,540,3840,new byte[960*540*4],1,at,target);
        var document = new OcrDocument(target,1,at,[],2);
        var live = new LivePilotWindow { _busy=true, _profileRevision=2, _document=document };
        try
        {
            check(live.FieldHasPairedDocument(frame), "a completed snapshot pair remains valid while the next OCR is busy");
            live._document=document with { FrameRevision=2 };
            check(!live.FieldHasPairedDocument(frame), "snapshot rejects a different OCR frame revision");
            live._document=document with { Target=target with { Generation=2 } };
            check(!live.FieldHasPairedDocument(frame), "snapshot rejects a different capture generation");
            live._document=document with { CapturedAt=at.AddMilliseconds(1) };
            check(!live.FieldHasPairedDocument(frame), "snapshot rejects a different capture timestamp");
            live._document=document with { ProfileRevision=3 };
            check(!live.FieldHasPairedDocument(frame), "snapshot rejects a different recognition profile");
            live._document=null;
            check(!live.FieldHasPairedDocument(frame), "snapshot rejects a missing OCR document");
        }
        finally { live.Close(); }
    }
    private static void CheckLiveJourney(Action<bool,string> check)
    {
        var time = DateTimeOffset.UtcNow;
        var needs = new JourneyNeeds(false,3,3,true,"","");
        var options = new LiveJourney { Points = [
            new(PoiKind.Church,new(.80,.5)), new(PoiKind.Grace,new(.70,.5)), new(PoiKind.Grace,new(.625,.47)),
            new(PoiKind.Tunnel,new(.84,.45)), new(PoiKind.Township,new(.86,.59)), new(PoiKind.FireSite,new(.9,.5)) ] };
        var pos = new NormalizedPoint(.68,.5);
        var leveling = needs with {Target=5};
        var start = options.Advance(pos,leveling,time);
        var excluded=options.Mark(0,"圈外").Mark(1,"危险").Advance(pos,needs with {LowHealth=true},time);
        check(excluded.Goal!=0 && excluded.Next!=1 && excluded.Next==2,"excluded rewards and unsafe graces cannot be recovery destinations");
        var complete=options.Mark(0,"complete").Advance(pos,needs,time);
        check(complete.Completed.Contains(0) && complete.Steps.All(s=>s.Index!=0) && complete.Steps.Select(s=>s.Index).TakeLast(2).SequenceEqual([3,4]),"confirmed church completion enables a mine and smith sequence without repeated reward · "+string.Join(",",complete.Steps.Select(s=>s.Index)));
        check(start.Goal == 0 && start.Next == 1, "healthy player below the target can check a nearby grace on the way to church");
        var arrived = start.Advance(new(.70,.5),leveling,time.AddSeconds(1)).Advance(new(.70,.5),leveling,time.AddSeconds(2));
        check(arrived.Visited.Contains(1) && arrived.Next == 0 && arrived.Goal == 0, "two current close positions advance the waypoint without abandoning the goal");
        check(!start.Advance(new(.70,.5),leveling,time.AddSeconds(1),false).Visited.Contains(1), "closed-map hints cannot count an arrival");
        var rescanned = arrived with { Points=arrived.Points.Add(new(PoiKind.Grace,new(.706,.5))) };
        check(rescanned.Advance(new(.701,.5),leveling,time.AddSeconds(3)).Next == arrived.Next,
            "a newly legible marker after zoom cannot switch a stationary player's selected stop");
        var lostHp = arrived.Advance(new(.70,.5),needs with {LowHealth=true},time.AddSeconds(3));
        check(lostHp.Next == 1 && lostHp.Goal == 0, "a health deficit can interrupt the route at a previously visited grace");
        var weapon = options.Advance(pos,needs with {WeaponGoal="弓"},time);
        check(weapon.Goal == 4 && weapon.Objective.Contains("弓"), "a missing preferred family makes the merchant the strategic destination");
        check(options.Advance(pos,needs with {Flasks=4, WeaponGoal="弓", HasPreferredWeapon=true},time).Steps.Select(s=>s.Index).TakeLast(2).SequenceEqual([3,4]),
            "a confirmed desired weapon and adequate flask record enable the strengthening direction");
        check(options.Advance(pos,needs with {CounterGoal="火"},time).Goal == 5
            && options.Advance(pos,needs with {CounterGoal="火", HasWeapon=false},time).Goal != 5,
            "specific visible counter opportunities require equipment evidence before routing to a site perimeter");
        check(new LiveJourney().Advance(pos,needs,time).Next == -1, "no observed POI cannot invent a next stop");
        var positions = new LiveJourney { Points=[new(PoiKind.Church,new(.60,.5)),new(PoiKind.Church,new(.9,.5))] };
        var west = positions.Advance(new(.66,.5),needs,time);
        check(west.Goal == 0 && west.Advance(new(.87,.5),needs,time.AddSeconds(1)).Goal == 1,
            "substantial player movement reranks the next destination");
    }

    private static void RenderOverlayPreview(Window fixture, LiveOverlay surface, string filename = "game-overlay-own-window.png")
    {
        var width = (int)Math.Ceiling(surface.ActualWidth); var height = (int)Math.Ceiling(surface.ActualHeight);
        var visual = new DrawingVisual(); using (var drawing = visual.RenderOpen()) drawing.DrawRectangle(Palette.Input, null, new Rect(0, 0, width, height));
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32); bitmap.Render(visual);
        if (fixture.Content is Visual background) bitmap.Render(background);
        if (surface.Content is Visual foreground) bitmap.Render(foreground);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        var path = Path.Combine(RepositoryPaths.FindRoot(), "local", "validation", filename); Directory.CreateDirectory(Path.GetDirectoryName(path)!); using var output = File.Create(path); encoder.Save(output);
    }
}
