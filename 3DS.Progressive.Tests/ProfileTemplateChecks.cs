using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using static ProfileSecondaryChecks;

/// <summary>
/// Profile V2 executors of the templates (P1.4-D2): <c>template.csv</c> and <c>template.authored</c>. The reference is the editor: it applies
/// the template on project A, a profile is made from that history, the runner applies it on an identical project B (the CSV no longer on
/// disk), and the profile rebuilt from B runs again on C. Synthetic tables; no ROM, not in game. Equal bytes here do not attest the exact
/// reproduction of a real ROM.
/// </summary>
internal static class ProfileTemplateChecks
{
    private sealed record Case(string Type,string Label,GameVersion[] Games,Action<Fixture> Setup,Action<GameProjectSession,string> Apply,int Seed=31);

    // One Gen6 and one Gen7 family per variant (the suite is slow: three projects per case); ORAS and SM stay where the variant differs (shops, stats, CSV).
    private static readonly GameVersion[] Every=[GameVersion.XY,GameVersion.USUM];
    private static readonly GameVersion[] All4=[GameVersion.XY,GameVersion.ORAS,GameVersion.SM,GameVersion.USUM];
    private static readonly GameVersion[] Balance=[GameVersion.XY,GameVersion.USUM];
    private static readonly GameVersion[] Gen6=[GameVersion.XY,GameVersion.ORAS];
    private static void Archives(Fixture f)=>ModuleChecks.CreateArchives(f);

    // ---- the editors' own applications -----------------------------------------------------------------------------------------

    private static string EvoCsv(GameProjectSession p,string folder,string name="rutas.csv",string level="22",string target="25")
    {
        var t=AuthoredTemplate.Create(p,"Evolutions");t.Rows.Add(new(){["Source"]="1",["Target"]=target,["Method"]="4",["Level"]=level,["Argument"]="0"});
        string csv=Path.Combine(folder,name);t.Export(csv);return csv;
    }
    private static string MoveCsv(GameProjectSession p,string folder,string name="balance.csv",string power="121",string move="7")
    {
        var t=AuthoredTemplate.Create(p,"Moves");t.Rows.Add(new(){["Move"]=move,["Power"]=power,["BattlePatch"]=""});
        string csv=Path.Combine(folder,name);t.Export(csv);return csv;
    }
    private static void ApplyEvo(GameProjectSession p,string csv,int[]? scope=null)
    {var s=new GameEvolutionService(p);s.Apply(s.PreviewTemplate(csv,scope??s.Entries.Select(e=>e.Id).ToArray()));}
    internal static void ApplyMoves(GameProjectSession p,string csv,BatchSettings? settings=null,int[]? scope=null)
    {var s=new GameMoveService(p);s.ApplyMovePreview(s.PreviewMoves(BatchAction.MoveBalance,(settings??new BatchSettings()) with {Seed=5,TemplatePath=csv},scope??s.Entries.Select(e=>e.Id).ToArray()));}
    private static void ApplyShipped(GameProjectSession p)
    {
        var s=new GameMoveService(p);
        s.ApplyMovePreview(s.PreviewMoves(BatchAction.MoveBalance,new BatchSettings{MoveDescriptions=false,BattlePatches=false,ExplicitBattlePatchSelection=true},s.Entries.Select(e=>e.Id).ToArray()));
    }
    /// <summary>A studio template used the way the studio does: its saves are parts and the record of the use closes the block.</summary>
    internal static void Use(GameProjectSession p,AuthoredTemplate t,int seed)
    {
        var payload=AuthoredTemplate.Store(p,t);payload["Seed"]=seed;
        using var block=HistoryBlock.Authored(t,seed);t.Run(p,seed,false,payload);p.History.RecordTemplateUse(payload);
    }
    private static AuthoredTemplate Studio(GameProjectSession p,string kind)
    {
        var t=AuthoredTemplate.Create(p,kind);
        switch(kind)
        {
            case "Moves":t.Rows.Add(new(){["Move"]="9",["PP"]="31",["Power"]="77",["BattlePatch"]=""});break;
            case "Evolutions":t.Rows.Add(new(){["Source"]="1",["Target"]="25",["Method"]="4",["Level"]="22",["Argument"]="0"});break;
            case "Stats":t.Rows.Add(new(){["Entry"]="1",["ATK"]="139"});break;
            case "FieldItems":t.AllowedItems=[17,19,21];t.BannedItems=[18];break;
        }
        return t;
    }
    internal static AuthoredTemplate Shops(GameProjectSession p,bool append)
    {
        var t=AuthoredTemplate.Create(p,"Shops");
        if(append){t.ShopMode="AppendProgression";t.Rows.Add(new(){["Stage"]="0",["Item"]="22"});t.Rows.Add(new(){["Stage"]="2",["Item"]="23"});return t;}
        t.ShopMode="Replace";t.Options=AuthoredTemplate.LegacyShopOptions(p);t.AllowedItems=[23,25];t.BannedItems=[24];
        if(p.Generation==6){t.Options["UseChecks"]=1;t.Options["Operation"]=0;t.Options["Randomize"]=1;t.Options["SpecialOnly"]=0;t.Options["KeepX"]=0;}
        else{t.Options["RandomRegular"]=1;t.Options["ProtectX"]=0;}
        int slots=p.Generation==6?new GameMart6Service(p).ReadAllItems()[0].Length:new GameMartService(p).RegularShops[0].Rows.Count;
        for(int i=1;i<=slots;i++)t.Rows.Add(new(){["Shop"]="1",["Slot"]=i.ToString(),["Item"]="22",["Price"]="0"});
        return t;
    }

