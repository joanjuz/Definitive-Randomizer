#nullable enable
using System;
using System.Collections.Generic;

namespace pk3DS.Core.BDSP;

/// <summary>The move reminder reads the level of the rows that are only for it (<see cref="Randomizers.ReminderLevels"/>): it compares eight bits of it instead of sixteen.</summary>
internal static class BdspReminderLevels
{
    private const uint Before = 0x6B2022DF, After = 0x6B2002DF; // cmp w22, w0, uxth → uxtb, in CoreParam.CollectRemindableWaza
    private static int At(BdspGame game) => game.Key switch { "BD" => 0x2047F6C, "SP" => 0x2494BFC, _ => throw new NotSupportedException(game.Name) };

    internal static IEnumerable<(int Place, uint Word)> Changes(BdspGame game) => [(At(game), After)];
    /// <summary>Takes this change out of a patch; the lists say on their own whether it is needed.</summary>
    internal static bool Take(BdspGame game, Dictionary<int, uint> words) => !words.Remove(At(game), out uint word) || word == After;
    internal static bool Matches(BdspGame game, Func<int, uint> word) => word(At(game)) == Before;
}
