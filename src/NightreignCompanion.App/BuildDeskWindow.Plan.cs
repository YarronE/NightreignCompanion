using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using NightreignCompanion.Core;

namespace NightreignCompanion.App;

internal sealed partial class BuildDeskWindow
{
    internal static Brush Tint(string color) => color switch
    {
        "红" => Clay,
        "蓝" => Palette.Blue,
        "黄" => Palette.Gold,
        "绿" => Positive,
        _ => Palette.Text
    };
    private static void Section(StackPanel panel, string heading, string text, bool first = false)
    {
        var title = Copy(heading, 13, Palette.Blue, true);
        title.Margin = new(0, first ? 0 : 10, 0, 2);
        panel.Children.Add(title);
        panel.Children.Add(Copy(text, 14, Palette.Text));
    }
    private void Choose(string name)
    {
        _selectedStyle = name;
        _locked = false;
        Rebuild();
    }

    private BuildOption OpeningOption => _advice.Ranked.First(o => o.Spec.Name == _intent.Build.Name);
    private void RenderBranches()
    {
        _branches.Children.Clear();
        var fromCollection = _fits.Any(f => f.Supported);
        var follow = Command(fromCollection ? "按遗物推荐" : "自动推荐", () => Choose(""), _selectedStyle.Length == 0);
        follow.Margin = new(0, 0, 0, 7);
        _branches.Children.Add(follow);
        follow.ToolTip = "先看合用的专用词条和夜王弱点。捡到关键装备后会重新比较。";
        if (!fromCollection)
        {
            var intro = !_collection.Owned.IsEmpty ? "先按夜王和武器选。" :
                _pendingCount > 0 ? $"收藏中有 {_pendingCount} 件待核对" : "还没有遗物记录";
            _branches.Children.Add(Copy(intro, 13));
        }
        var list = fromCollection ? _fits.Select(f => _advice.Ranked.First(o => o.Spec.Name == f.Build.Name)) : _advice.Ranked;
        var first = true;
        foreach (var option in list)
        {
            var spec = option.Spec;
            var active = spec.Name == _intent.Build.Name;
            var contents = new StackPanel();
            var heading = new DockPanel();
            var fit = _fits.FirstOrDefault(c => c.Build.Name == spec.Name);
            var mark = Copy(first ? "推荐" : fit?.Supported == true ? fit.Coverage : "", 12,
                first ? Palette.Gold : fit?.Supported == true ? Positive : Palette.Muted, true);
            DockPanel.SetDock(mark, Dock.Right); heading.Children.Add(mark);
            heading.Children.Add(Copy(spec.Name, 15, active ? Palette.Gold : Palette.Text, active));
            contents.Children.Add(heading);
            var focus = option.ItemGoal.Length > 0 ? option.ItemGoal : spec.Keys.Length > 0 ? spec.Keys[0] :
                spec.Pair || spec.Partner != null ? spec.Equipment : CommunityLibrary.Goals(spec).First().Title;
            var detail = fit is { Supported: true } ?
                string.Join("、", fit.Focus.Take(2).Select(t => t.Title)) :
                fit?.TeamOnly == true ? "更适合组队" :
                option.HasKey || option.HeldItem.Length > 0 ? option.Status : focus;
            contents.Children.Add(Copy(detail, 12, fit?.Supported == true ? Positive : Palette.Muted));
            var button = Command(spec.Name, () => Choose(spec.Name));
            AutomationProperties.SetName(button, spec.Name);
            button.Content = contents;
            button.Background = active ? Active : Brushes.Transparent;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.Padding = new(9, 7, 9, 7);
            button.Margin = new(0, 0, 0, 3);
            button.ToolTip = fit?.Detail ?? spec.Tactic;
            _branches.Children.Add(button);
            first = false;
        }
    }

