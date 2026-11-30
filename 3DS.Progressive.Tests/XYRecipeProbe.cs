using System.IO;
using pk3DS.Core;
using pk3DS.Core.Randomizers;
using pk3DS.Core.Structures;
using ThreeDS.Progressive.Services;

/// <summary>
/// --xy-recipe-probe: the real Batch (WPF preflight, original LegacyBatch process, native X/Y bootstrap, rebuild) with an
/// X/Y recipe, then every ROM is re-extracted and checked: composition contract, Player Level Caps table from the recipe,
/// mints, icons, Persistent Items, move reminder admission, original trainer classes and the trainer curve. Each ROM uses
/// its own seed. The source project is only read; outputs go to new folders. Technical evidence, not gameplay.
/// </summary>
internal static class XYRecipeProbe
{
    private static readonly int[][] Milestones = [[6], [76], [21], [22], [23], [24], [25], [26], [187, 269, 270, 271], [276]];

    internal static void Run(string output, string extractRoot, string project, string recipe, int count, Action<bool, string> check)
    {
        output = Path.GetFullPath(output); extractRoot = Path.GetFullPath(extractRoot);
        if (Directory.Exists(output) || Directory.Exists(extractRoot)) throw new IOException("Las carpetas de salida deben ser nuevas.");
        var session = GameProjectSession.Open(project, false);
        var doc = GlobalTemplateDocument.Parse(File.ReadAllText(recipe), session.GameName, session.Generation);
        int[] caps = Gen6MintRecipeBridge.ResolveCaps(doc);
        Console.WriteLine("Caps de la receta (sincronizados): " + string.Join(",", caps));
        var cfg = session.GameConfiguration;
        var originalLevels = Levels(cfg.GetGARCData("trdata").Files, cfg.GetGARCData("trpoke").Files, cfg.ORAS);
        var journal = new BatchRomExecution(session).RunAsync(new RomBatchOptions(recipe, output, "XYInt", count, true, false, false),
            s => Console.WriteLine("  " + s.Stage)).GetAwaiter().GetResult();
        check(journal.Roms.Count == count, $"Batch produced {count} ROMs");
        Directory.CreateDirectory(extractRoot);
        for (int i = 1; i <= count; i++)
            CheckRom(Path.Combine(output, $"XYInt_{i:00}.3ds"), Path.Combine(extractRoot, $"rom{i}"), project, recipe, check);
    }

    /// <summary>Re-extracts one Batch ROM into a new folder, checks it and deletes the extraction.</summary>
    internal static void CheckRom(string rom, string extracted, string project, string recipe, Action<bool, string> check)
    {
        if (Directory.Exists(extracted)) throw new IOException("La carpeta de extracción debe ser nueva.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(extracted))!);
        var session = GameProjectSession.Open(project, false);
        var doc = GlobalTemplateDocument.Parse(File.ReadAllText(recipe), session.GameName, session.Generation);
        int[] caps = Gen6MintRecipeBridge.ResolveCaps(doc);
        var cfg = session.GameConfiguration;
        var originalLevels = Levels(cfg.GetGARCData("trdata").Files, cfg.GetGARCData("trpoke").Files, cfg.ORAS);
        var story = TrainerStoryProfile.Load("XY")!;
        {
            new GameRomExtractionService(project).ExtractAsync(rom, extracted).GetAwaiter().GetResult();
            var p = GameProjectSession.Open(extracted, false); string tag = Path.GetFileNameWithoutExtension(rom);
            try { _ = Gen6MintRuntimeDependencies.Capture(p); check(true, tag + ": composition accredited with mints installed"); }
            catch (Exception e) { check(false, tag + ": composition accredited: " + e.Message); }
            var state = new GameXYPlayerCapsService(p).Inspect();
            check(state.State == Gen6XYPlayerCapsPatch.State.Installed && state.Caps!.SequenceEqual(caps), tag + ": Player Level Caps installed with the synchronized table " + string.Join(",", state.Caps ?? []));
            check(new Gen6NatureMintService(p, true).Inspect().State == pk3DS.Core.Modding.Research.Gen6MintNativeState.Installed, tag + ": 21 mints installed");
            check(Gen6MintIconService.Mapping(File.ReadAllBytes(Gen6MintRuntimeDependencies.CodePath(p)), true), tag + ": mint icons installed");
            var pi = GameGen6PersistentItemsService.Inspect(p); check(pi.Allowed && pi.State.StartsWith("Instalado", StringComparison.Ordinal), tag + ": Persistent Items installed");
            var reminder = Gen6MoveReminderProfile.Inspect(p.GameConfiguration); check(reminder.Allowed, tag + ": move reminder still admissible: " + reminder.Reason);
            var c = p.GameConfiguration; byte[][] h = c.GetGARCData("trdata").Files, t = c.GetGARCData("trpoke").Files;
            byte[] classes = GameXYTrainerClassService.OriginalClasses();
            check(Enumerable.Range(1, h.Length - 1).All(id => h[id][1] == classes[id]), tag + ": trainer classes are the original ones (class randomization off)");
            var scaled = Levels(h, t, c.ORAS);
            var regular = story.Points.Where(q => q.Value.Stage < story.Stages.Count && !story.IsMilestone(q.Key) && scaled.ContainsKey(q.Key)).ToArray();
            var outside = regular.Where(q => scaled[q.Key].Max() >= caps[q.Value.Stage] || q.Value.Stage > 0 && scaled[q.Key].Max() < caps[q.Value.Stage - 1]).ToArray();
            foreach (var q in outside.Take(5)) Console.WriteLine($"  fuera #{q.Key} ventana {q.Value.Stage}: {string.Join("/", scaled[q.Key])}");
            check(outside.Length == 0, tag + $": every placed trainer between the previous boss cap and the next ({regular.Length})");
            check(Milestones.Select((ids, m) => ids.All(id => scaled[id].Max() == caps[m])).All(v => v), tag + ": bosses at their caps");
            var low = scaled.Where(q => story.Points.TryGetValue(q.Key, out var at) && at.Stage < story.Stages.Count && q.Value.Any(l => l < 5)).Select(q => q.Key).ToArray();
            check(low.Length == 0, tag + ": no scaled Pokémon below level 5" + (low.Length == 0 ? "" : ": " + string.Join(",", low.Take(8))));
            check(story.Floors.Where(scaled.ContainsKey).All(id => scaled[id].Min() >= caps[story.Points[id].Stage - 1]), tag + ": audited areas keep the whole team at the previous boss cap");
            check(story.Points.Where(q => q.Value.Stage == story.Stages.Count && originalLevels.ContainsKey(q.Key)).All(q => scaled[q.Key].Max() == originalLevels[q.Key].Max()), tag + ": postgame trainers keep their levels");
            Directory.Delete(extracted, true);
        }
    }

    private static Dictionary<int, int[]> Levels(byte[][] h, byte[][] t, bool oras) =>
        Enumerable.Range(1, h.Length - 1).Where(i => t[i].Length > 0).ToDictionary(i => i, i => new TrainerData6(h[i], t[i], oras).Team.Select(p => (int)p.Level).ToArray());
}
