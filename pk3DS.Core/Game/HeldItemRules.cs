#nullable enable
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core;

/// <summary>
/// Which items do nothing when a trainer's Pokémon holds them, by id: the ids are the same in XY, ORAS, SM and USUM, so the
/// rule does not depend on the language of the game.
/// </summary>
public static class HeldItemRules
{
    // Items that only work on some species.
    private static readonly Dictionary<int, int[]> Species = new()
    {
        [112] = [487], [116] = [649], [117] = [649], [118] = [649], [119] = [649], [135] = [483], [136] = [484],
        [225] = [380, 381], [226] = [366], [227] = [366], [236] = [25], [256] = [113], [257] = [132], [258] = [104, 105],
        [259] = [83, 865], [274] = [132], [534] = [383], [535] = [382],
    };

    /// <summary>
    /// Balls, medicine, vitamins, X items, flutes, shards, repels, evolution items, fossils, treasures, mail, berries only good
    /// for Poké Blocks, scarves, wings, nectars, and the ones that harm their holder or act outside of battle.
    /// Eviolite, gems, plates, memories and the like stay.
    /// </summary>
    public static bool IsUseless(int item) => item is
        (>= 1 and <= 42) or (>= 44 and <= 111) or 134 or (>= 137 and <= 148) or (>= 164 and <= 183)
        or 215 or 216 or 218 or 223 or 224 or 228 or 229 or 231 or 235 or 252 or (>= 260 and <= 264) or 278 or 279
        or (>= 288 and <= 294) or 316 or 319 or 320 or (>= 321 and <= 325) or (>= 492 and <= 504) or 537 or 543
        or (>= 565 and <= 573) or 576 or 577 or (>= 580 and <= 591) or 645 or 647 or (>= 652 and <= 655)
        or (>= 699 and <= 714) or 795 or 796 or 844 or 849 or 851 or 852 or (>= 853 and <= 856);

    /// <summary>The pool without the items that this species cannot use: Mega Stones and signature items of others.</summary>
    public static int[] ForSpecies(int[] pool, int species, IReadOnlyDictionary<int, int[]> megaStones)
    {
        var stones = megaStones.Values.SelectMany(s => s).ToHashSet();
        bool Fits(int item) => stones.Contains(item) ? megaStones.TryGetValue(species, out var own) && own.Contains(item)
            : item is >= 904 and <= 920 ? species == 773
            : !Species.TryGetValue(item, out var users) || users.Contains(species);
        int[] result = pool.Where(Fits).ToArray();
        return result.Length > 0 ? result : pool;
    }
}
