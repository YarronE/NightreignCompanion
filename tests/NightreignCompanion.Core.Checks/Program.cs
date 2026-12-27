using System.Collections.Immutable;
using System.Text.Json.Nodes;
using NightreignCompanion.Core;

if (args.Length == 2 && args[0] == "--validate")
{
    var result = SessionImporter.Load(File.ReadAllText(args[1]));
    if (!result.IsValid)
    {
        foreach (var error in result.Errors) Console.Error.WriteLine(error);
        return 1;
    }
    var plan = RoutePlanner.Plan(result.Session!);
    Console.WriteLine($"VALID schema={result.Session!.SchemaVersion} mode={result.Session.SourceMode} stops={plan.Stops.Length} drawable={plan.HasDrawablePath} score={plan.Score} seconds={plan.TotalSeconds}");
    foreach (var gap in plan.Gaps) Console.WriteLine($"GAP {gap}");
    return 0;
}
if (args.Length == 2 && args[0] == "--write-samples")
{
    Directory.CreateDirectory(args[1]);
    File.WriteAllText(Path.Combine(args[1], "novice-session.synthetic.json"), SessionImporter.Serialize(SampleSession.Create()) + Environment.NewLine);
    File.WriteAllText(Path.Combine(args[1], "manual-session-template.json"), SessionImporter.Serialize(SampleSession.CreateManualTemplate()) + Environment.NewLine);
    Console.WriteLine("Wrote two original fixtures. Synthetic data has no game validity.");
    return 0;
}

var total = 0;
var failed = 0;
void Check(string name, Action assertion)
{
    total++;
    try { assertion(); Console.WriteLine($"PASS {name}"); }
    catch (Exception exception) { failed++; Console.Error.WriteLine($"FAIL {name}: {exception.Message}"); }
}
static void Require(bool value, string message = "Behavior differed from expected") { if (!value) throw new Exception(message); }
static SessionDocument EditNode(SessionDocument session, string id, Func<MapNode, MapNode> edit) => session with { Nodes = [.. session.Nodes.Select(n => n.Id == id ? edit(n) : n)] };
static SessionDocument EditItem(SessionDocument session, string id, Func<EquipmentItem, EquipmentItem> edit) => session with { OrbCandidates = [.. session.OrbCandidates.Select(i => i.Id == id ? edit(i) : i)] };
static SessionDocument Objective(SessionDocument session, PlanningObjective objective) => session with { Intent = session.Intent with { Objective = objective } };
static JsonObject Tree(SessionDocument session) => JsonNode.Parse(SessionImporter.Serialize(session))!.AsObject();
static void Rejected(JsonObject tree) { var result = SessionImporter.Load(tree.ToJsonString()); Require(!result.IsValid && result.Session is null && result.Errors.Length > 0, "Invalid input was not rejected atomically"); }
var sample = SampleSession.Create();
var valuePlan = RoutePlanner.Plan(sample);

