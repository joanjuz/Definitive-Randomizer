namespace pk3DS.Core;

public class GameInfo
{
    public int MaxSpeciesID { get; private set; }
    public int MaxItemID { get; private set; }
    public int MaxMoveID { get; private set; }
    public ushort[] HeldItems { get; private set; }
    public int MaxAbilityID { get; private set; }

    public GameInfo(GameConfig gameConfig)
    {
        var limits = gameConfig.Limits;
        MaxSpeciesID = limits.Species;
        MaxMoveID = limits.Move;
        MaxItemID = limits.Item;
        MaxAbilityID = limits.Ability;
        HeldItems = gameConfig.Version switch
        {
            GameVersion.XY => Legal.HeldItem_XY,
            GameVersion.ORASDEMO or GameVersion.ORAS => Legal.HeldItem_AO,
            GameVersion.SMDEMO or GameVersion.SM => Legal.HeldItems_SM,
            GameVersion.USUM => Legal.HeldItems_USUM,
            _ => null,
        };
    }
}
