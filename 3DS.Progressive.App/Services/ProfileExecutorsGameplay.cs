using System.IO;
using System.Text.Json.Nodes;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

// Executors of the native gameplay patches of Profile V2 (P1.4-D4-B). Contract in docs/contracts/PROFILE_V2.md, «Parches nativos de jugabilidad».
// Same infrastructure as D4-A (ProfileNativeExecutor.Diverted, Unchanged, Evidence): each installer runs on the stage with what the history
// recorded, its save is diverted to the stage, its capture must say what the operation says, and every byte it changes must be declared as a
// condition. No patch engine, payload, offset or signature is added here; the installers keep all their checks.

internal static class Profile3dsGameplay
{
    internal static readonly string[] Types=["patch.catch-zones","patch.move-relearner","patch.mega-unlock","patch.trainer-classes","patch.rare-candy",
        "patch.disguise","patch.multitype"];
    internal static ProfileOperationExecutor[] All()=>[new ProfileCatchZonesExecutor(),new ProfileMoveRelearnerExecutor(),new ProfileMegaUnlockExecutor(),
        new ProfileTrainerClassesExecutor(),new ProfileRareCandyExecutor(),new ProfileDisguiseExecutor(),new ProfileMultitypeExecutor()];
}

/// <summary>
/// Internal test seam of P1.4-D4-B: the synthetic catalogs of the CI fixtures (a Catch Zones manifest, the Multitype profiles, a runner standing
/// for the original relearner engine). It is scoped to the current flow and set only by the test runner: a profile can name none of them, and
/// outside a scope the executors use exactly the application's own resources.
/// </summary>
internal static class ProfileGameplaySeam
{
    internal sealed record Catalogs(string? CatchZoneManifest=null,IReadOnlyList<MultitypeUnlockProfile>? Multitype=null,string? RelearnerRunner=null);
    private static readonly AsyncLocal<Catalogs?> Slot=new();
    internal static Catalogs? Current=>Slot.Value;
    internal static IDisposable Use(Catalogs catalogs){var previous=Slot.Value;Slot.Value=catalogs;return new Scope(previous);}
    private sealed class Scope(Catalogs? previous):IDisposable{public void Dispose()=>Slot.Value=previous;}
}

/// <summary>What the gameplay executors share: an installer toggled by «Enable» and the reads of a proposal that came back empty.</summary>
internal abstract class ProfileGameplayExecutor:ProfileNativeExecutor
{
    /// <summary>
    /// An installer with «Enable»: <c>enabled</c> installs (1), <c>disabled</c> removes (0); the state and the parameter must say the same.
    /// <paramref name="fixedParameters"/> are the other parameters it records, with their only value.
    /// </summary>
    protected static Action<ProfileConfigCheck,ProfileV2Operation> Toggle(params (string Key,string Value)[] fixedParameters)=>(c,o)=>
    {
        string? state=o.Config["State"] is JsonValue v&&v.TryGetValue(out string? s)?s:null;
        c.Value("State",n=>IsText(n,t=>t is "enabled" or "disabled"),"debe ser «enabled» (instalar) o «disabled» (retirar)")
            .Object("Parameters",p=>{Texts(fixedParameters)(p);p.Literal("Enable",state=="disabled"?"0":"1");});
    };
    protected static bool Enabled(ProfileV2Operation op)=>Str(op.Config["State"])=="enabled";
    /// <summary>The installer's options for <see cref="IProjectEditor.Preview"/>.</summary>
    protected static Dictionary<string,int> Options(ProfileV2Operation op)=>new(StringComparer.Ordinal){["Enable"]=Enabled(op)?1:0};
    protected static JsonObject Toggled(ProfileV2Operation op,params (string Key,string Value)[] parameters)
    {
        var values=new JsonObject{["Enable"]=Enabled(op)?"1":"0"};
        foreach(var (key,value) in parameters)values[key]=value;
        return values;
    }
    /// <summary>Only the reads inside the stage are reads of the project: a resource of the application is checked on its own.</summary>
    protected static IEnumerable<(string Path,byte[] Fingerprint)> InStage(ProfileUnitContext context,IEnumerable<(string Path,byte[] Fingerprint)> reads)
    {
        string root=Path.GetFullPath(context.Stage.Root).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        return reads.Where(r=>Path.GetFullPath(r.Path).StartsWith(root,StringComparison.OrdinalIgnoreCase));
    }
    /// <summary>
    /// Runs an <see cref="IProjectEditor"/> installer: its preview and its own apply. A proposal without files means the installer found the state
    /// asked; then what it consulted (<paramref name="consulted"/>) is the evidence, read as the stage holds it, and nothing else is accepted.
    /// </summary>
    protected ProfileUnitResult Installer(ProfileUnitContext context,GameProjectSession staged,IProjectEditor service,IReadOnlyDictionary<string,int> options,
        Func<IReadOnlyList<string>> consulted,Func<EditorProposal,JsonObject> effective,string already)
    {
        var read=new List<(string Path,byte[] Fingerprint)>();EditorProposal? proposal=null;
        return Diverted(context,staged,()=>
        {
            proposal=service.Preview(options,[1]);
            read.AddRange(proposal.Dependencies);
            if(proposal.Files.Count==0){read.AddRange(consulted().Select(ReadNow));return false;}
            service.Apply(proposal);return true;
        },()=>proposal is {Files.Count:0} p?Envelope(context.Operation,staged,Str(context.Operation.Config["State"]),effective(p)):null,already,read);
    }
}

