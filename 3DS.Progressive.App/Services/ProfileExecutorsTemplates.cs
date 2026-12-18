using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

// Executors of the templates of Profile V2 (P1.4-D2). Contract in docs/contracts/PROFILE_V2.md, «Templates».
// They add no engine: the service the editor uses runs on the stage with the content the profile carries (never the original file, the
// installed template or the interface's defaults), and what it says it ran with must be what the operation declares (ProfileEquivalence).
// template.stats has no executor: nothing records it on its own (the stats CSV travels inside personal.modify, which already runs it).

internal static class Profile3dsTemplates
{
    internal static readonly string[] Types=["template.csv","template.authored"];
    internal static ProfileOperationExecutor[] All()=>[new ProfileTemplateCsvExecutor(),new ProfileAuthoredTemplateExecutor()];
    /// <summary>The file names the services keep (a CSV name travels in the history as provenance and is written back verbatim).</summary>
    internal static bool SafeName(string name)=>name.Length is >0 and <=120&&Path.GetFileName(name)==name&&name.IndexOfAny(Path.GetInvalidFileNameChars())<0;
    internal static bool Hex(JsonNode n)=>n is JsonValue v&&v.TryGetValue(out string? s)&&s.Length==64&&s.All(Uri.IsHexDigit);
    /// <summary>The path the move balance writes its descriptions to: always the Spanish text bank, as the service does.</summary>
    internal static string DescriptionBank(GameProjectSession session)=>
        Path.Combine(session.GameConfiguration.RomFS,session.GameConfiguration.GetGARCReference("gametext").GetRelativeGARC(6).Reference);
    /// <summary>The battle CRO a BattlePatch that changes code rewrites (P1.4-D4-D): Battle.cro in Gen7, DllBattle.cro in Gen6, as the move service does.</summary>
    internal static string BattleCro(GameProjectSession session)=>Path.Combine(session.GameConfiguration.RomFS,session.Generation==7?"Battle.cro":"DllBattle.cro");
}

/// <summary>
/// <c>template.csv</c>: the CSV of move balance or evolutions the profile embeds. Three origins, told apart by what the history recorded:
/// <c>custom</c> (the CSV the user chose), <c>bundled-file</c> (the CSV shipped with the application, embedded with the application that
/// used it) and <c>built-in</c> (the rules of this version, embedded as JSON). Only the first two run from the embedded bytes; the third
/// runs the very rules the version has, and only when they are the recorded ones.
/// </summary>
internal sealed class ProfileTemplateCsvExecutor:ProfileSecondaryExecutor
{
    internal const string Native="Este balance necesita mecánicas de combate nativas y el proyecto no tiene su archivo de combate (Battle.cro o DllBattle.cro).";
    /// <summary>The settings ask the battle code the CSV names (BattlePatches): the battle CRO may be written.</summary>
    internal static bool BattleCode(JsonObject config)=>config["Settings"]?["BattlePatches"] is JsonValue v&&v.GetValueKind()==JsonValueKind.True;
    internal const string NoContent="El registro usa el balance predeterminado de la aplicación sin su contenido (registro anterior a su incorporación): no se acredita ni se sustituye por el instalado.";
    private static readonly string[] Origins=["custom","bundled-file","built-in"];
    private static readonly HashSet<string> SettingNames=typeof(BatchSettings).GetProperties().Select(p=>p.Name).ToHashSet(StringComparer.Ordinal);
    internal override IReadOnlyCollection<string> Types=>["template.csv"];

    private static string Kind(JsonObject c)=>c["TemplateKind"] is JsonValue v&&v.TryGetValue(out string? k)?k:"";
    private static string? Origin(JsonObject c)=>c["TemplateOrigin"] is JsonValue v&&v.TryGetValue(out string? o)?o:null;
    private static bool Legacy(JsonObject c)=>c["LegacyDefault"] is JsonValue v&&v.GetValueKind()==JsonValueKind.True;
    private static bool Custom(JsonObject c)=>Origin(c) is null or "custom";

