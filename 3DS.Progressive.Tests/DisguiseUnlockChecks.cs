using System.IO;
using System.Security.Cryptography;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using Dg = pk3DS.Core.Modding.Research.DisguiseUnlockPatch;

/// <summary>«Habilidades especiales · Disfraz» (USUM). Anchors are fingerprints of the real Battle.cro, so installs run in RunReal.</summary>
internal static class DisguiseUnlockChecks
{
    private const ulong US = Dg.UltraSunTitleId, UM = Dg.UltraMoonTitleId;
    private static readonly uint[] Targets = [0x7CCF4, 0x7F7A8, 0x876F8, 0x89C6C, 0x89E28, 0xD8DB4, 0xD8E84, 0xD8E98, 0xDE084, 0xDE098, 0xDE0D0, 0xDE124, 0xDE138, 0xDE164, 0xDE53C, 0xDE550, 0xDE588];
    private static byte[] Ncch(ulong title) { byte[] n = new byte[0x200]; "NCCH"u8.CopyTo(n.AsSpan(0x100)); BitConverter.GetBytes(title).CopyTo(n, 0x118); return n; }

    private static HashSet<uint> External(byte[] routine, int block)
    {
        var set = new HashSet<uint>();
        for (int o = 0; o < routine.Length; o += 4)
        {
            uint w = BitConverter.ToUInt32(routine, o);
            if ((w & 0x0E000000) != 0x0A000000 || w >> 28 == 0xF || w == 0) continue;
            int t = block + o + 8 + ((int)(w << 8) >> 6);
            if (t < block || t >= block + routine.Length) set.Add((uint)t);
        }
        return set;
    }

    /// <summary>A minimal CRO: header at 0x80, code 0x180–0x200, read-only 0x200–0x280, data 0x280–0x300; inline hashes rebuilt.</summary>
    internal static byte[] SyntheticCro(byte seed)
    {
        byte[] c = new byte[0x300]; "CRO0"u8.CopyTo(c.AsSpan(0x80));
        foreach (var (o, v) in new[] { (0xB0, 0x180), (0xB4, 0x80), (0xB8, 0x280), (0xBC, 0x80), (0xC0, 0x200) }) BitConverter.GetBytes(v).CopyTo(c, o);
        for (int i = 0x180; i < c.Length; i++) c[i] = (byte)(i * 7 + seed);
        return CroIntegrity.Rebuild(c);
    }
    private static byte[] SyntheticCrr(int count) { byte[] r = new byte[0x358 + 32 * count]; BitConverter.GetBytes(0x358).CopyTo(r, 0x350); BitConverter.GetBytes(count).CopyTo(r, 0x354); return r; }

