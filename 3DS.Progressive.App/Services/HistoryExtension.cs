using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ThreeDS.Progressive.Services;

internal sealed record HistoryReference(string Kind,string Ref,string? Sha256);
/// <summary>A reproduction that was actually checked by comparing outputs; the capture never sets it.</summary>
internal sealed record HistoryVerification(string Level,string ManifestSha256,string Exclusions,DateTimeOffset VerifiedUtc);
/// <summary><see cref="Potential"/> is what the recorded data would allow; only <see cref="Verified"/> attests a result.</summary>
internal sealed record HistoryReproduction(string Potential,HistoryVerification? Verified=null);
internal sealed record HistoryOperationRecord(string OperationId,string InstanceId,string ApplicationId,string Type,string Algo,string Kind,
    JsonObject Config,string ConfigSha256,HistoryRngRecord? Rng,HistoryReference[] Dependencies,HistoryReference[] Preconditions,string[] Embedded,
    string Coverage,HistoryReproduction Reproduction,string? Reason,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string[]? Requires=null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] string[]? DependsOn=null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] HistoryReference[]? Mandatory=null);
/// <summary>An undo (<c>revert</c>) or a redo (<c>restore</c>) of recorded instances. Files are restored; nothing runs again.</summary>
internal sealed record HistoryReversalRecord(string UndoOf,string Effect,string[] Instances);
internal sealed record HistoryExtensionEntry(string EntryCanonical,string EntrySha256,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] HistoryOperationRecord? Op=null,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] HistoryReversalRecord? Reversal=null);
internal sealed record HistoryApplication(string Source,string? ProfileId,string? ProfileOperationsSha256,string? Master,string Engine)
{
    internal static string CurrentEngine=>(typeof(HistoryApplication).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion??"?")+
        " / "+System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription;
    /// <summary>An editor action; <paramref name="master"/> is the <c>dr-seed-1</c> master it created, if any.</summary>
    internal static HistoryApplication Editor(string? master=null)=>new("editor",null,null,master,CurrentEngine);
}

/// <summary>What a caller hands to a commit to describe the operation it performs. The instance identity is always new.</summary>
internal sealed record HistoryOperation(string Type,JsonObject Config,Guid ApplicationId,HistoryApplication Application)
{
    internal Guid OperationId {get;init;}=Guid.NewGuid();
    internal RngContext? Rng {get;init;}
    internal IReadOnlyList<HistoryReference> Dependencies {get;init;}=[];
    internal IReadOnlyList<HistoryReference> Preconditions {get;init;}=[];
    internal IReadOnlyList<byte[]> Embedded {get;init;}=[];
    internal string Coverage {get;init;}="complete";
    internal string Potential {get;init;}="rules";
    internal string? Reason {get;init;}
    /// <summary>
    /// Mandatory conditions the operation was applied under (P1.4-C3): requirements the type itself does not imply, and the
    /// <c>OperationId</c>s of the same application it cannot be applied without. Conditions, never omissions or warnings.
    /// </summary>
    internal IReadOnlyList<string> Requires {get;init;}=[];
    internal IReadOnlyList<string> DependsOn {get;init;}=[];
    /// <summary>
    /// The <c>file</c> and <c>record</c> preconditions the applied profile declared (P1.4-D1): conditions, never fingerprints, whatever
    /// the contract of the operation says of the ones its editor captures. Absent in editor captures and older records.
    /// </summary>
    internal IReadOnlyList<HistoryReference> Mandatory {get;init;}=[];
}

