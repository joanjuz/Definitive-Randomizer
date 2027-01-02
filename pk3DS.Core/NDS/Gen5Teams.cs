#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NDS;

/// <summary>
/// Trainers with several teams in Black/White and their sequels. After the last trainer of the game goes a file with a number for each trainer: where its
/// other teams start and how many they are. The teams follow it, each with a copy of the data of its trainer. The signed ARM9 does not change: when it has
/// built the team it calls a function of the overlay of the field, which now may build another one (see native/nds/gen5-teams).
/// </summary>
internal static partial class Gen5Teams
{
    private const int Numbers = 2048, TableSize = 2 * Numbers, Mark = 0x5451, OutOfReach = 0x500;
    private const string Mismatch = "el código de los combates no es el esperado";

    // ---- The files ------------------------------------------------------------------------------------------------------------

    private static bool IsTable(byte[] file) => file.Length == TableSize && BinaryPrimitives.ReadUInt16LittleEndian(file) == Mark;
    /// <summary>How many files are the ones of the game; the rest are the table and the other teams.</summary>
    internal static int GameCount(IReadOnlyList<byte[]> headers) => Enumerable.Range(0, headers.Count).FirstOrDefault(i => IsTable(headers[i]), headers.Count);

    /// <summary>Whose is each of the other teams, and its number.</summary>
    internal static IReadOnlyDictionary<int, (int Owner, int Number)> Owners(IReadOnlyList<byte[]> headers)
    {
        var made = new Dictionary<int, (int, int)>();
        int table = GameCount(headers);
        for (int id = 1; table < headers.Count && id < table; id++)
        {
            int row = BinaryPrimitives.ReadUInt16LittleEndian(headers[table].AsSpan(2 * id));
            for (int n = 0; n < row >> 12; n++)
                made[(row & 0xFFF) + n] = (id, n + 2);
        }
        return made;
    }

    /// <summary>The scope of an operation with the other teams of its trainers.</summary>
    internal static IReadOnlySet<int>? All(Gen5Data data, IReadOnlySet<int>? scope) => scope is null || Owners(data.CopyNarc(Gen5Profile.TrainerData).Files).Count == 0 ? scope
        : data.Trainers().Where(t => scope.Contains(t.Id) || scope.Contains(t.Owner)).Select(t => t.Id).ToHashSet();

    /// <summary>These trainers with this many teams each: the new ones start as the first one, and the ones left over go away.</summary>
    private static Gen5RandomizerResult With(Gen5Data data, IReadOnlyDictionary<int, int> wanted)
    {
        var changes = new List<Gen5Change>();
        var files = new Dictionary<string, byte[]>();
        var overlays = new Dictionary<int, byte[]>();
        var now = data.Trainers().GroupBy(t => t.Owner).ToDictionary(g => g.Key, g => g.OrderBy(t => t.TeamNumber).ToArray());
        foreach (var (id, count) in wanted)
            if (!now.TryGetValue(id, out var had) || had[0].Team.Count == 0 || count is < 1 or > Gen4Teams.Most)
                throw new ArgumentException($"El entrenador {id} no puede tener {count} equipos: el máximo es {Gen4Teams.Most}.");
        if (wanted.All(w => now[w.Key].Length == w.Value))
            return new(files, changes, overlays);
        var headers = data.CopyNarc(Gen5Profile.TrainerData);
        var teams = data.CopyNarc(Gen5Profile.TrainerPokemon);
        int game = GameCount(headers.Files);
        byte[] table = new byte[TableSize];
        BinaryPrimitives.WriteUInt16LittleEndian(table, Mark);
        var (newHeaders, newTeams) = (new List<byte[]> { table }, new List<byte[]> { Array.Empty<byte>() });
        foreach (var (id, had) in now.OrderBy(n => n.Key))
        {
            int will = wanted.TryGetValue(id, out int w) ? w : had.Length;
            if (will > 1)
                BinaryPrimitives.WriteUInt16LittleEndian(table.AsSpan(2 * id), (ushort)(game + newHeaders.Count | will - 1 << 12));
            for (int n = 1; n < will; n++)
            {
                int from = n < had.Length ? had[n].Id : id;
                newHeaders.Add((byte[])headers.Files[from].Clone());
                newTeams.Add((byte[])teams.Files[from].Clone());
            }
            if (will != had.Length)
                changes.Add(new Gen5Change($"Entrenador {id} · {had[0].Label}", "Equipos distintos", had.Length, will));
        }
        // From this number on the sequels look for the trainers of the Key System.
        if (game + newHeaders.Count > OutOfReach)
            throw new ArgumentException($"En este juego caben {OutOfReach - game - 1} equipos adicionales y harían falta {newHeaders.Count - 1}: elige menos equipos por entrenador.");
        int overlay = data.Profile.TeamOverlay;
        if (newHeaders.Count == 1)
            (newHeaders, newTeams) = ([], []);
        else
            Install(data, overlays[overlay] = data.ReadOverlay(overlay), game);
        headers.Files.RemoveRange(game, headers.Files.Count - game);
        teams.Files.RemoveRange(game, teams.Files.Count - game);
        headers.Files.AddRange(newHeaders);
        teams.Files.AddRange(newTeams);
        files[data.PathOf(Gen5Profile.TrainerData)] = headers.Write();
        files[data.PathOf(Gen5Profile.TrainerPokemon)] = teams.Write();
        return new(files, changes, overlays) { RecompressOverlays = overlays.Keys.ToHashSet() };
    }

