#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using pk3DS.Core.Maps;

namespace pk3DS.Core.NX;

/// <summary>Names the map editor shows, from the texts of the game.</summary>
/// <param name="Trainer">Number of a trainer → its name.</param>
/// <param name="Item">Key of an item → its name, or null.</param>
public sealed record SwordShieldMapNames(Func<string, int, string> Zone, Func<int, string> Trainer, Func<ulong, string?> Item, Func<int, string> Species, Func<string, string> Area);

/// <summary>
/// The maps of one state of Sword or Shield for the shared map editor. One square is one metre. It only reads and checks; <see cref="Move"/> and
/// <see cref="Look"/> give the edits of the «Maps» data section, so the history and the profiles repeat them.
/// </summary>
public sealed class SwordShieldMapBackend : IMapEditorBackend, IMapResourceProvider, IMapEventProvider, IMapMutationValidator, IMapTrainerViews
{
    private const int Margin = 10;
    private const float Side = 100;
    private readonly Dictionary<int, SwordShieldMapZone> _zones;
    private readonly Dictionary<int, SwordShieldMapZone> _asInGame;
    private readonly Func<string, byte[]?> _ground;
    private readonly SwordShieldMapNames _names;
    private readonly IReadOnlyDictionary<ulong, int> _trainers;
    private readonly IReadOnlyDictionary<ulong, string> _scripts;
    private readonly Dictionary<string, SwordShieldGround?> _grounds = new(StringComparer.Ordinal);
    private readonly Dictionary<int, Sheet> _sheets = [];
    private readonly List<uint[]> _blocks = [];
    private readonly List<string> _materials = [];
    private readonly Dictionary<int, (MapEventView View, SwordShieldThing Thing)[]> _events = [];
    private sealed record Sheet(int Left, int Top, MapLayout Layout);

    /// <param name="original">The placement of the game: it says how much of the ground is drawn, so that moving somebody does not shift the map.</param>
    /// <param name="ground">Archive of the models of an area, or null when the extraction does not have it.</param>
    public SwordShieldMapBackend(string title, byte[] placement, byte[] original, byte[] trainers, byte[] scripts, Func<string, byte[]?> ground, SwordShieldMapNames names)
    {
        Title = title;
        _ground = ground;
        _names = names;
        _trainers = SwordShieldMaps.Trainers(trainers);
        _scripts = SwordShieldMaps.Scripts(scripts);
        _zones = SwordShieldMaps.Zones(placement).Where(z => z.Things.Count > 0).ToDictionary(z => z.Entry);
        _asInGame = ReferenceEquals(placement, original) ? _zones : SwordShieldMaps.Zones(original).ToDictionary(z => z.Entry);
        Zones = [.. _zones.Values.Select(z => new MapZoneEntry(z.Entry, $"{z.Entry / 100:000}.{z.Zone} · {names.Zone(z.Area, z.Zone)} ({z.Area})", 0, ""))];
    }

    public string Family => "swsh";
    public string Title { get; }
    public IReadOnlyList<MapZoneEntry> Zones { get; }
    public IMapResourceProvider Resources => this;
    public IMapEventProvider Events => this;
    public IMapMutationValidator Mutations => this;
    public MapCapabilities Capabilities { get; } = new(false, true, true,
        "Suelo, personajes, entrenadores, objetos, puertas y activadores de cada zona; una casilla es un metro. Puedes mover personajes, entrenadores y objetos, girar a los personajes y cambiar el alcance de visión de los entrenadores.");

