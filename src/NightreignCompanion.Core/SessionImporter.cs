using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NightreignCompanion.Core;

public sealed record SessionImportResult(SessionDocument? Session, ImmutableArray<string> Errors)
{
    public bool IsValid => Session is not null && Errors.IsEmpty;
}

/// <summary>Atomic JSON-only boundary. No source location or filesystem reference is followed.</summary>
public static class SessionImporter
{
    private static readonly JsonSerializerOptions Options = CreateOptions();
    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            MaxDepth = 48
        };
        options.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
        return options;
    }

    public static string Serialize(SessionDocument session) => JsonSerializer.Serialize(session, Options);

    public static SessionImportResult Load(string json)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(json) || json.Length > 1_048_576)
                return Failure("JSON 必须非空且不超过 1 MiB。");
            using var tree = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 48 });
            var errors = new List<string>();
            CheckDuplicateProperties(tree.RootElement, "$", errors);
            if (tree.RootElement.ValueKind != JsonValueKind.Object) return Failure("会话根节点必须是对象。");
            foreach (var key in new[] { "schemaVersion", "sourceMode", "mapId", "day", "currentNodeId", "player", "intent", "timeBudgetSeconds", "reserveSeconds", "nodes", "edges", "inventory", "orbCandidates", "sources" })
                if (!tree.RootElement.TryGetProperty(key, out _)) errors.Add($"缺少必需字段 {key}。");
            if (tree.RootElement.TryGetProperty("nodes", out var nodeTree) && nodeTree.ValueKind == JsonValueKind.Array)
                foreach (var node in nodeTree.EnumerateArray())
                    if (node.ValueKind != JsonValueKind.Object || !node.TryGetProperty("hasEncounter", out _))
                        errors.Add("每个节点必须显式提供 hasEncounter；省略不能视为无战斗。");
            if (errors.Count > 0) return new(null, [.. errors]);
            var session = tree.RootElement.Deserialize<SessionDocument>(Options);
            if (session is null) return Failure("会话不可为空。");
            errors.AddRange(Validate(session));
            return errors.Count == 0 ? new(session, []) : new(null, [.. errors]);
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            return Failure($"JSON 导入被拒绝：{exception.Message}");
        }
    }

    private static SessionImportResult Failure(string message) => new(null, [message]);

    private static void CheckDuplicateProperties(JsonElement element, string path, List<string> errors)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in element.EnumerateObject())
            {
                if (!keys.Add(property.Name)) errors.Add($"重复 JSON 字段 {path}.{property.Name}。");
                CheckDuplicateProperties(property.Value, $"{path}.{property.Name}", errors);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var value in element.EnumerateArray()) CheckDuplicateProperties(value, $"{path}[{index++}]", errors);
        }
    }

    public static ImmutableArray<string> Validate(SessionDocument session)
    {
        var errors = new List<string>();
        void Error(bool condition, string text) { if (condition) errors.Add(text); }
        static bool Text(string? value) => !string.IsNullOrWhiteSpace(value) && value.Length <= 4096;
        static bool Number(double value, double max = 1_000_000) => double.IsFinite(value) && value >= 0 && value <= max;
        static bool Optional(double? value, double max = 1_000_000) => !value.HasValue || Number(value.Value, max);
        static bool OptionalInt(int? value) => !value.HasValue || value is >= 0 and <= 100_000;

        Error(session.SchemaVersion != 1, "不支持的 schemaVersion，当前只支持 1。");
        Error(session.SourceMode is not ("synthetic" or "manual"), "sourceMode 只允许 synthetic 或 manual。");
        Error(!Text(session.MapId), "mapId 必须明确。");
        Error(session.Day is < 1 or > 99, "day 必须在 1–99 之间。");
        Error(!Optional(session.TimeBudgetSeconds, 86400) || !Optional(session.ReserveSeconds, 86400), "时间必须为已知的非负有限秒数，或 null。");
        Error(session.TimeBudgetSeconds.HasValue && session.ReserveSeconds > session.TimeBudgetSeconds, "预留时间不得超过总预算。");
        if (session.Player is null || session.Intent is null || session.Sources is null)
            return [.. errors, "player、intent、sources 不可为 null。"];
        Error(!OptionalInt(session.Player.Level) || !OptionalInt(session.Player.Upgrade) || !OptionalInt(session.Player.Flasks) || !Optional(session.Player.MaxNoviceBurden), "玩家状态越界或不是有限数值。");
        Error(!Text(session.Intent.CharacterId), "必须选择 characterId。");
        Error(!Enum.IsDefined(session.Intent.Objective), "未知路线目标。");
        Error(session.Intent.TargetTag is null || session.Intent.PreferredWeaponFamily is null, "目标与武器偏好不可为 null；未知用空字符串。");
        if (session.Nodes.IsDefault || session.Edges.IsDefault || session.Inventory.IsDefault || session.OrbCandidates.IsDefault || session.CompletedNodeIds.IsDefault || session.SkippedNodeIds.IsDefault || session.GuidanceRules.IsDefault)
            return [.. errors, "列表不可为 null。"];
        Error(session.Nodes.Length is < 1 or > 64 || session.Edges.Length > 512 || session.Inventory.Length > 32 || session.OrbCandidates.Length > 16 || session.GuidanceRules.Length > 32 || session.Sources.Count is < 1 or > 256, "会话超出手动原型的数据规模上限。");
        if (session.Nodes.Any(n => n is null) || session.Edges.Any(e => e is null) || session.Inventory.Any(i => i is null) || session.OrbCandidates.Any(i => i is null) || session.GuidanceRules.Any(r => r is null))
            return [.. errors, "列表项不可为 null。"];

        void Refs(ImmutableArray<string> ids, string context)
        {
            if (ids.IsDefaultOrEmpty) { errors.Add($"{context} 缺少 sourceIds。"); return; }
            Error(ids.Any(id => !Text(id) || !session.Sources.ContainsKey(id)), $"{context} 包含无效来源引用。");
            Error(ids.Distinct(StringComparer.Ordinal).Count() != ids.Length, $"{context} 包含重复来源引用。");
        }
        void Values(ImmutableArray<SourcedValue> values, string context)
        {
            if (values.IsDefault) { errors.Add($"{context} 不可为 null。"); return; }
            Error(values.Length > 32 || values.Any(v => v is null), $"{context} 列表无效。");
            if (values.Any(v => v is null)) return;
            Error(values.Select(v => v.Key).Distinct(StringComparer.Ordinal).Count() != values.Length, $"{context} 包含重复 key。");
            foreach (var value in values)
            {
                Error(!Text(value.Key) || !Text(value.Label) || !Number(value.Value), $"{context} 组件必须有 key、label 和非负有限 value。");
                Refs(value.SourceIds, $"{context}/{value.Key}");
            }
        }
        foreach (var (id, source) in session.Sources)
        {
            if (source is null) { errors.Add($"来源 {id} 不可为 null。"); continue; }
            Error(!Text(id) || !Text(source.Title) || !Text(source.Location) || !Text(source.Locator) || !Text(source.NoviceApplicability), $"来源 {id} 的标题、位置、定位或新手适用条件缺失。");
            Error(source.Kind is not ("synthetic" or "manual" or "guide" or "extracted"), $"来源 {id} 的 kind 无效。");
            Error(source.Confidence is not ("high" or "medium" or "low" or "unknown"), $"来源 {id} 的 confidence 无效。");
            Error(source.ConfirmationStatus is not ("synthetic" or "manual-confirmed" or "reviewed" or "unconfirmed" or "configuration"), $"来源 {id} 的确认状态无效。");
            Error(session.SourceMode == "synthetic" && source.Kind != "synthetic" || session.SourceMode == "manual" && source.Kind == "synthetic", $"来源 {id} 与 sourceMode 不一致。");
            Error((source.Kind == "synthetic") != (source.ConfirmationStatus == "synthetic"), $"来源 {id} 的 synthetic 类型和确认状态必须一致。");
            Error(source.ConflictsWith.IsDefault || source.ConflictsWith.Any(other => other == id || !session.Sources.ContainsKey(other)), $"来源 {id} 的冲突引用无效。");
            Error(source.ObservedAt is not null && !DateTimeOffset.TryParse(source.ObservedAt, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out _), $"来源 {id} 时间戳无效。");
        }
        var nodeIds = session.Nodes.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        Error(nodeIds.Count != session.Nodes.Length || nodeIds.Any(id => !Text(id)), "节点 ID 为空或重复。");
        Error(!nodeIds.Contains(session.CurrentNodeId ?? ""), "当前位置引用不存在的节点。");
        foreach (var node in session.Nodes)
        {
            Error(!Text(node.Name) || node.Day is < 1 or > 99 || !Optional(node.ClearanceSeconds, 86400), $"节点 {node.Id} 名称、日期或耗时无效。");
            Error(node.Position is not null && (!Number(node.Position.X, 1) || !Number(node.Position.Y, 1)), $"节点 {node.Id} 坐标必须在 0–1 之间。");
            Error(node.Tags.IsDefault || node.Tags.Any(tag => !Text(tag)) || (!node.Tags.IsDefault && node.Tags.Distinct().Count() != node.Tags.Length), $"节点 {node.Id} 标签无效。");
            Refs(node.SourceIds, $"节点 {node.Id}");
            Values(node.Rewards, $"节点 {node.Id} reward"); Values(node.CounterUtilities, $"节点 {node.Id} counter"); Values(node.WeaponUtilities, $"节点 {node.Id} weapon");
            Error(!node.HasEncounter && node.Requirements is not null, $"节点 {node.Id} 声明无战斗却包含战斗条件，请明确确认状态。");
            if (node.Requirements is { } req)
            {
                Error(!OptionalInt(req.MinimumLevel) || !OptionalInt(req.MinimumUpgrade) || !OptionalInt(req.MinimumFlasks) || !Optional(req.NoviceBurden), $"节点 {node.Id} 战斗条件无效。");
                Error(req.RequiredCounterTags.IsDefault || req.RequiredCounterTags.Any(tag => !Text(tag)) || (!req.RequiredCounterTags.IsDefault && req.RequiredCounterTags.Distinct().Count() != req.RequiredCounterTags.Length), $"节点 {node.Id} 所需对策标签无效。");
                Refs(req.SourceIds, $"节点 {node.Id} 战斗条件");
            }
            Error(!node.IsRewardStop && (!node.Rewards.IsDefaultOrEmpty || !node.CounterUtilities.IsDefaultOrEmpty || !node.WeaponUtilities.IsDefaultOrEmpty), $"通行节点 {node.Id} 不能隐藏奖励。");
        }
        foreach (var edge in session.Edges)
        {
            Error(!nodeIds.Contains(edge.From ?? "") || !nodeIds.Contains(edge.To ?? "") || edge.From == edge.To || !Optional(edge.TravelSeconds, 86400), "连接包含无效端点或耗时。");
            Refs(edge.SourceIds, $"连接 {edge.From}/{edge.To}");
        }
        Error(session.Edges.Select(e => (e.From, e.To)).Distinct().Count() != session.Edges.Length, "有重复的有向连接。");
        foreach (var (ids, label) in new[] { (session.CompletedNodeIds, "completed"), (session.SkippedNodeIds, "skipped") })
            Error(ids.Any(id => !nodeIds.Contains(id ?? "")) || ids.Distinct().Count() != ids.Length, $"{label} 节点引用无效或重复。");
        Error(session.CompletedNodeIds.Intersect(session.SkippedNodeIds).Any(), "同一节点不可同时为 completed 与 skipped。");
        var allItems = session.Inventory.Concat(session.OrbCandidates).ToArray();
        Error(session.InventoryCapacity is < 0 or > 32 || session.InventoryCapacity < session.Inventory.Length, "背包容量无效或小于当前物品数。");
        if (session.InventoryCapacity.HasValue) Refs(session.InventoryCapacitySourceIds, "背包容量");
        Error(allItems.Select(i => i.Id).Distinct(StringComparer.Ordinal).Count() != allItems.Length, "物品 ID 重复。");
        Error(session.Inventory.Count(i => i.Position == EquipmentPosition.MainHand) > 1, "最多只支持一把当前主手武器。");
        Error(session.Inventory.Count(i => i.Position == EquipmentPosition.OffHand) > 1, "最多只支持一把当前副手武器。");
        Error(session.Inventory.Any(i => !i.Confirmed || i.IsPoolOnly || i.Position == EquipmentPosition.None), "背包只能含已确认的实际物品和明确位置。");
        Error(session.OrbCandidates.Any(i => i.Position != EquipmentPosition.None), "待选物品尚未持有，位置必须为 None。");
        foreach (var item in allItems)
        {
            Error(item.Origin.HasValue && !Enum.IsDefined(item.Origin.Value), $"物品 {item.Id} 的来源场景无效。");
            Error(!Text(item.Id) || !Text(item.Name) || !Text(item.WeaponFamily) || !Optional(item.BaseUtility) || !Enum.IsDefined(item.Position), $"物品 {item.Id} 基础字段无效。");
            Refs(item.SourceIds, $"物品 {item.Id}");
            Values(item.CharacterUtilities, $"物品 {item.Id} character"); Values(item.CounterUtilities, $"物品 {item.Id} counter"); Values(item.WeaponUtilities, $"物品 {item.Id} weapon");
            if (item.Effects.IsDefault || item.Tactics.IsDefault) { errors.Add($"物品 {item.Id} effect/tactic 不可为 null。"); continue; }
            Error(item.Effects.Any(e => e is null) || item.Tactics.Any(t => t is null), $"物品 {item.Id} effect/tactic 包含 null。");
            if (item.Effects.Any(e => e is null) || item.Tactics.Any(t => t is null)) continue;
            Error(item.Effects.Select(e => e.Id).Distinct(StringComparer.Ordinal).Count() != item.Effects.Length, $"物品 {item.Id} effect ID 重复。");
            Error(item.Tactics.Select(t => t.CharacterId).Distinct(StringComparer.Ordinal).Count() != item.Tactics.Length, $"物品 {item.Id} tactic 角色重复。");
            foreach (var effect in item.Effects)
            {
                Error(!Text(effect.Id) || !Text(effect.Name) || !Optional(effect.Utility) || !Enum.IsDefined(effect.Scope) || !Enum.IsDefined(effect.Condition) || !Enum.IsDefined(effect.Stacking), $"物品 {item.Id} effect 字段无效。");
                Error(effect.Stacking != StackingMode.Unknown && !Text(effect.StackingKey), $"物品 {item.Id} effect 缺少 stackingKey。");
                Error(effect.CharacterId is null || effect.TargetTag is null, $"物品 {item.Id} effect 上下文不可为 null。");
                Refs(effect.SourceIds, $"物品 {item.Id}/{effect.Id}");
            }
            foreach (var tactic in item.Tactics)
            {
                Error(!Text(tactic.CharacterId) || !Text(tactic.Text) || !Text(tactic.Conditions) || !Enum.IsDefined(tactic.Condition), $"物品 {item.Id} tactic 必须含角色、操作和条件。");
                Refs(tactic.SourceIds, $"物品 {item.Id} tactic");
            }
        }
        Error(session.GuidanceRules.Select(r => r.Id).Distinct().Count() != session.GuidanceRules.Length, "指导规则 ID 重复。");
        foreach (var rule in session.GuidanceRules)
        {
            Error(!Text(rule.Id) || !Text(rule.MatchTag) || !Text(rule.Explanation) || !Enum.IsDefined(rule.Kind) || !Number(rule.UtilityBonus) || !Optional(rule.Threshold), $"指导规则 {rule.Id} 字段无效。");
            Error(rule.CharacterId is null, $"指导规则 {rule.Id} characterId 不可为 null。");
            Error(rule.Kind == GuidanceKind.LowHealingStop && !rule.Threshold.HasValue, $"规则 {rule.Id} 必须显式提供治疗阈值。");
            Error(rule.Kind == GuidanceKind.EncounterAvoidance && rule.UtilityBonus != 0, $"排除规则 {rule.Id} 不可附带奖励。");
            Refs(rule.SourceIds, $"指导规则 {rule.Id}");
        }
        return [.. errors];
    }
}

