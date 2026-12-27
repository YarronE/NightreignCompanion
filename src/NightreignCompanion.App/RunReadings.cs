using System.Globalization;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

// One candidate never becomes an asserted HUD reading. A missing digit in a new
// frame cannot erase an earlier two-frame reading while the map is being panned.
internal sealed record RunReadings
{
    internal int? Level { get; init; }
    internal int? Flasks { get; init; }
    internal int? Runes { get; init; }
    internal DateTimeOffset RunesAt { get; init; }
    private int? CandidateRunes { get; init; }
    private int? RunesLevel { get; init; }
    private bool CandidateHud { get; init; }
    internal bool HudConfirmed { get; init; }
    internal bool BelongsTo(CaptureIdentity source) => Source == source;
    internal bool InField(PixelFrame frame) => HudConfirmed && frame.Target == Source && frame.Revision == Revision && frame.CapturedAt == At;
    internal int? RecentRunes(DateTimeOffset at, int? level) => level != null && RunesLevel == level &&
        (at - RunesAt).TotalSeconds is >= 0 and <= 4 ? Runes : null;
    internal string Boss { get; init; } = "";
    internal DateTimeOffset LevelAt { get; init; }
    internal DateTimeOffset FlasksAt { get; init; }
    // A change is different from the first reading. Do not refresh its
    // timestamp on every subsequent frame of the same HUD.
    internal DateTimeOffset LevelUpAt { get; private init; }
    internal DateTimeOffset FlaskGainAt { get; private init; }
    internal DateTimeOffset LevelLossAt { get; private init; }
    internal static bool RecentChange(DateTimeOffset change, DateTimeOffset now) =>
        change != default && (now - change).TotalSeconds is >= 0 and <= 6;
    private DateTimeOffset At { get; init; }
    private long Revision { get; init; }
    private CaptureIdentity? Source { get; init; }
    private string CandidateBoss { get; init; } = "";
    private int? CandidateLevel { get; init; }
    private int? CandidateFlasks { get; init; }

    internal RunReadings Observe(PixelFrame frame, OcrDocument doc, string boss)
    {
        if (doc.FrameRevision != frame.Revision || doc.Target != frame.Target || doc.CapturedAt != frame.CapturedAt) return this;
        if (Source is not null && Source != frame.Target) return new RunReadings().Observe(frame, doc, boss);
        var at = frame.CapturedAt;
        if (Source is not null && (frame.Revision <= Revision || at <= At)) return this;
        bool adjacent = (at - At).TotalSeconds is >= .1 and <= 3;
        int? Number(NormalizedRect region, int min, int max)
        {
            var candidates = doc.Lines.Where(l => region.Contains(l.Bounds.Center)).Select(l => ItemCatalog.Normalize(l.Text))
                .Where(t => t.Length is 1 or 2 && t.All(char.IsAsciiDigit)).Distinct().ToArray();
            return candidates.Length == 1 && int.TryParse(candidates[0], NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                && n >= min && n <= max ? n : null;
        }
        var level = Number(new(.044, .038, .024, .04), 1, 15);
        var flasks = Number(new(.104, .083, .024, .037), 0, 20);
        var visible = ExpeditionHud.Visible(frame);
        var amounts = doc.Lines.Where(l => ExpeditionHud.Wallet.Contains(l.Bounds.Center) && l.Confidence is >= .92)
            .Select(l => l.Text).Where(s => s.Length is >= 1 and <= 7 && s.All(char.IsAsciiDigit)).Distinct().ToArray();
        var runes = visible && amounts.Length == 1 && int.TryParse(amounts[0], NumberStyles.None,
            CultureInfo.InvariantCulture, out int amount) ? amount : (int?)null;
        var readLevel = adjacent && level is not null && level == CandidateLevel;
        var readFlasks = adjacent && flasks is not null && flasks == CandidateFlasks;
        var readRunes = readLevel && runes != null && CandidateRunes == runes;
        var lostRunes = runes != null && runes != Runes || level != null && level != RunesLevel;
        var readBoss = adjacent && boss.Length > 0 && boss == CandidateBoss;
        return this with
        {
            Source = frame.Target,
            Revision = frame.Revision,
            At = at,
            CandidateLevel = level,
            CandidateHud = visible,
            HudConfirmed = adjacent && visible && CandidateHud,
            CandidateRunes = runes,
            Runes = readRunes ? runes : lostRunes ? null : Runes,
            RunesLevel = readRunes ? level : lostRunes ? null : RunesLevel,
            RunesAt = readRunes ? at : RunesAt,
            CandidateFlasks = flasks,
            CandidateBoss = boss,
            LevelUpAt = readLevel && level < Level ? default :
                readLevel && level > Level && (at - LevelAt).TotalSeconds <= 90 ? at : LevelUpAt,
            LevelLossAt = readLevel && level < Level ? at : LevelLossAt,
            FlaskGainAt = readLevel && level < Level || readFlasks && flasks < Flasks ? default :
                readFlasks && flasks > Flasks && (at - FlasksAt).TotalSeconds <= 20 ? at : FlaskGainAt,
            Level = readLevel ? level : Level,
            LevelAt = readLevel ? at : LevelAt,
            Flasks = readFlasks ? flasks : Flasks,
            FlasksAt = readFlasks ? at : FlasksAt,
            Boss = readBoss ? boss : boss.Length > 0 && Boss != boss ? "" : Boss
        };
    }
}
