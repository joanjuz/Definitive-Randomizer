using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using pk3DS.Core;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

/// <summary>
/// Integration of the Unified Profile System (P1.7): the flows that cross the phases, each step with the production component of its phase.
/// <list type="bullet">
/// <item>Editor → Historial V3 → Profile V2 → library → export → import → plan and apply on another project → Historial V3 → profile again, with the
/// manager's list of applications, undo and redo.</item>
/// <item>The same imported profile through the profile-based Batch: ROMs with the profile's seeds equal the editor's result, new seeds with the same
/// rules differ, the manifest repeats one ROM with the same content, and the source project is only read.</item>
/// <item>Migration: a history entry without a V3 description (as every entry of Preview 4 and earlier) and a history with only an undo are refused
/// with their reason and the way to the classic recipe; a recipe file with its assets beside it imports them by SHA-256.</item>
/// </list>
/// Synthetic projects (Ultra Sun/Ultra Moon tables), the production executors and a stand-in rebuild; no ROM, not in game.
/// </summary>
internal static class ProfileIntegrationChecks
{
    private static readonly DateTime Now=new(2026,12,17,12,0,0,DateTimeKind.Utc);

    private static readonly ProfileBatch.RebuildRom FakeRebuild=(stage,target,trimmed,progress)=>
    {
        byte[] content=Encoding.ASCII.GetBytes(ProfileBatch.ContentSha256(GlobalTemplateApplication.Snapshot(stage))+(trimmed?"T":"F"));
        var bytes=new byte[1024];content.CopyTo(bytes,0);File.WriteAllBytes(target,bytes);return Task.CompletedTask;
    };
    private static string Temp(string name){string p=Path.Combine(Path.GetTempPath(),"DR-p17-"+name+"-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(p);return p;}
    private static bool Same(Dictionary<string,string> a,Dictionary<string,string> b)=>a.Count==b.Count&&a.All(p=>b.GetValueOrDefault(p.Key)==p.Value);
    private static string Content(GameProjectSession s)=>ProfileBatch.ContentSha256(GlobalTemplateApplication.Snapshot(s));
    private static string Why(ProfilePlan p)=>p.Executable?"":" ("+string.Join(" | ",p.Problems.Select(x=>x.Code+": "+x.Message))+")";

    internal static async Task Run(Action<bool,string> check)
    {
        await EditorToBatch(check);
        Migration(check);
        FolderAssets(check);
    }

    // ---- editor → history → profile → manager → runner / Batch -----------------------------------------------------------

    private static async Task EditorToBatch(Action<bool,string> check)
    {
        using var a=ProfileExecutorChecks.Project(GameVersion.USUM);
        using var b=ProfileExecutorChecks.Project(GameVersion.USUM);
        using var c=ProfileExecutorChecks.Project(GameVersion.USUM);
        string folder=Temp("flow");
        try
        {
            var original=ProfileExecutorChecks.Files(ProfileExecutorChecks.Open(a));
            // Editor: two operations of the editors, one seeded and one deterministic, recorded in Historial V3.
            var s=ProfileExecutorChecks.Open(a);var moves=new GameMoveService(s);
            moves.ApplyMovePreview(moves.PreviewMoves(BatchAction.MoveRandomize,new(){MoveTypes=true,MoveCategories=true},moves.Entries.Select(e=>e.Id).ToArray(),ProfileExecutorChecks.Seed(71)));
            s=ProfileExecutorChecks.Open(a);moves=new GameMoveService(s);
            moves.ApplyMovePreview(moves.PreviewMoves(BatchAction.Metronome,new(),moves.Entries.Select(e=>e.Id).ToArray()));
            var edited=ProfileExecutorChecks.Files(ProfileExecutorChecks.Open(a));
            string editedContent=Content(ProfileExecutorChecks.Open(a));
            check(!Same(original,edited),"Flow_EditorChangesTheProject");

            // Historial V3 → Profile V2 (the manager's «Crear desde el historial») → library → export.
            var profile=ProfileExecutorChecks.FromHistory(ProfileExecutorChecks.Open(a));
            check(profile.Operations.Select(o=>o.Type).SequenceEqual(["moves.randomize","moves.metronome"])&&profile.Operations[0].Rng.Mode=="explicit"&&profile.Operations[1].Rng.Mode=="none",
                  "Flow_HistoryBecomesProfileWithRecordedSeed");
            var mine=new ProfileLibrary(Path.Combine(folder,"biblioteca-a"));
            var saved=mine.Save(profile);
            string exported=Path.Combine(folder,"compartido",profile.Name+ProfileV2.Extension);Directory.CreateDirectory(Path.GetDirectoryName(exported)!);
            ProfileV2.Save(saved,exported);
            check(mine.List().Single().Document?.Integrity.DocumentSha256==saved.Integrity.DocumentSha256,"Flow_SavedAndListedInTheLibrary");

            // Another user: import the exported file into another library, then plan and apply on an identical, untouched project.
            byte[] exportedBytes=File.ReadAllBytes(exported);
            var imported=ProfileLibrary.ImportFile(exported,"USUM",Now);
            var theirs=new ProfileLibrary(Path.Combine(folder,"biblioteca-b"));var kept=theirs.Save(imported.Document);
            check(imported.SourceFormat=="profile-v2"&&kept.Integrity.OperationsSha256==profile.Integrity.OperationsSha256&&File.ReadAllBytes(exported).AsSpan().SequenceEqual(exportedBytes),
                  "Flow_ExportedProfileImportedUnchanged");
            var target=ProfileExecutorChecks.Open(b);
            var plan=ProfileRunner.Plan(kept,target,new());
            check(plan.Executable&&Same(original,ProfileExecutorChecks.Files(ProfileExecutorChecks.Open(b))),"Flow_ImportedProfilePlansWithoutWriting"+Why(plan));
            var report=await ProfileRunner.ExecuteAsync(plan,target);
            check(Same(edited,ProfileExecutorChecks.Files(ProfileExecutorChecks.Open(b))),"Flow_AppliedProfileWritesTheEditorBytes");
            var applications=ProfileApplications.List(ProfileExecutorChecks.Open(b));
            check(applications.Count==1&&applications[0].ApplicationId==report.ApplicationId&&applications[0].ProfileId==kept.Id&&applications[0].Applied,"Flow_ManagerListsTheApplication");
            var again=ProfileExecutorChecks.FromHistory(ProfileExecutorChecks.Open(b));
            check(again.Operations.Select(o=>o.Id+"|"+o.Rng.Seed?.Seed32).SequenceEqual(profile.Operations.Select(o=>o.Id+"|"+o.Rng.Seed?.Seed32)),"Flow_RunnerHistoryBecomesTheSameProfile");
            ProfileRunner.Undo(ProfileExecutorChecks.Open(b),report.ApplicationId);
            check(Same(original,ProfileExecutorChecks.Files(ProfileExecutorChecks.Open(b)))&&!ProfileApplications.List(ProfileExecutorChecks.Open(b)).Single().Applied,"Flow_UndoRestoresTheProject");
            ProfileRunner.Redo(ProfileExecutorChecks.Open(b),report.ApplicationId);
            check(Same(edited,ProfileExecutorChecks.Files(ProfileExecutorChecks.Open(b))),"Flow_RedoRestoresWithoutRandomizing");

            // The same imported profile through the profile-based Batch on a third project.
            var source=ProfileExecutorChecks.Open(c);var before=ProfileExecutorChecks.Files(source);
            var batch=new ProfileBatch(source,rebuild:FakeRebuild);
            var request=new ProfileBatchRequest(kept,null,2,"17122026",ProfileBatchSeeds.Profile,Path.Combine(folder,"lote"),"p17",false,false);
            var batchPlan=batch.Plan(request);
            check(batchPlan.Executable,"Flow_BatchPlansTheImportedProfile "+string.Join(" | ",batchPlan.Problems.Select(p=>p.Message)));
            var result=await batch.ExecuteAsync(batchPlan);
            check(result.Completed==2&&result.Roms.All(r=>r.ContentSha256==editedContent),"Flow_BatchWithRecordedSeedReproducesTheEditor");
            var renewed=await batch.ExecuteAsync(batch.Plan(request with {Seeds=ProfileBatchSeeds.Regenerate,BaseName="p17-nuevas"}));
            check(renewed.Completed==2&&renewed.Roms.All(r=>r.ContentSha256!=editedContent)&&renewed.Roms[0].ContentSha256!=renewed.Roms[1].ContentSha256,
                  "Flow_BatchNewSeedsSameRulesDiffer");
            var recorded=ProfileBatch.ReadManifest(renewed.Manifest,Path.Combine(folder,"repeticion"),"p17-rep");
            var repeated=await batch.ExecuteAsync(batch.Plan(recorded.Request with {Only=[2]}));
            check(repeated.Roms.Single().Status==ProfileBatch.Completed&&repeated.Roms.Single().ContentSha256==recorded.Contents[2],"Flow_BatchReportRepeatsOneRom");
            check(Same(before,ProfileExecutorChecks.Files(ProfileExecutorChecks.Open(c))),"Flow_BatchSourceOnlyRead");
            check(result.Roms.Concat(renewed.Roms).All(r=>r.Report is {Verified:false}),"Flow_NothingVerifiedByRunning");
        }
        finally{try{Directory.Delete(folder,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }

    // ---- migration ----------------------------------------------------------------------------------------------------------

    private static void Migration(Action<bool,string> check)
    {
        string root=Temp("legacy");
        try
        {
            string data=Path.Combine(root,"data.bin");File.WriteAllBytes(data,[0]);
            var history=new ProjectHistory(root,"USUM",Path.Combine(root,"state"));
            // An entry without a V3 description, as every entry of Preview 4 and earlier.
            history.Commit([new FileChange(data,[0],[1])],"Editor anterior","Cambio sin describir",[],new Dictionary<string,string>{{"Scope","All"}});
            string Refusal()
            {
                try{ProfileV2FromHistory.FromProject(history,new(Now,"x",ProfileId:Guid.NewGuid()));return "";}
                catch(ProfileV2Exception e)when(e.Code=="history-nothing-portable"){return e.Message;}
            }
            string older=Refusal();
            check(older.Contains("entry-undescribed",StringComparison.Ordinal)&&older.Contains("«Receta clásica (Global Template)»",StringComparison.Ordinal)&&older.Contains("«Cargar»",StringComparison.Ordinal),
                  "Migration_OlderEntriesPointToTheClassicRecipe");
            var recipe=GlobalTemplateDocument.FromHistory(history.Read(),"USUM",7,null);
            check(recipe.Game=="USUM","Migration_ClassicRecipeStillCreatedFromTheHistory");
            RestorePoints.Undo(history,root,history.Read().Entries[^1].Id);
            string undone=Refusal();
            check(undone.Length>0&&!undone.Contains(": .",StringComparison.Ordinal)&&undone.Contains("solo deshacer",StringComparison.Ordinal),"Migration_UndoOnlyHistoryExplained");
        }
        finally{try{Directory.Delete(root,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }

    /// <summary>A recipe saved by Preview 4 or earlier with its CSV beside it: importing the file incorporates the same bytes and nothing else.</summary>
    private static void FolderAssets(Action<bool,string> check)
    {
        string folder=Temp("assets");
        try
        {
            string csv="Entry,Pokemon,HP\n1,,90\n";byte[] csvBytes=Encoding.UTF8.GetBytes(csv);
            var template=GlobalTemplateDocument.Empty("USUM",7);
            NativeMasterBatchBridge.Capture(template,new MasterBatchState(BatchAction.MoveRandomize,new(){MoveTypes=true},0),7);
            template.SetSection("Actions",new JsonArray(new JsonObject{["Id"]="moves.randomize",["Parameters"]=new JsonObject()}));
            template.SetSection("Assets",new JsonArray(
                new JsonObject{["Role"]="pokemon-stats",["FileName"]="stats.csv",["Sha256"]=ProjectHistory.Hash(csvBytes)},
                new JsonObject{["Role"]="field-items",["FileName"]="items.txt",["Sha256"]=new string('D',64)}));
            string path=Path.Combine(folder,"receta.json");File.WriteAllText(path,template.ToJson(),new UTF8Encoding(false));
            File.WriteAllBytes(Path.Combine(folder,"stats.csv"),csvBytes);
            File.WriteAllText(Path.Combine(folder,"items.txt"),"otro contenido");
            byte[] bytes=File.ReadAllBytes(path);
            var bare=ProfileLibrary.Import(bytes,"USUM",Now);
            var file=ProfileLibrary.ImportFile(path,"USUM",Now);
            string[] Missing(ProfileV2Document d)=>d.Operations.SelectMany(o=>o.Coverage.Omitted).Select(o=>o.What).Where(w=>w.StartsWith("dependency:",StringComparison.Ordinal)).ToArray();
            check(Missing(bare.Document).SequenceEqual(["dependency:stats.csv","dependency:items.txt"])&&Missing(file.Document).SequenceEqual(["dependency:items.txt"])&&
                  file.Document.Embedded.ContainsKey(ProjectHistory.Hash(csvBytes)),"Assets_BesideTheRecipeIncorporatedBySha256");
            check(file.Document.Id==bare.Document.Id&&file.Document.Provenance.SourceSha256==bare.Document.Provenance.SourceSha256&&File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes),
                  "Assets_SameIdentityAndSourceUnchanged");
            // An operation with incorporated contents is as applicable as without them (the manager reads this status).
            check(file.Document.Operations.All(o=>ProfileV2.Status(o) is {Known:true,ConfigValid:true,Executable:true})&&
                  bare.Document.Operations.All(o=>ProfileV2.Status(o).ConfigValid),"Assets_IncorporatedOperationStaysApplicable");

            // The optional package shipped with the app is searched as saving the recipe searches it: only on an exact SHA-256 match, so a
            // different file beside the recipe or a different declared hash never brings the packaged copy in.
            string packaged=Path.Combine(OptionalTemplates.ErisFolder,"moves_gen7.csv");
            check(File.Exists(packaged),"Assets_OptionalPackagePresent");
            byte[] packagedBytes=File.ReadAllBytes(packaged);string packagedSha=ProjectHistory.Hash(packagedBytes);
            ProfileImport Packaged(string sub,string sha,bool otherBeside)
            {
                string dir=Path.Combine(folder,sub);Directory.CreateDirectory(dir);
                template.SetSection("Assets",new JsonArray(new JsonObject{["Role"]="move-balance",["FileName"]="moves_gen7.csv",["Sha256"]=sha}));
                string recipe=Path.Combine(dir,"receta.json");File.WriteAllText(recipe,template.ToJson(),new UTF8Encoding(false));
                if(otherBeside)File.WriteAllText(Path.Combine(dir,"moves_gen7.csv"),"otro contenido");
                return ProfileLibrary.ImportFile(recipe,"USUM",Now);
            }
            var exact=Packaged("paquete",packagedSha,otherBeside:true);
            check(Missing(exact.Document).Length==0&&exact.Document.Embedded.ContainsKey(packagedSha)&&
                  exact.Document.Id==Packaged("paquete-2",packagedSha,otherBeside:false).Document.Id,"Assets_OptionalPackageOnlyWithTheDeclaredSha256");
            var other=Packaged("otro",new string('E',64),otherBeside:true);
            check(Missing(other.Document).SequenceEqual(["dependency:moves_gen7.csv"])&&other.Document.Embedded.Count==0,"Assets_OptionalPackageNeverReplacesADifferentFile");

            // A created template whose file is not where the recipe says (or is another one) stays a visible omission.
            string authoredDir=Path.Combine(folder,"creado");Directory.CreateDirectory(Path.Combine(authoredDir,"receta.assets"));
            File.WriteAllText(Path.Combine(authoredDir,"receta.assets","creado.csv"),csv);
            template.SetSection("Assets",new JsonArray());
            template.SetSection("ProgressiveApp",new JsonObject{["ManualEdits"]=new JsonObject{["Operations"]=new JsonArray(
                new JsonObject{["Kind"]="authored-template",["Payload"]=new JsonObject{["Asset"]=new JsonObject{["FileName"]="creado.csv",["Directory"]="receta.assets"}}})}});
            string authoredRecipe=Path.Combine(authoredDir,"receta.json");File.WriteAllText(authoredRecipe,template.ToJson(),new UTF8Encoding(false));
            var authored=ProfileLibrary.ImportFile(authoredRecipe,"USUM",Now);
            var omissions=authored.Document.Coverage.Omitted.Concat(authored.Document.Operations.SelectMany(o=>o.Coverage.Omitted)).ToArray();
            check(omissions.Any(o=>o.What.StartsWith("authored-template",StringComparison.Ordinal)&&o.Reason.Contains("no está incorporado"))&&
                  authored.Document.Coverage.Level!="complete"&&authored.Document.Embedded.Count==0,"Assets_AuthoredTemplateWithoutItsFileStaysAVisibleOmission");
            // DT-P1-01: with its file in «<receta>.assets», the template travels inside the profile, and only with the recorded SHA-256.
            var studio=new AuthoredTemplate{Kind="Stats",Generation=7,Game="Ultra Sol",Rows=[new(){["Entry"]="1",["HP"]="50"}]};
            byte[] stored=Encoding.UTF8.GetBytes(studio.Serialize());string storedSha=ProjectHistory.Hash(stored);
            ProfileImport Created(string sub,byte[] file)
            {
                string dir=Path.Combine(folder,sub);Directory.CreateDirectory(Path.Combine(dir,"receta.assets"));File.WriteAllBytes(Path.Combine(dir,"receta.assets",storedSha+".bin"),file);
                template.SetSection("ProgressiveApp",new JsonObject{["ManualEdits"]=new JsonObject{["Operations"]=new JsonArray(new JsonObject{["Kind"]="authored-template",["Key"]="template:"+storedSha,
                    ["Payload"]=new JsonObject{["Asset"]=new JsonObject{["Name"]=storedSha+".bin",["Sha256"]=storedSha,["Directory"]="receta.assets"},["Seed"]=7}})}});
                string recipe=Path.Combine(dir,"receta.json");File.WriteAllText(recipe,template.ToJson(),new UTF8Encoding(false));return ProfileLibrary.ImportFile(recipe,"USUM",Now);
            }
            bool Leaves(ProfileImport i)=>i.Document.Coverage.Omitted.Concat(i.Document.Operations.SelectMany(o=>o.Coverage.Omitted)).Any(o=>o.What.StartsWith("authored-template",StringComparison.Ordinal));
            var carried=Created("incorporado",stored);string profile=Encoding.UTF8.GetString(ProfileV2.Write(carried.Document));
            check(!Leaves(carried)&&profile.Contains("DefinitiveRandomizer.TemplateStudio.v1")&&!profile.Contains("receta.assets")&&carried.Notes.Any(n=>n.Contains("template creado")),"Assets_AuthoredTemplateIsIncorporatedFromTheRecipeFolder");
            check(Leaves(Created("cambiado",[..stored,32])),"Assets_AuthoredTemplateOnlyWithTheRecordedSha256");
        }
        finally{try{Directory.Delete(folder,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }
}
