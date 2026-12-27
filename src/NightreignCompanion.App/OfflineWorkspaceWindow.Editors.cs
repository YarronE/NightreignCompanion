using System.Collections.Immutable;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using NightreignCompanion.Core;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class OfflineWorkspaceWindow
{
    private void AddDestination()
    {
        var form = new WorkspaceForm(this, "添加本局实际地点");
        form.Note("依据实际地图和攻略填写。规划分是你确认的相对优先级；未知战斗门槛、耗时和收益留空。未填写的战斗门槛会使新手路线暂缓该点。");
        form.Field("name", "地点名称"); form.Field("tags", "地点标签，用逗号分开，如 church,holy,greatsword");
        form.Choice("battle", "是否存在需要清理的战斗", ["有战斗，条件待确认", "已确认无战斗", "有战斗，填写已知门槛"]);
        form.Field("level", "最低等级（未知留空）"); form.Field("upgrade", "最低强化（未知留空）"); form.Field("flasks", "最低圣杯瓶数（未知留空）"); form.Field("burden", "战斗负担（与本局采用相同规划尺度）");
        form.Check("expert", "攻略明确要求高手或特殊操作");
        form.Field("seconds", "清理或互动秒数（未知留空）"); form.Field("value", "你确认的总价值优先级（未知留空）");
        form.Field("counter", "你确认的 Boss 对策优先级（未知留空）"); form.Field("weapon", "你确认的偏好武器优先级（未知留空）");
        form.Field("x", "示意横坐标 0–1（可不填）"); form.Field("y", "示意纵坐标 0–1（可不填）");
        form.Field("basis", "确认依据，如地图名称、攻略段落或试打记录");
        form.OnConfirm = () =>
        {
            var name = form.Value("name"); if (name.Length == 0) throw new ArgumentException("请填写实际地点名称。");
            var source = WithConfirmedSource(_session); var sourceId = NewEvidenceSource(ref source, form.Value("basis"), "地点 " + name);
            var x = OptionalNumber(form.Value("x")); var y = OptionalNumber(form.Value("y")); if (x.HasValue != y.HasValue) throw new ArgumentException("示意坐标请同时填写横纵，或都留空。");
            ImmutableArray<SourcedValue> Values(string field, string key, string label) => OptionalNumber(form.Value(field)) is double number ? [new() { Key = key.Length > 0 ? key : "unspecified", Label = label, Value = number, SourceIds = [sourceId] }] : [];
            if (!string.IsNullOrWhiteSpace(form.Value("counter")) && string.IsNullOrWhiteSpace(_session.Intent.TargetTag)) throw new ArgumentException("请先填写本局 Boss 对策标签，再填写对应优先级。");
            if (!string.IsNullOrWhiteSpace(form.Value("weapon")) && string.IsNullOrWhiteSpace(_session.Intent.PreferredWeaponFamily)) throw new ArgumentException("请先填写本局偏好武器标签。");
            var node = new MapNode
            {
                Id = "point-" + Guid.NewGuid().ToString("N")[..10], Name = name, Day = source.Day, HasEncounter = form.Index("battle") != 1,
                Position = x.HasValue ? new() { X = x.Value, Y = y!.Value } : null, ClearanceSeconds = OptionalNumber(form.Value("seconds")),
                Tags = [.. form.Value("tags").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Distinct(StringComparer.Ordinal)], SourceIds = [sourceId],
                Requirements = form.Index("battle") == 1 ? null : new() { MinimumLevel = OptionalInt(form.Value("level")), MinimumUpgrade = OptionalInt(form.Value("upgrade")), MinimumFlasks = OptionalInt(form.Value("flasks")), NoviceBurden = OptionalNumber(form.Value("burden")), ExpertOnly = form.Checked("expert"), SourceIds = [sourceId] },
                Rewards = Values("value", "broad", "玩家确认的总价值优先级"), CounterUtilities = Values("counter", source.Intent.TargetTag, "玩家确认的目标对策优先级"), WeaponUtilities = Values("weapon", source.Intent.PreferredWeaponFamily, "玩家确认的武器方向优先级")
            };
            ValidateOrThrow(source with { Nodes = source.Nodes.Add(node) }); Change(source with { Nodes = source.Nodes.Add(node) }, "已记录实际地点。只有已知且来源明确的条件参与路线判断。");
        };
        form.ShowDialog();
    }
    private void AddConnection()
    {
        if (_session.Nodes.Length < 2) { _status.Text = "至少添加两个实际地点后再确认连接。"; return; }
        var form = new WorkspaceForm(this, "确认实际通路"); form.Note("只记录你已经确认可以通行的方向。留空时间不产生 ETA 或限时连线路线；两点之间的直线不证明可以通行。");
        form.Choice("from", "起点", _session.Nodes.Select(n => n.Name + " · " + n.Id).ToArray()); form.Choice("to", "终点", _session.Nodes.Select(n => n.Name + " · " + n.Id).ToArray(), 1);
        form.Field("seconds", "移动秒数，未知留空"); form.Check("reverse", "反方向也已确认可通行"); form.Field("basis", "通路依据");
        form.OnConfirm = () =>
        {
            var from = _session.Nodes[form.Index("from")]; var to = _session.Nodes[form.Index("to")]; if (from.Id == to.Id) throw new ArgumentException("请选择两个不同地点。");
            var source = WithConfirmedSource(_session); var id = NewEvidenceSource(ref source, form.Value("basis"), "实际通路");
            var edges = source.Edges.Where(e => !(e.From == from.Id && e.To == to.Id) && !(form.Checked("reverse") && e.From == to.Id && e.To == from.Id)).ToImmutableArray();
            edges = edges.Add(new() { From = from.Id, To = to.Id, Confirmed = true, TravelSeconds = OptionalNumber(form.Value("seconds")), SourceIds = [id] });
            if (form.Checked("reverse")) edges = edges.Add(new() { From = to.Id, To = from.Id, Confirmed = true, TravelSeconds = OptionalNumber(form.Value("seconds")), SourceIds = [id] });
            ValidateOrThrow(source with { Edges = edges }); Change(source with { Edges = edges }, "已记录确认通路；未知移动时间仍保留为未知。");
        }; form.ShowDialog();
    }
    private string NewEvidenceSource(ref SessionDocument document, string basis, string title)
    {
        if (document.SourceMode == "synthetic") return InputSourceId;
        var id = "manual-" + Guid.NewGuid().ToString("N")[..10];
        document = document with { Sources = document.Sources.Add(id, new() { Title = "玩家确认 · " + title, Kind = "manual", Location = "local/settings/workspace-session.json", Locator = string.IsNullOrWhiteSpace(basis) ? "工作台明确填写；独立依据待补充" : basis, ObservedAt = DateTimeOffset.UtcNow.ToString("O"), Confidence = "unknown", ConfirmationStatus = "manual-confirmed", NoviceApplicability = "仅代表玩家对本局状态和相对规划优先级的确认，尚未独立实机验证。" }) }; return id;
    }
    private void AddItem(bool candidate)
    {
        var form = new WorkspaceForm(this, candidate ? "记录实际候选物品" : "记录实际背包物品");
        form.Note("选择配置名称用于核对身份。只有你明确确认的这件实体物品才会进入记录；词条候选池不会自动加入。相同名称可记录为不同实体。");
        var search = new TextBox(); var list = new ListBox { MaxHeight = 160, DisplayMemberPath = "Name" }; var choices = _session.SourceMode == "synthetic" ? ImmutableArray<CatalogEntry>.Empty : _catalog.Weapons;
        void Filter() => list.ItemsSource = choices.Where(e => e.Name.Contains(search.Text, StringComparison.OrdinalIgnoreCase) || e.Aliases.Any(a => a.Contains(search.Text, StringComparison.OrdinalIgnoreCase)) || e.Id == search.Text).Take(100).ToArray();
        search.TextChanged += (_, _) => Filter(); Filter(); form.Element(T("搜索原生名称或 ID（可选）", 12)); form.Element(search); form.Element(list);
        form.Field("name", "实际名称"); form.Field("family", "武器类别标签，如 greatsword / curved_sword / bow");
        list.SelectionChanged += (_, _) => { if (list.SelectedItem is CatalogEntry entry) { form.Set("name", entry.Name); form.Set("family", entry.Family ?? "unknown"); } };
        if (!candidate) form.Choice("position", "实际位置", ["携带", "主手", "副手"]);
        form.Field("utility", "你确认的相对基础规划分（未知留空，不填面板攻击力）"); form.Field("basis", "确认依据");
        form.Field("counter", "本局目标对策的已确认规划值（未知留空）"); form.Field("preferred", "偏好武器方向的已确认规划值（未知留空）");
        form.Field("tactic", "已有来源支持的简短打法（可留空）"); form.Field("tacticCondition", "该打法的具体成立条件（可留空）"); form.Check("tacticReady", "已确认当前满足这条打法的条件");
        form.Check("effectsComplete", "已经完整核对这件武器，确定没有任何附加词条");
        form.OnConfirm = () =>
        {
            var name = form.Value("name"); var family = form.Value("family"); if (name.Length == 0 || family.Length == 0) throw new ArgumentException("请填写实际名称与类别；类别不明可填 unknown。");
            var source = WithConfirmedSource(_session); var id = NewEvidenceSource(ref source, form.Value("basis"), "实际物品 " + name);
            var selected = list.SelectedItem as CatalogEntry;
            var bound = selected is not null && selected.Name == name && (selected.Family ?? "unknown") == family;
            var itemSources = ImmutableArray.Create(id);
            if (bound)
            {
                var staticId = "native-label-" + Guid.NewGuid().ToString("N")[..10];
                source = source with { Sources = source.Sources.Add(staticId, new() { Title = "原生配置身份 · " + selected!.Name, Kind = "extracted", Location = "local/knowledge/live-item-catalog.json", Locator = $"{selected.Source.Table}; physical row {selected.Source.PhysicalRow}; native ID {selected.Id}; fingerprint {_catalog.SourceFingerprint}; localized label {selected.LocalizationSource?.Table}/{selected.LocalizationSource?.PhysicalRow}", BuildVersion = _catalog.Build, Confidence = "unknown", ConfirmationStatus = "configuration", NoviceApplicability = "仅核对静态物品身份；本局持有、词条和生效条件由人工来源分别确认。" }) };
                itemSources = itemSources.Add(staticId);
            }
            var position = candidate ? EquipmentPosition.None : form.Index("position") switch { 1 => EquipmentPosition.MainHand, 2 => EquipmentPosition.OffHand, _ => EquipmentPosition.Carried };
            ImmutableArray<SourcedValue> Utility(string field, string key) => OptionalNumber(form.Value(field)) is double value && key.Length > 0 ? [new() { Key = key, Label = "玩家确认的规划适性", Value = value, SourceIds = [id] }] : [];
            var item = new EquipmentItem
            {
                Id = "instance-" + Guid.NewGuid().ToString("N")[..12], Name = name, WeaponFamily = family, Confirmed = true, Position = position, BaseUtility = OptionalNumber(form.Value("utility")), SourceIds = itemSources, Origin = candidate ? _candidateContext.SelectedIndex switch { 1 => CandidateOrigin.Ground, 2 => CandidateOrigin.Shop, 3 => CandidateOrigin.Orb, _ => null } : CandidateOrigin.Manual,
                CounterUtilities = Utility("counter", source.Intent.TargetTag), WeaponUtilities = Utility("preferred", source.Intent.PreferredWeaponFamily),
                Effects = form.Checked("effectsComplete") ? [] : [UnknownEffects(id)],
                Tactics = form.Value("tactic").Length == 0 ? [] : [new() { CharacterId = source.Intent.CharacterId, Text = form.Value("tactic"), Conditions = form.Value("tacticCondition"), Condition = form.Checked("tacticReady") ? ConditionState.Satisfied : ConditionState.Unknown, SourceIds = [id] }]
            };
            var next = candidate ? source with { OrbCandidates = source.OrbCandidates.Add(item) } : source with { Inventory = [.. source.Inventory.Select(old => old.Position == position && position is EquipmentPosition.MainHand or EquipmentPosition.OffHand ? old with { Position = EquipmentPosition.Carried } : old), item] };
            ValidateOrThrow(next); Change(next, candidate ? "已记录实际候选，尚未计入背包。" : "已记录实际背包实体；未展示的词条仍未知。");
            if (bound)
            {
                var context = _controller.BuildContext with { CatalogIdentities = _controller.BuildContext.CatalogIdentities.SetItem(item.Id, new(selected!.Id, selected.Source.Table, selected.Source.PhysicalRow, _catalog.SourceFingerprint)) };
                FinishChange(_controller.SetBuildContext(context, _controller.Revision), "已记录这件实体与原生配置行的对应；实际词条仍分别核对。");
            }
        }; form.ShowDialog();
    }
    private void EditEffects(string itemId)
    {
        var item = _session.Inventory.Concat(_session.OrbCandidates).Single(i => i.Id == itemId);
        var form = new WorkspaceForm(this, item.Name + " · 实际词条");
        form.Note("此处只录入物品上实际看见的词条。生效位置、触发条件、叠加关系与规划值缺失时保留未知；武器战技不自动当作词条。");
        foreach (var effect in item.Effects) form.Note(effect.Name + "  ·  " + ScopeName(effect.Scope) + " / " + ConditionName(effect.Condition) + " / " + StackingName(effect.Stacking));
        form.Field("name", "新增实际词条名称"); form.Choice("scope", "已确认的生效位置", ["未知", "手持", "装备", "携带"]);
        form.Choice("condition", "当前触发条件", ["未知", "已满足", "未满足"]); form.Choice("stacking", "叠加规则", ["未知", "可相加", "同组取一"]); form.Field("key", "唯一组标签（同组取一时必填）"); form.Field("utility", "你确认的规划值，未知留空"); form.Field("basis", "词条条件依据");
        form.Check("clear", "清空之前记录的词条，再记录本行"); form.Check("complete", "本次已完整核对，确认没有其他未知词条");
        var tactic = item.Tactics.FirstOrDefault(t => t.CharacterId == _session.Intent.CharacterId);
        form.Field("tactic", "更新当前角色的打法（留空保留原打法）", tactic?.Text ?? ""); form.Field("tacticCondition", "打法成立条件", tactic?.Conditions ?? ""); form.Choice("tacticState", "打法条件现在是否成立", ["未知", "已满足", "未满足"], tactic is null ? 0 : (int)tactic.Condition);
        form.OnConfirm = () =>
        {
            var source = WithConfirmedSource(_session); var id = NewEvidenceSource(ref source, form.Value("basis"), "词条 " + item.Name); var effects = form.Checked("clear") ? ImmutableArray<RolledEffect>.Empty : item.Effects;
            if (form.Value("name").Length > 0) effects = effects.Add(new() { Id = "actual-" + Guid.NewGuid().ToString("N")[..10], Name = form.Value("name"), Confirmed = true, Scope = (ActivationScope)form.Index("scope"), Condition = (ConditionState)form.Index("condition"), Stacking = (StackingMode)form.Index("stacking"), StackingKey = form.Value("key"), Utility = OptionalNumber(form.Value("utility")), SourceIds = [id] });
            else if (!form.Checked("clear") && form.Value("tactic").Length == 0) throw new ArgumentException("请填写实际词条或打法，或明确选择清空记录。");
            effects = [.. effects.Where(e => !e.Id.StartsWith("coverage-unknown", StringComparison.Ordinal))];
            if (!form.Checked("complete")) effects = effects.Add(UnknownEffects(id));
            var tactics = item.Tactics;
            if (form.Value("tactic").Length > 0) tactics = [.. tactics.Where(t => t.CharacterId != source.Intent.CharacterId), new PlayTactic { CharacterId = source.Intent.CharacterId, Text = form.Value("tactic"), Conditions = form.Value("tacticCondition"), Condition = (ConditionState)form.Index("tacticState"), SourceIds = [id] }];
            EquipmentItem Update(EquipmentItem old) => old.Id == itemId ? old with { Effects = effects, Tactics = tactics } : old;
            var next = source with { Inventory = [.. source.Inventory.Select(Update)], OrbCandidates = [.. source.OrbCandidates.Select(Update)] };
            ValidateOrThrow(next); Change(next, "已更新实际词条。未确认的作用位置、条件和叠加不会计为已生效。");
        }; form.ShowDialog();
    }
    private static void ValidateOrThrow(SessionDocument document)
    { var errors = SessionImporter.Validate(document); if (!errors.IsEmpty) throw new ArgumentException(string.Join("；", errors.Take(4))); }
    private static RolledEffect UnknownEffects(string sourceId) => new() { Id = "coverage-unknown", Name = "完整词条尚未核对", Confirmed = false, Scope = ActivationScope.Unknown, Condition = ConditionState.Unknown, Stacking = StackingMode.Unknown, SourceIds = [sourceId] };
}

