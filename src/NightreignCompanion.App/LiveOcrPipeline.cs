using System.Collections.Immutable;
using NightreignCompanion.Capture;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

/// <summary>Bounded, same-frame OCR passes over explicitly configured client regions.</summary>
internal static class LiveOcrPipeline
{
    private const int MaximumCalls = 8;

    internal static IEnumerable<SceneAnchor> FocusOrder(PixelFrame frame, SceneProfile profile) =>
        profile.Anchors.Where(a => CanFocus(frame, a.Region, .02))
            .DistinctBy(a => (a.Scene, a.Region))
            .OrderByDescending(a => a.Scene == VisionScene.Results);

    internal static async Task<OcrDocument> ReadAsync(WindowsOcrRecognizer ocr, PixelFrame frame,
        SceneProfile profile, ItemCatalog catalog, string? language, CancellationToken ct, RelicScreenReader? relicReader = null, bool inspectingRelics = false)
    {
        var doc = await ReadSceneAsync(ocr, frame, profile, catalog, language, ct, relicReader, inspectingRelics);
        if (!ExpeditionHud.Visible(frame)) return doc;
        return await Task.Run(() => ExpeditionHud.Read(frame, doc, catalog, ct), ct);
    }

    private static async Task<OcrDocument> ReadSceneAsync(WindowsOcrRecognizer ocr, PixelFrame frame,
        SceneProfile profile, ItemCatalog catalog, string? language, CancellationToken ct, RelicScreenReader? relicReader, bool inspectingRelics)
    {
        ArgumentNullException.ThrowIfNull(ocr);
        ArgumentNullException.ThrowIfNull(frame);
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(catalog);
        var calls = 0;

        async Task<OcrDocument> Read(NormalizedRect region, OcrImageTreatment treatment, double scale)
        {
            ct.ThrowIfCancellationRequested();
            if (++calls > MaximumCalls) throw new InvalidOperationException("单帧 OCR 次数超过限制。");
            var result = await ocr.RecognizeAsync(frame, region, language, ct, treatment, scale);
            ct.ThrowIfCancellationRequested();
            if (result.Target != frame.Target || result.FrameRevision != frame.Revision || result.CapturedAt != frame.CapturedAt)
                throw new InvalidOperationException("OCR 结果与当前画面来源不一致。");
            return result;
        }

        async Task<OcrDocument> ReadPickup(OcrDocument original)
        {
            if (calls >= MaximumCalls || !StoneswordKey.PickupIcon(frame) || !ExpeditionHud.Visible(frame) ||
                StoneswordKey.PickupText(original)) return original;
            var area = StoneswordKey.Notice;
            var focused = await Read(area, OcrImageTreatment.Native, 2);
            if (!StoneswordKey.PickupText(focused) && calls < MaximumCalls)
                focused = await Read(area, OcrImageTreatment.OtsuLightText, 2);
            return MergeFocused(original, focused, area);
        }

        // The paired layer controls are already scene evidence. Avoid OCR over
        // all terrain, trees and sky on every map frame. Read the compact HUD digits.
        if (VisionCoordinator.MapControlsVisible(frame, profile))
        {
            var flask = await Read(new NormalizedRect(.102, .081, .027, .041), OcrImageTreatment.Native, 2);
            var levelRegion = new NormalizedRect(.045,.039,.022,.037);
            var level = await Read(levelRegion, OcrImageTreatment.OtsuLightText, 3);
            var hud = MergeFocused(flask,level,levelRegion);
            return await ReadPickup(hud);
        }
        // At high game resolutions a native full-frame pass can stall the update
        // loop. Use a bounded scene pass, retaining native crops for exact names.
        OcrDocument? focusedRite = null;
        var slotCursor = relicReader != null && RelicScreenReader.HasSlotCursor(frame);
        if (relicReader != null && (slotCursor || inspectingRelics))
        {
            // Previous scene affects work order only. Require this frame's title plus
            // the slot number or its outline (the picker moves the outline to the right).
            var heading = await Read(new(.042, .018, .379, .25), OcrImageTreatment.Native, 1);
            var slotShown = slotCursor || RelicScreenReader.HasSlotHeading(heading.Lines);
            if (slotShown && !RelicScreenReader.HasTitle(heading.Lines) && frame.Height <= 900)
            {
                var title = await Read(RelicScreenReader.TitleRegion, OcrImageTreatment.Native, 1.5);
                if (RelicScreenReader.HasTitle(title.Lines)) heading = MergeFocused(heading, title, RelicScreenReader.TitleRegion);
            }
            if (slotShown && RelicScreenReader.HasTitle(heading.Lines))
            {
                var right = new NormalizedRect(.55, .688, .419, .276);
                focusedRite = MergeFocused(heading, await Read(right, OcrImageTreatment.Native, 1), right);
            }
        }
        // An unobstructed compass is a fast path for field frames, never
        // scene or inventory evidence. Keep a general survey and explicitly
        // check the pickup prompt before skipping unrelated menu retries.
        var field = focusedRite == null && !slotCursor && !inspectingRelics &&
            profile.GroundPrompt != null && ExpeditionHud.Visible(frame) &&
            InventoryCursor.Locate(frame) == null && InventoryCursor.Locate(frame, true) == null &&
            HudCompass.Heading(frame) != null;
        var document = focusedRite ?? await Read(NormalizedRect.FullFrame, OcrImageTreatment.Native,
            Math.Min(1, (field ? 720d : 1080d) / frame.Height));
        if (field && VisionCoordinator.Classify(frame, document.Lines, profile) == VisionScene.Unknown &&
            profile.GroundPrompt is { } groundPrompt && CanFocus(frame, groundPrompt.Region, .02))
        {
            var prompt = groundPrompt.Region;
            document = MergeFocused(document, await Read(prompt, OcrImageTreatment.Native, 2), prompt);
            if (VisionCoordinator.Classify(frame, document.Lines, profile) == VisionScene.Unknown)
                return await ReadPickup(document);
        }
        // Bright moving scenery can erase the two-character equipment heading
        // and the entire footer on the overview OCR pass. Read only the original
        // heading, only with a four-sided selection, and retain the scene vetoes.
        if (VisionCoordinator.Classify(frame, document.Lines, profile) == VisionScene.Unknown &&
            language?.StartsWith("zh", StringComparison.OrdinalIgnoreCase) == true &&
            (InventoryCursor.Locate(frame) != null || InventoryCursor.Locate(frame, true) != null))
        {
            var titleBox = new NormalizedRect(.130, .119, .032, .028);
            var anchor = profile.Anchors.FirstOrDefault(a => a.Scene == VisionScene.Inventory && a.ExactLine &&
                a.Region.Contains(titleBox.Center) && a.Keywords.Contains("装备"));
            if (anchor != null)
            {
                var title = await Read(titleBox, OcrImageTreatment.RowContrastText, 2);
                if (!HasExactAnchor(title.Lines, anchor))
                {
                    var word = await Task.Run(() => WeaponTextReader.TryRead(frame, titleBox, catalog, caption: "装备"), ct);
                    if (word != null) title = title with { Lines = [word] };
                }
                if (HasExactAnchor(title.Lines, anchor)) document = MergeFocused(document, title, titleBox);
            }
        }
        if (VisionCoordinator.Classify(frame, document.Lines, profile) is VisionScene.Unknown or VisionScene.Gameplay)
            document = await ReadPickup(document);
        var initialScene = VisionCoordinator.Classify(frame, document.Lines, profile);
        if (initialScene == VisionScene.Inventory || initialScene == VisionScene.Unknown && frame.Height <= 900 && relicReader != null)
        {
            // The rite footer also contains "close / details"; inspect its dedicated title before weapon crops.
            var title = await Read(RelicScreenReader.TitleRegion, OcrImageTreatment.Native, frame.Height <= 900 ? 1.5 : 2);
            if(RelicScreenReader.HasTitle(title.Lines))document=MergeFocused(document,title,RelicScreenReader.TitleRegion);
        }
        if (VisionCoordinator.Classify(frame, document.Lines, profile) == VisionScene.Unknown)
        {
            // Give each compact title one pass before spending retries on unrelated menus.
            foreach (var anchor in FocusOrder(frame, profile))
            {
                if (calls >= MaximumCalls - 2) break;
                var treatment = anchor.Scene switch
                {
                    VisionScene.Map => OcrImageTreatment.OtsuLightText,
                    VisionScene.Loot or VisionScene.Relics => OcrImageTreatment.Native,
                    _ => OcrImageTreatment.HighContrastInverted
                };
                var crop = await Read(anchor.Region, treatment, anchor.Scene is VisionScene.Map or VisionScene.Loot ? 2 : 1);
                document = MergeFocused(document, crop, anchor.Region);
                if (VisionCoordinator.Classify(frame, document.Lines, profile) != VisionScene.Unknown) break;
            }
        }

        if (VisionCoordinator.Classify(frame, document.Lines, profile) == VisionScene.Unknown)
        {
            foreach (var anchor in FocusOrder(frame, profile).Where(a => a.ExactLine && a.Scene is VisionScene.Inventory or VisionScene.Results))
            {
                if (calls >= MaximumCalls - 1) break;
                var native = await Read(anchor.Region, OcrImageTreatment.Native, 1);
                if (HasExactAnchor(native.Lines, anchor)) document = MergeFocused(document, native, anchor.Region);
                if (VisionCoordinator.Classify(frame, document.Lines, profile) != VisionScene.Unknown) break;
            }
        }
        ct.ThrowIfCancellationRequested();
        var scene = VisionCoordinator.Classify(frame, document.Lines, profile);
        if (scene == VisionScene.Relics)
        {
            var roleRegion=new NormalizedRect(.06,.105,.34,.055);
            if (calls < MaximumCalls)
                document = MergeFocused(document, await Read(roleRegion, OcrImageTreatment.RowContrastText,
                    frame.Height <= 900 ? 2.5 : 2), roleRegion);
            // Scene downsampling can merge the last two characters of a highlighted vessel.
            // Spend the retry on the list itself, never on a fuzzy match from another row.
            var visible = relicReader?.Read(frame, document, frame.CapturedAt);
            if (visible?.IsDepthSlot == true) return document;
            // At 1440p the first glyph sits at x=.143 on the left and .5805 on the right.
            // Cropping closer clips the condition. Enlarging native text can also join brackets to icons.
            bool nativeDetail = frame.Height >= 1350 && language?.StartsWith("zh", StringComparison.OrdinalIgnoreCase) == true;
            var detailScale = nativeDetail ? 1 : Math.Clamp(2160d/frame.Height, 1.0, 3.0);
            if (relicReader != null && visible is { IsVesselMenu: true } vessel)
            {
                if (vessel.Slots.Length == 3) return document;
                if (calls < MaximumCalls)
                {
                    var list = new NormalizedRect(.042, .20, .37, .57);
                    var retry = MergeFocused(document, await Read(list, OcrImageTreatment.Native, 1), list);
                    if (relicReader.Read(frame, retry, frame.CapturedAt) is { IsVesselMenu: true, Slots.Length: 3 }) return retry;
                }
                return document;
            }
            var comparison = relicReader?.HasComparisonDetail(document.Lines) == true;
            // In the picker the left description is the only evidence for the
            // item at risk. Never reuse a previous frame's slot for a swap.
            if (comparison && relicReader != null &&
                relicReader.ReadLeft(frame, document, frame.CapturedAt) is { Complete: false, IsDepthSlot: false } &&
                calls + 3 <= MaximumCalls)
            {
                var previous = document;
                var leftEffects = new NormalizedRect(.140, .748, .286, .16);
                var enhanced = MergeFocused(document, await Read(leftEffects,
                    OcrImageTreatment.Native, detailScale), leftEffects);
                if (calls + 3 <= MaximumCalls && !relicReader.ReadLeft(frame, enhanced, frame.CapturedAt).Complete)
                {
                    var leftName = new NormalizedRect(.122, .69, .30, .058);
                    enhanced = MergeFocused(enhanced, await Read(leftName, OcrImageTreatment.Native, 2), leftName);
                }
                document = relicReader.ReadLeft(frame, enhanced, frame.CapturedAt).Complete ? enhanced : previous;
            }
            var nameRegion = comparison ? new NormalizedRect(.5595, .69, .363, .058) : new NormalizedRect(.122, .69, .30, .058);
            if (calls < MaximumCalls)
                document = MergeFocused(document, await Read(nameRegion, OcrImageTreatment.Native, 2), nameRegion);

            var effectRegion = comparison ? new NormalizedRect(.5775, .748, .345, .16) : new NormalizedRect(.140, .748, .286, .16);
            var textOnlyRegion = comparison ? new NormalizedRect(.5835, .748, .339, .16) : new NormalizedRect(.146, .748, .28, .16);
            if (calls < MaximumCalls)
            {
                var basis = document;
                // At 720p the text starts only a couple of pixels from the icon.
                // Keep the first character. Never infer a missing condition from the suffix.
                var firstPass = frame.Height <= 1080 || nativeDetail ? effectRegion : textOnlyRegion;
                document = MergeFocused(basis, await Read(firstPass, OcrImageTreatment.Native, detailScale), effectRegion);
                var observation = relicReader?.Read(frame, document, frame.CapturedAt);
                if (observation is { Complete: false, Slots.Length: 0 } && calls < MaximumCalls)
                {
                    // Preserve wrapped footnotes when the standard pass loses a line.
                    var retry = frame.Height <= 900 || nativeDetail ? OcrImageTreatment.DimMenuText : OcrImageTreatment.Native;
                    var wider = MergeFocused(basis, await Read(effectRegion, retry, frame.Height <= 1080 ? 2.5 : 2), effectRegion);
                    if (relicReader!.Read(frame, wider, frame.CapturedAt).Complete) document = wider;
                }
                if (relicReader is not null && !relicReader.Read(frame, document, frame.CapturedAt).Complete
                    && calls < MaximumCalls)
                {
                    // Preserve native-size glyphs and the leading condition/footnote at the crop edge.
                    var contrast = MergeFocused(basis, await Read(effectRegion, OcrImageTreatment.OtsuLightText, 1), effectRegion);
                    if (relicReader.Read(frame, contrast, frame.CapturedAt).Complete) document = contrast;
                }
            }
        }
        if (scene is VisionScene.Inventory or VisionScene.Loot)
        {
            var (nameRegion, affixRegion) = profile.DetailRegions(scene, document.Lines);
            var supply=scene==VisionScene.Inventory && InventoryCursor.Locate(frame,true)!=null;
            bool Resolved(OcrDocument data)=>supply ? data.Lines.Any(l=>CarriedSupplies.Known(l.Text)) : HasCatalogName(data.Lines,catalog);
            var focusAffixes = affixRegion is { } affixes && CanFocus(frame, affixes, .3);
            if (calls < MaximumCalls && CanFocus(frame, nameRegion, .3))
            {
                var native = await Read(nameRegion, OcrImageTreatment.Native, 1);
                var selected = native;
                // Ambiguous and unverified exact aliases are evidence too. Do not replace
                // them with a guessed spelling or force an arbitrary catalog ID.
                if (!Resolved(native) && calls < MaximumCalls - (focusAffixes ? 1 : 0))
                {
                    var fallback = await Read(nameRegion, OcrImageTreatment.Native, 2);
                    if (Resolved(fallback) || native.Lines.IsEmpty) selected = fallback;
                    if (!Resolved(selected) && calls < MaximumCalls - (focusAffixes ? 1 : 0))
                    {
                        fallback = await Read(nameRegion, OcrImageTreatment.OtsuLightText, 2);
                        if (Resolved(fallback) || selected.Lines.IsEmpty) selected = fallback;
                    }
                }
                if (!Resolved(selected) && language?.StartsWith("zh", StringComparison.OrdinalIgnoreCase) == true)
                {
                    var ground = scene == VisionScene.Loot && nameRegion == new NormalizedRect(.18, .38, .13, .037);
                    var line = await Task.Run(() =>
                    {
                        if (!ground) return WeaponTextReader.TryRead(frame, nameRegion, catalog, supplies: supply);
                        // A translucent detail card can show the world through its empty right side.
                        // Keep the original read when it is verified, then retry at most once.
                        var crop = new NormalizedRect(348d / 1920, 412d / 1080, 210d / 1920, 34d / 1080);
                        var first = WeaponTextReader.TryRead(frame, crop, catalog);
                        if (first != null || ct.IsCancellationRequested || GroundCaption(frame) is not { } tight) return first;
                        return WeaponTextReader.TryRead(frame, tight, catalog);
                    }, ct);
                    if (line is not null) selected = native with { Lines = [line] };
                }
                document = MergeFocused(document, selected, nameRegion);
            }
            if (focusAffixes && calls < MaximumCalls)
            {
                var region = affixRegion!.Value;
                var selected = await Read(region, OcrImageTreatment.Native, 2);
                if (selected.Lines.IsEmpty && calls < MaximumCalls)
                    selected = await Read(region, OcrImageTreatment.OtsuLightText, 2);
                document = MergeFocused(document, selected, region);
            }
        }
        ct.ThrowIfCancellationRequested();
        return VisionCoordinator.Classify(frame, document.Lines, profile) == VisionScene.Unknown ?
            await ExpeditionParty.FocusAsync(frame, document, catalog, ct) : document;
    }

