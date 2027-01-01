using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

// Executors of the complex native add-ons of Profile V2 (P1.4-D4-C). Contract in docs/contracts/PROFILE_V2.md, «Complementos nativos».
// Same infrastructure as D4-A and D4-B (ProfileNativeExecutor.Diverted, Unchanged, Evidence): each installer runs on the stage left by the earlier
// units, with what the history recorded; its save is diverted to the stage, its capture must say what the operation says, and every byte it
// changes must be declared as a condition. No payload, offset, signature or algorithm is added here; the installers keep all their checks.

internal static class Profile3dsAddons
{
    internal static readonly string[] Types=["patch.player-level-caps","patch.nature-mints","patch.nature-mints-icons","patch.persistent-items",
        "patch.alpha-system","patch.mega-ability-sync","patch.code-tweaks"];
    internal static ProfileOperationExecutor[] All()=>[new ProfilePlayerLevelCapsExecutor(),new ProfileNatureMintsExecutor(),new ProfileNatureMintIconsExecutor(),
        new ProfilePersistentItemsExecutor(),new ProfileAlphaSystemExecutor(),new ProfileMegaAbilitySyncExecutor(),new ProfileCodeTweaksExecutor()];
}

/// <summary>
/// Internal test seam of P1.4-D4-C: the synthetic catalogs of the CI fixtures (Alpha System and Mega Ability Sync profiles, the identity of a synthetic
/// USUM executable, the mint icon sources and their local folder). Scoped to the current flow and set only by the test runner: a profile can name none
/// of them, and outside a scope the executors use exactly the application's own catalogs and its own icon folder.
/// </summary>
internal static class ProfileAddonSeam
{
    internal sealed record Catalogs(IReadOnlyList<MultitypeUnlockProfile>? Alpha=null,MegaAbilitySyncProfile? MegaSync=null,
        Func<byte[],UsumNatureMintProfile>? Mints=null,IReadOnlyList<UsumMintIconSource>? IconSources=null,string? IconCache=null);
    private static readonly AsyncLocal<Catalogs?> Slot=new();
    internal static Catalogs? Current=>Slot.Value;
    internal static IDisposable Use(Catalogs catalogs){var previous=Slot.Value;Slot.Value=catalogs;return new Scope(previous);}
    private sealed class Scope(Catalogs? previous):IDisposable{public void Dispose()=>Slot.Value=previous;}
}

/// <summary>What the add-on executors share: the CRO mode their installers record, and a proposal whose files may come back unchanged.</summary>
internal abstract class ProfileAddonExecutor:ProfileGameplayExecutor
{
    protected static readonly CultureInfo Invariant=CultureInfo.InvariantCulture;
    protected static string? Marker(JsonNode? node)=>node is JsonValue v&&v.TryGetValue(out string? s)?s:null;
    protected static bool Hex(string text,int length)=>text.Length==length&&text.All(ch=>ch is >='0' and <='9' or >='A' and <='F');
    /// <summary>
    /// The HOTFIX-03 parameters of an installer that keeps a CRO and its static.crr entry up to date: the mode it ran with and, when it updated
    /// the integrity, what it did and over how many CROs. They are results of the run: the run must give them again (ProfileEquivalence).
    /// </summary>
    protected static void CroParameters(ProfileConfigCheck p)=>p
        .Value(CroPreventiveIntegrity.Key,n=>IsText(n,t=>t is CroPreventiveIntegrity.Legacy or CroPreventiveIntegrity.Preventive),"debe ser «legacy» o «preventive»",optional:true)
        .Value(CroPreventiveIntegrity.UpdateKey,n=>IsText(n,t=>t.Length>0),"debe describir la actualización registrada",optional:true)
        .Value(CroPreventiveIntegrity.InventoryKey,n=>IsText(n,t=>int.TryParse(t,NumberStyles.None,Invariant,out int c)&&c is >=1 and <=4096&&c.ToString(Invariant)==t),
            "debe ser el número de CRO, como texto",optional:true);
    /// <summary>
    /// The CRO modes an operation states: the declared one (<c>cro</c>, only where the registry admits it) and the markers in the members where
    /// its installer records them (<see cref="ProfileEquivalence.NestedMarkers"/>). They must agree (<see cref="CroConflict"/>).
    /// </summary>
    private static IEnumerable<string> Modes(ProfileV2Operation op)
    {
        if(op.Cro?.Mode is {} declared)yield return declared;
        if(ProfileEquivalence.NestedMarkers.TryGetValue(op.Type,out var members))
            foreach(string member in members)if(op.Config[member] is JsonObject inner&&Marker(inner[CroPreventiveIntegrity.Key]) is {} marker)yield return marker;
    }
    /// <summary>The recorded mode: the declared one or a marker; none means recorded before HOTFIX-03, which replays as legacy (INTEG-CRO-04).</summary>
    protected static CroIntegrityMode RecordedMode(ProfileV2Operation op)=>
        Modes(op).FirstOrDefault()==CroPreventiveIntegrity.Preventive?CroIntegrityMode.Preventive:CroIntegrityMode.Legacy;
    protected static string? CroConflict(ProfileV2Operation op)=>Modes(op).Distinct(StringComparer.Ordinal).ToArray() is {Length:>1} modes?
        "La operación declara modos CRO contradictorios («"+string.Join("», «",modes)+"»): no se elige uno.":null;
    /// <summary>The parameters as the capture records them (HistoryRegistryCapture): every one but the action identifier.</summary>
    protected static JsonObject Recorded(IReadOnlyDictionary<string,string> parameters)
    {
        var values=new JsonObject();
        foreach(var pair in parameters.OrderBy(p=>p.Key,StringComparer.Ordinal))
            if(pair.Key is not ("ActionId" or "ManualOperation" or "Seed" or "SeedPolicy"))values[pair.Key]=pair.Value;
        return values;
    }
    protected static string? Ncch(GameProjectSession session)=>new[]{"ncchheader.bin","HeaderNCCH0.bin","HeaderNCCH.bin"}.Select(n=>Path.Combine(session.ProjectRoot,n)).FirstOrDefault(File.Exists);
    protected static string? Exheader(GameProjectSession session)=>new[]{"exheader.bin","DecryptedExHeader.bin"}.Select(n=>Path.Combine(session.ProjectRoot,n)).FirstOrDefault(File.Exists);
    protected static string[] Cros(GameProjectSession session)=>Directory.GetFiles(session.GameConfiguration.RomFS)
        .Where(p=>Path.GetExtension(p).Equals(".cro",StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase).ToArray();
    /// <summary>
    /// Runs an <see cref="EditorProposal"/> whose «nothing to do» answer may still list the files it compared, unchanged. Then those files and what
    /// it consulted (<paramref name="consulted"/>) are the evidence, read as the stage holds them, and <paramref name="effective"/> must be the state asked.
    /// </summary>
    protected ProfileUnitResult Proposal(ProfileUnitContext context,GameProjectSession staged,Func<EditorProposal> preview,Action<EditorProposal> apply,
        Func<IEnumerable<string?>> consulted,Func<EditorProposal,JsonObject> effective,string already)
    {
        var read=new List<(string Path,byte[] Fingerprint)>();EditorProposal? proposal=null;
        static bool Writes(EditorProposal p)=>p.Files.Any(f=>f.Changed);
        return Diverted(context,staged,()=>
        {
            proposal=preview();
            // What it read (R01), with changes or without: its dependencies, the files it compared and what it consulted, as the stage holds them.
            read.AddRange(InStage(context,proposal.Dependencies));
            read.AddRange(InStage(context,proposal.Files.Select(f=>(f.Path,f.Fingerprint))));
            read.AddRange(InStage(context,consulted().OfType<string>().Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase).Select(ReadNow)));
            if(!Writes(proposal))return false;
            apply(proposal);return true;
        },()=>proposal is {} p&&!Writes(p)?effective(p):null,already,read);
    }
}

