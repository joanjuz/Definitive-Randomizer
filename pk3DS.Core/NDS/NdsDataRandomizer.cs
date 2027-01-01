#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;
using pk3DS.Core.Randomizers;

namespace pk3DS.Core.NDS;

public enum NdsStatsMode { Keep, Shuffle, Random, Vary }
public enum NdsLearnsetMode { Keep, Random, Metronome }
public enum NdsMachineMode { Keep, Random, TypeBased, Full }
public enum NdsStaticMode { Keep, Random, SimilarBst, SwapLegendaries }

/// <summary>Universal-randomizer style options for species, moves, learnsets, evolutions and TM/HM compatibility.</summary>
public sealed record NdsDataOptions(uint Seed)
{
    /// <summary>
    /// Shuffle keeps each species' six values in another order; Random spreads the same total in new proportions; Vary moves each
    /// value up or down by up to <see cref="StatDeviation"/> percent (3DS "Variar estadísticas base").
    /// </summary>
    public NdsStatsMode Stats { get; init; }
    public int StatDeviation { get; init; } = 25;
    public bool Types { get; init; }
    /// <summary>Chance (%) that a species with random types gets a single type (-1 = one in two, the original behaviour).</summary>
    public int SingleTypePercent { get; init; } = -1;
    public bool Abilities { get; init; }
    /// <summary>Wonder Guard may be given (3DS "Permitir Wonder Guard"); Shadow Tag and Arena Trap are left out (3DS "Excluir Shadow Tag y Arena Trap").</summary>
    public bool AllowWonderGuard { get; init; }
    public bool BanTrapAbilities { get; init; }
    /// <summary>Every catch rate becomes this value (0 = off; 3DS "Fijar ratio de captura").</summary>
    public int SetCatchRate { get; init; }
    /// <summary>Evolved species take their types and abilities from the species they evolve from.</summary>
    public bool FollowEvolutions { get; init; } = true;
    /// <summary>Raises every catch rate below this value to it (0 keeps them).</summary>
    public int MinCatchRate { get; init; }
    /// <summary>Wild held items (common, rare and, in Gen5, dark grass) become random held items.</summary>
    public bool WildHeldItems { get; init; }
    /// <summary>Every species gets the Medium Fast growth rate, legendaries Slow (UPR-ZX "standardize EXP curves").</summary>
    public bool StandardizeGrowth { get; init; }
    public bool MovePower { get; init; }
    public bool MoveAccuracy { get; init; }
    public bool MovePp { get; init; }
    public bool MoveTypes { get; init; }
    public NdsLearnsetMode Learnsets { get; init; }
    /// <summary>Chance (%) that a random level-up move shares a type with the species.</summary>
    public int SameTypePercent { get; init; } = 50;
    /// <summary>Level-up and egg moves as the 3DS editors: HM moves allowed, Dragon Rage and Sonic Boom left out.</summary>
    public bool AllowHmMoves { get; init; } = true;
    public bool ExcludeFixedDamage { get; init; }
    /// <summary>Level-up moves: the first four at level 1; levels spread evenly from 1 up to this level (0 keeps the levels).</summary>
    public bool StartWithFour { get; init; }
    public int SpreadLevelsTo { get; init; }
    /// <summary>
    /// Random level-up lists shorter than this grow to it (3DS "Expandir cantidad de movimientos"; 0 = off). Only the BDSP engine does it: the DS
    /// games store lists of a fixed size, and their Level Up view writes the longer lists itself.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int LearnExpandTo { get; init; }
    /// <summary>With <see cref="Learnsets"/> on Keep: evolved Pokémon get the level-up moves of their pre-evolutions, for the move reminder (<see cref="PreEvolutionMoves"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool LearnPreEvolutions { get; init; }
    /// <summary>With <see cref="LearnPreEvolutions"/>: at the level of the pre-evolution instead of level 1.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool LearnKeepLevels { get; init; }
    /// <summary>Trade evolutions (with or without item, and Karrablast/Shelmet) become level 37.</summary>
    public bool RemoveTradeEvolutions { get; init; }
    /// <summary>Each evolution leads to a species of similar base stat total.</summary>
    public bool RandomEvolutions { get; init; }
    /// <summary>Level the trade evolutions take (3DS "Nivel para evoluciones por intercambio").</summary>
    public int TradeEvolutionLevel { get; init; } = 37;
    /// <summary>Random evolution targets within this BST difference in percent (0 = the automatic one, widened until five qualify; 3DS "0 = libre" is 100).</summary>
    public int EvolutionBstTolerance { get; init; }
    /// <summary>Evolutions by time of day become time-free: friendship by day or night → friendship, holding an item by day or night → using it.</summary>
    public bool RemoveTimeEvolutions { get; init; }
    /// <summary>Level evolutions above this level happen at it (0 = keep).</summary>
    public int MaxEvolutionLevel { get; init; }
    public NdsMachineMode Machines { get; init; }
    public int MachinePercent { get; init; } = 50;
    /// <summary>HM compatibility stays as it is with Random and TypeBased, so field moves the story needs stay learnable.</summary>
    public bool KeepHms { get; init; } = true;
    /// <summary>
    /// 3DS "TM/Tutor Sanity" and "Follow Evolutions" (only with <see cref="Machines"/> / <see cref="Tutors"/> on Keep): a species becomes
    /// compatible with the TMs (tutors) whose move it learns by level, and evolutions get every TM (tutor) their pre-evolution has.
    /// Compatibility is only added, never removed.
    /// </summary>
    public bool MachineSanity { get; init; }
    public bool MachineFollowEvolutions { get; init; }
    public bool TutorSanity { get; init; }
    public bool TutorFollowEvolutions { get; init; }
    /// <summary>SwapLegendaries keeps legendaries legendary and the rest not (UPR-ZX "swap legendaries").</summary>
    public NdsStaticMode Statics { get; init; }
    /// <summary>Static filters of the 3DS editor (with <see cref="NdsStaticMode.Random"/>): generations (bit g-1, 0 = all), legendaries
    /// that are not mythical, mythicals, similar BST within a tolerance (%) and legendaries replaced only by legendaries.</summary>
    public int StaticGenerations { get; init; }
    public bool StaticBanGameLegends { get; init; }
    public bool StaticBanMythicals { get; init; }
    public bool StaticSimilarBst { get; init; }
    public int StaticBstTolerance { get; init; } = 30;
    public bool StaticLegendToLegend { get; init; }
    public bool TradeGiven { get; init; }
    public bool TradeRequested { get; init; }
    /// <summary>Egg moves: random (with <see cref="SameTypePercent"/>) or Metronome only.</summary>
    public NdsLearnsetMode EggMoves { get; init; }
    /// <summary>Tutor compatibility, with the TM modes (no tutor is kept as HMs are).</summary>
    public NdsMachineMode Tutors { get; init; }
    public int TutorPercent { get; init; } = 50;
    /// <summary>Each TM (Gen4) or tutor teaches a different random move; HMs and the moves they teach never change.</summary>
    public bool RandomTmMoves { get; init; }
    public bool RandomTutorMoves { get; init; }
    /// <summary>TMs and tutors that teach a move used outside battle (Flash, Headbutt…) keep it.</summary>
    public bool KeepFieldMoves { get; init; } = true;
    // ---- Options added from Universal Pokémon Randomizer FVX. All are off by default, so an older recipe keeps its result. ----
    /// <summary>Random abilities leave out the ones that hold a Pokémon back (Truant, Slow Start…) or do nothing useful (Plus, Minus, Honey Gather…).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool BanNegativeAbilities { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool BanWeakAbilities { get; init; }
    /// <summary>Species with a single ability get a second one, different where possible.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool EnsureTwoAbilities { get; init; }
    /// <summary>Growth rate <see cref="StandardizeGrowth"/> gives (index of <see cref="NdsDataSource.GrowthNames"/>), and whether legendaries get it too.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int GrowthRate { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool GrowthForAll { get; init; }
    /// <summary>Half of the damaging moves change between physical and special.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool MoveCategories { get; init; }
    /// <summary>Chance (%) that a random level-up or egg move is a good attack (enough power and accuracy).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int GoodDamagingPercent { get; init; }
    /// <summary>One-hit knock-outs and fixed damage are left out of random moves, TMs and tutors.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ExcludeBrokenMoves { get; init; }
    /// <summary>Random level-up attacks are learned from weaker to stronger (3DS «Escalar potencia según el nivel»), within these limits by level.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool OrderByPower { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public IReadOnlyList<pk3DS.Core.Randomizers.TrainerMovePowerRange>? PowerCaps { get; init; }
    /// <summary>Chance (%) that a random TM or tutor move is a good attack.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int GoodMachinePercent { get; init; }
    /// <summary>Every species evolves at level 1 into another one, over and over (with <see cref="RandomEvolutions"/> off).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool EvolveEveryLevel { get; init; }
    /// <summary>Limits of random evolutions: shares a type, at most two evolutions in a row, never the original one, always stronger, and one origin per species.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool EvolutionSameType { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool EvolutionThreeStages { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool EvolutionForceChange { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool EvolutionForceGrowth { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool EvolutionNoConvergence { get; init; }
    /// <summary>Evolutions that need a place, a partner or beauty happen at level 35, or with a stone for Eevee's two places.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool EasierEvolutions { get; init; }
    /// <summary>Levels of static encounters and gifts change by this percentage (0 = keep).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int StaticLevelPercent { get; init; }
    /// <summary>Highest base stat total of random static encounters (0 = any).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int StaticMaxBst { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool TradeItems { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool TradeIvs { get; init; }
    // ---- Brilliant Diamond and Shining Pearl only ----
    /// <summary>Prices between these two percentages of what they are now, in money and, if asked, in Battle Points.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int ItemPriceLow { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int ItemPriceHigh { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ItemPoints { get; init; }
    /// <summary>What Pickup finds; how likely each place is stays as it is.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public Gen5ItemMode PickupItems { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool PickupNoBad { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool PickupNoLuckyEgg { get; init; }
    public IReadOnlySet<int>? Scope { get; init; }
    internal bool AddsPreEvolutions(NdsSection section) => LearnPreEvolutions && section == NdsSection.Learnsets &&
        (Learnsets == NdsLearnsetMode.Keep ? true : throw new System.ArgumentException("Los movimientos de las preevoluciones se añaden aparte, después de randomizar."));
    internal bool InScope(int entry) => Scope is null || Scope.Contains(entry);
    internal bool LimitsEvolutions => EvolutionSameType || EvolutionThreeStages || EvolutionForceChange || EvolutionForceGrowth || EvolutionNoConvergence;
}

