using System.IO;
using System.Text.RegularExpressions;
using pk3DS.Core;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

/// <summary>
/// INTEG-CRO-04. Preventive CRO/CRR integrity of the editors that write CROs: Gen6 static encounters (DllField.cro and
/// DllPoke3Select.cro), Gen7 shops and USUM tutors (Shop.cro). The same engine as HOTFIX-03: new operations keep every inline
/// hash and static.crr correct in the same transaction or are refused before writing; recipes recorded before replay as legacy.
/// </summary>
internal static class CroEditorIntegrityChecks
{
    private const string K = CroPreventiveIntegrity.Key;

    /// <summary>A temporary project with the RomFS CROs and static.crr of an extraction (and its code.bin and texts for Gen7). The source is only read.</summary>
    private sealed class Project : IDisposable
    {
        internal readonly Fixture F;
        internal readonly string Crr;
        internal Project(GameVersion version, string? romfs, string? exefs = null, Action<Fixture>? synthetic = null)
        {
            F = new Fixture(version);
            if (romfs is null)
            {
                synthetic!(F);
                // Another module of the inventory, which static.crr credits too.
                var other = Enumerable.Range(0, 0x400).Select(i => (byte)(i * 13)).ToArray(); "CRO0"u8.CopyTo(other.AsSpan(0x80)); SyntheticCrr.Regions(other, 0x200);
                File.WriteAllBytes(Path.Combine(F.Game.RomFS, "Other.cro"), other); SyntheticCrr.Credit(F.Game.RomFS);
            }
            else if (version is GameVersion.XY or GameVersion.ORAS)
            {
                foreach (string cro in Directory.GetFiles(romfs, "*.cro")) File.Copy(cro, Path.Combine(F.Game.RomFS, Path.GetFileName(cro)), true);
                Directory.CreateDirectory(Path.Combine(F.Game.RomFS, ".crr")); File.Copy(Path.Combine(romfs, ".crr", "static.crr"), Path.Combine(F.Game.RomFS, ".crr", "static.crr"), true);
            }
            else
            {
                ModuleChecks.CreateArchives(F); GlobalApplicationChecks.PrepareOpenable(F); SinglePurchaseChecks.CopyModules(F, romfs);
                if (exefs is not null) File.Copy(Path.Combine(exefs, "code.bin"), Path.Combine(F.Game.ExeFS, "code.bin"), true);
            }
            Crr = CroPreventiveIntegrity.CrrPath(F.Game.RomFS);
        }
        internal GameProjectSession S => F.Session;
        internal string At(string name) => Path.Combine(F.Game.RomFS, name);
        internal byte[] Read(string name) => File.ReadAllBytes(At(name));
        internal byte[] C => File.ReadAllBytes(Crr);
        internal Dictionary<string, byte[]> Cros() => Directory.GetFiles(F.Game.RomFS, "*.cro").ToDictionary(n => Path.GetFileName(n), File.ReadAllBytes);
        /// <summary>Every CRO and static.crr as «Integridad CRO/CRR» sees them: true when its rebuild would change nothing.</summary>
        internal bool Complete() => new GameCroIntegrityService(S).Preview(true).Changes.Count == 0;
        internal int Entries => S.History.Read().Entries.Count;
        internal HistoryEntry Last => S.History.Read().Entries[^1];
        internal void Undo(Guid id) => RestorePoints.Undo(S.History, S.ProjectRoot, id);
        public void Dispose() => F.Dispose();
    }

    private static string? Error(Action act)
    {
        try { act(); return null; }
        catch (Exception e) when (e is InvalidDataException or IOException or InvalidOperationException or ArgumentException) { return e.Message; }
    }
    private static bool Same(Dictionary<string, byte[]> a, Dictionary<string, byte[]> b) => a.Count == b.Count && a.All(p => b.TryGetValue(p.Key, out var v) && v.SequenceEqual(p.Value));
    /// <summary>Only the CROs named (and static.crr) differ; every other CRO is byte-identical.</summary>
    private static bool OnlyChanged(Dictionary<string, byte[]> before, Dictionary<string, byte[]> after, params string[] names) =>
        before.Count == after.Count && before.All(p => names.Contains(p.Key) || after[p.Key].SequenceEqual(p.Value));
    /// <summary>The legacy result of a preventive output: same bytes except the inline hash header (0x00–0x7F), which keeps the original one.</summary>
    private static bool LegacyOf(byte[] legacy, byte[] preventive, byte[] original) =>
        legacy.Length == preventive.Length && legacy.AsSpan(0x80).SequenceEqual(preventive.AsSpan(0x80)) && legacy.AsSpan(0, 0x80).SequenceEqual(original.AsSpan(0, 0x80));
    /// <summary>Another CRO changed inside its code region (covered by its inline hashes), as an external tool would leave it.</summary>
    private static byte[] Touch(byte[] cro) { var t = (byte[])cro.Clone(); t[BitConverter.ToInt32(cro, 0xB0) + 0x10] ^= 1; return t; }
    private static bool Refused(string? why) => why is not null && why.Contains("No se modificó ningún archivo") && why.Contains("Integridad CRO/CRR");
    private static string WithoutMarker(string json) => Regex.Replace(json, @",\s*""CroIntegrity"":\s*""preventive""|""CroIntegrity"":\s*""preventive"",\s*", "");
    private static bool Marked(string json) => Regex.IsMatch(json, @"""CroIntegrity"":\s*""preventive""");

