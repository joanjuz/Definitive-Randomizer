using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace pk3DS.Core.NX;

/// <summary>What the program of Sword/Shield does differently. Every value off is the original game.</summary>
public sealed record SwitchCodeTweaks
{
    /// <summary>Rare Candy is not spent.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool EndlessCandy { get; init; }
    /// <summary>Repel, Super Repel and Max Repel are not spent.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool EndlessRepel { get; init; }
    /// <summary>Full Restore, Max Revive and Max Elixir are not spent outside battle.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool EndlessCure { get; init; }
    /// <summary>The «fast» text speed writes the whole page at once.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool InstantText { get; init; }
    /// <summary>HP and experience bars up to four times faster, and half the wait after each message.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool FastBattles { get; init; }
    /// <summary>Held items spent in battle come back when it ends.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool PersistentItems { get; init; }
    /// <summary>The nurse heals at once, without the machine.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool QuickCenter { get; init; }
    /// <summary>Pokémon from a trade obey at any level, whatever the badges.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool TradesObey { get; init; }
    /// <summary>The dialogues of the trades do not say which Pokémon is given (<see cref="SecretNames"/>). Only texts.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool SecretTrades { get; init; }
    /// <summary>The special money shops sell one of each item.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool SinglePurchase { get; init; }
    /// <summary>With <see cref="SinglePurchase"/>, the items without limit: «50,79».</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string UnlimitedItems { get; init; }
    /// <summary>Trainers have several teams (see <see cref="SwordShieldTeams"/>). The data of the project says it, not a mechanic of its own.</summary>
    [JsonIgnore] public bool SeveralTeams { get; init; }
    /// <summary>The move reminder reads the level of the rows that are only for it; goes with the lists that have them.</summary>
    [JsonIgnore] public bool ReminderLevels { get; init; }
}

/// <summary>
/// Small changes in the program of Sword/Shield 1.3.2 (IPS32 by Build ID) and in the script of the nurse. The two programs are not the same: from the
/// middle on, Shield is 0x30 bytes further. Every word is compared with the original before it changes.
/// </summary>
public static class SwordShieldCodeTweaks
{
    public const string Algorithm = "swsh-code-tweaks-v1";
    public const string NurseScript = "bin/script/amx/pokemoncenter.amx";
    private const string Mismatch = "El código no es el del juego 1.3.2.";
    private static readonly int[] Candies = [50], Repels = [76, 77, 79], Cures = [23, 29, 41, 44];

    private readonly record struct Word(int At, uint Before, uint After);

    public static bool Supports(string titleId) => SwordShieldExeFs.Supports(titleId);

    /// <summary>The patch of the program, or null when nothing in it changes.</summary>
    public static byte[] Build(string titleId, ReadOnlySpan<byte> main, SwitchCodeTweaks tweaks)
    {
        var words = Words(titleId == "01008DB008C2C000" ? 0x30 : 0, tweaks).ToArray();
        if (words.Length == 0)
            return null;
        // The shared builder checks the title, the Build ID and the original bytes; the text is read once here for the rest.
        byte[] text = SwordSurpriseMod.ReadSegment(main, 0);
        var patches = new List<byte[]>();
        foreach (var run in Runs(words))
        {
            byte[] before = Bytes(run.Select(w => w.Before)), after = Bytes(run.Select(w => w.After));
            if (patches.Count == 0)
                patches.Add(SwordShieldExeFs.Build(titleId, main, run[0].At, before, after, "Los ajustes del programa", Mismatch));
            else if (!text.AsSpan(run[0].At, before.Length).SequenceEqual(before))
                throw new InvalidDataException(Mismatch);
            else
                patches.Add(SwordShieldExeFs.Ips(run[0].At, after));
        }
        return SwordShieldExeFs.Combine(patches);
    }