/// <summary>
/// Data randomizations in the manner of Universal Pokémon Randomizer ZX (GPLv3): every result is a set of cell edits written by
/// <see cref="NdsCells"/>, so the change log and the checks are the ones manual editing uses. Choices depend only on the seed
/// and the entry, so a result is reproducible.
/// </summary>
public static class NdsDataRandomizer
{
    // Struggle never changes; Metronome is the move of the Metronome-only mode.
    private const int Struggle = 165, Metronome = 118;
    // Moves used outside battle in Gen4/Gen5 (UPR-ZX field moves): Cut, Fly, Surf, Strength, Dig, Teleport, Waterfall, Softboiled,
    // Flash, Milk Drink, Sweet Scent, Rock Smash, Secret Power, Dive, Headbutt, Defog and Rock Climb.
    private static readonly HashSet<int> FieldMoves = [15, 19, 57, 70, 91, 100, 127, 135, 148, 208, 230, 249, 290, 291, 29, 432, 431];
    // Abilities that break or do nothing on other species (Wonder Guard, Forecast, Multitype, Flower Gift, Illusion, Zen Mode).
    private static readonly HashSet<int> BannedAbilities = [25, 59, 121, 122, 149, 161];
    private const int WonderGuard = 25, ShadowTag = 23, ArenaTrap = 71;
    // Truant, Stall, Klutz, Slow Start and Defeatist; Plus, Minus, Anticipation, Forewarn, Honey Gather and Frisk (UPR-FVX GlobalConstants).
    private static readonly HashSet<int> NegativeAbilities = [54, 100, 103, 112, 129], WeakAbilities = [57, 58, 107, 108, 118, 119];
    internal static bool GivesWonderGuard(int ability) => ability == WonderGuard;
    // Legendary and mythical species of Gen1-5, by National Dex number.
    private static readonly HashSet<int> Legendaries = [144, 145, 146, 150, 151, 243, 244, 245, 249, 250, 251, 377, 378, 379, 380, 381, 382, 383, 384, 385, 386,
        480, 481, 482, 483, 484, 485, 486, 487, 488, 489, 490, 491, 492, 493, 494, 638, 639, 640, 641, 642, 643, 644, 645, 646, 647, 648, 649];
    public static bool IsLegendary(int species) => Legendaries.Contains(species);
    // Event-only species (3DS "Event Legends").
    private static readonly HashSet<int> Mythicals = [151, 251, 385, 386, 489, 490, 491, 492, 493, 494, 647, 648, 649];
    public static bool IsMythical(int species) => Mythicals.Contains(species);
    /// <summary>Generation that introduced the species (1–5).</summary>
    public static int GenerationOf(int species) => species switch { <= 151 => 1, <= 251 => 2, <= 386 => 3, <= 493 => 4, _ => 5 };

    public static Gen5RandomizerResult Generate(Gen5Data data, NdsSection section, NdsDataOptions options)
    {
        if (section != NdsSection.Learnsets)
            return Cells(data);
        bool adds = options.AddsPreEvolutions(section);
        var lists = NdsLearnsets.ReadAll(data, int.MaxValue);
        bool? kept = adds ? options.LearnKeepLevels : options.Learnsets == NdsLearnsetMode.Random ? KeepsLevels(lists, false) : null;
        if (kept is not { } keep)
            return Cells(data);
        IReadOnlyDictionary<int, IReadOnlyList<NdsLearnsetMove>> made = lists;
        if (!adds)
        {
            // The moves of the pre-evolutions are taken out, the own ones change and the ones of now are added again.
            var own = data.WithDraft(NdsLearnsets.Replace(data, OwnLists(lists)).Files, new Dictionary<int, byte[]>());
            made = NdsLearnsets.ReadAll(own.WithDraft(Cells(own).Files, new Dictionary<int, byte[]>()), int.MaxValue);
        }
        return NdsLearnsets.Replace(data, PreEvolutions(lists, made, NdsCells.Read(data, NdsSection.Evolutions), NdsLearnsets.Limit(data), keep, false, NdsReminderLevels.Supports(data), options.InScope));
        Gen5RandomizerResult Cells(Gen5Data from) => NdsCells.Write(from, section, Edits(NdsDataSource.Of(from), section, s => NdsCells.Read(from, s), options));
    }

