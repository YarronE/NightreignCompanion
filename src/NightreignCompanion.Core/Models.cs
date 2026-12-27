using System.Collections.Immutable;

namespace NightreignCompanion.Core;

public enum PlanningObjective { OverallValue, BossCounter, PreferredWeapon }
public enum EquipmentPosition { None, MainHand, OffHand, Equipped, Carried }
public enum ActivationScope { Unknown, InHand, Equipped, Carried }
public enum ConditionState { Unknown, Satisfied, NotSatisfied }
public enum StackingMode { Unknown, Additive, Unique }
public enum GuidanceKind { LowHealingStop, MissingCounter, PreferredFamily, EncounterAvoidance }
public enum AdviceDecision { Keep, Replace, Unresolved }

public sealed record SourceReference
{
    public string Title { get; init; } = "";
    public string Kind { get; init; } = "";
    public string Location { get; init; } = "";
    public string Locator { get; init; } = "";
    public string? BuildVersion { get; init; }
    public string? ObservedAt { get; init; }
    public string Confidence { get; init; } = "";
    public string ConfirmationStatus { get; init; } = "";
    public string NoviceApplicability { get; init; } = "";
    public ImmutableArray<string> ConflictsWith { get; init; } = [];
}

public sealed record PlayerReadiness
{
    public int? Level { get; init; }
    public int? Upgrade { get; init; }
    public int? Flasks { get; init; }
    public double? MaxNoviceBurden { get; init; }
}

public sealed record PlayerIntent
{
    public string CharacterId { get; init; } = "";
    public string TargetTag { get; init; } = "";
    public string PreferredWeaponFamily { get; init; } = "";
    public PlanningObjective Objective { get; init; }
}

public sealed record SourcedValue
{
    public string Key { get; init; } = "";
    public string Label { get; init; } = "";
    public double Value { get; init; }
    public ImmutableArray<string> SourceIds { get; init; } = [];
}

public sealed record MapPoint
{
    public double X { get; init; }
    public double Y { get; init; }
}

public sealed record EncounterRequirements
{
    public int? MinimumLevel { get; init; }
    public int? MinimumUpgrade { get; init; }
    public int? MinimumFlasks { get; init; }
    public double? NoviceBurden { get; init; }
    public bool? ExpertOnly { get; init; }
    public ImmutableArray<string> RequiredCounterTags { get; init; } = [];
    public ImmutableArray<string> SourceIds { get; init; } = [];
}

public sealed record MapNode
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public int Day { get; init; } = 1;
    public bool IsRewardStop { get; init; } = true;
    public bool HasEncounter { get; init; }
    public MapPoint? Position { get; init; }
    public double? ClearanceSeconds { get; init; }
    public EncounterRequirements? Requirements { get; init; }
    public ImmutableArray<string> Tags { get; init; } = [];
    public ImmutableArray<SourcedValue> Rewards { get; init; } = [];
    public ImmutableArray<SourcedValue> CounterUtilities { get; init; } = [];
    public ImmutableArray<SourcedValue> WeaponUtilities { get; init; } = [];
    public ImmutableArray<string> SourceIds { get; init; } = [];
}

public sealed record MapEdge
{
    public string From { get; init; } = "";
    public string To { get; init; } = "";
    public double? TravelSeconds { get; init; }
    public bool Confirmed { get; init; }
    public ImmutableArray<string> SourceIds { get; init; } = [];
}

public sealed record GuidanceRule
{
    public string Id { get; init; } = "";
    public GuidanceKind Kind { get; init; }
    public string MatchTag { get; init; } = "";
    public string CharacterId { get; init; } = "";
    public double? Threshold { get; init; }
    public double UtilityBonus { get; init; }
    public string Explanation { get; init; } = "";
    public ImmutableArray<string> SourceIds { get; init; } = [];
}

public sealed record RolledEffect
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public bool Confirmed { get; init; }
    public double? Utility { get; init; }
    public ActivationScope Scope { get; init; }
    public ConditionState Condition { get; init; }
    public StackingMode Stacking { get; init; }
    public string StackingKey { get; init; } = "";
    public string CharacterId { get; init; } = "";
    public string TargetTag { get; init; } = "";
    public ImmutableArray<string> SourceIds { get; init; } = [];
}

