using System.Collections.Immutable;
using System.IO;
using System.Windows;
using NightreignCompanion.Core;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private sealed partial class ExpeditionBoard
    {
        internal bool AccessibleLongRolls(OpeningChecklist plan)
        {
            var stone = plan.Slots[0]!;
            var slots = plan.Vessel.Slots.Select((color, i) => stone with
            {
                Color = color, Id = "review-" + i,
                Effects = [.. Enumerable.Repeat("使用初始武器时，先确认能否使用对应战技并核对完整限制条件", 3)]
            }).ToArray();
            ShowSlots(plan with { Slots = [.. slots] }, null, false, null);
            _checklistTitle.Text = "计划  ·  " + plan.Vessel.Name;
            _lead.Text = "先核对三件遗物";
            UseSuggestion.Visibility = Visibility.Collapsed;
            ConfirmStones.Content = "我已装备这 3 件";
            var size = new Size(398, 350);
            _emptyHost.Measure(size);
            _emptyHost.Arrange(new Rect(size));
            _emptyHost.UpdateLayout();
            var point = ConfirmStones.TranslatePoint(new Point(), _emptyHost);
            return _openingDetails.ScrollableHeight > 0 && ConfirmStones.ActualHeight > 0 &&
                point.Y >= _openingDetails.ActualHeight && point.Y + ConfirmStones.ActualHeight <= size.Height &&
                point.X >= 0 && point.X + ConfirmStones.ActualWidth <= size.Width;
        }
    }

    private static void CheckRelicResume(Action<bool,string> check)
    {
        var folder = Path.Combine(RepositoryPaths.FindRoot(), "local", "validation", "relic-resume", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var store = new OpeningRelicStore(Path.Combine(folder, "opening.json"));
        var target = new CaptureIdentity("synthetic-resume", "Own fixture", Environment.ProcessId, 960, 540);
        var at = DateTimeOffset.UtcNow;
        var observed = new RelicScreenObservation { Target = target, Revision = 1, CapturedAt = at, IsRelicMenu = true,
            Character = "追踪者", Name = "测试蓝石", Color = ObservedRelicColor.Blue, Effects = ["耐力＋２"] };
        var relic = new OwnedRelic("screen:" + observed.ItemKey, observed.Name, RelicColor.Blue, observed.Effects);
        var manual = new OwnedRelic("manual", "测试手工石", RelicColor.Red, ["生命力＋１"]);
        var metadata = new RelicCatalog(1, "fixture", new string('a', 64), [],
            [new("vessel", ["测试供具"], 1, [0,1,4], 0)]);
        var receiptPath = Path.Combine(folder, observed.ItemKey + ".json");
        var frame = new PixelFrame(960, 540, 3840, new byte[960*540*4], 2, at.AddMilliseconds(100), target);
        void Seed(RelicScreenObservation evidence, string build = "fixture")
        {
            store.Update(state => state with { Owned = [manual, relic] });
            File.WriteAllText(receiptPath, System.Text.Json.JsonSerializer.Serialize(new RelicReceipt(evidence, build, metadata.SourceFingerprint)));
        }
        var live = new LivePilotWindow { _openingRelics = store, _relicEvidenceFolder = folder, _relicCatalog = metadata };
        try
        {
            Seed(observed); live.StartRelicScan(frame);
            check(store.Read().Owned.Length == 2 && store.Read().Slots.Contains(RelicColor.Unknown),
                "reconnecting the same live source retains recent matching relic receipts and rereads vessel slots");
            Seed(observed with { Target = target with { Generation = 2 } }); live.StartRelicScan(frame);
            check(store.Read().Owned.Length == 1, "receipt from another capture generation cannot resume ownership");
            Seed(observed, "other-build"); live.StartRelicScan(frame);
            check(store.Read().Owned.Length == 1, "receipt from another build cannot resume ownership");
            Seed(observed with { CapturedAt = at.AddMinutes(-31) }); live.StartRelicScan(frame);
            check(store.Read().Owned.Length == 1, "expired relic evidence cannot resume ownership");
            Seed(observed); File.WriteAllText(receiptPath, "{}"); live.StartRelicScan(frame);
            check(store.Read().Owned.Length == 1 && store.Read().Owned[0].Id == manual.Id,
                "malformed evidence is withheld while manual records survive reconnect");
            Seed(observed); store.BeginScan();
            check(store.Read().Owned.Length == 1, "explicit rescan still clears all automatic entries");

            var vesselEvidence = observed with { Name = "", Effects = [], IsVesselMenu = true,
                Vessel = "测试供具", Slots = [ObservedRelicColor.Red, ObservedRelicColor.Blue, ObservedRelicColor.Universal] };
            void SeedVessel(RelicScreenObservation evidence)
            {
                store.Update(state => state with { Character = "追踪者", VesselName = "测试供具",
                    Slots = [RelicColor.Red, RelicColor.Blue, RelicColor.Universal] });
                File.WriteAllText(Path.Combine(folder,"vessel.json"), System.Text.Json.JsonSerializer.Serialize(
                    new RelicReceipt(evidence,"fixture",metadata.SourceFingerprint)));
            }
            SeedVessel(vesselEvidence); live.StartRelicScan(frame, observed);
            check(store.Read().VesselName == "测试供具", "recent same-role source-bound planning vessel resumes without reselection");
            SeedVessel(vesselEvidence); live.StartRelicScan(frame, observed with { Character = "铁眼" });
            check(store.Read().VesselName == "", "changed role cannot resume a planning vessel");
            SeedVessel(vesselEvidence); live.StartRelicScan(frame, observed with { ContextLabel = "测试新预设" });
            check(store.Read().VesselName == "", "changed preset cannot resume a planning vessel");
            SeedVessel(vesselEvidence); live.StartRelicScan(frame, observed with { IsVesselMenu = true });
            check(store.Read().VesselName == "", "opening a vessel selector must confirm its current highlight");
            SeedVessel(vesselEvidence with { Target = target with { Generation = 2 } }); live.StartRelicScan(frame, observed);
            check(store.Read().VesselName == "", "another source cannot resume vessel slots");
            SeedVessel(vesselEvidence with { CapturedAt = at.AddMinutes(-31) }); live.StartRelicScan(frame, observed);
            check(store.Read().VesselName == "", "expired vessel evidence cannot resume slot assumptions");
            SeedVessel(vesselEvidence with { Slots = [ObservedRelicColor.Green, ObservedRelicColor.Blue, ObservedRelicColor.Universal] });
            live.StartRelicScan(frame, observed);
            check(store.Read().VesselName == "", "changed slot content cannot resume a vessel");
        }
        finally { live.Close(); }
    }

    private static void CheckOpeningRelics(Action<bool,string> check)
    {
        var captionFixture = new RelicScreenObservation { Target = new("fixture", "fixture", 1, 960, 540),
            Character = "铁眼", Name = "测试的情景", Slot = 1, Color = ObservedRelicColor.Red, IsRelicMenu = true,
            Effects = ["灵巧＋３", "自然累积绝招量表＋３"] };
        var opt = new LiveSettings { Character = "铁眼", Nightlord = "三头野兽", TeamPlay = false };
        var intent = new RelicIntent(BuildGuide.Rank(opt, []).Active.Spec, opt.Nightlord, false);
        RiteHint Hint(RelicScreenObservation relic, OwnedRelic? left = null, RiteVisit? visit = null) =>
            RitualCoach.Decide(intent, relic, true, left, visit ?? new RiteVisit(), null, null, null, null, "设置");
        check(Hint(captionFixture).Reason.Contains("攒绝招"),
            "compact relic card leads with useful verified advice before unconfirmed scaling");
        check(Hint(captionFixture with { Effects = ["生命力＋１", "降低血量上限"] }).Reason.Contains("代价"),
            "compact relic card surfaces a cost before an attractive benefit");
        check(Hint(captionFixture with { Effects = ["生命力＋１", "测试未解释词条"] }).Reason.Contains("核对"),
            "compact relic card surfaces an unknown clause before an attractive benefit");
        var preview = captionFixture with { IsComparisonCandidate = true, Effects = ["【铁之眼】技艺的使用次数＋１"] };
        var partial = preview with { Name = "", Effects = [], Problem = RelicReadProblem.Effects };
        check(Hint(partial).Action == "先别换" && Hint(partial).Reason.Contains("展开") &&
            Hint(partial).Next.Contains("设置") && Hint(partial).Cells.Length == 0,
            "partial effects give an immediate recovery step instead of a stale comparison");
        check(Hint(partial with { Problem = RelicReadProblem.Detail }).Reason.Contains("空槽") &&
            Hint(partial with { Problem = RelicReadProblem.Role }).Action.Contains("角色"),
            "empty slot and missing character each have a direct recovery");
        var original = RitualCoach.Stone(captionFixture)!;
        check(Hint(preview).Action == "先别换" && Hint(preview, original).Tone == RiteTone.Change &&
            Hint(preview with { Slot = 0 }, original).Action == "先别换", "a better right roll needs the same-screen left item and a known slot");
        var duration = RitualCoach.Stone(preview with { Effects = ["【铁之眼】延长弱点显露的时间", "耐力＋２", "灵巧＋２"] })!;
        var other = preview with { Effects = ["【复仇者】发动绝招时，能引发灵火爆炸", "装备三把以上类别为槌的武器，能提升攻击力", "防御时，变得容易被敌人攻击"] };
        var compared = Hint(other, duration);
        check(compared.Action == "保留左边" && compared.Reason.Contains("延长弱点") && compared.Reason.Contains("复仇者") &&
            compared.Reason.Contains("铁眼") && !compared.Reason.Contains("待核对"),
            "the comparison explains the useful left roll and a foreign role condition even with an unscored secondary line");
        check(Hint(other, null).Action == "先别换" && Hint(other with { Slot = 0 }, duration).Action == "先别换" &&
            Hint(other with { Color = ObservedRelicColor.Blue }, duration).Action != "保留左边" &&
            Hint(other with { Effects = ["生命力＋１", "降低血量上限"] }, duration).Reason.Contains("代价"),
            "missing left, incompatible colors and drawbacks keep their original safety gates");
        check(Hint(other with { Effects = ["【铁之眼】延长弱点显露的时间", "测试未解释词条"] }, duration)
            is { Tone: RiteTone.Caution } shared && !shared.Reason.Contains("延长弱点"),
            "common benefits are not claimed as lost when another clause blocks comparison");
        var claws = Hint(other with { Effects = ["以钩爪攻击时，恢复专注值", "强化辉剑的魔法", "强韧度＋２"] }, duration);
        check(claws.Action == "保留左边" && claws.Reason.Contains("钩爪") && claws.Reason.Contains("恢复专注值") &&
            claws.Reason.Contains("延长弱点"), "the picker names the actual condition and the protected bonus");
        var inspected = new RiteVisit();
        inspected.Inspect(2, RitualCoach.Stone(preview)!);
        check(Hint(preview, original, inspected).Reason.Contains("其他槽"), "the decision considers overlap with the other inspected slots");
        inspected.Reset();
        check(inspected.Unseen == 1 && Hint(preview with { Slot = 5 }, original).Action.Contains("深层"),
            "reset visits and deep slots do not leak ordinary swap suggestions");
        var marked = RitualCoach.Stone(preview)!;
        var normal = preview with { IsComparisonCandidate = false };
        inspected.Inspect(1, marked);
        check(Hint(normal, null, inspected).Next.Contains("初始武器圣伤") &&
            !Hint(normal, null, inspected).Next.Contains("标记多一次"), "a missing goal advances as the player inspects ordinary slots");
        check(Hint(preview with { Effects = ["道具效用能扩及我方人物"] }, original).Reason.Contains("单人"),
            "solo mode rejects team-only effects");
        var foreign = CommunityLibrary.Traits.Values.First(t => t.Role != null && t.Role != "铁眼" && !t.TeamOnly);
        check(Hint(preview with { Effects = [foreign.Labels[0]] }, original).Tone != RiteTone.Change,
            "a role-specific perk does not cause an unrelated hero to switch");
        check(Hint(preview with { Effects = ["提升圣属性攻击力＋２"] }, original).Action.Contains("武器属性"),
            "holy amplification alone does not replace an actual damage source");
        var initial = preview with { Effects = ["出击时的武器，附加圣属性攻击力"] };
        inspected.Inspect(2, RitualCoach.Stone(initial)!);
        check(Hint(initial, original, inspected).Reason.Contains("冲突"), "another starting conversion cannot slip through an otherwise appealing preview");
        var ordinary = new VesselChoice("测试供具", [RelicColor.Red, RelicColor.Blue, RelicColor.Yellow], Recorded: true);
        var manualPlan = new OpeningChecklist("铁眼", ordinary, [marked, null, null]);
        var recorded = new RelicPlan(ordinary, [], [], intent.Priorities());
        RiteHint TestPlan(RelicScreenObservation reading, OwnedRelic? left = null, bool stable = true) =>
            RitualCoach.Decide(intent, reading, stable, left, new(), recorded, manualPlan, null, null, "面板");
        check(TestPlan(captionFixture).Action.Contains("同名") && TestPlan(captionFixture with { IsComparisonCandidate = true }, marked).Action == "保留左边",
            "a pinned roll wins over another same-name item with different effects");
        check(TestPlan(preview with { Color = ObservedRelicColor.Yellow }, original).Action.Contains("放不进") &&
            TestPlan(preview, original, stable: false).Tone == RiteTone.Inspect,
            "mismatched slot colors and pending frames cannot recommend a swap");
        check(TestPlan(preview, marked).Action == "不用换", "equivalent descriptions need no swap");
        var obscured = new GameOverlayCard("", "", "", "", OverlayPlacement.RelicCandidate, .918)
            { Rite = Hint(preview, original) };
        check(GameOverlayPresentation.RiteBounds(1280, 720, 1, obscured).IsEmpty,
            "a fully occupied inline area hides the card instead of covering the controller footer");
        foreach (var height in new[] { 540, 720, 1080, 1440, 2160 })
        foreach (var scale in new[] { .8, 1, 1.6 })
        foreach (var area in new[] { RiteArea.Slots, RiteArea.Vessel })
        {
            var testCard = new GameOverlayCard("", "", "", "") { Rite = Hint(preview, original) with { Area = area } };
            var box = GameOverlayPresentation.RiteBounds(height * 16d/9, height, scale, testCard);
            var allowed = GameOverlayPresentation.RiteSpace(area);
            if (box.X / (height*16d/9) < allowed.X - .001 || box.Right / (height*16d/9) > allowed.X + allowed.Width + .001 ||
                box.Y / height < allowed.Y - .001 || box.Bottom / height > allowed.Y + allowed.Height + .001)
                throw new InvalidOperationException("Rite card intersects native menu controls");
        }
        check(true, "all rite scales fit the empty menu regions at 540p through 2160p");
        var folder=Path.Combine(RepositoryPaths.FindRoot(),"local","validation","relic-checks",Guid.NewGuid().ToString("N"));
        var file=Path.Combine(folder,"opening.json");var store=new OpeningRelicStore(file);
        var manual=new OwnedRelic("manual","测试手工蓝石",RelicColor.Blue,["耐力＋２"]);
        store.Update(s=>s with {Owned=[manual]});
        var metadata=new RelicCatalog(1,"synthetic",new string('b',64),[new("test",["测试红石"],0,false,1,0)],
            [new("test-vessel",["测试容器"],1,[0,1,4],0), new("green-vessel",["测试绿容器"],1,[3,3,3],1)]);
        var catalog=new ItemCatalog("synthetic","synthetic",[],[new CatalogEntry {Id="effect",Name="生命力＋１",Aliases=["生命力＋１"],VerifiedAliases=["生命力＋１"],Source=new("invented",0)}]);
        var live=new LivePilotWindow {_openingRelics=store,_relicReader=new(metadata,catalog),_relicCatalog=metadata,_relicEvidenceFolder=Path.Combine(folder,"evidence")};
        var editor=new RelicPlannerWindow(store:store){ShowInTaskbar=false};editor.Show();
        try
        {
            check(new ExpeditionBoard(live).AccessibleLongRolls(manualPlan),
                "long three-line rolls scroll independently of the acknowledgement on a compact board");
            var target=new CaptureIdentity("synthetic-relic-host","Synthetic",1,960,540);
            var pixels=new byte[960*540*4];
            for(int y=375;y<448;y++)for(int x=50;x<113;x++){int at=(y*960+x)*4;pixels[at]=15;pixels[at+1]=25;pixels[at+2]=210;pixels[at+3]=255;}
            for(int y=140;y<143;y++)for(int x=273;x<356;x++){int at=(y*960+x)*4;pixels[at]=180;pixels[at+1]=160;pixels[at+2]=150;pixels[at+3]=255;}
            ImmutableArray<OcrLine> detail=[new("遗物仪式",new(.07,.04,.1,.025)),new("追踪者",new(.09,.125,.07,.025)),new("空格1",new(.06,.23,.06,.025)),new("测试红石",new(.13,.715,.15,.025)),new("生命力＋１",new(.15,.78,.15,.025))];
            ImmutableArray<OcrLine> vessel=[detail[0],detail[1],new("测试容器",new(.06,.23,.15,.025))];
            void Observe(long revision,ImmutableArray<OcrLine> lines,CaptureIdentity? source=null)
            {
                var t=source??target;var at=DateTimeOffset.UtcNow.AddMilliseconds(-1800+revision*120);
                live._frame=new(960,540,3840,pixels,revision,at,t);live._document=new(t,revision,at,lines);
                live._update=new(){Accepted=true,RawScene=VisionScene.Relics,StableScene=VisionScene.Relics,FrameRevision=revision};live.ObserveRelics();
            }
            Observe(1,vessel);check(store.Read().Slots.Contains(RelicColor.Unknown),"one vessel frame cannot set planning slots");
            Observe(2,vessel);check(store.Read().Slots.SequenceEqual([RelicColor.Red,RelicColor.Blue,RelicColor.Universal]),"stable selected vessel reaches shared opening configuration");
            Observe(3,detail);Observe(4,detail);
            check(store.Read().Owned.Length==2&&editor.DisplayedState.Owned.Length==2&&editor.DisplayedState.VesselName=="测试容器","automatic relic collection refreshes the already-open planner and preserves manual entries");
            Observe(5,detail);check(store.Read().Owned.Length==2,"repeat selected relic frames conservatively merge one copy");
            var card = live.RelicCard();
            var firstDetailLine = card.Detail.Split('\n')[0];
            check(card.Title.Contains("测试容器") && card.Body.Contains("测试红石")
                && firstDetailLine.Contains("测试红石") && firstDetailLine.Contains("槽2 · 测试手工蓝石"),
                "relic overlay puts compatible slot suggestions before scan status and names the planning vessel");
            check(card.Rite?.Cells is [{ Inspected: true, Focus: true }, _, _] &&
                live._verifiedRiteRole == "追踪者", "the first ordinary slot is highlighted for the observed hero");
            var prior=File.ReadAllText(file);bool rejected=false;
            try{store.Update(s=>s with {Slots=[]});}catch(ArgumentException){rejected=true;}
            check(rejected&&File.ReadAllText(file)==prior,"invalid update leaves the latest saved collection intact");
            store.Update(s=>s with {Style="跳跃攻击"});Observe(6,detail);
            check(store.Read().Style=="跳跃攻击"&&store.Read().Owned.Any(r=>r.Id==manual.Id&&r.Effects.SequenceEqual(manual.Effects)),"live resampling cannot overwrite manual playstyle or owned records");
            var unreadDetail = detail.SetItem(2, new("空 格 2", detail[2].Bounds)).RemoveAt(4);
            Observe(7, unreadDetail);
            check(!live._relicStable && store.Read().VesselName == "测试容器" && live.RelicCard().Detail.Contains("槽2 · 测试手工蓝石") &&
                live.RelicCard().Rite is { Tone: RiteTone.Inspect, Cells.Length: 0 },
                "browsing another slot with incomplete OCR keeps the verified vessel recommendation visible");
            Observe(8, detail.SetItem(2, new("预设 A", detail[2].Bounds)));
            Observe(9, detail.SetItem(2, new("预设 B", detail[2].Bounds)));
            check(store.Read().VesselName==""&&store.Read().Slots.All(c=>c==RelicColor.Unknown) &&
                live._riteVisit.Slots.All(x => x == null),"a changed preset label invalidates the previous vessel context and visited slots");
            Observe(10, vessel); Observe(11, vessel);
            var greenVessel = vessel.SetItem(2, new("测试绿容器", vessel[2].Bounds));
            Observe(12, greenVessel);
            check(live._relicVesselPending && !live.RelicCard().Detail.Contains("槽2 · 测试手工蓝石"),
                "an unconfirmed vessel switch immediately withholds the old recommendation");
            Observe(13, unreadDetail);
            check(store.Read().VesselName == "" && !live.RelicCard().Detail.Contains("槽2 · 测试手工蓝石"),
                "leaving a vessel switch before confirmation clears the old vessel");
            Observe(14, greenVessel); Observe(15, greenVessel);
            check(live.RelicCard().Detail.Contains("匹配槽色"), "an incompatible verified vessel explains the slot color mismatch");
            var depth = detail.SetItem(2,new("空格6",detail[2].Bounds));
            var previousFile = File.ReadAllText(file);
            Observe(1, depth, target with { Generation = 2 });
            check(File.ReadAllText(file) == previousFile && live.RelicCard().Rite?.Action.Contains("深层槽") == true,
                "a deep slot as the first screen of a new source cannot expire the ordinary collection");
            Observe(1,detail,target with {Generation=2});
            check(store.Read().Owned.Length==1&&store.Read().Owned[0].Id==manual.Id&&!live._relicStable,"a new capture source clears prior automatic collection before stability");
            store.BeginScan();check(editor.DisplayedState.Owned.Length==1&&editor.DisplayedState.Owned[0].Id==manual.Id,"explicit rescan refreshes the editor while retaining manual entries");
            var correction=new OwnedRelic("manual:"+live._relicObservation!.ItemKey,"已人工纠正",RelicColor.Red,["耐力＋２"]);
            store.Update(s=>s with {Owned=s.Owned.Add(correction)});Observe(2,detail,target with {Generation=2});
            check(store.Read().Owned.Length==2&&!store.Read().Owned.Any(r=>r.Id.StartsWith("screen:")),"resampling cannot recreate a duplicate of an explicitly corrected automatic item");
            store.BeginScan();check(store.Read().Owned.Length==2,"manual corrections survive an explicit rescan");
            check(Directory.GetFiles(live._relicEvidenceFolder,"*.json").Length==2,"local automatic receipts retain item and vessel evidence separately");
            store.Update(s => s with { Owned = [.. Enumerable.Range(1, OpeningRelicAdvisor.MaximumCandidates)
                .Select(i => manual with { Id = "manual:test-" + i, Name = "已保存的测试石" + i })] });
            var fullFile = File.ReadAllText(file);
            Observe(3, detail, target with { Generation = 2 });
            Observe(4, detail, target with { Generation = 2 });
            check(live._relicStable && live._ritePreviewOnly && File.ReadAllText(file) == fullFile &&
                live.RelicCard().Rite is { } temp && temp.Next.Contains("只比较") && temp.Action != "核对收藏" &&
                live._riteVisit.Slots[0]?.Name == "测试红石",
                "a full collection keeps new comparisons usable without overwriting a saved roll");
            store.Update(s => s with { Owned = s.Owned.RemoveAt(0) });
            Observe(5, detail, target with { Generation = 2 });
            check(!live._ritePreviewOnly && store.Read().Owned.Length == OpeningRelicAdvisor.MaximumCandidates &&
                store.Read().Owned.Any(r => r.Name == "测试红石"), "a freed place accepts a verified item on the next scan");
        }
        finally{editor.Close();live.Close();}
    }
}
