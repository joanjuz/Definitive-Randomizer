#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using pk3DS.Core.Randomizers;

namespace pk3DS.Core.NDS;

/// <summary>
/// The move reminder of the DS games reads the level of the rows that are only for it (<see cref="ReminderLevels"/>). The change takes the place of
/// instructions of the same length: in the ARM9 in Gen4, and in an overlay in Gen5, whose ARM9 is signed.
/// </summary>
internal static class NdsReminderLevels
{
    // movs r1, #0xfe; lsls r1, r1, #8; ands r1, r5; asrs r3, r1, #9; ldr r1, [sp, #4]; cmp r3, r1; bgt next; lsrs r1, r6, #7; ands r1, r5; strh r1, [r7, r0]; ldrh r3, [r7, r0]
    private static readonly byte[] Gen4Before = Convert.FromHexString("FE21090229404B1201998B4224DCF109294039523B5A");
    // lsrs r3, r5, #9; cmp r3, #100; ble +2; subs r3, #100; lsls r3, r3, #2; ldr r1, [sp, #4]; cmp r3, r1; bgt next; lsls r3, r5, #23; lsrs r3, r3, #23; strh r3, [r7, r0]
    private static readonly byte[] Gen4After = Convert.FromHexString("6B0A642B01DD643B9B0001998B4223DCEB05DB0D3B52");
    // ldrh r1, [r4]; lsls r2, r0, #0x18..: the level is copied to a field nobody reads; the copies leave room to take the mark out.
    private static readonly byte[] Gen5Before = Convert.FromHexString("2188029A218360886083904236DCA180"), Gen5After = Convert.FromHexString("2188029A60880006000E904236DCA180");

    private const string Unknown = "El recordador de movimientos de esta ROM no es el original del juego: no puede respetar el nivel de la preevolución. Desmarca esa casilla para añadirlos al nivel 1.";

    private static int Find(byte[] data, byte[] pattern)
    {
        int at = data.AsSpan().IndexOf(pattern);
        return at >= 0 && data.AsSpan(at + 2).IndexOf(pattern) < 0 ? at : -1;
    }

    /// <summary>The program with the change, or null when it already has it.</summary>
    internal static byte[]? Apply(byte[] program, bool gen4)
    {
        byte[] before = gen4 ? Gen4Before : Gen5Before, after = gen4 ? Gen4After : Gen5After;
        if (Find(program, after) >= 0)
            return null;
        int at = Find(program, before);
        if (at < 0)
            throw new InvalidDataException(Unknown);
        byte[] result = (byte[])program.Clone();
        after.CopyTo(result, at);
        return result;
    }

    /// <summary>Whether the reminder of the game can read these rows; otherwise they go plain, at level 1.</summary>
    internal static bool Supports(Gen4Data data) => Supports(data.Arm9, true);
    internal static bool Supports(Gen5Data data) => Supports(() => data.ReadOverlay(data.Profile.TeamOverlay), false);
    private static bool Supports(Func<byte[]> program, bool gen4)
    {
        try { Apply(program(), gen4); return true; }
        catch (InvalidDataException) { return false; }
    }

    /// <summary>The change goes with the first list that needs it.</summary>
    internal static Gen5RandomizerResult With(Gen5Data data, Gen5RandomizerResult result, IEnumerable<IReadOnlyList<NdsLearnsetMove>> lists) =>
        Needed(lists) && Apply(data.ReadOverlay(data.Profile.TeamOverlay), false) is { } overlay ? result with { Overlays = new Dictionary<int, byte[]>(result.Overlays) { [data.Profile.TeamOverlay] = overlay },
            RecompressOverlays = new HashSet<int>(result.RecompressOverlays) { data.Profile.TeamOverlay } } : result;
    internal static Gen5RandomizerResult With(Gen4Data data, Gen5RandomizerResult result, IEnumerable<IReadOnlyList<NdsLearnsetMove>> lists) =>
        Needed(lists) && Apply(data.Arm9(), true) is { } arm9 ? result with { Arm9 = arm9 } : result;
    private static bool Needed(IEnumerable<IReadOnlyList<NdsLearnsetMove>> lists) => lists.Any(l => l.Any(m => ReminderLevels.IsMarked(m.Level)));
}
