using System.Collections.Immutable;

namespace NightreignCompanion.Vision;

public enum MapCoordinateSpace { Unknown, SyntheticDiagram, KnownGameMap, CurrentCapturedView }
public enum CalibrationMode { AxisAlignedTwoPoint, AffineThreePoint }
public sealed record MapAnchor(string Id, NormalizedPoint MapPoint, NormalizedPoint CapturedPoint);
public sealed record TrackedMapAnchor(string Id, NormalizedPoint CapturedPoint);
public sealed record ProjectedSegment(NormalizedPoint Start, NormalizedPoint End);
public sealed record GeometryProjection(bool IsValid, ImmutableArray<ProjectedSegment> Segments, ImmutableArray<string> Gaps, long GeometryRevision);
public sealed record CalibrationResult(MapCalibration? Calibration, ImmutableArray<string> Errors) { public bool IsValid => Calibration is not null && Errors.IsEmpty; }

public sealed class MapCalibration
{
    public string MapId { get; }
    public MapCoordinateSpace CoordinateSpace { get; }
    public CaptureIdentity Target { get; }
    public NormalizedRect Viewport { get; }
    public CalibrationMode Mode { get; }
    public ImmutableArray<MapAnchor> Anchors { get; }
    public string TransformToken { get; }
    public long ReferenceFrameRevision { get; }
    private readonly double _a, _b, _c, _d, _e, _f;
    private MapCalibration(string mapId, MapCoordinateSpace coordinateSpace, CaptureIdentity target, NormalizedRect viewport, CalibrationMode mode, ImmutableArray<MapAnchor> anchors, string transformToken, long referenceFrameRevision, double a, double b, double c, double d, double e, double f)
    { MapId = mapId; CoordinateSpace = coordinateSpace; Target = target; Viewport = viewport; Mode = mode; Anchors = anchors; TransformToken = transformToken; ReferenceFrameRevision = referenceFrameRevision; _a = a; _b = b; _c = c; _d = d; _e = e; _f = f; }

    public static CalibrationResult Create(string mapId, MapCoordinateSpace coordinateSpace, CaptureIdentity target, NormalizedRect viewport, ImmutableArray<MapAnchor> anchors, long referenceFrameRevision, string transformToken = "")
    {
        if (string.IsNullOrWhiteSpace(mapId) || coordinateSpace is not (MapCoordinateSpace.KnownGameMap or MapCoordinateSpace.CurrentCapturedView)) return new(null, ["必须声明真实地图或本次真实截图坐标，不能复用合成示意图。"]);
        if (target is null || target.ClientWidth < 1 || target.ClientHeight < 1 || target.Generation < 1 || string.IsNullOrWhiteSpace(target.TargetId) || !viewport.IsValid || referenceFrameRevision < 1) return new(null, ["窗口身份、视口或参考帧无效。"]);
        if (anchors.IsDefault || anchors.Length is not (2 or 3) || anchors.Any(anchor => anchor is null || string.IsNullOrWhiteSpace(anchor.Id) || !anchor.MapPoint.IsValid || !anchor.CapturedPoint.IsValid || !viewport.Contains(anchor.CapturedPoint)) || anchors.Select(anchor => anchor.Id).Distinct().Count() != anchors.Length) return new(null, ["需要两个轴向锚点或三个非共线锚点，坐标必须有效且落在地图视口内。"]);
        double a, b, c, d, e, f;
        var p = anchors[0]; var q = anchors[1];
        if (anchors.Length == 2)
        {
            var dx = q.MapPoint.X - p.MapPoint.X; var dy = q.MapPoint.Y - p.MapPoint.Y;
            if (Math.Abs(dx) < .02 || Math.Abs(dy) < .02 || Math.Abs(q.CapturedPoint.X - p.CapturedPoint.X) < .005 || Math.Abs(q.CapturedPoint.Y - p.CapturedPoint.Y) < .005) return new(null, ["双点校准必须在横纵方向都充分分离；此模式假定无旋转与剪切。"]);
            a = (q.CapturedPoint.X - p.CapturedPoint.X) / dx; b = 0; c = p.CapturedPoint.X - a * p.MapPoint.X;
            d = 0; e = (q.CapturedPoint.Y - p.CapturedPoint.Y) / dy; f = p.CapturedPoint.Y - e * p.MapPoint.Y;
        }
        else
        {
            var r = anchors[2];
            var determinant = p.MapPoint.X * (q.MapPoint.Y - r.MapPoint.Y) + q.MapPoint.X * (r.MapPoint.Y - p.MapPoint.Y) + r.MapPoint.X * (p.MapPoint.Y - q.MapPoint.Y);
            if (Math.Abs(determinant) < .0001) return new(null, ["来源锚点共线或间距过小，无法可靠校准。"]);
            (double A, double B, double C) Solve(double v1, double v2, double v3) =>
                ((v1 * (q.MapPoint.Y - r.MapPoint.Y) + v2 * (r.MapPoint.Y - p.MapPoint.Y) + v3 * (p.MapPoint.Y - q.MapPoint.Y)) / determinant,
                (v1 * (r.MapPoint.X - q.MapPoint.X) + v2 * (p.MapPoint.X - r.MapPoint.X) + v3 * (q.MapPoint.X - p.MapPoint.X)) / determinant,
                (v1 * (q.MapPoint.X * r.MapPoint.Y - r.MapPoint.X * q.MapPoint.Y) + v2 * (r.MapPoint.X * p.MapPoint.Y - p.MapPoint.X * r.MapPoint.Y) + v3 * (p.MapPoint.X * q.MapPoint.Y - q.MapPoint.X * p.MapPoint.Y)) / determinant);
            (a, b, c) = Solve(p.CapturedPoint.X, q.CapturedPoint.X, r.CapturedPoint.X);
            (d, e, f) = Solve(p.CapturedPoint.Y, q.CapturedPoint.Y, r.CapturedPoint.Y);
        }
        var values = new[] { a, b, c, d, e, f };
        if (values.Any(value => !double.IsFinite(value) || Math.Abs(value) > 100) || a * e - b * d < .00001 || anchors.Length == 2 && (a <= 0 || e <= 0)) return new(null, ["校准发生镜像、退化或异常缩放，需重新选点。"]);
        return new(new(mapId, coordinateSpace, target, viewport, anchors.Length == 2 ? CalibrationMode.AxisAlignedTwoPoint : CalibrationMode.AffineThreePoint, anchors, transformToken, referenceFrameRevision, a, b, c, d, e, f), []);
    }

