using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using pk3DS.Core.Randomizers;

namespace ThreeDS.Progressive.Services;

// Profile V2 document (docs/contracts/PROFILE_V2.md). Every object is closed: an unknown property is rejected. Optional values are
// written only when present, so an explicit null and an absent property mean the same and hash the same.
internal sealed record ProfileV2Generator(string Name,string Version,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string? Commit=null);
internal sealed record ProfileV2Target(string Platform,string Family,int Generation,string[] Games);
internal sealed record ProfileV2Compatibility(string MinApp,Dictionary<string,int> Algorithms);
/// <summary>
/// Seed policy of the profile: <c>fixed</c> carries its master; <c>per-run</c> never does (each run supplies one). <c>dr-seed-1</c> is the
/// scheme of new profiles. <c>xy-v1</c> and <c>legacy-int32</c> describe the single shared stream of a converted Global Template
/// (P1.4-B): see <see cref="ProfileV2Legacy"/>.
/// </summary>
internal sealed record ProfileV2Seed(string Scheme,string Policy,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string? Master=null);
/// <summary>
/// <c>none</c>: no randomness. <c>derived</c>: <c>s_op = Derive(S_rom, "op", id)</c> from the run master. <c>explicit</c>: a recorded seed
/// (<see cref="HistoryRngRecord"/>, the same record the history stores), reproduced whatever the profile's master is. <c>shared</c>: the
/// operation consumes a legacy shared stream: the whole document's in a converted recipe (<c>xy-v1</c> or <c>legacy-int32</c> profiles), or,
/// in a <c>dr-seed-1</c> profile (P1.4-C1), the embedded stream it names with <see cref="Stream"/>.
/// </summary>
internal sealed record ProfileV2Rng(string Mode,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] HistoryRngRecord? Seed=null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string? Stream=null);
/// <summary>
/// An embedded legacy stream of a <c>dr-seed-1</c> profile (P1.4-C1, <c>streams</c> version 1): one Global Template application of the
/// history with its recorded seed (<c>legacy-int32</c>, reproduced with <see cref="RngContext.Reproduce"/>). Its operations are consecutive,
/// use <c>rng.mode: shared</c> with this identity and keep one shared flow, as in the application they come from. <see cref="RecipeSha256"/>
/// is the SHA-256 of the recipe the history embedded.
/// </summary>
internal sealed record ProfileV2Stream(string Id,int Version,string Engine,string Semantics,HistoryRngRecord Seed,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string? RecipeSha256=null);
internal sealed record ProfileV2Omission(string What,string Reason);
internal sealed record ProfileV2Coverage(string Level,ProfileV2Omission[] Omitted);
/// <summary>Potential capacity only. A document never credits a reproduction: see <see cref="ProfileV2Verification"/>.</summary>
internal sealed record ProfileV2Reproduction(string Potential);
/// <summary>Reserved CRO/CRR integrity mode of an operation (INTEG-CRO-04): <c>legacy</c> or <c>preventive</c>. Its executor arrives in P1.4-D.</summary>
internal sealed record ProfileV2CroIntegrity(string Scheme,string Mode);
/// <summary>
/// Embedded content, keyed by the SHA-256 of its bytes. Without <see cref="Encoding"/> the bytes are the UTF-8 of <see cref="Text"/>;
/// with <c>base64</c> (P1.4-B) <see cref="Text"/> is their canonical Base64, only for bytes that are not valid UTF-8 text.
/// </summary>
internal sealed record ProfileV2Content(string MediaType,string Text,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string? Encoding=null);
/// <summary>Where the document comes from. <see cref="SourceGenerator"/> and <see cref="SourceCreatedUtc"/> keep, verbatim, what a converted format declared.</summary>
internal sealed record ProfileV2Provenance(string SourceFormat,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string? SourceSha256=null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string? DuplicatedFrom=null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string? SourceGenerator=null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string? SourceCreatedUtc=null);
/// <summary>
/// A claimed comparison of a run's outputs (manifest SHA-256 of RomFS/ExeFS, closed exclusion list). It is evidence to check again,
/// never a credit: reading a document never makes a reproduction verified.
/// </summary>
internal sealed record ProfileV2Verification(string Level,string Exclusions,string OperationsSha256,string Master,int Rom,
    string InputManifestSha256,string OutputManifestSha256,string VerifiedUtc);
internal sealed record ProfileV2Integrity(string Canonical,string OperationsSha256,string DocumentSha256);
/// <summary>
/// One operation. <see cref="Id"/> is its derivation identity (<c>OperationId</c>): stable when its configuration is edited, when it is
/// moved and when the profile is duplicated. Application and instance identities belong to the history, never to the profile.
/// </summary>
internal sealed record ProfileV2Operation(string Id,string Type,string Algo,string Title,JsonObject Config,ProfileV2Rng Rng,string[] Embedded,
    string[] Requires,string[] After,string[] Conflicts,HistoryReference[] Preconditions,ProfileV2Coverage Coverage,ProfileV2Reproduction Reproduction,
    string Fingerprint,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string? Section=null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] ProfileV2CroIntegrity? Cro=null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string[]? DependsOn=null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] HistoryReference[]? Inputs=null);
internal sealed record ProfileV2Document(string Format,int Version,string Id,string Name,string Author,string Description,string CreatedUtc,string ModifiedUtc,
    ProfileV2Generator Generator,ProfileV2Target Target,ProfileV2Compatibility Compatibility,ProfileV2Seed Seed,ProfileV2Operation[] Operations,
    Dictionary<string,ProfileV2Content> Embedded,ProfileV2Coverage Coverage,ProfileV2Reproduction Reproduction,ProfileV2Provenance Provenance,
    ProfileV2Verification[] Verifications,ProfileV2Integrity Integrity,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] ProfileV2Stream[]? Streams=null);

internal sealed class ProfileV2Exception(string code,string message):IOException(message)
{
    internal string Code=>code;
}

/// <summary>The five separate answers about an operation. Nothing here is ever «verified» from a document.</summary>
internal sealed record ProfileV2OperationStatus(bool Known,bool ConfigValid,bool Executable,string Potential,bool Verified);

