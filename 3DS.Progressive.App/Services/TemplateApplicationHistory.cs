using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// CSV templates applied from the editors (evolutions, move balance) as self-contained, deterministic recipe operations.
/// The history entry keeps the rules themselves (CSV text, normalized rows, scope and effective settings), so a Global
/// Template or a shareable profile reproduces the effect without the original file. The file name and SHA-256 are kept
/// only as provenance. Each application is a separate operation, in history order: a later template can rewrite the
/// route or value that an earlier one set, so repetitions and order decide the result.
/// </summary>
internal static class TemplateApplicationHistory
{
    internal const string Kind="template-csv",Format="DefinitiveRandomizer.TemplateApplication.v1";
    internal const string Evolutions="Evolutions",Moves="Moves",Stats="Stats";
    private const string MoveAction="Balance y templates";
    private static readonly JsonSerializerOptions Compact=new();

    // ---- recording (when the template is applied) -------------------------------------------------------------------

    /// <summary>History parameters that make the application reproducible without <paramref name="path"/>.</summary>
    internal static void Record(IDictionary<string,string> parameters,string kind,string path,byte[] source,object rules)
    {
        parameters["TemplateKind"]=kind;
        parameters["TemplateFile"]=Path.GetFileName(path);
        parameters["TemplateSha256"]=Convert.ToHexString(SHA256.HashData(source));
        if(Text(source) is {} text)parameters["TemplateCSV"]=text;else parameters["TemplateCSVBase64"]=Convert.ToBase64String(source);
        string normalized=JsonSerializer.Serialize(rules,Compact);
        parameters["TemplateRules"]=normalized;
        parameters["TemplateRulesSha256"]=Hash(normalized);
    }
    /// <summary>The text when it is UTF-8 that converts back to exactly the same bytes; otherwise null (stored as Base64).</summary>
    private static string? Text(byte[] bytes)
    {
        try
        {
            string text=new UTF8Encoding(false,true).GetString(bytes);
            return Encoding.UTF8.GetBytes(text).AsSpan().SequenceEqual(bytes)?text:null;
        }
        catch(DecoderFallbackException){return null;}
    }
    /// <summary>The payload a profile's configuration stands for: the configuration with its CSV put back (P1.4-D2).</summary>
    internal static JsonObject WithContent(JsonObject config,byte[]? csv)
    {
        var payload=(JsonObject)config.DeepClone();
        if(csv is not null){if(Text(csv) is {} text)payload["Csv"]=text;else payload["CsvBase64"]=Convert.ToBase64String(csv);}
        return payload;
    }
    internal static string Hash(string text)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    internal static string RulesHash(object rules)=>Hash(JsonSerializer.Serialize(rules,Compact));

    // ---- capture (history → recipe) ---------------------------------------------------------------------------------

    /// <summary>A CSV template applied from an editor (not from a recipe, not from Template Studio).</summary>
    internal static bool IsTemplateEntry(HistoryEntry entry)
    {
        var p=entry.Parameters;
        if(p.ContainsKey("ManualOperation")||p.ContainsKey("ManualEdits")||p.ContainsKey("GlobalApplication")||p.ContainsKey("UndoOf"))return false;
        if(p.GetValueOrDefault("TemplateKind") is Evolutions or Moves)return true;
        // Entries written before TemplateKind existed.
        if(p.GetValueOrDefault("ActionId")=="evolutions.normalize"&&(p.ContainsKey("TemplateCSV")||p.ContainsKey("TemplateFile")))return true;
        return entry.Module=="Movimientos"&&entry.Action==MoveAction&&p.ContainsKey("Settings");
    }

