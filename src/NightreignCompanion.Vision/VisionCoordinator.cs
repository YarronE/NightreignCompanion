using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;

namespace NightreignCompanion.Vision;

/// <summary>Serial coordinator. Callers must serialize Process/confirmation/target changes.</summary>
public sealed class VisionCoordinator
{
    private readonly SceneProfile _profile;
    private readonly ItemCatalog _catalog;
    private CaptureIdentity? _target;
    private long _lastRevision;
    private DateTimeOffset _lastAt;
    private DateTimeOffset _lastCountedAt;
    private VisionScene _candidate;
    private VisionScene _stable;
    private int _consecutive;
    private string _selectionFingerprint = "";
    private int _selectionFrames;
    private bool _lootArmed = true;
    private long _lootVisit;
    private readonly HashSet<string> _emittedLoot = new(StringComparer.Ordinal);
    private readonly HashSet<string> _acknowledgedLoot = new(StringComparer.Ordinal);
    private string? _confirmedPickupAwaitingClose;
    private int _confirmedPickupClosedFrames;
    private bool _confirmedPickupReadyForNextVisit;
    private ImmutableDictionary<string, InventorySlotObservation> _inventory = ImmutableDictionary<string, InventorySlotObservation>.Empty;
    private VisionUpdate _last = new();

    public VisionCoordinator(SceneProfile profile, ItemCatalog catalog)
    {
        ValidateProfile(profile); ArgumentNullException.ThrowIfNull(catalog);
        _profile = profile; _catalog = catalog;
    }
    public SceneProfile Profile => _profile;
    public CaptureIdentity? Target => _target;
    public void SetTarget(CaptureIdentity target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (target.Generation < 1 || target.ClientWidth < 1 || target.ClientHeight < 1 || string.IsNullOrWhiteSpace(target.TargetId)) throw new ArgumentException("Invalid capture identity.");
        if (_target == target) return;
        _target = target; Reset(clearInventory: true);
    }
    public VisionUpdate LoseSource(string reason = "画面来源已断开。")
    {
        _target = null; Reset(clearInventory: false); _last = new() { Notes = [reason] }; return _last;
    }
    private void Reset(bool clearInventory)
    {
        _lastRevision = 0; _lastAt = _lastCountedAt = default; _candidate = _stable = VisionScene.Unknown; _consecutive = 0;
        _selectionFrames = 0; _selectionFingerprint = ""; _lootArmed = true; _lootVisit = 0; _emittedLoot.Clear(); _acknowledgedLoot.Clear(); _last = new();
        _confirmedPickupAwaitingClose = null; _confirmedPickupClosedFrames = 0; _confirmedPickupReadyForNextVisit = false;
        if (clearInventory) _inventory = ImmutableDictionary<string, InventorySlotObservation>.Empty;
    }
    public VisionUpdate GetCurrent(DateTimeOffset now)
    {
        if (_lastRevision == 0 || now - _lastAt > TimeSpan.FromSeconds(_profile.MaximumAgeSeconds) || now < _lastAt - TimeSpan.FromSeconds(1))
            return _last with { Accepted = false, MapIsOpen = false, SuppressOverlay = true, ShouldOpenLootAdvice = false, Notes = _last.Notes.Add("画面已过期，暂停叠加路线与新建议。") };
        return _last with { Accepted = false, ShouldOpenLootAdvice = false };
    }

    /// <summary>Acknowledges an explicit human pickup confirmation; it does not change ownership.</summary>
    public bool ConfirmLootPickup(string occurrenceId) => ConfirmLootPickup(occurrenceId, DateTimeOffset.UtcNow);