/// <summary>
/// <c>patch.player-level-caps</c>. X/Y and OR/AS: <see cref="GameXYPlayerCapsService"/> installs, updates (<c>enabled</c>, the ten recorded caps) or removes
/// (<c>removed</c>); its composition contract and its own rebuild of the CRO hashes and static.crr are the installer's, unchanged. Ultra Sun and
/// Ultra Moon: <see cref="GamePlayerLevelCapService"/> with the table the history recorded (<c>Settings.Table</c>, read by
/// <see cref="PlayerLevelCapRecipe"/>), never the defaults of today, under the recorded CRO mode; it records the table explicitly, whatever
/// DEFINITIVE_BATCH_REPLAY says (the legacy replay keeps its behaviour).
/// </summary>
internal sealed class ProfilePlayerLevelCapsExecutor:ProfileAddonExecutor
{
    internal const string Gen7="Instalar Player Level Caps";
    internal override IReadOnlyCollection<string> Types=>["patch.player-level-caps"];
    protected override IReadOnlyDictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>> Instructions=>new Dictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>>
    {
        [GameXYPlayerCapsService.ActionId]=ByBadges,[GameXYPlayerCapsService.OrasActionId]=ByBadges,
        [Gen7]=(c,o)=>c.Literal("State","applied")
            .Object("Parameters",p=>{p.Value("Scope",n=>IsText(n,t=>t==GamePlayerLevelCapService.ScopeOf("USUM")||t==GamePlayerLevelCapService.ScopeOf("SM")),"debe ser el alcance registrado").Text("Flags");CroParameters(p);})
            .Object("Settings",s=>s.Value("Table",n=>Table(n) is not null,"debe ser la tabla de puntos registrada")
                .Value(CroPreventiveIntegrity.Key,n=>IsText(n,t=>t==CroPreventiveIntegrity.Preventive),"solo puede ser «preventive»",optional:true)),
    };
    private static void ByBadges(ProfileConfigCheck c,ProfileV2Operation o)
    {
            bool removed=Marker(o.Config["State"])=="removed";
            c.Value("State",n=>IsText(n,t=>t is "enabled" or "removed"),"debe ser «enabled» (instalar o actualizar) o «removed» (retirar)").Object("Parameters",p=>
            {
                p.Literal("Enable",removed?"0":"1");
                if(removed)p.Literal("Caps","");
                else p.Value("Caps",n=>IsText(n,t=>XYCaps(t) is not null),"debe ser la tabla de diez caps registrada");
            });
    }
    private static bool IsXY(ProfileV2Operation op)=>GameXYPlayerCapsService.IsAction(Instruction(op));
    /// <summary>The ten caps exactly as the installer wrote them («12,25,…»), or null.</summary>
    internal static int[]? XYCaps(string text)
    {
        string[] parts=text.Split(',');
        var caps=parts.Select(t=>int.TryParse(t,NumberStyles.None,Invariant,out int v)&&v.ToString(Invariant)==t?v:-1).ToArray();
        if(caps.Length!=GameXYPlayerCapsService.Milestones.Length||caps.Any(v=>v<0))return null;
        try{Gen6XYPlayerCapsPatch.ValidateCaps(caps);return caps;}
        catch(Exception e)when(e is InvalidDataException or ArgumentException){return null;}
    }
    private static LevelCapTable? Table(JsonNode? node)
    {
        try{return node is JsonObject?PlayerLevelCapRecipe.Read(new JsonObject{["Table"]=node.DeepClone()}):null;}
        catch(InvalidDataException){return null;}
    }
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)
    {
        var config=session.GameConfiguration;
        if(IsXY(op))
        {
            if(!GameXYPlayerCapsService.Supports(session))return [];
            if(config.ORAS)return [GamePlayerLevelCapService.Find(config.ExeFS,"code.bin",false),..new[]{Exheader(session),Ncch(session)}.OfType<string>(),..Cros(session),Crr(session)];
            try{return [Gen6MintRuntimeDependencies.CodePath(session),..new[]{Exheader(session),Ncch(session)}.OfType<string>(),..Cros(session),Crr(session)];}
            catch(InvalidDataException){return [];}
        }
        return [GamePlayerLevelCapService.Find(config.RomFS,"Battle.cro",true),GamePlayerLevelCapService.Find(config.ExeFS,"code.bin",false),Crr(session)];
    }
    protected override string? Native(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        if(IsXY(op))
        {
            if(!GameXYPlayerCapsService.Supports(session)||Instruction(op)!=GameXYPlayerCapsService.ActionOf(session))return "La instrucción de Player Level Caps se registró en otro juego.";
            // The installer reports no CRO mode: it always rebuilds the CRO hashes and static.crr itself.
            if(op.Cro is not null)return "Player Level Caps no admite un modo CRO/CRR: su instalador reconstruye siempre la integridad.";
            // Its composition contract (title, ExHeader, code, CROs, CRR, the Rare Candy record): what the installer would refuse is refused now.
            _=new GameXYPlayerCapsService(session).Inspect();return null;
        }
        if(!GamePlayerLevelCapService.Supports(session))return "Player Level Caps de Gen7 solo admite Sol, Luna, Ultra Sol y Ultra Luna.";
        if(Str(Parameters(op)["Scope"])!=GamePlayerLevelCapService.ScopeOf(new GamePlayerLevelCapService(session).Family))return "La tabla de Player Level Caps se registró en otro juego.";
        return CroConflict(op);
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;
        return IsXY(op)?RunXY(context,staged):RunGen7(context,staged);
    }
    private ProfileUnitResult RunXY(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;bool removed=Str(op.Config["State"])=="removed";
        int[]? caps=removed?null:XYCaps(Str(Parameters(op)["Caps"]));
        var service=new GameXYPlayerCapsService(staged);
        var read=new List<(string Path,byte[] Fingerprint)>();GameXYPlayerCapsService.Proposal? proposal=null;
        return Diverted(context,staged,()=>
        {
            proposal=service.Preview(caps);
            // Every file its composition contract read (title, ExHeader, code, CROs, CRR, items, texts), with the fingerprints it read.
            read.AddRange(InStage(context,proposal.Dependencies));
            if(proposal.Files.Count==0)return false;
            service.Apply(proposal);return true;
        },()=>proposal is {Files.Count:0}?Envelope(op,staged,removed?"removed":"enabled",new JsonObject{["Caps"]=caps is null?"":string.Join(",",caps),["Enable"]=removed?"0":"1"}):null,
        removed?"Player Level Caps ya estaba retirado: no se escribe nada.":"Player Level Caps ya tenía esa tabla: no se escribe nada.",read);
    }
    private ProfileUnitResult RunGen7(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;
        var table=PlayerLevelCapRecipe.Read(Settings(op));
        var mode=RecordedMode(op);
        using var scope=CroPreventiveIntegrity.Use(mode);
        var service=new GamePlayerLevelCapService(staged);
        var read=new List<(string Path,byte[] Fingerprint)>();LevelCapInstallPreview? proposal=null;
        return Diverted(context,staged,()=>
        {
            proposal=service.Preview(table);
            read.AddRange(InStage(context,proposal.Dependencies));
            if(proposal.Files.Any(f=>f.Changed))
            {
                // Recorded explicitly: the profile never depends on DEFINITIVE_BATCH_REPLAY (as Shiny Rate, D4-A R02).
                service.Apply(proposal,recordManual:true);return true;
            }
            read.AddRange(InStage(context,proposal.Files.Select(f=>(f.Path,f.Fingerprint))));
            return false;
        },()=>
        {
            if(proposal is not {} p||p.Files.Any(f=>f.Changed))return null;
            // What the installer would record for this table and mode (its parameters, and its table as the manual operation serializes it).
            var parameters=new Dictionary<string,string>{["Scope"]=GamePlayerLevelCapService.ScopeOf(service.Family),["Flags"]=string.Join(";",table.Entries.Select(e=>$"{e.Kind}/{e.FlagOffset:X4}/{e.FlagBit:X4}/Lv{e.Cap}"))};
            foreach(var (k,v) in p.Integrity)parameters[k]=v;
            var settings=JsonSerializer.SerializeToNode(new{Table=table})!.AsObject();
            if(mode==CroIntegrityMode.Preventive)settings[CroPreventiveIntegrity.Key]=CroPreventiveIntegrity.Preventive;
            return Envelope(op,staged,"applied",Recorded(parameters),settings);
        },"Player Level Caps ya tenía esa tabla: no se escribe nada.",read);
    }
}

