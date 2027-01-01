#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace pk3DS.Core.BDSP;

public sealed record BdspGame(string Name, string Key, string TitleId, string BuildId, string EncounterTable)
{
    public static readonly BdspGame Diamond = new("Pokémon Diamante Brillante", "BD", "0100000011D90000", "94CEAE325C205C4B9D6F7235552F28FD", "FieldEncountTable_d");
    public static readonly BdspGame Pearl = new("Pokémon Perla Reluciente", "SP", "010018E011D92000", "38F59CBDA2EB9C44B72F94C4D25935A2", "FieldEncountTable_p");
    public static readonly IReadOnlyList<BdspGame> All = [Diamond, Pearl];
}

/// <summary>An extraction (RomFS and ExeFS) of Brilliant Diamond or Shining Pearl 1.3.0. The folder is only read.</summary>
public sealed class BdspProject
{
    public const string Masterdatas = "Dpr/masterdatas", Settings = "Dpr/scriptableobjects/gamesettings", Scripts = "Dpr/ev_script", Personal = "Pml/personal_masterdatas",
        Underground = "UnderGround/data/ugdata", Names = "Message/common_msbt", UiTables = "UIs/masterdatas/uimasterdatas", Digging = "DigFossil/dig/digfossilcontroller";
    public static readonly IReadOnlyList<string> Languages = ["english", "french", "german", "italian", "jpn", "jpn_kanji", "korean", "simp_chinese", "spanish", "trad_chinese"];
    private const string AssetFolder = "Data/StreamingAssets/AssetAssistant";

    // Measured on both games: 1.3.0 ships the same data in the two versions.
    private static readonly Dictionary<string, string> Fingerprints = new()
    {
        [Masterdatas] = "37724F268931C997A6E1826111D462CD5618A37E648164F1D40896EF60FE6EF5", [Settings] = "A61871DD015FA9F6E399100B1FDE55FF04BD24565CF5BFE0C4772EE744F908EC", [Scripts] = "2CF9986A0D7ED09868168B83EABF270E37D6D6608DBE12DC7881E14509441549", [Personal] = "5A71CFAFD53AF31A6CD45AB66E13C7080914B548D511E6F0F68925F74E5DC919", [Underground] = "0397A755653C91327D1C1DBF3FB3F80A1CF063F7364DA07C3BC83E0DAC58388E",
    };

    // Checked when the extraction has it: only the digging of the Grand Underground needs it.
    private const string DiggingFingerprint = "91257B89FE10062D0BF176F879044695B30893B7DE8DB839850D085F1FBF009B";

    private readonly string _assets;
    /// <summary>The game files of a mod, which take the place of those of the extraction.</summary>
    private readonly string? _mod;
    public string Root { get; }
    public BdspGame Game { get; }

    private BdspProject(string root, string romfs, BdspGame game, string? mod = null)
    {
        Root = root;
        Game = game;
        _romfs = romfs;
        _mod = mod;
        _assets = Path.Combine(romfs, AssetFolder);
    }
    private readonly string _romfs;
    /// <summary>The metadata of the program, in the data of the game but outside the folder of the tables; the exported files name it from there.</summary>
    public const string Metadata = "../../Managed/Metadata/global-metadata.dat";
    private byte[]? _metadata;
    /// <summary>The type chart needs it; an extraction may not have it.</summary>
    internal bool HasMetadata => File.Exists(Path.Combine(_assets, Metadata));
    internal byte[] ReadMetadata() => _metadata ??= HasMetadata ? File.ReadAllBytes(Path.Combine(_assets, Metadata)) : throw new InvalidDataException("Falta RomFS/Data/Managed/Metadata/global-metadata.dat en la extracción.");
    /// <summary>The type chart of a mod; null is the original one.</summary>
    internal byte[]? TypeChart { get; private init; }
    /// <summary>The two Pokémon that flee around the region.</summary>
    internal IReadOnlyList<int> Roamers { get; private init; } = BdspRoamers.Original;
    /// <summary>Held items come back after a battle.</summary>
    internal bool ItemsReturn { get; private init; }
    /// <summary>What only the program has: the repellent, the caps, the shiny rolls and the menu of the team.</summary>
    internal BdspExtras Extras { get; private init; } = new();
    /// <summary>Changes of a mod to the program of the game that are not understood.</summary>
    public int OtherPatches { get; private init; }
    /// <summary>The program of the extraction has the roaming Pokémon and the pictures of the starters where the patch changes them.</summary>
    public bool CodeMatches() => BdspCodePatch.Matches(Game, File.ReadAllBytes(Path.Combine(Child(Root, "exefs")!, "main")));

