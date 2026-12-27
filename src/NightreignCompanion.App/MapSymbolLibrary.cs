using System.IO;
using System.Buffers;
using System.Numerics;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using System.Text.Json;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

// A local label is sampled on an even grid. Source images and local training
// signatures never enter the distribution. The detector is translation invariant.
internal sealed class MapSymbolLibrary
{
    private const int Side = 17, Count = Side * Side;
    internal sealed record Patch(string Name, string Tag, double Width, double Height, byte[] Samples, int SourceHeight = 0);
    private sealed record Filter(int[] Offsets, int[] Gates, byte[] Expected, double Sum, double Energy);
    private readonly Patch[] _patches;
    private static string Filename => Path.Combine(RepositoryPaths.FindRoot(), "local", "settings", "route-symbols.json");
    internal MapSymbolLibrary(Patch[] patches) => _patches = patches;
    internal int CountLabels => _patches.Length;
    internal bool Has(PoiKind kind) => _patches.Any(p => p.Name == kind.ToString());
    internal static MapSymbolLibrary Load()
    {
        try
        {
            if (File.Exists(Filename) && new FileInfo(Filename).Length <= 98000 &&
                JsonSerializer.Deserialize<Patch[]>(File.ReadAllText(Filename)) is { Length: <= 80 } patches
                && patches.All(Valid)) return new(patches);
        }
        catch (Exception e) when (e is IOException or ArgumentException or UnauthorizedAccessException or JsonException) { }
        return new([]);
    }
    private static bool Valid(Patch p) => p is { SourceHeight: >= 0 and <= 16384, Width: >= .007 and <= .1, Height: >= .007 and <= .1, Samples.Length: Count, Tag: not null }
        && (p.Name == "Nightlord" && BuildGuide.Lords.ContainsKey(p.Tag)
         || p.Name == "Affinity" && p.Tag.Length is > 0 and < 5
         || Enum.TryParse<PoiKind>(p.Name, out var kind) && Enum.IsDefined(kind) && p.Tag.Length < 5);

    internal MapSymbolLibrary Learn(PixelFrame frame, NormalizedRect bounds, string label, string tag)
    {
        var center = bounds.Center;
        var patch = new Patch(label, tag, bounds.Width * frame.Width / frame.Height, bounds.Height, new byte[Count], frame.Height);
        if (!Valid(patch) || !MapViewLandmarks.Panel.Contains(center) || bounds.X < 0 || bounds.Y < 0 ||
            bounds.X + bounds.Width > 1 || bounds.Y + bounds.Height > 1) throw new ArgumentException("请紧贴单个地图图标框选。");
        int start = (int)Math.Round(center.Y * frame.Height) * frame.Stride + (int)Math.Round(center.X * frame.Width) * 4;
        var data = frame.Bgra.Span;
        var offsets = Offsets(patch, frame, 1);
        for (int j = 0; j < Count; j++) patch.Samples[j] = data[start + offsets[j] + 1];
        if (patch.Samples.Max() - patch.Samples.Min() < 65) throw new ArgumentException("图标明暗对比不足，请等地图完全显示。");
        var next = _patches.Where(p => p.Name != label || p.Tag != tag || p.SourceHeight != frame.Height).Append(patch).ToArray();
        if (next.Length > 80) throw new ArgumentException("本机图标配置已满。");
        Directory.CreateDirectory(Path.GetDirectoryName(Filename)!);
        File.WriteAllText(Filename + ".tmp", JsonSerializer.Serialize(next));
        File.Move(Filename + ".tmp", Filename, true);
        return new(next);
    }

