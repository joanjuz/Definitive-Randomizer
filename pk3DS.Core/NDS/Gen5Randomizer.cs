#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text;

namespace pk3DS.Core.NDS;

public enum Gen5SpeciesMode { Keep, Random, SimilarBst, ProgressiveBst }

public enum Gen5StarterMode { Keep, Random, Custom }

/// <summary>
/// Shuffle keeps the set of items of the game; Random gives any ordinary item and Even deals them out so that none repeats before every
/// other has appeared (UPR). TMs, HMs and key items always stay in place.
/// </summary>
public enum Gen5ItemMode { Keep, Shuffle, Random, Even }

/// <summary>Types of random starters (UPR-FVX): any, Grass, Fire and Water in their places, three different main types, or one type for the three.</summary>
public enum Gen5StarterTypes { Any, GrassFireWater, Different, Same }

/// <summary>Species allowed for a level band in progressive mode. Defaults follow the Switch ranges as a design choice, not shared data.</summary>
/// <summary>Species strength allowed at a level band; <paramref name="FullRandom"/> allows any species there (3DS "Full Random").</summary>
public sealed record Gen5BstRange(int MinLevel, int MaxLevel, int MinBst, int MaxBst, bool FullRandom = false)
{
    public static IReadOnlyList<Gen5BstRange> Defaults { get; } = Array.AsReadOnly(new[]
    {
        new Gen5BstRange(1, 10, 180, 320), new(11, 20, 220, 380), new(21, 30, 280, 450),
        new(31, 40, 340, 520), new(41, 50, 400, 580), new(51, 100, 480, 680),
    });
}

public sealed record Gen5RandomizerOptions(uint Seed)
{
    public Gen5SpeciesMode Trainers { get; init; }
    public Gen5SpeciesMode Wild { get; init; }
    public Gen5StarterMode Starters { get; init; }
    /// <summary>Three distinct species (Grass, Fire and Water slots, in that order) for <see cref="Gen5StarterMode.Custom"/>.</summary>
    public IReadOnlyList<int>? CustomStarters { get; init; }
    /// <summary>Item the Diamond/Platinum starter comes with (null keeps it); <see cref="RandomStarterItem"/> picks a random held item instead.</summary>
    public int? StarterItem { get; init; }
    public bool RandomStarterItem { get; init; }
    /// <summary>
    /// Random starters start a three-stage line (they evolve twice), as the 3DS "Iniciales básicos" option. The lines come
    /// from this game's evolution table, so randomized evolutions and romhacks are followed.
    /// </summary>
    public bool ThreeStageStarters { get; init; }
    public Gen5ItemMode FieldItems { get; init; }
    public Gen5ItemMode Shops { get; init; }
    public IReadOnlyList<Gen5BstRange> BstRanges { get; init; } = Gen5BstRange.Defaults;
    /// <summary>
    /// Entries to change, in the numbering of <see cref="NdsCell.Entry"/>: trainer ids, encounter areas, field item positions or
    /// shop numbers. Null changes every entry; others keep their values (items and shops shuffle only among the chosen ones).
    /// </summary>
    public IReadOnlySet<int>? Scope { get; init; }
    internal bool InScope(int entry) => Scope is null || Scope.Contains(entry);
    /// <summary>Each trainer gets one random type and its new team is drawn from species of that type (UPR-ZX type themed).</summary>
    public bool TypeThemedTrainers { get; init; }
    /// <summary>Trainer Pokémon at or above this level become their final evolution (0 = off).</summary>
    public int ForceFullyEvolvedLevel { get; init; }
    /// <summary>Trainer levels change by this percentage, between 1 and 100 (0 = off).</summary>
    public int TrainerLevelPercent { get; init; }
    /// <summary>The same original wild species becomes the same new species everywhere, not only within one area.</summary>
    public bool WildGlobalMapping { get; init; }
    /// <summary>Wild levels change by this percentage, between 1 and 100 (0 = off).</summary>
    public int WildLevelPercent { get; init; }
    /// <summary>Legendary and mythical species are never chosen for trainers, wild slots or random starters.</summary>
    public bool BanLegendaries { get; init; }
    /// <summary>Legendaries that are not mythical (3DS "Game Legends" / "Incluir legendarios" off).</summary>
    public bool BanGameLegends { get; init; }
    /// <summary>Mythical species (3DS "Event Legends" / "Incluir legendarios de evento" off).</summary>
    public bool BanMythicals { get; init; }
    /// <summary>Generations new species may come from: bit g-1 for generation g (0 = every generation).</summary>
    public int Generations { get; init; }
    /// <summary>
    /// "BST similar" tolerance in percent of the original BST (0 = the automatic one: 10 %, widened until five species qualify).
    /// </summary>
    public int BstTolerance { get; init; }
    /// <summary>When no species is within <see cref="BstTolerance"/>: the closest BST instead of widening the range.</summary>
    public bool ClosestBst { get; init; }
    /// <summary>Different original species of one wild table get different new species where possible (not with the global mapping).</summary>
    public bool UniqueWildPerTable { get; init; }
    /// <summary>Wild levels change by this many levels, after <see cref="WildLevelPercent"/>.</summary>
    public int WildLevelFlat { get; init; }
    // ---- Options added from Universal Pokémon Randomizer FVX. All are off by default, so an older recipe keeps its result. ----
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public Gen5StarterTypes StarterTypes { get; init; }
    /// <summary>Random starters have a single type, and a base stat total between these limits (0 = none).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool StarterSingleType { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int StarterMinBst { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int StarterMaxBst { get; init; }
    /// <summary><see cref="TypeThemedTrainers"/> only for gym leaders, Elite Four, rivals and other important trainers.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ThemeOnlyImportant { get; init; }
    /// <summary>A team does not repeat a species, nor (<see cref="DiverseTypes"/>) share types while other species qualify.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool NoRepeatedTrainerSpecies { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool DiverseTypes { get; init; }
    /// <summary>Trainers only use species found in the wild of the ROM as it is when they are drawn.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool LocalTrainers { get; init; }
    /// <summary>Every allowed species is used by some trainer before any repeats (UPR "even distribution").</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool EvenTrainers { get; init; }
    /// <summary>The strongest Pokémon of each Elite Four member and the Champion, this many, appear in no other team (0 = off).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int EliteUnique { get; init; }
    /// <summary>The rival keeps the starter the player did not choose, evolved as far as the original one was.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool RivalKeepsStarter { get; init; }
    /// <summary>Nobody has a species with Wonder Guard below level 20.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool NoEarlyWonderGuard { get; init; }
    /// <summary>Every allowed species appears in the wild before any repeats (UPR "catch 'em all"), and each wild table keeps to one type.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool CatchEmAll { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool WildTypeThemes { get; init; }
    /// <summary>Which wild slots share the replacement of a species; <see cref="WildSplitMethods"/> keeps land, water and fishing apart.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public NdsWildArea WildArea { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool WildSplitMethods { get; init; }
    /// <summary>A wild species whose level is too low for its evolution is the one before it.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool NoEarlyWildEvolutions { get; init; }
    /// <summary>Brilliant Diamond and Shining Pearl only: how many different teams (2 to 4) gym leaders, Elite Four and rivals have; the game takes one in each battle.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int TeamVariants { get; init; }
    /// <summary>The extra teams of <see cref="TeamVariants"/> have a style each: the second one offensive, the third one defensive and the fourth one of rain.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool TeamStyles { get; init; }
    /// <summary>What random items leave out: the useless ones, what every mart sells, and the ones worth too much for a shop (UPR-FVX lists).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool BanBadItems { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool BanRegularShopItems { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool BanOverpoweredShopItems { get; init; }
    /// <summary>Lucky Egg never appears; nor do the items only collectors buy in Gen5 (relics, Balm Mushroom, rare berries…).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool BanLuckyEgg { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool BanCollectorItems { get; init; }
    /// <summary>The only items a random field or shop may have, from a template; null: every one the game can place.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<int>? ItemPool { get; init; }
    /// <summary>Random shops always sell every evolution item, and every battle item (X Attack…).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ShopEvolutionItems { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ShopBattleItems { get; init; }
    /// <summary>Species of the open game, set by each randomizer (never part of a recipe).</summary>
    [JsonIgnore] internal NdsSpeciesSet Species { get; init; } = NdsSpeciesSet.Gen5;
    internal bool Allowed(int species) => Species.Exists(species) && !(BanLegendaries && Species.IsLegendary(species))
        && !(BanMythicals && Species.IsMythical(species)) && !(BanGameLegends && Species.IsLegendary(species) && !Species.IsMythical(species))
        && (Generations == 0 || (Generations >> (Species.GenerationOf(species) - 1) & 1) == 1);
    internal bool AdjustsTrainers => TrainerLevelPercent != 0 || ForceFullyEvolvedLevel > 0;
}

