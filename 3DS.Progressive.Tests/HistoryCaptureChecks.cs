using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows.Controls;
using pk3DS.Core;
using pk3DS.Core.Structures;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using Legacy=ThreeDS.Progressive.Services.ProgressiveLegacy;

/// <summary>
/// The main randomizations record what they really ran with in the history extension. Synthetic USUM and X/Y fixtures;
/// no ROM, not in game. The engines are covered by their own suites.
/// </summary>
internal static partial class HistoryCaptureChecks
{
    internal static void Run(Action<bool,string> check,Action<Action,string> reject,string? part=null)
    {
        using var state=new TestState();
        foreach(var version in new[]{GameVersion.USUM,GameVersion.XY})
        {
            if(part is not null&&part!=version.ToString())continue;
            using var f=Create(version);string v=version.ToString();
            Moves(f,v,check,reject);Pokemon(f,v,check);Evolutions(f,v,check);EggMoves(f,v,check);LevelUp(f,v,check,reject);
            // Its own tables: Progressive Move Power needs valid moves for every level.
            if(OperatingSystem.IsWindows()){using var clean=TrainerMovePowerScenario.Create(version);Trainers(clean,v,check,reject);}

        }
        if(part is null or "editors")Editors(check,reject);
        if(part is null or "maps")MapsAndManual(check,reject);
        if(part is null or "systems")Systems(check,reject);
        if(part is null or "closing")Closing(check,reject);
    }
    internal static Fixture Create(GameVersion version)
    {
        var f=new Fixture(version);ModuleChecks.CreateArchives(f);
        var eggs=Enumerable.Range(0,840).Select(_=>
        {
            EggMoves egg=f.Game.Generation==7?new EggMoves7(new byte[4]):new EggMoves6(new byte[2]);
            egg.Moves=[1,2,3];return egg.Write();
        }).ToArray();
        f.WriteGarc(ModuleChecks.PathFor(f,"eggmove"),eggs,f.Game.GetGARCReference("eggmove"));
        return f;
    }
    private static (HistoryEntry Entry,HistoryOperationRecord Operation) Last(Fixture f)
    {
        var snapshot=f.Session.History.ReadExtended();var entry=snapshot.Document.Entries[^1];
        if(!snapshot.Links.TryGetValue(entry.Id,out var link)||link.Op is null)
            throw new Exception("FAIL: the last entry has no operation: "+entry.Action+" "+string.Join(" | ",snapshot.Diagnostics.Select(d=>d.Message)));
        return (entry,link.Op);
    }
    private static (int Entries,int Operations) Count(Fixture f)
    {
        var snapshot=f.Session.History.ReadExtended();
        return (snapshot.Document.Entries.Count,snapshot.Links.Values.Count(l=>l.Op is not null));
    }
    private static bool Previous(HistoryOperationRecord op,Fixture f,string table,byte[] before)=>op.Dependencies.Any(d=>
        d.Ref==Path.GetRelativePath(f.Root,ModuleChecks.PathFor(f,table)).Replace('\\','/')&&d.Sha256==ProjectHistory.Hash(before));
    private static byte[] Bytes(Fixture f,string table)=>File.ReadAllBytes(ModuleChecks.PathFor(f,table));
    private static byte[] Blob(Fixture f,string sha)=>File.ReadAllBytes(Path.Combine(f.Session.History.StorageDirectory,ProjectHistory.BlobFolder,sha));
    /// <summary>Undo restores the files, redo restores the instance, and a new session still reads it.</summary>
    private static void UndoRedo(Fixture f,string table,string label,Action<bool,string> check)
    {
        var (entry,op)=Last(f);byte[] after=Bytes(f,table);var history=f.Session.History;
        RestorePoints.Undo(history,f.Root,entry.Id);
        check(!history.ReadExtended().Effective().Any(e=>e.Operation.InstanceId==op.InstanceId),label+" undo reverts the instance");
        RestorePoints.Undo(history,f.Root,history.Read().Entries[^1].Id);
        var reopened=Fixture.CreateSession(f.Game,f.Root,f.PersonalPath).History.ReadExtended();
        check(Bytes(f,table).SequenceEqual(after)&&reopened.Effective().Single(e=>e.Operation.InstanceId==op.InstanceId).Operation.Rng?.Seed32==op.Rng?.Seed32&&
            reopened.Diagnostics.All(d=>d.Informational),label+" redo and reopening keep identity and seed");
    }

