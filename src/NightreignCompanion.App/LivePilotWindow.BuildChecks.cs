using System.Collections.Immutable;
using System.Diagnostics;
using System.Text.Json;
using NightreignCompanion.Core;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private static BuildSpec Spec(string role, string name) => BuildGuide.Builds.Single(s => s.Role == role && s.Name == name);
    private static OwnedRelic Stone(string id, RelicColor color, params string[] effects) => new(id, id, color, [.. effects]);
    private static void CheckCommunity(Action<bool, string> check)
    {
        var books = CommunityLibrary.Reading.Values;
        var builds = BuildGuide.Builds;
        check(books.Count >= 300 && books.Select(r => r.Url).Distinct().Count() == books.Count && books.All(r =>
            GuideReference.Allowed(r.Url) && r.Note.Length > 0 && (r.Role.Length == 0 || BuildGuide.Starters.ContainsKey(r.Role))),
            "Distinct, allowlisted community links with authored notes.");
        check(!GuideReference.Allowed("file:///C:/local") && !GuideReference.Allowed("https://eip.gg.unknown.test/")
            && !GuideReference.Allowed("https://user@eip.gg/") && !GuideReference.Allowed("https://eip.gg:8000/"),
            "Opening a reference rejects local, spoofed, authenticated and nonstandard origins.");
        check(books.Count(r => r.Kind == "视频") >= 120 && books.Count(r => r.Color != null) >= 45 &&
            books.Where(r => r.Color != null).All(r => !string.IsNullOrEmpty(r.Obtain) && r.Focus != null &&
            r.Focus.All(CommunityLibrary.Traits.ContainsKey)), "Fixed items have acquisition notes and valid effect references.");
        check(BuildGuide.Lords.Keys.All(b => CommunityLibrary.Matchup(b).Any(r => r.Kind == "视频") &&
            CommunityLibrary.Matchup(b).Count(r => r.Kind == "资料") == 1), "Each known Nightlord has a preparation reference and video.");
        var chapters = CommunityLibrary.Reading["t00"];
        check(BuildGuide.Starters.Keys.All(r => chapters.Seconds(r) > 0 && chapters.Link(r).Contains("&t=")) &&
            chapters.Link("铁眼").EndsWith("&t=618s") && CommunityLibrary.Reading["b79"].Link("执行者").EndsWith("?t=502"),
            "Role chapter deep links use the right clock and query delimiter.");
        check(books.Count(r => r.HasSections) >= 62 && books.Count(r => r.Topic == "跑图发育") >= 28 &&
            books.Where(r => r.Kind == "视频").All(r => !string.IsNullOrEmpty(r.Author) && !string.IsNullOrEmpty(r.Published) &&
            r.Sections().All(pair => GuideReference.Allowed(pair.Reference.Link("铁眼")) &&
            (pair.Reference.Seconds("铁眼") < (r.Duration ?? 86400)))), "Credited videos with checked chapters, episodes and route filters.");
        check(builds.Length >= 80 && builds.GroupBy(b => b.Role).All(g => g.Select(s => s.Name).Distinct().Count() >= 8)
            && builds.All(s => s.Early.Length > 0 && s.Fallback.Length > 0 && s.Goals is { Length: >= 3 } &&
                CommunityLibrary.Goals(s).All(t => (t.Role == null || t.Role == s.Role) &&
                    (t.Family == null || t.Family == s.Family || t.Family == s.Partner)) &&
                CommunityLibrary.References(s).All(r => r.Role == s.Role) &&
                CommunityLibrary.References(s).Any(r => r.Kind is "图文" or "讨论") &&
                CommunityLibrary.References(s).Any(r => r.Kind == "视频") &&
                CommunityLibrary.References(s).Any(r => r.Color != null)),
            "Every branch has compatible priorities, a written reference, a video, a fixed item, an opener and a pivot.");
        check(CommunityLibrary.Traits.Values.All(t => t.Labels.Length > 0 &&
            t.Labels.All(label => CommunityLibrary.Identify(label).Contains(t))), "Every supported effect label round-trips.");
        var target = new CaptureIdentity("guide", "synthetic", 1, 1920, 1080);
        LiveOwned Weapon(string name, string family, int slot = 0) => new(new ObservedWeapon
        {
            CatalogId = name,
            DisplayName = name,
            WeaponFamily = family,
            AliasVerified = true,
            Target = target,
            Fingerprint = name,
            PossibleCatalogIds = [name]
        }, "携带", "list-" + slot);

        var iron = new LiveSettings { Character = "铁眼", Nightlord = "三头野兽", CurrentLevel = 6 };
        var gated = builds.Where(b => b.Technique.Length > 0).ToArray();
        foreach (var spec in gated)
        {
            var plain = Weapon(spec.Keys[0], spec.Family);
            var seed = new LiveSettings { Character = spec.Role, PreferredBuild = spec.Name, Nightlord = "unknown" };
            var before = BuildGuide.Rank(seed, [plain]);
            var after = BuildGuide.Rank(seed, [plain.WithTechnique(spec.Technique, true)]);
            if (before.Active.HasKey || before.Active.Inspect.Length == 0 || before.Active.Enabler.Length > 0 ||
                !after.Active.HasKey || after.Active.Enabler.Length == 0 || !after.Active.Status.Contains(spec.Technique))
                throw new InvalidOperationException("Technique check failed on " + spec.Name);
        }
        check(gated.Length >= 19, $"All {gated.Length} technique-specific branches require evidence in addition to the carrier.");
        var knifeUser = iron with { Character = "学者", Nightlord = "unknown", Kit = ["投掷匕首"] };
        var knives = BuildGuide.Rank(knifeUser, []);
        check(knives.Active is { Spec.Name: "飞刀补伤", HeldItem: "投掷匕首" } &&
            BuildGuide.Rank(knifeUser with { Kit = [], PreferredBuild = "飞刀补伤" }, []).Active.ItemGoal == "投掷小刀" &&
            BuildGuide.Rank(knifeUser with { Kit = ["兽骨毒飞刀"], Nightlord = "碎身巨颚" }, []) is
            { CounterItem: "兽骨毒飞刀", CounterReady: false, Active.Spec.Name: "飞刀补伤" },
            "A held throwing knife enables Scholar's knife build. Consumables remain temporary.");
        check(BuildGuide.Rank(iron with { Nightlord = "暗中飞驰的猎人" }, []).Active.Spec.Name == "雷弓与油脂" &&
            BuildGuide.Rank(iron with { Character = "复仇者", Nightlord = "征兆" }, [Weapon("碎石圣印记", "seal")]) is
            { Active.Spec.Name: "雷祷告", CounterReady: false }, "A lightning objective changes the goal without assuming a spell.");
        var holy = new RelicIntent(Spec("铁眼", "圣弓"), "三头野兽", true);
        var vessel = new VesselChoice("sample", [RelicColor.Red, RelicColor.Blue, RelicColor.Yellow]);
        var any = new VesselChoice("any", [RelicColor.Universal, RelicColor.Universal, RelicColor.Universal]);
        var coll = new OpeningRelics
        {
            Owned = [
            Stone("red", RelicColor.Red, "提升圣属性攻击力＋２"),
            Stone("blue", RelicColor.Blue, "【铁之眼】技艺的使用次数＋１"),
            Stone("yellow", RelicColor.Yellow, "【铁之眼】延长弱点显露的时间", "耐力＋２"),
            Stone("other", RelicColor.Yellow, "【追踪者】技艺的使用次数＋１"),
            Stone("risk", RelicColor.Blue, "生命力+3", "受到损伤时，会累积中毒量表"),
            Stone("unknown", RelicColor.Yellow, "耐力＋３", "不明说明"),
            Stone("overwrite", RelicColor.Red, "生命力＋２", "出击时，武器战技改为“寒气冻雾”※仅限能使用的武器类别")
        ]
        };
        var plan = RelicFit.Compare(coll, holy, [vessel])[0];
        check(plan.Sets[0].Items.Select(r => r.Item.Id).SequenceEqual(["red", "blue", "yellow"]) &&
            plan.Blocked == 3 && plan.Missing(plan.Sets[0]).Any(t => t.Id == "startHoly"),
            "Select matching slots and keep unrelated skills, skill replacements, risks and unknowns out.");
        check(plan.Sets[0].Items.Last().Benefits.Any(b => b.Title == "耐力 +2") &&
            RelicFit.Assess(Stone("max", RelicColor.Red, "提升精力上限＋２"), holy).Benefits.Single().Title == "精力上限 +2",
            "Attribute points retain their own caption even when priorities group them with a maximum resource.");
        var safe = ConfirmedOpening.From("铁眼", plan.Sets[0]);
        var bow = Weapon("铁之眼的弓", "bow");
        check(!BuildGuide.Rank(iron with { Opening = safe }, [bow]).CounterReady,
            "A damage bonus alone does not satisfy a missing damage source.");
        var fitting = coll with { Character = "铁眼", Slots = vessel.Slots };
        var list = OpeningChecklist.For("铁眼", plan.Sets[0])!;
        var displayed = iron with { Checklist = list };
        var replacement = fitting.Owned[0] with { Effects = ["提升圣属性攻击力＋１"] };
        var swapped = fitting with { Owned = fitting.Owned.SetItem(0, replacement) };
        check(list.Check(fitting) is { Ready: true, Matched.Length: 3 } &&
            !JsonSerializer.Serialize(displayed).Contains("Checklist") && displayed.OpeningTraits.IsEmpty &&
            list.Identify(fitting.Owned[1]) == "计划第 2 槽", "The exact checklist is readable, transient and gives no bonus.");
        check(!list.Check(swapped).Ready && list.Identify(replacement).StartsWith("同名") &&
            !list.Check(fitting with { Slots = any.Slots }).Ready && !list.Check(fitting with { Character = "女爵" }).Ready &&
            !list.Check(fitting with { VesselName = "另一件" }).Ready && !list.Check(null).Ready &&
            OpeningChecklist.For("铁眼", plan.Sets[0] with { Vessel = vessel with { Simulation = true } }) == null,
            "A changed tier, role, vessel, color, expired record or simulated vessel cannot confirm a checklist.");
        var rescanned = fitting with { Owned = [.. fitting.Owned.Select(x => x with { Id = "new-" + x.Id, Effects = [.. x.Effects.Reverse()] })] };
        check(list.Check(rescanned) is { Ready: true } now && now.Matched.All(s => s.Id.StartsWith("new-")),
            "The same complete rolls in a new scan use the new record ids.");
        var first = OpeningFit.ForRole(fitting, "铁眼", "三头野兽", false, null);
        check(first.Length == 8 && first[0].Build.Name == "圣弓" && first[0].Supported &&
            first[0].Present.Select(t => t.Id).ToHashSet().SetEquals(["mark", "duration", "holy"]) &&
            first.All(f => f.Plan.Vessel.Recorded), "Ironeye's feasible three-stone set drives the opening, without assuming a holy weapon.");
        string Caption(string id) => CommunityLibrary.Traits[id].Labels[0];
        var toxin = fitting with { Owned = [
            Stone("toxin", RelicColor.Red, Caption("toxic")),
            Stone("poison", RelicColor.Blue, Caption("poison")),
            Stone("status", RelicColor.Yellow, Caption("poisonHit"))] };
        var toxicOffer = OpeningFit.ForRole(toxin, "铁眼", "三头野兽", false, null);
        check(toxicOffer[0].Build.Name == "异常弓" && toxicOffer[0].Focus.Length == 3,
            "Different relics, same character and opponent, change the recommended opener.");
        var blocked = toxin with { Slots = [RelicColor.Green, RelicColor.Green, RelicColor.Green] };
        check(!OpeningFit.ForRole(blocked, "铁眼", "三头野兽", false, null).Any(f => f.Supported) &&
            OpeningFit.ForRole(new(), "铁眼", "三头野兽", false, null).Length == 0,
            "Wrong slot colors and empty collections cannot suggest an owned build.");
        var shared = fitting with { Owned = [Stone("share", RelicColor.Red, Caption("share")), Stone("heal", RelicColor.Blue, Caption("regen"))] };
        check(!OpeningFit.ForRole(shared, "学者", "unknown", false, null).Any(f => f.Supported) &&
            OpeningFit.ForRole(shared, "学者", "unknown", true, null).First().Supported,
            "A team-only bonus or generic stamina never creates a solo branch.");
        var competing = toxin with { Slots = [RelicColor.Red, RelicColor.Green, RelicColor.Green],
            Owned = [.. toxin.Owned.Select(t => t with { Color = RelicColor.Red })] };
        check(OpeningFit.ForRole(competing, "铁眼", "三头野兽", false, null).Single(f => f.Build.Name == "异常弓").Focus.Length == 1,
            "Three desired effects competing for one physical slot only count once.");
        var preferred = iron with { PreferredBuild = "圣弓", TeamPlay = false, Opening = safe };
        var serpent = Weapon("蛇弓", "bow", 1);
        var erdtree = Weapon("黄金树弓", "bow", 2);
        var preview = ExpeditionBuild.Decide(serpent.Weapon, preferred, [bow], false);
        check(preview.Action.Contains("拿到后可转异常弓") && BuildGuide.Rank(preferred, [bow]) is
            { Switched: false, Active.Spec.Name: "圣弓", MissingCounter: "圣" } &&
            !ExpeditionBuild.Decide(serpent.Weapon, preferred with { BuildLocked = true }, [bow], false).Action.Contains("转"),
            "Inspecting a potential switch explains the benefit without granting a key or breaking a deliberate lock.");
        LiveOwned WithText(LiveOwned owned, string caption) => owned with
        {
            Weapon = owned.Weapon with { UnknownAffixText = [new(caption, NormalizedRect.FullFrame, null)] }
        };
        var penalty = WithText(serpent, "降低血量上限");
        var guarded = BuildGuide.Rank(preferred, [bow, penalty]);
        check(ExpeditionBuild.Decide(penalty.Weapon, preferred, [bow], false).Action.Contains("核对代价") &&
            guarded is { Switched: false, Active.Spec.Name: "圣弓" } && guarded.CostNote.Contains("蛇弓") &&
            !ExpeditionBuild.Loadout(guarded, [bow, penalty], 12).Contains("蛇弓") &&
            !BuildGuide.Rank(preferred, [WithText(erdtree, "受到的伤害增加")]).CounterReady &&
            BuildGuide.Rank(preferred, [bow, WithText(serpent, "命中时降低对方的攻击力")]).Switched,
            "A visible player cost cannot silently trigger a pivot or satisfy a counter. A target debuff is separate.");
        var shortBow = Weapon("红木短弓", "bow", 1);
        check(!BuildGuide.Rank(preferred, [bow, shortBow]).Switched &&
            ExpeditionBuild.Decide(shortBow.Weapon, preferred, [bow], false).Action.Contains("有没有箭雨") &&
            BuildGuide.Rank(preferred, [bow, shortBow.WithTechnique("箭雨", true)]) is
                { Switched: true, Active.Spec.Name: "箭雨战技", MissingCounter: "圣" },
            "A carrier needs Arrow Rain confirmation to change the opener and never implies holy damage.");
        var changed = BuildGuide.Rank(preferred, [bow, serpent]);
        var needs = JourneyNeeds.FromBuild(preferred, changed, true, true, 6, 3, false);
        check(changed is { Switched: true, Active.Spec.Name: "异常弓", Active.Enabler: "蛇弓", MissingCounter: "圣" } &&
            changed.PivotNote.Contains("圣弓") && needs is { HasKey: true, BuildName: "异常弓", CounterGoal: "圣" } &&
            !needs.Readiness.Contains("找黄金树弓") && preferred.Opening == safe &&
            ExpeditionBuild.Loadout(changed, [bow, serpent], 12).Contains("蛇弓"),
            "Confirmed key updates the loadout and route together. Relics and the separate Nightlord gap survive.");
        check(BuildGuide.Rank(preferred, [bow, serpent, erdtree]) is { Switched: false, CounterReady: true, Active.Spec.Name: "圣弓" } &&
            BuildGuide.Rank(preferred, [bow]) is { Switched: false, Active.Spec.Name: "圣弓", Active.HasKey: false } &&
            BuildGuide.Rank(preferred with { BuildLocked = true }, [bow, serpent]) is { Pinned: true, Active.Spec.Name: "圣弓" },
            "Competing keys, removal and explicit lock all yield reversible choices.");
        var reverse = preferred with { Opening = ConfirmedOpening.From("铁眼", toxicOffer[0].Plan.Sets[0]), PreferredBuild = "异常弓" };
        check(BuildGuide.Rank(reverse, [bow]) is { Active.Spec.Name: "异常弓", CounterReady: false } &&
            BuildGuide.Rank(reverse, [bow, erdtree]) is { Switched: true, Active.Spec.Name: "圣弓", CounterReady: true } &&
            BuildGuide.Rank(reverse, [bow, erdtree with { Weapon = erdtree.Weapon with { AliasVerified = false } }]).Active.Spec.Name == "异常弓",
            "An opening chosen against the matchup holds until a real counter weapon is confirmed.");
        var fromCollection = preferred with { PreferredBuild = "", Opening = null, CollectionBuild = "异常弓" };
        check(BuildGuide.Rank(fromCollection, [bow]) is { FromCollection: true, Active.Spec.Name: "异常弓", Active.OpeningBenefit.Length: 0 } &&
            BuildGuide.Rank(fromCollection, [bow, erdtree]) is { FromCollection: true, Switched: true, Active.Spec.Name: "圣弓" },
            "A feasible collection recommendation is soft and contributes no equipment benefits.");
        var keepStatus = iron with { PreferredBuild = "异常弓" };
        check(new[] { "unknown", "三头野兽", "碎身巨颚", "unknown" }.All(lord =>
            BuildGuide.Rank(keepStatus with { Nightlord = lord }, [serpent, erdtree]) is
                { Active.Spec.Name: "异常弓", Switched: false }) &&
            BuildGuide.Rank(keepStatus, [serpent, erdtree]).CounterWeapon == "黄金树弓",
            "Changing only the Nightlord keeps an equally equipped opening and recomputes its separate counter.");
        var guardianOpener = iron with { Character = "守护者", PreferredBuild = "大盾大矛" };
        var wylder = iron with { Character = "追踪者", PreferredBuild = "大剑近战" };
        check(BuildGuide.Rank(guardianOpener, [Weapon("守护者的戟", "halberd"), Weapon("守护者的大盾", "shield", 1)]) is
                { Switched: false, Active.Spec.Name: "大盾大矛" } &&
            BuildGuide.Rank(wylder, [Weapon("追踪者的大剑", "greatsword"), Weapon("追踪者的小盾", "shield", 1)]) is
                { Switched: false, Active.Spec.Name: "大剑近战" } &&
            BuildGuide.Rank(guardianOpener, [Weapon("守护者的大盾", "shield", 1), Weapon("黄金大盾", "shield", 2)]) is
                { Switched: true, Active.Enabler: "黄金大盾" },
            "Starting shields cannot force a change. A newly found shield still can.");
        var defend = guardianOpener with { PreferredBuild = "持盾反击" };
        var guardBag = new RehearsalPickup("蒙格温圣矛").Inventory("守护者", ItemCatalog.Empty);
        check(guardBag.Length == 3 && guardBag[1].Weapon.DisplayName == "守护者的大盾" &&
            BuildGuide.Rank(defend, guardBag) is { Active.Spec.Name: "持盾反击", Switched: false } &&
            new RehearsalPickup().Inventory("追踪者", ItemCatalog.Empty)[1].Weapon.DisplayName == "追踪者的小盾",
            "Both starting offhands belong to separate simulated cells and the shield survives a new spear.");
        var duchess = iron with { Character = "女爵", PreferredBuild = "短剑连击" };
        var curved = Weapon("弯刀", "curved_sword", 1);
        var second = Weapon("弯刀", "curved_sword", 2);
        var firstDrop = ExpeditionBuild.Decide(curved.Weapon, duchess, [], false);
        var secondDrop = ExpeditionBuild.Decide(second.Weapon, duchess, [curved], false);
        check(!firstDrop.Action.Contains("可转") && secondDrop.Action.Contains("拿到后可转双曲剑连段") &&
            secondDrop.Reason.Contains("两个不同的武器格") &&
            !ExpeditionBuild.Decide(second.Weapon, duchess, [curved], true).Action.Contains("可转") &&
            BuildGuide.Rank(duchess, [curved, curved]).Switched == false &&
            BuildGuide.Rank(duchess, [curved, second]) is { Switched: true, Active.Spec.Name: "双曲剑连段" },
            "A prospective second physical piece previews the same pair pivot as acquisition, without mutating the bag.");
        var filling = Enumerable.Range(0, 5).Select(i => Weapon("长弓", "bow", i + 2)).ToArray();
        var fullPair = ExpeditionBuild.Decide(second.Weapon, duchess, [curved, .. filling], false);
        var noSpare = ExpeditionBuild.Decide(second.Weapon, duchess,
            [curved, .. filling.Select(o => o with { Weapon = Weapon("黑刀", "dagger").Weapon })], false);
        check(fullPair.Action.Contains("腾") && fullPair.Reason.Contains("可转双曲剑") && !noSpare.Reason.Contains("可转"),
            "A full-bag preview cannot discard its only partner to create a hypothetical pair.");
        var supplyIntent = knifeUser with { PreferredBuild = "异常刺剑" };
        check(BuildGuide.Rank(supplyIntent, []) is { Switched: true, Active.Enabler: "投掷匕首" } &&
            BuildGuide.Rank(supplyIntent with { Kit = [] }, []) is { Switched: false, Active.Spec.Name: "异常刺剑" },
            "A key consumable enables a temporary pivot and spending it restores the opening.");
        var collection = coll with
        {
            Owned = coll.Owned.SetItem(0, Stone("start", RelicColor.Red,
            "出击时的武器，附加圣属性攻击力", "每次解开魔法师塔的机关，能提升专注值上限"))
        };
        var actual = ConfirmedOpening.From("铁眼", RelicFit.Compare(collection, holy, [vessel])[0].Sets[0]);
        var selected = iron with { Opening = actual };
        var verified = bow with { ConfirmedInitial = "圣" };
        check(!BuildGuide.Rank(selected, [bow]).CounterReady &&
            BuildGuide.Rank(selected, [verified]).CounterReady && !BuildGuide.Rank(selected, [Weapon("黑弓", "bow")]).CounterReady &&
            !BuildGuide.Rank(selected, [verified, bow with { SlotId = "list-1" }]).CounterReady &&
            !BuildGuide.Rank(selected with { Character = "无赖" }, [verified]).CounterReady,
            "A starting affinity needs the matching role, a confirmed cell and an unambiguous initial weapon.");
        check(actual.StillPresent(collection) && !actual.StillPresent(coll) && !JsonSerializer.Serialize(selected).Contains("Opening") &&
            actual.Traits.Contains("tower"), "Capture all confirmed effects independently of their score and do not persist them.");
        var travel = JourneyNeeds.FromBuild(selected, BuildGuide.Rank(selected, [verified]), true, true, 12, 4, false, true);
        var map = new LiveJourney { Points = [new(PoiKind.Tower, new(.53, .5))] };
        var at = DateTimeOffset.UtcNow;
        var extra = map.Advance(new(.5, .5), travel, at);
        check(extra.Steps.Any(step => step.Hint.Contains("解开塔")) &&
            !map.Advance(new(.5, .5), travel with { Growth = OpeningGrowth.None }, at).HasNext &&
            !map.Advance(new(.5, .5), travel with { Urgent = true }, at).HasNext,
            "A confirmed tower effect adds a conditional detour, subject to the return deadline.");
        check(!RelicFit.Assess(Stone("other", RelicColor.Blue, "【铁之眼】技艺的使用次数＋１"),
                holy with { Build = Spec("追踪者", "大剑近战") }).Eligible &&
            RelicFit.Assess(Stone("raider", RelicColor.Blue, "【无赖】技艺命中敌人时，能降低对方的攻击力"),
                holy with { Build = Spec("无赖", "图腾反击") }).Eligible,
            "Exact class clauses distinguish friendly debuffs from personal drawbacks.");
        check(!RelicFit.Assess(Stone("cost", RelicColor.Blue, "生命力＋３", "【复仇者】发动绝招时，能以自己的血量为代价　完全恢复周围我方人物的血量"),
                holy with { Build = Spec("复仇者", "祷告支援") }).Eligible,
            "A self-sacrificing heal stays manual even when a health stat is present.");
        var solo = new LiveSettings { Character = "学者", TeamPlay = false, PassiveNames = ["道具效用能扩及我方人物"] };
        check(BuildGuide.Rank(solo, []).Active.Spec.Name != "团队共享" &&
            BuildGuide.Rank(solo with { TeamPlay = true }, []).Active.Spec.Name == "团队共享" &&
            !RelicFit.Assess(Stone("team", RelicColor.Red, "道具效用能扩及我方人物"),
                new(Spec("学者", "团队共享"), "", false)).Eligible, "Solo scoring excludes ally-only support.");
        check(CommunityLibrary.Traits["duration"].Tip(true).Contains("队友") &&
            CommunityLibrary.Traits["duration"].Tip(false).Contains("脱身") &&
            !BuildGuide.Rank(solo, []).Ranked.Any(x => x.Support.Contains("我方人物")),
            "Solo instructions and recognized supports reflect the party size.");
        check(BuildGuide.Builds.All(original =>
        {
            var actual = BuildGuide.Rank(solo with { Character = original.Role, PreferredBuild = original.Name, BuildLocked = true }, []).Active.Spec;
            var text = string.Join(" ", actual.Early, actual.Tactic, actual.Fallback, string.Join(" ", actual.Support));
            var aims = new RelicIntent(actual, "", false).Priorities();
            return actual.Name == original.Name && aims.Length >= 3 && aims.All(t => !t.TeamOnly &&
                !t.Tip(false).Contains("队友")) && !new[] { "队友", "队伍", "全队", "团队", "跟队", "我方人物" }.Any(text.Contains);
        }), "Every solo branch can be selected and followed without a teammate.");
        var shield = Weapon("黄金大盾", "shield", 1);
        var spear = Weapon("骑兵长矛", "great_spear", 0);
        var guard = new LiveSettings { Character = "守护者", PreferredBuild = "大盾大矛" };
        var alone = BuildGuide.Rank(guard, [spear]);
        check(JourneyNeeds.FromBuild(guard, alone, true, true, 6, 2, false).WeaponGoal == "盾" &&
            ExpeditionBuild.Loadout(BuildGuide.Rank(guard, [spear, shield]), [spear, shield], 12).Contains("副手黄金大盾"),
            "A missing partner drives the route and both actual hand suggestions.");
        check(BuildGuide.Rank(iron with { Kit = ["召咒魂铃"], Nightlord = "unknown" }, [bow]).Active is
        { HeldItem: "召咒魂铃", Spec.Name: "血弓与魂铃" } && BuildGuide.Rank(iron with { Kit = [], Nightlord = "unknown" }, [bow]).Active.HeldItem == "",
            "A held bell changes the branch and is not sticky after consumption.");
        CheckTargetSets(builds, check);
        CheckRelicOracle(holy, any, check);
        CheckOpeningTransfer(actual, verified, check);
    }

    private static void CheckTargetSets(BuildSpec[] builds, Action<bool, string> check)
    {
        var catalog = new RelicCatalog(1, "example", new string('f', 64), [],
            [new("A", ["role3"], 3, [1, 2, 2], 1), new("B", ["role1"], 1, [0, 1, 3], 2), new("C", ["all"], 11, [0, 1, 4], 3)]);
        var options = RelicVessels.For(new OpeningRelics(), "铁眼", catalog);
        var goal = TargetLoadout.Find(new(Spec("铁眼", "圣弓"), "三头野兽", true), options);
        check(options.Length == 2 && goal.Vessel.Name == "role3" && goal.Slots[0].Color == "蓝" &&
            goal.Slots.Count(s => s.Source?.Id is "f01" or "f00") == 2 &&
            goal.Slots.Count(s => s.Source == null) == 1, "Match two named yellows and a blue target only to compatible vessels.");
        var count = 0;
        foreach (var build in builds)
            foreach (var team in new[] { false, true })
                foreach (var lord in BuildGuide.Lords.Keys.Append(""))
                {
                    var intent = new RelicIntent(build, lord, team);
                    var suggestion = TargetLoadout.Find(intent, RelicVessels.For(new(), build.Role, null));
                    if (!suggestion.Vessel.Simulation || suggestion.Slots.Length != 3 || suggestion.Covered.Count() < 3 ||
                        suggestion.Slots.Any(s => s.Source?.Caution != null || s.Uses.Any(t => !team && t.TeamOnly)))
                        throw new InvalidOperationException("Invalid target " + build.Name);
                    count++;
                }
        check(count > 1500, $"{count} role, boss and party configurations have three independent ordinary targets.");
    }

    private static void CheckRelicOracle(RelicIntent intent, VesselChoice any, Action<bool, string> check)
    {
        var red = RelicColor.Red; var blue = RelicColor.Blue;
        var sample = new OpeningRelics
        {
            Owned = [
            Stone("low", red, "提升血量上限"), Stone("high", red, "提升血量上限＋２"),
            Stone("Deep Polished Burning Scene", blue, "提升血量上限＋３")]
        };
        var metadata = new RelicCatalog(1, "test", new string('0', 64),
            [new("d", ["Deep Polished Burning Scene "], 0, true, 1, 1)], []);
        var fit = RelicFit.Compare(sample, intent, [any], metadata)[0];
        check(fit.Blocked == 1 && fit.Sets[0].Items.Single().Item.Id == "high",
            "Trimmed deep aliases stay excluded, higher tier of the same effect wins without stacking.");
        var doubleStart = intent with { Build = intent.Build with { Goals = ["startHoly", "poison", "hp", "regen"] } };
        var conflicting = sample with
        {
            Owned = [Stone("one", red, "出击时的武器，附加圣属性攻击力"),
            Stone("two", red, "出击时的武器，附加异常状态中毒")]
        };
        check(RelicFit.Compare(conflicting, doubleStart, [any])[0].Sets.All(s => s.Items.Count() == 1),
            "Conflicting starting effects never coexist.");
        var random = new Random(12581);
        var bank = new[] { "提升血量上限", "提升血量上限＋２", "提升弓的攻击力", "提升精力上限", "自然累积绝招量表",
            "【铁之眼】技艺的使用次数＋１", "【铁之眼】延长弱点显露的时间", "提升圣属性攻击力", "提升物理减伤率", "测试未知" };
        OwnedRelic Example(int id, bool large = false)
        {
            var color = (RelicColor)random.Next(1, 5);
            var effects = Enumerable.Range(0, 3).Select(_ => bank[random.Next(large ? bank.Length - 1 : bank.Length)]).ToArray();
            return Stone(id.ToString(), color, effects);
        }
        for (int trial = 0; trial < 120; trial++)
        {
            var vessel = new VesselChoice("oracle", [.. Enumerable.Range(0, 3).Select(_ => (RelicColor)random.Next(1, 6))]);
            var all = sample with { Owned = [.. Enumerable.Range(0, 7).Select(i => Example(i))] };
            var plan = RelicFit.Compare(all, intent, [vessel])[0];
            int max = 0;
            // Independent Cartesian product, with one additional empty choice per physical slot.
            var input = plan.Collection.Where(r => r.Eligible).Cast<RelicAssessment?>().Append(null).ToArray();
            foreach (var a in input)
                foreach (var b in input)
                    foreach (var c in input)
                    {
                        RelicAssessment?[] cells = [a, b, c];
                        if (cells.Where((v, i) => v != null && !vessel.Fits(i, v.Item.Color)).Any()) continue;
                        var items = cells.OfType<RelicAssessment>().ToArray();
                        if (items.Select(x => x.Item.Id).Distinct().Count() != items.Length) continue;
                        max = Math.Max(max, items.SelectMany(r => r.Benefits).GroupBy(x => x.Group).Sum(g => g.Max(e => e.Priority)));
                    }
            var sets = plan.Sets.Select(s => string.Join(",", s.Items.Select(item => item.Item.Id).Order())).ToArray();
            if (max != plan.BestScore || sets.Distinct().Count() != sets.Length ||
                !plan.Sets.Select(s => s.Score).SequenceEqual(plan.Sets.Select(s => s.Score).OrderDescending()))
                throw new InvalidOperationException("Relic optimization mismatch on trial " + trial);
        }
        check(true, "120 independent, seeded exhaustive enumerations match the fast three-slot solver.");
        var sixty = sample with { Owned = [.. Enumerable.Range(0, 60).Select(i => Example(i, true))] };
        var watch = Stopwatch.StartNew();
        var final = RelicFit.Compare(sixty, intent, [any])[0];
        watch.Stop();
        check(final.Sets.Length == 3 && final.Sets[0].Items.Select(r => r.Item.Id).Distinct().Count() == 3,
            $"60 relics on three universal slots produce three different plans in {watch.ElapsedMilliseconds} ms.");
    }

    private static void CheckOpeningTransfer(ConfirmedOpening actual, LiveOwned verified, Action<bool, string> check)
    {
        var host = new LivePilotWindow(playMode: true);
        try
        {
            host._boundTarget = verified.Weapon.Target;
            host.ApplyOpening(new("铁眼", "三头野兽", "圣弓", true, actual, PartyChosen: false));
            check(host._party.ManualTeam == null, "Applying a build alone leaves automatic party detection on.");
            host.ApplyOpening(new("铁眼", "三头野兽", "圣弓", true, actual));
            check(host._party.ManualTeam == true, "A deliberate party selection remains in control.");
            host._owned.Add(verified);
            check(host.RunSettings() is { Character: "铁眼", Nightlord: "三头野兽", PreferredBuild: "圣弓", Opening: not null }
                && host.InitialCandidate(host.RunSettings()).Index == 0, "The live host accepts only the deliberate run selection.");
            host.ObserveSlot("list-1", verified.Weapon);
            host._owned.RemoveAt(1);
            check(!BuildGuide.Rank(host.RunSettings(), host._owned).CounterReady, "A duplicate starter invalidates even the previous cell.");
            host._owned[0] = verified;
            host.ObserveSlot("list-0", verified.Weapon with { Fingerprint = "replacement" });
            check(!BuildGuide.Rank(host.RunSettings(), host._owned).CounterReady, "Slot replacement invalidates its affinity.");
            var snake = verified.Weapon with { DisplayName = "蛇弓", CatalogId = "serpent", Fingerprint = "costly",
                UnknownAffixText = [new("降低血量上限", NormalizedRect.FullFrame, null)] };
            host._settings = host._settings with { CandidateContext = "ground" };
            host._update = new() { RawScene = VisionScene.Loot, StableScene = VisionScene.Loot, Accepted = true, SelectedWeapon = snake };
            check(host.GameCard(true).Body.Contains("核对代价"), "A candidate cost outranks an otherwise useful key on the game card.");
            snake = snake with { Fingerprint = "clean", UnknownAffixText = [] };
            host._update = host._update with { SelectedWeapon = snake };
            var card = host.GameCard(true);
            check(card.Body.Contains("拿到后可转异常弓") && card.Detail.Contains("仍要补圣") && host._owned.Count == 1 &&
                !BuildGuide.Rank(host.RunSettings(), host._owned).Switched, "A ground candidate explains the opportunity without changing the live bag.");
            host.ObserveSlot("list-1", snake);
            host._update = host._update with { RawScene = VisionScene.Inventory, StableScene = VisionScene.Inventory };
            card = host.GameCard(true);
            check(card.Title.Contains("异常弓") && card.Detail.Contains("从圣弓转用异常弓") && host._settings.Opening == actual,
                "The equipment card changes on confirmation and retains the actual opening.");
            host.ObserveSlot("list-1", snake with { DisplayName = "徒手", CatalogId = "empty", Fingerprint = "empty" });
            check(!BuildGuide.Rank(host.RunSettings(), host._owned).Switched && host._settings.PreferredBuild == "圣弓",
                "An emptied physical cell restores the previous preference.");
            var redwood = snake with { DisplayName = "红木短弓", CatalogId = "redwood", Fingerprint = "copy-one" };
            host.ObserveSlot("list-1", redwood);
            var tracked = host._owned.Single(o => o.SlotId == "list-1");
            BuildAdvice Current() => BuildGuide.Rank(host.RunSettings(), host._owned);
            check(!Current().Switched && !host.UpdateTechnique(tracked, "炎击", true) &&
                host.UpdateTechnique(tracked, "箭雨", true) && Current().Active.Spec.Name == "箭雨战技" &&
                host.UpdateTechnique(tracked, "箭雨", false) && !Current().Switched,
                "A matching technique can be confirmed and withdrawn on one held cell.");
            host.UpdateTechnique(tracked, "箭雨", true);
            host.ObserveSlot("list-1", redwood with { FrameRevision = redwood.FrameRevision + 1 });
            check(Current().Switched, "Re-observing the same item retains its confirmed technique.");
            host.ObserveSlot("list-1", redwood with { Fingerprint = "copy-two" });
            check(!Current().Switched && !host.UpdateTechnique(tracked, "箭雨", true) && host._owned.All(o => o.Techniques.IsEmpty),
                "Replacing a bow with another of the same name clears its technique and rejects a stale click.");
            var old = host._expeditionRevision;
            host.ResetExpedition();
            check(host._expeditionRevision != old && host.RunSettings().Opening == null &&
                host.RunSettings().OpeningTraits.Count == 0, "A new expedition invalidates both the modal and the confirmed relics.");
        }
        finally { host.Close(); }
    }
}
