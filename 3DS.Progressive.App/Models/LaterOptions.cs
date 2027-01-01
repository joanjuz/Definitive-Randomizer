namespace ThreeDS.Progressive.Models;

/// <summary>
/// Options of the 3DS editors added after the first recipes. Without one of them a recipe is the earlier one (0 = off), and they are
/// recorded only when used, so earlier profiles, templates and histories keep working and keep their exact shape.
/// </summary>
internal static class LaterOptions
{
    internal static readonly HashSet<string> Keys=new(StringComparer.Ordinal){"StarterTypes","StarterSingleType","StarterMinBst","StarterMaxBst",
        "EvoThreeStages","EvoNewTarget","EvoStronger","EvoOneOrigin","EvoFriendship","EvoSpecial","EvoTime","EvoMaxLevel","Guaranteed"};
    /// <summary>Also the copies of an independent profile («Starters.StarterTypes»).</summary>
    internal static bool Is(string key)=>Keys.Contains(key[(key.LastIndexOf('.')+1)..]);
    internal static bool Unused(string key,int value)=>value==0&&Is(key);
    /// <summary>Adds the ones of the editor that a recipe does not carry, off.</summary>
    internal static Dictionary<string,int> Complete(IEnumerable<EditorGroup> groups,Dictionary<string,int> values)
    {
        foreach(var field in groups.SelectMany(g=>g.Fields).Where(f=>Is(f.Key)))values.TryAdd(field.Key,0);
        return values;
    }
}