    // ---- synthetic (CI) -------------------------------------------------------------------------------------------------

    internal static void Run(Action<bool, string> check)
    {
        using var state = new TestState();
        Engine(check);
        Statics(GameVersion.XY, null, check);
        Statics(GameVersion.ORAS, null, check);
        Marts(GameVersion.SM, null, check);
        Tutors(null, null, check);
    }

    /// <summary>The multi-CRO engine on synthetic CROs: correct, unchanged, legacy and every refusal before writing.</summary>
    private static void Engine(Action<bool, string> check)
    {
        string root = Path.Combine(Path.GetTempPath(), "cro-editors-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            byte[] Cro(byte seed) { var b = Enumerable.Range(0, 0x400).Select(i => (byte)(i * seed)).ToArray(); "CRO0"u8.CopyTo(b.AsSpan(0x80)); SyntheticCrr.Regions(b, 0x200); return b; }
            string a = Path.Combine(root, "A.cro"), b = Path.Combine(root, "B.cro"), c = Path.Combine(root, "C.cro");
            void Reset() { File.WriteAllBytes(a, Cro(3)); File.WriteAllBytes(b, Cro(5)); File.WriteAllBytes(c, Cro(7)); SyntheticCrr.Credit(root); }
            byte[] Edit(string path, int at) { var x = File.ReadAllBytes(path); x[at] ^= 0x5A; return x; }
            byte[] CrrNow() => File.ReadAllBytes(CroPreventiveIntegrity.CrrPath(root));
            Reset();
            byte[] a0 = File.ReadAllBytes(a), b0 = File.ReadAllBytes(b), c0 = File.ReadAllBytes(c), crr0 = CrrNow();
            var both = CroPreventiveIntegrity.Prepare([(a, a0, Edit(a, 0x300)), (b, b0, Edit(b, 0x310))], root, 9, CroIntegrityMode.Preventive);
            byte[] a1 = both.Files[0].Proposed(), b1 = both.Files[1].Proposed(), crr1 = both.Files[2].Proposed();
            check(both.Files.Count == 3 && both.Files[2].Path == CroPreventiveIntegrity.CrrPath(root) && CroIntegrity.Rebuild(a1).SequenceEqual(a1) && CroIntegrity.Rebuild(b1).SequenceEqual(b1)
                && crr1.SequenceEqual(CroIntegrity.RebuildCrr(crr0, [a1, b1, c0])) && a1.AsSpan(0x80).SequenceEqual(Edit(a, 0x300).AsSpan(0x80)), "Engine_TwoCrosAndCrrInOneOutcome");
            check(both.Dependencies.Count == 1 && both.Dependencies[0].Path == Path.GetFullPath(c) && both.Parameters[K] == CroPreventiveIntegrity.Preventive
                && both.Parameters[CroPreventiveIntegrity.InventoryKey] == "3" && both.Changes.Single().Id == 9 && both.Changes[0].Field == "Entradas de A.cro y B.cro", "Engine_DependsOnTheOtherCroOnly");
            check(File.ReadAllBytes(a).SequenceEqual(a0) && File.ReadAllBytes(b).SequenceEqual(b0) && CrrNow().SequenceEqual(crr0), "Engine_PrepareWritesNothing");
            var one = CroPreventiveIntegrity.Prepare([(a, a0, Edit(a, 0x300)), (b, b0, b0)], root, 0, CroIntegrityMode.Preventive);
            check(one.Files.Count == 3 && one.Files[1].Changed == false && one.Dependencies.Select(d => Path.GetFileName(d.Path)).Order().SequenceEqual(["B.cro", "C.cro"]), "Engine_UnchangedCroIsADependency");
            var none = CroPreventiveIntegrity.Prepare([(a, a0, a0)], root, 0, CroIntegrityMode.Preventive);
            check(none.Files.Count == 1 && !none.Files[0].Changed && none.Dependencies.Count == 0 && none.Changes.Count == 0, "Engine_NoChangeWritesNothing");
            var legacy = CroPreventiveIntegrity.Prepare([(a, a0, Edit(a, 0x300)), (b, b0, Edit(b, 0x310))], root, 0, CroIntegrityMode.Legacy);
            check(legacy.Files.Count == 2 && legacy.Files[0].Proposed().SequenceEqual(Edit(a, 0x300)) && legacy.Parameters[K] == CroPreventiveIntegrity.Legacy && legacy.Dependencies.Count == 0, "Engine_LegacyKeepsTheInputBytes");
            // Same inventory, single CRO: the HOTFIX-03 entry point gives the same outcome.
            var single = CroPreventiveIntegrity.Prepare(a, root, a0, Edit(a, 0x300), 4);
            var many = CroPreventiveIntegrity.Prepare([(a, a0, Edit(a, 0x300))], root, 4, CroIntegrityMode.Preventive);
            check(single.Files.Select(f => f.Path + Convert.ToHexString(f.Proposed())).SequenceEqual(many.Files.Select(f => f.Path + Convert.ToHexString(f.Proposed())))
                && single.Summary == many.Summary && single.Changes[0].Field == "Entrada de A.cro", "Engine_SingleCroMatchesHotfix03");
            // Refusals, nothing written.
            File.WriteAllBytes(c, Edit(c, 0x320));
            check(Refused(Error(() => CroPreventiveIntegrity.Prepare([(a, a0, Edit(a, 0x300))], root, 0, CroIntegrityMode.Preventive))), "Engine_RefusesStaleOtherCro");
            Reset();
            File.WriteAllBytes(b, Edit(b, 0x200)); // B's data changed after it was credited: its inline hashes are stale
            check(Refused(Error(() => CroPreventiveIntegrity.Prepare([(a, File.ReadAllBytes(a), Edit(a, 0x300)), (b, File.ReadAllBytes(b), Edit(b, 0x310))], root, 0, CroIntegrityMode.Preventive))), "Engine_RefusesStaleWrittenCro");
            Reset();
            File.Delete(CroPreventiveIntegrity.CrrPath(root));
            check(Refused(Error(() => CroPreventiveIntegrity.Prepare([(a, a0, Edit(a, 0x300))], root, 0, CroIntegrityMode.Preventive))), "Engine_RefusesMissingCrr");
            Reset();
            File.WriteAllBytes(Path.Combine(root, "D.cro"), Cro(11));
            check(Refused(Error(() => CroPreventiveIntegrity.Prepare([(a, a0, Edit(a, 0x300))], root, 0, CroIntegrityMode.Preventive))), "Engine_RefusesIncompatibleInventory");
            File.Delete(Path.Combine(root, "D.cro"));
            byte[] crrStale = CrrNow(); crrStale[^1] ^= 1; File.WriteAllBytes(CroPreventiveIntegrity.CrrPath(root), crrStale);
            check(Refused(Error(() => CroPreventiveIntegrity.Prepare([(a, a0, Edit(a, 0x300))], root, 0, CroIntegrityMode.Preventive))), "Engine_RefusesInconsistentCrr");
            Reset();
            check(Error(() => CroPreventiveIntegrity.Prepare([(a, a0, Edit(a, 0x300)), (a, a0, Edit(a, 0x310))], root, 0, CroIntegrityMode.Preventive)) is { } twice && twice.Contains("dos veces"), "Engine_RefusesTheSameCroTwice");
            // Apply-time verification of the inventory.
            var outcome = CroPreventiveIntegrity.Prepare([(a, a0, Edit(a, 0x300)), (b, b0, Edit(b, 0x310))], root, 0, CroIntegrityMode.Preventive);
            CroPreventiveIntegrity.Verify([a, b], outcome.Parameters, outcome.Dependencies);
            File.WriteAllBytes(Path.Combine(root, "E.cro"), Cro(13));
            check(Error(() => CroPreventiveIntegrity.Verify([a, b], outcome.Parameters, outcome.Dependencies)) is { } moved && moved.Contains("Cambió la lista"), "Engine_VerifyRejectsAnotherInventory");
        }
        finally { Directory.Delete(root, true); }
    }