    private static void Moves(Fixture f,string v,Action<bool,string> check,Action<Action,string> reject)
    {
        var moves=new GameMoveService(f.Session);int[] all=moves.Entries.Select(e=>e.Id).ToArray();
        var settings=new BatchSettings{Seed=-77,MoveTypes=true,MoveCategories=false,Abilities=true};
        var count=Count(f);byte[] before=Bytes(f,"move");
        var preview=moves.PreviewMoves(BatchAction.MoveRandomize,settings,all);
        check(Count(f)==count,v+" moves: a cancelled preview records nothing");
        moves.ApplyMovePreview(preview);
        var (entry,op)=Last(f);
        check(op.Type=="moves.randomize"&&op.Algo=="moves.randomize@1"&&op.Rng is {Scheme:"legacy-int32",Seed32:-77,Isolation:"local-random"}&&op.Reproduction.Potential=="exact"&&op.Coverage=="complete",v+" moves: negative seed and isolated generator");
        check(op.Config["MoveTypes"]!.GetValue<bool>()&&!op.Config["MoveCategories"]!.GetValue<bool>()&&op.Config["Abilities"] is null&&op.Config["Scope"]!.GetValue<string>()=="All",v+" moves: only the applied options");
        check(Previous(op,f,"move",before)&&!entry.Parameters.ContainsKey("Seed"),v+" moves: previous fingerprint, seed outside the journal");
        byte[] first=Bytes(f,"move");
        UndoRedo(f,"move",v+" moves:",check);
        File.WriteAllBytes(ModuleChecks.PathFor(f,"move"),before);
        moves=new GameMoveService(f.Session);
        moves.ApplyMovePreview(moves.PreviewMoves(BatchAction.MoveRandomize,settings,all));
        var repeated=Last(f).Operation;
        check(Bytes(f,"move").SequenceEqual(first),v+" moves: the recorded seed reproduces the result");
        check(repeated.InstanceId!=op.InstanceId&&repeated.ApplicationId!=op.ApplicationId&&repeated.OperationId!=op.OperationId,v+" moves: a repeated randomization has its own identity");
        var stale=moves.PreviewMoves(BatchAction.Metronome,new BatchSettings(),all);
        byte[] current=Bytes(f,"move");File.WriteAllBytes(ModuleChecks.PathFor(f,"move"),before);count=Count(f);
        reject(()=>moves.ApplyMovePreview(stale),v+" moves: a stale proposal fails");
        check(Count(f)==count,v+" moves: a failed operation records nothing");
        File.WriteAllBytes(ModuleChecks.PathFor(f,"move"),current);moves=new GameMoveService(f.Session);
        f.Session.History.AfterReplace=_=>throw new IOException("synthetic failure");
        reject(()=>moves.ApplyMovePreview(moves.PreviewMoves(BatchAction.Metronome,new BatchSettings(),all)),v+" moves: an interrupted save fails");
        f.Session.History.AfterReplace=null;
        check(Count(f)==count&&Bytes(f,"move").SequenceEqual(current),v+" moves: an interrupted save records nothing");
        moves=new GameMoveService(f.Session);moves.ApplyMovePreview(moves.PreviewMoves(BatchAction.Metronome,new BatchSettings{Seed=9},all));
        check(Last(f).Operation is {Type:"moves.metronome",Rng:null,Reproduction.Potential:"exact"},v+" Metronome records no seed");
        moves=new GameMoveService(f.Session);var again=moves.PreviewMoves(BatchAction.Metronome,new BatchSettings(),all);
        moves.ApplyMovePreview(again);
        check(again.Changes.Count==0&&Last(f).Entry.Parameters.ContainsKey(ProjectHistory.NoFileChanges),v+" Metronome without changes is still recorded");

        // Replays of recipes and Batch keep their previous behaviour.
        count=Count(f);
        HistoryOperationCapture.ReplayBatch(f.Session,"synthetic",new JsonObject{["Format"]=HistoryOperationCapture.Format,["Action"]="MoveRandomize",["Scope"]="All",
            ["Settings"]=System.Text.Json.JsonSerializer.SerializeToNode(new BatchSettings{MoveTypes=true})},false);
        check(Count(f)==(count.Entries+1,count.Operations),v+" moves: a recipe replay is not captured as an editor operation");
    }

