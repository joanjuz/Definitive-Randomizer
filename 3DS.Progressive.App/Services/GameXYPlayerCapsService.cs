using System.IO;
using System.Security.Cryptography;
using pk3DS.Core;
using pk3DS.Core.CTR;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// Player Level Caps for the sixth generation: ten caps by badges. Omega Ruby and Alpha Sapphire use <see cref="OrasPlayerCapsPatch"/>
/// (title, ExHeader map, root getter, hooks and bridge). In X and Y (original or randomized) admission is the common XY composition contract
/// (<see cref="Gen6MintRuntimeDependencies.Capture"/>): title identity, ExHeader map, the native complement of code.bin
/// outside the typed randomizer tables, static.crs relocations, every CRO with its accredited shape, the CRR inventory,
/// item, text and icon slots. Randomized data recognized by that contract is admitted for any seed; unknown instructions,
/// cross-title files and partial installations are rejected. The native payload is the owner-accepted one.
/// </summary>
internal sealed class GameXYPlayerCapsService(GameProjectSession project)
{
    internal const string ActionId = "xy.player-level-caps";
    internal const string OrasActionId = "oras.player-level-caps";
    internal const string Section = "Mecánicas y CRO";
    internal static bool Supports(GameProjectSession project) => project.GameConfiguration.XY || project.GameConfiguration.ORAS;
    internal static string ActionOf(GameProjectSession project) => project.GameConfiguration.ORAS ? OrasActionId : ActionId;
    internal static bool IsAction(string? id) => id is ActionId or OrasActionId;
    internal static string FamilyName(bool oras) => oras ? "Rubí Omega / Zafiro Alfa" : "X/Y";
    private bool Oras => project.GameConfiguration.ORAS;
    internal string Name => "Player Level Caps · " + FamilyName(Oras);
    internal (string Label, int[] Trainers)[] Points => PointsOf(Oras);
    internal int[] Aces => AcesOf(Oras);
    internal static (string Label, int[] Trainers)[] PointsOf(bool oras) => oras ? OrasMilestones : Milestones;
    internal static int[] AcesOf(bool oras) => oras ? OrasAces : OriginalAces;
    internal static readonly (string Label, int[] Trainers)[] OrasMilestones =
        OrasPlayerCapsPatch.Milestones.Zip(new int[][] { [561], [563], [567], [569], [570], [571], [552], [572], [553, 554, 555, 556], [557] }).ToArray();
    /// <summary>Original highest levels of those trainers (identical in Omega Ruby and Alpha Sapphire).</summary>
    internal static readonly int[] OrasAces = [14, 16, 21, 28, 30, 35, 45, 46, 55, 59];
    /// <summary>Next boss for each badge count. The caps table is indexed by badges: cap[0] applies until Violeta is beaten.</summary>
    internal static readonly (string Label, int[] Trainers)[] Milestones =
    [
        ("Violeta", [6]), ("Lino", [76]), ("Corelia", [21]), ("Amaro", [22]), ("Lem", [23]), ("Valeria", [24]),
        ("Ástrid", [25]), ("Édel", [26]), ("Alto Mando", [187, 269, 270, 271]), ("Dianta", [276]),
    ];
    /// <summary>Original aces of the milestone trainers (identical in X and Y). Starting values only, not a preset.</summary>
    internal static readonly int[] OriginalAces = [12, 25, 32, 34, 37, 42, 48, 59, 65, 68];
    private const int RareCandy = 50;
    // Rare Candy (ID 50) record without its two price bytes, identical in stock X and Y. The caps hook the item's
    // own preflight and level-up routine; any other change to its effect fields is not accredited.
    private const string RareCandyShape = "9AF4AD158A9C4C6A8D0379852E6AE29AA571F953088F5B332522AFA0CE170609";
    private readonly Guid _owner = Guid.NewGuid();

    internal sealed record Snapshot(ulong Title, Gen6XYPlayerCapsPatch.State State, int[]? Caps, Dictionary<string, string> Paths,
        Dictionary<string, byte[]> Current, IReadOnlyList<(string Path, byte[] Fingerprint)> Dependencies, Action VerifyUnchanged);
    internal sealed record Proposal(Guid Owner, int[]? Caps, IReadOnlyList<FileChange> Files, IReadOnlyList<(string Path, byte[] Fingerprint)> Dependencies, string Report);

    private static void Need(bool condition, string message) { if (!condition) throw new InvalidDataException(message); }
    private static string Hash(byte[] b) => Convert.ToHexString(SHA256.HashData(b));
    internal static string TitleName(ulong title) => title switch { 0x0004000000055E00UL => "Pokémon Y", RareCandyMultiUsePatch.OmegaRubyTitleId => "Pokémon Rubí Omega", RareCandyMultiUsePatch.AlphaSapphireTitleId => "Pokémon Zafiro Alfa", _ => "Pokémon X" };

