using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NX;

/// <summary>These trainers have this many teams, and the game takes one of them in each battle.</summary>
public sealed record SwordShieldTeamVariants(int Teams, IReadOnlyList<int> Trainers);

/// <summary>
/// Trainers with several teams in Sword/Shield 1.3.2. The other teams are files after the last trainer of the game, always the same ones for each trainer:
/// team 2 of trainer 32 is number 437 + 3·32. The last byte of trainer_data, 0 in the 437 trainers and that nothing in the game reads, says how many other
/// teams the trainer has. The program (see <see cref="Words"/>) looks there each time it prepares a battle.
/// </summary>
public static class SwordShieldTeams
{
    public const int Most = 4;
    private const int First = 437, Marked = 0x12, Others = 0x13, Last = First + 3 * (First - 1) + 2;
    private const string Folder = "bin/trainer/trainer_poke/", Prefix = "trainer_poke_";

    public static bool IsExtra(int id) => id is >= First and <= Last;
    public static int Owner(int id) => IsExtra(id) ? (id - First) / 3 : id;
    /// <summary>1 for the team of the game.</summary>
    public static int Number(int id) => IsExtra(id) ? (id - First) % 3 + 2 : 1;
    public static int Id(int owner, int number) => number == 1 ? owner : First + 3 * owner + number - 2;

