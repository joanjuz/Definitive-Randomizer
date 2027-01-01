using System.IO;
using System.Text.Json.Nodes;
using pk3DS.Core;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using static ProfileSecondaryChecks;

/// <summary>
/// Profile V2 executors of the independent native mechanics (P1.4-D4-A): <c>patch.cro-integrity</c>, <c>trades.accept-any</c>,
/// <c>patch.o-power</c>, <c>patch.shiny-rate</c> and <c>patch.gen7-adjustments</c>. The reference is the installer: it saves on project A, a
/// profile is made from that history, the runner applies it on an identical project B, and the profile rebuilt from B runs again on C.
/// Synthetic binaries, CROs and texts built by the tests (none is an original resource); no ROM, not in game. Equal bytes here do not attest
/// the exact reproduction of a real ROM.
/// </summary>
internal static class ProfileNativeChecks
{
    private sealed record Case(string Type,string Label,GameVersion[] Games,Action<Fixture> Setup,Action<GameProjectSession> Apply,bool Conditions=true);

    // ---- synthetic fixtures ---------------------------------------------------------------------------------------------------

    /// <summary>Two CROs with valid regions and stale inline hashes, and a static.crr whose table does not credit them.</summary>
    internal static void Cros(Fixture f)
    {
        File.WriteAllBytes(Path.Combine(f.Game.RomFS,"A.cro"),CroIntegrityChecks.Cro(1));File.WriteAllBytes(Path.Combine(f.Game.RomFS,"B.cro"),CroIntegrityChecks.Cro(2));
        string crr=Path.Combine(f.Game.RomFS,".crr","static.crr");Directory.CreateDirectory(Path.GetDirectoryName(crr)!);
        byte[] table=Enumerable.Repeat((byte)0xA5,0x400).ToArray();BitConverter.GetBytes(0x380).CopyTo(table,0x350);BitConverter.GetBytes(2).CopyTo(table,0x354);
        File.WriteAllBytes(crr,table);
    }
    /// <summary>The project's code.bin, at least <paramref name="size"/> bytes, with the Gen6 TM table a project needs to open.</summary>
    private static byte[] Code(Fixture f,int size)
    {
        string path=Path.Combine(f.Game.ExeFS,"code.bin");byte[] code=File.Exists(path)?File.ReadAllBytes(path):[];
        if(code.Length<size){int old=code.Length;Array.Resize(ref code,size);code.AsSpan(old).Fill(0xA5);}
        if(f.Game.Generation==6&&code.AsSpan(0x400000).IndexOf(GameMachine6Service.Signature)<0)
        {
            GameMachine6Service.Signature.CopyTo(code,0x400C00);
            for(int i=0;i<107;i++)BitConverter.GetBytes((ushort)(i+1)).CopyTo(code,0x400C08+i*2);
        }
        return code;
    }
    private static void Save(Fixture f,byte[] code)=>File.WriteAllBytes(Path.Combine(f.Game.ExeFS,"code.bin"),code);
    /// <summary>The vanilla PID loop and the «Everything Shiny» condition, located by their signatures.</summary>
    private static void ShinyInto(byte[] code)
    {
        new byte[]{0x23,0x00,0xD4,0xE5,0x01,0x50,0x85,0xE2,0x05,0x00,0x50,0xE1,0xDE,0xFF,0xFF,0xCA}.CopyTo(code,0x1000);
        new byte[]{0x00,0x20,0x22,0xE0,0x02,0x30,0x21,0xE2,0x03,0x20,0x92,0xE1,0x1C,0x00,0x00,0x0A}.CopyTo(code,0x2000);
    }
    internal static void Shiny(Fixture f){var code=Code(f,f.Game.Generation==6?0x402000:0x8000);ShinyInto(code);Save(f,code);}
    private static void ShinyApplied(Fixture f){Shiny(f);var s=new GameShinyRateService(f.Session);var p=s.Preview(300,true);s.Apply(p.File,p.Changes,false);}
    private static void ApplyShiny(GameProjectSession s,int rerolls,bool everything,bool restore=false){var e=new GameShinyRateService(s);var p=e.Preview(rerolls,everything,restore);e.Apply(p.File,p.Changes,restore);}
    /// <summary>The obedience table of Sun/Moon or Ultra Sun/Ultra Moon and the literal that points to it (Gen7AdjustmentChecks).</summary>
    internal static void Obedience(Fixture f)
    {
        var (table,literal)=f.Game.USUM?(0x4C4644,0x21BD64):(0x49E390,0x213C0C);
        byte[] code=new byte[(table+0x100+0x1FF)&~0x1FF];new byte[]{20,35,50,65,80,100}.CopyTo(code,table);
        BitConverter.GetBytes((uint)(0x100000+table)).CopyTo(code,literal);Save(f,code);
    }
    /// <summary>
    /// A synthetic story text for Spanish (6) and English (2) whose file 366 has, in lines 6 and 16, the anchors the hint looks for. Its lines
    /// are the test's own, not the game's.
    /// </summary>
    internal static void StoryText(Fixture f)
    {
        var reference=f.Game.GetGARCReference("storytext");
        foreach(var (language,anchor) in new[]{(2,"Ultra Warp Ride"),(6,"Ultraviaje dimensional")})
        {
            var relative=reference.GetRelativeGARC(language);
            byte[][] members=Enumerable.Range(0,367).Select(i=>TextFile.GetBytes(f.Game,i==366?
                Enumerable.Range(0,17).Select(l=>l is 6 or 16?"Prueba sintética · "+anchor+" "+l:"Línea sintética "+l).ToArray():["Texto sintético "+i])).ToArray();
            f.WriteGarc(Path.Combine(f.Game.RomFS,relative.Reference),members,relative);
        }
    }
    /// <summary>One code.bin with the O-Power table, the trades of XY, the shiny routine and the Gen6 TM table (mixed profile).</summary>
    private static void Combined(Fixture f)
    {
        var code=Code(f,0x487000);
        GameOPowerService.Signature.CopyTo(code,0x400100);int offset=0x400100+GameOPowerService.Signature.Length;
        for(int i=0;i<65;i++)
        {
            int at=offset+22*i;code[at]=(byte)(i%3);code[at+1]=2;code[at+3]=5;code[at+4]=6;
            foreach(int n in new[]{6,8,10,12})BitConverter.GetBytes((ushort)(i+n)).CopyTo(code,at+n);
            code[at+14]=1;code[at+15]=4;BitConverter.GetBytes((ushort)100).CopyTo(code,at+18);code[at+20]=255;
        }
        for(int i=0;i<3;i++){BitConverter.GetBytes(GameTrade6Service.XYExpected[i]).CopyTo(code,GameTrade6Service.XYRequests[i]);BitConverter.GetBytes((ushort)(i+1)).CopyTo(code,GameTrade6Service.XYOffers[i]);}
        ShinyInto(code);Save(f,code);Cros(f);
    }
    private static void EditOPower(GameProjectSession s,int id=5)
    {
        var e=new GameOPowerService(s);var v=EditorValues.Flatten(e.Read(id));v["PlayerCost"]=v["PlayerCost"]==9?10:9;v["Efficacy"]=300;e.Save(id,v);
    }
    private static void AcceptAny(GameProjectSession s){var e=new GameTrade6Service(s);e.Apply(e.Preview(new Dictionary<string,int>{{"Offers",0}},[1]));}
    private static void Repair(GameProjectSession s,bool crr){var e=new GameCroIntegrityService(s);e.Apply(e.Preview(crr));}

