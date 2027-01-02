#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using pk3DS.Core.NDS;

namespace pk3DS.Core.BDSP;

// The maps: people and objects (PlaceData), doors (MapWarp), triggers (StopData) and the ground, a cell per step. The outdoor zones share one map of
// 30 by 30 blocks and each block says which zone it is; an indoor zone has its own, sometimes shared with others.
public sealed partial class BdspData
{
    internal const string MapPlaces = "PlaceData_", MapWarps = "MapWarp_", MapStops = "StopData_", NurseLabel = "ev_dr_nurse";
    internal const int BlockSide = 32, MostSight = 15;
    private const int Wall = 128, FirstTurn = 14, LastTurn = 17;
    // Compass quarter (0 up, 1 right, 2 down, 3 left) ↔ the angle of the game, which is 0 towards the player, and its fixed looks.
    private static readonly int[] TurnAngles = [180, 270, 0, 90], TurnCodes = [14, 17, 15, 16];

    /// <summary>Something of the map: its table, its place in it and its row.</summary>
    internal sealed record MapRow(string Table, int Index, UnityValue Row)
    {
        internal string Local => $"{Table[(Table.IndexOf('_') + 1)..]}#{Index}";
        internal double X => Row["Position"]["x"].Float;
        internal double Y => Row["Position"][Row["Position"].Has("z") ? "z" : "y"].Float;
        internal bool Whole => X == Math.Floor(X) && Y == Math.Floor(Y) && X >= 0 && Y >= 0;
        internal bool Visible => Row["ObjectGraphicIndex"].Int >= 0;
        internal string Id => Row["ID"].Text;
        internal int Turn => Array.IndexOf(TurnAngles, ((Row["Rotation"].Int % 360) + 360) % 360);
        /// <summary>It stands looking to one side: the others walk or turn by themselves.</summary>
        internal bool Stands => Row["MoveCode"].Int is 0 or >= FirstTurn and <= LastTurn;
        internal bool Watches => Row["TrainerID"].Int > 0 && Row["EventType"].Int == 1;
    }

    /// <summary>The ground of a zone: which blocks of its map are its own.</summary>
    internal sealed record MapGround(int Zone, string Name, int Width, int Height, IReadOnlyList<string?> Blocks, IReadOnlyList<string?> Heights, bool Shared);

    private readonly Dictionary<int, MapGround?> _ground = [];
    private IReadOnlyDictionary<long, string>? _settings;
    private IReadOnlyDictionary<int, UnityValue>? _mapZones;
    private IReadOnlyDictionary<int, (bool Enters, bool Wild, bool Water)>? _codes;
    private ILookup<int, MapRow>? _places;

    private IReadOnlyDictionary<long, string> SettingNames => _settings ??= _t.AssetIds(S);
    internal IReadOnlyDictionary<int, UnityValue> MapZones => _mapZones ??= _t.Peek(S, "MapInfo")["ZoneData"].Items.GroupBy(z => z["ZoneID"].Int).ToDictionary(g => g.Key, g => g.First());
    private string? Setting(UnityValue pointer) => SettingNames.GetValueOrDefault(Convert.ToInt64(pointer["m_PathID"].Plain, CultureInfo.InvariantCulture));
    /// <summary>What a kind of ground does: whether it can be stepped on, has wild Pokémon and is water.</summary>
    internal IReadOnlyDictionary<int, (bool Enters, bool Wild, bool Water)> GroundCodes => _codes ??= _t.Peek(S, "MapAttributeTable")["Data"].Items
        .ToDictionary(r => r["Code"].Int, r => (r["Entry"].Int != 0, r["Encount"].Int != 0, r["Water"].Int != 0));
    internal string MapZoneName(int zone) => _lists.Zone(zone);
    internal string? TrainerTitle(int trainer) => (_trainerTitles ??= Read(NdsSection.Trainers).GroupBy(c => c.Entry).ToDictionary(g => g.Key, g => g.First().EntryName)).GetValueOrDefault(trainer);
    private Dictionary<int, string>? _trainerTitles;