    // ---- ground ----------------------------------------------------------------------------------------------------------------------
    private SwordShieldGround? Ground(string area)
    {
        if (_grounds.TryGetValue(area, out var known))
            return known;
        SwordShieldGround? made = null;
        try { made = _ground(area) is { } archive ? new(archive) : null; }
        catch (InvalidDataException) { }
        // The largest areas keep many surfaces: only the last ones stay in memory.
        if (_grounds.Count >= 4)
            _grounds.Remove(_grounds.Keys.First());
        return _grounds[area] = made is { Empty: false } ? made : null;
    }
    private static int Cell(float value) => (int)MathF.Floor(value / Side);
    private Sheet Of(int zone)
    {
        if (_sheets.TryGetValue(zone, out var known))
            return known;
        var z = _asInGame[zone];
        var ground = Ground(z.Area);
        // Something without ground and far from everything that has it waits there out of sight until its script needs it.
        var firm = ground is null ? [] : z.Things.Where(t => ground.Stand(t.X, t.Z, t.Y) is not null).ToArray();
        var seen = firm.Length == 0 ? [.. z.Things] : z.Things.Where(t => firm.Any(o => Math.Max(Math.Abs(o.X - t.X), Math.Abs(o.Z - t.Z)) <= 4000)).ToArray();
        int left = seen.Min(t => Cell(t.X)) - Margin, right = seen.Max(t => Cell(t.X)) + Margin, top = seen.Min(t => Cell(t.Z)) - Margin, bottom = seen.Max(t => Cell(t.Z)) + Margin;
        if (ground is not null && _zones.Values.Count(o => o.Area == z.Area) == 1)
            (left, top, right, bottom) = (Math.Min(left, Cell(ground.Box.Left)), Math.Min(top, Cell(ground.Box.Top)), Math.Max(right, Cell(ground.Box.Right)), Math.Max(bottom, Cell(ground.Box.Bottom)));
        // A room is drawn tightly; a route, in the blocks of the other games.
        int side = Math.Max(right - left, bottom - top) < 64 ? 8 : 32, columns = ((right - left) / side) + 1, rows = ((bottom - top) / side) + 1, width = columns * side, height = rows * side;
        if ((long)width * height > 6_000_000)
            throw new MapFormatException("La zona es demasiado grande para dibujarla.");
        uint[] cells = ground?.Draw(left, top, width, height, Side, _materials) ?? new uint[width * height];
        var blocks = new int[columns * rows];
        for (int b = 0; b < blocks.Length; b++)
        {
            var block = new uint[side * side];
            for (int y = 0; y < side; y++)
                Array.Copy(cells, ((((b / columns) * side) + y) * width) + (b % columns * side), block, y * side, side);
            blocks[b] = _blocks.Count;
            _blocks.Add(block);
        }
        return _sheets[zone] = new(left, top, new(columns, rows, side, blocks));
    }
    public MapLayout Layout(int zone) => Of(zone).Layout;
    public MapCellGrid? Cells(int block) => block < 0 || block >= _blocks.Count ? null : (int)Math.Sqrt(_blocks[block].Length) is var side ? new(side, side, _blocks[block]) : null;
    public MapBlockImage? Graphic(int zone, int block, int size) => null;
    public string Legend => "Vista del suelo desde arriba: azul, agua; verde, hierba; marrón, tierra; claro, suelo de piedra o interior; oscuro, paredes; negro, sin suelo. No se dibujan los modelos ni las alturas.";
    public uint? CellColor(uint value)
    {
        int id = (int)(value & 0xFFFF) - 1;
        if (id < 0 || id >= _materials.Count)
            return 0xFF10151C;
        string m = _materials[id];
        uint color = SwordShieldGround.Water(m) ? 0xFF2E6296 : m switch
        {
            "col_asase" or "col_mizutamari" or "col_omiki" => 0xFF4A7FA8,
            "col_kusa" => 0xFF2F6E3C,
            "col_shiba" or "col_jinkoushiba" or "col_tsuchishiba" => 0xFF4E8A4C,
            "col_karekusa" or "col_fuyodo" => 0xFF7A7A44,
            "col_tsuchi" or "col_karuiki" => 0xFF7E6A50,
            "col_iwaba" => 0xFF6A6560,
            "col_sado" or "col_sunahama" => 0xFFB49E70,
            "col_yuki" or "col_yukikusa" or "col_yukishiba" or "col_kori" => 0xFFB8C6D2,
            _ => 0xFF8A8578,
        };
        return (value & SwordShieldGround.WallBit) == 0 ? color : 0xFF000000 | ((color >> 2) & 0x3F3F3F);
    }

