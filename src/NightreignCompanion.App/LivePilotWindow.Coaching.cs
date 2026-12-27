using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private readonly ExpeditionCoach _coach;
    private CoachDecision? _coachView;
    private DateTimeOffset _lastInjury, _lastPanelPaint;

    private bool Coaching(LiveSettings opt) => _coach.Enabled && opt.Character == "铁眼" &&
        _calibration is null && _marks.Count == 0;

    private void ChangeCoach(bool enabled)
    {
        if (enabled && RunSettings().Character != "铁眼") return;
        _coach.Enable(enabled, keepCorrection: true);
        _status.Text = enabled ? "地图只标下一站。可随时展开整条路线。" : "已展开整条路线。";
        CoachChanged(replan: true);
    }

    private void CoachChanged(bool replan = false)
    {
        _coachView = null;
        if (replan) ReplanCurrentFrame();
        else { _journeyRevision++; _overlay.Hide(); }
        RefreshExpedition();
    }

    // A user action may outlive a frame, but never its source, outing,
    // decision or context. Re-evaluate prices and registration at click time.
    private bool CurrentCoach(CoachDecision? shown, out CoachDecision current)
    {
        var fresh = CoachingView(RunSettings());
        current = fresh!;
        if (shown != null && fresh != null && shown.Input.Source == fresh.Input.Source &&
            shown.Input.Outing == fresh.Input.Outing && shown.Input.Context == fresh.Input.Context &&
            shown.Key == fresh.Key && shown.Priority == fresh.Priority && shown.Input.Map == fresh.Input.Map &&
            shown.Input.Needs.Runes == fresh.Input.Needs.Runes && !fresh.Urgent) return true;
        _status.Text = "情况有变化，先看当前提示。";
        RefreshExpedition();
        return false;
    }

    private void MeetFriend(CoachDecision? shown, NormalizedPoint? point)
    {
        if (!CurrentCoach(shown, out var current)) return;
        if (!_coach.Meet(current.Input, point))
        {
            _status.Text = point is null ? "请在定位好的圈内右键选一处教堂，避开大教堂。" : "这里无法确认。请在圈内选一个清楚的地点。";
            return;
        }
        _status.Text = "蓝旗仅标出约定地点，队友的位置仍看游戏。";
        CoachChanged();
    }

    private void AvoidLeg(CoachDecision? shown)
    {
        if (!CurrentCoach(shown, out var d) || !CanRecord || d is not { Leg.Index: >= 0, CanPlan: true, Input.Map: true } ||
            _mapDirection is not { PlayerVisible: true } map || d.Input.Fix is not { } fix ||
            !ReferenceEquals(map.Reference, fix.Reference) || map.Journey.Points.Length <= d.Leg.Index ||
            map.Journey.Points[d.Leg.Index].Position != d.Leg.Point) return;
        _lastMapDirection = map with { Journey = map.Journey.Mark(d.Leg.Index, "通路危险") };
        _coach.Interrupt();
        CoachChanged(replan: true);
        _status.Text = "已避开这站，重新看圈内的选择。";
    }

    private void ObserveCoach(RunReadings next)
    {
        _coachView = null;
        if (_frame is not { } f || !next.BelongsTo(f.Target) || f.Target != _boundTarget ||
            !_update.Accepted || _update.FrameRevision != f.Revision) return;
        if (next.InField(f)) _lastInjury = HudHasHealthDeficit(f) ? f.CapturedAt : default;
        if (!_coach.Corrected || RunSettings(next).Character != "铁眼") return;
        _coach.CheckCorrection(f.Target, next, f.CapturedAt,
            _autoRunes && _settings.LevelOverride == null && !_settings.Kit.Contains(BuildGuide.Materials[2]));
    }

    // The map can be open longer than the underlying wallet or circle reading.
    // Use the UI clock as well as the capture timestamp, even while OCR is busy.
    private CoachDecision? CoachingView(LiveSettings opt)
    {
        if (!Coaching(opt)) return null;
        var now = ObservationTime;
        bool map = _update is { MapIsOpen: true, RawScene: VisionScene.Map, StableScene: VisionScene.Map };
        if (_gameOverlayMode && !IsActive && (!_gameOverlayEnabled || DesktopNative.GetForegroundWindow() != _windowHandle) ||
            _runEndObserved || _closed || _paused || _marking || _drawingRegion || _sceneChanging ||
            _preparation is not (Preparation.None or Preparation.Quiet) ||
            _frame is not { } f || _document is not { } doc || f.Target != _boundTarget ||
            _update.RawScene != _update.StableScene || !map && !ActiveHud ||
            !CurrentOverlayObservation(f, now))
        {
            _coach.Interrupt();
            return _coachView = null;
        }
        if (_coachView is { } cached && cached.Input.Source == f.Target && cached.Input.Outing == _expeditionRevision &&
            cached.Input.Revision == f.Revision && cached.Input.Context == _journeyRevision &&
            cached.Input.Map == map && cached.Expires > now &&
            (now - cached.Input.Now).TotalMilliseconds is >= 0 and < 100)
            return cached;
        return _coachView = _coach.InGame(Moment(opt, f, doc, now, map));
    }

    private CoachMoment Moment(LiveSettings opt, PixelFrame f, OcrDocument doc, DateTimeOffset now, bool map)
    {
        var needs = JourneyState(f, doc, at: now);
        var fix = map ? _mapDirection : _lastMapDirection;
        if (map && fix != null && (fix.LastPlayerAt != f.CapturedAt || fix.PlayerVisible == false))
            fix = fix with { PlayerVisible = false };
        var loss = _readings.LevelLossAt;
        if (fix != null && loss != default && loss >= fix.LastPlayerAt) fix = null;
        if (fix != null && fix.CanGuideAt(now))
        {
            // The accepted optimizer remains the sole source of ordinary stops.
            // A friend never inherits a previous endpoint or its intermediate legs.
            if (_coach.Owner == GuideOwner.Player && fix.Journey.Endpoint >= 0)
                fix = fix with { Journey = fix.Journey.WithEndpoint(-1) };
            if (!fix.Journey.PlannedFor(needs)) fix = fix.Plan(needs, now, observe: false);
        }
        return new(f.Target, _expeditionRevision, f.Revision, _journeyRevision, f.CapturedAt, now, needs, fix, map)
        {
            LevelLoss = RunReadings.RecentChange(loss, now) && (fix == null || !fix.CanGuideAt(now)),
            JustLeveled = opt.LevelOverride == null && RunReadings.RecentChange(_readings.LevelUpAt, now),
            JustRefilled = RunReadings.RecentChange(_readings.FlaskGainAt, now),
            BalanceAt = _readings.RunesAt, FlasksAt = _readings.FlasksAt, LevelAt = _readings.LevelAt,
            Estimates = _autoRunes && opt.LevelOverride == null, ReserveAt = _returnBy?.AddSeconds(-30),
            Pinned = _showGladiusNotes && opt.Nightlord == GladiusPractice.Nightlord,
            Chest = !map ? FieldChest(opt) : null
        };
    }

    private GameOverlayCard CoachCard(CoachDecision result)
    {
        var m = result.Input;
        var card = new GameOverlayCard(result.Title, result.Action, result.Detail, _overlayHelp,
            m.Map ? OverlayPlacement.Map : OverlayPlacement.Field) { Coach = result, Silent = result.Silent };
        if (result.Silent) return card;
        if (m.Map) return card with
        {
            Route = result.Leg == null ? [] : [result.Leg],
            Boundary = m.Located ? m.Fix!.ProjectedBoundary : null
        };
        if (result.Leg is not { } stop || !m.Located || _frame is not { } frame) return card;
        var origin = m.Fix!.ReferencePlayer;
        var facing = ReadFacing(frame);
        double? turn = facing.HasValue && LiveJourney.Distance(origin, stop.Point) >= .009 ?
            HudCompass.Wrap(HudCompass.Bearing(origin, stop.Point) - facing.Value) : null;
        return card with
        {
            Placement = OverlayPlacement.Corner,
            Pin = new(stop.Name, result.Urgent ? "先回圈" : "只看方位，留意地形",
                LiveJourney.Bearing(origin, stop.Point), turn, false, "上次定位")
        };
    }

    // A still-visible map can outlast an older reading used to plan it. Refresh
    // the shared direction without counting another observation or arrival.
    private bool RefreshIroneyeMap(DateTimeOffset now)
    {
        if (_mapDirection is not { PlayerVisible: true, NeedsBoundary: false,
                Journey.DecisionNeeds.IroneyeGoal.Length: > 0 } shown ||
            _update is not { Accepted: true, MapIsOpen: true, RawScene: VisionScene.Map, StableScene: VisionScene.Map } ||
            _frame is not { } f || f.Target != _boundTarget || _document is not { } doc ||
            f.Revision != _update.FrameRevision || (now - f.CapturedAt).TotalSeconds is < 0 or > 2.5 ||
            _marks.Count > 0 || _calibration != null || _sceneChanging) return false;
        var needs = JourneyState(f, doc, at: now);
        if (!shown.CanGuideAt(now)) shown = shown with { NeedsBoundary = true };
        else if (shown.Journey.PlannedFor(needs)) return false;
        _mapDirection = _lastMapDirection = shown.Plan(needs, now, observe: false);
        _fieldJourney = _mapDirection.NeedsBoundary ? null : _mapDirection.Journey;
        _journeyRevision++;
        _coachView = null;
        return true;
    }

    private void RefreshCoachClock()
    {
        var now = ObservationTime;
        var changed = RefreshIroneyeMap(now);
        if ((!_coach.Enabled && !changed) || _board == null || !IsVisible || Content != _board || _frame == null) return;
        if (!changed && (now - _lastPanelPaint).TotalMilliseconds < 140) return;
        _lastPanelPaint = now;
        var opt = RunSettings();
        RenderPlaySurface(opt, BuildGuide.Rank(opt, _owned.Where(i => i.Weapon.Target == _boundTarget)));
    }
}
