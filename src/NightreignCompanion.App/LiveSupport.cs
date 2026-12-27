using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using NightreignCompanion.Capture;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed record LiveSettings
{
    public int Version { get; init; } = 1;
    public string MapKeywords { get; init; } = "地图|MAP";
    public string LootKeywords { get; init; } = "获得|丢弃|捡拾道具|PICK UP";
    public string InventoryKeywords { get; init; } = "装备|持有武器|EQUIPMENT|INVENTORY";
    public NormalizedRect MapRegion { get; init; } = new(.080, .114, .045, .037);
    public NormalizedRect LootRegion { get; init; } = NormalizedRect.FullFrame;
    public NormalizedRect InventoryRegion { get; init; } = new(.08, .115, .10, .033);
    public NormalizedRect LootNameRegion { get; init; } = NormalizedRect.FullFrame;
    public NormalizedRect InventoryNameRegion { get; init; } = new(.378, .272, .18, .042);
    public NormalizedRect? LootAffixRegion { get; init; }
    public NormalizedRect? InventoryAffixRegion { get; init; }
    public NormalizedRect? InventoryListRegion { get; init; }
    public int InventoryColumns { get; init; } = 3;
    public bool AutoRole { get; init; } = true;
    public string Character { get; init; } = "追踪者";
    public string PreferredFamily { get; init; } = "";
    public string CombatStyle { get; init; } = "稳健";
    public string RouteFocus { get; init; } = "auto";
    // Only user preferences persist. Nightlord, manual confirmations and pins belong to this run.
    [System.Text.Json.Serialization.JsonIgnore] public string Nightlord { get; init; } = "";
    [System.Text.Json.Serialization.JsonIgnore] public string ManualCounter { get; init; } = "";
    [System.Text.Json.Serialization.JsonIgnore] public string PreferredBuild { get; init; } = "";
    [System.Text.Json.Serialization.JsonIgnore] public bool BuildLocked { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public string CollectionBuild { get; init; } = "";
    [System.Text.Json.Serialization.JsonIgnore] public ImmutableHashSet<string> Kit { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore] public ImmutableHashSet<string> PassiveNames { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore] public OpeningChecklist? Checklist { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public ConfirmedOpening? Opening { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public bool TeamPlay { get; init; } = true;
    internal bool PartyKnown { get; init; } = true; // Explicit simulations have a selected size.
    internal bool GaolAgreed { get; init; }
    internal ImmutableHashSet<string> OpeningTraits => Opening?.Role == Character ? Opening.Traits : [];
    [System.Text.Json.Serialization.JsonIgnore] public int? CurrentLevel { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public int? LevelOverride { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public int? LevelTarget { get; init; }
    public string CandidateContext { get; init; } = "unknown";
    public double OverlayScale { get; init; } = 1;
    public double OverlayOpacity { get; init; } = .92;
    public OverlayCorner OverlayCorner { get; init; } = OverlayCorner.RightTop;
    public string? Language { get; init; }
    public ImmutableArray<AliasBinding> Bindings { get; init; } = [];

    private static readonly SceneAnchor GroundPickup = new() { Scene = VisionScene.Loot, Region = new(.483,.799,.06,.035), Keywords = ["捡拾道具", "拾取道具", "PICK UP"] };

    internal SceneProfile Profile(long revision, HeaderTemplate? header = null) => new()
    {
        Id = "local-game-screen-pilot", Revision = revision, StableFrames = 2, SelectionStableFrames = 2, CloseStableFrames = 2,
        MaximumAgeSeconds = 2.5, MinimumFrameSpacingSeconds = .1,
        Anchors = [new() { Scene = VisionScene.Relics, Region = RelicScreenReader.TitleRegion, Keywords = ["遗物仪式", "遺物儀式", "RELIC RITES"], ExactLine = true }, new() { Scene = VisionScene.Map, Region = MapRegion == new NormalizedRect(.084,.121,.031,.026) ? new(.080,.114,.045,.037) : MapRegion, Keywords = Words(MapKeywords), ExactLine = true },
            new() { Scene = VisionScene.Loot, Region = LootRegion, Keywords = LootRegion == NormalizedRect.FullFrame && Words(LootKeywords).Any(w => w != "丢弃") ? [.. Words(LootKeywords).Where(w => w != "丢弃")] : Words(LootKeywords) },
            new() { Scene = VisionScene.Loot, Region = NormalizedRect.FullFrame, Keywords = ["潜在能力","潜在力量","DORMANT POWER"], ExactLine = true },
            GroundPickup,
            new() { Scene = VisionScene.Inventory, Region = InventoryRegion, Keywords = Words(InventoryKeywords), ExactLine = true },
            new() { Scene = VisionScene.Inventory, Region = new(0, .84, .55, .16), Keywords = ["替换", "详细信息"], MinimumHits = 2 },
            new() { Scene = VisionScene.Inventory, Region = new(0, .84, .55, .16), Keywords = ["关闭", "详细信息"], MinimumHits = 2 },
            new() { Scene = VisionScene.Map, Region = new(.7, .82, .29, .17), Keywords = ["切换图钉"] },
            new() { Scene = VisionScene.Map, Region = new(.084,.121,.031,.026), Keywords = ["地图","MAP"], ExactLine = true },
            new() { Scene = VisionScene.Results, Region = new(.07, .035, .045, .045), Keywords = ["战果", "RESULTS"], ExactLine = true }],
        LootItemNameRegion = LootNameRegion, InventoryItemNameRegion = InventoryNameRegion,
        LootItemAffixRegion = LootAffixRegion, InventoryItemAffixRegion = InventoryAffixRegion,
        RecognizeEquipmentComparison = true, GroundPrompt = GroundPickup, MapHeaderTemplate = header
    };
    internal static ImmutableArray<string> Words(string value) => [.. value.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)];
    internal static string PathOnDisk => Path.Combine(RepositoryPaths.FindRoot(), "local", "settings", "live-pilot.json");
    internal static string? LoadWarning { get; private set; }
    internal static LiveSettings Load()
    {
        try
        {
            LoadWarning = null;
            if (!File.Exists(PathOnDisk)) return new();
            if (new FileInfo(PathOnDisk).Length > 100_000) throw new ArgumentException("识别设置超过大小限制。");
            var settings = JsonSerializer.Deserialize<LiveSettings>(File.ReadAllText(PathOnDisk));
            if (settings is null || settings.Version != 1 || settings.Bindings.IsDefault || settings.CandidateContext is not ("unknown" or "ground" or "shop" or "orb")) throw new ArgumentException("识别设置版本或内容无效。");
            if (settings.CombatStyle is not ("稳健" or "大剑" or "跳跃攻击" or "翻滚攻击" or "防御反击" or "施法")) throw new ArgumentException("常用出手设置无效。");
            VisionCoordinator.ValidateProfile(settings.Profile(1));
            GameOverlayPresentation.Validate(settings.OverlayScale, settings.OverlayOpacity, settings.OverlayCorner);
            return settings;
        }
        catch (Exception ex) when (ex is IOException or JsonException or ArgumentException or UnauthorizedAccessException)
        {
            LoadWarning = "识别设置未加载，使用默认值。" + ex.Message;
            try { if (File.Exists(PathOnDisk)) { File.Copy(PathOnDisk, PathOnDisk + ".invalid-" + Guid.NewGuid().ToString("N"), false); LoadWarning += " 原文件已保留副本。"; } }
            catch (Exception copy) when (copy is IOException or UnauthorizedAccessException) { LoadWarning += " 原文件暂时无法复制。"; }
            return new();
        }
    }
    [System.Text.Json.Serialization.JsonIgnore] internal bool Temporary { get; init; }
    internal void Save()
    {
        if (Temporary) return;
        Directory.CreateDirectory(Path.GetDirectoryName(PathOnDisk)!);
        var temporary = PathOnDisk + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temporary, PathOnDisk, true);
    }
}
internal sealed record AliasBinding(string ItemId, string VisibleName);
internal sealed record LiveOwned(ObservedWeapon Weapon, string Position, string? SlotId = null, DateTimeOffset? PositionConfirmedAt = null, bool ConfirmedFire = false, string ConfirmedInitial = "")
{
    [System.Text.Json.Serialization.JsonIgnore] internal ImmutableHashSet<string> Techniques { get; init; } = [];
    internal LiveOwned WithTechnique(string technique, bool present) => this with
    {
        Techniques = present ? Techniques.Add(technique) : Techniques.Remove(technique)
    };
}
internal sealed record LiveMark(string Name, NormalizedPoint Point, bool Hidden = false, bool LandmarkOnly = false, bool Meeting = false);

/// <summary>Small local landmark patches exist only in RAM. No captured pixels are persisted.</summary>
internal sealed class MapPatchTracker
{
    private sealed record Patch(string Id, NormalizedPoint Point, double Width, double Height, double[] Values);
    private ImmutableArray<Patch> _patches = [];
    private CaptureIdentity? _target;
    internal MapViewLandmarks? ReferenceLandmarks { get; private set; }
    internal bool HasReference => !_patches.IsEmpty;
    internal MapPatchTracker Clone() => new() { _patches = _patches, _target = _target, ReferenceLandmarks = ReferenceLandmarks };
    internal void CopyFrom(MapPatchTracker source) { _patches = source._patches; _target = source._target; ReferenceLandmarks = source.ReferenceLandmarks; }
    internal void Clear() { _patches = []; _target = null; ReferenceLandmarks = null; }
    internal void Train(PixelFrame frame, ImmutableArray<MapAnchor> anchors)
    {
        var patches = ImmutableArray.CreateBuilder<Patch>();
        foreach (var anchor in anchors)
        {
            var width = Math.Clamp(44d / frame.Width, .015, .06); var height = Math.Clamp(44d / frame.Height, .02, .08);
            if (anchor.CapturedPoint.X < width || anchor.CapturedPoint.X > 1 - width || anchor.CapturedPoint.Y < height || anchor.CapturedPoint.Y > 1 - height)
                throw new InvalidOperationException("校准地标太靠近画面边缘，请选择地图内部的图标或纹理。");
            var values = Sample(frame, anchor.CapturedPoint, width, height);
            var mean = values.Average(); var variance = values.Sum(value => (value - mean) * (value - mean)) / values.Length;
            if (variance < .00025) throw new InvalidOperationException("此地标纹理太少，请选择清楚的图标或地形交界。");
            patches.Add(new(anchor.Id, anchor.CapturedPoint, width, height, values));
        }
        ReferenceLandmarks = MapViewLandmarks.Read(frame); _target = frame.Target; _patches = patches.ToImmutable();
    }
    internal ImmutableArray<TrackedMapAnchor> Track(PixelFrame frame)
    {
        if (_target != frame.Target || _patches.IsEmpty) return [];
        var found = ImmutableArray.CreateBuilder<TrackedMapAnchor>();
        foreach (var patch in _patches)
        {
            var best = double.MaxValue; var second = double.MaxValue; var center = patch.Point;
            // Reference-position matching is deliberate: any view change suppresses the old transform.
            for (var dy = -12; dy <= 12; dy += 3)
            for (var dx = -12; dx <= 12; dx += 3)
            {
                var point = new NormalizedPoint(patch.Point.X + (double)dx / frame.Width, patch.Point.Y + (double)dy / frame.Height);
                var score = Error(Sample(frame, point, patch.Width, patch.Height), patch.Values);
                if (score < best) { second = best; best = score; center = point; }
                else second = Math.Min(second, score);
            }
            if (best > .008 || Correlation(Sample(frame, center, patch.Width, patch.Height), patch.Values) < .96 || (second - best < .000001 && best > .000001)) return [];
            found.Add(new(patch.Id, center));
        }
        return found.ToImmutable();
    }
    private static double Error(double[] left, double[] right)
    { double total = 0; for (var i = 0; i < left.Length; i++) total += (left[i] - right[i]) * (left[i] - right[i]); return total / left.Length; }
    private static double Correlation(double[] left, double[] right)
    {
        var aMean = left.Average(); var bMean = right.Average(); double total = 0, aTotal = 0, bTotal = 0;
        for (var index = 0; index < left.Length; index++) { var a = left[index] - aMean; var b = right[index] - bMean; total += a * b; aTotal += a * a; bTotal += b * b; }
        return aTotal < 1e-9 || bTotal < 1e-9 ? -1 : total / Math.Sqrt(aTotal * bTotal);
    }
    private static double[] Sample(PixelFrame frame, NormalizedPoint center, double width, double height)
    {
        var result = new double[256]; var pixels = frame.Bgra.Span;
        for (var y = 0; y < 16; y++)
        for (var x = 0; x < 16; x++)
        {
            var px = Math.Clamp((int)((center.X + ((x + .5) / 16 - .5) * width) * frame.Width), 0, frame.Width - 1);
            var py = Math.Clamp((int)((center.Y + ((y + .5) / 16 - .5) * height) * frame.Height), 0, frame.Height - 1);
            var offset = py * frame.Stride + px * 4;
            result[y * 16 + x] = (.114 * pixels[offset] + .587 * pixels[offset + 1] + .299 * pixels[offset + 2]) / 255;
        }
        return result;
    }
}

internal sealed partial class LiveOverlay : Window
{
    private readonly LiveOverlayDrawing _drawing = new();
    internal GameOverlayCard? VisibleCard => IsVisible ? _drawing.Card : null;
    internal LiveOverlay()
    {
        Title = "NightreignCompanion 实机叠加";
        AllowsTransparency = true; Background = Brushes.Transparent; WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize; ShowActivated = false; ShowInTaskbar = false; Topmost = true;
        Focusable = false; IsHitTestVisible = false; Content = _drawing;
        SourceInitialized += (_, _) =>
        {
            NativeWindow.ApplyOverlayStyles(this);
            _ = NativeWindow.SetWindowDisplayAffinity(new WindowInteropHelper(this).Handle, 0x11);
        };
    }
    internal void Present(PhysicalRect bounds, GeometryProjection? geometry, ImmutableArray<LiveMark> marks, string? advice, GameOverlayCard? card = null, double scale = 1, double opacity = .92, OverlayCorner corner = OverlayCorner.RightTop)
    {
        GameOverlayPresentation.Validate(scale, opacity, corner);
        _drawing.Update(geometry, marks, advice, card, scale, opacity, corner);
        var handle = new WindowInteropHelper(this).EnsureHandle();
        var dpi = NativeWindow.GetDpiForWindow(handle); if (dpi == 0) dpi = 96;
        Left = bounds.X * 96d / dpi; Top = bounds.Y * 96d / dpi; Width = bounds.Width * 96d / dpi; Height = bounds.Height * 96d / dpi;
        if (!IsVisible) Show(); NativeWindow.ApplyOverlayStyles(this);
        _ = NativeWindow.SetWindowPos(handle, new nint(-1), bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x0010 | 0x0040);
    }
    internal sealed partial class LiveOverlayDrawing : FrameworkElement
    {
        private GeometryProjection? _geometry; private ImmutableArray<LiveMark> _marks = []; private string? _advice;
        private GameOverlayCard? _card; private double _scale = 1, _opacity = .92; private OverlayCorner _corner;
        internal GameOverlayCard? Card => _card;
        internal void Update(GeometryProjection? geometry, ImmutableArray<LiveMark> marks, string? advice, GameOverlayCard? card, double scale, double opacity, OverlayCorner corner)
        { _geometry = geometry; _marks = marks; _advice = advice; _card = card; _scale = scale; _opacity = opacity; _corner = corner; InvalidateVisual(); }
        protected override void OnRender(DrawingContext dc)
        {
            if (ActualWidth < 1 || ActualHeight < 1) return;
            Point P(NormalizedPoint point) => new(point.X * ActualWidth, point.Y * ActualHeight);
            if (_card is { Rite: { } hint } rite)
            {
                DrawRite(dc, rite, hint);
                return;
            }
            if (_card is { Placement: OverlayPlacement.Equipment } equipment)
            {
                DrawInventoryAdvice(dc, equipment);
                return;
            }
            if (_card is { Pin: not null } or { Placement: OverlayPlacement.Field })
            {
                DrawFieldPin(dc, _card.Pin, _card.Placement == OverlayPlacement.Field ? _card : null);
                return;
            }
            if (_card is { Route: not null } route)
            {
                DrawItinerary(dc,route);
                return;
            }
            if (_geometry is { IsValid: true })
            {
                foreach (var segment in _geometry.Segments)
                { dc.DrawLine(new Pen(Palette.Brush("#A012263B"), 7), P(segment.Start), P(segment.End)); dc.DrawLine(new Pen(Palette.Blue, 2.4), P(segment.Start), P(segment.End)); }
                for (var index = 0; index < _marks.Length; index++)
                {
                    if (!MapViewLandmarks.Panel.Contains(_marks[index].Point) && (_card?.Title.StartsWith("主线 · ", StringComparison.Ordinal) == true || _marks[index].Point.IsValid == false)) continue;
                    var p = P(_marks[index].Point); dc.DrawEllipse(Palette.Background, new Pen(index == 0 ? Palette.Gold : Palette.Blue, 2), p, 12, 12);
                    Text(dc, index == 0 ? "起" : index.ToString(CultureInfo.InvariantCulture), p.X - 5, p.Y - 9, 13, 40);
                }
                Text(dc, _card?.Title.StartsWith("主线 · ", StringComparison.Ordinal) == true ? "下一站方向" : "本局已确认地标连线", 20, 20, 13, 350);
            }
            if (_card is not null)
            {
                var rect = GameOverlayPresentation.CardBounds(ActualWidth, ActualHeight, _scale, _corner, _card.Placement, _card.DetailBottom);
                dc.PushClip(new RectangleGeometry(rect)); dc.PushOpacity(_opacity);
                dc.DrawRoundedRectangle(Palette.Background, new Pen(Palette.Line, 1), rect, 8, 8);
                dc.DrawRectangle(Palette.Blue, null, new Rect(rect.X, rect.Y + 12, 3, Math.Max(0, rect.Height - 24)));
                dc.Pop();
                var inline = _card.Placement is OverlayPlacement.RelicDetail or OverlayPlacement.RelicCandidate;
                var scale = inline ? Math.Min(_scale, rect.Height / 52) : Math.Min(_scale, Math.Min(rect.Width / 360, rect.Height / 174));
                if (inline && rect.Width >= 120 && rect.Height >= 20)
                {
                    var tactic = _card.Body.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? _card.Body;
                    var plan = _card.Detail.Split('\n')[0];
                    var vessel = _card.Title.Split(" · ").Skip(2).LastOrDefault();
                    CardText(dc, "建议 · " + tactic, rect.X + 10 * scale, rect.Y + 4 * scale, 15 * scale, rect.Width - 20 * scale, 1, Palette.Text);
                    CardText(dc, (vessel is null ? "配装" : vessel) + " · " + plan, rect.X + 10 * scale, rect.Y + 29 * scale, 13 * scale, rect.Width - 20 * scale, 1, Palette.Gold);
                }
                else if (_card.ExplainFirst && rect.Width >= 120 && rect.Height >= 70)
                {
                    var w = rect.Width - 32 * scale;
                    CardText(dc, _card.Title, rect.X + 16 * scale, rect.Y + 11 * scale, 14 * scale, w, 1, Palette.Blue);
                    var headline = TextHeight(_card.Body, 19 * scale, w, 2);
                    CardText(dc, _card.Body, rect.X + 16 * scale, rect.Y + 36 * scale, 19 * scale, w, 2, Palette.Gold);
                    var top = rect.Y + 44 * scale + headline;
                    CardText(dc, _card.Detail, rect.X + 16 * scale, top, 14 * scale, w, 4, Palette.Text);
                    if (top + TextHeight(_card.Detail, 14 * scale, w, 4) < rect.Y + 146 * scale)
                        CardText(dc, _card.Help, rect.X + 16 * scale, rect.Y + 149 * scale, 11 * scale, w, 1, Palette.Muted);
                }
                else if (rect.Width >= 120 && rect.Height >= 70)
                {
                    CardText(dc, _card.Title, rect.X + 16 * scale, rect.Y + 12 * scale, 14 * scale, rect.Width - 30 * scale, 1, Palette.Blue);
                    CardText(dc, _card.Body, rect.X + 16 * scale, rect.Y + 40 * scale, 17 * scale, rect.Width - 30 * scale, 2, Palette.Text);
                    CardText(dc, _card.Detail, rect.X + 16 * scale, rect.Y + 94 * scale, 12 * scale, rect.Width - 30 * scale, 2, Palette.Gold);
                    CardText(dc, _card.Help, rect.X + 16 * scale, rect.Y + 150 * scale, 11 * scale, rect.Width - 30 * scale, 1, Palette.Muted);
                }
                dc.Pop();
            }
            else if (!string.IsNullOrWhiteSpace(_advice))
            {
                var panelWidth = Math.Min(480, ActualWidth - 40);
                dc.DrawRoundedRectangle(Palette.Brush("#EB070A10"), new Pen(Palette.Line, 1), new Rect(ActualWidth - panelWidth - 20, 30, panelWidth, 180), 9, 9);
                Text(dc, _advice, ActualWidth - panelWidth - 4, 45, 16, panelWidth - 28);
            }
        }
        private void CardText(DrawingContext dc, string text, double x, double y, double size, double width, int lines, Brush brush)
        {
            var formatted = new FormattedText(text, CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), Math.Max(1, size), brush, VisualTreeHelper.GetDpi(this).PixelsPerDip)
            { MaxTextWidth = Math.Max(1, width), MaxLineCount = lines, Trimming = TextTrimming.CharacterEllipsis };
            dc.DrawText(formatted, new Point(x, y));
        }
        private void Text(DrawingContext dc, string text, double x, double y, double size, double width)
        {
            var formatted = new FormattedText(text, CultureInfo.GetCultureInfo("zh-CN"), FlowDirection.LeftToRight, new Typeface("Microsoft YaHei UI"), size, Palette.Text, VisualTreeHelper.GetDpi(this).PixelsPerDip)
            { MaxTextWidth = Math.Max(20, width), MaxLineCount = 7, Trimming = TextTrimming.CharacterEllipsis };
            dc.DrawText(formatted, new Point(x, y));
        }
    }
}
