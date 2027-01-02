#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NX;

/// <summary>What is placed in the zones of Sword and Shield (kinds: the field of the zone that lists it).</summary>
public enum SwordShieldPlaced { Walker = 1, Pokemon = 2, Warp = 3, Item = 6, Trigger = 7, Trainer = 8, Later = 13, Person = 16, HiddenItem = 19, Den = 21, Tree = 22 }

/// <summary>One placed thing. Coordinates are those of the game: 100 units are one metre, X to the right, Z down and Y the height.</summary>
/// <param name="Turn">Degrees; 0 looks down on the map (+Z) and 90 to the right (+X).</param>
/// <param name="Path">Points of the way it walks; its place cannot be changed apart from them.</param>
/// <param name="Named">A trainer, a message, an item or, for <see cref="SwordShieldPlaced.Later"/>, the person that stands there at some point of the story.</param>
public sealed record SwordShieldThing(SwordShieldPlaced Kind, int Index, float X, float Y, float Z, float Turn, float TurnX, float TurnZ, int? Sight, int Path,
    ulong Name, ulong Script, ulong Model, ulong Look, ulong Named, string Target, int Species)
{
    public bool Moves => Kind is SwordShieldPlaced.Trainer or SwordShieldPlaced.Person or SwordShieldPlaced.Item or SwordShieldPlaced.Later && Path == 0;
    public bool Turns => Kind is SwordShieldPlaced.Trainer or SwordShieldPlaced.Person or SwordShieldPlaced.Later && Path == 0 && TurnX == 0 && TurnZ == 0;
    public int Slot => ((int)Kind * 1000) + Index;
}
public sealed record SwordShieldMapZone(int Entry, string Area, int Zone, IReadOnlyList<SwordShieldThing> Things);

/// <summary>
/// Reads and edits the places of people and items in <c>placement.gfpak</c>. A coordinate equal to zero is not written in the file, so giving it another value
/// needs a new table at the end of the area; every other byte of the area stays as it was.
/// </summary>
public static class SwordShieldMaps
{
    public const int Limit = 1_000_000, MostSight = 3000;
    private const ulong NoName = 0xCBF29CE484222645;
    private static readonly string[] Fields = ["X", "Altura", "Z", "", "Giro"];

    private sealed record Place(int Holder, int Field, int Table, int SightAt);

    private static IEnumerable<(SwordShieldThing Thing, Place Place)> Things(SwitchFlatBuffer fb, int zone)
    {
        foreach (var kind in Enum.GetValues<SwordShieldPlaced>())
        {
            int index = -1;
            foreach (int item in fb.Tables(zone, (int)kind))
            {
                index++;
                int holder = item;
                foreach (int step in kind switch { SwordShieldPlaced.Pokemon => new[] { 1, 0 }, SwordShieldPlaced.Trainer or SwordShieldPlaced.Person or SwordShieldPlaced.Den or SwordShieldPlaced.Tree => [0, 0], _ => [0] })
                    holder = holder < 0 ? -1 : fb.Table(holder, step);
                int at = holder < 0 ? -1 : fb.Table(holder, 0);
                if (at < 0)
                    continue;
                float F(int field) => fb.Field(at, field) is >= 0 and var p ? BitConverter.ToSingle(fb.Data, p) : 0;
                ulong H(int table, int field) => table >= 0 && fb.Field(table, field, 8) is >= 0 and var p && fb.U64(p) != NoName ? fb.U64(p) : 0;
                bool person = kind is SwordShieldPlaced.Trainer or SwordShieldPlaced.Person;
                int sight = kind == SwordShieldPlaced.Trainer ? fb.Field(item, 1) : -1;
                float range = sight < 0 ? float.NaN : BitConverter.ToSingle(fb.Data, sight);
                bool written = range is >= 0 and <= MostSight;
                var thing = new SwordShieldThing(kind, index, F(0), F(1), F(2), F(4), F(3), F(5), written ? (int)MathF.Round(range) : null,
                    person ? fb.Vector(item, kind == SwordShieldPlaced.Trainer ? 5 : 4, 1).Length : 0, H(at, 9), H(at, 11), person ? H(holder, 2) : 0,
                    person ? H(holder, 1) : 0, kind switch { SwordShieldPlaced.Trainer => H(item, 2), SwordShieldPlaced.Person => H(holder, 6), SwordShieldPlaced.Later => H(holder, 1), SwordShieldPlaced.Item => fb.Vector(holder, 6, 8) is { Length: > 0 } given ? fb.U64(given[0]) : 0, SwordShieldPlaced.HiddenItem => fb.Tables(holder, 2) is { Length: > 0 } found ? H(found[0], 0) : 0, _ => 0 },
                    kind == SwordShieldPlaced.Warp ? Text(fb, item, holder) : "", kind == SwordShieldPlaced.Pokemon && fb.Field(item, 2) is >= 0 and var s ? fb.I32(s) : 0);
                if (new[] { thing.X, thing.Y, thing.Z, thing.Turn }.All(v => float.IsFinite(v) && Math.Abs(v) < Limit))
                    yield return (thing, new(holder, 0, at, written ? sight : -1));
            }
        }
    }
    private static string Text(SwitchFlatBuffer fb, int item, int holder)
    {
        foreach (int table in new[] { holder, item })
            try
            {
                if (fb.String(table, 2) is { Length: > 2 } name && name.All(c => c is '_' or (>= '0' and <= '9') or (>= 'a' and <= 'z')))
                    return name;
            }
            catch (InvalidDataException) { }
            catch (ArgumentException) { }
        return "";
    }