    // ---- events ----------------------------------------------------------------------------------------------------------------------
    private (MapEventView View, SwordShieldThing Thing)[] On(int zone)
    {
        if (_events.TryGetValue(zone, out var known))
            return known;
        var sheet = Of(zone);
        var list = new List<(MapEventView, SwordShieldThing)>();
        foreach (var t in _zones[zone].Things)
            list.Add((View(zone, t, list.Count, sheet), t));
        return _events[zone] = [.. list];
    }
    private string? Script(SwordShieldThing t) => t.Script != 0 && _scripts.TryGetValue(t.Script, out var name) ? name : null;
    private SwordShieldThing? Base(int zone, ulong name) => _zones[zone].Things.FirstOrDefault(t => t.Name == name && t.Kind != SwordShieldPlaced.Later);
    private string Named(int zone, SwordShieldThing t) => View(zone, t, 0, Of(zone)).Label;
    private MapEventView View(int zone, SwordShieldThing t, int index, Sheet sheet)
    {
        double x = (t.X / Side) - sheet.Left, y = (t.Z / Side) - sheet.Top;
        // Moved things stand in the middle of their square.
        (x, y) = (Math.Floor(x), Math.Floor(y));
        string label = t.Kind switch
        {
            SwordShieldPlaced.Trainer => _trainers.TryGetValue(t.Named, out int id) ? $"Entrenador {id} · {_names.Trainer(id)}" : "Entrenador",
            SwordShieldPlaced.Item => "Objeto del suelo · " + (_names.Item(t.Named) ?? (t.Index + 1).ToString(CultureInfo.InvariantCulture)),
            SwordShieldPlaced.Later => "Otra posición de «" + (Base(zone, t.Named) is { } who ? Named(zone, who) : "un personaje de otra zona") + "»",
            SwordShieldPlaced.Den => "Nido Dinamax",
            SwordShieldPlaced.Tree => "Árbol de bayas",
            SwordShieldPlaced.HiddenItem => "Objeto oculto · " + (_names.Item(t.Named) ?? (t.Index + 1).ToString(CultureInfo.InvariantCulture)),
            SwordShieldPlaced.Pokemon => "Pokémon · " + (t.Species is > 0 and <= 898 ? _names.Species(t.Species) : "sin especie"),
            SwordShieldPlaced.Warp => "Puerta · " + (t.Target.Length > 0 ? _names.Area(t.Target) : "destino en su guion"),
            SwordShieldPlaced.Trigger => "Activador · " + (Script(t) ?? (t.Index + 1).ToString(CultureInfo.InvariantCulture)),
            SwordShieldPlaced.Walker => "Personaje o Pokémon que pasea " + (t.Index + 1).ToString(CultureInfo.InvariantCulture),
            _ => (t.Look is 0 or 0x0AC6B1274261EA10 ? "Personaje " : "Objeto con guion ") + (t.Index + 1).ToString(CultureInfo.InvariantCulture) + (Script(t) is { } script ? " · " + script : ""),
        };
        var p = new List<MapEventProperty>
        {
            new("Casilla", $"{x:0}, {y:0}", t.Moves, t.Moves ? null : t.Path > 0 ? "Recorre un camino: no se mueve desde aquí." : "Se muestra, pero no se mueve desde aquí."),
            new("Posición del juego", string.Create(CultureInfo.InvariantCulture, $"{t.X:0.#}, {t.Z:0.#} · altura {t.Y:0.#}")),
        };
        if (t.Kind == SwordShieldPlaced.Later)
            p.Add(new("Cuándo", "Está aquí en otro momento de la historia."));
        else if (t.Name != 0 && _zones[zone].Things.Count(o => o.Kind == SwordShieldPlaced.Later && o.Named == t.Name) is > 0 and var more)
            p.Add(new("Otras posiciones", $"{more}: según la historia está en otro sitio. Muévelas aparte si quieres que también cambien."));
        if (Script(t) is { } runs)
            p.Add(new("Guion", runs));
        if (t.Target.Length > 0)
            p.Add(new("Lleva a", t.Target));
        if (t.Model != 0)
            p.Add(new("Modelo", t.Model.ToString("X16", CultureInfo.InvariantCulture)));
        var kind = t.Kind switch { SwordShieldPlaced.Warp => MapEventKind.Warp, SwordShieldPlaced.Trigger => MapEventKind.Trigger, _ => t.Moves || t.Path > 0 ? MapEventKind.Npc : MapEventKind.Prop };
        bool inside = x >= 0 && y >= 0 && x < sheet.Layout.Width * sheet.Layout.BlockCells && y < sheet.Layout.Height * sheet.Layout.BlockCells;
        return new(kind, index, x, y, 1, 1, null, label, p, inside ? null : "Está lejos del mapa: espera ahí hasta que su guion lo coloca.");
    }
    public IReadOnlyList<MapEventView> ZoneEvents(int zone) => [.. On(zone).Select(e => e.View)];
    private SwordShieldThing? Thing(int zone, MapEventKind kind, int index) => kind == MapEventKind.Npc && index >= 0 && index < On(zone).Length && On(zone)[index] is { View.Kind: MapEventKind.Npc } e ? e.Thing : null;

