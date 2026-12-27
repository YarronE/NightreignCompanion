namespace NightreignCompanion.Capture;

/// <summary>Deterministic pixel transforms, validated against private actual title/name crops. No text templates.</summary>
internal static class OcrImagePreprocessor
{
    internal static byte[] Transform(byte[] pixels, int oldWidth, int oldHeight, int width, int height,
        OcrImageTreatment treatment, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (treatment == OcrImageTreatment.DimMenuText)
        {
            // Grey restrictions share a crop with much brighter normal effects.
            // Preserve the antialiased edges between the menu floor and mid-grey.
            for (var i = 0; i < pixels.Length; i += 4)
            {
                int luma = (pixels[i + 2] * 54 + pixels[i + 1] * 183 + pixels[i] * 19) >> 8;
                var value = (byte)Math.Clamp((luma - 40) * 3, 0, 255);
                pixels[i] = pixels[i + 1] = pixels[i + 2] = value;
                pixels[i + 3] = 255;
            }
        }
        else if (treatment != OcrImageTreatment.Native)
        {
            var gray = new byte[pixels.Length / 4];
            var histogram = new int[256];
            for (var i = 0; i < gray.Length; i++)
            {
                gray[i] = (byte)((pixels[i * 4 + 2] * 54 + pixels[i * 4 + 1] * 183 + pixels[i * 4] * 19) >> 8);
                histogram[gray[i]]++;
            }
            if (treatment == OcrImageTreatment.RowContrastText)
            {
                // Remove full-width menu rules without changing pixel coordinates or inventing letters.
                Array.Clear(histogram);
                for(int y=0;y<oldHeight;y++)
                {
                    var row=new byte[oldWidth];Array.Copy(gray,y*oldWidth,row,0,oldWidth);Array.Sort(row);
                    var background=row[oldWidth/2];
                    for(int x=0;x<oldWidth;x++){var at=y*oldWidth+x;gray[at]=(byte)Math.Max(0,gray[at]-background);histogram[gray[at]]++;}
                }
            }
            var threshold = 0; var low = 0; var high = 255;
            if (treatment == OcrImageTreatment.HighContrastInverted)
            {
                low = Percentile(histogram, (int)(gray.Length * .05));
                high = Percentile(histogram, Math.Min(gray.Length - 1, (int)(gray.Length * .95)));
            }
            else threshold = OtsuThreshold(histogram, gray.Length);
            for (var i = 0; i < gray.Length; i++)
            {
                var value = treatment == OcrImageTreatment.HighContrastInverted
                    ? high <= low ? (byte)128 : (byte)(255 - Math.Clamp((gray[i] - low) * 255 / (high - low), 0, 255))
                    : gray[i] > threshold ? (byte)0 : (byte)255;
                pixels[i * 4] = value; pixels[i * 4 + 1] = value; pixels[i * 4 + 2] = value; pixels[i * 4 + 3] = 255;
            }
        }
        cancellationToken.ThrowIfCancellationRequested();
        if (oldWidth == width && oldHeight == height) return pixels;
        var result = new byte[checked(width * height * 4)];
        for (var y = 0; y < height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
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

    private static int Percentile(int[] histogram, int index)
    {
        var seen = 0;
        for (var value = 0; value < 256; value++) { seen += histogram[value]; if (seen > index) return value; }
        return 255;
    }

    private static int OtsuThreshold(int[] histogram, int count)
    {
        double sum = 0; for (var i = 0; i < 256; i++) sum += i * histogram[i];
        double backgroundWeight = 0, backgroundSum = 0, bestVariance = -1; var threshold = 0;
        for (var i = 0; i < 256; i++)
        {
            backgroundWeight += histogram[i]; if (backgroundWeight == 0) continue;
            var foregroundWeight = count - backgroundWeight; if (foregroundWeight == 0) break;
            backgroundSum += i * histogram[i];
            var difference = backgroundSum / backgroundWeight - (sum - backgroundSum) / foregroundWeight;
            var variance = backgroundWeight * foregroundWeight * difference * difference;
            if (variance > bestVariance) { bestVariance = variance; threshold = i; }
        }
        return threshold;
    }
}
