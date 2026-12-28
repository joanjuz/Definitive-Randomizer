using System.IO;
using pk3DS.Core.NX;
namespace ThreeDS.Progressive.Services.Switch;
internal sealed partial class SwordShieldProject
{
    private Dictionary<string,byte[]> WorldFiles(bool items)
    {
        RequireEditable();VerifySource();var paths=items?new[]{SwordShieldGameplay.PlacementPath,SwordShieldGameplay.ItemHashesPath}:new[]{SwordShieldGameplay.EncountersPath};return paths.ToDictionary(p=>p,p=>LoadGameplay(p));
    }
    private IReadOnlyList<string>? _shopNames;
    /// <summary>What the original list sells, or empty.</summary>
    internal string ShopName(int shop){_shopNames??=SwordShieldShopNames.Read(LoadGameplay(SwordShieldDataEditor.ShopPath));return shop<_shopNames.Count?_shopNames[shop]:"";}
    private SwordShieldPlaces? _places;
    private bool _placesRead;
    /// <summary>Names of the places of the game for the lists, or null when the extraction does not have what names them.</summary>
    internal SwordShieldPlaces? Places
    {
        get
        {
            if(_placesRead)return _places;_placesRead=true;
            foreach(string language in new[]{"Spanish","English"})
            {
                string path=Path.Combine(Root,"romfs/bin/message",language,"common","place_name_indirect");if(!File.Exists(path+".dat")||!File.Exists(path+".tbl"))continue;
                try{CheckNoLinks(path+".dat");CheckNoLinks(path+".tbl");_places=new(File.ReadAllBytes(Path.Combine(Root,"romfs",SwordShieldGameplay.PlacementPath)),File.ReadAllBytes(Path.Combine(Root,"romfs",SwordShieldGameplay.EncountersPath)),File.ReadAllBytes(path+".tbl"),SwordShieldText.Read(File.ReadAllBytes(path+".dat")));}
                catch(Exception e)when(e is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException or OverflowException){}
                break;
            }
            return _places;
        }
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
