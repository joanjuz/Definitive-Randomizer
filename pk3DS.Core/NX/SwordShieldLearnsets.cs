#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using pk3DS.Core.Randomizers;

namespace pk3DS.Core.NX;

public sealed record SwordShieldLearnMove(int Move, int Level);

/// <summary>
/// Whole level-up lists for the 3DS Level Up view. Every personal entry has a fixed 0x104-byte record in wazaoboe_total.bin:
/// 65 slots of u16 move + u16 level, the list ends with FFFF FFFF and the rest of the record is FF. The game reads the record at a
/// fixed offset, so a list may use every slot but the terminator (64 moves); level 0 is an evolution move.
/// </summary>
public static class SwordShieldLearnsets
{
    /// <summary>Whether a list has rows that only the move reminder offers (<see cref="ReminderLevels"/>), which need a change to the program.</summary>
    public static bool HasReminderLevels(byte[] learn) => Enumerable.Range(0, learn.Length / RecordSize).Any(e => Read(learn, e).Any(m => ReminderLevels.IsMarked(m.Level)));

    public const int Capacity = 64;
    private const int RecordSize = 0x104, MaxMove = 826;

    public static IReadOnlyList<SwordShieldLearnMove> Read(byte[] learn, int entry)
    {
        Check(learn, entry);
        var moves = new List<SwordShieldLearnMove>();
        for (int slot = 0; slot <= Capacity; slot++)
        {
            int at = entry * RecordSize + slot * 4, move = BinaryPrimitives.ReadUInt16LittleEndian(learn.AsSpan(at)), level = BinaryPrimitives.ReadUInt16LittleEndian(learn.AsSpan(at + 2));
            if (move == 0xFFFF && level == 0xFFFF)
                break;
            moves.Add(new(move, level));
        }
        return moves;
    }

    public static IReadOnlyDictionary<int, IReadOnlyList<SwordShieldLearnMove>> ReadAll(byte[] learn) =>
        Enumerable.Range(0, learn.Length / RecordSize).ToDictionary(e => e, e => Read(learn, e));

