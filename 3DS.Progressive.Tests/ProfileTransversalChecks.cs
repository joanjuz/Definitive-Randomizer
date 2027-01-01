using System.IO;
using System.Reflection;
using System.Text.Json.Nodes;
using pk3DS.Core;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using static ProfileSecondaryChecks;

/// <summary>
/// P1.4-D4-D: the native variants left over by D2 to D4-C, through the infrastructure of P1.4 (ProfileRunner, ProfileNativeExecutor, staging, one
/// commit). Enabled with synthetic proof: <c>trades.accept-any</c> in USUM, BattlePatch with battle code (<c>template.csv</c> and the studio) and Gen7
/// studio shops with the CRO/CRR mode their part recorded. Enabled, positive case pending of original files (P1.4-E): single purchase with its white
/// list and the recorded Disguise repair; here, their contracts and refusals. Still blocked, with their reasons: the X/Y reminder that needs a repair the
/// history never authorized, the preventive Mega from the start (no installer records it) and every unrecorded repair. Synthetic projects: no ROM,
/// not in game; equal bytes here do not attest a real ROM.
/// </summary>
internal static class ProfileTransversalChecks
{
    internal static async Task Run(Action<bool,string> check)
    {
        using var state=new TestState();
        Registry(check);
        await Steps(check,"USUM accept-any",TradesUsum);
        await Steps(check,"BattlePatch CSV",BattleCsv);
        await Steps(check,"BattlePatch studio",BattleStudio);
        await Steps(check,"Studio shops Gen7",StudioShops);
        await Steps(check,"Studio shops: one CRO mode (R01)",StudioMode);
        await Steps(check,"Studio shops: reads (R03)",StudioReads);
        await Steps(check,"Single purchase",SinglePurchase);
        await Steps(check,"Disguise repair",DisguiseRepair);
        await Steps(check,"General repair refusal",GeneralRefusal);
        await Steps(check,"Reminder and Mega",ReminderAndMega);
        await Steps(check,"Composition",Composition);
    }
    private static async Task Steps(Action<bool,string> check,string label,Func<Action<bool,string>,Task> run)
    {
        try{await run(check);}catch(Exception e){check(false,label+": "+e.GetType().Name+" "+e.Message+" @ "+string.Join(" < ",(e.StackTrace??"").Split('\n').Take(3).Select(l=>l.Trim())));}
    }
    private static string? Text(JsonNode? n)=>n is JsonValue v&&v.TryGetValue(out string? s)?s:null;
    private static ProfileV2Document Declared(ProfileV2Document template,string type,JsonObject config)
    {
        var op=template.Operations[^1];
        return With(template,op with {Type=type,Algo=op.Algo.Replace(op.Type,type,StringComparison.Ordinal),Title=type,Config=config,Preconditions=[],After=[],Cro=null});
    }

    private static void Registry(Action<bool,string> check)
    {
        // D4-D adds no type; later came the type chart and the moves of the pre-evolutions.
        int executable=ProfileOperationRegistry.Default.All.Count(c=>c.Executable&&c.Platforms.Contains("3ds"));
        check(executable==62+2+Profile3dsAnalysis.Types.Length,"Registry_ExecutableTypes ["+executable+"]");
        check(new[]{"template.stats","patch.cro-recipes"}.All(t=>ProfileExecutorRegistry.Default.Find(t) is null),"Registry_StatsAndCroRecipesStayWithoutExecutor");
        check(ProfileOperationRegistry.Default.Find("template.authored")!.CroModes.SetEquals([CroPreventiveIntegrity.Legacy,CroPreventiveIntegrity.Preventive])&&
              ProfileOperationRegistry.Default.Find("template.csv")!.CroModes.Count==0&&ProfileOperationRegistry.Default.Find("patch.mega-unlock")!.CroModes.Count==0&&
              ProfileOperationRegistry.Default.Find("patch.disguise")!.CroModes.Count==0&&ProfileOperationRegistry.Default.Find("trades.accept-any")!.CroModes.Count==0,
            "Registry_OnlyStudioTemplatesGainTheCroMode");
    }

    // ---- trades.accept-any in USUM -------------------------------------------------------------------------------------------------

    internal static void TradeCode(Fixture f)
    {
        byte[] code=new byte[0x4B9C00+128];new byte[]{0xEA,0x68,0xFD,0xEB}.CopyTo(code,0x2843F4);
        File.WriteAllBytes(Path.Combine(f.Game.ExeFS,"code.bin"),code);
    }
    private static void Trades(Fixture f){UsumShopSetup(f);TradeCode(f);}
    private static void ApplyTrades(GameProjectSession s){var e=new GameStaticEncounterService(s);e.Apply(e.PreviewTradeAcceptAny());}

    // Sun and Moon keep the same call in their own place; the bytes are those of the original code, checked on Sun and Moon.
    private static void TradesSm(Fixture f)
    {
        HistoryCaptureChecks.SetupMartsSm(f);byte[] code=new byte[0x496000];new byte[]{0x9D,0x78,0xFD,0xEB}.CopyTo(code,0x279C68);
        File.WriteAllBytes(Path.Combine(f.Game.ExeFS,"code.bin"),code);
        string path=ModuleChecks.PathFor(f,"encounterstatic");
        if(!File.Exists(path)||new pk3DS.Core.CTR.GARC.MemGARC(File.ReadAllBytes(path)).FileCount<5)
        {
            var trade=new byte[pk3DS.Core.Structures.EncounterTrade7.SIZE];var t=new pk3DS.Core.Structures.EncounterTrade7(trade){Species=25,Level=10,TradeRequestSpecies=19};
            f.WriteGarc(path,[new byte[pk3DS.Core.Structures.EncounterGift7.SIZE*4],new byte[pk3DS.Core.Structures.EncounterStatic7.SIZE],[],[],trade],f.Game.GetGARCReference("encounterstatic"));
        }
    }
    private static async Task TradesSunMoon(Action<bool,string> check)
    {
        const string label="SM accept-any: ";using var a=Project(GameVersion.SM,TradesSm);using var b=Project(GameVersion.SM,TradesSm);var original=Files(Open(a));
        ApplyTrades(Open(a));var edited=Files(Open(a));var code=File.ReadAllBytes(Path.Combine(a.Game.ExeFS,"code.bin"));
        check(!Same(original,edited)&&BitConverter.ToUInt32(code,0x279C68)==0xEB08706C&&BitConverter.ToUInt32(code,0x495E28)==0xEAF5082D,label+"the call goes through the wrapper and the wrapper returns to the original function");
        var full=FromHistory(Open(a));var run=await Try(With(full,full.Operations[^1] with {After=[]}),b);
        check(run.Code is null&&Same(edited,Files(Open(b))),label+"the profile writes the bytes of the editor ["+run.Code+": "+run.Message+"]");
        check(new GameStaticEncounterService(Open(a)).PreviewTradeAcceptAny().Files.All(x=>!x.Changed),label+"already installed it changes nothing");
    }