/// <summary>
/// Strict reader and writer of Profile V2. Pure: they read and write bytes or the one file named, never a project. Reading never
/// creates identities or seeds, never repairs and never drops content; every derived value and hash is recomputed and compared.
/// </summary>
internal static class ProfileV2
{
    internal const string Format=ShareableProfile.Format,Extension=ShareableProfile.Extension,Canonical=HistoryCanonical.Json,CroScheme="cro-integrity-1";
    internal const int Version=2;
    internal const int MaxBytes=4*1024*1024;
    internal const string Fixed="fixed",PerRun="per-run",XySeed=ProfileV2Legacy.XyScheme,LegacySeed=RngContext.LegacyScheme,Base64="base64";
    internal static readonly IReadOnlySet<string> Sources=new HashSet<string>(StringComparer.Ordinal){"profile-v2","history-v3","gt-v1","profile-v1","swsh-global-v1","nds-global-v1","bdsp-global-v1","rom-analysis"};
    internal static readonly IReadOnlySet<string> MediaTypes=new HashSet<string>(StringComparer.Ordinal){"text/csv","text/plain","application/json"};
    /// <summary>Platforms this version reads. The model is platform-neutral; DS: one family per game with its nds.* operations. Switch (SWSH-009): Sword/Shield with its nx.* operations.</summary>
    internal static readonly IReadOnlyDictionary<string,IReadOnlyDictionary<string,(int Generation,string[] Games)>> Platforms=
        new Dictionary<string,IReadOnlyDictionary<string,(int,string[])>>
        {
            ["3ds"]=new Dictionary<string,(int,string[])>{["XY"]=(6,["X","Y"]),["ORAS"]=(6,["OR","AS"]),["SM"]=(7,["S","M"]),["USUM"]=(7,["US","UM"])},
            // One family per DS game: entries, texts and tables do not match between them.
            ["nds"]=new Dictionary<string,(int,string[])>{["D"]=(4,["D"]),["PT"]=(4,["PT"]),["HG"]=(4,["HG"]),["B"]=(5,["B"]),["W"]=(5,["W"]),["W2"]=(5,["W2"]),["BB2"]=(5,["BB2"]),["P"]=(4,["P"]),["SS"]=(4,["SS"]),["B2"]=(5,["B2"])},
            ["switch"]=new Dictionary<string,(int,string[])>{["SWSH"]=(8,["SW","SH"]),["BDSP"]=(8,["BD","SP"])},
        };
    // Closed list of configuration keys that would carry game content or a local path. Matched by key, at any depth, never by value text.
    private static readonly HashSet<string> ContentKeys=new(StringComparer.OrdinalIgnoreCase){"contentBase64","bytes","blob","restoreBlob","originalBytes"};
    private static readonly HashSet<string> AbsoluteKeys=new(StringComparer.OrdinalIgnoreCase){"projectRoot","romPath","outputPath","fullPath"};
    private static readonly HashSet<string> PathKeys=new(StringComparer.OrdinalIgnoreCase){"path","file","filePath","sourcePath"};
    private static readonly Regex Requirement=new("^(game|patch|capability):[a-z0-9][a-z0-9.-]*$",RegexOptions.CultureInvariant);
    private static readonly Regex SectionName=new("^[a-z0-9][a-z0-9.-]{0,63}$",RegexOptions.CultureInvariant);
    private static readonly Regex Commit=new("^[0-9a-f]{7,40}$",RegexOptions.CultureInvariant);
    private static readonly UTF8Encoding Utf8=new(false,true);

    internal static readonly JsonSerializerOptions Options=new()
    {
        PropertyNamingPolicy=JsonNamingPolicy.CamelCase,UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,
        RespectNullableAnnotations=true,RespectRequiredConstructorParameters=true,MaxDepth=64,WriteIndented=true,
    };

    // ---- reading ---------------------------------------------------------------------------------------------------

    internal static ProfileV2Document Load(string path,ProfileOperationRegistry? registry=null)
    {
        if(new FileInfo(path).Length>MaxBytes)throw TooLarge(new FileInfo(path).Length);
        return Read(File.ReadAllBytes(path),registry);
    }

    internal static ProfileV2Document Read(byte[] bytes,ProfileOperationRegistry? registry=null)
    {
        if(bytes.LongLength>MaxBytes)throw TooLarge(bytes.LongLength);
        ReadOnlyMemory<byte> data=bytes.AsMemory(bytes.Length>=3&&bytes[0]==0xEF&&bytes[1]==0xBB&&bytes[2]==0xBF?3:0);
        try
        {
            using var parsed=JsonDocument.Parse(data,new JsonDocumentOptions{MaxDepth=64});
            if(HistoryExtensionFile.HasDuplicates(parsed.RootElement))throw Fail("duplicate-property","El perfil repite una propiedad JSON.");
            if(parsed.RootElement.ValueKind!=JsonValueKind.Object)throw Fail("json-invalid","El perfil no es un objeto JSON.");
            var root=parsed.RootElement;
            if(!root.TryGetProperty("format",out var f)||f.ValueKind!=JsonValueKind.String||f.GetString()!=Format)throw Fail("format-unknown","No es un perfil de Definitive Randomizer.");
            if(!root.TryGetProperty("version",out var v)||v.ValueKind!=JsonValueKind.Number||!v.TryGetInt32(out int version))throw Fail("version-unsupported","Versión de perfil no válida.");
            if(version!=Version)throw Fail("version-unsupported",version==ShareableProfile.Version?"Perfil versión 1: se importa con su conversor, no con el lector V2.":
                $"Perfil versión {version.ToString(CultureInfo.InvariantCulture)}: esta versión solo lee la versión 2.");
        }
        catch(JsonException){throw Fail("json-invalid","El perfil no es JSON válido.");}
        ProfileV2Document? document;
        try{document=JsonSerializer.Deserialize<ProfileV2Document>(data.Span,Options);}
        catch(Exception e)when(e is JsonException or NotSupportedException or InvalidOperationException or ArgumentException)
        {throw Fail("schema","El perfil no cumple el esquema: "+e.Message);}
        if(document is null)throw Fail("schema","Perfil vacío.");
        VerifyIntegrity(document);
        Validate(document,registry??ProfileOperationRegistry.Default);
        return document;
    }

