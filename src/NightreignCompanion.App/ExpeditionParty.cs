using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

// Admission requires a named control. The second count on the matching
// settings screen belongs to the password and must never become a party size.
internal sealed class ExpeditionParty
{
    private static readonly NormalizedRect Heading = new(.04, .025, .12, .08);
    private static readonly NormalizedRect Label = new(.04, .215, .16, .07);
    private static readonly NormalizedRect Count = new(.38, .225, .08, .056);
    internal static readonly NormalizedRect Numeral = new(.40625, .242, .011, .022);
    private CaptureIdentity? _source;
    private long _revision;
    private DateTimeOffset _seen;
    private int? _candidate;
    internal int? Observed { get; private set; }
    private bool? _manualTeam;
    internal bool? ManualTeam
    {
        get => _manualTeam;
        set { if (value != _manualTeam) GaolAgreed = false; _manualTeam = value; }
    }
    internal bool GaolAgreed { get; set; }
    internal bool? Team => ManualTeam ?? (Observed.HasValue ? Observed > 1 : null);
    internal string PartyLabel => Team switch { true => "组队", false => "单人", _ => "人数待确认" };
    internal string Status => ManualTeam is not null ? (ManualTeam == true ? "手选组队" : "手选单人") :
        Observed is 1 ? "单人" : Observed is { } size ? size + "人组队" : "人数待确认";
    internal bool Disagrees => ManualTeam is { } team && Observed is { } count && (count > 1) != team;

    internal static bool Settings(OcrDocument doc) =>
        doc.Lines.Any(l => Label.Contains(l.Bounds.Center) && ItemCatalog.Normalize(l.Text) == "出击人数") &&
        doc.Lines.Any(l => l.Bounds.Center.X < .23 && l.Bounds.Center.Y is > .28 and < .345 &&
            ItemCatalog.Normalize(l.Text) == "队伍联机");

    // The compact target panel puts the advantage label left of center. The left column
    // is a scrollable list; only the detail heading is a preview, never a confirmed boss.
    private static readonly NormalizedRect PreviewName = new(.34, .20, .28, .06);
    private static readonly NormalizedRect Advantage = new(.34, .26, .18, .04);
    private static readonly NormalizedRect TargetTab = new(.04, .102, .21, .06);
    private static readonly NormalizedRect PartyAction = new(.395, .762, .25, .105);
    internal static string Highlight(OcrDocument doc)
    {
        var names = doc.Lines.Where(l => PreviewName.Contains(l.Bounds.Center)).Select(l => ItemCatalog.Normalize(l.Text))
            .Where(BuildGuide.Lords.ContainsKey).Distinct().ToArray();
        return names.Length == 1 ? names[0] : "";
    }
    internal static bool Departure(OcrDocument doc) => Settings(doc) ||
        doc.Lines.Any(l => Heading.Contains(l.Bounds.Center) && ItemCatalog.Normalize(l.Text) == "出击") &&
        doc.Lines.Any(l => ItemCatalog.Normalize(l.Text) is "1人出击" or "2人出击" or "3人出击") &&
        (doc.Lines.Any(l => l.Bounds.Center.X > .5 && (ItemCatalog.Normalize(l.Text).Contains("目标") ||
            ItemCatalog.Normalize(l.Text).Contains("有利"))) ||
         doc.Lines.Any(l => PartyAction.Contains(l.Bounds.Center) && ItemCatalog.Normalize(l.Text) is "1人出击" or "2人出击" or "3人出击") &&
         doc.Lines.Any(l => TargetTab.Contains(l.Bounds.Center) && ItemCatalog.Normalize(l.Text) == "目标") &&
         (doc.Lines.Any(l => Advantage.Contains(l.Bounds.Center) && ItemCatalog.Normalize(l.Text) == "有利") || Highlight(doc).Length > 0));

    private static int? Number(OcrDocument doc)
    {
        bool settings = Settings(doc);
        var numbers = doc.Lines.Where(l => !settings || Count.Contains(l.Bounds.Center))
            .Select(l => (l.Bounds, Text: ItemCatalog.Normalize(l.Text), l.Confidence))
            .Where(l => settings ? l.Text is "1人" or "2人" or "3人" ||
                l.Bounds == Numeral && l.Confidence is >= .87 && l.Text is "1" or "2" or "3" :
                l.Text is "1人出击" or "2人出击" or "3人出击")
            .Select(l => l.Text[0] - '0').Distinct().ToArray();
        return numbers.Length == 1 ? numbers[0] : null;
    }

    internal static async Task<OcrDocument> FocusAsync(PixelFrame frame, OcrDocument doc, ItemCatalog catalog, CancellationToken ct)
    {
        if (!Settings(doc)) return doc;
        // Do not retain the contents of any password entry in the OCR document.
        doc = doc with { Lines = [.. doc.Lines.Where(l => l.Bounds.Center.Y < .36 || l.Bounds.Center.X > .61)] };
        if (frame.Height < 720 || Math.Abs((double)frame.Width / frame.Height - 16d / 9) > .025) return doc;
        var digit = await Task.Run(() => WeaponTextReader.TryRead(frame, Numeral, catalog, digits: true), ct);
        return digit is { Text: "1" or "2" or "3" } ? doc with { Lines = doc.Lines.Add(digit) } : doc;
    }

    internal void Observe(PixelFrame frame, OcrDocument doc, Preparation scene)
    {
        if (doc.Target != frame.Target || doc.CapturedAt != frame.CapturedAt || doc.FrameRevision != frame.Revision) return;
        if (frame.Target != _source)
        {
            _source = frame.Target;
            if (_revision != 0) GaolAgreed = false;
            _revision = 0; _seen = default; _candidate = Observed = null;
        }
        if (frame.Revision <= _revision || frame.CapturedAt <= _seen) return;
        var previous = _seen;
        _revision = frame.Revision;
        _seen = frame.CapturedAt;
        if (scene != Preparation.Departure || !Departure(doc) || Number(doc) is not { } count)
        {
            _candidate = null;
            return;
        }
        if (Observed != count)
        {
            if (ManualTeam is null) GaolAgreed = false;
            Observed = null;
        }
        if (_candidate == count && (frame.CapturedAt - previous).TotalSeconds is >= .05 and <= 3) Observed = count;
        _candidate = count;
    }
}
