using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

/// <summary>
/// Profile V2 executors of the secondary editors (P1.4-C4). The reference is the editor: it applies an operation on project A, a profile
/// is made from that history, the runner applies it on an identical, untouched project B, and the profile rebuilt from B runs again on C.
/// Synthetic tables; no ROM, not in game. Equal bytes here do not attest the exact reproduction of a real ROM.
/// </summary>
internal static class ProfileSecondaryChecks
{
    private static readonly DateTime Now=new(2026,12,8,12,0,0,DateTimeKind.Utc);

    internal static Guid Id(int n)=>new(n,0x0C4C,0x4C04,[0x80,0x44,0,0,0,0,0,7]);
    internal static RngContext Seed(int n)=>SeedIntegrationChecks.Op(Id(n));
    internal static int[] All(IProjectEditor e)=>e.Entries.Select(x=>x.Id).ToArray();
    internal static Dictionary<string,int> Options(IProjectEditor editor,params (string Key,int Value)[] values)
    {
        var options=EditorValues.Flatten(editor.RandomOptions);foreach(var (k,v) in values)options[k]=v;return options;
    }

    private sealed record Case(string Type,string Label,GameVersion[] Games,Action<Fixture> Setup,Action<GameProjectSession> Apply);

    internal static void Learn(Fixture f,int species,params int[] moves)
    {
        byte[] set=new byte[moves.Length*4+4];
        for(int i=0;i<moves.Length;i++){BitConverter.GetBytes((ushort)moves[i]).CopyTo(set,i*4);BitConverter.GetBytes((ushort)1).CopyTo(set,i*4+2);}
        set.AsSpan(moves.Length*4).Fill(0xFF);
        var sets=ModuleChecks.Read(f,"levelup").Select(r=>(byte[])r.Clone()).ToArray();sets[species]=set;
        f.WriteGarc(ModuleChecks.PathFor(f,"levelup"),sets,f.Game.GetGARCReference("levelup"));
    }
    internal static void ClearFlags(Fixture f,int offset,int length)
    {
        var personal=new pk3DS.Core.CTR.GARC.MemGARC(File.ReadAllBytes(f.PersonalPath)).Files;
        foreach(var record in personal.Take(personal.Length-1))record.AsSpan(offset,length).Clear();
        GarcTransaction.RebuildPersonalMaster(personal);
        File.WriteAllBytes(f.PersonalPath,GarcTransaction.Build(File.ReadAllBytes(f.PersonalPath),f.Game.GetGARCReference("personal"),personal));
    }
    internal static void FieldItems7Setup(Fixture f)
    {
        ModuleChecks.CreateArchives(f);
        // Distinct items, so any shuffle changes something.
        var items=new GameFieldItemsService(f.Session);int[] all=All(items);
        for(int i=0;i<all.Length&&i<12;i++){var values=EditorValues.Flatten(items.Read(all[i]));values["Item"]=17+i;items.Save(all[i],values);}
    }
    /// <summary>Gifts beyond the three starters, which the baseline rewrites.</summary>
    private static void Gifts(Fixture f)
    {
        ModuleChecks.CreateArchives(f);
        var files=ModuleChecks.Read(f,"encounterstatic").Select(r=>(byte[])r.Clone()).ToArray();
        int size=pk3DS.Core.Structures.EncounterGift7.SIZE;var gifts=new byte[size*5];
        for(int i=0;i<5;i++)files[0].AsSpan(0,size).CopyTo(gifts.AsSpan(i*size));
        files[0]=gifts;f.WriteGarc(ModuleChecks.PathFor(f,"encounterstatic"),files,f.Game.GetGARCReference("encounterstatic"));
    }
    internal static void UsumShopSetup(Fixture f)
    {
        HistoryCaptureChecks.SetupMartsSm(f);
        File.WriteAllBytes(Path.Combine(f.Game.RomFS,"Shop.cro"),StablePolishChecks.UsumShop67());SyntheticCrr.Credit(f.Game.RomFS);
    }

    private static readonly GameVersion[] Gen6=[GameVersion.XY,GameVersion.ORAS];
    internal static readonly int[] Pool=Enumerable.Range(1,30).ToArray();