    internal static string RareCandyFingerprint(byte[] record) => Hash(record.AsSpan(2).ToArray());

    private Snapshot InspectOras()
    {
        var config = project.GameConfiguration;
        string Root(string name, params string[] names) => names.Select(n => Path.Combine(project.ProjectRoot, n)).FirstOrDefault(File.Exists) ?? throw new FileNotFoundException("Falta " + name + ".");
        var paths = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ncch"] = Path.GetFullPath(Root("la cabecera NCCH", "ncchheader.bin", "HeaderNCCH0.bin", "HeaderNCCH.bin")),
            ["exheader"] = Path.GetFullPath(Root("el ExHeader", "exheader.bin", "DecryptedExHeader.bin", "ExHeader.bin")),
            ["code"] = Path.GetFullPath(GamePlayerLevelCapService.Find(config.ExeFS, "code.bin", false)),
            ["crr"] = Path.GetFullPath(Path.Combine(config.RomFS, ".crr/static.crr")),
        };
        foreach (string cro in Directory.GetFiles(config.RomFS).Where(f => Path.GetExtension(f).Equals(".cro", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
            paths["cro:" + Path.GetFileName(cro)] = Path.GetFullPath(cro);
        Need(paths.ContainsKey("cro:DllBattle.cro"), "Falta DllBattle.cro con su nombre físico exacto.");
        var current = paths.ToDictionary(p => p.Key, p => File.ReadAllBytes(p.Value), StringComparer.Ordinal);
        ulong title = RareCandyMultiUsePatch.ReadTitleId(current["ncch"]) ?? 0;
        OrasPlayerCapsPatch.RequireExheader(current["exheader"], RequireOras(title));
        var state = OrasPlayerCapsPatch.Inspect(current["code"], current["cro:DllBattle.cro"], title, out int[]? caps);
        Need(state != Gen6XYPlayerCapsPatch.State.Partial, "Player Level Caps está instalado parcialmente; deshazlo desde el historial.");
        var dependencies = paths.Select(p => (Path: p.Value, Fingerprint: SHA256.HashData(current[p.Key]))).OrderBy(d => d.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        return new(title, state, caps, paths, current, dependencies, () =>
        {
            foreach (var d in dependencies) Need(SHA256.HashData(File.ReadAllBytes(d.Path)).AsSpan().SequenceEqual(d.Fingerprint), "Un recurso cambió durante la acreditación: " + Path.GetFileName(d.Path));
        });
    }
    private static ulong RequireOras(ulong title) { _ = OrasPlayerCapsPatch.Hooks(title); return title; }

    internal Snapshot Inspect()
    {
        if (Oras) return InspectOras();
        Need(project.GameConfiguration.XY, "Player Level Caps X/Y solo admite Pokémon X o Y.");
        var admission = Gen6MintRuntimeDependencies.Capture(project, requireInstalled: false, requireMintTextSlots: false);
        var config = project.GameConfiguration;
        var paths = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["ncch"] = Path.GetFullPath(Gen6MintRuntimeDependencies.Header(project.ProjectRoot, "ncchheader.bin", "HeaderNCCH0.bin", "HeaderNCCH.bin")),
            ["exheader"] = Path.GetFullPath(Gen6MintRuntimeDependencies.Header(project.ProjectRoot, "exheader.bin", "DecryptedExHeader.bin", "ExHeader.bin")),
            ["code"] = Path.GetFullPath(Gen6MintRuntimeDependencies.CodePath(project)),
            ["crr"] = Path.GetFullPath(Path.Combine(config.RomFS, ".crr/static.crr")),
            ["items"] = Path.GetFullPath(Path.Combine(config.RomFS, "a/2/2/0")),
        };
        foreach (string cro in Directory.GetFiles(config.RomFS).Where(f => Path.GetExtension(f).Equals(".cro", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal))
            paths["cro:" + Path.GetFileName(cro)] = Path.GetFullPath(cro);
        Need(paths.ContainsKey("cro:DllBattle.cro"), "Falta DllBattle.cro con su nombre físico exacto.");
        var current = paths.ToDictionary(p => p.Key, p => File.ReadAllBytes(p.Value), StringComparer.Ordinal);
        // Every file read here must be the one the contract accredited.
        foreach (var path in paths.Values.Where(p => admission.Dependencies.ContainsKey(p)))
            Need(Hash(File.ReadAllBytes(path)) == admission.Dependencies[path], "Un recurso cambió durante la acreditación: " + Path.GetFileName(path));
        var state = Gen6XYPlayerCapsPatch.Inspect(current["code"], current["cro:DllBattle.cro"], current["exheader"], out int[]? caps);
        Need(state != Gen6XYPlayerCapsPatch.State.Partial, "Player Level Caps X/Y está instalado parcialmente; deshazlo desde el historial.");
        var items = new GARC.MemGARC(current["items"]).Files;
        Need(items.Length == 718 && items[RareCandy].Length == 36 && RareCandyFingerprint(items[RareCandy]) == RareCandyShape,
            "El Caramelo Raro (ID 50) tiene cambios distintos del precio; no se acredita el bloqueo sin consumo.");
        var dependencies = admission.Dependencies.Select(d => (Path: d.Key, Fingerprint: Convert.FromHexString(d.Value)))
            .Concat(paths.Select(p => (Path: p.Value, Fingerprint: SHA256.HashData(current[p.Key]))))
            .GroupBy(d => d.Path, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).OrderBy(d => d.Path, StringComparer.OrdinalIgnoreCase).ToArray();
        admission.VerifyUnchanged();
        return new(admission.TitleId, state, caps, paths, current, dependencies, admission.VerifyUnchanged);
    }

    /// <summary>Install or update (caps) or remove (null). CRO hashes left stale by other editors are repaired and the CRR
    /// is rebuilt from the complete inventory inside the same reversible transaction.</summary>
    internal Proposal Preview(IReadOnlyList<int>? caps)
    {
        if (caps is not null) Gen6XYPlayerCapsPatch.ValidateCaps(caps, Points.Select(p => p.Label).ToArray());
        var s = Inspect();
        var desired = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (Oras)
        {
            (desired["code"], desired["battle"]) = OrasPlayerCapsPatch.Build(s.Current["code"], s.Current["cro:DllBattle.cro"], s.Title, caps);
            desired["exheader"] = s.Current["exheader"]; desired["ncch"] = s.Current["ncch"];
        }
        else BuildXY(s, caps, desired);
        var croKeys = s.Paths.Keys.Where(k => k.StartsWith("cro:", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToArray();
        foreach (string key in croKeys) desired[key] = key == "cro:DllBattle.cro" ? desired["battle"] : CroIntegrity.Rebuild(s.Current[key]);
        desired["crr"] = CroIntegrity.RebuildCrr(s.Current["crr"], croKeys.Select(k => desired[k]).ToArray());
        var order = new[] { "code", "exheader", "ncch" }.Concat(croKeys).Append("crr");
        var files = order.Select(k => new FileChange(s.Paths[k], s.Current[k], desired[k])).Where(f => f.Changed).ToArray();
        string action = caps is null ? "Retirar" : s.State == Gen6XYPlayerCapsPatch.State.Installed ? "Actualizar" : "Instalar";
        string report = action + " Player Level Caps · " + TitleName(s.Title) + "\n" + (caps is null ? "Retirada completa: instrucciones, rutina y puente originales."
            : string.Join(" · ", Points.Select((m, i) => m.Label + " " + caps[i])) + " · postgame 100")
            + "\n" + string.Join("\n", files.Select(f => Path.GetFileName(f.Path) + ": " + Hash(f.Original())[..12] + " → " + Hash(f.Proposed())[..12]));
        s.VerifyUnchanged();
        return new(_owner, caps?.ToArray(), files, s.Dependencies, report);
    }

    private static void BuildXY(Snapshot s, IReadOnlyList<int>? caps, Dictionary<string, byte[]> desired)
    {
        byte[] code = Gen6XYPlayerCapsPatch.NormalizeCode(s.Current["code"]);
        byte[] battle = CroIntegrity.Rebuild(Gen6XYPlayerCapsPatch.NormalizeBattle(s.Current["cro:DllBattle.cro"]));
        byte[] ex = Gen6XYPlayerCapsPatch.NormalizeExheader(s.Current["exheader"]);
        if (caps is not null)
        {
            code = Gen6XYPlayerCapsPatch.PatchCode(code, caps);
            battle = Gen6XYPlayerCapsPatch.PatchBattle(battle);
            ex = Gen6XYPlayerCapsPatch.PatchExheader(ex, true);
        }
        if (Gen6MegaAbilitySyncPatch.IsInstalled(s.Current["cro:DllBattle.cro"])) battle = Gen6MegaAbilitySyncPatch.Patch(battle, true);
        byte[] ncch = ex.AsSpan().SequenceEqual(s.Current["exheader"]) ? s.Current["ncch"] : Gen6XYPlayerCapsPatch.RehashHeader(s.Current["ncch"], s.Current["exheader"], ex);
        desired["code"] = code; desired["exheader"] = ex; desired["ncch"] = ncch; desired["battle"] = battle;
        if (caps is not null)
        {
            Need(Gen6XYPlayerCapsPatch.Inspect(code, battle, ex, out var check) == Gen6XYPlayerCapsPatch.State.Installed && check!.SequenceEqual(caps), "Falló la verificación de la propuesta.");
            Need(Gen6PersistentItemsPatcher.Inspect(battle) != Gen6PersistentItemsPatcher.State.Partial, "La propuesta alteraría Persistent Items.");
        }
        else Need(Gen6XYPlayerCapsPatch.Inspect(code, battle, ex, out _) == Gen6XYPlayerCapsPatch.State.Original, "Falló la verificación de la retirada.");
    }

    internal void Apply(Proposal proposal)
    {
        Need(proposal.Owner == _owner, "La propuesta pertenece a otra sesión.");
        var canonical = Preview(proposal.Caps);
        Need(canonical.Files.Count == proposal.Files.Count && canonical.Files.Zip(proposal.Files).All(p => p.First.Path == p.Second.Path
            && p.First.Fingerprint.AsSpan().SequenceEqual(p.Second.Fingerprint) && p.First.Proposed().AsSpan().SequenceEqual(p.Second.Proposed())), "La vista previa está obsoleta.");
        Need(canonical.Dependencies.Count == proposal.Dependencies.Count && canonical.Dependencies.Zip(proposal.Dependencies).All(p => p.First.Path == p.Second.Path
            && p.First.Fingerprint.AsSpan().SequenceEqual(p.Second.Fingerprint)), "Las dependencias cambiaron después de la vista previa.");
        if (canonical.Files.Count == 0) return;
        var held = new List<FileStream>();
        try
        {
            foreach (var d in canonical.Dependencies.Where(d => !canonical.Files.Any(f => StringComparer.OrdinalIgnoreCase.Equals(f.Path, d.Path))))
            {
                var stream = new FileStream(d.Path, FileMode.Open, FileAccess.Read, FileShare.Read); held.Add(stream);
                Need(SHA256.HashData(stream).AsSpan().SequenceEqual(d.Fingerprint), "Dependencia modificada: " + Path.GetFileName(d.Path));
            }
            var caps = proposal.Caps;
            string title = "Player Level Caps " + (Oras ? "Rubí Omega / Zafiro Alfa" : "X/Y") + (caps is null ? " · retirar" : " · instalar o actualizar");
            project.History.Commit(canonical.Files, Section, title,
                (caps ?? []).Select((v, i) => new BatchChange(i, Points[i].Label, "Cap", "", v.ToString())).ToArray(),
                new Dictionary<string, string> { ["ActionId"] = ActionOf(project), ["Caps"] = caps is null ? "" : string.Join(",", caps), ["Enable"] = caps is null ? "0" : "1" }, "Mechanics");
            foreach (var file in canonical.Files)
                Need(File.ReadAllBytes(file.Path).AsSpan().SequenceEqual(file.Proposed()), "Falló la relectura: " + Path.GetFileName(file.Path));
        }
        finally { foreach (var stream in held) stream.Dispose(); }
    }

    /// <summary>Non-interactive install/update used by Global Template and Batch.</summary>
    internal static void Ensure(GameProjectSession project, IReadOnlyList<int> caps)
    {
        var service = new GameXYPlayerCapsService(project);
        service.Apply(service.Preview(caps));
        var after = new GameXYPlayerCapsService(GameProjectSession.Open(project.ProjectRoot, false)).Inspect();
        Need(after.State == Gen6XYPlayerCapsPatch.State.Installed && after.Caps!.SequenceEqual(caps), "Player Level Caps X/Y no quedó instalado con la tabla solicitada.");
    }

    /// <summary>
    /// Caps from Trainer Level Caps rules: an enabled rule with an explicit cap gives that cap; an enabled "Ace" (0) rule
    /// gives the trainer's current ace. The Elite Four use the highest of their four rules. Milestones without a rule keep
    /// the current value; the result never goes backwards. Postgame stays at 100 (native Hall of Fame flag).
    /// </summary>
    internal static int[] FromTrainerRules(IReadOnlyList<int> current, IEnumerable<(int Id, bool Use, int Cap, int Ace)> rules, out int updated, bool oras = false)
    {
        var points = PointsOf(oras);
        Need(current.Count == points.Length, "Se necesitan diez caps.");
        var byId = rules.Where(r => r.Use).GroupBy(r => r.Id).ToDictionary(g => g.Key, g => g.Last());
        var result = current.ToArray(); updated = 0;
        for (int i = 0; i < points.Length; i++)
        {
            var levels = points[i].Trainers.Where(byId.ContainsKey).Select(id => byId[id].Cap > 0 ? byId[id].Cap : byId[id].Ace).Where(v => v is >= 1 and <= 100).ToArray();
            if (levels.Length == 0) continue;
            int level = levels.Max();
            if (result[i] != level) { result[i] = level; updated++; }
        }
        for (int i = 1; i < result.Length; i++) result[i] = Math.Max(result[i], result[i - 1]);
        Gen6XYPlayerCapsPatch.ValidateCaps(result);
        return result;
    }
}
