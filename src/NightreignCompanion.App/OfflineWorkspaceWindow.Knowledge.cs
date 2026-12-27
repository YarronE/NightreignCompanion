using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using NightreignCompanion.Data;

namespace NightreignCompanion.App;

internal sealed partial class OfflineWorkspaceWindow
{
    private OfflineBundle? _bundle;
    private long _bundleRequest;
    private readonly TextBox _search = new();
    private readonly ComboBox _factKind = new();
    private readonly ListBox _facts = new() { DisplayMemberPath = "Name", MinHeight = 150 };
    private readonly TextBox _factDetails = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBlock _bundleState = T("尚未加载严格校验的数据包。原生名称目录仍可用于人工核对身份。", 13, Palette.Gold);
    private static readonly string[] FactKindNames = ["武器", "词条", "角色", "征战方案", "商店", "敌人", "法术", "攻略规则", "掉落表", "修正与其他配置"];

    private UIElement BuildKnowledgeTab()
    {
        var root = new Grid(); root.RowDefinitions.Add(new() { Height = GridLength.Auto }); root.RowDefinitions.Add(new());
        var header = new StackPanel(); header.Children.Add(T("配置、攻略与来源", 23));
        header.Children.Add(T("查询解包事实用于理解可选内容。武器配置、词条池、掉落表和当前实际背包分别保存。", 14, Palette.Muted));
        var actions = new WrapPanel(); actions.Children.Add(B("载入本机准备好的数据", () => _ = LoadBundleAsync(Path.Combine(RepositoryPaths.FindRoot(), "local", "knowledge", "offline-bundle", "manifest.json"))));
        actions.Children.Add(B("选择数据包清单", () => { var dialog = new OpenFileDialog { Filter = "数据包清单|*.json" }; if (dialog.ShowDialog(this) == true) _ = LoadBundleAsync(dialog.FileName); }));
        actions.Children.Add(B("查看已整理攻略依据", ShowGuideEvidence)); header.Children.Add(actions); header.Children.Add(_bundleState);
        var search = new Grid(); search.ColumnDefinitions.Add(new()); search.ColumnDefinitions.Add(new() { Width = new GridLength(200) }); _search.ToolTip = "搜索原生名称、配置 ID、类型或字段";
        _search.TextChanged += (_, _) => FilterFacts(); search.Children.Add(_search);
        _factKind.ItemsSource = new[] { "全部配置" }.Concat(FactKindNames).ToArray(); _factKind.SelectedIndex = 0; _factKind.SelectionChanged += (_, _) => FilterFacts(); Grid.SetColumn(_factKind, 1); search.Children.Add(_factKind); header.Children.Add(search); root.Children.Add(header);
        var columns = Columns(380, 0); _facts.Margin = new(0, 10, 16, 0); _facts.SelectionChanged += (_, _) => ShowFact(_facts.SelectedItem as StaticFact); columns.Children.Add(_facts);
        _factDetails.Margin = new(0, 10, 0, 0); Grid.SetColumn(_factDetails, 1); columns.Children.Add(_factDetails); Grid.SetRow(columns, 1); root.Children.Add(columns);
        Loaded += async (_, _) => { var path = Path.Combine(RepositoryPaths.FindRoot(), "local", "knowledge", "offline-bundle", "manifest.json"); if (File.Exists(path)) await LoadBundleAsync(path); }; return root;
    }
    private async Task LoadBundleAsync(string path)
    {
        var request = ++_bundleRequest; _bundleState.Text = "正在校验数据包及其来源快照，完成前继续使用之前的有效数据。";
        try
        {
            var result = await Task.Run(() => BundleImporter.Load(path)); if (request != _bundleRequest) return;
            if (!result.IsValid) { _bundleState.Text = "数据包未启用。" + string.Join("；", result.Errors.Take(4)); return; }
            _bundle = result.Bundle!; _bundleState.Text = $"已校验 {_bundle.Facts.Length} 条配置事实 · EXE {_bundle.Build.ExecutableVersion} / regulation {_bundle.Build.RegulationVersion}\n指纹 {_bundle.Fingerprint}\n验证对象为包内来源快照，当前游戏兼容性另行验收。";
            FilterFacts(); RenderReadiness();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { if (request == _bundleRequest) _bundleState.Text = "数据包读取失败，之前的数据保留。" + ex.Message; }
    }
    private void FilterFacts()
    {
        if (_bundle is null) { _facts.ItemsSource = null; return; }
        StaticFactKind? kind = _factKind.SelectedIndex > 0 ? Enum.GetValues<StaticFactKind>()[_factKind.SelectedIndex - 1] : null;
        _facts.ItemsSource = _bundle.Search(_search.Text.Trim(), kind, 150).ToArray();
    }
    private void ShowFact(StaticFact? fact)
    {
        if (fact is null) { _factDetails.Text = "选择一条配置查看原始字段与来源。"; return; }
        var text = new StringBuilder(); text.AppendLine(fact.Name); text.AppendLine($"{FactKindNames[(int)fact.Kind]} · 原生 ID {fact.NativeId} · {fact.Family}");
        text.AppendLine($"物理定位 {fact.Source.Table} / row {fact.Source.PhysicalRow} / {fact.Source.SourceId}"); text.AppendLine("名称性质 · " + (fact.LabelKind switch { "native_localization" => "原生本地化名称", "tool_annotation" => "工具注释", "community_guidance" => "社区攻略", _ => "尚无本地化名称的配置标识" }));
        text.AppendLine("静态配置不能证明本局取得、当前生效、实际掉落概率或最终伤害。");
        foreach (var gap in fact.Gaps) text.AppendLine("待核对 · " + gap);
        text.AppendLine(); text.AppendLine("原始字段（字段单位和作用以对应证据为准）");
        foreach (var pair in fact.Fields.OrderBy(p => p.Key, StringComparer.Ordinal)) text.AppendLine(pair.Key + " = " + pair.Value.ToString());
        _factDetails.Text = text.ToString();
    }
    private void AppendDataReadiness(StackPanel panel)
    {
        panel.Children.Add(T(_bundle is null ? "数据 · 严格来源包尚未加载，可用人工录入继续。" : $"数据 · 已校验 {_bundle.Facts.Length} 条静态配置，{_bundle.Sources.Length} 份来源快照。", 14, Palette.Blue));
        if (_bundle is not null) foreach (var gap in _bundle.Gaps.Take(7)) panel.Children.Add(T(gap, 12, Palette.Gold));
    }
    private void ShowGuideEvidence()
    {
        var path = Path.Combine(RepositoryPaths.FindRoot(), "local", "knowledge", "novice-guide-evidence.json");
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 2_000_000) { _status.Text = "本机没有已整理的攻略依据目录。"; return; }
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var output = new StringBuilder("攻略与社媒证据\n资料版本与实际适用性仍须核对；多次转写不作为独立实测票数。\n\n");
            if (document.RootElement.TryGetProperty("sources", out var sources)) foreach (var source in sources.EnumerateArray()) output.AppendLine(source.TryGetProperty("title", out var title) ? title.GetString() : source.ToString());
            if (document.RootElement.TryGetProperty("rules", out var rules)) foreach (var rule in rules.EnumerateArray()) { output.AppendLine(); output.AppendLine(JsonSerializer.Serialize(rule, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping })); }
            _factDetails.Text = output.ToString(); _tabs.SelectedIndex = 2;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { _status.Text = "攻略目录读取失败。" + ex.Message; }
    }
}
