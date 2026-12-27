using System.Collections.Immutable;

namespace NightreignCompanion.Core;

public sealed record SessionStamp(string SessionId, long Revision, long SourceGeneration);
public enum ObservationStatus { Known, Unknown, Stale, Conflicting }
public enum CandidateOrigin { Manual, Orb, Ground, Shop }
public sealed record AcquisitionContext
{
    public CandidateOrigin Origin { get; init; }
    public bool AcquisitionConfirmed { get; init; }
    public bool PurchaseConfirmed { get; init; }
    public decimal? Price { get; init; }
    public decimal? AvailableCurrency { get; init; }
    public ImmutableArray<string> FinancialSourceIds { get; init; } = [];
}
public sealed record AcquisitionReceipt(string PhysicalItemId, EquipmentPosition Position, string? DiscardedItemId, CandidateOrigin Origin, decimal? RemainingCurrency, SessionStamp InputStamp);
public sealed record SessionConflict(string Field, string Reason, SessionStamp ObservationStamp);
public sealed record SessionChangeResult(bool Applied, SessionDocument Document, long Revision, ImmutableArray<string> Errors, ImmutableArray<string> Gaps);
public sealed record StampedAdvice<T>(SessionStamp Stamp, T Value);

/// <summary>Serial, atomic session commands. No command grants unobserved rewards or game input.</summary>
public sealed class SessionController
{
    public SessionDocument Document { get; private set; }
    public long Revision { get; private set; } = 1;
    public string SessionId { get; private set; } = Guid.NewGuid().ToString("N");
    public long SourceGeneration { get; private set; } = 1;
    public ObservationStatus SourceStatus { get; private set; } = ObservationStatus.Known;
    public SessionStamp Stamp => new(SessionId, Revision, SourceGeneration);
    public ImmutableArray<SessionConflict> Conflicts { get; private set; } = [];
    public AcquisitionReceipt? LastAcquisition { get; private set; }
    public BuildContext BuildContext { get; private set; } = new();
    private ImmutableHashSet<string> _pins = ImmutableHashSet<string>.Empty;
    private static readonly ImmutableHashSet<string> PinFields = ImmutableHashSet.Create(StringComparer.Ordinal, "day", "map", "location", "player", "intent", "inventory", "candidates");

