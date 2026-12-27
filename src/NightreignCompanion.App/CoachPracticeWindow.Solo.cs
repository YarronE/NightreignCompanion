using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace NightreignCompanion.App;

internal sealed partial class CoachPracticeWindow
{
    private SoloPractice? _solo;
    private void StartSolo(bool richFirst)
    {
        _solo = new(richFirst);
        Render();
    }
    private void RenderSolo(SoloPractice solo)
    {
        var decision = solo.View;
        var needs = decision.Input.Needs;
        var which = solo.Index == 0 ? "第一张" : "第二张";
        var panel = new StackPanel();
        void Line(string text, int size, Brush brush)
        {
            var label = Text(text, size, brush);
            if (size >= 17) label.FontWeight = FontWeights.SemiBold;
            label.Margin = new(0, 2, 5, 9);
            panel.Children.Add(label);
        }
        Button Add(Panel parent, string label, Action click, bool active = false)
        {
            var b = CoachControls.Command(label, () =>
            {
                if (!ReferenceEquals(_solo, solo)) return;
                click(); Render();
            });
            if (active)
            {
                b.BorderBrush = Palette.Blue;
                b.FontWeight = FontWeights.SemiBold;
                System.Windows.Automation.AutomationProperties.SetItemStatus(b, "已选");
            }
            parent.Children.Add(b);
            return b;
        }
        _map.Display(solo.Map, decision, solo.Reviewing);
        _readings.Text = $"模拟    ·    单人    ·    {needs.Level} 级    ·    {needs.Runes:N0} 卢恩    ·    4 瓶药";
        _reply.Text = solo.Reviewing ? which + "    ·    " + decision.Action : solo.Note;
        _situation.Text = solo.Reviewing ? "这两次你先看了什么？下次地点换了，也可以这样判断。" :
            "这局想尽快升到 3 级。圈内暂时安全，营地外围有能应付的小怪。你会先去哪儿？";
        _advance.Visibility = solo.Choice.HasValue || solo.Reviewing ? Visibility.Visible : Visibility.Collapsed;
        _advance.Content = solo.Reviewing ? "回到朋友的提议" : solo.Index == 0 ? "换张图，先不看建议" : "一起看两次选择";
        _again.Content = solo.Index == 0 && !solo.Reviewing && solo.Choice == null ?
            "交换两张图的顺序" : "换个顺序，重新走两张图";
        if (!solo.Reviewing)
        {
            Line("自己试    ·    " + which + " / 共两张", 13, Palette.Blue);
            Line("这一站，你来选", 20, Palette.Text);
            Line(decision.Facts, 14, Palette.Text);
            var row = new UniformGrid { Columns = 2, Margin = new(0, 3, 0, 6) };
            panel.Children.Add(row);
            // Vary button order independently of the wallet and the map.
            foreach (var choice in solo.Index == 0 ? new[] { SpendChoice.Spend, SpendChoice.Earn } :
                         new[] { SpendChoice.Earn, SpendChoice.Spend })
            {
                var label = choice == SpendChoice.Spend ? "先去赐福" : "先攒卢恩";
                Add(row, label, () => solo.Select(choice), solo.Choice == choice);
            }
            Line("两次选完再一起聊。需要帮忙，随时问。", 14, Palette.Muted);
            if (decision.Help != CoachHelp.Independent) Line(decision.Action, 17, Palette.Gold);
            if (decision.Help == CoachHelp.Direct) Line(decision.Detail, 14, Palette.Text);
            var help = new WrapPanel();
            panel.Children.Add(help);
            if (decision.Help == CoachHelp.Independent) Add(help, "给我线索", () => solo.Help(CoachHelp.Clue));
            if (decision.Help != CoachHelp.Direct) Add(help, "这次直接告诉我", () => solo.Help(CoachHelp.Direct));
            if (decision.Help != CoachHelp.Independent) Add(help, "收起提示", () => solo.Help(CoachHelp.Independent));
        }
        else
        {
            Line("两次都想升到 3 级", 20, Palette.Text);
            Line("点下面任一行，回看当时的地图。", 13, Palette.Muted);
            for (int i = 0; i < 2; i++)
            {
                var id = i;
                var example = solo.Answer(id);
                var choice = example.Choice == SpendChoice.Spend ? "你选了赐福" : "你选了攒卢恩";
                var label = (i == 0 ? "第一张" : "第二张") + $"    ·    {example.Answer.Input.Needs.Runes:N0}    ·    {choice}";
                Add(panel, label, () => solo.Inspect(id), id == solo.Index);
                Line(example.Answer.Comparison, 15, Palette.Text);
                Line(example.Answer.Explanation, 13, Palette.Muted);
            }
        }
        _scroll.Content = panel;
        _scroll.ScrollToTop();
    }
}