    private static int[] Offsets(Patch patch, PixelFrame frame, double zoom)
    {
        var offsets = new int[Count];
        for (int j = 0; j < Count; j++)
        {
            var x = (int)Math.Round((j % Side - 8) * patch.Width * frame.Height * zoom / 16);
            var y = (int)Math.Round((j / Side - 8) * patch.Height * frame.Height * zoom / 16);
            offsets[j] = y * frame.Stride + x * 4;
        }
        return offsets;
    }
    private static Filter Prepare(Patch patch, PixelFrame frame, double zoom)
    {
        var offsets = Offsets(patch, frame, zoom);
        var gray = patch.Samples;
        double mean = gray.Average(v => (double)v);
        // Spaced high-contrast gates reject most background before correlation.
        var slots = Enumerable.Range(0, Count).OrderBy(i => gray[i]).ToList();
        var gates = new List<int>();
        for (int k = 0; k < 12 && slots.Count > 0; k++)
        {
            int g = k % 2 == 0 ? slots[0] : slots[^1];
            gates.Add(g);
            slots.RemoveAll(i => Math.Abs(i % Side - g % Side) < 3 && Math.Abs(i / Side - g / Side) < 3);
        }
        return new(offsets, gates.ToArray(), gray, mean * Count, gray.Sum(v => (v - mean) * (v - mean)));
    }
    private static double Score(ReadOnlySpan<byte> pixels, int start, Filter filter)
    {
        int total = 0, squares = 0, product = 0;
        for (int i = 0; i < Count; i++)
        {
            int v = pixels[start + filter.Offsets[i]];
            total += v;
            squares += v * v;
            product += v * filter.Expected[i];
        }
        double energy = squares - (double)total * total / Count;
        if (energy < 120 * Count || filter.Energy < 120 * Count || Math.Abs(total - filter.Sum) > 48 * Count) return 0;
        return (product - total * filter.Sum / Count) / Math.Sqrt(energy * filter.Energy);
    }

    private IEnumerable<Patch> At(int height) => _patches.GroupBy(p => (p.Name, p.Tag))
        .Select(g => g.MinBy(p => Math.Abs(p.SourceHeight - height))!);

    internal string IdentifyBoss(PixelFrame frame)
    {
        // The portrait stays fixed in the lower left of the map panel. A different
        // border tint is not evidence for a different Nightlord.
        if (frame.Height < 540 || Math.Abs(frame.Width / (double)frame.Height - 16d / 9) > .03) return "";
        var cx = (int)Math.Round(.6105 * frame.Width);
        var cy = (int)Math.Round(.775 * frame.Height);
        double best = .78, second = 0;
        string boss = "";
        foreach (var patch in At(frame.Height).Where(p => p.Name == "Nightlord"))
        {
            var prepared = Prepare(patch, frame, 1);
            double score = 0;
            for (int y = cy - 6; y <= cy + 6; y++)
                for (int x = cx - 6; x <= cx + 6; x++)
                    score = Math.Max(score, Score(frame.Bgra.Span, y * frame.Stride + x * 4 + 1, prepared));
            if (score <= best) second = Math.Max(second, score);
            else { second = boss.Length > 0 ? best : second; best = score; boss = patch.Tag; }
        }
        return best - second >= .06 ? boss : "";
    }

    // A badge is considerably smaller than a landmark. Test only the lower
    // right of a verified landmark, at both pixel roundings. A softer match
    // also needs a second, independent colour signal from the painted glyph.
    private static bool BadgeColour(PixelFrame frame, int x, int y, int radius, string tag)
    {
        if (tag is not ("火" or "中毒") || radius < 3) return false;
        var pixels = frame.Bgra.Span;
        int positive = 0;
        for (int j = y - radius; j <= y + radius; j++)
        for (int i = x - radius; i <= x + radius; i++)
        {
            var k = frame.Stride * j + 4 * i;
            int r = pixels[k + 2], g = pixels[k + 1], b = pixels[k];
            if (tag == "中毒" ? g - r > 12 && g - b > 9 : r - g > 37 && r - b > 55) positive++;
        }
        int side = 2 * radius + 1;
        return positive > side * side * .21;
    }