    private void RenderAbout()
    {
        var s = _intent.Build;
        _about.Children.Clear();
        var more = new StackPanel();
        var links = new WrapPanel { Margin = new(0, 1, 0, 5) };
        var name = Copy(s.Name + "  ", 25, Palette.Gold, true);
        links.Children.Add(name);
        var related = Command("攻略  →", () => ToggleReading(true, true));
        var video = CommunityLibrary.Reading["t00"];
        var chapter = LinkButton(video, "遗物视频  " + video.TimeCode(_character) + "  ↗", _character);
        foreach (var button in new[] { related, chapter })
        {
            button.Padding = new(9, 5, 9, 5); button.VerticalAlignment = VerticalAlignment.Center;
            links.Children.Add(button);
        }
        _about.Children.Add(links);
        if (PickedFit is { } fit && !_wishlist)
        {
            var evidence = fit.Supported && Chosen != null
                ? fit.Focus.Where(t => Chosen.Effects.Contains(t.Id)).Select(t => t.Title).ToArray() : [];
            var lead = evidence.Length > 0 ? "可配 " + string.Join("、", evidence) + (fit.ConditionalOnly ? "，先确认对应伤害来源。" : "") :
                _alternative > 0 ? "备选组合没有首选的关键词条。" : fit.Why;
            _about.Children.Add(Copy(lead, 14, evidence.Length > 0 ? Positive : Palette.Muted, true));
            if (_alternative == 0 && fit == _fits[0] && fit.CompareWith(_fits.ElementAtOrDefault(1), _intent.Nightlord) is { Length: > 0 } reason)
                more.Children.Add(Copy(reason, 14));
        }
        if (_advice.Switched) _about.Children.Add(Copy("按当前背包，" + _advice.PivotNote, 14, Palette.Gold));
        if (s.Early != s.Tactic) more.Children.Add(Copy(s.Tactic, 14, Palette.Text));
        var context = new StackPanel();
        var preview = _gear.Length == 0 || _seed.Character != _character;
        context.Children.Add(Copy(preview && _intent.Counter.Length > 0 ? _intent.Nightlord + "  ·  弱点 " + _intent.Counter :
            _advice.Matchup, 14, _advice.CounterReady ? Positive : Palette.Gold, true));
        var matchup = CommunityLibrary.Matchup(_intent.Nightlord).FirstOrDefault(r => r.Kind == "资料");
        if (!preview || OpeningOption.HeldItem.Length > 0 || OpeningOption.Support.Length > 0 || OpeningOption.OpeningBenefit.Length > 0)
            context.Children.Add(Copy(OpeningOption.Evidence, 13));
        else if (matchup == null)
            context.Children.Add(Copy("先核对初始武器「" + BuildGuide.Starters[_character].Name + "」的属性。", 13));
        if (matchup != null)
        {
            var tip = Copy(matchup.Note, 13, Palette.Blue);
            tip.Margin = new(0, 4, 0, 0);
            context.Children.Add(tip);
        }
        _about.Children.Add(new Border
        {
            Child = context,
            CornerRadius = new(5),
            Margin = new(0, 12, 0, 0),
            Background = Palette.Button,
            Padding = new(12, 9, 12, 9)
        });
        Section(_about, "落地后", s.Early.Length > 0 ? s.Early : s.Tactic);
        var keys = new List<string>();
        if (s.Pair) keys.Add(s.Equipment + "，核对两个独立装备格");
        if (s.Examples is { Length: > 0 }) keys.Add("例如" + string.Join("、", s.Examples));
        if (s.Keys.Length > 0) keys.Add(string.Join("、", s.Keys));
        if (s.Technique.Length > 0) keys.Add("先核对" + s.Technique + "，武器名只供筛选");
        if (OpeningOption.ItemGoal.Length > 0) keys.Add(OpeningOption.HeldItem.Length > 0 ? OpeningOption.HeldItem : OpeningOption.ItemGoal);
        if (s.Partner != null) keys.Add("搭配" + s.PartnerName);
        if (keys.Count > 0) Section(_about, "优先留意", string.Join("  /  ", keys));
        Section(_about, "没拿到时", s.Fallback);
        if (!_rehearsal) RenderPickups();
        if (s.Support.Length > 0) Section(more, "局内可搭配", string.Join("、", s.Support.Take(4)));
        more.Children.Add(Line());
        var anchor = CommunityLibrary.References(s).First(x => x.Color != null);
        more.Children.Add(Copy("可追的固定遗物", 13));
        var inspect = LinkButton(anchor, anchor.Color + "    " + anchor.Title + "    ↗", _character);
        inspect.Foreground = Tint(anchor.Color!);
        inspect.Margin = new(0, 6, 0, 5);
        more.Children.Add(inspect);
        more.Children.Add(Copy(anchor.Note, 13, Palette.Text));
        more.Children.Add(Copy(anchor.Obtain ?? "", 12, Palette.Gold));
        _about.Children.Add(new Expander
        {
            Header = "打法与固定遗物", Content = more, Margin = new(0, 14, 0, 6),
            Foreground = Palette.Blue, FontSize = 14
        });
    }
    private (RehearsalPickup Item, BuildAdvice After)[] TrialOptions()
    {
        // Model the *start* of this plan, irrespective of any live inventory.
        var seed = TrialSeed();
        var counter = _intent.Counter;
        var options = _fits.Length > 0 ? _fits.Select(f => f.Build) : _advice.Ranked.Select(o => o.Spec);
        return [.. options.Where(b => _team || !BuildGuide.TeamSpecialist(b) || b.Name == _intent.Build.Name)
            .SelectMany(b => RehearsalPickup.Options(b, counter)).Distinct()
            .Select(item => (Item: item, After: item.Preview(seed, _trialItems.Value)))
            .Where(t => t.After.Active.Enabler.Length > 0 &&
                (t.After.Active.Spec.Pair || t.After.Active.Enabler == t.Item.Weapon || t.After.Active.Enabler == t.Item.Supply))
            .OrderByDescending(t => !t.After.Switched).ThenByDescending(t => t.After.CounterReady)
            .ThenByDescending(t => t.After.Active.EnablerAffinity.Length > 0)
            .DistinctBy(t => t.After.Active.Spec.Name).Take(2)];
    }