    /// <summary>Integrity classification only (hashes and static.crr inventory); the Disfraz anchors need the real Battle.cro.</summary>
    private static void RunIntegrity(Action<bool, string> check)
    {
        byte[] target = SyntheticCro(1), a = SyntheticCro(2), b = SyntheticCro(3);
        byte[] crr = CroIntegrity.RebuildCrr(SyntheticCrr(3), [a, b, target]);
        var ok = CroIntegrityAssist.Plan("Battle.cro", target, [a, b], crr);
        check(ok.Status == CroIntegrityStatus.Correct && ok.Repairs.Count == 0 && ok.Cro.SequenceEqual(target) && ok.Crr.SequenceEqual(crr), "Integrity_CorrectNeedsNoRepair");
        // Another tool changed the code and its inline hashes, not static.crr.
        byte[] edited = (byte[])target.Clone(); edited[0x190] ^= 0xFF; edited = CroIntegrity.Rebuild(edited);
        var stale = CroIntegrityAssist.Plan("Battle.cro", edited, [a, b], crr);
        check(stale.Status == CroIntegrityStatus.Repairable && stale.Repairs.Count == 1 && stale.Repairs[0].StartsWith("static.crr") && stale.Cro.SequenceEqual(edited)
            && stale.Crr.SequenceEqual(CroIntegrity.RebuildCrr(crr, [a, b, edited])), "Integrity_StaleCrrRepairable");
        check(stale.Crr.AsSpan(0, 0x358).SequenceEqual(crr.AsSpan(0, 0x358)), "Integrity_CrrRepairKeepsHeaderAndSignature");
        check(CroIntegrityAssist.Plan("Battle.cro", stale.Cro, [a, b], stale.Crr).Status == CroIntegrityStatus.Correct, "Integrity_RepairIsIdempotent");
        // Code changed without recomputing the inline hashes.
        byte[] raw = (byte[])target.Clone(); raw[0x190] ^= 0xFF;
        var inner = CroIntegrityAssist.Plan("Battle.cro", raw, [a, b], crr);
        check(inner.Status == CroIntegrityStatus.Repairable && inner.Repairs.Count == 2 && inner.Cro.SequenceEqual(CroIntegrity.Rebuild(raw))
            && inner.Cro.AsSpan(0x80).SequenceEqual(raw.AsSpan(0x80)), "Integrity_StaleInlineHashesRepairOnlyTheHashes");
        // Only the inline hashes are stale and static.crr already lists the corrected header.
        check(CroIntegrityAssist.Plan("Battle.cro", raw, [a, b], CroIntegrity.RebuildCrr(crr, [a, b, CroIntegrity.Rebuild(raw)])) is { Status: CroIntegrityStatus.Repairable, Repairs.Count: 1 },
            "Integrity_OnlyInlineHashes");
        // Invalid inventories are never repaired here.
        check(CroIntegrityAssist.Plan("Battle.cro", edited, [a], crr).Status == CroIntegrityStatus.Unrepairable, "Integrity_InventoryCountMismatchRefused");
        byte[] dup = (byte[])crr.Clone(); dup.AsSpan(0x358, 32).CopyTo(dup.AsSpan(0x358 + 32));
        check(CroIntegrityAssist.Plan("Battle.cro", edited, [a, b], dup).Status == CroIntegrityStatus.Unrepairable, "Integrity_RepeatedEntriesRefused");
        byte[] foreign = (byte[])b.Clone(); foreign[0x1A0] ^= 1; foreign = CroIntegrity.Rebuild(foreign);
        var other = CroIntegrityAssist.Plan("Battle.cro", edited, [a, foreign], crr);
        check(other.Status == CroIntegrityStatus.Unrepairable && other.Summary.Contains("tampoco acredita 1 CRO"), "Integrity_OtherUncreditedCroRefused");
        byte[] range = (byte[])crr.Clone(); BitConverter.GetBytes(0x10000).CopyTo(range, 0x350);
        check(CroIntegrityAssist.Plan("Battle.cro", edited, [a, b], range).Status == CroIntegrityStatus.Unrepairable
            && CroIntegrityAssist.Plan("Battle.cro", edited, [a, b], new byte[0x100]).Status == CroIntegrityStatus.Unrepairable, "Integrity_BrokenCrrTableRefused");
        // Other modules must be consistent CROs, not only credited.
        byte[] staleOther = (byte[])b.Clone(); staleOther[0x1A0] ^= 1;
        check(CroIntegrityAssist.Plan("Battle.cro", edited, [a, staleOther], CroIntegrity.RebuildCrr(crr, [a, staleOther, target]), ["A.cro", "Bag.cro"]) is { Status: CroIntegrityStatus.Unrepairable } so
            && so.Summary.Contains("Bag.cro") && so.Summary.Contains("hashes internos"), "Integrity_OtherCroWithStaleInlineHashesRefused");
        byte[] notCro = (byte[])b.Clone(); notCro[0x80] = 0;
        check(CroIntegrityAssist.Plan("Battle.cro", edited, [a, notCro], CroIntegrity.RebuildCrr(crr, [a, notCro, target]), ["A.cro", "Bag.cro"]).Status == CroIntegrityStatus.Unrepairable, "Integrity_IncompleteOtherCroRefused");
        // The repaired header would duplicate another module's entry.
        check(CroIntegrityAssist.Plan("Battle.cro", edited, [a, (byte[])edited.Clone()], CroIntegrity.RebuildCrr(SyntheticCrr(3), [a, edited, target])) is { Status: CroIntegrityStatus.Unrepairable } d
            && d.Summary.Contains("coincide con la de otro módulo"), "Integrity_DuplicateRepairedHeaderRefused");
        byte[] bad = (byte[])edited.Clone(); bad[0x80] = 0;
        check(CroIntegrityAssist.Plan("Battle.cro", bad, [a, b], crr) is { Status: CroIntegrityStatus.Unrepairable } r && r.Cro.SequenceEqual(bad), "Integrity_NonCroRefused");
    }

