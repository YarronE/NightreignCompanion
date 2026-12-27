using System.Collections.Immutable;
using NightreignCompanion.Vision;

if (args.Length == 2 && args[0] == "--validate-catalog")
{
    var loaded = ItemCatalog.Load(File.ReadAllText(args[1]));
    if (!loaded.IsValid) { foreach (var error in loaded.Errors) Console.Error.WriteLine(error); return 1; }
    Console.WriteLine($"VALID weapons={loaded.Catalog!.Weapons.Length} effects={loaded.Catalog.Effects.Length} build={loaded.Catalog.Build ?? "unknown"} fingerprint={loaded.Catalog.SourceFingerprint}");
    return 0;
}

var passed = 0; var failed = 0;
void Check(string name, Action action) { try { action(); passed++; Console.WriteLine($"PASS {name}"); } catch (Exception error) { failed++; Console.Error.WriteLine($"FAIL {name}: {error.Message}"); } }
static void Require(bool condition, string message = "Unexpected behavior") { if (!condition) throw new Exception(message); }
static void Throws(Action action) { try { action(); throw new Exception("Expected validation failure"); } catch (ArgumentException) { } }
var epoch = DateTimeOffset.Parse("2026-10-25T10:00:00+00:00", System.Globalization.CultureInfo.InvariantCulture);
var target = new CaptureIdentity("synthetic-window", "Synthetic test surface", 123, 100, 100, 1);
var profile = new SceneProfile
{
    Id = "synthetic-profile", StableFrames = 3, CloseStableFrames = 2, SelectionStableFrames = 2, MaximumAgeSeconds = 2, MinimumFrameSpacingSeconds = .05,
    Anchors = [new() { Scene = VisionScene.Map, Region = new(0, 0, 1, .15), Keywords = ["地图"] }, new() { Scene = VisionScene.Loot, Region = new(0, 0, 1, .15), Keywords = ["战利品"] }, new() { Scene = VisionScene.Inventory, Region = new(0, 0, 1, .15), Keywords = ["背包"] }, new() { Scene = VisionScene.Gameplay, Region = new(0, 0, 1, .15), Keywords = ["生命"] }],
    SelectedItemNameRegion = new(.2, .2, .7, .15), SelectedItemAffixRegion = new(.2, .4, .7, .4),
    InventoryRegions = [new("visible-row", new(.2, .2, .7, .15), new(.2, .4, .7, .4))]
};
CatalogEntry Weapon(string id, string name, string family) => new() { Id = id, Name = name, Family = family, Aliases = [name], VerifiedAliases = [name], LabelKind = "synthetic", Source = new("invented-test-table", 1) };
var sword = Weapon("100", "测试长剑", "greatsword"); var bow = Weapon("200", "测试弓", "bow");
var effect = Weapon("e1", "测试火词条", "not-a-weapon");
var catalog = new ItemCatalog("synthetic-not-game", "synthetic-fixture", [sword, bow], [effect]);
PixelFrame Frame(long revision, CaptureIdentity? identity = null, double? seconds = null) => new(100, 100, 400, new byte[40000], revision, epoch.AddSeconds(seconds ?? revision * .1), identity ?? target);
ImmutableArray<OcrLine> Lines(string marker, string? weapon = null, string? affix = null) => [.. (string.IsNullOrEmpty(marker) ? Array.Empty<OcrLine>() : [new OcrLine(marker, new(.1, .02, .3, .05))]), .. (weapon is null ? Array.Empty<OcrLine>() : [new OcrLine(weapon, new(.3, .22, .4, .08))]), .. (affix is null ? Array.Empty<OcrLine>() : [new OcrLine(affix, new(.3, .45, .4, .08))])];
VisionUpdate Observe(VisionCoordinator coordinator, long revision, string marker, string? weapon = null, string? affix = null, double? seconds = null)
{
    var frame = Frame(revision, seconds: seconds); return coordinator.Process(frame, new(target, revision, frame.CapturedAt, Lines(marker, weapon, affix)), frame.CapturedAt.AddMilliseconds(10));
}
VisionCoordinator Coordinator(SceneProfile? selected = null) { var coordinator = new VisionCoordinator(selected ?? profile, catalog); coordinator.SetTarget(target); return coordinator; }

