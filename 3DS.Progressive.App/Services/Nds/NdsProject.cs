using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core.NDS;

namespace ThreeDS.Progressive.Services.Nds;

/// <summary>One applied edit or randomization, kept for the change log; <see cref="Recipe"/> replays it (Global Template, Batch).</summary>
internal sealed record NdsOperation(string Action, uint? Seed, IReadOnlyList<Gen5Change> Changes, JsonObject Recipe);

/// <summary>A computed change waiting to be applied; it belongs to one project revision and is rejected once that changes.</summary>
internal sealed class NdsPreview
{
    internal Guid Owner { get; }
    internal int Revision { get; }
    internal string Action { get; }
    internal uint? Seed { get; }
    internal Gen5RandomizerResult Result { get; }
    internal JsonObject Recipe { get; }
    internal NdsPreview(Guid owner, int revision, string action, uint? seed, Gen5RandomizerResult result, JsonObject recipe)
    { Owner = owner; Revision = revision; Action = action; Seed = seed; Result = result; Recipe = recipe; }
}

/// <summary>
/// A DS ROM opened for editing (Gen4 or Gen5): manual edits and randomizations stack in memory as changed tables and are
/// written only when exporting, to a new ROM. The source ROM is never modified. Heavy calls belong off the UI thread.
/// </summary>
internal sealed partial class NdsProject : IDisposable
{
    private readonly Guid _id = Guid.NewGuid();
    private readonly NdsRom _rom;
    private readonly Gen5Data? _gen5;
    private readonly Gen4Data? _gen4;
    private readonly Dictionary<string, byte[]> _files = new(StringComparer.Ordinal);
    private readonly Dictionary<int, byte[]> _overlays = new();
    private readonly HashSet<int> _recompress = new();
    private readonly List<NdsOperation> _history = new();
    private byte[]? _arm9;
    private Gen5Data? _gen5View;
    private Gen4Data? _gen4View;

    internal string SourcePath => _rom.Path;
    internal NdsIdentityResult Identity { get; }
    internal string Game => Identity.Profile.Game;
    internal int Generation => _gen4 is not null ? 4 : 5;
    internal bool IsRomhack => _gen5?.IsRomhack ?? _gen4!.IsRomhack;
    internal IReadOnlyDictionary<string, string> Unavailable => _gen5?.Unavailable ?? _gen4!.Unavailable;
    /// <summary>Why the type chart cannot be changed in this game, or null.</summary>
    internal string? TypeChartProblem => _gen5?.Profile.TypeChartProblem;
    internal bool Allows(string feature) => !Unavailable.ContainsKey(feature);
    internal NdsSpeciesSet Species => _gen4 is not null ? NdsSpeciesSet.Gen4 : _gen5!.Species;
    internal int MaxSpecies => Species.Max;
    /// <summary>Increases with every applied change; previews and editors compare it to detect stale data.</summary>
    internal int Revision { get; private set; }
    internal bool HasChanges => _history.Any(o => o.Changes.Count > 0) || _events?.HasHistory == true;
    internal IReadOnlyList<NdsOperation> History => _history.AsReadOnly();
    internal IReadOnlyList<string> SpeciesNames { get; }
    internal IReadOnlyList<string> ItemNames { get; }
    internal IReadOnlyList<string> MoveNames { get; }
    internal IReadOnlyList<string> TypeNames => Source.TypeNames;
    internal IReadOnlyList<string> AbilityNames => Source.AbilityNames;
    /// <summary>Names, layouts and the TM list of the open game (read once: they do not change with edits).</summary>
    internal NdsDataSource Source => _source ??= _gen4 is not null ? NdsDataSource.Of(_gen4) : NdsDataSource.Of(_gen5!);
    private NdsDataSource? _source;

    private NdsProject(NdsRom rom, Gen5Data? gen5, Gen4Data? gen4)
    {
        _rom = rom;
        _gen5 = gen5;
        _gen4 = gen4;
        Identity = gen5?.Identity ?? gen4!.Identity;
        SpeciesNames = gen5?.SpeciesNames() ?? gen4!.SpeciesNames();
        ItemNames = gen5 is not null ? gen5.Text(gen5.Profile.ItemNamesText) : gen4!.Text(gen4.Profile.ItemNamesText);
        MoveNames = gen5 is not null ? gen5.Text(gen5.Profile.MoveNamesText) : gen4!.Text(gen4.Profile.MoveNamesText);
    }

