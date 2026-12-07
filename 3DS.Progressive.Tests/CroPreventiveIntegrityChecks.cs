using System.IO;
using System.Text.Json.Nodes;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using Dg = pk3DS.Core.Modding.Research.DisguiseUnlockPatch;

/// <summary>
/// HOTFIX-03. Preventive CRO/CRR integrity of Player Level Caps, Mega Ability Sync and Persistent Items Gen7, on temporary projects
/// that carry the complete CRO inventory, static.crs, static.crr and code.bin of an original Ultra Moon. The originals are only read.
/// </summary>
internal static class CroPreventiveIntegrityChecks
{
    private const string K = CroPreventiveIntegrity.Key;
    private static readonly Dictionary<string, int> On = new() { ["Enable"] = 1 }, Off = new() { ["Enable"] = 0 };

    private sealed class Project : IDisposable
    {
        internal readonly Fixture F = new(pk3DS.Core.GameVersion.USUM);
        internal readonly string Battle, Crr;
        internal Project(string romfs, string exefs)
        {
            foreach (string cro in Directory.GetFiles(romfs, "*.cro")) File.Copy(cro, Path.Combine(F.Game.RomFS, Path.GetFileName(cro)), true);
            File.Copy(Path.Combine(romfs, "static.crs"), Path.Combine(F.Game.RomFS, "static.crs"), true);
            Crr = Path.Combine(F.Game.RomFS, ".crr", "static.crr"); Directory.CreateDirectory(Path.GetDirectoryName(Crr)!);
            File.Copy(Path.Combine(romfs, ".crr", "static.crr"), Crr, true);
            File.Copy(Path.Combine(exefs, "code.bin"), Path.Combine(F.Game.ExeFS, "code.bin"), true);
            byte[] ncch = new byte[0x200]; "NCCH"u8.CopyTo(ncch.AsSpan(0x100)); BitConverter.GetBytes(Dg.UltraMoonTitleId).CopyTo(ncch, 0x118);
            File.WriteAllBytes(Path.Combine(F.Session.ProjectRoot, "HeaderNCCH0.bin"), ncch);
            Battle = Path.Combine(F.Game.RomFS, "Battle.cro");
        }
        internal GameProjectSession S => F.Session;
        internal byte[] B => File.ReadAllBytes(Battle);
        internal byte[] C => File.ReadAllBytes(Crr);
        internal Dictionary<string, byte[]> Others() => CroPreventiveIntegrity.OtherCroPaths(Battle).ToDictionary(path => Path.GetFileName(path), File.ReadAllBytes);
        internal CroIntegrityStatus Integrity() => CroIntegrityAssist.Plan("Battle.cro", B, Others().Values.ToArray(), C).Status;
        internal bool OthersSame(Dictionary<string, byte[]> before) { var now = Others(); return now.Count == before.Count && before.All(p => now.TryGetValue(p.Key, out var b) && b.SequenceEqual(p.Value)); }
        internal int Entries => S.History.Read().Entries.Count;
        internal void UndoLast() => RestorePoints.Undo(S.History, S.ProjectRoot, S.History.Read().Entries[^1].Id);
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
    /// <summary>Disfraz installs afterwards with the integrity option off (no assisted repair), then is undone.</summary>
    private static bool DisguiseWithoutRepair(Project p)
    {
        var proposal = new GameDisguiseUnlockService(p.S).Preview(new Dictionary<string, int> { ["Enable"] = 1 }, [1]);
        if (proposal.Parameters.ContainsKey("IntegrityRepair")) return false;
        byte[] b = p.B, c = p.C;
        var service = new GameDisguiseUnlockService(p.S);
        var again = service.Preview(new Dictionary<string, int> { ["Enable"] = 1 }, [1]); service.Apply(again);
        bool ok = Dg.Inspect(Dg.UltraMoonTitleId, p.B, p.C).State == MultitypeUnlockState.Installed && p.Integrity() == CroIntegrityStatus.Correct;
        p.UndoLast();
        return ok && p.B.SequenceEqual(b) && p.C.SequenceEqual(c);
    }

