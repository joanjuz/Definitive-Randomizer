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
        // A ROM with everything redrawn may not fit in one profile (the panel says it and lets parts be left out): then each part goes in its own.
        var copies=new List<ProfileV2Document>();
        try{copies.Add(NdsAnalysisProfile.Faithful(a,report,"Copia fiel",now));}
        catch(ProfileV2Exception e)when(e.Message.Contains("límite",StringComparison.Ordinal))
        {
            Console.WriteLine("  Un solo perfil no cabe: "+e.Message[..Math.Min(90,e.Message.Length)]);
            foreach(var p in report.Parts.Where(p=>p.Exact.Count>0))copies.Add(NdsAnalysisProfile.Faithful(a,report,"Copia fiel",now,new HashSet<string>{p.Key}));
        }
        for(int i=0;i<copies.Count;i++)Save(copies[i],"fiel"+(i==0?"":i));
        string rom=Path.Combine(output,"fiel.nds");
        NdsProject Copy(){var p=NdsProject.Open(clean,false);foreach(var d in copies)NdsProfiles.Apply(p,NdsProfiles.Plan(p,d,1));return p;}
        using(var made=Copy()){foreach(var (key,wrong,all) in a.Compare(made))Check(wrong==0,$"Faithful_{key}: {all-wrong} de {all} valores iguales");made.Export(rom);}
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
            ProfileV2Document d;
            // As the user would: the largest parts are left out until the profile fits.
            while(true)
                try{d=NdsAnalysisProfile.Structure(a,report,traits,choices,"Misma estructura",now);break;}
                catch(ProfileV2Exception e)when(e.Message.Contains("límite",StringComparison.Ordinal))
                {string big=report.Parts.Where(p=>choices.GetValueOrDefault(p.Key,TraitChoice.Omit)!=TraitChoice.Omit).MaxBy(p=>p.Values)!.Key;choices[big]=TraitChoice.Omit;Console.WriteLine("  No cabe: se deja fuera "+big);}
            Save(d,"estructura-"+tag.ToLowerInvariant());
            using var one=Made(d,1);
            var differ=a.Compare(one).ToDictionary(c=>c.Key,c=>c);
            foreach(var t in traits)if(choices[t.Key]==TraitChoice.Keep)Check(differ[t.Key].Wrong==0,$"{tag}_Kept_{t.Key} {differ[t.Key].Wrong}");else Check(differ[t.Key].Wrong>0,$"{tag}_Drawn_{t.Key} {differ[t.Key].Wrong} de {differ[t.Key].All}");
            foreach(var (key,wrong,n) in a.Compare(one,k=>k.Contains("Level",StringComparison.Ordinal)||k.Contains("Grass.L",StringComparison.Ordinal)||k.EndsWith("|Count",StringComparison.Ordinal)||k.EndsWith(".Method",StringComparison.Ordinal)||k.EndsWith(".Param",StringComparison.Ordinal)))
                if(n>0&&choices.GetValueOrDefault(key)!=TraitChoice.Omit)Check(wrong==0,$"{tag}_StructureStays_{key} {wrong} de {n}");
            if(!all)continue;
            string Print(NdsProject p)=>string.Join(";",NdsRomAnalysis.Read(p,pk3DS.Core.NDS.NdsSection.Trainers).Values.Select(c=>c.Value));
            using var same=Made(d,1);Check(Print(one)==Print(same),"Structure_SameSeedSameRom");using var other=Made(d,2);Check(Print(one)!=Print(other),"Structure_NewSeedNewRom");
        }
        Console.WriteLine($"Completed {checks} DS analysis checks, {failures} failures.");return failures==0?0:1;
    }
}