public sealed record Gen5Change(string Location, string Field, int Before, int After);

/// <summary>Species choice for one slot: mode, slot key, original species, level, and optionally which species are allowed.</summary>
public delegate int SpeciesPick(Gen5SpeciesMode mode, string key, int original, int level, Func<int, bool>? allow = null);

public sealed record Gen5RandomizerResult(IReadOnlyDictionary<string, byte[]> Files, IReadOnlyList<Gen5Change> Changes,
    IReadOnlyDictionary<int, byte[]> Overlays)
{
    /// <summary>Overlays written BLZ-compressed again (too large to store uncompressed); others are written uncompressed.</summary>
    public IReadOnlySet<int> RecompressOverlays { get; init; } = new HashSet<int>();
    /// <summary>New decompressed ARM9 (Gen4 hidden items and shops), or null when it does not change.</summary>
    public byte[]? Arm9 { get; init; }
}

/// <summary>
/// Black/White trainer and wild species randomizer. Choices depend only on the seed and the slot, so a result is reproducible.
/// Output is a set of rebuilt NARCs keyed by ROM path; nothing is written until <see cref="Gen5Data.Export"/>.
/// </summary>
public static class Gen5Randomizer
{
    /// <summary>Species of the original games; a view of a ROM has its own in <see cref="Gen5Data.Species"/>.</summary>
    public const int MaxSpecies = 649;
    private const int SeasonLength = 232;
    private static readonly int[] SlotsPerType = [12, 12, 12, 5, 5, 5, 5];

