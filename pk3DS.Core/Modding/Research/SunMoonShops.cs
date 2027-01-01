#nullable enable
using System;
using System.IO;
using System.Linq;

namespace pk3DS.Core.Modding.Research;

/// <summary>The fixed shop tables of the Sun and Moon Shop.cro: found by the bytes before them, so they may move when the CRO grows.</summary>
public static class SunMoonShops
{
    public static readonly byte[] RegularSignature = Convert.FromHexString("2D0000003B0000002F0000003D0000000000000000000000FFFFFFFF00000000100000000E0000000000000000000100");
    public static readonly byte[] BpSignature = [9, 11, 13, 15, 17, 19, 20, 21, 9, 4, 8, 12, 5, 4, 11, 3, 10, 6, 10, 6, 4, 5, 7, 1];
    public static readonly int[] RegularCounts = [9, 11, 13, 15, 17, 19, 20, 21, 9, 4, 8, 12, 5, 4, 11, 3, 10, 6, 10, 6, 4, 5, 7, 1];
    public static int Find(byte[] source, byte[] signature, int size)
    {
        int found = -1;
        for (int i = 0x5000; i <= source.Length - signature.Length; i++)
            if (source.AsSpan(i, signature.Length).SequenceEqual(signature))
            {
                if (found >= 0) throw new InvalidDataException("La firma de tiendas SM es ambigua.");
                found = i + signature.Length;
            }
        if (found < 0 || (long)found + size > source.Length) throw new InvalidDataException("No se reconoce la tabla de tiendas SM.");
        return found;
    }
    /// <summary>The shops as the pointers of the CRO say; false for a file without them.</summary>
    public static bool TryLayout(byte[] source, out Gen7RegularMartSnapshot layout)
    {
        try
        {
            return Gen7ExpandedMartTable.TryRead(source, out layout, out _) && layout.MartCount == RegularCounts.Length;
        }
        catch (InvalidDataException)
        {
            layout = null!;
            return false;
        }
    }
    public static ushort[][] Regular(byte[] source)
    {
        // Where its pointers say, also when it grew; the bytes before the table find it in a file without them.
        if (TryLayout(source, out var layout))
            return [.. layout.Inventories];
        int cursor = Find(source, RegularSignature, RegularCounts.Sum() * 2);
        return RegularCounts.Select(count => { var items = new ushort[count]; for (int i = 0; i < count; i++, cursor += 2) items[i] = BitConverter.ToUInt16(source, cursor); return items; }).ToArray();
    }
}
