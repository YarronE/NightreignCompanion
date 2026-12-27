using System.Collections.Immutable;
using NightreignCompanion.Core;

internal static class OfflineChecks
{
    private static void Require(bool condition, string message = "Unexpected offline behavior") { if (!condition) throw new Exception(message); }
    private static BuildContext KnownContext() => new() { RelicsConfirmed = true, RelicConfirmationSourceIds = ["fixture"] };
    private static RolledEffect Effect(string id, ActivationScope scope, double? utility = 5) => new() { Id = id, Name = "合成词条", Confirmed = true, Scope = scope, Condition = ConditionState.Satisfied, Stacking = StackingMode.Unique, StackingKey = id, Utility = utility, SourceIds = ["fixture"] };
    private sealed class Clock : IMonotonicClock { public TimeSpan Now { get; set; } }
    private static CueMoveProfile Profile() => new()
    {
        Id = "synthetic-profile", BuildFingerprint = "synthetic-build", MoveId = "invented-move", Variant = "invented-body", Phase = "invented-phase", ResourceEvidenceVerified = true, StaticTimingOnly = false, SyntheticOnly = true,
        Validation = new() { IndependentTimingVerified = true, IdentityVerified = true, KeyboardMouseTrials = 25, ControllerTrials = 25, Precision = 1, Recall = 1, NegativeTrialMinutes = 30, NegativeFalseCues = 0, TrialIds = [.. Enumerable.Range(0, 50).Select(i => "synthetic-trial-" + i)], EvidenceIds = ["synthetic-independent-evidence"] }
    };
    private static CueCalibration Calibration() => new() { Device = CueInputDevice.KeyboardMouse, BuildFingerprint = "synthetic-build", Verified = true, SyntheticOnly = true, HumanResponse = TimeSpan.FromMilliseconds(200), AcquisitionLatency = TimeSpan.FromMilliseconds(50), OutputLatency = TimeSpan.FromMilliseconds(50), EvidenceIds = ["synthetic-device-evidence"] };
    private static CueContext CueContext() => new(new("synthetic-session", 1, 1), "invented-target", "synthetic-build", CueInputDevice.KeyboardMouse);
    private static ActionObservation Observe(CueContext context, string occurrence = "one", double observed = 0) => new() { Context = context, OccurrenceId = occurrence, ProfileId = "synthetic-profile", MoveId = "invented-move", Variant = "invented-body", Phase = "invented-phase", ObservedAt = TimeSpan.FromSeconds(observed), PredictedImpactAt = TimeSpan.FromSeconds(1), Visible = true, SpeedWithinValidatedConditions = true, DistanceWithinValidatedConditions = true };
    private static CueScheduler Scheduler(Clock clock, CueContext context, CueMoveProfile? profile = null) { var scheduler = new CueScheduler(clock, [profile ?? Profile()], Calibration(), CueRuntimeMode.SyntheticTest); scheduler.UpdateContext(context); return scheduler; }
    private static void RequireScopedRuleInactive(RolledEffect effect)
    {
        var source = SampleSession.Create();
        var context = KnownContext() with
        {
            Relics = [new() { Id = "scoped-relic", Name = "合成限定遗物", Confirmed = true, SourceIds = ["fixture"], Effects = [effect] }],
            Rules = [new() { Id = "scoped-rule", CharacterId = source.Intent.CharacterId, MainFamily = "dagger", OffHandFamily = "greatsword", RequiredActiveEffectKeys = [effect.StackingKey], Condition = ConditionState.Satisfied, Utility = 25, Tactic = "scoped-tactic-must-not-activate", SourceIds = ["fixture"] }]
        };
        var proposed = BuildAdvisor.Evaluate(source, context).Suggestions.Single(suggestion => suggestion.CandidateId == "orb-sword" && suggestion.Position == EquipmentPosition.OffHand);
        var baseline = BuildAdvisor.Evaluate(source, context with { Rules = [] }).Suggestions.Single(suggestion => suggestion.CandidateId == "orb-sword" && suggestion.Position == EquipmentPosition.OffHand);
        Require(proposed.Score == baseline.Score && proposed.CurrentScore == baseline.CurrentScore && proposed.Action == baseline.Action
            && !proposed.Reasons.Any(reason => reason.Contains("scoped-rule")) && !proposed.Tactic.Contains("scoped-tactic-must-not-activate"));
    }

