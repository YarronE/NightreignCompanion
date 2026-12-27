using System.Buffers;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

// A gaol is a textured neutral stone disk with a pale annular rim. The disk's
// diameter changes separately from the map zoom. No game bitmap is bundled.
internal static class EvergaolDetector
{
    internal static List<NormalizedPoint> Locate(PixelFrame frame)
    {
        var result = new List<NormalizedPoint>();
        if (frame.Height is < 720 or > 4320 || Math.Abs((double)frame.Width / frame.Height - 16d / 9) > .03 ||
            frame.Stride < frame.Width * 4 || frame.Bgra.Length < (long)frame.Height * frame.Stride) return result;
        var panel = MapViewLandmarks.Panel;
        int left = (int)(panel.X * frame.Width), top = (int)(panel.Y * frame.Height);
        int width = (int)(panel.Width * frame.Width), height = (int)(panel.Height * frame.Height);
        int minimum = Math.Max(10, (int)(frame.Height * .014)), maximum = (int)(frame.Height * .057);
        var mask = ArrayPool<byte>.Shared.Rent(width * height);
        // Connected regions larger than the largest symbol cannot be candidates.
        // A bounded queue also keeps this cheap on a completely grey screen.
        var queue = ArrayPool<int>.Shared.Rent(maximum * maximum + 1);
        try
        {
            var data = frame.Bgra.Span;
            for (int row = 0; row < height; row++)
            {
                int start = (row + top) * frame.Stride + left * 4;
                for (int col = 0; col < width; col++)
                {
                    int p = start + col * 4, g = data[p + 1];
                    mask[row * width + col] = g is >= 6 and < 137 &&
                        Math.Abs(data[p] - g) <= 4 && Math.Abs(data[p+2] - g) <= 4 && Math.Abs(data[p] - data[p+2]) <= 4 ? (byte)1 : (byte)0;
                }
            }
            for (int offset = 0; offset < width * height; offset++)
            {
                if (mask[offset] == 0) continue;
                int count = 1, lo = offset % width, hi = lo, first = offset / width, last = first;
                queue[0] = offset;
                mask[offset] = 0;
                void Push(int index)
                {
                    if (mask[index] == 0 || count >= queue.Length) return;
                    queue[count++] = index;
                    mask[index] = 0;
                }
                for (int i = 0; i < count; i++)
                {
                    int pos = queue[i], x = pos % width, y = pos / width;
                    lo = Math.Min(lo, x); hi = Math.Max(hi, x); last = Math.Max(last, y);
                    if (x > 0) Push(pos - 1);
                    if (x + 1 < width) Push(pos + 1);
                    if (y > 0) Push(pos - width);
                    if (y + 1 < height) Push(pos + width);
                }
                int w = hi - lo + 1, h = last - first + 1;
                if (w < minimum || w > maximum || h < minimum || h > maximum ||
                    count < .68 * w*h || count > .88 * w*h || Math.Abs(w - h) > Math.Max(3, .08 * w) ||
                    lo < 5 || first < 5 || hi >= width - 5 || last >= height - 5) continue;
                double cx = left + (lo + hi)*.5, cy = top + (first + last)*.5;
                int inside = 0, corners = 0, sum = 0, squares = 0;
                for (int i = 0; i < count; i++)
                {
                    int x = left + queue[i] % width, y = top + queue[i] / width;
                    double dx = 2 * (x - cx) / w, dy = 2 * (y - cy) / h;
                    if (dx*dx + dy*dy > 1.12) corners++;
                    if (dx*dx + dy*dy >= .78) continue;
                    int g = data[y * frame.Stride + 4*x + 1];
                    inside++; sum += g; squares += g*g;
                }
                if (inside < .55 * w*h || corners > .036 * count) continue;
                double mean = (double)sum / inside, variance = (double)squares / inside - mean*mean;
                // Downsampling blends the thin rim and reduces stone contrast.
                // Only accept a fainter edge on a small, particularly round
                // component with a dense, textured core and no dark corners.
                bool compact = frame.Height < 1440 && w <= 25 && h <= 25 && Math.Abs(w - h) <= 1 && corners <= .018 * count &&
                    count >= .71 * w*h && count <= .85 * w*h && mean is >= 60 and <= 82;
                if (mean is < 53 or > 91 || variance < (compact && w <= 16 ? 95 : 115) || variance > 1600) continue;
                int rim = 0;
                for (int i = 0; i < 16; i++)
                {
                    double angle = Math.PI * i / 8;
                    for (int d = 0; d <= 3; d++)
                    {
                        int x = (int)Math.Round(cx + Math.Cos(angle) * (w*.5 + d));
                        int y = (int)Math.Round(cy + Math.Sin(angle) * (h*.5 + d));
                        if (data[y * frame.Stride + 4*x + 1] >= (compact ? 115 : 127)) { rim++; break; }
                    }
                }
                bool round = count <= .86 * w*h && Math.Abs(w - h) <= Math.Max(2, .08 * w);
                // A single blended pixel at one end of a small disk may
                // skew the bounding box. Require a nearly complete rim.
                bool aliased = frame.Height < 1080 && w <= 23 && h <= 23 && corners <= .018 * count &&
                    mean is >= 60 and <= 82 && rim >= 14;
                if (round && rim >= (compact ? 10 : 12) || aliased) result.Add(new(cx / frame.Width, cy / frame.Height));
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(mask);
            ArrayPool<int>.Shared.Return(queue);
        }
        return result;
    }
}
