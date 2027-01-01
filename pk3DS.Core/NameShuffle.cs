#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core;

/// <summary>
/// Trades lines of a text bank of the 3DS games or Sword/Shield (the same encrypted format), without reading their characters: each line keeps
/// its exact contents and flags, so no language loses anything.
/// </summary>
public static class NameShuffle
{
    private const ushort Variable = 0x10;

    public static ushort[][] Lines(byte[] bank) => [.. Read(bank).Select(l => l.Text)];

    /// <summary>Line <c>key</c> takes the contents of line <c>value</c>.</summary>
    public static byte[] Rearrange(byte[] bank, IReadOnlyDictionary<int, int> from)
    {
        var lines = Read(bank);
        var made = lines.Select((line, i) => from.TryGetValue(i, out int source) ? lines[source] : line).ToArray();
        using var output = new MemoryStream();
        using var writer = new BinaryWriter(output);
        int section = BinaryPrimitives.ReadInt32LittleEndian(bank.AsSpan(12)), table = 4 + 8 * made.Length, at = table;
        writer.Write(bank, 0, section);
        writer.Write(0);
        foreach (var (text, flags) in made)
        {
            writer.Write(at);
            writer.Write((ushort)text.Length);
            writer.Write(flags);
            at += (text.Length + 1) / 2 * 4;
        }
        for (int i = 0; i < made.Length; i++)
        {
            ushort key = Key(i);
            foreach (ushort c in made[i].Text)
            {
                writer.Write((ushort)(c ^ key));
                key = Next(key);
            }
            if (made[i].Text.Length % 2 == 1)
                writer.Write((ushort)0);
        }
        byte[] result = output.ToArray();
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(4), at);
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(section), at);
        return result;
    }

    /// <summary>
    /// Who takes the name of whom among <paramref name="entries"/>. Trainers with the same name (rematches) keep sharing one; empty names and
    /// those written by the game, such as the rival's, stay where they are.
    /// </summary>
    /// <param name="banks">The same bank in each language.</param>
    public static Dictionary<int, int> Plan(IReadOnlyList<byte[]> banks, IEnumerable<int> entries, uint seed)
    {
        var languages = banks.Select(Lines).ToArray();
        int shortest = languages.Min(l => l.Length);
        var groups = entries.Where(i => i >= 0 && i < shortest && languages.All(l => Visible(l[i]))).Distinct().Order()
            .GroupBy(i => string.Join('/', languages.Select(l => string.Join(',', l[i])))).Select(g => g.ToArray()).ToArray();
        int[] order = [.. Enumerable.Range(0, groups.Length)];
        for (int i = order.Length - 1; i > 0; i--)
        {
            int j = NDS.Gen5Randomizer.Index(seed, "trainer-names/" + i, i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }
        var plan = new Dictionary<int, int>();
        for (int i = 0; i < groups.Length; i++)
            if (order[i] != i)
                foreach (int entry in groups[i])
                    plan[entry] = groups[order[i]][0];
        return plan;
    }

    private static bool Visible(ushort[] text) => text.Length > 1 && text[0] != 0 && !text.Contains(Variable);
    private static ushort Key(int line) => unchecked((ushort)(0x7C89 + line * 0x2983));
    private static ushort Next(ushort key) => (ushort)(key << 3 | key >> 13);

    private static (ushort[] Text, ushort Flags)[] Read(byte[] bank)
    {
        if (bank.Length < 20 || BinaryPrimitives.ReadUInt16LittleEndian(bank) != 1 || BinaryPrimitives.ReadUInt32LittleEndian(bank.AsSpan(8)) != 0)
            throw new InvalidDataException("Banco de nombres no compatible.");
        int count = BinaryPrimitives.ReadUInt16LittleEndian(bank.AsSpan(2)), size = BinaryPrimitives.ReadInt32LittleEndian(bank.AsSpan(4)), section = BinaryPrimitives.ReadInt32LittleEndian(bank.AsSpan(12));
        if (section < 16 || size < 4 + count * 8 || (long)section + size != bank.Length || BinaryPrimitives.ReadInt32LittleEndian(bank.AsSpan(section)) != size)
            throw new InvalidDataException("Banco de nombres truncado.");
        var lines = new (ushort[], ushort)[count];
        for (int i = 0; i < count; i++)
        {
            var row = bank.AsSpan(section + 4 + i * 8);
            int offset = BinaryPrimitives.ReadInt32LittleEndian(row), length = BinaryPrimitives.ReadUInt16LittleEndian(row[4..]);
            if (offset < 4 + count * 8 || offset > size - length * 2)
                throw new InvalidDataException("Nombre fuera del banco.");
            var text = new ushort[length];
            ushort key = Key(i);
            for (int c = 0; c < length; c++)
            {
                text[c] = (ushort)(BinaryPrimitives.ReadUInt16LittleEndian(bank.AsSpan(section + offset + c * 2)) ^ key);
                key = Next(key);
            }
            lines[i] = (text, BinaryPrimitives.ReadUInt16LittleEndian(row[6..]));
        }
        return lines;
    }
}
