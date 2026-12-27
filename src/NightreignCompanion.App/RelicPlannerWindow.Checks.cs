using System.IO;
using NightreignCompanion.Core;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class RelicPlannerWindow
{
    internal static void CheckEditor(RelicIntent intent, RelicCatalog? catalog, Action<bool, string> check, Action<RelicPlannerWindow> snapshot)
    {
        var path = Path.Combine(Path.GetTempPath(), "companion-relic-" + Guid.NewGuid().ToString("N") + ".json");
        var store = new OpeningRelicStore(path);
        store.Update(s => s with { Character = "守护者", Slots = [RelicColor.Blue, RelicColor.Red, RelicColor.Green] });
        var editor = new RelicPlannerWindow(store, intent, catalog, CommunityLibrary.Fixed("圣律刀"))
        {
            ShowInTaskbar = false,
            ShowActivated = false,
            WindowStartupLocation = System.Windows.WindowStartupLocation.Manual,
            Top = -16000,
            Left = -16000
        };
        try
        {
            editor.Show();
            editor.UpdateLayout();
            check(editor._name.Text == "圣律刀" && store.Read().Owned.IsEmpty && editor._color.SelectedIndex == (int)RelicColor.Yellow && editor.Captions().Length == 0,
                "Choosing a fixed name suggests a color without ownership or inferred captions.");
            var fixture = CommunityLibrary.Fixed("圣律刀")!;
            foreach (var id in fixture.Focus!) editor.Insert(CommunityLibrary.Traits[id].Labels[0]);
            var first = editor._effects.Text;
            store.Update(s => s with { Owned = [new("screen:test", "模拟蓝色遗物", RelicColor.Blue, [CommunityLibrary.Traits["mark"].Labels[0]])] });
            check(editor._effects.Text == first && editor.DisplayedState.Character == "铁眼" && editor.DisplayedState.Slots.All(c => c == RelicColor.Unknown),
                "Incoming observations preserve draft and preview role without borrowing the previous role's colors.");
            editor.SaveDraft();
            check(store.Read() is { Character: "守护者", Owned.Length: 2 } && editor.DisplayedState.Character == "铁眼" &&
                RelicFit.Review(editor.DisplayedState, intent, catalog).Last().Eligible, "A verified entry updates the collection without switching its recorded vessel.");
            for (var i = 0; i < 3; i++) editor._slots[i].SelectedIndex = (int)new[] { RelicColor.Blue, RelicColor.Yellow, RelicColor.Yellow }[i];
            editor.SaveSlots();
            var state = store.Read();
            check(state.Character == "铁眼" && state.Slots[1] == RelicColor.Yellow && state.VesselName.Length == 0,
                "Only saving slot colors explicitly replaces the recorded role.");
            editor._lookup.Text = "弓";
            check(editor._matches.Children.Count > 0, "Search available captions.");
            editor._lookup.Clear();
            snapshot(editor);
            editor.SelectItem(null);
            editor._name.Text = "圣律刀";
            editor.UpdateName();
            editor._effects.Text = first;
            editor.SaveDraft();
            check(store.Read().Owned.Length == 2 && editor._status.Text.Contains("同一件"), "The same fixed item cannot be entered twice.");
            editor.SelectItem(state.Owned[0]);
            store.BeginScan();
            editor.SaveDraft();
            check(store.Read().Owned.Length == 1 && editor._status.Text.Contains("重新选择"), "Do not silently restore an expired observation while editing.");
            var old = state.Owned[0];
            store.Update(s => s with { Owned = s.Owned.Add(old) });
            store.BeginScan(_ => false);
            var reopened = new OpeningRelicStore(path);
            check(reopened.Read().Owned.Length == 1 && reopened.PendingReview(reopened.Read()).Single().Name == old.Name &&
                editor.DisplayedState.Owned.Length == 1 && editor._review.IsVisible,
                "An expired auto-scan stays outside active ownership and remains available after reopening.");
            editor.ToggleReview();
            editor.SelectItem(editor._pending.Single(), review: true);
            check(editor._showReview && editor.Captions().SequenceEqual(old.Effects) && store.Read().Owned.Length == 1 &&
                editor._remove.Visibility == System.Windows.Visibility.Collapsed,
                "Review pre-fills the original captions without silently acquiring a lost item.");
            snapshot(editor);
            editor.SaveDraft();
            check(editor._pending.Length == 0 && !editor._showReview && store.Read().Owned.Any(r => r.Id == "manual:test") &&
                store.Read().Slots.All(c => c == RelicColor.Unknown), "Only explicit confirmation restores one manual item, never the old vessel.");
            var changed = old with { Id = "screen:other", Name = "第二件模拟遗物" };
            store.Update(s => s with { Owned = s.Owned.Add(changed) });
            store.BeginScan(_ => false);
            editor.SelectItem(editor._pending.Single(), review: true);
            store.Update(s => s with { Owned = s.Owned.Add(changed) });
            editor.SaveDraft();
            check(store.Read().Owned.Length == 3 && editor._pending.Length == 0 && editor._status.Text.Contains("重新选择"),
                "A newly observed item invalidates its pending draft and blocks duplicate confirmation.");
            store.BeginScan();
            check(!File.Exists(store.ReviewPath) && store.Read().Owned.Length == 2 && editor._pending.Length == 0,
                "An explicit rescan clears the draft list and leaves manual confirmations intact.");
        }
        finally
        {
            editor.Close();
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(store.ReviewPath)) File.Delete(store.ReviewPath);
        }
    }
}