    internal static IEnumerable<RealCase> Real()=>Cases().Select(c=>new RealCase("C4",c.Type,c.Label,c.Games,c.Apply));
    private static IEnumerable<Case> Cases()
    {
        Action<Fixture> machines6=f=>{ModuleChecks.CreateArchives(f);Machine6Checks.Setup(f);};
        yield return new("machines.randomize","TM/HM",Gen6,machines6,s=>{var e=new GameMachine6Service(s);e.Apply(e.Preview(Options(e,("Tms",1)),[1],Seed(1)));});
        yield return new("machines.presets","HM restriction",Gen6,machines6,s=>{var e=new GameMachine6Service(s);e.Apply(e.Preview(Options(e,("Tms",0),("Hms",0),("HmRestriction",1)),[1]));});
        yield return new("machines.compatibility","TM compatibility",Gen6,f=>{machines6(f);ClearFlags(f,0x28,16);Learn(f,1,3);},
            s=>{var e=new GameTmCompatibilityService(s);e.Apply(e.Preview(true,false));});
        yield return new("tutors.randomize","tutors",[GameVersion.ORAS],f=>{ModuleChecks.CreateArchives(f);Tutor6Checks.Setup(f);},
            s=>{var e=new GameTutor6Service(s);e.Apply(e.Preview(Options(e,("Moves",1),("Prices",1)),[2,0,1],Seed(2)));});
        yield return new("tutors.presets","tutor prices",[GameVersion.ORAS],f=>{ModuleChecks.CreateArchives(f);Tutor6Checks.Setup(f);},
            s=>{var e=new GameTutor6Service(s);e.Apply(e.Preview(Options(e,("Moves",0),("Prices",2),("Price",7)),[0,1]));});
        yield return new("tutors.compatibility","tutor compatibility",[GameVersion.ORAS],f=>{ModuleChecks.CreateArchives(f);Tutor6CompatibilityChecks.Setup(f);},
            s=>{var e=new GameTutor6CompatibilityService(s);e.Apply(e.Preview(true,true));});

        Action<Fixture> marts6=f=>{ModuleChecks.CreateArchives(f);Mart6Checks.Setup(f);};
        yield return new("shops.randomize","shops",Gen6,marts6,s=>{var e=new GameMart6Service(s);e.Apply(e.Preview(Options(e,("Operation",0),("UseChecks",0),("SpecialOnly",0),("KeepX",1)),All(e),Seed(3)));});
        yield return new("shops.presets","candies",Gen6,marts6,s=>{var e=new GameMart6Service(s);e.Apply(e.Preview(Options(e,("Operation",1),("UseChecks",0)),All(e)));});
        yield return new("shops.randomize","shop draft",Gen6,marts6,s=>
        {
            var e=new GameMart6Service(s);var options=Options(e,("UseChecks",1),("Randomize",1));
            var draft=e.ReadAllItems().Select(a=>(int[])a.Clone()).ToArray();draft[1][0]=draft[1][0]==23?24:23;
            e.Apply(e.PrepareDraft(draft,options,All(e),Seed(4),fixedPrices:[10],banned:new HashSet<int>([11,12])));
        });
        yield return new("shops.presets","shop draft preset",Gen6,marts6,s=>
        {
            var e=new GameMart6Service(s);var options=Options(e,("UseChecks",1),("Candies",1));
            // The synthetic table has fixed slots: the candy is put by hand, so the preset only sets its price.
            var draft=e.ReadAllItems().Select(a=>(int[])a.Clone()).ToArray();for(int i=0;i<(s.GameConfiguration.ORAS?10:9);i++)draft[i][0]=50;
            e.Apply(e.PrepareDraft(draft,options,All(e),0));
        });
        yield return new("trades.randomize","trades",Gen6,f=>{ModuleChecks.CreateArchives(f);Trade6Checks.Setup(f);},
            s=>{var e=new GameTrade6Service(s);e.Apply(e.Preview(Options(e,("Offers",1)),[1],Seed(5)));});
        yield return new("statics.randomize","statics",Gen6,f=>{ModuleChecks.CreateArchives(f);HistoryCaptureChecks.SetupStatics6(f);},
            s=>{var e=new GameStaticEncounter6Service(s);e.Apply(e.Preview(Options(e,("Species",0),("Forms",0),("ScaleLevels",1),("LevelFlat",5)),All(e),Seed(6)));});
        yield return new("field-items.randomize","field items",Gen6,HistoryCaptureChecks.SetupFieldItems6,
            s=>{var e=new GameFieldItems6Service(s);var o=Options(e,("RandomPool",1));e.Apply(e.Preview(o,All(e),Seed(7)));});

        yield return new("pickup.randomize","pickup",[GameVersion.XY,GameVersion.ORAS,GameVersion.SM,GameVersion.USUM],f=>{ModuleChecks.CreateArchives(f);HistoryCaptureChecks.SetupPickup(f);},
            s=>{var e=new GamePickupService(s);var rows=e.Randomize(e.Read(),Seed(8));e.Apply(e.Preview(rows));});
        yield return new("pickup.randomize","pickup with a hand item",[GameVersion.XY,GameVersion.USUM],f=>{ModuleChecks.CreateArchives(f);HistoryCaptureChecks.SetupPickup(f);},
            s=>{var e=new GamePickupService(s);var rows=e.Randomize(e.Read(),-9);rows[0].Item=rows[0].Item==1?2:1;e.Apply(e.Preview(rows));});

        foreach(var (game,setup) in new[]{(GameVersion.XY,(Action<Fixture>)ProfileManualChecks.TypeChart6),(GameVersion.USUM,ProfileManualChecks.TypeChart7)})
            // The synthetic charts have a single value, which leaves nothing to deal: some match-ups get another one first.
            yield return new("type-chart.randomize","random type chart",[game],f=>
            {
                setup(f);bool six=f.Game.Generation==6;string path=six?Path.Combine(f.Game.RomFS,"DllBattle.cro"):Path.Combine(f.Game.ExeFS,"code.bin");byte[] raw=File.ReadAllBytes(path);
                int at=six?0xD12A8:raw.AsSpan().IndexOf(Enumerable.Repeat((byte)4,324).ToArray());for(int i=0;i<324;i+=5)raw[at+i]=8;File.WriteAllBytes(path,six?CroIntegrity.Rebuild(raw):raw);
            },s=>
            {
                var e=new GameTypeChartService(s);var made=e.Preview(e.Randomize(pk3DS.Core.NDS.NdsTypeChartMode.Random,false,Seed(12)),repairCro:true);e.Apply(made.File,made.Changes);
            });
        Action<Fixture> archives=ModuleChecks.CreateArchives;
        yield return new("statics.randomize","statics",[GameVersion.SM,GameVersion.USUM],archives,
            s=>{var e=new GameStaticEncounterService(s);e.Apply(e.PreviewRecords(Options(e,("Species",0),("ScaleLevels",1),("LevelFlat",3)),All(e),Seed(9)));});
        yield return new("statics.gift-baseline","gift baseline",[GameVersion.SM,GameVersion.USUM],Gifts,
            s=>{var e=new GameStaticEncounterService(s);e.Apply(e.PreviewGiftBstBaseline());});
        yield return new("statics.totem-bst","Totem BST",[GameVersion.USUM],archives,s=>
        {
            var e=new GameStaticEncounterService(s);var rules=e.TotemRules().ToArray();foreach(var r in rules)r.Use=false;
            var first=rules.First(r=>r.Id==4);first.Use=true;first.MinBST=1;first.MaxBST=1530;e.Apply(e.PreviewTotemRules(rules,true,Seed(10)));
        });
        yield return new("statics.totem-level-caps","Totem caps",[GameVersion.USUM],archives,s=>
        {
            var e=new GameStaticEncounterService(s);var rules=e.TotemRules().ToArray();foreach(var r in rules)r.Use=false;
            var first=rules.First(r=>r.Id==4);first.Use=true;first.LevelCap=33;e.Apply(e.PreviewTotemRules(rules,false));
        });
        yield return new("field-items.randomize","field items",[GameVersion.SM,GameVersion.USUM],FieldItems7Setup,s=>
        {
            var e=new GameFieldItemsService(s);var o=Options(e,("ExcludeKey",1));
            var proposal=Enumerable.Range(11,64).Select(n=>e.Preview(o,All(e),Seed(n))).First(p=>p.Changes.Count>0);e.Apply(proposal);
        });
        yield return new("machines.randomize","TM draft with two draws",[GameVersion.USUM],f=>HistoryCaptureChecks.SetupMachines7(f,false),s=>
        {
            var e=new GameMachineTutorService(s);e.Machines[5].MoveId=165;e.RandomizeMachines(Seed(12));
            e.Machines[1].MoveId=e.Machines[1].MoveId==1?2:1;e.RandomizeMachines(Seed(13));
            e.Machines[0].MoveId=e.Machines[0].MoveId==1?2:1;e.SaveMachines();
        });
        yield return new("machines.randomize","TM draft with legacy seeds",[GameVersion.USUM],f=>HistoryCaptureChecks.SetupMachines7(f,false),
            s=>{var e=new GameMachineTutorService(s);e.RandomizeMachines(-3);e.RandomizeMachines(606);e.SaveMachines();});
        yield return new("machines.compatibility","TM compatibility",[GameVersion.USUM],f=>{HistoryCaptureChecks.SetupMachines7(f,false);ClearFlags(f,0x28,16);Learn(f,1,3);},
            s=>{var e=new GameTmCompatibilityService(s);e.Apply(e.Preview(true,false));});
        yield return new("tutors.randomize","tutor draft",[GameVersion.USUM],f=>HistoryCaptureChecks.SetupMachines7(f,true),s=>
        {
            var e=new GameMachineTutorService(s);e.RandomizeTutorMoves(Seed(14));e.RandomizeTutorMoves(-21);e.Tutors[3].Price=77;
            e.ApplyTutorEdits(e.PreviewTutorEdits());
        });
        yield return new("tutors.compatibility","tutor compatibility",[GameVersion.USUM],f=>{HistoryCaptureChecks.SetupMachines7(f,true);ClearFlags(f,0x38,14);Learn(f,1,1);},
            s=>{var e=new GameTutorCompatibilityService(s);e.Apply(e.Preview(true,false));});

        Action<Fixture> shopsSm=f=>HistoryCaptureChecks.SetupMartsSm(f);
        foreach(var (version,setup) in new[]{(GameVersion.SM,shopsSm),(GameVersion.USUM,(Action<Fixture>)UsumShopSetup)})
        {
            yield return new("shops.randomize","shop steps",[version],setup,s=>
            {
                var e=new GameMartService(s);e.RandomizeShops(false,false,true,-12,Pool);e.RegularShops[0].Rows[0].ItemId=e.RegularShops[0].Rows[0].ItemId==31?32:31;
                e.BanAbilityCapsule(77,Pool);e.RandomizeShops(true,seed:5,customPool:Pool);e.FreeMegaStoneBP();e.BpShops[0].Rows[0].Price=3;e.Apply(e.Prepare());
            });
            yield return new("shops.randomize","shop recipe streams",[version],setup,s=>
            {
                var e=new GameMartService(s);
                e.Apply(NativeGen7MartBridge.Prepare(e,new Gen7MartState(RandomRegular:true,RandomBP:true,FreeMega:true),Seed(15)));
            });
            yield return new("shops.presets","shop presets",[version],setup,s=>{var e=new GameMartService(s);e.FreeMegaStoneBP();e.Apply(e.Prepare());});
        }
        yield return new("shops.randomize","shop slots added and removed",[GameVersion.USUM],UsumShopSetup,s=>
        {
            var e=new GameMartService(s);e.RandomizeShops(false,false,true,41,Pool);
            var rows=e.RegularShops[1].Rows;GameMartService.TryRemoveRegularSlot(e.RegularShops[1],rows[0]);
            e.RegularShops[2].Rows.Add(new MartSlotRow(e.RegularShops[2].Rows.Count+1,7));e.Apply(e.Prepare());
        });
    }

