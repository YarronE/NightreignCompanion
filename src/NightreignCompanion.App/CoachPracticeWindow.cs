using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Automation;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class CoachPracticeWindow : Window
{
    private readonly CoachPractice _walk = new();
    private readonly CoachControls _panel;
    private readonly Button[] _chapters;
    private readonly Button _advance, _again, _soloEntry;
    private readonly TextBlock _situation, _reply, _readings;
    private readonly CoachSketch _map;
    private readonly ScrollViewer _scroll;
    private int _current = -1;

    internal CoachPracticeWindow()
    {
        Title = "铁眼带练 · 试走三段";
        FontFamily = new("Microsoft YaHei UI");
        Background = Palette.Background; Foreground = Palette.Text;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Width = Math.Min(1140, SystemParameters.WorkArea.Width);
        Height = Math.Min(780, SystemParameters.WorkArea.Height);
        MinWidth = 900; MinHeight = 600;
        if (!SystemParameters.HighContrast)
            Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri(
                "/NightreignCompanion.App;component/PlaySelectors.xaml", UriKind.Relative) });
        var root = new DockPanel { Margin = new(26, 21, 26, 22) };
        var head = new DockPanel { Margin = new(0, 0, 0, 15) };
        var back = CoachControls.Command("回到本局", Close);
        back.IsCancel = true;
        Loaded += (_, _) => { if (Owner == null) { back.Content = "结束试走"; Render(); } };
        DockPanel.SetDock(back, Dock.Right); head.Children.Add(back);
        var title = Text("铁眼带练", 24, Palette.Text);
        title.FontWeight = FontWeights.SemiBold;
        head.Children.Add(title);
        var note = Text("离线推演    ·    不改本局和偏好", 13, Palette.Muted);
        note.Margin = new(17, 0, 0, 0);
        head.Children.Add(note);
        DockPanel.SetDock(head, Dock.Top);
        root.Children.Add(head);

        var right = new DockPanel();
        var actions = new StackPanel { Margin = new(0, 8, 0, 0) };
        _advance = CoachControls.Command("", Next);
        _advance.FontSize = 15;
        _advance.FontWeight = FontWeights.SemiBold;
        _advance.Padding = new(12, 10, 12, 10);
        _advance.Background = Palette.Brush("#392F21");
        _advance.Foreground = _advance.BorderBrush = Palette.Gold;
        _again = CoachControls.Command("", Again);
        _soloEntry = CoachControls.Command("自己再走两张图", () => StartSolo(false));
        actions.Children.Add(_advance); actions.Children.Add(_soloEntry); actions.Children.Add(_again);
        DockPanel.SetDock(actions, Dock.Bottom); right.Children.Add(actions);
        _panel = new(_walk.Session, _ => { _walk.PanelChanged(); Render(); },
            shown => ReferenceEquals(shown, _walk.View) ? shown : null, practice: true);
        _panel.RequestChurch += shown =>
        {
            if (shown == _walk.View && shown != null && _walk.Session.Meet(shown.Input))
            { _walk.PanelChanged(); Render(); }
        };
        _scroll = new ScrollViewer { Content = _panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        right.Children.Add(_scroll);
        var card = new Border { Child = right, Background = Palette.Panel, Width = 393, CornerRadius = new(10),
            Padding = new(19, 17, 13, 12), Margin = new(23, 0, 0, 0) };
        DockPanel.SetDock(card, Dock.Right); root.Children.Add(card);

        var stage = new DockPanel();
        var tabs = new UniformGrid { Columns = 3, Margin = new(0, 0, 0, 9) };
        _chapters = new[] { "01    我先带路", "02    跟朋友会合", "03    你来提议" }
            .Select((name, index) => CoachControls.Command(name, () => { _solo = null; _walk.Begin(index); Render(); })).ToArray();
        foreach (var tab in _chapters) tabs.Children.Add(tab);
        DockPanel.SetDock(tabs, Dock.Top); stage.Children.Add(tabs);
        _situation = Text("", 17, Palette.Text);
        _situation.MinHeight = 56;
        DockPanel.SetDock(_situation, Dock.Top); stage.Children.Add(_situation);
        var bottom = new StackPanel();
        _readings = Text("", 14, Palette.Blue);
        _reply = Text("", 15, Palette.Gold);
        _reply.MinHeight = 42;
        bottom.Children.Add(_readings);
        bottom.Children.Add(_reply);
        DockPanel.SetDock(bottom, Dock.Bottom); stage.Children.Add(bottom);
        _map = new CoachSketch(index =>
        {
            if (_solo is { } solo) solo.Pick(index); else _walk.Pick(index);
            Render();
        });
        stage.Children.Add(new Border
        {
            CornerRadius = new(12), Margin = new(0, 3, 0, 10),
            Background = new RadialGradientBrush(Palette.Brush("#182637").Color, Palette.Background.Color),
            Child = new Viewbox { Stretch = Stretch.Uniform, Child = _map }
        });
        root.Children.Add(stage);
        Content = root;
        Render();
    }

    private static TextBlock Text(string value, double size, Brush color) => new()
    {
        Foreground = color, Text = value, FontSize = size, TextWrapping = TextWrapping.Wrap,
        Margin = new(0, 3, 0, 5), VerticalAlignment = VerticalAlignment.Center
    };

    private void Render()
    {
        if (_current != _walk.Chapter)
        {
            _scroll.ScrollToTop();
            _current = _walk.Chapter;
        }
        for (var i = 0; i < _chapters.Length; i++)
        {
            var tab = _chapters[i];
            tab.Foreground = tab.BorderBrush = _current == i ? Palette.Gold : Palette.Muted;
            tab.Background = _current == i ? Palette.Brush("#362F24") : Palette.Input;
            tab.FontWeight = _current == i ? FontWeights.Bold : FontWeights.Normal;
        }
        _soloEntry.Visibility = _current == 2 && _solo is null ? Visibility.Visible : Visibility.Collapsed;
        if (_solo is { } solo) { RenderSolo(solo); return; }
        if (_scroll.Content != _panel) { _scroll.Content = _panel; _scroll.ScrollToTop(); }
        _situation.Text = _walk.Situation;
        _reply.Text = _walk.Reply;
        _readings.Text = $"模拟    ·    {_walk.Level} 级    ·    {_walk.Funds:N0} 卢恩    ·    4 瓶药" +
            (_walk.Chapter == 0 ? "    ·    石剑钥匙" : "");
        _panel.Display(_walk.View, ended: _walk.Ended);
        _map.Display(_walk.Map, _walk.View, _walk.Ended);
        _again.Content = _current == 2 ? "换张图和余额，再试一次" : "重走这一段";
        var action = _current switch
        {
            0 when _walk.Ended => "换一局，跟朋友走",
            0 when _walk.AtGrace && !_walk.Session.Corrected => "在赐福升一级",
            1 when _walk.AtChurch => "下一站换我提议",
            1 when _walk.Session.Meeting?.Point.Kind == PoiKind.Church => "去约好的地点",
            2 when _walk.Ended => Owner == null ? "结束试走" : "回到本局",
            2 when _walk.Session.Proposal != null && _walk.View?.CanCompare == true && _walk.Reply.Length == 0 => "对照一下我的提议",
            _ => ""
        };
        _advance.Content = action;
        _advance.Visibility = action.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    private void Next()
    {
        if (_solo is { } solo)
        {
            if (solo.Reviewing) { _solo = null; _walk.Begin(2); }
            else solo.Next();
            Render();
            return;
        }
        if (_current == 0)
        {
            if (_walk.Ended) _walk.Begin(1); else _walk.Spend();
        }
        else if (_current == 1)
        {
            if (_walk.AtChurch) _walk.Begin(2); else _walk.MoveToChurch();
        }
        else if (_walk.Ended) { Close(); return; }
        else _walk.Compare();
        Render();
    }
    private void Again()
    {
        if (_solo is { } solo) { StartSolo(!solo.RichFirst); return; }
        _walk.Begin(_current, alternate: _current == 2);
        Render();
    }
}

