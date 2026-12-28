#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.BDSP;

/// <summary>
/// One of each object in the special shops: the second counter of the towns, the special shops and the Battle Tower. Each product has a flag of the save
/// by its place in its shop, so a mod whose shops change in the middle of a game can take one product for another.
/// </summary>
public static class BdspSinglePurchase
{
    // How many products of each kind the code of the program looks at (tools/bdsp-code/build.py), and one bit for each object.
    private const int Towns = 128, Special = 192, Points = 192;
    internal const int Marks = Towns + Special + Points, ItemWords = 58;
    /// <summary>What nothing is left out with, in the options: an empty text would mean that nothing is asked.</summary>
    public const string None = "0";
    // The row of the table of messages that the code asks for: the one after the last of the game.
    private const int MessageRow = 26;
    private const string Label = "SS_fld_shop_900", Like = "SS_fld_shop_127", File = "ss_fld_shop";
    private static readonly Dictionary<string, string> Words = new()
    {
        ["jpn_kanji"] = "この道具はもう買いました。", ["jpn"] = "このどうぐはもうかいました。", ["english"] = "You already bought this item.", ["french"] = "Vous avez déjà acheté cet objet.", ["italian"] = "Hai già comprato questo strumento.",
        ["german"] = "Du hast dieses Item bereits gekauft.", ["spanish"] = "Ya compraste este objeto.", ["korean"] = "이미 구입한 도구입니다.", ["simp_chinese"] = "你已经购买过这个道具了。", ["trad_chinese"] = "你已經購買過這個道具了。",
    };

    private static IEnumerable<(int Start, int Room, UnityValue[] Rows, string Shop)> Kinds(BdspTables t)
    {
        var shops = t.Peek(BdspProject.Masterdatas, "ShopTable");
        yield return (0, Towns, [.. shops["FS"].Items.Where(r => r["ZoneID"].Int >= 0)], "ZoneID");
        yield return (Towns, Special, [.. shops["FixedShop"].Items], "ShopID");
        yield return (Towns + Special, Points, [.. shops["BPShop"].Items], "NPCID");
    }
    // What every shop sells without a limit is not limited at the second counter either.
    private static HashSet<int> Everywhere(BdspTables t) => [.. t.Peek(BdspProject.Masterdatas, "ShopTable")["FS"].Items.Where(r => r["ZoneID"].Int < 0).Select(r => r["ItemNo"].Int)];

    /// <summary>The objects that the special shops sell, which are the ones that can be left out.</summary>
    internal static int[] Sold(BdspTables t)
    {
        var everywhere = Everywhere(t);
        return [.. Kinds(t).SelectMany(k => k.Rows.Select(r => r["ItemNo"].Int).Where(i => k.Start > 0 || !everywhere.Contains(i))).Distinct().Order()];
    }
    internal static bool Fits(BdspTables t) => Kinds(t).All(k => k.Rows.Length <= k.Room);

    /// <summary>The table of the code: the number of the shop plus one, and the object. An empty place is a product without a limit.</summary>
    internal static uint[] Counters(BdspTables t)
    {
        var words = new uint[Marks];
        var everywhere = Everywhere(t);
        foreach (var (start, room, rows, shop) in Kinds(t))
            for (int i = 0; i < Math.Min(room, rows.Length); i++)
                if (rows[i]["ItemNo"].Int is var item && (start > 0 || !everywhere.Contains(item)))
                    words[start + i] = (uint)(rows[i][shop].Int + 1) << 16 | (ushort)item;
        return words;
    }

    /// <summary>The numbers of the objects without a limit, in order; <see cref="None"/> for none.</summary>
    public static int[] Parse(string text)
    {
        if (text.Trim() is None or "")
            return [];
        int[] items = [.. text.Split(',').Select(p => int.TryParse(p, out int n) ? n : 0)];
        return items.All(i => i is > 0 and < ItemWords * 32) ? [.. items.Distinct().Order()] : throw new ArgumentException("La lista de objetos sin límite de la compra única tiene un número que no es de un objeto.");
    }
    internal static uint[] Bits(IEnumerable<int> items)
    {
        var words = new uint[ItemWords];
        foreach (int item in items)
            words[item / 32] |= 1u << item % 32;
        return words;
    }
    internal static string Items(IReadOnlyList<uint> bits) => string.Join(',', Enumerable.Range(0, ItemWords * 32).Where(i => (bits[i / 32] >> i % 32 & 1) != 0));

    /// <summary>What the shop says about an object that was already bought, in the ten languages.</summary>
    internal static void AddText(BdspTables tables)
    {
        var rows = tables.Table(BdspProject.UiTables, "UIDatabase")["ShopMessage"];
        if (rows.Count > MessageRow)
            return;
        var row = rows[MessageRow - 1].Clone();
        foreach (string kind in row.FieldNames)
            (row[kind][0].Text, row[kind][1].Text) = (File, Label);
        rows.Items.Add(row);
        foreach (var (language, text) in Words)
        {
            var labels = tables.Table(BdspOwnCode.TextFile(language), language + "_" + File)["labelDataArray"];
            var made = labels.Items.Single(l => l["labelName"].Text == Like).Clone();
            (made["labelIndex"].Int, made["arrayIndex"].Int, made["labelName"].Text) = (labels.Count, labels.Count, Label);
            var words = made["wordDataArray"];
            words.Items.RemoveRange(0, words.Count - 1);
            (words[0]["str"].Text, words[0]["strWidth"].Float) = (text, BdspOwnCode.Width(text));
            labels.Items.Add(made);
        }
    }
}