Check("pixel frame owns a defensive snapshot", () => { var pixels = new byte[40000]; var frame = new PixelFrame(100, 100, 400, pixels, 1, epoch, target); pixels[0] = 255; Require(frame.Bgra.Span[0] == 0); });
Check("invalid buffer and source dimensions rejected", () => { Throws(() => new PixelFrame(100, 100, 399, new byte[39900], 1, epoch, target)); Throws(() => new PixelFrame(100, 100, 400, new byte[40000], 1, epoch, target with { ClientWidth = 200 })); });
VisionUpdate CursorRead(VisionCoordinator c, int revision, string? slot, string? name = "测试弓", double? at = null)
{
    var f = Frame(revision, seconds: at);
    return c.Process(f, new(target, revision, f.CapturedAt, Lines("背包", name)), f.CapturedAt.AddMilliseconds(10), slot);
}
Check("two spaced matching scene, physical cell and detail observations can agree together", () =>
{
    var c = Coordinator(profile with { StableFrames = 2 });
    Require(CursorRead(c, 1, "list-0") is { SelectedWeapon: null, ConfirmedInventorySlot: null, Inventory.Length: 0 });
    Require(CursorRead(c, 2, "list-0") is { SelectedWeapon.CatalogId: "200", ConfirmedInventorySlot: "list-0" });
    Require(CursorRead(c, 3, "list-1").SelectedWeapon == null);
    Require(CursorRead(c, 4, "list-1").ConfirmedInventorySlot == "list-1");
});
Check("a click between counted frames cannot donate a fingerprint to a different weapon or slot", () =>
{
    var c = Coordinator(profile with { StableFrames = 2, MinimumFrameSpacingSeconds = .1 });
    CursorRead(c, 1, "list-0");
    Require(CursorRead(c, 2, "list-1", at: .125).SelectedWeapon == null);
    Require(CursorRead(c, 3, "list-0").ConfirmedInventorySlot == null);
    Require(CursorRead(c, 4, "list-0", "测试长剑").SelectedWeapon == null);
    Require(CursorRead(c, 5, "list-0", "测试长剑").ConfirmedInventorySlot == "list-0");
    c.ResetSelection();
    Require(CursorRead(c, 6, "list-0", "测试长剑").ConfirmedInventorySlot == null);
});
Check("scene threshold, a lost cursor and a rejected frame still block pending inventory", () =>
{
    var c = Coordinator();
    CursorRead(c, 1, "list-3");
    Require(CursorRead(c, 2, "list-3") is { SelectedWeapon: null, Inventory.Length: 0 });
    Require(CursorRead(c, 3, null).ConfirmedInventorySlot == null);
    Require(CursorRead(c, 4, "list-3").SelectedWeapon == null);
    Require(!CursorRead(c, 4, "list-3").Accepted);
    Require(CursorRead(c, 5, "list-3").ConfirmedInventorySlot == null);
    Require(CursorRead(c, 6, "list-3").ConfirmedInventorySlot == "list-3");
    Require(CursorRead(c, 7, "list-9").ConfirmedInventorySlot == null);
});
Check("map requires consecutive distinct stable frames", () => { var c = Coordinator(); Require(!Observe(c, 1, "地图").MapIsOpen && !Observe(c, 2, "地图").MapIsOpen && Observe(c, 3, "地图").MapIsOpen); });
Check("map loss immediately suppresses geometry", () => { var c = Coordinator(); Observe(c, 1, "地图"); Observe(c, 2, "地图"); Observe(c, 3, "地图"); var loss = Observe(c, 4, ""); Require(!loss.MapIsOpen && loss.SuppressOverlay); Require(Observe(c, 5, "").StableScene == VisionScene.Unknown); });
Check("results title enters stable results and suppresses map loot and inventory inference", () => { var resultsProfile = profile with { Anchors = profile.Anchors.Add(new SceneAnchor { Scene = VisionScene.Results, Region = new(.03, .02, .2, .1), Keywords = ["战果"], ExactLine = true }) }; var c = Coordinator(resultsProfile); for (var r = 1; r <= 3; r++) Observe(c, r, "地图"); VisionUpdate result = new(); for (var r = 4; r <= 6; r++) { var frame = Frame(r); result = c.Process(frame, new(target, r, frame.CapturedAt, [new("战果", new(.04, .03, .1, .05)), new("测试长剑", new(.3, .22, .4, .08))]), frame.CapturedAt); } Require(result.Accepted && result.RawScene == VisionScene.Results && result.StableScene == VisionScene.Results && !result.MapIsOpen && result.SuppressOverlay && !result.ShouldOpenLootAdvice && result.SelectedWeapon is null && result.Inventory.IsEmpty); });
Check("scene anchor outside its ROI does not match", () => { var c = Coordinator(); for (var r = 1; r <= 3; r++) { var frame = Frame(r); var update = c.Process(frame, new(target, r, frame.CapturedAt, [new("地图", new(.1, .6, .3, .1))]), frame.CapturedAt); Require(update.RawScene == VisionScene.Unknown); } });
Check("contradictory scene anchors remain unknown", () => { var frame = Frame(1); Require(VisionCoordinator.Classify(frame, Lines("地图 战利品"), profile) == VisionScene.Unknown); });
Check("high capture cadence still eventually satisfies stability spacing", () => { var c = Coordinator(); VisionUpdate result = new(); for (var r = 1; r <= 20; r++) result = Observe(c, r, "地图", seconds: r * .01); Require(result.MapIsOpen); });
Check("duplicate and out-of-order frames do not increase stability", () => { var c = Coordinator(); Observe(c, 1, "地图"); Require(!Observe(c, 1, "地图").Accepted); Require(!Observe(c, 2, "地图").MapIsOpen); });
Check("freshness timeout suppresses last map without new frames", () => { var c = Coordinator(); Observe(c, 1, "地图"); Observe(c, 2, "地图"); Observe(c, 3, "地图"); Require(!c.GetCurrent(epoch.AddSeconds(4)).MapIsOpen && c.GetCurrent(epoch.AddSeconds(4)).SuppressOverlay); });
Check("mismatched target/profile/frame OCR rejected", () => { var c = Coordinator(); var frame = Frame(1); Require(!c.Process(frame, new(target with { Generation = 2 }, 1, frame.CapturedAt, Lines("地图")), frame.CapturedAt).Accepted); Require(!c.Process(frame, new(target, 1, frame.CapturedAt, Lines("地图"), ProfileRevision: 2), frame.CapturedAt).Accepted); Require(!c.Process(frame, new(target, 2, frame.CapturedAt, Lines("地图")), frame.CapturedAt).Accepted); });
Check("stale and future-clock observations rejected", () => { var c = Coordinator(); var frame = Frame(1); Require(!c.Process(frame, new(target, 1, frame.CapturedAt, Lines("地图")), epoch.AddSeconds(5)).Accepted); Require(!c.Process(frame, new(target, 1, frame.CapturedAt, Lines("地图")), epoch.AddSeconds(-2)).Accepted); });
Check("source loss prevents late OCR from reactivating display", () => { var c = Coordinator(); Observe(c, 1, "地图"); c.LoseSource(); Require(!Observe(c, 2, "地图").Accepted); });
Check("loot only emits stable visible physical occurrence once", () => { var c = Coordinator(); VisionUpdate result = new(); for (var r = 1; r <= 4; r++) result = Observe(c, r, "战利品", "测试长剑", "测试火词条"); Require(result.ShouldOpenLootAdvice && result.SelectedWeapon!.CatalogId == "100"); Require(!Observe(c, 5, "战利品", "测试长剑", "测试火词条").ShouldOpenLootAdvice); });
Check("same item on a new confirmed loot visit emits again", () => { var c = Coordinator(); for (var r = 1; r <= 4; r++) Observe(c, r, "战利品", "测试长剑"); for (var r = 5; r <= 7; r++) Observe(c, r, "生命"); VisionUpdate result = new(); for (var r = 8; r <= 11; r++) result = Observe(c, r, "战利品", "测试长剑"); Require(result.ShouldOpenLootAdvice && result.LootOccurrenceId!.Contains("loot-2")); });
Check("temporary unknown frames do not create repeated physical loot", () => { var c = Coordinator(); for (var r = 1; r <= 4; r++) Observe(c, r, "战利品", "测试长剑"); Observe(c, 5, ""); Observe(c, 6, ""); VisionUpdate result = new(); for (var r = 7; r <= 10; r++) result = Observe(c, r, "战利品", "测试长剑"); Require(!result.ShouldOpenLootAdvice); });
Check("explicit pickup plus two accepted closed frames rearms identical loot", () => { var c = Coordinator(); VisionUpdate first = new(); for (var r = 1; r <= 4; r++) first = Observe(c, r, "战利品", "测试长剑"); Require(c.ConfirmLootPickup(first.LootOccurrenceId!, epoch.AddSeconds(.41))); Observe(c, 5, ""); Observe(c, 6, ""); VisionUpdate second = new(); for (var r = 7; r <= 10; r++) second = Observe(c, r, "战利品", "测试长剑"); Require(second.ShouldOpenLootAdvice && second.LootOccurrenceId != first.LootOccurrenceId && second.LootOccurrenceId!.Contains("loot-2", StringComparison.Ordinal)); });
Check("confirmed pickup plus one unknown frame does not rearm", () => { var c = Coordinator(); VisionUpdate first = new(); for (var r = 1; r <= 4; r++) first = Observe(c, r, "战利品", "测试长剑"); Require(c.ConfirmLootPickup(first.LootOccurrenceId!, epoch.AddSeconds(.41))); Observe(c, 5, ""); VisionUpdate second = new(); for (var r = 6; r <= 9; r++) second = Observe(c, r, "战利品", "测试长剑"); Require(!second.ShouldOpenLootAdvice && second.LootOccurrenceId == first.LootOccurrenceId); });
Check("repeated or stale closed frames cannot rearm a confirmed pickup", () => { var c = Coordinator(); VisionUpdate first = new(); for (var r = 1; r <= 4; r++) first = Observe(c, r, "战利品", "测试长剑"); Require(c.ConfirmLootPickup(first.LootOccurrenceId!, epoch.AddSeconds(.41))); Observe(c, 5, ""); Require(!Observe(c, 5, "").Accepted); var stale = Frame(6); Require(!c.Process(stale, new(target, 6, stale.CapturedAt, []), stale.CapturedAt.AddSeconds(10)).Accepted); VisionUpdate second = new(); for (var r = 7; r <= 10; r++) second = Observe(c, r, "战利品", "测试长剑"); Require(!second.ShouldOpenLootAdvice && second.LootOccurrenceId == first.LootOccurrenceId); });
Check("pickup acknowledgement rejects mismatched stale and duplicate occurrences", () => { var c = Coordinator(); VisionUpdate first = new(); for (var r = 1; r <= 4; r++) first = Observe(c, r, "战利品", "测试长剑"); Require(!c.ConfirmLootPickup("other-occurrence", epoch.AddSeconds(.41)) && !c.ConfirmLootPickup(first.LootOccurrenceId!, epoch.AddSeconds(10))); Require(c.ConfirmLootPickup(first.LootOccurrenceId!, epoch.AddSeconds(.41)) && !c.ConfirmLootPickup(first.LootOccurrenceId!, epoch.AddSeconds(.42))); });
Check("source reset cancels pickup-close acknowledgement state", () => { var c = Coordinator(); VisionUpdate first = new(); for (var r = 1; r <= 4; r++) first = Observe(c, r, "战利品", "测试长剑"); Require(c.ConfirmLootPickup(first.LootOccurrenceId!, epoch.AddSeconds(.41))); Observe(c, 5, ""); c.LoseSource(); c.SetTarget(target); for (var r = 6; r <= 9; r++) Observe(c, r, "战利品", "测试长剑"); Observe(c, 10, ""); VisionUpdate after = new(); for (var r = 11; r <= 14; r++) after = Observe(c, r, "战利品", "测试长剑"); Require(!after.ShouldOpenLootAdvice); });
Check("results followed by next map and loot cannot reuse previous outing occurrence", () => { var resultsProfile = profile with { Anchors = profile.Anchors.Add(new SceneAnchor { Scene = VisionScene.Results, Region = new(.03, .02, .2, .1), Keywords = ["战果"], ExactLine = true }) }; var c = Coordinator(resultsProfile); VisionUpdate first = new(); for (var r = 1; r <= 4; r++) first = Observe(c, r, "战利品", "测试长剑"); Require(c.ConfirmLootPickup(first.LootOccurrenceId!, epoch.AddSeconds(.41))); for (var r = 5; r <= 7; r++) { var frame = Frame(r); c.Process(frame, new(target, r, frame.CapturedAt, [new("战果", new(.04, .03, .1, .05))]), frame.CapturedAt); } Require(!c.ConfirmLootPickup(first.LootOccurrenceId!, epoch.AddSeconds(.71))); for (var r = 8; r <= 10; r++) Observe(c, r, "地图"); VisionUpdate next = new(); for (var r = 11; r <= 14; r++) next = Observe(c, r, "战利品", "测试长剑"); Require(next.ShouldOpenLootAdvice && next.LootOccurrenceId != first.LootOccurrenceId && next.LootOccurrenceId!.Contains("loot-2", StringComparison.Ordinal)); });
Check("transient selection cannot inherit stable loot or inventory and breaks A-B-A continuity", () =>
{
    foreach (var marker in new[] { "战利品", "背包" })
    {
        var c = Coordinator();
        for (var r = 1; r <= 4; r++) Observe(c, r, marker, "测试长剑");
        var transient = Observe(c, 5, marker, "测试弓", seconds: .41);
        Require(transient.SelectedWeapon is null && transient.LootOccurrenceId is null);
        Require(Observe(c, 6, marker, "测试长剑").SelectedWeapon is null);
        Require(Observe(c, 7, marker, "测试长剑").SelectedWeapon?.CatalogId == "100");
        Require(Observe(c, 8, marker, "测试弓").SelectedWeapon is null);
        Require(Observe(c, 9, marker, "测试弓").SelectedWeapon?.CatalogId == "200");
    }
});
Check("a long gap or rejected timestamp cannot confirm a previous observation", () =>
{
    var c = Coordinator();
    for (var r = 1; r <= 4; r++) Observe(c, r, "背包", "测试长剑");
    Require(Observe(c, 5, "背包", "测试长剑", seconds: 5).SelectedWeapon is null);
});
Check("changed visible candidate has its own stable fingerprint", () => { var c = Coordinator(); for (var r = 1; r <= 4; r++) Observe(c, r, "战利品", "测试长剑"); Require(!Observe(c, 5, "战利品", "测试弓").ShouldOpenLootAdvice); Require(Observe(c, 6, "战利品", "测试弓").ShouldOpenLootAdvice); });
Check("unrelated OCR stats inside broad name ROI do not create another loot occurrence", () => { var c = Coordinator(profile with { SelectedItemNameRegion = NormalizedRect.FullFrame }); VisionUpdate result = new(); for (var r = 1; r <= 6; r++) { var frame = Frame(r); var lines = Lines("战利品", "测试长剑").Add(new OcrLine(r <= 4 ? "攻击力 100" : "攻击力 120", new(.3, .32, .4, .05))); result = c.Process(frame, new(target, r, frame.CapturedAt, lines), frame.CapturedAt); if (r == 4) Require(result.ShouldOpenLootAdvice); if (r >= 5) Require(!result.ShouldOpenLootAdvice); } Require(result.SelectedWeapon!.NameEvidence.Length == 1 && result.SelectedWeapon.DisplayName == "测试长剑" && result.SelectedWeapon.NameEvidence[0].Text == "测试长剑"); });
Check("only visible verified affixes become observed rolls", () => { var c = Coordinator(); VisionUpdate result = new(); for (var r = 1; r <= 4; r++) result = Observe(c, r, "战利品", "测试长剑", "测试火词条"); Require(result.SelectedWeapon!.VisibleAffixes.Length == 1 && !result.SelectedWeapon.CompleteAffixCoverage && !result.SelectedWeapon.CompleteInventoryCoverage); });
Check("unknown actual affix preserved without pool completion", () => { var c = Coordinator(); VisionUpdate result = new(); for (var r = 1; r <= 4; r++) result = Observe(c, r, "战利品", "测试长剑", "不存在的词条"); Require(result.SelectedWeapon!.VisibleAffixes.IsEmpty && result.SelectedWeapon.UnknownAffixText.Single().Text == "不存在的词条"); });
Check("unrecognized weapon text stays unresolved", () => { var c = Coordinator(); VisionUpdate result = new(); for (var r = 1; r <= 4; r++) result = Observe(c, r, "战利品", "未经证实的名称"); Require(result.SelectedWeapon is not null && !result.SelectedWeapon.IsResolved && result.SelectedWeapon.CatalogId is null); });
Check("exact Unicode normalized alias preserves deterministic upgrade suffix", () => { var match = catalog.ResolveWeapon("测 试 长 剑 ＋ 3"); Require(match.Kind == CatalogMatchKind.Verified && match.Entry!.Id == "100" && match.VisibleUpgradeSuffix == "+3"); Require(catalog.ResolveWeapon("测试长剑+3 稀有").Kind == CatalogMatchKind.Unknown && catalog.ResolveWeapon("测试长剑+999").Kind == CatalogMatchKind.Unknown); });
Check("similar spelling is never promoted through fuzzy lookup", () => Require(catalog.ResolveWeapon("测试长刽").Kind == CatalogMatchKind.Unknown));
Check("duplicate aliases remain ambiguous IDs", () => { var ambiguous = new ItemCatalog(null, "test", [sword, sword with { Id = "101" }], []); Require(ambiguous.ResolveWeapon("测试长剑").Kind == CatalogMatchKind.Ambiguous); });
Check("explicit human choice overrides native ambiguity without changing original evidence", () => { var ambiguous = new ItemCatalog(null, "test", [sword, sword with { Id = "101", Source = new("other-native-row", 2) }, bow], []); var selected = ambiguous.WithConfirmedWeaponAlias("101", "测试长剑"); var match = selected.ResolveWeapon("测试长剑"); Require(match.Kind == CatalogMatchKind.Verified && match.Entry!.Id == "101" && match.HumanConfirmed); Require(ambiguous.ResolveWeapon("测试长剑").Kind == CatalogMatchKind.Ambiguous && selected.Weapons.Length == 3 && selected.Weapons[0].Aliases.Contains("测试长剑") && selected.Weapons[1].Source.Table == "other-native-row"); var cloned = selected.WithConfirmedWeaponAlias("200", "另一个实际名称"); Require(cloned.ResolveWeapon("测试长剑 +3").Entry!.Id == "101" && cloned.ResolveWeapon("测试长剑 +3").HumanConfirmed && cloned.ResolveWeapon("测试长剑 +3").VisibleUpgradeSuffix == "+3"); });
Check("tool annotations require explicit visible alias confirmation", () => { var tool = new ItemCatalog(null, "test", [sword with { VerifiedAliases = [], LabelKind = "tool_annotation" }], []); Require(tool.ResolveWeapon("测试长剑").Kind == CatalogMatchKind.Unverified); Require(tool.WithConfirmedWeaponAlias("100", "测试长剑").ResolveWeapon("测试长剑").Kind == CatalogMatchKind.Verified); });
Check("native catalog importer retains label source and unknown family", () => { var json = """{"schemaVersion":1,"build":null,"sourceFingerprint":"invented","weapons":[{"id":"1","nameZhHans":"测试物品","family":null,"aliases":["测试物品"],"labelKind":"native_localization","source":{"table":"test","physicalRow":3,"sourceId":"test-table"},"localizationSource":{"physicalRow":8,"sourceId":"test-fmg","textId":99}}],"effects":[]}"""; var loaded = ItemCatalog.Load(json); Require(loaded.IsValid && loaded.Catalog!.ResolveWeapon("测试物品").Kind == CatalogMatchKind.Verified && loaded.Catalog.Weapons[0].Family is null && loaded.Catalog.Weapons[0].LocalizationSource!.TextId == 99); Require(!ItemCatalog.Load(json.Replace("\"schemaVersion\":1", "\"schemaVersion\":2")).IsValid); });
Check("inventory pins confirmed observed row against newer OCR", () => { var c = Coordinator(); VisionUpdate result = new(); for (var r = 1; r <= 3; r++) result = Observe(c, r, "背包", "测试长剑"); var row = result.Inventory.Single(); Require(c.ConfirmInventorySlot("visible-row", row.Observed!.Fingerprint, 3)); var newer = Observe(c, 4, "背包", "测试弓").Inventory.Single(); Require(newer.Observed!.CatalogId == "200" && newer.Effective!.CatalogId == "100"); Require(!c.ConfirmInventorySlot("visible-row", row.Observed.Fingerprint, 3)); Require(!Observe(c, 2, "背包", "测试弓").Accepted); });
Check("target change clears inventory/source-bound state", () => { var c = Coordinator(); for (var r = 1; r <= 3; r++) Observe(c, r, "背包", "测试长剑"); c.SetTarget(target with { Generation = 2 }); Require(c.GetCurrent(epoch).Inventory.IsEmpty && !Observe(c, 4, "地图").Accepted); });
Check("per-scene name regions isolate inventory and loot details", () => { var adjusted = profile with { LootItemNameRegion = new(.6, .8, .3, .1) }; var c = Coordinator(adjusted); VisionUpdate result = new(); for (var r = 1; r <= 4; r++) result = Observe(c, r, "战利品", "测试长剑"); Require(result.SelectedWeapon is null && !result.ShouldOpenLootAdvice); });
Check("invalid recognition profiles rejected", () => { Throws(() => Coordinator(profile with { StableFrames = 1 })); Throws(() => Coordinator(profile with { LootItemNameRegion = new(-1, 0, .5, .5) })); });

