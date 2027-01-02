using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using pk3DS.Core;
using pk3DS.Core.CTR;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using static ProfileSecondaryChecks;

/// <summary>
/// Profile V2 executors of the complex native add-ons (P1.4-D4-C): <c>patch.player-level-caps</c>, <c>patch.nature-mints</c>,
/// <c>patch.nature-mints-icons</c>, <c>patch.persistent-items</c>, <c>patch.alpha-system</c> and <c>patch.mega-ability-sync</c>. The reference is the
/// installer: it saves on project A, a profile is made from that history, the runner applies it on an identical project B, and the profile rebuilt
/// from B runs again on C. Synthetic files built by the tests (none is an original resource); the Alpha System and Mega Ability Sync profiles, the
/// identity of the synthetic USUM executable and the 21 icon images are synthetic stand-ins given through the internal test seam. The X/Y installers
/// admit only accredited originals: they are covered by their refusals. No ROM, not in game: equal bytes here do not attest a real ROM.
/// </summary>
internal static class ProfileAddonChecks
{
    private const ulong X=0x0004000000055D00,UltraMoon=0x00040000001B5100;
    private sealed record Case(string Type,string Label,Action<Fixture> Setup,Action<GameProjectSession> Apply,bool Toggle=false,string? Other=null);
    private static string Hash(byte[] b)=>Convert.ToHexString(SHA256.HashData(b));

    // ---- synthetic fixtures ---------------------------------------------------------------------------------------------------

    private static void Header(Fixture f,ulong title)=>File.WriteAllBytes(Path.Combine(f.Root,"HeaderNCCH0.bin"),ProfileGameplayChecks.Ncch(title));
    private static readonly (byte[] Code,MultitypeUnlockProfile[] Profiles) Alpha=MultitypeUnlockChecks.Synthetic();
    private static readonly MegaAbilitySyncProfile MegaProfile=MegaAbilitySyncChecks.Profile();
    /// <summary>
    /// Ultra Moon with one synthetic Battle.cro shared by Player Level Caps, Persistent Items and Mega Ability Sync (the Mega Ability Sync module of its
    /// own checks, built on the Player Level Caps skeleton with the two Persistent Items gates), its static.crs, a code.bin with the Rare Candy hook and the
    /// words the Mega address resolution reads, two Shiny Rate sites, and a static.crr that credits every CRO.
    /// </summary>
    internal static void Combined(Fixture f)
    {
        var (crs,mega,_)=MegaAbilitySyncChecks.StaticModule();
        byte[] code=DefinitiveGameDataCapsChecks.StockCode();mega.CopyTo(code,0);
        new byte[]{0x23,0x00,0xD4,0xE5,0x01,0x50,0x85,0xE2,0x05,0x00,0x50,0xE1,0xDE,0xFF,0xFF,0xCA}.CopyTo(code,0x3010);
        new byte[]{0x00,0x20,0x22,0xE0,0x02,0x30,0x21,0xE2,0x03,0x20,0x92,0xE1,0x1C,0x00,0x00,0x0A}.CopyTo(code,0x4010);
        File.WriteAllBytes(Path.Combine(f.Game.RomFS,"Battle.cro"),MegaAbilitySyncChecks.Module());
        File.WriteAllBytes(Path.Combine(f.Game.RomFS,"static.crs"),crs);
        File.WriteAllBytes(Path.Combine(f.Game.ExeFS,"code.bin"),code);
        Header(f,UltraMoon);SyntheticCrr.Credit(f.Game.RomFS);
    }
    internal static void AlphaSetup(Fixture f){File.WriteAllBytes(Path.Combine(f.Game.ExeFS,"code.bin"),Alpha.Code);Header(f,UltraMoon);}

    private static UsumNatureMintProfile? _mint;
    private static UsumNatureMintProfile MintIdentity(byte[] bytes)=>_mint is {} p&&Hash(UsumMintIconLayout.NormalizeCode(bytes))==p.CodeSha256?p:throw new InvalidDataException("Ejecutable sintético no reconocido.");
    /// <summary>Ultra Moon with the synthetic mint fixture of UsumNatureMintChecks and the item-image table and archive of the icon checks.</summary>
    /// <summary>The identity of the executable <see cref="Mints"/> writes (P2.2-C: the deferred mint checks use it through the seam).</summary>
    internal static UsumNatureMintProfile SyntheticMintIdentity(byte[] bytes)=>MintIdentity(bytes);
    internal static void Mints(Fixture f)
    {
        var profile=UsumNatureMintChecks.Setup(f,true);
        byte[] code=new byte[UsumMintIconLayout.TableOffset+UsumMintIconLayout.ItemCount*4+16];code[0]=2;
        for(int item=0;item<960;item++)BitConverter.GetBytes(item%769).CopyTo(code,UsumMintIconLayout.TableOffset+item*4);
        foreach(var mint in UsumNatureMintCatalog.Mints)BitConverter.GetBytes(mint.ItemId==622?492:768).CopyTo(code,UsumMintIconLayout.TableOffset+mint.ItemId*4);
        File.WriteAllBytes(Path.Combine(f.Game.ExeFS,"code.bin"),code);_mint=profile with {CodeSha256=Hash(code)};
        byte[] icon=UsumMintIconGraphics.Compress(Textures[0]);
        f.WriteGarc(Path.GetFullPath(Path.Combine(f.Game.RomFS,UsumMintIconLayout.ArchivePath)),Enumerable.Range(0,769).Select(_=>icon).ToArray(),f.Game.GetGARCReference("itemicons"));
    }
    /// <summary><see cref="Mints"/> with the mints installed by their installer (the icons need them).</summary>
    internal static void MintsInstalled(Fixture f){Mints(f);var e=new UsumNatureMintService(f.Session,MintIdentity);e.Apply(e.Inspect());}

    /// <summary><see cref="Mints"/> with a second CRO in the inventory (opaque, credited by static.crr): what the mints inspection also reads.</summary>
    internal static void MintsInventory(Fixture f)
    {
        Mints(f);
        byte[] bag=File.ReadAllBytes(Path.Combine(f.Game.RomFS,"Bag.cro"));
        byte[] shop=CroIntegrity.Rebuild(Review73Checks.Cro());File.WriteAllBytes(Path.Combine(f.Game.RomFS,"Shop.cro"),shop);
        byte[] crr=new byte[0x400];BitConverter.GetBytes(0x380).CopyTo(crr,0x350);BitConverter.GetBytes(2).CopyTo(crr,0x354);
        File.WriteAllBytes(Path.Combine(f.Game.RomFS,".crr","static.crr"),CroIntegrity.RebuildCrr(crr,[bag,shop]));
    }
    internal static void MintsInventoryInstalled(Fixture f){MintsInventory(f);var e=new UsumNatureMintService(f.Session,MintIdentity);e.Apply(e.Inspect());}

    private static byte[] Png(int index)
    {
        using var bitmap=new Bitmap(24,24);
        for(int y=0;y<24;y++)for(int x=0;x<24;x++)bitmap.SetPixel(x,y,Color.FromArgb(x==12&&y==12?64:255,x<12?255:0,y<12?255:0,(index*11)%256));
        using var stream=new MemoryStream();bitmap.Save(stream,ImageFormat.Png);return stream.ToArray();
    }
    private static readonly byte[][] Pngs=Enumerable.Range(0,21).Select(Png).ToArray();
    private static readonly byte[][] Textures=Pngs.Select(UsumMintIconGraphics.ConvertPng).ToArray();
    private static readonly UsumMintIconSource[] Sources=UsumMintIconSources.All.Select((s,i)=>s with {PngSha256=Hash(Pngs[i]),TextureSha256=Hash(Textures[i])}).ToArray();

