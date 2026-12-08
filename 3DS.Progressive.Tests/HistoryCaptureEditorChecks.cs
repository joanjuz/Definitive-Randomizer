using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using pk3DS.Core;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

/// <summary>Capture of the secondary 3DS editors: machines, tutors, shops, trades, statics, wild, field items and Pickup.</summary>
internal static partial class HistoryCaptureChecks
{
    private static void Editors(Action<bool,string> check,Action<Action,string> reject)
    {
        foreach(var version in new[]{GameVersion.XY,GameVersion.ORAS})
        {
            string v=version.ToString();
            using(var f=new Fixture(version))Marts6(f,v,check,reject);
            using(var f=new Fixture(version))Machines6(f,v,check);
            using(var f=new Fixture(version))Trades6(f,v,check);
            using(var f=new Fixture(version))Statics6(f,v,check);
            using(var f=new Fixture(version))FieldItems6(f,v,check);
            using(var f=new Fixture(version)){ModuleChecks.CreateArchives(f);Encounters(f,v,check);}
            using(var f=new Fixture(version))Pickup(f,v,check);
        }
        using(var f=new Fixture(GameVersion.ORAS))Tutors6(f,"ORAS",check);
        using(var f=new Fixture(GameVersion.ORAS))Compatibility6(f,"ORAS",check);
        foreach(var version in new[]{GameVersion.SM,GameVersion.USUM})
        {
            string v=version.ToString();
            using(var f=new Fixture(version)){ModuleChecks.CreateArchives(f);Encounters(f,v,check);}
            using(var f=new Fixture(version)){ModuleChecks.CreateArchives(f);Statics7(f,v,check);}
            using(var f=new Fixture(version)){ModuleChecks.CreateArchives(f);FieldItems7(f,v,check);}
            using(var f=new Fixture(version))Pickup(f,v,check);
        }
        using(var f=new Fixture(GameVersion.SM))MartsSm(f,"SM",check);
        using(var f=new Fixture(GameVersion.USUM))Machines7(f,"USUM",check);
        using(var f=new Fixture(GameVersion.USUM))Tutors7(f,"USUM",check);
        using(var f=new Fixture(GameVersion.XY))Compatibility(f,"XY",check);
    }

    private static Dictionary<string,string> Hashes(Fixture f,HistoryEntry entry)=>
        entry.Files.ToDictionary(x=>x.Path,x=>ProjectHistory.Hash(File.ReadAllBytes(Path.Combine(f.Root,x.Path))));

    /// <summary>
    /// The common contract of a captured operation: preparing records nothing, applying records one operation with the
    /// previous fingerprints, the journal keeps no seed, and undo, redo and reopening keep identity and files.
    /// </summary>
    private static HistoryOperationRecord Applied(Fixture f,Action<bool,string> check,string label,string type,int? seed,Action apply,(int,int) before)
    {
        check(Count(f)==before,label+" preparing records nothing");
        apply();
        var (entry,op)=Last(f);
        check(Count(f)==(before.Item1+1,before.Item2+1)&&op.Type==type&&op.Rng?.Seed32==seed&&op.Coverage==(type=="map.restore"?"none":"complete")&&op.Reproduction.Verified is null&&
            (seed is null?op.Rng is null:op.Reproduction.Potential=="seeded"),label+" records "+type+" with the seed used");
        check(entry.Files.All(x=>op.Dependencies.Any(d=>d.Sha256==x.BeforeSha256))&&op.Dependencies.All(d=>!Path.IsPathRooted(d.Ref))&&
            !(entry.Kind=="Action"&&entry.Parameters.ContainsKey("Seed")),label+" previous fingerprints without local paths; bulk journal entry without seed");
        if(entry.Files.Count==0)return op;
        var after=Hashes(f,entry);var history=f.Session.History;
        RestorePoints.Undo(history,f.Root,entry.Id);
        check(!history.ReadExtended().Effective().Any(e=>e.Operation.InstanceId==op.InstanceId)&&entry.Files.All(x=>Hashes(f,entry)[x.Path]==x.BeforeSha256),label+" undo restores and reverts");
        RestorePoints.Undo(history,f.Root,history.Read().Entries[^1].Id);
        var reopened=new ProjectHistory(f.Root,f.Session.GameName).ReadExtended();
        check(Hashes(f,entry).SequenceEqual(after)&&reopened.Effective().Single(e=>e.Operation.InstanceId==op.InstanceId).Operation.Rng?.Seed32==seed,label+" redo and reopening keep identity and seed");
        return op;
    }
    private static HistoryOperationRecord Editor(Fixture f,Action<bool,string> check,string label,string type,Func<IProjectEditor> create,Action<Dictionary<string,int>> configure,int[]? scope=null,bool random=true)
    {
        var editor=create();var options=EditorValues.Flatten(editor.RandomOptions);configure(options);
        int[] ids=scope??editor.Entries.Select(e=>e.Id).ToArray();var count=Count(f);
        var proposal=editor.Preview(options,ids);
        return Applied(f,check,label,type,random?proposal.Seed:null,()=>editor.Apply(proposal),count);
    }

