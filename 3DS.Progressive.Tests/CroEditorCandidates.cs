using System.IO;
using pk3DS.Core;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

/// <summary>
/// INTEG-CRO-04 playable candidates. <c>--cro-editors-candidates &lt;Y extraído&gt; &lt;Ultra Luna extraído&gt; &lt;salida nueva&gt;</c>.
/// Each source is a verified extracted root (ExtractedRomFS, ExtractedExeFS and the headers). It is copied (never written), the CRO editors
/// run on the copy through the same services as the application, the CRO/CRR integrity is checked after every step and before the
/// rebuild (never repaired: the «Integridad CRO/CRR» tool is not run), and one Full3DS rebuild per candidate is reextracted and
/// compared with the copy (<see cref="DeterministicMatrixProbe.Verify"/>). Gameplay is not tested here.
/// </summary>
internal static class CroEditorCandidates
{
    internal static void Run(string y, string ultraMoon, string output, Action<bool, string> check)
    {
        output = Path.GetFullPath(output);
        if (Directory.Exists(output) || File.Exists(output)) throw new IOException("Use a new output folder.");
        Directory.CreateDirectory(output);
        // «-» skips a candidate.
        if (y != "-") Candidate(y, Path.Combine(output, "Y"), "PokemonY-INTEGCRO04-candidata.3ds", 6, Y, check);
        if (ultraMoon != "-") Candidate(ultraMoon, Path.Combine(output, "UL"), "PokemonUltraLuna-INTEGCRO04-candidata.3ds", 7, UltraMoon, check);
    }

    private static void Candidate(string source, string folder, string image, int generation, Action<GameProjectSession, Action<string>, Action<bool, string>> steps, Action<bool, string> check)
    {
        source = Path.GetFullPath(source);
        string copy = Path.Combine(folder, "proyecto"), label = Path.GetFileName(source);
        var original = DeterministicMatrixProbe.Game(source);
        DeterministicMatrixProbe.Copy(source, copy);
        check(DeterministicMatrixProbe.Compare(original, DeterministicMatrixProbe.Game(copy)) is { Added.Length: 0, Removed.Length: 0, Modified.Length: 0 }, $"{label}: the copy starts identical to the source ({original.Count} files)");
        DeterministicMatrixProbe.Use(copy);
        var project = GameProjectSession.Open(copy, false);
        check(project.GameConfiguration.Generation == generation, $"{label}: generation {generation}");
        var report = new List<string>();
        void Note(string line) { Console.WriteLine(line); report.Add(line); }
        Note($"{label}: CRO/CRR pending before = {Pending(project)}");
        check(Pending(project) == 0, $"{label}: the source integrity is correct");
        steps(project, Note, check);
        project = GameProjectSession.Open(copy, false);
        var history = project.History.Read().Entries;
        check(history.All(e => e.Module != "Herramientas ROM"), $"{label}: no CRO/CRR repair in the history");
        check(Pending(project) == 0, $"{label}: CRO/CRR integrity correct before the rebuild, without repair");
        Note($"{label}: {history.Count} history entries; CRO/CRR pending before the rebuild = {Pending(project)}");
        DeterministicMatrixProbe.Write(Path.Combine(folder, "game-manifest.txt"), DeterministicMatrixProbe.Game(copy));
        File.WriteAllLines(Path.Combine(folder, "operaciones.txt"), report);
        var unchanged = DeterministicMatrixProbe.Game(source);
        check(DeterministicMatrixProbe.Compare(original, unchanged) is { Added.Length: 0, Removed.Length: 0, Modified.Length: 0 }, $"{label}: the source is unchanged");
        DeterministicMatrixProbe.Rebuild(copy, Path.Combine(folder, image), Path.Combine(folder, "reextraccion"), check);
    }

    private static int Pending(GameProjectSession project) => new GameCroIntegrityService(project).Preview(true).Changes.Count;
    private static void Step(GameProjectSession project, string name, Action<bool, string> check, Action<string> note)
    {
        int pending = Pending(project);
        note($"  {name}: CRO/CRR pending = {pending}");
        check(pending == 0, $"{project.GameConfiguration.Version}: integrity complete after «{name}»");
    }

    // ---- Pokémon Y: starters and their selector, gifts, static encounters -----------------------------------------------