    public static Gen5RandomizerResult Generate(Gen5Data data, Gen5RandomizerOptions options)
    {
        if (options.TeamVariants != 0)
            return Gen5Teams.Randomize(data, options);
        if (options.Trainers != Gen5SpeciesMode.Keep || options.AdjustsTrainers)
            options = options with { Scope = Gen5Teams.All(data, options.Scope) };
        options = options with { Species = data.Species };
        RejectUnavailable(data.Unavailable, options);
        if (options.StarterItem is not null || options.RandomStarterItem)
            throw new ArgumentException("Los juegos de quinta generación no dan el inicial con un objeto.", nameof(options));
        var stats = data.BaseStats();
        var Pick = SpeciesPicker(stats, data.Species.Max, options);
        var files = new Dictionary<string, byte[]>();
        var changes = new List<Gen5Change>();

        // One working copy per table, shared by every step, so steps that touch the same table do not overwrite each other.
        var working = new Dictionary<string, Narc>();
        Narc Work(string key) => working.TryGetValue(key, out var narc) ? narc : working[key] = data.CopyNarc(key);
        if (options.Trainers != Gen5SpeciesMode.Keep)
            RandomizeTrainers(data, options, Pick, Work, changes);
        if (options.Wild != Gen5SpeciesMode.Keep)
            RandomizeWild(data, options, Pick, Work, changes);
        var overlays = new Dictionary<int, byte[]>();
        if (options.Starters != Gen5StarterMode.Keep)
            SetStarters(data, options, stats, Work, overlays, changes);
        if (options.FieldItems != Gen5ItemMode.Keep)
            ShuffleFieldItems(data, options, Work, changes);
        if (options.Shops != Gen5ItemMode.Keep)
            ShuffleShops(data, options, Work, overlays, changes);
        foreach (var (key, narc) in working)
            files[data.PathOf(key)] = narc.Write();
        // Levels and forced evolutions work on the new tables as cells, the way manual edits do.
        if (options.AdjustsTrainers || options.WildLevelPercent != 0 || options.WildLevelFlat != 0)
            foreach (var (section, edits) in Adjustments(options, s => NdsCells.Read(data.WithDraft(files, overlays), s)))
            {
                var adjusted = NdsCells.Write(data.WithDraft(files, overlays), section, edits);
                foreach (var (path, bytes) in adjusted.Files)
                    files[path] = bytes;
                changes.AddRange(adjusted.Changes);
            }
        return new Gen5RandomizerResult(files, changes, overlays)
        {
            RecompressOverlays = overlays.Keys.Where(id => id == data.Profile.ShopOverlay
                || (id == data.Profile.StarterCryOverlay && data.Profile.RecompressStarterCryOverlay)).ToHashSet(),
        };
    }

    /// <summary>Dry run of the starter changes with the original starters, to know before randomizing whether a romhack supports them.</summary>
    public static string? StartersProblem(Gen5Data data)
    {
        try
        {
            Generate(data, new Gen5RandomizerOptions(0) { Starters = Gen5StarterMode.Custom, CustomStarters = [.. data.Starters()] });
            return null;
        }
        catch (InvalidDataException ex)
        {
            return ex.Message;
        }
    }

    /// <summary>Romhacks whose code changed cannot use the options that patch it; asking for one rejects the whole run.</summary>
    internal static void RejectUnavailable(IReadOnlyDictionary<string, string> unavailable, Gen5RandomizerOptions options)
    {
        foreach (var (feature, used) in new[] { (Gen5Feature.Starters, options.Starters != Gen5StarterMode.Keep), (Gen5Feature.Shops, options.Shops != Gen5ItemMode.Keep) })
            if (used && unavailable.TryGetValue(feature, out string? reason))
                throw new ArgumentException($"{feature}: no disponible en esta ROM ({reason}).", nameof(options));
        if (options.TeamVariants != 0 || options.TeamStyles)
            throw new ArgumentException("Este juego no admite esa opción de equipos por entrenador.", nameof(options));
        if (options.WildArea == NdsWildArea.Place)
            throw new ArgumentException("Las tablas de este juego no dicen el nombre de cada zona: elige el reemplazo por mapa.", nameof(options));
    }

    /// <summary>
    /// Species choice shared by the Gen4 and Gen5 randomizers: (mode, slot key, original species, level) → new species among 1..<paramref name="maxSpecies"/>.
    /// </summary>
    /// <summary>
    /// Level and evolution adjustments as cell edits per section: trainer levels by percent and forced final evolutions from a
    /// level on, and wild levels by percent. Only entries in the options' scope change.
    /// </summary>
    internal static IEnumerable<(NdsSection Section, Dictionary<string, int> Edits)> Adjustments(Gen5RandomizerOptions options,
        Func<NdsSection, IReadOnlyList<NdsCell>> read)
    {
        int Scale(int level, int percent) => Math.Clamp((int)Math.Round(level * (100 + percent) / 100.0), 1, 100);
        {
            if (options.AdjustsTrainers)
            {
                var cells = read(NdsSection.Trainers).Where(c => options.InScope(c.Entry)).ToArray();
                var finals = options.ForceFullyEvolvedLevel > 0 ? FinalEvolutions(read(NdsSection.Evolutions), options.Seed) : null;
                var edits = new Dictionary<string, int>();
                foreach (var cell in cells.Where(c => c.Local.EndsWith(".Level", StringComparison.Ordinal)))
                {
                    int level = options.TrainerLevelPercent != 0 ? Scale(cell.Value, options.TrainerLevelPercent) : cell.Value;
                    if (level != cell.Value)
                        edits[cell.Key] = level;
                    if (finals is not null && level >= options.ForceFullyEvolvedLevel)
                    {
                        string speciesKey = cell.Entry + ":" + cell.Local[..^".Level".Length] + ".Species";
                        var species = cells.FirstOrDefault(c => c.Key == speciesKey);
                        if (species is not null && finals.TryGetValue(species.Value, out int final) && final != species.Value && final <= species.Max)
                            edits[speciesKey] = final;
                    }
                }
                if (edits.Count > 0)
                    yield return (NdsSection.Trainers, edits);
            }
        }
        if (options.WildLevelPercent != 0 || options.WildLevelFlat != 0)
        {
            var edits = read(NdsSection.Encounters).Where(c => options.InScope(c.Entry) && c.Field.Contains("nivel", StringComparison.Ordinal))
                .Select(c => (c.Key, Value: Math.Clamp(Scale(c.Value, options.WildLevelPercent) + options.WildLevelFlat, 1, 100), c.Value)).Where(e => e.Item2 != e.Item3).ToDictionary(e => e.Key, e => e.Item2);
            if (edits.Count > 0)
                yield return (NdsSection.Encounters, edits);
        }
    }

