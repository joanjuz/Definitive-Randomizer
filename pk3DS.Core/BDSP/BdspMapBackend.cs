#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using pk3DS.Core.Maps;

namespace pk3DS.Core.BDSP;

/// <summary>
/// The maps of one state of Brilliant Diamond or Shining Pearl for the shared map editor. It only reads and checks; <see cref="Move"/>, <see cref="Look"/>,
/// <see cref="Nurse"/> and <see cref="Paint"/> give the edits of the «Mapas» section that make a change, so the history and the profiles repeat it.
/// </summary>
public sealed class BdspMapBackend : IMapEditorBackend, IMapResourceProvider, IMapEventProvider, IMapMutationValidator, IMapTrainerViews, IMapCatchZones, IMapNurseCreation
{
    private readonly BdspData _data;
    private readonly List<string> _blocks = [];
    private readonly Dictionary<string, int> _ids = new(StringComparer.Ordinal);
    private readonly Dictionary<int, (MapEventView View, BdspData.MapRow Row)[]> _events = [];
    private IReadOnlyList<MapZoneEntry>? _sources;

    public BdspMapBackend(BdspData data)
    {
        _data = data;
        Zones = [.. data.MapZones.Keys.Where(z => data.Ground(z) is not null).Select(z => new MapZoneEntry(z, $"{z:000} · {data.MapZoneName(z)}{Code(z)}", 0, "")).OrderBy(z => z.Id)];
    }

    private string Code(int zone) => _data.PlaceTable(zone) is { } table ? $" ({table[BdspData.MapPlaces.Length..]})" : "";
    public string Family => "bdsp";
    public string Title => _data.Project.Game.Name;
    public IReadOnlyList<MapZoneEntry> Zones { get; }
    public IMapResourceProvider Resources => this;
    public IMapEventProvider Events => this;
    public IMapMutationValidator Mutations => this;
    public MapCapabilities Capabilities { get; } = new(false, true, true,
        "Suelo, personajes, objetos, entradas y activadores de cada zona. Puedes mover personajes y objetos, cambiar hacia dónde miran y su alcance de visión, crear zonas de captura y añadir enfermeras.");

    // ---- ground ----------------------------------------------------------------------------------------------------------------------
    private BdspData.MapGround Ground(int zone) => _data.Ground(zone) ?? throw new MapFormatException("La zona no tiene suelo.");
    public MapLayout Layout(int zone)
    {
        var ground = Ground(zone);
        return new(ground.Width, ground.Height, BdspData.BlockSide, [.. ground.Blocks.Select(Id)]);
    }
    private int Id(string? block)
    {
        if (block is null)
            return -1;
        if (_ids.TryGetValue(block, out int id))
            return id;
        _blocks.Add(block);
        return _ids[block] = _blocks.Count - 1;
    }
    public MapCellGrid? Cells(int block) => block < 0 || block >= _blocks.Count ? null :
        new(BdspData.BlockSide, BdspData.BlockSide, [.. _data.Cells(_blocks[block]).Items.Take(BdspData.BlockSide * BdspData.BlockSide).Select(c => (uint)c.Int)]);
    public MapBlockImage? Graphic(int zone, int block, int size) => null;
    public string Legend => "Vista del suelo: gris oscuro, no se puede pisar; azul, agua; verde, hierba o suelo con Pokémon salvajes; claro, suelo libre. No se dibujan los modelos ni las alturas.";
    public uint? CellColor(uint value)
    {
        int cell = (int)value, code = cell / 1000;
        var kind = _data.GroundCodes.GetValueOrDefault(code);
        uint shade = (uint)(code * 37 % 5 * 5);
        uint Mix(uint r, uint g, uint b) => 0xFF000000u | (r + shade << 16) | (g + shade << 8) | b + shade;
        return _data.Blocks(cell) ? kind.Water ? Mix(0x16, 0x2C, 0x44) : 0xFF151B24u : kind.Water ? Mix(0x2E, 0x62, 0x96) : kind.Wild ? Mix(0x3A, 0x7A, 0x46) : code == 0 ? 0xFF6E7466u : Mix(0x7C, 0x74, 0x5E);
    }