    private void RenderPickups()
    {
        var options = TrialOptions();
        if (options.Length == 0) return;
        var title = Copy("试试掉落后的路线", 13);
        title.Margin = new(0, 10, 0, 4);
        _about.Children.Add(title);
        var row = new WrapPanel();
        foreach (var (item, after) in options)
        {
            var outcome = after.Switched ? "转" + after.Active.Spec.Name : "继续" + after.Active.Spec.Name;
            var button = Command(item.Display + "  →  " + outcome, () => TryMap(item));
            button.Padding = new(8, 5, 8, 5);
            button.FontSize = 12;
            button.ToolTip = after.PivotNote + after.Matchup + "\n从初始武器开始试配，不影响本局。";
            button.Margin = new(0, 0, 7, 5);
            row.Children.Add(button);
        }
        _about.Children.Add(row);
    }

    private void SelectVessel(string name)
    {
        _vesselName = name; _alternative = 0;
        Rebuild();
    }
    private void ChooseSet(int index)
    {
        _alternative = index;
        RenderPick();
    }
    private void RenderEquipment()
    {
        var plan = Plan;
        var chosen = Chosen;
        var vessel = plan.Vessel;
        _equipment.Children.Clear();
        var top = new WrapPanel { Orientation = Orientation.Horizontal };
        var choices = new WrapPanel { Orientation = Orientation.Horizontal };
        var target = Command(_wishlist ? "按收藏试配" : "看目标配装", () => ShowTargets(!_wishlist));
        target.Padding = new(8, 5, 8, 5); target.FontSize = 12;
        choices.Children.Add(target);
        for (int i = 0; !_wishlist && i < plan.Sets.Length; i++)
        {
            var index = i;
            var option = Command(i == 0 ? "首选" : "备选 " + i, () => ChooseSet(index), index == _alternative);
            option.Padding = new(9, 5, 9, 5);
            option.FontSize = 12; option.ToolTip = plan.Sets[i].Summary;
            choices.Children.Add(option);
        }
        var heading = Copy(_wishlist ? "目标配装" : "开局遗物", 17, Palette.Text, true);
        heading.Margin = new(0, 2, 16, 5);
        top.Children.Add(heading);
        top.Children.Add(choices);
        _equipment.Children.Add(top);
        if (_wishlist) { RenderTargets(); return; }
        if (_collection.Owned.Length == 0)
        {
            _equipment.Children.Add(Copy("在遗物仪式查看供具，再逐件查看前 3 槽。", 14, Palette.Gold));
        }
        else
        {
            VesselSelector(vessel, false);
            if (!vessel.Recorded)
                _equipment.Children.Add(Copy(vessel.Simulation ? "模拟槽位，请先记录实际槽色。" :
                    "先确认已解锁这件供具。", 13, vessel.Simulation ? Clay : Palette.Gold));
            for (var i = 0; i < 3; i++) RenderSlot(i, vessel.Slots[i], chosen?.Slots[i]);
            if (_plans[0].BestScore > plan.BestScore)
            {
                var improve = Command("比较更匹配的" + _plans[0].Vessel.Name + "  →", () => SelectVessel(_plans[0].Vessel.Name));
                improve.Margin = new(0, 8, 0, 0); _equipment.Children.Add(improve);
            }
        }
        _equipment.Children.Add(Line());
        var missing = plan.Missing(chosen).ToArray();
        if (missing.Length > 0)
        {
            _equipment.Children.Add(Copy(chosen == null ? "优先找" : "还可以补", 15, Palette.Text, true));
            foreach (var trait in missing)
            {
                var goal = new DockPanel { Margin = new(0, 7, 0, 0), ToolTip = trait.Labels[0] };
                var name = Copy(trait.Title, 14, Palette.Gold, true);
                name.Width = 120; name.VerticalAlignment = VerticalAlignment.Top;
                goal.Children.Add(name); goal.Children.Add(Copy(trait.Tip(_team), 13));
                _equipment.Children.Add(goal);
            }
        }
        var covered = plan.Goals.Except(missing).ToArray();
        if (covered.Length > 0)
        {
            var matches = new StackPanel();
            foreach (var trait in covered) Section(matches, trait.Title, trait.Tip(_team));
            _equipment.Children.Add(new Expander
            {
                Header = $"能用上的词条  ·  {covered.Length} 项", Content = matches, Foreground = Positive,
                Margin = new(0, 12, 0, 2), FontSize = 14
            });
        }
        if (_collection.Owned.Length == 0) return;
        var skipped = plan.Collection.Where(r => !r.Eligible).ToArray();
        if (skipped.Length == 0) return;
        var excluded = new StackPanel();
        foreach (var r in skipped)
        {
            var reason = r.Block.Length > 0 ? r.Block : "当前打法没有确认收益";
            var view = Copy($"{RelicVessels.Label(r.Item.Color)}   {r.Item.Name}  ·  {reason}", 12);
            view.ToolTip = string.Join("\n", r.Item.Effects); excluded.Children.Add(view);
        }
        _equipment.Children.Add(new Expander
        {
            Header = $"未采用的候选  ·  {skipped.Length} 件",
            Content = excluded,
            Margin = new(0, 12, 0, 6),
            Foreground = Palette.Muted
        });
    }
    private void ShowTargets(bool wishlist)
    {
        _wishlist = wishlist;
        RenderPick();
        _rightScroll.ScrollToTop();
    }

