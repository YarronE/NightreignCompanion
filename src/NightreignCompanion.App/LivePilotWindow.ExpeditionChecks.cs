using System.Collections.Immutable;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private static void CheckPreparation(Action<bool, string> check)
    {
        var at = DateTimeOffset.UtcNow;
        const int width = 1280, height = 720, stride = width * 4 + 8;
        var id = new CaptureIdentity("fixture", "preparation", 7, width, height);
        var pixels = new byte[height * stride];
        PixelFrame Frame() => new(width, height, stride, pixels, 1, at, id);
        OcrDocument Lines(params string[] words) => new(id, 1, at,
            [.. words.Select((word, i) => new OcrLine(word, new(.2, i == 1 ? .93 : .2, .4, .04)))]);
        var frame = Frame();
        Preparation Read(OcrDocument doc, VisionScene raw = VisionScene.Unknown, VisionScene stable = VisionScene.Unknown) =>
            PreparationReader.Read(frame, doc, raw, stable);
        var title = Lines("E L D E N  R I N G", "2025 Bandai Namco");
        check(Read(Lines("未达联机模式游玩所需的帧率", "改以脱机模式继续游玩", "确定")) == Preparation.SystemNotice &&
            Read(Lines("联机模式", "脱机模式", "确定")) == Preparation.None, "the offline warning suppresses guidance but ordinary network settings do not");
        check(Read(title) == Preparation.Title && Read(Lines("Elden Ring")) == Preparation.None &&
            Read(Lines("继续游戏")) == Preparation.None, "title recognition needs supporting text on the same frame");
        check(Read(Lines("遗物仪式", "训练场")) == Preparation.Facilities &&
            Read(Lines("遗物仪式")) == Preparation.None, "a single relic heading does not identify the hub menu");
        check(Read(Lines("59 FPS")) == Preparation.Quiet && Read(Lines()) == Preparation.Quiet &&
            Read(Lines("59 FPS", "打开宝箱")) == Preparation.None, "empty and FPS-only frames are quiet without muting useful text");
        check(Read(title with { FrameRevision = 2 }) == Preparation.None &&
            Read(title with { Target = id with { Generation = 2 } }) == Preparation.None &&
            Read(title with { CapturedAt = at.AddSeconds(-1) }) == Preparation.None,
            "foreign, stale and mistimed text cannot create preparation cues");
        void Band(int x, int y, int w, int h, bool blue = false)
        {
            for (var row = y; row < y + h; row++)
                for (var col = x; col < x + w; col++)
                    Array.Fill(pixels, (byte)(blue ? 42 : 192), row * stride + col * 4, blue ? 1 : 3);
        }
        Band(1229, 669, 3, 9);
        Band(1140, 670, 44, 10, true);
        frame = Frame();
        check(Read(Lines()) == Preparation.Quiet, "a dark strip with digits alone is not hub currency");
        Band(1120, 669, 2, 15);
        Band(1129, 670, 1, 6);
        frame = Frame();
        check(Read(Lines("58 FPS")) == Preparation.Roundtable, "the sparse hub currency mark survives scaling and row padding");
        var gate = new HubReturnGate();
        bool Seen(int rev, int millis, bool expedition = false, Preparation hint = Preparation.Roundtable, int generation = 1)
        {
            var identity = id with { Generation = generation };
            var sample = new PixelFrame(width, height, stride, pixels, rev, at.AddMilliseconds(millis), identity);
            var scene = expedition ? VisionScene.Map : VisionScene.Unknown;
            var update = new VisionUpdate { FrameRevision = rev, StableScene = scene, RawScene = scene, MapIsOpen = expedition, Accepted = true };
            return gate.Observe(sample, update, hint, expedition);
        }
        check(!Seen(1, 0) && !Seen(2, 500) && !Seen(3, 1000), "a hub visit before the first expedition map cannot clear a plan");
        check(!Seen(4, 1100, true) && !Seen(5, 1200) && !Seen(5, 1900) && !Seen(6, 2100) &&
            !Seen(7, 2600, hint: Preparation.Quiet) && !Seen(8, 3100) && !Seen(9, 3600),
            "isolated, repeated and interrupted hub frames cannot close a run");
        check(!Seen(10, 6500) && !Seen(11, 6900) && Seen(12, 7300) &&
            !Seen(13, 7700) && !Seen(14, 8100) && !Seen(15, 8500),
            "the gate requires a continuous return and then fires once");
        check(!Seen(16, 8700, true) && !Seen(17, 9100) && !Seen(18, 9500) &&
            !Seen(19, 9900, generation: 2), "a different window generation cannot complete the prior observation");
        check(LiveOcrPipeline.GroundCaption(frame) == null, "a blank ground caption has no alternate read");
        Band(238, 280, 24, 12);
        Band(371, 281, 11, 11);
        var crop = LiveOcrPipeline.GroundCaption(Frame());
        check(crop is { } name && name.X + name.Width > 382d / width && name.X + name.Width < 396d / width,
            "a scaled ground caption includes the farthest visible stroke and drops only the empty margin");
        Band(395, 281, 1, 11);
        check(LiveOcrPipeline.GroundCaption(Frame()) == null, "a clipped caption cannot justify a tighter OCR pass");
        check(Enum.GetValues<VisionScene>().Where(s => s != VisionScene.Unknown)
            .All(s => Read(title, s) == Preparation.None && Read(Lines(), VisionScene.Unknown, s) == Preparation.None &&
                Read(title, s, s) == Preparation.None), "raw and stable game scenes both take precedence over preparation hints");
    }

    private static void CheckInventoryCues(Action<bool, string> check)
    {
        // A blank screen with an artificial rectangle, no screenshot, asset or OCR dependency.
        var target = new CaptureIdentity("self", "inventory fixture", 33, 1920, 1080);
        var bytes = new byte[1920 * 1080 * 4];
        for (int y = 617; y <= 721; y++)
            for (int x = 315; x <= 407; x++)
                if (y is 617 or 721 || x is 315 or 407)
                    Array.Fill(bytes, (byte)200, (y * 1920 + x) * 4, 3);
        var at = DateTimeOffset.UtcNow;
        var bag = new CarriedSupplies();
        var title = new NormalizedRect(.378, .272, .18, .042);
        PixelFrame Read(int index, string text, VisionScene scene = VisionScene.Inventory)
        {
            var time = at.AddSeconds(.2 * index);
            var f = new PixelFrame(1920, 1080, 7680, bytes, index, time, target);
            var doc = new OcrDocument(target, index, time, [new(text, title)]);
            bag.Observe(f, new() { Accepted = true, RawScene = scene, StableScene = scene, FrameRevision = index }, doc, title);
            return f;
        }
        var one = Read(1, "圣油脂");
        check(InventoryCursor.Locate(one, true) == "item-2" && InventoryCursor.Locate(one) == null &&
            !bag.Active(target, one.CapturedAt).Any(), "a consumable cursor cannot become a weapon or assert a one-frame pickup");
        var two = Read(2, "圣 油 脂");
        check(bag.Selected(target, 2, two.CapturedAt) == "圣油脂" &&
            bag.Active(target, two.CapturedAt).SequenceEqual(["圣油脂"]) &&
            !bag.Active(target with { Generation = 3 }, two.CapturedAt).Any() &&
            !bag.Active(target, two.CapturedAt.AddSeconds(61)).Any(),
            "the same exact consumable on two physical observations is temporary and source-bound");
        var changed = Read(3, "毒油脂");
        check(!bag.Active(target, changed.CapturedAt).Any(), "replacing a consumable removes its previous contribution");
        var confirmed = Read(4, "毒油脂");
        check(bag.Active(target, confirmed.CapturedAt).SequenceEqual(["毒油脂"]), "a new repeated caption replaces the current item");
        bag.Dismiss("毒油脂");
        var repeated = Read(5, "毒油脂");
        check(!bag.Active(target, repeated.CapturedAt).Any(), "dismissed supplies stay dismissed during the same inspection");
        Read(6, "圣油脂", VisionScene.Loot);
        var candidate = Read(7, "圣油脂", VisionScene.Loot);
        check(!bag.Active(target, candidate.CapturedAt).Any(), "a visible candidate cannot become an owned consumable");
    }

    private static bool CheckMapEdges()
    {
        // Original single-pixel condition, including the two weak-edge cases,
        // negative differences, the last lane and a non-vector tail.
        const int width = 32, stride = 4 * width;
        var pixels = new byte[4 * stride];
        var green = new byte[4 * width];
        var random = new Random(813);
        for (int sample = 0; sample < 96; sample++)
        {
            random.NextBytes(pixels);
            random.NextBytes(green);
            int count = Math.Min(width, sample + 1);
            uint expected = 0;
            for (int col = 0; col < count; col++)
            {
                for (int row = 0; row < 4; row++)
                    pixels[row * stride + 4 * col + 1] = green[row * width + col];
                var dark = green[col];
                int edge = green[width + col] - dark;
                int other = green[3 * width + col] - green[2 * width + col];
                if (edge < 50 && other < 78 && (edge < 23 || dark > 110)) continue;
                expected |= 1u << col;
            }
            uint Mask(byte[] plane) => MapSymbolLibrary.EdgeMask(pixels, plane, 2 * stride, count, -2 * stride, -stride, 0, stride);
            if (Mask(green) != expected || Mask([]) != expected) return false;
        }
        return true;
    }

    private static void CheckMapShapes(Action<bool, string> check)
    {
        check(CheckMapEdges(), "block and fallback map gates preserve the original edge decision and pixel order");
        var source = new CaptureIdentity("self", "map fixture", 11, 1920, 1080);
        var pixels = new byte[1920 * 1080 * 4];
        for (int y = -9; y <= 9; y++)
            for (int x = -9; x <= 9; x++)
            {
                double radius = Math.Sqrt(x * x + y * y);
                int at = ((540 + y) * 1920 + 1440 + x) * 4;
                (int r, int g, int b) = radius < 1 || radius is >= 7.35 and < 8.7 ? (230, 200, 80) : (107, 75, 26);
                pixels[at] = (byte)b; pixels[at + 1] = (byte)g; pixels[at + 2] = (byte)r;
            }
        var frame = new PixelFrame(1920, 1080, 7680, pixels, 2, DateTimeOffset.UtcNow, source);
        var symbols = MapIconGuide.GraceSymbols(frame);
        check(symbols is [var position] && LiveJourney.Distance(position, new(.75, .5)) < .002,
            "the geometric grace detector works without any private templates");
        var previous = new MapIconGuide.Direction(new(.75, .5), new(.79, .5), new() { Circle = new(new(.75, .5), .1) });
        var clean = MapIconGuide.Empty();
        clean.Symbols = new([]);
        check(clean.Observe(frame, previous) == null, "a missing registration never drops the previous circle and emits a new plan");
    }

    private static void CheckExpeditions(Action<bool, string> pass)
    {
        var failures = new List<string>();
        void Check(bool ok, string label) { if (ok) pass(true, label); else failures.Add(label); }
        var id = new CaptureIdentity("test", "test", 22, 64, 36);
        var at = DateTimeOffset.UtcNow;
        ObservedWeapon Item(string name, string family = "bow") => new()
        {
            Target = id,
            DisplayName = name,
            WeaponFamily = family,
            CatalogId = name,
            Fingerprint = name,
            AliasVerified = true
        };
        LiveOwned Held(string name, string slot = "list-0") => new(Item(name), "位置待确认", slot);
        var iron = new LiveSettings { Character = "铁眼", Nightlord = "三头野兽" };
        var initial = Held("铁之眼的弓");
        var found = Held("黄金树弓", "list-1");
        var serpent = Held("蛇弓", "list-2");
        var draft = BuildGuide.Rank(iron, [initial]);
        Check(draft.Active.Spec.Name == "圣弓" && !draft.Active.HasKey && draft.MissingCounter == "圣" && draft.Active.HasFamily,
            "starter bow gives a provisional holy build, never a key or an active counter");
        Check(BuildGuide.Rank(iron, [initial, found]).Active is { HasKey: true, Key: "黄金树弓" } &&
            BuildGuide.Rank(iron, [initial, found]).CounterReady, "observed Erdtree Bow closes the counter and key gap");
        Check(BuildGuide.Rank(iron, [initial, serpent]).Active.Spec.Name == "异常弓" &&
              BuildGuide.Rank(iron, [initial, serpent]).MissingCounter == "圣", "a real key unlocks status without erasing another boss weakness");
        Check(BuildGuide.Rank(iron with { PreferredBuild = "持续射击", BuildLocked = true }, [found, serpent]).Active.Spec.Name == "持续射击",
            "player pin survives newly acquired competing keys");
        var forced = BuildGuide.Rank(iron with { PreferredBuild = "异常弓", BuildLocked = true }, [found, serpent]);
        var combination = ExpeditionBuild.Loadout(forced, [found, serpent], 12);
        Check(combination.Contains("先用蛇弓") && combination.Contains("对王备选黄金树弓"),
            "a confirmed boss option is kept alongside the player's selected key");
        var unknown = iron with { Nightlord = "" };
        Check(BuildGuide.Rank(unknown, [initial]).Active.Spec.Name == "持续射击" && BuildGuide.Rank(unknown, [initial]).Counter == "",
            "an unknown Nightlord leaves no inherited affinity");
        Check(BuildGuide.Rank(unknown with { Kit = ["圣油脂"] }, [initial]).Active.Spec.Name == "圣弓" &&
            BuildGuide.Rank(iron with { Kit = ["圣油脂"] }, [initial]) is { Temporary: true, CounterReady: false },
            "confirmed consumable selects a branch but remains temporary");
        Check(!BuildGuide.Rank(iron, [found with { Weapon = found.Weapon with { AliasVerified = false } }]).CounterReady,
            "unresolved weapon labels cannot close a counter");
        Check(BuildGuide.Rank(iron with { Nightlord = "碎身巨颚" }, [serpent]).CounterReady &&
              !BuildGuide.Rank(iron with { Nightlord = "碎身巨颚" }, [found]).CounterReady, "switching bosses re-evaluates the same bag");
        var sword = Item("骑士大剑", "greatsword");
        var jump = new LiveSettings { Character = "追踪者", CombatStyle = "跳跃攻击" };
        Check(BuildGuide.Rank(jump, [new(sword, "携带", "list-0"), new(sword, "携带", "list-0")]).Ranked.Single(o => o.Spec.Pair) is { HasKey: false } &&
            BuildGuide.Rank(jump, [new(sword, "携带", "list-0"), new(sword, "携带", "list-1")]).Active is { HasKey: true, Spec.Pair: true },
            "a pair depends on distinct equipment cells, not duplicate names");
        var pair = new LiveOwned[] { new(sword, "携带", "list-0"), new(sword, "携带", "list-1") };
        Check(ExpeditionBuild.Loadout(BuildGuide.Rank(jump, pair), pair, 12).Contains("× 2"),
            "the loadout pairs only independent observed cells");
        Check(BuildGuide.Builds.Select(b => b.Role).Distinct().Count() == 10 && BuildGuide.Builds.All(b =>
            BuildGuide.Rank(new LiveSettings { Character = b.Role, PreferredBuild = b.Name }, []).Active.Spec == b),
            "each role and build is independently selectable without an inventory");
        Check(BuildGuide.Starters.Keys.All(r => BuildGuide.Builds.Count(b => b.Role == r) >= 2) &&
              BuildGuide.Builds.SelectMany(b => b.KeyItems ?? []).All(BuildGuide.Supplies.ContainsKey),
            "every role has a real choice and key consumables are available in the run editor");
        var scholar = iron with { Character = "学者", CurrentLevel = 12 };
        var rapier = new LiveOwned(Item("学者的刺剑", "thrusting_sword"), "携带", "list-0");
        var pot = scholar with { Kit = ["圣水壶"] };
        var withPot = BuildGuide.Rank(pot, [rapier]);
        Check(BuildGuide.Rank(scholar, [rapier]).Active.Spec.Name == "异常刺剑" &&
              withPot is { Active.HeldItem: "圣水壶", Active.Spec.Name: "投壶支援", Temporary: true, CounterReady: false } &&
              BuildGuide.Rank(pot with { Kit = [] }, [rapier]).Active.Spec.Name == "异常刺剑",
            "a confirmed pot changes the build until consumed, without granting a permanent counter");
        var noPot = pot with { Kit = [], PreferredBuild = "投壶支援" };
        var town = new LiveJourney { Points = [new(PoiKind.Township, new(.56, .5))] };
        LiveJourney PlanPots(LiveSettings settings)
        {
            var branch = BuildGuide.Rank(settings, [rapier]);
            return town.Advance(new(.5, .5), JourneyNeeds.FromBuild(settings, branch, true, true, 12, 4, false), at);
        }
        Check(PlanPots(noPot).Steps is [{ Action: "找圣水壶" }] &&
              PlanPots(pot).Steps.All(t => t.Action != "找圣水壶") &&
              PlanPots(noPot with { Kit = ["圣水壶"], Nightlord = "征兆" }).Steps is [{ Action: "找雷电壶" }] &&
              PlanPots(noPot with { Nightlord = "unknown" }).Steps is [{ Action: "找投掷壶" }],
            "a pinned throwing style seeks a matching consumable only while missing, with a generic fallback");
        var undertaker = iron with { Character = "送葬者" };
        var hammer = new LiveOwned(Item("送葬者的铁锤", "hammer"), "携带", "list-0");
        var seal = new LiveOwned(Item("爪痕圣印记", "seal"), "携带", "list-1");
        var faith = BuildGuide.Rank(undertaker, [hammer, seal]);
        Check(BuildGuide.Rank(undertaker, [hammer]).Active.Spec.Name == "圣锤" &&
              faith is { Active.Spec.Name: "锤与祷告", MissingCounter: "圣" } &&
              ExpeditionBuild.Loadout(faith, [hammer, seal], 12).Contains("主手建议送葬者的铁锤，副手爪痕圣印记"),
            "an Undertaker seal complements the starter hammer without claiming a holy incantation");
        Check(ExpeditionBuild.Decide(initial.Weapon, iron, [initial], false, [initial.Weapon, found.Weapon]).Action.Contains("黄金树弓") &&
            !BuildGuide.Rank(iron, [initial]).CounterReady, "preview prioritizes key weapon without granting ownership");
        Check(ExpeditionBuild.Decide(found.Weapon, iron, Enumerable.Range(0, 6).Select(k => Held("长弓", "list-" + k)).ToArray(), false).Action.Contains("腾"),
            "a key does not silently override a full bag");
        var ring = new MapCircle(new(.75, .48), .126);
        var route = new LiveJourney
        {
            Circle = ring,
            Points = [
            new(PoiKind.Camp,new(.66,.50)),new(PoiKind.Grace,new(.686,.5)),
            new(PoiKind.Ruins,new(.714,.5),"圣"),new(PoiKind.Church,new(.743,.5)),
            new(PoiKind.Township,new(.776,.5)),new(PoiKind.Tunnel,new(.751,.56)),
            new(PoiKind.Ruins,new(.59,.5),"圣"),new(PoiKind.Grace,new(.637,.59)),
            new(PoiKind.Ruins,new(.708,.424),"中毒")
        ]
        };
        var need = new JourneyNeeds(false, 3, 1, true, "弓", "圣", true, BuildName: "圣弓", KeyGoal: "黄金树弓", Boss: "三头野兽", Target: 5);
        var player = new NormalizedPoint(.641, .5);
        var plan = route.Advance(player, need, at);
        var indices = plan.Steps.Select(s => s.Index).ToList();
        string ids = string.Join(",", indices);
        Check(indices.Count >= 3 && indices.Contains(2) && !indices.Contains(6) && indices.Distinct().Count() == indices.Count,
            "full itinerary includes the matching interior ruins and no outside POI (" + ids + ")");
        Check(indices.Contains(1) && indices.IndexOf(1) > 0 && plan.Readiness.Contains("差4级") && plan.Readiness.Contains("黄金树弓"),
            "rune source precedes a grace and the displayed shortfall includes keys and levels (" + ids + ")");
        var afterKey = plan.Advance(player, need with { HasKey = true, CounterGoal = "", ResolvedCounter = "黄金树弓" }, at.AddSeconds(1));
        Check(afterKey.Steps.All(s => s.Index != 4 && s.Index != 2) && afterKey.Steps.Any(s => s.Index == 1),
            "after obtaining the key, remove extra shopping, retain levelling");
        var changed = route.Advance(player, need with { Boss = "碎身巨颚", CounterGoal = "中毒", BuildName = "异常弓", KeyGoal = "蛇弓" }, at);
        Check(changed.Steps.Any(s => s.Index == 8 && s.Action.Contains("中毒")), "changing matchup reroutes to a different observed affinity");
        var statusBuild = BuildGuide.Rank(iron with { PreferredBuild = "异常弓" }, [initial]);
        var statusNeeds = JourneyNeeds.FromBuild(iron, statusBuild, true, true, 1, 3, false);
        var styleRoute = route.Advance(player, statusNeeds, at);
        Check(styleRoute.Steps.Any(s => s.Index == 8 && s.Action.Contains("中毒")) &&
            styleRoute.Steps.Any(s => s.Index == 2) && statusNeeds.CounterGoal == "圣",
            "a pinned poison style affects the route independently of the holy matchup");
        var openingChoice = new LiveJourney
        {
            Points = [new(PoiKind.Township, new(.65, .50)), new(PoiKind.Ruins, new(.67,.50), "中毒"),
                new(PoiKind.GreatChurch, new(.67,.53)), new(PoiKind.Grace, new(.68,.54))]
        };
        var broke = openingChoice.Advance(player, need with { Runes = 0, Solo = true }, at);
        Check(broke.Next == 2 && broke.Reason.Contains("中毒遗迹") && broke.Reason.Contains("三头野兽弱圣") &&
            !broke.Steps.TakeWhile(s => s.Index != 3).Any(s => s.Index == 0),
            "a novice with no runes can see why the nearby poison site and shopping are lower priorities");
        var offMatch = openingChoice.Mark(2,"危险").Advance(player, need with { Runes = 0 }, at);
        Check(offMatch.Next == 1 && offMatch.Reason.Contains("圣对策另找") && !offMatch.Reason.Contains("留意圣属性"),
            "a mismatched glyph explains a farming stop without suggesting a guaranteed counter");
        var castle = new LiveJourney
        {
            Points = [new(PoiKind.Castle, new(.69,.5)), new(PoiKind.Camp, new(.73,.5)),
                new(PoiKind.Camp, new(.64,.66))]
        };
        var cautious = castle.Advance(player, need with { Solo = true }, at);
        Check(cautious.Next == 2 && !cautious.Steps.Any(s => s.Index == 0) &&
            !ExpeditionRoute.NearCastle(castle.Points[0].Position, player, [castle.Points[0].Position]),
            "a novice favours the comparable route outside the castle without penalizing escape");
        var fixedEnd = castle.WithEndpoint(1).Advance(player, need with { Solo = true }, at);
        Check(fixedEnd.Goal == 1 && fixedEnd.Reason.Contains("城堡"), "a requested risky destination remains explicit and warns about the castle");
        var walkedPast = (openingChoice with { ExploredSite = true, Visited = [2] })
            .Advance(player, need with { Runes = 0 }, at);
        Check(walkedPast.Next == 1 && walkedPast.Steps.All(s => s.Index != 0),
            "walking past a site with a fresh zero balance cannot finance a shop or level");
        var pin = route.Mark(2, "危险").Advance(player, need, at);
        Check(pin.Steps.All(s => s.Index != 2), "a dangerous POI disappears from all downstream legs");
        var atCamp = plan.Advance(plan.Destination, need, at.AddSeconds(.6)).Advance(plan.Destination, need, at.AddSeconds(1.3));
        Check(atCamp.Visited.Contains(plan.Next) && atCamp.Completed.IsEmpty && atCamp.Readiness.Contains("黄金树弓"),
            "physical arrival never acquires the projected equipment");
        var outside = route.Advance(new(.58, .48), need, at);
        Check(outside.Returning && outside.Steps.Length > 2 && outside.Steps.All(s => ring.Contains(s.Point)) && outside.Destination != ring.Center,
            "safe entry precedes a planned interior itinerary, not a direct trip to center");
        var smaller = new MapCircle(new(.737, .5), .035, true);
        var end = (plan with { Circle = smaller }).Advance(player, need, at.AddSeconds(1));
        Check(end.Returning && end.Steps.All(s => smaller.Contains(s.Point)), "moving blue ring constrains every waypoint");
        Check(plan.Advance(player, need with { Urgent = true }, at.AddSeconds(2)).Steps.IsEmpty &&
            outside.Advance(new(.58, .48), need with { Urgent = true }, at.AddSeconds(2)).Steps.Length == 1,
            "return reserve cancels detours both inside and outside");
        var urgent = need with { Urgent = true, LowHealth = true, Flasks = 0 };
        Check(!plan.Advance(player, urgent, at.AddSeconds(2)).HasNext &&
            outside.Advance(new(.58, .48), urgent, at.AddSeconds(2)).Steps is [{ Index: -1 }],
            "a recovery need cannot override the travel reserve");
        var shortRoute = new LiveJourney { Points = [new(PoiKind.Camp, new(.62, .5)), new(PoiKind.Grace, new(.92, .5))] };
        Check(shortRoute.Advance(new(.60, .5), need with { CanLevel = true }, at).Next == 0,
            "an unreachable grace cannot block a useful nearby camp");
        var earlyCash = plan.Advance(player, need with { CanLevel = true }, at.AddSeconds(2));
        Check(earlyCash.Next >= 0 && earlyCash.Points[earlyCash.Next].Kind == PoiKind.Grace,
            "enough confirmed runes prioritizes actual levelling");
        var supplied = need with { Level = 12, Target = 12, HasKey = true, Upgraded = true, CounterGoal = "", Flasks = 3 };
        var tooReady = route.Advance(player, supplied, at);
        Check(tooReady.Steps.Length == 1 && tooReady.Steps[0].Index == 3,
            "the ready loadout skips a needless pre-church grace and extra loot");
        var cashAgain = (route with { Visited = [1, 7] }).Advance(player, need with { CanLevel = true, Flasks = 1 }, at);
        Check(cashAgain.Next is 1 or 7, "an available level can reuse a visited grace even on a supply route");
        Check(BuildGuide.Rank(iron with { Kit = ["圣油脂"] }, [initial, serpent]).Active.Spec.Name == "异常弓",
            "temporary supplies do not displace a verified key on a tied matchup");
        var scaled = new MapIconGuide.Direction(player, plan.Destination, plan) { Mapping = new(1.1, -.075, -.05) };
        var center = new NormalizedPoint(.71, .5);
        var manual = scaled.MarkCircle(center, scaled.Mapping.Apply(new(.756, .5)));
        var bounded = manual?.Plan(need, at);
        Check(bounded is { ProjectedBoundary: not null, Journey.Returning: true } &&
            bounded.Journey.Steps.All(s => bounded.Journey.Circle!.Contains(s.Point)) &&
            scaled.MarkCircle(center, scaled.Mapping.Apply(new(.95, .5))) is null,
            "a drawn circle uses reference coordinates, clips the route and cannot enlarge the safe area");
        var expired = (scaled with { NeedsBoundary = true }).Plan(need, at);
        Check(!expired.Journey.HasNext && expired.ChooseEndpoint(scaled.Player) == null,
            "an expired ring hides the route until a new boundary is available");
        Check((expired with { NeedsBoundary = false }).Plan(need, at.AddSeconds(1)).Journey.HasNext,
            "the same ring can resume after a visibility timeout");
        var inspect = (scaled with { PlayerVisible = false, LastPlayerAt = at.AddMinutes(-1) }).Plan(need, at);
        var preview = inspect.Geometry(699);
        Check(inspect.Journey.Steps == plan.Steps && inspect.Journey.Near == -1 &&
            preview.Marks[0].Hidden && preview.Projection.Segments.Length == plan.Steps.Length - 1 &&
            inspect.ChooseEndpoint(plan.Destination) is null && inspect.MarkCircle(center, player) is null &&
            !inspect.Lead.Contains("附近") && inspect.Guidance.Contains("蓝色箭头"),
            "browsing a registered zoom preserves stops without a ghost origin, movement or arrival");
        Check(!inspect.Plan(need with { Urgent = true }, at).Journey.HasNext,
            "the return reserve cancels a zoom preview even without a fresh player");
        var interrupted = plan.Advance(plan.Destination, need, at.AddSeconds(1)).PauseArrival();
        Check(!interrupted.Advance(plan.Destination, need, at.AddSeconds(2)).Visited.Contains(plan.Next),
            "a missing observation breaks the dwell time for automatic visits");
        var timed = scaled with { LastPlayerAt = at, CircleAt = at };
        Check(timed.CanGuideAt(at.AddSeconds(5)) && !timed.CanGuideAt(at.AddSeconds(7)) &&
            !timed.PauseArrival(lost: true).CanGuideAt(at) && !timed.CanGuideAt(at.AddMilliseconds(-100)),
            "field bearings honor the same six-second circle lifetime as the map");
        Check(!inspect.Plan(need with { Flasks = 0 }, at).Journey.HasNext &&
            !inspect.Plan(need with { HasKey = true }, at).Journey.HasNext,
            "a new emergency or inventory change removes a stale preview");
        var broad = new MapCircle(new(.75, .48), .2, true);
        Check(!MapIconGuide.AcceptBlue(ring, broad, broad, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(.2), true) &&
            !MapIconGuide.AcceptBlue(ring, broad, broad, TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(.2), false) &&
            MapIconGuide.AcceptBlue(ring, broad, broad, TimeSpan.FromSeconds(9), TimeSpan.FromSeconds(.2), true) &&
            MapIconGuide.AcceptBlue(ring, ring with { Blue = true }, null, TimeSpan.Zero, TimeSpan.Zero, false),
            "a broad blue circle cannot erase a forecast unless the new overview is confirmed");
        var descriptive = new LiveJourney { Points = [new(PoiKind.Tower, new(.7, .5))] }.WithEndpoint(0).Advance(player, need, at);
        Check(descriptive.HasNext && !descriptive.Reason.Contains("遗物") && descriptive.Reason.Contains("终点"),
            "a manual tower without a growth relic must not claim a perk");
        var display = scaled.Geometry(700);
        Check(display.Marks.Length == plan.Steps.Length + 1 && display.Projection.Segments.Length == plan.Steps.Length &&
            display.Marks[^1].Point == scaled.Mapping.Apply(plan.Steps[^1].Point), "zoom applies to the last stop as well as the first one");
        var data = new RunReadings();
        RunReadings Observe(long n, int lv, string boss, double seconds)
        {
            var frame = new PixelFrame(64, 36, 256, new byte[64 * 36 * 4], n, at.AddSeconds(seconds), id);
            return data.Observe(frame, new(id, n, frame.CapturedAt, [new(lv.ToString(), new(.046, .041, .017, .027)), new("3", new(.107, .086, .019, .032))]), boss);
        }
        data = Observe(1, 1, "三头野兽", 0);
        Check(data.Level == null && data.Boss == "", "no single OCR frame asserts a level or a boss");
        data = Observe(2, 1, "三头野兽", .4);
        Check(data.Level == 1 && data.Boss == "三头野兽" && data.Flasks == 3, "matching adjacent observations populate HUD needs");
        data = Observe(3, 14, "", 1);
        data = Observe(4, 14, "", 10);
        Check(data.Level == 1, "a large gap cannot confirm a fleeting level");
        var persisted = System.Text.Json.JsonSerializer.Serialize(iron with { Kit = ["圣油脂"], PreferredBuild = "圣弓", BuildLocked = true, LevelOverride = 9 });
        Check(!persisted.Contains("Nightlord") && !persisted.Contains("Kit") && !persisted.Contains("PreferredBuild") && !persisted.Contains("BuildLocked") &&
              !persisted.Contains("LevelOverride"), "run facts cannot leak into saved defaults");
        var locked = route.WithEndpoint(4).Advance(player, need, at);
        Check(locked.Goal == 4 && locked.Steps.Length >= 3 && locked.Steps.Take(locked.Steps.Length - 1).Any(s => s.Index == 2)
            && locked.Steps.Any(s => s.Index == 1), "player destination reserves an end slot and routes through observed upgrades on the way");
        var movedCircle = (locked with { Circle = smaller }).Advance(player, need, at.AddSeconds(1));
        Check(movedCircle.Endpoint < 0 && movedCircle.Steps.All(s => s.Index != 4), "the manually chosen end cannot override a new unsafe circle");
        var snapped = scaled.ChooseEndpoint(scaled.Mapping.Apply(route.Points[4].Position));
        Check(snapped?.Endpoint == 4 && scaled.ChooseEndpoint(new(.3, .3)) is null, "right-click goals normalize through the same registered map transform");
        var stale = iron with { Nightlord = "unknown", ManualCounter = "fire", RouteFocus = "fire" };
        Check(BuildGuide.Rank(stale, [initial]).Counter == "", "unknown is explicit and must not inherit a previous counter");
        var plain = route with { Points = [new(PoiKind.Grace, new(.67, .5)), new(PoiKind.Ruins, new(.68, .5)), new(PoiKind.Ruins, new(.70, .5))] };
        var ready = need with { Level = 9, Target = 9, HasKey = true, Upgraded = true };
        var untagged = plain.Advance(player, ready, at);
        var learned = untagged with { Points = plain.Points.SetItem(2, plain.Points[2] with { Tag = "圣" }) };
        Check(learned.Advance(player, ready, at.AddSeconds(.4)).Steps.Any(s => s.Index == 2 && s.Action.Contains("圣对策")),
            "a newly recognized affinity re-ranks a stationary player even when point count is unchanged");
        var distant = new LiveJourney { Points = [new(PoiKind.Grace, new(.91, .49))] };
        Check(!distant.Advance(player, ready with { CounterGoal = "" }, at).HasNext &&
            distant.Advance(player, ready with { LowHealth = true }, at).HasNext,
            "a healthy, equipped player is never forced across the map just for a grace");
        var manualBow = initial.Weapon with { Fingerprint = "manual:" };
        var manualKey = found.Weapon with { Fingerprint = "manual:" };
        Check(ExpeditionBuild.Decide(manualBow, iron, [], false, [manualBow, manualKey]).Action.Contains("黄金树弓"),
            "two manual weapons without effects remain distinct comparison choices");
        CheckClientAndParty(Check);
        CheckHudBudget(Check);
        CheckPreparation(Check);
        CheckInventoryCues(Check);
        CheckMapShapes(Check);
        var pinned = new LivePilotWindow();
        try
        {
            pinned._boundTarget = id;
            Check(!pinned.CanRecord && !pinned.ConfirmKey("黄金树弓", id),
                "disconnected controls cannot record a key or stray items");
            var heldManual = found.Weapon with { Fingerprint = "manual:" + found.Weapon.CatalogId };
            pinned._owned.Add(new(heldManual, "主手", "manual:" + heldManual.CatalogId));
            Check(pinned.ObserveDetail(found.Weapon with { VisibleUpgradeSuffix = "+1" }) && pinned._owned is
                [{ Position: "主手", Weapon.VisibleUpgradeSuffix: "+1" }],
                "unlocated inventory evidence upgrades a unique manual entry without duplicating a weapon");
            Check(pinned.ObserveDetail(found.Weapon with { Fingerprint = "changed detail" }) &&
                pinned._owned is [{ Position: "位置待确认", PositionConfirmedAt: null }],
                "a subsequent change to inspected evidence clears the main hand");
            pinned._owned[0] = pinned._owned[0] with { Position = "主手" };
            Check(pinned.ObserveSlot("list-2", found.Weapon) && pinned._owned is [{ Position: "位置待确认", SlotId: "list-2" }],
                "an inconsistent first physical slot cannot inherit the hand of the prior detail");
            pinned._owned.Clear();
            pinned._settings = jump with { PreferredBuild = "双大剑跳劈" };
            pinned._boundTarget = id;
            pinned.ObserveSlot("list-0", initial.Weapon);
            Check(pinned.RunSettings().Character == "追踪者" && pinned.RunSettings().PreferredBuild == "双大剑跳劈",
                "auto-detection of a starting weapon cannot override a manual pin");
            pinned._settings = jump;
            pinned.ObserveSlot("list-0", initial.Weapon);
            Check(pinned.RunSettings().Character == "铁眼", "the shared inventory slot path infers a known starting weapon");
            pinned._settings = pinned._settings with { Kit = [BuildGuide.Materials[1]] };
            pinned._owned[0] = pinned._owned[0] with { Position = "主手", ConfirmedFire = true };
            pinned.ObserveSlot("list-0", initial.Weapon with { Fingerprint = "another copy" });
            Check(!pinned._owned[0].ConfirmedFire && pinned._owned[0].Position != "主手" &&
                !pinned._settings.Kit.Contains(BuildGuide.Materials[1]),
                "an identically named replacement does not inherit a hand assignment, fire or upgrade");
            pinned._lastMapDirection = scaled with { Journey = plan.Mark(2, "危险") };
            pinned._mapDirection = scaled;
            pinned.ClearLiveAdvice("expired test");
            Check(pinned._mapDirection == null && pinned._lastMapDirection?.Journey.Excluded.ContainsKey(2) == true,
                "same-source expiry hides stale geometry without forgetting exclusions");
            pinned._settings = iron with { LevelOverride = 1, Kit = ["圣油脂"], PreferredBuild = "圣弓" };
            pinned.ResetExpedition();
            Check(pinned.RunSettings() is { Nightlord: "", LevelOverride: null, PreferredBuild: "", BuildLocked: false, Kit.Count: 0 },
                "a new run resets the boss, build, level and held supplies together");
        }
        finally { pinned.Close(); }
        if (failures.Count > 0) throw new InvalidOperationException(string.Join("\n", failures));
    }
}
