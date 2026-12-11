using System.IO;
using pk3DS.Core.NX;
namespace ThreeDS.Progressive.Services.Switch;
internal sealed partial class SwordShieldProject
{
    private Dictionary<string,byte[]> WorldFiles(bool items)
    {
        RequireEditable();VerifySource();var paths=items?new[]{SwordShieldGameplay.PlacementPath,SwordShieldGameplay.ItemHashesPath}:new[]{SwordShieldGameplay.EncountersPath};return paths.ToDictionary(p=>p,p=>LoadGameplay(p));
    }
    internal IReadOnlyList<int> WorldItemIds()=>SwordShieldWorldData.AvailableItems(WorldFiles(true));
    internal SwordShieldFieldTmInventory ReadFieldTms()
    {var files=WorldFiles(true);var inventory=SwordShieldFieldTms.Inventory(files[SwordShieldGameplay.PlacementPath],files[SwordShieldGameplay.ItemHashesPath]);VerifySource();return inventory;}
    internal SwordShieldFieldTmInventory? InspectFieldTms(out string? unavailable)
    {
        // Source/identity/read failures remain project errors, outside the optional parser boundary.
        var files=WorldFiles(true);SwordShieldFieldTmInventory? inventory=null;unavailable=null;
        try{inventory=SwordShieldFieldTms.Inventory(files[SwordShieldGameplay.PlacementPath],files[SwordShieldGameplay.ItemHashesPath]);}
        catch(InvalidDataException ex){unavailable="MT no disponibles: "+ex.Message;}
        VerifySource();return inventory;
    }
    internal IReadOnlyList<SwordShieldWorldCell> ReadWorld(bool items)
    {var rows=SwordShieldWorldData.Read(WorldFiles(items),items,Identity.TitleId=="01008DB008C2C000");VerifySource();return rows;}
    internal SwordShieldGameplayPreview PreviewWorld(bool items,IReadOnlyList<SwordShieldDataEdit> edits)
    {var result=SwordShieldWorldData.Edit(WorldFiles(items),_draft,items,Identity.TitleId=="01008DB008C2C000",edits);VerifySource();return new(_id,RevisionHash,new SwordShieldGameplayOptions(0),result);}
}
