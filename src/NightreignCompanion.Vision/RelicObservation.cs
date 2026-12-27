using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace NightreignCompanion.Vision;

// Native color codes are source metadata, not the Core enum's integer values.
public enum ObservedRelicColor { Unknown = -1, Red = 0, Blue = 1, Yellow = 2, Green = 3, Universal = 4 }
public sealed record RelicIdentity(string Id, ImmutableArray<string> Aliases, int Color, bool Deep, int EffectCount, int PhysicalRow);
public sealed record VesselIdentity(string Id, ImmutableArray<string> Aliases, int Hero, ImmutableArray<int> Slots, int PhysicalRow);
public sealed record RelicCatalog(int SchemaVersion, string Build, string SourceFingerprint, ImmutableArray<RelicIdentity> Relics, ImmutableArray<VesselIdentity> Vessels)
{
    public static RelicCatalog Load(string json)
    {
        if(json.Length>2_000_000) throw new ArgumentException("遗物目录过大。");
        using var document=JsonDocument.Parse(json,new JsonDocumentOptions {MaxDepth=16});
        void CheckKeys(JsonElement element)
        {
            if(element.ValueKind==JsonValueKind.Object){var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);foreach(var p in element.EnumerateObject()){if(!names.Add(p.Name))throw new ArgumentException("遗物目录字段重复。");CheckKeys(p.Value);}}
            else if(element.ValueKind==JsonValueKind.Array)foreach(var e in element.EnumerateArray())CheckKeys(e);
        }
        CheckKeys(document.RootElement);
        var data=JsonSerializer.Deserialize<RelicCatalog>(json,new JsonSerializerOptions {PropertyNameCaseInsensitive=true,MaxDepth=16}) ?? throw new ArgumentException("遗物目录为空。");
        if(data.SchemaVersion!=1 || string.IsNullOrWhiteSpace(data.Build) || (data.SourceFingerprint is null || data.SourceFingerprint.Length!=64) || data.Relics.IsDefault || data.Relics.Length>5000 || data.Vessels.IsDefault || data.Vessels.Length>500)
            throw new ArgumentException("遗物目录身份或范围无效。");
        if(data.Relics.Any(r=>r is null || string.IsNullOrWhiteSpace(r.Id) || r.PhysicalRow<0 || r.Color is <0 or >4 || r.EffectCount is <0 or >3 || r.Aliases.IsDefaultOrEmpty || r.Aliases.Any(string.IsNullOrWhiteSpace))
            ||data.Vessels.Any(v=>v is null || string.IsNullOrWhiteSpace(v.Id) || v.PhysicalRow<0 || v.Hero is <0 or >255 || v.Slots.IsDefault || v.Slots.Length!=3 || v.Slots.Any(c=>c is <0 or >4) || v.Aliases.IsDefaultOrEmpty || v.Aliases.Any(string.IsNullOrWhiteSpace))
            ||data.Relics.Select(r=>r.Id).Distinct().Count()!=data.Relics.Length || data.Vessels.Select(v=>v.Id).Distinct().Count()!=data.Vessels.Length)
            throw new ArgumentException("遗物目录行无效或重复。");
        return data;
    }
}
public enum RelicReadProblem { None, Layout, Role, Catalog, Detail, Ambiguous, Color, Effects }

public sealed record RelicScreenObservation
{
    public required CaptureIdentity Target {get;init;}
    public long Revision {get;init;}
    public DateTimeOffset CapturedAt {get;init;}
    public bool IsRelicMenu {get;init;}
    public bool IsVesselMenu {get;init;}
    public bool IsComparisonCandidate {get;init;}
    public int Slot { get; init; }
    public bool IsDepthSlot => Slot is >= 4 and <= 6;
    public string Character {get;init;}="";
    public string Vessel {get;init;}="";
    public string ContextLabel {get;init;}="";
    public ImmutableArray<ObservedRelicColor> Slots {get;init;}=[];
    public string Name {get;init;}="";
    public ObservedRelicColor Color {get;init;}=ObservedRelicColor.Unknown;
    public ImmutableArray<string> Effects {get;init;}=[];
    public ImmutableArray<string> NativeIds {get;init;}=[];
    public RelicReadProblem Problem { get; init; }
    public string Gap {get;init;}="";
    public bool Complete => Name.Length>0 && Color is >=ObservedRelicColor.Red and <=ObservedRelicColor.Green && !Effects.IsEmpty;
    public string ItemKey => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("|",ItemCatalog.Normalize(Name),(int)Color,string.Join("|",Effects.Select(ItemCatalog.Normalize))))));
    public string StabilityKey => Character+"|"+Slot+"|"+Vessel+"|"+ContextLabel+"|"+IsComparisonCandidate+"|"+string.Join(",",Slots)+"|"+(Complete?ItemKey:"incomplete")+"|"+Gap;
}