    /// <summary>The local icon folder of the seam (a temporary folder of this run, never the application's).</summary>
    private sealed class Cache:IDisposable
    {
        internal readonly string Folder=Path.Combine(Path.GetTempPath(),"dr-d4c-icons-"+Guid.NewGuid().ToString("N"));
        internal Cache(){Directory.CreateDirectory(Folder);for(int i=0;i<21;i++)File.WriteAllBytes(Path.Combine(Folder,Sources[i].Slug+".png"),Pngs[i]);}
        internal ProfileAddonSeam.Catalogs Catalogs=>new(Alpha:Alpha.Profiles,MegaSync:MegaProfile,Mints:MintIdentity,IconSources:Sources,IconCache:Folder);
        public void Dispose(){try{Directory.Delete(Folder,true);}catch(IOException){}}
    }

    // ---- the installers as their editors run them ----------------------------------------------------------------------------

    private static readonly Dictionary<string,int> On=new(){["Enable"]=1},Off=new(){["Enable"]=0};
    private static void ApplyAlpha(GameProjectSession s,bool enable)=>new GameRksUnlockService(s,Alpha.Profiles).Save(1,enable?On:Off);
    private static void ApplyMega(GameProjectSession s,bool enable)=>new GameMegaAbilitySyncService(s,MegaProfile).Save(1,enable?On:Off);
    private static void ApplyPersistent(GameProjectSession s)=>new GamePersistentItemsService(s).Save(1,On);
    private static LevelCapTable Table(){var t=LevelCapTable.Default();return new LevelCapTable{Entries=t.Entries.Select((e,i)=>i==0?e with {Cap=17}:e).ToList()};}
    private static void ApplyCaps(GameProjectSession s){var e=new GamePlayerLevelCapService(s);e.Apply(e.Preview(Table()));}
    private static void ApplyMints(GameProjectSession s){var e=new UsumNatureMintService(s,MintIdentity);e.Apply(e.Inspect());}
    private static void ApplyIcons(GameProjectSession s){var e=new UsumMintIconService(s,MintIdentity,Sources);e.Apply(e.Prepare(Textures));}
    private static void ApplyShiny(GameProjectSession s){var e=new GameShinyRateService(s);var p=e.Preview(300,false);e.Apply(p.File,p.Changes,false);}

    internal static async Task Run(Action<bool,string> check)
    {
        using var state=new TestState();using var cache=new Cache();
        Registry(check);
        using(var probe=Project(GameVersion.USUM,Mints)){}
        var seam=cache.Catalogs;
        await Steps(check,"USUM alpha",c=>Module(new("patch.alpha-system","Alpha System",AlphaSetup,s=>ApplyAlpha(s,true),Toggle:true,Other:"usum.multitype-unlock"),c,seam));
        await Steps(check,"USUM mega sync",c=>Module(new("patch.mega-ability-sync","Mega Ability Sync",Combined,s=>ApplyMega(s,true),Toggle:true,Other:"mega-evolution.unlock-from-start"),c,seam));
        await Steps(check,"USUM persistent",c=>Module(new("patch.persistent-items","Persistent Items",Combined,ApplyPersistent,Other:"usum.multitype-unlock"),c,seam));
        await Steps(check,"USUM caps",c=>Module(new("patch.player-level-caps","Player Level Caps",Combined,ApplyCaps,Other:GameXYPlayerCapsService.ActionId),c,seam));
        await Steps(check,"USUM mints",c=>Module(new("patch.nature-mints","nature mints",Mints,ApplyMints,Other:Gen6NatureMintService.ActionId),c,seam));
        await Steps(check,"USUM icons",c=>Module(new("patch.nature-mints-icons","mint icons",MintsInstalled,ApplyIcons,Other:"usum.nature-mints.install"),c,seam));
        await Steps(check,"Alpha both",c=>AlphaBoth(c,seam));
        await Steps(check,"Mega states",c=>MegaStates(c,seam));
        await Steps(check,"Caps Gen7",c=>CapsGen7(c,seam));
        await Steps(check,"Icons resources",c=>IconResources(c,cache));
        await Steps(check,"Mints and icons",c=>MintsAndIcons(c,seam));
        await Steps(check,"R01 icon reads",c=>IconReads(c,seam));
        await Steps(check,"R02 CRO modes",c=>CroModes(c,seam));
        await Steps(check,"X/Y variants",XYVariants);
        await Steps(check,"Shared Battle.cro",c=>Composition(c,seam));
        check(ProfileAddonSeam.Current is null,"Seam_NoneOutsideItsScope");
    }
    private static async Task Steps(Action<bool,string> check,string label,Func<Action<bool,string>,Task> run)
    {
        try{await run(check);}catch(Exception e){check(false,label+": "+e.GetType().Name+" "+e.Message+" @ "+string.Join(" < ",(e.StackTrace??"").Split('\n').Take(3).Select(l=>l.Trim())));}
    }

    private static void Registry(Action<bool,string> check)
    {
        // The registry checks of the earlier phases, with their lists of types still without executor brought up to date (lesson of D4-B R01).
        ProfileExecutorChecks.Registry(check);ProfileSecondaryChecks.Registry(check);ProfileManualChecks.Registry(check);ProfileTemplateChecks.Registry(check);
        ProfileNativeChecks.Registry(check);ProfileGameplayChecks.Registry(check);
        check(Profile3dsAddons.Types.All(t=>ProfileExecutorRegistry.Default.Find(t) is Profile3dsExecutor&&ProfileOperationRegistry.Default.Find(t) is {Executable:true,Kind:OperationTypeRegistry.NativePatch})&&
              Profile3dsAddons.All().SelectMany(e=>e.Types).Order(StringComparer.Ordinal).SequenceEqual(Profile3dsAddons.Types.Order(StringComparer.Ordinal)),"Registry_EveryD4CTypeHasOneExecutor");
        int executable=ProfileOperationRegistry.Default.All.Count(c=>c.Executable&&c.Platforms.Contains("3ds"));
        check(executable==62+2+Profile3dsAnalysis.Types.Length&&Profile3dsExecutors.Every.Distinct().Count()==Profile3dsExecutors.Every.Length,"Registry_ExecutableTypes ["+executable+"]");
        check(new[]{"template.stats","patch.cro-recipes"}.All(t=>ProfileExecutorRegistry.Default.Find(t) is null&&ProfileOperationRegistry.Default.Find(t) is {Executable:false}),
            "Registry_StatsAndCroRecipesStayWithoutExecutor");
        var families=new Dictionary<string,string[]>{["patch.player-level-caps"]=["XY","ORAS","SM","USUM"],["patch.nature-mints"]=["XY","ORAS","SM","USUM"],["patch.nature-mints-icons"]=["XY","ORAS","SM","USUM"],
            ["patch.persistent-items"]=["XY","ORAS","SM","USUM"],["patch.alpha-system"]=["USUM"],["patch.mega-ability-sync"]=["XY","USUM"]};
        check(families.All(p=>ProfileOperationRegistry.Default.Find(p.Key)!.Families.SetEquals(p.Value)),"Registry_FamiliesFollowTheInstallers");
        check(Profile3dsAddons.Types.All(t=>ProfileOperationRegistry.Default.Find(t) is {RngModes:var r}&&r.SetEquals([ProfileOperationRegistry.RngNone]))&&
              ProfileOperationRegistry.Default.Find("patch.player-level-caps")!.CroModes.Count==2&&Profile3dsAddons.Types.Where(t=>t!="patch.player-level-caps").All(t=>ProfileOperationRegistry.Default.Find(t)!.CroModes.Count==0),
            "Registry_AddonsDrawNothingAndOnlyCapsCarriesTheCroMode");
        check(ProfileExecutorRegistry.Default.Find("patch.alpha-system")!=ProfileExecutorRegistry.Default.Find("patch.multitype")&&
              ProfileExecutorRegistry.Default.Find("patch.mega-ability-sync")!=ProfileExecutorRegistry.Default.Find("patch.mega-unlock"),"Registry_AlphaIsNotMultitypeAndSyncIsNotMegaUnlock");
    }