    protected override string? Validate(ProfileV2Operation op)
    {
        var config=op.Config;string kind=Kind(config);
        var c=new ProfileConfigCheck(config).Literal("Format",TemplateApplicationHistory.Format).Literal("Semantics","Deterministic")
            .Value("TemplateKind",n=>n is JsonValue v&&v.TryGetValue(out string? k)&&k is TemplateApplicationHistory.Moves or TemplateApplicationHistory.Evolutions,"debe ser Moves o Evolutions")
            .Scope().Value("ContentSha256",Profile3dsTemplates.Hex,"debe ser un SHA-256").Value("RulesSha256",Profile3dsTemplates.Hex,"debe ser un SHA-256",optional:true);
        if(config["Source"] is not null)
            c.Object("Source",s=>s.Value("FileName",n=>n is JsonValue v&&v.TryGetValue(out string? f)&&Profile3dsTemplates.SafeName(f),"debe ser un nombre de archivo sin ruta").Sha("Sha256",op.Embedded));
        if(kind==TemplateApplicationHistory.Moves)
            c.Value("Settings",n=>n is JsonObject o&&o.All(p=>SettingNames.Contains(p.Key)&&p.Key is not ("Seed" or "TemplatePath")),"debe ser un objeto con los ajustes del balance, sin semilla ni ruta")
                .Flag("LegacyDefault",optional:true).Value("TemplateOrigin",n=>n is JsonValue v&&v.TryGetValue(out string? o)&&Origins.Contains(o),"debe ser custom, bundled-file o built-in",optional:true)
                .Value("ContentFormat",n=>n is JsonValue v&&v.TryGetValue(out string? f)&&f is "csv" or "rules-json","debe ser csv o rules-json",optional:true)
                .Value("ContentUsedSha256",Profile3dsTemplates.Hex,"debe ser un SHA-256",optional:true);
        if(c.Problem() is {} problem)return problem;
        if(kind==TemplateApplicationHistory.Moves&&config["Settings"] is JsonObject settings)
        {
            try{_=settings.Deserialize<BatchSettings>()??throw new JsonException("vacío");}
            catch(JsonException e){return "«Settings» no se puede leer como ajustes del balance: "+e.Message;}
        }
        bool hasSource=config["Source"] is not null;string? source=hasSource?Str(config["Source"]!["Sha256"]):null;
        if(Custom(config))
        {
            if(kind==TemplateApplicationHistory.Moves&&(Legacy(config)||config["ContentFormat"] is not null||config["ContentUsedSha256"] is not null))
                return Legacy(config)&&Origin(config) is null?NoContent:"Un CSV elegido por el usuario no lleva contenido de balance integrado.";
            return hasSource&&op.Embedded.Length==1&&op.Embedded[0]==source?null:"El template necesita su CSV incorporado, y solo ese.";
        }
        string format=Origin(config)=="built-in"?"rules-json":"csv";
        if(!Legacy(config)||hasSource||config["ContentFormat"] is not JsonValue f||f.GetValue<string>()!=format||config["ContentUsedSha256"] is null)
            return "El balance integrado ("+Origin(config)+") debe declarar LegacyDefault, su formato ("+format+") y el contenido que usó, y ningún CSV elegido.";
        return op.Embedded.Length==1&&op.Embedded[0]==Str(config["ContentUsedSha256"])?null:"El balance integrado necesita su contenido incorporado, y solo ese.";
    }

