#nullable enable
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core;

/// <summary>
/// What the randomizers know about the species after 807 (National Dex numbers), for the projects whose tables hold them
/// (<see cref="GameLimits.Expanded"/>). The original games keep the lists of <see cref="Legal"/> untouched.
/// </summary>
public static class ExpandedSpecies
{
    public const int Gen8Start = 808, Gen8End = 905, Gen9End = 1025;

    /// <summary>Legendary species of generations 8 and 9. The Paradox Pokémon count as legendary, like the Ultra Beasts in generation 7.</summary>
    public static readonly int[] Legendary89 =
    [
        888, 889, 890, 891, 892, 894, 895, 896, 897, 898, 905,
        984, 985, 986, 987, 988, 989, 990, 991, 992, 993, 994, 995, 1005, 1006, 1009, 1010, 1020, 1021, 1022, 1023, // Paradox
        1001, 1002, 1003, 1004, 1007, 1008, 1014, 1015, 1016, 1017, 1024,
    ];
    public static readonly int[] Mythical89 = [808, 809, 893, 1025];

    /// <summary>Species after 807 that still evolve.</summary>
    private static readonly HashSet<int> Evolving89 =
    [
        808, 810, 811, 813, 814, 816, 817, 819, 821, 822, 824, 825, 827, 829, 831, 833, 835, 837, 838, 840, 843, 846, 848, 850, 852, 854,
        856, 857, 859, 860, 868, 872, 878, 884, 885, 886, 891,
        906, 907, 909, 910, 912, 913, 915, 917, 919, 921, 922, 924, 926, 928, 929, 932, 933, 935, 938, 940, 942, 944, 946, 948, 951, 953, 955,
        957, 958, 960, 963, 965, 969, 971, 974, 996, 997, 999, 1011, 1012,
    ];
    /// <summary>Final evolutions of the original games that evolve again in generations 8 and 9.</summary>
    private static readonly HashSet<int> EvolvingAgain = [57, 203, 206, 217, 234, 625];
    private static readonly HashSet<int> Special89 = [.. Legendary89, .. Mythical89];
    private static readonly int[] Final89 = [.. Enumerable.Range(Gen8Start, Gen9End - Gen8Start + 1).Where(s => !Evolving89.Contains(s) && !Special89.Contains(s))];
    private static readonly int[] Starters89 = [810, 813, 816, 906, 909, 912];

    /// <summary>Forms that only exist during a battle, or that a held item or a fusion keeps, besides those of the Mega Evolution table.</summary>
    private static readonly Dictionary<int, int[]> BattleForms = new()
    {
        [351] = [1, 2, 3], [421] = [1], [555] = [1, 3], [646] = [1, 2], [648] = [1], [658] = [1, 2], [681] = [1], [483] = [1], [484] = [1], [487] = [1],
        [716] = [1], [718] = [4], [746] = [1], [778] = [1, 3], [800] = [1, 2, 3],
        [845] = [1, 2], [875] = [1], [877] = [1], [888] = [1], [889] = [1], [890] = [1], [898] = [1, 2], [964] = [1], [1017] = [1, 2, 3], [1024] = [1, 2],
    };

    /// <summary>
    /// Abilities that only work on their own species: Zen Mode, Stance Change, Shields Down, Schooling, Battle Bond, Power Construct, Gulp Missile, Ice Face, Hunger Switch, Zero to Hero, Commander and Tera Shift. On another one
    /// they do nothing, and Ice Face is worse: the mod changes its holder to form 1 without looking at the species, which most do not have.
    /// Multitype, RKS System and Disguise stay: patches of this program make them work on any species.
    /// </summary>
    public static readonly int[] BoundAbilities = [161, 176, 197, 208, 210, 211, 241, 248, 258, 278, 279, 307];

    public static int[] Legendaries(GameConfig config) => !config.USUM ? Legal.Legendary_SM
        : config.Limits.Expanded ? Within(config, [.. Legal.Legendary_USUM, .. Legendary89]) : Legal.Legendary_USUM;
    public static int[] Mythicals(GameConfig config) => config.Limits.Expanded ? Within(config, [.. Legal.Mythical_USUM, .. Mythical89]) : Legal.Mythical_USUM;
    public static int[] FinalEvolutions(GameConfig config) => config.Limits.Expanded
        ? Within(config, [.. Legal.FinalEvolutions_7.Where(s => !EvolvingAgain.Contains(s)), .. Final89]) : Legal.FinalEvolutions_7;
    public static int[] BasicStarters(GameConfig config) => config.Limits.Expanded ? Within(config, [.. Legal.BasicStarters_7, .. Starters89]) : Legal.BasicStarters_7;
    private static int[] Within(GameConfig config, int[] species) => [.. species.Where(s => s <= config.Limits.Species)];

    /// <summary>Adds the species of generation 8 or 9 that the project has.</summary>
    internal static void Add(List<int> list, int generation, int max, bool legendary, bool mythical)
    {
        var (start, end) = generation == 8 ? (Gen8Start, Gen8End) : (Gen8End + 1, Gen9End);
        for (int species = start; species <= end && species <= max; species++)
        {
            if (Legendary89.Contains(species) ? legendary : Mythical89.Contains(species) ? mythical : true)
                list.Add(species);
        }
    }

    /// <summary>
    /// The forms a randomizer may give to <paramref name="species"/> in an enlarged project: those that stay after a battle, or all of
    /// them with <paramref name="battle"/>. Regional and cosmetic forms are always part of the pool.
    /// </summary>
    public static int[] Forms(GameConfig config, int species, bool battle)
    {
        int count = config.Personal.Table[species].FormeCount;
        if (count <= 1)
            return [0];
        if (species is 664 or 665 or 666)
            return [30]; // Vivillon: chosen by the save file
        if (species == 774)
            return [.. Enumerable.Range(0, System.Math.Min(7, count))]; // Minior: meteor forms
        if (battle)
            return [.. Enumerable.Range(0, count)];
        int[] fixedForms = BattleForms.GetValueOrDefault(species, []);
        return [.. Enumerable.Range(0, count).Where(f => f == 0 || !fixedForms.Contains(f) && !config.Limits.MegaForms.Contains((species, f)))];
    }

    /// <summary>Same question as <see cref="Legal.IsMegaForm"/>, answered with the Mega Evolution table of an enlarged project.</summary>
    public static bool IsMegaForm(GameConfig config, int species, int form) => config.Limits.Expanded
        ? config.Limits.MegaForms.Contains((species, form)) || species == 800 && form == 3
        : Legal.IsMegaForm(species, form);
}