var anchors = ImmutableArray.Create(new MapAnchor("a", new(.1, .1), new(.2, .2)), new MapAnchor("b", new(.9, .1), new(.8, .2)), new MapAnchor("c", new(.1, .9), new(.2, .8)));
var calibrated = MapCalibration.Create("actual-import-test", MapCoordinateSpace.KnownGameMap, target, NormalizedRect.FullFrame, anchors, 1);
var tracked = anchors.Select(anchor => new TrackedMapAnchor(anchor.Id, anchor.CapturedPoint)).ToImmutableArray();
GeometryProjection Project(MapCalibration calibration, ImmutableArray<TrackedMapAnchor>? observed = null, CaptureIdentity? identity = null, string mapId = "actual-import-test", long frameRevision = 1, bool stable = true) => calibration.Project(mapId, MapCoordinateSpace.KnownGameMap, identity ?? target, NormalizedRect.FullFrame, [new(.1, .1), new(.9, .9)], observed ?? tracked, frameRevision, 1, stable);
Check("three-point affine reconstructs known normalized transform", () => { Require(calibrated.IsValid); var point = calibrated.Calibration!.Transform(new(.5, .5)); Require(Math.Abs(point.X - .5) < 1e-9 && Math.Abs(point.Y - .5) < 1e-9); Require(Project(calibrated.Calibration).IsValid); });
Check("two-point calibration declares axis-aligned assumption", () => { var two = MapCalibration.Create("real-frame", MapCoordinateSpace.CurrentCapturedView, target, NormalizedRect.FullFrame, [anchors[0], anchors[2] with { MapPoint = new(.9, .9), CapturedPoint = new(.8, .8) }], 1); Require(two.IsValid && two.Calibration!.Mode == CalibrationMode.AxisAlignedTwoPoint); });
Check("synthetic coordinates never project over real captured map", () => Require(!MapCalibration.Create("synthetic-map", MapCoordinateSpace.SyntheticDiagram, target, NormalizedRect.FullFrame, anchors, 1).IsValid));
Check("collinear and mirrored calibrations rejected", () => { Require(!MapCalibration.Create("map", MapCoordinateSpace.KnownGameMap, target, NormalizedRect.FullFrame, [anchors[0], anchors[1], anchors[2] with { MapPoint = new(.5, .1) }], 1).IsValid); Require(!MapCalibration.Create("map", MapCoordinateSpace.KnownGameMap, target, NormalizedRect.FullFrame, [anchors[0], anchors[1] with { CapturedPoint = new(.1, .2) }, anchors[2]], 1).IsValid); });
Check("pan zoom or missing landmark invalidates old route", () => { var moved = tracked.SetItem(1, tracked[1] with { CapturedPoint = new(.85, .2) }); Require(!Project(calibrated.Calibration!, moved).IsValid && !Project(calibrated.Calibration!, []).IsValid); });
Check("view-lock token cannot override actual moved-landmark evidence", () => { var locked = MapCalibration.Create("actual-import-test", MapCoordinateSpace.KnownGameMap, target, NormalizedRect.FullFrame, anchors, 1, "explicit-view-lock").Calibration!; var moved = tracked.SetItem(1, tracked[1] with { CapturedPoint = new(.85, .2) }); Require(!locked.Project("actual-import-test", MapCoordinateSpace.KnownGameMap, target, NormalizedRect.FullFrame, [new(.1, .1), new(.9, .9)], moved, 2, 1, true, "explicit-view-lock").IsValid); });
Check("target map revision and unstable scene invalidation", () => { Require(!Project(calibrated.Calibration!, identity: target with { Generation = 2 }).IsValid); Require(!Project(calibrated.Calibration!, mapId: "other-map").IsValid); Require(!Project(calibrated.Calibration!, frameRevision: 0).IsValid); Require(!Project(calibrated.Calibration!, stable: false).IsValid); });
Check("map geometry clips only supplied adjacent segments", () => { var clipAnchors = ImmutableArray.Create(new MapAnchor("a", new(.25, .25), new(.1, .1)), new MapAnchor("b", new(.75, .75), new(.9, .9))); var c = MapCalibration.Create("clip", MapCoordinateSpace.KnownGameMap, target, new(.1, .1, .8, .8), clipAnchors, 1).Calibration!; var result = c.Project("clip", MapCoordinateSpace.KnownGameMap, target, new(.1, .1, .8, .8), [new(0, 0), new(1, 1)], [.. clipAnchors.Select(anchor => new TrackedMapAnchor(anchor.Id, anchor.CapturedPoint))], 1, 1, true); Require(result.IsValid && result.Segments.Length == 1 && Math.Abs(result.Segments[0].Start.X - .1) < 1e-9 && Math.Abs(result.Segments[0].End.X - .9) < 1e-9); });
Check("map header correlation requires nonconstant trained evidence", () => { Throws(() => TemplateCorrelation.Validate(new() { Region = NormalizedRect.FullFrame, Width = 2, Height = 2, Grayscale = [0, 0, 0, 0], TrainingIdentity = "test" })); var pixels = new byte[40000]; for (var y = 0; y < 100; y++) for (var x = 0; x < 100; x++) { var v = (byte)(x < 50 ? 0 : 255); var p = y * 400 + x * 4; pixels[p] = pixels[p + 1] = pixels[p + 2] = v; } var frame = new PixelFrame(100, 100, 400, pixels, 1, epoch, target); var template = new HeaderTemplate { Region = NormalizedRect.FullFrame, Width = 2, Height = 2, Grayscale = [0, 255, 0, 255], TrainingIdentity = "invented-pattern" }; Require(TemplateCorrelation.Match(frame, template) > .999); });