    private static ProfileV2Document Edit(ProfileV2Document d,Func<ProfileV2Operation,ProfileV2Operation> edit)=>With(d,d.Operations.Select(edit).ToArray());
    private static JsonObject Mutate(JsonObject config,Action<JsonObject> edit){var copy=(JsonObject)config.DeepClone();edit(copy);return copy;}
    private static string Deps(HistoryOperationRecord r)=>" ["+string.Join(", ",r.Dependencies.Select(x=>x.Kind+" "+x.Ref))+"]";
    private static bool Names(HistoryReference x,Fixture f,string path)=>string.Equals(ProjectFileNames.Identity(x.Ref),ProjectFileNames.Identity(Path.GetRelativePath(f.Root,path)),StringComparison.OrdinalIgnoreCase);
    private static string? Text(JsonNode? n)=>n is JsonValue v&&v.TryGetValue(out string? s)?s:null;

    /// <summary>The A→B→C chain of D4-A/D4-B with the checks of a native add-on, under the seam's catalogs.</summary>
    private static async Task Module(Case item,Action<bool,string> check,ProfileAddonSeam.Catalogs catalogs)
    {
        using var scope=ProfileAddonSeam.Use(catalogs);
        const GameVersion version=GameVersion.USUM;string label="USUM "+item.Label+": ";
        using var a=Project(version,item.Setup);using var b=Project(version,item.Setup);using var c=Project(version,item.Setup);
        int earlier=Records(Open(a)).Length;var original=Files(Open(a));
        item.Apply(Open(a));
        var edited=Files(Open(a));var records=Records(Open(a));
        check(!Same(original,edited)&&records.Length==earlier+1&&records[^1].Type==item.Type&&records[^1].Rng is null,label+"the installer records the add-on ["+records.LastOrDefault()?.Type+"]");
        var reference=records[^1];
        var full=FromHistory(Open(a));var op=full.Operations[^1];
        var d=With(full,op with {After=[]});
        check(op.Preconditions.Any(p=>p.Kind is "record" or "file"),label+"the bytes it changes travel as conditions");
        string json=op.Config.ToJsonString();
        check(d.Embedded.Count==0&&!json.Contains(Path.GetTempPath().TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)&&!json.Contains(".png",StringComparison.OrdinalIgnoreCase)&&json.Length<4000,
            label+"the profile carries the instruction and its table, never a payload, an image or a path");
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
        check(again.Id==op.Id&&again.Rng.Mode==ProfileOperationRegistry.RngNone&&again.Preconditions.Length==op.Preconditions.Length&&again.Type==op.Type&&again.Cro==op.Cro,
              label+"the rebuilt profile keeps identity, no seed, its conditions and its CRO mode");
        var (code,message)=await Try(With(rebuilt,again with {After=[]}),c);
        check(code is null&&Same(edited,Files(Open(c))),label+"the rebuilt profile gives the same bytes again ["+(code??"ran")+": "+message+"]");

        // Strict configuration: nothing unknown is ignored, nothing missing is filled in, no other instruction is accepted.
        await Refused(Configure(d,o=>o["Surprise"]=1),version,item.Setup,check,label+"an unknown option blocks","config-invalid");
        await Refused(Configure(d,o=>o.Remove("Parameters")),version,item.Setup,check,label+"missing parameters block","config-invalid");
        await Refused(Configure(d,o=>o["Instruction"]=item.Other),version,item.Setup,check,label+"another instruction ("+item.Other+") blocks","config-invalid");
        await Refused(Configure(d,o=>o["Requires"]!["Capability"]="patch.multitype"),version,item.Setup,check,label+"another capability blocks","config-invalid");
        await Refused(Configure(d,o=>o["State"]="removed2"),version,item.Setup,check,label+"another state blocks","config-invalid");
        await Refused(Configure(d,o=>o["Requires"]!["Game"]="SM"),version,item.Setup,check,label+"an add-on recorded in another game blocks","executor-incompatible");
        await Refused(Configure(d,o=>o["Parameters"]!["Extra"]="1"),version,item.Setup,check,label+"an unknown parameter blocks","config-invalid");
        if(item.Toggle)await Refused(Configure(d,o=>o["Parameters"]!["Enable"]="0"),version,item.Setup,check,label+"«Enable» that contradicts the state blocks","config-invalid");
        // Conditions: never dropped to make it portable, never ignored when wrong.
        await Refused(Edit(d,o=>o with {Preconditions=o.Preconditions.Where(p=>p.Kind=="operation").ToArray()}),version,item.Setup,check,label+"without its byte conditions it is refused","precondition-missing");
        await Refused(Edit(d,o=>o with {Preconditions=o.Preconditions.Select(p=>p.Kind is "record" or "file"?p with {Sha256=new string('A',64)}:p).ToArray()}),version,item.Setup,check,
            label+"an altered condition blocks before writing","precondition-failed");
        // Reapplied on the installed project: the bytes it declared are no longer there.
        var installed=Files(Open(a));string journal=HistorySha(Open(a));
        (code,message)=await Try(d,a);
        check(code=="precondition-failed"&&Same(installed,Files(Open(a)))&&journal==HistorySha(Open(a)),label+"reapplying it over the installed state blocks without changes ["+(code??"ran")+"]");
        // Already in the state asked, without byte conditions: confirmed without writing, its reads kept as dependencies (R01).
        var confirm=Edit(d,o=>o with {Preconditions=o.Preconditions.Where(p=>p.Kind=="operation").ToArray()});int count=Records(Open(a)).Length;
        // An installer that recorded a CRO/CRR update cannot confirm it without writing: that update is a result of a write (config-mismatch).
        bool updated=Text(op.Config["Parameters"]?[CroPreventiveIntegrity.UpdateKey]) is not null;
        ProfilePlan plan2=ProfileRunner.Plan(confirm,Open(a),new());ProfileRunReport? report2=null;
        if(updated)(code,message)=await Try(confirm,a);
        else if(plan2.Executable)report2=await ProfileRunner.ExecuteAsync(plan2,Open(a));
        bool confirmed=report2 is not null&&Same(installed,Files(Open(a)))&&report2.Units[0].Files.Length==0&&Records(Open(a)).Length==count+1&&Records(Open(a))[^1].Dependencies.Length>0;
        check(updated?code=="config-mismatch"&&Same(installed,Files(Open(a))):confirmed,
            label+(updated?"an already installed project cannot credit the recorded integrity update ["+(code??"ran")+": "+message+"]":"already installed, it writes nothing and keeps its reads"+Why(plan2)+(report2 is null?"":Deps(Records(Open(a))[^1]))));
    }