    /// <summary>
    /// The recipe operation of a template entry, or null with a reason added to <paramref name="missing"/> when the
    /// history does not hold the rules (old entries whose CSV is not available any more). Nothing is invented.
    /// </summary>
    internal static JsonObject? Capture(HistoryEntry entry,ICollection<string> missing)
    {
        var p=entry.Parameters;
        string kind=p.GetValueOrDefault("TemplateKind")??(p.GetValueOrDefault("ActionId")=="evolutions.normalize"?Evolutions:Moves);
        string label=entry.Module+" · "+entry.Action+" ("+entry.Id+")";
        var payload=new JsonObject{["Format"]=Format,["TemplateKind"]=kind,["Semantics"]="Deterministic",["HistoryEntry"]=entry.Id.ToString(),["AppliedUtc"]=entry.Time.UtcDateTime.ToString("O")};
        string? file=p.GetValueOrDefault("TemplateFile");string? sha=p.GetValueOrDefault("TemplateSha256");
        byte[]? bytes=p.TryGetValue("TemplateCSV",out var csv)?Encoding.UTF8.GetBytes(csv):p.TryGetValue("TemplateCSVBase64",out var b64)?Convert.FromBase64String(b64):null;
        if(kind==Evolutions)
        {
            if(bytes is null){missing.Add(label+": falta el contenido del CSV de evoluciones "+(file??"")+". Vuelve a aplicar el template para registrarlo.");return null;}
            payload["Scope"]=ScopeNode(p.GetValueOrDefault("Scope"));
        }
        else
        {
            if(!p.TryGetValue("Settings",out var raw)||JsonNode.Parse(raw) is not JsonObject settings){missing.Add(label+": faltan los ajustes del balance de movimientos.");return null;}
            string? path=settings["TemplatePath"]?.GetValue<string>();
            settings.Remove("TemplatePath");settings.Remove("Seed");
            payload["Settings"]=settings;payload["Scope"]=ScopeNode(p.GetValueOrDefault("Scope"));
            if(path is null&&bytes is null)payload["LegacyDefault"]=true;
            else if(bytes is null)
            {
                // Recorded before the CSV was kept in the history: use the original only if it is still the same file.
                file=Path.GetFileName(path!);sha??=Dependency(p,file);
                if(sha is not null&&File.Exists(path)&&OptionalTemplates.Sha256(path!).Equals(sha,StringComparison.OrdinalIgnoreCase))bytes=File.ReadAllBytes(path!);
                else{missing.Add(label+": el historial no conserva el CSV de balance "+file+(sha is null?"":" (SHA-256 "+sha[..12]+"…)")+" y ya no está disponible. Vuelve a aplicar el template para registrarlo.");return null;}
            }
        }
        if(bytes is not null)
        {
            string actual=Convert.ToHexString(SHA256.HashData(bytes));
            if(sha is not null&&!actual.Equals(sha,StringComparison.OrdinalIgnoreCase)){missing.Add(label+": el CSV registrado no coincide con su SHA-256.");return null;}
            if(Text(bytes) is {} text)payload["Csv"]=text;else payload["CsvBase64"]=Convert.ToBase64String(bytes);
            payload["Source"]=new JsonObject{["FileName"]=SafeName(file??(kind==Evolutions?"evolutions.csv":"moves.csv")),["Sha256"]=actual};
        }
        if(p.GetValueOrDefault("TemplateRulesSha256") is {} rules)payload["RulesSha256"]=rules;
        payload["ContentSha256"]=ContentHash(payload);
        return new JsonObject{["Kind"]=Kind,["Key"]=Kind+":"+entry.Id.ToString("N"),["Payload"]=payload};
    }
    private static string? Dependency(IReadOnlyDictionary<string,string> p,string file)
    {
        if(!p.TryGetValue("Dependencies",out var raw))return null;
        try{return JsonNode.Parse(raw)?.AsArray().FirstOrDefault(d=>d?["FileName"]?.GetValue<string>()==file)?["Sha256"]?.GetValue<string>();}
        catch(JsonException){return null;}
    }
    private static JsonNode ScopeNode(string? scope)=>string.IsNullOrWhiteSpace(scope)||scope=="All"?JsonValue.Create("All")!:
        new JsonArray(scope.Split(',').Select(s=>(JsonNode)JsonValue.Create(int.Parse(s,System.Globalization.CultureInfo.InvariantCulture))!).ToArray());
    /// <summary>What the operation does, independent of when or where it was recorded: two equal hashes are the same template.</summary>
    internal static string ContentHash(JsonObject payload)
    {
        var copy=new JsonObject();
        foreach(string key in new[]{"TemplateKind","Scope","Settings","LegacyDefault","Csv","CsvBase64"})if(payload[key] is {} value)copy[key]=value.DeepClone();
        return Hash(copy.ToJsonString());
    }
    private static string SafeName(string name)
    {
        name=Path.GetFileName(name);
        foreach(char c in Path.GetInvalidFileNameChars())name=name.Replace(c,'_');
        return name.Length==0||name.Length>120?"template.csv":name;
    }

