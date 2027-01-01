#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace pk3DS.Core.BDSP;

/// <summary>
/// Something that can be buried in the walls of the Grand Underground: its number there, its item (0 for a gem) and its weight in each of the six
/// columns of the game. An added one is not buried in the original, and has the weight it would get.
/// </summary>
public sealed record BdspBuried(int Id, int Item, string Name, string Group, IReadOnlyList<int> Weights, bool Added = false);

/// <summary>
/// What is found by digging in the Grand Underground. A wall has from two to four finds (one can be a box with a statue); each one is drawn by weight
/// from <c>DepositItemRawData</c>. There is a column of weights for each game at the start, further on and with the National Pokédex. An item with no
/// weight is never drawn, as the Oval Stone in the original game.
/// </summary>
internal static class BdspDigging
{
    internal const string Spheres = "Gemas", Evolution = "Piedras evolutivas", Carried = "Objetos para evolucionar", Fossils = "Fósiles", Plates = "Tablas", Others = "Otros objetos";
    private const string Table = "DepositItemRawData", File = BdspProject.Digging;
    internal const int Columns = 6;
    // The gems are not items, and the two Mysterious Shards are not in the list of item names.
    private static readonly string[] SphereNames = ["Gema Roja S", "Gema Azul S", "Gema Verde S", "Gema Prisma S", "Gema Blanca S", "Gema Roja L", "Gema Azul L", "Gema Verde L", "Gema Prisma L", "Gema Blanca L"];

    private static IEnumerable<UnityValue> Rows(BdspTables t) => t.Peek(File, Table)["Deposit"].Items;
    private static int[] Weights(UnityValue row) => [.. Enumerable.Range(1, Columns).Select(c => row["ratio" + c].Int)];

    // ---- stones that the original game never buries -----------------------------------------------------------------------------------------
    /// <summary>One more stone: its number in the Underground, its item, and the find whose shape and picture it has.</summary>
    private sealed record Stone(int Id, int Item, int Like, string Group = Evolution);
    // The Oval Stone has its row, its name and its picture, only without weight. The others go in numbers that no find, statue or gem has, and the
    // game has no picture of them in the wall: Sun Stone, Moon Stone, Water Stone and Icy Rock. Then, what a Pokémon carries to evolve and is hard to
    // find elsewhere: Prism Scale, Dragon Scale, Electirizer and Magmarizer, seen as Heart Scale, Hard Stone, Iron Ball and Heat Rock.
    private const int Oval = 23;
    private static readonly Stone[] Stones = [new(Oval, 110, Oval), new(62, 107, 17), new(63, 108, 18), new(64, 109, 21), new(65, 849, 38),
        new(66, 537, 27, Carried), new(67, 235, 44, Carried), new(68, 322, 37, Carried), new(69, 323, 40, Carried)];
    // What the stones of the original weigh, more or less: at the start, further on and with the National Pokédex, the same in both games.
    private static readonly int[] StoneWeights = [3, 15, 15, 3, 15, 15];
    private static readonly string[] NameForms = ["", "_acc", "_classified", "_acc_classified", "_plural", "_plural_classified"];
    private const string WallPictures = "dig_texture_atlas", FoundPictures = "dig_result_items_atlas";

    internal static int[] Added(BdspTables t) => [.. Rows(t).Where(r => Stones.Any(s => s.Id == r["itemId"].Int) && Weights(r).Any(w => w > 0)).Select(r => r["itemId"].Int).Order()];

