using System.Collections.Immutable;
using NightreignCompanion.Vision;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using VisionOcrLine = NightreignCompanion.Vision.OcrLine;

namespace NightreignCompanion.Capture;

public enum OcrImageTreatment { Native, HighContrastInverted, OtsuLightText, RowContrastText, DimMenuText }

/// <summary>Local Windows OCR. No language installation, file access, or network request is performed.</summary>
public sealed class WindowsOcrRecognizer : IDisposable
{
    private readonly object _sync = new();
    private readonly SemaphoreSlim _serial = new(1, 1);
    private CancellationTokenSource _targetCancellation = new();
    private CaptureIdentity? _target;
    private long _highestRevision;
    private bool _disposed;
    // All recognitions run behind _serial. An engine is language-specific and
    // holds no capture source or results from a previous window.
    private OcrEngine? _engine;
    private string? _languageTag;

    public ImmutableArray<string> InstalledLanguages => [.. OcrEngine.AvailableRecognizerLanguages.Select(language => language.LanguageTag)];

    public async Task<OcrDocument> RecognizeAsync(PixelFrame frame, NormalizedRect crop, string? languageTag = null,
        CancellationToken cancellationToken = default, OcrImageTreatment treatment = OcrImageTreatment.Native, double scale = 1)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (!double.IsFinite(crop.X) || !double.IsFinite(crop.Y) || !double.IsFinite(crop.Width) || !double.IsFinite(crop.Height) || crop.X < 0 || crop.Y < 0 || crop.Width <= 0 || crop.Height <= 0 || crop.X + crop.Width > 1.000001 || crop.Y + crop.Height > 1.000001)
            throw new ArgumentException("OCR 区域须为客户端内有效的归一化矩形。", nameof(crop));
        if (!Enum.IsDefined(treatment)) throw new ArgumentOutOfRangeException(nameof(treatment));
        if (!double.IsFinite(scale) || scale <= 0 || scale > 3) throw new ArgumentOutOfRangeException(nameof(scale), "OCR 缩放须大于 0 且不超过 3 倍。");
        CancellationTokenSource linked;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_target != frame.Target)
            {
                _targetCancellation.Cancel(); _targetCancellation.Dispose(); _targetCancellation = new();
                _target = frame.Target; _highestRevision = frame.Revision;
            }
            if (frame.Revision < _highestRevision) throw new OperationCanceledException("OCR 输入已被较新的画面替代。");
            _highestRevision = frame.Revision;
            linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _targetCancellation.Token);
        }
        using var linkedLifetime = linked;
        await _serial.WaitAsync(linked.Token);
        try
        {
            linked.Token.ThrowIfCancellationRequested();
            var languages = OcrEngine.AvailableRecognizerLanguages;
            Language? language = null;
            if (!string.IsNullOrWhiteSpace(languageTag))
                language = languages.FirstOrDefault(item => string.Equals(item.LanguageTag, languageTag, StringComparison.OrdinalIgnoreCase));
            else language = languages.FirstOrDefault(item => item.LanguageTag.StartsWith("zh-Hans", StringComparison.OrdinalIgnoreCase))
                ?? languages.FirstOrDefault(item => item.LanguageTag.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
                ?? languages.FirstOrDefault(item => item.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase));
            if (language is null) throw new InvalidOperationException(string.IsNullOrWhiteSpace(languageTag)
                ? "系统未安装可用的中文或英文 OCR 语言。请在 Windows 语言设置中检查，不会自动安装。"
                : $"系统未安装所选 OCR 语言 {languageTag}。请从已安装语言中选择。");
            if (_engine is null || !string.Equals(_languageTag,language.LanguageTag,StringComparison.OrdinalIgnoreCase))
            {
                _engine=OcrEngine.TryCreateFromLanguage(language) ?? throw new InvalidOperationException("Windows 无法初始化所选 OCR 语言。");
                _languageTag=language.LanguageTag;
            }
            var engine = _engine;
            var left = Math.Clamp((int)Math.Floor(crop.X * frame.Width), 0, frame.Width - 1);
            var top = Math.Clamp((int)Math.Floor(crop.Y * frame.Height), 0, frame.Height - 1);
            var right = Math.Clamp((int)Math.Ceiling((crop.X + crop.Width) * frame.Width), left + 1, frame.Width);
            var bottom = Math.Clamp((int)Math.Ceiling((crop.Y + crop.Height) * frame.Height), top + 1, frame.Height);
            var cropWidth = right - left; var cropHeight = bottom - top;
            var availableDimension=OcrEngine.MaxImageDimension-(treatment==OcrImageTreatment.RowContrastText?48:0);
            var ratio = Math.Min(scale, (double)availableDimension / Math.Max(cropWidth, cropHeight));
            var width = Math.Max(1, (int)Math.Floor(cropWidth * ratio));
            var height = Math.Max(1, (int)Math.Floor(cropHeight * ratio));
            byte[] pixels;
            if (treatment == OcrImageTreatment.Native && scale <= 1)
                pixels = CropPixels(frame, left, top, cropWidth, cropHeight, width, height);
            else
            {
                // Bound allocation before preprocessing even when the original client is much larger than OCR supports.
                var baseRatio = Math.Min(1, (double)OcrEngine.MaxImageDimension / Math.Max(cropWidth, cropHeight));
                var baseWidth = Math.Max(1, (int)Math.Floor(cropWidth * baseRatio));
                var baseHeight = Math.Max(1, (int)Math.Floor(cropHeight * baseRatio));
                pixels = CropPixels(frame, left, top, cropWidth, cropHeight, baseWidth, baseHeight);
                pixels = OcrImagePreprocessor.Transform(pixels, baseWidth, baseHeight, width, height, treatment, linked.Token);
            }
            // OCR needs whitespace around short labels; keep all returned bounds in the original crop.
            int padding=treatment==OcrImageTreatment.RowContrastText?24:0;
            int canvasWidth=width+2*padding,canvasHeight=height+2*padding;
            if(padding>0)
            {
                var padded=new byte[checked(canvasWidth*canvasHeight*4)];Array.Fill(padded,(byte)255);
                for(int row=0;row<height;row++)Array.Copy(pixels,row*width*4,padded,((row+padding)*canvasWidth+padding)*4,width*4);
                pixels=padded;
            }
            using var writer = new DataWriter();
            writer.WriteBytes(pixels);
            using var bitmap = SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(), BitmapPixelFormat.Bgra8, canvasWidth, canvasHeight, BitmapAlphaMode.Premultiplied);
            var result = await engine.RecognizeAsync(bitmap).AsTask(linked.Token);
            linked.Token.ThrowIfCancellationRequested();
            lock (_sync)
                if (_target != frame.Target || frame.Revision < _highestRevision) throw new OperationCanceledException("OCR 结果对应的窗口或画面已过期。");
            var lines = result.Lines.Select(line =>
            {
                var words = line.Words.Select(word => word.BoundingRect).ToArray();
                var x = words.Length == 0 ? 0 : Math.Clamp(words.Min(rect => rect.X)-padding, 0, width);
                var y = words.Length == 0 ? 0 : Math.Clamp(words.Min(rect => rect.Y)-padding, 0, height);
                var r = words.Length == 0 ? 0 : Math.Clamp(words.Max(rect => rect.X + rect.Width)-padding, x, width);
                var b = words.Length == 0 ? 0 : Math.Clamp(words.Max(rect => rect.Y + rect.Height)-padding, y, height);
                return new VisionOcrLine(line.Text, new NormalizedRect((left + x * cropWidth / width) / frame.Width, (top + y * cropHeight / height) / frame.Height,
                    (r - x) * cropWidth / width / frame.Width, (b - y) * cropHeight / height / frame.Height));
            }).Where(line => !string.IsNullOrWhiteSpace(line.Text)).ToImmutableArray();
            return new OcrDocument(frame.Target, frame.Revision, frame.CapturedAt, lines);
        }
        finally { _serial.Release(); }
    }

    private static byte[] CropPixels(PixelFrame frame, int left, int top, int cropWidth, int cropHeight, int width, int height)
    {
        var bytes = new byte[checked(width * height * 4)];
        var source = frame.Bgra.Span;
        if (cropWidth == width && cropHeight == height)
        {
            for (var y = 0; y < height; y++) source.Slice((top + y) * frame.Stride + left * 4, width * 4).CopyTo(bytes.AsSpan(y * width * 4));
        }
        else
        {
            for (var y = 0; y < height; y++)
            {
                var sourceY = top + y * cropHeight / height;
                for (var x = 0; x < width; x++) source.Slice(sourceY * frame.Stride + (left + x * cropWidth / width) * 4, 4).CopyTo(bytes.AsSpan((y * width + x) * 4, 4));
            }
        }
        return bytes;
    }

    public void Reset()
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _targetCancellation.Cancel(); _targetCancellation.Dispose(); _targetCancellation = new();
            _target = null; _highestRevision = 0;
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _targetCancellation.Cancel(); _targetCancellation.Dispose();
            _disposed = true;
        }
    }
}