    public MapMutationCheck Validate(int zone, MapMutation mutation) => new(false, "Este juego se edita desde las opciones del panel.");
    public MapMutationCheck ValidateMove(int zone, MapEventKind kind, int index, int x, int y) => Place(zone, kind, index, x, y).Check;
    private (MapMutationCheck Check, float Height) Place(int zone, MapEventKind kind, int index, int x, int y)
    {
        static (MapMutationCheck, float) No(string why) => (new(false, why), 0);
        if (Thing(zone, kind, index) is not { Moves: true } who)
            return No("Este evento no se puede mover.");
        var sheet = Of(zone);
        if (x < 0 || y < 0 || x >= sheet.Layout.Width * sheet.Layout.BlockCells || y >= sheet.Layout.Height * sheet.Layout.BlockCells)
            return No("La casilla está fuera de la zona.");
        var now = On(zone)[index].View;
        if (now.X == x && now.Y == y)
            return No("Ya está en esa casilla.");
        if (Ground(_zones[zone].Area) is not { } ground)
            return No("La extracción no tiene el suelo de esta zona, así que no se puede comprobar la casilla.");
        float gx = (x + sheet.Left + 0.5f) * Side, gz = (y + sheet.Top + 0.5f) * Side;
        if (ground.Stand(gx, gz, who.Y) is not { } floor)
            return No($"Casilla ({x}, {y}): no hay suelo.");
        if (SwordShieldGround.Water(floor.Material))
            return No($"Casilla ({x}, {y}): es agua.");
        if (ground.Walled(gx, gz, Side / 2, floor.Height))
            return No($"Casilla ({x}, {y}): la cruza una pared.");
        foreach (var (view, thing) in On(zone))
            if (thing != who && thing.Kind is SwordShieldPlaced.Warp && Math.Abs(view.X - x) <= 1 && Math.Abs(view.Y - y) <= 1)
                return No($"Casilla ({x}, {y}): taparía una puerta.");
            else if (thing != who && view.X == x && view.Y == y && thing.Kind is SwordShieldPlaced.Trainer or SwordShieldPlaced.Item)
                return No($"Casilla ({x}, {y}): ya está ocupada por «{view.Label}».");
        return (new(true, $"Se moverá de ({now.X:0}, {now.Y:0}) a ({x}, {y}), a la altura de su suelo."), floor.Height);
    }
    private static string Key(int zone, SwordShieldThing t, string field) => $"{SwordShieldGameplay.PlacementPath}|{zone}|{t.Slot}|{field}";
    /// <summary>The edits that move something to a square; items keep their distance to the ground.</summary>
    public IReadOnlyList<SwordShieldDataEdit> Move(int zone, int index, int x, int y)
    {
        var (check, height) = Place(zone, MapEventKind.Npc, index, x, y);
        if (!check.Allowed)
            throw new InvalidOperationException(check.Reason);
        var who = Thing(zone, MapEventKind.Npc, index)!;
        var sheet = Of(zone);
        float over = Ground(_zones[zone].Area)!.Stand(who.X, who.Z, who.Y) is { } floor && Math.Abs(who.Y - floor.Height) < 200 ? who.Y - floor.Height : 0;
        return [new(Key(zone, who, "X"), SwordShieldMaps.Whole((x + sheet.Left + 0.5f) * Side)), new(Key(zone, who, "Altura"), SwordShieldMaps.Whole(height + over)),
            new(Key(zone, who, "Z"), SwordShieldMaps.Whole((y + sheet.Top + 0.5f) * Side))];
    }

