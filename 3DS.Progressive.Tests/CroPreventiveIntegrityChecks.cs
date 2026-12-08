using System.IO;
using System.Text.RegularExpressions;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using Dg = pk3DS.Core.Modding.Research.DisguiseUnlockPatch;

/// <summary>
/// HOTFIX-03. Preventive CRO/CRR integrity of Player Level Caps, Mega Ability Sync and Persistent Items Gen7, on temporary projects
/// that carry the complete CRO inventory, static.crs, static.crr, code.bin and the real NCCH header of an original Ultra Sun or Ultra
/// Moon extraction. The originals are only read.
/// </summary>
internal static class CroPreventiveIntegrityChecks
{
    private const string K = CroPreventiveIntegrity.Key;
    private static readonly Dictionary<string, int> On = new() { ["Enable"] = 1 }, Off = new() { ["Enable"] = 0 };

    private sealed class Project : IDisposable
    {
        internal readonly Fixture F = new(pk3DS.Core.GameVersion.USUM);
        internal readonly string Battle, Crr, Code;
        internal readonly ulong? Title;
        internal Project(string romfs, string exefs)
        {
            foreach (string cro in Directory.GetFiles(romfs, "*.cro")) File.Copy(cro, Path.Combine(F.Game.RomFS, Path.GetFileName(cro)), true);
            File.Copy(Path.Combine(romfs, "static.crs"), Path.Combine(F.Game.RomFS, "static.crs"), true);
            Crr = Path.Combine(F.Game.RomFS, ".crr", "static.crr"); Directory.CreateDirectory(Path.GetDirectoryName(Crr)!);
            File.Copy(Path.Combine(romfs, ".crr", "static.crr"), Crr, true);
            Code = Path.Combine(F.Game.ExeFS, "code.bin"); File.Copy(Path.Combine(exefs, "code.bin"), Code, true);
            // The real NCCH header of the extraction: its title ID says whether it is Ultra Sun or Ultra Moon.
            string ncch = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(romfs))!, "HeaderNCCH0.bin");
            File.Copy(ncch, Path.Combine(F.Session.ProjectRoot, "HeaderNCCH0.bin"), true);
            Title = RareCandyMultiUsePatch.ReadTitleId(File.ReadAllBytes(ncch));
            Battle = Path.Combine(F.Game.RomFS, "Battle.cro");
        }
        internal GameProjectSession S => F.Session;
        internal byte[] B => File.ReadAllBytes(Battle);
        internal byte[] C => File.ReadAllBytes(Crr);
        internal Dictionary<string, byte[]> Others() => CroPreventiveIntegrity.OtherCroPaths(Battle).ToDictionary(path => Path.GetFileName(path), File.ReadAllBytes);
        internal CroIntegrityStatus Integrity() => CroIntegrityAssist.Plan("Battle.cro", B, Others().Values.ToArray(), C).Status;
        internal bool OthersSame(Dictionary<string, byte[]> before) { var now = Others(); return now.Count == before.Count && before.All(p => now.TryGetValue(p.Key, out var b) && b.SequenceEqual(p.Value)); }
        internal int Entries => S.History.Read().Entries.Count;
        internal void Undo(Guid id) => RestorePoints.Undo(S.History, S.ProjectRoot, id);
        internal void UndoLast() => Undo(Last.Id);
        internal HistoryEntry Last => S.History.Read().Entries[^1];
        public void Dispose() => F.Dispose();
    }

    private static string? Error(Action act)
    {
        try { act(); return null; }
        catch (Exception e) when (e is InvalidDataException or IOException or InvalidOperationException) { return e.Message; }
    }

    private enum Mechanic { Caps, Mega, Persistent }
    private static void Install(Project p, Mechanic m)
    {
        switch (m)
        {
            case Mechanic.Caps: var caps = new GamePlayerLevelCapService(p.S); caps.Apply(caps.Preview(LevelCapTable.Default())); break;
            case Mechanic.Mega: new GameMegaAbilitySyncService(p.S).Save(1, On); break;
            default: new GamePersistentItemsService(p.S).Save(1, On); break;
        }
    }
    private static bool Installed(Project p, Mechanic m) => m switch
    {
        Mechanic.Caps => LevelCapPatch.TryReadInstalledBattleTable(p.B, out var table) && table is not null && table.ToBytes().SequenceEqual(LevelCapTable.Default().ToBytes()),
        Mechanic.Mega => EditorValues.Flatten(new GameMegaAbilitySyncService(p.S).Read(1))["Enable"] == 1,
        _ => EditorValues.Flatten(new GamePersistentItemsService(p.S).Read(1))["Enable"] == 1,
    };
    /// <summary>The output of the historical patcher (legacy result) for <paramref name="battle"/>: Battle.cro, and code.bin for Level Caps.</summary>
    private static (byte[] Battle, byte[] Code) Historical(Mechanic m, byte[] battle, byte[] code, byte[] crs)
    {
        switch (m)
        {
            case Mechanic.Caps: var caps = LevelCapPatch.InstallManaged(battle, code, LevelCapTable.Default()); return (caps.BattleCro, caps.CodeBin);
            case Mechanic.Mega:
                if (!MegaAbilitySyncPatch.TryResolveCodeAddresses(crs, code, out var addresses, out string error) || !MegaAbilitySyncPatch.TryInstall(battle, addresses, MegaAbilitySyncProfile.Usum, out var mega, out error))
                    throw new InvalidDataException(error);
                return (mega, code);
            default: return (GamePersistentItemsService.Patch(battle).Bytes, code);
        }
    }
    /// <summary>Disfraz installs afterwards with the integrity option off (no assisted repair), then is undone.</summary>
    private static bool DisguiseWithoutRepair(Project p)
    {
        var service = new GameDisguiseUnlockService(p.S);
        var proposal = service.Preview(new Dictionary<string, int> { ["Enable"] = 1 }, [1]);
        if (proposal.Parameters.ContainsKey("IntegrityRepair")) return false;
        byte[] b = p.B, c = p.C;
        service.Apply(proposal);
        bool ok = Dg.Inspect(p.Title, p.B, p.C).State == MultitypeUnlockState.Installed && p.Integrity() == CroIntegrityStatus.Correct;
        p.UndoLast();
        return ok && p.B.SequenceEqual(b) && p.C.SequenceEqual(c);
    }
    /// <summary>A preventive request on these files is refused before writing and points to «Integridad CRO/CRR».</summary>
    private static bool Refused(Project p, Mechanic m)
    {
        byte[] b = p.B; byte[]? c = File.Exists(p.Crr) ? p.C : null; int entries = p.Entries;
        string? why = Error(() => Install(p, m));
        return why is not null && why.Contains("No se modificó ningún archivo") && why.Contains("Integridad CRO/CRR") && why.Contains("no la repara en silencio")
            && p.B.SequenceEqual(b) && (c is null ? !File.Exists(p.Crr) : p.C.SequenceEqual(c)) && p.Entries == entries;
    }

    internal static void RunReal(string romfs, string exefs, Action<bool, string> check)
    {
        using var state = new TestState();
        byte[] b0 = File.ReadAllBytes(Path.Combine(romfs, "Battle.cro")), c0 = File.ReadAllBytes(Path.Combine(romfs, ".crr", "static.crr"));
        using (var probe = new Project(romfs, exefs))
            check(probe.Title is Dg.UltraSunTitleId or Dg.UltraMoonTitleId, $"Real_NcchTitleIsUsum_{probe.Title:X16}");

        // Each mechanism alone: preview, install, idempotence, Disfraz afterwards, removal where supported, undo and redo from the history.
        foreach (var m in Enum.GetValues<Mechanic>())
        {
            using var p = new Project(romfs, exefs);
            var others = p.Others();
            check(p.Integrity() == CroIntegrityStatus.Correct, "Preventive_CleanStart_" + m);
            if (m != Mechanic.Caps)
            {
                IProjectEditor editor = m == Mechanic.Mega ? new GameMegaAbilitySyncService(p.S) : new GamePersistentItemsService(p.S);
                var preview = editor.Preview(On, [1]);
                check(preview.Files.Count == 2 && preview.Files.Any(f => f.Path.EndsWith("static.crr", StringComparison.OrdinalIgnoreCase)) && preview.Parameters[K] == CroPreventiveIntegrity.Preventive
                    && preview.Changes.Any(c => c.Name == "static.crr") && preview.Dependencies.Count == others.Count && p.B.SequenceEqual(b0) && p.C.SequenceEqual(c0) && p.Entries == 0,
                    "Preventive_PreviewListsCrrWithoutWriting_" + m);
            }
            else
            {
                var preview = new GamePlayerLevelCapService(p.S).Preview(LevelCapTable.Default());
                check(preview.Files.Count == 3 && preview.Integrity[K] == CroPreventiveIntegrity.Preventive && preview.IntegrityChanges.Any(c => c.Name == "static.crr")
                    && preview.Report.Contains("static.crr") && p.B.SequenceEqual(b0) && p.C.SequenceEqual(c0) && p.Entries == 0, "Preventive_PreviewListsCrrWithoutWriting_" + m);
            }
            // Install through the routes the interface uses (record save; Level Caps view: Preview + Apply).
            Install(p, m);
            byte[] b1 = p.B, c1 = p.C;
            var entry = p.Last;
            check(p.Entries == 1 && Installed(p, m) && p.Integrity() == CroIntegrityStatus.Correct && !c1.SequenceEqual(c0), "Preventive_InstallKeepsIntegrity_" + m);
            check(p.OthersSame(others), "Preventive_OtherCrosUntouched_" + m);
            check(entry.Parameters[K] == CroPreventiveIntegrity.Preventive && entry.Parameters.ContainsKey(CroPreventiveIntegrity.UpdateKey)
                && entry.Parameters["ManualOperation"].Contains("\"CroIntegrity\":\"preventive\""), "Preventive_HistoryAndRecipeMarked_" + m);
            var v3 = HistoryRegistryCapture.Describe(p.S.ProjectRoot, "USUM", entry.Module, entry.Action, entry.Parameters, [],
                [new FileChange(p.Battle, b0, b1), new FileChange(p.Crr, c0, c1)]);
            check(v3?.Config["Parameters"]?[K]?.GetValue<string>() == CroPreventiveIntegrity.Preventive, "Preventive_HistoryV3KeepsMode_" + m);
            // Idempotent: the same request writes nothing more.
            if (m == Mechanic.Caps) check(new GamePlayerLevelCapService(p.S).Preview(LevelCapTable.Default()).Files.All(f => !f.Changed), "Preventive_Idempotent_" + m);
            else { Install(p, m); check(p.B.SequenceEqual(b1) && p.C.SequenceEqual(c1) && p.Entries == 1, "Preventive_Idempotent_" + m); }
            check(DisguiseWithoutRepair(p), "Preventive_DisguiseAfterwardsWithoutRepair_" + m);
            if (m == Mechanic.Mega)
            {
                new GameMegaAbilitySyncService(p.S).Save(1, Off);
                check(!Installed(p, m) && p.Integrity() == CroIntegrityStatus.Correct && p.OthersSame(others), "Preventive_RemovalKeepsIntegrity_" + m);
                p.UndoLast();
                check(p.B.SequenceEqual(b1) && p.C.SequenceEqual(c1), "Preventive_UndoRemovalExact_" + m);
            }
            p.Undo(entry.Id);
            var undo = p.Last;
            check(p.B.SequenceEqual(b0) && p.C.SequenceEqual(c0) && p.OthersSame(others) && undo.Parameters["UndoOf"] == entry.Id.ToString(), "Preventive_UndoExact_" + m);
            // Redo is the history's own operation: undoing the «Deshacer» entry writes back the installed files.
            check(RestorePoints.WhyNot(p.S.History.StorageDirectory, p.S.ProjectRoot, undo.Id) is null, "Preventive_RedoAvailableInHistory_" + m);
            p.Undo(undo.Id);
            check(p.B.SequenceEqual(b1) && p.C.SequenceEqual(c1) && Installed(p, m) && p.Integrity() == CroIntegrityStatus.Correct && p.Last.Parameters["UndoOf"] == undo.Id.ToString(),
                "Preventive_RedoThroughHistoryExact_" + m);
        }

        // Consecutive installations in different orders: integrity correct after each step; all three coexist; Disfraz needs no repair.
        Mechanic[][] orders = [[Mechanic.Caps, Mechanic.Mega, Mechanic.Persistent], [Mechanic.Persistent, Mechanic.Mega, Mechanic.Caps], [Mechanic.Mega, Mechanic.Caps, Mechanic.Persistent]];
        foreach (var order in orders)
        {
            string name = string.Join("-", order);
            using var p = new Project(romfs, exefs);
            var others = p.Others(); bool steps = true;
            var installs = new List<Guid>();
            foreach (var m in order) { Install(p, m); installs.Add(p.Last.Id); steps &= p.Integrity() == CroIntegrityStatus.Correct; }
            check(steps && order.All(m => Installed(p, m)) && p.OthersSame(others), "Preventive_Sequence_" + name);
            check(DisguiseWithoutRepair(p), "Preventive_SequenceThenDisguise_" + name);
            foreach (var id in Enumerable.Reverse(installs)) p.Undo(id);
            check(p.B.SequenceEqual(b0) && p.C.SequenceEqual(c0), "Preventive_SequenceUndoExact_" + name);
        }

        Refusals(romfs, exefs, b0, c0, check);
        Transaction(romfs, exefs, b0, c0, check);
        Recipes(romfs, exefs, b0, c0, check);
    }

    /// <summary>
    /// Battle.cro of an earlier build: the historical patcher of another mechanism wrote it and left its static.crr entry stale.
    /// </summary>
    private static byte[] StaleBattle(Mechanic target, string romfs, string exefs, byte[] b0) =>
        Historical(target == Mechanic.Mega ? Mechanic.Persistent : Mechanic.Mega, b0, File.ReadAllBytes(Path.Combine(exefs, "code.bin")), File.ReadAllBytes(Path.Combine(romfs, "static.crs"))).Battle;

    /// <summary>Preventive mode refuses, before writing, anything but a correct integrity: never a fallback to legacy, never a silent repair.</summary>
    private static void Refusals(string romfs, string exefs, byte[] b0, byte[] c0, Action<bool, string> check)
    {
        foreach (var m in Enum.GetValues<Mechanic>())
        {
            using (var p = new Project(romfs, exefs))
            {
                File.WriteAllBytes(p.Battle, StaleBattle(m, romfs, exefs, b0));
                check(p.Integrity() == CroIntegrityStatus.Repairable && Refused(p, m), "Refused_StaleIntegrity_" + m);
            }
            using (var p = new Project(romfs, exefs))
            {
                File.Delete(p.Crr);
                check(Refused(p, m), "Refused_NoStaticCrr_" + m);
            }
            using (var p = new Project(romfs, exefs))
            {
                // A second module with the header of an existing one: invalid inventory.
                string first = CroPreventiveIntegrity.OtherCroPaths(p.Battle).First();
                File.Copy(first, Path.Combine(p.F.Game.RomFS, "Zz_Extra.cro"));
                check(Refused(p, m), "Refused_InvalidInventory_" + m);
            }
            using (var p = new Project(romfs, exefs))
            {
                byte[] inner = (byte[])b0.Clone(); inner.AsSpan(0x20, 0x20).Clear(); File.WriteAllBytes(p.Battle, inner);
                check(Refused(p, m), "Refused_StaleInlineHashes_" + m);
            }
        }
    }

    /// <summary>Cancel, expiry, failure without partial writes, and incompatible code.</summary>
    private static void Transaction(string romfs, string exefs, byte[] b0, byte[] c0, Action<bool, string> check)
    {
        using var p = new Project(romfs, exefs);
        bool Same() => p.B.SequenceEqual(b0) && p.C.SequenceEqual(c0) && p.Entries == 0;
        string other = CroPreventiveIntegrity.OtherCroPaths(p.Battle).First(); byte[] otherBytes = File.ReadAllBytes(other);
        var service = new GameMegaAbilitySyncService(p.S);
        var proposal = service.Preview(On, [1]);
        check(Same(), "Transaction_CancelWritesNothing");
        byte[] touched = (byte[])otherBytes.Clone(); touched[^1] ^= 1; File.WriteAllBytes(other, touched);
        check(Error(() => service.Apply(proposal)) is not null && Same(), "Transaction_ExpiredByOtherCro");
        File.WriteAllBytes(other, otherBytes);
        string extra = Path.Combine(p.F.Game.RomFS, "Extra.cro"); File.WriteAllBytes(extra, otherBytes);
        check(Error(() => service.Apply(proposal)) is not null && Same(), "Transaction_ExpiredByInventory");
        File.Delete(extra);
        File.WriteAllBytes(p.Crr, c0.Select((b, i) => i == c0.Length - 1 ? (byte)(b ^ 1) : b).ToArray());
        check(Error(() => service.Apply(proposal)) is not null && p.B.SequenceEqual(b0) && p.Entries == 0, "Transaction_ExpiredByCrr");
        File.WriteAllBytes(p.Crr, c0);
        using (new FileStream(p.Crr, FileMode.Open, FileAccess.Read, FileShare.None))
            check(Error(() => service.Apply(proposal)) is not null, "Transaction_FailureRaised");
        check(Same(), "Transaction_FailureWritesNothing");
        service.Apply(proposal);
        check(p.Integrity() == CroIntegrityStatus.Correct && p.Entries == 1, "Transaction_AppliesAfterwards");
        // Incompatible code is refused before anything is prepared.
        using var q = new Project(romfs, exefs);
        byte[] foreign = (byte[])b0.Clone(); BitConverter.GetBytes(0xE320F000u).CopyTo(foreign, 0x15AD4);
        File.WriteAllBytes(q.Battle, foreign);
        check(Error(() => new GamePlayerLevelCapService(q.S).Preview(LevelCapTable.Default())) is { } why && why.Contains("No se escribirá nada")
            && q.B.SequenceEqual(foreign) && q.C.SequenceEqual(c0) && q.Entries == 0, "Transaction_IncompatibleRefused");
    }

    /// <summary>
    /// Recipes and profiles: new ones keep the marker and replay the preventive update (or fail without writing on stale integrity);
    /// ones recorded before HOTFIX-03 give, byte for byte, the output of the historical patcher.
    /// </summary>
    private static void Recipes(string romfs, string exefs, byte[] b0, byte[] c0, Action<bool, string> check)
    {
        byte[] code0 = File.ReadAllBytes(Path.Combine(exefs, "code.bin")), crs = File.ReadAllBytes(Path.Combine(romfs, "static.crs"));
        foreach (var m in Enum.GetValues<Mechanic>())
        {
            using var origin = new Project(romfs, exefs);
            Install(origin, m);
            byte[] ob = origin.B, oc = origin.C;
            string game = origin.S.GameName; int generation = origin.S.Generation;
            var recipe = GlobalTemplateDocument.FromHistory(origin.S.History.Read(), game, generation, null);
            string json = recipe.ToJson();
            check(Regex.IsMatch(json, @"""CroIntegrity"":\s*""preventive"""), "Recipe_ExportKeepsMarker_" + m);
            string profile = ShareableProfile.Create(origin.S, recipe, "HOTFIX-03", "", "").ToJson();
            check(Regex.IsMatch(profile, @"""CroIntegrity"":\s*""preventive""") && Regex.IsMatch(ShareableProfile.Parse(profile).ToJson(), @"""CroIntegrity"":\s*""preventive"""), "Recipe_ProfileKeepsMarker_" + m);
            using (var target = new Project(romfs, exefs))
            {
                ManualEditTemplate.Apply(target.S, GlobalTemplateDocument.Parse(json, game, generation));
                check(target.B.SequenceEqual(ob) && target.C.SequenceEqual(oc) && target.Integrity() == CroIntegrityStatus.Correct, "Recipe_PreventiveReplayExact_" + m);
            }
            // A preventive recipe on a project whose integrity is already stale fails without writing.
            using (var target = new Project(romfs, exefs))
            {
                byte[] stale = StaleBattle(m, romfs, exefs, b0); File.WriteAllBytes(target.Battle, stale);
                string? why = Error(() => ManualEditTemplate.Apply(target.S, GlobalTemplateDocument.Parse(json, game, generation)));
                check(why is not null && why.Contains("Integridad CRO/CRR") && target.B.SequenceEqual(stale) && target.C.SequenceEqual(c0)
                    && File.ReadAllBytes(target.Code).SequenceEqual(code0) && target.Entries == 0, "Recipe_PreventiveOnStaleFailsWithoutWriting_" + m);
            }
            // The same recipe as earlier builds recorded it: no marker. Byte for byte the historical patcher's output, header included.
            string legacy = Regex.Replace(json, @",\s*""CroIntegrity"":\s*""preventive""", "");
            check(!legacy.Contains("CroIntegrity"), "Recipe_LegacyPrepared_" + m);
            foreach (var (label, start) in new[] { ("Clean", b0), ("Stale", StaleBattle(m, romfs, exefs, b0)) })
            {
                using var target = new Project(romfs, exefs);
                File.WriteAllBytes(target.Battle, start);
                var expected = Historical(m, start, code0, crs);
                ManualEditTemplate.Apply(target.S, GlobalTemplateDocument.Parse(legacy, game, generation));
                check(target.B.SequenceEqual(expected.Battle) && File.ReadAllBytes(target.Code).SequenceEqual(expected.Code) && target.C.SequenceEqual(c0)
                    && target.Last.Parameters[K] == CroPreventiveIntegrity.Legacy && Installed(target, m), "Recipe_LegacyReplayByteForByte_" + label + "_" + m);
                string again = GlobalTemplateDocument.FromHistory(target.S.History.Read(), game, generation, null).ToJson();
                check(!again.Contains("CroIntegrity"), "Recipe_LegacyStaysLegacy_" + label + "_" + m);
            }
            string unknown = Regex.Replace(json, @"""CroIntegrity"":\s*""preventive""", "\"CroIntegrity\": \"v9\"");
            check(Error(() => ManualOperations.Validate(GlobalTemplateDocument.Parse(unknown, game, generation))) is { } bad && bad.Contains("desconocido"), "Recipe_UnknownModeRefused_" + m);
        }
    }
}