    public static Gen5RandomizerResult Generate(Gen4Data data, NdsSection section, NdsDataOptions options)
    {
        if (section != NdsSection.Learnsets)
            return Cells(data);
        bool adds = options.AddsPreEvolutions(section);
        var lists = NdsLearnsets.ReadAll(data, int.MaxValue);
        bool? kept = adds ? options.LearnKeepLevels : options.Learnsets == NdsLearnsetMode.Random ? KeepsLevels(lists, true) : null;
        if (kept is not { } keep)
            return Cells(data);
        IReadOnlyDictionary<int, IReadOnlyList<NdsLearnsetMove>> made = lists;
        if (!adds)
        {
            var own = data.WithDraft(NdsLearnsets.Replace(data, OwnLists(lists)).Files, new Dictionary<int, byte[]>(), null);
            made = NdsLearnsets.ReadAll(own.WithDraft(Cells(own).Files, new Dictionary<int, byte[]>(), null), int.MaxValue);
        }
        return NdsLearnsets.Replace(data, PreEvolutions(lists, made, NdsCells.Read(data, NdsSection.Evolutions), NdsLearnsets.Limit(data), keep, true, NdsReminderLevels.Supports(data), options.InScope));
        Gen5RandomizerResult Cells(Gen4Data from) => NdsCells.Write(from, section, Edits(NdsDataSource.Of(from), section, s => NdsCells.Read(from, s), options));
    }

    /// <summary>Whether the lists have moves that only the reminder offers, and with which option; null when there are none.</summary>
    public static bool? KeepsLevels(IReadOnlyDictionary<int, IReadOnlyList<NdsLearnsetMove>> lists, bool gen4) => PreEvolutionMoves.KeepsLevels(Pairs(lists).Values, gen4);

    /// <summary>The lists that have those moves, without them.</summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<NdsLearnsetMove>> OwnLists(IReadOnlyDictionary<int, IReadOnlyList<NdsLearnsetMove>> lists) =>
        lists.Where(p => p.Value.Any(m => ReminderLevels.IsMarked(m.Level))).ToDictionary(p => p.Key, p => (IReadOnlyList<NdsLearnsetMove>)[.. p.Value.Where(m => !ReminderLevels.IsMarked(m.Level))]);

    /// <summary>The lists <paramref name="made"/> with the moves of the pre-evolutions; only the ones that differ from <paramref name="before"/>.</summary>
    public static IReadOnlyDictionary<int, IReadOnlyList<NdsLearnsetMove>> PreEvolutions(IReadOnlyDictionary<int, IReadOnlyList<NdsLearnsetMove>> before, IReadOnlyDictionary<int, IReadOnlyList<NdsLearnsetMove>> made,
        IReadOnlyList<NdsCell> evolutions, int limit, bool keepLevels, bool gen4 = false, bool marked = true, Func<int, bool>? scope = null)
    {
        var added = WithPreEvolutions(made, evolutions, limit, keepLevels, gen4, marked || keepLevels);
        return made.Where(p => scope?.Invoke(p.Key) != false).ToDictionary(p => p.Key, p => added.TryGetValue(p.Key, out var with) ? (IReadOnlyList<NdsLearnsetMove>)[.. with.Moves.Select(m => new NdsLearnsetMove(m.Move, m.Level))] : p.Value)
            .Where(p => !before.TryGetValue(p.Key, out var was) || !was.SequenceEqual(p.Value)).ToDictionary(p => p.Key, p => p.Value);
    }

    /// <summary>Moves of the pre-evolutions that do not fit in the lists of the game.</summary>
    public static int PreEvolutionsLeftOut(IReadOnlyDictionary<int, IReadOnlyList<NdsLearnsetMove>> lists, IReadOnlyList<NdsCell> evolutions, int limit) => WithPreEvolutions(lists, evolutions, limit).Values.Sum(v => v.LeftOut);

    private static Dictionary<int, IReadOnlyList<(int Move, int Level)>> Pairs(IReadOnlyDictionary<int, IReadOnlyList<NdsLearnsetMove>> lists) => lists.ToDictionary(p => p.Key, p => (IReadOnlyList<(int, int)>)[.. p.Value.Select(m => (m.Move, m.Level))]);

    private static IReadOnlyDictionary<int, PreEvolutionLearnset> WithPreEvolutions(IReadOnlyDictionary<int, IReadOnlyList<NdsLearnsetMove>> lists, IReadOnlyList<NdsCell> evolutions, int limit, bool keepLevels = false, bool gen4 = false, bool marked = true)
    {
        var edges = evolutions.GroupBy(c => c.Entry).SelectMany(g =>
        {
            var row = g.ToDictionary(c => c.Local, c => c.Value);
            return Enumerable.Range(0, row.Count).TakeWhile(i => row.ContainsKey($"E{i}.Method")).Where(i => row[$"E{i}.Method"] != 0 && row[$"E{i}.Species"] > 0).Select(i => (g.Key, row[$"E{i}.Species"]));
        });
        return PreEvolutionMoves.Build(Pairs(lists), edges, limit, keepLevels, gen4, marked);
    }

    /// <summary>New prices of the items that had one.</summary>
    internal static Dictionary<string, int> ItemPrices(IReadOnlyList<NdsCell> cells, NdsDataOptions options)
    {
        var (low, high) = (options.ItemPriceLow, options.ItemPriceHigh);
        if (low < 1 || high > 1000 || low > high)
            throw new ArgumentException("Los precios deben variar entre el 1 y el 1000 %, y el mínimo no puede ser mayor que el máximo.", nameof(options));
        var edits = new Dictionary<string, int>();
        foreach (var cell in cells.Where(c => options.InScope(c.Entry) && c.Value > 0 && (c.Local == "Price" || c.Local == "Points" && options.ItemPoints)))
        {
            long value = (long)cell.Value * (low + Gen5Randomizer.Index(options.Seed, "price/" + cell.Key, high - low + 1));
            // Money goes by tens, as in the game; a Battle Point cannot be split.
            edits[cell.Key] = (int)Math.Clamp(cell.Local == "Price" ? (value + 500) / 1000 * 10 : (value + 50) / 100, cell.Local == "Price" ? 10 : 1, cell.Max);
        }
        return edits;
    }

    /// <summary>Other items in the places of Pickup; machines and key items keep theirs.</summary>
    internal static Dictionary<string, int> PickupItems(IReadOnlyList<NdsCell> cells, NdsDataOptions options, int generation, bool sequel, Func<int, bool> movable, Func<int, bool>? works)
    {
        var slots = cells.Where(c => c.Kind == NdsValueKind.Item && options.InScope(c.Entry) && movable(c.Value)).ToArray();
        if (slots.Length == 0 || options.PickupItems == Gen5ItemMode.Keep)
            return [];
        int[] items = NdsItemPools.Field(new Gen5RandomizerOptions(options.Seed) { FieldItems = options.PickupItems, BanBadItems = options.PickupNoBad, BanLuckyEgg = options.PickupNoLuckyEgg }, generation, sequel, [.. slots.Select(c => c.Value)], works);
        return slots.Zip(items).ToDictionary(z => z.First.Key, z => z.Second);
    }