    private static IEnumerable<Word> Words(int shift, SwitchCodeTweaks t)
    {
        if (t.EndlessCandy || t.EndlessRepel || t.EndlessCure)
        {
            // Using an item from the Bag calls the function that takes it away. These calls go through a routine that leaves the chosen items alone;
            // selling, tossing, giving and the scripts keep calling the original. The routine takes the place of «SoundPostEvent3DFromCharacter», a
            // function for scripts that no script of the game calls.
            int remove = 0x1420B70 + shift, routine = 0x1475120 + shift;
            foreach (int call in new[] { 0x7B94A8, 0x7B1F2C, 0x7BA3F0, 0x7BC048 })
                yield return new(call, Branch(call, remove, true), Branch(call, routine, true));
            const int first = 23;
            ulong mask = 0;
            foreach (int item in (IEnumerable<int>)[.. t.EndlessCandy ? Candies : [], .. t.EndlessRepel ? Repels : [], .. t.EndlessCure ? Cures : []])
                mask |= 1UL << (item - first);
            uint Move(int part) => (part == 0 ? 0xD2800009u : 0xF2800009u) | (uint)part << 21 | (uint)(mask >> 16 * part & 0xFFFF) << 5;
            uint[] code =
            [
                0x12003C28,                                     // and  w8, w1, #0xFFFF
                0x51000108 | first << 10,                       // sub  w8, w8, #23
                Move(0), Move(1), Move(2), Move(3),             // x9 = the chosen items, one bit each
                0x7100FD1F,                                     // cmp  w8, #63
                0x540000A8,                                     // b.hi original
                0x9AC82529,                                     // lsr  x9, x9, x8
                0x36000069,                                     // tbz  w9, #0, original
                0x52800020,                                     // mov  w0, #1
                0xD65F03C0,                                     // ret
                Branch(routine + 48, remove, false),            // original: b remove
            ];
            for (int i = 0; i < code.Length; i++)
                yield return new(routine + 4 * i, Unused[i], code[i]);
        }
        // The game has a fourth speed, with the whole page at once, that its options never choose: the «fast» one becomes it.
        if (t.InstantText)
            yield return new(0x13BCFE4 + shift, 0x93407EA8, 0x2A5506A8);            // sxtw x8, w21 → orr w8, w21, w21, lsr #1
        if (t.TradesObey)
        {
            // The battle asks whether the Pokémon may not obey, by its trainer, its level and the badges: never. Before the part that is moved in Shield.
            yield return new(0x8A1FD0, 0xF81D0FF5, 0x2A1F03E0);                     // mov w0, wzr
            yield return new(0x8A1FD4, 0xA9014FF4, 0xD65F03C0);                     // ret
        }
        if (!t.SinglePurchase && t.UnlimitedItems is not null)
            throw new InvalidDataException("Los objetos sin límite son para la compra única, que no está activada.");
        if (t.SinglePurchase)
            foreach (var (at, before, after) in SwordShieldSinglePurchase.Words(shift, t.UnlimitedItems))
                yield return new(at, before, after);
        if (t.SeveralTeams)
            foreach (var (at, before, after) in SwordShieldTeams.Words(shift != 0))
                yield return new(at, before, after);
        if (t.ReminderLevels)
        {
            // cmp w0, level, uxth → uxtb: the two comparisons of the list and the two of the check that there is something to remember.
            yield return new(0x7AC34C, 0x6B38201F, 0x6B38001F);
            yield return new(0x7AC410, 0x6B38201F, 0x6B38001F);
            yield return new(0x13B4240 + shift, 0x6B3A201F, 0x6B3A001F);
            yield return new(0x13B42F4 + shift, 0x6B3A201F, 0x6B3A001F);
        }
        if (t.FastBattles)
        {
            // The longest move of the HP bar and of the experience bar: 30 frames → 7.
            yield return new(0x9108D0, 0x1E27D001, 0x1E23D001);
            yield return new(0x9109A4, 0x1E27D001, 0x1E23D001);
            yield return new(0x95AB74, 0x71003D1F, 0x71001D1F);                     // the pause between two pages: 15 → 7
            yield return new(0x95ABF4, 0x71000508, 0x34000248);                     // cbz  w8, end
            yield return new(0x95ABF8, 0x5400022B, 0x71000908);                     // subs w8, w8, #2
            yield return new(0x95ABFC, 0xB9063268, 0xB9063268);
            yield return new(0x95AC00, 0x540001E1, 0x540001EC);                     // b.gt end
        }
        if (t.PersistentItems)
        {
            // After a battle against a trainer the game itself gives back the items that changed hands, except the ones that are spent. Now it does it with
            // all of them and also after a wild battle, where a Pokémon that went in without an item keeps the one it got.
            yield return new(0x8DDEC0, 0x54000081, 0x54000088);                     // b.ne → b.hi: wild (0) and trainer (1)
            yield return new(0x8DE418, 0x2A0003F5, 0xB94002B7);                     // ldr  w23, [x21]: the kind of battle
            yield return new(0x8DE41C, 0x2A1F03F6, 0x2A0003F5);                     // mov  w21, w0
            yield return new(0x8DE420, 0x52800277, 0x2A1F03F6);                     // mov  w22, wzr
            yield return new(0x8DE45C, 0x2A1703E1, 0x12003C01);                     // and  w1, w0, #0xFFFF: the item before
            yield return new(0x8DE460, 0x2A0003F9, 0x2A170028);                     // orr  w8, w1, w23
            yield return new(0x8DE464, Branch(0x8DE464, 0x7EC3F0, true), 0x35000148); // cbnz w8, set
            yield return new(0x8DE468, 0x34000120, 0x1400000C);                     // b    next
            yield return new(0x8DE490, 0x2A1903E1, 0xD503201F);                     // nop
        }
    }