    private static void Y(GameProjectSession project, Action<string> note, Action<bool, string> check)
    {
        string Species(int id) => project.GameConfiguration.GetText(TextName.SpeciesNames)[id];
        var before = new GameStaticEncounter6Service(project);
        var listed = before.Entries.ToDictionary(e => e.Id, e => (Section: before.SectionOf(e.Id), Values: EditorValues.Flatten(before.Read(e.Id))));
        // Gifts and static encounters randomized with the editor's default options (starters excluded).
        var editor = new GameStaticEncounter6Service(project);
        var options = EditorValues.Flatten(editor.RandomOptions); options["Starters"] = 0; options["Gifts"] = 1; options["Static"] = 1;
        var scope = editor.Entries.Where(e => editor.SectionOf(e.Id) != "Iniciales").Select(e => e.Id).ToArray();
        editor.Apply(editor.Preview(options, scope));
        Step(project, "Randomizar regalos y estáticos", check, note);
        // Starters by hand: Kalos (Pueblo Boceto) and Kanto (Ciudad Luminalia), each with its selector entry.
        int[] species = [252, 255, 258, 152, 155, 158];
        var starters = editor.Entries.Where(e => editor.SectionOf(e.Id) == "Iniciales").Select(e => e.Id).ToArray();
        check(starters.Length == 6, "Y: six starters");
        for (int i = 0; i < starters.Length; i++)
        {
            var service = new GameStaticEncounter6Service(project);
            var values = EditorValues.Flatten(service.Read(starters[i])); values["Species"] = species[i]; values["Form"] = 0;
            service.Save(starters[i], values);
            Step(project, $"Inicial {i + 1} → {Species(species[i])}", check, note);
        }
        var after = new GameStaticEncounter6Service(project);
        note("Iniciales, regalos y estáticos (antes → después):");
        foreach (var entry in after.Entries)
        {
            var now = EditorValues.Flatten(after.Read(entry.Id)); var was = listed[entry.Id].Values;
            note($"  {listed[entry.Id].Section} {entry.Number}: {Species(was["Species"])} Nv.{was["Level"]} → {Species(now["Species"])} Nv.{now["Level"]}");
        }
        byte[] select = File.ReadAllBytes(Path.Combine(project.GameConfiguration.RomFS, "DllPoke3Select.cro"));
        int start = BitConverter.ToInt32(select, 0xB8) + 0x10;
        check(Enumerable.Range(0, 6).All(i => BitConverter.ToUInt16(select, start + i * 0x54) == species[i]), "Y: the starter selector shows the six edited starters");
        check(after.Entries.Where(e => after.SectionOf(e.Id) == "Iniciales").Select(e => EditorValues.Flatten(after.Read(e.Id))["Species"]).SequenceEqual(species), "Y: DllField gives the six edited starters");
    }

    // ---- Pokémon Ultra Moon: HOTFIX-03 installers, mints, shops, single purchase, tutors, Disfraz (HOTFIX-02) --------------

    private static void UltraMoon(GameProjectSession project, Action<string> note, Action<bool, string> check)
    {
        var caps = new GamePlayerLevelCapService(project); caps.Apply(caps.Preview(LevelCapTable.Default()));
        Step(project, "Player Level Caps (HOTFIX-03)", check, note);
        new GamePersistentItemsService(project).Save(1, new Dictionary<string, int> { ["Enable"] = 1 });
        Step(project, "Persistent Items (HOTFIX-03)", check, note);
        var mintService = new UsumNatureMintService(project); var mints = mintService.Inspect();
        check(mints.State == UsumMintState.NotInstalled && mints.Proposal is not null, "UM: mints installable (" + mints.Report + ")");
        mintService.Apply(mints);
        project = GameProjectSession.Open(project.ProjectRoot, false);
        Step(project, "Instalar mentas", check, note);
        var marts = new GameMartService(project);
        marts.RandomizeShops(false, seed: 41); marts.RandomizeShops(true, seed: 42); int added = marts.AddNatureMints();
        marts.Apply(marts.Prepare());
        Step(project, $"Randomizar tiendas y BP, añadir {added} mentas", check, note);
        var single = new GameMartService(project); single.SinglePurchaseSpecials(); single.Apply(single.Prepare());
        Step(project, "Compras únicas", check, note);
        var tutors = new GameMachineTutorService(project); tutors.RandomizeTutorMoves(43); tutors.ApplyTutorEdits(tutors.PreviewTutorEdits());
        Step(project, "Randomizar movimientos de tutores", check, note);
        var prices = new GameMachineTutorService(project); foreach (var row in prices.Tutors) row.Price = 1; prices.SaveTutorPrices();
        Step(project, "Precios de tutores a 1 PB", check, note);
        var disguise = new GameDisguiseUnlockService(project); var install = disguise.Preview(new Dictionary<string, int> { ["Enable"] = 1 }, [1]);
        check(!install.Parameters.ContainsKey("IntegrityRepair"), "UM: Disfraz installs without assisted repair");
        disguise.Apply(install);
        Step(project, "Disfraz (HOTFIX-02)", check, note);

        project = GameProjectSession.Open(project.ProjectRoot, false);
        var names = project.ItemNames; var shops = new GameMartService(project);
        note("Tiendas generales (primeras 8):");
        foreach (var shop in shops.RegularShops.Take(8)) note($"  {shop.Name}: {string.Join(", ", shop.Rows.Select(r => names[r.ItemId]))}");
        note("Tiendas BP:");
        foreach (var shop in shops.BpShops) note($"  {shop.Name}: {string.Join(", ", shop.Rows.Select(r => $"{names[r.ItemId]} {r.Price} PB"))}");
        note("Tutores (movimiento · precio):");
        foreach (var row in new GameMachineTutorService(project).Tutors) note($"  {row.Number}: {row.MoveName} · {row.Price} PB");
        check(new GameMachineTutorService(project).Tutors.All(r => r.Price == 1), "UM: every tutor costs 1 BP");
    }
}
