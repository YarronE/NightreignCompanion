using System.Collections.Immutable;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using NightreignCompanion.Capture;
using NightreignCompanion.Core;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private readonly DispatcherTimer _overlayFollow = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private bool _gameOverlayMode, _gameOverlayEnabled = true;
    private bool _overlayWasUnavailable, _overlayResumeBlocked, _overlayResuming;
    private CaptureWindow? _overlayTarget;
    private readonly MapIconGuide _mapIcons = MapIconGuide.Load() ?? MapIconGuide.Empty();
    private MapIconGuide.Direction? _mapDirection, _lastMapDirection;
    private MapViewLandmarks.Transform? _mapAlignment;
    private LiveJourney? _fieldJourney;
    private string _editRite = "Ctrl+Alt+E";
    private string _overlayHelp = "Ctrl+Alt+N 显隐 · Ctrl+Alt+E 设置";
    internal bool IsGameOverlayMode => _gameOverlayMode;
    internal bool GameOverlayEnabled => _gameOverlayEnabled;
    internal event EventHandler? EnteredGameOverlay;
    internal static bool IsAutoGameWindow(CaptureWindow window)
    {
        if (window.ProcessId <= 0 || window.ProcessId == Environment.ProcessId) return false;
        var title = window.Title.Trim();
        return title.Equals("ELDEN RING NIGHTREIGN", StringComparison.OrdinalIgnoreCase)
            || title is "艾尔登法环 黑夜君临" or "艾尔登法环：黑夜君临" or "艾尔登法环:黑夜君临";
    }
    internal void SetOverlayShortcuts(string toggle, string edit, bool toggleAvailable = true, bool editAvailable = true, bool trayAvailable = true)
    {
        _visibleRite = null;
        _editRite = editAvailable ? edit : trayAvailable ? "托盘" : "本局面板";
        _overlayHelp = string.Join(" · ", new[] { toggleAvailable ? toggle + " 显隐" : null, editAvailable ? edit + " 设置" : null, trayAvailable ? "托盘恢复" : null }.Where(s => s is not null));
    }

    internal async Task<bool> EnterGameOverlayAsync(bool recoveryAvailable, bool selectGameOnly = false)
    {
        if (!recoveryAvailable) { ShowOverlaySettings(); _status.Text = "先保留托盘或可用恢复快捷键，再收起设置窗口。"; return false; }
        var connectedTarget = _capture.CurrentTarget;
        if (_connected && (!_capture.IsRunning || !WindowCatalog.TryGetWindow(_windowHandle, out var current)
            || connectedTarget is null || connectedTarget.ProcessId != current.ProcessId || connectedTarget.WindowTitle != current.Title)) Disconnect();
        if (!_connected)
        {
            if (selectGameOnly)
            {
                var games = WindowCatalog.Enumerate().Where(IsAutoGameWindow).ToArray();
                if (games.Length != 1) { ShowOverlaySettings(); _status.Text = games.Length == 0 ? (_board is null ? "请先启动游戏，再点击进入游戏叠加。" : "启动游戏后点「连接游戏」。可先选角色和夜王。") : "检测到多个游戏窗口，请先明确选择后再进入叠加。"; return false; }
                _windows.ItemsSource = games; _windows.SelectedItem = games[0];
            }
            await ConnectAsync();
        }
        if (!_connected || !WindowCatalog.TryGetWindow(_windowHandle, out var target)) { ShowOverlaySettings(); return false; }
        if (_marking || _drawingRegion) CancelEditing();
        _paused = false; _overlayTarget = target; _gameOverlayMode = true; _gameOverlayEnabled = true; _overlayWasUnavailable = false; _overlayResumeBlocked = false;
        _overlayFollow.Start(); Hide(); EnteredGameOverlay?.Invoke(this, EventArgs.Empty);
        // Explicit play entry may hand focus back once; the follower never steals it.
        _ = DesktopNative.SetForegroundWindow(target.Hwnd); FollowGameOverlay(); return true;
    }
    internal void ToggleGameOverlay()
    {
        if (!_gameOverlayMode) return;
        _gameOverlayEnabled = !_gameOverlayEnabled;
        if (!_gameOverlayEnabled)
        {
            _coach.Interrupt();
            _coachView = null;
            _overlay.Hide();
        }
        else FollowGameOverlay();
    }
    internal void ShowOverlaySettings()
    {
        _overlay.Hide();
        if(_board is not null && !_marking && !_drawingRegion) ShowPlaySurface();
        else if (_frame is { } frame) _image.Source = Bitmap(frame);
        Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Activate();RefreshExpedition();
    }
    private bool OverlayTargetAvailable(out WindowGeometry? geometry)
    {
        geometry = null;
        if (!_connected || !_capture.IsRunning || _overlayTarget is not { } expected
            || !WindowCatalog.TryGetWindow(expected.Hwnd, out var current) || current.ProcessId != expected.ProcessId || current.Title != expected.Title
            || _capture.CurrentTarget is not { } capture || capture.ProcessId != expected.ProcessId || capture.WindowTitle != expected.Title) return false;
        return WindowCatalog.TryGetGeometry(expected.Hwnd, out geometry);
    }
    private void FollowGameOverlay()
    {
        if (_closed || !_gameOverlayMode) return;
        try
        {
            if (_overlayTarget is not { } expected || !WindowCatalog.TryGetWindow(expected.Hwnd, out var restored) || restored.ProcessId != expected.ProcessId || restored.Title != expected.Title)
            { _overlayWasUnavailable = true; _overlay.Hide(); return; }
            if (GameOverlayPresentation.ShouldResume(_overlayWasUnavailable, _overlayResumeBlocked || _overlayResuming, _capture.IsRunning, true, DesktopNative.GetForegroundWindow() == expected.Hwnd))
            { _overlay.Hide(); _ = ResumeAttachedCaptureAsync(expected); return; }
            if (!OverlayTargetAvailable(out var geometry) || geometry is null
                || !GameOverlayPresentation.ShouldShow(_gameOverlayEnabled, true, DesktopNative.GetForegroundWindow() == _windowHandle, _marking || _drawingRegion, _paused)) { _overlay.Hide(); return; }
            if (_frame is { } frame) UpdateOverlay(frame);
            else PresentGameCard(geometry.ClientBounds, new("已连接游戏 · " + _settings.Character, "等待游戏画面", "切回游戏后自动显示地图和装备建议。", _overlayHelp));
        }
        catch (Exception ex) { StopGameOverlay(); _status.Text = "叠加未能显示，请从托盘恢复设置。" + ex.Message; }
    }
    private async Task ResumeAttachedCaptureAsync(CaptureWindow expected)
    {
        _overlayResuming = true; _overlayWasUnavailable = false;
        try
        {
            _runId++; _frame = null; _document = null; _lastFrame = 0; _boundTarget = null; _lastGoodObservation = default;
            ResetExpedition();
            ResetOrb(); _passives.Clear(); _quote=null; _discard.Items.Clear(); _owned.Clear(); _confirmedLoot.Clear(); _slotStability.Clear(); InvalidateMap(); RebuildVision(); RenderInventory();
            await _capture.StartAsync(expected.Hwnd);
            _status.Text = "已恢复同一游戏窗口，正在重新识别；地图需要重新校准。";
        }
        catch (Exception ex) { _overlayResumeBlocked = true; _status.Text = "窗口捕获未恢复，请从设置中重新连接。" + ex.Message; }
        finally { _overlayResuming = false; }
    }
    private void StopGameOverlay()
    { _gameOverlayMode = false; _gameOverlayEnabled = true; _overlayWasUnavailable = false; _overlayResumeBlocked = false; _overlayTarget = null; _overlayFollow.Stop(); _overlay.Hide(); }
    private void PresentGameCard(PhysicalRect bounds, GameOverlayCard card, GeometryProjection? projection = null, ImmutableArray<LiveMark> marks = default)
    {
        if (card.Silent) { _overlay.Hide(); return; }
        if (card.Placement == OverlayPlacement.Corner)
        {
            if (_update.MapIsOpen) card = card with { Placement = OverlayPlacement.Map };
            else if (_update.StableScene == VisionScene.Inventory) card = card with { Placement = OverlayPlacement.Equipment };
        }
        _overlay.Present(bounds, projection, marks.IsDefault ? [] : marks, null, card, _settings.OverlayScale, _settings.OverlayOpacity, _settings.OverlayCorner);
    }
    private bool CurrentOverlayObservation(PixelFrame frame, DateTimeOffset now) => !_sceneChanging && frame.Target == _capture.CurrentTarget
        && now >= frame.CapturedAt && now - frame.CapturedAt <= TimeSpan.FromSeconds(2.5)
        && _document is { } document && document.Target == frame.Target && document.FrameRevision == frame.Revision && document.ProfileRevision == _profileRevision
        && _update.Accepted && _update.FrameRevision == frame.Revision;
    private bool SuppressPreparationOverlay => _preparation is Preparation.Title or Preparation.SystemNotice ||
        _preparation == Preparation.Quiet && !ActiveHud && _fieldJourney == null && _marks.Count == 0 && !ReserveReached(DateTimeOffset.UtcNow);

    private bool ActiveHud => _frame is { } current && _readings.InField(current) &&
        _update.StableScene is VisionScene.Unknown or VisionScene.Gameplay && _update.RawScene == _update.StableScene &&
        _preparation is Preparation.None or Preparation.Quiet;

    private string BudgetLine(LiveSettings opt, DateTimeOffset at)
    {
        if (!CanEstimate(opt) || opt.Kit.Contains(BuildGuide.Materials[2]) || _readings.Level is not { } level ||
            _readings.RecentRunes(at, level) is not { } amount) return "";
        var summary = $"Lv.{level}   ·   {amount:N0} 卢恩";
        if (_readings.Flasks is { } flask && (at - _readings.FlasksAt).TotalSeconds is >= 0 and <= 4)
            summary += $"   ·   药瓶 {flask}";
        return summary;
    }

    // The player can pin a persistent reading aid. It has no access to
    // animation timing and never issues an action-specific real-time cue.
    private bool _showGladiusNotes;

    private GameOverlayCard? FieldStatus(LiveSettings opt)
    {
        if (!ActiveHud || _frame is not { } frame) return null;
        var budget = BudgetLine(opt, ObservationTime);
        var header = budget.Length == 0 ? "本局 · " + opt.Character : budget;
        if (ReserveReached(DateTimeOffset.UtcNow))
            return new(header, "停止绕路，先看圈线", "返程预留时间已到。打开地图核对当前位置。", _overlayHelp);
        bool empty = _readings.Flasks == 0 && (frame.CapturedAt - _readings.FlasksAt).TotalSeconds is >= 0 and <= 4;
        bool injured = HudHasHealthDeficit(frame);
        if ((!_showGladiusNotes || opt.Nightlord != GladiusPractice.Nightlord || empty || injured || _fieldJourney?.Returning == true) &&
            CompassCard(frame, injured, empty) is { } pin) return pin;
        if (empty)
            return new(header, "药瓶已空，先脱离战斗", "打开地图找圈内赐福。赐福补满次数，教堂增加上限。", _overlayHelp);
        if (injured)
            return new(header, "血量偏低，先保命", "脱离敌群再恢复。需要休整时开图找赐福。", _overlayHelp);
        var now = ObservationTime;
        var sawKey = RecentKey(now);
        var leveled = _settings.LevelOverride is null && RunReadings.RecentChange(_readings.LevelUpAt, now);
        var refilled = RunReadings.RecentChange(_readings.FlaskGainAt, now);
        if (RunReadings.RecentChange(_readings.LevelLossAt, now))
            return new(header, "等级下降，先确认复活位置", "原来的方向已撤下。先看圈线，安全再去捡卢恩。", _overlayHelp);
        if (_showGladiusNotes && opt.Nightlord == GladiusPractice.Nightlord)
            return new("普通三头野兽 · 手动速查", "看剑和嘴，留体力闪避",
                GladiusPractice.ShortHelp, _overlayHelp);
        if ((sawKey || leveled || refilled) && _document != null &&
            WaypointCoach.Progress(JourneyState(frame, _document), sawKey, leveled, refilled) is { } progress)
        {
            if (sawKey)
            {
                var label = _party.PartyLabel + (opt.CurrentLevel is { } current ? $" · {current}级" : "");
                return new(label, progress.Action, progress.Why, _overlayHelp, OverlayPlacement.Field);
            }
            return new(header, progress.Action, progress.Why, _overlayHelp);
        }
        if (_lastMapDirection is { } last && last.Journey.Returning && last.CanGuideAt(frame.CapturedAt))
            return new(header, "上次定位在圈外，先核对圈线", "重新开图确认是否进圈。先别停下来搜装备。", _overlayHelp);
        if (FieldChest(opt) is { } chest)
            return new("上次 · " + chest.Name, chest.Task, chest.FollowUp(CanBankRunes(opt)), _overlayHelp, OverlayPlacement.Field);
        if (opt.Kit.Contains(BuildGuide.Materials[2]))
            return new(header, "卢恩够升级，开图找赐福", "先升级再购物，别带着整级卢恩挑战强敌。", _overlayHelp);
        if (budget.Length == 0 || _readings.Level is not { } level ||
            RuneBudget.EstimateGap(level, _readings.RecentRunes(now, level)) is not { } gap) return null;
        if (gap == 0 && RuneBudget.Affordable(level, _readings.RecentRunes(now, level)) is { } ready)
            return new(header, $"预计能升到 {ready.Level} 级，找赐福",
                $"按常规费用，升完约剩{ready.Remaining:N0}卢恩。先升级，再考虑购物。", _overlayHelp);
        var action = _lastMapDirection == null ? "开图安排第一段路线" : "重新开图，确认位置和圈线";
        var reason = level < 3 ? "先挑能稳稳打赢的小怪，别急着打强敌。" :
            BuildGuide.Rank(opt, _owned).Active.HasKey ? "核心武器已拿到，优先看等级和强化。" : "顺路清怪，搜装备时优先补流派缺口。";
        return new(header, action, $"升{level + 1}级约差{gap:N0}卢恩。" + reason, _overlayHelp);
    }

    private GameOverlayCard GameCard(bool fresh)
    {
        var settings = RunSettings();
        var role = settings.Character;
        if (!fresh) return new("已连接游戏 · " + role, "等待当前画面识别", "旧武器建议与地图连线已隐藏。", _overlayHelp);
        if (_update.RawScene != _update.StableScene) return new("已连接游戏 · " + role, "正在切换界面", "等待地图或物品界面稳定。", _overlayHelp);
        if (_update.StableScene == VisionScene.Relics) return RelicCard();
        if (Coaching(settings) && (_update.StableScene is VisionScene.Map or VisionScene.Gameplay or VisionScene.Results ||
            _update.StableScene == VisionScene.Unknown && _preparation is Preparation.None or Preparation.Quiet))
            return CoachingView(settings) is { } decision ? CoachCard(decision) : new("", "", "", _overlayHelp) { Silent = true };
        if (_marks.Count == 0 && FieldStatus(settings) is { } field) return field;
        if (_update.StableScene == VisionScene.Unknown)
        {
            if (_preparation == Preparation.SystemNotice)
                return new("游戏系统提示", "请先查看游戏消息", "当前计划保留，关闭提示后继续识别。", _overlayHelp);
            if (_preparation == Preparation.Title)
                return new("游戏标题", "可先准备流派与遗物", "继续游戏后在圆桌核对配装。", _overlayHelp);
            if (_preparation == Preparation.Departure)
            {
                var build = BuildGuide.Rank(settings, []);
                var preview = _document != null && !ExpeditionParty.Settings(_document) ? ExpeditionParty.Highlight(_document) : "";
                var mismatch = preview != "" && build.Nightlord.Length > 0 && preview != build.Nightlord;
                return new($"出击设置 · {_party.Status} · {role}",
                    (build.Nightlord.Length > 0 ? build.Nightlord : "夜王待定") + "  /  " + build.Active.Spec.Name,
                    _party.Disagrees ? $"游戏显示 {_party.Observed} 人，当前沿用手选人数。可在本局计划切回自动。" :
                        mismatch ? $"正在查看{preview}。出击前核对目标，当前计划仍按{build.Nightlord}。" :
                        IroneyeAdvice.Applies(build) ? IroneyeAdvice.Opening(build) + "落地后开图。" :
                        build.Counter.Length > 0 ? $"先找{build.Counter}属性对策，落地开图看沿途补给。" :
                        "落地后打开地图，先看沿途的武器、药瓶和升级点。", _overlayHelp);
            }
            if (_preparation is Preparation.Roundtable or Preparation.Facilities)
            {
                var build = BuildGuide.Rank(settings, []);
                if (IroneyeAdvice.Applies(build) && settings.Opening == null && settings.Checklist == null)
                    return new("铁眼 · " + _party.PartyLabel, "拿上初始弓就能出发",
                        "落地开图看下一站。" + IroneyeAdvice.Opening(build), _overlayHelp);
                var boss = build.Nightlord.Length > 0 ? build.Nightlord : "夜王待定";
                var party = _party.PartyLabel;
                var detail = settings.Opening?.Role == role
                    ? $"已确认 {settings.Opening.Vessel} · {settings.Opening.Items.Length} 件。换装后请重新核对。"
                    : settings.Checklist?.Role == role
                        ? $"计划用{settings.Checklist.Vessel.Name}，在遗物仪式核对 {settings.Checklist.Count} 件，装好后到本局面板确认。"
                    : _preparation == Preparation.Facilities
                        ? "选择「遗物仪式」，逐件查看详情。助手会按已见词条试配。"
                        : Offers(settings).Fits.FirstOrDefault(f => f.Build.Name == build.Active.Spec.Name && f.Supported) is { } fit
                            ? fit.Why + "本局面板可核对配装。"
                            : "先看遗物仪式，或在本局面板按收藏选流派。";
                return new($"圆桌厅堂 · {party} · {role}", $"{boss}  /  {build.Active.Spec.Name}", detail, _overlayHelp);
            }
            if (SuppressPreparationOverlay)
                return new("等待场景", "等待地图或装备画面", "", _overlayHelp);
        }
        if (role == "铁眼" && _update.StableScene is VisionScene.Inventory or VisionScene.Loot &&
            ReserveReached(ObservationTime))
            return new("先看圈线", "停止选装备，先回圈", "已经到了预留返程时间。", _overlayHelp);
        if(_update.StableScene==VisionScene.Inventory &&
           _carried.Selected(_boundTarget,_update.FrameRevision,ObservationTime) is {} supply)
        {
            if (supply == StoneswordKey.Name && _frame != null && _document != null)
                return new("背包 · 石剑钥匙", WaypointCoach.KeyCondition(JourneyState(_frame, _document)),
                    "到监牢石像前使用。解封前看圈线，时间不够就留着。", _overlayHelp);
            var choice=BuildGuide.Rank(settings,_owned.Where(o=>o.Weapon.Target==_boundTarget));
            var description=choice.CounterItem==supply ? $"可留作{choice.Counter}对策，使用前核对条件。":
                choice.Active.HeldItem==supply ? choice.Active.Spec.Name+"的关键道具，先核对库存。" :
                choice.Active.Support==supply ? "能配合当前流派，先留着。" : "需要时使用，留意生效条件。";
            return new("背包道具 · "+supply+"  /  "+choice.Active.Spec.Name,description,
                choice.PivotNote + "已看到这件道具，暂记 60 秒。消耗后可在本局面板移除。",_overlayHelp);
        }
        if (_update.StableScene == VisionScene.Loot && (OrbHeading(_document) || _orbMenuSeen))
        {
            if (_update.LootOccurrenceId is null || !HasOrbDetail || _update.SelectedWeapon is not { IsResolved:true } pick)
                return new("光球 · "+role,"选中一项，等待候选详情","独立被动或识别不清时，在设置的光球栏录入实际名称和词条。",_overlayHelp);
            if (_orb is { Closed: true }) return new("光球 · " + role, "本组已结束", "关闭光球面板后继续。", _overlayHelp);
            var recommendation = WeaponAdvice(pick, settings, false);
            return new("光球 · " + ItemCatalog.Normalize(pick.DisplayName), recommendation.Action, recommendation.Reason, _overlayHelp)
                { ExplainFirst = role == "铁眼" };
        }
        if (_update.StableScene == VisionScene.Loot && _update.SelectedWeapon is not { IsResolved: true } && _document is { } loot)
        {
            var (_, affix) = _settings.Profile(_profileRevision).DetailRegions(VisionScene.Loot, loot.Lines);
            if (affix is { } region && loot.Lines.Any(line => region.Contains(line.Bounds.Center) && ItemCatalog.Normalize(line.Text) == "强化翻滚攻击"))
                return role == "铁眼"
                    ? new("掉落 · 强化翻滚攻击", "名称待确认，先保留主手", "只看到翻滚攻击的词条，不能判断要不要换弓。可在本局面板按名称比较。", _overlayHelp)
                    : new("掉落 · 强化翻滚攻击", "常用翻滚后接攻击时，可以留作备选", "武器名称待确认，先保留当前主手。", _overlayHelp);
        }
        if (_update.StableScene is VisionScene.Loot or VisionScene.Inventory && _update.SelectedWeapon is { } weapon)
        {
            if (ItemCatalog.Normalize(weapon.DisplayName).Trim('|','丨',':','：') == "徒手")
                return new("背包 · 徒手", "当前选中空手，请移到一把武器上", "停在武器上即可比较类别和画面里能读到的词条。", _overlayHelp);
            var inventory = _update.StableScene == VisionScene.Inventory;
            var choice = WeaponAdvice(weapon, settings, inventory);
            var name = weapon.IsResolved ? ItemCatalog.Normalize(weapon.DisplayName) : "名称待确认";
            var caption = inventory ? "背包" : _settings.CandidateContext == "shop" ? "商店" : "候选";
            if (!inventory && _settings.CandidateContext == "shop")
                return new($"商店 · {name}", choice.Action, choice.Reason, _overlayHelp) { ExplainFirst = role == "铁眼" };
            var here=_owned.Where(i=>i.Weapon.Target==weapon.Target).ToArray();
            var ranked=BuildGuide.Rank(settings,here);
            var gear=inventory && here.Length>1 && weapon.IsResolved && !IroneyeAdvice.Applies(ranked) ? ExpeditionBuild.Loadout(ranked,here,settings.CurrentLevel,choice.DeferredWeapon) : "";
            var detail=gear.Length>0 && !choice.Reason.Contains("代价") && !choice.Action.Contains("核对代价")
                ? gear+choice.Reason : choice.Reason;
            return new($"{caption} · {name}  /  {role} · {ranked.Active.Spec.Name}", choice.Action,
                (inventory && weapon.IsResolved && !ranked.HeldForReview.Contains(weapon) ? ranked.PivotNote : "") + detail,
                _overlayHelp) { ExplainFirst = role == "铁眼" };
        }
        if (_update.StableScene is VisionScene.Inventory or VisionScene.Loot)
            return new(_update.StableScene == VisionScene.Inventory ? "背包 · " + role : "掉落 · " + role, "选中一把武器，停留到名称出现在详情栏", "当前还没有读到稳定的武器名称。", _overlayHelp);
        if (_update.MapIsOpen && _mapDirection is { } route && _calibration is null && _marks.Count == 0)
        {
            var plan = route.Journey;
            var nextLabel = route.Lead;
            var reason = route.PlayerVisible && !plan.Returning && plan.DecisionNeeds is { Recovery: false, Pivot.Length: > 0 } needs
                ? needs.Pivot + route.Guidance : route.Guidance;
            if (ReserveReached(DateTimeOffset.UtcNow) && plan.Steps.Any(s=>s.Index>=0))
                return new("预留返程 · " + role, plan.Returning ? "立即回圈" : "停止绕路", "已进入返程预留时间，按游戏圈线移动。",_overlayHelp);
            var task = route.Task;
            var site = route.NeedsBoundary && route.PlayerVisible && !ReserveReached(ObservationTime)
                ? plan.Nearby(route.ReferencePlayer) : -1;
            if (site >= 0 && _frame != null)
            {
                var nearby = plan.Points[site];
                if (nearby.Kind == PoiKind.Church)
                    task = new("教堂", HudHasHealthDeficit(_frame) ? "先回血，确认圈线" : "先确认圈线",
                        "安全时在祭坛取圣杯，加一次药瓶", "缩小地图看白圈。已经在圈外就先撤。");
                else if (nearby.Kind is PoiKind.GreatChurch or PoiKind.Fort)
                    task = new(nearby.Name, "先确认圈线", settings.Kit.Contains(StoneswordKey.Name) ?
                        "钥匙已拿，先留着" : nearby.Kind == PoiKind.Fort ? "安全时搜顶层宝箱" : "安全时搜祭坛后的宝箱",
                        "缩小地图看白圈。已经在圈外就先撤。");
            }
            var heading = role + " · " + plan.Objective;
            var caption = route.ViewLabel == "地图" ? plan.Readiness :
                string.Join("  ·  ", new[] { route.ViewLabel, plan.Readiness }.Where(s => s.Length > 0));
            if (task != null)
            {
                heading = task.Heading + "   /   " + plan.Objective;
                nextLabel = task.Action;
                caption = task.Branch;
                reason = task.Reason;
                if (plan.DecisionNeeds is { Recovery: false, Pivot.Length: > 0 } change)
                {
                    var equip = change.Level < change.EquipmentLevel ? $"先用过渡武器，升到{change.EquipmentLevel}级再换。" : "";
                    reason = change.Pivot + equip + task.Reason;
                }
            }
            else if (!route.NeedsBoundary && route.PlayerVisible && !plan.Returning &&
                plan.DecisionNeeds is { HasStoneswordKey: true, Recovery: false, Urgent: false } kit)
            {
                caption = "石剑钥匙已拿  ·  " + (kit.CanTryGaol && !plan.Steps.Any(s => s.Index >= 0 &&
                    plan.Points[s.Index].Kind == PoiKind.Evergaol) ? "监牢不顺路，先留着" : WaypointCoach.KeyCondition(kit));
            }
            if (plan.DecisionNeeds is { } current && IroneyeRoute.Read(route, current,
                RunReadings.RecentChange(_readings.LevelUpAt, ObservationTime),
                RunReadings.RecentChange(_readings.FlaskGainAt, ObservationTime)) is { } tip)
            {
                nextLabel = tip.Action;
                reason = tip.Why;
                if (tip.Leg != null && current.HasStoneswordKey && task?.Heading is "大教堂" or "要塞")
                {
                    caption = current.Budget.Length > 0 ? current.Budget : tip.Here;
                    if (!current.CanTryGaol) reason += WaypointCoach.KeyCondition(current) + "。";
                }
                else caption = tip.Here;
            }
            return new(heading, nextLabel, reason, _overlayHelp, OverlayPlacement.Map)
                {
                    Route = plan.Steps.Select(s => s with { Name = route.StopLabel(s) }).ToArray(),
                    Readiness = caption, Boundary = route.ProjectedBoundary, ExplainFirst = role == "铁眼"
                };
        }
        if (ReserveReached(DateTimeOffset.UtcNow) && _update.StableScene!=VisionScene.Results)
            return new("预留返程 · " + role,"停止绕路，先看圈线","最后 30 秒，不再安排额外据点。",_overlayHelp);
        if (_update.MapIsOpen && _marks.Count == 0 && _calibration is null)
            return new("地图 · 等待定位", "缩小地图，找到蓝色箭头", "让自己和附近地标一起入镜。仍未定位时，打开「识别与校准」检查地图。", _overlayHelp);
        if (_update.MapIsOpen)
            return new("地图 · " + role, _routePlan?.Stops.FirstOrDefault() is { } stop ? "下一站 · " + stop.Name : "缺药瓶时优先顺路教堂，刚落地先清小营地", "未定位路线端点。要指定其他路线，可在设置中校准地标。", _overlayHelp);
        if (_update.StableScene == VisionScene.Results) return new("本局已结束", "已清除上一局观察", "新一局会重新识别地图与装备。", _overlayHelp);
        if (_lastMapDirection is not null && _marks.Count == 0)
            return new("征战助手 · " + role, "重新开图，更新路线", "上次定位已失效，开图后按当前位置和圈线重选。", _overlayHelp);
        var next = _routePlan?.Stops.FirstOrDefault();
        return new("征战助手 · " + role, next is null ? "打开地图查看路线" : "手动规划下一站 · " + next.Name,
            next is null ? "检视背包或掉落武器时自动给出建议。" : "到达或跳过后，在设置中更新本局进度。", _overlayHelp);
    }
    private UIElement BuildOverlaySettings()
    {
        var panel = new StackPanel();
        var corners = new ComboBox { ItemsSource = new[] { "右上", "左上", "右下", "左下" }, SelectedIndex = (int)_settings.OverlayCorner };
        var scale = new TextBox { Text = _settings.OverlayScale.ToString(CultureInfo.InvariantCulture) };
        var opacity = new TextBox { Text = _settings.OverlayOpacity.ToString(CultureInfo.InvariantCulture) };
        panel.Children.Add(Text("游戏内卡片位置", 12)); panel.Children.Add(corners); panel.Children.Add(Text("缩放 0.8–1.6", 12)); panel.Children.Add(scale); panel.Children.Add(Text("不透明度 0.55–1", 12)); panel.Children.Add(opacity);
        panel.Children.Add(Button("保存叠加外观", () =>
        {
            if (!double.TryParse(scale.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var size) || !double.TryParse(opacity.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var alpha)) { _status.Text = "请填写有效数字。"; return; }
            try { GameOverlayPresentation.Validate(size, alpha, (OverlayCorner)corners.SelectedIndex); var next = _settings with { OverlayScale = size, OverlayOpacity = alpha, OverlayCorner = (OverlayCorner)corners.SelectedIndex }; next.Save(); _settings = next; FollowGameOverlay(); _status.Text = "叠加外观已保存，切回游戏即可查看。"; }
            catch (Exception ex) when (ex is ArgumentException or System.IO.IOException or UnauthorizedAccessException) { _status.Text = ex.Message; }
        })); return panel;
    }
}