    internal static IEnumerable<RealCase> Real()=>Cases().Select(c=>new RealCase("D4-A",c.Type,c.Label,c.Games,c.Apply));
    private static IEnumerable<Case> Cases()
    {
        GameVersion[] gen6=[GameVersion.XY,GameVersion.ORAS];
        yield return new("patch.cro-integrity","CRO hashes (UpdateCRR=false)",[GameVersion.XY,GameVersion.USUM],Cros,s=>Repair(s,false),Conditions:false);
        yield return new("patch.cro-integrity","CRO hashes and CRR (UpdateCRR=true)",[GameVersion.XY,GameVersion.USUM],Cros,s=>Repair(s,true),Conditions:false);
        yield return new("trades.accept-any","accept any Pokémon",gen6,f=>Trade6Checks.Setup(f),AcceptAny,Conditions:false);
        yield return new("patch.o-power","O-Power record",gen6,f=>OPowerChecks.Setup(f),s=>EditOPower(s));
        yield return new("patch.shiny-rate","shiny apply",[GameVersion.XY,GameVersion.USUM],Shiny,s=>ApplyShiny(s,300,true));
        yield return new("patch.shiny-rate","shiny restore",[GameVersion.XY],ShinyApplied,s=>ApplyShiny(s,125,false,true));
        yield return new("patch.gen7-adjustments","traded obedience",[GameVersion.SM,GameVersion.USUM],Obedience,s=>Gen7Adjustments.ApplyObedience(s,Gen7Adjustments.PreviewObedience(s)!));
        yield return new("patch.gen7-adjustments","Ultra Warp Ride hint",[GameVersion.USUM],StoryText,s=>{var (files,changes)=Gen7Adjustments.PreviewUltraWarpHint(s);Gen7Adjustments.ApplyUltraWarpHint(s,files,changes);});
    }

    /// <param name="part">One family (XY, ORAS, SM, USUM) or "rules"; null runs everything.</param>
    internal static async Task Run(Action<bool,string> check,string? part=null)
    {
        using var state=new TestState();
        Registry(check);
        foreach(var item in Cases())
            foreach(var version in item.Games.Where(g=>part is null||g.ToString()==part))
            {
                try{await Module(version,item,check);}
                catch(Exception e){check(false,version+" "+item.Label+": "+e.GetType().Name+" "+e.Message);}
            }
        if(part is not (null or "rules"))return;
        await Steps(check,"CRO inventory and idempotence",CroScenarios);
        await Steps(check,"No implicit repair",NoImplicitRepair);
        await Steps(check,"Code names",Names);
        await Steps(check,"Offers",Offers);
        await Steps(check,"Shiny apply and restore",ShinyBoth);
        await Steps(check,"O-Power fields",OPowerFields);
        await Steps(check,"Variants",Variants);
        await Steps(check,"Mixed",Mixed);
    }
    private static async Task Steps(Action<bool,string> check,string label,Func<Action<bool,string>,Task> run)
    {
        try{await run(check);}catch(Exception e){check(false,label+": "+e.GetType().Name+" "+e.Message);}
    }

    internal static void Registry(Action<bool,string> check)
    {
        check(Profile3dsNative.Types.All(t=>ProfileExecutorRegistry.Default.Find(t) is Profile3dsExecutor&&ProfileOperationRegistry.Default.Find(t) is {Executable:true,Kind:OperationTypeRegistry.NativePatch})&&
              Profile3dsNative.All().SelectMany(e=>e.Types).Order(StringComparer.Ordinal).SequenceEqual(Profile3dsNative.Types.Order(StringComparer.Ordinal)),"Registry_EveryD4ATypeHasOneExecutor");
        int executable=ProfileOperationRegistry.Default.All.Count(c=>c.Executable&&c.Platforms.Contains("3ds"));
        // 48 after D4-A; D4-B adds its seven (ProfileGameplayChecks) and D4-C its six (ProfileAddonChecks); later came the type chart and the moves of the pre-evolutions.
        check(executable==48+2+Profile3dsGameplay.Types.Length+Profile3dsAddons.Types.Length+Profile3dsAnalysis.Types.Length&&Profile3dsExecutors.Every.Distinct().Count()==Profile3dsExecutors.Every.Length,"Registry_48ExecutableTypesPlusD4BAndD4C ["+executable+"]");
        string[] later=["template.stats","patch.cro-recipes"];
        check(later.All(t=>ProfileExecutorRegistry.Default.Find(t) is null&&ProfileOperationRegistry.Default.Find(t) is {Executable:false}),"Registry_StatsAndCroRecipesStayWithoutExecutor");
        check(ProfileOperationRegistry.Default.Find("patch.cro-recipes") is {Portable:false}&&ProfileOperationRegistry.Default.Find("patch.o-power")!.Families.SetEquals(["XY","ORAS"])&&
              ProfileOperationRegistry.Default.Find("patch.gen7-adjustments")!.Families.SetEquals(["SM","USUM"])&&ProfileOperationRegistry.Default.Find("patch.shiny-rate")!.Families.Count==4&&
              ProfileOperationRegistry.Default.Find("patch.cro-integrity")!.Families.Count==4&&ProfileOperationRegistry.Default.Find("trades.accept-any")!.Families.Count==4,"Registry_FamiliesFollowTheServices");
        check(Profile3dsNative.Types.All(t=>ProfileOperationRegistry.Default.Find(t) is {CroModes.Count:0,RngModes:var r}&&r.SetEquals([ProfileOperationRegistry.RngNone])),
            "Registry_NativeMechanicsDrawNothingAndCarryNoCroMode");
    }

    private static ProfileV2Document Edit(ProfileV2Document d,Func<ProfileV2Operation,ProfileV2Operation> edit)=>With(d,d.Operations.Select(edit).ToArray());