Check("strict sample roundtrip", () => { var loaded = SessionImporter.Load(SessionImporter.Serialize(sample)); Require(loaded.IsValid, string.Join("; ", loaded.Errors)); Require(loaded.Session!.Sources["fixture"].Kind == "synthetic"); });
Check("manual empty template is valid and draws nothing", () => { var document = SessionImporter.Load(SessionImporter.Serialize(SampleSession.CreateManualTemplate())); Require(document.IsValid, string.Join("; ", document.Errors)); var plan = RoutePlanner.Plan(document.Session!); Require(plan.Stops.IsEmpty && !plan.HasDrawablePath && plan.Gaps.Any()); });
Check("global sequence beats greedy first objective reward", () => Require(valuePlan.Stops.Select(s => s.NodeId).SequenceEqual(new[] { "church", "camp", "value" }) && valuePlan.Score == 55));
Check("three-stop horizon and budget reserve", () => Require(valuePlan.Stops.Length == 3 && valuePlan.TotalSeconds == 190 && valuePlan.TotalSeconds <= sample.TimeBudgetSeconds));
Check("high reward cannot bypass level feasibility", () => Require(!valuePlan.Stops.Any(s => s.NodeId == "hard") && valuePlan.Alternatives.Any(a => a.NodeId == "hard" && a.Reason.Contains("等级不足"))));
Check("unknown encounter requirement withheld", () => Require(valuePlan.Alternatives.Any(a => a.NodeId == "unknown" && a.Reason.Contains("未知"))));
Check("expert variants withheld", () => Require(valuePlan.Alternatives.Any(a => a.NodeId == "expert" && a.Reason.Contains("高手"))));
Check("missing actual matchup withheld despite nominal levels", () => Require(valuePlan.Alternatives.Any(a => a.NodeId == "matchup" && a.Reason.Contains("缺少当前"))));
Check("unconnected point has no fabricated edge", () => Require(!valuePlan.PathNodeIds.Contains("isolated") && valuePlan.Alternatives.Any(a => a.NodeId == "isolated" && a.Reason.Contains("连接"))));
Check("boss objective reranks sequence", () => Require(RoutePlanner.Plan(Objective(sample, PlanningObjective.BossCounter)).Stops[0].NodeId == "counter"));
Check("preferred weapon objective reranks sequence", () => Require(RoutePlanner.Plan(Objective(sample, PlanningObjective.PreferredWeapon)).Stops[0].NodeId == "preferred"));
Check("reserve competes with travel and clearing time", () => { var plan = RoutePlanner.Plan(sample with { TimeBudgetSeconds = 100, ReserveSeconds = 40 }); Require(plan.Stops.Length == 1 && plan.Stops[0].NodeId == "church" && plan.TotalSeconds == 80); });
Check("unknown remaining time cannot produce timed route", () => { var plan = RoutePlanner.Plan(sample with { TimeBudgetSeconds = null }); Require(plan.Stops.IsEmpty && !plan.HasDrawablePath && plan.Gaps.Any(g => g.Contains("剩余时间"))); });
Check("unknown clearing time withheld", () => { var plan = RoutePlanner.Plan(EditNode(sample, "camp", n => n with { ClearanceSeconds = null })); Require(!plan.PathNodeIds.Contains("camp")); });
Check("missing coordinate suppresses all polyline geometry", () => { var plan = RoutePlanner.Plan(EditNode(sample, "church", n => n with { Position = null })); Require(plan.Stops.Length > 0 && !plan.HasDrawablePath && plan.PathNodeIds.IsEmpty); });
Check("unknown edge cannot connect rewards", () => { var plan = RoutePlanner.Plan(sample with { Edges = [.. sample.Edges.Select(e => e.To == "church" ? e with { TravelSeconds = null } : e)] }); Require(!plan.PathNodeIds.Contains("church") && plan.Gaps.Any(g => g.Contains("连接"))); });
Check("infeasible intermediate encounter blocks valuable downstream", () => { var plan = RoutePlanner.Plan(EditNode(sample, "church", n => n with { HasEncounter = true, Requirements = sample.Nodes.Single(n => n.Id == "hard").Requirements })); Require(!plan.Stops.Any(s => s.NodeId is "camp" or "value")); });
Check("future counter reward never satisfies later encounter", () => { var plan = RoutePlanner.Plan(Objective(sample, PlanningObjective.BossCounter)); Require(plan.Stops.Any(s => s.NodeId == "counter") && !plan.Stops.Any(s => s.NodeId == "matchup")); });
Check("completed stop remains cleared transit without repeated reward", () => { var plan = RoutePlanner.Plan(sample with { CompletedNodeIds = ["church"] }); Require(plan.PathNodeIds.Contains("church") && !plan.Stops.Any(s => s.NodeId == "church") && plan.Stops.Any(s => s.NodeId == "value")); });
Check("skipped reward can transit only after same feasibility check", () => { var plan = RoutePlanner.Plan(sample with { SkippedNodeIds = ["church"] }); Require(plan.PathNodeIds.Contains("church") && !plan.Stops.Any(s => s.NodeId == "church")); var blocked = RoutePlanner.Plan(EditNode(sample with { SkippedNodeIds = ["church"] }, "church", n => n with { HasEncounter = true, Requirements = sample.Nodes.Single(n => n.Id == "hard").Requirements })); Require(!blocked.PathNodeIds.Contains("church")); });
Check("wrong day excluded", () => { var plan = RoutePlanner.Plan(sample with { Day = 2 }); Require(plan.Stops.IsEmpty); });
Check("held counter coverage removes repeated route bonus", () => { var held = sample.Inventory[0] with { CounterUtilities = sample.Nodes.Single(n => n.Id == "counter").CounterUtilities }; var covered = sample with { Inventory = sample.Inventory.SetItem(0, held), Edges = [.. sample.Edges.Where(e => e.To != "matchup")] }; Require(RoutePlanner.Plan(Objective(covered, PlanningObjective.BossCounter)).Stops[0].NodeId == "church"); });
Check("repeated counter stop cannot multiply objective benefit", () => { var duplicate = EditNode(sample, "camp", n => n with { CounterUtilities = sample.Nodes.Single(n => n.Id == "counter").CounterUtilities }); var plan = RoutePlanner.Plan(Objective(duplicate, PlanningObjective.BossCounter)); Require(plan.Score == 55 + 12 * 4, $"score {plan.Score}"); });
Check("source-bound healing guidance applies once at configured deficit", () => { var rule = new GuidanceRule { Id = "healing", Kind = GuidanceKind.LowHealingStop, MatchTag = "church", Threshold = 3, UtilityBonus = 7, Explanation = "合成治疗不足时补给", SourceIds = ["fixture"] }; var plan = RoutePlanner.Plan(sample with { GuidanceRules = [rule] }); Require(plan.Score == 62 && plan.Stops.SelectMany(s => s.Reasons).Count(r => r.Contains("指导规则 healing")) == 1); var notApplied = RoutePlanner.Plan(sample with { GuidanceRules = [rule with { Threshold = 2 }] }); Require(notApplied.Score == 55); });
Check("guidance avoidance cannot be compensated by reward", () => { var modified = EditNode(sample, "church", n => n with { HasEncounter = true, Requirements = sample.Nodes.Single(n => n.Id == "camp").Requirements, Tags = ["avoid"] }); var rule = new GuidanceRule { Id = "avoid", Kind = GuidanceKind.EncounterAvoidance, MatchTag = "avoid", Explanation = "合成新手避免分支", SourceIds = ["fixture"] }; Require(!RoutePlanner.Plan(modified with { GuidanceRules = [rule] }).PathNodeIds.Contains("church")); });
Check("equipment choice changes with selected character", () => { var melee = EquipmentAdvisor.Evaluate(sample); var ranged = EquipmentAdvisor.Evaluate(sample with { Intent = sample.Intent with { CharacterId = "远程角色B" } }); Require(melee.Candidates.Single(c => c.IsRecommended).ItemId == "orb-sword"); Require(ranged.Candidates.Single(c => c.IsRecommended).ItemId == "orb-bow"); });
Check("pooled loot is not actionable inventory", () => { var pooled = EquipmentAdvisor.Evaluate(sample).Candidates.Single(c => c.ItemId == "pool-only"); Require(pooled.Score is null && pooled.Decision == AdviceDecision.Unresolved && !pooled.IsRecommended); });
Check("inactive carried hand effect gives zero benefit", () => { var comparison = EquipmentAdvisor.Evaluate(sample).Candidates.Single(c => c.ItemId == "orb-sword"); Require(comparison.Score == 37 && comparison.CurrentScore == 14, $"scores {comparison.Score}/{comparison.CurrentScore}"); Require(comparison.Reasons.Any(r => r.Contains("需要 手持"))); });
Check("offhand is held and preserved while carried hand effect stays inactive", () => { var offhand = sample with { Inventory = sample.Inventory.SetItem(1, sample.Inventory[1] with { Position = EquipmentPosition.OffHand }) }; var comparison = EquipmentAdvisor.Evaluate(offhand).Candidates.Single(c => c.ItemId == "orb-sword"); Require(comparison.Score == 137 && comparison.CurrentScore == 114 && comparison.Reasons.Any(r => r.Contains("副手持有"))); Require(EquipmentAdvisor.AcceptCandidate(offhand, "orb-sword").Inventory.Single(i => i.Id == "held-passive").Position == EquipmentPosition.OffHand); });
Check("unknown candidate stacking stays unresolved despite higher partial score", () => { var comparison = EquipmentAdvisor.Evaluate(sample).Candidates.Single(c => c.ItemId == "orb-unknown"); Require(comparison.Gaps.Any(g => g.Contains("叠加或评价未知")) && comparison.Decision == AdviceDecision.Unresolved && !comparison.IsRecommended && comparison.Score > 37); });
Check("unknown old-main effect blocks apparent strong replacement", () => { var unknown = sample.OrbCandidates.Single(i => i.Id == "orb-unknown").Effects[0]; var changed = sample with { Inventory = sample.Inventory.SetItem(0, sample.Inventory[0] with { Effects = sample.Inventory[0].Effects.Add(unknown) }) }; Require(EquipmentAdvisor.Evaluate(changed).Candidates.All(c => !c.IsRecommended)); });
Check("old passive remains only with confirmed carried scope", () => { var changed = sample with { Inventory = sample.Inventory.SetItem(0, sample.Inventory[0] with { Effects = [sample.Inventory[0].Effects[0] with { Scope = ActivationScope.InHand }] }) }; var comparison = EquipmentAdvisor.Evaluate(changed).Candidates.Single(c => c.ItemId == "orb-sword"); Require(comparison.Score == 35 && comparison.CurrentScore == 14); });
Check("unmet or unknown tactics do not become recommendations", () => { var changed = EditItem(sample, "orb-sword", i => i with { Tactics = [.. i.Tactics.Select(t => t with { Condition = ConditionState.NotSatisfied })] }); var comparison = EquipmentAdvisor.Evaluate(changed).Candidates.Single(c => c.ItemId == "orb-sword"); Require(comparison.Decision == AdviceDecision.Unresolved && !comparison.IsRecommended && comparison.Tactic == ""); });
Check("full capacity replaces old main and removes its passive", () => { var full = sample with { InventoryCapacity = sample.Inventory.Length }; var advice = EquipmentAdvisor.Evaluate(full).Candidates.Single(c => c.ItemId == "orb-sword"); Require(advice.IsRecommended && advice.DropsPreviousMain && advice.ReplacedItemId == "held-blade" && advice.Score == 35); var accepted = EquipmentAdvisor.AcceptCandidate(full, "orb-sword"); Require(accepted.Inventory.Length == full.InventoryCapacity && accepted.Inventory.All(i => i.Id != "held-blade")); });
Check("unknown capacity cannot silently accept", () => Require(EquipmentAdvisor.Evaluate(sample with { InventoryCapacity = null }).Candidates.All(c => !c.IsRecommended)));
Check("accepted candidate replaces main position and clears stale candidates", () => { var accepted = EquipmentAdvisor.AcceptCandidate(sample, "orb-sword"); Require(accepted.OrbCandidates.IsEmpty && accepted.Inventory.Single(i => i.Position == EquipmentPosition.MainHand).Id == "orb-sword" && accepted.Inventory.Single(i => i.Id == "held-blade").Position == EquipmentPosition.Carried); Require(sample.OrbCandidates.Length == 4 && sample.Inventory.Length == 2); });
Check("new observed inventory can satisfy matchup on recompute", () => { var accepted = EquipmentAdvisor.AcceptCandidate(sample, "orb-sword"); Require(!RoutePlanner.Plan(accepted).Alternatives.Any(a => a.NodeId == "matchup" && a.Reason.Contains("缺少当前"))); });

