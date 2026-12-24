using pk3DS.Core.Structures;
using System;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.Randomizers;

// https://twitter.com/Drayano60/status/807297858244411397
// ORAS: 10682 moves learned on levelup/birth.
// 5593 are STAB. 52.3% are STAB.
// Steelix learns the most @ 25 (so many level 1)!
// Move relearner ingame glitch fixed (52 tested), but keep below 75
public class LearnsetRandomizer : IRandomizer
{
    private readonly MoveRandomizer moverand;
    private readonly GameConfig Config;
    private readonly Learnset[] Learnsets;

    public LearnsetRandomizer(GameConfig config, Learnset[] sets)
    {
        Config = config;
        moverand = new MoveRandomizer(config);
        Learnsets = sets;
        STABPercent = 52.3m;
    }

    public bool Expand = true;
    public int ExpandTo = 25;
    public bool Spread = true;
    public int SpreadTo = 75;
    public bool STABFirst = false; // retained for compatibility; no special first move is forced
    public bool Learn4Level1 = false;
    /// <summary>
    /// «Escalar potencia según el nivel». Off (default): the learnset order stays completely random. On: offensive
    /// moves go from lower to higher power (<see cref="LevelUpPowerScaling"/>); no extra random numbers are drawn.
    /// </summary>
    public bool OrderByPower = false;
    /// <summary>
    /// Optional power cap by learn level (Move Power ranges; only <c>MaxPower</c> is used). Null (default) keeps the previous
    /// behaviour and its random sequence. With caps, an offensive move (<see cref="LevelUpPowerScaling.IsScalable"/>) whose effective
    /// power is above the cap of the level it is learned at is replaced by a random offensive move within the cap (same type first),
    /// and the power order is applied again; moves that are not scalable (status, fixed or variable damage) are never capped.
    /// The replacements draw from their own generator (species, position and replaced move), never from the randomizer's: the rest of
    /// the learnsets is exactly the one drawn without caps.
    /// </summary>
    public IReadOnlyList<TrainerMovePowerRange> PowerCaps;

    public bool STAB { set => moverand.rSTAB = value; }
    public IList<int> BannedMoves { set => moverand.BannedMoves = value; }
    public decimal STABPercent { set => moverand.rSTABPercent = value; }

    public void Execute()
    {
        for (var i = 0; i < Learnsets.Length; i++)
            Randomize(Learnsets[i], i);
    }

    private void Randomize(Learnset set, int index)
    {
        int[] moves = GetRandomMoves(set.Count, index);
        int[] levels = GetRandomLevels(set, moves.Length);

        if (Learn4Level1)
        {
            for (int i = 0; i < Math.Min(4, levels.Length); ++i)
                levels[i] = 1;
        }

        if (PowerCaps is { Count: > 0 })
            ApplyPowerCaps(moves, levels, index);

        set.Moves = moves;
        set.Levels = levels;
    }

    private int Cap(int level)
    {
        foreach (var r in PowerCaps)
        {
            if (level >= r.MinLevel && level <= r.MaxLevel)
                return r.MaxPower;
        }
        return int.MaxValue;
    }

    private bool OverCap(int move, int level) =>
        LevelUpPowerScaling.IsScalable(move, Config.Moves) && LevelUpPowerScaling.EffectivePower(move, Config.Moves) > Cap(level);