    private static async Task Module(GameVersion version,Case item,Action<bool,string> check)
    {
        string label=version+" "+item.Label+": ";
        using var a=Project(version,item.Setup);using var b=Project(version,item.Setup);using var c=Project(version,item.Setup);
        int earlier=Records(Open(a)).Length;var original=Files(Open(a));
        item.Apply(Open(a));
        var edited=Files(Open(a));var records=Records(Open(a));
        check(!Same(original,edited)&&records.Length==earlier+1&&records[^1].Type==item.Type&&records[^1].Rng is null,label+"the installer records the mechanic ["+records.LastOrDefault()?.Type+"]");
        var reference=records[^1];
        var full=FromHistory(Open(a));var op=full.Operations[^1];
        var d=With(full,op with {After=[]});
        check(item.Conditions?op.Preconditions.Any(p=>p.Kind is "record" or "file"):op.Preconditions.All(p=>p.Kind=="operation"),
            label+(item.Conditions?"the bytes it changes travel as conditions":"it carries no byte condition (the installer checks its signatures)"));
        check(!op.Config.ToJsonString().Contains(Convert.ToBase64String(File.ReadAllBytes(Path.Combine(a.Game.ExeFS,"code.bin"))[..48]),StringComparison.Ordinal)&&d.Embedded.Count==0,
            label+"the profile carries the instruction, never a payload");
        var target=Open(b);var outer=SeedIntegrationChecks.Perturb();
        var plan=ProfileRunner.Plan(d,target,new());
        check(plan.Executable&&Same(original,Files(target)),label+"the profile of that history plans without writing"+Why(plan));
        if(!plan.Executable)return;
        var report=await ProfileRunner.ExecuteAsync(plan,target);
        check(Same(edited,Files(Open(b))),label+"the profile writes the same bytes as the installer"+Differs(edited,Files(Open(b))));
        check(SeedIntegrationChecks.Untouched(outer),label+"the outer generator and static states come back untouched");
        var record=Records(Open(b))[^1];
        check(record.Type==item.Type&&ProfileEquivalence.Difference(item.Type,reference.Config,record.Config,new Dictionary<string,byte[]>(),new Dictionary<string,byte[]>()) is null&&record.Rng is null&&
              record.Preconditions.Length==reference.Preconditions.Length,label+"Historial V3 records the same instruction, parameters and conditions, without a seed");
        check(ProfileOperationRegistry.Rank(report.Potential)<=ProfileOperationRegistry.Rank(op.Reproduction.Potential)&&!report.Verified&&record.Reproduction.Verified is null&&
              record.Reproduction.Potential==reference.Reproduction.Potential&&record.Coverage==reference.Coverage,label+"coverage and potential are kept, never raised, never verified");
        var rebuilt=FromHistory(Open(b));var again=rebuilt.Operations[^1];
        check(again.Id==op.Id&&again.Rng.Mode==ProfileOperationRegistry.RngNone&&again.Preconditions.Length==op.Preconditions.Length&&again.Type==op.Type,
              label+"the rebuilt profile keeps identity, no seed and its conditions");
        var (code,message)=await Try(With(rebuilt,again with {After=[]}),c);
        check(code is null&&Same(edited,Files(Open(c))),label+"the rebuilt profile gives the same bytes again ["+(code??"ran")+": "+message+"]");

        // Strict configuration: nothing unknown is ignored, nothing missing is filled in, no other instruction is accepted.
        await Refused(Configure(d,o=>o["Surprise"]=1),version,item.Setup,check,label+"an unknown option blocks","config-invalid");
        string removed=op.Config.Select(p=>p.Key).First();
        await Refused(Configure(d,o=>o.Remove(removed)),version,item.Setup,check,label+"a missing «"+removed+"» blocks","config-invalid");
        if(item.Type=="trades.accept-any")
        {
            await Refused(Configure(d,o=>o["Options"]!["Offers"]=1),version,item.Setup,check,label+"randomizing the offers is another type","config-invalid");
            await Refused(Configure(d,o=>o["Scope"]=new JsonArray(1)),version,item.Setup,check,label+"a partial scope blocks","config-invalid");
            // The offers are already accepted: running it again changes nothing and keeps the semantics of an operation without changes.
            var before=Files(Open(a));int count=Records(Open(a)).Length;
            (code,message)=await Try(d,a);
            check(code is null&&Same(before,Files(Open(a)))&&Records(Open(a)).Length==count+1&&Records(Open(a))[^1].Type=="trades.accept-any",label+"reapplying it writes nothing ["+(code??"ran")+": "+message+"]");
            return;
        }
        await Refused(Configure(d,o=>o["Instruction"]="usum.disguise-unlock"),version,item.Setup,check,label+"another instruction blocks","config-invalid");
        await Refused(Configure(d,o=>o["Requires"]!["Capability"]="patch.disguise"),version,item.Setup,check,label+"another capability blocks","config-invalid");
        await Refused(Configure(d,o=>o["State"]="removed2"),version,item.Setup,check,label+"another state blocks","config-invalid");
        string other=version==GameVersion.XY?"ORAS":version==GameVersion.ORAS?"XY":version==GameVersion.SM?"USUM":"SM";
        await Refused(Configure(d,o=>o["Requires"]!["Game"]=other),version,item.Setup,check,label+"a mechanic recorded in another game blocks","executor-incompatible");
        await Refused(Configure(d,o=>o["Parameters"]!["Extra"]="1"),version,item.Setup,check,label+"an unknown parameter blocks","config-invalid");
        if(item.Type=="patch.cro-integrity")
        {
            // The repair recomputes every hash from the files it finds: the bytes of its author's project are not a condition. Profiles made
            // before still carry them, and they apply on any project.
            using var old=Project(version,item.Setup);
            (code,message)=await Try(Edit(d,o=>o with {Preconditions=[..reference.Preconditions.Where(p=>p.Kind is "record" or "file").Select(p=>p with {Sha256=new string('A',64)})]}),old);
            check(reference.Preconditions.Any(p=>p.Kind is "record" or "file")&&code is null&&Same(edited,Files(Open(old))),label+"a profile with the bytes of another project still repairs ["+(code??"ran")+": "+message+"]");
            var repaired=Files(Open(a));(code,message)=await Try(d,a);
            check(code is null&&Same(repaired,Files(Open(a))),label+"reapplying it writes nothing ["+(code??"ran")+": "+message+"]");
            return;
        }
        // Conditions: never dropped to make it portable, never ignored when wrong.
        await Refused(Edit(d,o=>o with {Preconditions=o.Preconditions.Where(p=>p.Kind=="operation").ToArray()}),version,item.Setup,check,label+"without its byte conditions it is refused","precondition-missing");
        await Refused(Edit(d,o=>o with {Preconditions=o.Preconditions.Select(p=>p.Kind is "record" or "file"?p with {Sha256=new string('A',64)}:p).ToArray()}),version,item.Setup,check,
            label+"an altered condition blocks before writing","precondition-failed");
        // Reapplied on the installed project: the bytes it declared are no longer there.
        var installed=Files(Open(a));string journal=HistorySha(Open(a));
        (code,message)=await Try(d,a);
        check(code=="precondition-failed"&&Same(installed,Files(Open(a)))&&journal==HistorySha(Open(a)),label+"reapplying it over the installed state blocks without changes ["+(code??"ran")+"]");
    }

    // ---- CRO/CRR: inventory, dependencies, idempotence, CRR option ------------------------------------------------------------