public sealed class RelicScreenReader(RelicCatalog metadata, ItemCatalog effects)
{
    private const int AllHeroes = 11; // HERO_VESSEL: All
    public static readonly NormalizedRect TitleRegion=new(.065,.025,.23,.075);
    public static readonly NormalizedRect DetailRegion=new(.125,.685,.30,.23);
    public static readonly NormalizedRect IconRegion=new(.052,.695,.065,.133);
    private static readonly NormalizedRect IconCenterRegion = new(.065, .725, .035, .061);
    private static readonly string[] Roles=["", "追踪者","守护者","铁眼","女爵","无赖","复仇者","隐士","执行者","学者","送葬者"];
    private static readonly string[] EnglishRoles=["", "WYLDER","GUARDIAN","IRONEYE","DUCHESS","RAIDER","REVENANT","RECLUSE","EXECUTOR","SCHOLAR","UNDERTAKER"];
    // The catalog is immutable for this reader. Normalize each alias once,
    // keeping all distinct rows so homonyms remain ambiguous.
    // Chinese OCR may render the same name using the traditional glyph.
    private static string NameKey(string text) => ItemCatalog.Normalize(text).Replace('膩', '腻');
    private readonly ILookup<string, RelicIdentity> _names = metadata.Relics
        .SelectMany(r => r.Aliases.Select(NameKey).Distinct().Select(key => (key, r)))
        .ToLookup(pair => pair.key, pair => pair.r, StringComparer.Ordinal);
    private readonly ILookup<string, VesselIdentity> _vessels = metadata.Vessels
        .SelectMany(v => v.Aliases.Select(ItemCatalog.Normalize).Distinct().Select(key => (key, v)))
        .ToLookup(pair => pair.key, pair => pair.v, StringComparer.Ordinal);
    public static bool HasSlotCursor(PixelFrame frame) => RelicSlotCursor.Locate(frame) > 0;
    private static readonly NormalizedRect SlotHeader = new(.05, .22, .35, .045);
    public static bool HasSlotHeading(ImmutableArray<OcrLine> lines) => !lines.IsDefault && lines.Any(line =>
        SlotHeader.Contains(line.Bounds.Center) && SlotCaption(ItemCatalog.Normalize(line.Text)) > 0);
    private readonly Dictionary<string,string[]> _effects=effects.Effects.SelectMany(e=>e.VerifiedAliases.Select(a=>(Key:NormalizeEffect(a),Name:e.Name)))
        .GroupBy(p=>p.Key).ToDictionary(g=>g.Key,g=>g.Select(p=>p.Name).Distinct().ToArray(),StringComparer.Ordinal);
    public static readonly NormalizedRect ComparisonNameRegion = new(.5625, .69, .36, .058);
    public bool HasComparisonDetail(ImmutableArray<OcrLine> lines)
    {
        if (lines.IsDefault) return false;
        var footer = lines.Any(line => line.Bounds.X > .50 && line.Bounds.Y > .90
            && (ItemCatalog.Normalize(line.Text).Contains("登记") || ItemCatalog.Normalize(line.Text).Contains("FAVORITE")));
        var namedCandidate = lines.Any(line => ComparisonNameRegion.Contains(line.Bounds.Center)
            && _names.Contains(NameKey(line.Text)));
        return footer || namedCandidate;
    }
    public static bool HasTitle(ImmutableArray<OcrLine> lines)=> !lines.IsDefault && lines.Any(l=>TitleRegion.Contains(l.Bounds.Center) && ItemCatalog.Normalize(l.Text) is "遗物仪式" or "遺物儀式" or "RELICRITES");
    public RelicScreenObservation Read(PixelFrame frame,OcrDocument doc,DateTimeOffset now) =>
        ReadPanel(frame, doc, now, false);

