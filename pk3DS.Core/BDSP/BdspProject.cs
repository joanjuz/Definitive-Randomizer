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
        Underground = "UnderGround/data/ugdata", Names = "Message/common_msbt", UiTables = "UIs/masterdatas/uimasterdatas";
    public static readonly IReadOnlyList<string> Languages = ["english", "french", "german", "italian", "jpn", "jpn_kanji", "korean", "simp_chinese", "spanish", "trad_chinese"];
    private const string AssetFolder = "Data/StreamingAssets/AssetAssistant";

    // Measured on both games: 1.3.0 ships the same data in the two versions.
    private static readonly Dictionary<string, string> Fingerprints = new()
    {
        [Masterdatas] = "37724F268931C997A6E1826111D462CD5618A37E648164F1D40896EF60FE6EF5", [Settings] = "A61871DD015FA9F6E399100B1FDE55FF04BD24565CF5BFE0C4772EE744F908EC", [Scripts] = "2CF9986A0D7ED09868168B83EABF270E37D6D6608DBE12DC7881E14509441549", [Personal] = "5A71CFAFD53AF31A6CD45AB66E13C7080914B548D511E6F0F68925F74E5DC919", [Underground] = "0397A755653C91327D1C1DBF3FB3F80A1CF063F7364DA07C3BC83E0DAC58388E",
    };

    private readonly string _assets;
    public string Root { get; }
    public BdspGame Game { get; }

    private BdspProject(string root, string romfs, BdspGame game)
    {
        Root = root;
        Game = game;
        _assets = Path.Combine(romfs, AssetFolder);
    }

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
        foreach (var (file, expected) in Fingerprints)
        {
            using var s = File.OpenRead(project.PathOf(file));
            if (Convert.ToHexString(SHA256.HashData(s)) != expected)
                throw new InvalidDataException("El archivo " + file + " no es el original de la 1.3.0. Usa una extracción sin mods.");
        }
        return project;
    }

    private string PathOf(string file)
    {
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
    public void Export(string folder, BdspResult result, bool atmosphere, IReadOnlyDictionary<string, string> notes)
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
            foreach (var (file, bytes) in result.Files)
            {
                string path = Path.Combine(data, file);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, bytes);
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

public sealed record BdspChange(string Section, string Where, string Before, string After);
public sealed record BdspResult(IReadOnlyDictionary<string, byte[]> Files, IReadOnlyList<BdspChange> Changes);

/// <summary>The bundles of a project while they are being changed: each table is read once and only the changed files are written.</summary>
internal sealed class BdspTables(BdspProject project)
{
    private sealed class Loaded { public UnityBundle Bundle = null!; public UnityAssets Assets = null!; public byte[] Original = []; public Dictionary<UnityAssets.Asset, UnityValue> Open = []; }
    private readonly Dictionary<string, Loaded> _files = [];

    private Loaded File(string file)
    {
        if (_files.TryGetValue(file, out var l))
            return l;
        var bundle = UnityBundle.Read(project.Read(file));
        return _files[file] = new Loaded { Bundle = bundle, Original = bundle.Main, Assets = UnityAssets.Read(bundle.Main) };
    }
    internal IEnumerable<string> Assets(string file) => File(file).Assets.Assets.Select(a => a.Name);
    internal UnityValue Table(string file, string asset)
        => Copies(file, asset) is [var only] ? only : throw new InvalidDataException($"{file}: se esperaba una sola tabla {asset}.");

    /// <summary>Every table with this name: the script of Spear Pillar is twice in the game.</summary>
    internal UnityValue[] Copies(string file, string asset)
    {
        var f = File(file);
        return [.. f.Assets.Assets.Where(a => a.Name == asset).Select(a => f.Open.TryGetValue(a, out var v) ? v : f.Open[a] = f.Assets.Open(a))];
    }

    internal Dictionary<string, byte[]> Changed()
    {
        var files = new Dictionary<string, byte[]>();
        foreach (var (path, f) in _files)
        {
            foreach (var (name, value) in f.Open)
                f.Assets.Save(name, value);
            byte[] main = f.Assets.Write();
            if (main.AsSpan().SequenceEqual(f.Original))
                continue;
            f.Bundle.Main = main;
            files[path] = f.Bundle.Write();
        }
        return files;
    }
}
