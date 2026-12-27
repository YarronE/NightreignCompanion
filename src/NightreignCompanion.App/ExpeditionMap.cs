using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

// Keep the WPF hit test and all path segments in the original game viewport.
// The crop is visual only. It never becomes a second coordinate system.
internal sealed class ExpeditionMap : Viewbox
{
    private readonly Image _image = new() { Stretch = Stretch.Fill };
    private readonly LiveOverlay.LiveOverlayDrawing _ink = new() { MapOnly = true, IsHitTestVisible = false };
    private readonly Grid _canvas = new() { Width = 1920, Height = 1080, Background = Palette.Input };
    private readonly System.Windows.Shapes.Ellipse _center = new()
    {
        Width = 21,
        Height = 21,
        Stroke = Palette.Gold,
        StrokeThickness = 3,
        Fill = Palette.Input,
        IsHitTestVisible = false,
        Visibility = Visibility.Collapsed
    };
    private MapIconGuide.Direction? _shown;
    private CoachDecision? _coaching;
    private NormalizedPoint? _circleCenter;
    private bool _drawing;
    internal readonly Button Mark = new() { Content = "手标圈线" };
    internal readonly Button Restore = new() { Content = "恢复自动圈", Visibility = Visibility.Collapsed };
    internal event Action<MapIconGuide.Direction>? BoundaryChanged;
    internal event Action<string>? Message;
    internal bool HasImage => _image.Source is not null;
    internal event Action<NormalizedPoint, bool>? Picked;

