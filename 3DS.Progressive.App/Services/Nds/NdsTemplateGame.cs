using ThreeDS.Progressive.Models;
using pk3DS.Core.NDS;

namespace ThreeDS.Progressive.Services.Nds;

/// <summary>The template creator in DS, Brilliant Diamond and Shining Pearl.</summary>
internal sealed class NdsTemplateGame(NdsSession project) : CellTemplateGame
{
    protected override int Generation => project.Generation;
    protected override string Game => project.Game;
    protected override string[] MoveNames { get; } = [.. project.MoveNames];
    protected override string[] ItemNames { get; } = [.. project.ItemNames];
    // Diamond has the unknown type at 9: the templates leave it out, as NdsTemplates reads them.
    protected override string[] Types { get; } = [.. project.TypeNames.Where((_, i) => project.Generation != 4 || i != 9)];
    protected override string[] EntryNames { get; } = [.. project.SpeciesNames, .. Enumerable.Repeat("", Math.Max(0, 2048 - project.SpeciesNames.Count))];
    protected override IEnumerable<int> MoveIds => _moves.Value.Keys.Where(m => m > 0).Order();
    private readonly Lazy<Dictionary<int, (int Type, int Category)>> _moves = new(() => project.Read(NdsSection.Moves).Where(c => c.Local is "Type" or "Category").GroupBy(c => c.Entry)
        .ToDictionary(g => g.Key, g => (g.First(c => c.Local == "Type").Value, g.First(c => c.Local == "Category").Value)));
    protected override IEnumerable<(int Id, string Name)> Species => Enumerable.Range(1, project.MaxSpecies).Where(project.Species.Exists).Select(s => (s, project.SpeciesNames[s]));
    // Gen4 has no Karrablast/Shelmet trade: its methods from there on are one number higher in a template.
    protected override IReadOnlyList<TemplateChoice> Methods => [.. project.Source.EvolutionMethods.Select((name, i) => new TemplateChoice((project.Generation == 4 && i >= 7 ? i + 1 : i).ToString(System.Globalization.CultureInfo.InvariantCulture), name)).Where(c => c.Value != "0")];

    internal override (int Type, int Category) Move(int id)
    {
        if (!_moves.Value.TryGetValue(id, out var move))
            throw new System.IO.InvalidDataException("Movimiento fuera del catálogo de este juego.");
        // Gen4 numbers: physical 0, special 1, status 2, and the types after the unknown one.
        return project.Generation != 4 ? move : (move.Type > 9 ? move.Type - 1 : move.Type, move.Category switch { 0 => 1, 1 => 2, _ => 0 });
    }

    internal override IReadOnlyList<(int Id, string Name)> Catalogue => [.. Enumerable.Range(1, ItemNames.Length - 1).Where(i => ItemNames[i].Length > 0 && project.CanPlace(i)).Select(i => (i, ItemNames[i]))];

    protected override IReadOnlyList<(string Key, string Label, bool On)> ItemOptions =>
        [("Even", "Repartir por igual (no se repite uno hasta que salen todos)", false), ("NoBad", "Excluir objetos poco útiles", false), ("NoLuckyEgg", "Excluir Huevo Suerte", false),
         .. project.Generation == 5 ? new[] { ("NoCollector", "Excluir objetos que solo compran los coleccionistas", false) } : []];

    protected override IReadOnlyList<TemplateChoice> ShopPlaces() => [.. project.Read(NdsSection.Shops).Where(c => c.Kind == NdsValueKind.Item)
        .Select(c => new TemplateChoice(c.Key, $"{project.EntryLabel(NdsSection.Shops, c.Entry, c.EntryName)} · {c.Field} · {(c.Value > 0 && c.Value < ItemNames.Length ? ItemNames[c.Value] : "vacío")}"))];

    protected override Outcome Csv(string kind, string path, bool apply) =>
        Through(new NdsRecordEditor(project, kind switch { "Moves" => NdsSection.Moves, "Evolutions" => NdsSection.Evolutions, _ => NdsSection.Pokemon }), path, apply);

    protected override Outcome Shops(IReadOnlyDictionary<string, int> edits, bool apply) => Done(project.PreviewEdits(NdsSection.Shops, edits).Named("Template de tiendas"), apply);

    protected override Outcome Items(IReadOnlyDictionary<string, int> options, IReadOnlyList<int>? pool, uint seed, bool apply)
    {
        bool On(string key) => options.GetValueOrDefault(key) == 1;
        return Done(project.PreviewRandom("Template de objetos del mapa", new Gen5RandomizerOptions(seed) { FieldItems = On("Even") ? Gen5ItemMode.Even : Gen5ItemMode.Random,
            BanBadItems = On("NoBad"), BanLuckyEgg = On("NoLuckyEgg"), BanCollectorItems = On("NoCollector"), ItemPool = pool }), apply);
    }

    private Outcome Done(NdsPreview preview, bool apply)
    {
        if (apply && preview.Result.Changes.Count > 0)
            project.Apply(preview);
        return new([.. preview.Result.Changes.Select(c => new BatchChange(0, c.Location, c.Field, Name(c, c.Before), Name(c, c.After)))], []);
        string Name(Gen5Change change, int value)
        {
            string text = project.Describe(change with { Before = value, After = value });
            int arrow = text.LastIndexOf(" → ", StringComparison.Ordinal);
            return arrow < 0 ? value.ToString(System.Globalization.CultureInfo.InvariantCulture) : text[(arrow + 3)..];
        }
    }
}
