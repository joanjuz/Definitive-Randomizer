using System.IO;
using ThreeDS.Progressive;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.RomAnalysis;

/// <summary>
/// <c>--rom-analysis-real &lt;limpia&gt; &lt;ROM extraída&gt; &lt;salida nueva&gt;</c>: analyses a real ROM of X/Y against the clean game (both
/// only read), writes the two profiles to the output folder and applies them to private copies: the faithful one must leave every included
/// value as in the ROM; the other must keep what characterizes it and draw the rest again. Files, not gameplay.
/// </summary>
internal static class RomAnalysisProbe
{
    internal static async Task<int> Run(string cleanRoot,string romRoot,string output,string part="")
    {
        Console.OutputEncoding=System.Text.Encoding.UTF8;
        if(Directory.Exists(output)&&Directory.EnumerateFileSystemEntries(output).Any()){Console.Error.WriteLine("La carpeta de salida debe estar vacía.");return 2;}
        Directory.CreateDirectory(output);int failures=0,checks=0;var clock=System.Diagnostics.Stopwatch.StartNew();
        void Check(bool ok,string what){checks++;if(!ok)failures++;Console.WriteLine((ok?"PASS ":"FAIL ")+what+" ["+clock.Elapsed.TotalSeconds.ToString("0")+" s]");}
        var clean=GameProjectSession.Open(cleanRoot,false);var rom=GameProjectSession.Open(romRoot,false);
        Check(CleanReference.Check(clean).IsClean,"Reference_IsClean");
        Check(AnalysisTable.All.All(t=>{var v=t.Read(clean);return v.Records.Count>0&&AnalysisValues.Parse(v.Text()).Sha256()==v.Sha256();}),"CleanTables_ReadAndRoundTrip");
        if(part=="panel"){RomAnalysisChecks.Ui(()=>{Panel(clean,rom,Check);return Task.CompletedTask;});Console.WriteLine($"Completed {checks} ROM analysis checks, {failures} failures.");return failures==0?0:1;}
        var report=RomAnalyzer.Run(clean,rom,filesToo:part!="estructura",progress:m=>Console.WriteLine("  ["+clock.Elapsed.TotalSeconds.ToString("0")+" s] "+m));
        foreach(var t in report.Tables)
        {
            Console.WriteLine($"  {t.Table.Title}: {t.Records} registros, {t.Changes.Fields} valores"+(t.Problem is null?"":" · "+t.Problem)+(t.Excluded.Count==0?"":$" · {t.Excluded.Count} sin incluir: "+string.Join(" | ",t.Excluded.Take(3))));
        }
        foreach(var f in report.Files)Console.WriteLine($"  [{f.State}] {f.Path} · {f.What} · {f.Detail}");
        var now=DateTime.UtcNow;
        if(part!="estructura")
        {
        var faithful=AnalysisProfile.Faithful(report,"Copia fiel",now);byte[] exact=ProfileV2.Write(faithful);File.WriteAllBytes(Path.Combine(output,"fiel.drprofile"),exact);
        Check(exact.Length<ProfileV2.MaxBytes,"Faithful_FitsInAProfile "+exact.Length+" bytes, "+faithful.Operations.Length+" operaciones");
        using(var stage=new AnalysisStage(clean))
        {
            await Apply(faithful,stage,Check,"Faithful");
            var made=stage.Session();
            foreach(var t in report.Tables.Where(t=>t.Records>0))
            {
                var values=t.Table.Read(made);
                // What an unused team slot holds is not a value of the game.
                foreach(var (id,fields) in values.Records)t.Table.Trim(id,values.Records[id],fields);
                int wrong=t.Changes.Records.Sum(r=>r.Value.Count(f=>values.Records[r.Key][f.Key]!=t.Target.Records[r.Key][f.Key]));
                int others=t.Clean.Records.Sum(r=>r.Value.Count(f=>(!t.Changes.Records.TryGetValue(r.Key,out var c)||!c.ContainsKey(f.Key))&&values.Records[r.Key].TryGetValue(f.Key,out string? now)&&now!=f.Value));
                Check(wrong==0&&others==0,$"Faithful_{t.Table.Key}: {t.Changes.Fields} valores iguales a la ROM, {others} ajenos cambiados");
            }
            Check(!ProfileRunner.Plan(faithful,made,new()).Executable,"Faithful_RefusedOverItsOwnResult");
        }
        }
        if(part!="fiel")
        {
        var traits=RuleInference.Deduce(report,clean,rom);
        foreach(var t in traits)Console.WriteLine($"  {t.Title} → {t.Default}"+string.Concat(t.Kept.Select(e=>"\n      se conserva: "+e))+(t.Rule is null?"":$"\n    ({t.Rule.Confidence}) {t.Rule.Title}"+string.Concat(t.Rule.Evidence.Select(e=>"\n      "+e))));
        var structure=AnalysisProfile.Structure(report,clean,traits,new Dictionary<string,TraitChoice>(),"Misma estructura",now);byte[] bytes=ProfileV2.Write(structure);File.WriteAllBytes(Path.Combine(output,"estructura.drprofile"),bytes);
        Console.WriteLine("  "+bytes.Length+" bytes: "+string.Join(", ",structure.Operations.Select(o=>o.Type)));
        using(var stage=new AnalysisStage(clean))
        {
            await Apply(structure,stage,Check,"Structure");
            var result=stage.Session();
            foreach(var trait in traits)
            {
                var t=report.Tables.SingleOrDefault(x=>x.Table.Key==trait.Table)!;var values=t.Table.Read(result);
                // Everything the clean record used; empty team slots say nothing.
                var differ=t.Changes.Records.SelectMany(r=>r.Value.Keys.Where(k=>values.Records[r.Key][k]!=t.Target.Records[r.Key][k]).Select(k=>k[(k.IndexOf('.')+1)..])).GroupBy(k=>k).ToDictionary(g=>g.Key,g=>g.Count());
                if(trait.Default==TraitChoice.Keep)Check(differ.Count==0,"Structure_Kept_"+trait.Table);
                else Console.WriteLine("      vuelve a sortear en "+trait.Table+": "+string.Join(", ",differ.OrderByDescending(d=>d.Value).Take(14).Select(d=>d.Key+" "+d.Value)));
                if(trait.Table=="trainers")Check(!new[]{"Level","Count","AI","IVs","HasItems","Prize","Money"}.Any(differ.ContainsKey),"Structure_TrainersKeepLevelsTeamsAndAi");
                if(trait.Table=="encounters")Check(!differ.ContainsKey("Min")&&!differ.ContainsKey("Max"),"Structure_WildKeepsLevels");
                if(trait.Table=="learnsets")Check(t.Changes.Records.Keys.All(id=>Levels(values,id)==Levels(t.Target,id)),"Structure_LearnsetsKeepLevels");
            }
            static string Levels(AnalysisValues v,int id)=>string.Join(",",v.Records[id]["Rows"].Split(',').Select(r=>r.Split(':')[0]));
        }
        }
        Console.WriteLine($"Completed {checks} ROM analysis checks, {failures} failures.");
        return failures==0?0:1;
    }
    /// <summary>The panel over the real ROM, drawn off screen (<c>profile-manager/analisis-rom-*.png</c> beside the runner).</summary>
    private static void Panel(GameProjectSession clean,GameProjectSession rom,Action<bool,string> check)
    {
        using var state=new TestState();string library=Path.Combine(Path.GetTempPath(),"rom-analysis-panel-"+Guid.NewGuid().ToString("N"));
        var view=new ProfileManagerView(clean,new GlobalTemplateView(clean),null,new ProfileLibrary(library),null,()=>DateTime.UtcNow);
        view.OpenRomAnalysis();var panel=view.Analysis!;ProfileManagerChecks.Wait(panel.Started);
        check(panel.CleanText.Contains("se usa como base"),"Panel_FindsTheOpenProjectClean: "+panel.CleanText);
        ProfileManagerChecks.Capture(view,1280,800,"analisis-rom-inicio");
        ProfileManagerChecks.Wait(panel.SetRomAsync(rom.ProjectRoot));ProfileManagerChecks.Wait(panel.AnalyzeAsync());
        check(panel.Report is {HasChanges:true},"Panel_Analyses "+panel.ProgressText);
        ProfileManagerChecks.Capture(view,1280,1700,"analisis-rom-fiel");panel.SetMode(false);ProfileManagerChecks.Capture(view,1280,2600,"analisis-rom-estructura");ProfileManagerChecks.Capture(view,1093,614,"analisis-rom-pequena");
        ProfileManagerChecks.Wait(panel.CreateAsync());check(view.Current is {Operations.Length:>1},"Panel_Creates "+view.StatusText);
        ProfileManagerChecks.Capture(view,1280,800,"analisis-rom-perfil");if(Directory.Exists(library))Directory.Delete(library,true);
    }
    private static async Task Apply(ProfileV2Document d,AnalysisStage stage,Action<bool,string> check,string label)
    {
        var plan=ProfileRunner.Plan(d,stage.Session(),new(){Master=7});
        check(plan.Executable,label+"_Plans"+string.Concat(plan.Problems.Select(p=>" · "+p.Code+": "+p.Message)));
        if(plan.Executable)await ProfileRunner.ExecuteAsync(plan,stage.Session());
        check(plan.Executable,label+"_Applied");
    }
}
