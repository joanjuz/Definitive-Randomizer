using System.IO;
using System.Text.Json.Nodes;
using pk3DS.Core;
using pk3DS.Core.CTR;
using pk3DS.Core.Maps;
using pk3DS.Core.Maps.Gen6;
using pk3DS.Core.Maps.Gen7;
using ThreeDS.Progressive;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using static ProfileSecondaryChecks;

/// <summary>
/// Profile V2 executors of the map edits (P1.4-D3). The reference is the editor: its own services, with the adapter the editor builds,
/// change project A; a profile is made from that history, the runner applies it on an identical project B, and the profile rebuilt from
/// B runs again on C. Synthetic maps (the fixtures of the map suites, written as the project's archives); no ROM, not in game. Equal bytes
/// here do not attest that the result works in the game.
/// </summary>
internal static class ProfileMapChecks
{
    private sealed record Case(string Type,string Label,GameVersion Version,Action<Fixture> Setup,Action<GameProjectSession> Apply);

    // ---- synthetic maps written as the project's archives ----------------------------------------------------------------------

    private static string Rom(Fixture f,string relative)=>Path.Combine(f.Game.RomFS,relative);
    private static void Gen6Maps(Fixture f,byte[][] zones,byte[][] matrices,byte[][] blocks,byte[][]? models=null,bool archives=true)
    {
        if(archives)ModuleChecks.CreateArchives(f);
        var enc=f.Game.GetGARCReference("encdata");
        f.WriteGarc(Rom(f,enc.Reference),zones,enc);
        f.WriteGarc(Rom(f,f.Game.GetGARCFileName("mapMatrix")),matrices,f.Game.GetGARCReference("mapMatrix"));
        f.WriteGarc(Rom(f,f.Game.GetGARCFileName("mapGR")),blocks,f.Game.GetGARCReference("mapGR"));
        f.WriteGarc(Rom(f,f.Game.XY?"a/0/1/3":"a/0/1/4"),[[]],enc.GetRelativeGARC(1,"areas"));
        f.WriteGarc(Rom(f,Gen6MapBackend.ModelListArchive(f.Game.XY)),models??Map3dsNurseChecks.ModelLists(),enc.GetRelativeGARC((f.Game.XY?149:137)-enc.FileNumber,"npcmodels"));
    }
    private static byte[][] NurseMatrices=>[Map3dsGen6Checks.Matrix(2,2,0,1,-1,1)];
    private static byte[][] NurseBlocks=>[Map3dsGen6Checks.Block(0x20u,odd:(15*40)+30),Map3dsGen6Checks.Block(0x20u)];
    private static void Nurse6(Fixture f)=>Gen6Maps(f,Map3dsNurseChecks.Zones(),NurseMatrices,NurseBlocks);
    private static void Facing6(Fixture f)
    {
        Map3dsTrainerFacingChecks.Gen6(out var zone);
        Gen6Maps(f,[zone],[Map3dsGen6Checks.Matrix(2,2,0,1,-1,1)],[Map3dsGen6Checks.Block(0x10u),Map3dsGen6Checks.Block(0x20u)]);
    }
    private static void Catch6(Fixture f)
    {
        var d=f.Game.ORAS?Map3dsCatchZoneChecks.DataOras():Map3dsCatchZoneChecks.Data();
        Gen6Maps(f,d.Zones,d.Matrices,d.Blocks);
    }
    /// <summary>X/Y zone 1 without a table, copied from zone 0, which has no normal grass: the catch zone draws it.</summary>
    private static void Grass6(Fixture f)
    {
        var d=Map3dsCatchZoneChecks.Data();
        Gen6Maps(f,[Map3dsCatchZoneChecks.Zone(0,[new(12,12)],Map3dsCatchGrassChecks.Table(0,false)),d.Zones[1],d.Zones[2]],d.Matrices,d.Blocks);
    }
    private static void Gen7Maps(Fixture f,int worlds,Dictionary<int,byte[]> files,byte[][] chunks)
    {
        ModuleChecks.CreateArchives(f);
        var enc=f.Game.GetGARCReference("encdata");
        f.WriteGarc(Rom(f,enc.Reference),Enumerable.Range(0,worlds).Select(i=>files.GetValueOrDefault(i,[])).ToArray(),enc);
        f.WriteGarc(Rom(f,enc.GetRelativeGARC(Map3dsGen7VisibleGrassService.MapArchive-enc.FileNumber,"map").Reference),chunks,enc);
        // An empty zone table: the backend names no area, as in the map suites' adapters.
        f.WriteGarc(Rom(f,f.Game.GetGARCFileName("zonedata")),[[],[]],f.Game.GetGARCReference("zonedata"));
        f.WriteGarc(Rom(f,f.Game.GetGARCFileName("worlddata")),[[]],f.Game.GetGARCReference("worlddata"));
    }
    private static void Nurse7(Fixture f)=>Gen7Maps(f,55,Map3dsGen7NurseChecks.Areas(),[Map3dsGen7GrassEditorChecks.MapBlock([],Map3dsGen7GrassEditorChecks.Ground())]);
    private static void Catch7(Fixture f)=>Gen7Maps(f,44,Map3dsGen7CatchZoneChecks.Files(),[Map3dsGen7CatchZoneChecks.Block(),Map3dsGen7CatchZoneChecks.Block(1000)]);
    private static void Grass7(Fixture f){var d=Map3dsGen7GrassEditorChecks.Data();Gen7Maps(f,44,d.Areas,d.Blocks);}
    private static void Facing7(Fixture f)
    {
        Map3dsTrainerFacingChecks.Gen7(out var ed);
        Gen7Maps(f,22,new(){[0]=ed,[2]=Map3dsGen6Checks.Pack("TR",Map3dsGen7Checks.Tr(1,1,4200,5))},Enumerable.Range(0,10).Select(_=>Array.Empty<byte>()).ToArray());
    }

    // ---- the editor's own actions (the adapter the editor builds, its services, Preview then Apply) ------------------------------