    private static void Marts6(Fixture f,string v,Action<bool,string> check,Action<Action,string> reject)
    {
        Mart6Checks.Setup(f);
        var op=Editor(f,check,v+" shops:","shops.randomize",()=>new GameMart6Service(f.Session),o=>{o["Operation"]=0;o["UseChecks"]=0;o["SpecialOnly"]=0;o["KeepX"]=1;});
        check(op.Config["Options"]!["KeepX"]!.GetValue<int>()==1&&op.Config["IncludeMints"]!.GetValue<bool>()==false,v+" shops: effective restrictions");
        var again=Editor(f,check,v+" shops again:","shops.randomize",()=>new GameMart6Service(f.Session),o=>{o["Operation"]=0;o["UseChecks"]=0;o["SpecialOnly"]=0;});
        check(again.InstanceId!=op.InstanceId&&again.ApplicationId!=op.ApplicationId,v+" shops: repetitions have independent identities");
        check(f.Session.History.Read().Entries.Any(e=>e.Parameters.GetValueOrDefault("ActionId")=="marts.randomize"&&e.Parameters["SeedPolicy"]=="NotRandom"||e.Parameters.GetValueOrDefault("ActionId")=="marts.randomize"),v+" shops: journal action as before");
        Editor(f,check,v+" candies:","shops.presets",()=>new GameMart6Service(f.Session),o=>{o["Operation"]=1;o["UseChecks"]=0;},random:false);
        var service=new GameMart6Service(f.Session);var options=EditorValues.Flatten(service.RandomOptions);int[] ids=service.Entries.Select(e=>e.Id).ToArray();
        foreach(string key in new[]{"Randomize","BanCapsule","Candies","EVItems"})options[key]=0;options["UseChecks"]=1;
        var draft=service.ReadAllItems().Select(a=>(int[])a.Clone()).ToArray();draft[0][0]=draft[0][0]==23?24:23;
        var count=Count(f);service.Apply(service.PrepareDraft(draft,options,ids,5));
        check(Count(f)==(count.Entries+1,count.Operations+1)&&Last(f).Operation is {Type:"record.edit",Rng:null}&&Last(f).Operation.Config["ManualBeforeRules"]!["Edits"]!.AsArray().Count==1,v+" shops: a hand edited draft is a manual edit of one slot");
        service=new GameMart6Service(f.Session);options["Randomize"]=1;draft=service.ReadAllItems().Select(a=>(int[])a.Clone()).ToArray();draft[1][0]=draft[1][0]==23?24:23;
        var banned=new HashSet<int>([12,11]);count=Count(f);
        var proposal=service.PrepareDraft(draft,options,ids,-31,fixedPrices:[10],banned:banned);
        op=Applied(f,check,v+" shop draft:","shops.randomize",-31,()=>service.Apply(proposal),count);
        check(op.Config["ManualBeforeRules"]!["Edits"]!.AsArray().Single()!["Shop"]!.GetValue<int>()==2&&op.Config["Banned"]!.AsArray().Select(n=>n!.GetValue<int>()).SequenceEqual([11,12])&&op.Config["FixedPrices"]!.AsArray().Count==1,v+" shop draft: manual rows, exclusions and prices");
        service=new GameMart6Service(f.Session);options=EditorValues.Flatten(service.RandomOptions);options["UseChecks"]=0;
        var stale=service.Preview(options,ids);File.AppendAllText(Path.Combine(f.Game.ExeFS,"code.bin"),"x");count=Count(f);
        reject(()=>service.Apply(stale),v+" shops: a stale proposal fails");
        check(Count(f)==count,v+" shops: a failed operation records nothing");
    }

