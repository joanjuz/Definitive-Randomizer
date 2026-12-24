#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.NDS;

/// <summary>
/// Which species ids a DS game has and what each one is. The original games number them by National Dex; a romhack that adds later
/// generations may keep them under other ids, with unused rows in between.
/// </summary>
public sealed class NdsSpeciesSet
{
    private readonly IReadOnlyList<int>? _dex;
    private readonly int _first;

    private NdsSpeciesSet(int max, int first = 0, IReadOnlyList<int>? dex = null) { Max = max; _first = first; _dex = dex; }

    /// <summary>Highest species id; the rows after it are forms.</summary>
    public int Max { get; }
    /// <summary>Newest generation with species in the game.</summary>
    public int Generations => _dex is null ? NdsDataRandomizer.GenerationOf(Max) : 9;
    /// <summary>National Dex number of a species id, or 0 for an unused one.</summary>
    public int Dex(int id) => id < 1 || id > Max ? 0 : _dex is null || id <= OriginalMax ? id : id < _first ? 0 : _dex[id - _first];
    public bool Exists(int id) => Dex(id) != 0;
    /// <summary>Every species id of the game.</summary>
    public IEnumerable<int> All => Enumerable.Range(1, Max).Where(Exists);

    /// <summary>Legendary species, the mythical ones included; Ultra Beasts and Paradox Pokémon count as legendary, as in the 3DS games.</summary>
    public bool IsLegendary(int id) => Dex(id) is var dex && (dex <= OriginalMax ? NdsDataRandomizer.IsLegendary(dex) : Later.Contains(dex) || LaterMythical.Contains(dex));
    public bool IsMythical(int id) => Dex(id) is var dex && (dex <= OriginalMax ? NdsDataRandomizer.IsMythical(dex) : LaterMythical.Contains(dex));
    public int GenerationOf(int id) => Dex(id) switch { <= OriginalMax and var dex => NdsDataRandomizer.GenerationOf(dex), <= 721 => 6, <= 809 => 7, <= 905 => 8, _ => 9 };

    private const int OriginalMax = 649;
    private static readonly HashSet<int> LaterMythical = [719, 720, 721, 801, 802, 807, .. ExpandedSpecies.Mythical89];
    private static readonly HashSet<int> Later = [716, 717, 718, 772, 773, .. Enumerable.Range(785, 16), .. Enumerable.Range(803, 4), .. ExpandedSpecies.Legendary89];

    public static NdsSpeciesSet Gen4 { get; } = new(493);
    public static NdsSpeciesSet Gen5 { get; } = new(OriginalMax);

    /// <summary>
    /// Boundless Black 2: ids 650-709 are eggs, sprites of the original game and unused rows; 710-1085 hold the species 650-1025 in an order of
    /// its own (read from the names of version 1.0.9). <see cref="Gen5Data"/> checks some names before trusting it.
    /// </summary>
    public static NdsSpeciesSet Boundless { get; } = new(1085, 710,
    [
        656, 657, 658, 661, 662, 663, 669, 670, 671, 674, 675, 742, 743, 744, 745, 819, 820, 862, 919, 920, 921, 922, 923, 928,
        929, 930, 980, 690, 691, 751, 752, 767, 768, 833, 834, 846, 847, 938, 939, 960, 961, 672, 673, 749, 750, 821, 822, 823,
        827, 828, 915, 916, 917, 918, 926, 927, 940, 941, 781, 659, 660, 831, 832, 835, 836, 682, 683, 734, 735, 771, 965, 966,
        684, 685, 837, 838, 839, 702, 731, 732, 733, 736, 737, 738, 843, 844, 872, 873, 932, 933, 934, 667, 668, 694, 695, 924,
        925, 759, 760, 650, 651, 652, 653, 654, 655, 686, 687, 950, 764, 757, 758, 747, 748, 779, 863, 852, 853, 878, 879, 848,
        849, 935, 936, 937, 957, 958, 959, 904, 753, 754, 856, 857, 858, 714, 715, 850, 851, 707, 777, 944, 945, 969, 970, 903,
        859, 860, 861, 962, 948, 949, 692, 693, 829, 830, 870, 845, 871, 677, 678, 942, 943, 755, 756, 778, 704, 705, 706, 876,
        968, 703, 769, 946, 840, 664, 665, 666, 953, 824, 825, 826, 877, 955, 956, 967, 696, 697, 854, 855, 761, 762, 763, 679,
        680, 681, 999, 1000, 954, 739, 740, 766, 813, 814, 815, 868, 869, 676, 710, 711, 708, 709, 951, 952, 701, 700, 981, 973,
        971, 972, 774, 741, 931, 776, 884, 775, 885, 886, 887, 963, 964, 746, 977, 978, 782, 783, 784, 875, 780, 688, 689, 976,
        712, 713, 841, 842, 983, 975, 883, 882, 902, 897, 717, 786, 892, 698, 699, 890, 788, 719, 1015, 787, 773, 802, 896, 900,
        795, 724, 770, 722, 723, 725, 726, 727, 728, 729, 730, 810, 811, 812, 816, 817, 818, 906, 907, 908, 909, 910, 911, 912,
        913, 914, 716, 791, 792, 888, 889, 998, 1007, 1008, 718, 899, 979, 901, 785, 801, 1001, 1003, 1004, 794, 793, 865, 1018, 721,
        765, 864, 866, 880, 881, 996, 997, 1016, 905, 982, 807, 974, 1011, 1013, 1019, 796, 797, 798, 799, 803, 804, 805, 806, 808,
        809, 893, 898, 947, 1012, 1017, 789, 790, 800, 984, 985, 986, 987, 988, 989, 1005, 1009, 1020, 1021, 720, 772, 867, 874, 891,
        894, 895, 990, 991, 992, 993, 994, 995, 1002, 1006, 1010, 1014, 1022, 1023, 1024, 1025,
    ]);
}