    private static IEnumerable<(int Member, string Area, int First)> Areas(SwitchGfPack pack)
    {
        int names = pack.Find("AreaNameHashTable.tbl");
        if (names < 0)
            throw new InvalidDataException("No se encontró la tabla de áreas.");
        var areas = SwitchGfPack.AreaNames(pack.Read(names));
        for (int i = 0; i < areas.Count; i++)
            if (pack.Find(areas[i] + ".bin") is >= 0 and var member)
                yield return (member, areas[i], i * 100);
    }

    /// <summary>The zones that have something placed; <paramref name="entry"/> reads only one.</summary>
    public static IReadOnlyList<SwordShieldMapZone> Zones(byte[] placement, int? entry = null)
    {
        var pack = new SwitchGfPack(placement);
        var result = new List<SwordShieldMapZone>();
        foreach (var (member, area, first) in Areas(pack))
        {
            if (entry is int only && only / 100 * 100 != first)
                continue;
            var fb = new SwitchFlatBuffer(pack.Read(member));
            int[] zones = fb.Tables(fb.Root, 0, true);
            if (zones.Length > 100)
                throw new InvalidDataException("Demasiadas zonas en " + area + ".");
            for (int z = 0; z < zones.Length; z++)
                if (entry is null || entry == first + z)
                    result.Add(new(first + z, area, z, [.. Things(fb, zones[z]).Select(t => t.Thing)]));
        }
        return result;
    }

    /// <summary>The values that can change, as whole units.</summary>
    public static IEnumerable<(int Entry, int Slot, string Field, int Value, int Min, int Max)> Cells(byte[] placement, int? entry = null)
    {
        foreach (var zone in Zones(placement, entry))
            foreach (var t in zone.Things)
            {
                if (t.Moves)
                {
                    yield return (zone.Entry, t.Slot, Fields[0], Whole(t.X), -Limit, Limit);
                    yield return (zone.Entry, t.Slot, Fields[1], Whole(t.Y), -Limit, Limit);
                    yield return (zone.Entry, t.Slot, Fields[2], Whole(t.Z), -Limit, Limit);
                }
                if (t.Turns && Math.Abs(t.Turn) <= 360)
                    yield return (zone.Entry, t.Slot, Fields[4], Whole(t.Turn), -360, 360);
                if (t.Sight is int sight)
                    yield return (zone.Entry, t.Slot, "Alcance", sight, 0, MostSight);
            }
    }
    public static int Whole(float value) => (int)MathF.Round(value);

