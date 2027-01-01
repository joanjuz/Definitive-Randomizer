using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// Randomizations and Batch tools applied from the editors, turned into ordered recipe operations that run through the
/// same service as the original application (<c>batch-action</c> for «Movimientos»/«Pokémon» Batch tools,
/// <c>editor-action</c> for an editor's «Randomizar»). Random operations draw a new seed on each run; their configuration
/// is what the recipe keeps, never their results.
/// </summary>
internal static class HistoryOperationCapture
{
    internal const string BatchKind="batch-action",EditorKind="editor-action",Format="DefinitiveRandomizer.HistoryOperation.v1";
    private static readonly string[] Meta=["Seed","SeedPolicy","Scope","ScopeAll","Dependencies","ActionId","Settings","Controls","TrainerTemplate","SectionKey",LevelUpRandomizationRecipe.ExcludedMoves];
    private static readonly HashSet<string> EditorActionIds=new(StringComparer.OrdinalIgnoreCase)
    {"trainers.randomize","egg-moves.randomize","evolutions.randomize","evolutions.every-level","evolutions.remove-trade","machines6.randomize","move-tutors.randomize","marts.randomize","marts.add-rare-candies",
     LevelUpRandomizationRecipe.ActionId};

    private static bool Plain(HistoryEntry e)=>e.Kind=="Action"&&!e.Parameters.ContainsKey("ManualOperation")&&!e.Parameters.ContainsKey("ManualEdits")&&
        !e.Parameters.ContainsKey("GlobalApplication")&&!e.Parameters.ContainsKey("GlobalTemplateSnapshot")&&!e.Parameters.ContainsKey("UndoOf")&&!TemplateApplicationHistory.IsTemplateEntry(e);

    // ---- «Movimientos» and «Pokémon» Batch tools ---------------------------------------------------------------------

    internal static BatchAction? BatchAction(HistoryEntry e)=>!Plain(e)||!e.Parameters.ContainsKey("Settings")?null:(e.Module,e.Action) switch
    {
        ("Movimientos","Randomizar movimientos")=>Models.BatchAction.MoveRandomize,("Movimientos","Modo Metrónomo")=>Models.BatchAction.Metronome,
        ("Pokémon","Randomizar Pokémon")=>Models.BatchAction.PersonalRandomize,("Pokémon","Modificar Pokémon")=>Models.BatchAction.PersonalModify,
        ("Pokémon","Excluir Shadow Tag y Arena Trap")=>Models.BatchAction.BanTrappingAbilities,_=>null
    };
    internal static JsonObject? CaptureBatch(HistoryEntry e,ICollection<string> missing)
    {
        var action=BatchAction(e)!.Value;var p=e.Parameters;string label=e.Module+" · "+e.Action+" ("+e.Id+")";
        var settings=JsonNode.Parse(p["Settings"])!.AsObject();string? path=settings["TemplatePath"]?.GetValue<string>();settings.Remove("TemplatePath");settings.Remove("Seed");
        var payload=new JsonObject{["Format"]=Format,["Action"]=action.ToString(),["Settings"]=settings,["Scope"]=Scope(p),
            ["Semantics"]=action==Models.BatchAction.BanTrappingAbilities?"Deterministic":"FreshPerRun",["HistoryEntry"]=e.Id.ToString()};
        if(settings["PersonalTemplate"]?.GetValue<bool>()==true)
        {
            // «Modificar Pokémon» with a stats CSV: the CSV travels in the operation (recorded by the history, or the same file).
            byte[]? bytes=p.TryGetValue("TemplateCSV",out var csv)?Encoding.UTF8.GetBytes(csv):p.TryGetValue("TemplateCSVBase64",out var b64)?Convert.FromBase64String(b64):null;
            string file=p.GetValueOrDefault("TemplateFile")??(path is null?"pokemon_stats.csv":Path.GetFileName(path));
            string? sha=p.GetValueOrDefault("TemplateSha256")??Dependency(p,file);
            if(bytes is null&&path is null)payload["LegacyDefault"]=true;
            else
            {
                if(bytes is null&&path is not null&&sha is not null&&File.Exists(path)&&OptionalTemplates.Sha256(path).Equals(sha,StringComparison.OrdinalIgnoreCase))bytes=File.ReadAllBytes(path);
                if(bytes is null||sha is not null&&!Convert.ToHexString(SHA256.HashData(bytes)).Equals(sha,StringComparison.OrdinalIgnoreCase))
                {missing.Add(label+": el historial no conserva el CSV de estadísticas "+file+" y ya no está disponible con el mismo SHA-256. Vuelve a aplicarlo para registrarlo.");return null;}
                payload["Template"]=Embedded(file,bytes);
                if(p.GetValueOrDefault("TemplateRulesSha256") is {} rules)payload["RulesSha256"]=rules;
            }
        }
        return new JsonObject{["Kind"]=BatchKind,["Key"]=BatchKind+":"+e.Id.ToString("N"),["Payload"]=payload};
    }