    // The first words of the function whose place the routine takes.
    private static readonly uint[] Unused =
        [0xD10483FF, 0xA90D67FC, 0xA90E5FF8, 0xA90F57F6, 0xA9104FF4, 0xA9117BFD, 0x910443FD, 0xAA0103F4, 0xF9400421, 0x910083E2, 0xAA0003F3, 0xA90C7FFF, 0xA90B7FFF];

    private static uint Branch(int from, int to, bool link) => (link ? 0x94000000u : 0x14000000u) | (uint)(to - from >> 2) & 0x3FFFFFF;
    private static byte[] Bytes(IEnumerable<uint> words)
    {
        var made = new List<byte>();
        Span<byte> four = stackalloc byte[4];
        foreach (uint w in words)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(four, w);
            made.AddRange(four);
        }
        return [.. made];
    }
    private static IEnumerable<Word[]> Runs(Word[] words)
    {
        var run = new List<Word>();
        foreach (var w in words)
        {
            if (run.Count > 0 && run[^1].At + 4 != w.At)
            {
                yield return [.. run];
                run.Clear();
            }
            run.Add(w);
        }
        yield return [.. run];
    }

    // ---- The nurse ------------------------------------------------------------------------------------------------------------

    private const string NurseHash = "12972D2EF01C86790BC9F2127BEE9046DDE583CAF70C88FAA16B2A05F7B5CF70";
    // The procedure of the machine: load its models, turn round, the event and the healing. Its first cells now heal and go on to the last sentence.
    private const int Machine = 6203, Heal = 5917, Farewell = 6328;

    public static bool IsNurse(ReadOnlySpan<byte> script) => Convert.ToHexString(SHA256.HashData(script)) == NurseHash;

    public static byte[] QuickNurse(byte[] script)
    {
        if (!IsNurse(script))
            throw new InvalidDataException("El guion del Centro Pokémon no es el del juego 1.3.2.");
        static long Packed(int op, int value) => (long)value << 32 | (uint)op;
        const int constant = 0xBC, local = 0xBE, call = 0x31, jump = 0x33;
        long[] cells =
        [
            Packed(constant, 1), Packed(local, 24), Packed(constant, 16), call, 8L * (Heal - (Machine + 3)), jump, 8L * (Farewell - (Machine + 5)),
        ];
        int code = BinaryPrimitives.ReadInt32LittleEndian(script.AsSpan(12)), at = code, cell = 0;
        var made = new List<byte>(script.Length);
        made.AddRange(script[..code]);
        while (at < script.Length)
        {
            int start = at;
            while ((script[at++] & 0x80) != 0) { }
            if (cell >= Machine && cell < Machine + cells.Length)
                made.AddRange(SwordShieldTutors.Encode(cells[cell - Machine]));
            else
                made.AddRange(script[start..at]);
            cell++;
        }
        byte[] result = [.. made];
        BinaryPrimitives.WriteInt32LittleEndian(result, result.Length);
        return result;
    }
}
