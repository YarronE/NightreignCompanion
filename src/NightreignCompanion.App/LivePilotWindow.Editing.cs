using System.Collections.Immutable;
using System.Windows.Input;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    private sealed record EditCheckpoint(ImmutableArray<LiveMark> Marks, ImmutableArray<MapAnchor> Anchors, MapCalibration? Calibration, MapPatchTracker Tracker, LiveSettings Settings, HeaderTemplate? Header);
    private EditCheckpoint? _editCheckpoint;
    private void BeginEditCheckpoint() => _editCheckpoint ??= new([.. _marks], [.. _anchorInputs], _calibration, _tracker.Clone(), _settings, _header);
    private void CancelEditing()
    {
        _labelPending=null;
        if (_editCheckpoint is { } checkpoint)
        {
            _marks.Clear(); _marks.AddRange(checkpoint.Marks); _anchorInputs.Clear(); _anchorInputs.AddRange(checkpoint.Anchors);
            _calibration = checkpoint.Calibration; _tracker.CopyFrom(checkpoint.Tracker); _settings = checkpoint.Settings; _header = checkpoint.Header;
        }
        _editCheckpoint = null; _marking = false; _drawingRegion = false; _dragStart = null; _paused = false; _preview.ReleaseMouseCapture(); _overlay.Hide(); RenderMarks();
        _status.Text = "已退出编辑，继续核对当前画面；连线仍需通过实际地标检查。";
    }
    private void UndoLastMark()
    {
        if (!_marking) return;
        if (_routeSession is not null && _anchorInputs.Count > 0) _anchorInputs.RemoveAt(_anchorInputs.Count - 1);
        else if (_routeSession is null && _marks.Count > 0) _marks.RemoveAt(_marks.Count - 1);
        RenderMarks(); _status.Text = "已撤销上一个地标，继续标记或取消编辑。";
    }
}
