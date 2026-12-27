using System.Collections.Immutable;

namespace NightreignCompanion.Core;

public interface IMonotonicClock { TimeSpan Now { get; } }
public sealed class StopwatchClock : IMonotonicClock
{
    private readonly long _origin = System.Diagnostics.Stopwatch.GetTimestamp();
    public TimeSpan Now => System.Diagnostics.Stopwatch.GetElapsedTime(_origin);
}
public enum CueRuntimeMode { Production, SyntheticTest }
public enum CueInputDevice { KeyboardMouse, Controller }
public enum CueLifecycle { Idle, Candidate, Tracking, Cued, Recovery }
public sealed record CueValidation
{
    public bool IndependentTimingVerified { get; init; }
    public bool IdentityVerified { get; init; }
    public int KeyboardMouseTrials { get; init; }
    public int ControllerTrials { get; init; }
    public double Precision { get; init; }
    public double Recall { get; init; }
    public double NegativeTrialMinutes { get; init; }
    public int NegativeFalseCues { get; init; }
    public ImmutableArray<string> TrialIds { get; init; } = [];
    public ImmutableArray<string> EvidenceIds { get; init; } = [];
}
public sealed record CueMoveProfile
{
    public string Id { get; init; } = "";
    public string BuildFingerprint { get; init; } = "";
    public string MoveId { get; init; } = "";
    public string Variant { get; init; } = "";
    public string Phase { get; init; } = "";
    public bool ResourceEvidenceVerified { get; init; }
    public bool StaticTimingOnly { get; init; } = true;
    public bool SyntheticOnly { get; init; }
    public CueValidation Validation { get; init; } = new();
}
public sealed record CueCalibration
{
    public CueInputDevice Device { get; init; }
    public string BuildFingerprint { get; init; } = "";
    public bool Verified { get; init; }
    public bool SyntheticOnly { get; init; }
    public TimeSpan HumanResponse { get; init; }
    public TimeSpan AcquisitionLatency { get; init; }
    public TimeSpan OutputLatency { get; init; }
    public TimeSpan SchedulingLeadMargin { get; init; }
    public ImmutableArray<string> EvidenceIds { get; init; } = [];
}
public sealed record CueContext(SessionStamp Stamp, string TargetId, string BuildFingerprint, CueInputDevice Device);
public sealed record ActionObservation
{
    public CueContext Context { get; init; } = new(new("", 0, 0), "", "", CueInputDevice.KeyboardMouse);
    public string OccurrenceId { get; init; } = "";
    public string ProfileId { get; init; } = "";
    public string MoveId { get; init; } = "";
    public string Variant { get; init; } = "";
    public string Phase { get; init; } = "";
    public TimeSpan ObservedAt { get; init; }
    public TimeSpan? PredictedImpactAt { get; init; }
    public bool Visible { get; init; }
    public bool Ambiguous { get; init; }
    public bool Cancelled { get; init; }
    public bool SpeedWithinValidatedConditions { get; init; }
    public bool DistanceWithinValidatedConditions { get; init; }
}
public sealed record CueOutput(string ProfileId, string OccurrenceId, SessionStamp Stamp, TimeSpan EmittedAt, TimeSpan PredictedImpactAt);
public sealed record CueDecision(CueLifecycle State, TimeSpan? ScheduledAt, ImmutableArray<string> Gaps);

