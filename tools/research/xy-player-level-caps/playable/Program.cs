using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

// Research CLI only. No WPF registration or production capability.
internal static class Program
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
    static string HashFile(string path) { using var stream = File.OpenRead(path); return Convert.ToHexString(SHA256.HashData(stream)); }
    static void Check(bool valid, string reason) { if (!valid) throw new InvalidDataException(reason); }
    static string Project(string root) => Path.Combine(root, "Proyecto");
    static string Evidence(string root) => Path.Combine(root, "evidence");
    static void Save(string path, object value) => File.WriteAllText(path, JsonSerializer.Serialize(value, Json));
    static T Load<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path))!;
    static void NoLinks(string path)
    {
        for (var item = new DirectoryInfo(Path.GetFullPath(path)); item is not null; item = item.Parent)
            Check((item.Attributes & FileAttributes.ReparsePoint) == 0, "Links are excluded");
    }
    static void Root(string root)
    {
        string name = Path.GetFileName(Path.GetFullPath(root));
        Check(name.StartsWith("PruebasPlayerCaps-X-", StringComparison.Ordinal) || name.StartsWith("PruebasPlayerCaps-Y-", StringComparison.Ordinal), "Explicit experimental root required");
        NoLinks(root);
        Check(File.Exists(Path.Combine(Evidence(root), "baseline.json")), "Experimental marker absent");
    }
    static Dictionary<string, string> Inventory(string project)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (string directory in new[] { "RomFS", "ExeFS" })
            foreach (string path in Directory.EnumerateFiles(Path.Combine(project, directory), "*", SearchOption.AllDirectories))
            {
                NoLinks(path);
                files.Add(directory + "/" + Path.GetRelativePath(Path.Combine(project, directory), path).Replace('\\', '/'), HashFile(path));
            }
        foreach (string name in new[] { "ncchheader.bin", "exheader.bin", "plain.bin", "logo.bcma.lz" })
            if (File.Exists(Path.Combine(project, name))) files.Add(name, HashFile(Path.Combine(project, name)));
        return files;
    }
    static void VerifyInventory(string root, IReadOnlyDictionary<string, string> expected)
    {
        var actual = Inventory(Project(root));
        Check(actual.Count == expected.Count && actual.All(p => expected.TryGetValue(p.Key, out string? hash) && hash == p.Value), "Project resources/casing differ from manifest");
    }
    static Dictionary<string, byte[]> Canonical(string root, string title, JsonElement manifest, Dictionary<string, byte[]> original)
    {
        using var pins = JsonDocument.Parse(typeof(Program).Assembly.GetManifestResourceStream("ObservedProfiles")!);
        var resources = pins.RootElement.GetProperty("titles").GetProperty(title).GetProperty("resources");
        foreach (var pair in original)
            Check(Hash(pair.Value) == resources.GetProperty(pair.Key).GetProperty("sha256").GetString(), "Unaccredited original " + pair.Key);
        int[] caps = manifest.GetProperty("caps").EnumerateArray().Select(v => v.GetInt32()).ToArray();
        Check(caps.Length == 10 && caps.All(c => c is >= 1 and <= 100), "Invalid custom caps");
        using var reader = new StreamReader(typeof(Program).Assembly.GetManifestResourceStream("PayloadTemplate")!);
        byte[] payload = Convert.FromHexString(reader.ReadToEnd().Trim());
        Check(payload.Length == 284, "Unknown trusted payload layout");
        for (int i = 0; i < 10; i++) payload[272 + i] = (byte)caps[i];
        var result = original.ToDictionary(p => p.Key, p => (byte[])p.Value.Clone(), StringComparer.Ordinal);
        static uint Word(byte[] b, int at) => BitConverter.ToUInt32(b, at);
        static void Put(byte[] b, int at, uint value) => BitConverter.GetBytes(value).CopyTo(b, at);
        static uint Bl(int at, int target) => 0xEB000000U | ((uint)((target - at - 8) >> 2) & 0xFFFFFFU);
        byte[] code = result["ExeFS/.code.bin"], cro = result["RomFS/DllBattle.cro"];
        Check(code.AsSpan(0x43BEDC, 292).ToArray().All(b => b == 0), "Executable page is occupied");
        foreach (var (at, expected, target) in new[] { (0x33ECCC, 0xE3500064U, 0x43BEE4), (0x33DFB8, 0xE3590064U, 0x43BEFC), (0x29D758, 0xE3550064U, 0x43BF0C) })
        { Check(Word(code, at) == expected, "Native instruction mismatch"); Put(code, at, Bl(at, target)); }
        Check(Word(code, 0x29D75C) == 0x83A05064, "Native increment clamp mismatch");
        Put(code, 0x29D75C, 0xE320F000); payload.CopyTo(code, 0x43BEDC);
        Check(CroCodeAllocator.TryCreate(cro, out var allocator, out string error), error);
        var grant = allocator.Allocate(20, "XY Player Level Caps experimental bridge");
        Check(grant.Success && grant.Offset == 0xCD380, "No accredited relocation-safe bridge arena");
        int atBridge = checked((int)grant.Offset);
        new uint[] { 0xE92D5000, 0xE59FC004, 0xE12FFF3C, 0xE8BD9000, 0x53BEE4 }
            .SelectMany(BitConverter.GetBytes).ToArray().CopyTo(cro, atBridge);
        Check(Word(cro, 0x726B8) == 0xE3500064, "Native EXP hook mismatch");
        Put(cro, 0x726B8, Bl(0x726B8, atBridge));
        Put(cro, checked((int)Word(cro, 0xC8)) + 4, checked((uint)(atBridge + 20) - allocator.CodeStart));
        cro = CroIntegrity.Rebuild(cro); result["RomFS/DllBattle.cro"] = cro;
        byte[] ex = result["exheader.bin"], header = result["ncchheader.bin"];
        Check(Word(ex, 0x10) == 0x100000 && Word(ex, 0x18) == 0x43BEDC && Word(ex, 0x14) * 0x1000 == 0x43C000, "Unknown text mapping");
        Put(ex, 0x18, 0x43BFF8);
        Check(Word(header, 0x180) == 0x400, "Unknown NCCH exheader size");
        SHA256.HashData(ex.AsSpan(0, 0x400)).CopyTo(header, 0x160);
        var cros = Directory.GetFiles(Path.Combine(Project(root), "RomFS"), "*.cro")
            .Select(p => Path.GetFileName(p) == "DllBattle.cro" ? cro : File.ReadAllBytes(p)).ToArray();
        result["RomFS/.crr/static.crr"] = CroIntegrity.RebuildCrr(original["RomFS/.crr/static.crr"], cros);
        return result;
    }
    static void Clone(string source, string root)
    {
        source = Path.GetFullPath(source); root = Path.GetFullPath(root);
        Check(!Directory.Exists(root) && !File.Exists(root), "Output already exists");
        Check(!root.StartsWith(source + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && !source.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase), "Source/output overlap");
        string name = Path.GetFileName(root);
        Check(name.StartsWith("PruebasPlayerCaps-X-", StringComparison.Ordinal) || name.StartsWith("PruebasPlayerCaps-Y-", StringComparison.Ordinal), "Explicit experimental output required");
        NoLinks(source); NoLinks(Path.GetDirectoryName(root)!);
        var before = Inventory(source);
        foreach (string path in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
        {
            NoLinks(path);
            string target = Path.Combine(Project(root), Path.GetRelativePath(source, path));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(path, target, false);
        }
        Directory.CreateDirectory(Evidence(root));
        Save(Path.Combine(Evidence(root), "baseline.json"), before);
        VerifyInventory(root, before);
        Check(Inventory(source).OrderBy(p => p.Key).SequenceEqual(before.OrderBy(p => p.Key)), "Source changed while cloning");
        Save(Path.Combine(Evidence(root), "source.json"), new { Source = source, Files = before });
        Console.WriteLine("CLONED " + Project(root));
    }
    static void Stage(string root, string bundle, bool checkUpdate = false, bool failPublication = false)
    {
        Root(root); NoLinks(bundle);
        using var doc = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(bundle, "experiment.json")));
        var manifest = doc.RootElement;
        Check(manifest.GetProperty("purpose").GetString() == "xy-player-level-caps-experiment-v1"
            && !manifest.GetProperty("production_enabled").GetBoolean(), "Wrong/production bundle");
        var header = File.ReadAllBytes(Path.Combine(Project(root), "ncchheader.bin"));
        string title = BitConverter.ToUInt64(header, 0x118).ToString("X16");
        Check(title == manifest.GetProperty("title_id").GetString(), "Cross-title bundle");
        string[] allowed = ["ExeFS/.code.bin", "RomFS/DllBattle.cro", "exheader.bin", "ncchheader.bin", "RomFS/.crr/static.crr"];
        var files = new List<FileChange>();
        var expected = Load<Dictionary<string, string>>(Path.Combine(Evidence(root), "baseline.json"));
        var project = GameProjectSession.Open(Project(root), false);
        var live = Inventory(Project(root));
        bool Same(IReadOnlyDictionary<string, string> a, IReadOnlyDictionary<string, string> b) => a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var h) && h == p.Value);
        var currentExpected = expected;
        if (!Same(live, expected))
        {
            var states = project.History.Read().Entries
                .Where(e => e.Parameters.TryGetValue("ActionId", out string? action) && action == "research.xy.player-level-caps" && e.Parameters.ContainsKey("InstalledInventory"))
                .Select(e => JsonSerializer.Deserialize<Dictionary<string, string>>(e.Parameters["InstalledInventory"])!).ToList();
            if (File.Exists(Path.Combine(Evidence(root), "installed-files.json")))
                states.Add(Load<Dictionary<string, string>>(Path.Combine(Evidence(root), "installed-files.json")));
            currentExpected = states.FirstOrDefault(state => Same(live, state)) ?? throw new InvalidDataException("External or partially installed resource change");
        }
        var originalFiles = new Dictionary<string, byte[]>();
        var beforeFiles = new Dictionary<string, byte[]>();
        var afterFiles = new Dictionary<string, byte[]>();
        foreach (var entry in manifest.GetProperty("files").EnumerateArray())
        {
            string name = entry.GetProperty("path").GetString()!;
            Check(allowed.Contains(name, StringComparer.Ordinal) && !beforeFiles.ContainsKey(name), "Unexpected/duplicate resource");
            byte[] before = File.ReadAllBytes(Path.Combine(bundle, "original", name));
            byte[] after = File.ReadAllBytes(Path.Combine(bundle, "proposed", name));
            Check(before.Length == after.Length && Hash(before) == entry.GetProperty("before").GetString() && Hash(after) == entry.GetProperty("after").GetString(), "Bundle hash/size mismatch");
            Check(expected[name] == Hash(before), "Bundle baseline differs from clone");
            originalFiles.Add(name, before);
            string path = Path.Combine(Project(root), name);
            byte[] current = File.ReadAllBytes(path);
            Check(Hash(current) == currentExpected[name], "Concurrent resource change");
            beforeFiles.Add(name, current); afterFiles.Add(name, after);
            files.Add(new FileChange(path, current, after));
        }
        Check(beforeFiles.Count == allowed.Length, "Incomplete bundle");
        var proposedInventory = new Dictionary<string, string>(expected, StringComparer.Ordinal);
        foreach (string name in allowed) proposedInventory[name] = Hash(afterFiles[name]);
        var held = new List<FileStream>();
        try
        {
        foreach (var dependency in currentExpected.Where(p => !allowed.Contains(p.Key, StringComparer.Ordinal)))
        {
            string path = Path.Combine(Project(root), dependency.Key); NoLinks(path);
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read); held.Add(stream);
            Check(Convert.ToHexString(SHA256.HashData(stream)) == dependency.Value, "Concurrent dependency change");
        }
        var canonical = Canonical(root, title, manifest, originalFiles);
        foreach (string name in allowed) Check(afterFiles[name].AsSpan().SequenceEqual(canonical[name]), "Noncanonical patch bytes " + name);
        if (allowed.All(name => File.ReadAllBytes(Path.Combine(Project(root), name)).AsSpan().SequenceEqual(afterFiles[name])))
        {
            VerifyInventory(root, proposedInventory);
            Save(Path.Combine(Evidence(root), "installed-files.json"), proposedInventory);
            File.Copy(Path.Combine(bundle, "experiment.json"), Path.Combine(Evidence(root), "experiment.json"), true);
            Console.WriteLine("IDEMPOTENT"); return;
        }
        VerifyInventory(root, currentExpected);
        Check(CroIntegrity.Rebuild(afterFiles["RomFS/DllBattle.cro"]).AsSpan().SequenceEqual(afterFiles["RomFS/DllBattle.cro"]), "CRO integrity mismatch");
        var cros = Directory.GetFiles(Path.Combine(Project(root), "RomFS"), "*.cro")
            .Select(p => Path.GetFileName(p) == "DllBattle.cro" ? afterFiles["RomFS/DllBattle.cro"] : File.ReadAllBytes(p)).ToArray();
        Check(CroIntegrity.RebuildCrr(afterFiles["RomFS/.crr/static.crr"], cros).AsSpan().SequenceEqual(afterFiles["RomFS/.crr/static.crr"]), "CRR registration table mismatch");
        void Commit()
        {
            var owner = Guid.NewGuid();
            var proposal = new EditorProposal(owner, "Player Level Caps XY · experimento", 0, files,
                [new BatchChange(1, "XY Player Level Caps", "ARM", "Original", "Experimental cap table")],
                new Dictionary<string, string> { ["ActionId"] = "research.xy.player-level-caps", ["Scope"] = "ExperimentalCopyOnly", ["Gameplay"] = "pending", ["InstalledInventory"] = JsonSerializer.Serialize(proposedInventory) },
                files.Select(f => (f.Path, f.Fingerprint)));
            foreach (var f in files) Check(File.ReadAllBytes(f.Path).AsSpan().SequenceEqual(beforeFiles[Path.GetRelativePath(Project(root), f.Path).Replace('\\', '/')]), "Stale preview");
            project.History.Commit(proposal.Files, "Player Level Caps XY", proposal.Action, proposal.Changes, proposal.Parameters);
        }
        Commit(); VerifyInventory(root, proposedInventory);
        var first = project.History.Read().Entries.Last();
        RestorePoints.Undo(project.History, project.ProjectRoot, first.Id); VerifyInventory(root, currentExpected);
        Commit(); VerifyInventory(root, proposedInventory);
        if (checkUpdate)
        {
            RestorePoints.Undo(project.History, project.ProjectRoot, project.History.Read().Entries.Last().Id);
            VerifyInventory(root, currentExpected);
            Console.WriteLine("UPDATED_AND_UNDONE_EXACT");
            return;
        }
        if (failPublication) throw new IOException("Injected failure before auxiliary metadata publication; recover from transactional history");
        Save(Path.Combine(Evidence(root), "installed-files.json"), proposedInventory);
        Save(Path.Combine(Evidence(root), "install.json"), new { title, Installed = true, ExactUndo = true, Reinstalled = true, GameplayVerified = false });
        File.Copy(Path.Combine(bundle, "experiment.json"), Path.Combine(Evidence(root), "experiment.json"), true);
        Console.WriteLine("INSTALLED_UNDONE_REINSTALLED " + title);
        }
        finally { foreach (var dependency in held) dependency.Dispose(); }
    }
    static void Build(string root, string output)
    {
        Root(root); NoLinks(Path.GetDirectoryName(Path.GetFullPath(output))!);
        Check(!File.Exists(output), "Candidate output already exists");
        var expected = Load<Dictionary<string, string>>(Path.Combine(Evidence(root), "installed-files.json"));
        VerifyInventory(root, expected);
        var project = GameProjectSession.Open(Project(root), false);
        var result = new GameRomRebuildService(project).BuildAsync(RomRebuildKind.Trimmed3DS, output).GetAwaiter().GetResult();
        VerifyInventory(root, expected);
        Save(Path.Combine(Evidence(root), "build.json"), new { result.File, result.Hash, result.Bytes, GameplayVerified = false });
        Console.WriteLine("BUILT " + result.File);
    }
    static void Verify(string root, string image, string output)
    {
        Root(root); Check(!Directory.Exists(output), "Re-extraction destination exists");
        var build = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(Evidence(root), "build.json")));
        Check(HashFile(image) == build.RootElement.GetProperty("Hash").GetString(), "Image hash mismatch");
        new GameRomExtractionService(Project(root)).ExtractAsync(image, output).GetAwaiter().GetResult();
        var expected = Load<Dictionary<string, string>>(Path.Combine(Evidence(root), "installed-files.json"));
        var actual = Inventory(output);
        foreach (var p in expected.Where(p => p.Key.StartsWith("RomFS/", StringComparison.Ordinal) || p.Key.StartsWith("ExeFS/", StringComparison.Ordinal)))
            Check(actual.TryGetValue(p.Key, out var hash) && hash == p.Value, "Roundtrip mismatch " + p.Key);
        Check(actual.Keys.Count(p => p.StartsWith("RomFS/", StringComparison.Ordinal) || p.StartsWith("ExeFS/", StringComparison.Ordinal))
            == expected.Keys.Count(p => p.StartsWith("RomFS/", StringComparison.Ordinal) || p.StartsWith("ExeFS/", StringComparison.Ordinal)), "Roundtrip file count/case mismatch");
        var ex = File.ReadAllBytes(Path.Combine(output, "exheader.bin"));
        Check(BitConverter.ToUInt32(ex, 0x18) == 0x43BFF8, "Roundtrip executable text size");
        Save(Path.Combine(Evidence(root), "roundtrip.json"), new { Files = actual.Count, ResourcesExact = true, TextSize = 0x43BFF8, GameplayVerified = false });
        Console.WriteLine("VERIFIED " + actual.Count);
    }
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            if (args.Length == 2 && args[0] == "grant")
            {
                byte[] data = File.ReadAllBytes(args[1]);
                if (!CroCodeAllocator.TryCreate(data, out var allocator, out string error))
                    throw new InvalidDataException(error);
                var grant = allocator.Allocate(20, "XY Player Level Caps experimental bridge");
                if (!grant.Success) throw new InvalidDataException(grant.Source);
                Console.WriteLine(JsonSerializer.Serialize(new
                {
                    Sha256 = Convert.ToHexString(SHA256.HashData(data)),
                    grant.Offset, grant.Size, grant.Source,
                    allocator.CodeEnd, allocator.ExecutablePaddingEnd,
                    RelocationSafe = true,
                }, Json));
                return 0;
            }
            if (args.Length == 3 && args[0] == "clone") Clone(args[1], args[2]);
            else if (args.Length == 3 && args[0] == "stage") Stage(args[1], args[2]);
            else if (args.Length == 3 && args[0] == "check-update") Stage(args[1], args[2], true);
            else if (args.Length == 3 && args[0] == "stage-fail-publication") Stage(args[1], args[2], false, true);
            else if (args.Length == 3 && args[0] == "build") Build(args[1], args[2]);
            else if (args.Length == 4 && args[0] == "verify") Verify(args[1], args[2], args[3]);
            else throw new ArgumentException("grant CRO | clone SOURCE NEW_ROOT | stage ROOT BUNDLE | build ROOT NEW_IMAGE | verify ROOT IMAGE NEW_EXTRACTION");
            return 0;
        }
        catch (Exception error) { Console.Error.WriteLine(error.Message); return 1; }
    }
}