Check("equipment comparison uses the selected column only with comparison-screen evidence", () =>
{
    var comparison = profile with { RecognizeEquipmentComparison = true };
    ImmutableArray<OcrLine> lines = [new("装备中",new(.45,.18,.05,.02)), new("返回",new(.02,.93,.04,.02)),
        new("攻击",new(.72,.32,.03,.02))];
    Require(comparison.IsEquipmentComparison(lines) && !comparison.IsEquipmentComparison(lines.RemoveAt(1)));
    var region = comparison.DetailRegions(VisionScene.Inventory,lines).Name;
    Require(region.Contains(new(.75,.294)) && !region.Contains(new(.42,.294)));
});

MapViewLandmarks GoldMap(double scale, double shiftX, double shiftY, int count = 6, long generation = 1)
{
    const int width = 960, height = 540;
    var pixels = new byte[width * height * 4];
    NormalizedPoint[] points = [new(.63,.30), new(.72,.59), new(.86,.35), new(.84,.66), new(.76,.24), new(.65,.53)];
    foreach (var p in points.Take(count))
    {
        var cx = (int)((p.X * scale + shiftX) * width);
        var cy = (int)((p.Y * scale + shiftY) * height);
        for (var y = cy - 3; y <= cy + 3; y++)
        for (var x = cx - 3; x <= cx + 3; x++)
        {
            var i = (y * width + x) * 4;
            pixels[i] = 40; pixels[i+1] = 185; pixels[i+2] = 220;
        }
    }
    return MapViewLandmarks.Read(new(width,height,width*4,pixels,1,epoch,target with { ClientWidth=width, ClientHeight=height, Generation=generation }));
}
var overview = GoldMap(1,0,0);
var enlarged = GoldMap(1.25,-.18,-.1);
Check("independent landmarks recover zoom and pan in both directions", () =>
{
    var forward = overview.Register(enlarged);
    var back = enlarged.Register(overview);
    Require(forward is not null && back is not null);
    var start = new NormalizedPoint(.78,.5);
    var placed = forward!.Apply(start);
    var restored = back!.Apply(placed);
    Require(Math.Abs(placed.X-.795) < .004 && Math.Abs(placed.Y-.525) < .005
        && Math.Abs(restored.X-start.X) < .004 && Math.Abs(restored.Y-start.Y) < .005);
});
Check("unrelated capture generations and insufficient landmarks withhold a zoom transform", () =>
    Require(overview.Register(GoldMap(1,0,0,generation:2)) is null && overview.Register(GoldMap(1,0,0,count:3)) is null));
