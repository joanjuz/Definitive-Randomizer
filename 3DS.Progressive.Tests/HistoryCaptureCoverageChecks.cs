using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using pk3DS.Core;
using pk3DS.Core.CTR;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

/// <summary>Closing checks of the history extension: the inventory, composed blocks, the shipped CSV, proposals without
/// changes, warnings, the remaining editors and a Global Template through the original engine.</summary>
internal static partial class HistoryCaptureChecks
{
    private static void Closing(Action<bool,string> check,Action<Action,string> reject)
    {
        Inventory(check);
        foreach(var version in new[]{GameVersion.USUM,GameVersion.XY})
        {
            using(var f=Create(version))Blocks(f,version.ToString(),check,reject);
            using(var f=Create(version))NoChanges(f,version.ToString(),check);
        }
        using(var f=Create(GameVersion.USUM))Warnings(f,check);
        foreach(var version in new[]{GameVersion.XY,GameVersion.ORAS,GameVersion.SM,GameVersion.USUM})using(var f=Create(version))ManualEncounters(f,version.ToString(),check);
        using(var f=new Fixture(GameVersion.XY))TypeChartAndTitles(f,check);
        using(var f=new Fixture(GameVersion.XY))PersistentItemsXy(f,check);
        using(var f=new Fixture(GameVersion.ORAS))Shuffler(f,check);
        using(var f=new Fixture(GameVersion.USUM))UsumShops(f,check);
        Reminder(check);
        if(OperatingSystem.IsWindows())FullGlobal(check).GetAwaiter().GetResult();
    }

    /// <summary>Every file of the 3DS application that writes history is classified; so are its action identifiers.</summary>
    private static void Inventory(Action<bool,string> check)
    {
        string? root=AppContext.BaseDirectory;
        while(root is not null&&!Directory.Exists(Path.Combine(root,"3DS.Progressive.App","Services")))root=Path.GetDirectoryName(root);
        check(root is not null,"Inventory: the application sources are available to the check");
        string app=Path.Combine(root!,"3DS.Progressive.App");
        var write=new Regex(@"\b(_history|History|history|current\.History)\.(Commit|CommitGarc|CommitGlobalTemplate|RecordTemplateUse)\(");
        var action=new Regex(@"\[?""ActionId""\]?\s*[,=]\s*(?:restore\?)?""([a-z0-9.\-]+)""(?:\s*:\s*""([a-z0-9.\-]+)"")?");
        var writers=new HashSet<string>();var identifiers=new HashSet<string>();
        foreach(string file in Directory.EnumerateFiles(app,"*.cs",SearchOption.AllDirectories))
        {
            string relative=Path.GetRelativePath(app,file),name=Path.GetFileNameWithoutExtension(file);
            if(Regex.IsMatch(relative,@"(^|[\\/])(bin|obj)[\\/]|Nds|Switch|SwordShield|PokeFeur")||name.StartsWith("ProjectHistory",StringComparison.Ordinal))continue;
            string text=File.ReadAllText(file);
            if(!write.IsMatch(text))continue;
            writers.Add(name);
            foreach(Match m in action.Matches(text))foreach(var group in new[]{m.Groups[1],m.Groups[2]})if(group.Success)identifiers.Add(group.Value);
        }
        var listed=HistoryInventory.Writers.Select(w=>w.File).ToHashSet();
        check(!writers.Except(listed).Any(),"Inventory: no unclassified writer · "+string.Join(", ",writers.Except(listed)));
        check(!listed.Except(writers).Any(),"Inventory: no stale entry · "+string.Join(", ",listed.Except(writers)));
        check(!identifiers.Except(HistoryInventory.ActionIds.Keys).Any(),"Inventory: no unclassified action identifier · "+string.Join(", ",identifiers.Except(HistoryInventory.ActionIds.Keys)));
        check(HistoryInventory.Writers.SelectMany(w=>w.Types).Concat(HistoryInventory.ActionIds.Values).All(t=>OperationTypeRegistry.Find(t) is not null)&&
            HistoryInventory.Writers.All(w=>w.Types.Length>0||w.Capture==HistoryInventory.Capture.Infrastructure),"Inventory: every writer names registered operation types");
        check(listed.Count==HistoryInventory.Writers.Count,"Inventory: one classification per writer");
    }

