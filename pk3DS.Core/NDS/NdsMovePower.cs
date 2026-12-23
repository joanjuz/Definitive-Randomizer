#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using pk3DS.Core.Randomizers;

namespace pk3DS.Core.NDS;

/// <summary>
/// Power by level in DS games, with the rules and the default table of the 3DS «Progressive Move Power» and «Escalar potencia según el
/// nivel»: multi-hit moves count their average hits, and moves whose damage does not come from their power are not compared by it.
/// </summary>
public static class NdsMovePower
{
    private static readonly HashSet<int> TwoToFive = [3, 4, 31, 42, 131, 140, 154, 198, 292, 331, 333, 350, 541], Twice = [24, 41, 155, 458, 530, 544];
    private const int TripleKick = 167;

    /// <summary>One-hit knock-outs and fixed damage, which ignore levels and stats (UPR "game breaking moves").</summary>
    internal static readonly IReadOnlySet<int> Broken = new HashSet<int> { 12, 32, 49, 82, 90, 329 };

    /// <summary>Fewest and most hits of a move in one turn (0 and 0 for a single one).</summary>
    internal static (int Min, int Max) Hits(int move) => TwoToFive.Contains(move) ? (2, 5) : Twice.Contains(move) ? (2, 2) : move == TripleKick ? (3, 3) : (0, 0);

    internal static decimal Effective(int move, int power) => power * (TwoToFive.Contains(move) ? 3.5m : Twice.Contains(move) ? 2 : move == TripleKick ? 3 : 1);

    /// <summary>A damaging move whose power says how strong it is.</summary>
    internal static bool Scalable(int move, int power) => power > 1 && !LevelUpPowerScaling.FixedDamageMoves.Contains(move) && !LevelUpPowerScaling.VariablePowerMoves.Contains(move);

    /// <summary>UPR "good damaging": 100 or more, or 50 and more that rarely misses (0 and 101 never miss).</summary>
    internal static bool Good(int move, int power, int accuracy) => Scalable(move, power) && (Effective(move, power) >= 100 || Effective(move, power) >= 50 && accuracy is 0 or >= 90);

    internal static int Cap(IReadOnlyList<TrainerMovePowerRange> ranges, int level) => TrainerMovePowerTable.Find(ranges, level)?.MaxPower ?? int.MaxValue;

    internal static void Validate(IReadOnlyList<TrainerMovePowerRange> ranges)
    {
        if (ranges.Count > 0 && TrainerMovePowerTable.Validate(ranges) is { Count: > 0 } errors)
            throw new ArgumentException(string.Join(" ", errors));
    }

    /// <summary>Damaging moves go from weaker to stronger over the places they already have; the others stay.</summary>
    public static void Order(int[] moves, Func<int, int> power)
    {
        int[] places = Enumerable.Range(0, moves.Length).Where(i => Scalable(moves[i], power(moves[i]))).ToArray();
        int[] ordered = places.Select(i => moves[i]).OrderBy(m => Effective(m, power(m))).ToArray();
        for (int i = 0; i < places.Length; i++)
            moves[places[i]] = ordered[i];
    }
}
