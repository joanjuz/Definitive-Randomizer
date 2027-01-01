#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.NDS;

/// <summary>
/// One more script in the file all the maps share, for the key items that remember moves and change nicknames and for the mint: it asks for a Pokémon and opens the
/// screen the game already has for it, or the list of natures. The number of the item used comes in the first parameter of the script.
/// </summary>
internal static class NdsMenuScript
{
    private const ushort End = 0xFD13, UsedItem = 0x8000, Taken = 0x8004, Slot = 0x8005, Result = 0x800C, Mark = 0x4D4E;

    private const int NoMoves = 0, Egg = 1, Which = 2, Same = 3, Changed = 4, FirstNature = 5;
    private static readonly string[] Names = ["Hardy", "Lonely", "Brave", "Adamant", "Naughty", "Bold", "Docile", "Relaxed", "Impish", "Lax", "Timid", "Hasty", "Serious", "Jolly", "Naive", "Modest", "Mild", "Quiet", "Bashful", "Rash", "Calm", "Gentle", "Sassy", "Careful", "Quirky"];
    private static readonly string[] Stats = ["Attack", "Defense", "Speed", "Sp. Atk", "Sp. Def"];
    private static IEnumerable<(string Name, string Up, string Down)> Natures() => Names.Select((n, i) => (n, Stats[i / 5], Stats[i % 5]));
    /// <summary>The lines the script says, from the first of them.</summary>
    internal static readonly string[] Lines = ["That Pokémon has no moves\\nto remember.", "An Egg can’t do that.", "Which nature should it have?", "It won’t have any effect.", "The Pokémon’s nature changed!",
        .. Natures().Select(n => n.Up == n.Down ? n.Name : $"{n.Name} (+{n.Up}, -{n.Down})")];

    /// <summary>How many scripts the file has.</summary>
    internal static int Count(byte[] script)
    {
        int count = 0;
        while (BinaryPrimitives.ReadUInt16LittleEndian(script.AsSpan(count * 4)) != End)
            count++;
        return count;
    }

    /// <summary>The file with the new script at the end; <paramref name="line"/> is where <see cref="Lines"/> starts and <paramref name="nature"/> the command that changes it.</summary>
    internal static byte[] Add(byte[] script, bool johto, int remember, int rename, int mint, int nature, int line)
    {
        int count = Count(script), table = count * 4;
        byte[] body = Body(johto, remember, rename, mint, nature, line);
        // Commands and movements are read from even positions or byte by byte; the new part starts at a multiple of four.
        byte[] result = new byte[(script.Length + 4 + 3 & ~3) + body.Length];
        script.AsSpan(0, table).CopyTo(result);
        script.AsSpan(table).CopyTo(result.AsSpan(table + 4));
        for (int i = 0; i < count; i++)
            BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(i * 4), BinaryPrimitives.ReadInt32LittleEndian(script.AsSpan(i * 4)) + 4);
        int start = result.Length - body.Length;
        BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(table), start - table - 4);
        body.CopyTo(result, start);
        return result;
    }

    private static byte[] Body(bool johto, int remember, int rename, int mint, int nature, int line)
    {
        var code = new List<byte>();
        var labels = new Dictionary<string, int>();
        var jumps = new List<(int At, string Label)>();
        void Put(params int[] words)
        {
            foreach (int word in words)
            {
                code.Add((byte)word);
                code.Add((byte)(word >> 8));
            }
        }
        // Sinnoh and Johto number their commands differently.
        void Do(int sinnoh, int inJohto, params int[] values) => Put([johto ? inJohto : sinnoh, .. values]);
        void Jump(int variable, int value, bool equal, string label)
        {
            Put(0x11, variable, value, 0x1C);
            code.Add((byte)(equal ? 1 : 5));
            jumps.Add((code.Count, label));
            code.AddRange(new byte[4]);
        }
        void Fade(int into)
        {
            Do(0xBC, 0xAE, 6, 1, into, 0);
            Do(0xBD, 0xAF);
        }
        void Say(string label, int message)
        {
            labels[label] = code.Count;
            Do(0x2C, 0x2D);
            code.Add(checked((byte)(line + message)));
            Do(0x31, 0x32);
            Do(0x34, 0x35);
            Put(0x61, 2);
        }

        Put(0x60);
        // The Pokémon of the team; 255 is «none».
        Fade(0);
        Do(0x191, 0x15D);
        Do(0x193, 0x15F, Slot);
        Do(0xA1, 0x96);
        Fade(1);
        Jump(Slot, 0xFF, true, "end");
        Do(0x198, 0x162, Slot, Result);
        Jump(Result, 0, true, "egg");
        Jump(UsedItem, rename, true, "name");
        Jump(UsedItem, mint, true, "mint");
        Do(0x21F, 0x1D2, Result, Slot);
        Jump(Result, 0, true, "none");
        Fade(0);
        Do(0x221, 0x1D3, Slot);
        Do(0x223, 0x1D5, Result);
        Do(0xA1, 0x96);
        Fade(1);
        labels["end"] = code.Count;
        Put(0x61, 2);
        labels["name"] = code.Count;
        Do(0x28, 0x29, Result, 0);
        Fade(0);
        Do(0xBB, 0xAD, Slot, Result);
        Fade(1);
        Put(0x61, 2);
        labels["mint"] = code.Count;
        Do(0x2C, 0x2D);
        code.Add(checked((byte)(line + Which)));
        // A list at the left; B leaves without choosing. The mint is only spent when something changes.
        Do(0x45, 0x45, 0x0101, 0x0100, Result);
        for (int i = 0; i < Names.Length; i++)
            Do(0x46, 0x46, line + FirstNature + i, 0xFF, i);
        Do(0x47, 0x47);
        Jump(Result, 0xFFFE, true, "leave");
        Put(nature, Mark, Slot, Result, Result);
        Jump(Result, 0, true, "same");
        Do(0x7C, 0x7E, mint, 1, Taken);
        Say("changed", Changed);
        Say("same", Same);
        labels["leave"] = code.Count;
        Do(0x34, 0x35);
        Put(0x61, 2);
        Say("none", NoMoves);
        Say("egg", Egg);
        byte[] made = [.. code];
        foreach (var (at, label) in jumps)
            BinaryPrimitives.WriteInt32LittleEndian(made.AsSpan(at), labels[label] - at - 4);
        return made;
    }
}