Check("reject duplicate node identities atomically", () => { var tree = Tree(sample); tree["nodes"]!.AsArray().Add(tree["nodes"]![0]!.DeepClone()); Rejected(tree); });
Check("reject invalid edge IDs", () => { var tree = Tree(sample); tree["edges"]![0]!["to"] = "not-a-node"; Rejected(tree); });
Check("reject nonfinite numeric JSON", () => { var json = SessionImporter.Serialize(sample).Replace("\"timeBudgetSeconds\": 400", "\"timeBudgetSeconds\": 1e999"); var loaded = SessionImporter.Load(json); Require(!loaded.IsValid && loaded.Session is null); });
Check("reject out of bounds coordinates", () => { var tree = Tree(sample); tree["nodes"]![0]!["position"]!["x"] = 1.1; Rejected(tree); });
Check("reject negative times and utility", () => { var tree = Tree(sample); tree["edges"]![0]!["travelSeconds"] = -1; Rejected(tree); });
Check("reject unknown source reference", () => { var tree = Tree(sample); tree["nodes"]![0]!["sourceIds"]![0] = "missing"; Rejected(tree); });
Check("reject incompatible schema", () => { var tree = Tree(sample); tree["schemaVersion"] = 99; Rejected(tree); });
Check("reject invalid source mode", () => { var tree = Tree(sample); tree["sourceMode"] = "live"; Rejected(tree); });
Check("reject synthetic content relabeled manual", () => { var tree = Tree(sample); tree["sourceMode"] = "manual"; Rejected(tree); });
Check("reject synthetic confirmation disguised as manual source", () => { var tree = Tree(SampleSession.CreateManualTemplate()); tree["sources"]!["manual-input"]!["confirmationStatus"] = "synthetic"; Rejected(tree); });
Check("reject duplicate JSON properties including source dictionary IDs", () => { var json = SessionImporter.Serialize(sample).Replace("\"schemaVersion\": 1", "\"schemaVersion\": 1, \"schemaVersion\": 1"); var loaded = SessionImporter.Load(json); Require(!loaded.IsValid && loaded.Errors.Any(e => e.Contains("重复 JSON"))); });
Check("reject missing encounter flag rather than assume no combat", () => { var tree = Tree(sample); tree["nodes"]![0]!.AsObject().Remove("hasEncounter"); Rejected(tree); });
Check("reject contradictory encounter flag and prerequisites", () => { var tree = Tree(sample); tree["nodes"]![2]!["hasEncounter"] = false; Rejected(tree); });
Check("reject malformed nested nulls without exception", () => { foreach (var key in new[] { "player", "intent", "sources", "nodes", "edges", "inventory", "orbCandidates" }) { var tree = Tree(sample); tree[key] = null; Rejected(tree); } var nested = Tree(sample); nested["nodes"]![0] = null; Rejected(nested); });
Check("reject integer enum and unknown field", () => { var tree = Tree(sample); tree["intent"]!["objective"] = 1; Rejected(tree); var unknown = Tree(sample); unknown["pretendLive"] = true; Rejected(unknown); });
Check("unknown build is retained as visible provenance gap", () => { var source = sample.Sources["fixture"] with { BuildVersion = null }; var changed = sample with { Sources = sample.Sources.SetItem("fixture", source) }; var loaded = SessionImporter.Load(SessionImporter.Serialize(changed)); Require(loaded.IsValid && RoutePlanner.Plan(loaded.Session!).Gaps.Any(g => g.Contains("未知游戏版本"))); });
Check("conflicting sources stay separate and dependent route withheld", () => { var other = sample.Sources["fixture"] with { Title = "合成矛盾来源" }; var sources = sample.Sources.Add("other", other).SetItem("fixture", sample.Sources["fixture"] with { ConflictsWith = ["other"] }); var changed = sample with { Sources = sources }; var loaded = SessionImporter.Load(SessionImporter.Serialize(changed)); Require(loaded.IsValid && loaded.Session!.Sources.Count == 2 && RoutePlanner.Plan(loaded.Session).Stops.IsEmpty); });

OfflineChecks.Run(Check);
RelicChecks.Run(Check);
Console.WriteLine($"{total - failed}/{total} acceptance checks passed. Synthetic software checks do not validate game data or live play.");
return failed == 0 ? 0 : 1;