    internal static void RunReal(string umRomfs, string umExefs, Action<bool, string> check)
    {
        using var state = new TestState();
        byte[] b0 = File.ReadAllBytes(Path.Combine(umRomfs, "Battle.cro")), c0 = File.ReadAllBytes(Path.Combine(umRomfs, ".crr", "static.crr"));

        // Each mechanism alone: preview, install, idempotence, Disfraz afterwards, removal where supported and exact undo.
        foreach (var m in Enum.GetValues<Mechanic>())
        {
            using var p = new Project(umRomfs, umExefs);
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
            RestorePoints.Undo(p.S.History, p.S.ProjectRoot, entry.Id);
            check(p.B.SequenceEqual(b0) && p.C.SequenceEqual(c0) && p.OthersSame(others), "Preventive_UndoExact_" + m);
            // Redo: the same request on the restored files gives the same bytes again.
            Install(p, m);
            check(p.B.SequenceEqual(b1) && p.C.SequenceEqual(c1), "Preventive_RedoExact_" + m);
        }

        // Consecutive installations in different orders: integrity correct after each step; all three coexist; Disfraz needs no repair.
        Mechanic[][] orders = [[Mechanic.Caps, Mechanic.Mega, Mechanic.Persistent], [Mechanic.Persistent, Mechanic.Mega, Mechanic.Caps], [Mechanic.Mega, Mechanic.Caps, Mechanic.Persistent]];
        foreach (var order in orders)
        {
            string name = string.Join("-", order);
            using var p = new Project(umRomfs, umExefs);
            var others = p.Others(); bool steps = true;
            var installs = new List<Guid>();
            foreach (var m in order) { Install(p, m); installs.Add(p.Last.Id); steps &= p.Integrity() == CroIntegrityStatus.Correct; }
            check(steps && order.All(m => Installed(p, m)) && p.OthersSame(others), "Preventive_Sequence_" + name);
            check(DisguiseWithoutRepair(p), "Preventive_SequenceThenDisguise_" + name);
            foreach (var id in Enumerable.Reverse(installs)) RestorePoints.Undo(p.S.History, p.S.ProjectRoot, id);
            check(p.B.SequenceEqual(b0) && p.C.SequenceEqual(c0), "Preventive_SequenceUndoExact_" + name);
        }

        Stale(umRomfs, umExefs, b0, c0, check);
        Transaction(umRomfs, umExefs, b0, c0, check);
        Recipes(umRomfs, umExefs, b0, c0, check);
    }

    /// <summary>Integrity already stale before installing (Mega Ability Sync written by an earlier build): no silent repair.</summary>
    private static void Stale(string umRomfs, string umExefs, byte[] b0, byte[] c0, Action<bool, string> check)
    {
        byte[] code = File.ReadAllBytes(Path.Combine(umExefs, "code.bin")), crs = File.ReadAllBytes(Path.Combine(umRomfs, "static.crs"));
        byte[] legacyMega = [];
        check(MegaAbilitySyncPatch.TryResolveCodeAddresses(crs, code, out var addresses, out _) && MegaAbilitySyncPatch.TryInstall(b0, addresses, MegaAbilitySyncProfile.Usum, out legacyMega, out _), "Stale_LegacyMegaPrepared");
        foreach (var m in new[] { Mechanic.Persistent, Mechanic.Caps })
        {
            using var p = new Project(umRomfs, umExefs);
            File.WriteAllBytes(p.Battle, legacyMega);
            check(p.Integrity() == CroIntegrityStatus.Repairable, "Stale_StartsRepairable_" + m);
            if (m == Mechanic.Persistent)
            {
                var preview = new GamePersistentItemsService(p.S).Preview(On, [1]);
                check(preview.Files.Count == 1 && preview.Parameters[CroPreventiveIntegrity.BeforeKey] == "stale" && preview.Changes.Any(c => c.Name.StartsWith("Integridad CRO/CRR") && c.After.Contains("no se repara")), "Stale_PreviewSaysItDoesNotRepair_" + m);
            }
            else
            {
                var preview = new GamePlayerLevelCapService(p.S).Preview(LevelCapTable.Default());
                check(preview.Files.Count == 2 && preview.Integrity[CroPreventiveIntegrity.BeforeKey] == "stale" && preview.Report.Contains("no se actualiza ni se repara"), "Stale_PreviewSaysItDoesNotRepair_" + m);
            }
            Install(p, m);
            check(Installed(p, m) && p.C.SequenceEqual(c0) && p.Integrity() == CroIntegrityStatus.Repairable && p.Last.Parameters[CroPreventiveIntegrity.BeforeKey] == "stale", "Stale_InstallWritesOnlyTheCro_" + m);
            p.UndoLast();
            check(p.B.SequenceEqual(legacyMega) && p.C.SequenceEqual(c0), "Stale_UndoExact_" + m);
        }
    }