    /// <summary>
    /// A project. <paramref name="hidden"/>: its ExeFS code is stored as «.code.bin» only, as an extraction leaves it (never both names).
    /// </summary>
    internal static Fixture Project(GameVersion version,Action<Fixture> setup,bool hidden=false)
    {
        var f=HistoryCaptureChecks.Create(version);GlobalApplicationChecks.PrepareOpenable(f);setup(f);
        if(f.Game.Generation==6)Openable6(f);
        // The editor is recognized by its file count: a table a fixture adds replaces one of the padding files.
        int desired=f.Game.XY?271:f.Game.ORAS?299:f.Game.SM?311:333;
        int extra=Directory.EnumerateFiles(Path.Combine(f.Game.RomFS,"a"),"*",SearchOption.AllDirectories).Count(path=>Path.GetFileName(path).Length==1)-desired;
        if(extra>0)foreach(string folder in Directory.GetDirectories(Path.Combine(f.Game.RomFS,"a","padding")).Take(extra).ToArray())Directory.Delete(folder,true);
        if(hidden)File.Move(Path.Combine(f.Game.ExeFS,"code.bin"),Path.Combine(f.Game.ExeFS,".code.bin"));
        return f;
    }
    /// <summary>A Gen6 project opens with its TM table in code.bin: the fixtures of other editors write a code.bin without it.</summary>
    private static void Openable6(Fixture f)
    {
        string path=Path.Combine(f.Game.ExeFS,"code.bin"),dotted=Path.Combine(f.Game.ExeFS,".code.bin");
        byte[] code=File.ReadAllBytes(File.Exists(dotted)?dotted:path);
        if(File.Exists(dotted))File.Delete(dotted);
        if(code.Length<0x401000)Array.Resize(ref code,0x401000);
        if(code.AsSpan(0x400000).IndexOf(GameMachine6Service.Signature)<0)
        {
            GameMachine6Service.Signature.CopyTo(code,0x400C00);
            for(int i=0;i<107;i++)BitConverter.GetBytes((ushort)(i+1)).CopyTo(code,0x400C08+i*2);
        }
        File.WriteAllBytes(path,code);
    }
    internal static GameProjectSession Open(Fixture f)=>GameProjectSession.Open(f.Root,recoverInterruptedSave:false);
    internal static Dictionary<string,string> Files(GameProjectSession s)=>GlobalTemplateApplication.Snapshot(s);
    internal static bool Same(Dictionary<string,string> a,Dictionary<string,string> b)=>a.Count==b.Count&&a.All(p=>b.GetValueOrDefault(p.Key)==p.Value);
    /// <summary>The same snapshot with the one resource identity of ExeFS code, to compare projects that name it differently.</summary>
    internal static Dictionary<string,string> Norm(Dictionary<string,string> files)=>files.ToDictionary(p=>ProjectFileNames.Identity(p.Key),p=>p.Value,StringComparer.OrdinalIgnoreCase);
    internal static int CodeFiles(GameProjectSession s)=>Files(s).Keys.Count(ProjectFileNames.IsCode);
    internal static string Differs(Dictionary<string,string> a,Dictionary<string,string> b)=>
        Same(a,b)?"":" ["+string.Join(",",a.Keys.Union(b.Keys).Where(k=>a.GetValueOrDefault(k)!=b.GetValueOrDefault(k)).Take(6))+"]";
    internal static string HistorySha(GameProjectSession s)=>ProjectHistory.Hash(JsonSerializer.SerializeToUtf8Bytes(s.History.Read()));
    internal static ProfileV2Document FromHistory(GameProjectSession s)=>
        ProfileV2FromHistory.FromProject(s.History,new(Now,"Desde el historial",ProfileId:Id(999),AppVersion:"1.1.0-preview.5")).Document;
    internal static ProfileV2Document Reseal(ProfileV2Document d)=>ProfileV2.Read(ProfileV2.Write(d with
    {
        Compatibility=d.Compatibility with {},Reproduction=new(ProfileOperationRegistry.Min(d.Operations.Select(o=>o.Reproduction.Potential))),
        Coverage=new(d.Coverage.Omitted.Length==0&&d.Operations.All(o=>o.Coverage.Level=="complete")?"complete":"partial",d.Coverage.Omitted)
    }));
    internal static ProfileV2Document With(ProfileV2Document d,params ProfileV2Operation[] ops)
    {
        var used=ops.SelectMany(o=>o.Embedded).ToHashSet(StringComparer.Ordinal);
        return Reseal(d with {Operations=ops,Embedded=d.Embedded.Where(e=>used.Contains(e.Key)).ToDictionary(e=>e.Key,e=>e.Value)});
    }
    internal static ProfileV2Document Configure(ProfileV2Document d,Action<JsonObject> edit)
    {
        var config=(JsonObject)d.Operations[0].Config.DeepClone();edit(config);
        return With(d,d.Operations[0] with {Config=config});
    }
    internal static string Why(ProfilePlan plan)=>plan.Executable?"":" ["+string.Join(" · ",plan.Problems.Select(p=>p.Code+": "+p.Message))+"]";
    internal static HistoryOperationRecord[] Records(GameProjectSession s)=>s.History.ReadExtended().Effective().Select(e=>e.Operation).ToArray();

    /// <summary>Plans and runs; the refusal code (null: it ran) with its message.</summary>
    internal static async Task<(string? Code,string Message)> Try(ProfileV2Document d,Fixture f,ProfileExecutorRegistry? executors=null)
    {
        var s=Open(f);
        try
        {
            var plan=ProfileRunner.Plan(d,s,new(),executors);
            if(!plan.Executable)return (plan.Problems[0].Code,plan.Problems[0].Message);
            await ProfileRunner.ExecuteAsync(plan,s);return (null,"");
        }
        catch(ProfileRunException e){return (e.Code,e.Message);}
    }
    /// <summary>Whether an edited profile is refused, with nothing written, and with which code.</summary>
    internal static async Task Refused(ProfileV2Document d,GameVersion version,Action<Fixture> setup,Action<bool,string> check,string label,params string[] codes)
    {
        using var f=Project(version,setup);var s=Open(f);var before=Files(s);string journal=HistorySha(s);
        var (code,message)=await Try(d,f);
        check(codes.Contains(code)&&Same(before,Files(Open(f)))&&journal==HistorySha(Open(f)),label+" ["+(code??"ran")+": "+message+"]");
    }

    /// <summary><paramref name="part"/>: the cases of one game, («:0» and «:1» after it, half of them each), or «shared», «preconditions», «cro», «rules» and «mixed» for the rest; the parts can run at the same time. Null runs everything.</summary>
    internal static async Task Run(Action<bool,string> check,string? part=null)
    {
        using var state=new TestState();
        GameVersion[] versions=[GameVersion.XY,GameVersion.ORAS,GameVersion.SM,GameVersion.USUM];
        int half=part?.EndsWith(":0",StringComparison.Ordinal)==true?0:part?.EndsWith(":1",StringComparison.Ordinal)==true?1:-1;if(half>=0)part=part![..^2];
        if(part is not (null or "shared" or "preconditions" or "cro" or "rules" or "mixed")&&!versions.Any(v=>v.ToString()==part))throw new ArgumentException("Parte desconocida: "+part);
        bool In(string name)=>part is null||part==name;
        if(In("shared"))Registry(check);
        foreach(var item in Cases().Where((_,i)=>half<0||i%2==half))
            foreach(var version in item.Games.Where(v=>In(v.ToString())))
            {
                try{await Module(version,item,check);}
                catch(Exception e){check(false,version+" "+item.Label+": "+e.GetType().Name+" "+e.Message);}
            }
        if(In("shared"))await Names(check);
        if(In("preconditions"))await Preconditions(check);
        if(In("cro"))await Cro(check);
        if(In("rules")){await Policy(check);await Rules(check);}
        if(In("mixed")){await Units(check);await Integration(check);}
    }