    internal static void Run(Action<string, Action> check)
    {
        check("arrival completion and restored progress remain separate without reward invention", () =>
        {
            var source = SampleSession.Create(); var store = new SessionController(source); var stamp = store.Stamp;
            Require(store.MarkCurrent("camp", store.Revision).Applied && !store.Document.CompletedNodeIds.Contains("camp") && !store.IsCurrent(stamp));
            Require(store.Complete("church", store.Revision).Applied && store.Document.CurrentNodeId == "camp" && store.Document.Player == source.Player && store.Document.Inventory.Length == source.Inventory.Length);
            Require(!store.Skip("church", store.Revision).Applied && store.Restore("church", store.Revision).Applied && store.Skip("church", store.Revision).Applied && store.Document.SkippedNodeIds.Contains("church"));
        });
        check("stale document progress and acquisition commands reject atomically", () =>
        {
            var store = new SessionController(SampleSession.Create()); var old = store.Revision; Require(store.MarkCurrent("church", old).Applied); var document = store.Document;
            Require(!store.Complete("camp", old).Applied && !store.ReplaceDocument(SampleSession.Create(), old).Applied && !store.Acquire("orb-sword", EquipmentPosition.MainHand, null, old).Applied && ReferenceEquals(store.Document, document));
        });
        check("new outing clears advanced context and changes all result identity", () =>
        {
            var store = new SessionController(SampleSession.Create()); Require(store.SetBuildContext(KnownContext(), store.Revision).Applied); var previous = store.Stamp;
            Require(store.StartNew(SampleSession.CreateManualTemplate()).Applied && store.SessionId != previous.SessionId && store.Revision > previous.Revision && !store.BuildContext.RelicsConfirmed && store.BuildContext.Rules.IsEmpty && store.BuildContext.Acquisition.IsEmpty && store.BuildContext.CatalogIdentities.IsEmpty && !store.IsCurrent(previous));
        });
        check("pinned confirmed player values survive conflicting current OCR", () =>
        {
            var store = new SessionController(SampleSession.Create()); Require(store.Pin("player", store.Revision).Applied); var observed = store.Document with { Player = store.Document.Player with { Level = 90 } };
            Require(!store.ApplyObservedDocument(observed, store.Stamp).Applied && store.Document.Player.Level == 5 && !store.Conflicts.IsEmpty && store.SourceStatus == ObservationStatus.Conflicting && store.GetDestinations().Value.Primary is null);
            Require(store.Unpin("player", store.Revision).Applied && store.ApplyObservedDocument(observed, store.Stamp).Applied && store.Document.Player.Level == 90 && store.Conflicts.IsEmpty);
        });
        check("pinned inventory recognizes semantic JSON equality without replacing confidence", () =>
        {
            var store = new SessionController(SampleSession.Create()); store.Pin("inventory", store.Revision); var roundtrip = SessionImporter.Load(SessionImporter.Serialize(store.Document)).Session!;
            Require(store.ApplyObservedDocument(roundtrip, store.Stamp).Applied && store.Conflicts.IsEmpty);
        });
        check("provider loss withholds stamped advice and rejects prior source result", () =>
        {
            var store = new SessionController(SampleSession.Create()); var stamp = store.Stamp; var observed = store.Document;
            Require(store.MarkSourceLost(store.Revision).Applied && store.SourceStatus == ObservationStatus.Stale && store.GetDestinations().Value.Primary is null && store.GetBuildAdvice().Value.Suggestions.IsEmpty);
            Require(!store.ApplyObservedDocument(observed, stamp).Applied && store.ReplaceDocument(observed, store.Revision).Applied && store.SourceStatus == ObservationStatus.Known);
        });
        check("fresh revision cannot acquire a stale-source candidate without reconfirming state", () =>
        {
            var store = new SessionController(SampleSession.Create()); store.MarkSourceLost(store.Revision);
            Require(!store.Acquire("orb-sword", EquipmentPosition.Carried, null, store.Revision).Applied);
            Require(store.ReplaceDocument(store.Document, store.Revision).Applied && store.Acquire("orb-sword", EquipmentPosition.Carried, null, store.Revision).Applied);
        });
        check("explicit offhand acquisition preserves current main and actual origin", () =>
        {
            var source = SampleSession.Create(); source = source with { OrbCandidates = source.OrbCandidates.SetItem(0, source.OrbCandidates[0] with { Origin = CandidateOrigin.Ground }) };
            var store = new SessionController(source); Require(store.Acquire("orb-sword", EquipmentPosition.OffHand, null, store.Revision, new() { Origin = CandidateOrigin.Ground, AcquisitionConfirmed = true }).Applied);
            Require(store.Document.Inventory.Single(item => item.Position == EquipmentPosition.MainHand).Id == "held-blade" && store.Document.Inventory.Single(item => item.Position == EquipmentPosition.OffHand).Origin == CandidateOrigin.Ground && store.Document.OrbCandidates.IsEmpty);
        });
        check("full inventory supports explicitly discarding a different physical item", () =>
        {
            var store = new SessionController(SampleSession.Create() with { InventoryCapacity = 2 }); var oldStamp = store.Stamp;
            Require(!store.Acquire("orb-sword", EquipmentPosition.MainHand, null, store.Revision).Applied);
            Require(store.Acquire("orb-sword", EquipmentPosition.MainHand, "held-passive", store.Revision).Applied && store.Document.Inventory.Length == 2 && store.Document.Inventory.Any(item => item.Id == "held-blade" && item.Position == EquipmentPosition.Carried) && !store.Document.Inventory.Any(item => item.Id == "held-passive") && !store.IsCurrent(oldStamp));
        });
        check("shop preview cannot create ownership or disguise candidate origin", () =>
        {
            var source = SampleSession.Create(); source = source with { OrbCandidates = source.OrbCandidates.SetItem(0, source.OrbCandidates[0] with { Origin = CandidateOrigin.Shop }) };
            var store = new SessionController(source); var count = source.Inventory.Length;
            Require(!store.Acquire("orb-sword", EquipmentPosition.Carried, null, store.Revision).Applied);
            Require(!store.Acquire("orb-sword", EquipmentPosition.Carried, null, store.Revision, new() { Origin = CandidateOrigin.Ground, AcquisitionConfirmed = true }).Applied);
            Require(!store.Acquire("orb-sword", EquipmentPosition.Carried, null, store.Revision, new() { Origin = CandidateOrigin.Shop, AcquisitionConfirmed = true }).Applied && store.Document.Inventory.Length == count);
        });
        check("confirmed shop acquisition uses only known sourced pre-purchase currency", () =>
        {
            var store = new SessionController(SampleSession.Create());
            Require(store.Acquire("orb-sword", EquipmentPosition.Carried, null, store.Revision, new() { Origin = CandidateOrigin.Shop, AcquisitionConfirmed = true, PurchaseConfirmed = true, Price = 70, AvailableCurrency = 100, FinancialSourceIds = ["fixture"] }).Applied && store.LastAcquisition!.RemainingCurrency == 30 && store.Document.Inventory.Last().Origin == CandidateOrigin.Shop);
            var poor = new SessionController(SampleSession.Create()); Require(!poor.Acquire("orb-sword", EquipmentPosition.Carried, null, poor.Revision, new() { Origin = CandidateOrigin.Shop, AcquisitionConfirmed = true, PurchaseConfirmed = true, Price = 70, AvailableCurrency = 20, FinancialSourceIds = ["fixture"] }).Applied);
        });
        check("unknown shop money can record explicitly confirmed actual purchase without arithmetic", () =>
        {
            var store = new SessionController(SampleSession.Create()); var result = store.Acquire("orb-sword", EquipmentPosition.Carried, null, store.Revision, new() { Origin = CandidateOrigin.Shop, AcquisitionConfirmed = true, PurchaseConfirmed = true });
            Require(result.Applied && store.LastAcquisition!.RemainingCurrency is null && result.Gaps.Any(gap => gap.Contains("未声明买得起")));
        });
        check("native identity stays separate from distinct physical instances", () =>
        {
            var source = SampleSession.Create(); var identity = new NativeItemIdentity("same-native-id", "invented-table", 12, "synthetic-hash");
            var context = KnownContext() with { CatalogIdentities = ImmutableDictionary<string, NativeItemIdentity>.Empty.Add("held-blade", identity).Add("orb-sword", identity) };
            var store = new SessionController(source); Require(store.SetBuildContext(context, store.Revision).Applied && store.Acquire("orb-sword", EquipmentPosition.Carried, null, store.Revision).Applied && store.BuildContext.CatalogIdentities.Count == 2 && store.Document.Inventory.Select(item => item.Id).Distinct().Count() == store.Document.Inventory.Length);
        });
        check("staged acquisition replacement prunes removed instance metadata but retains relics and rules", () =>
        {
            var source = SampleSession.Create() with { InventoryCapacity = 2 }; var identity = new NativeItemIdentity("native", "table", 2, "synthetic-hash");
            var context = KnownContext() with
            {
                CatalogIdentities = ImmutableDictionary<string, NativeItemIdentity>.Empty.Add("held-passive", identity).Add("orb-sword", identity).Add("orb-bow", identity),
                Acquisition = ImmutableDictionary<string, AcquisitionContext>.Empty.Add("orb-sword", new()).Add("orb-bow", new()), DiscardItemId = "held-passive",
                Relics = [new() { Id = "retained-relic", Name = "合成遗物", Confirmed = true, SourceIds = ["fixture"] }],
                Rules = [new() { Id = "retained-rule", Condition = ConditionState.Satisfied, Utility = 1, SourceIds = ["fixture"] }]
            };
            var original = new SessionController(source); Require(original.SetBuildContext(context, original.Revision).Applied);
            var staged = new SessionController(source); Require(staged.Acquire("orb-sword", EquipmentPosition.MainHand, "held-passive", staged.Revision).Applied && original.ReplaceDocument(staged.Document, original.Revision).Applied);
            Require(original.BuildContext.CatalogIdentities.Keys.SequenceEqual(new[] { "orb-sword" }) && original.BuildContext.Acquisition.Keys.SequenceEqual(new[] { "orb-sword" }) && original.BuildContext.DiscardItemId is null && original.BuildContext.Relics.Length == 1 && original.BuildContext.Rules.Length == 1 && BuildAdvisor.ValidateContext(original.Document, original.BuildContext).IsEmpty);
        });
        check("untimed useful choices have primary and at most two alternatives without line or ETA", () =>
        {
            var source = SampleSession.Create(); var unknown = source with { TimeBudgetSeconds = null, Edges = [], Nodes = [.. source.Nodes.Select(node => node with { ClearanceSeconds = null })] };
            var advice = DestinationAdvisor.Plan(unknown); Require(advice.Primary is not null && advice.Alternatives.Length <= 2 && !advice.HasTimedRoute && advice.Route.PathNodeIds.IsEmpty && advice.Route.TotalSeconds == 0 && advice.Gaps.Any(gap => gap.Contains("不估计到达时间")));
        });
        check("untimed recovery need outranks value while hard unknown and expert encounters remain withheld", () =>
        {
            var source = SampleSession.Create(); source = source with { TimeBudgetSeconds = null, Nodes = [.. source.Nodes.Select(node => node.Id == "church" ? node with { Tags = ["recovery"] } : node)] };
            var advice = DestinationAdvisor.Plan(source, DestinationNeed.Recovery); Require(advice.Primary?.NodeId == "church" && advice.Withheld.Any(node => node.NodeId == "hard") && advice.Withheld.Any(node => node.NodeId == "unknown") && advice.Withheld.Any(node => node.NodeId == "expert"));
        });
        check("unconfirmed current location cannot produce measured or untimed route advice", () =>
        {
            var source = SampleSession.Create(); var unknownSource = source.Sources["fixture"] with { ConfirmationStatus = "unconfirmed" }; source = source with { Sources = source.Sources.Add("unknown-current", unknownSource), Nodes = [.. source.Nodes.Select(node => node.Id == source.CurrentNodeId ? node with { SourceIds = ["unknown-current"] } : node)] };
            // Synthetic source status is internally consistent only when the mode is manual.
            source = source with { SourceMode = "manual", Sources = source.Sources.ToImmutableDictionary(pair => pair.Key, pair => pair.Value with { Kind = "manual", ConfirmationStatus = pair.Key == "unknown-current" ? "unconfirmed" : "manual-confirmed" }) };
            Require(SessionImporter.Validate(source).IsEmpty && RoutePlanner.Plan(source).Stops.IsEmpty && !RoutePlanner.Plan(source).HasDrawablePath && DestinationAdvisor.Plan(source).Primary is null);
        });
        check("destination progress refresh excludes completed skipped and current rewards", () =>
        {
            var source = SampleSession.Create() with { TimeBudgetSeconds = null }; var store = new SessionController(source); store.Complete("isolated", store.Revision); store.Skip("value", store.Revision); store.MarkCurrent("camp", store.Revision);
            var advice = store.GetDestinations().Value; Require(advice.Primary is not null && !new[] { advice.Primary.NodeId }.Concat(advice.Alternatives.Select(choice => choice.NodeId)).Any(id => id is "isolated" or "value" or "camp"));
        });
        check("known-timing destination keeps retained measured route", () => Require(DestinationAdvisor.Plan(SampleSession.Create()).Route.Stops.Select(stop => stop.NodeId).SequenceEqual(new[] { "church", "camp", "value" })));

        check("full build proposals require explicitly known relic context", () =>
        {
            var advice = BuildAdvisor.Evaluate(SampleSession.Create()); Require(advice.Suggestions.All(suggestion => suggestion.Action == BuildAction.Unresolved) && advice.Gaps.Any(gap => gap.Contains("遗物上下文")));
        });
        check("main offhand and carried effects are evaluated in their actual proposed positions", () =>
        {
            var source = SampleSession.Create(); var advice = BuildAdvisor.Evaluate(source, KnownContext());
            Require(advice.Suggestions.Any(suggestion => suggestion.CandidateId == "orb-sword" && suggestion.Action == BuildAction.UseAsMain));
            Require(advice.Suggestions.Any(suggestion => suggestion.CandidateId == "orb-sword" && suggestion.Action == BuildAction.UseAsOffHand));
            Require(!advice.Suggestions.Any(suggestion => suggestion.CandidateId == "orb-sword" && suggestion.Action == BuildAction.KeepForEffect));
            var carried = source with { OrbCandidates = [source.OrbCandidates[0] with { Effects = [Effect("carried-passive", ActivationScope.Carried)] }] };
            Require(BuildAdvisor.Evaluate(carried, KnownContext()).Suggestions.Any(suggestion => suggestion.Action == BuildAction.KeepForEffect));
        });
        check("unknown actual relic effect blocks actions instead of becoming zero", () =>
        {
            var context = KnownContext() with { Relics = [new() { Id = "actual-relic", Name = "合成实际遗物", Confirmed = true, SourceIds = ["fixture"], Effects = [Effect("unknown-relic-effect", ActivationScope.Unknown, null)] }] };
            Require(BuildAdvisor.Evaluate(SampleSession.Create(), context).Suggestions.All(suggestion => suggestion.Action == BuildAction.Unresolved));
        });
        check("malformed relic stacking and duplicate teammate identity fail context validation", () =>
        {
            var source = SampleSession.Create(); var bad = KnownContext() with { Relics = [new() { Id = "relic", Name = "合成遗物", Confirmed = true, SourceIds = ["fixture"], Effects = [Effect("known-effect", ActivationScope.Equipped) with { StackingKey = "" }] }] };
            Require(!BuildAdvisor.ValidateContext(source, bad).IsEmpty);
            var member = new TeammateBuildContext { Id = "same-member", Confirmed = true, RelicsConfirmed = true, SourceIds = ["fixture"], Intent = source.Intent, Inventory = source.Inventory, InventoryCapacity = 8, CapacitySourceIds = ["fixture"] };
            Require(!BuildAdvisor.ValidateContext(source, KnownContext() with { Teammates = [member, member] }).IsEmpty);
        });
        check("source-bound pair and relic rules apply only to the specified actual loadout", () =>
        {
            var context = KnownContext() with
            {
                Relics = [new() { Id = "known-relic", Name = "合成已确认遗物", Confirmed = true, SourceIds = ["fixture"], Effects = [Effect("relic-key", ActivationScope.Equipped, 2)] }],
                Rules = [new() { Id = "invented-pair", CharacterId = "近战角色A", MainFamily = "dagger", OffHandFamily = "greatsword", RequiredActiveEffectKeys = ["relic-key"], Condition = ConditionState.Satisfied, Utility = 10, Tactic = "合成已确认组合操作", SourceIds = ["fixture"] }]
            };
            var advice = BuildAdvisor.Evaluate(SampleSession.Create(), context); var offhand = advice.Suggestions.Single(suggestion => suggestion.CandidateId == "orb-sword" && suggestion.Position == EquipmentPosition.OffHand);
            Require(offhand.Action == BuildAction.UseAsOffHand && offhand.Reasons.Any(reason => reason.Contains("invented-pair")) && offhand.Tactic.Contains("合成已确认组合操作"));
            Require(!advice.Suggestions.Single(suggestion => suggestion.CandidateId == "orb-sword" && suggestion.Position == EquipmentPosition.MainHand).Reasons.Any(reason => reason.Contains("invented-pair")));
        });
        check("a different-character effect cannot unlock a conditional build rule", () =>
            RequireScopedRuleInactive(Effect("restricted-key", ActivationScope.Equipped) with { CharacterId = "different-character" }));
        check("a different-target effect cannot unlock a conditional build rule", () =>
            RequireScopedRuleInactive(Effect("restricted-key", ActivationScope.Equipped) with { TargetTag = "different-target" }));
        check("teammate offering requires that teammate actual context", () =>
        {
            var source = SampleSession.Create(); Require(!BuildAdvisor.Evaluate(source, KnownContext()).Suggestions.Any(suggestion => suggestion.Action == BuildAction.OfferToTeammate));
            var member = new TeammateBuildContext { Id = "teammate", Confirmed = true, RelicsConfirmed = true, SourceIds = ["fixture"], Intent = source.Intent with { CharacterId = "远程角色B" }, Inventory = source.Inventory, InventoryCapacity = 8, CapacitySourceIds = ["fixture"] };
            var context = KnownContext() with { Teammates = [member] };
            Require(BuildAdvisor.Evaluate(source, context).Suggestions.Any(suggestion => suggestion.CandidateId == "orb-bow" && suggestion.Action == BuildAction.OfferToTeammate && suggestion.TeammateId == "teammate"));
            Require(!BuildAdvisor.Evaluate(source, context with { Teammates = [member with { Confirmed = false }] }).Suggestions.Any(suggestion => suggestion.Action == BuildAction.OfferToTeammate));
        });
        check("teammate offering ignores owner-only discard and acquisition physical identities", () =>
        {
            var source = SampleSession.Create();
            var member = new TeammateBuildContext { Id = "distinct-teammate", Confirmed = true, RelicsConfirmed = true, SourceIds = ["fixture"], Intent = source.Intent with { CharacterId = "远程角色B" }, Inventory = [.. source.Inventory.Select(item => item with { Id = "member-" + item.Id })], InventoryCapacity = 8, CapacitySourceIds = ["fixture"] };
            var context = KnownContext() with { Teammates = [member], DiscardItemId = "held-passive", Acquisition = ImmutableDictionary<string, AcquisitionContext>.Empty.Add("held-passive", new() { Origin = CandidateOrigin.Manual }) };
            var suggestions = BuildAdvisor.Evaluate(source, context).Suggestions;
            Require(suggestions.Any(suggestion => suggestion.CandidateId == "orb-bow" && suggestion.Action == BuildAction.OfferToTeammate && suggestion.TeammateId == member.Id && suggestion.DiscardItemId is null));
        });
        check("shared shop origin does not transfer the owner's wallet or purchase confirmation to a teammate", () =>
        {
            var source = SampleSession.Create();
            source = source with { OrbCandidates = [.. source.OrbCandidates.Select(item => item.Id == "orb-bow" ? item with { Origin = CandidateOrigin.Shop } : item)] };
            var member = new TeammateBuildContext { Id = "member-with-unknown-wallet", Confirmed = true, RelicsConfirmed = true, SourceIds = ["fixture"], Intent = source.Intent with { CharacterId = "远程角色B" }, Inventory = [.. source.Inventory.Select(item => item with { Id = "member-" + item.Id })], InventoryCapacity = 8, CapacitySourceIds = ["fixture"] };
            var ownerMoney = new AcquisitionContext { Origin = CandidateOrigin.Shop, Price = 70, AvailableCurrency = 100, AcquisitionConfirmed = true, PurchaseConfirmed = true, FinancialSourceIds = ["fixture"] };
            var context = KnownContext() with { Teammates = [member], Acquisition = ImmutableDictionary<string, AcquisitionContext>.Empty.Add("orb-bow", ownerMoney) };
            var offers = BuildAdvisor.Evaluate(source, context).Suggestions.Where(suggestion => suggestion.CandidateId == "orb-bow" && suggestion.Action == BuildAction.OfferToTeammate && suggestion.TeammateId == member.Id).ToArray();
            Require(offers.Length > 0 && offers.All(suggestion => suggestion.Origin == CandidateOrigin.Shop && suggestion.Affordable is null && suggestion.Gaps.Any(gap => gap.Contains("不代表买得起"))) && context.Acquisition["orb-bow"] == ownerMoney && source.Inventory.Length == 2);
        });
        check("pooled items and unknown effect semantics remain unresolved in all placements", () =>
        {
            var advice = BuildAdvisor.Evaluate(SampleSession.Create(), KnownContext()); Require(advice.Suggestions.Where(suggestion => suggestion.CandidateId is "pool-only" or "orb-unknown").All(suggestion => suggestion.Action == BuildAction.Unresolved)); Require(advice.Suggestions.Where(suggestion => suggestion.CandidateId == "pool-only").All(suggestion => suggestion.Score is null));
        });
        check("shop comparison preserves unknown affordability and never mutates ownership", () =>
        {
            var source = SampleSession.Create(); source = source with { OrbCandidates = [source.OrbCandidates[0] with { Origin = CandidateOrigin.Shop }] }; var advice = BuildAdvisor.Evaluate(source, KnownContext());
            Require(advice.Suggestions.All(suggestion => suggestion.Origin == CandidateOrigin.Shop && suggestion.Affordable is null && suggestion.Gaps.Any(gap => gap.Contains("不代表买得起"))) && source.Inventory.Length == 2);
        });
        check("numeric equipment objective changes declared counter and preference priorities", () =>
        {
            var source = SampleSession.Create(); var overall = EquipmentAdvisor.Evaluate(source).Candidates.Single(candidate => candidate.ItemId == "orb-bow").Score;
            var counter = EquipmentAdvisor.Evaluate(source with { Intent = source.Intent with { Objective = PlanningObjective.BossCounter } }).Candidates.Single(candidate => candidate.ItemId == "orb-bow").Score;
            Require(counter == overall + 18);
        });

        check("a fresh refresh in the lead margin preserves one timely cue, never a late first observation", () =>
        {
            var clock = new Clock(); var context = CueContext();
            var scheduler = new CueScheduler(clock, [Profile()], Calibration() with { SchedulingLeadMargin = TimeSpan.FromMilliseconds(50) }, CueRuntimeMode.SyntheticTest);
            scheduler.UpdateContext(context);
            scheduler.Observe(Observe(context));
            clock.Now = TimeSpan.FromSeconds(.67);
            scheduler.Observe(Observe(context, observed: .67));
            Require(scheduler.Tick() is not null && scheduler.Tick() is null);
            Require(scheduler.Observe(Observe(context, "different", .67)).ScheduledAt is null && scheduler.Tick() is null);
        });
        check("frame practice virtual clock distinguishes warning and input frames", () =>
        {
            var drill = new FramePractice(60,90,12);
            drill.Advance(TimeSpan.FromSeconds(1.29));
            Require(!drill.Prompt);
            drill.Advance(TimeSpan.FromSeconds(1.30));
            Require(drill.Prompt && !drill.Done && drill.Beat==1);
            Require(drill.Record(TimeSpan.FromSeconds(1.45)) && Math.Abs(drill.Offset(1)!.Value+3)<.001);
            Require(!drill.Record(TimeSpan.FromSeconds(1.51)));
            Require(drill.Record(TimeSpan.FromSeconds(3.05)) && Math.Abs(drill.Offset(2)!.Value-3)<.001);
            Require(drill.Recorded==2 && Math.Abs(drill.MeanAbsoluteFrames!.Value-3)<.001);
        });
        check("late practice frames expire and do not queue another response", () =>
        {
            var drill = new FramePractice(30,45,6);
            Require(!drill.Record(TimeSpan.FromSeconds(.1)));
            drill.Advance(TimeSpan.FromSeconds(1.9));
            Require(!drill.Prompt && !drill.Offset(1).HasValue && drill.Beat==2);
            Require(!drill.Record(TimeSpan.FromSeconds(12.5)) && drill.Done && drill.MeanAbsoluteFrames==null);
        });
        check("repository ships zero enabled production cue profiles", () => Require(CueProfiles.Production.IsEmpty));
        check("static-event-only timing remains silent with explicit readiness gaps", () =>
        {
            var clock = new Clock(); var context = CueContext(); var scheduler = Scheduler(clock, context, Profile() with { StaticTimingOnly = true });
            Require(scheduler.Observe(Observe(context)).ScheduledAt is null && scheduler.Decision.Gaps.Any(gap => gap.Contains("静态事件"))); clock.Now = TimeSpan.FromSeconds(.7); Require(scheduler.Tick() is null);
        });
        check("validated synthetic occurrence schedules once and requires fresh continuation", () =>
        {
            var clock = new Clock(); var context = CueContext(); var scheduler = Scheduler(clock, context);
            Require(scheduler.Observe(Observe(context)).ScheduledAt == TimeSpan.FromSeconds(.7) && scheduler.Tick() is null);
            clock.Now = TimeSpan.FromSeconds(.65); scheduler.Observe(Observe(context, observed: .65)); clock.Now = TimeSpan.FromSeconds(.7);
            Require(scheduler.Tick() is { OccurrenceId: "one" } && scheduler.Tick() is null); scheduler.EndRecovery(); Require(scheduler.Observe(Observe(context, observed: .7)).ScheduledAt is null && scheduler.Tick() is null);
        });
        check("occluded or cancelled action cannot resurrect after recovery", () =>
        {
            var clock = new Clock(); var context = CueContext(); var scheduler = Scheduler(clock, context); scheduler.Observe(Observe(context)); clock.Now = TimeSpan.FromSeconds(.05); scheduler.Observe(Observe(context, observed: .05) with { Visible = false }); scheduler.EndRecovery();
            Require(scheduler.Observe(Observe(context, observed: .05)).ScheduledAt is null); clock.Now = TimeSpan.FromSeconds(.7); Require(scheduler.Tick() is null);
        });
        check("context revision source loss and unsupported variant cancel pending output", () =>
        {
            var clock = new Clock(); var context = CueContext(); var scheduler = Scheduler(clock, context); scheduler.Observe(Observe(context)); scheduler.UpdateContext(context with { Stamp = context.Stamp with { Revision = 2 } }); Require(scheduler.Tick() is null && scheduler.Observe(Observe(context)).ScheduledAt is null);
            var variant = Scheduler(new Clock(), context); Require(variant.Observe(Observe(context) with { Variant = "unsupported-body" }).ScheduledAt is null);
            var lost = Scheduler(new Clock(), context); lost.Observe(Observe(context)); lost.SourceLost(); Require(lost.Tick() is null);
        });
        check("stale observation and missed reaction deadline never emit late catchup", () =>
        {
            var clock = new Clock(); var context = CueContext(); var scheduler = Scheduler(clock, context); scheduler.Observe(Observe(context)); clock.Now = TimeSpan.FromSeconds(.7); Require(scheduler.Tick() is null);
            var freshClock = new Clock(); var late = Scheduler(freshClock, context); late.Observe(Observe(context)); freshClock.Now = TimeSpan.FromSeconds(.65); late.Observe(Observe(context, observed: .65)); freshClock.Now = TimeSpan.FromSeconds(.71); Require(late.Tick() is null && late.Decision.Gaps.Any(gap => gap.Contains("截止")));
        });
        check("declared scheduling margin tolerates dispatch jitter only before reaction deadline", () =>
        {
            var clock = new Clock(); var context = CueContext(); var scheduler = new CueScheduler(clock, [Profile()], Calibration() with { SchedulingLeadMargin = TimeSpan.FromMilliseconds(50) }, CueRuntimeMode.SyntheticTest); scheduler.UpdateContext(context);
            Require(scheduler.Observe(Observe(context)).ScheduledAt == TimeSpan.FromSeconds(.65)); clock.Now = TimeSpan.FromSeconds(.62); scheduler.Observe(Observe(context, observed: .62)); clock.Now = TimeSpan.FromSeconds(.67); Require(scheduler.Tick() is not null);
        });
        check("input calibration mismatch and synthetic data cannot enable production output", () =>
        {
            var context = CueContext() with { Device = CueInputDevice.Controller }; var scheduler = Scheduler(new Clock(), context); Require(scheduler.Observe(Observe(context)).ScheduledAt is null);
            var production = new CueScheduler(new Clock(), [Profile()], Calibration()); production.UpdateContext(CueContext()); Require(production.Observe(Observe(CueContext())).ScheduledAt is null && production.Decision.Gaps.Any(gap => gap.Contains("合成")));
        });
        check("malformed unbound cue observation fails silently rather than dereferencing a source", () =>
        {
            var scheduler = Scheduler(new Clock(), CueContext()); Require(scheduler.Observe(Observe(CueContext()) with { Context = null! }).ScheduledAt is null && scheduler.Tick() is null);
        });
        check("monotonic clock regression cancels previous occurrence", () =>
        {
            var clock = new Clock(); var context = CueContext(); var scheduler = Scheduler(clock, context); scheduler.Observe(Observe(context)); clock.Now = TimeSpan.FromSeconds(.65); scheduler.Observe(Observe(context, observed: .65)); clock.Now = TimeSpan.FromSeconds(.2); Require(scheduler.Tick() is null && scheduler.Decision.Gaps.Any(gap => gap.Contains("回退"))); clock.Now = TimeSpan.FromSeconds(.7); Require(scheduler.Observe(Observe(context, observed: .7)).ScheduledAt is null && scheduler.Tick() is null);
        });
    }
}