    private static async Task TradesUsum(Action<bool,string> check)
    {
        const string label="USUM accept-any: ";
        using var a=Project(GameVersion.USUM,Trades);using var b=Project(GameVersion.USUM,Trades);using var c=Project(GameVersion.USUM,Trades);
        var original=Files(Open(a));ApplyTrades(Open(a));var edited=Files(Open(a));var reference=Records(Open(a))[^1];
        check(reference.Type=="trades.accept-any"&&reference.Config.Count==1&&Text(reference.Config["Scope"])=="All"&&!Same(original,edited),label+"the statics editor records the scope only");
        var full=FromHistory(Open(a));var d=With(full,full.Operations[^1] with {After=[]});
        var (code,message)=await Try(d,b);
        check(code is null&&Same(edited,Files(Open(b))),label+"the profile writes the bytes of the editor (hook and requests) ["+(code??"ran")+": "+message+"]"+Differs(edited,Files(Open(b))));
        var record=Records(Open(b))[^1];
        check(record.Type=="trades.accept-any"&&ProfileEquivalence.Difference(record.Type,reference.Config,record.Config,new Dictionary<string,byte[]>(),new Dictionary<string,byte[]>()) is null&&
              record.Rng is null&&record.Dependencies.Length>0,label+"Historial V3 records the same configuration, no seed, and what the run read");
        var rebuilt=FromHistory(Open(b));var again=rebuilt.Operations[^1];
        (code,message)=await Try(With(rebuilt,again with {After=[]}),c);
        check(code is null&&Same(edited,Files(Open(c)))&&again.Type==d.Operations[0].Type&&again.Id==d.Operations[0].Id,label+"the rebuilt profile gives the same bytes ["+(code??"ran")+": "+message+"]");
        // The configuration of each family: the Gen6 options are not the USUM shape, an unknown key is refused.
        await Refused(Configure(d,o=>o["Options"]=new JsonObject{["Offers"]=0}),GameVersion.USUM,Trades,check,label+"the X/Y-ORAS shape on USUM is refused (the operation requires game:usum)","config-invalid");
        await Refused(Configure(d,o=>o["Surprise"]=1),GameVersion.USUM,Trades,check,label+"an unknown option blocks","config-invalid");
        // The service's own signatures: an unknown hook writes nothing.
        await Refused(d,GameVersion.USUM,f=>{Trades(f);File.WriteAllBytes(Path.Combine(f.Game.ExeFS,"code.bin"),new byte[0x4B9C00+128]);},check,label+"an unknown hook is refused before writing","executor-incompatible");
        using(var sm=Project(GameVersion.SM,f=>HistoryCaptureChecks.SetupMartsSm(f)))
        {
            var before=Files(Open(sm));var run=await Try(Configure(d,o=>{}),sm);
            check(run.Code is not null&&Same(before,Files(Open(sm))),"USUM accept-any: the Ultra profile does not run on Sun/Moon ["+run.Code+"]");
        }
        await TradesSunMoon(check);
        // Already installed and without byte conditions: confirmed, nothing written, its reads kept (dependencies even without changes).
        var installed=Files(Open(a));int count=Records(Open(a)).Length;
        var confirm=With(d,d.Operations[0] with {Preconditions=[]});var plan=ProfileRunner.Plan(confirm,Open(a),new());
        var report=plan.Executable?await ProfileRunner.ExecuteAsync(plan,Open(a)):null;
        check(report is not null&&report.Units[0].Files.Length==0&&Same(installed,Files(Open(a)))&&Records(Open(a)).Length==count+1&&Records(Open(a))[^1].Dependencies.Length>0,
            label+"already accepting, it writes nothing and keeps its reads"+Why(plan));
        // XY and ORAS keep their own variant.
        using(var x=Project(GameVersion.XY,f=>Trade6Checks.Setup(f)))
        {
            var run=await Try(Configure(d,o=>o.Remove("Options")),x);
            check(run.Code is "executor-incompatible" or "family-incompatible" or "target-incompatible","USUM accept-any: the USUM shape on X/Y is refused ["+run.Code+"]");
        }
    }

    // ---- BattlePatch with battle code -----------------------------------------------------------------------------------------------

    private static void Battle6(Fixture f){ModuleChecks.CreateArchives(f);File.WriteAllBytes(Path.Combine(f.Game.RomFS,"DllBattle.cro"),Gen6PersistentItemsChecks.Battle());}
    private static string Shield(Fixture f){string csv=Path.Combine(f.Root,"..",Path.GetFileName(f.Root)+"-shield.csv");File.WriteAllText(csv,"Move,PP,KingShieldAttackMinusOne\n588,7,true\n");return csv;}

    private static async Task BattleCsv(Action<bool,string> check)
    {
        foreach(var version in new[]{GameVersion.XY,GameVersion.ORAS})
        {
            string label=version+" BattlePatch CSV: ";
            using var a=Project(version,Battle6);using var b=Project(version,Battle6);using var c=Project(version,Battle6);
            string csv=Shield(a);
            string cro=Path.Combine(a.Game.RomFS,"DllBattle.cro");byte[] before=File.ReadAllBytes(cro);
            ProfileTemplateChecks.ApplyMoves(Open(a),csv,new BatchSettings{MoveDescriptions=false},[588]);File.Delete(csv);
            var edited=Files(Open(a));
            check(!File.ReadAllBytes(cro).AsSpan().SequenceEqual(before),label+"the editor rewrites the battle code");
            var full=FromHistory(Open(a));var d=With(full,full.Operations[^1] with {After=[]});
            check(d.Operations[0].Type=="template.csv"&&d.Operations[0].Cro is null,label+"the profile carries the CSV, without a CRO mode");
            var plan=ProfileRunner.Plan(d,Open(b),new());
            check(plan.Executable&&plan.Units.Any(u=>u.Executor.MayWrite(u.Operations[0],Open(b))!.Any(w=>w.EndsWith("DllBattle.cro",StringComparison.OrdinalIgnoreCase))),label+"it plans with the battle CRO as a declared write"+Why(plan));
            var (code,message)=await Try(d,b);
            check(code is null&&Same(edited,Files(Open(b))),label+"the profile writes the bytes of the editor (move table and DllBattle.cro) ["+(code??"ran")+": "+message+"]"+Differs(edited,Files(Open(b))));
            var rebuilt=FromHistory(Open(b));
            (code,message)=await Try(With(rebuilt,rebuilt.Operations[^1] with {After=[]}),c);
            check(code is null&&Same(edited,Files(Open(c))),label+"the rebuilt profile gives the same bytes ["+(code??"ran")+": "+message+"]");
            // Without the battle CRO, nothing runs; static.crr is never part of it.
            await Refused(d,version,ModuleChecks.CreateArchives,check,label+"a project without DllBattle.cro is refused","executor-incompatible");
            // The service's signature checks: a battle CRO without the original instruction is refused before writing.
            await Refused(d,version,f=>{ModuleChecks.CreateArchives(f);File.WriteAllBytes(Path.Combine(f.Game.RomFS,"DllBattle.cro"),new byte[128]);},check,label+"an unknown battle CRO is refused","executor-incompatible");
        }
    }

