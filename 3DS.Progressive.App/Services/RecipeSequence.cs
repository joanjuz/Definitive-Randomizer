using System.IO;
using System.Text.Json.Nodes;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// Ordered recipe (<c>ProgressiveApp.Sequence</c>, version 1). A recipe built from the history alone replays what the
/// project went through in the same order: groups of ordered operations (<c>ManualEdits.Operations</c> by key) and, at
/// most once, the recipe's own actions (the last applied Global Template), which keep the fixed technical order of the
/// original engine inside their step. Without a sequence a recipe runs as before: actions first, operations last.
/// The marker action <see cref="Marker"/> makes earlier versions reject the recipe explicitly instead of running it in
/// another order.
/// </summary>
internal static class RecipeSequence
{
    internal const string Marker="recipe.ordered-sequence",Node="Sequence";
    internal const int Version=1;
    private static readonly string[] Neutral=[Marker,ManualEditTemplate.ActionId,"rng.seed"];
    internal static bool Has(GlobalTemplateDocument doc)=>doc.Section("ProgressiveApp")?[Node] is JsonObject;
    private static bool RealActions(GlobalTemplateDocument doc)=>doc.Actions.Any(a=>!Neutral.Contains(a,StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// Builds the sequence from the operations captured from the history (<c>HistoryEntry</c>) and the position of the
    /// Global Template application whose snapshot is the recipe's base (null: no base; its actions go first).
    /// </summary>
    internal static void Build(GlobalTemplateDocument doc,HistoryDocument effective,Guid? applied)
    {
        var position=effective.Entries.Select((e,i)=>(e.Id.ToString("N"),i)).ToDictionary(p=>p.Item1,p=>p.i);
        int at=applied is {} id?effective.Entries.ToList().FindIndex(e=>e.Id==id):-1;
        var ops=ManualOperations.Read(doc);
        var timed=ops.Select((o,i)=>(Key:o["Key"]!.GetValue<string>(),Index:o["HistoryEntry"]?.GetValue<string>() is {} e&&position.TryGetValue(e,out int p)?p:-1,Order:i)).ToArray();
        var steps=new JsonArray();
        void Operations(IEnumerable<string> keys){var list=keys.ToArray();if(list.Length>0)steps.Add(new JsonObject{["Kind"]="operations",["Keys"]=new JsonArray(list.Select(k=>(JsonNode)JsonValue.Create(k)!).ToArray())});}
        var history=timed.Where(t=>t.Index>=0).OrderBy(t=>t.Index).ThenBy(t=>t.Order).ToArray();
        // Only operations applied before the recipe's actions need a sequence: otherwise the classic order (actions,
        // then operations in list order) is already the history's order, and the recipe stays readable by earlier versions.
        if(!history.Any(t=>t.Index<at))return;
        Operations(history.Where(t=>t.Index<at).Select(t=>t.Key));
        // Operations without a history entry belong to the base recipe and run inside its step, as when it was applied.
        if(RealActions(doc)||timed.Any(t=>t.Index<0))steps.Add(new JsonObject{["Kind"]="actions"});
        Operations(history.Where(t=>t.Index>=at).Select(t=>t.Key));
        var native=doc.Section("ProgressiveApp") as JsonObject??new();
        native[Node]=new JsonObject{["Version"]=Version,["Steps"]=steps};doc.SetSection("ProgressiveApp",native);
        var actions=doc.Section("Actions")!.AsArray();
        if(!actions.Any(a=>a?["Id"]?.GetValue<string>()==Marker))actions.Add(new JsonObject{["Id"]=Marker,["Parameters"]=new JsonObject()});
        doc.SetSection("Actions",actions);
    }

    internal static void Validate(GlobalTemplateDocument doc)
    {
        bool marker=doc.Actions.Contains(Marker,StringComparer.OrdinalIgnoreCase);
        if(doc.Section("ProgressiveApp")?[Node] is not JsonObject node){if(marker)throw new InvalidDataException("La receta ordenada no tiene su secuencia.");return;}
        if(!marker)throw new InvalidDataException("La secuencia de la receta requiere la acción "+Marker+".");
        if(node["Version"]?.GetValue<int>()!=Version)throw new InvalidDataException("Versión de secuencia no admitida.");
        if(node["Steps"] is not JsonArray steps)throw new InvalidDataException("La secuencia no tiene pasos.");
        var keys=ManualOperations.Read(doc).Select(o=>o["Key"]!.GetValue<string>()).ToHashSet();var seen=new HashSet<string>();int actions=0;
        foreach(var step in steps)
        {
            switch(step?["Kind"]?.GetValue<string>())
            {
                case "actions":actions++;break;
                case "operations":
                    if(step["Keys"] is not JsonArray list||list.Count==0)throw new InvalidDataException("Paso de operaciones vacío.");
                    foreach(var k in list){string key=k!.GetValue<string>();if(!keys.Contains(key)||!seen.Add(key))throw new InvalidDataException("La secuencia nombra una operación inexistente o repetida: "+key);}
                    break;
                default:throw new InvalidDataException("Paso de secuencia desconocido.");
            }
        }
        if(actions>1)throw new InvalidDataException("La secuencia ejecuta las acciones de la receta más de una vez.");
        if(actions==0&&(RealActions(doc)||keys.Count>seen.Count))throw new InvalidDataException("La secuencia no incluye las acciones u operaciones de la receta base.");
    }

    /// <summary>After choosing actions or operations (Global Template rows, profile sections): drop what is gone.</summary>
    internal static void Reconcile(GlobalTemplateDocument doc)
    {
        if(doc.Section("ProgressiveApp") is not JsonObject native||native[Node] is not JsonObject node)
        {
            if(doc.Actions.Contains(Marker,StringComparer.OrdinalIgnoreCase))doc.SelectActions(doc.Actions.Where(a=>a!=Marker).ToHashSet(StringComparer.OrdinalIgnoreCase));
            return;
        }
        var keys=ManualOperations.Read(doc).Select(o=>o["Key"]!.GetValue<string>()).ToHashSet();
        var steps=new JsonArray();var listed=new HashSet<string>();
        foreach(var step in node["Steps"]?.AsArray()??[])
        {
            if(step?["Kind"]?.GetValue<string>()=="operations")
            {
                var kept=step["Keys"]!.AsArray().Select(k=>k!.GetValue<string>()).Where(keys.Contains).ToArray();listed.UnionWith(kept);
                if(kept.Length>0)steps.Add(new JsonObject{["Kind"]="operations",["Keys"]=new JsonArray(kept.Select(k=>(JsonNode)JsonValue.Create(k)!).ToArray())});
            }
            else if(step?["Kind"]?.GetValue<string>()=="actions")steps.Add(new JsonObject{["Kind"]="actions"});
        }
        bool needsActions=RealActions(doc)||keys.Except(listed).Any();
        if(!needsActions)foreach(var step in steps.Where(s=>s?["Kind"]?.GetValue<string>()=="actions").ToArray())steps.Remove(step);
        else if(!steps.Any(s=>s?["Kind"]?.GetValue<string>()=="actions"))steps.Insert(0,new JsonObject{["Kind"]="actions"});
        node["Steps"]=steps;native[Node]=node;doc.SetSection("ProgressiveApp",native);
        if(!doc.Actions.Contains(Marker,StringComparer.OrdinalIgnoreCase))
        {var actions=doc.Section("Actions")!.AsArray();actions.Add(new JsonObject{["Id"]=Marker,["Parameters"]=new JsonObject()});doc.SetSection("Actions",actions);}
    }
}