    private static Gen6MapBackend B6(GameProjectSession s)=>(Gen6MapBackend)Map3dsEditorView.CreateBackend(s);
    private static Gen7MapBackend B7(GameProjectSession s)=>(Gen7MapBackend)Map3dsEditorView.CreateBackend(s);
    private static (int X,int Y) Free6(Gen6MapBackend b,int zone,int npc)
    {
        for(int x=20;x<40;x++)for(int y=5;y<30;y++)if(b.ValidateMove(zone,MapEventKind.Npc,npc,x,y).Allowed)return (x,y);
        throw new InvalidOperationException("No free cell in the synthetic zone.");
    }
    private static void AddNurse6(GameProjectSession s){var v=new Map3dsNpcMoveService(s);v.Apply(v.PreviewAddNurse(B6(s),1,31,15,180));}
    private static void Move6(GameProjectSession s,int npc=0){var b=B6(s);var (x,y)=Free6(b,1,npc);var v=new Map3dsNpcMoveService(s);v.Apply(v.Preview(b,1,npc,x,y));}
    private static void Turn6(GameProjectSession s,int npc=0)
    {
        var b=B6(s);double facing=b.View(1,MapEventKind.Npc,npc)!.Facing==90?180:90;
        var v=new Map3dsNpcMoveService(s);v.Apply(v.PreviewView(b,1,npc,facing,null));
    }
    private static void Sight6(GameProjectSession s){var v=new Map3dsNpcMoveService(s);v.Apply(v.PreviewView(B6(s),0,0,90,5));}
    private static void Paint6(GameProjectSession s,int? seed=null){var v=new Map3dsCatchZoneService(s);v.Apply(v.Preview(B6(s),1,[(32,2)],0,seed));}
    private static void AddNurse7(GameProjectSession s,int area=1,int x=5,int y=5){var v=new Map3dsGen7NurseService(s);v.Apply(v.Preview(B7(s),area,x,y,90));}
    private static void Move7(GameProjectSession s,int area=1)
    {
        var b=B7(s);
        foreach(var npc in b.ZoneEvents(area).Where(e=>e.Kind==MapEventKind.Npc))
            for(int x=0;x<20;x++)for(int y=0;y<10;y++)
                if(b.ValidateMove(area,MapEventKind.Npc,npc.Index,x,y).Allowed){var v=new Map3dsGen7NpcMoveService(s);v.Apply(v.Preview(b,area,npc.Index,x,y));return;}
        throw new InvalidOperationException("No free cell in the synthetic area.");
    }
    private static void Turn7(GameProjectSession s)
    {
        var b=B7(s);var t=b.ZoneEvents(0).First(e=>b.View(0,MapEventKind.Npc,e.Index) is {FacingWritable:true});
        double facing=b.View(0,MapEventKind.Npc,t.Index)!.Facing==90?180:90;
        var v=new Map3dsGen7NpcMoveService(s);v.Apply(v.PreviewView(b,0,t.Index,facing));
    }
    /// <summary>Two paintable cells of area 0 and the first table, of area <paramref name="sourceArea"/>, the backend admits for them.</summary>
    private static void Paint7(GameProjectSession s,int sourceArea)
    {
        var b=B7(s);var cells=b.PaintableCells(0).Take(2).Select(c=>(c.X,c.Y)).ToArray();
        int source=Enumerable.Range(0,8).Select(t=>(sourceArea*Gen7MapBackend.SourceStride)+t).First(x=>b.ValidateCatchCells(0,cells,x).Allowed);
        var v=new Map3dsGen7CatchZoneService(s);v.Apply(v.Preview(b,0,cells,source));
    }
    private static void Grass7Add(GameProjectSession s){var v=new Map3dsGen7VisibleGrassService(s);v.Apply(v.Preview(B7(s),0,(10,5),2));}

    internal static IEnumerable<RealCase> Real()=>Cases().Select(c=>new RealCase("D3",c.Type,c.Label,[c.Version],c.Apply));
    private static IEnumerable<Case> Cases()
    {
        yield return new("map.nurse","nurse",GameVersion.XY,Nurse6,AddNurse6);
        yield return new("map.npc-move","NPC move",GameVersion.XY,Nurse6,s=>Move6(s));
        yield return new("map.npc-view","NPC facing",GameVersion.XY,Nurse6,s=>Turn6(s));
        yield return new("map.npc-view","trainer facing and sight",GameVersion.ORAS,Facing6,Sight6);
        yield return new("map.catch-zone","catch zone copied from another zone",GameVersion.XY,Catch6,s=>Paint6(s));
        yield return new("map.catch-zone","catch zone with shared tables",GameVersion.ORAS,Catch6,s=>Paint6(s));
        yield return new("map.catch-zone","catch zone with generated grass (legacy-int32, negative)",GameVersion.XY,Grass6,s=>Paint6(s,-11));
        yield return new("map.catch-zone","catch zone with generated grass (dr-seed-1)",GameVersion.XY,Grass6,s=>Paint6(s));
        yield return new("map.catch-zone","catch zone with a table of its own",GameVersion.XY,Catch6,s=>{var v=new Map3dsCatchZoneService(s);v.Apply(v.Preview(B6(s),1,[(32,2)],Gen6CatchZones.NewTable(3,5),77));});
        foreach(var v in new[]{GameVersion.USUM,GameVersion.SM})
        {
            yield return new("map.nurse","nurse",v,Nurse7,s=>AddNurse7(s));
            yield return new("map.npc-move","NPC move",v,Nurse7,s=>Move7(s));
            yield return new("map.trainer-facing","trainer facing",v,Facing7,Turn7);
            yield return new("map.catch-zone","catch zone with a copied table",v,Catch7,s=>Paint7(s,1));
            yield return new("map.visible-grass","visible grass",v,Grass7,Grass7Add);
        }
    }

    /// <param name="part">One family (XY, ORAS, SM, USUM) or "rules"; null runs everything.</param>
    internal static async Task Run(Action<bool,string> check,string? part=null)
    {
        using var state=new TestState();
        Registry(check);
        foreach(var item in Cases().Where(c=>part is null||c.Version.ToString()==part))
        {
            try{await Module(item,check);}
            catch(Exception e){check(false,item.Version+" "+item.Label+": "+e.GetType().Name+" "+e.Message+" @ "+string.Join(" < ",(e.StackTrace??"").Split('\n').Take(4).Select(x=>x.Trim().Split(" in ")[0])));}
        }
        if(part is not (null or "rules"))return;
        await Steps(check,"Seeds",Seeds);
        await Steps(check,"Blocks",Blocks);
        await Steps(check,"Identity",Identity);
        await Steps(check,"Sequence",Sequence);
        await Steps(check,"Restore",Restore);
        await Steps(check,"Mixed",Mixed);
    }
    private static async Task Steps(Action<bool,string> check,string label,Func<Action<bool,string>,Task> run)
    {
        try{await run(check);}catch(Exception e){check(false,label+": "+e.GetType().Name+" "+e.Message+" "+e.StackTrace?.Split('\n').FirstOrDefault());}
    }

