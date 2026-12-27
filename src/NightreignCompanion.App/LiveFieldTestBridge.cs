using System.Collections.Immutable;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NightreignCompanion.Capture;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

/// <summary>Opt-in, fixed-directory field-test commands for one explicitly verified window.</summary>
internal sealed partial class LivePilotWindow
{
    private readonly DispatcherTimer _fieldTestTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly HashSet<string> _fieldTestSeenIds = new(StringComparer.Ordinal);
    private static readonly JsonSerializerOptions FieldJson = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    private string? _fieldTestDirectory, _fieldTestFault, _fieldTestLastId, _fieldTestLastSnapshot;
    private nint _fieldTestHwnd;
    private int _fieldTestPid;
    private string _fieldTestTitle = "";
    private bool _fieldTestBusy, _fieldTestEnabled;
    private PixelFrame? _fieldReferenceFrame;
    private bool _fieldReferenceMapOpen;
    private string? _fieldTransitionKey;
    private readonly string _fieldTransitionFile = "transitions-" + DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-" + Environment.ProcessId + ".jsonl";

    // A manually supplied objective never counts as a detected selection or as owned gear.
    internal void PrepareFieldPlan(string role, string boss, string party)
    {
        if (_connected || _fieldTestEnabled || RelicVessels.Hero(role) <= 0 ||
            !BuildGuide.Builds.Any(b => b.Role == role) || boss != "unknown" && !BuildGuide.Lords.ContainsKey(boss) ||
            party is not ("solo" or "team")) throw new ArgumentException("Invalid field plan.");
        var root = Path.Combine(RepositoryPaths.FindRoot(), "local", "field-test", "trial-" + Guid.NewGuid().ToString("N"));
        BeginReplayCollection(root);
        _settings = _settings with { Temporary = true };
        _offers = null;
        ApplyOpening(new(role, boss, "", party == "team", null));
    }

    internal async Task EnableFieldTest(nint requestedHwnd, int expectedPid, string expectedTitle)
    {
        if (_fieldTestEnabled || _closed) return;
        _fieldTestDirectory = Path.Combine(RepositoryPaths.FindRoot(), "local", "field-test");
        Directory.CreateDirectory(_fieldTestDirectory);
        _fieldTestHwnd = requestedHwnd; _fieldTestPid = expectedPid; _fieldTestTitle = expectedTitle;
        try
        {
            if (requestedHwnd == 0 || expectedPid <= 0 || string.IsNullOrWhiteSpace(expectedTitle))
                throw new InvalidOperationException("实测窗口参数不完整。");
            var window = FieldVerifiedWindow();
            var available = WindowCatalog.Enumerate().Where(item => item.ProcessId != Environment.ProcessId).ToArray();
            _windows.ItemsSource = available;
            _windows.SelectedItem = available.SingleOrDefault(item => item.Hwnd == window.Hwnd && item.ProcessId == expectedPid && item.Title == expectedTitle)
                ?? throw new InvalidOperationException("没有找到完全匹配的实测窗口。");
            // A request left by an older app instance is not a new snapshot instruction.
            var existing = Path.Combine(_fieldTestDirectory, "request.json");
            if (File.Exists(existing) && new FileInfo(existing).Length <= 65_536)
            {
                try
                {
                    using var previous = JsonDocument.Parse(File.ReadAllText(existing));
                    if (previous.RootElement.TryGetProperty("id", out var prior) && prior.ValueKind == JsonValueKind.String && prior.GetString() is { } priorId)
                        _fieldTestSeenIds.Add(priorId);
                }
                catch (JsonException) { }
            }
            _fieldTestEnabled = true;
            await ConnectAsync();
            if (!_connected || _windowHandle != requestedHwnd) throw new InvalidOperationException("实测连接未建立。" + _status.Text);
            _fieldTestFault = null;
        }
        catch (Exception ex)
        {
            _fieldTestFault = ex.Message; _status.Text = "实测连接失败。" + ex.Message;
        }
        FieldWriteStatus();
        _fieldTestTimer.Tick += async (_, _) => await FieldTestTickAsync();
        _fieldTestTimer.Start();
    }