    private static void Machines6(Fixture f,string v,Action<bool,string> check)
    {
        Machine6Checks.Setup(f);
        var op=Editor(f,check,v+" TM/HM:","machines.randomize",()=>new GameMachine6Service(f.Session),o=>{o["Tms"]=1;o["Field"]=0;},[1]);
        check(op.Config["Options"]!["Field"]!.GetValue<int>()==0&&op.Config["FieldMoves"]!.AsArray().Count>0&&op.Config["Excluded"]!.AsArray().Count==2,v+" TM/HM: restrictions");
        Editor(f,check,v+" TM/HM restriction:","machines.presets",()=>new GameMachine6Service(f.Session),o=>{o["Tms"]=0;o["Hms"]=0;o["HmRestriction"]=1;},[1],random:false);
    }

    private static void Trades6(Fixture f,string v,Action<bool,string> check)
    {
        Trade6Checks.Setup(f);
        Editor(f,check,v+" trades accept any:","trades.accept-any",()=>new GameTrade6Service(f.Session),o=>o["Offers"]=0,[1],random:false);
        var enabled=new GameTrade6Service(f.Session);var count=Count(f);enabled.Apply(enabled.Preview(new Dictionary<string,int>{{"Offers",0}},[1]));
        check(Count(f)==count,v+" trades: enabling again stays out of the history");
        Editor(f,check,v+" trades:","trades.randomize",()=>new GameTrade6Service(f.Session),o=>o["Offers"]=1,[1]);
    }

    private static void Tutors6(Fixture f,string v,Action<bool,string> check)
    {
        Tutor6Checks.Setup(f);
        var op=Editor(f,check,v+" tutors:","tutors.randomize",()=>new GameTutor6Service(f.Session),o=>{o["Moves"]=1;o["Prices"]=1;},[0,1,2]);
        check(op.Config["Scope"]!.AsArray().Count==3&&op.Config["Options"]!["Prices"]!.GetValue<int>()==1&&op.Config["Excluded"]!.AsArray().Count==3,v+" tutors: scope and exclusions");
        Editor(f,check,v+" tutor prices:","tutors.presets",()=>new GameTutor6Service(f.Session),o=>{o["Moves"]=0;o["Prices"]=2;o["Price"]=7;},[0,1],random:false);
    }

    private static void Compatibility6(Fixture f,string v,Action<bool,string> check)
    {
        Tutor6CompatibilityChecks.Setup(f);
        var service=new GameTutor6CompatibilityService(f.Session);var count=Count(f);var preview=service.Preview(true,true);
        var op=Applied(f,check,v+" tutor compatibility:","tutors.compatibility",null,()=>service.Apply(preview),count);
        check(op.Config["Sanity"]!.GetValue<bool>()&&op.Reproduction.Potential=="exact"&&op.Dependencies.Length>=4,v+" tutor compatibility: options and everything it read");
    }