    // Species → the species it evolves into, from the evolution table.
    internal static Dictionary<int, int[]> EvolutionTargets(IReadOnlyList<NdsCell> evolutions) => evolutions.GroupBy(c => c.Entry).ToDictionary(g => g.Key, g =>
    {
        var row = g.ToDictionary(c => c.Local, c => c.Value);
        return Enumerable.Range(0, 9).Where(i => row.GetValueOrDefault("E" + i + ".Method") != 0 && row.GetValueOrDefault("E" + i + ".Species") > 0)
            .Select(i => row["E" + i + ".Species"]).Where(s => s != g.Key).Distinct().ToArray();
    });

    /// <summary>Species that start a three-stage line: nothing evolves into them and one of their evolutions evolves again.</summary>
    internal static int[] ThreeStageBasics(IReadOnlyList<NdsCell> evolutions, int maxSpecies, bool banLegendaries, NdsSpeciesSet species)
    {
        var next = EvolutionTargets(evolutions);
        var evolved = next.Values.SelectMany(t => t).ToHashSet();
        return next.Keys.Where(s => s >= 1 && s <= maxSpecies && !evolved.Contains(s) && !(banLegendaries && species.IsLegendary(s))
            && next[s].Any(t => next.TryGetValue(t, out var then) && then.Length > 0)).Order().ToArray();
    }

    /// <summary>
    /// Species allowed as random starters, or null for any species (the original behaviour, so old templates keep their result).
    /// </summary>
    internal static int[]? StarterPool(Gen5RandomizerOptions options, Func<IReadOnlyList<NdsCell>> evolutions, int maxSpecies, IReadOnlyList<Gen5BaseStats> stats)
    {
        if (options.StarterSingleType || options.StarterMinBst > 0 || options.StarterMaxBst > 0)
        {
            bool Fits(int s) => (!options.StarterSingleType || stats[s].Type1 == stats[s].Type2) && stats[s].Total >= options.StarterMinBst && (options.StarterMaxBst == 0 || stats[s].Total <= options.StarterMaxBst);
            var plain = options with { StarterSingleType = false, StarterMinBst = 0, StarterMaxBst = 0 };
            return (StarterPool(plain, evolutions, maxSpecies, stats) ?? Enumerable.Range(1, maxSpecies).Where(options.Species.Exists)).Where(Fits).ToArray();
        }
        if (options.ThreeStageStarters)
            return ThreeStageBasics(evolutions(), maxSpecies, options.BanLegendaries, options.Species).Where(options.Allowed).ToArray();
        bool filtered = options.BanLegendaries || options.BanGameLegends || options.BanMythicals || options.Generations != 0 || options.Species.Max > MaxSpecies;
        return filtered ? Enumerable.Range(1, maxSpecies).Where(options.Allowed).ToArray() : null;
    }

    /// <summary>Three distinct starters: from <paramref name="pool"/>, or from every species when it is null.</summary>
    internal static int[] PickStarters(uint seed, int maxSpecies, IReadOnlyList<int>? pool, Gen5StarterTypes types = Gen5StarterTypes.Any, IReadOnlyList<Gen5BaseStats>? stats = null, bool gen5 = true)
    {
        if (types != Gen5StarterTypes.Any && stats is not null)
        {
            int[] from = [.. pool ?? Enumerable.Range(1, maxSpecies)];
            bool Has(int s, int type) => stats[s].Type1 == type || stats[s].Type2 == type;
            int[] One(string key, IEnumerable<int> allowed, IEnumerable<int> before) =>
                allowed.Except(before).ToArray() is { Length: > 0 } c ? [c[Index(seed, key, c.Length)]] : throw new ArgumentException("No hay tres especies que cumplan las condiciones de los iniciales.");
            var chosen = new List<int>();
            if (types == Gen5StarterTypes.Same)
            {
                int[] possible = from.SelectMany(s => new[] { (int)stats[s].Type1, stats[s].Type2 }).Distinct().Order().Where(t => from.Count(s => Has(s, t)) >= 3).ToArray();
                if (possible.Length == 0)
                    throw new ArgumentException("No hay tres especies que cumplan las condiciones de los iniciales.");
                int type = possible[Index(seed, "starter/type", possible.Length)];
                for (int i = 0; i < 3; i++)
                    chosen.AddRange(One($"starter/same/{i}", from.Where(s => Has(s, type)), chosen));
            }
            else
                for (int i = 0; i < 3; i++)
                {
                    // Grass, Fire, Water in the internal order of each generation (Gen4 has "???" before Fire).
                    int wanted = (gen5 ? new[] { 11, 9, 10 } : [12, 10, 11])[i];
                    chosen.AddRange(types == Gen5StarterTypes.GrassFireWater ? One($"starter/type/{i}", from.Where(s => Has(s, wanted)), chosen)
                        : One($"starter/different/{i}", from.Where(s => chosen.All(c => stats[c].Type1 != stats[s].Type1)), chosen));
                }
            return [.. chosen];
        }
        if (pool is not null && pool.Distinct().Count() < 3)
            throw new ArgumentException("No hay tres especies que cumplan las condiciones de los iniciales.");
        var picked = new List<int>();
        for (int attempt = 0; picked.Count < 3; attempt++)
        {
            int species = pool is null ? Index(seed, $"starter/{attempt}", maxSpecies) + 1 : pool[Index(seed, $"starter/{attempt}", pool.Count)];
            if (!picked.Contains(species))
                picked.Add(species);
        }
        return [.. picked];
    }

