using System.Buffers.Binary;
using System.IO;
using pk3DS.Core.NX;

/// <summary>E03/E04: the Gen8 «Template de evoluciones» on a real Sword/Shield extraction (read-only; not gameplay).</summary>
internal static class SwitchEvolutionTemplateRealChecks
{
    internal static void Run(string root,Action<bool,string> check)
    {
        string R(string relative)=>Path.Combine(root,"romfs",relative.Replace('/',Path.DirectorySeparatorChar));
        byte[] personal=File.ReadAllBytes(R(SwordShieldDataEditor.PersonalPath));
        var files=Directory.GetFiles(R("bin/pml/evolution"),"evo_*.bin").ToDictionary(f=>"bin/pml/evolution/"+Path.GetFileName(f),File.ReadAllBytes,StringComparer.Ordinal);
        string csv=Csv();var names=Enumerable.Range(0,899).Select(i=>i.ToString(System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var routes=ThreeDS.Progressive.Services.EvolutionTemplates.Load(csv,names,new string[1608],8).Select(r=>new SwordShieldEvolutionRoute(r.Source,r.Target,r.Method,r.Level,r.Argument,r.Form)).ToArray();
        var skipped=new List<string>();var result=SwordShieldEvolutionTemplate.Apply(files,personal,routes,skipped);var after=new Dictionary<string,byte[]>(files);foreach(var p in result.Files())after[p.Key]=p.Value;
        (int Method,int Argument,int Target,int Form,int Level)[] Routes(Dictionary<string,byte[]> d,int species){var b=d[SwordShieldEvolutionTemplate.PathOf(species)];return Enumerable.Range(0,9).Select(s=>((int)BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(s*8)),(int)BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(s*8+2)),(int)BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(s*8+4)),(int)b[s*8+6],(int)b[s*8+7])).Where(r=>r.Item1!=0).ToArray();}
        var original=new Dictionary<string,byte[]>(files);
        check(Routes(after,64).Contains((5,0,65,0,0))&&Routes(after,64).Contains((4,0,65,0,37)),"SwshEvoTemplate_TradeKeptAndLevelRouteAdded");
        check(Routes(after,95).Contains((19,233,208,0,0))&&Routes(after,95).Contains((20,233,208,0,0)),"SwshEvoTemplate_TradeItemAsHeldItemDayAndNight");
        check(Routes(after,439).Contains((4,0,122,1,15))&&Routes(after,439).Contains((21,102,122,1,0)),"SwshEvoTemplate_MimeJrToGalarianMrMime");
        check(skipped.Any(s=>s.StartsWith("75 → 76",StringComparison.Ordinal))&&!result.Changes.Any(c=>c.Location.StartsWith("75 /",StringComparison.Ordinal)),"SwshEvoTemplate_AbsentSpeciesSkipped");
        check(files.Keys.All(k=>Routes(original,int.Parse(Path.GetFileNameWithoutExtension(k)[4..])).All(r=>Routes(after,int.Parse(Path.GetFileNameWithoutExtension(k)[4..])).Contains(r))),"SwshEvoTemplate_OriginalRoutesKept");
        var twice=SwordShieldEvolutionTemplate.Apply(after,personal,routes);check(twice.Changes.Count==0,"SwshEvoTemplate_Idempotent");
        check(result.Files().Keys.All(k=>k.StartsWith("bin/pml/evolution/evo_",StringComparison.Ordinal))&&result.Files().Values.All(v=>v.Length==72),"SwshEvoTemplate_OnlyEvolutionTablesWritten");
    }
    internal static string Csv()
    {
        for(var dir=new DirectoryInfo(AppContext.BaseDirectory);dir is not null;dir=dir.Parent){string path=Path.Combine(dir.FullName,"custom_balance_templates","evolutions_gen8.csv");if(File.Exists(path))return path;}
        throw new FileNotFoundException("evolutions_gen8.csv");
    }
}