    internal static void Registry(Action<bool,string> check)
    {
        check(Profile3dsSecondary.Types.Length==16&&Profile3dsSecondary.Types.All(t=>ProfileExecutorRegistry.Default.Find(t) is Profile3dsExecutor&&ProfileOperationRegistry.Default.Find(t) is {Executable:true})&&
              Profile3dsSecondary.All().SelectMany(e=>e.Types).Order(StringComparer.Ordinal).SequenceEqual(Profile3dsSecondary.Types.Order(StringComparer.Ordinal))&&
              Profile3dsSecondary.Types.All(t=>Cases().Any(c=>c.Type==t)),"Registry_EveryC4TypeHasOneExecutorAndACase");
        string[] later=["template.stats","patch.cro-recipes"];
        check(later.All(t=>ProfileExecutorRegistry.Default.Find(t) is null&&ProfileOperationRegistry.Default.Find(t) is {Executable:false}),"Registry_LaterPhasesStayWithoutExecutor");
        check(ProfileOperationRegistry.Default.Find("trades.randomize")!.Families.SetEquals(["XY","ORAS"])&&ProfileOperationRegistry.Default.Find("statics.totem-bst")!.Families.SetEquals(["USUM"])&&
              ProfileOperationRegistry.Default.Find("statics.gift-baseline")!.Families.SetEquals(["SM","USUM"])&&ProfileOperationRegistry.Default.Find("statics.randomize")!.CroModes.Count==2,
              "Registry_FamiliesAndCroModesFollowTheEditors");
    }

    private static async Task Module(GameVersion version,Case item,Action<bool,string> check)
    {
        string label=version+" "+item.Label+": ";
        using var a=Project(version,item.Setup);using var b=Project(version,item.Setup);using var c=Project(version,item.Setup);
        // The editors that save their setup keep it out of the profile: only what the case applies is captured.
        int earlier=Records(Open(a)).Length;
        var original=Files(Open(a));
        item.Apply(Open(a));
        var edited=Files(Open(a));var records=Records(Open(a));
        check(!Same(original,edited)&&records.Length==earlier+1&&records[^1].Type==item.Type,label+"the editor changes the synthetic project");
        var reference=records[^1];
        var full=FromHistory(Open(a));var op=full.Operations[^1];
        var d=With(full,op with {After=[]});
        var target=Open(b);SeedIntegrationChecks.Scramble(11,5);var outer=SeedIntegrationChecks.Perturb();
        var plan=ProfileRunner.Plan(d,target,new());
        check(plan.Executable&&Same(original,Files(target)),label+"the profile of that history plans without writing"+Why(plan));
        if(!plan.Executable)return;
        var report=await ProfileRunner.ExecuteAsync(plan,target);
        check(Same(edited,Files(Open(b))),label+"the profile writes the same bytes as the editor"+Differs(edited,Files(Open(b))));
        check(SeedIntegrationChecks.Untouched(outer),label+"the outer generator and static states come back untouched");
        var record=Records(Open(b))[^1];
        var contents=op.Embedded.ToDictionary(sha=>sha,sha=>ProfileV2Legacy.Bytes(d.Embedded[sha]));
        check(record.Type==item.Type&&ProfileEquivalence.Difference(item.Type,reference.Config,record.Config,contents,contents) is null&&
              record.Rng?.Seed32==reference.Rng?.Seed32&&(record.Rng is null)==(reference.Rng is null)&&record.Embedded.SequenceEqual(reference.Embedded),
              label+"Historial V3 records the configuration, contents and seed that ran");
        check(ProfileOperationRegistry.Rank(report.Potential)<=ProfileOperationRegistry.Rank(op.Reproduction.Potential)&&!report.Verified&&record.Reproduction.Verified is null,
              label+"running it never raises the reproduction or verifies it");
        var rebuilt=FromHistory(Open(b));var again=rebuilt.Operations[^1];
        check(again.Id==op.Id&&again.Rng.Seed?.Seed32==op.Rng.Seed?.Seed32&&again.Requires.SequenceEqual(op.Requires)&&again.Cro?.Mode==op.Cro?.Mode&&again.Embedded.SequenceEqual(op.Embedded),
              label+"the rebuilt profile keeps identity, seed, requirements, CRO mode and contents");
        var (code,message)=await Try(With(rebuilt,again with {After=[]}),c);
        check(code is null&&Same(edited,Files(Open(c))),label+"the rebuilt profile gives the same bytes again ["+(code??"ran")+": "+message+"]");

        // Strict configuration: nothing unknown is ignored and nothing missing is filled in.
        await Refused(Configure(d,o=>o["Surprise"]=1),version,item.Setup,check,label+"an unknown option blocks","config-invalid","executor-incompatible");
        string removed=op.Config.Select(p=>p.Key).First(k=>k is not ("CroIntegrity" or "ManualBeforeRules" or "FixedPrices" or "CustomPool" or "Banned" or "Kind"));
        await Refused(Configure(d,o=>o.Remove(removed)),version,item.Setup,check,label+"a missing «"+removed+"» blocks","config-invalid","executor-incompatible");
    }

    // ---- CRO/CRR integrity modes ------------------------------------------------------------------------------------------

    private static async Task Cro(Action<bool,string> check)
    {
        var all=Cases().ToArray();
        Case Get(GameVersion v,string type,string label)=>all.Single(c=>c.Type==type&&c.Label==label&&c.Games.Contains(v));
        foreach(var (version,item) in new[]{(GameVersion.XY,Get(GameVersion.XY,"statics.randomize","statics")),(GameVersion.USUM,Get(GameVersion.USUM,"tutors.randomize","tutor draft")),
            (GameVersion.SM,Get(GameVersion.SM,"shops.randomize","shop steps")),(GameVersion.USUM,Get(GameVersion.USUM,"shops.presets","shop presets"))})
        {
            string label=version+" CRO "+item.Type+": ";
            using var preventive=Project(version,item.Setup);using var legacy=Project(version,item.Setup);
            string crr=Path.Combine(legacy.Game.RomFS,".crr","static.crr");byte[] untouched=File.ReadAllBytes(crr);
            item.Apply(Open(preventive));
            using(CroPreventiveIntegrity.Use(CroIntegrityMode.Legacy))item.Apply(Open(legacy));
            var modern=FromHistory(Open(preventive));var old=FromHistory(Open(legacy));
            check(modern.Operations[^1].Cro?.Mode==CroPreventiveIntegrity.Preventive&&old.Operations[^1].Cro?.Mode==CroPreventiveIntegrity.Legacy,label+"the profile keeps the recorded mode");
            using var one=Project(version,item.Setup);
            var (code,message)=await Try(old,one);
            check(code is null&&Same(Files(Open(legacy)),Files(Open(one)))&&File.ReadAllBytes(Path.Combine(one.Game.RomFS,".crr","static.crr")).SequenceEqual(untouched),
                label+"legacy runs as recorded and leaves static.crr ["+(code??"ran")+": "+message+"]");
            // Without any marker the operation ran with the historical behaviour: never turned preventive.
            var unmarked=Configure(old,o=>o.Remove("CroIntegrity"));unmarked=With(unmarked,unmarked.Operations[0] with {Cro=null});
            using var two=Project(version,item.Setup);
            (code,message)=await Try(unmarked,two);
            check(code is null&&Same(Files(Open(legacy)),Files(Open(two))),label+"without a marker it runs as legacy ["+(code??"ran")+": "+message+"]");
            var conflicting=With(modern,modern.Operations[0] with {Cro=new(ProfileV2.CroScheme,CroPreventiveIntegrity.Legacy)});
            await Refused(conflicting,version,item.Setup,check,label+"a mode that contradicts the configuration blocks","config-invalid");
            // Preventive never repairs and never falls back: a stale static.crr refuses the whole operation.
            using var stale=Project(version,item.Setup);
            string path=Path.Combine(stale.Game.RomFS,".crr","static.crr");byte[] bytes=File.ReadAllBytes(path);bytes[^1]^=0xFF;File.WriteAllBytes(path,bytes);
            var before=Files(Open(stale));
            (code,message)=await Try(modern,stale);
            check(code is not null&&Same(before,Files(Open(stale))),label+"preventive on a stale static.crr writes nothing ["+(code??"ran")+"]");
        }
        var tutors=Get(GameVersion.ORAS,"tutors.randomize","tutors");
        using var f=Project(GameVersion.ORAS,tutors.Setup);tutors.Apply(Open(f));var d=FromHistory(Open(f));
        await Refused(With(d,d.Operations[0] with {Cro=new(ProfileV2.CroScheme,CroPreventiveIntegrity.Preventive)}),GameVersion.ORAS,tutors.Setup,check,
            "CRO: preventive on a variant that writes no CRO blocks","executor-incompatible");
    }