    // ---- writing ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// Computes the derived values (fingerprints, algorithm summary, coverage level, potential, integrity) from the content. It never
    /// changes identities, seeds, order or content: duplicated or invalid content is left for <see cref="Validate"/> to reject.
    /// </summary>
    internal static ProfileV2Document Seal(ProfileV2Document d)
    {
        var operations=d.Operations.Select(op=>op with {Fingerprint=Fingerprint(op)}).ToArray();
        var algorithms=new Dictionary<string,int>(StringComparer.Ordinal);
        foreach(var (type,version) in operations.Select(o=>(o.Type,AlgoVersion(o))).Where(x=>x.Item2>0).OrderBy(x=>x.Type,StringComparer.Ordinal))
            algorithms[type]=Math.Max(algorithms.GetValueOrDefault(type),version);
        var sealedDocument=d with
        {
            Operations=operations,Compatibility=d.Compatibility with {Algorithms=algorithms},
            Coverage=d.Coverage with {Level=CoverageLevel(d.Coverage.Omitted,operations)},
            Reproduction=new(ProfileOperationRegistry.Min(operations.Select(o=>o.Reproduction.Potential))),
        };
        return sealedDocument with {Integrity=new(Canonical,OperationsSha256(operations,d.Streams),DocumentSha256(sealedDocument))};
    }

    /// <summary>Seals, validates and serializes. Over 4 MiB it fails and names the largest parts; nothing is ever dropped.</summary>
    internal static byte[] Write(ProfileV2Document document,ProfileOperationRegistry? registry=null)
    {
        var sealedDocument=Seal(document);
        Validate(sealedDocument,registry??ProfileOperationRegistry.Default);
        byte[] bytes=JsonSerializer.SerializeToUtf8Bytes(sealedDocument,Options);
        if(bytes.LongLength>MaxBytes)throw TooLarge(bytes.LongLength,sealedDocument);
        return bytes;
    }

