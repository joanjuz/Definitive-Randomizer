using System;
using System.Buffers.Binary;

namespace pk3DS.Core.Modding;

/// <summary>
/// Room for our routines in code.bin when the project carries the USUM Expansion. The mod fills the end of the last page of .text from
/// 0x5B9B40 on, where our move relearner and trade routines go in the original game; the bytes between the end of .text (0x5B99F0 in Ultra
/// Sun, 0x5B99F8 in Ultra Moon) and the code of the mod stay empty and belong to the same executable page.
/// </summary>
public static class UsumExpansionCode
{
    public const int CodeBase = 0x100000;
    /// <summary>Start and end of the empty room, as addresses.</summary>
    public const int Start = 0x5B99FC, End = 0x5B9B40;
    /// <summary>
    /// Where each routine goes: level caps (180 bytes), café (60), relearner (72) and trades (12). They fill the room exactly, so the
    /// table of the level caps goes in <see cref="Data"/>, the empty end of the last read-only page (0x666948-0x667000).
    /// </summary>
    public const int Caps = 0x5B99FC, Cafe = 0x5B9AB0, Learn = 0x5B9AEC, Trade = 0x5B9B34;
    public const int Data = 0x666A00, DataEnd = 0x667000;

    /// <summary>SetTokuseiNo stores the ability through a routine of the mod instead of the original strb.</summary>
    private const int AbilityStore = 0x321774;

    /// <summary>Whether this code.bin carries the USUM Expansion.</summary>
    public static bool Present(byte[] code)
    {
        if (code is null || code.Length < DataEnd - CodeBase)
            return false;
        uint word = BinaryPrimitives.ReadUInt32LittleEndian(code.AsSpan(AbilityStore - CodeBase));
        int target = AbilityStore + 8 + ((int)(word << 8) >> 6);
        return word >> 24 == 0xEB && target >= End && target < 0x5BA000;
    }

    /// <summary>
    /// Checks that this is the layout studied: the code of the mod begins right at <see cref="End"/> and every byte of the room is empty or
    /// belongs to one of <paramref name="own"/>. Returns the reason when it is not.
    /// </summary>
    public static string Problem(byte[] code, params (int Address, byte[] Bytes)[] own)
    {
        if (code is null || code.Length < End - CodeBase + 0x4C0)
            return "code.bin está incompleto.";
        if (BinaryPrimitives.ReadUInt32LittleEndian(code.AsSpan(End - CodeBase)) == 0)
            return "El código del mod no empieza donde se espera (0x5B9B40): es otra versión de USUM Expansion.";
        foreach (var (address, bytes) in own)
        {
            if (address < Start || address + bytes.Length > End)
                return "La rutina no cabe en el espacio libre que deja el mod.";
            var at = code.AsSpan(address - CodeBase, bytes.Length);
            if (at.IndexOfAnyExcept((byte)0) >= 0 && !at.SequenceEqual(bytes))
                return $"El espacio libre de code.bin (0x{address:X}) ya está ocupado por otro parche. Si son los topes de nivel de una versión anterior del editor, aplícalos otra vez y se recolocan solos.";
        }
        return null;
    }

    /// <summary>The ARM routine of <paramref name="from"/> as it must be at <paramref name="to"/>: branches out of it keep their destination.</summary>
    public static byte[] Relocate(byte[] routine, int from, int to, int codeBytes)
    {
        byte[] result = (byte[])routine.Clone();
        for (int i = 0; i < codeBytes; i += 4)
        {
            uint word = BinaryPrimitives.ReadUInt32LittleEndian(routine.AsSpan(i));
            if ((word >> 25 & 7) != 5 || word >> 28 == 0xF)
                continue;
            int target = from + i + 8 + ((int)(word << 8) >> 6);
            if (target >= from && target < from + routine.Length)
                continue;
            Branch(to + i, target, word & 0xFF000000).CopyTo(result, i);
        }
        return result;
    }

    /// <summary>A branch instruction with the condition and link bits of <paramref name="opcode"/> (0xEA000000 = b, 0xEB000000 = bl).</summary>
    public static byte[] Branch(int from, int to, uint opcode = 0xEA000000)
    {
        int distance = to - (from + 8);
        if ((distance & 3) != 0 || distance is < -0x2000000 or > 0x1FFFFFC)
            throw new ArgumentOutOfRangeException(nameof(to));
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, opcode | (uint)(distance >> 2) & 0xFFFFFF);
        return bytes;
    }
}
