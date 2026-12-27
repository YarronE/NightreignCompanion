using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private static IEnumerable<FrameworkElement> Controls(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is FrameworkElement control) yield return control;
            foreach (var nested in Controls(child)) yield return nested;
        }
    }

    private static void Proof(FrameworkElement visual, string name)
    {
        visual.UpdateLayout();
        var bitmap = new RenderTargetBitmap((int)visual.ActualWidth, (int)visual.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var file = new PngBitmapEncoder();
        file.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = File.Create(Path.Combine(RepositoryPaths.FindRoot(), "local", "validation", "coach-" + name + ".png"));
        file.Save(output);
    }

    private static void Press(FrameworkElement root, string caption)
    {
        root.UpdateLayout();
        var button = Controls(root).OfType<Button>().FirstOrDefault(b => b.IsVisible && b.IsEnabled &&
            (b.Content as string == caption || System.Windows.Automation.AutomationProperties.GetName(b) == caption));
        if (button == null) throw new InvalidOperationException("Missing enabled control: " + caption);
        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
        root.UpdateLayout();
    }

    private static void CheckPractice(Action<bool, string> check)
    {
        var practice = new CoachPracticeWindow
        {
            ShowActivated = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -16000, Top = -16000
        };
        try
        {
            practice.Show();
            practice.UpdateLayout();
            var panel = Controls(practice).OfType<CoachControls>().Single();
            void Click(string text) => Press(practice, text);
            check(panel.Shown is { Leg.Name: "赐福", Input.Needs.Runes: 11302 } &&
                panel.Shown.Action.Contains("北"), "an empty-library Ironeye rehearsal sends the first affordable level north");
            Click("为什么");
            check(panel.Shown!.Explanation.Contains($"{3380:N0}"), "the explanation subtracts one ordinary price, not the whole purse");
            Proof(practice, "walk");
            Click("没找到");
            check(panel.Shown!.Explanation.Contains("往上"), "the visible landmark points up from the player on this layout");
            Click("只给线索");
            check(panel.Shown is { Leg: null, Help: CoachHelp.Clue, Explanation: "", CanPlan: false },
                "switching to a clue clears the open answer, itinerary and highlights");
            Click("自己试");
            check(panel.Shown is { Leg: null, Silent: true, CanReveal: true }, "self-directed map has no unsolicited answer");
            Click("这次直接告诉我");
            check(panel.Shown?.Leg?.Name == "赐福", "an explicit request restores one leg");
            Click("你看错了");
            check(panel.Shown is { Leg: null, Facts: "", CanCorrect: false }, "reported costs suppress the former calculation");
            Click("恢复估算");
            Click("直接带路");
            Click("赐福");
            check(panel.Shown is { Leg: null, CanMarkSite: true }, "arriving at the grace is not yet an observed level change");
            Click("在赐福升一级");
            check(Controls(practice).OfType<TextBlock>().Any(t => t.IsVisible && t.Text == "2 级 → 3 级"),
                "the simulated increase produces one neutral recap");
            Click("换一局，跟朋友走");
            check(panel.Shown is { Leg: null, Flag: null }, "friend leadership starts without a guessed meeting");
            Click("大教堂");
            check(panel.Shown is { Leg: null, Flag.Kind: PoiKind.GreatChurch } &&
                !panel.Shown.Action.Contains("祭坛"), "a Great Church is not an ordinary church");
            Click("我跟丢了");
            check(panel.Shown is { Flag: null } && panel.Shown.Action.Contains("再标"), "regroup clears the flag and offers one request");
            Click("约在普通教堂");
            check(panel.Shown is { Leg: null, Flag.Kind: PoiKind.Church }, "manual church meeting has a flag but no optimized detour");
            Proof(practice, "meet");
            Click("去约好的地点");
            check(panel.Shown!.Action.Contains("祭坛") && !panel.Shown.Action.Contains("拿到"), "altar task never establishes pickup");
            Click("队伍走了");
            check(panel.Shown is { Flag: null, Leg: null }, "leaving releases the task without recording collection");
            Click("我来提议下一站");
            check(panel.Shown is { Help: CoachHelp.Independent, Leg: null, Input.Needs.Runes: 5000 }, "borrowed decision starts neutral on another layout");
            practice.Width = 900; practice.Height = 600;
            Proof(practice, "choose");
            Click("给我线索");
            check(panel.Shown is { Help: CoachHelp.Clue, Leg: null }, "the loan supports a question without a highlighted answer");
            Click("先去赐福");
            Click("对照一下我的提议");
            check(panel.Shown?.Leg?.Name == "营地" && panel.Shown.Explanation.Contains($"{2922:N0}"),
                "comparing a proposed grace while short on runes suggests an observed camp and a current gap");
            Proof(practice, "compare");
            Click("交还朋友");
            Click("换张图和余额，再试一次");
            check(panel.Shown is { Help: CoachHelp.Independent, Leg: null, Input.Needs.Runes: 9000 },
                "a new loan has no old highlight or one-shot request");
            Click("先去赐福");
            Click("对照一下我的提议");
            check(panel.Shown is { Leg.Name: "赐福" } && !panel.Shown.Action.Contains("向北"),
                "the alternative layout uses its own grace, not a memorized direction");
            Click("自己再走两张图");
            bool Has(string word) => Controls(practice).OfType<TextBlock>().Any(t => t.IsVisible && t.Text.Contains(word));
            string Choices() => string.Join("/", Controls(practice).OfType<Button>().Where(b => b.IsVisible &&
                b.Content as string is "先去赐福" or "先攒卢恩").Select(b => b.Content));
            check(Has($"{5000:N0}") && !Has($"{2922:N0}") && Choices() == "先去赐福/先攒卢恩",
                "the optional solo pair starts without an answer or a score");
            Click("先去赐福");
            Click("换张图，先不看建议");
            check(Has($"{9000:N0}") && !Has($"{1078:N0}") && !Has($"{2922:N0}") &&
                !Has("你选了") && Choices() == "先攒卢恩/先去赐福",
                "the second map swaps choices without revealing the earlier comparison");
            Proof(practice, "solo");
            Click("营地");
            Click("一起看两次选择");
            check(Has($"{1078:N0}") && Has($"{2922:N0}") && Has("赐福能补药") && Has("少带") && Has("向南"),
                "the joint comparison explains both trade-offs and maps the first decision");
            Click($"第二张    ·    {9000:N0}    ·    你选了攒卢恩");
            check(Has("向东") && !Has("向南"), "reviewing the other decision restores its own map and bearing");
            Proof(practice, "review");
            Click("换个顺序，重新走两张图");
            check(Has($"{9000:N0}") && !Has($"{1078:N0}") && !Has("你选了"), "a reversed pair starts with no previous summary");
            Click("给我线索");
            check(Has("够升一级吗") && !Has("向东"), "a voluntary hint in a solo pair withholds the bearing");
            Click("这次直接告诉我");
            check(Has("向东"), "a solo player can always request the answer");
            Click("赐福");
            Click("换张图，先不看建议");
            check(Has($"{5000:N0}") && !Has("向东") && !Has("向南"), "explicit help applies to one decision");
            Click("先攒卢恩");
            Click("一起看两次选择");
            check(Has("正好能") && Has("先攒卢恩可以") && Has("向东"),
                "both orders work without prescribing a fixed button or scoring the player");
            Click("回到朋友的提议");
            check(panel.IsVisible && !Has("正好能") && panel.Shown is { Leg: null, Help: CoachHelp.Independent },
                "returning to the friend drops both simulated choices");
        }
        finally { practice.Close(); }
    }
    private static void CheckCoachBoard(Action<bool, string> check)
    {
        var live = new LivePilotWindow(true, coachPreferences: new(null))
        {
            Width = 990, Height = 620, ShowActivated = false, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.Manual, Left = -16000, Top = -16000
        };
        try
        {
            live._settings = new() { Temporary = true };
            live.Show();
            live.RefreshExpedition();
            Proof(live, "entry");
            Press(live, "开启铁眼带练");
            check(live._coach.Enabled && live.RunSettings().Character == "铁眼" && live._settings.AutoRole &&
                live._settings.Character == "追踪者", "the board offers an Ironeye start without rewriting a stored role");
            Proof(live, "ready");
            Press(live, "关闭带练");
            check(live.RunSettings().Character == "追踪者" && !live._coach.Enabled, "opting out restores the previous workflow");
            var sim = live.ReadyLesson();
            var m = sim.MapMoment();
            var board = live._board!;
            var panel = Controls(board).OfType<CoachControls>().Single();
            var opt = live.RunSettings();
            void Paint(CoachDecision decision)
            {
                board.Render(opt, BuildGuide.Rank(opt, live._owned), [.. live._owned], m.Fix, live.CoachCard(decision));
                live.UpdateLayout();
            }
            Paint(live._coach.Decide(m));
            check(panel.Shown?.Leg?.Name == "赐福" && panel.IsVisible, "the board consumes the same selected leg as the field card");
            live._coach.Choose(CoachHelp.Independent);
            Paint(live._coach.Decide(m));
            check(panel.Shown is { Leg: null, CanPlan: false } && Controls(board).OfType<Button>()
                .Count(b => b.IsVisible && b.Content as string is "现在升级" or "先攒卢恩" && b.BorderBrush == Palette.Line) == 2 &&
                !Controls(board).OfType<TextBlock>()
                .Any(t => t.IsVisible && (t.Text.Contains("赐福") || t.Text.Contains("监牢"))),
                "independent mode hides the answer across the live panel, including the previous stop rows");
            var saved = panel.Shown;
            live.BindFrameTarget(sim.Target with { Generation = 4 });
            check(live._coachView == null && !live.CurrentCoach(saved, out _),
                "a late response from an old source cannot modify the new decision");
        }
        finally { live.Close(); }
    }
}
