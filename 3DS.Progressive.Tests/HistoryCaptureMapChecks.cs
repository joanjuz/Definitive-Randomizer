using System.IO;
using System.Text.Json.Nodes;
using pk3DS.Core;
using pk3DS.Core.CTR;
using pk3DS.Core.Maps;
using pk3DS.Core.Maps.Gen6;
using pk3DS.Core.Maps.Gen7;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

/// <summary>
/// Map edits and manual edits in the history extension. Synthetic maps and tables; the instructions are recorded, not
/// replayed (their executors are a later phase).
/// </summary>
internal static partial class HistoryCaptureChecks
{
    private static void MapsAndManual(Action<bool,string> check,Action<Action,string> reject)
    {
        using(var f=new Fixture(GameVersion.XY))Gen6Npcs(f,check,reject);
        foreach(var version in new[]{GameVersion.XY,GameVersion.ORAS})using(var f=new Fixture(version))Gen6Catch(f,version.ToString(),check);
        using(var f=new Fixture(GameVersion.USUM))Gen7Nurse_(f,check,reject);
        using(var f=new Fixture(GameVersion.USUM))Gen7Catch_(f,check);
        using(var f=new Fixture(GameVersion.USUM))Gen7Grass_(f,check);
        using(var f=new Fixture(GameVersion.USUM))Gen7Facing(f,check);
        foreach(var version in new[]{GameVersion.XY,GameVersion.ORAS,GameVersion.SM,GameVersion.USUM})using(var f=Create(version))Manual(f,version.ToString(),check,reject);
        using(var f=new Fixture(GameVersion.SM))ShopTimeline(f,check);
        using(var f=new Fixture(GameVersion.XY))ShopDraft(f,check);
    }

    private static string Relative(Fixture f,string path)=>Path.GetRelativePath(f.Root,path).Replace('\\','/');
    private static bool Condition(HistoryOperationRecord op,Fixture f,string path,string record,byte[] bytes)=>
        op.Preconditions.Any(p=>p.Kind=="record"&&p.Ref==Relative(f,path)+"#"+record&&p.Sha256==ProjectHistory.Hash(bytes));
    /// <summary>Identifiers and fingerprints only: nothing embedded and a small instruction.</summary>
    private static bool NoContent(Fixture f,HistoryOperationRecord op)=>op.Embedded.Length==0&&op.Config.ToJsonString().Length<8000;

    private static HistoryOperationRecord Map(Fixture f,Action<bool,string> check,string label,string type,Action apply,(int,int) before)
    {
        var op=Applied(f,check,label,type,null,apply,before);
        check(op.Kind=="map-edit"&&op.Preconditions.Length>0&&op.Preconditions.All(p=>p.Kind=="record"&&p.Ref.Contains('#')&&p.Sha256 is not null)&&NoContent(f,op),
            label+" record preconditions and no game content");
        return op;
    }

    private static (string Zones,string Models) Gen6Files(Fixture f,byte[][] zones,byte[][] models)
    {
        var encdata=f.Game.GetGARCReference("encdata");
        string zonePath=Path.Combine(f.Game.RomFS,encdata.Reference),modelPath=Path.Combine(f.Game.RomFS,Gen6MapBackend.ModelListArchive(f.Game.XY));
        Directory.CreateDirectory(Path.GetDirectoryName(zonePath)!);Directory.CreateDirectory(Path.GetDirectoryName(modelPath)!);
        f.WriteGarc(zonePath,zones,encdata);
        f.WriteGarc(modelPath,models,encdata.GetRelativeGARC((f.Game.XY?149:137)-encdata.FileNumber,"npcmodels"));
        return (zonePath,modelPath);
    }
    private static byte[][] Members(string path)=>new GARC.MemGARC(File.ReadAllBytes(path)).Files;