    private static void Registry(Action<bool,string> check)
    {
        var types=ProfileOperationRegistry.Default;
        check(Profile3dsMaps.Types.All(t=>ProfileExecutorRegistry.Default.Find(t) is ProfileMapExecutor&&types.Find(t) is {Executable:true,Portable:true}),"Registry_EveryD3TypeHasTheMapExecutor");
        check(ProfileExecutorRegistry.Default.Find("map.restore") is null&&types.Find("map.restore") is {Executable:false,Portable:false},"Registry_RestoreStaysLocalWithoutExecutor");
        check(Profile3dsMaps.Types.All(t=>types.Find(t)!.Families.Contains("SM")==types.Find(t)!.Families.Contains("USUM")),"Registry_SunMoonEditMapsAsUltra");
        check(types.Find("map.catch-zone")!.RngModes.SetEquals([ProfileOperationRegistry.RngNone,ProfileOperationRegistry.RngExplicit])&&
              types.Find("map.catch-zone")!.SeedSchemes.SetEquals([RngContext.DerivedScheme,RngContext.LegacyScheme])&&
              Profile3dsMaps.Types.Where(t=>t!="map.catch-zone").All(t=>types.Find(t)!.RngModes.SetEquals([ProfileOperationRegistry.RngNone])),
            "Registry_OnlyCatchZonesCarryARecordedSeed");
        // Variants: what each editor really records (Gen6 has no trainer-facing record; Gen7 no npc-view; the reminder is Gen6 X/Y only).
        var v=ProfileMapExecutor.Variants;
        check(v.Where(x=>x.Type=="map.trainer-facing").All(x=>x.Generation==7)&&v.Where(x=>x.Type=="map.npc-view").All(x=>x.Generation==6)&&
              v.Where(x=>x.Type is "map.move-reminder").All(x=>x.Generation==6)&&v.Where(x=>x.Type=="map.visible-grass").All(x=>x.Generation==7)&&
              v.Select(x=>x.Instruction).Distinct().Count()==v.Length,"Registry_VariantsAreTheRecordedOnes");
    }

    // ---- editor against profile ------------------------------------------------------------------------------------------------

    private static string[] Originals(GameProjectSession s)
    {
        string dir=Path.Combine(s.History.StorageDirectory,"map3ds-originales");
        return Directory.Exists(dir)?Directory.EnumerateFileSystemEntries(dir,"*",SearchOption.AllDirectories).ToArray():[];
    }
    private static ProfileV2Document Only(ProfileV2Document d,ProfileV2Operation op)=>With(d,op with {After=[]});
    private static ProfileV2Document Param(ProfileV2Document d,string key,string? value)=>
        Configure(d,o=>{if(value is null)o["Parameters"]!.AsObject().Remove(key);else o["Parameters"]![key]=value;});

