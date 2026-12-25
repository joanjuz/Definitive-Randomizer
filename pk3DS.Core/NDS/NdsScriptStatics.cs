#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.NDS;

/// <summary>One static encounter or gift: every place of a script file that names its species, and the level of each battle or gift.</summary>
/// <param name="Forms">Values next to a species that hold its form, which a new species cannot keep.</param>
public sealed record NdsScriptStatic(int Entry, int File, int Species, string Kind, IReadOnlyList<int> Positions, IReadOnlyList<int> Forms, IReadOnlyList<int> Levels);

/// <summary>
/// Finds the static encounters, gifts and eggs of a Black 2/White 2 romhack by the script commands that create them, not by position: a romhack
/// adds its own and moves the ones of the game. Command numbers read from White 2, where they give its known encounters and nothing else.
/// </summary>
public static class NdsScriptStatics
{
    private const int Set = 0x28, Cry = 0xAB, GiveForm = 0x10C, Give = 0x10E, GiveEgg = 0x10F, Battle = 0x174, BattleResult = 0x177, Jump = 0x1E;
    /// <summary>The fossil restorer puts the species in this variable before it gives it.</summary>
    private const int FossilScript = 1253, FossilVariable = 0x8023, Fossils = 9;

    /// <param name="skip">Script of the starters, which are an option of their own.</param>
    public static IReadOnlyList<NdsScriptStatic> Find(Narc scripts, NdsSpeciesSet species, int skip)
    {
        var found = new List<NdsScriptStatic>();
        for (int file = 0; file < scripts.Files.Count; file++)
        {
            if (file == skip)
                continue;
            byte[] s = scripts.Files[file];
            int U16(int at) => at + 2 <= s.Length ? s[at] | s[at + 1] << 8 : -1;
            bool Level(int at) => U16(at) is >= 1 and <= 100;
            var places = new List<(int Species, string Kind, int At, int Form, int Level)>();
            for (int at = 0; at + 6 <= s.Length; at++)
                switch (U16(at))
                {
                    // Species, level and flags; the game then waits for the result, sets a variable or jumps.
                    case Battle when species.Exists(U16(at + 2)) && Level(at + 4) && U16(at + 8) is BattleResult or Set or Jump:
                        places.Add((U16(at + 2), "Combate", at + 2, -1, at + 4));
                        break;
                    // Variable for the answer, species, form and level.
                    case GiveForm or Give when IsVariable(U16(at + 2)) && species.Exists(U16(at + 4)) && U16(at + 6) is >= 0 and < 64 && Level(at + 8):
                        places.Add((U16(at + 4), "Regalo", at + 4, at + 6, at + 8));
                        break;
                    case GiveEgg when IsVariable(U16(at + 2)) && species.Exists(U16(at + 4)) && U16(at + 6) is >= 0 and < 64:
                        places.Add((U16(at + 4), "Huevo", at + 4, at + 6, -1));
                        break;
                }
            if (file == FossilScript)
            {
                var fossils = Enumerable.Range(0, Math.Max(0, s.Length - 8)).Where(at => U16(at) == Set && U16(at + 2) == FossilVariable && species.Exists(U16(at + 4))).ToArray();
                if (fossils.Length == Fossils)
                    places.AddRange(fossils.Select(at => (U16(at + 4), "Fósil", at + 4, -1, -1)));
            }
            int index = 0;
            foreach (var group in places.GroupBy(p => (p.Species, p.Kind)))
            {
                var positions = group.Select(p => p.At).ToList();
                var forms = group.Select(p => p.Form).Where(f => f >= 0).ToList();
                // The cry before the battle names the species too.
                for (int at = 0; group.Key.Kind == "Combate" && at + 6 <= s.Length; at++)
                    if (U16(at) == Cry && U16(at + 2) == group.Key.Species && U16(at + 4) < 64)
                    {
                        positions.Add(at + 2);
                        forms.Add(at + 4);
                    }
                // By file, so the entries of other scripts keep their number when a new version adds one.
                found.Add(new NdsScriptStatic(file * 16 + index++, file, group.Key.Species, group.Key.Kind, positions, forms, [.. group.Select(p => p.Level).Where(l => l >= 0)]));
            }
            if (index > 16)
                throw new System.IO.InvalidDataException($"El guion {file} tiene más Pokémon estáticos de los esperados.");
        }
        return found;
    }

    private static bool IsVariable(int value) => value is >= 0x4000 and < 0x9000;
}