    public bool ConfirmLootPickup(string occurrenceId, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(occurrenceId) || !_last.Accepted || _last.RawScene != VisionScene.Loot || _last.StableScene != VisionScene.Loot
            || _last.LootOccurrenceId != occurrenceId || _last.SelectedWeapon is null || _last.SelectedWeapon.Target != _target
            || now - _lastAt > TimeSpan.FromSeconds(_profile.MaximumAgeSeconds) || now < _lastAt - TimeSpan.FromSeconds(1)
            || !_emittedLoot.Contains(occurrenceId) || !_acknowledgedLoot.Add(occurrenceId)) return false;
        _confirmedPickupAwaitingClose = occurrenceId; _confirmedPickupClosedFrames = 0;
        return true;
    }

    public void ResetSelection()
    {
        _selectionFingerprint = "";
        _selectionFrames = 0;
    }

    public VisionUpdate Process(PixelFrame frame, OcrDocument ocr, DateTimeOffset now, string? inventorySlot = null)
    {
        ArgumentNullException.ThrowIfNull(frame); ArgumentNullException.ThrowIfNull(ocr);
        VisionUpdate Reject(string reason)
        {
            ResetSelection();
            _last = new() { StableScene = _stable, Inventory = SnapshotInventory(), Notes = [reason], FrameRevision = frame.Revision };
            return _last;
        }
        if (_target is null || frame.Target != _target || ocr.Target != _target) return Reject("画面或 OCR 来自不同窗口/尺寸/捕获代次，已丢弃。");
        if (ocr.ProfileRevision != _profile.Revision || ocr.FrameRevision != frame.Revision || ocr.CapturedAt != frame.CapturedAt) return Reject("OCR 配置或帧版本不匹配，已丢弃。");
        if (frame.Revision <= _lastRevision || frame.CapturedAt < _lastAt) return Reject("较旧的 OCR 不得覆盖新状态。");
        if (now - frame.CapturedAt > TimeSpan.FromSeconds(_profile.MaximumAgeSeconds) || frame.CapturedAt - now > TimeSpan.FromSeconds(1)) return Reject("识别帧已过期或时钟异常，暂停路线。");
        if (ocr.Lines.IsDefault || ocr.Lines.Length > 4096 || ocr.Lines.Any(line => line is null || string.IsNullOrWhiteSpace(line.Text) || line.Text.Length > 4096 || !line.Bounds.IsValid || line.Confidence is { } confidence && (!double.IsFinite(confidence) || confidence is < 0 or > 1))) return Reject("OCR 行缺少有效文字、坐标或置信度。");
        if (_lastRevision != 0 && frame.CapturedAt - _lastAt > TimeSpan.FromSeconds(_profile.MaximumAgeSeconds))
        {
            _candidate = _stable = VisionScene.Unknown;
            _consecutive = _selectionFrames = _confirmedPickupClosedFrames = 0;
            _selectionFingerprint = "";
        }
        var countFrame = _lastRevision == 0 || frame.CapturedAt - _lastCountedAt >= TimeSpan.FromSeconds(_profile.MinimumFrameSpacingSeconds);
        var lines = ocr.Lines.Where(line => !_profile.MinimumOcrConfidence.HasValue || line.Confidence >= _profile.MinimumOcrConfidence).ToImmutableArray();
        var raw = Classify(frame, lines, _profile);
        if (raw != _candidate) _consecutive = 0;
        if (raw != VisionScene.Unknown) _confirmedPickupClosedFrames = 0;
        if (countFrame)
        {
            _lastCountedAt = frame.CapturedAt;
            if (_candidate == raw) _consecutive++; else { _candidate = raw; _consecutive = 1; }
            var needed = raw == VisionScene.Unknown ? _profile.CloseStableFrames : _profile.StableFrames;
            if (_consecutive >= needed)
            {
                var previous = _stable; _stable = raw;
                if (_stable == VisionScene.Results) _inventory = ImmutableDictionary<string, InventorySlotObservation>.Empty;
                if (_stable is not (VisionScene.Loot or VisionScene.Unknown))
                {
                    _lootArmed = true; _confirmedPickupAwaitingClose = null; _confirmedPickupClosedFrames = 0; _confirmedPickupReadyForNextVisit = false;
                }
                if (_stable == VisionScene.Loot && (previous != VisionScene.Loot || _confirmedPickupReadyForNextVisit) && _lootArmed)
                { _lootVisit++; _lootArmed = false; _confirmedPickupReadyForNextVisit = false; }
            }
            if (_confirmedPickupAwaitingClose is not null)
            {
                _confirmedPickupClosedFrames = raw == VisionScene.Unknown ? _confirmedPickupClosedFrames + 1 : 0;
                if (_confirmedPickupClosedFrames >= 2)
                {
                    _lootArmed = true; _confirmedPickupReadyForNextVisit = true;
                    _confirmedPickupAwaitingClose = null; _confirmedPickupClosedFrames = 0;
                }
            }
        }
        _lastRevision = frame.Revision; _lastAt = frame.CapturedAt;
        var notes = new List<string>();
        if (raw == VisionScene.Unknown) notes.Add("没有稳定的场景锚点，或多个场景同时匹配；暂停路线。");
        if (_stable != raw) notes.Add("正在等待连续画面确认当前菜单。");
        ObservedWeapon? selected = null;
        var openLoot = false;
        string? occurrence = null;
        // A four-sided inventory cursor can build evidence on the same
        // two frames as the scene and detail. A pending item never escapes
        // the coordinator. Loot and unlocated names keep their own gates.
        var cursor = raw == VisionScene.Inventory && inventorySlot is { Length: 6 } &&
            inventorySlot.StartsWith("list-", StringComparison.Ordinal) && inventorySlot[5] is >= '0' and <= '5'
            ? inventorySlot : null;
        if (cursor != null || _stable == raw && raw is VisionScene.Loot or VisionScene.Inventory)
        {
            var (nameRegion, affixRegion) = _profile.DetailRegions(raw, lines);
            // A list-only orb frame cannot identify the highlighted reward.
            if (raw != VisionScene.Loot || !SceneProfile.HasOrbTitle(lines) || nameRegion != NormalizedRect.FullFrame)
                selected = ObserveWeapon(frame, lines, nameRegion, affixRegion);
            // Even an uncounted frame can disprove continuity. It must never borrow
            // the previous selection's confirmation or become a physical item.
            var fingerprint = selected == null ? "" : $"{raw}/{cursor}/{selected.Fingerprint}";
            if (_selectionFingerprint != fingerprint)
            {
                _selectionFingerprint = fingerprint;
                _selectionFrames = 0;
            }
            if (countFrame && selected is not null) _selectionFrames++;
            if (_selectionFrames < _profile.SelectionStableFrames || _stable != raw ||
                cursor != null && _consecutive < _profile.StableFrames) selected = null;
            if (raw == VisionScene.Loot && selected is not null && selected.NameEvidence.Length > 0)
            {
                occurrence = $"{_target.TargetId}:{_target.Generation}:loot-{_lootVisit}:{selected.Fingerprint}";
                openLoot = _emittedLoot.Add(occurrence);
            }
            if (_stable == raw && raw == VisionScene.Inventory)
            {
                var proposed = _inventory.ToBuilder();
                foreach (var region in _profile.InventoryRegions)
                {
                    var observed = ObserveWeapon(frame, lines, region.NameRegion, region.AffixRegion);
                    var confirmed = _inventory.TryGetValue(region.SlotId, out var prior) ? prior.Confirmed : null;
                    proposed[region.SlotId] = new(region.SlotId, observed, confirmed);
                }
                _inventory = proposed.ToImmutable();
                notes.Add("只更新当前可见区域；没有看到的背包与词条仍然未知。");
                if (_inventory.Values.Any(slot => slot.HasConflict)) notes.Add("当前可见物品与已确认记录不同，保留确认记录并等待人工校正。");
            }
        }
        else { _selectionFingerprint = ""; _selectionFrames = 0; }
        var mapOpen = _stable == VisionScene.Map && raw == VisionScene.Map;
        _last = new()
        {
            Accepted = true, RawScene = raw, StableScene = _stable, MapIsOpen = mapOpen, SuppressOverlay = !mapOpen,
            ShouldOpenLootAdvice = openLoot, LootOccurrenceId = occurrence, SelectedWeapon = selected,
            ConfirmedInventorySlot = selected is { IsResolved: true } ? cursor : null,
            Inventory = SnapshotInventory(), Notes = [.. notes], FrameRevision = frame.Revision
        };
        return _last;
    }

    public bool ConfirmInventorySlot(string slotId, string expectedFingerprint, long expectedFrameRevision)
    {
        if (!_inventory.TryGetValue(slotId, out var slot) || slot.Observed is null || slot.Observed.Fingerprint != expectedFingerprint || slot.Observed.FrameRevision != expectedFrameRevision || slot.Observed.Target != _target || !slot.Observed.IsResolved) return false;
        _inventory = _inventory.SetItem(slotId, slot with { Confirmed = slot.Observed }); return true;
    }
    public bool ClearInventoryConfirmation(string slotId)
    {
        if (!_inventory.TryGetValue(slotId, out var slot)) return false;
        _inventory = _inventory.SetItem(slotId, slot with { Confirmed = null }); return true;
    }
    private ImmutableArray<InventorySlotObservation> SnapshotInventory() => [.. _inventory.Values.OrderBy(slot => slot.SlotId, StringComparer.Ordinal)];

    private ObservedWeapon? ObserveWeapon(PixelFrame frame, ImmutableArray<OcrLine> lines, NormalizedRect region, NormalizedRect? affixRegion)
    {
        var names = lines.Where(line => region.Contains(line.Bounds.Center)).ToArray();
        if (names.Length == 0) return null;
        var matches = names.Select(line => (Line: line, Match: _catalog.ResolveWeapon(line.Text))).ToArray();
        var matchingNameLines = matches.Where(pair => !pair.Match.PossibleIds.IsEmpty).Select(pair => pair.Line).ToArray();
        var actualNameLines = matchingNameLines.Length > 0 ? matchingNameLines : names;
        var ids = matches.SelectMany(pair => pair.Match.PossibleIds).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToImmutableArray();
        var known = ids.Length == 1 ? matches.FirstOrDefault(pair => pair.Match.Entry?.Id == ids[0]) : default;
        var gaps = new List<string> { "只看到当前详情；未展示的词条、背包格和装备位置没有被推断。" };
        if (ids.Length > 1) gaps.Add("可见名称对应多个物品 ID，需人工选择；未自动合并。");
        if (ids.Length == 0) gaps.Add("可见名称没有精确匹配，保留原文等待校正。");
        var verified = ids.Length == 1 && known.Match is not null && known.Match.Kind == CatalogMatchKind.Verified;
        if (ids.Length == 1 && !verified) gaps.Add("匹配来自工具注释或未确认别名，不能当作已验证本地化名称。");
        if (known.Match?.HumanConfirmed == true) gaps.Add("名称与物品 ID 的对应采用本机人工确认；原始同名条目仍保留在字典中。");
        if (known.Match?.VisibleUpgradeSuffix is not null) gaps.Add($"已保留画面后缀 {known.Match.VisibleUpgradeSuffix}；未推断强化参数、伤害或隐藏词条。");
        var affixes = new List<ObservedAffix>(); var unknownAffixes = new List<TextEvidence>();
        if (affixRegion is { } affixBounds)
        foreach (var line in lines.Where(line => affixBounds.Contains(line.Bounds.Center)))
        {
            var match = _catalog.ResolveEffect(line.Text); var evidence = new TextEvidence(line.Text, line.Bounds, line.Confidence);
            if (match.Kind == CatalogMatchKind.Verified) affixes.Add(new(match.Entry!.Id, match.Entry.Name, evidence));
            else if (!SceneProfile.HasOrbTitle(lines) || _profile.LootItemAffixRegion.HasValue || match.Kind != CatalogMatchKind.Unknown)
                unknownAffixes.Add(evidence);
        }
        if (unknownAffixes.Count > 0) gaps.Add("部分实际可见词条未识别；没有把候选池条目补成已拥有词条。");
        var nameEvidence = actualNameLines.Select(line => new TextEvidence(line.Text, line.Bounds, line.Confidence)).ToImmutableArray();
        var fingerprintText = string.Join("|", actualNameLines.Select(line => ItemCatalog.Normalize(line.Text)).Order(StringComparer.Ordinal)) + ";" + string.Join("|", affixes.Select(a => a.CatalogId).Order(StringComparer.Ordinal)) + ";" + string.Join("|", unknownAffixes.Select(a => ItemCatalog.Normalize(a.Text)).Order(StringComparer.Ordinal));
        return new()
        {
            CatalogId = ids.Length == 1 ? known.Match?.Entry?.Id : null, DisplayName = actualNameLines[0].Text,
            WeaponFamily = ids.Length == 1 ? known.Match?.Entry?.Family : null, AliasVerified = verified, NameHumanConfirmed = known.Match?.HumanConfirmed == true, VisibleUpgradeSuffix = known.Match?.VisibleUpgradeSuffix, PossibleCatalogIds = ids,
            CatalogBuild = _catalog.Build, CatalogFingerprint = _catalog.SourceFingerprint,
            VisibleAffixes = [.. affixes.DistinctBy(a => a.CatalogId)], UnknownAffixText = [.. unknownAffixes], NameEvidence = nameEvidence, Gaps = [.. gaps],
            Target = frame.Target, FrameRevision = frame.Revision, CapturedAt = frame.CapturedAt,
            Fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(fingerprintText)))[..24]
        };
    }

    public static VisionScene Classify(PixelFrame frame, ImmutableArray<OcrLine> lines, SceneProfile profile)
    {
        var scenes = new HashSet<VisionScene>();
        foreach (var anchor in profile.Anchors)
        {
            var text = lines.Where(line => anchor.Region.Contains(line.Bounds.Center)).Select(line => ItemCatalog.Normalize(line.Text)).ToArray();
            var hits = anchor.Keywords.Select(ItemCatalog.Normalize).Distinct().Count(keyword => text.Any(value => anchor.ExactLine ? value == keyword : value.Contains(keyword, StringComparison.Ordinal)));
            if (hits >= anchor.MinimumHits) scenes.Add(anchor.Scene);
        }
        if (profile.MapHeaderTemplate is { } template && TemplateCorrelation.Match(frame, template) >= template.MinimumCorrelation) scenes.Add(VisionScene.Map);
        if (profile.IsEquipmentComparison(lines)) scenes.Add(VisionScene.Inventory);
        if (MapControlsVisible(frame, profile))
            scenes.Add(VisionScene.Map);
        // A dedicated rite title disambiguates the generic equipment footer.
        if (RelicScreenReader.HasTitle(lines) && !scenes.Contains(VisionScene.Map) && !scenes.Contains(VisionScene.Results))
            return VisionScene.Relics;
        return scenes.Count == 1 ? scenes.Single() : VisionScene.Unknown;
    }

    public static bool MapControlsVisible(PixelFrame frame, SceneProfile profile)
    {
        if (profile.MapControls.Length != 2) return false;
        var a = profile.MapControls[0]; var b = profile.MapControls[1];
        var first = TemplateCorrelation.Match(frame, a);
        var second = TemplateCorrelation.Match(frame, b);
        if (first >= a.MinimumCorrelation && second >= b.MinimumCorrelation) return true;
        // 1080p keypad reference patches lose contrast on scaled, bright game views.
        // Allow a small joint tolerance only for the known, separate layer controls.
        return frame.Height != 1080 && a.TrainingIdentity == "owner-map-layer-control"
            && b.TrainingIdentity == a.TrainingIdentity && Math.Abs(a.Region.Y - b.Region.Y) > .08
            && first >= .60 && second >= .60 && first + second >= 1.32;
    }

    public static void ValidateProfile(SceneProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (string.IsNullOrWhiteSpace(profile.Id) || profile.Revision < 1 || profile.StableFrames is < 2 or > 30 || profile.CloseStableFrames is < 1 or > 30 || profile.SelectionStableFrames is < 2 or > 30 || !double.IsFinite(profile.MaximumAgeSeconds) || profile.MaximumAgeSeconds is <= 0 or > 30 || !double.IsFinite(profile.MinimumFrameSpacingSeconds) || profile.MinimumFrameSpacingSeconds is < 0 or > 5 || profile.MinimumOcrConfidence is { } confidence && (!double.IsFinite(confidence) || confidence is < 0 or > 1) || profile.Anchors.IsDefault || profile.InventoryRegions.IsDefault || !profile.SelectedItemNameRegion.IsValid || profile.SelectedItemAffixRegion is { IsValid: false }) throw new ArgumentException("Invalid scene profile bounds, stability, age, or identity.");
        foreach (var anchor in profile.GroundPrompt is { } ground ? profile.Anchors.Add(ground) : profile.Anchors)
            if (anchor is null || !Enum.IsDefined(anchor.Scene) || anchor.Scene == VisionScene.Unknown || !anchor.Region.IsValid || anchor.Keywords.IsDefaultOrEmpty || anchor.Keywords.Any(string.IsNullOrWhiteSpace) || anchor.MinimumHits < 1 || anchor.MinimumHits > anchor.Keywords.Select(ItemCatalog.Normalize).Distinct().Count()) throw new ArgumentException("Invalid scene anchor.");
        foreach (var slot in profile.InventoryRegions)
            if (slot is null || string.IsNullOrWhiteSpace(slot.SlotId) || !slot.NameRegion.IsValid || slot.AffixRegion is { IsValid: false }) throw new ArgumentException("Invalid inventory region.");
        if (profile.InventoryRegions.Select(r => r.SlotId).Distinct().Count() != profile.InventoryRegions.Length) throw new ArgumentException("Duplicate inventory region.");
        if (new[] { profile.LootItemNameRegion, profile.LootItemAffixRegion, profile.InventoryItemNameRegion, profile.InventoryItemAffixRegion }.Any(region => region is { IsValid: false })) throw new ArgumentException("Invalid scene-specific detail region.");
        if (profile.MapControls.IsDefault || profile.MapControls.Length is not (0 or 2)) throw new ArgumentException("Expected two map layer controls.");
        foreach (var control in profile.MapControls) TemplateCorrelation.Validate(control);
        if (profile.MapHeaderTemplate is { } template) TemplateCorrelation.Validate(template);
    }
}