    private static void Compatibility(Fixture f,string v,Action<bool,string> check)
    {
        ModuleChecks.CreateArchives(f);Machine6Checks.Setup(f);
        var personal=new pk3DS.Core.CTR.GARC.MemGARC(File.ReadAllBytes(f.PersonalPath)).Files;
        foreach(var record in personal.Take(personal.Length-1))record.AsSpan(0x28,16).Clear();
        GarcTransaction.RebuildPersonalMaster(personal);File.WriteAllBytes(f.PersonalPath,GarcTransaction.Build(File.ReadAllBytes(f.PersonalPath),f.Game.GetGARCReference("personal"),personal));
        byte[] learned=new byte[8];BitConverter.GetBytes((ushort)3).CopyTo(learned,0);BitConverter.GetBytes((ushort)1).CopyTo(learned,2);learned.AsSpan(4).Fill(0xFF);
        var sets=ModuleChecks.Read(f,"levelup");sets[1]=learned;f.WriteGarc(ModuleChecks.PathFor(f,"levelup"),sets,f.Game.GetGARCReference("levelup"));
        var service=new GameTmCompatibilityService(f.Session);var count=Count(f);var preview=service.Preview(true,false);
        var op=Applied(f,check,v+" TM compatibility:","machines.compatibility",null,()=>service.Apply(preview),count);
        check(op.Config["Sanity"]!.GetValue<bool>()&&!op.Config["FollowEvolutions"]!.GetValue<bool>()&&op.Dependencies.Length>=4&&op.Reproduction.Potential=="exact",v+" TM compatibility: options and everything it read");
    }

    private static void Tutors7(Fixture f,string v,Action<bool,string> check)
    {
        SetupMachines7(f,tutors:true);
        var service=new GameMachineTutorService(f.Session);var count=Count(f);
        service.RandomizeTutorMoves(-21);var preview=service.PreviewTutorEdits();
        var op=Applied(f,check,v+" tutors:","tutors.randomize",-21,()=>service.ApplyTutorEdits(preview),count);
        check(op.Config["Seeds"]!.AsArray().Count==1&&op.Config["Excluded"]!.AsArray().Count==4&&op.Config["ManualAfter"]!["Edits"]!.AsArray().Count==0,v+" tutors: seed and exclusions");
        var sets=ModuleChecks.Read(f,"levelup");var learned=new byte[8];BitConverter.GetBytes((ushort)new GameMachineTutorService(f.Session).Tutors[0].MoveId).CopyTo(learned,0);BitConverter.GetBytes((ushort)1).CopyTo(learned,2);learned.AsSpan(4).Fill(0xFF);
        sets[1]=learned;f.WriteGarc(ModuleChecks.PathFor(f,"levelup"),sets,f.Game.GetGARCReference("levelup"));
        var personal=new pk3DS.Core.CTR.GARC.MemGARC(File.ReadAllBytes(f.PersonalPath)).Files;
        foreach(var record in personal.Take(personal.Length-1))record.AsSpan(0x38,14).Clear();
        GarcTransaction.RebuildPersonalMaster(personal);File.WriteAllBytes(f.PersonalPath,GarcTransaction.Build(File.ReadAllBytes(f.PersonalPath),f.Game.GetGARCReference("personal"),personal));
        var compatibility=new GameTutorCompatibilityService(f.Session);count=Count(f);var proposal=compatibility.Preview(true,false);
        Applied(f,check,v+" tutor compatibility:","tutors.compatibility",null,()=>compatibility.Apply(proposal),count);
    }

    private static void Statics6(Fixture f,string v,Action<bool,string> check)
    {
        SetupStatics6(f);
        var op=Editor(f,check,v+" statics:","statics.randomize",()=>new GameStaticEncounter6Service(f.Session),o=>{o["Species"]=0;o["Forms"]=0;o["ScaleLevels"]=1;o["LevelFlat"]=5;});
        check(op.Config["Options"]!["LevelFlat"]!.GetValue<int>()==5&&op.Config["Profiles"]!.AsObject().Count>=3,v+" statics: effective options of every profile");
    }

    private static void FieldItems6(Fixture f,string v,Action<bool,string> check)
    {
        SetupFieldItems6(f);
        var op=Editor(f,check,v+" field items:","field-items.randomize",()=>new GameFieldItems6Service(f.Session),_=>{});
        check(op.Embedded.Length==1&&op.Config["TemplateSha256"]!.GetValue<string>()==op.Embedded[0]&&Encoding.UTF8.GetString(Blob(f,op.Embedded[0])).Length>2&&op.Config["Options"]!.AsObject().Count>0,v+" field items: effective template embedded");
    }

