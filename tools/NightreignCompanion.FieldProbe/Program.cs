using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NightreignCompanion.Capture;
using NightreignCompanion.Vision;

namespace NightreignCompanion.FieldProbe;

internal static class Program
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new WindowHandleConverter() }
    };

    [STAThread]
    private static int Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        return RunAsync(args).GetAwaiter().GetResult();
    }

    private static async Task<int> RunAsync(string[] args)
    {
        try
        {
            var options = Parse(args);
            if (options.ContainsKey("--list"))
            {
                Console.WriteLine(JsonSerializer.Serialize(WindowCatalog.Enumerate().Select(window => new
                { Hwnd = window.Hwnd.ToInt64(), HwndHex = "0x" + window.Hwnd.ToString("X"), window.Title, window.ProcessId, window.ClientBounds }), Json));
                return 0;
            }
            if (!options.TryGetValue("--hwnd", out var hwndText) || !options.TryGetValue("--pid", out var pidText) || !options.TryGetValue("--expected-title", out var title))
                throw new ArgumentException("Use --list for metadata only, or supply --hwnd, --pid and --expected-title for an explicitly selected capture target.");
            var hwnd = new nint(hwndText.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? long.Parse(hwndText.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
                : long.Parse(hwndText, CultureInfo.InvariantCulture));
            var pid = int.Parse(pidText, CultureInfo.InvariantCulture);
            var language = options.GetValueOrDefault("--language", "zh-Hans-CN");
            var treatment = options.TryGetValue("--treatment", out var treatmentText)
                ? Enum.Parse<OcrImageTreatment>(treatmentText, true) : OcrImageTreatment.Native;
            var imageScale = double.Parse(options.GetValueOrDefault("--scale", "1"), CultureInfo.InvariantCulture);
            if (!Enum.IsDefined(treatment) || !double.IsFinite(imageScale) || imageScale <= 0 || imageScale > 3)
                throw new ArgumentException("Treatment must be Native/HighContrastInverted/OtsuLightText and scale must be finite, greater than 0, and at most 3.");
            var crop = NormalizedRect.FullFrame;
            if (options.TryGetValue("--crop", out var cropText))
            {
                var values = cropText.Split(',').Select(value => double.Parse(value, CultureInfo.InvariantCulture)).ToArray();
                if (values.Length != 4) throw new ArgumentException("--crop requires x,y,width,height in normalized client coordinates.");
                crop = new NormalizedRect(values[0], values[1], values[2], values[3]);
                if (!crop.IsValid) throw new ArgumentException("--crop must be a finite nonempty normalized rectangle inside the client.");
            }
            var timeout = int.Parse(options.GetValueOrDefault("--timeout", "12"), CultureInfo.InvariantCulture);
            var regions = new List<(string Name, NormalizedRect Bounds)> { ("primary", crop) };
            if (options.TryGetValue("--additional-crops", out var additional))
                foreach (var region in additional.Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    var parts = region.Split(':', 2);
                    if (parts.Length != 2) throw new ArgumentException("--additional-crops requires name:x,y,w,h;name:x,y,w,h.");
                    var values = parts[1].Split(',').Select(value => double.Parse(value, CultureInfo.InvariantCulture)).ToArray();
                    if (values.Length != 4) throw new ArgumentException("Each additional crop needs four normalized coordinates.");
                    var bounds = new NormalizedRect(values[0], values[1], values[2], values[3]);
                    if (!bounds.IsValid) throw new ArgumentException("Additional crop is outside normalized client bounds.");
                    regions.Add((parts[0], bounds));
                }
            if (timeout is < 1 or > 30) throw new ArgumentException("--timeout must be between 1 and 30 seconds.");
            var folder = Path.Combine(FindRoot(), "local", "field-test");
            Directory.CreateDirectory(folder);
            var id = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..8];
            var reportPath = Path.Combine(folder, "probe-" + id + ".json");
            var report = new ProbeReport { StartedAt = DateTimeOffset.UtcNow, ExpectedHwnd = hwnd.ToInt64(), ExpectedPid = pid, ExpectedTitle = title, RequestedLanguage = language, RequestedCrop = crop,
                RequestedTreatment = treatment.ToString(), RequestedScale = imageScale };
            PixelFrame? captured = null;
            using var capture = new WindowCaptureSource();
            try
            {
                if (options.TryGetValue("--replay", out var replayPath))
                {
                    captured = await SavedFrameReplay.ReadAsync(replayPath, folder);
                    report.InputMode = "saved-frame-replay";
                    report.ReplayPath = Path.GetFullPath(replayPath);
                    Console.WriteLine("Replaying an existing selected-window PNG; no capture started: " + report.ReplayPath);
                }
                else
                {
                if (!WindowCatalog.TryGetWindow(hwnd, out var selected)) throw new InvalidOperationException("The exact selected target is not currently visible/capturable.");
                report.ActualWindow = selected;
                if (selected.ProcessId != pid || !string.Equals(selected.Title, title, StringComparison.Ordinal))
                    throw new InvalidOperationException("Target identity did not match the explicitly confirmed HWND/title/PID. No capture started.");
                report.IdentityMatchedBeforeCapture = true;
                report.WindowGeometry = WindowCatalog.TryGetGeometry(hwnd, out var geometry) ? geometry : null;
                Console.WriteLine($"Confirmed target HWND={hwnd.ToInt64()} PID={pid} title={title}; capturing one finite actual client frame.");
                await capture.StartAsync(hwnd);
                var watch = Stopwatch.StartNew();
                while (watch.Elapsed < TimeSpan.FromSeconds(timeout))
                {
                    if (capture.TryGetLatestFrame(out captured)) break;
                    if (!capture.IsRunning && capture.LastFault is not null) break;
                    await Task.Delay(50);
                }
                report.CaptureDiagnostics = capture.Diagnostics;
                report.CaptureFault = capture.LastFault;
                report.ClientBoundsAtCapture = capture.ClientBounds;
                capture.Stop();
                if (captured is null) throw new InvalidOperationException("No fresh actual selected-window frame was acquired before the finite timeout. " + report.CaptureFault);
                }
                if (captured.Target.ProcessId != pid || captured.Target.TargetId != hwnd.ToString("X") || captured.Target.WindowTitle != title)
                    throw new InvalidOperationException("Captured frame identity differed from the confirmed target; it was not saved or OCR-processed.");
                report.Frame = new FrameSummary(captured.Width, captured.Height, captured.Stride, captured.Revision, captured.CapturedAt, captured.Target, PixelSummary(captured));
                if (options.ContainsKey("--snapshot"))
                {
                    report.SnapshotPath = Path.Combine(folder, "probe-" + id + ".png");
                    PngSnapshot.Write(report.SnapshotPath, captured);
                }
                using var ocr = new WindowsOcrRecognizer();
                report.InstalledOcrLanguages = [.. ocr.InstalledLanguages];
                try
                {
                    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    foreach (var region in regions)
                    {
                        var document = await ocr.RecognizeAsync(captured, region.Bounds, language, deadline.Token, treatment, imageScale);
                        var variants = options.ContainsKey("--variants") ? await CropOcrExperiments.RunAsync(captured, region.Bounds, language) : [];
                        report.Regions.Add(new RegionOcrResult(region.Name, region.Bounds, document, variants));
                        if (region.Name == "primary") { report.OcrDocument = document; report.OcrVariants = variants; }
                    }
                    report.OcrCompleted = true;
                }
                catch (Exception ex)
                { report.OcrFault = ex.ToString(); }
            }
            catch (Exception ex) { report.CaptureFault = ex.ToString(); }
            finally
            {
                capture.Stop();
                report.CaptureStopped = !capture.IsRunning && !capture.TryGetLatestFrame(out _);
                report.CompletedAt = DateTimeOffset.UtcNow;
                await File.WriteAllTextAsync(reportPath, JsonSerializer.Serialize(report, Json), new UTF8Encoding(false));
            }
            Console.WriteLine("Report: " + reportPath);
            Console.WriteLine("Snapshot: " + (report.SnapshotPath ?? "not requested / not produced"));
            Console.WriteLine("Frame: " + (report.Frame is null ? "none" : $"{report.Frame.Width}x{report.Frame.Height}, revision {report.Frame.Revision}"));
            Console.WriteLine("Capture fault: " + (report.CaptureFault ?? "none"));
            Console.WriteLine("OCR fault: " + (report.OcrFault ?? "none"));
            Console.WriteLine("OCR: " + string.Join(" | ", report.OcrDocument?.Lines.Select(line => line.Text) ?? []).Truncate(1600));
            foreach (var region in report.Regions)
            {
                Console.WriteLine($"Region {region.Name} baseline: " + string.Join(" | ", region.Document.Lines.Select(line => line.Text)));
                foreach (var variant in region.Variants)
                    Console.WriteLine($"Crop OCR {region.Name} {variant.Preprocessing} {variant.Scale}x ({variant.Width}x{variant.Height}): {variant.Text} | error={variant.Fault ?? "none"}");
            }
            return report.Frame is null ? 2 : report.OcrCompleted ? 0 : 3;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex.Message); return 1; }
    }

    private static string Truncate(this string text, int length) => text.Length <= length ? text : text[..length] + "…";

    private static Dictionary<string, string> Parse(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        var values = new HashSet<string>(["--hwnd", "--pid", "--expected-title", "--language", "--timeout", "--crop", "--additional-crops", "--replay", "--treatment", "--scale"], StringComparer.Ordinal);
        foreach (var key in args.Where(argument => argument is "--help" or "-h"))
            throw new ArgumentException("FieldProbe --list | --hwnd DECIMAL_OR_HEX --pid PID --expected-title EXACT_TITLE [--language INSTALLED_TAG] [--timeout 1..30] [--snapshot] [--crop x,y,w,h] [--additional-crops name:x,y,w,h;name:x,y,w,h] [--variants] [--replay local/field-test/snapshot.png] [--treatment Native|HighContrastInverted|OtsuLightText] [--scale 0..3]");
        for (var i = 0; i < args.Length; i++)
        {
            var key = args[i];
            if (options.ContainsKey(key)) throw new ArgumentException("Duplicate option: " + key);
            if (key is "--list" or "--snapshot" or "--variants") options[key] = "true";
            else if (values.Contains(key) && i + 1 < args.Length) options[key] = args[++i];
            else throw new ArgumentException("Unknown option or missing value: " + key);
        }
        if (options.ContainsKey("--list") && options.Count != 1) throw new ArgumentException("--list is metadata-only and cannot be combined with capture options.");
        return options;
    }

    private static object PixelSummary(PixelFrame frame)
    {
        var pixels = frame.Bgra.Span;
        var minimum = 255; var maximum = 0; long nonblack = 0; long samples = 0;
        for (var y = 0; y < frame.Height; y += Math.Max(1, frame.Height / 100))
            for (var x = 0; x < frame.Width; x += Math.Max(1, frame.Width / 100))
            {
                var p = y * frame.Stride + x * 4;
                for (var channel = 0; channel < 3; channel++) { minimum = Math.Min(minimum, pixels[p + channel]); maximum = Math.Max(maximum, pixels[p + channel]); }
                if (pixels[p] > 8 || pixels[p + 1] > 8 || pixels[p + 2] > 8) nonblack++;
                samples++;
            }
        return new { RgbMinimum = minimum, RgbMaximum = maximum, NonblackSampleFraction = samples == 0 ? 0 : (double)nonblack / samples };
    }

    private static string FindRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
                if (File.Exists(Path.Combine(directory.FullName, "AGENTS.md")) && Directory.Exists(Path.Combine(directory.FullName, "openspec"))) return directory.FullName;
        throw new InvalidOperationException("Run the probe from its repository checkout.");
    }

    private sealed record FrameSummary(int Width, int Height, int Stride, long Revision, DateTimeOffset CapturedAt, CaptureIdentity Target, object PixelStatistics);
    private sealed record RegionOcrResult(string Name, NormalizedRect Bounds, OcrDocument Document, IReadOnlyList<CropOcrResult> Variants);
    private sealed class WindowHandleConverter : JsonConverter<nint>
    {
        public override nint Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => new(reader.GetInt64());
        public override void Write(Utf8JsonWriter writer, nint value, JsonSerializerOptions options) => writer.WriteNumberValue(value.ToInt64());
    }
    private sealed class ProbeReport
    {
        public DateTimeOffset StartedAt { get; set; }
        public string InputMode { get; set; } = "finite-live-capture";
        public string? ReplayPath { get; set; }
        public DateTimeOffset CompletedAt { get; set; }
        public long ExpectedHwnd { get; set; }
        public int ExpectedPid { get; set; }
        public string ExpectedTitle { get; set; } = "";
        public string RequestedLanguage { get; set; } = "";
        public string RequestedTreatment { get; set; } = "Native";
        public double RequestedScale { get; set; } = 1;
        public NormalizedRect RequestedCrop { get; set; } = NormalizedRect.FullFrame;
        public bool IdentityMatchedBeforeCapture { get; set; }
        public CaptureWindow? ActualWindow { get; set; }
        public WindowGeometry? WindowGeometry { get; set; }
        public PhysicalRect? ClientBoundsAtCapture { get; set; }
        public CaptureDiagnostics? CaptureDiagnostics { get; set; }
        public string? CaptureFault { get; set; }
        public FrameSummary? Frame { get; set; }
        public string? SnapshotPath { get; set; }
        public string[] InstalledOcrLanguages { get; set; } = [];
        public bool OcrCompleted { get; set; }
        public OcrDocument? OcrDocument { get; set; }
        public string? OcrFault { get; set; }
        public IReadOnlyList<CropOcrResult> OcrVariants { get; set; } = [];
        public List<RegionOcrResult> Regions { get; set; } = [];
        public bool CaptureStopped { get; set; }
    }
}

