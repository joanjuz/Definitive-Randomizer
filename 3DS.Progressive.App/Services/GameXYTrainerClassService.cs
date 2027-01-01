using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using pk3DS.Core;
using pk3DS.Core.CTR;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// Restores the original trainer class of Pokémon X/Y trainers without randomizing their teams again. Only byte 1 of each
/// 20-byte trdata record (a/0/3/8) changes; species, levels, moves, abilities, items, battle rules and every other field stay
/// as they are. The original classes are the accredited table of both titles (Data/xy-trainer-classes.json, identical in X and
/// Y, with the SHA-256 of its source trdata), matched by trainer ID, never by translated names.
/// </summary>
internal sealed class GameXYTrainerClassService(GameProjectSession project)
{
    internal const string ActionId = "xy.trainer-classes.restore";
    internal const string Title = "Restaurar clases de entrenador X/Y";
    private readonly Guid _owner = Guid.NewGuid();
    internal sealed record Change(int Id, string Trainer, int From, int To, string FromName, string ToName);
    internal sealed record Proposal(Guid Owner, string Path, byte[] Fingerprint, byte[][] Records, IReadOnlyList<Change> Changes, string Report);

    private static void Need(bool condition, string message) { if (!condition) throw new InvalidDataException(message); }

    private static byte[]? _classes;
    /// <summary>Original class per trainer ID (index 0 is unused).</summary>
    internal static byte[] OriginalClasses()
    {
        if (_classes is null)
        {
            using var stream = typeof(GameXYTrainerClassService).Assembly.GetManifestResourceStream("ThreeDS.Progressive.xy-trainer-classes.json")
                ?? throw new InvalidDataException("Falta la tabla de clases originales de X/Y.");
            using var doc = JsonDocument.Parse(stream);
            byte[] classes = Convert.FromHexString(doc.RootElement.GetProperty("classes").GetString()!);
            Need(doc.RootElement.GetProperty("records").GetInt32() == 785 && classes.Length == 784, "Tabla de clases X/Y incompleta.");
            _classes = [0, .. classes];
        }
        return _classes;
    }

    /// <summary>Pure restoration over the trdata records; validates the X/Y structure and touches only class bytes.</summary>
    internal static (byte[][] Records, List<(int Id, int From, int To)> Changes) Restore(byte[][] records)
    {
        byte[] original = OriginalClasses();
        var teams = pk3DS.Core.Modding.Research.TrainerTeams3ds.Owners("XY", records);
        Need(records.Length - teams.Count == original.Length, "trdata no tiene los 785 registros de X/Y; no se restaura una estructura distinta.");
        Need(records[0].Length is 0 or 16 or 20, "Registro reservado ID 0 inesperado.");
        var output = records.Select(r => (byte[])r.Clone()).ToArray(); var changes = new List<(int, int, int)>();
        for (int id = 1; id < records.Length; id++)
        {
            Need(records[id].Length == 20, "Registro de entrenador " + id + " con tamaño inesperado.");
            byte own = original[teams.TryGetValue(id, out var team) ? team.Owner : id];
            if (records[id][1] == own) continue;
            changes.Add((id, records[id][1], own)); output[id][1] = own;
        }
        for (int id = 0; id < records.Length; id++)
            for (int i = 0; i < records[id].Length; i++)
                Need(i == 1 && id > 0 || records[id][i] == output[id][i], "La restauración tocaría bytes ajenos a la clase.");
        return (output, changes);
    }

    internal Proposal Preview()
    {
        Need(project.GameConfiguration.XY, "La restauración de clases solo admite Pokémon X/Y.");
        ulong title = Gen6MintRuntimeDependencies.Title(project);
        var reference = project.GameConfiguration.GetGARCReference("trdata");
        string path = Path.GetFullPath(Path.Combine(project.GameConfiguration.RomFS, reference.Reference));
        byte[] source = File.ReadAllBytes(path);
        var (records, changes) = Restore(new GARC.MemGARC(source).Files);
        byte[] built = GarcTransaction.Build(source, reference, records);
        var check = new GARC.MemGARC(built).Files;
        Need(check.Length == records.Length && check.Zip(records).All(p => p.First.AsSpan().SequenceEqual(p.Second)), "Falló la verificación del archivo reconstruido.");
        string[] names = project.GameConfiguration.GetText(TextName.TrainerNames), classes = project.GameConfiguration.GetText(TextName.TrainerClasses);
        string Class(int c) => c < classes.Length ? classes[c] : "#" + c;
        var rows = changes.Select(c => new Change(c.Id, c.Id < names.Length ? names[c.Id] : "Entrenador " + c.Id, c.From, c.To, Class(c.From), Class(c.To))).ToArray();
        string report = (title == 0x0004000000055E00UL ? "Pokémon Y" : "Pokémon X") + $" · {rows.Length} clases por restaurar; equipos, niveles, movimientos, objetos y reglas sin cambios."
            + (rows.Length == 0 ? "" : "\n" + string.Join("\n", rows.Take(40).Select(r => $"#{r.Id:000} {r.Trainer}: {r.FromName} → {r.ToName}")) + (rows.Length > 40 ? $"\n… y {rows.Length - 40} más." : ""));
        return new(_owner, path, SHA256.HashData(source), records, rows, report);
    }

    internal void Apply(Proposal proposal)
    {
        Need(proposal.Owner == _owner, "La propuesta pertenece a otra sesión.");
        var canonical = Preview();
        Need(canonical.Path == proposal.Path && canonical.Fingerprint.AsSpan().SequenceEqual(proposal.Fingerprint) && canonical.Changes.SequenceEqual(proposal.Changes), "La vista previa está obsoleta.");
        if (canonical.Changes.Count == 0) return;
        project.History.CommitGarc(canonical.Path, project.GameConfiguration.GetGARCReference("trdata"), canonical.Fingerprint, canonical.Records, "Entrenadores", Title,
            canonical.Changes.Select(c => new BatchChange(c.Id, c.Trainer, "Clase", c.FromName, c.ToName)),
            new Dictionary<string, string> { ["ActionId"] = ActionId, ["Count"] = canonical.Changes.Count.ToString() });
    }
}