    internal ExpeditionMap()
    {
        var panel = MapViewLandmarks.Panel;
        var crop = new Canvas { Width = panel.Width * 1920, Height = panel.Height * 1080, ClipToBounds = true };
        Canvas.SetLeft(_canvas, -panel.X * 1920);
        Canvas.SetTop(_canvas, -panel.Y * 1080);
        _canvas.Children.Add(_image);
        _canvas.Children.Add(_ink);
        _canvas.Children.Add(_center);
        Mark.Click += (_, _) =>
        {
            _drawing = !_drawing;
            _circleCenter = null;
            RefreshMarker();
            Message?.Invoke(_drawing ? "左键点圈心，再点圈边。画完会重排圈内路线。" : "已取消标圈。");
        };
        Restore.Click += (_, _) =>
        {
            if (_shown is not { } source) return;
            _drawing = false; _circleCenter = null;
            RefreshMarker();
            BoundaryChanged?.Invoke(source.RestoreCircle(DateTimeOffset.UtcNow));
        };
        crop.Children.Add(_canvas);
        Child = crop;
        Stretch = Stretch.Uniform;
        _canvas.MouseWheel += (_, e) =>
        {
            ZoomBy(e.Delta > 0 ? 1.22 : 1 / 1.22, Local(e.GetPosition(_canvas)));
            e.Handled = true;
        };
        _canvas.MouseMove += (_, e) =>
        {
            if (_drag is not { } old || e.MiddleButton != MouseButtonState.Pressed) return;
            var current = e.GetPosition(_canvas);
            _drag = current;
            SetViewport(_lens.Scale, _lens.X + (current.X - old.X) / 1920, _lens.Y + (current.Y - old.Y) / 1080);
        };
        _canvas.MouseUp += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Middle) { _drag = null; _canvas.ReleaseMouseCapture(); }
        };
        _canvas.LostMouseCapture += (_, _) => _drag = null;
        _canvas.MouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Middle)
            {
                if (e.ClickCount > 1) ResetViewport();
                else { _drag = e.GetPosition(_canvas); _canvas.CaptureMouse(); }
                e.Handled = true;
                return;
            }
            if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
            var pixel = e.GetPosition(_canvas);
            var p = SourcePoint(Local(pixel));
            if (!panel.Contains(p)) return;
            if (_drawing && _shown is { } source)
            {
                if (e.ChangedButton != MouseButton.Left) return;
                if (_circleCenter is null)
                {
                    _circleCenter = source.ToReference(p);
                    RefreshMarker();
                    Message?.Invoke("圈心已定，再点圈边。手标范围须在已识别的安全圈内。");
                    return;
                }
                var change = source.MarkCircle(_circleCenter.Value, p);
                if (change is null) { Message?.Invoke("圈太小或超出安全圈。重新点圈边，或取消标圈。"); return; }
                _drawing = false; _circleCenter = null; RefreshMarker();
                BoundaryChanged?.Invoke(change);
                return;
            }
            Picked?.Invoke(p, e.ChangedButton == MouseButton.Right);
        };
    }

    private void RefreshMarker()
    {
        Mark.Content = _drawing ? "取消标圈" : "手标圈线";
        Mark.IsEnabled = _shown is { PlayerVisible: true };
        Restore.Visibility = _shown?.Journey.Circle is { Manual: true } ? Visibility.Visible : Visibility.Collapsed;
        _center.Visibility = Visibility.Collapsed;
        if (_drawing && _circleCenter is { } center && _shown is { } source)
        {
            var pixel = _lens.Apply(source.Mapping.Apply(center));
            _center.Visibility = Visibility.Visible;
            _center.RenderTransform = new TranslateTransform((pixel.X - .5) * 1920, (pixel.Y - .5) * 1080);
        }
    }
    internal void ShowFrame(BitmapSource? source)
    {
        _image.Source = source;
        if (source is null) ResetViewport();
    }
    internal void ShowPlan(MapIconGuide.Direction? direction, long revision, CoachDecision? coaching = null)
    {
        if (direction is not { PlayerVisible: true } || !ReferenceEquals(_shown?.Reference, direction.Reference))
        {
            _drawing = false; _circleCenter = null;
        }
        // Ignore sub-icon registration noise between consecutive game frames.
        // A real pan, a game zoom or a different map still resets the local lens.
        var changed = _shown == null || direction == null || !ReferenceEquals(_shown.Reference, direction.Reference)
            || MapViewLandmarks.Different(_shown.Mapping, direction.Mapping);
        _shown = direction;
        _coaching = coaching;
        _revision = revision;
        if (changed && _lens.Scale > 1) ResetViewport();
        else Paint();
    }

    // Local zoom only changes the rehearsal viewport. Game overlays stay
    // attached to the actual capture. Hit tests invert this same transform.
    private MapViewLandmarks.Transform _lens = new(1, 0, 0);
    private Point? _drag;
    private long _revision;
    private NormalizedPoint Local(Point p) => new(p.X / 1920, p.Y / 1080);
    internal NormalizedPoint SourcePoint(NormalizedPoint view) =>
        new((view.X - _lens.X) / _lens.Scale, (view.Y - _lens.Y) / _lens.Scale);
    internal void ZoomBy(double factor, NormalizedPoint center)
    {
        if (_image.Source is null || !MapViewLandmarks.Panel.Contains(center) || !double.IsFinite(factor)) return;
        var point = SourcePoint(center);
        var scale = Math.Clamp(_lens.Scale * factor, 1, 4);
        SetViewport(scale, center.X - point.X * scale, center.Y - point.Y * scale);
    }
    private void SetViewport(double scale, double dx, double dy)
    {
        var panel = MapViewLandmarks.Panel;
        _lens = new(scale, Math.Clamp(dx, (panel.X + panel.Width) * (1 - scale), panel.X * (1 - scale)),
            Math.Clamp(dy, (panel.Y + panel.Height) * (1 - scale), panel.Y * (1 - scale)));
        _image.RenderTransform = new MatrixTransform(scale, 0, 0, scale, _lens.X * 1920, _lens.Y * 1080);
        Paint();
    }
    internal void ResetViewport()
    {
        _drag = null;
        if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();
        SetViewport(1, 0, 0);
    }

    private void Paint()
    {
        RefreshMarker();
        if (_shown is not { } original)
        {
            _ink.Update(null, [], null, null, 1, 1, OverlayCorner.LeftTop);
            return;
        }
        if (_coaching != null) original = _coaching.Filter(original);
        var t = original.Mapping;
        var player = _lens.Apply(original.Player);
        var direction = original with
        {
            Player = player, Destination = _lens.Apply(original.Destination),
            PlayerVisible = original.PlayerVisible && MapViewLandmarks.Panel.Contains(player),
            Mapping = new(t.Scale * _lens.Scale, t.X * _lens.Scale + _lens.X, t.Y * _lens.Scale + _lens.Y)
        };
        var geometry = direction.Geometry(_revision);
        var card = new GameOverlayCard("", "", "", "", OverlayPlacement.Map)
            { Route = [.. direction.Journey.Steps], Boundary = _coaching is { Input.Located: false } ? null : direction.ProjectedBoundary };
        _ink.Update(geometry.Projection, geometry.Marks, null, card, 1, 1, OverlayCorner.LeftTop);
    }
}