    /// <summary>Replaces the moves above the cap of their learn level; with the power order on, orders again and repeats (at most four passes).</summary>
    private void ApplyPowerCaps(int[] moves, int[] levels, int index)
    {
        var data = Config.Moves;
        var banned = moverand.BannedMoves ?? [];
        int[] types = index >= 0 && index < Config.Personal.Table.Length ? Config.Personal[index].Types : [];
        for (int pass = 0; pass < 4; pass++)
        {
            bool replaced = false;
            for (int i = 0; i < moves.Length; i++)
            {
                if (!OverCap(moves[i], levels[i]))
                    continue;
                int cap = Cap(levels[i]);
                int type = data[moves[i]].Type;
                var pool = Enumerable.Range(1, data.Length - 1)
                    .Where(m => !banned.Contains(m) && !moves.Contains(m) && LevelUpPowerScaling.IsScalable(m, data) && LevelUpPowerScaling.EffectivePower(m, data) <= cap)
                    .ToArray();
                if (pool.Length == 0)
                    continue;
                // Same type as the replaced move, then a type of the Pokémon, then any type.
                var same = pool.Where(m => data[m].Type == type).ToArray();
                var own = pool.Where(m => types.Contains(data[m].Type)).ToArray();
                var from = same.Length > 0 ? same : own.Length > 0 ? own : pool;
                var local = new Random(unchecked(index * 1_000_003 + i * 7_919 + moves[i] * 131 + pass * 17));
                moves[i] = from[local.Next(from.Length)];
                replaced = true;
            }
            if (!replaced || !OrderByPower)
                return;
            LevelUpPowerScaling.Order(moves, data);
            if (!moves.Where((m, i) => OverCap(m, levels[i])).Any())
                return;
        }
    }

    private int[] GetRandomLevels(Learnset set, int count)
    {
        int[] levels = new int[count];
        if (count == 0)
            return levels;
        if (Spread)
        {
            levels[0] = 1;
            decimal increment = SpreadTo / (decimal)count;
            for (int i = 1; i < count; i++)
                levels[i] = (int)(i * increment);
            return levels;
        }
        if (levels.Length == count && levels.Length == set.Levels.Length)
            return set.Levels; // don't modify

        var exist = set.Levels;
        int lastlevel = Math.Min(1, exist.LastOrDefault());
        Array.Copy(exist, levels, Math.Min(exist.Length, levels.Length)); // a learnset longer than the chosen size keeps its first levels
        for (int i = exist.Length; i < levels.Length; i++)
            levels[i] = Math.Max(100, lastlevel + (exist.Length - i + 1));

        return levels;
    }

    private int[] GetRandomMoves(int count, int index)
    {
        count = Expand ? ExpandTo : count;
        if (count == 0)
            return [];

        // Randomize the complete learnset in one pool. STAB only affects the requested
        // percentage; there is no longer a special/forced level-1 move.
        var moves = moverand.GetRandomLearnset(index, count);

        // Random order; with OrderByPower the offensive moves are then sorted from lower to higher power
        // among their own positions (status and non-nominal moves keep theirs). Sorting draws no random numbers.
        Util.Shuffle(moves);
        if (OrderByPower)
            LevelUpPowerScaling.Order(moves, Config.Moves);
        return moves;
    }

    public int[] GetHighPoweredMoves(int species, int form, int count = 4)
    {
        int index = Config.Personal.GetFormIndex(species, form);
        var moves = Learnsets[index].Moves.OrderByDescending(move => Config.Moves[move].Power).Distinct().Take(count).ToArray();
        Array.Resize(ref moves, count);
        return moves;
    }

    public int[] GetCurrentMoves(int species, int form, int level, int count = 4)
    {
        int i = Config.Personal.GetFormIndex(species, form);
        var moves = Learnsets[i].GetEncounterMoves(level);
        Array.Resize(ref moves, count);
        return moves;
    }

    /// <summary>The level-up learnset of the species/form, or null when it does not exist.</summary>
    public Learnset GetLearnset(int species, int form)
    {
        int i = Config.Personal.GetFormIndex(species, form);
        return (uint)i < (uint)Learnsets.Length ? Learnsets[i] : null;
    }

    /// <summary>
    /// Returns every distinct level-up move the requested species/form can
    /// naturally know at or before the supplied level.
    /// </summary>
    public int[] GetMovesUpToLevel(int species, int form, int level)
    {
        int i = Config.Personal.GetFormIndex(species, form);
        if ((uint)i >= (uint)Learnsets.Length)
            return [];

        int maxLevel = Math.Clamp(level, 1, 100);
        return Learnsets[i]
            .GetMoves(maxLevel)
            .Where(move => move > 0)
            .Distinct()
            .ToArray();
    }
}