    public SessionController(SessionDocument document)
    {
        var errors = SessionImporter.Validate(document);
        if (!errors.IsEmpty) throw new ArgumentException(string.Join(" ", errors), nameof(document));
        Document = document;
    }
    public bool IsCurrent(SessionStamp stamp) => stamp == Stamp;
    private SessionChangeResult Result(bool applied, IEnumerable<string>? errors = null, IEnumerable<string>? gaps = null) => new(applied, Document, Revision, errors is null ? [] : [.. errors], gaps is null ? [] : [.. gaps]);
    private SessionChangeResult Failure(string error) => Result(false, [error]);
    private SessionChangeResult Commit(SessionDocument document, long expectedRevision, IEnumerable<string>? gaps = null)
    {
        if (expectedRevision != Revision) return Failure("会话已变化，请重新计算后再确认。");
        var errors = SessionImporter.Validate(document);
        if (!errors.IsEmpty) return Result(false, errors);
        Document = document; Revision++; Conflicts = []; LastAcquisition = null;
        var physicalIds = document.Inventory.Concat(document.OrbCandidates).Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        BuildContext = BuildContext with
        {
            CatalogIdentities = BuildContext.CatalogIdentities.Where(pair => physicalIds.Contains(pair.Key)).ToImmutableDictionary(),
            Acquisition = BuildContext.Acquisition.Where(pair => physicalIds.Contains(pair.Key)).ToImmutableDictionary(),
            DiscardItemId = BuildContext.DiscardItemId is { } discard && document.Inventory.Any(item => item.Id == discard) ? discard : null
        };
        return Result(true, gaps: gaps);
    }
    public SessionChangeResult ReplaceDocument(SessionDocument document, long expectedRevision)
    {
        var result = Commit(document, expectedRevision);
        if (result.Applied) SourceStatus = ObservationStatus.Known;
        return result;
    }
    public SessionChangeResult StartNew(SessionDocument document)
    {
        var result = Commit(document, Revision);
        if (!result.Applied) return result;
        SessionId = Guid.NewGuid().ToString("N"); SourceGeneration++; SourceStatus = ObservationStatus.Known; _pins = ImmutableHashSet<string>.Empty; BuildContext = new();
        return Result(true);
    }
    public SessionChangeResult Pin(string field, long expectedRevision)
    {
        if (expectedRevision != Revision) return Failure("确认时的会话版本已变化。");
        if (!PinFields.Contains(field)) return Failure("只能确认 day/map/location/player/intent/inventory/candidates。");
        _pins = _pins.Add(field); Revision++; return Result(true);
    }
    public SessionChangeResult Unpin(string field, long expectedRevision)
    {
        if (expectedRevision != Revision) return Failure("会话已变化。");
        if (!PinFields.Contains(field)) return Failure("未识别的确认字段。");
        _pins = _pins.Remove(field); Revision++; if (!Conflicts.IsEmpty) SourceStatus = ObservationStatus.Unknown; Conflicts = []; return Result(true);
    }
    public SessionChangeResult ApplyObservedDocument(SessionDocument observed, SessionStamp inputStamp)
    {
        if (!IsCurrent(inputStamp)) return Failure("旧会话、旧来源或旧版本观察不得覆盖当前状态。");
        var errors = SessionImporter.Validate(observed);
        if (!errors.IsEmpty) return Result(false, errors);
        bool Changed(string field) => field switch
        {
            "day" => observed.Day != Document.Day, "map" => observed.MapId != Document.MapId,
            "location" => observed.CurrentNodeId != Document.CurrentNodeId,
            "player" => observed.Player != Document.Player, "intent" => observed.Intent != Document.Intent,
            "inventory" => !SameItems(observed.Inventory, Document.Inventory), "candidates" => !SameItems(observed.OrbCandidates, Document.OrbCandidates), _ => false
        };
        var conflicts = _pins.Where(Changed).Select(field => new SessionConflict(field, "新观察与已确认值不同，需显式校正；保留原值。", inputStamp)).ToImmutableArray();
        if (!conflicts.IsEmpty) { Conflicts = conflicts; SourceStatus = ObservationStatus.Conflicting; Revision++; return Result(false, ["观察与已确认字段冲突，原会话未被覆盖。"]); }
        var result = Commit(observed, inputStamp.Revision);
        if (result.Applied) SourceStatus = ObservationStatus.Known;
        return result;
    }
    private static bool SameItems(ImmutableArray<EquipmentItem> first, ImmutableArray<EquipmentItem> second) => System.Text.Json.JsonSerializer.Serialize(first) == System.Text.Json.JsonSerializer.Serialize(second);
    public SessionChangeResult SetBuildContext(BuildContext context, long expectedRevision)
    {
        if (expectedRevision != Revision) return Failure("构筑上下文版本已变化。");
        var errors = BuildAdvisor.ValidateContext(Document, context);
        if (!errors.IsEmpty) return Result(false, errors);
        BuildContext = context; Revision++; return Result(true);
    }
    public StampedAdvice<DestinationAdvice> GetDestinations(DestinationNeed need = DestinationNeed.Overall) => new(Stamp, SourceStatus != ObservationStatus.Known ? new() { Gaps = ["观察来源已过期、未知或冲突，请刷新或明确确认手动值后再规划。"] } : DestinationAdvisor.Plan(Document, need));
    public StampedAdvice<BuildAdvice> GetBuildAdvice() => new(Stamp, SourceStatus != ObservationStatus.Known ? new([], ["观察来源已过期、未知或冲突，请刷新或明确确认手动值后再比较。 "]) : BuildAdvisor.Evaluate(Document, BuildContext));
    public SessionChangeResult MarkSourceLost(long expectedRevision)
    {
        if (expectedRevision != Revision) return Failure("来源状态版本已变化。");
        SourceGeneration++; Revision++; SourceStatus = ObservationStatus.Stale;
        return Result(true, gaps: ["来源已断开，保留人工值但需要刷新；旧建议与提示已失效。"]);
    }
    public SessionChangeResult SetSourceGeneration(long generation, long expectedRevision)
    {
        if (expectedRevision != Revision || generation <= SourceGeneration) return Failure("恢复来源必须使用新的来源代次和当前会话版本。");
        SourceGeneration = generation; SourceStatus = ObservationStatus.Known; Revision++; return Result(true);
    }
    private MapNode? Find(string id) => Document.Nodes.FirstOrDefault(node => node.Id == id);
    public SessionChangeResult MarkCurrent(string nodeId, long expectedRevision)
    {
        var node = Find(nodeId);
        if (node is null || node.Day != Document.Day) return Failure("当前位置必须引用本日已记录的节点。");
        return Commit(Document with { CurrentNodeId = nodeId }, expectedRevision);
    }
    public SessionChangeResult Complete(string nodeId, long expectedRevision)
    {
        if (Find(nodeId) is null) return Failure("完成节点不存在。");
        if (Document.SkippedNodeIds.Contains(nodeId)) return Failure("先恢复已跳过的节点，再确认完成。");
        return Commit(Document with { CompletedNodeIds = Document.CompletedNodeIds.Contains(nodeId) ? Document.CompletedNodeIds : Document.CompletedNodeIds.Add(nodeId) }, expectedRevision);
    }
    public SessionChangeResult Skip(string nodeId, long expectedRevision)
    {
        if (Find(nodeId) is null) return Failure("跳过节点不存在。");
        if (Document.CompletedNodeIds.Contains(nodeId)) return Failure("已完成的节点不能同时跳过；需要时先恢复。");
        return Commit(Document with { SkippedNodeIds = Document.SkippedNodeIds.Contains(nodeId) ? Document.SkippedNodeIds : Document.SkippedNodeIds.Add(nodeId) }, expectedRevision);
    }
    public SessionChangeResult Restore(string nodeId, long expectedRevision)
    {
        if (Find(nodeId) is null) return Failure("恢复节点不存在。");
        return Commit(Document with { CompletedNodeIds = Document.CompletedNodeIds.Remove(nodeId), SkippedNodeIds = Document.SkippedNodeIds.Remove(nodeId) }, expectedRevision);
    }