    internal async Task EnterVerifiedFieldOverlayAsync()
    {
        if (!_connected || !_fieldTestEnabled || _windowHandle != _fieldTestHwnd) return;
        if (!PreparePlayShell()) return;
        await EnterGameOverlayAsync(_desktopShell is { HasTray: true } or { EditRegistered: true });
    }

    private CaptureWindow FieldVerifiedWindow()
    {
        if (!WindowCatalog.TryGetWindow(_fieldTestHwnd, out var window) || window.ProcessId != _fieldTestPid || !string.Equals(window.Title, _fieldTestTitle, StringComparison.Ordinal))
            throw new InvalidOperationException("实测窗口已关闭、最小化，或窗口身份不再匹配。");
        return window;
    }

    private async Task FieldTestTickAsync()
    {
        if (_closed) { _fieldTestTimer.Stop(); return; }
        if (_fieldTestBusy || _fieldTestDirectory is null) return;
        _fieldTestBusy = true;
        try
        {
            var requestPath = Path.Combine(_fieldTestDirectory, "request.json");
            if (File.Exists(requestPath))
            {
                byte[] bytes;
                await using (var input = new FileStream(requestPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 4096, true))
                {
                    if (input.Length > 65_536) throw new InvalidOperationException("实测请求超过64 KiB限制。");
                    using var buffer = new MemoryStream();
                    var chunk = new byte[4096]; int count;
                    while ((count = await input.ReadAsync(chunk)) > 0)
                    {
                        if (buffer.Length + count > 65_536) throw new InvalidOperationException("实测请求超过64 KiB限制。");
                        buffer.Write(chunk, 0, count);
                    }
                    bytes = buffer.ToArray();
                }
                using var request = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
                var root = request.RootElement;
                if (root.ValueKind != JsonValueKind.Object || root.GetProperty("version").GetInt32() != 1) throw new InvalidOperationException("不支持的实测请求版本。");
                var id = root.GetProperty("id").GetString() ?? "";
                if (!Regex.IsMatch(id, "^[A-Za-z0-9_-]{1,64}$", RegexOptions.CultureInvariant)) throw new InvalidOperationException("实测请求ID格式无效。");
                if (!_fieldTestSeenIds.Contains(id))
                {
                    if (_fieldTestSeenIds.Count >= 256) throw new InvalidOperationException("本次实测已达到请求数量上限，请重开实测程序。");
                    _fieldTestSeenIds.Add(id); _fieldTestLastId = id;
                    try
                    {
                        FieldVerifiedWindow();
                        if (!_fieldTestEnabled || !_connected || _windowHandle != _fieldTestHwnd) throw new InvalidOperationException("当前没有连接指定的实测窗口。");
                        var action = root.GetProperty("action").GetString();
                        var payload = root.TryGetProperty("payload", out var data) ? data : default;
                        object result = action switch
                        {
                            "snapshot" => FieldSnapshot(id),
                            "finish-trial" when _settings.Temporary && payload.ValueKind == JsonValueKind.Object &&
                                payload.TryGetProperty("appProcessId", out var requested) && requested.GetInt32() == Environment.ProcessId =>
                                FinishFieldTrial(),
                            "profile" => FieldApplyProfile(payload),
                            "calibrate" => FieldCalibrate(payload),
                            "confirm-position" => FieldConfirmPosition(payload),
                            _ => throw new InvalidOperationException("不支持的实测请求。")
                        };
                        _fieldTestFault = null;
                        FieldWriteJson("response.json", new { version = 1, id, action, ok = true, result, completedAt = DateTimeOffset.UtcNow });
                    }
                    catch (Exception ex)
                    {
                        _fieldTestFault = ex.Message;
                        FieldWriteJson("response.json", new { version = 1, id, ok = false, error = ex.Message, completedAt = DateTimeOffset.UtcNow });
                    }
                }
            }
        }
        catch (Exception ex) { _fieldTestFault = ex.Message; }
        finally
        {
            try { FieldWriteStatus(); } catch (Exception ex) { _status.Text = "实测状态未写入。" + ex.Message; }
            _fieldTestBusy = false;
        }
    }

