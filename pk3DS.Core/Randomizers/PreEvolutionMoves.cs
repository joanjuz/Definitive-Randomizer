#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.Randomizers;

/// <summary>One species whose list changes: the new list, and how many moves of its pre-evolutions it has and did not fit.</summary>
/// <param name="Changed">Whether the list is another one than before.</param>
public sealed record PreEvolutionLearnset(IReadOnlyList<(int Move, int Level)> Moves, int Added, int LeftOut, bool Changed);

/// <summary>
/// «El recordador conserva los movimientos de las preevoluciones»: every evolved Pokémon gets the level-up moves of the ones it evolves from that it
/// does not learn itself. They go at the end, marked (<see cref="ReminderLevels"/>): only the reminder offers them, from the level at which the
/// pre-evolution learns them or from the start. Being marked, they are told apart from the own ones: running it again takes them out and adds the ones
/// of now, and a randomization of the moves does it on its own. Where the reminder of the game cannot be changed they go unmarked at level 1,
/// before its own level 1 moves: a wild or trainer Pokémon takes the last four moves up to its level, so it keeps its own.
/// </summary>
public static class PreEvolutionMoves
{
    /// <summary>A list without the rows that are only for the reminder.</summary>
    public static IReadOnlyList<(int Move, int Level)> Own(IReadOnlyList<(int Move, int Level)> list) => list.Any(m => ReminderLevels.IsMarked(m.Level)) ? [.. list.Where(m => !ReminderLevels.IsMarked(m.Level))] : list;

    /// <summary>Whether these lists have them, and with their levels or all from the start; null when there are none.</summary>
    public static bool? KeepsLevels(IEnumerable<IReadOnlyList<(int Move, int Level)>> lists, bool shortLevels = false)
    {
        int[] marked = [.. lists.SelectMany(l => l).Select(m => m.Level).Where(ReminderLevels.IsMarked).Distinct()];
        return marked.Length == 0 ? null : marked.Any(l => l != ReminderLevels.First(shortLevels));
    }

    /// <param name="lists">Level-up list of each entry, as the game has it now.</param>
    /// <param name="edges">Evolutions of the project (source → target), randomized or not.</param>
    /// <param name="limit">Most moves the game can load for one Pokémon. What does not fit is left out, the farthest and earliest moves first.</param>
    /// <param name="keepLevels">Only from the level of the pre-evolution on, instead of from level 1.</param>
    /// <param name="marked">Only for the reminder; without it, plain rows at level 1.</param>
    /// <param name="shortLevels">The game keeps the level in seven bits (Gen4).</param>
    public static IReadOnlyDictionary<int, PreEvolutionLearnset> Build(IReadOnlyDictionary<int, IReadOnlyList<(int Move, int Level)>> lists,
        IEnumerable<(int Source, int Target)> edges, int limit, bool keepLevels = false, bool shortLevels = false, bool marked = true)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        if (keepLevels && !marked)
            throw new ArgumentException("Sin marca no se puede guardar el nivel de la preevolución.", nameof(marked));
        var before = lists;
        lists = before.ToDictionary(p => p.Key, p => Own(p.Value));
        var parents = edges.Where(e => e.Source != e.Target).GroupBy(e => e.Target).ToDictionary(g => g.Key, g => g.Select(e => e.Source).Distinct().Order().ToArray());
        var result = new Dictionary<int, PreEvolutionLearnset>();
        foreach (int species in parents.Keys.Union(before.Where(p => lists[p.Key].Count != p.Value.Count).Select(p => p.Key)).Order())
        {
            // An entry without a list is one the game does not use.
            if (!lists.TryGetValue(species, out var own) || own.Count == 0)
                continue;
            var known = own.Select(m => m.Move).ToHashSet();
            var found = new List<(int Move, int Distance, int Level)>();
            var seen = new HashSet<int> { species };
            // Nearest generation first; random evolutions may form a cycle, so each entry is visited once.
            int[] step = parents.GetValueOrDefault(species, []);
            for (int distance = 1; step.Length > 0; distance++)
            {
                int[] fresh = [.. step.Where(seen.Add)];
                foreach (int from in fresh)
                    if (lists.TryGetValue(from, out var moves))
                        foreach (var (move, level) in moves)
                            if (move > 0 && known.Add(move))
                                found.Add((move, distance, level));
                step = [.. fresh.SelectMany(f => parents.GetValueOrDefault(f, [])).Distinct().Order()];
            }
            int room = Math.Max(0, limit - own.Count);
            var kept = found.OrderBy(f => f.Distance).ThenByDescending(f => f.Level).Take(room).Reverse().Select(f => (f.Move, Level: !marked ? 1 : ReminderLevels.Encode(keepLevels ? f.Level : 1, shortLevels))).OrderBy(f => f.Level).ToArray();
            if (found.Count == 0 && own.Count == before[species].Count)
                continue;
            var evolving = own.TakeWhile(m => m.Level == 0).ToArray();
            // Before the own moves of the same level, which keep their order; the marked ones go last.
            var list = new List<(int, int)>(evolving);
            int next = 0;
            foreach (var move in own.Skip(evolving.Length))
            {
                while (next < kept.Length && kept[next].Level <= move.Level)
                    list.Add(kept[next++]);
                list.Add(move);
            }
            list.AddRange(kept.Skip(next));
            result[species] = new(list, kept.Length, found.Count - kept.Length, !list.SequenceEqual(before[species]));
        }
        return result;
    }
}