/// <summary>
/// <c>patch.catch-zones</c> in X/Y and Omega Ruby/Alpha Sapphire: <see cref="GameCatchZoneService"/> with the manifest the application distributes
/// (<c>catch_zone_patches/XY.json</c>, <c>ORAS.json</c>). The manifest is a resource of the engine, not of the project: its SHA-256 must be the
/// recorded <c>ManifestSHA256</c>, and no other manifest is ever used. Not <c>map.catch-zone</c> (P1.4-D3), which never installs this patch.
/// </summary>
internal sealed class ProfileCatchZonesExecutor:ProfileGameplayExecutor
{
    internal const string ActionId="catchzones.enable";
    internal override IReadOnlyCollection<string> Types=>["patch.catch-zones"];
    protected override IReadOnlyDictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>> Instructions=>new Dictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>>
    {
        [ActionId]=(c,o)=>c.Literal("State","applied").Object("Parameters",p=>p.Value("ManifestSHA256",n=>IsText(n,t=>t.Length==64&&t.All(ch=>ch is >='0' and <='9' or >='A' and <='F')),
            "debe ser el SHA-256 del manifiesto, en hexadecimal en mayúsculas")),
    };
    /// <summary>The manifest the service will use: the application's, or the synthetic one of the test seam.</summary>
    internal static string Manifest(GameProjectSession session)=>ProfileGameplaySeam.Current?.CatchZoneManifest??GameCatchZoneService.DefaultManifest(session);
    private static string Family(GameProjectSession session)=>session.GameConfiguration.ORAS?"ORAS":"XY";
    /// <summary>The files the accredited manifest may change: its GARC containers and its raw files. Nothing else.</summary>
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)
    {
        CatchZoneManifest manifest;
        try{manifest=CatchZonePatchEngine.Load(File.ReadAllBytes(Manifest(session)),Family(session));}
        catch(Exception e)when(e is IOException or InvalidDataException or UnauthorizedAccessException){return [];}
        string rom=session.GameConfiguration.RomFS;
        return manifest.Files!.Select(f=>f.Scope.Equals("raw",StringComparison.OrdinalIgnoreCase)?Path.GetFullPath(Path.Combine(rom,f.Path)):
            Path.Combine(rom,session.GameConfiguration.GetGARCFileName(f.Scope))).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }
    /// <summary>The manifest exists, is not a link, has the recorded SHA-256 and is one this service accepts (format, family, no deletion).</summary>
    private static string? ManifestProblem(ProfileV2Operation op,GameProjectSession session)
    {
        string path=Manifest(session);
        if(!File.Exists(path))return "Falta el manifiesto de Catch Zones de la aplicación («"+Path.GetFileName(path)+"»): no se usa ningún otro.";
        GameCatchZoneService.CheckManifestPath(path);
        byte[] json=File.ReadAllBytes(path);string sha=CatchZonePatchEngine.Hash(json);
        if(sha!=Str(Parameters(op)["ManifestSHA256"]))
            return "El manifiesto de Catch Zones de la aplicación no es el registrado (SHA-256 "+sha+" en lugar de "+Str(Parameters(op)["ManifestSHA256"])+"): no se usa otro manifiesto.";
        var manifest=CatchZonePatchEngine.Load(json,Family(session));
        return manifest.Files!.Any(f=>f.Operation.Equals("delete",StringComparison.OrdinalIgnoreCase))?"El manifiesto de Catch Zones elimina archivos: no se acepta.":null;
    }
    protected override string? Native(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)=>
        session.Generation!=6?"Catch Zones solo existe en X/Y y Rubí Omega/Zafiro Alfa.":ManifestProblem(op,session);
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;
        if(ManifestProblem(op,staged) is {} problem)throw new ProfileRunException("executor-incompatible",problem+" No se ha escrito nada.");
        var service=new GameCatchZoneService(staged,Manifest(staged));
        var read=new List<(string Path,byte[] Fingerprint)>();EditorProposal? proposal=null;
        return Diverted(context,staged,()=>
        {
            proposal=service.Preview();
            // Every container and raw file it read, patched or not; the manifest is the application's and was checked above.
            read.AddRange(InStage(context,proposal.Dependencies));
            if(proposal.Changes.Count==0)return false;
            service.Apply(proposal);return true;
        },()=>proposal is {Changes.Count:0} p?Envelope(op,staged,"applied",new JsonObject{["ManifestSHA256"]=p.Parameters["ManifestSHA256"]}):null,
        "Catch Zones ya estaba aplicado en todos los archivos del manifiesto: no se escribe nada.",read);
    }
}