    // ---- looks -----------------------------------------------------------------------------------------------------------------------
    private static double Compass(float turn) => (((180 - turn) % 360) + 360) % 360;
    public MapTrainerView? View(int zone, MapEventKind kind, int index)
    {
        if (Thing(zone, kind, index) is not { } who || who.Kind is not (SwordShieldPlaced.Trainer or SwordShieldPlaced.Person or SwordShieldPlaced.Later))
            return null;
        return new(Compass(who.Turn), who.Sight is int s ? (int)Math.Round(s / Side) : null, who.Turns, who.Turns && who.Sight is not null, true, SwordShieldMaps.MostSight / (int)Side,
            who.Turns ? "La dirección es la que tiene al entrar en la zona. El alcance se guarda en metros." : "Este personaje recorre un camino: el juego decide hacia dónde mira.");
    }
    public MapMutationCheck ValidateView(int zone, MapEventKind kind, int index, double facing, int? sight)
    {
        if (View(zone, kind, index) is not { FacingWritable: true } now)
            return new(false, "La dirección de este personaje no se puede cambiar.");
        if (!double.IsFinite(facing) || facing is < 0 or >= 360)
            return new(false, "La dirección va de 0 a 359 grados.");
        if (sight is not null && (now.Sight is null || sight < 0 || sight > now.MaxSight))
            return new(false, now.Sight is null ? "Este personaje no vigila." : $"El alcance va de 0 a {now.MaxSight} casillas.");
        return Math.Abs(facing - now.Facing) < 0.5 && (sight ?? now.Sight) == now.Sight ? new(false, "No cambia nada.") : new(true, sight is null ? "Se cambiará la dirección." : $"Se cambiará la dirección y verá a {sight} casillas.");
    }
    public IReadOnlyList<(int X, int Y)> SightCells(int zone, MapEventKind kind, int index, double facing, int sight)
    {
        if (Thing(zone, kind, index) is not { } who)
            return [];
        var at = On(zone)[index].View;
        double r = facing * Math.PI / 180;
        return [.. Enumerable.Range(1, Math.Clamp(sight, 0, SwordShieldMaps.MostSight / (int)Side)).Select(i => ((int)Math.Round(at.X + (Math.Sin(r) * i)), (int)Math.Round(at.Y - (Math.Cos(r) * i)))).Distinct()];
    }
    public IReadOnlyList<SwordShieldDataEdit> Look(int zone, int index, double facing, int? sight)
    {
        var check = ValidateView(zone, MapEventKind.Npc, index, facing, sight);
        if (!check.Allowed)
            throw new InvalidOperationException(check.Reason);
        var who = Thing(zone, MapEventKind.Npc, index)!;
        var edits = new List<SwordShieldDataEdit>();
        if (Math.Abs(facing - Compass(who.Turn)) >= 0.5)
        {
            int turn = (int)Math.Round(180 - facing);
            edits.Add(new(Key(zone, who, "Giro"), turn <= -180 ? turn + 360 : turn));
        }
        if (sight is int s && s != (int)Math.Round(who.Sight!.Value / Side))
            edits.Add(new(Key(zone, who, "Alcance"), s * (int)Side));
        return edits;
    }
}
