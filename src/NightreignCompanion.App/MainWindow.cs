using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using NightreignCompanion.Core;

namespace NightreignCompanion.App;

internal sealed class MainWindow : Window
{
    private SessionDocument _session = SampleSession.Create();
    private RoutePlan _plan = new();
    private readonly OverlayWindow _overlay = new();
    private readonly MapDiagram _map = new();
    private readonly Dictionary<string, TextBox> _fields = [];
    private readonly ComboBox _objective = new();
    private readonly ComboBox _node = new() { DisplayMemberPath = "Name", SelectedValuePath = "Id" };
    private readonly TextBlock _source = new();
    private readonly TextBlock _status = new();
    private readonly TextBlock _hotkeyStatus = new();
    private readonly TextBlock _summary = new();
    private readonly Button _mapToggle = new();
    private readonly StackPanel _routeCards = new();
    private readonly StackPanel _lootCards = new();
    private readonly StackPanel _inventoryCards = new();
    private HwndSource? _windowSource;
    private bool _filling;
    private bool _dirty;
    private bool _smoke;
    private bool _mapHotkeyRegistered;
    private bool _editorHotkeyRegistered;
    private readonly bool _enableHotkeys;
    private const int MapHotkey = 0x4E01;
    private const int EditorHotkey = 0x4E02;