    // ---- Alpha System -----------------------------------------------------------------------------------------------------------

    private static async Task AlphaBoth(Action<bool,string> check,ProfileAddonSeam.Catalogs catalogs)
    {
        using var scope=ProfileAddonSeam.Use(catalogs);
        using var a=Project(GameVersion.USUM,AlphaSetup);using var b=Project(GameVersion.USUM,AlphaSetup);
        var original=Files(Open(a));
        ApplyAlpha(Open(a),true);ApplyAlpha(Open(a),false);
        var full=FromHistory(Open(a));var ops=full.Operations[^2..];
        check(ops.Select(o=>Text(o.Config["State"])).SequenceEqual(["enabled","disabled"])&&Same(original,Files(Open(a))),"Alpha: install and removal are two states of one instruction");
        var (code,message)=await Try(With(full,ops.Select(o=>o with {After=[]}).ToArray()),b);
        check(code is null&&Same(original,Files(Open(b)))&&Records(Open(b)).TakeLast(2).Select(r=>Text(r.Config["State"])).SequenceEqual(["enabled","disabled"]),
            "Alpha: installed and removed by the profile, back to the original bytes ["+(code??"ran")+": "+message+"]");
        var remove=With(full,ops[1] with {After=[],Preconditions=[]});
        var plan=ProfileRunner.Plan(remove,Open(b),new());var report=plan.Executable?await ProfileRunner.ExecuteAsync(plan,Open(b)):null;
        var r=Records(Open(b))[^1];
        check(report is not null&&report.Units[0].Files.Length==0&&r.Dependencies.Any(x=>Names(x,b,Path.Combine(b.Game.ExeFS,"code.bin")))&&r.Dependencies.Any(x=>Names(x,b,Path.Combine(b.Root,"HeaderNCCH0.bin"))),
            "Alpha: already only Silvally, the removal writes nothing and keeps code.bin and NCCH as reads"+Why(plan)+(report is null?"":Deps(r)));
        var install=With(full,ops[0] with {After=[]});
        await Refused(install,GameVersion.USUM,f=>{AlphaSetup(f);Header(f,0x0004000000175E00);},check,"Alpha: a title that is not Ultra Sun or Ultra Moon is refused","executor-incompatible");
        // The accredited catalog only: outside the seam the synthetic code is not accredited, whatever the profile says.
        scope.Dispose();
        using(var g=Project(GameVersion.USUM,AlphaSetup))
        {
            var before=Files(Open(g));var run=await Try(install,g);
            check(run.Code=="executor-incompatible"&&Same(before,Files(Open(g))),"Alpha: the profile cannot choose a catalog; without the seam only the accredited one is used ["+run.Code+"]");
        }
        // Multitype and the Alpha System: two instructions of two types, never confused.
        var multitype=Edit(install,o=>o with {Type="patch.multitype",Algo=o.Algo.Replace("patch.alpha-system","patch.multitype",StringComparison.Ordinal),Config=Mutate(o.Config,c=>c["Requires"]!["Capability"]="patch.multitype")});
        using var inner=ProfileAddonSeam.Use(catalogs);
        await Refused(multitype,GameVersion.USUM,AlphaSetup,check,"Alpha: its instruction is not accepted as Multitype","config-invalid");
    }

    // ---- Mega Ability Sync ------------------------------------------------------------------------------------------------------

    private static async Task MegaStates(Action<bool,string> check,ProfileAddonSeam.Catalogs catalogs)
    {
        using var scope=ProfileAddonSeam.Use(catalogs);
        using var a=Project(GameVersion.USUM,Combined);using var b=Project(GameVersion.USUM,Combined);
        var original=Files(Open(a));string crr=Path.Combine(a.Game.RomFS,".crr","static.crr");
        ApplyMega(Open(a),true);var installed=Files(Open(a));ApplyMega(Open(a),false);
        var full=FromHistory(Open(a));var ops=full.Operations[^2..];
        check(ops.Select(o=>Text(o.Config["Instruction"])).SequenceEqual([ProfileMegaAbilitySyncExecutor.Install,ProfileMegaAbilitySyncExecutor.Remove])&&
              ops.All(o=>Text(o.Config["Parameters"]![CroPreventiveIntegrity.Key])==CroPreventiveIntegrity.Preventive&&o.Cro is null),"Mega Sync: install and removal, both recorded preventive in their parameters");
        check(installed.Keys.Where(k=>installed[k]!=original.GetValueOrDefault(k)).Select(Path.GetFileName).Order().SequenceEqual(["Battle.cro","static.crr"]),
            "Mega Sync: the installer writes Battle.cro and its static.crr entry, and only reads static.crs and code.bin");
        var (code,message)=await Try(With(full,ops.Select(o=>o with {After=[]}).ToArray()),b);
        check(code is null&&Same(original,Files(Open(b))),"Mega Sync: installed and removed by the profile ["+(code??"ran")+": "+message+"]");
        var r=Records(Open(b))[^2];
        check(r.Dependencies.Any(x=>Names(x,b,Path.Combine(b.Game.RomFS,"static.crs")))&&r.Dependencies.Any(x=>Names(x,b,Path.Combine(b.Game.ExeFS,"code.bin"))),
            "Mega Sync: static.crs and code.bin are dependencies of the run that wrote"+Deps(r));
        // Recorded before HOTFIX-03 (no marker): replayed as legacy, Battle.cro only, static.crr untouched (INTEG-CRO-04).
        var legacy=With(full,ops[0] with {After=[],Config=Mutate(ops[0].Config,c=>{var p=c["Parameters"]!.AsObject();p.Remove(CroPreventiveIntegrity.Key);p.Remove(CroPreventiveIntegrity.UpdateKey);p.Remove(CroPreventiveIntegrity.InventoryKey);}),
            Preconditions=ops[0].Preconditions.Where(p=>!p.Ref.Contains("static.crr",StringComparison.OrdinalIgnoreCase)).ToArray()});
        using(var g=Project(GameVersion.USUM,Combined))
        {
            byte[] before=File.ReadAllBytes(Path.Combine(g.Game.RomFS,".crr","static.crr"));
            (code,message)=await Try(legacy,g);
            var rec=Records(Open(g))[^1];
            check(code is null&&File.ReadAllBytes(Path.Combine(g.Game.RomFS,".crr","static.crr")).SequenceEqual(before)&&Text(rec.Config["Parameters"]![CroPreventiveIntegrity.Key])==CroPreventiveIntegrity.Legacy,
                "Mega Sync: an operation without the marker runs as legacy and leaves static.crr as it was ["+(code??"ran")+": "+message+"]");
        }
        // The preventive mode never repairs: a stale static.crr before installing is refused with nothing written.
        await Refused(With(full,ops[0] with {After=[],Preconditions=ops[0].Preconditions.Where(p=>!p.Ref.Contains("static.crr",StringComparison.OrdinalIgnoreCase)).ToArray()}),
            GameVersion.USUM,f=>{Combined(f);string p=Path.Combine(f.Game.RomFS,".crr","static.crr");byte[] x=File.ReadAllBytes(p);x[0x358]^=0xFF;File.WriteAllBytes(p,x);},check,
            "Mega Sync: a stale static.crr is never repaired silently","executor-incompatible");
        // Its protocol and game are what the installer records; another protocol is not a choice.
        await Refused(Configure(With(full,ops[0] with {After=[]}),o=>o["Parameters"]!["Protocol"]="2"),GameVersion.USUM,Combined,check,"Mega Sync: another protocol blocks","config-invalid");
        await Refused(Configure(With(full,ops[0] with {After=[]}),o=>o["Instruction"]=ProfileMegaAbilitySyncExecutor.Remove),GameVersion.USUM,Combined,check,"Mega Sync: the removal instruction with an install state blocks","config-invalid");
        await Refused(Configure(With(full,ops[0] with {After=[]}),o=>o["Parameters"]!["IntegrityRepair"]="Battle.cro"),GameVersion.USUM,Combined,check,"Mega Sync: no repair parameter is accepted","config-invalid");
    }