/// <summary>No production move is enabled by the repository. Tests inject explicit synthetic profiles.</summary>
public static class CueProfiles
{
    public static ImmutableArray<CueMoveProfile> Production => [];
    public static ImmutableArray<string> Readiness(CueMoveProfile profile, CueCalibration calibration, CueRuntimeMode mode)
    {
        var gaps = new List<string>();
        if (profile is null || calibration is null || profile.Validation is null) return ["动作资料或输入校准缺失。"];
        if (!Enum.IsDefined(mode)) gaps.Add("提示运行模式无效。");
        if (string.IsNullOrWhiteSpace(profile.Id) || string.IsNullOrWhiteSpace(profile.MoveId) || string.IsNullOrWhiteSpace(profile.Variant) || string.IsNullOrWhiteSpace(profile.Phase) || string.IsNullOrWhiteSpace(profile.BuildFingerprint)) gaps.Add("动作身份、变体、阶段或版本指纹不完整。");
        if (!profile.ResourceEvidenceVerified) gaps.Add("静态资源来源未验证。");
        if (profile.StaticTimingOnly || !profile.Validation.IndependentTimingVerified) gaps.Add("只有静态事件或缺少独立实时计时证据，实时提示禁用。");
        if (!profile.Validation.IdentityVerified) gaps.Add("实际动作识别身份未验证。");
        var validation = profile.Validation;
        if (validation.KeyboardMouseTrials < 25 || validation.ControllerTrials < 25 || validation.TrialIds.IsDefault || validation.TrialIds.Length < 50 || validation.TrialIds.Any(string.IsNullOrWhiteSpace) || validation.TrialIds.Distinct().Count() != validation.TrialIds.Length) gaps.Add("缺少每类输入至少 25 次、合计至少 50 次独立动作样本。");
        if (!double.IsFinite(validation.Precision) || validation.Precision is < .98 or > 1 || !double.IsFinite(validation.Recall) || validation.Recall is < .8 or > 1 || !double.IsFinite(validation.NegativeTrialMinutes) || validation.NegativeTrialMinutes < 30 || validation.NegativeFalseCues is < 0 or > 1) gaps.Add("准确性或负样本试验未达到声明的发布门槛。");
        if (validation.EvidenceIds.IsDefaultOrEmpty || validation.EvidenceIds.Any(string.IsNullOrWhiteSpace)) gaps.Add("动作验证资料引用缺失。");
        if (!calibration.Verified || calibration.EvidenceIds.IsDefaultOrEmpty || calibration.EvidenceIds.Any(string.IsNullOrWhiteSpace) || calibration.BuildFingerprint != profile.BuildFingerprint || !Enum.IsDefined(calibration.Device)) gaps.Add("对应输入设备的来源和校准未确认。");
        if (calibration.HumanResponse <= TimeSpan.Zero || calibration.HumanResponse > TimeSpan.FromSeconds(10) || calibration.AcquisitionLatency < TimeSpan.Zero || calibration.AcquisitionLatency > TimeSpan.FromSeconds(10) || calibration.OutputLatency < TimeSpan.Zero || calibration.OutputLatency > TimeSpan.FromSeconds(10) || calibration.SchedulingLeadMargin < TimeSpan.Zero || calibration.SchedulingLeadMargin > TimeSpan.FromSeconds(10)) gaps.Add("输入/采集/输出延迟或调度提前量无效。");
        if (mode == CueRuntimeMode.Production && (profile.SyntheticOnly || calibration.SyntheticOnly)) gaps.Add("合成验证资料不能启用真实游戏提示。");
        if (mode == CueRuntimeMode.SyntheticTest && (!profile.SyntheticOnly || !calibration.SyntheticOnly)) gaps.Add("测试模式仅接受明确标记的合成动作和校准。");
        return [.. gaps];
    }
}

