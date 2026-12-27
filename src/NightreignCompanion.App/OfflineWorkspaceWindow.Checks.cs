using System.Collections.Immutable;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NightreignCompanion.Core;

namespace NightreignCompanion.App;

internal sealed partial class OfflineWorkspaceWindow
{
    internal string RunWorkspaceSmoke()
    {
        var output = new StringBuilder(); var count = 0;
        void Check(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); output.AppendLine("PASS " + message); count++; }
        void Display(SessionDocument document) { _controller = new(document); _session = document; _revision = _controller.Revision; RefreshAll(); }
        Check(_tabs.Items.Count == 4 && _setup.Count >= 10, "offline setup, route, equipment, data and acceptance surfaces exist without capture");
        var empty = SampleSession.CreateManualTemplate(); Display(empty);
        Check(_source.Text.Contains("人工确认", StringComparison.Ordinal) && _session.Inventory.IsEmpty && _session.OrbCandidates.IsEmpty, "empty outing starts with no synthetic ownership or candidates");
        Check(DestinationAdvisor.Plan(_session).Primary is null, "unconfirmed current location does not produce an automatic destination");
        Check(_setup["level"].Text.Length == 0 && _setup["capacity"].Text.Length == 0, "unknown readiness and capacity remain blank in the real editor");
        RenderWorkspaceImage("workspace-empty.png");
        var fixture = SampleSession.Create(); Display(fixture);
        Check(_character.SelectedItem as string == fixture.Intent.CharacterId, "character selector retains the session role even outside the stock live roster");
        Check(_source.Text.Contains("合成演示", StringComparison.Ordinal) && _diagram.Session.SourceMode == "synthetic", "demonstration label follows session and diagram");
        Check(_routes.Children.Count > 1 && _candidates.Children.Count > 1 && _inventory.Children.Count > 1, "route and candidate explanations render from one shared session");
        var before = _controller.Document; var stamp = _controller.Stamp;
        var progress = _controller.Complete("church", _controller.Revision);
        Check(progress.Applied && progress.Document.Inventory == before.Inventory && progress.Document.Player == before.Player, "completion records progress without inventing rewards or level gain");
        Check(!_controller.IsCurrent(stamp), "progress invalidates prior advice stamp");
        _session = _controller.Document; _revision = _controller.Revision; RefreshAll();
        Check(_diagram.Session.CompletedNodeIds.Contains("church") && _locations.Items.Count == fixture.Nodes.Length, "progress reaches the map and location controls");
        var acquired = _controller.Acquire("orb-sword", EquipmentPosition.MainHand, null, _controller.Revision, new() { Origin = CandidateOrigin.Orb, AcquisitionConfirmed = true });
        Check(acquired.Applied && acquired.Document.OrbCandidates.IsEmpty && acquired.Document.Inventory.Any(i => i.Id == "orb-sword" && i.Position == EquipmentPosition.MainHand), "confirmed candidate reaches inventory and clears old candidate set");
        Check(acquired.Document.Inventory.Single(i => i.Id == "held-blade").Position == EquipmentPosition.Carried, "actual acquisition moves the old main into carried position");
        _session = _controller.Document; _revision = _controller.Revision; RefreshAll();
        var unknown = UnknownEffects("fixture"); var candidate = fixture.OrbCandidates.First() with { Effects = [unknown] };
        var unresolved = EquipmentAdvisor.Evaluate(fixture with { OrbCandidates = [candidate] }).Candidates.Single();
        Check(unresolved.Decision == AdviceDecision.Unresolved, "uninspected full effect coverage cannot become a confident replacement");
        var untimed = fixture with { TimeBudgetSeconds = null, ReserveSeconds = null, Edges = [] }; Display(untimed);
        Check(DestinationAdvisor.Plan(_session).Primary is not null && !_diagram.Plan.HasDrawablePath, "missing graph/time still gives a destination without a route line or ETA");
        var serialized = SessionImporter.Serialize(_session); var loaded = SessionImporter.Load(serialized);
        Check(loaded.IsValid && loaded.Session!.SourceMode == "synthetic" && loaded.Session.TimeBudgetSeconds is null, "save/load preserves synthetic provenance and unknown timing");
        Check(SessionHash(_session) == SessionHash(loaded.Session!), "build-context binding survives session serialization independent of dictionary ordering");
        var context = new BuildContext { RelicsConfirmed = true, RelicConfirmationSourceIds = ["fixture"], Relics = [new() { Id = "fixture-relic", Name = "合成遗物", Confirmed = true, SourceIds = ["fixture"] }] };
        var archive = LoadWorkspaceArchive(SerializeWorkspaceArchive(_session, context));
        Check(!archive.Legacy && archive.Context.Relics.Single().Id == "fixture-relic" && archive.Session.SourceMode == "synthetic", "complete export/import preserves relic context and session provenance together");
        Check(LoadWorkspaceArchive(serialized).Legacy, "legacy session import remains compatible with an explicitly missing build context");
        var duplicateRejected = false; try { LoadWorkspaceArchive("{\"workspaceVersion\":1,\"workspaceVersion\":1}"); } catch (ArgumentException) { duplicateRejected = true; }
        Check(duplicateRejected, "ambiguous archive fields are rejected before replacing the current session");
        var wrongVersionType = false; try { LoadWorkspaceArchive("{\"workspaceVersion\":\"1\",\"session\":{},\"context\":{}}"); } catch (ArgumentException) { wrongVersionType = true; }
        Check(wrongVersionType, "malformed archive version fails as an actionable import error rather than a UI exception");
        var temp = Path.Combine(RepositoryPaths.FindRoot(), "local", "validation", "workspace-roundtrip.json"); SaveAtomic(temp, serialized);
        Check(SessionImporter.Load(File.ReadAllText(temp)).IsValid, "atomic local session output is importable");
        var live = new LivePilotWindow();
        try { live.ApplyWorkspaceContext(fixture, false); Check(!live.HasWorkspaceRoute, "synthetic workspace geometry is withheld from the live map host"); }
        finally { live.Close(); }
        var manifest = Path.Combine(RepositoryPaths.FindRoot(), "local", "knowledge", "offline-bundle", "manifest.json");
        if (File.Exists(manifest))
        {
            var data = NightreignCompanion.Data.BundleImporter.Load(manifest);
            Check(data.IsValid && data.Bundle!.Facts.Length > 0, "prepared private source bundle verifies in the actual workspace dependency");
            _bundle = data.Bundle!; _bundleState.Text = $"已校验 {_bundle.Facts.Length} 条静态配置 · EXE {_bundle.Build.ExecutableVersion} / regulation {_bundle.Build.RegulationVersion} · 包内来源快照校验通过"; _search.Text = "追踪者"; FilterFacts();
            Check(_facts.Items.Count > 0, "actual native labels can be searched without creating inventory");
            _facts.SelectedIndex = 0; Check(_factDetails.Text.Contains("物理定位", StringComparison.Ordinal), "data detail shows physical provenance and static-data limits");
            _status.Text = "本机实际数据包已通过校验。静态配置不会自动变成本局背包。"; _tabs.SelectedIndex = 2; RenderWorkspaceImage("workspace-data.png"); _tabs.SelectedIndex = 0;
        }
        Display(fixture); _status.Text = "合成演示用于离线验证。数值与坐标均为构造，不能当作游戏实测结论。"; RenderWorkspaceImage("workspace-demo.png");
        _tabs.SelectedIndex = 1; RenderWorkspaceImage("workspace-equipment.png");
        output.AppendLine($"{count} offline-workspace checks passed. Constructed fixtures are not game validation."); return output.ToString();
    }
    private void RenderWorkspaceImage(string name)
    {
        if (Content is not FrameworkElement content) return;
        content.Measure(new Size(1400, 850)); content.Arrange(new Rect(0, 0, 1400, 850)); content.UpdateLayout();
        var bitmap = new RenderTargetBitmap(1400, 850, 96, 96, PixelFormats.Pbgra32); bitmap.Render(content);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        var path = Path.Combine(RepositoryPaths.FindRoot(), "local", "validation", name); Directory.CreateDirectory(Path.GetDirectoryName(path)!); using var stream = File.Create(path); encoder.Save(stream);
    }
}
