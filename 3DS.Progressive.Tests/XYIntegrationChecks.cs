using System.IO;
using System.Text.Json.Nodes;
using ThreeDS.Progressive.Services;

/// <summary>Synthetic X/Y integration checks (Player Level Caps patch, recipe contract, trainer classes). No ROM data.</summary>
internal static class XYIntegrationChecks
{
    private static void Put(byte[] b, int at, uint v) => BitConverter.GetBytes(v).CopyTo(b, at);
    private static uint Word(byte[] b, int at) => BitConverter.ToUInt32(b, at);

    private static byte[] Code()
    {
        var code = new byte[0x4EB000];
        foreach (var h in Gen6XYPlayerCapsPatch.Hooks) Put(code, h.At, h.Original);
        Put(code, Gen6XYPlayerCapsPatch.Clamp, Gen6XYPlayerCapsPatch.ClampOriginal);
        foreach (int at in Gen6MintRuntimeDependencies.FriendshipThresholds) Put(code, at, Gen6MintRuntimeDependencies.FriendshipOriginal);
        return code;
    }
    private static byte[] Battle()
    {
        var cro = new byte[0xDD000];
        Put(cro, 0xC8, 0xDC00C); Put(cro, 0xDC010, Gen6XYPlayerCapsPatch.TextSizeOriginal); Put(cro, Gen6XYPlayerCapsPatch.BattleHook, Gen6XYPlayerCapsPatch.BattleHookOriginal);
        return cro;
    }
    private static byte[] Exheader()
    {
        var ex = new byte[0x800]; Put(ex, 0x10, 0x100000); Put(ex, 0x14, 0x43C); Put(ex, 0x18, Gen6XYPlayerCapsPatch.Start); return ex;
    }

