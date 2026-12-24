#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using pk3DS.Core.CTR;
using pk3DS.Core.Structures;
using pk3DS.Core.Structures.PersonalInfo;

namespace pk3DS.Core;

/// <summary>
/// The last species, move, item and ability a project has. They are the constants of its game, except in an Ultra Sun/Ultra Moon
/// whose tables were enlarged (USUM Expansion and mods built on it), where they come from the tables themselves.
/// </summary>
public sealed class GameLimits
{
    private const string FamilyTable = "a/0/1/8";
    private const int OriginalItems = Legal.MaxItemID_7_USUM + 1;

    public int Species { get; private init; }
    public int Move { get; private init; }
    public int Item { get; private init; }
    public int Ability { get; private init; }
    /// <summary>The tables hold more species than the original game.</summary>
    public bool Expanded { get; private init; }
    /// <summary>Moves of the new range without data (no PP): names or placeholders that no draw may give. Empty in the original games.</summary>
    public IReadOnlySet<int> EmptyMoves { get; private init; } = new HashSet<int>();
    /// <summary>Abilities that no draw may give: those of the new range without a name or that no Pokémon of the project has, and those bound to their own species. Empty in the original games.</summary>
    public IReadOnlySet<int> UnusedAbilities { get; private init; } = new HashSet<int>();
    /// <summary>Species and form that the Mega Evolution table of an enlarged project leads to. Empty in the original games.</summary>
    public IReadOnlySet<(int Species, int Form)> MegaForms { get; private init; } = new HashSet<(int, int)>();
    /// <summary>Mega Stones of each species in the Mega Evolution table of an enlarged project. Empty in the original games.</summary>
    public IReadOnlyDictionary<int, int[]> MegaStones { get; private init; } = new Dictionary<int, int[]>();

    public static GameLimits Original(GameVersion version) => version switch
    {
        GameVersion.XY => new() { Species = Legal.MaxSpeciesID_6, Move = Legal.MaxMoveID_6_XY, Item = Legal.MaxItemID_6_XY, Ability = Legal.MaxAbilityID_6_XY },
        GameVersion.ORAS or GameVersion.ORASDEMO => new() { Species = Legal.MaxSpeciesID_6, Move = Legal.MaxMoveID_6_AO, Item = Legal.MaxItemID_6_AO, Ability = Legal.MaxAbilityID_6_AO },
        GameVersion.SM or GameVersion.SMDEMO => new() { Species = Legal.MaxSpeciesID_7_SM, Move = Legal.MaxMoveID_7_SM, Item = Legal.MaxItemID_7_SM, Ability = Legal.MaxAbilityID_7_SM },
        _ => new() { Species = Legal.MaxSpeciesID_7_USUM, Move = Legal.MaxMoveID_7_USUM, Item = Legal.MaxItemID_7_USUM, Ability = Legal.MaxAbilityID_7_USUM },
    };