    private static async Task BattleStudio(Action<bool,string> check)
    {
        const string label="XY BattlePatch studio: ";
        using var a=Project(GameVersion.XY,Battle6);using var b=Project(GameVersion.XY,Battle6);
        var t=AuthoredTemplate.Create(Open(a),"Moves");t.Rows.Add(new(){["Move"]="588",["PP"]="7",["BattlePatch"]="Gen6KingShieldMinusOne"});
        ProfileTemplateChecks.Use(Open(a),t,31);var edited=Files(Open(a));
        var full=FromHistory(Open(a));var d=With(full,full.Operations[^1] with {After=[]});
        var (code,message)=await Try(d,b);
        check(code is null&&Same(edited,Files(Open(b))),label+"the studio's battle code runs through the move service ["+(code??"ran")+": "+message+"]"+Differs(edited,Files(Open(b))));
        await Refused(With(d,d.Operations[0] with {Cro=new(ProfileV2.CroScheme,CroPreventiveIntegrity.Legacy)}),GameVersion.XY,Battle6,check,label+"a CRO mode on a moves template is refused","config-invalid");
        await Refused(d,GameVersion.XY,ModuleChecks.CreateArchives,check,label+"a project without DllBattle.cro is refused","executor-incompatible");
    }

    // ---- Gen7 shops of the studio --------------------------------------------------------------------------------------------------

    private static async Task StudioShops(Action<bool,string> check)
    {
        foreach(var (version,setup) in new[]{(GameVersion.USUM,(Action<Fixture>)UsumShopSetup),(GameVersion.SM,(Action<Fixture>)(f=>HistoryCaptureChecks.SetupMartsSm(f)))})
            foreach(var mode in new[]{CroPreventiveIntegrity.Preventive,CroPreventiveIntegrity.Legacy})
            {
                string label=version+" studio shops ("+mode+"): ";
                using var a=Project(version,setup);using var b=Project(version,setup);using var c=Project(version,setup);
                string crr=Path.Combine(a.Game.RomFS,".crr","static.crr");byte[] crrBefore=File.ReadAllBytes(crr);
                using(CroPreventiveIntegrity.Use(mode==CroPreventiveIntegrity.Preventive?CroIntegrityMode.Preventive:CroIntegrityMode.Legacy))
                    ProfileTemplateChecks.Use(Open(a),ProfileTemplateChecks.Shops(Open(a),false),7);
                var edited=Files(Open(a));
                var part=Open(a).History.Read().Entries.Last(e=>e.Files.Count>0);
                check(part.Parameters.GetValueOrDefault(CroPreventiveIntegrity.Key)==mode,label+"the part that wrote Shop.cro recorded its mode in the journal");
                check(File.ReadAllBytes(crr).AsSpan().SequenceEqual(crrBefore)==(mode==CroPreventiveIntegrity.Legacy),label+"static.crr follows the mode (legacy leaves it)");
                var full=FromHistory(Open(a));var d=With(full,full.Operations[^1] with {After=[]});var op=d.Operations[0];
                check(op.Type=="template.authored"&&op.Cro?.Mode==mode&&op.Config[CroPreventiveIntegrity.Key] is null,label+"Historial V3 → Profile V2 carries the recorded mode in «cro», never in the template");
                var (code,message)=await Try(d,b);
                check(code is null&&Same(edited,Files(Open(b))),label+"the profile writes the bytes of the studio ["+(code??"ran")+": "+message+"]"+Differs(edited,Files(Open(b))));
                var rebuilt=FromHistory(Open(b));var again=rebuilt.Operations[^1];
                check(again.Cro?.Mode==mode&&again.Id==op.Id,label+"the rebuilt profile keeps the mode ["+again.Cro?.Mode+"]");
                (code,message)=await Try(With(rebuilt,again with {After=[]}),c);
                check(code is null&&Same(edited,Files(Open(c))),label+"the rebuilt profile gives the same bytes ["+(code??"ran")+": "+message+"]");
                // Without a recorded mode it stays blocked: never the editor's default, never preventive by assumption.
                var unmarked=With(d,op with {Cro=null});
                using(var g=Project(version,setup))
                {
                    var plan=ProfileRunner.Plan(unmarked,Open(g),new());
                    check(!plan.Executable&&plan.Problems.Any(p=>p.Message.Contains("modo de integridad CRO/CRR",StringComparison.Ordinal)),label+"without a recorded mode it is blocked"+Why(plan));
                }
                if(mode==CroPreventiveIntegrity.Preventive)
                {
                    // Preventive never repairs: a stale static.crr refuses it before writing.
                    await Refused(d,version,f=>{setup(f);string p=Path.Combine(f.Game.RomFS,".crr","static.crr");byte[] bytes=File.ReadAllBytes(p);bytes[^1]^=0xFF;File.WriteAllBytes(p,bytes);},
                        check,label+"preventive on a stale static.crr writes nothing","executor-incompatible","precondition-failed");
                }
            }
        // A Gen6 studio template writes no CRO: a declared mode is refused.
        Action<Fixture> marts6=f=>{ModuleChecks.CreateArchives(f);RequestedIntegrationChecks.SeedMart(f);};
        using(var x=Project(GameVersion.XY,marts6))
        {
            ProfileTemplateChecks.Use(Open(x),ProfileTemplateChecks.Shops(Open(x),false),7);var d=FromHistory(Open(x));
            check(d.Operations[^1].Cro is null,"XY studio shops: no CRO mode is carried");
            await Refused(With(d,d.Operations[^1] with {After=[],Cro=new(ProfileV2.CroScheme,CroPreventiveIntegrity.Preventive)}),GameVersion.XY,marts6,check,
                "XY studio shops: a declared CRO mode is refused","executor-incompatible");
        }
    }

