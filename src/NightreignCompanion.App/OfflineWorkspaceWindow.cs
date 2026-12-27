using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using NightreignCompanion.Core;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

/// <summary>Offline authoring uses confirmed manual inputs; static catalogs never grant ownership.</summary>
internal sealed partial class OfflineWorkspaceWindow : Window
{
    private SessionDocument _session = SampleSession.CreateManualTemplate();
    private long _revision = 1;
    private SessionController _controller = null!;
    private readonly string _sessionId = Guid.NewGuid().ToString("N");
    private ItemCatalog _catalog = ItemCatalog.Empty;
    private readonly TabControl _tabs = new();
    private readonly TextBlock _source = T("", 13, Palette.Gold), _status = T("新建空白局。先确认本局信息，再添加实际看见的地点与装备。", 13, Palette.Gold);
    private readonly StackPanel _routes = new(), _inventory = new(), _candidates = new(), _readiness = new();
    private readonly MapDiagram _diagram = new() { MinHeight = 270 };
    private readonly ComboBox _locations = new() { DisplayMemberPath = "Name" };
    private readonly ComboBox _character = new(), _objective = new(), _candidateContext = new(), _need = new();
    private readonly Dictionary<string, TextBox> _setup = [];
    private LivePilotWindow? _live;
    internal bool CanRecoverOverlaySettings => _desktop is { HasTray: true } || _desktop is { EditRegistered: true };
    private bool _loading;
    private static string LocalSession => Path.Combine(RepositoryPaths.FindRoot(), "local", "settings", "workspace-session.json");
    private string InputSourceId => _session.SourceMode == "synthetic" ? _session.Sources.First().Key : "workspace-confirmed";

    internal OfflineWorkspaceWindow()
    {
        Title = "NightreignCompanion · 新手征战助手"; Width = 1460; Height = 950; MinWidth = 1100; MinHeight = 720;
        Background = Palette.Background; Foreground = Palette.Text; FontFamily = new("Microsoft YaHei UI"); WindowStartupLocation = WindowStartupLocation.CenterScreen;
        LoadLabelCatalog();
        Content = BuildWorkspace();
        RestoreLocalSession();
        _controller = new(_session);
        RestoreBuildContext();
        RefreshAll();
        InitializeDesktop();
        Closed += (_, _) => { DisposeDesktop(); _live?.Close(); };
    }

