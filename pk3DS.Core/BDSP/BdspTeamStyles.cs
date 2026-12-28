#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using pk3DS.Core.NDS;

namespace pk3DS.Core.BDSP;

/// <summary>How the extra teams of a trainer differ from the first one.</summary>
public enum BdspTeamStyle { Any, Offensive, Defensive, Rain }

// A style is a preference among the species the other options leave: it never breaks a type theme, a strength or a repeated species rule.
public sealed partial class BdspData
{
    private const int RainDance = 240, DampRock = 285, WaterType = 10, ElectricType = 12;

    /// <summary>The second team hits hard and fast, the third one resists, and the fourth one fights in the rain.</summary>
    public static BdspTeamStyle StyleOf(int teamNumber) => teamNumber switch { 2 => BdspTeamStyle.Offensive, 3 => BdspTeamStyle.Defensive, 4 => BdspTeamStyle.Rain, _ => BdspTeamStyle.Any };

    // Which part of the base stats is for hitting first and hard, and which for resisting.
    private static double Offense(Gen5BaseStats s) => (Math.Max(s.Attack, s.SpAttack) + s.Speed) / (double)Math.Max(1, s.Total);
    private static double Defense(Gen5BaseStats s) => (s.HP + s.Defense + s.SpDefense) / (double)Math.Max(1, s.Total);

    /// <summary>Whether a species is one of those a style looks for: four in ten of the allowed ones for the first two.</summary>
    internal Func<BdspTeamStyle, int, int, int, bool> StyleFits(Gen5RandomizerOptions options)
    {
        var stats = BaseStats();
        Gen5BaseStats[] pool = [.. Enumerable.Range(1, LastSpecies).Where(options.Allowed).Select(s => stats[s])];
        double Least(Func<Gen5BaseStats, double> value) => pool.Select(value).OrderDescending().ElementAtOrDefault(pool.Length * 4 / 10);
        double offense = Least(Offense), defense = Least(Defense);
        return (style, slot, species, level) => style switch
        {
            BdspTeamStyle.Offensive => Offense(stats[species]) >= offense,
            BdspTeamStyle.Defensive => Defense(stats[species]) >= defense,
            BdspTeamStyle.Rain => slot == 0 ? CanLearnRain(species, level) : stats[species].Type1 is WaterType or ElectricType || stats[species].Type2 is WaterType or ElectricType,
            _ => true,
        };
    }

    private bool CanLearnRain(int species, int level)
    {
        if (Learnset(species).Any(m => m.Move == RainDance && m.Level <= level))
            return true;
        int machine = MachineRows(_t.Peek(P, "ItemTable")).FirstOrDefault(w => w["wazaNo"].Int == RainDance)?["machineNo"].Int - 1 ?? -1;
        return machine >= 0 && (Bits(_t.Peek(P, "PersonalTable")["Personal"][species]["machine" + (machine / 32 + 1)]) & 1u << machine % 32) != 0;
    }

    /// <summary>The species of a style first, while there is one as strong as the options ask for.</summary>
    private SpeciesPick Styled(SpeciesPick pick, Gen5RandomizerOptions options, IReadOnlyList<Gen5BaseStats> stats, IReadOnlyList<Gen5Trainer> trainers)
    {
        var numbers = trainers.ToDictionary(t => t.Id, t => t.TeamNumber);
        var fits = StyleFits(options);
        bool Near(Gen5SpeciesMode mode, int original, int level, int species) => mode switch
        {
            Gen5SpeciesMode.SimilarBst => Math.Abs(stats[species].Total - stats[original].Total) <= Math.Max(60, stats[original].Total / 5),
            Gen5SpeciesMode.ProgressiveBst => options.BstRanges.First(r => Math.Min(level, 100) >= r.MinLevel && Math.Min(level, 100) <= r.MaxLevel) is var r && (r.FullRandom || stats[species].Total >= r.MinBst && stats[species].Total <= r.MaxBst),
            _ => true,
        };
        return (mode, key, original, level, allow) =>
        {
            string[] parts = key.Split('/');
            if (parts is ["trainer", var trainer, var place] && int.TryParse(trainer, NumberStyles.None, CultureInfo.InvariantCulture, out int id) && int.TryParse(place, NumberStyles.None, CultureInfo.InvariantCulture, out int slot)
                && StyleOf(numbers.GetValueOrDefault(id, 1)) is not BdspTeamStyle.Any and var style)
            {
                bool Wanted(int s) => fits(style, slot, s, level) && (allow is null || allow(s));
                int species = pick(mode, key, original, level, Wanted);
                if (Wanted(species) && Near(mode, original, level, species))
                    return species;
            }
            return pick(mode, key, original, level, allow);
        };
    }

    private static int[] WithRain(IReadOnlyList<int> moves)
    {
        int[] now = [.. moves, .. new int[Math.Max(0, 4 - moves.Count)]];
        if (!now.Contains(RainDance))
            now[Array.IndexOf(now, 0) is >= 0 and var free ? free : 3] = RainDance;
        return now;
    }

    /// <summary>The first Pokémon of a rain team brings the rain, with the rock that makes it last.</summary>
    private Gen5TrainerPokemon Raining(Gen5Trainer trainer, int slot, Gen5TrainerPokemon p) =>
        slot == 0 && StyleOf(trainer.TeamNumber) == BdspTeamStyle.Rain && CanLearnRain(p.Species, p.Level) ? p with { Moves = WithRain(p.Moves), HeldItem = DampRock } : p;

    private static bool BringsRain(Gen5Trainer trainer) => trainer.TeamNumber > 1 && trainer.Team is [{ HeldItem: DampRock } first, ..] && first.Moves.Contains(RainDance);

    /// <summary>New moves and items leave the rain of a rain team where it was.</summary>
    private Gen5TrainerPokemon KeepRain(Gen5Trainer trainer, int from, Gen5TrainerPokemon p, NdsTrainerOptions options, List<Gen5Change> changes)
    {
        if (from != 0 || options.Moves == NdsTrainerMoveMode.Metronome || !BringsRain(trainer) || !CanLearnRain(p.Species, p.Level))
            return p;
        var now = p with { Moves = WithRain(p.Moves), HeldItem = options.Items == NdsTrainerItemMode.None || options.ItemOnlyForAce ? p.HeldItem : DampRock };
        string place = $"Entrenador {trainer.Id} · {trainer.Label}".TrimEnd();
        void Say(string field, int before, int made, int after)
        {
            if (made == after)
                return;
            changes.RemoveAll(c => c.Location == place && c.Field == field);
            if (before != after)
                changes.Add(new Gen5Change(place, field, before, after));
        }
        for (int k = 0; k < 4; k++)
            Say($"Pokémon 1 · Movimiento {k + 1}", trainer.Team[0].Moves.ElementAtOrDefault(k), p.Moves.ElementAtOrDefault(k), now.Moves[k]);
        Say("Pokémon 1 · Objeto equipado", trainer.Team[0].HeldItem, p.HeldItem, now.HeldItem);
        return now;
    }
}
