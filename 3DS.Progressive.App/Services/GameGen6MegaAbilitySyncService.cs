using System.IO;
using System.Security.Cryptography;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// Installs or removes <see cref="Gen6MegaAbilitySyncPatch"/> in Pokémon X/Y: DllBattle.cro, the CRO hashes other editors left stale and static.crr
/// in one reversible transaction, over a project accredited by the common X/Y composition contract (mints, Persistent Items, Player Level Caps,
/// King's Shield and randomized data are admitted, in any order).
/// </summary>
internal sealed class GameGen6MegaAbilitySyncService : IProjectEditor
{
    internal const string ActionId = "xy.mega-ability-sync";
    private readonly GameProjectSession _project;
    private readonly Guid _owner = Guid.NewGuid();
    private readonly string _path;
    private IReadOnlyDictionary<string, string> _dependencies = new Dictionary<string, string>();
    public string Title => "Mega Ability Sync · X/Y";
    public IReadOnlyList<RecordEntry> Entries => [new(1, "Usar en combates entre dos juegos la habilidad Mega del dueño de cada Pokémon")];
    public IReadOnlyList<EditorGroup> RandomOptions => [new("Mega Ability Sync", [new("Enable", "1 = instalar · 0 = retirar. Los dos jugadores deben instalarlo; no cambia los combates sin conexión", 1, 0, 1)])];

    internal GameGen6MegaAbilitySyncService(GameProjectSession project)
    {
        if (!project.GameConfiguration.XY) throw new NotSupportedException("Este instalador de Mega Ability Sync solo admite Pokémon X o Pokémon Y.");
        _project = project; _path = Path.Combine(project.GameConfiguration.RomFS, "DllBattle.cro");
        _ = Current();
    }
    /// <summary>Read-only state for the «Mecánicas y CRO» card.</summary>
    internal static (bool Available, bool Installed, string Text) InspectProject(GameProjectSession project)
    {
        try
        {
            var service = new GameGen6MegaAbilitySyncService(project);
            bool installed = Gen6MegaAbilitySyncPatch.IsInstalled(service.Current());
            return (true, installed, installed ? "Estado: instalado." : "Estado: sin instalar.");
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { return (false, false, "No compatible con este proyecto: " + e.Message); }
    }
    private byte[] Current()
    {
        var admission = Gen6MintRuntimeDependencies.Capture(_project, requireInstalled: false, requireMintTextSlots: false);
        byte[] cro = File.ReadAllBytes(_path);
        if (Gen6MegaAbilitySyncPatch.Inspect(CroIntegrity.Rebuild(cro)) == Gen6MegaAbilitySyncPatch.State.Partial)
            throw new InvalidDataException("Mega Ability Sync X/Y está instalado parcialmente; deshazlo desde el historial.");
        admission.VerifyUnchanged(); _dependencies = admission.Dependencies;
        return cro;
    }
    public IReadOnlyList<EditorGroup> Read(int id)
    {
        if (id != 1) throw new ArgumentException("Registro inválido.");
        return [new("Estado", [new("Enable", "Mega Ability Sync instalado (1) o no (0)", Gen6MegaAbilitySyncPatch.IsInstalled(Current()) ? 1 : 0, 0, 1)])];
    }
    public EditorProposal Preview(IReadOnlyDictionary<string, int> options, IReadOnlyList<int> scope)
    {
        EditorValues.Validate(RandomOptions, options);
        if (scope.Count != 1 || scope[0] != 1) throw new ArgumentException("Selecciona Mega Ability Sync.");
        bool enable = options["Enable"] == 1;
        byte[] before = Current(), after = Gen6MegaAbilitySyncPatch.Patch(CroIntegrity.Rebuild(before), enable);
        var parameters = new Dictionary<string, string> { ["ActionId"] = ActionId, ["Enable"] = enable ? "1" : "0", ["Protocol"] = Gen6MegaAbilitySyncPatch.Protocol };
        var dependencies = _dependencies.Select(d => (d.Key, Convert.FromHexString(d.Value))).ToArray();
        string action = enable ? "Instalar Mega Ability Sync X/Y" : "Retirar Mega Ability Sync X/Y";
        if (Gen6MegaAbilitySyncPatch.IsInstalled(before) == enable) return new(_owner, action, 0, [new(_path, before, before)], [], parameters, dependencies);
        var files = new List<FileChange> { new(_path, before, after) }; var images = new List<byte[]>();
        foreach (string path in Directory.GetFiles(_project.GameConfiguration.RomFS).Where(p => Path.GetExtension(p).Equals(".cro", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
        {
            bool battle = path.Equals(_path, StringComparison.OrdinalIgnoreCase);
            byte[] source = File.ReadAllBytes(path), proposed = battle ? after : CroIntegrity.Rebuild(source); images.Add(proposed);
            if (!battle && !source.AsSpan().SequenceEqual(proposed)) files.Add(new(path, source, proposed));
        }
        string crrPath = Path.Combine(_project.GameConfiguration.RomFS, ".crr/static.crr"); byte[] crr = File.ReadAllBytes(crrPath), next = CroIntegrity.RebuildCrr(crr, images);
        if (!crr.AsSpan().SequenceEqual(next)) files.Add(new(crrPath, crr, next));
        return new(_owner, action, 0, files, Gen6MegaAbilitySyncPatch.Sites.Select(s => new BatchChange(1, "DllBattle.cro", s.Role,
            enable ? "original" : "sincronizado", enable ? "sincronizado" : "original")), parameters, dependencies);
    }
    public void Save(int id, IReadOnlyDictionary<string, int> values) => Apply(Preview(values, [id]));
    public void Apply(EditorProposal proposal)
    {
        if (proposal.Owner != _owner) throw new InvalidOperationException("La propuesta pertenece a otra sesión.");
        if (!proposal.Parameters.TryGetValue("Enable", out string? enable) || enable is not ("0" or "1")) throw new InvalidDataException("Propuesta inválida.");
        var values = new Dictionary<string, int> { ["Enable"] = enable == "1" ? 1 : 0 };
        var canonical = Preview(values, [1]);
        if (proposal.Action != canonical.Action || !proposal.Changes.SequenceEqual(canonical.Changes) || proposal.Files.Count != canonical.Files.Count || proposal.Files.Where((f, i) => f.Path != canonical.Files[i].Path
            || !f.Original().AsSpan().SequenceEqual(canonical.Files[i].Original()) || !f.Proposed().AsSpan().SequenceEqual(canonical.Files[i].Proposed())).Any())
            throw new InvalidDataException("La propuesta está obsoleta o fue alterada.");
        if (canonical.Changes.Count == 0) return;
        using var manual = ManualOperationScope.Record(this, 1, values);
        var held = new List<FileStream>();
        try
        {
            foreach (var (path, fingerprint) in canonical.Dependencies.Where(d => !canonical.Files.Any(f => StringComparer.OrdinalIgnoreCase.Equals(d.Path, f.Path))))
            {
                var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read); held.Add(stream);
                if (!SHA256.HashData(stream).AsSpan().SequenceEqual(fingerprint)) throw new IOException("Una dependencia cambió después de la vista previa: " + Path.GetFileName(path));
            }
            _project.History.Commit(canonical.Files, Title, canonical.Action, canonical.Changes, canonical.Parameters, "Mechanics");
            foreach (var file in canonical.Files) if (!File.ReadAllBytes(file.Path).AsSpan().SequenceEqual(file.Proposed())) throw new InvalidDataException("Falló la relectura: " + Path.GetFileName(file.Path));
        }
        finally { foreach (var stream in held) stream.Dispose(); }
    }
}
