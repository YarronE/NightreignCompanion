using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using NightreignCompanion.Core;
using NightreignCompanion.Vision;
using static NightreignCompanion.App.BuildDeskWindow;

namespace NightreignCompanion.App;

internal sealed partial class RelicPlannerWindow : Window
{
    private readonly OpeningRelicStore _store;
    private readonly RelicIntent? _intent;
    private readonly RelicCatalog? _catalog;
    private OpeningRelics _state = new();
    internal OpeningRelics DisplayedState => _state;
    private RelicIntent Context => _intent ?? new(BuildGuide.Builds.First(b => b.Role == (BuildGuide.Starters.ContainsKey(_state.Character)
        ? _state.Character : "追踪者")), "", false);
    private readonly ComboBox _name = new() { IsEditable = true, IsTextSearchEnabled = true, MaxDropDownHeight = 330 },
        _color = new() { Width = 94 };
    private readonly ComboBox[] _slots = [new(), new(), new()];
    private readonly StackPanel _items = new(), _matches = new();
    private readonly TextBox _filter = Field("搜索收藏"), _lookup = Field("搜索可录入的词条"), _effects = Field("手动核对每行完整词条", 902);
    private readonly TextBlock _count = Copy("", 17, Palette.Text, true), _status = Copy("", 13, Palette.Gold),
        _goal = Copy("", 13, Palette.Blue), _note = Copy("", 13), _selected = Copy("", 17, Palette.Text, true);
    private readonly Button _save, _remove;
    private OwnedRelic? _editing, _reviewing;
    private OwnedRelic[] _pending = [];
    private readonly Button _review;
    private bool _showReview;
    private bool _loading;
    private static readonly string[] Colors = ["待确认", "红", "蓝", "黄", "绿", "通用"];
    private static TextBox Field(string label, int limit = 100)
    {
        var box = new TextBox
        {
            MaxLength = limit,
            FontSize = 14,
            Foreground = Palette.Text,
            Background = Palette.Background,
            CaretBrush = Palette.Gold,
            BorderBrush = Palette.Line,
            Padding = new(8, 5, 8, 5),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(box, label);
        return box;
    }

    internal RelicPlannerWindow(OpeningRelicStore? store = null, RelicIntent? intent = null, RelicCatalog? catalog = null, GuideReference? draft = null)
    {
        _store = store ?? OpeningRelicStore.Shared;
        _intent = intent;
        _catalog = catalog;
        Title = "我的收藏  ·  黑夜君临助手";
        Width = Math.Min(1110, SystemParameters.WorkArea.Width);
        Height = Math.Min(825, SystemParameters.WorkArea.Height);
        MinWidth = 810; MinHeight = 575;
        Background = Palette.Background; Foreground = Palette.Text; FontFamily = new("Microsoft YaHei UI");
        WindowStartupLocation = WindowStartupLocation.CenterOwner; UseLayoutRounding = true;
        try { _state = View(_store.Read()); ReadReview(); }
        catch (Exception ex) when (StorageError(ex)) { _status.Text = "本地配置未加载。" + ex.Message; }

        var root = new StackPanel { Margin = new(22, 14, 22, 12) };
        var header = new DockPanel();
        var back = Command("返回流派与遗物  →", Close);
        DockPanel.SetDock(back, Dock.Right); header.Children.Add(back);
        header.Children.Add(Copy("我的收藏    ", 23, Palette.Text, true));
        header.Children.Add(_goal);
        root.Children.Add(header);
        var columns = new Grid { Margin = new(0, 12, 0, 4) };
        columns.ColumnDefinitions.Add(new() { Width = new(.89, GridUnitType.Star) });
        columns.ColumnDefinitions.Add(new());
        var left = Pane(0, columns);
        var row = new DockPanel();
        var add = Command("＋  新增", () => SelectItem(null));
        DockPanel.SetDock(add, Dock.Right); row.Children.Add(add);
        _review = Command("待核对", ToggleReview);
        _review.ToolTip = "上次扫描的过期记录。请逐件核对，确认前不会参与试配。";
        DockPanel.SetDock(_review, Dock.Right); row.Children.Add(_review); row.Children.Add(_count);
        left.Children.Add(row);
        left.Children.Add(Copy("按名称、颜色或词条查找", 13));
        _filter.Margin = new(0, 4, 0, 6);
        left.Children.Add(_filter);
        var owned = Scroll(_items);
        owned.Height = Math.Clamp(Height - 475, 220, 390);
        left.Children.Add(owned);
        left.Children.Add(Line());
        left.Children.Add(Copy("当前角色的普通槽", 15, Palette.Text, true));
        var slots = new WrapPanel { Margin = new(0, 7, 0, 6) };
        for (var i = 0; i < 3; i++)
        {
            var selector = _slots[i];
            selector.ItemsSource = Colors; selector.Width = 75;
            selector.Margin = new(0, 0, 7, 0); selector.Padding = new(6);
            AutomationProperties.SetName(selector, "槽 " + (i + 1));
            slots.Children.Add(selector);
        }
        slots.Children.Add(Command("记录槽色", SaveSlots));
        left.Children.Add(slots);
        left.Children.Add(Copy("先查看供具，再逐件打开遗物详情。换局后可在「待核对」里找回上次的记录。", 12));
        var scan = Command("重新扫描", () =>
        {
            if (MessageBox.Show(this, "清空已扫描的遗物、待核对记录和槽色？手动记录会保留。", "重新扫描", MessageBoxButton.OKCancel) == MessageBoxResult.OK)
                TrySave(() => _store.BeginScan(), "已清空自动记录。");
        });
        scan.Margin = new(0, 6, 0, 0); left.Children.Add(scan);
        var right = Pane(1, columns);
        right.Children.Add(_selected);
        right.Children.Add(Copy("输入实物名，或从下拉菜单找固定遗物", 13));
        var identity = new DockPanel { Margin = new(0, 6, 0, 5) };
        _color.ItemsSource = Colors.Take(5).ToArray(); _color.Padding = new(7);
        _color.Margin = new(8, 0, 0, 0); DockPanel.SetDock(_color, Dock.Right);
        AutomationProperties.SetName(_color, "实物颜色"); AutomationProperties.SetName(_name, "实物名称");
        _name.ItemsSource = CommunityLibrary.FixedItems.OrderBy(r => r.Role == Context.Build.Role ? 0 : r.Role.Length == 0 ? 1 : 2)
            .Select(r => r.Title).ToArray(); _name.Padding = new(7);
        identity.Children.Add(_color); identity.Children.Add(_name); right.Children.Add(identity);
        right.Children.Add(_note);
        right.Children.Add(Copy("实物完整词条，每行一条。等级加值按实物填写。", 13));
        _effects.AcceptsReturn = true; _effects.Height = 98; _effects.TextWrapping = TextWrapping.Wrap;
        _effects.VerticalContentAlignment = VerticalAlignment.Top; _effects.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        _effects.Margin = new(0, 4, 0, 6);
        right.Children.Add(_effects);
        var actions = new WrapPanel();
        _save = Command("保存这件", SaveDraft, true);
        _remove = Command("移除", Remove);
        actions.Children.Add(_save); actions.Children.Add(_remove);
        right.Children.Add(actions);
        _status.Margin = new(0, 4, 0, 0); right.Children.Add(_status);
        right.Children.Add(Line());
        right.Children.Add(Copy("查词条", 15, Palette.Text, true));
        right.Children.Add(Copy("先列当前遗物和流派相关词条。点选填入，核对后再保存。", 12));
        _lookup.Margin = new(0, 5, 0, 4);
        right.Children.Add(_lookup);
        var options = Scroll(_matches); options.Height = 162; right.Children.Add(options);
        root.Children.Add(columns);
        Content = Scroll(root);
        _filter.TextChanged += (_, _) => RenderItems();
        _lookup.TextChanged += (_, _) => Suggest();
        _name.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler((_, _) =>
        {
            if (!_loading) Dispatcher.BeginInvoke(() => UpdateName());
        }));
        RefreshSlots();
        var readError = _status.Text;
        SelectItem(draft == null ? null : _state.Owned.FirstOrDefault(r => r.Name == draft.Title));
        if (draft?.Color != null && _editing == null)
        {
            _name.Text = draft.Title;
            UpdateName();
        }
        if (readError.Length > 0) _status.Text = readError;
        _store.Changed += RefreshStore;
        Closed += (_, _) => _store.Changed -= RefreshStore;
    }

