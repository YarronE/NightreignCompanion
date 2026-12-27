using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

// Separate from a build's "key weapon". Check the physical item cells, not
// merchant names, loot previews, ground prompts or the shape of a map icon.
internal static class StoneswordKey
{
    internal const string Name = "石剑钥匙";
    internal static readonly NormalizedRect Notice = new(2210d / 2560, 1206d / 1440, 173d / 2560, 45d / 1440);
    internal static bool PickupIcon(PixelFrame frame) => Fits(frame) && Shape(frame, 2393, 1195, .51);
    private static bool Fits(PixelFrame frame) =>
        frame.Height >= 720 && Math.Abs((double)frame.Width / frame.Height - 16d / 9) < .025;

    internal static bool PickupText(OcrDocument document)
    {
        var label = string.Concat(document.Lines.Where(l => Notice.Contains(l.Bounds.Center))
            .OrderBy(l => l.Bounds.X).Select(l => ItemCatalog.Normalize(l.Text)));
        return label is Name or Name + "×1" or Name + "x1" or Name + "X1";
    }

    internal static string? Evidence(PixelFrame frame, VisionUpdate update, OcrDocument doc)
    {
        if (!Fits(frame) || update.RawScene != update.StableScene) return null;
        if (update.RawScene == VisionScene.Inventory)
        {
            if (InventoryCursor.Locate(frame) == null && InventoryCursor.Locate(frame, true) == null) return null;
            for (var i = 0; i < 4; i++)
                if (Shape(frame, 140 + i * 140, 823, 1)) return "item-" + i;
            return ""; // Full inventory inspected, no matching icon.
        }
        if (update.RawScene is not (VisionScene.Map or VisionScene.Gameplay or VisionScene.Unknown) ||
            !ExpeditionHud.Visible(frame)) return null;
        if (PickupIcon(frame) && PickupText(doc)) return "pickup";
        return Shape(frame, 217, 1130, 1, dim: true) ? "hotbar" : null;
    }

    // The long diagonal blade, crossguard and empty strips on both sides
    // must match together. No copied icon or screen pixels are distributed.
    internal static bool Shape(PixelFrame frame, int left, int top, double size, bool dim = false)
    {
        bool Stone(double x, double y)
        {
            var cx = (int)Math.Round((left + x * size) * frame.Width / 2560);
            var cy = (int)Math.Round((top + y * size) * frame.Height / 1440);
            int hits = 0, radius = Math.Max(1, (int)Math.Round(1.2 * size * frame.Height / 1440));
            var pixels = frame.Bgra.Span;
            for (int yy = cy - radius; yy <= cy + radius; yy++)
            for (int xx = cx - radius; xx <= cx + radius; xx++)
            {
                int p = yy * frame.Stride + xx * 4, r = pixels[p + 2], g = pixels[p + 1], b = pixels[p];
                if (g >= (dim ? 29 : 50) && r >= (dim ? 30 : 50) && Math.Abs(r - g) <= 15 &&
                    Math.Min(r, g) - b >= (dim ? 3 : 6)) hits++;
            }
            return hits >= .32 * (2 * radius + 1) * (2 * radius + 1);
        }
        int blade = 0, guard = 0, edges = 0;
        ReadOnlySpan<int> shaft = [23, 30, 39, 48, 57, 66, 75, 85, 95, 105, 113, 119];
        foreach (int y in shaft) if (Stone(94 - y * .46, y)) blade++;
        if (blade < 10) return false;
        ReadOnlySpan<(int X, int Y)> cross = [(51, 52), (56, 53), (60, 57), (75, 61), (79, 65), (83, 67)];
        foreach (var p in cross) if (Stone(p.X, p.Y)) guard++;
        if (guard < 4) return false;
        ReadOnlySpan<int> margins = [36, 47, 77, 88, 99, 110];
        foreach (int y in margins)
        {
            if (Stone(80 - y * .46, y)) edges++;
            if (Stone(108 - y * .46, y)) edges++;
        }
        return edges <= 2;
    }
}
