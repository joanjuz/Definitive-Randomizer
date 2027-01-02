using System.IO;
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
    /// <summary>The state this change leaves, for a game that keeps whole states instead of changed files (Brilliant Diamond and Shining Pearl).</summary>
    internal object? State { get; init; }
    internal NdsPreview(Guid owner, int revision, string action, uint? seed, Gen5RandomizerResult result, JsonObject recipe)
    { Owner = owner; Revision = revision; Action = action; Seed = seed; Result = result; Recipe = recipe; }
    /// <summary>The same change under the name of what the player asked for.</summary>
    internal NdsPreview Named(string action) => new(Owner, Revision, action, Seed, Result, Recipe) { State = State };
}

/// <summary>
/// An open game that the DS editors, randomizers and profiles work on: a DS ROM (<see cref="NdsProject"/>) or an extraction of Brilliant Diamond or
/// Shining Pearl (<see cref="Bdsp.BdspSession"/>). Changes stack as operations; each carries the recipe that repeats it.
/// </summary>
internal abstract class NdsSession : IDisposable
{
    protected readonly Guid _id = Guid.NewGuid();
    internal abstract string Game { get; }
    internal abstract string GameCode { get; }
    internal abstract string RecipeFormat { get; }
    internal abstract int Generation { get; }
    internal abstract bool IsRomhack { get; }
    internal abstract bool Allows(string feature);
    internal abstract NdsSpeciesSet Species { get; }
    internal int MaxSpecies => Species.Max;
    /// <summary>Increases with every applied change; previews and editors compare it to detect stale data.</summary>
    internal int Revision { get; private protected set; }
    internal abstract bool HasChanges { get; }
    internal abstract IReadOnlyList<NdsOperation> History { get; }
    /// <summary>The mechanics of the history, in order.</summary>
    internal IReadOnlyList<NdsTweakOptions> AppliedTweaks => [.. History.Where(o => o.Recipe["Kind"]?.GetValue<string>() == "Tweaks").Select(o => o.Recipe["Options"].Deserialize<NdsTweakOptions>(RecipeJson)!)];
    internal abstract IReadOnlyList<string> SpeciesNames { get; }
    internal abstract IReadOnlyList<string> ItemNames { get; }
    internal abstract IReadOnlyList<string> MoveNames { get; }
    internal IReadOnlyList<string> TypeNames => Source.TypeNames;
    internal IReadOnlyList<string> AbilityNames => Source.AbilityNames;
    internal abstract NdsDataSource Source { get; }

    /// <summary>Whether a random pick-up may be this item.</summary>
    internal virtual bool CanPlace(int item) => Generation == 4 ? Gen4Randomizer.IsMovableItem(item) : Gen5Randomizer.IsMovableItem(item);
    internal abstract IReadOnlyList<NdsCell> Read(NdsSection section);
    /// <summary>How the editor lists an entry whose own name is only a number, with the place of the game where it is. The keys and the recipes keep the number.</summary>
    internal virtual string EntryLabel(NdsSection section, int entry, string name) => name;
    internal abstract IReadOnlyList<NdsCell> ReadTrainerFields();
    internal abstract IReadOnlyList<NdsLearnsetMove> ReadLearnset(int species);
    internal abstract IReadOnlyDictionary<int, IReadOnlyList<NdsLearnsetMove>> ReadAllLearnsets();
    internal abstract int LearnsetLimit { get; }
    /// <summary>The engine makes the level-up lists longer by itself (<see cref="NdsDataOptions.LearnExpandTo"/>), so the recipe keeps rules and seed.</summary>
    internal virtual bool ExpandsLearnsets => false;
    internal abstract IReadOnlyDictionary<int, IReadOnlyList<NdsLearnsetMove>>? LearnsetsOf(NdsPreview preview);
    internal abstract IReadOnlyList<Gen5Trainer> Trainers();
    internal abstract IReadOnlyList<Gen5Trainer> OriginalTrainers();
    internal abstract string? DoublesProblem { get; }
    internal abstract string? SectionProblem(NdsSection section);

