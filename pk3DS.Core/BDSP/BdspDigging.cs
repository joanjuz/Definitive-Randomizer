#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace pk3DS.Core.BDSP;

/// <summary>Something that can be buried in the walls of the Grand Underground: its number there, its item (0 for a gem) and its weight in each of the six columns of the game.</summary>
public sealed record BdspBuried(int Id, int Item, string Name, string Group, IReadOnlyList<int> Weights);

/// <summary>
/// What is found by digging in the Grand Underground. A wall has from two to four finds (one can be a box with a statue); each one is drawn by weight
/// from <c>DepositItemRawData</c>. There is a column of weights for each game at the start, further on and with the National Pokédex. An item with no
/// weight is never drawn, as the Oval Stone in the original game.
/// </summary>
internal static class BdspDigging
{
    internal const string Spheres = "Gemas", Evolution = "Piedras evolutivas", Fossils = "Fósiles", Plates = "Tablas", Others = "Otros objetos";
    private const string Table = "DepositItemRawData", File = BdspProject.Digging;
    internal const int Columns = 6;
    // The gems are not items, and the two Mysterious Shards are not in the list of item names.
    private static readonly string[] SphereNames = ["Gema Roja S", "Gema Azul S", "Gema Verde S", "Gema Prisma S", "Gema Blanca S", "Gema Roja L", "Gema Azul L", "Gema Verde L", "Gema Prisma L", "Gema Blanca L"];

    private static IEnumerable<UnityValue> Rows(BdspTables t) => t.Peek(File, Table)["Deposit"].Items;
    private static int[] Weights(UnityValue row) => [.. Enumerable.Range(1, Columns).Select(c => row["ratio" + c].Int)];

    /// <summary>Everything the original game buries, in its order.</summary>
    internal static IReadOnlyList<BdspBuried> All(BdspTables original, IReadOnlyList<string> names)
    {
        var items = original.Peek(BdspProject.Personal, "UgItemTable")["table"].Items.ToDictionary(r => r["UgItemID"].Int, r => r["ItemTableID"].Int);
        return [.. Rows(original).Where(r => Weights(r).Any(w => w > 0)).Select(r =>
        {
            int id = r["itemId"].Int, item = Math.Max(0, items[id]);
            return new BdspBuried(id, item, item switch { 0 => SphereNames[id - 1], 1808 => "Esquirla Extraña S", 1809 => "Esquirla Extraña L", _ => names[item] }, Group(item), Weights(r));
        })];
    }
    private static string Group(int item) => item switch
    {
        0 => Spheres, >= 80 and <= 85 => Evolution, >= 99 and <= 105 => Fossils, (>= 298 and <= 313) or 644 => Plates, _ => Others,
    };

    /// <summary>The banned numbers of a profile, in order and without repeats; a 0 alone bans nothing.</summary>
    internal static int[] Parse(string text, IReadOnlyList<BdspBuried> all)
    {
        if (text.Trim() == "0")
            return [];
        var known = all.Select(b => b.Id).ToHashSet();
        return [.. text.Split(',').Select(p => int.TryParse(p.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int id) && known.Contains(id) ? id
            : throw new ArgumentException($"«{p.Trim()}» no es un objeto que se pueda excavar en el Subsuelo.")).Distinct().Order()];
    }

    /// <summary>
    /// The game draws again until each find fits, and it only accepts one plate per wall. Without something small, repeatable and present during the
    /// whole story it would keep drawing for ever, so at least one must stay. A find of 3×3 always has room next to the other three.
    /// </summary>
    internal static bool CanFill(BdspTables original, IReadOnlyCollection<int> banned) => Rows(original).Any(r =>
    {
        string[] shape = r["shape"].Text.Split('.', StringSplitOptions.RemoveEmptyEntries);
        // The game shares the weight among the turned copies of the find and drops the remainder.
        return !banned.Contains(r["itemId"].Int) && r["bIsOnly"].Int == 0 && shape.Length <= 3 && shape.All(l => l.Length <= 3) && Weights(r).All(w => w / (r["turn"].Int + 1) > 0);
    });

    /// <summary>Leaves out exactly these; the others have the weight of the original game.</summary>
    internal static void Ban(BdspTables t, BdspTables original, IReadOnlyCollection<int> banned)
    {
        var first = Rows(original).ToDictionary(r => r["itemId"].Int);
        foreach (var row in t.Table(File, Table)["Deposit"].Items)
            for (int c = 1; c <= Columns; c++)
                row["ratio" + c].Int = banned.Contains(row["itemId"].Int) ? 0 : first[row["itemId"].Int]["ratio" + c].Int;
    }

    /// <summary>What the original game buries and this one never does.</summary>
    internal static int[] Banned(BdspTables t, BdspTables original)
    {
        var now = Rows(t).ToDictionary(r => r["itemId"].Int, Weights);
        return [.. Rows(original).Where(r => Weights(r).Any(w => w > 0) && now.TryGetValue(r["itemId"].Int, out var w) && w.All(x => x == 0)).Select(r => r["itemId"].Int).Order()];
    }
}

public sealed partial class BdspData
{
    /// <summary>The extraction has the file of the digging game.</summary>
    public bool HasDigging => _t.Has(BdspProject.Digging);
    public IReadOnlyList<BdspBuried> Buried() => BdspDigging.All(Original._t, ItemNames);
    /// <summary>The numbers of what is never found by digging.</summary>
    public IReadOnlyList<int> BuriedBans => HasDigging ? BdspDigging.Banned(_t, Original._t) : [];
    /// <summary>Whether the game can still fill a wall with these left out.</summary>
    public bool CanDigWithout(IReadOnlyCollection<int> banned) => BdspDigging.CanFill(Original._t, banned);
}
