#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.Modding.Research;

/// <summary>Small rule changes of the 3DS games that live in code: code.bin and the battle module (DllBattle.cro or Battle.cro).</summary>
public sealed record CodeTweaks
{
    public bool InstantText { get; init; }
    public bool NoAffection { get; init; }
    public bool NoTrainerBag { get; init; }
    /// <summary>The HP and experience bars move four times faster, and each message of a battle waits half as long.</summary>
    public bool FastBattles { get; init; }
    public bool EndlessCandy { get; init; }
    public bool EndlessRepel { get; init; }
    public bool EndlessCure { get; init; }
    /// <summary>Experience of every battle, in percent of what the game gives.</summary>
    public int Experience { get; init; } = 100;
    /// <summary>X/Y and OR/AS: the special shops that take money sell one of each item (<see cref="Gen6SinglePurchase"/>). In the other games it is in the shops.</summary>
    public bool SinglePurchase { get; init; }
    /// <summary>The items those shops keep selling without limit, by number and in order: «50,79».</summary>
    public string Unlimited { get; init; } = "";
    /// <summary>The nurse of a Pokémon Center also gives nicknames and remembers moves (<see cref="NurseHelp3ds"/>).</summary>
    public bool NurseHelp { get; init; }
    /// <summary>X/Y and OR/AS: Pokémon from a trade obey at any level, whatever the badges. In Gen7 it is <see cref="Gen7Obedience"/>.</summary>
    public bool TradesObey { get; init; }
}

/// <summary>
/// One engine for those changes, in X/Y, OR/AS, Sun/Moon and Ultra Sun/Ultra Moon. Every place is known by game and only written when it holds the
/// original instructions or the ones this class writes; anything else blocks that change and no other. All of them can be taken off again, because
/// the original instructions are fixed. It changes neither sizes nor relocations; the caller updates the hashes of the module and static.crr.
/// </summary>
public static class CodeTweaks3ds
{
    public const string Text = nameof(CodeTweaks.InstantText), Affection = nameof(CodeTweaks.NoAffection), Bag = nameof(CodeTweaks.NoTrainerBag), Fast = nameof(CodeTweaks.FastBattles),
        Candy = nameof(CodeTweaks.EndlessCandy), Repel = nameof(CodeTweaks.EndlessRepel), Cure = nameof(CodeTweaks.EndlessCure), Exp = nameof(CodeTweaks.Experience), Single = nameof(CodeTweaks.SinglePurchase), Unlimited = nameof(CodeTweaks.Unlimited), Nurse = nameof(CodeTweaks.NurseHelp), Obey = nameof(CodeTweaks.TradesObey);
    public static readonly string[] Keys = [Text, Affection, Bag, Fast, Candy, Repel, Cure, Exp, Nurse, Obey];
    public const int LeastExperience = 10;
    public static int MostExperience(string family) => Known(family).Shifts == 2 ? 600 : 400;

    /// <summary>What «endless» covers: an item used alone and outside a battle is not taken from the Bag.</summary>
    public static readonly int[] Candies = [50], Repels = [76, 77, 79], Cures = [23, 29, 41, 44];

    private sealed record Site(int Offset, uint[] Before, uint[] After);
    /// <param name="Take">Where the function that takes items from the Bag starts, one per version.</param>
    /// <param name="Room">Where the routine of the endless items goes.</param>
    /// <param name="RoomBefore">What that place holds in the original game: empty padding, or a function that nothing uses.</param>
    /// <param name="Numerator">The constant that divides the base experience and the instruction that shifts its result.</param>
    private sealed record Game(int TextTable, int[] Take, int Room, uint[] RoomBefore, int[] Affection, uint[] AffectionBefore, Site Bag, int Numerator, int Shift, uint ShiftWord, uint ShiftRegisters, int Divisor, int Shifts, Site[] Fast);