    internal abstract NdsPreview PreviewEdits(NdsSection section, IReadOnlyDictionary<string, int> edits);
    internal abstract NdsPreview PreviewTrainerEdits(IReadOnlyDictionary<string, int> edits);
    internal abstract NdsPreview PreviewLearnsets(string action, IReadOnlyDictionary<int, IReadOnlyList<NdsLearnsetMove>> sets);
    internal abstract NdsPreview PreviewRandom(string action, Gen5RandomizerOptions options);
    internal abstract NdsPreview PreviewTrainers(string action, Gen5RandomizerOptions species, NdsTrainerOptions tools);
    internal abstract NdsPreview PreviewData(string action, NdsSection section, NdsDataOptions options);
    internal abstract NdsPreview PreviewTweaks(NdsTweakOptions options);
    internal abstract NdsPreview PreviewFields(string table, IReadOnlyDictionary<string, int> edits);
    /// <summary>The texts of the game: the groups it keeps them in, the files of one and lines of a file changed by hand.</summary>
    internal abstract IReadOnlyList<(string Key, string Label)> TextGroups { get; }
    internal abstract IReadOnlyList<GameTextBankFile> TextFiles(string group);
    internal abstract NdsPreview PreviewText(string file, IReadOnlyDictionary<int, string> lines);
    internal abstract void Apply(NdsPreview preview);
    internal abstract void Reset();
    /// <summary>A second project with the same changes, in memory: a profile is planned on it before it touches this one.</summary>
    internal abstract NdsSession Twin();
    /// <summary>The game of this session without its changes, in memory.</summary>
    internal abstract NdsSession Clean();
    /// <summary>
    /// Batch: several outputs name-N (ROMs or mods) from the game without changes. <paramref name="recipe"/> gives the operations of each one (from 0);
    /// with <paramref name="newSeeds"/> every random operation draws a new seed. <paramref name="done"/> sees each one written.
    /// </summary>
    internal abstract IReadOnlyList<string> Batch(Func<int, JsonObject> recipe, bool newSeeds, int count, string folder, string name, IProgress<string>? progress, CancellationToken cancel, Action<NdsSession, string>? done = null);
    /// <summary>What the game is written as.</summary>
    internal virtual string Output => "ROM";
    public abstract void Dispose();

    // ---- recipes ----
    internal static readonly JsonSerializerOptions RecipeJson = new() { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };

