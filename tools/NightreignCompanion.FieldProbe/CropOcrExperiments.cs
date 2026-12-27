using System.Collections.Immutable;
using System.Diagnostics;
using NightreignCompanion.Vision;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using VisionOcrLine = NightreignCompanion.Vision.OcrLine;

namespace NightreignCompanion.FieldProbe;

internal sealed record CropOcrResult(string Preprocessing, int Scale, int Width, int Height, string Text,
    ImmutableArray<VisionOcrLine> Lines, double ElapsedMilliseconds, string? Fault);

/// <summary>Finite deterministic experiments over one actual immutable frame; no guessed text or template.</summary>
internal static class CropOcrExperiments
{
    internal static async Task<IReadOnlyList<CropOcrResult>> RunAsync(PixelFrame frame, NormalizedRect crop, string languageTag)
    {
        var language = OcrEngine.AvailableRecognizerLanguages.FirstOrDefault(item => item.LanguageTag.Equals(languageTag, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("The exact requested OCR language is not installed.");
        var left = Math.Clamp((int)Math.Floor(crop.X * frame.Width), 0, frame.Width - 1);
        var top = Math.Clamp((int)Math.Floor(crop.Y * frame.Height), 0, frame.Height - 1);
        var right = Math.Clamp((int)Math.Ceiling((crop.X + crop.Width) * frame.Width), left + 1, frame.Width);
        var bottom = Math.Clamp((int)Math.Ceiling((crop.Y + crop.Height) * frame.Height), top + 1, frame.Height);
        var cropWidth = right - left; var cropHeight = bottom - top;
        if ((long)cropWidth * cropHeight > 4_000_000) throw new ArgumentException("Experimental variants require a focused crop of at most 4 million pixels.");
        var original = Extract(frame, left, top, cropWidth, cropHeight);
        var grayscale = Grayscale(original);
        var contrast = ContrastInvert(grayscale);
        var binary = OtsuLightText(grayscale);
        var results = new List<CropOcrResult>();
        foreach (var mode in new[] { "raw-bilinear", "gray-contrast-invert", "otsu-light-text" })
        {
            var pixels = mode switch { "gray-contrast-invert" => GrayPixels(contrast), "otsu-light-text" => GrayPixels(binary), _ => original };
            foreach (var scale in new[] { 1, 2, 3 })
            {
                var width = cropWidth * scale; var height = cropHeight * scale;
                if (width > OcrEngine.MaxImageDimension || height > OcrEngine.MaxImageDimension) continue;
                var watch = Stopwatch.StartNew();
                try
                {
                    var resized = scale == 1 ? pixels : ResizeBilinear(pixels, cropWidth, cropHeight, width, height);
                    using var writer = new DataWriter(); writer.WriteBytes(resized);
                    using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(), BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Premultiplied);
                    var engine = OcrEngine.TryCreateFromLanguage(language) ?? throw new InvalidOperationException("The selected Windows OCR engine could not be initialized.");
                    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                    var result = await engine.RecognizeAsync(bitmap).AsTask(deadline.Token);
                    var lines = result.Lines.Select(line =>
                    {
                        var boxes = line.Words.Select(word => word.BoundingRect).ToArray();
                        var x = boxes.Length == 0 ? 0 : Math.Clamp(boxes.Min(box => box.X), 0, width);
                        var y = boxes.Length == 0 ? 0 : Math.Clamp(boxes.Min(box => box.Y), 0, height);
                        var r = boxes.Length == 0 ? x : Math.Clamp(boxes.Max(box => box.X + box.Width), x, width);
                        var b = boxes.Length == 0 ? y : Math.Clamp(boxes.Max(box => box.Y + box.Height), y, height);
                        return new VisionOcrLine(line.Text, new NormalizedRect((left + x / scale) / frame.Width, (top + y / scale) / frame.Height,
                            (r - x) / scale / frame.Width, (b - y) / scale / frame.Height));
                    }).ToImmutableArray();
                    results.Add(new CropOcrResult(mode, scale, width, height, string.Join(" | ", lines.Select(line => line.Text)), lines, watch.Elapsed.TotalMilliseconds, null));
                }
                catch (Exception ex) { results.Add(new CropOcrResult(mode, scale, width, height, "", [], watch.Elapsed.TotalMilliseconds, ex.ToString())); }
            }
        }
        return results;
    }

    private static byte[] Extract(PixelFrame frame, int left, int top, int width, int height)
    {
        var result = new byte[width * height * 4];
        for (var y = 0; y < height; y++) frame.Bgra.Span.Slice((top + y) * frame.Stride + left * 4, width * 4).CopyTo(result.AsSpan(y * width * 4));
        return result;
    }

    private static byte[] Grayscale(byte[] pixels)
    {
        var gray = new byte[pixels.Length / 4];
        for (var i = 0; i < gray.Length; i++) gray[i] = (byte)((pixels[i * 4 + 2] * 54 + pixels[i * 4 + 1] * 183 + pixels[i * 4] * 19) >> 8);
        return gray;
    }

    private static byte[] GrayPixels(byte[] gray)
    {
        var pixels = new byte[gray.Length * 4];
        for (var i = 0; i < gray.Length; i++) { pixels[i * 4] = gray[i]; pixels[i * 4 + 1] = gray[i]; pixels[i * 4 + 2] = gray[i]; pixels[i * 4 + 3] = 255; }
        return pixels;
    }

    private static byte[] ContrastInvert(byte[] gray)
    {
        var sorted = gray.Order().ToArray();
        var low = sorted[(int)(sorted.Length * .05)]; var high = sorted[Math.Min(sorted.Length - 1, (int)(sorted.Length * .95))];
        return gray.Select(value => high <= low ? (byte)128 : (byte)(255 - Math.Clamp((value - low) * 255 / (high - low), 0, 255))).ToArray();
    }

    private static byte[] OtsuLightText(byte[] gray)
    {
        var histogram = new int[256]; foreach (var value in gray) histogram[value]++;
        double total = gray.Length, sum = 0; for (var i = 0; i < 256; i++) sum += i * histogram[i];
        double backgroundWeight = 0, backgroundSum = 0, bestVariance = -1; var threshold = 0;
        for (var i = 0; i < 256; i++)
        {
            backgroundWeight += histogram[i]; if (backgroundWeight == 0) continue;
            var foregroundWeight = total - backgroundWeight; if (foregroundWeight == 0) break;
            backgroundSum += i * histogram[i];
            var difference = backgroundSum / backgroundWeight - (sum - backgroundSum) / foregroundWeight;
            var variance = backgroundWeight * foregroundWeight * difference * difference;
            if (variance > bestVariance) { bestVariance = variance; threshold = i; }
        }
        return gray.Select(value => value > threshold ? (byte)0 : (byte)255).ToArray();
    }

    private static byte[] ResizeBilinear(byte[] pixels, int oldWidth, int oldHeight, int width, int height)
    {
        var result = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            var sourceY = Math.Clamp((y + .5) * oldHeight / height - .5, 0, oldHeight - 1);
            var top = (int)sourceY; var bottom = Math.Min(top + 1, oldHeight - 1); var fy = sourceY - top;
            for (var x = 0; x < width; x++)
            {
                var sourceX = Math.Clamp((x + .5) * oldWidth / width - .5, 0, oldWidth - 1);
                var left = (int)sourceX; var right = Math.Min(left + 1, oldWidth - 1); var fx = sourceX - left;
                for (var channel = 0; channel < 3; channel++)
                {
                    var a = pixels[(top * oldWidth + left) * 4 + channel] * (1 - fx) + pixels[(top * oldWidth + right) * 4 + channel] * fx;
                    var b = pixels[(bottom * oldWidth + left) * 4 + channel] * (1 - fx) + pixels[(bottom * oldWidth + right) * 4 + channel] * fx;
                    result[(y * width + x) * 4 + channel] = (byte)Math.Clamp((int)Math.Round(a * (1 - fy) + b * fy), 0, 255);
                }
                result[(y * width + x) * 4 + 3] = 255;
            }
        }
        return result;
    }
}