    /// <summary>
    /// Opens an original dump; with <paramref name="allowRomhack"/>, a ROM of a supported game whose tables are not the originals
    /// opens as a romhack instead of being rejected. An original always opens as an original.
    /// </summary>
    internal static NdsProject Open(string path, bool allowRomhack)
    {
        if (path.EndsWith(".ndsevents.json", StringComparison.OrdinalIgnoreCase)) return OpenEventProject(path, allowRomhack);
        var rom = NdsRom.Open(path);
        try
        {
            bool gen4 = NdsIdentity.Identify(rom).Profile.Generation == 4;
            try
            {
                return gen4 ? new NdsProject(rom, null, Gen4Data.Open(rom)) : new NdsProject(rom, Gen5Data.Open(rom), null);
            }
            catch (InvalidDataException) when (allowRomhack)
            {
                return gen4 ? new NdsProject(rom, null, Gen4Data.OpenRomhack(rom)) : new NdsProject(rom, Gen5Data.OpenRomhack(rom), null);
            }
        }
        catch
        {
            rom.Dispose();
            throw;
        }
    }

    // Views of the game with every applied change, rebuilt once per revision.
    private Gen5Data Gen5View => _gen5View ??= _gen5!.WithDraft(new Dictionary<string, byte[]>(_files), new Dictionary<int, byte[]>(_overlays));
    private Gen4Data Gen4View => _gen4View ??= _gen4!.WithDraft(new Dictionary<string, byte[]>(_files), new Dictionary<int, byte[]>(_overlays), _arm9);

    internal IReadOnlyList<NdsCell> Read(NdsSection section) => _gen4 is not null ? NdsCells.Read(Gen4View, section) : NdsCells.Read(Gen5View, section);

    /// <summary>Level-up moves of one species with every applied change, any length.</summary>
    internal IReadOnlyList<NdsLearnsetMove> ReadLearnset(int species) => _gen4 is not null ? NdsLearnsets.Read(Gen4View, species) : NdsLearnsets.Read(Gen5View, species);
    /// <summary>Every species' level-up moves at once (one NARC copy instead of one per species).</summary>
    internal IReadOnlyDictionary<int, IReadOnlyList<NdsLearnsetMove>> ReadAllLearnsets() => _gen4 is not null ? NdsLearnsets.ReadAll(Gen4View, MaxSpecies) : NdsLearnsets.ReadAll(Gen5View, MaxSpecies);
    /// <summary>Most level-up moves a species may have in this game (its longest original list).</summary>
    internal int LearnsetLimit => _gen4 is not null ? NdsLearnsets.Limit(Gen4View) : NdsLearnsets.Limit(Gen5View);

    /// <summary>Whole learnsets replaced (Level Up view: manual saves and "Metrónomo · todos"); the recipe keeps the lists.</summary>
    internal NdsPreview PreviewLearnsets(string action, IReadOnlyDictionary<int, IReadOnlyList<NdsLearnsetMove>> sets) =>
        new(_id, Revision, action, null, _gen4 is not null ? NdsLearnsets.Replace(Gen4View, sets) : NdsLearnsets.Replace(Gen5View, sets),
            new JsonObject { ["Kind"] = "Learnset", ["Action"] = action,
                ["Sets"] = new JsonObject(sets.OrderBy(p => p.Key).Select(p => KeyValuePair.Create(p.Key.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    (JsonNode?)new JsonArray(p.Value.Select(m => (JsonNode?)new JsonArray(m.Move, m.Level)).ToArray())))) });

    /// <summary>Learnsets as a preview would leave them (null when the preview does not change them).</summary>
    internal IReadOnlyDictionary<int, IReadOnlyList<NdsLearnsetMove>>? LearnsetsOf(NdsPreview preview)
    {
        string path = _gen4 is not null ? _gen4.PathOf(Gen4Profile.Learnsets) : _gen5!.PathOf(Gen5Profile.Learnsets);
        return preview.Result.Files.TryGetValue(path, out var narc) ? NdsLearnsets.ParseAll(narc, Generation, MaxSpecies) : null;
    }

