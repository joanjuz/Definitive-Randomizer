using System.IO;
using System.Text.Json.Nodes;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// The manual edits of the 3DS editors, described from what the journal commit already holds. Only the values the user
/// changed are kept, never the whole record, so a randomized result is not turned into a fixed value.
/// <list type="bullet">
/// <item><c>absolute</c>: the value means the same whatever the record holds.</item>
/// <item><c>relative</c>: its meaning depends on the structure of the record (slots, rows, flags).</item>
/// <item><c>after-random</c>: the record's file had been written by a randomization that still applies.</item>
/// </list>
/// The last two require their preconditions.
/// </summary>
internal static class HistoryManualCapture
{
    internal const string Absolute="absolute",Relative="relative",AfterRandom="after-random";
    private static readonly string[] Games=["XY","ORAS","SM","USUM"];
    /// <summary>Native mechanics save through record editors too; they are not manual data edits.</summary>
    private static readonly string[] Native=["GameDisguiseUnlockService","GameGen6PersistentItemsService","GameMegaAbilitySyncService","GameMultitypeUnlockService",
        "GameOPowerService","GamePersistentItemsService","GameRareCandyMultiUseService","GameRksUnlockService"];
    private static readonly string[] SlotEditors=["GameTrainerService","GameEncounterService","GameEvolutionService","GameEggMoveService","GameStaticEncounterService",
        "GameStaticEncounter6Service","GameFieldItems6Service","GameMegaEvolutionService"];

    internal static HistoryOperation? Describe(string root,string game,string module,string action,IReadOnlyDictionary<string,string> parameters,
        IReadOnlyList<BatchChange> changes,JsonObject? evidence,HistoryDocument history,Func<Guid,string?> operationOf,IReadOnlyList<FileChange> files)
    {
        if(!Games.Contains(game,StringComparer.OrdinalIgnoreCase)||files.Count==0)return null;
        JsonObject? config;bool structural;
        if(parameters.TryGetValue("ManualOperation",out var raw))
        {
            var operation=JsonNode.Parse(raw)!.AsObject();
            (config,structural)=FromOperation(operation["Kind"]!.GetValue<string>(),operation["Payload"] as JsonObject,evidence,changes);
        }
        else if(module=="Pokémon"&&action=="Editar Pokémon")
        {
            config=new(){["Kind"]="pokemon",["Edits"]=new JsonArray(changes.Select(c=>(JsonNode)new JsonObject{["Record"]=c.Id,["Field"]=c.Field,["Value"]=c.After,["Previous"]=c.Before}).ToArray())};
            structural=false;
        }
        else return null;
        if(config is null)return null;
        var (random,instances)=EarlierRandom(history,operationOf,files.Select(f=>HistoryCapture.Reference(root,f.Path)));
        Classify(config,random?AfterRandom:structural?Relative:Absolute,instances);
        string classification=config["Classification"]!.GetValue<string>();
        return HistoryCapture.Describe(root,new CapturedOperation("record.edit",config)
        {
            Preconditions=HistoryRecords.Before(root,files),Potential=classification==Absolute?"exact":"rules",
            Reason=classification==Absolute?null:"La edición depende del contenido anterior del registro."
        },files);
    }
    internal static void Classify(JsonObject config,string classification,IEnumerable<string>? instances=null)
    {
        config["Classification"]=classification;config["RequiresPreconditions"]=classification!=Absolute;
        if(instances is not null&&classification==AfterRandom)config["AfterRandom"]=new JsonArray(instances.Select(i=>(JsonNode)JsonValue.Create(i)!).ToArray());
    }
    /// <summary>Whether a randomization that still applies wrote any of these files. Older entries count even without an extension.</summary>
    internal static (bool Any,string[] Instances) EarlierRandom(HistoryDocument history,Func<Guid,string?> operationOf,IEnumerable<string> files)
    {
        var targets=files.ToHashSet(StringComparer.OrdinalIgnoreCase);var instances=new List<string>();bool any=false;
        foreach(var entry in EffectiveHistory.Entries(history.Entries))
        {
            if(!entry.Files.Any(f=>targets.Contains(f.Path.Replace('\\','/'))))continue;
            string? instance=operationOf(entry.Id);
            if(instance is null&&entry.Parameters.GetValueOrDefault("SeedPolicy")!="FreshPerRun"&&!entry.Action.StartsWith("Randomizar",StringComparison.Ordinal)&&
                !entry.Parameters.ContainsKey("GlobalTemplateSnapshot"))continue;
            any=true;if(instance is not null)instances.Add(instance);
        }
        return (any,instances.ToArray());
    }

