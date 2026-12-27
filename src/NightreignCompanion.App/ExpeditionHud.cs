using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

// The three bar caps and the rune emblem are independent of inventory text.
// Samples are normalized to the same 16:9 layout as the calibrated map.
internal static class ExpeditionHud
{
    internal static readonly NormalizedRect Level = new(.046, .041, .017, .027);
    internal static readonly NormalizedRect Flasks = new(.107, .086, .019, .032);
    internal static readonly NormalizedRect Wallet = new(.914, .048, .056, .026);

    internal static bool Visible(PixelFrame frame)
    {
        if (frame.Height < 720 || Math.Abs((double)frame.Width / frame.Height - 16d / 9) > .025) return false;
        int X(int x) => (int)Math.Round(x * frame.Width / 2560d);
        int Y(int y) => (int)Math.Round(y * frame.Height / 1440d);
        var pixels = frame.Bgra.Span;
        int caps = 0;
        for (int row = 59; row <= 107; row += 24)
        {
            int count = 0;
            for (int y = Y(row - 3); y <= Y(row + 3); y++)
            for (int x = X(220); x <= X(224); x++)
            {
                var p = y * frame.Stride + 4 * x;
                if (pixels[p] > 155 && pixels[p + 1] > 172 && pixels[p + 2] > 180) count++;
            }
            if (count >= 2) caps++;
        }
        if (caps < 2) return false;
        int bright = 0, dark = 0, total = 0;
        for (int y = Y(70); y < Y(106); y++)
        for (int x = X(2237); x < X(2276); x++)
        {
            int p = y * frame.Stride + 4 * x;
            if (pixels[p + 2] > 145 && pixels[p + 1] > 148 && pixels[p] > 151) bright++;
            if (pixels[p + 2] < 80 && pixels[p + 1] < 94) dark++;
            total++;
        }
        // At 720p the 1px edges of the rune emblem blend into the pane.
        return bright > (frame.Height < 810 ? .08 : .09) * total && bright < .32 * total && dark > .35 * total;
    }

    internal static OcrDocument Read(PixelFrame frame, OcrDocument doc, ItemCatalog catalog, CancellationToken ct)
    {
        if (frame.Target != doc.Target || frame.Revision != doc.FrameRevision || frame.CapturedAt != doc.CapturedAt ||
            !Visible(frame)) return doc;
        var lines = doc.Lines;
        foreach (var region in new[] { Level, Flasks })
        {
            ct.ThrowIfCancellationRequested();
            if (lines.Any(l => region.Contains(l.Bounds.Center) && ItemCatalog.Normalize(l.Text) is { Length: 1 or 2 } s && s.All(char.IsAsciiDigit))) continue;
            // On a bright background the lower part of the level medallion
            // can enter the digit crop. Retry around the actual baseline.
            var tight = region == Level
                ? new NormalizedRect(124d / 2560, 57d / 1440, 32d / 2560, 32d / 1440)
                : new NormalizedRect(283d / 2560, 131d / 1440, 32d / 2560, 32d / 1440);
            var result = WeaponTextReader.TryRead(frame, region, catalog, digits: true) ??
                WeaponTextReader.TryRead(frame, tight, catalog, digits: true);
            if (result != null) lines = lines.Add(result);
        }
        ct.ThrowIfCancellationRequested();
        if (WalletBounds(frame) is { } regionInfo &&
            WeaponTextReader.TryRead(frame, regionInfo.Region, catalog, wallet: true) is { } amount &&
            CompleteWallet(regionInfo.Width, amount.Text.Length))
            lines = lines.Add(amount);
        return doc with { Lines = lines };
    }

    // The 1440p HUD uses a 15-pixel digit pitch. A narrow leading one reduces
    // the ink width (11,302 spans 72 px). Keep adjacent digit counts disjoint.
    internal static bool CompleteWallet(double width, int digits) =>
        digits is >= 1 and <= 7 && Math.Abs(width - 15 * digits) <= 5;

    // The number is right aligned. A missing end, an overlapping glyph or a
    // truncated leading digit invalidates the whole amount. No O/0 substitutions.
    private static (NormalizedRect Region, double Width)? WalletBounds(PixelFrame frame)
    {
        int X(int x) => (int)Math.Round(x * frame.Width / 2560d);
        int Y(int y) => (int)Math.Round(y * frame.Height / 1440d);
        var pixels = frame.Bgra.Span;
        int left = frame.Width, right = -1, top = frame.Height, bottom = -1;
        for (int y = Y(70); y < Y(106); y++)
        for (int x = X(2344); x < X(2482); x++)
        {
            int p = y * frame.Stride + 4 * x;
            if (pixels[p + 2] < 155 || pixels[p + 1] < 146 || pixels[p] < 134 || Math.Abs(pixels[p + 2] - pixels[p + 1]) > 30) continue;
            left = Math.Min(x, left); right = Math.Max(x, right);
            top = Math.Min(y, top); bottom = Math.Max(y, bottom);
        }
        if (left < X(2357) || right < X(2468) || right > X(2477) || top < Y(74) || bottom > Y(101) ||
            bottom - top < Y(14)) return null;
        int start = left - X(7), width = X(2482) - start;
        return (new((double)start / frame.Width, 72d / 1440, (double)width / frame.Width, 32d / 1440),
            (right - left + 1) * 2560d / frame.Width);
    }
}

// Community reference for an ordinary expedition, not the price in a shop.
// Source and version assumptions are recorded in docs/BUILD-GUIDE.md.
internal static class RuneBudget
{
    private static readonly int[] Cost = [3698, 7922, 12348, 16978, 21818, 26869, 32137, 37624, 43335, 49271, 55439, 61840, 68479, 75358];
    internal static int? ToNext(int? level) => level is >= 1 and <= 14 ? Cost[level.Value - 1] : null;
    internal static (int Level, int Remaining)? Affordable(int? level, int? runes)
    {
        if (level is not (>= 1 and <= 14) || runes is not >= 0) return null;
        int current = level.Value, remaining = runes.Value;
        while (ToNext(current) is { } cost && remaining >= cost)
        {
            remaining -= cost;
            current++;
        }
        return current > level ? (current, remaining) : null;
    }
    internal static int? EstimateGap(int? level, int? runes) =>
        runes >= 0 && ToNext(level) is { } need ? Math.Max(0, need - runes.Value) : null;
}
