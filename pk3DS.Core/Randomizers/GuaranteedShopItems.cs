#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.Randomizers;

/// <summary>
/// «Asegurar objetos evolutivos» and «asegurar objetos de combate» of random shops, as on DS: every item of the list that the draw left out takes
/// the place of a random product. Added after the draw, so a run without it is the earlier one.
/// </summary>
public static class GuaranteedShopItems
{
    public const int None = 0, EvolutionItems = 1, BattleItems = 2, Both = 3;

    // Stones and items of trade, level or friendship evolutions, with the ids every generation shares.
    private static readonly int[] Evolution = [80, 81, 82, 83, 84, 85, 107, 108, 109, 110, 221, 226, 227, 233, 235, 252, 321, 322, 323, 324, 325, 326, 327, 537, 646, 647],
        IceStone = [849], Galar = [1109, 1110, 1111, 1112, 1113, 1114, 1115, 1116, 1117, 1253, 1254, 1582, 1592];
    private static readonly int[] Battle = [55, 56, 57, 58, 59, 60, 61, 62];

    public static int[] List(int mode, int generation) =>
    [
        .. (mode & EvolutionItems) == 0 ? [] : generation switch { 6 => Evolution, 7 => [.. Evolution, .. IceStone], _ => [.. Evolution, .. IceStone, .. Galar] },
        .. (mode & BattleItems) == 0 ? [] : Battle,
    ];

    /// <summary>Products to change: position in <paramref name="drawn"/> and its new item.</summary>
    /// <param name="drawn">The products the draw may change, in order.</param>
    /// <param name="sold">Products that stay in the same shops: what they already sell needs no place.</param>
    public static IReadOnlyDictionary<int, int> Place(IReadOnlyList<int> drawn, IEnumerable<int> sold, IReadOnlyList<int> wanted, Func<int, int> pick)
    {
        var kept = sold.ToHashSet();
        var missing = wanted.Distinct().Where(i => !kept.Contains(i) && !drawn.Contains(i)).ToArray();
        var list = wanted.ToHashSet();
        var seen = new HashSet<int>();
        // One product of each guaranteed item stays; a second one may give its place.
        var free = Enumerable.Range(0, drawn.Count).Where(i => !list.Contains(drawn[i]) || !seen.Add(drawn[i])).ToList();
        if (missing.Length > free.Count)
            throw new ArgumentException($"Las tiendas que se randomizan solo tienen {free.Count} huecos libres y faltan {missing.Length} objetos por asegurar. Incluye más tiendas.");
        var places = new Dictionary<int, int>();
        foreach (int item in missing)
        {
            int at = pick(free.Count);
            places[free[at]] = item;
            free.RemoveAt(at);
        }
        return places;
    }
}
