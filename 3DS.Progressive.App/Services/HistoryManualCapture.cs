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
/// The last two are marked as requiring their preconditions. Since P1.4-D1 the profile decides which ones are really needed from
/// the contract (<see cref="Structural"/>): an edit that does not depend on the structure of its record keeps the fingerprints only
/// as evidence of the state it was made over, also after a randomization.
/// </summary>
internal static class HistoryManualCapture
{
    internal const string Absolute="absolute",Relative="relative",AfterRandom="after-random";
    private static readonly string[] Games=["XY","ORAS","SM","USUM"];
    /// <summary>Native mechanics save through record editors too; they are not manual data edits.</summary>
    internal static readonly string[] Native=["GameDisguiseUnlockService","GameGen6PersistentItemsService","GameGen6MegaAbilitySyncService","GameMegaAbilitySyncService","GameMultitypeUnlockService",
        "GameOPowerService","GamePersistentItemsService","GameRareCandyMultiUseService","GameCodeTweaksService","GameRksUnlockService"];
    private static readonly string[] SlotEditors=["GameTrainerService","GameEncounterService","GameEvolutionService","GameEggMoveService","GameStaticEncounterService",
        "GameStaticEncounter6Service","GameFieldItems6Service","GameMegaEvolutionService"];

    internal static HistoryOperation? Describe(string root,string game,string module,string action,IReadOnlyDictionary<string,string> parameters,
        IReadOnlyList<BatchChange> changes,JsonObject? evidence,HistoryDocument history,Func<Guid,string?> operationOf,IReadOnlyList<FileChange> files,
        Func<Guid,HistoryOperationRecord?>? recordOf=null)
    {
        if(!Games.Contains(game,StringComparer.OrdinalIgnoreCase)||files.Count==0)return null;
        var config=Config(module,action,parameters,changes,evidence);
        if(config is null)return null;
        var (random,instances)=EarlierRandom(history,operationOf,files.Select(f=>HistoryCapture.Reference(root,f.Path)),recordOf,config);
        Classify(config,random?AfterRandom:ReadsStructure(config)?Relative:Absolute,instances);
        string classification=config["Classification"]!.GetValue<string>();
        return HistoryCapture.Describe(root,new CapturedOperation("record.edit",config)
        {
            Preconditions=HistoryRecords.Before(root,files),Potential=classification==Absolute?"exact":"rules",
            Reason=classification==Absolute?null:"La edición depende del contenido anterior del registro."
        },files);
    }
    /// <summary>
    /// The configuration of a manual edit from what the editor scoped for its commit (only the values the user changed), without
    /// classification. Null when the commit is not a manual data edit of the 3DS editors.
    /// </summary>
    internal static JsonObject? Config(string module,string action,IReadOnlyDictionary<string,string> parameters,IReadOnlyList<BatchChange> changes,JsonObject? evidence)
    {
        if(parameters.TryGetValue("ManualOperation",out var raw))
        {
            var operation=JsonNode.Parse(raw)!.AsObject();
            return FromOperation(operation["Kind"]!.GetValue<string>(),operation["Payload"] as JsonObject,evidence);
        }
        if(module=="Pokémon"&&action=="Editar Pokémon")
            return new(){["Kind"]="pokemon",["Edits"]=new JsonArray(changes.Select(c=>(JsonNode)new JsonObject{["Record"]=c.Id,["Field"]=c.Field,["Value"]=c.After,["Previous"]=c.Before}).ToArray())};
        return GameItemService.PriceEdit(module,action,parameters,changes);
    }
    /// <summary>
    /// Whether the meaning of an edit depends on the structure of its record (slots, rows, flags). The contract decides it from the
    /// kind, editor and fields, never from a declared <c>Classification</c>: such an edit needs the records it was made over (P1.4-D1).
    /// </summary>
    /// <summary>
    /// Whether the edit's meaning depends on the structure of its records (slots, rows, bits): its classification, as the editor
    /// describes it with the project at hand. Used to classify a capture and the run of a profile.
    /// </summary>
    internal static bool ReadsStructure(JsonObject config)=>Text(config["Kind"]) switch
    {
        "record"=>SlotEditors.Contains(Text(config["Editor"]))||(config["Edits"] as JsonArray??[]).Any(e=>Text(e?["Field"])?.Contains('.')!=false),
        "pokemon" or "move" or "typechart" or "machines7" or "tutors7" or GameItemService.PriceKind=>false,
        _=>true,
    };
    /// <summary>
    /// Whether the edit's record conditions are needed when it is rebuilt or run from a profile (P1.4-D1). Only a recognized value
    /// edit, completely described with fields that can be accredited without the project, is not: Pokémon and move fields are those of
    /// <see cref="PersonalValues"/> and <see cref="MoveValues"/> (as the editors name their changes), cells and rows those of their
    /// tables. The fields of a record editor exist only in the project it reads, so a <c>record</c> edit keeps its conditions; so does
    /// an unknown kind or an incomplete configuration.
    /// </summary>
    internal static bool Structural(JsonObject config)=>ReadsStructure(config)||!ValueEdit(config);
    private static readonly HashSet<string> PersonalFields=typeof(PersonalValues).GetProperties().Where(p=>p.CanRead).Select(p=>p.Name).ToHashSet(StringComparer.Ordinal);
    private static readonly HashSet<string> MoveFields=typeof(MoveValues).GetProperties().Where(p=>p.CanRead).Select(p=>p.Name).ToHashSet(StringComparer.Ordinal);
    private static bool ValueEdit(JsonObject config)
    {
        if(config["Edits"] is not JsonArray {Count:>0} edits||edits.Any(e=>e is not JsonObject row||row["Value"] is null))return false;
        var rows=edits.Cast<JsonObject>().ToArray();
        bool Fields(Func<string,bool> known)=>rows.All(r=>Text(r["Field"]) is {} f&&known(f));
        bool Records()=>rows.All(r=>Number(r["Record"]));
        return Text(config["Kind"]) switch
        {
            "pokemon"=>Records()&&Fields(PersonalFields.Contains),
            "move"=>Number(config["Record"])&&Fields(MoveFields.Contains),
            "typechart"=>Records()&&Fields(f=>f=="Effectiveness"),
            "machines7"=>Records()&&Fields(f=>f=="MoveId"),
            "tutors7"=>Records()&&Fields(f=>f is "MoveId" or "Price"),
            GameItemService.PriceKind=>Records()&&Fields(f=>f=="Price"),
            _=>false,
        };
    }
    private static bool Number(JsonNode? node)=>node is JsonValue v&&v.TryGetValue(out int _);
    private static string? Text(JsonNode? node)=>node is JsonValue v&&v.TryGetValue(out string? text)?text:null;
    internal static void Classify(JsonObject config,string classification,IEnumerable<string>? instances=null)
    {
        config["Classification"]=classification;config["RequiresPreconditions"]=classification!=Absolute;
        if(instances is not null&&classification==AfterRandom)config["AfterRandom"]=new JsonArray(instances.Select(i=>(JsonNode)JsonValue.Create(i)!).ToArray());
    }
    /// <summary>Whether a randomization that still applies wrote any of these files. Older entries count even without an extension.</summary>
    internal static (bool Any,string[] Instances) EarlierRandom(HistoryDocument history,Func<Guid,string?> operationOf,IEnumerable<string> files)=>
        EarlierRandom(history,operationOf,files,null,null);
    /// <summary>
    /// As above, but a randomization whose own record proves it never wrote the edited records does not count (P1.4-D1): only the
    /// pairs of <see cref="Independent"/>. Without that proof the file decides, as before.
    /// </summary>
    internal static (bool Any,string[] Instances) EarlierRandom(HistoryDocument history,Func<Guid,string?> operationOf,IEnumerable<string> files,
        Func<Guid,HistoryOperationRecord?>? recordOf,JsonObject? edit)
    {
        var targets=files.ToHashSet(StringComparer.OrdinalIgnoreCase);var instances=new List<string>();bool any=false;
        foreach(var entry in EffectiveHistory.Entries(history.Entries))
        {
            if(!entry.Files.Any(f=>targets.Contains(f.Path.Replace('\\','/'))))continue;
            string? instance=operationOf(entry.Id);
            if(instance is null&&entry.Parameters.GetValueOrDefault("SeedPolicy")!="FreshPerRun"&&!entry.Action.StartsWith("Randomizar",StringComparison.Ordinal)&&
                !entry.Parameters.ContainsKey("GlobalTemplateSnapshot"))continue;
            if(edit is not null&&recordOf?.Invoke(entry.Id) is {} random&&Independent(random.Type,random.Config,edit))continue;
            any=true;if(instance is not null)instances.Add(instance);
        }
        return (any,instances.ToArray());
    }
    /// <summary>
    /// The randomizations that write exactly the records of their explicit scope, in the same table and numbering as the edit
    /// (checked by the D1 suite): moves, evolutions and egg moves. A randomization of every record, or of another kind, may have
    /// written any record: it is never independent.
    /// </summary>
    private static readonly (string Kind,string? Editor,string[] Types)[] ScopedTables=
    [
        ("move",null,["moves.randomize","moves.metronome"]),
        ("record",nameof(GameEvolutionService),["evolutions.randomize","evolutions.every-level","evolutions.remove-trade","evolutions.customize"]),
        ("record",nameof(GameEggMoveService),["egg-moves.randomize"]),
    ];
    internal static bool Independent(string type,JsonObject random,JsonObject edit)
    {
        string? kind=Text(edit["Kind"]),editor=Text(edit["Editor"]);
        if(!ScopedTables.Any(t=>t.Kind==kind&&t.Editor==editor&&t.Types.Contains(type))||random["Scope"] is not JsonArray scope)return false;
        var ids=scope.Select(n=>n is JsonValue v&&v.TryGetValue(out int id)?id:-1).ToHashSet();
        return edit["Record"] is JsonValue r&&r.TryGetValue(out int record)&&!ids.Contains(record);
    }

