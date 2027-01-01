using pk3DS.Core.NDS;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services.Nds;

/// <summary>The guided randomization of DS, Brilliant Diamond and Shining Pearl.</summary>
internal sealed class NdsGuidedPlan : SessionGuidedPlan
{
    private static readonly (NdsSection Section, string Key, string Description)[] Sections =
    [
        (NdsSection.Pokemon, "Personal", "Estadísticas, tipos, habilidades y objetos equipados."),
        (NdsSection.Moves, "Moves", "Propiedades de los movimientos; los aprendizajes se eligen por separado."),
        (NdsSection.Evolutions, "Evolutions", "Destinos de las evoluciones y formas de evolucionar."),
        (NdsSection.Learnsets, LevelUp, "Movimientos aprendidos al subir de nivel."),
        (NdsSection.EggMoves, "EggMoves", "Movimientos heredados por crianza."),
        (NdsSection.MoveLists, "MoveLists", "Los movimientos que enseñan las MT y los tutores."),
        (NdsSection.Machines, "Machines", "Qué Pokémon aprenden cada MT o MO."),
        (NdsSection.Tutors, "Tutors", "Qué Pokémon aprenden de cada tutor."),
        (NdsSection.Trainers, "Trainers", "Equipos y opciones del randomizador de entrenadores."),
        (NdsSection.Encounters, "Wild", "Pokémon salvajes y sus niveles."),
        (NdsSection.Statics, "StaticEncounters", "Combates fijos y Pokémon de regalo."),
        (NdsSection.Starters, "Starters", "Los tres iniciales."),
        (NdsSection.Trades, "Trades", "Intercambios con personajes del juego."),
        (NdsSection.FieldItems, "FieldItems", "Objetos visibles y ocultos del mapa."),
        (NdsSection.Shops, "Marts", "Lo que venden las tiendas."),
        (NdsSection.Items, "Items", "Precios de los objetos."),
        (NdsSection.Pickup, "Pickup", "Lo que encuentra la habilidad Recogida."),
    ];
    private readonly NdsSession _project;
    internal NdsGuidedPlan(NdsSession project)
    {
        _project = project;
        Choices = [.. Sections.Where(s => Available(s.Section)).Select(s => new GuidedChoice(new(s.Key, NdsSession.SectionName(s.Section), s.Description)))];
    }
    // Some games lack the data of these four, or keep it in code that cannot change.
    private bool Available(NdsSection section) => _project.SectionProblem(section) is null
        && (section is not (NdsSection.MoveLists or NdsSection.Tutors or NdsSection.EggMoves or NdsSection.Pickup) || _project.Read(section).Count > 0);
    internal override string Game => _project.Game;
    internal override IReadOnlyList<GuidedChoice> Choices { get; }
    internal override int Operations => _project.History.Count;
    protected override ILevelUpSource Learnsets() => new NdsLevelUpSource(_project);
    internal override IProjectEditor? CreateEditor(string key, CancellationToken cancellationToken = default) => key == LevelUp ? null : new NdsRecordEditor(_project, Sections.First(s => s.Key == key).Section);
}
