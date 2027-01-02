using System.IO;
using pk3DS.Core.NDS;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services.Nds;

/// <summary>The CSV templates of 3DS (moves, evolutions and base stats) for DS, Brilliant Diamond and Shining Pearl.</summary>
internal static class NdsTemplates
{
    internal static bool Supports(NdsSection section) => section is NdsSection.Moves or NdsSection.Evolutions or NdsSection.Pokemon;

    internal static TemplateEdits Read(NdsSession project, NdsSection section, string path, IReadOnlySet<int>? scope = null)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("Elige el CSV que quieres aplicar.");
        path = Path.GetFullPath(path);
        var cells = project.Read(section).ToDictionary(c => (c.Entry, c.Local));
        TemplateCell? Cell(int entry, string local) => cells.TryGetValue((entry, local), out var c) ? new(c.Key, c.Value, c.Min, c.Max) : null;
        bool In(int entry) => scope is null || scope.Contains(entry);
        string Name(IReadOnlyList<string> names, int id) => id >= 0 && id < names.Count && names[id].Length > 0 ? names[id] : "#" + id;
        // Later Pokémon have a number too: the rows that name them are left out and said, not refused.
        string[] names = [.. project.SpeciesNames, .. Enumerable.Repeat("", Math.Max(0, 2048 - project.SpeciesNames.Count))];
        switch (section)
        {
            case NdsSection.Moves:
            {
                var rows = MoveTemplates.LoadMovePatches(path, [.. project.MoveNames]).Where(r => In(r.Move)).ToArray();
                Some(rows.Length);
                return CellTemplates.Moves(rows, Cell, m => Name(project.MoveNames, m), [.. project.TypeNames], cells.Values.Where(c => c.Local == "Effect").Max(c => c.Value), project.Generation == 4);
            }
            case NdsSection.Evolutions:
            {
                var rows = EvolutionTemplates.Load(path, names, [.. project.ItemNames], 8).Where(r => In(r.Source)).ToArray();
                Some(rows.Length);
                // Gen4 has no Karrablast/Shelmet trade: the methods after it are one number lower there.
                return CellTemplates.Evolutions(rows, Cell, s => s > project.MaxSpecies ? "#" + s : Name(project.SpeciesNames, s), 7, m => project.Generation != 4 ? m : m == 7 ? -1 : m > 7 ? m - 1 : m, s => s <= project.MaxSpecies && project.Species.Exists(s));
            }
            case NdsSection.Pokemon:
            {
                var rows = PokemonStatTemplates.Load(path, names).Where(r => In(r.Entry)).ToArray();
                Some(rows.Length);
                return CellTemplates.Stats(rows, (entry, stat) => Cell(entry, "Stat" + Array.IndexOf(Stats, stat)), s => Name(project.SpeciesNames, s), s => s <= project.MaxSpecies);
            }
            default: throw new InvalidOperationException("Esta sección no tiene templates.");
        }
        static void Some(int rows) { if (rows == 0) throw new InvalidDataException("No hay filas del template dentro del alcance elegido."); }
    }
    private static readonly string[] Stats = ["HP", "ATK", "DEF", "SPE", "SPA", "SPD"];
}

internal sealed partial class NdsRecordEditor
{
    public string TemplateButton => _section switch { NdsSection.Moves => "Balance y templates", NdsSection.Evolutions => "Template de evoluciones", NdsSection.Pokemon => "Template de estadísticas", _ => "" };
    public string DefaultTemplatePath => _section == NdsSection.Evolutions ? Path.Combine(AppContext.BaseDirectory, "custom_balance_templates", "evolutions_gen7.csv") : "";
    public string TemplateHelp => _section switch
    {
        NdsSection.Moves => "Aplica los movimientos del CSV que cargues. Sirven los de 3DS: lo que este juego no tiene se deja fuera y se avisa.",
        NdsSection.Pokemon => "Aplica las estadísticas base del CSV que cargues. Las casillas vacías conservan su valor.",
        _ => "Se conservarán las evoluciones originales y se añadirán o actualizarán las rutas del CSV.",
    };

    public EditorProposal PreviewTemplate(string path, IReadOnlyList<int> scope)
    {
        Refresh();
        if (scope.Count == 0)
            throw new ArgumentException("No hay entradas en el alcance elegido.");
        var edits = NdsTemplates.Read(_project, _section, path, scope.Count == Entries.Count ? null : scope.ToHashSet());
        return Propose(_project.PreviewEdits(_section, edits.Edits).Named(TemplateButton), 0).Warned(edits.Notes);
    }
}
