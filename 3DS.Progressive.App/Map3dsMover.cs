using pk3DS.Core.Maps;
using pk3DS.Core.Maps.Gen6;
using System.IO;
using ThreeDS.Progressive.Services;

namespace ThreeDS.Progressive;

/// <summary>
/// Connects the map view to the project: writes a previewed NPC move through
/// <see cref="Map3dsNpcMoveService"/> (history, undo, rebuild) and rebuilds the
/// adapter from the files on disk afterwards. Tests can pass their own delegates.
/// </summary>
internal sealed class Map3dsMover(Func<IMapEditorBackend, int, int, int, int, string> move, Func<IMapEditorBackend> reload,
    Func<int, bool>? canRestore = null, Func<int, string>? restore = null,
    Func<IMapEditorBackend, int, int, double, int?, string>? view = null,
    Func<IMapEditorBackend, int, int, int, double, string>? addNurse = null,
    Func<IMapEditorBackend, int, IReadOnlyCollection<(int X, int Y)>, int?, string>? paintCatch = null,
    Func<IMapEditorBackend, int, (int X, int Y), int, string>? addGrass = null, Func<int, bool>? canUndoGrass = null, Func<int, string>? undoGrass = null,
    Func<IMapEditorBackend, int, int, int, double, string>? addReminder = null,
    Func<IMapEditorBackend, int, IReadOnlyCollection<(int X, int Y)>, int?, string>? previewCatch = null)
{
    /// <summary>
    /// Prepares the catch zone without writing and describes what it will change beyond the cells (X/Y grass generated
    /// or enabled). The prepared result is kept, so saving the same cells and source writes exactly what was shown.
    /// </summary>
    internal string? PreviewCatch(IMapEditorBackend backend, int zone, IReadOnlyCollection<(int X, int Y)> cells, int? source) =>
        previewCatch?.Invoke(backend, zone, cells, source);
    /// <summary>Adds visible grass (a vanilla grass patch) centred on a cell of the area; it does not create encounters.</summary>
    internal string AddGrass(IMapEditorBackend backend, int zone, (int X, int Y) centre, int template) =>
        (addGrass ?? throw new InvalidOperationException("Este juego no admite hierba visible."))(backend, zone, centre, template);
    internal bool CanAddGrass => addGrass is not null;
    /// <summary>Whether the area's last visible grass can be undone from its restore point.</summary>
    internal bool CanUndoGrass(int zone) => canUndoGrass?.Invoke(zone) == true;
    internal string UndoGrass(int zone) => (undoGrass ?? throw new InvalidOperationException("Este juego no admite hierba visible."))(zone);
    /// <summary>Turns plain-ground cells of a zone into cells with encounters, copying the table of <paramref name="source"/> when the zone has none.</summary>
    internal string PaintCatch(IMapEditorBackend backend, int zone, IReadOnlyCollection<(int X, int Y)> cells, int? source) =>
        (paintCatch ?? throw new InvalidOperationException("Este juego no admite zonas de captura."))(backend, zone, cells, source);
    internal bool CanPaintCatch => paintCatch is not null;
    /// <summary>Adds a Pokémon Center nurse on cell (x, y) of the zone, looking towards <paramref name="facing"/> (compass degrees).</summary>
    internal string AddNurse(IMapEditorBackend backend, int zone, int x, int y, double facing) =>
        (addNurse ?? throw new InvalidOperationException("Este juego no admite añadir enfermeras."))(backend, zone, x, y, facing);
    internal bool CanAddNurse => addNurse is not null;
    /// <summary>Adds the accredited X/Y move reminder through the same project history transaction.</summary>
    internal string AddReminder(IMapEditorBackend backend, int zone, int x, int y, double facing) =>
        (addReminder ?? throw new InvalidOperationException("Este juego no admite añadir recordadores."))(backend, zone, x, y, facing);
    internal bool CanAddReminder => addReminder is not null;
    /// <summary>Writes a previewed facing (compass degrees) and, where the game has one, sight range.</summary>
    internal string SetView(IMapEditorBackend backend, int zone, int npc, double facing, int? sight) =>
        (view ?? throw new InvalidOperationException("Este juego no escribe la orientación."))(backend, zone, npc, facing, sight);
    internal bool CanSetView => view is not null;
    internal string Move(IMapEditorBackend backend, int zone, int npc, int x, int y) => move(backend, zone, npc, x, y);
    internal IMapEditorBackend Reload() => reload();
    /// <summary>Whether the zone/area can go back exactly to its state before the last move made here.</summary>
    internal bool CanRestore(int zone) => canRestore?.Invoke(zone) == true;
    internal string Restore(int zone) => restore?.Invoke(zone) ?? throw new InvalidOperationException("Este juego deshace los movimientos desde el historial.");

    private static bool Try(Func<bool> check)
    {
        try { return check(); } catch (Exception ex) when (ex is IOException or InvalidDataException) { return false; }
    }

    /// <summary>Brilliant Diamond and Shining Pearl: each change is an edit of the «Mapas» section, with its entry in the history.</summary>
    internal static Map3dsMover For(Services.Bdsp.BdspSession session, Action changed)
    {
        string Write(string action, IReadOnlyDictionary<string, int> edits)
        {
            session.Apply(session.PreviewEdits(pk3DS.Core.NDS.NdsSection.Maps, edits).Named("Mapas · " + action));
            changed();
            return action;
        }
        static pk3DS.Core.BDSP.BdspMapBackend Of(IMapEditorBackend backend) => backend as pk3DS.Core.BDSP.BdspMapBackend ?? throw new InvalidOperationException("El adaptador no admite escritura.");
        return new((b, zone, index, x, y) => Write($"Personaje movido a ({x}, {y})", Of(b).Move(zone, index, x, y)), () => new pk3DS.Core.BDSP.BdspMapBackend(session.Data),
            view: (b, zone, index, facing, sight) => Write("Dirección de un personaje", Of(b).Look(zone, index, facing, sight)),
            addNurse: (b, zone, x, y, facing) => Write($"Enfermera en ({x}, {y})", Of(b).Nurse(zone, x, y, facing)),
            paintCatch: (b, zone, cells, source) => Write($"Zona de captura de {cells.Count} casillas", Of(b).Paint(zone, cells, source)));
    }

    /// <summary>Sword and Shield: each change is a manual edit of the «Maps» data section, with its entry in the history.</summary>
    internal static Map3dsMover For(Services.Switch.SwordShieldProject project, Action changed)
    {
        string Write(string action, IReadOnlyList<pk3DS.Core.NX.SwordShieldDataEdit> edits)
        {
            project.ApplyData(project.PreviewData(pk3DS.Core.NX.SwordShieldDataSection.Maps, edits));
            changed();
            return action;
        }
        static pk3DS.Core.NX.SwordShieldMapBackend Of(IMapEditorBackend backend) => backend as pk3DS.Core.NX.SwordShieldMapBackend ?? throw new InvalidOperationException("El adaptador no admite escritura.");
        return new((b, zone, index, x, y) => Write($"Movido a ({x}, {y})", Of(b).Move(zone, index, x, y)), project.Maps,
            view: (b, zone, index, facing, sight) => Write("Dirección de un personaje", Of(b).Look(zone, index, facing, sight)));
    }

    internal static Map3dsMover? For(GameProjectSession session)
    {
        var config = session.GameConfiguration;
        if (config.Generation == 7)
        {
            var gen7 = new Map3dsGen7NpcMoveService(session);
            var gen7Catch = new Map3dsGen7CatchZoneService(session);
            var gen7Grass = new Map3dsGen7VisibleGrassService(session);
            var gen7Nurse = new Map3dsGen7NurseService(session);
            bool NurseRestorable(int area) { try { return gen7Nurse.CanRestore(area); } catch (Exception ex) when (ex is IOException or InvalidDataException) { return false; } }
            bool CatchRestorable(int area) { try { return gen7Catch.CanRestore(area); } catch (Exception ex) when (ex is IOException or InvalidDataException) { return false; } }
            return new Map3dsMover((backend, area, index, x, y) =>
            {
                if (backend is not pk3DS.Core.Maps.Gen7.Gen7MapBackend b7) throw new InvalidOperationException("El adaptador no admite escritura.");
                var proposal = gen7.Preview(b7, area, index, x, y);
                gen7.Apply(proposal);
                return proposal.Action;
            }, () => { gen7.Refresh(); return pk3DS.Core.Maps.Gen7.Gen7MapBackend.FromConfig(config); },
            area => NurseRestorable(area) || CatchRestorable(area) || (Try(() => gen7.CanRestore(area))),
            area =>
            {
                // The last change of the area decides which originals match: a nurse (events and characters), a catch zone
                // (events and tables) or an NPC move.
                if (NurseRestorable(area)) { var n = gen7Nurse.PreviewRestore(area); gen7Nurse.Apply(n); return n.Action; }
                if (CatchRestorable(area)) { var c = gen7Catch.PreviewRestore(area); gen7Catch.Apply(c); return c.Action; }
                var p = gen7.PreviewRestore(area); gen7.Apply(p); return p.Action;
            },
            (backend, area, index, facing, _) =>
            {
                if (backend is not pk3DS.Core.Maps.Gen7.Gen7MapBackend b7) throw new InvalidOperationException("El adaptador no admite escritura.");
                var proposal = gen7.PreviewView(b7, area, index, facing);
                gen7.Apply(proposal);
                return proposal.Action;
            }, addNurse: (backend, area, x, y, facing) =>
            {
                if (backend is not pk3DS.Core.Maps.Gen7.Gen7MapBackend b7) throw new InvalidOperationException("El adaptador no admite escritura.");
                var proposal = gen7Nurse.Preview(b7, area, x, y, facing);
                gen7Nurse.Apply(proposal);
                return proposal.Action;
            }, paintCatch: (backend, area, cells, source) =>
            {
                if (backend is not pk3DS.Core.Maps.Gen7.Gen7MapBackend b7) throw new InvalidOperationException("El adaptador no admite escritura.");
                var proposal = gen7Catch.Preview(b7, area, cells, source);
                gen7Catch.Apply(proposal);
                return proposal.Action;
            }, addGrass: (backend, area, centre, template) =>
            {
                if (backend is not pk3DS.Core.Maps.Gen7.Gen7MapBackend b7) throw new InvalidOperationException("El adaptador no admite escritura.");
                // The preview checks the block archive against what the editor read; the commit checks it did not change since.
                var proposal = gen7Grass.Preview(b7, area, centre, template);
                gen7Grass.Apply(proposal);
                return proposal.Action;
            }, canUndoGrass: area => Try(() => gen7Grass.LastUndoable(area) is not null), undoGrass: area => gen7Grass.Undo(area));
        }
        if (!config.XY && !config.ORAS) return null;
        var service = new Map3dsNpcMoveService(session);
        var catchZones = new Map3dsCatchZoneService(session);
        // The last previewed catch zone: only saving the same adapter, zone, cells and source applies it, as shown.
        // Without one, saving is refused: it never prepares (nor draws) a change that was not previewed.
        (Gen6MapBackend Backend, int Zone, (int X, int Y)[] Cells, int? Source, ThreeDS.Progressive.Models.EditorProposal Proposal)? frozen = null;
        static (int X, int Y)[] Key(IReadOnlyCollection<(int X, int Y)> cells) => cells.Distinct().OrderBy(c => c.Y).ThenBy(c => c.X).ToArray();
        return new Map3dsMover((backend, zone, npc, x, y) =>
        {
            if (backend is not Gen6MapBackend gen6) throw new InvalidOperationException("El adaptador no admite escritura.");
            var proposal = service.Preview(gen6, zone, npc, x, y);
            service.Apply(proposal);
            return proposal.Action;
        }, () => { service.Refresh(); return Gen6MoveReminderProfile.CreateBackend(config); }, view: (backend, zone, npc, facing, sight) =>
        {
            if (backend is not Gen6MapBackend gen6) throw new InvalidOperationException("El adaptador no admite escritura.");
            var proposal = service.PreviewView(gen6, zone, npc, facing, sight);
            service.Apply(proposal);
            return proposal.Action;
        }, addNurse: (backend, zone, x, y, facing) =>
        {
            if (backend is not Gen6MapBackend gen6) throw new InvalidOperationException("El adaptador no admite escritura.");
            var proposal = service.PreviewAddNurse(gen6, zone, x, y, facing);
            service.Apply(proposal);
            return proposal.Action;
        }, paintCatch: (backend, zone, cells, source) =>
        {
            if (backend is not Gen6MapBackend gen6) throw new InvalidOperationException("El adaptador no admite escritura.");
            var previewed = frozen;
            frozen = null;
            if (previewed is not { } f || !ReferenceEquals(f.Backend, gen6) || f.Zone != zone || f.Source != source || !f.Cells.SequenceEqual(Key(cells)))
                throw new InvalidOperationException("No hay una previsualización vigente de esta zona de captura: vuelve a previsualizar antes de guardar.");
            catchZones.Apply(f.Proposal);
            return f.Proposal.Action;
        }, previewCatch: (backend, zone, cells, source) =>
        {
            if (backend is not Gen6MapBackend gen6) throw new InvalidOperationException("El adaptador no admite escritura.");
            frozen = null;
            var proposal = catchZones.Preview(gen6, zone, cells, source);
            frozen = (gen6, zone, Key(cells), source, proposal);
            return string.Join(" ", proposal.Changes.Where(c => c.Key is "catch.grass" or "catch.grass-header").Select(c => $"{c.Field}: {c.After}."));
        }, addReminder: config.XY ? (backend, zone, x, y, facing) =>
        {
            if (backend is not Gen6MapBackend gen6) throw new InvalidOperationException("El adaptador no admite escritura.");
            var proposal = service.PreviewAddReminder(gen6, zone, x, y, facing);
            service.Apply(proposal);
            return proposal.Action;
        } : null);
    }
}