    internal static void Run(Action<bool, string> check, Action<Action, string> reject)
    {
        RunIntegrity(check);
        foreach (int block in new[] { 0xFC978, 0x100000, 0x13C000 })
            check(External(Dg.RoutineAt(block), block).SetEquals(Targets), "Disguise_RoutineKeepsItsTargetsAt_" + block.ToString("X"));
        check(Dg.Hooks.All(h => h.Offset is not (>= 0x15AD4 and < 0x15AE0)), "Disguise_HooksAwayFromLevelCapsHook");
        byte[] cro = new byte[0x2000]; "CRO0"u8.CopyTo(cro.AsSpan(0x80));
        check(Dg.Inspect(null, cro, cro).State == MultitypeUnlockState.NotAccredited && Dg.Inspect(0x0004000000175E00, cro, cro).Report.Summary.Contains("solo Ultra Sol")
            && Dg.Inspect(US, null, cro).Report.Summary.Contains("falta Battle.cro") && !Dg.Inspect(UM, cro, cro).Report.CanApply, "Disguise_RefusesUnknownTitlesAndFiles");
        reject(() => Dg.Install(US, cro, cro), "Disguise_InstallRefusesUnknownBattle");
        using var state = new TestState();
        using (var f = new Fixture(pk3DS.Core.GameVersion.USUM))
        {
            File.WriteAllBytes(Path.Combine(f.Session.ProjectRoot, "HeaderNCCH0.bin"), Ncch(UM));
            string battle = Path.Combine(f.Game.RomFS, "Battle.cro"), crr = Path.Combine(f.Game.RomFS, ".crr", "static.crr");
            Directory.CreateDirectory(Path.GetDirectoryName(crr)!); File.WriteAllBytes(battle, cro); File.WriteAllBytes(crr, new byte[0x400]);
            check(ProjectFeatureAvailability.Supports(f.Session, "DisguiseUnlock"), "DisguiseService_OfferedForUsum");
            try { _ = new GameDisguiseUnlockService(f.Session); check(false, "DisguiseService_UnknownBattleRefused"); }
            catch (InvalidDataException e) { check(e.Message.Contains("No se modificó ningún archivo") && File.ReadAllBytes(battle).SequenceEqual(cro), "DisguiseService_UnknownBattleRefused"); }
        }
        using (var f = new Fixture(pk3DS.Core.GameVersion.SM))
        {
            bool refused; try { _ = new GameDisguiseUnlockService(f.Session); refused = false; } catch (NotSupportedException) { refused = true; }
            check(refused && !ProjectFeatureAvailability.Supports(f.Session, "DisguiseUnlock"), "DisguiseService_SunMoonNotOffered");
        }
    }

    private static byte[] Crr(byte[] crr, byte[] oldCro, byte[] newCro) =>
        RareCandyMultiUsePatch.ReplaceCrrEntry(crr, SHA256.HashData(oldCro.AsSpan(0, 0x80)), SHA256.HashData(newCro.AsSpan(0, 0x80)));