    private static StackPanel Pane(int column, Grid parent)
    {
        var content = new StackPanel();
        var panel = new Border
        {
            CornerRadius = new(8),
            Background = Palette.Panel,
            Child = content,
            Margin = new(0, 0, column == 0 ? 10 : 0, 0),
            Padding = new(14, 11, 14, 14)
        };
        Grid.SetColumn(panel, column); parent.Children.Add(panel); return content;
    }

    internal static OpeningRelics Parse(string text) => OpeningRelicStore.Parse(text);
    private OpeningRelics View(OpeningRelics value) => _intent != null && _intent.Build.Role != value.Character
        ? value with { Character = _intent.Build.Role, VesselName = "", Slots = [RelicColor.Unknown, RelicColor.Unknown, RelicColor.Unknown] } : value;

    // A stable frame may arrive while the user is typing. Only refresh the list and changed vessel fields.
    private void RefreshStore()
    {
        try
        {
            var next = View(_store.Read());
            var changed = _state.Character != next.Character || _state.VesselName != next.VesselName || !_state.Slots.SequenceEqual(next.Slots);
            _state = next;
            ReadReview();
            if (changed) RefreshSlots();
            RenderItems();
        }
        catch (Exception ex) when (StorageError(ex)) { _status.Text = "未能刷新。" + ex.Message; }
    }
    private void RefreshSlots()
    {
        for (var i = 0; i < 3; i++) _slots[i].SelectedIndex = (int)_state.Slots[i];
        _goal.Text = Context.Build.Role + "   /   " + Context.Build.Name +
            (_state.VesselName.Length > 0 ? "     ·     " + _state.VesselName : "");
    }
    private void SaveSlots()
    {
        if (_slots.Any(s => s.SelectedIndex <= 0)) { _status.Text = "请按顺序选择三个实际槽色。"; return; }
        TrySave(() => _store.Update(s => s with
        {
            Character = Context.Build.Role,
            VesselName = "",
            Slots = [.. _slots.Select(slot => (RelicColor)slot.SelectedIndex)]
        }), "已记录本角色槽色，返回后按这些槽位试配。");
    }
    private void ReadReview()
    {
        try
        {
            _pending = _store.PendingReview(_state);
            if (_store.ReviewWarning.Length > 0) _status.Text = _store.ReviewWarning;
        }
        catch (Exception ex) when (StorageError(ex))
        {
            _pending = [];
            _status.Text = "上次扫描无法读取。可在游戏中重新查看详情。";
        }
        if (_pending.Length == 0) _showReview = false;
    }

