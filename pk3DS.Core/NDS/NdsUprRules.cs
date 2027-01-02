#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.NDS;

/// <summary>
/// Items of random fields and shops, with the lists of Universal Pokémon Randomizer FVX (Gen4Constants, Gen5Constants and
/// GlobalConstants, GPLv3). Shuffling keeps the result it always had.
/// </summary>
internal static class NdsItemPools
{
    private const int MasterBall = 1, LuckyEgg = 231, PrismScale = 537;
    private static readonly HashSet<int> Regular = [4, 3, 2, 17, 26, 25, 24, 18, 19, 20, 21, 22, 27, 23, 28, 79, 76, 77, 78];
    private static readonly int[] Evolution = [80, 81, 82, 83, 84, 85, 107, 108, 109, 110, 221, 226, 227, 233, 235, 252, 321, 322, 323, 324, 325, 326, 327];
    private static readonly int[] Battle = [55, 56, 57, 58, 59, 60, 61, 62];

    // Items of one species, berries without effect in battle, mail, mulch and scarves; the shards of Black and White buy nothing.
    internal static bool Bad(int i, int generation, bool sequel) => i is 111 or 112 or 135 or 136 or 225 or 236 or 155 or 274 or (>= 95 and <= 98) or (>= 137 and <= 148) or (>= 159 and <= 183)
        or (>= 256 and <= 264) || generation == 4 && i is 70 or 71 || generation == 5 && (i is 571 or 575 || !sequel && i is >= 72 and <= 75);

    private static bool Overpowered(int i, int generation) => i is MasterBall or 50 or 106 or LuckyEgg or (>= 86 and <= 92)
        || generation == 5 && i is 42 or 43 or 54 or (>= 65 and <= 71) or (>= 206 and <= 212) or 571 or (>= 580 and <= 591);

    private static bool Collector(int i, int generation) => generation == 5 && i is (>= 206 and <= 212) or (>= 580 and <= 591);

    private static int[] Pool(Gen5RandomizerOptions options, int generation, bool sequel, bool shop, Func<int, bool>? exists) => Enumerable.Range(1, 627)
        .Where(generation == 5 ? Gen5Randomizer.IsMovableItem : Gen4Randomizer.IsMovableItem)
        .Where(i => !(options.BanBadItems && Bad(i, generation, sequel)) && !(options.BanLuckyEgg && i == LuckyEgg) && !(options.BanCollectorItems && Collector(i, generation)))
        .Where(i => exists is null || exists(i))
        .Where(i => options.ItemPool is null || options.ItemPool.Contains(i))
        // A Master Ball has no price, so no random shop ever gives it away; the three Wonder Launcher items do nothing outside of it.
        .Where(i => !(generation == 5 && i is >= 592 and <= 615) && !(shop && i == MasterBall))
        .Where(i => !shop || !(options.BanRegularShopItems && Regular.Contains(i)) && !(options.BanOverpoweredShopItems && Overpowered(i, generation))).ToArray();

    /// <param name="exists">Leaves out the ids the game has no item for.</param>
    internal static int[] Field(Gen5RandomizerOptions options, int generation, bool sequel, int[] items, Func<int, bool>? exists = null)
    {
        if (options.FieldItems == Gen5ItemMode.Shuffle)
            return Gen5Randomizer.Shuffle(items, options.Seed, "field");
        return Deal(options, "field", options.FieldItems, Pool(options, generation, sequel, false, exists), new int[items.Length], null);
    }

    /// <param name="shops">Shop of each product: a random shop does not sell the same item twice while others are left.</param>
    internal static int[] Shops(Gen5RandomizerOptions options, int generation, bool sequel, int[] items, int[] shops, Func<int, bool>? exists = null)
    {
        if (options.Shops == Gen5ItemMode.Shuffle)
            return Gen5Randomizer.Shuffle(items, options.Seed, "shop");
        var result = new int[items.Length];
        var guaranteed = new List<int>();
        if (options.ShopEvolutionItems)
            guaranteed.AddRange(generation == 5 ? [.. Evolution, PrismScale] : Evolution);
        if (options.ShopBattleItems)
            guaranteed.AddRange(Battle);
        if (guaranteed.Count > items.Length)
            throw new ArgumentException($"Las tiendas aleatorias solo tienen {items.Length} huecos y se quieren asegurar {guaranteed.Count} objetos.");
        int[] places = Gen5Randomizer.Shuffle([.. Enumerable.Range(0, items.Length)], options.Seed, "shop/places");
        for (int i = 0; i < guaranteed.Count; i++)
            result[places[i]] = guaranteed[i];
        return Deal(options, "shop", options.Shops, Pool(options, generation, sequel, true, exists), result, shops);
    }