    private static byte[] Used(ProfileV2Document d,JsonObject config)=>
        ProfileV2Legacy.Bytes(d.Embedded[Custom(config)?Str(config["Source"]!["Sha256"]):Str(config["ContentUsedSha256"])]);

    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)
    {
        if(Kind(op.Config)==TemplateApplicationHistory.Evolutions)return [TablePath(session,"evolution")];
        var files=new List<string>{TablePath(session,"move")};
        if(op.Config["Settings"]?["MoveDescriptions"] is JsonValue v&&v.GetValueKind()==JsonValueKind.True)files.Add(Profile3dsTemplates.DescriptionBank(session));
        // P1.4-D4-D: the native battle mechanics write the battle CRO, with the move service's own checks (signatures, versions, inline hashes in XY).
        if(BattleCode(op.Config)&&File.Exists(Profile3dsTemplates.BattleCro(session)))files.Add(Profile3dsTemplates.BattleCro(session));
        return files;
    }

    protected override string? Incompatible(ProfileV2Document d,ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        var config=op.Config;string kind=Kind(config);bool moves=kind==TemplateApplicationHistory.Moves;
        byte[] used=Used(d,config);
        // The content is what the history recorded: its hashes, with the CSV put back, must still say what they said.
        try{TemplateApplicationHistory.Validate(TemplateApplicationHistory.WithContent(config,Custom(config)?used:null));}
        catch(Exception e)when(e is InvalidDataException or FormatException or JsonException){return e.Message;}
        string? origin=Origin(config);bool builtIn=origin=="built-in";
        if(moves)
        {
            var service=new GameMoveService(session);
            if(!Custom(config)&&!service.SupportsProgressiveBalance)return "El balance Progressive integrado está disponible en XY, ORAS y USUM; no en Sol/Luna.";
            if(builtIn&&!used.AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(BuiltInMoveBalance.ForGeneration(session.Generation))))
                return "Las reglas internas de esta versión de la aplicación no son las que registró el perfil: no se reconstruyen desde su JSON.";
        }
        // The rules the content reads as in this project must be the ones the history recorded (same parser, same names).
        object rules;MoveTemplates.MovePatchRow[]? patches=null;
        string folder=Path.Combine(Path.GetTempPath(),"dr-d2-"+Guid.NewGuid().ToString("N"));
        try
        {
            string? path=null;
            if(!builtIn){Directory.CreateDirectory(folder);path=Path.Combine(folder,"template.csv");File.WriteAllBytes(path,used);}
            if(moves)
            {
                patches=builtIn?BuiltInMoveBalance.ForGeneration(session.Generation):MoveTemplates.LoadMovePatches(path!,session.GameConfiguration.GetText(TextName.MoveNames));
                rules=patches;
            }
            else rules=EvolutionTemplates.Load(path!,session.GameConfiguration.GetText(TextName.SpeciesNames),session.GameConfiguration.GetText(TextName.ItemNames),session.Generation);
        }
        catch(Exception e)when(e is InvalidDataException or IOException or FormatException or ArgumentException)
        {return "El contenido del template no se puede leer en este proyecto: "+e.Message;}
        finally{try{if(Directory.Exists(folder))Directory.Delete(folder,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
        if(config["RulesSha256"] is {} expected&&!TemplateApplicationHistory.RulesHash(rules).Equals(Str(expected),StringComparison.OrdinalIgnoreCase))
            return "El template se interpreta distinto en este proyecto (nombres o catálogo diferentes): las reglas no son las registradas.";
        if(moves&&patches is not null&&config["Settings"]!.Deserialize<BatchSettings>() is {BattlePatches:true} settings)
        {
            var service=new GameMoveService(session);
            var wanted=config["Scope"] is JsonArray ids?ids.Select(Int).ToHashSet():null;
            // P1.4-D4-D: the battle code runs with the move service, as the editor runs it; a project without the battle CRO cannot.
            if(patches.Where(p=>wanted is null||wanted.Contains(p.Move)).Any(p=>service.NeedsExternalBattle(p,settings.ExplicitBattlePatchSelection))&&!File.Exists(Profile3dsTemplates.BattleCro(session)))return Native;
        }
        return null;
    }

    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;var config=op.Config;string kind=Kind(config);bool moves=kind==TemplateApplicationHistory.Moves;
        string? origin=Origin(config);bool builtIn=origin=="built-in",bundled=origin=="bundled-file";
        string sha=Custom(config)?Str(config["Source"]!["Sha256"]):Str(config["ContentUsedSha256"]);
        byte[] used=context.Content(sha);
        using var isolated=Isolate(context);
        CapturedOperation? capture;IEnumerable<(string Path,byte[] Bytes)> files;
        if(moves)
        {
            var settings=config["Settings"]!.Deserialize<BatchSettings>()!;
            var service=new GameMoveService(staged);var ids=Scope(config,service.Entries.Select(e=>e.Id));
            BatchPreview preview;
            try
            {
                if(builtIn)preview=service.PreviewBuiltInBalance(settings with {Seed=0,TemplatePath=null},ids);
                else
                {
                    string name=Custom(config)?Str(config["Source"]!["FileName"]):"moves.csv";
                    string path=Path.Combine(context.Stage.NewWorkspace(),name);File.WriteAllBytes(path,used);
                    preview=service.PreviewMoves(BatchAction.MoveBalance,settings with {Seed=0,TemplatePath=path},ids);
                }
            }
            // P1.4-D4-D: the move service's own checks of the battle CRO (signatures, versions) refuse a project it cannot patch, before writing.
            catch(Exception e)when(BattleCode(config)&&e is InvalidDataException or NotSupportedException)
            {throw new ProfileRunException("executor-incompatible","«"+op.Title+"» no se puede aplicar sobre este archivo de combate: "+e.Message+" No se ha escrito nada.",e);}
            // The battle CRO is the only native file the balance writes; static.crr is never touched by it (it has no CRO/CRR mode).
            if(preview.AdditionalFiles.Any(f=>f.Changed&&(Path.GetExtension(f.Path).Equals(".crr",StringComparison.OrdinalIgnoreCase)||Path.GetExtension(f.Path).Equals(".cro",StringComparison.OrdinalIgnoreCase)&&
                !Path.GetFullPath(f.Path).Equals(Path.GetFullPath(Profile3dsTemplates.BattleCro(staged)),StringComparison.OrdinalIgnoreCase))))
                throw new ProfileRunException("undeclared-write","El balance escribiría un archivo nativo distinto de su archivo de combate. No se ha escrito nada.");
            string table=TablePath(staged,"move");var game=staged.GameConfiguration;
            files=[(table,GarcTransaction.Build(File.ReadAllBytes(table),game.GetGARCReference("move"),preview.CopyRecords(),!game.XY)),..preview.AdditionalFiles.Select(f=>(f.Path,f.Proposed()))];
            capture=preview.Capture;
        }
        else
        {
            var service=new GameEvolutionService(staged);
            string path=Path.Combine(context.Stage.NewWorkspace(),Str(config["Source"]!["FileName"]));File.WriteAllBytes(path,used);
            var proposal=service.PreviewTemplate(path,Scope(config,service.Entries.Select(e=>e.Id)));
            files=proposal.Files.Select(f=>(f.Path,f.Proposed()));capture=proposal.Capture;
        }
        if(capture is null)throw new ProfileRunException("execution-mismatch","El motor no describió el template. No se ha escrito nada.");
        string? potential=null,reason=null;
        // A rules fingerprint the profile did not record cannot be checked: the run stays at «rules».
        var effective=(JsonObject)capture.Config.DeepClone();
        if(config["RulesSha256"] is null&&effective["RulesSha256"] is not null)
        {effective.Remove("RulesSha256");potential="rules";reason="El perfil no registró la huella de las reglas: no se comprueba que se interpreten igual que al registrarse.";}
        if(bundled)
        {
            // Run from its bytes as a file, the shipped CSV is told apart from one the user chose by the record alone: what ran must still be
            // what the operation says (same scope, settings and rules), and the record keeps the origin the profile declared.
            if(effective["Source"]?["Sha256"] is not JsonValue s||!s.GetValue<string>().Equals(sha,StringComparison.OrdinalIgnoreCase))
                throw new ProfileRunException("execution-mismatch","El motor usó otro contenido que el incorporado. No se ha escrito nada.");
            var left=(JsonObject)config.DeepClone();
            foreach(string key in new[]{"LegacyDefault","TemplateOrigin","ContentFormat","ContentUsedSha256","ContentSha256"}){left.Remove(key);effective.Remove(key);}
            effective.Remove("Source");
            if(ProfileEquivalence.Difference("template.csv",left,effective,new Dictionary<string,byte[]>(),new Dictionary<string,byte[]>()) is {} difference)
                throw new ProfileRunException("config-mismatch","«"+op.Title+"» no puede ejecutarse como está declarada: el motor usaría otra "+difference+". No se ha escrito nada.");
            effective=(JsonObject)config.DeepClone();
            capture=capture with {Config=effective,Embedded=[used],Coverage="complete",Potential="exact",Reason=null};
        }
        else capture=capture with {Config=effective};
        if(potential is not null)capture=capture with {Potential=ProfileOperationRegistry.Min([capture.Potential,potential]),Reason=reason};
        return Result(context,capture,files);
    }
}