    /// <summary>Original RomFS of US and UM, ExeFS of UM (for Level Caps and Mega Ability Sync). Read only; in memory and temporary fixtures.</summary>
    internal static void RunReal(string usRomfs, string umRomfs, string umExefs, Action<bool, string> check)
    {
        foreach (var (romfs, title, g) in new[] { (usRomfs, US, "US"), (umRomfs, UM, "UM") })
        {
            byte[] battle = File.ReadAllBytes(Path.Combine(romfs, "Battle.cro")), crr = File.ReadAllBytes(Path.Combine(romfs, ".crr", "static.crr"));
            var first = Dg.Inspect(title, battle, crr);
            check(first.State == MultitypeUnlockState.Original && first.Report.CanApply, "DisguiseReal_OriginalInstallable_" + g);
            var on = Dg.Install(title, battle, crr);
            int block = on.Battle.AsSpan().IndexOf("DGDISG01"u8) - 0xF0;
            check(Dg.Inspect(title, on.Battle, on.Crr).State == MultitypeUnlockState.Installed && on.Battle.AsSpan(block, 0xF0).SequenceEqual(Dg.RoutineAt(block)), "DisguiseReal_InstalledRecognised_" + g);
            try { Dg.Install(title, on.Battle, on.Crr); check(false, "DisguiseReal_DoubleInstallRefused_" + g); } catch (InvalidDataException) { check(true, "DisguiseReal_DoubleInstallRefused_" + g); }
            var off = Dg.Remove(title, on.Battle, on.Crr);
            check(Dg.Inspect(title, off.Battle, off.Crr).State == MultitypeUnlockState.Original && Dg.Hooks.All(h => BitConverter.ToUInt32(off.Battle, h.Offset) == 0xE2401C03), "DisguiseReal_RemoveRestoresInstructions_" + g);
            var again = Dg.Install(title, off.Battle, off.Crr);
            check(again.Battle.SequenceEqual(on.Battle) && again.Crr.SequenceEqual(on.Crr), "DisguiseReal_ReinstallReusesBlock_" + g);
            byte[] foreign = (byte[])battle.Clone(); BitConverter.GetBytes(0xE320F000u).CopyTo(foreign, 0xDE078);
            var tmp = Dg.Inspect(title, foreign, crr);
            check(!tmp.Report.CanApply, "DisguiseReal_ForeignSiteRefused_" + g);
        }
        // Coexistence with the other Battle.cro patches (UM files).
        byte[] b0 = File.ReadAllBytes(Path.Combine(umRomfs, "Battle.cro")), c0 = File.ReadAllBytes(Path.Combine(umRomfs, ".crr", "static.crr"));
        byte[] code = File.ReadAllBytes(Path.Combine(umExefs, "code.bin")), crs = File.ReadAllBytes(Path.Combine(umRomfs, "static.crs"));
        var dg = Dg.Install(UM, b0, c0);
        var capsAfter = LevelCapPatch.InstallManaged(dg.Battle, code, LevelCapTable.Default());
        check(capsAfter.Success && Dg.Inspect(UM, capsAfter.BattleCro, Crr(dg.Crr, dg.Battle, capsAfter.BattleCro)).State == MultitypeUnlockState.Installed, "DisguiseReal_LevelCapsAfterDisguise");
        var capsFirst = LevelCapPatch.InstallManaged(b0, code, LevelCapTable.Default());
        var dgAfterCaps = Dg.Install(UM, capsFirst.BattleCro, Crr(c0, b0, capsFirst.BattleCro));
        check(LevelCapPatch.InspectCapability(dgAfterCaps.Battle, capsFirst.CodeBin).Level is PatchCapabilityLevel.Verified or PatchCapabilityLevel.CompatibleByAdaptation, "DisguiseReal_DisguiseAfterLevelCaps");
        check(MegaAbilitySyncPatch.TryResolveCodeAddresses(crs, code, out var addresses, out _), "DisguiseReal_MegaAddresses");
        check(MegaAbilitySyncPatch.TryInstall(dg.Battle, addresses, MegaAbilitySyncProfile.Usum, out var withMega, out _) &&
            Dg.Inspect(UM, withMega, Crr(dg.Crr, dg.Battle, withMega)).State == MultitypeUnlockState.Installed, "DisguiseReal_MegaSyncAfterDisguise");
        bool megaOk = MegaAbilitySyncPatch.TryInstall(b0, addresses, MegaAbilitySyncProfile.Usum, out var megaFirst, out _);
        var dgAfterMega = Dg.Install(UM, megaFirst, Crr(c0, b0, megaFirst));
        check(megaOk && Dg.Inspect(UM, dgAfterMega.Battle, dgAfterMega.Crr).State == MultitypeUnlockState.Installed &&
            MegaAbilitySyncPatch.Inspect(dgAfterMega.Battle, addresses, MegaAbilitySyncProfile.Usum).State == MegaAbilitySyncState.Installed, "DisguiseReal_DisguiseAfterMegaSync");
        check(GamePersistentItemsService.InspectCapability(dg.Battle).CanApply, "DisguiseReal_PersistentItemsStillInstallable");
        // Editor with history, Global Template and undo on a temporary project.
        using var state = new TestState();
        using var f = new Fixture(pk3DS.Core.GameVersion.USUM);
        string battlePath = Path.Combine(f.Game.RomFS, "Battle.cro"), crrPath = Path.Combine(f.Game.RomFS, ".crr", "static.crr");
        Directory.CreateDirectory(Path.GetDirectoryName(crrPath)!); File.WriteAllBytes(battlePath, b0); File.WriteAllBytes(crrPath, c0);
        File.WriteAllBytes(Path.Combine(f.Session.ProjectRoot, "HeaderNCCH0.bin"), Ncch(UM));
        var service = new GameDisguiseUnlockService(f.Session);
        check(EditorValues.Flatten(service.Read(1))["Enable"] == 0, "DisguiseService_OffByDefault");
        service.Save(1, new Dictionary<string, int> { ["Enable"] = 1 });
        byte[] installed = File.ReadAllBytes(battlePath);
        var doc = GlobalTemplateDocument.Empty("USUM", 7); doc.SetSection("ProgressiveApp", new System.Text.Json.Nodes.JsonObject { ["PartialSnapshot"] = true }); doc.MergeHistoryActions(f.Session.History);
        check(ManualOperations.Read(doc).Any(o => o["Payload"]?["Editor"]?.GetValue<string>() == nameof(GameDisguiseUnlockService)), "DisguiseService_CapturedForGlobalTemplate");
        RestorePoints.Undo(f.Session.History, f.Session.ProjectRoot, f.Session.History.Read().Entries.Last().Id);
        check(File.ReadAllBytes(battlePath).SequenceEqual(b0) && File.ReadAllBytes(crrPath).SequenceEqual(c0), "DisguiseService_UndoRestoresExactFiles");
        ManualEditTemplate.Apply(f.Session, doc);
        check(File.ReadAllBytes(battlePath).SequenceEqual(installed), "DisguiseService_GlobalTemplateReplay");
        new GameDisguiseUnlockService(f.Session).Save(1, new Dictionary<string, int> { ["Enable"] = 0 });
        check(EditorValues.Flatten(new GameDisguiseUnlockService(f.Session).Read(1))["Enable"] == 0, "DisguiseService_DisableThroughEditor");
        AssistedIntegrity(umRomfs, megaFirst, b0, c0, check);
    }

