using System.Collections.Immutable;
using System.IO;
using System.Text.Json;
using NightreignCompanion.Vision;

namespace NightreignCompanion.App;

// Sparse colour samples are trained from the owner's labelled 1080p map and kept locally.
internal sealed class MapIconGuide
{
    internal sealed record Sample(int X, int Y, byte R, byte G, byte B);
    internal sealed record Profile(Sample[] Church, HeaderTemplate[]? MapControls, Sample[]? Grace = null, Sample[]? Tunnel = null, Sample[]? Township = null, Sample[]? Fire = null);
    internal ImmutableArray<HeaderTemplate> Controls => _profile.MapControls is { Length: 2 } pair ? [.. pair] : [];
    internal sealed record Direction(NormalizedPoint Player, NormalizedPoint Destination, LiveJourney Journey)
    {
        internal bool Coaching { get; init; }
        internal JourneyPoi? Meeting { get; init; }
        internal MapViewLandmarks.Transform Mapping { get; init; } = new(1, 0, 0);
        public double Zoom { get; init; }
        internal MapViewLandmarks? Reference { get; init; }
        internal MapViewLandmarks? DetailReference { get; init; }
        internal MapViewLandmarks.Transform? DetailMapping { get; init; }
        internal DateTimeOffset ScannedAt { get; init; }
        internal DateTimeOffset CircleAt { get; init; }
        internal DateTimeOffset BlueAt { get; init; }
        internal MapCircle? LastBlue { get; init; }
        internal bool CanGuideAt(DateTimeOffset at) =>
            PlayerVisible && !NeedsBoundary && (at - LastPlayerAt).TotalSeconds is >= 0 and <= 20 &&
            (Journey.Circle is not { Manual: false } || (at - CircleAt).TotalSeconds is >= 0 and <= 6);
        internal Direction PauseArrival(bool lost) => this with
        {
            PlayerVisible = PlayerVisible && !lost,
            Journey = Journey.PauseArrival()
        };
        internal MapCircle? DetectedCircle { get; init; }
        internal bool NeedsBoundary { get; init; }
        internal bool CircleInView { get; init; } = true;
        internal bool RecentBoundary => !CircleInView && !NeedsBoundary && Journey.Circle is { Manual: false };
        internal MapCircle? ProjectedBoundary => Journey.Circle is { } circle && (circle.Manual || RecentBoundary) ?
            circle with { Center = Mapping.Apply(circle.Center), Radius = circle.Radius * Mapping.Scale } : null;
        internal NormalizedPoint ToReference(NormalizedPoint view) => new((view.X - Mapping.X) / Mapping.Scale, (view.Y - Mapping.Y) / Mapping.Scale);