internal static class PngSnapshot
{
    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(value =>
    {
        var crc = (uint)value;
        for (var i = 0; i < 8; i++) crc = (crc & 1) != 0 ? 0xedb88320u ^ (crc >> 1) : crc >> 1;
        return crc;
    }).ToArray();

    internal static void Write(string path, PixelFrame frame)
    {
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        output.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, frame.Width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4), frame.Height);
        header[8] = 8; header[9] = 6;
        Chunk(output, "IHDR", header);
        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, true))
        {
            var source = frame.Bgra.Span;
            var row = new byte[frame.Width * 4 + 1];
            for (var y = 0; y < frame.Height; y++)
            {
                for (var x = 0; x < frame.Width; x++)
                {
                    var from = y * frame.Stride + x * 4; var to = x * 4 + 1;
                    row[to] = source[from + 2]; row[to + 1] = source[from + 1]; row[to + 2] = source[from]; row[to + 3] = source[from + 3];
                }
                zlib.Write(row);
            }
        }
        Chunk(output, "IDAT", compressed.ToArray());
        Chunk(output, "IEND", []);
    }

    private static void Chunk(Stream output, string type, ReadOnlySpan<byte> bytes)
    {
        Span<byte> number = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(number, bytes.Length); output.Write(number);
        var name = Encoding.ASCII.GetBytes(type); output.Write(name); output.Write(bytes);
        var crc = 0xffffffffu;
        foreach (var value in name) crc = CrcTable[(crc ^ value) & 255] ^ (crc >> 8);
        foreach (var value in bytes) crc = CrcTable[(crc ^ value) & 255] ^ (crc >> 8);
        BinaryPrimitives.WriteUInt32BigEndian(number, ~crc); output.Write(number);
    }
}