    private static int[] Deal(Gen5RandomizerOptions options, string key, Gen5ItemMode mode, int[] pool, int[] result, int[]? groups)
    {
        if (pool.Length == 0)
            throw new ArgumentException("No queda ningún objeto que repartir con esas exclusiones.");
        var deck = new List<int>();
        int round = 0;
        for (int i = 0; i < result.Length; i++)
        {
            if (result[i] != 0)
                continue;
            var sold = groups is null ? [] : Enumerable.Range(0, result.Length).Where(j => groups[j] == groups[i] && result[j] != 0).Select(j => result[j]).ToHashSet();
            if (mode == Gen5ItemMode.Even)
            {
                if (deck.Count == 0)
                    deck.AddRange(Gen5Randomizer.Shuffle(pool, options.Seed, $"{key}/deck/{round++}"));
                int at = Math.Max(0, deck.FindIndex(d => !sold.Contains(d)));
                result[i] = deck[at];
                deck.RemoveAt(at);
            }
            else
            {
                int[] free = pool.Where(p => !sold.Contains(p)).ToArray();
                if (free.Length == 0)
                    free = pool;
                result[i] = free[Gen5Randomizer.Index(options.Seed, $"{key}/{i}", free.Length)];
            }
        }
        return result;
    }
}

/// <summary>
/// What a whole team has to meet (UPR-FVX TrainerPokemonRandomizer). When no species meets everything, diversity gives way first, then
/// the theme with the local species, and last the repetitions. With every option off the picks are exactly the ones without rules.
/// </summary>
internal sealed class NdsTeamRules
{
    private const int WonderGuardLevel = 20;
    private readonly Gen5RandomizerOptions _options;
    private readonly IReadOnlyList<Gen5BaseStats> _stats;
    private readonly int[] _all;
    private readonly HashSet<int> _local = [], _wonderGuard = [];
    private readonly Dictionary<int, int> _rival = [];
    private readonly HashSet<int> _team = [], _reserved = [];
    private const string Elite = "Jefes · Alto Mando y Campeón";
    private string _kind = "";

    /// <param name="starters">Original starters and the ones the game has after the operation; null when the game does not support changing them.</param>
    internal NdsTeamRules(Gen5RandomizerOptions options, IReadOnlyList<Gen5BaseStats> stats, int maxSpecies, Func<NdsSection, IReadOnlyList<NdsCell>> read,
        Func<IReadOnlyList<NdsCell>> originalEvolutions, Func<(IReadOnlyList<int> Before, IReadOnlyList<int> After)?> starters,
        IReadOnlyDictionary<int, int>? rival = null)
    {
        // A game that already knows what each member of the rival's team becomes.
        foreach (var (before, after) in rival ?? new Dictionary<int, int>())
            _rival[before] = after;
        _options = options;
        _stats = stats;
        _all = [.. Enumerable.Range(1, maxSpecies).Where(options.Allowed)];
        if (options.NoEarlyWonderGuard)
            _wonderGuard = [.. read(NdsSection.Pokemon).Where(c => c.Local is "Ability1" or "Ability2" or "Ability3" && NdsDataRandomizer.GivesWonderGuard(c.Value)).Select(c => c.Entry)];
        if (options.LocalTrainers)
        {
            // A wild species brings its whole family: what it evolves into and what it comes from.
            var next = Gen5Randomizer.EvolutionTargets(read(NdsSection.Evolutions));
            _local = [.. read(NdsSection.Encounters).Where(c => c.Kind == NdsValueKind.Species && c.Value > 0).Select(c => c.Value)];
            for (int before = -1; before != _local.Count;)
            {
                before = _local.Count;
                foreach (var (species, targets) in next)
                    if (_local.Contains(species))
                        _local.UnionWith(targets);
                    else if (targets.Any(_local.Contains))
                        _local.Add(species);
            }
        }
        if (options.RivalKeepsStarter && starters() is { } pair)
        {
            var original = Gen5Randomizer.EvolutionTargets(originalEvolutions());
            var current = Gen5Randomizer.EvolutionTargets(read(NdsSection.Evolutions));
            for (int i = 0; i < pair.Before.Count; i++)
            {
                int species = pair.After[i];
                int[] stage = [pair.Before[i]];
                for (int depth = 0; depth < 4 && stage.Length > 0; depth++)
                {
                    foreach (int s in stage)
                        _rival.TryAdd(s, species);
                    stage = [.. stage.SelectMany(s => original.GetValueOrDefault(s) ?? [])];
                    if (current.TryGetValue(species, out var into) && into.Length > 0)
                        species = into[Gen5Randomizer.Index(options.Seed, $"rival/{species}", into.Length)];
                }
            }
        }
    }

    /// <summary>The Elite Four choose first when their Pokémon have to be unique; otherwise the order of the game.</summary>
    internal IEnumerable<Gen5Trainer> Order(IEnumerable<Gen5Trainer> trainers) =>
        _options.EliteUnique > 0 ? trainers.OrderBy(t => NdsTrainerTools.Kind(t.ClassName, t.Name) == Elite ? 0 : 1).ToArray() : trainers;

