using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal static class InventoryCursor
{
    // There are three weapon columns and two rows on the normal equipment page.
    // Only a distinct bright frame on all four edges identifies a physical cell.
    internal static string? Locate(PixelFrame frame, bool consumable = false)
    {
        if (frame.Height < 720 || Math.Abs((double)frame.Width / frame.Height - 16d / 9) > .03) return null;
        double Edge(int left, int top, bool vertical)
        {
            var brightest = 0d;
            for (var offset = -4; offset <= 4; offset++)
            {
                var sum = 0d;
                for (int n = 0; n < 32; n++)
                {
                    int x = (int)((left + (vertical ? offset : n * 2) + .5) * frame.Width / 1920);
                    int y = (int)((top + (vertical ? n * 2 : offset) + .5) * frame.Height / 1080);
                    int i = y * frame.Stride + x * 4;
                    var bytes = frame.Bgra.Span;
                    sum += (bytes[i] + bytes[i + 1] + bytes[i + 2]) / 3d;
                }
                brightest = Math.Max(brightest, sum / 32);
            }
            return brightest;
        }
        var scores = new double[10];
        var brightEdges = new int[10];
        for (int i = 0; i < scores.Length; i++)
        {
            var left = 105 + (i < 6 ? i % 3 : i - 6) * 105;
            var top = i < 6 ? 263 + i / 3 * 118 : 617;
            var edges = new[] { Edge(left, top + 20, true), Edge(left + 92, top + 20, true),
                Edge(left + 15, top, false), Edge(left + 15, top + 104, false) };
            scores[i] = edges.Min();
            brightEdges[i] = edges.Count(e => e >= 120);
        }
        int slot = Array.IndexOf(scores, scores.Max());
        // The border pulses at 1440p. Its dim phase still has two bright
        // edges and a much larger margin over the next cell.
        var gap = scores[slot] - scores.OrderDescending().Skip(1).First();
        var pulse = brightEdges[slot] >= 2 && scores[slot] >= 90 && gap >= 28;
        if (consumable != (slot >= 6) || !pulse && (scores[slot] < 102 || gap < 16)) return null;
        return consumable ? "item-" + (slot - 6) : "list-" + slot;
    }

    internal static bool Empty(ObservedWeapon w) =>
        w.WeaponFamily == "fist_unarmed" || ItemCatalog.Normalize(w.DisplayName).Trim('|', '丨', ':', '：') == "徒手";
}
