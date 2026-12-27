namespace NightreignCompanion.Vision;

// A zoomed map can contain fewer than four graces. Match the terrain itself
// instead of estimating the map scale from icon size. Only a summed-area table
// of the map panel survives the current frame. No screenshots or level seeds.
internal sealed class MapTerrain
{
    private const int Size = 240, Stride = Size + 1;
    private readonly int[] _light = new int[Stride * Stride];
    private const int Shortlist = 12;
    private readonly record struct Pose(double X, double Y, double Scale, bool Inverse, double Score = 0)
    {
        // X/Y are the centre of the more detailed panel in the overview.
        public MapViewLandmarks.Transform Projection()
        {
            var panel = MapViewLandmarks.Panel;
            double x = panel.X + panel.Width * X / Size, y = panel.Y + panel.Height * Y / Size;
            double dx = panel.X + panel.Width / 2 - x * Scale, dy = panel.Y + panel.Height / 2 - y * Scale;
            return !Inverse ? new(Scale, dx, dy) : new(1 / Scale, -dx / Scale, -dy / Scale);
        }
    }

    public MapTerrain(PixelFrame frame)
    {
        var panel = MapViewLandmarks.Panel;
        var pixels = frame.Bgra.Span;
        Span<int> columns = stackalloc int[2 * Size];
        for (int x = 0; x < columns.Length; x++)
            columns[x] = 4 * (int)((panel.X + panel.Width * (x + .5) / columns.Length) * frame.Width);
        for (int y = 0; y < Size; y++)
        {
            int a = (int)((panel.Y + panel.Height * (y + .25) / Size) * frame.Height) * frame.Stride;
            int b = (int)((panel.Y + panel.Height * (y + .75) / Size) * frame.Height) * frame.Stride;
            int sum = 0;
            for (int x = 0; x < Size; x++)
            {
                int l = columns[2 * x], r = columns[2 * x + 1];
                sum += (Luma(pixels, a + l) + Luma(pixels, a + r) + Luma(pixels, b + l) + Luma(pixels, b + r)) >> 4;
                _light[(y + 1) * Stride + x + 1] = _light[y * Stride + x + 1] + sum;
            }
        }
        static int Luma(ReadOnlySpan<byte> p, int i) => p[i] + 2 * p[i + 1] + p[i + 2];
    }

    private int Sum(int x, int y, int endX, int endY) =>
        _light[endY * Stride + endX] - _light[y * Stride + endX] - _light[endY * Stride + x] + _light[y * Stride + x];

    private struct Correlation
    {
        private double _x, _y, _xx, _yy, _xy;
        private int _n;
        public void Add(double x, double y)
        {
            _x += x; _y += y; _xx += x * x; _yy += y * y; _xy += x * y; _n++;
        }
        public double Value(int possible, int contrast)
        {
            if (_n < possible * .58) return 0;
            var vx = _xx * _n - _x * _x;
            var vy = _yy * _n - _y * _y;
            var min = _n * contrast;
            if (vx < min * min || vy < min * min) return 0;
            return (_xy * _n - _x * _y) / Math.Sqrt(vx * vy) - .12 * (1 - (double)_n / possible);
        }
    }

    private static bool Similar(Pose a, Pose b, double radius) => a.Inverse == b.Inverse &&
        Math.Abs(a.X - b.X) * b.Scale < radius && Math.Abs(a.Y - b.Y) * b.Scale < radius &&
        Math.Abs(a.Scale / b.Scale - 1) * Size / 2 < radius;

    // Compare the shared footprint. Extrapolating two nearby zoom fits to
    // opposite edges of the entire overview exaggerates small scale errors.
    private static bool Distinct(Pose a, Pose b) => a.Inverse == b.Inverse
        ? !Similar(a, b, 7) : MapViewLandmarks.Different(a.Projection(), b.Projection());

    private static void Offer(Span<Pose> candidates, Pose pose)
    {
        var index = 0;
        for (var i = 0; i < candidates.Length; i++)
        {
            if (Similar(candidates[i], pose, 23)) { index = i; break; }
            if (candidates[i].Score < candidates[index].Score) index = i;
        }
        if (pose.Score > candidates[index].Score) candidates[index] = pose;
    }

    private void Search(MapTerrain detail, bool inverse, Span<Pose> best)
    {
        const int tiles = 6, cell = Size / tiles;
        Span<double> thumbnail = stackalloc double[tiles * tiles];
        for (int y = 0; y < tiles; y++)
        for (int x = 0; x < tiles; x++)
            thumbnail[y * tiles + x] = detail.Sum(x * cell, y * cell, (x + 1) * cell, (y + 1) * cell) / (double)(cell * cell);
        for (int width = cell; width >= 7; width = (int)Math.Round(width * .85))
        {
            int step = width / 2;
            double scale = (double)cell / width;
            double unit = 1d / (width * width);
            for (int top = -width * 2; top <= Size - width * 4; top += step)
            for (int left = -width * 2; left <= Size - width * 4; left += step)
            {
                var score = new Correlation();
                for (int j = 0, y = top; j < tiles; j++, y += width)
                {
                    if (y < 0 || y + width > Size) continue;
                    for (int i = 0, x = left; i < tiles; i++, x += width)
                        if (x >= 0 && x + width <= Size)
                            score.Add(Sum(x, y, x + width, y + width) * unit, thumbnail[j * tiles + i]);
                }
                double value = score.Value(tiles * tiles, 7);
                if (value >= .53) Offer(best, new(left + 3 * width, top + 3 * width, scale, inverse, value));
            }
        }
    }