    internal static Dictionary<string, int> Edits(NdsDataSource source, NdsSection section, Func<NdsSection, IReadOnlyList<NdsCell>> read, NdsDataOptions options)
    {
        if (section == NdsSection.Items)
            return ItemPrices(read(section), options);
        if (section == NdsSection.Pickup)
            return PickupItems(read(section), options, source.Generation, source.GameCode.StartsWith("IRD", StringComparison.Ordinal) || source.GameCode.StartsWith("IRE", StringComparison.Ordinal),
                source.Generation == 5 ? Gen5Randomizer.IsMovableItem : Gen4Randomizer.IsMovableItem, null);
        var edits = new Dictionary<string, int>();
        int Pick(string key, int count) => Gen5Randomizer.Index(options.Seed, key, count);
        IReadOnlyDictionary<int, Dictionary<string, int>> Table(NdsSection s) =>
            read(s).GroupBy(c => c.Entry).ToDictionary(g => g.Key, g => g.ToDictionary(c => c.Local, c => c.Value));
        void Set(int entry, string local, int value, IReadOnlyDictionary<int, Dictionary<string, int>> table)
        {
            if (table[entry][local] != value)
                edits[entry + ":" + local] = value;
        }
        int[] types = source.UsableTypes.ToArray();
        switch (section)
        {
            case NdsSection.Pokemon:
            {
                var pokemon = Table(NdsSection.Pokemon);
                var parents = Parents(Table(NdsSection.Evolutions));
                int abilityMax = source.AbilityNames.Count - 1;
                int[] abilities = Enumerable.Range(1, Math.Max(0, abilityMax)).Where(a => source.IsNamed(source.AbilityNames, a) && !source.IsBoundAbility(a)).Where(a => !BannedAbilities.Contains(a) || a == WonderGuard && options.AllowWonderGuard)
                    .Where(a => !(options.BanTrapAbilities && a is ShadowTag or ArenaTrap))
                    .Where(a => !(options.BanNegativeAbilities && NegativeAbilities.Contains(a)) && !(options.BanWeakAbilities && WeakAbilities.Contains(a))).ToArray();
                var newTypes = new Dictionary<int, (int, int)>();
                var newAbilities = new Dictionary<int, int[]>();
                // Families in evolution order, so evolved species can copy what their pre-evolution got.
                foreach (int species in EvolutionOrder(pokemon.Keys, parents))
                {
                    var row = pokemon[species];
                    if (!options.InScope(species))
                        continue;
                    if (options.Stats != NdsStatsMode.Keep)
                    {
                        int[] stats = Enumerable.Range(0, 6).Select(i => row["Stat" + i]).ToArray();
                        int[] result = options.Stats switch
                        {
                            NdsStatsMode.Shuffle => ShuffleStats(stats, species, Pick),
                            NdsStatsMode.Vary => stats.Select((v, i) => Math.Clamp((int)Math.Round(v * (1 + (Pick($"vary/{species}/{i}", 2 * options.StatDeviation + 1) - options.StatDeviation) / 100.0)), 1, 255)).ToArray(),
                            _ => RandomStats(stats, species, Pick),
                        };
                        for (int i = 0; i < 6; i++)
                            Set(species, "Stat" + i, result[i], pokemon);
                    }
                    int? parent = options.FollowEvolutions && parents.TryGetValue(species, out int p) && pokemon.ContainsKey(p) ? p : null;
                    if (options.Types)
                    {
                        (int t1, int t2) = parent is { } from && newTypes.TryGetValue(from, out var inherited) ? inherited
                            : parent is { } kept ? (pokemon[kept]["Type1"], pokemon[kept]["Type2"]) : RandomTypes(species, types, Pick, options.SingleTypePercent);
                        newTypes[species] = (t1, t2);
                        Set(species, "Type1", t1, pokemon);
                        Set(species, "Type2", t2, pokemon);
                    }
                    if (options.Abilities && abilities.Length > 0)
                    {
                        int slots = row.Keys.Count(k => k.StartsWith("Ability", StringComparison.Ordinal));
                        int[] chosen = parent is { } from && newAbilities.TryGetValue(from, out var inherited) ? inherited
                            : Enumerable.Range(1, slots).Select(i => abilities[Pick($"ability/{species}/{i}", abilities.Length)]).ToArray();
                        newAbilities[species] = chosen;
                        for (int i = 1; i <= slots; i++)
                            // Empty slots stay empty; a second slot repeats the first when it would match it anyway.
                            if (row["Ability" + i] != 0)
                                Set(species, "Ability" + i, i == 2 && chosen[1] == chosen[0] ? chosen[0] : chosen[i - 1], pokemon);
                        if (options.EnsureTwoAbilities && (row["Ability2"] == 0 || chosen[1] == chosen[0]) && abilities.Length > 1)
                        {
                            int at = Array.IndexOf(abilities, chosen[0]);
                            Set(species, "Ability2", chosen[1] != chosen[0] ? chosen[1] : abilities[(at + 1) % abilities.Length], pokemon);
                        }
                    }
                    else if (options.EnsureTwoAbilities && abilities.Length > 1 && (row["Ability2"] == 0 || row["Ability2"] == row["Ability1"]))
                    {
                        // The family shares the second ability it lacked.
                        int root = species;
                        while (options.FollowEvolutions && parents.TryGetValue(root, out int from) && pokemon.ContainsKey(from) && from < root)
                            root = from;
                        int second = abilities[Pick($"second/{root}", abilities.Length)];
                        Set(species, "Ability2", second != row["Ability1"] ? second : abilities[(Array.IndexOf(abilities, second) + 1) % abilities.Length], pokemon);
                    }
                    if (options.MinCatchRate > 0 && row["CatchRate"] < options.MinCatchRate)
                        Set(species, "CatchRate", Math.Min(255, options.MinCatchRate), pokemon);
                    if (options.SetCatchRate > 0)
                        Set(species, "CatchRate", Math.Min(255, options.SetCatchRate), pokemon);
                    if (options.StandardizeGrowth)
                        Set(species, "Growth", source.Species.IsLegendary(species) && !options.GrowthForAll ? 5 : options.GrowthRate, pokemon);
                    // Half of the slots stay empty, as in the games, so wild Pokémon do not all hold something.
                    for (int i = 1; options.WildHeldItems && row.ContainsKey("Item" + i); i++)
                        Set(species, "Item" + i, Pick($"wilditem/{species}/{i}", 2) == 0 ? 0 : NdsTrainerTools.HeldItemIds[Pick($"wilditem/{species}/{i}/id", NdsTrainerTools.HeldItemIds.Count)], pokemon);
                }
                break;
            }
            case NdsSection.Moves:
            {
                var moves = Table(NdsSection.Moves);
                foreach (var (move, row) in moves)
                {
                    if (move == Struggle || !options.InScope(move))
                        continue;
                    if (options.MovePower && row["Power"] > 1)
                        Set(move, "Power", 20 + 5 * Pick($"power/{move}", 27), moves);
                    if (options.MoveAccuracy && row["Accuracy"] is > 0 and <= 100)
                        Set(move, "Accuracy", 50 + 5 * Pick($"accuracy/{move}", 11), moves);
                    if (options.MovePp)
                        Set(move, "PP", 5 * (1 + Pick($"pp/{move}", 8)), moves);
                    // Gen4's "???" type (Curse) stays.
                    if (options.MoveTypes && types.Contains(row["Type"]))
                        Set(move, "Type", types[Pick($"type/{move}", types.Length)], moves);
                    if (options.MoveCategories && row["Category"] != source.StatusCategory && Pick($"category/{move}", 2) == 0)
                        Set(move, "Category", Enumerable.Range(0, 3).First(c => c != source.StatusCategory && c != row["Category"]), moves);
                }
                break;
            }
            case NdsSection.Learnsets when options.Learnsets != NdsLearnsetMode.Keep:
            {
                var sets = Table(NdsSection.Learnsets);
                var pokemon = Table(NdsSection.Pokemon);
                var moves = Table(NdsSection.Moves);
                var excluded = Excluded(source, options);
                NdsMovePower.Validate(options.PowerCaps ?? []);
                foreach (var (species, row) in sets)
                {
                    if (!options.InScope(species))
                        continue;
                    int count = row.Keys.Count(k => k.EndsWith(".Move", StringComparison.Ordinal));
                    var chosen = RandomMoves(species, count, "learn", options.Learnsets, firstDamaging: true, pokemon, moves, options.SameTypePercent, Pick, excluded, options.GoodDamagingPercent);
                    // 3DS LearnsetRandomizer: levels spread from 1 up to the chosen level, then the first four at level 1.
                    var levels = Enumerable.Range(0, count).Select(i => options.StartWithFour && i < 4 ? 1
                        : options.SpreadLevelsTo > 0 ? Math.Max(1, i * options.SpreadLevelsTo / count) : row["M" + i + ".Level"]).ToArray();
                    if (options.Learnsets == NdsLearnsetMode.Random)
                        ByPower(species, chosen, levels, pokemon, moves, excluded);
                    for (int i = 0; i < count; i++)
                    {
                        Set(species, "M" + i + ".Move", chosen[i], sets);
                        Set(species, "M" + i + ".Level", levels[i], sets);
                    }
                }
                break;
            }
            case NdsSection.EggMoves when options.EggMoves != NdsLearnsetMode.Keep:
            {
                var eggs = Table(NdsSection.EggMoves);
                var pokemon = Table(NdsSection.Pokemon);
                var moves = Table(NdsSection.Moves);
                foreach (var (species, row) in eggs)
                {
                    if (!options.InScope(species))
                        continue;
                    var chosen = RandomMoves(species, row.Count, "egg", options.EggMoves, firstDamaging: false, pokemon, moves, options.SameTypePercent, Pick, Excluded(source, options), options.GoodDamagingPercent);
                    for (int i = 0; i < row.Count; i++)
                        Set(species, "E" + i, chosen[i], eggs);
                }
                break;
            }
            case NdsSection.Tutors when options.Tutors != NdsMachineMode.Keep:
            {
                var compat = Table(NdsSection.Tutors);
                var pokemon = Table(NdsSection.Pokemon);
                var moves = Table(NdsSection.Moves);
                var tutors = source.TutorMoves();
                int MoveType(int tutor) => tutor < tutors.Count && moves.TryGetValue(tutors[tutor], out var m) ? m["Type"] : -1;
                foreach (var (species, row) in compat)
                {
                    if (!options.InScope(species))
                        continue;
                    var own = pokemon.TryGetValue(species, out var p) ? new[] { p["Type1"], p["Type2"] } : [];
                    foreach (string local in row.Keys)
                    {
                        int tutor = int.Parse(local[1..]);
                        int value = options.Tutors switch
                        {
                            NdsMachineMode.Full => 1,
                            NdsMachineMode.TypeBased when own.Contains(MoveType(tutor)) => 1,
                            NdsMachineMode.TypeBased when MoveType(tutor) == 0 => Pick($"tutor/{species}/{tutor}", 100) < 75 ? 1 : 0,
                            _ => Pick($"tutor/{species}/{tutor}", 100) < options.TutorPercent ? 1 : 0,
                        };
                        Set(species, local, value, compat);
                    }
                }
                break;
            }
            case NdsSection.MoveLists when options.RandomTmMoves || options.RandomTutorMoves:
            {
                var lists = Table(NdsSection.MoveLists);
                var moves = Table(NdsSection.Moves);
                bool Randomized(int entry, int move) => (entry == 0 ? options.RandomTmMoves : options.RandomTutorMoves) && options.InScope(entry)
                    && !(options.KeepFieldMoves && FieldMoves.Contains(move));
                // No move is taught twice: what stays (HMs, kept TMs and tutors) is taken first.
                var used = new HashSet<int>(source.MachineMoves.Skip(source.TmCount)) { Struggle };
                foreach (var (entry, row) in lists)
                    foreach (int move in row.Values.Where(m => !Randomized(entry, m)))
                        used.Add(move);
                foreach (var (entry, row) in lists.OrderBy(p => p.Key))
                    foreach (var (local, move) in row.OrderBy(p => int.Parse(string.Concat(p.Key.Where(char.IsDigit)))))
                    {
                        if (!Randomized(entry, move))
                            continue;
                        int[] free = moves.Keys.Where(m => !used.Contains(m) && !(options.ExcludeBrokenMoves && NdsMovePower.Broken.Contains(m))).Order().ToArray();
                        if (free.Length == 0)
                            break;
                        if (options.GoodMachinePercent > 0 && Pick($"good/{entry}/{local}", 100) < options.GoodMachinePercent
                            && free.Where(m => NdsMovePower.Good(m, moves[m]["Power"], moves[m]["Accuracy"])).ToArray() is { Length: > 0 } good)
                            free = good;
                        int chosen = free[Pick($"list/{entry}/{local}", free.Length)];
                        used.Add(chosen);
                        Set(entry, local, chosen, lists);
                    }
                break;
            }
            case NdsSection.Evolutions:
            {
                var evolutions = Table(NdsSection.Evolutions);
                var pokemon = Table(NdsSection.Pokemon);
                int Bst(int species) => pokemon.TryGetValue(species, out var row) ? Enumerable.Range(0, 6).Sum(i => row["Stat" + i]) : 0;
                var all = pokemon.Keys.Order().ToArray();
                var tree = options.RandomEvolutions && options.LimitsEvolutions ? new EvolutionTree(options, evolutions, pokemon, Pick) : null;
                foreach (var (species, row) in evolutions)
                {
                    if (!options.InScope(species))
                        continue;
                    if (options.EvolveEveryLevel)
                    {
                        // The first entry is the only one, whatever the species had.
                        var others = all.Where(s => s != species && (!options.EvolutionSameType || EvolutionTree.ShareType(pokemon, s, species))).ToArray();
                        if (others.Length == 0)
                            others = all.Where(s => s != species).ToArray();
                        Set(species, "E0.Method", source.LevelMethod, evolutions);
                        Set(species, "E0.Param", 1, evolutions);
                        Set(species, "E0.Species", others[Pick($"evo/{species}/every", others.Length)], evolutions);
                        for (int i = 1; row.ContainsKey("E" + i + ".Method"); i++)
                            foreach (string field in new[] { ".Method", ".Param", ".Species" })
                                Set(species, "E" + i + field, 0, evolutions);
                        continue;
                    }
                    for (int i = 0; row.ContainsKey("E" + i + ".Method"); i++)
                    {
                        int method = row["E" + i + ".Method"], target = row["E" + i + ".Species"];
                        if (method == 0 || target == 0)
                            continue;
                        string name = method < source.EvolutionMethods.Count ? source.EvolutionMethods[method] : "";
                        if (options.RemoveTimeEvolutions && name is "Amistad de día" or "Amistad de noche")
                            Set(species, "E" + i + ".Method", source.EvolutionMethods.ToList().IndexOf("Amistad"), evolutions);
                        if (options.RemoveTimeEvolutions && name is "Nivel con objeto de día" or "Nivel con objeto de noche")
                            Set(species, "E" + i + ".Method", source.EvolutionMethods.ToList().IndexOf("Usar objeto"), evolutions);
                        // Every "Nivel…" method uses its parameter as the level.
                        if (options.MaxEvolutionLevel > 0 && name.StartsWith("Nivel", StringComparison.Ordinal) && !name.StartsWith("Nivel con objeto", StringComparison.Ordinal)
                            && !name.StartsWith("Nivel en", StringComparison.Ordinal) && !name.StartsWith("Nivel junto", StringComparison.Ordinal) && row["E" + i + ".Param"] > options.MaxEvolutionLevel)
                            Set(species, "E" + i + ".Param", options.MaxEvolutionLevel, evolutions);
                        if (options.RemoveTradeEvolutions && source.IsTradeMethod(method))
                        {
                            Set(species, "E" + i + ".Method", source.LevelMethod, evolutions);
                            Set(species, "E" + i + ".Param", Math.Clamp(options.TradeEvolutionLevel, 1, 100), evolutions);
                        }
                        if (options.EasierEvolutions && Easier(name) is { } easier)
                        {
                            Set(species, "E" + i + ".Method", easier.Item > 0 ? source.EvolutionMethods.ToList().IndexOf("Usar objeto") : source.LevelMethod, evolutions);
                            Set(species, "E" + i + ".Param", easier.Item > 0 ? easier.Item : options.MaxEvolutionLevel > 0 ? Math.Min(35, options.MaxEvolutionLevel) : 35, evolutions);
                        }
                        if (tree is not null)
                            Set(species, "E" + i + ".Species", tree.Next(species, i, target), evolutions);
                        else if (options.RandomEvolutions)
                        {
                            int bst = Bst(target), tolerance = options.EvolutionBstTolerance > 0 ? Math.Max(1, bst * options.EvolutionBstTolerance / 100) : Math.Max(10, bst / 10);
                            int[] candidates;
                            while ((candidates = all.Where(s => s != species && s != target && Math.Abs(Bst(s) - bst) <= tolerance).ToArray()).Length < (options.EvolutionBstTolerance > 0 ? 1 : 5) && tolerance < 800)
                                tolerance += Math.Max(10, bst / 20);
                            if (candidates.Length > 0)
                                Set(species, "E" + i + ".Species", candidates[Pick($"evo/{species}/{i}", candidates.Length)], evolutions);
                        }
                    }
                }
                break;
            }
            case NdsSection.Statics when options.Statics != NdsStaticMode.Keep || options.StaticLevelPercent != 0:
            {
                var statics = Table(NdsSection.Statics);
                var pokemon = Table(NdsSection.Pokemon);
                int Bst(int species) => pokemon.TryGetValue(species, out var row) ? Enumerable.Range(0, 6).Sum(i => row["Stat" + i]) : 0;
                int[] all = pokemon.Keys.Order().ToArray();
                foreach (var (entry, row) in statics)
                {
                    if (!options.InScope(entry))
                        continue;
                    if (options.StaticLevelPercent != 0 && row.ContainsKey("Level"))
                        foreach (var (local, level) in row.Where(c => c.Key.StartsWith("Level", StringComparison.Ordinal)))
                            Set(entry, local, Math.Clamp((int)Math.Round(level * (100 + options.StaticLevelPercent) / 100.0), 1, 100), statics);
                    if (options.Statics == NdsStaticMode.Keep)
                        continue;
                    int species = row["Species"];
                    int[] candidates = options.Statics switch
                    {
                        NdsStaticMode.SwapLegendaries => all.Where(s => source.Species.IsLegendary(s) == source.Species.IsLegendary(species)).ToArray(),
                        NdsStaticMode.SimilarBst => all.Where(s => Math.Abs(Bst(s) - Bst(species)) <= Math.Max(30, Bst(species) / 10)).ToArray(),
                        _ => all,
                    };
                    if (options.Statics == NdsStaticMode.Random && (options.StaticGenerations != 0 || options.StaticBanGameLegends || options.StaticBanMythicals
                        || options.StaticSimilarBst || options.StaticLegendToLegend))
                    {
                        // 3DS filters: a legendary keeps a legendary when asked; otherwise generations, legendaries and similar BST.
                        bool Allowed(int s) => s >= 1 && (options.StaticGenerations == 0 || (options.StaticGenerations >> (source.Species.GenerationOf(s) - 1) & 1) == 1)
                            && !(options.StaticBanMythicals && source.Species.IsMythical(s)) && !(options.StaticBanGameLegends && source.Species.IsLegendary(s) && !source.Species.IsMythical(s));
                        var filtered = options.StaticLegendToLegend && source.Species.IsLegendary(species) ? all.Where(source.Species.IsLegendary).ToArray() : all.Where(Allowed).ToArray();
                        if (options.StaticSimilarBst && !(options.StaticLegendToLegend && source.Species.IsLegendary(species)))
                        {
                            int bst = Bst(species), tolerance = Math.Max(1, bst * options.StaticBstTolerance / 100);
                            var near = filtered.Where(s => Math.Abs(Bst(s) - bst) <= tolerance).ToArray();
                            filtered = near.Length > 0 ? near : filtered.OrderBy(s => Math.Abs(Bst(s) - bst)).Take(5).ToArray();
                        }
                        candidates = filtered;
                    }
                    if (options.StaticMaxBst > 0 && candidates.Where(s => Bst(s) <= options.StaticMaxBst).ToArray() is { Length: > 0 } limited)
                        candidates = limited;
                    if (candidates.Length > 0)
                        Set(entry, "Species", candidates[Pick($"static/{entry}", candidates.Length)], statics);
                }
                break;
            }
            case NdsSection.Trades:
            {
                var trades = Table(NdsSection.Trades);
                int[] ids = [.. source.Species.All];
                foreach (var (entry, row) in trades)
                {
                    if (!options.InScope(entry))
                        continue;
                    if (options.TradeGiven)
                        Set(entry, "Given", ids[Pick($"trade/{entry}/given", ids.Length)], trades);
                    if (options.TradeRequested && row["Requested"] > 0)
                        Set(entry, "Requested", ids[Pick($"trade/{entry}/requested", ids.Length)], trades);
                    if (options.TradeItems)
                        Set(entry, "Item", NdsTrainerTools.HeldItemIds[Pick($"trade/{entry}/item", NdsTrainerTools.HeldItemIds.Count)], trades);
                    for (int i = 0; options.TradeIvs && row.ContainsKey("Iv" + i); i++)
                        Set(entry, "Iv" + i, Pick($"trade/{entry}/iv/{i}", 32), trades);
                }
                break;
            }
            case NdsSection.Machines when options.Machines == NdsMachineMode.Keep && (options.MachineSanity || options.MachineFollowEvolutions):
                AddCompatibility(Table(NdsSection.Machines), source.MachineMoves, "B", options.MachineSanity, options.MachineFollowEvolutions);
                break;
            case NdsSection.Tutors when options.Tutors == NdsMachineMode.Keep && (options.TutorSanity || options.TutorFollowEvolutions):
                AddCompatibility(Table(NdsSection.Tutors), source.TutorMoves(), "T", options.TutorSanity, options.TutorFollowEvolutions);
                break;
            case NdsSection.Machines when options.Machines != NdsMachineMode.Keep:
            {
                var machines = Table(NdsSection.Machines);
                var pokemon = Table(NdsSection.Pokemon);
                var moves = Table(NdsSection.Moves);
                int MoveType(int bit) => bit < source.MachineMoves.Count && moves.TryGetValue(source.MachineMoves[bit], out var m) ? m["Type"] : -1;
                foreach (var (species, row) in machines)
                {
                    if (!options.InScope(species))
                        continue;
                    var own = pokemon.TryGetValue(species, out var p) ? new[] { p["Type1"], p["Type2"] } : [];
                    foreach (string local in row.Keys)
                    {
                        int bit = int.Parse(local[1..]);
                        bool hm = bit >= source.TmCount;
                        int value = options.Machines switch
                        {
                            NdsMachineMode.Full => 1,
                            _ when hm && options.KeepHms => row[local],
                            NdsMachineMode.TypeBased when own.Contains(MoveType(bit)) => 1,
                            // Normal moves are learnable by most species.
                            NdsMachineMode.TypeBased when MoveType(bit) == 0 => Pick($"tm/{species}/{bit}", 100) < 75 ? 1 : 0,
                            _ => Pick($"tm/{species}/{bit}", 100) < options.MachinePercent ? 1 : 0,
                        };
                        Set(species, local, value, machines);
                    }
                }
                break;
            }
        }
        return edits;

        // The 3DS level-up rules: attacks above the limit of their level change for one within it (same type, then a type of the
        // species, then any), and with the order on they are sorted again.
        void ByPower(int species, int[] chosen, int[] levels, IReadOnlyDictionary<int, Dictionary<string, int>> pokemon, IReadOnlyDictionary<int, Dictionary<string, int>> moves, IReadOnlySet<int> excluded)
        {
            int Power(int m) => moves.TryGetValue(m, out var move) ? move["Power"] : 0;
            bool Over(int m, int level) => NdsMovePower.Scalable(m, Power(m)) && NdsMovePower.Effective(m, Power(m)) > NdsMovePower.Cap(options.PowerCaps ?? [], level);
            if (options.OrderByPower)
                NdsMovePower.Order(chosen, Power);
            for (int pass = 0; options.PowerCaps is { Count: > 0 } && pass < 4; pass++)
            {
                bool replaced = false;
                for (int i = 0; i < chosen.Length; i++)
                {
                    if (!Over(chosen[i], levels[i]))
                        continue;
                    int type = moves[chosen[i]]["Type"];
                    int[] pool = moves.Keys.Where(m => m != Struggle && !excluded.Contains(m) && !chosen.Contains(m) && NdsMovePower.Scalable(m, Power(m)) && !Over(m, levels[i])).Order().ToArray();
                    if (pool.Length == 0)
                        continue;
                    int[] own = pokemon.TryGetValue(species, out var p) ? [p["Type1"], p["Type2"]] : [];
                    int[] same = pool.Where(m => moves[m]["Type"] == type).ToArray(), mine = pool.Where(m => own.Contains(moves[m]["Type"])).ToArray();
                    int[] from = same.Length > 0 ? same : mine.Length > 0 ? mine : pool;
                    chosen[i] = from[Pick($"cap/{species}/{i}/{pass}", from.Length)];
                    replaced = true;
                }
                if (!replaced || !options.OrderByPower)
                    break;
                NdsMovePower.Order(chosen, Power);
            }
        }

        // Sanity (moves learned by level) then Follow Evolutions (pre-evolution order, so a whole family inherits), only adding flags.
        void AddCompatibility(IReadOnlyDictionary<int, Dictionary<string, int>> table, IReadOnlyList<int> moves, string prefix, bool sanity, bool follow)
        {
            var current = table.ToDictionary(p => p.Key, p => new Dictionary<string, int>(p.Value));
            if (sanity)
            {
                var learnsets = Table(NdsSection.Learnsets);
                foreach (var (species, row) in current)
                {
                    if (!options.InScope(species) || !learnsets.TryGetValue(species, out var learn))
                        continue;
                    var learned = learn.Where(c => c.Key.EndsWith(".Move", StringComparison.Ordinal)).Select(c => c.Value).ToHashSet();
                    foreach (string local in row.Keys.ToArray())
                        if (row[local] == 0 && int.Parse(local[prefix.Length..]) is var i && i < moves.Count && learned.Contains(moves[i]))
                        {
                            row[local] = 1;
                            Set(species, local, 1, table);
                        }
                }
            }
            if (follow)
            {
                var parents = Parents(Table(NdsSection.Evolutions));
                foreach (int species in EvolutionOrder(current.Keys, parents))
                    if (options.InScope(species) && parents.TryGetValue(species, out int parent) && current.TryGetValue(parent, out var from))
                        foreach (var (local, value) in from)
                            if (value == 1 && current[species].TryGetValue(local, out int own) && own == 0)
                            {
                                current[species][local] = 1;
                                Set(species, local, 1, table);
                            }
            }
        }
    }