public sealed class CueScheduler
{
    private sealed record Pending(CueMoveProfile Profile, ActionObservation Observation, TimeSpan Due, TimeSpan Deadline);
    private readonly IMonotonicClock _clock;
    private readonly ImmutableDictionary<string, CueMoveProfile> _profiles;
    private readonly CueCalibration _calibration;
    private readonly CueRuntimeMode _mode;
    private readonly TimeSpan _maximumAge;
    private readonly HashSet<string> _terminal = new(StringComparer.Ordinal);
    private CueContext? _context;
    private Pending? _pending;
    private TimeSpan _lastClock;
    public CueDecision Decision { get; private set; } = new(CueLifecycle.Idle, null, ["没有启用的实时动作资料。"]);
    public CueScheduler(IMonotonicClock clock, IEnumerable<CueMoveProfile> profiles, CueCalibration calibration, CueRuntimeMode mode = CueRuntimeMode.Production, TimeSpan? maximumObservationAge = null)
    {
        ArgumentNullException.ThrowIfNull(clock); ArgumentNullException.ThrowIfNull(profiles); ArgumentNullException.ThrowIfNull(calibration);
        var array = profiles.ToArray();
        if (!Enum.IsDefined(mode) || array.Length > 512 || array.Any(profile => profile is null || string.IsNullOrWhiteSpace(profile.Id)) || array.Select(profile => profile.Id).Distinct().Count() != array.Length) throw new ArgumentException("Cue profile identities/mode are invalid.");
        _clock = clock; _profiles = array.ToImmutableDictionary(profile => profile.Id); _calibration = calibration; _mode = mode; _maximumAge = maximumObservationAge ?? TimeSpan.FromMilliseconds(100);
        if (_maximumAge <= TimeSpan.Zero || _maximumAge > TimeSpan.FromSeconds(1) || clock.Now < TimeSpan.Zero) throw new ArgumentException("Invalid monotonic observation bound.");
        _lastClock = clock.Now;
    }
    private static string Key(ActionObservation observation) => (observation.Context?.Stamp?.SessionId ?? "unbound") + "/" + (observation.Context?.TargetId ?? "unbound") + "/" + observation.OccurrenceId;
    private bool ClockValid()
    {
        var now = _clock.Now;
        if (now < _lastClock) { Cancel("单调时钟回退，取消全部待发提示。"); _lastClock = now; return false; }
        _lastClock = now; return true;
    }
    public void UpdateContext(CueContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Stamp is null || string.IsNullOrWhiteSpace(context.Stamp.SessionId) || context.Stamp.Revision < 1 || context.Stamp.SourceGeneration < 1 || string.IsNullOrWhiteSpace(context.TargetId) || string.IsNullOrWhiteSpace(context.BuildFingerprint) || !Enum.IsDefined(context.Device)) throw new ArgumentException("Invalid cue context identity.");
        if (_context != context) { Cancel("会话、版本、来源、目标或输入设备已变化。"); _context = context; }
    }
    public CueDecision SourceLost() { _context = null; return Cancel("观察来源已断开，取消提示。"); }
    public CueDecision Cancel(string reason)
    {
        if (_pending is { } pending) _terminal.Add(Key(pending.Observation));
        _pending = null; Decision = new(CueLifecycle.Recovery, null, [reason]); return Decision;
    }
    public void EndRecovery() { if (_pending is null) Decision = new(CueLifecycle.Idle, null, []); }
    public CueDecision Observe(ActionObservation observation)
    {
        ArgumentNullException.ThrowIfNull(observation);
        if (!ClockValid()) return Decision;
        string? invalid = null;
        if (_context is null || observation.Context != _context) invalid = "观察与当前会话或来源版本不一致。";
        else if (string.IsNullOrWhiteSpace(observation.OccurrenceId)) invalid = "动作发生标识缺失。";
        else if (!observation.Visible || observation.Ambiguous || observation.Cancelled) invalid = "动作不可见、含糊或已取消。";
        else if (observation.ObservedAt > _clock.Now || _clock.Now - observation.ObservedAt > _maximumAge) invalid = "动作观察已过期或时间异常。";
        else if (!observation.PredictedImpactAt.HasValue || observation.PredictedImpactAt <= _clock.Now) invalid = "缺少可靠的未来命中时刻或已超过截止时间。";
        else if (!observation.SpeedWithinValidatedConditions || !observation.DistanceWithinValidatedConditions) invalid = "速度或距离不在已验证条件内。";
        if (invalid is not null)
        {
            if (!string.IsNullOrWhiteSpace(observation.OccurrenceId)) _terminal.Add(Key(observation));
            return Cancel(invalid);
        }
        if (_terminal.Contains(Key(observation))) return Cancel("这次动作已经结束、取消或提示过，不能重复触发。");
        if (!_profiles.TryGetValue(observation.ProfileId, out var profile)) { _terminal.Add(Key(observation)); return Cancel("动作资料未启用。"); }
        var gaps = CueProfiles.Readiness(profile, _calibration, _mode);
        if (!gaps.IsEmpty) { _terminal.Add(Key(observation)); Cancel("动作资料未通过实时提示门槛。"); Decision = Decision with { Gaps = gaps }; return Decision; }
        if (profile.BuildFingerprint != _context!.BuildFingerprint || _calibration.Device != _context.Device || profile.MoveId != observation.MoveId || profile.Variant != observation.Variant || profile.Phase != observation.Phase)
        { _terminal.Add(Key(observation)); return Cancel("动作、变体、阶段、版本或设备不匹配。"); }
        var deadline = observation.PredictedImpactAt!.Value - _calibration.HumanResponse - _calibration.AcquisitionLatency - _calibration.OutputLatency;
        var due = deadline - _calibration.SchedulingLeadMargin;
        if (_pending is { } existing && Key(existing.Observation) == Key(observation))
        {
            if (existing.Profile.Id != profile.Id || existing.Observation.PredictedImpactAt != observation.PredictedImpactAt) return Cancel("同一次动作的身份或预测时刻改变，原计划失效。");
            if (observation.ObservedAt < existing.Observation.ObservedAt || _clock.Now > existing.Deadline)
                return Cancel("观察时间倒退或超过反应截止时间。");
            _pending = existing with { Observation = observation }; return Decision;
        }
        if (due < _clock.Now) { _terminal.Add(Key(observation)); return Cancel("剩余时间不足以覆盖已校准反应和延迟，不补发提示。"); }
        if (_pending is not null) Cancel("新动作替代旧动作，取消旧提示。");
        Decision = new(CueLifecycle.Candidate, null, []);
        _pending = new(profile, observation, due, deadline); Decision = new(CueLifecycle.Tracking, due, []); return Decision;
    }
    public CueOutput? Tick()
    {
        if (!ClockValid() || _pending is null) return null;
        var pending = _pending;
        var now = _clock.Now;
        if (_context != pending.Observation.Context || now - pending.Observation.ObservedAt > _maximumAge) { Cancel("到发出时观察已经过期或上下文改变。"); return null; }
        if (now < pending.Due) return null;
        if (now > pending.Deadline) { Cancel("反应截止时间已错过，不补发提示。"); return null; }
        _terminal.Add(Key(pending.Observation)); _pending = null; Decision = new(CueLifecycle.Cued, null, []);
        return new(pending.Profile.Id, pending.Observation.OccurrenceId, pending.Observation.Context.Stamp, now, pending.Observation.PredictedImpactAt!.Value);
    }
}