    /// <summary>People and objects by zone, in the order of the tables.</summary>
    internal ILookup<int, MapRow> Places => _places ??= _t.Assets(M).Where(a => a.StartsWith(MapPlaces, StringComparison.Ordinal)).Distinct().Order(StringComparer.Ordinal)
        .SelectMany(a => _t.Peek(M, a)["Data"].Items.Select((r, i) => new MapRow(a, i, r))).ToLookup(r => r.Row["zoneID"].Int);
    /// <summary>The table of the people of a zone, which also gives its code: the doors and the triggers use the same.</summary>
    internal string? PlaceTable(int zone) => Places[zone].GroupBy(r => r.Table).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;
    internal IEnumerable<MapRow> Others(int zone, string kind)
    {
        if (PlaceTable(zone) is not { } place)
            return [];
        string table = kind + place[MapPlaces.Length..];
        var all = _t.PeekCopies(M, table) is [var only] ? only["Data"].Items.Select((r, i) => new MapRow(table, i, r)) : [];
        // A table with the people of several zones does not say whose the doors are: they share one map, so the ground does.
        return Places.Count(g => g.Any(r => r.Table == place)) == 1 ? all : Ground(zone) is { } ground ? all.Where(r => GroundAt(ground, (int)Math.Floor(r.X), (int)Math.Floor(r.Y)) is not null) : [];
    }

    internal MapGround? Ground(int zone)
    {
        lock (_read)
            return _ground.TryGetValue(zone, out var known) ? known : _ground[zone] = ReadGround(zone);
    }
    private MapGround? ReadGround(int zone)
    {
        if (!MapZones.TryGetValue(zone, out var z) || Setting(z["Attribute"]) is not { } name)
            return null;
        var matrix = _t.Peek(S, name);
        int width = matrix["Width"].Int;
        string?[] blocks = [.. matrix["AttributeBlocks"].Items.Select(Setting)];
        if (width <= 0 || blocks.Length % width != 0)
            return null;
        string?[] heights = Setting(z["AttributeEx"]) is { } ex && _t.Peek(S, ex)["AttributeBlocks"].Items.Select(Setting).ToArray() is var h && h.Length == blocks.Length ? h : new string?[blocks.Length];
        bool shared = false;
        if (Setting(z["ZoneGrid"]) is { } grid)
        {
            int[] owners = _t.Peek(S, grid)["ZoneIDs"].Numbers();
            if (owners.Length != blocks.Length || !owners.Contains(zone))
                return null;
            for (int i = 0; i < blocks.Length; i++)
                if (owners[i] != zone)
                    blocks[i] = null;
        }
        else
        {
            shared = MapZones.Values.Count(o => Setting(o["Attribute"]) == name) > 1;
        }
        return blocks.All(b => b is null) ? null : new(zone, name, width, blocks.Length / width, blocks, heights, shared);
    }

    internal static (int Block, int Cell)? At(MapGround ground, int x, int y) =>
        x < 0 || y < 0 || x >= ground.Width * BlockSide || y >= ground.Height * BlockSide ? null : ((y / BlockSide * ground.Width) + (x / BlockSide), (y % BlockSide * BlockSide) + (x % BlockSide));
    /// <summary>The number of a cell: its kind of ground times a thousand, and 128 more when there is something in the way. Null outside the zone.</summary>
    internal int? GroundAt(MapGround ground, int x, int y) => At(ground, x, y) is not { } at || ground.Blocks[at.Block] is not { } block ? null : Cells(block) is var c && at.Cell < c.Count ? c[at.Cell].Int : null;
    internal int? HeightAt(MapGround ground, int x, int y) => At(ground, x, y) is not { } at || ground.Heights[at.Block] is not { } block ? null : Cells(block) is var c && at.Cell < c.Count ? c[at.Cell].Int : null;
    internal UnityValue Cells(string block) => _t.Peek(S, block)["Attributes"];
    internal bool Blocks(int cell) => cell % 1000 >= Wall || !GroundCodes.GetValueOrDefault(cell / 1000, (false, false, false)).Item1;
    internal bool IsWild(int cell) => GroundCodes.GetValueOrDefault(cell / 1000).Wild && !Blocks(cell);

