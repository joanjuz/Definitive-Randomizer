using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// The legacy shared stream of a converted Global Template v1 (P1.4-B, docs/contracts/PROFILE_V2.md «Formatos anteriores»). A converted
/// recipe keeps one random stream, seeded once per run (<c>xy-v1</c> or <c>legacy-int32</c>), consumed in the recipe's own order: the
/// engine block and each manual phase (one <c>Util.Random32</c> draw per phase, whose operations derive their seed from it and their key).
/// Those operations are never given independent generators.
/// </summary>
internal static class ProfileV2Legacy
{
    internal const string XyScheme="xy-v1",PhaseBase="base",PhaseSequence="sequence",ReferenceKey="embeddedSha256",SeedAction="rng.seed";
    /// <summary>Odd stride of the X/Y Batch series (<c>Gen6MintExecutionContract.SeedForRom</c>).</summary>
    internal const uint XyStride=0x9E3779B9u;
    /// <summary>Content fields of the historical contracts: assets (<c>Content</c>, <c>ContentBase64</c>), embedded CSVs and history parameters.</summary>
    internal static readonly string[] ContentFields=["Content","ContentBase64","Csv","CsvBase64","TemplateCSV","TemplateCSVBase64"];
    internal static readonly string[] LegacyTypes=[ProfileOperationRegistry.LegacyBlock,ProfileOperationRegistry.LegacyManual,ProfileOperationRegistry.LegacyValues];
    private static readonly UTF8Encoding Strict=new(false,true);

