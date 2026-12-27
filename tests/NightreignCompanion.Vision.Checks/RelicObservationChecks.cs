using System.Collections.Immutable;
using System.Text.Json;
using NightreignCompanion.Vision;

internal static class RelicObservationChecks
{
    internal static void Run(Action<string,Action> check)
    {
        void Require(bool condition){if(!condition)throw new Exception("Unexpected relic observation.");}
        var time=DateTimeOffset.Parse("2026-11-10T00:00:00Z");
        var target=new CaptureIdentity("synthetic-relics","Invented menu",42,960,540);
        var native=new RelicCatalog(1,"synthetic",new string('a',64),[new("fixture-1",["测试红石"],0,false,2,0)],
            [new("vessel-1",["测试容器甲"],1,[0,1,4],0),new("vessel-2",["测试容器乙"],1,[2,3,3],1)]);
        CatalogEntry Effect(string id,string text)=>new(){Id=id,Name=text,Aliases=[text],VerifiedAliases=[text],Source=new("invented-effects",0)};
        var effects=new ItemCatalog("synthetic","invented",[],[Effect("a","测试换行词条"),Effect("b","生命力＋１")]);
        var reader=new RelicScreenReader(native,effects);
        var pixels=new byte[960*540*4];
        void Paint(NormalizedRect rect,byte r,byte g,byte b)
        {
            for(int y=(int)(rect.Y*540);y<(rect.Y+rect.Height)*540;y++)for(int x=(int)(rect.X*960);x<(rect.X+rect.Width)*960;x++)
            {int at=(y*960+x)*4;pixels[at]=b;pixels[at+1]=g;pixels[at+2]=r;pixels[at+3]=255;}
        }
        Paint(RelicScreenReader.IconRegion,210,25,15);
        PixelFrame Frame(long revision=1)=>new(960,540,3840,pixels,revision,time.AddMilliseconds((revision-1)*150),target);
        ImmutableArray<OcrLine> detail=[new("遗物仪式",new(.07,.04,.10,.025)),new("追踪者",new(.09,.125,.06,.025)),
            new("空格 1",new(.06,.23,.07,.025)),new("测试红石",new(.13,.715,.15,.025)),new("测试换行",new(.15,.76,.15,.025)),
            new("词条",new(.15,.79,.15,.025)),new("生命力＋１",new(.15,.84,.15,.025))];
        RelicScreenObservation Read(ImmutableArray<OcrLine> lines,RelicScreenReader? selected=null,long revision=1)
        {var f=Frame(revision);return (selected??reader).Read(f,new(target,revision,f.CapturedAt,lines),f.CapturedAt);}
        check("relic complete selected detail joins wrapped exact effects",()=>{var r=Read(detail);Require(r.Complete&&r.Character=="追踪者"&&r.Color==ObservedRelicColor.Red&&r.Effects.SequenceEqual(["测试换行词条","生命力＋１"])&&r.Slots.IsEmpty);});
        check("relic missing or unknown effect never fills from a pool",()=>{Require(!Read(detail.RemoveAt(6)).Complete);Require(!Read(detail.SetItem(6,new("未收录词条",detail[6].Bounds))).Complete);});
        check("comparison inspects the right candidate and never borrows the equipped effects", () =>
        {
            var candidate = new RelicIdentity("candidate", ["测试候选蓝石"], 1, false, 1, 2);
            var comparisonReader = new RelicScreenReader(native with { Relics = native.Relics.Add(candidate) }, effects);
            Paint(new(.4895, .695, .065, .133), 15, 30, 210);
            var comparison = detail.AddRange(new OcrLine[] {
                new("测试候选蓝石", new(.565, .715, .16, .025)),
                new("生命力＋１", new(.585, .76, .16, .025)),
                new("确定 返回 登记/移除喜爱", new(.72, .93, .20, .03)) });
            var selected = Read(comparison, comparisonReader);
            Require(selected.Complete && selected.IsComparisonCandidate && selected.Name == "测试候选蓝石"
                && selected.Color == ObservedRelicColor.Blue && selected.Effects.SequenceEqual(["生命力＋１"]));
            var incomplete = Read(comparison.RemoveAt(detail.Length + 1), comparisonReader);
            Require(!incomplete.Complete && incomplete.IsComparisonCandidate);
            var unknown = Read(comparison.SetItem(detail.Length, new("未知候选", new(.565, .715, .16, .025))), comparisonReader);
            Require(!unknown.Complete && unknown.IsComparisonCandidate);
            Paint(new(.4895, .695, .065, .133), 0, 0, 0);
        });
        check("empty row dashes do not replace required relic captions", () =>
        {
            var oneEffect = new RelicScreenReader(native with { Relics = [native.Relics[0] with { EffectCount = 1 }] }, effects);
            var lines = detail.RemoveAt(4).RemoveAt(4).Add(new("-", new(.15, .89, .10, .02)));
            Require(Read(lines, oneEffect).Complete);
            Require(!Read(lines).Complete);
        });
        check("relic ambiguous native metadata and deep rows are withheld",()=>
        {
            var conflict=native with {Relics=native.Relics.Add(new("fixture-2",["测试红石"],0,false,3,1))};
            Require(!Read(detail,new(conflict,effects)).Complete);
            Require(!Read(detail,new(native with {Relics=[native.Relics[0] with {Deep=true}]},effects)).Complete);
            var equivalent=native with {Relics=native.Relics.Add(native.Relics[0] with {Id="fixture-2",PhysicalRow=1})};
            var r=Read(detail,new(equivalent,effects));Require(r.Complete&&r.NativeIds.Length==2);
        });
        check("relic mismatched color and neutral pixels do not imply an item or universal slot",()=>
        {
            Paint(RelicScreenReader.IconRegion,15,30,220);Require(!Read(detail).Complete);
            Paint(RelicScreenReader.IconRegion,220,220,220);Require(RelicScreenReader.ReadColor(Frame(),RelicScreenReader.IconRegion)==ObservedRelicColor.Unknown);
            Paint(RelicScreenReader.IconRegion,210,25,15);
        });
        check("relic every saturated item color is classified",()=>
        {
            foreach(var (r,g,b,color) in new[]{(210,25,15,ObservedRelicColor.Red),(15,30,210,ObservedRelicColor.Blue),(220,160,15,ObservedRelicColor.Yellow),(20,180,100,ObservedRelicColor.Green)})
            {Paint(RelicScreenReader.IconRegion,(byte)r,(byte)g,(byte)b);Require(RelicScreenReader.ReadColor(Frame(),RelicScreenReader.IconRegion)==color);}
            Paint(RelicScreenReader.IconRegion,210,25,15);
        });
        check("small saturated gem can corroborate a native color from the icon center", () =>
        {
            var blue = native.Relics[0] with { Color = 1, Aliases = ["测试蓝石"] };
            var blueReader = new RelicScreenReader(native with { Relics = [blue] }, effects);
            var blueDetail = detail.SetItem(3, detail[3] with { Text = "测试蓝石" });
            Paint(RelicScreenReader.IconRegion, 15, 15, 15);
            Paint(new(.077, .746, .013, .013), 15, 30, 210);
            Require(RelicScreenReader.ReadColor(Frame(), RelicScreenReader.IconRegion) == ObservedRelicColor.Unknown);
            var result = Read(blueDetail, blueReader);
            Require(result.Complete && result.Color == ObservedRelicColor.Blue);
            Paint(RelicScreenReader.IconRegion, 210, 25, 15);
        });
        check("relic receipt rejects old cross-source and wrong-build frames",()=>
        {
            var f=Frame();var doc=new OcrDocument(target,1,time,detail);
            Require(!reader.Read(f,doc with {Target=target with {Generation=2}},time).Complete);
            Require(!reader.Read(f,doc,time.AddSeconds(4)).Complete);
            Require(!reader.Read(f,doc with {FrameRevision=2},time).Complete);
            Require(!Read(detail,new(native with {Build="other"},effects)).Complete);
        });
        check("relic stability requires new fresh matching observations",()=>
        {
            var gate=new RelicObservationGate();var a=Read(detail);var b=Read(detail,revision:2);
            Require(!gate.Accept(a,time));Require(!gate.Accept(a,time));Require(gate.Accept(b,b.CapturedAt));
            Require(!gate.Accept(b with {Target=target with {Generation=2}},b.CapturedAt));
            gate.Reset();Require(!gate.Accept(a,time));Require(!gate.Accept(b with {Effects=["不同词条"]},b.CapturedAt));
        });
        check("relic incomplete intervening frame clears stability",()=>
        {
            var gate=new RelicObservationGate();var a=Read(detail);gate.Accept(a,time);
            var bad=Read(detail.RemoveAt(6),revision:2);Require(!gate.Accept(bad,bad.CapturedAt));
            var c=Read(detail,revision:3);Require(!gate.Accept(c,c.CapturedAt));
        });
        ImmutableArray<OcrLine> overview=[detail[0],detail[1],new("测试容器甲",new(.06,.23,.15,.025)),new("测试容器乙",new(.06,.41,.15,.025))];
        check("vessel selected outline uses native slot colors including universal",()=>
        {
            Paint(new(.285,.26,.085,.004),150,160,180);var r=Read(overview);
            Require(r.Vessel=="测试容器甲"&&r.Slots.SequenceEqual([ObservedRelicColor.Red,ObservedRelicColor.Blue,ObservedRelicColor.Universal])&&!r.Complete);
            Require(Read(overview.RemoveAt(1)).Character=="追踪者");
        });
        check("vessel ambiguous outlines or other role cannot reuse slots",()=>
        {
            Paint(new(.285,.44,.085,.004),150,160,180);Require(Read(overview).Slots.IsEmpty);
            Paint(new(.285,.44,.085,.004),0,0,0);
            Require(Read(overview.SetItem(1,new("女爵",overview[1].Bounds))).Slots.IsEmpty);
        });
        check("shared vessel uses its native label and slots for the visible role", () =>
        {
            var shared = new VesselIdentity("shared-vessel", ["测试共用圣杯"], 11, [3, 3, 3], 2);
            var sharedReader = new RelicScreenReader(native with { Vessels = [shared] }, effects);
            ImmutableArray<OcrLine> sharedMenu = [detail[0], detail[1], new("测 试 共 用 圣 杯", overview[2].Bounds)];
            var result = Read(sharedMenu, sharedReader);
            Require(result.Vessel == "测试共用圣杯" && result.Character == "追踪者"
                && result.NativeIds.SequenceEqual([shared.Id]) && result.Slots.SequenceEqual([ObservedRelicColor.Green, ObservedRelicColor.Green, ObservedRelicColor.Green]));
            Require(Read(sharedMenu.RemoveAt(1), sharedReader).Slots.IsEmpty);
        });
        check("relic scene disambiguates generic footer without becoming equipment",()=>
        {
            var profile=new SceneProfile {Id="synthetic",Anchors=[new(){Scene=VisionScene.Inventory,Region=new(0,.9,.8,.1),Keywords=["详细信息"]}]};
            var f=Frame();var lines=detail.Add(new("详细信息",new(.1,.93,.1,.025)));
            Require(VisionCoordinator.Classify(f,lines,profile)==VisionScene.Relics);
            var c=new VisionCoordinator(profile,effects);c.SetTarget(target);var u=c.Process(f,new(target,1,time,lines),time);
            Require(u.SelectedWeapon is null&&!u.MapIsOpen);
            Require(!Read(detail.RemoveAt(0)).IsRelicMenu);
        });
        check("relic catalog rejects duplicate JSON keys and malformed metadata",()=>
        {
            Require(RelicCatalog.Load(JsonSerializer.Serialize(native)).Vessels.Length==2);
            foreach(var text in new[]{"{\"SchemaVersion\":1,\"schemaVersion\":2}",JsonSerializer.Serialize(native with {SourceFingerprint=null!}),JsonSerializer.Serialize(native with {Vessels=[native.Vessels[0] with {Slots=[0,1]}]})})
            {bool rejected=false;try{RelicCatalog.Load(text);}catch(ArgumentException){rejected=true;}Require(rejected);}
        });
    }
}
