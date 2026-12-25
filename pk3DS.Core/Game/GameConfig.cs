using System;
using System.IO;
using System.Linq;
using pk3DS.Core.CTR;
using pk3DS.Core.Structures.PersonalInfo;
using pk3DS.Core.Structures;

namespace pk3DS.Core;

public class GameConfig
{
    private const int FILECOUNT_XY = 271;
    private const int FILECOUNT_ORASDEMO = 301;
    private const int FILECOUNT_ORAS = 299;
    private const int FILECOUNT_SMDEMO = 239;
    private const int FILECOUNT_SM = 311;
    private const int FILECOUNT_USUM = 333;
    public readonly GameVersion Version = GameVersion.Invalid;

    public GARCReference[] Files { get; private set; }
    public TextVariableCode[] Variables { get; private set; }
    public TextReference[] GameText { get; private set; }
    public GameInfo Info { get; private set; }
    private GameLimits _limits;
    /// <summary>Last species, move, item and ability: those of the game, or those of its tables when a mod enlarged them.</summary>
    public GameLimits Limits => _limits ??= GameLimits.Original(Version);

    /// <summary>
    /// Whether or not to remap characters in text files to proper unicode. Defaults to false.
    /// </summary>
    /// <remarks>
    /// This will enable the display of ♂ and ♀, but may interfere with text editing. Set this to true if you're not going to change any text, otherwise set it to false.
    /// </remarks>
    public bool RemapCharacters { get; set; } = false;

    public GameConfig(int fileCount)
    {
        GameVersion game = fileCount switch
        {
            FILECOUNT_XY => GameVersion.XY,
            FILECOUNT_ORASDEMO => GameVersion.ORASDEMO,
            FILECOUNT_ORAS => GameVersion.ORAS,
            FILECOUNT_SMDEMO => GameVersion.SMDEMO,
            FILECOUNT_SM => GameVersion.SM,
            FILECOUNT_USUM => GameVersion.USUM,
            _ => GameVersion.Invalid,
        };
        if (game == GameVersion.Invalid)
            return;

        Version = game;
    }

    public GameConfig(GameVersion game)
    {
        Version = game;
    }

    private void GetGameData(GameVersion game)
    {
        switch (game)
        {
            case GameVersion.XY:
                Files = GARCReference.GARCReference_XY;
                Variables = TextVariableCode.VariableCodes_XY;
                GameText = TextReference.GameText_XY;
                break;

            case GameVersion.ORASDEMO:
            case GameVersion.ORAS:
                Files = GARCReference.GARCReference_AO;
                Variables = TextVariableCode.VariableCodes_AO;
                GameText = TextReference.GameText_AO;
                break;

            case GameVersion.SMDEMO:
                Files = GARCReference.GARCReference_SMDEMO;
                Variables = TextVariableCode.VariableCodes_SM;
                GameText = TextReference.GameText_SMDEMO;
                break;
            case GameVersion.SN:
            case GameVersion.MN:
            case GameVersion.SM:
                Files = GARCReference.GARCReference_SN;
                if (new FileInfo(Path.Combine(RomFS, GetGARCFileName("encdata"))).Length == 0)
                    Files = GARCReference.GARCReference_MN;
                Variables = TextVariableCode.VariableCodes_SM;
                GameText = TextReference.GameText_SM;
                break;
            case GameVersion.US:
            case GameVersion.UM:
            case GameVersion.USUM:
                Files = GARCReference.GARCReference_US;
                if (new FileInfo(Path.Combine(RomFS, GetGARCFileName("encdata"))).Length == 0)
                    Files = GARCReference.GARCReference_UM;
                Variables = TextVariableCode.VariableCodes_SM;
                GameText = TextReference.GameText_USUM;
                break;
        }
    }

    public void Initialize(string romFSpath, string exeFSpath, int lang)
    {
        RomFS = romFSpath;
        ExeFS = exeFSpath;
        Language = lang;
        GetGameData(Version);
        InitializeAll();
    }

    public void InitializeAll()
    {
        InitializePersonal();
        InitializeLearnset();
        InitializeGameText();
        InitializeMoves();
        InitializeEvos();
        InitializeGameInfo();
    }

    public void InitializePersonal() => UsePersonal(GetGARCData("personal"));
    private void UsePersonal(GARCFile garc)
    {
        var before = TableRecords("personal");
        var table = new PersonalTable(garc.GetFile(garc.FileCount - 1), Version);
        GARCPersonal = garc;
        Personal = table;
        Replaced("personal", before);
    }