    private const uint TakeBefore = 0xE92D40F8, Nothing = 0xE3A00000;
    private const int RoomWords = 32;
    private static readonly uint[] Letters = [2, 1, 0, 0, 1, 1, 1, 255, 2, 2, 4, 255, 2, 2, 2, 255];
    private static readonly int[] FastLetters = [6, 10, 14];
    private static readonly uint[] TakeSignature = [0xE1A05002, 0xE1A06000, 0xE1A04001, 0xE1A0200D];
    private static readonly uint[] OldBag = [0xE5D00000, 0xE3500000, 0x13500001, 0x03A00001, 0x13A00000], NewBag = [0xE5D00000, 0xE3500000, 0x13500000, 0x03A00001, 0x13A00000],
        OldMenu = [0xE3500003, 0x13500002, 0x13A00001, 0x1A000000, 0xE3A00000], NewMenu = [0xE2400001, 0xE3500002, 0x83A00001, 0x8A000000, 0xE3A00000];

    // The HP bar. X/Y and OR/AS count its frames down and move by «what is left / frames left»: four frames less each time while there are more than
    // four, then one by one, so that the last step still lands on the exact value. The others count up to a total and set the exact value at the end.
    private static readonly uint[] OldBar = [0xE5940048, 0xE3500000, 0xC2400001, 0xC5840048, 0xE5940040, 0xE594103C, 0xED941A12, 0xE0400001, 0xEE000A90, 0xEE001A10],
        NewBar = [0xE5940048, 0xE3500004, 0xC2400004, 0xD2400001, 0xE5840048, 0xE1C403DC, 0xED941A12, 0xE0411000, 0xEE001A90, 0xEE000A10];
    /// <param name="bar">The HP bar.</param><param name="exp">The step of the experience bar; it stops at its total by itself.</param>
    /// <param name="waits">The frames that a finished message stays: 24.</param>
    private static Site[] Pace(bool old, int bar, int exp, params int[] waits) =>
        [old ? new(bar, OldBar, NewBar) : new(bar, [0xB2800001], [0xB2800004]), new(exp, [0xE2800002], [0xE2800008]), .. waits.Select(w => new Site(w, [0xE3A02018], [0xE3A0200C]))];

    // X/Y have no free padding (Player Level Caps uses it): the routine takes the place of a function that nothing calls, imports or points to.
    private static readonly uint[] UnusedXy =
    [
        0xE92D4070, 0xE1A04000, 0xE590000C, 0xE1A05001, 0xEBF6D8EA, 0xE1A06000, 0xE594000C, 0xEBF6D8D9,
        0xE3550003, 0x2A000017, 0xE1A01000, 0xE1A02005, 0xE1A00006, 0xEBF72F1B, 0xE3550000, 0xE1A06000,
        0xE594000C, 0x03A01001, 0x13A01000, 0xEBF72DEF, 0xE3550001, 0xE594000C, 0x03A01001, 0x13A01000,
        0xEBF72DF8, 0xE3550002, 0xE594000C, 0x03A01001, 0x13A01000, 0xEBF72E01, 0xE594000C, 0xE1A01006
    ];
    private static readonly uint[] Empty = new uint[RoomWords];