    private static string Badge(PixelFrame frame, NormalizedPoint site, double zoom,
        (Patch Patch, double Scale, Filter Filter)[] badges)
    {
        var centerX = (int)Math.Round(frame.Width * site.X);
        var centerY = (int)Math.Round(frame.Height * site.Y);
        int Px(double n) => (int)Math.Round(n * zoom * frame.Height);
        var best = 0d;
        var rival = 0d;
        string tag = "";
        foreach (var (patch, scale, filter) in badges)
        {
            var dx = (int)Math.Ceiling(patch.Width * scale * frame.Height / 2) + 1;
            var dy = (int)Math.Ceiling(patch.Height * scale * frame.Height / 2) + 1;
            var radius = (int)(Math.Min(dx - 1, dy - 1) * .8);
            var left = Math.Max(dx, centerX + Px(.004));
            var right = Math.Min(frame.Width - dx, centerX + Px(.023));
            var top = Math.Max(dy, centerY);
            var bottom = Math.Min(frame.Height - dy, centerY + Px(.019));
            for (int y = top; y <= bottom; y++)
            for (int x = left; x <= right; x++)
            {
                var score = Score(frame.Bgra.Span, y * frame.Stride + x * 4 + 1, filter);
                if (score < .63 || score < .70 && !BadgeColour(frame, x, y, radius, patch.Tag)) continue;
                if (score <= best)
                {
                    if (tag != patch.Tag) rival = Math.Max(rival, score);
                    continue;
                }
                if (tag != patch.Tag) rival = best;
                tag = patch.Tag;
                best = score;
            }
        }
        return best - rival >= .055 ? tag : "";
    }

    // Test the same independent edge pairs as the scalar code before correlation.
    // A bit per candidate, left to right. A short row tail uses the same scalar gate.
    internal static uint EdgeMask(ReadOnlySpan<byte> pixels, ReadOnlySpan<byte> green, int start, int count, int a, int b, int c, int d)
    {
        if (Avx2.IsSupported && !green.IsEmpty && count == 32)
        {
            var dark = Vector256.Create(green.Slice((start + a) / 4, 32));
            var edge = Avx2.SubtractSaturate(Vector256.Create(green.Slice((start + b) / 4, 32)), dark);
            var other = Avx2.SubtractSaturate(Vector256.Create(green.Slice((start + d) / 4, 32)),
                Vector256.Create(green.Slice((start + c) / 4, 32)));
            var accepted = Vector256.GreaterThanOrEqual(edge, Vector256.Create((byte)50)) |
                Vector256.GreaterThanOrEqual(other, Vector256.Create((byte)78)) |
                (Vector256.GreaterThanOrEqual(edge, Vector256.Create((byte)23)) &
                 Vector256.LessThanOrEqual(dark, Vector256.Create((byte)110)));
            return Vector256.ExtractMostSignificantBits(accepted);
        }
        uint result = 0;
        for (int i = 0; i < count; i++)
        {
            var offset = start + i * 4 + 1;
            var dark = pixels[offset + a];
            var edge = pixels[offset + b] - dark;
            var other = pixels[offset + d] - pixels[offset + c];
            if (edge >= 50 || other >= 78 || edge >= 23 && dark <= 110) result |= 1u << i;
        }
        return result;
    }

    internal IReadOnlyList<JourneyPoi> Scan(PixelFrame frame, double zoom)
    {
        if (_patches.Length == 0 || frame.Height < 540 || !double.IsFinite(zoom) || zoom is < .4 or > 4) return [];
        if (!Avx2.IsSupported || frame.Stride % 4 != 0) return ScanIcons(frame, zoom, default);
        // All icon templates use the same green samples. Read the channel once
        // per rescan, so a vector covers 32 candidate centres, not 8 BGRA pixels.
        var pixels = frame.Bgra.Span;
        int count = pixels.Length / 4;
        var green = ArrayPool<byte>.Shared.Rent(count);
        try
        {
            for (int j = 0; j < count; j++) green[j] = pixels[j * 4 + 1];
            return ScanIcons(frame, zoom, green.AsSpan(0, count));
        }
        finally { ArrayPool<byte>.Shared.Return(green, clearArray: true); }
    }