// An original schematic, not a capture. Buttons retain keyboard focus. Only
// the same filtered leg as the live companion may light up a choice.
internal sealed class CoachSketch : Canvas
{
    private readonly Action<int> _pick;
    private readonly List<Button> _sites = [];
    private readonly Canvas _ink = new() { IsHitTestVisible = false };
    private readonly Canvas _labels = new() { IsHitTestVisible = false };
    private const double CenterX = 335, CenterY = 239, Scale = 2160;
    private static Point Pixel(NormalizedPoint p) => new(CenterX + (p.X - .72) * Scale, CenterY + (p.Y - .55) * Scale * .5625);

    internal CoachSketch(Action<int> pick)
    {
        _pick = pick;
        Width = 670; Height = 478;
        ClipToBounds = true;
        Children.Add(_ink); Children.Add(_labels);
        SetZIndex(_labels, 4);
    }

    private static void Place(Canvas layer, UIElement element, double x, double y)
    {
        layer.Children.Add(element);
        SetLeft(element, x); SetTop(element, y);
    }
    private static void Caption(Canvas layer, string value, double x, double y, double size, Brush color)
    {
        var text = new TextBlock { Text = value, Foreground = color, FontSize = size, FontWeight = FontWeights.Medium };
        Place(layer, text, x, y);
    }
    private static System.Windows.Shapes.Path Symbol(string data, Brush brush) => new()
    {
        Data = Geometry.Parse(data), Stroke = brush, StrokeThickness = 2.2,
        StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
        HorizontalAlignment = HorizontalAlignment.Center, Stretch = Stretch.Uniform, Width = 25, Height = 23
    };
    private static string Glyph(PoiKind kind) => kind switch
    {
        PoiKind.Church => "M12 1 V9 M8 4 H16 M2 15 L12 8 L22 15 M5 13 V23 H19 V13 M10 23 V17 H14 V23",
        PoiKind.GreatChurch => "M1 23 V4 L5 1 L9 4 V23 H1 M15 23 V4 L19 1 L23 4 V23 H15 M9 14 L12 11 L15 14 M9 23 H15 M5 8 V10 M19 8 V10",
        PoiKind.Camp => "M2 22 L15 2 M22 22 L9 2 M1 22 H23 M8 22 L12 15 L16 22",
        PoiKind.Evergaol => "M12 1 A11 11 0 1 1 11.99 1 M5 7 H19 M5 17 H19 M8 7 V17 M12 7 V17 M16 7 V17",
        _ => "M9 17 C3 10 15 9 15 1 C21 9 12 12 12 17 M3 20 Q12 24 21 20 M6 17 Q8 19 10 19"
    };