/// <summary>
/// <c>patch.move-relearner</c>: the USUM relearner of <see cref="GameUsumRelearnerService"/>, which runs the original WinForms engine
/// (<c>--relearner-preview</c>) on its own temporary copy of the stage. The engine is never given the user's project, and no RNG scope is held while
/// it runs. A stage the engine changed, a missing engine, report or file, and an engine that proposes nothing are all refused: an already
/// installed relearner cannot be credited from what the engine returns. The X/Y relearner (CRO/CRR repair) is not this type.
/// </summary>
internal sealed class ProfileMoveRelearnerExecutor:ProfileGameplayExecutor
{
    internal const string Installed="La instalación no propone ningún cambio: el recordador ya estaría instalado, y su resultado no permite acreditar ese estado. No se ha escrito nada.";
    internal override IReadOnlyCollection<string> Types=>["patch.move-relearner"];
    protected override IReadOnlyDictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>> Instructions=>new Dictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>>
    {
        [GameUsumRelearnerService.ActionId]=(c,o)=>c.Literal("State","applied").Object("Parameters",p=>p.Value("OriginalEngine",n=>IsText(n,t=>t is GameUsumRelearnerService.OriginalEngine or SunMoonRelearnerPatch.Engine),"debe ser uno de los motores del recordador")
            .Value("ModifiedFiles",n=>IsText(n,t=>Names(t) is {Length:1 or 2} names&&names.All(x=>x.Length>0&&x.Trim()==x&&x.IndexOfAny(['/','\\'])<0)&&names.Distinct(StringComparer.OrdinalIgnoreCase).Count()==names.Length),
                "debe nombrar, separados por comas, los archivos que cambió el parche (uno o dos)")),
    };
    private static string[] Names(string list)=>list.Split(',');
    private static GameUsumRelearnerService Service(GameProjectSession session)=>new(session,ProfileGameplaySeam.Current?.RelearnerRunner);
    private static string Story(GameProjectSession session)=>Path.Combine(session.GameConfiguration.RomFS,session.GameConfiguration.GetGARCFileName("storytext"));
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>[Story(session),..CodeFiles(session)];
    protected override string? Native(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        if(!Service(session).Supported)return "El recordador nativo solo existe en Sol, Luna, Ultra Sol y Ultra Luna.";
        if(Str(Parameters(op)["OriginalEngine"])!=GameUsumRelearnerService.EngineOf(session))return "El recordador se registró en otro juego.";
        if(session.GameConfiguration.USUM&&!File.Exists(Service(session).RunnerPath))return "Falta el componente del recordador en este paquete.";
        string story=Path.GetFileName(Story(session));
        // The names the service records: the story text bank and ExeFS code, under either of its names (one resource).
        return Names(Str(Parameters(op)["ModifiedFiles"])).FirstOrDefault(n=>!n.Equals(story,StringComparison.OrdinalIgnoreCase)&&!ProjectFileNames.IsCode(n)) is {} other?
            "El recordador registró un archivo que su motor no modifica: «"+other+"».":null;
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;var service=Service(staged);
        // The engine reads the private stage out of process and must write only to its own temporary copy. What the stage really holds
        // (the SHA-256 of every file, and which files there are) is taken before and after: a direct write, even one that keeps size and
        // write time, and any file added or removed is refused. ProfileStage only follows its own writes, so its fingerprints are not used.
        var before=Inventory(context.Stage.Root);
        RelearnerPreview preview;
        // The application's cancellation reaches the engine while it runs (OperationCanceledException; nothing is committed).
        try{preview=Task.Run(()=>service.PrepareAsync(m=>context.Report?.Invoke(m),context.Cancellation)).GetAwaiter().GetResult();}
        // An end of the engine that could not be confirmed (after a cancellation or any other stop) is not a cancellation: it fails with
        // its reason, the temporary files and the stage are kept, and nothing is committed.
        catch(EngineTerminationException e)
        {throw new ProfileRunException("execution-failed","No pudo confirmarse que el motor del recordador terminara de forma segura. "+e.Message+" No se ha escrito nada.",e);}
        catch(Exception e)when(e is IOException or InvalidDataException or InvalidOperationException or NotSupportedException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {throw new ProfileRunException("executor-incompatible","La instalación del recordador no se pudo completar: "+e.Message+" No se ha escrito nada.",e);}
        var after=Inventory(context.Stage.Root);
        if(before.Keys.Concat(after.Keys).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)
           .FirstOrDefault(k=>before.GetValueOrDefault(k)!=after.GetValueOrDefault(k)) is {} touched)
            throw new ProfileRunException("undeclared-write","La instalación del recordador "+(!after.ContainsKey(touched)?"eliminó":!before.ContainsKey(touched)?"añadió":"modificó")+
                " «"+touched+"» en el proyecto en preparación en lugar de su propia copia. No se ha escrito nada.");
        if(preview.Files.Count==0)throw new ProfileRunException("executor-incompatible",Installed);
        var writes=Files(op,staged).Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if(preview.Files.FirstOrDefault(f=>!writes.Contains(Path.GetFullPath(f.Path))) is {} outside)
            throw new ProfileRunException("undeclared-write","El recordador propone cambiar «"+Path.GetFileName(outside.Path)+"», fuera de su alcance. No se ha escrito nada.");
        // The file the patch compared and left as it was (story text or code) is a read of the run.
        var changed=preview.Files.Select(f=>Path.GetFullPath(f.Path)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var read=writes.Where(w=>!changed.Contains(w)&&File.Exists(w)).Select(ReadNow).ToList();
        return Diverted(context,staged,()=>{service.Apply(preview);return true;},()=>null,"",read);
    }
    /// <summary>
    /// The SHA-256 of every file under the stage, keyed by its relative path (the inventory). A link is listed, never followed. Reads the real
    /// bytes, as the verified snapshot does (<see cref="GlobalTemplateApplication.HashFile"/>).
    /// </summary>
    internal static Dictionary<string,string> Inventory(string root)
    {
        var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        void Scan(string directory)
        {
            foreach(string file in Directory.EnumerateFiles(directory))
                result[Path.GetRelativePath(root,file)]=(File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0?"link":GlobalTemplateApplication.HashFile(file);
            foreach(string child in Directory.EnumerateDirectories(directory))
                if((File.GetAttributes(child)&FileAttributes.ReparsePoint)!=0)result[Path.GetRelativePath(root,child)+Path.DirectorySeparatorChar]="link";
                else Scan(child);
        }
        Scan(root);return result;
    }
}

/// <summary>
/// <c>patch.mega-unlock</c>: Mega Evolution from the start in USUM, with <see cref="GameMegaUnlockService"/>. The service places the patch
/// (<c>PatchOffset</c> is what it recorded, never an address the profile chooses) and rebuilds the CRO's own hashes; as it always did, it does not
/// touch static.crr. No repair is added. P1.4-D4-D: the contract is the historical one; an operation without a CRO marker is it. A preventive
/// variant (static.crr updated in the same operation) would be told apart by a declared marker (<c>Parameters.CroIntegrity</c> or <c>cro</c>), but no
/// installer records it and the service has no such mode: a marker is refused with that reason, never promoted nor guessed. Not
/// <c>records.without-megas</c> nor Mega Ability Sync.
/// </summary>
internal sealed class ProfileMegaUnlockExecutor:ProfileGameplayExecutor
{
    internal const string PreventiveUnrecorded="Mega desde el inicio solo tiene la variante histórica (Battle.cro con sus hashes, static.crr intacto): ningún instalador registra una variante preventiva, así que un modo CRO declarado no se reproduce.";
    internal override IReadOnlyCollection<string> Types=>["patch.mega-unlock"];
    protected override IReadOnlyDictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>> Instructions=>new Dictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>>
    {
        [GameMegaUnlockService.ActionId]=(c,o)=>
        {
            if(o.Config["Parameters"] is JsonObject p&&p.ContainsKey(CroPreventiveIntegrity.Key)){c.Value("Parameters",_=>false,"declara «"+CroPreventiveIntegrity.Key+"»: "+PreventiveUnrecorded);return;}
            c.Literal("State","applied").Object("Parameters",Texts(("PatchOffset",GameMegaUnlockService.PatchOffset),("Engine",GameMegaUnlockService.Engine)));
        },
    };
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)
    {
        try{return [new GameMegaUnlockService(session).BattlePath];}
        catch(FileNotFoundException){return [];}
    }
    protected override string? Native(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        if(!session.GameConfiguration.USUM)return "Mega Evolución desde el inicio solo existe en Ultra Sol y Ultra Luna.";
        // The installer's own header and instruction checks: an unknown instruction is refused before anything runs.
        _=new GameMegaUnlockService(session).Preview();return null;
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;var service=new GameMegaUnlockService(staged);
        var read=new List<(string Path,byte[] Fingerprint)>{ReadNow(service.BattlePath)};
        return Diverted(context,staged,()=>
        {
            var (file,changes)=service.Preview();
            if(changes.Count==0)return false;
            service.Apply(file,changes);return true;
        },()=>service.Preview().Changes.Count==0?Envelope(op,staged,"applied",new JsonObject{["PatchOffset"]=GameMegaUnlockService.PatchOffset,["Engine"]=GameMegaUnlockService.Engine}):null,
        "Battle.cro ya permitía la Mega Evolución desde el inicio: no se escribe nada.",read);
    }
}

/// <summary>
/// <c>patch.trainer-classes</c>: «Restaurar clases de entrenador X/Y» with <see cref="GameXYTrainerClassService"/> and the table the application
/// carries (never in the profile). It changes only the class byte of the 785 trdata records. <c>Count</c> is what the restoration changed, a result
/// of the run, never a choice: a project where it would change another number of classes is refused. The trainer and class names it reads to
/// describe the change are not conditions.
/// </summary>
internal sealed class ProfileTrainerClassesExecutor:ProfileGameplayExecutor
{
    internal override IReadOnlyCollection<string> Types=>["patch.trainer-classes"];
    protected override IReadOnlyDictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>> Instructions=>new Dictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>>
    {
        [GameXYTrainerClassService.ActionId]=(c,o)=>c.Literal("State","applied").Object("Parameters",p=>p.Value("Count",n=>IsText(n,t=>int.TryParse(t,System.Globalization.NumberStyles.None,
            System.Globalization.CultureInfo.InvariantCulture,out int count)&&count is >=1 and <=784&&count.ToString(System.Globalization.CultureInfo.InvariantCulture)==t),"debe ser el número de clases restauradas (1 a 784), como texto")),
    };
    private static string Trdata(GameProjectSession session)=>Path.GetFullPath(Path.Combine(session.GameConfiguration.RomFS,session.GameConfiguration.GetGARCReference("trdata").Reference));
    internal static string GameText(GameProjectSession session)=>Path.GetFullPath(Path.Combine(session.GameConfiguration.RomFS,session.GameConfiguration.GetGARCFileName("gametext")));
    private static string Ncch(GameProjectSession session)=>Gen6MintRuntimeDependencies.Header(session.ProjectRoot,"ncchheader.bin","HeaderNCCH0.bin","HeaderNCCH.bin");
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>[Trdata(session)];
    protected override string? Native(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        if(!session.GameConfiguration.XY)return "La restauración de clases solo existe en Pokémon X y Pokémon Y.";
        _=Gen6MintRuntimeDependencies.Title(session);return null;
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;var service=new GameXYTrainerClassService(staged);
        // What decides the restoration: the trdata records and the NCCH header that identifies the title. Context: the trainer and class names the
        // service shows come from the session's text cache, which GameProjectSession.Open has just filled from this stage's gametext GARC (the
        // project's language); nothing writes it in between. Its fingerprint is evidence only: never a precondition, and no text enters the profile.
        var read=new List<(string Path,byte[] Fingerprint)>{ReadNow(Trdata(staged)),ReadNow(Ncch(staged)),ReadNow(GameText(staged))};
        GameXYTrainerClassService.Proposal? proposal=null;
        return Diverted(context,staged,()=>
        {
            proposal=service.Preview();
            if(proposal.Changes.Count==0)return false;
            service.Apply(proposal);return true;
        },
        // No class left to restore: the recorded Count described changes that no longer happen, and is not invented (config-mismatch).
        ()=>proposal is {Changes.Count:0}?Envelope(op,staged,"applied",new JsonObject{["Count"]="0"}):null,"",read);
    }
}

/// <summary>
/// <c>patch.rare-candy</c>: «Caramelos Raros personalizados» with <see cref="GameRareCandyMultiUseService"/>, installed (<c>enabled</c>) or removed
/// (<c>disabled</c>). Every title is identified by its NCCH header,
/// which the stage holds as read-only context (<see cref="ProfileStage.ContextFiles"/>). The recorded profile must be the one of the title. No assisted repair; no
/// backup or binary enters the profile.
/// </summary>
internal sealed class ProfileRareCandyExecutor:ProfileGameplayExecutor
{
    internal const string Usum="usum.rare-candy-multiuse",Oras="oras.rare-candy-multiuse",Xy=RareCandyXyPatch.CapabilityId;
    internal override IReadOnlyCollection<string> Types=>["patch.rare-candy"];
    protected override IReadOnlyDictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>> Instructions=>new Dictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>>
    {
        [Usum]=Known(RareCandyUsumPatch.ProfileId,RareCandyUsumPatch.SunMoonProfileId),[Oras]=Known(RareCandyMultiUsePatch.OmegaRuby.Id,RareCandyMultiUsePatch.AlphaSapphire.Id),[Xy]=Known(RareCandyXyPatch.ProfileId),
    };
    private static Action<ProfileConfigCheck,ProfileV2Operation> Known(params string[] profiles)=>(c,o)=>
        Toggle(("Profile",o.Config["Parameters"]?["Profile"] is JsonValue v&&v.TryGetValue(out string? id)&&profiles.Contains(id)?id:profiles[0]))(c,o);
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)
    {
        var config=session.GameConfiguration;string crr=Crr(session);
        if(config.Generation==7)return [GamePlayerLevelCapService.Find(config.RomFS,"Bag.cro",true),crr];
        if(config.ORAS)return [GamePlayerLevelCapService.Find(config.ExeFS,"code.bin",false),GamePlayerLevelCapService.Find(config.RomFS,"DllBag.cro",true),crr];
        if(config.XY)return [GamePlayerLevelCapService.Find(config.RomFS,"DllBag.cro",true),crr];
        return [];
    }
    protected override string? Native(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        var config=session.GameConfiguration;bool usum=Instruction(op)==Usum;
        if(Instruction(op)!=(config.Generation==7?Usum:config.ORAS?Oras:config.XY?Xy:""))return "La instrucción «"+Instruction(op)+"» no corresponde a este juego.";
        if(!GameRareCandyMultiUseService.Supports(session))return "Caramelos Raros personalizados solo admite "+GameRareCandyMultiUseService.Every+", acreditados por su cabecera NCCH.";
        var title=OfficialCatalog.TitleIdOf(session);string own=usum?RareCandyUsumPatch.ProfileOf(title):config.XY?RareCandyXyPatch.ProfileId:RareCandyMultiUsePatch.ProfileOf(title).Id;
        if(Str(Parameters(op)["Profile"])!=own)return "Caramelos Raros personalizados se registró en otro juego («"+Str(Parameters(op)["Profile"])+"»).";
        // The installer's own checks of the files and of their state (original, installed, partial, conflict, unknown).
        _=new GameRareCandyMultiUseService(session);return null;
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;
        var service=new GameRareCandyMultiUseService(staged);
        return Installer(context,staged,service,Options(op),()=>service.Consulted,p=>Toggled(op,("Profile",p.Parameters["Profile"])),
            Enabled(op)?"Caramelos Raros personalizados ya estaba instalado: no se escribe nada.":"Caramelos Raros personalizados ya estaba retirado: no se escribe nada.");
    }
}

