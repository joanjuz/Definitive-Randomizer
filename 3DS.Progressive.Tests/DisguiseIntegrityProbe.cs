using System.IO;
using System.Security.Cryptography;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Services;
using Dg = pk3DS.Core.Modding.Research.DisguiseUnlockPatch;

/// <summary>
/// HOTFIX-02 playable candidate on a COPY of an Ultra Moon project. Never run on a main project, ROM or save.
/// Mega Ability Sync through its service leaves static.crr stale; Disfraz refuses without permission and then repairs and installs
/// in one transaction. The battle scenario gives Disguise to the three starters and to Pikipek and Yungoos (route 1).
/// </summary>
internal static class DisguiseIntegrityProbe
{
    private const int Disguise = 209;
    internal static readonly int[] ScenarioSpecies = [722, 725, 728, 731, 734];

    private static void Report(bool ok, string name) { Console.WriteLine((ok ? "PASS: " : "FAIL: ") + name); if (!ok) throw new InvalidDataException("FAIL: " + name); }
    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    private static Dictionary<string, string> Snapshot(string root) =>
        Directory.GetFiles(root, "*", SearchOption.AllDirectories).ToDictionary(p => Path.GetRelativePath(root, p), Hash, StringComparer.OrdinalIgnoreCase);

    private static void Integrity(GameProjectSession project, string stage)
    {
        var tool = new GameCroIntegrityService(project).Preview(true);
        Report(tool.Changes.Count == 0, stage + ": Integridad CRO/CRR (herramienta) sin cambios pendientes en " + tool.Parameters["CROCount"] + " CRO y static.crr");
    }