    private void VesselSelector(VesselChoice vessel, bool targets)
    {
        if (vessel.Simulation)
        {
            _equipment.Children.Add(Copy("未记录供具，先看三项用途", 14, Palette.Gold));
            return;
        }
        Button select = null!;
        select = Command(vessel.Display + "   ▾", () =>
            Pick(select, new[] { new MenuEntry("跟随已记录的槽色，未记录时自动比较", () => SelectVessel(""), _vesselName.Length == 0) }
                .Concat(_plans.Select(p => new MenuEntry(p.Vessel.Display + (targets ? "" : "    " +
                    (p.Sets.Length == 0 ? "暂无匹配" : "可放 " + p.Sets[0].Items.Count() + " 件")),
                    () => SelectVessel(p.Vessel.Name), _vesselName == p.Vessel.Name)))));
        select.HorizontalContentAlignment = HorizontalAlignment.Left;
        select.Margin = new(0, 10, 0, 6);
        select.ToolTip = targets ? "把收集目标限制在指定供具内" : "切换供具，比较普通槽颜色与当前收藏";
        _equipment.Children.Add(select);
    }

    private TargetLoadout TargetPlan() => TargetLoadout.Find(_intent, _vesselName.Length > 0 || Plan.Vessel.Recorded
        ? [Plan.Vessel] : RelicVessels.For(_collection, _character, _catalog));

