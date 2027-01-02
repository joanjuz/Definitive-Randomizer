using System.IO;
using pk3DS.Core.NX;
namespace ThreeDS.Progressive.Services.Switch;
/// <summary>The maps of the project for the shared map editor; its changes are the «Maps» data section.</summary>
internal sealed partial class SwordShieldProject
{
    private const string TrainerNamesPath="bin/trainer/trainer_id_hash_table.tbl",ScriptNamesPath="bin/script/param/script_id/script_id_record.bin";
    internal SwordShieldMapBackend Maps()
    {
        var placement=LoadData(SwordShieldDataSection.Maps)[SwordShieldGameplay.PlacementPath];
        // What only names or draws the maps is read without becoming a source of the project.
        byte[]? Look(string relative){string path=Path.Combine(Root,"romfs",relative);CheckNoLinks(path);return File.Exists(path)?File.ReadAllBytes(path):null;}
        byte[] Need(string relative)=>Look(relative)??throw new FileNotFoundException("Falta "+relative+" en la extracción.");
        var items=new Dictionary<ulong,int>();
        if(Look(SwordShieldGameplay.ItemHashesPath) is {Length:>=4} hashes)for(int at=4;at+16<=hashes.Length;at+=16)items.TryAdd(BitConverter.ToUInt64(hashes,at),(int)BitConverter.ToUInt32(hashes,at+8));
        var places=Places;string Code(string area)=>places?.Area(area)??area;
        return new(Identity.Game,placement,_gameplayOriginal[SwordShieldGameplay.PlacementPath],Need(TrainerNamesPath),Need(ScriptNamesPath),area=>Look(SwordShieldGround.Folder+area+".gfpak"),
            new((area,zone)=>places?.Zone(area,zone)??area,TrainerName,hash=>items.TryGetValue(hash,out int id)?ItemName(id):null,SpeciesName,Code));
    }
}