    // Only called for the built-in ground-pickup layout. The retry keeps the left
    // padding and every bright stroke, including the last character of a long name.
    internal static NormalizedRect? GroundCaption(PixelFrame frame)
    {
        if (frame.Height < 720 || Math.Abs((double)frame.Width / frame.Height - 16d / 9) > .025) return null;
        int X(int x) => (int)Math.Round(x * frame.Width / 1920d);
        int Y(int y) => (int)Math.Round(y * frame.Height / 1080d);
        int left = X(348), right = X(594), top = Y(414), bottom = Y(444);
        int first = right, last = left - 1;
        var data = frame.Bgra.Span;
        for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++)
            {
                var i = y * frame.Stride + x * 4;
                if ((77 * data[i + 2] + 150 * data[i + 1] + 29 * data[i]) < 150 * 256) continue;
                first = Math.Min(first, x);
                last = Math.Max(last, x);
            }
        if (first > left + X(24) || last - first < X(19) || last >= right - X(3)) return null;
        return new((double)left / frame.Width, (double)top / frame.Height,
            (double)(Math.Min(right, last + 1 + X(7)) - left) / frame.Width, (double)(bottom - top) / frame.Height);
    }

    /// <summary>Keeps physical client coordinates and provenance; empty crops never erase evidence.</summary>
    internal static OcrDocument MergeFocused(OcrDocument basis, OcrDocument focused, NormalizedRect region)
    {
        ArgumentNullException.ThrowIfNull(basis);
        ArgumentNullException.ThrowIfNull(focused);
        if (!region.IsValid) throw new ArgumentException("OCR 合并区域无效。", nameof(region));
        if (basis.Target != focused.Target || basis.FrameRevision != focused.FrameRevision || basis.CapturedAt != focused.CapturedAt)
            throw new InvalidOperationException("不能合并来自不同画面的 OCR 结果。");
        if (focused.Lines.IsDefaultOrEmpty) return basis;
        var combined = basis.Lines.Where(line => !region.Contains(line.Bounds.Center)).Concat(focused.Lines);
        var seen = new HashSet<(string Text, NormalizedRect Bounds)>();
        return basis with
        {
            Lines = combined.Where(line => seen.Add((ItemCatalog.Normalize(line.Text), line.Bounds))).ToImmutableArray()
        };
    }

    private static bool HasExactAnchor(ImmutableArray<OcrLine> lines, SceneAnchor anchor)
    {
        var visible = lines.Where(line => anchor.Region.Contains(line.Bounds.Center))
            .Select(line => ItemCatalog.Normalize(line.Text)).ToHashSet(StringComparer.Ordinal);
        return anchor.Keywords.Select(ItemCatalog.Normalize).Distinct(StringComparer.Ordinal).Count(visible.Contains) >= anchor.MinimumHits;
    }

    private static bool HasCatalogName(ImmutableArray<OcrLine> lines, ItemCatalog catalog) =>
        lines.Any(line => catalog.ResolveWeapon(line.Text).Kind != CatalogMatchKind.Unknown);

    private static bool CanFocus(PixelFrame frame, NormalizedRect region, double maximumArea)
    {
        if (!region.IsValid || region == NormalizedRect.FullFrame || region.Width * region.Height > maximumArea) return false;
        var left = Math.Clamp((int)Math.Floor(region.X * frame.Width), 0, frame.Width - 1);
        var top = Math.Clamp((int)Math.Floor(region.Y * frame.Height), 0, frame.Height - 1);
        var right = Math.Clamp((int)Math.Ceiling((region.X + region.Width) * frame.Width), left + 1, frame.Width);
        var bottom = Math.Clamp((int)Math.Ceiling((region.Y + region.Height) * frame.Height), top + 1, frame.Height);
        return right - left >= 12 && bottom - top >= 12;
    }
}
