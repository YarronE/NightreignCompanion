using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace NightreignCompanion.App;

internal sealed partial class BuildDeskWindow
{
    private readonly DockPanel _comparison = new() { Visibility = Visibility.Collapsed };
    private int _comparisonVersion;

    private void CloseComparison()
    {
        _comparisonVersion++;
        _comparison.Visibility = Visibility.Collapsed;
        _comparison.Children.Clear();
        _planning.Visibility = Visibility.Visible;
        _switchBtn.Visibility = Visibility.Visible;
    }

    private void PickCompared(OpeningFit fit)
    {
        CloseComparison();
        if (_character != fit.Build.Role) _vesselName = "";
        _character = fit.Build.Role;
        _wishlist = false;
        Choose(fit.Build.Name);
    }

    private async void CompareRoles() => await CompareRolesAsync();

    private async Task<OpeningFit[]> CompareRolesAsync()
    {
        var version = ++_comparisonVersion;
        var archive = _collection;
        var role = _character;
        var offers = _fits;
        var boss = _intent.Nightlord;
        var team = _team;
        var catalog = _catalog;
        _planning.Visibility = Visibility.Collapsed;
        _switchBtn.Visibility = Visibility.Collapsed;
        _comparison.Visibility = Visibility.Visible;
        _comparison.Children.Clear();
        var bar = new DockPanel { Margin = new(0, 2, 0, 15) };
        bar.Children.Add(Command("←  返回试配", CloseComparison));
        var note = Copy("正在比较每名角色的普通三槽组合…", 14, Palette.Blue);
        bar.Children.Add(note);
        DockPanel.SetDock(bar, Dock.Top); _comparison.Children.Add(bar);
        if (archive.Owned.IsEmpty)
        {
            note.Text = _pendingCount > 0 ? $"有 {_pendingCount} 件待核对，先到「我的收藏」确认实物。" :
                _rehearsal ? "收藏为空。回到试配页可按角色查看目标配装。" : "先到「我的收藏」记录遗物，也可在游戏的遗物仪式中逐件查看详情。";
            return [];
        }
        try
        {
            // A comparison can cover 80 styles. Do not run it in the capture/dispatch loop.
            var best = await Task.Run(() =>
            {
                var result = new List<OpeningFit>();
                foreach (var hero in Roles)
                {
                    if (Volatile.Read(ref _comparisonVersion) != version) break;
                    var options = role == hero ? offers : OpeningFit.ForRole(archive, hero, boss, team, catalog);
                    if (options.FirstOrDefault(f => f.Supported) is { } hit) result.Add(hit);
                }
                return result.OrderBy(f => f.ConditionalOnly).ThenByDescending(f => f.Merit).ThenByDescending(f => f.Plan.BestScore).ToArray();
            });
            if (_comparisonVersion != version || !IsLoaded) return [];
            RenderCompared(best, note);
            return best;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            if (_comparisonVersion == version) note.Text = "组合暂不可用，先核对收藏和供具。";
            return [];
        }
    }

    private void RenderCompared(OpeningFit[] best, TextBlock note)
    {
        note.Text = best.Length == 0 ? "还没有能支持具体打法的词条。可先按夜王和角色选，或核对槽色。" :
            $"按 {_collection.Owned.Length} 件收藏试配   /   {(_team ? "组队" : "单人")}   /   {BossName(_intent.Nightlord)}    ·    每名角色展示最匹配的一种打法";
        var grid = new UniformGrid { Columns = 2, VerticalAlignment = VerticalAlignment.Top };
        foreach (var fit in best)
        {
            var spec = fit.Build;
            var vessel = fit.Plan.Vessel;
            var names = string.Join("、", fit.Plan.Sets[0].Items.Select(s => s.Item.Name));
            var card = new StackPanel();
            var title = new DockPanel();
            var coverage = Copy(fit.Coverage + "  →", 14, Palette.Blue, true);
            DockPanel.SetDock(coverage, Dock.Right);
            title.Children.Add(coverage);
            title.Children.Add(Copy(spec.Role + "   /   " + spec.Name, 18, Palette.Gold, true));
            card.Children.Add(title);
            card.Children.Add(Copy(fit.Highlights + (fit.ConditionalOnly ? "   ·   仅有增伤，缺伤害来源" : ""), 14,
                fit.ConditionalOnly ? Palette.Muted : Positive, true));
            card.Children.Add(Copy(names, 13, Palette.Text));
            card.Children.Add(Copy(vessel.Display + (vessel.Recorded ? "" : vessel.Simulation ? "  ·  槽色待核对" : "  ·  待确认解锁"), 12));
            var pick = Command("试配" + spec.Role + "的" + spec.Name, () => PickCompared(fit));
            pick.Content = card;
            pick.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            pick.Background = Palette.Panel;
            pick.ToolTip = fit.Detail + "\n" + spec.Early;
            pick.Padding = new(15, 12, 15, 13);
            pick.Margin = new(0, 0, 10, 10);
            grid.Children.Add(pick);
        }
        _comparison.Children.Add(Scroll(grid));
    }
}