    /// <summary>
    /// This game with a mod over it, to read what the mod changes. The folder can be the mod of Ryujinx (with romfs inside), the one of a console
    /// (atmosphere/contents/…) or the romfs itself.
    /// </summary>
    public BdspProject Over(string folder)
    {
        folder = Path.GetFullPath(folder);
        if (!Directory.Exists(folder))
            throw new InvalidDataException("La carpeta del mod no existe.");
        string[] romfs = [folder, Path.Combine(folder, "romfs"), Path.Combine(folder, "contents", Game.TitleId, "romfs"), Path.Combine(folder, Game.TitleId, "romfs"), Path.Combine(folder, "atmosphere", "contents", Game.TitleId, "romfs")];
        // A mod can have only the metadata, which are in another folder.
        string? data = romfs.Select(r => Path.Combine(r, AssetFolder)).FirstOrDefault(d => Directory.Exists(d) || File.Exists(Path.GetFullPath(Path.Combine(d, Metadata))));
        string found = data ?? Path.Combine(folder, "romfs", AssetFolder);
        if (Path.GetFullPath(found).Equals(Path.GetFullPath(_assets), StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Esa carpeta es el juego abierto, no un mod.");
        // The patch of the program is outside romfs; the mod of another tool may have one that is not read.
        string top = folder;
        while (Path.GetFileName(top) is "romfs" or "contents" or "atmosphere" || Path.GetFileName(top).Equals(Game.TitleId, StringComparison.OrdinalIgnoreCase))
            top = Path.GetDirectoryName(top)!;
        string[] patches = [.. new[] { Path.Combine(top, "exefs"), Path.Combine(top, "exefs_patches"), Path.Combine(top, "atmosphere", "exefs_patches") }.Where(Directory.Exists)
            .SelectMany(d => Directory.EnumerateFiles(d, "*.ips", SearchOption.AllDirectories)).Where(f => Path.GetFileNameWithoutExtension(f).TrimEnd('0').Equals(Game.BuildId.TrimEnd('0'), StringComparison.OrdinalIgnoreCase))];
        // A mod can be only a change to the program.
        if (data is null && patches.Length == 0)
            throw new InvalidDataException("Esa carpeta no contiene un mod de " + Game.Name + ": falta " + AssetFolder + ".");
        var read = patches.Select(f => (Known: BdspCodePatch.Read(Game, File.ReadAllBytes(f), out var pair, out bool items, out var extras), Pair: pair, Items: items, Extras: extras)).ToArray();
        string own = Path.GetFullPath(Path.Combine(found, Metadata));
        byte[]? chart = HasMetadata && File.Exists(own) ? BdspTypeChart.Read(File.ReadAllBytes(own), ReadMetadata()) : null;
        return new(Root, _romfs, Game, found) { TypeChart = chart is null || chart.AsSpan().SequenceEqual(BdspTypeChart.Original) ? null : chart, Roamers = read.FirstOrDefault(r => r.Pair is not null).Pair ?? BdspRoamers.Original, ItemsReturn = read.Any(r => r.Items), Extras = read.Select(r => r.Extras).FirstOrDefault(e => e != new BdspExtras()) ?? new(), OtherPatches = read.Count(r => !r.Known) };
    }
    /// <summary>The files of the mod, as the game names them.</summary>
    public IReadOnlyList<string> ModFiles() => _mod is null || !Directory.Exists(_mod) ? [] : [.. Directory.EnumerateFiles(_mod, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(_mod, f).Replace('\\', '/')).Order(StringComparer.Ordinal)];
    public bool Has(string file) => File.Exists(Path.Combine(_assets, file));

    /// <summary>Whether a folder has the shape of one of these games, without judging its version.</summary>
    public static bool LooksLike(string root) => Child(root, "romfs") is { } r && File.Exists(Path.Combine(r, AssetFolder, Personal));

    /// <summary>Identifies the game by its executable and checks that its data are the original ones of 1.3.0.</summary>
    public static BdspProject Open(string root)
    {
        root = Path.GetFullPath(root);
        string romfs = Child(root, "romfs") ?? throw new InvalidDataException("Falta la carpeta RomFS.");
        string exefs = Child(root, "exefs") ?? throw new InvalidDataException("Falta la carpeta ExeFS.");
        string main = Path.Combine(exefs, "main");
        if (!File.Exists(main))
            throw new InvalidDataException("Falta ExeFS/main.");
        byte[] head = new byte[0x60];
        using (var s = File.OpenRead(main))
            s.ReadExactly(head);
        if (!head.AsSpan(0, 4).SequenceEqual("NSO0"u8))
            throw new InvalidDataException("ExeFS/main no es un ejecutable de Switch.");
        string build = Convert.ToHexString(head.AsSpan(0x40, 16));
        var game = BdspGame.All.FirstOrDefault(g => g.BuildId == build)
            ?? throw new InvalidDataException("No es la versión 1.3.0 de Diamante Brillante ni de Perla Reluciente (compilación " + build + "). Extrae el juego con la actualización 1.3.0 aplicada.");
        var project = new BdspProject(root, romfs, game);
        foreach (var (file, expected) in Fingerprints.Concat(project.Has(Digging) ? [new(Digging, DiggingFingerprint)] : []))
        {
            using var s = File.OpenRead(project.PathOf(file));
            if (Convert.ToHexString(SHA256.HashData(s)) != expected)
                throw new InvalidDataException("El archivo " + file + " no es el original de la 1.3.0. Usa una extracción sin mods.");
        }
        return project;
    }

    private string PathOf(string file)
    {
        if (_mod is not null && Path.Combine(_mod, file) is var own && File.Exists(own))
            return own;
        string path = Path.Combine(_assets, file);
        return File.Exists(path) ? path : throw new InvalidDataException("Falta " + file + " en el RomFS.");
    }
    internal byte[] Read(string file) => File.ReadAllBytes(PathOf(file));

    private static string? Child(string root, string name) =>
        Directory.Exists(root) ? Directory.EnumerateDirectories(root).FirstOrDefault(d => Path.GetFileName(d).Equals(name, StringComparison.OrdinalIgnoreCase)) : null;

    /// <summary>
    /// Writes a mod: <c>&lt;folder&gt;/romfs/…</c>, the layout of the mod folder of Ryujinx, or <c>atmosphere/contents/&lt;title&gt;/romfs/…</c>.
    /// The folder must be new or empty; the files appear in it only when all of them are written.
    /// </summary>
    public void Export(string folder, IReadOnlyDictionary<string, byte[]> files, bool atmosphere, IReadOnlyDictionary<string, string> notes, byte[]? patch = null)
    {
        folder = Path.GetFullPath(folder);
        if (Inside(folder, Root))
            throw new IOException("Elige una carpeta fuera de la extracción original.");
        if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
            throw new IOException("La carpeta de salida debe ser nueva o estar vacía.");
        string stage = folder.TrimEnd('/', '\\') + ".parcial-" + Guid.NewGuid().ToString("N")[..8];
        string data = Path.Combine(stage, atmosphere ? "atmosphere/contents/" + Game.TitleId + "/romfs" : "romfs", AssetFolder);
        try
        {
            foreach (var (file, bytes) in files)
            {
                string path = Path.GetFullPath(Path.Combine(data, file));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, bytes);
            }
            if (patch is not null)
            {
                string path = Path.Combine(stage, BdspCodePatch.PathIn(Game, atmosphere));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, patch);
            }
            foreach (var (name, text) in notes)
                File.WriteAllText(Path.Combine(stage, name), text);
            if (Directory.Exists(folder))
                Directory.Delete(folder);
            Directory.Move(stage, folder);
        }
        finally
        {
            if (Directory.Exists(stage))
                Directory.Delete(stage, true);
        }
    }

