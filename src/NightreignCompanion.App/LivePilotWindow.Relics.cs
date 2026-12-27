using System.IO;
using System.Diagnostics;
using System.Text.Json;
using NightreignCompanion.Core;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private OpeningRelicStore _openingRelics=OpeningRelicStore.Shared;
    private string _relicEvidenceFolder=Path.Combine(RepositoryPaths.FindRoot(),"local","settings","relic-evidence");
    private RelicScreenReader? _relicReader;
    private RelicCatalog? _relicCatalog;
    private string _relicLoadGap="", _relicNotice="", _relicRole="", _relicContext="", _relicWritten="";
    private CaptureIdentity? _relicSource;
    private readonly RelicObservationGate _relicGate=new();
    private RelicScreenObservation? _relicObservation;
    private bool _relicStable;
    private bool _relicVesselPending, _ritePreviewOnly;
    private string _relicAdviceKey="";
    private RelicRecommendation? _relicAdvice;
    private sealed record RelicReceipt(RelicScreenObservation Observation, string CatalogBuild, string CatalogFingerprint);

    private void StartRelicScan(PixelFrame frame, RelicScreenObservation? current = null)
    {
        DateTimeOffset? processStartedAt = null;
        try
        {
            using var process = Process.GetProcessById(frame.Target.ProcessId);
            processStartedAt = new DateTimeOffset(process.StartTime.ToUniversalTime());
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException) { }

        RelicScreenObservation? Evidence(string file)
        {
            if (processStartedAt is null || _relicCatalog is null) return null;
            try
            {
                if (!File.Exists(file) || new FileInfo(file).Length > 262144) return null;
                var receipt = JsonSerializer.Deserialize<RelicReceipt>(File.ReadAllText(file));
                if (receipt?.Observation is not { } observed) return null;
                return receipt.CatalogBuild == _relicCatalog.Build && receipt.CatalogFingerprint == _relicCatalog.SourceFingerprint
                    && observed.Target == frame.Target && observed.CapturedAt >= processStartedAt
                    && observed.CapturedAt <= frame.CapturedAt && frame.CapturedAt - observed.CapturedAt <= TimeSpan.FromMinutes(30)
                    ? observed : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { return null; }
        }
        bool Retain(OwnedRelic relic)
        {
            var key = relic.Id["screen:".Length..];
            if (key.Length != 64 || !key.All(Uri.IsHexDigit)) return false;
            var observed = Evidence(Path.Combine(_relicEvidenceFolder, key + ".json"));
            return observed is { Name.Length: > 0 } && !observed.Effects.IsDefaultOrEmpty
                && !observed.Effects.Any(string.IsNullOrWhiteSpace) && observed.Complete
                && observed.ItemKey == key && observed.Name == relic.Name && ToCoreColor(observed.Color) == relic.Color
                && observed.Effects.SequenceEqual(relic.Effects);
        }

        var previous = _openingRelics.Read();
        var vessel = Evidence(Path.Combine(_relicEvidenceFolder, "vessel.json"));
        _openingRelics.BeginScan(Retain);
        var hero = RelicVessels.Hero(current?.Character);
        // Resume the recently observed planning choice, never infer what is currently equipped.
        if (current is { IsRelicMenu: true, IsVesselMenu: false, Character.Length: > 0 }
            && vessel is { IsRelicMenu: true, IsVesselMenu: true, Slots.Length: 3 }
            && current.Character == vessel.Character && current.ContextLabel == vessel.ContextLabel
            && previous.Character == vessel.Character && previous.VesselName == vessel.Vessel
            && previous.Slots.SequenceEqual(vessel.Slots.Select(ToCoreColor))
            && hero > 0 && _relicCatalog!.Vessels.Any(v => (v.Hero == hero || v.Hero is 0 or 11) && v.Aliases.Contains(vessel.Vessel)
                && v.Slots.SequenceEqual(vessel.Slots.Select(c => (int)c))))
            _openingRelics.Update(state => state with { VesselName = previous.VesselName, Slots = previous.Slots });
    }

    private void LoadRelicReader()
    {
        try
        {
            _relicCatalog = RelicVessels.Load(_catalog.Build);
            _offers = null;
            _relicReader=new(_relicCatalog,_catalog);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        {_relicReader=null;_relicLoadGap="自动采集未启用。"+ex.Message;}
    }
    private readonly RiteVisit _riteVisit = new();
    private readonly RelicObservationGate _leftRelicGate = new();
    private OwnedRelic? _currentRiteItem;
    private RelicPlan? _ritePlan;
    private string _visitVessel = "", _riteIssue = "", _verifiedRiteRole = "";
    private void LeaveRite()
    {
        _relicGate.Reset();
        _leftRelicGate.Reset();
        _currentRiteItem = null;
        _ritePreviewOnly = false;
        _visibleRite = null;
        _relicObservation = null;
        _relicStable = false;
        _riteIssue = "";
        _riteVisit.Reset();
        _visitVessel = "";
    }

    private void ObserveRelics()
    {
        _visibleRite = null;
        _relicStable = false;
        _currentRiteItem = null;
        _ritePreviewOnly = false;
        _riteIssue = "";
        if (_frame is not { } frame || _document is not { } doc || !_update.Accepted || _update.RawScene != VisionScene.Relics)
        {
            LeaveRite();
            return;
        }
        if (_relicReader is null && _relicLoadGap.Length == 0) LoadRelicReader();
        var now = DateTimeOffset.UtcNow;
        var observed = _relicReader?.Read(frame, doc, now);
        if (observed is not { IsRelicMenu: true })
        {
            LeaveRite();
            return;
        }
        try
        {
            // Inspecting a deep slot alone cannot expire an ordinary collection.
            if (observed.IsDepthSlot)
            {
                if (_relicSource != frame.Target || observed.Character != _relicRole) LeaveRite();
                _relicObservation = observed;
                _relicGate.Reset();
                _leftRelicGate.Reset();
                return;
            }
            if (_relicSource != frame.Target)
            {
                LeaveRite();
                StartRelicScan(frame, observed);
                _relicSource = frame.Target;
                _relicVesselPending = false;
                _relicRole = _relicContext = _relicWritten = _relicNotice = "";
            }
            var leftUnconfirmedVessel = _relicVesselPending && !observed.IsVesselMenu;
            if (observed.Character.Length > 0 && (leftUnconfirmedVessel ||
                _relicRole.Length > 0 && _relicRole != observed.Character ||
                observed.ContextLabel.Length > 0 && _relicContext.Length > 0 && _relicContext != observed.ContextLabel))
            {
                LeaveRite();
                _openingRelics.Update(s => s with { Slots = [RelicColor.Unknown, RelicColor.Unknown, RelicColor.Unknown], VesselName = "" });
            }
            _relicObservation = observed;
            if (observed.Character.Length > 0) _relicRole = observed.Character;
            if (observed.ContextLabel.Length > 0) _relicContext = observed.ContextLabel;
            _relicStable = _relicGate.Accept(observed, now);
            if (observed.Character.Length > 0) _relicVesselPending = observed.IsVesselMenu && !_relicStable;
            // A new right-hand preview must never inherit the left-hand item from a different slot or frame.
            RelicScreenObservation? leftItem = null;
            if (observed is { IsComparisonCandidate: true, Slot: >= 1 and <= 3 })
            {
                var left = _relicReader!.ReadLeft(frame, doc, now);
                if (left.Slot != observed.Slot || left.Character != observed.Character || left.ContextLabel != observed.ContextLabel)
                    _leftRelicGate.Reset();
                else if (_leftRelicGate.Accept(left, now) && RitualCoach.Stone(left) is { } previous)
                {
                    _currentRiteItem = previous;
                    leftItem = left;
                }
            }
            else _leftRelicGate.Reset();
            if (!_relicStable) return;
            _verifiedRiteRole = observed.Character;
            HashSet<string>? overflow = null;
            var updated = _openingRelics.Update(s =>
            {
                var next = s with { Character = observed.Character };
                if (observed.Slots.Length == 3)
                    next = next with { VesselName = observed.Vessel, Slots = [..observed.Slots.Select(ToCoreColor)] };
                foreach (var detail in new[] { leftItem, observed })
                {
                    if (detail == null || RitualCoach.Stone(detail) is not { } seen ||
                        next.Owned.Any(r => r.Id == seen.Id || r.Id == "manual:" + detail.ItemKey || OpeningRelicStore.SameItem(r, seen))) continue;
                    if (next.Owned.Length >= OpeningRelicAdvisor.MaximumCandidates)
                    {
                        // Comparing a visible roll must still work when the saved
                        // pool is full. Never evict an existing player selection.
                        (overflow ??= []).Add(detail.ItemKey);
                        continue;
                    }
                    next = next with { Owned = next.Owned.Add(seen) };
                }
                return next;
            });
            if (observed.Slots.Length == 3)
            {
                if (_visitVessel.Length > 0 && _visitVessel != observed.Vessel) _riteVisit.Reset();
                _relicContext = "";
            }
            _ritePreviewOnly = overflow != null;
            _visitVessel = updated.VesselName;
            var visible = observed.IsComparisonCandidate ? _currentRiteItem : RitualCoach.Stone(observed);
            if (visible != null && observed.Slot is >= 1 and <= 3)
            {
                var color = updated.Slots[observed.Slot - 1];
                if (color is RelicColor.Unknown or RelicColor.Universal || color == visible.Color)
                    _riteVisit.Inspect(observed.Slot, visible);
                else _riteVisit.Reset();
            }
            _relicNotice = $"已看清 {updated.Owned.Count(r => r.Id.StartsWith("screen:"))} 件";
            var receiptKey = observed.StabilityKey + "/" + leftItem?.StabilityKey + "/" + _ritePreviewOnly;
            if (_relicWritten != receiptKey)
            {
                Directory.CreateDirectory(_relicEvidenceFolder);
                foreach (var detail in new[] { leftItem, observed })
                {
                    if (detail == null || overflow?.Contains(detail.ItemKey) == true) continue;
                    var file = Path.Combine(_relicEvidenceFolder, detail.Complete ? detail.ItemKey + ".json" : "vessel.json");
                    var temporary = file + ".tmp";
                    File.WriteAllText(temporary, JsonSerializer.Serialize(new
                    {
                        Observation = detail, CatalogBuild = _relicCatalog?.Build, CatalogFingerprint = _relicCatalog?.SourceFingerprint,
                        Scope = "Visible detail only. Identical copies counted once. No equipment confirmation."
                    }, new JsonSerializerOptions { WriteIndented = true }));
                    File.Move(temporary, file, true);
                }
                _relicWritten = receiptKey;
            }
        }
        catch(Exception ex) when(ex is ArgumentException or IOException or UnauthorizedAccessException or JsonException)
        {
            _riteIssue = _relicNotice = "未完成保存。"+ex.Message;
            _relicStable=false;
            if (observed.IsVesselMenu) _relicVesselPending = true;
        }
    }
    private static RelicColor ToCoreColor(ObservedRelicColor color) => RelicVessels.Translate(color);
    private static string RelicColorLabel(RelicColor color) => RelicVessels.Label(color);
    private GameOverlayCard? _visibleRite;
    private GameOverlayCard RelicCard() => _visibleRite ??= ComposeRite();

    private RiteArea AvailableRiteArea(RelicScreenObservation? observation)
    {
        if (_frame is not { } frame || observation == null ||
            frame.Width < 960 || frame.Height < 540 || frame.Stride < frame.Width * 4 ||
            frame.Bgra.Length < (long)frame.Stride * frame.Height) return RiteArea.Inline;
        var area = observation.IsVesselMenu ? RiteArea.Vessel : observation.Slot > 0 ? RiteArea.Slots : RiteArea.Inline;
        if (area == RiteArea.Inline) return area;
        var space = GameOverlayPresentation.RiteSpace(area);
        // On an unfamiliar layout, never put a large panel over native information.
        if (_document?.Lines.Any(l => space.Contains(l.Bounds.Center) && l.Text.Trim().Length > 1) == true)
            return RiteArea.Inline;
        var pixels = frame.Bgra.Span;
        int hits = 0, count = 0;
        for (int y = (int)(space.Y * frame.Height); y < (space.Y + space.Height) * frame.Height; y += 3)
        for (int x = (int)(space.X * frame.Width); x < (space.X + space.Width) * frame.Width; x += 3)
        {
            int at = frame.Stride * y + x * 4;
            if (pixels[at+1] > 116 || pixels[at+2] > 120) hits++;
            count++;
        }
        return hits * 160 > count ? RiteArea.Inline : area;
    }

    private GameOverlayCard ComposeRite()
    {
        if(_relicReader is null)return new("开局遗物",_relicLoadGap,"可在设置中打开遗物配置。",_overlayHelp);
        var observation = _relicObservation;
        var placement = observation?.IsComparisonCandidate == true ? OverlayPlacement.RelicCandidate : OverlayPlacement.RelicDetail;
        var textRegion = placement == OverlayPlacement.RelicCandidate ? new NormalizedRect(.5625,.69,.36,.225) : new NormalizedRect(.125,.69,.30,.225);
        var detailBottom = _document?.Lines.Where(line => textRegion.Contains(line.Bounds.Center)
                && ItemCatalog.Normalize(line.Text) is not ("-" or "—" or "–"))
            .Select(line => line.Bounds.Y + line.Bounds.Height).DefaultIfEmpty(.869).Max() ?? .869;
        var waiting = observation?.Gap.Length > 0 ? observation.Gap : "等待完整详情稳定";
        var area = AvailableRiteArea(observation);
        var pending = _riteIssue.Length > 0 ? new RiteHint("核对收藏", _riteIssue, _editRite, RiteTone.Caution, [], area)
            : observation?.IsVesselMenu == true ? new RiteHint("选一个供具", "停在想用的供具上。", "", RiteTone.Inspect, [], area)
            : observation?.IsDepthSlot == true ? RitualCoach.Depth(observation.Slot, _riteVisit) with { Area = area }
            : RitualCoach.Focus(observation, _editRite) with { Area = area };
        var pendingCard = new GameOverlayCard("开局遗物", waiting, _relicNotice, _overlayHelp, placement, detailBottom) { Rite = pending };
        if (observation is not { IsRelicMenu: true, Character.Length: > 0 } || _relicVesselPending ||
            observation.IsDepthSlot || observation.Problem is RelicReadProblem.Layout or RelicReadProblem.Catalog) return pendingCard;
        try
        {
            var state = _openingRelics.Read();
            if (!_relicStable && (state.Character != observation.Character || state.VesselName.Length == 0 || state.Slots.Contains(RelicColor.Unknown)))
                return pendingCard;
            var run = RunSettings();
            var same = run.Character == state.Character;
            var context = same ? run : ConsiderCollection(new LiveSettings
                { Character = state.Character, Nightlord = run.Nightlord, CombatStyle = state.Style, TeamPlay = run.TeamPlay });
            var branch = BuildGuide.Rank(context, same ? _owned.Where(o => o.Weapon.Target == _boundTarget) : []).Active.Spec;
            var intent = new RelicIntent(branch, run.Nightlord, run.TeamPlay);
            var key = JsonSerializer.Serialize(state) + "/" + branch.Name + "/" + run.Nightlord + "/" + run.TeamPlay;
            if (_relicAdvice is null || key != _relicAdviceKey)
            {
                var recorded = RelicVessels.For(state, state.Character, null).FirstOrDefault(v => v.Recorded);
                _ritePlan = recorded == null ? null : RelicFit.Compare(state, intent, [recorded], _relicCatalog)[0];
                _relicAdvice = _ritePlan?.Recommendation() ?? OpeningRelicAdvisor.Recommend(state);
                _relicAdviceKey = key;
            }
            var advice=_relicAdvice;
            var checklist = same && run.Opening == null && run.Checklist?.Role == state.Character ? run.Checklist : null;
            var hint = RitualCoach.Decide(intent, observation, _relicStable, _currentRiteItem, _riteVisit,
                _ritePlan, checklist, same ? run.Opening : null, _relicCatalog, _editRite, _riteIssue) with { Area = area };
            if (_ritePreviewOnly) hint = hint with { Next = $"收藏已满 {OpeningRelicAdvisor.MaximumCandidates} 件  ·  本次只比较" };
            var description = _relicStable && RitualCoach.Stone(observation) is { } stone ?
                observation.Name + (checklist == null ? "" : " · " + checklist.Identify(stone)) : "";
            var body = description.Length > 0 ? description + "\n" + hint.Action : hint.Action;
            var recommended = advice.Slots.Select((relic, index) => (Relic: relic, Slot: index + 1))
                .Where(slot => slot.Relic is not null)
                .Select(slot => $"槽{slot.Slot} · {slot.Relic!.Name}").ToArray();
            var plan = recommended.Length > 0 ? string.Join("  ", recommended) : advice.Reasons[0];
            if (advice.Ready && recommended.Length == 0 && !state.Owned.IsEmpty && !state.Slots.Contains(RelicColor.Universal)
                && state.Owned.All(relic => !state.Slots.Contains(relic.Color)))
            {
                var colors = string.Join("、", state.Owned.Select(relic => RelicColorLabel(relic.Color)).Distinct());
                plan = $"已收录{colors}色遗物。请选有匹配槽色的供具。";
            }
            if (same && run.Opening is { } equipped && equipped.Role == state.Character)
                plan = $"本局已确认{equipped.Vessel} · {equipped.Items.Length} 件。换装后请到本局面板更新。";
            else if (checklist != null)
            {
                var verified = checklist.Check(state);
                plan = $"计划用{checklist.Vessel.Name} · 收藏匹配 {verified.Matched.Length}/{checklist.Count} · {verified.Hint}";
            }
            var vessel = state.VesselName.Length > 0 ? " · " + state.VesselName : "";
            return new("开局遗物 · " + state.Character + " · " + branch.Name + vessel, body, plan + "\n" + _relicNotice, _overlayHelp, placement, detailBottom) { Rite = hint };
        }
        catch(Exception ex) when(ex is ArgumentException or IOException or UnauthorizedAccessException or JsonException){return new("开局遗物","配置暂未读取",ex.Message,_overlayHelp,placement,detailBottom);}
    }
}
