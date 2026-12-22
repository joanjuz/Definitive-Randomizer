using System.IO;
using System.Text.Json;
using ThreeDS.Progressive.Services.Switch;

/// <summary>Real check of the Sword/Shield analysis: a clean extraction and a mod, both read only.</summary>
internal static class SwitchRomAnalysisProbe
{
    internal static int Run(string clean,string mod,string output,string part="")
    {
        if(Directory.Exists(output)&&Directory.EnumerateFileSystemEntries(output).Any())throw new IOException("La salida debe estar vacía.");
        Directory.CreateDirectory(output);var clock=System.Diagnostics.Stopwatch.StartNew();int checks=0,failures=0;SwordShieldProject? last=null;
        void Check(bool ok,string name){checks++;if(!ok)failures++;Console.WriteLine((ok?"PASS ":"FAIL ")+name+" ["+clock.Elapsed.TotalSeconds.ToString("0")+" s]");}
        void Save(ThreeDS.Progressive.Services.ProfileV2Document d,string name){byte[] bytes=ThreeDS.Progressive.Services.ProfileV2.Write(d);File.WriteAllBytes(Path.Combine(output,name+".drprofile"),bytes);Console.WriteLine("  "+name+": "+bytes.Length+" bytes ["+clock.Elapsed.TotalSeconds.ToString("0")+" s]: "+string.Join(", ",d.Operations.Select(o=>o.Type)));}
        Check(SwitchRomAnalysis.Changed(clean).Count==0,"Reference_IsClean "+string.Join(", ",SwitchRomAnalysis.Changed(clean)));
        using var analysis=new SwitchRomAnalysis(clean,mod,m=>Console.WriteLine("  ["+clock.Elapsed.TotalSeconds.ToString("0")+" s] "+m));
        var report=analysis.Run(m=>Console.WriteLine("  ["+clock.Elapsed.TotalSeconds.ToString("0")+" s] "+m));
        foreach(var p in report.Parts)
        {
            Console.WriteLine($"  {p.Title}: {p.Values} valores, {p.Exact.Sum(a=>JsonSerializer.Serialize(a).Length)} bytes"+(p.Excluded.Count==0?"":$" · {p.Excluded.Count} sin incluir: "+string.Join(" | ",p.Excluded.Take(3))));
            if(analysis.Cells.TryGetValue(p.Key,out var cells))Console.WriteLine("      "+string.Join(", ",cells.GroupBy(c=>c.Field).Select(g=>(g.Key,Changed:g.Count(c=>c.Old!=c.New),All:g.Count())).Where(g=>g.Changed>0).OrderByDescending(g=>g.Changed).Take(24).Select(g=>$"{g.Key} {g.Changed}/{g.All}")));
        }
        foreach(string n in report.Notes)Console.WriteLine("  Nota: "+n);
        foreach(var f in report.Files.GroupBy(f=>(f.State,f.What,f.Detail)).Take(60))Console.WriteLine($"  [{f.Key.State}] {f.Count()} × {f.Key.What} · {f.Key.Detail} · {f.First().Path}");
        var project=SwordShieldProject.Open(clean);var now=DateTime.UtcNow;
        var faithful=SwitchAnalysisProfile.Faithful(analysis,report,"Copia fiel",now);Save(faithful,"fiel");
        if(part!="estructura")
        {
            project.ApplyGlobal(SwitchProfiles.Preview(project,faithful,1));
            foreach(var (key,wrong,all) in analysis.Compare(project))Check(wrong==0,$"Faithful_{key}: {all-wrong} de {all} valores iguales al mod");
        }
        if(part!="fiel")
        {
        var traits=SwitchRuleInference.Deduce(analysis,report);
        foreach(var t in traits)Console.WriteLine($"  {t.Title} → {t.Default}"+string.Concat(t.Kept.Select(k=>"\n      se conserva: "+k))+(t.Rule is null?"":$"\n    ({t.Confidence}) {t.Rule}"+string.Concat(t.Evidence.Select(e=>"\n      "+e))));
        var structure=SwitchAnalysisProfile.Structure(analysis,report,traits,new Dictionary<string,ThreeDS.Progressive.Services.RomAnalysis.TraitChoice>(),"Misma estructura",now);Save(structure,"estructura");
        string Draw(ulong master){var p=SwordShieldProject.Open(clean);p.ApplyGlobal(SwitchProfiles.Preview(p,structure,master));last=p;return p.RevisionHash;}
        string first=Draw(1);var drawn=last!;Check(first==Draw(1),"Structure_SameSeedSameMod");Check(first!=Draw(2),"Structure_NewSeedNewMod");
        var differ=analysis.Compare(drawn).ToDictionary(c=>c.Key,c=>c.Wrong);
        foreach(var t in traits.Where(t=>t.Key!="runtime"))if(t.Default==ThreeDS.Progressive.Services.RomAnalysis.TraitChoice.Keep)Check(differ[t.Key]==0,"Structure_Kept_"+t.Key+" "+differ[t.Key]);else Check(differ[t.Key]>0,"Structure_Redrawn_"+t.Key+" "+differ[t.Key]);
        Check(analysis.TrainerShape(drawn)==0,"Structure_TrainersKeepLevelsTeamsAndAi "+analysis.TrainerShape(drawn));
        }
        Console.WriteLine($"Completed {checks} Sword/Shield analysis checks, {failures} failures.");return failures==0?0:1;
    }
}
