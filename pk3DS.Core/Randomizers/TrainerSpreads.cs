#nullable enable
using System;

namespace pk3DS.Core.Randomizers;

/// <summary>Random spreads of trainer Pokémon.</summary>
public static class TrainerSpreads
{
    public const int Total = 508, Maximum = 252;

    /// <summary>508 points in steps of 4, at most 252 in one stat, as in the Sword/Shield randomizer.</summary>
    public static int[] Evs(Func<int, int> pick)
    {
        int[] ev = new int[6];
        for (int step = 0; step < Total / 4; step++)
        {
            int stat = pick(6);
            while (ev[stat] >= Maximum)
                stat = (stat + 1) % 6;
            ev[stat] += 4;
        }
        return ev;
    }
}
