using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Text.Json;
using NightreignCompanion.Capture;
using NightreignCompanion.Vision;

namespace NightreignCompanion.Capture.Checks;

internal static class Program
{
    private static readonly List<string> Results = [];
    private static readonly string ReportPath = Path.Combine(FindRoot(), "local", "validation", "capture-smoke.txt");
    private static int _exitCode = 1;

    [STAThread]
    private static int Main()
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.Startup += async (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(ReportPath)!);
                Write("INFO: Actual Windows.Graphics.Capture / Windows.Media.Ocr self-window smoke; no other application's pixels are requested.");
                await RunAsync();
                _exitCode = 0;
            }
            catch (Exception ex) { Write("FAIL: " + ex); }
            finally
            {
                foreach (var window in app.Windows.Cast<Window>().ToArray()) window.Close();
                Write("RESULT: " + (_exitCode == 0 ? "PASS" : "FAIL"));
                app.Shutdown(_exitCode);
            }
        };
        app.Run();
        return _exitCode;
    }

    private static async Task RunAsync()
    {
        Check(WindowCaptureSource.IsSupported, "Windows reports GraphicsCaptureSession support.");
        using var capture = new WindowCaptureSource();
        using var ocr = new WindowsOcrRecognizer();
        var languages = ocr.InstalledLanguages;
        Write("INFO: Installed OCR languages: " + string.Join(", ", languages));
        var english = languages.FirstOrDefault(tag => tag.StartsWith("en", StringComparison.OrdinalIgnoreCase));
        var chinese = languages.FirstOrDefault(tag => tag.StartsWith("zh", StringComparison.OrdinalIgnoreCase));
        Check(english is not null || chinese is not null, "At least one actual English or Chinese local recognizer is installed.");

        using var first = new TestWindow("NightreignCompanion own capture test A", 0) { Left = -18000, Top = -18000 };
        first.ShowWithoutActivation();
        await Task.Delay(250);
        var hwndA = new WindowInteropHelper(first).Handle;
        Check(WindowCatalog.TryGetWindow(hwndA, out var metadata) && metadata.Hwnd == hwndA && metadata.ProcessId == Environment.ProcessId, "The capture target is the test process's own explicitly identified HWND.");
        Write("INFO: Starting the actual WGC session for own offscreen window.");
        await capture.StartAsync(hwndA);
        var firstFrame = await WaitFrameAsync(capture, frame => HasExpectedCorners(frame, first.Colors), TimeSpan.FromSeconds(4));
        if (firstFrame is null)
        {
            WriteCaptureDiagnostics(capture, "offscreen");
            if (capture.TryGetLatestFrame(out var offscreenUnexpected)) Write($"INFO: Unexpected offscreen frame {offscreenUnexpected.Width}x{offscreenUnexpected.Height}, {CornerSummary(offscreenUnexpected)}.");
            Write("INFO: Offscreen DWM capture did not produce the expected client pixels; retrying the same own window briefly on screen with ShowActivated=false.");
            Write("INFO: Last offscreen capture fault: " + (capture.LastFault ?? "none"));
            capture.Stop();
            first.Left = SystemParameters.WorkArea.Left + 72;
            first.Top = SystemParameters.WorkArea.Top + 72;
            first.Topmost = true;
            first.AnimatePlacement = true;
            first.ShowWithoutActivation();
            await Task.Delay(300);
            await capture.StartAsync(hwndA);
            firstFrame = await WaitFrameAsync(capture, frame => HasExpectedCorners(frame, first.Colors), TimeSpan.FromSeconds(8));
        }
        WriteCaptureDiagnostics(capture, "selected-own-window");
        if (firstFrame is null && capture.TryGetLatestFrame(out var unexpected)) Write($"INFO: Unexpected visible frame {unexpected.Width}x{unexpected.Height}, {CornerSummary(unexpected)}.");
        Check(firstFrame is not null, "Actual WGC + D3D11 staging returned the expected own-window pixels. Fault=" + capture.LastFault);
        var initial = firstFrame!;
        Check(initial.Width == initial.Target.ClientWidth && initial.Height == initial.Target.ClientHeight && initial.Stride == initial.Width * 4 && initial.Bgra.Length == initial.Stride * initial.Height, "BGRA dimensions, stride, ownership length and capture identity match the physical client.");
        Check(WindowCatalog.TryGetGeometry(hwndA, out var geometry) && geometry.ClientBounds.Width == initial.Width && geometry.ClientBounds.Height == initial.Height && capture.ClientBounds == geometry.ClientBounds, "Reported physical client geometry matches the captured pixels.");
        Check(HasExpectedCorners(initial, first.Colors), "Four controlled source corner colors survived the real GPU readback in the correct locations.");
        Check(initial.CapturedAt <= DateTimeOffset.UtcNow && DateTimeOffset.UtcNow - initial.CapturedAt <= TimeSpan.FromSeconds(2), "The returned actual frame has a fresh nonfuture retrieval timestamp.");
        Write($"INFO: Actual first client frame {initial.Width}x{initial.Height}, revision {initial.Revision}, generation {initial.Target.Generation}; corner BGRA samples {CornerSummary(initial)}.");

        var observedRevisions = new HashSet<long>();
        var throttleWatch = Stopwatch.StartNew();
        while (throttleWatch.Elapsed < TimeSpan.FromMilliseconds(1100))
        {
            if (capture.TryGetLatestFrame(out var frame)) observedRevisions.Add(frame.Revision);
            await Task.Delay(20);
        }
        Write("INFO: Source animation tick after readback interval: " + first.AnimationTick);
        WriteCaptureDiagnostics(capture, "animated-own-window");
        Check(observedRevisions.Count is >= 2 and <= 6, "The animated own window yields bounded latest snapshots, not a 60Hz CPU readback stream (distinct revisions=" + observedRevisions.Count + ").");

        var language = english ?? chinese!;
        var ocrFrame = await RequireFreshFrameAsync(capture);
        Write("INFO: Invoking the actual local OCR engine: " + language);
        var document = await ocr.RecognizeAsync(ocrFrame, NormalizedRect.FullFrame, language);
        var recognized = string.Join(" | ", document.Lines.Select(line => line.Text));
        Write("INFO: Actual OCR (" + language + "): " + recognized);
        Check(document.Target == ocrFrame.Target && document.FrameRevision == ocrFrame.Revision && document.CapturedAt == ocrFrame.CapturedAt && document.Lines.All(line => line.Confidence is null && line.Bounds.IsValid), "Actual OCR preserves frame identity/time and provides valid full-client bounds without invented confidence.");
        if (english is not null)
        {
            Check(ContainsWords(recognized, "MAP", "WEAPON", "INVENTORY"), "Installed English OCR recognizes all three actual source text anchors.");
            var crop = new NormalizedRect(.08, .18, .84, .62);
            var croppedDocument = await ocr.RecognizeAsync(ocrFrame, crop, english);
            var croppedText = string.Join(" | ", croppedDocument.Lines.Select(line => line.Text));
            Write("INFO: Actual cropped OCR: " + croppedText);
            Check(ContainsWords(croppedText, "MAP", "WEAPON", "INVENTORY") && croppedDocument.Lines.All(line => line.Bounds.X >= crop.X - .005 && line.Bounds.Y >= crop.Y - .005 && line.Bounds.X + line.Bounds.Width <= crop.X + crop.Width + .005 && line.Bounds.Y + line.Bounds.Height <= crop.Y + crop.Height + .005), "Cropped actual OCR maps its text bounds back into full-client coordinates.");
        }
        else Write("SKIP: English OCR accuracy check; English recognizer is not installed. No OS language was installed.");
        if (chinese is not null)
        {
            var chineseFrame = await RequireFreshFrameAsync(capture);
            var chineseDocument = await ocr.RecognizeAsync(chineseFrame, NormalizedRect.FullFrame, chinese);
            var chineseText = string.Join(" | ", chineseDocument.Lines.Select(line => line.Text));
            Write("INFO: Actual OCR (" + chinese + "): " + chineseText);
            var normalized = chineseText.Replace(" ", "", StringComparison.Ordinal);
            Check(normalized.Contains("地图", StringComparison.Ordinal) && normalized.Contains("装备", StringComparison.Ordinal), "Installed Chinese OCR recognizes the actual Chinese source anchors.");
        }
        else Write("SKIP: Chinese OCR accuracy check; Chinese recognizer is not installed. No OS language was installed.");

        var cancellationFrame = await RequireFreshFrameAsync(capture);
        using (var alreadyCancelled = new CancellationTokenSource())
        {
            alreadyCancelled.Cancel();
            await ExpectCanceledAsync(() => ocr.RecognizeAsync(cancellationFrame, NormalizedRect.FullFrame, language, alreadyCancelled.Token), "Already-cancelled OCR work is rejected.");
        }
        var pending = ocr.RecognizeAsync(cancellationFrame, NormalizedRect.FullFrame, language);
        ocr.Reset();
        await ExpectCanceledAsync(() => pending, "Reset cancels actual pending OCR before it can publish an old-profile result.");

        using var second = new TestWindow("NightreignCompanion own capture test B", 1) { Left = first.Left, Top = first.Top, Topmost = first.Topmost, AnimatePlacement = first.AnimatePlacement };
        second.ShowWithoutActivation();
        await Task.Delay(250);
        var hwndB = new WindowInteropHelper(second).Handle;
        await capture.StartAsync(hwndB);
        var replacement = await WaitFrameAsync(capture, frame => HasExpectedCorners(frame, second.Colors), TimeSpan.FromSeconds(6));
        Check(replacement is not null && replacement.Target.TargetId != initial.Target.TargetId && replacement.Target.Generation > initial.Target.Generation && replacement.Revision > initial.Revision, "Replacing the target produces only the second own HWND's distinct actual pixels and generation.");
        var beforeResize = replacement!;
        second.Width += 64; second.Height += 32;
        var resized = await WaitFrameAsync(capture, frame => frame.Width != beforeResize.Width && frame.Height != beforeResize.Height && HasExpectedCorners(frame, second.Colors), TimeSpan.FromSeconds(6));
        Check(resized is not null && resized.Target.Generation > beforeResize.Target.Generation, "Actual target resizing recreates the frame pool and advances capture generation.");
        var beforeMinimize = resized!;
        second.WindowState = WindowState.Minimized;
        Check(await WaitConditionAsync(() => !capture.IsRunning, TimeSpan.FromSeconds(4)) && !capture.TryGetLatestFrame(out _), "Minimizing the own target releases WGC and withholds the old snapshot.");
        second.WindowState = WindowState.Normal;
        second.ShowWithoutActivation();
        await Task.Delay(200);
        await capture.StartAsync(hwndB);
        var restarted = await WaitFrameAsync(capture, frame => HasExpectedCorners(frame, second.Colors), TimeSpan.FromSeconds(6));
        Check(restarted is not null && restarted.Target.Generation > beforeMinimize.Target.Generation, "Explicit reconnect after restore obtains a new actual capture generation.");
        second.Close();
        Check(await WaitConditionAsync(() => !capture.IsRunning, TimeSpan.FromSeconds(4)) && !capture.TryGetLatestFrame(out _), "Closing the own target releases WGC and clears its latest frame.");
        await capture.StartAsync(hwndA);
        Check(await WaitFrameAsync(capture, frame => HasExpectedCorners(frame, first.Colors), TimeSpan.FromSeconds(6)) is not null, "The source can reconnect to the first own window after source loss.");
        capture.Stop();
        Check(!capture.IsRunning && capture.CurrentTarget is null && capture.ClientBounds is null && !capture.TryGetLatestFrame(out _), "Explicit Stop immediately clears session, identity, geometry and frame availability.");
        Check(HasExpectedCorners(initial, first.Colors), "An immutable earlier CPU snapshot remains valid after all GPU resources and source sessions are released.");
        var invalidRejected = false;
        try { await capture.StartAsync(0); } catch (InvalidOperationException) { invalidRejected = true; }
        Check(invalidRejected && !capture.IsRunning && !capture.TryGetLatestFrame(out _), "An invalid target fails explicitly with no retained live session or stale frame.");
        Write("LIMIT: Actual self-window transport/OCR only. No game or other app was captured; game UI accuracy, game performance, HDR, controllers, anti-cheat and real-map alignment remain unverified.");
    }

    private static async Task<PixelFrame> RequireFreshFrameAsync(WindowCaptureSource capture) =>
        await WaitFrameAsync(capture, _ => true, TimeSpan.FromSeconds(4)) ?? throw new InvalidOperationException("No fresh own-window frame was available. " + capture.LastFault);

    private static async Task<PixelFrame?> WaitFrameAsync(WindowCaptureSource capture, Func<PixelFrame, bool> predicate, TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < timeout)
        {
            if (capture.TryGetLatestFrame(out var frame) && predicate(frame)) return frame;
            await Task.Delay(50);
        }
        return null;
    }

    private static async Task<bool> WaitConditionAsync(Func<bool> predicate, TimeSpan timeout)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < timeout) { if (predicate()) return true; await Task.Delay(50); }
        return predicate();
    }

    private static async Task ExpectCanceledAsync(Func<Task<OcrDocument>> action, string name)
    {
        var canceled = false;
        try { await action(); } catch (OperationCanceledException) { canceled = true; }
        Check(canceled, name);
    }

    private static bool ContainsWords(string text, params string[] words) => words.All(word => text.Contains(word, StringComparison.OrdinalIgnoreCase));

    private static void WriteCaptureDiagnostics(WindowCaptureSource capture, string stage)
    {
        Write("INFO: Capture diagnostics (" + stage + "): " + JsonSerializer.Serialize(capture.Diagnostics));
        if (!capture.TryGetLatestFrame(out var frame)) { Write("INFO: No fresh CPU frame is available at " + stage + "."); return; }
        Write($"INFO: Frame shape {frame.Width}x{frame.Height}, stride {frame.Stride}, corners {CornerSummary(frame)}, channel range {frame.Bgra.Span.ToArray().Min()}–{frame.Bgra.Span.ToArray().Max()}.");
        var bitmap = BitmapSource.Create(frame.Width, frame.Height, 96, 96, PixelFormats.Bgra32, null, frame.Bgra.ToArray(), frame.Stride);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        var outputPath = Path.Combine(Path.GetDirectoryName(ReportPath)!, "capture-own-window-" + stage + ".png");
        using var output = File.Create(outputPath); encoder.Save(output);
        Write("INFO: Saved only the actual captured own synthetic window: " + outputPath);
    }

    private static bool HasExpectedCorners(PixelFrame frame, IReadOnlyList<Color> colors)
    {
        var points = new[] { (.03, .03), (.97, .03), (.03, .97), (.97, .97) };
        var pixels = frame.Bgra.Span;
        for (var i = 0; i < points.Length; i++)
        {
            var x = Math.Clamp((int)(frame.Width * points[i].Item1), 0, frame.Width - 1);
            var y = Math.Clamp((int)(frame.Height * points[i].Item2), 0, frame.Height - 1);
            var p = y * frame.Stride + x * 4;
            if (Math.Abs(pixels[p] - colors[i].B) > 18 || Math.Abs(pixels[p + 1] - colors[i].G) > 18 || Math.Abs(pixels[p + 2] - colors[i].R) > 18 || pixels[p + 3] < 240) return false;
        }
        return true;
    }

    private static string CornerSummary(PixelFrame frame)
    {
        var values = new List<string>();
        foreach (var (x, y) in new[] { (.03, .03), (.97, .03), (.03, .97), (.97, .97) })
        {
            var index = (int)(frame.Height * y) * frame.Stride + (int)(frame.Width * x) * 4;
            values.Add(string.Join(',', frame.Bgra.Span.Slice(index, 4).ToArray()));
        }
        return string.Join("; ", values);
    }

    private static void Check(bool passed, string message)
    {
        if (!passed) throw new InvalidOperationException(message);
        Write("PASS: " + message);
    }

    private static void Write(string line)
    {
        Results.Add(line);
        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath)!);
        File.WriteAllLines(ReportPath, Results, new UTF8Encoding(false));
        Console.WriteLine(line);
    }

    private static string FindRoot()
    {
        foreach (var start in new[] { AppContext.BaseDirectory, Environment.CurrentDirectory })
            for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
                if (File.Exists(Path.Combine(directory.FullName, "AGENTS.md")) && Directory.Exists(Path.Combine(directory.FullName, "openspec"))) return directory.FullName;
        throw new InvalidOperationException("The test must run from its repository checkout.");
    }

    private sealed class TestWindow : Window, IDisposable
    {
        private readonly DispatcherTimer _timer;
        private readonly TextBlock _counter = new() { FontSize = 17, TextAlignment = TextAlignment.Center, Foreground = Brushes.Black };
        private long _frame;
        public Color[] Colors { get; }
        internal long AnimationTick => _frame;
        internal bool AnimatePlacement { get; set; }

        internal TestWindow(string title, int variant)
        {
            Title = title; Width = 600; Height = 300;
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.Manual;
            ShowActivated = false; ShowInTaskbar = true; Topmost = false;
            Background = Brushes.White;
            FontFamily = new FontFamily("Microsoft YaHei UI");
            Colors = variant == 0
                ? [Color.FromRgb(230, 41, 41), Color.FromRgb(36, 209, 111), Color.FromRgb(40, 119, 224), Color.FromRgb(226, 189, 50)]
                : [Color.FromRgb(29, 174, 209), Color.FromRgb(187, 57, 198), Color.FromRgb(220, 144, 31), Color.FromRgb(67, 192, 76)];
            var grid = new Grid();
            var positions = new[] { (HorizontalAlignment.Left, VerticalAlignment.Top), (HorizontalAlignment.Right, VerticalAlignment.Top), (HorizontalAlignment.Left, VerticalAlignment.Bottom), (HorizontalAlignment.Right, VerticalAlignment.Bottom) };
            for (var i = 0; i < 4; i++) grid.Children.Add(new Border { Width = 64, Height = 64, HorizontalAlignment = positions[i].Item1, VerticalAlignment = positions[i].Item2, Background = new SolidColorBrush(Colors[i]) });
            var text = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = "MAP WEAPON INVENTORY", FontSize = 30, FontWeight = FontWeights.Bold, Foreground = Brushes.Black, TextAlignment = TextAlignment.Center });
            text.Children.Add(new TextBlock { Text = "地图 装备 背包", FontSize = 36, Foreground = Brushes.Black, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 8, 0, 8) });
            text.Children.Add(_counter);
            grid.Children.Add(text); Content = grid;
            _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(110), DispatcherPriority.Render, (_, _) =>
            {
                _counter.Text = $"OWN TEST FRAME {++_frame:00000}";
                Background = (_frame % 2 == 0) ? Brushes.White : Brushes.WhiteSmoke;
                if (AnimatePlacement) Left += (_frame % 2 == 0) ? 1 : -1;
            }, Dispatcher);
            _timer.Start();
            Closed += (_, _) => _timer.Stop();
        }

        internal void ShowWithoutActivation()
        {
            Show();
            _ = ShowWindow(new WindowInteropHelper(this).Handle, 4);
        }

        public void Dispose() { _timer.Stop(); Close(); }

        [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool ShowWindow(nint hwnd, int command);
    }
}