    private static JsonObject? FromOperation(string kind,JsonObject? payload,JsonObject? evidence)
    {
        if(payload is null)return null;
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
                if(Native.Contains(editor))return null;
                var names=payload["Fields"]!.AsArray().Select(n=>n!.GetValue<string>()).ToArray();
                return names.Length==0?null:new(){["Kind"]=kind,["Editor"]=editor,["Record"]=payload["Id"]!.DeepClone(),["Edits"]=Fields(payload["Values"]!.AsObject(),names)};
            }
            case "move":
            {
                var names=payload["Fields"]!.AsArray().Select(n=>n!.GetValue<string>()).ToArray();
                return names.Length==0?null:new(){["Kind"]=kind,["Record"]=payload["Id"]!.DeepClone(),["Edits"]=Fields(payload["Values"]!.AsObject(),names)};
            }
            // Only the rows that were added or removed: untouched (possibly randomized) rows are not repeated.
            case "learnset":
                return evidence?["Added"] is JsonArray added&&evidence["Removed"] is JsonArray removed
                    ?new(){["Kind"]=kind,["Record"]=payload["Id"]!.DeepClone(),["Added"]=added.DeepClone(),["Removed"]=removed.DeepClone(),["Reordered"]=evidence["Reordered"]?.DeepClone()}:null;
            case "typechart":
                return evidence?["Cells"] is JsonArray cells?new(){["Kind"]=kind,["Edits"]=cells.DeepClone()}:null;
            case "machines7":
            {
                var machines=new JsonObject{["Kind"]=kind,["Edits"]=new JsonArray(payload["Rows"]!.AsArray().Select(r=>(JsonNode)new JsonObject{["Record"]=r!["Number"]!.DeepClone(),["Field"]="MoveId",["Value"]=r["MoveId"]!.DeepClone()}).ToArray())};
                // Whether the editor rewrote the descriptions with the moves: part of what the save wrote (P1.4-D1).
                if(payload["SynchronizeDescriptions"] is {} synchronize)machines["SynchronizeDescriptions"]=synchronize.DeepClone();
                return machines;
            }
            case "tutors7":
                return new(){["Kind"]=kind,["Edits"]=TutorEdits(payload["Rows"]!.AsArray())};
            case "personal-flags":
                return new(){["Kind"]=kind,["Edits"]=payload["Bits"]!.DeepClone()};
            default:return null;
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