    /// <summary>Trainers with every applied change (class, name and team), for the Level Caps and Move Rules tables.</summary>
    internal IReadOnlyList<Gen5Trainer> Trainers() => _gen4 is not null ? Gen4View.Trainers() : Gen5View.Trainers();

    internal NdsPreview PreviewEdits(NdsSection section, IReadOnlyDictionary<string, int> edits) =>
        new(_id, Revision, "Edición manual · " + SectionName(section), null, _gen4 is not null ? NdsCells.Write(Gen4View, section, edits) : NdsCells.Write(Gen5View, section, edits),
            new JsonObject { ["Kind"] = "Edit", ["Section"] = section.ToString(), ["Edits"] = JsonSerializer.SerializeToNode(edits.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(p => p.Key, p => p.Value)) });

    internal IReadOnlyList<NdsCell> ReadTrainerFields() => _gen4 is not null ? NdsTrainerTools.ReadManual(Gen4View) : NdsTrainerTools.ReadManual(Gen5View);
    internal IReadOnlyList<Gen5Trainer> OriginalTrainers() => _gen4 is not null ? _gen4.Trainers() : _gen5!.Trainers();
    internal NdsPreview PreviewTrainerEdits(IReadOnlyDictionary<string, int> edits) =>
        new(_id, Revision, "Edición manual · Entrenadores", null, _gen4 is not null ? NdsTrainerTools.EditManual(Gen4View, edits) : NdsTrainerTools.EditManual(Gen5View, edits),
            new JsonObject { ["Kind"] = "TrainerEdit1", ["Edits"] = JsonSerializer.SerializeToNode(edits.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(p => p.Key, p => p.Value)) });

    internal NdsPreview PreviewRandom(string action, Gen5RandomizerOptions options) =>
        new(_id, Revision, action, options.Seed, _gen4 is not null ? Gen4Randomizer.Generate(Gen4View, options) : Gen5Randomizer.Generate(Gen5View, options),
            new JsonObject { ["Kind"] = "Species", ["Action"] = action, ["Options"] = JsonSerializer.SerializeToNode(options, RecipeJson) });

    /// <summary>
    /// Trainer randomization in one operation: species (and levels, themes, forced evolutions), then the team rules on the result
    /// (team size, moves, held items, IVs, AI, double battles).
    /// </summary>
    internal NdsPreview PreviewTrainers(string action, Gen5RandomizerOptions species, NdsTrainerOptions tools)
    {
        var first = _gen4 is not null ? Gen4Randomizer.Generate(Gen4View, species) : Gen5Randomizer.Generate(Gen5View, species);
        var result = first;
        if (tools.ChangesAnything)
        {
            var files = new Dictionary<string, byte[]>(_files);
            foreach (var (path, data) in first.Files)
                files[path] = data;
            var second = _gen4 is not null
                ? NdsTrainerTools.Generate(_gen4.WithDraft(files, new Dictionary<int, byte[]>(_overlays), first.Arm9 ?? _arm9), tools)
                : NdsTrainerTools.Generate(_gen5!.WithDraft(files, new Dictionary<int, byte[]>(_overlays)), tools);
            var merged = new Dictionary<string, byte[]>(first.Files);
            foreach (var (path, data) in second.Files)
                merged[path] = data;
            var overlays = new Dictionary<int, byte[]>(first.Overlays);
            foreach (var (id, data) in second.Overlays)
                overlays[id] = data;
            result = new Gen5RandomizerResult(merged, [.. first.Changes, .. second.Changes], overlays)
            {
                RecompressOverlays = first.RecompressOverlays.Union(second.RecompressOverlays).ToHashSet(),
                Arm9 = second.Arm9 ?? first.Arm9,
            };
        }
        return new(_id, Revision, action, species.Seed, result, new JsonObject
        {
            ["Kind"] = "Trainers", ["Action"] = action,
            ["Options"] = JsonSerializer.SerializeToNode(species, RecipeJson), ["Tools"] = JsonSerializer.SerializeToNode(tools, RecipeJson),
        });
    }

    /// <summary>Why double battles cannot be used on this ROM, or null when they can.</summary>
    internal string? DoublesProblem => _gen4 is not null ? NdsTrainerTools.DoublesProblem(_gen4) : NdsTrainerTools.DoublesProblem(_gen5!);

