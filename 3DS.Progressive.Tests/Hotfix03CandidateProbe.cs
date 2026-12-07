using System.IO;
using System.Security.Cryptography;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using Dg = pk3DS.Core.Modding.Research.DisguiseUnlockPatch;

/// <summary>
/// HOTFIX-03 playable candidate on a COPY of an Ultra Moon project. Never run on a main project, ROM or save.
/// Player Level Caps, Mega Ability Sync, Persistent Items and Disfraz (repair option off) are installed in that order through their
/// services; after each step the integrity tool must have nothing pending. Scenario: first level cap Nv. 6 (until Ilima's trial),
/// Disfraz on the starters, Pikipek and Yungoos, and an Oran Berry held by the three starters.
/// </summary>
internal static class Hotfix03CandidateProbe
{
    internal const byte FirstCap = 6;
    internal const int OranBerry = 155;
    private static readonly int[] Starters = [722, 725, 728];

    private static void Report(bool ok, string name) { Console.WriteLine((ok ? "PASS: " : "FAIL: ") + name); if (!ok) throw new InvalidDataException("FAIL: " + name); }
    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
    private static Dictionary<string, string> Snapshot(string root) =>
        Directory.GetFiles(root, "*", SearchOption.AllDirectories).ToDictionary(p => Path.GetRelativePath(root, p), Hash, StringComparer.OrdinalIgnoreCase);

    internal static LevelCapTable Table()
    {
        var table = LevelCapTable.Default();
        var entries = table.Entries.ToList(); entries[0] = entries[0] with { Cap = FirstCap };
        return new LevelCapTable { Entries = entries };
    }

    private static void Integrity(GameProjectSession project, string stage)
    {
        var tool = new GameCroIntegrityService(project).Preview(true);
        string battle = Path.Combine(project.GameConfiguration.RomFS, "Battle.cro");
        var others = CroPreventiveIntegrity.OtherCroPaths(battle).Select(File.ReadAllBytes).ToArray();
        var plan = CroIntegrityAssist.Plan("Battle.cro", File.ReadAllBytes(battle), others,
            File.ReadAllBytes(CroPreventiveIntegrity.CrrPath(project.GameConfiguration.RomFS)));
        Report(tool.Changes.Count == 0 && plan.Status == CroIntegrityStatus.Correct,
            stage + ": integridad CRO/CRR completa (herramienta sin cambios pendientes en " + tool.Parameters["CROCount"] + " CRO y static.crr)");
    }
    private static void Preventive(GameProjectSession project, string stage)
    {
        var entry = project.History.Read().Entries[^1];
        Report(entry.Parameters.GetValueOrDefault(CroPreventiveIntegrity.Key) == CroPreventiveIntegrity.Preventive && entry.Parameters.ContainsKey(CroPreventiveIntegrity.UpdateKey)
            && entry.Parameters["ManualOperation"].Contains("\"CroIntegrity\":\"preventive\""), stage + ": historial y receta con modo preventive (" + entry.Parameters[CroPreventiveIntegrity.UpdateKey] + ")");
    }