/// <summary>
/// <c>template.authored</c>: a Template Studio template (moves, evolutions, stats, field items or shops) embedded whole. The engine is
/// <see cref="AuthoredTemplate.Run"/> with the seed the runner resolved for the operation; its editor saves go to the stage in their
/// original order and none reaches the project. The recorded block (several parts and a closing record) is one operation here.
/// </summary>
internal sealed class ProfileAuthoredTemplateExecutor:ProfileSecondaryExecutor
{
    internal const string ShopCro="Las tiendas de Gen7 escriben Shop.cro y static.crr, y este template del estudio no registró el modo de integridad CRO/CRR con el que se aplicó (las partes anteriores a INTEG-CRO-04 no lo llevan): no se reproduce eligiendo uno por la fuerza.";
    internal const string Native="Este template pide mecánicas de combate nativas (BattlePatch con cambios de código) y el proyecto no tiene su archivo de combate (Battle.cro o DllBattle.cro). No se ha escrito nada.";
    /// <summary>
    /// P1.4-D4-D: Gen7 shops of the studio run with the CRO/CRR mode their part recorded (the journal of the commit that wrote Shop.cro carries
    /// <c>CroIntegrity</c> since INTEG-CRO-04), declared by the operation in <c>cro</c>. Without it they stay blocked; no other template writes a CRO
    /// with a mode, so none declares one.
    /// </summary>
    private static bool Gen7Shops(ProfileV2Operation op,GameProjectSession session)=>Str(op.Config["TemplateKind"])=="Shops"&&session.Generation==7;
    private static readonly HashSet<string> Properties=typeof(AuthoredTemplate).GetProperties().Where(p=>p.GetCustomAttributes(typeof(System.Text.Json.Serialization.JsonIgnoreAttribute),false).Length==0)
        .Select(p=>p.Name).ToHashSet(StringComparer.Ordinal);
    internal override IReadOnlyCollection<string> Types=>["template.authored"];
    internal override bool RequiresRecordedSeed(ProfileV2Operation op)=>true;

