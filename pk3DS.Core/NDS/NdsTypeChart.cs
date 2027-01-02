#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NDS;

/// <summary>
/// Inverse turns weaknesses into resistances and resistances and immunities into weaknesses. Random gives every match-up another place
/// with the same number of immunities, resistances and weaknesses; Balanced also keeps any type from having more of one kind than the
/// original's extremes; KeepIdentities keeps how many of each every type has (UPR-FVX type effectiveness, GPLv3).
/// </summary>
public enum NdsTypeChartMode { Keep, Inverse, Random, Balanced, KeepIdentities }

/// <summary>The type chart of the battle overlay: multipliers in percent (0, 50, 100, 200) by attacking and defending type.</summary>
public sealed class NdsTypeChart
{
    private const byte Foresight = 0xFE, End = 0xFF;
    // Gen4's Ghost: its immunities go after the first end mark, where Foresight stops reading.
    private const int Ghost = 7;
    private static readonly byte[] Gen4Start = [0x00, 0x05, 0x05, 0x00, 0x08, 0x05], Gen5Start = [4, 4, 4, 4, 4, 2, 4, 0];

    /// <summary>Type ids of the game; Gen4 leaves out its "???" type.</summary>
    public IReadOnlyList<int> Types { get; }
    public int[,] Effect { get; }

    private NdsTypeChart(IReadOnlyList<int> types)
    {
        Types = types;
        int size = types.Max() + 1;
        Effect = new int[size, size];
        foreach (int a in types)
            foreach (int d in types)
                Effect[a, d] = 100;
    }

    private NdsTypeChart(NdsTypeChart from)
    {
        Types = from.Types;
        Effect = (int[,])from.Effect.Clone();
    }

    /// <summary>A chart from the values of the newer games: a row for each attacking type, with 0, 2, 4 and 8 for ×0, ×½, ×1 and ×2.</summary>
    public static NdsTypeChart FromValues(byte[] values)
    {
        int size = (int)Math.Sqrt(values.Length);
        if (size * size != values.Length || values.Any(v => v is not (0 or 2 or 4 or 8)))
            throw new ArgumentException("Tabla de tipos inválida.");
        var chart = new NdsTypeChart(Enumerable.Range(0, size).ToArray());
        for (int i = 0; i < values.Length; i++)
            chart.Effect[i / size, i % size] = values[i] * 25;
        return chart;
    }
    public byte[] ToValues() => [.. Types.SelectMany(a => Types.Select(d => (byte)(Effect[a, d] / 25)))];

    /// <summary>Match-ups set one by one: «attacker:defender:percent» separated by commas, with the type numbers of the game.</summary>
    public NdsTypeChart WithCells(string? cells)
    {
        if (string.IsNullOrEmpty(cells))
            return this;
        var next = new NdsTypeChart(this);
        foreach (string cell in cells.Split(','))
        {
            int[] n = [.. cell.Split(':').Select(p => int.TryParse(p, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int v) ? v : -1)];
            if (n.Length != 3 || !Types.Contains(n[0]) || !Types.Contains(n[1]) || n[2] is not (0 or 50 or 100 or 200))
                throw new ArgumentException("Casilla de la tabla de tipos no válida: " + cell);
            next.Effect[n[0], n[1]] = n[2];
        }
        return next;
    }
    /// <summary>The match-ups of <paramref name="after"/> that differ, as <see cref="WithCells"/> reads them; null when there are none.</summary>
    public string? CellsTo(NdsTypeChart after) =>
        string.Join(',', Types.SelectMany(a => Types.Where(d => Effect[a, d] != after.Effect[a, d]).Select(d => $"{a}:{d}:{after.Effect[a, d]}"))) is { Length: > 0 } cells ? cells : null;

    /// <summary>Reads the chart of <paramref name="overlay"/>, located in <paramref name="original"/> (the same overlay before any change).</summary>
    public static NdsTypeChart Read(int generation, byte[] overlay, byte[] original)
    {
        int at = Locate(generation, original);
        if (generation == 5)
        {
            var g5 = new NdsTypeChart(Enumerable.Range(0, 17).ToArray());
            foreach (int a in g5.Types)
                foreach (int d in g5.Types)
                    g5.Effect[a, d] = overlay[at + a * 17 + d] is 0 or 2 or 4 or 8 ? overlay[at + a * 17 + d] * 25 : throw new InvalidDataException("La tabla de tipos no tiene la forma esperada.");
            return g5;
        }
        var chart = new NdsTypeChart(Enumerable.Range(0, 18).Where(t => t != 9).ToArray());
        foreach (var (attacker, defender, value, _) in Entries(overlay, at))
        {
            if (!chart.Types.Contains(attacker) || !chart.Types.Contains(defender) || value is not (0 or 5 or 10 or 20))
                throw new InvalidDataException("La tabla de tipos no tiene la forma esperada.");
            chart.Effect[attacker, defender] = value * 10;
        }
        return chart;
    }

    /// <summary>Writes the chart over the one in <paramref name="overlay"/>. Gen4 lists only what is not neutral, so it has to fit in the original list.</summary>
    public void Write(int generation, byte[] overlay, byte[] original)
    {
        int at = Locate(generation, original);
        if (generation == 5)
        {
            foreach (int a in Types)
                foreach (int d in Types)
                    overlay[at + a * 17 + d] = (byte)(Effect[a, d] / 25);
            return;
        }
        var main = new List<byte>();
        var ghost = new List<byte>();
        foreach (int a in Types)
            foreach (int d in Types)
                if (Effect[a, d] != 100)
                    (d == Ghost && Effect[a, d] == 0 ? ghost : main).AddRange([(byte)a, (byte)d, (byte)(Effect[a, d] / 10)]);
        byte[] list = [.. main, Foresight, Foresight, 0, .. ghost, End, End, 0];
        int room = Entries(original, at).Last().Next + 3 - at;
        if (list.Length > room)
            throw new InvalidDataException("La tabla de tipos nueva no cabe en la del juego.");
        list.CopyTo(overlay, at);
    }

