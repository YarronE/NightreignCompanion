using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace NightreignCompanion.App;

// Qualitative tells for the normal encounter. No event or timing profile is
// derived from these notes. Sources are linked in docs/BUILD-GUIDE.md.
internal sealed class GladiusPractice : StackPanel
{
    internal const string Nightlord = "三头野兽";
    internal const string ShortHelp = "链剑横扫，防第二下。嘴泛紫光，拉开防抓。嘴里冒火，往侧面跑。";
    private sealed record Tell(string Signal, string Response, string Reason);
    private static readonly Tell[] Notes =
    [
        new("回头咬住背剑，转身甩出锁链", "横扫可能有两下", "停手看剑。剑扫到面前时滚，第一下过后看它会不会回扫。站得远也要防。"),
        new("链剑甩上头顶，在高处放慢", "防直线下砸", "抬头看链剑，别在刚拔剑时连滚。先离开正面，留一次翻滚应对下砸。"),
        new("停下来，嘴边泛紫光", "拉开距离防抓取", "靠得太近容易被咬住。别再补一箭，向后拉开或绕到身后。"),
        new("远处几张嘴里同时冒火", "向左或向右跑", "喷火起手很快。停下瞄准，横着离开正面。分身也会喷火。"),
        new("前爪抬起，身体立起来", "防连续前扑", "等扑过来再迎着它滚，落地后先看有没有下一扑。"),
        new("本体分成三只，视野里只剩一只", "先找另外两只", "单人时先拉开，把三只都留在视野里。别追着一只射，让另外两只从背后扑上来。")
    ];
    private readonly Button _mode = new() { HorizontalAlignment = HorizontalAlignment.Right };
    private readonly TextBlock _progress = Text("", 13, Palette.Muted);
    private readonly StackPanel _list = new();
    private readonly HashSet<Tell> _opened = [];
    private bool _recall;
    internal int Revealed => _opened.Count;
    internal bool Recalling => _recall;

    internal GladiusPractice()
    {
        Margin = new Thickness(8, 4, 8, 4);
        var top = new DockPanel { Margin = new(0, 0, 0, 8) };
        _mode.Click += (_, _) => ShowAnswers(_recall);
        DockPanel.SetDock(_mode, Dock.Right);
        top.Children.Add(_mode);
        top.Children.Add(_progress);
        Children.Add(top);
        Children.Add(_list);
        Children.Add(Text("仅适用于普通三头野兽。根据肉眼看到的动作判断，距离和连招都会影响时机。", 12, Palette.Muted));
        Children.Add(Text("参考  游民星空 · PC Gamer · Mobalytics · GamesRadar+", 12, Palette.Muted));
        ShowAnswers(true);
    }

    private static TextBlock Text(string value, int size, Brush color) => new()
    {
        Text = value, FontSize = size, Foreground = color, TextWrapping = TextWrapping.Wrap,
        VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 2, 0, 2)
    };

    internal void ShowAnswers(bool all)
    {
        _recall = !all;
        _mode.Content = all ? "遮住躲法，练判断" : "查看全部";
        _opened.Clear();
        _list.Children.Clear();
        var order = Notes.ToArray();
        if (_recall) Random.Shared.Shuffle(order);
        foreach (var note in order)
        {
            if (all) _opened.Add(note);
            var row = new Button
            {
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Background = Palette.Panel,
                BorderThickness = new(2, 0, 0, 0), BorderBrush = Palette.Line,
                Margin = new(0, 0, 0, 8), Padding = new(12, 7, 12, 7)
            };
            void Render()
            {
                var visible = _opened.Contains(note);
                var stack = new StackPanel();
                var head = new DockPanel();
                var action = Text(visible ? note.Response : "看躲法", 14, visible ? Palette.Gold : Palette.Blue);
                action.Margin = new(12, 2, 0, 2);
                DockPanel.SetDock(action, Dock.Right); head.Children.Add(action);
                head.Children.Add(Text(note.Signal, 15, Palette.Text));
                stack.Children.Add(head);
                if (visible) stack.Children.Add(Text(note.Reason, 13, Palette.Muted));
                row.BorderBrush = visible ? Palette.Gold : Palette.Line;
                row.Content = stack;
                row.ToolTip = visible ? "点一下隐藏躲法" : "点一下查看躲法";
            }
            row.Click += (_, _) =>
            {
                if (!_opened.Remove(note)) _opened.Add(note);
                Render();
                UpdateCount();
            };
            Render();
            _list.Children.Add(row);
        }
        UpdateCount();
    }

    private void UpdateCount() => _progress.Text = _recall ?
        $"先想怎么躲，再点开核对    {Revealed} / {Notes.Length}" : "看到这些动作时，先停手看清下一招";
}
