namespace ThreeDS.Progressive.Services;

/// <summary>
/// The inventory of every place of the 3DS application that writes the project history, tied to the operation types the
/// extension can record there. A source check fails when a file writes history without being listed here, or when a
/// listed file introduces an action identifier that is not classified. It says what is captured, not what can be
/// reproduced exactly.
/// </summary>
internal static class HistoryInventory
{
    internal enum Capture
    {
        /// <summary>Described completely.</summary>
        Complete,
        /// <summary>Described, but some cases are partial and say why.</summary>
        Partial,
        /// <summary>Recorded as local: it never travels in a profile.</summary>
        Local,
        /// <summary>Recorded with the reason why it cannot be reproduced.</summary>
        NotReproducible,
        /// <summary>Part of the infrastructure or a replay: it adds no operation of its own.</summary>
        Infrastructure,
    }
    internal sealed record Writer(string File,Capture Capture,params string[] Types);
    private static Writer Of(string file,Capture capture,params string[] types)=>new(file,capture,types);

    internal static readonly IReadOnlyList<Writer> Writers=
    [
        Of("ArchiveProjectEditor",Capture.Complete,"record.edit","statics.randomize","encounters.randomize","records.without-megas","evolutions.customize"),
        Of("AuthoredTemplate",Capture.Complete,"template.authored"),
        Of("GameCatchZoneService",Capture.Complete,"patch.catch-zones"),
        Of("GameCroIntegrityService",Capture.Complete,"patch.cro-integrity"),
        Of("GameCroRecipeService",Capture.NotReproducible,"patch.cro-recipes"),
        Of("GameDisguiseUnlockService",Capture.Complete,"patch.disguise"),
        Of("GameFieldItems6Service",Capture.Complete,"field-items.randomize","record.edit"),
        Of("GameFieldItemsService",Capture.Complete,"field-items.randomize","record.edit"),
        Of("GameGarcShuffleService",Capture.Local,"garc.shuffle"),
        Of("GameGen6MegaAbilitySyncService",Capture.Complete,"patch.mega-ability-sync"),
        Of("GameGen6PersistentItemsService",Capture.Complete,"patch.persistent-items"),
        Of("GameIconService",Capture.Local,"resource.replace"),
        Of("GameLevelUpService",Capture.Complete,"level-up-moves.randomize","level-up-moves.metronome","level-up-moves.pre-evolutions","record.edit"),
        Of("GameMachine6Service",Capture.Complete,"machines.randomize","machines.presets","record.edit"),
        Of("GameMachineTutorEdits",Capture.Complete,"tutors.randomize","record.edit"),
        Of("GameMachineTutorService",Capture.Partial,"machines.randomize","record.edit"),
        Of("GameMart6Service",Capture.Partial,"shops.randomize","shops.presets","record.edit"),
        Of("GameMartService",Capture.Partial,"shops.randomize","shops.presets","record.edit"),
        Of("GameMegaAbilitySyncService",Capture.Complete,"patch.mega-ability-sync"),
        Of("GameMegaUnlockService",Capture.Complete,"patch.mega-unlock"),
        Of("GameMoveBatchService",Capture.Complete,"moves.randomize","moves.metronome","template.csv"),
        Of("GameMoveService",Capture.Complete,"record.edit"),
        Of("GameMultitypeUnlockService",Capture.Complete,"patch.multitype"),
        Of("GameOPowerService",Capture.Complete,"patch.o-power"),
        Of("GamePersistentItemsService",Capture.Complete,"patch.persistent-items"),
        Of("GamePersonalBatchService",Capture.Complete,"personal.randomize","personal.modify","personal.ban-traps"),
        Of("GamePickupService",Capture.Complete,"pickup.randomize","record.edit"),
        Of("GamePlayerLevelCapService",Capture.Complete,"patch.player-level-caps"),
        Of("GameProjectSession",Capture.Complete,"record.edit"),
        Of("GameRareCandyMultiUseService",Capture.Complete,"patch.rare-candy"),
        Of("GameCodeTweaksService",Capture.Complete,"patch.code-tweaks"),
        Of("GameRksUnlockService",Capture.Complete,"patch.alpha-system"),
        Of("GameShinyRateService",Capture.Complete,"patch.shiny-rate"),
        Of("GameStaticEncounter6Service",Capture.Complete,"statics.randomize","record.edit"),
        Of("GameTextService",Capture.Local,"text.edit","text.randomize"),
        Of("GameTitleMovieService",Capture.Local,"resource.replace"),
        Of("GameTitleScreenService",Capture.Local,"resource.replace"),
        Of("GameTmCompatibilityService",Capture.Complete,"machines.compatibility"),
        Of("GameTrade6Service",Capture.Complete,"trades.randomize","trades.accept-any","record.edit"),
        Of("GameTradeDialogueService",Capture.Local,"text.edit"),
        Of("GameTutor6CompatibilityService",Capture.Complete,"tutors.compatibility"),
        Of("GameTutor6Service",Capture.Complete,"tutors.randomize","tutors.presets","record.edit"),
        Of("GameTutorCompatibilityService",Capture.Complete,"tutors.compatibility"),
        Of("GameTypeChartService",Capture.Complete,"record.edit","type-chart.randomize"),
        Of("GameUsumRelearnerService",Capture.Complete,"patch.move-relearner"),
        Of("GameXYPlayerCapsService",Capture.Complete,"patch.player-level-caps"),
        Of("GameXYTrainerClassService",Capture.Complete,"patch.trainer-classes"),
        Of("Gen6MintIconService",Capture.Complete,"patch.nature-mints-icons"),
        Of("Gen6MintRecipeBridge",Capture.Infrastructure),
        Of("Gen6NatureMintService",Capture.Complete,"patch.nature-mints"),
        Of("Gen7Adjustments",Capture.Complete,"patch.gen7-adjustments"),
        Of("GlobalTemplateApplication",Capture.Partial,"global-template.apply"),
        Of("Map3dsCatchZoneService",Capture.Complete,"map.catch-zone"),
        Of("Map3dsGen7CatchZoneService",Capture.Complete,"map.catch-zone","map.restore"),
        Of("Map3dsGen7NpcMoveService",Capture.Complete,"map.npc-move","map.trainer-facing","map.restore"),
        Of("Map3dsGen7NurseService",Capture.Complete,"map.nurse","map.restore"),
        Of("Map3dsGen7VisibleGrassService",Capture.Complete,"map.visible-grass"),
        Of("Map3dsNpcMoveService",Capture.Complete,"map.npc-move","map.npc-view","map.nurse","map.move-reminder"),
        Of("ManualEditTemplate",Capture.Infrastructure),
        Of("ManualOperations",Capture.Infrastructure),
        Of("ManualResourceReplay",Capture.Infrastructure),
        // Its commit is always diverted to the stage of a Profile V2 run (P1.4-D1): the runner records the application once.
        Of("ProfileExecutorsManual",Capture.Infrastructure),
        Of("RestorePoints",Capture.Infrastructure),
        Of("SelectedRestore",Capture.Local,"local.restore"),
        Of("TemplateGame",Capture.Complete,"template.authored"),
        Of("UsumMintIconService",Capture.Complete,"patch.nature-mints-icons"),
        Of("UsumNatureMintService",Capture.Complete,"patch.nature-mints"),
    ];

