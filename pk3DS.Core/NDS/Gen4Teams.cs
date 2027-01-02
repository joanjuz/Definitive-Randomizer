#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NDS;

/// <summary>
/// Trainers with several teams in Diamond, Platinum and HeartGold. The extra teams are files after the last one of the game, in the order of their
/// trainers, each with a copy of the data of the trainer; a table next to the code (see <see cref="Gen4Code"/>) says whose they are. The game takes
/// one of the teams in each battle.
/// </summary>
internal static class Gen4Teams
{
    internal const int Most = 4;

    /// <summary>Gym leaders, Elite Four, Champion, rivals and the other bosses.</summary>
    internal static bool Has(Gen5Trainer trainer) => trainer.Owner == trainer.Id && trainer.Team.Count > 0 && NdsTrainerTools.Kind(trainer.ClassName, trainer.Name) != "Normal";

    /// <summary>The scope of an operation with the other teams of its trainers.</summary>
    internal static IReadOnlySet<int>? All(Gen4Data data, IReadOnlySet<int>? scope) => scope is null || !data.HasExtraTeams ? scope
        : data.Trainers().Where(t => scope.Contains(t.Id) || scope.Contains(t.Owner)).Select(t => t.Id).ToHashSet();

    /// <summary>These trainers with this many teams each: the new ones start as the first one, and the ones left over go away.</summary>
    internal static Gen5RandomizerResult With(Gen4Data data, IReadOnlyDictionary<int, int> wanted)
    {
        var changes = new List<Gen5Change>();
        var files = new Dictionary<string, byte[]>();
        var overlays = new Dictionary<int, byte[]>();
        var trainers = data.Trainers();
        var now = trainers.GroupBy(t => t.Owner).ToDictionary(g => g.Key, g => g.OrderBy(t => t.TeamNumber).ToArray());
        if (wanted.FirstOrDefault(w => !now.TryGetValue(w.Key, out var had) || had[0].Team.Count == 0 || w.Value is < 1 or > Most) is { Key: not 0 } bad)
            throw new ArgumentException($"El entrenador {bad.Key} no puede tener {bad.Value} equipos: el máximo es {Most}.");
        if (wanted.All(w => now[w.Key].Length == w.Value))
            return new(files, changes, overlays);
        var headers = data.CopyNarc(Gen4Profile.TrainerData);
        var teams = data.CopyNarc(Gen4Profile.TrainerPokemon);
        int count = headers.Files.Count - trainers.Count(t => t.TeamNumber > 1);
        var (newHeaders, newTeams) = (headers.Files.Take(count).ToList(), teams.Files.Take(count).ToList());
        var rows = new List<(int Trainer, int First, int Count)>();
        foreach (var (id, had) in now.OrderBy(n => n.Key))
        {
            int will = wanted.TryGetValue(id, out int w) ? w : had.Length;
            if (will > 1)
                rows.Add((id, newHeaders.Count, will - 1));
            for (int n = 1; n < will; n++)
            {
                int from = n < had.Length ? had[n].Id : id;
                newHeaders.Add((byte[])headers.Files[from].Clone());
                newTeams.Add((byte[])teams.Files[from].Clone());
            }
            if (will != had.Length)
                changes.Add(new Gen5Change($"Entrenador {id} · {had[0].Label}", "Equipos distintos", had.Length, will));
        }
        byte[] arm9 = data.Arm9();
        Gen4Code.WriteTeams(data, ref arm9, id => overlays.TryGetValue(id, out var o) ? o : overlays[id] = data.ReadOverlay(id), rows);
        files[data.PathOf(Gen4Profile.TrainerData)] = Replace(headers, newHeaders);
        files[data.PathOf(Gen4Profile.TrainerPokemon)] = Replace(teams, newTeams);
        return new(files, changes, overlays) { Arm9 = arm9, RecompressOverlays = overlays.Keys.ToHashSet() };
    }

    private static byte[] Replace(Narc table, List<byte[]> files)
    {
        table.Files.Clear();
        table.Files.AddRange(files);
        return table.Write();
    }

    /// <summary>One operation after another, as only one.</summary>
    internal static Gen5RandomizerResult Then(Gen4Data data, Gen5RandomizerResult first, Func<Gen4Data, Gen5RandomizerResult> next)
    {
        var second = next(data.WithDraft(first.Files, first.Overlays, first.Arm9));
        var files = new Dictionary<string, byte[]>(first.Files);
        foreach (var (path, bytes) in second.Files)
            files[path] = bytes;
        var overlays = new Dictionary<int, byte[]>(first.Overlays);
        foreach (var (id, bytes) in second.Overlays)
            overlays[id] = bytes;
        return new(files, [.. first.Changes, .. second.Changes], overlays)
        {
            Arm9 = second.Arm9 ?? first.Arm9,
            RecompressOverlays = first.RecompressOverlays.Concat(second.RecompressOverlays).ToHashSet(),
        };
    }

    /// <summary>The teams a random operation asks for, and the operation on them.</summary>
    internal static Gen5RandomizerResult Randomize(Gen4Data data, Gen5RandomizerOptions options)
    {
        if (options.TeamVariants is < 2 or > Most)
            throw new ArgumentException($"Los equipos por entrenador deben estar entre 2 y {Most}.", nameof(options));
        if (options.Trainers == Gen5SpeciesMode.Keep)
            throw new ArgumentException("Los equipos nuevos salen al azar: para tener varios por entrenador hay que randomizar también las especies.", nameof(options));
        if (Gen4Code.Problem(data) is { } problem)
            throw new ArgumentException("Varios equipos por entrenador no disponibles: " + problem + ".", nameof(options));
        var first = With(data, data.Trainers().Where(t => options.InScope(t.Id) && Has(t)).ToDictionary(t => t.Id, _ => options.TeamVariants));
        return Then(data, first, d => Gen4Randomizer.Generate(d, options with { TeamVariants = 0 }));
    }

    /// <summary>Edits by hand, with how many teams a trainer has among them: that goes first, as the others may be in one of the new teams.</summary>
    internal static Gen5RandomizerResult Edit(Gen4Data data, IReadOnlyDictionary<string, int> edits, Func<Gen4Data, IReadOnlyDictionary<string, int>, Gen5RandomizerResult> edit)
    {
        const string key = ":Teams";
        var teams = edits.Where(e => e.Key.EndsWith(key, StringComparison.Ordinal)).ToDictionary(e => int.TryParse(e.Key[..^key.Length], out int id) ? id : throw new ArgumentException("Campo de entrenador desconocido: " + e.Key), e => e.Value);
        if (teams.Count == 0)
            return edit(data, edits);
        if (Gen4Code.Problem(data) is { } problem)
            throw new ArgumentException("Varios equipos por entrenador no disponibles: " + problem + ".", nameof(edits));
        var others = edits.Where(e => !e.Key.EndsWith(key, StringComparison.Ordinal)).ToDictionary(e => e.Key, e => e.Value);
        var first = With(data, teams);
        return others.Count == 0 ? first : Then(data, first, d => edit(d, others));
    }
}
