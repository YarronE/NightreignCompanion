namespace NightreignCompanion.Vision;

// The six square frames sit above the empty inspection area. Require four
// narrow light edges, never a gem color or a bright interior as the cursor.
internal static class RelicSlotCursor
{
    internal static int Locate(PixelFrame frame)
    {
        if (frame.Width < 960 || frame.Height < 540 || frame.Stride < frame.Width * 4 ||
            (long)frame.Stride * frame.Height > frame.Bgra.Length) return 0;
        int match = 0;
        for (int index = 0; index < 6; index++)
        {
            var x = .0832 + .05315 * index;
            var a = Edge(frame, true, .2647, x - .018, x + .018);
            if (a < .42) continue;
            var b = Edge(frame, true, .3495, x - .018, x + .018);
            if (b < .42) continue;
            var c = Edge(frame, false, x - .0238, .274, .340);
            var d = Edge(frame, false, x + .0238, .274, .340);
            if (Math.Min(c,d) < .42 || (a + b + c + d) / 4 < .55) continue;
            if (match != 0) return 0;
            match = index + 1;
        }
        return match;
    }

    private static double Edge(PixelFrame f, bool horizontal, double center, double start, double end)
    {
        int side = horizontal ? f.Width : f.Height, cross = horizontal ? f.Height : f.Width;
        int begin = (int)(side * start), finish = (int)(side * end);
        int best = 0;
        var p = f.Bgra.Span;
        for (int i = (int)(cross * (center - .003)); i <= cross * (center + .003); i++)
        {
            int hits = 0;
            for (int j = begin; j < finish; j++)
            {
                int k = horizontal ? i * f.Stride + j * 4 : j * f.Stride + i * 4;
                if (p[k] >= 120 && p[k + 1] >= 109 && p[k + 2] >= 99) hits++;
            }
            best = Math.Max(best, hits);
        }
        return (double)best / (finish - begin);
    }
}