    private static async Task CroScenarios(Action<bool,string> check)
    {
        foreach(bool crr in new[]{false,true})
        {
            string label="CRO "+(crr?"and CRR":"only")+": ";
            using var a=Project(GameVersion.XY,Cros);using var b=Project(GameVersion.XY,Cros);
            string table=Path.Combine(b.Game.RomFS,".crr","static.crr");byte[] crrBefore=File.ReadAllBytes(table);
            Repair(Open(a),crr);
            var full=FromHistory(Open(a));var op=full.Operations[^1];var d=With(full,op with {After=[]});
            check(op.Config["Settings"]!["UpdateCRR"]!.GetValue<bool>()==crr&&op.Config["Parameters"]!["CROCount"]!.GetValue<string>()=="2"&&
                  op.Config["Instruction"]!.GetValue<string>()==(crr?ProfileCroIntegrityExecutor.CroAndCrr:ProfileCroIntegrityExecutor.Cro),label+"the recorded decision is the profile's, never today's default");
            var (code,message)=await Try(d,b);
            check(code is null&&Same(Files(Open(a)),Files(Open(b))),label+"it repairs as the tool did ["+(code??"ran")+": "+message+"]");
            check(crr!=File.ReadAllBytes(table).SequenceEqual(crrBefore),label+(crr?"static.crr is rebuilt":"static.crr is left as it was"));
            var crrRecord=Records(Open(b))[^1];
            check(crrRecord.Dependencies.Count(x=>x.Ref.EndsWith(".cro",StringComparison.OrdinalIgnoreCase))==2,label+"the record names every CRO of the inventory");
            check(new GameCroIntegrityService(Open(b)).Preview(crr).Changes.Count==0,label+"the result is consistent: a second repair finds nothing");
            // Idempotent: the same repair, without the conditions of a state that is gone, writes nothing.
            var bare=Edit(d,o=>o with {Preconditions=[]});var repaired=Files(Open(b));int count=Records(Open(b)).Length;
            var plan=ProfileRunner.Plan(bare,Open(b),new());
            ProfileRunReport? report=plan.Executable?await ProfileRunner.ExecuteAsync(plan,Open(b)):null;
            check(report is not null&&Same(repaired,Files(Open(b)))&&Records(Open(b)).Length==count+1&&report.Units[0].Files.Length==0&&report.Units[0].Warnings.Any(w=>w.Contains("correcta",StringComparison.Ordinal)),
                label+"repeating it over a correct project writes nothing and says so"+Why(plan));
            // Another inventory: one more CRO, or a CRR whose table no longer matches.
            using(var g=Project(GameVersion.XY,f=>{Cros(f);File.WriteAllBytes(Path.Combine(f.Game.RomFS,"C.cro"),CroIntegrityChecks.Cro(3));}))
            {
                var before=Files(Open(g));(code,message)=await Try(d,g);
                check(code=="executor-incompatible"&&Same(before,Files(Open(g))),label+"another CRO inventory blocks before writing ["+(code??"ran")+"]");
            }
            // A dependency changed elsewhere: the conditions hold (the hash header is the same), the inputs do not: exact reproduction is not credited.
            using(var g=Project(GameVersion.XY,f=>{Cros(f);string path=Path.Combine(f.Game.RomFS,"B.cro");byte[] cro=File.ReadAllBytes(path);cro[^1]^=0x5A;File.WriteAllBytes(path,cro);}))
            {
                plan=ProfileRunner.Plan(d,Open(g),new());
                check(plan.Executable&&plan.InputsMatch.GetValueOrDefault(op.Id)==false&&plan.Notes.Any(n=>n.Contains("huellas de entrada",StringComparison.Ordinal)),label+"a CRO with other content keeps the rules but not the exact reproduction"+Why(plan));
            }
        }
        // Without static.crr the option that rebuilds it is refused.
        using(var a=Project(GameVersion.USUM,Cros))
        using(var g=Project(GameVersion.USUM,f=>{Cros(f);File.Delete(Path.Combine(f.Game.RomFS,".crr","static.crr"));}))
        {
            Repair(Open(a),true);var full=FromHistory(Open(a));var d=With(full,full.Operations[^1] with {After=[]});
            var (code,_)=await Try(d,g);
            check(code is "executor-incompatible" or "precondition-failed","CRO and CRR: a project without static.crr refuses the CRR option ["+code+"]");
        }
    }

    /// <summary>A mechanic that does not declare a repair never gets one, and the independent repair changes no later CRO mode.</summary>
    private static async Task NoImplicitRepair(Action<bool,string> check)
    {
        Action<Fixture> setup=f=>{Cros(f);Shiny(f);};
        using var a=Project(GameVersion.XY,setup);using var b=Project(GameVersion.XY,setup);
        var cros=Directory.GetFiles(b.Game.RomFS,"*.cro").ToDictionary(p=>Path.GetFileName(p),File.ReadAllBytes);
        ApplyShiny(Open(a),300,false);
        var full=FromHistory(Open(a));var (code,message)=await Try(With(full,full.Operations[^1] with {After=[]}),b);
        check(code is null&&cros.All(p=>File.ReadAllBytes(Path.Combine(b.Game.RomFS,p.Key)).SequenceEqual(p.Value))&&Same(Files(Open(a)),Files(Open(b))),
            "No implicit repair: Shiny Rate leaves stale CROs as they are ["+(code??"ran")+": "+message+"]");
        var mode=CroPreventiveIntegrity.Mode;var editorMode=CroPreventiveIntegrity.EditorMode;
        Repair(Open(a),true);full=FromHistory(Open(a));
        (code,message)=await Try(With(full,full.Operations[^1] with {After=[]}),b);
        check(code is null&&CroPreventiveIntegrity.Mode==mode&&CroPreventiveIntegrity.EditorMode==editorMode&&Records(Open(b))[^1].Config[CroPreventiveIntegrity.Key] is null,
            "No implicit repair: the independent repair changes no CRO mode and records none ["+(code??"ran")+": "+message+"]");
    }

    /// <summary>The one ExeFS code resource, whether the project names it «code.bin» or «.code.bin».</summary>
    private static async Task Names(Action<bool,string> check)
    {
        foreach(var (label,version,setup,apply) in new (string,GameVersion,Action<Fixture>,Action<GameProjectSession>)[]
            {("Shiny Rate",GameVersion.XY,Shiny,s=>ApplyShiny(s,300,true)),("O-Power",GameVersion.ORAS,f=>OPowerChecks.Setup(f),s=>EditOPower(s)),
             ("obedience",GameVersion.USUM,Obedience,s=>Gen7Adjustments.ApplyObedience(s,Gen7Adjustments.PreviewObedience(s)!)),("trades",GameVersion.XY,f=>Trade6Checks.Setup(f),AcceptAny)})
        {
            using var a=Project(version,setup);using var b=Project(version,setup,hidden:true);
            apply(Open(a));var full=FromHistory(Open(a));
            var (code,message)=await Try(With(full,full.Operations[^1] with {After=[]}),b);
            check(code is null&&Same(Norm(Files(Open(a))),Norm(Files(Open(b))))&&File.Exists(Path.Combine(b.Game.ExeFS,".code.bin"))&&!File.Exists(Path.Combine(b.Game.ExeFS,"code.bin")),
                "Code names: "+label+" recorded on code.bin runs on a project that names it .code.bin ["+(code??"ran")+": "+message+"]");
        }
    }