    // ---- events ----------------------------------------------------------------------------------------------------------------------
    private (MapEventView View, BdspData.MapRow Row)[] Of(int zone)
    {
        if (_events.TryGetValue(zone, out var known))
            return known;
        var list = new List<(MapEventView, BdspData.MapRow)>();
        var ground = Ground(zone);
        foreach (var row in _data.Places[zone])
            list.Add((View(row, row.Visible ? MapEventKind.Npc : MapEventKind.Prop, list.Count, ground), row));
        foreach (var (kind, prefix) in new[] { (MapEventKind.Warp, BdspData.MapWarps), (MapEventKind.Trigger, BdspData.MapStops) })
            foreach (var row in _data.Others(zone, prefix))
                list.Add((View(row, kind, list.Count, ground), row));
        return _events[zone] = [.. list];
    }

    private MapEventView View(BdspData.MapRow at, MapEventKind kind, int index, BdspData.MapGround ground)
    {
        var row = at.Row;
        double w = Math.Max(1, row["Size"]["x"].Float), h = Math.Max(1, row["Size"]["y"].Float);
        var p = new List<MapEventProperty> { new("Casilla", $"{at.X:0.##}, {at.Y:0.##}", kind == MapEventKind.Npc && at.Whole, at.Whole ? null : "No está en el centro de una casilla: no se mueve desde aquí.") };
        string label;
        switch (kind)
        {
            case MapEventKind.Warp:
                int to = row["WarpZone"].Int;
                label = "Entrada · " + (_data.MapZones.ContainsKey(to) ? _data.MapZoneName(to) : "sin destino");
                p.Add(new("Lleva a", $"Zona {to} · entrada {row["WarpIndex"].Int}"));
                break;
            case MapEventKind.Trigger:
                label = "Activador · " + at.Id;
                p.Add(new("Guion", row["ContactLabel"].Text));
                break;
            default:
                int trainer = row["TrainerID"].Int;
                label = trainer > 0 && _data.TrainerTitle(trainer) is { } name ? $"Entrenador {trainer} · {name}" : at.Id.StartsWith("DR_NURSE_", StringComparison.Ordinal) ? "Enfermera añadida" : at.Id;
                p.Add(new("Identificador", at.Id));
                if (row["TalkLabel"].Text is { Length: > 0 } talk)
                    p.Add(new("Guion", talk));
                if (at.Visible)
                    p.Add(new("Modelo", row["ObjectGraphicIndex"].Int.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                break;
        }
        bool inside = _data.GroundAt(ground, (int)Math.Floor(at.X), (int)Math.Floor(at.Y)) is not null;
        return new(kind, index, at.X, at.Y, w, h, null, label, p, inside ? null : "Su posición está fuera del suelo de la zona.");
    }
    public IReadOnlyList<MapEventView> ZoneEvents(int zone) => [.. Of(zone).Select(e => e.View)];
    private BdspData.MapRow? Npc(int zone, int index) => index >= 0 && index < Of(zone).Length && Of(zone)[index] is { View.Kind: MapEventKind.Npc } e ? e.Row : null;

    public MapMutationCheck Validate(int zone, MapMutation mutation) => new(false, "Este juego se edita desde las opciones del panel.");
    public MapMutationCheck ValidateMove(int zone, MapEventKind kind, int index, int x, int y)
    {
        if (kind != MapEventKind.Npc || Npc(zone, index) is not { Whole: true } who)
            return new(false, "Este evento no se puede mover.");
        if (who.X == x && who.Y == y)
            return new(false, "Ya está en esa casilla.");
        return _data.StandProblem(zone, x, y, who) is { } problem ? new(false, $"Casilla ({x}, {y}): {problem}") : new(true, $"Se moverá de ({who.X:0}, {who.Y:0}) a ({x}, {y}).");
    }
    public IReadOnlyDictionary<string, int> Move(int zone, int index, int x, int y) => Allowed(ValidateMove(zone, MapEventKind.Npc, index, x, y), () => Key(zone, index) is var k
        ? new() { [k + "X"] = x, [k + "Y"] = y } : []);
    private string Key(int zone, int index) => $"{zone}:{Npc(zone, index)!.Local}.";
    private static Dictionary<string, int> Allowed(MapMutationCheck check, Func<Dictionary<string, int>> edits) => check.Allowed ? edits() : throw new InvalidOperationException(check.Reason);

    // ---- looks -----------------------------------------------------------------------------------------------------------------------
    public MapTrainerView? View(int zone, MapEventKind kind, int index)
    {
        if (kind != MapEventKind.Npc || Npc(zone, index) is not { } who)
            return null;
        bool turns = who.Stands && who.Turn >= 0 && who.Whole;
        return new(who.Turn < 0 ? double.NaN : who.Turn * 90, who.Watches ? who.Row["MoveParam0"].Int : null, turns, turns && who.Watches, false, BdspData.MostSight,
            turns ? "La dirección es la que tiene al entrar en la zona." : "Este personaje camina o gira solo: el juego decide hacia dónde mira.");
    }
    public MapMutationCheck ValidateView(int zone, MapEventKind kind, int index, double facing, int? sight)
    {
        if (View(zone, kind, index) is not { FacingWritable: true } now)
            return new(false, "La dirección de este personaje no se puede cambiar.");
        if (facing is not (0 or 90 or 180 or 270))
            return new(false, "Solo mira a los cuatro lados.");
        if (sight is not null && (now.Sight is null || sight is < 0 or > BdspData.MostSight))
            return new(false, now.Sight is null ? "Este personaje no vigila." : $"El alcance va de 0 a {BdspData.MostSight} casillas.");
        return facing == now.Facing && (sight ?? now.Sight) == now.Sight ? new(false, "No cambia nada.") : new(true, sight is null ? "Se cambiará la dirección." : $"Se cambiará la dirección y verá a {sight} casillas.");
    }
    public IReadOnlyList<(int X, int Y)> SightCells(int zone, MapEventKind kind, int index, double facing, int sight)
    {
        if (Npc(zone, index) is not { } who || Ground(zone) is not { } ground || facing is not (0 or 90 or 180 or 270))
            return [];
        var (dx, dy) = facing switch { 0 => (0, -1), 90 => (1, 0), 180 => (0, 1), _ => (-1, 0) };
        return [.. Enumerable.Range(1, Math.Clamp(sight, 0, BdspData.MostSight)).Select(i => ((int)who.X + (dx * i), (int)who.Y + (dy * i))).TakeWhile(c => _data.GroundAt(ground, c.Item1, c.Item2) is { } cell && !_data.Blocks(cell))];
    }
    public IReadOnlyDictionary<string, int> Look(int zone, int index, double facing, int? sight) => Allowed(ValidateView(zone, MapEventKind.Npc, index, facing, sight), () =>
    {
        var edits = new Dictionary<string, int> { [Key(zone, index) + "Turn"] = (int)facing / 90 };
        if (sight is int s)
            edits[Key(zone, index) + "Sight"] = s;
        return edits;
    });

    // ---- wild Pokémon ----------------------------------------------------------------------------------------------------------------
    public bool HasEncounterTable(int zone) => _data.HasWild(zone);
    public bool RequiresTableSource(int zone) => !HasEncounterTable(zone);
    public IReadOnlyList<MapZoneEntry> EncounterSources => _sources ??= [.. _data.WildZones.Select(z => new MapZoneEntry(z, $"{z:000} · {_data.MapZoneName(z)}{Code(z)}", 0, "")).OrderBy(z => z.Name, StringComparer.CurrentCulture)];
    private IReadOnlyList<(int X, int Y)> Where(int zone, Func<BdspData.MapGround, int, int, int, bool> wanted)
    {
        var ground = Ground(zone);
        var found = new List<(int, int)>();
        for (int b = 0; b < ground.Blocks.Count; b++)
            if (ground.Blocks[b] is { } block)
            {
                var cells = _data.Cells(block).Items;
                int left = b % ground.Width * BdspData.BlockSide, top = b / ground.Width * BdspData.BlockSide;
                for (int i = 0; i < Math.Min(cells.Count, BdspData.BlockSide * BdspData.BlockSide); i++)
                    if (wanted(ground, cells[i].Int, left + (i % BdspData.BlockSide), top + (i / BdspData.BlockSide)))
                        found.Add((left + (i % BdspData.BlockSide), top + (i / BdspData.BlockSide)));
            }
        return found;
    }
    public IReadOnlyList<(int X, int Y)> EncounterCells(int zone) => HasEncounterTable(zone) ? Where(zone, (_, c, _, _) => _data.IsWild(c)) : [];
    public IReadOnlyList<(int X, int Y)> PaintableCells(int zone) => Ground(zone).Shared ? [] : Where(zone, (_, c, _, _) => c == 0);
    public string CatchNote => "Cambia el tipo de suelo de las casillas: el juego dibuja en ellas el efecto de caminar, pero no aparece hierba nueva. Los Pokémon de la zona se eligen en «Encuentros».";
    public MapMutationCheck ValidateCatchCells(int zone, IReadOnlyCollection<(int X, int Y)> cells, int? sourceZone)
    {
        if (cells.Count == 0)
            return new(false, "Marca al menos una casilla.");
        var ground = Ground(zone);
        foreach (var (x, y) in cells)
            if ((_data.GroundAt(ground, x, y) == 0 ? null : "no es suelo llano libre.") is { } problem || (problem = _data.GroundProblem(ground, x, y)) is not null)
                return new(false, $"Casilla ({x}, {y}): {problem}");
        if (RequiresTableSource(zone) && (sourceZone is not int source || !_data.HasWild(source)))
            return new(false, "Elige la zona de la que se copian los Pokémon salvajes.");
        return new(true, $"{cells.Count} casillas darán Pokémon salvajes.");
    }
    public IReadOnlyDictionary<string, int> Paint(int zone, IReadOnlyCollection<(int X, int Y)> cells, int? sourceZone) => Allowed(ValidateCatchCells(zone, cells, sourceZone), () =>
    {
        int code = _data.WildCode(Ground(zone));
        var edits = cells.ToDictionary(c => $"{zone}:T{c.X}.{c.Y}", _ => code);
        if (RequiresTableSource(zone))
            edits[zone + ":Wild"] = sourceZone!.Value;
        return edits;
    });

    // ---- the nurse -------------------------------------------------------------------------------------------------------------------
    public string NurseSummary => "Copia la enfermera del Centro Pokémon de Ciudad Jubileo. Pregunta, cura al equipo y se despide con los mensajes del juego, sin la máquina del mostrador.";
    public MapMutationCheck ValidateAddNurse(int zone, int x, int y, double facing) =>
        facing is not (0 or 90 or 180 or 270) ? new(false, "Solo mira a los cuatro lados.") :
        _data.NurseProblem(zone, x, y) is { } problem ? new(false, $"Casilla ({x}, {y}): {problem}") : new(true, $"La enfermera estará en ({x}, {y}).");
    public IReadOnlyDictionary<string, int> Nurse(int zone, int x, int y, double facing) => Allowed(ValidateAddNurse(zone, x, y, facing), () => new() { [$"{zone}:N{x}.{y}"] = (int)facing / 90 });
}
