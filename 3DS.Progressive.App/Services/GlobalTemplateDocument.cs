using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ThreeDS.Progressive.Services;

/// <summary>Lossless v1/coverage8 pk3DS Progressive compatibility: unknown fields
/// stay in the JSON; no implicit migration, auto-randomization or ROM writes.</summary>
internal sealed class GlobalTemplateDocument
{
    private readonly JsonObject _root;
    internal string? SourcePath {get;private set;}
    internal string Name => GetString("Name");
    internal string Game => GetString("Game");
    internal int Generation=>GetInt("Generation");
    internal int Coverage=>GetInt("ActionCoverageVersion");
    internal int Version=>GetInt("Version");
    internal IReadOnlyList<string> Actions=>_root["Actions"] is JsonArray actions
        ?actions.Select(a=>a?["Id"]?.GetValue<string>()??"").ToArray():[];
    internal int SettingsCount=>_root["RandSettings"] is JsonArray rows?rows.Count:0;
    internal int TrainerCapCount=>_root["Trainer"]?["LevelCaps"]?["Trainers"] is JsonArray a?a.Count:0;
    internal int TrainerMoveRuleCount=>_root["Trainer"]?["TrainerMoveRules"]?["Trainers"] is JsonArray b?b.Count:0;
    internal int PlayerCapCount=>_root["LevelCaps"]?["Entries"] is JsonArray c?c.Count:0;
    internal int AssetCount=>_root["Assets"] is JsonArray d?d.Count:0;
    internal string Sha256=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ToJson())));
    internal string ToJson()=>_root.ToJsonString(new JsonSerializerOptions{WriteIndented=true});
    private string GetString(string key)=>_root[key]?.GetValue<string>()??"";
    private int GetInt(string key)=>_root[key]?.GetValue<int>()??0;
    private GlobalTemplateDocument(JsonObject root,string? source=null){_root=root;SourcePath=source;}
    internal static GlobalTemplateDocument Load(string path,string expectedGame,int expectedGeneration)
    {
        if(!File.Exists(path))throw new FileNotFoundException("No existe el template.",path);
        var info=new FileInfo(path);
        if(info.Length>15_000_000)throw new InvalidDataException("Template supera el límite seguro de 15 MB.");
        var json=File.ReadAllText(path,Encoding.UTF8);
        // A project history exported from «Historial» is also accepted: it becomes the template that «Crear desde historial» would build.
        if(ProjectHistory.TryParseExport(json) is { } history)return FromHistory(history,expectedGame,expectedGeneration,null,path);
        return Parse(json,expectedGame,expectedGeneration,path);
    }
    /// <summary>
    /// The template of a project history: the loaded template (or else the last applied Global Template snapshot, or else a partial
    /// empty one) plus the editor actions and manual edits recorded afterwards.
    /// </summary>
    internal static GlobalTemplateDocument FromHistory(HistoryDocument history,string expectedGame,int expectedGeneration,GlobalTemplateDocument? loaded,string? source=null)
    {
        if(!string.Equals(history.Game,expectedGame,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"El historial es de {history.Game} y el proyecto abierto es {expectedGame}.");
        // Reverted («Deshacer») entries stay in the audit trail but no longer feed the template.
        history=EffectiveHistory.Of(history);
        var applied=history.Entries.LastOrDefault(entry=>entry.Parameters.ContainsKey("GlobalTemplateSnapshot"));
        var template=loaded?.Clone()??(applied is null?Empty(expectedGame,expectedGeneration):
            Parse(applied.Parameters["GlobalTemplateSnapshot"],expectedGame,expectedGeneration,
                string.IsNullOrEmpty(applied.Parameters.GetValueOrDefault("GlobalTemplateSource"))?null:applied.Parameters["GlobalTemplateSource"]));
        if(loaded is null&&applied is null)
        {
            var extension=template.Section("ProgressiveApp") as JsonObject??new();
            extension["PartialSnapshot"]=true;template.SetSection("ProgressiveApp",extension);
        }
        // A recipe built from the history alone replays it in order; merging into a loaded template keeps the previous semantics.
        bool ordered=loaded is null;
        template.MergeHistoryActions(history,ordered);
        if(ordered)RecipeSequence.Build(template,history,applied?.Id);
        // Preserve the explicit opt-in when rebuilding settings after restarting the application.
        var recent=applied is null?history.Entries:history.Entries.SkipWhile(entry=>entry.Id!=applied.Id).Skip(1);
        var martEntry=recent.LastOrDefault(entry=>!string.IsNullOrEmpty(entry.Parameters.GetValueOrDefault("Gen7MartRecipe")));
        if(loaded is null&&martEntry is not null)
        {
            var saved=Parse(martEntry.Parameters["Gen7MartRecipe"],expectedGame,expectedGeneration);
            NativeGen7MartBridge.Capture(template,NativeGen7MartBridge.Read(saved)!);
        }
        var mintEntry=recent.LastOrDefault(entry=>entry.Parameters.ContainsKey(UsumMintItemPolicy.Node));
        if(loaded is null&&mintEntry is not null)UsumMintItemPolicy.Capture(template,mintEntry.Parameters[UsumMintItemPolicy.Node]=="true");
        if(loaded is null&&expectedGeneration==6&&expectedGame.Equals("XY",StringComparison.OrdinalIgnoreCase))
        {
            var current=pk3DS.Core.Modding.Research.Gen6MintExecutionContract.ReadOptions(template.ToJson());
            var marts=recent.LastOrDefault(entry=>entry.Parameters.ContainsKey("Gen6MintItems.IncludeMarts"));
            var field=recent.LastOrDefault(entry=>entry.Parameters.ContainsKey("Gen6MintItems.IncludeFieldItems"));
            if(marts is not null||field is not null)Gen6MintItemPolicy.Capture(template,
                marts?.Parameters["Gen6MintItems.IncludeMarts"]=="true"||(marts is null&&current.IncludeMarts),
                field?.Parameters["Gen6MintItems.IncludeFieldItems"]=="true"||(field is null&&current.IncludeFieldItems));
        }
        if(source is not null)template.SourcePath=source;
        return template;
    }
    internal static GlobalTemplateDocument Parse(string json,string expectedGame,int expectedGeneration,
        string? source=null)
    {
        var root=JsonNode.Parse(json) as JsonObject
            ??throw new InvalidDataException("El template global debe tener un objeto JSON raíz.");
        var doc=new GlobalTemplateDocument(root,source);
        doc.Validate(expectedGame,expectedGeneration);
        return doc;
    }
    internal static GlobalTemplateDocument Empty(string game,int generation)=>
        new(new JsonObject
        {
            ["Version"]=1,["ActionCoverageVersion"]=8,
            ["Name"]="Definitive Randomizer · Configuración actual",
            ["Game"]=game,["Generation"]=generation,
            ["SavedUtc"]=DateTime.UtcNow.ToString("O"),
            ["RandSettings"]=new JsonArray(),
            ["Trainer"]=null,["Wild"]=null,["LevelCaps"]=null,
            ["Actions"]=new JsonArray(),["Assets"]=new JsonArray()
        });
    internal void Validate(string game,int generation)
    {
        if(Version!=1)throw new InvalidDataException($"Formato global {Version} no admitido. Se requiere Version=1.");
        if(Generation!=generation)
            throw new InvalidDataException($"Template de generación {Generation}; el proyecto es generación {generation}.");
        if(!string.Equals(Game,"ANY",StringComparison.OrdinalIgnoreCase)
            &&!string.Equals(Game,game,StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"Template {Game}; el proyecto cargado es {game}.");
        if(_root["RandSettings"] is not JsonArray || _root["Actions"] is not JsonArray ||
            _root["Assets"] is not JsonArray)
            throw new InvalidDataException("Faltan RandSettings, Actions o Assets como listas JSON.");
        ManualEditTemplate.Validate(this);
        RecipeSequence.Validate(this);
        var actions=(JsonArray)_root["Actions"]!;
        var ids=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(var action in actions)
        {
            if(action is not JsonObject obj ||
                obj["Id"] is null||string.IsNullOrWhiteSpace(obj["Id"]!.GetValue<string>()))
                throw new InvalidDataException("Hay acciones sin ID válido.");
            string id=obj["Id"]!.GetValue<string>();
            if(!ids.Add(id))throw new InvalidDataException("Acción repetida en template: "+id);
            if(obj["Parameters"] is not JsonObject)
                throw new InvalidDataException(id+" no contiene Parameters en formato JSON.");
        }
        if(_root["LevelCaps"] is JsonObject caps && caps["Entries"] is JsonArray capRows
            &&capRows.Count>128)
            throw new InvalidDataException("Player Level Caps supera el máximo de 128 checkpoints.");
        foreach(JsonNode? node in (JsonArray)_root["Assets"]!)
            if(node is JsonObject asset &&
               (asset["FileName"]?.GetValue<string>()??"") is string name && name.Length>0 &&
               (Path.GetFileName(name)!=name||name.Contains("..",StringComparison.Ordinal)))
                throw new InvalidDataException("Asset con ruta no segura: "+name);
    }
    internal void Rename(string name)
    {
        if(string.IsNullOrWhiteSpace(name))throw new ArgumentException("El nombre no puede quedar vacío.");
        _root["Name"]=name.Trim();
    }
    internal void SelectActions(IReadOnlySet<string> selected)
    {
        if(_root["Actions"] is not JsonArray actions)return;
        // The marker of an ordered recipe is not a choice: it follows its sequence.
        bool ordered=RecipeSequence.Has(this);
        var filtered=actions.Where(a=>a is JsonObject obj&&(selected.Contains(
            obj["Id"]?.GetValue<string>()??"")||ordered&&obj["Id"]?.GetValue<string>()==RecipeSequence.Marker)).Select(a=>a!.DeepClone()).ToArray();
        _root["Actions"]=new JsonArray(filtered);
        if(ordered)RecipeSequence.Reconcile(this);
    }
    internal void MergeHistoryActions(ProjectHistory history)=>MergeHistoryActions(history.Read());
    internal void MergeHistoryActions(HistoryDocument history,bool ordered=false)
    {
        history=EffectiveHistory.Of(history);
        ManualEditTemplate.Capture(this, history, ordered);
        var actions=(JsonArray)_root["Actions"]!;
        var current=Actions.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added=new Dictionary<string,JsonObject>(StringComparer.OrdinalIgnoreCase);
        var notes=new List<string>();
        bool based=_root["ProgressiveApp"]?["PartialSnapshot"]?.GetValue<bool>()!=true;
        foreach(var entry in history.Entries)
        {
            if(entry.Parameters.ContainsKey("ManualOperation")||entry.Parameters.ContainsKey("ManualEdits"))continue;
            // Restoring a local map backup cannot travel: it is always reported, also over a loaded template.
            if(entry.Parameters.GetValueOrDefault("ActionId") is {} restoration&&restoration.StartsWith("map3ds.",StringComparison.Ordinal)&&restoration.EndsWith(".restore",StringComparison.Ordinal))
            {notes.Add(entry.Module+" · "+entry.Action+" ("+entry.Id+"): restaura un respaldo local y no se puede reproducir; no se incluyó.");continue;}
            // A CSV template is replayed by «manual-edits.apply» with its own rules; its id would run the bundled default instead.
            if(TemplateApplicationHistory.IsTemplateEntry(entry))continue;
            // Batch tools of «Movimientos» and «Pokémon» become their native snapshot below (ordered: operations).
            if(NativeMasterBatchBridge.HistoryAction(entry) is not null)continue;
            if(ordered&&(HistoryOperationCapture.BatchAction(entry) is not null||HistoryOperationCapture.IsEditorEntry(entry)))continue;
            // Merged into a loaded template, a Level Up randomization of the editor has no equivalent original configuration
            // (its options and exclusions are not the legacy form's): reported as before, never run with other settings.
            if(LevelUpRandomizationRecipe.IsHistoryEntry(entry))
            {notes.Add(entry.Module+" · "+entry.Action+" ("+entry.Id+"): no tiene una acción de receta equivalente y no se incluyó; una receta creada solo desde el historial la reproduce.");continue;}
            if(!entry.Parameters.TryGetValue("ActionId",out string? id)||string.IsNullOrWhiteSpace(id))
            {
                if(entry.Kind=="Action"&&!entry.Parameters.ContainsKey("GlobalTemplateSnapshot")&&!entry.Parameters.ContainsKey("UndoOf")&&!entry.Parameters.ContainsKey("RecordTemplateUse"))
                    notes.Add(entry.Module+" · "+entry.Action+" ("+entry.Id+"): no tiene una acción de receta equivalente y no se incluyó.");
                continue;
            }
            if(id is "usum.nature-mints.install" or "usum.nature-mints.icons.install" or "oras.nature-mints.install" or "oras.nature-mints.icons.install")continue;
            if(Game.Equals("XY",StringComparison.OrdinalIgnoreCase)&&Generation==6&&id==Gen6NatureMintService.ActionId)
                id=pk3DS.Core.Modding.Research.Gen6MintExecutionContract.InstallAction;
            // The native X/Y mechanics record their effective parameters flat in the entry (not as ActionParameters): the
            // recipe takes them from there, in history order. Whether each one is still installed is checked against the
            // project in VerifyCoverage; an entry alone never proves it.
            if(Game.Equals("XY",StringComparison.OrdinalIgnoreCase)&&Generation==6&&Gen6MintRecipeBridge.ActionIds.Contains(id,StringComparer.OrdinalIgnoreCase))
            {
                var mechanic=Gen6MintRecipeBridge.FromHistoryEntry(id,entry.Parameters);
                if(added.TryGetValue(id,out var previous))
                {
                    // A later application replaces the earlier one; a removal (Enable=0) takes the action out of the recipe.
                    if(mechanic is null){actions.Remove(previous);added.Remove(id);current.Remove(id);}
                    else previous["Parameters"]=mechanic;
                }
                else if(mechanic is not null&&current.Add(id))
                {
                    var row=new JsonObject{["Id"]=id,["Parameters"]=mechanic};
                    actions.Add(row);added[id]=row;
                }
                continue;
            }
            // An ordered recipe from the history has no settings for engine actions applied outside a Global Template:
            // only actions that need none are kept; the rest are reported instead of running with other settings.
            // With an applied Global Template as base, that recipe configures the action (previous semantics).
            if(ordered&&!based&&!entry.Parameters.ContainsKey("GlobalApplication")&&!NativeRecipeCompletion.SettingsFree(Generation,Game).Contains(id,StringComparer.OrdinalIgnoreCase)&&!current.Contains(id))
            {notes.Add(entry.Module+" · "+entry.Action+" ("+id+"): se aplicó sin una configuración que la receta pueda reproducir y no se incluyó.");continue;}
            var parameters=entry.Parameters.TryGetValue("ActionParameters",out var payload)?JsonNode.Parse(payload):null;
            if(!current.Add(id))
            {
                // A recipe runs each action once. A later application with other parameters is what the project shows now.
                if(added.TryGetValue(id,out var row)&&parameters is not null&&!JsonNode.DeepEquals(row["Parameters"],parameters))
                {row["Parameters"]=parameters;notes.Add(id+": se aplicó varias veces con parámetros distintos; la receta conserva los de la última aplicación.");}
                continue;
            }
            // USUM installation remains audit-only. XY exposes explicit opt-in install
            // actions; their bootstrap still validates the native dependencies.
            // History records demonstrate that a module ran, but do not invent missing
            // legacy RandSettings or detailed action parameter payloads.
            var action=new JsonObject{["Id"]=id,["Parameters"]=parameters??new JsonObject()};
            actions.Add(action);added[id]=action;
        }
        if(!ordered)NativeMasterBatchBridge.CaptureHistory(this,history.Entries,notes);
        int applications=history.Entries.Count(e=>e.Parameters.ContainsKey("GlobalTemplateSnapshot"));
        if(applications>1)notes.Add($"Se aplicaron {applications} Global Templates: la receta parte del último; los anteriores solo se reproducen en lo que él también configura.");
        // What the history applied but the recipe cannot reproduce is stated, never invented; it does not block the recipe.
        var native=Section("ProgressiveApp") as JsonObject??new();
        if(notes.Count>0)native["HistoryCoverage"]=new JsonObject{["Version"]=1,["Notes"]=new JsonArray(notes.Distinct().Select(n=>(JsonNode)JsonValue.Create(n)!).ToArray())};
        else native.Remove("HistoryCoverage");
        if(_root["ProgressiveApp"] is not null||native.Count>0)SetSection("ProgressiveApp",native);
    }
    /// <summary>
    /// Checks against the open project the editor randomizations taken from the history: one this project cannot replay with
    /// the recorded settings is removed and reported, never run with other settings.
    /// </summary>
    internal void VerifyCoverage(GameProjectSession project)
    {
        VerifyXyMechanics(project);
        var native=Section("ProgressiveApp") as JsonObject;if(native?["ManualEdits"]?["Operations"] is not JsonArray operations)return;
        var notes=HistoryCoverageNotes.ToList();var kept=new JsonArray();
        foreach(var op in operations.OfType<JsonObject>())
        {
            if(op["Kind"]?.GetValue<string>()==HistoryOperationCapture.EditorKind&&op["Payload"] is JsonObject levelUp&&LevelUpRandomizationRecipe.IsOperation(levelUp))
            {
                if(LevelUpRandomizationRecipe.Unsupported(project,levelUp) is {} why){notes.Add(levelUp["Module"]+" · "+levelUp["Action"]+": "+why+"; no se incluyó.");continue;}
            }
            else if(op["Kind"]?.GetValue<string>()==HistoryOperationCapture.EditorKind&&op["Payload"] is JsonObject p)
            {
                var (editor,why)=HistoryOperationCapture.Resolve(project,p);
                if(editor is null){notes.Add(p["Module"]+" · "+p["Action"]+": "+why+"; no se incluyó.");continue;}
                p["Editor"]=editor.GetType().Name;
            }
            kept.Add(op.DeepClone());
        }
        bool orderKept=ManualOrder.Accredited(native["ManualEdits"] as JsonObject);
        native["ManualEdits"]!["Operations"]=kept;
        ManualOrder.Set(native["ManualEdits"]!.AsObject(),orderKept);
        if(notes.Count>0)native["HistoryCoverage"]=new JsonObject{["Version"]=1,["Notes"]=new JsonArray(notes.Distinct().Select(n=>(JsonNode)JsonValue.Create(n)!).ToArray())};
        SetSection("ProgressiveApp",native);
        if(RecipeSequence.Has(this))RecipeSequence.Reconcile(this);
    }
    /// <summary>
    /// X/Y native mechanics (Player Level Caps, nature mints, mint icons, Persistent Items) taken from the history stay in the
    /// recipe only while the open project really has them installed: an action whose installation is not found (undone,
    /// partial or never applied here) is removed and reported, and the caps take the table installed in the project.
    /// </summary>
    private void VerifyXyMechanics(GameProjectSession project)
    {
        if(project.Generation!=6||!Game.Equals("XY",StringComparison.OrdinalIgnoreCase)||!Actions.Any(id=>Gen6MintRecipeBridge.ActionIds.Contains(id,StringComparer.OrdinalIgnoreCase)))return;
        // Only the actions the history contributed are checked: a recipe loaded from a Global Template keeps its own semantics.
        if(Section("ProgressiveApp")?["PartialSnapshot"]?.GetValue<bool>()!=true)return;
        var notes=HistoryCoverageNotes.ToList();var kept=new JsonArray();bool changed=false;
        foreach(var row in ((JsonArray)Section("Actions")!).OfType<JsonObject>())
        {
            string id=row["Id"]?.GetValue<string>()??"";
            if(!Gen6MintRecipeBridge.ActionIds.Contains(id,StringComparer.OrdinalIgnoreCase)){kept.Add(row.DeepClone());continue;}
            string? why=Gen6MintRecipeBridge.InstalledProblem(project,id,row);
            if(why is null)kept.Add(row.DeepClone());
            else{notes.Add(id+": "+why+"; no se incluyó en la receta.");changed=true;}
        }
        if(!changed&&notes.Count==HistoryCoverageNotes.Count){SetSection("Actions",kept);return;}
        SetSection("Actions",kept);
        var native=Section("ProgressiveApp") as JsonObject??new();
        native["HistoryCoverage"]=new JsonObject{["Version"]=1,["Notes"]=new JsonArray(notes.Distinct().Select(n=>(JsonNode)JsonValue.Create(n)!).ToArray())};
        SetSection("ProgressiveApp",native);
        if(RecipeSequence.Has(this))RecipeSequence.Reconcile(this);
    }
    /// <summary>Whether the recipe reproduces everything the history applied (nothing reported, nothing missing).</summary>
    internal bool CoverageComplete=>HistoryCoverageNotes.Count==0&&_root["ProgressiveApp"]?["ManualEdits"]?["MissingHistoryPayloads"] is not JsonArray{Count:>0};
    /// <summary>History applications that the recipe does not reproduce (empty when it reproduces all of them).</summary>
    internal IReadOnlyList<string> HistoryCoverageNotes=>_root["ProgressiveApp"]?["HistoryCoverage"]?["Notes"] is JsonArray notes?notes.Select(n=>n!.GetValue<string>()).ToArray():[];
    internal GlobalTemplateDocument Clone()=>new((JsonObject)_root.DeepClone(),SourcePath);
    internal JsonNode? Section(string key)=>_root[key]?.DeepClone();
    internal void SetSection(string key,JsonNode? value)=>_root[key]=value?.DeepClone();
    internal void Save(string path)
    {
        if(SourcePath is not null &&
            string.Equals(Path.GetFullPath(SourcePath),Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Guardar en una ruta nueva para preservar el template fuente.");
        string? folder=Path.GetDirectoryName(Path.GetFullPath(path));
        if(folder is not null)Directory.CreateDirectory(folder);
        ManualResourceReplay.ExportDependencies(this,path);
        // External CSVs and lists travel inside the recipe when the same file (same SHA-256) is available here.
        RecipeDependencies.Embed(this);
        File.WriteAllText(path,ToJson(),new UTF8Encoding(false));
    }
    internal IReadOnlyList<string> CheckAssets(IEnumerable<string> directories)
    {
        var messages=new List<string>();
        foreach(var entry in (JsonArray)_root["Assets"]!)
        {
            if(entry is not JsonObject asset)continue;
            string file=asset["FileName"]?.GetValue<string>()??"";
            string expected=asset["Sha256"]?.GetValue<string>()??"";
            if(file.Length==0)continue;
            string? found=OptionalTemplates.FindAsset(directories,file,expected);
            // An embedded copy that matches its SHA-256 is what runs (RecipeDependencies); the local file is not needed.
            if(RecipeDependencies.Embedded(asset) is not null&&(found is null||!OptionalTemplates.Sha256(found).Equals(expected,StringComparison.OrdinalIgnoreCase)))continue;
            if(found is null){messages.Add($"No se encontró el asset: {file}");continue;}
            string hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(found)));
            if(!hash.Equals(expected,StringComparison.OrdinalIgnoreCase))
                messages.Add($"SHA-256 distinto en {file}: no aplicar automáticamente.");
        }
        return messages;
    }
}
