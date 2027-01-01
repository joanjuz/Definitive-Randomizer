#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.Randomizers;

/// <summary>
/// Level-up rows that only the move reminder offers. Their level is stored above 100, so a Pokémon never reaches it: the game neither asks about
/// the move on levelling up nor gives it to wild or trainer Pokémon. The reminder is patched to read the real level in it, and so offers the move
/// from that level on. Gen4 keeps the level in seven bits: it is stored as 100 plus a quarter of it, rounded up, and comes back up to three later.
/// </summary>
public static class ReminderLevels
{
    private const int Mark = 0x100, ShortMark = 100;

    public static bool IsMarked(int stored) => stored > 100;
    /// <summary>A level the lists of a game may hold: 1–100, or a marked one.</summary>
    public static bool IsValid(int stored, bool shortLevels) => stored is >= 1 and <= 100 || (shortLevels ? stored is > ShortMark and <= ShortMark + 25 : stored is >= Mark + 2 and <= Mark + 100);
    /// <summary>A row only for the reminder. The lowest level is 2: the games keep 0 and 1 for the moves of an evolution and the first ones.</summary>
    public static int Encode(int level, bool shortLevels) => shortLevels ? ShortMark + (Math.Clamp(level, 1, 100) + 3) / 4 : Mark | Math.Clamp(level, 2, 100);
    public static int First(bool shortLevels) => Encode(1, shortLevels);
    /// <summary>The level from which the reminder offers a row.</summary>
    public static int Decode(int stored, bool shortLevels) => !IsMarked(stored) ? stored : shortLevels ? (stored - ShortMark) * 4 : stored & 0xFF;
}
