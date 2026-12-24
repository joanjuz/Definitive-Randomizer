using System.IO;
using pk3DS.Core;
using pk3DS.Core.CTR;
using pk3DS.Core.Maps.Gen6;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// Turns plain-ground cells of a Gen6 zone (X/Y or OR/AS) into cells with wild encounters through the project history:
/// the map blocks (mapGR) get the encounter value on those cells and, when the zone has no encounter table,
/// its part 3 receives a copy of another zone's table (in OR/AS also the «EN» copy of the tables, last member of the
/// same archive). Both archives are rebuilt and re-read and go into one
/// history entry, so they are undone and rebuilt together.
/// In X/Y the painted cells use normal grass: when the table they read (copied or existing) has none, only that group is
/// randomized (with its seed) and its header enabled; when it has 12 valid Pokémon behind a disabled header, only the
/// header byte is enabled. Valid grass and every other group are kept byte for byte. A zone without a table may also get one of its
/// own (<see cref="Gen6CatchZones.NewTable"/>): only normal grass, drawn with its seed and the levels given.
/// </summary>
internal sealed class Map3dsCatchZoneService
{
    internal const string Module = "Editor de mapas";
    internal const string ActionId = "map3ds.catch-zone.paint";
    /// <summary>«TableSource» of a zone that got a table of its own; «GrassLevels» then says «range:min-max».</summary>
    internal const string NewTable = "new";
    private readonly GameProjectSession _project;
    private readonly Guid _owner = Guid.NewGuid();

    internal Map3dsCatchZoneService(GameProjectSession project)
    {
        if (!project.GameConfiguration.XY && !project.GameConfiguration.ORAS) throw new NotSupportedException("Las zonas de captura solo están verificadas en X/Y y Rubí Omega/Zafiro Alfa.");
        _project = project;
    }

    internal string ZoneArchive => Path.Combine(_project.GameConfiguration.RomFS, _project.GameConfiguration.GetGARCFileName("encdata"));
    internal string BlockArchive => Path.Combine(_project.GameConfiguration.RomFS, _project.GameConfiguration.GetGARCFileName("mapGR"));

