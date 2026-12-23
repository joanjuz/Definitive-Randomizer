#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NDS;

/// <summary>
/// Data the editors do not show but a romhack may change: trainer AI, effort and experience yields, the data of alternate forms, move
/// effects and encounter rates. Values are the bytes of one record of a table, by "record:offset"; the length of a record never changes,
/// and a value that selects code of the game (effects, types, abilities) must already be used by that table.
/// </summary>
public static class NdsRecordFields
{
    /// <summary>Tables with these fields, by profile key (the same names in both generations).</summary>
    public static IReadOnlyList<string> Tables { get; } = [Gen5Profile.PokemonStats, Gen5Profile.Moves, Gen5Profile.TrainerData, Gen5Profile.WildPokemon, Gen5Profile.Trades];

    private static bool In(int value, params int[] list) => Array.IndexOf(list, value) >= 0;

    private static int BattleType(int generation) => generation == 5 ? 2 : 16;

    /// <summary>Columns that hold the same kind of value: a value used by any of them is one the game knows.</summary>
    private static int[] Column(int generation, string table, int offset)
    {
        int[][] kinds = table != Gen5Profile.PokemonStats ? [] : generation == 5 ? [[6, 7], [22, 23], [24, 25, 26]] : [[6, 7], [20, 21], [22, 23]];
        return kinds.FirstOrDefault(k => k.Contains(offset)) ?? [offset];
    }

    // Anything but a single battle needs two Pokémon (byte 3 is the size of the team in both generations).
    private static bool Fits(int generation, string table, byte[] record, int offset, int value) =>
        table != Gen5Profile.TrainerData || offset != BattleType(generation) || value == 0 || record[3] >= 2;

    /// <summary>Whether the byte may change; <paramref name="closed"/> when only values already in that column are valid.</summary>
    private static bool Allowed(int generation, int maxSpecies, string table, int record, int offset, out bool closed)
    {
        bool g5 = generation == 5;
        closed = false;
        if (record <= 0 && table is not (Gen5Profile.WildPokemon or Gen5Profile.Trades))
            return false;
        switch (table)
        {
            case Gen5Profile.PokemonStats:
                closed = g5 ? In(offset, 6, 7, 21, 22, 23, 24, 25, 26) : In(offset, 6, 7, 19, 20, 21, 22, 23);
                // The editors already show the rest of a species; the forms after the last species have no editor.
                return g5 ? In(offset, 10, 11, 19, 20, 22, 23, 34, 35) || record > maxSpecies && (offset < 28 && offset != 9 || offset >= 40)
                    : In(offset, 9, 10, 11, 17, 18, 20, 21) || record > maxSpecies && (offset < 24 || offset >= 28);
            case Gen5Profile.Moves:
                closed = g5 ? In(offset, 1, 8, 9, 16, 17, 20) : In(offset, 0, 1, 8, 9);
                return g5 ? In(offset, 1) || offset is >= 7 and < 30 || offset is >= 32 and < 36 : In(offset, 0, 1, 7, 8, 9, 11);
            // Who gives it and what it asks for have an editor; the rest are its values, nature, trainer number and language.
            case Gen5Profile.Trades:
                return !g5 && offset is (>= 4 and < 0x3C) or (>= 0x40 and < 0x4C);
            case Gen5Profile.TrainerData:
                closed = offset == BattleType(generation);
                return closed || offset is >= 12 and < 16;
            case Gen5Profile.WildPokemon:
                return true;
            default:
                return false;
        }
    }

    /// <summary>The fields that differ in <paramref name="wanted"/>, and how many records differ in something that cannot be set this way.</summary>
    public static Dictionary<string, int> Differences(int generation, int maxSpecies, string table, Narc current, Narc wanted, out int left)
    {
        var edits = new Dictionary<string, int>();
        left = 0;
        for (int record = 0; record < Math.Max(current.Files.Count, wanted.Files.Count); record++)
        {
            if (record >= current.Files.Count || record >= wanted.Files.Count || current.Files[record].Length != wanted.Files[record].Length && table != Gen5Profile.WildPokemon)
            {
                left++;
                continue;
            }
            byte[] a = current.Files[record], b = wanted.Files[record];
            // Some tools drop the last, unused slots of a zone: what both have is still comparable.
            bool rest = a.Length != b.Length;
            for (int at = 0; at < Math.Min(a.Length, b.Length); at++)
                if (a[at] != b[at])
                {
                    if (Allowed(generation, maxSpecies, table, record, at, out bool closed) && (!closed || Used(current, Column(generation, table, at), b[at])) && Fits(generation, table, a, at, b[at]))
                        edits[record + ":" + at] = b[at];
                    else
                        rest = true;
                }
            if (rest)
                left++;
        }
        return edits;
    }

    private static bool Used(Narc table, int[] column, byte value) => table.Files.Any(f => column.Any(at => at < f.Length && f[at] == value));

    public static Gen5RandomizerResult Write(int generation, int maxSpecies, string table, Narc current, string path, IReadOnlyDictionary<string, int> edits)
    {
        if (!Tables.Contains(table))
            throw new ArgumentException("Tabla sin campos adicionales: " + table);
        var columns = new Dictionary<int, HashSet<byte>>();
        var changes = new List<Gen5Change>();
        var writes = new List<(int Record, int Offset, byte Value)>();
        foreach (var (key, value) in edits)
        {
            var parts = key.Split(':');
            if (parts.Length != 2 || !int.TryParse(parts[0], out int record) || !int.TryParse(parts[1], out int at) || record < 0 || record >= current.Files.Count
                || at < 0 || at >= current.Files[record].Length || value is < 0 or > 255 || !Allowed(generation, maxSpecies, table, record, at, out bool closed))
                throw new ArgumentException("Campo desconocido o fuera de rango en " + table + ": " + key);
            if (closed)
            {
                if (!columns.TryGetValue(at, out var used))
                    columns[at] = used = Column(generation, table, at).SelectMany(o => current.Files.Where(f => o < f.Length).Select(f => f[o])).ToHashSet();
                if (!used.Contains((byte)value))
                    throw new ArgumentException($"{table} · {key}: el juego no usa el valor {value} en ese campo.");
            }
            if (!Fits(generation, table, current.Files[record], at, value))
                throw new ArgumentException($"{table} · {key}: ese tipo de combate necesita al menos dos Pokémon.");
            writes.Add((record, at, (byte)value));
        }
        foreach (var (record, at, value) in writes)
        {
            byte[] file = current.Files[record];
            if (file[at] == value)
                continue;
            changes.Add(new Gen5Change($"{Title(table)} {record}", "Dato " + at, file[at], value));
            file[at] = value;
        }
        return new Gen5RandomizerResult(new Dictionary<string, byte[]> { [path] = current.Write() }, changes, new Dictionary<int, byte[]>());
    }

    private static string Title(string table) => table switch
    {
        Gen5Profile.PokemonStats => "Pokémon", Gen5Profile.Moves => "Movimiento", Gen5Profile.TrainerData => "Entrenador", Gen5Profile.Trades => "Intercambio", _ => "Zona",
    };
}
