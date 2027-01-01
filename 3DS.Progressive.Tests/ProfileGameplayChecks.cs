using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core;
using pk3DS.Core.CTR;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using static ProfileSecondaryChecks;

/// <summary>
/// Profile V2 executors of the native gameplay patches (P1.4-D4-B): <c>patch.catch-zones</c>, <c>patch.move-relearner</c>, <c>patch.mega-unlock</c>,
/// <c>patch.trainer-classes</c>, <c>patch.rare-candy</c>, <c>patch.disguise</c> and <c>patch.multitype</c>. The reference is the installer: it saves on
/// project A, a profile is made from that history, the runner applies it on an identical project B, and the profile rebuilt from B runs again on C.
/// Synthetic files built by the tests (none is an original resource). The Catch Zones manifest, the Multitype profiles and the relearner engine of
/// the positive cases are synthetic stand-ins given through the internal test seam; Rare Candy (USUM) and Disguise need original files and are
/// covered only by their refusals. No ROM, not in game: equal bytes here do not attest the exact reproduction of a real ROM.
/// </summary>
internal static class ProfileGameplayChecks
{
    private const ulong X=0x0004000000055D00,AlphaSapphire=0x000400000011C500,OmegaRuby=0x000400000011C400,UltraMoon=0x00040000001B5100;
    private sealed record Case(string Type,string Label,GameVersion[] Games,Action<Fixture> Setup,Action<GameProjectSession> Apply,bool Toggle=false);

    // ---- synthetic fixtures ---------------------------------------------------------------------------------------------------

    internal static byte[] Ncch(ulong title){byte[] n=new byte[0x200];"NCCH"u8.CopyTo(n.AsSpan(0x100));BitConverter.GetBytes(title).CopyTo(n,0x118);return n;}
    private static void Header(Fixture f,ulong title)=>File.WriteAllBytes(Path.Combine(f.Root,"HeaderNCCH0.bin"),Ncch(title));