/// <summary>
/// <c>patch.disguise</c>: «Disfraz en otras especies» in USUM with <see cref="GameDisguiseUnlockService"/>, installed or removed. Without repair
/// parameters the installer runs with <c>RepairIntegrity=0</c> and a state that needs the repair is refused. P1.4-D4-D: an operation that recorded
/// the installer's authorized repair (<c>RepairIntegrity=1</c> with every detail the installer writes: <c>IntegrityRepair</c>,
/// <c>IntegrityBattleHeader</c>, <c>IntegrityInventory</c> and, for a repair alone, <c>IntegrityOnly</c>) runs it again with that authorization only;
/// the details are results the run must reproduce, never values copied from the profile. Absent, partial or contradictory markers are refused.
/// <c>patch.cro-integrity</c> is never called on its behalf and <see cref="CroIntegrityAssist"/> is not changed.
/// </summary>
internal sealed class ProfileDisguiseExecutor:ProfileGameplayExecutor
{
    internal const string ActionId="usum.disguise-unlock";
    internal const string RepairIncomplete="Una reparación asistida solo se reproduce si la operación registró su autorización (RepairIntegrity=1) con todos sus detalles (IntegrityRepair, IntegrityBattleHeader, IntegrityInventory).";
    private static readonly string[] RepairKeys=[GameDisguiseUnlockService.RepairKey,"IntegrityRepair","IntegrityOnly","IntegrityBattleHeader","IntegrityInventory"];
    private static bool Hex64(string t)=>t.Length==64&&t.All(ch=>ch is >='0' and <='9' or >='A' and <='F');
    internal override IReadOnlyCollection<string> Types=>["patch.disguise"];
    protected override IReadOnlyDictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>> Instructions=>new Dictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>>
    {
        [ActionId]=(c,o)=>
        {
            if(o.Config["Parameters"] is not JsonObject p||!RepairKeys.Any(p.ContainsKey)){Toggle()(c,o);return;}
            // Every marker the installer writes with an authorized repair, and only those: a partial set is not a recorded authorization.
            if(new[]{GameDisguiseUnlockService.RepairKey,"IntegrityRepair","IntegrityBattleHeader","IntegrityInventory"}.FirstOrDefault(k=>!p.ContainsKey(k)) is {} missing)
            {c.Value("Parameters",_=>false,"no registra «"+missing+"»: "+RepairIncomplete);return;}
            string? state=o.Config["State"] is JsonValue v&&v.TryGetValue(out string? s)?s:null;
            c.Value("State",n=>IsText(n,t=>t is "enabled" or "disabled"),"debe ser «enabled» (instalar) o «disabled» (retirar)")
                .Object("Parameters",q=>q.Literal("Enable",state=="disabled"?"0":"1").Value(GameDisguiseUnlockService.RepairKey,n=>IsText(n,t=>t=="1"),"debe ser «1»: "+RepairIncomplete)
                    .Value("IntegrityRepair",n=>IsText(n,t=>Repaired(t) is not null),"debe nombrar lo que reparó el instalador: los hashes de Battle.cro, su entrada de static.crr o ambos, una vez cada uno")
                    .Value("IntegrityBattleHeader",n=>IsText(n,t=>t.Split(" -> ") is [var a,var b]&&Hex64(a)&&Hex64(b)),"debe ser la cabecera de Battle.cro antes y después de la reparación")
                    .Value("IntegrityInventory",n=>IsText(n,t=>int.TryParse(t,System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out int count)&&
                        count is >=1 and <=4096&&count.ToString(System.Globalization.CultureInfo.InvariantCulture)==t),"debe ser el número de CRO del inventario, como texto")
                    .Value("IntegrityOnly",n=>IsText(n,t=>t=="1"),"debe ser «1» (solo la reparación)",optional:true));
            if(RepairContradiction(p) is {} why)c.Value("Parameters",_=>false,why);
        },
    };
    /// <summary>
    /// P1.4-D4-D R02: what <see cref="CroIntegrityAssist.Plan"/> can repair, as the installer names it: Battle.cro's inline hashes, its static.crr
    /// entry, or both. Null when the record names anything else, nothing, or the same resource twice.
    /// </summary>
    private static (bool Cro,bool Crr)? Repaired(string text)
    {
        var items=text.Split(" | ");bool cro=false,crr=false;
        foreach(string item in items)
        {
            if(item.StartsWith("Battle.cro · ",StringComparison.Ordinal)&&item.Length>13&&!cro)cro=true;
            else if(item.StartsWith("static.crr · ",StringComparison.Ordinal)&&item.Length>13&&!crr)crr=true;
            else return null;
        }
        return cro||crr?(cro,crr):null;
    }
    /// <summary>
    /// The header of Battle.cro changes exactly when its inline hashes were repaired: a repair of static.crr alone keeps it (both hashes equal), and
    /// any repair of the CRO changes it. A record that says otherwise contradicts itself.
    /// </summary>
    private static string? RepairContradiction(JsonObject p)
    {
        if(p["IntegrityRepair"] is not JsonValue r||!r.TryGetValue(out string? repair)||Repaired(repair) is not {} what)return null;
        if(p["IntegrityBattleHeader"] is not JsonValue h||!h.TryGetValue(out string? header)||header.Split(" -> ") is not [var before,var after])return null;
        if(what.Cro&&before==after)return "registra una reparación de los hashes de Battle.cro sin cambio de cabecera: el registro se contradice.";
        if(!what.Cro&&before!=after)return "registra solo la reparación de static.crr con otra cabecera de Battle.cro: el registro se contradice.";
        return null;
    }
    private static bool Repair(ProfileV2Operation op)=>Parameters(op).ContainsKey(GameDisguiseUnlockService.RepairKey);
    /// <summary>The repair the run made is the one this operation recorded as authorized; its details are compared with the rest of the configuration.</summary>
    protected override bool RecordedRepair(ProfileV2Operation op,IReadOnlyDictionary<string,string> parameters)=>
        Repair(op)&&Str(Parameters(op)[GameDisguiseUnlockService.RepairKey])=="1"&&parameters.GetValueOrDefault(GameDisguiseUnlockService.RepairKey)=="1";
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>
        [GamePlayerLevelCapService.Find(session.GameConfiguration.RomFS,"Battle.cro",true),Crr(session)];
    protected override string? Native(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        if(!session.GameConfiguration.USUM)return "Disfraz en otras especies solo existe en Ultra Sol y Ultra Luna.";
        _=new GameDisguiseUnlockService(session);return null;
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;var service=new GameDisguiseUnlockService(staged);bool repair=Repair(op);
        var options=new Dictionary<string,int>(Options(op)){[GameDisguiseUnlockService.RepairKey]=repair?1:0};
        // The installer's own repair, authorized for this run only because the operation recorded it; it stays inside the stage and the profile's transaction.
        using var authorized=repair?GameDisguiseUnlockService.AuthorizeRecordedRepair():null;
        // A recorded repair the project no longer needs is not reproduced: the state without it does not match the operation (config-mismatch).
        return Installer(context,staged,service,options,()=>service.Consulted,_=>Toggled(op),
            Enabled(op)?"Disfraz ya estaba permitido en otras especies: no se escribe nada.":"Disfraz ya era solo de Mimikyu: no se escribe nada.");
    }
}