    // Moves for a learnset or egg move list: Metronome only, or random with a chance of sharing the species' type; several tries
    // avoid repeating a move in one list, and a learnset starts with a damaging move.
    // Moves left out of random level-up and egg moves: HM moves unless allowed, fixed-damage moves when asked.
    private static IReadOnlySet<int> Excluded(NdsDataSource source, NdsDataOptions options)
    {
        var excluded = new HashSet<int>();
        if (!options.AllowHmMoves)
            excluded.UnionWith(source.MachineMoves.Skip(source.TmCount));
        if (options.ExcludeFixedDamage)
            excluded.UnionWith([49, 82]);
        if (options.ExcludeBrokenMoves)
            excluded.UnionWith(NdsMovePower.Broken);
        return excluded;
    }

    // Leaf Stone for the Moss Rock and Dawn Stone for the Ice Rock (Eevee has both), level for the rest.
    private static (int Item, int Unused)? Easier(string method) => method switch
    {
        "Nivel junto a Roca Musgo" => (85, 0), "Nivel junto a Roca Hielo" => (109, 0),
        "Nivel en campo magnético" or "Con Pokémon en el equipo" or "Belleza" => (0, 0), _ => null,
    };

    // Random evolutions with limits (UPR-FVX EvolutionRandomizer). A limit gives way only when no species meets it: first the type, then the
    // strength, then the shared target. Loops and a fourth stage are never allowed when three stages are asked for.
    private sealed class EvolutionTree(NdsDataOptions options, IReadOnlyDictionary<int, Dictionary<string, int>> evolutions, IReadOnlyDictionary<int, Dictionary<string, int>> pokemon, Func<string, int, int> pick)
    {
        private readonly Dictionary<int, HashSet<int>> _to = [], _from = [];
        private readonly Dictionary<int, HashSet<int>> _original = evolutions.ToDictionary(e => e.Key,
            e => Enumerable.Range(0, 9).Where(i => e.Value.GetValueOrDefault("E" + i + ".Method") != 0).Select(i => e.Value.GetValueOrDefault("E" + i + ".Species")).Where(s => s > 0).ToHashSet());
        private readonly int[] _all = [.. pokemon.Keys.Order()];

