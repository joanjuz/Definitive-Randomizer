using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core.BDSP;
using pk3DS.Core.NDS;
using ThreeDS.Progressive.Services.Nds;
using ThreeDS.Progressive.Services.RomAnalysis;

namespace ThreeDS.Progressive.Services.Bdsp;

/// <summary>
/// Brilliant Diamond or Shining Pearl opened for editing with the DS editors and randomizers. Each operation leaves a new state over the one before,
/// so undo goes back to it. The extraction is only read: the changes are written as a new mod. The operations are saved after each change, outside the
/// extraction, and are done again when it is opened.
/// </summary>
internal sealed class BdspSession : NdsSession
{
    internal const string Format = "DefinitiveRandomizer.BdspGlobal", RecipeName = "receta-bdsp.json";
    internal const string NoTutors = "Diamante Brillante y Perla Reluciente no tienen una lista de tutores: cada uno está en su guion.";
    private readonly List<(NdsOperation Operation, BdspData Before)> _steps = [];
    private readonly string? _store;
    private BdspData _data;

    internal BdspProject Files { get; }
    internal BdspData Data => _data;
    /// <summary>What happened with the saved operations: empty when there is nothing to say.</summary>
    internal string SaveNote { get; private set; } = "";

    internal override string Game => Files.Game.Name;
    internal override string GameCode => Files.Game.Key;
    internal override string RecipeFormat => Format;
    internal override int Generation => 8;
    internal override bool CanPlace(int item) => Gen5Randomizer.IsMovableItem(item) && _data.Works(item);
    internal override bool IsRomhack => false;
    internal override bool Allows(string feature) => feature != Gen5Feature.Tutors;
    internal override NdsSpeciesSet Species => NdsSpeciesSet.Gen4;
    internal override bool HasChanges => _steps.Any(s => s.Operation.Changes.Count > 0);
    internal override IReadOnlyList<NdsOperation> History => [.. _steps.Select(s => s.Operation)];
    internal override IReadOnlyList<string> SpeciesNames => _data.SpeciesNames;
    internal override IReadOnlyList<string> ItemNames => _data.ItemNames;
    internal override IReadOnlyList<string> MoveNames => _data.MoveNames;
    internal override NdsDataSource Source => _data.Source;
    internal override string? DoublesProblem => null;
    internal override string? SectionProblem(NdsSection section) => section == NdsSection.Tutors ? NoTutors : null;

    private BdspSession(BdspProject files, BdspData data, string? store) => (Files, _data, _store) = (files, data, store);

