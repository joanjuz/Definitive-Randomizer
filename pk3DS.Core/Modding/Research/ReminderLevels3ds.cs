#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.Modding.Research;

/// <summary>
/// The move reminder of the 3DS games reads the level of the rows that are only for it (<see cref="Randomizers.ReminderLevels"/>). Found by its
/// instructions in code.bin, so it is the same in the two versions of each pair. In X/Y and OR/AS the reminder already compares levels and one
/// instruction leaves the mark out. In Sun/Moon and Ultra Sun/Ultra Moon it lists everything: the level of a marked row is compared with the one of
/// the Pokémon in two blocks of the function that do nothing (a call to an empty function that was left out), and a later row is skipped as the
/// game skips the ones of an evolution. It goes together with the reminder of the cafés, which has its own hooks.
/// </summary>
public static class ReminderLevels3ds
{
    private const uint Nop = 0xE320F000, Any = 0, Call = 1;
    private static readonly uint[] Six = [Any, 0xE1A00007, Call, 0xE1560000, 0x93A06000];
    private const uint SixBefore = 0xE1A06000, SixAfter = 0xE20060FF;

    private static readonly uint[] Seven = [0xE3A06000, 0xE5950208, 0xE3A04000, 0xE5D00008, 0xE3500000, Nop, 0xDA00004B, 0xE5950208, 0xE6FF1074, 0xE3560002, 0x0A000004, Call,
        0xE1500006, Nop, 0x1A00003D, 0xEA000004, Nop, Call];
    private const int Keep = -0xE8, First = -0x2C, Second = 0x114, Level = 0x44, OtherLevel = 0x2C;
    /// <summary>The two blocks that do nothing.</summary>
    private static readonly uint[] Idle = [0xE5950004, 0xE35000FF, 0x3A000004, 0xE3A03000, 0xE1A02003, 0xE1A01003, 0xE1A00003, 0xE1A00000];
    /// <summary>The level of a Pokémon.</summary>
    private static readonly uint[] PokemonLevel = [0xE92D4070, 0xE1A04000, 0xE590000C, Call, 0xE3500000, 0xE594000C, 0x0A000001, 0xE8BD4070, Any, Nop, Call, 0xE1A06000];

    private static uint Word(byte[] code, int at) => BinaryPrimitives.ReadUInt32LittleEndian(code.AsSpan(at));
    private static uint Branch(int from, int to, bool link) => (link ? 0xEB000000u : 0xEA000000u) | (uint)(to - from - 8 >> 2) & 0xFFFFFF;
    private static int Target(byte[] code, int at) => at + 8 + ((int)(Word(code, at) << 8) >> 6);

    private static int Find(byte[] code, uint[] pattern)
    {
        int found = -1;
        for (int at = 0; at + pattern.Length * 4 <= code.Length; at += 4)
        {
            int i = 0;
            while (i < pattern.Length && (pattern[i] == Any || (pattern[i] == Call ? Word(code, at + i * 4) >> 24 == 0xEB : Word(code, at + i * 4) == pattern[i])))
                i++;
            if (i < pattern.Length)
                continue;
            if (found >= 0)
                return -1;
            found = at;
        }
        return found;
    }

    private static (int At, uint[] Before, uint[] After)[]? Sites(byte[] code)
    {
        if (Find(code, Six) is >= 0 and var six)
            return [(six, [SixBefore], [SixAfter])];
        int at = Find(code, Seven), level = Find(code, PokemonLevel);
        if (at < 0 || level < 0)
            return null;
        int getter = Target(code, at + OtherLevel), first = at + First, second = at + Second;
        return
        [
            (at + Keep, [Nop], [0xE58D6008]),                       // str r6, [sp, #8]: the Pokémon
            (first, Idle,
            [
                Branch(first, first + 0x20, false),                 // goes on after the block
                0xE92D4010, Branch(first + 8, getter, true),        // push {r4, lr}; the stored level
                0xE2504C01, 0xD8BD8010,                             // subs r4, r0, #0x100; pople: not a marked row
                0xE59D0010, Branch(first + 0x18, second + 4, false), Idle[7],
            ]),
            (second, Idle,
            [
                Branch(second, second + 0x20, false),
                Branch(second + 4, level, true),                    // the level of the Pokémon
                0xE1500004, 0xB3A00000, 0xA1A00004, 0xE8BD8010,     // too low: 0, which the list leaves out; otherwise the real level
                Idle[6], Idle[7],
            ]),
            (at + Level, [Branch(at + Level, getter, true)], [Branch(at + Level, first + 4, true)]),
        ];
    }

    private static bool Holds(byte[] code, int at, uint[] words) => at >= 0 && at + words.Length * 4 <= code.Length && !words.Where((w, i) => Word(code, at + i * 4) != w).Any();

    /// <summary>Whether the reminder reads these rows; null when its code is neither the one of the game nor this one.</summary>
    public static bool? Read(byte[] code) => Sites(code) is not { } sites ? null : sites.All(s => Holds(code, s.At, s.After)) ? true : sites.All(s => Holds(code, s.At, s.Before)) ? false : null;

    public static byte[] Apply(byte[] code)
    {
        bool done = Read(code) ?? throw new InvalidDataException("El recordador de movimientos de este juego no es el original (otra revisión, o lo cambió otra herramienta): no puede respetar el nivel de la preevolución. Desmarca esa casilla para añadirlos al nivel 1.");
        if (done)
            return code;
        byte[] result = Write(code, Sites(code)!.Select(s => (s.At, s.After)));
        return Read(result) == true ? result : throw new InvalidDataException("La relectura del recordador no coincide.");
    }

    /// <summary>The same file with the reminder of the game, for the patches that know the original by its hash.</summary>
    public static byte[] Original(byte[] code) => Read(code) == true ? Write(code, Sites(code)!.Select(s => (s.At, s.Before))) : code;

    private static byte[] Write(byte[] code, IEnumerable<(int At, uint[] Words)> sites)
    {
        byte[] result = (byte[])code.Clone();
        foreach (var (at, words) in sites)
            for (int i = 0; i < words.Length; i++)
                BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(at + i * 4), words[i]);
        return result;
    }
}