/// <summary>HOTFIX-03: inline hashes and a static.crr that credit every CRO of a synthetic RomFS, as an original game has.</summary>
internal static class SyntheticCrr
{
    /// <summary>
    /// INTEG-CRO-04: hash regions for a synthetic CRO whose fields at 0xB0–0xC3 are filler: code from 0x180 to <paramref name="data"/>, an
    /// empty read-only region and data from <paramref name="data"/> to the end (0xB8 keeps <paramref name="data"/>, as the editors read it).
    /// </summary>
    internal static void Regions(byte[] cro, int data)
    {
        BitConverter.GetBytes(0x180).CopyTo(cro, 0xB0); BitConverter.GetBytes(data - 0x180).CopyTo(cro, 0xB4);
        BitConverter.GetBytes(data).CopyTo(cro, 0xB8); BitConverter.GetBytes(cro.Length - data).CopyTo(cro, 0xBC); BitConverter.GetBytes(data).CopyTo(cro, 0xC0);
    }
    internal static void Credit(string romfs)
    {
        var cros = new List<byte[]>();
        foreach (string file in Directory.GetFiles(romfs, "*.cro")) { byte[] cro = CroIntegrity.Rebuild(File.ReadAllBytes(file)); File.WriteAllBytes(file, cro); cros.Add(cro); }
        byte[] crr = new byte[0x358 + 32 * cros.Count];
        BitConverter.GetBytes(0x358).CopyTo(crr, 0x350); BitConverter.GetBytes(cros.Count).CopyTo(crr, 0x354);
        string path = Path.Combine(romfs, ".crr", "static.crr"); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, CroIntegrity.RebuildCrr(crr, cros));
    }
}