    private static JsonNode? Json<T>(T options) => JsonSerializer.SerializeToNode(options, RecipeJson);
    private static JsonNode? Json(IReadOnlyDictionary<string, int> edits) => JsonSerializer.SerializeToNode(edits.OrderBy(p => p.Key, StringComparer.Ordinal).ToDictionary(p => p.Key, p => p.Value));
    protected static JsonObject EditRecipe(NdsSection section, IReadOnlyDictionary<string, int> edits) => new() { ["Kind"] = "Edit", ["Section"] = section.ToString(), ["Edits"] = Json(edits) };
    protected static JsonObject TrainerEditRecipe(IReadOnlyDictionary<string, int> edits) => new() { ["Kind"] = "TrainerEdit1", ["Edits"] = Json(edits) };
    protected static JsonObject SpeciesRecipe(string action, Gen5RandomizerOptions options) => new() { ["Kind"] = "Species", ["Action"] = action, ["Options"] = Json(options) };
    protected static JsonObject TrainersRecipe(string action, Gen5RandomizerOptions species, NdsTrainerOptions tools) => new() { ["Kind"] = "Trainers", ["Action"] = action, ["Options"] = Json(species), ["Tools"] = Json(tools) };
    protected static JsonObject DataRecipe(string action, NdsSection section, NdsDataOptions options) => new() { ["Kind"] = "Data", ["Section"] = section.ToString(), ["Action"] = action, ["Options"] = Json(options) };
    protected static JsonObject TweaksRecipe(NdsTweakOptions options) => new() { ["Kind"] = "Tweaks", ["Options"] = Json(options) };
    protected static JsonObject TextRecipe(string file, IReadOnlyDictionary<int, string> lines) => new() { ["Kind"] = "Text", ["Action"] = TextAction, ["Bank"] = file,
        ["Lines"] = new JsonObject(lines.OrderBy(p => p.Key).Select(p => KeyValuePair.Create(p.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), (JsonNode?)JsonValue.Create(p.Value)))) };
    protected const string TextAction = "Edición manual · Textos";
    protected static JsonObject LearnsetRecipe(string action, IReadOnlyDictionary<int, IReadOnlyList<NdsLearnsetMove>> sets) => new() { ["Kind"] = "Learnset", ["Action"] = action,
        ["Sets"] = new JsonObject(sets.OrderBy(p => p.Key).Select(p => KeyValuePair.Create(p.Key.ToString(System.Globalization.CultureInfo.InvariantCulture),
            (JsonNode?)new JsonArray(p.Value.Select(m => (JsonNode?)new JsonArray(m.Move, m.Level)).ToArray())))) };

    /// <summary>The applied operations of this ROM as a replayable recipe, tied to its game code.</summary>
    internal virtual JsonObject CaptureGlobal()
    {
        return new()
        {
        ["Format"] = RecipeFormat,
        ["Version"] = 1,
        ["Game"] = GameCode,
        ["Title"] = Game,
        ["Operations"] = new JsonArray(History.Select(o => (JsonNode)o.Recipe.DeepClone()).ToArray()),
        };
    }

    /// <summary>
    /// Replays a template's operations in order on this ROM, each previewed and applied as if done by hand. With
    /// <paramref name="newSeeds"/>, randomizations draw a new seed (Batch); otherwise they reuse the recorded one.
    /// </summary>
    internal virtual int ApplyGlobal(JsonObject document, bool newSeeds)
    {
        string game = document["Game"]?.GetValue<string>() ?? "";
        if (!string.Equals(game, GameCode, StringComparison.Ordinal))
            throw new InvalidOperationException($"El template es de {game} y el juego abierto es {GameCode}: las entradas y claves no coinciden entre juegos.");
        int applied = 0;
        foreach (var node in (JsonArray)document["Operations"]!)
        {
            var op = node as JsonObject ?? throw new InvalidDataException("Operación inválida en el template.");
            Apply(PreviewOperation(op, newSeeds));
            applied++;
        }
        return applied;
    }

    protected NdsPreview PreviewOperation(JsonObject op, bool newSeed)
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
            "Fields" => PreviewFields(op["Table"]!.GetValue<string>(), op["Edits"]!.Deserialize<Dictionary<string, int>>()!),
            "Text" => PreviewText(op["Bank"]!.GetValue<string>(), ((JsonObject)op["Lines"]!).ToDictionary(p => int.Parse(p.Key, System.Globalization.CultureInfo.InvariantCulture), p => p.Value!.GetValue<string>())),
            // Batch draws a new seed for the random Pickup items too.
            "Tweaks" => PreviewTweaks(Options().Deserialize<NdsTweakOptions>(RecipeJson)!),
            _ => throw new InvalidDataException("Tipo de operación desconocido en el template: " + kind),
        };
    }

    /// <summary>One recorded operation with the seeds it carries, ready to apply.</summary>
    internal NdsPreview Replay(JsonObject operation) => PreviewOperation(operation, newSeed: false);

    internal string Describe(Gen5Change change) => change.Field switch
    {
        "Especie" => $"{change.Location}: {Name(SpeciesNames, change.Before)} → {Name(SpeciesNames, change.After)}",
        "Especie entregada" or "Especie pedida" => $"{change.Location} · {change.Field}: {Name(SpeciesNames, change.Before)} → {Name(SpeciesNames, change.After)}",
        "Movimiento" => $"{change.Location} · {change.Field}: {Name(MoveNames, change.Before)} → {Name(MoveNames, change.After)}",
        "Tipo" or "Tipo 1" or "Tipo 2" => $"{change.Location} · {change.Field}: {Name(TypeNames, change.Before)} → {Name(TypeNames, change.After)}",
        "Categoría" => $"{change.Location} · {change.Field}: {Name(Source.Categories, change.Before)} → {Name(Source.Categories, change.After)}",
        "Crecimiento" => $"{change.Location} · {change.Field}: {Name(NdsDataSource.GrowthNames, change.Before)} → {Name(NdsDataSource.GrowthNames, change.After)}",
        "Método" => $"{change.Location} · {change.Field}: {Name(Source.EvolutionMethods, change.Before)} → {Name(Source.EvolutionMethods, change.After)}",
        "Objeto común" or "Objeto raro" or "Objeto muy raro" or "Objeto (hierba oscura)" => $"{change.Location} · {change.Field}: {Name(ItemNames, change.Before)} → {Name(ItemNames, change.After)}",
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
        NdsSection.Learnsets => "Movimientos por nivel",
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
        NdsSection.Items => "Objetos y precios",
        NdsSection.Pickup => "Recogida",
        NdsSection.Facilities => "Instalaciones de combate",
        NdsSection.Maps => "Mapas",
        _ => "Tiendas",
    };
}
