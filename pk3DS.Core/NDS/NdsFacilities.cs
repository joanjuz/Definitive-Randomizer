#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NDS;

/// <summary>
/// The trainers of a battle facility and the Pokémon they choose from, with the formats that the 3DS games kept: a trainer is its class, how many
/// Pokémon it can use and their numbers; a Pokémon is its species, four moves, the stats that share its effort points, nature, item and form.
/// </summary>
/// <param name="Names">Text file with the names of its trainers, or -1.</param>
/// <param name="FirstTrainer">Gen5 starts its lists with one that nobody uses, and it has no name.</param>
/// <param name="HasClass">The World Tournament gives the class somewhere else.</param>
public sealed record NdsFacility(string Name, string Trainers, string Pokemon, int Names, int FirstTrainer = 0, bool HasClass = true)
{
    internal const int Size = 16;

    public static IReadOnlyList<NdsFacility> Of(string gameCode) => gameCode[..3] switch
    {
        "ADA" or "APA" => [new("Torre Batalla", "battle/b_tower/btdtr.narc", "battle/b_tower/btdpm.narc", 16)],
        "CPU" => [new("Torre Batalla", "battle/b_pl_tower/pl_btdtr.narc", "battle/b_pl_tower/pl_btdpm.narc", 21)],
        "IPK" or "IPG" => [new("Torre Batalla", "a/2/0/2", "a/2/0/3", 27)],
        "IRB" or "IRA" => [new("Metro Batalla", "a/2/1/5", "a/2/1/4", 11, 1)],
        "IRD" or "IRE" =>
        [
            new("Metro Batalla", "a/2/1/2", "a/2/1/1", 15, 1), new("Torre Oscura y Árbol Hueco Blanco", "a/2/6/2", "a/2/6/1", 53, 1),
            new("Pokémon World Tournament A", "a/2/4/9", "a/2/5/0", -1, 1, false), new("Pokémon World Tournament B", "a/2/5/2", "a/2/5/3", -1, 1, false),
            new("Pokémon World Tournament C", "a/2/5/5", "a/2/5/6", -1, 1, false),
        ],
        _ => [],
    };

    /// <summary>Where each file of the archive starts and how long it is, to change values without moving anything.</summary>
    internal static (int At, int Length)[] Files(byte[] narc, string path)
    {
        var files = Narc.Read(narc).Files;
        int count = BinaryPrimitives.ReadUInt16LittleEndian(narc.AsSpan(0x18)), names = 0x10 + BinaryPrimitives.ReadInt32LittleEndian(narc.AsSpan(0x14));
        int data = names + BinaryPrimitives.ReadInt32LittleEndian(narc.AsSpan(names + 4)) + 8;
        var places = Enumerable.Range(0, count).Select(i => (At: data + BinaryPrimitives.ReadInt32LittleEndian(narc.AsSpan(0x1C + i * 8)), files[i].Length)).ToArray();
        for (int i = 0; i < count; i++)
            if (!narc.AsSpan(places[i].At, places[i].Length).SequenceEqual(files[i]))
                throw new InvalidDataException(path + " tiene un formato distinto.");
        return places;
    }
}

public static partial class NdsCells
{
    public static readonly IReadOnlyList<string> Natures = ["Fuerte", "Huraña", "Audaz", "Firme", "Pícara", "Osada", "Dócil", "Plácida", "Agitada", "Floja", "Miedosa", "Activa", "Seria", "Alegre", "Ingenua",
        "Modesta", "Afable", "Mansa", "Tímida", "Alocada", "Serena", "Amable", "Grosera", "Cauta", "Rara"];
    /// <summary>Entries of each facility: its trainers and, from the middle on, its Pokémon.</summary>
    internal const int FacilityEntries = 10000, FacilityPokemon = 5000;
    public const string FacilityEffort = "Reparte los 510 puntos de esfuerzo entre";

