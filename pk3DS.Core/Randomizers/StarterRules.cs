#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.Randomizers;

/// <summary>
/// What the three starters of a group must be, with the choices of the DS starters: any types; Grass, Fire and Water in that order; three
/// different types; or all of one. Optionally only species of a single type and between two base stat totals (0 = no limit).
/// </summary>
public sealed record StarterRules(int Types = 0, bool SingleType = false, int MinBst = 0, int MaxBst = 0)
{
    public bool Active => Types != 0 || SingleType || MinBst > 0 || MaxBst > 0;
    private static readonly int[] GrassFireWater = [11, 9, 10];

    /// <summary>One choice after another, so a starter that stays out of the scope does not stop the others.</summary>
    public sealed class Picker(StarterRules rules, Func<int, IReadOnlyList<int>> types, Func<int, int> bst)
    {
        private readonly Dictionary<int, List<int>> _chosen = [];
        private readonly Dictionary<int, int> _shared = [];

        /// <param name="group">Starters given together. <paramref name="position"/>: 0–2 within it.</param>
        /// <param name="allowed">What the other filters leave.</param>
        /// <param name="pick">A number below its argument.</param>
        public int Pick(int group, int position, IEnumerable<int> allowed, Func<int, int> pick)
        {
            if (!_chosen.TryGetValue(group, out var before))
                _chosen[group] = before = [];
            int[] pool = allowed.Distinct().Where(s => (!rules.SingleType || types(s).Distinct().Count() == 1) && bst(s) >= rules.MinBst && (rules.MaxBst == 0 || bst(s) <= rules.MaxBst)).Order().ToArray();
            if (rules.Types == 1)
                pool = pool.Where(s => types(s).Contains(GrassFireWater[position])).ToArray();
            else if (rules.Types == 2)
                pool = pool.Where(s => before.All(b => types(b)[0] != types(s)[0])).ToArray();
            else if (rules.Types == 3)
            {
                if (!_shared.TryGetValue(group, out int type))
                {
                    int[] possible = pool.SelectMany(types).Distinct().Order().Where(t => pool.Count(s => types(s).Contains(t)) >= 3).ToArray();
                    if (possible.Length == 0)
                        throw None();
                    _shared[group] = type = possible[pick(possible.Length)];
                }
                pool = pool.Where(s => types(s).Contains(type)).ToArray();
            }
            pool = pool.Except(before).ToArray();
            if (pool.Length == 0)
                throw None();
            int species = pool[pick(pool.Length)];
            before.Add(species);
            return species;
        }
        private static InvalidDataException None() => new("No hay tres especies que cumplan las condiciones de los iniciales.");
    }
}
