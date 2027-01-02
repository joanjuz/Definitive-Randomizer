using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using pk3DS.Core;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using Button=System.Windows.Controls.Button;

/// <summary>
/// Profile-based Batch (P1.6): plan without writing, per-ROM seeds (<c>dr-seed-1</c>), several ROMs with different seeds, repetition from the
/// manifest, equivalence with an individual <see cref="ProfileRunner"/> run, recorded and regenerated seeds, the legacy stream of a converted
/// recipe through the production engine, partial selection, failures, cancellation, untouched originals, no overwrite, the classic Batch tab and
/// the WPF view with captures. Synthetic projects and a stand-in rebuild (the real rebuild is the classic Batch's); no ROM, not in game.
/// </summary>
internal static class ProfileBatchChecks
{
    private static readonly DateTime Now=new(2026,12,17,12,0,0,DateTimeKind.Utc);
    private const string Banner="ExeFS/banner.bin",Header="ExeFS/header.bin";
    private static string G(int n)=>new Guid(n,0x0016,0x4016,[0x80,0x16,0,0,0,0,0,9]).ToString("D");

    /// <summary>Writes 16 bytes of its target: drawn from the scoped generator, or the fixed value. Can fail or wait on demand. Tests only.</summary>
    private sealed class Synthetic:ProfileOperationExecutor
    {
        internal int Calls;
        internal int? FailOnCall,EngineStuckOnCall;
        internal Action<int>? OnCall;
        internal override IReadOnlyCollection<string> Types=>["moves.randomize","personal.modify","trainers.randomize"];
        internal override string? ConfigProblem(ProfileV2Operation op)=>op.Config["target"] is JsonValue?null:"Falta target.";
        internal override IReadOnlyCollection<string>? MayWrite(ProfileV2Operation op,GameProjectSession session)=>[Target(op)];
        private static string Target(ProfileV2Operation op)=>op.Config["target"]!.GetValue<string>().Replace('/','\\');
        internal override ProfileUnitResult Execute(ProfileUnitContext c)
        {
            int call=++Calls;OnCall?.Invoke(call);
            if(call==FailOnCall)throw new InvalidDataException("fallo sintético");
            // An external engine whose end could not be confirmed, as the relearner reports it (P1.4).
            if(call==EngineStuckOnCall)throw new ProfileRunException("execution-failed","motor sintético sin cierre confirmado.",new EngineTerminationException("sin confirmar"));
            c.Cancellation.ThrowIfCancellationRequested();
            var op=c.Operation;
            byte[] bytes=c.Stage.Read(Target(op));
            for(int i=0;i<16;i++)bytes[i]=op.Rng.Mode=="none"?(byte)op.Config["value"]!.GetValue<int>():(byte)Util.Rand.Next(256);
            c.Stage.Write(Target(op),bytes);
            return new(){Potential=op.Rng.Mode=="none"?"exact":"seeded"};
        }
    }

    private static ProfileV2Operation Op(int n,string type,string mode,string target,int value=0,HistoryRngRecord? seed=null,string[]? dependsOn=null,string game="usum")=>
        new(G(n),type,OperationTypeRegistry.Get(type).Algorithm,"Operación "+n,new JsonObject{["target"]=target,["value"]=value},new(mode,seed),[],["game:"+game],[],[],[],
            new("complete",[]),new(mode=="none"?"exact":"seeded"),"",DependsOn:dependsOn);
    private static ProfileV2Document Doc(ProfileV2Seed seed,params ProfileV2Operation[] ops)=>DocFor(seed,new("3ds","USUM",7,["US","UM"]),ops);
    private static ProfileV2Document DocFor(ProfileV2Seed seed,ProfileV2Target target,params ProfileV2Operation[] ops)=>
        ProfileV2.Read(ProfileV2.Write(new ProfileV2Document(ProfileV2.Format,ProfileV2.Version,G(1000),"Perfil de lote","","","2026-12-17T12:00:00Z","2026-12-17T12:00:00Z",
            new("Definitive Randomizer","1.1.0-preview.5"),target,new("1.1.0-preview.5",[]),seed,ops,new(),
            new("complete",[]),new("none"),new("profile-v2"),[],new("","",""))));
    private static readonly ProfileV2Seed PerRun=new(DrSeed.Scheme,ProfileV2.PerRun);

    /// <summary>The stand-in rebuild: a 1 KiB file whose bytes depend only on the copy's content manifest (the real rebuild is not under test).</summary>
    internal static readonly ProfileBatch.RebuildRom FakeRebuild=(stage,target,trimmed,progress)=>
    {
        progress?.Invoke("RomFS",50);
        byte[] content=Encoding.ASCII.GetBytes(ProfileBatch.ContentSha256(GlobalTemplateApplication.Snapshot(stage))+(trimmed?"T":"F"));
        var bytes=new byte[1024];content.CopyTo(bytes,0);File.WriteAllBytes(target,bytes);return Task.CompletedTask;
    };

