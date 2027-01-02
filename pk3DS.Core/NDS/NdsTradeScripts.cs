using System;
using System.Collections.Generic;
using System.IO;

namespace pk3DS.Core.NDS;

/// <summary>
/// The in-game trades that take any Pokémon but an egg. Who asks for the Pokémon compares it in the script of the map: the comparison
/// becomes one with the answer an egg gives, so nothing else of the script moves.
/// </summary>
internal static class NdsTradeScripts
{
    // CompareVars(species of the Pokémon, species asked for), GoToIf(different): the species of an egg reads as 0.
    // Trade commands of Diamond, Pearl and Platinum (requested species 0x228, start 0x229) and of HeartGold and SoulSilver (0x1D8, 0x1D9).
    internal static int OpenGen4(IReadOnlyList<byte[]> scripts, bool johto)
    {
        byte ask = johto ? (byte)0xD8 : (byte)0x28, start = (byte)(ask + 1), high = johto ? (byte)0x01 : (byte)0x02;
        int trades = 0;
        foreach (byte[] s in scripts)
            for (int i = 0; i + 19 <= s.Length; i++)
            {
                // ask var | 12 00 species asked | 1C 00 05 offset(4) | start slot
                if (s[i] != ask || s[i + 1] != high || s[i + 4] != 0x12 || s[i + 5] != 0 || s[i + 8] != s[i + 2] || s[i + 9] != s[i + 3]
                    || s[i + 10] != 0x1C || s[i + 11] != 0 || s[i + 12] != 5 || s[i + 17] != start || s[i + 18] != high)
                    continue;
                s[i + 4] = 0x11; s[i + 8] = s[i + 9] = 0; s[i + 12] = 1; // CompareValue(species, 0), GoToIf(equal)
                trades++;
            }
        return Checked(trades);
    }

    // CheckTrade(answer, trade, slot); if (answer == 0) trade. Answers: 2 another species, 3 another gender; an egg is 1 in Black and White
    // and 4 in the sequels, which also give 4 to the ones that can never be traded. It becomes "if (answer != egg)".
    internal static int OpenGen5(IReadOnlyList<byte[]> scripts, bool sequel)
    {
        byte check = sequel ? (byte)0xB5 : (byte)0xBF, egg = sequel ? (byte)4 : (byte)1;
        int trades = 0;
        foreach (byte[] s in scripts)
            for (int i = 0; i + 23 <= s.Length; i++)
            {
                // check answer trade slot | 09 00 answer | 08 00 0 | 11 00 1 | 1F 00 FF
                if (s[i] != check || s[i + 1] != 1 || s[i + 3] != 0x80 || s[i + 5] != 0 || s[i + 7] != 0x80 || s[i + 8] != 9 || s[i + 9] != 0
                    || s[i + 10] != s[i + 2] || s[i + 11] != s[i + 3] || s[i + 12] != 8 || s[i + 13] != 0 || s[i + 14] != 0 || s[i + 15] != 0
                    || s[i + 16] != 0x11 || s[i + 17] != 0 || s[i + 18] != 1 || s[i + 19] != 0 || s[i + 20] != 0x1F || s[i + 21] != 0 || s[i + 22] != 0xFF)
                    continue;
                s[i + 14] = egg; s[i + 18] = 5;
                trades++;
            }
        return Checked(trades);
    }

    private static int Checked(int trades) => trades > 0 ? trades
        : throw new InvalidDataException("Los intercambios ya aceptan cualquier Pokémon o sus scripts no son los esperados.");
}
