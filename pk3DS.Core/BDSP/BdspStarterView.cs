#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.BDSP;

/// <summary>
/// The picture of each case when the player chooses the starter: a 3D model made by the program of the game, with the species written in its
/// instructions, and its cry. The choice itself is kept as a place (first, second or third), so nothing else depends on these numbers.
/// The camera does not move and the models have their real size, so each one is also resized with the scale the game uses for its own menus.
/// Everything fits where the original instructions were. Every place was measured in each game.
/// </summary>
internal static class BdspStarterView
{
    /// <summary>Off: with some starters (Aron, Cleffa, Chimchar) the game stops when the briefcase shows them, and the cause is not known yet.
    /// The changes are still recognised, so that a mod made with them can be opened; written again, it no longer has them.</summary>
    internal const bool Written = false;
    internal static readonly int[] Original = [387, 390, 393];
    /// <summary>Menu scale of the original three, on average: with it a model is shown as big as they are.</summary>
    private const float MenuScale = 2.1f;

    /// <param name="Models">The number of each species, in the instructions that load the three models.</param>
    /// <param name="Cries">Six instructions that fill the list of cries from a constant.</param>
    /// <param name="Show">Start of the method that shows a model.</param>
    /// <param name="Viewer">The method it calls.</param>
    /// <param name="Resize">The method of the viewer that changes the size of its model.</param>
    private sealed record Places(int[] Models, int Cries, int Show, int Viewer, int Resize);
    private static readonly Dictionary<string, Places> All = new()
    {
        ["BD"] = new([0x1AD0BF8, 0x1AD0C28, 0x1AD0C5C], 0x1AD04D4, 0x1AD0210, 0x1997B10, 0x1998460),
        ["SP"] = new([0x1F39578, 0x1F395A8, 0x1F395DC], 0x1F38E54, 0x1F38B90, 0x1DE6A70, 0x1DE73C0),
    };
    private const int Block = 0xC4, BlockWords = 27, Table = 0x154;
    private const uint Nop = 0xD503201F;

    private static uint Move(int register, int value) => 0x52800000 | (uint)value << 5 | (uint)register;
    private static uint MoveHigh(int register, int value) => 0x52A00000 | (uint)value << 5 | (uint)register;
    private static uint Call(int from, int to) => 0x94000000 | (uint)(to - from >> 2) & 0x3FFFFFF;

    /// <summary>How much a model is resized; the original three stay as they are.</summary>
    internal static float Scale(int species, float menu) => Original.Contains(species) || !(menu > 0) ? 1 : menu / MenuScale;

    internal static IEnumerable<(int Place, uint Word)> Changes(BdspGame game, IReadOnlyList<int> species, IReadOnlyList<float> scales)
    {
        if (species.Count != 3 || scales.Count != 3 || species.Any(s => s is < 1 or > BdspData.LastSpecies) || scales.Any(s => !(s is > 0 and < 100)))
            throw new ArgumentException("Se necesitan tres iniciales con su escala.");
        var p = All[game.Key];
        for (int i = 0; i < 3; i++)
            yield return (p.Models[i], Move(8, species[i]));
        // The list of cries: its three numbers, written one by one.
        uint[] cries = [Move(8, species[0]), Move(9, species[1]), 0x29042408 /* stp w8, w9, [x0, #0x20] */, Move(8, species[2]), 0xB9002808 /* str w8, [x0, #0x28] */, 0xAA0003F3 /* mov x19, x0 */];
        for (int i = 0; i < cries.Length; i++)
            yield return (p.Cries + i * 4, cries[i]);
        // The end of the method built two positions with calls; written directly there is room to resize the model afterwards.
        int at = p.Show + Block;
        List<uint> code =
        [
            0xF9406E75, // ldr x21, [x19, #0xd8]   the viewer
            0x1E2703E2, // fmov s2, wzr            from (0, 70)
            MoveHigh(8, 0x428C),
            0x1E270103, // fmov s3, w8
            Move(8, 0x8000),
            0x72A88188, // movk w8, #0x440c, lsl #16
            0x1E270104, // fmov s4, w8             to 562 × 562
            0x1E204085, // fmov s5, s4
            0x1E204100, // fmov s0, s8             the place of the case
            0x1E204121, // fmov s1, s9
            0xAA1503E0, // mov x0, x21
            0xAA1403E1, // mov x1, x20             the model
            0xF9407262, // ldr x2, [x19, #0xe0]    the camera
            0x2A1F03E3, // mov w3, wzr
            0xAA1F03E4, // mov x4, xzr
        ];
        code.Add(Call(at + code.Count * 4, p.Viewer));
        int offset = p.Show + Table - (at + code.Count * 4);
        code.Add(0x10000008 | (uint)(offset >> 2) << 5); // adr x8, table
        code.AddRange([
            0xBC767900, // ldr s0, [x8, x22, lsl #2]   x22 is the case
            0x1E204001, // fmov s1, s0
            0x1E204002, // fmov s2, s0
            0xAA1503E0, // mov x0, x21
            0xAA1F03E1, // mov x1, xzr
        ]);
        code.Add(Call(at + code.Count * 4, p.Resize));
        while (code.Count < BlockWords)
            code.Add(Nop);
        for (int i = 0; i < code.Count; i++)
            yield return (at + i * 4, code[i]);
        for (int i = 0; i < 3; i++)
            yield return (p.Show + Table + i * 4, BitConverter.SingleToUInt32Bits(scales[i]));
    }

    /// <summary>Takes the changes of this class out of a patch; false when they are there but are not the ones it makes.</summary>
    internal static bool Take(BdspGame game, Dictionary<int, uint> words)
    {
        var p = All[game.Key];
        if (!p.Models.All(words.ContainsKey))
            return true;
        int[] species = [.. p.Models.Select(m => (int)(words[m] >> 5 & 0xFFFF))];
        float[] scales = [.. Enumerable.Range(0, 3).Select(i => BitConverter.UInt32BitsToSingle(words.GetValueOrDefault(p.Show + Table + i * 4)))];
        if (species.Any(s => s is < 1 or > BdspData.LastSpecies) || scales.Any(s => !(s is > 0 and < 100)))
            return false;
        var own = Changes(game, species, scales).ToArray();
        if (!own.All(c => words.TryGetValue(c.Place, out uint w) && w == c.Word))
            return false;
        foreach (var (place, _) in own)
            words.Remove(place);
        return true;
    }

    /// <summary>Whether the program has in every place what the patch replaces.</summary>
    internal static bool Matches(BdspGame game, Func<int, uint> word)
    {
        var p = All[game.Key];
        int at = p.Show + Block;
        return p.Models.Select((m, i) => word(m) == Move(8, Original[i])).All(x => x)
            && word(p.Cries - 4) >> 26 == 0x25 && word(p.Cries + 12) == 0xAA1F03E2 && word(p.Cries + 16) == 0xAA0003F3 && word(p.Cries + 20) >> 26 == 0x25
            && word(at) == MoveHigh(8, 0x428C) && word(at + 8) == 0xF9406E75 && word(at + 0x20) == Move(8, 0x8000) && word(at + 0x24) == 0x72A88188 && word(at + 0x2C) == 0xF9407273
            && word(at + (BlockWords - 1) * 4) == Call(at + (BlockWords - 1) * 4, p.Viewer)
            && Enumerable.Range(0, 3).All(i => word(p.Show + Table + i * 4) == Nop);
    }
}