    private static async Task Module(Case item,Action<bool,string> check)
    {
        string label=item.Version+" "+item.Label+": ";
        using var a=Project(item.Version,item.Setup);using var b=Project(item.Version,item.Setup);using var c=Project(item.Version,item.Setup);
        int earlier=Records(Open(a)).Length;var original=Files(Open(a));
        item.Apply(Open(a));
        var edited=Files(Open(a));var records=Records(Open(a));
        check(records.Length==earlier+1&&records[^1].Type==item.Type&&!Same(original,edited),label+"the editor records the edit ["+records.LastOrDefault()?.Type+"]");
        var reference=records[^1];
        var full=FromHistory(Open(a));var op=full.Operations[^1];
        check(op.Type==item.Type&&op.Preconditions.Length>0&&op.Preconditions.All(p=>p.Kind=="record")&&op.Embedded.Length==0,label+"the history makes one operation with its record preconditions and no content");
        var d=Only(full,op);
        // With the test state folder every project shares the history directory: the editor's own backups on A are already there.
        int backups=Originals(Open(b)).Length;
        var target=Open(b);var outer=SeedIntegrationChecks.Perturb();
        var plan=ProfileRunner.Plan(d,target,new());
        check(plan.Executable&&Same(original,Files(target)),label+"the profile of that history plans without writing"+Why(plan));
        if(!plan.Executable)return;
        var report=await ProfileRunner.ExecuteAsync(plan,target);
        check(Same(edited,Files(Open(b))),label+"the profile writes the same bytes as the editor"+Differs(edited,Files(Open(b))));
        check(SeedIntegrationChecks.Untouched(outer),label+"the outer generator and static states come back untouched");
        var record=Records(Open(b))[^1];
        check(record.Type==item.Type&&Records(Open(b)).Length==earlier+1&&Open(b).History.Read().Entries.Count(e=>e.Parameters.ContainsKey(ProjectHistory.ProfileApplicationKey))==1,
            label+"the run is recorded once");
        check(Open(b).History.Read().Entries.Single(e=>e.Parameters.ContainsKey(ProjectHistory.ProfileApplicationKey)).Section=="PokemonTools",label+"the run marks the section of its editor");
        check(ProfileEquivalence.Difference(item.Type,reference.Config,record.Config,new Dictionary<string,byte[]>(),new Dictionary<string,byte[]>()) is null&&
              reference.Preconditions.All(p=>record.Preconditions.Any(x=>ProfileRunner.SamePrecondition(x,p))),label+"Historial V3 records the same instruction, result and conditions");
        check((record.Rng is null)==(reference.Rng is null)&&(record.Rng is null||record.Rng.Seed32==reference.Rng!.Seed32&&record.Rng.Scheme==reference.Rng.Scheme),label+"the seed is the recorded one, or none");
        check(ProfileOperationRegistry.Rank(report.Potential)<=ProfileOperationRegistry.Rank(op.Reproduction.Potential)&&!report.Verified&&record.Reproduction.Verified is null&&
              record.Reproduction.Potential==reference.Reproduction.Potential,label+"running it never raises the reproduction or verifies it ["+record.Reproduction.Potential+"]");
        check(Originals(Open(b)).Length==backups,label+"no editor backup is stored by the run");
        var rebuilt=FromHistory(Open(b));var again=rebuilt.Operations[^1];
        check(again.Id==op.Id&&again.Type==op.Type&&again.Rng.Mode==op.Rng.Mode&&again.Coverage.Level==op.Coverage.Level&&again.Preconditions.Length==op.Preconditions.Length,
            label+"the rebuilt profile keeps identity, seed mode, coverage and conditions");
        var (code,message)=await Try(Only(rebuilt,again),c);
        check(code is null&&Same(edited,Files(Open(c))),label+"the rebuilt profile gives the same bytes again ["+(code??"ran")+": "+message+"]");

        // Strict instruction: nothing unknown is ignored, nothing missing is completed, and derived values are verified, never imposed.
        await Refused(Configure(d,o=>o["Surprise"]=1),item.Version,item.Setup,check,label+"an unknown field blocks","config-invalid");
        await Refused(Param(d,"Surprise","1"),item.Version,item.Setup,check,label+"an unknown parameter blocks","config-invalid");
        string first=op.Config["Parameters"]!.AsObject().Select(p=>p.Key).First(k=>k!="Game");
        await Refused(Param(d,first,null),item.Version,item.Setup,check,label+"a missing «"+first+"» blocks","config-invalid");
        await Refused(Configure(d,o=>o["Instruction"]="map3ds.unknown"),item.Version,item.Setup,check,label+"an instruction no editor records blocks","config-invalid");
        string? derived=new[]{"From","Npc","Model","Script","EventId","Blocks","Mask","Box","Offset","Table","AreaModelAdded","AddsModel","Value"}.FirstOrDefault(k=>op.Config["Parameters"]![k] is not null);
        if(derived is not null)await Refused(Param(d,derived,"9"+P(op,derived)),item.Version,item.Setup,check,label+"a derived or identifying «"+derived+"» the editor would not reproduce blocks","config-mismatch","config-invalid","executor-incompatible");
        if(op.Config["ResultKey"] is not null)
            await Refused(Configure(d,o=>o["ResultKey"]=new string('A',64)),item.Version,item.Setup,check,label+"a result fingerprint copied from elsewhere is not recorded","config-mismatch");
        // Conditions: a wrong fingerprint fails; a missing one the proposal needs blocks.
        await Refused(With(d,op with {After=[],Preconditions=op.Preconditions.Select((p,i)=>i==0?p with {Sha256=new string('C',64)}:p).ToArray()}),item.Version,item.Setup,check,
            label+"a precondition that does not hold blocks","precondition-failed");
        if(op.Preconditions.Length>1)
            await Refused(With(d,op with {After=[],Preconditions=op.Preconditions[1..]}),item.Version,item.Setup,check,label+"a precondition the proposal needs and the profile drops blocks","precondition-missing");
    }
    private static string P(ProfileV2Operation op,string key)=>op.Config["Parameters"]![key]!.GetValue<string>();

    // ---- seeds of the X/Y generated grass ------------------------------------------------------------------------------------------

    private static async Task Seeds(Action<bool,string> check)
    {
        string label="XY grass seeds: ";
        using var a=Project(GameVersion.XY,Grass6);Paint6(Open(a),-11);var edited=Files(Open(a));
        var d=FromHistory(Open(a));var op=d.Operations[^1];d=Only(d,op);
        check(op.Rng.Mode==ProfileOperationRegistry.RngExplicit&&op.Rng.Seed is {Scheme:RngContext.LegacyScheme,Seed32:-11}&&P(op,"GrassSeed")=="-11"&&op.Config["GrassSlots"] is JsonArray,
            label+"the recorded negative legacy-int32 seed travels as is");
        // Another seed: the seed and its parameter change together, and the recorded result is dropped; the engine regenerates it.
        var other=op with {After=[],Rng=new(ProfileOperationRegistry.RngExplicit,RngContext.Legacy(77,RngContext.LocalRandom).Describe())};
        JsonObject Edit(Action<JsonObject> e){var o=(JsonObject)op.Config.DeepClone();e(o);return o;}
        var regenerated=With(d,other with {Config=Edit(o=>{o["Parameters"]!["GrassSeed"]="77";o.Remove("GrassSlots");})});
        using(var b=Project(GameVersion.XY,Grass6))
        {
            var (code,message)=await Try(regenerated,b);var ran=Records(Open(b))[^1];
            check(code is null&&ran.Rng?.Seed32==77&&ran.Config["GrassSlots"] is JsonArray slots&&slots.ToJsonString()!=op.Config["GrassSlots"]!.ToJsonString()&&ran.Reproduction.Potential=="seeded"&&!Same(edited,Files(Open(b))),
                label+"another seed with its parameter regenerates the grass and records the effective one ["+(code??"ran")+": "+message+"]");
        }
        await Refused(With(d,other with {Config=Edit(o=>o["Parameters"]!["GrassSeed"]="77")}),GameVersion.XY,Grass6,check,label+"another seed that keeps the recorded grass blocks","config-mismatch");
        await Refused(With(d,other),GameVersion.XY,Grass6,check,label+"a seed that is not «GrassSeed» blocks","config-invalid");
        await Refused(With(d,op with {After=[],Rng=new(ProfileOperationRegistry.RngNone)}),GameVersion.XY,Grass6,check,label+"generated grass without a seed blocks","config-invalid");
        // An operation that says it draws nothing but whose table needs grass.
        var quiet=Edit(o=>{foreach(string k in new[]{"Grass","GrassHeader","GrassSeed","GrassLevels","GrassFilter"})o["Parameters"]!.AsObject().Remove(k);o.Remove("GrassSlots");});
        await Refused(With(d,op with {After=[],Rng=new(ProfileOperationRegistry.RngNone),Config=quiet}),GameVersion.XY,Grass6,check,label+"a variant that says it draws nothing but must draw blocks","config-mismatch");
        // A deterministic variant never takes a seed.
        using var c=Project(GameVersion.XY,Catch6);Paint6(Open(c));var plain=FromHistory(Open(c)).Operations[^1];
        check(plain.Rng.Mode==ProfileOperationRegistry.RngNone&&plain.Config["Parameters"]!["GrassSeed"] is null,label+"a catch zone over valid grass records no seed");
        await Refused(With(FromHistory(Open(c)),plain with {After=[],Rng=new(ProfileOperationRegistry.RngExplicit,RngContext.Legacy(5,RngContext.LocalRandom).Describe())}),GameVersion.XY,Catch6,check,
            label+"a deterministic variant with a seed blocks","config-invalid");
    }