    internal void Display(MapIconGuide.Direction map, CoachDecision? decision, bool ended)
    {
        _ink.Children.Clear(); _labels.Children.Clear();
        var rim = Palette.Brush("#748EA7");
        var fine = Palette.Brush("#334660");
        var leg = decision?.Leg;
        var friend = decision?.Flag;
        for (int i = 0; i < 4; i++)
        {
            var r = (i + 1) * 52.4;
            var ring = new Ellipse { Width = 2 * r, Height = 2 * r, StrokeThickness = i == 3 ? 1.9 : 1,
                Stroke = i == 3 ? rim : fine, Opacity = i == 3 ? .85 : .46 };
            if (i < 3) ring.StrokeDashArray = [4, 9];
            Place(_ink, ring, CenterX - r, CenterY - r);
        }
        for (var i = 0; i < 48; i++)
        {
            double angle = i * Math.PI / 24, dx = Math.Cos(angle), dy = Math.Sin(angle);
            var r = i % 3 == 0 ? 219 : 214;
            _ink.Children.Add(new Line { X1 = CenterX + 210 * dx, Y1 = CenterY + 210 * dy,
                X2 = CenterX + r * dx, Y2 = CenterY + r * dy, Stroke = rim, StrokeThickness = 1 });
        }
        Caption(_ink, "北", 327, -1, 17, Palette.Muted);
        Caption(_ink, "南", 327, 455, 16, Palette.Muted);
        Caption(_ink, "西", 85, 227, 16, Palette.Muted);
        Caption(_ink, "东", 568, 227, 16, Palette.Muted);
        Caption(_ink, "安全圈", 474, 401, 15, Palette.Muted);
        var here = Pixel(map.ReferencePlayer);
        if (leg is { } current && LiveJourney.Distance(map.ReferencePlayer, current.Point) > .009)
        {
            var to = Pixel(current.Point);
            _ink.Children.Add(new Line { X1 = here.X, Y1 = here.Y, X2 = to.X, Y2 = to.Y,
                Stroke = Palette.Gold, StrokeThickness = 3, StrokeDashArray = [3, 2] });
        }
        if (_sites.Count != map.Journey.Points.Length)
        {
            foreach (var old in _sites) Children.Remove(old);
            _sites.Clear();
            for (int i = 0; i < map.Journey.Points.Length; i++)
            {
                var id = i;
                var b = CoachControls.Command("", () => _pick(id));
                b.Width = 104; b.Height = 76; b.Margin = new(); b.Padding = new(4, 4, 4, 4);
                Children.Add(b);
                _sites.Add(b);
            }
        }
        for (int i = 0; i < _sites.Count; i++)
        {
            var point = map.Journey.Points[i];
            var pos = Pixel(point.Position);
            var button = _sites[i];
            var selected = leg?.Index == i;
            var mark = friend == point;
            var tint = mark ? Palette.Blue : selected ? Palette.Gold : Palette.Text;
            button.Background = mark ? Palette.Brush("#182F4D") : selected ? Palette.Brush("#382E1E") : Palette.Input;
            button.BorderBrush = selected || mark ? tint : Palette.Line;
            button.IsEnabled = !ended;
            var icon = new StackPanel();
            icon.Children.Add(Symbol(Glyph(point.Kind), tint));
            icon.Children.Add(new TextBlock { Text = point.Name, Foreground = tint, FontSize = 17, Margin = new(0, 5, 0, 0) });
            button.Content = icon;
            AutomationProperties.SetName(button, point.Name);
            SetLeft(button, pos.X - 52); SetTop(button, pos.Y - 38);
            if (mark)
            {
                Place(_labels, Symbol("M1 23 V1 L20 7 L1 13", Palette.Blue), pos.X - 42, pos.Y - 68);
                Caption(_labels, "集合", pos.X - 10, pos.Y - 69, 17, Palette.Blue);
            }
        }
        var onSite = map.Journey.Nearby(map.ReferencePlayer) >= 0;
        var x = here.X - 26; var y = here.Y + (onSite ? 45 : -11);
        Place(_labels, Symbol("M1 22 L10 1 L19 22 L10 17 Z", Palette.Blue), x, y);
        Caption(_labels, "你", x + 31, y, 17, Palette.Blue);
    }
}
