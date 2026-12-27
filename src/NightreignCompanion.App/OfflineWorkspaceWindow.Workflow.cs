using System.Collections.Immutable;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using NightreignCompanion.Core;

namespace NightreignCompanion.App;

internal sealed partial class OfflineWorkspaceWindow
{
    private DesktopShell? _desktop;
    private sealed record DesktopPreferences(bool Controller, string Toggle, string Edit);
    private static string DesktopPreferencesPath => Path.Combine(Path.GetDirectoryName(LocalSession)!, "workspace-desktop.json");
    internal static DesktopShellOptions SavedControls()
    {
        if (!File.Exists(DesktopPreferencesPath)) return new();
        if (new FileInfo(DesktopPreferencesPath).Length > 16_000) throw new ArgumentException("桌面设置过大。");
        var saved = JsonSerializer.Deserialize<DesktopPreferences>(File.ReadAllText(DesktopPreferencesPath)) ?? throw new ArgumentException("桌面设置为空。");
        var options = new DesktopShellOptions { EnableController = saved.Controller,
            ToggleShortcut = DesktopShortcut.Parse(saved.Toggle), EditShortcut = DesktopShortcut.Parse(saved.Edit) };
        options.Validate();
        return options;
    }

    private readonly TextBlock _desktopStatus = T("桌面控制尚未初始化", 12, Palette.Muted);
    private readonly TextBox _toggleKey = new() { Text = "Ctrl+Alt+N" }, _editKey = new() { Text = "Ctrl+Alt+E" };
    private readonly CheckBox _controllerEnabled = new() { Content = "观察 XInput 手柄的助手指令", Foreground = Palette.Text, Margin = new(0, 10, 0, 10) };
    private void InitializeDesktop()
    {
        Loaded += (_, _) =>
        {
            if (_desktop is not null) return;
            try
            {
                var options = new DesktopShellOptions(); string? warning = null;
                try
                {
                    options = SavedControls();
                    _controllerEnabled.IsChecked = options.EnableController;
                    _toggleKey.Text = options.ToggleShortcut.ToString();
                    _editKey.Text = options.EditShortcut.ToString();
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
                {
                    warning = "桌面设置无效，已恢复默认值。" + ex.Message;
                    options = new();
                    try { File.Copy(DesktopPreferencesPath, DesktopPreferencesPath + ".invalid-" + Guid.NewGuid().ToString("N"), false); } catch (Exception copy) when (copy is IOException or UnauthorizedAccessException) { }
                }
                _desktop = new(this, RecoverWorkspace, EditWorkspaceOrOverlay, HideWorkspace, options, ToggleWorkspaceOrOverlay);
                _desktop.StatusChanged += (_, _) => _desktopStatus.Text = _desktop.Status;
                _desktop.ConfirmRequested += (_, _) => { if (_tabs.SelectedIndex == 0) ApplySetup(); };
                _desktopStatus.Text = _desktop.Status + warning;
            }
            catch (InvalidOperationException ex) { _desktopStatus.Text = ex.Message + " 可继续使用任务栏和窗口按钮。"; }
        };
    }
    private UIElement BuildDesktopControls()
    {
        var panel = new StackPanel(); panel.Children.Add(T("桌面控制", 20)); panel.Children.Add(_desktopStatus);
        panel.Children.Add(T("显示/隐藏快捷键", 13)); panel.Children.Add(_toggleKey); panel.Children.Add(T("打开编辑快捷键", 13)); panel.Children.Add(_editKey); panel.Children.Add(_controllerEnabled);
        panel.Children.Add(T("开启后，Back+Start 按住 600 毫秒切换助手。只有助手编辑窗口在前台时，A 确认本局信息、B 返回。游戏也可能收到同一按键，请在安全时刻编辑。", 12, Palette.Muted));
        panel.Children.Add(B("应用桌面设置", () =>
        {
            try { _desktop?.ApplyOptions(new() { ToggleShortcut = DesktopShortcut.Parse(_toggleKey.Text), EditShortcut = DesktopShortcut.Parse(_editKey.Text), EnableController = _controllerEnabled.IsChecked == true }); ConfigureOverlayShortcuts(); SaveAtomic(DesktopPreferencesPath, JsonSerializer.Serialize(new DesktopPreferences(_controllerEnabled.IsChecked == true, _toggleKey.Text, _editKey.Text))); _desktopStatus.Text = _desktop?.Status ?? "桌面服务未启动，任务栏恢复仍可使用。"; }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { _desktopStatus.Text = ex.Message; }
        }));
        panel.Children.Add(B("隐藏到托盘", HideWorkspace)); return panel;
    }
    private void RecoverWorkspace() { Show(); if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal; Activate(); }
    private void EditWorkspaceOrOverlay() { if (_live is { IsGameOverlayMode: true }) _live.ShowOverlaySettings(); else { RecoverWorkspace(); _tabs.SelectedIndex = 0; _setup["level"].Focus(); } }
    private void ToggleWorkspaceOrOverlay() { if (_live is { IsGameOverlayMode: true }) _live.ToggleGameOverlay(); else if (IsVisible && WindowState != WindowState.Minimized) HideWorkspace(); else RecoverWorkspace(); }
    private void HideWorkspace() { if (_desktop is { HasTray: true } || _desktop is { ToggleRegistered: true }) Hide(); else WindowState = WindowState.Minimized; }
    private void DisposeDesktop() => _desktop?.Dispose();
    private void RenderDestinationFallback(RoutePlan plan)
    {
        if (!plan.Stops.IsEmpty) return;
        var advice = DestinationAdvisor.Plan(_session, (DestinationNeed)Math.Max(0, _need.SelectedIndex));
        if (advice.Primary is null) { _routes.Children.Add(T("暂无足够依据给出下一站。先确认当前位置、地点用途与战斗条件。", 15, Palette.Gold)); return; }
        _routes.Children.Add(T("下一处目的地 · 通路或耗时仍待确认", 20));
        _routes.Children.Add(C(T(advice.Primary.Name + "\n" + string.Join("\n", advice.Primary.Reasons), 15, Palette.Blue)));
        foreach (var alternative in advice.Alternatives) _routes.Children.Add(T("备选 · " + alternative.Name + "\n" + string.Join("\n", alternative.Reasons), 13, Palette.Muted));
        foreach (var gap in advice.Gaps.Distinct().Take(5)) _routes.Children.Add(T(gap, 12, Palette.Gold));
    }
    private void Progress(string action)
    {
        if (_locations.SelectedItem is not MapNode node) { _status.Text = "先选择实际地点。"; return; }
        if (action == "current" && node.SourceIds.Any(id => _session.Sources[id].ConfirmationStatus == "unconfirmed"))
        {
            var form = new WorkspaceForm(this, "确认实际当前位置"); form.Field("name", "当前位置名称"); form.Field("basis", "位置依据");
            form.OnConfirm = () =>
            {
                if (form.Value("name").Length == 0) throw new ArgumentException("请填写实际位置名称。");
                var source = WithConfirmedSource(_session); var id = NewEvidenceSource(ref source, form.Value("basis"), "实际当前位置");
                source = source with { Nodes = [.. source.Nodes.Select(n => n.Id == node.Id ? n with { Name = form.Value("name"), SourceIds = [id] } : n)], CurrentNodeId = node.Id };
                ValidateOrThrow(source); Change(source, "当前位置已由你明确确认，下一站已重算。");
            }; form.ShowDialog(); return;
        }
        var result = action switch
        {
            "current" => _controller.MarkCurrent(node.Id, _controller.Revision),
            "complete" => _controller.Complete(node.Id, _controller.Revision),
            "skip" => _controller.Skip(node.Id, _controller.Revision),
            _ => _controller.Restore(node.Id, _controller.Revision)
        };
        FinishChange(result, action == "complete" ? "已标记完成。没有自动增加等级、武器或未知奖励。" : "地点状态已更新，下一站已重算。");
    }
    private void ConfirmAcquisition(string candidateId)
    {
        var candidate = _session.OrbCandidates.FirstOrDefault(i => i.Id == candidateId); if (candidate is null) return;
        var revision = _controller.Revision; var origin = candidate.Origin ?? _candidateContext.SelectedIndex switch { 1 => CandidateOrigin.Ground, 2 => CandidateOrigin.Shop, 3 => CandidateOrigin.Orb, _ => CandidateOrigin.Manual };
        var form = new WorkspaceForm(this, "确认已获得 · " + candidate.Name);
        form.Note("这是你对已发生的获得操作的确认。助手不会替你购买、拾取或丢弃游戏物品。设置为主手或副手时，旧手持武器转为携带；容量不足时须明确选择实际放弃的一件。");
        form.Choice("position", "确认实际位置", ["携带", "主手", "副手"]);
        form.Choice("origin", "实际获得来源（已知来源不得更改）", ["人工录入", "球体", "地面拾取", "商店"], (int)origin);
        var discards = new[] { "没有丢弃物品" }.Concat(_session.Inventory.Select(i => i.Name + " · " + i.Id)).ToArray(); form.Choice("discard", "实际丢弃的物品", discards);
        form.Check("obtained", "我已在游戏中获得这件物品");
        form.Check("purchased", "若来自商店，我已确认购买成功"); form.Field("price", "商店实际售价（可不填）"); form.Field("currency", "购买前可用卢恩（可不填）");
        form.OnConfirm = () =>
        {
            if (!form.Checked("obtained")) throw new ArgumentException("请明确确认物品已实际获得。");
            origin = (CandidateOrigin)form.Index("origin");
            if (candidate.Origin is { } known && known != origin) throw new ArgumentException("来源与原候选记录不符，请回到候选界面核对实际物品。");
            decimal? Amount(string key) { var value = OptionalNumber(form.Value(key)); if (value > 1_000_000_000_000) throw new ArgumentException("售价与货币数值过大，请核对实际数值。"); return value.HasValue ? (decimal)value.Value : null; }
            if (_controller.Revision != revision) throw new InvalidOperationException("会话已变化，请重新打开确认。");
            var source = WithConfirmedSource(_session); var sourceId = NewEvidenceSource(ref source, "玩家在获取确认框输入；实际来源 " + origin, "实际获得与价格确认"); source = source with { OrbCandidates = [.. source.OrbCandidates.Select(i => i.Id == candidateId ? i with { Origin = origin } : i)] };
            var acquisition = new AcquisitionContext { Origin = origin, AcquisitionConfirmed = true, PurchaseConfirmed = origin == CandidateOrigin.Shop && form.Checked("purchased"), Price = origin == CandidateOrigin.Shop ? Amount("price") : null, AvailableCurrency = origin == CandidateOrigin.Shop ? Amount("currency") : null, FinancialSourceIds = [sourceId] };
            // Stage provenance and acquisition together; a failed command cannot partially change the live session.
            var staged = new SessionController(source);
            var result = staged.Acquire(candidateId, form.Index("position") switch { 1 => EquipmentPosition.MainHand, 2 => EquipmentPosition.OffHand, _ => EquipmentPosition.Carried }, form.Index("discard") > 0 ? _session.Inventory[form.Index("discard") - 1].Id : null, staged.Revision, acquisition);
            if (!result.Applied) throw new InvalidOperationException(string.Join("；", result.Errors));
            Change(result.Document, "已按你的确认记录这件实体、实际位置与丢弃项，旧候选建议已清除。");
        }; form.ShowDialog();
    }
}