    // ---- editor randomizations ---------------------------------------------------------------------------------------

    /// <summary>An editor randomization that recorded its options and scope (the editor is checked against the project later).</summary>
    internal static bool IsEditorEntry(HistoryEntry e)=>Plain(e)&&BatchAction(e) is null&&e.Parameters.ContainsKey("Scope")&&
        (e.Parameters.TryGetValue("ActionId",out var id)?EditorActionIds.Contains(id):e.Action.StartsWith("Randomizar ",StringComparison.Ordinal))&&
        e.Parameters.Keys.Any(k=>!Meta.Contains(k)||k=="Controls");
    internal static JsonObject CaptureEditor(HistoryEntry e)
    {
        var options=new JsonObject();
        if(e.Parameters.TryGetValue("Controls",out var controls))foreach(var (k,v) in JsonNode.Parse(controls)!.AsObject())options[k]=v?.DeepClone();
        else foreach(var (k,v) in e.Parameters)if(!Meta.Contains(k)&&int.TryParse(v,System.Globalization.NumberStyles.Integer,System.Globalization.CultureInfo.InvariantCulture,out int n))options[k]=n;
        var payload=new JsonObject{["Format"]=Format,["Module"]=e.Module,["Action"]=e.Action,["ActionId"]=e.Parameters.GetValueOrDefault("ActionId"),["Options"]=options,
            ["Scope"]=Scope(e.Parameters),["Semantics"]="FreshPerRun",["HistoryEntry"]=e.Id.ToString()};
        if(e.Parameters.TryGetValue("TrainerTemplate",out var template))payload["Template"]=template;
        LevelUpRandomizationRecipe.CaptureExclusions(e,payload);
        return new JsonObject{["Kind"]=EditorKind,["Key"]=EditorKind+":"+e.Id.ToString("N"),["Payload"]=payload};
    }

    private static JsonNode Scope(IReadOnlyDictionary<string,string> p)=>p.GetValueOrDefault("ScopeAll")=="true"||p.GetValueOrDefault("Scope") is null or "All"?JsonValue.Create("All")!:
        new JsonArray(p["Scope"].Split(',',StringSplitOptions.RemoveEmptyEntries).Select(s=>(JsonNode)JsonValue.Create(int.Parse(s,System.Globalization.CultureInfo.InvariantCulture))!).ToArray());
    private static int[] Ids(JsonObject payload,IEnumerable<int> all)=>payload["Scope"] is JsonArray ids?ids.Select(n=>n!.GetValue<int>()).ToArray():all.ToArray();
    private static string? Dependency(IReadOnlyDictionary<string,string> p,string file)
    {
        if(!p.TryGetValue("Dependencies",out var raw))return null;
        try{return JsonNode.Parse(raw)?.AsArray().FirstOrDefault(d=>d?["FileName"]?.GetValue<string>()==file)?["Sha256"]?.GetValue<string>();}catch(JsonException){return null;}
    }
    private static JsonObject Embedded(string file,byte[] bytes)
    {
        var node=new JsonObject{["FileName"]=Path.GetFileName(file),["Sha256"]=Convert.ToHexString(SHA256.HashData(bytes))};
        string? text=null;try{text=new UTF8Encoding(false,true).GetString(bytes);}catch(DecoderFallbackException){}
        if(text is not null&&Encoding.UTF8.GetBytes(text).AsSpan().SequenceEqual(bytes))node["Csv"]=text;else node["CsvBase64"]=Convert.ToBase64String(bytes);
        return node;
    }