    private void RenderTargets()
    {
        var goal = TargetPlan();
        VesselSelector(goal.Vessel, true);
        _equipment.Children.Add(Copy("收集目标，未计入实装。请核对供具解锁与实际词条。", 12));
        int index = 0;
        foreach (var pick in goal.Slots)
        {
            var info = new StackPanel();
            var color = pick.Color;
            var title = ++index + "   " + color + "   " + pick.Name;
            if (pick.Source != null)
            {
                var link = LinkButton(pick.Source, title + "   ↗", _character);
                link.HorizontalContentAlignment = HorizontalAlignment.Left;
                link.Foreground = Tint(color);
                link.Padding = new(9, 5, 9, 5); link.Margin = new(0, 0, 0, 4);
                var actions = new DockPanel();
                if (!_rehearsal)
                {
                    var known = _collection.Owned.Any(item => item.Name == pick.Name);
                    var record = Command(known ? "核对记录" : "补录实物", () =>
                        new RelicPlannerWindow(_store, _intent, _catalog, pick.Source) { Owner = this }.ShowDialog());
                    record.Padding = new(8, 4, 8, 4); record.Margin = new(4, 0, 0, 4);
                    DockPanel.SetDock(record, Dock.Right);
                    actions.Children.Add(record);
                }
                actions.Children.Add(link);
                info.Children.Add(actions);
                info.Children.Add(Copy(pick.Source.Obtain ?? "", 12, Palette.Blue));
                info.Children.Add(Copy(pick.Source.Note, 13, Palette.Text));
            }
            else
            {
                info.Children.Add(Copy(title, 14, Tint(color), true));
                info.Children.Add(Copy(pick.Uses[0].Labels[0], 13, Palette.Text));
                info.Children.Add(Copy(pick.Uses[0].Tip(_team), 12));
            }
            _equipment.Children.Add(new Border
            {
                Background = Ink,
                Child = info,
                Padding = new(12, 9, 12, 9),
                CornerRadius = new(6),
                Margin = new(0, 9, 0, 0)
            });
        }
        var remaining = _intent.Priorities().Where(t => !goal.Covered.Contains(t.Id)).ToArray();
        if (remaining.Length > 0)
            Section(_equipment, "有多余词条再补", string.Join("、", remaining.Select(t => t.Title)));
        _equipment.Children.Add(Line());
        _equipment.Children.Add(Copy(_collection.Owned.IsEmpty ?
            "还没记录普通遗物。在「我的收藏」补录，或连接游戏后浏览遗物仪式，再按实际库存搭配。" :
            "可在上方切换供具。点「按收藏试配」比较实际记录，选择固定遗物时请核对完整词条。", 13));
        var browse = Command("查看固定遗物和获取方式  →", () =>
        {
            ToggleReading(true); _kind = "固定遗物"; Filter(_character, false);
        });
        browse.Margin = new(0, 10, 0, 0); _equipment.Children.Add(browse);
    }
    private void RenderSlot(int index, RelicColor color, RelicAssessment? assessment)
    {
        var label = RelicVessels.Label(color);
        var actual = assessment == null ? label : RelicVessels.Label(assessment.Item.Color);
        var row = new DockPanel();
        var swatch = Copy((index + 1) + "  " + actual, 14, Tint(actual), true);
        swatch.Width = 55; swatch.ToolTip = "槽色 · " + label;
        row.Children.Add(swatch);
        var details = new StackPanel();
        if (assessment == null)
        {
            details.Children.Add(Copy("还没找到合适的遗物", 14, Palette.Muted));
        }
        else
        {
            details.Children.Add(Copy(assessment.Item.Name + (color == RelicColor.Universal ? "  ·  通用槽" : ""), 14, Palette.Text, true));
            // Keep the exact rolls here so same-name stones can be found in Relic Rites.
            details.Children.Add(Copy(string.Join("  /  ", assessment.Item.Effects), 13, Tint(actual)));
            var clauses = string.Join("\n", assessment.Item.Effects);
            var hover = new TextBlock
            {
                MaxWidth = 360,
                TextWrapping = TextWrapping.Wrap,
                Text = clauses + "\n\n" + string.Join("\n", assessment.Benefits.Select(b => b.Note))
            };
            row.ToolTip = hover;
            ToolTipService.SetInitialShowDelay(row, 140);
            AutomationProperties.SetHelpText(row, clauses);
            if (assessment.Benefits.Any(x => CommunityLibrary.Traits.GetValueOrDefault(x.Id)?.ReplacesSkill == true))
                details.Children.Add(Copy("会替换初始战技，需核对武器限制。", 12, Clay));
        }
        row.Children.Add(details);
        _equipment.Children.Add(new Border
        {
            Background = Ink,
            CornerRadius = new(6),
            Child = row,
            Padding = new(12, 9, 10, 9),
            Margin = new(0, 7, 0, 0),
            BorderBrush = Tint(actual),
            BorderThickness = new(3, 0, 0, 0)
        });
    }
}
