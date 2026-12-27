using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    // One outing, using the ordinary overlay entry with no lesson or saved state.
    // Names are guide examples. These constructed panels do not certify live OCR.
    private void CheckIroneyePlay(Action<bool, string> check)
    {
        ResetExpedition();
        ResetOrb();
        _coach.Enable(false);
        _runEndObserved = false;
        _settings = new() { Character = "铁眼", AutoRole = false, Nightlord = "三头野兽",
            Temporary = true, PreferredBuild = "异常弓", CandidateContext = "ground" };
        _owned.Clear();
        _autoRunes = true;
        _returnBy = null;
        _party.ManualTeam = false;
        var sim = new OutingFixture(this);
        var map = new LiveJourney
        {
            Circle = new(new(.73, .54), .12),
            Points = [new(PoiKind.Camp, new(.739, .55)), new(PoiKind.Grace, new(.69, .52)),
                new(PoiKind.Ruins, new(.763, .551), "圣"), new(PoiKind.Church, new(.78, .49))]
        };
        ObservedWeapon Item(string name, string family = "bow") => new()
        {
            DisplayName = name, CatalogId = "example-" + name, AliasVerified = true,
            WeaponFamily = family, Target = sim.Target, CapturedAt = sim.Now, Fingerprint = name
        };
        var basic = Item("铁之眼的弓");
        var holy = Item("黄金树弓");
        var snake = Item("蛇弓");
        var sword = Item("长剑", "straight_sword");
        BuildAdvice Build() => BuildGuide.Rank(RunSettings(), _owned);
        GameOverlayCard Offer(ObservedWeapon? item, bool inventory = false)
        {
            var menu = inventory ? VisionScene.Inventory : VisionScene.Loot;
            _mapDirection = null;
            _update = new() { Accepted = true, StableScene = menu, RawScene = menu,
                FrameRevision = _frame!.Revision, SelectedWeapon = item, LootOccurrenceId = inventory ? null : "a" };
            return GameCard(true);
        }
        GameOverlayCard Map()
        {
            sim.MapMoment(map);
            _update = new() { Accepted = true, StableScene = VisionScene.Map, RawScene = VisionScene.Map,
                FrameRevision = _frame!.Revision, MapIsOpen = true };
            return GameCard(true);
        }

        sim.Feed(2, 4, 5000);
        var opening = Map();
        check(opening.Route is [{ Index: >= 0 }, ..] && opening.Detail.Contains("黄金树弓") &&
            opening.Detail.Contains("三头野兽") && opening.Coach == null && _owned.Count == 0,
            "regular map ties a reachable first stop to the opponent and the bow without a collection");
        check(ObserveSlot("list-0", basic) && SetOwnedPosition("list-0", "主手"), "one confirmed starter can be the comparison baseline");
        var keep = Offer(sword);
        check(keep.Body.Contains("铁之眼的弓") && keep.Detail.Contains("远射"),
            "a plain melee drop explains why the player can keep the starter bow");
        var preview = Offer(holy);
        check(preview.Body.Contains("黄金树弓") && preview.Detail.Contains("圣伤") &&
            preview.Detail.Contains("三头野兽") && !Build().CounterReady && _owned.Count == 1,
            "the current reward names the advantage, without owning or equipping a preview");
        var cancel = Offer(null);
        check(!cancel.Body.Contains("黄金树弓") && !cancel.Detail.Contains("圣伤") &&
            Map().Detail.Contains("黄金树弓") && !Build().CounterReady,
            "when a selection disappears its advice goes away and the next map keeps the gap");
        var ambiguous = Offer(holy with { AliasVerified = false });
        check(!ambiguous.Body.Contains("优先") && ambiguous.Body.Contains("待确认") && !Build().CounterReady,
            "ambiguous weapon detail is never a replacement verdict");
        check(ObserveSlot("list-1", holy) && Build().CounterReady && Build().Switched &&
            _owned.Single(h => h.SlotId == "list-1").Position != "主手",
            "only a confirmed second cell closes the gap and it does not claim a hand");
        var held = Offer(holy, true);
        var equipped = Map();
        check(held.Detail.Contains("从异常弓转用圣弓") && equipped.Detail.Contains("黄金树弓") &&
            !equipped.Detail.Contains("留意黄金树弓") && _mapDirection!.Journey.DecisionNeeds?.CounterGoal == "",
            "the next map explains a real change of purpose and stops seeking the held counter");
        check(ObserveSlot("list-1", snake) && !Build().CounterReady && !Build().Switched &&
            Map().Detail.Contains("留意黄金树弓"), "losing the only counter restores the missing gear objective");
        sim.Feed(2, 4, 9000);
        var funded = Map();
        check(funded.Route?[0].Name == "赐福" && funded.Detail.Contains($"{1078:N0}"),
            "on the same map a higher wallet changes the action and reason without any advancement state");
        var readings = _readings;
        _readings = _readings with { RunesAt = sim.Now.AddSeconds(-3.7) };
        _replayClock = sim.Now.AddMilliseconds(450);
        check(RefreshIroneyeMap(ObservationTime) && _mapDirection!.Journey.DecisionNeeds?.Runes == null &&
            !GameCard(true).Detail.Contains($"{1078:N0}") && _mapDirection.Journey.Completed.Count == 0,
            "the normal map retires an older balance between OCR frames without clearing a site");
        _mapDirection = _mapDirection! with { CircleAt = sim.Now.AddSeconds(-5.9) };
        check(RefreshIroneyeMap(ObservationTime) && _mapDirection.NeedsBoundary &&
            !_mapDirection.Journey.HasNext, "an expired circle cannot keep a new first leg on the ordinary map");
        _readings = readings;
        _replayClock = sim.Now;
        Map();
        _returnBy = sim.Now.AddSeconds(12);
        var urgent = Offer(holy);
        check(urgent.Body.Contains("回圈") && !urgent.Detail.Contains("圣伤"), "urgent return replaces an optional gear decision");
        _returnBy = null;
        _settings = _settings with { CandidateContext = "shop" };
        check(Offer(holy).Body == "暂缓购买", "an item preview cannot stand in for a verified price");
        _quote = new(sim.Target, CurrentOccurrence!, holy.Fingerprint, 4000, 9000);
        var shop = Offer(holy);
        check(shop.Body.Contains("升级") && shop.Detail.Contains("圣伤") &&
            Offer(snake).Body == "暂缓购买" && _owned.Count == 2,
            "a matching quote protects the level budget and a new selection cannot borrow it");
        _coach.Enable(true);
        var original = _coach.InGame(sim.MapMoment(map));
        check(original.CanCorrect && _coach.Reject(original), "a disputed live price can be retired");
        ChangeCoach(false);
        var revised = Map();
        check(_coach.Corrected && !revised.Detail.Contains($"{1078:N0}") &&
            _mapDirection!.Journey.DecisionNeeds?.Runes == null && BudgetLine(RunSettings(), sim.Now) == "",
            "expanding the route does not restore the disputed upgrade math");
        _quote = new(sim.Target, _visionEpoch + ":a", holy.Fingerprint, 4000, 9000);
        var correctedShop = Offer(holy);
        check(correctedShop.Detail.Contains("5000") && !correctedShop.Detail.Contains($"{7922:N0}") &&
            !correctedShop.Body.Contains("升级费"), "a disputed level cost does not override a verified shop balance");
        ChangeCoach(true);
        check(_coach.Corrected, "returning to a single leg still honors the price correction");
        _coach.RestoreEstimate();
        ChangeCoach(false);
        check(!_coach.Corrected && Map().Detail.Contains($"{1078:N0}"), "an explicit reset can restore the calculation");
        _quote = null;
        _settings = _settings with { CandidateContext = "ground" };
        var group = new OrbReview(sim.Target);
        check(group.Add(sword) && group.Add(holy) && !group.Add(holy) &&
            !group.Add(holy with { Target = sim.Target with { Generation = 17 } }),
            "the current reward set coalesces duplicates and excludes another window");
        var better = ExpeditionBuild.Decide(sword, RunSettings(), _owned, false, group.Choices);
        check(better.Action.Contains("黄金树弓") && better.Reason.Contains("弱圣") &&
            group.Finish(sim.Target, null) && !RecordOrbAcquisition(group, sim.Target, holy, false) && _owned.Count == 2,
            "the group explains a better choice, and cancellation never changes the bag");
        var claim = new OrbReview(sim.Target);
        check(claim.Add(holy) && RecordOrbAcquisition(claim, sim.Target, holy, false) &&
            !RecordOrbAcquisition(claim, sim.Target, holy, false) && _owned.Count == 3 && Build().CounterReady,
            "explicit acquisition credits one bow once, with no extra copy from the highlighted alternative");
        check(ObserveSlot("list-2", holy) && _owned.Count == 3 &&
            _owned.Single(h => h.SlotId == "list-2").Position != "主手", "a later matching cell reconciles one unlocated reward");
        for (int i = 3; i < 6; i++) ObserveSlot("list-" + i, Item("备用" + i));
        var atCapacity = new OrbReview(sim.Target);
        var main = _owned.Single(h => h.Position == "主手");
        var black = Item("黑弓");
        var old = _owned.Single(h => h.SlotId == "list-5");
        check(atCapacity.Add(black) && !RecordOrbAcquisition(atCapacity, sim.Target, black, false) &&
            !atCapacity.Closed && _owned.Contains(main) && _owned.Count == 6,
            "a full bag requires the real outgoing item before accepting any replacement");
        check(RecordOrbAcquisition(atCapacity, sim.Target, black, false, old) && _owned.Count == 6 &&
            !_owned.Contains(old) && _owned.Contains(main) && Build().CounterReady,
            "a named spare can be replaced without losing the primary or the only counter");
        var iron = RunSettings() with { PreferredBuild = "", Nightlord = "unknown" };
        GearChoice Compare(ObservedWeapon w, LiveSettings? opt = null) => ExpeditionBuild.Decide(w, opt ?? iron, [main], false);
        check(Compare(Item("狮子大弓", "greatbow")).Reason.Contains("出手慢") &&
            Compare(Item("狮子大弓", "greatbow")).Reason.Contains("普通弓"),
            "a greatbow explains the long opening and why a regular bow still matters");
        check(Compare(snake, iron with { Nightlord = "碎身巨颚" }).Reason.Contains("中毒") &&
            !Compare(snake).Reason.Contains("三头野兽"), "poison and an unknown opponent have distinct reasons");
        check(Compare(Item("红木短弓")).Action.Contains("有没有箭雨"),
            "a carrier name prompts a skill check before attributing Arrow Rain");
        check(Compare(basic with { VisibleUpgradeSuffix = "+2" }).Action.Contains("同名") &&
            Compare(basic with { VisibleUpgradeSuffix = "+2" }).Reason.Contains("词条"),
            "a same-name preview cannot force a swap based on a visible suffix");
        var cost = holy with { UnknownAffixText = [new("降低血量上限", NormalizedRect.FullFrame, null)] };
        check(Compare(cost).Action.Contains("核对代价") &&
            !ExpeditionBuild.Decide(sword, iron, [main], false, [sword, cost]).Action.Contains("黄金树弓"),
            "a cost-bearing candidate is held for review even inside a reward comparison");
        check(!IroneyeAdvice.Applies(BuildGuide.Rank(iron with { Character = "追踪者" }, [])),
            "changing role retires every Ironeye-specific rule");
        _settings = _settings with { CandidateContext = "ground" };
        _owned.Clear();
        ResetExpedition();
        _coach.Enable(true);
        var clean = new OutingFixture(this);
        _settings = iron;
        clean.Feed(2, 3, null);
        var missing = _coach.InGame(clean.MapMoment(map));
        check(missing is { Leg.Index: >= 0 } && !missing.Detail.Contains($"{1078:N0}") && !missing.CanCorrect,
            "absence of a wallet does not suppress an otherwise valid route or revive an old price");
        _coach.Follow(GuideOwner.Friend);
        _coach.Pause(true);
        _coach.Finish();
        check(_coach.Owner == GuideOwner.Companion && !_coach.Paused && _coach.Recap == null &&
            _coach.Preference == CoachHelp.Direct && _coach.Meeting == null && _owned.Count == 0,
            "no lesson, prompt, agreement or inventory crosses a fresh outing");
        _coach.Enable(false);
    }
}
