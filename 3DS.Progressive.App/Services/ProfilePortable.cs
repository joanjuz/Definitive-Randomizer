using System.Text.Json.Nodes;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// Portable native operations of X and Y. An installer records the title and the bytes of the project it ran on: as conditions, they tie a profile
/// to one title and to the exact randomization of its author. A portable operation declares <see cref="Capability"/> instead, and states neither: the
/// installer identifies the title, the code and the CRO inventory by itself before writing, as it does from its editor, and the run records in the
/// history what it found. Only the types whose installer does that are admitted.
/// </summary>
internal static class ProfilePortable
{
    internal const string Capability="capability:installer-verified",Integrity="patch.cro-integrity";
    /// <summary>The parameters of each type that name a title or the bytes of a project: results of the run, not choices.</summary>
    private static readonly IReadOnlyDictionary<string,string[]> Bound=new Dictionary<string,string[]>(StringComparer.Ordinal)
    {
        ["patch.catch-zones"]=[],["patch.player-level-caps"]=[],["patch.nature-mints-icons"]=[],["patch.mega-ability-sync"]=[],["patch.nature-mints"]=["Profile"],
        ["patch.persistent-items"]=["TitleId","SourceSHA256","ResultSHA256"],
    };
    /// <summary>
    /// The installers above, and a shop randomization whose only hand edits append items: which items a shop had before does not change them, and
    /// the editor refuses a slot that is not the next one.
    /// </summary>
    internal static bool Admits(string type,JsonObject config)=>Bound.ContainsKey(type)||type=="shops.randomize"&&
        config["ManualBeforeRules"]?["Edits"] is JsonArray {Count:>0} edits&&edits.All(e=>e?["Field"] is JsonValue v&&v.TryGetValue(out string? field)&&field=="AddSlot");
    internal static bool Declared(ProfileV2Operation op)=>op.Requires.Contains(Capability);
    /// <summary>
    /// Whether the bytes the run changes need no declared condition. The CRO/CRR repair recomputes every hash from the files it finds: what they held
    /// before says nothing about whether it may run, so its recorded bytes are never a condition.
    /// </summary>
    internal static bool Unconditional(ProfileV2Operation op)=>op.Type==Integrity||Declared(op)&&Admits(op.Type,op.Config)&&op.Preconditions.Length==0;
    internal static string? Problem(ProfileV2Operation op,string family)=>
        !Admits(op.Type,op.Config)?op.Type+" no admite la forma portable.":family!="XY"?"La forma portable solo existe en Pokémon X y Pokémon Y.":
        op.Preconditions.Length>0?"Una operación portable no declara precondiciones.":null;
    /// <summary>The configuration without the parameters bound to a title or a project.</summary>
    internal static JsonObject Configuration(string type,JsonObject config)
    {
        var copy=(JsonObject)config.DeepClone();
        if(Bound.TryGetValue(type,out var keys)&&copy["Parameters"] is JsonObject p)foreach(string key in keys)p.Remove(key);
        return copy;
    }
    /// <summary>What a run of <paramref name="op"/> did, comparable with what it declares.</summary>
    internal static JsonObject Comparable(ProfileV2Operation op,JsonObject effective)=>Declared(op)?Configuration(op.Type,effective):effective;
}