    // ---- Gen6 static encounters -----------------------------------------------------------------------------------------

    private static void Statics(GameVersion version, string? romfs, Action<bool, string> check)
    {
        string tag = version + (romfs is null ? "_Synthetic" : "_Real") + "_";
        Project New() => new(version, romfs, synthetic: HistoryCaptureChecks.SetupStatics6);
        const string field = "DllField.cro", selector = "DllPoke3Select.cro";
        using var p = New();
        var cros0 = p.Cros(); byte[] crr0 = p.C;
        check(p.Complete(), tag + "Statics_CleanStart");
        var editor = new GameStaticEncounter6Service(p.S);
        int starter = editor.Entries.First(e => editor.SectionOf(e.Id) == "Iniciales").Id, fixedEncounter = editor.Entries.First(e => editor.SectionOf(e.Id) == "Estáticos").Id;
        // Manual edit of a static encounter: DllField.cro and static.crr only.
        var values = EditorValues.Flatten(editor.Read(fixedEncounter)); values["Level"] = values["Level"] == 50 ? 51 : 50;
        editor.Save(fixedEncounter, values);
        var edit = p.Last;
        check(p.Complete() && OnlyChanged(cros0, p.Cros(), field) && !p.C.SequenceEqual(crr0) && edit.Files.Count == 2, tag + "Statics_EditKeepsIntegrity");
        check(edit.Parameters[K] == CroPreventiveIntegrity.Preventive && edit.Parameters["ManualOperation"].Contains("\"CroIntegrity\":\"preventive\""), tag + "Statics_EditMarksHistoryAndRecipe");
        // A starter: both CROs in the same transaction.
        values = EditorValues.Flatten(editor.Read(starter)); values["Species"] = values["Species"] == 25 ? 26 : 25;
        var cros1 = p.Cros(); byte[] crr1 = p.C;
        editor.Save(starter, values);
        var starterEntry = p.Last;
        check(p.Complete() && OnlyChanged(cros1, p.Cros(), field, selector) && !p.Read(selector).SequenceEqual(cros1[selector]) && starterEntry.Files.Count == 3, tag + "Statics_StarterWritesBothCrosAndCrr");
        // A request that changes nothing writes nothing.
        int entries = p.Entries; var cros2 = p.Cros(); byte[] crr2 = p.C;
        editor.Save(starter, values);
        check(p.Entries == entries && Same(cros2, p.Cros()) && p.C.SequenceEqual(crr2), tag + "Statics_NoChangeWritesNothing");
        // Randomization: preview without writing, V3 operation with the mode and its dependencies.
        var options = EditorValues.Flatten(editor.RandomOptions);
        var preview = editor.Preview(options, editor.Entries.Select(e => e.Id).ToArray(), 4242);
        check(Same(cros2, p.Cros()) && p.C.SequenceEqual(crr2) && preview.Files.Any(f => f.Path == p.Crr && f.Changed) && preview.Parameters[K] == CroPreventiveIntegrity.Preventive
            && preview.Capture?.Config[K]?.GetValue<string>() == CroPreventiveIntegrity.Preventive && preview.Dependencies.Count == cros2.Count - 2, tag + "Statics_RandomPreviewListsCrrWithoutWriting");
        editor.Apply(preview);
        var random = p.Last;
        check(p.Complete() && random.Parameters[K] == CroPreventiveIntegrity.Preventive, tag + "Statics_RandomKeepsIntegrity");
        // Recipe: both manual edits carry the marker (the randomization replays through the native Batch sections, legacy until P1.4).
        string json = GlobalTemplateDocument.FromHistory(p.S.History.Read(), p.S.GameName, p.S.Generation, null).ToJson();
        check(Regex.Matches(json, @"""CroIntegrity"":\s*""preventive""").Count == 2, tag + "Statics_RecipeKeepsMarkers");
        // Expired proposal: another CRO changed after the preview.
        var pending = editor.Preview(options, [fixedEncounter], 77);
        string other = p.Cros().Keys.First(n => n != field && n != selector);
        byte[] otherBytes = p.Read(other), touched = Touch(otherBytes); File.WriteAllBytes(p.At(other), touched);
        entries = p.Entries; var cros3 = p.Cros(); byte[] crr3 = p.C;
        check(Error(() => editor.Apply(pending)) is not null && p.Entries == entries && Same(cros3, p.Cros()) && p.C.SequenceEqual(crr3), tag + "Statics_ExpiredByOtherCro");
        // Stale integrity before editing: refused, nothing written.
        check(Refused(Error(() => editor.Save(fixedEncounter, EditorValues.Flatten(editor.Read(fixedEncounter)).ToDictionary(x => x.Key, x => x.Key == "Level" ? (x.Value == 40 ? 41 : 40) : x.Value))))
            && Same(cros3, p.Cros()) && p.C.SequenceEqual(crr3) && p.Entries == entries, tag + "Statics_RefusedOnStaleIntegrity");
        File.WriteAllBytes(p.At(other), otherBytes);
        // Undo and redo, exact.
        var cros4 = p.Cros(); byte[] crr4 = p.C;
        p.Undo(random.Id);
        check(Same(cros2, p.Cros()) && p.C.SequenceEqual(crr2) && p.Complete(), tag + "Statics_UndoExact");
        p.Undo(p.Last.Id);
        check(Same(cros4, p.Cros()) && p.C.SequenceEqual(crr4) && p.Complete(), tag + "Statics_RedoExact");

        // Recipes: preventive replays keep the integrity; without the marker, legacy.
        using (var target = New())
        {
            ManualEditTemplate.Apply(target.S, GlobalTemplateDocument.Parse(json, p.S.GameName, p.S.Generation));
            check(target.Complete() && target.S.History.Read().Entries.All(e => e.Parameters.GetValueOrDefault(K) is null or CroPreventiveIntegrity.Preventive), tag + "Statics_PreventiveRecipeKeepsIntegrity");
        }
        using (var target = New())
        {
            // A recipe recorded before INTEG-CRO-04: the CRO bytes of the edits, without hashes, and static.crr untouched.
            var crosT = target.Cros(); byte[] crrT = target.C;
            ManualEditTemplate.Apply(target.S, GlobalTemplateDocument.Parse(WithoutMarker(json), p.S.GameName, p.S.Generation));
            var after = target.Cros();
            check(target.C.SequenceEqual(crrT) && after[field].AsSpan(0, 0x80).SequenceEqual(crosT[field].AsSpan(0, 0x80)) && after[selector].AsSpan(0, 0x80).SequenceEqual(crosT[selector].AsSpan(0, 0x80))
                && OnlyChanged(crosT, after, field, selector) && target.S.History.Read().Entries.All(e => e.Parameters.GetValueOrDefault(K) is null or CroPreventiveIntegrity.Legacy), tag + "Statics_LegacyRecipeKeepsHistoricalBytes");
            check(!Marked(GlobalTemplateDocument.FromHistory(target.S.History.Read(), p.S.GameName, p.S.Generation, null).ToJson()), tag + "Statics_LegacyStaysLegacy");
        }
        // Legacy parity on the same edit: the same bytes as the preventive result, except the header, and no static.crr change.
        using (var a = New())
        using (var b = New())
        {
            byte[] original = a.Read(field), originalCrr = a.C;
            var ea = new GameStaticEncounter6Service(a.S); var v = EditorValues.Flatten(ea.Read(fixedEncounter)); v["Level"] = v["Level"] == 50 ? 51 : 50;
            ea.Save(fixedEncounter, v);
            using (CroPreventiveIntegrity.Use(CroIntegrityMode.Legacy)) new GameStaticEncounter6Service(b.S).Save(fixedEncounter, v);
            check(LegacyOf(b.Read(field), a.Read(field), original) && b.C.SequenceEqual(originalCrr) && b.Last.Parameters[K] == CroPreventiveIntegrity.Legacy, tag + "Statics_LegacyParity");
        }
        string unknown = Regex.Replace(json, @"""CroIntegrity"":\s*""preventive""", "\"CroIntegrity\": \"v9\"");
        check(Error(() => ManualOperations.Validate(GlobalTemplateDocument.Parse(unknown, p.S.GameName, p.S.Generation))) is { } bad && bad.Contains("desconocido"), tag + "Statics_UnknownModeRefused");
        // The integrity tool has nothing left to repair after the covered operations.
        check(new GameCroIntegrityService(p.S).Preview(true).Changes.Count == 0, tag + "Statics_NoFinalRepairNeeded");
    }

