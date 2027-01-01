#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using pk3DS.Core.NDS;

namespace pk3DS.Core.NX;

/// <summary>Which TMs and TRs get another move. A move is never taught twice.</summary>
/// <param name="GoodPercent">Share of them with a strong enough attack (0 leaves it to chance).</param>
/// <param name="NoBroken">Leave out the one-hit and fixed-damage moves.</param>
public sealed record SwordShieldMoveListOptions(bool Machines = true, bool Records = true, int GoodPercent = 0, bool NoBroken = false);

/// <summary>The moves taught in a session: 100 TMs, 100 TRs and the tutors.</summary>
public sealed record SwordShieldTaught(IReadOnlyList<int> Machines, IReadOnlyList<int> Records, IReadOnlyList<int> TypeTutors, IReadOnlyList<int> ArmorTutors)
{
    public int Move(string group, int bit) => group switch
    {
        "MT" => Machines[bit], "TR" => Records[bit], "Tutor" => TypeTutors[bit], "Tutor Armadura" => ArmorTutors[bit],
        _ => throw new ArgumentOutOfRangeException(nameof(group)),
    };
}

/// <summary>What each TM and TR of Sword/Shield teaches: 200 pairs (item, move) after the index of the item table.</summary>
public static class SwordShieldMoveLists
{
    public const int Count = 100;
    /// <summary>Tutor moves of the session that are not those of the game, for the compatibility rules. Not a file of the game.</summary>
    public const string TutorsKey = "tutors";
    private const int Struggle = 165;

    /// <summary>The item of a TM (entry 0) or TR (entry 1).</summary>
    public static int Item(int entry, int slot) => entry == 1 ? 1130 + slot : slot switch { 0 => 1230, <= 92 => 327 + slot, <= 95 => 525 + slot, _ => 594 + slot };

    public static int Offset(ReadOnlySpan<byte> items, int entry, int slot)
    {
        if (entry is < 0 or > 1 || slot is < 0 or >= Count)
            throw new ArgumentOutOfRangeException(nameof(slot));
        return 0x44 + BinaryPrimitives.ReadUInt16LittleEndian(items) * 2 + (entry * Count + slot) * 4 + 2;
    }

    private static bool Has(ReadOnlySpan<byte> items)
    {
        if (items.Length < 0x44 || items.Length < Offset(items, 1, Count - 1) + 2)
            return false;
        for (int entry = 0; entry < 2; entry++)
            for (int i = 0; i < Count; i++)
                if (BinaryPrimitives.ReadUInt16LittleEndian(items[(Offset(items, entry, i) - 2)..]) != Item(entry, i))
                    return false;
        return true;
    }

    public static int[] Read(ReadOnlySpan<byte> items, int entry)
    {
        if (!Has(items))
            throw new InvalidDataException("La tabla de objetos no tiene la lista de MT y DT esperada.");
        var moves = new int[Count];
        for (int i = 0; i < Count; i++)
            moves[i] = BinaryPrimitives.ReadUInt16LittleEndian(items[Offset(items, entry, i)..]);
        return moves;
    }

    /// <summary>The lists of these files; without them, those of the game.</summary>
    public static SwordShieldTaught Of(IReadOnlyDictionary<string, byte[]> files)
    {
        bool own = files.TryGetValue(SwordShieldDataEditor.ItemPath, out var items) && Has(items);
        int[] tutors = files.TryGetValue(TutorsKey, out var data) ? SwordShieldTutors.Unpack(data) : [.. SwordShieldMachines.TypeTutorMoves, .. SwordShieldMachines.ArmorTutorMoves];
        return new(own ? Read(items, 0) : SwordShieldMachines.Original.Machines, own ? Read(items, 1) : SwordShieldMachines.Original.Records,
            tutors[..SwordShieldTutors.TypeCount], tutors[SwordShieldTutors.TypeCount..]);
    }

    public static IEnumerable<KeyValuePair<string, int>> Randomize(IReadOnlyList<SwordShieldDataCell> rows, IReadOnlyDictionary<string, byte[]> files, byte[] personal, SwordShieldMoveListOptions options, Func<string, int, int> pick)
    {
        bool Wanted(SwordShieldDataCell c) => c.Entry == 0 ? options.Machines : options.Records;
        var kept = rows.Where(c => !Wanted(c)).Select(c => c.Value).Concat(Of(files) is var taught ? taught.TypeTutors.Concat(taught.ArmorTutors) : []);
        var cells = rows.Where(Wanted).ToArray();
        return cells.Zip(Draw([.. cells.Select(c => c.Key)], kept, files, personal, options.GoodPercent, options.NoBroken, pick), (c, move) => KeyValuePair.Create(c.Key, move));
    }

    public static IEnumerable<int> Draw(IReadOnlyList<string> keys, IEnumerable<int> kept, IReadOnlyDictionary<string, byte[]> files, byte[] personal, int goodPercent, bool noBroken, Func<string, int, int> pick)
    {
        if (goodPercent is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(goodPercent));
        var used = kept.Append(Struggle).ToHashSet();
        var stats = SwordShieldDataEditor.Read(SwordShieldDataSection.Moves, files, personal).GroupBy(c => c.Entry)
            .ToDictionary(g => g.Key, g => (Power: g.First(c => c.Field == "Potencia").Value, Accuracy: g.First(c => c.Field == "Precisión").Value));
        var free = SwordShieldDataEditor.UsableMoves(files).Where(m => !used.Contains(m) && !(noBroken && NdsMovePower.Broken.Contains(m))).Order().ToList();
        foreach (string key in keys)
        {
            if (free.Count == 0)
                throw new InvalidDataException("No hay movimientos suficientes para no repetir ninguno.");
            // The game stores «never misses» as 101.
            var good = goodPercent > 0 && pick("good/" + key, 100) < goodPercent
                ? free.Where(m => stats.TryGetValue(m, out var s) && NdsMovePower.Good(m, s.Power, s.Accuracy > 100 ? 0 : s.Accuracy)).ToArray() : [];
            var pool = good.Length > 0 ? good : free.ToArray();
            int move = pool[pick(key, pool.Length)];
            free.Remove(move);
            yield return move;
        }
    }
}