    /// <summary>Accepting any Pokémon clears the requests and keeps every offer: nothing is drawn.</summary>
    private static async Task Offers(Action<bool,string> check)
    {
        foreach(var version in new[]{GameVersion.XY,GameVersion.ORAS})
        {
            using var a=Project(version,f=>Trade6Checks.Setup(f));using var b=Project(version,f=>Trade6Checks.Setup(f));
            AcceptAny(Open(a));var full=FromHistory(Open(a));var op=full.Operations[^1];
            var (code,message)=await Try(With(full,op with {After=[]}),b);
            byte[] code2=File.ReadAllBytes(Path.Combine(b.Game.ExeFS,"code.bin"));bool oras=version==GameVersion.ORAS;
            int[] offers=oras?GameTrade6Service.ORASOffers:GameTrade6Service.XYOffers,requests=oras?GameTrade6Service.ORASRequests:GameTrade6Service.XYRequests;
            check(code is null&&offers.Select((at,i)=>BitConverter.ToUInt16(code2,at)==i+1).All(x=>x)&&requests.All(at=>BitConverter.ToUInt16(code2,at)==0)&&
                  op.Config["Options"]!["Offers"]!.GetValue<int>()==0&&op.Rng.Mode==ProfileOperationRegistry.RngNone,version+" offers: requests cleared, offers kept, no seed ["+(code??"ran")+": "+message+"]");
            if(oras)check(GameTrade6Service.SelectorOffsets.Select((at,i)=>code2.AsSpan(at,4).SequenceEqual(GameTrade6Service.SelectorPatched[i])).All(x=>x),"ORAS offers: the PC selector is patched as the editor does");
        }
        // An unknown request or ORAS selector: the installer's own signatures refuse it.
        using(var a=Project(GameVersion.ORAS,f=>Trade6Checks.Setup(f)))
        using(var g=Project(GameVersion.ORAS,f=>{var (path,bytes)=Trade6Checks.Setup(f);bytes[GameTrade6Service.SelectorOffsets[0]]^=0xFF;File.WriteAllBytes(path,bytes);}))
        {
            AcceptAny(Open(a));var full=FromHistory(Open(a));var before=Files(Open(g));
            var (code,_)=await Try(With(full,full.Operations[^1] with {After=[]}),g);
            check(code=="executor-incompatible"&&Same(before,Files(Open(g))),"ORAS offers: an unknown PC selector blocks before writing ["+code+"]");
        }
    }