    internal static void Run(Action<bool, string> check, Action<Action, string> reject)
    {
        int[] caps = [16, 30, 37, 45, 47, 52, 65, 78, 82, 85];
        // code.bin: exact payload, hooks and clamp; normalization restores the original words.
        byte[] code = Code();
        check(Gen6XYPlayerCapsPatch.InspectCode(code, out _) == Gen6XYPlayerCapsPatch.State.Original, "XYCaps_OriginalCodeRecognized");
        byte[] installed = Gen6XYPlayerCapsPatch.PatchCode(code, caps);
        check(Gen6XYPlayerCapsPatch.InspectCode(installed, out var read) == Gen6XYPlayerCapsPatch.State.Installed && read!.SequenceEqual(caps), "XYCaps_InstalledCodeReadsItsTable");
        check(Gen6XYPlayerCapsPatch.NormalizeCode(installed).AsSpan().SequenceEqual(code), "XYCaps_NormalizationRestoresEveryOriginalByte");
        check(installed.AsSpan(Gen6XYPlayerCapsPatch.Start, Gen6XYPlayerCapsPatch.Size).ToArray().Take(Gen6XYPlayerCapsPatch.Table).SequenceEqual(Gen6XYPlayerCapsPatch.Template().Take(Gen6XYPlayerCapsPatch.Table)),
            "XYCaps_PayloadIsTheAcceptedTemplate");
        var partial = (byte[])code.Clone(); var hook = Gen6XYPlayerCapsPatch.Hooks[0]; Put(partial, hook.At, Gen6XYPlayerCapsPatch.Bl(hook.At, hook.Target));
        check(Gen6XYPlayerCapsPatch.InspectCode(partial, out _) == Gen6XYPlayerCapsPatch.State.Partial, "XYCaps_PartialInstallIsPartial");
        reject(() => Gen6XYPlayerCapsPatch.NormalizeCode(partial), "XYCaps_PartialInstallIsNotNormalized");
        var foreign = (byte[])code.Clone(); Put(foreign, hook.At, 0xE1A00000);
        reject(() => Gen6XYPlayerCapsPatch.InspectCode(foreign, out _), "XYCaps_UnknownInstructionAtHookRejected");
        var occupied = (byte[])code.Clone(); occupied[Gen6XYPlayerCapsPatch.Start + 200] = 1;
        reject(() => Gen6XYPlayerCapsPatch.InspectCode(occupied, out _), "XYCaps_OccupiedArenaRejected");
        var tail = (byte[])installed.Clone(); tail[Gen6XYPlayerCapsPatch.Start + Gen6XYPlayerCapsPatch.Size + 2] = 7;
        reject(() => Gen6XYPlayerCapsPatch.InspectCode(tail, out _), "XYCaps_ForeignBytesAfterPayloadRejected");
        reject(() => Gen6XYPlayerCapsPatch.ValidateCaps([16, 30, 29, 45, 47, 52, 65, 78, 82, 85]), "XYCaps_DescendingCapsRejected");
        reject(() => Gen6XYPlayerCapsPatch.ValidateCaps([0, 30, 37, 45, 47, 52, 65, 78, 82, 85]), "XYCaps_ZeroCapRejected");
        reject(() => Gen6XYPlayerCapsPatch.ValidateCaps([16, 30, 37]), "XYCaps_ShortTableRejected");
        reject(() => Gen6XYPlayerCapsPatch.PatchCode(installed, caps), "XYCaps_InstallRequiresOriginalCode");

        // DllBattle.cro and ExHeader.
        byte[] battle = Battle();
        check(Gen6XYPlayerCapsPatch.InspectBattle(battle) == Gen6XYPlayerCapsPatch.State.Original, "XYCaps_OriginalBattleRecognized");
        var bridged = (byte[])battle.Clone();
        uint[] words = [0xE92D5000, 0xE59FC004, 0xE12FFF3C, 0xE8BD9000, 0x0053BEE4];
        for (int i = 0; i < words.Length; i++) Put(bridged, Gen6XYPlayerCapsPatch.Bridge + i * 4, words[i]);
        Put(bridged, Gen6XYPlayerCapsPatch.BattleHook, Gen6XYPlayerCapsPatch.Bl(Gen6XYPlayerCapsPatch.BattleHook, Gen6XYPlayerCapsPatch.Bridge)); Put(bridged, 0xDC010, 0xCD214);
        check(Gen6XYPlayerCapsPatch.InspectBattle(bridged) == Gen6XYPlayerCapsPatch.State.Installed && Gen6XYPlayerCapsPatch.TextSizeInstalled == 0xCD214, "XYCaps_InstalledBattleUsesTheAlignedSegmentEnd");
        check(Gen6XYPlayerCapsPatch.NormalizeBattle(bridged).AsSpan().SequenceEqual(battle), "XYCaps_BattleNormalizationRestoresOriginalBytes");
        var half = (byte[])battle.Clone(); Put(half, 0xDC010, 0xCD214);
        check(Gen6XYPlayerCapsPatch.InspectBattle(half) == Gen6XYPlayerCapsPatch.State.Partial, "XYCaps_BattleMixtureIsPartial");
        var otherSize = (byte[])battle.Clone(); Put(otherSize, 0xDC010, 0xCD210);
        reject(() => Gen6XYPlayerCapsPatch.InspectBattle(otherSize), "XYCaps_UnknownSegmentSizeRejected");
        byte[] ex = Exheader(), extended = Gen6XYPlayerCapsPatch.PatchExheader(ex, true);
        check(Gen6XYPlayerCapsPatch.InspectExheader(ex) == Gen6XYPlayerCapsPatch.State.Original && Gen6XYPlayerCapsPatch.InspectExheader(extended) == Gen6XYPlayerCapsPatch.State.Installed
            && Gen6XYPlayerCapsPatch.NormalizeExheader(extended).AsSpan().SequenceEqual(ex), "XYCaps_ExheaderCodeSizeRoundTrip");
        // Contract shape normalization: only an exact installation is reverted; foreign content is left to the shape hash.
        var foreignBattle = (byte[])battle.Clone(); Put(foreignBattle, Gen6XYPlayerCapsPatch.BattleHook, 0xE1A00000);
        check(ReferenceEquals(Gen6XYPlayerCapsPatch.RevertBattleIfInstalled(foreignBattle), foreignBattle) && Gen6XYPlayerCapsPatch.RevertBattleIfInstalled(bridged).AsSpan().SequenceEqual(battle)
            && ReferenceEquals(Gen6XYPlayerCapsPatch.RevertCodeIfInstalled(partial), partial) && Gen6XYPlayerCapsPatch.RevertCodeIfInstalled(installed).AsSpan().SequenceEqual(code),
            "XYContract_ShapeNormalizationRevertsOnlyAnExactInstall");
        Gen6XYPlayerCapsPatch.RequireConsistent(code, battle, ex); Gen6XYPlayerCapsPatch.RequireConsistent(installed, bridged, extended); Gen6XYPlayerCapsPatch.RequireConsistent(code, foreignBattle, ex);
        check(true, "XYContract_ConsistentStatesAccepted");
        reject(() => Gen6XYPlayerCapsPatch.RequireConsistent(installed, battle, extended), "XYContract_CapsMissingInBattleRejected");
        reject(() => Gen6XYPlayerCapsPatch.RequireConsistent(code, bridged, ex), "XYContract_CapsOnlyInBattleRejected");
        reject(() => Gen6XYPlayerCapsPatch.RequireConsistent(partial, battle, ex), "XYContract_PartialCodeRejected");
        check(Gen6XYPlayerCapsPatch.Inspect(installed, bridged, extended, out var all) == Gen6XYPlayerCapsPatch.State.Installed && all!.SequenceEqual(caps)
            && Gen6XYPlayerCapsPatch.Inspect(installed, battle, extended, out _) == Gen6XYPlayerCapsPatch.State.Partial, "XYCaps_ThreeResourcesMustAgree");

        // Mega Ability Sync: the five calls, the block and the segment size, all or none, with or without the caps bridge.
        byte[] syncless = Battle(); foreach (var s in Gen6MegaAbilitySyncPatch.Sites) Put(syncless, s.At, s.Original);
        byte[] capsOnly = (byte[])syncless.Clone(); bridged.AsSpan(Gen6XYPlayerCapsPatch.Bridge, Gen6XYPlayerCapsPatch.BridgeSize).CopyTo(capsOnly.AsSpan(Gen6XYPlayerCapsPatch.Bridge));
        Put(capsOnly, Gen6XYPlayerCapsPatch.BattleHook, Gen6XYPlayerCapsPatch.Bl(Gen6XYPlayerCapsPatch.BattleHook, Gen6XYPlayerCapsPatch.Bridge)); Put(capsOnly, 0xDC010, Gen6XYPlayerCapsPatch.TextSizeInstalled);
        byte[] Sync(byte[] source)
        {
            // The hash rebuild needs a real module; the bytes of the patch are the ones Patch writes.
            var cro = (byte[])source.Clone(); foreach (var s in Gen6MegaAbilitySyncPatch.Sites) Put(cro, s.At, Gen6XYPlayerCapsPatch.Bl(s.At, s.Target));
            for (int i = 0; i < Gen6MegaAbilitySyncPatch.Words.Count; i++) Put(cro, Gen6MegaAbilitySyncPatch.Base + 4 * i, Gen6MegaAbilitySyncPatch.Words[i]);
            Put(cro, 0xDC010, Gen6MegaAbilitySyncPatch.TextSize); return cro;
        }
        foreach (var (name, original) in new[] { ("WithoutCaps", syncless), ("WithCaps", capsOnly) })
        {
            byte[] synced6 = Sync(original);
            check(Gen6MegaAbilitySyncPatch.Inspect(original) == Gen6MegaAbilitySyncPatch.State.Original && Gen6MegaAbilitySyncPatch.Inspect(synced6) == Gen6MegaAbilitySyncPatch.State.Installed
                && Gen6MegaAbilitySyncPatch.Revert(synced6).AsSpan().SequenceEqual(original) && ReferenceEquals(Gen6MegaAbilitySyncPatch.Revert(original), original), "XYMegaSync_RevertRestoresEveryByte" + name);
            check(Gen6XYPlayerCapsPatch.InspectBattle(synced6) == Gen6XYPlayerCapsPatch.InspectBattle(original) && Gen6XYPlayerCapsPatch.RevertBattleIfInstalled(Gen6MegaAbilitySyncPatch.Revert(synced6)).AsSpan().SequenceEqual(syncless),
                "XYMegaSync_CapsAreReadUnderIt" + name);
            var half6 = (byte[])synced6.Clone(); Put(half6, Gen6MegaAbilitySyncPatch.Sites[2].At, Gen6MegaAbilitySyncPatch.Sites[2].Original);
            var touched = (byte[])synced6.Clone(); touched[Gen6MegaAbilitySyncPatch.Base + 40] ^= 1;
            check(Gen6MegaAbilitySyncPatch.Inspect(half6) == Gen6MegaAbilitySyncPatch.State.Partial && Gen6MegaAbilitySyncPatch.Inspect(touched) == Gen6MegaAbilitySyncPatch.State.Partial
                && ReferenceEquals(Gen6MegaAbilitySyncPatch.Revert(touched), touched), "XYMegaSync_AMixtureIsPartialAndNeverReverted" + name);
        }
        var alien = (byte[])syncless.Clone(); Put(alien, Gen6MegaAbilitySyncPatch.Sites[0].At, 0xE1A00000);
        reject(() => Gen6MegaAbilitySyncPatch.Inspect(alien), "XYMegaSync_UnknownInstructionAtACallRejected");
        check(Gen6MegaAbilitySyncPatch.Base >= Gen6XYPlayerCapsPatch.Bridge + Gen6XYPlayerCapsPatch.BridgeSize && Gen6MegaAbilitySyncPatch.Base + Gen6MegaAbilitySyncPatch.Size <= Gen6MegaAbilitySyncPatch.PaddingEnd,
            "XYMegaSync_BlockLiesBetweenTheBridgeAndTheSegmentEnd");

        // Portable native operations: X and Y only, no conditions, and only the installers (or shops that only append items).
        ProfileV2Operation Op(string type, JsonObject config, params string[] requires) => new("op", type, "", type, config, new(ProfileOperationRegistry.RngNone), [], requires, [], [], [], null!, null!, "");
        var shop = new JsonObject { ["ManualBeforeRules"] = new JsonObject { ["Edits"] = new JsonArray(new JsonObject { ["Field"] = "AddSlot" }) } };
        var editedShop = new JsonObject { ["ManualBeforeRules"] = new JsonObject { ["Edits"] = new JsonArray(new JsonObject { ["Field"] = "AddSlot" }, new JsonObject { ["Field"] = "Item 3" }) } };
        const string portable = ProfilePortable.Capability;
        check(new[] { "patch.catch-zones", "patch.player-level-caps", "patch.nature-mints", "patch.nature-mints-icons", "patch.persistent-items", "patch.mega-ability-sync" }
            .All(t => ProfilePortable.Unconditional(Op(t, [], portable)) && !ProfilePortable.Unconditional(Op(t, []))), "XYPortable_InstallersNeedTheDeclaration");
        check(ProfilePortable.Unconditional(Op("shops.randomize", shop, portable)) && !ProfilePortable.Admits("shops.randomize", editedShop) && !ProfilePortable.Admits("shops.randomize", [])
            && !ProfilePortable.Admits("patch.shiny-rate", []), "XYPortable_OnlyShopsThatAppendItems");
        check(ProfilePortable.Unconditional(Op("patch.cro-integrity", [])), "XYPortable_TheCroRepairNeverHasByteConditions");
        check(ProfilePortable.Problem(Op("patch.catch-zones", [], portable), "XY") is null && ProfilePortable.Problem(Op("patch.catch-zones", [], portable), "ORAS") is not null
            && ProfilePortable.Problem(Op("patch.shiny-rate", [], portable), "XY") is not null, "XYPortable_OnlyXY");
        var bound = new JsonObject { ["Parameters"] = new JsonObject { ["Enable"] = "1", ["TitleId"] = "0004000000055D00", ["SourceSHA256"] = "A", ["ResultSHA256"] = "B" } };
        check(ProfilePortable.Configuration("patch.persistent-items", bound)["Parameters"]!.ToJsonString() == "{\"Enable\":\"1\"}" && bound["Parameters"]!.AsObject().Count == 4, "XYPortable_DropsTheTitleAndTheBytes");
        // The root folders have two names (this application's extraction and other tools'): one resource.
        var there = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "ExtractedRomFS/a/1/1/8", "ExtractedExeFS/.code.bin" };
        string Found(string name) => ProjectFileNames.Resolve(name, f => there.Contains(f.Replace('\\', '/'))).Replace('\\', '/');
        check(Found("RomFS/a/1/1/8") == "ExtractedRomFS/a/1/1/8" && Found("ExeFS/code.bin") == "ExtractedExeFS/.code.bin"
            && Found("RomFS/a/9/9/9") == "RomFS/a/9/9/9" && ProjectFileNames.Same("RomFS/a/1/1/8", "ExtractedRomFS/a/1/1/8")
            && !ProjectFileNames.Same("RomFS/a/1/1/8", "ExtractedRomFS/a/1/1/9") && ProjectFileNames.Identity("ExtractedExeFS\\.code.bin") == ProjectFileNames.Identity("ExeFS/code.bin"), "XYPortable_ExtractionFolderNamesAreOneResource");