    /// <summary>Buries exactly these stones besides the finds of the game; what the others had goes back to the original.</summary>
    internal static void Add(BdspTables t, BdspTables original, IReadOnlyCollection<int> wanted)
    {
        int[] now = [.. Rows(t).Select(r => r["itemId"].Int)];
        var rows = t.Table(File, Table)["Deposit"];
        rows.Items.RemoveAll(r => Stones.Any(s => s.Id != Oval && s.Id == r["itemId"].Int));
        foreach (var stone in Stones.Where(s => wanted.Contains(s.Id)))
        {
            var row = rows.Items.Single(r => r["itemId"].Int == stone.Like);
            if (stone.Id != Oval)
            {
                rows.Items.Add(row = row.Clone());
                (row["itemId"].Int, row["MSLabelId"].Int) = (stone.Id, stone.Id);
            }
            for (int c = 1; c <= Columns; c++)
                row["ratio" + c].Int = StoneWeights[c - 1];
        }
        var made = Stones.Where(s => s.Id != Oval && wanted.Contains(s.Id)).ToArray();
        if (made.Length == 0 && !now.Any(n => Stones.Any(s => s.Id != Oval && s.Id == n)))
            return;
        // The game asks for a picture by the number of the find and its turn, and looks for that name in a list next to the one of the pictures.
        foreach (var (atlas, name) in new[] { (WallPictures, "dig_dep_{0:000}_{1}"), (FoundPictures, "dig_item_{0:000}") })
        {
            var (names, pictures) = (t.Table(File, atlas)["m_PackedSpriteNamesToIndex"], t.Table(File, atlas)["m_PackedSprites"]);
            int first = original.Peek(File, atlas)["m_PackedSprites"].Count;
            names.Items.RemoveRange(first, names.Count - first);
            pictures.Items.RemoveRange(first, pictures.Count - first);
            foreach (var stone in made)
                for (int turn = 0; turn < 4; turn++)
                {
                    string Name(int id) => string.Format(CultureInfo.InvariantCulture, name, id, turn);
                    int from = names.Items.FindIndex(n => n.Text == Name(stone.Like));
                    if (from < 0 || names.Items.Any(n => n.Text == Name(stone.Id)))
                        continue;
                    var label = names[from].Clone();
                    label.Text = Name(stone.Id);
                    names.Items.Add(label);
                    pictures.Items.Add(pictures[from].Clone());
                }
        }
        var finds = t.Table(BdspProject.Personal, "UgItemTable")["table"];
        foreach (var stone in Stones.Where(s => s.Id != Oval))
        {
            bool on = made.Contains(stone);
            finds.Items[stone.Id] = original.Peek(BdspProject.Personal, "UgItemTable")["table"][stone.Id].Clone();
            if (on)
                (finds[stone.Id]["ItemTableID"].Int, finds[stone.Id]["StonestatueeffectID"].Int) = (stone.Item, -1);
            // The message takes the name by its place in a list; its words, sex and size are those of the item.
            foreach (string language in BdspProject.Languages)
                foreach (string form in NameForms)
                {
                    string file = BdspOwnCode.TextFile(language), list = language + "_dp_underground_name" + form;
                    var words = original.Peek(file, list)["labelDataArray"][stone.Id].Clone();
                    if (on)
                    {
                        words = original.Peek(file, language + "_ss_itemname" + form)["labelDataArray"].Items.Single(l => l["labelName"].Text == $"ITEMNAME_{stone.Item:000}").Clone();
                        (words["labelIndex"].Int, words["arrayIndex"].Int, words["labelName"].Text) = (stone.Id, stone.Id, $"UNDERGROUND_NAME_{stone.Id:000}");
                    }
                    t.Table(file, list)["labelDataArray"].Items[stone.Id] = words;
                }
        }
    }

    /// <summary>Everything the original game buries, in its order, and the stones that can be added.</summary>
    internal static IReadOnlyList<BdspBuried> All(BdspTables original, IReadOnlyList<string> names)
    {
        var items = original.Peek(BdspProject.Personal, "UgItemTable")["table"].Items.ToDictionary(r => r["UgItemID"].Int, r => r["ItemTableID"].Int);
        return [.. Rows(original).Where(r => Weights(r).Any(w => w > 0)).Select(r =>
        {
            int id = r["itemId"].Int, item = Math.Max(0, items[id]);
            return new BdspBuried(id, item, item switch { 0 => SphereNames[id - 1], 1808 => "Esquirla Extraña S", 1809 => "Esquirla Extraña L", _ => names[item] }, Group(item), Weights(r));
        }), .. Stones.Select(s => new BdspBuried(s.Id, s.Item, names[s.Item], s.Group, StoneWeights, true))];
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
    internal static bool CanFill(BdspTables original, IReadOnlyCollection<int> banned, IReadOnlyCollection<int> added)
    {
        // The game shares the weight among the turned copies of the find and drops the remainder.
        static bool Fits(UnityValue row, int[] weights) => row["shape"].Text.Split('.', StringSplitOptions.RemoveEmptyEntries) is var shape
            && row["bIsOnly"].Int == 0 && shape.Length <= 3 && shape.All(l => l.Length <= 3) && weights.All(w => w / (row["turn"].Int + 1) > 0);
        return Rows(original).Any(r => !banned.Contains(r["itemId"].Int) && Fits(r, Weights(r)) || Stones.Any(s => added.Contains(s.Id) && s.Like == r["itemId"].Int && Fits(r, StoneWeights)));
    }

    /// <summary>Leaves out exactly these; the others have the weight of the original game.</summary>
    internal static void Ban(BdspTables t, BdspTables original, IReadOnlyCollection<int> banned)
    {
        var first = Rows(original).ToDictionary(r => r["itemId"].Int);
        foreach (var row in t.Table(File, Table)["Deposit"].Items.Where(r => first.ContainsKey(r["itemId"].Int)))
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
    /// <summary>The numbers of the stones that the original game never buries and this one does.</summary>
    public IReadOnlyList<int> BuriedAdds => HasDigging ? BdspDigging.Added(_t) : [];
    /// <summary>Whether the game can still fill a wall with these left out and these stones besides.</summary>
    public bool CanDigWithout(IReadOnlyCollection<int> banned, IReadOnlyCollection<int> added) => BdspDigging.CanFill(Original._t, banned, added);
}