    // ---- Gen7 shops -----------------------------------------------------------------------------------------------------

    private static void Marts(GameVersion version, string? romfs, Action<bool, string> check)
    {
        string tag = version + (romfs is null ? "_Synthetic" : "_Real") + "_";
        Project New() => new(version, romfs, synthetic: f => HistoryCaptureChecks.SetupMartsSm(f));
        using var p = New();
        var cros0 = p.Cros(); byte[] crr0 = p.C;
        check(p.Complete(), tag + "Marts_CleanStart");
        // Manual edit of a regular item and a BP price.
        var editor = new GameMartService(p.S);
        editor.RegularShops[0].Rows[0].ItemId = editor.RegularShops[0].Rows[0].ItemId == 2 ? 3 : 2; editor.BpShops[0].Rows[0].Price++;
        var preview = editor.Prepare();
        check(Same(cros0, p.Cros()) && p.C.SequenceEqual(crr0) && preview.ExtraFiles.Any(f => f.Path == p.Crr && f.Changed) && preview.Integrity[K] == CroPreventiveIntegrity.Preventive
            && preview.Changes.Any(c => c.Name == "static.crr"), tag + "Marts_PreviewListsCrrWithoutWriting");
        editor.Apply(preview);
        var edit = p.Last;
        check(p.Complete() && OnlyChanged(cros0, p.Cros(), "Shop.cro") && edit.Parameters[K] == CroPreventiveIntegrity.Preventive && edit.Parameters["ManualOperation"].Contains("\"CroIntegrity\":\"preventive\""), tag + "Marts_EditKeepsIntegrity");
        // Randomization and presets.
        var cros1 = p.Cros(); byte[] crr1 = p.C;
        var random = new GameMartService(p.S);
        var randomPreview = NativeGen7MartBridge.Prepare(random, new Gen7MartState(RandomRegular: true, RandomBP: true, BanCapsule: true), 99);
        check(randomPreview.Capture?.Config[K]?.GetValue<string>() == CroPreventiveIntegrity.Preventive, tag + "Marts_RandomCaptureKeepsMode");
        random.Apply(randomPreview);
        var randomEntry = p.Last;
        check(p.Complete() && OnlyChanged(cros1, p.Cros(), "Shop.cro"), tag + "Marts_RandomKeepsIntegrity");
        // Stale proposal: static.crr changed after the preview.
        var pending = new GameMartService(p.S); pending.RegularShops[1].Rows[0].ItemId = pending.RegularShops[1].Rows[0].ItemId == 4 ? 5 : 4;
        var stale = pending.Prepare(); byte[] crrNow = p.C, wrong = (byte[])crrNow.Clone(); wrong[BitConverter.ToInt32(crrNow, 0x350)] ^= 1; File.WriteAllBytes(p.Crr, wrong);
        int entries = p.Entries;
        check(Error(() => pending.Apply(stale)) is not null && p.Entries == entries && p.C.SequenceEqual(wrong), tag + "Marts_ExpiredByCrr");
        check(Error(() => new GameMartService(p.S).Prepare()) is null, tag + "Marts_NoChangeIsNotRefused");
        var refusedEditor = new GameMartService(p.S); refusedEditor.RegularShops[1].Rows[0].ItemId = refusedEditor.RegularShops[1].Rows[0].ItemId == 4 ? 5 : 4;
        check(Refused(Error(() => refusedEditor.Prepare())) && p.C.SequenceEqual(wrong), tag + "Marts_RefusedOnStaleCrr");
        File.WriteAllBytes(p.At("Shop.cro"), p.Read("Shop.cro")); File.WriteAllBytes(p.Crr, crrNow);
        // Undo and redo.
        var cros2 = p.Cros(); byte[] crr2 = p.C;
        p.Undo(randomEntry.Id);
        check(Same(cros1, p.Cros()) && p.C.SequenceEqual(crr1) && p.Complete(), tag + "Marts_UndoExact");
        p.Undo(p.Last.Id);
        check(Same(cros2, p.Cros()) && p.C.SequenceEqual(crr2) && p.Complete(), tag + "Marts_RedoExact");
        // Recipe of the manual edit: preventive replays the same files; without the marker, the historical Shop.cro and static.crr.
        string json = GlobalTemplateDocument.FromHistory(p.S.History.Read(), p.S.GameName, p.S.Generation, null).ToJson();
        check(Marked(json), tag + "Marts_RecipeKeepsMarker");
        var manualOnly = GlobalTemplateDocument.Empty(p.S.GameName, p.S.Generation);
        using (var origin = New())
        {
            var e = new GameMartService(origin.S); e.RegularShops[0].Rows[0].ItemId = e.RegularShops[0].Rows[0].ItemId == 2 ? 3 : 2; e.BpShops[0].Rows[0].Price++; e.Apply(e.Prepare());
            string single = GlobalTemplateDocument.FromHistory(origin.S.History.Read(), origin.S.GameName, origin.S.Generation, null).ToJson();
            byte[] shop = origin.Read("Shop.cro"), crr = origin.C;
            using (var target = New())
            {
                ManualEditTemplate.Apply(target.S, GlobalTemplateDocument.Parse(single, origin.S.GameName, origin.S.Generation));
                check(target.Read("Shop.cro").SequenceEqual(shop) && target.C.SequenceEqual(crr) && target.Complete(), tag + "Marts_PreventiveRecipeExact");
            }
            using (var target = New())
            {
                byte[] originalCrr = target.C;
                // The historical editor output: the same edit prepared in legacy mode (Shop.cro exactly as the editor built it).
                var raw = new GameMartService(target.S); raw.RegularShops[0].Rows[0].ItemId = e.RegularShops[0].Rows[0].ItemId; raw.BpShops[0].Rows[0].Price = e.BpShops[0].Rows[0].Price;
                byte[] historical; using (CroPreventiveIntegrity.Use(CroIntegrityMode.Legacy)) historical = raw.Prepare().Output;
                ManualEditTemplate.Apply(target.S, GlobalTemplateDocument.Parse(WithoutMarker(single), origin.S.GameName, origin.S.Generation));
                byte[] legacy = target.Read("Shop.cro");
                // Same body as the preventive result; SM always rebuilt the Shop.cro hashes (PrepareSm). Neither touched static.crr outside single purchase.
                bool bytes = legacy.SequenceEqual(historical) && legacy.AsSpan(0x80).SequenceEqual(shop.AsSpan(0x80)) && (version != GameVersion.SM || legacy.SequenceEqual(shop));
                check(bytes && target.C.SequenceEqual(originalCrr) && target.Last.Parameters[K] == CroPreventiveIntegrity.Legacy, tag + "Marts_LegacyRecipeKeepsHistoricalBytes");
            }
        }
        // Batch and template replays keep the legacy behaviour until P1.4.
        using (var target = New())
        {
            var doc = GlobalTemplateDocument.Empty(target.S.GameName, target.S.Generation); doc.SetSection("ProgressiveApp", new System.Text.Json.Nodes.JsonObject { ["PartialSnapshot"] = true });
            NativeGen7MartBridge.Capture(doc, new Gen7MartState(RandomRegular: true));
            byte[] originalCrr = target.C;
            NativeGen7MartBridge.ExecuteSession(target.S, doc.ToJson(), 5);
            check(target.C.SequenceEqual(originalCrr) && target.Last.Parameters[K] == CroPreventiveIntegrity.Legacy, tag + "Marts_BatchReplayStaysLegacy");
        }
        check(new GameCroIntegrityService(p.S).Preview(true).Changes.Count == 0, tag + "Marts_NoFinalRepairNeeded");
    }