        // Friendship evolution thresholds: typed immediate only.
        var friendship = (byte[])code.Clone(); Put(friendship, Gen6MintRuntimeDependencies.FriendshipThresholds[1], 0xE3500064);
        check(Gen6MintRuntimeDependencies.NormalizeFriendshipThresholds(friendship).AsSpan().SequenceEqual(code) && ReferenceEquals(Gen6MintRuntimeDependencies.NormalizeFriendshipThresholds(code), code),
            "XYContract_FriendshipThresholdIsATypedEdit");
        var zero = (byte[])code.Clone(); Put(zero, Gen6MintRuntimeDependencies.FriendshipThresholds[0], 0xE3500000);
        var other = (byte[])code.Clone(); Put(other, Gen6MintRuntimeDependencies.FriendshipThresholds[2], 0xE3510064);
        reject(() => Gen6MintRuntimeDependencies.NormalizeFriendshipThresholds(zero), "XYContract_ZeroFriendshipThresholdRejected");
        reject(() => Gen6MintRuntimeDependencies.NormalizeFriendshipThresholds(other), "XYContract_OtherInstructionAtThresholdRejected");

        // Synchronization with Trainer Level Caps.
        int[] start = GameXYPlayerCapsService.OriginalAces;
        var synced = GameXYPlayerCapsService.FromTrainerRules(start, [(6, true, 16, 12), (76, true, 30, 25), (187, true, 80, 65), (269, true, 82, 65), (270, true, 0, 79), (276, true, 85, 68)], out int updated);
        check(synced[0] == 16 && synced[1] == 30 && synced[8] == 82 && synced[9] == 85 && updated == 4 && synced.SequenceEqual(synced.Order()), "XYCaps_SyncUsesRulesAndTheHighestEliteFour");
        var ace = GameXYPlayerCapsService.FromTrainerRules(start, [(21, true, 0, 40)], out _);
        check(ace[2] == 40 && ace[3] == 40 && ace[4] == 40, "XYCaps_SyncAceRuleUsesTheAceAndNeverGoesBackwards");
        var off = GameXYPlayerCapsService.FromTrainerRules(start, [(6, false, 50, 12)], out int none);
        check(off.SequenceEqual(start) && none == 0, "XYCaps_DisabledRulesDoNotSync");

