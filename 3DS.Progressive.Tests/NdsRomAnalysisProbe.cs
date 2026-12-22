using System.IO;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Nds;
using ThreeDS.Progressive.Services.RomAnalysis;

/// <summary>Real check of the DS analysis: a clean ROM and another of the same game, both read only.</summary>
internal static class NdsRomAnalysisProbe
{
    internal static int Run(string clean,string hack,string output)
    {
        Console.OutputEncoding=System.Text.Encoding.UTF8;
        if(Directory.Exists(output)&&Directory.EnumerateFileSystemEntries(output).Any())throw new IOException("La salida debe estar vacía.");
        Directory.CreateDirectory(output);var clock=System.Diagnostics.Stopwatch.StartNew();int checks=0,failures=0;
        void Check(bool ok,string name){checks++;if(!ok)failures++;Console.WriteLine((ok?"PASS ":"FAIL ")+name+" ["+clock.Elapsed.TotalSeconds.ToString("0")+" s]");}
        void Save(ProfileV2Document d,string name){byte[] bytes=ProfileV2.Write(d);File.WriteAllBytes(Path.Combine(output,name+".drprofile"),bytes);Console.WriteLine($"  {name}: {bytes.Length} bytes, {d.Operations.Count()} operaciones");}
        Check(NdsRomAnalysis.IsClean(clean,NdsRomAnalysis.CodeOf(hack)),"Reference_IsClean");
        using var a=new NdsRomAnalysis(clean,hack);var report=a.Run(m=>Console.WriteLine("  ["+clock.Elapsed.TotalSeconds.ToString("0")+" s] "+m));
        foreach(var p in report.Parts)Console.WriteLine($"  {p.Title}: {p.Values} valores en {p.Exact.Count} operaciones"+(p.Excluded.Count==0?"":$" · {p.Excluded.Count} sin incluir: "+string.Join(" | ",p.Excluded.GroupBy(x=>x[(x.LastIndexOf(':')+1)..]).Take(4).Select(g=>g.Count()+"× "+g.First()))));
        foreach(var f in report.Files.GroupBy(f=>(f.State,f.What,Detail:f.State==AnalysisFileState.Partial?f.Detail:"")))Console.WriteLine($"  [{f.Key.State}] {f.Count()} × {f.Key.What} {f.Key.Detail} · {f.First().Path}");
        var now=DateTime.UtcNow;
        NdsProject Made(ProfileV2Document d,ulong master){var p=NdsProject.Open(clean,false);NdsProfiles.Apply(p,NdsProfiles.Plan(p,d,master));return p;}
        var faithful=NdsAnalysisProfile.Faithful(a,report,"Copia fiel",now);Save(faithful,"fiel");
        string rom=Path.Combine(output,"fiel.nds");
        using(var made=Made(faithful,1)){foreach(var (key,wrong,all) in a.Compare(made))Check(wrong==0,$"Faithful_{key}: {all-wrong} de {all} valores iguales");made.Export(rom);}
        // The exported ROM, read again from the disk.
        using(var exported=NdsProject.Open(rom,true))
        {
            var wrong=a.CompareTables(exported).Where(t=>t.Different>0).ToArray();Console.WriteLine("  Tablas con registros distintos: "+string.Join(", ",wrong.Select(t=>$"{t.Table} {t.Different}/{t.All}")));
            Check(exported.Trainers().Count>0,"Exported_Reopens");
        }
        var traits=NdsRuleInference.Deduce(a,report);
        foreach(var t in traits)Console.WriteLine($"  {t.Title} → {t.Default}"+string.Concat(t.Kept.Select(k=>"\n      se conserva: "+k))+(t.Rule is null?"":$"\n    ({t.Confidence}) {t.Rule}"+string.Concat(t.Evidence.Select(e=>"\n      "+e))));
        foreach(bool all in new[]{false,true})
        {
            // First what is proposed; then everything that can be drawn, as the user may choose.
            var choices=traits.ToDictionary(t=>t.Key,t=>all&&t.Rule is not null?TraitChoice.Randomize:t.Default);string tag=all?"All":"Default";
            var d=NdsAnalysisProfile.Structure(a,report,traits,choices,"Misma estructura",now);Save(d,"estructura-"+tag.ToLowerInvariant());
            using var one=Made(d,1);
            var differ=a.Compare(one).ToDictionary(c=>c.Key,c=>c);
            foreach(var t in traits)if(choices[t.Key]==TraitChoice.Keep)Check(differ[t.Key].Wrong==0,$"{tag}_Kept_{t.Key} {differ[t.Key].Wrong}");else Check(differ[t.Key].Wrong>0,$"{tag}_Drawn_{t.Key} {differ[t.Key].Wrong} de {differ[t.Key].All}");
            foreach(var (key,wrong,n) in a.Compare(one,k=>k.Contains("Level",StringComparison.Ordinal)||k.Contains("Grass.L",StringComparison.Ordinal)||k.EndsWith("|Count",StringComparison.Ordinal)||k.EndsWith(".Method",StringComparison.Ordinal)||k.EndsWith(".Param",StringComparison.Ordinal)))
                if(n>0)Check(wrong==0,$"{tag}_StructureStays_{key} {wrong} de {n}");
            if(!all)continue;
            string Print(NdsProject p)=>string.Join(";",NdsRomAnalysis.Read(p,pk3DS.Core.NDS.NdsSection.Trainers).Values.Select(c=>c.Value));
            using var same=Made(d,1);Check(Print(one)==Print(same),"Structure_SameSeedSameRom");using var other=Made(d,2);Check(Print(one)!=Print(other),"Structure_NewSeedNewRom");
        }
        Console.WriteLine($"Completed {checks} DS analysis checks, {failures} failures.");return failures==0?0:1;
    }
}