    private static bool Inside(string path, string root)
    {
        string r = Path.GetRelativePath(root, path);
        return r == "." || (!r.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(r));
    }
}

/// <summary>
/// The tables of a project while they are being changed. Each one is read once and shared; a fork copies a table the first time it is asked for
/// writing, so earlier states stay as they were (previews and undo) and only the changed files are written.
/// </summary>
internal sealed class BdspTables
{
    private sealed record Source(byte[] Main, UnityAssets Assets);
    private sealed class Shared(BdspProject project)
    {
        public readonly BdspProject Project = project;
        public readonly Dictionary<string, Source> Files = [];
        public readonly Dictionary<(string, long), UnityValue> Values = [];
    }
    private readonly Shared _shared;
    private readonly Dictionary<(string File, long Id), UnityValue> _before, _own = [];

    /// <summary>The two roaming Pokémon, which are not in a table.</summary>
    internal int[] Roamers { get; }
    /// <summary>Held items come back after a battle: only in the program.</summary>
    internal bool ItemsReturn { get; set; }
    internal BdspExtras Extras { get; set; }
    /// <summary>The type chart of the battles; null is the original one.</summary>
    internal byte[]? TypeChart { get; set; }

    internal BdspTables(BdspProject project) { _shared = new(project); _before = []; Roamers = [.. project.Roamers]; ItemsReturn = project.ItemsReturn; Extras = project.Extras; TypeChart = project.TypeChart; }
    private BdspTables(BdspTables from)
    {
        _shared = from._shared;
        Roamers = [.. from.Roamers];
        ItemsReturn = from.ItemsReturn;
        Extras = from.Extras;
        TypeChart = from.TypeChart;
        _before = new(from._before);
        foreach (var (key, value) in from._own)
            _before[key] = value;
    }
    internal BdspTables Fork() => new(this);
    /// <summary>The same project without any change.</summary>
    internal BdspTables Original => new(_shared);
    private BdspTables(Shared shared) { _shared = shared; _before = []; Roamers = [.. shared.Project.Roamers]; ItemsReturn = shared.Project.ItemsReturn; Extras = shared.Project.Extras; TypeChart = shared.Project.TypeChart; }

