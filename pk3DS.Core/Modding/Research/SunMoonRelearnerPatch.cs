#nullable enable
using System;
using System.IO;
using System.Linq;

namespace pk3DS.Core.Modding.Research;

/// <summary>
/// Move reminder in the Pokémon Center cafés of Sun and Moon: the Ultra Sun / Ultra Moon patch with every site located again in this
/// code.bin (identical in both games). Talking to a café opens the relearner's own script (0x157C), and only the moves of the current level
/// or below are listed. Three hooks and two routines at the end of the zero padding of .text; the only variable is the last word of the
/// .bss page. Pure byte operations: all or nothing, unknown instructions are refused.
/// </summary>
public static class SunMoonRelearnerPatch
{
    public const string Engine = "SunMoonRelearnerPatch";
    public const int Learn = 0x495F00, Cafe = 0x495F60;
    private const int CafeHook = 0x28C128, LearnHook = 0x32DA90, CheckHook = 0x32DC14, SkipMove = 0x32DD00, GetLevel = 0x21B6E4;
    private const uint Pointer = 0x6A2FFC, Base = 0x100000;
    private const int CodeLength = 5713920;

    private static uint B(int from, int to, bool link = false) => (link ? 0xEB000000u : 0xEA000000u) | ((uint)((to - from - 8) >> 2) & 0xFFFFFF);
    private static readonly (int At, uint Original, uint Patched)[] Hooks =
    [
        (CafeHook, 0xE92D4FF0, B(CafeHook, Cafe)),
        (LearnHook, 0xE92D43F0, B(LearnHook, Learn)),
        (CheckHook, 0xE3500002, B(CheckHook, Learn + 0x10)),
    ];
    private static readonly uint[] LearnWords =
    [
        0xE92D43F0, 0xE59F4038, 0xE5841000, B(Learn + 12, LearnHook + 4),                 // keep the Pokémon the list is for
        0xE92D401F, 0xE1A04000, 0xE59F0024, 0xE5900000, B(Learn + 32, GetLevel, true),    // its level
        0xE1500004, 0xBA000000, 0xEA000001,
        0xE8BD401F, B(Learn + 52, SkipMove),                                              // a move of a later level: next one
        0xE8BD401F, 0xE3500002, B(Learn + 64, CheckHook + 4), Pointer,
    ];
    private static readonly uint[] CafeWords =
    [
        0xE92D0004, 0xE59F2024, 0xE1510002, 0xBA000004, 0xE59F201C, 0xE1510002, 0xCA000001, 0xEAFFFFFF, 0xE59F1010,
        0xE8BD0004, 0xE92D4FF0, B(Cafe + 44, CafeHook + 4), 0x14AA, 0x14B8, 0x157C,
    ];
    private static uint Word(byte[] b, int at) => BitConverter.ToUInt32(b, at);
    private static bool Holds(byte[] code, int at, uint[] words) => Enumerable.Range(0, words.Length).All(i => Word(code, at + i * 4) == words[i]);
    private static bool Empty(byte[] code, int at, uint[] words) => !code.AsSpan(at, words.Length * 4).ContainsAnyExcept((byte)0);

    /// <summary>True installed, false original; anything else throws with its reason.</summary>
    public static bool IsInstalled(byte[] code)
    {
        if (code.Length != CodeLength) throw new InvalidDataException("code.bin no está descomprimido o no es la revisión acreditada de Sol y Luna.");
        int own = Hooks.Count(h => Word(code, h.At) == h.Patched), original = Hooks.Count(h => Word(code, h.At) == h.Original);
        if (own + original != Hooks.Length) throw new InvalidDataException("Otra modificación ocupa una instrucción que necesita el recordador; no se sobrescribe.");
        // The two functions the routine leads to.
        if (Word(code, SkipMove) != 0xE5950208 || Word(code, SkipMove + 4) != 0xE2844001) throw new InvalidDataException("La lista de movimientos no es la acreditada: otra revisión o una modificación.");
        bool routines = Holds(code, Learn, LearnWords) && Holds(code, Cafe, CafeWords), free = Empty(code, Learn, LearnWords) && Empty(code, Cafe, CafeWords);
        if (own == Hooks.Length && routines) return true;
        if (own == 0 && free) return false;
        throw new InvalidDataException(own == 0 ? "El espacio de código del recordador contiene datos ajenos." : "El recordador está instalado solo en parte; deshazlo desde el historial.");
    }

    public static byte[] Install(byte[] code)
    {
        if (IsInstalled(code)) return code;
        byte[] result = (byte[])code.Clone();
        void Put(int at, uint word) => BitConverter.GetBytes(word).CopyTo(result, at);
        for (int i = 0; i < LearnWords.Length; i++) Put(Learn + i * 4, LearnWords[i]);
        for (int i = 0; i < CafeWords.Length; i++) Put(Cafe + i * 4, CafeWords[i]);
        foreach (var hook in Hooks) Put(hook.At, hook.Patched);
        if (!IsInstalled(result)) throw new InvalidDataException("La relectura del recordador no coincide.");
        return result;
    }
}