        internal Direction? MarkCircle(NormalizedPoint center, NormalizedPoint edge)
        {
            if (!PlayerVisible || !MapViewLandmarks.Panel.Contains(edge) ||
               !MapViewLandmarks.Panel.Contains(Mapping.Apply(center))) return null;
            var radius = LiveJourney.Distance(center, ToReference(edge));
            var circle = new MapCircle(center, radius, Manual: true);
            var limit = DetectedCircle ?? (Journey.Circle is { Manual: false } known ? known : null);
            if (radius is < .01 or > .26 || !NeedsBoundary && limit?.Encloses(circle) == false) return null;
            return this with { DetectedCircle = limit, NeedsBoundary = false, Journey = Journey.WithCircle(circle) };
        }
        internal Direction RestoreCircle(DateTimeOffset now) => this with
        {
            NeedsBoundary = DetectedCircle is not null && now - CircleAt > TimeSpan.FromSeconds(6),
            Journey = Journey.WithCircle(DetectedCircle)
        };
        internal NormalizedPoint ReferencePlayer { get; init; }
        internal DateTimeOffset LastPlayerAt { get; init; }
        public bool PlayerVisible { get; init; } = true;
        internal string BoundaryNotice { get; init; } = "";
        internal ImmutableArray<JourneyStep> PreviousStops { get; init; } = [];
        internal bool LabelsOnly => !Journey.HasNext && !PreviousStops.IsEmpty && (NeedsBoundary || !PlayerVisible);
        internal string ViewLabel => (Math.Abs(Mapping.Scale - 1) > .04 ? $"地图 ×{Mapping.Scale:0.0}" : "地图") +
            (RecentBoundary ? Journey.Circle!.Blue ? " · 上次蓝圈" : " · 上次白圈" : "");
        internal WaypointNote? Task => PlayerVisible && !NeedsBoundary ? WaypointCoach.At(Journey, ReferencePlayer) : null;
        internal int ActionIndex => Task switch
        {
            null => Journey.Next,
            { Searched: >= 0 } note => note.Searched,
            _ => Journey.Nearby(ReferencePlayer)
        };
        internal string Lead
        {
            get
            {
                if (NeedsBoundary) return "缩小地图，确认圈线";
                if (!PlayerVisible) return BoundaryNotice.Length > 0 ? (BoundaryNotice.Contains("圈") ? "先确认位置和圈线" : "重新定位后再选路") :
                    Journey.HasNext ? "路线预览  ·  " + Journey.NextName + (Offscreen ? "在图外" : "") : "缩小地图，找到蓝色箭头";
                if (!Journey.HasNext && Journey.DecisionNeeds is { Urgent: false, Recovery: false } state && Journey.PendingPrison(state))
                    return !state.HasStoneswordKey ? "先找石剑钥匙" : "先整备，再去指定监牢";
                if (!Journey.HasNext) return "暂时没有合适的下一站";
                return LiveJourney.Bearing(Player, Destination) + "   " + Journey.NextName + (Offscreen ? "（图外）" : "");
            }
        }
        internal string Guidance => NeedsBoundary ? Journey.Reason : !PlayerVisible ?
            (BoundaryNotice.Length > 0 ? BoundaryNotice : "玩家不在画面内，编号只表示计划顺序。") +
            "缩小地图或移回蓝色箭头，恢复导航。" : Journey.Reason;
        internal Direction Plan(JourneyNeeds needs, DateTimeOffset at, bool observe = true)
        {
            if (NeedsBoundary) return this with
            {
                Destination = Player,
                PreviousStops = Journey.HasNext ? Journey.Steps : PreviousStops,
                Journey = Journey.WithCircle(Journey.Circle) with
                {
                    Objective = needs.Objective,
                    Readiness = needs.Readiness,
                    Reason = "圈线已过期，灰色地标仅供定位。缩小地图查看圈线，或在本局面板手标。"
                }
            };
            if (!PlayerVisible)
            {
                // Browsing another part of the map is not a movement observation.
                // Break arrival continuity and never start a new leg at the old position.
                var preview = Journey.PauseArrival() with { Objective = needs.Objective, Readiness = needs.Readiness };
                var notice = BoundaryNotice;
                if (preview.HasNext && (needs.Urgent || preview.Returning || !preview.PlannedFor(needs)))
                {
                    notice = needs.Recovery ? "状态需要休整，先别接战。" :
                        needs.Urgent || preview.Returning ? "先确认圈线，暂停绕路。" : "本局需求已变，旧路线已暂停。";
                    preview = preview.WithCircle(preview.Circle);
                }
                return this with { Journey = preview, BoundaryNotice = notice, Destination = preview.HasNext ? Mapping.Apply(preview.Destination) : Player };
            }
            var journey = Journey.Advance(ReferencePlayer, needs, at, observeArrival: observe);
            return this with { Journey = journey, PreviousStops = [], Destination = journey.HasNext ? Mapping.Apply(journey.Destination) : Player };
        }