    private static Gen5RandomizerResult Then(Gen5Data data, Gen5RandomizerResult first, Func<Gen5Data, Gen5RandomizerResult> next)
    {
        var second = next(data.WithDraft(first.Files, first.Overlays));
        var files = new Dictionary<string, byte[]>(first.Files);
        foreach (var (path, bytes) in second.Files)
            files[path] = bytes;
        var overlays = new Dictionary<int, byte[]>(first.Overlays);
        foreach (var (id, bytes) in second.Overlays)
            overlays[id] = bytes;
        return new(files, [.. first.Changes, .. second.Changes], overlays) { RecompressOverlays = first.RecompressOverlays.Concat(second.RecompressOverlays).ToHashSet() };
    }

    /// <summary>The teams a random operation asks for, and the operation on them.</summary>
    internal static Gen5RandomizerResult Randomize(Gen5Data data, Gen5RandomizerOptions options)
    {
        if (options.TeamVariants is < 2 or > Gen4Teams.Most)
            throw new ArgumentException($"Los equipos por entrenador deben estar entre 2 y {Gen4Teams.Most}.", nameof(options));
        if (options.Trainers == Gen5SpeciesMode.Keep)
            throw new ArgumentException("Los equipos nuevos salen al azar: para tener varios por entrenador hay que randomizar también las especies.", nameof(options));
        if (Problem(data) is { } problem)
            throw new ArgumentException("Varios equipos por entrenador no disponibles: " + problem + ".", nameof(options));
        var first = With(data, data.Trainers().Where(t => options.InScope(t.Id) && Gen4Teams.Has(t)).ToDictionary(t => t.Id, _ => options.TeamVariants));
        return Then(data, first, d => Gen5Randomizer.Generate(d, options with { TeamVariants = 0 }));
    }

    /// <summary>Edits by hand, with how many teams a trainer has among them: that goes first, as the others may be in one of the new teams.</summary>
    internal static Gen5RandomizerResult Edit(Gen5Data data, IReadOnlyDictionary<string, int> edits, Func<Gen5Data, IReadOnlyDictionary<string, int>, Gen5RandomizerResult> edit)
    {
        const string key = ":Teams";
        var teams = edits.Where(e => e.Key.EndsWith(key, StringComparison.Ordinal)).ToDictionary(e => int.TryParse(e.Key[..^key.Length], out int id) ? id : throw new ArgumentException("Campo de entrenador desconocido: " + e.Key), e => e.Value);
        if (teams.Count == 0)
            return edit(data, edits);
        if (Problem(data) is { } problem)
            throw new ArgumentException("Varios equipos por entrenador no disponibles: " + problem + ".", nameof(edits));
        var others = edits.Where(e => !e.Key.EndsWith(key, StringComparison.Ordinal)).ToDictionary(e => e.Key, e => e.Value);
        var first = With(data, teams);
        return others.Count == 0 ? first : Then(data, first, d => edit(d, others));
    }

    // ---- The program ----------------------------------------------------------------------------------------------------------