internal enum HistoryExtensionState { Absent, Loaded, Corrupt, Incompatible }
internal sealed record HistoryDiagnostic(string Code,Guid? Entry,string Message,bool Informational=false);
internal sealed partial record HistoryExtensionSnapshot(HistoryDocument Document,HistoryExtensionState State,
    IReadOnlyDictionary<Guid,HistoryExtensionEntry> Links,IReadOnlyDictionary<string,HistoryApplication> Applications,
    IReadOnlySet<string> UnavailableBlobs,IReadOnlyList<HistoryDiagnostic> Diagnostics)
{
    /// <summary>Operations whose journal entry still describes the project. The journal alone decides it.</summary>
    internal IEnumerable<(HistoryEntry Entry,HistoryOperationRecord Operation)> Effective()=>
        EffectiveHistory.Entries(Document.Entries).Where(e=>Links.TryGetValue(e.Id,out var link)&&link.Op is not null).Select(e=>(e,Links[e.Id].Op!));
    /// <summary>Potential reproduction of an entry. Entries without a valid extension are never better than «rules».</summary>
    internal string Potential(HistoryEntry entry)
    {
        if(!Links.TryGetValue(entry.Id,out var link)||link.Op is not {} op)return entry.Parameters.ContainsKey("UndoOf")?"none":"rules";
        if(op.Embedded.Any(UnavailableBlobs.Contains))return "none";
        return BlockComplete(op.ApplicationId)==false?"rules":op.Reproduction.Potential;
    }
}

/// <summary>
/// The parallel extension file. It only adds data to entries that exist in the journal: it never creates, orders or
/// removes them. Reading never writes, and rewriting keeps every stored node, including those this version rejects.
/// </summary>
internal static class HistoryExtensionFile
{
    internal const string Format="definitive-history-extension",NcsdExclusions="ncsd-initialdata-v1";
    internal const int Version=3;
    internal const long MaxBytes=16L*1024*1024;
    private static readonly JsonSerializerOptions Strict=new(){UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow,MaxDepth=64};
    private static readonly JsonSerializerOptions Indented=new(){WriteIndented=true,MaxDepth=64};

    internal static JsonObject Empty()=>new(){["Format"]=Format,["Version"]=Version,["Journal"]=null,["Entries"]=new JsonObject(),["Applications"]=new JsonObject()};
    internal static byte[] Bytes(JsonObject root)=>JsonSerializer.SerializeToUtf8Bytes(root,Indented);