    /// <summary>USUM single purchase (real Shop.cro only): the preventive path credits Shop.cro once, in place of the historical full static.crr rebuild.</summary>
    private static void SinglePurchase(string romfs, Action<bool, string> check)
    {
        using var p = new Project(GameVersion.USUM, romfs);
        var cros0 = p.Cros();
        var editor = new GameMartService(p.S); editor.SinglePurchaseSpecials();
        var preview = editor.Prepare();
        check(preview.ExtraFiles.Count(f => f.Path == p.Crr) == 1 && preview.ExtraFiles.Where(f => f.Path.EndsWith(".cro", StringComparison.OrdinalIgnoreCase)).All(f => !f.Changed)
            && preview.IntegrityDependencies.Count == cros0.Count - 1, "USUM_Real_SinglePurchase_PreviewCreditsShopOnce");
        editor.Apply(preview);
        check(p.Complete() && OnlyChanged(cros0, p.Cros(), "Shop.cro") && Gen7SinglePurchaseStockRead(p.Read("Shop.cro")), "USUM_Real_SinglePurchase_KeepsIntegrity");
        var after = p.Cros(); byte[] crr = p.C;
        var exempt = new GameMartService(p.S); exempt.SetSinglePurchaseExempt([exempt.RegularShops[10].Rows[0].ItemId == 0 ? (ushort)1 : (ushort)exempt.RegularShops[10].Rows[0].ItemId]);
        exempt.Apply(exempt.Prepare());
        check(p.Complete() && OnlyChanged(after, p.Cros(), "Shop.cro"), "USUM_Real_SinglePurchase_ExemptListKeepsIntegrity");
        // Legacy single purchase: the historical result, static.crr rebuilt from every header.
        using var legacy = new Project(GameVersion.USUM, romfs);
        var le = new GameMartService(legacy.S); le.SinglePurchaseSpecials();
        using (CroPreventiveIntegrity.Use(CroIntegrityMode.Legacy)) le.Apply(le.Prepare());
        check(legacy.Read("Shop.cro").AsSpan(0x80).SequenceEqual(after["Shop.cro"].AsSpan(0x80)) && legacy.Last.Parameters[K] == CroPreventiveIntegrity.Legacy, "USUM_Real_SinglePurchase_LegacyParity");
    }
    private static bool Gen7SinglePurchaseStockRead(byte[] shop) => pk3DS.Core.Modding.Research.Gen7SinglePurchaseStock.Read(shop) is not null;