    // ---- Player Level Caps Gen7 ------------------------------------------------------------------------------------------------

    private static async Task CapsGen7(Action<bool,string> check,ProfileAddonSeam.Catalogs catalogs)
    {
        using var scope=ProfileAddonSeam.Use(catalogs);
        using var a=Project(GameVersion.USUM,Combined);
        ApplyCaps(Open(a));
        var full=FromHistory(Open(a));var op=full.Operations[^1];var d=With(full,op with {After=[]});
        var table=PlayerLevelCapRecipe.Read(op.Config["Settings"]!.AsObject());
        check(op.Cro?.Mode==CroPreventiveIntegrity.Preventive&&table.Entries[0].Cap==17&&table.Entries.Count==Table().Entries.Count,"Caps: the recorded table (not today's defaults) and the preventive mode travel");
        // Independent of DEFINITIVE_BATCH_REPLAY: the profile records the table explicitly (the legacy replay keeps its own behaviour).
        string? previous=Environment.GetEnvironmentVariable("DEFINITIVE_BATCH_REPLAY");
        using(var b=Project(GameVersion.USUM,Combined))
        {
            (string? Code,string Message) run;
            Environment.SetEnvironmentVariable("DEFINITIVE_BATCH_REPLAY","1");
            try{run=await Try(d,b);}finally{Environment.SetEnvironmentVariable("DEFINITIVE_BATCH_REPLAY",previous);}
            var record=Records(Open(b))[^1];
            check(run.Code is null&&Same(Files(Open(a)),Files(Open(b)))&&record.Type=="patch.player-level-caps"&&record.Config["Settings"]?["Table"] is JsonObject&&
                  Environment.GetEnvironmentVariable("DEFINITIVE_BATCH_REPLAY")==previous,"Caps: with DEFINITIVE_BATCH_REPLAY=1 the profile still records its table and the variable is left as it was ["+run.Code+": "+run.Message+"]");
        }
        // Another table is another operation: the run never accepts a table the history did not record.
        var other=Configure(d,o=>{var rows=o["Settings"]!["Table"]!["Entries"]!.AsArray();rows[0]!["Cap"]=18;});
        await Refused(other,GameVersion.USUM,Combined,check,"Caps: a table that differs from its flags is refused by the capture","config-mismatch","precondition-missing");
        await Refused(Configure(d,o=>o["Settings"]!["Table"]!["Entries"]!.AsArray()[0]!["Kind"]=250),GameVersion.USUM,Combined,check,"Caps: an unknown condition kind blocks","config-invalid");
        // Recorded before HOTFIX-03: legacy, Battle.cro and code.bin only, as the installer under that mode.
        var legacy=With(full,op with {After=[],Cro=null,Config=Mutate(op.Config,c=>{foreach(string k in new[]{CroPreventiveIntegrity.Key,CroPreventiveIntegrity.UpdateKey,CroPreventiveIntegrity.InventoryKey})
            {c["Parameters"]!.AsObject().Remove(k);c["Settings"]!.AsObject().Remove(k);}}),Preconditions=op.Preconditions.Where(p=>!p.Ref.Contains("static.crr",StringComparison.OrdinalIgnoreCase)).ToArray()});
        using(var g=Project(GameVersion.USUM,Combined))using(var h=Project(GameVersion.USUM,Combined))
        {
            using(CroPreventiveIntegrity.Use(CroIntegrityMode.Legacy))ApplyCaps(Open(h));
            var (code,message)=await Try(legacy,g);
            check(code is null&&Same(Files(Open(h)),Files(Open(g))),"Caps: without a marker the profile replays the legacy mode, byte for byte as the installer in that mode ["+(code??"ran")+": "+message+"]");
        }
        await Refused(With(full,op with {After=[],Cro=new(ProfileV2.CroScheme,CroPreventiveIntegrity.Legacy)}),GameVersion.USUM,Combined,check,"Caps: a CRO mode that contradicts the recorded marker blocks","executor-incompatible");
        // Sun/Moon is not a family of the installer.
        string? refused=null;
        try{_=ProfileV2.Read(ProfileV2.Write(d with {Target=new("3ds","SM",7,["S","M"])}));}catch(ProfileV2Exception e){refused=e.Message;}
        check(refused is not null,"Caps: a Sun/Moon profile cannot hold it ["+refused+"]");
    }

    // ---- icons: local resources only ----------------------------------------------------------------------------------------------

    private static async Task IconResources(Action<bool,string> check,Cache cache)
    {
        using var scope=ProfileAddonSeam.Use(cache.Catalogs);
        using var a=Project(GameVersion.USUM,MintsInstalled);
        ApplyIcons(Open(a));var full=FromHistory(Open(a));var d=With(full,full.Operations[^1] with {After=[]});
        check(Text(full.Operations[^1].Config["Parameters"]!["SourceCommit"])==UsumMintIconSources.Commit&&!full.Operations[^1].Config.ToJsonString().Contains(cache.Folder,StringComparison.OrdinalIgnoreCase),
            "Icons: the source commit travels, the local folder never");
        async Task Without(string label,Action<string> damage,string expected)
        {
            using var other=new Cache();damage(other.Folder);
            using var inner=ProfileAddonSeam.Use(other.Catalogs);
            await Refused(d,GameVersion.USUM,MintsInstalled,check,label,"executor-incompatible");
            using var g=Project(GameVersion.USUM,MintsInstalled);var (_,message)=await Try(d,g);
            check(message.Contains(expected,StringComparison.Ordinal),label+": the diagnostic names it ["+message+"]");
        }
        await Without("Icons: a missing local image blocks, nothing is downloaded",f=>File.Delete(Path.Combine(f,Sources[3].Slug+".png")),Sources[3].Slug);
        await Without("Icons: an altered local image blocks",f=>File.WriteAllBytes(Path.Combine(f,Sources[5].Slug+".png"),Pngs[6]),Sources[5].Slug);
        await Without("Icons: a missing local folder blocks",f=>Directory.Delete(f,true),"perfil nunca");
        // The source catalog is the application's: a different commit recorded in the profile is not accepted.
        await Refused(Configure(d,o=>o["Parameters"]!["SourceCommit"]=new string('0',40)),GameVersion.USUM,MintsInstalled,check,"Icons: another source commit blocks","config-invalid");
        await Refused(Configure(d,o=>o["Parameters"]!["Conversion"]=ProfileNatureMintIconsExecutor.XYConversion),GameVersion.USUM,MintsInstalled,check,"Icons: another conversion blocks","config-invalid");
        // The mints are a real dependency, checked on the stage: without them the icons are refused with nothing written.
        await Refused(d with {},GameVersion.USUM,Mints,check,"Icons: without the mints installed on the stage it is refused","executor-incompatible","precondition-failed");
        // The icons never install the mints, and the mints never install the icons.
        using var b=Project(GameVersion.USUM,Mints);ApplyMints(Open(b));
        check(new UsumMintIconService(Open(b),MintIdentity,Sources).Inspect().State==UsumMintState.NotInstalled,"Icons: the mint installer leaves the icons to their own operation");
    }