        // Recipe contract.
        var good = new JsonObject { ["Caps"] = "16,30,37,45,47,52,65,78,82,85", ["Sync"] = "trainer-level-caps" };
        check(Gen6MintRecipeBridge.ReadCaps(good).Caps.SequenceEqual(caps), "XYRecipe_CapsParameterParsed");
        reject(() => Gen6MintRecipeBridge.ReadCaps(new JsonObject { ["Caps"] = "16,30" }), "XYRecipe_ShortCapsRejected");
        reject(() => Gen6MintRecipeBridge.ReadCaps(new JsonObject { ["Caps"] = "16,30,37,45,47,52,65,78,82,85", ["Extra"] = "1" }), "XYRecipe_UnknownParameterRejected");
        reject(() => Gen6MintRecipeBridge.ReadCaps(new JsonObject { ["Caps"] = "16,30,37,45,47,52,65,78,82,85", ["Sync"] = "dgd" }), "XYRecipe_UnknownSyncRejected");
        reject(() => Gen6MintRecipeBridge.ReadCaps(new JsonObject { ["Caps"] = "16,30,37,45,47,52,65,78,82,-5" }), "XYRecipe_NegativeCapRejected");
        // Batch seeds: a negative random draw must not abort the X/Y trainer replay; rng.seed keeps its exact sequence.
        string noSeed = Recipe("none", true), withSeed = noSeed.Replace("\"Actions\":[", "\"Actions\":[{\"Id\":\"rng.seed\",\"Parameters\":{\"value\":\"1234\"}},");
        check(pk3DS.Core.Modding.Research.Gen6MintExecutionContract.SeedForRom(noSeed, 0, -5) is >= 0 and var masked && masked == (-5 & 0x7fffffff)
            && pk3DS.Core.Modding.Research.Gen6MintExecutionContract.SeedForRom(noSeed, 1, 77) == 77, "XYRecipe_RandomBatchSeedIsNeverNegative");
        check(pk3DS.Core.Modding.Research.Gen6MintExecutionContract.SeedForRom(withSeed, 0, -5) == 1234 && pk3DS.Core.Modding.Research.Gen6MintExecutionContract.SeedForRom(withSeed, 1, -5) == (int)((1234u + 0x9E3779B9u) & 0x7fffffffu),
            "XYRecipe_SavedSeedSequenceUnchanged");
        var doc = GlobalTemplateDocument.Parse(Recipe("trainer-level-caps", true), "XY", 6);
        check(Gen6MintRecipeBridge.HasCaps(doc) && Gen6MintRecipeBridge.ResolveCaps(doc)[0] == 20 && Gen6MintRecipeBridge.ResolveCaps(doc)[8] == 88, "XYRecipe_SyncFollowsTheRecipeTrainerCaps");
        check(Gen6MintRecipeBridge.ResolveCaps(GlobalTemplateDocument.Parse(Recipe("none", true), "XY", 6)).SequenceEqual(caps), "XYRecipe_WithoutSyncKeepsTheStoredTable");
        check(Gen6MintRecipeBridge.ResolveCaps(GlobalTemplateDocument.Parse(Recipe("trainer-level-caps", false), "XY", 6)).SequenceEqual(caps), "XYRecipe_DisabledTrainerCapsKeepTheStoredTable");
        reject(() => Gen6MintRecipeBridge.ValidateDocument(GlobalTemplateDocument.Parse(Recipe("none", true).Replace("\"XY\"", "\"ORAS\""), "ORAS", 6)), "XYRecipe_CapsRequireXY");

