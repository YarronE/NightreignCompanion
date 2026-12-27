using NightreignCompanion.Vision;
using NightreignCompanion.Data;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private static void CheckClientAndParty(Action<bool, string> check)
    {
        var build = new BundleBuild("42", "1.0", "17", new('a', 64), new('b', 64));
        check(InstalledClient.Matches(build, build) &&
            !InstalledClient.Matches(build, build with { SteamBuild = "43" }) &&
            !InstalledClient.Matches(build, build with { ExecutableSha256 = new('e', 64) }) &&
            !InstalledClient.Matches(build, build with { RegulationSha256 = new('d', 64) }) &&
            !InstalledClient.Matches(build, build with { ExecutableVersion = "1.01" }) &&
            !InstalledClient.Matches(build, build with { RegulationVersion = "18" }),
            "the installed client and source tables must match both hashes and every version");
        string acf = "\t\"buildid\"\t\t\"42\"\r\n";
        check(InstalledClient.Value(acf, "buildid") == "42" && InstalledClient.Value(acf + acf, "buildid") == "",
            "an ambiguous Steam build does not authorize local parameter use");
        var normal = new StaticArmory.Expedition(0, 0, 131050, 4, 0);
        var variant = normal with { Row = 9, Id = 10 };
        check(StaticArmory.SharedAffinity("三头野兽", [normal, variant], "圣") == "圣" &&
            StaticArmory.SharedAffinity("三头野兽", [normal, variant with { Affinity = 2 }], "圣") is null &&
            StaticArmory.SharedAffinity("三头野兽", [normal], "雷") is null &&
            StaticArmory.SharedAffinity("三头野兽", [normal with { Other = 2 }], "圣") is null &&
            StaticArmory.SharedAffinity("unknown", [normal], "圣") is null,
            "variants, annotations and the boss selection must agree before reporting a checked matchup");
        var source = new CaptureIdentity("solo", "fixture", 27, 128, 72);
        var at = DateTimeOffset.UtcNow;
        var departure = new OcrDocument(source, 1, at, [
            new("出 击", new(.075,.045,.03,.024)), new("目 标", new(.095,.12,.03,.028)),
            new("碎身巨颚", new(.04,.225,.114,.027)), new("三 头 野 兽", new(.34,.22,.064,.028)),
            new("有 利", new(.35,.26,.046,.022)), new("1 人 出 击", new(.478,.803,.062,.024))]);
        check(ExpeditionParty.Departure(departure) && ExpeditionParty.Highlight(departure) == "三头野兽" &&
            !ExpeditionParty.Departure(departure with { Lines = departure.Lines.RemoveAt(5) }) &&
            !ExpeditionParty.Departure(departure with { Lines = departure.Lines.RemoveAt(1) }) &&
            ExpeditionParty.Highlight(departure with { Lines = departure.Lines.RemoveAt(3) }) == "",
            "compact departure recognizes the party CTA and center preview without using the left boss list");
        var tracker = new ExpeditionParty();
        var pixels = new byte[128 * 72 * 4];
        void Feed(int rev, string number, string? extra = null, int generation = 1, int age = 0)
        {
            var id = source with { Generation = generation };
            var frame = new PixelFrame(128, 72, 512, pixels, rev, at.AddMilliseconds(300 * rev + age), id);
            var lines = new List<OcrLine>
            {
                new("出 击 人 数", new(.05, .236, .08, .032)), new("队 伍 联 机", new(.05, .29, .08, .027)),
                new("3人", new(.4,.45,.042,.034)), new(number, new(.403,.241,.028,.022))
            };
            if (extra != null) lines.Add(new(extra, ExpeditionParty.Numeral, .98));
            var doc = new OcrDocument(id, rev, frame.CapturedAt, [.. lines]);
            tracker.Observe(frame, doc, PreparationReader.Read(frame, doc, VisionScene.Unknown, VisionScene.Unknown));
        }
        Feed(1, "]人"); Feed(2, "]人");
        check(tracker.Observed == null, "a password count and ambiguous bracket cannot assert solo or team play");
        Feed(3, "1人"); Feed(3, "1人"); Feed(4, "1人", "2"); Feed(5, "1人");
        check(tracker.Observed == null, "replayed revisions and conflicting focused digits cannot confirm a party");
        Feed(6, "]人", "1");
        check(tracker.Observed == 1 && tracker.Team == false, "two independent labelled single-player readings change build ranking");
        tracker.ManualTeam = true;
        check(tracker.Disagrees && tracker.Team == true, "a deliberate party override wins against a conflicting observation");
        tracker.ManualTeam = null;
        Feed(7, "2人"); Feed(8, "2人", age: 4000);
        check(tracker.Observed == null, "a changed setting and a long pause invalidate the earlier party reading");
        Feed(9, "2人", age: 4100);
        check(tracker.Observed == 2 && tracker.Team == true, "duos use team-capable recommendations");
        Feed(10, "2人", generation: 2, age: 4200);
        check(tracker.Observed == null, "the new window has no party until it is independently confirmed");
    }

    private static void CheckHudBudget(Action<bool, string> check)
    {
        const int w = 1280, h = 720;
        var source = new CaptureIdentity("hud", "fixture", 7, w, h);
        var at = DateTimeOffset.UtcNow;
        var pixels = new byte[w * h * 4];
        void Dot(int x, int y) => Array.Fill(pixels, (byte)233, 4 * (y * w + x), 3);
        foreach (int y in new[] { 30, 42, 54 }) { Dot(111, y); Dot(111, y + 1); }
        for (int y = 35; y < 53; y++) for (int x = 1120; x < 1124; x++) Dot(x, y);
        var readings = new RunReadings();
        PixelFrame Feed(int revision, int level, int runes, double confidence = .99, int flasks = 3)
        {
            var f = new PixelFrame(w, h, w * 4, pixels, revision, at.AddMilliseconds(revision * 300), source);
            OcrDocument doc = new(source, revision, f.CapturedAt, [new(level.ToString(), ExpeditionHud.Level),
                new(flasks.ToString(), ExpeditionHud.Flasks), new(runes.ToString(), ExpeditionHud.Wallet, confidence)]);
            readings = readings.Observe(f, doc, "");
            return f;
        }
        var first = Feed(1, 1, 6900);
        Feed(1, 1, 6900);
        check(!readings.InField(first) && readings.Runes == null, "a duplicate snapshot cannot establish a run or balance");
        var second = Feed(2, 1, 6900);
        check(readings.InField(second) && readings.RecentRunes(second.CapturedAt, 1) == 6900 &&
            readings.RecentRunes(second.CapturedAt.AddSeconds(5), 1) is null &&
            readings.RecentRunes(second.CapturedAt, 2) is null, "a two-frame balance stays tied to one level and expires quickly");
        Feed(3, 1, 0);
        check(readings.Runes == null, "spending invalidates a high balance immediately");
        Feed(4, 1, 0);
        check(readings.Runes == 0 && RuneBudget.EstimateGap(1, 0) == 3698 && RuneBudget.EstimateGap(1, 3697) == 1 &&
            RuneBudget.EstimateGap(1, 3698) == 0 && RuneBudget.EstimateGap(15, 80000) is null &&
            RuneBudget.EstimateGap(null, 4000) is null && RuneBudget.EstimateGap(3, null) is null,
            "a zero balance differs from missing evidence and a capped level has no next cost");
        check(ExpeditionHud.CompleteWallet(72, 5) && ExpeditionHud.CompleteWallet(73, 5) &&
            !ExpeditionHud.CompleteWallet(72, 4) && !ExpeditionHud.CompleteWallet(72, 6) && !ExpeditionHud.CompleteWallet(66, 5),
            "the narrow first digit on a five-digit wallet survives without accepting a missing or added digit");
        check(RuneBudget.Affordable(1, 15000) == (3, 3380) && RuneBudget.Affordable(2, 11302) == (3, 3380) &&
            RuneBudget.Affordable(2, 7921) is null && RuneBudget.Affordable(14, 80000) == (15, 4642) &&
            RuneBudget.Affordable(15, 120000) is null && RuneBudget.Affordable(2, null) is null,
            "an estimate spends each level once and stops before an unknown or capped cost");
        Feed(5, 2, 3202);
        check(readings.LevelUpAt == default && readings.FlaskGainAt == default,
            "a first HUD and one new level digit cannot announce an upgrade");
        check(readings.Runes == null, "a level transition never carries the old purchasing power");
        Feed(6, 2, 7999, .72); Feed(7, 2, 7999, .72);
        check(readings.Runes == null, "a low-confidence wallet reading is not an upgrade signal");

        var host = new LivePilotWindow();
        try
        {
            host._boundTarget = source;
            host._runEndObserved = true;
            host._update = new() { Accepted = true, RawScene = VisionScene.Unknown, StableScene = VisionScene.Unknown };
            host._settings = new() { Character = "铁眼", Nightlord = "三头野兽" };
            host._frame = Feed(8, 2, 8000);
            host._update = host._update with { FrameRevision = host._frame.Revision };
            host._readings = readings;
            host.ObserveRunBoundary();
            check(!host._runEndObserved, "a sustained expedition HUD reopens recording without a map or inventory visit");
            host._frame = Feed(9, 2, 8000);
            host._readings = readings;
            var f = host._frame;
            OcrDocument doc = new(source, f.Revision, f.CapturedAt, []);
            var auto = host.JourneyState(f, doc);
            host._autoRunes = false;
            var manual = host.JourneyState(f, doc);
            check(auto is { EstimatedLevel: true, CanLevel: true } && !manual.CanLevel,
                "the screen budget can be disabled without disabling independent inventory readings");
            host._document = doc; host._replayClock = f.CapturedAt;
            check(readings.LevelUpAt == at.AddMilliseconds(1800) && host.GameCard(true).Body.Contains("升到2级") &&
                !RunReadings.RecentChange(readings.LevelUpAt, f.CapturedAt.AddSeconds(7)),
                "a two-frame level gain is announced without a map and never kept alive by repeated digits");
            Feed(10, 2, 7000, flasks: 4);
            check(readings.FlaskGainAt == default, "a single changed flask count cannot announce a refill");
            var more = Feed(11, 2, 7000, flasks: 4);
            check(readings.FlaskGainAt == more.CapturedAt && RunReadings.RecentChange(readings.FlaskGainAt, more.CapturedAt),
                "the HUD can report more charges independently of any site visit");
            Feed(12, 1, 0); var loss = Feed(13, 1, 0);
            check(readings.LevelLossAt == loss.CapturedAt && readings.LevelUpAt == default && readings.FlaskGainAt == default,
                "a level loss immediately retires positive progress cues");
            host._frame = loss;
            host._update = new() { Accepted = true, FrameRevision = loss.Revision, RawScene = VisionScene.Results, StableScene = VisionScene.Results };
            host.ObserveRunBoundary();
            check(host._runEndObserved && host._readings.Runes == null && host._settings.Nightlord == "",
                "a second results screen clears a HUD-only outing");
        }
        finally { host.Close(); }
    }
}