    private static void FacilityCells(NdsDataSource s, List<Location> list)
    {
        int number = 0;
        foreach (var facility in NdsFacility.Of(s.GameCode))
        {
            int first = number++ * FacilityEntries;
            byte[] trainers = s.RawFile(facility.Trainers), pokemon = s.RawFile(facility.Pokemon);
            var sets = NdsFacility.Files(pokemon, facility.Pokemon);
            var rows = NdsFacility.Files(trainers, facility.Trainers);
            if (sets.Length is 0 or >= FacilityPokemon || rows.Length >= FacilityPokemon || sets.Any(x => x.Length != NdsFacility.Size))
                throw new InvalidDataException(facility.Pokemon + " tiene un formato distinto.");
            int Species(int set) => ReadValue(pokemon, sets[set].At, 2);
            string Name(int species) => species == 0 ? "(vacío)" : species < s.SpeciesNames.Count ? s.SpeciesNames[species] : "#" + species;
            string[] choices = [.. Enumerable.Range(0, sets.Length).Select(i => Name(Species(i)))];
            var names = facility.Names < 0 ? [] : s.Texts(facility.Names);
            for (int t = facility.FirstTrainer; t < rows.Length; t++)
            {
                var (at, length) = rows[t];
                int count = length < 4 ? int.MaxValue : ReadValue(trainers, at + 2, 2), label = t - facility.FirstTrainer;
                if (count > (length - 4) / 2)
                    throw new InvalidDataException(facility.Trainers + " tiene un formato distinto.");
                string title = $"{facility.Name} · Entrenador {t:000}" + (label < names.Count ? " · " + names[label] : "");
                Location L(NdsCell cell, int offset) => new(cell, Target.Raw, facility.Trainers, -1, -1, offset, 2);
                if (facility.HasClass)
                {
                    int now = ReadValue(trainers, at, 2);
                    list.Add(L(new(first + t, title, "Entrenador", "Clase", "Class", now, 0, Math.Max(now, s.ClassNames.Count - 1), NdsValueKind.Option) { Options = s.ClassNames }, at));
                }
                for (int i = 0; i < count; i++)
                    list.Add(L(new(first + t, title, "Pokémon entre los que elige", $"Opción {i + 1:000}", "Choice" + i, ReadValue(trainers, at + 4 + i * 2, 2), 0, sets.Length - 1, NdsValueKind.Option) { Options = choices }, at + 4 + i * 2));
            }
            for (int i = 0; i < sets.Length; i++)
            {
                int at = sets[i].At, entry = first + FacilityPokemon + i;
                if (Species(i) == 0)
                    continue;
                string title = $"{facility.Name} · Pokémon {i:000} · {Name(Species(i))}";
                Location L(string group, string field, string local, int offset, int min, int max, NdsValueKind kind, int width = 2, int form = -1, int bit = -1)
                {
                    int value = ReadValue(pokemon, at + offset, width);
                    if (bit >= 0)
                        value = value >> bit & 1;
                    return new(new NdsCell(entry, title, group, field, local, value, Math.Min(min, value), Math.Max(max, value), kind) { Options = local == "Nature" ? Natures : null },
                        Target.Raw, facility.Pokemon, -1, -1, at + offset, width, form, Math.Max(bit, 0), bit >= 0 ? 1 : 0);
                }
                list.Add(L("Pokémon", "Especie", "Species", 0, 1, s.Species.Max, NdsValueKind.Species, form: at + 14));
                list.Add(L("Pokémon", "Forma", "Form", 14, 0, 31, NdsValueKind.Number));
                list.Add(L("Pokémon", "Naturaleza", "Nature", 11, 0, Natures.Count - 1, NdsValueKind.Option, 1));
                list.Add(L("Pokémon", "Objeto equipado", "Item", 12, 0, MaxId(s.ItemNames), NdsValueKind.Item));
                for (int m = 0; m < 4; m++)
                    list.Add(L("Movimientos", "Movimiento " + (m + 1), "Move" + (m + 1), 2 + m * 2, 0, MaxId(s.MoveNames), NdsValueKind.Move));
                for (int stat = 0; stat < Effort.Length; stat++)
                    list.Add(L(FacilityEffort, Effort[stat], "Effort" + stat, 10, 0, 1, NdsValueKind.Flag, 1, bit: stat));
            }
        }
    }

    // A trainer needs Pokémon that exist, and a Pokémon at least one move. What the game already had is not judged.
    private static void CheckFacilities(IReadOnlyList<Location> places, IReadOnlyDictionary<string, int> edits)
    {
        var cells = places.ToDictionary(p => p.Cell.Key, p => p.Cell);
        foreach (var (key, value) in edits)
            if (cells.TryGetValue(key, out var cell) && cell.Local.StartsWith("Choice", StringComparison.Ordinal) && value != cell.Value && !cells.ContainsKey(cell.Entry / FacilityEntries * FacilityEntries + FacilityPokemon + value + ":Species"))
                throw new ArgumentException($"{cell.EntryName} · {cell.Field}: el Pokémon {value:000} está vacío.");
        foreach (int entry in edits.Keys.Where(k => k.Contains(":Move", StringComparison.Ordinal) && cells.ContainsKey(k)).Select(k => cells[k].Entry).Distinct())
            if (Enumerable.Range(1, 4).All(m => edits.GetValueOrDefault(entry + ":Move" + m, cells[entry + ":Move" + m].Value) == 0))
                throw new ArgumentException(cells[entry + ":Species"].EntryName + ": necesita al menos un movimiento.");
    }
}