    public static byte[] Patch(byte[] placement, IReadOnlyCollection<(int Entry, int Slot, string Field, int Value)> edits)
    {
        var pack = new SwitchGfPack(placement);
        var areas = Areas(pack).ToDictionary(a => a.First);
        var members = new Dictionary<int, byte[]>();
        foreach (var group in edits.GroupBy(e => e.Entry / 100 * 100))
        {
            if (!areas.TryGetValue(group.Key, out var area))
                throw new InvalidDataException("Zona desconocida: " + group.Key);
            byte[] data = pack.Read(area.Member);
            foreach (var thing in group.GroupBy(e => (e.Entry, e.Slot)))
            {
                var fb = new SwitchFlatBuffer(data);
                var place = Things(fb, fb.Tables(fb.Root, 0, true)[thing.Key.Entry - group.Key]).First(t => t.Thing.Slot == thing.Key.Slot).Place;
                var values = new Dictionary<int, float>();
                foreach (var e in thing)
                    if (e.Field != "Alcance")
                        values[Array.IndexOf(Fields, e.Field)] = e.Value;
                    else if (place.SightAt < 0)
                        throw new InvalidDataException("Este entrenador no tiene alcance que cambiar.");
                    else
                        BitConverter.TryWriteBytes(fb.Data.AsSpan(place.SightAt), (float)e.Value);
                data = values.Count == 0 ? fb.Data : Write(fb, place, values);
            }
            members[area.Member] = data;
        }
        return pack.Rewrite(members);
    }

    private static byte[] Write(SwitchFlatBuffer fb, Place place, Dictionary<int, float> values)
    {
        // A value of zero is the same absent or written.
        if (values.All(v => v.Value == 0 || fb.Field(place.Table, v.Key) >= 0))
        {
            foreach (var (field, value) in values)
                if (fb.Field(place.Table, field) is >= 0 and var at)
                    BitConverter.TryWriteBytes(fb.Data.AsSpan(at), value);
            return fb.Data;
        }
        const int floats = 9, names = 3, head = 4 + ((floats + names) * 2), size = 4 + (floats * 4) + (names * 8);
        int vtable = ((fb.Data.Length + 7) & ~7) + 4, table = vtable + head;
        byte[] result = new byte[table + size];
        fb.Data.CopyTo(result, 0);
        void Short(int at, int value) => BitConverter.TryWriteBytes(result.AsSpan(at), (ushort)value);
        Short(vtable, head);
        Short(vtable + 2, size);
        BitConverter.TryWriteBytes(result.AsSpan(table), table - vtable);
        for (int i = 0; i < floats + names; i++)
        {
            int width = i < floats ? 4 : 8, offset = i < floats ? 4 + (i * 4) : 4 + (floats * 4) + ((i - floats) * 8), old = fb.Field(place.Table, i, width);
            bool changed = values.TryGetValue(i, out float value);
            if (old < 0 && !changed)
                continue;
            Short(vtable + 4 + (i * 2), offset);
            if (changed)
                BitConverter.TryWriteBytes(result.AsSpan(table + offset), value);
            else
                fb.Data.AsSpan(old, width).CopyTo(result.AsSpan(table + offset));
        }
        int from = fb.Field(place.Holder, place.Field);
        BitConverter.TryWriteBytes(result.AsSpan(from), table - from);
        return result;
    }

    /// <summary>Names a trainer of the maps: its name in <c>trainer_id_hash_table.tbl</c> → its number.</summary>
    public static IReadOnlyDictionary<ulong, int> Trainers(byte[] table)
    {
        var names = SwitchGfPack.AreaNames(table);
        var result = new Dictionary<ulong, int>();
        for (int i = 0; i < names.Count; i++)
            result.TryAdd(SwitchGfPack.NameHash(names[i]), i);
        return result;
    }
    /// <summary>Which script each thing runs: its key → the name of the script file.</summary>
    public static IReadOnlyDictionary<ulong, string> Scripts(byte[] records)
    {
        var fb = new SwitchFlatBuffer(records);
        var result = new Dictionary<ulong, string>();
        foreach (int row in fb.Field(fb.Root, 0) >= 0 ? fb.Tables(fb.Root, 0) : fb.Tables(fb.Root, 1))
            if (fb.Field(row, 0, 8) is >= 0 and var key)
                result.TryAdd(fb.U64(key), Path.GetFileNameWithoutExtension(fb.String(row, 1)));
        return result;
    }
}