    private static readonly Dictionary<string, Game> Games = new(StringComparer.Ordinal)
    {
        ["XY"] = new(0x448060, [0x334944], 0x29CC20, UnusedXy, [0x6DA3C], [0xEBFE4F8E], new(0xC75C8, OldBag, NewBag), 0x316A4, 0x31308, 0xE1B0A0A2, 0xE1B0A002, 700, 2, Pace(true, 0x2B914, 0x2BC94, 0x29F8C, 0x29FB8, 0x2A004)),
        ["ORAS"] = new(0x48B8AC, [0x3635D0, 0x3635C8], OrasCodePadding.TweaksStart, Empty, [0x7378C], [0xEBFE3899], new(0xD09C8, OldBag, NewBag), 0x32908, 0x3256C, 0xE1B0A0A2, 0xE1B0A002, 700, 2, Pace(true, 0x2C540, 0x2C8C0, 0x64E04, 0x64E30, 0x64E7C)),
        ["SM"] = new(0x4A6F74, [0x342518], 0x495E80, Empty, [0xB35A8, 0xB3718, 0xB3B14], [0x1BFD3A32, 0x1BFD39D6, 0x1BFD38D7], new(0x6E5AC, OldMenu, NewMenu), 0x98048, 0x97F18, 0xE1B00120, 0xE1B00000, 500, 3, Pace(false, 0x293C8, 0x2941C, 0x61D70, 0x61DA0, 0x61DF4)),
        ["USUM"] = new(0x4D407C, [0x35845C, 0x358460], 0x4B9B80, Empty, [0xB75EC, 0xB775C, 0xB7B58], [0x1BFD2A41, 0x1BFD29E5, 0x1BFD28E6], new(0x6FDB8, OldMenu, NewMenu), 0x9AF90, 0x9AE38, 0xE1B00120, 0xE1B00000, 500, 3, Pace(false, 0x2A490, 0x2A4E4, 0x63384, 0x633B4, 0x63408)),
    };
    // The battle asks whether a Pokémon of another trainer obeys: with eight badges it always does. Zero badges are enough now, so the level is never looked at.
    private static readonly uint[] ObeyBefore = [0xE3540008, 0x2A000034], ObeyAfter = [0xE3540000, 0x2A000034];
    private static int? ObeyPlace(string family) => family switch { "XY" => 0x1CC70, "ORAS" => 0x1D7E8, _ => null };
    /// <summary>Whether this change is here: in the other games the obedience is a table of levels.</summary>
    public static bool HasObedience(string? family) => family is not null && ObeyPlace(family) is not null;
    /// <summary>Where the text speeds are in code.bin, for the checks.</summary>
    public static int TextPlace(string family) => Known(family).TextTable;
    public static bool Supports(string? family) => family is not null && Games.ContainsKey(family);
    private static Game Known(string family) => Games.TryGetValue(family, out var game) ? game : throw new NotSupportedException("Este juego no tiene estas mecánicas de código.");

    /// <summary>What the project has on, and why a change cannot be written when its place holds something else.</summary>
    public static (CodeTweaks Now, IReadOnlyDictionary<string, string> Blocked) Read(string family, byte[] code, byte[] battle)
    {
        var game = Known(family); var blocked = new Dictionary<string, string>(StringComparer.Ordinal); var now = new CodeTweaks();
        const string module = "el módulo de combate", program = "code.bin";
        string Foreign(string file) => $"Otra herramienta cambió esa parte de {file}, o es otra revisión del juego.";

        var letters = Words(code, game.TextTable, Letters.Length);
        if (letters is null || Enumerable.Range(0, Letters.Length).Any(i => letters[i] != Letters[i] && !(FastLetters.Contains(i) && letters[i] == 255))
            || FastLetters.Select(i => letters[i] == 255).Distinct().Count() != 1) blocked[Text] = Foreign(program);
        else now = now with { InstantText = letters[FastLetters[0]] == 255 };

        var calls = game.Affection.Select(a => Words(battle, a, 1)?[0]).ToArray();
        if (calls.All(w => w == Nothing)) now = now with { NoAffection = true };
        else if (!calls.Select((w, i) => w == game.AffectionBefore[i]).All(x => x)) blocked[Affection] = Foreign(module);

        var bag = Words(battle, game.Bag.Offset, game.Bag.Before.Length);
        if (bag is not null && bag.SequenceEqual(game.Bag.After)) now = now with { NoTrainerBag = true };
        else if (bag is null || !bag.SequenceEqual(game.Bag.Before)) blocked[Bag] = Foreign(module);

        bool Holds(Func<Site, uint[]> what) => game.Fast.All(s => Words(battle, s.Offset, s.Before.Length) is { } w && w.SequenceEqual(what(s)));
        if (Holds(s => s.After)) now = now with { FastBattles = true };
        else if (!Holds(s => s.Before)) blocked[Fast] = Foreign(module);

        if (Percent(game, Words(battle, game.Numerator, 1)?[0], Words(battle, game.Shift, 1)?[0], MostExperience(family)) is { } percent) now = now with { Experience = percent };
        else blocked[Exp] = Foreign(module);

        if (Endless(family, game, code) is { } endless) now = now with { EndlessCandy = endless.Candy, EndlessRepel = endless.Repel, EndlessCure = endless.Cure };
        else blocked[Candy] = blocked[Repel] = blocked[Cure] = Foreign(program);

        if (!Gen6SinglePurchase.Supports(family)) blocked[Single] = "En este juego la compra única está en el editor de tiendas.";
        else if (Gen6SinglePurchase.Read(family, code) is { } single) now = now with { SinglePurchase = single.On, Unlimited = single.Unlimited };
        else blocked[Single] = Foreign(program);
        if (NurseHelp3ds.Read(family, code) is { } nurse) now = now with { NurseHelp = nurse };
        else blocked[Nurse] = Foreign(program);
        if (ObeyPlace(family) is not { } obey) blocked[Obey] = "En este juego está en «Obediencia y formas Mega».";
        else if (Words(battle, obey, 2) is { } asks && asks.SequenceEqual(ObeyAfter)) now = now with { TradesObey = true };
        else if (Words(battle, obey, 2) is not { } original || !original.SequenceEqual(ObeyBefore)) blocked[Obey] = Foreign(module);
        return (now, blocked);
    }

