using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Input;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private readonly UIElement _advanced;
    private ExpeditionBoard? _board;
    private bool _linking;
    private bool CanRecord => _connected && !_runEndObserved && _capture.IsRunning &&
        _preparation is not (Preparation.Title or Preparation.Roundtable or Preparation.Facilities or Preparation.Departure or Preparation.SystemNotice) &&
        _update.RawScene != VisionScene.Relics && _update.StableScene != VisionScene.Relics &&
        _boundTarget is not null && _boundTarget == _capture.CurrentTarget && _update is { Accepted: true, StableScene: not VisionScene.Results, RawScene: not VisionScene.Results };

    internal async Task StartPlayAsync()
    {
        if (PreparePlayShell()) await EnterPlayAsync();
    }

    private bool PreparePlayShell()
    {
        DesktopShellOptions options = new();
        try { options = OfflineWorkspaceWindow.SavedControls(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException)
        { _status.Text = "快捷键设置无法载入，使用默认值。"; }
        try { EnableDesktopShell(options); }
        catch (InvalidOperationException ex) { _status.Text = ex.Message; ShowOverlaySettings(); return false; }
        return true;
    }

    private async Task EnterPlayAsync()
    {
        if (_linking || _closed) return;
        _linking = true;
        try
        {
            var recovery = _desktopShell is { HasTray: true } or { EditRegistered: true };
            await EnterGameOverlayAsync(recovery, selectGameOnly: true);
        }
        finally { _linking = false; RefreshExpedition(); }
    }

    private void InitializePlaySurface()
    {
        Width = Math.Min(1280, SystemParameters.WorkArea.Width);
        Height = Math.Min(876, SystemParameters.WorkArea.Height);
        MinWidth = 990;
        MinHeight = 620;
        _board = new ExpeditionBoard(this);
        PreviewKeyDown += async (_, e) =>
        {
            if (Content != _board || !IsActive || e.IsRepeat || Keyboard.Modifiers != ModifierKeys.Control) return;
            if (e.Key == Key.B) { e.Handled = true; OpenBuildDesk(); }
            else if (e.Key == Key.Return) { e.Handled = true; await EnterPlayAsync(); }
        };
        var advanced = new DockPanel();
        var back = Button("←  回到本局", ShowPlaySurface);
        back.HorizontalAlignment = HorizontalAlignment.Left;
        back.Margin = new(22, 12, 0, 0);
        DockPanel.SetDock(back, Dock.Top);
        advanced.Children.Add(back);
        advanced.Children.Add(_advanced);
        _board.SettingsRequested += () =>
        {
            Content = advanced;
            if (_frame is { } frame) _image.Source = Bitmap(frame);
        };
        ShowPlaySurface();
    }

    private void ShowPlaySurface()
    {
        if (_board is null) return;
        if (_marking || _drawingRegion || _paused) CancelEditing();
        Content = _board;
        _image.Source = null;
        RefreshExpedition();
    }

    private void RenderPlaySurface(LiveSettings opt, BuildAdvice advice)
    {
        if (_board is null || Content != _board || !IsVisible && _frame != null) return;
        var now = DateTimeOffset.UtcNow;
        var here = _owned.Where(i => i.Weapon.Target == _boundTarget && i.Weapon.IsResolved && !InventoryCursor.Empty(i.Weapon)).ToArray();
        var direction = _update is { Accepted: true, MapIsOpen: true, RawScene: VisionScene.Map } &&
            _frame is { } f && _update.FrameRevision == f.Revision && f.Target == _boundTarget &&
            (now - f.CapturedAt).TotalSeconds is >= 0 and <= 2.5 ? _mapDirection : null;
        _board.Render(opt, advice, here, direction);
    }

    private void ChangePlayRole(string? role)
    {
        _visibleRite = null;
        if (role is null) _settings = _settings with { AutoRole = true, PreferredBuild = "", BuildLocked = false, Checklist = null, Opening = null };
        else
        {
            _characters.SelectedItem = role;
            _settings = _settings with { Character = role, AutoRole = false, PreferredBuild = "", BuildLocked = false, Checklist = null, Opening = null };
        }
        _autoRole.IsChecked = _settings.AutoRole;
        SaveChoices(); RenderAdvice();
    }

    // Explicit owner correction, scoped to the active window and never promoted
    // to a physical slot, observed affix, equipped hand or persisted default.
    private bool ConfirmKey(string name, CaptureIdentity source)
    {
        if (!CanRecord || source != _boundTarget || _owned.Count >= 6) return false;
        if (ReviewKey(name, source) is not { } item || _owned.Any(i => i.Weapon.CatalogId == item.CatalogId))
            return false;
        _owned.Add(new(item, "手动确认持有", "manual:" + item.CatalogId));
        DropManualInventory(); RenderInventory(); RenderAdvice();
        return true;
    }

    private ObservedWeapon? ReviewKey(string name, CaptureIdentity source)
    {
        var role = RunSettings().Character;
        if (!BuildGuide.AvailableWeapons(role).ContainsKey(name)) return null;
        var match = _catalog.ResolveWeapon(name);
        if (match.Entry is not { } e || match.Kind != CatalogMatchKind.Verified) return null;
        return new ObservedWeapon
        {
            CatalogId = e.Id,
            DisplayName = name,
            AliasVerified = true,
            NameHumanConfirmed = true,
            WeaponFamily = e.Family,
            Target = source,
            CatalogBuild = _catalog.Build,
            CatalogFingerprint = _catalog.SourceFingerprint,
            CapturedAt = DateTimeOffset.UtcNow,
            Fingerprint = "manual:" + e.Id,
            PossibleCatalogIds = [e.Id]
        };
    }

    private void SetTechnique(LiveOwned shown, string technique, bool present)
    {
        if (!CanRecord || !UpdateTechnique(shown, technique, present))
        {
            _status.Text = "装备状态已变，先重新核对这件武器。";
            return;
        }
        SetRun(_settings);
        _status.Text = (present ? "已核对" : "已取消核对") + BuildGuide.Label(shown.Weapon) + "的" + technique + "。";
    }

    private bool UpdateTechnique(LiveOwned shown, string technique, bool present)
    {
        if (shown.SlotId == null || shown.Weapon.Target != _boundTarget || technique.Length == 0) return false;
        var at = _owned.FindIndex(o => o.SlotId == shown.SlotId && o.Weapon.Target == shown.Weapon.Target &&
            o.Weapon.CatalogId == shown.Weapon.CatalogId && o.Weapon.Fingerprint == shown.Weapon.Fingerprint);
        if (at < 0 || _owned.Count(o => o.SlotId == shown.SlotId) != 1) return false;
        var role = RunSettings().Character;
        var current = _owned[at];
        if (!BuildGuide.Builds.Any(b => b.Role == role && b.Technique == technique && b.Fits(current.Weapon)) ||
            ExpeditionBuild.NeedsReview(current.Weapon, role)) return false;
        _owned[at] = current.WithTechnique(technique, present);
        return true;
    }

    private void ReportEmptyChest(ChestRecall shown)
    {
        if (shown.Missed || FieldChest(RunSettings()) != shown || _lastMapDirection is not { } last) return;
        _lastMapDirection = last with { Journey = last.Journey.Mark(shown.Index, LiveJourney.SearchedWithoutKey) };
        ReplanCurrentFrame();
        _status.Text = "已记下" + shown.Name + "没找到钥匙。";
        RefreshExpedition();
    }

    private void MarkPlayStep(int index, MapIconGuide.Direction shown, string reason)
    {
        if (_frame is null || _frame.Target != _capture.CurrentTarget || _update.RawScene != VisionScene.Map ||
           !_update.MapIsOpen || _mapDirection is not { PlayerVisible: true } current || current.ActionIndex != index ||
           !ReferenceEquals(current.Reference, shown.Reference) || index < 0 ||
           DateTimeOffset.UtcNow - _frame.CapturedAt > TimeSpan.FromSeconds(2.5))
        {
            _status.Text = "当前站点已变化，请重新开图确认。"; return;
        }
        _lastMapDirection = current with { Journey = current.Journey.Mark(index, reason) };
        ReplanCurrentFrame();
        _status.Text = reason == "complete" ? "已记录本站完成，装备以实际取得为准。" :
            reason == LiveJourney.SearchedWithoutKey ? "已记下这处宝箱没找到钥匙，继续下一站。" : "已避开这处地点，正在重新规划。";
        RefreshExpedition();
    }

    private sealed partial class ExpeditionBoard : DockPanel
    {
        internal event Action? SettingsRequested;
        private readonly LivePilotWindow _host;
        private readonly TextBlock _connection = Label("", 13, Palette.Blue), _build = Label("", 22, Palette.Gold),
            _matchup = Label("", 14, Palette.Text), _tactic = Label("", 13), _bag = Label("", 13, Palette.Text),
            _next = Label("", 19, Palette.Gold), _why = Label("", 14, Palette.Text), _mapText = Label("", 13),
            _budget = Label("", 13, Palette.Blue), _message = Label("", 14), _lead = Label("", 24, Palette.Text), _candidate = Label("", 17, Palette.Gold);
        private readonly StackPanel _current = new(), _routeSummary = new();
        private readonly TextBlock _weaponPreview = Label("", 14, Palette.Text);
        private readonly CheckBox _lockBuild = new()
        {
            Content = "锁定开局倾向，不随掉落转型", Foreground = Palette.Muted,
            FontSize = 13, Margin = new(0, 3, 0, 3)
        };
        private readonly CheckBox _notes = new()
        {
            Content = "关图后显示普通三头野兽躲法", Foreground = Palette.Blue,
            FontSize = 13, Margin = new(0, 7, 0, 2),
            ToolTip = "本局手动速查。只在探索画面显示，看剑和嘴判断招式。不会检测命中帧。"
        };
        private readonly CheckBox _gaolAgreement = new()
        {
            Content = "队伍已约好一起打监牢", Foreground = Palette.Blue, FontSize = 13,
            Margin = new(0, 6, 0, 4), ToolTip = "只有确认组队并持有钥匙才可勾选。只影响本局的可选挑战。"
        };
        private readonly CheckBox _estimate = new() { Content = "按常规费用估算升级", Foreground = Palette.Muted, FontSize = 13 };
        private readonly Button _confirmStarter, _reviewRelics, _mainHand;
        private readonly StackPanel _duringRun = new(), _slotRows = new(), _before = new();
        private readonly StackPanel _levelField;
        internal readonly Button UseSuggestion;
        private readonly TextBlock _switchLabel = Label("也可以试试", 14, Palette.Text);
        private string _rowsKey = "";
        private OpeningFit? _suggestion;
        private bool _suggestionInspected;
        private OpeningOffers? _suggestedFrom;
        private readonly TextBlock _checklistTitle = Label("", 16, Palette.Blue);
        internal readonly Button ConfirmStones, ReopenStones;
        private OpeningChecklist? _shownChecklist;
        private readonly TechniqueReview _techniques = new();
        private readonly ComboBox _partySize = new(), _role = new(), _boss = new(), _branch = new(), _level = new(), _kit = new(), _keys = new();
        internal ComboBox BranchChoice => _branch;
        private readonly Button _return, _addItem, _undo, _finish, _avoid, _hold, _remove, _autoEnd, _confirmKey;
        private readonly ExpeditionMap _map = new();
        private readonly Grid _emptyHost = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new(34, 15, 34, 15) };
        private readonly ScrollViewer _openingDetails = new()
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        private readonly StackPanel _empty = new(), _ranks = new(), _stops = new();
        private readonly WrapPanel _actions = new(), _kitList = new();
        private readonly CheckBox _ready = new() { Content = "卢恩够升级" }, _stone = new() { Content = "有锻造石" }, _forged = new() { Content = "主武器已强化" };
        private MapIconGuide.Direction? _shown;
        private ChestRecall? _chest;
        private (CaptureIdentity Target, long Revision)? _painted;
        private bool _sync;
        private string _roleKey = "", _rankKey = "", _stopsKey = "", _kitKey = "";
        private static TextBlock Label(string value, double size, Brush? brush = null) => new()
        {
            Text = value,
            TextWrapping = TextWrapping.Wrap,
            FontSize = size,
            FontWeight = size > 16 ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = brush ?? Palette.Muted,
            Margin = new(0, 3, 0, 5)
        };
        private static Border Rule() => new() { Height = 1, Background = Palette.Line, Margin = new(0, 10, 0, 12) };
        private static Button Primary(string text, Action? onClick)
        {
            var button = new Button { Content = text };
            if (onClick != null) button.Click += (_, _) => onClick();
            button.Foreground = Palette.Background; button.Background = Palette.Gold;
            button.FontWeight = FontWeights.SemiBold;
            return button;
        }
        private static DockPanel Pair(UIElement first, UIElement second, double width)
        {
            var row = new DockPanel();
            var left = new Border { Width = width, Child = first, Margin = new(0, 0, 10, 0) };
            row.Children.Add(left); row.Children.Add(second); return row;
        }
        private static StackPanel Field(string label, Control input)
        {
            var panel = new StackPanel();
            panel.Children.Add(Label(label, 13));
            System.Windows.Automation.AutomationProperties.SetName(input, label);
            input.Margin = new(0, 0, 0, 6); panel.Children.Add(input); return panel;
        }
        internal ExpeditionBoard(LivePilotWindow host)
        {
            _host = host;
            if (!SystemParameters.HighContrast)
                Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(
                    "/NightreignCompanion.App;component/PlaySelectors.xaml", UriKind.Relative) });
            Margin = new(24, 18, 24, 16);
            var top = new DockPanel { Margin = new(0, 0, 0, 14) };
            SetDock(top, Dock.Top);
            var nav = new WrapPanel { VerticalAlignment = VerticalAlignment.Center, MaxWidth = 720 };
            SetDock(nav, Dock.Right);
            nav.Children.Add(Button("地图推演", Rehearse));
            var builds = Button("遗物与流派", host.OpenBuildDesk);
            builds.ToolTip = "Ctrl+B  从遗物收藏挑选开局流派";
            nav.Children.Add(builds);
            nav.Children.Add(Button("闪避练习", () => new FramePracticeWindow(host.RunSettings().Nightlord == GladiusPractice.Nightlord) { Owner = host }.ShowDialog()));
            nav.Children.Add(Button("识别与校准", () => SettingsRequested?.Invoke()));
            _return = Primary("连接游戏", async () => await host.EnterPlayAsync());
            _return.ToolTip = "Ctrl+Enter  回到游戏";
            nav.Children.Add(_return);
            top.Children.Add(nav);
            var heading = new StackPanel();
            heading.Children.Add(Label("本局计划", 23, Palette.Text));
            heading.Children.Add(_connection);
            top.Children.Add(heading);
            Children.Add(top);
            var bottom = Label("", 13, Palette.Gold);
            bottom.SetBinding(TextBlock.TextProperty, new Binding("Text") { Source = host._status });
            bottom.Margin = new(0, 13, 0, 0);
            SetDock(bottom, Dock.Bottom); Children.Add(bottom);

            var right = new StackPanel { Margin = new(19, 12, 18, 15) };
            var card = new Border
            {
                Width = 437,
                CornerRadius = new(8),
                Margin = new(18, 0, 0, 0),
                Background = Palette.Panel,
                Child = new ScrollViewer
                {
                    Content = right,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
                }
            };
            SetDock(card, Dock.Right); Children.Add(card);
            right.Children.Add(_current);
            InstallCoaching(right);
            right.Children.Add(Pair(Field("角色", _role), Pair(Field("夜王", _boss), Field("人数", _partySize), 150), 110));
            _levelField = Field("等级", _level);
            right.Children.Add(Pair(Field("开局倾向", _branch), _levelField, 244));
            _lockBuild.Click += (_, _) => _host.SetRun(_host._settings with
            { BuildLocked = _lockBuild.IsChecked == true && _host._settings.PreferredBuild.Length > 0 });
            right.Children.Add(_lockBuild);
            right.Children.Add(Rule());
            right.Children.Add(_build); right.Children.Add(_matchup); right.Children.Add(_tactic);
            _before.Children.Add(Rule());
            _before.Children.Add(_switchLabel);
            _before.Children.Add(_ranks);
            right.Children.Add(_before);
            _notes.Click += (_, _) =>
            {
                host._showGladiusNotes = _notes.IsChecked == true && host.RunSettings().Nightlord == GladiusPractice.Nightlord;
                host.SetRun(host._settings);
            };
            right.Children.Add(_notes);
            _duringRun.Children.Add(Rule());
            _routeSummary.Children.Add(_next);
            _routeSummary.Children.Add(_why);
            _routeSummary.Children.Add(_budget);
            _duringRun.Children.Add(_routeSummary);
            _duringRun.Children.Add(_stops);
            _finish = Button("完成本站", () =>
            {
                if (_chest is { } chest) { host.ReportEmptyChest(chest); return; }
                var search = _shown is { Task: not null, ActionIndex: >= 0 } site &&
                    site.Journey.Points[site.ActionIndex].Kind is PoiKind.GreatChurch or PoiKind.Fort;
                Progress(search && !host.RunSettings().Kit.Contains(StoneswordKey.Name) ? LiveJourney.SearchedWithoutKey : "complete");
            });
            _avoid = Button("避开本站", () => Progress("通路危险"));
            _autoEnd = Button("自动选终点", () => host.PickEndpoint(null));
            _confirmKey = Button("拿到钥匙", () =>
            {
                if (_chest is { } chest)
                {
                    if (host.FieldChest(host.RunSettings()) == chest) SetKit(StoneswordKey.Name, true);
                    return;
                }
                if (_shown is not { } shown || !host.CanRecord || host._mapDirection is not { } current ||
                    current.ActionIndex != shown.ActionIndex || !ReferenceEquals(shown.Reference, current.Reference) ||
                    host._frame is not { } frame || !host.CurrentOverlayObservation(frame, DateTimeOffset.UtcNow)) return;
                var has = host.RunSettings().Kit.Contains(StoneswordKey.Name);
                if (has != Equals(_confirmKey!.Content, "钥匙已用")) return;
                SetKit(StoneswordKey.Name, !has);
            });
            _actions.Children.Add(_confirmKey); _actions.Children.Add(_finish); _actions.Children.Add(_avoid); _actions.Children.Add(_autoEnd);
            _duringRun.Children.Add(_actions);
            _gaolAgreement.Click += (_, _) =>
            {
                var live = host.RunSettings();
                host._party.GaolAgreed = host.CanRecord && live.TeamPlay && live.Kit.Contains(StoneswordKey.Name)
                    && _gaolAgreement.IsChecked == true;
                host.SetRun(host._settings);
            };
            _duringRun.Children.Add(_gaolAgreement);
            _duringRun.Children.Add(Rule());
            _duringRun.Children.Add(Label("本局装备", 16, Palette.Blue));
            _duringRun.Children.Add(_bag);
            _confirmStarter = Button("", host.ConfirmStarter);
            _confirmStarter.Visibility = Visibility.Collapsed;
            _duringRun.Children.Add(_confirmStarter);
            _duringRun.Children.Add(_techniques);
            var manual = new StackPanel { Margin = new(0, 8, 0, 0) };
            _hold = Button("确认持有", Confirm);
            _remove = Button("移除记录", Remove);
            _undo = Button("撤销补录", Undo);
            var gearActions = new WrapPanel();
            gearActions.Children.Add(_hold); gearActions.Children.Add(_remove);
            manual.Children.Add(Pair(_keys, gearActions, 184));
            _keys.ToolTip = "选名称只比较。实际拿到后再点「确认持有」。";
            _weaponPreview.Visibility = Visibility.Collapsed;
            manual.Children.Add(_weaponPreview);
            _mainHand = Button("我能用这把主手武器", ToggleMainHand);
            _mainHand.ToolTip = "在游戏中核对当前主手和可用等级。只记录手位，不会切换武器。";
            manual.Children.Add(_mainHand);
            var kitActions = new WrapPanel();
            _addItem = Button("确认持有", AddKit);
            kitActions.Children.Add(_addItem); kitActions.Children.Add(_undo);
            manual.Children.Add(Pair(_kit, kitActions, 184));
            manual.Children.Add(_kitList);
            var toggles = new WrapPanel();
            foreach (var input in new[] { _ready, _stone, _forged })
            {
                input.Margin = new(0, 5, 13, 5); input.Foreground = Palette.Text; input.FontSize = 13;
                input.Click += (_, _) => ToggleKit(input); toggles.Children.Add(input);
            }
            manual.Children.Add(toggles);
            _estimate.IsChecked = host._autoRunes;
            _estimate.ToolTip = "用连续两次一致的画面余额和等级估算。实际费用以赐福菜单为准。手填等级或勾选卢恩够升级会覆盖估算。";
            _estimate.Click += (_, _) =>
            {
                host._autoRunes = _estimate.IsChecked == true;
                if (host._autoRunes && host._coach.Corrected) host._coach.RestoreEstimate();
                host.SetRun(host._settings);
            };
            manual.Children.Add(_estimate);
            _duringRun.Children.Add(new Expander
            {
                Header = "补录装备与道具", Content = manual, Margin = new(0, 7, 0, 0),
                Foreground = Palette.Blue, FontSize = 14
            });
            right.Children.Add(_duringRun);

            var left = new Grid();
            left.RowDefinitions.Add(new()); left.RowDefinitions.Add(new() { Height = GridLength.Auto });
            var stage = new Grid { Background = Palette.Input };
            stage.Children.Add(_map);
            _emptyHost.RowDefinitions.Add(new());
            _emptyHost.RowDefinitions.Add(new() { Height = GridLength.Auto });
            _empty.Children.Add(_lead); _empty.Children.Add(_message);
            _empty.Children.Add(_candidate);
            _checklistTitle.Margin = new(0, 23, 0, 9);
            _empty.Children.Add(_checklistTitle);
            _empty.Children.Add(_slotRows);
            _reviewRelics = Button("遗物与流派", host.OpenBuildDesk);
            _reviewRelics.ToolTip = "Ctrl+B   查看收藏，比较其他角色和供具";
            UseSuggestion = OpeningButton("", AdoptSuggestion);
            ConfirmStones = OpeningButton("我已装备这组遗物", () => host.ConfirmChecklist(_shownChecklist));
            ReopenStones = OpeningButton("撤销装备确认", ReopenLoadout, primary: false);
            ReopenStones.ToolTip = "撤回本局记录的遗物加成，保留打法和收藏";
            var relicActions = new WrapPanel { Margin = new(0, 17, 0, 0) };
            relicActions.Children.Add(UseSuggestion);
            relicActions.Children.Add(ConfirmStones);
            relicActions.Children.Add(ReopenStones);
            relicActions.Children.Add(_reviewRelics);
            // Long effects scroll independently. The player can always reach the
            // acknowledgement and adjustment actions on a short desktop.
            _openingDetails.Content = _empty;
            _emptyHost.Children.Add(_openingDetails);
            Grid.SetRow(relicActions, 1);
            _emptyHost.Children.Add(relicActions);
            stage.Children.Add(_emptyHost);
            var foot = new DockPanel { Margin = new(0, 7, 0, 0) };
            var area = new StackPanel { Orientation = Orientation.Horizontal };
            area.SetBinding(VisibilityProperty, new Binding("Visibility") { Source = _map });
            area.Children.Add(_map.Mark); area.Children.Add(_map.Restore);
            SetDock(area, Dock.Right);
            _mapText.VerticalAlignment = VerticalAlignment.Center;
            foot.Children.Add(area); foot.Children.Add(_mapText);
            left.Children.Add(stage); Grid.SetRow(foot, 1); left.Children.Add(foot); Children.Add(left);
            _map.Message += message => _host._status.Text = message;
            _map.BoundaryChanged += change =>
            {
                if (_shown == null || !ReferenceEquals(_host._mapDirection, _shown) || _host._frame is not { } frame ||
                    !_host.CurrentOverlayObservation(frame, DateTimeOffset.UtcNow) || _host._marks.Count > 0)
                { _host._status.Text = "定位有变化，请重新打开地图。"; return; }
                _host._lastMapDirection = change;
                _host.ReplanCurrentFrame(); _host.RefreshExpedition();
                _host._status.Text = change.Journey.Circle is { Manual: true } ? "已限定手标范围。新安全圈排除它时会自动放弃。" : "已恢复自动识别圈线。";
            };
            _map.Picked += (p, end) =>
            {
                if (!end) return;
                if (host.Coaching(host.RunSettings()) && host._coach.Owner != GuideOwner.Companion)
                    host.MeetFriend(_coachControls.Shown, p);
                else if (!host.Coaching(host.RunSettings()) || host.CurrentCoach(_coachControls.Shown, out _))
                    host.PickEndpoint(p);
            };
            InstallSelectors();
        }
        private readonly Stack<string> _added = [];
        private void Rehearse()
        {
            var plan = _host.RunSettings();
            var usePlan = _host._connected || plan.Opening != null || plan.Checklist != null ||
                plan.PreferredBuild.Length > 0 || plan.Nightlord.Length > 0 || plan.CurrentLevel.HasValue ||
                plan.Kit.Count > 0 || _host._party.ManualTeam != null || !_host._settings.AutoRole;
            new ExpeditionLabWindow(seed: usePlan ? plan : null) { Owner = _host }.ShowDialog();
        }
        private void InstallSelectors()
        {
            _partySize.ItemsSource = new[] { "自动识别", "单人", "组队" };
            _partySize.SelectionChanged += (_, _) =>
            {
                if (_sync || _partySize.SelectedIndex < 0) return;
                _host._party.ManualTeam = _partySize.SelectedIndex switch { 1 => false, 2 => true, _ => null };
                _host.SetRun(_host._settings with { TeamPlay = _host._party.ManualTeam ?? true });
            };
            _role.ItemsSource = new[] { "自动识别" }.Concat(BuildGuide.Starters.Keys).ToArray();
            _role.SelectionChanged += (_, _) =>
            {
                if (!_sync && _role.SelectedIndex >= 0) _host.ChangePlayRole(_role.SelectedIndex == 0 ? null : (string)_role.SelectedItem);
            };
            _boss.ItemsSource = _host._nightlord.ItemsSource;
            _boss.SelectionChanged += (_, _) => { if (!_sync) _host._nightlord.SelectedIndex = _boss.SelectedIndex; };
            _branch.SelectionChanged += (_, _) =>
            {
                if (!_sync && _branch.SelectedIndex >= 0)
                    _host.ChooseRunBuild(_branch.SelectedIndex == 0 ? "" : (string)_branch.SelectedItem);
            };
            _level.ItemsSource = _host._manualLevel.ItemsSource;
            _level.SelectionChanged += (_, _) => { if (!_sync) _host._manualLevel.SelectedIndex = _level.SelectedIndex; };
            _kit.ItemsSource = new[] { "选择关键道具" }.Concat(_host._confirmedItems.Select(t => (string)t.Content).Skip(3)).ToArray();
            _kit.SelectedIndex = 0;
            _keys.SelectionChanged += (_, _) => { if (!_sync) ShowKeyActions(); };
        }

        internal Button SiteProgress => _finish;
        internal Button KeyCorrection => _confirmKey;

        private void Progress(string reason)
        {
            if (_shown is { } reference) _host.MarkPlayStep(reference.ActionIndex, reference, reason);
        }
        private void ShowKeyActions()
        {
            var selected = _keys.SelectedIndex > 0 ? _keys.SelectedItem as string : null;
            var existing = _host._owned.FirstOrDefault(x => x.Weapon.Target == _host._boundTarget && BuildGuide.Label(x.Weapon) == selected);
            _weaponPreview.Visibility = Visibility.Collapsed;
            _weaponPreview.Text = "";
            if (_host.CanRecord && _host._boundTarget is { } source && selected != null &&
                _host.RunSettings() is { Character: "铁眼" } opt)
            {
                var item = existing?.Weapon ?? _host.ReviewKey(selected, source);
                if (item != null)
                {
                    var choice = ExpeditionBuild.Decide(item, opt, _host._owned, existing != null);
                    var prefix = existing != null ? "背包里已记录" : "仅比较，没放进背包";
                    _weaponPreview.Text = prefix + "\n" + choice.Action + "。" + choice.Reason;
                }
                else _weaponPreview.Text = "名称没有核实，先留现装。展开武器详情再看。";
                _weaponPreview.Visibility = Visibility.Visible;
            }
            _hold.IsEnabled = selected is not null && existing is null && _host.CanRecord;
            _remove.IsEnabled = existing is not null;
            var hand = HandSelection();
            _mainHand.Visibility = hand is null ? Visibility.Collapsed : Visibility.Visible;
            _mainHand.IsEnabled = _host.CanRecord;
            _mainHand.Content = hand?.Position == "主手" ? "取消主手确认" : "我能用这把主手武器";
            _mainHand.Tag = hand;
        }
        private LiveOwned? HandSelection()
        {
            if (_keys.SelectedIndex <= 0 || _keys.SelectedItem is not string name) return null;
            var choices = _host._owned.Where(i => i.Weapon.Target == _host._boundTarget && BuildGuide.Label(i.Weapon) == name).ToArray();
            return choices is [var item] && item.SlotId != null && (item.Position == "主手" ||
                ExpeditionBuild.HasAttack([item with { Position = "主手" }], _host.RunSettings().CurrentLevel)) ? item : null;
        }
        private void ToggleMainHand()
        {
            if (_mainHand.Tag is not LiveOwned shown || !_host.CanRecord ||
                HandSelection() is not { SlotId: { } slot } item || shown != item ||
                !_host.SetOwnedPosition(slot, item.Position == "主手" ? "携带" : "主手", item.Weapon.FrameRevision))
            {
                _host._status.Text = "装备记录有变化，请重新核对主手。";
                return;
            }
            _host._status.Text = item.Position == "主手" ? "已取消主手确认。" : "已确认主手能用" + BuildGuide.Label(item.Weapon) + "。";
        }
        private void Confirm()
        {
            if (_keys.SelectedItem is not string name || _keys.SelectedIndex <= 0 || _host._boundTarget is not { } source ||
                _host._capture.CurrentTarget != source || !_host._connected || !_host._capture.IsRunning ||
                !_host.ConfirmKey(name, source))
            {
                _host._status.Text = "请确认处于本局，武器格有空位且本机物品表能核对名称。";
                return;
            }
            _host._status.Text = "已手动确认持有" + name + "。手位、强化和词条仍以实际面板为准。";
        }
        private void Remove()
        {
            if (_keys.SelectedItem is not string name || _keys.SelectedIndex <= 0) return;
            var held = _host._owned.Where(x => BuildGuide.Label(x.Weapon) == name && x.Weapon.Target == _host._boundTarget).ToArray();
            if (held.Length != 1) { _host._status.Text = "同名武器请到识别与校准里核实对应格子。"; return; }
            _host.ForgetWeapon(held[0]); _host.RenderInventory(); _host.RenderAdvice();
            _host._status.Text = "已移除" + name + "的记录。";
        }
        private void AddKit()
        {
            if (!_host.CanRecord) return;
            if (_kit.SelectedIndex <= 0 || _kit.SelectedItem is not string name) { _host._status.Text = "先选一件已拿到的道具。"; return; }
            if (_host._settings.Kit.Contains(name)) return;
            _added.Push(name);
            SetKit(name, true);
        }
        private void Undo()
        {
            while (_added.TryPop(out var name))
                if (_host._settings.Kit.Contains(name)) { SetKit(name, false); return; }
        }
        private void ToggleKit(CheckBox box) => SetKit(BuildGuide.Materials[box == _ready ? 2 : box == _stone ? 0 : 1], box.IsChecked == true);
        private void SetKit(string name, bool add)
        {
            if (add && !_host.CanRecord) return;
            foreach (var checkbox in _host._confirmedItems.Where(input => Equals(input.Content, name))) checkbox.IsChecked = add;
            if (!add) _host._carried.Dismiss(name);
            var kit = _host._settings.Kit;
            _host.SetRun(_host._settings with { Kit = add ? kit.Add(name) : kit.Remove(name) });
        }

        private void Sync(LiveSettings opt, BuildAdvice advice, LiveOwned[] held)
        {
            _sync = true;
            try
            {
                if (_host._settings.AutoRole) _role.SelectedIndex = 0; else _role.SelectedItem = opt.Character;
                _boss.SelectedIndex = _host._nightlord.SelectedIndex;
                _partySize.SelectedIndex = _host._party.ManualTeam is null ? 0 : opt.TeamPlay ? 2 : 1;
                _partySize.ToolTip = _host._party.Disagrees ? $"游戏显示 {_host._party.Observed} 人，手动选择优先。" :
                    "自动识别读取出击菜单。手动选择只影响本局计划。";
                _level.SelectedIndex = opt.LevelOverride ?? 0;
                _notes.Visibility = opt.Nightlord == GladiusPractice.Nightlord ? Visibility.Visible : Visibility.Collapsed;
                _notes.IsChecked = _host._showGladiusNotes;
                var names = held.Select(h => BuildGuide.Label(h.Weapon)).Distinct().ToArray();
                var key = opt.Character + "|" + opt.PreferredFamily + "|" + string.Join("/", names);
                if (key != _roleKey)
                {
                    _roleKey = key;
                    _branch.ItemsSource = new[] { "自动推荐" }.Concat(advice.Ranked.Select(o => o.Spec.Name)).ToArray();
                    var before = _keys.SelectedItem;
                    _keys.ItemsSource = new[] { "选择关键武器" }.Concat(BuildGuide.AvailableWeapons(opt.Character).Keys.Concat(names).Distinct()).ToArray();
                    _keys.SelectedItem = before;
                    if (_keys.SelectedIndex < 0) _keys.SelectedIndex = 0;
                }
                if (opt.PreferredBuild.Length > 0) _branch.SelectedItem = opt.PreferredBuild; else _branch.SelectedIndex = 0;
                _lockBuild.IsChecked = advice.Pinned;
                _lockBuild.Visibility = _branch.SelectedIndex > 0 ? Visibility.Visible : Visibility.Collapsed;
                _addItem.IsEnabled = _kit.IsEnabled = _ready.IsEnabled = _stone.IsEnabled = _forged.IsEnabled = _host.CanRecord;
                _ready.IsChecked = opt.Kit.Contains(BuildGuide.Materials[2]);
                _stone.IsChecked = opt.Kit.Contains(BuildGuide.Materials[0]);
                _forged.IsChecked = opt.Kit.Contains(BuildGuide.Materials[1]);
                var items = opt.Kit.Except(BuildGuide.Materials).Order().ToArray();
                var kitKey = string.Join(" / ", items.Select(x => _host._settings.Kit.Contains(x) ? x : x + " · 已见"));
                if (kitKey != _kitKey)
                {
                    _kitKey = kitKey;
                    _kitList.Children.Clear();
                    foreach (var item in items)
                    {
                        var chip = Button(item + (_host._settings.Kit.Contains(item) ? "" : " · 已见") + "  ×", () => SetKit(item, false));
                        chip.ToolTip = "移除" + item; chip.Padding = new(7, 3, 7, 3);
                        _kitList.Children.Add(chip);
                    }
                }
                _undo.IsEnabled = _added.Any(s => opt.Kit.Contains(s));
                _techniques.Sync(opt.Character, held, false, _host.CanRecord, _host.SetTechnique);
                _bag.Text = held.Length == 0 ? "背包待确认，检视武器或补录关键装备。" :
                    string.Join("   ·   ", held.Select(h => BuildGuide.Label(h.Weapon) + (h.Position == "主手" ? "（主手）" : "") + (h.Weapon.Fingerprint.StartsWith("manual:", StringComparison.Ordinal) ? "（手动）" : "")));
                ShowKeyActions();
            }
            finally { _sync = false; }
        }

        internal void ClearMap()
        {
            _shown = null; _chest = null; _painted = null;
            _added.Clear();
            _map.ShowFrame(null); _map.ShowPlan(null, 0);
            _map.Visibility = Visibility.Collapsed;
            _actions.Visibility = Visibility.Collapsed;
            _stops.Children.Clear(); _stopsKey = "";
        }

        private void ShowLoadout(BuildAdvice advice, LiveSettings opt, GameOverlayCard? replay)
        {
            _map.Visibility = _mapText.Visibility = Visibility.Collapsed;
            if (_painted != null)
            {
                _map.ShowPlan(null, 0); _map.ShowFrame(null); _painted = null;
            }
            _emptyHost.Visibility = Visibility.Visible;
            _candidate.Text = "";
            _lead.Text = _host._runEndObserved ? "本局结束" : "打开地图，规划第一段路线";
            _message.Text = _host._runEndObserved ? "回到圆桌后可准备下一局。" : "先清外围据点，再去赐福升级。";
            var menu = _host._update.StableScene is VisionScene.Inventory or VisionScene.Loot or VisionScene.Relics;
            var preparing = _before.Visibility == Visibility.Visible;
            var fresh = replay != null || _host._frame is { } frame && _host.CurrentOverlayObservation(frame, DateTimeOffset.UtcNow);
            var card = fresh && (menu || preparing || _host.ActiveHud) ? replay ?? _host.GameCard(true) : null;
            if (card != null)
            {
                _lead.Text = card.Body;
                _message.Text = card.Detail;
            }
            else if (menu)
            {
                _lead.Text = "等当前详情显示完整";
                _message.Text = "";
            }
            _reviewRelics.Visibility = _host._preparation == Preparation.SystemNotice ? Visibility.Collapsed : _before.Visibility;
            if (preparing) ShowOpening(advice, opt, card?.Rite, menu);
            else
            {
                UseSuggestion.Visibility = _checklistTitle.Visibility = _slotRows.Visibility =
                    ConfirmStones.Visibility = ReopenStones.Visibility = Visibility.Collapsed;
                _shownChecklist = null;
                _suggestion = null;
            }
            _candidate.Visibility = _candidate.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            _message.Visibility = _message.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private void ShowPath(MapIconGuide.Direction dir, PixelFrame frame, CoachDecision? coaching = null)
        {
            _emptyHost.Visibility = Visibility.Collapsed;
            _mapText.Visibility = Visibility.Visible;
            _map.Visibility = Visibility.Visible;
            if (_painted != (frame.Target, frame.Revision))
            {
                _map.ShowFrame(Bitmap(frame)); _painted = (frame.Target, frame.Revision);
            }
            _map.ShowPlan(dir, frame.Revision, coaching);
            if (coaching != null)
            {
                var friend = _host._coach.Owner != GuideOwner.Companion;
                _mapText.Text = !dir.PlayerVisible ? "缩小地图找到自己" : friend ? "右键标集合点   ·   蓝旗只在本机显示" :
                    "右键选终点   ·   连线只表示方位";
                _mapText.ToolTip = "滚轮缩放，中键拖动或双击复原。";
                return;
            }
            _mapText.Text = dir.ViewLabel + "    ·    " + (dir.PlayerVisible ? "右键选终点" : "预览中，未定位玩家") +
                "    ·    滚轮缩放，双击复原。连线表示停靠顺序。";
            _mapText.ToolTip = $"{dir.Journey.Points.Length} 个地点，中键拖动。" +
                (dir.Journey.Endpoint >= 0 ? "已指定终点" : "自动选路");
        }

        internal void Render(LiveSettings opt, BuildAdvice advice, LiveOwned[] held, MapIconGuide.Direction? direction, GameOverlayCard? replay = null)
        {
            Sync(opt, advice, held);
            _connection.Text = (replay != null ? _host._state.Text : _host._connected ? "已连接游戏" : "未连接游戏") + "    ·    " + opt.Character +
                "    ·    " + _host._party.PartyLabel +
                (_host._party.Disagrees ? $"（游戏显示{_host._party.Observed}人，按手选）" : "");
            _connection.ToolTip = _host._state.Text + "\n" + _host._party.Status + "\n" +
                InstalledClient.Current.Summary + "\n" + InstalledClient.Current.Detail;
            _budget.Text = _host.BudgetLine(opt, replay != null && _host._frame != null ? _host._frame.CapturedAt : DateTimeOffset.UtcNow);
            _budget.Visibility = _budget.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            _estimate.IsChecked = _host._autoRunes && !(opt.Character == "铁眼" && _host._coach.Corrected);
            _budget.ToolTip = _estimate.ToolTip;
            _return.Content = _host._connected ? "回到游戏" : "连接游戏";
            _return.IsEnabled = !_host._linking;
            _build.Text = advice.Label + "  ·  " + advice.Active.Spec.Name;
            var iron = IroneyeAdvice.Applies(advice);
            var why = iron ? IroneyeAdvice.MapGoal(advice) : advice.Switched
                ? advice.PivotNote + (advice.CounterReady && advice.CounterWeapon == advice.Active.Enabler ? "" : "\n" + advice.Matchup)
                : advice.Matchup + "    /    " + advice.Active.Evidence;
            _matchup.Text = why +
                (opt.Opening?.Role == opt.Character ? "\n已确认开局 · " + opt.Opening.Vessel + "  " + opt.Opening.Items.Length + " 件" : "");
            if (advice.CostNote.Length > 0) _matchup.Text += "\n" + advice.CostNote;
            if (advice.MenuVerified && !advice.Switched && !iron)
                _matchup.Text += advice.BaseGap.Length > 0 ? "\n" + advice.BaseGap + "，附加效果另看面板。" : "";
            _matchup.ToolTip = advice.MenuVerified ? "夜王的有利属性已用本机出击表和攻略交叉核对。" : "按当前攻略与已选流派推荐。";
            var (index, tag) = _host.InitialCandidate(opt);
            _confirmStarter.Visibility = index >= 0 ? Visibility.Visible : Visibility.Collapsed;
            if (index >= 0)
            {
                var item = _host._owned[index];
                _confirmStarter.IsEnabled = _host.CanRecord;
                _confirmStarter.Content = (item.ConfirmedInitial == tag ? "取消确认  ·  " : "我已核对  ·  ") + BuildGuide.Label(item.Weapon) + "附加" + tag;
            }
            var gear = ExpeditionBuild.Loadout(advice, held, opt.CurrentLevel);
            _tactic.Text = gear.Length > 0 && (held.Length > 1 || advice.Active.HasKey || advice.Temporary)
                ? gear : iron ? "先用普通弓拉开距离，留够闪避的精力。" : advice.Active.Spec.Tactic;
            var coaching = _host.Coaching(opt);
            var decision = coaching ? replay?.Coach ?? _host.CoachingView(opt) : null;
            if (coaching && decision?.Input.Map != true) direction = null;
            _shown = direction;
            _chest = direction == null ? _host.FieldChest(opt) : null;
            SetPhase(direction == null && (!_host._connected && replay == null || _host._update.StableScene == VisionScene.Relics ||
                _host._preparation is Preparation.Title or Preparation.Roundtable or Preparation.Facilities or Preparation.Departure or Preparation.SystemNotice), advice);
            if (direction != null && _host._frame is { } frame) ShowPath(direction, frame, decision);
            else ShowLoadout(advice, opt, replay);
            var journey = direction?.Journey ?? _host._fieldJourney;
            var visible = direction is { ActionIndex: >= 0, PlayerVisible: true };
            var local = visible && direction?.Task != null ? direction.Journey.Points[direction.ActionIndex] : null;
            var key = opt.Kit.Contains(StoneswordKey.Name);
            _gaolAgreement.Visibility = key && opt.TeamPlay ? Visibility.Visible : Visibility.Collapsed;
            _gaolAgreement.IsChecked = opt.GaolAgreed;
            _gaolAgreement.IsEnabled = _host.CanRecord;
            var search = local?.Kind is PoiKind.GreatChurch or PoiKind.Fort;
            _confirmKey.Visibility = (search && !key || local?.Kind == PoiKind.Evergaol && key) ?
                Visibility.Visible : Visibility.Collapsed;
            _confirmKey.Content = key ? "钥匙已用" : "拿到钥匙";
            _finish.Content = search && !key ? "没找到，去下一站" : local == null ? "完成本站" : "完成" + local.Name;
            _avoid.Content = local == null ? "避开本站" : "跳过这里";
            _actions.Visibility = visible || direction is { Journey.Endpoint: >= 0 } ? Visibility.Visible : Visibility.Collapsed;
            _finish.Visibility = _avoid.Visibility = direction?.Task is { Searched: >= 0 }
                ? Visibility.Collapsed : Visibility.Visible;
            _avoid.IsEnabled = _finish.IsEnabled = visible && _finish.Visibility == Visibility.Visible;
            _autoEnd.Visibility = direction is { Journey.Endpoint: >= 0 } ? Visibility.Visible : Visibility.Collapsed;
            _next.Text = direction?.Lead ?? (journey is { HasNext: true } ? "上次定位   ·   " + journey.NextName :
                _host._update.MapIsOpen ? "缩小地图，找到蓝色箭头" : "打开地图，规划第一段路线");
            _why.Text = direction?.Guidance ?? journey?.Reason ?? (_host._marks.Count > 0 ? "正在使用手标路线，在识别与校准里可清空标记。" :
                "先清外围小怪，拿到武器再去赐福升级。");
            if (direction is { PlayerVisible: true } && (direction.Task != null || direction.NeedsBoundary || iron))
            {
                var localized = replay ?? _host.GameCard(true);
                _next.Text = localized.Body;
                _why.Text = string.Join("\n", new[] { localized.Detail, localized.Readiness }.Where(v => v.Length > 0));
            }
            if (_chest is { } chest)
            {
                _actions.Visibility = _confirmKey.Visibility = Visibility.Visible;
                _finish.Visibility = chest.Missed ? Visibility.Collapsed : Visibility.Visible;
                _finish.IsEnabled = !chest.Missed;
                _finish.Content = "没找到，去下一站";
                _avoid.Visibility = Visibility.Collapsed;
                _next.Text = "上次查看  ·  " + chest.Name;
                _why.Text = chest.Missed ? "已跳过这个宝箱。后来找到钥匙仍可补记。" :
                    "拾取提示会自动更新。没找到或漏读时可在这里记录。";
            }
            var choosingGear = _host._update.StableScene is VisionScene.Inventory or VisionScene.Loot;
            // Place the live answer before selectors, with no duplicate text or focus change.
            var focus = !coaching && direction != null && iron && !choosingGear;
            var parent = focus ? _current : _duringRun;
            if (!ReferenceEquals(_routeSummary.Parent, parent))
            {
                ((Panel)_routeSummary.Parent).Children.Remove(_routeSummary);
                parent.Children.Insert(focus ? 0 : 1, _routeSummary);
            }
            if (RenderCoach(opt, decision, coaching, key)) return;
            if (choosingGear && iron)
            {
                _next.Visibility = _why.Visibility = _stops.Visibility = Visibility.Collapsed;
                _next.Text = _why.Text = "";
                _stops.Children.Clear();
                _stopsKey = "";
                _actions.Visibility = Visibility.Collapsed;
                return;
            }
            var routeKey = journey is null ? "" : journey.Objective + "/" + journey.Readiness + "/" + string.Join("|", journey.Steps.Select(s => (direction?.StopLabel(s) ?? s.Name) + s.Action + s.Guidance));
            if (routeKey == _stopsKey) return;
            _stopsKey = routeKey;
            _stops.Children.Clear();
            if (journey is null) return;
            var progress = _budget.Text.Length == 0 && opt.CurrentLevel is int level ? "Lv." + level + "   ·   " : "";
            _stops.Children.Add(Label(progress + journey.Readiness, 13, Palette.Blue));
            for (var i = 0; i < journey.Steps.Length; i++)
            {
                var step = journey.Steps[i];
                var title = Label($"{i + 1}     " + (direction?.StopLabel(step) ?? step.Name), 14, i == 0 ? Palette.Gold : Palette.Text);
                var row = Pair(title, Label(step.Action, 14, i == 0 ? Palette.Text : Palette.Muted), 130);
                row.ToolTip = step.Guidance;
                _stops.Children.Add(row);
                if (i > 0 && step.Why.Length > 0)
                {
                    var note = Label(step.Why, 13, Palette.Muted);
                    note.Margin = new(24, 0, 0, 4);
                    note.ToolTip = step.Hint + step.Skip;
                    _stops.Children.Add(note);
                }
            }
        }
    }
}
