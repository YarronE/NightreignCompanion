using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

// Geometry is in registered map coordinates. Radius is a fraction of the reference width.
internal sealed record MapCircle(NormalizedPoint Center, double Radius, bool Blue = false, bool Manual = false)
{
    internal bool Contains(NormalizedPoint p) => LiveJourney.Distance(Center, p) <= Radius * .98;

    internal bool Encloses(MapCircle other) =>
        LiveJourney.Distance(Center, other.Center) + other.Radius <= Radius + .001;

    // Fit a white circumference on the map only. Bright paths and labels cannot
    // vote for more than one sample in each sector. Prefer the forecast white ring.
    internal static MapCircle? Detect(PixelFrame frame, bool allowPartial = false) => Fit(frame, false, allowPartial) ?? Fit(frame, true, false);
    private static MapCircle? Fit(PixelFrame frame, bool blue, bool allowPartial)
    {
        var panel = MapViewLandmarks.Panel;
        var minX = (int)(panel.X * frame.Width);
        var maxX = (int)((panel.X + panel.Width) * frame.Width);
        var minY = (int)(panel.Y * frame.Height);
        var maxY = (int)((panel.Y + panel.Height) * frame.Height);
        var pixels = frame.Bgra.Span;
        var points = new List<(int X, int Y)>();
        var step = Math.Max(1, frame.Height / 1080);
        for (int y = minY; y < maxY; y += step)
            for (int x = minX; x < maxX; x += step)
            {
                int i = y * frame.Stride + x * 4;
                if (Matches(pixels, i, blue, true)) points.Add((x, y));
            }
        if (points.Count < 100 || points.Count > 24000) return null;
        var rng = new Random(934);
        var best = 0;
        MapCircle? found = null;
        for (var trial = 0; trial < 520; trial++)
        {
            var a = points[rng.Next(points.Count)];
            var b = points[rng.Next(points.Count)];
            var c = points[rng.Next(points.Count)];
            double dx = b.X - a.X, dy = b.Y - a.Y, ex = c.X - a.X, ey = c.Y - a.Y;
            var det = 2 * (dx * ey - dy * ex);
            if (Math.Abs(det) < .004 * frame.Height * frame.Height) continue;
            var u = dx * dx + dy * dy; var v = ex * ex + ey * ey;
            var x = (u * ey - v * dy) / det; var y = (v * dx - u * ex) / det;
            var radius = Math.Sqrt(x * x + y * y);
            if (radius < frame.Height * .055 || radius > frame.Height * (allowPartial ? 1.1 : .47)) continue;
            var cx = a.X + x; var cy = a.Y + y;
            int visible = 0, hits = 0, thin = 0;
            foreach (var (cos, sin) in Rays)
            {
                var px = (int)Math.Round(cx + radius * cos);
                var py = (int)Math.Round(cy + radius * sin);
                if (px < minX || px >= maxX || py < minY || py >= maxY) continue;
                visible++;
                var i = py * frame.Stride + px * 4;
                var offset = Math.Abs(cos) > .7 ? 4 * step : frame.Stride * step;
                if (Matches(pixels, i, blue) || Matches(pixels, i - offset, blue) || Matches(pixels, i + offset, blue))
                {
                    hits++;
                    if (allowPartial && (Matches(pixels, i, false, true) ||
                        Matches(pixels, i - offset, false, true) || Matches(pixels, i + offset, false, true)) &&
                        !Matches(pixels, i - offset * 6, false) && !Matches(pixels, i + offset * 6, false)) thin++;
                }
            }
            if (hits <= best) continue;
            // The edge of the white forecast can fill only a quarter of a
            // registered zoom. Require a thin bright arc, not a pale road.
            if (visible < 56 || radius > frame.Height * .47)
            {
                if (!allowPartial || visible < 24 || hits < visible * .82 || thin < visible * .65) continue;
            }
            else if (hits < visible * .58) continue;
            best = hits;
            found = new(new(cx / frame.Width, cy / frame.Height), radius / frame.Width, blue);
        }
        return found;
    }

    private static readonly (double Cos, double Sin)[] Rays = Enumerable.Range(0, 120)
        .Select(n => (Math.Cos(n * Math.PI / 60), Math.Sin(n * Math.PI / 60))).ToArray();
    private static bool Matches(ReadOnlySpan<byte> p, int i, bool blue, bool seed = false)
    {
        if (blue) return p[i] > (seed ? 171 : 147) && p[i] - p[i + 2] > (seed ? 66 : 48)
            && p[i + 1] > (seed ? 107 : 88) && p[i + 1] - p[i + 2] is > 12 and < 61 && p[i] - p[i + 1] > 35;
        var threshold = seed ? 219 : 201;
        return p[i] > threshold && p[i + 1] > threshold && p[i + 2] > threshold &&
            Math.Abs(p[i] - p[i + 2]) < 32 && Math.Abs(p[i + 1] - p[i + 2]) < 32;
    }
}