    // ---- blocked variants ----------------------------------------------------------------------------------------------------------

    private static async Task Blocks(Action<bool,string> check)
    {
        // USUM experimental catch zones are never reproduced.
        using(var a=Project(GameVersion.USUM,Catch7))
        {
            Paint7(Open(a),1);var d=FromHistory(Open(a));d=Only(d,d.Operations[^1]);
            await Refused(Param(d,"Experimental","suelo 0x05 sin precedente"),GameVersion.USUM,Catch7,check,"USUM blocks: an experimental catch zone","config-invalid");
            await Refused(Configure(d,o=>o["CellList"]!.AsArray().Add(new JsonArray(99,99))),GameVersion.USUM,Catch7,check,"USUM blocks: «Cells» must count «CellList»","config-invalid");
            await Refused(Configure(d,o=>{o["CellList"]=new JsonArray(new JsonArray(2,2),new JsonArray(39,39));}),GameVersion.USUM,Catch7,check,"USUM blocks: cells the backend refuses","executor-incompatible","config-mismatch");
            // A Gen7 instruction is not an npc-view, and a Gen6 instruction does not run on USUM.
            var op=d.Operations[0];
            await Refused(With(d,op with {Type="map.npc-view",Algo="map.npc-view@1"}),GameVersion.USUM,Catch7,check,"USUM blocks: an instruction recorded as another type","config-invalid","target-incompatible","executor-incompatible");
        }
        using(var a=Project(GameVersion.XY,Nurse6))
        {
            AddNurse6(Open(a));var d=FromHistory(Open(a));var op=d.Operations[^1];d=Only(d,op);
            await Refused(Param(d,"Game","ORAS"),GameVersion.XY,Nurse6,check,"XY blocks: an instruction recorded in another game","executor-incompatible");
            await Refused(Param(d,"Facing","7"),GameVersion.XY,Nurse6,check,"XY blocks: a facing outside the four verified directions","config-invalid");
            await Refused(Param(d,"Y","999"),GameVersion.XY,Nurse6,check,"XY blocks: a cell outside the zone","executor-incompatible");
            // The reminder needs the accredited X/Y profile: a synthetic project is never accredited, and nothing is copied from elsewhere.
            var reminder=op with {Type="map.move-reminder",Algo="map.move-reminder@1",Config=((Func<JsonObject>)(()=>{var o=(JsonObject)op.Config.DeepClone();o["Instruction"]=Map3dsNpcMoveService.ReminderActionId;o["Parameters"]!["Game"]="X";return o;}))()};
            await Refused(With(d,reminder with {After=[]}),GameVersion.XY,Nurse6,check,"XY blocks: a move reminder without the accredited reference NPC and resources","executor-incompatible");
            await Refused(With(d,reminder with {After=[]}),GameVersion.ORAS,Nurse6,check,"ORAS blocks: the move reminder is X/Y only","executor-incompatible","target-incompatible");
        }
        using(var a=Project(GameVersion.XY,Nurse6))
        {
            Move6(Open(a));var d=FromHistory(Open(a));d=Only(d,d.Operations[^1]);
            await Refused(Param(d,"Npc","9"),GameVersion.XY,Nurse6,check,"XY blocks: an NPC the zone does not have","executor-incompatible");
        }
    }

    // ---- identity of Gen7 events ---------------------------------------------------------------------------------------------------

    private static async Task Identity(Action<bool,string> check)
    {
        using var a=Project(GameVersion.USUM,Nurse7);Move7(Open(a));var d=FromHistory(Open(a));var op=d.Operations[^1];d=Only(d,op);
        check(op.Config["Parameters"]!["LocalZone"] is not null&&op.Config["Parameters"]!["Row"] is not null&&op.Config["Cell"] is JsonArray,"USUM identity: the move names its event by local zone and row");
        // Another row of the same area: the area is the same, but the event is another one (or none) and its result is not this one.
        await Refused(Param(d,"Row",(int.Parse(P(op,"Row"))+7).ToString()),GameVersion.USUM,Nurse7,check,"USUM identity: an event that does not exist blocks","executor-incompatible");
        await Refused(Param(d,"LocalZone","5"),GameVersion.USUM,Nurse7,check,"USUM identity: another local zone blocks","executor-incompatible");
        // After a nurse in the same area (a new NPC row) the moved NPC is still found by its identity, not by its view index.
        using var b=Project(GameVersion.USUM,Nurse7);AddNurse7(Open(b));Move7(Open(b));
        var both=FromHistory(Open(b));var edited=Files(Open(b));
        using var c=Project(GameVersion.USUM,Nurse7);var (code,message)=await Try(both,c);
        check(code is null&&Same(edited,Files(Open(c))),"USUM identity: a nurse and then a move in the same area reproduce the editor ["+(code??"ran")+": "+message+"]");
        // An orientation edit never moves the NPC nor changes another event.
        using var t=Project(GameVersion.USUM,Facing7);var before=B7(Open(t)).ZoneEvents(0).Select(e=>(e.Index,e.X,e.Y)).ToArray();
        Turn7(Open(t));var turned=FromHistory(Open(t));
        using var u=Project(GameVersion.USUM,Facing7);(code,message)=await Try(turned,u);
        check(code is null&&B7(Open(u)).ZoneEvents(0).Select(e=>(e.Index,e.X,e.Y)).SequenceEqual(before),"USUM identity: turning a trainer keeps every position ["+(code??"ran")+": "+message+"]");
    }

    // ---- several edits ----------------------------------------------------------------------------------------------------------------