    internal MainWindow(bool enableHotkeys = true)
    {
        _enableHotkeys = enableHotkeys;
        Title = "NightreignCompanion · 路线与装备";
        Width = 1440;
        Height = 960;
        MinWidth = 1100;
        MinHeight = 720;
        Background = Palette.Background;
        Foreground = Palette.Text;
        FontFamily = new FontFamily("Microsoft YaHei UI");
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Content = BuildLayout();
        SourceInitialized += OnSourceInitialized;
        Closed += OnClosed;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { HideOverlay(); e.Handled = true; }
        };
        LoadSession(_session);
    }

    private UIElement BuildLayout()
    {
        var root = new Grid { Margin = new Thickness(24) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 16) };
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(Action("连接游戏", () => new LivePilotWindow { Owner = this }.Show()));
        actions.Children.Add(Action("导入会话 JSON", ImportSession));
        actions.Children.Add(Action("重置示例", () => LoadSession(SampleSession.Create())));
        actions.Children.Add(Action("攻略依据", ShowKnowledge));
        DockPanel.SetDock(actions, Dock.Right);
        header.Children.Add(actions);
        var title = new StackPanel();
        title.Children.Add(Label("路线与装备", 26, Palette.Text, FontWeights.SemiBold));
        _source.Foreground = Palette.Gold;
        _source.FontSize = 14;
        _source.Margin = new Thickness(0, 6, 0, 0);
        title.Children.Add(_source);
        header.Children.Add(title);
        root.Children.Add(header);

        var toolbar = new Border { Background = Palette.Panel, BorderBrush = Palette.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(14), Margin = new Thickness(0, 0, 0, 18) };
        var toolbarGrid = new Grid();
        toolbarGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbarGrid.ColumnDefinitions.Add(new ColumnDefinition());
        _mapToggle.Content = "地图已关闭 · 显示路线";
        _mapToggle.Margin = new Thickness(0, 0, 18, 0);
        _mapToggle.Padding = new Thickness(16, 10, 16, 10);
        _mapToggle.Click += (_, _) => ToggleMap();
        toolbarGrid.Children.Add(_mapToggle);
        var help = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        help.Children.Add(Label(_enableHotkeys ? "手动确认地图开关  ·  Ctrl + Alt + N" : "使用左侧按钮确认地图开关；全局快捷键由主工作区管理", 14, Palette.Blue));
        help.Children.Add(Label("独立坐标示意，未对齐游戏地图。修改输入会隐藏路线。", 13, Palette.Muted));
        Grid.SetColumn(help, 1);
        toolbarGrid.Children.Add(help);
        toolbar.Child = toolbarGrid;
        Grid.SetRow(toolbar, 1);
        root.Children.Add(toolbar);

        var workspace = new Grid();
        workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(262) });
        workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        workspace.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(328) });
        var setup = new StackPanel();
        setup.Children.Add(Label("本局信息", 18, Palette.Text, FontWeights.SemiBold));
        setup.Children.Add(Label("数值由玩家确认；留空表示未知", 12, Palette.Muted));
        var pair = new Grid();
        pair.ColumnDefinitions.Add(new ColumnDefinition());
        pair.ColumnDefinitions.Add(new ColumnDefinition());
        AddPair(pair, "day", "天数", "level", "等级");
        setup.Children.Add(pair);
        pair = NewPair(); AddPair(pair, "upgrade", "武器强化", "flasks", "圣杯瓶数量"); setup.Children.Add(pair);
        setup.Children.Add(Field("burden", "可接受的战斗负担（示意单位）"));
        setup.Children.Add(Field("character", "角色"));
        setup.Children.Add(Field("target", "Boss 对策属性"));
        setup.Children.Add(Field("weapon", "想玩的武器"));
        _fields["character"].ToolTip = "会话中的角色标识，须与装备适性和打法依据一致。";
        _fields["target"].ToolTip = "会话中有依据的对策标签，例如合成示例中的 holy。";
        _fields["weapon"].ToolTip = "会话中有依据的武器类型标签，例如合成示例中的 greatsword。";
        pair = NewPair(); AddPair(pair, "budget", "剩余时间（秒）", "reserve", "预留时间（秒）"); setup.Children.Add(pair);
        setup.Children.Add(Label("路线目标", 13, Palette.Muted));
        _objective.ItemsSource = new[] { "总价值", "Boss 对策", "偏好武器" };
        _objective.SelectionChanged += (_, _) => InputEdited();
        setup.Children.Add(_objective);
        var replan = Action("重新规划", () => ApplyInputs());
        replan.Background = Palette.Blue; replan.Foreground = Palette.Background;
        setup.Children.Add(replan);
        setup.Children.Add(Label("地点确认", 16, Palette.Text, FontWeights.SemiBold));
        setup.Children.Add(_node);
        var nodeActions = new WrapPanel();
        nodeActions.Children.Add(Action("设为当前位置", () => ChangeNode(NodeAction.Current)));
        nodeActions.Children.Add(Action("标记完成", () => ChangeNode(NodeAction.Complete)));
        nodeActions.Children.Add(Action("跳过", () => ChangeNode(NodeAction.Skip)));
        nodeActions.Children.Add(Action("恢复", () => ChangeNode(NodeAction.Restore)));
        setup.Children.Add(nodeActions);
        setup.Children.Add(Label("叠加窗口位置（屏幕逻辑像素）", 13, Palette.Muted));
        pair = NewPair(); AddPair(pair, "overlayLeft", "左", "overlayTop", "上"); setup.Children.Add(pair);
        pair = NewPair(); AddPair(pair, "overlayWidth", "宽", "overlayHeight", "高"); setup.Children.Add(pair);
        var setupScroll = Scroll(setup); setupScroll.Margin = new Thickness(0, 0, 18, 0);
        workspace.Children.Add(setupScroll);

        var center = new Grid { Margin = new Thickness(0, 0, 18, 0) };
        center.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 280 });
        center.RowDefinitions.Add(new RowDefinition { Height = new GridLength(280) });
        center.Children.Add(_map);
        var route = new StackPanel { Margin = new Thickness(0, 16, 0, 0) };
        _summary.FontSize = 17; _summary.Foreground = Palette.Blue; _summary.TextWrapping = TextWrapping.Wrap;
        route.Children.Add(_summary); route.Children.Add(_routeCards);
        var routeScroll = Scroll(route);
        Grid.SetRow(routeScroll, 1); center.Children.Add(routeScroll);
        Grid.SetColumn(center, 1); workspace.Children.Add(center);

        var equipment = new StackPanel();
        equipment.Children.Add(Label("球体武器比较", 18, Palette.Text, FontWeights.SemiBold));
        equipment.Children.Add(Label("交互后，将已确认的候选填入会话 JSON", 12, Palette.Muted));
        equipment.Children.Add(_lootCards);
        equipment.Children.Add(Label("实际持有", 18, Palette.Text, FontWeights.SemiBold));
        equipment.Children.Add(_inventoryCards);
        var equipmentScroll = Scroll(equipment);
        Grid.SetColumn(equipmentScroll, 2); workspace.Children.Add(equipmentScroll);
        Grid.SetRow(workspace, 2); root.Children.Add(workspace);

        var footer = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
        _status.FontSize = 13; _status.Foreground = Palette.Gold; _status.TextWrapping = TextWrapping.Wrap;
        _hotkeyStatus.FontSize = 12; _hotkeyStatus.Foreground = Palette.Muted; _hotkeyStatus.TextWrapping = TextWrapping.Wrap;
        footer.Children.Add(_status); footer.Children.Add(_hotkeyStatus);
        Grid.SetRow(footer, 3); root.Children.Add(footer);
        return root;
    }

    private static Grid NewPair()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        return grid;
    }

    private void AddPair(Grid grid, string first, string firstLabel, string second, string secondLabel)
    {
        var left = Field(first, firstLabel); left.Margin = new Thickness(0, 0, 8, 0); grid.Children.Add(left);
        var right = Field(second, secondLabel); Grid.SetColumn(right, 1); grid.Children.Add(right);
    }

    private StackPanel Field(string key, string title)
    {
        var panel = new StackPanel();
        panel.Children.Add(Label(title, 13, Palette.Muted));
        var input = new TextBox { ToolTip = title };
        input.TextChanged += (_, _) => InputEdited();
        _fields.Add(key, input);
        panel.Children.Add(input);
        return panel;
    }

    private static TextBlock Label(string text, double size, Brush color, FontWeight? weight = null) => new()
    {
        Text = text, FontSize = size, Foreground = color, FontWeight = weight ?? FontWeights.Normal,
        TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 7)
    };
    private static Button Action(string text, Action action)
    {
        var button = new Button { Content = text };
        button.Click += (_, _) => action();
        return button;
    }
    private static ScrollViewer Scroll(UIElement content) => new() { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

    private void LoadSession(SessionDocument session)
    {
        HideOverlay();
        _session = session;
        _filling = true;
        void Set(string name, object? value) => _fields[name].Text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
        Set("day", session.Day); Set("level", session.Player.Level); Set("upgrade", session.Player.Upgrade); Set("flasks", session.Player.Flasks);
        Set("burden", session.Player.MaxNoviceBurden); Set("character", session.Intent.CharacterId); Set("target", session.Intent.TargetTag); Set("weapon", session.Intent.PreferredWeaponFamily);
        Set("budget", session.TimeBudgetSeconds); Set("reserve", session.ReserveSeconds);
        if (_fields["overlayWidth"].Text.Length == 0)
        { Set("overlayLeft", 120); Set("overlayTop", 100); Set("overlayWidth", 1000); Set("overlayHeight", 680); }
        _objective.SelectedIndex = (int)session.Intent.Objective;
        _node.ItemsSource = session.Nodes.Where(n => n.Day == session.Day).ToArray();
        _node.SelectedValue = session.CurrentNodeId;
        _filling = false;
        _dirty = false;
        RefreshResults();
        _status.Text = "本局信息已载入。手动确认地图打开后可显示路线。";
    }

    private void InputEdited()
    {
        if (_filling) return;
        HideOverlay();
        _dirty = true;
        _status.Text = "输入已修改。点击“重新规划”后更新路线和装备比较。";
    }

    private bool ApplyInputs()
    {
        HideOverlay();
        try
        {
            int? Number(string key)
            {
                var text = _fields[key].Text.Trim();
                if (text.Length == 0) return null;
                if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < 0) throw new FormatException("等级、强化、瓶数和天数需要填写非负整数。");
                return value;
            }
            double? Amount(string key)
            {
                var text = _fields[key].Text.Trim();
                if (text.Length == 0) return null;
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value) || value < 0) throw new FormatException("时间和战斗负担需要填写非负数。");
                return value;
            }
            var day = Number("day") ?? throw new FormatException("请填写天数。");
            if (day < 1 || day > 3) throw new FormatException("天数须为 1 到 3。");
            var document = _session with
            {
                Day = day,
                Player = new PlayerReadiness { Level = Number("level"), Upgrade = Number("upgrade"), Flasks = Number("flasks"), MaxNoviceBurden = Amount("burden") },
                Intent = new PlayerIntent { CharacterId = _fields["character"].Text.Trim(), TargetTag = _fields["target"].Text.Trim(), PreferredWeaponFamily = _fields["weapon"].Text.Trim(), Objective = (PlanningObjective)Math.Max(0, _objective.SelectedIndex) },
                TimeBudgetSeconds = Amount("budget"), ReserveSeconds = Amount("reserve")
            };
            _session = document;
            _dirty = false;
            var selected = _node.SelectedValue as string;
            _node.ItemsSource = document.Nodes.Where(n => n.Day == day).ToArray();
            _node.SelectedValue = selected ?? document.CurrentNodeId;
            RefreshResults();
            _status.Text = "已根据当前信息重新规划。战斗门槛仅供参考，满足条件不保证胜利。";
            return true;
        }
        catch (FormatException ex) { _status.Text = ex.Message; return false; }
    }

    private void RefreshResults()
    {
        _plan = RoutePlanner.Plan(_session);
        _map.Update(_session, _plan);
        _source.Text = (_session.SourceMode == "synthetic" ? "合成示例" : "手动输入") + " · 未连接游戏";
        _source.ToolTip = "地图标识：" + _session.MapId;
        _summary.Text = _plan.Stops.IsEmpty ? "暂无可推荐的路线" : $"{_plan.Stops.Length} 站 · 含预留约 {_plan.TotalSeconds / 60:0.#} 分钟 · 规划分 {_plan.Score:0.#}";
        _routeCards.Children.Clear();
        for (var i = 0; i < _plan.Stops.Length; i++)
        {
            var stop = _plan.Stops[i];
            var content = new StackPanel();
            content.Children.Add(Label($"{i + 1}  {stop.Name}   ·   预计完成 {stop.ArrivalSeconds / 60:0.#} 分钟", 15, Palette.Text, FontWeights.SemiBold));
            var keyReason = stop.Reasons.FirstOrDefault(r => r.Contains("最低条件", StringComparison.Ordinal) || r.Contains("没有专用战斗门槛", StringComparison.Ordinal)) ?? stop.Reasons.FirstOrDefault();
            if (keyReason is not null) content.Children.Add(Label(keyReason, 13, Palette.Muted));
            var routeDetails = new StackPanel();
            foreach (var reason in stop.Reasons.Where(r => r != keyReason)) routeDetails.Children.Add(Label(reason, 12, Palette.Muted));
            if (routeDetails.Children.Count > 0) content.Children.Add(new Expander { Header = "价值、耗时与依据", Content = routeDetails, Foreground = Palette.Muted });
            _routeCards.Children.Add(Card(content));
        }
        foreach (var reason in _plan.Reasons) _routeCards.Children.Add(Label(reason, 13, Palette.Muted));
        foreach (var gap in _plan.Gaps) _routeCards.Children.Add(Label(gap, 13, Palette.Gold));
        if (!_plan.Alternatives.IsEmpty)
        {
            var excluded = new StackPanel();
            foreach (var alternative in _plan.Alternatives) excluded.Children.Add(Label($"{alternative.Name} · {alternative.Reason}", 13, Palette.Muted));
            _routeCards.Children.Add(new Expander { Header = "其他地点与暂缓原因", Content = excluded, Foreground = Palette.Muted, Margin = new Thickness(0, 9, 0, 0) });
        }
        RenderEquipment();
    }

    private static Border Card(UIElement content) => new() { Child = content, Background = Palette.Panel, BorderBrush = Palette.Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(12), Margin = new Thickness(0, 7, 0, 7) };

    private void RenderEquipment()
    {
        _lootCards.Children.Clear();
        var advice = EquipmentAdvisor.Evaluate(_session);
        if (advice.Candidates.IsEmpty) _lootCards.Children.Add(Label("暂无待比较的已确认武器。", 14, Palette.Muted));
        foreach (var item in advice.Candidates)
        {
            var panel = new StackPanel();
            var decision = item.Decision switch { AdviceDecision.Replace => "建议替换", AdviceDecision.Keep => "保留当前主武器", _ => "待确认" };
            panel.Children.Add(Label(item.Name, 17, Palette.Text, FontWeights.SemiBold));
            panel.Children.Add(Label(decision, 14, item.IsRecommended ? Palette.Blue : Palette.Gold));
            if (item.Score is not null) panel.Children.Add(Label($"候选规划分 {item.Score:0.#} · 当前 {item.CurrentScore:0.#}", 12, Palette.Muted));
            if (!item.Reasons.IsEmpty) panel.Children.Add(Label(item.Reasons[0], 13, Palette.Muted));
            if (!string.IsNullOrWhiteSpace(item.Tactic)) panel.Children.Add(Label("打法 · " + item.Tactic, 14, Palette.Blue));
            if (item.Decision == AdviceDecision.Unresolved)
                panel.Children.Add(Label(item.Gaps.LastOrDefault() ?? advice.Gaps.FirstOrDefault() ?? "比较条件尚未确认。", 12, Palette.Gold));
            var components = new StackPanel();
            foreach (var reason in item.Reasons.Skip(1)) components.Children.Add(Label(reason, 12, Palette.Muted));
            foreach (var gap in item.Gaps) components.Children.Add(Label(gap, 12, Palette.Gold));
            if (components.Children.Count > 0) panel.Children.Add(new Expander { Header = item.Gaps.IsEmpty ? "评分组件与依据" : $"评分与待确认信息（{item.Gaps.Length}）", Content = components, Foreground = Palette.Muted, Margin = new Thickness(0, 2, 0, 8) });
            var actual = _session.OrbCandidates.FirstOrDefault(c => c.Id == item.ItemId);
            if (actual is { Confirmed: true, IsPoolOnly: false } && item.Decision != AdviceDecision.Unresolved && _session.InventoryCapacity.HasValue)
            {
                if (item.DropsPreviousMain)
                {
                    var oldName = _session.Inventory.FirstOrDefault(c => c.Id == item.ReplacedItemId)?.Name ?? "旧主武器";
                    panel.Children.Add(Label("此操作会放弃 " + oldName, 12, Palette.Gold));
                }
                panel.Children.Add(Action(item.DropsPreviousMain ? "确认替换并放弃旧主武器" : "确认拾取并设为主武器", () => AcceptCandidate(item.ItemId)));
            }
            _lootCards.Children.Add(Card(panel));
        }
        if (!advice.Gaps.IsEmpty)
        {
            var commonGaps = new StackPanel();
            foreach (var gap in advice.Gaps) commonGaps.Children.Add(Label(gap, 12, Palette.Gold));
            _lootCards.Children.Add(new Expander { Header = "本局装备信息缺口", Content = commonGaps, Foreground = Palette.Muted, Margin = new Thickness(0, 2, 0, 14) });
        }
        _inventoryCards.Children.Clear();
        _inventoryCards.Children.Add(Label(_session.InventoryCapacity is int capacity ? $"已录入 {_session.Inventory.Length} 件 · 容量 {capacity}" : $"已录入 {_session.Inventory.Length} 件 · 容量待确认", 12, Palette.Muted));
        if (_session.Inventory.IsEmpty) _inventoryCards.Children.Add(Label("未录入实际持有的装备。", 14, Palette.Gold));
        foreach (var item in _session.Inventory)
        {
            var panel = new StackPanel();
            panel.Children.Add(Label(item.Name, 15, Palette.Text, FontWeights.SemiBold));
            var position = item.Position switch { EquipmentPosition.MainHand => "手持主武器", EquipmentPosition.OffHand => "副手持有", EquipmentPosition.Equipped => "已装备", EquipmentPosition.Carried => "背包携带", _ => "未设定位置" };
            panel.Children.Add(Label(position + " · " + item.WeaponFamily, 12, Palette.Blue));
            foreach (var effect in item.Effects)
            {
                var scope = effect.Scope switch { ActivationScope.InHand => "手持时", ActivationScope.Equipped => "装备时", ActivationScope.Carried => "携带时", _ => "生效位置未知" };
                panel.Children.Add(Label($"{effect.Name} · {scope}" + (effect.Confirmed ? "" : " · 待确认"), 12, Palette.Muted));
            }
            _inventoryCards.Children.Add(Card(panel));
        }
    }

    private enum NodeAction { Current, Complete, Skip, Restore }
    private void ChangeNode(NodeAction action)
    {
        if (_dirty && !ApplyInputs()) return;
        if (_node.SelectedValue is not string id) { _status.Text = "先选择一个当前日期的地点。"; return; }
        HideOverlay();
        _session = action switch
        {
            NodeAction.Current => _session with { CurrentNodeId = id, CompletedNodeIds = [.. _session.CompletedNodeIds.Where(x => x != id)], SkippedNodeIds = [.. _session.SkippedNodeIds.Where(x => x != id)] },
            NodeAction.Complete => _session with { CurrentNodeId = id, CompletedNodeIds = [.. _session.CompletedNodeIds.Where(x => x != id), id], SkippedNodeIds = [.. _session.SkippedNodeIds.Where(x => x != id)] },
            NodeAction.Skip => _session with { SkippedNodeIds = [.. _session.SkippedNodeIds.Where(x => x != id), id], CompletedNodeIds = [.. _session.CompletedNodeIds.Where(x => x != id)] },
            _ => _session with { SkippedNodeIds = [.. _session.SkippedNodeIds.Where(x => x != id)], CompletedNodeIds = [.. _session.CompletedNodeIds.Where(x => x != id)] }
        };
        RefreshResults();
        _status.Text = "地点状态已更新，旧路线已隐藏。";
    }

    private void AcceptCandidate(string id)
    {
        if (_dirty && !ApplyInputs()) return;
        HideOverlay();
        try
        {
            var comparison = EquipmentAdvisor.Evaluate(_session).Candidates.FirstOrDefault(item => item.ItemId == id);
            if (comparison is null || comparison.Decision == AdviceDecision.Unresolved)
            {
                _status.Text = "尚未修改实际持有。当前比较条件待确认，请先查看装备信息缺口。";
                return;
            }
            _session = EquipmentAdvisor.AcceptCandidate(_session, id);
            RefreshResults();
            _status.Text = comparison.DropsPreviousMain
                ? "已按确认方案换装并移除旧主武器，清空本次球体候选。"
                : "已将武器加入实际持有，并清空本次球体候选。原主武器已改为携带。";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            _status.Text = "尚未修改实际持有。" + ex.Message;
        }
    }

    private Rect OverlayBounds()
    {
        double Value(string key)
        {
            if (!double.TryParse(_fields[key].Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || !double.IsFinite(number)) throw new FormatException("叠加窗口位置和尺寸需要填写有效数值。");
            return number;
        }
        var left = Value("overlayLeft"); var top = Value("overlayTop"); var width = Value("overlayWidth"); var height = Value("overlayHeight");
        if (width < 350 || height < 300 || width > 8000 || height > 8000) throw new FormatException("叠加窗口宽须为 350 到 8000，高须为 300 到 8000。");
        var bounds = new Rect(left, top, width, height);
        var desktop = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        if (!_smoke && !desktop.IntersectsWith(bounds)) throw new FormatException("叠加窗口位于屏幕外，请调整左、上数值。");
        return bounds;
    }

    private void ToggleMap()
    {
        if (_overlay.IsVisible) { HideOverlay(); _status.Text = "地图已手动关闭。"; return; }
        if (_dirty && !ApplyInputs()) return;
        if (!_plan.HasDrawablePath || _plan.Stops.IsEmpty) { _status.Text = "当前没有完整的已确认连接和坐标，无法叠加路线。请先查看路线中的缺口。"; return; }
        try
        {
            _overlay.Present(_session, _plan, OverlayBounds());
            _mapToggle.Content = "地图已打开 · 隐藏路线";
            _status.Text = "正在显示手动坐标示意。Ctrl + Alt + N 隐藏；Ctrl + Alt + E 返回编辑器。";
        }
        catch (Exception ex) when (ex is FormatException or InvalidOperationException)
        { HideOverlay(); _status.Text = "叠加窗口未显示。" + ex.Message; }
    }

    private void HideOverlay()
    {
        if (_overlay.IsVisible) _overlay.Hide();
        _mapToggle.Content = "地图已关闭 · 显示路线";
    }

    private bool ImportJson(string json)
    {
        var result = SessionImporter.Load(json);
        if (!result.IsValid || result.Session is null) { _status.Text = "导入失败，保留当前会话。\n" + string.Join("\n", result.Errors.Take(5)); return false; }
        LoadSession(result.Session);
        return true;
    }

    private void ImportSession()
    {
        HideOverlay();
        var dialog = new OpenFileDialog { Title = "导入已手动确认的会话", Filter = "会话 JSON (*.json)|*.json", CheckFileExists = true, Multiselect = false };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (new FileInfo(dialog.FileName).Length > 5_000_000) { _status.Text = "会话文件超过 5 MB，未导入。"; return; }
            ImportJson(File.ReadAllText(dialog.FileName));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _status.Text = "无法读取会话文件。" + ex.Message; }
    }

    private void ShowKnowledge()
    {
        HideOverlay();
        var details = new StringBuilder();
        details.AppendLine("地图标识：" + _session.MapId);
        details.AppendLine("当前会话的来源");
        foreach (var (id, source) in _session.Sources)
        {
            details.AppendLine($"\n[{id}] {source.Title}\n{source.Location}\n定位：{source.Locator}\n版本：{source.BuildVersion ?? "未知"}  确认：{source.ConfirmationStatus}\n新手适用条件：{source.NoviceApplicability}");
        }
        details.AppendLine("\n当前会话的攻略规则");
        foreach (var rule in _session.GuidanceRules)
            details.AppendLine($"\n{rule.Id} · {rule.Kind}\n{rule.Explanation}\n依据：{string.Join(", ", rule.SourceIds)}");
        var evidencePath = Path.Combine(RepositoryPaths.FindRoot(), "local", "knowledge", "novice-guide-evidence.json");
        details.AppendLine("\n本地攻略材料（只读）");
        try
        {
            if (File.Exists(evidencePath) && new FileInfo(evidencePath).Length <= 2_000_000)
            {
                using var evidence = JsonDocument.Parse(File.ReadAllText(evidencePath));
                details.AppendLine(JsonSerializer.Serialize(evidence.RootElement, new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
            }
            else details.AppendLine("未找到本地攻略材料，或文件超出 2 MB。当前会话仍只使用上方绑定的来源与规则。");
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { details.AppendLine("读取失败：" + ex.Message); }
        var window = new Window { Owner = this, Title = "攻略依据", Width = 880, Height = 700, Background = Palette.Background, Foreground = Palette.Text, WindowStartupLocation = WindowStartupLocation.CenterOwner };
        window.Content = new TextBox { Text = details.ToString(), IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(18), FontFamily = FontFamily, FontSize = 14 };
        window.ShowDialog();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        _windowSource = HwndSource.FromHwnd(handle);
        _windowSource?.AddHook(WindowMessage);
        if (_smoke || !_enableHotkeys) { _hotkeyStatus.Text = "全局快捷键由主工作区管理；此窗口使用按钮与任务栏恢复。"; return; }
        _mapHotkeyRegistered = NativeWindow.RegisterHotKey(handle, MapHotkey, NativeWindow.Modifiers, 0x4E);
        _editorHotkeyRegistered = NativeWindow.RegisterHotKey(handle, EditorHotkey, NativeWindow.Modifiers, 0x45);
        _hotkeyStatus.Text = HotkeyMessage(_mapHotkeyRegistered, _editorHotkeyRegistered);
    }

    internal static string HotkeyMessage(bool map, bool editor) =>
        (map ? "Ctrl + Alt + N 显隐路线" : "Ctrl + Alt + N 注册失败，请使用上方按钮") + "  ·  " +
        (editor ? "Ctrl + Alt + E 返回编辑器" : "Ctrl + Alt + E 注册失败，请从任务栏打开编辑器") + "  ·  Esc 在编辑器内隐藏路线";

    private nint WindowMessage(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message != NativeWindow.HotkeyMessage) return 0;
        if ((int)wParam == MapHotkey) { ToggleMap(); handled = true; }
        if ((int)wParam == EditorHotkey)
        {
            HideOverlay();
            Show();
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            Activate(); handled = true;
        }
        return 0;
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        if (_mapHotkeyRegistered) NativeWindow.UnregisterHotKey(handle, MapHotkey);
        if (_editorHotkeyRegistered) NativeWindow.UnregisterHotKey(handle, EditorHotkey);
        _windowSource?.RemoveHook(WindowMessage);
        _overlay.Close();
    }

    internal string RunSmokeTest()
    {
        _smoke = true;
        ShowActivated = false;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = -20000; Top = -20000;
        Show();
        var checks = new List<string>();
        void Check(bool value, string label)
        { if (!value) throw new InvalidOperationException("FAIL: " + label); checks.Add("PASS: " + label); }
        Check(!_overlay.IsVisible && !_dirty, "Map starts manually closed with a loaded sample.");
        Check(_plan.Stops.Length > 0 && _plan.HasDrawablePath, "The host renders a connected sample route from the real core.");
        _fields["overlayLeft"].Text = "-20000"; _fields["overlayTop"].Text = "-20000";
        ApplyInputs(); ToggleMap();
        Check(_overlay.IsVisible && !_overlay.ShowActivated && _overlay.Topmost && !_overlay.ShowInTaskbar, "Overlay is visible, topmost and nonactivating.");
        var overlayHandle = new WindowInteropHelper(_overlay).Handle;
        Check((NativeWindow.GetWindowLong(overlayHandle, NativeWindow.ExStyleIndex) & NativeWindow.RequiredOverlayStyles) == NativeWindow.RequiredOverlayStyles, "Native transparent/layered/noactivate/toolwindow styles are present.");
        RenderWindow(_overlay, "overlay.png");
        Check(File.Exists(Path.Combine(RepositoryPaths.FindRoot(), "local", "validation", "overlay.png")), "The actual transparent overlay visual rendered to local/validation/overlay.png.");
        _fields["level"].Text = "1";
        Check(_dirty && !_overlay.IsVisible, "Editing player inputs immediately hides stale geometry.");
        Check(ApplyInputs() && _session.Player.Level == 1, "Manual readiness edits reach the planner.");
        LoadSession(SampleSession.Create());
        var stop = _plan.Stops[0].NodeId;
        _node.SelectedValue = stop; ChangeNode(NodeAction.Complete);
        Check(_session.CurrentNodeId == stop && _session.CompletedNodeIds.Contains(stop), "The actual completion command updates location and completed state.");
        ChangeNode(NodeAction.Skip);
        Check(_session.SkippedNodeIds.Contains(stop) && !_session.CompletedNodeIds.Contains(stop), "The actual skip command updates exclusive node state.");
        ChangeNode(NodeAction.Restore);
        Check(!_session.SkippedNodeIds.Contains(stop), "The actual restore command clears the skip.");
        LoadSession(SampleSession.Create());
        var original = _session;
        Check(!ImportJson("{ invalid json") && ReferenceEquals(original, _session), "A rejected import preserves the previous document atomically.");
        Check(ImportJson(SessionImporter.Serialize(SampleSession.CreateManualTemplate())) && _source.Text.StartsWith("手动输入", StringComparison.Ordinal), "A valid manual import visibly changes the source label without claiming its observations are confirmed.");
        LoadSession(SampleSession.Create());
        var candidate = _session.OrbCandidates.First(c => c.Confirmed && !c.IsPoolOnly);
        AcceptCandidate(candidate.Id);
        Check(_session.OrbCandidates.IsEmpty && _session.Inventory.Single(c => c.Id == candidate.Id).Position == EquipmentPosition.MainHand, "Accepting actual loot clears stale candidates and assigns the main hand.");
        Check(_session.Inventory.Count(c => c.Position == EquipmentPosition.MainHand) == 1, "Acceptance leaves exactly one main weapon.");
        LoadSession(SampleSession.Create() with { InventoryCapacity = SampleSession.Create().Inventory.Length });
        var full = _session;
        var oldMain = full.Inventory.Single(c => c.Position == EquipmentPosition.MainHand).Id;
        var fullCandidate = full.OrbCandidates.First(c => c.Confirmed && !c.IsPoolOnly).Id;
        Check(EquipmentAdvisor.Evaluate(full).Candidates.Single(c => c.ItemId == fullCandidate).DropsPreviousMain, "A known full inventory comparison explicitly drops the previous main weapon.");
        AcceptCandidate(fullCandidate);
        Check(!_session.Inventory.Any(c => c.Id == oldMain) && _session.Inventory.Length == full.Inventory.Length && _session.OrbCandidates.IsEmpty, "The explicit full-capacity swap removes the old main weapon and clears candidates.");
        LoadSession(SampleSession.Create() with { InventoryCapacity = null, InventoryCapacitySourceIds = [] });
        var unknownCapacity = _session;
        AcceptCandidate(unknownCapacity.OrbCandidates.First(c => c.Confirmed && !c.IsPoolOnly).Id);
        Check(ReferenceEquals(unknownCapacity, _session) && _status.Text.StartsWith("尚未修改", StringComparison.Ordinal), "Unknown capacity pickup fails visibly and preserves the document.");
        Check(HotkeyMessage(false, false).Contains("注册失败", StringComparison.Ordinal), "Shortcut registration failure has a visible button/taskbar recovery message.");
        LoadSession(SampleSession.Create());
        RenderWindow(this, "editor.png");
        Check(File.Exists(Path.Combine(RepositoryPaths.FindRoot(), "local", "validation", "editor.png")), "The real WPF visual rendered to local/validation/editor.png.");
        checks.Add("LIMIT: Offscreen in-process host smoke only; physical desktop focus, game alignment, global shortcut conflicts, DPI/multiple monitors and controller behavior are not hardware validated.");
        return string.Join(Environment.NewLine, checks);
    }

    private static void RenderWindow(Window window, string fileName)
    {
        window.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(window);
        var folder = Path.Combine(RepositoryPaths.FindRoot(), "local", "validation");
        Directory.CreateDirectory(folder);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(Path.Combine(folder, fileName));
        encoder.Save(output);
    }
}