    private Source File(string file)
    {
        lock (_shared)
        {
            if (_shared.Files.TryGetValue(file, out var known))
                return known;
            byte[] main = UnityBundle.Read(_shared.Project.Read(file)).Main;
            return _shared.Files[file] = new(main, UnityAssets.Read(main));
        }
    }
    internal bool Has(string file) => _shared.Project.Has(file);
    internal IEnumerable<string> Assets(string file) => File(file).Assets.Assets.Select(a => a.Name);
    /// <summary>The names of the tables of a file by their number, which is how one points to another.</summary>
    internal IReadOnlyDictionary<long, string> AssetIds(string file) => File(file).Assets.Assets.GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First().Name);
    private UnityAssets.Asset[] Named(string file, string asset) => [.. File(file).Assets.Assets.Where(a => a.Name == asset)];
    private static UnityValue One(UnityValue[] found, string file, string asset) => found is [var only] ? only : throw new InvalidDataException($"{file}: se esperaba una sola tabla {asset}.");

    /// <summary>A table to change: this state gets its own copy.</summary>
    internal UnityValue Table(string file, string asset) => One(Copies(file, asset), file, asset);
    /// <summary>A table to read; the result is shared and must not be changed.</summary>
    internal UnityValue Peek(string file, string asset) => One(PeekCopies(file, asset), file, asset);

    /// <summary>Every table with this name: the script of Spear Pillar is twice in the game.</summary>
    internal UnityValue[] Copies(string file, string asset) => [.. Named(file, asset).Select(a => _own.TryGetValue((file, a.Id), out var v) ? v : _own[(file, a.Id)] = Peek(file, a).Clone())];
    internal UnityValue[] PeekCopies(string file, string asset) => [.. Named(file, asset).Select(a => Peek(file, a))];

    private UnityValue Peek(string file, UnityAssets.Asset asset)
    {
        var key = (file, asset.Id);
        if (_own.TryGetValue(key, out var own) || _before.TryGetValue(key, out own))
            return own;
        lock (_shared)
            return _shared.Values.TryGetValue(key, out var v) ? v : _shared.Values[key] = File(file).Assets.Open(asset);
    }

    /// <summary>Tables of a file with other values in another state, by name; those only one of the two has count too.</summary>
    internal IReadOnlyList<string> Different(BdspTables other, string file)
    {
        var (mine, theirs) = (File(file).Assets.Assets, other.File(file).Assets.Assets);
        var left = theirs.GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.First());
        var names = new List<string>();
        foreach (var asset in mine)
            if (!left.Remove(asset.Id, out var same) || !Peek(file, asset).Same(other.Peek(file, same)))
                names.Add(asset.Name);
        return [.. names.Concat(left.Values.Select(a => a.Name)).Distinct()];
    }

    internal Dictionary<string, byte[]> Changed()
    {
        var files = new Dictionary<string, byte[]>();
        foreach (var file in _before.Keys.Concat(_own.Keys).Distinct().GroupBy(k => k.File))
        {
            var source = File(file.Key);
            var assets = UnityAssets.Read(source.Main);
            foreach (var (_, id) in file)
                assets.Save(assets.Assets.Single(a => a.Id == id), Peek(file.Key, assets.Assets.Single(a => a.Id == id)));
            byte[] main = assets.Write();
            if (main.AsSpan().SequenceEqual(source.Main))
                continue;
            var bundle = UnityBundle.Read(_shared.Project.Read(file.Key));
            bundle.Main = main;
            files[file.Key] = bundle.Write();
        }
        if (TypeChart is { } chart)
            files[BdspProject.Metadata] = BdspTypeChart.Write(_shared.Project.ReadMetadata(), chart);
        return files;
    }
}