    private static void Blocks(Fixture f,string v,Action<bool,string> check,Action<Action,string> reject)
    {
        var p=f.Session;
        var template=AuthoredTemplate.Create(p,"Moves");template.Rows.Add(new(){["Move"]="9",["PP"]="31",["BattlePatch"]=""});
        // A composed application with two saves, closed by the record of the use.
        void Part(int id){var moves=new GameMoveService(p);var values=moves.Read(id);moves.Save(id,values with{PP=values.PP==20?25:20});}
        string Run(bool failSecond=false,bool close=true)
        {
            var payload=AuthoredTemplate.Store(p,template);
            using var block=HistoryBlock.Authored(template,7);
            Part(9);string application=p.History.ReadExtended().Links.Values.Last(l=>l.Op?.Config["Block"] is not null).Op!.ApplicationId;
            if(failSecond){p.History.AfterReplace=_=>throw new IOException("synthetic interruption");reject(()=>Part(11),v+" block: interrupted after the first save");p.History.AfterReplace=null;return application;}
            Part(11);
            if(close)p.History.RecordTemplateUse(payload);
            return application;
        }
        string whole=Run();
        var snapshot=p.History.ReadExtended();
        var records=snapshot.Effective().Where(e=>e.Operation.ApplicationId==whole).ToArray();
        check(records.Length==3&&records.Select(r=>r.Operation.InstanceId).Distinct().Count()==3&&records.Select(r=>r.Operation.Config["Role"]!.GetValue<string>()).SequenceEqual(["start","part","complete"])&&
            records.Take(2).All(r=>r.Operation.Coverage=="partial"&&r.Operation.Dependencies.Length>0)&&snapshot.BlockComplete(whole)==true,v+" block: parts with their own identity, complete only with its closing record");
        string failed=Run(failSecond:true);
        check(p.History.ReadExtended().BlockComplete(failed)==false&&p.History.ReadExtended().Potential(p.History.Read().Entries[^1])=="rules",v+" block: a failure after the first save leaves it incomplete");
        Forged(check,p.History.ReadExtended(),whole,failed,v);
        string open=Run(close:false);
        check(new ProjectHistory(f.Root,p.GameName).ReadExtended().BlockComplete(open)==false,v+" block: unclosed is incomplete also after reopening");
        var history=p.History;
        // Undoing needs the newest changes first; the later part of the first block is still free to undo on its own files.
        string last=Run();var later=history.ReadExtended().Effective().Where(e=>e.Operation.ApplicationId==last).ElementAt(1).Entry;
        RestorePoints.Undo(history,f.Root,later.Id);
        check(history.ReadExtended().BlockComplete(last)==false&&history.ReadExtended().Coverage()=="partial",v+" block: undoing one later save makes it incomplete");
        RestorePoints.Undo(history,f.Root,history.Read().Entries[^1].Id);
        snapshot=new ProjectHistory(f.Root,p.GameName).ReadExtended();
        check(snapshot.BlockComplete(last)==true&&snapshot.Effective().Count(e=>e.Operation.ApplicationId==last)==3,v+" block: redoing it restores the same identities");
        check(snapshot.Report().Any(line=>line.Contains("compuestos incompletos")),v+" block: incomplete blocks are reported");

        // The balance shipped with the application travels with the application that used it.
        var tools=new GameMoveService(p);var preview=tools.PreviewMoves(BatchAction.MoveBalance,new BatchSettings{MoveDescriptions=false,BattlePatches=false,ExplicitBattlePatchSelection=true},tools.Entries.Select(e=>e.Id).ToArray());
        tools.ApplyMovePreview(preview);var (entry,op)=Last(f);
        string origin=op.Config["TemplateOrigin"]!.GetValue<string>();
        check(op.Type=="template.csv"&&origin is "bundled-file" or "built-in"&&op.Coverage=="complete"&&ProjectHistory.Hash(Blob(f,op.Embedded.Single()))==op.Config["ContentUsedSha256"]!.GetValue<string>()&&
            (origin!="bundled-file"||Blob(f,op.Embedded.Single()).SequenceEqual(File.ReadAllBytes(tools.LegacyTemplatePath)))&&!entry.Parameters.ContainsKey("TemplateCSV"),v+" shipped balance CSV: the exact content used, apart from a custom one ("+origin+")");
        tools=new GameMoveService(p);var repeat=tools.PreviewMoves(BatchAction.MoveBalance,new BatchSettings{MoveDescriptions=false,BattlePatches=false,ExplicitBattlePatchSelection=true},tools.Entries.Select(e=>e.Id).ToArray());
        var count=Count(f);check(repeat.CanApply&&repeat.Changes.Count==0,v+" template without changes can be applied");
        tools.ApplyMovePreview(repeat);
        check(Count(f)==(count.Entries+1,count.Operations+1)&&Last(f).Operation.Config["TemplateOrigin"]!.GetValue<string>()==origin,v+" template without changes is an effective application");
    }