    /// <param name="store">Folder where the operations are kept, or null for a session that lives only in memory.</param>
    internal static BdspSession Open(string root, string? store) => Open(BdspProject.Open(root), store);
    internal static BdspSession Open(BdspProject files, string? store)
    {
        string? path = store is null ? null : Path.Combine(store, "BDSP-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(files.Root.ToUpperInvariant())))[..32] + ".json");
        var session = new BdspSession(files, BdspData.Open(files), path);
        session.Restore();
        return session;
    }
    internal static string DefaultStore => Nds.Project.NdsProjectLocator.DefaultAlternativeRoot;

    private void Restore()
    {
        if (_store is null || !File.Exists(_store))
            return;
        try
        {
            ApplyGlobal(ReadGlobal(_store), newSeeds: false);
            SaveNote = $"Se recuperaron {_steps.Count} operaciones guardadas.";
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidDataException or InvalidOperationException or ArgumentException or UnauthorizedAccessException or FormatException or KeyNotFoundException or NullReferenceException)
        {
            // Never half a session: what could not be repeated stays in its file, next to the new one.
            while (_steps.Count > 0)
                Pop();
            string kept = _store + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + ".bak";
            try { File.Copy(_store, kept, overwrite: false); } catch (Exception io) when (io is IOException or UnauthorizedAccessException) { kept = _store; }
            SaveNote = "No se pudieron repetir los cambios guardados (" + e.Message + "). El proyecto se abre sin cambios; quedan en " + kept + ".";
        }
    }

    private void Save()
    {
        if (_store is null)
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_store)!);
            string temp = _store + ".tmp";
            WriteGlobal(temp, CaptureGlobal());
            File.Move(temp, _store, overwrite: true);
            SaveNote = "Cambios guardados.";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { SaveNote = "No se pudieron guardar los cambios: " + e.Message; }
    }

    private IReadOnlyList<string>? _itemPlaces;
    internal override string EntryLabel(NdsSection section, int entry, string name)
    {
        if (section != NdsSection.FieldItems)
            return name;
        _itemPlaces ??= _data.FieldItemPlaces();
        return entry < _itemPlaces.Count && _itemPlaces[entry].Length > 0 ? _itemPlaces[entry] + " · " + char.ToLowerInvariant(name[0]) + name[1..] : name + " · sin lugar en el mapa";
    }
    internal override IReadOnlyList<NdsCell> Read(NdsSection section) => _data.Read(section);
    internal override IReadOnlyList<NdsCell> ReadTrainerFields() => _data.ReadTrainerFields();
    internal override IReadOnlyList<NdsLearnsetMove> ReadLearnset(int species) => _data.Learnset(species);
    internal override IReadOnlyDictionary<int, IReadOnlyList<NdsLearnsetMove>> ReadAllLearnsets() => _data.Learnsets();
    internal override int LearnsetLimit => _data.LearnsetLimit;
    internal override bool ExpandsLearnsets => true;
    internal override IReadOnlyDictionary<int, IReadOnlyList<NdsLearnsetMove>>? LearnsetsOf(NdsPreview preview) => ((BdspData)preview.State!).Learnsets();
    internal override IReadOnlyList<Gen5Trainer> Trainers() => _data.Trainers();
    internal override IReadOnlyList<Gen5Trainer> OriginalTrainers() => _data.Original.Trainers();

    private NdsPreview Make(string action, uint? seed, (BdspData Next, IReadOnlyList<Gen5Change> Changes) made, JsonObject recipe) =>
        new(_id, Revision, action, seed, new Gen5RandomizerResult(new Dictionary<string, byte[]>(), made.Changes, new Dictionary<int, byte[]>()), recipe) { State = made.Next };
    internal override NdsPreview PreviewEdits(NdsSection section, IReadOnlyDictionary<string, int> edits) => Make("Edición manual · " + SectionName(section), null, _data.Write(section, edits), EditRecipe(section, edits));
    internal override IReadOnlyList<(string Key, string Label)> TextGroups => [.. new[] { ("spanish", "Español"), ("english", "Inglés"), ("french", "Francés"), ("german", "Alemán"), ("italian", "Italiano"),
        ("jpn", "Japonés (kana)"), ("jpn_kanji", "Japonés (kanji)"), ("korean", "Coreano"), ("simp_chinese", "Chino simplificado"), ("trad_chinese", "Chino tradicional") }.Where(l => Files.Has("Message/" + l.Item1))];
    internal override IReadOnlyList<GameTextBankFile> TextFiles(string group) => _data.TextFiles(group);
    internal override NdsPreview PreviewText(string file, IReadOnlyDictionary<int, string> lines) => Make(TextAction, null, _data.WriteText(file, lines), TextRecipe(file, lines));
    internal override NdsPreview PreviewTrainerEdits(IReadOnlyDictionary<string, int> edits) => Make("Edición manual · Entrenadores", null, _data.Write(NdsSection.Trainers, edits, trainerFields: true), TrainerEditRecipe(edits));
    internal override NdsPreview PreviewLearnsets(string action, IReadOnlyDictionary<int, IReadOnlyList<NdsLearnsetMove>> sets) => Make(action, null, _data.ReplaceLearnsets(sets), LearnsetRecipe(action, sets));
    internal override NdsPreview PreviewRandom(string action, Gen5RandomizerOptions options) => Make(action, options.Seed, _data.Randomize(options), SpeciesRecipe(action, options));
    internal override NdsPreview PreviewTrainers(string action, Gen5RandomizerOptions species, NdsTrainerOptions tools)
    {
        var made = _data.Randomize(species);
        if (tools.ChangesAnything)
        {
            var second = made.Next.TrainerRules(tools);
            made = (second.Next, [.. made.Changes, .. second.Changes]);
        }
        return Make(action, species.Seed, made, TrainersRecipe(action, species, tools));
    }
    internal override NdsPreview PreviewData(string action, NdsSection section, NdsDataOptions options) => SectionProblem(section) is { } problem ? throw new ArgumentException(problem)
        : Make(action, options.Seed, _data.RandomizeData(section, options), DataRecipe(action, section, options));
    internal override NdsPreview PreviewTweaks(NdsTweakOptions options) => Make("Mecánicas", null, _data.Tweaks(options), TweaksRecipe(options));
    internal override NdsPreview PreviewFields(string table, IReadOnlyDictionary<string, int> edits) => throw new ArgumentException("Estos juegos no tienen esa tabla: " + table);

    internal override void Apply(NdsPreview preview)
    {
        if (preview.Owner != _id || preview.Revision != Revision)
            throw new InvalidOperationException("La vista previa pertenece a otro proyecto o quedó desactualizada. Genérala de nuevo.");
        _steps.Add((new NdsOperation(preview.Action, preview.Seed, preview.Result.Changes, preview.Recipe), _data));
        _data = (BdspData)preview.State!;
        Revision++;
        if (!_replaying)
            Save();
    }
    private void Pop()
    {
        _data = _steps[^1].Before;
        _steps.RemoveAt(_steps.Count - 1);
        Revision++;
    }
    /// <summary>Takes back the last operation; false when there is none.</summary>
    internal bool Undo()
    {
        if (_steps.Count == 0)
            return false;
        Pop();
        Save();
        return true;
    }
    internal override void Reset()
    {
        if (_steps.Count == 0)
            return;
        _data = _data.Original;
        _steps.Clear();
        Revision++;
        Save();
    }
    /// <summary>A template or a profile is all or nothing, and it is saved once.</summary>
    private bool _replaying;
    internal override int ApplyGlobal(JsonObject document, bool newSeeds)
    {
        int before = _steps.Count;
        _replaying = true;
        try
        {
            int applied = base.ApplyGlobal(document, newSeeds);
            Save();
            return applied;
        }
        catch
        {
            while (_steps.Count > before)
                Pop();
            throw;
        }
        finally { _replaying = false; }
    }

    internal override BdspSession Twin()
    {
        // States never change, so the twin can start from the same one.
        var twin = new BdspSession(Files, _data, null);
        twin._steps.AddRange(_steps);
        return twin;
    }
    /// <summary>The same game without changes, in memory.</summary>
    internal override BdspSession Clean() => new(Files, _data.Original, null);
    /// <summary>A mod read over this game, for the analysis; nothing of it is applied.</summary>
    internal BdspSession OpenOver(string mod)
    {
        var files = Files.Over(mod);
        return new(files, _data.Original.Over(files), null);
    }
    /// <summary>What a mod has and this session does not repeat, by file of the game.</summary>
    internal IReadOnlyList<AnalysisFile> Differences(BdspSession mod, CancellationToken token)
    {
        string[] known = [BdspProject.Masterdatas, BdspProject.Settings, BdspProject.Scripts, BdspProject.Personal, BdspProject.Underground, BdspProject.UiTables, BdspProject.Digging, .. BdspProject.Languages.Select(l => "Message/" + l)];
        var list = new List<AnalysisFile>();
        foreach (string file in mod.Files.ModFiles())
        {
            token.ThrowIfCancellationRequested();
            if (!known.Contains(file))
            {
                list.Add(new(file, AnalysisFileState.NotIncluded, Files.Has(file) ? "Otros archivos del juego" : "Archivos nuevos", "Gráficos, mapas, sonido, textos u otros datos sin editor."));
                continue;
            }
            var different = _data.Different(mod._data, file);
            if (different.Count > 0)
                list.Add(new(file, AnalysisFileState.Partial, file.StartsWith("Message/", StringComparison.Ordinal) ? "Textos" : "Datos del juego", "Tienen datos que el perfil no lleva: " + string.Join(", ", different.Take(6)) + (different.Count > 6 ? $" y {different.Count - 6} más" : "") + "."));
        }
        if (mod.Files.OtherPatches > 0)
            list.Add(new("exefs", AnalysisFileState.NotIncluded, "Código del juego", "El mod cambia el programa del juego; un perfil no lleva esos cambios."));
        return list;
    }
    public override void Dispose() { }

    internal static JsonObject ReadGlobal(string path)
    {
        var document = JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
        if (document?["Format"]?.GetValueKind() != JsonValueKind.String || document["Format"]!.GetValue<string>() != Format || document["Operations"] is not JsonArray || document["Version"]?.GetValue<int>() != 1)
            throw new InvalidDataException("El archivo no es un Global Template de Diamante Brillante o Perla Reluciente.");
        return document;
    }
    internal static void WriteGlobal(string path, JsonObject document) => File.WriteAllText(path, document.ToJsonString(RecipeJson), new UTF8Encoding(false));

    /// <summary>Writes the mod with its list of changes and the recipe that repeats it.</summary>
    internal int Export(string folder, bool atmosphere)
    {
        if (!HasChanges)
            throw new InvalidOperationException("No hay cambios que exportar.");
        var files = _data.ChangedFiles();
        if (files.Count == 0 && _data.CodePatch() is null)
            throw new InvalidOperationException("Los cambios dejan el juego como el original: no hay nada que exportar.");
        Files.Export(folder, files, atmosphere, new Dictionary<string, string>
        {
            [RecipeName] = CaptureGlobal().ToJsonString(RecipeJson), ["cambios.txt"] = Report(files.Count), ["LEEME.txt"] = Instructions(atmosphere),
        }, _data.CodePatch());
        return files.Count;
    }
    private string Report(int files)
    {
        var text = new StringBuilder().AppendLine($"{Game} 1.3.0").AppendLine($"Operaciones: {_steps.Count}; cambios: {_steps.Sum(s => s.Operation.Changes.Count)}; archivos: {files}");
        foreach (var (operation, _) in _steps)
        {
            text.AppendLine().AppendLine($"== {operation.Action}{(operation.Seed is { } seed ? " · semilla " + seed : "")} · {operation.Changes.Count} cambios");
            foreach (var change in operation.Changes)
                text.AppendLine(Describe(change));
        }
        return text.ToString();
    }
    private string Instructions(bool atmosphere) =>
        $"{Game} 1.3.0 · mod de datos\r\n\r\n" +
        (atmosphere ? "Copia la carpeta «atmosphere» a la raíz de la tarjeta SD.\r\n"
            : $"En Ryujinx: clic derecho en el juego, «Abrir carpeta de mods», y copia ahí esta carpeta completa (con «romfs» dentro).\r\nID del título: {Files.Game.TitleId}\r\n") +
        "Necesita el juego con la actualización 1.3.0. Empieza una partida nueva y no lo combines con otro mod que cambie los mismos archivos.\r\n" +
        (!_data.RoamersChange && !_data.StarterPictures && !_data.TradesTakeAny && !_data.ItemsReturn && !_data.HasDoubles && !_data.HasSeveralTeams && !_data.HasReminderLevels && _data.Extras == new BdspExtras() ? "" : $"La carpeta «{(atmosphere ? "exefs_patches" : "exefs")}» cambia " +
            string.Join("; ", new[] { _data.StarterPictures ? "la imagen de los iniciales en el maletín" : "", _data.RoamersChange ? "los dos Pokémon que huyen por la región" : "", _data.TradesTakeAny ? "la comprobación de los intercambios, que sin ella detienen el juego" : "", _data.ItemsReturn ? "los objetos equipados, que vuelven tras el combate" : "",
                _data.HasDoubles ? "los combates dobles contra un solo entrenador" : "", _data.HasSeveralTeams ? "los entrenadores con varios equipos, que sacan uno al azar en cada combate" : "", _data.HasReminderLevels ? "el recordador de movimientos, que respeta el nivel de los que vienen de las preevoluciones" : "", _data.Extras.EndlessCure ? "la Cura Infinita, que cura a tu equipo y no se gasta" : "",
                _data.Extras.ExperiencePercent != 100 ? $"la experiencia de los combates (el {_data.Extras.ExperiencePercent} %)" : "",
                _data.Extras.EndlessRepel ? "el Repelente Infinito, que se enciende y se apaga y no se gasta" : "", _data.Extras.EndlessCandy ? "el Caramelo Infinito, que no se gasta" : "", _data.Extras.SinglePurchase ? "la compra única en las tiendas especiales" : "", _data.Extras.LevelCaps.Length > 0 ? "los topes de nivel de tus Pokémon (" + _data.Extras.LevelCaps.Replace(",", ", ") + ")" : "", _data.Extras.ShinyRolls > 1 ? $"la probabilidad de shiny (1 entre {BdspExtras.OddsOf(_data.Extras.ShinyRolls)})" : "",
                _data.Extras.RememberMoves || _data.Extras.RenameInMenu ? "el menú de cada Pokémon del equipo" : ""}.Concat(BdspSmallChange.In(_data.Extras.Changes).Select(c => c.ReadMe)).Where(t => t.Length > 0)) +
            (atmosphere ? ": cópiala también.\r\n" : ": déjala junto a «romfs».\r\n")) +
        (_data.StartersChange && !_data.StarterPictures ? "El maletín enseña a Turtwig, Chimchar y Piplup, pero dice el nombre de los iniciales nuevos y son los que recibes, en ese orden.\r\n" : "") +
        $"Para repetir este mismo mod, carga «{RecipeName}» en «Global Template y Batch».\r\n";

    internal override string Output => "mod";
    /// <summary>The mods are written for a console with Atmosphère instead of Ryujinx.</summary>
    internal bool Console { get; set; }

    /// <summary>Each mod in its own folder name-N; a folder that exists is never touched.</summary>
    internal override IReadOnlyList<string> Batch(Func<int, JsonObject> recipe, bool newSeeds, int count, string folder, string name, IProgress<string>? progress, CancellationToken cancel, Action<NdsSession, string>? done = null)
    {
        if (count is < 1 or > 20)
            throw new ArgumentException("Entre 1 y 20 mods por lote.");
        if (!Directory.Exists(folder))
            throw new DirectoryNotFoundException("La carpeta de salida no existe: " + folder);
        string[] targets = [.. Enumerable.Range(1, count).Select(i => Path.Combine(folder, $"{name}-{i}"))];
        if (targets.FirstOrDefault(t => Directory.Exists(t) || File.Exists(t)) is { } existing)
            throw new IOException("Ya existe " + existing + "; elige otro nombre o carpeta.");
        var written = new List<string>();
        foreach (string target in targets)
        {
            cancel.ThrowIfCancellationRequested();
            progress?.Report($"Generando {Path.GetFileName(target)} ({written.Count + 1} de {count})…");
            var made = Clean();
            made.ApplyGlobal(recipe(written.Count), newSeeds);
            made.Export(target, Console);
            written.Add(target);
            done?.Invoke(made, target);
        }
        return written;
    }
}
