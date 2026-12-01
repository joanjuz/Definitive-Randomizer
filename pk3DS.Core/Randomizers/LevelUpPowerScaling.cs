using System;
using System.Collections.Generic;
using System.Linq;
using pk3DS.Core.Structures;

namespace pk3DS.Core.Randomizers;

/// <summary>
/// Optional «scale power with level» order for randomized level-up learnsets (pk3DS <c>OrderByPower</c>).
/// Only the order changes: the selected moves, their count and the learn levels stay the same, and no random
/// numbers are drawn, so the sequence of the randomizer is identical with the option on or off.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Offensive moves with a usable nominal power take the offensive positions in ascending order of
/// <c>Power × average hits</c>, read from the move data passed in (the project's effective data, balances included).
/// Ties keep their shuffled order.</item>
/// <item>Status moves stay in the position the shuffle gave them, so they are spread over the whole learnset instead
/// of piling up at the start because their power is 0.</item>
/// <item>Moves whose damage does not come from their power value (fixed damage, one-hit KO, damage reflection,
/// power computed by the game from weight, speed, friendship, HP or stat boosts…) are treated like status moves: their
/// position is kept. A damaging move whose data has power 0 or 1 is treated the same way.</item>
/// </list>
/// </remarks>
public static class LevelUpPowerScaling
{
    /// <summary>Fixed damage, one-hit KO and damage-reflection moves: their power value does not describe their damage.</summary>
    public static readonly IReadOnlySet<int> FixedDamageMoves = new HashSet<int>
    {
        12, 32, 90, 329,          // Guillotine, Horn Drill, Fissure, Sheer Cold (one-hit KO)
        49, 82, 69, 101, 149,     // Sonic Boom, Dragon Rage, Seismic Toss, Night Shade, Psywave
        162, 283, 515, 717,       // Super Fang, Endeavor, Final Gambit, Nature's Madness
        68, 243, 368, 117,        // Counter, Mirror Coat, Metal Burst, Bide
    };

    /// <summary>Moves whose power the game computes in battle (weight, speed, friendship, HP, boosts, item…).</summary>
    public static readonly IReadOnlySet<int> VariablePowerMoves = new HashSet<int>
    {
        67, 447, 484, 535,        // Low Kick, Grass Knot, Heavy Slam, Heat Crash
        360, 486,                 // Gyro Ball, Electro Ball
        216, 218,                 // Return, Frustration
        175, 179, 462, 378,       // Flail, Reversal, Crush Grip, Wring Out
        386, 500, 681, 376,       // Punishment, Stored Power, Power Trip, Trump Card
        222, 217, 363, 374,       // Magnitude, Present, Natural Gift, Fling
        251, 255,                 // Beat Up, Spit Up
    };

    /// <summary>Whether <paramref name="move"/> takes part in the ascending order (an offensive move with a usable power).</summary>
    public static bool IsScalable(int move, IReadOnlyList<Move> data) =>
        move > 0 && move < data.Count && data[move] is { } m && m.Category != 0 && m.Power > 1 &&
        !FixedDamageMoves.Contains(move) && !VariablePowerMoves.Contains(move);

    /// <summary>Nominal power used for the order: power × average number of hits (pk3DS <c>ReorderMovesPower</c>).</summary>
    public static decimal EffectivePower(int move, IReadOnlyList<Move> data)
    {
        var m = data[move];
        return m.Power * Math.Max(1, (m.HitMin + m.HitMax) / 2m);
    }

    /// <summary>
    /// Reorders <paramref name="moves"/> in place: the scalable moves are sorted by ascending effective power among
    /// their own positions; every other move keeps its position.
    /// </summary>
    public static void Order(int[] moves, IReadOnlyList<Move> data)
    {
        ArgumentNullException.ThrowIfNull(moves);
        ArgumentNullException.ThrowIfNull(data);
        var positions = new List<int>(moves.Length);
        for (int i = 0; i < moves.Length; i++)
        {
            if (IsScalable(moves[i], data))
                positions.Add(i);
        }
        if (positions.Count < 2)
            return;
        // OrderBy is stable: equal powers keep the shuffled order, so the result depends only on the shuffle.
        var ordered = positions.Select(i => moves[i]).OrderBy(move => EffectivePower(move, data)).ToArray();
        for (int i = 0; i < positions.Count; i++)
            moves[positions[i]] = ordered[i];
    }
}