    /// <summary>The number in the name of a file of a team; -1 for other files.</summary>
    public static int Team(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        return path.Contains("/trainer/trainer_", StringComparison.Ordinal) && int.TryParse(name[(name.LastIndexOf('_') + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int id) ? id : -1;
    }
    /// <summary>Whether the file is of a team that is not in the game.</summary>
    public static bool IsExtra(string path) => IsExtra(Team(path));

    /// <summary>The files with these teams added, each a copy of the one of the trainer. An empty file is a team that is no longer there.</summary>
    internal static Dictionary<string, byte[]> With(IReadOnlyDictionary<string, byte[]> source, SwordShieldTeamVariants wanted, IReadOnlyList<int> scope)
    {
        Validate(wanted);
        var made = source.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        foreach (int id in wanted.Trainers.Where(id => scope is null || scope.Contains(id)))
        {
            string data = SwordShieldTables.HeaderPath(id), team = SwordShieldTables.TeamPath(id);
            if (!source.TryGetValue(data, out var header) || !source.TryGetValue(team, out var party))
                throw new InvalidDataException($"El entrenador {id} no existe.");
            if (header.Length != 20 || header[3] == 0)
                continue;
            header = (byte[])header.Clone();
            header[Marked] = 0;
            header[Others] = 0;
            for (int n = 2; n <= Most; n++)
            {
                string extraData = SwordShieldTables.HeaderPath(Id(id, n)), extraTeam = SwordShieldTables.TeamPath(Id(id, n));
                if (n <= wanted.Teams)
                    (made[extraData], made[extraTeam]) = ((byte[])header.Clone(), (byte[])party.Clone());
                else if (source.ContainsKey(extraTeam))
                    made[extraData] = made[extraTeam] = [];
            }
            header[Others] = (byte)(wanted.Teams - 1);
            made[data] = header;
        }
        return made;
    }

    internal static void Validate(SwordShieldTeamVariants wanted)
    {
        if (wanted.Teams is < 2 or > Most)
            throw new InvalidDataException($"Los equipos por entrenador deben estar entre 2 y {Most}.");
        if (wanted.Trainers is null || wanted.Trainers.Count == 0 || wanted.Trainers.Any(id => id is < 1 or >= First) || wanted.Trainers.Distinct().Count() != wanted.Trainers.Count)
            throw new InvalidDataException("La lista de entrenadores con varios equipos no es válida.");
    }

    /// <summary>What a battle takes from its trainer (class, kind of battle, items, AI and money) is the same in all its teams.</summary>
    internal static void Finish(IReadOnlyDictionary<string, byte[]> original, IReadOnlyDictionary<string, byte[]> source, Dictionary<string, byte[]> files)
    {
        byte[] Now(string path) => files.TryGetValue(path, out var made) ? made : source[path];
        foreach (string team in source.Keys.Where(p => p.StartsWith(Folder, StringComparison.Ordinal) && IsExtra(p)).ToArray())
        {
            int id = Team(team);
            string data = SwordShieldTables.HeaderPath(id);
            if (source[team].Length > 0)
            {
                byte[] header = (byte[])Now(SwordShieldTables.HeaderPath(Owner(id))).Clone();
                header[3] = checked((byte)(Now(team).Length / 32));
                header[Marked] = header[Others] = 0;
                files[data] = header;
            }
        }
        foreach (var (path, now) in source.Where(p => Team(p.Key) >= 0).Select(p => (p.Key, Now(p.Key))).ToArray())
            if (original.TryGetValue(path, out var before) && now.AsSpan().SequenceEqual(before))
                files.Remove(path);
            else
                files[path] = now;
    }

    // ---- The program ----------------------------------------------------------------------------------------------------------

    private const int Data = 0x15215E0, Party = 0x1522AA0, LoadData = 0x1521AD0, LoadParty = 0x1521B64, Limit = 0x1522CB0, Routine = 0x14719D0, Chosen = 24;

    /// <summary>
    /// The function that prepares the team of a trainer reads trainer_data and then trainer_poke. The first call now goes to a routine that, with other
    /// teams, takes one by the clock of the console and reads the data of that team; the second one reads the Pokémon of the same team.
    /// The routine takes the place of «StickWait_», a function for scripts that no script of the game calls.
    /// </summary>
    internal static IEnumerable<(int At, uint Before, uint After)> Words(bool shield)
    {
        int here = Routine + (shield ? 0x30 : 0), moved = shield ? 0x90 : 0;
        static uint Jump(int from, int to, bool link = true) => (link ? 0x94000000u : 0x14000000u) | (uint)(to - from >> 2) & 0x3FFFFFF;
        uint[] code =
        [
            0xA9BE7BFD,                                 // stp   x29, x30, [sp, #-0x20]!
            0xB90013E2,                                 // str   w2, [sp, #0x10]
            Jump(here + 8, Data + moved),               // bl    the data of the trainer
            0x39404E88,                                 // ldrb  w8, [x20, #0x13]
            0x7900269F,                                 // strh  wzr, [x20, #0x12]
            0x34000228,                                 // cbz   w8, end
            0xD53BE029, 0xCA492529,                     // mrs   x9, cntpct_el0; eor x9, x9, x9, lsr #9
            0x11000508, 0x9AC8092A, 0x9B08A549,         // x9 = x9 % (w8 + 1)
            0x34000169,                                 // cbz   w9, end
            0xB94013E2, 0x0B020442, 0x0B090042, 0x1106D042, // w2 = 436 + 3 · trainer + w9
            0xB90013E2,                                 // str   w2, [sp, #0x10]
            0xAA1403E0, 0xAA1303E1,                     // mov   x0, x20; mov x1, x19
            Jump(here + 76, Data + moved),              // bl    the data of the team
            0xB94013E8, 0x79002688,                     // ldr   w8, [sp, #0x10]; strh w8, [x20, #0x12]
            0xA8C27BFD, 0xD65F03C0,                     // end:  ldp x29, x30, [sp], #0x20; ret
            0x79402688, 0x7100011F, 0x1A880042,         // ldrh  w8, [x20, #0x12]; cmp w8, #0; csel w2, w2, w8, eq
            Jump(here + 108, Party + moved, false),     // b     the Pokémon
        ];
        for (int i = 0; i < code.Length; i++)
            yield return (here + 4 * i, shield && i == 12 ? 0x941230BC : Unused[i], code[i]);
        int data = LoadData + moved, party = LoadParty + moved;
        yield return (data, Jump(data, Data + moved), Jump(data, here));
        yield return (party, Jump(party, Party + moved), Jump(party, here + 4 * Chosen));
        yield return (Limit + moved, 0x7106D01F, 0x711B4C1F);       // cmp w0, #436 → #1747: the last file
    }

    private static readonly uint[] Unused =
    [
        0xA9BD57F6, 0xA9014FF4, 0xA9027BFD, 0x910083FD, 0xF0008CE8, 0xF942A108, 0xF9400108, 0xF9403515, 0xF0008CE8, 0xF8484016, 0xF9443108, 0xB9400100, 0x941230A4, 0xF9404008,
        0xF100411F, 0x54000602, 0xF8287815, 0xF9404008, 0x91000508, 0xF9004008, 0xF94002A8, 0xF9400908, 0xAA0003F4, 0x52800D01, 0x321D03E2, 0xAA1503E0, 0xD63F0100, 0xAA0003F3,
    ];
}