/// <summary>
/// The walkable ground of an area, from the collision of its models (<c>field/area/other/&lt;area&gt;.gfpak</c>): the surfaces with their material and the walls.
/// </summary>
public sealed class SwordShieldGround
{
    public const string Folder = "bin/archive/field/area/other/";
    private const string Wall = "dummy";
    private readonly List<(float X, float Y, float Z)[]> _floor = [];
    private readonly List<string> _of = [];
    private readonly List<(float X1, float Z1, float X2, float Z2, float Low, float High)> _walls = [];
    public bool Empty => _floor.Count == 0;
    public (float Left, float Top, float Right, float Bottom) Box { get; }

    public SwordShieldGround(byte[] archive)
    {
        var pack = new SwitchGfPack(archive);
        for (int i = 0; i < pack.Count; i++)
        {
            SwitchFlatBuffer fb;
            string[] materials;
            int[] meshes;
            try
            {
                byte[] data = pack.Read(i);
                if (data.Length < 32 || data[0] is < 8 or > 64 || data[1] != 0)
                    continue;
                fb = new(data);
                int table = fb.Root - fb.I32(fb.Root);
                if (fb.U16(table) != 12 || Enumerable.Range(0, 4).Any(f => fb.Field(fb.Root, f) < 0))
                    continue;
                materials = [.. fb.Tables(fb.Root, 0).Select(m => fb.String(m, 0))];
                if (materials.Length == 0 || !materials.All(m => m == Wall || m.StartsWith("col_", StringComparison.Ordinal) || m.StartsWith("sp_", StringComparison.Ordinal)))
                    continue;
                meshes = fb.Tables(fb.Root, 2);
            }
            catch (Exception e) when (e is InvalidDataException or ArgumentException or OverflowException) { continue; }
            foreach (int mesh in meshes)
            {
                float[] points = [.. fb.Vector(mesh, 2, 1).Chunk(4).Where(c => c.Length == 4).Select(c => BitConverter.ToSingle(fb.Data, c[0]))];
                foreach (int part in fb.Tables(mesh, 0))
                {
                    int id = fb.Field(part, 0) is >= 0 and var m ? fb.I32(m) : 0;
                    if (id < 0 || id >= materials.Length || materials[id].StartsWith("sp_", StringComparison.Ordinal))
                        continue;
                    int[] corners = [.. fb.Vector(part, 1, 2).Select(fb.U16)];
                    for (int t = 0; t + 2 < corners.Length; t += 3)
                    {
                        var tri = new (float X, float Y, float Z)[3];
                        for (int k = 0; k < 3; k++)
                        {
                            int p = corners[t + k] * 3;
                            if (p + 2 >= points.Length)
                                throw new InvalidDataException("Colisión con un vértice fuera de su lista.");
                            tri[k] = (points[p], points[p + 1], points[p + 2]);
                        }
                        if (materials[id] != Wall)
                        {
                            _floor.Add(tri);
                            _of.Add(materials[id]);
                            continue;
                        }
                        float low = tri.Min(v => v.Y), high = tri.Max(v => v.Y);
                        for (int k = 0; k < 3; k++)
                            _walls.Add((tri[k].X, tri[k].Z, tri[(k + 1) % 3].X, tri[(k + 1) % 3].Z, low, high));
                    }
                }
            }
        }
        if (!Empty)
            Box = (_floor.Min(t => t.Min(v => v.X)), _floor.Min(t => t.Min(v => v.Z)), _floor.Max(t => t.Max(v => v.X)), _floor.Max(t => t.Max(v => v.Z)));
    }