    internal void Start(string kind)
    {
        _kind = kind;
        _team.Clear();
    }

    internal int Pick(SpeciesPick pick, Gen5SpeciesMode mode, string key, int original, int level, Func<int, bool>? theme, IReadOnlyList<Gen5TrainerPokemon> team)
    {
        // Characters the player travels with share the rival's class in some games; only the starter's own family matters.
        int species = _kind.Contains("Rivales", StringComparison.Ordinal) && _rival.TryGetValue(original, out int starter) ? starter : Choose(pick, mode, key, original, level, theme);
        // Its strongest members, by the levels of the game; no later pick can use them.
        if (_options.EliteUnique > 0 && _kind == Elite && int.Parse(key[(key.LastIndexOf('/') + 1)..], System.Globalization.CultureInfo.InvariantCulture) is var slot
            && Enumerable.Range(0, team.Count).OrderByDescending(i => team[i].Level).ThenByDescending(i => i).Take(_options.EliteUnique).Contains(slot))
            _reserved.Add(species);
        _team.Add(species);
        return species;
    }

    private int Choose(SpeciesPick pick, Gen5SpeciesMode mode, string key, int original, int level, Func<int, bool>? theme)
    {
        bool noGuard = _wonderGuard.Count > 0 && level < WonderGuardLevel;
        if (!noGuard && _reserved.Count == 0 && !_options.NoRepeatedTrainerSpecies && !_options.DiverseTypes && !_options.LocalTrainers)
            return pick(mode, key, original, level, theme);
        bool Safe(int s) => !_reserved.Contains(s) && (!noGuard || !_wonderGuard.Contains(s));
        bool New(int s) => !_options.NoRepeatedTrainerSpecies || !_team.Contains(s);
        bool Local(int s) => !_options.LocalTrainers || _local.Contains(s);
        bool Themed(int s) => theme is null || theme(s);
        // A themed team shares its type, so only the other type can differ there.
        bool Diverse(int s) => !_options.DiverseTypes || theme is not null || !_team.Any(t => Shares(t, s));
        Func<int, bool>[] steps = [s => Safe(s) && New(s) && Local(s) && Themed(s) && Diverse(s), s => Safe(s) && New(s) && Local(s) && Themed(s), s => Safe(s) && New(s) && Themed(s),
            s => Safe(s) && New(s), Safe];
        return pick(mode, key, original, level, steps.FirstOrDefault(step => _all.Any(step)));
    }

    private bool Shares(int a, int b) => _stats[a].Type1 == _stats[b].Type1 || _stats[a].Type1 == _stats[b].Type2 || _stats[a].Type2 == _stats[b].Type1 || _stats[a].Type2 == _stats[b].Type2;
}

/// <summary>Wild tables: one type per table, and every species in the wild before any repeats (UPR "type themed areas" and "catch 'em all").</summary>
internal static class NdsWildRules
{
    internal static SpeciesPick EveryOnce(bool wanted, Gen5RandomizerOptions options, int maxSpecies, SpeciesPick pick)
    {
        if (!wanted)
            return pick;
        int[] all = [.. Enumerable.Range(1, maxSpecies).Where(options.Allowed)];
        var left = all.ToHashSet();
        var known = new Dictionary<string, int>();
        return (mode, key, original, level, allow) =>
        {
            if (known.TryGetValue(key, out int same))
                return same;
            if (left.Count == 0)
                left = [.. all];
            // While species are missing they come first, even outside the strength asked for or the theme of the table.
            int species = left.Any(s => allow is null || allow(s)) ? pick(mode, key, original, level, s => left.Contains(s) && (allow is null || allow(s)))
                : pick(mode, key, original, level, left.Contains);
            left.Remove(species);
            return known[key] = species;
        };
    }

    internal static SpeciesPick Themed(Gen5RandomizerOptions options, IReadOnlyList<Gen5BaseStats> stats, int maxSpecies, string table, SpeciesPick pick)
    {
        if (!options.WildTypeThemes || options.WildGlobalMapping)
            return pick;
        int[] all = [.. Enumerable.Range(1, maxSpecies).Where(options.Allowed)];
        int[] types = all.SelectMany(s => new[] { (int)stats[s].Type1, stats[s].Type2 }).Distinct().Order().ToArray();
        int type = types[Gen5Randomizer.Index(options.Seed, $"wildtheme/{table}", types.Length)];
        bool Has(int s) => stats[s].Type1 == type || stats[s].Type2 == type;
        // A table with more species than its type has fills up with others.
        return (mode, key, original, level, allow) => pick(mode, key, original, level, allow is null ? Has : all.Any(s => Has(s) && allow(s)) ? s => Has(s) && allow(s) : allow);
    }
}
