#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using pk3DS.Core.BDSP;

namespace pk3DS.Core.NX;

/// <summary>
/// What the counter of every Pokémon Center also sells, and from how many badges. The game has an inventory of that counter for each number of
/// badges (0 to 8) and lists all of what it has, so nothing in its code changes: the longer lists go at the end of the file.
/// </summary>
public static class SwordShieldBadgeShop
{
    private const ulong Counter = 0x66CA73B2966BB871;
    // Left out: DeepSeaTooth, DeepSeaScale and Razor Fang, that evolve nothing here and have no price.
    public static readonly IReadOnlyList<BdspBadgeShop.Group> Groups =
    [
        new("Piedras Fuego, Agua, Trueno, Hoja, Solar y Lunar", [82, 84, 83, 85, 80, 81], 2),
        new("Piedras Día, Noche, Alba, Hielo y Oval", [107, 108, 109, 849, 110], 4),
        new("Objetos para evolucionar equipados o por intercambio", [221, 233, 235, 252, 537, 321, 322, 323, 324, 325, 326, 646, 647], 5),
        new("Confites, manzanas, teteras y adornos de Galar", [1109, 1110, 1111, 1112, 1113, 1114, 1115, 1117, 1116, 1253, 1254, 1582, 1592], 5),
        new("Mentas", [.. Enumerable.Range(1231, 21)], 6),
    ];

    /// <summary>One number for each group: the badges it asks for (0 to 8), or -1 when it is not sold.</summary>
    public static int[] Parse(string text) => BdspBadgeShop.Parse(text, Groups);

    private static int[] Inventories(SwitchFlatBuffer shops)
    {
        int counter = shops.Tables(shops.Root, 1, true).Where(s => shops.Field(s, 0, 8) is var at && at >= 0 && shops.U64(at) == Counter).DefaultIfEmpty(-1).First();
        int[] all = counter < 0 ? [] : shops.Tables(counter, 1, true);
        return all.Length == BdspBadgeShop.Badges + 1 && all.Distinct().Count() == all.Length ? all : throw new InvalidDataException("El mostrador de los Centros Pokémon no es el conocido.");
    }

    private static List<int> Items(SwitchFlatBuffer shops, int inventory) => [.. shops.Vector(inventory, 0, 4, true).Select(shops.I32)];

    /// <summary>The badges each group asks for now; null when none is sold.</summary>
    public static string? Read(byte[] file)
    {
        var shops = new SwitchFlatBuffer(file);
        return BdspBadgeShop.Sold([.. Inventories(shops).Select(i => Items(shops, i))], Groups);
    }

    private static int Price(byte[] items, int id)
    {
        int count = BinaryPrimitives.ReadUInt16LittleEndian(items), start = BinaryPrimitives.ReadInt32LittleEndian(items.AsSpan(0x40));
        if (id >= count)
            return -1;
        int at = start + (BinaryPrimitives.ReadUInt16LittleEndian(items.AsSpan(0x44 + (id * 2))) * 48);
        return at >= start && at <= items.Length - 48 ? at : throw new InvalidDataException("Objeto fuera de la tabla.");
    }

    internal static SwordShieldDataResult Apply(IReadOnlyDictionary<string, byte[]> files, string wanted)
    {
        int[] badges = Parse(wanted);
        byte[] source = files[SwordShieldDataEditor.ShopPath], items = [.. files[SwordShieldDataEditor.ItemPath]];
        var shops = new SwitchFlatBuffer(source);
        int[] inventories = Inventories(shops);
        List<int>[] stages = [.. inventories.Select(i => Items(shops, i))];
        string[] before = [.. stages.Select(s => string.Join(',', s))];
        var changes = new List<SwordShieldDataChange>();
        bool priced = false;
        foreach (var (group, badge) in Groups.Zip(badges))
            foreach (int item in group.Items)
            {
                int was = BdspBadgeShop.From(stages, item), price = Price(items, item);
                if (price < 0)
                    throw new InvalidDataException("Esta versión del juego no tiene el objeto " + item + ".");
                if (was != badge)
                {
                    for (int stage = 0; stage < stages.Length; stage++)
                    {
                        stages[stage].RemoveAll(i => i == item);
                        if (badge != BdspBadgeShop.NotSold && stage >= badge)
                            stages[stage].Add(item);
                    }
                    changes.Add(new(SwordShieldDataEditor.ShopPath, "Tienda por medallas · " + item, "Medallas", was, badge));
                }
                // A mint costs 20, for nobody sells it for money: bought at that price it could be sold for profit.
                int now = BinaryPrimitives.ReadInt32LittleEndian(items.AsSpan(price)), target = badge == BdspBadgeShop.NotSold ? 20 : BdspBadgeShop.MintPrice;
                if (item is < 1231 or > 1251 || was == badge || now != (badge == BdspBadgeShop.NotSold ? BdspBadgeShop.MintPrice : 20))
                    continue;
                BinaryPrimitives.WriteInt32LittleEndian(items.AsSpan(price), target);
                changes.Add(new(SwordShieldDataEditor.ItemPath, item + " / 0", "Precio", now, target));
                priced = true;
            }
        var result = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (priced)
            result[SwordShieldDataEditor.ItemPath] = items;
        if (Enumerable.Range(0, stages.Length).Any(s => string.Join(',', stages[s]) != before[s]))
            result[SwordShieldDataEditor.ShopPath] = Write(shops, inventories, stages, before);
        return new(result, changes);
    }

    private static byte[] Write(SwitchFlatBuffer shops, int[] inventories, List<int>[] stages, string[] before)
    {
        var data = new List<byte>(shops.Data);
        while (data.Count % 4 != 0)
            data.Add(0);
        byte[] number = new byte[4];
        void Add(int value) { BinaryPrimitives.WriteInt32LittleEndian(number, value); data.AddRange(number); }
        for (int s = 0; s < stages.Length; s++)
        {
            if (string.Join(',', stages[s]) == before[s])
                continue;
            // In its place when it fits (the lists of this counter are its own), so going back and forth does not grow the file.
            int field = shops.Field(inventories[s], 0), vector = shops.Reference(field);
            bool fits = stages[s].Count <= shops.I32(vector);
            int at = fits ? vector : data.Count;
            if (fits)
            {
                int k = at;
                foreach (int value in stages[s].Prepend(stages[s].Count))
                {
                    BinaryPrimitives.WriteInt32LittleEndian(number, value);
                    for (int b = 0; b < 4; b++)
                        data[k++] = number[b];
                }
                continue;
            }
            BinaryPrimitives.WriteInt32LittleEndian(number, at - field);
            for (int b = 0; b < 4; b++)
                data[field + b] = number[b];
            Add(stages[s].Count);
            stages[s].ForEach(Add);
        }
        byte[] file = [.. data];
        // Every other shop still reads the same, and this counter what was asked.
        var after = new SwitchFlatBuffer(file);
        string Others(SwitchFlatBuffer f) => string.Join('|', f.Tables(f.Root, 0, true).Select(t => string.Join(',', Items(f, f.Table(t, 1))))
            .Concat(f.Tables(f.Root, 1, true).Where(t => f.U64(f.Field(t, 0, 8)) != Counter).SelectMany(t => f.Tables(t, 1, true).Select(i => string.Join(',', Items(f, i))))));
        if (Others(after) != Others(shops) || !Inventories(after).Select(i => string.Join(',', Items(after, i))).SequenceEqual(stages.Select(s => string.Join(',', s))))
            throw new InvalidDataException("La tienda por medallas no superó la reapertura.");
        return file;
    }
}
