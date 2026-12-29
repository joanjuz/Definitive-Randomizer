using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using ThreeDS.Progressive.Services;

/// <summary>
/// --engine-package-compare: the original engine (pk3DS.WinForms.exe) of two unpacked packages with the same request, recipe and seed on
/// their own copies of a real extraction. Every resulting file must be identical, so moving or sharing its runtime cannot change a game.
/// The extraction is only read (its inventory is compared before and after). Technical evidence, not gameplay.
/// </summary>
internal static class EnginePackageProbe
{
    private const int Seed = 20261226;

    /// <summary>The engine beside the app or, up to 1.1.0-preview.11, in its own LegacyBatch folder.</summary>
    internal static string Engine(string package)
    {
        string own = Path.Combine(package, "LegacyBatch", "pk3DS.WinForms.exe"), shared = Path.Combine(package, "pk3DS.WinForms.exe");
        return File.Exists(own) ? own : File.Exists(shared) ? shared : throw new FileNotFoundException("El paquete no contiene el motor original.", shared);
    }

    /// <param name="recipe">A Global Template file, "native" (every module of the app) or "relearner" (Ultra Sun/Ultra Moon).</param>
    internal static void Run(string source, string before, string after, string output, string recipe, Action<bool, string> check)
    {
        source = Path.GetFullPath(source); output = Path.GetFullPath(output);
        if (Directory.Exists(output) || File.Exists(output)) throw new IOException("La carpeta de salida debe ser nueva.");
        if ((output + Path.DirectorySeparatorChar).StartsWith(source.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) throw new IOException("La salida debe estar fuera de la extracción.");
        string engineA = Engine(before), engineB = Engine(after);
        check(!engineA.Equals(engineB, StringComparison.OrdinalIgnoreCase), "Two different packages are compared");
        var inventory = Inventory(source);
        var project = GameProjectSession.Open(source, recoverInterruptedSave: false);
        Directory.CreateDirectory(output);
        string? template = null;
        if (recipe != "relearner")
        {
            template = Path.Combine(output, "recipe.json");
            if (recipe == "native")
            {
                var document = NativeRecipeFactory.Create(project);
                if (!NativeRecipeCompletion.TryComplete(project, document)) throw new InvalidDataException("La receta nativa quedó incompleta.");
                document.Save(template);
            }
            else File.Copy(recipe, template);
        }
        string[] stages = [Path.Combine(output, "a"), Path.Combine(output, "b")];
        var runs = Task.WhenAll(Start(engineA, source, stages[0], template, project.GameConfiguration.Language), Start(engineB, source, stages[1], template, project.GameConfiguration.Language)).GetAwaiter().GetResult();
        for (int i = 0; i < 2; i++) check(runs[i] is null, $"Engine {(i == 0 ? "before" : "after")} completed" + (runs[i] is { } problem ? ": " + problem : ""));
        if (runs.Any(r => r is not null)) return;
        var results = stages.Select(s => Hashes(template is null ? s : Path.Combine(s, "preview-project"))).ToArray();
        check(results[0].Count > 0 && results[0].Keys.ToHashSet().SetEquals(results[1].Keys), $"Same {results[0].Count} files");
        var different = results[0].Where(p => !results[1].TryGetValue(p.Key, out var other) || other != p.Value).Select(p => p.Key).ToArray();
        check(different.Length == 0, "Every file is identical" + (different.Length == 0 ? "" : ": " + string.Join(", ", different.Take(8))));
        var original = Hashes(source);
        var changed = results[0].Where(p => original.TryGetValue(p.Key, out var hash) && hash != p.Value).Select(p => p.Key).ToArray();
        check(changed.Length > 0, "The engine changed the copy: " + string.Join(", ", changed.Take(40)));
        check(Inventory(source).SequenceEqual(inventory), "The source extraction did not change");
        foreach (string stage in stages) Directory.Delete(stage, true);
    }

    private static async Task<string?> Start(string engine, string source, string stage, string? template, int language)
    {
        string request = stage + "-request.json", temp = stage + "-temp";
        Directory.CreateDirectory(temp);
        if (template is not null) Directory.CreateDirectory(stage);
        File.WriteAllText(request, template is null
            ? JsonSerializer.Serialize(new { ProjectRoot = source, StageRoot = stage })
            : JsonSerializer.Serialize(new { ProjectRoot = source, TemplatePath = template, OutputDirectory = stage, BaseName = "preview", Count = 1, RestoreBackups = false, KeepEditableProjects = true, PreviewOnly = true, AllowAssetMismatch = true, Language = language, Seed }));
        var start = new ProcessStartInfo(engine) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden, WorkingDirectory = temp };
        start.ArgumentList.Add(template is null ? "--relearner-preview" : "--batch-bridge"); start.ArgumentList.Add(request);
        start.Environment["TEMP"] = temp; start.Environment["TMP"] = temp;
        // A package must run without any .NET of the computer.
        foreach (string name in new[] { "DOTNET_ROOT", "DOTNET_ROOT(x86)", "DOTNET_ROOT_X64" }) start.Environment[name] = Path.Combine(temp, "no-dotnet");
        using var process = Process.Start(start) ?? throw new IOException("No se inició el motor.");
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(20));
        try { await process.WaitForExitAsync(limit.Token); }
        catch (OperationCanceledException) { process.Kill(true); return "tiempo agotado"; }
        if (process.ExitCode == 0) return null;
        string[] errors = [Path.Combine(stage, "3ds-progressive-batch-error.txt"), Path.Combine(stage, "relearner-preview-error.txt")];
        return "código " + process.ExitCode + " " + string.Join(" ", errors.Where(File.Exists).Select(File.ReadAllText));
    }

    private static string[] Inventory(string root) => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
        .Select(p => new FileInfo(p)).Select(f => $"{f.FullName}|{f.Length}|{f.LastWriteTimeUtc.Ticks}").Order(StringComparer.Ordinal).ToArray();

    private static Dictionary<string, string> Hashes(string root) => Directory.GetFiles(root, "*", SearchOption.AllDirectories).AsParallel()
        .Select(p => (Name: Path.GetRelativePath(root, p).Replace("ExtractedRomFS", "RomFS").Replace("ExtractedExeFS", "ExeFS"), Hash: Hash(p)))
        .ToDictionary(p => p.Name, p => p.Hash, StringComparer.OrdinalIgnoreCase);

    private static string Hash(string path) { using var stream = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(stream)); }
}