    internal static (HistoryExtensionState State,JsonObject? Root,string? Problem) Parse(byte[] bytes)
    {
        if(bytes.LongLength>MaxBytes)return (HistoryExtensionState.Incompatible,null,"La extensión del historial es demasiado grande para esta versión.");
        try
        {
            using(var document=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=64}))
                if(HasDuplicates(document.RootElement))return (HistoryExtensionState.Corrupt,null,"La extensión del historial repite propiedades.");
            if(JsonNode.Parse(bytes,documentOptions:new JsonDocumentOptions{MaxDepth=64}) is not JsonObject root)
                return (HistoryExtensionState.Corrupt,null,"La extensión del historial no es un objeto.");
            if(Text(root["Format"])!=Format||root["Version"] is not JsonValue version||!version.TryGetValue(out int number)||number!=Version||
                root.Any(p=>p.Key is not ("Format" or "Version" or "Journal" or "Entries" or "Applications")))
                return (HistoryExtensionState.Incompatible,null,"La extensión del historial usa un formato que esta versión no conoce.");
            if(root["Entries"] is not JsonObject||root["Applications"] is not JsonObject)
                return (HistoryExtensionState.Corrupt,null,"La extensión del historial está incompleta.");
            return (HistoryExtensionState.Loaded,root,null);
        }
        catch(JsonException){return (HistoryExtensionState.Corrupt,null,"La extensión del historial no se puede leer.");}
    }
    private static string? Text(JsonNode? node)=>node is JsonValue value&&value.TryGetValue(out string? text)?text:null;
    internal static bool HasDuplicates(JsonElement element)
    {
        if(element.ValueKind==JsonValueKind.Array)return element.EnumerateArray().Any(HasDuplicates);
        if(element.ValueKind!=JsonValueKind.Object)return false;
        var names=new HashSet<string>(StringComparer.Ordinal);
        return element.EnumerateObject().Any(p=>!names.Add(p.Name)||HasDuplicates(p.Value));
    }

    /// <summary>Links the stored records to the journal entries. Whatever does not verify is reported and left out.</summary>
    internal static HistoryExtensionSnapshot Link(HistoryDocument journal,JsonObject? root,HistoryExtensionState state,string? problem,Func<string,byte[]?> blob)
    {
        var diagnostics=new List<HistoryDiagnostic>();
        var links=new Dictionary<Guid,HistoryExtensionEntry>();
        var applications=new Dictionary<string,HistoryApplication>(StringComparer.Ordinal);
        var unavailable=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        HistoryExtensionSnapshot Result()=>new(journal,state,links,applications,unavailable,diagnostics);
        if(problem is not null)diagnostics.Add(new(state==HistoryExtensionState.Corrupt?"extension-corrupt":"extension-incompatible",null,problem));
        if(root is null)return Result();
        foreach(var (id,node) in (JsonObject)root["Applications"]!)
        {
            var application=Read<HistoryApplication>(node);
            if(IsId(id)&&application is not null&&Valid(application))applications[id]=application;
            else diagnostics.Add(new("application-invalid",null,"Aplicación no válida en la extensión: "+id));
        }
        var repeated=journal.Entries.GroupBy(e=>e.Id).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
        foreach(var id in repeated)diagnostics.Add(new("journal-duplicate",id,"El diario repite el identificador de una entrada."));
        var stored=(JsonObject)root["Entries"]!;
        var known=journal.Entries.Select(e=>e.Id.ToString("D")).ToHashSet(StringComparer.Ordinal);
        foreach(var (key,_) in stored)
            if(!known.Contains(key))diagnostics.Add(new("entry-orphan",Guid.TryParse(key,out var orphan)?orphan:null,"La extensión describe una entrada que no está en el diario: "+key));
        var candidates=new List<(HistoryEntry Entry,HistoryExtensionEntry Record)>();
        foreach(var entry in journal.Entries)
        {
            if(repeated.Contains(entry.Id)||!stored.TryGetPropertyValue(entry.Id.ToString("D"),out var node))continue;
            void Reject(string code,string message)=>diagnostics.Add(new(code,entry.Id,message));
            var record=Read<HistoryExtensionEntry>(node);
            if(record is null||(record.Op is null)==(record.Reversal is null)){Reject("entry-invalid","La extensión de la entrada no cumple el contrato.");continue;}
            if(record.EntryCanonical!=HistoryCanonical.Entry){Reject("entry-incompatible","Codificación de entrada desconocida: "+record.EntryCanonical);continue;}
            if(!string.Equals(record.EntrySha256,HistoryCanonical.EntrySha256(entry),StringComparison.OrdinalIgnoreCase))
            {Reject("entry-altered","La entrada del diario cambió después de registrar su extensión.");continue;}
            if(record.Op is {} op)
            {
                if(OperationTypeRegistry.Find(op.Type) is not {} type||!type.Knows(op.Algo)){Reject("entry-incompatible","Operación o versión de algoritmo desconocida: "+op.Algo);continue;}
                if(Problem(op) is {} invalid){Reject("entry-invalid",invalid);continue;}
                if(!applications.ContainsKey(op.ApplicationId)){Reject("application-missing","La operación no tiene una aplicación válida.");continue;}
            }
            candidates.Add((entry,record));
        }
        // Identity conflicts reject every claimant: there is no way to tell which one is right.
        var instances=candidates.Where(c=>c.Record.Op is not null).GroupBy(c=>c.Record.Op!.InstanceId).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
        var operations=candidates.Where(c=>c.Record.Op is not null).GroupBy(c=>(c.Record.Op!.ApplicationId,c.Record.Op.OperationId)).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet();
        foreach(var (entry,record) in candidates)
        {
            if(record.Op is {} op)
            {
                if(instances.Contains(op.InstanceId)){diagnostics.Add(new("instance-duplicate",entry.Id,"InstanceId repetido: "+op.InstanceId));continue;}
                if(operations.Contains((op.ApplicationId,op.OperationId))){diagnostics.Add(new("operation-duplicate",entry.Id,"La misma operación figura dos veces en una aplicación."));continue;}
                foreach(string sha in op.Embedded)
                {
                    byte[]? bytes=blob(sha);
                    if(bytes is not null&&Convert.ToHexString(SHA256.HashData(bytes)).Equals(sha,StringComparison.OrdinalIgnoreCase))continue;
                    unavailable.Add(sha);diagnostics.Add(new(bytes is null?"blob-missing":"blob-altered",entry.Id,"Contenido incorporado no disponible: "+sha));
                }
            }
            else if(Problem(entry,record.Reversal!,links) is {} mismatch){diagnostics.Add(new("reversal-mismatch",entry.Id,mismatch));continue;}
            links[entry.Id]=record;
        }
        if(Text((root["Journal"] as JsonObject)?["LastEntryId"]) is {} last)
        {
            int index=journal.Entries.ToList().FindIndex(e=>e.Id.ToString("D")==last);
            if(index<0)diagnostics.Add(new("journal-diverged",null,"El diario ya no contiene la última entrada que conocía la extensión."));
            else if(index<journal.Entries.Count-1)diagnostics.Add(new("journal-ahead",null,$"{journal.Entries.Count-1-index} entradas posteriores sin extensión.",true));
        }
        return Result();
    }
    private static T? Read<T>(JsonNode? node)where T:class
    {
        try{return node?.Deserialize<T>(Strict);}
        catch(Exception ex)when(ex is JsonException or InvalidOperationException or NotSupportedException){return null;}
    }
    private static bool IsId(string? text)=>Guid.TryParseExact(text,"D",out var id)&&id!=Guid.Empty&&id.ToString("D")==text;
    private static bool IsHash(string? text)=>text is {Length:64}&&text.All(Uri.IsHexDigit);
    internal static bool Valid(HistoryApplication a)=>a.Source is "profile" or "editor" or "batch" or "legacy"&&!string.IsNullOrWhiteSpace(a.Engine)&&
        (a.ProfileId is null||IsId(a.ProfileId))&&(a.ProfileOperationsSha256 is null||IsHash(a.ProfileOperationsSha256))&&(a.Master is null||RngContext.IsMaster(a.Master));
    internal static bool IsRequirement(string? text)=>text is not null&&System.Text.RegularExpressions.Regex.IsMatch(text,"^(game|patch|capability):[a-z0-9][a-z0-9.-]*$");
    internal static string? Problem(HistoryOperationRecord op)
    {
        if(op.Requires is {} requires&&(requires.Length==0||!requires.All(IsRequirement)||requires.Distinct(StringComparer.Ordinal).Count()!=requires.Length))return "Requisitos de la operación no válidos.";
        if(op.DependsOn is {} depends&&(depends.Length==0||!depends.All(IsId)||depends.Contains(op.OperationId)||depends.Distinct(StringComparer.Ordinal).Count()!=depends.Length))
            return "Dependencias obligatorias de la operación no válidas.";
        if(op.Mandatory is {} mandatory&&(mandatory.Length==0||mandatory.Any(m=>m is null||m.Kind is not ("file" or "record")||!(op.Preconditions??[]).Contains(m))||mandatory.Distinct().Count()!=mandatory.Length))
            return "Precondiciones obligatorias de la operación no válidas.";
        if(!IsId(op.OperationId)||!IsId(op.InstanceId)||!IsId(op.ApplicationId))return "Identificadores de operación no válidos.";
        if(OperationTypeRegistry.Find(op.Type) is not {} type||!type.Knows(op.Algo))return "Tipo de operación no registrado.";
        if(op.Kind!=type.Kind)return "La clase de la operación no corresponde a su tipo.";
        if(op.Config is null||!string.Equals(op.ConfigSha256,HistoryCanonical.JsonSha256(op.Config),StringComparison.OrdinalIgnoreCase))return "La configuración no coincide con su huella.";
        if(op.Reproduction is null||op.Coverage is not ("complete" or "partial" or "none")||op.Reproduction.Potential is not ("exact" or "seeded" or "rules" or "none"))return "Cobertura o reproducción desconocidas.";
        if(op.Coverage=="none"&&op.Reproduction.Potential!="none")return "Sin cobertura no hay reproducción.";
        if(op.Rng is null){if(op.Kind==OperationTypeRegistry.Random&&op.Reproduction.Potential is "exact" or "seeded")return "Una operación aleatoria sin semilla no admite esa reproducción.";}
        else if(op.Kind==OperationTypeRegistry.FixedValues)return "Una edición de valores fijos no usa semilla.";
        else if(RngContext.Problem(op.Rng) is {} rng)return rng;
        // A derived seed is keyed by the identity of the operation that ran; only an explicit reproduction keeps another key.
        else if(op.Rng.Derivation is {Mode:RngContext.DerivedMode} derivation&&derivation.Operation!=op.OperationId)return "La semilla derivada no corresponde a la identidad de la operación.";
        if(op.Reproduction.Potential=="exact"&&op.Rng?.Isolation==RngContext.GlobalUtilRand)return "Un generador global no admite reproducción exacta.";
        if(op.Reproduction.Verified is {} verified&&(verified.Level!="exact"||op.Reproduction.Potential!="exact"||!IsHash(verified.ManifestSha256)||verified.Exclusions!=NcsdExclusions))
            return "Verificación de reproducción no válida.";
        if(op.Dependencies is null||op.Preconditions is null||op.Dependencies.Concat(op.Preconditions).Any(r=>r is null||
            r.Kind is not ("record" or "file" or "patch" or "operation")||string.IsNullOrWhiteSpace(r.Ref)||r.Sha256 is not null&&!IsHash(r.Sha256)))return "Dependencias no válidas.";
        if(op.Kind==OperationTypeRegistry.MapEdit&&(op.Preconditions.Length==0||op.Preconditions.Any(r=>r.Sha256 is null)))return "Una edición de mapa requiere las huellas de los registros afectados.";
        if(op.Embedded is null||op.Embedded.Any(h=>!IsHash(h))||op.Embedded.Distinct(StringComparer.OrdinalIgnoreCase).Count()!=op.Embedded.Length)return "Contenidos incorporados no válidos.";
        return null;
    }
    private static string? Problem(HistoryEntry entry,HistoryReversalRecord reversal,IReadOnlyDictionary<Guid,HistoryExtensionEntry> earlier)
    {
        if(!entry.Parameters.TryGetValue("UndoOf",out var raw)||!Guid.TryParse(raw,out var target)||!Guid.TryParse(reversal.UndoOf,out var claimed)||claimed!=target)
            return "La reversión no coincide con la entrada del diario.";
        if(!earlier.TryGetValue(target,out var link))return "La entrada revertida no tiene una extensión válida.";
        var expected=Reverse(target,link);
        return reversal.Effect==expected.Effect&&reversal.Instances is not null&&reversal.Instances.SequenceEqual(expected.Instances)?null:"La reversión no coincide con las instancias revertidas.";
    }
    /// <summary>
    /// The description of an entry older than the type that describes it, from what the entry itself says. It belongs to that entry and is
    /// partial by definition: <paramref name="reason"/> says what the entry did not record. It is never written to the extension.
    /// </summary>
    internal static HistoryOperationRecord Rebuilt(HistoryEntry entry,string type,JsonObject config,string reason)
    {
        var known=OperationTypeRegistry.Get(type);string id=entry.Id.ToString("D");
        return new(id,id,id,known.Id,known.Algorithm,known.Kind,config,HistoryCanonical.JsonSha256(config),null,[],[],[],"partial",new("rules"),reason);
    }
    /// <summary>The record of undoing <paramref name="target"/>: undoing an operation reverts it; undoing an undo restores it.</summary>
    internal static HistoryReversalRecord Reverse(Guid target,HistoryExtensionEntry link)=>link.Op is {} op?new(target.ToString("D"),"revert",[op.InstanceId]):
        new(target.ToString("D"),link.Reversal!.Effect=="revert"?"restore":"revert",[..link.Reversal.Instances]);
}
