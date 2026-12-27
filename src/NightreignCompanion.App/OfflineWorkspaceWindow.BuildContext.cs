using System.Collections.Immutable;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NightreignCompanion.Core;

namespace NightreignCompanion.App;

internal sealed partial class OfflineWorkspaceWindow
{
    private sealed record WorkspaceArchive(int WorkspaceVersion, SessionDocument Session, BuildContext Context);
    private sealed record LoadedWorkspace(SessionDocument Session, BuildContext Context, bool Legacy);
    private sealed record SavedBuildContext(string SessionHash, BuildContext Context);
    private static readonly JsonSerializerOptions ContextJson = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }, MaxDepth = 48 };
    private static string BuildContextPath => Path.Combine(Path.GetDirectoryName(LocalSession)!, "workspace-build-context.json");
    private static string SerializeWorkspaceArchive(SessionDocument session, BuildContext context) => JsonSerializer.Serialize(new WorkspaceArchive(1, session, context), ContextJson);
    private static LoadedWorkspace LoadWorkspaceArchive(string text)
    {
        if (text.Length > 2_097_152) throw new ArgumentException("会话超过 2 MiB。");
        using var json = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 48 });
        if (json.RootElement.ValueKind != JsonValueKind.Object) throw new ArgumentException("会话根节点必须为对象。");
        void CheckKeys(JsonElement value)
        {
            if (value.ValueKind == JsonValueKind.Object) { var keys = new HashSet<string>(StringComparer.Ordinal); foreach (var property in value.EnumerateObject()) { if (!keys.Add(property.Name)) throw new ArgumentException("会话含有重复字段。"); CheckKeys(property.Value); } }
            else if (value.ValueKind == JsonValueKind.Array) foreach (var item in value.EnumerateArray()) CheckKeys(item);
        }
        CheckKeys(json.RootElement);
        if (!json.RootElement.TryGetProperty("workspaceVersion", out var version))
        {
            var legacy = SessionImporter.Load(text); if (!legacy.IsValid) throw new ArgumentException(string.Join("；", legacy.Errors.Take(4))); return new(legacy.Session!, new(), true);
        }
        if (version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var number) || number != 1 || json.RootElement.EnumerateObject().Count() != 3 || !json.RootElement.TryGetProperty("session", out var sessionJson) || !json.RootElement.TryGetProperty("context", out var contextJson)) throw new ArgumentException("完整会话格式或版本无效。");
        var session = SessionImporter.Load(sessionJson.GetRawText()); if (!session.IsValid) throw new ArgumentException(string.Join("；", session.Errors.Take(4)));
        var context = contextJson.Deserialize<BuildContext>(ContextJson) ?? throw new ArgumentException("配装上下文不可为空。");
        var errors = BuildAdvisor.ValidateContext(session.Session!, context); if (!errors.IsEmpty) throw new ArgumentException(string.Join("；", errors.Take(4)));
        return new(session.Session!, context, false);
    }
    private static string SessionHash(SessionDocument document)
    {
        using var json = JsonDocument.Parse(SessionImporter.Serialize(document)); using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            void Canonical(JsonElement value)
            {
                if (value.ValueKind == JsonValueKind.Object) { writer.WriteStartObject(); foreach (var property in value.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal)) { writer.WritePropertyName(property.Name); Canonical(property.Value); } writer.WriteEndObject(); }
                else if (value.ValueKind == JsonValueKind.Array) { writer.WriteStartArray(); foreach (var item in value.EnumerateArray()) Canonical(item); writer.WriteEndArray(); }
                else value.WriteTo(writer);
            }
            Canonical(json.RootElement);
        }
        return Convert.ToHexStringLower(SHA256.HashData(stream.ToArray()));
    }
    private void SaveBuildContext() => SaveAtomic(BuildContextPath, JsonSerializer.Serialize(new SavedBuildContext(SessionHash(_session), _controller.BuildContext), ContextJson));
    private void RestoreBuildContext()
    {
        try
        {
            if (!File.Exists(BuildContextPath) || new FileInfo(BuildContextPath).Length > 1_048_576) return;
            var saved = JsonSerializer.Deserialize<SavedBuildContext>(File.ReadAllText(BuildContextPath), ContextJson);
            if (saved is null || saved.SessionHash != SessionHash(_session)) return;
            var result = _controller.SetBuildContext(saved.Context, _controller.Revision); if (result.Applied) _revision = result.Revision;
            else _status.Text += " 遗物与配装条件未恢复，请重新核对。";
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
        { _status.Text += " 遗物与配装记录未载入。" + ex.Message; }
    }
    private void EditBuildContext()
    {
        var source = _session; var context = _controller.BuildContext; var revision = _controller.Revision;
        var form = new WorkspaceForm(this, "本局遗物与配装依据");
        form.Note("只记录本局实际遗物和适用规则。没有确认过的作用位置、条件和叠加规则继续保持未知。队友建议只在提供其实际构筑后出现。");
        form.Note("已记录遗物 " + string.Join("、", context.Relics.Select(r => r.Name)) + "；配装规则 " + context.Rules.Length + "；队友 " + context.Teammates.Length);
        form.Element(B("添加实际遗物", () =>
        {
            var child = new WorkspaceForm(form, "实际遗物与词条"); child.Field("name", "遗物名称"); child.Field("effect", "实际词条名称，未知留空"); child.Choice("scope", "已确认生效位置", ["未知", "手持", "装备", "携带"]); child.Choice("condition", "当前条件", ["未知", "已满足", "未满足"]); child.Choice("stack", "叠加规则", ["未知", "可相加", "同组取一"]); child.Field("key", "叠加组标签"); child.Field("utility", "已确认规划值，未知留空"); child.Field("basis", "来源依据");
            child.OnConfirm = () =>
            {
                if (child.Value("name").Length == 0) throw new ArgumentException("请填写实际遗物名称。"); var id = NewEvidenceSource(ref source, child.Value("basis"), "实际遗物");
                var effect = child.Value("effect").Length == 0 ? UnknownEffects(id) : new RolledEffect { Id = "relic-effect-" + Guid.NewGuid().ToString("N")[..8], Name = child.Value("effect"), Confirmed = true, Scope = (ActivationScope)child.Index("scope"), Condition = (ConditionState)child.Index("condition"), Stacking = (StackingMode)child.Index("stack"), StackingKey = child.Value("key"), Utility = OptionalNumber(child.Value("utility")), SourceIds = [id] };
                context = context with { Relics = context.Relics.Add(new() { Id = "relic-" + Guid.NewGuid().ToString("N")[..10], Name = child.Value("name"), Confirmed = true, Effects = [effect], SourceIds = [id] }) }; form.Note("已暂存遗物 · " + child.Value("name"));
            }; child.ShowDialog();
        }));
        form.Element(B("添加配装与打法规则", () =>
        {
            var child = new WorkspaceForm(form, "来源支持的配装规则"); child.Note("这是你从已有攻略或测试确认的条件规则，不是从武器类型自动推定最终伤害。"); child.Field("main", "主手类别（可留空表示不限）"); child.Field("off", "副手类别（可留空表示不限）"); child.Field("effects", "要求已经生效的词条组，用逗号分开"); child.Field("value", "已确认相对规划值（未知留空）"); child.Field("tactic", "条件成立后的简短打法"); child.Choice("condition", "当前操作条件", ["未知", "已满足", "未满足"]); child.Field("basis", "规则来源");
            child.OnConfirm = () =>
            {
                var id = NewEvidenceSource(ref source, child.Value("basis"), "配装规则"); context = context with { Rules = context.Rules.Add(new() { Id = "rule-" + Guid.NewGuid().ToString("N")[..10], CharacterId = source.Intent.CharacterId, TargetTag = source.Intent.TargetTag, MainFamily = child.Value("main"), OffHandFamily = child.Value("off"), RequiredActiveEffectKeys = [.. child.Value("effects").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct()], Utility = OptionalNumber(child.Value("value")), Tactic = child.Value("tactic"), Condition = (ConditionState)child.Index("condition"), SourceIds = [id] }) }; form.Note("已暂存配装规则 · " + child.Value("tactic"));
            }; child.ShowDialog();
        }));
        form.Element(B("添加已确认的队友构筑", () =>
        {
            var child = new WorkspaceForm(form, "队友的实际装备"); child.Field("name", "队友标识"); child.Field("character", "队友角色"); child.Field("main", "实际主手名称"); child.Field("family", "实际主手类别"); child.Field("utility", "已确认的主手规划值（未知留空）"); child.Field("capacity", "队友背包容量（未知留空）"); child.Field("preferred", "队友希望使用的武器类别"); child.Check("effectsKnown", "已完整核对，队友当前主手确实没有附加词条"); child.Check("noRelics", "已核对，队友没有影响此次比较的遗物效果"); child.Field("basis", "队友确认依据");
            child.OnConfirm = () =>
            {
                if (new[] { "name", "character", "main", "family" }.Any(k => child.Value(k).Length == 0)) throw new ArgumentException("请填写队友标识、角色和实际主手。"); var id = NewEvidenceSource(ref source, child.Value("basis"), "队友构筑");
                context = context with { Teammates = context.Teammates.Add(new() { Id = child.Value("name"), Confirmed = true, Intent = new() { CharacterId = child.Value("character"), PreferredWeaponFamily = child.Value("preferred"), TargetTag = source.Intent.TargetTag }, Inventory = [new() { Id = "teammate-item-" + Guid.NewGuid().ToString("N")[..8], Name = child.Value("main"), WeaponFamily = child.Value("family"), Confirmed = true, Position = EquipmentPosition.MainHand, BaseUtility = OptionalNumber(child.Value("utility")), Effects = child.Checked("effectsKnown") ? [] : [UnknownEffects(id)], SourceIds = [id] }], InventoryCapacity = OptionalInt(child.Value("capacity")), CapacitySourceIds = [id], RelicsConfirmed = child.Checked("noRelics"), SourceIds = [id] }) }; form.Note("已暂存队友 · " + child.Value("name"));
            }; child.ShowDialog();
        }));
        form.Check("complete", "我已核对完整遗物列表；以上记录足以覆盖本次比较");
        form.Check("clear", "清除之前的全部遗物、配装规则和队友记录");
        form.OnConfirm = () =>
        {
            if (_controller.Revision != revision) throw new InvalidOperationException("本局已变化，请重新打开配装编辑。");
            if (form.Checked("clear")) context = new();
            var id = NewEvidenceSource(ref source, "玩家确认遗物覆盖范围", "遗物列表完整性"); context = context with { RelicsConfirmed = form.Checked("complete"), RelicConfirmationSourceIds = form.Checked("complete") ? [id] : [] };
            var errors = BuildAdvisor.ValidateContext(source, context); if (!errors.IsEmpty) throw new ArgumentException(string.Join("；", errors.Take(4))); ValidateOrThrow(source);
            Change(source, "已记录配装依据。"); var result = _controller.SetBuildContext(context, _controller.Revision); FinishChange(result, "已应用本局遗物、配装与队友条件。未知作用范围不会参与确定结论。");
        }; form.ShowDialog();
    }
}
