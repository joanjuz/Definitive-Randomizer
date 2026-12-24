#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.Maps.Gen6;

/// <summary>
/// What makes a cell produce wild encounters in one Gen6 family. Each value was read from that family's own
/// data, never carried over from the other one:
/// <list type="bullet">
/// <item><b>X/Y:</b> grass <c>0x20002004</c> (every tall-grass cell of Route 2 of X, and Y has the same values);
/// table of 0x188 bytes (0x10 of header, 0x178 of slots) in part 3 of 4, the last part of the pack.</item>
/// <item><b>OR/AS:</b> grass <c>0x20004004</c> (8693 cells in 45 zones with a table, in Omega Ruby and in Alpha
/// Sapphire; <c>0x20002004</c> does not exist in either game); table of 0x104 bytes (0x0E of header, 0xF6 of slots,
/// as read by the encounter editor) in part 3 of 5, followed by a 12-byte part 4.</item>
/// </list>
/// </summary>
public sealed record Gen6CatchFormat(string Name, uint EncounterGrass, int TableSize, int PartCount)
{
    public static readonly Gen6CatchFormat XY = new("X/Y", 0x20002004, 0x188, 4);
    public static readonly Gen6CatchFormat ORAS = new("Rubí Omega/Zafiro Alfa", 0x20004004, 0x104, 5);

    public static Gen6CatchFormat Of(Gen6Title game) => game == Gen6Title.XY ? XY : ORAS;
}

/// <summary>
/// Wild-encounter cells of Gen6. Two pieces make a cell produce encounters, both seen in the game data and in
/// «Enable Catch Zones»:
/// <list type="bullet">
/// <item>its permission value is the family's grass value (<see cref="Gen6CatchFormat.EncounterGrass"/>);</item>
/// <item>the zone that owns the cell (zone map of the matrix) has an encounter table in part 3 of its ZO pack,
/// empty in zones without encounters.</item>
/// </list>
/// The grass value appears in zones without a table, where it gives no encounters. Only plain ground
/// (<see cref="Ground"/>) is painted; the 3D model of the block is not changed, so the new grass is not drawn.
/// Approved in the game only for X (Aquacorde Town).
/// </summary>
public static class Gen6CatchZones
{
    public const uint Ground = 0x20;
    /// <summary>X/Y values, kept for the callers written for X/Y.</summary>
    public const uint EncounterGrass = 0x20002004;
    public const int TableSize = 0x188, TablePart = 3;

    public static byte[] PaintBlock(byte[] block, IReadOnlyCollection<(int X, int Y)> cells) => PaintBlock(block, cells, Gen6CatchFormat.XY);

