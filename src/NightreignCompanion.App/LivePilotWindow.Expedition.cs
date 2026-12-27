using System.Collections.Immutable;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private readonly TextBlock _suggestion = Text("", 15, FontWeights.SemiBold), _loadout = Text("", 13), _itinerary = Text("", 13);
    private readonly TextBlock _buildWhy = Text("", 12), _deadlineLabel = Text("", 12);
    private readonly ComboBox _nightlord = new(), _buildPicker = new(), _levelGoal = new(), _manualLevel = new();
    private readonly CheckBox _autoRole = new() { Content = "从背包首格的初始武器识别角色", Foreground = Palette.Muted, Margin = new(0, 4, 0, 8) };
    private readonly List<CheckBox> _confirmedItems = [];
    private bool _editingBuild;
    private string _pickerKey = "";
    private UIElement BuildExpedition()
    {
        var panel = new StackPanel();
        _autoRole.IsChecked = _settings.AutoRole;
        _autoRole.Click += (_, _) =>
        {
            _settings = _settings with { AutoRole = _autoRole.IsChecked == true, PreferredBuild = "", BuildLocked = false, Checklist = null, Opening = null };
            SaveChoices(); RenderAdvice();
        };
        panel.Children.Add(_autoRole);
        _nightlord.ItemsSource = new[] { "自动识别夜王", "夜王未知，通用发育" }.Concat(BuildGuide.Lords.Select(x => x.Key + " · " + (x.Value.Length == 0 ? "通用发育" : x.Value))).ToArray();
        _nightlord.SelectedIndex = 0;
        _nightlord.SelectionChanged += (_, _) =>
        {
            if (_editingBuild || _nightlord.SelectedIndex < 0) return;
            SetRun(_settings with { Nightlord = _nightlord.SelectedIndex switch { 0 => "", 1 => "unknown", var k => BuildGuide.Lords.Keys.ElementAt(k - 2) } });
        };
        panel.Children.Add(_nightlord);
        var summary = new StackPanel();
        _suggestion.Foreground = Palette.Gold;
        summary.Children.Add(_suggestion);
        summary.Children.Add(_loadout);
        summary.Children.Add(_itinerary);
        panel.Children.Add(new Border { Background = Palette.Input, Padding = new(12, 9, 12, 10), Margin = new(0, 8, 0, 6), CornerRadius = new(6), Child = summary });
        _buildPicker.DisplayMemberPath = "Display";
        _buildPicker.SelectionChanged += (_, _) =>
        {
            if (!_editingBuild && _buildPicker.SelectedItem is Choice choice)
                ChooseRunBuild(choice.Id);
        };
        panel.Children.Add(_buildPicker);
        panel.Children.Add(new Expander { Header = "为什么推荐这个流派", Content = _buildWhy, Foreground = Palette.Muted });
        var adjustments = new StackPanel();
        adjustments.Children.Add(Text("当前等级", 12));
        _manualLevel.ItemsSource = new[] { "从地图读取" }.Concat(Enumerable.Range(1, 15).Select(n => n + " 级")).ToArray();
        _manualLevel.SelectedIndex = 0;
        _manualLevel.SelectionChanged += (_, _) =>
        {
            if (!_editingBuild) SetRun(_settings with { LevelOverride = _manualLevel.SelectedIndex > 0 ? _manualLevel.SelectedIndex : null });
        };
        adjustments.Children.Add(_manualLevel);
        adjustments.Children.Add(Text("下一阶段目标", 12));
        _levelGoal.ItemsSource = new[] { "自动分段 · 5 / 9 / 12 级" }.Concat(Enumerable.Range(1, 15).Select(n => n + " 级")).ToArray();
        _levelGoal.SelectedIndex = 0;
        _levelGoal.SelectionChanged += (_, _) =>
        {
            if (!_editingBuild) SetRun(_settings with { LevelTarget = _levelGoal.SelectedIndex > 0 ? _levelGoal.SelectedIndex : null });
        };
        adjustments.Children.Add(_levelGoal);
        adjustments.Children.Add(Text("勾选实际持有的物品或当前状态，用完后取消。", 12));
        var items = new WrapPanel();
        foreach (string name in BuildGuide.Materials.Append(StoneswordKey.Name).Concat(BuildGuide.Supplies.Keys)
            .Concat(BuildGuide.Builds.SelectMany(b => b.Support).Where(s => s.EndsWith("露滴") || s == "坚盾油脂")).Distinct())
        {
            var box = new CheckBox { Content = name, Foreground = Palette.Text, Margin = new(2, 4, 12, 4) };
            box.Click += (_, _) =>
            {
                if (box.IsChecked == true && !CanRecord) { box.IsChecked = false; _status.Text = "请先连接当前一局的游戏。"; return; }
                if (box.IsChecked != true) _carried.Dismiss(name);
                SetRun(_settings with { Kit = box.IsChecked == true ? _settings.Kit.Add(name) : _settings.Kit.Remove(name) });
            };
            _confirmedItems.Add(box);
            items.Children.Add(box);
        }
        adjustments.Children.Add(items);
        adjustments.Children.Add(Text("手动返程倒计时 · 最后 30 秒停止绕路", 12));
        var timer = new WrapPanel();
        foreach (int seconds in new[] { 60, 120, 180, 0 })
            timer.Children.Add(Button(seconds == 0 ? "取消" : seconds / 60 + " 分钟", () =>
            {
                _returnBy = seconds == 0 ? null : DateTimeOffset.UtcNow.AddSeconds(seconds);
                SetRun(_settings);
            }));
        adjustments.Children.Add(timer);
        adjustments.Children.Add(_deadlineLabel);
        panel.Children.Add(new Expander { Header = "等级、关键道具和返程时间", Content = adjustments, Foreground = Palette.Text });
        RefreshExpedition();
        return panel;
    }

    private DateTimeOffset _confirmedKeyAt;
    private bool RecentKey(DateTimeOffset now) => _carried.NewKey(_boundTarget, now) ||
        _settings.Kit.Contains(StoneswordKey.Name) && RunReadings.RecentChange(_confirmedKeyAt, now);

    private void SetRun(LiveSettings settings)
    {
        if (!_settings.Kit.Contains(StoneswordKey.Name) && settings.Kit.Contains(StoneswordKey.Name))
            _confirmedKeyAt = ObservationTime;
        else if (!settings.Kit.Contains(StoneswordKey.Name)) _confirmedKeyAt = default;
        _visibleRite = null;
        if (!settings.Kit.Contains(StoneswordKey.Name) && !_carried.Active(_boundTarget, ObservationTime).Contains(StoneswordKey.Name))
            _party.GaolAgreed = false;
        _settings = settings;
        if (RunSettings().Nightlord != GladiusPractice.Nightlord) _showGladiusNotes = false;
        ReplanCurrentFrame();
        RefreshExpedition();
        ShowOrbChoice();
        RenderAdvice();
    }

    private void AcceptReadings(RunReadings next)
    {
        ObserveCoach(next);
        // A confirmed level loss can move the player to a respawn point.
        // Keep the landmark reference and kit, invalidate only the position.
        if (_readings.Level is { } before && next.Level < before)
        {
            _fieldJourney = null;
            _mapDirection = _pendingMap = null;
            _board?.ClearMap();
            _lastMapDirection = _lastMapDirection?.PauseArrival(lost: true);
            _compassFrame = null;
        }
        if (_readings.Level is { } last && next.Level > last && _settings.Kit.Contains(BuildGuide.Materials[2]))
        {
            _settings = _settings with { Kit = _settings.Kit.Remove(BuildGuide.Materials[2]) };
            foreach (var item in _confirmedItems.Where(i => Equals(i.Content, BuildGuide.Materials[2]))) item.IsChecked = false;
        }
        _readings = next;
        if (RunSettings().Nightlord != GladiusPractice.Nightlord) _showGladiusNotes = false;
    }

    private void ResetExpedition(bool completed = false)
    {
        if (completed) _coach.Finish(); else _coach.Reset();
        _coachView = null;
        _lastInjury = default;
        _journeyRevision++;
        _expeditionRevision++;
        _confirmedKeyAt = default;
        _verifiedRiteRole = "";
        LeaveRite();
        _offers = null;
        _home.Reset();
        _party = new();
        _showGladiusNotes = false;
        _compassFrame = null;
        _board?.ClearMap();
        _settings = _settings with { Nightlord = "", PreferredBuild = "", BuildLocked = false, Kit = [], LevelOverride = null, LevelTarget = null, Checklist = null, Opening = null, TeamPlay = true };
        _vision?.ResetSelection(); _carried = new(); _readings = new(); _inferredRole = ""; _returnBy = null; _pickerKey = "";
        _editingBuild = true;
        try
        {
            _nightlord.SelectedIndex = 0; _manualLevel.SelectedIndex = 0; _levelGoal.SelectedIndex = 0;
            foreach (var box in _confirmedItems) box.IsChecked = false;
        }
        finally { _editingBuild = false; }
    }

    private void RefreshExpedition()
    {
        if (_editingBuild) return;
        var settings = RunSettings();
        var advice = BuildGuide.Rank(settings, _owned.Where(i => i.Weapon.Target == _boundTarget));
        var active = advice.Active;
        foreach (var box in _confirmedItems)
        {
            box.IsEnabled = CanRecord;
            if (box.Content is string name) box.IsChecked = settings.Kit.Contains(name);
        }
        RenderPlaySurface(settings, advice);
        var pickerKey = settings.Character + "/" + settings.PreferredFamily + "/" + settings.PreferredBuild + "/" +
            string.Join("|", advice.Ranked.Select(o => o.Spec.Name + o.Search));
        if (_pickerKey != pickerKey)
        {
            _editingBuild = true;
            try
            {
                var choices = new[] { new Choice("", "自动推荐 · 跟随本局装备") }.Concat(advice.Ranked.Select(o =>
                    new Choice(o.Spec.Name, "倾向 · " + o.Spec.Name + "    " + o.Search))).ToArray();
                _buildPicker.ItemsSource = choices;
                _buildPicker.SelectedItem = choices.FirstOrDefault(c => c.Id == settings.PreferredBuild) ?? choices[0];
                _pickerKey = pickerKey;
            }
            finally { _editingBuild = false; }
        }
        _suggestion.Text = advice.Label + " · " + settings.Character + " / " + active.Spec.Name;
        _loadout.Text = advice.Matchup + "\n" + advice.PivotNote + active.Evidence + "\n" + advice.CostNote + active.Spec.Tactic;
        var plan = _mapDirection?.Journey ?? _fieldJourney;
        _itinerary.Text = !Coaching(settings) && plan is { HasNext: true } ? plan.Objective + "\n" + string.Join(" → ", plan.Steps.Select(s => s.Name)) : "";
        _itinerary.Visibility = _itinerary.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _buildWhy.Text = string.Join("\n", advice.Ranked.Select((o, i) => (i + 1) + "  " + o.Spec.Name + " · " + o.Evidence +
            (advice.Counter.Length > 0 && o.Spec.Affinity == advice.Counter ? " · 针对夜王" : ""))) +
            "\n综合已见的关键武器、道具、夜王和出手习惯。手选决定开局，关键装备到手后再评估。候选武器未计入背包。\n" +
            "依据为本机物品表、EIP Gaming、Mobalytics 与社区攻略。等级为自定目标，掉落以本局为准。";
        _deadlineLabel.Text = _returnBy is { } due ? ReserveReached(DateTimeOffset.UtcNow) ? "停止绕路，先回圈" :
            "剩余 " + Math.Max(0, (int)(due - DateTimeOffset.UtcNow).TotalSeconds) + " 秒" : "";
    }
}
