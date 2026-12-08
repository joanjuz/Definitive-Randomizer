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

    private static IEnumerable<JsonObject> Operations(JsonObject? manual)=>(manual?["Operations"] as JsonArray??[]).OfType<JsonObject>();
    private static string? Text(JsonNode? node)=>node is JsonValue v&&v.TryGetValue(out string? s)?s:null;
    private static string Hash(JsonObject manual)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
        new JsonArray(Operations(manual).Select(o=>(JsonNode)new JsonArray(Text(o["Kind"]),Text(o["Key"]))).ToArray()).ToJsonString())));
}