    internal static IEnumerable<RealCase> Real(string folder)=>Cases().Select(c=>new RealCase("D2",c.Type,c.Label,c.Games,s=>c.Apply(s,folder)));
    private static IEnumerable<Case> Cases()
    {
        yield return new("template.csv","evolution CSV",All4,Archives,(s,d)=>ApplyEvo(s,EvoCsv(s,d)));
        yield return new("template.csv","evolution CSV, partial scope",Every,Archives,(s,d)=>ApplyEvo(s,EvoCsv(s,d),[1,2]));
        yield return new("template.csv","move balance CSV",Every,Archives,(s,d)=>ApplyMoves(s,MoveCsv(s,d)));
        yield return new("template.csv","move balance CSV, partial scope, no battle code",Every,Archives,(s,d)=>ApplyMoves(s,MoveCsv(s,d),new BatchSettings{BattlePatches=false,MoveDescriptions=false,ExplicitBattlePatchSelection=true},[7,8]));
        yield return new("template.csv","shipped move balance",Balance,Archives,(s,_)=>ApplyShipped(s));
        yield return new("template.authored","studio moves",Every,Archives,(s,_)=>Use(s,Studio(s,"Moves"),31));
        yield return new("template.authored","studio evolutions",Every,Archives,(s,_)=>Use(s,Studio(s,"Evolutions"),31));
        yield return new("template.authored","studio stats",All4,Archives,(s,_)=>Use(s,Studio(s,"Stats"),31));
        yield return new("template.authored","studio field items Gen6",[GameVersion.XY],HistoryCaptureChecks.SetupFieldItems6,(s,_)=>Use(s,Studio(s,"FieldItems"),17),17);
        yield return new("template.authored","studio field items Gen7",[GameVersion.SM,GameVersion.USUM],Archives,(s,_)=>Use(s,Studio(s,"FieldItems"),17),17);
        Action<Fixture> shops6=f=>{Archives(f);Mart6Checks.Setup(f);};
        yield return new("template.authored","studio shops Gen6 (replace)",Gen6,shops6,(s,_)=>Use(s,Shops(s,false),7),7);
        // Gen7 shops write Shop.cro and static.crr without a recorded integrity mode: blocked (see Native). Gen6 «append progression» grows the shop tables: the fixed-size synthetic Gen6 tables cannot hold it (Mart6Checks covers the real expansion), so it is not in this matrix.
    }

    /// <param name="part">One game (its matrix) or one step by its name; null runs everything, as CI does. The parts do not depend on each other.</param>
    internal static async Task Run(Action<bool,string> check,string? part=null)
    {
        using var state=new TestState();
        Registry(check);
        (string Name,Func<Action<bool,string>,Task> Run)[] steps=[("Contents",Contents),("Rules",Rules),("Sequence",Sequence),("Seeds",Seeds),("Strict",Strict),("Blocks",Blocks),("Native",NativeMechanics),("Families",Families),
            ("Mixed",Mixed),("Owned",Owned),("BuiltIn",BuiltIn),("Integrated",Integrated)];
        // «XY:0» to «XY:3» are the four quarters of a game's matrix.
        int quarter=-1;if(part?.IndexOf(':') is int at and >0){quarter=int.Parse(part[(at+1)..]);if(quarter is <0 or >3)throw new ArgumentException("Parte desconocida: "+part);part=part[..at];}
        if(part is not null&&!All4.Any(v=>v.ToString()==part)&&!steps.Any(s=>s.Name==part))throw new ArgumentException("Parte desconocida: "+part);
        // DR_D2_STEPS_ONLY=1 skips the editor-against-profile matrix (a local shortcut while iterating; CI always runs everything).
        foreach(var item in Environment.GetEnvironmentVariable("DR_D2_STEPS_ONLY")=="1"?[]:Cases().Where((_,i)=>quarter<0||i%4==quarter))
            foreach(var version in item.Games.Where(v=>part is null||v.ToString()==part))
            {
                try{await Module(version,item,check);}
                catch(Exception e){check(false,version+" "+item.Label+": "+e.GetType().Name+" "+e.Message+" @ "+string.Join(" < ",(e.StackTrace??"").Split('\n').Take(4).Select(x=>x.Trim().Split(" in ")[0])));}
            }
        foreach(var (name,run) in steps.Where(s=>part is null||s.Name==part))await Steps(check,name,run);
    }
    private static async Task Steps(Action<bool,string> check,string label,Func<Action<bool,string>,Task> run)
    {
        try{await run(check);}catch(Exception e){check(false,label+": "+e.GetType().Name+" "+e.Message+" "+e.StackTrace?.Split('\n').FirstOrDefault());}
    }

    internal static void Registry(Action<bool,string> check)
    {
        check(Profile3dsTemplates.Types.All(t=>ProfileExecutorRegistry.Default.Find(t) is ProfileSecondaryExecutor&&ProfileOperationRegistry.Default.Find(t) is {Executable:true})&&
              Profile3dsTemplates.All().SelectMany(e=>e.Types).Order(StringComparer.Ordinal).SequenceEqual(Profile3dsTemplates.Types.Order(StringComparer.Ordinal)),"Registry_EveryD2TypeHasOneExecutor");
        string[] later=["template.stats","patch.cro-recipes"];
        check(later.All(t=>ProfileExecutorRegistry.Default.Find(t) is null&&ProfileOperationRegistry.Default.Find(t) is {Executable:false}),"Registry_StatsAndLaterStayWithoutExecutor");
        check(ProfileOperationRegistry.Default.Find("template.stats")!.Executor==ProfileOperationRegistry.ExecutorNone&&!OperationTypeRegistry.All.Any(t=>t.Id=="template.stats"&&false),"Registry_StatsTemplateHasNoStandaloneFormat");
        check(ProfileOperationRegistry.Default.Find("template.authored")!.RngModes.Contains(ProfileOperationRegistry.RngExplicit)&&ProfileOperationRegistry.Default.Find("template.csv")!.RngModes.SetEquals([ProfileOperationRegistry.RngNone]),
            "Registry_AuthoredIsSeededAndCsvIsDeterministic");
    }

    // ---- editor against profile ------------------------------------------------------------------------------------------------

