using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace NightreignCompanion.App;

internal sealed partial class ExpeditionLabWindow
{
    // Optional private integration check. Requires an overview screenshot from --overlay-replay.
    private async Task RunChecksAsync()
    {
        var folder = Path.Combine(RepositoryPaths.FindRoot(), "local", "validation");
        Directory.CreateDirectory(folder);
        var report = new StringBuilder();
        void Snapshot(string name)
        {
            UpdateLayout();
            var root = (FrameworkElement)this;
            var bitmap = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var output = File.Create(Path.Combine(folder, name + ".png"));
            encoder.Save(output);
        }
        void Check(bool ok, string title)
        {
            if (!ok) throw new InvalidOperationException(title);
            report.AppendLine("PASS " + title);
            report.AppendLine(_summary.Text + " / " + _gaps.Text + " / " + string.Join(" → ", _route!.Steps.Select(s => s.Name + " " + s.Action)));
        }
        try
        {
            if (_source is null || _route is null) throw new InvalidOperationException("Replay a private 16:9 map with a visible player marker first.");
            _role.SelectedItem = "铁眼";
            _boss.SelectedItem = "三头野兽";
            Check(_needs is { HasKey: false, CounterGoal: "圣", BuildName: "圣弓" } && _route.Steps.Length >= 2,
                "The initial bow needs a holy counter and an itinerary.");
            Snapshot("route-lab");
            var initialWallet = _wallet.Text;
            var firstFlasks = _flasks.SelectedIndex;
            var firstParty = _partyMode.SelectedIndex;
            _situation.IsExpanded = true;
            _partyMode.SelectedIndex = 0;
            _wallet.Text = "3697";
            Check(_needs is { Solo: true, RuneGap: 1, CanLevel: false } && _route!.Next >= 0 &&
                _route.Points[_route.Next].Kind != PoiKind.Grace, "One missing rune keeps a farming stop ahead of a grace.");
            _wallet.Text = "3698";
            Check(_needs is { RuneGap: 0, EstimatedLevel: true, CanLevel: true } && _route!.Next >= 0 &&
                _route.Points[_route.Next].Kind == PoiKind.Grace, "Reaching the estimated price brings a grace forward.");
            Check(_route!.Steps.Length == 1 || _route.Steps[1].Name != "村落",
                "spending the exact first-level budget cannot also fund an immediate shop stop");
            Snapshot("route-lab-level");
            _wallet.Text = "bad";
            Check(_needs is { Runes: null, EstimatedLevel: false, CanLevel: false }, "Invalid balances are unknown.");
            _wallet.Text = "0";
            _flasks.SelectedIndex = 0;
            Check(_needs is { Recovery: true } && _route!.Next >= 0 && _route.Steps[0].Action == "先休整",
                "An empty flask overrides farming without crediting a level.");
            Snapshot("route-lab-recover");
            _wallet.Text = initialWallet; _flasks.SelectedIndex = firstFlasks; _partyMode.SelectedIndex = firstParty;
            _editedWallet = _editedFlasks = false;
            _situation.IsExpanded = false;
            _build.SelectedItem = "异常弓";
            if (_route.Points.Any(p => p.Name == "中毒遗迹"))
                Check(_needs is { StyleAffinity: "中毒", CounterGoal: "圣" } && _route.Steps.Any(s => s.Name == "中毒遗迹"),
                    "Poison planning can keep the holy shortfall in view.");
            Snapshot("route-lab-poison");
            _weapon.SelectedItem = "黄金树弓";
            Check(_needs is { HasKey: true, BuildName: "圣弓", CounterGoal: "" } && _summary.Text.Contains("转用") &&
                _tactic.Text.Contains("黄金树弓") && Equals(_build.SelectedItem, "异常弓"),
                "Changing just the held weapon updates the route and tactic while retaining the displayed preference.");
            if (_route.Steps.Length > 0 && _route.Points.Any(p => p.Name == "中毒遗迹") && _route.NextName == "大教堂")
                Check(_difference.Text.Contains("中毒遗迹") && _difference.Text.Contains("大教堂"),
                    "The new first stop is explained against the same opening and position before the pickup.");
            Snapshot("route-poison-to-holy");
            _weapon.SelectedIndex = 0;
            Check(_difference.Text.Length == 0 && _needs is { HasKey: false, BuildName: "异常弓", CounterGoal: "圣" } && !_summary.Text.Contains("转用"),
                "Removing the temporary weapon restores the chosen search.");
            _build.SelectedIndex = 0;
            var focus = new NightreignCompanion.Vision.NormalizedPoint(.732, .45);
            _map.ZoomBy(2.2, focus);
            var alt = new NightreignCompanion.Vision.NormalizedPoint(.80, .53);
            Check(LiveJourney.Distance(focus, _map.SourcePoint(focus)) < .0001 &&
                Math.Abs(LiveJourney.Distance(_map.SourcePoint(alt), focus) * 2.2 - LiveJourney.Distance(alt, focus)) < .0001,
                "A wheel zoom stays under the cursor and inverts clicks at any other point.");
            Snapshot("route-lab-wheel");
            var original = _source;
            _map.ShowPlan(original with { Mapping = original.Mapping with { X = original.Mapping.X + .0008 } }, 5);
            Check(_map.SourcePoint(alt) != alt, "Small registration noise cannot undo local zoom.");
            _map.ShowPlan(original with { Mapping = original.Mapping with { X = original.Mapping.X + .04 } }, 6);
            Check(_map.SourcePoint(alt) == alt, "A new game viewport resets the rehearsal zoom.");
            _map.ShowPlan(original, 7);
            _map.ZoomBy(1.8, focus);
            _map.ResetViewport();
            Check(_map.SourcePoint(alt) == alt, "reset returns mouse selection to original screen coordinates");
            _weapon.SelectedItem = "黄金树弓";
            Check(_needs is { HasKey: true, CounterGoal: "", ResolvedCounter: "黄金树弓", NeedsLevels: true } &&
                !_route.Steps.Any(s => s.Action.Contains("找弓")), "Key redirects effort to progression.");
            if (_needs!.EquipmentLevel > 1) Check(_needs is { Target: 7, EquipmentLevel: 7 }, "Local armory linked the held key to its milestone.");
            Snapshot("route-lab-key");
            _level.SelectedIndex = 11;
            Check(!_needs!.NeedsLevels && !_route.Steps.Any(s => s.Action is "刷卢恩" or "升级"), "High level removes farming.");
            _weapon.SelectedItem = "蛇弓";
            Check(_needs is { BuildName: "异常弓", CounterGoal: "圣" }, "A different key leaves the holy gap open.");
            _supply.SelectedItem = "圣油脂";
            Check(_needs is { BackUp: "圣油脂", CounterGoal: "圣" }, "A consumable only covers the gap temporarily.");
            _boss.SelectedIndex = 1; _supply.SelectedIndex = 0;
            Check(_needs is { Boss: "", CounterGoal: "", BuildName: "异常弓" }, "The unknown matchup clears old counters.");
            _build.SelectedItem = "持续射击";
            Check(_needs is { BuildName: "异常弓", HasKey: true } && _tactic.Text.Contains("蛇弓"),
                "A soft choice still evaluates an item already held.");
            _lockBuild.IsChecked = true; Replan();
            Check(_needs is { BuildName: "持续射击", NeedKey: true }, "An explicit lock takes priority.");
            _lockBuild.IsChecked = false; Replan();
            _level.SelectedIndex = 0; _weapon.SelectedIndex = 0;
            var end = _source.Journey.Points.First(p => _source.Journey.Circle?.Contains(p.Position) != false);
            Pick(end.Position, true);
            Check(_route.Endpoint >= 0 && _route.Goal == _route.Endpoint, "A right click preserves the selected end.");
            var newStart = _source.Player with { X = _source.Player.X - .02 };
            Pick(newStart, false);
            Check(_start == newStart && _route.Goal == _route.Endpoint, "A new start recomputes the path to the same end.");
            _pending = null; _start = null;
            _role.SelectedItem = "学者";
            _boss.SelectedItem = "三头野兽";
            _supply.SelectedItem = "圣水壶";
            Check(_needs is { BuildName: "投壶支援", HeldSupply: "圣水壶", CounterGoal: "圣", SupplyGoal: "" },
                "A matching, temporary supply enables the throwing style.");
            _supply.SelectedIndex = 0;
            Check(_needs is { BuildName: "异常刺剑", HeldSupply: "", CounterGoal: "圣" },
                "Consuming the pot re-evaluates a suggested branch.");
            _wallet.Text = "18000";
            _build.SelectedItem = "投壶支援";
            Check(_needs is { SupplyGoal: "圣水壶" } && _route.Steps.Any(s => s.Action.Contains("圣水壶")),
                "A pin seeks the missing consumable at a merchant on the same map.");
            Snapshot("route-lab-scholar");
            _wallet.Text = "";
            _role.SelectedItem = "送葬者";
            _weapon.SelectedItem = "爪痕圣印记";
            _level.SelectedIndex = 11;
            Check(_needs is { BuildName: "锤与祷告", CounterGoal: "圣" } && _tactic.Text.Contains("副手爪痕圣印记"),
                "The displayed hand pair does not claim a spell.");
            _weapon.SelectedItem = "十字镐"; _second.SelectedItem = "十字镐";
            Check(_needs is { BuildName: "双大槌跳击", HasKey: true } && _tactic.Text.Contains("× 2"),
                "Two independent pickaxes satisfy the dual great hammer branch.");
            _second.SelectedIndex = 0;
            _build.SelectedItem = "双大槌跳击";
            Check(_needs is { NeedKey: true }, "Taking away the second hammer reopens the pair gap.");
            _role.SelectedItem = "守护者"; _build.SelectedItem = "大盾大矛"; _weapon.SelectedItem = "骑兵长矛";
            Check(_needs is { HasPreferredWeapon: true } && _tactic.Text.Contains("守护者的大盾") &&
                SimulateInventory("守护者").Count(o => o.Weapon.WeaponFamily == "shield") == 1, "The initial shield is a real partner in rehearsal.");
            _shield.IsChecked = false;
            Replan();
            Check(_needs is { WeaponGoal: "盾", HasPreferredWeapon: false }, "Dropping the initial shield reopens the partner gap.");
            _second.SelectedItem = "黄铜盾";
            Check(_needs is { HasPreferredWeapon: true } && _tactic.Text.Contains("黄铜盾"), "The shield closes the partner gap.");
            ApplyRehearsal(new("铁眼", "三头野兽", "圣弓", false, new("铁眼", "fixture", [], ["startHoly", "camp"])));
            Check(_needs is { CounterGoal: "圣", Growth: OpeningGrowth.Camp } && _initialProperty.IsVisible,
                "A rehearsal receives growth but waits for actual starting damage.");
            _initialProperty.IsChecked = true;
            Replan();
            Check(_needs is { CounterGoal: "", ResolvedCounter: "铁之眼的弓" }, "The simulated verified initial property supplies the counter.");
            _role.SelectedItem = "无赖";
            Check(_needs is { CounterGoal: "圣", Growth: OpeningGrowth.None }, "Changing role clears the simulated opening.");
            var book = OpeningRelicStore.Shared.Read();
            var offer = OpeningFit.ForRole(book, "铁眼", "三头野兽", false, RelicVessels.Load(_catalog.Build))
                .FirstOrDefault(x => x.Supported && x.Build.Name == "圣弓");
            if (offer != null)
            {
                var simulation = ConfirmedOpening.From("铁眼", offer.Plan.Sets[0]);
                _level.SelectedIndex = 0;
                _wallet.Text = "0"; _flasks.SelectedIndex = 3;
                ApplyRehearsal(new("铁眼", "三头野兽", offer.Build.Name, false, simulation));
                Check(_needs is { BuildName: "圣弓", NeedKey: true, CounterGoal: "圣" } &&
                    _opening == simulation && _relics.Content.ToString()!.Contains("已模拟"),
                    "Rehearsing an owned opening simulates its stones, not an initial elemental weapon.");
                Snapshot("route-relic-start");
                _weapon.SelectedItem = "蛇弓";
                Check(_needs is { BuildName: "异常弓", HasKey: true, CounterGoal: "圣" } && _opening == simulation &&
                    _tactic.Text.Contains("蛇弓") && _summary.Text.Contains("转用"),
                    "The simulated bag changes the plan without changing the relics or erasing the holy gap.");
                Snapshot("route-relic-pivot");
                Check(_difference.Text.Length > 0 && _difference.ToolTip != null, "Opening comparison explains what changed when the first stop stays nearby.");
                _weapon.SelectedIndex = 0;
                Check(_needs is { BuildName: "圣弓", NeedKey: true } && _opening == simulation,
                    "Removing the simulated enabler restores this same collection opener.");
                _build.SelectedItem = "异常弓";
                var statusStop = _route!.NextName;
                Snapshot("route-prefer-status");
                _weapon.SelectedItem = "黄金树弓";
                Check(_opening == simulation && _needs is { BuildName: "圣弓", HasKey: true, CounterGoal: "" },
                    "The same physical relics support changing the opening preference and taking a different key.");
                Snapshot("route-status-golden");
                _lockBuild.IsChecked = true;
                Replan();
                Check(_opening == simulation && _needs is { BuildName: "异常弓", CounterGoal: "", NeedKey: true },
                    "A locked status opener still keeps a holy reserve on the same simulated stones.");
                Snapshot("route-status-locked");
                _lockBuild.IsChecked = false; Replan();
                _weapon.SelectedIndex = 0;
                Check(_needs is { BuildName: "异常弓", CounterGoal: "圣" } && _route!.NextName == statusStop && _opening == simulation,
                    "Removing the holy reserve restores the original stop without replacing the relics.");
            }
            var archery = new LiveSettings { Character = "铁眼", Nightlord = "三头野兽", PreferredBuild = "圣弓", CurrentLevel = 1, TeamPlay = false, Opening = _opening };
            SeedRehearsal(archery, new("红木短弓"));
            var confirm = ((System.Windows.Controls.StackPanel)_techniques.Content).Children.OfType<System.Windows.Controls.CheckBox>()
                .Single(b => b.ToolTip!.ToString()!.Contains("箭雨战技") && ((System.Windows.Controls.TextBlock)b.Content).Text.Contains("红木短弓"));
            _techniques.IsExpanded = true;
            Check(_needs is { BuildName: "圣弓", CounterGoal: "圣" } && confirm.IsChecked != true, "The bow alone cannot create Arrow Rain.");
            Snapshot("route-check-ability");
            confirm.IsChecked = true;
            confirm.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Check(_needs is { BuildName: "箭雨战技", CounterGoal: "圣", HasKey: true }, "The actual technique control changes a simulated pivot.");
            Snapshot("route-verified-ability");
            _weapon.SelectedIndex = 0;
            _weapon.SelectedItem = "红木短弓";
            Check(_needs is { BuildName: "圣弓" } && _simulated.Count == 0, "Removing and re-adding the same name cannot inherit the skill.");
            _techniques.IsExpanded = false;
            var dagger = new LiveSettings { Character = "女爵", Nightlord = "unknown", PreferredBuild = "短剑连击", CurrentLevel = 1 };
            var blades = new RehearsalPickup("山贼弯刀", "剥尸曲剑");
            var bladeInventory = blades.Inventory(dagger.Character, _catalog);
            SeedRehearsal(dagger, blades);
            Check(_needs is { HasKey: true, BuildName: "双曲剑连段" }, "A pair rehearsal starts with two distinct pieces.");
            if (StaticArmory.Find(bladeInventory[2].Weapon) is { SuggestedLevel: > 1 } rare)
            {
                Check(_needs!.EquipmentLevel == rare.SuggestedLevel && _needs.Target == rare.SuggestedLevel &&
                    !_tactic.Text.Contains("可双持") && _tactic.Text.Contains("级再核对双持"),
                    "A strong second piece changes the upgrade milestone without premature dual-wield advice.");
                var triple = bladeInventory.Append(bladeInventory[1] with { SlotId = "list-3" });
                Check(BuildGuide.Rank(dagger, triple).Active.PairLevel == 1,
                    "A usable third piece permits the lower-level pair immediately.");
                _level.SelectedIndex = rare.SuggestedLevel - 1;
                Check(_tactic.Text.Contains("可双持"), "At the suggested level the dual-wield advice becomes available.");
            }
            var detail = _maps.Items.OfType<Source>().FirstOrDefault(s => s.Overview != null && s.Label.Contains("放大"));
            if (detail != null)
            {
                _role.SelectedItem = "铁眼";
                await ReadMap(detail);
                Check(_source != null && _overview?.Reference == _source.Reference && _source.Mapping.Scale > 1.15,
                    "A second map is independently registered against its linked overview.");
                if (!_source!.PlayerVisible)
                {
                    Check(_hint.Text.Contains("模拟起点"), "A cropped replay does not invent a player.");
                    var p = NightreignCompanion.Vision.MapViewLandmarks.Panel.Center;
                    Pick(p, false);
                    Check(_start != null && LiveJourney.Distance(_source.Mapping.Apply(_start.Value), p) < .00001,
                        "An explicit simulated origin round-trips through the registered zoom.");
                }
                Snapshot("route-lab-zoom");
            }
            var keyMap = _maps.Items.OfType<Source>().LastOrDefault(s => s.KeyPickup);
            if (keyMap != null)
            {
                _role.SelectedItem = "铁眼"; _boss.SelectedItem = "三头野兽";
                _weapon.SelectedIndex = _second.SelectedIndex = _supply.SelectedIndex = _build.SelectedIndex = 0;
                _low.IsChecked = _runes.IsChecked = _lockBuild.IsChecked = false;
                _editedWallet = _editedLevel = _editedFlasks = _editedKey = _partySelected = false;
                _changing = true; _maps.SelectedItem = keyMap; _changing = false;
                await ReadMap(keyMap);
                Check(_needs is { HasStoneswordKey: true } && _source is { PlayerVisible: true } &&
                    _needs.Level == keyMap.Level && _needs.Flasks == keyMap.Flasks,
                    "A replay with a confirmed key restores its actual level and flasks without changing live preferences.");
                Snapshot("route-lab-arrival");
                _partyMode.SelectedIndex = 0;
                if (_forks.Visibility == Visibility.Visible)
                {
                    var before = _needs!;
                    var old = _route!.NextName;
                    void ClickFork(System.Windows.Controls.Button button) =>
                        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                    ClickFork(_miss);
                    Check(!_needs!.HasStoneswordKey && !_route!.Steps.Any(s => s.Name == "封印监牢") &&
                        _needs.Level == before.Level && _needs.Runes == before.Runes && _needs.BuildName == before.BuildName,
                        "The missed chest comparison keeps the observed budget and the same build.");
                    var spot = _source!.Journey.Nearby(_source.ReferencePlayer);
                    if (spot >= 0 && _source.Journey.Points[spot].Kind is PoiKind.GreatChurch or PoiKind.Fort)
                        Check(_route!.Steps.All(s => s.Index != spot) && _lead.Text.Contains("没找到钥匙") &&
                            _route.Excluded.ContainsKey(spot) && _hint.Text.Contains("跳过监牢"),
                            "The missed chest never loops back to the same site after banking runes.");
                    Snapshot("route-lab-miss");
                    ClickFork(_ready);
                    Check(_needs.CanTryGaol && _needs.Level == _needs.GaolLevel && _needs.Runes == null &&
                        _route!.Steps.Count(s => s.Name == "封印监牢") <= 1,
                        "The ready comparison does not reuse an old balance or spend a key twice.");
                    if (WaypointCoach.Alternative(_route!, _source!.ReferencePlayer, -1, PoiKind.Evergaol) >= 0)
                        Check(_route!.Steps.Any(s => s.Name == "封印监牢"),
                            "The nearby prison actually enters the itinerary at the suggested level.");
                    Snapshot("route-lab-prison");
                    ClickFork(_found);
                    Check(_needs == before && _route!.NextName == old && _found.FontWeight == FontWeights.SemiBold,
                        "The pickup control restores the same observed needs and original route.");
                }
                _gaolKey.IsChecked = false;
                Replan();
            }
            var desk = new BuildDeskWindow(build: _catalog.Build);
            int count = 0, changes = 0, supplies = 0, pairs = 0;
            var choices = new HashSet<(string, string, bool)>();
            try
            {
                desk.CheckTrialInputs((seed, item, expected) =>
                {
                    SeedRehearsal(seed, item);
                    if (_needs == null || _needs.BuildName != expected.Active.Spec.Name ||
                        _needs.HasKey != expected.Active.HasKey || _needs.CounterGoal != expected.MissingCounter ||
                        _needs.HeldSupply != expected.Active.HeldItem || _opening != seed.Opening ||
                        _tactic.Text.Contains("转用") != expected.Switched || _needs.Solo == seed.TeamPlay ||
                        !Equals(_build.SelectedItem, seed.PreferredBuild) || !Equals(_role.SelectedItem, seed.Character))
                        throw new InvalidOperationException($"Preview mismatch for {seed.Character} / {seed.PreferredBuild} / {item.Display} -> {expected.Active.Spec.Name} vs {_needs?.BuildName} / {_tactic.Text}");
                    choices.Add((seed.Character, seed.PreferredBuild, seed.TeamPlay));
                    count++;
                    if (expected.Switched) changes++;
                    if (item.Supply.Length > 0) supplies++;
                    if (expected.Active.Spec.Pair) pairs++;
                });
            }
            finally { desk.Close(); }
            Check(choices.Count == 2 * BuildGuide.Builds.Length && changes > 0 && supplies > 0 && pairs > 0,
                $"All {choices.Count} solo/team openings agree with their {count} one-click rehearsals ({changes} pivots, {supplies} supplies, {pairs} pairs).");
            report.AppendLine("PASS private rehearsal");
            File.WriteAllText(Path.Combine(folder, "route-lab.txt"), report.ToString());
            Application.Current.Shutdown(0);
        }
        catch (Exception ex)
        {
            File.WriteAllText(Path.Combine(folder, "route-lab.txt"), report.AppendLine(ex.ToString()).ToString());
            Application.Current.Shutdown(1);
        }
    }
}