    /// <summary>Why the trainers of this game cannot have several teams, or null.</summary>
    internal static string? Problem(Gen5Data data)
    {
        try
        {
            Install(data, data.ReadOverlay(data.Profile.TeamOverlay), 1);
            return null;
        }
        catch (InvalidDataException ex)
        {
            return ex.Message;
        }
    }

    private static void Install(Gen5Data data, byte[] overlay, int table)
    {
        byte[] original = data.OriginalOverlay(data.Profile.TeamOverlay), arm9 = data.ReadArm9();
        const int memory = 0x02004000;
        string archive = data.PathOf(Gen5Profile.TrainerData), pokemon = data.PathOf(Gen5Profile.TrainerPokemon);
        static byte Number(string path) => byte.Parse(path.Replace("a/", "", StringComparison.Ordinal).Replace("/", "", StringComparison.Ordinal));
        int season = Gen5SinglePurchase.Find(original, Season), prepare = Gen5SinglePurchase.Find(arm9, "........0098........021C00982968........B8594068"),
            read = Gen5SinglePurchase.Find(arm9, $"024B021C081C{Number(pokemon):X2}211847C046");
        if (season < 0 || prepare < 0 || read < 0)
            throw new InvalidDataException(Mismatch);
        // Where the overlay is in memory: the ARM9 calls this function.
        var party = Gen5SinglePurchase.Target(arm9, prepare);
        int caller = memory + prepare + 16, start = memory + Gen5SinglePurchase.Target(arm9, prepare + 16).To - season;
        // The function that reads a part of a file is next to the one that reads all of it.
        uint whole = BinaryPrimitives.ReadUInt32LittleEndian(arm9.AsSpan(read + 12));
        bool arm = (whole & 1) == 0;
        int all = (int)(whole & ~1u) - memory, part = all + (arm ? 0x28 : 0x18);
        if (all < 0 || part + 0x14 > arm9.Length || !(arm
            ? Words(arm9, part, 0xE92D4008, 0xE59DC008, 0xE58DC000) && Words(arm9, all, 0xE92D4008, 0xE3A03000, 0xE58D3000) && ArmCall(arm9, part + 12) == ArmCall(arm9, all + 12)
            : Words(arm9, part, 0xB081B518, 0x94009C04) && Words(arm9, all, 0x2300B508) && Gen5SinglePurchase.Target(arm9, part + 8) == Gen5SinglePurchase.Target(arm9, all + 6)))
            throw new InvalidDataException(Mismatch);
        var targets = Seasonal.ToDictionary(s => s.To, s => Gen5SinglePurchase.Target(original, season + s.At));
        targets[Call.Party] = (party.To + memory - start, party.Arm);
        targets[Call.LoadPart] = (part + memory - start, arm);

        int size = Season.Length / 2;
        byte[] made = new byte[size];
        Convert.FromHexString(Code).CopyTo(made, 0);
        made[Archive] = Number(archive);
        BinaryPrimitives.WriteInt32LittleEndian(made.AsSpan(Caller), caller + 4 | 1);
        BinaryPrimitives.WriteInt32LittleEndian(made.AsSpan(File), table);
        byte[] whole2 = (byte[])overlay.Clone();
        made.CopyTo(whole2, season);
        foreach (var (at, to) in Calls)
            Gen5SinglePurchase.Link(whole2, season + at, targets[to]);
        if (!overlay.AsSpan(season, size).SequenceEqual(original.AsSpan(season, size)) && !Same(overlay, whole2, season, size))
            throw new InvalidDataException("otra modificación ocupa el código de los combates");
        whole2.CopyTo(overlay, 0);
    }

    // The routine was already there, maybe with the table in another place.
    private static bool Same(byte[] now, byte[] made, int at, int size) => Enumerable.Range(0, size).All(i => i is >= File and < File + 4 || now[at + i] == made[at + i]);
    private static bool Words(byte[] code, int at, params uint[] words) => words.Select((w, i) => BinaryPrimitives.ReadUInt32LittleEndian(code.AsSpan(at + 4 * i)) == w).All(x => x);
    private static int ArmCall(byte[] code, int at) => at + 8 + ((BinaryPrimitives.ReadInt32LittleEndian(code.AsSpan(at)) << 8) >> 6);
}