    private static void Pokemon(Fixture f,string v,Action<bool,string> check)
    {
        var p=f.Session;int[] all=p.Entries.Select(e=>e.Index).ToArray();
        var settings=new BatchSettings{Seed=-5,Types=true,Abilities=true,BanTraps=true,RemoveEvs=true};
        byte[] before=File.ReadAllBytes(f.PersonalPath);
        var preview=p.PreviewPersonal(BatchAction.PersonalRandomize,settings,all);
        settings.StatSlots[0]=false; // Later interface changes never reach a prepared proposal.
        p.ApplyPersonalPreview(preview);
        var op=Last(f).Operation;
        check(op is {Type:"personal.randomize",Rng:{Seed32:-5,Isolation:"global-util-rand"},Reproduction.Potential:"seeded"},v+" Pokémon: real seed, shared generator");
        check(op.Config["Types"]!.GetValue<bool>()&&op.Config["BanTraps"]!.GetValue<bool>()&&op.Config["RemoveEvs"] is null&&op.Config["StatSlots"]![0]!.GetValue<bool>(),v+" Pokémon: effective options frozen at preview");
        check(op.Dependencies.Any(d=>d.Sha256==ProjectHistory.Hash(before)),v+" Pokémon: previous table fingerprint");
        string csv=Path.Combine(f.Root,"external","stats.csv");Directory.CreateDirectory(Path.GetDirectoryName(csv)!);
        File.WriteAllText(csv,"Entry,Pokemon,HP,ATK,DEF,SPA,SPD,SPE,Notes\n1,,120,110,100,90,80,70,Propias\n");byte[] source=File.ReadAllBytes(csv);
        var modify=new BatchSettings{PersonalTemplate=true,TemplatePath=csv};
        p.ApplyPersonalPreview(p.PreviewPersonal(BatchAction.PersonalModify,modify,all));
        op=Last(f).Operation;
        check(op is {Type:"personal.modify",Rng:null}&&op.Config["Template"]!["FileName"]!.GetValue<string>()=="stats.csv"&&Blob(f,op.Embedded.Single()).SequenceEqual(source),v+" Pokémon: the stats template travels by SHA-256");
        check(!op.Config.ToJsonString().Contains(f.Root.Replace("\\","\\\\"),StringComparison.OrdinalIgnoreCase)&&op.Dependencies.All(d=>!Path.IsPathRooted(d.Ref)),v+" Pokémon: no local path");
        var same=p.PreviewPersonal(BatchAction.PersonalModify,modify,all);p.ApplyPersonalPreview(same);
        check(same.Changes.Count==0&&Last(f).Entry.Files.Count==0&&Last(f).Operation.InstanceId!=op.InstanceId,v+" Pokémon: a successful action without changes is recorded");
        p.ApplyPersonalPreview(p.PreviewPersonal(BatchAction.BanTrappingAbilities,new BatchSettings(),all));
        check(Last(f).Operation is {Type:"personal.ban-traps",Rng:null}&&Last(f).Operation.Config["BanTraps"] is null,v+" Pokémon: trapping abilities exclusion");
    }

    private static void Evolutions(Fixture f,string v,Action<bool,string> check)
    {
        foreach(var (operation,type) in new[]{(1,"evolutions.randomize"),(2,"evolutions.every-level"),(3,"evolutions.remove-trade"),(0,"evolutions.customize")})
        {
            var service=new GameEvolutionService(f.Session);var options=EditorValues.Flatten(service.RandomOptions);options["Operation"]=operation;
            byte[] before=Bytes(f,"evolution");var count=Count(f);
            var proposal=service.Preview(options,service.Entries.Select(e=>e.Id).ToArray());
            check(Count(f)==count,$"{v} {type}: preview records nothing");
            service.Apply(proposal);var (entry,op)=Last(f);
            bool random=operation!=3;
            check(op.Type==type&&(random?op.Rng!.Seed32==proposal.Seed&&op.Reproduction.Potential=="seeded":op.Rng is null),$"{v} {type}: seed actually used");
            var recorded=op.Config["Options"]!.AsObject();
            check(recorded["Operation"]!.GetValue<int>()==operation&&(operation==0?recorded["BST"] is not null&&recorded["Legends"] is null:recorded["BST"] is null)&&Previous(op,f,"evolution",before),$"{v} {type}: effective options and previous fingerprint");
            check(entry.Parameters.GetValueOrDefault("ActionId")==(operation switch{1=>"evolutions.randomize",2=>"evolutions.every-level",3=>"evolutions.remove-trade",_=>null}),$"{v} {type}: journal entry as before");
        }
    }