    internal static bool IsLegacyStream(ProfileV2Seed seed)=>seed.Scheme is XyScheme or RngContext.LegacyScheme;
    internal static bool IsLegacyType(string type)=>LegacyTypes.Contains(type,StringComparer.Ordinal);
    internal static bool IsBase64Field(string key)=>key.EndsWith("Base64",StringComparison.Ordinal);
    /// <summary>The <c>rng.seed</c> value as the historical X/Y Batch reads it: a decimal Int32 from 0, without sign, spaces or exponent.</summary>
    internal static bool TryXyValue(JsonNode? value,out int seed)
    {
        seed=0;
        string? text=value switch{JsonValue v when v.GetValueKind()==JsonValueKind.String=>v.GetValue<string>(),JsonValue v when v.GetValueKind()==JsonValueKind.Number=>v.ToJsonString(),_=>null};
        return text is not null&&int.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out seed)&&seed>=0;
    }
    internal static bool IsXyMaster(string? text)=>text is not null&&int.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out int v)&&v>=0&&
        v.ToString(CultureInfo.InvariantCulture)==text;

    /// <summary>
    /// The seed of run <paramref name="index"/> (0 = first ROM) of a legacy stream; <paramref name="generated"/> is the run's random draw.
    /// <c>xy-v1</c> fixed: <c>(master + index·0x9E3779B9) mod 2^31</c>; <c>xy-v1</c> per run: the draw without its sign bit; <c>legacy-int32</c>:
    /// the draw as is, negatives included. Same arithmetic as the Batch of Preview 4; the RNG engine itself is not touched.
    /// </summary>
    internal static int RunSeed(ProfileV2Seed seed,int index,int generated)
    {
        if(index<0)throw new ArgumentOutOfRangeException(nameof(index));
        return seed.Scheme switch
        {
            XyScheme when seed.Policy==ProfileV2.Fixed=>(int)(unchecked((uint)int.Parse(seed.Master!,NumberStyles.None,CultureInfo.InvariantCulture)+(uint)index*XyStride)&0x7fffffffu),
            XyScheme=>generated&0x7fffffff,
            RngContext.LegacyScheme=>generated,
            _=>throw new InvalidOperationException("Solo un flujo heredado (xy-v1 o legacy-int32) tiene serie de semillas por ROM."),
        };
    }

    /// <summary>The bytes as text when they are strict UTF-8 that encodes back to the same bytes; otherwise null.</summary>
    internal static string? AsText(byte[] bytes)
    {
        try{string text=Strict.GetString(bytes);return Strict.GetBytes(text).AsSpan().SequenceEqual(bytes)?text:null;}
        catch(DecoderFallbackException){return null;}
    }
    internal static byte[] Bytes(ProfileV2Content content)=>content.Encoding==ProfileV2.Base64?System.Convert.FromBase64String(content.Text):Strict.GetBytes(content.Text);
    /// <summary>The hash a content reference names: an object with the single property <c>embeddedSha256</c>.</summary>
    internal static string? ContentReference(JsonObject? o)=>o is {Count:1}&&o[ReferenceKey] is JsonValue v&&v.GetValueKind()==JsonValueKind.String?v.GetValue<string>():null;
    internal static IEnumerable<string> References(JsonNode? node)=>node switch
    {
        JsonObject o when ContentReference(o) is {} sha=>[sha],
        JsonObject o=>o.SelectMany(p=>References(p.Value)),
        JsonArray a=>a.SelectMany(References),
        _=>[],
    };

    private static bool Whole(JsonNode? node,out int value){value=0;return node is JsonValue v&&v.GetValueKind()==JsonValueKind.Number&&v.TryGetValue(out value);}
    private static string? Str(JsonNode? node)=>node is JsonValue v&&v.GetValueKind()==JsonValueKind.String?v.GetValue<string>():null;

    /// <summary>Shape of the configuration of a legacy type beyond its closed field list, or null when it is valid.</summary>
    internal static string? ConfigProblem(string type,JsonObject config)
    {
        if(!IsLegacyType(type))return null;
        if(Str(config["engine"])!=ProfileOperationRegistry.LegacyBlockEngine)return "Motor heredado desconocido";
        if(config.ContainsKey("step")&&(!Whole(config["step"],out int step)||step<0))return "Paso del flujo heredado no válido";
        if(type==ProfileOperationRegistry.LegacyBlock)
        {
            if(Str(config["rngSemantics"])!=ProfileOperationRegistry.LegacySharedStream)return "Semántica RNG del bloque heredado desconocida";
            var actions=config["actions"]!.AsArray();var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var a in actions)
            {
                if(a is not JsonObject row||row.Count!=2||Str(row["id"]) is not {} id||string.IsNullOrWhiteSpace(id)||row["parameters"] is not JsonObject)
                    return "Cada acción del bloque heredado es { id, parameters }";
                if(!ids.Add(id))return "Las acciones del bloque heredado deben ser únicas (limitación del motor): "+id;
                if(id.Equals(RecipeSequence.Marker,StringComparison.OrdinalIgnoreCase))return "El orden de la receta lo da el perfil, no la acción "+RecipeSequence.Marker;
            }
            // Never an empty block: at least one action of the engine besides the manual phase.
            if(!ids.Any(id=>!id.Equals(ManualEditTemplate.ActionId,StringComparison.OrdinalIgnoreCase)))return "El bloque heredado no contiene acciones del motor";
            var recipe=config["recipe"]!.AsObject();
            foreach(string key in new[]{"Actions","RandSettings","Assets"})if(recipe.ContainsKey(key))return "La receta del bloque no repite "+key;
            if(recipe["ProgressiveApp"] is JsonObject app)
            {
                if(app.ContainsKey("MasterBatches")||app.ContainsKey(RecipeSequence.Node))return "La receta del bloque no repite MasterBatches ni Sequence";
                if(ids.Contains(ManualEditTemplate.ActionId)&&app["ManualEdits"] is JsonObject m&&(m.ContainsKey("Operations")||m.ContainsKey("Entries")))
                    return "Las operaciones manuales del bloque son operaciones del perfil";
            }
            if(config["assets"]!.AsArray().Any(x=>x is not JsonObject))return "Assets del bloque no válidos";
            return null;
        }
        if(!Whole(config["step"],out _))return "Falta el paso del flujo heredado";
        if(!Whole(config["manualVersion"],out int version)||version is not (1 or 2))return "Versión de modificaciones manuales no admitida";
        string? phase=Str(config["phase"]);
        if(phase is not (PhaseBase or PhaseSequence))return "Fase del flujo heredado desconocida";
        if(type==ProfileOperationRegistry.LegacyValues)
            return phase!=PhaseBase?"Los valores exactos pertenecen a la fase base":config["entries"]!.AsArray() is {Count:>0} e&&e.All(x=>x is JsonObject)?
                References(e).Any()?"Los valores exactos no llevan contenidos incorporados":null:"Valores exactos vacíos o no válidos";
        var op=config["operation"]!.AsObject();
        return Str(op["Key"]) is {Length:>0}&&Str(op["Kind"]) is {Length:>0}&&op["Payload"] is JsonObject?null:"Operación manual sin Key, Kind o Payload";
    }

    /// <summary>
    /// Cross-operation rules of a legacy stream, or null. A converted recipe: only legacy types; at most one engine block; its manual phase
    /// (the block's step) right after it and depending on it; every other phase is a group of consecutive operations with one step; steps
    /// never go back; one key per manual operation; the CRO/CRR marker of each operation agrees with its payload; and the seed agrees with
    /// the recipe (<c>xy-v1</c> only for a recipe of X/Y, fixed only with its <c>rng.seed</c>).
    /// </summary>
    internal static (string Code,string Message)? Problem(ProfileV2Document d)
    {
        if(!IsLegacyStream(d.Seed))
        {
            // dr-seed-1: only an embedded stream (P1.4-C1) places legacy operations in steps; each one follows the rules of a converted recipe.
            if(d.Operations.Any(o=>o.Type==ProfileOperationRegistry.LegacyBlock&&o.Config.ContainsKey("step")&&o.Rng.Stream is null))
                return ("legacy-invalid","El paso del flujo heredado solo existe con xy-v1, legacy-int32 o dentro de un flujo heredado incrustado.");
            foreach(var group in d.Operations.Where(o=>o.Rng.Stream is not null).GroupBy(o=>o.Rng.Stream!,StringComparer.Ordinal))
                if(Group(d,group.ToArray(),false) is {} problem)return problem;
            return null;
        }
        return Group(d,d.Operations,true);
    }

    /// <summary>The rules of one shared stream: the whole document of a converted recipe, or one embedded stream (without the seed checks: its seed is the recorded one).</summary>
    private static (string Code,string Message)? Group(ProfileV2Document d,ProfileV2Operation[] ops,bool document)
    {
        if(ops.FirstOrDefault(o=>!IsLegacyType(o.Type)) is {} other)return ("legacy-mixed","Un perfil con flujo heredado solo contiene operaciones heredadas: "+other.Type+".");
        var blocks=ops.Where(o=>o.Type==ProfileOperationRegistry.LegacyBlock).ToArray();
        if(blocks.Length>1)return ("legacy-invalid","Un flujo heredado tiene un solo bloque del motor.");
        var block=blocks.SingleOrDefault();
        if(block is not null&&!block.Config.ContainsKey("step"))return ("legacy-invalid","El bloque heredado necesita su paso en el flujo.");
        int Step(ProfileV2Operation o)=>o.Config["step"]!.GetValue<int>();
        string Phase(ProfileV2Operation o)=>o.Type==ProfileOperationRegistry.LegacyBlock?PhaseBase:o.Config["phase"]!.GetValue<string>();
        int previous=-1,blockAt=block is null?-1:Array.IndexOf(ops,block);
        int? baseStep=block is null?null:Step(block);
        var keys=new HashSet<string>(StringComparer.Ordinal);int? manualVersion=null;
        for(int i=0;i<ops.Length;i++)
        {
            var op=ops[i];int step=Step(op);string at=" ("+op.Id+")";
            if(step<previous)return ("legacy-order","El flujo heredado no vuelve a un paso anterior"+at+".");
            previous=step;
            if(op.Type!=ProfileOperationRegistry.LegacyBlock&&(op.After.Length>0||op.Conflicts.Length>0||op.Preconditions.Length>0))
                return ("legacy-invalid","Una operación heredada solo declara su dependencia del bloque"+at+".");
            if(Phase(op)==PhaseBase)
            {
                baseStep??=step;
                if(step!=baseStep)return ("legacy-order","La fase base del flujo heredado tiene un único paso"+at+".");
                if(op!=block)
                {
                    if(block is not null&&(i<blockAt||op.DependsOn is not {Length:1}||op.DependsOn[0]!=block.Id))
                        return ("legacy-order","La fase manual del bloque va después de él y depende de él"+at+".");
                    if(block is null&&op.DependsOn is not null)return ("legacy-invalid","Sin bloque, una operación heredada no tiene dependencias"+at+".");
                }
            }
            else
            {
                if(step==baseStep)return ("legacy-order","Una fase de la secuencia no comparte paso con la fase base"+at+".");
                if(op.DependsOn is not null)return ("legacy-invalid","Una fase de la secuencia no depende del bloque"+at+".");
            }
            if(op.Type==ProfileOperationRegistry.LegacyBlock)
            {
                // In a converted recipe the block opens the stream; an embedded stream (P1.4-C1) may follow what wrote the files it reads.
                if(op.DependsOn is not null||op.Conflicts.Length>0||document&&op.After.Length>0)
                    return ("legacy-invalid","El bloque heredado no declara dependencias"+at+".");
                if(op.Cro is {Mode:CroPreventiveIntegrity.Preventive})return ("cro-invalid","Global Template v1 no tiene integridad preventiva a nivel del motor"+at+".");
            }
            else
            {
                int version=op.Config["manualVersion"]!.GetValue<int>();
                if((manualVersion??=version)!=version)return ("legacy-invalid","Las operaciones manuales comparten su versión"+at+".");
            }
            if(op.Type==ProfileOperationRegistry.LegacyManual)
            {
                var manual=op.Config["operation"]!.AsObject();
                if(!keys.Add(manual["Key"]!.GetValue<string>()))return ("operation-duplicate","Dos operaciones manuales comparten la clave "+manual["Key"]+".");
                string mode;
                try{mode=CroPreventiveIntegrity.Recorded(manual["Payload"]!.AsObject())==CroIntegrityMode.Preventive?CroPreventiveIntegrity.Preventive:CroPreventiveIntegrity.Legacy;}
                catch(InvalidDataException e){return ("cro-invalid",e.Message);}
                if((op.Cro?.Mode??CroPreventiveIntegrity.Legacy)!=mode)return ("cro-invalid","El modo CRO/CRR de la operación no coincide con su marcador"+at+".");
            }
            if(op.Type==ProfileOperationRegistry.LegacyValues&&ops.Count(o=>o.Type==ProfileOperationRegistry.LegacyValues)>1)
                return ("legacy-invalid","Un flujo heredado tiene una sola lista de valores exactos.");
            // The manual phase applies the exact values first, then its operations in order: the profile keeps that order.
            if(op.Type==ProfileOperationRegistry.LegacyValues&&ops.Take(i).Any(o=>o.Type==ProfileOperationRegistry.LegacyManual&&Phase(o)==PhaseBase))
                return ("legacy-order","Los valores exactos se aplican antes que las operaciones de su fase"+at+".");
            var refs=References(op.Config).ToHashSet(StringComparer.Ordinal);
            if(!refs.SetEquals(op.Embedded))return ("embedded-invalid","Los contenidos incorporados de una operación heredada son los que su configuración referencia"+at+".");
        }
        if(block?.Config["recipe"]?["ProgressiveApp"]?["ManualEdits"]?["Version"] is {} frame&&manualVersion is {} v&&(!Whole(frame,out int fv)||fv!=v))
            return ("legacy-invalid","La versión de las operaciones manuales no coincide con la receta.");
        // Which seed: the historical Batch applies the X/Y series only to a recipe whose Game is literally XY.
        string? game=block?.Config["recipe"]?["Game"] is JsonValue g&&g.GetValueKind()==JsonValueKind.String?g.GetValue<string>():null;
        if(block is not null&&(game is null||!game.Equals(d.Target.Family,StringComparison.OrdinalIgnoreCase)&&!game.Equals("ANY",StringComparison.OrdinalIgnoreCase)||
            block.Config["recipe"]?["Generation"] is not JsonValue gen||!Whole(gen,out int generation)||generation!=d.Target.Generation))
            return ("legacy-invalid","La receta del bloque no corresponde al destino del perfil.");
        if(!document)return null;
        bool xyRecipe=d.Target.Family=="XY"&&(block is null||game!.Equals("XY",StringComparison.OrdinalIgnoreCase));
        if(xyRecipe!=(d.Seed.Scheme==XyScheme))return ("seed-invalid",xyRecipe?"Una receta de X/Y usa la serie xy-v1.":"La serie xy-v1 solo existe en recetas de X/Y.");
        var seedAction=block?.Config["actions"]!.AsArray().OfType<JsonObject>().FirstOrDefault(a=>a["id"]!.GetValue<string>().Equals(SeedAction,StringComparison.OrdinalIgnoreCase));
        if(xyRecipe)
        {
            if(d.Seed.Policy==ProfileV2.Fixed)
            {
                if(seedAction is null||!TryXyValue(seedAction["parameters"]?["value"],out int value)||value.ToString(CultureInfo.InvariantCulture)!=d.Seed.Master)
                    return ("seed-invalid","La semilla xy-v1 fija es la de la acción rng.seed de la receta.");
            }
            else if(seedAction is not null)return ("seed-invalid","Una receta de X/Y con rng.seed tiene semilla fija.");
        }
        return null;
    }
}

