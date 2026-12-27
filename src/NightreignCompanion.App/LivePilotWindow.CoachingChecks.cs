using System.Windows.Controls;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private sealed partial class ExpeditionBoard
    {
        internal string ConnectionLabel => _connection.Text;
    }

    private static void CheckCoaching(Action<bool, string> check)
    {
        var window = new LivePilotWindow(true, coachPreferences: new(null));
        try
        {
            window.CheckReadiness(check);
            window.CheckGuidance(check);
            window.CheckGuidanceReset(check);
            CheckSavedAssistance(check);
            CheckPractice(check);
            CheckCoachBoard(check);
        }
        finally { window.Close(); }
    }

    private sealed class OutingFixture(LivePilotWindow host)
    {
        private const int W = 1280, H = 720;
        internal readonly CaptureIdentity Target = new("coach", "synthetic", 7, W, H);
        private readonly byte[] _pixels = Hud();
        private long _revision;
        internal DateTimeOffset Now = DateTimeOffset.UtcNow;
        internal static readonly NormalizedPoint Here = new(.71, .55);
        internal readonly LiveJourney Map = new()
        {
            Circle = new(new(.75, .5), .12),
            Points = [new(PoiKind.GreatChurch, Here), new(PoiKind.Fort, new(.66, .53)),
                new(PoiKind.Evergaol, new(.76, .50)), new(PoiKind.Evergaol, new(.82, .47)),
                new(PoiKind.Grace, new(.716, .515)), new(PoiKind.Church, new(.78, .40)),
                new(PoiKind.Evergaol, new(.62, .51))]
        };
        private static byte[] Hud()
        {
            var pixels = new byte[W * H * 4];
            void Dot(int x, int y) => Array.Fill(pixels, (byte)233, 4 * (y * W + x), 3);
            foreach (int y in new[] { 30, 42, 54 }) { Dot(111, y); Dot(111, y + 1); }
            for (int y = 35; y < 53; y++) for (int x = 1120; x < 1124; x++) Dot(x, y);
            return pixels;
        }
        internal CoachMoment MapMoment(LiveJourney? basis = null, NormalizedPoint? player = null)
        {
            var here = player ?? Here;
            var shown = new MapIconGuide.Direction(here, here, basis ?? Map)
            {
                ReferencePlayer = here, LastPlayerAt = Now, CircleAt = Now
            };
            host._mapDirection = host._lastMapDirection = shown.Plan(host.JourneyState(host._frame!, host._document!), Now);
            var m = host.Moment(host.RunSettings(), host._frame!, host._document!, Now, true);
            return m;
        }
        internal LiveOwned Item(string position, string family = "bow") =>
            new(new ObservedWeapon { Target = Target, CatalogId = "synthetic-" + family, AliasVerified = true,
                WeaponFamily = family, DisplayName = "测试" + family, Fingerprint = family }, position, "list-1");

        internal JourneyNeeds Feed(int level, int? flasks, int? balance, int frames = 2)
        {
            for (int i = 0; i < frames; i++)
            {
                Now = Now.AddMilliseconds(300);
                var frame = new PixelFrame(W, H, W * 4, _pixels, ++_revision, Now, Target);
                var lines = new List<OcrLine> { new(level.ToString(), ExpeditionHud.Level) };
                if (flasks.HasValue) lines.Add(new(flasks.Value.ToString(), ExpeditionHud.Flasks));
                if (balance.HasValue) lines.Add(new(balance.Value.ToString(), ExpeditionHud.Wallet, .99));
                host._boundTarget = Target;
                host._frame = frame;
                host._document = new(Target, frame.Revision, Now, [.. lines]);
                host._replayClock = Now;
                host._update = new() { Accepted = true, RawScene = VisionScene.Gameplay, StableScene = VisionScene.Gameplay, FrameRevision = frame.Revision };
                host._preparation = Preparation.None;
                host.AcceptReadings(host._readings.Observe(frame, host._document, ""));
            }
            return host.JourneyState(host._frame!, host._document!);
        }
    }

    private void CheckReadiness(Action<bool, string> check)
    {
        var sim = new OutingFixture(this);
        _settings = new() { Character = "铁眼", AutoRole = false, Nightlord = GladiusPractice.Nightlord, Kit = [StoneswordKey.Name] };
        var mismatches = 0;
        var unknown = 0;
        var soloReady = 0;
        var total = 0;
        string? partyLabel = null;
        foreach (var party in new bool?[] { null, false, true })
        foreach (var level in new[] { 2, 3, 4 })
        foreach (var flasks in new int?[] { null, 0, 1, 4 })
        foreach (var hand in new[] { "", "位置待确认", "主手" })
        {
            _readings = new();
            _party = new() { ManualTeam = party };
            _owned.Clear();
            if (hand.Length > 0) _owned.Add(sim.Item(hand));
            var needs = sim.Feed(level, flasks, level == 2 ? 11302 : null);
            var route = sim.Map.Advance(OutingFixture.Here, needs, sim.Now);
            var prison = route.Steps.Any(s => s.Name == "封印监牢");
            var expected = party == false && level == 4 && flasks == 4 && hand == "主手";
            if (needs.CanTryGaol != expected || prison != expected) mismatches++;
            if (party == null && prison) unknown++;
            if (party == false && prison) soloReady++;
            if (party == null && partyLabel == null)
            {
                var opt = RunSettings();
                _board!.Render(opt, BuildGuide.Rank(opt, _owned), [.. _owned], null);
                partyLabel = _board.ConnectionLabel;
            }
            total++;
        }
        _party = new() { ManualTeam = false };
        _owned.Clear();
        _owned.Add(sim.Item("副手", "shield"));
        var shield = sim.Feed(4, 4, null);
        _showGladiusNotes = true;
        sim.Feed(3, 4, null);
        var loss = GameCard(true);
        check(total == 108 && mismatches == 0 && unknown == 0 && soloReady == 1 &&
            partyLabel!.Contains("人数待确认") && !shield.CanTryGaol && loss.Body.Contains("复活位置"),
            $"108 real planner inputs, unknown detours {unknown}, solo {soloReady}, unexpected {mismatches}, label {partyLabel}, shield {shield.CanTryGaol}, loss {loss.Body}");
        _party.ManualTeam = true;
        _party.GaolAgreed = true;
        _owned.Clear();
        _owned.Add(sim.Item("主手"));
        var agreed = sim.Feed(3, 2, null);
        check(agreed.CanTryGaol && !sim.Feed(3, 1, null).CanTryGaol &&
            !sim.Feed(3, null, null, 70).CanTryGaol, "known team needs consent and two recent flask uses");
        _party.ManualTeam = null;
        check(!_party.GaolAgreed && !sim.Feed(4, 4, null).CanTryGaol,
            "reverting to unknown size retires group consent");
        check(!ExpeditionBuild.MeetsLevel(3, 7) && !ExpeditionBuild.MeetsLevel(null, 7) &&
            !ExpeditionBuild.HasAttack([sim.Item("主手", "shield")], 7) &&
            ExpeditionBuild.HasAttack([sim.Item("主手")], 3), "main hand and minimum level are independent of ownership");
        _returnBy = DateTimeOffset.UtcNow.AddSeconds(5);
        check(GameCard(true).Body.Contains("停止绕路"), "a pending return still preempts orientation and reference notes");
    }
}