// Non-periodic height field. No saved pixels, graces or player icon.
MapViewLandmarks Terrain(double scale, double panX, double panY, int seed = 433, bool repeated = false)
{
    const int width = 1280, height = 720;
    var pixels = new byte[width * height * 4];
    var panel = MapViewLandmarks.Panel;
    var rng = new Random(seed);
    var field = Enumerable.Range(0, 128 * 128).Select(_ => rng.NextDouble() - .5).ToArray();
    double HeightField(double x, double y)
    {
        int fx = (int)Math.Floor(x), fy = (int)Math.Floor(y);
        var s = x - fx; var t = y - fy;
        var mask = repeated ? 7 : 127;
        double Sample(int u, int v) => field[(u & mask) + 128 * (v & mask)];
        return (1 - t) * ((1 - s) * Sample(fx, fy) + s * Sample(fx + 1, fy)) +
            t * ((1 - s) * Sample(fx, fy + 1) + s * Sample(fx + 1, fy + 1));
    }
    for (int y = (int)(panel.Y * height); y < (panel.Y + panel.Height) * height; y++)
    for (int x = (int)(panel.X * width); x < (panel.X + panel.Width) * width; x++)
    {
        var u = (((x + .5) / width - panel.Center.X) / scale - panX) / panel.Width;
        var v = (((y + .5) / height - panel.Center.Y) / scale - panY) / panel.Height;
        var n = repeated ? 32 : 13;
        var light = 126 + 145 * HeightField(u * n, v * n) + 82 * HeightField(u * n * 4, v * n * 4);
        int i = (y * width + x) * 4;
        pixels[i] = pixels[i + 1] = pixels[i + 2] = (byte)Math.Clamp(light, 0, 255);
    }
    return MapViewLandmarks.Read(new(width, height, width * 4, pixels, 1, epoch,
        target with { ClientWidth = width, ClientHeight = height }));
}
var terrain = Terrain(1, 0, 0);
foreach (var zoom in new[] { 1.0, 1.35, 2, 3.125, 4.15 })
    Check($"terrain registration follows a panned {zoom}x map without golden symbols", () =>
    {
        var detail = Terrain(zoom, .025, -.036);
        var forward = terrain.Register(detail);
        var back = detail.Register(terrain);
        Require(forward is not null && back is not null, $"missing registration {forward} / {back}");
        var center = MapViewLandmarks.Panel.Center;
        var q = new NormalizedPoint(center.X - .025, center.Y + .036);
        var placed = forward!.Apply(q);
        var restored = back!.Apply(placed);
        Require(Math.Abs(placed.X - center.X) < .004 && Math.Abs(placed.Y - center.Y) < .007 &&
            Math.Abs(restored.X - q.X) < .004 && Math.Abs(restored.Y - q.Y) < .007 &&
            Math.Abs(forward.Scale / zoom - 1) < .025, $"displaced registration {forward} / {back}");
        Require(terrain.Register(detail, forward) == forward, "static terrain drifted");
    });