    private static void EggMoves(Fixture f,string v,Action<bool,string> check)
    {
        var service=new GameEggMoveService(f.Session);var options=EditorValues.Flatten(service.RandomOptions);options["Count"]=7;
        byte[] before=Bytes(f,"eggmove");
        var proposal=service.Preview(options,[1,2]);service.Apply(proposal);var op=Last(f).Operation;
        check(op is {Type:"egg-moves.randomize",Rng:{Scheme:"dr-seed-1",Isolation:"scoped"},Reproduction.Potential:"seeded"}&&op.Rng.Seed32==proposal.Seed&&op.Rng.Derivation!.Operation==op.OperationId,v+" egg moves: dr-seed-1 operation actually used");
        check(op.Config["Options"]!["Count"]!.GetValue<int>()==7&&op.Config["Scope"]!.AsArray().Count==2&&op.Config["BannedMoves"]!.AsArray().Any(n=>n!.GetValue<int>()==165)&&Previous(op,f,"eggmove",before),v+" egg moves: options, scope, exclusions and fingerprint");
        UndoRedo(f,"eggmove",v+" egg moves:",check);
    }

    private static void LevelUp(Fixture f,string v,Action<bool,string> check,Action<Action,string> reject)
    {
        var settings=new LevelUpRandomSettings(false,true,60,true,12,true,true,40,true,true);
        byte[] before=Bytes(f,"levelup");
        // The previous behaviour: the same sequence start gives the same bytes with or without the capture.
        Util.ReseedRand(4242);byte[] reference=new GameLevelUpService(f.Session).PrepareRandomization(settings).Output;
        var service=new GameLevelUpService(f.Session);var preview=service.PrepareSeededRandomization(settings,4242);
        check(preview.Output.SequenceEqual(reference),v+" Level Up: recording the seed does not change the draws");
        var count=Count(f);service.ApplyRandomization(preview);var (entry,op)=Last(f);
        check(Count(f)==(count.Entries+1,count.Operations+1)&&op is {Type:"level-up-moves.randomize",Rng:{Seed32:4242,Isolation:"global-util-rand"},Reproduction.Potential:"seeded"},v+" Level Up: seed and shared generator");
        check(op.Config["Settings"]!["ScalePowerByLevel"]!.GetValue<bool>()&&op.Config["Settings"]!["StabPercent"]!.GetValue<int>()==60&&op.Config["Exclusions"]!.AsArray().Count>0&&Previous(op,f,"levelup",before)&&op.Dependencies.Length>=3,
            v+" Level Up: progressive option, effective exclusions and dependencies");
        check(entry.Parameters["ActionId"]=="level-up-moves.randomize"&&!entry.Parameters.ContainsKey("Seed"),v+" Level Up: journal entry as before");
        UndoRedo(f,"levelup",v+" Level Up:",check);
        service=new GameLevelUpService(f.Session);service.ApplyRandomization(service.PrepareRandomization(settings));
        check(Last(f).Operation is {Rng:null,Reproduction.Potential:"rules"},v+" Level Up: an unrecorded seed is never invented");
        service=new GameLevelUpService(f.Session);service.ApplyRandomization(service.PrepareRandomization(settings,metronome:true));
        check(Last(f).Operation is {Type:"level-up-moves.metronome",Rng:null},v+" Level Up Metronome");
        service=new GameLevelUpService(f.Session);service.ApplyRandomization(service.PrepareRandomization(settings,metronome:true));
        check(Last(f).Entry.Parameters.ContainsKey(ProjectHistory.NoFileChanges),v+" Level Up Metronome without changes is recorded");
        var recipe=LevelUpRandomizationRecipe.HistoryParameters(preview.Settings!);
        var payload=new JsonObject{["Scope"]="All",["Options"]=new JsonObject(recipe.Where(p=>p.Key is not ("ActionId" or "Scope" or "ExcludedMoves")).Select(p=>KeyValuePair.Create(p.Key,(JsonNode?)JsonValue.Create(int.Parse(p.Value)))))};
        count=Count(f);LevelUpRandomizationRecipe.Replay(f.Session,payload,11,false);
        check(Count(f).Operations==count.Operations,v+" Level Up: a recipe replay is not captured");
    }