    private void ToggleReview()
    {
        _showReview = !_showReview && _pending.Length > 0;
        _filter.Clear();
        RenderItems();
    }

    private void SelectItem(OwnedRelic? item, bool review = false)
    {
        _editing = review ? null : item;
        _reviewing = review ? item : null;
        _showReview = review;
        _loading = true;
        _name.Text = item?.Name ?? "";
        _color.SelectedIndex = (int)(item?.Color ?? RelicColor.Unknown);
        _effects.Text = item == null ? "" : string.Join("\n", item.Effects);
        _lookup.Clear();
        _loading = false;
        _selected.Text = review ? "上次扫描  ·  待核对" : item == null ? "新增普通遗物" : "核对这件遗物";
        _save.Content = review ? "确认仍持有，加入收藏" : item == null ? "确认持有，保存" :
            item.Id.StartsWith("screen:", StringComparison.Ordinal) ? "核对后转为手动记录" : "更新这件";
        _save.ToolTip = "手动记录会保留到下次扫描。请确认这件遗物仍在收藏中。";
        _remove.Visibility = _editing == null ? Visibility.Collapsed : Visibility.Visible;
        _status.Text = review ? "请逐条对照游戏。确认前不参与试配。" : "";
        UpdateName();
        RenderItems();
    }
    private void UpdateName()
    {
        var item = CommunityLibrary.Fixed(_name.Text);
        if (item != null && _editing?.Name != _name.Text) _color.SelectedIndex = Array.IndexOf(Colors, item.Color);
        _note.Text = item == null ? "只记录看到的实际效果，未确认的词条不计入推荐。" :
            item.Obtain + "  ·  " + item.Note + (item.Caution != null ? "  ·  " + item.Caution : "");
        Suggest();
    }
    private void RenderItems()
    {
        _items.Children.Clear();
        var term = OpeningRelicAdvisor.Normalize(_filter.Text);
        _review.Visibility = _pending.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _review.Content = _showReview ? "返回收藏" : $"待核对  {_pending.Length}";
        var list = _showReview ? _state with { Owned = [.. _pending] } : _state;
        var all = RelicFit.Review(list, Context, _catalog);
        _count.Text = _showReview ? $"待核对   {_pending.Length}" : $"普通遗物   {all.Length} / {OpeningRelicAdvisor.MaximumCandidates}";
        foreach (var assessment in all.OrderByDescending(a => a.Benefits.FirstOrDefault()?.Priority ?? 0))
        {
            var item = assessment.Item;
            var color = RelicVessels.Label(item.Color);
            var keywords = color + item.Name + string.Join(" ", item.Effects) +
                string.Join(" ", item.Effects.SelectMany(CommunityLibrary.Identify).Select(t => t.Title));
            if (!OpeningRelicAdvisor.Normalize(keywords).Contains(term, StringComparison.OrdinalIgnoreCase)) continue;
            var contents = new StackPanel();
            var source = _showReview ? "未计入" : item.Id.StartsWith("screen:", StringComparison.Ordinal) ? "已扫描" : "手动";
            var title = new DockPanel();
            var origin = Copy(source, 12); DockPanel.SetDock(origin, Dock.Right); title.Children.Add(origin);
            title.Children.Add(Copy(color + "   " + item.Name, 14, Tint(color), true));
            contents.Children.Add(title);
            var summary = assessment.Block.Length > 0 ? assessment.Block : assessment.Eligible
                ? string.Join("  /  ", assessment.Benefits.Select(b => b.Title)) : "当前打法不优先";
            contents.Children.Add(Copy(summary, 12, assessment.Eligible ? Palette.Blue : Palette.Muted));
            var labels = Copy(string.Join("  /  ", item.Effects), 12);
            labels.TextWrapping = TextWrapping.NoWrap; labels.TextTrimming = TextTrimming.CharacterEllipsis;
            contents.Children.Add(labels);
            var review = _showReview;
            var button = Command(item.Name, () => SelectItem(item, review));
            button.Padding = new(10, 6, 10, 6); button.Margin = new(0, 0, 4, 4);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch; button.Content = contents;
            if ((_editing ?? _reviewing)?.Id == item.Id) button.Background = Palette.Brush("#273F56");
            button.ToolTip = string.Join("\n", item.Effects.Concat(assessment.Benefits.Select(b => b.Note)));
            AutomationProperties.SetName(button, color + item.Name + " " + summary);
            _items.Children.Add(button);
        }
        if (_items.Children.Count == 0)
            _items.Children.Add(Copy(all.Length == 0 ? "还没有录入。可从右侧添加，或在游戏中浏览遗物详情。" : "没有匹配的遗物。"));
    }
    private void Suggest()
    {
        if (_loading) return;
        _matches.Children.Clear();
        var term = OpeningRelicAdvisor.Normalize(_lookup.Text);
        var priorities = (CommunityLibrary.Fixed(_name.Text)?.Focus ?? []).Concat(Context.Priorities().Select(t => t.Id))
            .Distinct().ToList();
        var traits = CommunityLibrary.Traits.Values.Where(t => term.Length > 0 || t.Role == null || t.Role == Context.Build.Role || priorities.Contains(t.Id))
            .OrderBy(t => priorities.Contains(t.Id) ? priorities.IndexOf(t.Id) : t.Role == Context.Build.Role ? 98 : 99);
        var seen = new HashSet<string>();
        foreach (var t in traits)
        {
            foreach (var caption in t.Labels)
            {
                if (!OpeningRelicAdvisor.Normalize(t.Title + caption + t.Role).Contains(term, StringComparison.OrdinalIgnoreCase) || !seen.Add(caption)) continue;
                var add = Command(caption, () => Insert(caption));
                add.Content = Copy("＋  " + caption, 13, priorities.Contains(t.Id) ? Palette.Gold : Palette.Text);
                add.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                add.Padding = new(9, 5, 8, 5); add.Margin = new(0, 0, 4, 3);
                add.ToolTip = t.Title + "  ·  " + t.Tip(Context.Team);
                AutomationProperties.SetName(add, "填入 " + caption);
                _matches.Children.Add(add);
            }
        }
        if (seen.Count == 0) _matches.Children.Add(Copy("未收录该词条。可在上方按实物原文录入，暂缓自动试配。"));
    }
    private string[] Captions() => _effects.Text.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
    private void Insert(string caption)
    {
        var current = Captions();
        if (current.Length >= 3) { _status.Text = "普通遗物最多三条。"; return; }
        if (current.Select(OpeningRelicAdvisor.Normalize).Contains(OpeningRelicAdvisor.Normalize(caption))) { _status.Text = "这行已填入。"; return; }
        _effects.Text = string.Join("\n", current.Append(caption));
        _status.Text = "已填入。请核对原文和等级加值。";
    }
    private static bool StorageError(Exception e) => e is ArgumentException or IOException or UnauthorizedAccessException or JsonException;
    private bool TrySave(Action save, string message)
    {
        try { save(); _status.Text = message; return true; }
        catch (Exception ex) when (StorageError(ex)) { _status.Text = "未保存。" + ex.Message; return false; }
    }
    private void RequireUnchanged(OpeningRelics latest)
    {
        if (_reviewing != null && !_store.PendingReview(latest).Any(r => r.Id == _reviewing.Id && r.Name == _reviewing.Name &&
                r.Color == _reviewing.Color && r.Effects.SequenceEqual(_reviewing.Effects)))
            throw new ArgumentException("上次扫描已更新，请重新选择。");
        if (_editing != null && !latest.Owned.Any(r => r.Id == _editing.Id && r.Name == _editing.Name &&
                r.Color == _editing.Color && r.Effects.SequenceEqual(_editing.Effects)))
            throw new ArgumentException("这件遗物的记录已更新，请重新选择。");
    }
    private void SaveDraft()
    {
        var original = _editing?.Id;
        var reference = original ?? _reviewing?.Id;
        var id = reference?.StartsWith("screen:", StringComparison.Ordinal) == true ? "manual:" + reference[7..] : original ?? Guid.NewGuid().ToString("N");
        var relic = new OwnedRelic(id, _name.Text.Trim(), (RelicColor)Math.Max(0, _color.SelectedIndex), [.. Captions()]);
        if (relic.Name.Length == 0 || relic.Color == RelicColor.Unknown || relic.Effects.Length is < 1 or > 3)
        { _status.Text = "请核对名称、颜色和一至三条完整词条。"; return; }
        var assessment = RelicFit.Review(_state with { Owned = [relic] }, Context, _catalog)[0];
        var verdict = assessment.Eligible ? string.Join("、", assessment.Benefits.Select(b => b.Title)) :
            assessment.Block.Length == 0 ? "当前打法不优先" : assessment.Block;
        if (!TrySave(() => _store.Update(s =>
        {
            RequireUnchanged(s);
            if (s.Owned.Any(r => r.Id != original && OpeningRelicStore.SameItem(r, relic)))
                throw new ArgumentException("已有同一件记录。可从左侧选择并更新。");
            return s with { Owned = original == null ? s.Owned.Add(relic) : [.. s.Owned.Select(r => r.Id == original ? relic : r)] };
        }), "")) return;
        SelectItem(relic);
        _status.Text = "已保存  ·  " + verdict;
    }
    private void Remove()
    {
        if (_editing == null || MessageBox.Show(this, "只移除助手中的「" + _editing.Name + "」记录？", "移除遗物", MessageBoxButton.OKCancel)
            != MessageBoxResult.OK) return;
        if (TrySave(() => _store.Update(s =>
        {
            RequireUnchanged(s);
            return s with { Owned = [.. s.Owned.Where(r => r.Id != _editing.Id)] };
        }), "")) SelectItem(null);
    }
}