/// <summary>Result of a conversion: the sealed document and what the conversion had to state (never silent).</summary>
internal sealed record ProfileV2Conversion(ProfileV2Document Document,IReadOnlyList<string> Notes);

/// <summary>
/// Options of a conversion. <see cref="Family"/> is needed only for a recipe of <c>Game: ANY</c>. <see cref="Asset"/> (P1.7): the exact bytes of a
/// recipe asset without embedded content, found next to the imported file by name and SHA-256, or null; only those bytes are incorporated and the
/// source's identity (its SHA-256) does not change.
/// </summary>
internal sealed record ProfileV2ConversionOptions(DateTime UtcNow,string? Family=null,string? Name=null,string? AppVersion=null,Func<string,string,byte[]?>? Asset=null);

/// <summary>
/// Documentary conversions between the earlier formats and Profile V2 (P1.4-B): Global Template v1 (classic or with
/// <c>ProgressiveApp.Sequence</c> v1) and Profile V1 into Profile V2, and Profile V2 into Global Template v1 when it is representable.
/// Pure: bytes in, document out. They never open a project, never read a file a recipe names, never run anything.
/// </summary>
internal static class ProfileV2Converter
{
    internal const int MaxTemplateBytes=15_000_000;
    private static readonly string[] FrameKeys=["Version","ActionCoverageVersion","Name","Game","Generation","SavedUtc","RandSettings","Trainer","Wild","LevelCaps","Actions","Assets","ProgressiveApp"];
    private static readonly string[] FrameApp=["ManualEdits",RecipeSequence.Node,"HistoryCoverage","PartialSnapshot","NativeOnly"];
    private const string CapsPatch="patch:player-level-caps",MintPatch="patch:nature-mints";

    private static ProfileV2Exception Fail(string code,string message)=>new(code,message);
    private static string Sha(byte[] bytes)=>System.Convert.ToHexString(SHA256.HashData(bytes));
    private static string Text(byte[] bytes)
    {
        int start=bytes.Length>=3&&bytes[0]==0xEF&&bytes[1]==0xBB&&bytes[2]==0xBF?3:0;
        try{return new UTF8Encoding(false,true).GetString(bytes,start,bytes.Length-start);}
        catch(DecoderFallbackException){throw Fail("json-invalid","El archivo no es texto UTF-8.");}
    }
    private static JsonObject Object(string text,string what)
    {
        try
        {
            using(var parsed=JsonDocument.Parse(text,new JsonDocumentOptions{MaxDepth=64}))
                if(HistoryExtensionFile.HasDuplicates(parsed.RootElement))throw Fail("duplicate-property",what+" repite una propiedad JSON: es ambiguo.");
            return JsonNode.Parse(text,null,new JsonDocumentOptions{MaxDepth=64}) as JsonObject??throw Fail("json-invalid",what+" no es un objeto JSON.");
        }
        catch(JsonException){throw Fail("json-invalid",what+" no es JSON válido.");}
    }
    /// <summary>A stable identity from the source and a discriminator: converting the same bytes twice gives the same document.</summary>
    private static string Id(string source,string what)
    {
        var bytes=SHA256.HashData(Encoding.UTF8.GetBytes("dr-profile-v2-conversion\n"+source+"\n"+what)).AsSpan(0,16).ToArray();
        bytes[7]=(byte)(bytes[7]&0x0F|0x80);bytes[8]=(byte)(bytes[8]&0x3F|0x80);
        return new Guid(bytes).ToString("D");
    }
    private static string Family(string game)=>ProfileV2.Platforms["3ds"].Keys.FirstOrDefault(f=>f.Equals(game,StringComparison.OrdinalIgnoreCase))??
        throw Fail("target-unsupported","Juego de la receta no admitido por Profile V2: "+game+".");
    private static string Title(string text)=>text.Length<=200?text:text[..199]+"…";
    private static string AppVersion(ProfileV2ConversionOptions o)=>o.AppVersion??typeof(ProfileV2Converter).Assembly.GetName().Version?.ToString()??"0";

    // ---- Global Template v1 → Profile V2 ---------------------------------------------------------------------------

    /// <summary>Converts a Global Template v1 (classic or ordered). Rejects with a specific code; never approximates.</summary>
    internal static ProfileV2Conversion FromGlobalTemplate(byte[] bytes,ProfileV2ConversionOptions options)
    {
        if(bytes.LongLength>MaxTemplateBytes)throw Fail("too-large","El template supera el límite de 15 MB.");
        string text=Text(bytes);
        var root=Object(text,"El template");
        if(ProjectHistory.TryParseExport(text) is not null)throw Fail("history-not-supported","Es un historial exportado: crear un perfil desde el historial es otra operación (no forma parte de la conversión).");
        if(root["format"] is not null)throw Fail("format-unknown","Es un perfil, no un Global Template: usa su conversor.");
        string game=root["Game"] is JsonValue g&&g.GetValueKind()==JsonValueKind.String?g.GetValue<string>():throw Fail("recipe-invalid","La receta no declara su juego.");
        string family=game.Equals("ANY",StringComparison.OrdinalIgnoreCase)?Family(options.Family??throw Fail("family-required","La receta sirve para cualquier juego: indica la familia de destino.")):Family(game);
        if(options.Family is {} wanted&&!wanted.Equals(family,StringComparison.OrdinalIgnoreCase))throw Fail("family-incompatible","La receta es de "+family+", no de "+wanted+".");
        return Convert(root,family,"gt-v1",Sha(bytes),options,null);
    }

    /// <summary>Converts a Profile V1 with its existing reader (recipe hash, sections, content rules) and its recipe with the Global Template converter.</summary>
    internal static ProfileV2Conversion FromProfileV1(byte[] bytes,ProfileV2ConversionOptions options)
    {
        if(bytes.LongLength>ShareableProfile.MaxBytes)throw Fail("too-large","El perfil V1 supera el límite de 2 MB.");
        string text=Text(bytes);
        var root=Object(text,"El perfil");
        if(root["format"]?.ToJsonString()!="\""+ShareableProfile.Format+"\"")throw Fail("format-unknown","No es un perfil de Definitive Randomizer.");
        if(root["version"] is not JsonValue v||v.GetValueKind()!=JsonValueKind.Number||!v.TryGetValue(out int version)||version!=ShareableProfile.Version)
            throw Fail("version-unsupported","Solo se convierte la versión 1 del perfil; la versión 2 se lee con su lector.");
        // The recipe hash first: a modified profile is refused before anything is derived from it.
        if(root["recipe"] is not JsonObject recipe||root["recipeSha256"] is not JsonValue sha||sha.GetValueKind()!=JsonValueKind.String||
           !sha.GetValue<string>().Equals(Sha(Encoding.UTF8.GetBytes(recipe.ToJsonString())),StringComparison.OrdinalIgnoreCase))
            throw Fail("recipe-altered","El perfil está dañado o se modificó: la receta no coincide con recipeSha256.");
        ShareableProfile profile;
        try{profile=ShareableProfile.Parse(text);}
        catch(InvalidDataException e){throw Fail("profile-v1-invalid",e.Message);}
        var requires=profile.Sections.ToDictionary(s=>s.Id,s=>s.Requires.ToArray(),StringComparer.Ordinal);
        var result=Convert(JsonNode.Parse(profile.Recipe.ToJson())!.AsObject(),Family(profile.Game),"profile-v1",Sha(bytes),options with {Name=options.Name??profile.Name},
            new V1(requires,profile.Omitted,profile.Partial));
        string? created=ProfileV2.IsUtcText(profile.CreatedUtc)?profile.CreatedUtc:null;
        var d=result.Document;
        d=d with
        {
            Author=profile.Author,Description=profile.Description,
            CreatedUtc=created is not null&&string.CompareOrdinal(created,d.ModifiedUtc)<=0?created:d.CreatedUtc,
            Provenance=d.Provenance with {SourceGenerator=profile.Generator.Length==0?null:profile.Generator,SourceCreatedUtc=profile.CreatedUtc.Length==0?null:profile.CreatedUtc},
        };
        return result with {Document=Seal(d)};
    }