    // ---- validation and replay ---------------------------------------------------------------------------------------

    internal static void Validate(string kind,JsonObject p)
    {
        if(p["Format"]?.GetValue<string>()!=Format)throw new InvalidDataException("Operación del historial con formato desconocido.");
        if(p["Scope"] is not (JsonValue or JsonArray))throw new InvalidDataException("Operación del historial sin alcance.");
        if(kind==BatchKind)
        {
            if(!Enum.TryParse<BatchAction>(p["Action"]?.GetValue<string>(),out var action)||action is not (Models.BatchAction.MoveRandomize or Models.BatchAction.Metronome or Models.BatchAction.PersonalRandomize or Models.BatchAction.PersonalModify or Models.BatchAction.BanTrappingAbilities))
                throw new InvalidDataException("Acción de Batch desconocida.");
            if(p["Settings"] is not JsonObject)throw new InvalidDataException("Acción de Batch sin ajustes.");
            if(p["Template"] is JsonObject t&&!Convert.ToHexString(SHA256.HashData(Bytes(t))).Equals(t["Sha256"]?.GetValue<string>(),StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("El CSV de estadísticas incorporado no coincide con su SHA-256.");
        }
        else if(p["Options"] is not JsonObject||p["Module"]?.GetValue<string>() is not {Length:>0})throw new InvalidDataException("Randomización de editor sin opciones o sin editor.");
    }
    private static byte[] Bytes(JsonObject t)=>t["Csv"]?.GetValue<string>() is {} text?Encoding.UTF8.GetBytes(text):Convert.FromBase64String(t["CsvBase64"]!.GetValue<string>());

    /// <summary>Seed of a random operation: derived from the run seed (Batch sets one per ROM) so a ROM can be rebuilt; otherwise new.</summary>
    private static int Seed(string key)
    {
        if(!int.TryParse(Environment.GetEnvironmentVariable("DEFINITIVE_TEMPLATE_SEED"),out int run))return RandomNumberGenerator.GetInt32(int.MaxValue);
        return (int)(BitConverter.ToUInt32(SHA256.HashData(Encoding.UTF8.GetBytes(run+":"+key)))&int.MaxValue);
    }

    internal static int ReplayBatch(GameProjectSession project,string key,JsonObject p,bool validateOnly)
    {
        using var replay=HistoryCapture.Suppress();
        Validate(BatchKind,p);var action=Enum.Parse<BatchAction>(p["Action"]!.GetValue<string>());
        var settings=p["Settings"]!.Deserialize<BatchSettings>()??throw new InvalidDataException("Ajustes vacíos.");settings=settings with{Seed=Seed(key),TemplatePath=null};
        string? folder=null;
        try
        {
            if(p["Template"] is JsonObject t)
            {
                folder=Path.Combine(Path.GetTempPath(),"definitive-history-op-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
                string name=Path.GetFileName(t["FileName"]?.GetValue<string>()??"pokemon_stats.csv");foreach(char c in Path.GetInvalidFileNameChars())name=name.Replace(c,'_');
                string path=Path.Combine(folder,name.Length==0?"pokemon_stats.csv":name);File.WriteAllBytes(path,Bytes(t));settings=settings with{TemplatePath=path};
            }
            if(action is Models.BatchAction.MoveRandomize or Models.BatchAction.Metronome)
            {
                var moves=new GameMoveService(project);var preview=moves.PreviewMoves(action,settings,Ids(p,moves.Entries.Select(e=>e.Id)));
                if(!validateOnly)moves.ApplyMovePreview(preview);return preview.Changes.Count;
            }
            var personal=project.PreviewPersonal(action,settings,Ids(p,project.Entries.Select(e=>e.Index)));
            if(p["RulesSha256"]?.GetValue<string>() is {} rules&&personal.Parameters.GetValueOrDefault("TemplateRulesSha256") is {} actual&&!rules.Equals(actual,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("El CSV de estadísticas se interpreta distinto en este proyecto. No se aplicó.");
            if(!validateOnly)project.ApplyPersonalPreview(personal);return personal.Changes.Count;
        }
        finally{if(folder is not null)try{Directory.Delete(folder,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }

    /// <summary>The editor of the operation in this project, or why it cannot be reproduced here.</summary>
    internal static (IProjectEditor? Editor,string? Why) Resolve(GameProjectSession project,JsonObject p)
    {
        string module=p["Module"]!.GetValue<string>();IProjectEditor? editor=null;
        string? kind=p["Editor"]?.GetValue<string>();
        foreach(string candidate in kind is null?ManualOperations.RecordEditors:[kind])
        {
            try{var e=ManualOperations.Editor(project,candidate,module);if(e.Title==module){editor=e;break;}}
            catch(Exception ex) when(ex is InvalidDataException or IOException or ArgumentException or NotSupportedException or InvalidOperationException or KeyNotFoundException or NullReferenceException or IndexOutOfRangeException){}
        }
        if(editor is null)return (null,"no hay un editor «"+module+"» en este proyecto");
        // Option templates other than the trainers' are not recorded by the history: replaying would use other settings.
        if(editor is IOptionTemplateProjectEditor&&editor is not GameTrainerService)return (null,"«"+module+"» depende de un template de opciones que el historial no registra");
        if(editor is GameTrainerService&&p["Template"] is null)return (null,"la randomización de entrenadores no registró su template");
        var fields=editor.RandomOptions.SelectMany(g=>g.Fields).Select(f=>f.Key).ToHashSet();
        var recorded=p["Options"]!.AsObject().Select(o=>o.Key).ToHashSet();
        if(editor is not GameTrainerService&&!fields.All(k=>recorded.Contains(k)||LaterOptions.Is(k)))return (null,"el historial no registró todas las opciones de «"+module+"»");
        return (editor,null);
    }
    internal static int ReplayEditor(GameProjectSession project,JsonObject p,bool validateOnly,string? key=null)
    {
        using var replay=HistoryCapture.Suppress();
        Validate(EditorKind,p);
        // Level Up Moves (3DS) is not a record editor: it replays through its own service with a seed derived from the run.
        if(LevelUpRandomizationRecipe.IsOperation(p))return LevelUpRandomizationRecipe.Replay(project,p,Seed(key??EditorKind+":"+p["HistoryEntry"]),validateOnly);
        var (editor,why)=Resolve(project,p);
        if(editor is null)throw new InvalidDataException("No se puede reproducir «"+p["Module"]+" · "+p["Action"]+"»: "+why+".");
        // Trainers recorded the exact controls they ran with; the other editors their complete option set.
        var options=editor is GameTrainerService?new Dictionary<string,int>():EditorValues.Flatten(editor.RandomOptions);
        foreach(var (k,v) in p["Options"]!.AsObject())options[k]=v!.GetValue<int>();
        if(editor is GameTrainerService trainers)trainers.RestoreOptions(p["Template"]!.GetValue<string>());
        var proposal=editor.Preview(options,Ids(p,editor.Entries.Select(e=>e.Id)));
        if(!validateOnly)editor.Apply(proposal);return proposal.Changes.Count;
    }
}