    private string WildTable => Project.Game.EncounterTable;
    internal bool HasWild(int zone) => _t.Peek(S, WildTable)["table"].Items.Any(r => r["zoneID"].Int == zone);
    internal IReadOnlyList<int> WildZones => [.. _t.Peek(S, WildTable)["table"].Items.Select(r => r["zoneID"].Int).Where(MapZones.ContainsKey).Distinct()];
    /// <summary>The kind of ground with wild Pokémon a zone uses most; without any, tall grass outside and cave floor inside.</summary>
    internal int WildCode(MapGround ground) => ground.Blocks.OfType<string>().SelectMany(b => Cells(b).Items).Select(c => c.Int).Where(c => IsWild(c) && !GroundCodes[c / 1000].Water)
        .GroupBy(c => c / 1000).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).FirstOrDefault()?.Key ?? (MapZones[ground.Zone]["IsField"].Int != 0 ? 2 : 8);

    /// <summary>The position and the look of who can be seen, by zone and place in its table.</summary>
    private IEnumerable<Location> MapCells(Func<string, string, UnityValue> table)
    {
        foreach (int zone in MapZones.Keys)
            foreach (var at in Places[zone].Where(r => r.Visible && r.Whole))
            {
                var row = table(M, at.Table)["Data"][at.Index];
                string name = $"{MapZoneName(zone)} · {at.Id}";
                NdsCell C(string field, string local, int value, int min, int max, NdsValueKind kind = NdsValueKind.Number) => new(zone, name, "Mapa", field, at.Local + "." + local, value, Math.Min(min, value), Math.Max(max, value), kind);
                yield return new(C("Casilla X", "X", (int)at.X, 0, 4095), v => row["Position"]["x"].Float = v);
                yield return new(C("Casilla Y", "Y", (int)at.Y, 0, 4095), v => row["Position"]["y"].Float = v);
                if (at.Stands && at.Turn >= 0)
                    yield return new(C("Mira hacia", "Turn", at.Turn, 0, 3, NdsValueKind.Option) with { Options = ["Arriba", "Derecha", "Abajo", "Izquierda"] }, v =>
                    {
                        row["Rotation"].Int = TurnAngles[v];
                        if (row["MoveCode"].Int is >= FirstTurn and <= LastTurn)
                            row["MoveCode"].Int = TurnCodes[v];
                    });
                if (at.Watches)
                    yield return At(C("Alcance de visión", "Sight", row["MoveParam0"].Int, 0, MostSight), row["MoveParam0"]);
            }
    }

    // Not values that are already there: the ground («T x.y»), a nurse («N x.y», where she looks) and the wild Pokémon of another zone («Wild»).
    private static bool IsMapChange(string key) => key.IndexOf(':') is var at and > 0 && at + 1 < key.Length && key.IndexOf('#') < 0;

    private (BdspData Next, IReadOnlyList<Gen5Change> Changes) WriteMaps(IReadOnlyDictionary<string, int> edits)
    {
        var values = edits.Where(e => !IsMapChange(e.Key)).ToDictionary(e => e.Key, e => e.Value);
        var changes = new List<Gen5Change>();
        var state = this;
        if (values.Count > 0)
        {
            (state, var moved) = WriteCells(NdsSection.Maps, values, false);
            changes.AddRange(moved);
        }
        var others = edits.Where(e => IsMapChange(e.Key)).OrderBy(e => e.Key, StringComparer.Ordinal).ToArray();
        if (others.Length == 0)
            return (state, changes);
        var from = state;
        return (state.With(t =>
        {
            foreach (var zone in others.GroupBy(e => int.Parse(e.Key[..e.Key.IndexOf(':')], CultureInfo.InvariantCulture)))
            {
                string name = from.MapZoneName(zone.Key);
                int painted = 0;
                foreach (var (key, value) in zone)
                {
                    string what = key[(key.IndexOf(':') + 1)..];
                    if (what == "Wild")
                    {
                        from.CopyWild(t, zone.Key, value);
                        changes.Add(new($"{name} · Mapa", "Pokémon salvajes copiados de la zona", 0, value));
                        continue;
                    }
                    string[] xy = what[1..].Split('.');
                    if (what[0] is not ('T' or 'N') || xy.Length != 2 || !int.TryParse(xy[0], NumberStyles.None, CultureInfo.InvariantCulture, out int x) || !int.TryParse(xy[1], NumberStyles.None, CultureInfo.InvariantCulture, out int y))
                        throw new ArgumentException("Valor desconocido en esta sección: " + key);
                    if (what[0] == 'N')
                    {
                        from.AddNurse(t, zone.Key, x, y, value);
                        changes.Add(new($"{name} · Mapa · casilla ({x}, {y})", "Enfermera añadida", 0, 1));
                        continue;
                    }
                    var ground = from.Ground(zone.Key) ?? throw new ArgumentException($"{name}: esta zona no tiene suelo que cambiar.");
                    if (from.GroundProblem(ground, x, y) is { } problem)
                        throw new ArgumentException($"{name} · casilla ({x}, {y}): {problem}");
                    if (value != 0 && !(from.GroundCodes.TryGetValue(value, out var code) && code is { Enters: true, Wild: true, Water: false }))
                        throw new ArgumentException($"{name}: el tipo de suelo {value} no da Pokémon salvajes al andar.");
                    var (block, cell) = At(ground, x, y)!.Value;
                    var at = t.Table(S, ground.Blocks[block]!)["Attributes"][cell];
                    if (at.Int / 1000 == value)
                        continue;
                    at.Int = value * 1000;
                    painted++;
                }
                if (painted > 0)
                    changes.Add(new($"{name} · Mapa", "Casillas con Pokémon salvajes cambiadas", 0, painted));
            }
        }), changes);
    }

    /// <summary>What this state has on its maps that is not a value of another one, as edits of the section: ground, nurses and copied wild Pokémon.</summary>
    public IReadOnlyDictionary<string, int> MapChangesSince(BdspData before)
    {
        var edits = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (int zone in MapZones.Keys.Where(before.MapZones.ContainsKey))
        {
            if (HasWild(zone) && !before.HasWild(zone))
            {
                // The table was copied from a zone, so another one has the same Pokémon; one of its own cannot be repeated.
                string Row(BdspData d, int z) => Print(d._t.Peek(S, d.WildTable)["table"].Items.First(r => r["zoneID"].Int == z));
                string mine = Row(this, zone);
                if (before.WildZones.Where(z => HasWild(z) && Row(this, z) == mine).Select(z => (int?)z).FirstOrDefault() is int source)
                    edits[zone + ":Wild"] = source;
            }
            foreach (var nurse in Places[zone].Where(r => r.Row["TalkLabel"].Text == NurseLabel && r.Whole && r.Turn >= 0))
                if (!before.Places[zone].Any(r => r.Row["TalkLabel"].Text == NurseLabel && r.X == nurse.X && r.Y == nurse.Y))
                    edits[$"{zone}:N{nurse.X:0}.{nurse.Y:0}"] = nurse.Turn;
            if (Ground(zone) is not { Shared: false } ground || before.Ground(zone) is not { } other || other.Blocks.Count != ground.Blocks.Count)
                continue;
            for (int b = 0; b < ground.Blocks.Count; b++)
            {
                if (ground.Blocks[b] is not { } block || other.Blocks[b] is not { } old || ReferenceEquals(Cells(block), before.Cells(old)))
                    continue;
                var (now, was) = (Cells(block).Items, before.Cells(old).Items);
                for (int i = 0; i < Math.Min(BlockSide * BlockSide, Math.Min(now.Count, was.Count)); i++)
                    if (now[i].Int != was[i].Int && was[i].Int == 0 && now[i].Int % 1000 == 0 && GroundCodes.GetValueOrDefault(now[i].Int / 1000) is { Enters: true, Wild: true, Water: false })
                        edits[$"{zone}:T{(b % ground.Width * BlockSide) + (i % BlockSide)}.{(b / ground.Width * BlockSide) + (i / BlockSide)}"] = now[i].Int / 1000;
            }
        }
        return edits;
    }
    private static string Print(UnityValue v) => v.IsList ? "[" + string.Join(",", v.Items.Select(Print)) + "]" : v.FieldNames.Any() ? "{" + string.Join(",", v.FieldNames.Where(n => n != "zoneID").Select(n => Print(v[n]))) + "}" : Convert.ToString(v.Plain, CultureInfo.InvariantCulture) ?? "";

    /// <summary>Only plain floor becomes ground with wild Pokémon, and it can go back.</summary>
    internal string? GroundProblem(MapGround ground, int x, int y)
    {
        if (ground.Shared)
            return "otras zonas usan este mismo suelo.";
        if (GroundAt(ground, x, y) is not { } now)
            return "está fuera de la zona.";
        return now == 0 || now % 1000 == 0 && now != 0 && Original.GroundAt(ground, x, y) == 0 ? null : "no es suelo llano libre.";
    }

    private void CopyWild(BdspTables t, int zone, int source)
    {
        var rows = t.Table(S, WildTable)["table"];
        if (!MapZones.ContainsKey(zone) || rows.Items.Any(r => r["zoneID"].Int == zone))
            throw new ArgumentException($"{MapZoneName(zone)}: ya tiene su propia tabla de encuentros.");
        var row = (rows.Items.FirstOrDefault(r => r["zoneID"].Int == source) ?? throw new ArgumentException($"{MapZoneName(source)}: no tiene Pokémon salvajes que copiar.")).Clone();
        row["zoneID"].Int = zone;
        rows.Items.Add(row);
    }

    // ---- the nurse -------------------------------------------------------------------------------------------------------------------
    private const string NurseModel = "PlaceData_C01PC0101", NurseId = "C01PC0101_PCWOMAN1";
    internal string? NurseProblem(int zone, int x, int y)
    {
        if (PlaceTable(zone) is null)
            return "la zona no tiene personajes y el juego no la buscaría.";
        if (!_t.Peek(M, NurseModel)["Data"].Items.Any(r => r["ID"].Text == NurseId))
            return "no se encontró la enfermera del juego.";
        return StandProblem(zone, x, y, null);
    }
    /// <summary>Why nobody can be put on a cell, or null. Who moves stays at the height it was.</summary>
    internal string? StandProblem(int zone, int x, int y, MapRow? who)
    {
        if (Ground(zone) is not { } ground)
            return "no se pudo leer el suelo de esta zona.";
        if (GroundAt(ground, x, y) is not { } cell)
            return "está fuera de la zona.";
        if (Blocks(cell))
            return "no se puede pisar.";
        if (GroundCodes[cell / 1000].Water)
            return "es agua.";
        if (who is not null && HeightAt(ground, (int)who.X, (int)who.Y) is { } was && HeightAt(ground, x, y) is { } then && was != then)
            return "está a otra altura.";
        if (Places[zone].Any(r => r.Visible && !(who is not null && r.Table == who.Table && r.Index == who.Index) && Math.Floor(r.X) == x && Math.Floor(r.Y) == y))
            return "ya hay alguien o algo ahí.";
        return Others(zone, MapWarps).Any(w => x >= Math.Floor(w.X) && x < w.X + Math.Max(1, w.Row["Size"]["x"].Float) && Math.Floor(w.Y) == y) ? "es una entrada o salida." : null;
    }

    private void AddNurse(BdspTables t, int zone, int x, int y, int turn)
    {
        if (turn is < 0 or > 3)
            throw new ArgumentException("La enfermera mira a uno de los cuatro lados.");
        if (NurseProblem(zone, x, y) is { } problem)
            throw new ArgumentException($"{MapZoneName(zone)} · casilla ({x}, {y}): {problem}");
        var row = _t.Peek(M, NurseModel)["Data"].Items.First(r => r["ID"].Text == NurseId).Clone();
        var rows = t.Table(M, PlaceTable(zone)!)["Data"];
        // Somebody else of the zone gives the height the game draws people at.
        var near = rows.Items.Where(r => r["zoneID"].Int == zone && r["ObjectGraphicIndex"].Int >= 0).OrderBy(r => Math.Abs(r["Position"]["x"].Float - x) + Math.Abs(r["Position"]["y"].Float - y)).FirstOrDefault();
        row["ID"].Text = $"DR_NURSE_{zone}_{x}_{y}";
        row["zoneID"].Int = zone;
        row["Position"]["x"].Float = x;
        row["Position"]["y"].Float = y;
        row["Rotation"].Int = TurnAngles[turn];
        row["HeightLayer"].Int = near?["HeightLayer"].Int ?? 0;
        row["HeightIgnore"].Int = near?["HeightIgnore"].Int ?? 0;
        row["TalkLabel"].Text = NurseLabel;
        // The one of the game talks over a counter.
        row["TalkToRange"].Float = 1.25f;
        rows.Items.Add(row);
        new BdspScript(t.Table(E, "common_scr")).AddNurse(NurseLabel);
    }
}