    private double Score(MapTerrain detail, Pose pose, int tiles, bool structure = false)
    {
        var result = new Correlation();
        double size = (double)Size / tiles, w = size / pose.Scale;
        int length = (int)size;
        for (int j = 0; j < tiles; j++)
        {
            int y = (int)Math.Round(pose.Y + (j - tiles * .5) * w);
            int y2 = (int)Math.Round(pose.Y + (j + 1 - tiles * .5) * w);
            if (y < 0 || y2 > Size || y2 <= y) continue;
            for (int i = 0; i < tiles; i++)
            {
                int x = (int)Math.Round(pose.X + (i - tiles * .5) * w);
                int x2 = (int)Math.Round(pose.X + (i + 1 - tiles * .5) * w);
                if (x < 0 || x2 > Size || x2 <= x) continue;
                double a = Sum(x, y, x2, y2) / (double)((x2 - x) * (y2 - y));
                double b = detail.Sum(i * length, j * length, (i + 1) * length, (j + 1) * length) / (double)(length * length);
                if (structure)
                {
                    // Fine local relief must agree as well as large bright or dark regions.
                    int d = Math.Max(1, (int)Math.Round(w));
                    if (i == 0 || j == 0 || i + 1 == tiles || j + 1 == tiles || x < d || y < d || x2 + d > Size || y2 + d > Size) continue;
                    a -= Sum(x - d, y - d, x2 + d, y2 + d) / (double)((x2 - x + 2 * d) * (y2 - y + 2 * d));
                    b -= detail.Sum((i - 1) * length, (j - 1) * length, (i + 2) * length, (j + 2) * length) / (double)(9 * length * length);
                }
                result.Add(a, b);
            }
        }
        return result.Value(structure ? (tiles - 2) * (tiles - 2) : tiles * tiles, structure ? 5 : 11);
    }

    private Pose Refine(MapTerrain detail, Pose seed, double step, int tiles)
    {
        var best = seed with { Score = 0 };
        for (int j = -1; j <= 1; j++)
        for (int i = -1; i <= 1; i++)
        for (int k = -1; k <= 1; k++)
        {
            var pose = new Pose(seed.X + i * step / seed.Scale, seed.Y + j * step / seed.Scale,
                seed.Scale * (1 + k * step / (Size / 2)), seed.Inverse);
            if (pose.Scale is < .94 or > 6) continue;
            var value = Score(detail, pose, tiles);
            if (value > best.Score) best = pose with { Score = value };
        }
        return best;
    }

    private Pose Verify(MapTerrain detail, Pose pose)
    {
        double broad = Score(detail, pose, 24);
        if (broad < .76) return default;
        double local = Score(detail, pose, 24, true);
        if (local < .52) return default;
        return pose with { Score = .5 * (broad + local) };
    }

    public MapViewLandmarks.Transform? Register(MapTerrain other, MapViewLandmarks.Transform? hint)
    {
        // Repeat views still have to agree with THIS frame. The previous
        // transform is a search seed only, never the result of a timeout.
        if (hint is { Scale: > .16 and <= 6 })
        {
            var p = MapViewLandmarks.Panel;
            double cx = p.X + p.Width / 2, cy = p.Y + p.Height / 2;
            bool reverse = hint.Scale < 1;
            double x = reverse ? cx * hint.Scale + hint.X : (cx - hint.X) / hint.Scale;
            double y = reverse ? cy * hint.Scale + hint.Y : (cy - hint.Y) / hint.Scale;
            var pose = new Pose((x - p.X) * Size / p.Width, (y - p.Y) * Size / p.Height,
                reverse ? 1 / hint.Scale : hint.Scale, reverse);
            var large = reverse ? other : this;
            var small = reverse ? this : other;
            var baseline = large.Verify(small, pose);
            if (baseline.Score >= .74)
            {
                // A fractional scale step on an unchanged map must not move labels.
                var update = large.Verify(small, large.Refine(small, pose, 1.2, 30));
                return update.Score > baseline.Score + .008 ? update.Projection() : hint;
            }
        }
        Span<Pose> candidates = stackalloc Pose[Shortlist];
        candidates.Clear();
        Search(other, false, candidates);
        other.Search(this, true, candidates);
        Pose best = default, rival = default;
        foreach (var seed in candidates)
        {
            if (seed.Score == 0) continue;
            var large = seed.Inverse ? other : this;
            var small = seed.Inverse ? this : other;
            var pose = large.Refine(small, seed, 8, 10);
            pose = large.Refine(small, pose, 4, 12);
            if (pose.Score < .65) continue;
            pose = large.Refine(small, pose, 2, 20);
            pose = large.Refine(small, pose, 1, 30);
            pose = large.Refine(small, pose, .5, 40);
            pose = large.Verify(small, pose);
            if (pose.Score <= 0) continue;
            if (pose.Score > best.Score)
            {
                if (best.Score > 0 && Distinct(best, pose)) rival = best;
                best = pose;
            }
            else if (pose.Score > rival.Score && Distinct(best, pose)) rival = pose;
        }
        return best.Score > 0 && best.Score - rival.Score >= .075 ? best.Projection() : null;
    }
}