    /// <summary>Cancel, expiry, failure without partial writes, and incompatible code.</summary>
    private static void Transaction(string umRomfs, string umExefs, byte[] b0, byte[] c0, Action<bool, string> check)
    {
        using var p = new Project(umRomfs, umExefs);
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
        // Incompatible code is refused before anything is prepared, with correct or stale integrity alike.
        using var q = new Project(umRomfs, umExefs);
        byte[] foreign = (byte[])b0.Clone(); BitConverter.GetBytes(0xE320F000u).CopyTo(foreign, 0x15AD4);
        File.WriteAllBytes(q.Battle, foreign);
        check(Error(() => new GamePlayerLevelCapService(q.S).Preview(LevelCapTable.Default())) is { } why && why.Contains("No se escribirá nada")
            && q.B.SequenceEqual(foreign) && q.C.SequenceEqual(c0) && q.Entries == 0, "Transaction_IncompatibleRefused");
    }

    /// <summary>Recipes: new ones replay the preventive update; ones recorded before HOTFIX-03 keep their historical result.</summary>
    private static void Recipes(string umRomfs, string umExefs, byte[] b0, byte[] c0, Action<bool, string> check)
    {
        foreach (var m in new[] { Mechanic.Mega, Mechanic.Caps, Mechanic.Persistent })
        {
            using var origin = new Project(umRomfs, umExefs);
            Install(origin, m);
            byte[] ob = origin.B, oc = origin.C;
            var recipe = GlobalTemplateDocument.FromHistory(origin.S.History.Read(), origin.S.GameName, origin.S.Generation, null);
            string json = recipe.ToJson();
            check(json.Contains("\"CroIntegrity\": \"preventive\""), "Recipe_Marked_" + m);
            using (var target = new Project(umRomfs, umExefs))
            {
                ManualEditTemplate.Apply(target.S, GlobalTemplateDocument.Parse(json, origin.S.GameName, origin.S.Generation));
                check(target.B.SequenceEqual(ob) && target.C.SequenceEqual(oc) && target.Integrity() == CroIntegrityStatus.Correct, "Recipe_PreventiveReplayExact_" + m);
            }
            // The same recipe as earlier builds recorded it: no marker.
            string legacy = System.Text.RegularExpressions.Regex.Replace(json, @",\s*""CroIntegrity"":\s*""preventive""", "");
            check(!legacy.Contains("CroIntegrity"), "Recipe_LegacyPrepared_" + m);
            using (var target = new Project(umRomfs, umExefs))
            {
                ManualEditTemplate.Apply(target.S, GlobalTemplateDocument.Parse(legacy, origin.S.GameName, origin.S.Generation));
                var e = target.Last;
                bool sameCro = target.B.AsSpan(0x80).SequenceEqual(ob.AsSpan(0x80));
                check(sameCro && target.C.SequenceEqual(c0) && e.Parameters[K] == CroPreventiveIntegrity.Legacy && Installed(target, m), "Recipe_LegacyReplayKeepsHistoricalResult_" + m);
                var again = GlobalTemplateDocument.FromHistory(target.S.History.Read(), target.S.GameName, target.S.Generation, null).ToJson();
                check(!again.Contains("CroIntegrity"), "Recipe_LegacyStaysLegacy_" + m);
            }
            string unknown = System.Text.RegularExpressions.Regex.Replace(json, @"""CroIntegrity"":\s*""preventive""", "\"CroIntegrity\": \"v9\"");
            check(Error(() => ManualOperations.Validate(GlobalTemplateDocument.Parse(unknown, origin.S.GameName, origin.S.Generation))) is { } bad && bad.Contains("desconocido"), "Recipe_UnknownModeRefused_" + m);
        }
    }
}
