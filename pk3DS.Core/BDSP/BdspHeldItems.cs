#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.BDSP;

/// <summary>
/// Held items that come back after a battle. The game already gives them back at the end of a battle against a trainer, except those that are used up
/// (berries, Focus Sash…), and never after a wild one. With this change a trainer battle leaves every Pokémon with what it held before; a wild battle
/// only does it with those that end without an item, so that what is stolen from or swapped with a wild Pokémon stays. The Battle Tower and battles with
/// other people do not come through here. Only the routine of the game is changed; every place was measured in each game.
/// </summary>
internal static class BdspHeldItems
{
    // Where the end of the battle decides whether to give the items back, and the routine that does it.
    private static readonly Dictionary<string, (int Call, int Routine)> Places = new() { ["BD"] = (0x187F360, 0x187F8C0), ["SP"] = (0x1CCE2C0, 0x1CCE820) };
    private static readonly (bool Routine, int At, uint Original, uint New)[] Words =
    [
        (false, 0x04, 0x7100091F, 0xB94012A9), // ldr w9, [setup, competitor]
        (false, 0x08, 0x54000080, 0x7100091F), // cmp w8, #2 (raid)
        (false, 0x0C, 0xB94012A8, 0x7A401920), // ccmp w9, #0, #0, ne
        (false, 0x10, 0x7100051F, 0x1A9F17E2), // cset w2, eq: a wild battle
        (false, 0x14, 0x54000081, 0xD503201F), // nop: always goes on
        (true, 0x28, 0x370000E8, 0x14000007),  // b: the item table is no longer read
        (true, 0x58, 0x52800276, 0x2A0203F6),  // mov w22, w2
        (true, 0xB4, 0xF9400340, 0x34FFFD76),  // cbz w22: a trainer, give it back
        (true, 0xB8, 0x3944BC08, 0x1400000A),  // b: wild, look at what it holds now
        (true, 0xF0, 0x6B38211F, 0x35FFFC08),  // cbnz w8: it holds something, next
        (true, 0xF4, 0x54FFFBE0, 0x17FFFFDB),  // b: nothing, give it back
    ];
    private static int At(BdspGame game, (bool Routine, int At, uint, uint) w) => (w.Routine ? Places[game.Key].Routine : Places[game.Key].Call) + w.At;

    internal static IEnumerable<(int Place, uint Word)> Changes(BdspGame game) => Words.Select(w => (At(game, w), w.New));

    /// <summary>Takes this change out of a patch; false when only a part of it is there or it is another one.</summary>
    internal static bool Take(BdspGame game, Dictionary<int, uint> words, out bool found)
    {
        found = false;
        if (!Words.Any(w => words.ContainsKey(At(game, w))))
            return true;
        if (!Changes(game).All(c => words.TryGetValue(c.Place, out uint word) && word == c.Word))
            return false;
        foreach (var (place, _) in Changes(game))
            words.Remove(place);
        return found = true;
    }

    internal static bool Matches(BdspGame game, Func<int, uint> word) => Words.All(w => word(At(game, w)) == w.Original);
}
