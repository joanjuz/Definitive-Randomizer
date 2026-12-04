using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;
internal sealed record MasterBatchState(BatchAction Action,BatchSettings Settings,int Scope);
public static class NativeMasterBatchBridge
{
    internal static readonly string[] ActionIds=["moves.randomize","moves.metronome","moves.balance","personal.randomize","personal.modify-all","pokemon-stats.apply"];
    internal static string ActionId(MasterBatchState state)=>state.Action switch
    {BatchAction.MoveRandomize=>"moves.randomize",BatchAction.Metronome=>"moves.metronome",BatchAction.MoveBalance=>"moves.balance",BatchAction.PersonalRandomize=>"personal.randomize",BatchAction.PersonalModify=>state.Settings.PersonalTemplate?"pokemon-stats.apply":"personal.modify-all",_=>throw new InvalidDataException("Acción nativa no admitida.")};
    internal static bool Selected(GlobalTemplateDocument document,string module)=>document.Section("ProgressiveApp")?["MasterBatches"]?[module] is JsonObject&&document.Actions.Any(id=>Group(id)==module);
    private static string? Group(string id)=>id.ToLowerInvariant() switch
    {"moves.randomize" or "moves.metronome" or "moves.balance"=>"Moves","personal.randomize" or "personal.modify-all" or "pokemon-stats.apply"=>"Personal",_=>null};
    internal static void Capture(GlobalTemplateDocument document,MasterBatchState state,int generation)
    {
        // A snapshot rebuilt from what the history applied is not replaced by options that were only configured.
        if(document.Section("ProgressiveApp")?["MasterBatches"]?[Group(ActionId(state))!]?["Origin"]?.GetValue<string>()==HistoryOrigin)return;
        Write(document,state,generation,null);
    }
    private const string HistoryOrigin="history";
    private static void Write(GlobalTemplateDocument document,MasterBatchState state,int generation,string? origin)
    {
        string module=Group(ActionId(state))!;
        var settings=state.Settings with{Seed=0};string? hash=null;JsonObject? embedded=null;
        if(state.Action==BatchAction.MoveBalance||settings.PersonalTemplate)
        {
            string path=Path.GetFullPath(settings.TemplatePath??(state.Action==BatchAction.MoveBalance?OptionalTemplates.LegacyMoveTemplate(generation):OptionalTemplates.LegacyStatsTemplate(generation)));
            byte[] bytes=File.ReadAllBytes(path);hash=Convert.ToHexString(SHA256.HashData(bytes));
            // The CSV travels inside the recipe; the path is only a hint for older versions on the same computer.
            if(settings.TemplatePath is not null)embedded=Embedded(path,bytes);
        }
        var native=document.Section("ProgressiveApp") as JsonObject??new();var batches=native["MasterBatches"] as JsonObject??new();
        var snapshot=batches[module] as JsonObject??new();var options=snapshot["Settings"] as JsonObject??new();foreach(var pair in JsonSerializer.SerializeToNode(settings)!.AsObject())options[pair.Key]=pair.Value?.DeepClone();snapshot["ActionId"]=ActionId(state);snapshot["Scope"]=state.Scope;snapshot["Settings"]=options;snapshot["TemplateSha256"]=hash;
        if(embedded is not null)snapshot["Template"]=embedded;else snapshot.Remove("Template");
        if(origin is not null)snapshot["Origin"]=origin;else snapshot.Remove("Origin");
        batches[module]=snapshot;native["MasterBatches"]=batches;document.SetSection("ProgressiveApp",native);
    }
    private static JsonObject Embedded(string path,byte[] bytes)
    {
        var node=new JsonObject{["FileName"]=Path.GetFileName(path),["Sha256"]=Convert.ToHexString(SHA256.HashData(bytes))};
        string? text=null;try{text=new System.Text.UTF8Encoding(false,true).GetString(bytes);}catch(System.Text.DecoderFallbackException){}
        if(text is not null&&System.Text.Encoding.UTF8.GetBytes(text).AsSpan().SequenceEqual(bytes))node["Csv"]=text;else node["CsvBase64"]=Convert.ToBase64String(bytes);
        return node;
    }
    /// <summary>The embedded CSV as a file of its own (content-addressed, outside the project), or null without one.</summary>
    private static string? Materialize(JsonObject node,string expected)
    {
        if(node["Template"] is not JsonObject template)return null;
        byte[] bytes=template["Csv"]?.GetValue<string>() is {} text?System.Text.Encoding.UTF8.GetBytes(text):Convert.FromBase64String(template["CsvBase64"]?.GetValue<string>()??throw new InvalidDataException("CSV incorporado vacío."));
        if(!Convert.ToHexString(SHA256.HashData(bytes)).Equals(expected,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("El CSV incorporado no coincide con su SHA-256.");
        string name=Path.GetFileName(template["FileName"]?.GetValue<string>()??"template.csv");foreach(char c in Path.GetInvalidFileNameChars())name=name.Replace(c,'_');if(name.Length==0)name="template.csv";
        string folder=Path.Combine(Path.GetTempPath(),"definitive-embedded-templates",expected.ToUpperInvariant());Directory.CreateDirectory(folder);
        string path=Path.Combine(folder,name);
        if(!File.Exists(path)||!OptionalTemplates.Sha256(path).Equals(expected,StringComparison.OrdinalIgnoreCase))File.WriteAllBytes(path,bytes);
        return path;
    }
    internal static MasterBatchState? Read(GlobalTemplateDocument document,string module)
    {
        if(document.Section("ProgressiveApp")?["MasterBatches"]?[module] is not JsonObject node)return null;
        string id=node["ActionId"]?.GetValue<string>()??"";if(Group(id)!=module)throw new InvalidDataException("Acción de snapshot incompatible: "+module);
        if(node["Settings"] is not JsonObject settings||!settings.Select(pair=>pair.Key).ToHashSet().SetEquals(typeof(BatchSettings).GetProperties().Select(property=>property.Name)))throw new InvalidDataException("Configuración nativa incompleta o desconocida: "+module);
        var value=settings.Deserialize<BatchSettings>(new JsonSerializerOptions{UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow})??throw new InvalidDataException("Opciones vacías.");if(value.StatSlots is null)throw new InvalidDataException("Faltan slots de estadísticas.");BatchAlgorithms.Validate(value);
        BatchAction action=id switch{"moves.randomize"=>BatchAction.MoveRandomize,"moves.metronome"=>BatchAction.Metronome,"moves.balance"=>BatchAction.MoveBalance,"personal.randomize"=>BatchAction.PersonalRandomize,_=>BatchAction.PersonalModify};
        if((id=="pokemon-stats.apply")!=value.PersonalTemplate&&module=="Personal")throw new InvalidDataException("La acción no coincide con el template Personal.");
        if(action==BatchAction.MoveBalance||value.PersonalTemplate)
        {
            if(node["TemplateSha256"]?.GetValue<string>() is not {} expected)throw new InvalidDataException("Falta el CSV o su SHA-256.");
            string path=Path.GetFullPath(value.TemplatePath??(action==BatchAction.MoveBalance?OptionalTemplates.LegacyMoveTemplate(document.Generation):OptionalTemplates.LegacyStatsTemplate(document.Generation)));
            bool found=false;
            if(document.Game.Equals("XY",StringComparison.OrdinalIgnoreCase)&&document.SourcePath is {} recipe)
            {
                string name=Path.GetFileName(path);
                string? bundled=OptionalTemplates.FindAsset([Path.Combine(Path.GetDirectoryName(recipe)!,"custom_balance_templates"),Path.GetDirectoryName(recipe)!],name,expected);
                if(bundled is not null&&OptionalTemplates.Sha256(bundled).Equals(expected,StringComparison.OrdinalIgnoreCase))
                {path=bundled;value=value with{TemplatePath=path};found=true;}
            }
            // The same file is used where it is; otherwise the CSV embedded in the recipe, which is what was configured.
            if(!found&&!(File.Exists(path)&&OptionalTemplates.Sha256(path).Equals(expected,StringComparison.OrdinalIgnoreCase))&&Materialize(node,expected) is {} embedded)
                return new(action,value with{TemplatePath=embedded},Scope(node));
            // Without an embedded copy, a CSV changed since the capture is only a warning (CheckAssets); the current file is used.
            if(!File.Exists(path))throw new FileNotFoundException("Falta el CSV del template.",path);
        }
        return new(action,value,Scope(node));
    }
    private static int Scope(JsonObject node){int scope=node["Scope"]?.GetValue<int>()??-1;if(scope is <0 or >2)throw new InvalidDataException("Alcance nativo inválido.");return scope;}

    // ---- history → recipe -------------------------------------------------------------------------------------------

    /// <summary>The engine action of a «Movimientos»/«Pokémon» batch entry recorded in the history, if it is one.</summary>
    internal static BatchAction? HistoryAction(HistoryEntry entry)
    {
        var p=entry.Parameters;
        if(!p.ContainsKey("Settings")||p.ContainsKey("ManualOperation")||p.ContainsKey("GlobalApplication")||p.ContainsKey("UndoOf")||TemplateApplicationHistory.IsTemplateEntry(entry))return null;
        return (entry.Module,entry.Action) switch
        {
            ("Movimientos","Randomizar movimientos")=>BatchAction.MoveRandomize,("Movimientos","Modo Metrónomo")=>BatchAction.Metronome,
            ("Pokémon","Randomizar Pokémon")=>BatchAction.PersonalRandomize,("Pokémon","Modificar Pokémon")=>BatchAction.PersonalModify,_=>null
        };
    }
    /// <summary>
    /// Rebuilds the Batch snapshot of each module from the last batch action that the effective history applied to it.
    /// Explicit configuration already in the recipe wins. What cannot be reproduced is reported in <paramref name="notes"/>.
    /// </summary>
    internal static void CaptureHistory(GlobalTemplateDocument document,IReadOnlyList<HistoryEntry> entries,ICollection<string> notes)
    {
        foreach(string module in new[]{"Moves","Personal"})
        {
            var applied=entries.Select(e=>(Entry:e,Action:HistoryAction(e))).Where(r=>r.Action is {} a&&(a is BatchAction.MoveRandomize or BatchAction.Metronome?"Moves":"Personal")==module).ToArray();
            if(applied.Length==0)continue;
            var (entry,action)=applied[^1];string label=entry.Module+" · "+entry.Action+" ("+entry.Id+")";
            var existing=document.Section("ProgressiveApp")?["MasterBatches"]?[module] as JsonObject;
            if(existing is not null&&existing["Origin"]?.GetValue<string>()!=HistoryOrigin||existing is null&&document.Actions.Any(id=>Group(id)==module))
            {notes.Add(label+": la receta ya tiene su propia configuración de este módulo y se conserva.");continue;}
            if(applied.Select(r=>r.Entry.Action+r.Entry.Parameters["Settings"]).Distinct().Count()>1)
                notes.Add((module=="Moves"?"Movimientos":"Pokémon")+": se aplicaron varias acciones de Batch; la receta reproduce la última ("+entry.Action+").");
            if(entry.Parameters.GetValueOrDefault("ScopeAll")!="true")
            {notes.Add(label+(entry.Parameters.ContainsKey("ScopeAll")?": se aplicó a una selección parcial; Batch solo reproduce el alcance «Todos».":": el historial no indica si cubrió toda la tabla. Vuelve a aplicarla para incluirla en la receta."));continue;}
            var settings=JsonSerializer.Deserialize<BatchSettings>(entry.Parameters["Settings"])!;
            if(settings.PersonalTemplate)
            {
                // The CSV recorded by the history is used first; an older entry needs the same file still in place.
                if(entry.Parameters.TryGetValue("TemplateCSV",out var csv)||entry.Parameters.ContainsKey("TemplateCSVBase64"))
                {
                    byte[] bytes=csv is not null?System.Text.Encoding.UTF8.GetBytes(csv):Convert.FromBase64String(entry.Parameters["TemplateCSVBase64"]);
                    string sha=Convert.ToHexString(SHA256.HashData(bytes));
                    var node=new JsonObject{["Template"]=Embedded(entry.Parameters.GetValueOrDefault("TemplateFile")??"pokemon_stats.csv",bytes)};
                    settings=settings with{TemplatePath=Materialize(node,sha)};
                }
                else
                {
                    string? path=settings.TemplatePath;string? sha=path is null?null:Dependency(entry,Path.GetFileName(path));
                    if(path is null||sha is null||!File.Exists(path)||!OptionalTemplates.Sha256(path).Equals(sha,StringComparison.OrdinalIgnoreCase))
                    {notes.Add(label+": el CSV de estadísticas ya no está disponible con el mismo SHA-256; no se incluyó.");continue;}
                }
            }
            var state=new MasterBatchState(action!.Value,settings,0);
            Write(document,state,document.Generation,HistoryOrigin);
            var actions=document.Section("Actions")!.AsArray();
            foreach(var row in actions.Where(row=>Group(row?["Id"]?.GetValue<string>()??"")==module).ToArray())actions.Remove(row);
            actions.Add(new JsonObject{["Id"]=ActionId(state),["Parameters"]=new JsonObject()});document.SetSection("Actions",actions);
        }
    }
    private static string? Dependency(HistoryEntry entry,string file)
    {
        if(!entry.Parameters.TryGetValue("Dependencies",out var raw))return null;
        try{return JsonNode.Parse(raw)?.AsArray().FirstOrDefault(d=>d?["FileName"]?.GetValue<string>()==file)?["Sha256"]?.GetValue<string>();}catch(JsonException){return null;}
    }
    internal static bool HasAllSelectedSnapshots(GlobalTemplateDocument document)=>document.Actions.Where(id=>ActionIds.Contains(id,StringComparer.OrdinalIgnoreCase)).All(id=>Selected(document,Group(id)!));
    internal static void ValidateDocument(GlobalTemplateDocument document)
    {
        foreach(string module in new[]{"Moves","Personal"})if(Selected(document,module))
        {
            var state=Read(document,module)!;var actions=document.Actions.Where(id=>Group(id)==module).ToArray();
            if(state.Scope!=0||actions.Length!=1||!actions[0].Equals(ActionId(state),StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("Batch nativo requiere alcance Todos y una acción coincidente por módulo: "+module);
        }
    }
    internal static void ValidateSession(GameProjectSession project,GlobalTemplateDocument document,bool forReplay=true)
    {
        ProjectFeatureAvailability.ValidateActions(project,document.Actions);
        if(forReplay)ValidateDocument(document);
        foreach(string module in new[]{"Moves","Personal"})if(forReplay?Selected(document,module):Read(document,module) is not null)
        {
            var state=Read(document,module)!;
            if(forReplay)_=Preview(project,module,state,1);
            else ValidateGeneration(project,state.Settings);
        }
    }
    private static void ValidateGeneration(GameProjectSession project,BatchSettings settings)
    {
        if(project.Generation==6&&settings.SetCall||project.Generation==7&&(settings.Hms||settings.FullHms)||!project.SupportsSpecialTutors&&(settings.SpecialTutors||settings.FullSpecialTutors))throw new InvalidDataException("Opciones de una generación incompatible.");
    }
    private static (BatchPreview Proposal,GameMoveService? Moves) Preview(GameProjectSession project,string module,MasterBatchState state,int seed)
    {
        var settings=state.Settings with{Seed=seed};
        ValidateGeneration(project,settings);
        if(module=="Personal")return(project.PreviewPersonal(state.Action,settings,project.Entries.Select(row=>row.Index).ToArray()),null);
        var moves=new GameMoveService(project);return(moves.PreviewMoves(state.Action,settings,moves.Entries.Select(row=>row.Id).ToArray()),moves);
    }
    public static void Execute(string root,string templateJson,int seed,string module)=>ExecuteSession(GameProjectSession.Open(root,recoverInterruptedSave:false),templateJson,seed,module);
    public static void ExecuteSession(GameProjectSession project,string templateJson,int seed,string module)
    {
        using var replay=HistoryCapture.Suppress();
        var document=GlobalTemplateDocument.Parse(templateJson,project.GameName,project.Generation,project.GameConfiguration.XY?Environment.GetEnvironmentVariable("DEFINITIVE_TEMPLATE_PATH"):null);ProjectFeatureAvailability.ValidateActions(project,document.Actions);ValidateDocument(document);
        if(!Selected(document,module))throw new InvalidDataException("No hay configuración nativa seleccionada: "+module);
        var result=Preview(project,module,Read(document,module)!,seed);
        if(result.Moves is {} moves)moves.ApplyMovePreview(result.Proposal);else project.ApplyPersonalPreview(result.Proposal);
    }
}