    public SessionChangeResult Acquire(string candidateId, EquipmentPosition position, string? discardItemId, long expectedRevision, AcquisitionContext? acquisition = null)
    {
        if (expectedRevision != Revision) return Failure("候选建议已过期，请重新计算。");
        if (SourceStatus != ObservationStatus.Known) return Failure("候选观察已过期、未知或冲突，请先刷新或明确确认当前手动状态。");
        if (!Enum.IsDefined(position) || position == EquipmentPosition.None) return Failure("请明确主手、副手、装备或携带位置。");
        var candidate = Document.OrbCandidates.FirstOrDefault(item => item.Id == candidateId);
        if (candidate is null || !candidate.Confirmed || candidate.IsPoolOnly) return Failure("只能获取已确认实际出现的候选实体，候选池不算物品。");
        if (!Document.InventoryCapacity.HasValue || !Evidence.Reliable(Document, Document.InventoryCapacitySourceIds)) return Failure("先确认背包容量及其来源。");
        if (!string.IsNullOrWhiteSpace(discardItemId) && !Document.Inventory.Any(item => item.Id == discardItemId)) return Failure("指定丢弃的实体不在当前背包。");
        acquisition ??= new() { Origin = candidate.Origin ?? CandidateOrigin.Manual, AcquisitionConfirmed = true };
        if (candidate.Origin.HasValue && candidate.Origin != acquisition.Origin) return Failure("获取场景与候选已记录的来源不同，不能把商店预览改成地面/球体获取。");
        if (!Enum.IsDefined(acquisition.Origin) || !acquisition.AcquisitionConfirmed) return Failure("预览不等于获取，请先明确确认实际获取。");
        if (acquisition.Price is < 0 or > 1_000_000_000_000 || acquisition.AvailableCurrency is < 0 or > 1_000_000_000_000) return Failure("价格或持有货币无效。");
        var gaps = new List<string>(); decimal? remainingCurrency = null;
        if (acquisition.Origin == CandidateOrigin.Shop)
        {
            if (!acquisition.PurchaseConfirmed) return Failure("商店选中或可比较不等于已购买；需要单独确认购买。");
            var knownMoney = acquisition.Price.HasValue && acquisition.AvailableCurrency.HasValue;
            if (knownMoney && (acquisition.FinancialSourceIds.IsDefaultOrEmpty || !Evidence.Reliable(Document, acquisition.FinancialSourceIds))) return Failure("价格和货币缺少可靠来源。");
            if (knownMoney && acquisition.AvailableCurrency < acquisition.Price) return Failure("已知购买前货币不足，不能确认这次购买。");
            if (knownMoney) remainingCurrency = acquisition.AvailableCurrency - acquisition.Price;
            else gaps.Add("按人工确认记录已购买实体；价格或货币未知，未声明买得起或扣减货币。");
        }
        var inventory = Document.Inventory.Where(item => item.Id != discardItemId).ToImmutableArray();
        if (inventory.Length >= Document.InventoryCapacity) return Failure("背包已满，请明确选择一件实际物品丢弃。");
        if (position is EquipmentPosition.MainHand or EquipmentPosition.OffHand)
            inventory = [.. inventory.Select(item => item.Position == position ? item with { Position = EquipmentPosition.Carried } : item)];
        inventory = inventory.Add(candidate with { Position = position, Origin = candidate.Origin ?? acquisition.Origin });
        var inputStamp = Stamp;
        var result = Commit(Document with { Inventory = inventory, OrbCandidates = [] }, expectedRevision, gaps);
        if (result.Applied)
        {
            LastAcquisition = new(candidate.Id, position, discardItemId, acquisition.Origin, remainingCurrency, inputStamp);
            var ids = inventory.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
            BuildContext = BuildContext with { CatalogIdentities = BuildContext.CatalogIdentities.Where(pair => ids.Contains(pair.Key)).ToImmutableDictionary(), Acquisition = BuildContext.Acquisition.Where(pair => ids.Contains(pair.Key)).ToImmutableDictionary(), DiscardItemId = null };
        }
        return result;
    }
}
