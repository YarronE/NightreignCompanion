using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

// Angle to the recorded waypoint, relative to the camera. This does not
// estimate movement, obstacle clearance or distance travelled after map close.
internal sealed record FieldPin(string Name, string Action, string Bearing, double? Turn, bool AtSite, string Source)
{
    internal string Cue => Turn switch
    {
        null => Bearing,
        >= -8 and <= 8 => "正前方",
        < -155 or > 155 => "身后",
        < 0 => "向左转",
        _ => "向右转"
    };
}

internal static class HudCompass
{
    // Cardinal letters are about 272 pixels apart on the 1440p layout.
    // A small stroke grammar checks the stem, crossbars and negative space
    // of each letter. The screen is sampled at one common reference size.
    internal const double Pitch = 272.5;
    private sealed record Letter(int Degrees, (int X, int Y)[] Strokes, (int X, int Y)[] Gaps);
    private static readonly Letter[] Directions =
    [
        new(0, [(-7,-9),(-7,-5),(-7,0),(-7,5),(-7,9),(7,-10),(7,-6),(7,-2),(7,2),(7,7),(7,10),(-6,-9),(-4,-6),(-2,-3),(0,0),(2,3),(4,6),(6,9)],
            [(-2,-9),(3,-8),(3,-4),(-3,4),(2,8),(-3,8),(0,-7),(0,7),(-12,0),(12,0)]),
        new(90, [(-6,-10),(-6,-6),(-6,-2),(-6,2),(-6,6),(-6,10),(-2,-11),(2,-11),(6,-11),(7,-9),(-3,0),(0,0),(3,0),(3,3),(-2,11),(2,11),(6,11),(7,9)],
            [(0,-6),(5,-5),(0,5),(6,6),(-2,-5),(-1,7),(-11,0),(8,0),(10,-5),(11,6)]),
        new(180, [(-4,-10),(0,-11),(4,-10),(6,-9),(-7,-8),(-8,-5),(-7,-3),(-4,-2),(-1,0),(2,1),(5,3),(7,4),(7,7),(5,10),(2,11),(-2,11),(-5,10),(-7,7)],
            [(0,-6),(4,-5),(1,6),(-4,5),(0,-4),(-11,0),(10,0),(-8,2),(8,-3),(11,-7)]),
        new(270, [(-12,-10),(-11,-6),(-10,-2),(-9,2),(-8,6),(-7,10),(-4,6),(-3,2),(-2,-2),(-1,-6),(0,-10),(1,-6),(2,-2),(3,2),(4,6),(5,10),(8,6),(9,2),(10,-2),(11,-6),(12,-10)],
            [(-6,-7),(-5,-3),(5,-7),(6,-3),(0,6),(0,10),(-13,7),(13,7),(16,0),(-16,0)])
    ];

    internal static double Wrap(double degrees) => (degrees % 360 + 540) % 360 - 180;
    internal static double Bearing(NormalizedPoint from, NormalizedPoint to) =>
        Math.Atan2(to.X - from.X, (from.Y - to.Y) * .5625) * 180 / Math.PI;

    internal static double? Heading(PixelFrame frame)
    {
        if (!ExpeditionHud.Visible(frame)) return null;
        var orientation = ReadLetters(frame, false, out var conflict);
        return orientation.HasValue || conflict || frame.Height > 960 ? orientation :
            ReadLetters(frame, true, out _);
    }

    private static double? ReadLetters(PixelFrame frame, bool faint, out bool conflict)
    {
        conflict = false;
        // Smaller displays average a light 1px serif into its darker
        // background. Keep the same positive AND negative stroke geometry.
        bool small = frame.Height < 1440;
        int red = faint ? 117 : small ? 124 : 151, green = faint ? 138 : small ? 142 : 168,
            blue = faint ? 169 : small ? 167 : 198;
        int tint = faint ? 0 : small ? 3 : 5, cool = faint ? 13 : small ? 15 : 18;
        const int w = 578, h = 42, left = 991, top = 134;
        Span<byte> mask = stackalloc byte[w * h];
        mask.Clear();
        var pixels = frame.Bgra.Span;
        Span<int> columns = stackalloc int[w];
        for (int x = 0; x < w; x++) columns[x] = (int)((left + x + .5) * frame.Width / 2560) * 4;
        for (int y = 1; y < h - 1; y++)
        {
            var row = (int)((top + y + .5) * frame.Height / 1440) * frame.Stride;
            for (int x = 1; x < w - 1; x++)
            {
                int p = row + columns[x];
                int r = pixels[p + 2], g = pixels[p + 1], b = pixels[p];
                if (r < red || r > 229 || g < green || b < blue ||
                    g - r < tint || g - r > 29 || b - g < cool || b - g > 69) continue;
                for (int yy = y - 1; yy <= y + 1; yy++)
                {
                    int i = yy * w + x;
                    mask[i - 1] = mask[i] = mask[i + 1] = 1;
                }
            }
        }
        double? estimate = null;
        var highest = 0d;
        int allowance = faint ? 2 : 1;
        foreach (var letter in Directions)
        for (int y = 152 - top; y <= 160 - top; y++)
        for (int x = 24; x < w - 24; x++)
        {
            var i = y * w + x;
            var misses = 0;
            foreach (var dot in letter.Strokes)
                if (mask[i + dot.X + w * dot.Y] == 0 && ++misses > allowance) break;
            if (misses > allowance) continue;
            var gaps = 0;
            foreach (var dot in letter.Gaps) gaps += mask[i + dot.X + w * dot.Y];
            var score = 1 - (double)misses / letter.Strokes.Length - .09 * gaps;
            if (score < (faint ? .84 : .90)) continue;
            var yaw = (letter.Degrees + (1280 - x - left) * 90 / Pitch + 360) % 360;
            if (estimate is { } prior && Math.Abs(Wrap(yaw - prior)) > 2.8)
            { conflict = true; return null; }
            if (score > highest) { estimate = yaw; highest = score; }
        }
        return estimate;
    }
}
