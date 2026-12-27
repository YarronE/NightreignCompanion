namespace NightreignCompanion.Vision;

/// <summary>Registers two map views using stationary symbols or overlapping terrain.</summary>
public sealed class MapViewLandmarks
{
    public static readonly NormalizedRect Panel = new(.568, .16, .385, .687);
    public sealed record Transform(double Scale, double X, double Y)
    {
        public NormalizedPoint Apply(NormalizedPoint p) => new(p.X * Scale + X, p.Y * Scale + Y);
    }

    private readonly List<NormalizedPoint> _points = [];
    public IReadOnlyList<NormalizedPoint> GoldCandidates => _points.AsReadOnly();
    private readonly CaptureIdentity _target;
    private readonly MapTerrain _terrain;
    private MapViewLandmarks(PixelFrame frame)
    {
        _target = frame.Target;
        _terrain = new(frame);
    }

    public static MapViewLandmarks Read(PixelFrame frame, IReadOnlyList<NormalizedPoint>? symbols = null)
    {
        var result = new MapViewLandmarks(frame);
        if (symbols is { Count: >= 4 and <= 32 } && symbols.All(p => p.IsValid && Panel.Contains(p)))
        {
            result._points.AddRange(symbols);
            return result;
        }
        // A reference-sized occupancy grid also normalizes sampling cost across DPIs.
        const int width = 370, height = 370;
        var grid = new bool[width * height];
        var pixels = frame.Bgra.Span;
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var px = (int)((Panel.X + Panel.Width * (x + .5) / width) * frame.Width);
            var py = (int)((Panel.Y + Panel.Height * (y + .5) / height) * frame.Height);
            var i = py * frame.Stride + px * 4;
            var b = pixels[i]; var g = pixels[i+1]; var r = pixels[i+2];
            grid[y*width+x] = r >= 165 && g >= 125 && g-b > 60 && r-g is >= 0 and < 75;
        }
        var queue = new Queue<int>();
        for (var k = 0; k < grid.Length; k++)
        {
            if (!grid[k]) continue;
            grid[k] = false; queue.Enqueue(k);
            var left = width; var right = 0; var top = height; var bottom = 0; var count = 0;
            while (queue.TryDequeue(out var v))
            {
                var x = v % width; var y = v / width;
                left = Math.Min(left,x); right = Math.Max(right,x); top = Math.Min(top,y); bottom = Math.Max(bottom,y); count++;
                for (var row = Math.Max(0,y-1); row <= Math.Min(height-1,y+1); row++)
                for (var col = Math.Max(0,x-1); col <= Math.Min(width-1,x+1); col++)
                {
                    var n = row*width+col;
                    if (grid[n]) { grid[n] = false; queue.Enqueue(n); }
                }
            }
            var w = right-left+1; var h = bottom-top+1;
            if (count < 6 || w is < 3 or > 32 || h is < 3 or > 32 || w > 1.6*h || h > 1.6*w || count < .28*w*h) continue;
            result._points.Add(new(Panel.X + Panel.Width*(left+right+1)/(2*width), Panel.Y + Panel.Height*(top+bottom+1)/(2*height)));
        }
        return result;
    }

    public Transform? Register(MapViewLandmarks current, Transform? hint = null)
    {
        if (_target != current._target) return null;
        return MatchGold(current) ?? _terrain.Register(current._terrain, hint);
    }

    private Transform? MatchGold(MapViewLandmarks current)
    {
        if (_points.Count is < 4 or > 40 || current._points.Count is < 4 or > 40) return null;
        if (_points.Count == current._points.Count && _points.Zip(current._points).All(pair => Math.Abs(pair.First.X-pair.Second.X)<.0008 && Math.Abs(pair.First.Y-pair.Second.Y)<.0014))
            return new(1,0,0);
        Transform? best = null; int bestCount = 3; double bestResidual = double.MaxValue;
        Transform? rival = null; int rivalCount = 0;
        for (var i = 0; i < _points.Count; i++)
        for (var j = i+1; j < _points.Count; j++)
        {
            var a = _points[i]; var b = _points[j]; var dx = b.X-a.X; var dy = b.Y-a.Y;
            var norm = dx*dx + dy*dy;
            if (norm < .004) continue;
            foreach (var c in current._points)
            foreach (var d in current._points)
            {
                var scale = ((d.X-c.X)*dx+(d.Y-c.Y)*dy)/norm;
                if (scale is < .16 or > 6 || Math.Abs(d.X-c.X-scale*dx) > .002 || Math.Abs(d.Y-c.Y-scale*dy) > .003) continue;
                var t = new Transform(scale,c.X-scale*a.X,c.Y-scale*a.Y);
                int count = 0; double residual = 0; ulong used = 0;
                foreach (var point in _points)
                {
                    var p = t.Apply(point);
                    int closest = -1; double distance = .004*.004;
                    for (var n = 0; n < current._points.Count; n++)
                    {
                        if ((used & (1UL << n)) != 0) continue;
                        var candidate = current._points[n]; var ex = candidate.X-p.X; var ey = (candidate.Y-p.Y)*.5625;
                        var error = ex*ex+ey*ey;
                        if (error < distance) { closest = n; distance = error; }
                    }
                    if (closest >= 0) { used |= 1UL << closest; count++; residual += distance; }
                }
                if (count < 4) continue;
                if (count > bestCount || count == bestCount && residual < bestResidual)
                {
                    if (best is not null && Different(best,t)) { rival = best; rivalCount = bestCount; }
                    best = t; bestCount = count; bestResidual = residual;
                }
                else if (best is not null && Different(best,t) && count > rivalCount) { rival = t; rivalCount = count; }
            }
        }
        return best is not null && (rival is null || !Different(best,rival) || bestCount > rivalCount) ? best : null;
    }

    public static bool Different(Transform a, Transform b)
    {
        foreach (var p in new[] { new NormalizedPoint(.6,.25), new NormalizedPoint(.9,.75) })
        {
            var u = a.Apply(p); var v = b.Apply(p);
            if (Math.Abs(u.X-v.X) > .014 || Math.Abs(u.Y-v.Y) > .025) return true;
        }
        return false;
    }
}