    /// <summary>Action identifiers written to the journal by those files, with the type that records them.</summary>
    internal static readonly IReadOnlyDictionary<string,string> ActionIds=new Dictionary<string,string>(StringComparer.Ordinal)
    {
        ["personal.ban-trapping-abilities"]="personal.ban-traps",["evolutions.normalize"]="template.csv",
        ["evolutions.randomize"]="evolutions.randomize",["evolutions.every-level"]="evolutions.every-level",["evolutions.remove-trade"]="evolutions.remove-trade",
        ["egg-moves.randomize"]="egg-moves.randomize",["trainers.randomize"]="trainers.randomize",["field-items.randomize"]="field-items.randomize",
        ["marts6.edit"]="record.edit",["trades6.acceptany"]="trades.accept-any",
        ["machines6.edit"]="record.edit",["machines6.randomize"]="machines.randomize",["move-tutors.randomize"]="tutors.randomize",["tms.randomize"]="machines.randomize",
        ["marts.randomize"]="shops.randomize",["marts.add-rare-candies"]="shops.presets",["pickup.edit"]="record.edit",["pickup.randomize"]="pickup.randomize",
        ["catchzones.enable"]="patch.catch-zones",["usum.move-relearner"]="patch.move-relearner",["mega-evolution.unlock-from-start"]="patch.mega-unlock",
        ["usum.disguise-unlock"]="patch.disguise",["usum.multitype-unlock"]="patch.multitype",["usum.rks-unlock"]="patch.alpha-system",["opower.edit"]="patch.o-power",
        ["usum.rare-candy-multiuse"]="patch.rare-candy",["oras.rare-candy-multiuse"]="patch.rare-candy",["xy.rare-candy-multiuse"]="patch.rare-candy",["3ds.code-tweaks"]="patch.code-tweaks",["shiny-rate.apply"]="patch.shiny-rate",["shiny-rate.restore"]="patch.shiny-rate",
        ["oras.nature-mints.install"]="patch.nature-mints",["oras.nature-mints.icons.install"]="patch.nature-mints-icons",
        ["usum.nature-mints.install"]="patch.nature-mints",["usum.nature-mints.icons.install"]="patch.nature-mints-icons",
    };
}