        internal static bool ShareType(IReadOnlyDictionary<int, Dictionary<string, int>> pokemon, int a, int b) =>
            pokemon.TryGetValue(a, out var x) && pokemon.TryGetValue(b, out var y) && (x["Type1"] == y["Type1"] || x["Type1"] == y["Type2"] || x["Type2"] == y["Type1"] || x["Type2"] == y["Type2"]);

        private int Bst(int species) => pokemon.TryGetValue(species, out var row) ? Enumerable.Range(0, 6).Sum(i => row["Stat" + i]) : 0;
        private static IEnumerable<int> Of(Dictionary<int, HashSet<int>> links, int species) => links.TryGetValue(species, out var set) ? set : [];
        private int Before(int species) => Of(_from, species).Select(s => 1 + Before(s)).DefaultIfEmpty(0).Max();
        // A species still to be drawn counts the evolution it will get.
        private int After(int species) => _to.ContainsKey(species) ? Of(_to, species).Select(s => 1 + After(s)).DefaultIfEmpty(0).Max() : _original.TryGetValue(species, out var o) && o.Count > 0 && options.InScope(species) ? 1 : 0;
        private bool Reaches(int from, int target) => from == target || Of(_to, from).Any(s => Reaches(s, target));

        internal int Next(int species, int slot, int target)
        {
            _to.TryAdd(species, []);
            int bst = Bst(target), own = Bst(species), before = Before(species);
            int tolerance = options.EvolutionBstTolerance > 0 ? Math.Max(1, bst * options.EvolutionBstTolerance / 100) : Math.Max(10, bst / 10);
            var possible = _all.Where(s => s != species && !_to[species].Contains(s) && !Reaches(s, species) && (!options.EvolutionThreeStages || before + 1 + After(s) <= 2)
                && !(options.EvolutionForceChange && _original.TryGetValue(species, out var o) && o.Contains(s))).ToArray();
            bool Type(int s) => !options.EvolutionSameType || ShareType(pokemon, s, species);
            bool Grows(int s) => !options.EvolutionForceGrowth || Bst(s) > own;
            bool Free(int s) => !options.EvolutionNoConvergence || !Of(_from, s).Any();
            Func<int, bool>[] steps =
            [
                s => Type(s) && Grows(s) && Free(s) && Math.Abs(Bst(s) - bst) <= tolerance, s => Type(s) && Grows(s) && Free(s) && Math.Abs(Bst(s) - bst) <= tolerance * 2,
                s => Type(s) && Grows(s) && Free(s), s => Grows(s) && Free(s), Free, _ => true,
            ];
            var candidates = steps.Select(step => possible.Where(step).ToArray()).FirstOrDefault(c => c.Length > 0) ?? [];
            if (candidates.Length == 0)
                return target;
            int chosen = candidates[pick($"evo/{species}/{slot}", candidates.Length)];
            _to[species].Add(chosen);
            if (!_from.TryGetValue(chosen, out var origins))
                _from[chosen] = origins = [];
            origins.Add(species);
            return chosen;
        }
    }

