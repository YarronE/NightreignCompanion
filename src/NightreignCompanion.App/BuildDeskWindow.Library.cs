using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace NightreignCompanion.App;

internal sealed partial class BuildDeskWindow
{
    private readonly TextBox _query = new()
    {
        MaxLength = 80,
        Margin = new(6, 0, 12, 0),
        VerticalContentAlignment = VerticalAlignment.Center,
        ToolTip = "搜索流派、武器、词条、遗物、标题、作者或平台"
    };
    private readonly TextBlock _count = Copy("", 13, Palette.Blue);
    private readonly StackPanel _results = new();
    private ScrollViewer _guideScroll = null!;
    private Button _category = null!, _scope = null!, _lordFilter = null!;
    private string _filterBoss = "";
    private string _kind = "", _filterRole = "";
    private bool _related;
    private int _limit = 28;
    private GuideReference[] _matches = [];
    private static readonly string[] Kinds = ["", "视频", "跑图发育", "有章节", "B 站视频", "B 站短片", "YouTube", "图文", "讨论", "固定遗物", "夜王", "深夜", "永夜", "资料", "官方"];

    private void BuildLibrary()
    {
        var row = new DockPanel();
        _scope = Command("全部角色", () =>
        {
            var related = new MenuEntry(_character + " / " + _intent.Build.Name, () => Filter(_character, true), _related);
            Pick(_scope, new[] { related }.Concat(new[] { "" }.Concat(Roles).Select(role =>
                new MenuEntry(role.Length == 0 ? "全部角色" : role, () => Filter(role, false), !_related && _filterRole == role))));
        });
        _category = Command("全部类型", () => Pick(_category, Kinds.Select(kind => new MenuEntry(
            kind.Length == 0 ? "全部类型" : kind, () => { _kind = kind; RefreshLinks(); }, _kind == kind))));
        _lordFilter = Command("全部夜王", () => Pick(_lordFilter, new[] { "" }.Concat(BuildGuide.Lords.Keys).Select(boss => new MenuEntry(
            boss.Length == 0 ? "全部夜王" : boss, () =>
            {
                _filterBoss = boss;
                if (boss.Length > 0) _related = false;
                RefreshLinks();
            }, _filterBoss == boss))));
        row.Children.Add(_scope); row.Children.Add(_category); row.Children.Add(_lordFilter);
        row.Children.Add(Copy("  搜索", 13));
        var clear = Command("清除筛选", () => { _query.Clear(); _kind = ""; _filterBoss = ""; Filter("", false); });
        DockPanel.SetDock(clear, Dock.Right); row.Children.Add(clear);
        AutomationProperties.SetName(_query, "搜索攻略、作者、遗物");
        _query.TextChanged += (_, _) => RefreshLinks();
        row.Children.Add(_query); DockPanel.SetDock(row, Dock.Top); _library.Children.Add(row);
        var sub = new DockPanel { Margin = new(0, 12, 0, 12) };
        sub.Children.Add(_count);
        sub.Children.Add(Copy("视频按公开简介与章节整理，有时间码可直达。深夜打法请另核对槽位和版本。", 12, right: true));
        DockPanel.SetDock(sub, Dock.Top); _library.Children.Add(sub);
        _guideScroll = Scroll(_results);
        _library.Children.Add(_guideScroll);
    }

