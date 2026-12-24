using System.IO;
using pk3DS.Core;
using pk3DS.Core.CTR;
using pk3DS.Core.Maps.Gen6;
using ThreeDS.Progressive.Services;
using static pk3DS.Core.Maps.Gen6.Gen6CatchZones;

/// <summary>
/// X/Y catch zones over tables without normal grass (HOTFIX-01): only the grass group is generated or its header
/// byte enabled; valid grass and every other group stay byte for byte. Synthetic tables, plus the service through
/// the project history on a synthetic X/Y project.
/// </summary>
internal static class Map3dsCatchGrassChecks
{
    private const int GrassEnd = XYHeaderSize + (XYGrassSlots * 4);

    /// <summary>X/Y table: header byte 0, optional grass, group 1 (12 slots, levels 20–25), surf and opaque header bytes.</summary>
    internal static byte[] Table(byte header0, bool grass, bool land = true, bool surf = true)
    {
        var t = new byte[Gen6CatchFormat.XY.TableSize];
        t[0] = header0; t[5] = surf ? (byte)9 : (byte)0; t[7] = t[8] = t[9] = 0x32; t[12] = 0xAB; t[15] = 0xCD;
        void Slot(int i, int species, int min, int max) { int at = XYHeaderSize + (i * 4); t[at] = (byte)species; t[at + 1] = (byte)(species >> 8); t[at + 2] = (byte)min; t[at + 3] = (byte)max; }
        if (grass) for (int i = 0; i < XYGrassSlots; i++) Slot(i, 10 + i, 2, 4);
        if (land) { t[1] = 2; for (int i = 0; i < XYGrassSlots; i++) Slot(12 + i, 300 + i, 20 + (i % 3), 23 + (i % 3)); }
        if (surf) for (int i = 0; i < 5; i++) Slot(60 + i, 400 + i, 30, 35);
        return t;
    }

    private static bool OnlyGrassChanged(byte[] before, byte[] after, bool header) =>
        before.Length == after.Length && Enumerable.Range(0, before.Length).All(i => before[i] == after[i] || (i == 0 && header) || (i >= XYHeaderSize && i < GrassEnd));