    // ---- preconditions of each editor -------------------------------------------------------------------------------------

    private static async Task Rules(Action<bool,string> check)
    {
        var all=Cases().ToArray();
        Case Get(GameVersion v,string type,string label)=>all.Single(c=>c.Type==type&&c.Label==label&&c.Games.Contains(v));
        ProfileV2Document Record(GameVersion version,Case item)
        {
            using var f=Project(version,item.Setup);item.Apply(Open(f));var d=FromHistory(Open(f));
            return With(d,d.Operations[^1] with {After=[]});
        }
        // A required mint patch is checked, never installed.
        foreach(var (version,item) in new[]{(GameVersion.USUM,Get(GameVersion.USUM,"pickup.randomize","pickup")),(GameVersion.USUM,Get(GameVersion.USUM,"field-items.randomize","field items")),
            (GameVersion.XY,Get(GameVersion.XY,"shops.randomize","shops"))})
            await Refused(Configure(Record(version,item),o=>o["IncludeMints"]=true),version,item.Setup,check,version+" "+item.Type+": mints without their patch block","executor-incompatible");
        {
            var item=Get(GameVersion.USUM,"shops.randomize","shop steps");var d=Record(GameVersion.USUM,item);
            await Refused(Configure(d,o=>o["Steps"]![0]!["IncludeMints"]=true),GameVersion.USUM,item.Setup,check,"Gen7 shops: mints without their patch block","executor-incompatible");
            await Refused(Configure(d,o=>o["SinglePurchase"]=true),GameVersion.USUM,item.Setup,check,"Gen7 shops: the limit declared without its step on a project without it does not run (P1.4-D4-D)","config-mismatch");
            await Refused(Configure(d,o=>o["Diagnostic"]="Se reordenaron ranuras"),GameVersion.USUM,item.Setup,check,"Gen7 shops: a draft that cannot be rebuilt blocks","config-invalid");
            await Refused(Configure(d,o=>o["Steps"]![0]!["Seed"]=999),GameVersion.USUM,item.Setup,check,"Gen7 shops: a step seed other than the operation's blocks","config-invalid");
            await Refused(With(d,d.Operations[0] with {Rng=new(ProfileOperationRegistry.RngDerived),Reproduction=new("rules")}),GameVersion.USUM,item.Setup,check,
                "Gen7 shops: a new seed cannot replace the step seeds","config-invalid","seed-invalid");
            await Refused(Configure(d,o=>o["Steps"]![0]!["Surprise"]=1),GameVersion.USUM,item.Setup,check,"Gen7 shops: an unknown step option blocks","config-invalid");
            // Applying the same profile again finds the records already changed: its preconditions fail.
            using var f=Project(GameVersion.USUM,item.Setup);
            var first=await Try(d,f);var applied=Files(Open(f));var second=await Try(d,f);
            check(first.Code is null&&second.Code=="precondition-failed"&&Same(applied,Files(Open(f))),"Gen7 shops: record preconditions block a second application ["+second.Code+"]");
        }
        {
            var item=Get(GameVersion.USUM,"machines.randomize","TM draft with legacy seeds");var d=Record(GameVersion.USUM,item);
            await Refused(Configure(d,o=>o["Draws"]!.AsArray().RemoveAt(0)),GameVersion.USUM,item.Setup,check,"Gen7 TM: draws must match their seeds","config-invalid");
            await Refused(With(d,d.Operations[0] with {Rng=new(ProfileOperationRegistry.RngExplicit,RngContext.Legacy(1,RngContext.LocalRandom).Describe())}),GameVersion.USUM,item.Setup,check,
                "Gen7 TM: another seed for the operation blocks","config-invalid");
            using var f=Project(GameVersion.USUM,item.Setup);var source=Open(f);
            var editor=new GameMachineTutorService(source);editor.RandomizeMachines(Seed(30));editor.SaveMachines(synchronizeDescriptions:true);
            var sync=FromHistory(Open(f));using var g=Project(GameVersion.USUM,item.Setup);
            var plan=ProfileRunner.Plan(sync,Open(g),new());var report=await ProfileRunner.ExecuteAsync(plan,Open(g));
            check(Same(Files(Open(f)),Files(Open(g)))&&report.Units.Single().Warnings.Contains(ProfileMachinesExecutor.TextLanguage)&&report.Potential=="rules",
                "Gen7 TM: synchronized descriptions run and are not accredited beyond rules");
        }
        {
            var item=Get(GameVersion.XY,"pickup.randomize","pickup");var d=Record(GameVersion.XY,item);
            await Refused(Configure(d,o=>o["Rates"]![0]![0]=10),GameVersion.XY,item.Setup,check,"Gen6 Pickup: probabilities it cannot write block","executor-incompatible");
            var fieldItems=Get(GameVersion.USUM,"field-items.randomize","field items");var field=Record(GameVersion.USUM,fieldItems);
            await Refused(Configure(field,o=>o["Options"]!["Surprise"]=1),GameVersion.USUM,fieldItems.Setup,check,"Field items: an unknown nested option blocks","executor-incompatible");
            var tutors=Get(GameVersion.ORAS,"tutors.randomize","tutors");var t=Record(GameVersion.ORAS,tutors);
            await Refused(Configure(t,o=>o["Excluded"]=new JsonArray(165)),GameVersion.ORAS,tutors.Setup,check,"Tutors: other exclusions than the engine's are not silently replaced","config-mismatch");
            var totem=Get(GameVersion.USUM,"statics.totem-bst","Totem BST");var rules=Record(GameVersion.USUM,totem);
            await Refused(Configure(rules,o=>o["Rules"]![0]!["RecordId"]=9999),GameVersion.USUM,totem.Setup,check,"Totem: a rule for another record blocks","executor-incompatible");
        }
    }

    /// <summary>Two shop operations in one profile: the second one was captured over what the first left, and runs on it.</summary>
    private static async Task Units(Action<bool,string> check)
    {
        foreach(var version in new[]{GameVersion.SM,GameVersion.USUM})
        {
            string label=version+" two shop units: ";
            Action<Fixture> setup=version==GameVersion.USUM?UsumShopSetup:f=>HistoryCaptureChecks.SetupMartsSm(f);
            using var a=Project(version,setup);using var b=Project(version,setup);
            var original=Files(Open(a));
            var one=new GameMartService(Open(a));one.RandomizeShops(false,false,true,17,Pool);one.RegularShops[0].Rows[0].ItemId=one.RegularShops[0].Rows[0].ItemId==31?32:31;one.Apply(one.Prepare());
            var two=new GameMartService(Open(a));two.RandomizeShops(true,seed:-4,customPool:Pool);two.BanAbilityCapsule(9,Pool);two.Apply(two.Prepare());
            var d=FromHistory(Open(a));
            check(d.Operations.Count(o=>o.Type=="shops.randomize")==2&&d.Operations[1].After.Contains(d.Operations[0].Id),label+"the second operation is ordered after the first");
            var plan=ProfileRunner.Plan(d,Open(b),new());
            check(plan.Executable&&plan.Units.Count==2,label+"two units plan"+Why(plan));
            if(!plan.Executable)continue;
            var report=await ProfileRunner.ExecuteAsync(plan,Open(b));
            check(Same(Files(Open(a)),Files(Open(b)))&&report.Units.Count==2,label+"the same bytes as the editor"+Differs(Files(Open(a)),Files(Open(b))));
            ProfileRunner.Undo(Open(b),report.ApplicationId);
            check(Same(original,Files(Open(b))),label+"undo restores both");
        }
    }


