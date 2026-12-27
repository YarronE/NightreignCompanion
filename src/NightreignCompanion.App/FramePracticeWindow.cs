using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using NightreignCompanion.Core;

namespace NightreignCompanion.App;

internal sealed class FramePracticeWindow : Window
{
    private readonly Stopwatch _clock = new();
    private readonly Gauge _gauge = new() { Height = 290 };
    private readonly ComboBox _fps = new() { ItemsSource = new[] { 60, 30 }, SelectedIndex = 0, Width = 80 };
    private readonly TextBox _period = new() { Text = "90", Width = 76, MaxLength = 3 };
    private readonly TextBox _lead = new() { Text = "12", Width = 76, MaxLength = 2 };
    private readonly TextBlock _result = Label("金环收至白环时按空格，连续练 8 次。", 16, Palette.Gold);
    private readonly Button _start = new() { Content = "开始练习    Enter", MinWidth = 178 };
    private readonly StackPanel _controls = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
    private TimeSpan _last;
    private bool Running => _clock.IsRunning;

    internal readonly GladiusPractice Tells = new();
    internal readonly TabControl Modes = new();

    internal FramePracticeWindow(bool startWithTells = false)
    {
        Title = "闪避练习";
        Background = Palette.Background; Foreground = Palette.Text; FontFamily = new("Microsoft YaHei UI");
        Width = 710; Height = Math.Min(730, SystemParameters.WorkArea.Height); MinHeight = 550; MinWidth = 590;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var content = new StackPanel { Margin = new(12, 6, 12, 8) };
        var heading = Label("自定帧数练习", 22, Palette.Text);
        heading.FontWeight = FontWeights.SemiBold;
        content.Children.Add(heading);
        content.Children.Add(Label("用自定帧数练手。不会识别游戏招式，也不会向游戏发送按键。", 13, Palette.Muted));
        AddControl("帧率", _fps); AddControl("间隔帧数", _period); AddControl("提前提示帧数", _lead);
        _controls.Margin = new(0, 10, 0, 0);
        content.Children.Add(_controls);
        _fps.SelectionChanged += (_, _) =>
        {
            if (_fps.SelectedItem is not int rate) return;
            _period.Text = (rate * 3 / 2).ToString(CultureInfo.InvariantCulture);
            _lead.Text = (rate / 5).ToString(CultureInfo.InvariantCulture);
        };
        content.Children.Add(_gauge); content.Children.Add(_result);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        _start.Click += (_, _) => Toggle(); actions.Children.Add(_start);
        content.Children.Add(actions);
        content.Children.Add(Label("空格  记录闪避    /    Esc  停止    /    切换窗口自动停止", 12, Palette.Muted));
        static TabItem Page(string title, UIElement page) => new()
        {
            Header = title, Content = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }
        };
        Modes.Items.Add(Page("自定帧数", content));
        Modes.Items.Add(Page("三头野兽 · 看招", Tells));
        Modes.SelectedIndex = startWithTells ? 1 : 0;
        Modes.SelectionChanged += (_, _) =>
        {
            if (Modes.SelectedIndex != 0) Stop("已停止，回到此页可重新开始。");
        };
        Content = Modes;
        PreviewKeyDown += OnKey;
        Deactivated += (_, _) => Stop("已暂停。返回窗口后可以重新开始。");
        Closed += (_, _) => Stop("");
        void AddControl(string title, Control control)
        {
            var stack = new StackPanel { Margin = new(14, 0, 14, 0) };
            stack.Children.Add(Label(title, 12, Palette.Muted)); stack.Children.Add(control); _controls.Children.Add(stack);
        }
    }

    private static TextBlock Label(string text, double size, Brush color) => new()
    {
        Text = text,
        FontSize = size,
        Foreground = color,
        HorizontalAlignment = HorizontalAlignment.Center,
        TextAlignment = TextAlignment.Center,
        TextWrapping = TextWrapping.Wrap,
        Margin = new(0, 4, 0, 8)
    };
    private void OnKey(object sender, KeyEventArgs e)
    {
        if (!IsActive || Keyboard.Modifiers != ModifierKeys.None) return;
        if (Modes.SelectedIndex != 0)
        {
            if (e.Key == Key.Escape) { e.Handled = true; Close(); }
            return;
        }
        if (e.Key is not (Key.Space or Key.Enter or Key.Escape)) return;
        if (!Running && (e.OriginalSource is TabItem || _fps.IsDropDownOpen)) return;
        if (e.Key == Key.Space && !Running) return;
        e.Handled = true;
        if (e.IsRepeat) return;
        if (e.Key == Key.Enter) { Toggle(); return; }
        if (e.Key == Key.Escape) { if (Running) Stop("本次练习已停止。"); else Close(); return; }
        if (_gauge.Session is not { } round || !Running) return;
        var elapsed = _clock.Elapsed;
        if (elapsed - _last > TimeSpan.FromMilliseconds(125)) { Stop("画面更新延迟较大，本次停止计时。"); return; }
        if (!round.Record(elapsed)) return;
        var offset = round.Offset(round.Beat)!.Value;
        var word = Math.Abs(offset) < .5 ? "贴近目标" : offset < 0 ? "提前" : "晚了";
        _result.Text = $"第 {round.Beat} 次    {word} {Math.Abs(offset):0.0} 帧    {Math.Abs(offset) * 1000 / round.Fps:0} 毫秒";
        _gauge.InvalidateVisual();
    }

    private void Toggle()
    {
        if (Running) { Stop("本次练习已停止。"); return; }
        if (!IsActive || Modes.SelectedIndex != 0 || _fps.SelectedItem is not int rate) return;
        if (!int.TryParse(_period.Text, out var period) || !int.TryParse(_lead.Text, out var lead)
            || period < rate || period > rate * 5 || lead < 0 || lead > rate / 2)
        { _result.Text = $"间隔请输入 {rate} 到 {rate * 5} 帧，提前提示请输入 0 到 {rate / 2} 帧。"; return; }
        _gauge.Session = new(rate, period, lead);
        _controls.IsEnabled = false; _start.Content = "停止练习    Esc"; _result.Text = "缩到白环时按空格";
        _gauge.Focusable = true; _gauge.Focus();
        _last = TimeSpan.Zero; _clock.Restart(); CompositionTarget.Rendering += Draw;
    }

    private void Draw(object? sender, EventArgs e)
    {
        if (_gauge.Session is not { } round || !Running) return;
        var elapsed = _clock.Elapsed;
        if (!IsActive || elapsed - _last > TimeSpan.FromMilliseconds(125)) { Stop("窗口失焦或画面卡顿，计时已停止。"); return; }
        _last = elapsed;
        round.Advance(elapsed);
        _gauge.InvalidateVisual();
        if (round.Done) Stop(round.MeanAbsoluteFrames is { } mean ?
            $"记录 {round.Recorded} / 8 次    平均绝对误差 {mean:0.0} 帧，约 {mean * 1000 / round.Fps:0} 毫秒" :
            "未记录到按键，请在双环重合时按空格。");
    }

    private void Stop(string message)
    {
        CompositionTarget.Rendering -= Draw;
        if (!Running) return;
        _clock.Stop(); _controls.IsEnabled = true; _start.Content = "再练一次    Enter"; _result.Text = message;
        if (_gauge.Session?.Done != true) _gauge.Session = null;
        _gauge.InvalidateVisual();
    }
    internal void SetPreview(FramePractice preview) { _gauge.Session = preview; _gauge.InvalidateVisual(); }

    private sealed class Gauge : FrameworkElement
    {
        internal FramePractice? Session { get; set; }
        private static readonly Brush Hot = Palette.Brush("#FFD17C");
        private static readonly Brush Ready = Palette.Brush("#8EDCDE");
        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            var round = Session;
            var center = new Point(ActualWidth / 2, 117);
            var active = round is { Done: false };
            var tint = round is { Prompt: true } ? Hot : Palette.Blue;
            var r = active ? 108 - 48 * round!.Fraction : 104;
            if (active && round!.Remaining < 0) r = Math.Max(34, 60 + round.Remaining * 65 / round.Fps);
            var glow = new RadialGradientBrush(Color.FromArgb(58, 79, 137, 171), Color.FromArgb(0, 31, 62, 92));
            dc.DrawEllipse(glow, null, center, 148, 145);
            for (int i = 0; i < 60; i++)
            {
                var a = i * Math.PI / 30;
                var v = new Vector(Math.Sin(a), -Math.Cos(a));
                dc.DrawLine(new Pen(i % 5 == 0 ? Palette.Muted : Palette.Line, 1), center + v * 106, center + v * (i % 5 == 0 ? 114 : 109));
            }
            dc.DrawEllipse(null, new Pen(Palette.Text, 1.3), center, 60, 60);
            dc.DrawEllipse(null, new Pen(tint, round?.Prompt == true ? 4.2 : 2.5), center, r, r);
            string label = round is null ? "准备" : round.Done ? "完成" :
                round.Remaining < 0 ? "收招" : Math.Ceiling(round.Remaining).ToString("0", CultureInfo.InvariantCulture);
            Center(label, center.X, 98, 27, tint);
            Center(!active ? "节奏练习" : round!.Prompt ? "准备按键" : $"第 {round.Beat} / 8 次", center.X, 136, 12, Palette.Text);
            for (int i = 1; i <= FramePractice.Attempts; i++)
            {
                var offset = round?.Offset(i);
                var color = offset is not null ? Math.Abs(offset.Value) <= 2 ? Ready : Hot : Palette.Muted;
                var x = center.X + (i - 4.5) * 58;
                dc.DrawRoundedRectangle(Palette.Input, new Pen(Palette.Line, 1), new(x - 26, 248, 52, 31), 4, 4);
                Center(offset?.ToString("+0.0;-0.0;0.0", CultureInfo.InvariantCulture) ?? (round is not null && (round.Done || i < round.Beat) ? "漏按" : "·"), x, 263, 13, color);
            }
            void Center(string str, double x, double y, double size, Brush color)
            {
                var ft = new FormattedText(str, CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight,
                    new Typeface("Microsoft YaHei UI"), size, color, VisualTreeHelper.GetDpi(this).PixelsPerDip);
                dc.DrawText(ft, new(x - ft.Width / 2, y - ft.Height / 2));
            }
        }
    }
}