    internal static void Probe(string copyRoot, string originalRoot)
    {
        copyRoot = Path.GetFullPath(copyRoot); originalRoot = Path.GetFullPath(originalRoot);
        if (copyRoot.Equals(originalRoot, StringComparison.OrdinalIgnoreCase)) throw new IOException("La copia no puede ser el original.");
        var project = GameProjectSession.Open(copyRoot, false); var config = project.GameConfiguration;
        Report(config.USUM && project.History.Read().Entries.Count == 0, "Copia USUM sin historial previo");
        string romfs = config.RomFS, battle = Path.Combine(romfs, "Battle.cro"), crr = Path.Combine(romfs, ".crr", "static.crr");
        var original = Snapshot(Path.Combine(originalRoot, "ExtractedRomFS"));
        var start = Snapshot(romfs);
        Report(start.Count == original.Count && start.All(p => original.TryGetValue(p.Key, out var h) && h == p.Value), "La copia parte idéntica al original (" + original.Count + " archivos de RomFS)");
        Integrity(project, "Original");

        // 1. Mega Ability Sync through its accredited route.
        var mega = new GameMegaAbilitySyncService(project);
        mega.Save(1, new Dictionary<string, int> { ["Enable"] = 1 });
        byte[] megaBattle = File.ReadAllBytes(battle), crs = File.ReadAllBytes(Path.Combine(romfs, "static.crs")), code = File.ReadAllBytes(Path.Combine(config.ExeFS, "code.bin"));
        Report(MegaAbilitySyncPatch.TryResolveCodeAddresses(crs, code, out var addresses, out _) &&
            MegaAbilitySyncPatch.Inspect(megaBattle, addresses, MegaAbilitySyncProfile.Usum).State == MegaAbilitySyncState.Installed, "1. Mega Ability Sync instalado con su servicio");

        // 2. The CRO/CRR mismatch.
        byte[] crrBytes = File.ReadAllBytes(crr);
        var stale = Dg.Inspect(Dg.UltraMoonTitleId, megaBattle, crrBytes);
        Report(stale.State == MultitypeUnlockState.NotAccredited && stale.Report.Summary.Contains("static.crr no acredita Battle.cro"), "2. Discrepancia CRO/CRR: " + stale.Report.Summary);

        // 3. Disfraz refuses without permission.
        var disguise = new GameDisguiseUnlockService(project);
        try { disguise.Preview(new Dictionary<string, int> { ["Enable"] = 1 }, [1]); Report(false, "3. Disfraz rechaza sin autorización"); }
        catch (InvalidDataException e) { Report(e.Message.Contains("Integridad CRO/CRR") && File.ReadAllBytes(battle).SequenceEqual(megaBattle) && File.ReadAllBytes(crr).SequenceEqual(crrBytes), "3. Disfraz rechaza sin autorización y no escribe: " + e.Message); }

        // 4. Assisted repair and install, one transaction.
        var proposal = disguise.Preview(new Dictionary<string, int> { ["Enable"] = 1, [GameDisguiseUnlockService.RepairKey] = 1 }, [1]);
        foreach (var change in proposal.Changes) Console.WriteLine("   vista previa · " + change.Name + " · " + change.Field + ": " + change.Before + " → " + change.After);
        int before = project.History.Read().Entries.Count;
        disguise.Apply(proposal);
        Report(project.History.Read().Entries.Count == before + 1, "4. Reparación e instalación en una sola entrada del historial");

        // 5. Full integrity, Mega Sync kept, nothing else changed.
        byte[] finalBattle = File.ReadAllBytes(battle), finalCrr = File.ReadAllBytes(crr);
        Report(Dg.Inspect(Dg.UltraMoonTitleId, finalBattle, finalCrr).State == MultitypeUnlockState.Installed, "5. Disfraz instalado y acreditado");
        Report(MegaAbilitySyncPatch.Inspect(finalBattle, addresses, MegaAbilitySyncProfile.Usum).State == MegaAbilitySyncState.Installed, "5. Mega Ability Sync conservado");
        Integrity(project, "5");
        var changed = Snapshot(romfs).Where(p => !original.TryGetValue(p.Key, out var h) || h != p.Value).Select(p => p.Key).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        Report(changed.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(["Battle.cro", Path.Combine(".crr", "static.crr")]) && Snapshot(romfs).Count == original.Count,
            "5. Solo cambian Battle.cro y .crr/static.crr (" + string.Join(", ", changed) + ")");
        Console.WriteLine("   Battle.cro " + Hash(battle) + " · static.crr " + Hash(crr));

        // Battle scenario (personal data only, recorded in history): Disguise on the starters and route 1 Pikipek and Yungoos.
        foreach (int species in ScenarioSpecies)
            project.SavePersonal(species, project.ReadPersonal(species) with { Ability1 = Disguise, Ability2 = Disguise, AbilityHidden = Disguise });
        project = GameProjectSession.Open(copyRoot, false);
        Report(ScenarioSpecies.All(s => project.ReadPersonal(s) is { Ability1: Disguise, Ability2: Disguise, AbilityHidden: Disguise }), "Escenario: Disfraz en Rowlet, Litten, Popplio, Pikipek y Yungoos");
        var scenario = Snapshot(romfs).Where(p => !original.TryGetValue(p.Key, out var h) || h != p.Value).Select(p => p.Key).Except(changed, StringComparer.OrdinalIgnoreCase).ToArray();
        Report(scenario.Length == 1 && scenario[0].Replace('\\', '/') == config.GetGARCFileName("personal").Replace('\\', '/'), "Escenario: solo cambia la tabla Personal (" + string.Join(", ", scenario) + ")");
        Integrity(project, "Final");
        Console.WriteLine("Candidata preparada; gameplay NOT tested.");
    }

    internal static void Rebuild(string copyRoot, string image, string reextract)
    {
        var project = GameProjectSession.Open(copyRoot, false);
        var built = new GameRomRebuildService(project).BuildAsync(RomRebuildKind.Full3DS, image).GetAwaiter().GetResult();
        Console.WriteLine($"Imagen: {built.File}, {built.Bytes} bytes, SHA256 {built.Hash}");
        RealRebuildChecks.VerifyExisting(copyRoot, image, reextract);
        byte[] battle = File.ReadAllBytes(Path.Combine(reextract, "RomFS", "Battle.cro")), crr = File.ReadAllBytes(Path.Combine(reextract, "RomFS", ".crr", "static.crr"));
        Report(Dg.Inspect(Dg.UltraMoonTitleId, battle, crr).State == MultitypeUnlockState.Installed, "Reextracción: Disfraz instalado y static.crr acredita Battle.cro; gameplay NOT tested");
    }
}