    /// <summary>Why the ARM9 tweaks (fastest text, national dex, running without shoes) cannot be applied, or null when they can.</summary>
    internal string? Arm9TweaksProblem => _gen4 is null
        ? "Los juegos de quinta generación guardan el texto instantáneo en el ARM9, protegido por las firmas DSi, y el Pokédex Nacional comparte script con los iniciales"
        : NdsTweaks.Problem(_gen4);
    internal bool IsDiamond => _gen4?.Profile.Kind == Gen4Kind.DiamondPearl;
    internal bool IsPlatinum => _gen4?.Profile.Kind == Gen4Kind.Platinum;

    internal NdsPreview PreviewTweaks(NdsTweakOptions options) =>
        new(_id, Revision, "Ajustes del juego", options.RandomPickupItems ? options.Seed : null, _gen4 is not null ? NdsTweaks.Apply(Gen4View, options) : NdsTweaks.Apply(Gen5View, options),
            new JsonObject { ["Kind"] = "Tweaks", ["Options"] = JsonSerializer.SerializeToNode(options, RecipeJson) });

    /// <summary>Why a section cannot be edited in this ROM (the game lacks it, or a romhack changed what it needs), or null.</summary>
    internal string? SectionProblem(NdsSection section)
    {
        string? feature = section switch
        {
            NdsSection.Shops => Gen5Feature.Shops, NdsSection.Starters => Gen5Feature.Starters, NdsSection.Moves => Gen5Feature.Moves,
            NdsSection.Learnsets => Gen5Feature.Learnsets, NdsSection.Evolutions => Gen5Feature.Evolutions, NdsSection.Trades => Gen5Feature.Trades,
            NdsSection.EggMoves => Gen5Feature.EggMoves, NdsSection.Tutors => Gen5Feature.Tutors, _ => null,
        };
        if (feature is not null && Unavailable.TryGetValue(feature, out string? reason))
            return "No disponible en esta ROM: " + reason + ".";
        if (section == NdsSection.Tutors && Source.Tables.TutorCount == 0)
            return Game + " no tiene tutores de movimientos.";
        if (section == NdsSection.MoveLists && Source.Tables.TutorCount == 0 && Source.MachineTable < 0)
            return Generation == 5 ? Game + " no tiene tutores de movimientos, y su lista de MT está en el ARM9 DSi, que no se modifica."
                : "No disponible en esta ROM: el romhack modifica el ARM9, donde está la lista de MT.";
        return null;
    }

    internal NdsPreview PreviewData(string action, NdsSection section, NdsDataOptions options) =>
        new(_id, Revision, action, options.Seed, _gen4 is not null ? NdsDataRandomizer.Generate(Gen4View, section, options) : NdsDataRandomizer.Generate(Gen5View, section, options),
            new JsonObject { ["Kind"] = "Data", ["Section"] = section.ToString(), ["Action"] = action, ["Options"] = JsonSerializer.SerializeToNode(options, RecipeJson) });

    // ---- Global Template and Batch ----