    public void InitializeLearnset() => UseLearnsets(GetGARCData("levelup"));
    private void UseLearnsets(GARCFile garc)
    {
        var before = TableRecords("levelup");
        var sets = ReadLearnsets(garc);
        GARCLearnsets = garc;
        if (sets != null)
            Learnsets = sets;
        Replaced("levelup", before);
    }
    private Learnset[] ReadLearnsets(GARCFile garc) => Generation switch
    {
        6 or 7 => garc.Files.Select(file => (Learnset)new Learnset6(file)).ToArray(),
        _ => null,
    };

    public void InitializeGameText()
    {
        GARCGameText = GetGARCData("gametext");
        GameTextStrings = GARCGameText.Files.Select(file => new TextFile(this, file, RemapCharacters).Lines).ToArray();
    }

    public void InitializeMoves() => UseMoves(GetGARCData("move"));
    private void UseMoves(GARCFile garc)
    {
        var before = TableRecords("move");
        var moves = ReadMoves(garc);
        GARCMoves = garc;
        if (moves != null)
            Moves = moves;
        Replaced("move", before);
    }
    private Move[] ReadMoves(GARCFile garc)
    {
        Move[] moves = null;
        switch (Generation)
        {
            case 6:
                if (XY)
                    moves = garc.Files.Select(file => (Move)new Move6(file)).ToArray();
                if (ORAS)
                    moves = Mini.UnpackMini(garc.GetFile(0), "WD").Select(file => (Move)new Move6(file)).ToArray();
                break;
            case 7:
                moves = Mini.UnpackMini(garc.GetFile(0), "WD").Select(file => (Move)new Move7(file)).ToArray();
                break;
        }
        return moves;
    }
    public void InitializeEvos() => UseEvolutions(GetGARCData("evolution"));
    private void UseEvolutions(GARCFile garc)
    {
        var before = TableRecords("evolution");
        var sets = ReadEvolutions(garc);
        if (sets != null)
            Evolutions = sets;
        Replaced("evolution", before);
    }
    private EvolutionSet[] ReadEvolutions(GARCFile garc) => Generation switch
    {
        6 => garc.Files.Select(z => (EvolutionSet)new EvolutionSet6(z)).ToArray(),
        7 => garc.Files.Select(z => (EvolutionSet)new EvolutionSet7(z)).ToArray(),
        _ => null,
    };

    /// <summary>Tables an editor reads from memory, which <see cref="LoadTable"/> and <see cref="TableRecords"/> handle.</summary>
    public static readonly string[] SessionTables = ["personal", "move", "levelup", "evolution"];

    private readonly int[] _tableVersions = new int[4];
    /// <summary>
    /// How many times <paramref name="name"/> was loaded with records other than the ones it held. It only grows: a table loaded
    /// with other contents and then with the original ones again counts twice. Reloading the same records leaves it as it is.
    /// </summary>
    public int TableVersion(string name) => System.Threading.Volatile.Read(ref _tableVersions[Array.IndexOf(SessionTables, name)]);
    private void Replaced(string name, byte[][] before)
    {
        var after = TableRecords(name);
        bool same = before != null && after != null && before.Length == after.Length;
        for (int i = 0; same && i < before.Length; i++)
            same = before[i].AsSpan().SequenceEqual(after[i]);
        if (!same)
            System.Threading.Interlocked.Increment(ref _tableVersions[Array.IndexOf(SessionTables, name)]);
    }

    /// <summary>
    /// Loads <paramref name="name"/> (one of <see cref="SessionTables"/>) from these exact archive bytes, as its Initialize method
    /// would from disk.
    /// </summary>
    public void LoadTable(string name, byte[] garc)
    {
        var file = new GARCFile(new GARC.MemGARC(garc), GetGARCReference(name), GetGARCPath(name));
        switch (name)
        {
            case "personal": UsePersonal(file); break;
            case "move": UseMoves(file); break;
            case "levelup": UseLearnsets(file); break;
            case "evolution": UseEvolutions(file); break;
            default: throw new ArgumentException("Not a session table: " + name, nameof(name));
        }
    }

    /// <summary>
    /// The records of <paramref name="name"/> as the objects in memory would write them; with <paramref name="garc"/>, as those
    /// archive bytes would load and write them. Null when the table is not loaded. Reading does not change the records in memory.
    /// </summary>
    public byte[][] TableRecords(string name, byte[] garc = null)
    {
        var file = garc == null ? null : new GARCFile(new GARC.MemGARC(garc), GetGARCReference(name), GetGARCPath(name));
        switch (name)
        {
            case "personal":
                var table = file == null ? Personal : new PersonalTable(file.GetFile(file.FileCount - 1), Version);
                var records = file == null ? GARCPersonal?.Files : file.Files;
                if (table?.Table == null || records == null)
                    return null;
                return table.Table.Select(p => p.Snapshot()).Concat(records).ToArray();
            case "move":
                return (file == null ? Moves : ReadMoves(file))?.Select(m => (byte[])m.Write().Clone()).ToArray();
            case "levelup":
                return (file == null ? Learnsets : ReadLearnsets(file))?.Select(l => l.Write()).ToArray();
            case "evolution":
                return (file == null ? Evolutions : ReadEvolutions(file))?.Select(e => e.Write()).ToArray();
            default: throw new ArgumentException("Not a session table: " + name, nameof(name));
        }
    }