    /// <summary>Height of a surface at a point, or null when the point is outside.</summary>
    private static float? At((float X, float Y, float Z)[] t, float x, float z)
    {
        float d = ((t[1].Z - t[2].Z) * (t[0].X - t[2].X)) + ((t[2].X - t[1].X) * (t[0].Z - t[2].Z));
        if (Math.Abs(d) < 1e-3f)
            return null;
        float a = (((t[1].Z - t[2].Z) * (x - t[2].X)) + ((t[2].X - t[1].X) * (z - t[2].Z))) / d, b = (((t[2].Z - t[0].Z) * (x - t[2].X)) + ((t[0].X - t[2].X) * (z - t[2].Z))) / d, c = 1 - a - b;
        return a < -0.001f || b < -0.001f || c < -0.001f ? null : (a * t[0].Y) + (b * t[1].Y) + (c * t[2].Y);
    }
    /// <summary>The surface at a point nearest to a height.</summary>
    public (float Height, string Material)? Stand(float x, float z, float near)
    {
        (float, string)? best = null;
        float least = float.MaxValue;
        for (int i = 0; i < _floor.Count; i++)
            if (At(_floor[i], x, z) is float h && Math.Abs(h - near) < least)
            {
                least = Math.Abs(h - near);
                best = (h, _of[i]);
            }
        return best;
    }
    /// <summary>Whether a wall crosses the square around a point at a height.</summary>
    public bool Walled(float x, float z, float half, float height) => _walls.Any(w => w.High > height + 20 && w.Low < height + 150 && Crosses(w.X1, w.Z1, w.X2, w.Z2, x - half, z - half, x + half, z + half));
    private static bool Crosses(float x1, float y1, float x2, float y2, float left, float top, float right, float bottom)
    {
        float from = 0, to = 1, dx = x2 - x1, dy = y2 - y1;
        foreach (var (p, q) in new[] { (-dx, x1 - left), (dx, right - x1), (-dy, y1 - top), (dy, bottom - y1) })
        {
            if (p == 0)
            {
                if (q < 0)
                    return false;
                continue;
            }
            float r = q / p;
            if (p < 0)
                from = Math.Max(from, r);
            else
                to = Math.Min(to, r);
            if (from > to)
                return false;
        }
        return true;
    }

    /// <summary>
    /// A drawing of a part of the ground, one value per square: 0 nothing, or 1 + the number of its material in <paramref name="materials"/>, plus
    /// <see cref="WallBit"/> when a wall crosses it. Over another surface, the highest one is seen.
    /// </summary>
    public uint[] Draw(int left, int top, int width, int height, float side, List<string> materials)
    {
        var cells = new uint[width * height];
        var heights = new float[width * height];
        Array.Fill(heights, float.MinValue);
        for (int i = 0; i < _floor.Count; i++)
        {
            var t = _floor[i];
            int x1 = Math.Max(0, (int)MathF.Floor(t.Min(v => v.X) / side) - left), x2 = Math.Min(width - 1, (int)MathF.Floor(t.Max(v => v.X) / side) - left);
            int y1 = Math.Max(0, (int)MathF.Floor(t.Min(v => v.Z) / side) - top), y2 = Math.Min(height - 1, (int)MathF.Floor(t.Max(v => v.Z) / side) - top);
            if (x1 > x2 || y1 > y2)
                continue;
            int id = materials.IndexOf(_of[i]);
            if (id < 0)
            {
                id = materials.Count;
                materials.Add(_of[i]);
            }
            for (int y = y1; y <= y2; y++)
                for (int x = x1; x <= x2; x++)
                    if (At(t, (x + left + 0.5f) * side, (y + top + 0.5f) * side) is float h && h > heights[(y * width) + x])
                    {
                        heights[(y * width) + x] = h;
                        cells[(y * width) + x] = (uint)id + 1;
                    }
        }
        foreach (var w in _walls)
        {
            float dx = w.X2 - w.X1, dz = w.Z2 - w.Z1;
            int steps = Math.Max(1, (int)(Math.Max(Math.Abs(dx), Math.Abs(dz)) / (side / 2)));
            for (int s = 0; s <= steps; s++)
            {
                int x = (int)MathF.Floor((w.X1 + (dx * s / steps)) / side) - left, y = (int)MathF.Floor((w.Z1 + (dz * s / steps)) / side) - top;
                if (x < 0 || y < 0 || x >= width || y >= height)
                    continue;
                int at = (y * width) + x;
                if (cells[at] != 0 && w.High > heights[at] + 20 && w.Low < heights[at] + 150)
                    cells[at] |= WallBit;
            }
        }
        return cells;
    }
    public const uint WallBit = 0x10000;
    public static bool Water(string material) => material is "col_ike" or "col_kawa" or "col_umi" or "col_tsuribori";
}