    // ---- USUM tutors ----------------------------------------------------------------------------------------------------

    private static void Tutors(string? romfs, string? exefs, Action<bool, string> check)
    {
        string tag = "USUM" + (romfs is null ? "_Synthetic" : "_Real") + "_";
        Project New() => new(GameVersion.USUM, romfs, exefs, f => HistoryCaptureChecks.SetupMachines7(f, true));
        string Code(Project p) => Directory.EnumerateFiles(p.F.Game.ExeFS).First(f => Path.GetFileName(f).Contains("code", StringComparison.OrdinalIgnoreCase));
        using var p = New();
        var cros0 = p.Cros(); byte[] crr0 = p.C, code0 = File.ReadAllBytes(Code(p));
        check(p.Complete(), tag + "Tutors_CleanStart");
        // Prices only.
        var service = new GameMachineTutorService(p.S);
        service.Tutors[0].Price = service.Tutors[0].Price == 7 ? 8 : 7;
        service.SaveTutorPrices();
        var prices = p.Last;
        check(p.Complete() && OnlyChanged(cros0, p.Cros(), "Shop.cro") && File.ReadAllBytes(Code(p)).SequenceEqual(code0) && prices.Files.Count == 2
            && prices.Parameters[K] == CroPreventiveIntegrity.Preventive && prices.Parameters["ManualOperation"].Contains("\"CroIntegrity\":\"preventive\""), tag + "Tutors_PricesKeepIntegrity");
        // Randomized moves with their code.bin synchronization.
        var cros1 = p.Cros(); byte[] crr1 = p.C, code1 = File.ReadAllBytes(Code(p));
        service = new GameMachineTutorService(p.S); service.RandomizeTutorMoves(31);
        var preview = service.PreviewTutorEdits();
        check(Same(cros1, p.Cros()) && p.C.SequenceEqual(crr1) && preview.IntegrityFiles.Single().Path == p.Crr && preview.Capture?.Config[K]?.GetValue<string>() == CroPreventiveIntegrity.Preventive
            && CroIntegrity.Rebuild(preview.ShopOutput).SequenceEqual(preview.ShopOutput), tag + "Tutors_PreviewListsCrrWithoutWriting");
        service.ApplyTutorEdits(preview);
        var random = p.Last;
        check(p.Complete() && OnlyChanged(cros1, p.Cros(), "Shop.cro") && !File.ReadAllBytes(Code(p)).SequenceEqual(code1) && random.Files.Count == 3, tag + "Tutors_MovesKeepIntegrityAndCode");
        // Expired by another CRO; refused on stale integrity.
        var pending = new GameMachineTutorService(p.S); pending.Tutors[1].Price = pending.Tutors[1].Price == 9 ? 10 : 9; var stale = pending.PreviewTutorEdits();
        string other = p.Cros().Keys.First(n => n != "Shop.cro"); byte[] otherBytes = p.Read(other), touched = Touch(otherBytes); File.WriteAllBytes(p.At(other), touched);
        int entries = p.Entries; var cros2 = p.Cros(); byte[] crr2 = p.C;
        check(Error(() => pending.ApplyTutorEdits(stale)) is not null && p.Entries == entries && Same(cros2, p.Cros()) && p.C.SequenceEqual(crr2), tag + "Tutors_ExpiredByOtherCro");
        var refused = new GameMachineTutorService(p.S); refused.Tutors[1].Price = refused.Tutors[1].Price == 9 ? 10 : 9;
        check(Refused(Error(() => refused.SaveTutorPrices())) && Same(cros2, p.Cros()) && p.C.SequenceEqual(crr2) && p.Entries == entries, tag + "Tutors_RefusedOnStaleIntegrity");
        File.WriteAllBytes(p.At(other), otherBytes);
        // Undo and redo.
        var cros3 = p.Cros(); byte[] crr3 = p.C, code3 = File.ReadAllBytes(Code(p));
        p.Undo(random.Id);
        check(Same(cros1, p.Cros()) && p.C.SequenceEqual(crr1) && File.ReadAllBytes(Code(p)).SequenceEqual(code1) && p.Complete(), tag + "Tutors_UndoExact");
        p.Undo(p.Last.Id);
        check(Same(cros3, p.Cros()) && p.C.SequenceEqual(crr3) && File.ReadAllBytes(Code(p)).SequenceEqual(code3) && p.Complete(), tag + "Tutors_RedoExact");
        // Recipe of the price edit.
        using (var origin = New())
        {
            var s = new GameMachineTutorService(origin.S); s.Tutors[0].Price = s.Tutors[0].Price == 7 ? 8 : 7; s.Tutors[2].MoveId = s.Tutors[2].MoveId == 5 ? 6 : 5;
            s.ApplyTutorEdits(s.PreviewTutorEdits());
            string json = GlobalTemplateDocument.FromHistory(origin.S.History.Read(), origin.S.GameName, origin.S.Generation, null).ToJson();
            check(Marked(json), tag + "Tutors_RecipeKeepsMarker");
            byte[] shop = origin.Read("Shop.cro"), crr = origin.C, code = File.ReadAllBytes(Code(origin));
            using (var target = New())
            {
                ManualEditTemplate.Apply(target.S, GlobalTemplateDocument.Parse(json, origin.S.GameName, origin.S.Generation));
                check(target.Read("Shop.cro").SequenceEqual(shop) && target.C.SequenceEqual(crr) && File.ReadAllBytes(Code(target)).SequenceEqual(code) && target.Complete(), tag + "Tutors_PreventiveRecipeExact");
            }
            using (var target = New())
            {
                byte[] original = target.Read("Shop.cro"), originalCrr = target.C;
                ManualEditTemplate.Apply(target.S, GlobalTemplateDocument.Parse(WithoutMarker(json), origin.S.GameName, origin.S.Generation));
                check(LegacyOf(target.Read("Shop.cro"), shop, original) && target.C.SequenceEqual(originalCrr) && File.ReadAllBytes(Code(target)).SequenceEqual(code)
                    && target.Last.Parameters[K] == CroPreventiveIntegrity.Legacy, tag + "Tutors_LegacyRecipeKeepsHistoricalBytes");
            }
        }
        check(new GameCroIntegrityService(p.S).Preview(true).Changes.Count == 0, tag + "Tutors_NoFinalRepairNeeded");
    }

