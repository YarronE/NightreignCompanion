using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NightreignCompanion.Core;

namespace NightreignCompanion.App;

internal sealed partial class BuildDeskWindow
{
    // Exercise the same picker and hypotheses as the buttons on the real desk.
    internal void CheckTrialInputs(Action<LiveSettings, RehearsalPickup, BuildAdvice> verify)
    {
        _boss = "三头野兽";
        foreach (var team in new[] { false, true })
        {
            _team = team;
            foreach (var role in Roles)
            {
                SelectRole(role);
                foreach (var spec in BuildGuide.Builds.Where(b => b.Role == role))
                {
                    Choose(spec.Name);
                    var seed = TrialSeed();
                    if (seed.PreferredBuild != spec.Name || Selection().Confirmed != null)
                        throw new InvalidOperationException("The trial changed the active selection: " + spec.Name);
                    var options = TrialOptions();
                    if (options.Length == 0)
                        throw new InvalidOperationException("No trial offered for " + spec.Name);
                    foreach (var (item, after) in options)
                        verify(seed, item, after);
                }
            }
        }
    }

    // Optional read-only check. Save the owner's snapshots only under the ignored validation folder.
    private async void RunChecks()
    {
        var folder = Path.Combine(RepositoryPaths.FindRoot(), "local", "validation");
        Directory.CreateDirectory(folder);
        var report = new StringBuilder();
        void Snapshot(string name, Window? window = null)
        {
            window ??= this;
            window.UpdateLayout();
            var bitmap = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(window);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var output = File.Create(Path.Combine(folder, name + ".png"));
            encoder.Save(output);
        }
        void Check(bool ok, string title)
        {
            if (!ok) throw new InvalidOperationException(title);
            report.AppendLine("PASS " + title);
        }
        try
        {
            var previous = _collection;
            Snapshot("build-first");
            _boss = "三头野兽"; SelectRole("铁眼");
            report.AppendLine($"Collection {previous.Owned.Length}, {Plan.Vessel.Display}, " + Chosen?.Summary);
            var offered = _fits.FirstOrDefault(f => f.Supported);
            Check(_intent.Build.Name == (offered?.Build.Name ?? "圣弓") && Selection().Confirmed == null &&
                Selection().Preference == (offered?.Build.Name ?? "") && !Selection().Locked,
                "The best compatible relic plan starts the run as a preference, never a confirmed bonus.");
            ShowTargets(false);
            Snapshot("build-desk");
            if (!_collection.Owned.IsEmpty)
            {
                Check(_fits.Length == _advice.Ranked.Length && _fits.All(c => c.Present.Length <= c.Plan.Goals.Length)
                    && _fits.Where(c => c.Supported && !c.ConditionalOnly).Select(c => c.Merit).SequenceEqual(_fits.Where(c => c.Supported && !c.ConditionalOnly).Select(c => c.Merit).OrderDescending()),
                    "Rank actual feasible sets, respecting matchups and mutually usable effects.");
                var manual = _plans.Last().Vessel;
                SelectVessel(manual.Name);
                Check(_fits.All(c => c.Plan.Vessel.Name == manual.Name), "Comparison follows the manually selected vessel.");
                SelectVessel("");
                var byRole = await CompareRolesAsync();
                Check(_comparison.IsVisible && !_planning.IsVisible && byRole.Select(s => s.Build.Role).Distinct().Count() == byRole.Length &&
                    byRole.All(s => s.Supported), "The comparison uses the real asynchronous view with at most one supported choice per role.");
                Snapshot("build-comparison");
                report.AppendLine("Cross-role: " + string.Join("; ", byRole.Select(f => f.Build.Role + "/" + f.Build.Name + " " + f.Highlights)));
                if (byRole.Length > 0)
                {
                    PickCompared(byRole[0]);
                    Check(Selection().Preference == byRole[0].Build.Name && Selection().Role == byRole[0].Build.Role &&
                        !Selection().Locked && Selection().Confirmed == null, "Comparing roles changes a preference only on selection.");
                    if (Plan.Sets.Length > 1) ChooseSet(1);
                    var alternative = Chosen;
                    var simulated = PreviewSeed();
                    var copy = Selection().Checklist;
                    Check(alternative!.Vessel.Simulation ? copy == null :
                        copy?.Slots.Select(s => s?.Id).SequenceEqual(alternative.Slots.Select(s => s?.Item.Id)) == true &&
                        copy.Vessel.Name == alternative.Vessel.Name && Selection().Confirmed == null,
                        "Carry the exact alternative, slot order and vessel as a checklist without assuming equipment.");
                    Check(simulated.PreferredBuild == Selection().Preference && simulated.Opening != null &&
                        simulated.Opening.Items.Select(i => i.Id).SequenceEqual(Chosen!.Items.Select(i => i.Item.Id)) &&
                        Selection().Confirmed == null, "One click simulates the selected set on the map without granting equipment.");
                    if (_equipped.IsEnabled) _equipped.IsChecked = true;
                    SetLock(true); Check(Selection().Locked && _advice.Pinned, "Lock is a separate opt-in.");
                    Check(Chosen == alternative && (Selection().Confirmed != null) == _equipped.IsEnabled &&
                        PreviewSeed().BuildLocked, "Changing pivot policy retains the precise alternative and explicit equipment confirmation.");
                    SetLock(false); Check(!Selection().Locked && Selection().Preference == byRole[0].Build.Name, "Unlock preserves the opening preference.");
                }
                else CloseComparison();
                SelectRole("铁眼");
            }
            ShowTargets(true);
            Check(!_equipped.IsEnabled && Selection().Confirmed == null && Selection().Checklist == null && PreviewSeed().Opening == null, "Target loadout never confirms or simulates ownership.");
            Snapshot("build-targets");
            ShowTargets(false);
            ToggleReading(true, true);
            Check(_matches.All(r => r.Role is "" or "铁眼") && _matches.Any(r => r.Id == "t00"), "Linked role sources.");
            Snapshot("build-sources");
            _kind = "视频"; _query.Text = "武器";
            Check(_matches.Length > 0 && _matches.All(r => r.Kind == "视频"), "Search a video by topic.");
            _query.Text = "黄金树弓";
            Check(_matches.Length > 0 && _matches.All(r => r.Kind == "视频"), "Search by a branch weapon.");
            _kind = ""; _query.Text = "标记多一次";
            Check(_matches.Length > 0 && _matches.Select(x => x.Id).Distinct().Count() == _matches.Length, "Search by trait without duplicate links.");
            _kind = "视频";
            _query.Clear(); Filter("", false);
            Check(_matches.Length == CommunityLibrary.Reading.Values.Count(r => r.Kind == "视频"), "Filter the video library.");
            RefreshLinks(true);
            Check(_results.Children.Count > 29, "Next page keeps the current filter.");
            _filterBoss = "三头野兽";
            RefreshLinks();
            Check(_matches.Any(r => r.Id == "bv11" && r.Url.EndsWith("?p=2")) && _matches.All(r => r.Boss == "三头野兽"), "Boss filter selects the matching episode.");
            _filterBoss = ""; _kind = "有章节"; RefreshLinks();
            Check(_matches.All(r => r.HasSections) && _matches.Any(r => r.Id == "b25"), "Section filter includes public Bilibili markers.");
            ToggleReading(false);
            _boss = "unknown"; SelectRole("学者"); Choose("投壶支援");
            Check(Selection() is { Preference: "投壶支援", Nightlord: "unknown" } && _intent.Counter == "", "Manual build with unknown nightlord.");
            _collection = new(); _wishlist = true;
            Rebuild();
            Check(Chosen == null && !_equipped.IsEnabled, "Empty collection still has goals, no automatic ownership.");
            Snapshot("build-empty");
            var slot = _plans.Last().Vessel;
            SelectVessel(slot.Name);
            Check(TargetPlan().Vessel == slot && Selection().Confirmed == null, "Even an empty collection can constrain its target colors.");
            _collection = new OpeningRelics { Character = "学者", Slots = [RelicColor.Blue, RelicColor.Blue, RelicColor.Blue] };
            _vesselName = ""; Rebuild();
            Check(TargetPlan().Vessel.Recorded && TargetPlan().Slots.All(t => t.Slot == RelicColor.Blue),
                "The target respects manually recorded colors before any alternative vessel.");
            _collection = previous; _wishlist = false;
            foreach (var role in Roles)
            {
                SelectRole(role);
                Check(_plans.Length > 0 && _advice.Ranked.Length >= 8 && Selection().Preference == (_fits.FirstOrDefault(f => f.Supported)?.Build.Name ?? ""), role + " ready");
                foreach (var spec in BuildGuide.Builds.Where(b => b.Role == role))
                {
                    Choose(spec.Name);
                    if (Selection().Preference != spec.Name || _intent.Build != spec) throw new InvalidOperationException(spec.Name);
                }
            }
            _boss = "三头野兽"; _team = false; SelectRole("铁眼");
            Snapshot("build-my-opening");
            if (Selection() is { Checklist: not null } reference)
            {
                var live = new LivePilotWindow(playMode: true)
                {
                    WindowStartupLocation = WindowStartupLocation.Manual, Left = -16000, Top = -16000,
                    ShowActivated = false, ShowInTaskbar = false
                };
                try
                {
                    live.Show();
                    live.ApplyOpening(reference with { PartyChosen = true });
                    Snapshot("build-my-checklist", live);
                }
                finally { live.Close(); }
            }
            if (!_collection.Owned.IsEmpty)
            {
                await CompareRolesAsync();
                Snapshot("build-my-roles");
                CloseComparison();
            }
            Choose("圣弓");
            Check(_intent.Build.Name == "圣弓" && !Selection().Team &&
                Plan.Goals.Any(g => g.Id == "duration" && g.Tip(_team).Contains("脱身")), "The desk presents solo holy bow advice.");
            Snapshot("build-solo");
            var examples = TrialOptions();
            Check(examples.Any(t => t.Item.Weapon == "黄金树弓" && !t.After.Switched && t.After.CounterReady) &&
                examples.Any(t => t.Item.Weapon == "蛇弓" && t.After is { Switched: true, MissingCounter: "圣", Active.Spec.Name: "异常弓" }) &&
                Selection().Confirmed == null, "The holy opener has one-click counter and pivot rehearsals without consenting to equipment.");
            SetLock(true);
            Check(TrialOptions().All(t => !t.After.Switched), "A locked opener never offers a contradictory pivot.");
            SetLock(false);
            _team = true;
            Rebuild();
            int editorView = 0;
            RelicPlannerWindow.CheckEditor(_intent, _catalog, Check, editor => Snapshot(editorView++ == 0 ? "relic-editor" : "relic-review", editor));
            Width = 1000; Height = 630; Snapshot("build-compact");
            Check(_store.Read().Owned.Select(r => r.Id).SequenceEqual(previous.Owned.Select(r => r.Id)),
                "Browsing all roles and sources made no changes to the collection.");
            File.WriteAllText(Path.Combine(folder, "build-desk.txt"), report.ToString());
            Application.Current.Shutdown(0);
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(folder, "build-desk.txt"), report.AppendLine(ex.ToString()).ToString());
            Application.Current.Shutdown(1);
        }
    }
}
