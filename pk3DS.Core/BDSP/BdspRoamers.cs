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
    internal static IEnumerable<(int Place, uint Word)> Changes(BdspGame game, IReadOnlyList<int> species)
    {
        if (species.Count != 2 || species[0] == species[1] || species.Any(s => s is < 1 or > BdspData.LastSpecies))
            throw new ArgumentException("Los dos Pokémon errantes deben ser distintos.");
        return Places[game.Key].Select((p, i) => (p, Word(i, species[i % 2])));
    }

    /// <summary>Takes the two species out of a patch; false when their places are there with something else.</summary>
    internal static bool Take(BdspGame game, Dictionary<int, uint> words, ref int[]? species)
    {
        int[] places = Places[game.Key];
        if (!places.Any(words.ContainsKey))
            return true;
        int Number(int i) => (int)(words.GetValueOrDefault(places[i]) >> 5 & 0xFFFF);
        int[] read = [Number(0), Number(1)];
        if (read[0] == read[1] || read.Any(s => s is < 1 or > BdspData.LastSpecies) || !Changes(game, read).All(c => words.TryGetValue(c.Place, out uint w) && w == c.Word))
            return false;
        foreach (int place in places)
            words.Remove(place);
        species = read;
        return true;
    }

    /// <summary>Whether the program has the original numbers in every place.</summary>
    internal static bool Matches(BdspGame game, Func<int, uint> word) => Places[game.Key].Select((p, i) => word(p) == Word(i, Original[i % 2])).All(x => x);
}

/// <summary>The changes to the program of the game, in one patch file (IPS32): the roaming pair, the pictures of the starters, the trades, the held items and the ones with code of their own.</summary>
internal static class BdspCodePatch
{
    /// <summary>The offsets of a patch count from the start of the file, header included.</summary>
    private const int Header = 0x100;

    internal static byte[]? Write(IReadOnlyList<(int Place, uint Word)> changes)
    {
        if (changes.Count == 0)
            return null;
        using var o = new MemoryStream();
        o.Write("IPS32"u8);
        Span<byte> record = stackalloc byte[10];
        foreach (var (place, word) in changes)
        {
            BinaryPrimitives.WriteUInt32BigEndian(record, (uint)(place + Header));
            BinaryPrimitives.WriteUInt16BigEndian(record[4..], 4);
            BinaryPrimitives.WriteUInt32LittleEndian(record[6..], word);
            o.Write(record);
        }
        o.Write("EEOF"u8);
        return o.ToArray();
    }

    /// <summary>Whether a patch is one of these, the roaming pair it sets if it does, whether held items come back and the extras. The rest is read from the tables.</summary>
    internal static bool Read(BdspGame game, byte[] patch, out int[]? roamers) => Read(game, patch, out roamers, out _, out _);
    internal static bool Read(BdspGame game, byte[] patch, out int[]? roamers, out bool itemsReturn, out BdspExtras extras)
    {
        extras = new();
        roamers = null;
        itemsReturn = false;
        if (patch.Length <= 9 || (patch.Length - 9) % 10 != 0 || !patch.AsSpan(0, 5).SequenceEqual("IPS32"u8) || !patch.AsSpan(patch.Length - 4).SequenceEqual("EEOF"u8))
            return false;
        var words = new Dictionary<int, uint>();
        for (int at = 5; at < patch.Length - 4; at += 10)
            if (BinaryPrimitives.ReadUInt16BigEndian(patch.AsSpan(at + 4)) != 4 || !words.TryAdd((int)BinaryPrimitives.ReadUInt32BigEndian(patch.AsSpan(at)) - Header, BinaryPrimitives.ReadUInt32LittleEndian(patch.AsSpan(at + 6))))
                return false;
        int[]? pair = null;
        if (!BdspRoamers.Take(game, words, ref pair) || !BdspStarterView.Take(game, words) || !BdspTrades.Take(game, words) || !BdspReminderLevels.Take(game, words) || !BdspHeldItems.Take(game, words, out bool items) || !BdspOwnCode.Take(game, words, out var own) || words.Count > 0)
            return false;
        extras = own;
        itemsReturn = items;
        roamers = pair;
        return true;
    }

    /// <summary>Whether the program of an extraction is as measured in every place that can change; for the checks, because its build is already known.</summary>
    internal static bool Matches(BdspGame game, byte[] nso)
    {
        int offset = BinaryPrimitives.ReadInt32LittleEndian(nso.AsSpan(0x10)), size = BinaryPrimitives.ReadInt32LittleEndian(nso.AsSpan(0x18)), packed = BinaryPrimitives.ReadInt32LittleEndian(nso.AsSpan(0x60));
        byte[] text = (nso[0x0C] & 1) != 0 ? Lz4.Decompress(nso.AsSpan(offset, packed), size) : nso.AsSpan(offset, size).ToArray();
        uint Word(int place) => BinaryPrimitives.ReadUInt32LittleEndian(text.AsSpan(place));
        return BdspRoamers.Matches(game, Word) && BdspStarterView.Matches(game, Word) && BdspTrades.Matches(game, Word) && BdspReminderLevels.Matches(game, Word) && BdspHeldItems.Matches(game, Word) && BdspOwnCode.Matches(game, Word);
    }

    /// <summary>Where the patch goes: next to romfs in the mod folder of Ryujinx, or in the patches folder of Atmosphère.</summary>
    internal static string PathIn(BdspGame game, bool atmosphere) => atmosphere ? $"atmosphere/exefs_patches/Randomizer-{game.Key}/{game.BuildId}.ips" : $"exefs/{game.BuildId}.ips";
}
