using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NightreignCompanion.Vision;
using NightreignCompanion.Capture;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    // Explicit, finite diagnostic. Never changes focus, binds shortcuts or writes
    // the user's settings. Presentation uses the ordinary foreground check.
    internal async Task CheckRiteWindowAsync(nint hwnd, int pid, string title, string report, bool snapshot)
    {
        if (hwnd == 0 || pid <= 0 || !WindowCatalog.TryGetWindow(hwnd, out var selected) ||
            selected.ProcessId != pid || selected.Title != title || !IsAutoGameWindow(selected))
            throw new ArgumentException("The specified game window is unavailable.");
        var root = Path.Combine(Path.GetDirectoryName(report)!, "rite-field", Guid.NewGuid().ToString("N"));
        BeginReplayCollection(root);
        _offers = null;
        _timer.Stop();
        Hide();
        File.WriteAllText(report, "Temporary collection. Capturing the selected game window only.\n");
        try
        {
            await _capture.StartAsync(hwnd);
            _windowHandle = hwnd;
            _connected = true;
            _runId++;
            _overlayTarget = selected;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            int observations = 0;
            bool sampled = false;
            while (clock.Elapsed < TimeSpan.FromSeconds(10) && observations < 6)
            {
                await Task.Delay(135);
                if (!WindowCatalog.TryGetWindow(hwnd, out var current) || current.ProcessId != pid || current.Title != title)
                    throw new InvalidOperationException("The selected window changed.");
                var previous = _frame?.Revision;
                await TickAsync();
                if (_frame is not { } sample || sample.Revision == previous || sample.Target.ProcessId != pid ||
                    sample.Target.WindowTitle != title || !CurrentOverlayObservation(sample, DateTimeOffset.UtcNow)) continue;
                if (_update.RawScene != VisionScene.Relics) throw new InvalidOperationException("The current screen is not Relic Rites.");
                if (_update.StableScene != VisionScene.Relics) continue;
                _gameOverlayMode = true;
                UpdateOverlay(sample);
                var card = GameCard(true);
                if (card.Rite is not { } hint) continue;
                var foreground = DesktopNative.GetForegroundWindow() == hwnd;
                var shown = _overlay.VisibleCard?.Rite == hint;
                File.AppendAllText(report, $"{clock.ElapsedMilliseconds}ms  frame={sample.Revision}  {sample.Width}x{sample.Height}  " +
                    $"slot={_relicObservation?.Slot}  {hint.Area}  {hint.Action}  {hint.Reason}  {hint.Next}  foreground={foreground}  displayed={shown}\n");
                if (foreground && !shown || shown && !foreground) throw new InvalidOperationException("Visibility did not match the foreground.");
                if (snapshot && !sampled)
                {
                    // Pair the first analyzed image with its actual OCR, including an undecidable picker.
                    sampled = true;
                    Directory.CreateDirectory(root);
                    var encoder = new PngBitmapEncoder();
                    encoder.Frames.Add(BitmapFrame.Create(Bitmap(sample)));
                    using var file = File.Create(Path.Combine(root, "source.png"));
                    encoder.Save(file);
                    File.WriteAllText(Path.Combine(root, "observation.json"), System.Text.Json.JsonSerializer.Serialize(new
                    {
                        sample.Revision, sample.CapturedAt, observed = _relicObservation,
                        lines = _document?.Lines, hint
                    }));
                    File.AppendAllText(report, $"Source: {Path.GetFileName(root)}  frame={sample.Revision}\n");
                }
                if (snapshot && observations == 0 && (_relicStable || _relicObservation?.IsDepthSlot == true))
                    DrawRitePreview(Bitmap(sample), card, Path.ChangeExtension(report, ".png"), sample.Width, sample.Height);
                if (_relicStable || _relicObservation?.IsDepthSlot == true) observations++;
            }
            if (observations < 2 || _settings.Opening != null) throw new InvalidOperationException("No stable ritual decision, or unexpected equipment state.");
            File.AppendAllText(report, $"PASS {observations} observations. Isolated collection size {_openingRelics.Read().Owned.Length}.\n");
        }
        finally { Disconnect(); }
    }

    // Private opt-in replay. Two simulated readings per supplied image exercise
    // the live comparison gates and WPF layout without touching a real collection.
    internal async Task RunRiteWalkthroughAsync(string[] files, string report)
    {
        int layout = files.FirstOrDefault() switch
        {
            "--width-1280" => 1280, "--width-1366" => 1366, "--width-1600" => 1600, "--width-1920" => 1920, _ => 0
        };
        if (layout > 0) files = files[1..];
        if (files.Length is < 1 or > 24) throw new ArgumentException("Provide 1–24 relic reference filenames.");
        var root = Path.Combine(Path.GetDirectoryName(report)!, layout == 0 ? "rite-walkthrough" : "rite-layout-" + layout);
        Directory.CreateDirectory(root);
        BeginReplayCollection(Path.Combine(root, "runs", Guid.NewGuid().ToString("N")));
        LoadRelicReader();
        if (_relicReader == null) throw new InvalidOperationException(_relicLoadGap);
        _timer.Stop();
        _settings = new LiveSettings { Character = "铁眼", Nightlord = "三头野兽", TeamPlay = false, AutoRole = true };
        _state.Text = "本机回放";
        _status.Text = "";
        _party.ManualTeam = false;
        _offers = null;
        Width = layout is > 0 and <= 1366 ? 990 : 1280;
        Height = layout is > 0 and <= 1366 ? 620 : 790;
        RefreshExpedition();
        SavePlayPreview(Path.Combine(root, "start.png"));
        File.WriteAllText(report, "Private OCR and WPF replay. Frame intervals are simulated.\n");
        long revision = 0;
        for (var index = 0; index < files.Length; index++)
        {
            var name = files[index];
            if (Path.GetFileName(name) != name || !name.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Expected a private reference PNG filename.");
            using var stream = File.OpenRead(Path.Combine(RepositoryPaths.FindRoot(), "local", "validation", "relic-reference", name));
            BitmapSource input = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            if (layout > 0)
            {
                double ratio = (double)layout/input.PixelWidth;
                input = new TransformedBitmap(input, new ScaleTransform(ratio, ratio));
            }
            var bitmap = new FormatConvertedBitmap(input, PixelFormats.Bgra32, null, 0);
            int w = bitmap.PixelWidth, h = bitmap.PixelHeight;
            var bytes = new byte[checked(w*h*4)];
            bitmap.CopyPixels(bytes,w*4,0);
            _boundTarget = new CaptureIdentity("ritual-fixture", "fixture", Environment.ProcessId, w, h);
            var sample = new PixelFrame(w, h, w*4, bytes, revision+1, DateTimeOffset.UtcNow, _boundTarget);
            var profile = CurrentProfile();
            var doc = await LiveOcrPipeline.ReadAsync(_ocr, sample, profile, _catalog, "zh-Hans-CN", _shutdown.Token, _relicReader, index > 0);
            var scene = VisionCoordinator.Classify(sample, doc.Lines, profile);
            if (scene != VisionScene.Relics) throw new InvalidDataException(name + " was classified as " + scene);
            var now = DateTimeOffset.UtcNow;
            for (int vote = 0; vote < 2; vote++)
            {
                var at = now.AddMilliseconds((vote-1)*200);
                _frame = new(w, h, w*4, bytes, ++revision, at, _boundTarget);
                _document = doc with { FrameRevision = revision, CapturedAt = at };
                _update = new() { RawScene = scene, StableScene = scene, FrameRevision = revision, Accepted = true };
                ObserveRelics();
            }
            var card = GameCard(true);
            var hint = card.Rite ?? throw new InvalidDataException("Expected a ritual hint for " + name + ": " + card.Body);
            if (_settings.Opening != null) throw new InvalidOperationException("Visiting a detail confirmed equipment.");
            var prefix = Path.Combine(root, (index+1).ToString("00"));
            var settings = RunSettings();
            _board!.Render(settings, BuildGuide.Rank(settings, []), [], null, card);
            SavePlayPreview(prefix + "-board.png");
            DrawRitePreview(bitmap, card, prefix + ".png", w, h);
            if (layout == 0) DrawRitePreview(bitmap, card, prefix + "-720.png", 1280, 720);
            File.AppendAllText(report, $"{index+1} {name}  {hint.Area} #{_relicObservation?.Slot} {_relicObservation?.Name} | " +
                $"{hint.Action} | {hint.Reason} | {hint.Next} | {string.Join("/", hint.Cells.Select(c => c.Label))} | " +
                $"seen={_openingRelics.Read().Owned.Length} confirmed={settings.Opening != null} " +
                $"{w}x{h} {_relicObservation?.Gap}\n");
            _ocr.Reset();
        }
        _update = new() { RawScene = VisionScene.Unknown };
        ObserveRelics();
        if (_riteVisit.Slots.Any(i => i != null) || _relicStable || _currentRiteItem != null || _visibleRite != null)
            throw new InvalidOperationException("A stale comparison survived leaving the menu.");
    }

    private static void DrawRitePreview(BitmapSource source, GameOverlayCard card, string file, int width, int height)
    {
        var surface = new Grid { Width = width, Height = height };
        surface.Children.Add(new Image { Source = source, Stretch = Stretch.Fill });
        var drawing = new LiveOverlay.LiveOverlayDrawing();
        drawing.Update(null, [], null, card, 1, .94, OverlayCorner.RightTop);
        surface.Children.Add(drawing);
        surface.Measure(new Size(width, height));
        surface.Arrange(new Rect(0, 0, width, height));
        surface.UpdateLayout();
        var shot = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        shot.Render(surface);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(shot));
        using var output = File.Create(file);
        encoder.Save(output);
    }
}
