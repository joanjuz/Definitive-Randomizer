#nullable enable
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.Randomizers;

/// <summary>«Las evoluciones heredan»: from whom each evolved entry copies its types and abilities, as in the DS randomizer.</summary>
public static class EvolutionInheritance
{
    /// <summary>One pair for each evolved entry, the pre-evolutions first, so copying them in order carries a whole family. The lowest entry wins when several evolve into the same one.</summary>
    public static IReadOnlyList<(int Parent, int Child)> Order(IEnumerable<(int Source, int Target)> edges)
    {
        var parents = edges.Where(e => e.Source != e.Target).GroupBy(e => e.Target).ToDictionary(g => g.Key, g => g.Min(e => e.Source));
        // Random evolutions may form a cycle: one of its entries keeps its own.
        var result = new List<(int, int)>();
        var state = new Dictionary<int, bool>();
        void Visit(int entry)
        {
            if (!parents.TryGetValue(entry, out int parent) || !state.TryAdd(entry, false))
                return;
            Visit(parent);
            if (!state.TryGetValue(parent, out bool done) || done)
                result.Add((parent, entry));
            state[entry] = true;
        }
        foreach (int entry in parents.Keys.Order())
            Visit(entry);
        return result;
    }
}