    // ---- R01: one identity for ExeFS code, whatever name the project holds it under -----------------------------------------

    private static async Task Names(Action<bool,string> check)
    {
        var all=Cases().ToArray();
        Case Get(GameVersion v,string type,string label)=>all.Single(c=>c.Type==type&&c.Label==label&&c.Games.Contains(v));
        var cases=new[]{(GameVersion.XY,Get(GameVersion.XY,"machines.randomize","TM/HM")),(GameVersion.XY,Get(GameVersion.XY,"shops.randomize","shop draft")),
            (GameVersion.XY,Get(GameVersion.XY,"pickup.randomize","pickup")),(GameVersion.ORAS,Get(GameVersion.ORAS,"tutors.randomize","tutors")),
            (GameVersion.ORAS,Get(GameVersion.ORAS,"field-items.randomize","field items")),(GameVersion.USUM,Get(GameVersion.USUM,"tutors.randomize","tutor draft")),
            (GameVersion.USUM,Get(GameVersion.USUM,"machines.randomize","TM draft with two draws"))};
        foreach(var (version,item) in cases)
            foreach(var (a,b) in new[]{(true,true),(true,false),(false,true)})
            {
                string label=version+" "+item.Type+" "+item.Label+" ["+(a?".code.bin":"code.bin")+" → "+(b?".code.bin":"code.bin")+"]: ";
                using var one=Project(version,item.Setup,a);using var two=Project(version,item.Setup,b);using var three=Project(version,item.Setup,!b);
                var original=Files(Open(two));
                item.Apply(Open(one));
                var d=FromHistory(Open(one));var op=d.Operations[^1];d=With(d,op with {After=[]});
                var edited=Norm(Files(Open(one)));
                check(CodeFiles(Open(one))==1&&Files(Open(one)).Keys.Any(k=>k.EndsWith(a?".code.bin":"code.bin",StringComparison.OrdinalIgnoreCase)&&(a==Path.GetFileName(k).StartsWith('.')||!ProjectFileNames.IsCode(k))),
                    label+"the editor keeps the project's own name, with a single code file");
                var plan=ProfileRunner.Plan(d,Open(two),new());
                check(plan.Executable&&Same(original,Files(Open(two))),label+"it plans without writing"+Why(plan));
                if(!plan.Executable)continue;
                var report=await ProfileRunner.ExecuteAsync(plan,Open(two));
                var applied=Files(Open(two));
                check(Same(edited,Norm(applied))&&CodeFiles(Open(two))==1&&applied.Keys.Where(ProjectFileNames.IsCode).Single().EndsWith(b?".code.bin":"code.bin",StringComparison.OrdinalIgnoreCase)&&
                      File.Exists(Path.Combine(two.Game.ExeFS,b?".code.bin":"code.bin"))&&!File.Exists(Path.Combine(two.Game.ExeFS,b?"code.bin":".code.bin")),
                    label+"the same bytes, under the name the project already had"+Differs(edited,Norm(applied)));
                // The history names resources as the project does, and undo and redo act on that very file.
                var history=Open(two).History.Read().Entries[^1];
                check(history.Files.All(f=>File.Exists(Path.Combine(two.Root,f.Path)))&&history.Files.Count(f=>ProjectFileNames.IsCode(f.Path))<=1,label+"the commit names files that exist, with one code identity");
                ProfileRunner.Undo(Open(two),report.ApplicationId);
                check(Same(original,Files(Open(two)))&&CodeFiles(Open(two))==1,label+"undo restores the project, with the same names");
                ProfileRunner.Redo(Open(two),report.ApplicationId);
                check(Same(applied,Files(Open(two)))&&CodeFiles(Open(two))==1,label+"redo brings it back, with the same names");
                // The profile rebuilt from that history runs on a project that names the file the other way.
                var rebuilt=FromHistory(Open(two));var again=rebuilt.Operations[^1];
                var (code,message)=await Try(With(rebuilt,again with {After=[]}),three);
                check(code is null&&Same(edited,Norm(Files(Open(three))))&&CodeFiles(Open(three))==1,label+"the rebuilt profile runs on the other naming ["+(code??"ran")+": "+message+"]");
            }
        // A precondition on the whole file (not a record) names it with either name and finds it in either project.
        {
            var item=Get(GameVersion.XY,"pickup.randomize","pickup");
            using var a=Project(GameVersion.XY,item.Setup);item.Apply(Open(a));
            var full=FromHistory(Open(a));var d=With(full,full.Operations[^1] with {After=[],Preconditions=[]});
            foreach(bool hidden in new[]{true,false})
            {
                using var f=Project(GameVersion.XY,item.Setup,hidden);var s=Open(f);
                string sha=Files(s).Single(p=>ProjectFileNames.IsCode(p.Key)).Value;
                foreach(string name in new[]{"ExeFS/.code.bin","ExeFS/code.bin"})
                {
                    var right=With(d,d.Operations[0] with {Preconditions=[new("file",name,sha)]});
                    var wrong=With(d,d.Operations[0] with {Preconditions=[new("file",name,new string('A',64))]});
                    var good=ProfileRunner.Plan(right,Open(f),new());var bad=ProfileRunner.Plan(wrong,Open(f),new());
                    check(good.Executable&&!bad.Executable&&bad.Problems.Any(x=>x.Code=="precondition-failed"),
                        "Names: a file precondition on «"+name+"» in a project that holds "+(hidden?".code.bin":"code.bin")+" ["+(good.Executable?"":Why(good))+"]");
                }
            }
        }
        // A mixed profile, with the legacy engine, whose copies keep the code hidden.
        foreach(bool hidden in new[]{true,false})
            await Integration(GameVersion.XY,hidden,check);
    }

    // ---- R03: the conditions an operation really needs -----------------------------------------------------------------------