    private sealed record V1(IReadOnlyDictionary<string,string[]> Requires,IReadOnlyList<ProfileOmission> Omitted,bool Partial);

    private static ProfileV2Document Seal(ProfileV2Document d)
    {
        try{var bytes=ProfileV2.Write(d);return ProfileV2.Read(bytes);}
        catch(ProfileV2Exception e){throw Fail(e.Code,"El documento convertido no es válido: "+e.Message);}
    }

    private static ProfileV2Conversion Convert(JsonObject root,string family,string sourceFormat,string sourceSha,ProfileV2ConversionOptions options,V1? v1)
    {
        var (generation,games)=ProfileV2.Platforms["3ds"][family];
        var found=options.Asset is null?[]:LocalAssets(ref root,options.Asset);
        var built=Build(root,family,sourceSha,v1);
        built.Notes.AddRange(found);
        var (template,notes,ops,embedded,seed)=(built.Template,built.Notes,built.Operations,built.Embedded,built.Seed);
        root=built.Root;
        var omitted=built.Omitted;
        // PV1-STRIP-ORDER (P1.4-E): a stored recipe converted directly runs its manual phase in the order it stores, which is what the
        // recipe does. The order of the original history is another thing: without the mark, it may have been grouped by kind before,
        // and it is stated, never rebuilt by guessing.
        if(ManualOrder.RecipeRisk(root) is {} kinds)
        {
            omitted.Add(new("orden-manual","Reproduce la receta almacenada con su fase manual en el orden que guarda; no acredita el orden del historial original de sus operaciones manuales de varios tipos ("+
                kinds+"): pudo agruparse por tipo al exportarse o capturarse con una versión anterior, y no se reconstruye."));
            for(int i=0;i<ops.Count;i++)ops[i]=ops[i] with {Reproduction=new(ProfileOperationRegistry.Min([ops[i].Reproduction.Potential,"rules"]))};
        }
        string now=ProfileV2.Utc(options.UtcNow),name=(options.Name??template.Name).Trim();
        if(name.Length is 0 or >120||name.Any(char.IsControl))throw Fail("name-invalid","El nombre de la receta no es válido para un perfil (1–120 caracteres): indica otro.");
        string? saved=root["SavedUtc"] is JsonValue sv&&sv.GetValueKind()==JsonValueKind.String?sv.GetValue<string>():null;
        string created=saved is not null&&DateTime.TryParse(saved,CultureInfo.InvariantCulture,DateTimeStyles.AdjustToUniversal|DateTimeStyles.AssumeUniversal,out var when)&&
            string.CompareOrdinal(ProfileV2.Utc(when),now)<=0?ProfileV2.Utc(when):now;
        string app0=AppVersion(options);
        var document=new ProfileV2Document(ProfileV2.Format,ProfileV2.Version,Id(sourceSha,"profile"),name,"","",created,now,
            new("Definitive Randomizer",app0),new("3ds",family,generation,games),new(app0,[]),seed,ops.ToArray(),embedded,
            new(omitted.Count==0?"complete":"partial",omitted.Distinct().ToArray()),new("none"),
            new(sourceFormat,sourceSha,null,null,saved is {Length:<=40}?saved:null),[],new("","",""));
        return new(Seal(document),notes);
    }

    /// <summary>
    /// P1.7: the recipe assets without content whose exact file (same name and SHA-256) the caller found next to the imported file are
    /// incorporated, as saving the recipe would do (<see cref="RecipeDependencies.Embed"/>). Any other asset stays a declared dependency.
    /// </summary>
    private static List<string> LocalAssets(ref JsonObject root,Func<string,string,byte[]?> asset)
    {
        var notes=new List<string>();
        root=(JsonObject)root.DeepClone();
        // DT-P1-01: the templates created in the studio that older recipes only keep as «<receta>.assets/<SHA-256>.bin». The copy goes into the
        // operation, as saving the recipe does today (AuthoredTemplate.Embed), and only when it is read back with the recorded SHA-256.
        foreach(var payload in (root["ProgressiveApp"]?["ManualEdits"]?["Operations"] as JsonArray??[]).OfType<JsonObject>()
            .Where(o=>o["Kind"] is JsonValue k&&k.TryGetValue(out string? kind)&&kind=="authored-template").Select(o=>o["Payload"]).OfType<JsonObject>())
        {
            if(payload["Template"] is JsonObject||payload["Asset"]?["Sha256"] is not JsonValue v||!v.TryGetValue(out string? sha)||sha.Length!=64||!sha.All(Uri.IsHexDigit))continue;
            if(asset(sha+".bin",sha) is not {} bytes||AuthoredTemplate.Portable(bytes,sha) is not {} copy)continue;
            payload["Template"]=copy;notes.Add("Se incorporó un template creado desde la carpeta de recursos de la receta (mismo SHA-256).");
        }
        foreach(var entry in (root["Assets"] as JsonArray??[]).OfType<JsonObject>())
        {
            if(ProfileV2Legacy.ContentFields.Any(f=>entry[f] is not null))continue;
            if(entry["FileName"] is not JsonValue n||!n.TryGetValue(out string? name)||entry["Sha256"] is not JsonValue h||!h.TryGetValue(out string? sha)||
               name.Length==0||sha.Length!=64||Path.GetFileName(name)!=name)continue;
            if(asset(name,sha) is not {} bytes||!System.Convert.ToHexString(SHA256.HashData(bytes)).Equals(sha,StringComparison.OrdinalIgnoreCase))continue;
            string? text=null;
            try{text=new UTF8Encoding(false,true).GetString(bytes);}catch(DecoderFallbackException){}
            if(text is not null&&Encoding.UTF8.GetBytes(text).AsSpan().SequenceEqual(bytes))entry["Content"]=text;else entry["ContentBase64"]=System.Convert.ToBase64String(bytes);
            notes.Add("Se incorporó «"+name+"» desde la carpeta del archivo importado (mismo SHA-256).");
        }
        return notes;
    }