internal static class Evidence
{
    public static ImmutableArray<string> Gaps(SessionDocument session)
    {
        var gaps = new List<string>();
        foreach (var (id, source) in session.Sources.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(source.BuildVersion)) gaps.Add($"来源 {id} 未知游戏版本，不能声明当前版本验证。");
            if (source.Kind != "synthetic" && string.IsNullOrWhiteSpace(source.ObservedAt)) gaps.Add($"来源 {id} 未记录确认时间，时效性待核对。");
            if (source.Confidence == "unknown") gaps.Add($"来源 {id} 的置信度未知，需补充确认依据。");
            if (source.ConfirmationStatus == "unconfirmed") gaps.Add($"来源 {id} 尚未确认，只供核对。");
            foreach (var conflict in source.ConflictsWith) gaps.Add($"来源 {id} 与 {conflict} 有未解决冲突，需人工核对；不会互相覆盖。");
        }
        return [.. gaps.Distinct()];
    }

    public static bool Reliable(SessionDocument session, IEnumerable<string> ids) => ids.All(id => session.Sources.TryGetValue(id, out var source) && source.ConfirmationStatus != "unconfirmed" && source.ConflictsWith.IsEmpty && !session.Sources.Values.Any(other => other.ConflictsWith.Contains(id)));
    public static string Label(IEnumerable<string> ids) => $"[来源 {string.Join(", ", ids)}]";
}