    /// <summary>The closing record must name exactly the real parts of its application: never a subset, a repetition or someone else's.</summary>
    private static void Forged(Action<bool,string> check,HistoryExtensionSnapshot snapshot,string whole,string other,string v)
    {
        var records=snapshot.Effective().Where(e=>e.Operation.ApplicationId==whole).ToArray();
        string first=records[0].Entry.Id.ToString("D"),second=records[1].Entry.Id.ToString("D");
        string foreign=snapshot.Effective().First(e=>e.Operation.ApplicationId==other).Entry.Id.ToString("D");
        HistoryExtensionSnapshot Change(int index,Action<JsonObject> change)
        {
            var links=snapshot.Links.ToDictionary(l=>l.Key,l=>l.Value);var (entry,op)=records[index];
            var config=(JsonObject)op.Config.DeepClone();change(config);
            links[entry.Id]=links[entry.Id] with {Op=op with {Config=config}};
            return snapshot with {Links=links};
        }
        HistoryExtensionSnapshot Parts(params JsonNode?[] parts)=>Change(2,c=>c["Parts"]=new JsonArray(parts.Select(p=>p?.DeepClone()).ToArray()));
        check(Parts(first,second).BlockComplete(whole)==true,v+" block: the closing record of the real parts is complete");
        var forged=new (string Case,HistoryExtensionSnapshot Snapshot)[]
        {
            ("an omitted part",Parts(first)),("no parts",Parts()),("a duplicated part",Parts(first,second,second)),("parts out of order",Parts(second,first)),
            ("an unknown part",Parts(first,second,Guid.NewGuid().ToString("D"))),("a part of another application",Parts(first,foreign)),
            ("a malformed part",Parts(first,second,5)),("a missing part list",Change(2,c=>c.Remove("Parts"))),
            ("a second closing record",Change(1,c=>{c["Role"]=HistoryBlock.Complete;c["Parts"]=new JsonArray(first);})),
            ("a part of another block",Change(0,c=>c["Block"]=Guid.NewGuid().ToString("D"))),("a part with an unknown role",Change(1,c=>c["Role"]="other")),
        };
        foreach(var (name,forgedSnapshot) in forged)
            check(forgedSnapshot.BlockComplete(whole)==false&&forgedSnapshot.Potential(records[2].Entry)=="rules",v+" block: a closing record with "+name+" is incomplete");
    }

