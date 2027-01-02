#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.Modding.Research;

/// <summary>
/// Nicknames and the move reminder from the nurse of any Pokémon Center. When a conversation starts, the engine receives the number of its script;
/// with R held the nurse's becomes the Name Rater's, and with L held the reminder's. Both are common scripts of the game, with their own texts,
/// menus and conditions, that run from any zone. The buttons are read where the system leaves them: the shared memory of the input service.
/// </summary>
public static class NurseHelp3ds
{
    /// <param name="Hooks">The instruction that keeps the script number, one place per version.</param>
    /// <param name="Room">A place that nothing uses, and what it holds in the original game.</param>
    /// <param name="Pad">Where the pointer to the shared memory of the buttons is.</param>
    private sealed record Game(int[] Hooks, uint Keep, uint Compare, uint Load, int Room, uint[] RoomBefore, uint Pad, uint Nurse, uint Name, uint Moves);
    private const int Words = 16;
    private static readonly uint[] Empty = new uint[Words];
    // X/Y have no free padding: a function that nothing calls, imports or points to.
    private static readonly uint[] UnusedXy =
    [
        0xE590C044, 0xE35C0000, 0x012FFF1E, 0xE92D40F0, 0xE3520000, 0xE24DD00C, 0xE59C4010, 0xE3A0C000,
        0xE3E07000, 0xE1A05000, 0xE7942103, 0xE1A06001, 0xE28D3004, 0xE5924008, 0xE1A0200D, 0xE58D7000
    ];
    private const uint Keep8 = 0xE1A08001, Keep11 = 0xE1A0B001;
    private static readonly Dictionary<string, Game> Games = new(StringComparer.Ordinal)
    {
        ["XY"] = new([0x2DCF00], Keep8, 0xE1580001, 0x159F8000, 0x276D88, UnusedXy, 0x63E4C4, 2100, 2225, 2261),
        ["ORAS"] = new([0x2FE500, 0x2FE4F8], Keep8, 0xE1580001, 0x159F8000, OrasCodePadding.NurseStart, Empty, 0x68A464, 2100, 2225, 2261),
        ["SM"] = new([0x28C138], Keep11, 0xE15B0001, 0x159FB000, 0x495E40, Empty, 0x6878C4, 5030, 5505, 5500),
        ["USUM"] = new([0x29A054], Keep11, 0xE15B0001, 0x159FB000, 0x4B9E00, Empty, 0x6B92A4, 5030, 5505, 5500),
    };
    // What surrounds the hook: the start of the function that begins a conversation.
    private static readonly uint[] Before6 = [0xE92D47F0, 0xE1A07000], After6 = [0xE5900034, 0xE1A09002, 0xE1A0A003, 0xE3500000],
        Before7 = [0xE92D4FF0, 0xE24DD00C, 0xE1A05003, 0xE1A0A002], After7 = [0xE28D1030, 0xE89103C0, 0xE5901034];

    /// <summary>The room it uses, for the patches that look for free space.</summary>
    internal static (int Start, int Size) Room(string family) => (Games[family].Room, Words * 4);

    /// <summary>True on, false off, null when another change is there or it is another revision.</summary>
    public static bool? Read(string family, byte[] code)
    {
        if (!Games.TryGetValue(family, out var game) || Hook(family, game, code) is not { } hook || Take(code, game.Room, Words) is not { } room) return null;
        uint now = Take(code, hook, 1)![0];
        if (now == game.Keep && room.SequenceEqual(game.RoomBefore)) return false;
        return now == Branch(hook, game.Room) && room.SequenceEqual(Routine(game, hook)) ? true : null;
    }

    /// <summary>Writes it on or off in this array; the caller has checked <see cref="Read"/>.</summary>
    internal static void Write(string family, byte[] code, bool on)
    {
        var game = Games[family]; int hook = Hook(family, game, code)!.Value;
        Put(code, game.Room, on ? Routine(game, hook) : game.RoomBefore);
        Put(code, hook, on ? Branch(hook, game.Room) : game.Keep);
    }

    private static int? Hook(string family, Game game, byte[] code)
    {
        var (before, after) = family is "XY" or "ORAS" ? (Before6, After6) : (Before7, After7);
        // The first instruction of the function may be the hook of the relearner of the cafés.
        int[] found = [.. game.Hooks.Where(h => Take(code, h - (before.Length - 1) * 4, before.Length - 1) is { } b && b.SequenceEqual(before.Skip(1))
            && Take(code, h + 4, after.Length) is { } a && a.SequenceEqual(after))];
        return found.Length == 1 ? found[0] : null;
    }

    private static uint[] Routine(Game game, int hook) =>
    [
        game.Keep, 0xE59F1024, game.Compare, 0x1A000006,          // the instruction of the hook; another script: nothing to do
        0xE59F101C, 0xE5911000, 0xE591101C,                       // the buttons held now
        0xE3110C01, game.Load | 0x10, 0xE3110C02, game.Load | 0xC, // R, the Name Rater; L, the reminder
        Branch(game.Room + 44, hook + 4), game.Nurse, game.Pad, game.Name, game.Moves
    ];
    private static uint Branch(int from, int to) => 0xEA000000 | (uint)((to - from - 8) >> 2) & 0xFFFFFF;
    private static uint[]? Take(byte[] data, int offset, int count) => offset < 0 || offset + count * 4 > data.Length ? null
        : [.. Enumerable.Range(0, count).Select(i => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset + i * 4)))];
    private static void Put(byte[] data, int offset, params uint[] words) { for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset + i * 4), words[i]); }
}