    /// <summary>Both files with those changes on and the others off, on copies.</summary>
    public static (byte[] Code, byte[] Battle) Apply(string family, byte[] code, byte[] battle, CodeTweaks want)
    {
        var game = Known(family); var (now, blocked) = Read(family, code, battle);
        if (want.Experience < LeastExperience || want.Experience > MostExperience(family)) throw new ArgumentException($"La experiencia debe estar entre {LeastExperience} y {MostExperience(family)} %.");
        void Free(string key) { if (blocked.TryGetValue(key, out string? why)) throw new InvalidDataException("No se modificó ningún archivo. " + why); }
        code = (byte[])code.Clone(); battle = (byte[])battle.Clone();
        if (want.InstantText != now.InstantText) { Free(Text); foreach (int i in FastLetters) Put(code, game.TextTable + i * 4, want.InstantText ? 255 : Letters[i]); }
        if (want.NoAffection != now.NoAffection) { Free(Affection); for (int i = 0; i < game.Affection.Length; i++) Put(battle, game.Affection[i], want.NoAffection ? Nothing : game.AffectionBefore[i]); }
        if (want.NoTrainerBag != now.NoTrainerBag) { Free(Bag); Put(battle, game.Bag.Offset, want.NoTrainerBag ? game.Bag.After : game.Bag.Before); }
        if (want.FastBattles != now.FastBattles) { Free(Fast); foreach (var s in game.Fast) Put(battle, s.Offset, want.FastBattles ? s.After : s.Before); }
        if (want.Experience != now.Experience) { Free(Exp); var (k, shift) = Scale(game, want.Experience); Put(battle, game.Numerator, k); Put(battle, game.Shift, shift); }
        if ((want.EndlessCandy, want.EndlessRepel, want.EndlessCure) != (now.EndlessCandy, now.EndlessRepel, now.EndlessCure))
        {
            Free(Candy); int take = TakeOf(game, code)!.Value; int[] items = Items(want.EndlessCandy, want.EndlessRepel, want.EndlessCure);
            Put(code, game.Room, items.Length == 0 ? game.RoomBefore : Routine(family, game.Room, take, items));
            Put(code, take, items.Length == 0 ? TakeBefore : Branch(take, game.Room));
        }
        if (!want.SinglePurchase) want = want with { Unlimited = "" };
        if ((want.SinglePurchase, want.Unlimited) != (now.SinglePurchase, now.Unlimited)) { Free(Single); code = Gen6SinglePurchase.Apply(family, code, want.SinglePurchase, want.Unlimited); }
        if (want.NurseHelp != now.NurseHelp) { Free(Nurse); NurseHelp3ds.Write(family, code, want.NurseHelp); }
        if (want.TradesObey != now.TradesObey) { Free(Obey); Put(battle, ObeyPlace(family)!.Value, want.TradesObey ? ObeyAfter : ObeyBefore); }
        var check = Read(family, code, battle);
        if (check.Now != want) throw new InvalidDataException("La relectura de las mecánicas no coincide; no se modificó ningún archivo.");
        return (code, battle);
    }