    private static void NoChanges(Fixture f,string v,Action<bool,string> check)
    {
        var tools=new GameMoveService(f.Session);int[] ids=tools.Entries.Select(e=>e.Id).ToArray();
        var random=tools.PreviewMoves(BatchAction.MoveRandomize,new BatchSettings{Seed=-9},ids);var count=Count(f);
        check(random.Changes.Count==0&&random.CanApply,v+" a valid randomization without changes can be applied");
        check(Count(f)==count,v+" cancelling it records nothing");
        tools.ApplyMovePreview(random);
        check(Count(f)==(count.Entries+1,count.Operations+1)&&Last(f).Operation.Rng!.Seed32==-9&&Last(f).Entry.Files.Count==0,v+" applying it records the seed and the rules");
        var personal=f.Session.PreviewPersonal(BatchAction.PersonalModify,new BatchSettings(),f.Session.Entries.Select(e=>e.Index).ToArray());
        check(!personal.CanApply,v+" an action without rules nor changes cannot be applied");
    }

    private static void Warnings(Fixture f,Action<bool,string> check)
    {
        var history=f.Session.History;var heard=new List<string>();history.Warned+=heard.Add;
        string path=Path.Combine(f.Root,"data.bin");File.WriteAllBytes(path,[0]);
        void Commit(byte next,string module)=>history.Commit([new FileChange(path,File.ReadAllBytes(path),[next])],module,"Acción de prueba",[]);
        var moves=new GameMoveService(f.Session);moves.Save(9,moves.Read(9) with{Power=44});
        check(heard.Count==0,"Warnings: a fully described change is silent");
        Commit(1,"Prueba");Commit(2,"Prueba");
        check(heard.Count==1&&heard[0].Contains("no registra esta operación"),"Warnings: an undescribed change is told once");
        using(HistoryCapture.Suppress())Commit(3,"Otra");
        check(heard.Count==1,"Warnings: replays are silent");
        Commit(4,"SMDH");
        check(heard.Count==2&&heard[1].Contains(HistoryRegistryCapture.LocalReason),"Warnings: a change recorded only as local is told with its reason");
        var snapshot=history.ReadExtended();
        check(snapshot.Coverage()=="partial"&&snapshot.Report().Any(l=>l.Contains("sin operación registrada"))&&snapshot.Report().Any(l=>l.Contains("sin cobertura completa")),"Warnings: diagnostics stay available when consulting");
        string export=Path.Combine(f.Root,"export.json");var notices=history.Export(export);
        check(notices.Count==0&&JsonNode.Parse(File.ReadAllText(export))!["Diagnostics"]!.AsArray().Count>1,"Warnings: diagnostics travel with the export");
        var node=JsonNode.Parse(File.ReadAllText(history.ExtensionPath))!.AsObject();node["Version"]=9;File.WriteAllText(history.ExtensionPath,node.ToJsonString());
        moves=new GameMoveService(f.Session);moves.Save(9,moves.Read(9) with{Power=45});
        check(heard.Count==3&&heard[2].Contains("Se conserva sin cambios"),"Warnings: an extension that cannot be written is told after saving");
        check(history.ReadExtended().Report().Any(l=>l.Contains("formato que esta versión no conoce")),"Warnings: the incompatibility is listed");
    }

    private static void ManualEncounters(Fixture f,string v,Action<bool,string> check)
    {
        var service=new GameEncounterService(f.Session);int id=service.Entries[0].Id;
        var values=EditorValues.Flatten(service.Read(id));string key=values.Keys.First(k=>k.EndsWith("Species",StringComparison.Ordinal));values[key]=values[key]==25?26:25;
        var count=Count(f);service.Save(id,values);var op=Last(f).Operation;
        check(Count(f)==(count.Entries+1,count.Operations+1)&&op is {Type:"record.edit"}&&op.Config["Editor"]!.GetValue<string>()==nameof(GameEncounterService)&&
            op.Config["Classification"]!.GetValue<string>()=="relative"&&op.Config["Edits"]!.AsArray().Any(e=>e!["Field"]!.GetValue<string>()==key)&&op.Preconditions.Length>0,v+" manual encounter: changed slot fields and its record");
    }