    // Both sides use the same immutable frame, name, icon and full-effect checks.
    public RelicScreenObservation ReadLeft(PixelFrame frame,OcrDocument doc,DateTimeOffset now) =>
        ReadPanel(frame, doc, now, true);

    private RelicScreenObservation ReadPanel(PixelFrame frame,OcrDocument doc,DateTimeOffset now, bool left)
    {
        var result=new RelicScreenObservation {Target=frame.Target,Revision=frame.Revision,CapturedAt=frame.CapturedAt};
        if(doc.Target!=frame.Target || doc.FrameRevision!=frame.Revision || doc.CapturedAt!=frame.CapturedAt || now-frame.CapturedAt>TimeSpan.FromSeconds(2.5) || frame.CapturedAt>now.AddMilliseconds(100)
            ||doc.Lines.IsDefault ||doc.Lines.Length>4096 ||doc.Lines.Any(l=>l is null ||!l.Bounds.IsValid ||string.IsNullOrWhiteSpace(l.Text))) return result with {Gap="等待同一来源的新画面。"};
        if(!HasTitle(doc.Lines))return result;
        result=result with {IsRelicMenu=true};
        if(frame.Height<540 || Math.Abs((double)frame.Width/frame.Height-16d/9)>.035)return result with {Problem = RelicReadProblem.Layout, Gap = "当前遗物布局需校准，暂不写入。"};
        var roleLines=doc.Lines.Where(l=>new NormalizedRect(.06,.105,.34,.057).Contains(l.Bounds.Center)).Select(l=>ItemCatalog.Normalize(l.Text)).ToHashSet();
        var roles=Enumerable.Range(1,10).Where(i=>roleLines.Contains(Roles[i])||roleLines.Contains(EnglishRoles[i])||i==3&&roleLines.Contains("铁之眼")).ToArray();
        if(roles.Length==0)
            roles=doc.Lines.Where(l=>new NormalizedRect(.05,.21,.35,.55).Contains(l.Bounds.Center))
                .SelectMany(l=>_vessels[ItemCatalog.Normalize(l.Text)].Where(v=>v.Hero is >=1 and <=10).Select(v=>v.Hero)).Distinct().ToArray();
        if(roles.Length!=1)return result with {Problem = RelicReadProblem.Role, Gap = "角色标签未读清，停留片刻。"};
        int hero=roles[0];result=result with {Character=Roles[hero]};
        if(effects.Build!=metadata.Build)return result with {Problem = RelicReadProblem.Catalog, Gap = "遗物与词条目录版本不一致。"};

        var vesselLines=doc.Lines.Where(l=>new NormalizedRect(.05,.21,.35,.55).Contains(l.Bounds.Center))
            .Select(l=>(Line:l,Matches:_vessels[ItemCatalog.Normalize(l.Text)].Where(v=>v.Hero is 0 or AllHeroes || v.Hero==hero).ToArray()))
            .Where(p=>p.Matches.Length==1).Select(p=>(p.Line,Vessel:p.Matches[0],Score:OutlineScore(frame,p.Line.Bounds))).OrderByDescending(p=>p.Score).ToArray();
        if(vesselLines.Length>0)
        {
            result = result with { IsVesselMenu = true };
            if(vesselLines[0].Score<.65 || vesselLines.Length>1 && vesselLines[0].Score-vesselLines[1].Score<.25)
                return result with {Gap="等待当前容器的选中边框稳定。"};
            var chosen=vesselLines[0];
            var label = chosen.Vessel.Aliases.First(alias => ItemCatalog.Normalize(alias) == ItemCatalog.Normalize(chosen.Line.Text));
            return result with {Vessel=label,NativeIds=[chosen.Vessel.Id],Slots=[..chosen.Vessel.Slots.Select(c=>(ObservedRelicColor)c)],Gap="容器槽色已从名称与原始表核对。打开遗物详情继续采集。"};
        }
        var headers = doc.Lines.Where(line => SlotHeader.Contains(line.Bounds.Center))
            .Select(line => ItemCatalog.Normalize(line.Text)).ToArray();
        var captions = headers.Select(SlotCaption).Where(i => i > 0).Distinct().ToArray();
        var border = RelicSlotCursor.Locate(frame);
        var comparison = !left && HasComparisonDetail(doc.Lines);
        if (captions.Length > 1 || captions.Length == 1 && border != 0 && border != captions[0])
            return result with { IsComparisonCandidate = comparison, Gap = "切换槽位中，稍停一下。" };
        result = result with { IsComparisonCandidate = comparison, Slot = captions.FirstOrDefault(border),
            ContextLabel = string.Join(" ", headers.Where(caption => SlotCaption(caption) == 0)) };
        if (result.IsDepthSlot) return result with { Gap = "深层槽单独生效，普通征战先看前三槽。" };
        var nameRegion = comparison ? ComparisonNameRegion : new NormalizedRect(.125,.69,.30,.058);
        var detailRegion = comparison ? new NormalizedRect(.5625, .685, .36, .23) : DetailRegion;
        var iconRegion = comparison ? IconRegion with { X = IconRegion.X + .4375 } : IconRegion;
        var centerRegion = comparison ? IconCenterRegion with { X = IconCenterRegion.X + .4375 } : IconCenterRegion;
        var nameLines=doc.Lines.Where(l=>nameRegion.Contains(l.Bounds.Center))
            .Select(l=>(Line:l,Matches:_names[NameKey(l.Text)].ToArray())).Where(p=>p.Matches.Length>0).ToArray();
        if(nameLines.Length!=1)return result with {Problem = RelicReadProblem.Detail, Gap = "停在单件遗物详情，汇总页不会加入收藏。"};
        var selected=nameLines[0];var identities=selected.Matches;
        if(identities.Any(r=>r.Deep) || identities.Select(r=>(r.Color,r.EffectCount)).Distinct().Count()!=1 || identities[0].EffectCount<1)
            return result with {Problem = RelicReadProblem.Ambiguous, Gap = "深层遗物或同名配置不唯一，暂缓加入。"};
        var color=ReadColor(frame,iconRegion);
        // Small gems can have a clear center below the full icon's coverage threshold.
        if (color == ObservedRelicColor.Unknown) color = ReadColor(frame, centerRegion);
        if(color==ObservedRelicColor.Unknown || (int)color!=identities[0].Color)return result with {Problem = RelicReadProblem.Color, Gap = "遗物图标颜色与名称未相互确认。"};
        var lines=doc.Lines.Where(l=>detailRegion.Contains(l.Bounds.Center)&&l.Bounds.Y>selected.Line.Bounds.Y+selected.Line.Bounds.Height*.65
                && ItemCatalog.Normalize(l.Text) is not ("-" or "—" or "–"))
            .OrderBy(l=>l.Bounds.Y).ThenBy(l=>l.Bounds.X).ToArray();
        if(lines.Length is <1 or >12)return result with {Problem = RelicReadProblem.Effects, Gap = "词条未完整显示。"};
        var parsed=new List<string>();
        bool Parse(int position)
        {
            if(position==lines.Length)return parsed.Count==identities[0].EffectCount;
            if(parsed.Count>=identities[0].EffectCount)return false;
            var caption="";
            for(int end=position;end<Math.Min(position+4,lines.Length);end++)
            {
                caption+=lines[end].Text;
                if(!_effects.TryGetValue(NormalizeEffect(caption),out var known) || known.Select(ItemCatalog.Normalize).Distinct().Count()!=1)continue;
                parsed.Add(known[0].Replace("\r", "").Replace("\n", ""));if(Parse(end+1))return true;parsed.RemoveAt(parsed.Count-1);
            }
            return false;
        }
        if(!Parse(0))return result with {Problem = RelicReadProblem.Effects, Gap = $"这件应显示 {identities[0].EffectCount} 条词条，尚未完整核对。请停留或展开详情。"};
        var nativeName=identities[0].Aliases.First(a=>NameKey(a)==NameKey(selected.Line.Text));
        return result with {Name=nativeName,Color=color,Effects=[..parsed],NativeIds=[..identities.Select(r=>r.Id)],Gap=""};
    }
    private static int SlotCaption(string caption)
    {
        int prefix = caption.StartsWith("空格", StringComparison.Ordinal) ? 2 :
            caption.StartsWith("SLOT", StringComparison.Ordinal) ? 4 : 0;
        return prefix != 0 && caption.Length == prefix + 1 && caption[prefix] is >= '1' and <= '6' ?
            caption[prefix] - '0' : 0;
    }

