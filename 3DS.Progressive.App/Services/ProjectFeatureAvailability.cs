namespace ThreeDS.Progressive.Services;

/// <summary>Navigation and visibility share the same game compatibility rules.</summary>
internal static class ProjectFeatureAvailability
{
    internal static bool Supports(GameProjectSession project,string section)=>section switch
    {
        "Tutor6"=>project.GameConfiguration.ORAS,
        "TweakSingle"=>GameCodeTweaksService.SupportsSinglePurchase(project),
        "TweakObey"=>GameCodeTweaksService.SupportsObedience(project),
        "TitleScreen6"=>project.Generation==6,
        "TitleScreen7"=>project.Generation==7,
        "GarcShuffle"=>project.Generation==6,
        "PersistentItems"=>project.GameConfiguration.XY||GamePersistentItemsService.Supports(project),
        "MegaAbilitySync"=>project.GameConfiguration.USUM||project.GameConfiguration.XY,
        "Gen6NatureMints"=>project.Generation==6,
        "PlayerCaps"=>GamePlayerLevelCapService.Supports(project),
        "PlayerCapsXY"=>GameXYPlayerCapsService.Supports(project),
        "TrainerClassesXY"=>project.GameConfiguration.XY,
        "MultitypeUnlock" or "DisguiseUnlock" or "RksUnlock" or "CroRecipes"=>project.GameConfiguration.USUM,
        "UsumRelearner" or "UsumNatureMints"=>project.Generation==7,
        "Trade6" or "CatchZones" or "OPower"=>project.Generation==6,
        "OWSE"=>project.Generation==7,
        "RareCandyMultiUse"=>GameRareCandyMultiUseService.Supports(project),
        "MapEditor3ds"=>project.Generation is 6 or 7,
        "Marts"=>project.Generation is 6 or 7,
        _=>true
    };
}