    private static int[] RandomMoves(int species, int count, string tag, NdsLearnsetMode mode, bool firstDamaging, IReadOnlyDictionary<int, Dictionary<string, int>> pokemon,
        IReadOnlyDictionary<int, Dictionary<string, int>> moves, int sameTypePercent, Func<string, int, int> pick, IReadOnlySet<int>? excluded = null, int goodPercent = 0)
    {
        if (mode == NdsLearnsetMode.Metronome)
            return Enumerable.Repeat(Metronome, count).ToArray();
        int[] pool = moves.Keys.Where(m => m != Struggle && excluded?.Contains(m) != true).Order().ToArray();
        int[] damaging = pool.Where(m => moves[m]["Power"] > 0).ToArray();
        var own = pokemon.TryGetValue(species, out var p) ? new[] { p["Type1"], p["Type2"] } : [];
        int[] stab = damaging.Where(m => own.Contains(moves[m]["Type"])).ToArray();
        var used = new HashSet<int>();
        var result = new int[count];
        for (int i = 0; i < count; i++)
        {
            int move = 0;
            for (int attempt = 0; attempt < 8 && (move == 0 || used.Contains(move)); attempt++)
            {
                string key = $"{tag}/{species}/{i}/{attempt}";
                bool sameType = stab.Length > 0 && pick(key + "/stab", 100) < sameTypePercent;
                int[] from = sameType ? stab : i == 0 && firstDamaging ? damaging : pool;
                if (goodPercent > 0 && pick($"{tag}/{species}/{i}/good", 100) < goodPercent
                    && (sameType ? stab : pool).Where(m => NdsMovePower.Good(m, moves[m]["Power"], moves[m]["Accuracy"])).ToArray() is { Length: > 0 } good)
                    from = good;
                move = from[pick(key, from.Length)];
            }
            used.Add(move);
            result[i] = move;
        }
        return result;
    }

