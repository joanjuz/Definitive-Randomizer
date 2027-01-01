using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using static ProfileSecondaryChecks;

/// <summary>
/// Profile V2 executors of the manual edits (P1.4-D1): <c>record.edit</c> and <c>records.without-megas</c>. The reference is the editor:
/// it saves on project A, a profile is made from that history, the runner applies it on an identical project B, and the profile rebuilt
/// from B runs again on C. Synthetic tables; no ROM, not in game. Equal bytes here do not attest the exact reproduction of a real ROM.
/// </summary>
internal static class ProfileManualChecks
{
    private sealed record Case(string Kind,string Label,GameVersion[] Games,Action<Fixture> Setup,Action<GameProjectSession> Apply,string Type="record.edit");

    private static readonly GameVersion[] Gen6=[GameVersion.XY,GameVersion.ORAS];
    private static readonly GameVersion[] Every=[GameVersion.XY,GameVersion.ORAS,GameVersion.SM,GameVersion.USUM];

    /// <summary>Changes one field of a record within its range: the first one <paramref name="pick"/> accepts.</summary>
    private static void Toggle(IProjectEditor editor,int id,Func<string,bool>? pick=null)
    {
        var groups=editor.Read(id);var values=EditorValues.Flatten(groups);
        var field=groups.SelectMany(g=>g.Fields).First(f=>f.Max>f.Min&&f.Value>=f.Min&&f.Value<=f.Max&&(pick?.Invoke(f.Key)??true));
        values[field.Key]=field.Value==field.Min?field.Min+1:field.Min;editor.Save(id,values);
    }
    private static void Archives(Fixture f)=>ModuleChecks.CreateArchives(f);
    /// <summary>A learnset with repeated moves in one level, for additions, removals and order.</summary>
    private static void Repeated(Fixture f)
    {
        var service=new GameLevelUpService(f.Session);
        service.Save(1,[new(){Level=1,Move=5},new(){Level=1,Move=5},new(){Level=1,Move=7},new(){Level=9,Move=13},new(){Level=9,Move=5}]);
    }
    private static void Learnset(GameProjectSession s)
    {
        // Removes the second «5» of level 1, swaps the survivors, adds «20» first and a new level.
        var service=new GameLevelUpService(s);
        service.Save(1,[new(){Level=1,Move=20},new(){Level=1,Move=7},new(){Level=1,Move=5},new(){Level=9,Move=13},new(){Level=9,Move=5},new(){Level=30,Move=9}]);
    }
    internal static void TypeChart6(Fixture f)
    {
        // A CRO with valid regions (XY), so the editor's repair of its hashes runs as it does on a real file.
        File.WriteAllBytes(Path.Combine(f.Game.RomFS,"DllBattle.cro"),Gen6PersistentItemsChecks.Battle());
    }
    internal static void TypeChart7(Fixture f)
    {
        var signature=(byte[])typeof(GameTypeChartService).GetField("Signature",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!.GetValue(null)!;
        string path=Path.Combine(f.Game.ExeFS,"code.bin");byte[] code=File.ReadAllBytes(path);
        if(code.Length<0x8000)Array.Resize(ref code,0x8000);
        signature.CopyTo(code,0x6000);Array.Fill(code,(byte)4,0x6000+signature.Length,324);File.WriteAllBytes(path,code);
    }
    private static void Chart(GameProjectSession s,params (int Cell,byte Value)[] cells)
    {
        var chart=new GameTypeChartService(s);var draft=chart.Read();foreach(var (cell,value) in cells)draft[cell]=value;
        var preview=chart.Preview(draft,repairCro:true);chart.Apply(preview.File,preview.Changes);
    }
    /// <summary>A Gen7 project where the three editors of «quitar formas Mega» hold a Mega form (Venusaur, form 1).</summary>
    private static void Megas(Fixture f)
    {
        ModuleChecks.CreateArchives(f);
        var s=f.Session;
        void Put(ArchiveProjectEditor editor)
        {
            foreach(var entry in editor.Entries.Take(3))
            {
                var values=EditorValues.Flatten(editor.Read(entry.Id));
                var form=values.Keys.FirstOrDefault(k=>k.EndsWith("Form",StringComparison.Ordinal)&&values.ContainsKey(k[..^4]+"Species"));
                if(form is null)continue;
                values[form[..^4]+"Species"]=3;values[form]=1;
                try{editor.Save(entry.Id,values);return;}catch(ArgumentException){}
            }
        }
        Put(new GameEncounterService(s));Put(new GameStaticEncounterService(s));Put(new GameEvolutionService(s));
    }

    internal static IEnumerable<RealCase> Real()=>Cases().Select(c=>new RealCase("D1",c.Type,c.Label,c.Games,c.Apply));
    private static IEnumerable<Case> Cases()
    {
        yield return new("pokemon","Pokémon stat",Every,_=>{},s=>{int i=s.Entries.First().Index;var v=s.ReadPersonal(i);s.SavePersonal(i,v with{HP=v.HP==100?101:100,Speed=v.Speed==50?51:50});});
        yield return new("move","move power",Every,_=>{},s=>{var m=new GameMoveService(s);var v=m.Read(9);m.Save(9,v with{Power=v.Power==44?45:44});});
        yield return new("record","evolution slot",[GameVersion.XY,GameVersion.USUM],_=>{},s=>
        {
            var e=new GameEvolutionService(s);var v=EditorValues.Flatten(e.Read(4));v["E0.Method"]=4;v["E0.Species"]=7;v["E0.Argument"]=s.Generation==6?30:0;
            if(s.Generation==7)v["E0.Level"]=30;e.Save(4,v);
        });
        yield return new("record","trainer slot",[GameVersion.XY,GameVersion.ORAS,GameVersion.USUM],Archives,s=>{var t=new GameTrainerService(s);var v=EditorValues.Flatten(t.Read(1));v["P0.Level"]=v["P0.Level"]==33?34:33;t.Save(1,v);});
        yield return new("record","encounter slot",[GameVersion.XY,GameVersion.USUM],Archives,s=>
        {
            var e=new GameEncounterService(s);int id=e.Entries[0].Id;var v=EditorValues.Flatten(e.Read(id));string key=v.Keys.First(k=>k.EndsWith("Species",StringComparison.Ordinal));v[key]=v[key]==25?26:25;e.Save(id,v);
        });
        yield return new("record","egg moves",[GameVersion.XY,GameVersion.USUM],Archives,s=>{var e=new GameEggMoveService(s);Toggle(e,e.Entries[1].Id,k=>k.StartsWith("Move",StringComparison.Ordinal));});
        yield return new("record","item",[GameVersion.XY,GameVersion.USUM],Archives,s=>{var e=new GameItemService(s);Toggle(e,e.Entries[2].Id);});
        yield return new("record","static Gen7",[GameVersion.SM,GameVersion.USUM],Archives,s=>{var e=new GameStaticEncounterService(s);Toggle(e,e.Entries[0].Id,k=>k.EndsWith("Level",StringComparison.Ordinal));});
        yield return new("record","static Gen6 (CRO)",Gen6,f=>{ModuleChecks.CreateArchives(f);HistoryCaptureChecks.SetupStatics6(f);},s=>{var e=new GameStaticEncounter6Service(s);Toggle(e,e.Entries[0].Id,k=>k.EndsWith("Level",StringComparison.Ordinal));});
        yield return new("record","field item Gen6",Gen6,HistoryCaptureChecks.SetupFieldItems6,s=>{var e=new GameFieldItems6Service(s);var id=e.Entries[0].Id;var v=EditorValues.Flatten(e.Read(id));v["Item"]=v["Item"]==17?18:17;e.Save(id,v);});
        yield return new("record","field item Gen7",[GameVersion.USUM],Archives,s=>{var e=new GameFieldItemsService(s);var id=e.Entries[0].Id;var v=EditorValues.Flatten(e.Read(id));v["Item"]=v["Item"]==17?18:17;e.Save(id,v);});
        yield return new("record","TM table Gen6",Gen6,f=>{ModuleChecks.CreateArchives(f);Machine6Checks.Setup(f);},s=>{var e=new GameMachine6Service(s);Toggle(e,1);});
        yield return new("record","shop slot Gen6",Gen6,f=>{ModuleChecks.CreateArchives(f);Mart6Checks.Setup(f);},s=>{var e=new GameMart6Service(s);Toggle(e,e.Entries[0].Id);});
        yield return new("record","trades Gen6",Gen6,f=>{ModuleChecks.CreateArchives(f);Trade6Checks.Setup(f);},s=>{var e=new GameTrade6Service(s);Toggle(e,1);});
        yield return new("record","tutor ORAS",[GameVersion.ORAS],f=>{ModuleChecks.CreateArchives(f);Tutor6Checks.Setup(f);},s=>{var e=new GameTutor6Service(s);Toggle(e,e.Entries[0].Id);});
        yield return new("learnset","learnset rows",[GameVersion.XY,GameVersion.USUM],Repeated,Learnset);
        yield return new("typechart","type chart",[GameVersion.XY],TypeChart6,s=>Chart(s,(17,8),(40,0)));
        yield return new("typechart","type chart",[GameVersion.USUM],TypeChart7,s=>Chart(s,(17,8)));
        yield return new("machines7","TM table Gen7",[GameVersion.SM,GameVersion.USUM],f=>HistoryCaptureChecks.SetupMachines7(f,false),s=>
        {var e=new GameMachineTutorService(s);e.Machines[2].MoveId=e.Machines[2].MoveId==1?2:1;e.SaveMachines(true);});
        yield return new("tutors7","tutor moves and prices",[GameVersion.USUM],f=>HistoryCaptureChecks.SetupMachines7(f,true),s=>
        {var e=new GameMachineTutorService(s);e.Tutors[3].Price=77;e.Tutors[5].MoveId=e.Tutors[5].MoveId==1?2:1;e.ApplyTutorEdits(e.PreviewTutorEdits());});
        foreach(var item in Prices())yield return item;
        yield return new("pickup","pickup hand item",[GameVersion.XY,GameVersion.USUM],f=>{ModuleChecks.CreateArchives(f);HistoryCaptureChecks.SetupPickup(f);},s=>
        {var e=new GamePickupService(s);var rows=e.Read();rows[1].Item=rows[1].Item==1?2:1;e.Apply(e.Preview(rows));});
        yield return new("shops6","shop draft by hand",Gen6,f=>{ModuleChecks.CreateArchives(f);Mart6Checks.Setup(f);},s=>
        {
            var e=new GameMart6Service(s);var draft=e.ReadAllItems().Select(a=>(int[])a.Clone()).ToArray();draft[1][0]=draft[1][0]==23?24:23;
            e.Apply(e.PrepareDraft(draft,Options(e,("UseChecks",1)),All(e),0));
        });
        foreach(var (version,setup) in new[]{(GameVersion.SM,(Action<Fixture>)(f=>HistoryCaptureChecks.SetupMartsSm(f))),(GameVersion.USUM,UsumShopSetup)})
            yield return new("shops7","shop slot by hand",[version],setup,s=>
            {var e=new GameMartService(s);e.RegularShops[0].Rows[0].ItemId=e.RegularShops[0].Rows[0].ItemId==31?32:31;e.BpShops[0].Rows[0].Price=3;e.Apply(e.Prepare());});
        foreach(string editor in ProfileWithoutMegasExecutor.Editors)
            yield return new(editor,"without megas · "+editor,[GameVersion.SM,GameVersion.USUM],Megas,s=>
            {
                ArchiveProjectEditor e=editor switch{nameof(GameEncounterService)=>new GameEncounterService(s),nameof(GameStaticEncounterService)=>new GameStaticEncounterService(s),_=>new GameEvolutionService(s)};
                e.Apply(e.PreviewWithoutMegas());
            },"records.without-megas");
    }

    /// <summary>«Aplicar economía» with the preset, with a price changed by hand, and the price multiplier: one edit of absolute prices.</summary>
    private static IEnumerable<Case> Prices()
    {
        yield return new(GameItemService.PriceKind,"economy preset",Every,Economy6Checks.Setup,s=>{var e=new GameItemService(s);e.Apply(e.PreviewEconomy(e.PriceRows()));});
        yield return new(GameItemService.PriceKind,"economy by hand",Every,Economy6Checks.Setup,s=>
        {
            var e=new GameItemService(s);var rows=e.PriceRows();foreach(var row in rows)row.Included=row.Id is 2 or 5 or 6;
            rows.First(r=>r.Id==2).TargetBuy=770;rows.First(r=>r.Id==5).TargetBuy=20000;rows.First(r=>r.Id==6).TargetBuy=rows.First(r=>r.Id==6).CurrentBuy;
            e.Apply(e.PreviewEconomy(rows));
        });
        yield return new(GameItemService.PriceKind,"price multiplier",Every,Economy6Checks.Setup,s=>{var e=new GameItemService(s);e.Apply(e.Preview(Options(e,("PriceScale",200)),All(e),90));});
    }
    /// <summary>Only the prices of the items.</summary>
    internal static async Task Economy(Action<bool,string> check)
    {
        using var state=new TestState();
        foreach(var item in Prices())
            foreach(var version in item.Games)
            {
                try{await Module(version,item,check);}
                catch(Exception e){check(false,version+" "+item.Label+": "+e.GetType().Name+" "+e.Message);}
            }
        await Steps(check,"Economy",EconomyHistory);
    }
    private static async Task EconomyHistory(Action<bool,string> check)
    {
        foreach(var version in Every)
        {
            string label=version+" economy: ";
            using var a=Project(version,Economy6Checks.Setup);using var b=Project(version,Economy6Checks.Setup);using var c=Project(version,Economy6Checks.Setup);
            var e=new GameItemService(Open(a));var rows=e.PriceRows();int kept=rows.First(r=>r.Included).Id;rows.First(r=>r.Id==kept).TargetBuy=rows.First(r=>r.Id==kept).CurrentBuy;
            e.Apply(e.PreviewEconomy(rows));
            var d=FromHistory(Open(a));var op=d.Operations.Single();var edits=op.Config["Edits"]!.AsArray();
            check(edits.Count==rows.Count(r=>r.Included)&&edits.Any(x=>x!["Record"]!.GetValue<int>()==kept)&&d.Coverage.Omitted.Length==0&&op.Coverage.Level=="complete"&&op.Reproduction.Potential=="exact",
                label+"the profile carries every price asked for, also the ones already in the project, and nothing is omitted");
            // Over other prices, the named ones end the same and the rest stay as the project had them.
            var other=new GameItemService(Open(b));var prices=other.PriceRows();foreach(var row in prices){row.Included=true;row.TargetBuy=60;}other.Apply(other.PreviewEconomy(prices));
            var (code,message)=await Try(d,b);var after=new GameItemService(Open(b)).PriceRows();
            check(code is null&&after.All(r=>r.CurrentBuy==(rows.First(x=>x.Id==r.Id) is {Included:true} asked?asked.TargetBuy:60)),label+"on a project with other prices ["+(code??"ran")+": "+message+"]");
            // An edit of one item afterwards keeps its place: it wins.
            Toggle(new GameItemService(Open(a)),kept,k=>k=="Price");var later=FromHistory(Open(a));
            (code,message)=await Try(later,c);
            check(code is null&&later.Operations.Length==2&&Same(Files(Open(a)),Files(Open(c))),label+"a later hand edit of the same item is applied after ["+(code??"ran")+": "+message+"]");
            foreach(int bad in new[]{15,-10,655360})
                await Refused(Configure(d,o=>o["Edits"]![0]!["Value"]=bad),version,Economy6Checks.Setup,check,label+"the price "+bad+" blocks","config-invalid");
            await Refused(Configure(d,o=>o["Edits"]!.AsArray().Add(o["Edits"]![0]!.DeepClone())),version,Economy6Checks.Setup,check,label+"a repeated item blocks","config-invalid");
            await Refused(Configure(d,o=>o["Edits"]![0]!["Record"]=4000),version,Economy6Checks.Setup,check,label+"an unknown item blocks","executor-incompatible");

            // An entry older than the description: the preset and its items, without the prices.
            using var g=Project(version,Economy6Checks.Setup);using var h=Project(version,Economy6Checks.Setup);
            var preset=new GameItemService(Open(g));preset.Apply(preset.PreviewEconomy(preset.PriceRows()));
            ProfileV2HistoryResult Older(Func<Dictionary<string,string>,Dictionary<string,string>> change)
            {
                var journal=Open(g).History.Read();
                var old=journal with {Entries=journal.Entries.Select(x=>{var p=new Dictionary<string,string>(x.Parameters);p.Remove("Prices");return x with {Parameters=change(p)};}).ToArray()};
                return ProfileV2FromHistory.Create(new(old,HistoryExtensionState.Absent,new Dictionary<Guid,HistoryExtensionEntry>(),new Dictionary<string,HistoryApplication>(),new HashSet<string>(),[]),_=>null,
                    new(new DateTime(2026,12,24,0,0,0,DateTimeKind.Utc),"Anterior",ProfileId:Guid.NewGuid(),AppVersion:"1.1.0-preview.11"));
            }
            var rebuilt=Older(p=>p).Document;
            (code,message)=await Try(rebuilt,h);
            check(code is null&&Same(Files(Open(g)),Files(Open(h))),label+"an older entry gives its preset back ["+(code??"ran")+": "+message+"]");
            check(rebuilt.Operations.Single() is {Coverage:{Level:"partial",Omitted.Length:1},Reproduction.Potential:"rules"}&&rebuilt.Coverage.Omitted.Length==0,label+"and says that a price changed by hand was not recorded");
            foreach(var (name,change) in new (string,Func<Dictionary<string,string>,Dictionary<string,string>>)[]{("an item outside the preset",p=>{p["Scope"]+=","+rows.First(r=>!r.Included).Id;return p;}),("an unknown preset",p=>{p["Preset"]="Otro";return p;})})
            {
                string? refused=null;try{Older(change);}catch(ProfileV2Exception x){refused=x.Code;}
                check(refused=="history-nothing-portable",label+"an older entry with "+name+" is not invented ["+refused+"]");
            }
        }
    }

    internal static async Task Run(Action<bool,string> check,string? part=null)
    {
        using var state=new TestState();
        GameVersion[] versions=[GameVersion.XY,GameVersion.ORAS,GameVersion.SM,GameVersion.USUM];
        if(part is not (null or "shared" or "rules" or "owned")&&!versions.Any(v=>v.ToString()==part))throw new ArgumentException("Parte desconocida: "+part);
        bool In(string name)=>part is null||part==name;
        if(In("shared")){Registry(check);await Steps(check,"Economy",EconomyHistory);}
        foreach(var item in Cases())
            foreach(var version in item.Games.Where(v=>In(v.ToString())))
            {
                try{await Module(version,item,check);}
                catch(Exception e){check(false,version+" "+item.Label+": "+e.GetType().Name+" "+e.Message);}
            }
        if(In("shared"))
        {
            await Steps(check,"Scopes",Scopes);
            await Steps(check,"Random then manual",RandomThenManual);
            await Steps(check,"Independence",Independence);
            await Steps(check,"Other seed",OtherSeed);
            await Steps(check,"Consecutive",Consecutive);
            await Steps(check,"Missing",Missing);
        }
        if(In("rules"))
        {
            await Steps(check,"Families",Families);
            await Steps(check,"CRO",Cro);
            await Steps(check,"Code names",Names);
            await Steps(check,"Flags",Flags);
            await Steps(check,"Mixed",Mixed);
            await Steps(check,"Declared",Declared);
        }
        if(In("owned"))
        {
            await Steps(check,"Pending",Pending);
            await Steps(check,"Owned",Owned);
        }
    }
    /// <summary>Only the review checks (R01–R03, R02.1, R02.2): the editor cases and the rest are left to the whole suite.</summary>
    internal static async Task Review(Action<bool,string> check)
    {
        using var state=new TestState();
        await Steps(check,"Declared",Declared);
        await Steps(check,"Pending",Pending);
        await Steps(check,"Owned",Owned);
    }
    private static async Task Steps(Action<bool,string> check,string label,Func<Action<bool,string>,Task> run)
    {
        try{await run(check);}catch(Exception e){check(false,label+": "+e.GetType().Name+" "+e.Message);}
    }

    internal static void Registry(Action<bool,string> check)
    {
        check(Profile3dsManual.Types.All(t=>ProfileExecutorRegistry.Default.Find(t) is Profile3dsExecutor&&ProfileOperationRegistry.Default.Find(t) is {Executable:true})&&
              Profile3dsManual.All().SelectMany(e=>e.Types).Order(StringComparer.Ordinal).SequenceEqual(Profile3dsManual.Types.Order(StringComparer.Ordinal)),"Registry_EveryD1TypeHasOneExecutor");
        string[] later=["template.stats","patch.cro-recipes"];
        check(later.All(t=>ProfileExecutorRegistry.Default.Find(t) is null&&ProfileOperationRegistry.Default.Find(t) is {Executable:false}),"Registry_StatsD3D4StayWithoutExecutor");
        check(ProfileOperationRegistry.Default.Find("records.without-megas")!.Families.SetEquals(["SM","USUM"])&&ProfileOperationRegistry.Default.Find("record.edit")!.Families.Count==4,
            "Registry_FamiliesFollowTheEditors");
        check(!ProfileRecordEditExecutor.Editors.Contains(nameof(GameBattleFacilityService))&&!ProfileRecordEditExecutor.Editors.Intersect(HistoryManualCapture.Native).Any(),
            "Registry_FacilitiesAndNativeMechanicsAreNotManualEdits");
    }

    private static async Task Module(GameVersion version,Case item,Action<bool,string> check)
    {
        string label=version+" "+item.Label+": ";
        using var a=Project(version,item.Setup);using var b=Project(version,item.Setup);using var c=Project(version,item.Setup);
        int earlier=Records(Open(a)).Length;
        var original=Files(Open(a));
        item.Apply(Open(a));
        var edited=Files(Open(a));var records=Records(Open(a));
        check(!Same(original,edited)&&records.Length==earlier+1&&records[^1].Type==item.Type&&(item.Type!="record.edit"||records[^1].Config["Kind"]?.GetValue<string>()==item.Kind),
            label+"the editor records the variant ["+records.LastOrDefault()?.Type+" "+records.LastOrDefault()?.Config["Kind"]+"]");
        var reference=records[^1];
        var full=FromHistory(Open(a));var op=full.Operations[^1];
        var d=With(full,op with {After=[]});
        bool structural=item.Type=="record.edit"&&HistoryManualCapture.Structural(op.Config);
        // The contract decides which conditions travel as conditions: structural ones keep the records, the others carry them as evidence.
        check(item.Type!="record.edit"||(structural?op.Preconditions.Length>0&&(op.Inputs??[]).All(i=>i.Kind=="file"):op.Preconditions.All(p=>p.Kind=="operation")&&(op.Inputs??[]).Any(i=>i.Kind is "record" or "file")),
            label+(structural?"its record conditions stay in the profile":"its record fingerprints are inputs, not conditions"));
        var target=Open(b);var outer=SeedIntegrationChecks.Perturb();
        var plan=ProfileRunner.Plan(d,target,new());
        check(plan.Executable&&Same(original,Files(target)),label+"the profile of that history plans without writing"+Why(plan));
        if(!plan.Executable)return;
        var report=await ProfileRunner.ExecuteAsync(plan,target);
        check(Same(edited,Files(Open(b))),label+"the profile writes the same bytes as the editor"+Differs(edited,Files(Open(b))));
        check(SeedIntegrationChecks.Untouched(outer),label+"the outer generator and static states come back untouched");
        var record=Records(Open(b))[^1];
        check(record.Type==item.Type&&ProfileEquivalence.Difference(item.Type,reference.Config,record.Config,new Dictionary<string,byte[]>(),new Dictionary<string,byte[]>(),op.Cro?.Mode) is null&&record.Rng is null&&
              record.Config["Classification"]?.ToJsonString()==reference.Config["Classification"]?.ToJsonString(),label+"Historial V3 records the same edit, without a seed, with its classification");
        check(ProfileOperationRegistry.Rank(report.Potential)<=ProfileOperationRegistry.Rank(op.Reproduction.Potential)&&!report.Verified&&record.Reproduction.Verified is null,
              label+"running it never raises the reproduction or verifies it");
        var rebuilt=FromHistory(Open(b));var again=rebuilt.Operations[^1];
        check(again.Id==op.Id&&again.Rng.Mode==ProfileOperationRegistry.RngNone&&again.Cro?.Mode==op.Cro?.Mode&&again.Preconditions.Length==op.Preconditions.Length,
              label+"the rebuilt profile keeps identity, no seed, CRO mode and conditions");
        var (code,message)=await Try(With(rebuilt,again with {After=[]}),c);
        check(code is null&&Same(edited,Files(Open(c))),label+"the rebuilt profile gives the same bytes again ["+(code??"ran")+": "+message+"]");

        // Strict configuration: nothing unknown is ignored and nothing missing is filled in.
        await Refused(Configure(d,o=>o["Surprise"]=1),version,item.Setup,check,label+"an unknown option blocks","config-invalid");
        string? removed=op.Config.Select(p=>p.Key).FirstOrDefault(k=>k is not ("CroIntegrity" or "Classification" or "RequiresPreconditions" or "AfterRandom" or "SynchronizeDescriptions" or
            "ManualBeforeRules" or "FixedPrices" or "CustomPool" or "Banned" or "SinglePurchaseExempt"));
        if(removed is not null)await Refused(Configure(d,o=>o.Remove(removed)),version,item.Setup,check,label+"a missing «"+removed+"» blocks","config-invalid","executor-incompatible");
        if(!structural||item.Type!="record.edit")return;
        // Relative edits: without their conditions, relabelled as absolute, or with a wrong one, nothing is written.
        var bare=With(full,op with {After=[],Preconditions=op.Preconditions.Where(p=>p.Kind=="operation").ToArray()});
        await Refused(bare,version,item.Setup,check,label+"without its record conditions it is refused","precondition-missing");
        await Refused(Configure(bare,o=>
        {
            // The classification lives where the editor puts it: on the hand steps of a shop draft, on the edit otherwise.
            var blocks=o["Steps"] is JsonArray steps?steps.OfType<JsonObject>().Where(x=>x["Action"]?.GetValue<string>()=="manual").ToArray():o["ManualBeforeRules"] is JsonObject m?[m]:[o];
            foreach(var block in blocks){block["Classification"]="absolute";block["RequiresPreconditions"]=false;block.Remove("AfterRandom");}
        }),version,item.Setup,check,label+"relabelling it as absolute does not drop them","precondition-missing");
        var wrong=With(full,op with {After=[],Preconditions=op.Preconditions.Select(p=>p.Kind=="record"?p with {Sha256=new string('A',64)}:p).ToArray()});
        await Refused(wrong,version,item.Setup,check,label+"a wrong record condition blocks before writing","precondition-failed");
    }

    // ---- P1.4-D1 evidence: the randomizations that write only their scope --------------------------------------------------------

    private static async Task Scopes(Action<bool,string> check)
    {
        // XY and USUM; evolutions only in XY: their randomizer does not finish on the small synthetic ORAS and USUM tables.
        foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})
        {
            using var f=Project(version,Archives);var s=Open(f);
            Dictionary<int,string> Moves(){var service=new GameMoveService(Open(f));return Enumerable.Range(1,20).ToDictionary(i=>i,i=>JsonSerializer.Serialize(service.Read(i)));}
            var moves=Moves();
            var m=new GameMoveService(s);m.ApplyMovePreview(m.PreviewMoves(BatchAction.MoveRandomize,new BatchSettings{MoveTypes=true,MoveCategories=true},[3,4],Seed(60)));
            var after=Moves();
            check(moves.Where(p=>p.Key is not (3 or 4)).All(p=>after[p.Key]==p.Value)&&moves.Where(p=>p.Key is 3 or 4).Any(p=>after[p.Key]!=p.Value),
                version+" scopes: a move randomization writes only its scope");
            foreach(var (name,make,run) in new (string,Func<GameProjectSession,ArchiveProjectEditor>,Func<ArchiveProjectEditor,int[],EditorProposal>)[]
                {("evolutions",x=>new GameEvolutionService(x),(e,scope)=>((GameEvolutionService)e).Preview(Options(e,("Operation",1)),scope,Seed(61))),
                 ("egg moves",x=>new GameEggMoveService(x),(e,scope)=>((GameEggMoveService)e).Preview(Options(e,("Count",5)),scope,Seed(61)))})
            {
                if(name=="evolutions"&&version!=GameVersion.XY)continue;
                var editor=make(Open(f));var ids=All(editor);var scope=ids.Skip(1).Take(2).ToArray();
                Dictionary<int,string> Read(){var reader=make(Open(f));return ids.ToDictionary(id=>id,id=>JsonSerializer.Serialize(EditorValues.Flatten(reader.Read(id))));}
                var before=Read();
                editor.Apply(run(editor,scope));
                var later=Read();
                check(ids.Where(id=>!scope.Contains(id)).All(id=>later[id]==before[id])&&scope.Any(id=>later[id]!=before[id]),
                    version+" scopes: a randomization of "+name+" writes only its scope");
            }
        }
        await Task.CompletedTask;
    }

    // ---- a randomization followed by a manual edit ----------------------------------------------------------------------------

    private static void RandomMoves(GameProjectSession s,int seed,params int[] scope)
    {
        var m=new GameMoveService(s);
        m.ApplyMovePreview(m.PreviewMoves(BatchAction.MoveRandomize,new BatchSettings{MoveTypes=true,MoveCategories=true},scope.Length>0?scope:m.Entries.Select(e=>e.Id).ToArray(),Seed(seed)));
    }
    private static void EditPp(GameProjectSession s,int id){var m=new GameMoveService(s);var v=m.Read(id);m.Save(id,v with{PP=v.PP==15?20:15});}

    private static async Task RandomThenManual(Action<bool,string> check)
    {
        foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})
        {
            string label=version+" random then manual: ";
            using var a=Project(version,Archives);using var b=Project(version,Archives);using var c=Project(version,Archives);
            RandomMoves(Open(a),70);EditPp(Open(a),9);
            var captured=Records(Open(a));
            check(captured[^1].Config["Classification"]!.GetValue<string>()=="after-random"&&captured[^1].Config["AfterRandom"]!.AsArray().Single()!.GetValue<string>()==captured[^2].InstanceId,
                label+"the editor records the edit after the randomization it depends on");
            var d=FromHistory(Open(a));
            check(d.Operations.Length==2&&d.Operations[1].After.Contains(d.Operations[0].Id)&&d.Operations[1].Preconditions.Length==0,label+"the profile keeps the order and no record condition");
            var (code,message)=await Try(d,b);
            check(code is null&&Same(Files(Open(a)),Files(Open(b))),label+"the same bytes as the editor ["+(code??"ran")+": "+message+"]"+Differs(Files(Open(a)),Files(Open(b))));
            var record=Records(Open(b))[^1];
            check(record.Config["Classification"]!.GetValue<string>()=="after-random"&&record.Config["AfterRandom"]!.AsArray().Single()!.GetValue<string>()==d.Operations[0].Id,
                label+"the record names the randomization of its own application, by its operation");
            var rebuilt=FromHistory(Open(b));
            check(rebuilt.Operations[1].After.Contains(rebuilt.Operations[0].Id)&&rebuilt.Operations[1].Id==d.Operations[1].Id,label+"the rebuilt profile keeps that relation");
            (code,message)=await Try(rebuilt,c);
            check(code is null&&Same(Files(Open(a)),Files(Open(c))),label+"and runs to the same bytes ["+(code??"ran")+": "+message+"]");
            // Only the edit, on a project without the randomization: nothing points to an instance it does not have.
            using var e=Project(version,Archives);
            (code,message)=await Try(With(d,d.Operations[1] with {After=[]}),e);
            var alone=Records(Open(e))[^1];
            check(code is null&&alone.Config["Classification"]!.GetValue<string>()=="absolute"&&alone.Config["AfterRandom"] is null,label+"alone it is recorded as what it was: absolute ["+(code??"ran")+"]");
        }
    }

    private static async Task Independence(Action<bool,string> check)
    {
        foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})
        {
            string label=version+" independence: ";
            using var a=Project(version,Archives);
            RandomMoves(Open(a),71,1,2,3);EditPp(Open(a),9);EditPp(Open(a),2);
            var captured=Records(Open(a));
            check(captured[^2].Config["Classification"]!.GetValue<string>()=="absolute"&&captured[^2].Config["AfterRandom"] is null,label+"an edit of a record the randomization did not write is not after it");
            check(captured[^1].Config["Classification"]!.GetValue<string>()=="after-random",label+"an edit of a written record is");
            using var b=Project(version,Archives);var d=FromHistory(Open(a));
            var (code,message)=await Try(d,b);var ran=Records(Open(b));
            check(code is null&&Same(Files(Open(a)),Files(Open(b)))&&ran[^2].Config["Classification"]!.GetValue<string>()=="absolute"&&ran[^1].Config["AfterRandom"]!.AsArray().Count==1,
                label+"the run recomputes the same relations ["+(code??"ran")+": "+message+"]");
            // An evolution randomization of every record: no proof, so the file decides (XY: see Scopes).
            if(version!=GameVersion.XY)continue;
            using var g=Project(version,Archives);
            var ev=new GameEvolutionService(Open(g));ev.Apply(ev.Preview(Options(ev,("Operation",1)),All(ev),Seed(72)));
            var evo=new GameEvolutionService(Open(g));Toggle(evo,All(evo)[^1],k=>k.EndsWith("Level",StringComparison.Ordinal)||k.EndsWith("Method",StringComparison.Ordinal));
            check(Records(Open(g))[^1].Config["Classification"]!.GetValue<string>()=="after-random",label+"without a scope that excludes it, the edit stays after the randomization");
        }
    }

    private static async Task OtherSeed(Action<bool,string> check)
    {
        foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})
        {
            string label=version+" another seed: ";
            using var a=Project(version,Archives);using var b=Project(version,Archives);using var c=Project(version,Archives);
            RandomMoves(Open(a),73);EditPp(Open(a),9);
            RandomMoves(Open(c),74);
            var edit=FromHistory(Open(a)).Operations[1];var random=FromHistory(Open(c)).Operations[0] with {After=[]};
            var d=With(FromHistory(Open(c)),random,Moved(edit,random));
            var plan=ProfileRunner.Plan(d,Open(b),new());
            check(plan.Executable&&plan.InputsMatch.GetValueOrDefault(edit.Id) is not true,label+"it plans, and its inputs are not credited as the recorded ones"+Why(plan));
            if(!plan.Executable)continue;
            await ProfileRunner.ExecuteAsync(plan,Open(b));
            EditPp(Open(c),9);
            check(Same(Files(Open(b)),Files(Open(c))),label+"the edit keeps the new random values it did not name"+Differs(Files(Open(b)),Files(Open(c))));
            // A relative edit needs the records it was made over: over another result it is refused, writing nothing.
            using var r=Project(version,Repeated);using var s2=Project(version,Repeated);using var t=Project(version,Repeated);
            var l=new GameLevelUpService(Open(r));l.ApplyRandomization(l.PrepareSeededRandomization(new(false,false,50,true,12,true,false,79,false),Seed(75)));Learnset(Open(r));
            var lt=new GameLevelUpService(Open(t));lt.ApplyRandomization(lt.PrepareSeededRandomization(new(false,false,50,true,12,true,false,79,false),Seed(76)));
            var learn=FromHistory(Open(r)).Operations[^1];var other=FromHistory(Open(t)).Operations[^1] with {After=[]};
            check(learn.Preconditions.Any(p=>p.Kind=="record"),label+"a learnset edit after a randomization keeps its record condition");
            var before=Files(Open(s2));string journal=HistorySha(Open(s2));
            var (code,message)=await Try(With(FromHistory(Open(t)),other,Moved(learn,other)),s2);
            check(code=="precondition-failed"&&Same(before,Files(Open(s2)))&&journal==HistorySha(Open(s2)),label+"a relative edit over another random result is refused ["+(code??"ran")+": "+message+"]");
        }
    }

    /// <summary>An edit taken from one profile and placed after the randomization of another: it keeps its own conditions, not the other's ids.</summary>
    private static ProfileV2Operation Moved(ProfileV2Operation edit,ProfileV2Operation random)=>edit with
    {
        After=[random.Id],DependsOn=null,Config=Mutate(edit.Config,c=>c.Remove("AfterRandom")),Preconditions=edit.Preconditions.Where(p=>p.Kind!="operation").ToArray(),Inputs=edit.Inputs?.Where(p=>p.Kind!="operation").ToArray(),
    };

    private static async Task Consecutive(Action<bool,string> check)
    {
        foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})
        {
            string label=version+" consecutive edits: ";
            using var a=Project(version,Archives);using var b=Project(version,Archives);
            var m=new GameMoveService(Open(a));var v=m.Read(9);m.Save(9,v with{Power=v.Power==44?45:44});
            m=new GameMoveService(Open(a));v=m.Read(9);m.Save(9,v with{PP=v.PP==15?20:15,Power=v.Power+1});
            var t=new GameTrainerService(Open(a));var tv=EditorValues.Flatten(t.Read(1));tv["P0.Level"]=40;t.Save(1,tv);
            t=new GameTrainerService(Open(a));tv=EditorValues.Flatten(t.Read(1));tv["P0.Level"]=41;tv["P1.Level"]=42;t.Save(1,tv);
            var d=FromHistory(Open(a));
            check(d.Operations.Length==4&&d.Operations[1].After.Contains(d.Operations[0].Id)&&d.Operations[3].After.Contains(d.Operations[2].Id),label+"each edit is ordered after the previous one");
            var (code,message)=await Try(d,b);
            check(code is null&&Same(Files(Open(a)),Files(Open(b))),label+"the same bytes ["+(code??"ran")+": "+message+"]"+Differs(Files(Open(a)),Files(Open(b))));
        }
    }

    private static async Task Missing(Action<bool,string> check)
    {
        var version=GameVersion.XY;
        using var a=Project(version,Archives);
        var t=new GameTrainerService(Open(a));var tv=EditorValues.Flatten(t.Read(1));tv["P0.Level"]=40;t.Save(1,tv);
        var m=new GameMoveService(Open(a));var v=m.Read(9);m.Save(9,v with{Power=v.Power==44?45:44});
        var full=FromHistory(Open(a));var trainer=With(full,full.Operations[0]);var move=With(full,full.Operations[1] with {After=[]});
        await Refused(Configure(trainer,o=>o["Record"]=60000),version,Archives,check,"Missing: a record the editor does not have","executor-incompatible");
        await Refused(Configure(trainer,o=>o["Edits"]![0]!["Field"]="P0.Nothing"),version,Archives,check,"Missing: a field the record does not have","executor-incompatible");
        await Refused(Configure(move,o=>o["Edits"]![0]!["Field"]="Nothing"),version,Archives,check,"Missing: a move field that does not exist","executor-incompatible");
        await Refused(Configure(trainer,o=>o["Editor"]="GameNothingService"),version,Archives,check,"Missing: an arbitrary editor is never instantiated","config-invalid");
        await Refused(Configure(trainer,o=>o["Editor"]=nameof(GameBattleFacilityService)),version,Archives,check,"Missing: the facility editor is blocked without its title","config-invalid");
        await Refused(Configure(trainer,o=>o["Editor"]=nameof(GameOPowerService)),version,Archives,check,"Missing: a native mechanic is not a manual edit","config-invalid");
        await Refused(Configure(trainer,o=>o["Kind"]="unknown"),version,Archives,check,"Missing: an unknown kind is never guessed","config-invalid");
        await Refused(Configure(move,o=>o["Edits"]![0]!["Value"]=100000),version,Archives,check,"Missing: an out of range value fails without writing","executor-incompatible");
        // An older learnset capture without the order of its rows is blocked, not reordered by guess.
        using var r=Project(version,Repeated);Learnset(Open(r));var learn=FromHistory(Open(r));
        await Refused(Configure(With(learn,learn.Operations[^1] with {After=[]}),o=>o["Reordered"]=null),version,Repeated,check,"Missing: a learnset without its recorded order","config-invalid");
    }

    private static async Task Families(Action<bool,string> check)
    {
        using var a=Project(GameVersion.USUM,Megas);
        var e=new GameStaticEncounterService(Open(a));e.Apply(e.PreviewWithoutMegas());
        var d=FromHistory(Open(a));var op=d.Operations[^1];
        using var x=Project(GameVersion.XY,Archives);
        var xy=d with {Target=d.Target with {Family="XY",Generation=6,Games=ProfileV2.Platforms["3ds"]["XY"].Games}};
        string? refused=null;
        try{var plan=ProfileRunner.Plan(Reseal(With(xy,op with {After=[]})),Open(x),new());refused=plan.Executable?null:plan.Problems[0].Code;}
        catch(ProfileV2Exception error){refused=error.Code;}
        check(refused is "family-incompatible" or "executor-incompatible"&&Records(Open(x)).Length==0,"Families: «quitar formas Mega» does not exist in XY, the profile is refused when read ["+refused+"]");
        // A Gen7 TM edit on an XY project: the configuration is of another family.
        using var m=Project(GameVersion.USUM,f=>HistoryCaptureChecks.SetupMachines7(f,false));
        var service=new GameMachineTutorService(Open(m));service.Machines[2].MoveId=service.Machines[2].MoveId==1?2:1;service.SaveMachines(true);
        var tm=FromHistory(Open(m)).Operations[^1];
        // Without its game requirement (a hand-made profile), the executor still refuses it.
        var other=Reseal(With(xy,tm with {After=[],Requires=tm.Requires.Where(r=>!r.StartsWith("game:",StringComparison.Ordinal)).ToArray()}));
        var (code,_)=await Try(other,x);
        check(code=="executor-incompatible","Families: a Gen7 TM edit is incompatible with XY ["+code+"]");
    }

    private static async Task Cro(Action<bool,string> check)
    {
        foreach(var version in Gen6)
        {
            Action<Fixture> setup=f=>{ModuleChecks.CreateArchives(f);HistoryCaptureChecks.SetupStatics6(f);};
            string label=version+" CRO static record: ";
            using var preventive=Project(version,setup);using var legacy=Project(version,setup);
            void Edit(GameProjectSession s){var e=new GameStaticEncounter6Service(s);Toggle(e,e.Entries[0].Id,k=>k.EndsWith("Level",StringComparison.Ordinal));}
            Edit(Open(preventive));using(CroPreventiveIntegrity.Use(CroIntegrityMode.Legacy))Edit(Open(legacy));
            foreach(var (source,name) in new[]{(preventive,"preventive"),(legacy,"legacy")})
            {
                var d=FromHistory(Open(source));var op=d.Operations[^1];
                using var b=Project(version,setup);
                var (code,message)=await Try(With(d,op with {After=[]}),b);
                check(code is null&&Same(Files(Open(source)),Files(Open(b))),label+name+" runs as the editor saved it ["+(code??"ran")+": "+message+"]"+Differs(Files(Open(source)),Files(Open(b))));
                var rebuilt=FromHistory(Open(b)).Operations[^1];
                check(rebuilt.Cro?.Mode==op.Cro?.Mode,label+name+" survives the history ["+op.Cro?.Mode+" → "+rebuilt.Cro?.Mode+"]");
            }
            // A type chart writes its CRO with the legacy repair only: a preventive mode would be ignored, so it is refused.
            if(version!=GameVersion.XY)continue;
            using var chart=Project(version,TypeChart6);Chart(Open(chart),(5,8));
            var typed=FromHistory(Open(chart));var cell=typed.Operations[^1];
            await Refused(With(typed,cell with {After=[],Cro=new(ProfileV2.CroScheme,CroPreventiveIntegrity.Preventive)}),version,TypeChart6,check,version+" CRO: a type chart refuses the preventive mode","executor-incompatible");
        }
    }

    private static async Task Names(Action<bool,string> check)
    {
        // ExeFS code under either name: the edit runs on the name the project has.
        foreach(var (a,b) in new[]{(true,true),(true,false),(false,true)})
        {
            Action<Fixture> setup=f=>{ModuleChecks.CreateArchives(f);Trade6Checks.Setup(f);};
            string label="Code names ["+(a?".code.bin":"code.bin")+" → "+(b?".code.bin":"code.bin")+"]: ";
            using var one=Project(GameVersion.XY,setup,a);using var two=Project(GameVersion.XY,setup,b);
            var e=new GameTrade6Service(Open(one));Toggle(e,1);
            var d=FromHistory(Open(one));var op=d.Operations[^1];
            var (code,message)=await Try(With(d,op with {After=[]}),two);
            check(code is null&&Same(Norm(Files(Open(one))),Norm(Files(Open(two))))&&CodeFiles(Open(two))==1&&
                  File.Exists(Path.Combine(two.Game.ExeFS,b?".code.bin":"code.bin")),label+"the same bytes under the project's own name ["+(code??"ran")+": "+message+"]");
        }
        using var usum=Project(GameVersion.USUM,TypeChart7,true);using var plain=Project(GameVersion.USUM,TypeChart7,false);
        Chart(Open(usum),(3,0));var chart=FromHistory(Open(usum));
        var (c2,m2)=await Try(With(chart,chart.Operations[^1] with {After=[]}),plain);
        check(c2 is null&&Same(Norm(Files(Open(usum))),Norm(Files(Open(plain)))),"Code names: a Gen7 type chart from .code.bin runs on code.bin ["+(c2??"ran")+": "+m2+"]");
    }

    /// <summary>
    /// Compatibility bits: no editor captures them today (the compatibility editors record their own operations), so the kind is
    /// described from its own manual scope: the shape a capture would have.
    /// </summary>
    private static async Task Flags(Action<bool,string> check)
    {
        using var a=Project(GameVersion.XY,Archives);using var b=Project(GameVersion.XY,Archives);
        var s=Open(a);string path=Path.Combine(s.GameConfiguration.RomFS,s.GameConfiguration.GetGARCFileName("personal"));
        byte[] raw=File.ReadAllBytes(path);var records=new pk3DS.Core.CTR.GARC.MemGARC(raw).Files;
        var bits=new JsonArray(new JsonObject{["Id"]=2,["Size"]=records[2].Length,["Offset"]=0x28,["Mask"]=1|4,["Bits"]=(records[2][0x28]&1)^1|4});
        byte[] output=ManualOperations.PersonalFlags(s,raw,records,bits);
        using(ManualOperationScope.Flags(raw,output,"test"))s.History.Commit([new FileChange(path,raw,output)],"MT y tutores","Compatibilidades",[]);
        var captured=Records(Open(a))[^1];
        check(captured.Type=="record.edit"&&captured.Config["Kind"]!.GetValue<string>()=="personal-flags"&&captured.Config["Classification"]!.GetValue<string>()=="relative","Flags: a compatibility scope is a relative manual edit");
        var d=FromHistory(Open(a));
        var (code,message)=await Try(With(d,d.Operations[^1] with {After=[]}),b);
        check(code is null&&Same(Files(Open(a)),Files(Open(b))),"Flags: the bits and nothing else ["+(code??"ran")+": "+message+"]");
    }

    // ---- a profile with the legacy engine, C3, C4 and D1 ----------------------------------------------------------------------

    /// <summary>The fixture of the mixed profile: archives, the Pickup tables and the repeated learnset.</summary>
    internal static void MixedSetup(Fixture f){ModuleChecks.CreateArchives(f);HistoryCaptureChecks.SetupPickup(f);Repeated(f);}

    /// <summary>
    /// The editors of the mixed profile (legacy block, C3, C4 and D1), then <paramref name="extra"/> (P1.4-D2 adds its templates there).
    /// Returns the profile of the history and the one that is carried: the fixture's own edit is already in every copy.
    /// </summary>
    internal static async Task<(ProfileV2Document Full,ProfileV2Document Carried)> MixedEditors(Fixture a,Action<GameProjectSession>? extra=null)
    {
        var version=GameVersion.XY;
        var recipe=GlobalTemplateDocument.Empty(version.ToString(),a.Game.Generation);
        NativeMasterBatchBridge.Capture(recipe,new MasterBatchState(BatchAction.PersonalRandomize,new(){Abilities=true},0),a.Game.Generation);
        recipe.SetSection("Actions",new JsonArray(new JsonObject{["Id"]="personal.randomize",["Parameters"]=new JsonObject()}));
        var application=new GlobalTemplateApplication(Open(a));
        using(var preview=await application.PreviewAsync(recipe))application.Apply(preview);
        var egg=new GameEggMoveService(Open(a));egg.Apply(egg.Preview(Options(egg,("Count",5)),All(egg),Seed(80)));
        var pickup=new GamePickupService(Open(a));pickup.Apply(pickup.Preview(pickup.Randomize(pickup.Read(),Seed(81))));
        RandomMoves(Open(a),82);EditPp(Open(a),9);
        int index=Open(a).Entries.First().Index;var p=Open(a);var v=p.ReadPersonal(index);p.SavePersonal(index,v with{Speed=v.Speed==50?51:50});
        Learnset(Open(a));
        extra?.Invoke(Open(a));
        var d=FromHistory(Open(a));
        string setupId=d.Operations[0].Id,setupInstance=Records(Open(a))[0].InstanceId;
        var carried=With(d,d.Operations.Skip(1).Select(o=>o with {After=o.After.Where(x=>x!=setupId).ToArray(),DependsOn=o.DependsOn?.Where(x=>x!=setupId).ToArray() is {Length:>0} k?k:null,
            Preconditions=o.Preconditions.Where(x=>!(x.Kind=="operation"&&x.Ref==setupInstance)).ToArray()}).ToArray());
        return (d,carried);
    }

    private static async Task Mixed(Action<bool,string> check)
    {
        var version=GameVersion.XY;
        string label="Mixed: ";
        using var a=Project(version,MixedSetup);using var b=Project(version,MixedSetup);
        var original=Files(Open(a));
        var (full,carried)=await MixedEditors(a);
        var d=full;
        check(d.Operations.Select(o=>o.Type).SequenceEqual(["record.edit",ProfileOperationRegistry.LegacyBlock,"egg-moves.randomize","pickup.randomize","moves.randomize","record.edit","record.edit","record.edit"]),
            label+"a legacy block, C3, C4 and D1 in one profile ["+string.Join(",",d.Operations.Select(o=>o.Type))+"]");
        // The first one is the learnset the fixture saves with its editor.
        var pokemon=d.Operations[6];
        check(pokemon.Config["Classification"]!.GetValue<string>()=="after-random"&&pokemon.After.Contains(d.Operations[1].Id)&&pokemon.Preconditions.All(x=>x.Kind=="operation"),
            label+"a Pokémon edit after the legacy randomization keeps its order, without a fictitious record condition");
        // The fixture's own edit is already in every copy: the profile carries the rest.
        d=carried;
        var plan=ProfileRunner.Plan(d,Open(b),new());
        check(plan.Executable,label+"it plans"+Why(plan));
        if(!plan.Executable)return;
        var report=await ProfileRunner.ExecuteAsync(plan,Open(b));
        check(Same(Files(Open(a)),Files(Open(b))),label+"the same bytes as the editors"+Differs(Files(Open(a)),Files(Open(b))));
        var applied=Files(Open(b));
        ProfileRunner.Undo(Open(b),report.ApplicationId);
        check(Same(original,Files(Open(b)))&&Records(Open(b)).Length==1,label+"undo restores the whole application (only the fixture's edit stays)");
        ProfileRunner.Redo(Open(b),report.ApplicationId);
        check(Same(applied,Files(Open(b)))&&Records(Open(b)).Length==d.Operations.Length+1,label+"redo brings it back");
        // A failure in the last operation leaves nothing behind.
        using var g=Project(version,MixedSetup);var before=Files(Open(g));string journal=HistorySha(Open(g));
        var broken=d.Operations.Select((o,i)=>i==d.Operations.Length-1?o with {Config=Mutate(o.Config,c=>c["Removed"]![0]!["Move"]=999)}:o).ToArray();
        var failed=await Try(With(d,broken),g);
        check(failed.Code is "executor-incompatible" or "precondition-failed"&&Same(before,Files(Open(g)))&&journal==HistorySha(Open(g)),label+"a failure in the last operation writes nothing ["+failed.Code+": "+failed.Message+"]");
    }
    private static JsonObject Mutate(JsonObject config,Action<JsonObject> edit){var copy=(JsonObject)config.DeepClone();edit(copy);return copy;}

    // ---- R01: a condition the profile declares survives the history; an editor's fingerprint stays evidence ------------------------

    private static async Task Declared(Action<bool,string> check)
    {
        foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})
        {
            string label=version+" declared condition: ";
            using var a=Project(version,Archives);using var b=Project(version,Archives);using var c=Project(version,Archives);using var g=Project(version,Archives);
            var m=new GameMoveService(Open(a));var v=m.Read(9);m.Save(9,v with{Power=v.Power==44?45:44});
            var d=FromHistory(Open(a));var op=d.Operations[^1];
            var fingerprint=(op.Inputs??[]).First(i=>i.Kind=="record");
            check(op.Preconditions.All(p=>p.Kind=="operation"),label+"the editor's fingerprint is evidence, not a condition");
            // The edit, with that fingerprint declared as a condition by the profile.
            var declared=With(d,op with {After=[],Preconditions=[..op.Preconditions,fingerprint]});
            var (code,message)=await Try(declared,b);
            var record=Records(Open(b))[^1];
            check(code is null&&record.Mandatory is [var kept]&&kept==fingerprint,label+"the record keeps it as mandatory ["+(code??"ran")+": "+message+"]");
            var rebuilt=FromHistory(Open(b)).Operations[^1];
            check(rebuilt.Preconditions.Contains(fingerprint)&&!(rebuilt.Inputs??[]).Any(i=>i.Ref==fingerprint.Ref&&i.Kind=="record"),label+"the rebuilt profile keeps it as a condition");
            // On a project whose record differs, the rebuilt profile is refused without writing.
            var other=new GameMoveService(Open(c));var w=other.Read(9);other.Save(9,w with{Power=w.Power+7,PP=w.PP==15?20:15});
            var before=Files(Open(c));string journal=HistorySha(Open(c));
            (code,message)=await Try(With(FromHistory(Open(b)),rebuilt with {After=[]}),c);
            check(code=="precondition-failed"&&Same(before,Files(Open(c)))&&journal==HistorySha(Open(c)),label+"it blocks where it does not hold, without changes ["+(code??"ran")+"]");
            // The plain profile of the editor (fingerprint only) applies on that other result, and keeps it evidence after its run.
            var g0=new GameMoveService(Open(g));var x=g0.Read(9);g0.Save(9,x with{Power=x.Power+7,PP=x.PP==15?20:15});
            (code,message)=await Try(With(d,op with {After=[]}),g);
            var plain=Records(Open(g))[^1];
            check(code is null&&plain.Mandatory is null&&FromHistory(Open(g)).Operations[^1].Preconditions.All(p=>p.Kind=="operation"),
                label+"an ordinary fingerprint stays evidence and applies over another result ["+(code??"ran")+": "+message+"]");
        }
    }

    // ---- R02: a pending save is refused, never recovered, while a manual edit runs ----------------------------------------------

    private static async Task Pending(Action<bool,string> check)
    {
        // A save interrupted at each point of the run, up to the transaction: refused, never recovered, nothing written.
        foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})
            foreach(string at in new[]{"replanned","staged","unit","verified","before-commit"})
            {
                using var a=Project(version,Archives);using var b=Project(version,Archives);
                var m=new GameMoveService(Open(a));var v=m.Read(9);m.Save(9,v with{Power=v.Power==44?45:44});
                var d=FromHistory(Open(a));d=With(d,d.Operations[^1] with {After=[]});
                // XY starts without a history (the commit would create it); USUM with a journal and an extension already there.
                if(version==GameVersion.USUM){var prior=new GameMoveService(Open(b));var pv=prior.Read(12);prior.Save(12,pv with{PP=pv.PP==15?20:15});}
                int priorRecords=Records(Open(b)).Length;
                var s=Open(b);string journal=s.History.ExtensionPath[..^".v3.json".Length]+".json",pending=journal+".pending";
                var files=Files(s);string? journalSha=File.Exists(journal)?Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(journal))):null;
                string? extensionSha=File.Exists(s.History.ExtensionPath)?Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(s.History.ExtensionPath))):null;
                string marker=Path.Combine(pending,"marker.bin");
                void Interrupt(){Directory.CreateDirectory(pending);File.WriteAllBytes(marker,[1,2,3]);}
                var plan=ProfileRunner.Plan(d,s,new(){Probe=step=>{if(step==at)Interrupt();}});
                if(at=="before-commit")s.History.BeforeCommit=Interrupt;
                string? code=null;
                try{await ProfileRunner.ExecuteAsync(plan,s);}catch(ProfileRunException e){code=e.Code;}
                finally{s.History.BeforeCommit=null;}
                string? Sha(string path)=>File.Exists(path)?Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))):null;
                // R02.2: without a prior history, a refusal right before the transaction may leave the empty journal and extension the
                // commit created; they are kept, never deleted, and hold no entry.
                bool leftover=at=="before-commit"&&journalSha is null;
                bool kept=Directory.Exists(pending)&&Directory.GetFileSystemEntries(pending).Length==1&&File.ReadAllBytes(marker).SequenceEqual(new byte[]{1,2,3})&&
                    (leftover||Sha(journal)==journalSha&&Sha(s.History.ExtensionPath)==extensionSha);
                Directory.Delete(pending,true);
                if(leftover)kept&=Open(b).History.Read().Entries.Count==0;
                check(code is "plan-stale" or "source-changed"&&kept&&Same(files,Files(Open(b)))&&Records(Open(b)).Length==priorRecords&&(version!=GameVersion.USUM||journalSha is not null&&extensionSha is not null),
                    version+" pending save at «"+at+"»: refused without recovering it; project, journal, extension and the pending save unchanged ["+(code??"ran")+"]");
            }
    }

    // ---- R02.2: the refusal never deletes a journal or extension it cannot prove its own ---------------------------------------

    private static async Task Owned(Action<bool,string> check)
    {
        // Right before the transaction another process changes the journal and the extension (XY: the ones this commit has just created)
        // and leaves a pending save whose manifest lists them: the refusal keeps both byte for byte, with the manifest.
        foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})
        {
            using var a=Project(version,Archives);using var b=Project(version,Archives);
            var m=new GameMoveService(Open(a));var v=m.Read(9);m.Save(9,v with{Power=v.Power==44?45:44});
            var d=FromHistory(Open(a));d=With(d,d.Operations[^1] with {After=[]});
            if(version==GameVersion.USUM){var prior=new GameMoveService(Open(b));var pv=prior.Read(12);prior.Save(12,pv with{PP=pv.PP==15?20:15});}
            var s=Open(b);string extension=s.History.ExtensionPath,journal=extension[..^".v3.json".Length]+".json",pending=journal+".pending";
            var files=Files(s);
            byte[] journalBytes="{\"Version\":2,\"Entries\":[],\"other\":1}"u8.ToArray(),extensionBytes="{\"other\":2}"u8.ToArray();
            string Sha(byte[] data)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data)).ToLowerInvariant();
            byte[] manifest=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new{Version=1,Complete=false,Token=Guid.NewGuid().ToString("N"),Ready=true,
                Files=new[]{new{Path=journal,Before=Sha([]),After=Sha(journalBytes)},new{Path=extension,Before=Sha([]),After=Sha(extensionBytes)}}});
            bool existed=File.Exists(journal);
            void Interrupt()
            {
                File.WriteAllBytes(journal,journalBytes);File.WriteAllBytes(extension,extensionBytes);
                Directory.CreateDirectory(pending);File.WriteAllBytes(Path.Combine(pending,"manifest.json"),manifest);
            }
            var plan=ProfileRunner.Plan(d,s);
            s.History.BeforeCommit=Interrupt;
            string? code=null;
            try{await ProfileRunner.ExecuteAsync(plan,s);}catch(ProfileRunException e){code=e.Code;}
            finally{s.History.BeforeCommit=null;}
            bool kept=File.Exists(journal)&&File.ReadAllBytes(journal).SequenceEqual(journalBytes)&&File.Exists(extension)&&File.ReadAllBytes(extension).SequenceEqual(extensionBytes)&&
                Directory.GetFileSystemEntries(pending).Length==1&&File.ReadAllBytes(Path.Combine(pending,"manifest.json")).SequenceEqual(manifest);
            Directory.Delete(pending,true);
            check(code=="source-changed"&&kept&&Same(files,Files(s))&&(version!=GameVersion.XY||!existed),
                version+" journal and extension changed by another process and listed by a pending save: the refusal keeps them ["+(code??"ran")+"]");
        }
    }
}