    /// <summary>One profile installs the mints and then their icons: the icons are checked on the state the mints left on the stage.</summary>
    private static async Task MintsAndIcons(Action<bool,string> check,ProfileAddonSeam.Catalogs catalogs)
    {
        using var scope=ProfileAddonSeam.Use(catalogs);
        using var a=Project(GameVersion.USUM,Mints);using var b=Project(GameVersion.USUM,Mints);using var g=Project(GameVersion.USUM,Mints);
        var original=Files(Open(b));
        ApplyMints(Open(a));ApplyIcons(Open(a));
        var full=FromHistory(Open(a));var ops=full.Operations[^2..];
        var d=With(full,ops[0] with {After=[]},ops[1] with {After=ops[1].After.Where(x=>x==ops[0].Id).ToArray()});
        check(ops.Select(o=>o.Type).SequenceEqual(["patch.nature-mints","patch.nature-mints-icons"])&&Text(ops[0].Config["Parameters"]!["Semantics"])=="RealNature","Mints and icons: two operations, RealNature semantics recorded");
        var plan=ProfileRunner.Plan(d,Open(b),new());
        check(plan.Executable,"Mints and icons: it plans although the icons need what the first unit installs"+Why(plan));
        if(!plan.Executable)return;
        var report=await ProfileRunner.ExecuteAsync(plan,Open(b));
        check(Same(Files(Open(a)),Files(Open(b))),"Mints and icons: the same bytes as the two installers"+Differs(Files(Open(a)),Files(Open(b))));
        var applied=Files(Open(b));
        ProfileRunner.Undo(Open(b),report.ApplicationId);check(Same(original,Files(Open(b))),"Mints and icons: one undo restores the project");
        ProfileRunner.Redo(Open(b),report.ApplicationId);check(Same(applied,Files(Open(b))),"Mints and icons: one redo brings both back");
        // A late failure (the icons, after the mints ran on the stage) leaves nothing.
        var before=Files(Open(g));string journal=HistorySha(Open(g));
        var (code,message)=await Try(With(d,d.Operations[0],d.Operations[1] with {Config=Mutate(d.Operations[1].Config,o=>o["Parameters"]!["Phase"]="1.2")}),g);
        check(code=="config-invalid"&&Same(before,Files(Open(g)))&&journal==HistorySha(Open(g)),"Mints and icons: an invalid second unit blocks the whole profile ["+(code??"ran")+"]");
        using(var other=new Cache())
        {
            File.Delete(Path.Combine(other.Folder,Sources[0].Slug+".png"));
            using var inner=ProfileAddonSeam.Use(other.Catalogs);
            (code,message)=await Try(d,g);
            check(code=="executor-incompatible"&&Same(before,Files(Open(g)))&&journal==HistorySha(Open(g)),"Mints and icons: missing icon images refuse the profile before the mints are written ["+(code??"ran")+"]");
        }
    }

    // ---- R01: what the icons read through the mints inspection -------------------------------------------------------------------

    private static async Task IconReads(Action<bool,string> check,ProfileAddonSeam.Catalogs catalogs)
    {
        using var scope=ProfileAddonSeam.Use(catalogs);
        using var a=Project(GameVersion.USUM,MintsInventoryInstalled);using var b=Project(GameVersion.USUM,MintsInventoryInstalled);using var c=Project(GameVersion.USUM,MintsInventoryInstalled);
        ApplyIcons(Open(a));
        var full=FromHistory(Open(a));var op=full.Operations[^1];
        string[] Indirect(Fixture f)=>[Path.Combine(f.Root,"exheader.bin"),Path.Combine(f.Game.RomFS,"Shop.cro")];
        bool Kept(HistoryReference[] refs,Fixture f)=>Indirect(f).All(p=>refs.Any(x=>Names(x,f,p)));
        bool NotConditions(HistoryReference[] refs,Fixture f)=>!refs.Any(x=>Indirect(f).Any(p=>Names(x,f,p)));
        var (code,message)=await Try(With(full,op with {After=[]}),b);
        var rb=Records(Open(b))[^1];
        check(code is null&&Kept(rb.Dependencies,b)&&NotConditions(rb.Preconditions,b),
            "R01 Icons: installing keeps ExHeader and the CRO inventory the mints inspection read as dependencies, never as conditions ["+(code??"ran")+": "+message+"]"+Deps(rb));
        var rebuilt=FromHistory(Open(b));var again=rebuilt.Operations[^1];var inputs=again.Inputs??[];
        int[] order=inputs.Select(x=>Array.FindIndex(rb.Dependencies,y=>y.Ref==x.Ref)).ToArray();
        check(Kept(inputs,b)&&order.All(i=>i>=0)&&order.SequenceEqual(order.Order())&&NotConditions(again.Preconditions,b),
            "R01 Icons: the rebuilt profile carries them as inputs, in the recorded order, not as conditions ["+string.Join(", ",inputs.Select(x=>x.Ref))+"]");
        (code,message)=await Try(With(rebuilt,again with {After=[]}),c);
        var rc=Records(Open(c))[^1];
        check(code is null&&rc.Dependencies.Select(x=>x.Kind+" "+x.Ref+" "+x.Sha256).SequenceEqual(rb.Dependencies.Select(x=>x.Kind+" "+x.Ref+" "+x.Sha256)),
            "R01 Icons: the rebuilt profile records the same dependencies in the same order ["+(code??"ran")+": "+message+"]");
        // Confirming the installed state: nothing written, the same indirect reads kept.
        var confirm=With(full,op with {After=[],Preconditions=op.Preconditions.Where(p=>p.Kind=="operation").ToArray()});
        var plan=ProfileRunner.Plan(confirm,Open(b),new());var report=plan.Executable?await ProfileRunner.ExecuteAsync(plan,Open(b)):null;
        var rd=Records(Open(b))[^1];
        check(report is not null&&report.Units[0].Files.Length==0&&Kept(rd.Dependencies,b)&&NotConditions(rd.Preconditions,b),
            "R01 Icons: confirming the installed icons keeps ExHeader and the CRO inventory as dependencies"+Why(plan)+(report is null?"":Deps(rd)));
    }

    // ---- R02: the CRO mode, its markers and the equivalence ------------------------------------------------------------------------