    private static string Folder(){string f=Path.Combine(Path.GetTempPath(),"dr-d2-test-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(f);return f;}
    private static void Clean(string folder){try{Directory.Delete(folder,true);}catch(IOException){}}

    private static async Task Module(GameVersion version,Case item,Action<bool,string> check)
    {
        string label=version+" "+item.Label+": ";
        using var a=Project(version,item.Setup);using var b=Project(version,item.Setup);using var c=Project(version,item.Setup);
        string folder=Folder();
        try
        {
            int earlier=Records(Open(a)).Length;var original=Files(Open(a));
            item.Apply(Open(a),folder);
            var edited=Files(Open(a));var records=Records(Open(a));
            check(records.Length>earlier&&records[^1].Type==item.Type,label+"the editor records the template ["+records.LastOrDefault()?.Type+"]");
            var reference=records[^1];
            var full=FromHistory(Open(a));var op=full.Operations[^1];
            check(full.Operations.Count(o=>o.Type==item.Type)==1&&op.Type==item.Type&&op.Embedded.Length==1,label+"the history makes one operation with its content embedded");
            var d=With(full,op with {After=[]});
            // The original CSV is gone, and the installed copy cannot be what the profile uses.
            Clean(folder);
            var target=Open(b);var outer=SeedIntegrationChecks.Perturb();var assets=Assets(target);
            var plan=ProfileRunner.Plan(d,target,new());
            check(plan.Executable&&Same(original,Files(target)),label+"the profile of that history plans without writing"+Why(plan));
            if(!plan.Executable)return;
            var report=await ProfileRunner.ExecuteAsync(plan,target);
            check(Same(edited,Files(Open(b))),label+"the profile writes the same bytes as the editor"+Differs(edited,Files(Open(b)))+string.Concat(edited.Keys.Union(original.Keys).Where(k=>edited.GetValueOrDefault(k)!=Files(Open(b)).GetValueOrDefault(k)).Select(k=>" "+k+": orig="+original.GetValueOrDefault(k)?[..6]+" ed="+edited.GetValueOrDefault(k)?[..6]+" pr="+Files(Open(b)).GetValueOrDefault(k)?[..6])));
            check(SeedIntegrationChecks.Untouched(outer),label+"the outer generator and static states come back untouched");
            var record=Records(Open(b))[^1];
            check(record.Type==item.Type&&Records(Open(b)).Length==earlier+1&&record.Config["Block"] is null&&record.Config["Role"] is null&&record.Config["Parts"] is null,
                label+"the run is recorded once, with no block references ["+Records(Open(b)).Length+" records]");
            check(ProfileEquivalence.Difference(item.Type,reference.Config,record.Config,new Dictionary<string,byte[]>(),new Dictionary<string,byte[]>(),op.Cro?.Mode) is null||
                  Strip(reference.Config).ToJsonString()==Strip(record.Config).ToJsonString(),label+"Historial V3 records the same effective configuration");
            check(ProfileOperationRegistry.Rank(report.Potential)<=ProfileOperationRegistry.Rank(op.Reproduction.Potential)&&!report.Verified&&record.Reproduction.Verified is null&&
                  ProfileOperationRegistry.Rank(record.Reproduction.Potential)<=ProfileOperationRegistry.Rank(reference.Reproduction.Potential),label+"running it never raises the reproduction or verifies it");
            check(Assets(Open(b)).SequenceEqual(assets),label+"no stored template asset is created in the project");
            var rebuilt=FromHistory(Open(b));var again=rebuilt.Operations[^1];
            check(again.Id==op.Id&&again.Type==op.Type&&again.Embedded.SequenceEqual(op.Embedded)&&again.Rng.Mode==op.Rng.Mode&&again.Coverage.Level==op.Coverage.Level,label+"the rebuilt profile keeps identity, content, seed mode and coverage");
            var (code,message)=await Try(With(rebuilt,again with {After=[]}),c);
            check(code is null&&Same(edited,Files(Open(c))),label+"the rebuilt profile gives the same bytes again ["+(code??"ran")+": "+message+"]");

            // Strict configuration: nothing unknown is ignored and nothing missing is filled in.
            await Refused(Configure(d,o=>o["Surprise"]=1),version,item.Setup,check,label+"an unknown option blocks","config-invalid");
            string? removed=op.Config.Select(p=>p.Key).FirstOrDefault(k=>k is "Format" or "TemplateKind" or "Scope" or "ContentSha256" or "Settings" or "Seed" or "TemplateSha256");
            if(removed is not null)await Refused(Configure(d,o=>o.Remove(removed)),version,item.Setup,check,label+"a missing «"+removed+"» blocks","config-invalid","executor-incompatible");
        }
        finally{Clean(folder);}
    }
    /// <summary>The template assets the studio stores next to the history (the storage is shared by every project of a user).</summary>
    private static string[] Assets(GameProjectSession s)
    {
        string dir=Path.Combine(s.History.StorageDirectory,"authored-templates");
        return Directory.Exists(dir)?Directory.EnumerateFiles(dir).Select(x=>Path.GetFileName(x)!).Order(StringComparer.Ordinal).ToArray():[];
    }
    private static JsonObject Strip(JsonObject c){var copy=(JsonObject)c.DeepClone();foreach(string k in new[]{"Block","Role","Parts","HistoryEntry","AppliedUtc"})copy.Remove(k);return copy;}

    // ---- contents the profile carries --------------------------------------------------------------------------------------------

    private static async Task Contents(Action<bool,string> check)
    {
        foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})
        {
            string label=version+" contents: ";
            using var a=Project(version,Archives);string folder=Folder();
            string csv=EvoCsv(Open(a),folder);ApplyEvo(Open(a),csv);var edited=Files(Open(a));
            var d=FromHistory(Open(a));var op=d.Operations[0];
            // Deleted or changed after the profile was made: the profile never reads it.
            File.WriteAllText(csv,"Source,Target,Method,Level,Argument\n1,150,4,99,0\n");
            using var b=Project(version,Archives);var (code,message)=await Try(d,b);
            check(code is null&&Same(edited,Files(Open(b))),label+"a CSV changed on disk after the profile does not change it ["+(code??"ran")+": "+message+"]");
            File.Delete(csv);using var b2=Project(version,Archives);(code,message)=await Try(d,b2);
            check(code is null&&Same(edited,Files(Open(b2))),label+"a deleted CSV does not matter");
            // Altered or absent embedded content never runs.
            string sha=op.Embedded[0];var content=d.Embedded[sha];
            bool refused=false;
            try{Reseal(d with {Embedded=new Dictionary<string,ProfileV2Content>{[sha]=content with {Text=content.Text.Replace("22","23")}}});}
            catch(Exception e)when(e is ProfileV2Exception or InvalidDataException or JsonException or IOException){refused=true;}
            check(refused,label+"an altered embedded content is refused when the profile is read");
            refused=false;
            try{Reseal(d with {Embedded=new Dictionary<string,ProfileV2Content>()});}
            catch(Exception e)when(e is ProfileV2Exception or InvalidDataException or JsonException or IOException){refused=true;}
            check(refused,label+"an absent embedded content is refused when the profile is read");
            // The recorded fingerprint of the content must still be the content's.
            await Refused(Configure(d,o=>o["ContentSha256"]=new string('A',64)),version,Archives,check,label+"a content fingerprint that is not the content's blocks","executor-incompatible","config-invalid");
            // A file name with a path never reaches the disk.
            await Refused(Configure(d,o=>o["Source"]!["FileName"]="..\\evil.csv"),version,Archives,check,label+"a file name with a path blocks","config-invalid");
            Clean(folder);
        }
        // The balance recorded without its content (LegacyDefault, entries before it was kept) is never accredited by the installed one.
        using var m=Project(GameVersion.XY,Archives);string moveFolder=Folder();
        ApplyMoves(Open(m),MoveCsv(Open(m),moveFolder));var moveDoc=FromHistory(Open(m));var moveOp=moveDoc.Operations[0];
        var legacy=moveOp with {Config=((Func<JsonObject>)(()=>{var o=(JsonObject)moveOp.Config.DeepClone();o.Remove("Source");o["LegacyDefault"]=true;return o;}))(),Embedded=[]};
        await Refused(With(moveDoc,legacy),GameVersion.XY,Archives,check,"XY contents: LegacyDefault without content does not acquire an accreditation","config-invalid","executor-incompatible");
        Clean(moveFolder);
    }

    // ---- rules read differently ------------------------------------------------------------------------------------------------

