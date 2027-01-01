#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace pk3DS.Core.Modding.Research;

/// <summary>
/// Trainers with several teams in X/Y, OR/AS, Sun/Moon and Ultra Sun/Ultra Moon. The other teams go after the last trainer of the game, each with a copy of
/// the data of its trainer. The upper half of the 32 bits of the AI, 0 in every trainer of the game, says where they start and how many they are.
/// One function builds the team of a trainer: it reads the data and then the Pokémon, and uses its number for nothing else. The routine goes where it
/// reads the data: it chooses one of the teams, reads the data of that one and leaves its number for the Pokémon. Two more instructions change: the
/// largest number the function accepts, and the reading of the AI by the function that keeps the name, which must not see the upper half.
/// </summary>
public static class TrainerTeams3ds
{
    public const int Most = 4;
    /// <summary>The program finds the teams by a number of 12 bits.</summary>
    public const int MostEntries = Limit;
    private const int Limit = 0x1000, Words = 24;
    private const uint Any = 0xFFFFFFFF;

    /// <param name="Room">Where the routine goes: padding after .text, or in X/Y a function that nothing calls, imports or points to.</param>
    /// <param name="Half">The upper half of the AI, in the data of a trainer.</param>
    private sealed record Game(int Room, string? Unused, int Half, uint Archive);
    private static readonly Dictionary<string, Game> Games = new(StringComparer.Ordinal)
    {
        ["XY"] = new(0x30BA30, "0699472D4728036E077AEB1FD8D31F8799AECFEC2394B68AA802EF6F5554D3A9", 14, 0x26),
        ["ORAS"] = new(OrasCodePadding.TeamsStart, null, 18, 0x24),
        ["SM"] = new(0x495FA0, null, 14, 0x69),
        ["USUM"] = new(0x4B9D80, null, 14, 0x6A),
    };
    private const int UnusedSize = 0xAC;
    // The part of that function the routine takes.
    private const string UnusedXy = "F0432DE914D04DE20150A0E10260A0E194809FE5247090E50340A0E10090A0E3080098E5000050E30600001A7C209FE57C109FE55E0F42E20000A0E1080098E5000050E31500000A0510A0E19CE7FFEB010070E30050A0E11000000A0010A0E1";
    public static bool Supports(string? family) => family is not null && Games.ContainsKey(family);

    // ---- The files ------------------------------------------------------------------------------------------------------------

