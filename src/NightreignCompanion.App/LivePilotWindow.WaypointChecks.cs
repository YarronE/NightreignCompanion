using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private static void CheckWaypointTasks(Action<bool, string> check)
    {
        var at = DateTimeOffset.UtcNow;
        var player = new NormalizedPoint(.71, .55);
        var map = new LiveJourney
        {
            Circle = new(new(.75, .5), .12),
            Points = [new(PoiKind.GreatChurch, player), new(PoiKind.Fort, new(.66, .53)),
                new(PoiKind.Evergaol, new(.76, .50)), new(PoiKind.Evergaol, new(.82, .47)),
                new(PoiKind.Grace, new(.716, .515)), new(PoiKind.Church, new(.78, .40)),
                new(PoiKind.Evergaol, new(.62, .51))]
        };
        var ready = new JourneyNeeds(false, 4, 5, true, "弓", "", true, Solo: true, Target: 5)
            { PrioritizeGaol = true };
        var plain = map.Advance(player, ready, at);
        var task = WaypointCoach.At(plain, player);
        check(task?.Action.Contains("祭坛后") == true && task.Branch.Contains("要塞顶层") &&
            task.Alternative == 1 && !plain.Steps.Any(s => s.Name == "封印监牢"),
            "a great church suggests a chest, a specific in-circle fallback and no unearned prison");
        var reached = plain.Advance(player, ready, at.AddSeconds(.6));
        check(reached.Visited.Contains(0) && reached.Completed.IsEmpty && reached.Next != 0 &&
            WaypointCoach.At(reached, player)?.Action.Contains("钥匙") == true,
            "a search prompt survives the waypoint advancing without granting an item or a clear");
        var missed = reached.Mark(0, LiveJourney.SearchedWithoutKey).Advance(player, ready, at.AddSeconds(1));
        check(!missed.Steps.Any(s => s.Index == 0) && WaypointCoach.At(missed, player) is { Searched: 0 } after &&
            after.Action.Contains("没找到钥匙") && after.Reason.Contains("要塞") && !missed.Completed.Contains(0),
            "a missed chest retains the follow-up site without assuming a clear or repeating the search");
        var seen = new MapIconGuide.Direction(player, player, reached) { ReferencePlayer = player, LastPlayerAt = at, CircleAt = at };
        var closed = at.AddSeconds(12);
        var recall = WaypointCoach.RecentChest(seen, closed);
        check(!seen.CanGuideAt(closed) && recall is { Index: 0, Missed: false, Name: "大教堂" } &&
            recall.Task.Contains("祭坛后") && recall.FollowUp(true).Contains("赐福") && recall.FollowUp(false).Contains("要塞"),
            "the remembered task can outlast the compass but never borrows its direction");
        var empty = WaypointCoach.RecentChest(seen with { Journey = reached.Mark(0, LiveJourney.SearchedWithoutKey) }, closed);
        check(empty is { Index: 0, Missed: true } && empty.Task.Contains("跳过监牢") && !empty.Task.Contains("开宝箱"),
            "a failed chest leaves only the correction for that site while replanning is deferred");
        var fort = map.Points[1].Position;
        var heldBesideFort = seen with { Journey = map.Advance(fort, ready, at), ReferencePlayer = fort };
        check(WaypointCoach.RecentChest(heldBesideFort, closed) is { Index: 1 } fortRecall &&
            fortRecall.Task.Contains("顶层") && fortRecall.FollowUp(false).Contains("大教堂"),
            "a fort has a different chest and fallback from a great church");
        check(WaypointCoach.RecentChest(seen, at.AddSeconds(31)) == null && WaypointCoach.RecentChest(seen, at.AddSeconds(-1)) == null &&
            WaypointCoach.RecentChest(seen.PauseArrival(true), closed) == null &&
            WaypointCoach.RecentChest(seen with { NeedsBoundary = true }, closed) == null &&
            WaypointCoach.RecentChest(seen with { Journey = reached.Mark(0, "complete") }, closed) == null &&
            WaypointCoach.RecentChest(seen with { Journey = map.Advance(new(.5, .5), ready, at) }, closed) == null &&
            WaypointCoach.RecentChest(seen with { ReferencePlayer = map.Points[5].Position }, closed) == null &&
            WaypointCoach.RecentChest(seen with { ReferencePlayer = new(.72, .58) }, closed) == null,
            "expiry, invalidation, completed searches, a return and other sites do not offer a chest report");
        var blocked = map.Mark(1, "跳过").Advance(player, ready, at);
        check(WaypointCoach.At(blocked, player) is { Alternative: -1 } skip && !skip.Branch.Contains("要塞"),
            "a rejected fort is never suggested as a fallback");
        var key = ready with { HasStoneswordKey = true };
        var growth = key with { Level = 2, CanLevel = true, EstimatedLevel = true, Runes = 11302 };
        check(WaypointCoach.Progress(growth, true, false, false) is { } receipt &&
            receipt.Action.Contains("钥匙") && receipt.Why.Contains("赐福") && receipt.Why.Contains("3级") && receipt.Why.Contains("4级"),
            "a receipt in the field explains the affordable level and the prison milestone without a map");
        check(WaypointCoach.Progress(key, false, true, false) is { } gained && gained.Why.Contains("封印监牢") &&
            WaypointCoach.Progress(key with { Level = 3 }, false, true, false) is { } weak && weak.Why.Contains("清小怪"),
            "gaining the final level changes the conditional key guidance with no geometry");
        check(WaypointCoach.Progress(key with { Urgent = true }, true, false, false) is null &&
            WaypointCoach.Progress(key with { LowHealth = true }, true, false, false) is null &&
            WaypointCoach.Progress(ready, false, false, true) is { } refill && !refill.Action.Contains("圣杯"),
            "recovery and return preempt rewards, and a refill cannot establish a chalice");
        var manual = map.WithEndpoint(3).Advance(new(.69, .49), ready, at);
        check(manual.Endpoint == 3 && !manual.Steps.Any(s => s.Name == "封印监牢") &&
            manual.Reason.Contains("石剑钥匙") && manual.Steps.Any(s => s.Action.Contains("钥匙")),
            "a manually chosen prison is held as a goal while searching for its key");
        var unlocked = manual.Advance(new(.69, .49), key, at.AddSeconds(1));
        check(unlocked.Goal == 3 && unlocked.Steps.Count(s => s.Name == "封印监牢") == 1,
            "when ready a selected prison replaces all competing prison stops");
        var plan = reached.Advance(player, key, at.AddSeconds(1));
        check(plan.Next == 2 && plan.Steps.Count(s => s.Name == "封印监牢") == 1 &&
            plan.Steps[0].Why.Contains("遗物") && WaypointCoach.At(plan, player)?.Action.Contains("已拿") == true,
            "one observed key promotes one accessible prison and explains a matching relic");
        check(!plan.Advance(player, ready with { HasKey = true }, at.AddSeconds(2)).Steps.Any(s => s.Name == "封印监牢"),
            "a build weapon neither opens a prison nor keeps the route after key removal");
        foreach (var gate in new[] { key with { Level = 3 }, key with { HasWeapon = false },
            key with { Flasks = 1 }, key with { Level = null }, key with { LowHealth = true },
            key with { Urgent = true } })
            check(!plan.Advance(player, gate, at.AddSeconds(2)).Steps.Any(s => s.Name == "封印监牢"),
                "solo safety precondition suppresses a key detour " + WaypointCoach.KeyCondition(gate));
        var early = map.Advance(player, key with { Level = 2, Target = 5, CanLevel = true, EstimatedLevel = true, Runes = 11302 }, at);
        var note = WaypointCoach.At(early, player);
        check(early.Next == 4 && note?.Action.Contains("赐福") == true && note.Reason.Contains("4级") && note.Branch.Contains("3级") &&
            note.Alternative == 2, "the real low-level budget banks runes first and leaves a conditional prison landmark");
        var projection = new MapIconGuide.Direction(player, early.Destination, early) { ReferencePlayer = player };
        check(projection.ActionIndex == 0 && projection.Journey.Next != projection.ActionIndex, "complete-site controls follow the nearby site rather than the next leg");
        var (geometry, marks) = projection.Geometry(15);
        check(marks.Last().LandmarkOnly && marks.Last().Name.Contains("4级") && geometry.Segments.Length == early.Steps.Length,
            "a conditional prison is visually distinct and never has a connecting line");
        check((projection with { PlayerVisible = false }).Task == null && (projection with { NeedsBoundary = true }).Task == null,
            "browsing a remote map or losing the forecast suppresses local decision branches");
        var outside = map.Advance(new(.59,.50), key, at);
        check(outside.Returning && WaypointCoach.At(outside, player) == null && outside.Steps.All(s => s.Index != 6),
            "a nearby prison outside the circle cannot divert an escape");
        check(!map.WithCircle(null).Advance(player, key, at).Steps.Any(s => s.Name == "封印监牢"),
            "without a known perimeter there is no automatic prison detour");
        var regular = map.Points[5].Position;
        var basic = WaypointCoach.At(map.Advance(regular, ready, at), regular);
        check(basic?.Action.Contains("圣杯") == true && !basic.Action.Contains("钥匙"),
            "ordinary churches increase flasks and do not promise a key");
        var gaol = plan.Destination;
        var visited = plan.Advance(gaol, key, at.AddSeconds(2)).Advance(gaol, key, at.AddSeconds(3));
        check(visited.GaolVisitedWithKey && !visited.Steps.Any(s => s.Name == "封印监牢") &&
            WaypointCoach.At(visited, gaol)?.Action.Contains("解封") == true,
            "arriving reminds the player to unlock, without spending the same key twice");
        var renewed = visited.Advance(player, ready, at.AddSeconds(4)).Advance(player, key, at.AddSeconds(5));
        check(renewed.Steps.Any(s => s.Index == 3) && renewed.Steps.All(s => s.Index != 2),
            "a new key after removal can target another unvisited prison");
        check(Math.Abs(HudCompass.Wrap(359)) == 1 && HudCompass.Wrap(-359) == 1 &&
            HudCompass.Bearing(player, player with { X = .82 }) == 90 &&
            HudCompass.Bearing(player, player with { Y = .45 }) == 0,
            "geographic north, east and the compass wrap are independent of the camera");
        check(new FieldPin("赐福", "", "西南", null, false, "").Cue == "西南" &&
            new FieldPin("赐福", "", "西南", -17, false, "").Cue == "向左转",
            "an unreadable compass retains only an absolute map bearing");
    }

    private static void CheckKeyEvidence(Action<bool, string> check)
    {
        const int w = 2560, h = 1440;
        var identity = new CaptureIdentity("key", "fixture", 7, w, h);
        var at = DateTimeOffset.UtcNow;
        var pixels = new byte[w * h * 4];
        void Dot(int x, int y, byte b, byte g, byte r)
        {
            int i = (y * w + x) * 4;
            pixels[i] = b; pixels[i + 1] = g; pixels[i + 2] = r;
        }
        foreach (int y in new[] { 59, 83, 107 }) { Dot(222, y, 233, 233, 233); Dot(222, y+1, 233, 233, 233); }
        for (int y = 70; y < 106; y++) for (int x = 2240; x < 2247; x++) Dot(x, y, 233, 233, 233);
        // A grey diagonal with no crossguard must fail even with the right caption.
        void Line(int x, int y)
        {
            for (var v = y - 1; v <= y + 1; v++)
            for (var u = x - 1; u <= x + 1; u++) Dot(u, v, 64, 86, 89);
        }
        for (int y = 21; y < 121; y++) Line((int)Math.Round(2393 + .51 * (94 - y * .46)), (int)Math.Round(1195 + y * .51));
        PixelFrame Input(int rev, CaptureIdentity? target = null) =>
            new(w, h, w * 4, pixels, rev, at.AddMilliseconds(rev * 200), target ?? identity);
        check(ExpeditionHud.Visible(Input(1)) && !StoneswordKey.PickupIcon(Input(1)), "a diagonal alone cannot establish a key");
        for (int x = 50; x < 85; x++) Line((int)Math.Round(2393 + .51 * x), (int)Math.Round(1195 + .51 * (52 + .47 * (x - 51))));
        check(StoneswordKey.PickupIcon(Input(2)) && HudCompass.Heading(Input(2)) == null &&
            EvergaolDetector.Locate(Input(2)).Count == 0, "the shaped pickup is independent of compass and prison marks");
        var bag = new CarriedSupplies();
        void Read(int rev, VisionScene scene = VisionScene.Map, string label = "石 剑 钥 匙 × 1",
            bool wrongRegion = false, bool wrongSource = false)
        {
            var frame = Input(rev);
            var update = new VisionUpdate { RawScene = scene, StableScene = scene, Accepted = true, FrameRevision = rev };
            var doc = new OcrDocument(wrongSource ? identity with { Generation = 2 } : identity, rev, frame.CapturedAt,
                [new(label, wrongRegion ? ExpeditionHud.Level : StoneswordKey.Notice)]);
            bag.Observe(frame, update, doc, NormalizedRect.FullFrame);
        }
        bool Held(int rev) => bag.Active(identity, at.AddMilliseconds(rev * 200)).Contains(StoneswordKey.Name);
        Read(1, VisionScene.Loot); Read(2, VisionScene.Loot);
        Read(3, wrongRegion: true); Read(4, wrongRegion: true);
        Read(5, label: "其他道具"); Read(6, label: "其他道具");
        Read(7, wrongSource: true); Read(8); Read(8);
        check(!Held(8), "loot previews, other captions, stale sources and duplicate frames cannot grant the item");
        Read(9);
        check(Held(9) && !Held(310) && !bag.Active(identity with { Generation = 2 }, Input(10).CapturedAt).Any(),
            "pickup requires two independent readings and expires after 60 seconds or source change");
        bag.Dismiss(StoneswordKey.Name); Read(10); Read(11);
        check(!Held(11), "an explicit dismissal survives the same pickup notification");
        Read(12, label: ""); Read(13); Read(14);
        check(Held(14), "a genuinely new pickup can restore a dismissed item");
    }
}