        // Trainer classes: only the class byte changes.
        byte[] classes = GameXYTrainerClassService.OriginalClasses();
        var rnd = new Random(7); var records = new byte[785][]; records[0] = new byte[16];
        for (int i = 1; i < records.Length; i++) { records[i] = new byte[20]; rnd.NextBytes(records[i]); }
        var (restored, changes) = GameXYTrainerClassService.Restore(records);
        check(classes.Length == 785 && restored.Skip(1).Select((r, i) => r[1] == classes[i + 1]).All(v => v), "XYClasses_EveryClassRestored");
        check(restored.Zip(records).All(z => z.First.Where((b, i) => i != 1 && b != z.Second[i]).Count() == 0) && changes.Count > 0, "XYClasses_NoOtherByteChanges");
        check(GameXYTrainerClassService.Restore(restored).Changes.Count == 0, "XYClasses_Idempotent");
        reject(() => GameXYTrainerClassService.Restore(records.Take(700).ToArray()), "XYClasses_OtherRosterRejected");
        var odd = records.Select(r => (byte[])r.Clone()).ToArray(); odd[5] = new byte[24];
        reject(() => GameXYTrainerClassService.Restore(odd), "XYClasses_UnexpectedRecordSizeRejected");

        // Better Movesets chance from the interface (no TXT edit needed); null keeps the level template.
        var always = ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerBetterMovesetTemplate.FromChance(100);
        var never = ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerBetterMovesetTemplate.FromChance(0);
        check(Enumerable.Range(1, 100).All(l => always.ShouldApply(10, false, "", l) && always.ShouldApply(6, true, "GYM", l) && !never.ShouldApply(10, false, "", l)) && always.Warnings.Count == 0,
            "XYMoves_ChanceFromTheInterfaceCoversEveryLevel");
        var settings = new ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerMoveSettingsTemplate();
        check(settings.BetterMovesetChance is null, "XYMoves_OlderTemplatesKeepTheLevelTemplate");
        var json = System.Text.Json.JsonSerializer.Serialize(new ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerMoveSettingsTemplate { BetterMovesetChance = 70 });
        check(System.Text.Json.JsonSerializer.Deserialize<ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerMoveSettingsTemplate>(json)!.BetterMovesetChance == 70, "XYMoves_ChanceTravelsWithTheTrainerTemplate");
    }

    private static string Recipe(string sync, bool trainerCaps) => $$$"""
        {"Version":1,"ActionCoverageVersion":8,"Name":"t","Game":"XY","Generation":6,"RandSettings":[],"Assets":[],
         "Trainer":{"Version":1,"Name":"t","Game":"XY","LevelCaps":{"Enabled":{{{(trainerCaps ? "true" : "false")}}},"ApplyToPreviousTrainers":true,"StoryScaling":true,"PreviousTrainerGap":2,"ResetUnlistedTrainers":true,
           "Trainers":[{"TrainerID":6,"Use":true,"LevelCap":20,"CurrentAceLevel":12},{"TrainerID":187,"Use":true,"LevelCap":86,"CurrentAceLevel":65},{"TrainerID":271,"Use":true,"LevelCap":88,"CurrentAceLevel":65}]}},
         "Actions":[{"Id":"xy.player-level-caps","Parameters":{"Caps":"16,30,37,45,47,52,65,78,82,85","Sync":"{{{sync}}}"}}]}
        """;
}