public sealed record PlayTactic
{
    public string CharacterId { get; init; } = "";
    public string Text { get; init; } = "";
    public string Conditions { get; init; } = "";
    public ConditionState Condition { get; init; }
    public ImmutableArray<string> SourceIds { get; init; } = [];
}

public sealed record EquipmentItem
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string WeaponFamily { get; init; } = "";
    public bool Confirmed { get; init; }
    public bool IsPoolOnly { get; init; }
    public CandidateOrigin? Origin { get; init; }
    public EquipmentPosition Position { get; init; }
    public double? BaseUtility { get; init; }
    public ImmutableArray<SourcedValue> CharacterUtilities { get; init; } = [];
    public ImmutableArray<SourcedValue> CounterUtilities { get; init; } = [];
    public ImmutableArray<SourcedValue> WeaponUtilities { get; init; } = [];
    public ImmutableArray<RolledEffect> Effects { get; init; } = [];
    public ImmutableArray<PlayTactic> Tactics { get; init; } = [];
    public ImmutableArray<string> SourceIds { get; init; } = [];
}

public sealed record SessionDocument
{
    public int SchemaVersion { get; init; } = 1;
    public string SourceMode { get; init; } = "synthetic";
    public string MapId { get; init; } = "";
    public int Day { get; init; } = 1;
    public string CurrentNodeId { get; init; } = "";
    public PlayerReadiness Player { get; init; } = new();
    public PlayerIntent Intent { get; init; } = new();
    public double? TimeBudgetSeconds { get; init; }
    public double? ReserveSeconds { get; init; }
    public ImmutableArray<string> CompletedNodeIds { get; init; } = [];
    public ImmutableArray<string> SkippedNodeIds { get; init; } = [];
    public ImmutableArray<MapNode> Nodes { get; init; } = [];
    public ImmutableArray<MapEdge> Edges { get; init; } = [];
    public ImmutableArray<EquipmentItem> Inventory { get; init; } = [];
    public int? InventoryCapacity { get; init; }
    public ImmutableArray<string> InventoryCapacitySourceIds { get; init; } = [];
    public ImmutableArray<EquipmentItem> OrbCandidates { get; init; } = [];
    public ImmutableArray<GuidanceRule> GuidanceRules { get; init; } = [];
    public ImmutableDictionary<string, SourceReference> Sources { get; init; } = ImmutableDictionary<string, SourceReference>.Empty;
}

public sealed record RouteStop(string NodeId, string Name, double ArrivalSeconds, double Score, ImmutableArray<string> Reasons);
public sealed record ExcludedNode(string NodeId, string Name, string Reason);
public sealed record RoutePlan
{
    public ImmutableArray<RouteStop> Stops { get; init; } = [];
    public ImmutableArray<string> PathNodeIds { get; init; } = [];
    public double TotalSeconds { get; init; }
    public double Score { get; init; }
    public bool HasDrawablePath { get; init; }
    public ImmutableArray<string> Reasons { get; init; } = [];
    public ImmutableArray<string> Gaps { get; init; } = [];
    public ImmutableArray<ExcludedNode> Alternatives { get; init; } = [];
}

public sealed record EquipmentComparison
{
    public string ItemId { get; init; } = "";
    public string Name { get; init; } = "";
    public double? Score { get; init; }
    public double? CurrentScore { get; init; }
    public bool IsRecommended { get; init; }
    public bool DropsPreviousMain { get; init; }
    public string ReplacedItemId { get; init; } = "";
    public AdviceDecision Decision { get; init; }
    public string Tactic { get; init; } = "";
    public ImmutableArray<string> Reasons { get; init; } = [];
    public ImmutableArray<string> Gaps { get; init; } = [];
}

public sealed record EquipmentAdvice
{
    public ImmutableArray<EquipmentComparison> Candidates { get; init; } = [];
    public ImmutableArray<string> Gaps { get; init; } = [];
}