    /// <summary>Writes the profile to <paramref name="path"/> (only that file). The caller asks before replacing an existing one.</summary>
    internal static void Save(ProfileV2Document document,string path,ProfileOperationRegistry? registry=null)
    {
        if(!path.EndsWith(Extension,StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Un perfil se guarda con la extensión "+Extension+".",nameof(path));
        byte[] bytes=Write(document,registry);
        string full=Path.GetFullPath(path),temporary=full+".tmp";
        if(Path.GetDirectoryName(full) is {} folder)Directory.CreateDirectory(folder);
        File.WriteAllBytes(temporary,bytes);
        File.Move(temporary,full,true);
    }

    /// <summary>
    /// A copy with a new profile identity. Derivation identities, seeds, order and content are kept, so it reproduces the same results;
    /// regenerating identities or seeds is a separate, explicit decision. The copy shares nothing mutable with the original: it is rebuilt
    /// from the serialized model, so configurations (<see cref="JsonObject"/>), arrays and dictionaries are new instances.
    /// </summary>
    internal static ProfileV2Document Duplicate(ProfileV2Document d,Guid id,string name,DateTime utcNow)
    {
        string now=Utc(utcNow);
        d=JsonSerializer.Deserialize<ProfileV2Document>(JsonSerializer.SerializeToUtf8Bytes(d,Options),Options)!;
        return Seal(d with {Id=id.ToString("D"),Name=name,CreatedUtc=now,ModifiedUtc=now,Provenance=d.Provenance with {DuplicatedFrom=d.Id}});
    }

    internal static string Utc(DateTime time)=>time.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ",CultureInfo.InvariantCulture);

    // ---- hashes (drc-json-1 over the model, so indentation, escaping and property order never count) ---------------------

    internal static string Fingerprint(ProfileV2Operation op)
    {
        var node=JsonSerializer.SerializeToNode(op,Options)!.AsObject();node.Remove("fingerprint");
        return HistoryCanonical.JsonSha256(node);
    }
    /// <summary>The ordered operations, fingerprints included: moving an operation changes it.</summary>
    internal static string OperationsSha256(IReadOnlyList<ProfileV2Operation> operations)=>HistoryCanonical.JsonSha256(JsonSerializer.SerializeToNode(operations.ToArray(),Options)!);
    /// <summary>
    /// The execution identity of a profile (<c>ProfileOperationsSha256</c> of its applications). With embedded streams (P1.4-C1) it also covers
    /// their definitions and seeds, so two profiles that differ only in a stream never share it; without streams it is the hash of the
    /// operations alone, exactly as before.
    /// </summary>
    internal static string OperationsSha256(IReadOnlyList<ProfileV2Operation> operations,IReadOnlyList<ProfileV2Stream>? streams)=>streams is null?OperationsSha256(operations):
        HistoryCanonical.JsonSha256(new JsonObject{["operations"]=JsonSerializer.SerializeToNode(operations.ToArray(),Options),["streams"]=JsonSerializer.SerializeToNode(streams.ToArray(),Options)});
    /// <summary>Every property but <c>integrity</c>, which holds this hash and the operations hash.</summary>
    internal static string DocumentSha256(ProfileV2Document d)
    {
        var node=JsonSerializer.SerializeToNode(d,Options)!.AsObject();node.Remove("integrity");
        return HistoryCanonical.JsonSha256(node);
    }
    internal static string ContentSha256(string text)=>Convert.ToHexString(SHA256.HashData(Utf8.GetBytes(text)));

    private static void VerifyIntegrity(ProfileV2Document d)
    {
        if(d.Integrity.Canonical!=Canonical)throw Fail("integrity-unknown","Codificación canónica desconocida: "+d.Integrity.Canonical);
        if(!IsUpperHash(d.Integrity.OperationsSha256)||!IsUpperHash(d.Integrity.DocumentSha256)||d.Operations is null)throw Fail("integrity-invalid","Huellas de integridad no válidas.");
        foreach(var op in d.Operations)
            if(op is null||op.Fingerprint!=Fingerprint(op))throw Fail("fingerprint-altered","Una operación no coincide con su huella: "+op?.Id);
        if(d.Integrity.OperationsSha256!=OperationsSha256(d.Operations,d.Streams))throw Fail("operations-altered","Las operaciones no coinciden con su huella (contenido, orden o flujos heredados).");
        if(d.Integrity.DocumentSha256!=DocumentSha256(d))throw Fail("document-altered","El documento no coincide con su huella.");
    }

    // ---- validation ------------------------------------------------------------------------------------------------

    internal static void Validate(ProfileV2Document d,ProfileOperationRegistry registry)
    {
        if(d.Format!=Format)throw Fail("format-unknown","No es un perfil de Definitive Randomizer.");
        if(d.Version!=Version)throw Fail("version-unsupported","Versión de perfil no admitida.");
        if(!IsId(d.Id))throw Fail("identity-invalid","Identidad del perfil no válida.");
        Text(d.Name,1,120,"name");Text(d.Author,0,80,"author");Text(d.Description,0,2000,"description",multiline:true);
        if(!IsUtc(d.CreatedUtc)||!IsUtc(d.ModifiedUtc)||string.CompareOrdinal(d.ModifiedUtc,d.CreatedUtc)<0)throw Fail("text-invalid","Fechas del perfil no válidas.");
        Text(d.Generator.Name,1,80,"generator.name");Text(d.Generator.Version,1,40,"generator.version");
        if(d.Generator.Commit is {} commit&&!Commit.IsMatch(commit))throw Fail("text-invalid","Commit del generador no válido.");
        Target(d.Target);
        Text(d.Compatibility.MinApp,1,40,"compatibility.minApp");
        Seed(d.Seed,d.Target);
        if(d.Operations.Length==0)throw Fail("operations-empty","El perfil no contiene operaciones.");

        var ids=new Dictionary<string,int>(StringComparer.Ordinal);
        for(int i=0;i<d.Operations.Length;i++)
        {
            var op=d.Operations[i];
            if(!IsId(op.Id))throw Fail("identity-invalid","Identidad de operación no válida: "+op.Id);
            if(!ids.TryAdd(op.Id,i))throw Fail("operation-duplicate","Dos operaciones comparten la identidad "+op.Id+".");
        }
        Streams(d,ids);
        var contracts=new ProfileOperationContract[d.Operations.Length];
        for(int i=0;i<d.Operations.Length;i++)contracts[i]=Operation(d,d.Operations[i],registry,ids);
        Order(d,contracts,ids);
        Embedded(d);
        Omissions(d.Coverage.Omitted);
        if(d.Coverage.Level!=CoverageLevel(d.Coverage.Omitted,d.Operations))throw Fail("coverage-invalid","La cobertura del perfil no corresponde a sus operaciones y omisiones.");
        if(d.Reproduction.Potential!=ProfileOperationRegistry.Min(d.Operations.Select(o=>o.Reproduction.Potential)))
            throw Fail("reproduction-invalid","La reproducción del perfil debe ser la mínima de sus operaciones.");
        var algorithms=Seal(d).Compatibility.Algorithms;
        if(d.Compatibility.Algorithms.Count!=algorithms.Count||algorithms.Any(a=>d.Compatibility.Algorithms.GetValueOrDefault(a.Key)!=a.Value))
            throw Fail("compatibility-invalid","El resumen de algoritmos no corresponde a las operaciones.");
        if(!Sources.Contains(d.Provenance.SourceFormat)||d.Provenance.SourceSha256 is {} s&&!IsUpperHash(s)||
            d.Provenance.DuplicatedFrom is {} from&&(!IsId(from)||from==d.Id)||!Optional(d.Provenance.SourceGenerator,160)||!Optional(d.Provenance.SourceCreatedUtc,40))
            throw Fail("provenance-invalid","Procedencia no válida.");
        if(ProfileV2Legacy.Problem(d) is var (code,message))throw Fail(code,message);
        foreach(var v in d.Verifications)
            if(v is null||v.Level!="exact"||v.Exclusions!=HistoryExtensionFile.NcsdExclusions||!IsUpperHash(v.OperationsSha256)||!RngContext.IsMaster(v.Master)||v.Rom<0||
               !IsUpperHash(v.InputManifestSha256)||!IsUpperHash(v.OutputManifestSha256)||!IsUtc(v.VerifiedUtc))throw Fail("verification-invalid","Registro de verificación no válido.");
    }

    private static void Target(ProfileV2Target t)
    {
        if(!Platforms.TryGetValue(t.Platform,out var families))throw Fail("target-unsupported","Plataforma no admitida por Profile V2 en esta versión: "+t.Platform);
        if(!families.TryGetValue(t.Family,out var family)||family.Generation!=t.Generation)throw Fail("target-unsupported","Familia o generación no admitida: "+t.Family);
        if(t.Games.Length==0||t.Games.Any(g=>g is null||!family.Games.Contains(g))||t.Games.Distinct().Count()!=t.Games.Length||
           !t.Games.SequenceEqual(family.Games.Where(t.Games.Contains)))throw Fail("target-unsupported","Juegos compatibles no válidos para "+t.Family+".");
    }

    private static void Seed(ProfileV2Seed s,ProfileV2Target target)
    {
        if(s.Scheme==XySeed)
        {
            // xy-v1: the historical X/Y series (Gen6MintExecutionContract.SeedForRom). Its master is the rng.seed value, 0..2^31-1.
            if(target.Family!="XY")throw Fail("seed-invalid","El esquema xy-v1 solo existe en X/Y.");
            if(s.Policy==Fixed){if(!ProfileV2Legacy.IsXyMaster(s.Master))throw Fail("seed-invalid","Una semilla xy-v1 fija es un entero decimal canónico entre 0 y 2147483647.");}
            else if(s.Policy==PerRun){if(s.Master is not null)throw Fail("seed-invalid","Una semilla por ejecución no guarda semilla maestra.");}
            else throw Fail("seed-invalid","Política de semilla desconocida: "+s.Policy);
            return;
        }
        if(s.Scheme==LegacySeed)
        {
            // legacy-int32: each run draws any Int32 (negatives included); Global Template v1 never fixed it outside X/Y.
            if(s.Policy!=PerRun||s.Master is not null)throw Fail("seed-invalid","El flujo legacy-int32 solo admite una semilla por ejecución, sin semilla maestra.");
            return;
        }
        if(s.Scheme!=DrSeed.Scheme)throw Fail("seed-invalid","Esquema de semilla desconocido: "+s.Scheme);
        if(s.Policy==Fixed){if(!RngContext.IsMaster(s.Master))throw Fail("seed-invalid","Una semilla fija necesita su semilla maestra como entero decimal canónico.");}
        else if(s.Policy==PerRun){if(s.Master is not null)throw Fail("seed-invalid","Una semilla por ejecución no guarda semilla maestra.");}
        else throw Fail("seed-invalid","Política de semilla desconocida: "+s.Policy);
    }

    private static ProfileOperationContract Operation(ProfileV2Document d,ProfileV2Operation op,ProfileOperationRegistry registry,IReadOnlyDictionary<string,int> ids)
    {
        string at=" ("+op.Id+")";
        if(registry.Find(op.Type) is not {} c)throw Fail("type-unknown","Tipo de operación desconocido: "+op.Type+at);
        if(!c.Type.Knows(op.Algo))throw Fail("algorithm-unknown","Versión de algoritmo desconocida: "+op.Algo+at);
        if(c.NotPortable is {} why)throw Fail("not-portable",op.Type+" no puede formar parte de un perfil: "+why);
        if(!c.Platforms.Contains(d.Target.Platform)||!c.Families.Contains(d.Target.Family))throw Fail("family-incompatible",op.Type+" no existe en "+d.Target.Family+at);
        Text(op.Title,1,200,"title");
        if(op.Section is {} section&&!SectionName.IsMatch(section))throw Fail("text-invalid","Sección no válida"+at);
        Config(c,op.Config,at,op.Embedded);
        Rng(c,op.Rng,at,ProfileV2Legacy.IsLegacyStream(d.Seed),d.Streams);
        if(op.Embedded.Any(h=>!IsUpperHash(h))||op.Embedded.Distinct(StringComparer.Ordinal).Count()!=op.Embedded.Length)throw Fail("embedded-invalid","Contenidos incorporados no válidos"+at);
        foreach(var h in op.Embedded)if(!d.Embedded.ContainsKey(h))throw Fail("embedded-missing","Falta el contenido incorporado "+h+at);
        if(op.Requires.Any(r=>r is null||!Requirement.IsMatch(r))||op.Requires.Distinct(StringComparer.Ordinal).Count()!=op.Requires.Length)throw Fail("requires-invalid","Requisitos no válidos"+at);
        if(op.Requires.Any(r=>r.StartsWith("game:",StringComparison.Ordinal)&&r!="game:"+d.Target.Family.ToLowerInvariant()))throw Fail("family-incompatible","Requisito de juego distinto del destino"+at);
        if(c.Capabilities.Any(cap=>!op.Requires.Contains(cap)))throw Fail("requires-invalid","Faltan capacidades requeridas por "+op.Type+at);
        if(op.DependsOn is {Length:0})throw Fail("reference-invalid","dependsOn vacío: sin dependencias se omite"+at);
        foreach(var list in new[]{op.After,op.Conflicts,op.DependsOn??[]})
        {
            if(list.Any(r=>!IsId(r))||list.Distinct(StringComparer.Ordinal).Count()!=list.Length||list.Contains(op.Id))throw Fail("reference-invalid","Referencias no válidas"+at);
            if(list.FirstOrDefault(r=>!ids.ContainsKey(r)) is {} missing)throw Fail("reference-missing","Referencia a una operación inexistente: "+missing+at);
        }
        if(op.DependsOn is {} deps&&deps.FirstOrDefault(r=>op.After.Contains(r)||op.Conflicts.Contains(r)) is {} both)
            throw Fail("reference-invalid","Una dependencia obligatoria no se repite en after ni en conflicts: "+both+at);
        if(op.Preconditions.FirstOrDefault(r=>r?.Kind=="operation"&&ids.ContainsKey(r.Ref)) is {} inner)
            throw Fail("reference-invalid","Una operación del propio perfil se declara en dependsOn, no como precondición: "+inner.Ref+at);
        if(op.Preconditions.Any(r=>r is null||r.Kind is not ("record" or "file" or "patch" or "operation")||string.IsNullOrWhiteSpace(r.Ref)||
            r.Sha256 is not null&&!IsHash(r.Sha256)))throw Fail("precondition-invalid","Precondiciones no válidas"+at);
        if(op.Preconditions.FirstOrDefault(r=>r.Kind is "record" or "file"&&!PortableRef(r.Ref)) is {} local)throw Fail("not-portable","Una precondición nombra una ruta local: "+local.Ref);
        if(op.Inputs is {} inputs)
        {
            // Fingerprints of what the recorded run read: evidence for an exact reproduction, never a requirement to apply it.
            if(inputs.Length==0)throw Fail("precondition-invalid","inputs vacío: sin huellas de entrada se omite"+at);
            if(inputs.Any(r=>r is null||r.Kind is not ("record" or "file")||!IsHash(r.Sha256)||!PortableInput(r.Ref))||
               inputs.Select(r=>r.Ref).Distinct(StringComparer.Ordinal).Count()!=inputs.Length)throw Fail("precondition-invalid","Huellas de entrada no válidas"+at);
        }
        if(c.RequiresRecordPreconditions&&(op.Preconditions.Length==0||op.Preconditions.Any(r=>r.Sha256 is null)))
            throw Fail("precondition-invalid","Una edición de mapa requiere las huellas de los registros afectados"+at);
        if(op.Coverage.Level is not ("complete" or "partial")||(op.Coverage.Level=="partial")==(op.Coverage.Omitted.Length==0))
            throw Fail("coverage-invalid","Cobertura de la operación no válida (parcial exige omisiones con motivo)"+at);
        Omissions(op.Coverage.Omitted);
        string potential=op.Reproduction.Potential;
        if(ProfileOperationRegistry.Rank(potential)<0)throw Fail("reproduction-invalid","Reproducción desconocida"+at);
        if(ProfileOperationRegistry.Rank(potential)>ProfileOperationRegistry.Rank(c.MaxPotential))throw Fail("reproduction-invalid",op.Type+" no admite la reproducción "+potential+at);
        if(potential=="exact"&&op.Rng.Seed?.Isolation==RngContext.GlobalUtilRand)throw Fail("reproduction-invalid","Un generador global no admite reproducción exacta"+at);
        if(op.Cro is {} cro&&(c.CroModes.Count==0||cro.Scheme!=CroScheme||!c.CroModes.Contains(cro.Mode)))throw Fail("cro-invalid","Modo de integridad CRO/CRR no válido para "+op.Type+at);
        return c;
    }

    /// <summary>Why a configuration cannot be part of a profile (schema, legacy shape or portability), or null.</summary>
    internal static string? ConfigProblem(ProfileOperationContract c,JsonObject config,IReadOnlyCollection<string> embedded)
    {
        try{Config(c,config,"",embedded);return null;}
        catch(ProfileV2Exception e){return e.Message;}
    }
    private static void Config(ProfileOperationContract c,JsonObject config,string at,IReadOnlyCollection<string>? embedded=null)
    {
        if(!c.Config.Open)
        {
            foreach(var (key,value) in config)
                if(!c.Config.Fields.TryGetValue(key,out var kind)||value is null||value.GetValueKind()!=kind)throw Fail("config-invalid","Configuración no válida ("+key+")"+at);
            if(c.Config.Required.FirstOrDefault(k=>!config.ContainsKey(k)) is {} missing)throw Fail("config-invalid","Falta "+missing+" en la configuración"+at);
        }
        if(ProfileV2Legacy.ConfigProblem(c.Id,config) is {} problem)throw Fail("config-invalid",problem+at);
        Portable(config,at,embedded??[]);
    }
    private static void Portable(JsonNode? node,string at,IReadOnlyCollection<string> embedded)
    {
        switch(node)
        {
            case JsonObject o:
                // A content reference (P1.4-B) names an embedded content of the operation; the bytes never stay in the configuration.
                // It is only the value of a historical content field: anywhere else no format could restore it.
                if(ProfileV2Legacy.ContentReference(o) is not null)
                    throw Fail("config-invalid","Referencia a un contenido incorporado fuera de un campo de contenido"+at);
                foreach(var (key,value) in o)
                {
                    if(ProfileV2Legacy.ContentReference(value as JsonObject) is {} reference)
                    {
                        if(!ProfileV2Legacy.ContentFields.Contains(key,StringComparer.Ordinal))
                            throw Fail("config-invalid","Referencia a un contenido incorporado en un campo que no es de contenido ("+key+")"+at);
                        if(!IsUpperHash(reference)||!embedded.Contains(reference))throw Fail("embedded-missing","Referencia a un contenido incorporado que la operación no declara"+at);
                        continue;
                    }
                    if(ContentKeys.Contains(key)&&ProfileV2Legacy.ContentReference(value as JsonObject) is null||AbsoluteKeys.Contains(key))
                        throw Fail("not-portable","La configuración transporta contenido o rutas locales ("+key+")"+at);
                    if(PathKeys.Contains(key)&&value is JsonValue v&&v.TryGetValue(out string? text)&&!PortableRef(text))throw Fail("not-portable","La configuración nombra una ruta local ("+key+")"+at);
                    Portable(value,at,embedded);
                }
                break;
            case JsonArray a:foreach(var item in a)Portable(item,at,embedded);break;
        }
    }
    /// <summary>A reference inside the game or the profile: relative, without drive, root, home or parent segments.</summary>
    /// <summary>An input reference: portable, or a file read from outside the project, named only as <c>external:&lt;name&gt;</c>.</summary>
    private static bool PortableInput(string? text)=>text is not null&&text.StartsWith("external:",StringComparison.Ordinal)?
        text.Length>9&&text[9..].IndexOfAny(['/','\\',':'])<0&&text[9..] is not (".." or "."):PortableRef(text);
    internal static bool PortableRef(string? text)=>!string.IsNullOrWhiteSpace(text)&&!Path.IsPathRooted(text)&&!text.Contains(':')&&!text.StartsWith('~')&&
        !text.StartsWith('\\')&&!text.StartsWith('/')&&text.Split('/','\\').All(s=>s!="..");

    private static void Rng(ProfileOperationContract c,ProfileV2Rng rng,string at,bool legacyStream,ProfileV2Stream[]? streams)
    {
        if(!c.RngModes.Contains(rng.Mode))throw Fail("rng-invalid","Modo de aleatoriedad "+rng.Mode+" no admitido por "+c.Id+at);
        // A converted recipe keeps its single shared stream (the document's); a dr-seed-1 profile consumes only the embedded streams it declares.
        if(legacyStream&&rng.Mode is not (ProfileOperationRegistry.RngNone or ProfileOperationRegistry.RngShared))
            throw Fail("rng-invalid","Un perfil con flujo heredado (xy-v1 o legacy-int32) solo contiene operaciones sin aleatoriedad o del flujo compartido"+at);
        if(rng.Stream is not null&&(legacyStream||rng.Mode!=ProfileOperationRegistry.RngShared))
            throw Fail("rng-invalid","Solo una operación del flujo compartido de un perfil dr-seed-1 nombra su flujo"+at);
        if(!legacyStream&&rng.Mode==ProfileOperationRegistry.RngShared&&(rng.Stream is null||streams?.Any(s=>s?.Id==rng.Stream)!=true))
            throw Fail("rng-invalid","En un perfil dr-seed-1, el flujo compartido es uno de los flujos heredados que declara (streams)"+at);
        if(rng.Mode is ProfileOperationRegistry.RngNone or ProfileOperationRegistry.RngDerived or ProfileOperationRegistry.RngShared)
        {
            if(rng.Seed is not null)throw Fail("rng-invalid","Solo una semilla explícita guarda su registro"+at);
            return;
        }
        if(rng.Seed is not {} seed)throw Fail("rng-invalid","Una semilla explícita necesita su registro"+at);
        if(!c.SeedSchemes.Contains(seed.Scheme))throw Fail("rng-invalid","Esquema de semilla no admitido: "+seed.Scheme+at);
        if(RngContext.Problem(seed) is {} problem)throw Fail("rng-invalid",problem+at);
    }

    /// <summary>
    /// Embedded legacy streams (P1.4-C1): only in <c>dr-seed-1</c>; never empty; identities unique and distinct from the operations';
    /// version 1 of the Global Template v1 shared stream with a recorded <c>legacy-int32</c> seed; every stream used, by consecutive operations.
    /// </summary>
    private static void Streams(ProfileV2Document d,IReadOnlyDictionary<string,int> ids)
    {
        if(d.Streams is not {} streams)return;
        if(ProfileV2Legacy.IsLegacyStream(d.Seed))throw Fail("stream-invalid","Un perfil con flujo heredado de documento no declara flujos incrustados.");
        if(streams.Length==0)throw Fail("stream-invalid","streams vacío: sin flujos se omite.");
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(var s in streams)
        {
            if(s is null||!IsId(s.Id)||!seen.Add(s.Id)||ids.ContainsKey(s.Id))throw Fail("stream-invalid","Identidad de flujo heredado no válida o repetida: "+s?.Id);
            if(s.Version!=1||s.Engine!=ProfileOperationRegistry.LegacyBlockEngine||s.Semantics!=ProfileOperationRegistry.LegacySharedStream)
                throw Fail("stream-invalid","Flujo heredado desconocido: "+s.Id);
            if(s.Seed is null||s.Seed.Scheme!=RngContext.LegacyScheme||RngContext.Problem(s.Seed) is not null)
                throw Fail("stream-invalid","Un flujo heredado conserva su semilla legacy-int32 registrada: "+s.Id);
            if(s.RecipeSha256 is {} sha&&!IsUpperHash(sha))throw Fail("stream-invalid","Huella de receta no válida: "+s.Id);
            var at=d.Operations.Select((o,i)=>(o,i)).Where(x=>x.o?.Rng?.Stream==s.Id).Select(x=>x.i).ToArray();
            if(at.Length==0)throw Fail("stream-invalid","Flujo heredado que ninguna operación usa: "+s.Id);
            if(at[^1]-at[0]!=at.Length-1)throw Fail("stream-invalid","Las operaciones de un flujo heredado son consecutivas: "+s.Id);
        }
    }

    /// <summary>Every <c>after</c> and <c>dependsOn</c> reference points backwards and no type-level dependency is broken. The order is never changed.</summary>
    private static void Order(ProfileV2Document d,ProfileOperationContract[] contracts,IReadOnlyDictionary<string,int> ids)
    {
        var state=new int[d.Operations.Length];
        bool Cycle(int i)
        {
            if(state[i]==1)return true;
            if(state[i]==2)return false;
            state[i]=1;
            foreach(var r in Before(d.Operations[i]))if(Cycle(ids[r]))return true;
            state[i]=2;return false;
        }
        for(int i=0;i<state.Length;i++)if(Cycle(i))throw Fail("dependency-cycle","Las dependencias de orden forman un ciclo ("+d.Operations[i].Id+").");
        for(int i=0;i<d.Operations.Length;i++)
        {
            foreach(var r in Before(d.Operations[i]))
                if(ids[r]>i)throw Fail("order-incompatible","La operación "+d.Operations[i].Id+" debe ejecutarse después de "+r+"; el orden del perfil no se cambia.");
            for(int j=i+1;j<d.Operations.Length;j++)
                if(contracts[i].MustRunAfter.Contains(d.Operations[j].Type))throw Fail("order-incompatible",d.Operations[i].Type+" debe ejecutarse después de "+d.Operations[j].Type+".");
        }
    }

    /// <summary>The operations that must precede this one: order restrictions and mandatory dependencies alike.</summary>
    private static IEnumerable<string> Before(ProfileV2Operation op)=>op.DependsOn is {} deps?op.After.Concat(deps):op.After;

    private static void Embedded(ProfileV2Document d)
    {
        var used=d.Operations.SelectMany(o=>o.Embedded).ToHashSet(StringComparer.Ordinal);
        foreach(var (sha,content) in d.Embedded)
        {
            if(!IsUpperHash(sha)||content is null)throw Fail("embedded-invalid","Clave de contenido incorporado no válida.");
            if(!MediaTypes.Contains(content.MediaType))throw Fail("not-portable","Tipo de contenido incorporado no admitido: "+content.MediaType);
            string actual;
            if(content.Encoding==Base64)
            {
                // One spelling per content: canonical Base64, and only for bytes that are not UTF-8 text.
                byte[] bytes;
                try{bytes=Convert.FromBase64String(content.Text??"");}catch(FormatException){throw Fail("embedded-invalid","Contenido Base64 no válido: "+sha);}
                if(Convert.ToBase64String(bytes)!=content.Text||ProfileV2Legacy.AsText(bytes) is not null)throw Fail("embedded-invalid","Contenido Base64 no canónico o representable como texto: "+sha);
                actual=Convert.ToHexString(SHA256.HashData(bytes));
            }
            else if(content.Encoding is not null)throw Fail("embedded-invalid","Codificación de contenido desconocida: "+content.Encoding);
            else try{actual=ContentSha256(content.Text);}catch(EncoderFallbackException){throw Fail("embedded-invalid","Contenido incorporado que no es texto válido: "+sha);}
            if(actual!=sha)throw Fail("embedded-altered","El contenido incorporado no coincide con su SHA-256: "+sha);
            if(!used.Contains(sha))throw Fail("embedded-orphan","Contenido incorporado que ninguna operación usa: "+sha);
        }
    }

    private static void Omissions(ProfileV2Omission[] omitted)
    {
        if(omitted.Any(o=>o is null||string.IsNullOrWhiteSpace(o.What)||string.IsNullOrWhiteSpace(o.Reason)||o.What.Length>500||o.Reason.Length>500))
            throw Fail("coverage-invalid","Cada omisión necesita qué se omitió y su motivo.");
    }

    private static string CoverageLevel(ProfileV2Omission[] omitted,IEnumerable<ProfileV2Operation> operations)=>
        omitted.Length==0&&operations.All(o=>o.Coverage.Level=="complete")?"complete":"partial";
    private static int AlgoVersion(ProfileV2Operation op)
    {
        int at=op.Algo?.LastIndexOf('@')??-1;
        return at>0&&op.Algo![..at]==op.Type&&int.TryParse(op.Algo.AsSpan(at+1),NumberStyles.None,CultureInfo.InvariantCulture,out int v)?v:0;
    }

    // ---- operations: status, seeds, selection ------------------------------------------------------------------------

    /// <summary>Known type, valid configuration, executor available, potential reproduction, verified (always false from a document).</summary>
    internal static ProfileV2OperationStatus Status(ProfileV2Operation op,ProfileOperationRegistry? registry=null)
    {
        var c=(registry??ProfileOperationRegistry.Default).Find(op.Type);
        bool known=c is not null&&c.Type.Knows(op.Algo),valid=false;
        // The configuration is valid with the contents the operation declares (P1.7: as the runner checks it), never without them.
        if(known)try{Config(c!,op.Config,"",op.Embedded);valid=true;}catch(ProfileV2Exception){}
        return new(known,valid,known&&c!.Executable,op.Reproduction.Potential,false);
    }

    /// <summary>
    /// The random source of an operation: none, its recorded seed (explicit) or <c>Derive(S_rom, "op", id)</c> (derived). It depends on
    /// the operation's identity, never on its position. A per-run profile needs the run's master; a fixed one uses its own.
    /// </summary>
    internal static RngContext? Resolve(ProfileV2Document d,ProfileV2Operation op,ulong? runMaster=null,int? rom=null)
    {
        switch(op.Rng.Mode)
        {
            case ProfileOperationRegistry.RngNone:return null;
            case ProfileOperationRegistry.RngShared:throw new InvalidOperationException(op.Rng.Stream is null?
                "Una operación del flujo compartido no tiene semilla propia: la serie del perfil la da ProfileV2Legacy.RunSeed.":
                "Una operación del flujo compartido no tiene semilla propia: la de su flujo la da ProfileV2.StreamContext.");
            case ProfileOperationRegistry.RngExplicit:return RngContext.Reproduce(op.Rng.Seed!);
        }
        ulong master;
        if(d.Seed.Policy==Fixed)
        {
            master=DrSeed.Parse(d.Seed.Master!);
            if(runMaster is {} other&&other!=master)throw new InvalidOperationException("Un perfil con semilla fija usa su propia semilla maestra.");
        }
        else master=runMaster??throw new InvalidOperationException("Un perfil con semilla por ejecución necesita la semilla maestra de la ejecución.");
        return RngContext.ForOperation(master,Guid.ParseExact(op.Id,"D"),rom);
    }

    /// <summary>The recorded seed of an embedded legacy stream, reproduced as is (negative <c>legacy-int32</c> values included).</summary>
    internal static RngContext StreamContext(ProfileV2Document d,string stream)=>
        RngContext.Reproduce((d.Streams?.FirstOrDefault(s=>s.Id==stream)??throw new InvalidOperationException("El perfil no declara el flujo "+stream+".")).Seed);

    /// <summary>The history application of a run of this profile: its identity and operations hash, never a new identity for the profile.</summary>
    internal static HistoryApplication Application(ProfileV2Document d,ulong? master)=>
        new("profile",d.Id,d.Integrity.OperationsSha256,master is {} m?DrSeed.Format(m):null,HistoryApplication.CurrentEngine);

    /// <summary>
    /// Why a selection of operations cannot be applied on its own, or null: an operation the profile lacks, a declared or type-level
    /// conflict, or a mandatory dependency (<c>dependsOn</c>) left out. Never completes the selection silently. An <c>after</c>
    /// reference to an excluded operation is an order restriction only and lapses; the selection runs in the profile's order.
    /// </summary>
    internal static string? SelectionProblem(ProfileV2Document d,IReadOnlyCollection<string> selected,ProfileOperationRegistry? registry=null)
    {
        registry??=ProfileOperationRegistry.Default;
        var chosen=d.Operations.Where(o=>selected.Contains(o.Id)).ToArray();
        if(chosen.Length!=selected.Count)return "La selección nombra operaciones que el perfil no contiene.";
        foreach(var op in chosen)
        {
            if(op.Conflicts.FirstOrDefault(selected.Contains) is {} other)return "La operación "+op.Id+" es incompatible con "+other+".";
            if(op.DependsOn?.FirstOrDefault(r=>!selected.Contains(r)) is {} missing)return "La operación "+op.Id+" depende de "+missing+", que no está seleccionada.";
            var c=registry.Find(op.Type);
            if(c is not null&&chosen.FirstOrDefault(o=>o!=op&&c.Conflicts.Contains(o.Type)) is {} conflicting)return op.Type+" es incompatible con "+conflicting.Type+".";
            // An embedded legacy stream is one shared flow: leaving part of it out would change what the rest draws.
            if(op.Rng.Stream is {} stream&&d.Operations.FirstOrDefault(o=>o.Rng.Stream==stream&&!selected.Contains(o.Id)) is {} left)
                return "La operación "+op.Id+" comparte el flujo heredado "+stream+" con "+left.Id+", que no está seleccionada: el flujo se selecciona entero.";
        }
        return null;
    }

    // ---- helpers ---------------------------------------------------------------------------------------------------

    private static ProfileV2Exception Fail(string code,string message)=>new(code,message);
    private static ProfileV2Exception TooLarge(long size,ProfileV2Document? d=null)
    {
        string detail="";
        if(d is not null)
        {
            var parts=d.Operations.Select(o=>(Name:"operación «"+o.Title+"» ("+o.Type+")",Size:(long)JsonSerializer.SerializeToUtf8Bytes(o,Options).Length))
                .Concat(d.Embedded.Select(e=>(Name:"contenido "+e.Key[..12]+"…",Size:(long)Encoding.UTF8.GetByteCount(e.Value.Text))))
                .OrderByDescending(p=>p.Size).Take(3).Select(p=>p.Name+": "+p.Size.ToString(CultureInfo.InvariantCulture)+" bytes");
            detail=" Lo más grande: "+string.Join("; ",parts)+".";
        }
        return Fail("too-large",$"El perfil ocupa {size.ToString(CultureInfo.InvariantCulture)} bytes y el límite es 4 MiB ({MaxBytes.ToString(CultureInfo.InvariantCulture)}). No se ha retirado nada."+detail);
    }
    private static void Text(string? text,int min,int max,string field,bool multiline=false)
    {
        if(text is null||text.Length<min||text.Length>max||min>0&&string.IsNullOrWhiteSpace(text)||text.Any(ch=>char.IsControl(ch)&&!(multiline&&ch is '\n' or '\r' or '\t')))
            throw Fail("text-invalid","Texto no válido: "+field+".");
    }
    internal static bool IsId(string? text)=>Guid.TryParseExact(text,"D",out var id)&&id!=Guid.Empty&&id.ToString("D")==text;
    private static bool Optional(string? text,int max)=>text is null||text.Length<=max&&!text.Any(char.IsControl);
    private static bool IsHash(string? text)=>text is {Length:64}&&text.All(Uri.IsHexDigit);
    /// <summary>The spelling the writer produces (<see cref="Convert.ToHexString(byte[])"/>): one spelling per hash.</summary>
    internal static bool IsUpperHash(string? text)=>IsHash(text)&&!text!.Any(char.IsLower);
    internal static bool IsUtcText(string? text)=>IsUtc(text);
    internal static bool IsSectionName(string? text)=>text is not null&&SectionName.IsMatch(text);
    private static bool IsUtc(string? text)=>text is not null&&DateTime.TryParseExact(text,"yyyy-MM-ddTHH:mm:ssZ",CultureInfo.InvariantCulture,
        DateTimeStyles.AdjustToUniversal|DateTimeStyles.AssumeUniversal,out _);
}