    /// <summary>
    /// The operations of a recipe in its shared stream, its embedded contents, the omissions of what a profile cannot carry and the notes.
    /// <paramref name="idSource"/> keys the operation identities (the source bytes for a conversion, the history instance for P1.4-C1).
    /// </summary>
    internal sealed record RecipeBuild(GlobalTemplateDocument Template,JsonObject Root,List<string> Notes,List<ProfileV2Operation> Operations,
        Dictionary<string,ProfileV2Content> Embedded,ProfileV2Seed Seed,List<ProfileV2Omission> Omitted);
    internal static RecipeBuild Build(JsonObject root,string family,string idSource)=>Build(root,family,idSource,null);
    private static RecipeBuild Build(JsonObject root,string family,string sourceSha,V1? v1)
    {
        var (generation,_)=ProfileV2.Platforms["3ds"][family];
        string game=root["Game"]!.GetValue<string>();
        var notes=new List<string>();
        // The recipe must be valid for the engine as it is (sequence, manual operations, unique actions, assets); nothing is repaired.
        GlobalTemplateDocument template;
        try{template=GlobalTemplateDocument.Parse(root.ToJsonString(),family,generation);}
        catch(Exception e)when(e is InvalidDataException or InvalidOperationException or JsonException or FormatException or KeyNotFoundException or NullReferenceException)
        {throw Fail(e.Message.Contains("secuencia",StringComparison.OrdinalIgnoreCase)?"sequence-invalid":"recipe-invalid","La receta no es válida: "+e.Message);}
        // What a profile cannot carry leaves with the same rules as Profile V1, and is stated (never silently).
        List<ProfileOmission> stripped;
        try{stripped=StripPortable(template,notes);if(RecipeSequence.Has(template))RecipeSequence.Reconcile(template);template.Validate(family,generation);}
        catch(InvalidDataException e){throw Fail("recipe-invalid","La receta no es válida: "+e.Message);}
        root=JsonNode.Parse(template.ToJson())!.AsObject();
        try{ShareableProfile.RejectLocalPaths(root,"recipe","\u0000");}
        catch(InvalidDataException e){throw Fail("not-portable",e.Message);}

        var actionRows=root["Actions"]!.AsArray().Select(a=>a!.AsObject()).ToArray();
        var actionIds=actionRows.Select(a=>a["Id"]!.GetValue<string>()).ToArray();
        bool manualSelected=actionIds.Contains(ManualEditTemplate.ActionId,StringComparer.OrdinalIgnoreCase);
        bool real=actionIds.Any(id=>!id.Equals(ManualEditTemplate.ActionId,StringComparison.OrdinalIgnoreCase)&&!id.Equals(RecipeSequence.Marker,StringComparison.OrdinalIgnoreCase));
        var app=root["ProgressiveApp"] as JsonObject;var manual=app?["ManualEdits"] as JsonObject;
        var operations=manualSelected?(manual?["Operations"] as JsonArray??[]).Select(o=>o!.AsObject()).ToArray():[];
        var entries=manualSelected?manual?["Entries"] as JsonArray??[]:[];
        int manualVersion=manual?["Version"] is JsonValue mv&&mv.TryGetValue(out int mvv)?mvv:2;
        var sequence=app?[RecipeSequence.Node] as JsonObject;
        var steps=sequence is null?[new JsonObject{["Kind"]="actions"}]:sequence["Steps"]!.AsArray().Select(s=>s!.AsObject()).ToArray();
        var listed=steps.Where(s=>s["Kind"]!.GetValue<string>()=="operations").SelectMany(s=>s["Keys"]!.AsArray().Select(k=>k!.GetValue<string>())).ToHashSet(StringComparer.Ordinal);
        var byKey=operations.ToDictionary(o=>o["Key"]!.GetValue<string>(),StringComparer.Ordinal);
        // rng.seed seeds the whole run even when the sequence has no step for the recipe's actions: there is no place for its block.
        if(real&&steps.All(s=>s["Kind"]!.GetValue<string>()!="actions"))
            throw Fail("sequence-unrepresentable","La secuencia no tiene paso para las acciones de la receta ("+string.Join(", ",actionIds.Where(id=>!id.Equals(ManualEditTemplate.ActionId,StringComparison.OrdinalIgnoreCase)&&!id.Equals(RecipeSequence.Marker,StringComparison.OrdinalIgnoreCase)))+"): no se reconstruye por aproximación.");

        // The seed of the stream: the X/Y series only for a recipe of Game XY (with rng.seed: fixed), any Int32 per run otherwise.
        var seedRow=actionRows.FirstOrDefault(a=>a["Id"]!.GetValue<string>().Equals(ProfileV2Legacy.SeedAction,StringComparison.OrdinalIgnoreCase));
        ProfileV2Seed seed;
        if(family=="XY"&&game.Equals("XY",StringComparison.OrdinalIgnoreCase))
        {
            if(seedRow is null)seed=new(ProfileV2Legacy.XyScheme,ProfileV2.PerRun);
            else if(ProfileV2Legacy.TryXyValue(seedRow["Parameters"]?["value"],out int value))seed=new(ProfileV2Legacy.XyScheme,ProfileV2.Fixed,value.ToString(CultureInfo.InvariantCulture));
            else throw Fail("seed-invalid","rng.seed de X/Y requiere Parameters.value entero entre 0 y 2147483647: Batch rechaza esta receta y no se convierte otra semilla.");
        }
        else
        {
            seed=new(RngContext.LegacyScheme,ProfileV2.PerRun);
            if(seedRow is not null)notes.Add("rng.seed se conserva en el bloque, pero Batch no la usa fuera de las recetas de X/Y: cada ROM tiene su semilla (legacy-int32 por ejecución).");
        }
        string potential=seed.Policy==ProfileV2.Fixed?"seeded":"rules";

        var embedded=new Dictionary<string,ProfileV2Content>(StringComparer.Ordinal);
        string gameReq="game:"+family.ToLowerInvariant();
        string[] Requires(string? section,params string[] derived)
        {
            var set=new List<string>{gameReq};set.AddRange(derived);
            if(v1 is not null&&section is not null&&v1.Requires.TryGetValue(section,out var declared))set.AddRange(declared);
            var list=set.Distinct(StringComparer.Ordinal).ToArray();
            if(list.FirstOrDefault(r=>!System.Text.RegularExpressions.Regex.IsMatch(r,"^(game|patch|capability):[a-z0-9][a-z0-9.-]*$")) is {} bad)
                throw Fail("requires-unrepresentable","El requisito «"+bad+"» no tiene representación en Profile V2.");
            return list;
        }
        ProfileV2Operation Operation(string what,string type,string title,JsonObject config,string? section,string[] requires,ProfileV2Omission[] omitted,string? dependsOn,ProfileV2CroIntegrity? cro)
        {
            var refs=ExtractContents(config,embedded);
            return new(Id(sourceSha,what),type,type+"@1",Title(title),config,new(ProfileOperationRegistry.RngShared),refs,requires,[],[],[],
                new(omitted.Length==0?"complete":"partial",omitted),new(potential),"",section,cro,dependsOn is null?null:[dependsOn]);
        }

        var ops=new List<ProfileV2Operation>();string? blockId=null;
        for(int s=0;s<steps.Length;s++)
        {
            if(steps[s]["Kind"]!.GetValue<string>()=="operations")
            {
                foreach(var key in steps[s]["Keys"]!.AsArray().Select(k=>k!.GetValue<string>()))ops.Add(Manual(byKey[key],s,ProfileV2Legacy.PhaseSequence,null));
                continue;
            }
            if(real)
            {
                var frame=(JsonObject)root.DeepClone();
                foreach(string key in new[]{"Actions","RandSettings","Assets"})frame.Remove(key);
                var masterBatches=new JsonObject();
                if(frame["ProgressiveApp"] is JsonObject frameApp)
                {
                    if(frameApp["MasterBatches"] is JsonObject batches){masterBatches=(JsonObject)batches.DeepClone();}
                    frameApp.Remove("MasterBatches");frameApp.Remove(RecipeSequence.Node);
                    if(manualSelected&&frameApp["ManualEdits"] is JsonObject frameManual){frameManual.Remove("Operations");frameManual.Remove("Entries");}
                }
                var assets=new JsonArray(root["Assets"]!.AsArray().Select(a=>a!.DeepClone()).ToArray());
                // An asset without its content stays a dependency by name and SHA-256: never resolved here, never replaced by another file.
                var missing=assets.OfType<JsonObject>().Where(a=>ProfileV2Legacy.ContentFields.All(f=>a[f] is null)&&a["FileName"] is not null)
                    .Select(a=>new ProfileV2Omission("dependency:"+a["FileName"],"Asset no incorporado: se necesita el mismo archivo (SHA-256 "+(a["Sha256"]?.GetValue<string>()??"desconocido")+"); nunca se sustituye por otro.")).ToArray();
                var config=new JsonObject
                {
                    ["engine"]=ProfileOperationRegistry.LegacyBlockEngine,["rngSemantics"]=ProfileOperationRegistry.LegacySharedStream,
                    ["actions"]=new JsonArray(actionRows.Where(a=>!a["Id"]!.GetValue<string>().Equals(RecipeSequence.Marker,StringComparison.OrdinalIgnoreCase))
                        .Select(a=>(JsonNode)new JsonObject{["id"]=a["Id"]!.DeepClone(),["parameters"]=a["Parameters"]!.DeepClone()}).ToArray()),
                    ["randSettings"]=root["RandSettings"]!.DeepClone(),["masterBatches"]=masterBatches,["recipe"]=frame,["assets"]=assets,["step"]=s,
                };
                var derived=UsumMintItemPolicy.Read(template)?new[]{MintPatch}:[];
                var sections=v1?.Requires.Keys.Where(k=>k.StartsWith("actions/",StringComparison.Ordinal)||k.StartsWith("options/",StringComparison.Ordinal)).ToArray()??[];
                var requires=sections.SelectMany(k=>Requires(k)).Concat(Requires(null,derived)).Distinct(StringComparer.Ordinal).ToArray();
                var block=Operation("block",ProfileOperationRegistry.LegacyBlock,"Global Template: "+template.Name,config,null,requires,missing,null,null);
                ops.Add(block);blockId=block.Id;
            }
            if(entries.Count>0)
                ops.Add(Operation("values",ProfileOperationRegistry.LegacyValues,"Valores exactos de Pokémon",new JsonObject
                {
                    ["engine"]=ProfileOperationRegistry.LegacyBlockEngine,["step"]=s,["phase"]=ProfileV2Legacy.PhaseBase,["manualVersion"]=manualVersion,["entries"]=entries.DeepClone(),
                },"manual.personal-fields",Requires("manual/personal-fields"),[],blockId,null));
            foreach(var op in operations.Where(o=>!listed.Contains(o["Key"]!.GetValue<string>())))ops.Add(Manual(op,s,ProfileV2Legacy.PhaseBase,blockId));
        }
        ProfileV2Operation Manual(JsonObject op,int step,string phase,string? dependsOn)
        {
            string kind=op["Kind"]!.GetValue<string>(),key=op["Key"]!.GetValue<string>();
            ProfileV2CroIntegrity? cro;
            try{cro=CroPreventiveIntegrity.Recorded(op["Payload"]!.AsObject())==CroIntegrityMode.Preventive?new(ProfileV2.CroScheme,CroPreventiveIntegrity.Preventive):null;}
            catch(InvalidDataException e){throw Fail("cro-invalid",e.Message);}
            string section="manual."+kind;
            var config=new JsonObject{["engine"]=ProfileOperationRegistry.LegacyBlockEngine,["step"]=step,["phase"]=phase,["manualVersion"]=manualVersion,["operation"]=op.DeepClone()};
            return Operation("op:"+key,ProfileOperationRegistry.LegacyManual,kind+" · "+(op["Target"]?.GetValue<string>()??key),config,
                ProfileV2.IsSectionName(section)?section:null,Requires("manual/"+kind,kind=="playercaps"?[CapsPatch]:[]),[],dependsOn,cro);
        }
        if(ops.Count==0)throw Fail("empty-recipe","La receta no contiene acciones del motor ni operaciones que convertir.");
        if(!real)NoBlockFrame(root,manualSelected,notes);
        if(!manualSelected&&manual?["Operations"] is JsonArray {Count:>0})notes.Add("La receta no selecciona manual-edits.apply: sus operaciones manuales no se ejecutan y se conservan como datos inertes de la receta.");

        var omitted=stripped.Select(o=>new ProfileV2Omission(o.What+" ("+o.Count.ToString(CultureInfo.InvariantCulture)+")",o.Reason)).ToList();
        if(v1 is not null)
        {
            foreach(var o in v1.Omitted)omitted.Add(new(o.What+" ("+o.Count.ToString(CultureInfo.InvariantCulture)+")",o.Reason.Length==0?"Omitido por el perfil V1.":o.Reason));
            if(v1.Partial&&omitted.Count==0)omitted.Add(new("profile-v1","El perfil V1 se declaraba parcial."));
        }
        return new(template,root,notes,ops,embedded,seed,omitted);
    }