    internal static void Probe(string copyRoot, string originalRoot)
    {
        copyRoot = Path.GetFullPath(copyRoot); originalRoot = Path.GetFullPath(originalRoot);
        if (copyRoot.Equals(originalRoot, StringComparison.OrdinalIgnoreCase)) throw new IOException("La copia no puede ser el original.");
        var project = GameProjectSession.Open(copyRoot, false); var config = project.GameConfiguration;
        string? ncch = new[] { "HeaderNCCH0.bin", "ncchheader.bin", "HeaderNCCH.bin" }.Select(n => Path.Combine(copyRoot, n)).FirstOrDefault(File.Exists);
        Report(config.USUM && RareCandyMultiUsePatch.ReadTitleId(ncch is null ? null : File.ReadAllBytes(ncch)) == Dg.UltraMoonTitleId && project.History.Read().Entries.Count == 0,
            "Copia de Ultra Luna (NCCH 00040000001B5100) sin historial previo");
        string romfs = config.RomFS, battle = Path.Combine(romfs, "Battle.cro"), crr = CroPreventiveIntegrity.CrrPath(romfs);
        var original = Snapshot(Path.Combine(originalRoot, "ExtractedRomFS"));
        Report(Snapshot(romfs) is var start && start.Count == original.Count && start.All(p => original.TryGetValue(p.Key, out var h) && h == p.Value),
            "La copia parte idéntica al original (" + original.Count + " archivos de RomFS)");
        Integrity(project, "Original");
        byte[] crs = File.ReadAllBytes(Path.Combine(romfs, "static.crs"));

        // 1. Player Level Caps (view route: Preview + Apply).
        var caps = new GamePlayerLevelCapService(project);
        var capsPreview = caps.Preview(Table());
        Console.WriteLine("   vista previa · " + capsPreview.Report.Replace(Environment.NewLine, " | "));
        caps.Apply(capsPreview);
        Report(LevelCapPatch.TryReadInstalledBattleTable(File.ReadAllBytes(battle), out var installed) && installed!.ToBytes().SequenceEqual(Table().ToBytes()),
            "1. Player Level Caps instalado (primer límite Nv. " + FirstCap + ")");
        Preventive(project, "1"); Integrity(project, "1");

        // 2. Mega Ability Sync (record route).
        new GameMegaAbilitySyncService(project).Save(1, new Dictionary<string, int> { ["Enable"] = 1 });
        byte[] code = File.ReadAllBytes(GamePlayerLevelCapService.Find(config.ExeFS, "code.bin", false));
        Report(MegaAbilitySyncPatch.TryResolveCodeAddresses(crs, code, out var addresses, out _) &&
            MegaAbilitySyncPatch.Inspect(File.ReadAllBytes(battle), addresses, MegaAbilitySyncProfile.Usum).State == MegaAbilitySyncState.Installed, "2. Mega Ability Sync instalado");
        Preventive(project, "2"); Integrity(project, "2");

        // 3. Persistent Items (record route).
        new GamePersistentItemsService(project).Save(1, new Dictionary<string, int> { ["Enable"] = 1 });
        Report(GamePersistentItemsService.Patch(File.ReadAllBytes(battle)).Changes == 0, "3. Persistent Items instalado");
        Preventive(project, "3"); Integrity(project, "3");

        // 4. Disfraz with the integrity option off: no assisted repair is needed.
        var disguise = new GameDisguiseUnlockService(project);
        var proposal = disguise.Preview(new Dictionary<string, int> { ["Enable"] = 1, [GameDisguiseUnlockService.RepairKey] = 0 }, [1]);
        Report(!proposal.Parameters.ContainsKey("IntegrityRepair"), "4. Disfraz no necesita reparación asistida (RepairIntegrity=0)");
        disguise.Apply(proposal);
        Report(Dg.Inspect(Dg.UltraMoonTitleId, File.ReadAllBytes(battle), File.ReadAllBytes(crr)).State == MultitypeUnlockState.Installed, "4. Disfraz instalado y acreditado");
        Integrity(project, "4");

        // All four coexist.
        byte[] finalBattle = File.ReadAllBytes(battle);
        Report(LevelCapPatch.TryReadInstalledBattleTable(finalBattle, out var still) && still!.ToBytes().SequenceEqual(Table().ToBytes())
            && MegaAbilitySyncPatch.Inspect(finalBattle, addresses, MegaAbilitySyncProfile.Usum).State == MegaAbilitySyncState.Installed
            && GamePersistentItemsService.Patch(finalBattle).Changes == 0, "Los cuatro conviven en Battle.cro");
        var changed = Snapshot(romfs).Where(p => !original.TryGetValue(p.Key, out var h) || h != p.Value).Select(p => p.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Report(changed.SetEquals(["Battle.cro", Path.Combine(".crr", "static.crr")]) && Snapshot(romfs).Count == original.Count,
            "En RomFS solo cambian Battle.cro y .crr/static.crr (" + string.Join(", ", changed) + ")");

        // Scenario: Disfraz on the starters and route 1 Pikipek and Yungoos (Personal); an Oran Berry held by the three starter gifts.
        foreach (int species in DisguiseIntegrityProbe.ScenarioSpecies)
            project.SavePersonal(species, project.ReadPersonal(species) with { Ability1 = 209, Ability2 = 209, AbilityHidden = 209 });
        var statics = new GameStaticEncounterService(project);
        int gifts = 0;
        foreach (var entry in statics.Entries.Where(e => e.Name.StartsWith("Regalo", StringComparison.Ordinal)))
        {
            var values = EditorValues.Flatten(statics.Read(entry.Id));
            if (!Starters.Contains(values["Species"]) || values["Level"] != 5) continue;
            values["Item"] = OranBerry; statics.Save(entry.Id, values); gifts++;
        }
        Report(gifts == 3, "Escenario: Baya Aranja equipada en los tres iniciales (" + gifts + " regalos)");
        project = GameProjectSession.Open(copyRoot, false);
        Report(DisguiseIntegrityProbe.ScenarioSpecies.All(s => project.ReadPersonal(s) is { Ability1: 209, Ability2: 209, AbilityHidden: 209 }), "Escenario: Disfraz en Rowlet, Litten, Popplio, Pikipek y Yungoos");
        var scenario = Snapshot(romfs).Where(p => !original.TryGetValue(p.Key, out var h) || h != p.Value).Select(p => p.Key.Replace('\\', '/')).Except(changed.Select(c => c.Replace('\\', '/'))).Order().ToArray();
        Console.WriteLine("   escenario cambia: " + string.Join(", ", scenario));
        Integrity(project, "Final");
        foreach (var file in new[] { battle, crr, GamePlayerLevelCapService.Find(config.ExeFS, "code.bin", false) }) Console.WriteLine("   " + Path.GetFileName(file) + " " + Hash(file));
        foreach (var file in scenario) Console.WriteLine("   " + file + " " + Hash(Path.Combine(romfs, file)));
        Console.WriteLine("Candidata preparada; gameplay NOT tested.");
    }

    internal static void Rebuild(string copyRoot, string image, string reextract)
    {
        var project = GameProjectSession.Open(copyRoot, false);
        var built = new GameRomRebuildService(project).BuildAsync(RomRebuildKind.Full3DS, image).GetAwaiter().GetResult();
        Console.WriteLine($"Imagen: {built.File}, {built.Bytes} bytes, SHA256 {built.Hash}");
        RealRebuildChecks.VerifyExisting(copyRoot, image, reextract);
        string romfs = Path.Combine(reextract, "RomFS");
        byte[] battle = File.ReadAllBytes(Path.Combine(romfs, "Battle.cro")), crr = File.ReadAllBytes(Path.Combine(romfs, ".crr", "static.crr"));
        var others = Directory.GetFiles(romfs, "*.cro").Where(p => !Path.GetFileName(p).Equals("Battle.cro", StringComparison.OrdinalIgnoreCase)).Select(File.ReadAllBytes).ToArray();
        Report(CroIntegrityAssist.Plan("Battle.cro", battle, others, crr).Status == CroIntegrityStatus.Correct, "Reextracción: integridad CRO/CRR completa (" + (others.Length + 1) + " CRO)");
        Report(Dg.Inspect(Dg.UltraMoonTitleId, battle, crr).State == MultitypeUnlockState.Installed && GamePersistentItemsService.Patch(battle).Changes == 0
            && LevelCapPatch.TryReadInstalledBattleTable(battle, out var table) && table!.ToBytes().SequenceEqual(Table().ToBytes()),
            "Reextracción: Level Caps, Persistent Items y Disfraz instalados; gameplay NOT tested");
    }
}
