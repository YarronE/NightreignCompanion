using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace NightreignCompanion.App;

// The live panel and the isolated walkthrough use the same controls. Keep
// controls alive across reads so a refresh cannot take focus from a player.
internal sealed class CoachControls : StackPanel
{
    private readonly ExpeditionCoach _session;
    private readonly Action<bool> _refresh;
    private readonly Func<CoachDecision?, CoachDecision?> _validate;
    private readonly bool _practice;
    private readonly TextBlock _topic = Line(13, Palette.Blue), _action = Line(20, Palette.Gold),
        _detail = Line(14, Palette.Text), _facts = Line(13, Palette.Muted), _explanation = Line(14, Palette.Text),
        _preference = Line(13, Palette.Muted), _owner = Line(13, Palette.Blue);
    private readonly StackPanel _level = new();
    private readonly Button[] _modes;
    private readonly Button _compare, _why, _landmark, _arrival, _reject, _restore, _pause, _answer, _clue,
        _friend, _companion, _lend, _return, _lost, _church, _release, _spend, _earn, _dismiss;
    private CoachDecision? _shown;
    internal CoachDecision? Shown => _shown;
    internal event Action<CoachDecision?>? RequestChurch;


    private static TextBlock Line(double size, Brush foreground) => new()
    {
        FontSize = size, Foreground = foreground, TextWrapping = TextWrapping.Wrap,
        FontWeight = size >= 18 ? FontWeights.SemiBold : FontWeights.Normal, Margin = new(0, 2, 0, 6)
    };
    private static void Show(UIElement element, bool show) => element.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    private static void Set(TextBlock label, string? value)
    {
        value ??= "";
        if (label.Text != value) label.Text = value;
        Show(label, value.Length != 0);
    }
    internal static Button Command(string text, Action clicked)
    {
        var b = new Button { Content = text, Padding = new(9, 6, 9, 6), Margin = new(0, 2, 6, 5), FontSize = 13, MinHeight = 32 };
        b.Click += (_, _) => clicked();
        if (!SystemParameters.HighContrast)
        {
            b.SetResourceReference(StyleProperty, "ForkChoice");
            b.Foreground = Palette.Text;
            b.Background = Palette.Button;
            b.BorderBrush = Palette.Line;
        }
        return b;
    }
    private static void Highlight(Button button, bool selected)
    {
        button.FontWeight = selected ? FontWeights.Bold : FontWeights.Normal;
        button.Foreground = SystemParameters.HighContrast ? SystemColors.ControlTextBrush : selected ? Palette.Gold : Palette.Text;
        button.BorderBrush = SystemParameters.HighContrast ? SystemColors.WindowTextBrush : selected ? Palette.Gold : Palette.Line;
        button.Background = SystemParameters.HighContrast ? SystemColors.ControlBrush : selected ? Palette.Brush("#362F24") : Palette.Input;
        AutomationProperties.SetItemStatus(button, selected ? "已选" : "");
    }

    internal CoachControls(ExpeditionCoach session, Action<bool> refresh, Func<CoachDecision?, CoachDecision?> validate, bool practice = false)
    {
        _session = session;
        _refresh = refresh;
        _validate = validate;
        _practice = practice;
        Children.Add(_topic);
        Children.Add(_action);
        Children.Add(_detail);
        Children.Add(_facts);
        Children.Add(_explanation);
        var options = new UniformGrid { Columns = 2 };
        _spend = Command("先去赐福", () => Apply(d => session.Suggest(SpendChoice.Spend, d)));
        _earn = Command("先攒卢恩", () => Apply(d => session.Suggest(SpendChoice.Earn, d)));
        options.Children.Add(_spend); options.Children.Add(_earn);
        Children.Add(options);
        var help = new WrapPanel();
        Button Add(Panel panel, string text, Action action)
        {
            var button = Command(text, action);
            panel.Children.Add(button);
            return button;
        }
        _compare = Add(help, "对照我的选择", () => Apply(d => session.Compare(d)));
        _why = Add(help, "为什么", () => Apply(_ => session.Ask(CoachQuestion.Why)));
        _landmark = Add(help, "没找到", () => Apply(_ => session.Ask(CoachQuestion.Landmark)));
        _arrival = Add(help, "到了怎么做", () => Apply(_ => session.Ask(CoachQuestion.Arrival)));
        _clue = Add(help, "给我线索", () => Apply(_ => session.Clue()));
        _answer = Add(help, "这次直接告诉我", () => Apply(_ => session.Reveal()));
        _reject = Add(help, "你看错了", () => Apply(d => session.Reject(d), replan: true));
        _reject.ToolTip = "升级费用与游戏不符，撤下这次估算和方向。";
        _restore = Add(help, "恢复估算", () => { session.RestoreEstimate(); refresh(true); });
        _pause = Add(help, "先不讲", () => { session.Pause(!session.Paused); refresh(false); });
        _dismiss = Add(help, "收起回顾", () => { session.DismissRecap(); refresh(false); });
        Children.Add(help);
        Children.Add(_owner);
        var party = new WrapPanel();
        _friend = Add(party, "朋友带路", () => Lead(GuideOwner.Friend));
        _friend.ToolTip = "只听朋友的。助手不会读取语音或猜测队友位置。";
        _church = Add(party, "约在普通教堂", () => RequestChurch?.Invoke(_shown));
        _release = Add(party, "队伍走了", () => Lead(GuideOwner.Friend));
        _release.ToolTip = "取消这个集合点，不标记完成。";
        _lost = Add(party, "我跟丢了", () => { session.Follow(GuideOwner.Friend, separated: true); refresh(false); });
        _lend = Add(party, "我来提议下一站", () => Lead(GuideOwner.Player));
        _return = Add(party, "交还朋友", () => Lead(GuideOwner.Friend));
        _companion = Add(party, "助手带路", () => Lead(GuideOwner.Companion));
        Children.Add(party);
        _level.Children.Add(_preference);
        var grid = new UniformGrid { Columns = 3 };
        _modes = Enum.GetValues<CoachHelp>().Select(mode =>
            Add(grid, ExpeditionCoach.ModeName(mode), () => Choose(mode))).ToArray();
        _level.Children.Add(grid);
        if (_practice) Children.Add(_level);
    }
    private void Apply(Action<CoachDecision> action, bool replan = false)
    {
        if (_validate(_shown) is not { } current) return;
        action(current);
        _refresh(replan);
    }
    private void Lead(GuideOwner owner)
    {
        _session.Follow(owner);
        _refresh(false);
    }
    private void Choose(CoachHelp mode)
    {
        _session.Choose(mode);
        _refresh(false);
    }

