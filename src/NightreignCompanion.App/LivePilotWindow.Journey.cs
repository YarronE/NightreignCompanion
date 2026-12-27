using System.Collections.Immutable;
using NightreignCompanion.Vision;
using System.Windows;
using System.Windows.Controls;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private long _journeyRevision;
    // Actions made in the play panel can be applied immediately to the very
    // same frame. Never reuse an older transformation on a newer map.
    private void ReplanCurrentFrame()
    {
        _journeyRevision++;
        _overlay.Hide();
        var shown = _mapDirection;
        _mapDirection = null;
        _fieldJourney = null;
        if (_frame is not { } frame || _document is null || _boundTarget != frame.Target ||
            !CurrentOverlayObservation(frame, DateTimeOffset.UtcNow) || _lastMapDirection is not { } source ||
            _marks.Count > 0 || _calibration is not null || _paused || _marking || _drawingRegion) return;
        var needs = JourneyState(frame, _document);
        if (_update.MapIsOpen && _update.RawScene == VisionScene.Map && shown != null &&
            ReferenceEquals(source.Reference, shown.Reference) && shown.Mapping == source.Mapping && source.PlayerVisible)
        {
            _mapDirection = _lastMapDirection = source.Plan(needs, frame.CapturedAt, observe: false);
            _fieldJourney = _mapDirection.NeedsBoundary ? null : _mapDirection.Journey;
        }
        else if (!_update.MapIsOpen && source.CanGuideAt(DateTimeOffset.UtcNow))
            _fieldJourney = source.Journey.Advance(source.ReferencePlayer, needs, frame.CapturedAt, observeArrival: false);
    }

    private void PickEndpoint(NormalizedPoint? point)
    {
        var direction = point is null ? _lastMapDirection : _mapDirection;
        if (direction is null || _frame is null || _frame.Target != _capture.CurrentTarget || _marks.Count > 0 ||
            point is not null && (!_update.MapIsOpen || _update.RawScene != VisionScene.Map ||
                DateTimeOffset.UtcNow - _frame.CapturedAt > TimeSpan.FromSeconds(2.5)))
        { _status.Text = "请打开地图，等待定位稳定。手标路线开启时请先退出手标。"; return; }
        var plan = point is { } view ? direction.ChooseEndpoint(view) : direction.Journey.WithEndpoint(-1);
        if (plan is null) { _status.Text = "请在已定位的圈内选择未排除的地点。"; return; }
        _lastMapDirection = direction with { Journey = plan };
        ReplanCurrentFrame();
        RefreshExpedition();
        _status.Text = point is null ? "已恢复自动终点。" : "终点已选，沿途会按装备、等级和圈线重排。";
    }

    private UIElement BuildJourneyProgress()
    {
        var panel = new StackPanel();
        panel.Children.Add(Text("在预览地图上右键指定终点。助手会安排沿途停靠，缩圈后自动放弃圈外终点。", 12));
        var label = Text("更新进度前先锁定下一站。", 12);
        MapIconGuide.Direction? chosen = null; CaptureIdentity? source = null; int index = -1;
        panel.Children.Add(label);
        panel.Children.Add(Button("锁定当前下一站", () =>
        {
            if (!_update.MapIsOpen || _mapDirection is not { Journey.Next: >= 0, PlayerVisible: true } current || _frame is null ||
                _frame.Target != _capture.CurrentTarget || DateTimeOffset.UtcNow - _frame.CapturedAt > TimeSpan.FromSeconds(2.5))
            { _status.Text = "等待地图新画面后再锁定。"; return; }
            chosen = current; source = _frame.Target; index = current.Journey.Next; label.Text = "正在更新 · " + current.Journey.NextName;
        }));
        void Mark(string reason)
        {
            if (chosen is null || _lastMapDirection is not { } current || !ReferenceEquals(chosen.Reference, current.Reference) || source != _capture.CurrentTarget)
            { _status.Text = "地图来源已变化或正在识别，请重新锁定下一站。"; return; }
            var plan = current.Journey.Mark(index, reason);
            _lastMapDirection = current with { Journey = plan };
            ReplanCurrentFrame(); RefreshExpedition();
            chosen = null; index = -1; label.Text = "已记录，下次地图识别会重新选站。";
        }
        panel.Children.Add(Button("已实际领取或清理完成", () => Mark("complete")));
        panel.Children.Add(Button("圈外或来不及，排除", () => Mark("圈外或时间不足")));
        panel.Children.Add(Button("敌人打不过或通路危险，排除", () => Mark("遭遇或通路风险")));
        return new Expander { Header = "本局地点进度", Content = panel, Foreground = Palette.Text };
    }
    private CarriedSupplies _carried = new();
    private RunReadings _readings = new();
    private ExpeditionParty _party = new();
    private bool _autoRunes = true;
    private string _inferredRole = "";
    private DateTimeOffset? _returnBy;
    private bool ReserveReached(DateTimeOffset now) => _returnBy is { } due && now.AddSeconds(30) >= due;
    private DateTimeOffset? _replayClock;
    private DateTimeOffset ObservationTime => _replayClock ?? DateTimeOffset.UtcNow;
    private LiveSettings RunSettings(RunReadings? readings = null) => ConsiderCollection(_settings with
    {
        // Build ranking can use team advantages only when a team is known.
        TeamPlay = _party.Team == true,
        PartyKnown = _party.Team.HasValue,
        GaolAgreed = _party.Team == true && _party.GaolAgreed,
        CurrentLevel = _settings.LevelOverride ?? ((ObservationTime - (readings ?? _readings).LevelAt).TotalSeconds is >= 0 and <= 90 ?
            (readings ?? _readings).Level : null),
        Kit = _settings.Kit.Union(_carried.Active(_boundTarget, ObservationTime)),
        Nightlord = _settings.Nightlord.Length == 0 ? (readings ?? _readings).Boss : _settings.Nightlord,
        ManualCounter = !_workspaceExpired && _lastWorkspaceDocument is { SourceMode: "manual" } manual &&
            manual.Intent.Objective != NightreignCompanion.Core.PlanningObjective.PreferredWeapon ? manual.Intent.TargetTag : "",
        Character = !_settings.AutoRole ? _settings.Character : _inferredRole.Length > 0 ? _inferredRole :
            _settings.PreferredBuild.Length == 0 && _settings.Opening == null && _settings.Checklist == null &&
            _verifiedRiteRole.Length > 0 ? _verifiedRiteRole :
            _coach.Enabled && _settings.PreferredBuild.Length == 0 && _settings.Opening == null && _settings.Checklist == null
                ? "铁眼" : _settings.Character,
        PassiveNames = _passives.Where(p => p.Target == _boundTarget).SelectMany(p => p.Effects).Select(ItemCatalog.Normalize)
            .ToImmutableHashSet(StringComparer.Ordinal)
    });

    private JourneyNeeds JourneyState(PixelFrame frame, OcrDocument document, RunReadings? observed = null, DateTimeOffset? at = null)
    {
        var now = at ?? frame.CapturedAt;
        var session = !_workspaceExpired && _lastWorkspaceDocument is { SourceMode: "manual" } manual ? manual : null;
        var read = observed ?? _readings;
        var opt = RunSettings(read);
        var here = _owned.Where(i => i.Weapon.Target == frame.Target && i.Weapon.IsResolved && !InventoryCursor.Empty(i.Weapon)).ToArray();
        var advice = BuildGuide.Rank(opt, here);
        var build = advice.Active;
        var hasPreferred = build.HasFamily || !_manualInventoryInvalid &&
            session?.Inventory.Any(item => ExpeditionBuild.Family(item.WeaponFamily) == build.Spec.Family) == true;
        var level = opt.LevelOverride ?? ((now - read.LevelAt).TotalSeconds is >= 0 and <= 90 ? read.Level : null) ?? session?.Player.Level;
        var flasks = ((now - read.FlasksAt).TotalSeconds is >= 0 and <= 20 ? read.Flasks : null) ?? session?.Player.Flasks;
        var hasWeapon = ExpeditionBuild.HasAttack(here, level) ||
            here.Length == 0 && !_manualInventoryInvalid && session?.Inventory.Any(i =>
                i is { Confirmed: true, IsPoolOnly: false, Position: NightreignCompanion.Core.EquipmentPosition.MainHand } &&
                ExpeditionBuild.AttackFamily(i.WeaponFamily)) == true;
        var needs = JourneyNeeds.FromBuild(opt, advice, hasWeapon, hasPreferred, level, flasks,
            HudHasHealthDeficit(frame) || Coaching(opt) && (now - _lastInjury).TotalSeconds is >= 0 and <= 4,
            session?.Player.Upgrade > 0, ReserveReached(at ?? ObservationTime));
        var runes = opt.LevelOverride == null && !needs.CanLevel && _autoRunes && read.BelongsTo(frame.Target) &&
            !(_coach.Corrected && Coaching(opt)) ? read.RecentRunes(now, level) : null;
        bool estimated = RuneBudget.EstimateGap(level, runes) == 0;
        return needs with { CoachSpending = Coaching(opt), Runes = runes, EstimatedLevel = estimated, CanLevel = needs.CanLevel || estimated };
    }

    // Only accept an empty dark stretch inside a bordered HP bar, above a visible FP bar.
    // Unfamiliar HUD layouts leave the recovery override inactive.
    internal static bool HudHasHealthDeficit(PixelFrame frame)
    {
        if (Math.Abs((double)frame.Width / frame.Height - 16d / 9) > .03 || frame.Height < 540) return false;
        (int R, int G, int B) Pixel(int x, int y)
        {
            var i = (int)((y + .5) * frame.Height / 1080) * frame.Stride + (int)((x + .5) * frame.Width / 1920) * 4;
            var bytes = frame.Bgra.Span;
            return (bytes[i + 2], bytes[i + 1], bytes[i]);
        }
        var border = Pixel(166, 46); var fp = Pixel(171, 64);
        if (border.R < 160 || border.G < 150 || fp.B <= fp.R + 18) return false;
        int darkStart = 0;
        for (int x = 170; x < 370; x++)
        {
            var (r, g, b) = Pixel(x, 46);
            if (r < 67 && g < 65 && b < 66 && Math.Abs(r - g) < 25)
            {
                if (darkStart == 0) darkStart = x;
                continue;
            }
            if (darkStart == 0) continue;
            if (x - darkStart >= Math.Max(36, darkStart - 166))
            {
                for (var edge = x; edge < x + 5; edge++)
                {
                    var cap = Pixel(edge, 46);
                    if (cap.R > 120 && cap.G > 115 && Math.Abs(cap.R - cap.B) < 24) return true;
                }
            }
            darkStart = 0;
        }
        return false;
    }
}