    private static void Gen6Npcs(Fixture f,Action<bool,string> check,Action<Action,string> reject)
    {
        var zones=Map3dsNurseChecks.Zones();var models=Map3dsNurseChecks.ModelLists();var (zonePath,modelPath)=Gen6Files(f,zones,models);
        var service=new Map3dsNpcMoveService(f.Session);
        var backend=Map3dsNurseChecks.Backend(Members(zonePath),Members(modelPath));
        var count=Count(f);var nurse=service.PreviewAddNurse(backend,1,31,15,180);
        var op=Map(f,check,"X/Y nurse:","map.nurse",()=>service.Apply(nurse),count);
        check(op.Config["Instruction"]!.GetValue<string>()==Map3dsNpcMoveService.NurseActionId&&op.Config["Parameters"]!["Zone"]!.GetValue<string>()=="1"&&op.Config["Parameters"]!["X"]!.GetValue<string>()=="31"&&
            Condition(op,f,zonePath,"1",zones[1])&&Condition(op,f,modelPath,"0",models[0])&&Condition(op,f,zonePath,"0",zones[0]),"X/Y nurse: identifiers, parameters and every affected or copied record");
        service=new Map3dsNpcMoveService(f.Session);backend=Map3dsNurseChecks.Backend(Members(zonePath),Members(modelPath));
        byte[] zone=Members(zonePath)[1];(int X,int Y) cell=default;
        for(int x=20;x<40&&cell==default;x++)for(int y=5;y<30&&cell==default;y++)if(backend.ValidateMove(1,MapEventKind.Npc,0,x,y).Allowed)cell=(x,y);
        count=Count(f);var move=service.Preview(backend,1,0,cell.X,cell.Y);
        var moved=Map(f,check,"X/Y NPC move:","map.npc-move",()=>service.Apply(move),count);
        check(Condition(moved,f,zonePath,"1",zone)&&moved.Config["Parameters"]!["Npc"]!.GetValue<string>()=="0"&&moved.InstanceId!=op.InstanceId,"X/Y NPC move: consecutive edit over the previous record");
        service=new Map3dsNpcMoveService(f.Session);backend=Map3dsNurseChecks.Backend(Members(zonePath),Members(modelPath));
        double facing=backend.View(1,MapEventKind.Npc,0)!.Facing==90?180:90;
        count=Count(f);var view=service.PreviewView(backend,1,0,facing,null);
        Map(f,check,"X/Y NPC facing:","map.npc-view",()=>service.Apply(view),count);
        service=new Map3dsNpcMoveService(f.Session);backend=Map3dsNurseChecks.Backend(Members(zonePath),Members(modelPath));
        var stale=service.PreviewView(backend,1,0,facing==90?180:90,null);
        var changed=Members(zonePath);changed[3]=[1,2,3,4];f.WriteGarc(zonePath,changed,f.Game.GetGARCReference("encdata"));count=Count(f);
        reject(()=>service.Apply(stale),"X/Y NPC: a stale instruction fails");
        check(Count(f)==count,"X/Y NPC: a failed edit records nothing");
    }

    private static void Gen6Catch(Fixture f,string v,Action<bool,string> check)
    {
        bool oras=f.Game.ORAS;var data=oras?Map3dsCatchZoneChecks.DataOras():Map3dsCatchZoneChecks.Data();
        var (zonePath,_)=Gen6Files(f,data.Zones,Map3dsNurseChecks.ModelLists());
        var service=new Map3dsCatchZoneService(f.Session);string blocks=service.BlockArchive;
        Directory.CreateDirectory(Path.GetDirectoryName(blocks)!);f.WriteGarc(blocks,data.Blocks,f.Game.GetGARCReference("mapGR"));
        var backend=Map3dsCatchZoneChecks.Backend(data,oras?Gen6Title.ORAS:Gen6Title.XY);
        var count=Count(f);var proposal=service.Preview(backend,1,[(32,2)],0);
        var op=Map(f,check,v+" catch zone:","map.catch-zone",()=>service.Apply(proposal),count);
        check(op.Config["CellList"]!.AsArray().Single()!.ToJsonString()=="[32,2]"&&op.Config["Parameters"]!["TableSource"]!.GetValue<string>()=="0"&&Condition(op,f,zonePath,"1",data.Zones[1])&&Condition(op,f,zonePath,"0",data.Zones[0])&&
            op.Preconditions.Any(p=>p.Ref.StartsWith(Relative(f,blocks)+"#",StringComparison.Ordinal)),v+" catch zone: cells, source table and affected records");
    }