    /// <summary>
    /// Limits of an extracted RomFS. <paramref name="config"/> must have its tables loaded. A project whose family table has the original
    /// size (or cannot be read) keeps the constants of its game; a larger one must agree with the alternate forms, names and data tables.
    /// </summary>
    /// <exception cref="InvalidDataException">The project has more species than the original, but its tables contradict each other.</exception>
    public static GameLimits Read(GameConfig config)
    {
        var original = Original(config.Version);
        if (!config.USUM || FamilySpecies(Path.Combine(config.RomFS, FamilyTable)) is not { } species || species <= original.Species)
            return original;

        var table = config.Personal.Table;
        int items = new GARC.MemGARC(File.ReadAllBytes(Path.Combine(config.RomFS, config.GetGARCFileName("item")))).FileCount;
        int forms = table.Select(p => p.FormStatsIndex).Where(i => i > 0).DefaultIfEmpty(0).Min();
        var problems = new List<string>();
        if (forms != species + 1)
            problems.Add($"las formas alternativas empiezan en la fila {forms}");
        if (config.GARCPersonal.FileCount - 1 != table.Length || table.Length <= species)
            problems.Add($"la tabla de Pokémon tiene {table.Length} filas");
        if (config.Learnsets.Length != table.Length || config.Evolutions.Length != table.Length)
            problems.Add($"hay {config.Learnsets.Length} filas de movimientos por nivel y {config.Evolutions.Length} de evolución para {table.Length} Pokémon");
        int Names(TextName name) => config.GetText(name).Length;
        if (Names(TextName.SpeciesNames) <= species)
            problems.Add($"solo hay {Names(TextName.SpeciesNames)} nombres de especies");
        if (config.Moves.Length <= original.Move || Names(TextName.MoveNames) < config.Moves.Length)
            problems.Add($"hay {config.Moves.Length} movimientos y {Names(TextName.MoveNames)} nombres");
        if (items < OriginalItems || Names(TextName.ItemNames) < items)
            problems.Add($"hay {items} objetos y {Names(TextName.ItemNames)} nombres");
        string[] abilities = config.GetText(TextName.AbilityNames);
        if (abilities.Length <= original.Ability)
            problems.Add($"solo hay {abilities.Length} nombres de habilidades");
        var megas = new GARC.MemGARC(File.ReadAllBytes(Path.Combine(config.RomFS, config.GetGARCFileName("megaevo")))).Files;
        if (megas.Length < table.Length)
            problems.Add($"hay {megas.Length} filas de megaevolución para {table.Length} Pokémon");
        if (problems.Count > 0)
            throw new InvalidDataException($"El juego está ampliado a {species} especies, pero sus tablas no coinciden: {string.Join("; ", problems)}. " +
                "Instala el mod completo sobre una extracción limpia, con todos sus archivos y de una sola versión.");

        // The highest ability in use may lack a name in some release: it is kept, and no draw gives it.
        var used = table.SelectMany(p => p.Abilities).ToHashSet();
        int ability = Math.Max(abilities.Length - 1, used.Max());
        bool Named(int id) => id < abilities.Length && abilities[id].Any(char.IsLetterOrDigit);
        var (megaForms, stones) = Megas(config, megas, species);
        return new()
        {
            Species = species, Move = config.Moves.Length - 1, Item = items - 1, Ability = ability, Expanded = true,
            EmptyMoves = Enumerable.Range(original.Move + 1, config.Moves.Length - 1 - original.Move).Where(m => config.Moves[m].PP == 0).ToHashSet(),
            UnusedAbilities = Enumerable.Range(original.Ability + 1, ability - original.Ability).Where(a => !used.Contains(a) || !Named(a)).Concat(ExpandedSpecies.BoundAbilities).ToHashSet(),
            MegaForms = megaForms, MegaStones = stones,
        };
    }

    /// <summary>Records of 8 bytes (form, method, argument, reserved), one file per row of the Pokémon table; method 1 is a Mega Stone.</summary>
    private static (HashSet<(int, int)> Forms, Dictionary<int, int[]> Stones) Megas(GameConfig config, byte[][] files, int species)
    {
        var owner = new Dictionary<int, int>();
        for (int s = 1; s <= species; s++)
        {
            owner[s] = s;
            for (int f = 1; f < config.Personal.Table[s].FormeCount; f++)
                owner.TryAdd(config.Personal.GetFormIndex(s, f), s);
        }
        var forms = new HashSet<(int, int)>();
        var stones = new Dictionary<int, int[]>();
        for (int row = 1; row < config.Personal.Table.Length; row++)
        {
            if (!owner.TryGetValue(row, out int s))
                continue;
            for (int at = 0; at + 8 <= files[row].Length; at += 8)
            {
                int form = BitConverter.ToUInt16(files[row], at), method = BitConverter.ToUInt16(files[row], at + 2), item = BitConverter.ToUInt16(files[row], at + 4);
                if (method == 0 || form == 0)
                    continue;
                forms.Add((s, form));
                if (method == 1 && row == s && item > 0) // the randomizer gives the stone to the base form
                    stones[s] = [.. stones.GetValueOrDefault(s, []), item];
            }
        }
        return (forms, stones);
    }

    /// <summary>Species of the breeding family table: one record each, from 0, and a last one with all of them joined. Null when it is not that table.</summary>
    public static int? FamilySpecies(string path)
    {
        if (!File.Exists(path))
            return null;
        byte[][] files;
        try { files = new GARC.MemGARC(File.ReadAllBytes(path)).Files; }
        catch (Exception ex) when (ex is FormatException or IndexOutOfRangeException or ArgumentException or EndOfStreamException) { return null; }
        return files.Length > 2 && files[..^1].All(f => f.Length == 2) && files[^1].Length == 2 * (files.Length - 1) ? files.Length - 2 : null;
    }
}