    private static void TypeChartAndTitles(Fixture f,Action<bool,string> check)
    {
        int offset=0xD12A8;byte[] battle=Enumerable.Repeat((byte)0xA5,offset+324+64).ToArray();"CRO0"u8.CopyTo(battle.AsSpan(0x80));battle.AsSpan(offset,324).Fill(4);
        File.WriteAllBytes(Path.Combine(f.Game.RomFS,"DllBattle.cro"),battle);
        var chart=new GameTypeChartService(f.Session);var draft=chart.Read();draft[17]=8;var preview=chart.Preview(draft);chart.Apply(preview.File,preview.Changes);
        var op=Last(f).Operation;
        check(op is {Type:"record.edit",Coverage:"complete"}&&op.Config["Kind"]!.GetValue<string>()=="typechart"&&op.Config["Edits"]!.AsArray().Single()!["Record"]!.GetValue<int>()==17&&op.Preconditions.Length>0,"Type chart: the changed cell");

        using var bitmap=new System.Drawing.Bitmap(8,8);bitmap.SetPixel(0,0,System.Drawing.Color.Red);byte[] image=GameGraphicsCodec.EncodeRgba8(bitmap);
        string path=Path.Combine(f.Game.RomFS,"a","1","6","5");Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[][] records=Enumerable.Range(0,481).Select(_=>new byte[]{0,5,8}).ToArray();for(int i=467;i<481;i++)records[i]=TitleScreenChecks.Archive(image);
        new pk3DS.Core.GARCFile(GARC.PackGARC(records,f.Game.GARCVersion,4),f.Game.GetGARCReference("titlescreen"),path).Save();
        var titles=new GameTitleScreenService(f.Session);bitmap.SetPixel(0,0,System.Drawing.Color.Blue);titles.Replace(467,2,GameGraphicsCodec.EncodeRgba8(bitmap));titles.Apply();
        op=Last(f).Operation;
        check(op is {Type:"resource.replace",Coverage:"none",Embedded.Length:0}&&op.Reason==HistoryRegistryCapture.LocalReason,"Title images: local, with the reason and no image");
        // The MOFLEX replacement needs external tools: its classification from the journal is what can be checked here.
        var movie=HistoryRegistryCapture.Describe(f.Root,"XY","Animaciones de título · Gen6","Sustituir vídeo MOFLEX",new Dictionary<string,string>(),[],[new FileChange(path,[1],[2])]);
        check(movie is {Type:"resource.replace",Coverage:"none",Embedded.Count:0},"MOFLEX: classified as a local resource");
    }

    private static void PersistentItemsXy(Fixture f,Action<bool,string> check)
    {
        var profile=Gen6PersistentItemsChecks.Setup(f,false);
        var service=new GameGen6PersistentItemsService(f.Session,profile);service.Apply(service.Preview(new Dictionary<string,int>{{"Enable",1}},[1]));
        var on=Last(f).Operation;
        service=new GameGen6PersistentItemsService(f.Session,profile);service.Apply(service.Preview(new Dictionary<string,int>{{"Enable",0}},[1]));
        var off=Last(f).Operation;
        check(on.Type=="patch.persistent-items"&&on.Config["State"]!.GetValue<string>()=="enabled"&&off.Config["State"]!.GetValue<string>()=="disabled"&&on.InstanceId!=off.InstanceId&&NoContent(f,on),"X/Y Persistent Items: activation and removal through the service");
    }

    private static void Shuffler(Fixture f,Action<bool,string> check)
    {
        string path=Path.Combine(f.Game.RomFS,"a","9","9","9");Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        f.WriteGarc(path,[new byte[]{1,2},new byte[]{3,4,5,6},new byte[]{7}],f.Game.GetGARCReference("personal"));
        var service=new GameGarcShuffleService(f.Session);var preview=Enumerable.Range(1,20).Select(seed=>service.Preview("a/9/9/9",seed)).First(p=>p.Changes.Count>0);
        string backup=Path.Combine(Path.GetTempPath(),"history-shuffle-"+Guid.NewGuid().ToString("N")+".zip");service.Apply(preview,backup);File.Delete(backup);var op=Last(f).Operation;
        check(op is {Type:"garc.shuffle",Coverage:"none",Embedded.Length:0}&&op.Rng!.Seed32==preview.Seed,"GARC Shuffler: local, with its seed and no content");
    }