    private static string Gen7Files(Fixture f,Dictionary<int,byte[]> files)
    {
        var encdata=f.Game.GetGARCReference("encdata");string path=Path.Combine(f.Game.RomFS,encdata.Reference);Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        f.WriteGarc(path,Enumerable.Range(0,55).Select(i=>files.GetValueOrDefault(i,[])).ToArray(),encdata);
        return path;
    }

    private static void Gen7Nurse_(Fixture f,Action<bool,string> check,Action<Action,string> reject)
    {
        var areas=Map3dsGen7NurseChecks.Areas();string path=Gen7Files(f,areas);byte[][] original=Members(path);
        var service=new Map3dsGen7NurseService(f.Session);var backend=Map3dsGen7NurseChecks.Backend(areas);
        var count=Count(f);var proposal=service.Preview(backend,1,5,5,90);
        check(Count(f)==count,"USUM nurse: a cancelled preview records nothing");
        var op=Map(f,check,"USUM nurse:","map.nurse",()=>service.Apply(proposal),count);
        check(op.Config["ResultKey"] is not null&&op.Config["Parameters"]!["Area"]!.GetValue<string>()=="1"&&Condition(op,f,path,"11",areas[11])&&Condition(op,f,path,"14",areas[14]),"USUM nurse: events and characters of the area");
        service=new Map3dsGen7NurseService(f.Session);count=Count(f);var restore=service.PreviewRestore(1);
        var restored=Map(f,check,"USUM restoration:","map.restore",()=>service.Apply(restore),count);
        check(restored.Config["RestoresInstance"]!.GetValue<string>()==op.InstanceId&&restored.Reproduction.Potential=="none"&&Members(path)[11].SequenceEqual(original[11])&&
            f.Session.History.ReadExtended().Effective().Count(e=>e.Operation.Type=="map.nurse")==1,"USUM restoration: names the operation it restores and is not a new run of it");
        var snapshot=f.Session.History.ReadExtended();
        check(restored.Coverage=="none"&&snapshot.Coverage()=="partial"&&snapshot.Effective().Count()==2,"USUM restoration: it keeps the whole from being complete and removes nothing");
        foreach(bool ordered in new[]{true,false})
        {
            var recipe=GlobalTemplateDocument.Empty(f.Session.GameName,7);recipe.MergeHistoryActions(snapshot.Document,ordered);
            check(recipe.HistoryCoverageNotes.Any(n=>n.Contains("restaura un respaldo local"))&&!recipe.Actions.Any(a=>a.EndsWith(".restore",StringComparison.Ordinal)),
                "USUM restoration: a recipe reports it and never lists it as an action "+ordered);
        }
        var movement=new Map3dsGen7NpcMoveService(f.Session);var disk=Members(path);
        var current=Map3dsGen7NurseChecks.Backend(areas);var npc=current.ZoneEvents(1).First(e=>e.Kind==MapEventKind.Npc);(int X,int Y) cell=default;
        for(int x=0;x<20&&cell==default;x++)for(int y=0;y<10&&cell==default;y++)if(current.ValidateMove(1,MapEventKind.Npc,npc.Index,x,y).Allowed&&(x,y)!=((int)npc.X,(int)npc.Y))cell=(x,y);
        count=Count(f);var move=movement.Preview(current,1,npc.Index,cell.X,cell.Y);
        var moved=Map(f,check,"USUM NPC move:","map.npc-move",()=>movement.Apply(move),count);
        check(Condition(moved,f,path,"11",disk[11])&&moved.Config["Cell"]!.AsArray().Count==2&&moved.Config["Parameters"]!["Row"] is not null,"USUM NPC move: area, zone, row and cell");
        movement=new Map3dsGen7NpcMoveService(f.Session);count=Count(f);var back=movement.PreviewRestore(1);
        check(Map(f,check,"USUM NPC restoration:","map.restore",()=>movement.Apply(back),count).Config["RestoresInstance"]!.GetValue<string>()==moved.InstanceId,"USUM NPC restoration: names the move");
        reject(()=>movement.Apply(new Map3dsGen7NpcMoveService(f.Session).PreviewRestore(2)),"USUM: a foreign proposal fails");
    }