    private static async Task CroModes(Action<bool,string> check,ProfileAddonSeam.Catalogs catalogs)
    {
        const string K=CroPreventiveIntegrity.Key,L=CroPreventiveIntegrity.Legacy,P=CroPreventiveIntegrity.Preventive;
        static JsonObject M(string? mode,string? update=null){var o=new JsonObject{["Game"]="USUM"};if(mode is not null)o[K]=mode;if(update is not null)o[CroPreventiveIntegrity.UpdateKey]=update;return o;}
        static JsonObject C(JsonObject parameters,JsonObject? settings=null){var o=new JsonObject{["State"]="applied",["Parameters"]=parameters};if(settings is not null)o["Settings"]=settings;return o;}
        static string? D(string type,JsonObject a,JsonObject b,string? cro=null)=>ProfileEquivalence.Difference(type,a,b,new Dictionary<string,byte[]>(),new Dictionary<string,byte[]>(),cro);
        check(D("patch.mega-ability-sync",C(M(null)),C(M(L))) is null&&D("patch.persistent-items",C(M(null)),C(M(L))) is null&&D("patch.player-level-caps",C(M(null),M(null)),C(M(L),M(L))) is null,
            "R02 Equivalence: an add-on recorded without the marker is legacy in its accredited members");
        check(D("patch.mega-ability-sync",C(M(null)),C(M(P))) is not null&&D("patch.persistent-items",C(M(null)),C(M(P))) is not null&&D("patch.player-level-caps",C(M(null),M(null)),C(M(P),M(P))) is not null,
            "R02 Equivalence: without a declared mode, a missing marker never stands for preventive");
        check(D("patch.player-level-caps",C(M(null),M(null)),C(M(P),M(P)),P) is null&&D("patch.player-level-caps",C(M(null),M(null)),C(M(P),M(P)),L) is not null&&
              D("patch.player-level-caps",C(M(L),M(L)),C(M(P),M(P)),P) is not null,"R02 Equivalence: the declared mode stands for the missing markers only, never for a written one");
        check(D("patch.mega-ability-sync",C(M(P)),C(M(P,"CRO y CRR"))) is not null&&D("patch.mega-ability-sync",C(M(P,"CRO y CRR")),C(M(P))) is not null,
            "R02 Equivalence: the derived integrity update is neither invented nor dropped");
        check(new[]{"patch.disguise","patch.multitype","patch.mega-unlock","patch.rare-candy","patch.shiny-rate","patch.alpha-system","patch.nature-mints","patch.cro-integrity"}
                  .All(t=>D(t,C(M(null)),C(M(L))) is not null&&D(t,C(M(null)),C(M(L)),L) is not null)&&
              D("patch.mega-ability-sync",C(M(L),M(null)),C(M(L),M(L))) is not null&&D("patch.persistent-items",C(M(L),M(null)),C(M(L),M(L))) is not null,
            "R02 Equivalence: other types, and members the installer does not mark, keep the strict comparison");
        var top=new JsonObject{["State"]="applied"};JsonObject Top(string m)=>new(){["State"]="applied",[K]=m};
        check(D("shops.randomize",top,Top(L)) is null&&D("shops.randomize",top,Top(P)) is not null&&D("shops.randomize",top,Top(P),P) is null,"R02 Equivalence: the top-level rule of the other CRO operations is unchanged");

        // At run time: the explicit mode reaches the equivalence; contradictory markers are refused.
        using var scope=ProfileAddonSeam.Use(catalogs);
        using var a=Project(GameVersion.USUM,Combined);
        ApplyCaps(Open(a));
        var full=FromHistory(Open(a));var op=full.Operations[^1];var d=With(full,op with {After=[]});
        check(op.Cro?.Mode==P&&Text(op.Config["Parameters"]![K])==P&&Text(op.Config["Settings"]![K])==P,"R02 Caps: the installer records the mode in cro, Parameters and Settings, all preventive");
        var bare=Edit(d,o=>o with {Config=Mutate(o.Config,c=>{c["Parameters"]!.AsObject().Remove(K);c["Settings"]!.AsObject().Remove(K);})});
        using(var b=Project(GameVersion.USUM,Combined))
        {
            var (code,message)=await Try(bare,b);
            check(code is null&&Same(Files(Open(a)),Files(Open(b)))&&Text(Records(Open(b))[^1].Config["Parameters"]![K])==P,
                "R02 Caps: with the mode only in cro, the run is preventive and equivalent ["+(code??"ran")+": "+message+"]");
        }
        await Refused(Edit(bare,o=>o with {Cro=new(ProfileV2.CroScheme,L)}),GameVersion.USUM,Combined,check,"R02 Caps: cro legacy over a preventive result is not equivalent","config-mismatch","precondition-failed");
        await Refused(Configure(d,o=>o["Settings"]![K]=L),GameVersion.USUM,Combined,check,"R02 Caps: a Settings marker that contradicts cro and Parameters blocks (only preventive is written there)","config-invalid","executor-incompatible");
        await Refused(Edit(d,o=>o with {Cro=null,Config=Mutate(o.Config,c=>c["Settings"]![K]=L)}),GameVersion.USUM,Combined,check,"R02 Caps: Parameters and Settings that disagree block without cro","config-invalid","executor-incompatible");
        await Refused(Edit(d,o=>o with {Cro=null,Config=Mutate(o.Config,c=>c["Parameters"]![K]=L)}),GameVersion.USUM,Combined,check,"R02 Caps: Parameters legacy against Settings preventive blocks","executor-incompatible");
    }

    // ---- X/Y: experimental and accredited-only variants ------------------------------------------------------------------------

    private static ProfileV2Document Declared(ProfileV2Document template,string type,JsonObject config)
    {
        var op=template.Operations[^1];
        return With(template,op with {Type=type,Algo=op.Algo.Replace(op.Type,type,StringComparison.Ordinal),Title=type,Config=config,Preconditions=[],After=[],Cro=null});
    }
    private static JsonObject Config(string instruction,string state,string game,string capability,JsonObject parameters)=>
        new(){["Instruction"]=instruction,["State"]=state,["Requires"]=new JsonObject{["Game"]=game,["Capability"]=capability},["Parameters"]=parameters};
    private static void XYSetup(Fixture f){ProfileNativeChecks.Shiny(f);Header(f,X);}