    // Species → its last evolution (a random branch where a species evolves in several ways), from the evolution table.
    internal static Dictionary<int, int> FinalEvolutions(IReadOnlyList<NdsCell> evolutions, uint seed)
    {
        var next = EvolutionTargets(evolutions);
        var finals = new Dictionary<int, int>();
        foreach (int species in next.Keys)
        {
            int current = species;
            for (int depth = 0; depth < 4 && next.TryGetValue(current, out var targets) && targets.Length > 0; depth++)
                current = targets[Index(seed, $"final/{current}", targets.Length)];
            finals[species] = current;
        }
        return finals;
    }

    private static int[] ChosenStarters(Gen5Data data, Gen5RandomizerOptions options, IReadOnlyList<Gen5BaseStats> stats)
    {
        int[] chosen = options.Starters == Gen5StarterMode.Custom
            ? (options.CustomStarters ?? throw new ArgumentException("Faltan los iniciales personalizados.", nameof(options))).ToArray()
            : PickStarters(options.Seed, data.Species.Max, StarterPool(options, () => NdsCells.Read(data, NdsSection.Evolutions), data.Species.Max, stats), options.StarterTypes, stats);
        if (chosen.Length != 3 || chosen.Distinct().Count() != 3 || chosen.Any(s => !data.Species.Exists(s)))
            throw new ArgumentException($"Se necesitan tres iniciales distintos entre 1 y {data.Species.Max}.", nameof(options));
        return chosen;
    }

    internal static SpeciesPick SpeciesPicker(IReadOnlyList<Gen5BaseStats> stats, int maxSpecies, Gen5RandomizerOptions options)
    {
        foreach (var range in options.BstRanges)
            if (range.MinLevel < 1 || range.MaxLevel > 100 || range.MinLevel > range.MaxLevel || !range.FullRandom && (range.MinBst < 0 || range.MinBst > range.MaxBst))
                throw new ArgumentException("Rango de BST inválido.", nameof(options));
        if (stats.Count <= maxSpecies)
            throw new InvalidDataException($"La tabla de estadísticas no cubre las {maxSpecies} especies.");
        var pool = Enumerable.Range(1, maxSpecies).Where(options.Allowed).Select(s => (Species: s, Bst: stats[s].Total)).ToArray();
        if (pool.Length == 0)
            throw new ArgumentException("Ninguna especie cumple los filtros de generación y legendarios.", nameof(options));

        return (mode, key, original, level, allow) =>
        {
            var candidates = pool;
            if (mode == Gen5SpeciesMode.SimilarBst && options.BstTolerance > 0)
            {
                // The 3DS tolerance: a fixed percentage; with nobody inside, the closest BST or the automatic widening.
                int bst = stats[original].Total, tolerance = Math.Max(1, bst * options.BstTolerance / 100);
                candidates = pool.Where(p => Math.Abs(p.Bst - bst) <= tolerance).ToArray();
                if (candidates.Length == 0 && options.ClosestBst)
                {
                    int closest = pool.Min(p => Math.Abs(p.Bst - bst));
                    candidates = pool.Where(p => Math.Abs(p.Bst - bst) == closest).ToArray();
                }
                while (candidates.Length == 0)
                {
                    tolerance += Math.Max(1, bst / 20);
                    int limit = tolerance;
                    candidates = pool.Where(p => Math.Abs(p.Bst - bst) <= limit).ToArray();
                }
            }
            else if (mode == Gen5SpeciesMode.SimilarBst)
            {
                int bst = stats[original].Total, tolerance = Math.Max(1, bst / 10);
                // Widen until at least a few species qualify, so rare BSTs do not always map to themselves.
                while ((candidates = pool.Where(p => Math.Abs(p.Bst - bst) <= tolerance).ToArray()).Length < 5)
                    tolerance += Math.Max(1, bst / 20);
            }
            else if (mode == Gen5SpeciesMode.ProgressiveBst)
            {
                // The ranges end at 100; a few trainers of Boundless Black 2 go up to 103.
                int covered = Math.Min(level, 100);
                var range = options.BstRanges.FirstOrDefault(r => covered >= r.MinLevel && covered <= r.MaxLevel)
                    ?? throw new InvalidDataException("Ningún rango de BST cubre el nivel " + level + ".");
                candidates = range.FullRandom ? pool : pool.Where(p => p.Bst >= range.MinBst && p.Bst <= range.MaxBst).ToArray();
                if (candidates.Length == 0)
                    throw new InvalidDataException($"Ninguna especie tiene BST {range.MinBst}–{range.MaxBst} para el nivel {level}.");
            }
            if (allow is not null)
            {
                // The allowed species within the mode's candidates; if none qualify, the allowed ones regardless of strength.
                var allowed = candidates.Where(p => allow(p.Species)).ToArray();
                if (allowed.Length == 0)
                    allowed = pool.Where(p => allow(p.Species)).ToArray();
                if (allowed.Length > 0)
                    candidates = allowed;
            }
            return candidates[Index(options.Seed, key, candidates.Length)].Species;
        };
    }

    /// <summary>Type themes: a random type per trainer, from the types species actually have.</summary>
    internal static Func<int, bool>? Theme(Gen5RandomizerOptions options, IReadOnlyList<Gen5BaseStats> stats, int maxSpecies, int trainer, bool important = true)
    {
        if (!options.TypeThemedTrainers || !important && options.ThemeOnlyImportant)
            return null;
        int[] types = Enumerable.Range(1, Math.Min(maxSpecies, stats.Count - 1)).Where(options.Species.Exists).SelectMany(s => new[] { (int)stats[s].Type1, stats[s].Type2 }).Distinct().Order().ToArray();
        int type = types[Index(options.Seed, $"theme/{trainer}", types.Length)];
        return s => s < stats.Count && (stats[s].Type1 == type || stats[s].Type2 == type);
    }