    private static string NormalizeEffect(string text)
    {
        var value=ItemCatalog.Normalize(text);
        // OCR brackets may vary, but the enclosed role and every caption character must still match.
        if(value.Length>2 && "([〔〖【".Contains(value[0]))
        {
            var end=value.IndexOfAny([')',']','〕','〗','】']);
            if(end>0)value="【"+value[1..end]+"】"+value[(end+1)..];
        }
        return value.Replace(',', '，').Replace('“', '"').Replace('”', '"');
    }
    private static double OutlineScore(PixelFrame frame,NormalizedRect name)
    {
        // The outline extends past the three item squares; item highlights cannot substitute for it.
        double best=0;
        for(double y=name.Y+name.Height+.002;y<Math.Min(.84,name.Y+name.Height+.028);y+=1d/frame.Height)
        {
            int yes=0,total=0;
            for(double x=.285;x<.37;x+=2d/frame.Width)
            {
                var at=(int)(y*frame.Height)*frame.Stride+(int)(x*frame.Width)*4;var p=frame.Bgra.Span;
                if(p[at]>105 && p[at+1]>85 && p[at+2]>65 && Math.Abs(p[at]-p[at+2])<90)yes++;total++;
            }
            best=Math.Max(best,(double)yes/Math.Max(1,total));
        }
        return best;
    }
    public static ObservedRelicColor ReadColor(PixelFrame frame,NormalizedRect region)
    {
        if(!region.IsValid)return ObservedRelicColor.Unknown;
        var counts=new int[4];int samples=0;
        for(int y=(int)(region.Y*frame.Height);y<(region.Y+region.Height)*frame.Height;y+=2)
        for(int x=(int)(region.X*frame.Width);x<(region.X+region.Width)*frame.Width;x+=2)
        {
            int at=y*frame.Stride+x*4;var p=frame.Bgra.Span;double b=p[at],g=p[at+1],r=p[at+2];samples++;
            double max=Math.Max(r,Math.Max(g,b)),min=Math.Min(r,Math.Min(g,b));if(max<65||max-min<35||(max-min)/max<.33)continue;
            var hue=max==r?60*((g-b)/(max-min)%6):max==g?60*((b-r)/(max-min)+2):60*((r-g)/(max-min)+4);if(hue<0)hue+=360;
            int index=hue<22||hue>345?0:hue>=180&&hue<=260?1:hue>=25&&hue<=65?2:hue>=90&&hue<180?3:-1;
            if(index>=0)counts[index]++;
        }
        var sorted=Enumerable.Range(0,4).OrderByDescending(i=>counts[i]).ToArray();
        return counts[sorted[0]]>=Math.Max(12,samples*.025) && counts[sorted[0]]>=counts[sorted[1]]*1.8 ? (ObservedRelicColor)sorted[0] : ObservedRelicColor.Unknown;
    }
}

public sealed class RelicObservationGate
{
    private RelicScreenObservation? _previous;private long _revision;private CaptureIdentity? _source;
    public void Reset(){_previous=null;_revision=0;_source=null;}
    public bool Accept(RelicScreenObservation value,DateTimeOffset now)
    {
        if(_source!=value.Target){Reset();_source=value.Target;}
        if(value.Revision<=_revision)return false;_revision=value.Revision;
        bool valid=value.IsRelicMenu && value.Character.Length>0 && (value.Complete||value.Slots.Length==3)
            && now-value.CapturedAt<=TimeSpan.FromSeconds(2.5)&&value.CapturedAt<=now.AddMilliseconds(100);
        if(!valid){_previous=null;return false;}
        var stable=_previous is {} old && value.CapturedAt-old.CapturedAt>=TimeSpan.FromMilliseconds(100)
            && value.CapturedAt-old.CapturedAt<=TimeSpan.FromSeconds(3)&&old.StabilityKey==value.StabilityKey;
        if(_previous is null || _previous.StabilityKey!=value.StabilityKey || value.CapturedAt-_previous.CapturedAt>=TimeSpan.FromMilliseconds(100))_previous=value;
        return stable;
    }
}