internal sealed class WorkspaceForm : Window
{
    private readonly StackPanel _body = new();
    private readonly Dictionary<string, TextBox> _fields = [];
    private readonly Dictionary<string, ComboBox> _choices = [];
    private readonly Dictionary<string, CheckBox> _checks = [];
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Foreground = Palette.Gold, Margin = new(0, 8, 0, 8) };
    internal Action? OnConfirm { get; set; }
    internal WorkspaceForm(Window owner, string title)
    {
        Owner = owner; Title = title; Width = 620; Height = 780; MinWidth = 500; MinHeight = 450; Background = Palette.Background; Foreground = Palette.Text; FontFamily = new("Microsoft YaHei UI"); WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new DockPanel { Margin = new(22) }; var footer = new StackPanel(); footer.Children.Add(_error); var buttons = new WrapPanel();
        var confirm = new Button { Content = "确认记录" }; confirm.Click += (_, _) => { try { OnConfirm?.Invoke(); DialogResult = true; } catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { _error.Text = ex.Message; } };
        var cancel = new Button { Content = "取消", IsCancel = true }; buttons.Children.Add(confirm); buttons.Children.Add(cancel); footer.Children.Add(buttons); DockPanel.SetDock(footer, Dock.Bottom); root.Children.Add(footer);
        root.Children.Add(new ScrollViewer { Content = _body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }); Content = root;
    }
    internal void Field(string key, string label, string value = "") { Note(label); var field = new TextBox { Text = value }; _fields.Add(key, field); _body.Children.Add(field); }
    internal void Choice(string key, string label, string[] values, int index = 0) { Note(label); var choice = new ComboBox { ItemsSource = values, SelectedIndex = index }; _choices.Add(key, choice); _body.Children.Add(choice); }
    internal void Check(string key, string label) { var control = new CheckBox { Content = label, Foreground = Palette.Text, Margin = new(0, 10, 0, 10) }; _checks.Add(key, control); _body.Children.Add(control); }
    internal void Note(string text) => _body.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Palette.Muted, Margin = new(0, 8, 0, 5), FontSize = 13 });
    internal void Element(UIElement element) => _body.Children.Add(element);
    internal string Value(string key) => _fields[key].Text.Trim();
    internal int Index(string key) => Math.Max(0, _choices[key].SelectedIndex);
    internal bool Checked(string key) => _checks[key].IsChecked == true;
    internal void Set(string key, string value) => _fields[key].Text = value;
}