    /// <summary>Lists replaced whole (sorted by level, stable), as one data result with a change per slot that moves.</summary>
    public static SwordShieldDataResult Replace(IReadOnlyDictionary<string, byte[]> files, IReadOnlyDictionary<int, IReadOnlyList<SwordShieldLearnMove>> sets)
    {
        var learn = (byte[])files[SwordShieldDataEditor.LearnPath].Clone();
        var changes = new List<SwordShieldDataChange>();
        foreach (var (entry, list) in sets.OrderBy(p => p.Key))
        {
            Check(learn, entry);
            if (list.Count > Capacity)
                throw new InvalidDataException($"Como máximo {Capacity} movimientos por nivel por Pokémon.");
            if (list.Any(m => m.Move is < 1 or > MaxMove || m.Level != 0 && !ReminderLevels.IsValid(m.Level, false)))
                throw new InvalidDataException("Cada movimiento debe tener un ID válido y un nivel 0–100 (0 = al evolucionar).");
            var before = Read(learn, entry);
            var ordered = list.OrderBy(m => m.Level).ToArray();
            int start = entry * RecordSize;
            learn.AsSpan(start, RecordSize).Fill(0xFF);
            for (int slot = 0; slot < ordered.Length; slot++)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(learn.AsSpan(start + slot * 4), (ushort)ordered[slot].Move);
                BinaryPrimitives.WriteUInt16LittleEndian(learn.AsSpan(start + slot * 4 + 2), (ushort)ordered[slot].Level);
            }
            for (int slot = 0; slot < Math.Max(before.Count, ordered.Length); slot++)
            {
                var b = slot < before.Count ? before[slot] : null;
                var a = slot < ordered.Length ? ordered[slot] : null;
                if (b?.Move != a?.Move)
                    changes.Add(new(SwordShieldDataEditor.LearnPath, entry + " / " + slot, "Movimiento", b?.Move ?? 0xFFFF, a?.Move ?? 0xFFFF));
                if (b?.Level != a?.Level)
                    changes.Add(new(SwordShieldDataEditor.LearnPath, entry + " / " + slot, "Nivel", b?.Level ?? 0xFFFF, a?.Level ?? 0xFFFF));
            }
        }
        return new(new Dictionary<string, byte[]>(StringComparer.Ordinal) { [SwordShieldDataEditor.LearnPath] = learn }, changes);
    }

    /// <summary>
    /// The 3DS LearnsetRandomizer options on Gen8: random usable moves with a chance of the species' type, the first one damaging,
    /// the list grown to <see cref="SwordShieldDataOptions.LearnExpandTo"/>, the levels spread up to <see cref="SwordShieldDataOptions.LearnSpreadTo"/>
    /// and the first four at level 1. Entries without moves (unused forms) stay empty.
    /// </summary>
    internal static SwordShieldDataResult Randomize(IReadOnlyDictionary<string, byte[]> files, byte[] personal, SwordShieldDataOptions options)
    {
        if (options.LearnStabPercent > 100 || options.LearnExpandTo is < 0 or > Capacity || options.LearnSpreadTo is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(options));
        int Pick(string key, int n) => (int)(BinaryPrimitives.ReadUInt64LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes(options.Seed + "|" + key))) % (ulong)n);
        var excluded = options.LearnExcludeFixedDamage ? new HashSet<int> { 49, 82 } : [];
        var usable = SwordShieldDataEditor.UsableMoves(files).Where(m => !excluded.Contains(m)).ToHashSet();
        var info = SwordShieldDataEditor.Read(SwordShieldDataSection.Moves, files, personal).GroupBy(c => c.Entry).Where(g => usable.Contains(g.Key))
            .ToDictionary(g => g.Key, g => (Type: g.First(c => c.Field == "Tipo").Value, Damaging: g.First(c => c.Field == "Categoría").Value != 0 && g.First(c => c.Field == "Potencia").Value > 0));
        int[] pool = info.Keys.Order().ToArray(), damaging = pool.Where(m => info[m].Damaging).ToArray();
        if (damaging.Length == 0)
            throw new InvalidDataException("No hay movimientos ofensivos utilizables.");
        // Power by level, with the rules of the trainer filter: moves whose damage does not come from their power are not compared by it.
        bool powered = options.LearnOrderByPower || options.LearnPowerCaps is { Count: > 0 };
        if (options.LearnPowerCaps is { Count: > 0 } ranges && TrainerMovePowerTable.Validate(ranges) is { Count: > 0 } errors)
            throw new ArgumentException(string.Join(" ", errors));
        var data = powered ? SwordShieldMovePower.MoveData(files) : [];
        var nominal = powered ? pool.Where(m => info[m].Damaging && TrainerMovePowerPolicy.NominalPower(m, data) is > 1)
            .ToDictionary(m => m, m => TrainerMovePowerPolicy.NominalPower(m, data)!.Value) : [];
        var types = new SwordShieldPersonalTable(personal).Entries().ToDictionary(e => e.Index, e => new[] { e.Values[6], e.Values[7] });
        var sets = new Dictionary<int, IReadOnlyList<SwordShieldLearnMove>>();
        foreach (var (entry, list) in ReadAll(files[SwordShieldDataEditor.LearnPath]))
        {
            if (list.Count == 0)
                continue;
            int count = Math.Max(list.Count, options.LearnExpandTo);
            var own = types.TryGetValue(entry, out var t) ? t : [];
            int[] stab = damaging.Where(m => own.Contains(info[m].Type)).ToArray();
            var chosen = new List<int>();
            for (int i = 0; i < count; i++)
            {
                int move = 0;
                for (int attempt = 0; attempt < 12 && (move == 0 || chosen.Contains(move)); attempt++)
                {
                    string key = $"{entry}/{i}/{attempt}";
                    int[] from = stab.Length > 0 && options.LearnStabPercent > 0 && Pick(key + "/stab", 100) < options.LearnStabPercent ? stab : i == 0 ? damaging : pool;
                    move = from[Pick(key, from.Length)];
                }
                chosen.Add(move);
            }
            // Levels: kept where the slot existed unless spread; added slots continue past the last level.
            int top = options.LearnSpreadTo > 0 ? options.LearnSpreadTo : Math.Max(list.Where(m => !ReminderLevels.IsMarked(m.Level)).Select(m => m.Level).DefaultIfEmpty(1).Max(), 50);
            bool respread = options.LearnSpreadTo > 0 || count > list.Count;
            int[] levels = Enumerable.Range(0, count).Select(i => options.LearnStartWithFour && i < 4 ? 1 : respread ? Math.Max(1, i * top / count) : list[i].Level).ToArray();
            if (powered)
                ByPower(entry, chosen, levels, own);
            sets[entry] = chosen.Select((move, i) => new SwordShieldLearnMove(move, levels[i])).ToArray();
        }
        return Replace(files, sets);

        void Order(List<int> moves)
        {
            int[] places = Enumerable.Range(0, moves.Count).Where(i => nominal.ContainsKey(moves[i])).ToArray();
            int[] ordered = places.Select(i => moves[i]).OrderBy(m => nominal[m]).ToArray();
            for (int i = 0; i < places.Length; i++)
                moves[places[i]] = ordered[i];
        }

        // Attacks above the limit of their level change for one within it (same type, then a type of the species, then any) and, with the
        // order on, the list is sorted again.
        void ByPower(int entry, List<int> chosen, int[] levels, int[] own)
        {
            bool Over(int m, int level) => nominal.TryGetValue(m, out var power) && options.LearnPowerCaps is { Count: > 0 } caps && power > (TrainerMovePowerTable.Find(caps, level)?.MaxPower ?? int.MaxValue);
            if (options.LearnOrderByPower)
                Order(chosen);
            for (int pass = 0; pass < 4; pass++)
            {
                bool replaced = false;
                for (int i = 0; i < chosen.Count; i++)
                {
                    if (!Over(chosen[i], levels[i]))
                        continue;
                    int type = info[chosen[i]].Type;
                    int[] within = nominal.Keys.Where(m => !chosen.Contains(m) && !Over(m, levels[i])).Order().ToArray();
                    if (within.Length == 0)
                        continue;
                    int[] same = within.Where(m => info[m].Type == type).ToArray(), mine = within.Where(m => own.Contains(info[m].Type)).ToArray();
                    int[] from = same.Length > 0 ? same : mine.Length > 0 ? mine : within;
                    chosen[i] = from[Pick($"cap/{entry}/{i}/{pass}", from.Length)];
                    replaced = true;
                }
                if (!replaced || !options.LearnOrderByPower)
                    break;
                Order(chosen);
            }
        }
    }

    /// <summary>«Modo Metrónomo» of Level Up: every entry with a list only learns Metronome, at level 1; empty entries stay empty.</summary>
    internal static SwordShieldDataResult Metronome(IReadOnlyDictionary<string, byte[]> files) =>
        Replace(files, ReadAll(files[SwordShieldDataEditor.LearnPath]).Where(p => p.Value.Count > 0)
            .ToDictionary(p => p.Key, p => (IReadOnlyList<SwordShieldLearnMove>)[new(118, 1)]));

    /// <summary>The level-up moves of the pre-evolutions, only for the reminder (<see cref="PreEvolutionMoves"/>); needs the evolution files too.</summary>
    internal static SwordShieldDataResult AddPreEvolutions(IReadOnlyDictionary<string, byte[]> files, byte[] personal, bool keepLevels) => WithPreEvolutions(files, files[SwordShieldDataEditor.LearnPath], personal, keepLevels);

    /// <summary>Whether the lists have those moves, and with which option; null when there are none.</summary>
    internal static bool? KeepsLevels(byte[] learn) => PreEvolutionMoves.KeepsLevels(Pairs(learn).Values);

    /// <summary>A randomization of lists that have them: they are taken out, the own ones change and the ones of now are added again.</summary>
    internal static SwordShieldDataResult RandomizeOwn(IReadOnlyDictionary<string, byte[]> files, byte[] personal, bool keepLevels, Func<IReadOnlyDictionary<string, byte[]>, SwordShieldDataResult> randomize)
    {
        var own = new Dictionary<string, byte[]>(files, StringComparer.Ordinal);
        own[SwordShieldDataEditor.LearnPath] = Replace(files, Pairs(files[SwordShieldDataEditor.LearnPath]).ToDictionary(p => p.Key, p => Moves(PreEvolutionMoves.Own(p.Value)))).Files()[SwordShieldDataEditor.LearnPath];
        return WithPreEvolutions(files, randomize(own).Files().GetValueOrDefault(SwordShieldDataEditor.LearnPath, own[SwordShieldDataEditor.LearnPath]), personal, keepLevels);
    }

    /// <summary>Of a result, only the lists of some entries.</summary>
    public static SwordShieldDataResult Only(IReadOnlyDictionary<string, byte[]> files, SwordShieldDataResult result, IEnumerable<int> entries) =>
        Replace(files, entries.ToDictionary(e => e, e => Read(result.Files().GetValueOrDefault(SwordShieldDataEditor.LearnPath, files[SwordShieldDataEditor.LearnPath]), e)));

    private static SwordShieldDataResult WithPreEvolutions(IReadOnlyDictionary<string, byte[]> files, byte[] learn, byte[] personal, bool keepLevels)
    {
        var edges = Edges(files, personal);
        var before = Pairs(files[SwordShieldDataEditor.LearnPath]);
        var lists = Pairs(learn);
        foreach (var (entry, set) in PreEvolutionMoves.Build(lists, edges, Capacity, keepLevels))
            lists[entry] = set.Moves;
        return Replace(files, lists.Where(p => !p.Value.SequenceEqual(before[p.Key])).ToDictionary(p => p.Key, p => Moves(p.Value)));
    }
    public static int PreEvolutionsLeftOut(IReadOnlyDictionary<string, byte[]> files, byte[] personal) =>
        PreEvolutionMoves.Build(Pairs(files[SwordShieldDataEditor.LearnPath]), Edges(files, personal), Capacity).Values.Sum(v => v.LeftOut);
    private static (int Source, int Target)[] Edges(IReadOnlyDictionary<string, byte[]> files, byte[] personal)
    {
        (int, int)[] edges = [.. SwordShieldMachines.Edges(SwordShieldDataEditor.Read(SwordShieldDataSection.Evolutions, files, personal), new SwordShieldPersonalTable(personal))];
        // Without them the moves would be taken out and never added again.
        return edges.Length > 0 ? edges : throw new InvalidDataException("Faltan las evoluciones para los movimientos de las preevoluciones.");
    }
    private static Dictionary<int, IReadOnlyList<(int Move, int Level)>> Pairs(byte[] learn) => ReadAll(learn).ToDictionary(p => p.Key, p => (IReadOnlyList<(int, int)>)[.. p.Value.Select(m => (m.Move, m.Level))]);
    private static IReadOnlyList<SwordShieldLearnMove> Moves(IReadOnlyList<(int Move, int Level)> list) => [.. list.Select(m => new SwordShieldLearnMove(m.Move, m.Level))];

    private static void Check(byte[] learn, int entry)
    {
        if (learn.Length % RecordSize != 0 || entry < 0 || (entry + 1) * RecordSize > learn.Length)
            throw new InvalidDataException("Entrada de aprendizaje fuera de la tabla.");
    }
}
