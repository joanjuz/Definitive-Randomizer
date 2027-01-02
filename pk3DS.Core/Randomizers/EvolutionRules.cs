#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.Randomizers;

/// <summary>Limits of random evolutions, those of the DS randomizer: at most two in a row, never the original one, always stronger, and one origin per species.</summary>
public sealed record EvolutionLimits(bool ThreeStages = false, bool ForceChange = false, bool ForceGrowth = false, bool NoConvergence = false)
{
    public bool Active => ThreeStages || ForceChange || ForceGrowth || NoConvergence;

    /// <summary>Draws the targets one after another, each one knowing the evolutions before it. No target ever closes a cycle.</summary>
    /// <param name="original">Species → what it evolves into before the draw.</param>
    /// <param name="drawn">Whether the evolutions of a species will be drawn too.</param>
    public sealed class Planner(EvolutionLimits limits, IReadOnlyDictionary<int, HashSet<int>> original, IEnumerable<int> species, Func<int, int> bst, Func<int, bool> drawn)
    {
        private readonly int[] _all = [.. species.Distinct().Order()];
        // What stays out of the draw keeps its evolutions.
        private readonly Dictionary<int, HashSet<int>> _to = original.Where(o => !drawn(o.Key)).ToDictionary(o => o.Key, o => o.Value.ToHashSet());
        private readonly Dictionary<int, HashSet<int>> _from = original.Where(o => !drawn(o.Key)).SelectMany(o => o.Value.Select(t => (o.Key, t))).GroupBy(p => p.t).ToDictionary(g => g.Key, g => g.Select(p => p.Key).ToHashSet());

        private static IEnumerable<int> Of(Dictionary<int, HashSet<int>> links, int s) => links.TryGetValue(s, out var set) ? set : [];
        private int Before(int s, int depth = 0) => depth > 8 ? 0 : Of(_from, s).Select(x => 1 + Before(x, depth + 1)).DefaultIfEmpty(0).Max();
        // A species still to be drawn counts the evolution it will get.
        private int After(int s, int depth = 0) => depth > 8 ? 0 : _to.ContainsKey(s) ? Of(_to, s).Select(x => 1 + After(x, depth + 1)).DefaultIfEmpty(0).Max() : original.TryGetValue(s, out var o) && o.Count > 0 ? 1 : 0;
        private bool Reaches(int from, int target, HashSet<int> seen) => from == target || seen.Add(from) && Of(_to, from).Any(s => Reaches(s, target, seen));

        /// <param name="allowed">Never given up (legendaries). <paramref name="close"/>: the other filters, given up last to first when nothing passes them.</param>
        public int Next(int from, int target, Func<int, bool> allowed, IReadOnlyList<Func<int, bool>> close, Func<int, int> pick)
        {
            _to.TryAdd(from, []);
            int own = bst(from), before = Before(from);
            int[] possible = _all.Where(s => s != from && allowed(s) && !_to[from].Contains(s) && !Reaches(s, from, []) && (!limits.ThreeStages || before + 1 + After(s) <= 2)
                && !(limits.ForceChange && original.TryGetValue(from, out var o) && o.Contains(s))).ToArray();
            bool Grows(int s) => !limits.ForceGrowth || bst(s) > own;
            bool Free(int s) => !limits.NoConvergence || !Of(_from, s).Any();
            int[] chosen = [];
            for (int filters = close.Count; filters >= 0 && chosen.Length == 0; filters--)
                chosen = possible.Where(s => Grows(s) && Free(s) && close.Take(filters).All(f => f(s))).ToArray();
            if (chosen.Length == 0)
                chosen = possible.Where(Free).ToArray();
            if (chosen.Length == 0)
                chosen = possible;
            if (chosen.Length == 0)
                return target;
            int species = chosen[pick(chosen.Length)];
            _to[from].Add(species);
            if (!_from.TryGetValue(species, out var origins))
                _from[species] = origins = [];
            origins.Add(from);
            return species;
        }
    }
}

/// <summary>One evolution of a species. <see cref="Level"/> is the level it needs, wherever the game keeps it (0 = none).</summary>
public sealed class EvolutionSlot
{
    public int Method { get; set; }
    public int Argument { get; set; }
    public int Level { get; set; }
    public int Species { get; init; }
}

/// <summary>
/// Easier evolutions with the methods of Gen6 and later: by friendship or affection at a level; by place, rain, partner or beauty at a level;
/// without the time of day; and none above a level. 0 leaves each as it is.
/// </summary>
public sealed record EasierEvolutions(int Friendship = 0, int Special = 0, bool Time = false, int MaxLevel = 0)
{
    public bool Active => Friendship > 0 || Special > 0 || Time || MaxLevel > 0;
    private const int ByLevel = 4, UseItem = 8, Leaf = 26, Ice = 27, LeafStone = 85;
    private static readonly int[] Places = [16, 22, 25, 26, 27, 28, 30, 31, 39];

    /// <param name="slots">Every evolution of one species.</param>
    /// <param name="iceStone">Item for the cold place when the species already evolves by level (Eevee); 0 leaves it.</param>
    public void Apply(IReadOnlyList<EvolutionSlot> slots, int iceStone)
    {
        var used = slots.Where(s => s.Method != 0).ToArray();
        int Cap(int level) => MaxLevel > 0 ? Math.Min(level, MaxLevel) : level;
        // With another evolution by level or friendship into something else, a second one would never be reached.
        bool Taken(EvolutionSlot slot) => used.Any(o => o != slot && o.Species != slot.Species && o.Method is 1 or 2 or 3 or 4 or 32 or 33);
        foreach (var slot in used)
        {
            int method = slot.Method;
            if (Friendship > 0 && method is 1 or 2 or 3 or 29)
            {
                int next = method switch { 2 => 32, 3 => 33, _ => ByLevel };
                if (next == ByLevel && Taken(slot))
                    continue;
                (slot.Method, slot.Argument, slot.Level) = (next, 0, Cap(Friendship));
            }
            else if (Special > 0 && Places.Contains(method))
            {
                if (!Taken(slot))
                    (slot.Method, slot.Argument, slot.Level) = (ByLevel, 0, Cap(slot.Level > 0 ? slot.Level : Special));
                else if (method == Leaf)
                    (slot.Method, slot.Argument, slot.Level) = (UseItem, LeafStone, 0);
                else if (method == Ice && iceStone > 0)
                    (slot.Method, slot.Argument, slot.Level) = (UseItem, iceStone, 0);
            }
        }
        if (Time)
            foreach (var slot in used)
            {
                // Day and night that choose between two evolutions stay.
                bool Pair(int other) => used.Any(o => o.Method == other && o.Species != slot.Species);
                if (slot.Method is 2 or 3 && !Pair(5 - slot.Method))
                    slot.Method = 1;
                else if (slot.Method is 32 or 33 && !Pair(65 - slot.Method) && !used.Any(o => o != slot && o.Method == ByLevel && o.Species != slot.Species))
                    slot.Method = ByLevel;
                // There is no method that needs the item at any time.
                else if (slot.Method is 19 or 20 && !Taken(slot))
                    (slot.Method, slot.Argument, slot.Level) = (ByLevel, 0, Cap(35));
            }
        if (MaxLevel > 0)
            foreach (var slot in used.Where(s => s.Level > MaxLevel))
                slot.Level = MaxLevel;
    }
}
