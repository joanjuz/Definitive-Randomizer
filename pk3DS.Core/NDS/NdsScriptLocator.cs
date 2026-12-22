#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.NDS;

/// <summary>
/// Finds in the scripts of a romhack the values whose position is known in the clean game. A romhack that edits a script moves what comes
/// after, so a fixed position would read anything: the value is looked for by the bytes around it, which must be unique in both files.
/// Only for reading; nothing is written at the positions found.
/// </summary>
public static class NdsScriptLocator
{
    /// <summary>Position in <paramref name="hack"/> of the 2-byte value at <paramref name="offset"/> of <paramref name="clean"/>, or -1.</summary>
    public static int Find(byte[] clean, byte[] hack, int offset)
    {
        if (offset < 0 || offset + 2 > clean.Length)
            return -1;
        if (clean.AsSpan().SequenceEqual(hack))
            return offset;
        // The two values after a species (level, item) may have changed too, so they are not part of the context.
        foreach (int before in new[] { 20, 14, 10, 8, 6 })
            foreach (int after in new[] { 6, 4, 2, 0 })
            {
                int start = Math.Max(0, offset - before), length = offset - start;
                if (length < 6 && after == 0 || offset + 4 + after > clean.Length && after > 0)
                    continue;
                if (Search(clean, clean, start, length, after) != offset)
                    continue;
                int found = Search(hack, clean, start, length, after);
                if (found >= 0)
                    return found;
            }
        return -1;
    }

    // Position of the value whose context is clean[start..start+length], 4 free bytes, then `after` bytes; -1 when none or several.
    private static int Search(byte[] data, byte[] clean, int start, int length, int after)
    {
        int found = -1, tail = after > 0 ? 4 + after : 2;
        for (int i = 0; i + length + tail <= data.Length; i++)
        {
            if (!data.AsSpan(i, length).SequenceEqual(clean.AsSpan(start, length))
                || after > 0 && !data.AsSpan(i + length + 4, after).SequenceEqual(clean.AsSpan(start + length + 4, after)))
                continue;
            if (found >= 0)
                return -1;
            found = i + length;
        }
        return found;
    }

    private static int U16(byte[] data, int at) => at >= 0 && at + 2 <= data.Length ? data[at] | data[at + 1] << 8 : -1;

    /// <summary>Species of each group of positions (−1 when it is not found or its copies do not agree).</summary>
    public static int Species(Narc clean, Narc hack, IReadOnlyList<(int File, int Offset)> positions, int maxSpecies, out (int File, int Clean, int Hack) anchor)
    {
        anchor = (-1, -1, -1);
        var values = new HashSet<int>();
        foreach (var (file, offset) in positions)
        {
            if (file >= clean.Files.Count || file >= hack.Files.Count)
                continue;
            int at = Find(clean.Files[file], hack.Files[file], offset);
            if (at < 0)
                continue;
            values.Add(U16(hack.Files[file], at));
            anchor = (file, offset, at);
        }
        return values.Count == 1 && values.First() is var species && species >= 1 && species <= maxSpecies ? species : -1;
    }

    /// <summary>Species and level of the static encounters and gifts of a romhack, by the keys of the editor ("index:Species", "index:Level").</summary>
    public static IReadOnlyDictionary<string, int> Statics(string gameCode, int maxSpecies, Narc clean, Narc hack)
    {
        var values = new Dictionary<string, int>();
        if (!NdsStaticsData.ByGame.TryGetValue(gameCode, out var statics))
            return values;
        for (int i = 0; i < statics.Count; i++)
        {
            int species = Species(clean, hack, statics[i].Species, maxSpecies, out _);
            if (species < 0)
                continue;
            values[i + ":Species"] = species;
            if (statics[i].Level is not { } level || level.File >= hack.Files.Count || level.File >= clean.Files.Count)
                continue;
            // The level goes right after one of the species positions; otherwise it is found by its own context.
            int at = -1;
            foreach (var p in statics[i].Species.Where(p => p.File == level.File && level.Offset - p.Offset is > 0 and <= 8))
                if (Find(clean.Files[p.File], hack.Files[p.File], p.Offset) is var s and >= 0)
                    at = s + level.Offset - p.Offset;
            if (at < 0)
                at = Find(clean.Files[level.File], hack.Files[level.File], level.Offset);
            if (at >= 0 && at < hack.Files[level.File].Length && hack.Files[level.File][at] is >= 1 and <= 100 and var value)
                values[i + ":Level"] = value;
        }
        return values;
    }
}