    private static Fixture Project(GameVersion version)
    {
        var f=new Fixture(version);ModuleChecks.CreateArchives(f);GlobalApplicationChecks.PrepareOpenable(f);return f;
    }
    private static Dictionary<string,string> Files(Fixture f)=>GlobalTemplateApplication.Snapshot(f.Session);
    private static bool Same(Dictionary<string,string> a,Dictionary<string,string> b)=>a.Count==b.Count&&a.All(p=>b.GetValueOrDefault(p.Key)==p.Value);
    private static string Temp(string name){string p=Path.Combine(Path.GetTempPath(),"DR-p16-"+name+"-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(p);return p;}
    private static string HistorySha(Fixture f)=>ProjectHistory.Hash(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(f.Session.History.Read()));
    private static ProfileBatchRequest Request(ProfileV2Document d,string output,string name,int count=3,string? master="123456789",ProfileBatchSeeds seeds=ProfileBatchSeeds.Profile,
        IReadOnlyCollection<string>? selection=null)=>new(d,selection,count,master,seeds,output,name,false,false);
    /// <summary>Waits pumping the test thread's dispatcher: the runner's continuations may come back to it.</summary>
    private static T Run<T>(Task<T> task){Wait(task);return task.GetAwaiter().GetResult();}

    internal static void Run(Action<bool,string> check,string? only=null)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        if(Application.Current is null){var app=new App();app.InitializeComponent();WpfTestHost.SuppressStartup();}
        StudioDialog.AutomatedChecks=true;
        string isolated=Temp("default-library");string? previous=Environment.GetEnvironmentVariable(ProfileLibrary.RootVariable);
        Environment.SetEnvironmentVariable(ProfileLibrary.RootVariable,isolated);
        try
        {
            (string Name,Action<Action<bool,string>>[] Run)[] parts=[("batches",[Seeds,Batches,Recorded]),("legacy",[LegacyStream,Selection]),("failures",[Failures,Copies,Retention]),("ui",[Identity,Coherence,Ui])];
            if(only is not null&&parts.All(p=>p.Name!=only))throw new ArgumentException("Parte desconocida: "+only);
            foreach(var part in parts.Where(p=>only is null||p.Name==only))foreach(var run in part.Run){var clock=System.Diagnostics.Stopwatch.StartNew();run(check);Console.WriteLine($"  {part.Name}/{run.Method.Name}: {clock.Elapsed.TotalSeconds:0} s");}
        }
        finally{Environment.SetEnvironmentVariable(ProfileLibrary.RootVariable,previous);Directory.Delete(isolated,true);}
    }

    // ---- seeds and plan --------------------------------------------------------------------------------------------------

    private static void Seeds(Action<bool,string> check)
    {
        using var f=Project(GameVersion.USUM);
        string output=Temp("plan");Directory.Delete(output);
        var synthetic=new Synthetic();var batch=new ProfileBatch(f.Session,new ProfileExecutorRegistry([synthetic]),rebuild:FakeRebuild);
        var d=Doc(PerRun,Op(1,"moves.randomize","derived",Banner),Op(2,"personal.modify","none",Header,7));
        var before=Files(f);string history=HistorySha(f);
        var plan=batch.Plan(Request(d,output,"lote"));
        check(plan.Executable&&plan.Roms.Count==3&&Same(before,Files(f))&&HistorySha(f)==history&&!Directory.Exists(output)&&synthetic.Calls==0,
            "Plan_ValidatesEveryRomWithoutWritingAnything "+string.Join(" | ",plan.Problems.Select(p=>p.Message)));
        ulong master=123456789;
        check(plan.Master==master&&plan.MasterSource=="requested"&&plan.Roms[0].RomSeed==DrSeed.Format(master)&&
            plan.Roms[2].RomSeed==DrSeed.Format(DrSeed.ForRom(master,2)),"Plan_Rom1UsesTheMasterAndTheOthersDeriveTheirRomSeed");
        bool derived=plan.Roms.All(r=>r.Seeds.Single(s=>s.Operation==G(1)) is {Kind:"derived",VariesPerRom:true} s&&s.Seed32==RngContext.ForOperation(master,Guid.Parse(G(1)),r.Rom).Seed32);
        check(derived&&plan.Roms.Select(r=>r.Seeds[0].Seed32).Distinct().Count()==3&&plan.Roms.All(r=>r.Seeds[1].Kind=="none"),"Plan_DerivedOperationsGetDrSeedPerRomAndDiffer");
        var drawn=batch.Plan(Request(d,output,"lote",master:null));
        check(drawn.Executable&&drawn.MasterSource=="drawn"&&batch.Plan(Request(d,output,"lote",master:null)).Master!=drawn.Master,"Plan_EmptyMasterDrawsANewOneForTheBatch");

        var fixedDoc=Doc(new(DrSeed.Scheme,ProfileV2.Fixed,"42"),Op(1,"moves.randomize","derived",Banner));
        var own=batch.Plan(Request(fixedDoc,output,"lote",master:null));var other=batch.Plan(Request(fixedDoc,output,"lote",master:"43"));
        check(own.Executable&&own.Master==42&&own.MasterSource=="profile"&&!other.Executable&&other.Problems.Any(p=>p.Code=="seed-fixed"),"Plan_FixedProfileUsesItsOwnMasterAndRefusesAnother");

        var recorded=Doc(PerRun,Op(1,"moves.randomize","explicit",Banner,seed:RngContext.ForOperation(77,Guid.Parse(G(1))).Describe()),Op(3,"trainers.randomize","derived",Header));
        var kept=batch.Plan(Request(recorded,output,"lote"));
        check(kept.Executable&&kept.Roms.All(r=>r.Seeds[0] is {Kind:"registered",VariesPerRom:false})&&kept.Roms.Select(r=>r.Seeds[0].Seed32).Distinct().Count()==1&&
            kept.Warnings.Any(w=>w.Contains("registrada")),"Plan_RecordedSeedsAreNeverChangedAndTheUserIsWarned");
        var fresh=batch.Plan(Request(recorded,output,"lote",seeds:ProfileBatchSeeds.Regenerate));var again=batch.Plan(Request(recorded,output,"lote",seeds:ProfileBatchSeeds.Regenerate));
        check(fresh.Executable&&fresh.Roms.All(r=>r.Seeds[0] is {Kind:"derived",VariesPerRom:true})&&fresh.Roms.Select(r=>r.Seeds[0].Seed32).Distinct().Count()==3&&
            fresh.Roms.Select(r=>r.Document.Integrity.DocumentSha256).SequenceEqual(again.Roms.Select(r=>r.Document.Integrity.DocumentSha256))&&
            recorded.Operations[0].Rng.Mode=="explicit"&&fresh.Request.Profile.Integrity.DocumentSha256==recorded.Integrity.DocumentSha256,
            "Plan_NewSeedsSameRulesVariesEachRomDeterministicallyWithoutChangingTheProfile");
        var constant=batch.Plan(Request(Doc(PerRun,Op(2,"personal.modify","none",Header,3)),output,"lote"));
        check(constant.Executable&&constant.Warnings.Any(w=>w.Contains("mismo contenido")),"Plan_WarnsWhenNoRomCanDiffer");

        check(!batch.Plan(Request(d,f.Root,"lote")).Executable&&batch.Plan(Request(d,f.Root,"lote")).Problems.Any(p=>p.Code=="output-inside-project"),"Plan_RefusesAnOutputInsideTheProject");
        check(batch.Plan(Request(d,output,"lote",count:0)).Problems.Any(p=>p.Code=="count-invalid")&&batch.Plan(Request(d,output,"lote",count:51)).Problems.Any(p=>p.Code=="count-invalid")&&
            batch.Plan(Request(d,output,"a/b")).Problems.Any(p=>p.Code=="name-invalid")&&batch.Plan(Request(d,output,"lote") with {Only=[4]}).Problems.Any(p=>p.Code=="only-invalid")&&
            batch.Plan(Request(d,output,"lote",master:"-1")).Problems.Any(p=>p.Code=="seed-invalid"),"Plan_RefusesInvalidCountNameRomsAndSeed");
        var xy=Doc(PerRun,Op(1,"moves.randomize","derived",Banner) with {Requires=[]}) with {Target=new("3ds","XY",6,["X","Y"])};
        check(batch.Plan(Request(ProfileV2.Read(ProfileV2.Write(xy)),output,"lote")).Problems.Any(p=>p.Code=="target-incompatible"),"Plan_RefusesAProfileOfAnotherGame");
    }

    // ---- several ROMs, repetition, equivalence -----------------------------------------------------------------------------

    private static void Batches(Action<bool,string> check)
    {
        using var f=Project(GameVersion.USUM);
        string root=Temp("batches");
        try
        {
            var synthetic=new Synthetic();var executors=new ProfileExecutorRegistry([synthetic]);
            var batch=new ProfileBatch(f.Session,executors,rebuild:FakeRebuild);
            var d=Doc(PerRun,Op(1,"moves.randomize","derived",Banner),Op(3,"trainers.randomize","derived",Header));
            var before=Files(f);string history=HistorySha(f);
            string first=Path.Combine(root,"a");
            var plan=batch.Plan(Request(d,first,"lote"));
            var progress=new List<ProfileBatchProgress>();
            var result=Run(batch.ExecuteAsync(plan,progress.Add));
            check(result.Completed==3&&!result.Cancelled&&result.Roms.All(r=>File.Exists(r.File))&&result.Roms.Select(r=>r.ContentSha256).Distinct().Count()==3&&
                result.Roms.Select(r=>r.Sha256).Distinct().Count()==3,"Batch_SeveralRomsWithDifferentSeedsGiveDifferentContents");
            check(Same(before,Files(f))&&HistorySha(f)==history,"Batch_SourceProjectAndHistoryStayIntact");
            check(result.Roms.All(r=>r.InputContentSha256==ProfileBatch.ContentSha256(before))&&result.Roms.All(r=>r.Report is {Verified:false}),
                "Batch_EveryRomStartsFromTheSameInputAndNeverCreditsItself");
            check(progress.Count>0&&progress.Any(p=>p.Stage=="Reconstrucción")&&progress[^1].OverallPercent>=99&&progress.Select(p=>p.OverallPercent).Zip(progress.Skip(1).Select(p=>p.OverallPercent)).All(x=>x.Second>=x.First-0.001),
                "Batch_ReportsRomAndGlobalProgressMonotonically");
            check(!Directory.EnumerateDirectories(first).Any()&&File.Exists(plan.Manifest)&&File.Exists(plan.ProfileCopy),"Batch_LeavesOnlyRomsManifestAndProfileCopy");
            // P2.2-G: one level guide beside each ROM, named after it; the manifest does not change for it.
            check(result.Roms.All(r=>r.LevelGuideError is null&&r.LevelGuide==LevelGuide.BatchPath(r.File!)&&File.Exists(r.LevelGuide)&&
                    File.ReadAllText(r.LevelGuide).Contains($"Batch por perfil · ROM {r.Number:00}",StringComparison.Ordinal)&&File.ReadAllText(r.LevelGuide).Contains("Perfil: "+d.Name,StringComparison.Ordinal))&&
                Directory.GetFiles(first).Length==result.Roms.Count*2+2&&!File.ReadAllText(plan.Manifest).Contains("level-caps",StringComparison.Ordinal),"Batch_ALevelGuideBesideEachRom");
            var manifest=JsonNode.Parse(File.ReadAllText(plan.Manifest))!.AsObject();
            check(manifest["format"]!.GetValue<string>()==ProfileBatch.Format&&manifest["seeds"]!["master"]!.GetValue<string>()=="123456789"&&
                manifest["roms"]!.AsArray().Count==3&&manifest["roms"]![1]!["romSeed"]!.GetValue<string>()==DrSeed.Format(DrSeed.ForRom(123456789,1))&&
                manifest["roms"]!.AsArray().All(r=>r!["status"]!.GetValue<string>()=="completed"&&r["contentSha256"] is not null&&r["seeds"]!.AsArray().Count==2)&&
                manifest["profile"]!["documentSha256"]!.GetValue<string>()==d.Integrity.DocumentSha256&&!manifest.ToJsonString().Contains(f.Root.Replace("\\","\\\\")),
                "Manifest_RecordsProfileSeedsStatusAndContentWithoutLocalPaths");

            // The same configuration again (from the manifest) gives the same contents.
            var recorded=ProfileBatch.ReadManifest(plan.Manifest,Path.Combine(root,"b"),"repeticion");
            var repeat=Run(batch.ExecuteAsync(batch.Plan(recorded.Request)));
            check(repeat.Completed==3&&repeat.Roms.All(r=>recorded.Contents[r.Number]==r.ContentSha256)&&
                repeat.Roms.Zip(result.Roms).All(x=>File.ReadAllBytes(x.First.File!).SequenceEqual(File.ReadAllBytes(x.Second.File!))),"Repeat_SameManifestGivesTheSameContentForEveryRom");
            // One ROM alone, from the same manifest.
            var single=Run(batch.ExecuteAsync(batch.Plan(recorded.Request with {OutputDirectory=Path.Combine(root,"c"),Only=[2]})));
            check(single.Roms.Count==1&&single.Roms[0] is {Number:2,Status:"completed"}&&single.Roms[0].ContentSha256==recorded.Contents[2],"Repeat_OneRomCanBeRegeneratedAlone");
            var collision=batch.Plan(Request(d,first,"lote"));
            check(!collision.Executable&&collision.Problems.Any(p=>p.Code=="output-exists"),"Batch_NeverOverwritesEarlierResults");

            // Equivalence: an individual ProfileRunner run with the same inputs (master, ROM index) gives the same content as the batch ROM.
            foreach(var (rom,label) in new[]{(1,"Rom1"),(3,"Rom3")})
            {
                string copy=Path.Combine(root,"individual-"+rom);
                ProfileBatch.CopyProject(f.Session,copy,ProfileBatch.Origin(f.Session));
                var session=ProfileBatch.OpenCopy(f.Session,copy);
                var individual=ProfileRunner.Plan(d,session,new(){Master=123456789,Rom=rom==1?null:rom-1},executors);
                Run(ProfileRunner.ExecuteAsync(individual,session));
                check(ProfileBatch.ContentSha256(GlobalTemplateApplication.Snapshot(session))==result.Roms[rom-1].ContentSha256,"Equivalence_IndividualRunnerMatchesBatch"+label);
            }
        }
        finally{Directory.Delete(root,true);}
    }

    // ---- recorded seeds in several ROMs ----------------------------------------------------------------------------------

    private static void Recorded(Action<bool,string> check)
    {
        using var f=Project(GameVersion.USUM);
        string root=Temp("recorded");
        string library=Path.Combine(root,"lib");
        try
        {
            var batch=new ProfileBatch(f.Session,new ProfileExecutorRegistry([new Synthetic()]),rebuild:FakeRebuild);
            var d=Doc(PerRun,Op(1,"moves.randomize","explicit",Banner,seed:RngContext.ForOperation(77,Guid.Parse(G(1))).Describe()));
            var saved=new ProfileLibrary(library).Save(d);string savedPath=new ProfileLibrary(library).PathOf(saved);string savedBytes=Convert.ToHexString(File.ReadAllBytes(savedPath));
            var same=Run(batch.ExecuteAsync(batch.Plan(Request(saved,Path.Combine(root,"a"),"lote",count:2))));
            check(same.Completed==2&&same.Roms[0].ContentSha256==same.Roms[1].ContentSha256,"Recorded_ProfileModeReproducesTheRecordedSeedInEveryRom");
            var fresh=Run(batch.ExecuteAsync(batch.Plan(Request(saved,Path.Combine(root,"b"),"lote",count:2,seeds:ProfileBatchSeeds.Regenerate))));
            check(fresh.Completed==2&&fresh.Roms[0].ContentSha256!=fresh.Roms[1].ContentSha256&&Convert.ToHexString(File.ReadAllBytes(savedPath))==savedBytes,
                "Recorded_NewSeedsSameRulesVariesTheRomsAndLeavesTheSavedProfile");
            var manifest=JsonNode.Parse(File.ReadAllText(fresh.Manifest))!;
            check(manifest["seeds"]!["mode"]!.GetValue<string>()=="regenerate"&&manifest["roms"]![0]!["documentSha256"]!.GetValue<string>()!=d.Integrity.DocumentSha256&&
                manifest["profile"]!["documentSha256"]!.GetValue<string>()==d.Integrity.DocumentSha256,"Recorded_ManifestNamesTheSavedProfileAndEachRomsRegeneratedDocument");
            var recorded=ProfileBatch.ReadManifest(fresh.Manifest,Path.Combine(root,"c"),"rep");
            var again=Run(batch.ExecuteAsync(batch.Plan(recorded.Request)));
            check(again.Roms.All(r=>recorded.Contents[r.Number]==r.ContentSha256),"Recorded_RegeneratedBatchRepeatsFromItsManifest");
        }
        finally{Directory.Delete(root,true);}
    }

    // ---- converted recipe (legacy stream, production engine) -------------------------------------------------------------

    private static void LegacyStream(Action<bool,string> check)
    {
        using var f=Project(GameVersion.USUM);
        string root=Temp("legacy");
        try
        {
            var moves=GlobalTemplateDocument.Empty("USUM",7);NativeMasterBatchBridge.Capture(moves,new MasterBatchState(BatchAction.MoveRandomize,new(){MoveTypes=true},0),7);
            moves.SetSection("Actions",new JsonArray(new JsonObject{["Id"]="moves.randomize",["Parameters"]=new JsonObject()}));
            var d=ProfileLibrary.Import(Encoding.UTF8.GetBytes(moves.ToJson()),"USUM",Now,"movimientos").Document;
            var batch=new ProfileBatch(f.Session,rebuild:FakeRebuild);
            var before=Files(f);
            var plan=batch.Plan(Request(d,Path.Combine(root,"a"),"lote",count:2));
            check(plan.Executable&&plan.Roms.All(r=>r.Seeds.All(s=>s.Kind=="legacy-stream"))&&plan.Roms[0].LegacyDraw!=plan.Roms[1].LegacyDraw&&
                plan.Roms.All(r=>r.Seeds[0].Seed32==ProfileV2Legacy.RunSeed(d.Seed,r.Rom,r.LegacyDraw)),"Legacy_ConvertedRecipeDrawsItsStreamPerRomFromTheBatchSeed "+string.Join(" | ",plan.Problems.Select(p=>p.Message)));
            var result=Run(batch.ExecuteAsync(plan));
            check(result.Completed==2&&result.Roms[0].ContentSha256!=result.Roms[1].ContentSha256&&Same(before,Files(f)),"Legacy_TwoRomsThroughTheLegacyEngineDifferAndTheSourceIsIntact "+string.Join(" | ",result.Roms.Select(r=>r.Error)));
            var recorded=ProfileBatch.ReadManifest(plan.Manifest,Path.Combine(root,"b"),"rep");
            var again=Run(batch.ExecuteAsync(batch.Plan(recorded.Request)));
            check(again.Roms.All(r=>recorded.Contents[r.Number]==r.ContentSha256),"Legacy_RepeatingTheBatchGivesTheSameContents");
            check(batch.Plan(Request(d,Path.Combine(root,"c"),"lote",seeds:ProfileBatchSeeds.Regenerate)).Problems.Any(p=>p.Code=="regenerate-unsupported"),"Legacy_NewSeedsDoesNotApplyToAConvertedRecipe");
            var partial=batch.Plan(Request(d,Path.Combine(root,"c"),"lote",selection:[d.Operations[0].Id]));
            check(d.Operations.Length==1||partial.Problems.Any(p=>p.Code=="legacy-stream-partial"),"Legacy_AConvertedRecipeRunsWhole");
        }
        finally{Directory.Delete(root,true);}
    }

    // ---- selection -------------------------------------------------------------------------------------------------------

    private static void Selection(Action<bool,string> check)
    {
        using var f=Project(GameVersion.USUM);
        string root=Temp("selection");
        try
        {
            var synthetic=new Synthetic();var batch=new ProfileBatch(f.Session,new ProfileExecutorRegistry([synthetic]),rebuild:FakeRebuild);
            var d=Doc(PerRun,Op(1,"moves.randomize","derived",Banner),Op(2,"personal.modify","none",Header,9,dependsOn:[G(1)]));
            var missing=batch.Plan(Request(d,Path.Combine(root,"a"),"lote",selection:[G(2)]));
            check(!missing.Executable&&missing.Problems.Any(p=>p.Code=="selection-invalid"),"Selection_ADependencyLeftOutIsRefused");
            var before=Files(f);
            var partial=Run(batch.ExecuteAsync(batch.Plan(Request(d,Path.Combine(root,"a"),"lote",count:2,selection:[G(1)]))));
            check(partial.Completed==2&&partial.Roms.All(r=>r.Report!.Units.Count==1&&r.Report.Units[0].Operations.Single()==G(1)),"Selection_OnlyTheSelectedOperationsRun");
            var manifest=JsonNode.Parse(File.ReadAllText(partial.Manifest))!;
            check(manifest["selection"]!.AsArray().Select(x=>x!.GetValue<string>()).SequenceEqual([G(1)])&&manifest["operations"]!.AsArray().Count==1,"Selection_ManifestRecordsTheSelection");
        }
        finally{Directory.Delete(root,true);}
    }

    // ---- failures and cancellation ---------------------------------------------------------------------------------------

    private static void Failures(Action<bool,string> check)
    {
        using var f=Project(GameVersion.USUM);
        string root=Temp("failures");
        try
        {
            var d=Doc(PerRun,Op(1,"moves.randomize","derived",Banner));
            var before=Files(f);
            var failing=new Synthetic{FailOnCall=2};
            var batch=new ProfileBatch(f.Session,new ProfileExecutorRegistry([failing]),rebuild:FakeRebuild);
            var plan=batch.Plan(Request(d,Path.Combine(root,"a"),"lote"));
            var result=Run(batch.ExecuteAsync(plan));
            check(result.Roms.Select(r=>r.Status).SequenceEqual(["completed","failed","completed"])&&!File.Exists(plan.Roms[1].File(plan.Request))&&
                result.Roms[1].Error!.Contains("fallo sintético")&&File.Exists(result.Roms[0].File)&&File.Exists(result.Roms[2].File),"Failure_OneRomFailsAndTheOthersAreKept");
            var manifest=JsonNode.Parse(File.ReadAllText(plan.Manifest))!;
            check(manifest["roms"]![1]!["status"]!.GetValue<string>()=="failed"&&manifest["roms"]![1]!["file"] is null&&manifest["roms"]![1]!["error"] is not null,"Failure_ManifestRecordsTheFailedRomWithoutAFile");
            check(Same(before,Files(f))&&!Directory.EnumerateDirectories(Path.Combine(root,"a")).Any(),"Failure_SourceIntactAndNoWorkingCopyLeft");

            var broken=new ProfileBatch(f.Session,new ProfileExecutorRegistry([new Synthetic()]),rebuild:(_,target,_,_)=>{File.WriteAllBytes(target,new byte[10]);return Task.CompletedTask;});
            var bad=broken.Plan(Request(d,Path.Combine(root,"b"),"lote",count:1));
            var badResult=Run(broken.ExecuteAsync(bad));
            check(badResult.Roms.Single().Status=="failed"&&!File.Exists(bad.Roms[0].File(bad.Request)),"Failure_AnInvalidRebuildIsNeverPresentedAsARom");

            using var cancel=new CancellationTokenSource();
            var stopping=new Synthetic{OnCall=call=>{if(call==2)cancel.Cancel();}};
            var cancellable=new ProfileBatch(f.Session,new ProfileExecutorRegistry([stopping]),rebuild:FakeRebuild);
            var plan2=cancellable.Plan(Request(d,Path.Combine(root,"c"),"lote"));
            var cancelled=Run(cancellable.ExecuteAsync(plan2,null,cancel.Token));
            check(cancelled.Cancelled&&cancelled.Roms.Select(r=>r.Status).SequenceEqual(["completed","cancelled","cancelled"])&&File.Exists(cancelled.Roms[0].File)&&
                !File.Exists(plan2.Roms[1].File(plan2.Request))&&!File.Exists(plan2.Roms[2].File(plan2.Request)),"Cancel_StopsSafelyKeepsCompletedRomsAndPresentsNoIncompleteOne");
            var m2=JsonNode.Parse(File.ReadAllText(plan2.Manifest))!;
            check(m2["cancelled"]!.GetValue<bool>()&&m2["roms"]![1]!["status"]!.GetValue<string>()=="cancelled"&&Same(before,Files(f))&&!Directory.EnumerateDirectories(Path.Combine(root,"c")).Any(),
                "Cancel_ManifestSaysCancelledAndNothingIsLeftBehind");
            using var already=new CancellationTokenSource();already.Cancel();
            var none=Run(cancellable.ExecuteAsync(cancellable.Plan(Request(d,Path.Combine(root,"d"),"lote",count:2)),null,already.Token));
            check(none.Completed==0&&none.Roms.All(r=>r.Status=="cancelled"),"Cancel_BeforeTheFirstRomBuildsNothing");
        }
        finally{Directory.Delete(root,true);}
    }

    // ---- isolated copies -------------------------------------------------------------------------------------------------

    private static void Copies(Action<bool,string> check)
    {
        using var f=Project(GameVersion.USUM);
        string root=Temp("copies");
        try
        {
            // A history in the source travels with every copy, as the runner reads it on the project.
            var synthetic=new Synthetic();var executors=new ProfileExecutorRegistry([synthetic]);
            var applied=ProfileRunner.Plan(Doc(PerRun,Op(2,"personal.modify","none",Header,5)),f.Session,new(){Master=1},executors);
            Run(ProfileRunner.ExecuteAsync(applied,f.Session));
            var before=Files(f);string journal=f.Session.History.JournalPath;
            var origin=ProfileBatch.Origin(f.Session);
            string copy=Path.Combine(root,"copia");
            string content=ProfileBatch.CopyProject(f.Session,copy,origin);
            var copied=ProfileBatch.OpenCopy(f.Session,copy);
            check(content==ProfileBatch.ContentSha256(before)&&File.ReadAllBytes(copied.History.JournalPath).SequenceEqual(File.ReadAllBytes(journal))&&
                copied.History.JournalPath.StartsWith(Path.GetFullPath(copy),StringComparison.OrdinalIgnoreCase)&&
                ProfileApplications.List(copied).Count==1,"Copy_CarriesTheProjectHistory");
            byte[] mine=File.ReadAllBytes(Path.Combine(copy,"ExeFS","banner.bin"));mine[0]^=0xFF;File.WriteAllBytes(Path.Combine(copy,"ExeFS","banner.bin"),mine);
            check(Same(before,Files(f)),"Copy_IsIndependentOfTheSource");
            string file=Path.Combine(f.Root,"ExeFS","banner.bin");byte[] original=File.ReadAllBytes(file);
            var changed=(byte[])original.Clone();changed[1]^=0xFF;File.WriteAllBytes(file,changed);
            bool refused=false;try{ProfileBatch.CopyProject(f.Session,Path.Combine(root,"copia2"),origin);}catch(IOException){refused=true;}
            File.WriteAllBytes(file,original);
            check(refused,"Copy_RefusesASourceChangedSinceTheBatchStarted");
            bool exists=false;try{ProfileBatch.CopyProject(f.Session,copy,origin);}catch(IOException){exists=true;}
            check(exists,"Copy_NeverWritesIntoAnExistingFolder");
        }
        finally{Directory.Delete(root,true);}
    }

    // ---- R01: kept working copies --------------------------------------------------------------------------------------------

    private static void Retention(Action<bool,string> check)
    {
        using var f=Project(GameVersion.USUM);
        string root=Temp("retention");
        try
        {
            var d=Doc(PerRun,Op(1,"moves.randomize","derived",Banner));
            var stuck=new Synthetic{EngineStuckOnCall=2};
            var batch=new ProfileBatch(f.Session,new ProfileExecutorRegistry([stuck]),rebuild:FakeRebuild);
            var plan=batch.Plan(Request(d,Path.Combine(root,"out"),"lote"));
            var result=Run(batch.ExecuteAsync(plan));
            string? kept=result.Roms[1].Retained;
            check(result.Roms.Select(r=>r.Status).SequenceEqual(["completed","failed","completed"])&&result.Retained.Count==1&&kept is not null&&
                Directory.Exists(kept)&&File.Exists(Path.Combine(kept,"ExeFS","banner.bin")),"Retain_UnconfirmedEngineCopySurvivesTheBatchCleanup");
            // The batch's scratch folder holds only the kept copy: the other ROMs' copies and temporaries are gone.
            string scratch=Path.GetDirectoryName(kept!)!;
            check(Directory.Exists(scratch)&&Directory.EnumerateFileSystemEntries(scratch).Select(Path.GetFullPath).SequenceEqual([Path.GetFullPath(kept!)]),
                "Retain_OnlyTheKeptCopyStaysInTheScratchFolder");
            // JSON escapes «\\»: compare the unescaped text.
            string text=File.ReadAllText(plan.Manifest).Replace("\\\\","\\");var m=JsonNode.Parse(File.ReadAllText(plan.Manifest))!;
            check(m["roms"]![1]!["retained"]!.GetValue<string>()==Path.GetRelativePath(Path.Combine(root,"out"),kept!).Replace('\\','/')&&
                !text.Contains(Path.GetFullPath(Path.GetTempPath()),StringComparison.OrdinalIgnoreCase),"Retain_ManifestNamesTheKeptCopyWithoutLocalPaths");
            // The runner's own kept stages (P1.4), named in the error: removed here, the test owns them.
            foreach(System.Text.RegularExpressions.Match x in System.Text.RegularExpressions.Regex.Matches(result.Roms[1].Error!,System.Text.RegularExpressions.Regex.Escape(Path.Combine(Path.GetFullPath(Path.GetTempPath()),ProfileStage.Prefix))+"[0-9a-f]{32}"))
                if(Directory.Exists(x.Value))Directory.Delete(x.Value,true);
        }
        finally{Directory.Delete(root,true);}
    }

    // ---- R02: the batch's common inputs ----------------------------------------------------------------------------------------

    private static void Identity(Action<bool,string> check)
    {
        string root=Temp("identity");
        try
        {
            using(var f=Project(GameVersion.USUM))
            {
                // The source has a history: it is part of every ROM's starting point.
                var executors=new ProfileExecutorRegistry([new Synthetic()]);
                Run(ProfileRunner.ExecuteAsync(ProfileRunner.Plan(Doc(PerRun,Op(2,"personal.modify","none",Header,5)),f.Session,new(){Master=1},executors),f.Session));
                var origin=ProfileBatch.Origin(f.Session);
                string journal=f.Session.History.JournalPath;const string journalKey="history/journal";
                check(origin.Files.ContainsKey(journalKey)&&!origin.Content.ContainsKey(journalKey)&&origin.Content.All(p=>origin.Files[p.Key]==p.Value),
                    "Identity_OriginPinsTheHistoryBesideTheContentSnapshot");
                var d=Doc(PerRun,Op(1,"moves.randomize","derived",Banner));
                var before=Files(f);
                // The history changes after ROM 1 was copied: ROM 2 and 3 are refused, ROM 1 is kept.
                byte[] original=File.ReadAllBytes(journal);
                var batch=new ProfileBatch(f.Session,executors,rebuild:FakeRebuild){AfterStage=n=>{if(n==1)File.WriteAllBytes(journal,[..original,(byte)' ']);}};
                var result=Run(batch.ExecuteAsync(batch.Plan(Request(d,Path.Combine(root,"history"),"lote"))));
                File.WriteAllBytes(journal,original);
                check(result.Roms.Select(r=>r.Status).SequenceEqual(["completed","failed","failed"])&&result.Roms[1].Error!.Contains("cambió")&&
                    result.Roms[1].Error!.Contains(journalKey)&&result.Roms[1].File is null,"Identity_HistoryChangedBetweenTwoRomsIsRefused");
                // A RomFS file changes after ROM 1 and is restored after ROM 2: only the ROMs copied from the original bytes are built.
                string game=Path.Combine(f.Root,"RomFS","preview-fixture.bin");if(!File.Exists(game))game=Directory.EnumerateFiles(f.Game.RomFS,"preview-fixture.bin",SearchOption.AllDirectories).First();
                byte[] bytes=File.ReadAllBytes(game);
                var content=new ProfileBatch(f.Session,executors,rebuild:FakeRebuild){AfterStage=n=>{if(n==1)File.WriteAllBytes(game,[(byte)(bytes[0]^0xFF),..bytes[1..]]);}};
                var changed=Run(content.ExecuteAsync(content.Plan(Request(d,Path.Combine(root,"content"),"lote",count:2))));
                File.WriteAllBytes(game,bytes);
                check(changed.Roms.Select(r=>r.Status).SequenceEqual(["completed","failed"])&&Same(before,Files(f)),"Identity_ContentChangedBetweenTwoRomsIsRefused");
                // An interrupted save that appears between two ROMs is refused, never recovered (P1.4).
                string pending=journal+".pending";
                var saving=new ProfileBatch(f.Session,executors,rebuild:FakeRebuild){AfterStage=n=>{if(n==1)Directory.CreateDirectory(pending);}};
                var interrupted=Run(saving.ExecuteAsync(saving.Plan(Request(d,Path.Combine(root,"pending"),"lote",count:2))));
                bool stillThere=Directory.Exists(pending);Directory.Delete(pending,true);
                check(interrupted.Roms.Select(r=>r.Status).SequenceEqual(["completed","failed"])&&stillThere,"Identity_InterruptedSaveBetweenTwoRomsIsRefusedNotRecovered");
            }
            using(var oras=Project(GameVersion.ORAS))
            {
                // ORAS: the NCCH header is not in the content snapshot, but it is the title's identity and is pinned with the batch.
                string ncch=Path.Combine(oras.Root,"HeaderNCCH0.bin");var header=new byte[0x200];header[0x100]=(byte)'N';File.WriteAllBytes(ncch,header);
                var origin=ProfileBatch.Origin(oras.Session);
                check(!origin.Content.ContainsKey("HeaderNCCH0.bin")&&origin.Files.ContainsKey("HeaderNCCH0.bin"),"Identity_OrasNcchHeaderIsPinnedOutsideTheSnapshot");
                var d=DocFor(PerRun,new("3ds","ORAS",6,["OR","AS"]),Op(1,"moves.randomize","derived",Banner,game:"oras"));
                var batch=new ProfileBatch(oras.Session,new ProfileExecutorRegistry([new Synthetic()]),rebuild:FakeRebuild)
                    {AfterStage=n=>{if(n==1){header[0x101]=(byte)'C';File.WriteAllBytes(ncch,header);}}};
                var plan=batch.Plan(Request(d,Path.Combine(root,"oras"),"lote",count:2));
                var result=plan.Executable?Run(batch.ExecuteAsync(plan)):null;
                check(result is not null&&result.Roms.Select(r=>r.Status).SequenceEqual(["completed","failed"])&&result.Roms[1].Error!.Contains("HeaderNCCH0.bin"),
                    "Identity_OrasHeaderChangedBetweenTwoRomsIsRefused"+(plan.Executable?"":" · "+string.Join(" · ",plan.Problems.Select(p=>p.Message))));
                // The same header copied into the copy, and a header added after the start, are also part of the identity.
                header[0x101]=0;File.WriteAllBytes(ncch,header);
                var start=ProfileBatch.Origin(oras.Session);
                File.WriteAllBytes(Path.Combine(oras.Root,"ncchheader.bin"),header);
                bool added=false;try{ProfileBatch.CopyProject(oras.Session,Path.Combine(root,"oras-added"),start);}catch(IOException){added=true;}
                File.Delete(Path.Combine(oras.Root,"ncchheader.bin"));
                ProfileBatch.CopyProject(oras.Session,Path.Combine(root,"oras-copy"),start);
                check(added&&File.ReadAllBytes(Path.Combine(root,"oras-copy","HeaderNCCH0.bin")).SequenceEqual(header),"Identity_HeaderAddedAfterTheStartIsRefused");
            }
        }
        finally{Directory.Delete(root,true);}
    }

    // ---- R04: files, statuses and manifest agree -----------------------------------------------------------------------------

    private static void Coherence(Action<bool,string> check)
    {
        // Keeping projects needs the history inside the project (the default outside development and tests).
        string? state=Environment.GetEnvironmentVariable("PROGRESSIVE_STATE_DIR");
        Environment.SetEnvironmentVariable("PROGRESSIVE_STATE_DIR",null);
        try{CoherenceInProject(check);}
        finally{Environment.SetEnvironmentVariable("PROGRESSIVE_STATE_DIR",state);}
    }
    private static void CoherenceInProject(Action<bool,string> check)
    {
        using var f=Project(GameVersion.USUM);
        string root=Temp("coherence");
        try
        {
            check(!ProfileBatch.HistoryOutside(f.Session),"Coherence_FixtureKeepsItsHistoryInTheProject");
            var d=Doc(PerRun,Op(1,"moves.randomize","derived",Banner));
            var executors=new ProfileExecutorRegistry([new Synthetic()]);
            // ROM 2's project folder appears after the plan: its ROM is valid and published, its project is not kept, and both are reported.
            string output=Path.Combine(root,"keep");
            var batch=new ProfileBatch(f.Session,executors,rebuild:FakeRebuild);
            var keep=Request(d,output,"lote",count:2) with {KeepProjects=true};
            var plan=batch.Plan(keep);
            Directory.CreateDirectory(plan.Roms[1].ProjectFolder(keep));
            var result=Run(batch.ExecuteAsync(plan));
            var rom2=result.Roms[1];
            check(result.Roms.All(r=>r.Status=="completed")&&result.Roms[0].Project is not null&&Directory.Exists(result.Roms[0].Project)&&
                rom2.File is not null&&File.Exists(rom2.File)&&rom2.Project is null&&rom2.ProjectError is not null&&rom2.Retained is not null&&Directory.Exists(rom2.Retained)&&
                !Directory.EnumerateFileSystemEntries(plan.Roms[1].ProjectFolder(keep)).Any(),"Coherence_ValidRomPublishedAndProjectFailureReportedApart");
            var m=JsonNode.Parse(File.ReadAllText(plan.Manifest))!["roms"]![1]!;
            check(m["status"]!.GetValue<string>()=="completed"&&m["file"]!.GetValue<string>()==Path.GetFileName(rom2.File)&&m["sha256"]!.GetValue<string>()==rom2.Sha256&&
                m["projectError"] is not null&&m["project"] is null&&m["retained"] is not null,"Coherence_ManifestIdentifiesThePublishedRomAndTheProjectFailure");

            // A manifest that appears after the plan is never replaced: the batch does not start.
            var late=batch.Plan(Request(d,Path.Combine(root,"late"),"lote",count:2));
            Directory.CreateDirectory(Path.Combine(root,"late"));File.WriteAllText(late.Manifest,"ajeno");
            bool refused=false;try{Run(batch.ExecuteAsync(late));}catch(IOException){refused=true;}
            check(refused&&File.ReadAllText(late.Manifest)=="ajeno"&&!File.Exists(late.ProfileCopy)&&!File.Exists(late.Roms[0].File(late.Request)),
                "Coherence_ManifestAppearedAfterThePlanIsNotOverwritten");

            // A manifest replaced during the batch is not overwritten: the batch stops there and says so.
            string replaced="otro lote";ProfileBatchPlan? running=null;
            var foreign=new ProfileBatch(f.Session,executors,rebuild:FakeRebuild){AfterStage=n=>{if(n==2)File.WriteAllText(running!.Manifest,replaced);}};
            running=foreign.Plan(Request(d,Path.Combine(root,"foreign"),"lote",count:3));
            var stopped=Run(foreign.ExecuteAsync(running));
            check(File.ReadAllText(running.Manifest)==replaced&&stopped.ManifestError is not null&&stopped.Cancelled&&stopped.Roms[0].Status=="completed"&&
                stopped.Roms[2].Status=="cancelled"&&!File.Exists(running.Roms[2].File(running.Request)),"Coherence_ManifestOfAnotherBatchIsNeverReplaced");
        }
        finally{Directory.Delete(root,true);}
    }

    // ---- view ------------------------------------------------------------------------------------------------------------

    private static void Ui(Action<bool,string> check)
    {
        using var f=Project(GameVersion.USUM);
        string root=Temp("ui");
        try
        {
            var library=new ProfileLibrary(Path.Combine(root,"lib"));
            var d=library.Save(Doc(PerRun,Op(1,"moves.randomize","derived",Banner),Op(2,"personal.modify","none",Header,9,dependsOn:[G(1)]),
                Op(3,"trainers.randomize","explicit",Header,seed:RngContext.ForOperation(5,Guid.Parse(G(3))).Describe())));
            var stopping=new Synthetic();
            var hub=new BatchHubView(f.Session,new BatchRomBuilderView(f.Session),library,new ProfileExecutorRegistry([stopping]),FakeRebuild);
            var view=hub.Profiles;
            check(hub.Tabs.Items.Count==2&&((TabItem)hub.Tabs.Items[1]).Content is BatchRomBuilderView&&hub.Classic is not null,"Ui_ClassicBatchStaysAvailableInItsOwnTab");
            Capture(hub,1280,860,"lote-vacio");
            view.Show(d,"library");
            view.DestinationBox.Text=Path.Combine(root,"out");view.MasterBox.Text="2026";view.CountBox.Text="3";
            Wait(view.PlanAsync());
            check(view.LastPlan is {Executable:true}&&view.BuildButton!.IsEnabled&&!Directory.Exists(Path.Combine(root,"out")),"Ui_PlanShowsSeedsAndWritesNothing");
            check(view.PlanHeadline.Text.Contains("3 de 3 ROMs")&&view.LastPlan!.Warnings.Count>0,"Ui_PlanSaysHowManyRomsAndWarnsAboutRecordedSeeds");
            Capture(hub,1280,860,"lote-plan");
            view.CountBox.Text="2";
            check(view.LastPlan is null&&!view.BuildButton!.IsEnabled,"Ui_AnyChangeInvalidatesThePlan");
            // A planning that ends after the configuration changed is discarded; a second planning meanwhile is refused.
            var stale=view.PlanAsync();
            bool planning=view.Planning;
            var second=view.PlanAsync();
            bool refusedSecond=second.IsCompleted&&view.StatusText.Contains("planificación en curso");
            view.CountBox.Text="4";
            Wait(stale);Wait(second);
            check(planning&&refusedSecond&&!view.Planning,"Ui_OnlyOnePlanningAtATime");
            check(view.LastPlan is null&&!view.BuildButton!.IsEnabled&&view.StatusText.Contains("se descartó"),"Ui_StalePlanIsDiscarded");
            Wait(view.BuildAsync());
            check(view.LastResult is null&&!Directory.Exists(Path.Combine(root,"out")),"Ui_NothingIsGeneratedWithoutACurrentPlan");
            view.CountBox.Text="2";
            Wait(view.PlanAsync());
            // Controls are locked while it runs, except «Cancelar»; leaving is refused.
            bool sawRunning=false,leaveRefused=false,cancelVisible=false,classicLocked=false,stayedOnProfile=false,secondRefused=false;
            stopping.OnCall=call=>{if(call==1){Application.Current.Dispatcher.Invoke(()=>
            {
                sawRunning=view.Running;leaveRefused=!hub.ConfirmLeave();cancelVisible=view.CancelButton!.Visibility==Visibility.Visible&&view.CancelButton.IsEnabled&&!view.BuildButton!.IsEnabled;
                classicLocked=!((TabItem)hub.Tabs.Items[1]).IsEnabled;
                hub.Tabs.SelectedIndex=1;stayedOnProfile=hub.Tabs.SelectedIndex==0;
                var again=view.BuildAsync();secondRefused=again.IsCompleted&&view.Running;
            });}};
            var build=view.BuildAsync();
            Wait(build);
            check(sawRunning&&leaveRefused&&cancelVisible,"Ui_RunLocksTheViewKeepsCancelAndRefusesLeaving");
            check(classicLocked&&stayedOnProfile&&secondRefused,"Ui_RunKeepsItsTabInFrontAndRefusesAnotherGeneration");
            check(((TabItem)hub.Tabs.Items[1]).IsEnabled,"Ui_ClassicTabAvailableAgainAfterTheRun");
            check(view.LastResult is {Completed:2}&&!view.Running&&view.CancelButton!.Visibility==Visibility.Collapsed&&hub.ConfirmLeave()&&!view.BuildButton!.IsEnabled,"Ui_ResultsShownAndControlsRecovered");
            Capture(hub,1280,860,"lote-resultado");
            // Repeat from the manifest: same profile and seeds, another base name; the comparison is shown.
            view.LoadManifest(view.LastResult!.Manifest);
            check(view.Current?.Id==d.Id&&view.CountBox.Text=="2"&&view.MasterBox.Text=="2026"&&view.BaseNameBox.Text.EndsWith("_repeticion"),"Ui_RepeatLoadsTheBatchFromItsManifest");
            stopping.OnCall=null;
            Wait(view.PlanAsync());Wait(view.BuildAsync());
            check(view.LastResult is {Completed:2}&&Descendants<TextBlock>(view).Any(t=>t.Text.Contains("2 de 2 ROMs tienen el mismo contenido")),"Ui_RepeatShowsTheContentComparison");
            Capture(hub,1280,860,"lote-repeticion");
            // A cancelled run.
            view.BaseNameBox.Text="cancelado";Wait(view.PlanAsync());
            stopping.Calls=0;stopping.OnCall=call=>{if(call==1)view.CancelRun();};
            Wait(view.BuildAsync());
            check(view.LastResult is {Cancelled:true,Completed:0}&&view.StatusText.Contains("cancelado"),"Ui_CancelReportsACancelledBatch");
            Capture(hub,1280,860,"lote-cancelado");
            check(!Descendants<FrameworkElement>(hub).OfType<TextBlock>().Any(t=>t.ActualWidth>1280),"Ui_NoTextWiderThanTheWindow");
            // The classic Batch generating: its tab stays in front and no profile batch starts.
            var busy=typeof(BatchRomBuilderView).GetField("_busy",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!;
            view.BaseNameBox.Text="mientras-clasico";Wait(view.PlanAsync());
            hub.Tabs.SelectedIndex=1;busy.SetValue(hub.Classic,true);
            hub.Tabs.SelectedIndex=0;bool keptClassic=hub.Tabs.SelectedIndex==1;
            Wait(view.BuildAsync());bool refusedProfile=view.StatusText.Contains("receta clásica")&&!File.Exists(Path.Combine(root,"out","mientras-clasico"+ProfileBatch.ManifestSuffix));
            busy.SetValue(hub.Classic,false);hub.Tabs.SelectedIndex=0;
            check(keptClassic&&refusedProfile&&hub.Tabs.SelectedIndex==0,"Ui_ClassicRunKeepsItsTabAndBlocksAProfileBatch");
            MainWindowRoute(check);
        }
        finally{Directory.Delete(root,true);}
    }

    private static void MainWindowRoute(Action<bool,string> check)
    {
        using var f=Project(GameVersion.USUM);
        var main=new MainWindow{ShowInTaskbar=false,ShowActivated=false,Left=-32000,Top=-32000};
        try
        {
            main.Show();main.LoadProject(f.Session);main.ChooseExperience(false);
            var button=(Button)main.FindName("BatchRomButton");
            button.IsEnabled=true;button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
            var hosted=((ContentControl)main.FindName("SectionHost")).Content;
            check(hosted is BatchHubView {Classic:BatchRomBuilderView},"Ui_NavigationOpensBatchWithBothModes");
        }
        finally{main.Close();}
    }

    // ---- helpers ---------------------------------------------------------------------------------------------------------

    private static void Pump(){for(int i=0;i<4;i++){var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,()=>frame.Continue=false);Dispatcher.PushFrame(frame);}}
    private static void Wait(Task task){var clock=System.Diagnostics.Stopwatch.StartNew();while(!task.IsCompleted){if(clock.Elapsed.TotalSeconds>120)throw new TimeoutException();Pump();Thread.Sleep(5);}task.GetAwaiter().GetResult();}
    private static void Layout(FrameworkElement e,double w,double h){e.Measure(new Size(w,h));e.Arrange(new Rect(0,0,w,h));e.UpdateLayout();Pump();}
    private static void Capture(FrameworkElement view,int w,int h,string name)
    {
        Layout(view,w,h);
        var image=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);image.Render(view);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
        string folder=Path.Combine(AppContext.BaseDirectory,"profile-batch");Directory.CreateDirectory(folder);
        using var output=File.Create(Path.Combine(folder,name+".png"));png.Save(output);
    }
    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T:DependencyObject
    {
        int count=VisualTreeHelper.GetChildrenCount(parent);
        for(int i=0;i<count;i++){var child=VisualTreeHelper.GetChild(parent,i);if(child is T t)yield return t;foreach(var next in Descendants<T>(child))yield return next;}
    }
}