    internal const string GlobalFormat = "DefinitiveRandomizer.NdsGlobal";
    internal static readonly JsonSerializerOptions RecipeJson = new() { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    /// <summary>The applied operations of this ROM as a replayable recipe, tied to its game code.</summary>
    internal JsonObject CaptureGlobal()
    {
        if (_events?.HasHistory == true) throw new InvalidOperationException("Los eventos de fase 1 se guardan en checkpoints .ndsevents.json y se reconstruyen con la ROM. No forman parte de Global Template ni Batch.");
        return new()
        {
        ["Format"] = GlobalFormat,
        ["Version"] = 1,
        ["Game"] = Identity.Profile.GameCode,
        ["Title"] = Game,
        ["Operations"] = new JsonArray(_history.Select(o => (JsonNode)o.Recipe.DeepClone()).ToArray()),
        };
    }

    internal static JsonObject ReadGlobal(string path)
    {
        var document = JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? throw new InvalidDataException("El archivo no es un Global Template de DS.");
        if (document["Format"]?.GetValue<string>() != GlobalFormat || document["Operations"] is not JsonArray)
            throw new InvalidDataException("El archivo no es un Global Template de Nintendo DS (" + GlobalFormat + ").");
        return document;
    }

    internal static void WriteGlobal(string path, JsonObject document) => File.WriteAllText(path, document.ToJsonString(RecipeJson), new UTF8Encoding(false));

    /// <summary>
    /// Replays a template's operations in order on this ROM, each previewed and applied as if done by hand. With
    /// <paramref name="newSeeds"/>, randomizations draw a new seed (Batch); otherwise they reuse the recorded one.
    /// </summary>
    internal int ApplyGlobal(JsonObject document, bool newSeeds)
    {
        string game = document["Game"]?.GetValue<string>() ?? "";
        if (!string.Equals(game, Identity.Profile.GameCode, StringComparison.Ordinal))
            throw new InvalidOperationException($"El template es de {game} y la ROM abierta es {Identity.Profile.GameCode}: las entradas y claves no coinciden entre juegos.");
        int applied = 0;
        foreach (var node in (JsonArray)document["Operations"]!)
        {
            var op = node as JsonObject ?? throw new InvalidDataException("Operación inválida en el template.");
            Apply(PreviewOperation(op, newSeeds));
            applied++;
        }
        return applied;
    }

    private NdsPreview PreviewOperation(JsonObject op, bool newSeed)
    {
        string kind = op["Kind"]?.GetValue<string>() ?? "";
        NdsSection Section() => Enum.Parse<NdsSection>(op["Section"]!.GetValue<string>());
        // The scope (a set, which System.Text.Json cannot create as IReadOnlySet) is read apart and set back with "with".
        HashSet<int>? scope = null;
        JsonNode Options(string key = "Options")
        {
            var options = (JsonObject)op[key]!.DeepClone();
            if (newSeed)
                options["Seed"] = pk3DS.Core.NX.SwitchSeed.New32();
            scope = options["Scope"]?.Deserialize<HashSet<int>>();
            options.Remove("Scope");
            return options;
        }
        string action = op["Action"]?.GetValue<string>() ?? kind;
        return kind switch
        {
            "Edit" => PreviewEdits(Section(), op["Edits"]!.Deserialize<Dictionary<string, int>>()!),
            "TrainerEdit1" => PreviewTrainerEdits(op["Edits"]!.Deserialize<Dictionary<string, int>>()!),
            "Species" => PreviewRandom(action, Options().Deserialize<Gen5RandomizerOptions>(RecipeJson)! with { Scope = scope }),
            "Trainers" => PreviewTrainers(action, Options().Deserialize<Gen5RandomizerOptions>(RecipeJson)! with { Scope = scope },
                Options("Tools").Deserialize<NdsTrainerOptions>(RecipeJson)! with { Scope = scope }),
            "Data" => PreviewData(action, Section(), Options().Deserialize<NdsDataOptions>(RecipeJson)! with { Scope = scope }),
            "Learnset" => PreviewLearnsets(action, ((JsonObject)op["Sets"]!).ToDictionary(p => int.Parse(p.Key, System.Globalization.CultureInfo.InvariantCulture),
                p => (IReadOnlyList<NdsLearnsetMove>)((JsonArray)p.Value!).Select(m => new NdsLearnsetMove(m![0]!.GetValue<int>(), m[1]!.GetValue<int>())).ToArray())),
            // Batch draws a new seed for the random Pickup items too.
            "Fields" => PreviewFields(op["Table"]!.GetValue<string>(), op["Edits"]!.Deserialize<Dictionary<string, int>>()!),
            "Tweaks" => PreviewTweaks(Options().Deserialize<NdsTweakOptions>(RecipeJson)!),
            _ => throw new InvalidDataException("Tipo de operación desconocido en el template: " + kind),
        };
    }

    /// <summary>
    /// Batch ROM Builder: <paramref name="count"/> new ROMs from the source ROM, each with the template replayed with new seeds,
    /// written as name-N.nds with its change log. Files that exist are never overwritten.
    /// </summary>
    internal static IReadOnlyList<string> BuildBatch(string source, bool allowRomhack, JsonObject document, int count, string folder, string name, IProgress<string>? progress, CancellationToken cancel) =>
        BuildBatch(source, allowRomhack, _ => document, newSeeds: true, count, folder, name, progress, cancel);

    /// <summary>
    /// The same, with the recipe of each ROM (from 0). With <paramref name="newSeeds"/> off it carries its own seeds, as a profile gives them;
    /// <paramref name="done"/> sees each project once its ROM is written.
    /// </summary>
    internal static IReadOnlyList<string> BuildBatch(string source, bool allowRomhack, Func<int, JsonObject> recipe, bool newSeeds, int count, string folder, string name, IProgress<string>? progress, CancellationToken cancel,
        Action<NdsProject, string>? done = null)
    {
        if (count is < 1 or > 20)
            throw new ArgumentException("Entre 1 y 20 ROMs por lote.");
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException("La carpeta de salida no existe: " + folder);
        var targets = Enumerable.Range(1, count).Select(i => Path.Combine(folder, $"{name}-{i}.nds")).ToArray();
        if (targets.FirstOrDefault(t => File.Exists(t) || File.Exists(Path.ChangeExtension(t, ".cambios.txt"))) is { } existing)
            throw new IOException("Ya existe " + existing + "; elige otro nombre o carpeta.");
        var written = new List<string>();
        foreach (string target in targets)
        {
            cancel.ThrowIfCancellationRequested();
            progress?.Report($"Generando {Path.GetFileName(target)} ({written.Count + 1} de {count})…");
            using var project = Open(source, allowRomhack);
            project.ApplyGlobal(recipe(written.Count), newSeeds);
            project.Export(target);
            written.Add(target);
            done?.Invoke(project, target);
        }
        return written;
    }

    /// <summary>Applies a preview made at the current revision: its tables replace the current ones and it joins the change log.</summary>
    internal void Apply(NdsPreview preview)
    {
        if (preview.Owner != _id || preview.Revision != Revision)
            throw new InvalidOperationException("La vista previa pertenece a otra ROM o quedó desactualizada. Genérala de nuevo.");
        // A script archive of this operation must combine with the scripts the events appended; refused now, not when exporting.
        if (preview.Result.Files.ContainsKey(EventScriptPath)) RequireCompatibleScripts(preview.Result.Files);
        var operation = new NdsOperation(preview.Action, preview.Seed, preview.Result.Changes, preview.Recipe);
        void Install()
        {
            foreach (var (path, data) in preview.Result.Files)
                _files[path] = data;
            foreach (var (id, data) in preview.Result.Overlays)
                _overlays[id] = data;
            _recompress.UnionWith(preview.Result.RecompressOverlays);
            if (preview.Result.Arm9 is not null)
                _arm9 = preview.Result.Arm9;
            _history.Add(operation);
            Revision++;
            _gen5View = null;
            _gen4View = null;
        }
        if (_tx is null) { Install(); return; }
        // Persistent project: the resulting tables are built apart, made durable and verified, and only then installed in the session.
        var files = new Dictionary<string, byte[]>(_files, StringComparer.Ordinal); foreach (var (path, data) in preview.Result.Files) files[path] = data;
        var overlays = new Dictionary<int, byte[]>(_overlays); foreach (var (id, data) in preview.Result.Overlays) overlays[id] = data;
        var recompress = _recompress.Union(preview.Result.RecompressOverlays).ToArray(); var record = Project.NdsProjectOperationRecord.Of(operation);
        Commit(current => Compose(current, files, overlays, recompress, preview.Result.Arm9 ?? _arm9, [.. current.Meta.Operations, record], current.Meta.Events, current.State.EventData, current.State.EventScripts), _ => Install());
    }

    /// <summary>Discards every pending change.</summary>
    internal void Reset()
    {
        void Install()
        {
            _events?.Reset();
            _files.Clear();
            _overlays.Clear();
            _recompress.Clear();
            _history.Clear();
            _arm9 = null;
            Revision++;
            _gen5View = null;
            _gen4View = null;
        }
        if (_tx is null) { Install(); return; }
        // Persistent project: discarding is a new generation with nothing in it; the previous one stays in the backups.
        Commit(current => Compose(current, new(StringComparer.Ordinal), new(), [], null, [], current.Meta.Events is { Extra: not null } events ? events with { Operations = [], Audit = [], ImportedFrom = null } : null, null, null), _ => Install());
    }

    /// <summary>Writes the new ROM and its change log, then re-reads the ROM to confirm the tables still parse.</summary>
    internal string Export(string output)
    {
        if (!HasChanges)
            throw new InvalidOperationException("No hay cambios que exportar.");
        string log = Path.ChangeExtension(output, ".cambios.txt");
        if (File.Exists(log))
            throw new IOException("Ya existe el registro de cambios: " + log);
        var all = _history.SelectMany(o => o.Changes).ToArray();
        var exportFiles = new Dictionary<string, byte[]>(_files);
        if (_events?.Replacement() is { } eventBytes) exportFiles[EventArchivePath] = eventBytes;
        if (_events?.ScriptReplacement() is { } scriptBytes)
            exportFiles[EventScriptPath] = exportFiles.TryGetValue(EventScriptPath, out var otherScripts) ? _events.MergeScriptArchive(otherScripts) : scriptBytes;
        var result = new Gen5RandomizerResult(exportFiles, all, new Dictionary<int, byte[]>(_overlays))
        {
            RecompressOverlays = new HashSet<int>(_recompress),
            Arm9 = _arm9,
        };
        int trainers, areas;
        if (_gen4 is not null)
        {
            _gen4.Export(output, result);
            using var exported = NdsRom.Open(output);
            var check = Gen4Data.Open(exported, requireOriginalTables: false);
            (trainers, areas) = (check.Trainers().Count, check.Encounters().Count);
            if (trainers != Gen4View.Trainers().Count || areas != Gen4View.Encounters().Count)
                throw new InvalidDataException("La ROM exportada no conserva el número de entrenadores o de huecos de encuentro.");
        }
        else
        {
            _gen5!.Export(output, result);
            using var exported = NdsRom.Open(output);
            var check = Gen5Data.Open(exported, requireOriginalTables: false);
            (trainers, areas) = (check.Trainers().Count, check.Encounters().Count);
            if (trainers != Gen5View.Trainers().Count || areas != Gen5View.Encounters().Count)
                throw new InvalidDataException("La ROM exportada no conserva el número de entrenadores o de áreas.");
        }
        _events?.VerifyExport(output);
        var text = new StringBuilder();
        text.AppendLine($"Juego: {Game} ({Identity.Profile.GameCode}); volcado original verificado: {(Identity.KnownDump ? "sí" : "no")}{(IsRomhack ? "; romhack (tablas modificadas)" : "")}");
        text.AppendLine($"Origen: {SourcePath}");
        text.AppendLine($"Operaciones: {_history.Count}; cambios: {all.Length}");
        foreach (var operation in _history)
        {
            text.AppendLine();
            text.AppendLine($"== {operation.Action}{(operation.Seed is { } seed ? " · semilla " + seed : "")} · {operation.Changes.Count} cambios");
            foreach (var change in operation.Changes)
                text.AppendLine(Describe(change));
        }
        if (_events?.HasHistory == true)
        {
            text.AppendLine($"\n== Eventos {_events.Data.Profile.Key} · checkpoints independientes de Global/Batch");
            foreach (string entry in _events.Audit) text.AppendLine(entry);
            text.AppendLine(_events.LastCheckpoint is { } checkpoint ? "Checkpoint: " + checkpoint : "Proyecto persistente, generación " + SavedGeneration);
        }
        File.WriteAllText(log, text.ToString(), new UTF8Encoding(true));
        return log;
    }

    internal string Describe(Gen5Change change) => change.Field switch
    {
        "Especie" => $"{change.Location}: {Name(SpeciesNames, change.Before)} → {Name(SpeciesNames, change.After)}",
        "Especie entregada" or "Especie pedida" => $"{change.Location} · {change.Field}: {Name(SpeciesNames, change.Before)} → {Name(SpeciesNames, change.After)}",
        "Movimiento" => $"{change.Location} · {change.Field}: {Name(MoveNames, change.Before)} → {Name(MoveNames, change.After)}",
        "Tipo" or "Tipo 1" or "Tipo 2" => $"{change.Location} · {change.Field}: {Name(TypeNames, change.Before)} → {Name(TypeNames, change.After)}",
        "Categoría" => $"{change.Location} · {change.Field}: {Name(Source.Categories, change.Before)} → {Name(Source.Categories, change.After)}",
        "Crecimiento" => $"{change.Location} · {change.Field}: {Name(NdsDataSource.GrowthNames, change.Before)} → {Name(NdsDataSource.GrowthNames, change.After)}",
        "Método" => $"{change.Location} · {change.Field}: {Name(Source.EvolutionMethods, change.Before)} → {Name(Source.EvolutionMethods, change.After)}",
        "Objeto común" or "Objeto raro" or "Objeto (hierba oscura)" => $"{change.Location} · {change.Field}: {Name(ItemNames, change.Before)} → {Name(ItemNames, change.After)}",
        _ when change.Field.StartsWith("Bytes del", StringComparison.Ordinal) => $"{change.Location}: {change.After} {change.Field.ToLowerInvariant()} cambiados",
        _ when change.Field.StartsWith("Habilidad", StringComparison.Ordinal) => $"{change.Location} · {change.Field}: {Name(AbilityNames, change.Before)} → {Name(AbilityNames, change.After)}",
        _ when change.Field.StartsWith("MT", StringComparison.Ordinal) || change.Field.StartsWith("MO", StringComparison.Ordinal) => $"{change.Location} · {change.Field}: {(change.Before == 1 ? "sí" : "no")} → {(change.After == 1 ? "sí" : "no")}",
        _ when change.Field.EndsWith("Objeto equipado", StringComparison.Ordinal) => $"{change.Location} · {change.Field}: {Name(ItemNames, change.Before)} → {Name(ItemNames, change.After)}",
        _ when change.Field.Contains("· Movimiento ", StringComparison.Ordinal) => $"{change.Location} · {change.Field}: {Name(MoveNames, change.Before)} → {Name(MoveNames, change.After)}",
        "Combate doble" => $"{change.Location}: combate individual → doble",
        "Objeto del inicial" => $"{change.Location} · {change.Field}: {Name(ItemNames, change.Before)} → {Name(ItemNames, change.After)}",
        "Texto" => change.Location,
        "Textos actualizados" => $"{change.Location}: {change.After} textos actualizados (descripción, color del disco y diálogos)",
        _ when change.Location == "Recogida" => $"{change.Location} · {change.Field}: {Name(ItemNames, change.Before)} → {Name(ItemNames, change.After)}",
        _ when change.Field.StartsWith("Tutor ", StringComparison.Ordinal) => $"{change.Location} · {change.Field}: {(change.Before == 1 ? "sí" : "no")} → {(change.After == 1 ? "sí" : "no")}",
        "Objeto" => $"{change.Location}: {change.Field} {Name(ItemNames, change.Before)} → {Name(ItemNames, change.After)}",
        _ when change.Field.StartsWith("Producto", StringComparison.Ordinal) => $"{change.Location} · {change.Field}: {Name(ItemNames, change.Before)} → {Name(ItemNames, change.After)}",
        _ when change.Field.StartsWith("Movimiento ", StringComparison.Ordinal) => $"{change.Location} · {change.Field}: {Name(MoveNames, change.Before)} → {Name(MoveNames, change.After)}",
        _ when change.Field.EndsWith("especie", StringComparison.Ordinal) || change.Field is "Planta" or "Fuego" or "Agua" => $"{change.Location} · {change.Field}: {Name(SpeciesNames, change.Before)} → {Name(SpeciesNames, change.After)}",
        _ => $"{change.Location} · {change.Field}: {change.Before} → {change.After}",
    };

    private static string Name(IReadOnlyList<string> names, int id) => id >= 0 && id < names.Count ? names[id] : "#" + id;

    internal static string SectionName(NdsSection section) => section switch
    {
        NdsSection.Pokemon => "Pokémon",
        NdsSection.Moves => "Movimientos",
        NdsSection.Learnsets => "Level Up",
        NdsSection.Evolutions => "Evoluciones",
        // The species tables are named after what they hold, so they read apart from «MT y tutores» (the move lists) in the sidebar.
        NdsSection.Machines => "Compatibilidad MT/MO",
        NdsSection.Statics => "Estáticos y regalos",
        NdsSection.Trades => "Intercambios",
        NdsSection.EggMoves => "Movimientos huevo",
        NdsSection.Tutors => "Compatibilidad de tutores",
        NdsSection.MoveLists => "MT y tutores",
        NdsSection.Starters => "Iniciales",
        NdsSection.Trainers => "Entrenadores",
        NdsSection.Encounters => "Encuentros",
        NdsSection.FieldItems => "Objetos del mapa",
        _ => "Tiendas",
    };

    public void Dispose() { _store?.Dispose(); _rom.Dispose(); }
}