    private static void FieldItems7(Fixture f,string v,Action<bool,string> check)
    {
        // Distinct items, so any shuffle changes something and the checks do not depend on the seed drawn.
        var items=new GameFieldItemsService(f.Session);int[] all=items.Entries.Select(e=>e.Id).ToArray();
        for(int i=0;i<all.Length&&i<12;i++){var values=EditorValues.Flatten(items.Read(all[i]));values["Item"]=17+i;items.Save(all[i],values);}
        // A seed that changes something, so the number of checks does not depend on the one drawn.
        var chosen=new GameFieldItemsService(f.Session);var settings=EditorValues.Flatten(chosen.RandomOptions);settings["ExcludeKey"]=1;
        int[] scope=chosen.Entries.Select(e=>e.Id).ToArray();var before=Count(f);
        var proposal=Enumerable.Range(1,64).Select(seed=>chosen.Preview(settings,scope,seed)).First(p=>p.Changes.Count>0);
        var op=Applied(f,check,v+" field items:","field-items.randomize",proposal.Seed,()=>chosen.Apply(proposal),before);
        check(op.Config["Options"]!["ExcludeKey"]!.GetValue<int>()==1&&op.Config["Options"]!["IncludeEI"] is not null&&op.Config["IncludeMints"] is not null&&op.Embedded.Length==1,v+" field items: complete configuration and template");
    }

    private static void Encounters(Fixture f,string v,Action<bool,string> check)
    {
        bool gen7=f.Game.Generation==7;
        // The same seed through the editor gives the same bytes: capturing does not move the draws.
        var service=new GameEncounterService(f.Session);var options=EditorValues.Flatten(service.RandomOptions);options["LevelScale"]=130;options["ModifyLevel"]=1;
        int[] ids=service.Entries.Select(e=>e.Id).ToArray();var count=Count(f);
        var proposal=service.Preview(options,ids);
        check(service.Preview(options,ids,proposal.Seed).Files.Zip(proposal.Files).All(p=>p.First.Proposed().SequenceEqual(p.Second.Proposed())),v+" wild: the recorded seed gives the same result");
        options["LevelScale"]=200; // Later interface changes never reach the prepared proposal.
        var op=Applied(f,check,v+" wild:","encounters.randomize",proposal.Seed,()=>service.Apply(proposal),count);
        check(op.Config["Options"]!["LevelScale"]!.GetValue<int>()==130&&op.Config["Options"]!.AsObject().Any(p=>p.Key.StartsWith("BST.",StringComparison.Ordinal)),v+" wild: frozen options with BST ranges");
        if(!gen7){check(op.Embedded.Length==0,v+" wild: no Wild template in Gen6");return;}
        var template=JsonNode.Parse(Blob(f,op.Embedded.Single()))!.AsObject();
        check(template["advancedLevelMultiplier"]!.GetValue<int>()==130&&template["progressiveBST"]!["ranges"]!.AsArray().Count>0,v+" wild: the effective Wild template travels with the operation");
    }