    public NormalizedPoint Transform(NormalizedPoint point)
    {
        if (!point.IsValid) throw new ArgumentException("Source map point must be normalized and finite.");
        return new(_a * point.X + _b * point.Y + _c, _d * point.X + _e * point.Y + _f);
    }

    /// <summary>Requires current tracked landmarks, or an explicitly confirmed unchanged-view token.</summary>
    public GeometryProjection Project(string mapId, MapCoordinateSpace coordinateSpace, CaptureIdentity target, NormalizedRect viewport, ImmutableArray<NormalizedPoint> connectedPath, ImmutableArray<TrackedMapAnchor> currentAnchors, long frameRevision, long geometryRevision, bool mapIsStable, string transformToken = "", double anchorTolerance = .004)
    {
        GeometryProjection Failure(string text) => new(false, [], [text], geometryRevision);
        if (mapId != MapId || coordinateSpace != CoordinateSpace || target != Target || viewport != Viewport || !mapIsStable || frameRevision < ReferenceFrameRevision || geometryRevision < 1) return Failure("地图、窗口、视口或稳定状态已改变，暂停旧路线。");
        if (!double.IsFinite(anchorTolerance) || anchorTolerance is <= 0 or > .05 || connectedPath.IsDefault || connectedPath.Length is < 2 or > 4096 || connectedPath.Any(point => !point.IsValid)) return Failure("路线坐标或跟踪容差无效。");
        var tokenConfirmed = !string.IsNullOrWhiteSpace(TransformToken) && transformToken == TransformToken;
        if (!tokenConfirmed || !currentAnchors.IsDefaultOrEmpty)
        {
            if (currentAnchors.IsDefault || currentAnchors.Any(anchor => anchor is null || !anchor.CapturedPoint.IsValid) || currentAnchors.Select(anchor => anchor.Id).Distinct().Count() != currentAnchors.Length) return Failure("当前地图跟踪锚点无效。");
            foreach (var reference in Anchors)
            {
                var tracked = currentAnchors.FirstOrDefault(anchor => anchor.Id == reference.Id);
                if (tracked is null) return Failure("无法在当前帧跟踪校准地标，需锁定地图视图或重新校准。");
                var dx = tracked.CapturedPoint.X - reference.CapturedPoint.X; var dy = tracked.CapturedPoint.Y - reference.CapturedPoint.Y;
                if (Math.Sqrt(dx * dx + dy * dy) > anchorTolerance) return Failure("检测到地图平移、缩放或地标移动，旧路线已隐藏。 ");
            }
        }
        var segments = ImmutableArray.CreateBuilder<ProjectedSegment>();
        for (var index = 1; index < connectedPath.Length; index++)
        {
            var start = Transform(connectedPath[index - 1]); var end = Transform(connectedPath[index]);
            if (Clip(start, end, Viewport) is { } segment) segments.Add(segment);
        }
        return new(true, segments.ToImmutable(), Mode == CalibrationMode.AxisAlignedTwoPoint ? ["双点模式按无旋转、无剪切映射；地标连接线不代表地形通路。"] : ["仅投影已提供的地标连接；不推断地形通路。"], geometryRevision);
    }

    public static ProjectedSegment? Clip(NormalizedPoint start, NormalizedPoint end, NormalizedRect bounds)
    {
        var dx = end.X - start.X; var dy = end.Y - start.Y; var enter = 0d; var exit = 1d;
        bool Edge(double p, double q)
        {
            if (Math.Abs(p) < 1e-12) return q >= 0;
            var r = q / p;
            if (p < 0) { if (r > exit) return false; enter = Math.Max(enter, r); }
            else { if (r < enter) return false; exit = Math.Min(exit, r); }
            return true;
        }
        if (!Edge(-dx, start.X - bounds.X) || !Edge(dx, bounds.X + bounds.Width - start.X) || !Edge(-dy, start.Y - bounds.Y) || !Edge(dy, bounds.Y + bounds.Height - start.Y)) return null;
        return new(new(start.X + enter * dx, start.Y + enter * dy), new(start.X + exit * dx, start.Y + exit * dy));
    }
}