    // Species → the species it evolves from (first one found), from the evolution table.
    private static Dictionary<int, int> Parents(IReadOnlyDictionary<int, Dictionary<string, int>> evolutions)
    {
        var parents = new Dictionary<int, int>();
        foreach (var (species, row) in evolutions.OrderBy(p => p.Key))
            for (int i = 0; row.ContainsKey("E" + i + ".Method"); i++)
                if (row["E" + i + ".Method"] != 0 && row["E" + i + ".Species"] is int target and > 0 && target != species)
                    parents.TryAdd(target, species);
        return parents;
    }

    // Pre-evolutions before their evolutions; species in a cycle (only possible after manual edits) come last in id order.
    private static IEnumerable<int> EvolutionOrder(IEnumerable<int> species, IReadOnlyDictionary<int, int> parents)
    {
        int Depth(int s)
        {
            int depth = 0;
            for (int current = s; parents.TryGetValue(current, out int parent) && depth < 8; current = parent)
                depth++;
            return depth;
        }
        return species.OrderBy(Depth).ThenBy(s => s);
    }

    private static int[] ShuffleStats(int[] stats, int species, Func<string, int, int> pick)
    {
        var result = (int[])stats.Clone();
        // Shedinja-style 1 HP stays on HP.
        int first = stats[0] == 1 ? 1 : 0;
        for (int i = 5; i > first; i--)
        {
            int j = first + pick($"shuffle/{species}/{i}", i - first + 1);
            (result[i], result[j]) = (result[j], result[i]);
        }
        return result;
    }

    private static int[] RandomStats(int[] stats, int species, Func<string, int, int> pick)
    {
        int first = stats[0] == 1 ? 1 : 0, total = stats.Skip(first).Sum();
        var weights = Enumerable.Range(0, 6).Select(i => i < first ? 0 : 50 + pick($"stat/{species}/{i}", 101)).ToArray();
        int sum = weights.Sum();
        var result = weights.Select((w, i) => i < first ? stats[i] : Math.Clamp((int)Math.Round((double)total * w / sum), 10, 255)).ToArray();
        // Rounding and clamping can move the total a little; give the difference back to stats that have room.
        for (int diff = total - result.Skip(first).Sum(), i = first, guard = 0; diff != 0 && guard < 6 * 256 * 2; i = i == 5 ? first : i + 1, guard++)
        {
            int step = Math.Sign(diff);
            if (result[i] + step is >= 10 and <= 255)
            {
                result[i] += step;
                diff -= step;
            }
        }
        return result;
    }

    private static (int, int) RandomTypes(int species, int[] types, Func<string, int, int> pick, int singlePercent = -1)
    {
        int first = types[pick($"type/{species}/1", types.Length)];
        // Half of the species keep a single type, as the originals roughly do (or the chosen chance).
        if (singlePercent < 0 ? pick($"type/{species}/dual", 2) == 0 : pick($"type/{species}/single", 100) < singlePercent)
            return (first, first);
        var others = types.Where(t => t != first).ToArray();
        return (first, others[pick($"type/{species}/2", others.Length)]);
    }
}