    /// <summary>
    /// HOTFIX-02. Battle.cro changed by an accredited patch (Mega Ability Sync) whose static.crr entry was not updated, in a temporary
    /// project with the complete CRO inventory of UM. Originals are only read.
    /// </summary>
    private static void AssistedIntegrity(string umRomfs, byte[] megaBattle, byte[] b0, byte[] c0, Action<bool, string> check)
    {
        const string R = GameDisguiseUnlockService.RepairKey;
        var on = new Dictionary<string, int> { ["Enable"] = 1, [R] = 1 };
        using var state = new TestState();
        using var f = new Fixture(pk3DS.Core.GameVersion.USUM);
        foreach (string cro in Directory.GetFiles(umRomfs, "*.cro")) File.Copy(cro, Path.Combine(f.Game.RomFS, Path.GetFileName(cro)), true);
        string battlePath = Path.Combine(f.Game.RomFS, "Battle.cro"), crrPath = Path.Combine(f.Game.RomFS, ".crr", "static.crr");
        Directory.CreateDirectory(Path.GetDirectoryName(crrPath)!); File.WriteAllBytes(crrPath, c0);
        File.WriteAllBytes(Path.Combine(f.Session.ProjectRoot, "HeaderNCCH0.bin"), Ncch(UM));
        string other = Directory.GetFiles(f.Game.RomFS, "*.cro").First(p => !Path.GetFileName(p).Equals("Battle.cro", StringComparison.OrdinalIgnoreCase));
        byte[] otherBytes = File.ReadAllBytes(other);
        bool Same(byte[] battle, byte[] crr) => File.ReadAllBytes(battlePath).SequenceEqual(battle) && File.ReadAllBytes(crrPath).SequenceEqual(crr);
        string? Error(Action act) { try { act(); return null; } catch (Exception e) when (e is InvalidDataException or IOException or InvalidOperationException) { return e.Message; } }

        // Correct integrity: no repair entries even with the option on.
        File.WriteAllBytes(battlePath, b0);
        var clean = new GameDisguiseUnlockService(f.Session).Preview(on, [1]);
        check(!clean.Parameters.ContainsKey("IntegrityRepair") && clean.Changes.Count == 2, "DisguiseIntegrity_CorrectNoRepair");

        // Stale static.crr: offered, but only with the explicit option; the preview lists the repaired resources.
        File.WriteAllBytes(battlePath, megaBattle);
        var service = new GameDisguiseUnlockService(f.Session);
        check(EditorValues.Flatten(service.Read(1))["Enable"] == 0 && EditorValues.Flatten(service.RandomOptions)[R] == 0, "DisguiseIntegrity_RepairOffByDefault");
        string? refused = Error(() => service.Preview(new Dictionary<string, int> { ["Enable"] = 1 }, [1]));
        check(refused is not null && refused.Contains("Integridad CRO/CRR") && refused.Contains("static.crr") && Same(megaBattle, c0), "DisguiseIntegrity_NoSilentRepair");
        string? record = Error(() => service.Save(1, new Dictionary<string, int> { ["Enable"] = 1 }));
        check(record is not null && Same(megaBattle, c0) && f.Session.History.Read().Entries.Count == 0, "DisguiseIntegrity_ExistingRecipesNeverRepair");
        check(Error(() => service.Save(1, on)) is not null && Same(megaBattle, c0) && f.Session.History.Read().Entries.Count == 0, "DisguiseIntegrity_SaveIgnoresRepairOption");
        using (HistoryCapture.Suppress())
            check(Error(() => service.Preview(on, [1])) is { } replay && replay.Contains("no se reproduce desde recetas") && Same(megaBattle, c0), "DisguiseIntegrity_RecipeReplayNeverRepairs");
        var proposal = service.Preview(on, [1]);
        check(proposal.Changes.Any(c => c.Name.Contains("static.crr · entrada de Battle.cro")) && proposal.Changes.Any(c => c.Name.Contains("alcance"))
            && proposal.Parameters[R] == "1" && proposal.Files.Count == 2 && Same(megaBattle, c0), "DisguiseIntegrity_PreviewShowsRepairWithoutWriting");
        // Cancel: a discarded proposal writes nothing.
        check(Same(megaBattle, c0) && f.Session.History.Read().Entries.Count == 0, "DisguiseIntegrity_CancelWritesNothing");
        // Expired: another CRO of the inventory changed, or the inventory grew.
        byte[] touched = (byte[])otherBytes.Clone(); touched[^1] ^= 1; File.WriteAllBytes(other, touched);
        check(Error(() => service.Apply(proposal)) is not null && Same(megaBattle, c0), "DisguiseIntegrity_ExpiredByOtherCro");
        File.WriteAllBytes(other, otherBytes);
        string extra = Path.Combine(f.Game.RomFS, "Extra.cro"); File.WriteAllBytes(extra, otherBytes);
        check(Error(() => service.Apply(proposal)) is not null && Same(megaBattle, c0), "DisguiseIntegrity_ExpiredByInventory");
        File.Delete(extra);
        // Failure: static.crr held by another process; nothing is written, not even Battle.cro.
        using (new FileStream(crrPath, FileMode.Open, FileAccess.Read, FileShare.None))
            check(Error(() => service.Apply(proposal)) is not null, "DisguiseIntegrity_FailureRaised");
        check(Same(megaBattle, c0) && f.Session.History.Read().Entries.Count == 0, "DisguiseIntegrity_FailureWritesNothing");
        // One transaction: repair and install in a single history entry.
        service.Apply(proposal);
        byte[] installedBattle = File.ReadAllBytes(battlePath), installedCrr = File.ReadAllBytes(crrPath);
        var entries = f.Session.History.Read().Entries;
        check(entries.Count == 1 && Dg.Inspect(UM, installedBattle, installedCrr).State == MultitypeUnlockState.Installed, "DisguiseIntegrity_RepairAndInstallOneEntry");
        // Historial V3 keeps the permission and the effective repair, and does not claim exact reproduction (P1.4).
        var p = entries[^1].Parameters;
        var v3 = HistoryRegistryCapture.Describe(f.Session.ProjectRoot, "USUM", entries[^1].Module, entries[^1].Action, p, [], [new FileChange(battlePath, megaBattle, installedBattle), new FileChange(crrPath, c0, installedCrr)]);
        check(p[R] == "1" && p["IntegrityRepair"].Contains("static.crr") && p["IntegrityInventory"] == "132" && p["IntegrityBattleHeader"].Contains(" -> ")
            && v3 is { Type: "patch.disguise", Coverage: "partial" } && v3.Potential == "none" && v3.Reason is not null && v3.Config["Parameters"]![R]!.GetValue<string>() == "1"
            && v3.Config["Parameters"]!["IntegrityRepair"] is not null, "DisguiseIntegrity_HistoryV3KeepsRepairWithoutExactClaim");
        check(CroIntegrityAssist.Plan("Battle.cro", installedBattle, Directory.GetFiles(f.Game.RomFS, "*.cro").Where(p => !Path.GetFileName(p).Equals("Battle.cro", StringComparison.OrdinalIgnoreCase)).Select(File.ReadAllBytes).ToArray(), installedCrr).Status
            == CroIntegrityStatus.Correct && File.ReadAllBytes(other).SequenceEqual(otherBytes), "DisguiseIntegrity_ResultFullyCreditedOthersUntouched");
        // Idempotent: the same request is now a no-op.
        var again = new GameDisguiseUnlockService(f.Session);
        check(EditorValues.Flatten(again.Read(1))["Enable"] == 1 && again.Preview(on, [1]).Files.Count == 0, "DisguiseIntegrity_Idempotent");
        // Undo restores the exact stale files.
        RestorePoints.Undo(f.Session.History, f.Session.ProjectRoot, entries[^1].Id);
        check(Same(megaBattle, c0), "DisguiseIntegrity_UndoExact");

        // Already installed with stale integrity: never a silent no-op; without permission it refuses, with it the repair is the whole proposal.
        File.WriteAllBytes(battlePath, installedBattle);
        var installed = new GameDisguiseUnlockService(f.Session);
        check(Error(() => installed.Preview(new Dictionary<string, int> { ["Enable"] = 1 }, [1])) is { } already && already.Contains("ya está instalado") && Same(installedBattle, c0), "DisguiseIntegrity_InstalledStaleRefusedWithoutPermission");
        var only = installed.Preview(on, [1]);
        installed.Apply(only);
        check(only.Parameters.ContainsKey("IntegrityOnly") && File.ReadAllBytes(battlePath).SequenceEqual(installedBattle) && File.ReadAllBytes(crrPath).SequenceEqual(installedCrr), "DisguiseIntegrity_InstalledStaleRepairOnly");
        RestorePoints.Undo(f.Session.History, f.Session.ProjectRoot, f.Session.History.Read().Entries[^1].Id);
        check(Same(installedBattle, c0), "DisguiseIntegrity_InstalledStaleUndoExact");

        // Stale inline hashes as well (code hash zeroed): both repairs, still one entry.
        byte[] inner = (byte[])megaBattle.Clone(); inner.AsSpan(0x20, 0x20).Clear(); File.WriteAllBytes(battlePath, inner);
        var innerService = new GameDisguiseUnlockService(f.Session);
        var innerProposal = innerService.Preview(on, [1]);
        check(innerProposal.Changes.Count(c => c.Name.StartsWith("Integridad CRO/CRR · ") && !c.Name.Contains("alcance")) == 2, "DisguiseIntegrity_InlineHashesListed");
        innerService.Apply(innerProposal);
        check(Dg.Inspect(UM, File.ReadAllBytes(battlePath), File.ReadAllBytes(crrPath)).State == MultitypeUnlockState.Installed, "DisguiseIntegrity_InlineHashesInstalled");
        RestorePoints.Undo(f.Session.History, f.Session.ProjectRoot, f.Session.History.Read().Entries[^1].Id);
        check(Same(inner, c0), "DisguiseIntegrity_InlineHashesUndoExact");

        // Incompatible code: a foreign instruction at a Disfraz site, with stale or valid hashes, is never accredited by the repair.
        byte[] foreign = (byte[])megaBattle.Clone(); BitConverter.GetBytes(0xE320F000u).CopyTo(foreign, 0xDE078);
        foreach (var (battle, crr, name) in new[] { (foreign, c0, "Stale"), (CroIntegrity.Rebuild(foreign), Crr(c0, b0, CroIntegrity.Rebuild(foreign)), "Valid") })
        {
            File.WriteAllBytes(battlePath, battle); File.WriteAllBytes(crrPath, crr);
            string? why = Error(() => new GameDisguiseUnlockService(f.Session));
            check(why is not null && why.Contains("No se modificó ningún archivo") && Same(battle, crr), "DisguiseIntegrity_IncompatibleCodeRefused_" + name);
        }
        // Invalid CRR inventory (one CRO missing from RomFS): not repairable here.
        File.WriteAllBytes(battlePath, megaBattle); File.WriteAllBytes(crrPath, c0); File.Delete(other);
        string? inventory = Error(() => new GameDisguiseUnlockService(f.Session));
        check(inventory is not null && inventory.Contains("Inventario CRR inválido") && Same(megaBattle, c0), "DisguiseIntegrity_InvalidInventoryRefused");
    }
}
