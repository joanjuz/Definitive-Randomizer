#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NDS;

/// <summary>
/// The nurse of the Pokémon Center heals the team as soon as the player says yes and says goodbye: the walk to the machine, the bows and the messages
/// in between are jumped over in the script all the Centers share. Waking up there after losing has a script of its own and is not touched.
/// </summary>
internal static class NdsQuickCenter
{
    // What the script does from «yes» to the end of the healing; the bytes with ? change with the game. Then where to go on from there.
    private sealed record Step(string Pattern, int From, int To, string Next, string Before = "");

    private static readonly Step[] Sinnoh =
    [
        new("CB000001CC005E00FF00????????5F00BE020C80", 0, 52, "2000", "4E0149000006"),
        new("2C00025E00FF00????????5F00CB000100CC005E000780????????5F002C0003", 0, 29, "2C0003"),
        new("2C00085E00FF00????????5F00CB000100CC005E000780????????5F002C0009", 0, 29, "2C0009"),
        new("1E00????5E00FF00????????5F00CB000100CC002C00", 4, 20, "2C00"),
    ];
    private static readonly Step[] Johto =
    [
        new("BB000C8011000C8003001C00050A000000BC0000081600040000" + "00BC000001BD005E00FF00????????5F0057024E020C80", 0, 81, "2000", "110208801A0149000006"),
        new("2D00025E00FF00????????5F00BB000C80", 0, 46, "1102"),
        new("2D00085E00FF00????????5F00BB000C80", 0, 46, "1102"),
        new("1E006500????????5E00FF00????????5F00BB000C80", -1, 43, ""),
    ];

    /// <summary>Applies the change to the scripts of the game and returns the file changed; it says so when the script is not the one of the game.</summary>
    internal static int Apply(IReadOnlyList<byte[]> scripts, Gen4Kind kind)
    {
        var steps = kind is Gen4Kind.DiamondPearl or Gen4Kind.Platinum ? Sinnoh : Johto;
        int file = Enumerable.Range(0, scripts.Count).Where(i => Find(scripts[i], steps[0].Pattern).Count == 1 && Find(scripts[i], steps[1].Pattern).Count == 1).ToArray() is [var one] ? one
            : throw new InvalidDataException("El guion del Centro Pokémon ya está cambiado o no es el del juego.");
        byte[] script = scripts[file];
        var places = steps.Select(s => Find(script, s.Pattern) is [var at] ? at : throw Unknown()).ToArray();
        for (int i = 0; i < steps.Length; i++)
        {
            var step = steps[i];
            // -1: from the first movement of the pattern.
            int from = step.From >= 0 ? places[i] + step.From : places[i] + (step.Pattern.IndexOf("5E00FF00", StringComparison.Ordinal) / 2);
            int to = step.From >= 0 ? places[i] + step.To : from + step.To;
            byte[] before = Convert.FromHexString(step.Before), next = Convert.FromHexString(step.Next);
            if (from + before.Length + 6 > to || to + 2 > script.Length || !script.AsSpan(to).StartsWith(next) || (kind == Gen4Kind.HeartGoldSoulSilver && i > 0 && script[to - 2] != 0xBD))
                throw Unknown();
            before.CopyTo(script, from);
            Jump(script, 0x16, from + before.Length, to);
        }
        return file;
    }

    /// <summary>The same in Black/White and their sequels, whose nurse has the same script with other places to walk to.</summary>
    internal static int ApplyGen5(IReadOnlyList<byte[]> scripts)
    {
        // Walk to the counter, «I'll take your Pokémon», the machine, the healing and its counter, close the message and walk back.
        const string yes = "750040006400FF00????????6500750008006400FF00????????65003D000004060000000000" + "0400????????0401????0B0001003E00" + "750040006400FF00????????6500750008000001";
        const string thanks = "1E00100000003D0000040700000000000400????????1E0006000000";
        const int heal = 44, healLength = 8;
        int file = Enumerable.Range(0, scripts.Count).Where(i => Find(scripts[i], yes).Count == 1).ToArray() is [var one] ? one
            : throw new InvalidDataException("El guion del Centro Pokémon ya está cambiado o no es el del juego.");
        byte[] script = scripts[file];
        int at = Find(script, yes)[0], done = at + yes.Length / 2 - 2, message = Find(script, thanks) is [var found] ? found + 6 : throw Unknown();
        byte[] start = [0xA6, 0x00, 0x47, 0x05, .. script.AsSpan(at + heal, healLength)];
        start.CopyTo(script, at);
        Jump(script, 0x1E, at + start.Length, done);
        Jump(script, 0x1E, message, message + 10);
        return file;
    }

    private static void Jump(byte[] script, ushort command, int at, int to)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(script.AsSpan(at), command);
        BinaryPrimitives.WriteInt32LittleEndian(script.AsSpan(at + 2), to - at - 6);
    }

    private static InvalidDataException Unknown() => new("El guion del Centro Pokémon no tiene la forma esperada.");

    internal static List<int> Find(byte[] data, string pattern)
    {
        int length = pattern.Length / 2;
        var bytes = Enumerable.Range(0, length).Select(i => pattern[i * 2] == '?' ? -1 : Convert.ToInt32(pattern.Substring(i * 2, 2), 16)).ToArray();
        var found = new List<int>();
        for (int at = 0; at + length <= data.Length; at++)
        {
            int i = 0;
            while (i < length && (bytes[i] < 0 || data[at + i] == bytes[i]))
                i++;
            if (i == length)
                found.Add(at);
        }
        return found;
    }
}
