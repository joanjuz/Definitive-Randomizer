#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.BDSP;

/// <summary>What the counter of every Pokémon shop also sells, and from how many badges: the game already asks for them for its own products.</summary>
public static class BdspBadgeShop
{
    public const int NotSold = -1, Badges = 8, MintPrice = 3000;
    public sealed record Group(string Name, IReadOnlyList<int> Items, int Suggested);
    public static readonly IReadOnlyList<Group> Groups =
    [
        new("Piedras Fuego, Agua, Trueno, Hoja, Solar y Lunar", [82, 84, 83, 85, 80, 81], 2),
        new("Piedras Día, Noche, Alba, Hielo y Oval", [107, 108, 109, 849, 110], 4),
        new("Objetos para evolucionar equipados o por intercambio", [221, 233, 235, 252, 226, 227, 537, 321, 322, 323, 324, 325, 326, 327], 5),
        new("Mentas", [.. Enumerable.Range(1231, 21)], 6),
        new("Vitaminas: Más PS, Proteína, Hierro, Calcio, Zinc y Carburante", [45, 46, 47, 49, 52, 48], 3),
    ];

    /// <summary>One number for each group: the badges it asks for (0 to 8), or -1 when it is not sold.</summary>
    /// <summary>The vitamins came later: a profile with the first four groups does not sell them.</summary>
    public static int[] Parse(string text) => Parse(text.Split(',').Length == Groups.Count - 1 ? text + "," + NotSold : text, Groups);
    public static int[] Parse(string text, IReadOnlyList<Group> groups)
    {
        int[] badges = [.. text.Split(',').Select(t => int.TryParse(t, out int n) ? n : NotSold - 1)];
        return badges.Length == groups.Count && badges.All(b => b is >= NotSold and <= Badges) ? badges
            : throw new ArgumentException($"La tienda por medallas necesita {groups.Count} números de {NotSold} a {Badges}.");
    }

    /// <summary>The badges each group asks for in the counters of each number of badges; null when none is sold. A group sold only in part is not one of these.</summary>
    public static string? Sold(IReadOnlyList<IReadOnlyCollection<int>> stages, IReadOnlyList<Group> groups)
    {
        int[] now = [.. groups.Select(g => g.Items.Select(i => From(stages, i)).Distinct().ToArray() is [var one] ? one : NotSold)];
        return now.All(n => n == NotSold) ? null : string.Join(',', now);
    }
    /// <summary>The badges an item asks for, or -1: not sold, or not always from then on.</summary>
    public static int From(IReadOnlyList<IReadOnlyCollection<int>> stages, int item)
    {
        int first = 0;
        while (first < stages.Count && !stages[first].Contains(item))
            first++;
        return first < stages.Count && stages.Skip(first).All(s => s.Contains(item)) ? first : NotSold;
    }

    private static UnityValue Counter(BdspTables t, bool write) => (write ? t.Table(BdspProject.Masterdatas, "ShopTable") : t.Peek(BdspProject.Masterdatas, "ShopTable"))["FS"];
    // The products of every shop, not those of the second counter of a town.
    private static bool Everywhere(UnityValue row) => row["ZoneID"].Int == -1;

    /// <summary>The badges each group asks for now; null when none is sold. A group sold only in part is not one of these.</summary>
    internal static string? Read(BdspTables t)
    {
        var sold = Counter(t, false).Items.Where(Everywhere).GroupBy(r => r["ItemNo"].Int).ToDictionary(g => g.Key, g => g.Min(r => r["BadgeNum"].Int));
        int[] now = [.. Groups.Select(g => g.Items.Select(i => sold.TryGetValue(i, out int badge) ? badge : NotSold).Distinct().ToArray() is [var one] && one is >= NotSold and <= Badges ? one : NotSold)];
        return now.All(n => n == NotSold) ? null : string.Join(',', now[^1] == NotSold ? now[..^1] : now);
    }

    internal static IEnumerable<(int Item, int Before, int After)> Apply(BdspTables t, BdspTables original, int[] badges)
    {
        var rows = Counter(t, true);
        var prices = t.Table(BdspProject.Personal, "ItemTable")["Item"];
        var first = original.Peek(BdspProject.Personal, "ItemTable")["Item"];
        foreach (var (group, badge) in Groups.Zip(badges))
            foreach (int item in group.Items)
            {
                var had = rows.Items.Where(r => Everywhere(r) && r["ItemNo"].Int == item).ToArray();
                int before = had.Length == 0 ? NotSold : had.Min(r => r["BadgeNum"].Int);
                if (before == badge)
                    continue;
                foreach (var row in had)
                    rows.Items.Remove(row);
                if (badge != NotSold)
                {
                    var row = rows[0].Clone();
                    (row["ItemNo"].Int, row["BadgeNum"].Int, row["ZoneID"].Int) = (item, badge, -1);
                    rows.Items.Add(row);
                }
                // A mint costs 20 where nobody sells it: bought at that price it could be sold for profit or replace every other choice.
                if (item is >= 1231 and <= 1251 && prices[item]["price"].Int == (badge == NotSold ? MintPrice : first[item]["price"].Int))
                    prices[item]["price"].Int = badge == NotSold ? first[item]["price"].Int : MintPrice;
                yield return (item, before, badge);
            }
    }
}