    private static async Task Preconditions(Action<bool,string> check)
    {
        var all=Cases().ToArray();
        Case Get(GameVersion v,string type,string label)=>all.Single(c=>c.Type==type&&c.Label==label&&c.Games.Contains(v));
        ProfileV2Document Bare(ProfileV2Document d)=>With(d,d.Operations[^1] with {After=[],Preconditions=[]});
        foreach(var (version,item) in new[]{(GameVersion.SM,Get(GameVersion.SM,"shops.randomize","shop steps")),(GameVersion.USUM,Get(GameVersion.USUM,"shops.randomize","shop steps")),
            (GameVersion.XY,Get(GameVersion.XY,"shops.randomize","shop draft")),(GameVersion.ORAS,Get(GameVersion.ORAS,"shops.randomize","shop draft")),
            (GameVersion.USUM,Get(GameVersion.USUM,"machines.randomize","TM draft with two draws")),(GameVersion.USUM,Get(GameVersion.USUM,"tutors.randomize","tutor draft"))})
        {
            string label=version+" "+item.Type+" "+item.Label+": ";
            using var a=Project(version,item.Setup);item.Apply(Open(a));
            var full=FromHistory(Open(a));var d=With(full,full.Operations[^1] with {After=[]});var op=d.Operations[0];
            check(op.Preconditions.Length>0,label+"the history keeps the conditions of its hand edits");
            await Refused(Bare(full),version,item.Setup,check,label+"a profile without them is refused before writing","precondition-missing");
            // The editor's own classification decides: relabelling the edit as absolute does not remove the condition.
            var relabelled=Configure(Bare(full),o=>
            {
                foreach(var block in new[]{o["ManualAfter"],o["ManualBeforeRules"]}.Concat((o["Steps"] as JsonArray)?.AsEnumerable()??[]))
                    if(block is JsonObject m&&m["Action"]?.GetValue<string>()=="manual"){m["Classification"]="absolute";m["RequiresPreconditions"]=false;m.Remove("AfterRandom");}
            });
            await Refused(relabelled,version,item.Setup,check,label+"relabelling the edits as absolute does not drop it","precondition-missing");
            // Reconstruction: the record keeps what the run needed, and the profile rebuilt from it carries the same conditions.
            using var b=Project(version,item.Setup);
            var (code,message)=await Try(d,b);
            var record=Records(Open(b))[^1];var rebuilt=FromHistory(Open(b)).Operations[^1];
            check(code is null&&op.Preconditions.All(p=>record.Preconditions.Any(x=>ProfileRunner.SamePrecondition(x,p)))&&
                  op.Preconditions.All(p=>rebuilt.Preconditions.Any(x=>ProfileRunner.SamePrecondition(x,p))),label+"the record and the rebuilt profile keep the conditions ["+(code??"ran")+": "+message+"]");
        }
        // Not every precondition is mandatory: without hand edits, the guard of a random operation may be absent.
        {
            var item=Get(GameVersion.USUM,"shops.randomize","shop recipe streams");
            using var a=Project(GameVersion.USUM,item.Setup);item.Apply(Open(a));
            var full=FromHistory(Open(a));
            using var b=Project(GameVersion.USUM,item.Setup);var (code,message)=await Try(Bare(full),b);
            check(code is null&&Same(Files(Open(a)),Files(Open(b))),"Preconditions: a random operation without hand edits does not need them ["+(code??"ran")+": "+message+"]");
        }
        // A partial coverage given by the editor is never recorded as complete.
        {
            var item=Get(GameVersion.SM,"shops.presets","shop presets");
            using var a=Project(GameVersion.SM,item.Setup);item.Apply(Open(a));
            var full=FromHistory(Open(a));var d=With(full,full.Operations[^1] with {After=[]});
            using var b=Project(GameVersion.SM,item.Setup);var partial=new PartialExecutor();
            var s=Open(b);var plan=ProfileRunner.Plan(d,s,new(),new ProfileExecutorRegistry([partial]));
            ProfileRunReport? report=null;string? code=null;
            try{if(plan.Executable)report=await ProfileRunner.ExecuteAsync(plan,s);else code=plan.Problems[0].Code;}catch(ProfileRunException e){code=e.Code;}
            var record=Records(Open(b)).LastOrDefault();var rebuilt=FromHistory(Open(b)).Operations[^1];
            check(code is null&&partial.Ran&&d.Operations[0].Coverage.Level=="complete"&&record?.Coverage=="partial"&&record.Reason is not null,
                "Coverage: a partial coverage of the editor is recorded as partial, not as the complete one of the profile ["+(code??"ran")+"]");
            // The report says the same as the record: never more coverage than what ran, with the reason once, and apart from the potential.
            check(report is {Coverage:"partial"}&&report.CoverageReasons.Count(r=>r.Contains("El editor no describió toda la operación."))==1&&
                  report.Limitations.Any(l=>l.Contains("El editor no describió toda la operación."))&&report.Potential==record!.Reproduction.Potential,
                "Coverage: the report of a partial unit is partial, with its reason once, and the potential is separate");
            check(rebuilt.Coverage.Level=="partial"&&rebuilt.Coverage.Omitted.Length>0,"Coverage: the profile rebuilt from the record is partial too");
            // A complete run gives a complete report.
            using var c=Project(GameVersion.SM,item.Setup);var ok=Open(c);
            var complete=await ProfileRunner.ExecuteAsync(ProfileRunner.Plan(d,ok,new()),ok);
            check(complete.Coverage=="complete"&&complete.CoverageReasons.Count==0&&Records(Open(c))[^1].Coverage=="complete","Coverage: a complete operation gives a complete report");
            // A partial coverage declared by the operation never gives a complete report either.
            var declared=With(full,full.Operations[^1] with {After=[],Coverage=new("partial",[new("detalle","Limitación declarada por el perfil.")])});
            using var e1=Project(GameVersion.SM,item.Setup);var s2=Open(e1);
            var limited=await ProfileRunner.ExecuteAsync(ProfileRunner.Plan(declared,s2,new()),s2);
            check(limited.Coverage=="partial"&&limited.CoverageReasons.Count>0&&limited.Limitations.Any(l=>l.Contains("Limitación declarada por el perfil."))&&Records(Open(e1))[^1].Coverage=="partial"&&
                  limited.Potential==complete.Potential,"Coverage: a declared partial coverage gives a partial report, with its limitation, and does not change the potential");
        }
    }

    /// <summary>
    /// The Gen7 drafts of a profile made from a ROM declare no seed: each run draws, the same seed repeats the draw, and the history keeps what
    /// was drawn so the profile rebuilt from it reproduces that run.
    /// </summary>
    internal static async Task FreshDraws(Action<bool,string> check)
    {
        foreach(var (type,label,setup,make) in new (string,string,Action<Fixture>,Action<GameProjectSession>)[]
        {
            ("machines.randomize","TM",f=>HistoryCaptureChecks.SetupMachines7(f,false),s=>{var e=new GameMachineTutorService(s);e.RandomizeMachines(Seed(12));e.SaveMachines(true);}),
            ("tutors.randomize","tutors",f=>HistoryCaptureChecks.SetupMachines7(f,true),s=>{var e=new GameMachineTutorService(s);e.RandomizeTutorMoves(Seed(14));e.ApplyTutorEdits(e.PreviewTutorEdits());}),
            ("shops.randomize","shops",UsumShopSetup,s=>{var e=new GameMartService(s);e.Apply(NativeGen7MartBridge.Prepare(e,new Gen7MartState(RandomRegular:true,RandomBP:true),Seed(15)));}),
        })
        {
            using var recorded=Project(GameVersion.USUM,setup);make(Open(recorded));var full=FromHistory(Open(recorded));var op=full.Operations.Single();
            check(op.Type==type&&op.Rng.Mode=="explicit","Fresh "+label+": the editor records its draw");
            var fresh=ProfileSecondaryExecutor.Fresh(op);check(fresh is {Rng.Mode:"derived",Rng.Seed:null},"Fresh "+label+": it can draw in each run");if(fresh is null)continue;
            var d=ProfileV2.Read(ProfileV2.Write(With(full,fresh with {After=[],Preconditions=[]})));var outcomes=new List<Dictionary<string,string>>();
            foreach(ulong master in new ulong[]{1,1,2})
            {
                using var f=Project(GameVersion.USUM,setup);var s=Open(f);var plan=ProfileRunner.Plan(d,s,new(){Master=master});string? code=plan.Problems.FirstOrDefault()?.Code+Why(plan);
                if(plan.Executable)try{await ProfileRunner.ExecuteAsync(plan,s);code=null;}catch(ProfileRunException e){code=e.Code+": "+e.Message;}
                check(code is null,"Fresh "+label+": seed "+master+" runs "+code);if(code is not null)continue;outcomes.Add(Files(Open(f)));
                var rebuilt=FromHistory(Open(f));using var again=Project(GameVersion.USUM,setup);var (problem,message)=await Try(rebuilt,again);
                check(problem is null&&Same(Files(Open(again)),outcomes[^1]),"Fresh "+label+": the history of seed "+master+" reproduces it ["+(problem??"ran")+": "+message+"]");
            }
            check(outcomes.Count==3&&Same(outcomes[0],outcomes[1])&&!Same(outcomes[0],outcomes[2]),"Fresh "+label+": the same seed repeats the draw and another one changes it");
            await Refused(With(full,op with {Config=fresh.Config}),GameVersion.USUM,setup,check,"Fresh "+label+": a recorded seed without its draw does not run",
                "config-invalid","config-mismatch","rng-not-recorded","executor-incompatible");
        }
    }