    private UIElement BuildWorkspace()
    {
        var root = new Grid { Margin = new Thickness(24) };
        root.RowDefinitions.Add(new() { Height = GridLength.Auto }); root.RowDefinitions.Add(new()); root.RowDefinitions.Add(new() { Height = GridLength.Auto });
        var head = new DockPanel();
        var actions = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        actions.Children.Add(B("流派与遗物", () => { OpenLive(); _live!.OpenBuildDesk(); }));
        actions.Children.Add(B("新建空白局", () => ResetSession(SampleSession.CreateManualTemplate())));
        actions.Children.Add(B("体验合成演示", () => ResetSession(SampleSession.Create())));
        actions.Children.Add(B("打开会话", ImportSession)); actions.Children.Add(B("保存会话", ExportSession));
        var play = B("叠加到游戏", async () => await EnterAttachedGame()); play.Background = Palette.Blue; play.Foreground = Palette.Background; actions.Children.Add(play);
        actions.Children.Add(B("设置与校准", OpenLive)); DockPanel.SetDock(actions, Dock.Right); head.Children.Add(actions);
        var title = new StackPanel(); title.Children.Add(T("新手征战助手", 27)); title.Children.Add(_source); head.Children.Add(title); root.Children.Add(head);
        AddTab("路线与本局", BuildRouteTab()); AddTab("背包与选择", BuildEquipmentTab()); AddTab("配置与攻略", BuildKnowledgeTab()); AddTab("准备实测", BuildReadinessTab());
        _tabs.Margin = new(0, 16, 0, 14); Grid.SetRow(_tabs, 1); root.Children.Add(_tabs);
        Grid.SetRow(_status, 2); root.Children.Add(_status); return root;
    }
    private UIElement BuildRouteTab()
    {
        var grid = Columns(300, 0);
        var setup = new StackPanel { Margin = new(0, 0, 18, 0) };
        setup.Children.Add(T("本局信息", 20)); setup.Children.Add(T("只填写已知内容。留空保留未知；规划分是你确认的优先级。", 12, Palette.Muted));
        setup.Children.Add(T("角色", 13)); _character.ItemsSource = new[] { "未选择", "追踪者", "守护者", "铁眼", "女爵", "无赖", "复仇者", "隐士", "执行者" }; setup.Children.Add(_character);
        foreach (var (key, label) in new[] { ("map", "地图标识"), ("day", "天数"), ("level", "等级"), ("upgrade", "武器强化"), ("flasks", "圣杯瓶数量"), ("burden", "已确认的可接受战斗负担"), ("target", "Boss 对策标签，如 holy"), ("family", "偏好武器标签，如 greatsword"), ("budget", "剩余时间（秒）"), ("reserve", "安全预留（秒）"), ("capacity", "实际背包容量") })
        { setup.Children.Add(T(label, 12, Palette.Muted)); var box = new TextBox(); _setup.Add(key, box); setup.Children.Add(box); }
        setup.Children.Add(T("路线目标", 13)); _objective.ItemsSource = new[] { "总价值", "Boss 对策", "偏好武器" }; setup.Children.Add(_objective);
        setup.Children.Add(T("眼下最缺", 13)); _need.ItemsSource = new[] { "按总体目标", "回复与补给", "强化机会", "Boss 对策", "想玩的武器" }; _need.SelectedIndex = 0; _need.SelectionChanged += (_, _) => { if (!_loading) RenderRoutes(); }; setup.Children.Add(_need);
        setup.Children.Add(B("确认本局信息并重算", ApplySetup));
        grid.Children.Add(S(setup));
        var right = new Grid(); right.RowDefinitions.Add(new() { Height = GridLength.Auto }); right.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) }); right.RowDefinitions.Add(new() { Height = new GridLength(1, GridUnitType.Star) });
        var actions = new WrapPanel(); actions.Children.Add(B("添加地点", AddDestination)); actions.Children.Add(B("添加已确认连接", AddConnection)); _locations.MinWidth = 220; actions.Children.Add(_locations);
        actions.Children.Add(B("我已到达", () => Progress("current"))); actions.Children.Add(B("已清理/互动完成", () => Progress("complete"))); actions.Children.Add(B("跳过", () => Progress("skip"))); actions.Children.Add(B("恢复候选", () => Progress("restore")));
        right.Children.Add(actions); Grid.SetRow(_diagram, 1); right.Children.Add(_diagram); var routeScroll = S(_routes); Grid.SetRow(routeScroll, 2); right.Children.Add(routeScroll);
        Grid.SetColumn(right, 1); grid.Children.Add(right); return grid;
    }
    private UIElement BuildEquipmentTab()
    {
        var root = new Grid(); root.RowDefinitions.Add(new() { Height = GridLength.Auto }); root.RowDefinitions.Add(new());
        var controls = new WrapPanel(); controls.Children.Add(B("添加实际背包武器", () => AddItem(false))); controls.Children.Add(B("添加实际候选武器", () => AddItem(true))); controls.Children.Add(B("读取已确认的实机背包", ImportLiveInventory)); controls.Children.Add(B("遗物与配装条件", EditBuildContext));
        controls.Children.Add(T("当前选择来自", 13)); _candidateContext.ItemsSource = new[] { "来源待确认", "地面拾取", "商店", "球体" }; _candidateContext.SelectedIndex = 0; controls.Children.Add(_candidateContext);
        _candidateContext.SelectionChanged += (_, _) => { if (!_loading) RenderEquipment(); };
        controls.Children.Add(B("清空候选", () => Change(_session with { OrbCandidates = [] }, "已清空这次待选物品。"))); root.Children.Add(controls);
        var columns = Columns(420, 0); columns.Children.Add(S(_inventory)); var candidates = S(_candidates); Grid.SetColumn(candidates, 1); columns.Children.Add(candidates); Grid.SetRow(columns, 1); root.Children.Add(columns); return root;
    }
    private UIElement BuildReadinessTab()
    {
        var root = new StackPanel(); root.Children.Add(_readiness);
        root.Children.Add(T("开始验收时", 20)); root.Children.Add(T("启动游戏后点击“叠加到游戏”，日常建议直接显示在游戏上。需要校准或修正识别时按设置快捷键。先检查地图关开与路线，再检查背包和一次实际选择。", 15));
        root.Children.Add(B("打开实机观察与校准", OpenLive)); root.Children.Add(B("运行离线演示工作台", () => new MainWindow(false) { Owner = this }.Show()));
        root.Children.Add(T("闪避提示", 20)); root.Children.Add(T("调度器支持取消、去重、时效与设备校准检查。目前没有通过逐招实战验证的配置，实战声音保持关闭。解包动画事件不提供安全闪避时刻。", 14, Palette.Gold));
        root.Children.Add(B("打开地图推演",()=>new ExpeditionLabWindow {Owner=this}.ShowDialog()));
        root.Children.Add(B("打开闪避节奏练习",()=>new FramePracticeWindow {Owner=this}.ShowDialog()));
        root.Children.Add(BuildDesktopControls()); return S(root);
    }
    private void AddTab(string title, UIElement content) => _tabs.Items.Add(new TabItem { Header = title, Content = content, Foreground = Palette.Text, Padding = new Thickness(16, 8, 16, 8) });
    private void ResetSession(SessionDocument session)
    {
        Change(session, session.SourceMode == "synthetic" ? "已进入合成演示。数值、门槛和坐标均为测试构造。" : "已新建空白局。旧地点、背包、候选和实机校准已清除。", true);
    }
    private void Change(SessionDocument session, string message, bool reset = false)
    {
        var errors = SessionImporter.Validate(session);
        if (!errors.IsEmpty) { _status.Text = "输入未应用。" + string.Join("；", errors.Take(4)); return; }
        var result = reset ? _controller.StartNew(session) : _controller.ReplaceDocument(session, _controller.Revision);
        if (!result.Applied) { _status.Text = string.Join("；", result.Errors); return; }
        FinishChange(result, message, reset);
    }
    private void FinishChange(SessionChangeResult result, string message, bool reset = false)
    {
        if (!result.Applied) { _status.Text = string.Join("；", result.Errors); return; }
        _session = result.Document; _revision = result.Revision; _live?.ApplyWorkspaceContext(_session, reset); RefreshAll();
        try { SaveAtomic(LocalSession, SessionImporter.Serialize(_session)); SaveBuildContext(); _status.Text = message; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _status.Text = message + " 本地保存失败，当前会话仍在内存中。" + ex.Message; }
    }
    private SessionDocument WithConfirmedSource(SessionDocument session)
    {
        if (session.SourceMode == "synthetic") return session;
        return session with { Sources = session.Sources.SetItem("workspace-confirmed", new()
        {
            Title = "玩家在离线工作台明确录入", Kind = "manual", Location = "local/settings/workspace-session.json", Locator = "workspace manual confirmation",
            ObservedAt = DateTimeOffset.UtcNow.ToString("O"), Confidence = "unknown", ConfirmationStatus = "manual-confirmed",
            NoviceApplicability = "仅适用于本次手动确认；规划优先级不是游戏奖励、胜率或最终伤害。"
        }) };
    }
    private void ApplySetup()
    {
        try
        {
            var source = WithConfirmedSource(_session); var day = RequiredInt(_setup["day"].Text, 1, 99); var map = _setup["map"].Text.Trim();
            var changedMap = day != _session.Day || map != _session.MapId;
            var next = source with
            {
                MapId = map, Day = day, Player = new() { Level = OptionalInt(_setup["level"].Text), Upgrade = OptionalInt(_setup["upgrade"].Text), Flasks = OptionalInt(_setup["flasks"].Text), MaxNoviceBurden = OptionalNumber(_setup["burden"].Text) },
                Intent = new() { CharacterId = _character.SelectedItem as string ?? "未选择", TargetTag = _setup["target"].Text.Trim(), PreferredWeaponFamily = _setup["family"].Text.Trim(), Objective = (PlanningObjective)Math.Max(0, _objective.SelectedIndex) },
                TimeBudgetSeconds = OptionalNumber(_setup["budget"].Text), ReserveSeconds = OptionalNumber(_setup["reserve"].Text), InventoryCapacity = OptionalInt(_setup["capacity"].Text), InventoryCapacitySourceIds = string.IsNullOrWhiteSpace(_setup["capacity"].Text) ? [] : [InputSourceId]
            };
            if (changedMap)
            {
                var id = "current-" + Guid.NewGuid().ToString("N")[..8];
                next = next with { CurrentNodeId = id, Nodes = [new() { Id = id, Name = "当前位置待确认", Day = day, IsRewardStop = false, SourceIds = [_session.SourceMode == "synthetic" ? InputSourceId : "manual-input"] }], Edges = [], CompletedNodeIds = [], SkippedNodeIds = [] };
                if (!next.Sources.ContainsKey("manual-input") && next.SourceMode == "manual") next = next with { Sources = next.Sources.Add("manual-input", SampleSession.CreateManualTemplate().Sources["manual-input"]) };
            }
            Change(next, changedMap ? "地图或天数已改变，旧地点连接与完成记录已清除。请重新确认位置。" : "已应用本局信息，路线与装备建议已重算。");
        }
        catch (ArgumentException ex) { _status.Text = ex.Message; }
    }
    private void RefreshAll()
    {
        _loading = true;
        _source.Text = (_session.SourceMode == "synthetic" ? "合成演示 · 所有数值与坐标均为测试构造" : "人工确认会话 · 解包配置与实际观察分别保留") + $"  ·  修订 {_revision}";
        if (!_character.Items.Cast<string>().Contains(_session.Intent.CharacterId, StringComparer.Ordinal)) _character.ItemsSource = new[] { _session.Intent.CharacterId, "未选择", "追踪者", "守护者", "铁眼", "女爵", "无赖", "复仇者", "隐士", "执行者" }.Distinct().ToArray();
        _character.SelectedItem = _session.Intent.CharacterId;
        _setup["map"].Text = _session.MapId; _setup["day"].Text = _session.Day.ToString(CultureInfo.InvariantCulture);
        _setup["level"].Text = N(_session.Player.Level); _setup["upgrade"].Text = N(_session.Player.Upgrade); _setup["flasks"].Text = N(_session.Player.Flasks); _setup["burden"].Text = N(_session.Player.MaxNoviceBurden);
        _setup["target"].Text = _session.Intent.TargetTag; _setup["family"].Text = _session.Intent.PreferredWeaponFamily; _setup["budget"].Text = N(_session.TimeBudgetSeconds); _setup["reserve"].Text = N(_session.ReserveSeconds); _setup["capacity"].Text = N(_session.InventoryCapacity); _objective.SelectedIndex = (int)_session.Intent.Objective;
        var selected = (_locations.SelectedItem as MapNode)?.Id; _locations.ItemsSource = _session.Nodes.Where(n => n.Day == _session.Day).ToArray(); _locations.SelectedItem = _session.Nodes.FirstOrDefault(n => n.Id == selected) ?? _session.Nodes.FirstOrDefault(n => n.Id == _session.CurrentNodeId);
        RenderRoutes(); RenderEquipment(); RenderReadiness(); _loading = false;
    }
    private void RenderRoutes()
    {
        var destination = DestinationAdvisor.Plan(_session, (DestinationNeed)Math.Max(0, _need.SelectedIndex));
        var plan = _need.SelectedIndex > 0 ? destination.Route : RoutePlanner.Plan(_session); _diagram.Update(_session, plan); _routes.Children.Clear();
        var current = _session.Nodes.FirstOrDefault(n => n.Id == _session.CurrentNodeId);
        _routes.Children.Add(T("当前位置 · " + current?.Name, 17));
        if (plan.Stops.Length > 0)
        {
            _routes.Children.Add(T("建议顺序 · 最多三站", 20));
            foreach (var stop in plan.Stops) _routes.Children.Add(C(T($"{stop.Name}  ·  预计 {stop.ArrivalSeconds:0} 秒\n{string.Join("\n", stop.Reasons)}", 14)));
        }
        RenderDestinationFallback(plan);
        foreach (var gap in plan.Gaps.Distinct().Take(10)) _routes.Children.Add(T(gap, 12, Palette.Gold));
        var exclusions = new StackPanel(); foreach (var alternative in plan.Alternatives) exclusions.Children.Add(T(alternative.Name + " · " + alternative.Reason, 12, Palette.Muted));
        _routes.Children.Add(new Expander { Header = "暂缓地点与依据", Content = exclusions, Foreground = Palette.Muted });
    }
    private void RenderEquipment()
    {
        _inventory.Children.Clear(); _inventory.Children.Add(T($"实际背包 · {_session.Inventory.Length} / {N(_session.InventoryCapacity, "容量未知")}", 20));
        _inventory.Children.Add(T("同名武器按独立实体记录。静态词条池不会自动计入。", 12, Palette.Muted));
        foreach (var item in _session.Inventory)
        {
            var panel = new StackPanel(); panel.Children.Add(T(item.Name + " · " + PositionName(item.Position), 17)); panel.Children.Add(T(item.WeaponFamily + " · 实例 " + item.Id, 11, Palette.Muted));
            foreach (var effect in item.Effects) panel.Children.Add(T(effect.Name + " · " + ScopeName(effect.Scope) + " / " + ConditionName(effect.Condition) + " / " + StackingName(effect.Stacking), 12, Palette.Gold));
            var actions = new WrapPanel(); actions.Children.Add(B("主手", () => SetPosition(item.Id, EquipmentPosition.MainHand))); actions.Children.Add(B("副手", () => SetPosition(item.Id, EquipmentPosition.OffHand))); actions.Children.Add(B("携带", () => SetPosition(item.Id, EquipmentPosition.Carried)));
            actions.Children.Add(B("词条与条件", () => EditEffects(item.Id))); actions.Children.Add(B("移除记录", () => Change(_session with { Inventory = [.. _session.Inventory.Where(i => i.Id != item.Id)] }, "已移除物品记录，相关建议已失效。"))); panel.Children.Add(actions); _inventory.Children.Add(C(panel));
        }
        _candidates.Children.Clear(); _candidates.Children.Add(T("本次候选与打法", 20));
        _candidates.Children.Add(T(_candidateContext.SelectedIndex == 2 ? "商店候选只比较装备适性。售价与当前卢恩未确认时，不作购买判断。" : "查看候选不代表已获得。只有明确确认后才计入背包。", 12, Palette.Gold));
        var advice = EquipmentAdvisor.Evaluate(_session);
        var build = _controller?.GetBuildAdvice().Value;
        foreach (var item in _session.OrbCandidates)
        {
            var comparison = advice.Candidates.FirstOrDefault(c => c.ItemId == item.Id); var panel = new StackPanel(); panel.Children.Add(T(item.Name, 18));
            if (comparison is not null)
            {
                panel.Children.Add(T(comparison.Decision switch { AdviceDecision.Replace => "建议替换主手", AdviceDecision.Keep => "保留当前主手", _ => "换装结论待确认" }, 15, Palette.Blue));
                foreach (var reason in comparison.Reasons.Take(2)) panel.Children.Add(T(reason, 12, Palette.Muted));
                if (!string.IsNullOrWhiteSpace(comparison.Tactic)) panel.Children.Add(T(comparison.Tactic, 13, Palette.Blue));
                var gaps = new StackPanel(); foreach (var gap in comparison.Gaps) gaps.Children.Add(T(gap, 12, Palette.Gold)); panel.Children.Add(new Expander { Header = "待确认条件", Content = gaps, Foreground = Palette.Muted });
            }
            panel.Children.Add(T(ComposeManualDirection(item), 13));
            if (build is not null)
            {
                var options = new StackPanel();
                foreach (var suggestion in build.Suggestions.Where(s => s.CandidateId == item.Id))
                {
                    options.Children.Add(T(suggestion.Action switch { BuildAction.UseAsMain => "可作为主手", BuildAction.UseAsOffHand => "可作为副手", BuildAction.KeepForEffect => "可保留发挥词条", BuildAction.OfferToTeammate => "可供已确认的队友使用", BuildAction.KeepCurrent => "保留当前方案", _ => "完整配装判断待确认" }, 13, Palette.Blue));
                    foreach (var reason in suggestion.Reasons.Take(2)) options.Children.Add(T(reason, 12, Palette.Muted));
                    foreach (var gap in suggestion.Gaps.Take(4)) options.Children.Add(T(gap, 12, Palette.Gold));
                }
                foreach (var gap in build.Gaps.Take(3)) options.Children.Add(T(gap, 12, Palette.Gold));
                panel.Children.Add(new Expander { Header = "主副手、遗物、携带与队友条件", Content = options, Foreground = Palette.Muted });
            }
            var buttons = new WrapPanel(); buttons.Children.Add(B("词条与条件", () => EditEffects(item.Id))); buttons.Children.Add(B("已获得，记录到背包", () => ConfirmAcquisition(item.Id))); buttons.Children.Add(B("移除候选", () => Change(_session with { OrbCandidates = [.. _session.OrbCandidates.Where(i => i.Id != item.Id)] }, "已移除候选。"))); panel.Children.Add(buttons); _candidates.Children.Add(C(panel));
        }
        if (_session.OrbCandidates.IsEmpty) _candidates.Children.Add(T("添加实际看见的地面、商店或球体武器后开始比较。", 14, Palette.Muted));
    }
    private void RenderReadiness()
    {
        _readiness.Children.Clear(); _readiness.Children.Add(T("离线功能与实测准备", 23));
        foreach (var text in new[] { "可使用 · 本局信息、地点与连接录入、三站路线、完成/跳过后重算、未知耗时的目的地建议", "可使用 · 实际背包与候选、词条生效条件、换装与丢弃确认、角色/偏好打法、会话保存与恢复", $"当前会话 · {_session.Nodes.Length} 个地点，{_session.Inventory.Length} 件实际装备，{_session.OrbCandidates.Length} 件候选；修订 {_revision}", "实机待验 · 新画面识别率、地图平移缩放、完整背包与真实球体变化、焦点/DPI、多屏、真实手柄与性能", "既有实机证据 · 三点地图连线经玩家确认；追踪者初始大剑单件识别与战果识别通过。地面武器名称和商店/球体仍未通过。" }) _readiness.Children.Add(T(text, 14));
        AppendDataReadiness(_readiness);
    }
    private void SetPosition(string id, EquipmentPosition position)
    {
        Change(_session with { Inventory = [.. _session.Inventory.Select(item => item.Id == id ? item with { Position = position } : item.Position == position && position is EquipmentPosition.MainHand or EquipmentPosition.OffHand ? item with { Position = EquipmentPosition.Carried } : item)] }, "已确认实际持有位置，旧建议已重算。");
    }
    private string ComposeManualDirection(EquipmentItem item)
    {
        var target = new CaptureIdentity("manual-workspace-" + _sessionId, "人工确认工作台", 0, 1, 1);
        ObservedWeapon Weapon(EquipmentItem i) => new() { CatalogId = i.Id, DisplayName = i.Name, WeaponFamily = i.WeaponFamily, AliasVerified = i.Confirmed, Target = target, Fingerprint = i.Id, PossibleCatalogIds = [i.Id], VisibleAffixes = [.. i.Effects.Where(e => e.Confirmed).Select(e => new ObservedAffix(e.Id, e.Name, new(e.Name, NormalizedRect.FullFrame, null)))] };
        return "人工确认输入的打法方向\n" + LiveAdviceComposer.Compose(Weapon(item), _session.Intent.CharacterId, _session.Inventory.Select(i => new LiveOwned(Weapon(i), PositionName(i.Position), i.Id)).ToArray(), _session.Intent.PreferredWeaponFamily);
    }
    private void OpenLive()
    {
        EnsureLive(); _live!.ApplyWorkspaceContext(_session, false); _live.ShowOverlaySettings();
    }
    private void EnsureLive()
    {
        if (_live is not null) { ConfigureOverlayShortcuts(); return; }
        _live = new LivePilotWindow { Owner = this }; _live.Closed += (_, _) => _live = null;
        ConfigureOverlayShortcuts();
        _live.EnteredGameOverlay += (_, _) => HideWorkspace();
    }
    private async Task EnterAttachedGame()
    {
        EnsureLive(); _live!.ApplyWorkspaceContext(_session, false);
        ConfigureOverlayShortcuts();
        await _live.EnterGameOverlayAsync(CanRecoverOverlaySettings, selectGameOnly: true);
    }
    internal async Task StartInGameOverlayAsync()
    {
        await EnterAttachedGame();
        if (_live is not { IsGameOverlayMode: true }) { RecoverWorkspace(); _status.Text = "尚未进入叠加。请启动游戏，或在“设置与校准”中明确选择窗口后重试。"; }
    }
    private void ConfigureOverlayShortcuts() => _live?.SetOverlayShortcuts(_toggleKey.Text, _editKey.Text, _desktop?.ToggleRegistered == true, _desktop?.EditRegistered == true, _desktop?.HasTray == true);
    private void ImportSession()
    {
        var dialog = new OpenFileDialog { Filter = "完整会话或旧格式 JSON|*.json" }; if (dialog.ShowDialog(this) != true) return;
        try
        {
            if (new FileInfo(dialog.FileName).Length > 2_097_152) throw new IOException("会话超过 2 MiB。");
            var loaded = LoadWorkspaceArchive(File.ReadAllText(dialog.FileName));
            var staged = new SessionController(loaded.Session); var result = staged.SetBuildContext(loaded.Context, staged.Revision);
            if (!result.Applied) { _status.Text = string.Join("；", result.Errors); return; }
            _controller = staged; FinishChange(result, loaded.Legacy ? "已导入旧格式会话。该文件没有遗物与队友上下文，请另行核对。" : "已导入完整会话，遗物、配装规则、队友与来源均已保留。", true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException) { _status.Text = "会话未导入，原会话保留。" + ex.Message; }
    }
    private void ExportSession()
    {
        var dialog = new SaveFileDialog { Filter = "完整会话 JSON|*.workspace.json", FileName = "nightreign-session.workspace.json", InitialDirectory = Path.GetDirectoryName(LocalSession) };
        if (dialog.ShowDialog(this) != true) return;
        try { SaveAtomic(dialog.FileName, SerializeWorkspaceArchive(_session, _controller.BuildContext)); _status.Text = "已保存完整会话。遗物、配装规则、队友、来源与未知值均已保留。"; } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _status.Text = ex.Message; }
    }
    private void RestoreLocalSession()
    {
        try
        {
            if (!File.Exists(LocalSession)) return;
            if (new FileInfo(LocalSession).Length > 1_048_576) throw new IOException("保存的会话超过 1 MiB。");
            var loaded = SessionImporter.Load(File.ReadAllText(LocalSession));
            if (!loaded.IsValid) throw new IOException(string.Join("；", loaded.Errors.Take(3)));
            if (loaded.Session!.SourceMode == "synthetic") { _status.Text = "上次保存的是合成演示，已从空白局开始。点击“体验合成演示”可重新查看。"; return; }
            _session = loaded.Session; _status.Text = "已恢复上次本地会话。它仍是手动记录，请在进入新局时新建空白局。";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            try { if (File.Exists(LocalSession)) File.Copy(LocalSession, LocalSession + ".invalid-" + Guid.NewGuid().ToString("N"), false); } catch (IOException) { }
            _status.Text = "上次会话未载入，已保留原文件并使用空白局。" + ex.Message;
        }
    }
    internal static void SaveAtomic(string path, string value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!); var temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
        try { File.WriteAllText(temporary, value); File.Move(temporary, path, true); } finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    private void LoadLabelCatalog()
    {
        try { var path = Path.Combine(RepositoryPaths.FindRoot(), "local", "knowledge", "live-item-catalog.json"); if (!File.Exists(path) || new FileInfo(path).Length > 16_000_000) return; var result = ItemCatalog.Load(File.ReadAllText(path)); if (result.IsValid) _catalog = result.Catalog!; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { _status.Text = "物品名称目录未加载。" + ex.Message; }
    }
    private static TextBlock T(string value, double size = 14, Brush? color = null) => new() { Text = value, FontSize = size, Foreground = color ?? Palette.Text, TextWrapping = TextWrapping.Wrap, Margin = new(0, 5, 0, 8) };
    private static Button B(string text, Action action) { var button = new Button { Content = text }; button.Click += (_, _) => action(); return button; }
    private static Border C(UIElement content) => new() { Child = content, Background = Palette.Panel, BorderBrush = Palette.Line, BorderThickness = new Thickness(1), CornerRadius = new(8), Padding = new(14), Margin = new(0, 5, 12, 9) };
    private static ScrollViewer S(UIElement content) => new() { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    private static Grid Columns(double left, double right) { var grid = new Grid(); grid.ColumnDefinitions.Add(left > 0 ? new() { Width = new GridLength(left) } : new()); grid.ColumnDefinitions.Add(right > 0 ? new() { Width = new GridLength(right) } : new()); return grid; }
    private static string N<T>(T? value, string unknown = "") where T : struct, IFormattable => value?.ToString(null, CultureInfo.InvariantCulture) ?? unknown;
    private static double? OptionalNumber(string text) { if (string.IsNullOrWhiteSpace(text)) return null; if (!double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || !double.IsFinite(value) || value < 0) throw new ArgumentException("请填写非负数字，未知内容留空。"); return value; }
    private static int? OptionalInt(string text) { if (string.IsNullOrWhiteSpace(text)) return null; return RequiredInt(text, 0, 100_000); }
    private static int RequiredInt(string text, int min, int max) { if (!int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) || value < min || value > max) throw new ArgumentException($"请填写 {min}–{max} 之间的整数。"); return value; }
    private static string PositionName(EquipmentPosition position) => position switch { EquipmentPosition.MainHand => "主手", EquipmentPosition.OffHand => "副手", EquipmentPosition.Equipped => "装备", EquipmentPosition.Carried => "携带", _ => "候选" };
    private static string ScopeName(ActivationScope value) => value switch { ActivationScope.InHand => "手持生效", ActivationScope.Equipped => "装备生效", ActivationScope.Carried => "携带生效", _ => "生效位置未知" };
    private static string ConditionName(ConditionState value) => value switch { ConditionState.Satisfied => "条件已满足", ConditionState.NotSatisfied => "条件未满足", _ => "触发条件未知" };
    private static string StackingName(StackingMode value) => value switch { StackingMode.Additive => "可相加", StackingMode.Unique => "同组取一", _ => "叠加未知" };
}