    /// <summary>Copy of a decompressed GR block with cells (x, y of the block, 0–39) set to the family's grass value; each must be <see cref="Ground"/>.</summary>
    public static byte[] PaintBlock(byte[] block, IReadOnlyCollection<(int X, int Y)> cells, Gen6CatchFormat format)
    {
        var parsed = new Gen6MapBlock(block);
        if (cells.Count == 0) throw new ArgumentException("No hay casillas.", nameof(cells));
        int grid = parsed.Pack.Start(0), w = parsed.Cells.Width;
        var output = (byte[])block.Clone();
        var offsets = new HashSet<int>();
        foreach (var (x, y) in cells)
        {
            if (x < 0 || y < 0 || x >= w || y >= parsed.Cells.Height) throw new ArgumentOutOfRangeException(nameof(cells), "Casilla fuera del bloque.");
            int at = grid + 4 + (((y * w) + x) * 4);
            if (BinaryPrimitives.ReadUInt32LittleEndian(block.AsSpan(at)) != Ground) throw new InvalidOperationException($"La casilla {x}, {y} del bloque no es suelo normal.");
            BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(at), format.EncounterGrass);
            for (int k = 0; k < 4; k++) offsets.Add(at + k);
        }
        for (int i = 0; i < block.Length; i++)
            if (block[i] != output[i] && !offsets.Contains(i)) throw new InvalidOperationException("La escritura tocó bytes ajenos a las casillas.");
        _ = new Gen6MapBlock(output);
        return output;
    }

    /// <summary>Encounter table of a zone (part 3 of its ZO pack), or null when it has none.</summary>
    public static byte[]? Table(byte[] zone)
    {
        var pack = new Gen6Zone(zone).Pack;
        if (pack.Count <= TablePart || pack.Length(TablePart) == 0) return null;
        return pack.Part(TablePart).ToArray();
    }

    /// <summary>
    /// OR/AS keep a second copy of every encounter table in the last member of the zone archive: an «EN» pack with
    /// u16 magic, u16 zone count and count+1 u32 offsets, one slice per zone (empty when the zone has no table).
    /// In Omega Ruby and Alpha Sapphire every slice is byte-identical to part 3 of its zone (536 of 536), and the
    /// encounter editor writes both. Null when <paramref name="data"/> is not such a pack.
    /// </summary>
    public static IReadOnlyList<(int Start, int End)>? SharedSlices(ReadOnlySpan<byte> data, int zones)
    {
        if (data.Length < 4 || data[0] != (byte)'E' || data[1] != (byte)'N') return null;
        int count = BinaryPrimitives.ReadUInt16LittleEndian(data[2..]);
        int header = 4 + ((count + 1) * 4);
        if (count != zones || header > data.Length) return null;
        var slices = new (int, int)[count];
        int previous = header;
        for (int i = 0; i <= count; i++)
        {
            int at = BinaryPrimitives.ReadInt32LittleEndian(data[(4 + (i * 4))..]);
            if (at < previous || at > data.Length) return null;
            if (i > 0) slices[i - 1] = (previous, at);
            previous = at;
        }
        if (BinaryPrimitives.ReadInt32LittleEndian(data[(4 + (count * 4))..]) != data.Length) return null;
        return slices;
    }

    /// <summary>Copy of the «EN» pack with <paramref name="table"/> as the (empty) slice of <paramref name="zone"/>; the other slices only move.</summary>
    public static byte[] AddSharedTable(byte[] shared, int zones, int zone, ReadOnlySpan<byte> table)
    {
        var slices = SharedSlices(shared, zones) ?? throw new InvalidOperationException("La copia compartida de las tablas (EN) no tiene el formato esperado.");
        if (zone < 0 || zone >= slices.Count) throw new ArgumentOutOfRangeException(nameof(zone));
        var (start, end) = slices[zone];
        if (end != start) throw new InvalidOperationException("La copia compartida ya tiene tabla para esa zona.");
        var output = new byte[shared.Length + table.Length];
        shared.AsSpan(0, start).CopyTo(output);
        table.CopyTo(output.AsSpan(start));
        shared.AsSpan(start).CopyTo(output.AsSpan(start + table.Length));
        for (int i = zone + 1; i <= slices.Count; i++)
        {
            int at = 4 + (i * 4);
            BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(at), BinaryPrimitives.ReadInt32LittleEndian(shared.AsSpan(at)) + table.Length);
        }
        var after = SharedSlices(output, zones) ?? throw new InvalidOperationException("La relectura de la copia compartida falló.");
        for (int i = 0; i < slices.Count; i++)
        {
            var o = shared.AsSpan(slices[i].Start, slices[i].End - slices[i].Start);
            var n = output.AsSpan(after[i].Start, after[i].End - after[i].Start);
            if (!(i == zone ? n.SequenceEqual(table) : n.SequenceEqual(o))) throw new InvalidOperationException($"La copia compartida cambió la tabla de la zona {i}.");
        }
        return output;
    }

    public static byte[] AddTable(byte[] zone, ReadOnlySpan<byte> table) => AddTable(zone, table, Gen6CatchFormat.XY);

    /// <summary>
    /// Copy of a zone without encounters with <paramref name="table"/> as its part 3. The table is inserted where
    /// the empty part 3 starts and the offsets of the later parts grow by its size: in X/Y part 3 is the last part
    /// (only the end offset moves); in OR/AS the 12-byte part 4 follows and is moved unchanged. Every other part is
    /// checked to keep its bytes.
    /// </summary>
    public static byte[] AddTable(byte[] zone, ReadOnlySpan<byte> table, Gen6CatchFormat format)
    {
        if (table.Length != format.TableSize) throw new ArgumentException($"La tabla de encuentros de {format.Name} debe tener {format.TableSize} bytes.", nameof(table));
        var parsed = new Gen6Zone(zone);
        var pack = parsed.Pack;
        if (pack.Count != format.PartCount) throw new InvalidOperationException($"La zona tiene {pack.Count} partes; en {format.Name} tienen {format.PartCount}.");
        if (pack.Length(TablePart) != 0) throw new InvalidOperationException("La zona ya tiene tabla de encuentros.");
        int insert = pack.Start(TablePart);
        var output = new byte[zone.Length + table.Length];
        zone.AsSpan(0, insert).CopyTo(output);
        table.CopyTo(output.AsSpan(insert));
        zone.AsSpan(insert).CopyTo(output.AsSpan(insert + table.Length));
        for (int i = TablePart + 1; i <= pack.Count; i++)
        {
            int at = 4 + (i * 4);
            BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(at), BinaryPrimitives.ReadInt32LittleEndian(zone.AsSpan(at)) + table.Length);
        }
        var reread = new Gen6Zone(output);
        for (int p = 0; p < pack.Count; p++)
            if (p != TablePart && !pack.Part(p).SequenceEqual(reread.Pack.Part(p))) throw new InvalidOperationException($"La tabla nueva cambió la parte {p} de la zona.");
        if (!reread.Pack.Part(TablePart).SequenceEqual(table)) throw new InvalidOperationException("La relectura de la tabla no coincide.");
        int offsetsEnd = 4 + ((pack.Count + 1) * 4);
        for (int i = 0; i < insert; i++)
            if (zone[i] != output[i] && (i < 4 + ((TablePart + 1) * 4) || i >= offsetsEnd)) throw new InvalidOperationException("La tabla nueva cambió bytes de la zona.");
        return output;
    }
    // ---- X/Y normal grass (first 12 slots of the table) ----

    /// <summary>Slots of the X/Y normal-grass group: the first of the table, right after its 0x10-byte header.</summary>
    public const int XYHeaderSize = 0x10, XYGrassSlots = 12, XYLandGroups = 5, XYMaxSpecies = 721;

    /// <summary>
    /// Value written to header byte 0 when normal grass is enabled. In the vanilla tables of X and of Y (53 each),
    /// header byte g (g = 0–4) is non-zero exactly when land group g has species, with no exception; byte 0 is 1, 6
    /// or 12 there. 1 is the value of the table approved in the game (Route 2 copied to Aquacorde Town in X). What
    /// the byte means (a rate or otherwise) is not established: only zero versus non-zero is.
    /// </summary>
    public const byte XYGrassEnabled = 0x01;

    public enum XYGrassState { Valid, HeaderDisabled, Absent, Conflict }

    public sealed record XYGrassCheck(XYGrassState State, string Reason);

    /// <summary>Species, form and levels of slot <paramref name="index"/> of an X/Y table (0 = first grass slot).</summary>
    public static (int Species, int Form, int Min, int Max) XYSlot(ReadOnlySpan<byte> table, int index)
    {
        int at = XYHeaderSize + (index * 4);
        int raw = BinaryPrimitives.ReadUInt16LittleEndian(table[at..]);
        return (raw & 0x7FF, raw >> 11, table[at + 2], table[at + 3]);
    }

    private static bool Empty(ReadOnlySpan<byte> table, int index) => BinaryPrimitives.ReadUInt16LittleEndian(table[(XYHeaderSize + (index * 4))..]) == 0;

    private static bool ValidSlot(ReadOnlySpan<byte> table, int index)
    {
        var (species, _, min, max) = XYSlot(table, index);
        return species is >= 1 and <= XYMaxSpecies && min >= 1 && min <= max && max <= 100;
    }

    /// <summary>
    /// State of the normal grass of an X/Y table, which is what the painted cells (0x20002004) use: valid (12 valid
    /// slots and header byte 0 non-zero), header disabled (12 valid slots, byte 0 zero), absent (12 empty slots:
    /// species and form 0) or conflict (empty and filled slots mixed, or a slot out of range), never written.
    /// </summary>
    public static XYGrassCheck CheckXYGrass(ReadOnlySpan<byte> table)
    {
        if (table.Length != Gen6CatchFormat.XY.TableSize) return new(XYGrassState.Conflict, "La tabla de encuentros no tiene el tamaño de X/Y.");
        int empty = 0;
        for (int i = 0; i < XYGrassSlots; i++)
        {
            if (Empty(table, i)) { empty++; continue; }
            if (!ValidSlot(table, i))
            {
                var (species, form, min, max) = XYSlot(table, i);
                return new(XYGrassState.Conflict, $"El slot {i + 1} de hierba normal no es válido (especie {species}, forma {form}, niveles {min}–{max}); corrígelo en «Encuentros».");
            }
        }
        if (empty == XYGrassSlots) return new(XYGrassState.Absent, "La tabla no tiene encuentros de hierba normal.");
        if (empty > 0) return new(XYGrassState.Conflict, $"La hierba normal está incompleta ({XYGrassSlots - empty} de {XYGrassSlots} slots con especie); no se completa ni se borra: corrígela en «Encuentros».");
        return table[0] != 0 ? new(XYGrassState.Valid, "La hierba normal de la tabla es válida y se conserva.") : new(XYGrassState.HeaderDisabled, "La hierba normal tiene 12 Pokémon válidos, pero su cabecera está deshabilitada (byte 0 = 0).");
    }

    /// <summary>
    /// Levels for generated grass, taken from the table itself: per slot from the first other land group (1–4) with 12
    /// valid slots; otherwise every slot gets the range of all the valid slots of the table. Null when the table has
    /// no valid slot to take levels from.
    /// </summary>
    public static (string Source, (int Min, int Max)[] Levels)? XYGrassLevels(ReadOnlySpan<byte> table)
    {
        for (int g = 1; g < XYLandGroups; g++)
        {
            int first = g * XYGrassSlots;
            bool full = true;
            for (int i = 0; i < XYGrassSlots && full; i++) full = ValidSlot(table, first + i);
            if (!full) continue;
            var levels = new (int, int)[XYGrassSlots];
            for (int i = 0; i < XYGrassSlots; i++) { var s = XYSlot(table, first + i); levels[i] = (s.Min, s.Max); }
            return ($"group:{g}", levels);
        }
        int slots = (table.Length - XYHeaderSize) / 4, lo = int.MaxValue, hi = 0;
        for (int i = XYGrassSlots; i < slots; i++)
        {
            if (!ValidSlot(table, i)) continue;
            var s = XYSlot(table, i);
            lo = Math.Min(lo, s.Min); hi = Math.Max(hi, s.Max);
        }
        if (hi == 0) return null;
        return ("table-range", Enumerable.Repeat((lo, hi), XYGrassSlots).ToArray());
    }

    public sealed record XYGrassRepair(byte[] Table, XYGrassState Before, string? LevelSource, byte HeaderBefore, byte HeaderAfter);

    /// <summary>
    /// Table source of a zone that gets a table of its own instead of a copy: a negative number that carries the levels of its grass.
    /// </summary>
    public static int NewTable(int min, int max) => min is >= 1 and <= 100 && max >= min && max <= 100 ? -((min * 1000) + max) : throw new ArgumentOutOfRangeException(nameof(min), "Los niveles van de 1 a 100, y el mínimo no puede superar al máximo.");
    /// <summary>Levels of a new-table source, or null when <paramref name="source"/> is a zone (or not a source).</summary>
    public static (int Min, int Max)? NewTableLevels(int? source) => source is < 0 and > int.MinValue && (-source.Value / 1000, -source.Value % 1000) is var (min, max) && min is >= 1 and <= 100 && max >= min && max <= 100 ? (min, max) : null;
    /// <summary>X/Y table without any encounter, as the game writes its empty slots (species 0, levels 1–1).</summary>
    public static byte[] EmptyXYTable()
    {
        var table = new byte[Gen6CatchFormat.XY.TableSize];
        for (int at = XYHeaderSize; at < table.Length; at += 4) table[at + 2] = table[at + 3] = 1;
        return table;
    }

    /// <summary>
    /// Copy of an X/Y table whose normal grass is usable by painted cells, or null when it already is. Header disabled:
    /// only byte 0 becomes <see cref="XYGrassEnabled"/>. Absent: the 12 grass slots get species drawn uniformly
    /// from <paramref name="pool"/> (form 0) with levels from <see cref="XYGrassLevels"/>, and byte 0 is enabled when it
    /// was 0. Only header byte 0 and the 48 grass bytes can change; anything else is refused. <paramref name="range"/> gives the levels
    /// of a new table, which has none to take them from.
    /// </summary>
    public static XYGrassRepair? RepairXYGrass(ReadOnlySpan<byte> table, IReadOnlyList<int> pool, Random random, (int Min, int Max)? range = null)
    {
        var check = CheckXYGrass(table);
        if (check.State == XYGrassState.Valid) return null;
        if (check.State == XYGrassState.Conflict) throw new InvalidOperationException(check.Reason);
        var output = table.ToArray();
        string? source = null;
        if (check.State == XYGrassState.Absent)
        {
            var levels = (range is { } r ? (Source: $"range:{r.Min}-{r.Max}", Levels: Enumerable.Repeat(r, XYGrassSlots).ToArray()) : XYGrassLevels(table)) ?? throw new InvalidOperationException("La tabla no tiene ningún Pokémon del que tomar los niveles de la hierba normal; añádela en «Encuentros».");
            if (pool.Count == 0 || pool.Any(s => s is < 1 or > XYMaxSpecies)) throw new ArgumentException("Las especies permitidas no son válidas para X/Y.", nameof(pool));
            source = levels.Source;
            for (int i = 0; i < XYGrassSlots; i++)
            {
                int at = XYHeaderSize + (i * 4);
                BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(at), (ushort)pool[random.Next(pool.Count)]);
                output[at + 2] = (byte)levels.Levels[i].Min;
                output[at + 3] = (byte)levels.Levels[i].Max;
            }
        }
        if (output[0] == 0) output[0] = XYGrassEnabled;
        // Byte 0 of the header and the 48 grass bytes are the only ones that may change.
        for (int i = 1; i < output.Length; i++)
            if (output[i] != table[i] && i is < XYHeaderSize or >= XYHeaderSize + (XYGrassSlots * 4))
                throw new InvalidOperationException("La reparación de la hierba normal cambió bytes ajenos.");
        if (CheckXYGrass(output).State != XYGrassState.Valid) throw new InvalidOperationException("La relectura de la hierba normal no es válida.");
        return new(output, check.State, source, table[0], output[0]);
    }

    /// <summary>Copy of an X/Y zone with part 3 (its table) replaced by <paramref name="table"/> of the same size; every other byte is checked to stay.</summary>
    public static byte[] ReplaceXYTable(byte[] zone, ReadOnlySpan<byte> table)
    {
        var pack = new Gen6Zone(zone).Pack;
        if (pack.Count != Gen6CatchFormat.XY.PartCount || pack.Length(TablePart) != Gen6CatchFormat.XY.TableSize || table.Length != Gen6CatchFormat.XY.TableSize)
            throw new InvalidOperationException("La zona no tiene una tabla de encuentros de X/Y que se pueda reparar.");
        var output = (byte[])zone.Clone();
        int start = pack.Start(TablePart);
        table.CopyTo(output.AsSpan(start));
        for (int i = 0; i < zone.Length; i++)
            if (zone[i] != output[i] && (i < start || i >= start + table.Length)) throw new InvalidOperationException("La reparación cambió bytes fuera de la tabla.");
        if (!new Gen6Zone(output).Pack.Part(TablePart).SequenceEqual(table)) throw new InvalidOperationException("La relectura de la tabla no coincide.");
        return output;
    }
}
