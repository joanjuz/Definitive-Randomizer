#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NX;

/// <summary>
/// The moves of the tutors of Sword/Shield 1.3.2: eight of the type tutors and eighteen of the Isle of Armor. They are constants of
/// exefs/main (changed with an IPS32 patch); the scripts of the type tutors name theirs again.
/// </summary>
public static class SwordShieldTutors
{
    public const string Algorithm = "swsh-tutors-1";
    public const int TypeCount = 8, ArmorCount = 18, Count = TypeCount + ArmorCount;
    public const string ScriptFolder = "bin/script/amx/";
    public static readonly string[] Scripts = ["waza_oshie_gattai.amx", "waza_oshie_kyuukyoku.amx", "waza_oshie_ryuuseigun.amx", "waza_oshie_special.amx"];
    // How many times each script names a move of its tutor.
    private static readonly int[] Mentions = [7, 7, 1, 1];

    public static byte[] Pack(IReadOnlyList<int> moves) => [.. moves.SelectMany(m => BitConverter.GetBytes((ushort)m))];
    public static int[] Unpack(byte[] data) => data.Length == Count * 2 ? [.. Enumerable.Range(0, Count).Select(i => (int)BitConverter.ToUInt16(data, i * 2))] : throw new InvalidDataException("Lista de tutores inválida.");

    /// <summary>The moves of an unmodified executable: they have to be the ones this patch knows.</summary>
    public static int[] Read(ReadOnlySpan<byte> main)
    {
        _ = Find(main);
        return [.. SwordShieldMachines.TypeTutorMoves, .. SwordShieldMachines.ArmorTutorMoves];
    }

    /// <summary>The patch that leaves the tutors with those moves, after checking that the executable is the supported one.</summary>
    public static byte[] Build(string titleId, ReadOnlySpan<byte> main, IReadOnlyList<int> moves)
    {
        if (moves.Count != Count || moves.Any(m => m is < 1 or > 826))
            throw new ArgumentException("Lista de tutores inválida.");
        _ = SwordShieldExeFs.Build(titleId, main, 0, [], [], "Cambiar los tutores", "El ejecutable no es el esperado.");
        var (type, armor) = Find(main);
        byte[] first = Words(moves.Take(TypeCount)), second = Words(moves.Skip(TypeCount));
        return SwordShieldExeFs.Combine(armor.Select(at => SwordShieldExeFs.Ips(at, second)).Prepend(SwordShieldExeFs.Ips(type, first)));
    }

    /// <summary>One script with other moves. Only the constants of its moves change; everything else keeps its bytes.</summary>
    public static byte[] ReplaceScript(string name, byte[] amx, IReadOnlyList<int> moves)
    {
        int script = Array.IndexOf(Scripts, name);
        if (script < 0)
            throw new ArgumentException("Guion desconocido: " + name);
        if (amx.Length < 0x38 || BinaryPrimitives.ReadInt32LittleEndian(amx) != amx.Length || BinaryPrimitives.ReadUInt16LittleEndian(amx.AsSpan(4)) != 0xF1E1 || (amx[8] & 4) == 0)
            throw new InvalidDataException(name + ": guion incompatible.");
        int code = BinaryPrimitives.ReadInt32LittleEndian(amx.AsSpan(12)), end = BinaryPrimitives.ReadInt32LittleEndian(amx.AsSpan(20)), cells = (end - code) / 8;
        var map = SwordShieldMachines.TypeTutorMoves.Select((move, i) => (move, now: moves[i])).ToDictionary(p => p.move, p => p.now);
        var made = new List<byte>(amx.Length + 16);
        made.AddRange(amx[..code]);
        int at = code, found = 0;
        for (int i = 0; i < cells; i++)
        {
            int start = at;
            long value = (amx[at] & 0x40) != 0 ? -1L << 7 | (long)(amx[at] & 0x7F) : amx[at] & 0x7F;
            while ((amx[at] & 0x80) != 0)
                value = value << 7 | (long)(amx[++at] & 0x7F);
            at++;
            // The move alone, or packed as the operand of a «push constant».
            bool packed = (value & 0xFFFFFFFF) == 0xBC;
            long move = packed ? value >> 32 : value;
            if (move is > 0 and < 2000 && map.TryGetValue((int)move, out int now))
            {
                found++;
                made.AddRange(Encode(packed ? (long)now << 32 | 0xBC : now));
            }
            else
                made.AddRange(amx[start..at]);
        }
        if (at != amx.Length || found != Mentions[script])
            throw new InvalidDataException(name + ": no es el guion del juego 1.3.2.");
        byte[] result = [.. made];
        BinaryPrimitives.WriteInt32LittleEndian(result, result.Length);
        return result;
    }

    // Seven bits per byte, the highest first; the first one carries the sign.
    internal static byte[] Encode(long value)
    {
        var bytes = new List<byte> { (byte)(value & 0x7F) };
        for (value >>= 7; value != ((bytes[^1] & 0x40) != 0 ? -1 : 0); value >>= 7)
            bytes.Add((byte)(value & 0x7F | 0x80));
        bytes.Reverse();
        return [.. bytes];
    }

    private static byte[] Words(IEnumerable<int> moves) => [.. moves.SelectMany(BitConverter.GetBytes)];

    private static (int Type, int[] Armor) Find(ReadOnlySpan<byte> main)
    {
        byte[] constants = SwordSurpriseMod.ReadSegment(main, 1);
        int start = checked((int)BinaryPrimitives.ReadUInt32LittleEndian(main[0x24..]));
        int[] type = All(constants, Words(SwordShieldMachines.TypeTutorMoves)), armor = All(constants, Words(SwordShieldMachines.ArmorTutorMoves));
        if (type.Length != 1 || armor.Length != 2)
            throw new InvalidDataException("No se encontraron las listas de los tutores en el ejecutable.");
        return (start + type[0], [.. armor.Select(a => start + a)]);
    }

    private static int[] All(byte[] data, byte[] wanted)
    {
        var found = new List<int>();
        for (int at = 0; data.AsSpan(at).IndexOf(wanted) is >= 0 and var next; at += next + 1)
            found.Add(at + next);
        return [.. found];
    }
}
