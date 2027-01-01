#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using pk3DS.Core.CTR;

namespace pk3DS.Core.Modding.Research;

/// <summary>
/// «Centro Pokémon rápido» in the 3DS games. The nurse is a common script in which one procedure turns the character, plays the machine, heals the
/// party and says what happens meanwhile. The change makes that procedure heal and return: the question before it and the farewell after it stay.
/// Only the first five cells of the procedure change and they take the same bytes, so neither the script nor its archive moves. The script is known
/// by its hash; any other one is refused.
/// </summary>
public static class NurseScript3ds
{
    /// <param name="Before">The first five cells of the procedure, as the game compresses them.</param>
    /// <param name="After">«PokePartyRecoverAll(); return 0;», with leading zero groups up to the same length.</param>
    private sealed record Script(string Archive, int Member, int Offset, string Sha256, byte[] Before, byte[] After);
    private static readonly Dictionary<string, Script> Scripts = new(StringComparer.Ordinal)
    {
        ["XY"] = new("a/0/3/1", 43, 0x966, "1CD12600D3DB6A597E9B24628716C01CD1311E15701391481E010A5722FF8367",
            [0xD0, 0x81, 0x3F, 0x0B, 0x80, 0x6C, 0x0E, 0x74], [0x81, 0x07, 0x2D, 0x00, 0x80, 0x59, 0x80, 0x30]),
        ["ORAS"] = new("a/0/2/9", 63, 0xB94, "16FD87ACF7D057BDA5E91DB91A2BDB44064762F79B63A1BA2754687D420EA910",
            [0xD0, 0x81, 0x3F, 0x0B, 0x81, 0x28, 0x0E, 0x74], [0x81, 0x07, 0x27, 0x00, 0x80, 0x59, 0x80, 0x30]),
        ["SM"] = new("a/0/9/2", 3, 0x1344, "7EB2E4AF012A2B8DEDC0009E3658316A035187F17F57F08BC5AA31B14BC8404A",
            [0x81, 0x07, 0x35, 0x00, 0x81, 0x3C, 0x80, 0xE0, 0x81, 0x24], [0x81, 0x07, 0x3E, 0x00, 0x80, 0x59, 0x80, 0x80, 0x80, 0x30]),
        ["USUM"] = new("a/0/9/2", 3, 0x15F8, "B62079C5CF22E4D22AA53BC3A017E8CB8EF901CFEB8447F0252DC313800D4F7A",
            [0x81, 0x07, 0x3B, 0x00, 0x81, 0x3C, 0xFF, 0x80, 0x81, 0x3F], [0x81, 0x07, 0x80, 0x43, 0x00, 0x80, 0x59, 0x80, 0x80, 0x30]),
    };
    private static Script Known(string family) => Scripts.TryGetValue(family, out var s) ? s : throw new NotSupportedException("Este juego no tiene este guion de la enfermera.");
    /// <summary>The archive of the common scripts, under RomFS.</summary>
    public static string Archive(string family) => Known(family).Archive;
    public static int Member(string family) => Known(family).Member;

    /// <summary>On, off, or null when the script is not the one of the game.</summary>
    public static bool? Read(string family, byte[] archive)
    {
        var s = Known(family);
        if (Place(s, archive) is not { } start) return null;
        byte[] script = archive.AsSpan(start.Offset, start.Length).ToArray();
        if (script.Length < s.Offset + s.Before.Length) return null;
        var place = script.AsSpan(s.Offset, s.Before.Length); bool on = place.SequenceEqual(s.After);
        if (on) s.Before.CopyTo(place);
        return Convert.ToHexString(SHA256.HashData(script)) == s.Sha256 ? on : null;
    }

    public static byte[] Apply(string family, byte[] archive, bool on)
    {
        if (Read(family, archive) is not { } now) throw new InvalidDataException("No se modificó ningún archivo. El guion de la enfermera no es el del juego.");
        byte[] result = (byte[])archive.Clone(); if (now == on) return result;
        var s = Known(family); (on ? s.After : s.Before).CopyTo(result, Place(s, archive)!.Value.Offset + s.Offset);
        if (Read(family, result) != on) throw new InvalidDataException("La relectura del guion no coincide; no se modificó ningún archivo.");
        return result;
    }

    private static (int Offset, int Length)? Place(Script s, byte[] archive)
    {
        try { return new GARC.MemGARC(archive).Place(s.Member); }
        catch (Exception e) when (e is IOException or ArgumentException or FormatException or IndexOutOfRangeException or OverflowException) { return null; }
    }
}