/// <summary>
/// <c>patch.multitype</c>: «Multitipo en otras especies» in USUM with <see cref="GameMultitypeUnlockService"/> and its accredited profiles (the
/// profile of the operation cannot choose one), installed or removed. It assigns the ability to no Pokémon. Not the Alpha System (P1.4-D4-C).
/// </summary>
internal sealed class ProfileMultitypeExecutor:ProfileGameplayExecutor
{
    internal const string ActionId="usum.multitype-unlock";
    internal override IReadOnlyCollection<string> Types=>["patch.multitype"];
    protected override IReadOnlyDictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>> Instructions=>new Dictionary<string,Action<ProfileConfigCheck,ProfileV2Operation>>
    {
        [ActionId]=Toggle(),
    };
    private static GameMultitypeUnlockService Service(GameProjectSession session)=>new(session,ProfileGameplaySeam.Current?.Multitype);
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>CodeFiles(session);
    protected override string? Native(ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        if(!session.GameConfiguration.USUM)return "Multitipo en otras especies solo existe en Ultra Sol y Ultra Luna.";
        _=Service(session);return null;
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;var service=Service(staged);
        return Installer(context,staged,service,Options(op),()=>service.Consulted,_=>Toggled(op),
            Enabled(op)?"Multitipo ya estaba permitido en otras especies: no se escribe nada.":"Multitipo ya era solo de Arceus: no se escribe nada.");
    }
}
