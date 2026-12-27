using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

// All hypothetical inventory, marks and choices live in this window only.
internal sealed partial class ExpeditionLabWindow : Window
{
    private sealed record Source(string Label, string FileName, string? Overview = null, bool? Team = null,
        int? Runes = null, int? Level = null, int? Flasks = null, string? Detail = null,
        bool KeyPickup = false, bool KeyHeld = false);
    private static string Field => Path.Combine(RepositoryPaths.FindRoot(), "local", "field-test");
    private readonly ComboBox _maps = new() { DisplayMemberPath = "Label", Width = 221 };
    private readonly ComboBox _role = new(), _boss = new(), _build = new(), _weapon = new(), _level = new(), _supply = new(), _second = new();
    private readonly Button _relics = ActionButton("按遗物选流派");
    private readonly CheckBox _lockBuild = Toggle("锁定倾向"), _shield = Toggle("保留初始盾");
    private readonly CheckBox _initialProperty = Toggle("初始武器附魔已生效");
    private ConfirmedOpening? _opening;
    private readonly TechniqueReview _techniques = new();
    private readonly HashSet<(string? Slot, string Label, string Technique)> _simulated = [];
    private bool _team;
    private readonly CheckBox _gaolAgreed = Toggle("模拟队伍约好打监牢");
    private readonly ComboBox _partyMode = new() { ItemsSource = new[] { "单人", "组队", "人数待确认" } };
    private readonly ComboBox _flasks = new() { ItemsSource = Enumerable.Range(0, 21).ToArray(), SelectedIndex = 3 };
    private readonly TextBox _wallet = new() { MaxLength = 7, ToolTip = "只填数字，留空表示余额未知" };
    private readonly Expander _situation = new() { Foreground = Palette.Blue, Margin = new(0, 0, 0, 8) };
    private bool _editedWallet, _editedFlasks, _editedLevel, _editedKey;
    private readonly CheckBox _gaolKey = Toggle(StoneswordKey.Name);
    private readonly UniformGrid _forks = new() { Columns = 3, Margin = new(0, 2, 0, 12), Visibility = Visibility.Collapsed };
    private readonly Button _miss = ActionButton("没找到"), _found = ActionButton("有钥匙"), _ready = ActionButton("整备后");
    private readonly CheckBox _runes = Toggle("卢恩够升级"), _low = Toggle("血量低"), _stone = Toggle("持有锻造石");
    private readonly TextBlock _status = Label("", 13), _summary = Label("", 16, Palette.Blue),
        _gaps = Label("", 14, Palette.Text), _tactic = Label("", 13), _hint = Label("", 14, Palette.Text);
    private readonly TextBlock _lead = Label("", 20, Palette.Gold), _difference = Label("", 13, Palette.Blue);
    private readonly StackPanel _steps = new();
    private readonly ExpeditionMap _map = new();
    private readonly Button _reset = ActionButton("恢复起终点");
    private readonly MapIconGuide _guide = MapIconGuide.Load() ?? MapIconGuide.Empty();
    private MapIconGuide.Direction? _source, _overview;
    private bool _partySelected;
    private LiveJourney? _route, _pending;
    private JourneyNeeds? _needs;
    private NormalizedPoint? _start;
    private string _portrait = "";
    private int _revision;
    private bool _changing;
    private ItemCatalog _catalog = ItemCatalog.Empty;

