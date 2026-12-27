using System.IO;
using System.Windows;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

internal sealed partial class LivePilotWindow
{
    internal async Task ReplayRelicsAsync(IEnumerable<string> images, string report)
    {
        LoadRelicReader();
        if(_relicReader is null)throw new InvalidOperationException(_relicLoadGap);
        var results=new List<object>();
        foreach(var name in images)
        {
            if(Path.GetFileName(name)!=name || !(name.EndsWith(".jpg",StringComparison.OrdinalIgnoreCase)||name.EndsWith(".png",StringComparison.OrdinalIgnoreCase)))throw new ArgumentException("Expected private reference filename.");
            using var stream=File.OpenRead(Path.Combine(RepositoryPaths.FindRoot(),"local","validation","relic-reference",name));
            var bitmap=new FormatConvertedBitmap(BitmapFrame.Create(stream),PixelFormats.Bgra32,null,0);
            int w=bitmap.PixelWidth,h=bitmap.PixelHeight;var bytes=new byte[checked(w*h*4)];bitmap.CopyPixels(bytes,w*4,0);
            var target=new CaptureIdentity("reference-replay",name,Environment.ProcessId,w,h);
            var at=DateTimeOffset.UtcNow;var frame=new PixelFrame(w,h,w*4,bytes,1,at,target);
            var language=name.Contains("-zh",StringComparison.Ordinal)?"zh-Hans-CN":"en-US";
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var doc=await LiveOcrPipeline.ReadAsync(_ocr,frame,CurrentProfile(),_catalog,language,_shutdown.Token,_relicReader, inspectingRelics: true);
            // Reference fixture time is simulated; this is not a live latency acceptance check.
            var observation=_relicReader.Read(frame,doc,at);
            results.Add(new {name,ocrMs=watch.ElapsedMilliseconds,scene=VisionCoordinator.Classify(frame,doc.Lines,CurrentProfile()).ToString(),observation,
                left=observation.IsComparisonCandidate ? _relicReader.ReadLeft(frame,doc,at) : null,lines=doc.Lines});
            _ocr.Reset();
        }
        File.WriteAllText(report,JsonSerializer.Serialize(results,new JsonSerializerOptions {WriteIndented=true}));
    }
    private void SavePlayPreview(string path)
    {
        UpdateLayout();
        var proof=new RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,96,96,PixelFormats.Pbgra32);
        proof.Render(this);
        var file=new PngBitmapEncoder();
        file.Frames.Add(BitmapFrame.Create(proof));
        using var output=File.Create(path);
        file.Save(output);
    }
    internal async Task ReplayOverlayAsync(IEnumerable<string> images, string report)
    {
        var client = await InstalledClient.Begin();
        var results = new List<object>();
        var sequence = images.FirstOrDefault() == "--sequence";
        var files = images.Skip(sequence ? 1 : 0).ToArray();
        OpeningSelection? practice = null;
        if (files is ["--trial", var role, var lord, var party, ..])
        {
            PrepareFieldPlan(role, lord, party);
            practice = new(role, lord, "", party == "team", null);
            files = files[4..];
        }
        var at = DateTimeOffset.UtcNow;
        long revision=0;
        string? overview = null;
        var output=Path.Combine(RepositoryPaths.FindRoot(),"local","validation","expedition");
        Directory.CreateDirectory(output);
        if (_board is not null)
        {
            _status.Text="启动游戏后点连接游戏，或打开地图推演。";
            SavePlayPreview(Path.Combine(output,"dashboard.png"));
        }
        foreach (var name in files)
        {
            if (Path.GetFileName(name) != name || !name.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Expected a private field-test PNG filename.");
            var path = Path.Combine(RepositoryPaths.FindRoot(), "local", "field-test", name);
            using var stream = File.OpenRead(path);
            var bitmap = new FormatConvertedBitmap(BitmapFrame.Create(stream), PixelFormats.Bgra32, null, 0);
            var w = bitmap.PixelWidth; var h = bitmap.PixelHeight;
            var bytes = new byte[checked(w*h*4)]; bitmap.CopyPixels(bytes, w*4, 0);
            var target = new CaptureIdentity("offline-replay", "offline-replay", Environment.ProcessId, w, h);
            var profile = CurrentProfile();
            var coordinator = new VisionCoordinator(profile, _catalog); coordinator.SetTarget(target);
            if (!sequence || _boundTarget!=target)
            {
                ResetExpedition();
                if (practice != null) ApplyOpening(practice);
                _runEndObserved = false;
                _owned.Clear();
                _mapDirection = _lastMapDirection = null;
                overview = null;
                _fieldJourney = null;
            }
            _boundTarget=target;
            at=at.AddSeconds(3);
            revision+=4;
            var input = new PixelFrame(w,h,w*4,bytes,revision,at,target);
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            var document = await LiveOcrPipeline.ReadAsync(_ocr,input,profile,_catalog,_settings.Language,_shutdown.Token);
            var recognitionMs = elapsed.ElapsedMilliseconds;
            // Repeated pixels exercise the stability gate, not live transition timing.
            for (int i=3; i>=0; i--)
            {
                var time = at.AddMilliseconds(-600*i);
                _replayClock = time;
                var frame = new PixelFrame(w,h,w*4,bytes,revision-i,time,target);
                _document=document with { CapturedAt=time, FrameRevision=revision-i, ProfileRevision=_profileRevision };
                var slot = _settings.InventoryListRegion == null ? InventoryCursor.Locate(frame) : null;
                _update = coordinator.Process(frame, _document, time, slot);
                _preparation = PreparationReader.Read(frame, _document, _update.RawScene, _update.StableScene);
                if (_update.Accepted) _party.Observe(frame, _document, _preparation);
                if (_update.Accepted && _update.RawScene is not (VisionScene.Results or VisionScene.Relics) &&
                    (_update.RawScene == VisionScene.Map || ExpeditionHud.Visible(frame)))
                    AcceptReadings(_readings.Observe(frame, _document,
                        _update.RawScene == VisionScene.Map ? _mapIcons?.Symbols.IdentifyBoss(input) ?? "" : ""));
                _frame = frame;
                if (profile.InventoryItemNameRegion is { } caption) _carried.Observe(frame, _update, _document, caption);
                ObserveInventoryDetail(frame,_update);
                if (_update.RawScene != VisionScene.Map) ObserveRunBoundary();
            }
            _frame=input;
            var needs = JourneyState(input,document);
            _mapDirection = _update.MapIsOpen ? _mapIcons?.Detect(input, needs, _lastMapDirection) : null;
            if (_mapDirection is { } current && !ReferenceEquals(current.Reference, _lastMapDirection?.Reference)) overview = name;
            _lastMapDirection = _mapDirection ?? _lastMapDirection?.PauseArrival(lost: _update.MapIsOpen);
            _fieldJourney = !_update.MapIsOpen && _lastMapDirection is { } last && last.CanGuideAt(at)
                ? last.Journey.Advance(last.ReferencePlayer, needs, at, observeArrival: false) : null;
            if (_update.RawScene == VisionScene.Map) ObserveRunBoundary();
            results.Add(new { name, previewed = _preparation == Preparation.Departure ? ExpeditionParty.Highlight(document) : "",
                manualPlan = practice == null ? null : new { practice.Role, practice.Nightlord, practice.Team }, overview = _mapDirection is null || name == overview ? null : overview, recognitionMs, client = client.Status.ToString(), party = _party.Observed, hudPresent = _readings.InField(input), runes = _readings.RecentRunes(at, needs.Level), held=_owned.Select(o=>o.Weapon.DisplayName).ToArray(), carried=_carried.Active(_boundTarget, at).ToArray(),
                keyEvidence=StoneswordKey.Evidence(input, _update, _document!), needs,
                registered=_mapDirection?.Mapping, totalMs=elapsed.ElapsedMilliseconds, landmarks=_update.MapIsOpen ? MapViewLandmarks.Read(input, MapIconGuide.GraceSymbols(input)).GoldCandidates.Count : 0, graceSymbols=_update.MapIsOpen ? MapIconGuide.GraceSymbols(input) : [], reader=WeaponTextReader.Status, highlight=InventoryCursor.Locate(input), scene=_update.StableScene.ToString(), cursor=_update.StableScene==VisionScene.Inventory ? InventoryCursor.Locate(input) : null, circle=_mapDirection?.Journey.Circle, selected=_update.SelectedWeapon?.DisplayName, resolved=_update.SelectedWeapon?.IsResolved,
                direction=_mapDirection, plan=_mapDirection is { } route ? new { route.Journey.Objective, route.Journey.NextName,
                    route.Journey.GoalName, route.Journey.Reason,route.Journey.Steps, route.Journey.Readiness, boss=_mapIcons?.Symbols.IdentifyBoss(input), points=route.Journey.Points.Select(p=>new {p.Name,p.Position}), observed=route.Journey.Points.GroupBy(p=>p.Kind).ToDictionary(g=>g.Key.ToString(),g=>g.Count()) } : null,
                deficit=HudHasHealthDeficit(input), preparation=_preparation.ToString(), suppressed=SuppressPreparationOverlay, card=GameCard(true), strip=GameCard(true).Readiness, pin=GameCard(true).Pin, yaw=HudCompass.Heading(input), task=_mapDirection?.Task, hud=document.Lines.Where(l=>l.Bounds.Y<.12).Select(l=>new {l.Text,l.Bounds}), lines=document.Lines.Select(l=>l.Text) });
            var card=GameCard(true);
            if(_board is not null)
            {
                var settings=RunSettings() with {CurrentLevel=needs.Level};
                var rank=BuildGuide.Rank(settings,_owned);
                _state.Text="本机回放 · "+SceneName(_update.StableScene);
                _status.Text="截图回放，仅用于检查本局计划。";
                _board.Render(settings,rank,[.._owned],_mapDirection,card);
                SavePlayPreview(Path.Combine(output,"board-"+name));
            }
            if (_update.StableScene==VisionScene.Inventory) card=card with {Placement=OverlayPlacement.Equipment};
            var drawing=new LiveOverlay.LiveOverlayDrawing();
            var overlay=_mapDirection?.Geometry(input.Revision);
            drawing.Update(overlay?.Projection,overlay?.Marks ?? [],null,card,_settings.OverlayScale,_settings.OverlayOpacity,_settings.OverlayCorner);
            drawing.Measure(new Size(w,h));
            drawing.Arrange(new Rect(0,0,w,h));
            drawing.UpdateLayout();
            var bg=new DrawingVisual();
            using(var dc=bg.RenderOpen()) dc.DrawImage(bitmap,new Rect(0,0,w,h));
            var preview=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            preview.Render(bg);
            if (!SuppressPreparationOverlay) preview.Render(drawing);
            var png=new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(preview));
            using var file=File.Create(Path.Combine(output,name));
            png.Save(file);
            _ocr.Reset();
        }
        _replayClock = null;
        File.WriteAllText(report,JsonSerializer.Serialize(results,new JsonSerializerOptions { WriteIndented=true }));
    }
}