        internal LiveJourney? ChooseEndpoint(NormalizedPoint view)
        {
            if (NeedsBoundary || !PlayerVisible || !MapViewLandmarks.Panel.Contains(view)) return null;
            var reference = ToReference(view);
            if (Journey.Circle is { } circle && !circle.Contains(reference)) return null;
            var closest = Enumerable.Range(0, Journey.Points.Length).Where(i => Journey.Points[i].Kind != PoiKind.Destination)
                .Where(i => LiveJourney.Distance(Journey.Points[i].Position, reference) * Mapping.Scale <= .012)
                .OrderBy(i => LiveJourney.Distance(Journey.Points[i].Position, reference)).FirstOrDefault(-1);
            if (closest >= 0)
            {
                if (Journey.Excluded.ContainsKey(closest) || Journey.Completed.Contains(closest)) return null;
                var result = Journey.WithEndpoint(closest);
                return result.Endpoint == closest ? result : null;
            }
            if (Journey.Points.Length >= 128) return null;
            var added = Journey with { Points = Journey.Points.Add(new(PoiKind.Destination, reference)) };
            return added.WithEndpoint(added.Points.Length - 1);
        }
        internal (GeometryProjection Projection, ImmutableArray<LiveMark> Marks) Geometry(long revision)
        {
            var marks = ImmutableArray.CreateBuilder<LiveMark>();
            marks.Add(new(PlayerVisible ? "当前位置" : "", Player, Hidden: !PlayerVisible));
            if (Meeting is { } meet)
            {
                var flag = Mapping.Apply(meet.Position);
                var visible = MapViewLandmarks.Panel.Contains(flag);
                if (visible) marks.Add(new(meet.Kind == PoiKind.Destination ? "集合" : "集合 · " + meet.Name,
                    flag, LandmarkOnly: true, Meeting: true));
                return (new(visible, [], [], revision), marks.ToImmutable());
            }
            if (LabelsOnly)
            {
                foreach (var step in PreviousStops.Where(s => s.Index >= 0))
                {
                    var point = Mapping.Apply(step.Point);
                    if (!MapViewLandmarks.Panel.Contains(point)) continue;
                    var suffix = !NeedsBoundary && Journey.Circle?.Contains(step.Point) == false ? " · 圈外" : "";
                    marks.Add(new(step.Name + suffix, point, LandmarkOnly: true));
                }
                return (new(marks.Count > 1, [], [], revision), marks.ToImmutable());
            }
            foreach (var step in Journey.Steps) marks.Add(new(step.Name, Mapping.Apply(step.Point)));
            if (!Coaching && Task is { Alternative: >= 0 } tip && !Journey.Steps.Any(s => s.Index == tip.Alternative))
            {
                var option = Journey.Points[tip.Alternative];
                var location = Mapping.Apply(option.Position);
                if (MapViewLandmarks.Panel.Contains(location))
                    marks.Add(new(option.Name + " · " + tip.Label, location, LandmarkOnly: true));
            }
            var segments = marks.Zip(marks.Skip(1), (a, b) => a.Hidden || b.LandmarkOnly ? null : MapCalibration.Clip(a.Point, b.Point, MapViewLandmarks.Panel))
                .OfType<ProjectedSegment>().ToImmutableArray();
            return (new(Journey.HasNext && !NeedsBoundary, segments, [], revision), marks.ToImmutable());
        }
        internal string StopLabel(JourneyStep step) => MapViewLandmarks.Panel.Contains(Mapping.Apply(step.Point))
            ? step.Name : step.Name + " · 图外";
        public bool Offscreen => Journey.HasNext && !MapViewLandmarks.Panel.Contains(Destination);
    }
    internal MapSymbolLibrary Symbols { get; set; } = MapSymbolLibrary.Load();
    private readonly Profile _profile;
    private MapIconGuide(Profile profile) => _profile = profile;

