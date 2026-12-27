using System.ComponentModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using NightreignCompanion.Core;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class BuildDeskWindow : Window
{
    private readonly LiveSettings _seed;
    private readonly OpeningRelicStore _store;
    private readonly LiveOwned[] _gear;
    private readonly RelicCatalog? _catalog;
    private readonly Lazy<ItemCatalog> _trialItems = new(RehearsalPickup.ReadCatalog);
    private readonly Action<OpeningSelection>? _apply;
    private OpeningRelics _collection = new();
    private readonly string _observedBoss;
    private readonly bool _rehearsal;
    private string _catalogError = "", _readError = "";
    private string _character, _boss, _selectedStyle, _vesselName = "";
    private bool _team, _reading, _wishlist, _changedParty;
    private int _alternative;
    private BuildAdvice _advice = null!;
    private RelicIntent _intent = null!;
    private RelicPlan[] _plans = [];
    private (OpeningRelics Collection, string Character, string Boss, bool Team)? _compared;
    private readonly Dictionary<BuildSpec, RelicPlan[]> _byStyle = [];
    private OpeningFit[] _fits = [];
    private string _preference = "";
    private bool _locked;
    private int _pendingCount;
    private readonly CheckBox _lock = new()
    {
        Content = "锁定这套打法", FontSize = 13, Foreground = Palette.Text, VerticalAlignment = VerticalAlignment.Center,
        Margin = new(0, 0, 12, 0), ToolTip = "默认随关键装备调整。勾选后只在这套打法内推荐装备。"
    };
    private OpeningFit? PickedFit => _fits.FirstOrDefault(f => f.Build.Name == _intent.Build.Name);
    private RelicPlan[] PlansFor(BuildSpec spec)
    {
        var key = (_collection, _character, _intent.Nightlord, _team);
        if (_compared != key) { _byStyle.Clear(); _compared = key; }
        if (!_byStyle.TryGetValue(spec, out var plans))
        {
            plans = RelicFit.Compare(_collection, _intent with { Build = spec }, RelicVessels.For(_collection, _character, _catalog), _catalog);
            _byStyle.Add(spec, plans);
        }
        return plans;
    }
    private RelicPlan CurrentPlan(RelicPlan[] plans) => plans.FirstOrDefault(p => p.Vessel.Name == _vesselName) ??
        plans.FirstOrDefault(p => p.Vessel.Recorded) ?? plans[0];
    private RelicPlan Plan => CurrentPlan(_plans);
    private RelicSet? Chosen => Plan.Sets.ElementAtOrDefault(_alternative);
    private readonly StackPanel _branches = new(), _about = new(), _equipment = new();
    private readonly ScrollViewer _middleScroll, _rightScroll;
    private readonly DockPanel _planning = new(), _library = new();
    private readonly CheckBox _retain = new()
    {
        Content = "保留已确认的遗物",
        Foreground = Palette.Gold,
        FontSize = 13,
        Margin = new(0, 0, 12, 0),
        VerticalAlignment = VerticalAlignment.Center,
        IsChecked = true
    };
    private bool KeepPrevious => _seed.Opening?.Role == _character && _seed.Opening.StillPresent(_collection);
    private readonly CheckBox _equipped = new()
    {
        Content = "我已在游戏里装备右侧这组遗物",
        Foreground = Palette.Text,
        FontSize = 13,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new(0, 0, 14, 0)
    };
    private readonly TextBlock _status = Copy("", 13, Palette.Blue);
    private readonly Button _roleBtn, _bossBtn, _modeBtn, _manualBtn, _switchBtn, _confirmBtn;
    private static readonly Brush Ink = Palette.Brush("#0E151F"), Active = Palette.Brush("#23374B"),
        Positive = Palette.Brush("#92D6BE"), Clay = Palette.Brush("#F5AA95");
    private static readonly string[] Roles = [.. BuildGuide.Builds.Select(b => b.Role).Distinct()];

    internal BuildDeskWindow(LiveSettings? seed = null, IEnumerable<LiveOwned>? gear = null,
        OpeningRelicStore? store = null, Action<OpeningSelection>? apply = null, bool check = false, string? build = null, string observedBoss = "", bool rehearsal = false)
    {
        _observedBoss = observedBoss;
        _rehearsal = rehearsal;
        if (_rehearsal)
        {
            _equipped.Content = "模拟右侧这组遗物";
            _retain.Content = "沿用推演中的遗物";
        }
        _seed = seed ?? LiveSettings.Load();
        _store = store ?? OpeningRelicStore.Shared;
        _gear = gear?.ToArray() ?? [];
        _apply = apply;
        _character = Roles.Contains(_seed.Character) ? _seed.Character : Roles[0];
        _boss = _seed.Nightlord;
        _selectedStyle = _seed.PreferredBuild;
        _locked = _seed.BuildLocked && _selectedStyle.Length > 0;
        _team = _seed.TeamPlay;
        Title = "按遗物选流派  ·  黑夜君临助手";
        FontFamily = new("Microsoft YaHei UI");
        Background = Palette.Background; Foreground = Palette.Text;
        Width = Math.Min(1336, SystemParameters.WorkArea.Width);
        Height = Math.Min(872, SystemParameters.WorkArea.Height);
        MinWidth = 960; MinHeight = 565;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        if (check)
        {
            Width = 1320; Height = 852; ShowInTaskbar = false; ShowActivated = false;
            WindowStartupLocation = WindowStartupLocation.Manual; Left = Top = -16000;
        }
        try { _catalog = RelicVessels.Load(build); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        { _catalogError = ex.Message; }

        var root = new DockPanel { Margin = new(22, 17, 22, 15) };
        var bar = new DockPanel { Margin = new(0, 0, 0, 14) };
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _switchBtn = Command("攻略与视频", () => ToggleReading(!_reading));
        _manualBtn = Command("我的收藏", () => new RelicPlannerWindow(_store, _intent, _catalog) { Owner = this }.ShowDialog());
        if (!_rehearsal) tools.Children.Add(_manualBtn);
        tools.Children.Add(_switchBtn);
        DockPanel.SetDock(tools, Dock.Right); bar.Children.Add(tools);
        var heading = new StackPanel { Orientation = Orientation.Horizontal };
        heading.Children.Add(Copy("按遗物选流派", 24, Palette.Text, bold: true));
        _switchBtn.ToolTip = $"{Roles.Length} 名角色 · {BuildGuide.Builds.Length} 套打法 · {CommunityLibrary.Reading.Count} 条资料";
        bar.Children.Add(heading);
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);

        var filters = new DockPanel { Margin = new(0, 0, 0, 12) };
        _roleBtn = Command("", PickRole);
        _bossBtn = Command("", PickBoss);
        _modeBtn = Command("", () => { _changedParty = true; _team = !_team; Rebuild(); });
        foreach (var b in new[] { _roleBtn, _bossBtn, _modeBtn }) filters.Children.Add(b);
        var roleCompare = Command("比较所有角色", CompareRoles);
        roleCompare.ToolTip = "从现有遗物中找出各角色最适合开局的打法";
        filters.Children.Add(roleCompare);
        if (!_rehearsal)
        {
            var tryMap = Command("用这套推演", () => TryMap());
            tryMap.ToolTip = "用右侧组合在留存地图里试换武器，查看路线变化。不修改本局或收藏。目标清单只带入打法。";
            filters.Children.Add(tryMap);
        }
        filters.LastChildFill = false;
        DockPanel.SetDock(filters, Dock.Top); _planning.Children.Add(filters);
        var footer = new DockPanel { Margin = new(0, 14, 0, 0) };
        _confirmBtn = Command(_rehearsal ? "返回地图推演  →" : apply == null ? "带入本局计划  →" : "应用到本局  →", Apply, true);
        DockPanel.SetDock(_confirmBtn, Dock.Right); footer.Children.Add(_confirmBtn);
        DockPanel.SetDock(_equipped, Dock.Right); footer.Children.Add(_equipped);
        DockPanel.SetDock(_retain, Dock.Right); footer.Children.Add(_retain);
        DockPanel.SetDock(_lock, Dock.Right); footer.Children.Add(_lock);
        _lock.Click += (_, _) => SetLock(_lock.IsChecked == true);
        _equipped.Click += (_, _) => { if (_equipped.IsChecked == true) _retain.IsChecked = false; };
        _retain.Click += (_, _) => { if (_retain.IsChecked == true) _equipped.IsChecked = false; };
        footer.Children.Add(_status);
        DockPanel.SetDock(footer, Dock.Bottom); _planning.Children.Add(footer);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new() { Width = new(238) });
        grid.ColumnDefinitions.Add(new() { Width = new(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new() { Width = new(1.05, GridUnitType.Star) });
        void Column(int at, ScrollViewer scroll, Brush color)
        {
            var box = new Border
            {
                CornerRadius = new(10),
                Child = scroll,
                Background = color,
                Padding = new(at == 0 ? 10 : 16, 14, at == 0 ? 10 : 16, 10),
                Margin = new(0, 0, at == 2 ? 0 : 10, 0)
            };
            Grid.SetColumn(box, at); grid.Children.Add(box);
        }
        Column(0, Scroll(_branches), Ink);
        Column(1, _middleScroll = Scroll(_about), Ink);
        Column(2, _rightScroll = Scroll(_equipment), Palette.Panel);
        _planning.Children.Add(grid);
        BuildLibrary();
        var pages = new Grid();
        pages.Children.Add(_planning); pages.Children.Add(_library); pages.Children.Add(_comparison);
        _library.Visibility = Visibility.Collapsed;
        root.Children.Add(pages); Content = root;
        Reload();
        _store.Changed += Reload;
        Closed += (_, _) => { _comparisonVersion++; _store.Changed -= Reload; };
        if (check) Loaded += (_, _) => Dispatcher.BeginInvoke(RunChecks);
    }

    internal static ScrollViewer Scroll(UIElement panel) => new()
    {
        Content = panel,
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
    };
    internal static TextBlock Copy(string text, double size = 14, Brush? color = null, bool bold = false, bool right = false) =>
        new()
        {
            Text = text,
            FontSize = size,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            Foreground = color ?? Palette.Muted,
            VerticalAlignment = VerticalAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = right ? TextAlignment.Right : TextAlignment.Left,
            LineHeight = Math.Ceiling(size * 1.55)
        };
    internal static Border Line() => new() { Height = 1, Background = Palette.Line, Margin = new(0, 13, 0, 11) };
    internal static Button Command(string name, Action action, bool primary = false)
    {
        var btn = new Button
        {
            Content = name,
            Foreground = primary ? Palette.Background : Palette.Text,
            Background = primary ? Palette.Gold : Palette.Button,
            BorderThickness = new(0),
            Margin = new(0, 0, 7, 0),
            Padding = new(14, 8, 14, 8),
            FontWeight = primary ? FontWeights.Bold : FontWeights.Normal,
            Cursor = System.Windows.Input.Cursors.Hand
        };
        var box = new FrameworkElementFactory(typeof(Border));
        box.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
        box.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        box.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.ContentSourceProperty, "Content");
        presenter.SetValue(HorizontalAlignmentProperty, new TemplateBindingExtension(HorizontalContentAlignmentProperty));
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        box.AppendChild(presenter);
        btn.Template = new ControlTemplate(typeof(Button)) { VisualTree = box };
        btn.MouseEnter += (_, _) => btn.Opacity = .79;
        btn.MouseLeave += (_, _) => btn.Opacity = 1;
        btn.Click += (_, _) => action();
        return btn;
    }

    private static ControlTemplate OptionTemplate()
    {
        var box = new FrameworkElementFactory(typeof(Border));
        box.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        box.SetValue(Border.PaddingProperty, new TemplateBindingExtension(Control.PaddingProperty));
        var caption = new FrameworkElementFactory(typeof(ContentPresenter));
        caption.SetValue(ContentPresenter.ContentSourceProperty, "Header");
        box.AppendChild(caption);
        var template = new ControlTemplate(typeof(MenuItem)) { VisualTree = box };
        template.Triggers.Add(new Trigger
        {
            Property = MenuItem.IsHighlightedProperty,
            Value = true,
            Setters = { new Setter(BackgroundProperty, Active), new Setter(ForegroundProperty, Palette.Gold) }
        });
        return template;
    }

    private sealed record MenuEntry(string Text, Action Click, bool Selected = false);
    private static void Pick(Button target, IEnumerable<MenuEntry> options)
    {
        var menu = new ContextMenu
        {
            Placement = PlacementMode.Bottom,
            PlacementTarget = target,
            Background = Palette.Panel,
            Foreground = Palette.Text,
            BorderBrush = Palette.Line,
            MinWidth = target.ActualWidth,
            FontFamily = new("Microsoft YaHei UI"),
            FontSize = 14
        };
        foreach (var option in options)
        {
            var item = new MenuItem
            {
                Header = (option.Selected ? "✓   " : "     ") + option.Text,
                IsChecked = option.Selected,
                Padding = new(10, 7, 14, 7),
                Foreground = option.Selected ? Palette.Gold : Palette.Text,
                Background = option.Selected ? Active : Palette.Panel,
                Template = OptionTemplate()
            };
            AutomationProperties.SetName(item, option.Text);
            item.Click += (_, _) => option.Click();
            menu.Items.Add(item);
        }
        menu.Resources[SystemColors.MenuBrushKey] = Palette.Panel;
        menu.Resources[SystemColors.MenuTextBrushKey] = Palette.Text;
        menu.Resources[SystemColors.HighlightBrushKey] = Active;
        menu.Resources[SystemColors.HighlightTextBrushKey] = Palette.Gold;
        menu.IsOpen = true;
    }

    private void PickRole() => Pick(_roleBtn, Roles.Select(role => new MenuEntry(role, () => SelectRole(role), role == _character)));
    private void SelectRole(string role)
    {
        _character = role; _vesselName = ""; _selectedStyle = ""; _locked = false;
        Rebuild();
    }
    private static string BossName(string key) => key == "" ? "自动识别夜王" : key == "unknown" ? "夜王待定" :
        key + (BuildGuide.Lords.GetValueOrDefault(key) is { Length: > 0 } value ? "  ·  " + value : "");
    private void PickBoss() => Pick(_bossBtn, new[] { "", "unknown" }.Concat(BuildGuide.Lords.Keys)
        .Select(key => new MenuEntry(BossName(key), () => { _boss = key; Rebuild(); }, key == _boss)));

    private void Reload()
    {
        if (_comparison.Visibility == Visibility.Visible) CloseComparison();
        try { _collection = _store.Read(); _readError = ""; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException)
        { _readError = "读取收藏失败。" + ex.Message; _collection = new(); }
        _wishlist = _collection.Owned.IsEmpty;
        _pendingCount = 0;
        try { _pendingCount = _store.PendingReview(_collection).Length; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or JsonException)
        { if (_readError.Length == 0) _readError = "旧扫描记录无法读取，不计入推荐。"; }
        _manualBtn.Content = $"我的收藏  ·  {_collection.Owned.Length}" + (_pendingCount > 0 ? $"  /  待核对 {_pendingCount}" : "");
        _manualBtn.ToolTip = "查看、补录或纠正已见的普通遗物和槽色";
        Rebuild();
    }

    private void Rebuild()
    {
        _roleBtn.Content = _character + "    ▾";
        _bossBtn.Content = BossName(_boss) + "    ▾";
        _modeBtn.Content = _team ? "组队   ⇄" : "单人   ⇄";
        _modeBtn.ToolTip = "切换单人或组队，重新评估队友增益";
        var same = _seed.Character == _character;
        var matchup = _boss.Length == 0 ? _observedBoss : _boss;
        var snapshot = (same ? _seed : new LiveSettings()) with
        {
            Character = _character,
            Nightlord = matchup,
            PreferredBuild = "", BuildLocked = false, CollectionBuild = "",
            PreferredFamily = "",
            TeamPlay = _team
        };
        var held = same ? _gear : [];
        var baseline = BuildGuide.Rank(snapshot, held);
        _intent = new(baseline.Active.Spec, matchup, _team);
        _fits = _collection.Owned.IsEmpty ? [] :
            OpeningFit.Compare(_character, matchup, _team, spec => CurrentPlan(PlansFor(spec)));
        var manual = baseline.Ranked.FirstOrDefault(o => o.Spec.Name == _selectedStyle);
        if (manual == null) { _selectedStyle = ""; _locked = false; }
        var automatic = _fits.FirstOrDefault(f => f.Supported);
        _preference = manual?.Spec.Name ?? automatic?.Build.Name ?? "";
        _advice = _preference.Length == 0 ? baseline :
            BuildGuide.Rank(snapshot with { PreferredBuild = _preference, BuildLocked = _locked }, held);
        // Keep the chosen opening inspectable even when a held weapon warrants an immediate change.
        _intent = new(manual?.Spec ?? automatic?.Build ?? _advice.Active.Spec, matchup, _team);
        _plans = PlansFor(_intent.Build);
        _alternative = 0;
        RenderBranches(); RenderPick();
        _middleScroll.ScrollToTop(); _rightScroll.ScrollToTop();
    }

    private void RenderPick()
    {
        _retain.Visibility = KeepPrevious ? Visibility.Visible : Visibility.Collapsed;
        _retain.IsChecked = KeepPrevious;
        if (KeepPrevious) _retain.ToolTip = _seed.Opening!.Vessel + " · " + string.Join("、", _seed.Opening.Items.Select(i => i.Name)) + "。取消勾选可清除。";
        _equipped.IsChecked = false;
        _equipped.IsEnabled = !_wishlist && Chosen != null && !Plan.Vessel.Simulation;
        _equipped.Visibility = _wishlist ? Visibility.Collapsed : Visibility.Visible;
        _equipped.Foreground = _equipped.IsEnabled ? Palette.Text : Palette.Muted;
        _equipped.ToolTip = _rehearsal ? "仅用于这张地图的推演，不会带入实机。" : "只在这局按你的确认计算已装备遗物。助手不会自动装备或修改游戏。";
        _status.Text = _rehearsal ? "推演模式，只在当前截图里试配。" : _readError.Length > 0 ? _readError : _catalogError.Length > 0 ?
            _catalogError + " 可在收藏中手动设置槽色。" :
            (_advice.Switched ? _advice.PivotNote : _advice.Pinned ? "本局锁定" + _intent.Build.Name + "。" :
                "") +
            (KeepPrevious ? "取消保留可清除原配装。" : "");
        _lock.IsChecked = _locked;
        RenderAbout(); RenderEquipment();
    }

    private void SetLock(bool value)
    {
        _locked = value;
        if (value) _selectedStyle = _intent.Build.Name;
        // A lock changes the pivot policy, not the selected stones or consent.
        var previous = Chosen;
        var confirmed = _equipped.IsChecked;
        var keep = _retain.IsChecked;
        Rebuild();
        var index = previous == null ? -1 : Array.IndexOf(Plan.Sets, previous);
        if (index >= 0)
        {
            if (_alternative != index) ChooseSet(index);
            if (_equipped.IsEnabled) _equipped.IsChecked = confirmed;
        }
        if (KeepPrevious) _retain.IsChecked = keep;
    }

    private void TryMap(RehearsalPickup? pickup = null) =>
        new ExpeditionLabWindow(seed: pickup == null ? PreviewSeed() : TrialSeed(), pickup: pickup) { Owner = this }.ShowDialog();

    private LiveSettings TrialSeed() => PreviewSeed() with { PreferredBuild = _intent.Build.Name };

    // Produce a throwaway simulation. Never pass these simulated stones to Apply().
    private LiveSettings PreviewSeed() => new()
    {
        Character = _character, Nightlord = _intent.Nightlord, TeamPlay = _team,
        PreferredBuild = _preference, BuildLocked = _locked,
        Opening = !_wishlist && Chosen is { } set ? ConfirmedOpening.From(_character, set) : null
    };

    private OpeningSelection Selection() => new(_character, _boss, _preference, _team,
        !_wishlist && _equipped.IsChecked == true && Chosen != null && !Plan.Vessel.Simulation ? ConfirmedOpening.From(_character, Chosen) :
        KeepPrevious && _retain.IsChecked == true ? _seed.Opening : null, _changedParty, _locked,
        KeepPrevious && _retain.IsChecked == true ? _seed.Checklist : _wishlist || _rehearsal ? null : OpeningChecklist.For(_character, Chosen));

    private void Apply()
    {
        var choice = Selection();
        if (_apply != null) { _apply(choice); Close(); return; }
        var host = new LivePilotWindow(playMode: true);
        host.ApplyOpening(choice);
        if (Application.Current.MainWindow == this) Application.Current.MainWindow = host;
        host.Loaded += async (_, _) => await host.StartPlayAsync();
        host.Show();
        Close();
    }
}