    /// <summary>Builds the change without writing anything.</summary>
    /// <remarks>
    /// The grass drawn, if any, is frozen in the proposal: applying it never draws again. <paramref name="seed"/> replays a recorded
    /// draw with its <c>legacy-int32</c> seed. Without it, a draw started in the editor is a new <c>dr-seed-1</c> operation, created
    /// only when grass has to be drawn: a catch zone over valid grass draws nothing and receives no seed.
    /// </remarks>
    internal EditorProposal Preview(Gen6MapBackend backend, int zone, IReadOnlyCollection<(int X, int Y)> cells, int? sourceZone, int? seed = null) =>
        Preview(backend, zone, cells, sourceZone, seed is int given ? () => RngContext.Legacy(given, RngContext.LocalRandom) : OperationSeeds.ForLocalEditor);
    /// <param name="random">Creates the random source, only when grass has to be drawn.</param>
    internal EditorProposal Preview(Gen6MapBackend backend, int zone, IReadOnlyCollection<(int X, int Y)> cells, int? sourceZone, Func<RngContext> random)
    {
        int? seed;
        var check = backend.ValidateCatchCells(zone, cells, sourceZone);
        if (!check.Allowed) throw new InvalidOperationException(check.Reason);
        var layout = backend.Layout(zone);
        var byBlock = cells.GroupBy(c => layout.BlockAt(c.X / layout.BlockCells, c.Y / layout.BlockCells))
            .ToDictionary(g => g.Key, g => (IReadOnlyCollection<(int X, int Y)>)g.Select(c => (c.X % layout.BlockCells, c.Y % layout.BlockCells)).ToArray());
        var config = _project.GameConfiguration;
        var files = new List<FileChange>
        {
            Rewrite(BlockArchive, config.GetGARCReference("mapGR"), byBlock.Keys, i => backend.BlockBytes(i), (i, current) => Gen6CatchZones.PaintBlock(current, byBlock[i], backend.CatchFormat)),
        };
        bool newTable = !backend.HasEncounterTable(zone);
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        var changes = new List<BatchChange>
        {
            new(zone, $"Zona {zone:000}", "Casillas con encuentros", $"{backend.EncounterCells(zone).Count}", $"+{cells.Count} (bloques {string.Join(", ", byBlock.Keys.Order())})", "catch.cells"),
        };
        // X/Y: the grass the painted cells read, repaired when it is missing or its header disabled.
        var own = newTable ? Gen6CatchZones.NewTableLevels(sourceZone) : null;
        byte[]? baseTable = own is not null ? Gen6CatchZones.EmptyXYTable() : newTable ? backend.EncounterTable(sourceZone!.Value) : backend.EncounterTable(zone);
        Gen6CatchZones.XYGrassRepair? grass = null;
        RngContext? rng = null;
        SessionInputs? inputs = null;
        if (config.XY && baseTable is not null)
        {
            bool draw = Gen6CatchZones.CheckXYGrass(baseTable).State == Gen6CatchZones.XYGrassState.Absent;
            if (draw) rng = random();
            // The pool reads Personal from the session: verified before the draw.
            if (draw) inputs = SessionInputs.Prepare(config, rng, "personal");
            using (rng is null ? null : OperationSeeds.Isolate(rng))
                grass = Gen6CatchZones.RepairXYGrass(baseTable, draw ? GrassPool(config) : [], new Random(rng?.Seed32 ?? 0), own);
        }
        if (grass?.LevelSource is null) rng = null;
        seed = rng?.Seed32;
        if (newTable)
        {
            int source = sourceZone!.Value;
            byte[] table = grass?.Table ?? baseTable ?? throw new InvalidOperationException("La zona de origen no tiene tabla.");
            if (config.ORAS)
            {
                // The zone and the «EN» copy of every table are members of the same archive: one rewrite, one history entry.
                int shared = backend.SharedTablesMember;
                files.Add(Rewrite(ZoneArchive, config.GetGARCReference("encdata"), [zone, shared], i => i == shared ? backend.SharedTables : backend.ZoneBytes(i),
                    (i, current) => i == shared ? Gen6CatchZones.AddSharedTable(current, backend.SharedZoneCount, zone, table) : Gen6CatchZones.AddTable(current, table, backend.CatchFormat)));
            }
            else files.Add(Rewrite(ZoneArchive, config.GetGARCReference("encdata"), [zone], i => backend.ZoneBytes(i), (_, current) => Gen6CatchZones.AddTable(current, table, backend.CatchFormat)));
            changes.Add(new BatchChange(zone, $"Zona {zone:000}", "Tabla de encuentros", "—", own is null ? $"copia de la zona {source:000}" : "nueva", "catch.table"));
        }
        else if (grass is not null)
            files.Add(Rewrite(ZoneArchive, config.GetGARCReference("encdata"), [zone], i => backend.ZoneBytes(i), (_, current) => Gen6CatchZones.ReplaceXYTable(current, grass.Table)));
        if (grass is not null)
        {
            if (grass.LevelSource is not null)
                changes.Add(new BatchChange(zone, $"Zona {zone:000}", "Hierba normal", "vacía (ruta sin encuentros de hierba normal)",
                    $"randomizada: {GrassSummary(grass.Table)} · semilla {seed!.Value.ToString(inv)}", "catch.grass"));
            if (grass.HeaderAfter != grass.HeaderBefore)
                changes.Add(new BatchChange(zone, $"Zona {zone:000}", "Cabecera de hierba normal", $"0x{grass.HeaderBefore:X2} (deshabilitada)", $"0x{grass.HeaderAfter:X2}", "catch.grass-header"));
        }
        var parameters = new Dictionary<string, string>
        {
            { "ActionId", ActionId }, { "Game", config.XY ? "XY" : "ORAS" }, { "Zone", zone.ToString(inv) }, { "Cells", cells.Count.ToString(inv) },
            { "Blocks", string.Join(",", byBlock.Keys.Order().Select(b => b.ToString(inv))) },
            { "Value", "0x" + backend.CatchFormat.EncounterGrass.ToString("X8", inv) },
            { "TableSource", own is not null ? NewTable : newTable ? sourceZone!.Value.ToString(inv) : "existing" }, { "Gameplay", "not tested" },
        };
        var details = new System.Text.Json.Nodes.JsonObject { ["CellList"] = HistoryRecords.Cells(cells) };
        if (grass is not null)
        {
            // Only when something was repaired: catch zones over valid grass keep the parameters they always had.
            parameters["Grass"] = grass.LevelSource is null ? "header-enabled" : "generated";
            parameters["GrassHeader"] = $"0x{grass.HeaderBefore:X2}->0x{grass.HeaderAfter:X2}";
            if (grass.LevelSource is not null)
            {
                parameters["GrassSeed"] = seed!.Value.ToString(inv);
                parameters["GrassLevels"] = grass.LevelSource;
                parameters["GrassFilter"] = GrassFilter;
                details["GrassSlots"] = new System.Text.Json.Nodes.JsonArray(Enumerable.Range(0, Gen6CatchZones.XYGrassSlots)
                    .Select(i => Gen6CatchZones.XYSlot(grass.Table, i)).Select(s => (System.Text.Json.Nodes.JsonNode)HistoryCapture.Numbers([s.Species, s.Min, s.Max])).ToArray());
            }
        }
        var preconditions = byBlock.Keys.Order().Select(b => HistoryRecords.Member(_project.History.ProjectRoot, BlockArchive, b, backend.BlockBytes(b)!)).ToList();
        preconditions.Add(HistoryRecords.Member(_project.History.ProjectRoot, ZoneArchive, zone, backend.ZoneBytes(zone)!));
        if (newTable && own is null)
        {
            preconditions.Add(HistoryRecords.Member(_project.History.ProjectRoot, ZoneArchive, sourceZone!.Value, backend.ZoneBytes(sourceZone!.Value)!));
            if (config.ORAS) preconditions.Add(HistoryRecords.Member(_project.History.ProjectRoot, ZoneArchive, backend.SharedTablesMember, backend.SharedTables!));
        }
        var capture = HistoryRecords.Map("map.catch-zone", parameters, preconditions, details);
        // The drawn grass depends on its seed and on the species of the session (Personal).
        if (rng is not null) capture = inputs!.Credit(capture with { Rng = rng, Potential = "seeded", Reason = HistoryCapture.SessionTables });
        string action = $"Zona de captura en la zona {zone:000} ({cells.Count} casillas)" + (grass is null ? "" : grass.LevelSource is null ? " · cabecera de hierba habilitada" : " · hierba normal randomizada");
        return new EditorProposal(_owner, action, 0, [.. files], [.. changes], parameters) { Capture = capture };
    }