/// <summary>
/// <c>patch.nature-mints</c>. Ultra Sun and Ultra Moon: «Mentas Gen7» with <see cref="UsumNatureMintService"/> (RealNature semantics: the mint changes
/// the real nature), its title identity, its trial install and its own checks; installed only. X and Y: <see cref="Gen6NatureMintService"/>, accepted
/// in game by the owner (2026-11-30), with its composition contract; its records keep the identifiers it had as a candidate. The icons are <c>patch.nature-mints-icons</c>, not this type.
/// </summary>
internal sealed class ProfileNatureMintsExecutor:ProfileAddonExecutor
{
    internal const string Usum="usum.nature-mints.install";
    internal override IReadOnlyCollection<string> Types=>["patch.nature-mints"];
    protected override IReadOnlyDictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>> Instructions=>new Dictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>>
    {
        [Usum]=(c,o)=>c.Literal("State","applied").Object("Parameters",p=>p.Text("Profile").Literal("Semantics","RealNature").Literal("Phase","1")),
        [Gen6NatureMintService.ActionId]=(c,o)=>c.Literal("State","applied").Object("Parameters",p=>(ProfilePortable.Declared(o)?p:p.Text("Profile")).Literal("ProductionEnabled","false").Literal("Semantics","RealNature")),
        [Gen6NatureMintService.OrasActionId]=(c,o)=>c.Literal("State","applied").Object("Parameters",p=>(ProfilePortable.Declared(o)?p:p.Text("Profile")).Literal("Semantics","RealNature")),
    };
    internal static Func<byte[],UsumNatureMintProfile>? Identity=>ProfileAddonSeam.Current?.Mints;
    /// <summary>What the installer writes: the item table, the pockets, the ten text banks, Bag.cro and static.crr.</summary>
    internal static IEnumerable<string> Written(GameProjectSession session)
    {
        var config=session.GameConfiguration;
        var text=config.GetGARCReference("gametext");
        if(session.Generation==6)return [Path.Combine(config.RomFS,config.GetGARCFileName("item")),..Enumerable.Range(0,8).Select(l=>Path.Combine(config.RomFS,text.GetRelativeGARC(l).Reference)),..Cros(session),Crr(session)];
        if(session.Generation!=7)return [];
        return [Path.Combine(config.RomFS,config.GetGARCFileName("item")),Path.Combine(config.RomFS,Gen7MintForm.Of(config.SM).PocketPath),
            ..Enumerable.Range(0,10).Select(l=>Path.Combine(config.RomFS,text.GetRelativeGARC(l).Reference)),Path.Combine(config.RomFS,"Bag.cro"),Crr(session)];
    }
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>(Instruction(op)==Usum)==(session.Generation==7)?Written(session):[];
    protected override string? Native(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        if(Instruction(op)!=Usum)
        {
            if(!Matches(op,session))return "Estas mentas se guardaron para otro juego.";
            var state=new Gen6NatureMintService(session,true).Inspect();
            return state.State is Gen6MintNativeState.Original or Gen6MintNativeState.Installed?null:"Las mentas no se pueden instalar: "+state.Report;
        }
        return session.Generation==7?null:"Las mentas Gen7 solo existen en Sol, Luna, Ultra Sol y Ultra Luna.";
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;
        if(Instruction(op)!=Usum)return RunXY(context,staged);
        var service=new UsumNatureMintService(staged,Identity);
        // Its own preflight on the stage: title, executable, ExHeader layout, Bag.cro, items, pockets, texts, CRO inventory and CRR; then a trial install.
        var preview=service.Inspect();
        bool installed=preview.State==UsumMintState.Installed;
        if(!installed&&(preview.State!=UsumMintState.NotInstalled||preview.Proposal is null))
            throw new ProfileRunException("executor-incompatible","Las mentas Gen7 no se pueden instalar sobre el estado que dejan las operaciones anteriores: "+preview.Report+" No se ha escrito nada.");
        string code=Directory.GetFiles(staged.GameConfiguration.ExeFS).Single(p=>Path.GetFileName(p) is "code.bin" or ".code.bin");
        var read=new List<(string Path,byte[] Fingerprint)>();
        return Diverted(context,staged,()=>
        {
            if(installed)
            {
                read.AddRange(InStage(context,Written(staged).Concat(Cros(staged)).Append(code).Append(Ncch(staged)).Append(Exheader(staged)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists).Select(ReadNow)));
                return false;
            }
            read.AddRange(InStage(context,preview.Proposal!.Dependencies));
            service.Apply(preview);return true;
        },()=>installed?Envelope(op,staged,"applied",new JsonObject{["Phase"]="1",["Profile"]=UsumNatureMintService.ProfileOf(staged,Identity).Id,["Semantics"]="RealNature"}):null,
        "Las mentas Gen7 ya estaban instaladas: no se escribe nada.",read);
    }
    /// <summary>X/Y and Omega Ruby/Alpha Sapphire have their own instruction: the native code is not the same.</summary>
    internal static bool Matches(ProfileV2Operation op,GameProjectSession session)=>session.GameConfiguration.ORAS?Instruction(op) is Gen6NatureMintService.OrasActionId or Gen6MintIconService.OrasActionId
        :session.GameConfiguration.XY&&Instruction(op) is Gen6NatureMintService.ActionId or Gen6MintIconService.ActionId;
    private ProfileUnitResult RunXY(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;var service=new Gen6NatureMintService(staged,true);
        var preview=service.Inspect();bool installed=preview.State==Gen6MintNativeState.Installed;
        if(preview.State is not (Gen6MintNativeState.Original or Gen6MintNativeState.Installed)||!installed&&preview.Proposal is null)
            throw new ProfileRunException("executor-incompatible","Las mentas no se pueden instalar sobre el estado que dejan las operaciones anteriores: "+preview.Report+" No se ha escrito nada.");
        var read=new List<(string Path,byte[] Fingerprint)>();
        return Diverted(context,staged,()=>
        {
            if(preview.Proposal is not {} proposal)
            {
                read.AddRange(InStage(context,Written(staged).Append(Gen6MintRuntimeDependencies.CodePath(staged)).Append(Ncch(staged)).Append(Exheader(staged)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists).Select(ReadNow)));
                return false;
            }
            read.AddRange(InStage(context,proposal.Dependencies));
            service.Apply(preview);return true;
        },()=>installed?Envelope(op,staged,"applied",staged.GameConfiguration.ORAS?new JsonObject{["Profile"]=OrasNatureMints.Profile(Gen6MintRuntimeDependencies.Title(staged)).Id,["Semantics"]="RealNature"}:new JsonObject{["Profile"]="XY-"+Gen6MintRuntimeDependencies.Title(staged).ToString("X16",Invariant)+"-experiment-v1",["ProductionEnabled"]="false",["Semantics"]="RealNature"}):null,
        "Las mentas ya estaban instaladas: no se escribe nada.",read);
    }
}