    internal static void Run(Action<bool, string> check)
    {
        int[] pool = Enumerable.Range(1, 721).ToArray();
        // States.
        check(CheckXYGrass(Table(1, true)).State == XYGrassState.Valid && CheckXYGrass(Table(0, true)).State == XYGrassState.HeaderDisabled
            && CheckXYGrass(Table(0, false)).State == XYGrassState.Absent && CheckXYGrass(Table(1, false)).State == XYGrassState.Absent, "CatchGrass_StatesFromSlotsAndHeader");
        var partial = Table(1, true); partial[XYHeaderSize + 4] = partial[XYHeaderSize + 5] = 0;
        var outOfRange = Table(1, true); outOfRange[XYHeaderSize + 3] = 1;
        var badSpecies = Table(1, true); badSpecies[XYHeaderSize] = 0xFF; badSpecies[XYHeaderSize + 1] = 0x03;
        check(CheckXYGrass(partial) is { State: XYGrassState.Conflict } p && p.Reason.Contains("11 de 12") && CheckXYGrass(outOfRange).State == XYGrassState.Conflict
            && CheckXYGrass(badSpecies).State == XYGrassState.Conflict && CheckXYGrass(new byte[0x104]).State == XYGrassState.Conflict, "CatchGrass_PartialOrInvalidGrassIsAConflict");
        bool refused = false;
        try { RepairXYGrass(partial, pool, new Random(1)); } catch (InvalidOperationException) { refused = true; }
        check(refused, "CatchGrass_ConflictIsNeverRepaired");

        // Valid grass: nothing to do.
        check(RepairXYGrass(Table(1, true), pool, new Random(1)) is null && RepairXYGrass(Table(6, true, land: false), pool, new Random(1)) is null, "CatchGrass_ValidGrassIsKept");

        // Disabled header: byte 0 only.
        var disabled = Table(0, true);
        var enabled = RepairXYGrass(disabled, pool, new Random(1))!;
        check(enabled.Before == XYGrassState.HeaderDisabled && enabled.LevelSource is null && enabled.HeaderBefore == 0 && enabled.HeaderAfter == XYGrassEnabled
            && enabled.Table[0] == XYGrassEnabled && enabled.Table.AsSpan(1).SequenceEqual(disabled.AsSpan(1)), "CatchGrass_DisabledHeaderOnlyEnablesByteZero");

        // Absent grass: 12 generated slots, levels per slot from group 1, everything else byte for byte.
        var empty = Table(0, false);
        var generated = RepairXYGrass(empty, pool, new Random(42))!;
        var slots = Enumerable.Range(0, XYGrassSlots).Select(i => XYSlot(generated.Table, i)).ToArray();
        check(generated.Before == XYGrassState.Absent && generated.LevelSource == "group:1" && generated.Table[0] == XYGrassEnabled
            && slots.All(s => s.Species is >= 1 and <= 721 && s.Form == 0) && slots.Select((s, i) => (s.Min, s.Max)).SequenceEqual(Enumerable.Range(0, 12).Select(i => (20 + (i % 3), 23 + (i % 3))))
            && OnlyGrassChanged(empty, generated.Table, header: true) && CheckXYGrass(generated.Table).State == XYGrassState.Valid, "CatchGrass_AbsentGrassIsGeneratedAlone");
        check(RepairXYGrass(empty, pool, new Random(42))!.Table.AsSpan().SequenceEqual(generated.Table) && !RepairXYGrass(empty, pool, new Random(43))!.Table.AsSpan().SequenceEqual(generated.Table),
            "CatchGrass_SameSeedSameGrass");
        var keepHeader = RepairXYGrass(Table(6, false), pool, new Random(42))!;
        check(keepHeader.HeaderBefore == 6 && keepHeader.HeaderAfter == 6 && OnlyGrassChanged(Table(6, false), keepHeader.Table, header: false), "CatchGrass_EnabledHeaderIsNotRewritten");
        var surfOnly = RepairXYGrass(Table(0, false, land: false), pool, new Random(7))!;
        check(surfOnly.LevelSource == "table-range" && Enumerable.Range(0, 12).All(i => XYSlot(surfOnly.Table, i) is { Min: 30, Max: 35 }), "CatchGrass_LevelsFromTheTableRangeWithoutLand");
        refused = false;
        try { RepairXYGrass(Table(0, false, land: false, surf: false), pool, new Random(1)); } catch (InvalidOperationException) { refused = true; }
        check(refused && XYGrassLevels(Table(0, false, land: false, surf: false)) is null, "CatchGrass_NoLevelsNoGrass");
        refused = false;
        try { RepairXYGrass(empty, [0, 5], new Random(1)); } catch (ArgumentException) { refused = true; }
        check(refused, "CatchGrass_InvalidPoolIsRefused");

        // A table of its own: the empty table of the game, 12 grass slots with the levels given and nothing else.
        var own = RepairXYGrass(EmptyXYTable(), pool, new Random(42), (3, 5))!;
        check(own.LevelSource == "range:3-5" && own.Table[0] == XYGrassEnabled && Enumerable.Range(0, 12).All(i => XYSlot(own.Table, i) is { Species: >= 1, Form: 0, Min: 3, Max: 5 })
            && Enumerable.Range(12, 82).All(i => XYSlot(own.Table, i) is { Species: 0, Form: 0, Min: 1, Max: 1 }) && own.Table.AsSpan(1, XYHeaderSize - 1).IndexOfAnyExcept((byte)0) < 0, "CatchGrass_NewTableHasOnlyItsGrass");
        check(NewTableLevels(NewTable(3, 5)) == (3, 5) && NewTableLevels(NewTable(100, 100)) == (100, 100) && NewTableLevels(0) is null && NewTableLevels(null) is null && NewTableLevels(-1) is null
            && NewTableLevels(-5003) is null, "CatchGrass_NewTableSourceCarriesValidLevels");

        // Zone pack: only the table bytes change.
        var zone = Map3dsCatchZoneChecks.Zone(0, [new(12, 12)], empty);
        var replaced = ReplaceXYTable(zone, generated.Table);
        var before = new Gen6Zone(zone).Pack; var after = new Gen6Zone(replaced).Pack;
        check(replaced.Length == zone.Length && Enumerable.Range(0, 3).All(i => before.Part(i).SequenceEqual(after.Part(i))) && after.Part(TablePart).SequenceEqual(generated.Table), "CatchGrass_ReplaceTableKeepsTheOtherParts");

        // What the editor checks before previewing.
        var d = Map3dsCatchZoneChecks.Data();
        byte[][] Zones(byte[] table) => [Map3dsCatchZoneChecks.Zone(0, [new(12, 12)], table), d.Zones[1], d.Zones[2]];
        var noGrass = Map3dsCatchZoneChecks.Backend((Zones(empty), d.Matrices, d.Blocks));
        check(noGrass.ValidateCatchCells(1, [(32, 2)], 0) is { Allowed: true } a && a.Reason.Contains("Se randomizará solo ese apartado")
            && noGrass.ValidateCatchCells(0, [(10, 10)], null) is { Allowed: true } e && e.Reason.Contains("Se randomizará"), "CatchGrass_CheckAnnouncesTheGeneration");
        check(Map3dsCatchZoneChecks.Backend((Zones(disabled), d.Matrices, d.Blocks)).ValidateCatchCells(0, [(10, 10)], null).Reason.Contains("cabecera está deshabilitada")
            && !Map3dsCatchZoneChecks.Backend((Zones(partial), d.Matrices, d.Blocks)).ValidateCatchCells(1, [(32, 2)], 0).Allowed
            && !Map3dsCatchZoneChecks.Backend((Zones(Table(0, false, false, false)), d.Matrices, d.Blocks)).ValidateCatchCells(0, [(10, 10)], null).Allowed, "CatchGrass_CheckRefusesConflictsAndMissingLevels");

        check(noGrass.ValidateCatchCells(1, [(32, 2)], NewTable(3, 5)) is { Allowed: true } fresh && fresh.Reason.Contains("sin copiar ninguna zona") && !noGrass.ValidateCatchCells(1, [(32, 2)], -1).Allowed,
            "CatchGrass_CheckAnnouncesTheNewTable");

        RunService(check);
    }