    /// <summary>The same file without these changes, for the patches that know the original by its hash. What is not theirs stays.</summary>
    public static byte[] OriginalCode(string family, byte[] code)
    {
        code = ReminderLevels3ds.Original(TrainerTeams3ds.Original(family, code));
        return Read(family, code, []).Now == new CodeTweaks() ? code : Apply(family, code, [], new()).Code;
    }
    public static byte[] OriginalBattle(string family, byte[] battle) => Read(family, [], battle).Now == new CodeTweaks() ? battle : Apply(family, [], battle, new()).Battle;
    /// <summary>Copy of a Gen7 code.bin with the room of the endless items filled: nobody else picks it as free space, whatever the order.</summary>
    internal static byte[] Reserved(byte[] code)
    {
        foreach (string family in new[] { "SM", "USUM" })
        {
            var game = Games[family]; var (teams, size) = TrainerTeams3ds.Room(family);
            if (TakeOf(game, code) is null || code.Length < game.Room + RoomWords * 4) continue;
            code = (byte[])code.Clone(); code.AsSpan(game.Room, RoomWords * 4).Fill(0xFF); code.AsSpan(teams, size).Fill(0xFF);
            var (nurse, most) = NurseHelp3ds.Room(family); code.AsSpan(nurse, most).Fill(0xFF); break;
        }
        return code;
    }

    /// <summary>Whether the routine of the endless items or the one of the single purchase is in this code.bin of OR/AS: the other owners of that padding leave it alone.</summary>
    internal static bool HasRoutine(string family, byte[] code) => Endless(family, Games[family], code) is { } e && (e.Candy || e.Repel || e.Cure)
        || Gen6SinglePurchase.Supports(family) && Gen6SinglePurchase.Read(family, code) is { On: true };

    // ---- experience: «value / 7» or «value / 5» is a product by a constant and a shift; both together also multiply by a percentage.
    private static (uint Constant, uint Shift) Scale(Game game, int percent)
    {
        if (percent == 100) return (game.Divisor == 700 ? 0x49249249u : 0xCCCCCCCDu, game.ShiftWord);
        // The largest shift that fits keeps the most precision. The original one is Shifts - 1. X/Y and OR/AS add the constant once more.
        for (int shift = game.Shifts - 1; shift >= 0; shift--)
        {
            ulong value = ((1UL << (32 + shift)) * (ulong)percent + (game.Shifts == 2 ? 0UL : (ulong)game.Divisor - 1)) / (ulong)game.Divisor;
            if (value <= uint.MaxValue) return ((uint)value, ShiftBy(game, shift));
        }
        throw new ArgumentOutOfRangeException(nameof(percent));
    }
    /// <summary>«lsrs rX, rY, #shift»; without a shift it is «movs rX, rY».</summary>
    private static uint ShiftBy(Game game, int shift) => shift == 0 ? game.ShiftRegisters : game.ShiftRegisters | 0x20 | (uint)shift << 7;
    private static int? Percent(Game game, uint? constant, uint? shift, int most)
    {
        if (constant is null || shift is null) return null;
        for (int percent = LeastExperience; percent <= most; percent++) if (Scale(game, percent) == (constant.Value, shift.Value)) return percent;
        return null;
    }