    private static void UsumShops(Fixture f,Action<bool,string> check)
    {
        ModuleChecks.CreateArchives(f);
        File.WriteAllBytes(Path.Combine(f.Game.RomFS,"Shop.cro"),StablePolishChecks.UsumShop67());SyntheticCrr.Credit(f.Game.RomFS);
        f.WriteGarc(Path.Combine(f.Game.RomFS,f.Game.GetGARCFileName("item")),Enumerable.Range(0,1000).Select(_=>{var item=new pk3DS.Core.Structures.Item(new byte[0x30]);item.BuyPrice=500;return item.Write();}).ToArray(),f.Game.GetGARCReference("item"));
        var pool=Enumerable.Range(1,Math.Min(30,f.Session.ItemNames.Count-1)).ToArray();
        var editor=new GameMartService(f.Session);var count=Count(f);
        editor.RandomizeShops(false,false,true,41,pool);var row=editor.BpShops[0].Rows[0];row.Price=row.Price==7?8:7;editor.RandomizeShops(true,seed:42,customPool:pool);
        var preview=editor.Prepare();editor.Apply(preview);var op=Last(f).Operation;
        var steps=op.Config["Steps"]!.AsArray();
        check(Count(f)==(count.Entries+1,count.Operations+1)&&op.Type=="shops.randomize"&&steps.Select(s=>s!["Action"]!.GetValue<string>()=="manual").SequenceEqual([false,true,false])&&
            steps[0]!["Seed"]!.GetValue<int>()==41&&steps[2]!["Seed"]!.GetValue<int>()==42&&steps[1]!["Edits"]!.AsArray().Single()!["Field"]!.GetValue<string>()=="Price",
            "USUM shops: presets and the price changed between them, in order with their seeds");
        // Installing the single purchase needs the verified USUM executable, which no synthetic Shop.cro is: it is refused
        // before anything is saved, so its capture stays pending of a real title (the preset step is shared with the others).
        editor=new GameMartService(f.Session);editor.SinglePurchaseSpecials();count=Count(f);bool refused=false;
        try{editor.Prepare();}catch(Exception ex)when(ex is InvalidDataException or IOException){refused=true;}
        check(refused&&Count(f)==count,"USUM shops: single purchase on an unverified executable records nothing");
    }

    private static void Reminder(Action<bool,string> check)
    {
        var zones=Map3dsReminderChecks.Zones();var backend=Map3dsReminderChecks.Backend(zones);
        string root=Path.Combine(Path.GetTempPath(),"history-reminder");
        var parameters=new Dictionary<string,string>{{"ActionId",Map3dsNpcMoveService.ReminderActionId},{"Game","X"},{"Zone","1"},{"X","31"},{"Y","15"},{"Gameplay","not tested"}};
        int area=backend.Zone(1).Area,template=backend.Reminder!.Zone;
        var capture=Map3dsNpcMoveService.ReminderCapture(root,Path.Combine(root,"zones"),Path.Combine(root,"models"),backend,1,area,template,parameters);
        check(capture.Type=="map.move-reminder"&&capture.Preconditions.Select(p=>p.Ref).SequenceEqual(["zones#1","models#"+area,"zones#"+template])&&
            capture.Preconditions.All(p=>p.Sha256 is {Length:64})&&capture.Config["Parameters"]!["X"]!.GetValue<string>()=="31"&&capture.Config["Parameters"]!["Gameplay"] is null&&capture.Embedded.Count==0,
            "Move reminder: instruction, records it changes and template it copies (needs a real title to apply)");
    }