    private static int Locate(int generation, byte[] original) => Gen4Data.FindUnique(original, generation == 5 ? Gen5Start : Gen4Start, "la tabla de tipos");

    private static IEnumerable<(int Attacker, int Defender, int Value, int Next)> Entries(byte[] overlay, int at)
    {
        for (; at + 3 <= overlay.Length && overlay[at] != End; at += 3)
            if (overlay[at] != Foresight)
                yield return (overlay[at], overlay[at + 1], overlay[at + 2], NextAt(at + 3));
        // The mark between both parts of the list counts as read once the entry before it is.
        int NextAt(int next) => next + 3 <= overlay.Length && overlay[next] == Foresight ? next + 3 : next;
    }

    /// <summary>A new chart from this one; choices depend only on <paramref name="seed"/>.</summary>
    public NdsTypeChart With(NdsTypeChartMode mode, uint seed, bool randomImmunities = false)
    {
        var next = new NdsTypeChart(this);
        int Pick(string key, int count) => Gen5Randomizer.Index(seed, "chart/" + key, count);
        var cells = Types.SelectMany(a => Types.Select(d => (Attacker: a, Defender: d))).ToArray();
        switch (mode)
        {
            case NdsTypeChartMode.Inverse:
            {
                foreach (var (a, d) in cells)
                    next.Effect[a, d] = Effect[a, d] switch { 200 => 50, 100 => 100, _ => 200 };
                if (randomImmunities)
                {
                    // As many immunities as before, among what now resists.
                    var resisted = cells.Where(c => next.Effect[c.Attacker, c.Defender] == 50).ToList();
                    int count = Math.Min(resisted.Count, cells.Count(c => Effect[c.Attacker, c.Defender] == 0));
                    for (int i = 0; i < count; i++)
                    {
                        int at = Pick("immunity/" + i, resisted.Count);
                        next.Effect[resisted[at].Attacker, resisted[at].Defender] = 0;
                        resisted.RemoveAt(at);
                    }
                }
                break;
            }
            case NdsTypeChartMode.Random:
            {
                int[] values = Gen5Randomizer.Shuffle(cells.Select(c => Effect[c.Attacker, c.Defender]).ToArray(), seed, "chart");
                for (int i = 0; i < cells.Length; i++)
                    next.Effect[cells[i].Attacker, cells[i].Defender] = values[i];
                break;
            }
            case NdsTypeChartMode.Balanced:
            {
                // Placement can run out of room near the end; another attempt starts from an empty chart.
                for (int attempt = 0; attempt < 200; attempt++)
                    if (Place(next, attempt, Pick))
                        return next;
                throw new InvalidDataException("No se pudo repartir la tabla de tipos.");
            }
            case NdsTypeChartMode.KeepIdentities:
            {
                // Two defending types trade part of their column when that part has the same amounts, so rows and columns keep their counts.
                for (int step = 0; step < 20000; step++)
                {
                    int a = Types[Pick($"a/{step}", Types.Count)], b = Types[Pick($"b/{step}", Types.Count)], chunk = Pick($"chunk/{step}", 1 << Types.Count);
                    if (a == b)
                        continue;
                    var rows = Types.Where((_, i) => (chunk >> i & 1) == 1).ToArray();
                    if (rows.Select(r => next.Effect[r, a]).Order().SequenceEqual(rows.Select(r => next.Effect[r, b]).Order()))
                        foreach (int r in rows)
                            (next.Effect[r, a], next.Effect[r, b]) = (next.Effect[r, b], next.Effect[r, a]);
                }
                break;
            }
        }
        return next;
    }

    private bool Place(NdsTypeChart next, int attempt, Func<string, int, int> pick)
    {
        foreach (int a in Types)
            foreach (int d in Types)
                next.Effect[a, d] = 100;
        foreach (int value in new[] { 0, 50, 200 })
        {
            int maxRow = Types.Max(t => Attacking(t, value)), maxColumn = Types.Max(t => Defending(t, value)), left = Types.Sum(t => Attacking(t, value));
            for (int i = 0; left > 0; i++, left--)
            {
                var free = Types.Where(a => next.Attacking(a, value) < maxRow).SelectMany(a => Types.Where(d => next.Effect[a, d] == 100 && next.Defending(d, value) < maxColumn).Select(d => (a, d))).ToArray();
                if (free.Length == 0)
                    return false;
                var (attacker, defender) = free[pick($"{attempt}/{value}/{i}", free.Length)];
                next.Effect[attacker, defender] = value;
            }
        }
        return true;
    }

    /// <summary>How many types this one hits with that multiplier, and how many hit it.</summary>
    public int Attacking(int type, int value) => Types.Count(d => Effect[type, d] == value);
    public int Defending(int type, int value) => Types.Count(a => Effect[a, type] == value);

    /// <summary>The match-ups that differ, with their multipliers in percent.</summary>
    public IEnumerable<Gen5Change> Changes(NdsTypeChart after, IReadOnlyList<string> names)
    {
        string Name(int type) => type < names.Count ? names[type] : "Tipo " + type;
        foreach (int a in Types)
            foreach (int d in Types)
                if (Effect[a, d] != after.Effect[a, d])
                    yield return new Gen5Change($"Tabla de tipos · {Name(a)} contra {Name(d)}", "Eficacia (%)", Effect[a, d], after.Effect[a, d]);
    }
}