    internal void Display(CoachDecision? d, bool preparing = false, bool ended = false)
    {
        _shown = d;
        var friend = _session.Owner == GuideOwner.Friend;
        var player = _session.Owner == GuideOwner.Player;
        var recap = _practice && _session.Recap != null && (preparing || ended);
        var waiting = ended ? "本局结束" : preparing ? "用初始弓就能出发" : "等画面稳定，再看下一站";
        var hint = preparing && !ended ? "不需要先配遗物。落地后打开地图，看看手里的卢恩。" : "";
        Set(_topic, recap ? "刚才这局" : d?.Title ?? (_session.Paused ? "指路已暂停" : "铁眼"));
        _action.Foreground = d?.Priority == CoachPriority.Meeting ? Palette.Blue : Palette.Gold;
        Set(_action, recap ? _session.Recap : d?.Action ?? waiting);
        Set(_detail, recap ? "下次开图，你可以先比较余额和升级费用。" :
            (!_practice || d?.Input.Needs.Solo == true) && d is { Comparison.Length: > 0 } ? d.Comparison : d?.Detail ?? hint);
        Set(_facts, _session.Question == CoachQuestion.Why && d?.Explanation.Length > 0 ? "" : d?.Facts);
        Set(_explanation, d?.Explanation);
        Show(_dismiss, recap);
        Show(_compare, d is { CanCompare: true, Comparison.Length: 0 } && _session.Proposal != null &&
            (!_practice || d.Input.Needs.Solo));
        Show(_why, d?.CanAsk == true);
        Show(_landmark, d?.CanLocate == true);
        Show(_arrival, d?.CanLocate == true);
        Show(_clue, player && d is { CanCompare: true, Help: CoachHelp.Independent });
        Show(_answer, d?.CanReveal == true && _session.Proposal == null);
        Show(_reject, d?.CanCorrect == true);
        Show(_restore, _session.Corrected && d?.Urgent != true);
        Show(_pause, !recap && !ended && d?.Urgent != true && (d != null || _session.Paused));
        _pause.Content = _session.Paused ? "继续提醒" : "先不讲";
        _pause.ToolTip = "本局暂停普通提醒，回圈和紧急恢复仍会显示。";
        Highlight(_why, _session.Question == CoachQuestion.Why);
        Highlight(_landmark, _session.Question == CoachQuestion.Landmark);
        Highlight(_arrival, _session.Question == CoachQuestion.Arrival);
        var mayLead = !ended && !recap && d?.Urgent != true && !_session.Paused;
        Set(_owner, mayLead && friend ? "朋友带路，集合点可以随时换" : "");
        Show(_friend, mayLead && !friend && !player);
        Show(_companion, mayLead && friend);
        Show(_lend, _practice && mayLead && friend);
        Show(_return, player);
        Show(_church, mayLead && friend && d?.Input is { Map: true, Located: true });
        Show(_release, friend && _session.Meeting != null);
        Show(_lost, mayLead && friend);
        Show(_spend, d?.CanCompare == true);
        Show(_earn, d?.CanCompare == true);
        _spend.Content = _session.Proposal == SpendChoice.Spend ? "你选了先升级" : player ? "先去赐福" : "现在升级";
        _earn.Content = _session.Proposal == SpendChoice.Earn ? "你选了攒卢恩" : "先攒卢恩";
        _spend.BorderBrush = _session.Proposal == SpendChoice.Spend ? Palette.Blue : Palette.Line;
        _earn.BorderBrush = _session.Proposal == SpendChoice.Earn ? Palette.Blue : Palette.Line;
        var choices = !friend && !player && d?.Urgent != true && !_session.Paused;
        Show(_level, _practice && choices);
        Set(_preference, "这次试走的提示");
        for (var i = 0; i < _modes.Length; i++) Highlight(_modes[i], (CoachHelp)i == _session.Preference);
    }
}