    private static readonly byte[] Source=Enumerable.Range(0,100).Select(i=>(byte)i).ToArray(),Target=[..Source,250];
    /// <summary>One compressed encounter member, one map member and one raw file in their source state (CatchZoneIntegrationChecks).</summary>
    internal static void CatchZones(Fixture f)
    {
        f.WriteGarc(Path.Combine(f.Game.RomFS,f.Game.GetGARCFileName("encdata")),[GameCatchZoneService.Compress(Source),[7,8,9]],f.Game.GetGARCReference("encdata"));
        f.WriteGarc(Path.Combine(f.Game.RomFS,f.Game.GetGARCFileName("mapGR")),[Source,[6,5,4]],f.Game.GetGARCReference("mapGR"));
        File.WriteAllBytes(Path.Combine(f.Game.RomFS,"extra.bin"),Source);
    }
    /// <summary>A synthetic manifest of the test (format 2, three files), never the application's.</summary>
    private static byte[] Manifest(string family,byte extra=1)
    {
        CatchZoneFile Entry(string scope,string path)=>new(){Scope=scope,Path=path,Length=Source.Length,TargetLength=Target.Length,
            SourceSha256=CatchZonePatchEngine.Hash(Source),TargetSha256=CatchZonePatchEngine.Hash(Target),PatchMode="delta",
            Delta=[new(){CopyOffset=0,Length=Source.Length},new(){Length=1,Data="+g=="}]};
        var files=new List<CatchZoneFile>{Entry("encdata","dec_000.bin"),Entry("mapGR","000.bin"),Entry("raw","extra.bin")};
        if(extra!=1)files[2].SourceVariants=[new(){Label="otra",SourceSha256=new string('A',64),TargetSha256=new string('B',64)}];
        return JsonSerializer.SerializeToUtf8Bytes(new CatchZoneManifest{Format=2,Game=family,Files=files});
    }
    /// <summary>The synthetic Battle.cro of SystemsExpansionChecks: CRO header and the original story-gate instruction; and a static.crr.</summary>
    internal static void Battle(Fixture f)
    {
        byte[] battle=new byte[0x9D300];"CRO0"u8.CopyTo(battle.AsSpan(0x80));
        foreach(var (o,v) in new[]{(0xB0,0x400),(0xB4,0x9D000-0x400),(0xB8,0x300),(0xBC,0x10),(0xC0,0x280)})BitConverter.GetBytes(v).CopyTo(battle,o);
        new byte[]{0x01,0x00,0x00,0x0A}.CopyTo(battle,0x9CE24);
        File.WriteAllBytes(Path.Combine(f.Game.RomFS,"Battle.cro"),battle);
        string crr=Path.Combine(f.Game.RomFS,".crr","static.crr");Directory.CreateDirectory(Path.GetDirectoryName(crr)!);
        // One entry, for the one CRO, whose hash does not credit it yet.
        byte[] table=Enumerable.Repeat((byte)0xA5,0x400).ToArray();BitConverter.GetBytes(0x380).CopyTo(table,0x350);BitConverter.GetBytes(1).CopyTo(table,0x354);
        File.WriteAllBytes(crr,table);
    }
    /// <summary>X: NCCH header and the 785 trdata records, one class in five changed (the original class table is the application's).</summary>
    internal static void Classes(Fixture f)
    {
        Header(f,X);byte[] classes=GameXYTrainerClassService.OriginalClasses();
        var reference=f.Game.GetGARCReference("trdata");string path=Path.Combine(f.Game.RomFS,reference.Reference);
        var old=File.Exists(path)?new GARC.MemGARC(File.ReadAllBytes(path)).Files:[];
        var records=new byte[785][];records[0]=old.Length>0&&old[0].Length is 0 or 16 or 20?old[0]:new byte[20];
        for(int id=1;id<records.Length;id++)
        {
            byte[] r=id<old.Length&&old[id].Length==20?(byte[])old[id].Clone():new byte[20];
            // The added trainers have one Pokémon: the trainer engine reads every team.
            if(id>=old.Length){r[0]=3;r[3]=1;r[13]=0xC3;r[16]=0xFF;r[17]=10;}
            r[1]=id%5==0?(byte)(classes[id]^1):classes[id];records[id]=r;
        }
        f.WriteGarc(path,records,reference);
        var teamReference=f.Game.GetGARCReference("trpoke");string teams=Path.Combine(f.Game.RomFS,teamReference.Reference);
        var current=File.Exists(teams)?new GARC.MemGARC(File.ReadAllBytes(teams)).Files:[];
        byte[] one=current.Length>1&&current[1].Length>=18?current[1][..18]:new byte[18];
        f.WriteGarc(teams,Enumerable.Range(0,785).Select(i=>i<current.Length?current[i]:(byte[])one.Clone()).ToArray(),teamReference);
    }
    /// <summary>Ultra Moon: the synthetic code.bin of MultitypeUnlockChecks (its own profiles are the seam's) and its NCCH header.</summary>
    internal static void Multitype(Fixture f)
    {
        File.WriteAllBytes(Path.Combine(f.Game.ExeFS,"code.bin"),MultitypeCode);Header(f,UltraMoon);
    }
    private static readonly (byte[] Code,MultitypeUnlockProfile[] Profiles) MultitypeSynthetic=MultitypeUnlockChecks.Synthetic();
    private static byte[] MultitypeCode=>MultitypeSynthetic.Code;
    /// <summary>Ultra Moon with the story text the relearner compares (synthetic bytes) and a code.bin.</summary>
    internal static void Relearner(Fixture f)
    {
        // English and Spanish banks (the opened project reads the one of its language).
        var reference=f.Game.GetGARCReference("storytext");
        foreach(string story in new[]{2,6}.Select(l=>Path.Combine(f.Game.RomFS,reference.GetRelativeGARC(l).Reference)))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(story)!);
            File.WriteAllBytes(story,Enumerable.Range(0,512).Select(i=>(byte)(i*13)).ToArray());
        }
        string code=Path.Combine(f.Game.ExeFS,"code.bin");if(!File.Exists(code))File.WriteAllBytes(code,new byte[0x1000]);
        Header(f,UltraMoon);
    }

    // ---- the seam's catalogs: a temporary folder of this run ----------------------------------------------------------------

    private sealed class Seam:IDisposable
    {
        internal readonly string Folder=Path.Combine(Path.GetTempPath(),"dr-d4b-"+Guid.NewGuid().ToString("N"));
        internal Seam(){Directory.CreateDirectory(Folder);}
        internal string File(string name,byte[] bytes){string path=Path.Combine(Folder,name);System.IO.File.WriteAllBytes(path,bytes);return path;}
        internal string ManifestFor(GameVersion version)=>File(version==GameVersion.ORAS?"ORAS.json":"XY.json",Manifest(version==GameVersion.ORAS?"ORAS":"XY"));
        /// <summary>
        /// A stand-in for the original relearner engine (<c>--relearner-preview</c>). It copies the story text and ExeFS code of the project it is
        /// given into its own copy, changes the last byte of each unless <paramref name="mode"/> says otherwise, and writes the report. The modes
        /// that misbehave on the project it is given: <c>touch</c> (appends a byte), <c>samehash</c> (changes a byte keeping size and write time),
        /// <c>add</c> and <c>remove</c> (a file of its RomFS), and <c>hang</c> (starts a child of its own, writes <see cref="Started"/> with the ids of
        /// the three processes and waits until it is ended or <see cref="Stop"/> appears; the child waits for <see cref="Stop"/> too), and <c>orphan</c>
        /// (works as <c>ok</c> but leaves that child running until <see cref="Stop"/> appears).
        /// </summary>
        internal string Started=>Path.Combine(Folder,"engine-started.txt");
        internal string Stop=>Path.Combine(Folder,"engine-stop.txt");
        /// <summary>A synthetic process that waits until <see cref="Stop"/> appears (the engine's child, and an unrelated process of the test).</summary>
        internal string Waiter
        {
            get
            {
                string script=Path.Combine(Folder,"waiter.ps1");
                if(!System.IO.File.Exists(script))System.IO.File.WriteAllText(script,"while(-not (Test-Path -LiteralPath '"+Stop+"')){Start-Sleep -Milliseconds 200}\r\n");
                return script;
            }
        }
        internal Process StartWaiter()=>Process.Start(new ProcessStartInfo("powershell.exe"){UseShellExecute=false,CreateNoWindow=true,
            ArgumentList={"-NoProfile","-NonInteractive","-ExecutionPolicy","Bypass","-File",Waiter}})!;
        internal string Runner(string mode,string story,string code)
        {
            string script=Path.Combine(Folder,"engine-"+mode+".ps1");
            System.IO.File.WriteAllText(script,$$"""
                $ErrorActionPreference='Stop';$request=$args[$args.Count-1]
                $mode='{{mode}}';$story='{{story}}';$code='{{code}}';$started='{{Started}}';$stop='{{Stop}}';$waiter='{{Waiter}}'
                $r=Get-Content -Raw -LiteralPath $request|ConvertFrom-Json
                if($mode -eq 'fail'){exit 3}
                if($mode -eq 'noreport'){exit 0}
                New-Item -ItemType Directory -Force -Path $r.StageRoot|Out-Null
                function Source($rel){$p=Join-Path $r.ProjectRoot $rel;if(Test-Path -LiteralPath $p){return $rel};$alt=Join-Path (Split-Path $rel) ('.'+(Split-Path $rel -Leaf));if(Test-Path -LiteralPath (Join-Path $r.ProjectRoot $alt)){return $alt};return $rel}
                if($mode -eq 'touch'){$p=Join-Path $r.ProjectRoot (Source $code);[IO.File]::AppendAllText($p,'x')}
                if($mode -eq 'samehash'){$p=Join-Path $r.ProjectRoot $story;$t=[IO.File]::GetLastWriteTimeUtc($p);$b=[IO.File]::ReadAllBytes($p);$b[0]=$b[0] -bxor 0xFF;[IO.File]::WriteAllBytes($p,$b);[IO.File]::SetLastWriteTimeUtc($p,$t)}
                $rom=Join-Path $r.ProjectRoot ($story.Split([char[]]'\/')[0])
                if($mode -eq 'add'){[IO.File]::WriteAllBytes((Join-Path $rom 'dr-extra.bin'),[byte[]](1,2,3))}
                if($mode -eq 'remove'){$keep=Join-Path $r.ProjectRoot $story;$v=Get-ChildItem -LiteralPath $rom -Recurse -File|Where-Object{$_.FullName -ne $keep}|Select-Object -First 1;Remove-Item -LiteralPath $v.FullName}
                if($mode -eq 'orphan'){
                  $parent=(Get-CimInstance Win32_Process -Filter "ProcessId=$PID").ParentProcessId
                  $child=Start-Process -FilePath powershell.exe -ArgumentList @('-NoProfile','-NonInteractive','-ExecutionPolicy','Bypass','-File',('"'+$waiter+'"')) -WindowStyle Hidden -PassThru
                  Set-Content -LiteralPath ($started+'.tmp') -Value "$parent $PID $($child.Id)";Move-Item -LiteralPath ($started+'.tmp') -Destination $started -Force
                }
                if($mode -eq 'hang'){
                  $parent=(Get-CimInstance Win32_Process -Filter "ProcessId=$PID").ParentProcessId
                  $child=Start-Process -FilePath powershell.exe -ArgumentList @('-NoProfile','-NonInteractive','-ExecutionPolicy','Bypass','-File',('"'+$waiter+'"')) -WindowStyle Hidden -PassThru
                  Set-Content -LiteralPath ($started+'.tmp') -Value "$parent $PID $($child.Id)";Move-Item -LiteralPath ($started+'.tmp') -Destination $started -Force
                  while(-not (Test-Path -LiteralPath $stop)){Start-Sleep -Milliseconds 200}
                }
                if($mode -ne 'nofile'){
                  foreach($rel in @($story,(Source $code))){
                    $b=[IO.File]::ReadAllBytes((Join-Path $r.ProjectRoot $rel));if($mode -ne 'noop'){$b[$b.Length-1]=$b[$b.Length-1] -bxor 0x5A}
                    $dst=Join-Path $r.StageRoot $rel;New-Item -ItemType Directory -Force -Path (Split-Path $dst)|Out-Null;[IO.File]::WriteAllBytes($dst,$b)
                  }
                }
                Set-Content -LiteralPath (Join-Path $r.StageRoot 'relearner-preview-report.txt') -Value 'Motor sintético de prueba.'
                exit 0
                """);
            return File("engine-"+mode+".cmd",System.Text.Encoding.ASCII.GetBytes("@powershell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \""+script+"\" %*\r\n@exit /b %ERRORLEVEL%\r\n"));
        }
        public void Dispose(){try{Directory.Delete(Folder,true);}catch(IOException){}}
    }

    private static void ApplyCatchZones(GameProjectSession s,string manifest){var e=new GameCatchZoneService(s,manifest);e.Apply(e.Preview());}
    private static void ApplyMega(GameProjectSession s){var e=new GameMegaUnlockService(s);var (file,changes)=e.Preview();e.Apply(file,changes);}
    private static void ApplyClasses(GameProjectSession s){var e=new GameXYTrainerClassService(s);e.Apply(e.Preview());}
    private static void ApplyMultitype(GameProjectSession s,bool enable)=>new GameMultitypeUnlockService(s,MultitypeSynthetic.Profiles).Save(1,new Dictionary<string,int>{["Enable"]=enable?1:0});
    private static void ApplyRelearner(GameProjectSession s,string runner){var e=new GameUsumRelearnerService(s,runner);e.Apply(e.PrepareAsync(_=>{}).GetAwaiter().GetResult());}
    private static void Repair(GameProjectSession s,bool crr){var e=new GameCroIntegrityService(s);e.Apply(e.Preview(crr));}
    private static string Story(Fixture f)
    {
        var config=GameProjectSession.Open(f.Root,recoverInterruptedSave:false).GameConfiguration;
        return Path.GetRelativePath(f.Root,Path.Combine(config.RomFS,config.GetGARCFileName("storytext")));
    }
    /// <summary>
    /// The coordinator's review of D4-B (<c>--profile-gameplay-review-only</c>; also part of <c>--profile-native-gameplay-only</c>). R01: the
    /// registry checks of the earlier phases no longer expect an executor-less type D4-B enabled, and D4-C, <c>template.stats</c> and the local
    /// types still have none. R02: the relearner's stage is compared by SHA-256 and inventory. R03: cancellation while the engine runs.
    /// R04: the gametext the trainer class names come from is context evidence (in the class scenarios).
    /// </summary>
    internal static async Task Review(Action<bool,string> check)
    {
        using var state=new TestState();using var seam=new Seam();
        ProfileExecutorChecks.Registry(check);ProfileSecondaryChecks.Registry(check);ProfileManualChecks.Registry(check);ProfileTemplateChecks.Registry(check);
        ProfileNativeChecks.Registry(check);
        check(Profile3dsGameplay.Types.All(t=>ProfileExecutorRegistry.Default.Find(t) is ProfileGameplayExecutor&&ProfileOperationRegistry.Default.Find(t) is {Executable:true})&&
              ProfileExecutorRegistry.Default.Find("map.restore") is null&&ProfileOperationRegistry.Default.Find("map.restore") is {Executable:false},
            "R01: the seven D4-B types run; map.restore stays local without executor");
        using var probe=Project(GameVersion.USUM,Relearner);
        string story=Story(probe),code=CodeRelative(probe),ok=seam.Runner("ok",story,code);
        await Steps(check,"R02 relearner stage",c=>RelearnerStage(c,seam,story,code,ok));
        await Steps(check,"R03 relearner cancellation",c=>RelearnerCancel(c,seam,story,code,ok));
        await Steps(check,"R04 classes",ClassScenarios);
    }
    private static ProfileV2Document RelearnerProfile(string ok)
    {
        using var a=Project(GameVersion.USUM,Relearner);ApplyRelearner(Open(a),ok);
        var full=FromHistory(Open(a));return With(full,full.Operations[^1] with {After=[]});
    }
    private static int RelearnerTemps()=>Directory.GetDirectories(Path.GetTempPath(),"progressive-relearner-*").Length+Directory.GetFiles(Path.GetTempPath(),"progressive-relearner-job-*").Length;
    private static async Task RelearnerStage(Action<bool,string> check,Seam seam,string story,string code,string ok)
    {
        var d=RelearnerProfile(ok);
        using(var f=Project(GameVersion.USUM,Relearner))
        {
            var s=Open(f);var before=ProfileMoveRelearnerExecutor.Inventory(f.Root);
            var preview=await new GameUsumRelearnerService(s,ok).PrepareAsync(_=>{});
            var after=ProfileMoveRelearnerExecutor.Inventory(f.Root);
            check(preview.Files.Count==2&&before.Count==after.Count&&before.All(p=>after.GetValueOrDefault(p.Key)==p.Value),
                "R02: the legitimate engine leaves the project it is given intact (every byte, no file added or removed)");
        }
        using(ProfileGameplaySeam.Use(new(RelearnerRunner:ok)))
        {
            var (run,message)=await Try(d,Project(GameVersion.USUM,Relearner));
            check(run is null,"R02: with the legitimate engine the profile runs ["+(run??"ran")+": "+message+"]");
        }
        foreach(var (mode,why) in new[]{("samehash","changes bytes of the stage keeping size and write time"),("add","adds a file to the stage"),
            ("remove","removes a file of the stage"),("touch","writes the stage directly")})
        {
            using var scope=ProfileGameplaySeam.Use(new(RelearnerRunner:seam.Runner(mode,story,code)));
            await Refused(d,GameVersion.USUM,Relearner,check,"R02: the engine "+why+": refused, nothing persists, no history","undeclared-write");
        }
    }
    private static bool Gone(int id){try{using var p=Process.GetProcessById(id);return p.HasExited;}catch(ArgumentException){return true;}}
    private static int[] StartedIds(Seam seam)=>File.Exists(seam.Started)?File.ReadAllText(seam.Started).Split(' ',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries).Select(int.Parse).ToArray():[];
    /// <summary>Runs <paramref name="d"/> with the «hang» engine and cancels it once the engine confirms it is running.</summary>
    private static async Task<(bool Cancelled,string? Code,string Message)> CancelWhileRunning(ProfileV2Document d,Fixture g,Seam seam)
    {
        foreach(string marker in new[]{seam.Started,seam.Stop})if(File.Exists(marker))File.Delete(marker);
        using var cancel=new CancellationTokenSource();
        var plan=ProfileRunner.Plan(d,Open(g),new());
        var watcher=Task.Run(async()=>{var limit=DateTime.UtcNow.AddSeconds(90);while(!File.Exists(seam.Started)&&DateTime.UtcNow<limit)await Task.Delay(50);cancel.Cancel();});
        try{await ProfileRunner.ExecuteAsync(plan,Open(g),cancel.Token);return (false,null,"ran");}
        catch(OperationCanceledException){return (true,null,"");}
        catch(ProfileRunException e){return (false,e.Code,e.Message);}
        finally{await watcher;}
    }
    private static async Task RelearnerCancel(Action<bool,string> check,Seam seam,string story,string code,string ok)
    {
        var d=RelearnerProfile(ok);
        using var scope=ProfileGameplaySeam.Use(new(RelearnerRunner:seam.Runner("hang",story,code)));
        // Cancelled while it runs: the job ends the engine, its own process and its child; an unrelated process of the test is not touched.
        using(var g=Project(GameVersion.USUM,Relearner))
        {
            var s=Open(g);var before=Files(s);string journal=HistorySha(s);int temps=RelearnerTemps();
            if(File.Exists(seam.Stop))File.Delete(seam.Stop);
            using var foreign=seam.StartWaiter();
            var (cancelled,failed,message)=await CancelWhileRunning(d,g,seam);
            int[] ids=StartedIds(seam);
            check(ids.Length==3&&cancelled,"R03: cancelled while the engine runs, after it confirmed it started (OperationCanceledException) ["+failed+" "+message+"]");
            check(ids.Length==3&&ids.All(Gone),"R03.1: the engine, its process and the child it started are gone when the cancellation returns ["+string.Join(",",ids)+"]");
            check(!foreign.HasExited,"R03.1: a process outside the engine's job is not touched");
            check(RelearnerTemps()==temps,"R03: its temporary copy and request are removed");
            check(Same(before,Files(Open(g)))&&journal==HistorySha(Open(g)),"R03: the project and its history are as they were");
            File.WriteAllText(seam.Stop,"");foreign.WaitForExit(30000);
        }
        // Ending the job cannot be confirmed (seam: Windows refuses it): an explicit failure, the temporary files are kept, nothing is committed.
        using(var g=Project(GameVersion.USUM,Relearner))
        {
            var s=Open(g);var before=Files(s);string journal=HistorySha(s);
            var dirs=Directory.GetDirectories(Path.GetTempPath(),"progressive-relearner-*").ToHashSet(StringComparer.OrdinalIgnoreCase);
            var jobs=Directory.GetFiles(Path.GetTempPath(),"progressive-relearner-job-*").ToHashSet(StringComparer.OrdinalIgnoreCase);
            var stages=Directory.GetDirectories(Path.GetTempPath(),ProfileStage.Prefix+"*").ToHashSet(StringComparer.OrdinalIgnoreCase);
            EngineJob.RefuseTermination.Value=true;
            (bool Cancelled,string? Code,string Message) run;
            try{run=await CancelWhileRunning(d,g,seam);}finally{EngineJob.RefuseTermination.Value=false;}
            int[] ids=StartedIds(seam);
            var keptDirs=Directory.GetDirectories(Path.GetTempPath(),"progressive-relearner-*").Where(x=>!dirs.Contains(x)).ToArray();
            var keptJobs=Directory.GetFiles(Path.GetTempPath(),"progressive-relearner-job-*").Where(x=>!jobs.Contains(x)).ToArray();
            check(!run.Cancelled&&run.Code=="execution-failed"&&run.Message.Contains("no pudo confirmar",StringComparison.OrdinalIgnoreCase)&&run.Message.Contains("siguen activos",StringComparison.Ordinal),
                "R03.1: a termination that cannot be confirmed is an explicit failure, never hidden ["+run.Code+": "+run.Message+"]");
            check(ids.Length==3&&ids.All(id=>!Gone(id)),"R03.1: the engine still runs, so its temporary files ...");
            check(keptDirs.Length==1&&keptJobs.Length==1&&run.Message.Contains(keptDirs[0],StringComparison.OrdinalIgnoreCase),"R03.1: ... are kept while a process of it may use them, and the message names them");
            var keptStages=Directory.GetDirectories(Path.GetTempPath(),ProfileStage.Prefix+"*").Where(x=>!stages.Contains(x)).ToArray();
            check(keptStages.Length==1&&Directory.Exists(Path.Combine(keptStages[0],"stage"))&&run.Message.Contains(keptStages[0],StringComparison.OrdinalIgnoreCase)&&
                  !run.Message.Contains(g.Root,StringComparison.OrdinalIgnoreCase),
                "R03.2: the application's stage the engine was given is kept too and named; the project is not a temporary file ["+string.Join(",",keptStages)+"]");
            check(Same(before,Files(Open(g)))&&journal==HistorySha(Open(g)),"R03.1: nothing is committed and no history is written");
            // The test ends its own synthetic engine through its stop file, then removes what was kept.
            File.WriteAllText(seam.Stop,"");
            var limit=DateTime.UtcNow.AddSeconds(30);while(!ids.All(Gone)&&DateTime.UtcNow<limit)await Task.Delay(100);
            check(ids.All(Gone),"R03.1: the synthetic engine of the test ends through its own stop file");
            foreach(string dir in keptDirs)try{Directory.Delete(dir,true);}catch(IOException){}
            foreach(string file in keptJobs)try{File.Delete(file);}catch(IOException){}
            foreach(string dir in keptStages)try{Directory.Delete(dir,true);}catch(IOException){}
        }
        // With a token that can be cancelled but is not, the engine runs in its job and the profile completes as without one.
        using(ProfileGameplaySeam.Use(new(RelearnerRunner:ok)))
        using(var g=Project(GameVersion.USUM,Relearner))
        using(var live=new CancellationTokenSource())
        {
            string? failed=null;
            try{await ProfileRunner.ExecuteAsync(ProfileRunner.Plan(d,Open(g),new()),Open(g),live.Token);}catch(Exception e){failed=e.GetType().Name+": "+e.Message;}
            check(failed is null&&Records(Open(g)).Length>0,"R03.1: with a live token the engine runs in its job and the profile applies ["+failed+"]");
        }
        await RelearnerJobLife(check,seam,story,code,d);
        // A job whose processes had already ended: stopping it is fine and ends nothing else.
        using(var done=EngineJob.Start(Path.Combine(Environment.SystemDirectory,"cmd.exe"),["/c","exit 7"]))
        {
            await done.WaitAsync(CancellationToken.None);
            bool stopped=true;try{done.Stop(TimeSpan.FromSeconds(1));}catch(EngineTerminationException){stopped=false;}
            check(stopped&&done.ExitCode==7&&done.ActiveProcesses==0,"R03.1: a job whose process already ended is told apart from a failure (exit code kept)");
        }
        check(EngineJob.Quote("a b")=="\"a b\""&&EngineJob.Quote(@"C:\x y\")=="\"C:\\x y\\\\\""&&EngineJob.Quote("--relearner-preview")=="--relearner-preview"&&EngineJob.Quote("")=="\"\"",
            "R03.1: arguments reach the engine as ProcessStartInfo.ArgumentList passes them");
    }
    /// <summary>R03.2: the engine's job is waited for as a whole, also when cancelled meanwhile, and a failed start never runs it.</summary>
    private static async Task RelearnerJobLife(Action<bool,string> check,Seam seam,string story,string code,ProfileV2Document d)
    {
        using var scope=ProfileGameplaySeam.Use(new(RelearnerRunner:seam.Runner("orphan",story,code)));
        async Task<int[]> EngineEnded()
        {
            var limit=DateTime.UtcNow.AddSeconds(90);
            while(!File.Exists(seam.Started)&&DateTime.UtcNow<limit)await Task.Delay(50);
            int[] ids=StartedIds(seam);
            while(ids.Length==3&&!(Gone(ids[0])&&Gone(ids[1]))&&DateTime.UtcNow<limit)await Task.Delay(50);
            return ids;
        }
        void Reset(){foreach(string marker in new[]{seam.Started,seam.Stop})if(File.Exists(marker))File.Delete(marker);}
        // The engine ends normally but leaves a child running: the run waits for it, then completes with the engine's exit code.
        using(var g=Project(GameVersion.USUM,Relearner))
        using(var live=new CancellationTokenSource())
        {
            Reset();
            var run=ProfileRunner.ExecuteAsync(ProfileRunner.Plan(d,Open(g),new()),Open(g),live.Token);
            int[] ids=await EngineEnded();
            await Task.WhenAny(run,Task.Delay(1500));
            check(ids.Length==3&&Gone(ids[0])&&Gone(ids[1])&&!Gone(ids[2])&&!run.IsCompleted,
                "R03.2: the engine has ended but the process it started still runs: the run is still waiting ["+string.Join(",",ids)+"]");
            File.WriteAllText(seam.Stop,"");
            string? failed=null;try{await run;}catch(Exception e){failed=e.GetType().Name+": "+e.Message;}
            check(failed is null&&Records(Open(g)).Length>0&&ids.All(Gone),"R03.2: once that process ends the profile applies, with no process of the engine left ["+failed+"]");
        }
        // Cancelled while only that child is left: the job ends it.
        using(var g=Project(GameVersion.USUM,Relearner))
        {
            var s=Open(g);var before=Files(s);string journal=HistorySha(s);int temps=RelearnerTemps();
            Reset();
            using var cancel=new CancellationTokenSource();
            var watcher=Task.Run(async()=>{await EngineEnded();cancel.Cancel();});
            bool cancelled=false;string other="";
            try{await ProfileRunner.ExecuteAsync(ProfileRunner.Plan(d,Open(g),new()),Open(g),cancel.Token);}
            catch(OperationCanceledException){cancelled=true;}
            catch(Exception e){other=e.GetType().Name+": "+e.Message;}
            await watcher;
            int[] ids=StartedIds(seam);
            check(cancelled&&ids.Length==3&&ids.All(Gone),"R03.2: cancelled while waiting for the process the engine left, it is ended (OperationCanceledException) ["+other+"]");
            check(RelearnerTemps()==temps&&Same(before,Files(Open(g)))&&journal==HistorySha(Open(g)),"R03.2: its temporary files are removed; no change, no history");
            File.WriteAllText(seam.Stop,"");
        }
        // A start whose assignment to the job or resumption fails: the engine never runs, nothing is written, nothing is left.
        foreach(string step in new[]{"assign","resume"})
        {
            using var g=Project(GameVersion.USUM,Relearner);
            var s=Open(g);var before=Files(s);string journal=HistorySha(s);int temps=RelearnerTemps();
            Reset();
            using var live=new CancellationTokenSource();
            string? failed=null;string message="";
            EngineJob.FailStart.Value=step;
            try{await ProfileRunner.ExecuteAsync(ProfileRunner.Plan(d,Open(g),new()),Open(g),live.Token);}
            catch(ProfileRunException e){failed=e.Code;message=e.Message;}
            finally{EngineJob.FailStart.Value=null;}
            await Task.Delay(1500);
            check(failed=="executor-incompatible"&&message.Contains(step=="assign"?"aislar":"reanudar",StringComparison.OrdinalIgnoreCase)&&!File.Exists(seam.Started),
                "R03.2: a failed "+step+" stops the start explicitly and the engine never runs ["+failed+": "+message+"]");
            check(RelearnerTemps()==temps&&Same(before,Files(Open(g)))&&journal==HistorySha(Open(g)),"R03.2: after a failed "+step+": no temporary file, change or history left");
        }
    }
    private static string CodeRelative(Fixture f)=>Path.GetRelativePath(f.Root,Path.Combine(f.Game.ExeFS,"code.bin"));

    internal static async Task Run(Action<bool,string> check)
    {
        using var state=new TestState();using var seam=new Seam();
        Registry(check);
        using var probe=Project(GameVersion.USUM,Relearner);
        string story=Story(probe),code=CodeRelative(probe),ok=seam.Runner("ok",story,code);
        foreach(var version in new[]{GameVersion.XY,GameVersion.ORAS})
        {
            string manifest=seam.ManifestFor(version);
            await Steps(check,version+" catch zones",c=>Module(version,new("patch.catch-zones","catch zones",[version],CatchZones,s=>ApplyCatchZones(s,manifest)),c,new(CatchZoneManifest:manifest)));
        }
        await Steps(check,"USUM mega",c=>Module(GameVersion.USUM,new("patch.mega-unlock","Mega from the start",[GameVersion.USUM],Battle,ApplyMega),c,new()));
        await Steps(check,"XY classes",c=>Module(GameVersion.XY,new("patch.trainer-classes","trainer classes",[GameVersion.XY],Classes,ApplyClasses),c,new()));
        await Steps(check,"USUM multitype",c=>Module(GameVersion.USUM,new("patch.multitype","Multitype",[GameVersion.USUM],Multitype,s=>ApplyMultitype(s,true),Toggle:true),c,new(Multitype:MultitypeSynthetic.Profiles)));
        await Steps(check,"USUM relearner",c=>Module(GameVersion.USUM,new("patch.move-relearner","relearner (synthetic engine)",[GameVersion.USUM],Relearner,s=>ApplyRelearner(s,ok)),c,new(RelearnerRunner:ok)));
        await Steps(check,"Catch Zones manifest",c=>ManifestIdentity(c,seam));
        await Steps(check,"Catch Zones states",c=>CatchZoneStates(c,seam));
        await Steps(check,"Mega history",MegaHistory);
        await Steps(check,"Classes",ClassScenarios);
        await Steps(check,"Multitype both",c=>MultitypeBoth(c));
        await Steps(check,"Relearner engine",c=>RelearnerEngine(c,seam,story,code,ok));
        await Steps(check,"R02 relearner stage",c=>RelearnerStage(c,seam,story,code,ok));
        await Steps(check,"R03 relearner cancellation",c=>RelearnerCancel(c,seam,story,code,ok));
        await Steps(check,"Rare Candy",RareCandy);
        await Steps(check,"Disguise",Disguise);
        await Steps(check,"Shared files",SharedFiles);
        await Steps(check,"Mixed",c=>Mixed(c,seam));
    }
    /// <summary>A family the type does not have: refused by the registry (target) or by the executor.</summary>
    private static bool Family(string? code)=>code is "target-incompatible" or "executor-incompatible";
    private static async Task Steps(Action<bool,string> check,string label,Func<Action<bool,string>,Task> run)
    {
        try{await run(check);}catch(Exception e){check(false,label+": "+e.GetType().Name+" "+e.Message+" @ "+string.Join(" < ",(e.StackTrace??"").Split('\n').Take(3).Select(l=>l.Trim())));}
    }

    internal static void Registry(Action<bool,string> check)
    {
        check(Profile3dsGameplay.Types.All(t=>ProfileExecutorRegistry.Default.Find(t) is Profile3dsExecutor&&ProfileOperationRegistry.Default.Find(t) is {Executable:true,Kind:OperationTypeRegistry.NativePatch})&&
              Profile3dsGameplay.All().SelectMany(e=>e.Types).Order(StringComparer.Ordinal).SequenceEqual(Profile3dsGameplay.Types.Order(StringComparer.Ordinal)),"Registry_EveryD4BTypeHasOneExecutor");
        int executable=ProfileOperationRegistry.Default.All.Count(c=>c.Executable&&c.Platforms.Contains("3ds"));
        check(executable==55+2+Profile3dsAddons.Types.Length+Profile3dsAnalysis.Types.Length&&Profile3dsExecutors.Every.Distinct().Count()==Profile3dsExecutors.Every.Length,"Registry_ExecutableTypesPlusD4C ["+executable+"]");
        string[] later=["template.stats","patch.cro-recipes"];
        check(later.All(t=>ProfileExecutorRegistry.Default.Find(t) is null&&ProfileOperationRegistry.Default.Find(t) is {Executable:false}),"Registry_StatsAndCroRecipesStayWithoutExecutor");
        var families=new Dictionary<string,string[]>{["patch.catch-zones"]=["XY","ORAS"],["patch.move-relearner"]=["SM","USUM"],["patch.mega-unlock"]=["USUM"],["patch.trainer-classes"]=["XY"],
            ["patch.rare-candy"]=["XY","ORAS","SM","USUM"],["patch.code-tweaks"]=["XY","ORAS","SM","USUM"],["patch.disguise"]=["USUM"],["patch.multitype"]=["USUM"]};
        check(families.All(p=>ProfileOperationRegistry.Default.Find(p.Key)!.Families.SetEquals(p.Value)),"Registry_FamiliesFollowTheInstallers");
        check(Profile3dsGameplay.Types.All(t=>ProfileOperationRegistry.Default.Find(t) is {CroModes.Count:0,RngModes:var r}&&r.SetEquals([ProfileOperationRegistry.RngNone])),
            "Registry_GameplayPatchesDrawNothingAndCarryNoCroMode");
        check(ProfileOperationRegistry.Default.Find("map.catch-zone") is {Executable:true}&&ProfileExecutorRegistry.Default.Find("map.catch-zone")!=ProfileExecutorRegistry.Default.Find("patch.catch-zones"),
            "Registry_CatchZonesIsNotTheMapCatchZone");
        check(ProfileGameplaySeam.Current is null,"Registry_NoSeamOutsideItsScope");
    }

    private static ProfileV2Document Edit(ProfileV2Document d,Func<ProfileV2Operation,ProfileV2Operation> edit)=>With(d,d.Operations.Select(edit).ToArray());
    /// <summary>The same operation as a profile made before <see cref="ProfilePortable"/> declares it: tied to the bytes its history recorded.</summary>
    private static ProfileV2Document Bound(ProfileV2Document d,HistoryOperationRecord recorded)=>Edit(d,o=>!ProfilePortable.Declared(o)?o:
        o with {Requires=o.Requires.Where(r=>r!=ProfilePortable.Capability).ToArray(),Preconditions=recorded.Preconditions.Where(p=>p.Kind is "record" or "file").ToArray()});
    private static JsonObject Mutate(JsonObject config,Action<JsonObject> edit){var copy=(JsonObject)config.DeepClone();edit(copy);return copy;}
    private static string Deps(HistoryOperationRecord r)=>" ["+string.Join(", ",r.Dependencies.Select(x=>x.Kind+" "+x.Ref))+"]";
    private static bool Names(HistoryReference x,Fixture f,string path)=>string.Equals(ProjectFileNames.Identity(x.Ref),ProjectFileNames.Identity(Path.GetRelativePath(f.Root,path)),StringComparison.OrdinalIgnoreCase)&&
        string.Equals(x.Sha256,Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))),StringComparison.OrdinalIgnoreCase);

    /// <summary>The A→B→C chain of D4-A with the checks of a native patch, under the seam's catalogs for this case.</summary>
    private static async Task Module(GameVersion version,Case item,Action<bool,string> check,ProfileGameplaySeam.Catalogs catalogs)
    {
        using var scope=ProfileGameplaySeam.Use(catalogs);
        string label=version+" "+item.Label+": ";
        using var a=Project(version,item.Setup);using var b=Project(version,item.Setup);using var c=Project(version,item.Setup);
        int earlier=Records(Open(a)).Length;var original=Files(Open(a));
        item.Apply(Open(a));
        var edited=Files(Open(a));var records=Records(Open(a));
        check(!Same(original,edited)&&records.Length==earlier+1&&records[^1].Type==item.Type&&records[^1].Rng is null,label+"the installer records the patch ["+records.LastOrDefault()?.Type+"]");
        var reference=records[^1];
        var full=FromHistory(Open(a));var op=full.Operations[^1];
        var d=With(full,op with {After=[]});
        bool portable=version==GameVersion.XY&&item.Type=="patch.catch-zones";
        check(ProfilePortable.Declared(op)==portable&&(portable?op.Preconditions.Length==0:op.Preconditions.Any(p=>p.Kind is "record" or "file")),
            label+(portable?"it is portable: the installer checks the files, no byte is a condition":"the bytes it changes travel as conditions"));
        check(d.Embedded.Count==0&&!op.Config.ToJsonString().Contains("catch_zone_patches",StringComparison.OrdinalIgnoreCase)&&op.Config.ToJsonString().Length<600,label+"the profile carries the instruction, never a payload, table or path");
        var target=Open(b);var outer=SeedIntegrationChecks.Perturb();
        var plan=ProfileRunner.Plan(d,target,new());
        check(plan.Executable&&Same(original,Files(target)),label+"the profile of that history plans without writing"+Why(plan));
        if(!plan.Executable)return;
        var report=await ProfileRunner.ExecuteAsync(plan,target);
        check(Same(edited,Files(Open(b))),label+"the profile writes the same bytes as the installer"+Differs(edited,Files(Open(b))));
        check(SeedIntegrationChecks.Untouched(outer),label+"the outer generator and static states come back untouched");
        var record=Records(Open(b))[^1];
        check(record.Type==item.Type&&ProfileEquivalence.Difference(item.Type,reference.Config,record.Config,new Dictionary<string,byte[]>(),new Dictionary<string,byte[]>()) is null&&record.Rng is null&&
              record.Preconditions.Length==reference.Preconditions.Length,label+"Historial V3 records the same instruction, parameters and conditions, without a seed");
        check(ProfileOperationRegistry.Rank(report.Potential)<=ProfileOperationRegistry.Rank(op.Reproduction.Potential)&&!report.Verified&&record.Reproduction.Verified is null&&
              record.Reproduction.Potential==reference.Reproduction.Potential&&record.Coverage==reference.Coverage,label+"coverage and potential are kept, never raised, never verified");
        var rebuilt=FromHistory(Open(b));var again=rebuilt.Operations[^1];
        check(again.Id==op.Id&&again.Rng.Mode==ProfileOperationRegistry.RngNone&&again.Preconditions.Length==op.Preconditions.Length&&again.Type==op.Type,
              label+"the rebuilt profile keeps identity, no seed and its conditions");
        var (code,message)=await Try(With(rebuilt,again with {After=[]}),c);
        check(code is null&&Same(edited,Files(Open(c))),label+"the rebuilt profile gives the same bytes again ["+(code??"ran")+": "+message+"]");

        // Strict configuration: nothing unknown is ignored, nothing missing is filled in, no other instruction is accepted.
        await Refused(Configure(d,o=>o["Surprise"]=1),version,item.Setup,check,label+"an unknown option blocks","config-invalid");
        await Refused(Configure(d,o=>o.Remove("Parameters")),version,item.Setup,check,label+"missing parameters block","config-invalid");
        await Refused(Configure(d,o=>o["Instruction"]="usum.rks-unlock"),version,item.Setup,check,label+"another instruction blocks (the Alpha System is not this type)","config-invalid");
        await Refused(Configure(d,o=>o["Requires"]!["Capability"]="patch.o-power"),version,item.Setup,check,label+"another capability blocks","config-invalid");
        await Refused(Configure(d,o=>o["State"]="removed2"),version,item.Setup,check,label+"another state blocks","config-invalid");
        string other=version switch{GameVersion.XY=>"ORAS",GameVersion.ORAS=>"XY",_=>"SM"};
        await Refused(Configure(d,o=>o["Requires"]!["Game"]=other),version,item.Setup,check,label+"a patch recorded in another game blocks","executor-incompatible");
        await Refused(Configure(d,o=>o["Parameters"]!["Extra"]="1"),version,item.Setup,check,label+"an unknown parameter blocks","config-invalid");
        if(item.Toggle)await Refused(Configure(d,o=>o["Parameters"]!["Enable"]="0"),version,item.Setup,check,label+"«Enable» that contradicts the state blocks","config-invalid");
        if(portable)
        {
            // Reapplied: the installer finds its patch. Without the declaration, and in the other family, the conditions are required as always.
            var now=Files(Open(a));(code,message)=await Try(d,a);
            check(code is null&&Same(now,Files(Open(a))),label+"reapplying the portable operation writes nothing ["+(code??"ran")+": "+message+"]");
            await Refused(Edit(d,o=>o with {Preconditions=reference.Preconditions}),version,item.Setup,check,label+"a portable operation declares no condition","requirement-unmet");
            d=Bound(d,reference);
            using var old=Project(version,item.Setup);(code,message)=await Try(d,old);
            check(code is null&&Same(edited,Files(Open(old))),label+"a profile made before, with its conditions, gives the same bytes ["+(code??"ran")+": "+message+"]");
        }
        // Conditions: never dropped to make it portable, never ignored when wrong.
        await Refused(Edit(d,o=>o with {Preconditions=o.Preconditions.Where(p=>p.Kind=="operation").ToArray()}),version,item.Setup,check,label+"without its byte conditions it is refused","precondition-missing");
        await Refused(Edit(d,o=>o with {Preconditions=o.Preconditions.Select(p=>p.Kind is "record" or "file"?p with {Sha256=new string('A',64)}:p).ToArray()}),version,item.Setup,check,
            label+"an altered condition blocks before writing","precondition-failed");
        // Reapplied on the installed project: the bytes it declared are no longer there.
        var installed=Files(Open(a));string journal=HistorySha(Open(a));
        (code,message)=await Try(d,a);
        check(code=="precondition-failed"&&Same(installed,Files(Open(a)))&&journal==HistorySha(Open(a)),label+"reapplying it over the installed state blocks without changes ["+(code??"ran")+"]");
    }

    // ---- Catch Zones -------------------------------------------------------------------------------------------------------------

    /// <summary>The manifest that runs is the one whose SHA-256 the profile recorded: absent, different or the application's own are refused.</summary>
    private static async Task ManifestIdentity(Action<bool,string> check,Seam seam)
    {
        foreach(var version in new[]{GameVersion.XY,GameVersion.ORAS})
        {
            string family=version==GameVersion.ORAS?"ORAS":"XY",manifest=seam.ManifestFor(version),label=version+" Catch Zones manifest: ";
            ProfileV2Document d;
            using(var a=Project(version,CatchZones))
            {
                ApplyCatchZones(Open(a),manifest);var full=FromHistory(Open(a));var op=full.Operations[^1];d=With(full,op with {After=[]});
                check(op.Config["Parameters"]!["ManifestSHA256"]!.GetValue<string>()==CatchZonePatchEngine.Hash(File.ReadAllBytes(manifest))&&op.Config["Parameters"]!.AsObject().Count==1,
                    label+"the profile records the manifest's SHA-256, not its content or path");
            }
            async Task Blocked(ProfileGameplaySeam.Catalogs catalogs,ProfileV2Document doc,string why,params string[] codes)
            {
                using var scope=ProfileGameplaySeam.Use(catalogs);
                await Refused(doc,version,CatchZones,check,label+why,codes);
            }
            await Blocked(new(CatchZoneManifest:Path.Combine(seam.Folder,"missing-"+family+".json")),d,"a missing manifest blocks, no other is looked for","executor-incompatible");
            await Blocked(new(CatchZoneManifest:seam.File("other-"+family+".json",Manifest(family,2))),d,"a manifest with another SHA-256 blocks","executor-incompatible");
            await Blocked(new(CatchZoneManifest:manifest),Configure(d,o=>o["Parameters"]!["ManifestSHA256"]=new string('C',64)),"a recorded SHA-256 the manifest does not have blocks","executor-incompatible");
            await Blocked(new(CatchZoneManifest:manifest),Configure(d,o=>o["Parameters"]!["ManifestSHA256"]=CatchZonePatchEngine.Hash(File.ReadAllBytes(manifest)).ToLowerInvariant()),
                "the SHA-256 is written in one way only","config-invalid");
            await Blocked(new(CatchZoneManifest:manifest),Configure(d,o=>o["Parameters"]!["Manifest"]=manifest),"a manifest path given by the profile is refused","config-invalid");
            // Outside the seam the executor reads the application's own manifest, which is not the synthetic one the profile recorded.
            using(var g=Project(version,CatchZones))
            {
                var before=Files(Open(g));var (code,message)=await Try(d,g);
                check(code=="executor-incompatible"&&Same(before,Files(Open(g)))&&message.Contains("manifiesto",StringComparison.Ordinal),label+"without the seam only the application's manifest is used ["+code+": "+message+"]");
            }
            // The other family's manifest is never taken.
            await Blocked(new(CatchZoneManifest:seam.File("swapped-"+family+".json",Manifest(family=="XY"?"ORAS":"XY"))),d,"the other family's manifest blocks","executor-incompatible");
        }
    }

    /// <summary>Installed, partly installed and incompatible GARC members; the reads of a run without changes, without the manifest.</summary>
    private static async Task CatchZoneStates(Action<bool,string> check,Seam seam)
    {
        var version=GameVersion.XY;string manifest=seam.ManifestFor(version);
        using var scope=ProfileGameplaySeam.Use(new(CatchZoneManifest:manifest));
        using var a=Project(version,CatchZones);
        ApplyCatchZones(Open(a),manifest);var full=FromHistory(Open(a));var op=full.Operations[^1];var d=Bound(With(full,op with {After=[]}),Records(Open(a))[^1]);
        var installed=Files(Open(a));
        // Already installed, without the conditions of a state that is gone: it confirms the state and writes nothing.
        var bare=Edit(d,o=>o with {Preconditions=[]});int count=Records(Open(a)).Length;
        var plan=ProfileRunner.Plan(bare,Open(a),new());var report=plan.Executable?await ProfileRunner.ExecuteAsync(plan,Open(a)):null;
        var r=Records(Open(a))[^1];
        string enc=Path.Combine(a.Game.RomFS,a.Game.GetGARCFileName("encdata")),map=Path.Combine(a.Game.RomFS,a.Game.GetGARCFileName("mapGR")),raw=Path.Combine(a.Game.RomFS,"extra.bin");
        check(report is not null&&Same(installed,Files(Open(a)))&&Records(Open(a)).Length==count+1&&report.Units[0].Files.Length==0&&report.Units[0].Warnings.Any(w=>w.Contains("Catch Zones",StringComparison.Ordinal)),
            "Catch Zones installed: it confirms the patch and writes nothing"+Why(plan));
        check(new[]{enc,map,raw}.All(p=>r.Dependencies.Any(x=>Names(x,a,p)))&&r.Dependencies.All(x=>!x.Ref.EndsWith(".json",StringComparison.OrdinalIgnoreCase))&&r.Preconditions.Length==0,
            "Catch Zones installed: the record keeps every container and raw file it read, never the manifest, and no condition"+Deps(r));
        check(r.Config["Parameters"]!["ManifestSHA256"]!.GetValue<string>()==op.Config["Parameters"]!["ManifestSHA256"]!.GetValue<string>(),"Catch Zones installed: the effective configuration keeps ManifestSHA256");
        // Partly installed: the map member already has the target bytes. With the conditions of the files it still changes, it completes the patch.
        using(var p=Project(version,f=>{CatchZones(f);f.WriteGarc(Path.Combine(f.Game.RomFS,f.Game.GetGARCFileName("mapGR")),[Target,[6,5,4]],f.Game.GetGARCReference("mapGR"));}))
        {
            var (code,message)=await Try(d,p);
            check(code=="precondition-failed","Catch Zones partial: the recorded conditions of the clean map block ["+(code??"ran")+"]");
            string mapRelative=ProjectFileNames.Identity(Path.GetRelativePath(p.Root,Path.Combine(p.Game.RomFS,p.Game.GetGARCFileName("mapGR"))));
            var rest=Edit(d,o=>o with {Preconditions=o.Preconditions.Where(x=>!string.Equals(ProjectFileNames.Identity(x.Ref.Split('@','#')[0]),mapRelative,StringComparison.OrdinalIgnoreCase)).ToArray()});
            (code,message)=await Try(rest,p);
            check(code is null&&Same(installed,Files(Open(p))),"Catch Zones partial: with the conditions of what it still changes, it completes the patch ["+(code??"ran")+": "+message+"]");
        }
        // A member that is neither the source nor the target: the installer refuses it, nothing is written.
        using(var g=Project(version,f=>{CatchZones(f);f.WriteGarc(Path.Combine(f.Game.RomFS,f.Game.GetGARCFileName("mapGR")),[[9],[6,5,4]],f.Game.GetGARCReference("mapGR"));}))
        {
            var before=Files(Open(g));var bareRun=await Try(bare,g);
            check(bareRun.Code=="executor-incompatible"&&Same(before,Files(Open(g))),"Catch Zones incompatible member: refused before writing ["+bareRun.Code+": "+bareRun.Message+"]");
        }
        // A member missing from its GARC.
        using(var g=Project(version,f=>{CatchZones(f);f.WriteGarc(Path.Combine(f.Game.RomFS,f.Game.GetGARCFileName("encdata")),[[1]],f.Game.GetGARCReference("encdata"));}))
        {
            var before=Files(Open(g));var run=await Try(bare,g);
            check(run.Code=="executor-incompatible"&&Same(before,Files(Open(g))),"Catch Zones missing GARC member: refused before writing ["+run.Code+"]");
        }
    }

    // ---- Mega -----------------------------------------------------------------------------------------------------------------------

    /// <summary>The historical behaviour: Battle.cro and its own hashes, never static.crr; another instruction is refused; no repair is added.</summary>
    private static async Task MegaHistory(Action<bool,string> check)
    {
        using var a=Project(GameVersion.USUM,Battle);using var b=Project(GameVersion.USUM,Battle);
        string crr=Path.Combine(b.Game.RomFS,".crr","static.crr");byte[] crrBefore=File.ReadAllBytes(crr);
        ApplyMega(Open(a));var full=FromHistory(Open(a));var op=full.Operations[^1];var d=With(full,op with {After=[]});
        check(op.Config["Parameters"]!["PatchOffset"]!.GetValue<string>()=="0x9CE24"&&op.Config[CroPreventiveIntegrity.Key] is null,"Mega: the recorded offset is the service's, with no integrity mode");
        var (code,message)=await Try(d,b);
        check(code is null&&File.ReadAllBytes(crr).SequenceEqual(crrBefore)&&Same(Files(Open(a)),Files(Open(b))),"Mega: as the installer always did, static.crr is left as it was ["+(code??"ran")+": "+message+"]");
        check(Records(Open(b))[^1].Config[CroPreventiveIntegrity.Key] is null,"Mega: the record carries no preventive mode");
        await Refused(Configure(d,o=>o["Parameters"]!["PatchOffset"]="0x9CE28"),GameVersion.USUM,Battle,check,"Mega: the profile cannot move the patch","config-invalid");
        await Refused(Configure(d,o=>o["Parameters"]!["Engine"]="otro"),GameVersion.USUM,Battle,check,"Mega: another engine blocks","config-invalid");
        await Refused(Configure(d,o=>o["Instruction"]=Gen7Adjustments.NoMegasActionId),GameVersion.USUM,Battle,check,"Mega: «quitar Megas» is records.without-megas, not this type","config-invalid");
        // An unknown instruction where the patch goes: refused before anything is written.
        await Refused(d,GameVersion.USUM,f=>{Battle(f);string p=Path.Combine(f.Game.RomFS,"Battle.cro");byte[] x=File.ReadAllBytes(p);x[0x9CE24]=0x77;File.WriteAllBytes(p,x);},check,
            "Mega: an unknown instruction at the patch site blocks","executor-incompatible","precondition-failed");
        await Refused(d,GameVersion.USUM,f=>{Battle(f);string p=Path.Combine(f.Game.RomFS,"Battle.cro");byte[] x=File.ReadAllBytes(p);x[0x80]=0;File.WriteAllBytes(p,x);},check,
            "Mega: a Battle.cro without the expected header blocks","executor-incompatible","precondition-failed");
        // Installed: confirmed without writing, Battle.cro as its read.
        var bare=Edit(d,o=>o with {Preconditions=[]});var installed=Files(Open(a));int count=Records(Open(a)).Length;
        var plan=ProfileRunner.Plan(bare,Open(a),new());var report=plan.Executable?await ProfileRunner.ExecuteAsync(plan,Open(a)):null;
        var r=Records(Open(a))[^1];
        check(report is not null&&Same(installed,Files(Open(a)))&&Records(Open(a)).Length==count+1&&report.Units[0].Files.Length==0&&r.Dependencies.Any(x=>Names(x,a,Path.Combine(a.Game.RomFS,"Battle.cro")))&&r.Preconditions.Length==0,
            "Mega installed: confirmed without writing, Battle.cro is its read"+Why(plan)+(report is null?"":Deps(r)));
        using(var sm=Project(GameVersion.SM,Battle))
        {
            var run=await Try(d,sm);check(Family(run.Code),"Mega: Sun/Moon is refused ["+run.Code+"]");
        }
    }

    // ---- trainer classes ------------------------------------------------------------------------------------------------------------

    private static async Task ClassScenarios(Action<bool,string> check)
    {
        using var a=Project(GameVersion.XY,Classes);using var b=Project(GameVersion.XY,Classes);
        var reference=a.Game.GetGARCReference("trdata");string Trdata(Fixture f)=>Path.Combine(f.Game.RomFS,reference.Reference);
        var before=new GARC.MemGARC(File.ReadAllBytes(Trdata(a))).Files;
        ApplyClasses(Open(a));var full=FromHistory(Open(a));var op=full.Operations[^1];var d=With(full,op with {After=[]});
        var after=new GARC.MemGARC(File.ReadAllBytes(Trdata(a))).Files;
        int changed=before.Zip(after).Count(p=>!p.First.AsSpan().SequenceEqual(p.Second));
        check(op.Config["Parameters"]!["Count"]!.GetValue<string>()==changed.ToString()&&changed>=156&&!op.Config.ToJsonString().Contains(Convert.ToHexString(GameXYTrainerClassService.OriginalClasses()[1..33]),StringComparison.OrdinalIgnoreCase)&&op.Config.ToJsonString().Length<300,
            "Classes: Count is the number of restored classes ("+changed+"), and the class table never enters the profile");
        check(before.Zip(after).All(p=>p.First.Length==p.Second.Length&&p.First.Where((x,i)=>i!=1&&x!=p.Second[i]).Count()==0),"Classes: only the class byte of each record changes");
        var (code,message)=await Try(d,b);
        check(code is null&&Same(Files(Open(a)),Files(Open(b))),"Classes: the profile restores the same classes ["+(code??"ran")+": "+message+"]");
        var r=Records(Open(b))[^1];
        // R04: the names come from the session's text cache, filled from the stage's gametext GARC when the unit opened it: a real read of
        // a project file, kept as context evidence. Never a precondition, and no text in the profile.
        string text=ProjectFileNames.Identity(Path.GetRelativePath(b.Root,ProfileTrainerClassesExecutor.GameText(Open(b))));
        bool Text(string reference)=>string.Equals(ProjectFileNames.Identity(reference.Split('@','#')[0]),text,StringComparison.OrdinalIgnoreCase);
        var rebuilt=FromHistory(Open(b)).Operations[^1];
        check(r.Dependencies.Any(x=>x.Ref.EndsWith("HeaderNCCH0.bin",StringComparison.OrdinalIgnoreCase))&&r.Dependencies.Count(x=>Text(x.Ref))==1&&
              !rebuilt.Preconditions.Any(x=>Text(x.Ref))&&!rebuilt.Config.ToJsonString().Contains("gametext",StringComparison.OrdinalIgnoreCase),
            "Classes: the NCCH header and the gametext the names come from are reads; the text is never a condition nor in the profile ["+text+"]"+Deps(r));
        await Refused(Configure(d,o=>o["Parameters"]!["Count"]="0"),GameVersion.XY,Classes,check,"Classes: Count zero is not a restoration","config-invalid");
        await Refused(Configure(d,o=>o["Parameters"]!["Count"]="12"),GameVersion.XY,Classes,check,"Classes: another Count is not a choice: refused","config-mismatch");
        // Nothing left to restore: the recorded Count described changes that no longer happen, and is not invented.
        var restored=Files(Open(b));var (again,why)=await Try(Edit(d,o=>o with {Preconditions=[]}),b);
        check(again=="config-mismatch"&&Same(restored,Files(Open(b))),"Classes: over restored classes the historical Count is refused, never invented ["+again+": "+why+"]");
        using(var y=Project(GameVersion.XY,f=>{Classes(f);Header(f,0x0004000000055E00);}))
        {
            var run=await Try(d,y);check(run.Code is null||run.Code=="input-mismatch","Classes: Pokémon Y uses the same table ["+(run.Code??"ran")+": "+run.Message+"]");
        }
        await Refused(d,GameVersion.XY,f=>{Classes(f);Header(f,0x0004000000055F00);},check,"Classes: an unknown title blocks","executor-incompatible");
        await Refused(d,GameVersion.XY,f=>{Classes(f);var rf=f.Game.GetGARCReference("trdata");string p=Path.Combine(f.Game.RomFS,rf.Reference);
            f.WriteGarc(p,new GARC.MemGARC(File.ReadAllBytes(p)).Files.Take(700).ToArray(),rf);},check,"Classes: a trdata without 785 records blocks","executor-incompatible","precondition-failed");
        using(var oras=Project(GameVersion.ORAS,Classes)){var run=await Try(d,oras);check(Family(run.Code),"Classes: ORAS is refused ["+run.Code+"]");}
        await Sequence(check);
    }

    /// <summary>Trainers randomized, then their classes restored: one profile, in that order, with the teams the randomization drew.</summary>
    private static async Task Sequence(Action<bool,string> check)
    {
        if(!OperatingSystem.IsWindows())return;
        // The fixture with learnsets and teams the trainer executor checks use (ProfileExecutorChecks), with the 785 X records.
        static Fixture TrainerProject(){var f=TrainerMovePowerScenario.Create(GameVersion.XY);GlobalApplicationChecks.PrepareOpenable(f);Classes(f);ProfileNativeChecks.Shiny(f);return f;}
        using var a=TrainerProject();using var b=TrainerProject();using var c=TrainerProject();
        var t=new GameTrainerService(Open(a));var o=EditorValues.Flatten(t.RandomOptions);o["CHK_StoryMEvos"]=0;
        t.Apply(t.Preview(o,[1,2],SeedIntegrationChecks.Op(new Guid(91,0x0C3C,0x4C03,[0x80,0x33,0,0,0,0,0,7]))));
        string teams=Path.Combine(a.Game.RomFS,a.Game.GetGARCReference("trpoke").Reference);byte[] randomized=File.ReadAllBytes(teams);
        ApplyClasses(Open(a));
        var full=FromHistory(Open(a));var ops=full.Operations[^2..];
        check(ops.Select(x=>x.Type).SequenceEqual(["trainers.randomize","patch.trainer-classes"]),"Classes sequence: randomization, then restoration ["+string.Join(",",ops.Select(x=>x.Type))+"]");
        var d=With(full,ops[0] with {After=[]},ops[1] with {After=ops[1].After.Where(x=>x==ops[0].Id).ToArray()});
        var (code,message)=await Try(d,b);
        check(code is null&&Same(Files(Open(a)),Files(Open(b)))&&File.ReadAllBytes(teams.Replace(a.Root,b.Root)).SequenceEqual(randomized),
            "Classes sequence: the profile randomizes and restores as the editors did, the teams kept ["+(code??"ran")+": "+message+"]");
        if(code is not null)return;
        var rebuilt=FromHistory(Open(b));var restore=rebuilt.Operations.Single(x=>x.Type=="patch.trainer-classes"&&x.Id==ops[1].Id);
        check(restore.After.Contains(ops[0].Id),"Classes sequence: the rebuilt profile keeps the restoration after the randomization");
        (code,message)=await Try(With(rebuilt,rebuilt.Operations.Select((x,i)=>i==0?x with {After=[]}:x).ToArray()),c);
        check(code is null&&Same(Files(Open(b)),Files(Open(c))),"Classes sequence: the rebuilt profile gives the same bytes ["+(code??"ran")+": "+message+"]");
    }

    // ---- Multitype ----------------------------------------------------------------------------------------------------------------

    private static async Task MultitypeBoth(Action<bool,string> check)
    {
        using var scope=ProfileGameplaySeam.Use(new(Multitype:MultitypeSynthetic.Profiles));
        using var a=Project(GameVersion.USUM,Multitype);using var b=Project(GameVersion.USUM,Multitype);
        var original=Files(Open(a));
        ApplyMultitype(Open(a),true);ApplyMultitype(Open(a),false);
        var full=FromHistory(Open(a));var ops=full.Operations[^2..];
        check(ops.Select(o=>o.Config["State"]!.GetValue<string>()).SequenceEqual(["enabled","disabled"])&&Same(original,Files(Open(a))),"Multitype: install and removal are two states of one instruction");
        var (code,message)=await Try(With(full,ops.Select(o=>o with {After=[]}).ToArray()),b);
        check(code is null&&Same(original,Files(Open(b)))&&Records(Open(b)).TakeLast(2).Select(r=>r.Config["State"]!.GetValue<string>()).SequenceEqual(["enabled","disabled"]),
            "Multitype: installed and removed by the profile, back to the original bytes ["+(code??"ran")+": "+message+"]");
        // Removal over a project that never had it: confirmed without writing; code.bin and the NCCH header are its reads.
        var remove=With(full,ops[1] with {After=[],Preconditions=[]});int count=Records(Open(b)).Length;
        var plan=ProfileRunner.Plan(remove,Open(b),new());var report=plan.Executable?await ProfileRunner.ExecuteAsync(plan,Open(b)):null;
        var r=Records(Open(b))[^1];
        check(report is not null&&Same(original,Files(Open(b)))&&Records(Open(b)).Length==count+1&&report.Units[0].Files.Length==0&&
              r.Dependencies.Any(x=>Names(x,b,Path.Combine(b.Game.ExeFS,"code.bin")))&&r.Dependencies.Any(x=>Names(x,b,Path.Combine(b.Root,"HeaderNCCH0.bin"))),
            "Multitype: already original, the removal writes nothing and keeps code.bin and NCCH as reads"+Why(plan)+(report is null?"":Deps(r)));
        var install=With(full,ops[0] with {After=[]});
        // Signatures: a foreign patch on a site is a conflict; another title is not accredited.
        var mt=MultitypeSynthetic.Profiles.First(p=>p.TitleId==UltraMoon);
        await Refused(install,GameVersion.USUM,f=>{Multitype(f);string p=Path.Combine(f.Game.ExeFS,"code.bin");byte[] x=File.ReadAllBytes(p);
            x[mt.Type2Site]=0;x[mt.Type2Site+1]=0;x[mt.Type2Site+2]=0x50;x[mt.Type2Site+3]=0xE1;File.WriteAllBytes(p,x);},check,"Multitype: a foreign patch on its site blocks","executor-incompatible","precondition-failed");
        await Refused(install,GameVersion.USUM,f=>{Multitype(f);Header(f,0x00040000001B5000);},check,
            "Multitype: recorded in Ultra Moon, Ultra Sun patches other offsets that the profile does not declare: refused","executor-incompatible","precondition-missing");
        // The accredited catalog only: outside the seam the synthetic code is not accredited, whatever the profile says.
        scope.Dispose();
        using(var g=Project(GameVersion.USUM,Multitype))
        {
            var before=Files(Open(g));var run=await Try(install,g);
            check(run.Code=="executor-incompatible"&&Same(before,Files(Open(g))),"Multitype: the profile cannot choose a catalog; without the seam only the accredited one is used ["+run.Code+"]");
        }
        using var inner=ProfileGameplaySeam.Use(new(Multitype:MultitypeSynthetic.Profiles));
        using(var sm=Project(GameVersion.SM,Multitype)){var run=await Try(install,sm);check(Family(run.Code),"Multitype: Sun/Moon is refused ["+run.Code+"]");}
    }

    // ---- relearner ----------------------------------------------------------------------------------------------------------------

    /// <summary>The engine runs out of process on its own copy: every failure of it leaves nothing, and it never writes the stage.</summary>
    private static async Task RelearnerEngine(Action<bool,string> check,Seam seam,string story,string code,string ok)
    {
        ProfileV2Document d;
        using(ProfileGameplaySeam.Use(new(RelearnerRunner:ok)))
        using(var a=Project(GameVersion.USUM,Relearner))
        {
            ApplyRelearner(Open(a),ok);var full=FromHistory(Open(a));var op=full.Operations[^1];d=With(full,op with {After=[]});
            check(op.Config["Parameters"]!["ModifiedFiles"]!.GetValue<string>()==Path.GetFileName(story)+",code.bin"&&op.Config["Parameters"]!["OriginalEngine"]!.GetValue<string>()=="USUMMoveRelearnerPatcher",
                "Relearner: the history names the files the engine changed and the engine ["+op.Config["Parameters"]!.ToJsonString()+"]");
            // The project that names its code «.code.bin» runs the same profile: one resource.
            using var hidden=Project(GameVersion.USUM,Relearner,hidden:true);
            var (codeRun,message)=await Try(d,hidden);
            var r=codeRun is null?Records(Open(hidden))[^1]:null;
            check(codeRun is null&&Same(Norm(Files(Open(a))),Norm(Files(Open(hidden))))&&r!.Config["Parameters"]!["ModifiedFiles"]!.GetValue<string>().EndsWith(",.code.bin",StringComparison.Ordinal),
                "Relearner: recorded on code.bin, it runs on a project that names it .code.bin and records that name ["+(codeRun??"ran")+": "+message+"]");
            await Refused(Configure(d,o=>o["Parameters"]!["ModifiedFiles"]="code.bin,code.bin"),GameVersion.USUM,Relearner,check,"Relearner: a repeated file blocks","config-invalid");
            await Refused(Configure(d,o=>o["Parameters"]!["ModifiedFiles"]="exheader.bin"),GameVersion.USUM,Relearner,check,"Relearner: a file the engine does not change blocks","executor-incompatible");
            await Refused(Configure(d,o=>o["Parameters"]!["ModifiedFiles"]="code.bin"),GameVersion.USUM,Relearner,check,"Relearner: ModifiedFiles is rebuilt from what changed, never taken from the profile","config-mismatch");
            await Refused(Configure(d,o=>o["Parameters"]!["OriginalEngine"]="otro"),GameVersion.USUM,Relearner,check,"Relearner: another engine blocks","config-invalid");
            // Cancelled after the engine ran: nothing persists.
            using var g=Project(GameVersion.USUM,Relearner);var before=Files(Open(g));string journal=HistorySha(Open(g));
            using var cancel=new CancellationTokenSource();
            var plan=ProfileRunner.Plan(d,Open(g),new(){Probe=s=>{if(s=="unit")cancel.Cancel();}});
            bool cancelled=false;
            try{await ProfileRunner.ExecuteAsync(plan,Open(g),cancel.Token);}catch(OperationCanceledException){cancelled=true;}
            check(cancelled&&Same(before,Files(Open(g)))&&journal==HistorySha(Open(g)),"Relearner: cancelled after the engine ran, nothing persists");
        }
        int temps=Directory.GetDirectories(Path.GetTempPath(),"progressive-relearner-*").Length;
        foreach(var (mode,why,expected) in new[]{("fail","the engine fails","executor-incompatible"),("noreport","the engine confirms nothing","executor-incompatible"),
            ("nofile","the engine does not produce a file","executor-incompatible"),("touch","the engine writes the project it reads","undeclared-write"),
            ("noop","the engine proposes nothing (an installed state it cannot credit)","executor-incompatible")})
        {
            using var scope=ProfileGameplaySeam.Use(new(RelearnerRunner:seam.Runner(mode,story,code)));
            await Refused(d,GameVersion.USUM,Relearner,check,"Relearner: "+why+": nothing is written",expected);
        }
        using(ProfileGameplaySeam.Use(new(RelearnerRunner:Path.Combine(seam.Folder,"missing.exe"))))
            await Refused(d,GameVersion.USUM,Relearner,check,"Relearner: without the original engine it blocks before running","executor-incompatible");
        check(Directory.GetDirectories(Path.GetTempPath(),"progressive-relearner-*").Length==temps,"Relearner: the engine's temporary copies are removed, also when it fails");
        // The real engine is never given the user's project: the request names the stage (checked by the «touch» engine above) and only the stage.
        using(ProfileGameplaySeam.Use(new(RelearnerRunner:ok)))
        using(var sm=Project(GameVersion.SM,Relearner)){var run=await Try(d,sm);check(Family(run.Code),"Relearner: Sun/Moon is refused ["+run.Code+"]");}
    }

    // ---- Rare Candy and Disguise: original files only, so their refusals ------------------------------------------------------------

    private static ProfileV2Document Declared(ProfileV2Document template,string type,JsonObject config)
    {
        var op=template.Operations[^1];
        return With(template,op with {Type=type,Algo=op.Algo.Replace(op.Type,type,StringComparison.Ordinal),Title=type,Config=config,Preconditions=[],After=[]});
    }
    private static JsonObject Toggle(string instruction,string game,string capability,bool enable,params (string,string)[] parameters)
    {
        var values=new JsonObject{["Enable"]=enable?"1":"0"};foreach(var (k,v) in parameters)values[k]=v;
        return new JsonObject{["Instruction"]=instruction,["State"]=enable?"enabled":"disabled",["Requires"]=new JsonObject{["Game"]=game,["Capability"]=capability},["Parameters"]=values};
    }
    /// <summary>A profile of the family to put a declared operation in (Mega in USUM, accept-any in X/Y and ORAS).</summary>
    private static async Task<ProfileV2Document> Template(GameVersion version=GameVersion.USUM)
    {
        await Task.CompletedTask;
        if(version==GameVersion.USUM){using var u=Project(version,Battle);ApplyMega(Open(u));return FromHistory(Open(u));}
        using var a=Project(version,f=>Trade6Checks.Setup(f));var e=new GameTrade6Service(Open(a));e.Apply(e.Preview(new Dictionary<string,int>{{"Offers",0}},[1]));return FromHistory(Open(a));
    }
    private static void Bag(Fixture f)
    {
        byte[] bag=new byte[0x2000];"CRO0"u8.CopyTo(bag.AsSpan(0x80));
        File.WriteAllBytes(Path.Combine(f.Game.RomFS,"Bag.cro"),bag);File.WriteAllBytes(Path.Combine(f.Game.RomFS,"FieldBag.cro"),bag);
        string crr=Path.Combine(f.Game.RomFS,".crr","static.crr");Directory.CreateDirectory(Path.GetDirectoryName(crr)!);File.WriteAllBytes(crr,new byte[0x400]);
    }
    private static void Oras(Fixture f,ulong title)
    {
        Header(f,title);byte[] bag=new byte[0x2000];"CRO0"u8.CopyTo(bag.AsSpan(0x80));File.WriteAllBytes(Path.Combine(f.Game.RomFS,"DllBag.cro"),bag);
        string crr=Path.Combine(f.Game.RomFS,".crr","static.crr");Directory.CreateDirectory(Path.GetDirectoryName(crr)!);File.WriteAllBytes(crr,new byte[0x400]);
        File.WriteAllBytes(Path.Combine(f.Root,"exheader.bin"),new byte[0x400]);
    }

    private static async Task RareCandy(Action<bool,string> check)
    {
        var t=await Template();
        var usum=Declared(t,"patch.rare-candy",Toggle(ProfileRareCandyExecutor.Usum,"USUM","patch.rare-candy",true,("Profile",RareCandyUsumPatch.ProfileId)));
        var oras=Declared(await Template(GameVersion.ORAS),"patch.rare-candy",Toggle(ProfileRareCandyExecutor.Oras,"ORAS","patch.rare-candy",true,("Profile",RareCandyMultiUsePatch.OmegaRuby.Id)));
        // Ultra Sun / Ultra Moon: an unknown Bag.cro is refused by the installer before anything runs.
        await Refused(usum,GameVersion.USUM,f=>{Bag(f);Header(f,UltraMoon);},check,"Rare Candy USUM: an unknown Bag.cro is refused with the installer's reason","executor-incompatible");
        await Refused(usum,GameVersion.USUM,f=>{Bag(f);Header(f,0x0004000000175E00);},check,"Rare Candy USUM: a title that is not Ultra Sun or Ultra Moon is refused","executor-incompatible");
        await Refused(Configure(usum,o=>o["Parameters"]!["Profile"]="otro"),GameVersion.USUM,Bag,check,"Rare Candy: the installer profile is not a choice","config-invalid");
        await Refused(Configure(usum,o=>o["Parameters"]!["Enable"]="0"),GameVersion.USUM,Bag,check,"Rare Candy: «Enable» that contradicts the state blocks","config-invalid");
        await Refused(Configure(usum,o=>o["Parameters"]!["RepairIntegrity"]="1"),GameVersion.USUM,Bag,check,"Rare Candy: no repair parameter is accepted","config-invalid");
        // An operation is of the game it was recorded in: Omega Ruby's is refused in Alpha Sapphire. Omega Ruby is identified by its NCCH header, which the stage holds as read-only context (P1.4 closure): a synthetic
        // Omega Ruby is refused by the installer's own checks, never by a pending reason (the positive run is on real data, --profile-v2-real).
        using(var s=Project(GameVersion.ORAS,f=>Oras(f,AlphaSapphire)))
        {
            var before=Files(Open(s));var run=await Try(oras,s);
            check(run.Code=="executor-incompatible"&&run.Message.Contains("otro juego",StringComparison.Ordinal)&&Same(before,Files(Open(s))),"Rare Candy: the operation of Omega Ruby is refused in Alpha Sapphire ["+run.Code+": "+run.Message+"]");
            var own=Declared(await Template(GameVersion.ORAS),"patch.rare-candy",Toggle(ProfileRareCandyExecutor.Oras,"ORAS","patch.rare-candy",true,("Profile",RareCandyMultiUsePatch.AlphaSapphire.Id)));
            run=await Try(own,s);
            check(run.Code=="executor-incompatible"&&!run.Message.Contains("otro juego",StringComparison.Ordinal)&&Same(before,Files(Open(s))),"Rare Candy: a synthetic Alpha Sapphire reaches the installer's own checks ["+run.Code+": "+run.Message+"]");
        }
        using(var o=Project(GameVersion.ORAS,f=>Oras(f,OmegaRuby)))
        {
            var before=Files(Open(o));var run=await Try(oras,o);
            check(run.Code=="executor-incompatible"&&!run.Message.Contains("P1.4-E",StringComparison.Ordinal)&&!run.Message.Contains("staging",StringComparison.Ordinal)&&Same(before,Files(Open(o))),
                "Rare Candy: a synthetic Omega Ruby reaches the installer's own checks ["+run.Code+": "+run.Message+"]");
            check(!GlobalTemplateApplication.Snapshot(Open(o)).Keys.Any(k=>k.Contains("NCCH",StringComparison.OrdinalIgnoreCase))&&ProfileStage.ContextFiles.Contains("HeaderNCCH0.bin"),
                "Rare Candy: the NCCH header is read-only context of the stage, never a project file it writes");
        }
        // Title identity under a concurrent change: the headers are pinned with the snapshot, so a header replaced during the run (here by
        // Alpha Sapphire's) is never copied into the stage, an installer's read of it is checked against the pin, and the commit refuses
        // (ExecuteAsync calls VerifyContext with the snapshot check). Stage level: a synthetic Omega Ruby is blocked at planning.
        using(var o=Project(GameVersion.ORAS,f=>Oras(f,OmegaRuby)))
        {
            var s=Open(o);string header=Path.Combine(o.Root,"HeaderNCCH0.bin");string pinned=ProjectHistory.Hash(File.ReadAllBytes(header));
            using(var stage=new ProfileStage(s,GlobalTemplateApplication.Snapshot(s)))
            {
                stage.Materialize();stage.VerifyContext();
                check(stage.ContextSha256("HeaderNCCH0.bin")==pinned&&ProjectHistory.Hash(File.ReadAllBytes(Path.Combine(stage.Root,"HeaderNCCH0.bin")))==pinned,
                    "Stage: the header copied as context is the one pinned with the snapshot");
                File.WriteAllBytes(header,Ncch(AlphaSapphire));
                string? code=null;try{stage.VerifyContext();}catch(ProfileRunException e){code=e.Code;}
                check(code=="source-changed","Stage: the commit check refuses a project header that is no longer the pinned one ["+code+"]");
            }
            using(var stage=new ProfileStage(s,GlobalTemplateApplication.Snapshot(s)))
            {
                File.WriteAllBytes(header,Ncch(OmegaRuby));
                string? code=null;try{stage.Materialize();}catch(ProfileRunException e){code=e.Code;}
                check(code=="source-changed","Stage: a header changed before the private copy is never copied into it ["+code+"]");
            }
        }
        var crossed=Declared(await Template(GameVersion.ORAS),"patch.rare-candy",Toggle(ProfileRareCandyExecutor.Usum,"ORAS","patch.rare-candy",true,("Profile",RareCandyUsumPatch.ProfileId)));
        using(var o=Project(GameVersion.ORAS,f=>Oras(f,OmegaRuby))){var run=await Try(crossed,o);check(run.Code=="executor-incompatible","Rare Candy: the USUM instruction on ORAS is refused ["+run.Code+": "+run.Message+"]");}
        // X/Y has its own instruction; the one of Omega Ruby and Alpha Sapphire is refused there.
        foreach(var (id,profile,name) in new[]{(ProfileRareCandyExecutor.Oras,RareCandyMultiUsePatch.OmegaRuby.Id,"the ORAS instruction on X/Y"),(ProfileRareCandyExecutor.Xy,RareCandyXyPatch.ProfileId,"a synthetic X/Y without its title")})
        {
            var xy=Declared(await Template(GameVersion.XY),"patch.rare-candy",Toggle(id,"XY","patch.rare-candy",true,("Profile",profile)));
            using var p=Project(GameVersion.XY,_=>{});var before=Files(Open(p));var run=await Try(xy,p);
            check(run.Code=="executor-incompatible"&&Same(before,Files(Open(p))),"Rare Candy: "+name+" is refused without writing ["+run.Code+": "+run.Message+"]");
        }
    }

    private static async Task Disguise(Action<bool,string> check)
    {
        var t=await Template();
        var d=Declared(t,"patch.disguise",Toggle(ProfileDisguiseExecutor.ActionId,"USUM","patch.disguise",true));
        foreach(string key in new[]{"RepairIntegrity","IntegrityRepair","IntegrityOnly"})
            await Refused(Configure(d,o=>o["Parameters"]![key]="1"),GameVersion.USUM,f=>{Battle(f);Header(f,UltraMoon);},check,"Disguise: «"+key+"» alone is not a recorded repair authorization (P1.4-D4-D needs the complete record)","config-invalid");
        // The installer's own checks refuse a Battle.cro without the accredited code windows, before anything runs; no repair is attempted.
        using(var g=Project(GameVersion.USUM,f=>{Battle(f);Header(f,UltraMoon);}))
        {
            var before=Files(Open(g));var run=await Try(d,g);
            check(run.Code=="executor-incompatible"&&Same(before,Files(Open(g)))&&Records(Open(g)).Length==0,"Disguise: an unaccredited Battle.cro is refused, nothing is repaired or written ["+run.Code+": "+run.Message+"]");
        }
        await Refused(Configure(d,o=>o["State"]="disabled"),GameVersion.USUM,f=>{Battle(f);Header(f,UltraMoon);},check,"Disguise: the state and «Enable» must agree","config-invalid");
        using(var sm=Project(GameVersion.SM,Battle)){var run=await Try(Configure(d,o=>o["Requires"]!["Game"]="SM"),sm);check(Family(run.Code),"Disguise: Sun/Moon is refused ["+run.Code+"]");}
        // The capture of an incomplete assisted repair record stays partial with potential none (HistoryRegistryCapture); the complete one is P1.4-D4-D.
        var capture=HistoryRegistryCapture.Capture("C:\\none","USUM","Habilidades especiales · Disfraz","x",new Dictionary<string,string>{["ActionId"]=ProfileDisguiseExecutor.ActionId,["Enable"]="1",["RepairIntegrity"]="1",["IntegrityRepair"]="Battle.cro"},
            [],[new FileChange("C:\\none\\romfs\\Battle.cro",[1],[2])]);
        check(capture is {Coverage:"partial",Potential:"none"},"Disguise: an incomplete recorded assisted repair is partial and not reproducible");
    }

    // ---- several patches on the same files, and the whole application -------------------------------------------------------------

    private static async Task SharedFiles(Action<bool,string> check)
    {
        // Battle.cro: Mega from the start, then the independent CRO/CRR repair over the state it left.
        using(var a=Project(GameVersion.USUM,Battle))using(var b=Project(GameVersion.USUM,Battle))using(var g=Project(GameVersion.USUM,Battle))
        {
            ApplyMega(Open(a));Repair(Open(a),true);
            var full=FromHistory(Open(a));var ops=full.Operations[^2..];
            var d=With(full,ops[0] with {After=[]},ops[1] with {After=ops[1].After.Where(x=>x==ops[0].Id).ToArray()});
            var (code,message)=await Try(d,b);
            check(code is null&&Same(Files(Open(a)),Files(Open(b))),"Shared Battle.cro: Mega then the CRO/CRR repair give the installers' bytes ["+(code??"ran")+": "+message+"]");
            // The same Mega twice: the second finds the state the first left and its recorded conditions no longer hold; nothing persists.
            var twice=With(full,ops[0] with {After=[]},ops[0] with {Id=Guid.NewGuid().ToString("D"),After=[ops[0].Id]});
            var before=Files(Open(g));string journal=HistorySha(Open(g));
            (code,message)=await Try(twice,g);
            check(code=="precondition-failed"&&Same(before,Files(Open(g)))&&journal==HistorySha(Open(g)),"Shared Battle.cro: a later unit checked on the state the earlier one left aborts the whole application ["+(code??"ran")+"]");
        }
        // code.bin: Multitype and Shiny Rate (D4-A) on the same file.
        using var scope=ProfileGameplaySeam.Use(new(Multitype:MultitypeSynthetic.Profiles));
        Action<Fixture> setup=f=>{Multitype(f);string p=Path.Combine(f.Game.ExeFS,"code.bin");byte[] x=File.ReadAllBytes(p);
            new byte[]{0x23,0x00,0xD4,0xE5,0x01,0x50,0x85,0xE2,0x05,0x00,0x50,0xE1,0xDE,0xFF,0xFF,0xCA}.CopyTo(x,0x1000);
            new byte[]{0x00,0x20,0x22,0xE0,0x02,0x30,0x21,0xE2,0x03,0x20,0x92,0xE1,0x1C,0x00,0x00,0x0A}.CopyTo(x,0x2000);File.WriteAllBytes(p,x);};
        using(var a=Project(GameVersion.USUM,setup))using(var b=Project(GameVersion.USUM,setup))
        {
            ApplyMultitype(Open(a),true);var s=new GameShinyRateService(Open(a));var p=s.Preview(300,false);s.Apply(p.File,p.Changes,false);
            var full=FromHistory(Open(a));var ops=full.Operations[^2..];
            var d=With(full,ops[0] with {After=[]},ops[1] with {After=ops[1].After.Where(x=>x==ops[0].Id).ToArray()});
            var (code,message)=await Try(d,b);
            check(ops.Select(o=>o.Type).SequenceEqual(["patch.multitype","patch.shiny-rate"])&&code is null&&Same(Files(Open(a)),Files(Open(b))),
                "Shared code.bin: Multitype then Shiny Rate give the installers' bytes ["+(code??"ran")+": "+message+"]");
        }
    }

    /// <summary>C2–D1 and D4-A next to D4-B in one X/Y profile: one application, undone and redone whole; a late failure leaves nothing.</summary>
    private static async Task Mixed(Action<bool,string> check,Seam seam)
    {
        string manifest=seam.ManifestFor(GameVersion.XY);
        using var scope=ProfileGameplaySeam.Use(new(CatchZoneManifest:manifest));
        Action<Fixture> setup=f=>{ProfileManualChecks.MixedSetup(f);Classes(f);CatchZones(f);ProfileNativeChecks.Shiny(f);};
        using var a=Project(GameVersion.XY,setup);using var b=Project(GameVersion.XY,setup);using var g=Project(GameVersion.XY,setup);
        var (_,d)=await ProfileManualChecks.MixedEditors(a,s=>{ApplyCatchZones(s,manifest);var e=new GameShinyRateService(s);var p=e.Preview(300,true);e.Apply(p.File,p.Changes,false);ApplyClasses(s);});
        var edited=Files(Open(a));string[] types=d.Operations.Select(o=>o.Type).ToArray();
        check(new[]{ProfileOperationRegistry.LegacyBlock,"egg-moves.randomize","pickup.randomize","moves.randomize","record.edit"}.All(types.Contains)&&
              types[^3..].SequenceEqual(["patch.catch-zones","patch.shiny-rate","patch.trainer-classes"]),"Mixed: C2–D1, D4-A and D4-B in one profile ["+string.Join(",",types)+"]");
        var before=Files(Open(g));string journal=HistorySha(Open(g));var last=d.Operations[^1];
        var (code,message)=await Try(With(d,[..d.Operations[..^1],last with {Config=Mutate(last.Config,o=>o["Parameters"]!["Count"]="1")}]),g);
        check(code=="config-mismatch"&&Same(before,Files(Open(g)))&&journal==HistorySha(Open(g)),"Mixed: a failing restoration after the earlier units writes nothing ["+(code??"ran")+": "+message+"]");
        var original=Files(Open(b));
        var plan=ProfileRunner.Plan(d,Open(b),new());
        check(plan.Executable,"Mixed: it plans"+Why(plan));
        if(!plan.Executable)return;
        var report=await ProfileRunner.ExecuteAsync(plan,Open(b));
        check(Same(edited,Files(Open(b))),"Mixed: the same files as the editors and installers"+Differs(edited,Files(Open(b))));
        var applied=Files(Open(b));
        ProfileRunner.Undo(Open(b),report.ApplicationId);
        check(Same(original,Files(Open(b))),"Mixed: one undo restores the project");
        ProfileRunner.Redo(Open(b),report.ApplicationId);
        check(Same(applied,Files(Open(b))),"Mixed: one redo brings the whole application back");
        var rebuilt=FromHistory(Open(b));var natives=rebuilt.Operations.Where(o=>Profile3dsGameplay.Types.Contains(o.Type)||Profile3dsNative.Types.Contains(o.Type)).ToArray();
        var declared=d.Operations.Where(o=>Profile3dsGameplay.Types.Contains(o.Type)||Profile3dsNative.Types.Contains(o.Type)).ToArray();
        check(natives.Select(o=>o.Type).SequenceEqual(declared.Select(o=>o.Type))&&natives.Zip(declared).All(p=>p.First.Coverage.Level==p.Second.Coverage.Level&&
              p.First.Reproduction.Potential==p.Second.Reproduction.Potential&&p.First.Preconditions.Length==p.Second.Preconditions.Length&&p.First.Id==p.Second.Id&&
              ProfileEquivalence.Difference(p.First.Type,p.Second.Config,p.First.Config,new Dictionary<string,byte[]>(),new Dictionary<string,byte[]>()) is null),
            "Mixed: the profile rebuilt after undo and redo keeps the patches, their identities, configuration, coverage, potential and conditions");
    }
}