    private object FinishFieldTrial()
    {
        _fieldTestTimer.Stop();
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(Close));
        return new { finished = true };
    }

    private bool FieldHasPairedDocument(PixelFrame frame) => _document is { } document
        && document.FrameRevision == frame.Revision && document.Target == frame.Target
        && document.CapturedAt == frame.CapturedAt && document.ProfileRevision == _profileRevision;

    private PixelFrame FieldCurrentFrame(bool requireMatchedDocument)
    {
        var frame = _frame ?? throw new InvalidOperationException("尚无实测画面，请等待后重试。");
        if (!_capture.IsRunning || _capture.CurrentTarget != frame.Target || frame.Target.ProcessId != _fieldTestPid || frame.Target.WindowTitle != _fieldTestTitle || DateTimeOffset.UtcNow - frame.CapturedAt > TimeSpan.FromSeconds(2.5))
            throw new InvalidOperationException("实测画面已过期或身份改变，请等待新画面。");
        // The published frame/document pair is replaced together on the UI thread.
        // A newer in-flight OCR pass does not invalidate that completed, still-fresh pair.
        if (requireMatchedDocument && !FieldHasPairedDocument(frame))
            throw new InvalidOperationException("当前画面与OCR尚未配对，稍后用新请求ID重试。");
        return frame;
    }

    private object FieldSnapshot(string id)
    {
        var frame = FieldCurrentFrame(true);
        var stem = "snapshot-" + DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss-fff", System.Globalization.CultureInfo.InvariantCulture) + "-" + id;
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(Bitmap(frame)));
        using (var stream = File.Open(Path.Combine(_fieldTestDirectory!, stem + ".png"), FileMode.CreateNew, FileAccess.Write, FileShare.None)) encoder.Save(stream);
        FieldWriteJson(stem + ".json", new { version = 1, frame = FieldFrame(frame), document = FieldDocument(_document), rawScene = _update.RawScene.ToString(), stableScene = _update.StableScene.ToString(), mapOpen = _update.MapIsOpen, profileRevision = _profileRevision });
        _fieldReferenceFrame = frame; _fieldReferenceMapOpen = _update.MapIsOpen && _update.RawScene == VisionScene.Map;
        _fieldTestLastSnapshot = stem;
        return new { png = stem + ".png", metadata = stem + ".json", targetId = frame.Target.TargetId, generation = frame.Target.Generation, referenceFrameRevision = frame.Revision, mapOpen = _fieldReferenceMapOpen };
    }

    private object FieldApplyProfile(JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object) throw new InvalidOperationException("profile请求需要payload对象。");
        var settings = _settings;
        if (payload.TryGetProperty("regions", out var regions))
        {
            foreach (var region in regions.EnumerateObject())
            {
                var rect = region.Value.ValueKind == JsonValueKind.Null ? (NormalizedRect?)null : FieldRect(region.Value);
                settings = region.Name switch
                {
                    "mapRegion" => settings with { MapRegion = rect ?? throw new InvalidOperationException("地图标题区域不能为空。") },
                    "lootRegion" => settings with { LootRegion = rect ?? throw new InvalidOperationException("掉落识别区域不能为空。") },
                    "inventoryRegion" => settings with { InventoryRegion = rect ?? throw new InvalidOperationException("背包识别区域不能为空。") },
                    "lootNameRegion" => settings with { LootNameRegion = rect ?? throw new InvalidOperationException("掉落名称区域不能为空。") },
                    "inventoryNameRegion" => settings with { InventoryNameRegion = rect ?? throw new InvalidOperationException("背包名称区域不能为空。") },
                    "lootAffixRegion" => settings with { LootAffixRegion = rect },
                    "inventoryAffixRegion" => settings with { InventoryAffixRegion = rect },
                    "inventoryListRegion" => settings with { InventoryListRegion = rect },
                    _ => throw new InvalidOperationException("未支持的识别区域：" + region.Name)
                };
            }
        }
        string Words(string name, string old) => payload.TryGetProperty(name, out var value) ? value.GetString() is { Length: > 0 and <= 512 } text ? text : throw new InvalidOperationException("关键词格式无效。") : old;
        settings = settings with { MapKeywords = Words("mapKeywords", settings.MapKeywords), LootKeywords = Words("lootKeywords", settings.LootKeywords), InventoryKeywords = Words("inventoryKeywords", settings.InventoryKeywords) };
        if (payload.TryGetProperty("character", out var character))
        {
            var text = character.GetString();
            if (text is null || !_characters.Items.Cast<string>().Contains(text, StringComparer.Ordinal)) throw new InvalidOperationException("角色不在当前支持列表。");
            settings = settings with { Character = text };
        }
        if (payload.TryGetProperty("candidateContext", out var context))
        {
            var value = context.GetString();
            if (value is not ("unknown" or "ground" or "shop" or "orb")) throw new InvalidOperationException("候选来源无效。");
            settings = settings with { CandidateContext = value };
        }
        if (payload.TryGetProperty("language", out var language))
        {
            var text = language.GetString();
            if (text is null || !_ocr.InstalledLanguages.Contains(text, StringComparer.Ordinal)) throw new InvalidOperationException("本机没有请求的OCR语言。");
            settings = settings with { Language = text };
        }
        if (payload.TryGetProperty("inventoryColumns", out var columns))
        {
            var count = columns.GetInt32(); if (count is < 1 or > 3) throw new InvalidOperationException("背包列数必须在1到3之间。");
            settings = settings with { InventoryColumns = count };
        }
        HeaderTemplate? header = _header;
        if (payload.TryGetProperty("trainMapHeader", out var train) && train.GetBoolean())
        {
            var reference = FieldReference(payload, false);
            header = TrainHeader(reference, settings.MapRegion) ?? throw new InvalidOperationException("所选地图标题区域缺少可辨识纹理。");
        }
        VisionCoordinator.ValidateProfile(settings.Profile(_profileRevision + 1, header));
        _settings = settings; _header = header; _mapWords.Text = settings.MapKeywords; _lootWords.Text = settings.LootKeywords; _inventoryWords.Text = settings.InventoryKeywords;
        _characters.SelectedItem = settings.Character; _languages.SelectedItem = settings.Language ?? _languages.SelectedItem; _inventoryLayout.SelectedIndex = settings.InventoryColumns - 1;
        _settings.Save(); RebuildVision(); _paused = false; RenderAdvice(); _status.Text = "实测设置已更新，识别继续。";
        return new { profileRevision = _profileRevision, character = settings.Character, language = _languages.SelectedItem as string };
    }

    private object FieldConfirmPosition(JsonElement payload)
    {
        var slotId = payload.GetProperty("slotId").GetString() ?? "";
        var position = payload.GetProperty("position").GetString() ?? "";
        var revision = payload.GetProperty("expectedObservationRevision").GetInt64();
        var existing = _owned.Where(item => item.SlotId == slotId).ToArray();
        if (slotId.Length is < 1 or > 160 || existing.Length != 1 || !existing[0].Weapon.IsResolved
            || existing[0].Weapon.Target != _capture.CurrentTarget || existing[0].Weapon.Target.ProcessId != _fieldTestPid
            || !SetOwnedPosition(slotId, position, revision)) throw new InvalidOperationException("持有记录或来源已变化，请重新核对后确认位置。");
        return new { slotId, position, observationRevision = existing[0].Weapon.FrameRevision, observedAt = existing[0].Weapon.CapturedAt, positionConfirmedAt = _owned.Single(item => item.SlotId == slotId).PositionConfirmedAt };
    }

    private PixelFrame FieldReference(JsonElement payload, bool requireMap)
    {
        var reference = _fieldReferenceFrame ?? throw new InvalidOperationException("请先请求一张配对的实测截图。");
        if (payload.GetProperty("targetId").GetString() != reference.Target.TargetId || payload.GetProperty("generation").GetInt64() != reference.Target.Generation || payload.GetProperty("referenceFrameRevision").GetInt64() != reference.Revision)
            throw new InvalidOperationException("请求与保存的参考画面不匹配。");
        var current = FieldCurrentFrame(false);
        if (current.Target != reference.Target || requireMap && (!_fieldReferenceMapOpen || !_update.MapIsOpen || _update.RawScene != VisionScene.Map))
            throw new InvalidOperationException("参考画面或当前画面不属于同一已打开地图，请重新截图。");
        return reference;
    }

    private object FieldCalibrate(JsonElement payload)
    {
        var reference = FieldReference(payload, true);
        var points = payload.GetProperty("points");
        if (points.ValueKind != JsonValueKind.Array || points.GetArrayLength() is < 3 or > 8) throw new InvalidOperationException("标定需要3到8个真实归一化地图点。");
        var marks = new List<LiveMark>();
        foreach (var value in points.EnumerateArray())
        {
            var point = new NormalizedPoint(value.GetProperty("x").GetDouble(), value.GetProperty("y").GetDouble());
            if (!point.IsValid) throw new InvalidOperationException("标定点必须在当前画面0到1范围。");
            var name = value.TryGetProperty("name", out var label) ? label.GetString() : null;
            if (name is { Length: > 80 }) throw new InvalidOperationException("地图点名称过长。");
            marks.Add(new(name ?? (marks.Count == 0 ? "当前位置" : "实测地标 " + marks.Count), point));
        }
        var anchors = marks.Take(3).Select((mark, index) => new MapAnchor("field-" + index, mark.Point, mark.Point)).ToImmutableArray();
        var mapId = "field-map-" + reference.Target.TargetId;
        var result = MapCalibration.Create(mapId, MapCoordinateSpace.CurrentCapturedView, reference.Target, NormalizedRect.FullFrame, anchors, reference.Revision);
        if (!result.IsValid || result.Calibration is null) throw new InvalidOperationException(string.Join(" ", result.Errors));
        var pendingTracker = new MapPatchTracker(); pendingTracker.Train(reference, anchors);
        var current = FieldCurrentFrame(false); var tracked = pendingTracker.Track(current);
        if (tracked.Length != anchors.Length) throw new InvalidOperationException("参考地标与最新画面已不匹配，请重新截图。");
        var projection = result.Calibration.Project(mapId, MapCoordinateSpace.CurrentCapturedView, current.Target, NormalizedRect.FullFrame, [.. marks.Select(mark => mark.Point)], tracked, current.Revision, _geometryRevision + 1, true);
        if (!projection.IsValid) throw new InvalidOperationException(string.Join(" ", projection.Gaps));
        _tracker.Train(reference, anchors); _calibration = result.Calibration; _mapId = mapId; _geometryRevision++;
        _routeSession = null; _routePlan = null; _anchorInputs.Clear(); _anchorNode.Visibility = Visibility.Collapsed;
        _marks.Clear(); _marks.AddRange(marks); _marking = false; _drawingRegion = false; _paused = false; RenderMarks(); UpdateOverlay(current);
        return new { referenceFrameRevision = reference.Revision, currentFrameRevision = current.Revision, marks = marks.Count, overlayVisible = _overlay.IsVisible, coordinateSpace = "CurrentCapturedView", suppliedConnectionsOnly = true };
    }

    private static NormalizedRect FieldRect(JsonElement value)
    {
        var rect = new NormalizedRect(value.GetProperty("x").GetDouble(), value.GetProperty("y").GetDouble(), value.GetProperty("width").GetDouble(), value.GetProperty("height").GetDouble());
        if (!rect.IsValid) throw new InvalidOperationException("识别区域必须为有效的归一化矩形。");
        return rect;
    }

    private object? FieldFrame(PixelFrame? frame) => frame is null ? null : new { targetId = frame.Target.TargetId, title = frame.Target.WindowTitle, processId = frame.Target.ProcessId, generation = frame.Target.Generation, frame.Width, frame.Height, frame.Revision, frame.CapturedAt };
    private object? FieldDocument(OcrDocument? document) => document is null ? null : new { targetId = document.Target.TargetId, generation = document.Target.Generation, document.FrameRevision, document.CapturedAt, document.ProfileRevision, lines = document.Lines.Take(512).Select(line => new { line.Text, line.Bounds, line.Confidence }).ToArray() };
    private static object? FieldWeapon(ObservedWeapon? weapon) => weapon is null ? null : new { weapon.CatalogId, weapon.DisplayName, weapon.WeaponFamily, weapon.IsResolved, weapon.FrameRevision, weapon.CapturedAt, weapon.VisibleUpgradeSuffix, weapon.CatalogBuild, weapon.CatalogFingerprint, weapon.PossibleCatalogIds, visibleAffixes = weapon.VisibleAffixes.Select(effect => new { effect.CatalogId, effect.Name, effect.Evidence }).ToArray(), weapon.UnknownAffixText, weapon.Gaps };

    private object FieldPlan()
    {
        var options = RunSettings();
        var advice = BuildGuide.Rank(options, _owned.Where(i => i.Weapon.Target == _boundTarget));
        return new
        {
            temporary = _settings.Temporary, playSurface = _board != null, preparation = _preparation.ToString(), _capture.CopyIntervalMs, options.Character, options.TeamPlay,
            options.Nightlord, observed = _readings.Boss, advice.Counter, advice.CounterReady,
            build = advice.Active.Spec.Name, advice.Pinned, advice.Active.Evidence,
            options.CurrentLevel, confirmedVessel = options.Opening?.Vessel, confirmedRelics = options.Opening?.Items.Length ?? 0
        };
    }

    private void FieldWriteStatus()
    {
        if (_fieldTestDirectory is null) return;
        var targetMatches = _windowHandle == _fieldTestHwnd && _frame?.Target.ProcessId == _fieldTestPid && _frame.Target.WindowTitle == _fieldTestTitle;
        var relicCard = targetMatches && _update.StableScene == VisionScene.Relics ? _overlay.VisibleCard : null;
        var planState = targetMatches ? FieldPlan() : null;
        var rite = targetMatches && _update.StableScene == VisionScene.Relics ? new
        {
            hint = relicCard?.Rite, slot = _relicObservation?.Slot, stable = _relicStable, character = _relicObservation?.Character,
            item = _relicObservation?.Name, effects = _relicObservation?.Effects, comparison = _relicObservation?.IsComparisonCandidate,
            current = _currentRiteItem?.Effects, gap = _relicObservation?.Gap,
            slots = _riteVisit.Slots.Select(r => r?.Effects).ToArray()
        } : null;
        FieldWriteJson("status.json", new
        {
            version = 1, enabled = _fieldTestEnabled, at = DateTimeOffset.UtcNow, appProcessId = Environment.ProcessId,
            requested = new { hwnd = _fieldTestHwnd.ToInt64().ToString(System.Globalization.CultureInfo.InvariantCulture), processId = _fieldTestPid, title = _fieldTestTitle },
            connected = _connected && _windowHandle == _fieldTestHwnd, targetMatches, captureRunning = _capture.IsRunning, previewPaused = _paused, ocrBusy = _busy,
            state = _state.Text, status = _status.Text, fault = _fieldTestFault ?? _capture.LastFault, profileRevision = _profileRevision,
            frame = targetMatches ? FieldFrame(_frame) : null, document = targetMatches ? FieldDocument(_document) : null,
            scene = new { raw = _update.RawScene.ToString(), stable = _update.StableScene.ToString(), _update.MapIsOpen, _update.SuppressOverlay, _update.Accepted, _update.FrameRevision },
            profile = new { _settings.MapRegion, _settings.LootRegion, _settings.InventoryRegion, _settings.LootNameRegion, _settings.InventoryNameRegion, _settings.LootAffixRegion, _settings.InventoryAffixRegion, _settings.InventoryListRegion, _settings.MapKeywords, _settings.LootKeywords, _settings.InventoryKeywords, _settings.InventoryColumns, _settings.Character, _settings.Language, _settings.CandidateContext },
            plan = planState, rite,
            candidate = targetMatches ? FieldWeapon(_update.SelectedWeapon) : null,
            owned = targetMatches ? _owned.Select(item => new { weapon = FieldWeapon(item.Weapon), item.Position, item.SlotId, item.PositionConfirmedAt }).ToArray() : [],
            mapDirection = targetMatches && _update.MapIsOpen ? _mapDirection : null,
            journey = targetMatches && (_update.MapIsOpen ? _mapDirection?.Journey : _fieldJourney) is { } plan ? new { plan.Objective, plan.GoalName, plan.NextName, plan.Reason, plan.Readiness, plan.Steps, approached = plan.Visited.Count } : null, overlayVisible = _overlay.IsVisible, gameOverlayMode = _gameOverlayMode, gameOverlayEnabled = _gameOverlayEnabled, calibrated = _calibration is not null,
            marks = _marks.Select(mark => new { mark.Name, x = mark.Point.X, y = mark.Point.Y }).ToArray(),
            referenceFrame = FieldFrame(_fieldReferenceFrame), referenceFrameRevision = _fieldReferenceFrame?.Revision, referenceMapOpen = _fieldReferenceMapOpen,
            lastRequestId = _fieldTestLastId, lastSnapshot = _fieldTestLastSnapshot, relicCard, visibleCard = targetMatches ? _overlay.VisibleCard : null,
            diagnostics = new { textReader = WeaponTextReader.Status, source = "selected-window-only", automaticFramePersistence = false, directory = "local/field-test", requestsConsumed = _fieldTestSeenIds.Count }
        });
        var key = $"{_connected}|{_update.RawScene}|{_update.StableScene}|{_update.MapIsOpen}|{_overlay.IsVisible}|{_calibration is not null}|{_frame?.Target.Generation}|{_overlay.VisibleCard?.Body}|{_overlay.VisibleCard?.Rite?.Reason}|{_update.SelectedWeapon?.DisplayName}|{_owned.Count}|{_mapDirection?.Journey.NextName}|{_settings.PreferredBuild}";
        if (key != _fieldTransitionKey)
        {
            _fieldTransitionKey = key;
            var path = Path.Combine(_fieldTestDirectory, _fieldTransitionFile);
            if (!File.Exists(path) || new FileInfo(path).Length < 8_388_608)
                File.AppendAllText(path, JsonSerializer.Serialize(new { at = DateTimeOffset.UtcNow, _connected, raw = _update.RawScene.ToString(), stable = _update.StableScene.ToString(), mapOpen = _update.MapIsOpen, overlayVisible = _overlay.IsVisible, calibrated = _calibration is not null, frame = FieldFrame(_frame), profileRevision = _profileRevision, plan = planState, rite, candidate = targetMatches ? FieldWeapon(_update.SelectedWeapon) : null,
                    owned = targetMatches ? _owned.Select(o => o.Weapon.DisplayName).ToArray() : [],
                    next = targetMatches ? _mapDirection?.Journey.NextName ?? _fieldJourney?.NextName : null,
                    relicCard, visibleCard = _overlay.VisibleCard }, FieldJson).ReplaceLineEndings("") + Environment.NewLine);
        }
    }

    private void FieldWriteJson(string name, object value)
    {
        if (_fieldTestDirectory is null) throw new InvalidOperationException("实测目录未初始化。");
        var destination = Path.Combine(_fieldTestDirectory, name); var temporary = destination + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(value, FieldJson));
        File.Move(temporary, destination, true);
    }
}
