using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// The 3DS «Randomizar todos» of Level Up Moves in the history and in recipes. The history entry records every option
/// (never the resulting learnsets); a recipe built from the history replays it as an ordered <c>editor-action</c>
/// through the same <see cref="GameLevelUpService"/>. Options missing from older records take their previous behaviour:
/// <see cref="ScalePower"/> absent means the fully random order.
/// </summary>
internal static class LevelUpRandomizationRecipe
{
    internal const string ActionId="level-up-moves.randomize",Module="Level Up Moves",Action="Randomizar todos";
    internal const string ScalePower="ScalePowerByLevel",ExcludedMoves="ExcludedMoves";
    private static readonly (string Key,int Min,int Max)[] Required=
    [
        ("AllowHms",0,1),("BiasByType",0,1),("StabPercent",0,100),("Expand",0,1),("ExpandTo",1,100),
        ("StartWithFour",0,1),("Spread",0,1),("SpreadTo",1,100),("ExcludeFixedDamage",0,1),
    ];

    /// <summary>History parameters of an applied randomization: identifier, scope and the complete options.</summary>
    internal static Dictionary<string,string> HistoryParameters(LevelUpRandomSettings s)
    {
        static string B(bool value)=>value?"1":"0";
        static string N(int value)=>value.ToString(CultureInfo.InvariantCulture);
        var parameters=new Dictionary<string,string>
        {
            ["ActionId"]=ActionId,["Scope"]="All",
            ["AllowHms"]=B(s.AllowHms),["BiasByType"]=B(s.BiasByType),["StabPercent"]=N(s.StabPercent),
            ["Expand"]=B(s.Expand),["ExpandTo"]=N(s.ExpandTo),["StartWithFour"]=B(s.StartWithFour),
            ["Spread"]=B(s.Spread),["SpreadTo"]=N(s.SpreadTo),["ExcludeFixedDamage"]=B(s.ExcludeFixedDamage),
            [ScalePower]=B(s.ScalePowerByLevel),
        };
        // The effective exclusions (Sketch and Baton Pass included) travel with the options.
        if(s.Exclusions is {} excluded)parameters[ExcludedMoves]=string.Join(",",excluded.Select(N));
        return parameters;
    }

    /// <summary>Adds the recorded exclusions to the operation captured from <paramref name="e"/>.</summary>
    internal static void CaptureExclusions(HistoryEntry e,JsonObject payload)
    {
        if(!IsHistoryEntry(e)||!e.Parameters.TryGetValue(ExcludedMoves,out var raw))return;
        payload["Exclusions"]=new JsonArray(raw.Split(',',StringSplitOptions.RemoveEmptyEntries)
            .Select(s=>(JsonNode)JsonValue.Create(int.Parse(s,CultureInfo.InvariantCulture))!).ToArray());
    }
    /// <summary>Recorded exclusions of an operation; null for one recorded without them (the editor's list).</summary>
    internal static int[]? Exclusions(JsonObject payload)
    {
        if(payload["Exclusions"] is null)return null;
        if(payload["Exclusions"] is not JsonArray list||list.Count>1000)throw new InvalidDataException("Exclusiones de Level Up no válidas.");
        var ids=list.Select(n=>n is JsonValue v&&v.TryGetValue(out int id)&&id>0?id:throw new InvalidDataException("Exclusión de Level Up no válida.")).ToArray();
        return ids;
    }

    internal static bool IsHistoryEntry(HistoryEntry e)=>e.Module==Module&&e.Parameters.GetValueOrDefault("ActionId")==ActionId;
    internal static bool IsOperation(JsonObject payload)=>payload["ActionId"]?.GetValue<string>()==ActionId&&payload["Module"]?.GetValue<string>()==Module;

    /// <summary>The recorded options; a record without the power option keeps the fully random order.</summary>
    internal static LevelUpRandomSettings Read(JsonObject options)
    {
        int Value(string key,int min,int max,int? fallback=null)
        {
            if(options[key] is not JsonValue node)
                return fallback??throw new InvalidDataException("La randomización de Level Up no registró la opción "+key+".");
            int value=node.GetValue<int>();
            if(value<min||value>max)throw new InvalidDataException($"Opción de Level Up fuera de rango: {key} ({value}).");
            return value;
        }
        var v=Required.ToDictionary(r=>r.Key,r=>Value(r.Key,r.Min,r.Max));
        return new LevelUpRandomSettings(v["AllowHms"]==1,v["BiasByType"]==1,v["StabPercent"],v["Expand"]==1,v["ExpandTo"],
            v["StartWithFour"]==1,v["Spread"]==1,v["SpreadTo"],v["ExcludeFixedDamage"]==1,Value(ScalePower,0,1,0)==1);
    }

    /// <summary>Why the operation cannot run in <paramref name="project"/>, or null.</summary>
    internal static string? Unsupported(GameProjectSession project,JsonObject payload)
    {
        if(project.Generation is not (6 or 7))return "Level Up Moves de 3DS solo se reproduce en X/Y, Rubí Omega/Zafiro Alfa, Sol/Luna y Ultra Sol/Ultra Luna";
        if(payload["Scope"] is not JsonValue scope||scope.GetValue<string>()!="All")return "la randomización de Level Up solo admite el alcance Todos";
        try{_=Read(payload["Options"]!.AsObject());_=Exclusions(payload);}
        catch(InvalidDataException ex){return ex.Message;}
        return null;
    }

    /// <summary>Replays the operation with a seed derived from the run seed (Batch) or a new one.</summary>
    internal static int Replay(GameProjectSession project,JsonObject payload,int seed,bool validateOnly)
    {
        if(Unsupported(project,payload) is {} why)throw new InvalidDataException("No se puede reproducir «"+Module+" · "+Action+"»: "+why+".");
        var settings=Read(payload["Options"]!.AsObject()) with{Exclusions=Exclusions(payload)};
        using var replay=HistoryCapture.Suppress();
        var service=new GameLevelUpService(project);
        LevelUpBatchPreview preview;
        // The reseed and the draws that follow it are one legacy block: no scope of another thread runs in between.
        using(pk3DS.Core.Randomizers.RngScope.Exclusive())
        {
            pk3DS.Core.Util.ReseedRand(seed);
            preview=service.PrepareRandomization(settings);
        }
        if(!validateOnly)service.ApplyRandomization(preview);
        return preview.Changes.Count;
    }
}
