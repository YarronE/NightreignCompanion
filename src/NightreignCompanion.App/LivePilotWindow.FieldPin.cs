using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private (CaptureIdentity Target, long Revision)? _compassFrame;
    private double? _compassHeading;
    private double? ReadFacing(PixelFrame accepted)
    {
        // Compass work is independent of full OCR. Read the newest frame of
        // this exact capture while following the game, including between OCR
        // passes. A visible menu or unknown heading drops the rotating pin.
        var frame = accepted;
        if (_gameOverlayMode && _capture.TryGetLatestFrame(out var current) &&
            current.Target == accepted.Target && current.Revision >= accepted.Revision &&
            current.CapturedAt >= accepted.CapturedAt) frame = current;
        if ((ObservationTime - frame.CapturedAt).TotalSeconds is < 0 or > .8) return null;
        if (_compassFrame == (frame.Target, frame.Revision)) return _compassHeading;
        _compassFrame = (frame.Target, frame.Revision);
        _compassHeading = null;
        if (frame != accepted && VisionCoordinator.MapControlsVisible(frame, CurrentProfile())) return null;
        return _compassHeading = HudCompass.Heading(frame);
    }

    // A confirmed nearby chest can be reported with the map closed. Restrict
    // this to the captured run and a fresh, stable HUD. Never advance a stop
    // or draw a route from this report.
    private ChestRecall? FieldChest(LiveSettings opt)
    {
        var now = ObservationTime;
        if (!CanRecord || !ActiveHud || _update.MapIsOpen || _mapDirection != null ||
            _lastMapDirection is not { } last || _frame is not { } frame || frame.Target != _boundTarget ||
            !CurrentOverlayObservation(frame, now) || _paused || _marking || _drawingRegion || _marks.Count > 0 ||
            _calibration != null || ReserveReached(now) || opt.Kit.Contains(StoneswordKey.Name) ||
            _readings.LevelLossAt >= last.LastPlayerAt || HudHasHealthDeficit(frame) ||
            _readings.Flasks == 0 && (now - _readings.FlasksAt).TotalSeconds is >= 0 and <= 4) return null;
        return WaypointCoach.RecentChest(last, now);
    }

    private bool CanBankRunes(LiveSettings opt) => opt.Kit.Contains(BuildGuide.Materials[2]) ||
        _autoRunes && !(_coach.Corrected && Coaching(opt)) && opt.LevelOverride == null && _readings.Level is { } level &&
        RuneBudget.EstimateGap(level, _readings.RecentRunes(ObservationTime, level)) == 0;

    private GameOverlayCard? CompassCard(PixelFrame frame, bool injured, bool empty)
    {
        var now = ObservationTime;
        if (_lastMapDirection is not { } fix || !fix.CanGuideAt(now) || _fieldJourney is not { } plan ||
            plan.DecisionNeeds is not { } needs || needs.Urgent || fix.NeedsBoundary) return null;
        var local = WaypointCoach.At(plan, fix.ReferencePlayer);
        var safety = plan.Returning || injured || empty;
        var leveled = _settings.LevelOverride is null && needs.Level.HasValue && _readings.LevelUpAt > fix.LastPlayerAt &&
            _readings.LevelUpAt <= now;
        var refilled = needs.Flasks.HasValue && _readings.FlaskGainAt > fix.LastPlayerAt && _readings.FlaskGainAt <= now;
        // Do not keep asking for the very upgrade just observed. A refill
        // alone says nothing about how the charges were obtained.
        if (!safety && (leveled && !needs.CanLevel && local?.Heading == "赐福" ||
            refilled && local?.Heading == "教堂"))
            local = null;
        var sawKey = needs.HasStoneswordKey && RecentKey(now);
        if (!safety && local is { Searched: < 0 } && (!sawKey || local.Heading == "封印监牢") &&
            (!needs.HasStoneswordKey || local.Heading is not ("大教堂" or "要塞") || !plan.HasNext))
            return new(local.Heading, local.Action, local.Branch, _overlayHelp)
                { Pin = new(local.Heading, local.Action, "", null, true, local.Branch) };
        if (!plan.HasNext || !plan.Returning && (injured || empty) && !needs.Recovery) return null;
        var stop = plan.Steps[0];
        if (!safety && stop.Index >= 0 &&
            (leveled && !needs.CanLevel && plan.Points[stop.Index].Kind == PoiKind.Grace ||
             refilled && plan.Points[stop.Index].Kind == PoiKind.Church)) return null;
        var here = fix.ReferencePlayer;
        var bearing = LiveJourney.Bearing(here, stop.Point);
        var facing = ReadFacing(frame);
        var turn = facing.HasValue && LiveJourney.Distance(here, stop.Point) >= .009 ?
            HudCompass.Wrap(HudCompass.Bearing(here, stop.Point) - facing.Value) : (double?)null;
        var action = plan.Returning ? "先回圈，别停下来搜装备" :
            empty ? "药瓶已空，先脱离战斗" : injured ? "血量偏低，先脱离战斗" :
            needs.EstimatedLevel && plan.Points[stop.Index].Kind == PoiKind.Grace ? needs.Budget : stop.Action;
        var caption = safety ? action : sawKey || needs.HasStoneswordKey && local?.Heading is ("大教堂" or "要塞")
            ? "已拿钥匙  ·  " + (needs.PartyKnown && (needs.Solo || needs.GaolAgreed) && needs.Level < needs.GaolLevel && !needs.CanLevel ? $"建议{needs.GaolLevel}级再打监牢" : action)
            : leveled ? $"已升到{needs.Level}级  ·  " + action
            : refilled ? $"药瓶现有{needs.Flasks}次  ·  " + action : action;
        var label = "上次定位";
        return new(plan.Objective, label + " · " + bearing + "  " + stop.Name, caption + "。" + stop.Why, _overlayHelp)
            { Pin = new(stop.Name, caption, bearing, turn, false, label) };
    }
}