    private static void Statics7(Fixture f,string v,Action<bool,string> check)
    {
        var op=Editor(f,check,v+" statics:","statics.randomize",()=>new GameStaticEncounterService(f.Session),o=>{o["Species"]=0;o["ScaleLevels"]=1;o["LevelFlat"]=3;});
        check(op.Config["Options"]!["LevelFlat"]!.GetValue<int>()==3&&op.Dependencies.Length>=3,v+" statics: options and read tables");
        var baseline=new GameStaticEncounterService(f.Session);var count=Count(f);var gifts=baseline.PreviewGiftBstBaseline();
        Applied(f,check,v+" gift baseline:","statics.gift-baseline",null,()=>baseline.Apply(gifts),count);
        if(!f.Game.USUM)return;
        f.Game.InitializePersonal();f.Game.InitializeLearnset();
        var statics=new GameStaticEncounterService(f.Session);var rules=statics.TotemRules().ToArray();foreach(var r in rules)r.Use=false;
        var first=rules.First(r=>r.Id==4);first.Use=true;first.MinBST=1;first.MaxBST=1530;count=Count(f);
        var totem=statics.PreviewTotemRules(rules,true,4321);
        check(statics.PreviewTotemRules(rules,true,4321).Files[0].Proposed().SequenceEqual(totem.Files[0].Proposed()),v+" Totem BST: a seed given by the caller decides the result");
        first.MaxBST=500;
        op=Applied(f,check,v+" Totem BST:","statics.totem-bst",4321,()=>statics.Apply(totem),count);
        check(op.Config["Rules"]!.AsArray().Single()!["MaxBST"]!.GetValue<int>()==1530,v+" Totem BST: rules frozen at preview");
        statics=new GameStaticEncounterService(f.Session);first.LevelCap=33;count=Count(f);var caps=statics.PreviewTotemRules(rules,false);
        Applied(f,check,v+" Totem caps:","statics.totem-level-caps",null,()=>statics.Apply(caps),count);
    }

    private static void Pickup(Fixture f,string v,Action<bool,string> check)
    {
        SetupPickup(f);
        var service=new GamePickupService(f.Session);var count=Count(f);
        var rows=service.Randomize(service.Read(),-8);var proposal=service.Preview(rows);
        var op=Applied(f,check,v+" Pickup:","pickup.randomize",-8,()=>service.Apply(proposal),count);
        check(op.Preconditions.Length>=0&&op.Config["Rows"]!.GetValue<int>()==rows.Count&&op.Config["Rates"]!.AsArray().Count==rows.Count&&op.Config["ManualItems"]!.AsArray().Count==0,v+" Pickup: effective table configuration");
        service=new GamePickupService(f.Session);rows=service.Randomize(service.Read(),99);rows[0].Item=rows[0].Item==1?2:1;service.Apply(service.Preview(rows));
        check(Last(f).Operation.Config["ManualItems"]!.AsArray().Count==1,v+" Pickup: hand changes over the randomization are stated");
        service=new GamePickupService(f.Session);_=service.Randomize(service.Read(),5);service.DiscardRandomization();
        rows=service.Read();rows[0].Item=rows[0].Item==3?4:3;count=Count(f);service.Apply(service.Preview(rows));
        check(Count(f)==(count.Entries+1,count.Operations+1)&&Last(f).Operation is {Type:"record.edit",Rng:null}&&Last(f).Operation.Config["Edits"]!.AsArray().Count==1,v+" Pickup: a discarded randomization is never captured, only the hand edit");
    }

    private static void MartsSm(Fixture f,string v,Action<bool,string> check)
    {
        string[] names=SetupMartsSm(f);
        var editor=new GameMartService(f.Session);var count=Count(f);
        var pool=Enumerable.Range(1,Math.Min(30,names.Length-1)).ToArray();
        editor.RandomizeShops(false,false,true,-12,pool);editor.BanAbilityCapsule(77,pool);
        var preview=editor.Prepare();
        var op=Applied(f,check,v+" shops:","shops.randomize",-12,()=>editor.Apply(preview),count);
        var steps=op.Config["Steps"]!.AsArray();
        check(steps.Count==2&&steps[0]!["Seed"]!.GetValue<int>()==-12&&steps[1]!["Seed"]!.GetValue<int>()==77&&steps[0]!["CustomPool"]!.AsArray().Count==pool.Length&&steps[0]!["ProtectX"]!.GetValue<bool>(),v+" shops: every preset step with its seed and restrictions");
        editor=new GameMartService(f.Session);editor.FreeMegaStoneBP();var free=editor.Prepare();count=Count(f);
        Applied(f,check,v+" shop presets:","shops.presets",null,()=>editor.Apply(free),count);
        editor=new GameMartService(f.Session);editor.RegularShops[0].Rows[0].ItemId=editor.RegularShops[0].Rows[0].ItemId==1?2:1;count=Count(f);editor.Apply(editor.Prepare());
        check(Count(f)==(count.Entries+1,count.Operations+1)&&Last(f).Operation.Type=="record.edit",v+" shops: slot edits alone are a manual edit");
    }