    private static readonly (GameVersion Version,Action<Fixture> Setup)[] Gen7Shops=[(GameVersion.USUM,UsumShopSetup),(GameVersion.SM,f=>HistoryCaptureChecks.SetupMartsSm(f))];
    private static void StaleCrr(Fixture f){string p=Path.Combine(f.Game.RomFS,".crr","static.crr");byte[] bytes=File.ReadAllBytes(p);bytes[^1]^=0xFF;File.WriteAllBytes(p,bytes);}
    private static string Sha(string path)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));

    /// <summary>
    /// R01: the plan's preview and the run use the same CRO/CRR mode, the one the operation declares, whatever the ambient mode is. A legacy template
    /// recorded over a stale static.crr (the legacy installer accepts it, preventive does not) plans and runs; preventive over it is still refused.
    /// </summary>
    private static async Task StudioMode(Action<bool,string> check)
    {
        foreach(var (version,setup) in Gen7Shops)
        {
            string label=version+" studio shops (R01): ";
            Action<Fixture> stale=f=>{setup(f);StaleCrr(f);};
            using var a=Project(version,stale);
            using(CroPreventiveIntegrity.Use(CroIntegrityMode.Legacy))ProfileTemplateChecks.Use(Open(a),ProfileTemplateChecks.Shops(Open(a),false),7);
            var edited=Files(Open(a));
            var full=FromHistory(Open(a));var legacy=With(full,full.Operations[^1] with {After=[]});
            check(legacy.Operations[0].Cro?.Mode==CroPreventiveIntegrity.Legacy,label+"the editor applied it in legacy over a stale static.crr");
            var preventive=With(legacy,legacy.Operations[0] with {Cro=new(ProfileV2.CroScheme,CroPreventiveIntegrity.Preventive)});
            foreach(var ambient in new CroIntegrityMode?[]{null,CroIntegrityMode.Preventive,CroIntegrityMode.Legacy})
            {
                string at=label+"ambient "+(ambient?.ToString()??"default")+": ";
                using var scope=ambient is {} m?CroPreventiveIntegrity.Use(m):null;
                using(var g=Project(version,stale))
                {
                    var plan=ProfileRunner.Plan(legacy,Open(g),new());
                    check(plan.Executable,at+"the plan accepts the legacy template the legacy installer accepts"+Why(plan));
                }
                using(var b=Project(version,stale))
                {
                    var (code,message)=await Try(legacy,b);
                    check(code is null&&Same(edited,Files(Open(b))),at+"the run agrees with the plan and writes the editor's bytes ["+(code??"ran")+": "+message+"]"+Differs(edited,Files(Open(b))));
                }
                await Refused(preventive,version,stale,check,at+"preventive over the stale static.crr is still refused, nothing repaired","executor-incompatible","precondition-failed");
            }
            // The scope of the mode is restored when the preview throws (the refused preventive preview), and the default stays the default.
            using(CroPreventiveIntegrity.Use(CroIntegrityMode.Legacy))
            using(var g=Project(version,stale))
            {
                var plan=ProfileRunner.Plan(preventive,Open(g),new());
                check(!plan.Executable&&CroPreventiveIntegrity.Mode==CroIntegrityMode.Legacy,label+"a refused preview restores the previous mode"+Why(plan));
            }
            check(CroPreventiveIntegrity.Mode==CroIntegrityMode.Preventive,label+"and the default mode is untouched");
        }
    }

    /// <summary>
    /// R03: what the shops' preventive integrity read without writing it (the rest of the CRO inventory) travels as evidence, never as a condition:
    /// Editor → Historial V3 → Profile V2 → runner → Historial V3 → Profile V2, with the fingerprint of the initial state.
    /// </summary>
    private static async Task StudioReads(Action<bool,string> check)
    {
        foreach(var (version,setup) in Gen7Shops)
        {
            string label=version+" studio shops (R03): ";
            Action<Fixture> inventory=f=>{setup(f);File.WriteAllBytes(Path.Combine(f.Game.RomFS,"Other.cro"),DisguiseUnlockChecks.SyntheticCro(9));SyntheticCrr.Credit(f.Game.RomFS);};
            using var a=Project(version,inventory);using var b=Project(version,inventory);using var c=Project(version,inventory);
            string other=Sha(Path.Combine(a.Game.RomFS,"Other.cro"));
            using(CroPreventiveIntegrity.Use(CroIntegrityMode.Preventive))ProfileTemplateChecks.Use(Open(a),ProfileTemplateChecks.Shops(Open(a),false),7);
            var edited=Files(Open(a));
            bool Read(ProfileV2Operation o)=>o.Inputs?.Any(i=>i.Ref.EndsWith("Other.cro",StringComparison.OrdinalIgnoreCase)&&string.Equals(i.Sha256,other,StringComparison.OrdinalIgnoreCase))==true;
            bool Condition(ProfileV2Operation o)=>o.Preconditions.Any(p=>p.Ref.Contains("Other.cro",StringComparison.OrdinalIgnoreCase));
            var full=FromHistory(Open(a));var d=With(full,full.Operations[^1] with {After=[]});var op=d.Operations[0];
            check(Read(op)&&!Condition(op),label+"Editor → Historial V3 → Profile V2: the inventory the integrity read is an input with its fingerprint, not a precondition ["+
                string.Join(", ",op.Inputs?.Select(i=>i.Ref)??[])+"]");
            var plan=ProfileRunner.Plan(d,Open(b),new());
            check(plan.Executable&&plan.InputsMatch.GetValueOrDefault(op.Id)==true,label+"on the same initial state the inputs match"+Why(plan));
            var (code,message)=await Try(d,b);
            check(code is null&&Same(edited,Files(Open(b))),label+"the profile runs ["+(code??"ran")+": "+message+"]");
            var rebuilt=FromHistory(Open(b));var again=rebuilt.Operations[^1];
            check(Read(again)&&!Condition(again)&&again.Cro?.Mode==CroPreventiveIntegrity.Preventive,label+"runner → Historial V3 → Profile V2 keeps the read and its fingerprint ["+
                string.Join(", ",again.Inputs?.Select(i=>i.Ref+"="+(i.Sha256??"")[..Math.Min(8,(i.Sha256??"").Length)])??[])+"]");
            (code,message)=await Try(With(rebuilt,again with {After=[]}),c);
            check(code is null&&Same(edited,Files(Open(c))),label+"the rebuilt profile gives the same bytes ["+(code??"ran")+": "+message+"]");
            // Another inventory: the rules still apply (preventive accepts a credited inventory), but the exact reproduction is not credited.
            using(var g=Project(version,f=>{setup(f);File.WriteAllBytes(Path.Combine(f.Game.RomFS,"Other.cro"),DisguiseUnlockChecks.SyntheticCro(10));SyntheticCrr.Credit(f.Game.RomFS);}))
            {
                var differs=ProfileRunner.Plan(d,Open(g),new());
                check(differs.Executable&&differs.InputsMatch.GetValueOrDefault(op.Id)==false,label+"another CRO inventory is not credited as the recorded input"+Why(differs));
            }
        }
    }

    // ---- single purchase and white list (USUM) -------------------------------------------------------------------------------------

    private static async Task SinglePurchase(Action<bool,string> check)
    {
        const string label="Single purchase: ";
        using var a=Project(GameVersion.USUM,UsumShopSetup);
        var e=new GameMartService(Open(a));e.FreeMegaStoneBP();e.Apply(e.Prepare());
        var full=FromHistory(Open(a));var d=With(full,full.Operations[^1] with {After=[]});var op=d.Operations[0];
        check(op.Type=="shops.presets"&&op.Config["SinglePurchase"]?.GetValue<bool>()==false&&op.Config["SinglePurchaseExempt"] is JsonArray {Count:0},label+"a Gen7 shop operation records the limit and its effective white list");
        // The step, in its place in the order of Steps, with the limit on.
        var steps=(JsonArray)op.Config["Steps"]!.DeepClone();steps.Add(new JsonObject{["Action"]=GameMartService.SinglePurchaseAction});
        var install=Configure(d,o=>{o["Steps"]=steps.DeepClone();o["SinglePurchase"]=true;});
        var plan=ProfileRunner.Plan(install,Open(a),new());
        string[] writes=plan.Units.SelectMany(u=>u.Executor.MayWrite(u.Operations[0],Open(a))??[]).ToArray();
        var text=Open(a).GameConfiguration.GetGARCReference("gametext");
        check(Enumerable.Range(0,10).All(i=>writes.Any(w=>ProjectFileNames.Same(w,Path.Combine("RomFS",text.GetRelativeGARC(i).Reference))||w.EndsWith(text.GetRelativeGARC(i).Reference.Replace('/','\\'),StringComparison.OrdinalIgnoreCase)))&&
              writes.Any(w=>w.EndsWith("static.crr",StringComparison.OrdinalIgnoreCase)),label+"with the limit, the shop text of every language is a declared write ["+writes.Length+"]");
        var plain=ProfileRunner.Plan(d,Open(a),new());
        check(!plain.Units.SelectMany(u=>u.Executor.MayWrite(u.Operations[0],Open(a))??[]).Any(w=>w.Contains(text.GetRelativeGARC(5).Reference.Replace('/','\\'),StringComparison.OrdinalIgnoreCase)&&!w.Contains("item",StringComparison.OrdinalIgnoreCase)),
            label+"without it, no text is declared");
        // The synthetic Shop.cro is not the verified USUM executable: the installer refuses it, nothing is written (positive case → P1.4-E).
        await Refused(install,GameVersion.USUM,UsumShopSetup,check,label+"an unverified Shop.cro is refused by the installer, nothing written","executor-incompatible");
        // The contract of the recorded configuration.
        await Refused(Configure(d,o=>o["SinglePurchaseExempt"]=new JsonArray(17)),GameVersion.USUM,UsumShopSetup,check,label+"a white list without the limit is refused","config-invalid");
        await Refused(Configure(d,o=>{o["Steps"]=steps.DeepClone();}),GameVersion.USUM,UsumShopSetup,check,label+"the step without the limit on is refused","config-invalid");
        var twice=(JsonArray)steps.DeepClone();twice.Add(new JsonObject{["Action"]=GameMartService.SinglePurchaseAction});
        await Refused(Configure(d,o=>{o["Steps"]=twice;o["SinglePurchase"]=true;}),GameVersion.USUM,UsumShopSetup,check,label+"the limit enabled twice is refused","config-invalid");
        await Refused(Configure(d,o=>{o["Steps"]=new JsonArray();o["SinglePurchase"]=false;}),GameVersion.USUM,UsumShopSetup,check,label+"no step and no limit is refused","config-invalid");
        await Refused(Configure(d,o=>{o["Steps"]=steps.DeepClone();o["SinglePurchase"]=true;var all=o["Steps"]!.AsArray();all[all.Count-1]!["Surprise"]=1;}),GameVersion.USUM,UsumShopSetup,check,label+"an unknown option of its step is refused","config-invalid");
        // The white list alone (what the editor records when only the list changed) is a valid shape; here it cannot run (no limit installed).
        var listOnly=Configure(d,o=>{o["Steps"]=new JsonArray();o["SinglePurchase"]=true;o["SinglePurchaseExempt"]=new JsonArray(17);});
        var (code,message)=await Try(listOnly,a);
        check(code is not ("config-invalid" or null),label+"the white list alone is accepted as a shape and refused by the project ["+code+": "+message+"]");
        // Recorded on a project without the limit installed and no step: the run would record another configuration.
        await Refused(Configure(d,o=>o["SinglePurchase"]=true),GameVersion.USUM,UsumShopSetup,check,label+"the limit declared without its step on a project without it does not run","config-mismatch");
        using(var sm=Project(GameVersion.SM,f=>HistoryCaptureChecks.SetupMartsSm(f)))
        {
            var smd=Configure(d,o=>{o["Steps"]=steps.DeepClone();o["SinglePurchase"]=true;});smd=With(smd with {Target=smd.Target with {Family="SM",Games=ProfileV2.Platforms["3ds"]["SM"].Games}},smd.Operations[0] with {Requires=smd.Operations[0].Requires.Where(r=>r!="game:usum").ToArray()});
            var before=Files(Open(sm));var run=await Try(smd,sm);
            check(run.Code is "executor-incompatible" or "precondition-failed"&&Same(before,Files(Open(sm))),label+"what was recorded in Ultra Sun is refused in Sun and Moon ["+run.Code+": "+run.Message+"]");
        }
    }

    // ---- the recorded Disguise repair ----------------------------------------------------------------------------------------------

    private static JsonObject Disguise(params (string,string)[] parameters)
    {
        var values=new JsonObject{["Enable"]="1"};foreach(var (k,v) in parameters)values[k]=v;
        return new JsonObject{["Instruction"]=ProfileDisguiseExecutor.ActionId,["State"]="enabled",["Requires"]=new JsonObject{["Game"]="USUM",["Capability"]="patch.disguise"},["Parameters"]=values};
    }
    private static readonly string HeaderA=new('A',64),HeaderB=new('B',64);
    private static (string,string)[] Repair(params (string,string)[] extra)=>
        [("RepairIntegrity","1"),("IntegrityRepair",CroRepair+" | "+CrrRepair),("IntegrityBattleHeader",HeaderA+" -> "+HeaderB),("IntegrityInventory","3"),..extra];
    private const string CroRepair="Battle.cro · hashes internos SHA-256 (cabecera 0x00–0x7F)",CrrRepair="static.crr · entrada de Battle.cro (tabla 0x358, 3 entradas)";

    private static async Task<ProfileV2Document> UsumTemplate()
    {
        await Task.CompletedTask;
        using var t=Project(GameVersion.USUM,Trades);ApplyTrades(Open(t));return FromHistory(Open(t));
    }
    private static async Task DisguiseRepair(Action<bool,string> check)
    {
        const string label="Disguise repair: ";
        var template=await UsumTemplate();
        Action<Fixture> battle=f=>{ProfileGameplayChecks.Battle(f);};
        // The complete recorded authorization is a valid configuration; the synthetic Battle.cro is not accredited, so the installer refuses it (positive → P1.4-E).
        var full=Declared(template,"patch.disguise",Disguise(Repair()));
        await Refused(full,GameVersion.USUM,battle,check,label+"the recorded authorization is accepted as configuration; an unaccredited Battle.cro is refused, nothing repaired","executor-incompatible");
        await Refused(Declared(template,"patch.disguise",Disguise(Repair(("IntegrityOnly","1")))),GameVersion.USUM,battle,check,label+"a recorded repair alone is accepted as configuration","executor-incompatible");
        // Absent, partial, contradictory or altered markers: never a recorded authorization.
        foreach(string missing in new[]{"RepairIntegrity","IntegrityRepair","IntegrityBattleHeader","IntegrityInventory"})
            await Refused(Declared(template,"patch.disguise",Disguise(Repair().Where(p=>p.Item1!=missing).ToArray())),GameVersion.USUM,battle,check,label+"without «"+missing+"» it is refused","config-invalid");
        foreach(var (key,value,why) in new[]{("RepairIntegrity","0","authorization denied"),("RepairIntegrity","2","unknown authorization"),("IntegrityBattleHeader",HeaderA+" -> "+HeaderA,"a CRO repair with the same header"),
            ("IntegrityBattleHeader","abc -> def","malformed header"),("IntegrityInventory","0","empty inventory"),("IntegrityInventory","03","padded inventory"),("IntegrityRepair"," ","empty repair")})
            await Refused(Declared(template,"patch.disguise",Disguise(Repair().Select(p=>p.Item1==key?(key,value):p).ToArray())),GameVersion.USUM,battle,check,label+why+" is refused","config-invalid");
        await Refused(Declared(template,"patch.disguise",Disguise(Repair(("IntegrityOnly","0")))),GameVersion.USUM,battle,check,label+"«IntegrityOnly» other than 1 is refused","config-invalid");
        await Refused(Declared(template,"patch.disguise",Disguise(Repair(("Surprise","1")))),GameVersion.USUM,battle,check,label+"an unknown parameter is refused","config-invalid");
        var contradicted=Disguise(Repair());contradicted["State"]="disabled";
        await Refused(Declared(template,"patch.disguise",contradicted),GameVersion.USUM,battle,check,label+"«Enable» that contradicts the state is refused","config-invalid");
        await RepairKinds(template,battle,check);
        // The exception is specific to the operation that recorded it: the executor's own predicate.
        var method=typeof(ProfileDisguiseExecutor).GetMethod("RecordedRepair",BindingFlags.Instance|BindingFlags.NonPublic)!;
        var executor=new ProfileDisguiseExecutor();var withRepair=full.Operations[0];var plain=Declared(template,"patch.disguise",Disguise()).Operations[0];
        var ran=new Dictionary<string,string>{["RepairIntegrity"]="1",["IntegrityRepair"]="x"};
        check((bool)method.Invoke(executor,[withRepair,ran])!&&!(bool)method.Invoke(executor,[plain,ran])!&&!(bool)method.Invoke(executor,[withRepair,new Dictionary<string,string>{["IntegrityRepair"]="x"}])!,
            label+"only an operation that recorded RepairIntegrity=1 lets the run's repair through");
        // History: an authorized repair of the installer is now reproducible by a profile; one without its authorization is not.
        var files=new[]{new FileChange("C:\\none\\romfs\\Battle.cro",[1],[2])};
        var authorized=HistoryRegistryCapture.Capture("C:\\none","USUM","Habilidades especiales · Disfraz","x",new Dictionary<string,string>{["ActionId"]=ProfileDisguiseExecutor.ActionId,["Enable"]="1",
            ["RepairIntegrity"]="1",["IntegrityRepair"]="Battle.cro",["IntegrityBattleHeader"]=new string('A',64)+" -> "+new string('B',64),["IntegrityInventory"]="3"},[],files);
        var incomplete=HistoryRegistryCapture.Capture("C:\\none","USUM","Habilidades especiales · Disfraz","x",new Dictionary<string,string>{["ActionId"]=ProfileDisguiseExecutor.ActionId,["Enable"]="1",
            ["RepairIntegrity"]="1",["IntegrityRepair"]="Battle.cro"},[],files);
        var bare=HistoryRegistryCapture.Capture("C:\\none","USUM","Habilidades especiales · Disfraz","x",new Dictionary<string,string>{["ActionId"]=ProfileDisguiseExecutor.ActionId,["Enable"]="1",
            ["IntegrityRepair"]="Battle.cro"},[],files);
        var other=HistoryRegistryCapture.Capture("C:\\none","USUM","Mega Evolutions","x",new Dictionary<string,string>{["ActionId"]="mega-evolution.unlock-from-start",["RepairIntegrity"]="1",
            ["IntegrityRepair"]="Battle.cro"},[],files);
        check(authorized is {Coverage:"complete",Potential:"exact"}&&bare is {Coverage:"partial",Potential:"none"}&&other is {Coverage:"partial",Potential:"none"}&&incomplete is {Coverage:"partial",Potential:"none"},
            label+"Historial V3: only the Disguise repair with its complete authorization record is reproducible ["+authorized?.Coverage+"/"+bare?.Coverage+"/"+other?.Coverage+"/"+incomplete?.Coverage+"]");
    }

    /// <summary>
    /// R02: every result the installer can record. The plans are <see cref="CroIntegrityAssist.Plan"/>'s own over synthetic CROs (controlled
    /// evidence: no accredited Battle.cro, so the installer still refuses to run them here) and the records come from the installer's own
    /// <see cref="GameDisguiseUnlockService.RepairParameters"/>: static.crr alone (same header), the CRO's hashes alone and both, with and without
    /// <c>IntegrityOnly</c>. All of them are valid configurations; records that contradict themselves are not.
    /// </summary>
    private static async Task RepairKinds(ProfileV2Document template,Action<Fixture> battle,Action<bool,string> check)
    {
        const string label="Disguise repair (R02): ";
        byte[] target=DisguiseUnlockChecks.SyntheticCro(1),a=DisguiseUnlockChecks.SyntheticCro(2),b=DisguiseUnlockChecks.SyntheticCro(3);
        byte[] table=new byte[0x358+32*3];BitConverter.GetBytes(0x358).CopyTo(table,0x350);BitConverter.GetBytes(3).CopyTo(table,0x354);
        byte[] crr=CroIntegrity.RebuildCrr(table,[a,b,target]);
        byte[] edited=(byte[])target.Clone();edited[0x190]^=0xFF;byte[] stale=CroIntegrity.Rebuild(edited);
        byte[] raw=(byte[])target.Clone();raw[0x190]^=0xFF;
        var cases=new (string Name,byte[] Battle,CroIntegrityPlan Plan,bool Cro,bool Crr)[]
        {
            ("static.crr alone",stale,CroIntegrityAssist.Plan("Battle.cro",stale,[a,b],crr),false,true),
            ("the CRO's hashes alone",raw,CroIntegrityAssist.Plan("Battle.cro",raw,[a,b],CroIntegrity.RebuildCrr(crr,[a,b,CroIntegrity.Rebuild(raw)])),true,false),
            ("both",raw,CroIntegrityAssist.Plan("Battle.cro",raw,[a,b],crr),true,true),
        };
        foreach(var (name,bytes,plan,cro,crrRepaired) in cases)
        {
            bool shape=plan.Status==CroIntegrityStatus.Repairable&&plan.Repairs.Count==(cro?1:0)+(crrRepaired?1:0)&&
                (CroIntegrityAssist.Header(bytes)==CroIntegrityAssist.Header(plan.Cro))==!cro;
            check(shape,label+name+": the assistant's plan ["+string.Join(" | ",plan.Repairs)+"]");
            foreach(bool alone in new[]{false,true})
            {
                var record=GameDisguiseUnlockService.RepairParameters(bytes,plan,3,alone).Select(p=>(p.Key,p.Value)).ToArray();
                await Refused(Declared(template,"patch.disguise",Disguise(record)),GameVersion.USUM,battle,check,
                    label+name+(alone?" with IntegrityOnly":"")+": a valid record, refused only by the unaccredited Battle.cro","executor-incompatible");
            }
        }
        // Contradictions: the header says the CRO did not change while the record repairs it, or the other way round; names the installer never writes.
        foreach(var (repair,header,why) in new[]{(CrrRepair,HeaderA+" -> "+HeaderB,"static.crr alone with another header"),(CroRepair,HeaderA+" -> "+HeaderA,"the CRO's hashes with the same header"),
            (CroRepair+" | "+CroRepair,HeaderA+" -> "+HeaderB,"the same repair twice"),("Shop.cro · hashes",HeaderA+" -> "+HeaderB,"a repair of another CRO"),
            (CroRepair+" | static.crr",HeaderA+" -> "+HeaderB,"an unnamed repair"),(CroRepair+" | "+CrrRepair+" | "+CrrRepair,HeaderA+" -> "+HeaderB,"an extra repair")})
            await Refused(Declared(template,"patch.disguise",Disguise(Repair().Select(p=>p.Item1=="IntegrityRepair"?(p.Item1,repair):p.Item1=="IntegrityBattleHeader"?(p.Item1,header):p).ToArray())),
                GameVersion.USUM,battle,check,label+why+" is refused","config-invalid");
    }

    // ---- the general refusal of ProfileNativeExecutor.Diverted -------------------------------------------------------------------

    /// <summary>A native executor that does not accredit repairs, whose installer commits one: the general refusal must hold.</summary>
    private sealed class UnaccreditedRepair:ProfileNativeExecutor
    {
        internal override IReadOnlyCollection<string> Types=>["patch.disguise"];
        protected override IReadOnlyDictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>> Instructions=>new Dictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>>
        {
            [ProfileDisguiseExecutor.ActionId]=(c,o)=>c.Value("State",_=>true,"").Value("Parameters",_=>true,""),
        };
        protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>[Path.Combine(session.GameConfiguration.RomFS,"Battle.cro")];
        protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)=>Diverted(context,staged,()=>
        {
            string path=Path.Combine(staged.GameConfiguration.RomFS,"Battle.cro");byte[] before=File.ReadAllBytes(path),after=(byte[])before.Clone();after[^1]^=0x5A;
            staged.History.Commit([new FileChange(path,before,after)],"Habilidades especiales · Disfraz","Reparar",[],
                new Dictionary<string,string>{["ActionId"]=ProfileDisguiseExecutor.ActionId,["Enable"]="1",["RepairIntegrity"]="1",["IntegrityRepair"]="Battle.cro"});
            return true;
        },()=>null,"",[]);
    }
    private static async Task GeneralRefusal(Action<bool,string> check)
    {
        var template=await UsumTemplate();
        var d=Declared(template,"patch.disguise",Disguise(Repair()));
        var executors=new ProfileExecutorRegistry([new ProfileLegacyExecutor(),..Profile3dsExecutors.All().Where(e=>!e.Types.Contains("patch.disguise")),new UnaccreditedRepair()]);
        using var g=Project(GameVersion.USUM,f=>ProfileGameplayChecks.Battle(f));
        var before=Files(Open(g));string journal=HistorySha(Open(g));
        var (code,message)=await Try(d,g,executors);
        check(code=="executor-incompatible"&&message.Contains("no registró como autorizada",StringComparison.Ordinal)&&Same(before,Files(Open(g)))&&journal==HistorySha(Open(g)),
            "Diverted: a repair the executor does not accredit is refused, even if the operation names one; nothing written ["+(code??"ran")+": "+message+"]");
    }

    // ---- what stays blocked ------------------------------------------------------------------------------------------------------

    private static async Task ReminderAndMega(Action<bool,string> check)
    {
        // The X/Y reminder repairs CRO/CRR without any authorization the history records: never deduced from a stale integrity.
        check(ProfileMapExecutor.ReminderIntegrity.Contains("no se deduce",StringComparison.Ordinal)&&!ProfileMapExecutor.ReminderIntegrity.Contains("se integra en P1.4-D4",StringComparison.Ordinal),
            "Reminder X/Y: the repair variant stays blocked with its reason (no recorded authorization)");
        // Mega from the start: the historical contract only. A declared mode is refused, never promoted.
        var template=await Task.FromResult(MegaTemplate());
        var op=template.Operations[^1];
        check(op.Type=="patch.mega-unlock"&&op.Cro is null&&op.Config["Parameters"]![CroPreventiveIntegrity.Key] is null,"Mega: the installer records the historical variant, without a marker");
        var marked=With(template,op with {After=[],Config=Mutate(op.Config,c=>c["Parameters"]![CroPreventiveIntegrity.Key]=CroPreventiveIntegrity.Preventive)});
        var (code,message)=await Try(marked,MegaFixture());
        check(code=="config-invalid"&&message.Contains("ningún instalador registra",StringComparison.Ordinal),"Mega: a preventive marker is refused with its reason ["+code+": "+message+"]");
        string? refused=null;
        try{_=With(template,op with {After=[],Cro=new(ProfileV2.CroScheme,CroPreventiveIntegrity.Preventive)});}catch(ProfileV2Exception e){refused=e.Code;}
        check(refused=="cro-invalid","Mega: a profile cannot even declare «cro» for it ["+refused+"]");
        // An old installation keeps running as it was recorded: Battle.cro with its hashes, static.crr untouched.
        using var b=MegaFixture();string crr=Path.Combine(b.Game.RomFS,".crr","static.crr");byte[] crrBefore=File.Exists(crr)?File.ReadAllBytes(crr):[];
        (code,message)=await Try(With(template,op with {After=[]}),b);
        check(code is null&&(!File.Exists(crr)||File.ReadAllBytes(crr).AsSpan().SequenceEqual(crrBefore)),"Mega: the historical variant still runs and leaves static.crr ["+(code??"ran")+": "+message+"]");
    }
    private static Fixture MegaFixture()=>Project(GameVersion.USUM,f=>ProfileGameplayChecks.Battle(f));
    private static ProfileV2Document MegaTemplate()
    {
        using var u=MegaFixture();var e=new GameMegaUnlockService(Open(u));var (file,changes)=e.Preview();e.Apply(file,changes);return FromHistory(Open(u));
    }
    private static JsonObject Mutate(JsonObject config,Action<JsonObject> edit){var copy=(JsonObject)config.DeepClone();edit(copy);return copy;}

    // ---- composition: shared stage, one commit, late failure, undo and redo ------------------------------------------------------

    private static async Task Composition(Action<bool,string> check)
    {
        const string label="Composition: ";
        using var a=Project(GameVersion.USUM,Trades);using var b=Project(GameVersion.USUM,Trades);using var g=Project(GameVersion.USUM,Trades);
        var original=Files(Open(a));
        ProfileTemplateChecks.Use(Open(a),ProfileTemplateChecks.Shops(Open(a),false),7);ApplyTrades(Open(a));
        var edited=Files(Open(a));
        var full=FromHistory(Open(a));var ops=full.Operations.Select(o=>o with {After=[]}).ToArray();
        check(ops.Select(o=>o.Type).SequenceEqual(["template.authored","trades.accept-any"])&&ops[0].Cro?.Mode==CroPreventiveIntegrity.Preventive,label+"studio shops (preventive) and accept-any in one profile ["+string.Join(",",ops.Select(o=>o.Type))+"]");
        // A late unit that fails aborts the whole application: accept-any again, declaring the original code.bin, which the first run already
        // changed on the stage. (Without that condition it would not fail: over its own installed state it runs as unchanged, by contract.)
        var before=Files(Open(g));string journal=HistorySha(Open(g));
        string code0=Path.Combine(g.Game.ExeFS,"code.bin");
        var stale=new HistoryReference("file",HistoryCapture.Reference(g.Root,code0),Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(code0))));
        var (code,message)=await Try(With(full,[..ops,ops[1] with {Id=Guid.NewGuid().ToString("D"),Preconditions=[..ops[1].Preconditions,stale]}]),g);
        check(code=="precondition-failed"&&message.Contains("estado que dejan",StringComparison.Ordinal)&&Same(before,Files(Open(g)))&&journal==HistorySha(Open(g)),label+"a late failure leaves no change and no history ["+(code??"ran")+": "+message+"]");
        var d=With(full,ops);var plan=ProfileRunner.Plan(d,Open(b),new());
        check(plan.Executable,label+"it plans"+Why(plan));
        if(!plan.Executable)return;
        var report=await ProfileRunner.ExecuteAsync(plan,Open(b));
        check(Same(edited,Files(Open(b))),label+"the same files as the studio and the statics editor"+Differs(edited,Files(Open(b))));
        var applied=Files(Open(b));
        ProfileRunner.Undo(Open(b),report.ApplicationId);
        check(Same(original,Files(Open(b))),label+"one undo restores the project");
        ProfileRunner.Redo(Open(b),report.ApplicationId);
        check(Same(applied,Files(Open(b))),label+"one redo brings the whole application back");
        var rebuilt=FromHistory(Open(b));
        check(rebuilt.Operations.Select(o=>o.Type).SequenceEqual(ops.Select(o=>o.Type))&&rebuilt.Operations[0].Cro?.Mode==CroPreventiveIntegrity.Preventive&&
              rebuilt.Operations.Zip(ops).All(p=>p.First.Id==p.Second.Id),label+"the profile rebuilt after undo and redo keeps the operations, their identities and the CRO mode");
    }
}