    /// <summary>Apply, then restore the original instruction, in one profile; the restoration needs no backup.</summary>
    private static async Task ShinyBoth(Action<bool,string> check)
    {
        foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})
        {
            using var a=Project(version,Shiny);using var b=Project(version,Shiny);
            var original=Files(Open(a));
            ApplyShiny(Open(a),300,true);var applied=Files(Open(a));ApplyShiny(Open(a),125,false,true);
            var full=FromHistory(Open(a));var ops=full.Operations[^2..];
            check(ops.Select(o=>o.Config["Instruction"]!.GetValue<string>()).SequenceEqual([ProfileShinyRateExecutor.Apply,ProfileShinyRateExecutor.Restore])&&
                  ops[1].Config["State"]!.GetValue<string>()=="removed",version+" shiny: apply and restore are two instructions");
            var (code,message)=await Try(With(full,ops.Select(o=>o with {After=[]}).ToArray()),b);
            check(code is null&&Same(Files(Open(a)),Files(Open(b)))&&Same(original,Files(Open(b)))&&Records(Open(b)).TakeLast(2).Select(r=>r.Config["State"]!.GetValue<string>()).SequenceEqual(["applied","removed"]),
                version+" shiny: applied and restored by the profile to the original instruction ["+(code??"ran")+": "+message+"]");
            // Another rate, and an «Everything Shiny» the target cannot hold.
            var d=With(full,ops[0] with {After=[]});
            using(var g=Project(version,Shiny))
            {
                var before=Files(Open(g));
                var (other,_)=await Try(Configure(d,o=>o["Settings"]!["Rerolls"]=o["Settings"]!["Rerolls"]!.GetValue<int>()+1),g);
                check(other=="config-mismatch"&&Same(before,Files(Open(g))),version+" shiny: a rate the table cannot give exactly is refused, never rounded ["+other+"]");
                var (invalid,_)=await Try(Configure(d,o=>o["Settings"]!["Rerolls"]=0),g);
                var (restore,_)=await Try(With(full,ops[1] with {After=[],Config=Mutate(ops[1].Config,o=>o["Settings"]!["Everything"]=true)}),g);
                check(invalid=="config-invalid"&&restore=="config-invalid"&&Same(before,Files(Open(g))),version+" shiny: invalid settings never reach the service ["+invalid+", "+restore+"]");
            }
            using(var g=Project(version,f=>{Shiny(f);string path=Path.Combine(f.Game.ExeFS,"code.bin");byte[] code2=File.ReadAllBytes(path);code2.AsSpan(0x2000,16).Clear();File.WriteAllBytes(path,code2);}))
            {
                var (missing,_)=await Try(d,g);
                check(missing=="executor-incompatible",version+" shiny: «Everything Shiny» without its signature is refused ["+missing+"]");
            }
            _=applied;
        }
    }
    private static JsonObject Mutate(JsonObject config,Action<JsonObject> edit){var copy=(JsonObject)config.DeepClone();edit(copy);return copy;}

    /// <summary>The edit names only the fields it changed: the others keep what the target holds.</summary>
    private static async Task OPowerFields(Action<bool,string> check)
    {
        foreach(var version in new[]{GameVersion.XY,GameVersion.ORAS})
        {
            using var a=Project(version,f=>OPowerChecks.Setup(f));using var b=Project(version,f=>OPowerChecks.Setup(f));
            var stage=new GameOPowerService(Open(b));var bv=EditorValues.Flatten(stage.Read(5));bv["Stage"]=7;stage.Save(5,bv);
            EditOPower(Open(a));var full=FromHistory(Open(a));var op=full.Operations[^1];
            var settings=op.Config["Settings"]!;
            check(settings["Record"]!.GetValue<int>()==5&&settings["Values"]!.AsObject().Select(p=>p.Key).Order().SequenceEqual(["Efficacy","PlayerCost"]),version+" O-Power: only the changed fields are recorded");
            // The condition the history records spans the changed bytes and those between them (Stage lies there): another Stage blocks.
            var (code,message)=await Try(With(full,op with {After=[]}),b);
            check(code=="precondition-failed",version+" O-Power: a field inside the recorded byte condition must hold ["+(code??"ran")+"]");
            // One field only: its condition is that byte; a field it does not name keeps the target's value.
            using(var a1=Project(version,f=>OPowerChecks.Setup(f)))
            {
                var e=new GameOPowerService(Open(a1));var v=EditorValues.Flatten(e.Read(5));v["PlayerCost"]=v["PlayerCost"]==9?10:9;e.Save(5,v);
                var single=FromHistory(Open(a1));var one=single.Operations[^1];
                (code,message)=await Try(With(single,one with {After=[]}),b);
                var values=EditorValues.Flatten(new GameOPowerService(Open(b)).Read(5));
                check(code is null&&values["Stage"]==7&&values["PlayerCost"]==v["PlayerCost"]&&values["Efficacy"]==bv["Efficacy"],
                    version+" O-Power: the fields it does not name keep the target's values ["+(code??"ran")+": "+message+"]");
            }
            var d=With(full,op with {After=[]});
            await Refused(Configure(d,o=>o["Settings"]!["Values"]!["Text12"]=1),version,f=>OPowerChecks.Setup(f),check,version+" O-Power: a read-only reference cannot be edited","config-invalid");
            await Refused(Configure(d,o=>o["Settings"]!["Record"]=0),version,f=>OPowerChecks.Setup(f),check,version+" O-Power: record zero is protected","config-invalid");
            await Refused(Configure(d,o=>o["Settings"]!["Values"]!["PlayerCost"]=256),version,f=>OPowerChecks.Setup(f),check,version+" O-Power: values out of range block","config-invalid");
        }
    }

    /// <summary>Families and the variants that are not integrated.</summary>
    private static async Task Variants(Action<bool,string> check)
    {
        // Sun/Moon has no Ultra Warp Ride; the USUM trade hook is not integrated in D4-A.
        using(var a=Project(GameVersion.USUM,StoryText))
        {
            var (files,changes)=Gen7Adjustments.PreviewUltraWarpHint(Open(a));Gen7Adjustments.ApplyUltraWarpHint(Open(a),files,changes);
            var full=FromHistory(Open(a));var op=full.Operations[^1];
            check(op.Config["Parameters"]!["Languages"]!.GetValue<string>()=="2,6"&&!op.Config.ToJsonString().Contains("sintética",StringComparison.Ordinal)&&!op.Config.ToJsonString().Contains("GAME FREAK",StringComparison.Ordinal),
                "Variants: the hint records its bank and languages, never a line of text");
            var d=With(full,op with {After=[]});
            using var g=Project(GameVersion.USUM,f=>{StoryText(f);var english=f.Game.GetGARCReference("storytext").GetRelativeGARC(2);f.WriteGarc(Path.Combine(f.Game.RomFS,english.Reference),[TextFile.GetBytes(f.Game,["Texto sintético"])],english);});
            var (code,_)=await Try(d,g);
            check(code is "executor-incompatible" or "precondition-failed","Variants: the hint over a text without its file is refused ["+code+"]");
        }
        using(var a=Project(GameVersion.USUM,Obedience))
        {
            Gen7Adjustments.ApplyObedience(Open(a),Gen7Adjustments.PreviewObedience(Open(a))!);
            var full=FromHistory(Open(a));var d=With(full,full.Operations[^1] with {After=[]});
            await Refused(Configure(d,o=>o["Instruction"]=Gen7Adjustments.NoMegasActionId),GameVersion.USUM,Obedience,check,"Variants: «quitar Megas» is records.without-megas, not a Gen7 adjustment","config-invalid");
            await Refused(Configure(d,o=>o["Parameters"]!["Engine"]="otro"),GameVersion.USUM,Obedience,check,"Variants: another engine blocks","config-invalid");
        }
        // trades.accept-any: the USUM variant runs since P1.4-D4-D (--profile-native-transversal-only); the Gen6 shape on a USUM project is refused with its reason.
        var usum=new ProfileAcceptAnyExecutor();
        using(var f=Project(GameVersion.USUM,_=>{}))
        {
            var reason=usum.Compatibility(null!,[new ProfileV2Operation(Guid.NewGuid().ToString("D"),"trades.accept-any","trades.accept-any@1","x",new JsonObject{["Scope"]="All",["Options"]=new JsonObject{["Offers"]=0}},
                new(ProfileOperationRegistry.RngNone,null,null),[],[],[],[],[],new("complete",[]),new("exact"),"",null,null,null,null)],ProfileTarget.Of(Open(f)),Open(f));
            check(reason is not null&&reason.Contains("XY u ORAS",StringComparison.Ordinal),"Variants: the X/Y-ORAS shape on a USUM project is refused with its reason ["+reason+"]");
        }
    }

    // ---- several phases in one application --------------------------------------------------------------------------------------

    private static async Task Mixed(Action<bool,string> check)
    {
        // The mixed fixture of D1–D3 (legacy block, C3, C4, D1) with the native mechanics of D4-A after them.
        Action<Fixture> setup=f=>{ProfileManualChecks.MixedSetup(f);Combined(f);};
        using var a=Project(GameVersion.XY,setup);using var b=Project(GameVersion.XY,setup);using var g=Project(GameVersion.XY,setup);
        var (_,d)=await ProfileManualChecks.MixedEditors(a,s=>{Repair(s,true);AcceptAny(s);EditOPower(s);ApplyShiny(s,300,true);});
        var edited=Files(Open(a));string[] types=d.Operations.Select(o=>o.Type).ToArray();
        check(new[]{ProfileOperationRegistry.LegacyBlock,"egg-moves.randomize","pickup.randomize","moves.randomize","record.edit"}.All(types.Contains)&&
              types[^4..].SequenceEqual(["patch.cro-integrity","trades.accept-any","patch.o-power","patch.shiny-rate"]),"Mixed: C2–D1 and D4-A in one profile ["+string.Join(",",types)+"]");
        // A failure in the last mechanic, after every earlier unit wrote the stage: nothing persists.
        var before=Files(Open(g));string journal=HistorySha(Open(g));
        var last=d.Operations[^1];
        var (code,message)=await Try(With(d,[..d.Operations[..^1],last with {Config=Mutate(last.Config,o=>o["Settings"]!["Rerolls"]=o["Settings"]!["Rerolls"]!.GetValue<int>()+1)}]),g);
        check(code=="config-mismatch"&&Same(before,Files(Open(g)))&&journal==HistorySha(Open(g)),"Mixed: a failing mechanic after the earlier units writes nothing ["+(code??"ran")+": "+message+"]");
        var original=Files(Open(b));
        var plan=ProfileRunner.Plan(d,Open(b),new());
        check(plan.Executable,"Mixed: it plans"+Why(plan));
        if(!plan.Executable)return;
        var report=await ProfileRunner.ExecuteAsync(plan,Open(b));
        check(Same(edited,Files(Open(b))),"Mixed: the same files as the editors and installers"+Differs(edited,Files(Open(b))));
        var applied=Files(Open(b));
        ProfileRunner.Undo(Open(b),report.ApplicationId);
        check(Same(original,Files(Open(b))),"Mixed: one undo restores the project");
        ProfileRunner.Redo(Open(b),report.ApplicationId);
        check(Same(applied,Files(Open(b))),"Mixed: one redo brings the whole application back");
        var rebuilt=FromHistory(Open(b));var natives=rebuilt.Operations.Where(o=>Profile3dsNative.Types.Contains(o.Type)).ToArray();
        var declared=d.Operations.Where(o=>Profile3dsNative.Types.Contains(o.Type)).ToArray();
        check(natives.Select(o=>o.Type).SequenceEqual(declared.Select(o=>o.Type))&&natives.Zip(declared).All(p=>p.First.Coverage.Level==p.Second.Coverage.Level&&
              p.First.Reproduction.Potential==p.Second.Reproduction.Potential&&p.First.Preconditions.Length==p.Second.Preconditions.Length&&p.First.Id==p.Second.Id),
            "Mixed: the profile rebuilt after undo and redo keeps the mechanics, their identities, coverage, potential and conditions");
    }
    // ---- P1.4-D4-A review: R01 (read dependencies) and R02 (shiny capture independent of the environment) ---------------------------

    internal static async Task Review(Action<bool,string> check)
    {
        using var state=new TestState();
        await Steps(check,"R01 unchanged",UnchangedReads);
        await Steps(check,"R01 changed",ChangedReads);
        await Steps(check,"R01 order",ReadOrder);
        await Steps(check,"R02 shiny",ShinyEnvironment);
    }

    /// <summary>The record names exactly <paramref name="paths"/> as file dependencies, each with the fingerprint it has in <paramref name="files"/>.</summary>
    private static bool ReadsExactly(HistoryOperationRecord r,Fixture f,IEnumerable<string> paths)
    {
        var want=paths.ToArray();
        var deps=r.Dependencies.Where(x=>x.Kind=="file").ToArray();
        return want.Length>0&&deps.Length==want.Length&&want.All(w=>deps.Any(x=>Names(x,f,w)));
    }
    /// <summary>The dependency names <paramref name="path"/> with the SHA-256 the file has now.</summary>
    private static bool Names(HistoryReference x,Fixture f,string path)=>string.Equals(ProjectFileNames.Identity(x.Ref),ProjectFileNames.Identity(Path.GetRelativePath(f.Root,path)),StringComparison.OrdinalIgnoreCase)&&
        string.Equals(x.Sha256,Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))),StringComparison.OrdinalIgnoreCase);
    private static string Deps(HistoryOperationRecord r)=>" ["+string.Join(", ",r.Dependencies.Select(x=>x.Kind+" "+x.Ref))+"]";
    private static string CodeOf(Fixture f)=>Path.Combine(f.Game.ExeFS,"code.bin");
    private static IEnumerable<string> CrosOf(Fixture f)=>Directory.GetFiles(f.Game.RomFS,"*.cro");
    private static IEnumerable<string> StoryOf(Fixture f)
    {
        var reference=f.Game.GetGARCReference("storytext");
        return new[]{2,6}.Select(l=>Path.Combine(f.Game.RomFS,reference.GetRelativeGARC(l).Reference));
    }

    /// <summary>
    /// The installer's state is already there: the operation, without the conditions of a state that is gone, writes nothing, and its record keeps
    /// what the service read to confirm it (R01), with the fingerprint it has. Nothing else is written; the reads are not turned into conditions.
    /// </summary>
    private static async Task UnchangedReads(Action<bool,string> check)
    {
        var cases=new (string Label,GameVersion Version,Action<Fixture> Setup,Action<GameProjectSession> Install,Func<Fixture,IEnumerable<string>> Reads)[]
        {
            ("XY CRO repair",GameVersion.XY,Cros,s=>Repair(s,false),CrosOf),
            ("USUM CRO/CRR repair",GameVersion.USUM,Cros,s=>Repair(s,true),f=>[..CrosOf(f),Path.Combine(f.Game.RomFS,".crr","static.crr")]),
            ("XY accept-any",GameVersion.XY,f=>Trade6Checks.Setup(f),AcceptAny,f=>[CodeOf(f)]),
            ("ORAS accept-any",GameVersion.ORAS,f=>Trade6Checks.Setup(f),AcceptAny,f=>[CodeOf(f)]),
            ("XY O-Power",GameVersion.XY,f=>OPowerChecks.Setup(f),s=>EditOPower(s),f=>[CodeOf(f)]),
            ("XY shiny apply",GameVersion.XY,Shiny,s=>ApplyShiny(s,300,true),f=>[CodeOf(f)]),
            ("USUM shiny restore",GameVersion.USUM,f=>{Shiny(f);ApplyShiny(f.Session,300,false);},s=>ApplyShiny(s,125,false,true),f=>[CodeOf(f)]),
            ("SM obedience",GameVersion.SM,Obedience,s=>Gen7Adjustments.ApplyObedience(s,Gen7Adjustments.PreviewObedience(s)!),f=>[CodeOf(f)]),
            ("USUM Ultra Warp hint",GameVersion.USUM,StoryText,s=>{var (files,changes)=Gen7Adjustments.PreviewUltraWarpHint(s);Gen7Adjustments.ApplyUltraWarpHint(s,files,changes);},StoryOf),
        };
        foreach(var (label,version,setup,install,reads) in cases)
        {
            using var a=Project(version,setup);
            install(Open(a));
            var full=FromHistory(Open(a));var op=full.Operations[^1];
            var d=With(full,op with {After=[],Preconditions=[]});
            var before=Files(Open(a));int count=Records(Open(a)).Length;
            var plan=ProfileRunner.Plan(d,Open(a),new());
            var report=plan.Executable?await ProfileRunner.ExecuteAsync(plan,Open(a)):null;
            var records=Records(Open(a));var r=records[^1];
            check(report is not null&&Same(before,Files(Open(a)))&&records.Length==count+1&&report.Units[0].Files.Length==0&&report.Units[0].Warnings.Any(),
                "R01 "+label+": over the installed state it writes nothing"+Why(plan));
            check(r.Type==op.Type&&ReadsExactly(r,a,reads(a)),"R01 "+label+": the record keeps what the service read, with its fingerprint"+Deps(r));
            check(r.Preconditions.Length==0,"R01 "+label+": the reads are not turned into conditions");
        }
    }

    /// <summary>A save with changes keeps the files it read without changing (one CRO already correct) next to the ones it wrote.</summary>
    private static async Task ChangedReads(Action<bool,string> check)
    {
        static void Partly(Fixture f){Cros(f);string path=Path.Combine(f.Game.RomFS,"B.cro");File.WriteAllBytes(path,CroIntegrity.Rebuild(File.ReadAllBytes(path)));}
        using var a=Project(GameVersion.XY,Partly);using var b=Project(GameVersion.XY,Partly);
        Repair(Open(a),false);
        var full=FromHistory(Open(a));var d=With(full,full.Operations[^1] with {After=[]});
        var before=Files(Open(b));
        var (code,message)=await Try(d,b);
        check(code is null&&!Same(before,Files(Open(b))),"R01 changed CRO repair: it repairs the stale CRO ["+(code??"ran")+": "+message+"]");
        if(code is not null)return;
        var r=Records(Open(b))[^1];string readPath=Path.Combine(b.Game.RomFS,"B.cro"),read=Path.GetRelativePath(b.Root,readPath);
        check(r.Dependencies.Any(x=>Names(x,b,readPath))&&
              r.Dependencies.Count(x=>x.Ref.EndsWith(".cro",StringComparison.OrdinalIgnoreCase))==2,"R01 changed CRO repair: the CRO it read without changing stays a dependency"+Deps(r));
        check(r.Preconditions.All(p=>!string.Equals(ProjectFileNames.Identity(p.Ref.Split('@')[0]),ProjectFileNames.Identity(read),StringComparison.OrdinalIgnoreCase)),"R01 changed CRO repair: the CRO it only read is not a condition");
    }

    /// <summary>
    /// An earlier operation changes code.bin and a later accept-any finds the trades already accepted: it confirms that on the state the earlier
    /// one left, its record names that state, and the profile rebuilt from that history keeps the order. The earlier one keeps its conditions.
    /// </summary>
    private static async Task ReadOrder(Action<bool,string> check)
    {
        using var a=Project(GameVersion.XY,Combined);using var b=Project(GameVersion.XY,Combined);using var c=Project(GameVersion.XY,Combined);
        EditOPower(Open(a));AcceptAny(Open(a));
        var full=FromHistory(Open(a));var opower=full.Operations[^2];var accept=full.Operations[^1];
        check(opower.Type=="patch.o-power"&&accept.Type=="trades.accept-any"&&opower.Preconditions.Length>0,"R01 order: the profile has the O-Power edit and accept-any, in that order");
        AcceptAny(Open(b));
        var d=With(full,opower with {After=[]},accept with {After=accept.After.Where(x=>x==opower.Id).ToArray()});
        int count=Records(Open(b)).Length;
        var plan=ProfileRunner.Plan(d,Open(b),new());
        var report=plan.Executable?await ProfileRunner.ExecuteAsync(plan,Open(b)):null;
        check(report is not null&&report.Units[0].Files.Length>0&&report.Units[1].Files.Length==0&&Same(Files(Open(a)),Files(Open(b)))&&Records(Open(b)).Length==count+2,
            "R01 order: the O-Power edit writes, accept-any confirms without writing"+Why(plan));
        if(report is null)return;
        var records=Records(Open(b));var written=records[^2];var confirmed=records[^1];
        check(confirmed.Dependencies.Any(x=>x.Kind=="file"&&Names(x,b,CodeOf(b))),
            "R01 order: accept-any names the code.bin the O-Power edit left"+Deps(confirmed));
        check(written.Preconditions.Length==opower.Preconditions.Length&&confirmed.Preconditions.Length==accept.Preconditions.Length,"R01 order: the declared conditions are kept, none is added");
        var rebuilt=FromHistory(Open(b));
        var again=rebuilt.Operations.Single(o=>o.Id==accept.Id);
        check(again.After.Contains(opower.Id)&&again.Preconditions.Length==accept.Preconditions.Length,"R01 order: the rebuilt profile keeps accept-any after the O-Power edit ["+string.Join(",",again.After)+"]");
        var (codeRun,message)=await Try(With(rebuilt,rebuilt.Operations.Select((o,i)=>i==0?o with {After=[]}:o).ToArray()),c);
        check(codeRun is null&&Same(Files(Open(b)),Files(Open(c))),"R01 order: the rebuilt profile gives the same bytes ["+(codeRun??"ran")+": "+message+"]");
        // The conditions stay mandatory: on the state it already changed the O-Power edit blocks.
        var installed=Files(Open(b));
        (codeRun,_)=await Try(d,b);
        check(codeRun=="precondition-failed"&&Same(installed,Files(Open(b))),"R01 order: the original conditions are still mandatory ["+(codeRun??"ran")+"]");
    }

    /// <summary>
    /// R02: the profile applies and restores Shiny Rate with the same result and the same capture whether DEFINITIVE_BATCH_REPLAY is set or not,
    /// and leaves it as it was. The legacy replay keeps recording nothing.
    /// </summary>
    private static async Task ShinyEnvironment(Action<bool,string> check)
    {
        const string Replay="DEFINITIVE_BATCH_REPLAY";
        string? prior=Environment.GetEnvironmentVariable(Replay);
        try
        {
            foreach(bool restore in new[]{false,true})
            {
                string label="R02 shiny "+(restore?"restore":"apply")+": ";
                Action<Fixture> setup=restore?ShinyApplied:Shiny;
                Action<GameProjectSession> install=restore?s=>ApplyShiny(s,125,false,true):s=>ApplyShiny(s,300,true);
                using var a=Project(GameVersion.XY,setup);using var plain=Project(GameVersion.XY,setup);using var replay=Project(GameVersion.XY,setup);
                Environment.SetEnvironmentVariable(Replay,null);
                install(Open(a));var reference=Records(Open(a))[^1];
                var full=FromHistory(Open(a));var d=With(full,full.Operations[^1] with {After=[]});
                var (c1,m1)=await Try(d,plain);bool clean=Environment.GetEnvironmentVariable(Replay) is null;
                Environment.SetEnvironmentVariable(Replay,"1");
                var (c2,m2)=await Try(d,replay);bool kept=Environment.GetEnvironmentVariable(Replay)=="1";
                Environment.SetEnvironmentVariable(Replay,null);
                check(c1 is null&&c2 is null&&Same(Files(Open(a)),Files(Open(plain)))&&Same(Files(Open(plain)),Files(Open(replay))),
                    label+"the same bytes with and without the replay variable ["+(c1??"ran")+" "+m1+" / "+(c2??"ran")+" "+m2+"]");
                if(c1 is not null||c2 is not null)continue;
                var r1=Records(Open(plain))[^1];var r2=Records(Open(replay))[^1];
                check(JsonNode.DeepEquals(r1.Config["Settings"],r2.Config["Settings"])&&JsonNode.DeepEquals(r1.Config["Settings"],reference.Config["Settings"]),
                    label+"the same captured Settings, the installer's");
                check(ProfileEquivalence.Difference(r1.Type,r1.Config,r2.Config,new Dictionary<string,byte[]>(),new Dictionary<string,byte[]>()) is null&&r1.Type==r2.Type,
                    label+"the same effective configuration");
                check(clean&&kept,label+"the outer environment is left as it was");
                // The legacy replay is unchanged: the installer under DEFINITIVE_BATCH_REPLAY=1 writes and records no mechanic.
                using var legacy=Project(GameVersion.XY,setup);int count=Records(Open(legacy)).Length;var before=Files(Open(legacy));
                Environment.SetEnvironmentVariable(Replay,"1");
                try{install(Open(legacy));}finally{Environment.SetEnvironmentVariable(Replay,null);}
                check(!Same(before,Files(Open(legacy)))&&Records(Open(legacy)).Length==count,label+"the legacy replay keeps recording nothing");
            }
        }
        finally{Environment.SetEnvironmentVariable(Replay,prior);}
    }
}