    private void ToggleReading(bool show, bool related = false)
    {
        _reading = show;
        _switchBtn.Content = show ? "←  出击准备" : "攻略与视频";
        _planning.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        _library.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;
        _query.Clear(); _kind = ""; _filterBoss = "";
        Filter(related ? _character : "", related);
    }
    private void Filter(string role, bool related)
    {
        _filterRole = role; _related = related;
        if (related) _filterBoss = "";
        RefreshLinks();
    }
    private void RefreshLinks(bool more = false)
    {
        if (!_reading) return;
        _scope.Content = (_related ? _character + "  /  " + _intent.Build.Name : _filterRole.Length == 0 ? "全部角色" : _filterRole) + "   ▾";
        _category.Content = (_kind.Length == 0 ? "全部类型" : _kind) + "   ▾";
        _lordFilter.Content = (_filterBoss.Length == 0 ? "全部夜王" : _filterBoss) + "   ▾";
        _category.ToolTip = "B 站短片只列时长不超过十分钟的视频。";
        var terms = _query.Text.Trim();
        var reference = _intent.Build;
        var list = _related ? CommunityLibrary.References(reference).Concat(CommunityLibrary.Matchup(_intent.Nightlord)).Append(CommunityLibrary.Reading["t00"]).Append(CommunityLibrary.Reading["n03"]) :
            CommunityLibrary.Reading.Values.OrderBy(r => r.Role == _character ? 0 : r.Role.Length == 0 ? 1 : 2).AsEnumerable();
        _matches = [.. list.DistinctBy(r => r.Id).Where(r => (_filterBoss.Length == 0 || r.About(_filterBoss))
            && r.Matches(_filterRole, _kind, terms)).Select(r => r.ForBoss(_filterBoss))];
        _count.Text = _matches.Length + " 条  ·  " + _matches.Count(x => x.Kind == "视频") + " 个视频";
        if (!more)
        {
            _limit = 28; _results.Children.Clear(); _guideScroll.ScrollToTop();
        }
        else
        {
            _results.Children.RemoveAt(_results.Children.Count - 1);
            _limit += 28;
        }
        if (_matches.Length == 0)
            _results.Children.Add(Copy("没有匹配的攻略。试试其他关键词或清除筛选。", 16));
        foreach (var link in _matches.Skip(_limit - 28).Take(28))
        {
            var jump = _filterRole.Length > 0 ? _filterRole : _character;
            var row = new DockPanel();
            var role = Copy(link.Role.Length > 0 ? link.Role : link.Boss ?? (link.Chapters?.ContainsKey(jump) == true ? jump + " 分章" : "通用"), 14,
                link.Color != null ? Tint(link.Color) : Palette.Blue, true);
            role.Width = 98; row.Children.Add(role);
            var time = link.TimeCode(jump);
            var open = LinkButton(link, time.Length > 0 ? "从 " + time + " 看  ↗" : link.Kind == "视频" ? "看视频  ↗" : "看原文  ↗", jump);
            open.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(open, Dock.Right); row.Children.Add(open);
            var text = new StackPanel { Margin = new(0, 0, 12, 0) };
            var top = new WrapPanel();
            top.Children.Add(Copy(link.Title + (link.Color == null ? "" : "  ·  " + link.Color) + "     ", 15, Palette.Text, true));
            top.Children.Add(Copy(link.Byline(jump), 12, link.Scope == null ? Palette.Muted : Palette.Gold));
            text.Children.Add(top); text.Children.Add(Copy(link.Note, 13));
            if (link.Obtain != null) text.Children.Add(Copy(link.Obtain + (link.Caution != null ? "  ·  " + link.Caution : ""), 12, Palette.Gold));
            if (link.Segments != null || link.Chapters != null || link.Episodes != null)
            {
                var parts = new WrapPanel();
                foreach (var (label, section) in link.Sections())
                {
                    string clock = section.Start == 0 ? "00:00" : section.TimeCode(jump);
                    var shortcut = LinkButton(section, label + "  " + clock + " ↗", jump);
                    shortcut.Padding = new(8, 4, 8, 4);
                    shortcut.Margin = new(0, 5, 6, 0);
                    shortcut.FontSize = 12;
                    parts.Children.Add(shortcut);
                }
                text.Children.Add(new Expander
                {
                    Header = link.Episodes != null ? "选择分集" : "跳到章节",
                    IsExpanded = link.Segments != null && _related,
                    Foreground = Palette.Blue,
                    Content = parts,
                    Margin = new(0, 6, 0, 0)
                });
            }
            row.Children.Add(text);
            _results.Children.Add(new Border
            {
                Background = Ink,
                CornerRadius = new(7),
                Margin = new(0, 0, 6, 6),
                Padding = new(16, 12, 12, 12),
                Child = row
            });
        }
        if (_matches.Length > _limit) _results.Children.Add(Command("再看一页", () => RefreshLinks(true)));
    }

    private Button LinkButton(GuideReference source, string text, string role)
    {
        var button = Command(text, () =>
        {
            try { source.Open(role); }
            catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException)
            { MessageBox.Show(this, "浏览器未打开。请核对默认浏览器。\n" + source.Link(role), "打开攻略"); }
        });
        button.ToolTip = source.Title + "\n" + source.Link(role);
        AutomationProperties.SetName(button, source.Title + " " + text);
        return button;
    }
}