    /// <summary>Two different Global Templates through the original engine, with operations between them.</summary>
    private static async Task FullGlobal(Action<bool,string> check)
    {
        using var f=new Fixture(GameVersion.USUM);ModuleChecks.CreateArchives(f);GlobalApplicationChecks.PrepareOpenable(f);
        GlobalTemplateDocument Document(bool personal)
        {
            var doc=GlobalTemplateDocument.Empty("USUM",7);
            if(personal)NativeMasterBatchBridge.Capture(doc,new MasterBatchState(BatchAction.PersonalRandomize,new(){Abilities=true},0),7);
            else NativeMasterBatchBridge.Capture(doc,new MasterBatchState(BatchAction.MoveRandomize,new(){MoveTypes=true},0),7);
            doc.SetSection("Actions",new JsonArray(new JsonObject{["Id"]=personal?"personal.randomize":"moves.randomize",["Parameters"]=new JsonObject()}));
            return doc;
        }
        async Task<(HistoryOperationRecord Op,int Seed)> Apply(GlobalTemplateDocument doc)
        {
            var session=GameProjectSession.Open(f.Root,recoverInterruptedSave:false);
            using var preview=await new GlobalTemplateApplication(session).PreviewAsync(doc);
            var count=session.History.ReadExtended().Links.Count;
            new GlobalTemplateApplication(session).Apply(preview);
            var snapshot=session.History.ReadExtended();
            var master=snapshot.Document.Entries.Last(e=>e.Parameters.ContainsKey("GlobalTemplateSnapshot"));
            check(snapshot.Links.Count==count+1,"Global engine: one operation for the whole application");
            return (snapshot.Links[master.Id].Op!,preview.Seed);
        }
        var first=await Apply(Document(false));
        var open=GameProjectSession.Open(f.Root,recoverInterruptedSave:false);
        var tools=new GameMoveService(open);tools.ApplyMovePreview(tools.PreviewMoves(BatchAction.MoveRandomize,new BatchSettings{Seed=8,MoveCategories=true},tools.Entries.Select(e=>e.Id).ToArray()));
        var between=open.History.ReadExtended().Effective().Last().Operation;
        tools=new GameMoveService(open);tools.Save(9,tools.Read(9) with{Power=47});
        var second=await Apply(Document(true));
        var history=GameProjectSession.Open(f.Root,recoverInterruptedSave:false).History;
        var snapshot=history.ReadExtended();var order=snapshot.Effective().Select(e=>e.Operation.Type).ToArray();
        check(order.SequenceEqual(["global-template.apply","moves.randomize","record.edit","global-template.apply"]),"Global engine: applications, randomization and manual edit in order · "+string.Join(",",order));
        check(first.Op.Rng!.Seed32==first.Seed&&second.Op.Rng!.Seed32==second.Seed&&between.Rng!.Seed32==8,"Global engine: the seeds really used");
        JsonNode Snapshot(HistoryOperationRecord op)=>JsonNode.Parse(File.ReadAllBytes(Path.Combine(history.StorageDirectory,ProjectHistory.BlobFolder,op.Embedded.Single())))!;
        check(Snapshot(first.Op)["Actions"]![0]!["Id"]!.GetValue<string>()=="moves.randomize"&&Snapshot(second.Op)["Actions"]![0]!["Id"]!.GetValue<string>()=="personal.randomize"&&
            Snapshot(first.Op)["ProgressiveApp"]?["MasterBatches"] is not null,"Global engine: each application keeps its own effective snapshot and dependencies");
        var master=history.Read().Entries.Last(e=>e.Parameters.ContainsKey("GlobalTemplateSnapshot"));
        RestorePoints.Undo(history,f.Root,master.Id);RestorePoints.Undo(history,f.Root,history.Read().Entries[^1].Id);
        check(history.ReadExtended().Effective().Count(e=>e.Operation.Type=="global-template.apply")==2,"Global engine: undo and redo keep both blocks");

        var lossy=Document(false);var native=lossy.Section("ProgressiveApp")!.DeepClone().AsObject();
        native["HistoryCoverage"]=new JsonObject{["Version"]=1,["Notes"]=new JsonArray("Operación omitida de prueba")};lossy.SetSection("ProgressiveApp",native);
        var described=HistoryGlobalCapture.Describe(lossy,1,f.Root,"USUM",7);
        check(described.Coverage!="complete"&&described.Config["Omitted"]!.AsArray().Count>0,"Global engine: a filtered recipe that lost information is never complete");
    }
}