    private static async Task Sequence(Action<bool,string> check)
    {
        // Nurse, then a move of an NPC and a facing in the same zone: every later condition is checked on the state the earlier one left.
        using(var a=Project(GameVersion.XY,Nurse6))
        {
            AddNurse6(Open(a));Move6(Open(a));Turn6(Open(a));var edited=Files(Open(a));var d=FromHistory(Open(a));
            check(d.Operations.Select(o=>o.Type).SequenceEqual(["map.nurse","map.npc-move","map.npc-view"]),"XY sequence: three edits of one zone in order");
            using var b=Project(GameVersion.XY,Nurse6);var plan=ProfileRunner.Plan(d,Open(b),new());
            check(plan.Executable&&plan.Units.Skip(1).All(u=>u.Preconditions.Any(p=>p.When==ProfilePreconditionTime.BeforeUnit)),"XY sequence: later conditions over the same zone are checked before their unit"+Why(plan));
            var report=await ProfileRunner.ExecuteAsync(plan,Open(b));
            check(Same(edited,Files(Open(b)))&&report.Units.Count==3,"XY sequence: the same bytes as the editor"+Differs(edited,Files(Open(b))));
            // Without the earlier edit, the later condition (the zone it left) never holds.
            using var c=Project(GameVersion.XY,Nurse6);var (code,message)=await Try(With(d,d.Operations[1] with {After=[]}),c);
            check(code=="precondition-failed","XY sequence: a later edit alone does not hold on the original zone ["+(code??"ran")+": "+message+"]");
        }
        // Two areas and two kinds of edit (USUM): independent records, one archive.
        using(var a=Project(GameVersion.USUM,Nurse7))
        {
            AddNurse7(Open(a));Move7(Open(a),0);var edited=Files(Open(a));var d=FromHistory(Open(a));
            using var b=Project(GameVersion.USUM,Nurse7);var (code,message)=await Try(d,b);
            check(code is null&&Same(edited,Files(Open(b))),"USUM sequence: edits of two areas reproduce the editor ["+(code??"ran")+": "+message+"]");
            using var c=Project(GameVersion.USUM,Nurse7);(code,message)=await Try(With(d,d.Operations[1] with {After=[]}),c);
            check(code is null,"USUM sequence: an edit of another area runs alone ["+(code??"ran")+": "+message+"]");
        }
    }

    // ---- local restorations --------------------------------------------------------------------------------------------------------

    private static void RestoreNurse(GameProjectSession s,int area){var v=new Map3dsGen7NurseService(s);v.Apply(v.PreviewRestore(area));}
    private static async Task Restore(Action<bool,string> check)
    {
        // Move, nurse, restoration of that nurse: the journal proves the archive went back to its bytes before the nurse, and nothing used it.
        using(var a=Project(GameVersion.USUM,Nurse7))
        {
            Move7(Open(a),0);AddNurse7(Open(a));RestoreNurse(Open(a),1);var edited=Files(Open(a));
            var result=ProfileV2FromHistory.FromProject(Open(a).History,new(DateTime.UtcNow,"Desde el historial",ProfileId:Id(998),AppVersion:"1.1.0-preview.5"));var d=result.Document;
            check(d.Operations.Select(o=>o.Type).SequenceEqual(["map.npc-move"])&&d.Coverage.Level=="complete"&&result.Diagnostics.Any(x=>x.Code=="map-restore-simplified"&&x.Informational),
                "USUM restoration: an accredited edit and restoration pair is left out together ["+string.Join(",",d.Operations.Select(o=>o.Type))+" · "+d.Coverage.Level+"]");
            check(Open(a).History.Read().Entries.Count==3,"USUM restoration: no journal entry is deleted");
            using var b=Project(GameVersion.USUM,Nurse7);var (code,message)=await Try(d,b);
            check(code is null&&Same(edited,Files(Open(b))),"USUM restoration: the simplified profile gives the final bytes of the history ["+(code??"ran")+": "+message+"]");
        }
        // Nurse, a move of another area, then the restoration: the archive is not back to its bytes before the nurse.
        using(var a=Project(GameVersion.USUM,Nurse7))
        {
            AddNurse7(Open(a));Move7(Open(a),0);RestoreNurse(Open(a),1);
            var d=FromHistory(Open(a));var nurse=d.Operations.FirstOrDefault(o=>o.Type=="map.nurse");
            check(nurse is not null&&nurse.Coverage.Level=="partial"&&nurse.Coverage.Omitted.Any(o=>o.What.StartsWith("restauracion-local:",StringComparison.Ordinal))&&
                  d.Coverage.Omitted.Any(o=>o.What.Contains("map.restore"))&&d.Coverage.Level=="partial"&&nurse.Reproduction.Potential=="rules",
                "USUM restoration: without proof the restoration stays omitted and the restored edit declares it");
        }
    }

    // ---- several phases in one application ---------------------------------------------------------------------------------------------

