using System.IO;
using System.Security.Cryptography;
using pk3DS.Core.NX;

/// <summary>
/// SWSH-010: the Sword/Shield engines with the options that existed before the parity work (fixed seeds), on a real extraction (read-only).
/// It prints one SHA-256 per engine run, so the same probe built from main and from the branch shows that older recipes give the same bytes.
/// Uses only APIs that main already had.
/// </summary>
internal static class SwitchLegacyEngineProbe
{
    internal static void Run(string root,string output)
    {
        string romfs=Path.Combine(root,"romfs");bool shield=root.Contains("Escudo",StringComparison.OrdinalIgnoreCase)||root.Contains("Shield",StringComparison.OrdinalIgnoreCase);
        var files=new Dictionary<string,byte[]>(StringComparer.Ordinal);
        foreach(string folder in new[]{"bin/pml","bin/trainer","bin/script_event_data","bin/appli/shop"})
            foreach(string f in Directory.GetFiles(Path.Combine(romfs,folder),"*",SearchOption.AllDirectories))files[Path.GetRelativePath(romfs,f).Replace('\\','/')]=File.ReadAllBytes(f);
        foreach(string f in new[]{"bin/archive/field/resident/data_table.gfpak","bin/archive/field/resident/placement.gfpak"})files[f]=File.ReadAllBytes(Path.Combine(romfs,f));
        byte[] personal=files[SwordShieldDataEditor.PersonalPath];var lines=new List<string>();
        static string Hash(IEnumerable<KeyValuePair<string,byte[]>> output){using var sha=SHA256.Create();foreach(var p in output.OrderBy(p=>p.Key,StringComparer.Ordinal)){var name=System.Text.Encoding.UTF8.GetBytes(p.Key);sha.TransformBlock(name,0,name.Length,null,0);sha.TransformBlock(p.Value,0,p.Value.Length,null,0);}sha.TransformFinalBlock([],0,0);return Convert.ToHexString(sha.Hash!);}
        void Add(string name,Func<IEnumerable<KeyValuePair<string,byte[]>>> run){string line;try{line=name+" "+Hash(run());}catch(Exception ex){line=name+" ERROR "+ex.GetType().Name+": "+ex.Message;}lines.Add(line);Console.WriteLine(line);}
        Add("personal",()=>new Dictionary<string,byte[]>{["p"]=SwordShieldPersonalRandomizer.Generate(personal,personal,new SwordShieldRandomOptions(101,true,true,Stats:true)).ToArray()});
        foreach(var section in new[]{SwordShieldDataSection.Moves,SwordShieldDataSection.Learnsets,SwordShieldDataSection.Evolutions,SwordShieldDataSection.Machines,SwordShieldDataSection.Items,SwordShieldDataSection.Shops,SwordShieldDataSection.Statics,SwordShieldDataSection.Gifts,SwordShieldDataSection.Trades})
            Add("data-"+section,()=>SwordShieldDataEditor.Randomize(section,files,personal,new SwordShieldDataOptions(202)).Files());
        foreach(var p in SwordShieldDataEditor.Randomize(SwordShieldDataSection.Gifts,files,personal,new SwordShieldDataOptions(202)).Files().OrderBy(p=>p.Key,StringComparer.Ordinal))Add("data-Gifts-file "+p.Key,()=>new Dictionary<string,byte[]>{[p.Key]=p.Value});
        Add("data-Evolutions-trade",()=>SwordShieldDataEditor.Randomize(SwordShieldDataSection.Evolutions,files,personal,new SwordShieldDataOptions(203,RemoveTradeEvolutions:true)).Files());
        Add("gameplay-trainers",()=>SwordShieldGameplay.Generate(files,personal,shield,new SwordShieldGameplayOptions(303,Trainers:true)).Files());
        Add("gameplay-trainers-progressive",()=>SwordShieldGameplay.Generate(files,personal,shield,new SwordShieldGameplayOptions(304,Trainers:true){ProgressiveBst=true}).Files());
        Add("gameplay-wild",()=>SwordShieldGameplay.Generate(files,personal,shield,new SwordShieldGameplayOptions(305,VisibleEncounters:true,HiddenEncounters:true)).Files());
        Add("gameplay-wild-progressive",()=>SwordShieldGameplay.Generate(files,personal,shield,new SwordShieldGameplayOptions(306,VisibleEncounters:true,HiddenEncounters:true){ProgressiveBst=true}).Files());
        Add("gameplay-items",()=>SwordShieldGameplay.Generate(files,personal,shield,new SwordShieldGameplayOptions(307,VisibleItems:true,HiddenItems:true)).Files());
        File.WriteAllLines(output,lines);
    }
}