/// <summary>
/// <c>patch.nature-mints-icons</c>. Ultra Sun and Ultra Moon: «Iconos de mentas Gen7» with <see cref="UsumMintIconService"/>, which needs the mints
/// installed (that is checked on the stage, so an earlier operation of the same profile may install them). The 21 images come only from the local
/// folder of the application (<see cref="UsumMintIconDownload.LoadLocal"/>), pinned by source commit and SHA-256 of each PNG and of its conversion:
/// a profile never downloads them, never names a path and never carries an image. Missing or different images are refused with their name. X and Y:
/// <see cref="Gen6MintIconService"/>, with the same local images converted to its format.
/// </summary>
internal sealed class ProfileNatureMintIconsExecutor:ProfileAddonExecutor
{
    internal const string Usum="usum.nature-mints.icons.install",UsumConversion="RGB5A1-32-area-v1",XYConversion="XY-BCLIM-30-PaletteRGB5A1-HighNibble-v2";
    internal const string Missing="Faltan las 21 imágenes de los iconos de mentas en este equipo. Descárgalas con «Descargar iconos de mentas» o desmarca este paso: las mentas funcionan igual sin iconos propios. ";
    internal override IReadOnlyCollection<string> Types=>["patch.nature-mints-icons"];
    protected override IReadOnlyDictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>> Instructions=>new Dictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>>
    {
        [Usum]=(c,o)=>c.Literal("State","applied").Object("Parameters",Texts(("Phase","1.1"),("Source","PokeAPI/sprites"),("SourceCommit",UsumMintIconSources.Commit),("Conversion",UsumConversion))),
        [Gen6MintIconService.ActionId]=(c,o)=>c.Literal("State","applied").Object("Parameters",Texts(("Source","PokeAPI/sprites"),("SourceCommit",UsumMintIconSources.Commit),("Conversion",XYConversion))),
        [Gen6MintIconService.OrasActionId]=(c,o)=>c.Literal("State","applied").Object("Parameters",Texts(("Source","PokeAPI/sprites"),("SourceCommit",UsumMintIconSources.Commit),("Conversion",XYConversion))),
    };
    private static IReadOnlyList<UsumMintIconSource> Sources=>ProfileAddonSeam.Current?.IconSources??UsumMintIconSources.All;
    private static string Cache=>ProfileAddonSeam.Current?.IconCache??UsumMintIconDownload.DefaultCache;
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)
    {
        var config=session.GameConfiguration;
        if(Instruction(op)!=Usum)return config.Generation==6?[Gen6MintRuntimeDependencies.CodePath(session),Path.Combine(config.RomFS,Gen6MintIconService.Of(session).Archive)]:[];
        if(session.Generation!=7)return [];
        return [..Directory.GetFiles(config.ExeFS).Where(p=>Path.GetFileName(p) is "code.bin" or ".code.bin"),Path.Combine(config.RomFS,UsumMintIconLayout.ArchivePath)];
    }
    protected override string? Native(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        if(Instruction(op)!=Usum)
        {
            if(!ProfileNatureMintsExecutor.Matches(op,session))return "Estos iconos de mentas se guardaron para otro juego.";
            return Available(Gen6MintIconService.DefaultSources)?null:Missing.TrimEnd();
        }
        if(session.Generation!=7)return "Los iconos de mentas Gen7 solo existen en Sol, Luna, Ultra Sol y Ultra Luna.";
        try{_=UsumMintIconDownload.LoadLocal(Cache,Sources);return null;}
        catch(Exception e)when(e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {return "Los iconos de mentas no tienen sus 21 imágenes locales acreditadas: "+e.Message;}
    }
    /// <summary>Whether the 21 pinned images are in the local folder of the application.</summary>
    internal static bool Available(IReadOnlyList<UsumMintIconSource> sources)
    {
        try{_=UsumMintIconDownload.LoadLocal(Cache,sources);return true;}
        catch(Exception e)when(e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException){return false;}
    }
    private ProfileUnitResult RunXY(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;var service=new Gen6MintIconService(staged);var state=service.Inspect();
        bool installed=state.State==Gen6MintNativeState.Installed;
        if(!installed&&state.State!=Gen6MintNativeState.Original)
            throw new ProfileRunException("executor-incompatible","Los iconos de mentas no se pueden instalar sobre el estado que dejan las operaciones anteriores: "+state.Report+" No se ha escrito nada.");
        IReadOnlyList<byte[]> textures=[];
        if(!installed)
            try{textures=UsumMintIconDownload.LoadLocal(Cache,Gen6MintIconService.DefaultSources);}
            catch(Exception e)when(e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {throw new ProfileRunException("executor-incompatible",Missing+"No se ha escrito nada.",e);}
        var read=new List<(string Path,byte[] Fingerprint)>();
        return Diverted(context,staged,()=>
        {
            if(installed){read.AddRange(InStage(context,ProfileNatureMintsExecutor.Written(staged).Concat(Files(op,staged)).Append(Ncch(staged)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists).Select(ReadNow)));return false;}
            var preview=service.Prepare(textures);
            read.AddRange(InStage(context,preview.Proposal!.Dependencies));
            service.Apply(preview);return true;
        },()=>installed?Envelope(op,staged,"applied",new JsonObject{["Source"]="PokeAPI/sprites",["SourceCommit"]=UsumMintIconSources.Commit,["Conversion"]=XYConversion}):null,
        "Los iconos de mentas ya estaban instalados: no se escribe nada.",read);
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;
        if(Instruction(op)!=Usum)return RunXY(context,staged);
        var service=new UsumMintIconService(staged,ProfileNatureMintsExecutor.Identity,ProfileAddonSeam.Current?.IconSources);
        // On the stage: the mints must be installed (an earlier operation of the profile may have installed them) and the icons original or installed.
        var state=service.Inspect();
        bool installed=state.State==UsumMintState.Installed;
        if(!installed&&state.State!=UsumMintState.NotInstalled)
            throw new ProfileRunException("executor-incompatible","Los iconos de mentas no se pueden instalar sobre el estado que dejan las operaciones anteriores: "+state.Report+" No se ha escrito nada.");
        IReadOnlyList<byte[]> textures=[];
        if(!installed)
            try{textures=UsumMintIconDownload.LoadLocal(Cache,Sources);}
            catch(Exception e)when(e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {throw new ProfileRunException("executor-incompatible","Los iconos de mentas no tienen sus 21 imágenes locales acreditadas: "+e.Message+" No se ha escrito nada.",e);}
        var read=new List<(string Path,byte[] Fingerprint)>();
        return Diverted(context,staged,()=>
        {
            // What the service read (R01), with the fingerprints it read them with: the icon resources and what the mints inspection read
            // (ExHeader, the CRO inventory), when confirming as when installing. Never conditions.
            if(installed){read.AddRange(InStage(context,service.Consulted));return false;}
            var preview=service.Prepare(textures);
            read.AddRange(InStage(context,service.Consulted));
            service.Apply(preview);return true;
        },()=>installed?Envelope(op,staged,"applied",new JsonObject{["Conversion"]=UsumConversion,["Phase"]="1.1",["Source"]="PokeAPI/sprites",["SourceCommit"]=UsumMintIconSources.Commit}):null,
        "Los iconos de mentas ya estaban instalados: no se escribe nada.",read);
    }
}

/// <summary>
/// <c>patch.persistent-items</c>. X/Y: <see cref="GameGen6PersistentItemsService"/> (the production, composed installer), installed or removed; its
/// title (<c>TitleId</c>) and its <c>SourceSHA256</c>/<c>ResultSHA256</c> are computed by the run on the stage, and must be the recorded ones (they
/// are never copied from the operation). Its own rebuild of the CRO hashes and static.crr is the installer's. The other 3DS games:
/// <see cref="GamePersistentItemsService"/>, install only, under the recorded CRO mode.
/// </summary>
internal sealed class ProfilePersistentItemsExecutor:ProfileAddonExecutor
{
    internal const string Usum="Habilitar Persistent Items";
    internal override IReadOnlyCollection<string> Types=>["patch.persistent-items"];
    protected override IReadOnlyDictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>> Instructions=>new Dictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>>
    {
        [GameGen6PersistentItemsService.ActionId]=(c,o)=>
        {
            string? state=Marker(o.Config["State"]);
            c.Value("State",n=>IsText(n,t=>t is "enabled" or "disabled"),"debe ser «enabled» (instalar) o «disabled» (retirar)").Object("Parameters",p=>_=ProfilePortable.Declared(o)?
                p.Literal("Enable",state=="disabled"?"0":"1"):p.Literal("Enable",state=="disabled"?"0":"1")
                .Value("TitleId",n=>IsText(n,t=>t is "0004000000055D00" or "0004000000055E00"),"debe ser el Title ID de Pokémon X o Pokémon Y")
                .Value("SourceSHA256",n=>IsText(n,t=>Hex(t,64)),"debe ser un SHA-256 en hexadecimal en mayúsculas")
                .Value("ResultSHA256",n=>IsText(n,t=>Hex(t,64)),"debe ser un SHA-256 en hexadecimal en mayúsculas"));
        },
        [Usum]=(c,o)=>c.Literal("State","applied").Object("Parameters",p=>{p.Value("Game",n=>IsText(n,GamePersistentItemsService.Families.Contains),"debe ser «SM», «ORAS» o «USUM»");CroParameters(p);}),
    };
    private static bool IsXY(ProfileV2Operation op)=>Instruction(op)==GameGen6PersistentItemsService.ActionId;
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)
    {
        var config=session.GameConfiguration;
        if(IsXY(op))return config.XY?[..Cros(session),Crr(session)]:[];
        return GamePersistentItemsService.Supports(session)?[GamePlayerLevelCapService.Find(config.RomFS,GamePersistentItemsService.CroOf(config),true),Crr(session)]:[];
    }
    protected override string? Native(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        var config=session.GameConfiguration;
        if(IsXY(op))
        {
            if(!config.XY)return "La instrucción de Persistent Items X/Y no corresponde a este juego.";
            ulong title=Gen6MintRuntimeDependencies.Title(session);
            if(!ProfilePortable.Declared(op)&&title.ToString("X16",Invariant)!=Str(Parameters(op)["TitleId"]))
                return "Persistent Items se registró en "+GameXYPlayerCapsService.TitleName(ulong.Parse(Str(Parameters(op)["TitleId"]),NumberStyles.HexNumber,Invariant))+" y el proyecto es "+GameXYPlayerCapsService.TitleName(title)+".";
            var inspection=GameGen6PersistentItemsService.Inspect(session);
            return inspection.Allowed?null:inspection.Reason;
        }
        if(!GamePersistentItemsService.Supports(session))return "La instrucción de Persistent Items no corresponde a este juego.";
        _=new GamePersistentItemsService(session);return null;
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;
        if(IsXY(op))
        {
            var service=new GameGen6PersistentItemsService(staged);
            return Proposal(context,staged,()=>service.Preview(Options(op),[1]),service.Apply,()=>[],p=>Envelope(op,staged,Str(op.Config["State"]),Recorded(p.Parameters)),
                Enabled(op)?"Persistent Items X/Y ya estaba instalado: no se escribe nada.":"Persistent Items X/Y ya estaba retirado: no se escribe nada.");
        }
        using var scope=CroPreventiveIntegrity.Use(RecordedMode(op));
        var usum=new GamePersistentItemsService(staged);
        return Proposal(context,staged,()=>usum.Preview(new Dictionary<string,int>{["Enable"]=1},[1]),usum.Apply,()=>[],p=>Instructed(Envelope(op,staged,"applied",Recorded(p.Parameters)),p.Action),
            "Persistent Items ya estaba habilitado: no se escribe nada.");
    }
    internal static JsonObject Instructed(JsonObject config,string action){config["Instruction"]=action;return config;}
}

/// <summary>
/// <c>patch.code-tweaks</c>: the rule changes of <see cref="GameCodeTweaksService"/> that the history recorded, on or off, over whatever the stage has;
/// the ones it does not name stay as they are. Under the recorded CRO mode when it changes the battle module.
/// </summary>
internal sealed class ProfileCodeTweaksExecutor:ProfileAddonExecutor
{
    internal override IReadOnlyCollection<string> Types=>["patch.code-tweaks"];
    protected override IReadOnlyDictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>> Instructions=>new Dictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>>
    {
        [GameCodeTweaksService.ActionId]=(c,o)=>c.Literal("State","applied").Object("Parameters",p=>
        {
            foreach(string key in GameCodeTweaksService.Keys)
                if(key==CodeTweaks3ds.Exp)p.Value(key,n=>IsText(n,t=>int.TryParse(t,NumberStyles.None,Invariant,out int v)&&v is >=CodeTweaks3ds.LeastExperience and <=600&&v.ToString(Invariant)==t),"debe ser un porcentaje entre 10 y 600, como texto",optional:true);
                else if(key==GameSecretTexts.Trades)p.Value(key,n=>IsText(n,t=>t=="1"),"debe ser «1»: los diálogos recuperan el nombre al deshacer la operación",optional:true);
                else p.Value(key,n=>IsText(n,t=>t is "0" or "1"),"debe ser «1» (activar) o «0» (retirar)",optional:true);
            p.Value(GameCodeTweaksService.UnlimitedKey,n=>IsText(n,t=>{try{return Gen6SinglePurchase.Text(Gen6SinglePurchase.Parse(t))==t;}catch(InvalidDataException){return false;}}),"debe ser una lista de números de objeto en orden, como «50,79»",optional:true);
            CroParameters(p);
        }),
    };
    private static string? Unlimited(ProfileV2Operation op)=>Parameters(op)[GameCodeTweaksService.UnlimitedKey] is {} list?Str(list):null;
    private static Dictionary<string,int> Wanted(ProfileV2Operation op)=>GameCodeTweaksService.Keys.Where(k=>Parameters(op)[k] is not null).ToDictionary(k=>k,k=>int.Parse(Str(Parameters(op)[k]),NumberStyles.None,Invariant),StringComparer.Ordinal);
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>[GameCodeTweaksService.CodePath(session),GameCodeTweaksService.BattlePath(session),Crr(session),
        ..Parameters(op)[GameCodeTweaksService.Center] is null?Array.Empty<string>():[GameCodeTweaksService.ScriptsPath(session)],
        ..Wanted(op).Keys.Any(GameSecretTexts.IsText)?GameSecretTexts.Paths(session,GameCodeTweaksService.FamilyOf(session)!):[]];
    protected override string? Native(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        if(!GameCodeTweaksService.Supports(session))return "Este juego no tiene estas mecánicas de código.";
        var wanted=Wanted(op);
        if(!GameCodeTweaksService.SupportsSinglePurchase(session)&&(wanted.ContainsKey(CodeTweaks3ds.Single)||Unlimited(op) is not null))return "En este juego la compra única está en las tiendas, no en las mecánicas de código.";
        if(!GameCodeTweaksService.SupportsObedience(session)&&wanted.ContainsKey(CodeTweaks3ds.Obey))return "En este juego la obediencia está en «Obediencia y formas Mega», no en las mecánicas de código.";
        if(wanted.Count==0&&Unlimited(op) is null)return "La operación no dice qué mecánica cambia.";
        var service=new GameCodeTweaksService(session);
        if(wanted.TryGetValue(CodeTweaks3ds.Exp,out int percent)&&percent>service.MostExperience)return $"En este juego la experiencia llega hasta el {service.MostExperience} %.";
        var blocked=service.State(wanted.Keys.Any(GameSecretTexts.IsText)).Blocked;
        return wanted.Where(w=>blocked.ContainsKey(w.Key)).Select(w=>blocked[w.Key]).FirstOrDefault();
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;using var scope=CroPreventiveIntegrity.Use(RecordedMode(op));var service=new GameCodeTweaksService(staged);var wanted=Wanted(op);
        return Proposal(context,staged,()=>service.Change(wanted,Unlimited(op)),service.Apply,()=>[],p=>Envelope(op,staged,"applied",(JsonObject)Parameters(op).DeepClone()),"Las mecánicas de código ya estaban así: no se escribe nada.");
    }
}

/// <summary>
/// <c>patch.alpha-system</c>: «Sistema Alfa en otras especies» in USUM (<c>usum.rks-unlock</c>) with <see cref="GameRksUnlockService"/> and its accredited
/// profiles, installed or removed; it writes only code.bin and assigns the ability to no Pokémon. Not Multitype (<c>patch.multitype</c>).
/// </summary>
internal sealed class ProfileAlphaSystemExecutor:ProfileAddonExecutor
{
    internal const string ActionId="usum.rks-unlock";
    internal override IReadOnlyCollection<string> Types=>["patch.alpha-system"];
    protected override IReadOnlyDictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>> Instructions=>new Dictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>>
    {
        [ActionId]=Toggle(),
    };
    private static GameRksUnlockService Service(GameProjectSession session)=>new(session,ProfileAddonSeam.Current?.Alpha);
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>CodeFiles(session);
    protected override string? Native(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        if(!session.GameConfiguration.USUM)return "Sistema Alfa en otras especies solo existe en Ultra Sol y Ultra Luna.";
        _=Service(session);return null;
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;var service=Service(staged);
        return Proposal(context,staged,()=>service.Preview(Options(op),[1]),service.Apply,()=>[..CodeFiles(staged),Ncch(staged)],_=>Envelope(op,staged,Str(op.Config["State"]),Toggled(op)),
            Enabled(op)?"Sistema Alfa ya estaba permitido en otras especies: no se escribe nada.":"Sistema Alfa ya era solo de Silvally: no se escribe nada.");
    }
}

/// <summary>
/// <c>patch.mega-ability-sync</c>: Mega Ability Sync in USUM with <see cref="GameMegaAbilitySyncService"/> (install, update of the earlier routine,
/// removal), under the recorded CRO mode and its protocol. It writes Battle.cro (and its static.crr entry when preventive) and reads static.crs and
/// code.bin. No repair is added. Not Mega Evolution from the start (<c>patch.mega-unlock</c>) nor an ability randomizer.
/// </summary>
internal sealed class ProfileMegaAbilitySyncExecutor:ProfileAddonExecutor
{
    internal const string Install="Instalar Mega Ability Sync",Update="Actualizar Mega Ability Sync",Remove="Retirar Mega Ability Sync";
    internal override IReadOnlyCollection<string> Types=>["patch.mega-ability-sync"];
    protected override IReadOnlyDictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>> Instructions=>new Dictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>>
    {
        [Install]=Shape(true),[Update]=Shape(true),[Remove]=Shape(false),
        [GameGen6MegaAbilitySyncService.ActionId]=(c,o)=>
        {
            string? state=Marker(o.Config["State"]);
            c.Value("State",n=>IsText(n,t=>t is "enabled" or "disabled"),"debe ser «enabled» (instalar) o «disabled» (retirar)")
                .Object("Parameters",p=>p.Literal("Enable",state=="disabled"?"0":"1").Literal("Protocol",Gen6MegaAbilitySyncPatch.Protocol));
        },
    };
    private static Action<ProfileConfigCheck,ProfileV2Operation> Shape(bool enable)=>(c,o)=>c.Literal("State",enable?"enabled":"disabled").Object("Parameters",p=>
    {
        p.Literal("Game","USUM").Literal("Protocol",MegaAbilitySyncPatch.ProtocolVersion.ToString(Invariant)).Literal("Enable",enable?"1":"0");CroParameters(p);
    });
    private static GameMegaAbilitySyncService Service(GameProjectSession session)=>new(session,ProfileAddonSeam.Current?.MegaSync??MegaAbilitySyncProfile.Usum);
    private static string Battle(GameProjectSession session)=>GamePlayerLevelCapService.Find(session.GameConfiguration.RomFS,"Battle.cro",true);
    private static bool IsXY(ProfileV2Operation op)=>Instruction(op)==GameGen6MegaAbilitySyncService.ActionId;
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>IsXY(op)?session.GameConfiguration.XY?[..Cros(session),Crr(session)]:[]:
        session.GameConfiguration.USUM?[Battle(session),Crr(session)]:[];
    protected override string? Native(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        if(IsXY(op))
        {
            if(!session.GameConfiguration.XY)return "La instrucción de Mega Ability Sync X/Y no corresponde a este juego.";
            var state=GameGen6MegaAbilitySyncService.InspectProject(session);return state.Available?null:state.Text;
        }
        if(!session.GameConfiguration.USUM)return "Mega Ability Sync solo existe en Ultra Sol y Ultra Luna.";
        _=Service(session);return null;
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;bool enable=Enabled(op);
        if(IsXY(op))
        {
            var xy=new GameGen6MegaAbilitySyncService(staged);
            return Proposal(context,staged,()=>xy.Preview(Options(op),[1]),xy.Apply,()=>[],p=>Envelope(op,staged,enable?"enabled":"disabled",Recorded(p.Parameters)),
                enable?"Mega Ability Sync X/Y ya estaba instalado: no se escribe nada.":"Mega Ability Sync X/Y ya estaba retirado: no se escribe nada.");
        }
        using var scope=CroPreventiveIntegrity.Use(RecordedMode(op));
        var service=Service(staged);var config=staged.GameConfiguration;
        return Proposal(context,staged,()=>service.Preview(Options(op),[1]),service.Apply,
            ()=>[Path.Combine(config.RomFS,"static.crs"),GamePlayerLevelCapService.Find(config.ExeFS,"code.bin",false)],
            p=>ProfilePersistentItemsExecutor.Instructed(Envelope(op,staged,enable?"enabled":"disabled",Recorded(p.Parameters)),p.Action),
            enable?"Mega Ability Sync ya estaba instalado: no se escribe nada.":"Mega Ability Sync ya estaba retirado: no se escribe nada.");
    }
}