Check("terrain registration rejects repeated tiles, unrelated maps and stale hints", () =>
{
    var wrong = Terrain(2, .025, -.036, 624);
    Require(terrain.Register(wrong, new(2, -.71, -.56)) == null, "stale transform was reused");
    Require(Terrain(1, 0, 0, repeated: true).Register(Terrain(2, .025, -.036, repeated: true)) == null, "ambiguous terrain");
});
Check("a partially visible route clips to the map panel", () =>
{
    var panel = MapViewLandmarks.Panel;
    var segment = MapCalibration.Clip(new(.75,.5), new(1.2,.5), panel);
    Require(segment is not null && Math.Abs(segment.End.X-panel.X-panel.Width) < .00001
        && MapCalibration.Clip(new(.96,.4),new(1.1,.5),panel) is null);
});

Check("orb selection excludes list names and declines ambiguous panels", () =>
{
    var orb = new SceneProfile();
    ImmutableArray<OcrLine> lines = [new("潜在能力",new(.1,.1,.1,.03)),new("列表里的弓",new(.12,.30,.09,.02)),
        new("选中的大剑",new(.62,.30,.12,.02)),new("攻击",new(.62,.34,.04,.02)),new("异常状态",new(.62,.38,.07,.02))];
    var area = orb.DetailRegions(VisionScene.Loot,lines);
    Require(area.Name.Contains(lines[2].Bounds.Center) && !area.Name.Contains(lines[1].Bounds.Center) && area.Affix.HasValue);
    Require(orb.DetailRegions(VisionScene.Loot,lines.RemoveAt(4)).Name==NormalizedRect.FullFrame
        && orb.DetailRegions(VisionScene.Loot,lines.Add(new("攻击",new(.35,.34,.04,.02)))).Name==NormalizedRect.FullFrame);
});
Check("switching orb rewards withdraws the previous occurrence and keeps effects in the selected panel", () =>
{
    var orbProfile = new SceneProfile { Id="orb-test", StableFrames=2, SelectionStableFrames=2,
        Anchors=[new() {Scene=VisionScene.Loot,Region=NormalizedRect.FullFrame,ExactLine=true,Keywords=["潜在能力"]}] };
    var vision = new VisionCoordinator(orbProfile,catalog); vision.SetTarget(target);
    VisionUpdate Read(int revision,string name, bool withEffect)
    {
        var frame = Frame(revision);
        ImmutableArray<OcrLine> lines=[new("潜在能力",new(.05,.1,.1,.03)),new("测试弓",new(.1,.31,.09,.02)),
            new(name,new(.62,.30,.12,.02)),new("攻击",new(.62,.34,.04,.02)),new("异常状态",new(.62,.38,.08,.02))];
        if (withEffect) lines=lines.Add(new("测试火词条",new(.62,.46,.10,.02)));
        return vision.Process(frame,new(target,revision,frame.CapturedAt,lines,orbProfile.Revision),frame.CapturedAt);
    }
    Read(1,"测试长剑",true); Read(2,"测试长剑",true);
    var a=Read(3,"测试长剑",true);
    Require(a.SelectedWeapon?.CatalogId=="100" && a.SelectedWeapon.VisibleAffixes.Length==1 && a.LootOccurrenceId is not null);
    var switching=Read(4,"测试弓",false);
    var b=Read(5,"测试弓",false);
    Require(switching.LootOccurrenceId is null && b.LootOccurrenceId is not null && b.SelectedWeapon?.CatalogId=="200"
        && b.SelectedWeapon.VisibleAffixes.IsEmpty && !vision.ConfirmLootPickup(a.LootOccurrenceId!,Frame(5).CapturedAt));
});

RelicObservationChecks.Run(Check);
Console.WriteLine($"{passed}/{passed + failed} vision acceptance checks passed. Invented OCR and pixels do not validate the game recognizer.");
return failed == 0 ? 0 : 1;