    private static async Task XYVariants(Action<bool,string> check)
    {
        ProfileV2Document t;
        using(var u=Project(GameVersion.XY,XYSetup)){var s=new GameShinyRateService(Open(u));var p=s.Preview(300,false);s.Apply(p.File,p.Changes,false);t=FromHistory(Open(u));}
        async Task Blocked(string label,ProfileV2Document d,string expected)
        {
            using var g=Project(GameVersion.XY,XYSetup);var before=Files(Open(g));string journal=HistorySha(Open(g));
            var (code,message)=await Try(d,g);
            check(code=="executor-incompatible"&&message.Contains(expected,StringComparison.Ordinal)&&Same(before,Files(Open(g)))&&journal==HistorySha(Open(g)),label+" ["+(code??"ran")+": "+message+"]");
        }
        var mints=Declared(t,"patch.nature-mints",Config(Gen6NatureMintService.ActionId,"applied","XY","patch.nature-mints",new(){["Profile"]="XY-Experimental",["ProductionEnabled"]="false",["Semantics"]="RealNature"}));
        // The composition contract admits accredited originals only (synthetic files are refused); --profile-apply-real runs them on a real copy.
        await Blocked("X/Y mints: a project its contract does not accredit is refused before writing",mints,"");
        await Refused(Configure(mints,o=>o["Parameters"]!["ProductionEnabled"]="true"),GameVersion.XY,XYSetup,check,"X/Y mints: a profile cannot promote it to production","config-invalid");
        var icons=Declared(t,"patch.nature-mints-icons",Config(Gen6MintIconService.ActionId,"applied","XY","patch.nature-mints-icons",
            new(){["Source"]="PokeAPI/sprites",["SourceCommit"]=UsumMintIconSources.Commit,["Conversion"]=ProfileNatureMintIconsExecutor.XYConversion}));
        await Blocked("X/Y icons: a project its contract does not accredit is refused before writing",icons,"");
        var mega=Declared(t,"patch.mega-ability-sync",Config(GameGen6MegaAbilitySyncService.ActionId,"enabled","XY","patch.mega-ability-sync",new(){["Enable"]="1",["Protocol"]=Gen6MegaAbilitySyncPatch.Protocol}));
        await Blocked("X/Y Mega Ability Sync: a project its contract does not accredit is refused before writing",mega,"");
        await Refused(Configure(mega,o=>o["Parameters"]!["Protocol"]="2"),GameVersion.XY,XYSetup,check,"X/Y Mega Ability Sync: another protocol blocks","config-invalid");
        await Refused(Configure(mega,o=>o["Parameters"]!["Enable"]="0"),GameVersion.XY,XYSetup,check,"X/Y Mega Ability Sync: «Enable» that contradicts the state blocks","config-invalid");
        // Player Level Caps and Persistent Items X/Y: their composition contract admits accredited originals only (synthetic files are refused).
        var caps=Declared(t,"patch.player-level-caps",Config(GameXYPlayerCapsService.ActionId,"enabled","XY","patch.player-level-caps",new(){["Caps"]="12,25,32,34,37,42,48,59,65,68",["Enable"]="1"}));
        await Blocked("X/Y caps: a project its contract does not accredit is refused before writing",caps,"");
        await Refused(Configure(caps,o=>o["Parameters"]!["Caps"]="30,25,32,34,37,42,48,59,65,68"),GameVersion.XY,XYSetup,check,"X/Y caps: caps that go backwards block","config-invalid");
        await Refused(Configure(caps,o=>o["State"]="removed"),GameVersion.XY,XYSetup,check,"X/Y caps: a removal must carry no caps and «Enable» 0","config-invalid");
        await Refused(Edit(caps,o=>o with {Cro=new(ProfileV2.CroScheme,CroPreventiveIntegrity.Preventive)}),GameVersion.XY,XYSetup,check,"X/Y caps: no CRO mode is accepted (the installer always rebuilds)","executor-incompatible");
        string sha=new('A',64);
        var items=Declared(t,"patch.persistent-items",Config(GameGen6PersistentItemsService.ActionId,"enabled","XY","patch.persistent-items",
            new(){["Enable"]="1",["TitleId"]="0004000000055E00",["SourceSHA256"]=sha,["ResultSHA256"]=sha}));
        await Blocked("X/Y Persistent Items: recorded in Pokémon Y, refused on Pokémon X",items,"Pokémon Y");
        await Blocked("X/Y Persistent Items: a project its contract does not accredit is refused",Configure(items,o=>o["Parameters"]!["TitleId"]="0004000000055D00"),"");
        await Refused(Configure(items,o=>o["Parameters"]!["SourceSHA256"]="abc"),GameVersion.XY,XYSetup,check,"X/Y Persistent Items: a malformed fingerprint blocks","config-invalid");
        await Refused(Configure(items,o=>o["Parameters"]!.AsObject().Remove("ResultSHA256")),GameVersion.XY,XYSetup,check,"X/Y Persistent Items: a missing fingerprint blocks","config-invalid");
        // USUM-only types and the USUM instructions are refused in X/Y.
        var usumItems=Declared(t,"patch.persistent-items",Config(ProfilePersistentItemsExecutor.Usum,"applied","XY","patch.persistent-items",new(){["Game"]="USUM"}));
        await Blocked("X/Y: the USUM Persistent Items instruction is refused",usumItems,"no corresponde");
        string? refused=null;
        try{_=Declared(t,"patch.alpha-system",Config(ProfileAlphaSystemExecutor.ActionId,"enabled","XY","patch.alpha-system",new(){["Enable"]="1"}));}catch(ProfileV2Exception e){refused=e.Message;}
        check(refused is not null,"X/Y: an X/Y profile cannot hold the Alpha System ["+refused+"]");
    }

    // ---- composition on one Battle.cro, and a mixed profile ------------------------------------------------------------------------

    private static async Task Composition(Action<bool,string> check,ProfileAddonSeam.Catalogs catalogs)
    {
        using var scope=ProfileAddonSeam.Use(catalogs);
        using var a=Project(GameVersion.USUM,Combined);using var b=Project(GameVersion.USUM,Combined);using var g=Project(GameVersion.USUM,Combined);
        var original=Files(Open(b));
        // D4-A Shiny Rate (code.bin) and the three add-ons that share Battle.cro and static.crr, each on the state the previous one left.
        ApplyShiny(Open(a));ApplyCaps(Open(a));ApplyPersistent(Open(a));ApplyMega(Open(a),true);
        var edited=Files(Open(a));
        var full=FromHistory(Open(a));var ops=full.Operations[^4..];
        var d=With(full,ops.Select((o,i)=>o with {After=i==0?[]:o.After.Where(x=>ops.Take(i).Any(p=>p.Id==x)).ToArray()}).ToArray());
        check(ops.Select(o=>o.Type).SequenceEqual(["patch.shiny-rate","patch.player-level-caps","patch.persistent-items","patch.mega-ability-sync"]),"Composition: D4-A and three D4-C add-ons in one profile ["+string.Join(",",ops.Select(o=>o.Type))+"]");
        var plan=ProfileRunner.Plan(d,Open(b),new());
        check(plan.Executable,"Composition: it plans"+Why(plan));
        if(!plan.Executable)return;
        var report=await ProfileRunner.ExecuteAsync(plan,Open(b));
        check(Same(edited,Files(Open(b))),"Composition: each installer revalidated on the stage gives the installers' bytes"+Differs(edited,Files(Open(b))));
        var applied=Files(Open(b));
        ProfileRunner.Undo(Open(b),report.ApplicationId);check(Same(original,Files(Open(b))),"Composition: one undo restores the project");
        ProfileRunner.Redo(Open(b),report.ApplicationId);check(Same(applied,Files(Open(b))),"Composition: one redo brings the whole application back");
        var rebuilt=FromHistory(Open(b)).Operations.Where(o=>Profile3dsAddons.Types.Contains(o.Type)||Profile3dsNative.Types.Contains(o.Type)).ToArray();
        check(rebuilt.Select(o=>o.Type).SequenceEqual(ops.Select(o=>o.Type))&&rebuilt.Zip(ops).All(p=>p.First.Id==p.Second.Id&&p.First.Cro==p.Second.Cro&&
              p.First.Preconditions.Length==p.Second.Preconditions.Length&&ProfileEquivalence.Difference(p.First.Type,p.Second.Config,p.First.Config,new Dictionary<string,byte[]>(),new Dictionary<string,byte[]>()) is null),
            "Composition: the profile rebuilt after undo and redo keeps identities, configuration, CRO modes and conditions");
        // A late failure: the last add-on cannot run as declared after the others ran on the stage; nothing persists.
        var before=Files(Open(g));string journal=HistorySha(Open(g));var last=d.Operations[^1];
        var (code,message)=await Try(With(d,[..d.Operations[..^1],last with {Config=Mutate(last.Config,o=>o["Parameters"]![CroPreventiveIntegrity.InventoryKey]="9")}]),g);
        check(code=="config-mismatch"&&Same(before,Files(Open(g)))&&journal==HistorySha(Open(g)),"Composition: a late config mismatch writes nothing ["+(code??"ran")+": "+message+"]");
        // Conflict: the same Mega Ability Sync twice; the second is checked on the state the first left, and the whole profile is aborted.
        var twice=With(full,ops[3] with {After=[]},ops[3] with {Id=Guid.NewGuid().ToString("D"),After=[ops[3].Id]});
        (code,message)=await Try(twice,g);
        check(code is "precondition-failed" or "config-mismatch"&&Same(before,Files(Open(g)))&&journal==HistorySha(Open(g)),"Composition: a conflicting second unit aborts the whole application ["+(code??"ran")+": "+message+"]");
    }
}