    /// <summary>The service on a synthetic X/Y project: proposal, history, undo and replay of the recorded seed.</summary>
    private static void RunService(Action<bool, string> check)
    {
        var d = Map3dsCatchZoneChecks.Data();
        byte[] empty = Table(0, false);
        using (var f = new Fixture(GameVersion.XY))
        {
            var service = new Map3dsCatchZoneService(f.Session);
            byte[][] zones = [Map3dsCatchZoneChecks.Zone(0, [new(12, 12)], empty), d.Zones[1], d.Zones[2]];
            f.WriteGarc(service.ZoneArchive, zones, f.Game.GetGARCReference("encdata"));
            f.WriteGarc(service.BlockArchive, d.Blocks, f.Game.GetGARCReference("mapGR"));
            byte[] zoneFile = File.ReadAllBytes(service.ZoneArchive), blockFile = File.ReadAllBytes(service.BlockArchive);
            var backend = Map3dsCatchZoneChecks.Backend((zones, d.Matrices, d.Blocks));

            // Missing table: copy of zone 0 with only its grass generated.
            var first = service.Preview(backend, 1, [(32, 2)], 0, seed: 1234);
            var again = service.Preview(backend, 1, [(32, 2)], 0, seed: 1234);
            byte[] Proposed(ThreeDS.Progressive.Models.EditorProposal p, string path) => p.Files.Single(x => x.Path == path).Proposed();
            byte[][] Members(byte[] garc) => new GARC.MemGARC(garc).Files;
            var written = Members(Proposed(first, service.ZoneArchive));
            byte[] newTable = Table(new Gen6Zone(written[1]))!;
            check(first.Files.Count == 2 && Proposed(first, service.ZoneArchive).AsSpan().SequenceEqual(Proposed(again, service.ZoneArchive))
                && OnlyGrassChanged(empty, newTable, header: true) && CheckXYGrass(newTable).State == XYGrassState.Valid
                && written[0].AsSpan().SequenceEqual(zones[0]) && written[2].AsSpan().SequenceEqual(zones[2]), "CatchGrassService_MissingTableGetsOnlyGrassGenerated");
            check(first.Parameters["Grass"] == "generated" && first.Parameters["GrassSeed"] == "1234" && first.Parameters["GrassLevels"] == "group:1" && first.Parameters["GrassHeader"] == "0x00->0x01"
                && first.Parameters["TableSource"] == "0" && first.Changes.Any(c => c.Key == "catch.grass") && first.Changes.Any(c => c.Key == "catch.grass-header")
                && first.Capture!.Rng is not null && first.Capture.Potential == "seeded" && first.Capture.Config["GrassSlots"]!.AsArray().Count == 12, "CatchGrassService_ProposalShowsAndRecordsTheGrass");
            var random = service.Preview(backend, 1, [(32, 2)], 0);
            check(random.Parameters.TryGetValue("GrassSeed", out var drawn) && int.TryParse(drawn, out _) && File.ReadAllBytes(service.ZoneArchive).AsSpan().SequenceEqual(zoneFile), "CatchGrassService_PreviewDrawsASeedAndWritesNothing");

            service.Apply(first);
            var entry = f.Session.History.Read().Entries[^1];
            var op = f.Session.History.ReadExtended().Effective().Last().Operation;
            check(entry.Parameters!["GrassSeed"] == "1234" && op.Type == "map.catch-zone" && op.Rng?.Seed32 == 1234 && op.Config["Parameters"]!["GrassFilter"]!.GetValue<string>() == Map3dsCatchZoneService.GrassFilter
                && op.Dependencies.Any(r => r.Ref == Path.GetRelativePath(f.Root, f.PersonalPath).Replace('\\', '/')),
                "CatchGrassService_HistoryKeepsSeedFilterAndPersonal");
            byte[] applied = File.ReadAllBytes(service.ZoneArchive);
            check(applied.AsSpan().SequenceEqual(Proposed(first, service.ZoneArchive)), "CatchGrassService_ApplyWritesThePreviewedBytes");

            // Undo restores both archives; the recorded seed rebuilds the same result.
            RestorePoints.Undo(f.Session.History, f.Root, entry.Id);
            check(File.ReadAllBytes(service.ZoneArchive).AsSpan().SequenceEqual(zoneFile) && File.ReadAllBytes(service.BlockArchive).AsSpan().SequenceEqual(blockFile), "CatchGrassService_UndoRestoresBothArchives");
            var replay = new Map3dsCatchZoneService(f.Session).Preview(backend, 1, [(32, 2)], 0, seed: int.Parse(entry.Parameters["GrassSeed"]));
            check(Proposed(replay, service.ZoneArchive).AsSpan().SequenceEqual(applied), "CatchGrassService_RecordedSeedReproducesTheTable");

            // Existing table without grass: repaired in place, nothing else of the zone changes.
            var own = service.Preview(backend, 0, [(10, 10)], null, seed: 99);
            var ownZones = Members(Proposed(own, service.ZoneArchive));
            check(own.Parameters["TableSource"] == "existing" && own.Parameters["Grass"] == "generated" && OnlyGrassChanged(empty, Table(new Gen6Zone(ownZones[0]))!, header: true)
                && ownZones[0].Length == zones[0].Length && ownZones[1].AsSpan().SequenceEqual(zones[1]), "CatchGrassService_ExistingTableGetsOnlyGrass");
        }
        using (var f = new Fixture(GameVersion.XY))
        {
            // The real editor flow (Map3dsMover.For): Previsualizar → Guardar writes the frozen draw; anything else is refused.
            var service = new Map3dsCatchZoneService(f.Session);
            byte[][] zones = [Map3dsCatchZoneChecks.Zone(0, [new(12, 12)], empty), d.Zones[1], d.Zones[2]];
            f.WriteGarc(service.ZoneArchive, zones, f.Game.GetGARCReference("encdata"));
            f.WriteGarc(service.BlockArchive, d.Blocks, f.Game.GetGARCReference("mapGR"));
            byte[] zoneFile = File.ReadAllBytes(service.ZoneArchive), blockFile = File.ReadAllBytes(service.BlockArchive);
            bool Untouched() => File.ReadAllBytes(service.ZoneArchive).AsSpan().SequenceEqual(zoneFile) && File.ReadAllBytes(service.BlockArchive).AsSpan().SequenceEqual(blockFile);
            bool Refused(Action save) { try { save(); return false; } catch (InvalidOperationException ex) { return ex.Message.Contains("vuelve a previsualizar", StringComparison.Ordinal); } }
            var mover = ThreeDS.Progressive.Map3dsMover.For(f.Session)!;
            var backend = Map3dsCatchZoneChecks.Backend((zones, d.Matrices, d.Blocks));
            (int X, int Y)[] cells = [(32, 2), (33, 2)];
            int entries = f.Session.History.Read().Entries.Count;
            check(Refused(() => mover.PaintCatch(backend, 1, cells, 0)) && Untouched(), "CatchGrassFlow_SaveWithoutPreviewIsRefused");
            string shown = mover.PreviewCatch(backend, 1, cells, 0)!;
            check(shown.Contains("Hierba normal") && shown.Contains("semilla") && Untouched(), "CatchGrassFlow_PreviewShowsTheDrawAndWritesNothing");
            check(Refused(() => mover.PaintCatch(backend, 1, [(32, 2)], 0)) && Untouched(), "CatchGrassFlow_OtherCellsInvalidateThePreview");
            check(Refused(() => mover.PaintCatch(backend, 1, cells, 0)) && Untouched(), "CatchGrassFlow_RefusedSaveConsumesThePreview");
            mover.PreviewCatch(backend, 1, cells, 0);
            check(Refused(() => mover.PaintCatch(Map3dsCatchZoneChecks.Backend((zones, d.Matrices, d.Blocks)), 1, cells, 0)) && Untouched(), "CatchGrassFlow_AnotherAdapterInvalidatesThePreview");
            shown = mover.PreviewCatch(backend, 1, [(33, 2), (32, 2)], 0)!;
            string seed = new string(shown[(shown.IndexOf("semilla ", StringComparison.Ordinal) + 8)..].TakeWhile(char.IsDigit).ToArray());
            byte[] expected = service.Preview(backend, 1, cells, 0, seed: int.Parse(seed)).Files.Single(x => x.Path == service.ZoneArchive).Proposed();
            mover.PaintCatch(backend, 1, cells, 0);
            var entry = f.Session.History.Read().Entries[^1];
            check(f.Session.History.Read().Entries.Count == entries + 1 && entry.Parameters!["GrassSeed"] == seed && File.ReadAllBytes(service.ZoneArchive).AsSpan().SequenceEqual(expected),
                "CatchGrassFlow_SaveWritesExactlyThePreviewedDraw");
            check(Refused(() => mover.PaintCatch(backend, 1, cells, 0)) && f.Session.History.Read().Entries.Count == entries + 1, "CatchGrassFlow_APreviewIsSavedOnlyOnce");
            byte[] written = File.ReadAllBytes(service.ZoneArchive);
            var stale = Map3dsCatchZoneChecks.Backend((zones, d.Matrices, d.Blocks));
            bool staleRefused = false;
            try { mover.PreviewCatch(stale, 0, [(10, 10)], null); mover.PaintCatch(stale, 0, [(10, 10)], null); }
            catch (Exception ex) when (ex is InvalidOperationException or InvalidDataException) { staleRefused = true; }
            check(staleRefused && File.ReadAllBytes(service.ZoneArchive).AsSpan().SequenceEqual(written), "CatchGrassFlow_PreviewOverStaleFilesIsNotSaved");
        }
        using (var f = new Fixture(GameVersion.XY))
        {
            var service = new Map3dsCatchZoneService(f.Session);
            foreach (var (table, label) in new[] { (Table(0, true), "disabled"), (Table(1, true), "valid") })
            {
                byte[][] zones = [Map3dsCatchZoneChecks.Zone(0, [new(12, 12)], table), d.Zones[1], d.Zones[2]];
                f.WriteGarc(service.ZoneArchive, zones, f.Game.GetGARCReference("encdata"));
                f.WriteGarc(service.BlockArchive, d.Blocks, f.Game.GetGARCReference("mapGR"));
                var backend = Map3dsCatchZoneChecks.Backend((zones, d.Matrices, d.Blocks));
                var p = service.Preview(backend, 0, [(10, 10)], null, seed: 5);
                if (label == "disabled")
                {
                    var t = Table(new Gen6Zone(new GARC.MemGARC(p.Files.Single(x => x.Path == service.ZoneArchive).Proposed()).Files[0]))!;
                    check(p.Parameters["Grass"] == "header-enabled" && !p.Parameters.ContainsKey("GrassSeed") && p.Capture!.Rng is null && t[0] == XYGrassEnabled && t.AsSpan(1).SequenceEqual(table.AsSpan(1)),
                        "CatchGrassService_DisabledHeaderEnabledWithoutDraw");
                }
                else check(p.Files.Count == 1 && !p.Parameters.ContainsKey("Grass") && p.Capture!.Rng is null, "CatchGrassService_ValidGrassWritesOnlyTheCells");
            }
        }
    }

    private static byte[]? Table(Gen6Zone zone) => zone.Pack.Count > TablePart && zone.Pack.Length(TablePart) > 0 ? zone.Pack.Part(TablePart).ToArray() : null;
}