    internal static MapIconGuide Empty() => new(new([], null));
    internal static MapIconGuide? Load()
    {
        var path = Path.Combine(RepositoryPaths.FindRoot(), "local", "settings", "map-icons.json");
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 65536) return null;
            var profile = JsonSerializer.Deserialize<Profile>(File.ReadAllText(path));
            static bool Valid(Sample[]? points) => points is { Length: >= 12 and <= 128 }
                && points.All(p => p is not null && p.X is >= -36 and <= 36 && p.Y is >= -36 and <= 36);
            if (profile?.MapControls is { } controls) foreach (var control in controls) TemplateCorrelation.Validate(control);
            return profile is not null && Valid(profile.Church) && (profile.Grace is null || Valid(profile.Grace)) && (profile.Tunnel is null || Valid(profile.Tunnel)) && (profile.Township is null || Valid(profile.Township)) && (profile.Fire is null || Valid(profile.Fire)) ? new(profile) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { return null; }
    }

    internal Direction? Detect(PixelFrame frame, JourneyNeeds needs, Direction? previous = null)
        => Observe(frame, previous)?.Plan(needs, frame.CapturedAt);

    internal Direction? Observe(PixelFrame frame, Direction? previous = null)
    {
        if (Math.Abs((double)frame.Width / frame.Height - 16d / 9) > .03 || frame.Height < 540) return null;
        var player = LocatePlayer(frame);
        var symbols = GraceSymbols(frame, out var zoom);
        var landmarks = MapViewLandmarks.Read(frame, symbols);
        var mapping = previous?.Reference?.Register(landmarks, previous.Mapping);
        // A deep zoom may show only two graces. Permit one registration
        // against a detail view independently tied to the overview. Never
        // use a bridged image as the next reference (no cumulative drift).
        var verified = mapping is { Scale: > 1.2 or < .82 };
        if (mapping == null && previous is { DetailReference: { } detail, DetailMapping: { } from } &&
            detail.Register(landmarks) is { Scale: >= .8 and <= 1.25 } local)
        {
            mapping = new(from.Scale * local.Scale, local.Scale * from.X + local.X, local.Scale * from.Y + local.Y);
        }
        var sameView = mapping is not null && previous is not null;
        // A failed match must not discard visits or exclusions. A true session
        // boundary clears the reference before this method is called.
        if (!sameView && (player is null || previous?.Reference is not null)) return null;
        var ring = MapCircle.Detect(frame, allowPartial: mapping is { Scale: > 1.15 });
        // An unregistered view must not silently lose safety constraints.
        if (!sameView && previous is not null && (previous.Journey.Excluded.Count > 0 ||
            previous.Journey.Completed.Count > 0 || previous.Journey.Endpoint >= 0 || previous.Journey.Circle is { Manual: true } ||
            previous.Journey.Circle is not null && ring is null)) return null;
        mapping ??= new(1, 0, 0);
        NormalizedPoint ToReference(NormalizedPoint p) => new((p.X - mapping.X) / mapping.Scale, (p.Y - mapping.Y) / mapping.Scale);

        var journey = sameView ? previous!.Journey : new LiveJourney();
        var scanAt = sameView ? previous!.ScannedAt : DateTimeOffset.MinValue;
        if (frame.CapturedAt - scanAt > TimeSpan.FromSeconds(8)
            || sameView && Math.Abs(previous!.Zoom - zoom) > .15 && frame.CapturedAt - scanAt > TimeSpan.FromSeconds(1))
        {
            var points = journey.Points.ToBuilder();
            foreach (var site in Symbols.Scan(frame, zoom))
            {
                var reference = ToReference(site.Position);
                var found = Enumerable.Range(0, points.Count).FirstOrDefault(i => points[i].Kind != PoiKind.Destination && LiveJourney.Distance(points[i].Position, reference) < .006, -1);
                if (found < 0 && points.Count < 128) points.Add(site with { Position = reference });
                else if (found >= 0 && points[found].Kind == site.Kind && site.Tag.Length > 0 && points[found].Tag.Length == 0)
                    points[found] = points[found] with { Tag = site.Tag };
            }
            void Add(PoiKind kind, Sample[]? template, int tolerance)
            {
                if (template is null || template.Length == 0 || Symbols.Has(kind) && points.Any(p => p.Kind == kind)) return;
                var locations = kind == PoiKind.Grace
                    ? LocateGraces(frame, landmarks.GoldCandidates, template, symbols)
                    : Locate(frame, template, tolerance, 1);
                if (kind != PoiKind.Grace && locations.Count == 0)
                    locations.AddRange(Locate(frame, template, tolerance, zoom > 1.15 ? zoom : .78));
                foreach (var point in locations)
                {
                    var reference = ToReference(point);
                    if (points.Count < 128 && !points.Any(p => p.Kind != PoiKind.Destination && LiveJourney.Distance(p.Position, reference) < .006))
                        points.Add(new(kind, reference));
                }
            }
            Add(PoiKind.Church, _profile.Church, 20);
            if (_profile.Grace is not null) Add(PoiKind.Grace, _profile.Grace, 23);
            else foreach (var p in symbols)
            {
                var reference = ToReference(p);
                if (points.Count < 128 && !points.Any(old => LiveJourney.Distance(old.Position, reference) < .006))
                    points.Add(new(PoiKind.Grace, reference));
            }
            Add(PoiKind.Tunnel, _profile.Tunnel, 18);
            Add(PoiKind.Township, _profile.Township, 17);
            if (!points.Any(p => p.Affinity == "火")) Add(PoiKind.FireSite, _profile.Fire, 17);
            foreach (var icon in EvergaolDetector.Locate(frame))
            {
                var reference = ToReference(icon);
                if (reference.IsValid && points.Count < 128 && !points.Any(p => p.Kind != PoiKind.Destination &&
                    LiveJourney.Distance(p.Position, reference) < .006)) points.Add(new(PoiKind.Evergaol, reference));
            }
            journey = journey with { Points = points.ToImmutable() };
            scanAt = frame.CapturedAt;
        }
        var detected = sameView ? previous!.DetectedCircle : null;
        var notice = !player.HasValue && sameView ? previous!.BoundaryNotice : "";
        var priorStops = sameView && frame.CapturedAt - previous!.LastPlayerAt <= TimeSpan.FromSeconds(45)
            ? journey.HasNext ? journey.Steps : previous.PreviousStops : ImmutableArray<JourneyStep>.Empty;
        // The old blue ring may reappear under a fading forecast. Do not
        // expand over a fresh white boundary while changing map scale.
        var latestBlue = sameView ? previous!.LastBlue : null;
        var blueAt = sameView ? previous!.BlueAt : default;
        if (ring is { Blue: true })
        {
            var blue = new MapCircle(ToReference(ring.Center), ring.Radius / mapping.Scale, true);
            if (detected is { Blue: false } forecast && !AcceptBlue(forecast, blue, latestBlue,
                    frame.CapturedAt - previous!.CircleAt, frame.CapturedAt - blueAt, player.HasValue && mapping.Scale <= 1.05))
                ring = null;
            latestBlue = blue;
            blueAt = frame.CapturedAt;
        }
        if (ring is not null)
        {
            var circle = new MapCircle(ToReference(ring.Center), ring.Radius / mapping.Scale, ring.Blue);
            if (detected is null || detected.Blue != circle.Blue || LiveJourney.Distance(detected.Center, circle.Center) > .003 ||
                Math.Abs(detected.Radius - circle.Radius) > .003) detected = circle;
            if (journey.Circle != detected && !(journey.Circle is { Manual: true } area && detected.Encloses(area)))
            {
                if (!player.HasValue)
                {
                    var outside = priorStops.FirstOrDefault(s => s.Index >= 0 && !detected.Contains(s.Point));
                    var name = detected.Blue ? "蓝圈" : "白圈";
                    notice = outside is null ? name + "已变化，暂停旧路线。" : outside.Name + "已在" + name + "外，先别绕过去。";
                }
                journey = journey.WithCircle(detected);
                if (journey.Endpoint >= 0 && !detected.Contains(journey.Points[journey.Endpoint].Position))
                    journey = journey.WithEndpoint(-1);
            }
        }
        var circleAt = ring is not null ? frame.CapturedAt : sameView ? previous!.CircleAt : default;
        var needsBoundary = journey.Circle is { Manual: false } && frame.CapturedAt - circleAt > TimeSpan.FromSeconds(6);
        if (journey.Points.IsEmpty && journey.Circle is null) return null;
        var refPlayer = player is { } actual ? ToReference(actual) : sameView ? previous!.ReferencePlayer : (NormalizedPoint?)null;
        if (refPlayer is not { } origin) return null;
        var lastSeen = player.HasValue ? frame.CapturedAt : previous!.LastPlayerAt;
        var start = player ?? mapping.Apply(origin);
        if (frame.CapturedAt < lastSeen) return null;
        return new(start, start, journey)
        {
            Mapping = mapping,
            Zoom = zoom,
            Reference = sameView ? previous!.Reference : landmarks,
            DetailReference = verified ? landmarks : previous?.DetailReference,
            DetailMapping = verified ? mapping : previous?.DetailMapping,
            ReferencePlayer = origin,
            CircleAt = circleAt,
            LastBlue = latestBlue,
            BlueAt = blueAt,
            DetectedCircle = detected,
            CircleInView = ring != null,
            NeedsBoundary = needsBoundary,
            BoundaryNotice = notice,
            PreviousStops = priorStops,
            LastPlayerAt = lastSeen,
            PlayerVisible = player.HasValue,
            ScannedAt = scanAt
        };
    }

    internal static bool AcceptBlue(MapCircle forecast, MapCircle blue, MapCircle? prior,
        TimeSpan forecastAge, TimeSpan blueAge, bool overview)
    {
        // A blue ring which has closed to the forecast is safe to accept.
        if (LiveJourney.Distance(forecast.Center, blue.Center) + blue.Radius <= forecast.Radius + .006) return true;
        // A new day can expand the area. Require a visible player on the
        // overview and consecutive consistent readings after the white expires.
        return overview && forecastAge.TotalSeconds > 6 && blueAge.TotalSeconds is > 0 and <= 2 &&
            prior != null && LiveJourney.Distance(prior.Center, blue.Center) <= .003 &&
            Math.Abs(prior.Radius - blue.Radius) <= .003;
    }

    // The arrow rotates with the player. Measure the two concentric blue/white
    // rings rather than the arrow, its heading, or the terrain behind its centre.
    private static NormalizedPoint? LocatePlayer(PixelFrame frame)
    {
        var scale = frame.Height / 1080d;
        var offsets = new (int Outer, int OuterEdge, int Inner, int InnerEdge)[16];
        for (var i = 0; i < offsets.Length; i++)
        {
            var angle = (i * 5 % 16) * Math.PI / 8;
            int Offset(double radius) => (int)Math.Round(Math.Cos(angle) * radius * scale) * 4
                + (int)Math.Round(Math.Sin(angle) * radius * scale) * frame.Stride;
            offsets[i] = (Offset(25), Offset(23), Offset(17), Offset(15));
        }
        var bytes = frame.Bgra.Span;
        (int X, int Y, int Votes)? best = null;
        for (var y = (int)(frame.Height * .16); y < frame.Height * .85; y++)
            for (var x = (int)(frame.Width * .57); x < frame.Width * .95; x++)
            {
                var start = y * frame.Stride + x * 4;
                var votes = 0;
                for (var i = 0; i < offsets.Length; i++)
                {
                    var (outer, edge, inner, inside) = offsets[i];
                    if (bytes[start + edge] - bytes[start + edge + 2] > 35 && bytes[start + inside] - bytes[start + inside + 2] > 35
                        && bytes[start + outer + 2] - bytes[start + edge + 2] > 30 && bytes[start + inner + 2] - bytes[start + inside + 2] > 25) votes++;
                    if (i + 1 - votes > 6) break;
                }
                if (votes < 10) continue;
                if (best is { } previous && (Math.Abs(x - previous.X) >= 8 * scale || Math.Abs(y - previous.Y) >= 8 * scale)) return null;
                if (best is null || votes > best.Value.Votes) best = (x, y, votes);
            }
        return best is { } hit ? new NormalizedPoint((double)hit.X / frame.Width, (double)hit.Y / frame.Height) : null;
    }

    // The gold dot, dark inner band and pale rim survive scaling more
    // reliably than the individual pixels of the original 1080p template.
    internal static List<NormalizedPoint> GraceSymbols(PixelFrame frame) => GraceSymbols(frame, out _);
    internal static List<NormalizedPoint> GraceSymbols(PixelFrame frame, out double zoom)
    {
        zoom = 1;
        var pixels = frame.Bgra.Span;
        var unit = frame.Height / 1080d;
        var rings = new List<(int Inner, int Outer)[]>();
        for (int radius = Math.Max(4, (int)(unit * 5)); radius <= unit * 20; radius++)
        {
            var ring = new (int, int)[16];
            for (int j = 0; j < ring.Length; j++)
            {
                var angle = j * 5 * Math.PI / 8;
                int Offset(double r) => (int)Math.Round(r * Math.Cos(angle)) * 4 + (int)Math.Round(r * Math.Sin(angle)) * frame.Stride;
                ring[j] = (Offset(radius * .65), Offset(radius));
            }
            rings.Add(ring);
        }
        var hits = new List<(int X, int Y, int Score, int Radius)>();
        var candidates = 0;
        for (int y = (int)(frame.Height * .165); y < frame.Height * .84; y++)
            for (int x = (int)(frame.Width * .57); x < frame.Width * .95; x++)
            {
                int start = y * frame.Stride + x * 4;
                var g = pixels[start + 1]; var r = pixels[start + 2];
                if (g < 153 || r < 177 || g - pixels[start] < 38 || r - g is < 3 or > 50) continue;
                if (++candidates > 14000 * unit * unit) return [];
                foreach (var ring in rings)
                {
                    int misses = 0, contrast = 0;
                    foreach (var (inner, outer) in ring)
                    {
                        int i = start + inner, o = start + outer;
                        int change = pixels[o + 1] - pixels[i + 1];
                        if (change >= 24 && pixels[i + 1] - pixels[i] >= 23 && pixels[o + 1] >= 138 && pixels[o + 1] - pixels[o] >= 20 && pixels[i + 2] > pixels[i + 1] + 8)
                            contrast += Math.Min(90, change);
                        else if (++misses > 7) break;
                    }
                    if (misses > 7 || contrast < 561) continue;
                    int k = hits.FindIndex(h => Math.Abs(x - h.X) < 10 * unit && Math.Abs(y - h.Y) < 10 * unit);
                    var radius = rings.IndexOf(ring) + Math.Max(4, (int)(unit * 5));
                    if (k < 0) hits.Add((x, y, contrast, radius));
                    else if (hits[k].Score < contrast) hits[k] = (x, y, contrast, radius);
                    if (hits.Count > 32) return [];
                }
            }
        if (hits.Count >= 3)
        {
            var median = hits.Select(h => h.Radius).Order().ElementAt(hits.Count / 2) / unit;
            zoom = new[] { .75, 1, 1.36, 1.89, 2.5 }.MinBy(r => Math.Abs(median - 8.1 * r));
        }
        return hits.Select(h => new NormalizedPoint((double)h.X / frame.Width, (double)h.Y / frame.Height)).ToList();
    }

    private static List<NormalizedPoint> LocateGraces(PixelFrame frame, IReadOnlyList<NormalizedPoint> seeds, Sample[] signature, List<NormalizedPoint> results)
    {
        if (results.Count >= 4) return results;
        var pixels = frame.Bgra.Span;
        var unit = frame.Height / 1080d;
        foreach (var seed in seeds)
        {
            var cx = (int)(seed.X * frame.Width);
            var cy = (int)(seed.Y * frame.Height);
            var best = 3 * signature.Length * 28;
            NormalizedPoint? match = null;
            for (var size = 6; size <= 24; size++)
                for (var dy = -3; dy <= 3; dy++)
                    for (var dx = -3; dx <= 3; dx++)
                    {
                        int error = 0;
                        foreach (var s in signature)
                        {
                            var x = cx + (int)Math.Round((dx + s.X * size / 12d) * unit);
                            var y = cy + (int)Math.Round((dy + s.Y * size / 12d) * unit);
                            var i = y * frame.Stride + x * 4;
                            error += Math.Abs(pixels[i] - s.B) + Math.Abs(pixels[i + 1] - s.G) + Math.Abs(pixels[i + 2] - s.R);
                            if (error >= best) break;
                        }
                        if (error >= best) continue;
                        best = error;
                        match = new((cx + dx * unit) / frame.Width, (cy + dy * unit) / frame.Height);
                    }
            if (match is { } point) results.Add(point);
        }
        return results;
    }

    private static List<NormalizedPoint> Locate(PixelFrame frame, Sample[] points, int threshold, double iconSize)
    {
        var scale = frame.Height / 1080d * iconSize;
        var pixels = frame.Bgra.Span;
        var offsets = points.Select(p => (int)Math.Round(p.Y * scale) * frame.Stride + (int)Math.Round(p.X * scale) * 4).ToArray();
        var hits = new List<(int X, int Y, int Error)>();
        for (var y = (int)(frame.Height * .16); y < frame.Height * .85; y++)
            for (var x = (int)(frame.Width * .57); x < frame.Width * .95; x++)
            {
                var start = y * frame.Stride + x * 4;
                var error = 0;
                for (var i = 0; i < points.Length; i++)
                {
                    var offset = start + offsets[i];
                    var p = points[i];
                    error += Math.Abs(pixels[offset] - p.B) + Math.Abs(pixels[offset + 1] - p.G) + Math.Abs(pixels[offset + 2] - p.R);
                    if (i == 2 && error > 3 * 3 * (threshold + 16) || i == 7 && error > 3 * 8 * (threshold + 7) || error > 3 * points.Length * threshold) break;
                    if (i != points.Length - 1) continue;
                    var index = 0;
                    while (index < hits.Count && (Math.Abs(x - hits[index].X) >= 12 * scale || Math.Abs(y - hits[index].Y) >= 12 * scale)) index++;
                    if (index == hits.Count) hits.Add((x, y, error));
                    else if (error < hits[index].Error) hits[index] = (x, y, error);
                    if (hits.Count > 24) return [];
                }
            }
        return hits.Select(h => new NormalizedPoint((double)h.X / frame.Width, (double)h.Y / frame.Height)).ToList();
    }
}