    // ---- endless items
    private static int[] Items(bool candy, bool repel, bool cure) => [.. candy ? Candies : [], .. repel ? Repels : [], .. cure ? Cures : []];
    private static int? TakeOf(Game game, byte[] code)
    {
        int[] found = [.. game.Take.Where(t => Words(code, t + 4, TakeSignature.Length) is { } w && w.SequenceEqual(TakeSignature))];
        return found.Length == 1 ? found[0] : null;
    }
    private static (bool Candy, bool Repel, bool Cure)? Endless(string family, Game game, byte[] code)
    {
        if (TakeOf(game, code) is not { } take || Words(code, game.Room, game.RoomBefore.Length) is not { } room) return null;
        uint first = Words(code, take, 1)![0];
        if (first == TakeBefore && room.SequenceEqual(game.RoomBefore)) return (false, false, false);
        if (first != Branch(take, game.Room)) return null;
        for (int mask = 1; mask < 8; mask++)
            if (room.SequenceEqual(Routine(family, game.Room, take, Items((mask & 1) != 0, (mask & 2) != 0, (mask & 4) != 0)))) return ((mask & 1) != 0, (mask & 2) != 0, (mask & 4) != 0);
        return null;
    }

    /// <summary>
    /// Runs before «take N of an item from the Bag»: with one of these items, one unit and neither a sale nor a battle it answers «taken» and takes
    /// nothing. A sale and a battle are told by the instructions around the call, the same in every caller of the game.
    /// </summary>
    internal static uint[] Routine(string family, int room, int take, int[] items)
    {
        var w = new List<uint> { 0xE3520001 };                              // cmp r2,#1
        int[] slots = [.. items, .. Enumerable.Repeat(items[^1], Candies.Length + Repels.Length + Cures.Length - items.Length)];
        w.Add(0);                                                          // bne original
        w.Add(0xE3510000 | (uint)slots[0]); foreach (int item in slots.Skip(1)) w.Add(0x13510000 | (uint)item);
        int notListed = w.Count; w.Add(0);                                 // bne original
        w.Add(0xE92D0030);                                                 // push {r4,r5}
        var literals = new List<(int At, uint Load, uint Value)>();
        void Load(uint instruction, uint value) { literals.Add((w.Count, instruction, value)); w.Add(0); }
        if (family is "XY" or "ORAS")
        {
            w.Add(0xE51E4008); Load(0xE59F5000, 0xE6FF2072); w.Add(0xE1540005);          // a sale or toss: «uxth r2,r2» before the call
            if (family == "XY") { w.Add(0x151E400C); w.Add(0x13C4480F); }                // a battle: «ldr r0,[rX,#0x80]» before the call
            Load(0x159F5000, 0xE5900080); w.Add(0x11540005);
        }
        else
        {
            w.Add(0xE51E4008); Load(0xE59F5000, family == "SM" ? 0xE59002F8 : 0xE59002FC); w.Add(0xE1540005); // a battle
            int battle = w.Count; w.Add(0);
            w.Add(0xE51E400C); Load(0xE59F5000, 0xE1A02006); w.Add(0xE1540005);          // the helper of the Bag: look at who called it
            w.Add(0x059D4014); w.Add(0x05144010); Load(0x059F5000, 0xE6FF2075); w.Add(0x01540005);
            w[battle] = 0x0A000000 | (uint)(w.Count - battle - 2);
        }
        w.Add(0xE8BD0030);                                                 // pop {r4,r5}
        w.Add(0x13A00001); w.Add(0x112FFF1E);                              // movne r0,#1; bxne lr
        int original = w.Count;
        w[1] = 0x1A000000 | (uint)(original - 1 - 2); w[notListed] = 0x1A000000 | (uint)(original - notListed - 2);
        w.Add(TakeBefore); w.Add(Branch(room + w.Count * 4, take + 4));
        foreach (var (at, load, value) in literals) { w[at] = load | (uint)((w.Count - at - 2) * 4); w.Add(value); }
        if (w.Count > RoomWords) throw new InvalidOperationException("La rutina no cabe.");
        while (w.Count < RoomWords) w.Add(0);
        return [.. w];
    }
    private static uint Branch(int from, int to) => 0xEA000000 | (uint)((to - from - 8) >> 2) & 0xFFFFFF;

    private static uint[]? Words(byte[] data, int offset, int count) => offset < 0 || offset + count * 4 > data.Length ? null
        : [.. Enumerable.Range(0, count).Select(i => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(offset + i * 4)))];
    private static void Put(byte[] data, int offset, params uint[] words) { for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(offset + i * 4), words[i]); }
}