    private static async Task Mixed(Action<bool,string> check)
    {
        // The mixed fixture of D1/D2 (legacy block, C3, C4, D1), with D2 templates and D3 map edits after them.
        Action<Fixture> setup=f=>{ProfileManualChecks.MixedSetup(f);Gen6Maps(f,Map3dsNurseChecks.Zones(),NurseMatrices,NurseBlocks,archives:false);};
        string folder=Path.Combine(Path.GetTempPath(),"dr-d3-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        try
        {
            using var a=Project(GameVersion.XY,setup);using var b=Project(GameVersion.XY,setup);
            var original=Files(Open(a));
            var (_,d)=await ProfileManualChecks.MixedEditors(a,s=>
            {
                var evo=AuthoredTemplate.Create(s,"Evolutions");evo.Rows.Add(new(){["Source"]="1",["Target"]="25",["Method"]="4",["Level"]="22",["Argument"]="0"});
                string csv=Path.Combine(folder,"rutas.csv");evo.Export(csv);var e=new GameEvolutionService(s);e.Apply(e.PreviewTemplate(csv,e.Entries.Select(x=>x.Id).ToArray()));
                AddNurse6(s);Move6(s);
            });
            var edited=Files(Open(a));string[] types=d.Operations.Select(o=>o.Type).ToArray();
            check(new[]{ProfileOperationRegistry.LegacyBlock,"egg-moves.randomize","pickup.randomize","moves.randomize","record.edit","template.csv","map.nurse","map.npc-move"}.All(types.Contains)&&types[^2..].SequenceEqual(["map.nurse","map.npc-move"]),
                "Mixed: legacy block (C2), C3, C4, D1, D2 and D3 in one profile ["+string.Join(",",types)+"]");
            var before=Files(Open(b));string journal=HistorySha(Open(b));int backups=Originals(Open(b)).Length;
            // A failure in the last map edit, after every earlier unit wrote the stage: nothing persists.
            var last=d.Operations[^1];var bad=(JsonObject)last.Config.DeepClone();bad["Parameters"]!["From"]="0, 0";
            var (code,message)=await Try(With(d,[..d.Operations[..^1],last with {Config=bad}]),b);
            check(code=="config-mismatch"&&Same(before,Files(Open(b)))&&journal==HistorySha(Open(b))&&Originals(Open(b)).Length==backups,"Mixed: a failing map edit after the earlier units writes nothing ["+(code??"ran")+": "+message+"]");
            var plan=ProfileRunner.Plan(d,Open(b),new());
            check(plan.Executable,"Mixed: it plans"+Why(plan));
            if(!plan.Executable)return;
            var report=await ProfileRunner.ExecuteAsync(plan,Open(b));
            check(Same(edited,Files(Open(b))),"Mixed: the same files as the editors"+Differs(edited,Files(Open(b))));
            var recorded=Records(Open(b));
            check(recorded.Count(r=>r.Type.StartsWith("map.",StringComparison.Ordinal))==2&&Originals(Open(b)).Length==backups,"Mixed: each map edit recorded once, without editor backups");
            var applied=Files(Open(b));
            ProfileRunner.Undo(Open(b),report.ApplicationId);
            check(Same(before,Files(Open(b))),"Mixed: one undo restores the project");
            ProfileRunner.Redo(Open(b),report.ApplicationId);
            check(Same(applied,Files(Open(b))),"Mixed: one redo brings the whole application back");
            var rebuilt=FromHistory(Open(b));var maps=rebuilt.Operations.Where(o=>o.Type.StartsWith("map.",StringComparison.Ordinal)).ToArray();
            check(maps.Select(o=>o.Type).SequenceEqual(["map.nurse","map.npc-move"])&&maps.All(o=>o.Coverage.Level=="complete"&&o.Reproduction.Potential=="exact"&&o.Preconditions.Length>0),
                "Mixed: the profile rebuilt after undo and redo keeps the map edits, their coverage, potential and conditions");
        }
        finally{try{Directory.Delete(folder,true);}catch(IOException){}}
    }

    // ==== coordinator review: R01 compressed members, R02 restorations (ProfileV2HistoryChecks.RestoreReview), R03 read dependencies ====

    internal static async Task RunReview(Action<bool,string> check)
    {
        using var state=new TestState();
        foreach(var item in Compressed())
        {
            try{await Module(item,check);}
            catch(Exception e){check(false,item.Version+" "+item.Label+": "+e.GetType().Name+" "+e.Message+" @ "+string.Join(" < ",(e.StackTrace??"").Split('\n').Take(4).Select(x=>x.Trim().Split(" in ")[0])));}
        }
        await Steps(check,"OldReader",OldReader);
        await Steps(check,"Forms",Forms);
        Reads(check);
        ProfileV2HistoryChecks.RestoreReview(check);
    }

    /// <summary>A member as the game stores it when it is compressed: LZ11, through the application's own compressor.</summary>
    private static byte[] Lz(byte[] data)=>data.Length==0?data:GameCatchZoneService.Compress(data);
    private static byte[][] Lz(byte[][] members)=>members.Select(Lz).ToArray();
    private static Dictionary<int,byte[]> Lz(Dictionary<int,byte[]> members)=>members.ToDictionary(m=>m.Key,m=>Lz(m.Value));
    /// <summary>Area 1's model list starts with model 0x11: a raw list whose first byte is the LZ11 tag (read as stored by the editor).</summary>
    private static byte[][] Models11=>[Map3dsNurseChecks.ModelEntry(7),[..Map3dsNurseChecks.ModelEntry(0x11),..Map3dsNurseChecks.ModelEntry(7),..Map3dsNurseChecks.ModelEntry(59)]]; // 59: the nurse model of the map suites
    private static void Nurse6Lz(Fixture f)=>Gen6Maps(f,Lz(Map3dsNurseChecks.Zones()),NurseMatrices,Lz(NurseBlocks),Models11);
    private static void Catch6Lz(Fixture f){var d=Map3dsCatchZoneChecks.Data();Gen6Maps(f,Lz(d.Zones),d.Matrices,Lz(d.Blocks));}
    private static void Nurse7Lz(Fixture f)=>Gen7Maps(f,55,Lz(Map3dsGen7NurseChecks.Areas()),[Lz(Map3dsGen7GrassEditorChecks.MapBlock([],Map3dsGen7GrassEditorChecks.Ground()))]);
    private static void Grass7Lz(Fixture f){var d=Map3dsGen7GrassEditorChecks.Data();Gen7Maps(f,44,Lz(d.Areas),Lz(d.Blocks));}

    private static IEnumerable<Case> Compressed()
    {
        yield return new("map.nurse","compressed zones, raw model list starting with 0x11",GameVersion.XY,Nurse6Lz,AddNurse6);
        yield return new("map.npc-move","compressed zones",GameVersion.XY,Nurse6Lz,s=>Move6(s));
        yield return new("map.catch-zone","compressed zones and map blocks",GameVersion.XY,Catch6Lz,s=>Paint6(s));
        yield return new("map.nurse","compressed worlds",GameVersion.USUM,Nurse7Lz,s=>AddNurse7(s));
        yield return new("map.visible-grass","compressed worlds and map chunks",GameVersion.USUM,Grass7Lz,Grass7Add);
    }

    /// <summary>The fixtures really are compressed, and the generic reader of C3, C4 and D1 (stored members) would reject the edit's own conditions.</summary>
    private static async Task OldReader(Action<bool,string> check)
    {
        foreach(var (version,setup,apply) in new (GameVersion,Action<Fixture>,Action<GameProjectSession>)[]{(GameVersion.XY,Nurse6Lz,AddNurse6),(GameVersion.USUM,Nurse7Lz,s=>AddNurse7(s))})
        {
            using var a=Project(version,setup);var root=Open(a).ProjectRoot;var files=new ProfileProjectFiles(root);
            var zones=new GARC.MemGARC(File.ReadAllBytes(Path.Combine(a.Game.RomFS,a.Game.GetGARCFileName("encdata")))).Files;
            check(zones.Count(m=>m.Length>0&&m[0]==0x11)>0,version+" compressed: the zone archive has LZ11 members");
            apply(Open(a));var op=FromHistory(Open(a)).Operations[^1];
            // Checked on the project as the edit left it would say nothing: rebuild the original project and read its conditions there.
            using var b=Project(version,setup);var original=new ProfileProjectFiles(Open(b).ProjectRoot);
            var executor=ProfileExecutorRegistry.Default.Find(op.Type)!;
            var compressed=op.Preconditions.Where(p=>HistoryRecords.Holds(original,p)==false).ToArray();
            check(compressed.Length>0&&compressed.All(p=>executor.Precondition(original,op,p)==true),
                version+" compressed: conditions the stored-member reader rejects hold read as the editor read them ["+compressed.Length+"]");
            check(op.Preconditions.All(p=>executor.Precondition(original,op,p)==true),version+" compressed: every condition of the edit holds on the original project");
            await Task.CompletedTask;
        }
    }

    /// <summary>One representation per archive and variant, never both; unknown archives and forms are not readable.</summary>
    private static async Task Forms(Action<bool,string> check)
    {
        using var a=Project(GameVersion.XY,Nurse6);AddNurse6(Open(a));var op=FromHistory(Open(a)).Operations[^1];
        string models=op.Preconditions.Single(p=>p.Ref.Contains("a/1/4/9",StringComparison.Ordinal)).Ref,zones=op.Preconditions.First(p=>p.Ref.Contains("a/0/1/2",StringComparison.Ordinal)).Ref;
        models=models[..models.LastIndexOf('#')];zones=zones[..zones.LastIndexOf('#')];
        // A raw model list that is itself a valid LZ11 stream: the map editor reads model lists as stored, so only the stored bytes count.
        byte[] payload=[..Map3dsNurseChecks.ModelEntry(7),..Map3dsNurseChecks.ModelEntry(7),..Map3dsNurseChecks.ModelEntry(7)],raw=Lz(payload);
        using var x=Project(GameVersion.XY,f=>Gen6Maps(f,Lz(Map3dsNurseChecks.Zones()),NurseMatrices,NurseBlocks,[Map3dsNurseChecks.ModelEntry(7),raw]));
        var files=new ProfileProjectFiles(Open(x).ProjectRoot);var executor=ProfileExecutorRegistry.Default.Find("map.nurse")!;
        bool? Holds(string reference,byte[] bytes)=>executor.Precondition(files,op,new("record",reference,ProjectHistory.Hash(bytes)));
        check(raw[0]==0x11&&Holds(models+"#1",raw)==true&&Holds(models+"#1",payload)==false,"Forms: a model list is read as stored, even when it decompresses");
        byte[] zone=Map3dsNurseChecks.Zones()[1];
        check(Holds(zones+"#1",zone)==true&&Holds(zones+"#1",Lz(zone))==false,"Forms: a zone is read decompressed, never as stored");
        check(Holds(zones+"#1",Map3dsNurseChecks.Zones()[0])==false,"Forms: a wrong fingerprint does not hold");
        check(Holds(zones+"#99",zone)==false,"Forms: a member the archive does not have does not hold");
        check(executor.Precondition(files,op,new("record",zones.Replace("a/0/1/2","a/0/4/2")+"#0",ProjectHistory.Hash(zone))) is null&&
              executor.Precondition(files,op,new("record",zones+"#1/0",ProjectHistory.Hash(zone))) is null&&
              executor.Precondition(files,op,new("record",zones+"@0x10+4",ProjectHistory.Hash(zone))) is null,"Forms: an archive the variant does not read, a packed part or a range is not readable");
        // The other executors keep the generic reader (stored members).
        check(new ProfileMachinesExecutor().Precondition(files,op,new("record",zones+"#1",ProjectHistory.Hash(Lz(zone))))==true,"Forms: the secondary executors keep their reader");
        await Task.CompletedTask;
    }

    /// <summary>R03: the read dependencies of a proposal are checked on the stage and kept; written files are not reads.</summary>
    private static void Reads(Action<bool,string> check)
    {
        string root=Path.Combine(Path.GetTempPath(),"dr-d3-reads-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Path.Combine(root,"RomFS"));
        try
        {
            string dep=Path.Combine(root,"exheader.bin"),written=Path.Combine(root,"RomFS","zones.bin");
            File.WriteAllBytes(dep,[1,2,3]);File.WriteAllBytes(written,[4,5]);
            byte[] Sha(string path)=>System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path));
            byte[] Read(string relative)=>File.ReadAllBytes(Path.Combine(root,relative));
            EditorProposal Proposal(params (string,byte[])[] deps)=>new(Guid.NewGuid(),"Prueba",0,[new FileChange(written,[4,5],[6,7])],[],new Dictionary<string,string>(),deps);
            var reads=ProfileMapExecutor.VerifiedReads(root,Read,Proposal((dep,Sha(dep)),(written,Sha(written))));
            check(reads.Count==1&&reads[0].Path==Path.GetFullPath(dep)&&reads[0].Fingerprint.AsSpan().SequenceEqual(Sha(dep)),"Reads: a dependency with its staged fingerprint is kept; a written file is not a read");
            string? Code(EditorProposal p){try{ProfileMapExecutor.VerifiedReads(root,Read,p);return null;}catch(ProfileRunException e){return e.Code;}}
            check(Code(Proposal((dep,new byte[32])))=="source-changed","Reads: a dependency that changed blocks");
            check(Code(Proposal((written,new byte[32])))=="source-changed","Reads: a written file that changed since it was read blocks");
            check(Code(Proposal((Path.Combine(Path.GetTempPath(),"outside.bin"),new byte[32])))=="source-changed","Reads: a dependency outside the project blocks");
            check(ProfileMapExecutor.VerifiedReads(root,Read,Proposal()).Count==0,"Reads: no dependency, no read");
        }
        finally{Directory.Delete(root,true);}
    }
}
