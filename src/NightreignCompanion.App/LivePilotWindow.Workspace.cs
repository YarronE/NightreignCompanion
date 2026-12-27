using NightreignCompanion.Core;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private SessionDocument? _lastWorkspaceDocument;
    private bool _workspaceExpired, _manualInventoryInvalid;
    private void DropManualInventory() => _manualInventoryInvalid = true;
    internal bool HasWorkspaceRoute => _routeSession is not null;
    internal System.Collections.Immutable.ImmutableArray<LiveOwned> ConfirmedOwnedSnapshot() => [.. _owned.Where(item => item.Position is "主手" or "副手" or "携带")];
    internal void ApplyWorkspaceContext(SessionDocument session, bool newOuting)
    {
        if (!newOuting && ReferenceEquals(_lastWorkspaceDocument, session)) return;
        if (newOuting || _lastWorkspaceDocument?.MapId != session.MapId || _lastWorkspaceDocument?.Day != session.Day) _header = null;
        _lastWorkspaceDocument = session;
        _manualInventoryInvalid = false;
        _workspaceExpired = false;
        _editCheckpoint = null; _marking = false; _drawingRegion = false; _paused = false; _dragStart = null; _preview.ReleaseMouseCapture();
        // A new manual revision invalidates geometry; it never becomes a captured observation.
        InvalidateMap(); _anchorInputs.Clear(); _routeSession = null; _routePlan = null; _marks.Clear();
        _anchorNode.ItemsSource = null; _anchorNode.Visibility = System.Windows.Visibility.Collapsed;
        RebuildVision();
        if (newOuting) { ResetExpedition(); ResetOrb(); _passives.Clear(); _quote=null; _discard.Items.Clear(); _owned.Clear(); _confirmedLoot.Clear(); _slotStability.Clear(); RenderInventory(); }
        if (session.SourceMode == "manual")
        {
            if (session.Intent.CharacterId is "追踪者" or "守护者" or "铁眼" or "女爵" or "无赖" or "复仇者" or "隐士" or "执行者") _characters.SelectedItem = session.Intent.CharacterId;
            var families = (_preferredFamily.ItemsSource as System.Collections.Generic.IEnumerable<FamilyChoice>)?.ToList() ?? [];
            var choice = families.FirstOrDefault(f => f.Id == session.Intent.PreferredWeaponFamily);
            if (choice is null) { choice = new(session.Intent.PreferredWeaponFamily, session.Intent.PreferredWeaponFamily); families.Add(choice); _preferredFamily.ItemsSource = families; }
            _preferredFamily.SelectedItem = choice;
            var plan = RoutePlanner.Plan(session);
            if (plan.HasDrawablePath && !plan.Stops.IsEmpty)
            {
                _routeSession = session; _routePlan = plan; _mapId = session.MapId;
                foreach (var id in plan.PathNodeIds) { var node = session.Nodes.First(n => n.Id == id); _marks.Add(new(node.Name, new(node.Position!.X, node.Position.Y))); }
                _anchorNode.ItemsSource = session.Nodes.Where(n => n.Position is not null && n.Day == session.Day).ToArray(); _anchorNode.SelectedIndex = 0; _anchorNode.Visibility = System.Windows.Visibility.Visible;
                _status.Text = "工作台路线已更新。请在实际地图重新确认对应地标后显示。";
            }
        }
        RenderMarks(); RenderAdvice();
    }
}