    protected override string? Validate(ProfileV2Operation op)
    {
        var c=new ProfileConfigCheck(op.Config).Value("TemplateKind",n=>n is JsonValue v&&v.TryGetValue(out string? k)&&AuthoredTemplate.Kinds.Contains(k),"debe ser un tipo de template del estudio")
            .Sha("TemplateSha256",op.Embedded).Number("Seed",int.MinValue,int.MaxValue);
        if(c.Problem() is {} problem)return problem;
        if(op.Embedded.Length!=1||op.Embedded[0]!=Str(op.Config["TemplateSha256"]))return "El template necesita su contenido incorporado, y solo ese.";
        // The seed that runs is the one of the operation; the configuration keeps the same one, so a record never says two.
        if(op.Rng.Seed is not {Scheme:RngContext.LegacyScheme} seed)return "El template del estudio se reproduce con su semilla legacy-int32.";
        if(seed.Seed32!=Int(op.Config["Seed"]))return "«Seed» no corresponde a la semilla de la operación: se sustituyen las dos o ninguna.";
        return op.Cro is not null&&Str(op.Config["TemplateKind"])!="Shops"?"Solo las tiendas del estudio escriben un CRO con modo de integridad: este template no admite «cro».":null;
    }

    /// <summary>The template the profile embeds, read strictly: no field the template does not have, and its own checks on this project.</summary>
    private static (AuthoredTemplate? Template,string? Problem) Parse(byte[] bytes,JsonObject config,GameProjectSession session)
    {
        try
        {
            if(JsonNode.Parse(bytes) is not JsonObject node)return (null,"El template incorporado no es un objeto JSON.");
            if(node.Select(p=>p.Key).FirstOrDefault(k=>!Properties.Contains(k)) is {} unknown)return (null,"El template incorporado tiene un campo desconocido: «"+unknown+"».");
            var t=node.Deserialize<AuthoredTemplate>()??throw new InvalidDataException("Template vacío.");
            if(t.Kind!=Str(config["TemplateKind"]))return (null,"El tipo del template incorporado no es el declarado.");
            t.ValidateShape(session);
            return (t,null);
        }
        catch(Exception e)when(e is InvalidDataException or JsonException or FormatException or ArgumentException or InvalidOperationException)
        {return (null,"El template incorporado no es válido en este proyecto: "+e.Message);}
    }
    private static bool ExternalBattle(AuthoredTemplate t)=>t.Kind=="Moves"&&t.Rows.Any(r=>MoveTemplates.SplitTokens(r.GetValueOrDefault("BattlePatch","")).Any(token=>!GameMoveService.IsDataOnlyToken(token)));

    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)
    {
        switch(Str(op.Config["TemplateKind"]))
        {
            case "Moves":return [TablePath(session,"move"),Profile3dsTemplates.DescriptionBank(session),..new[]{Profile3dsTemplates.BattleCro(session)}.Where(File.Exists)];
            case "Evolutions":return [TablePath(session,"evolution")];
            case "Stats":return [TablePath(session,"personal")];
            case "FieldItems":return new ProfileFieldItemsExecutor().MayWrite(op with {Type="field-items.randomize",Config=new JsonObject()},session)!.Select(r=>Path.Combine(session.ProjectRoot,r));
            default:return new ProfileShopsExecutor().MayWrite(op with {Type="shops.randomize",Config=new JsonObject()},session)!.Select(r=>Path.Combine(session.ProjectRoot,r));
        }
    }

    protected override string? Incompatible(ProfileV2Document d,ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        var (t,problem)=Parse(ProfileV2Legacy.Bytes(d.Embedded[op.Embedded[0]]),op.Config,session);
        if(t is null)return problem;
        if(ExternalBattle(t)&&!File.Exists(Profile3dsTemplates.BattleCro(session)))return Native;
        if(Gen7Shops(op,session)&&op.Cro is null)return ShopCro;
        if(op.Cro is not null&&!Gen7Shops(op,session))return "Las tiendas del estudio solo escriben un CRO en Sol, Luna, Ultra Sol y Ultra Luna: el modo CRO declarado no se aplicaría.";
        // The editor's own preview on this project, with the same CRO/CRR mode as the run (R01): never the ambient one. Nothing is written.
        using var isolated=pk3DS.Core.Randomizers.RngScope.Enter(Int(op.Config["Seed"]));
        using(Mode(op,session))t.Run(session,Int(op.Config["Seed"]),true);
        return null;
    }

    /// <summary>
    /// P1.4-D4-D R01: the CRO/CRR mode a template runs with, the same in the plan's preview and in the run: the recorded one for Gen7 shops,
    /// legacy (the historical behaviour) for every other template. Never the ambient mode, never the editor's default.
    /// </summary>
    internal static string Effective(ProfileV2Operation op,GameProjectSession session)=>Gen7Shops(op,session)&&op.Cro is {} cro?cro.Mode:CroPreventiveIntegrity.Legacy;
    /// <summary>The scope of <see cref="Effective"/>: it restores the previous mode when disposed, also after an exception.</summary>
    private static IDisposable Mode(ProfileV2Operation op,GameProjectSession session)=>
        CroPreventiveIntegrity.Use(Effective(op,session)==CroPreventiveIntegrity.Preventive?CroIntegrityMode.Preventive:CroIntegrityMode.Legacy);

    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;
        var (t,problem)=Parse(context.Content(op.Embedded[0]),op.Config,staged);
        if(t is null)throw new ProfileRunException("executor-incompatible",problem+" No se ha escrito nada.");
        bool shops7=Gen7Shops(op,staged);
        if(shops7&&op.Cro is null)throw new ProfileRunException("executor-incompatible",ShopCro+" No se ha escrito nada.");
        string mode=Effective(op,staged);
        int seed=Rng(context).Seed32;
        var commits=new List<ProjectHistory.StagedCommit>();
        // R03: what the inner editors read without writing it, with the fingerprint they read it with, checked on the stage as it was for that part.
        // A read of a file an earlier part of this run wrote is an intermediate state: checked, never recorded as an input of the operation.
        var reads=new List<(string Path,byte[] Fingerprint)>();var written=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Sink(ProjectHistory.StagedCommit commit)
        {
            // A part that wrote a CRO with a mode must have run with the declared one (never the editor's default); Gen7 shops that wrote one record it.
            bool cro=commit.Files.Any(f=>f.Changed&&(Path.GetExtension(f.Path).Equals(".cro",StringComparison.OrdinalIgnoreCase)||Path.GetFileName(f.Path).Equals("static.crr",StringComparison.OrdinalIgnoreCase)));
            if(commit.Parameters.TryGetValue(CroPreventiveIntegrity.Key,out var ran)&&ran!=mode)
                throw new ProfileRunException("execution-mismatch","El template escribió un CRO con el modo «"+ran+"» y la operación declara «"+mode+"». No se ha escrito nada.");
            if(shops7&&cro&&ran is null)
                throw new ProfileRunException("execution-mismatch","Las tiendas escribieron un CRO sin registrar el modo de integridad CRO/CRR con el que se aplicaron. No se ha escrito nada.");
            var changed=commit.Files.Where(f=>f.Changed).Select(f=>f.Path).ToArray();
            var described=(commit.Operation?.Dependencies??[]).Where(r=>r.Kind=="file"&&r.Sha256 is {Length:64}&&!r.Ref.StartsWith("external:",StringComparison.Ordinal))
                .Select(r=>(Path:Path.GetFullPath(Path.Combine(staged.ProjectRoot,r.Ref)),Fingerprint:Convert.FromHexString(r.Sha256!)));
            foreach(var read in ProfileMapExecutor.VerifiedReads(context.Stage.Root,context.Stage.Read,described,changed))
                if(!written.Contains(read.Path)&&reads.All(r=>!string.Equals(r.Path,read.Path,StringComparison.OrdinalIgnoreCase)))reads.Add(read);
            foreach(string path in changed)written.Add(Path.GetFullPath(path));
            foreach(var file in commit.Files.Where(f=>f.Changed))
            {
                string relative=Path.GetRelativePath(context.Stage.Root,file.Path);
                if(!context.Stage.Read(relative).AsSpan().SequenceEqual(file.Original()))
                    throw new ProfileRunException("source-changed","El template guardó sobre un estado que no es el del staging. No se ha escrito nada.");
                context.Stage.Write(relative,file.Proposed());
            }
            commits.Add(commit);
        }
        using(var isolated=Isolate(context))
        using(ProjectHistory.Divert(staged.ProjectRoot,Sink))
        using(HistoryCapture.DescribeDiverted())
        using(Mode(op,staged))
        {
            try{t.Run(staged,seed,false);}
            catch(Exception e)when(e is ArgumentException or InvalidDataException or InvalidOperationException or NotSupportedException or IOException)
            {throw new ProfileRunException("executor-incompatible","El template no se puede aplicar sobre el estado que dejan las operaciones anteriores: "+e.Message+" No se ha escrito nada.",e);}
        }
        // The same description as the studio records at its closing record: what ran, with the seed that ran.
        var capture=HistoryBlock.AuthoredCapture(t,seed) with {Coverage="complete",Potential="seeded",Reason=HistoryCapture.SessionTables,Reads=reads.Where(r=>!written.Contains(r.Path)).ToArray()};
        return Result(context,capture,[]);
    }
}