    private static int Row(string family, byte[] header) => header.Length < Games[family].Half + 2 ? 0 : BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(Games[family].Half));

    /// <summary>Whose is each of the other teams, and its number (2 to 4). Empty when another tool uses that part of the data for something else.</summary>
    public static IReadOnlyDictionary<int, (int Owner, int Number)> Owners(string? family, IReadOnlyList<byte[]> headers) => Known(family, headers) ?? [];

    /// <summary>Whether that part of the data is empty or holds the teams of this class.</summary>
    public static bool Fits(string? family, IReadOnlyList<byte[]> headers) => Supports(family) && Known(family, headers) is not null;

    private static Dictionary<int, (int Owner, int Number)>? Known(string? family, IReadOnlyList<byte[]> headers)
    {
        var made = new Dictionary<int, (int, int)>();
        if (!Supports(family))
            return made;
        for (int id = 1; id < headers.Count; id++)
        {
            int row = Row(family!, headers[id]);
            if (row != 0 && row >> 12 is 0 or >= Most)
                return null;
            for (int n = 0; n < row >> 12; n++)
                if ((row & 0xFFF) + n is var team && (team <= id || team >= headers.Count || !made.TryAdd(team, (id, n + 2))))
                    return null;
        }
        // They are the last ones, without gaps, and have none of their own.
        return made.Count == 0 || made.Keys.Min() == headers.Count - made.Count && made.Keys.All(t => Row(family!, headers[t]) == 0) ? made : null;
    }

    /// <summary>New data for a trainer that keeps the other teams it had.</summary>
    public static byte[] Keep(string family, byte[] had, byte[] made)
    {
        int half = Games[family].Half;
        if (had.Length < half + 2 || made.Length < half + 2 || Row(family, had) == Row(family, made))
            return made;
        made = (byte[])made.Clone();
        had.AsSpan(half, 2).CopyTo(made.AsSpan(half));
        return made;
    }

    /// <summary>
    /// The tables with that many teams for those trainers, each new one a copy of the first. The trainers that are not there keep the ones they have.
    /// </summary>
    /// <param name="game">How many entries are the ones of the game.</param>
    public static (byte[][] Headers, byte[][] Teams) With(string family, IReadOnlyList<byte[]> headers, IReadOnlyList<byte[]> teams, IReadOnlyDictionary<int, int> wanted, out int game)
    {
        var had = Owners(family, headers).GroupBy(o => o.Value.Owner).ToDictionary(g => g.Key, g => g.OrderBy(o => o.Value.Number).Select(o => o.Key).ToArray());
        game = had.Count == 0 ? headers.Count : had.Values.Min(v => v[0]);
        foreach (var (id, count) in wanted)
            if (id < 1 || id >= game || count is < 1 or > Most)
                throw new ArgumentException($"El entrenador {id} no puede tener {count} equipos: el máximo es {Most}.");
        var (newHeaders, newTeams) = (headers.Take(game).Select(h => (byte[])h.Clone()).ToList(), teams.Take(game).ToList());
        int half = Games[family].Half;
        for (int id = 1; id < game; id++)
        {
            int[] now = had.GetValueOrDefault(id, []);
            int will = wanted.TryGetValue(id, out int w) ? w : now.Length + 1;
            if (will > 1)
            {
                if (newHeaders[id].Length < half + 2)
                    throw new InvalidDataException($"Los datos del entrenador {id} están incompletos.");
                byte[] Plain(int from) { byte[] copy = (byte[])headers[from].Clone(); copy[half] = copy[half + 1] = 0; return copy; }
                BinaryPrimitives.WriteUInt16LittleEndian(newHeaders[id].AsSpan(half), (ushort)(newHeaders.Count | will - 1 << 12));
                for (int n = 0; n < will - 1; n++)
                {
                    int from = n < now.Length ? now[n] : id;
                    newHeaders.Add(Plain(from));
                    newTeams.Add((byte[])teams[from].Clone());
                }
            }
            else if (now.Length > 0)
                newHeaders[id][half] = newHeaders[id][half + 1] = 0;
        }
        if (newHeaders.Count > Limit)
            throw new ArgumentException("No caben tantos equipos: elige menos equipos por entrenador.");
        return ([.. newHeaders], [.. newTeams]);
    }

    // ---- The program ----------------------------------------------------------------------------------------------------------

    private sealed record Place(int At, uint Before, uint After);

    private static uint Word(byte[] code, int at) => BinaryPrimitives.ReadUInt32LittleEndian(code.AsSpan(at));
    private static uint Jump(int from, int to, bool link) => (link ? 0xEB000000 : 0xEA000000) | ((uint)((to - from - 8) >> 2) & 0xFFFFFF);
    private static int Target(int at, uint word) => at + 8 + ((int)(word << 8) >> 6);
    /// <summary>The only place of the code with these words, or -1. <see cref="Any"/> is any word.</summary>
    private static int Find(byte[] code, params uint[] words)
    {
        int found = -1;
        for (int at = 0; at + words.Length * 4 <= code.Length; at += 4)
        {
            int i = 0;
            while (i < words.Length && (words[i] == Any || Word(code, at + 4 * i) == words[i]))
                i++;
            if (i < words.Length)
                continue;
            if (found >= 0)
                return -1;
            found = at;
        }
        return found;
    }

    /// <summary>The three instructions that change and the function that reads a file, found by the ones around them; null when something is not as in the game.</summary>
    private static (Place[] Places, int Read)? Locate(string family, byte[] code)
    {
        var game = Games[family];
        int read, max, ai;
        uint maxBefore, maxAfter, aiBefore = family == "ORAS" ? 0xE5940010 : 0xE594000C, aiAfter = family == "ORAS" ? 0xE1D401B0 : 0xE1D400BC;
        if (family is "XY" or "ORAS")
        {
            read = Find(code, 0xE3A02000 | game.Archive, 0xE1A01007, Any, 0xE1B07000, Any, Any, 0xE1A02008, 0xE1A0100B, Any, 0xE5970000);
            int check = Find(code, 0xE3560000, 0xE1A0B000, Any, 0x11500006, Any, 0xE3A02000, 0xE1A01002, 0xE1A00002, Any, 0xE3A06001);
            ai = Find(code, 0xE5856008, Any, 0xE1A01008, 0xE585000C);
            if (read < 0 || check < 0 || ai < 0 || (Word(code, check + 8) & 0xFFFFF000) != 0x159F0000)
                return null;
            read += 32;
            max = check + 16 + (int)(Word(code, check + 8) & 0xFFF);
            (maxBefore, maxAfter) = (family == "XY" ? 0x266u : 0x3B6u, (uint)Limit);
        }
        else
        {
            read = Find(code, 0xE3A03014, 0xE59D1014, 0xE1A02006, 0xE3A00000 | game.Archive, Any, 0xE3A00000 | game.Archive);
            max = Find(code, 0xE3550000, 0x0A000001, Any, 0x9A000005, 0xE3A03000, 0xE1A02003, 0xE1A01003, 0xE1A00003, Any, 0xE3A05001, 0xE5980000);
            ai = Find(code, 0xE5856000, Any, 0xE1A01007, 0xE5850004);
            if (read < 0 || max < 0 || ai < 0)
                return null;
            read += 16;
            max += 8;
            (maxBefore, maxAfter) = (family == "SM" ? 0xE3550F79 : 0xE3550FA3, 0xE3550A01);
        }
        if (max + 4 > code.Length)
            return null;
        // Installed, the call goes to the routine, whose first call goes to the function.
        uint call = Word(code, read);
        int to = Target(read, call), inside = game.Room + 8;
        if (call >> 24 != 0xEB)
            return null;
        if (to == game.Room)
            to = Target(inside, Word(code, inside));
        ai += 4;
        return ([new(read, Jump(read, to, true), Jump(read, game.Room, true)), new(max, maxBefore, maxAfter), new(ai, aiBefore, aiAfter)], to);
    }

    /// <summary>
    /// The routine. In X/Y and OR/AS it is called with the file in r0 and the data goes to r8; in the others, with the number of the file in r0, the data in r6
    /// and four more values in the stack. The function keeps the number of the team in r6 or r5. The time of the processor chooses the team.
    /// </summary>
    private static uint[] Routine(string family, int read)
    {
        var game = Games[family];
        bool old = family is "XY" or "ORAS";
        uint data = old ? 8u : 6u, id = old ? 6u : 5u, half = (uint)game.Half;
        half = (half & 0xF0) << 4 | half & 0xF;
        uint[] choose =
        [
            0xEF000028,                         // svc  0x28              the time
            0xE1D030B0 | data << 16 | half,     // ldrh r3, [data, #half]
            0xE3A01000,                         // mov  r1, #0
            0xE1C010B0 | data << 16 | half,     // strh r1, [data, #half]
            Any,                                // ldr  r1, factor
            0xE0000190,                         // mul  r0, r0, r1
            0xE1A01623,                         // mov  r1, r3, lsr #12
            0xE2811001,                         // add  r1, r1, #1
            0xE0812190,                         // umull r2, r1, r0, r1   0 is the team of the game
            0xE3510000,                         // cmp  r1, #0
        ], number =
        [
            0xE3C33A0F,                         // bic  r3, r3, #0xF000
            0xE0833001,                         // add  r3, r3, r1
            0xE2430001 | id << 12,              // sub  id, r3, #1
        ];
        List<uint> words = old ? [0xE92D4010, 0xE1A04000] : [0xE1A0800E, 0xE320F000];
        words.Add(Jump(game.Room + 8, read, true));
        words.AddRange(choose);
        words.Add(old ? 0x08BD8010u : 0x012FFF18u);   // the team of the game: done
        words.AddRange(number);
        words.AddRange(old ? [0xE1A00004, 0xE1A01000 | id, 0xE1A02008, 0xE8BD4010] : [0xE3A00000 | game.Archive, 0xE1A01000 | id, 0xE1A02006, 0xE3A03014, 0xE1A0E008]);
        words.Add(Jump(game.Room + 4 * words.Count, read, false));
        int load = words.IndexOf(Any);
        words[load] = 0xE59F1000 | (uint)(4 * (words.Count - load - 2));
        words.Add(0x9E3779B1);
        return [.. words];
    }

    private static bool Holds(byte[] code, int at, uint[] words) => at + 4 * words.Length <= code.Length && Enumerable.Range(0, words.Length).All(i => Word(code, at + 4 * i) == words[i]);
    /// <summary>Whether the program has the routine; null when some part of it is not the one of the game nor this one.</summary>
    public static bool? Read(string family, byte[] code)
    {
        var game = Games[family];
        if (game.Room + UnusedSize > code.Length || Locate(family, code) is not var (places, read))
            return null;
        if (places.All(p => Word(code, p.At) == p.After) && Holds(code, game.Room, Routine(family, read)))
            return true;
        bool free = game.Unused is null ? !code.AsSpan(game.Room, 4 * Words).ContainsAnyExcept((byte)0) : Convert.ToHexString(SHA256.HashData(code.AsSpan(game.Room, UnusedSize))) == game.Unused;
        return free && places.All(p => Word(code, p.At) == p.Before) ? false : null;
    }

    /// <summary>The program without the routine, for the patches that know the original by its hash.</summary>
    public static byte[] Original(string family, byte[] code)
    {
        if (!Supports(family) || Read(family, code) != true)
            return code;
        var places = Locate(family, code)!.Value.Places;
        code = (byte[])code.Clone();
        foreach (var p in places)
            BinaryPrimitives.WriteUInt32LittleEndian(code.AsSpan(p.At), p.Before);
        var room = code.AsSpan(Games[family].Room, 4 * Words);
        if (Games[family].Unused is null)
            room.Clear();
        else
            Convert.FromHexString(UnusedXy).CopyTo(room);
        return code;
    }
    /// <summary>Where the routine goes in Gen7, so that nobody else picks it as free space.</summary>
    internal static (int Start, int Size) Room(string family) => (Games[family].Room, 4 * Words);

    /// <summary>The program with the routine, on a copy.</summary>
    public static byte[] Install(string family, byte[] code)
    {
        switch (Read(family, code))
        {
            case true: return code;
            case null: throw new InvalidDataException("No se modificó ningún archivo. Otra herramienta cambió la parte de code.bin que prepara los combates, o es otra revisión del juego.");
        }
        var (places, read) = Locate(family, code)!.Value;
        code = (byte[])code.Clone();
        foreach (var p in places)
            BinaryPrimitives.WriteUInt32LittleEndian(code.AsSpan(p.At), (uint)p.After);
        uint[] routine = Routine(family, read);
        for (int i = 0; i < routine.Length; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(code.AsSpan(Games[family].Room + 4 * i), routine[i]);
        return code;
    }
}
