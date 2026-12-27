using System.Collections.Immutable;

namespace NightreignCompanion.Vision;

public sealed record CaptureIdentity(string TargetId, string WindowTitle, int ProcessId, int ClientWidth, int ClientHeight, long Generation = 1);
public readonly record struct NormalizedPoint(double X, double Y)
{
    public bool IsValid => double.IsFinite(X) && double.IsFinite(Y) && X is >= 0 and <= 1 && Y is >= 0 and <= 1;
}
public readonly record struct NormalizedRect(double X, double Y, double Width, double Height)
{
    public bool IsValid => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Width) && double.IsFinite(Height) && X >= 0 && Y >= 0 && Width > 0 && Height > 0 && X + Width <= 1.0000001 && Y + Height <= 1.0000001;
    public bool Contains(NormalizedPoint point) => point.X >= X && point.Y >= Y && point.X <= X + Width && point.Y <= Y + Height;
    public NormalizedPoint Center => new(X + Width / 2, Y + Height / 2);
    public static NormalizedRect FullFrame => new(0, 0, 1, 1);
}

/// <summary>Owns a defensive BGRA snapshot, independent of a disposed capture surface.</summary>
public sealed class PixelFrame
{
    private readonly byte[] _bgra;
    public int Width { get; }
    public int Height { get; }
    public int Stride { get; }
    public ReadOnlyMemory<byte> Bgra => _bgra;
    public long Revision { get; }
    public DateTimeOffset CapturedAt { get; }
    public CaptureIdentity Target { get; }
    public PixelFrame(int width, int height, int stride, byte[] bgra, long revision, DateTimeOffset capturedAt, CaptureIdentity target)
    {
        ArgumentNullException.ThrowIfNull(bgra); ArgumentNullException.ThrowIfNull(target);
        if (width is < 1 or > 16384 || height is < 1 or > 16384 || stride < (long)width * 4 || (long)stride * height > 268_435_456 || bgra.LongLength != (long)stride * height || revision < 1)
            throw new ArgumentException("Invalid frame dimensions, stride, buffer, or revision.");
        if (target.ClientWidth != width || target.ClientHeight != height || target.Generation < 1 || string.IsNullOrWhiteSpace(target.TargetId))
            throw new ArgumentException("Frame must match its capture identity and dimensions.");
        Width = width; Height = height; Stride = stride; _bgra = [.. bgra]; Revision = revision; CapturedAt = capturedAt; Target = target;
    }
}

public sealed record OcrLine(string Text, NormalizedRect Bounds, double? Confidence = null);
public sealed record OcrDocument(CaptureIdentity Target, long FrameRevision, DateTimeOffset CapturedAt, ImmutableArray<OcrLine> Lines, long ProfileRevision = 1);
public enum VisionScene { Unknown, Gameplay, Map, Loot, Inventory, Results, Relics }

public sealed record SceneAnchor
{
    public VisionScene Scene { get; init; }
    public NormalizedRect Region { get; init; } = NormalizedRect.FullFrame;
    public ImmutableArray<string> Keywords { get; init; } = [];
    public int MinimumHits { get; init; } = 1;
    public bool ExactLine { get; init; }
}
public sealed record InventoryRegion(string SlotId, NormalizedRect NameRegion, NormalizedRect? AffixRegion = null);
public sealed record HeaderTemplate
{
    public NormalizedRect Region { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public ImmutableArray<byte> Grayscale { get; init; } = [];
    public double MinimumCorrelation { get; init; } = .97;
    public string TrainingIdentity { get; init; } = "";
}
public sealed record SceneProfile
{
    public string Id { get; init; } = "";
    public long Revision { get; init; } = 1;
    public int StableFrames { get; init; } = 3;
    public int CloseStableFrames { get; init; } = 2;
    public int SelectionStableFrames { get; init; } = 2;
    public double MaximumAgeSeconds { get; init; } = 2;
    public double MinimumFrameSpacingSeconds { get; init; } = .05;
    public double? MinimumOcrConfidence { get; init; }
    public ImmutableArray<SceneAnchor> Anchors { get; init; } = [];
    public NormalizedRect SelectedItemNameRegion { get; init; } = NormalizedRect.FullFrame;
    public NormalizedRect? SelectedItemAffixRegion { get; init; }
    public NormalizedRect? LootItemNameRegion { get; init; }
    public NormalizedRect? LootItemAffixRegion { get; init; }
    public NormalizedRect? InventoryItemNameRegion { get; init; }
    public NormalizedRect? InventoryItemAffixRegion { get; init; }
    public ImmutableArray<InventoryRegion> InventoryRegions { get; init; } = [];
    public bool RecognizeEquipmentComparison { get; init; }
    public bool IsEquipmentComparison(ImmutableArray<OcrLine> lines)
    {
        if (!RecognizeEquipmentComparison) return false;
        bool Caption(NormalizedRect area, string text, bool exact = false) => lines.Any(line => area.Contains(line.Bounds.Center)
            && (exact ? ItemCatalog.Normalize(line.Text) == text : ItemCatalog.Normalize(line.Text).Contains(text, StringComparison.Ordinal)));
        return Caption(new(.39,.14,.17,.08), "装备中", true) && Caption(new(0,.84,.42,.15), "返回")
            && (Caption(new(.70,.29,.2,.11), "攻击") || Caption(new(.70,.29,.2,.11), "异常状态"));
    }
    public static bool HasOrbTitle(ImmutableArray<OcrLine> lines) => lines.Any(l =>
        ItemCatalog.Normalize(l.Text) is "潜在能力" or "潜在力量" or "DORMANTPOWER");