    private static void Trainers(Fixture f,string v,Action<bool,string> check,Action<Action,string> reject)
    {
        var trainers=new GameTrainerService(f.Session);var options=EditorValues.Flatten(trainers.RandomOptions);
        if(f.Game.Generation==6)options["CHK_StoryMEvos"]=0;
        options[Legacy.TrainerLogicHost.MovePowerKey]=1;options[Legacy.TrainerLogicHost.MovePowerGuaranteeKey]=1;options["CB_Moves"]=2;
        byte[] teams=Bytes(f,"trpoke"),headers=Bytes(f,"trdata");var count=Count(f);
        var proposal=trainers.Preview(options,[1,2]);
        check(Count(f)==count,v+" trainers: preview records nothing");
        // A different selection prepared later and never applied.
        var discarded=new Dictionary<string,int>(options){[Legacy.TrainerLogicHost.MovePowerKey]=0};_=trainers.Preview(discarded,[1]);
        trainers.Apply(proposal);var (entry,op)=Last(f);
        check(op is {Type:"trainers.randomize",Rng:{Scheme:"dr-seed-1",Isolation:"scoped"},Reproduction.Potential:"seeded"}&&op.Rng.Seed32==proposal.Seed&&op.Rng.Derivation!.Operation==op.OperationId,v+" trainers: dr-seed-1 operation actually used");
        check(op.Config["Controls"]![Legacy.TrainerLogicHost.MovePowerKey]!.GetValue<int>()==1&&op.Config["Controls"]![Legacy.TrainerLogicHost.MovePowerGuaranteeKey]!.GetValue<int>()==1&&
            op.Config["Scope"]!.AsArray().Count==2,v+" trainers: applied controls and scope, not later selections");
        check(Encoding.UTF8.GetString(Blob(f,op.Embedded.Single()))==entry.Parameters["TrainerTemplate"]&&op.Config["TemplateSha256"]!.GetValue<string>()==op.Embedded.Single(),v+" trainers: the effective template is embedded");
        check(Previous(op,f,"trpoke",teams)&&Previous(op,f,"trdata",headers)&&new[]{"personal","move","levelup","evolution"}.All(t=>op.Dependencies.Any(d=>d.Ref==Path.GetRelativePath(f.Root,ModuleChecks.PathFor(f,t)).Replace('\\','/'))),v+" trainers: dependencies with previous fingerprints");
        // The recorded seed and template reproduce this fixture; the capability stays «seeded».
        var host=new Legacy.TrainerLogicHost(f.Game,new pk3DS.Core.CTR.GARC.MemGARC(headers).Files,new pk3DS.Core.CTR.GARC.MemGARC(teams).Files);
        host.Restore(Encoding.UTF8.GetString(Blob(f,op.Embedded.Single())));
        var output=host.Run(op.Config["Controls"]!.AsObject().ToDictionary(p=>p.Key,p=>p.Value!.GetValue<int>()),op.Rng!.Seed32);
        check(new[]{1,2}.All(id=>output.Teams[id].SequenceEqual(ModuleChecks.Read(f,"trpoke")[id])),v+" trainers: recorded inputs give the same teams");
        UndoRedo(f,"trpoke",v+" trainers:",check);
        trainers=new GameTrainerService(f.Session);var stale=trainers.Preview(options,[1]);
        File.WriteAllBytes(ModuleChecks.PathFor(f,"trpoke"),teams);count=Count(f);
        reject(()=>trainers.Apply(stale),v+" trainers: a stale proposal fails");
        check(Count(f)==count,v+" trainers: a failed operation records nothing");
    }

    /// <summary>The 3DS Level Up editor creates the seed: its real buttons record it.</summary>
    internal static void RunUi(Action<bool,string> check)
    {
        using var state=new TestState();using var f=Create(GameVersion.USUM);
        var view=new ThreeDS.Progressive.LevelUpView(f.Session);
        view.Measure(new System.Windows.Size(1170,760));view.Arrange(new System.Windows.Rect(0,0,1170,760));view.UpdateLayout();
        Button Find(string text)=>Descendants(view).OfType<Button>().Single(b=>b.Content as string==text);
        void Click(Button button){button.RaiseEvent(new System.Windows.RoutedEventArgs(Button.ClickEvent));UiPump.Idle();}
        Click(Find("Generar vista previa · Randomizar TODOS"));
        check(f.Session.History.Read().Entries.Count==0,"LevelUpUi_PreviewRecordsNothing");
        Click(Find("Aplicar propuesta global"));
        check(Last(f).Operation is {Type:"level-up-moves.randomize",Rng.Seed32:>=0,Reproduction.Potential:"seeded"},"LevelUpUi_AppliedRandomizationRecordsItsSeed");
    }
    private static IEnumerable<System.Windows.DependencyObject> Descendants(System.Windows.DependencyObject root)
    {
        foreach(var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>())
        {yield return child;foreach(var nested in Descendants(child))yield return nested;}
    }
}
