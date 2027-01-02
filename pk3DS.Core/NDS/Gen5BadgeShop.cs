#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NDS;

/// <summary>
/// What the main counter of the shops sells in Black/White and their sequels, which keep a whole list for each of six steps of badges. The sequels have
/// a file for each list and another with how many products they have. Black and White have them in the field overlay, one after another: as every list
/// has everything of the one before, the six become one, of which each step sells a longer part.
/// </summary>
internal static class Gen5BadgeShop
{
    /// <summary>The badges that change the list.</summary>
    internal static readonly int[] Steps = [0, 1, 3, 5, 7, 8];
    internal const string SizesPath = "a/2/8/3";
    // Room of the screen of the shop, and of the three longest lists together.
    private const int BlackRoom = 40, SequelRoom = 45;
    private static readonly int[] BlackLists = [0, 16, 20, 23, 24, 25];

    internal static IReadOnlyList<BDSP.BdspBadgeShop.Group> Groups(Gen5Profile profile)
    {
        // Black and White have room for 21 more: without the Oval Stone and what Clamperl needs.
        int[] without = profile.Sequel ? [849] : [849, 110, 226, 227];
        int[] suggested = [1, 3, 5];
        return [.. BDSP.BdspBadgeShop.Groups.Take(3).Select((g, i) => new BDSP.BdspBadgeShop.Group(
            g.Name.Replace(", Hielo y Oval", profile.Sequel ? " y Oval" : "", StringComparison.Ordinal).Replace("Noche, Alba", profile.Sequel ? "Noche, Alba" : "Noche y Alba", StringComparison.Ordinal),
            [.. g.Items.Except(without)], suggested[i]))];
    }

    /// <summary>Where the list of each step is now in the overlay of Black and White; -1 for the lists that are not of the main counter.</summary>
    internal static (int Offset, int Size)? Place(Gen5Data data, byte[] overlay, int shop)
    {
        int step = Array.IndexOf(BlackLists, shop);
        if (step < 0 || data.Profile.Sequel)
            return null;
        var (pointers, sizes, start) = Tables(data);
        return ((int)(U32(overlay, pointers + step * 4) - start), overlay[sizes + step]);
    }

    private static (int Pointers, int Sizes, uint Base) Tables(Gen5Data data)
    {
        byte[] original = data.OriginalOverlay(data.Profile.ShopOverlay);
        int[] lists = [.. BlackLists.Select(s => data.Profile.ShopItemOffsets[s])];
        byte[] counts = [.. BlackLists.Select(s => (byte)data.Profile.ShopItemSizes[s])];
        int sizes = Gen4Data.FindUnique(original, counts, "los tamaños de las tiendas"), found = -1;
        for (int at = 0; at + 24 <= original.Length; at += 4)
        {
            uint start = U32(original, at) - (uint)lists[0];
            if (start is > 0x02000000 and < 0x02400000 && Enumerable.Range(1, 5).All(i => U32(original, at + i * 4) - (uint)lists[i] == start))
                found = found < 0 ? at : throw new InvalidDataException("Las listas de las tiendas están repetidas.");
        }
        return found >= 0 ? (found, sizes, U32(original, found) - (uint)lists[0]) : throw new InvalidDataException("Las listas de las tiendas no están donde se espera.");
    }

    /// <summary>The badges each group asks for now, or null when nothing was added.</summary>
    internal static string? Sold(Gen5Data data)
    {
        var shops = data.Shops();
        int[][] lists = [.. Lists(data.Profile).Select(s => shops[s].ToArray())];
        int[] now = [.. Groups(data.Profile).Select(g => Array.FindIndex(lists, l => l.Contains(g.Items[0])) is >= 0 and var step ? Steps[step] : BDSP.BdspBadgeShop.NotSold)];
        return now.All(n => n == BDSP.BdspBadgeShop.NotSold) ? null : string.Join(',', now);
    }

    private static int[] Lists(Gen5Profile profile) => profile.Sequel ? [0, 1, 2, 3, 4, 5] : BlackLists;

    internal static IEnumerable<Gen5Change> Apply(Gen5Data data, string text, Func<int, byte[]> overlay, Dictionary<string, byte[]> files)
    {
        var groups = Groups(data.Profile);
        int[] badges = BDSP.BdspBadgeShop.Parse(text, groups), before = Sold(data)?.Split(',').Select(int.Parse).ToArray() ?? [.. groups.Select(_ => BDSP.BdspBadgeShop.NotSold)];
        if (badges.Any(b => b != BDSP.BdspBadgeShop.NotSold && !Steps.Contains(b)))
            throw new ArgumentException("En quinta generación, las tiendas solo cambian con 0, 1, 3, 5, 7 y 8 medallas.");
        if (badges.SequenceEqual(before))
            throw new InvalidDataException("Las tiendas ya venden esos objetos con esas medallas.");
        var ours = groups.SelectMany(g => g.Items).ToHashSet();
        var shops = data.Shops();
        int[][] lists = [.. Lists(data.Profile).Select(s => shops[s].Where(i => !ours.Contains(i)).ToArray())];
        int[] Added(int step) => [.. groups.Zip(badges).Where(g => g.Second == Steps[step]).SelectMany(g => g.First.Items)];
        if (data.Profile.Sequel)
        {
            var sizes = Narc.Read(data.ReadRawFile(SizesPath));
            var shopFiles = data.CopyNarc(Gen5Profile.ShopItems);
            if (sizes.Files.Count != 1 || Enumerable.Range(0, 6).Any(i => sizes.Files[0][i] != shops[i].Count))
                throw new InvalidDataException("Los tamaños de las tiendas no son los esperados.");
            for (int step = 0; step < 6; step++)
            {
                int[] list = [.. lists[step], .. Enumerable.Range(0, step + 1).SelectMany(Added)];
                if (list.Length > SequelRoom)
                    throw new InvalidDataException("La tienda por medallas no cabe.");
                shopFiles.Files[step] = Bytes(list);
                sizes.Files[0][step] = (byte)list.Length;
            }
            files[data.PathOf(Gen5Profile.ShopItems)] = shopFiles.Write();
            files[SizesPath] = sizes.Write();
        }
        else
        {
            var (pointers, sizes, start) = Tables(data);
            int place = data.Profile.ShopItemOffsets[23];
            var all = new List<int>();
            byte[] code = overlay(data.Profile.ShopOverlay);
            for (int step = 0; step < 6; step++)
            {
                if (all.Except(ours).Except(lists[step]).Any())
                    throw new InvalidDataException("Las listas del mostrador principal no son las del juego.");
                all.AddRange(lists[step].Except(all).ToArray());
                all.AddRange(Added(step));
                BinaryPrimitives.WriteUInt32LittleEndian(code.AsSpan(pointers + step * 4), start + (uint)place);
                code[sizes + step] = (byte)all.Count;
            }
            if (all.Count > BlackRoom)
                throw new InvalidDataException("La tienda por medallas no cabe.");
            Bytes(all).CopyTo(code, place);
        }
        return groups.Select((g, i) => new Gen5Change("Tiendas por medallas", g.Name, before[i], badges[i])).Where(c => c.Before != c.After);
    }

    private static byte[] Bytes(IReadOnlyList<int> items)
    {
        byte[] list = new byte[items.Count * 2];
        for (int i = 0; i < items.Count; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(list.AsSpan(i * 2), (ushort)items[i]);
        return list;
    }

    private static uint U32(byte[] data, int at) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at));
}