    private static void Gen7Catch_(Fixture f,Action<bool,string> check)
    {
        var files=Map3dsGen7CatchZoneChecks.Files();string path=Gen7Files(f,files);
        var service=new Map3dsGen7CatchZoneService(f.Session);var backend=Map3dsGen7CatchZoneChecks.Backend(files);
        var count=Count(f);var proposal=service.Preview(backend,0,[(2,2),(3,2)],Gen7MapBackend.SourceStride);
        var op=Map(f,check,"USUM catch zone:","map.catch-zone",()=>service.Apply(proposal),count);
        check(op.Config["CellList"]!.AsArray().Count==2&&Condition(op,f,path,"0",files[0])&&Condition(op,f,path,"9",files[9])&&Condition(op,f,path,"20",files[20]),"USUM catch zone: cells, area records and source table");
    }

    private static void Gen7Grass_(Fixture f,Action<bool,string> check)
    {
        var data=Map3dsGen7GrassEditorChecks.Data();var service=new Map3dsGen7VisibleGrassService(f.Session);string path=service.BlockArchive;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);f.WriteGarc(path,data.Blocks,f.Game.GetGARCReference("encdata"));
        service=new Map3dsGen7VisibleGrassService(f.Session);var backend=Map3dsGen7GrassEditorChecks.Backend(data);
        var count=Count(f);var proposal=service.Preview(backend,0,(10,5),2);
        var op=Map(f,check,"USUM visible grass:","map.visible-grass",()=>service.Apply(proposal),count);
        check(op.Config["Parameters"]!["Block"]!.GetValue<string>()=="1"&&Condition(op,f,path,"1",data.Blocks[1])&&Condition(op,f,path,"2",data.Blocks[2]),"USUM visible grass: target and template blocks");
    }

    private static void Gen7Facing(Fixture f,Action<bool,string> check)
    {
        var backend=Map3dsTrainerFacingChecks.Gen7(out var ed);
        string path=Gen7Files(f,new(){[0]=ed,[2]=Map3dsGen6Checks.Pack("TR",Map3dsGen7Checks.Tr(1,1,4200,5))});
        var trainer=backend.ZoneEvents(0).First(e=>backend.View(0,MapEventKind.Npc,e.Index) is {FacingWritable:true});
        double facing=backend.View(0,MapEventKind.Npc,trainer.Index)!.Facing==90?180:90;
        var service=new Map3dsGen7NpcMoveService(f.Session);var count=Count(f);var proposal=service.PreviewView(backend,0,trainer.Index,facing);
        var op=Map(f,check,"USUM trainer facing:","map.trainer-facing",()=>service.Apply(proposal),count);
        check(Condition(op,f,path,"0",ed)&&op.Config["Parameters"]!["Row"] is not null&&op.Config["Parameters"]!["To"] is not null,"USUM trainer facing: trainer row and direction");
    }

    private static HistoryOperationRecord Manually(Fixture f,Action<bool,string> check,string label,string classification,Action save)
    {
        var count=Count(f);save();var (entry,op)=Last(f);
        check(Count(f)==(count.Entries+1,count.Operations+1)&&op is {Type:"record.edit",Rng:null,Kind:"fixed-values"}&&op.Config["Classification"]!.GetValue<string>()==classification&&
            op.Config["RequiresPreconditions"]!.GetValue<bool>()==(classification!="absolute")&&op.Preconditions.Length>0&&NoContent(f,op),label+" "+classification+" manual edit with record preconditions");
        check(entry.Parameters.GetValueOrDefault("ManualOperation")?.Contains("\"Before\"")!=true,label+" the journal keeps its previous shape");
        return op;
    }

    private static void Manual(Fixture f,string v,Action<bool,string> check,Action<Action,string> reject)
    {
        var p=f.Session;int index=p.Entries.First().Index;
        var values=p.ReadPersonal(index);byte[] personal=File.ReadAllBytes(f.PersonalPath);
        var op=Manually(f,check,v+" Pokémon:","absolute",()=>p.SavePersonal(index,values with{HP=values.HP==100?101:100}));
        check(op.Config["Edits"]!.AsArray().Single()!["Field"]!.GetValue<string>()=="HP"&&op.Config["Edits"]![0]!["Previous"]!.GetValue<string>()==values.HP.ToString()&&
            op.Preconditions.Single().Ref==Relative(f,f.PersonalPath)+"#"+index,v+" Pokémon: only the changed field and its record");
        var moves=new GameMoveService(p);var move=moves.Read(9);
        op=Manually(f,check,v+" move:","absolute",()=>moves.Save(9,move with{Power=move.Power==44?45:44}));
        check(op.Config["Edits"]!.AsArray().Single()!["Field"]!.GetValue<string>()=="Power"&&op.Config["Edits"]![0]!["Previous"]!.GetValue<int>()==move.Power&&op.Preconditions.Single().Ref.Contains(f.Game.XY?"#9":"#0/9"),
            v+" move: one field and one record, also in packed tables");
        var evolutions=new GameEvolutionService(p);var evolution=EditorValues.Flatten(evolutions.Read(4));evolution["E0.Method"]=4;evolution["E0.Species"]=7;evolution["E0.Argument"]=f.Game.Generation==6?30:0;
        if(f.Game.Generation==7)evolution["E0.Level"]=30;
        op=Manually(f,check,v+" evolution:","relative",()=>evolutions.Save(4,evolution));
        check(op.Config["Edits"]!.AsArray().All(e=>e!["Field"]!.GetValue<string>().StartsWith("E0.",StringComparison.Ordinal))&&op.Config["Record"]!.GetValue<int>()==4,v+" evolution: only the changed slot fields");
        var count=Count(f);new GameEvolutionService(p).Save(4,EditorValues.Flatten(new GameEvolutionService(p).Read(4)));
        check(Count(f)==count,v+" manual: saving without changes records nothing");
        reject(()=>new GameMoveService(p).Save(9,move with{Power=100000}),v+" manual: an invalid value fails");
        check(Count(f)==count,v+" manual: a failed edit records nothing");

        // After a randomization the same kind of edit depends on its result, and only the touched rows are kept.
        var learn=new GameLevelUpService(p);learn.ApplyRandomization(learn.PrepareSeededRandomization(new(false,false,50,true,12,true,false,79,false),31));
        var random=Last(f).Operation;learn=new GameLevelUpService(p);var rows=learn.Read(1).ToList();
        var replaced=rows[^1];rows[^1]=new LevelUpMoveEntry{Move=replaced.Move==5?6:5,Level=replaced.Level};
        op=Manually(f,check,v+" learnset:","after-random",()=>learn.Save(1,rows));
        check(op.Config["Added"]!.AsArray().Count==1&&op.Config["Removed"]!.AsArray().Count==1&&op.Config["AfterRandom"]!.AsArray().Single()!.GetValue<string>()==random.InstanceId&&rows.Count>2,
            v+" learnset: the randomized rows are not turned into fixed values");
        var edited=Last(f);byte[] after=Bytes(f,"levelup");
        RestorePoints.Undo(p.History,f.Root,edited.Entry.Id);RestorePoints.Undo(p.History,f.Root,p.History.Read().Entries[^1].Id);
        check(Bytes(f,"levelup").SequenceEqual(after)&&new ProjectHistory(f.Root,p.GameName).ReadExtended().Effective().Any(e=>e.Operation.InstanceId==edited.Operation.InstanceId),v+" manual: undo, redo and reopening");
        var tools=new GameMoveService(p);tools.ApplyMovePreview(tools.PreviewMoves(BatchAction.MoveRandomize,new BatchSettings{Seed=3,MoveTypes=true},tools.Entries.Select(e=>e.Id).ToArray()));
        tools=new GameMoveService(p);var randomized=tools.Read(9);
        op=Manually(f,check,v+" move after a randomization:","after-random",()=>tools.Save(9,randomized with{PP=randomized.PP==15?20:15}));
        check(op.Config["Edits"]!.AsArray().Single()!["Field"]!.GetValue<string>()=="PP",v+" move after a randomization: the random type is not fixed");
        var trainers=new GameTrainerService(p);var trainer=EditorValues.Flatten(trainers.Read(1));trainer["P0.Level"]=trainer["P0.Level"]==33?34:33;
        op=Manually(f,check,v+" trainer:","relative",()=>trainers.Save(1,trainer));
        check(op.Config["Edits"]!.AsArray().All(e=>e!["Field"]!.GetValue<string>().StartsWith("P0.",StringComparison.Ordinal)),v+" trainer: only the edited team slot");

        // Reordering moves of one level changes the data without adding or removing anything.
        learn=new GameLevelUpService(p);var ordered=learn.Read(2).ToList();
        ordered=[new(){Level=1,Move=10},new(){Level=1,Move=11},new(){Level=1,Move=12},new(){Level=9,Move=13}];
        learn.Save(2,ordered);learn=new GameLevelUpService(p);byte[] previous=Bytes(f,"levelup");
        (ordered[0],ordered[2])=(ordered[2],ordered[0]);
        op=Manually(f,check,v+" learnset order:","after-random",()=>learn.Save(2,ordered));
        check(!Bytes(f,"levelup").SequenceEqual(previous)&&op.Config["Added"]!.AsArray().Count==0&&op.Config["Removed"]!.AsArray().Count==0&&
            op.Config["Reordered"]!.AsArray().Single()!.ToJsonString()=="{\"Level\":1,\"Order\":[2,1,0]}"&&op.Coverage=="complete"&&
            op.Preconditions.Single().Ref==Relative(f,ModuleChecks.PathFor(f,"levelup"))+"#2",v+" learnset order: positions and the record, no moves fixed");
        var mixed=GameLevelUpService.RowChanges([new(){Level=1,Move=1},new(){Level=1,Move=2},new(){Level=1,Move=3}],[new(){Level=1,Move=3},new(){Level=1,Move=9},new(){Level=1,Move=1}]);
        check(mixed["Added"]![0]!["At"]!.GetValue<int>()==1&&mixed["Removed"]![0]!["Move"]!.GetValue<int>()==2&&mixed["Reordered"]![0]!["Order"]!.ToJsonString()=="[1,0]",v+" learnset order: additions, removals and order together");

        // Recipe replays of manual operations and older entries stay as they were.
        count=Count(f);var recipe=GlobalTemplateDocument.FromHistory(p.History.Read(),p.GameName,p.Generation,null);
        check(ManualOperations.Read(recipe).Length>0&&!recipe.ToJson().Contains("RequiresPreconditions"),v+" manual: recipes are built from the journal as before");
        using var clean=Create(f.Game.Version);ManualOperations.Apply(clean.Session,recipe,false);
        check(Count(clean).Operations==0,v+" manual: a recipe replay is not captured");
    }

    private static void ShopTimeline(Fixture f,Action<bool,string> check)
    {
        ModuleChecks.CreateArchives(f);
        File.WriteAllBytes(Path.Combine(f.Game.RomFS,"Shop.cro"),MartSmChecks.SyntheticShop());SyntheticCrr.Credit(f.Game.RomFS);
        f.WriteGarc(Path.Combine(f.Game.RomFS,f.Game.GetGARCFileName("item")),Enumerable.Range(0,1000).Select(_=>{var item=new pk3DS.Core.Structures.Item(new byte[0x30]);item.BuyPrice=500;return item.Write();}).ToArray(),f.Game.GetGARCReference("item"));
        var pool=Enumerable.Range(100,40).Where(i=>i<f.Session.ItemNames.Count).ToArray();
        if(pool.Length<5)pool=Enumerable.Range(1,Math.Min(30,f.Session.ItemNames.Count-1)).ToArray();
        (HistoryOperationRecord Op,JsonArray Steps) Save(Action<GameMartService> edit,string label)
        {
            var editor=new GameMartService(f.Session);edit(editor);var count=Count(f);editor.Apply(editor.Prepare());var op=Last(f).Operation;
            check(Count(f)==(count.Entries+1,count.Operations+1)&&op.Coverage=="complete",label+" recorded complete");
            return (op,op.Config["Steps"]?.AsArray()??[]);
        }
        void Change(GameMartService editor,int shop,int slot){var row=editor.RegularShops[shop].Rows[slot];row.ItemId=row.ItemId==pool[0]?pool[1]:pool[0];}
        string Actions(JsonArray steps)=>string.Join(",",steps.Select(s=>s!["Action"]!.GetValue<string>()=="manual"?"manual":"preset"));

        var (op,steps)=Save(e=>{e.RandomizeShops(false,false,true,11,pool);Change(e,0,0);},"Shop timeline: randomize then one hand change");
        var manual=steps[1]!;
        check(Actions(steps)=="preset,manual"&&manual["Edits"]!.AsArray().Single()!["Field"]!.GetValue<string>()=="Item"&&manual["Classification"]!.GetValue<string>()=="after-random"&&manual["Edits"]![0]!["Previous"] is not null,
            "Shop timeline: only the changed slot, after the randomization it depends on");
        (op,steps)=Save(e=>{Change(e,1,1);e.RandomizeShops(true,seed:12,customPool:pool);},"Shop timeline: hand change before randomizing");
        check(Actions(steps)=="manual,preset"&&steps[0]!["Edits"]!.AsArray().Count==1,"Shop timeline: the earlier hand change keeps its place");
        (op,steps)=Save(e=>{e.RandomizeShops(false,false,true,13,pool);Change(e,2,0);e.RandomizeShops(true,seed:14,customPool:pool);},"Shop timeline: hand change between presets");
        check(Actions(steps)=="preset,manual,preset"&&steps[0]!["Seed"]!.GetValue<int>()==13&&steps[2]!["Seed"]!.GetValue<int>()==14,"Shop timeline: order and the seed of every step");
        (op,steps)=Save(e=>{e.RandomizeShops(false,false,true,15,pool);e.RandomizeShops(true,seed:16,customPool:pool);e.RandomizeShops(false,false,true,17,pool);},"Shop timeline: consecutive randomizations");
        check(Actions(steps)=="preset,preset,preset"&&steps.Select(s=>s!["Seed"]!.GetValue<int>()).SequenceEqual([15,16,17]),"Shop timeline: no hand edits are invented between presets");
        (op,steps)=Save(e=>{var row=e.BpShops[0].Rows[0];row.Price=row.Price==7?8:7;},"Shop timeline: price only");
        var edit=steps.Single()!["Edits"]!.AsArray().Single()!;
        check(op.Type=="record.edit"&&edit["Field"]!.GetValue<string>()=="Price"&&edit["Bp"]!.GetValue<bool>()&&!op.Config.ToJsonString().Contains("\"Items\""),"Shop timeline: a price change never fixes the randomized item");
        var swap=new GameMartService(f.Session);var rows=swap.RegularShops[0].Rows;rows.Move(0,1);var moved=swap.Prepare();
        // Always checked (P1.4-E): a move that changed nothing would have skipped it and changed the count of the suite.
        check(moved.Changes.Count>0,"Shop timeline: the rows moved by hand change the shop");
        swap.Apply(moved);op=Last(f).Operation;check(op.Coverage=="partial"&&op.Config["Diagnostic"] is not null&&op.Reason is not null,"Shop timeline: rows moved by hand are declared partial");
    }

    private static void ShopDraft(Fixture f,Action<bool,string> check)
    {
        Mart6Checks.Setup(f);
        var service=new GameMart6Service(f.Session);var options=EditorValues.Flatten(service.RandomOptions);int[] ids=service.Entries.Select(e=>e.Id).ToArray();
        foreach(string key in new[]{"Randomize","BanCapsule","Candies","EVItems"})options[key]=0;options["UseChecks"]=1;
        var draft=service.ReadAllItems().Select(a=>(int[])a.Clone()).ToArray();(draft[0][0],draft[0][1])=(draft[0][1],draft[0][0]);
        service.Apply(service.PrepareDraft(draft,options,ids,1));var op=Last(f).Operation;
        check(op.Coverage=="partial"&&op.Reproduction.Potential=="rules"&&op.Config["Diagnostic"] is not null&&op.Config["ManualBeforeRules"]!["Edits"]!.AsArray().Single()!["Value"] is null,
            "X/Y shop draft: shifted rows are declared partial without inventing values");
    }
}