public static class TemplateCorrelation
{
    public static void Validate(HeaderTemplate template)
    {
        if (!template.Region.IsValid || template.Width is < 2 or > 512 || template.Height is < 2 or > 512 || template.Grayscale.IsDefault || template.Grayscale.Length != template.Width * template.Height || !double.IsFinite(template.MinimumCorrelation) || template.MinimumCorrelation is < .5 or > 1 || string.IsNullOrWhiteSpace(template.TrainingIdentity) || template.Grayscale.All(value => value == template.Grayscale[0])) throw new ArgumentException("Invalid or constant map-header template.");
    }
    public static double Match(PixelFrame frame, HeaderTemplate template)
    {
        Validate(template);
        var referenceMean = template.Grayscale.Average(value => (double)value);
        var sample = new double[template.Grayscale.Length]; var pixels = frame.Bgra.Span;
        for (var y = 0; y < template.Height; y++)
        for (var x = 0; x < template.Width; x++)
        {
            var px = Math.Clamp((int)((template.Region.X + (x + .5) / template.Width * template.Region.Width) * frame.Width), 0, frame.Width - 1);
            var py = Math.Clamp((int)((template.Region.Y + (y + .5) / template.Height * template.Region.Height) * frame.Height), 0, frame.Height - 1);
            var index = py * frame.Stride + px * 4;
            sample[y * template.Width + x] = .114 * pixels[index] + .587 * pixels[index + 1] + .299 * pixels[index + 2];
        }
        var sampleMean = sample.Average(); double numerator = 0, left = 0, right = 0;
        for (var index = 0; index < sample.Length; index++)
        {
            var a = template.Grayscale[index] - referenceMean; var b = sample[index] - sampleMean;
            numerator += a * b; left += a * a; right += b * b;
        }
        return left <= 1e-9 || right <= 1e-9 ? -1 : Math.Clamp(numerator / Math.Sqrt(left * right), -1, 1);
    }
}