    /// <summary>
    /// What a profile cannot carry leaves with the rules of Profile V1 (game text, resources, templates without their content, Batch
    /// snapshots without their CSV), each stated as an omission. Unlike the V1 exporter, the order of the manual operations is kept:
    /// it is the order of their manual phase.
    /// </summary>
    private static List<ProfileOmission> StripPortable(GlobalTemplateDocument recipe,List<string> notes)
    {
        var omitted=new List<ProfileOmission>();
        if(recipe.Section("ProgressiveApp") is not JsonObject native)return omitted;
        if(native.Remove("Profile"))notes.Add("Se retiró ProgressiveApp.Profile (procedencia de una selección de perfil V1): no forma parte de la receta ejecutable.");
        var counts=new Dictionary<(string What,string Reason),int>();
        void Omit(string what,string reason)=>counts[(what,reason)]=counts.GetValueOrDefault((what,reason))+1;
        if(native["ManualEdits"] is JsonObject manual)
        {
            var kept=new JsonArray();bool ordered=ManualOrder.Accredited(manual);
            foreach(var op in (manual["Operations"] as JsonArray??[]).OfType<JsonObject>())
            {
                string kind=op["Kind"]?.GetValue<string>()??"";
                if(!ShareableProfile.ShareableOperations.Contains(kind))
                {Omit(kind,kind=="resources"?"Recursos reemplazados: contienen datos del juego o archivos propios y no se comparten.":"Operación no compartible en un perfil.");continue;}
                if(kind=="exact-overrides"&&!(op["Payload"]?["Entries"] is JsonArray e&&e.All(x=>x?["Kind"]?.GetValue<string>()=="personal")))
                {Omit("text","Textos editados: incluyen texto del juego.");continue;}
                var copy=(JsonObject)op.DeepClone();
                if(kind=="authored-template")
                {
                    if(copy["Payload"]?["Template"] is not JsonObject){Omit(kind,"Templates creados cuyo contenido no está incorporado.");continue;}
                    (copy["Payload"]!["Asset"] as JsonObject)?.Remove("Directory");
                }
                kept.Add(copy);
            }
            var entries=manual["Entries"] as JsonArray??[];
            var personal=new JsonArray(entries.Where(e=>e?["Kind"]?.GetValue<string>()=="personal").Select(e=>e!.DeepClone()).ToArray());
            for(int i=personal.Count;i<entries.Count;i++)Omit("text","Textos editados: incluyen texto del juego.");
            manual["Operations"]=kept;manual["Entries"]=personal;
            // A mark that did not match leaves: after the filter it could match by accident and accredit an order nobody recorded.
            ManualOrder.Set(manual,ordered);
            if(kept.Count==0&&personal.Count==0)native.Remove("ManualEdits");
        }
        if(native["MasterBatches"] is JsonObject batches)
        {
            foreach(var (module,node) in batches.ToArray())
            {
                if(node is not JsonObject snapshot||snapshot["Settings"] is not JsonObject settings||settings["TemplatePath"]?.GetValue<string>() is not {} path)continue;
                if(snapshot["Template"] is JsonObject){settings["TemplatePath"]=Path.GetFileName(path);continue;}
                batches.Remove(module);
                string id=snapshot["ActionId"]?.GetValue<string>()??"";
                if(NativeMasterBatchBridge.Selected(recipe,module))
                {
                    recipe.SelectActions(recipe.Actions.Where(a=>!a.Equals(id,StringComparison.OrdinalIgnoreCase)).ToHashSet(StringComparer.OrdinalIgnoreCase));
                    Omit(id,"Su CSV no está incorporado en la receta: vuelve a elegirlo en Batch y guarda la configuración.");
                }
                else notes.Add("Se retiró la instantánea de Batch «"+module+"», que ninguna acción usa y nombra un archivo local.");
            }
            if(batches.Count==0)native.Remove("MasterBatches");
        }
        if(native["HistoryCoverage"]?["Notes"] is JsonArray {Count:>0} historical)
            omitted.Add(new("historial",historical.Count,"Aplicaciones del historial que la receta no reproduce; el detalle está en la receta."));
        omitted.AddRange(counts.Select(c=>new ProfileOmission(c.Key.What,c.Value,c.Key.Reason)));
        recipe.SetSection("ProgressiveApp",native);
        if(native["ManualEdits"] is null)
            recipe.SelectActions(recipe.Actions.Where(id=>!id.Equals(ManualEditTemplate.ActionId,StringComparison.OrdinalIgnoreCase)).ToHashSet(StringComparer.OrdinalIgnoreCase));
        return omitted;
    }