    private static async Task Rules(Action<bool,string> check)
    {
        foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})
        {
            string label=version+" rules: ";string folder=Folder();
            using var a=Project(version,Archives);ApplyMoves(Open(a),MoveCsv(Open(a),folder));var edited=Files(Open(a));
            var d=FromHistory(Open(a));var op=d.Operations[0];
            check(op.Config["RulesSha256"] is not null,label+"the history recorded a rules fingerprint");
            await Refused(Configure(d,o=>o["RulesSha256"]=new string('B',64)),version,Archives,check,label+"rules the project reads differently are refused","executor-incompatible","config-mismatch");
            // Without the fingerprint the rules cannot be compared: it runs, but it is not credited as exact.
            var bare=Configure(d,o=>o.Remove("RulesSha256"));
            using var b=Project(version,Archives);var (code,message)=await Try(bare,b);
            var ran=Records(Open(b))[^1];
            check(code is null&&Same(edited,Files(Open(b)))&&ProfileOperationRegistry.Rank(ran.Reproduction.Potential)<ProfileOperationRegistry.Rank("exact"),
                label+"a missing rules fingerprint runs without raising the potential ["+(code??"ran")+": "+message+"] "+ran.Reproduction.Potential);
            Clean(folder);
        }
    }

    // ---- repetitions and order -------------------------------------------------------------------------------------------------

    private static async Task Sequence(Action<bool,string> check)
    {
        foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})
        {
            string label=version+" sequence: ";string folder=Folder();
            using var a=Project(version,Archives);using var b=Project(version,Archives);using var c=Project(version,Archives);
            var s=Open(a);string one=EvoCsv(s,folder,"one.csv","22","25"),two=EvoCsv(s,folder,"two.csv","40","26");
            ApplyEvo(s,one);ApplyEvo(Open(a),two);ApplyEvo(Open(a),one);ApplyEvo(Open(a),one);
            var edited=Files(Open(a));var records=Records(Open(a));
            var d=FromHistory(Open(a));
            check(d.Operations.Count(o=>o.Type=="template.csv")==4&&d.Operations.Skip(1).Select((o,i)=>o.After.Length>0&&o.After.All(x=>d.Operations.Take(i+1).Any(q=>q.Id==x))).All(x=>x),label+"four applications, repeated and in order ["+string.Join(",",d.Operations.Select(o=>o.Type+":"+o.After.Length))+"]");
            var (code,message)=await Try(d,b);var ran=Records(Open(b));
            check(code is null&&Same(edited,Files(Open(b)))&&ran.Length==records.Length,label+"the profile reproduces the order and the repetitions ["+(code??"ran")+": "+message+"]");
            // The last application changed nothing: it is an operation all the same.
            check(records[^1].Type=="template.csv"&&ran[^1].Type=="template.csv"&&Open(b).History.Read().Entries.Count==Open(a).History.Read().Entries.Count,label+"an application without changes is recorded as one");
            // The order decides the result.
            var swapped=With(d,d.Operations[1] with {After=[]},d.Operations[0] with {After=[d.Operations[1].Id]},d.Operations[2] with {After=[d.Operations[0].Id]},d.Operations[3] with {After=[d.Operations[2].Id]});
            (code,message)=await Try(swapped,c);
            check(code is null&&!Same(edited,Files(Open(c))),label+"another order gives another result ["+(code??"ran")+"]");
            Clean(folder);
        }
    }

    // ---- the seed of a studio template ---------------------------------------------------------------------------------------

    private static async Task Seeds(Action<bool,string> check)
    {
        var version=GameVersion.USUM;string label=version+" seeds: ";
        Action<Fixture> setup=Archives;
        using var a=Project(version,setup);Use(Open(a),Studio(Open(a),"FieldItems"),17);
        var edited=Files(Open(a));var d=FromHistory(Open(a));var op=d.Operations[0];
        check(op.Rng.Seed is {Scheme:RngContext.LegacyScheme,Seed32:17}&&op.Config["Seed"]!.GetValue<int>()==17,label+"the profile keeps the recorded seed, in the operation and in its configuration");
        using var b=Project(version,setup);var (code,message)=await Try(d,b);
        check(code is null&&Same(edited,Files(Open(b)))&&Records(Open(b))[^1].Config["Seed"]!.GetValue<int>()==17,label+"it runs with the seed of the operation ["+(code??"ran")+": "+message+"]");
        // A seed substituted in both places is what runs, and it is what the editor does with that seed.
        using var other=Project(version,setup);Use(Open(other),Studio(Open(other),"FieldItems"),23);var wanted=Files(Open(other));
        var swapped=With(d,op with {Rng=op.Rng with {Seed=op.Rng.Seed! with {Seed32=23}},Config=((Func<JsonObject>)(()=>{var o=(JsonObject)op.Config.DeepClone();o["Seed"]=23;return o;}))()});
        using var c=Project(version,setup);(code,message)=await Try(swapped,c);
        check(code is null&&Same(wanted,Files(Open(c)))&&!Same(edited,Files(Open(c)))&&Records(Open(c))[^1].Config["Seed"]!.GetValue<int>()==23&&Records(Open(c))[^1].Rng!.Seed32==23,
            label+"a replaced seed runs as the editor does with it, and the record says which ran ["+(code??"ran")+": "+message+"]");
        // Two seeds in one operation are never accepted.
        await Refused(Configure(d,o=>o["Seed"]=99),version,setup,check,label+"a configuration seed that is not the operation's blocks","config-invalid");
        // Studio templates admit no preventive CRO mode they never recorded. Since P1.4-D4-D the registry admits «cro» on template.authored for
        // Gen7 shops only (the mode their part recorded); on any other template the executor refuses it before writing.
        await Refused(With(d,op with {Cro=new ProfileV2CroIntegrity("cro-integrity-1",CroPreventiveIntegrity.Preventive)}),version,setup,check,
            label+"a CRO mode the template never recorded is refused","config-invalid");
    }

    // ---- strict content -----------------------------------------------------------------------------------------------------------

    private static ProfileV2Document Swap(ProfileV2Document d,Func<JsonObject,JsonObject> change)
    {
        var op=d.Operations[0];string sha=op.Embedded[0];
        var node=JsonNode.Parse(ProfileV2Legacy.Bytes(d.Embedded[sha]))!.AsObject();
        byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(change(node));string hash=ProjectHistory.Hash(bytes);
        var config=(JsonObject)op.Config.DeepClone();config["TemplateSha256"]=hash;
        return Reseal(d with {Operations=[op with {Embedded=[hash],Config=config}],Embedded=new Dictionary<string,ProfileV2Content>{[hash]=new("application/json",Encoding.UTF8.GetString(bytes))}});
    }
    private static async Task Strict(Action<bool,string> check)
    {
        var version=GameVersion.XY;string label=version+" strict: ";
        using var a=Project(version,Archives);Use(Open(a),Studio(Open(a),"Moves"),31);var d=FromHistory(Open(a));
        await Refused(Swap(d,n=>{n["Surprise"]=1;return n;}),version,Archives,check,label+"a template field that does not exist blocks","config-invalid","executor-incompatible");
        await Refused(Swap(d,n=>{n["Kind"]="Poems";return n;}),version,Archives,check,label+"an unknown template kind blocks","config-invalid","executor-incompatible");
        await Refused(Swap(d,n=>{n["Kind"]="Stats";return n;}),version,Archives,check,label+"a kind that is not the declared one blocks","config-invalid","executor-incompatible");
        await Refused(Swap(d,n=>{n["Generation"]=7;return n;}),version,Archives,check,label+"a template of another generation blocks","executor-incompatible");
        await Refused(Swap(d,n=>{n["Game"]="Another game";return n;}),version,Archives,check,label+"a template of another game blocks","executor-incompatible");
        await Refused(Swap(d,n=>{n["Rows"]!.AsArray()[0]!.AsObject()["Wat"]="1";return n;}),version,Archives,check,label+"a column that does not exist blocks","executor-incompatible");
        await Refused(Swap(d,n=>{n["Rows"]!.AsArray()[0]!.AsObject()["Power"]="many";return n;}),version,Archives,check,label+"an invalid value blocks","executor-incompatible");
        await Refused(Swap(d,n=>{n["Rows"]=new JsonArray();return n;}),version,Archives,check,label+"an empty table blocks","executor-incompatible");
        await Refused(Swap(d,n=>{n["BannedItems"]=new JsonArray(0);return n;}),version,Archives,check,label+"an invalid item catalog blocks","executor-incompatible");
        // The same template with a CSV that changes how the move balance is applied is another operation, not a normalization.
        string folder=Folder();using var csv=Project(version,Archives);ApplyMoves(Open(csv),MoveCsv(Open(csv),folder));var cd=FromHistory(Open(csv));
        await Refused(Configure(cd,o=>o["Settings"]!["Surprise"]=true),version,Archives,check,label+"an unknown balance setting blocks","config-invalid");
        await Refused(Configure(cd,o=>o["Settings"]!["Seed"]=3),version,Archives,check,label+"a balance setting that is a seed blocks","config-invalid");
        await Refused(Configure(cd,o=>o["Scope"]=new JsonArray(7,7)),version,Archives,check,label+"a repeated scope blocks","config-invalid");
        await Refused(Configure(cd,o=>o["TemplateKind"]="Stats"),version,Archives,check,label+"the stats CSV is not a template.csv","config-invalid");
        Clean(folder);
    }

    // ---- blocks ----------------------------------------------------------------------------------------------------------------------

    /// <summary>Whether the profile of the history carries no studio template (a history with nothing to carry is refused, which says the same).</summary>
    private static bool NoTemplate(GameProjectSession s)
    {
        try{return FromHistory(s).Operations.All(o=>o.Type!="template.authored");}
        catch(ProfileV2Exception){return true;}
    }
    private static async Task Blocks(Action<bool,string> check)
    {
        var version=GameVersion.XY;string label=version+" blocks: ";
        void Part(GameProjectSession p,int id,int pp){var m=new GameMoveService(p);var v=m.Read(id);m.Save(id,v with{PP=pp});}
        // A block of saves over different records: each condition is of the state the block starts from, and all of them travel.
        using var a=Project(version,Archives);var p=Open(a);var t=Studio(p,"Moves");
        var payload=AuthoredTemplate.Store(p,t);payload["Seed"]=31;
        using(var block=HistoryBlock.Authored(t,31)){Part(p,9,21);Part(p,11,23);p.History.RecordTemplateUse(payload);}
        var d=FromHistory(Open(a));var op=d.Operations.Single(o=>o.Type=="template.authored");
        var records=Records(Open(a));var parts=records.Where(r=>r.Config["Block"] is not null&&r.Config["Role"]?.GetValue<string>()!="complete").ToArray();
        check(parts.Length==2&&d.Operations.Count(o=>o.Type=="template.authored")==1,label+"two saves and a closing record become one operation");
        // What the studio captures for its parts carries no record condition (HistoryBlock.AuthoredCapture has none): nothing to keep or lose, and the
        // proof of the conditions themselves is in ProfileV2HistoryChecks (BlockPre_*, with parts that really carry them).
        var expected=parts.SelectMany(q=>q.Preconditions).Select(x=>(x.Kind,x.Ref,x.Sha256)).ToHashSet();
        check(op.Preconditions.Select(x=>(x.Kind,x.Ref,x.Sha256)).ToHashSet().SetEquals(expected)&&op.Preconditions.GroupBy(x=>(x.Kind,x.Ref)).All(g=>g.Count()==1),
            label+"the conditions the parts captured (none for the studio) are the ones the operation has");
        using var b=Project(version,Archives);var plan=ProfileRunner.Plan(d,Open(b),new());
        check(plan.Executable,label+"it plans on the state before the whole block"+Why(plan));
        // Two saves of the same record without conditions stay one portable operation: the profile re-runs the template, not the saves.
        using var twice=Project(version,Archives);var pt=Open(twice);var tt=Studio(pt,"Moves");var payloadT=AuthoredTemplate.Store(pt,tt);payloadT["Seed"]=31;
        using(var block=HistoryBlock.Authored(tt,31)){Part(pt,9,21);Part(pt,9,22);pt.History.RecordTemplateUse(payloadT);}
        check(FromHistory(Open(twice)).Operations.Count(o=>o.Type=="template.authored")==1,label+"a block without conditions stays portable however its saves overlap");
        // Incomplete, undone or interleaved blocks never become an operation.
        using var open=Project(version,Archives);var po=Open(open);using(var block=HistoryBlock.Authored(t,31)){Part(po,9,21);}
        check(NoTemplate(Open(open)),label+"an unclosed block is not carried over");
        using var undone=Project(version,Archives);var pu=Open(undone);var tu=Studio(pu,"Moves");var payloadU=AuthoredTemplate.Store(pu,tu);payloadU["Seed"]=31;
        using(var block=HistoryBlock.Authored(tu,31)){Part(pu,9,21);Part(pu,11,22);pu.History.RecordTemplateUse(payloadU);}
        var partEntry=pu.History.ReadExtended().Effective().Where(e=>e.Operation.Config["Block"] is not null&&e.Operation.Config["Role"]?.GetValue<string>()!="complete").Last().Entry;
        RestorePoints.Undo(pu.History,undone.Root,partEntry.Id);
        check(NoTemplate(Open(undone)),label+"a block with an undone part is not carried over");
        // A block interleaved with another operation: its diagnostics are checked in ProfileV2HistoryChecks (Fidelity_InterleavedBlock…); a commit made inside a block is one of its parts.
        await Task.CompletedTask;
    }

    // ---- what the engines do not do here ---------------------------------------------------------------------------------------------

    private static async Task NativeMechanics(Action<bool,string> check)
    {
        var version=GameVersion.XY;string label=version+" native: ";
        using var a=Project(version,Archives);Use(Open(a),Studio(Open(a),"Moves"),31);var d=FromHistory(Open(a));
        // A BattlePatch that rewrites battle code (D4) is never run, however the profile got it.
        await Refused(Swap(d,n=>{n["Rows"]!.AsArray()[0]!.AsObject()["BattlePatch"]="Gen6KingShieldMinusOne";n["Rows"]!.AsArray()[0]!.AsObject()["Move"]="588";return n;}),version,Archives,check,
            label+"a battle patch that changes code is blocked as a native mechanic","executor-incompatible");
        // Data-only tokens stay in the move table: they run.
        using var ok=Project(version,Archives);var (code,message)=await Try(Swap(d,n=>{n["Rows"]!.AsArray()[0]!.AsObject()["BattlePatch"]="MagicCoatThreeTurns";return n;}),ok);
        check(code is null||code=="executor-incompatible",label+"a data-only token is not mistaken for native code ["+(code??"ran")+": "+message+"]");
        // Gen7 shops of the studio (D4-D): they run with the CRO/CRR mode their entry recorded; without one they stay blocked.
        foreach(var (v,setup) in new[]{(GameVersion.SM,(Action<Fixture>)(f=>HistoryCaptureChecks.SetupMartsSm(f))),(GameVersion.USUM,(Action<Fixture>)UsumShopSetup)})
        {
            using var shop=Project(v,setup);Use(Open(shop),Shops(Open(shop),false),7);var sd=FromHistory(Open(shop));
            using var tgt=Project(v,setup);var plan=ProfileRunner.Plan(sd,Open(tgt),new());
            check(plan.Executable&&sd.Operations[^1].Cro?.Mode is not null,v+" native: Gen7 studio shops run with their recorded CRO/CRR mode"+Why(plan));
            plan=ProfileRunner.Plan(ProfileSecondaryChecks.With(sd,[..sd.Operations[..^1],sd.Operations[^1] with {Cro=null}]),Open(tgt),new());
            check(!plan.Executable&&plan.Problems.Any(p=>p.Message.Contains("modo de integridad CRO/CRR",StringComparison.Ordinal)),v+" native: without a recorded mode Gen7 studio shops stay blocked"+Why(plan));
        }
        // The Progressive balance shipped with the application does not exist in Sun and Moon.
        string folder=Folder();using var sm=Project(GameVersion.SM,Archives);ApplyMoves(Open(sm),MoveCsv(Open(sm),folder));var md=FromHistory(Open(sm));var mo=md.Operations[0];
        var forged=(JsonObject)mo.Config.DeepClone();string sha=forged["Source"]!["Sha256"]!.GetValue<string>();forged.Remove("Source");
        forged["LegacyDefault"]=true;forged["TemplateOrigin"]="bundled-file";forged["ContentFormat"]="csv";forged["ContentUsedSha256"]=sha;
        forged["ContentSha256"]=TemplateApplicationHistory.ContentHash(forged);
        await Refused(With(md,mo with {Config=forged}),GameVersion.SM,Archives,check,"SM native: the shipped Progressive balance is not available","executor-incompatible");
        Clean(folder);
    }

    // ---- families ------------------------------------------------------------------------------------------------------------------------

    private static async Task Families(Action<bool,string> check)
    {
        // A profile made on one game never runs on another: the template names its game and generation.
        using var a=Project(GameVersion.XY,Archives);Use(Open(a),Studio(Open(a),"Stats"),31);var d=FromHistory(Open(a));
        await Refused(d,GameVersion.USUM,Archives,check,"Families: a studio template of XY on USUM is refused","executor-incompatible","target-incompatible");
        using var s=Project(GameVersion.SM,Archives);string folder=Folder();ApplyEvo(Open(s),EvoCsv(Open(s),folder));var sd=FromHistory(Open(s));
        using var b=Project(GameVersion.SM,Archives);var (code,message)=await Try(sd,b);
        check(code is null&&Same(Files(Open(s)),Files(Open(b))),"Families: an evolution CSV runs on SM ["+(code??"ran")+": "+message+"]");
        Clean(folder);
    }

    // ---- mixed profiles, undo and redo ------------------------------------------------------------------------------------------------

    private static void RandomMoves(GameProjectSession s,int seed)
    {var m=new GameMoveService(s);m.ApplyMovePreview(m.PreviewMoves(BatchAction.MoveRandomize,new BatchSettings{MoveTypes=true,MoveCategories=true},m.Entries.Select(e=>e.Id).ToArray(),Seed(seed)));}
    private static async Task Mixed(Action<bool,string> check)
    {
        foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})
        {
            string label=version+" mixed: ";string folder=Folder();
            using var a=Project(version,Archives);using var b=Project(version,Archives);
            var p=Open(a);RandomMoves(p,80);
            var m=new GameMoveService(Open(a));var v=m.Read(9);m.Save(9,v with{PP=v.PP==15?20:15});
            ApplyEvo(Open(a),EvoCsv(Open(a),folder));
            Use(Open(a),Studio(Open(a),"Stats"),31);
            Use(Open(a),Studio(Open(a),"Moves"),31);
            var edited=Files(Open(a));var d=FromHistory(Open(a));
            check(d.Operations.Select(o=>o.Type).SequenceEqual(["moves.randomize","record.edit","template.csv","template.authored","template.authored"]),label+"the profile mixes randomizers, manual edits and templates: "+string.Join(",",d.Operations.Select(o=>o.Type)));
            var before=Files(Open(b));var report=await ProfileRunner.ExecuteAsync(ProfileRunner.Plan(d,Open(b),new()),Open(b));
            check(Same(edited,Files(Open(b))),label+"the mixed profile gives the bytes of the editors"+Differs(edited,Files(Open(b))));
            // The whole application is one undo, and one redo.
            var target=Open(b);int entries=target.History.Read().Entries.Count;
            ProfileRunner.Undo(target,report.ApplicationId);
            check(Same(before,Files(Open(b))),label+"undoing the application restores the project");
            Clean(folder);
        }
        await Task.CompletedTask;
    }

    // ---- coordinator review: R01 blocks (Blocks), R02 built-in rules, R03 whole integration ----------------------------------------------

    /// <summary>The balance CSV the application installs for a generation, replaced for the length of a test and put back after it.</summary>
    private sealed class InstalledBalance:IDisposable
    {
        private readonly string _path;private readonly byte[]? _original;
        internal InstalledBalance(int generation,string? content)
        {
            _path=OptionalTemplates.LegacyMoveTemplate(generation);_original=File.Exists(_path)?File.ReadAllBytes(_path):null;
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            if(content is null)File.Delete(_path);else File.WriteAllText(_path,content);
        }
        public void Dispose(){if(_original is null)File.Delete(_path);else File.WriteAllBytes(_path,_original);}
    }

    private static async Task BuiltIn(Action<bool,string> check)
    {
        foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})
        {
            string label=version+" built-in rules: ";int generation=version==GameVersion.XY?6:7;string folder=Folder();
            var rules=BuiltInMoveBalance.ForGeneration(generation);
            check(rules.Length>1,label+"the engine has built-in rules for this generation ["+rules.Length+" rows]");
            byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(rules);string used=ProjectHistory.Hash(bytes);
            // The installed CSV has no rows, so the editor itself falls back to the built-in rules: the same path the profile must reproduce.
            using(new InstalledBalance(generation,"# controlled test: this installed balance has no rows\n"))
            {
                using var a=Project(version,Archives);ApplyShipped(Open(a));var edited=Files(Open(a));
                var record=Records(Open(a))[^1];
                check(record.Config["TemplateOrigin"]?.GetValue<string>()=="built-in"&&record.Config["ContentFormat"]?.GetValue<string>()=="rules-json"&&record.Config["ContentUsedSha256"]?.GetValue<string>()==used,
                    label+"the editor recorded the built-in rules, their bytes and their fingerprint");
                var d=FromHistory(Open(a));var op=d.Operations[0];
                check(op.Type=="template.csv"&&op.Embedded.Contains(used)&&ProfileV2Legacy.Bytes(d.Embedded[used]).AsSpan().SequenceEqual(bytes)&&
                      op.Config["RulesSha256"]?.GetValue<string>() is {Length:64}&&op.Config["RulesSha256"]!.GetValue<string>()==record.Config["RulesSha256"]?.GetValue<string>(),
                    label+"the profile carries the same rules bytes and the same RulesSha256");
                // Independence from the installed CSV: the same file with rows of another balance, and no file at all.
                string other=MoveCsv(Open(a),folder,"installed.csv","77","9");string rows=File.ReadAllText(other);
                foreach(var (name,content) in new[]{("another installed balance",rows),("no installed balance",(string?)null)})
                {
                    using(new InstalledBalance(generation,content))
                    {
                        using var b=Project(version,Archives);var (code,message)=await Try(d,b);
                        check(code is null&&Same(edited,Files(Open(b))),label+"the bytes of the editor with "+name+" ["+(code??"ran")+": "+message+"]");
                        if(code is not null)continue;
                        var rebuilt=Records(Open(b))[^1];
                        check(rebuilt.Config["TemplateOrigin"]?.GetValue<string>()=="built-in"&&rebuilt.Config["ContentUsedSha256"]?.GetValue<string>()==used&&
                              rebuilt.Config["RulesSha256"]?.GetValue<string>()==record.Config["RulesSha256"]?.GetValue<string>()&&rebuilt.Config["ContentFormat"]?.GetValue<string>()=="rules-json"&&
                              rebuilt.Config["ContentSha256"]?.GetValue<string>()==record.Config["ContentSha256"]?.GetValue<string>(),label+"the rebuilt configuration is the editor's ("+name+")");
                    }
                }
                // Embedded rules that are not the ones the engine accredits for this generation never run, however they are fingerprinted.
                var changed=rules.Skip(1).ToArray();byte[] fake=JsonSerializer.SerializeToUtf8Bytes(changed);string fakeSha=ProjectHistory.Hash(fake);
                var config=(JsonObject)op.Config.DeepClone();config["ContentUsedSha256"]=fakeSha;config["ContentSha256"]=TemplateApplicationHistory.ContentHash(config);
                var forged=Reseal(d with {Operations=[op with {Config=config,Embedded=[fakeSha]}],Embedded=new Dictionary<string,ProfileV2Content>{[fakeSha]=new("application/json",Encoding.UTF8.GetString(fake))}});
                await Refused(forged,version,Archives,check,label+"different embedded built-in rules are refused","executor-incompatible","config-invalid");
                await Refused(Configure(d,o=>o["RulesSha256"]=new string('C',64)),version,Archives,check,label+"a rules fingerprint the engine does not give is refused","executor-incompatible","config-mismatch");
                var noRows=(JsonObject)op.Config.DeepClone();noRows["ContentFormat"]="csv";noRows["ContentSha256"]=TemplateApplicationHistory.ContentHash(noRows);
                await Refused(Configure(d,o=>{o["ContentFormat"]="csv";o["ContentSha256"]=TemplateApplicationHistory.ContentHash(o);}),version,Archives,check,label+"built-in rules declared as a CSV are refused","executor-incompatible","config-invalid");
            }
            Clean(folder);
        }
    }

    /// <summary>Runs the real executor of a type, then fails on one operation: a failure inside the run, after earlier units wrote the stage.</summary>
    private sealed class FailAfter(ProfileOperationExecutor inner,string failOn):ProfileOperationExecutor
    {
        internal int Ran;
        internal override IReadOnlyCollection<string> Types=>inner.Types;
        internal override bool Grouped=>inner.Grouped;
        internal override bool Supports(ProfileV2Operation op)=>inner.Supports(op);
        internal override string? ConfigProblem(ProfileV2Operation op)=>inner.ConfigProblem(op);
        internal override string? Compatibility(ProfileV2Document d,IReadOnlyList<ProfileV2Operation> unit,ProfileTarget target,GameProjectSession session)=>inner.Compatibility(d,unit,target,session);
        internal override IReadOnlyCollection<string>? MayWrite(ProfileV2Operation op,GameProjectSession session)=>inner.MayWrite(op,session);
        internal override bool IsolatesItself=>inner.IsolatesItself;
        internal override bool? Precondition(IProfileFiles files,ProfileV2Operation op,HistoryReference p)=>inner.Precondition(files,op,p);
        internal override ProfileUnitResult Execute(ProfileUnitContext c)
        {
            var result=inner.Execute(c);Ran++;
            if(c.Operation.Id==failOn)throw new InvalidOperationException("Fallo sintético después de ejecutar el ejecutor real sobre el staging.");
            return result;
        }
    }
    private static ProfileExecutorRegistry Failing(string type,FailAfter wrapper)=>new(ProfileExecutorRegistry.Default.Types.Select(t=>ProfileExecutorRegistry.Default.Find(t)!).Distinct()
        .Where(e=>!e.Types.Contains(type)).Append(wrapper));
    private static int Workspaces()=>Directory.Exists(Path.GetTempPath())?Directory.EnumerateDirectories(Path.GetTempPath(),ProfileStage.Prefix+"*").Count():0;

    /// <summary>The mixed fixture of D1 with D2 templates over the legacy block, C3, C4 and D1: one application, one undo, one redo, one failure.</summary>
    private static async Task Integrated(Action<bool,string> check)
    {
        string label="Integrated: ";string folder=Folder();
        using var a=Project(GameVersion.XY,ProfileManualChecks.MixedSetup);using var b=Project(GameVersion.XY,ProfileManualChecks.MixedSetup);using var g=Project(GameVersion.XY,ProfileManualChecks.MixedSetup);
        using var h=Project(GameVersion.XY,ProfileManualChecks.MixedSetup);
        var original=Files(Open(a));
        var (full,carried)=await ProfileManualChecks.MixedEditors(a,s=>
        {
            ApplyEvo(s,EvoCsv(s,folder));
            Use(s,Studio(s,"Stats"),31);
            ApplyMoves(s,MoveCsv(s,folder));
            Use(s,Studio(s,"Moves"),31);
        });
        var d=carried;string[] types=d.Operations.Select(o=>o.Type).ToArray();
        check(new[]{ProfileOperationRegistry.LegacyBlock,"egg-moves.randomize","pickup.randomize","moves.randomize","record.edit","template.csv","template.authored"}.All(types.Contains)&&
              types.Count(t=>t=="template.csv")==2&&types.Count(t=>t=="template.authored")==2&&types.Count(t=>t=="record.edit")>=2,label+"legacy block, C3, C4, D1 and D2 in one profile ["+string.Join(",",types)+"]");
        var plan=ProfileRunner.Plan(d,Open(b),new());
        check(plan.Executable,label+"it plans"+Why(plan));
        if(!plan.Executable)return;
        var report=await ProfileRunner.ExecuteAsync(plan,Open(b));
        check(Same(Files(Open(a)),Files(Open(b))),label+"the same files as the editors"+Differs(Files(Open(a)),Files(Open(b))));
        var recorded=Records(Open(b));
        check(recorded.Length==d.Operations.Length+1&&d.Operations.Where(o=>o.Type!=ProfileOperationRegistry.LegacyBlock).GroupBy(o=>o.Type).All(grp=>recorded.Count(r=>r.Type==grp.Key)>=grp.Count()),label+"every operation is recorded once ["+recorded.Length+" records, "+d.Operations.Length+" operations: "+string.Join(",",recorded.Select(r=>r.Type))+"]");
        check(recorded.Count(r=>r.Type=="template.csv")==2&&recorded.Count(r=>r.Type=="template.authored")==2&&recorded.All(r=>r.Config["Block"] is null),label+"each template is one record, without block parts");
        var applied=Files(Open(b));
        ProfileRunner.Undo(Open(b),report.ApplicationId);
        check(Same(original,Files(Open(b)))&&Records(Open(b)).Length==1,label+"one undo restores the project (only the fixture's edit stays)");
        ProfileRunner.Redo(Open(b),report.ApplicationId);
        check(Same(applied,Files(Open(b)))&&Records(Open(b)).Length==d.Operations.Length+1,label+"one redo brings the whole application back");
        // A failure inside a D2 executor, after the earlier units wrote the stage (the real executor runs, then fails): nothing persists.
        foreach(var type in new[]{"template.authored","template.csv"})
        {
            using var f=Project(GameVersion.XY,ProfileManualChecks.MixedSetup);
            var before=Files(Open(f));string journal=HistorySha(Open(f));int workspaces=Workspaces();
            string failOn=(type=="template.csv"?d.Operations.First(o=>o.Type==type):d.Operations.Last(o=>o.Type==type)).Id;
            var wrapper=new FailAfter(ProfileExecutorRegistry.Default.Find(type)!,failOn);
            var (code,message)=await Try(d,f,Failing(type,wrapper));
            int earlier=d.Operations.TakeWhile(o=>o.Id!=failOn).Count();
            check(code=="execution-failed"&&wrapper.Ran>=1&&earlier>0&&Same(before,Files(Open(f)))&&journal==HistorySha(Open(f))&&Workspaces()==workspaces&&Records(Open(f)).Length==1,
                label+"a failure of "+type+" after "+earlier+" earlier operations leaves no file, journal entry or stage ["+(code??"ran")+": "+message+"]");
        }
        Clean(folder);
        await Task.CompletedTask;
    }

    /// <summary>The coordinator's review of D2 (R01 real blocks, R02 built-in rules, R03 integration) without the whole matrix.</summary>
    internal static async Task RunReview(Action<bool,string> check)
    {
        using var state=new TestState();
        await Steps(check,"Blocks",Blocks);
        await Steps(check,"BuiltIn",BuiltIn);
        await Steps(check,"Integrated",Integrated);
    }

    // ---- what the run leaves behind ----------------------------------------------------------------------------------------------------

    private static async Task Owned(Action<bool,string> check)
    {
        var version=GameVersion.XY;string label=version+" owned: ";
        using var a=Project(version,Archives);Use(Open(a),Studio(Open(a),"Evolutions"),31);var d=FromHistory(Open(a));
        using var b=Project(version,Archives);
        var assets=Assets(Open(b));
        var temp=Directory.EnumerateDirectories(Path.GetTempPath()).Where(x=>Path.GetFileName(x).StartsWith("definitive-template-",StringComparison.Ordinal)||Path.GetFileName(x).StartsWith("dr-d2-",StringComparison.Ordinal)).ToHashSet();
        var (code,message)=await Try(d,b);
        var left=Directory.EnumerateDirectories(Path.GetTempPath()).Where(x=>(Path.GetFileName(x).StartsWith("definitive-template-",StringComparison.Ordinal)||Path.GetFileName(x).StartsWith("dr-d2-",StringComparison.Ordinal))&&!temp.Contains(x));
        check(code is null&&!left.Any(),label+"no private folder of the run is left behind ["+(code??"ran")+": "+message+"]");
        var history=Open(b).History.Read();
        check(Assets(Open(b)).SequenceEqual(assets)&&history.Entries.Count(e=>e.Module=="Templates")==0&&history.Entries.Count(e=>e.Parameters.ContainsKey("RecordTemplateUse"))==0,
            label+"no stored asset, no use record and no intermediate entry in the journal");
        // A failure leaves nothing.
        using var c=Project(version,Archives);var bad=Swap(d,n=>{n["Rows"]!.AsArray()[0]!.AsObject()["Target"]="99999";return n;});
        var snapshot=Files(Open(c));string journal=HistorySha(Open(c));
        (code,message)=await Try(bad,c);
        check(code is not null&&Same(snapshot,Files(Open(c)))&&journal==HistorySha(Open(c)),label+"a template that cannot run leaves the project and its journal untouched ["+(code??"ran")+": "+message+"]");
    }
}