    private static (JsonObject? Config,bool Structural) FromOperation(string kind,JsonObject? payload,JsonObject? evidence,IReadOnlyList<BatchChange> changes)
    {
        if(payload is null)return (null,false);
        var before=evidence?["Before"] as JsonObject;
        JsonArray Fields(JsonObject values,IEnumerable<string> names)=>new(names.Select(name=>
        {
            var edit=new JsonObject{["Field"]=name,["Value"]=values[name]?.DeepClone()};
            if(before?[name] is {} previous)edit["Previous"]=previous.DeepClone();
            return (JsonNode)edit;
        }).ToArray());
        switch(kind)
        {
            case "record":
            {
                string editor=payload["Editor"]!.GetValue<string>();
                if(Native.Contains(editor))return (null,false);
                var names=payload["Fields"]!.AsArray().Select(n=>n!.GetValue<string>()).ToArray();
                if(names.Length==0)return (null,false);
                return (new(){["Kind"]=kind,["Editor"]=editor,["Record"]=payload["Id"]!.DeepClone(),["Edits"]=Fields(payload["Values"]!.AsObject(),names)},
                    SlotEditors.Contains(editor)||names.Any(n=>n.Contains('.')));
            }
            case "move":
            {
                var names=payload["Fields"]!.AsArray().Select(n=>n!.GetValue<string>()).ToArray();
                return names.Length==0?(null,false):(new(){["Kind"]=kind,["Record"]=payload["Id"]!.DeepClone(),["Edits"]=Fields(payload["Values"]!.AsObject(),names)},false);
            }
            // Only the rows that were added or removed: untouched (possibly randomized) rows are not repeated.
            case "learnset":
                return evidence?["Added"] is JsonArray added&&evidence["Removed"] is JsonArray removed
                    ?(new(){["Kind"]=kind,["Record"]=payload["Id"]!.DeepClone(),["Added"]=added.DeepClone(),["Removed"]=removed.DeepClone(),["Reordered"]=evidence["Reordered"]?.DeepClone()},true):(null,false);
            case "typechart":
                return evidence?["Cells"] is JsonArray cells?(new(){["Kind"]=kind,["Edits"]=cells.DeepClone()},false):(null,false);
            case "machines7":
                return (new(){["Kind"]=kind,["Edits"]=new JsonArray(payload["Rows"]!.AsArray().Select(r=>(JsonNode)new JsonObject{["Record"]=r!["Number"]!.DeepClone(),["Field"]="MoveId",["Value"]=r["MoveId"]!.DeepClone()}).ToArray())},false);
            case "tutors7":
                return (new(){["Kind"]=kind,["Edits"]=TutorEdits(payload["Rows"]!.AsArray())},false);
            case "personal-flags":
                return (new(){["Kind"]=kind,["Edits"]=payload["Bits"]!.DeepClone()},true);
            default:return (null,false);
        }
    }
    /// <summary>A tutor row carries both values; only the one the user changed is kept.</summary>
    internal static JsonArray TutorEdits(JsonArray rows)
    {
        var edits=new JsonArray();
        foreach(var row in rows.OfType<JsonObject>())
        {
            if(row["MoveChanged"]?.GetValue<bool>()==true)edits.Add(new JsonObject{["Record"]=row["Number"]!.DeepClone(),["Field"]="MoveId",["Value"]=row["MoveId"]!.DeepClone()});
            if(row["PriceChanged"]?.GetValue<bool>()==true)edits.Add(new JsonObject{["Record"]=row["Number"]!.DeepClone(),["Field"]="Price",["Value"]=row["Price"]!.DeepClone()});
        }
        return edits;
    }
}