    private IReadOnlyList<JourneyPoi> ScanIcons(PixelFrame frame, double zoom, ReadOnlySpan<byte> green)
    {
        var hits = new List<(Patch Patch, NormalizedPoint Point, double Score)>();
        var sizes = zoom > 1.2 ? new[] { zoom, zoom * 1.037, zoom * .965 } : new[] { zoom, zoom * .965 };
        var badges = At(frame.Height).Where(p => p.Name == "Affinity")
            .SelectMany(p => sizes.Select(z => (p, z, Prepare(p, frame, z)))).ToArray();
        // Transparencies and lighting may obscure a whole family in the
        // nearest template. Only try another local scale if it had no hits.
        foreach (var patch in _patches.Where(p => p.Name is not ("Nightlord" or "Affinity"))
            .OrderBy(p => Math.Abs(p.SourceHeight - frame.Height)))
        {
            if (hits.Any(h => h.Patch.Name == patch.Name && h.Patch.Tag == patch.Tag)) continue;
            var matches = new List<(NormalizedPoint Point, double Score)>();
            foreach (var size in sizes)
            {
                var filter = Prepare(patch, frame, size);
                var dx = (int)Math.Ceiling(patch.Width * size * frame.Height / 2) + 1;
                var dy = (int)Math.Ceiling(patch.Height * size * frame.Height / 2) + 1;
                var minX = Math.Max(dx, (int)(frame.Width * .57));
                var minY = Math.Max(dy, (int)(frame.Height * .16));
                var maxX = Math.Min(frame.Width - dx, (int)(frame.Width * .95));
                var maxY = Math.Min(frame.Height - dy, (int)(frame.Height * .845));
                var pixels = frame.Bgra.Span;
                var offsets = filter.Offsets;
                var gate = filter.Gates;
                var first = offsets[gate[0]];
                var second = offsets[gate[1]];
                var third = offsets[gate[2]];
                var fourth = offsets[gate[3]];
                int limit = 0;
                for (var y = minY; y < maxY && limit < 24000; y++)
                    for (var left = minX; left < maxX && limit < 24000; left += 32)
                    {
                        var block = y * frame.Stride + left * 4;
                        uint mask = EdgeMask(pixels, green, block, Math.Min(32, maxX-left), first, second, third, fourth);
                        while (mask != 0)
                        {
                            // Process survivors in original raster order, including the per-template cap.
                            int x = left + BitOperations.TrailingZeroCount(mask);
                            mask &= mask - 1;
                            int start = y * frame.Stride + x * 4 + 1;
                            int ok = 0, strong = 0, total = 0;
                            for (int i = 0; i + 1 < gate.Length; i += 2)
                            {
                                var contrast = pixels[start + offsets[gate[i + 1]]] - pixels[start + offsets[gate[i]]];
                                if (contrast > 40) ok++;
                                if (contrast > 115) strong++;
                                total += contrast;
                            }
                            if (ok < 4 && (strong < 2 || total < 350)) continue;
                            if (++limit >= 24000) break;
                            double score = Score(pixels, start, filter);
                            if (score < (patch.Name == "Castle" ? .80 : .65)) continue;
                            var point = new NormalizedPoint(x / (double)frame.Width, y / (double)frame.Height);
                            int ix = 0;
                            while (ix < matches.Count && LiveJourney.Distance(matches[ix].Point, point) >= .008 * size) ix++;
                            if (ix == matches.Count) matches.Add((point, score));
                            else if (score > matches[ix].Score) matches[ix] = (point, score);
                        }
                    }
                if (matches.Count > 0) break;
            }
            if (matches.Count <= 16) hits.AddRange(matches.Select(m => (patch, m.Point, m.Score)));
        }
        var result = new List<JourneyPoi>();
        foreach (var hit in hits.OrderByDescending(h => h.Score))
        {
            if (result.Any(p => LiveJourney.Distance(p.Position, hit.Point) < .008 * zoom)) continue;
            var kind = Enum.Parse<PoiKind>(hit.Patch.Name);
            var tag = kind is PoiKind.Camp or PoiKind.Ruins or PoiKind.Fort or PoiKind.GreatChurch
                ? Badge(frame, hit.Point, zoom, badges) : "";
            if (tag.Length == 0) tag = hit.Patch.Tag;
            result.Add(new(kind, hit.Point, tag));
        }
        return result;
    }
}