    /// <summary>Without engine actions there is no block: the rest of the recipe must be the empty frame, or the conversion would lose settings.</summary>
    private static void NoBlockFrame(JsonObject root,bool manualSelected,List<string> notes)
    {
        foreach(var (key,value) in root)
        {
            if(!FrameKeys.Contains(key,StringComparer.Ordinal))throw Fail("legacy-settings-without-actions","La receta no tiene acciones del motor pero declara «"+key+"».");
            bool empty=key switch{"RandSettings" or "Assets"=>value is JsonArray{Count:0},"Trainer" or "Wild" or "LevelCaps"=>value is null,_=>true};
            if(!empty)throw Fail("legacy-settings-without-actions","La receta no tiene acciones del motor pero configura «"+key+"».");
        }
        // NativeOnly is the mark NativeRecipeCompletion leaves on a complete native recipe: a boolean, no settings of its own.
        if(root["ProgressiveApp"] is JsonObject app)foreach(var (key,value) in app)
            if(!FrameApp.Contains(key,StringComparer.Ordinal)||key=="NativeOnly"&&!(value is JsonValue b&&b.GetValueKind() is JsonValueKind.True or JsonValueKind.False))
                throw Fail("legacy-settings-without-actions","La receta no tiene acciones del motor pero configura ProgressiveApp."+key+".");
        if(root["ProgressiveApp"]?["ManualEdits"] is JsonObject manual)foreach(var (key,value) in manual)
            if(key is not ("Version" or "Game" or "Generation" or "Operations" or "Entries" or ManualOrder.Node)&&!(key=="MissingHistoryPayloads"&&value is JsonArray{Count:0}))
                throw Fail("legacy-settings-without-actions","Las modificaciones manuales declaran «"+key+"», que no tiene representación sin el bloque.");
        if(!manualSelected)throw Fail("empty-recipe","La receta no contiene acciones del motor ni operaciones que convertir.");
        foreach(var (key,why) in new[]{("SavedUtc","se conserva en la procedencia"),("ActionCoverageVersion","metadato de la receta"),("PartialSnapshot","marca de creación desde el historial"),("NativeOnly","marca de receta nativa completa"),("HistoryCoverage","sus notas pasan a las omisiones")})
            if(root[key] is not null||root["ProgressiveApp"]?[key] is not null)notes.Add("Sin bloque del motor, «"+key+"» no se guarda en la receta ("+why+").");
    }

    /// <summary>
    /// Moves every content field (<see cref="ProfileV2Legacy.ContentFields"/>) of a configuration into the document's embedded contents,
    /// keyed by the SHA-256 of its bytes (identical contents are stored once; operations are never deduplicated), and leaves a reference.
    /// A content whose sibling <c>Sha256</c> (or <c>Source.Sha256</c>) disagrees is refused: it was altered.
    /// </summary>
    private static string[] ExtractContents(JsonNode? node,Dictionary<string,ProfileV2Content> embedded)
    {
        var found=new List<string>();
        void Walk(JsonNode? n)
        {
            switch(n)
            {
                case JsonObject o:
                    foreach(var field in ProfileV2Legacy.ContentFields)
                    {
                        if(o[field] is not JsonValue v||v.GetValueKind()!=JsonValueKind.String)continue;
                        string text=v.GetValue<string>();byte[] bytes;
                        if(ProfileV2Legacy.IsBase64Field(field))
                            try{bytes=System.Convert.FromBase64String(text);}catch(FormatException){throw Fail("content-invalid","Contenido "+field+" que no es Base64 válido.");}
                        else bytes=Encoding.UTF8.GetBytes(text);
                        string sha=Sha(bytes);
                        foreach(var declared in new[]{o["Sha256"],o["Source"]?["Sha256"]})
                            if(declared is JsonValue d&&d.GetValueKind()==JsonValueKind.String&&!d.GetValue<string>().Equals(sha,StringComparison.OrdinalIgnoreCase))
                                throw Fail("content-altered","El contenido incorporado de "+(o["FileName"]??o["Source"]?["FileName"])+" no coincide con su SHA-256.");
                        if(!embedded.ContainsKey(sha))
                        {
                            string name=(o["FileName"]??o["Source"]?["FileName"])?.GetValue<string>()??"";
                            string media=field.StartsWith("Csv",StringComparison.Ordinal)||field.StartsWith("TemplateCSV",StringComparison.Ordinal)||name.EndsWith(".csv",StringComparison.OrdinalIgnoreCase)?"text/csv":
                                name.EndsWith(".json",StringComparison.OrdinalIgnoreCase)?"application/json":"text/plain";
                            embedded[sha]=ProfileV2Legacy.AsText(bytes) is {} t?new(media,t):new(media,System.Convert.ToBase64String(bytes),ProfileV2.Base64);
                        }
                        o[field]=new JsonObject{[ProfileV2Legacy.ReferenceKey]=sha};found.Add(sha);
                    }
                    foreach(var (key,value) in o.ToArray())if(!ProfileV2Legacy.ContentFields.Contains(key))Walk(value);
                    break;
                case JsonArray a:foreach(var item in a)Walk(item);break;
            }
        }
        Walk(node);
        return found.Distinct(StringComparer.Ordinal).ToArray();
    }

    // ---- Profile V2 → Global Template v1 -------------------------------------------------------------------------

    /// <summary>
    /// The requirements a legacy operation's recipe enforces by itself when the engine runs it: its game, the Player Level Caps installer
    /// of a <c>playercaps</c> manual operation, and the mint policy of the block (it refuses to run without the patch). Any other
    /// requirement is not guaranteed by Global Template v1 (export refuses it; the runner checks it or blocks).
    /// </summary>
    internal static IReadOnlySet<string> EngineRequirements(ProfileV2Operation op,bool isBlock,GlobalTemplateDocument exported,string family)
    {
        var enforced=new HashSet<string>(StringComparer.Ordinal){"game:"+family.ToLowerInvariant()};
        if(op.Type==ProfileOperationRegistry.LegacyManual&&op.Config["operation"]?["Kind"]?.GetValue<string>()=="playercaps")enforced.Add(CapsPatch);
        if(isBlock&&UsumMintItemPolicy.Read(exported))enforced.Add(MintPatch);
        return enforced;
    }