    internal ExpeditionLabWindow(bool check = false, LiveSettings? seed = null, RehearsalPickup? pickup = null)
    {
        Title = "地图推演  ·  黑夜君临助手";
        UseLayoutRounding = true;
        if (!SystemParameters.HighContrast)
            Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(
                "/NightreignCompanion.App;component/PlaySelectors.xaml", UriKind.Relative) });
        Width = Math.Min(1190, SystemParameters.WorkArea.Width);
        Height = Math.Min(850, SystemParameters.WorkArea.Height);
        MinWidth = 860; MinHeight = 610;
        FontFamily = new("Microsoft YaHei UI");
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = Palette.Background;
        Foreground = Palette.Text;
        if (check)
        {
            ShowActivated = false; ShowInTaskbar = false; Width = 1190; Height = 850;
            WindowStartupLocation = WindowStartupLocation.Manual; Left = Top = -16000;
        }
        var root = new DockPanel { Margin = new(24, 18, 24, 20) };
        var bar = new DockPanel { Margin = new(0, 0, 0, 14) };
        DockPanel.SetDock(bar, Dock.Top);
        var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(controls, Dock.Right);
        var open = ActionButton("打开地图截图");
        open.Click += async (_, _) =>
        {
            var dialog = new OpenFileDialog { Title = "选择原尺寸的完整游戏截图", Filter = "游戏截图|*.png;*.jpg;*.jpeg;*.bmp" };
            if (Directory.Exists(Field)) dialog.InitialDirectory = Field;
            if (dialog.ShowDialog(this) == true)
            {
                var added = new Source(Path.GetFileName(dialog.FileName), dialog.FileName);
                _maps.Items.Add(added);
                _changing = true; _maps.SelectedItem = added; _changing = false;
                await ReadMap(added);
            }
        };
        _reset.Click += (_, _) => { _pending = null; _start = null; _map.ResetViewport(); Replan(); };
        _maps.Margin = new(0, 0, 9, 0); _maps.VerticalAlignment = VerticalAlignment.Center;
        controls.Children.Add(_maps); controls.Children.Add(open); controls.Children.Add(_reset);
        bar.Children.Add(controls);
        var heading = Label("地图推演", 24, Palette.Text);
        heading.ToolTip = "模拟装备和进度只在这扇窗口有效。";
        bar.Children.Add(heading);
        root.Children.Add(bar);
        var foot = new DockPanel { Margin = new(0, 14, 0, 0) };
        var ring = new StackPanel { Orientation = Orientation.Horizontal };
        ring.Children.Add(_map.Mark); ring.Children.Add(_map.Restore);
        DockPanel.SetDock(ring, Dock.Right);
        foot.Children.Add(ring); foot.Children.Add(_status);
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(foot);

        var right = new StackPanel { Margin = new(18, 12, 18, 14) };
        var scroll = new ScrollViewer
        {
            Content = right,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var column = new Border { Child = scroll, Width = 401, Background = Palette.Panel, CornerRadius = new(8), Margin = new(18, 0, 0, 0) };
        DockPanel.SetDock(column, Dock.Right);
        root.Children.Add(column);
        foreach (var button in new[] { _miss, _found, _ready })
        {
            if (TryFindResource("ForkChoice") is Style style) button.Style = style;
            button.Margin = new(0, 0, button == _ready ? 0 : 5, 0);
            button.Click += (_, _) => ApplyFork(button);
            _forks.Children.Add(button);
        }
        right.Children.Add(_forks);
        right.Children.Add(_lead);
        right.Children.Add(_hint);
        right.Children.Add(_steps);
        right.Children.Add(Rule());
        right.Children.Add(_summary);
        right.Children.Add(_difference);
        right.Children.Add(_gaps);
        right.Children.Add(_tactic);
        right.Children.Add(Rule());
        var selectors = new UniformGrid { Columns = 2 };
        void FieldControl(string title, ComboBox picker)
        {
            var group = new StackPanel { Margin = new(0, 0, 9, 0) };
            group.Children.Add(Label(title, 12));
            picker.Margin = new(0, 4, 0, 8);
            group.Children.Add(picker);
            selectors.Children.Add(group);
        }
        FieldControl("角色", _role); FieldControl("夜王", _boss);
        FieldControl("等级", _level); FieldControl("开局倾向", _build);
        FieldControl("模拟武器", _weapon); FieldControl("第二件武器", _second);
        FieldControl("关键道具", _supply);
        _relics.Margin = new(0, 20, 10, 9);
        _relics.Click += (_, _) => RehearseRelics();
        selectors.Children.Add(_relics);
        right.Children.Add(selectors);
        var checks = new WrapPanel { Margin = new(0, 4, 0, 10) };
        _lockBuild.ToolTip = "锁定后即使拿到别的关键武器，也不会自动转型。";
        foreach (var item in new[] { _gaolKey, _gaolAgreed, _runes, _low, _stone, _lockBuild, _initialProperty, _shield })
        {
            item.Click += (_, _) => Replan();
            checks.Children.Add(item);
        }
        right.Children.Insert(right.Children.IndexOf(selectors), checks);
        right.Children.Add(_techniques);
        var situation = new UniformGrid { Columns = 3, Margin = new(0, 4, 0, 4) };
        foreach (var (title, input) in new (string, Control)[] { ("人数", _partyMode), ("剩余药瓶", _flasks), ("卢恩余额", _wallet) })
        {
            var field = new StackPanel { Margin = new(0, 0, 8, 0) };
            field.Children.Add(Label(title, 12));
            field.Children.Add(input);
            situation.Children.Add(field);
        }
        _situation.Content = situation;
        _situation.ToolTip = "推演假定初始主武器在主手，人数和药瓶可调整。";
        right.Children.Insert(right.Children.IndexOf(checks), _situation);

        _map.Picked += Pick;
        _map.Message += message => _status.Text = message;
        _map.BoundaryChanged += change =>
        {
            if (_source is null) return;
            // A static screenshot does not expire with wall time.
            _source = change with { NeedsBoundary = false, Player = _source.Player, Journey = change.Journey.WithEndpoint(-1) };
            _pending = change.Journey.Endpoint >= 0 ? change.Journey : null;
            Replan();
        };
        root.Children.Add(new Border { Child = _map, Background = Palette.Input, CornerRadius = new(8), ClipToBounds = true });
        Content = root;

        _changing = true;
        _role.ItemsSource = BuildGuide.Starters.Keys;
        _role.SelectedItem = seed?.Character ?? LiveSettings.Load().Character;
        if (_role.SelectedIndex < 0) _role.SelectedIndex = 0;
        _boss.ItemsSource = new[] { "跟随截图", "夜王待定" }.Concat(BuildGuide.Lords.Keys).ToArray(); _boss.SelectedIndex = 0;
        _level.ItemsSource = Enumerable.Range(1, 15).Select(i => i + " 级").ToArray(); _level.SelectedIndex = 0;
        _supply.ItemsSource = new[] { "无" }.Concat(BuildGuide.Supplies.Keys).ToArray(); _supply.SelectedIndex = 0;
        ResetLoadout();
        if (seed != null) SeedRehearsal(seed, pickup);
        _editedLevel = seed?.CurrentLevel != null;
        _editedKey = seed?.Kit.Contains(StoneswordKey.Name) == true;
        _gaolKey.Click += (_, _) => _editedKey = true;
        if (!_partySelected) _partyMode.SelectedIndex = 2;
        _changing = false;
        _partyMode.SelectionChanged += (_, _) =>
        {
            if (_changing) return;
            _partySelected = true;
            _team = _partyMode.SelectedIndex == 1;
            _gaolAgreed.IsChecked = false;
            Replan();
        };
        _flasks.SelectionChanged += (_, _) => { if (!_changing) { _editedFlasks = true; Replan(); } };
        _wallet.TextChanged += (_, _) => { if (!_changing) { _editedWallet = true; Replan(); } };
        _level.SelectionChanged += (_, _) => { if (!_changing) { _editedLevel = true; FillWallet(_maps.SelectedItem as Source); } };
        _role.SelectionChanged += (_, _) => { if (!_changing) { ResetLoadout(); Replan(); } };
        foreach (var box in new[] { _boss, _build, _weapon, _second, _level, _supply })
            box.SelectionChanged += (_, _) => Replan();
        _maps.SelectionChanged += async (_, _) => { if (!_changing && _maps.SelectedItem is Source s) await ReadMap(s); };
        Loaded += async (_, _) =>
        {
            _catalog = await Task.Run(RehearsalPickup.ReadCatalog);
            if (!IsLoaded) return;
            _changing = true;
            foreach (var source in ReplayMaps()) _maps.Items.Add(source);
            if (_maps.Items.Count > 0)
            {
                var pickupMap = _maps.Items.OfType<Source>().LastOrDefault(s => s.KeyPickup);
                if (!check && pickupMap != null && seed == null) _maps.SelectedItem = pickupMap;
                else _maps.SelectedIndex = 0;
            }
            _changing = false;
            if (_maps.SelectedItem is Source s) await ReadMap(s);
            else Replan();
            if (check) await RunChecksAsync();
        };
    }

    private static Button ActionButton(string text) => new() { Content = text, Margin = new(0, 0, 8, 0) };
    private static CheckBox Toggle(string text) => new() { Content = text, Margin = new(0, 0, 16, 5), Foreground = Palette.Text, FontSize = 13 };
    private static Border Rule() => new() { Height = 1, Background = Palette.Line, Margin = new(0, 6, 0, 10) };
    private static TextBlock Label(string text, double size, Brush? color = null) => new()
    {
        Text = text,
        Foreground = color ?? Palette.Muted,
        FontSize = size,
        FontWeight = size > 16 ? FontWeights.SemiBold : FontWeights.Normal,
        TextWrapping = TextWrapping.Wrap,
        Margin = new(0, 3, 0, 4)
    };
    private void ResetLoadout()
    {
        var prior = _changing;
        _changing = true;
        var branches = BuildGuide.Builds.Where(b => b.Role == (string)_role.SelectedItem).ToArray();
        _build.ItemsSource = new[] { "自动推荐" }.Concat(branches.Select(b => b.Name)).ToArray();
        var options = BuildGuide.AvailableWeapons((string)_role.SelectedItem);
        var initial = BuildGuide.StartingShield((string)_role.SelectedItem);
        _shield.IsChecked = initial.Length > 0;
        _shield.Visibility = initial.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _shield.Content = "保留" + initial;
        var drops = options.Keys.Where(k => k != initial).ToArray();
        _weapon.ItemsSource = new[] { "初始武器" }.Concat(drops).ToArray();
        _weapon.ToolTip = initial.Length > 0 ? $"推演保留初始的{initial}，也可以手动移除。" : "从初始武器开始，试一件新装备。";
        _second.ItemsSource = new[] { "无" }.Concat(drops).ToArray();
        _second.SelectedIndex = 0; _supply.SelectedIndex = 0;
        _opening = null; _initialProperty.IsChecked = false; _lockBuild.IsChecked = false;
        _simulated.Clear();
        _build.SelectedIndex = 0; _weapon.SelectedIndex = 0;
        _changing = prior;
    }
    private static List<Source> ReplayMaps()
    {
        var result = new List<Source>();
        try
        {
            var report = Path.Combine(Field, "overlay-replay.json");
            if (!File.Exists(report) || new FileInfo(report).Length > 16_000_000) return result;
            using var json = JsonDocument.Parse(File.ReadAllBytes(report));
            var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in json.RootElement.EnumerateArray())
            {
                if (!entry.TryGetProperty("scene", out var type) || type.GetString() != "Map" ||
                    !entry.TryGetProperty("name", out var value) || value.GetString() is not { } file ||
                    file != Path.GetFileName(file) || file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                    !file.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || !File.Exists(Path.Combine(Field, file))) continue;
                if (!known.Add(file)) continue;
                var parent = entry.TryGetProperty("overview", out var anchor) && anchor.ValueKind == JsonValueKind.String &&
                    anchor.GetString() is { } parentName && parentName != file && known.Contains(parentName)
                    ? Path.Combine(Field, parentName) : null;
                bool? team = entry.TryGetProperty("party", out var size) && size.ValueKind == JsonValueKind.Number &&
                    size.TryGetInt32(out var n) && n is >= 1 and <= 3 ? n > 1 : null;
                var ring = entry.TryGetProperty("circle", out var c) && c.ValueKind == JsonValueKind.Object &&
                    c.TryGetProperty("Blue", out var blue) && blue.ValueKind == JsonValueKind.False;
                var label = ring ? "缩圈" : "全图";
                if (entry.TryGetProperty("registered", out var transform) && transform.ValueKind == JsonValueKind.Object &&
                    transform.TryGetProperty("Scale", out var zoom) && zoom.TryGetDouble(out var scale) && scale > 1.15) label = $"放大 ×{scale:0.0}" + (ring ? " · 白圈" : "");
                static int? Number(JsonElement item, string key, int max) =>
                    item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var field) &&
                    field.ValueKind == JsonValueKind.Number && field.TryGetInt32(out var value) &&
                    value >= 0 && value <= max ? value : null;
                entry.TryGetProperty("needs", out var needs);
                var hasKey = entry.TryGetProperty("carried", out var held) && held.ValueKind == JsonValueKind.Array &&
                    held.EnumerateArray().Any(i => i.ValueKind == JsonValueKind.String && i.GetString() == StoneswordKey.Name);
                var acquired = hasKey && entry.TryGetProperty("keyEvidence", out var evidence) &&
                    evidence.ValueKind == JsonValueKind.String && evidence.GetString() == "pickup";
                var detail = parent == null ? null : result.LastOrDefault(s => s.Overview == parent && s.Label.Contains("放大"))?.FileName;
                var title = acquired ? "拾取石剑钥匙" : label;
                result.Add(new($"地图 {result.Count + 1}  ·  {title}", Path.Combine(Field, file), parent, team,
                    Number(entry, "runes", 9999999), Number(needs, "Level", 15), Number(needs, "Flasks", 20),
                    detail, acquired, hasKey));
                if (result.Count == 12) break;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException or JsonException) { }
        return result;
    }


    // Compare one fork on the very same map without changing gear, role,
    // marks, health, party size or any input to live play. A hypothetical
    // change in level must not spend or reuse the observed rune balance.
    private void ApplyFork(Button button)
    {
        if (_changing || _source == null || _maps.SelectedItem is not Source { KeyPickup: true, Level: int observed }) return;
        _changing = true;
        var level = button == _ready ? Math.Max(observed + 1, _team ? 3 : 4) : observed;
        _level.SelectedIndex = Math.Min(level, 15) - 1;
        _gaolKey.IsChecked = button != _miss;
        _editedKey = _editedLevel = _editedWallet = false;
        _runes.IsChecked = false;
        FillWallet(_maps.SelectedItem as Source);
        _changing = false;
        Replan();
    }

    private void ShowForks(JourneyNeeds needs)
    {
        if (_source == null || _maps.SelectedItem is not Source { KeyPickup: true, Level: int level } || level >= (_team ? 3 : 4))
        {
            _forks.Visibility = Visibility.Collapsed;
            return;
        }
        _forks.Visibility = Visibility.Visible;
        _miss.Content = $"{level}级 · 没找到";
        _found.Content = $"{level}级 · 已拿";
        _ready.Content = $"{needs.GaolLevel}级 · 已拿";
        _miss.ToolTip = "同一地点没拿到石剑钥匙，看下一站。";
        _found.ToolTip = "恢复拾取石剑钥匙时的等级和卢恩。";
        _ready.ToolTip = "模拟达到建议挑战等级。余额未知，仍需确认圈线、武器和药瓶。";
        var selected = needs.Level == level ? needs.HasStoneswordKey ? _found : _miss :
            needs.Level == needs.GaolLevel && needs.HasStoneswordKey ? _ready : null;
        foreach (var option in new[] { _miss, _found, _ready })
        {
            var active = option == selected;
            option.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            option.Foreground = SystemParameters.HighContrast ? SystemColors.ControlTextBrush : active ? Palette.Gold : Palette.Text;
            option.BorderBrush = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : active ? Palette.Gold : Palette.Line;
            option.Background = SystemParameters.HighContrast ? SystemColors.ControlBrush : active ? Palette.Brush("#362F24") : Palette.Input;
        }
    }

    private void FillWallet(Source? source)
    {
        if (_editedWallet) return;
        var wasChanging = _changing;
        _changing = true;
        _wallet.Text = source != null && source.Level == _level.SelectedIndex + 1 ? source.Runes?.ToString() ?? "" : "";
        _changing = wasChanging;
    }

    private async Task ReadMap(Source source)
    {
        var revision = ++_revision;
        _portrait = "";
        _pending = null; _start = null; _source = _overview = null; _map.ShowFrame(null);
        _changing = true;
        _gaolAgreed.IsChecked = false;
        if (!_partySelected)
        {
            _team = source.Team == true;
            _partyMode.SelectedIndex = source.Team switch { true => 1, false => 0, _ => 2 };
        }
        if (!_editedFlasks) _flasks.SelectedIndex = source.Flasks ?? 3;
        if (!_editedLevel) _level.SelectedIndex = source.Level is >= 1 and <= 15 ? source.Level.Value - 1 : 0;
        if (!_editedKey) _gaolKey.IsChecked = source.KeyHeld;
        FillWallet(source);
        _changing = false;
        Replan();
        _status.Text = "正在定位本人、据点和圈线…";
        try
        {
            var result = await Task.Run(() =>
            {
                static PixelFrame ReadFrame(string path, long sequence)
                {
                    using var stream = File.OpenRead(path);
                    if (stream.Length > 40_000_000) throw new InvalidDataException();
                    var image = BitmapFrame.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnDemand);
                    var w = image.PixelWidth; var h = image.PixelHeight;
                    if (h < 540 || h > 4320 || Math.Abs((double)w / h - 16d / 9) > .03) throw new InvalidDataException();
                    var encoded = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
                    var pixels = new byte[checked(w * h * 4)];
                    encoded.CopyPixels(pixels, w * 4, 0);
                    return new PixelFrame(w, h, w * 4, pixels, sequence, DateTimeOffset.UtcNow,
                        new("rehearsal", "local-map", Environment.ProcessId, w, h));
                }
                MapIconGuide.Direction? overview = null;
                string boss = "";
                if (source.Overview != null)
                {
                    var full = ReadFrame(source.Overview, 1);
                    overview = _guide.Observe(full);
                    boss = _guide.Symbols.IdentifyBoss(full);
                }
                var frame = ReadFrame(source.FileName, 3);
                var direction = _guide.Observe(frame, overview);
                if (direction == null && overview != null && source.Detail != null)
                {
                    var intermediate = _guide.Observe(ReadFrame(source.Detail, 2), overview);
                    if (intermediate != null) direction = _guide.Observe(frame, intermediate);
                }
                if (direction == null && overview != null)
                {
                    overview = null; boss = "";
                    direction = _guide.Observe(frame);
                }
                if (boss.Length == 0) boss = _guide.Symbols.IdentifyBoss(frame);
                return (Image: LivePilotWindow.Bitmap(frame), Map: direction, Boss: boss, Overview: overview);
            });
            if (revision != _revision || !IsLoaded) return;
            _map.ShowFrame(result.Image);
            _source = result.Map;
            _overview = result.Overview;
            _portrait = result.Boss;
            Replan();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException
            or FormatException or NotSupportedException or System.Runtime.InteropServices.COMException)
        {
            if (revision == _revision) _status.Text = "无法读取这张图。请选择 16∶9 的完整游戏地图截图，分辨率为 540p 至 4320p。";
        }
    }

    private void Pick(NormalizedPoint p, bool end)
    {
        if (!MapViewLandmarks.Panel.Contains(p) || _source is null) return;
        if (end)
        {
            var choice = (_source with { PlayerVisible = _source.PlayerVisible || _start != null }).ChooseEndpoint(p);
            if (choice is null) { _status.Text = "请在当前安全圈里选一个终点。"; return; }
            _pending = choice;
        }
        else _start = _source.ToReference(p);
        Replan();
    }

    private void SeedRehearsal(LiveSettings seed, RehearsalPickup? pickup)
    {
        var previous = _changing;
        _changing = true;
        ApplyRehearsal(new(seed.Character, seed.Nightlord, seed.PreferredBuild.Length > 0 ? seed.PreferredBuild : seed.CollectionBuild,
            seed.TeamPlay, seed.Opening, PartyChosen: seed.PartyKnown, Locked: seed.BuildLocked));
        if (seed.CurrentLevel is >= 1 and <= 15) _level.SelectedIndex = seed.CurrentLevel.Value - 1;
        _shield.IsChecked = BuildGuide.StartingShield(seed.Character).Length > 0;
        _gaolKey.IsChecked = seed.Kit.Contains(StoneswordKey.Name);
        ApplyPickup(pickup ?? new());
        _changing = previous;
        Replan();
    }

    private void ApplyPickup(RehearsalPickup pickup)
    {
        var previous = _changing;
        _changing = true;
        _weapon.SelectedIndex = Math.Max(0, _weapon.Items.IndexOf(pickup.Weapon));
        _second.SelectedIndex = Math.Max(0, _second.Items.IndexOf(pickup.Second));
        _supply.SelectedIndex = Math.Max(0, _supply.Items.IndexOf(pickup.Supply));
        _simulated.Clear();
        if (pickup.Technique.Length > 0 && _role.SelectedItem is string role)
            foreach (var item in pickup.Inventory(role, ItemCatalog.Empty))
                foreach (var technique in item.Techniques)
                    _simulated.Add((item.SlotId, BuildGuide.Label(item.Weapon), technique));
        _changing = previous;
        Replan();
    }

    private LiveOwned[] SimulateInventory(string role)
    {
        string Picked(ComboBox picker) => picker.SelectedIndex > 0 ? (string)picker.SelectedItem : "";
        var pickup = new RehearsalPickup(Picked(_weapon), Picked(_second));
        var bag = pickup.Inventory(role, _catalog, _initialProperty.IsChecked == true && _opening?.Role == role ? InitialProperty() : "");
        if (_shield.IsChecked == false && BuildGuide.StartingShield(role).Length > 0)
            bag = bag.Where(o => o.SlotId != "list-1").ToArray();
        // Only this isolated exercise starts with the starter in the main hand.
        if (bag.Length > 0 && bag[0].SlotId == "list-0") bag[0] = bag[0] with { Position = "主手" };
        _simulated.RemoveWhere(k => !bag.Any(o => o.SlotId == k.Slot && BuildGuide.Label(o.Weapon) == k.Label));
        for (int i = 0; i < bag.Length; i++)
            foreach (var k in _simulated.Where(k => k.Slot == bag[i].SlotId))
                bag[i] = bag[i].WithTechnique(k.Technique, true);
        return bag;
    }

    private string InitialProperty() => _opening?.Traits.Select(id => CommunityLibrary.Traits[id].StartingAffinity)
        .FirstOrDefault(t => t.Length > 0) ?? "";

    private void RehearseRelics()
    {
        if (_role.SelectedItem is not string role) return;
        var seed = RehearsalSettings(role);
        new BuildDeskWindow(seed with { Nightlord = _boss.SelectedIndex == 0 ? "" : seed.Nightlord }, SimulateInventory(role),
            apply: ApplyRehearsal, observedBoss: _portrait, rehearsal: true, build: _catalog.Build)
        { Owner = this }.ShowDialog();
    }

    private void ApplyRehearsal(OpeningSelection plan)
    {
        var changing = _changing;
        _changing = true;
        if (!Equals(_role.SelectedItem, plan.Role))
        {
            _role.SelectedItem = plan.Role;
            ResetLoadout();
        }
        if (!Equals(_opening, plan.Confirmed)) _initialProperty.IsChecked = false;
        _opening = plan.Confirmed;
        if (plan.PartyChosen)
        {
            _partySelected = true;
            _team = plan.Team;
            _partyMode.SelectedIndex = _team ? 1 : 0;
            _gaolAgreed.IsChecked = false;
        }
        _boss.SelectedIndex = plan.Nightlord switch { "" => 0, "unknown" => 1, _ => _boss.Items.IndexOf(plan.Nightlord) };
        _build.SelectedIndex = Math.Max(0, _build.Items.IndexOf(plan.Preference));
        _lockBuild.IsChecked = plan.Locked && _build.SelectedIndex > 0;
        _changing = changing;
        Replan();
    }

    private LiveSettings RehearsalSettings(string role)
    {
        var options = new LiveSettings
        {
            Character = role,
            Nightlord = _boss.SelectedIndex switch { 0 => _portrait, 1 => "unknown", _ => (string)_boss.SelectedItem },
            PreferredBuild = _build.SelectedIndex > 0 ? (string)_build.SelectedItem : "",
            BuildLocked = _build.SelectedIndex > 0 && _lockBuild.IsChecked == true,
            CurrentLevel = _level.SelectedIndex + 1,
            Opening = _opening,
            TeamPlay = _team,
            PartyKnown = _partyMode.SelectedIndex is 0 or 1,
            GaolAgreed = _team && _gaolAgreed.IsChecked == true
        };
        var kit = options.Kit;
        if (_runes.IsChecked == true) kit = kit.Add(BuildGuide.Materials[2]);
        if (_stone.IsChecked == true) kit = kit.Add(BuildGuide.Materials[0]);
        if (_gaolKey.IsChecked == true) kit = kit.Add(StoneswordKey.Name);
        if (_supply.SelectedIndex > 0) kit = kit.Add((string)_supply.SelectedItem);
        return options with { Kit = kit };
    }

    // The same location, circle, endpoint, wallet and opening isolate the effect
    // of the hypothetical pickups. Never observe an arrival on the comparison.
    private void CompareStartingGear(MapIconGuide.Direction basis, LiveJourney plan, LiveSettings settings,
        LiveOwned[] gear, JourneyNeeds current, DateTimeOffset at)
    {
        if (!basis.PlayerVisible || basis.NeedsBoundary || !plan.HasNext || plan.Returning || current.Recovery ||
            _weapon.SelectedIndex <= 0 && _second.SelectedIndex <= 0 && _supply.SelectedIndex <= 0) return;
        var start = gear.Where(o => BuildGuide.IsStartingKit(settings.Character, o.Weapon)).ToArray();
        var original = _supply.SelectedIndex > 0
            ? settings with { Kit = settings.Kit.Remove((string)_supply.SelectedItem) } : settings;
        var advice = BuildGuide.Rank(original, start);
        var earlier = JourneyNeeds.FromBuild(original, advice, start.Length > 0, advice.Active.HasFamily,
            current.Level, current.Flasks, current.LowHealth) with
        {
            Runes = current.Runes, EstimatedLevel = current.EstimatedLevel, CanLevel = current.CanLevel
        };
        var before = basis.Plan(earlier, at, observe: false).Journey;
        if (!before.HasNext || before.Returning) return;
        var old = before.Steps[0];
        var now = plan.Steps[0];
        var delta = old.Name != now.Name ? $"首站由{old.Name}改为{now.Name}。" :
            old.Index != now.Index ? $"首站换到另一处{now.Name}。" :
            old.Action != now.Action ? $"仍去{now.Name}，从「{old.Action}」改为「{now.Action}」。" :
            earlier.Target != current.Target ? $"仍去{now.Name}，升级目标从{earlier.Target}级改到{current.Target}级。" :
            earlier.CounterGoal != current.CounterGoal ? $"仍去{now.Name}，{earlier.CounterGoal}对策已备。" :
            earlier.BuildName != current.BuildName || earlier.NeedKey != current.NeedKey ? $"仍先去{now.Name}{now.Action}。" : "";
        if (delta.Length == 0) return;
        _difference.Text = "对照初始装备   " + delta;
        _difference.ToolTip = "相同起点、圈线和补给下的原路线\n" +
            string.Join(" → ", before.Steps.Select(s => s.Name + " · " + s.Action));
        _difference.Visibility = Visibility.Visible;
    }

    private void Replan()
    {
        if (_changing || _role.SelectedItem is not string role) return;
        _relics.Content = _opening != null ? "已模拟 " + _opening.Items.Length + " 件遗物" : "按遗物选流派";
        _lockBuild.Visibility = _build.SelectedIndex > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_build.SelectedIndex <= 0) _lockBuild.IsChecked = false;
        var tag = InitialProperty();
        _initialProperty.Visibility = tag.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _initialProperty.Content = "初始武器已附加" + tag;
        _gaolAgreed.Visibility = _team && _gaolKey.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (_gaolAgreed.Visibility != Visibility.Visible) _gaolAgreed.IsChecked = false;
        var options = RehearsalSettings(role);
        var gear = SimulateInventory(role);
        _techniques.Sync(role, gear, true, true, (item, technique, value) =>
        {
            var key = (item.SlotId, BuildGuide.Label(item.Weapon), technique);
            if (value) _simulated.Add(key); else _simulated.Remove(key);
            Replan();
        });
        var advice = BuildGuide.Rank(options, gear);
        var needs = JourneyNeeds.FromBuild(options, advice, ExpeditionBuild.HasAttack(gear, options.CurrentLevel), advice.Active.HasFamily,
            options.CurrentLevel, _flasks.SelectedIndex, _low.IsChecked == true);
        _wallet.IsEnabled = !needs.CanLevel;
        bool valid = _wallet.Text.Length is > 0 and <= 7 && _wallet.Text.All(char.IsAsciiDigit);
        int? balance = !needs.CanLevel && valid && int.TryParse(_wallet.Text, out var amount) ? amount : null;
        bool enough = RuneBudget.EstimateGap(needs.Level, balance) == 0;
        needs = needs with { Runes = balance, EstimatedLevel = enough, CanLevel = needs.CanLevel || enough };
        var funds = _runes.IsChecked == true ? "已勾选够升级" : balance.HasValue ? $"{balance:N0} 卢恩" :
            _wallet.Text.Length == 0 ? "卢恩未知" : "余额请填数字";
        _situation.Header = _partyMode.SelectedItem + $"   ·   药瓶 {needs.Flasks}   ·   " + funds;
        _needs = needs;
        ShowForks(needs);
        _summary.Text = advice.Label + "  ·  " + needs.Objective;
        _gaps.Text = needs.Readiness;
        var use = ExpeditionBuild.Loadout(advice, gear, options.CurrentLevel);
        _tactic.Text = advice.PivotNote + (gear.Length > 1 && use.Length > 0 ? use : advice.Active.Spec.Tactic);
        _steps.Children.Clear();
        _difference.Visibility = Visibility.Collapsed;
        _difference.Text = "";
        _difference.ToolTip = null;
        _lead.Visibility = Visibility.Collapsed;
        _reset.IsEnabled = _pending is not null || _start is not null;
        if (_source is null)
        {
            _route = null;
            _map.ShowPlan(null, _revision);
            _hint.Text = !_map.HasImage ? "打开截图后会在这里列出每一站。" : "未能定位本人或地点。请换用默认缩放、本人标记清楚的地图。";
            _status.Text = "选择一张 16∶9 的完整游戏地图截图。文件留在本机。";
            return;
        }
        var origin = _start ?? _source.ReferencePlayer;
        var at = DateTimeOffset.UtcNow;
        var basis = _source with { Player = _source.Mapping.Apply(origin), ReferencePlayer = origin,
            PlayerVisible = _start != null || _source.PlayerVisible, Journey = _pending ?? _source.Journey };
        if (!needs.HasStoneswordKey && _maps.SelectedItem is Source { KeyPickup: true } && _source.PlayerVisible)
        {
            var missed = _source.Journey.Nearby(_source.ReferencePlayer);
            if (missed >= 0 && _source.Journey.Points[missed].Kind is PoiKind.GreatChurch or PoiKind.Fort)
                basis = basis with { Journey = basis.Journey.Mark(missed, LiveJourney.SearchedWithoutKey) };
        }
        if (!basis.PlayerVisible && _overview != null)
        {
            var original = _overview.Plan(needs, at, observe: false).Journey;
            var updated = basis.BoundaryNotice.Length > 0;
            var removed = original.Steps.FirstOrDefault(s => s.Index >= 0 && basis.Journey.Circle?.Contains(s.Point) == false);
            basis = basis with
            {
                Journey = updated ? basis.Journey : original with { Points = basis.Journey.Points },
                PreviousStops = original.Steps,
                BoundaryNotice = updated && removed != null ? removed.Name + "已在圈外，先别绕过去。" : basis.BoundaryNotice
            };
        }
        var direction = basis.Plan(needs, at, observe: false);
        var plan = direction.Journey;
        _route = plan;
        CompareStartingGear(basis, plan, options, gear, needs, at);
        _map.ShowPlan(direction, _revision);
        if (plan.HasNext)
        {
            _lead.Text = direction.Lead;
            _lead.Visibility = Visibility.Visible;
            for (int i = 0; i < plan.Steps.Length; i++)
            {
                var step = plan.Steps[i];
                var row = new DockPanel { Margin = new(0, 3, 0, 3), ToolTip = step.Guidance };
                var tint = i == 0 ? Palette.Gold : Palette.Blue;
                var name = Label($"{i + 1}     {direction.StopLabel(step)}", 14, tint);
                name.Width = 132;
                row.Children.Add(name);
                row.Children.Add(Label(step.Action, 14, i == 0 ? Palette.Text : Palette.Muted));
                _steps.Children.Add(row);
                name.ToolTip = step.Guidance;
            }
        }
        _hint.Text = direction.PlayerVisible ? direction.Guidance :
            (direction.BoundaryNotice.Length > 0 ? direction.BoundaryNotice : "这张图没有玩家标记，编号沿用同局全图的推演。") +
            "左键指定模拟起点，或切回全图。";
        if (direction.Task is { } task)
        {
            _lead.Text = task.Heading + "   " + task.Action;
            _lead.Visibility = Visibility.Visible;
            _hint.Text = task.Branch + "\n" + task.Reason;
        }
        _status.Text = "左键改起点    右键选终点    滚轮缩放    中键拖动或双击复原";
        _status.ToolTip = (plan.Endpoint >= 0 ? "已指定终点" : "自动选路") + " · " +
            _source.Journey.Points.Length + " 个已识别地点。连线表示顺序，实际通路看地形。";
    }
}