    private static void RandomizeTrainers(Gen5Data data, Gen5RandomizerOptions options, SpeciesPick pick,
        Func<string, Narc> work, List<Gen5Change> changes)
    {
        var headers = work(Gen5Profile.TrainerData);
        var teams = work(Gen5Profile.TrainerPokemon);
        var stats = data.BaseStats();
        var teamRules = new NdsTeamRules(options, stats, data.Species.Max, s => NdsCells.Read(data, s), data.OriginalEvolutions, () => data.Unavailable.ContainsKey(Gen5Feature.Starters) ? null
            : (data.OriginalStarters(), options.Starters == Gen5StarterMode.Keep ? data.Starters() : ChosenStarters(data, options, stats)));
        RandomizeTeams(data.Trainers(), options, stats, data.Species.Max, pick, teamRules, headers, teams, changes);
    }

    /// <summary>New species for every team in scope, on trainer files with the Gen5 layout.</summary>
    internal static void RandomizeTeams(IReadOnlyList<Gen5Trainer> trainers, Gen5RandomizerOptions options, IReadOnlyList<Gen5BaseStats> stats, int maxSpecies, SpeciesPick pick,
        NdsTeamRules teamRules, Narc headers, Narc teams, List<Gen5Change> changes)
    {
        pick = NdsWildRules.EveryOnce(options.EvenTrainers, options, maxSpecies, pick);
        foreach (var trainer in teamRules.Order(trainers.Where(t => options.InScope(t.Id))))
        {
            string kind = NdsTrainerTools.Kind(trainer.ClassName, trainer.Name);
            var theme = Theme(options, stats, maxSpecies, trainer.Id, kind != "Normal");
            teamRules.Start(kind);
            string location = $"Entrenador {trainer.Id} · {trainer.Label}".TrimEnd();
            // New species cannot keep moves picked for the old one: drop custom moves so the game uses level-up moves.
            int flags = trainer.Flags & ~1;
            var team = new List<byte>();
            for (int slot = 0; slot < trainer.Team.Count; slot++)
            {
                var p = trainer.Team[slot];
                int species = teamRules.Pick(pick, options.Trainers, $"trainer/{trainer.Id}/{slot}", p.Species, p.Level, theme, trainer.Team);
                if (species != p.Species)
                    changes.Add(new Gen5Change($"{location} · Pokémon {slot + 1} · nivel {p.Level}", "Especie", p.Species, species));
                byte[] entry = new byte[8 + (trainer.HasItems ? 2 : 0)];
                entry[0] = (byte)p.Difficulty;
                entry[1] = (byte)((p.AbilitySlot << 4) | p.GenderFlag);
                BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(2), (ushort)p.Level);
                BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(4), (ushort)species);
                // Forms belong to the old species; form 0 always exists.
                BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(6), 0);
                if (trainer.HasItems)
                    BinaryPrimitives.WriteUInt16LittleEndian(entry.AsSpan(8), (ushort)p.HeldItem);
                team.AddRange(entry);
            }
            if (flags != trainer.Flags)
            {
                changes.Add(new Gen5Change(location, "Movimientos personalizados", 1, 0));
                headers.Files[trainer.Id] = (byte[])headers.Files[trainer.Id].Clone();
                headers.Files[trainer.Id][0] = (byte)flags;
            }
            // Keep any bytes after the team (padding in some entries) as they were.
            byte[] original = teams.Files[trainer.Id];
            int originalTeam = trainer.Team.Count * (8 + (trainer.HasItems ? 2 : 0) + (trainer.HasMoves ? 8 : 0));
            teams.Files[trainer.Id] = team.Concat(original.Skip(originalTeam)).ToArray();
        }
    }

    private static void RandomizeWild(Gen5Data data, Gen5RandomizerOptions options, SpeciesPick pick,
        Func<string, Narc> work, List<Gen5Change> changes)
    {
        var wild = work(Gen5Profile.WildPokemon);
        var wildPicker = new NdsWildPicker(options, data.BaseStats(), data.Species.Max, pick, () => NdsCells.Read(data, NdsSection.Evolutions));
        for (int file = 0; file < wild.Files.Count; file++)
        {
            byte[] table = (byte[])wild.Files[file].Clone();
            for (int season = 0; season < table.Length / SeasonLength; season++)
            {
                if (!options.InScope(file * 4 + season))
                    continue;
                int start = season * SeasonLength, slot = start + 8;
                for (int type = 0; type < SlotsPerType.Length; type++)
                {
                    bool used = table[start + type] != 0;
                    for (int i = 0; used && i < SlotsPerType[type]; i++)
                    {
                        int at = slot + i * 4;
                        ushort value = BinaryPrimitives.ReadUInt16LittleEndian(table.AsSpan(at));
                        int species = value & 0x7FF;
                        if (!data.Species.Exists(species))
                            continue;
                        // Same original species in one area maps to the same new species, keeping the area's rates.
                        int replacement = wildPicker.Pick($"{file}/{season}", $"wild/{file}/{season}/{type}/{species}", $"{file}", "", type < 3 ? "land" : type < 5 ? "water" : "fishing", species, table[at + 3]);
                        BinaryPrimitives.WriteUInt16LittleEndian(table.AsSpan(at), (ushort)replacement);
                        if (replacement != species)
                            changes.Add(new Gen5Change($"Encuentros {file} · estación {season + 1} · {Gen5EncounterArea.TypeNames[type]} · hueco {i + 1}", "Especie", species, replacement));
                    }
                    slot += SlotsPerType[type] * 4;
                }
            }
            wild.Files[file] = table;
        }
    }

    /// <summary>
    /// Picker for one wild table: with <see cref="Gen5RandomizerOptions.UniqueWildPerTable"/>, each original species keeps its
    /// replacement and new original species avoid the replacements already used in the table (when other species qualify).
    /// </summary>
    internal static SpeciesPick UniquePicker(Gen5RandomizerOptions options, SpeciesPick pick)
    {
        if (!options.UniqueWildPerTable || options.WildGlobalMapping)
            return pick;
        var chosen = new Dictionary<int, int>();
        return (mode, key, original, level, allow) =>
        {
            if (chosen.TryGetValue(original, out int known))
                return known;
            var used = chosen.Values.ToHashSet();
            int species = pick(mode, key, original, level, s => !used.Contains(s) && (allow is null || allow(s)));
            chosen[original] = species;
            return species;
        };
    }

    /// <summary>
    /// Starters across every place the game uses them: script positions, the Pokédex script fix, the selection-screen
    /// sprites and palettes, the cry table in overlay 223 and the type named in the selection text. Every guard runs before
    /// anything is returned, so an unexpected layout rejects the whole operation.
    /// </summary>
    private static void SetStarters(Gen5Data data, Gen5RandomizerOptions options, IReadOnlyList<Gen5BaseStats> stats,
        Func<string, Narc> work, Dictionary<int, byte[]> overlays, List<Gen5Change> changes)
    {
        int[] chosen = ChosenStarters(data, options, stats);
        var original = data.Starters();

        var scripts = work(Gen5Profile.Scripts);
        for (int i = 0; i < 3; i++)
            foreach (var (file, offset) in data.Profile.StarterOffsets[i])
                BinaryPrimitives.WriteUInt16LittleEndian(scripts.Files[file].AsSpan(offset), (ushort)chosen[i]);
        // The displaced instruction is replayed by the appended code (UPR-ZX bw1/bw2NewStarterScript, GPLv3).
        var profile = data.Profile;
        byte[] dex = scripts.Files[profile.PokedexGivenScript];
        byte[] originalDex = data.OriginalScript(profile.PokedexGivenScript);
        int at = Find(originalDex, [.. profile.PokedexSignature], "la firma del script del Pokédex");
        // A draft that already went through this patch keeps it; only the starter values change again.
        bool patchedBefore = dex.Length == originalDex.Length + profile.PokedexPatch.Count && dex[at] == profile.PokedexJump && dex[at + 1] == 0
            && BinaryPrimitives.ReadInt32LittleEndian(dex.AsSpan(at + 2)) == originalDex.Length - (at + 2 + 4);
        if (!patchedBefore)
        {
            if (!dex.AsSpan(at, profile.PokedexSignature.Count).SequenceEqual([.. profile.PokedexSignature]))
                throw new InvalidDataException("El script del Pokédex no es el original ni el ya parcheado.");
            byte[] patched = [.. dex, .. profile.PokedexPatch];
            patched[at] = profile.PokedexJump;
            patched[at + 1] = 0x00;
            BinaryPrimitives.WriteInt32LittleEndian(patched.AsSpan(at + 2), dex.Length - (at + 2 + 4));
            scripts.Files[profile.PokedexGivenScript] = patched;
        }

        var graphics = data.CopyNarc(Gen5Profile.PokemonGraphics);
        var selection = work(Gen5Profile.StarterGraphics);
        for (int i = 0; i < 3; i++)
        {
            byte[] palette = graphics.Files[profile.GraphicsOf(chosen[i]) + 18];
            byte[] sprite = Lz11(graphics.Files[profile.GraphicsOf(chosen[i])]);
            if (!palette.AsSpan(0, 4).SequenceEqual("RLCN"u8) || !sprite.AsSpan(0, 4).SequenceEqual("RGCN"u8) || sprite.Length != selection.Files[12 + i].Length)
                throw new InvalidDataException($"Los gráficos de la especie {chosen[i]} no tienen el formato de la pantalla de elección.");
            selection.Files[i * 2] = palette;
            selection.Files[12 + i] = sprite;
        }

        byte[] cries = data.StarterCryOverlay();
        int table = Find(cries, [.. profile.StarterCryPrefix], "la tabla de gritos de los iniciales") + profile.StarterCryPrefix.Count;
        for (int i = 0; i < 3; i++)
        {
            if (BinaryPrimitives.ReadUInt16LittleEndian(cries.AsSpan(table + i * 2)) != original[i])
                throw new InvalidDataException("La tabla de gritos de los iniciales no contiene los iniciales originales.");
            BinaryPrimitives.WriteUInt16LittleEndian(cries.AsSpan(table + i * 2), (ushort)chosen[i]);
        }
        overlays[profile.StarterCryOverlay] = cries;

        // Names come from a text variable; only the type is written into each selection line.
        var types = data.Text(profile.TypeNamesText);
        var story = work(Gen5Profile.TextStory);
        byte[] storyFile = story.Files[profile.StarterStoryText];
        var lines = Gen5Text.Read(storyFile);
        var edits = new Dictionary<int, string>();
        for (int i = 0; i < 3; i++)
        {
            int line = profile.StarterTypeLines[i];
            string before = types[stats[original[i]].Type1], after = types[stats[chosen[i]].Type1];
            // Types changed before the starters: the line still names the original one, the only type name it has.
            if (CountOf(lines[line], before) != 1 && types.Where(t => t.Length > 0 && CountOf(lines[line], t) == 1).Distinct().ToArray() is [var written])
                before = written;
            if (CountOf(lines[line], before) != 1)
                throw new InvalidDataException($"La línea de texto del inicial {i + 1} no contiene el tipo {before} una sola vez.");
            edits[line] = lines[line].Replace(before, after, StringComparison.Ordinal);
        }
        story.Files[profile.StarterStoryText] = Gen5Text.Replace(storyFile, edits);

        for (int i = 0; i < 3; i++)
            if (chosen[i] != original[i])
                changes.Add(new Gen5Change($"Inicial {i + 1}", "Especie", original[i], chosen[i]));
    }

    /// <summary>
    /// TMs, HMs and key items (ids read from Black's and White 2's own item names) never move; neither do unknown ids.
    /// Every sequel-only item from 621 on is a key item.
    /// </summary>
    public static bool IsMovableItem(int item) => item is >= 1 and <= 627
        && item is not (>= 120 and <= 133) and not (>= 328 and <= 425) and not (>= 428 and <= 503) and not (>= 505 and <= 536)
        and not 574 and not 578 and not 579 and not 616 and not 617 and not (>= 618 and <= 620) and not (>= 621);

    /// <summary>Items with a name: the lists have gaps the games call «???».</summary>
    private static Func<int, bool> ExistingItems(Gen5Data data)
    {
        var names = data.Text(data.Profile.ItemNamesText);
        return i => i < names.Count && names[i].Trim(' ', '-', '?').Length > 0;
    }

    private static void ShuffleFieldItems(Gen5Data data, Gen5RandomizerOptions options, Func<string, Narc> work, List<Gen5Change> changes)
    {
        var slots = data.FieldItems().Where((s, i) => IsMovableItem(s.Item) && options.InScope(i)).ToArray();
        int[] items = NdsItemPools.Field(options, 5, data.Profile.Sequel, slots.Select(s => s.Item).ToArray(), ExistingItems(data));
        var scripts = work(Gen5Profile.Scripts);
        for (int i = 0; i < slots.Length; i++)
        {
            var (file, offset, before) = slots[i];
            BinaryPrimitives.WriteUInt16LittleEndian(scripts.Files[file].AsSpan(offset), (ushort)items[i]);
            if (items[i] != before)
                changes.Add(new Gen5Change($"{(file == data.Profile.ItemBallScript ? "Objeto visible" : "Objeto oculto")} {i + 1}", "Objeto", before, items[i]));
        }
    }

    private static void ShuffleShops(Gen5Data data, Gen5RandomizerOptions options, Func<string, Narc> work, Dictionary<int, byte[]> overlays, List<Gen5Change> changes)
    {
        var profile = data.Profile;
        var shops = data.Shops();
        var slots = new List<(int Shop, int Index, int Item)>();
        for (int shop = 0; shop < shops.Count; shop++)
            if (!profile.FixedShops.Contains(shop) && options.InScope(shop))
                for (int i = 0; i < shops[shop].Count; i++)
                    if (IsMovableItem(shops[shop][i]))
                        slots.Add((shop, i, shops[shop][i]));
        int[] items = NdsItemPools.Shops(options, 5, data.Profile.Sequel, slots.Select(s => s.Item).ToArray(), slots.Select(s => s.Shop).ToArray(), ExistingItems(data));
        // Sequels keep one list per file of the shop NARC; Black/White keep them all in one overlay.
        byte[]? overlay = profile.ShopOverlay >= 0 ? data.ShopOverlay() : null;
        var narc = overlay is null ? work(Gen5Profile.ShopItems) : null;
        for (int i = 0; i < slots.Count; i++)
        {
            var (shop, index, before) = slots[i];
            var span = overlay is not null ? overlay.AsSpan(profile.ShopItemOffsets[shop] + index * 2) : narc!.Files[shop].AsSpan(index * 2);
            BinaryPrimitives.WriteUInt16LittleEndian(span, (ushort)items[i]);
            if (items[i] != before)
                changes.Add(new Gen5Change($"Tienda {shop} · producto {index + 1}", "Objeto", before, items[i]));
        }
        if (overlay is not null)
            overlays[profile.ShopOverlay] = overlay;
    }

    // Fisher-Yates with the same seeded index as every other choice.
    internal static int[] Shuffle(int[] values, uint seed, string key)
    {
        var result = (int[])values.Clone();
        for (int i = result.Length - 1; i > 0; i--)
        {
            int j = Index(seed, $"{key}/{i}", i + 1);
            (result[i], result[j]) = (result[j], result[i]);
        }
        return result;
    }

    private static int Find(byte[] data, byte[] pattern, string what)
    {
        int found = -1;
        for (int i = 0; i + pattern.Length <= data.Length; i++)
            if (data.AsSpan(i, pattern.Length).SequenceEqual(pattern))
            {
                if (found >= 0)
                    throw new InvalidDataException($"Se encontró más de una vez {what}.");
                found = i;
            }
        return found >= 0 ? found : throw new InvalidDataException($"No se encontró {what}.");
    }

    private static int CountOf(string text, string value)
    {
        int count = 0;
        for (int i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + value.Length, StringComparison.Ordinal))
            count++;
        return count;
    }

    private static byte[] Lz11(byte[] compressed)
    {
        using var input = new MemoryStream(compressed);
        using var output = new MemoryStream();
        pk3DS.Core.CTR.LZSS.Decompress(input, compressed.Length, output);
        return output.ToArray();
    }

    // Deterministic per (seed, slot key): adding or skipping other slots never shifts a choice.
    internal static int Index(uint seed, string key, int count)
    {
        ulong hash = 0xCBF29CE484222325;
        foreach (byte b in Encoding.UTF8.GetBytes(key))
            hash = (hash ^ b) * 0x100000001B3;
        ulong z = unchecked(hash ^ ((ulong)seed << 32) + 0x9E3779B97F4A7C15);
        z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9);
        z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EB);
        z ^= z >> 31;
        return (int)(z % (uint)count);
    }
}
