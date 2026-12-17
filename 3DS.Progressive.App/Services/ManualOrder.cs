using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// Evidence that <c>ManualEdits.Operations</c> keeps the order it was recorded in (PV1-STRIP-ORDER). Earlier versions grouped
/// them by kind when exporting or capturing a recipe, and that order cannot be recovered.
/// <c>ManualEdits.Order</c> is bound to the sequence of kinds and keys: anything that reorders, adds or drops operations
/// without knowing about it (an earlier version, a hand edit) leaves a mark that no longer matches.
/// Only the capture from the journal creates it; filters that keep the relative order carry it over.
/// </summary>
internal static class ManualOrder
{
    internal const string Node="Order",Scheme="dr-manual-order-1";

    internal static bool Accredited(JsonObject? manual)=>manual?[Node] is JsonObject mark&&Text(mark["Scheme"])==Scheme&&Text(mark["Sha256"])==Hash(manual);

    /// <summary>Whether the list may have lost its order: several kinds and no evidence. A single kind keeps its relative order even when grouped.</summary>
    internal static bool AtRisk(JsonObject? manual)=>!Accredited(manual)&&Operations(manual).Select(o=>Text(o["Kind"])).Distinct().Count()>1;

    /// <summary>Writes the mark of the current list, or removes any mark when its order is not accredited.</summary>
    internal static void Set(JsonObject manual,bool accredited)
    {
        manual.Remove(Node);
        if(accredited)manual[Node]=new JsonObject{["Scheme"]=Scheme,["Sha256"]=Hash(manual)};
    }

    /// <summary>
    /// The kinds of a recipe's base-phase manual operations when there are several and nothing accredits their order: earlier versions
    /// of Strip left them grouped, so an interleaved original order cannot be told from the recipe. Operations a sequence step names keep
    /// their order by key. Null when the recipe does not run its manual phase, or nothing is at risk.
    /// </summary>
    internal static string? RecipeRisk(JsonObject recipe)
    {
        if(recipe["Actions"] is not JsonArray actions||!actions.Any(a=>Text(a?["Id"])?.Equals(ManualEditTemplate.ActionId,StringComparison.OrdinalIgnoreCase)==true))return null;
        var app=recipe["ProgressiveApp"] as JsonObject;
        if(Accredited(app?["ManualEdits"] as JsonObject))return null;
        var listed=(app?[RecipeSequence.Node]?["Steps"] as JsonArray??[]).OfType<JsonObject>().SelectMany(st=>st["Keys"] as JsonArray??[]).Select(Text).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var kinds=Operations(app?["ManualEdits"] as JsonObject).Where(o=>Text(o["Key"]) is not {} k||!listed.Contains(k))
            .Select(o=>Text(o["Kind"])??"").Distinct(StringComparer.Ordinal).ToArray();
        return kinds.Length>1?string.Join(", ",kinds):null;
    }

    private static IEnumerable<JsonObject> Operations(JsonObject? manual)=>(manual?["Operations"] as JsonArray??[]).OfType<JsonObject>();
    private static string? Text(JsonNode? node)=>node is JsonValue v&&v.TryGetValue(out string? s)?s:null;
    private static string Hash(JsonObject manual)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        new JsonArray(Operations(manual).Select(o=>(JsonNode)new JsonArray(Text(o["Kind"]),Text(o["Key"]))).ToArray()).ToJsonString())));
}
