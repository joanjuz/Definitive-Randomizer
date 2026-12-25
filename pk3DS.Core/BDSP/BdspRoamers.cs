#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace pk3DS.Core.BDSP;

/// <summary>
/// Mesprit and Cresselia, who flee around the region: their species are numbers in the program of the game. It keeps both in the save by place (first
/// and second), and turns a species into its place in the same few instructions, so changing all of them moves the pair to other species. After a
/// battle the record is only updated when it was against one of the two. The story goes on by flags of the script and does not look at the species.
/// The program itself is not part of the mod: a patch file (IPS32) says which instructions change. Every place was measured in each game.
/// </summary>
internal static class BdspRoamers
{
    internal static readonly int[] Original = [481, 488];
    internal static readonly string[] Scripts = ["d27r0103", "d15r0101"];
    // First species and second, one after the other, in the code of 1.3.0.
    private static readonly Dictionary<string, int[]> Places = new()
    {
        ["BD"] = [0x1F089CC, 0x1F089F4, 0x1F09B94, 0x1F09B98, 0x2C7E33C, 0x2C7E340, 0x1F08B40, 0x1F08B50, 0x1F08BB0, 0x1F08BB8, 0x1F08D70, 0x1F08D7C, 0x1F08ED0, 0x1F08ED8, 0x1F09058, 0x1F09060, 0x1F09304, 0x1F0930C],
        ["SP"] = [0x235002C, 0x2350054, 0x23511F4, 0x23511F8, 0x1B40F2C, 0x1B40F30, 0x23501A0, 0x23501B0, 0x2350210, 0x2350218, 0x23503D0, 0x23503DC, 0x2350530, 0x2350538, 0x23506B8, 0x23506C0, 0x2350964, 0x235096C],
    };
    // mov w9 / w8 with the number, and cmp of w0, w20 or w19 with it: what is left when the number is taken out.
    private static readonly uint[] Shapes = [0x52800009, 0x52800009, 0x52800008, 0x52800009, 0x52800008, 0x52800009, 0x7100001F, 0x7100001F, 0x7100001F, 0x7100001F, 0x7100029F, 0x7100029F, 0x7100001F, 0x7100001F, 0x7100001F, 0x7100001F, 0x7100027F, 0x7100027F];
    private static uint Word(int place, int species) => Shapes[place] | (uint)species << (place < 6 ? 5 : 10);
    /// <summary>The offsets of a patch count from the start of the file, header included.</summary>
    private const int Header = 0x100;

    internal static byte[] Patch(BdspGame game, IReadOnlyList<int> species)
    {
        if (species.Count != 2 || species[0] == species[1] || species.Any(s => s is < 1 or > BdspData.LastSpecies))
            throw new ArgumentException("Los dos Pokémon errantes deben ser distintos.");
        using var o = new MemoryStream();
        o.Write("IPS32"u8);
        int[] places = Places[game.Key];
        for (int i = 0; i < places.Length; i++)
        {
            Span<byte> record = stackalloc byte[10];
            BinaryPrimitives.WriteUInt32BigEndian(record, (uint)(places[i] + Header));
            BinaryPrimitives.WriteUInt16BigEndian(record[4..], 4);
            BinaryPrimitives.WriteUInt32LittleEndian(record[6..], Word(i, species[i % 2]));
            o.Write(record);
        }
        o.Write("EEOF"u8);
        return o.ToArray();
    }

    /// <summary>The species of a patch made by <see cref="Patch"/>, or null when it is another patch.</summary>
    internal static int[]? Read(BdspGame game, byte[] patch)
    {
        if (patch.Length != 9 + 10 * Shapes.Length)
            return null;
        int Number(int place) => (int)(BinaryPrimitives.ReadUInt32LittleEndian(patch.AsSpan(5 + 10 * place + 6)) >> 5 & 0xFFFF);
        int[] species = [Number(0), Number(1)];
        return species[0] != species[1] && species.All(s => s is >= 1 and <= BdspData.LastSpecies) && Patch(game, species).AsSpan().SequenceEqual(patch) ? species : null;
    }

    /// <summary>Whether the program of an extraction has the original numbers in every place; for the checks, because its build is already known.</summary>
    internal static bool Matches(BdspGame game, byte[] nso)
    {
        int offset = BinaryPrimitives.ReadInt32LittleEndian(nso.AsSpan(0x10)), size = BinaryPrimitives.ReadInt32LittleEndian(nso.AsSpan(0x18)), packed = BinaryPrimitives.ReadInt32LittleEndian(nso.AsSpan(0x60));
        byte[] text = (nso[0x0C] & 1) != 0 ? Lz4.Decompress(nso.AsSpan(offset, packed), size) : nso.AsSpan(offset, size).ToArray();
        return Places[game.Key].Select((p, i) => BinaryPrimitives.ReadUInt32LittleEndian(text.AsSpan(p)) == Word(i, Original[i % 2])).All(x => x);
    }

    /// <summary>Where the patch goes: next to romfs in the mod folder of Ryujinx, or in the patches folder of Atmosphère.</summary>
    internal static string PathIn(BdspGame game, bool atmosphere) => atmosphere ? $"atmosphere/exefs_patches/Randomizer-{game.Key}/{game.BuildId}.ips" : $"exefs/{game.BuildId}.ips";
}