    /// <summary>
    /// The Global Template v1 of a profile, only when it says exactly the same: a legacy stream, one block at most, the manual phases in their
    /// steps, the same seed, the same contents and CRO/CRR modes. Anything else is refused with the reason; nothing is dropped or degraded.
    /// </summary>
    internal static string ToGlobalTemplate(ProfileV2Document d)
    {
        ProfileV2.Validate(d,ProfileOperationRegistry.Default);
        if(!ProfileV2Legacy.IsLegacyStream(d.Seed))
            throw Fail("export-not-representable","Global Template v1 no tiene semillas por operación (dr-seed-1): el perfil no es representable sin cambiar su reproducción.");
        var block=d.Operations.SingleOrDefault(o=>o.Type==ProfileOperationRegistry.LegacyBlock);
        string family=d.Target.Family,gameReq="game:"+family.ToLowerInvariant();
        // A recipe v1 runs on every game of its family: a profile restricted to some of them is not representable.
        if(!d.Target.Games.SequenceEqual(ProfileV2.Platforms[d.Target.Platform][family].Games))
            throw Fail("export-not-representable","Global Template v1 no distingue juegos dentro de "+family+": el perfil se limita a "+string.Join(", ",d.Target.Games)+".");
        // Coverage travels only where the recipe itself states it: notes of the history (HistoryCoverage) and assets without content.
        var notes=block?.Config["recipe"]?["ProgressiveApp"]?["HistoryCoverage"]?["Notes"] as JsonArray;
        // P1.4-E: the unaccredited manual order of a directly converted recipe is stated by the recipe itself (no mark, several kinds):
        // its export states it again when converted, so it is representable only while the exported recipe still shows it.
        bool? unordered=null;
        bool StillUnordered()=>unordered??=ManualOrder.RecipeRisk(JsonNode.Parse(Recipe(d,d.Operations).Json)!.AsObject()) is not null;
        foreach(var o in d.Coverage.Omitted)
            if(!(o.What=="orden-manual"&&StillUnordered())&&
               !(o.What=="historial ("+(notes?.Count??0).ToString(CultureInfo.InvariantCulture)+")"&&notes is {Count:>0})&&!d.Operations.Any(op=>op.Coverage.Omitted.Contains(o)))
                throw Fail("export-not-representable","Global Template v1 no puede declarar la omisión «"+o.What+"»: la receta parecería completa.");
        foreach(var op in d.Operations)
            foreach(var o in op.Coverage.Omitted)
                if(!(op==block&&o.What.StartsWith("dependency:",StringComparison.Ordinal)&&block.Config["assets"]!.AsArray().OfType<JsonObject>()
                       .Any(a=>"dependency:"+a["FileName"]==o.What&&ProfileV2Legacy.ContentFields.All(f=>a[f] is null))))
                    throw Fail("export-not-representable","Global Template v1 no puede declarar la omisión «"+o.What+"» de "+op.Title+".");
        var (json,exported)=Recipe(d,d.Operations);
        // Requirements: exactly those the recipe itself enforces when it runs (its game; the Player Level Caps installer; the mint
        // policy, which refuses to run without the patch). Any other one would be lost: refused, never relaxed.
        foreach(var op in d.Operations)
        {
            var enforced=EngineRequirements(op,op==block,exported,family);
            if(!enforced.SetEquals(op.Requires))
                throw Fail("export-not-representable","Global Template v1 no garantiza los requisitos de "+op.Title+" ("+string.Join(", ",op.Requires)+"); aplicaría "+string.Join(", ",enforced)+".");
        }
        return json;
    }

    /// <summary>
    /// The Global Template v1 recipe that runs one legacy stream: the whole document of a converted recipe, or the consecutive operations
    /// of one embedded stream (P1.4-C2 runner). Contents are restored with their bytes, the manual phase in its effective order and the
    /// sequence only when there are phases outside the block's. It checks what the engine needs, not what an export may declare.
    /// </summary>
    internal static (string Json,GlobalTemplateDocument Template) Recipe(ProfileV2Document d,IReadOnlyList<ProfileV2Operation> operations)
    {
        string family=d.Target.Family;
        var block=operations.SingleOrDefault(o=>o.Type==ProfileOperationRegistry.LegacyBlock);
        JsonNode Restore(JsonNode node)
        {
            var copy=node.DeepClone();
            void Walk(JsonNode? n)
            {
                if(n is JsonObject o)
                {
                    foreach(var (key,value) in o.ToArray())
                    {
                        if(ProfileV2Legacy.ContentReference(value as JsonObject) is {} sha)
                        {
                            byte[] bytes=ProfileV2Legacy.Bytes(d.Embedded[sha]);
                            o[key]=ProfileV2Legacy.IsBase64Field(key)?System.Convert.ToBase64String(bytes):
                                ProfileV2Legacy.AsText(bytes)??throw Fail("export-not-representable","El contenido "+sha[..12]+"… no es texto y "+key+" solo admite texto.");
                        }
                        else Walk(value);
                    }
                }
                else if(n is JsonArray a)foreach(var item in a)Walk(item);
            }
            Walk(copy);return copy;
        }
        // Every configuration is restored whole: a content reference may sit at any depth (parameters, RandSettings, entries…).
        var blockConfig=block is null?null:(JsonObject)Restore(block.Config);
        var root=blockConfig is null?new JsonObject
        {
            // Without a block the recipe is of its family (manual edits refuse Game ANY): in X/Y the reader has already required xy-v1.
            ["Version"]=1,["ActionCoverageVersion"]=8,["Name"]=d.Name,["Game"]=family,["Generation"]=d.Target.Generation,["SavedUtc"]=d.ModifiedUtc,
            ["RandSettings"]=new JsonArray(),["Trainer"]=null,["Wild"]=null,["LevelCaps"]=null,
        }:(JsonObject)blockConfig["recipe"]!.DeepClone();
        var actions=new JsonArray((blockConfig?["actions"]!.AsArray()??[]).Select(a=>(JsonNode)new JsonObject{["Id"]=a!["id"]!.DeepClone(),["Parameters"]=a["parameters"]!.DeepClone()}).ToArray());
        root["RandSettings"]=blockConfig?["randSettings"]!.DeepClone()??new JsonArray();
        root["Assets"]=blockConfig?["assets"]!.DeepClone()??new JsonArray();
        var app=root["ProgressiveApp"] as JsonObject;
        if(blockConfig?["masterBatches"] is JsonObject {Count:>0} batches)(app??=new())["MasterBatches"]=batches.DeepClone();
        var manualOps=operations.Where(o=>o.Type!=ProfileOperationRegistry.LegacyBlock).ToArray();
        if(manualOps.Length>0)
        {
            app??=new();
            int version=manualOps[0].Config["manualVersion"]!.GetValue<int>();
            var manual=app["ManualEdits"] as JsonObject??new JsonObject{["Version"]=version,["Game"]=family,["Generation"]=d.Target.Generation,["MissingHistoryPayloads"]=new JsonArray()};
            bool Base(ProfileV2Operation o)=>o.Config["phase"]!.GetValue<string>()==ProfileV2Legacy.PhaseBase;
            manual["Operations"]=new JsonArray(manualOps.Where(o=>o.Type==ProfileOperationRegistry.LegacyManual).OrderBy(o=>Base(o)?0:1)
                .Select(o=>Restore(o.Config["operation"]!)).ToArray());
            manual["Entries"]=manualOps.FirstOrDefault(o=>o.Type==ProfileOperationRegistry.LegacyValues) is {} values?Restore(values.Config)["entries"]!.DeepClone():new JsonArray();
            app["ManualEdits"]=manual;
            if(!actions.Any(a=>a!["Id"]!.GetValue<string>().Equals(ManualEditTemplate.ActionId,StringComparison.OrdinalIgnoreCase)))
                actions.Add(new JsonObject{["Id"]=ManualEditTemplate.ActionId,["Parameters"]=new JsonObject()});
            // A sequence exists only when the original order had phases outside the block's own manual phase.
            if(manualOps.Any(o=>!Base(o)))
            {
                var steps=new JsonArray();
                foreach(var group in operations.GroupBy(o=>o.Config["step"]!.GetValue<int>()))
                {
                    if(group.Any(o=>o.Type==ProfileOperationRegistry.LegacyBlock||Base(o)))steps.Add(new JsonObject{["Kind"]="actions"});
                    else steps.Add(new JsonObject{["Kind"]="operations",["Keys"]=new JsonArray(group.Select(o=>(JsonNode)o.Config["operation"]!["Key"]!.DeepClone()).ToArray())});
                }
                app[RecipeSequence.Node]=new JsonObject{["Version"]=RecipeSequence.Version,["Steps"]=steps};
                actions.Add(new JsonObject{["Id"]=RecipeSequence.Marker,["Parameters"]=new JsonObject()});
            }
        }
        root["Actions"]=actions;
        if(app is not null)root["ProgressiveApp"]=app;
        // No internal reference of Profile V2 may survive in a recipe v1.
        if(ProfileV2Legacy.References(root).FirstOrDefault() is {} left)
            throw Fail("export-not-representable","La receta conservaría una referencia interna sin resolver ("+left[..Math.Min(12,left.Length)]+"…).");
        string json=root.ToJsonString(new JsonSerializerOptions{WriteIndented=true});
        GlobalTemplateDocument exported;
        try{exported=GlobalTemplateDocument.Parse(json,family,d.Target.Generation);}
        catch(Exception e)when(e is InvalidDataException or InvalidOperationException or JsonException or FormatException or KeyNotFoundException or NullReferenceException)
        {throw Fail("export-not-representable","La receta resultante no sería válida: "+e.Message);}
        return (json,exported);
    }
}