    // An orb may list several reward names. Limit automatic selection to the
    // detail column immediately above its single attack/status pair.
    private static (NormalizedRect Name, NormalizedRect? Affix)? OrbPanel(ImmutableArray<OcrLine> lines)
    {
        var attacks = lines.Where(l => ItemCatalog.Normalize(l.Text) is "攻击" or "ATTACK").ToArray();
        if (attacks.Length != 1) return null;
        var attack = attacks[0].Bounds;
        var status = lines.FirstOrDefault(l => ItemCatalog.Normalize(l.Text) is "异常状态" or "STATUSAILMENTS"
            && Math.Abs(l.Bounds.X - attack.X) < .02 && l.Bounds.Y > attack.Y && l.Bounds.Y-attack.Y < .065);
        if (status is null) return null;
        var row = status.Bounds.Y-attack.Y;
        if (row < .014 || attack.Y < row*1.4) return null;
        var left = Math.Max(0,attack.X-.009);
        var width = Math.Min(.23,1-left);
        var name = new NormalizedRect(left,attack.Y-row*1.32,width,row*1.25);
        var top = status.Bounds.Y+status.Bounds.Height;
        return (name, top < .98 ? new NormalizedRect(left,top,width,Math.Min(.20,1-top)) : null);
    }

    public SceneAnchor? GroundPrompt { get; init; }
    public (NormalizedRect Name, NormalizedRect? Affix) DetailRegions(VisionScene scene, ImmutableArray<OcrLine> lines)
    {
        if (scene == VisionScene.Inventory && IsEquipmentComparison(lines))
            return (new(.705,.273,.23,.041), null);
        if (scene == VisionScene.Inventory)
            return (InventoryItemNameRegion ?? SelectedItemNameRegion, InventoryItemAffixRegion ?? SelectedItemAffixRegion);
        var name = LootItemNameRegion ?? SelectedItemNameRegion;
        var affix = LootItemAffixRegion ?? SelectedItemAffixRegion;
        if (scene == VisionScene.Loot && HasOrbTitle(lines))
        {
            var panel = OrbPanel(lines);
            return (name == NormalizedRect.FullFrame && panel.HasValue ? panel.Value.Name : name, affix ?? panel?.Affix);
        }
        if (GroundPrompt is { } prompt && lines.Any(line => prompt.Region.Contains(line.Bounds.Center)
            && prompt.Keywords.Any(word => ItemCatalog.Normalize(line.Text).Contains(ItemCatalog.Normalize(word), StringComparison.Ordinal))))
            return (name == NormalizedRect.FullFrame ? new(.18,.38,.13,.037) : name, affix ?? new NormalizedRect(.157,.57,.075,.03));
        return (name, affix);
    }
    public ImmutableArray<HeaderTemplate> MapControls { get; init; } = [];
    public HeaderTemplate? MapHeaderTemplate { get; init; }
}

public sealed record TextEvidence(string Text, NormalizedRect Bounds, double? Confidence);
public sealed record ObservedAffix(string CatalogId, string Name, TextEvidence Evidence);
public sealed record ObservedWeapon
{
    public string? CatalogId { get; init; }
    public string DisplayName { get; init; } = "";
    public string? WeaponFamily { get; init; }
    public bool AliasVerified { get; init; }
    public bool NameHumanConfirmed { get; init; }
    public string? VisibleUpgradeSuffix { get; init; }
    public string? CatalogBuild { get; init; }
    public string CatalogFingerprint { get; init; } = "";
    public ImmutableArray<string> PossibleCatalogIds { get; init; } = [];
    public ImmutableArray<ObservedAffix> VisibleAffixes { get; init; } = [];
    public ImmutableArray<TextEvidence> UnknownAffixText { get; init; } = [];
    public ImmutableArray<TextEvidence> NameEvidence { get; init; } = [];
    public ImmutableArray<string> Gaps { get; init; } = [];
    public CaptureIdentity Target { get; init; } = new("", "", 0, 0, 0);
    public long FrameRevision { get; init; }
    public DateTimeOffset CapturedAt { get; init; }
    public string Fingerprint { get; init; } = "";
    public bool IsResolved => CatalogId is not null && AliasVerified;
    public bool CompleteInventoryCoverage => false;
    public bool CompleteAffixCoverage => false;
}
public sealed record InventorySlotObservation(string SlotId, ObservedWeapon? Observed, ObservedWeapon? Confirmed)
{
    public ObservedWeapon? Effective => Confirmed ?? Observed;
    public bool HasConflict => Confirmed is not null && Observed is not null && Confirmed.Fingerprint != Observed.Fingerprint;
}
public sealed record VisionUpdate
{
    public bool Accepted { get; init; }
    public VisionScene RawScene { get; init; }
    public VisionScene StableScene { get; init; }
    public bool MapIsOpen { get; init; }
    public bool SuppressOverlay { get; init; } = true;
    public bool ShouldOpenLootAdvice { get; init; }
    public string? LootOccurrenceId { get; init; }
    public ObservedWeapon? SelectedWeapon { get; init; }
    public string? ConfirmedInventorySlot { get; init; }
    public ImmutableArray<InventorySlotObservation> Inventory { get; init; } = [];
    public ImmutableArray<string> Notes { get; init; } = [];
    public long FrameRevision { get; init; }
}
