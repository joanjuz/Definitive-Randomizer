using System.IO;
using System.Text.Json.Nodes;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

/// <summary>
/// <c>--profile-batch-real &lt;extracción 3DS (solo lectura)&gt; &lt;carpeta nueva&gt;</c> (P1.6; real data, not CI): a profile-based Batch on a real
/// extraction with the production executors and rebuild. The profile is a converted Global Template that randomizes moves (one legacy stream run
/// by the original engine). A: two Trimmed ROMs with batch seed 16122026. B: ROM 2 alone, repeated from A's manifest. C: an individual
/// <see cref="ProfileRunner"/> run with ROM 1's inputs on another private copy. The source is only read and its content manifest is compared
/// before and after. To fit small disks, each .3ds is hashed, recorded and deleted before the next build (the manifests stay).
/// </summary>
internal static class ProfileBatchReal
{
    internal static async Task Run(string source,string output,Action<bool,string> check)
    {
        source=Path.GetFullPath(source);output=Path.GetFullPath(output);
        if(Directory.Exists(output)&&Directory.EnumerateFileSystemEntries(output).Any())throw new IOException("La carpeta de salida debe ser nueva o estar vacía.");
        Directory.CreateDirectory(output);
        var session=GameProjectSession.Open(source,recoverInterruptedSave:false);
        var before=GlobalTemplateApplication.Snapshot(session);string beforeContent=ProfileBatch.ContentSha256(before);
        string historyBefore=File.Exists(session.History.JournalPath)?ProjectHistory.Hash(File.ReadAllBytes(session.History.JournalPath)):"";
        Console.WriteLine($"Origen: {session.GameName} · {before.Count} archivos · contenido {beforeContent[..16]}…");

        var template=GlobalTemplateDocument.Empty(session.GameName,session.Generation);
        NativeMasterBatchBridge.Capture(template,new MasterBatchState(BatchAction.MoveRandomize,new(){MoveTypes=true},0),session.Generation);
        template.SetSection("Actions",new JsonArray(new JsonObject{["Id"]="moves.randomize",["Parameters"]=new JsonObject()}));
        var profile=ProfileLibrary.Import(System.Text.Encoding.UTF8.GetBytes(template.ToJson()),session.GameName,DateTime.UtcNow,"movimientos-real").Document;
        var batch=new ProfileBatch(session);
        var clock=System.Diagnostics.Stopwatch.StartNew();
        void Progress(ProfileBatchProgress p){if(p.Stage!="Aplicación"||p.RomPercent>=68)Console.WriteLine($"  [{clock.Elapsed:mm\\:ss}] ROM {p.Number:00} · {p.Stage} · {p.Detail} · {p.OverallPercent:0}%");}

        // A: two ROMs.
        var plan=batch.Plan(new ProfileBatchRequest(profile,null,2,"16122026",ProfileBatchSeeds.Profile,Path.Combine(output,"A"),"real",true,false));
        check(plan.Executable,"Real_PlanIsExecutable "+string.Join(" | ",plan.Problems.Select(p=>p.Message)));
        var a=await ProfileBatch_Execute(batch,plan,Progress);
        foreach(var r in a.Roms)Console.WriteLine($"A · ROM {r.Number:00} · {r.Status} · {r.Bytes:N0} bytes · .3ds {r.Sha256?[..16]} · contenido {r.ContentSha256?[..16]} · {r.Error}");
        check(a.Completed==2&&a.Roms[0].ContentSha256!=a.Roms[1].ContentSha256&&a.Roms.All(r=>r.InputContentSha256==beforeContent),"Real_TwoRomsBuiltWithDifferentContentFromTheSameInput");
        foreach(var r in a.Roms)if(r.File is not null)File.Delete(r.File);

        // B: ROM 2 alone, from A's manifest.
        var recorded=ProfileBatch.ReadManifest(plan.Manifest,Path.Combine(output,"B"),"repeticion");
        var b=await ProfileBatch_Execute(batch,batch.Plan(recorded.Request with {Only=[2]}),Progress);
        var rom2=b.Roms.Single();
        Console.WriteLine($"B · ROM 02 · {rom2.Status} · .3ds {rom2.Sha256?[..16]} (A {a.Roms[1].Sha256?[..16]}) · contenido {rom2.ContentSha256?[..16]}");
        check(rom2.Status==ProfileBatch.Completed&&rom2.ContentSha256==recorded.Contents[2],"Real_Rom2RepeatedAloneHasTheSameContent");
        Console.WriteLine(rom2.Sha256==a.Roms[1].Sha256?"B · el .3ds también es idéntico byte a byte.":"B · el .3ds difiere solo como contenedor (metadatos NCSD no deterministas); el contenido RomFS/ExeFS es el mismo.");
        if(rom2.File is not null)File.Delete(rom2.File);

        // C: the individual runner with ROM 1's inputs (master, ROM index 0, the recorded stream draw).
        string copy=Path.Combine(output,"C-individual");
        ProfileBatch.CopyProject(session,copy,ProfileBatch.Origin(session));
        var individual=ProfileBatch.OpenCopy(session,copy);
        var rom1=plan.Roms[0];
        var single=ProfileRunner.Plan(profile,individual,new(){Rom=0,LegacyDraw=rom1.LegacyDraw});
        check(single.Executable,"Real_IndividualPlanIsExecutable");
        await ProfileRunner.ExecuteAsync(single,individual);
        string content=ProfileBatch.ContentSha256(GlobalTemplateApplication.Snapshot(individual));
        check(content==a.Roms[0].ContentSha256,"Real_IndividualRunnerMatchesBatchRom1");
        Directory.Delete(copy,true);

        var after=GlobalTemplateApplication.Snapshot(session);
        string historyAfter=File.Exists(session.History.JournalPath)?ProjectHistory.Hash(File.ReadAllBytes(session.History.JournalPath)):"";
        check(ProfileBatch.ContentSha256(after)==beforeContent&&historyAfter==historyBefore,"Real_SourceExtractionUnchanged");
        Console.WriteLine($"Tiempo total {clock.Elapsed:mm\\:ss}. Informes: {plan.Manifest} · {Path.Combine(output,"B","repeticion"+ProfileBatch.ManifestSuffix)}");
    }
    private static Task<ProfileBatchResult> ProfileBatch_Execute(ProfileBatch batch,ProfileBatchPlan plan,Action<ProfileBatchProgress> progress)=>
        Task.Run(()=>batch.ExecuteAsync(plan,progress));
}