    private void InitializeGameInfo()
    {
        _limits = GameLimits.Read(this);
        Info = new GameInfo(this);
    }

    public LazyGARCFile GetlzGARCData(string file)
    {
        var gr = GetGARCReference(file);
        gr = gr.LanguageVariant ? gr.GetRelativeGARC(Language, gr.Name) : gr;
        return new LazyGARCFile(GetlzGARC(file), gr, GetGARCPath(file));
    }

    public GARCFile GetGARCData(string file, bool skipRelative = false)
    {
        var gr = GetGARCReference(file);
        if (gr.LanguageVariant && !skipRelative)
            gr = gr.GetRelativeGARC(Language, gr.Name);
        return GetGARCByReference(gr);
    }

    public GARCFile GetGARCByReference(GARCReference gr)
    {
        try
        {
            return new(GetMemGARC(gr.Name), gr, GetGARCPath(gr.Name));
        }
        catch (FormatException f)
        {
            var message = $"{gr.Name} - ({gr.Reference}) is apparently corrupt. Please restore the backup for this file." + f.Message;
            throw new FormatException(message, f);
        }
    }

    private string GetGARCPath(string file)
    {
        var gr = GetGARCReference(file);
        gr = gr.LanguageVariant ? gr.GetRelativeGARC(Language, gr.Name) : gr;
        string subloc = gr.Reference;
        return Path.Combine(RomFS, subloc);
    }

    private GARC.MemGARC GetMemGARC(string file)
    {
        return new(File.ReadAllBytes(GetGARCPath(file)));
    }

    private GARC.LazyGARC GetlzGARC(string file)
    {
        return new(File.ReadAllBytes(GetGARCPath(file)));
    }

    public string RomFS, ExeFS;

    public GARCReference GetGARCReference(string name) { return Files?.FirstOrDefault(f => f.Name == name); }
    public TextVariableCode GetVariableCode(string name) { return Variables?.FirstOrDefault(v => v.Name == name); }
    public TextVariableCode GetVariableName(int value) { return Variables?.FirstOrDefault(v => v.Code == value); }

    private TextReference GetGameText(TextName name) { return GameText.FirstOrDefault(f => f.Name == name); }
    public TextData GetTextData(TextName file) => new(GetText(file));

    public string[] GetText(TextName file)
    {
        return (string[])GameTextStrings[GetGameText(file).Index].Clone();
    }

    public bool SetText(TextName file, string[] strings)
    {
        GameTextStrings[GetGameText(file).Index] = strings;
        return true;
    }

    public string GetGARCFileName(string requestedGARC)
    {
        var garc = GetGARCReference(requestedGARC);
        if (garc.LanguageVariant)
            garc = garc.GetRelativeGARC(Language);

        return garc.Reference;
    }

    public int Language { get; set; }

    public GARCFile GARCPersonal, GARCLearnsets, GARCMoves, GARCGameText;
    public PersonalTable Personal { get; private set; }
    public Learnset[] Learnsets { get; private set; }
    public string[][] GameTextStrings { get; private set; }
    public Move[] Moves { get; private set; }
    public EvolutionSet[] Evolutions { get; private set; }

    public bool XY => Version == GameVersion.XY;
    public bool ORAS => Version is GameVersion.ORAS or GameVersion.ORASDEMO;
    public bool SM => Version is GameVersion.SM or GameVersion.SMDEMO;
    public bool USUM => Version == GameVersion.USUM;
    public int MaxSpeciesID => Limits.Species;
    public int GARCVersion => XY || ORAS ? GARC.VER_4 : GARC.VER_6;

    public int Generation
    {
        get
        {
            if (XY || ORAS)
                return 6;
            if (SM || USUM)
                return 7;
            return -1;
        }
    }

    public bool IsRebuildable(int fileCount)
    {
        return fileCount switch
        {
            FILECOUNT_XY => Version == GameVersion.XY,
            FILECOUNT_ORAS => Version == GameVersion.ORAS,
            FILECOUNT_ORASDEMO => Version == GameVersion.ORASDEMO,
            FILECOUNT_SMDEMO => Version == GameVersion.SMDEMO,
            FILECOUNT_SM => Version == GameVersion.SM,
            FILECOUNT_USUM => Version == GameVersion.USUM,
            _ => false,
        };
    }
}