    private static void Machines7(Fixture f,string v,Action<bool,string> check)
    {
        SetupMachines7(f,tutors:false);
        var service=new GameMachineTutorService(f.Session);var count=Count(f);
        service.RandomizeMachines(-3);service.RandomizeMachines(606);service.Machines[0].MoveId=service.Machines[0].MoveId==1?2:1;
        var op=Applied(f,check,v+" TMs:","machines.randomize",606,()=>service.SaveMachines(),count);
        check(op.Config["Seeds"]!.AsArray().Select(n=>n!.GetValue<int>()).SequenceEqual([-3,606])&&op.Config["ManualAfter"]!["Edits"]!.AsArray().Count==1&&!op.Config["SynchronizeDescriptions"]!.GetValue<bool>(),v+" TMs: seeds, manual rows and options");
        service=new GameMachineTutorService(f.Session);count=Count(f);service.Machines[1].MoveId=service.Machines[1].MoveId==1?2:1;service.SaveMachines();
        check(Count(f)==(count.Entries+1,count.Operations+1)&&Last(f).Operation is {Type:"record.edit",Rng:null}&&Last(f).Operation.Config["Classification"]!.GetValue<string>()=="after-random",v+" TMs: a manual save over a randomized table is contextual");
    }
    // Synthetic tables of the secondary editors, shared with their dr-seed-1 checks.
    internal static void SetupMachines7(Fixture f,bool tutors)
    {
        ModuleChecks.CreateArchives(f);
        byte[] code=new byte[0x402000];byte[] signature=[0x03,0x40,0x03,0x41,0x03,0x42,0x03,0x43,0x03];signature.CopyTo(code,0x400000);
        int offset=0x400000+signature.Length+0x22;for(int i=0;i<100;i++)BitConverter.GetBytes((ushort)(i+1)).CopyTo(code,offset+i*2);
        if(tutors)
        {
            // Synthetic native tutor lookup, the same shape as the tutor patch checks.
            foreach(var (at,word) in new[]{(0x128,0xE59F2070u),(0x12C,0xE92D4070u),(0x158,0xE3500043u),(0x180,0xE3A00029u),(0x18C,0xE354002Bu),(0x1A0,0x00100800u)})BitConverter.GetBytes(word).CopyTo(code,at);
            for(int i=0;i<67;i++)BitConverter.GetBytes((ushort)(i+1)).CopyTo(code,0x800+i*2);
        }
        File.WriteAllBytes(Path.Combine(f.Game.ExeFS,"code.bin"),code);
        File.WriteAllBytes(Path.Combine(f.Game.RomFS,"Shop.cro"),StablePolishChecks.UsumShop67());SyntheticCrr.Credit(f.Game.RomFS);
    }
    internal static void SetupStatics6(Fixture f)
    {
        bool oras=f.Game.ORAS;
        int stat=oras?0xF1B20:0xEE46C,gift=oras?0xF906C:0xF805C,size=oras?36:24,staticCount=oras?59:13,giftCount=oras?37:19;
        byte[] field=Enumerable.Repeat((byte)0xA5,gift+giftCount*size+64).ToArray();"CRO0"u8.CopyTo(field.AsSpan(0x80));SyntheticCrr.Regions(field,0x180);
        for(int i=0;i<staticCount;i++){int at=stat+i*12;BitConverter.GetBytes((ushort)1).CopyTo(field,at);field[at+2]=0;field[at+3]=15;field[at+4]=field[at+5]=255;field[at+6]=0x83;field[at+7]=0xA3;}
        for(int i=0;i<giftCount;i++)
        {
            int at=gift+i*size;BitConverter.GetBytes((ushort)1).CopyTo(field,at);field[at+4]=0;field[at+5]=5;field[at+6]=0xA2;field[at+7]=field[at+8]=255;BitConverter.GetBytes(-1).CopyTo(field,at+12);field[at+16]=0;
            if(oras){field[at+18]=field[at+19]=0;field[at+20]=field[at+21]=0;}
            for(int n=0;n<6;n++)field[at+(oras?22:17)+n]=255;
        }
        File.WriteAllBytes(Path.Combine(f.Game.RomFS,"DllField.cro"),field);
        byte[] selector=Enumerable.Repeat((byte)0x5A,0x1000).ToArray();"CRO0"u8.CopyTo(selector.AsSpan(0x80));SyntheticCrr.Regions(selector,0x200);
        for(int i=0;i<(oras?12:6);i++)BitConverter.GetBytes((ushort)1).CopyTo(selector,(oras?0x200:0x210)+i*0x54);
        File.WriteAllBytes(Path.Combine(f.Game.RomFS,"DllPoke3Select.cro"),selector);SyntheticCrr.Credit(f.Game.RomFS);
    }
    internal static void SetupFieldItems6(Fixture f)
    {
        ModuleChecks.CreateArchives(f);bool oras=f.Game.ORAS;
        int visible=oras?39:17,start=oras?0xB64:0xB04;
        var files=Enumerable.Range(0,60).Select(_=>new byte[]{0xAA,0xBB}).ToArray();
        files[visible]=FieldItems6Checks.Script((start,155),(start+12,156),(start+24,328),(0x16A4,155));
        if(oras)files[57]=FieldItems6Checks.Script((2746,656),(2778,657));else files[26]=FieldItems6Checks.Script((0xB18,157),(0xB24,158));
        string path=Path.Combine(f.Game.RomFS,oras?"a/0/2/9":"a/0/3/1");Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var reference=f.Game.GetGARCReference("personal");f.WriteGarc(path,files,reference.GetRelativeGARC((oras?29:31)-reference.FileNumber,"scripts"));
        byte[] code=new byte[5000];GameFieldItems6Service.HiddenSignature.CopyTo(code,100);int hidden=100+GameFieldItems6Service.HiddenSignature.Length;
        BitConverter.GetBytes((ushort)157).CopyTo(code,hidden+2);BitConverter.GetBytes((ushort)158).CopyTo(code,hidden+16);
        Directory.CreateDirectory(f.Game.ExeFS);if(oras)File.WriteAllBytes(Path.Combine(f.Game.ExeFS,".code.bin"),code);
    }
    internal static void SetupPickup(Fixture f)
    {
        if(f.Game.Generation==7)
        {
            byte[] table=new byte[4+24+3];BitConverter.GetBytes(3).CopyTo(table,0);BitConverter.GetBytes((ushort)17).CopyTo(table,4);BitConverter.GetBytes((ushort)18).CopyTo(table,16);
            table.AsSpan(6,10).Fill(25);table.AsSpan(18,10).Fill(75);
            f.WriteGarc(Path.Combine(f.Game.RomFS,f.Game.GetGARCFileName("pickup")),[table,[9,4,7]],f.Game.GetGARCReference("pickup"));
        }
        else
        {
            byte[] code=Enumerable.Repeat((byte)0xA5,0x401000).ToArray();GamePickupService.Signature.CopyTo(code,0x400080+58);
            for(int i=0;i<29;i++)BitConverter.GetBytes((ushort)(i+1)).CopyTo(code,0x400080+i*2);
            File.WriteAllBytes(Path.Combine(f.Game.ExeFS,"code.bin"),code);
        }
    }
    internal static string[] SetupMartsSm(Fixture f)
    {
        ModuleChecks.CreateArchives(f);
        string[] names=f.Game.GetText(TextName.ItemNames);
        File.WriteAllBytes(Path.Combine(f.Game.RomFS,"Shop.cro"),MartSmChecks.SyntheticShop());SyntheticCrr.Credit(f.Game.RomFS);
        f.WriteGarc(Path.Combine(f.Game.RomFS,f.Game.GetGARCFileName("item")),Enumerable.Range(0,1000).Select(_=>{var item=new pk3DS.Core.Structures.Item(new byte[0x30]);item.BuyPrice=500;return item.Write();}).ToArray(),f.Game.GetGARCReference("item"));
        return names;
    }
}