    // ---- real extractions (not CI) --------------------------------------------------------------------------------------

    /// <summary>
    /// Verified original extractions of P1.3-E, copied into temporary projects (the originals are only read): X/Y and ORAS for the static
    /// encounters, Sun/Moon and Ultra Sun/Ultra Moon for the shops, Ultra Sun/Ultra Moon with its ExeFS for the tutors.
    /// </summary>
    internal static void RunReal(string gen6XY, string gen6Oras, string sm, string usum, string usumExefs, Action<bool, string> check)
    {
        using var state = new TestState();
        var sources = new[] { gen6XY, gen6Oras, sm, usum }.Select(r => Path.Combine(r, ".crr", "static.crr")).ToDictionary(p => p, File.ReadAllBytes);
        Statics(GameVersion.XY, gen6XY, check);
        Statics(GameVersion.ORAS, gen6Oras, check);
        Marts(GameVersion.SM, sm, check);
        Marts(GameVersion.USUM, usum, check);
        SinglePurchase(usum, check);
        Tutors(usum, usumExefs, check);
        // Composite: HOTFIX-03 installers on Battle.cro, then shops, tutors and single purchase on the same Shop.cro, then Disfraz
        // without assisted repair (HOTFIX-02). The integrity is complete after each step.
        using (var p = new Project(GameVersion.USUM, usum, usumExefs))
        {
            File.Copy(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(usum))!, "HeaderNCCH0.bin"), Path.Combine(p.S.ProjectRoot, "HeaderNCCH0.bin"), true);
            File.Copy(Path.Combine(usum, "static.crs"), p.At("static.crs"), true);
            bool steps = true;
            var caps = new GamePlayerLevelCapService(p.S); caps.Apply(caps.Preview(LevelCapTable.Default())); steps &= p.Complete();
            new GamePersistentItemsService(p.S).Save(1, new Dictionary<string, int> { ["Enable"] = 1 }); steps &= p.Complete();
            var marts = new GameMartService(p.S); marts.RandomizeShops(false, seed: 8); marts.Apply(marts.Prepare()); steps &= p.Complete();
            var tutors = new GameMachineTutorService(p.S); tutors.RandomizeTutorMoves(9); tutors.ApplyTutorEdits(tutors.PreviewTutorEdits()); steps &= p.Complete();
            var single = new GameMartService(p.S); single.SinglePurchaseSpecials(); single.Apply(single.Prepare()); steps &= p.Complete();
            var prices = new GameMachineTutorService(p.S); foreach (var row in prices.Tutors) row.Price = 0; prices.SaveTutorPrices(); steps &= p.Complete();
            var disguise = new GameDisguiseUnlockService(p.S); var install = disguise.Preview(new Dictionary<string, int> { ["Enable"] = 1 }, [1]);
            bool noRepair = !install.Parameters.ContainsKey("IntegrityRepair"); disguise.Apply(install); steps &= p.Complete();
            check(steps && noRepair && new GameCroIntegrityService(p.S).Preview(true).Changes.Count == 0, "USUM_Real_CompositeWithHotfix02And03");
        }
        check(sources.All(s => File.ReadAllBytes(s.Key).SequenceEqual(s.Value)), "Real_SourcesUntouched");
    }
}