    /// <summary>Species filter of the generated grass: the encounter editor's defaults for X/Y (generations 1–6, no legendaries, form 0).</summary>
    internal const string GrassFilter = "G1-G6;Legends=0;Events=0;Form=0";

    private static int[] GrassPool(GameConfig config)
    {
        var picker = new pk3DS.Core.Randomizers.SpeciesRandomizer(config) { G1 = true, G2 = true, G3 = true, G4 = true, G5 = true, G6 = true, G7 = false, L = false, E = false, rBST = false };
        return picker.GetAllowedSpeciesPool().Where(s => s >= 1 && s <= config.MaxSpeciesID && s <= Gen6CatchZones.XYMaxSpecies && s < config.Personal.Table.Length).Distinct().Order().ToArray();
    }

    private static string GrassSummary(byte[] table) => string.Join(", ", Enumerable.Range(0, Gen6CatchZones.XYGrassSlots)
        .Select(i => Gen6CatchZones.XYSlot(table, i)).Select(s => $"#{s.Species} Nv.{s.Min}–{s.Max}"));

    /// <summary>
    /// Reads an archive, checks every member to change is the one the editor read, applies <paramref name="edit"/>
    /// to the decompressed member, recompresses it (checked to round-trip) and rebuilds the archive, checking
    /// that every other member is unchanged.
    /// </summary>
    private static FileChange Rewrite(string path, GARCReference reference, IEnumerable<int> members, Func<int, byte[]?> shown, Func<int, byte[], byte[]> edit)
    {
        byte[] source = File.ReadAllBytes(path);
        byte[][] records = new GARC.MemGARC(source).Files;
        var original = (byte[][])records.Clone();
        var changed = members.ToHashSet();
        foreach (int i in changed)
        {
            if (i < 0 || i >= records.Length) throw new InvalidDataException($"El miembro {i} no existe en {Path.GetFileName(path)}.");
            byte[] raw = records[i];
            bool compressed = raw.Length > 0 && raw[0] == 0x11;
            byte[] current = compressed ? Decompress(raw) : raw;
            if (shown(i) is not { } expected || !current.AsSpan().SequenceEqual(expected))
                throw new InvalidDataException("El archivo no coincide con lo que muestra el editor. Vuelve a abrir el editor.");
            byte[] edited = edit(i, current);
            byte[] encoded = edited;
            if (compressed)
            {
                encoded = GameCatchZoneService.Compress(edited);
                if (!Decompress(encoded).AsSpan().SequenceEqual(edited)) throw new InvalidDataException("La recompresión no es reversible. No se guardó nada.");
            }
            records[i] = encoded;
        }
        byte[] output = GarcTransaction.Build(source, reference, records, preserveRecordSize: false);
        var reread = new GARC.MemGARC(output).Files;
        if (reread.Length != original.Length) throw new InvalidDataException("La reconstrucción cambió el número de miembros. No se guardó nada.");
        for (int i = 0; i < reread.Length; i++)
            if (!changed.Contains(i) && !reread[i].AsSpan().SequenceEqual(original[i])) throw new InvalidDataException("La reconstrucción cambió otro miembro. No se guardó nada.");
        return new FileChange(path, source, output);
    }

    internal void Apply(EditorProposal proposal)
    {
        if (proposal.Owner != _owner) throw new InvalidOperationException("La propuesta pertenece a otro editor.");
        foreach (var file in proposal.Files) GarcTransaction.ReadUnchanged(file.Path, file.Fingerprint);
        _project.History.Commit(proposal.Files, Module, proposal.Action, proposal.Changes, proposal.Parameters,
            operation: HistoryCapture.Describe(_project.History.ProjectRoot, proposal.Capture, proposal.Files));
    }

    private static byte[] Decompress(byte[] raw)
    {
        using var output = new MemoryStream();
        LZSS.Decompress(new MemoryStream(raw), raw.Length, output);
        return output.ToArray();
    }
}