    /// <summary>Test executor of a production type: changes a byte and says its coverage is partial.</summary>
    private sealed class PartialExecutor:ProfileOperationExecutor
    {
        internal bool Ran;
        internal override IReadOnlyCollection<string> Types=>["shops.presets"];
        internal override bool? Precondition(IProfileFiles files,ProfileV2Operation op,HistoryReference precondition)=>HistoryRecords.Holds(files,precondition);
        internal override ProfileUnitResult Execute(ProfileUnitContext c)
        {
            string file=c.Stage.Files.First(f=>f.EndsWith("preview-fixture.bin",StringComparison.OrdinalIgnoreCase));
            var bytes=c.Stage.Read(file);bytes[0]^=1;c.Stage.Write(file,bytes);
            Ran=true;return new(){Potential="exact",Coverage="partial",Reason="El editor no describió toda la operación."};
        }
    }

    // ---- R02: what is accredited when descriptions are rewritten ----------------------------------------------------------

    private static async Task Policy(Action<bool,string> check)
    {
        var all=Cases().ToArray();
        foreach(var version in Gen6)
        {
            foreach(var (type,label,rewrites) in new[]{("machines.randomize","TM/HM",true),("machines.presets","HM restriction",true)})
            {
                var item=all.Single(c=>c.Type==type&&c.Label==label&&c.Games.Contains(version));string name=version+" "+type+": ";
                using var a=Project(version,item.Setup);using var b=Project(version,item.Setup);
                var opened=Open(a);string text=Path.GetRelativePath(a.Root,Path.Combine(opened.GameConfiguration.RomFS,opened.GameConfiguration.GetGARCFileName("gametext")));
                var original0=Files(Open(a));string before=original0[text];item.Apply(Open(a));
                bool changed=Files(Open(a))[text]!=before;
                check(changed==rewrites,name+"the editor "+(rewrites?"rewrites":"does not touch")+" the descriptions in the fixture"+(changed==rewrites?"":" ["+text+" | "+string.Join(", ",Files(Open(a)).Where(f=>!Same(new(){{f.Key,f.Value}},new(){{f.Key,original0.GetValueOrDefault(f.Key)??""}})).Select(f=>f.Key))+"]"));
                var full=FromHistory(Open(a));var d=With(full,full.Operations[^1] with {After=[]});
                var plan=ProfileRunner.Plan(d,Open(b),new());
                check(plan.Executable,name+"it plans"+Why(plan));
                if(!plan.Executable)continue;
                var report=await ProfileRunner.ExecuteAsync(plan,Open(b));var record=Records(Open(b))[^1];
                var warnings=report.Units.Single().Warnings;
                check(Same(Files(Open(a)),Files(Open(b)))&&warnings.Contains(ProfileMachinesExecutor.TextLanguage)==rewrites&&
                      (rewrites?record.Reproduction.Potential=="rules"&&report.Potential=="rules"&&record.Reason==ProfileMachinesExecutor.TextLanguage
                               :record.Reproduction.Potential==full.Operations[^1].Reproduction.Potential&&report.Potential==record.Reproduction.Potential),
                    name+(rewrites?"the rewritten descriptions are not accredited beyond rules, in the report and in History V3":"nothing is downgraded when no description is written"));
                var rebuilt=FromHistory(Open(b)).Operations[^1];
                check(!rewrites||rebuilt.Reproduction.Potential=="rules",name+"the rebuilt profile does not raise it");
            }
        }
    }

    // ---- several modules, C3 and the legacy engine ------------------------------------------------------------------------

    private static async Task Integration(Action<bool,string> check)
    {
        foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})await Integration(version,false,check);
    }
    private static async Task Integration(GameVersion version,bool hidden,Action<bool,string> check)
    {
        {
            string label=version+(hidden?" hidden code":"")+" integration: ";
            Action<Fixture> setup=version==GameVersion.USUM?f=>{HistoryCaptureChecks.SetupMachines7(f,true);ClearFlags(f,0x28,16);HistoryCaptureChecks.SetupPickup(f);}
                :f=>{ModuleChecks.CreateArchives(f);Machine6Checks.Setup(f);ClearFlags(f,0x28,16);HistoryCaptureChecks.SetupPickup(f);};
            using var a=Project(version,setup,hidden);using var b=Project(version,setup,hidden);
            var original=Files(Open(a));
            // The legacy recipe first, then C3 and C4: the compatibility reads the learnsets and machines the others leave.
            var recipe=GlobalTemplateDocument.Empty(version.ToString(),a.Game.Generation);
            NativeMasterBatchBridge.Capture(recipe,new MasterBatchState(BatchAction.PersonalRandomize,new(){Abilities=true},0),a.Game.Generation);
            recipe.SetSection("Actions",new JsonArray(new JsonObject{["Id"]="personal.randomize",["Parameters"]=new JsonObject()}));
            var application=new GlobalTemplateApplication(Open(a));
            using(var preview=await application.PreviewAsync(recipe))application.Apply(preview);
            var l=new GameLevelUpService(Open(a));l.ApplyRandomization(l.PrepareRandomization(new(false,false,0,false,1,false,false,1,false),true));
            var e=new GameEggMoveService(Open(a));e.Apply(e.Preview(Options(e,("Count",5)),All(e),Seed(40)));
            var tm=new GameTmCompatibilityService(Open(a));tm.Apply(tm.Preview(true,false));
            var pickup=new GamePickupService(Open(a));pickup.Apply(pickup.Preview(pickup.Randomize(pickup.Read(),Seed(41))));
            var d=FromHistory(Open(a));
            check(d.Operations.Select(o=>o.Type).SequenceEqual([ProfileOperationRegistry.LegacyBlock,"level-up-moves.metronome","egg-moves.randomize","machines.compatibility","pickup.randomize"]),
                label+"a legacy block, C3 and C4 operations in one profile");
            var plan=ProfileRunner.Plan(d,Open(b),new());
            check(plan.Executable,label+"it plans"+Why(plan));
            if(!plan.Executable)return;
            var report=await ProfileRunner.ExecuteAsync(plan,Open(b));
            check(Same(Files(Open(a)),Files(Open(b))),label+"the compatibility follows the learnsets the earlier operation leaves"+Differs(Files(Open(a)),Files(Open(b))));
            var applied=Files(Open(b));
            ProfileRunner.Undo(Open(b),report.ApplicationId);
            check(Same(original,Files(Open(b)))&&Records(Open(b)).Length==0,label+"undo restores the whole application");
            ProfileRunner.Redo(Open(b),report.ApplicationId);
            check(Same(applied,Files(Open(b)))&&Records(Open(b)).Length==d.Operations.Length,label+"redo brings it back");

            // A requirement declared by an operation travels through the history and is checked on the next run.
            var dependent=With(d,d.Operations[0],d.Operations[1] with {After=[],Inputs=null},
                d.Operations[3] with {After=[],Inputs=null,DependsOn=[d.Operations[1].Id]});
            using var c=Project(version,setup);var ordered=await Try(dependent,c);
            var again=FromHistory(Open(c));
            check(ordered.Code is null&&again.Operations[^1].DependsOn is [var needed]&&needed==d.Operations[1].Id&&ProfileV2.SelectionProblem(again,[again.Operations[^1].Id]) is not null,
                label+"a mandatory dependency survives the history");

            // A failure in the middle leaves nothing behind.
            using var g=Project(version,setup);var before=Files(Open(g));string journal=HistorySha(Open(g));
            var broken=d.Operations.Select(o=>o.Type=="pickup.randomize"?o with {Config=new JsonObject(o.Config.Select(p=>KeyValuePair.Create<string,JsonNode?>(p.Key,
                p.Key=="ManualItems"?new JsonArray(new JsonObject{["Row"]=0,["Item"]=1,["Previous"]=60000}):p.Value?.DeepClone())))}:o).ToArray();
            var failed=await Try(With(d,broken),g);
            check(failed.Code=="config-mismatch"&&Same(before,Files(Open(g)))&&journal==HistorySha(Open(g)),label+"a failure in the last operation writes nothing ["+failed.Code+"]");
        }
    }
}