    // ---- validation and replay --------------------------------------------------------------------------------------

    internal static void Validate(JsonObject payload)
    {
        if(payload["Format"]?.GetValue<string>()!=Format)throw new InvalidDataException("Template CSV con formato desconocido.");
        string kind=payload["TemplateKind"]?.GetValue<string>()??"";
        if(kind is not (Evolutions or Moves))throw new InvalidDataException("Tipo de template CSV desconocido: "+kind);
        bool legacy=payload["LegacyDefault"]?.GetValue<bool>()==true;
        if(kind==Evolutions&&legacy)throw new InvalidDataException("El template de evoluciones requiere su contenido.");
        if(!legacy&&payload["Csv"] is null&&payload["CsvBase64"] is null)throw new InvalidDataException("Al template CSV le falta su contenido.");
        if(payload["Scope"] is not (JsonValue or JsonArray))throw new InvalidDataException("Al template CSV le falta su alcance.");
        if(kind==Moves&&payload["Settings"] is not JsonObject)throw new InvalidDataException("Al balance de movimientos le faltan sus ajustes.");
        if(Content(payload) is {} bytes&&payload["Source"]?["Sha256"]?.GetValue<string>() is {} sha&&!Convert.ToHexString(SHA256.HashData(bytes)).Equals(sha,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("El contenido del template CSV no coincide con su SHA-256.");
        if(payload["ContentSha256"]?.GetValue<string>() is {} content&&!content.Equals(ContentHash(payload),StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("El template CSV se modificó: no coincide con su huella.");
    }
    private static byte[]? Content(JsonObject payload)=>payload["Csv"]?.GetValue<string>() is {} text?Encoding.UTF8.GetBytes(text):
        payload["CsvBase64"]?.GetValue<string>() is {} b64?Convert.FromBase64String(b64):null;
    private static int[] Scope(JsonObject payload,IEnumerable<int> all)=>payload["Scope"] is JsonArray ids?ids.Select(n=>n!.GetValue<int>()).ToArray():all.ToArray();

    /// <summary>Applies the operation through the same editor service as the original application. Returns the changed values.</summary>
    internal static int Replay(GameProjectSession project,JsonObject payload,bool validateOnly)
    {
        using var replay=HistoryCapture.Suppress();
        Validate(payload);
        string kind=payload["TemplateKind"]!.GetValue<string>();byte[]? bytes=Content(payload);
        string folder=Path.Combine(Path.GetTempPath(),"definitive-template-"+Guid.NewGuid().ToString("N"));
        string? path=null;
        try
        {
            if(bytes is not null)
            {
                Directory.CreateDirectory(folder);
                // The original name keeps the provenance of the new history entry readable.
                path=Path.Combine(folder,SafeName(payload["Source"]?["FileName"]?.GetValue<string>()??"template.csv"));
                File.WriteAllBytes(path,bytes);
            }
            if(kind==Evolutions)
            {
                var service=new GameEvolutionService(project);
                var proposal=service.PreviewTemplate(path!,Scope(payload,service.Entries.Select(e=>e.Id)));
                CheckRules(payload,proposal.Parameters);
                if(!validateOnly)service.Apply(proposal);
                return proposal.Changes.Count;
            }
            var settings=payload["Settings"]!.Deserialize<BatchSettings>()??throw new InvalidDataException("Ajustes vacíos.");
            settings=settings with{Seed=0,TemplatePath=path};
            var moves=new GameMoveService(project);
            var preview=moves.PreviewMoves(BatchAction.MoveBalance,settings,Scope(payload,moves.Entries.Select(e=>e.Id)));
            CheckRules(payload,preview.Parameters);
            if(!validateOnly)moves.ApplyMovePreview(preview);
            return preview.Changes.Count;
        }
        finally{try{if(Directory.Exists(folder))Directory.Delete(folder,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
    /// <summary>The rows read now must be the rows read when the template was first applied (same parser, same names).</summary>
    private static void CheckRules(JsonObject payload,IReadOnlyDictionary<string,string> parameters)
    {
        if(payload["RulesSha256"]?.GetValue<string>() is not {} expected||!parameters.TryGetValue("TemplateRulesSha256",out var actual))return;
        if(!expected.Equals(actual,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("El template CSV se interpreta distinto en este proyecto (nombres o catálogo diferentes). No se aplicó.");
    }
}
