using System.Windows;
using System.Windows.Controls;

namespace NightreignCompanion.App;

// A weapon name can suggest a class of skills, never a rolled skill. Each check
// belongs to one item. The host validates the captured item again on click.
internal sealed class TechniqueReview : Expander
{
    private readonly StackPanel _rows = new();
    private string _key = "";

    internal TechniqueReview()
    {
        Header = "核对战技和法术";
        Content = _rows;
        Foreground = Palette.Blue;
        Margin = new(0, 2, 0, 6);
        Visibility = Visibility.Collapsed;
    }

    internal void Sync(string role, LiveOwned[] held, bool rehearsal, bool editable,
        Action<LiveOwned, string, bool> change)
    {
        var options = BuildGuide.Builds.Where(s => s.Role == role && s.Technique.Length > 0).ToArray();
        var key = role + "/" + rehearsal + "/" + editable + "/" + string.Join("|", held.Select(o =>
            $"{o.SlotId}:{o.Weapon.Target}:{o.Weapon.CatalogId}:{o.Weapon.Fingerprint}:{string.Join(",", o.Techniques.Order())}"));
        if (key == _key) return;
        _key = key;
        _rows.Children.Clear();
        var total = 0;
        var confirmed = 0;
        string? first = null;
        foreach (var item in held)
        {
            if (item.SlotId is not { } slot || ExpeditionBuild.NeedsReview(item.Weapon, role)) continue;
            foreach (var spec in options.Where(s => s.Fits(item.Weapon)).OrderByDescending(s => s.Candidate(item.Weapon)))
            {
                var label = slot.StartsWith("list-") && int.TryParse(slot.AsSpan(5), out var cell)
                    ? $"第 {cell + 1} 格  " : "";
                var isChecked = item.Techniques.Contains(spec.Technique);
                var box = new CheckBox
                {
                    Content = new TextBlock { Text = label + BuildGuide.Label(item.Weapon) + "  ·  " + spec.Technique,
                        TextWrapping = TextWrapping.Wrap },
                    ToolTip = spec.Name + "  /  " + (rehearsal ? "只在当前推演中假设附带该效果。" : "只勾选在这件装备面板中核对过的效果。"),
                    FontSize = 13, Foreground = Palette.Text, IsChecked = isChecked, Margin = new(0, 3, 0, 4)
                };
                box.Click += (_, _) => change(item, spec.Technique, box.IsChecked == true);
                _rows.Children.Add(box);
                if (isChecked) confirmed++;
                else if (spec.Candidate(item.Weapon)) first ??= spec.Technique;
                total++;
            }
        }
        Header = (rehearsal ? "模拟战技和法术" : "核对战技和法术") + (confirmed > 0 ? $"  ·  已选 {confirmed} 项" :
            first != null ? "  ·  " + first : "");
        IsEnabled = editable;
        Visibility = total > 0 ? Visibility.Visible : Visibility.Collapsed;
    }
}
