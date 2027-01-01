using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using pk3DS.Core.Modding.Research;

namespace ThreeDS.Progressive.Services;

/// <summary>Prepare the ORIGINAL USUM relearner implementation in a separate, clean
/// copy and merge only the two validated binary changes into WPF ProjectHistory.</summary>
internal sealed record RelearnerFileProposal(string Path,byte[] Before,byte[] After);
internal sealed record RelearnerPreview(IReadOnlyList<RelearnerFileProposal> Files,string Report);
internal sealed class GameUsumRelearnerService(GameProjectSession project,string? runner=null)
{
    internal const string ActionId="usum.move-relearner",OriginalEngine="USUMMoveRelearnerPatcher";
    internal bool Supported=>project.GameConfiguration.USUM||project.GameConfiguration.SM;
    /// <summary>Sun and Moon are patched here (<see cref="SunMoonRelearnerPatch"/>); Ultra Sun and Ultra Moon by the original engine.</summary>
    internal static string EngineOf(GameProjectSession project)=>project.GameConfiguration.SM?SunMoonRelearnerPatch.Engine:OriginalEngine;
    /// <summary>The original engine; another runner only from the internal P1.4-D4-B test seam, never from a profile.</summary>
    internal string RunnerPath=>runner??BatchRomExecution.RunnerPath;
    /// <summary>
    /// Runs the original engine on a copy of the project. With a <paramref name="cancellation"/> that can be cancelled, the engine runs in its
    /// own job object (<see cref="EngineJob"/>): cancelling it while it runs ends that job (the engine and every process it started, by handle,
    /// never by process id), confirms none is left before the temporary files are removed, and throws <see cref="OperationCanceledException"/>.
    /// If that cannot be confirmed, <see cref="EngineTerminationException"/> says so and the temporary files are kept. Without a token the
    /// behaviour is the one it always had.
    /// </summary>
    internal async Task<RelearnerPreview> PrepareAsync(Action<string> progress,CancellationToken cancellation=default)
    {
        cancellation.ThrowIfCancellationRequested();
        if(!Supported)throw new NotSupportedException("El recordador de movimientos solo admite Sol, Luna, Ultra Sol y Ultra Luna.");
        if(project.GameConfiguration.SM)
        {
            string path=GamePlayerLevelCapService.Find(project.GameConfiguration.ExeFS,"code.bin",false);byte[] source=await File.ReadAllBytesAsync(path,cancellation),patched=SunMoonRelearnerPatch.Install(source);
            return ReferenceEquals(source,patched)?new([],"El recordador ya está instalado: no se modificó ningún archivo.")
                :new([new(path,source,patched)],"Las cafeterías de los Centros Pokémon abrirán el recordador de movimientos. Solo se ofrecen los movimientos del nivel actual o anteriores.");
        }
        if(!File.Exists(RunnerPath))
            throw new FileNotFoundException("Falta pk3DS.WinForms.exe.",RunnerPath);
        string stage=Path.Combine(Path.GetTempPath(),"progressive-relearner-"+Guid.NewGuid().ToString("N"));
        string request=Path.Combine(Path.GetTempPath(),"progressive-relearner-job-"+Guid.NewGuid().ToString("N")+".json");
        string root=Path.GetFullPath(project.ProjectRoot);
        await File.WriteAllTextAsync(request,JsonSerializer.Serialize(new{ProjectRoot=root,StageRoot=stage}));
        // Kept only while a process of the engine may still be using them (a cancellation whose end could not be confirmed).
        bool keep=false;
        try
        {
            progress("Preparando copia limpia RomFS/ExeFS en segundo plano…");
            int exitCode;
            if(!cancellation.CanBeCanceled)
            {
                using var process=new Process{StartInfo=new ProcessStartInfo(RunnerPath)
                {
                    UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
                    ArgumentList={"--relearner-preview",request}
                }};
                if(!process.Start())throw new InvalidOperationException("No se pudo ejecutar el parcheador original.");
                await process.WaitForExitAsync();
                exitCode=process.ExitCode;
            }
            else
            {
                // Any doubt about whether a process of the engine still runs keeps the files it may be using, and says which.
                EngineTerminationException Kept(EngineTerminationException e)
                {keep=true;return new EngineTerminationException(e.Message+" Se conservan sus archivos temporales: "+stage+" y "+request+".");}
                EngineJob job;
                try{job=EngineJob.Start(RunnerPath,["--relearner-preview",request]);}
                catch(EngineTerminationException e){throw Kept(e);}
                using(job)
                {
                    // Waits for the engine and every process it started (the job), not only for the engine.
                    try{await job.WaitAsync(cancellation);}
                    catch(OperationCanceledException)
                    {
                        try{job.Stop(EngineJob.StopWait);}
                        catch(EngineTerminationException e){throw Kept(e);}
                        throw;
                    }
                    catch(EngineTerminationException e){throw Kept(e);}
                    exitCode=job.ExitCode;
                }
            }
            if(exitCode!=0)
            {
                string error=Path.Combine(stage,"relearner-preview-error.txt");
                throw new InvalidDataException(File.Exists(error)?File.ReadAllText(error):
                    "Falló el parcheador original en la copia de trabajo.");
            }
            string reportPath=Path.Combine(stage,"relearner-preview-report.txt");
            if(!File.Exists(reportPath))throw new IOException("El parcheador no confirmó su resultado.");
            string rom=project.GameConfiguration.RomFS;
            string exe=project.GameConfiguration.ExeFS;
            string story=Path.Combine(rom,project.GameConfiguration.GetGARCFileName("storytext"));
            var sourcePaths=new List<string>{story};
            var code=new[]{Path.Combine(exe,".code.bin"),Path.Combine(exe,"code.bin")}
                .FirstOrDefault(File.Exists) ??
                Directory.GetFiles(exe).FirstOrDefault(p=>Path.GetFileName(p)
                    .Contains("code",StringComparison.OrdinalIgnoreCase));
            if(code is null)throw new FileNotFoundException("No se encontró code.bin de USUM.");
            sourcePaths.Add(code);
            var changes=new List<RelearnerFileProposal>();
            foreach(string source in sourcePaths)
            {
                if(!File.Exists(source))throw new FileNotFoundException("Falta archivo original.",source);
                string relative=Path.GetRelativePath(root,source);
                if(relative.StartsWith("..",StringComparison.Ordinal)||
                    Path.IsPathRooted(relative))throw new InvalidDataException("Ruta fuera del proyecto: "+source);
                string staged=Path.Combine(stage,relative);
                // The staging copy normalizes code.bin to .code.bin (BatchRomBuilder.NormalizeStageCode).
                if(!File.Exists(staged)&&Path.GetFileName(staged).Equals("code.bin",StringComparison.OrdinalIgnoreCase))
                    staged=Path.Combine(Path.GetDirectoryName(staged)!,".code.bin");
                if(!File.Exists(staged))throw new FileNotFoundException("El parche no generó "+relative,staged);
                byte[] before=await File.ReadAllBytesAsync(source);
                byte[] after=await File.ReadAllBytesAsync(staged);
                if(!before.AsSpan().SequenceEqual(after))
                    changes.Add(new(source,before,after));
            }
            return new(changes,File.ReadAllText(reportPath));
        }
        finally
        {
            if(!keep)
            {
                try{File.Delete(request);}catch(IOException){}
                try{if(Directory.Exists(stage))Directory.Delete(stage,true);}catch(IOException){}
            }
        }
    }
    internal void Apply(RelearnerPreview preview)
    {
        if(!Supported)throw new NotSupportedException("El recordador de movimientos no existe para este juego.");
        foreach(var file in preview.Files)
        {
            if(!File.Exists(file.Path)||!SHA256.HashData(File.ReadAllBytes(file.Path))
                .SequenceEqual(SHA256.HashData(file.Before)))
                throw new IOException("Un archivo cambió después de la vista previa: "+file.Path);
        }
        project.History.Commit(preview.Files.Select(p=>new FileChange(p.Path,p.Before,p.After)).ToArray(),
            "Mecánicas/CRO",project.GameConfiguration.SM?"Aplicar recordador de movimientos":"Aplicar USUM Relearner",[],
            new Dictionary<string,string>
            {
                ["ActionId"]=ActionId,
                ["ModifiedFiles"]=string.Join(",",preview.Files.Select(p=>Path.GetFileName(p.Path))),
                ["OriginalEngine"]=EngineOf(project)
            });
    }
}

/// <summary>The end of a cancelled engine could not be confirmed: a process of it may still be running.</summary>
internal sealed class EngineTerminationException(string message):InvalidOperationException(message);

/// <summary>
/// A process started suspended inside a new Windows job object, assigned before it runs: it and every process it starts belong to the job, so
/// ending them depends on the job's handle, never on process ids (which another process may reuse). Only <see cref="Stop"/> ends anything;
/// <see cref="Dispose"/> just closes the handles. Windows only.
/// </summary>
internal sealed class EngineJob:IDisposable
{
    internal static readonly TimeSpan StopWait=TimeSpan.FromSeconds(10);
    /// <summary>Test seam (P1.4-D4-B R03.1): makes <see cref="Stop"/> behave as if Windows refused to end the job. Never set by the application.</summary>
    internal static readonly AsyncLocal<bool> RefuseTermination=new();
    /// <summary>Test seam (P1.4-D4-B R03.2): <c>assign</c> or <c>resume</c> make that step of <see cref="Start"/> fail. Never set by the application.</summary>
    internal static readonly AsyncLocal<string?> FailStart=new();
    internal static readonly TimeSpan StartWait=TimeSpan.FromSeconds(5);
    private readonly IntPtr _job,_process;
    private bool _disposed;
    internal int Id {get;}
    private EngineJob(IntPtr job,IntPtr process,int id){_job=job;_process=process;Id=id;}

    internal static EngineJob Start(string file,IReadOnlyList<string> arguments)
    {
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException("El motor solo se ejecuta en Windows.");
        IntPtr job=CreateJobObjectW(IntPtr.Zero,null);
        if(job==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error(),"No se pudo crear el grupo de procesos del motor.");
        var startup=new StartupInfo{Size=Marshal.SizeOf<StartupInfo>()};
        string line=string.Join(" ",new[]{file}.Concat(arguments).Select(Quote));
        if(!CreateProcessW(null,new System.Text.StringBuilder(line),IntPtr.Zero,IntPtr.Zero,false,CreateSuspended|CreateNoWindow,IntPtr.Zero,null,ref startup,out var info))
        {
            int error=Marshal.GetLastWin32Error();CloseHandle(job);
            throw new Win32Exception(error,"No se pudo ejecutar el parcheador original.");
        }
        // Not resumed until it belongs to the job: it cannot start anything outside it.
        string? fail=FailStart.Value;
        if(fail=="assign"||!AssignProcessToJobObject(job,info.Process))
        {
            int error=fail=="assign"?5:Marshal.GetLastWin32Error();
            // Never resumed, never in the job: ended through its own handle, within a limit.
            bool ended=TerminateProcess(info.Process,1)&&WaitForSingleObject(info.Process,(uint)StartWait.TotalMilliseconds)==0;
            int endError=ended?0:Marshal.GetLastWin32Error();
            CloseHandle(info.Thread);CloseHandle(info.Process);CloseHandle(job);
            if(!ended)throw new EngineTerminationException("No se pudo aislar el parcheador original en su propio grupo de procesos ("+new Win32Exception(error).Message+
                ") ni confirmar que su proceso suspendido terminó ("+new Win32Exception(endError).Message+"); no se ha reanudado.");
            throw new Win32Exception(error,"No se pudo aislar el parcheador original en su propio grupo de procesos; no se ha ejecutado.");
        }
        if(fail=="resume"||ResumeThread(info.Thread)==uint.MaxValue)
        {
            int error=fail=="resume"?5:Marshal.GetLastWin32Error();
            CloseHandle(info.Thread);
            // It belongs to the job: the job ends it, and it must be confirmed gone before anything is released.
            var engine=new EngineJob(job,info.Process,info.ProcessId);
            try{engine.Stop(StartWait);}
            catch(EngineTerminationException e){throw new EngineTerminationException("No se pudo reanudar el parcheador original ("+new Win32Exception(error).Message+"). "+e.Message);}
            finally{engine.Dispose();}
            throw new Win32Exception(error,"No se pudo reanudar el parcheador original en su grupo de procesos; no se ha ejecutado.");
        }
        CloseHandle(info.Thread);
        return new EngineJob(job,info.Process,info.ProcessId);
    }
    /// <summary>
    /// Waits until the engine has ended and no process of its job is left: a process it started that outlives it is waited for too, and
    /// <paramref name="cancellation"/> still applies. Throws <see cref="EngineTerminationException"/> if Windows does not say how many are left.
    /// </summary>
    internal async Task WaitAsync(CancellationToken cancellation)
    {
        await Root(cancellation);
        while(true)
        {
            int left=ActiveProcesses??throw new EngineTerminationException("No se puede confirmar que el parcheador original y los procesos que inició terminaron: Windows no informa de su grupo.");
            if(left==0)return;
            await Task.Delay(50,cancellation);
        }
    }
    private Task Root(CancellationToken cancellation)
    {
        var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var handle=new ManualResetEvent(false){SafeWaitHandle=new Microsoft.Win32.SafeHandles.SafeWaitHandle(_process,ownsHandle:false)};
        var registered=ThreadPool.RegisterWaitForSingleObject(handle,(_,_)=>done.TrySetResult(),null,Timeout.Infinite,executeOnlyOnce:true);
        var cancel=cancellation.Register(()=>done.TrySetCanceled(cancellation));
        return done.Task.ContinueWith(task=>{cancel.Dispose();registered.Unregister(null);handle.Dispose();return task;},TaskScheduler.Default).Unwrap();
    }
    internal int ExitCode=>GetExitCodeProcess(_process,out uint code)?unchecked((int)code):throw new Win32Exception(Marshal.GetLastWin32Error());
    /// <summary>The processes of the job still running, or null if Windows does not say.</summary>
    internal int? ActiveProcesses
    {
        get
        {
            var info=new BasicAccounting();
            return QueryInformationJobObject(_job,1,ref info,Marshal.SizeOf<BasicAccounting>(),IntPtr.Zero)?(int)info.ActiveProcesses:null;
        }
    }
    /// <summary>
    /// Ends every process of the job and waits, up to <paramref name="wait"/>, until none is left. A job whose processes had already ended
    /// is fine. Throws <see cref="EngineTerminationException"/> if it cannot be confirmed that none is left, with the reason.
    /// </summary>
    internal void Stop(TimeSpan wait)
    {
        int? error=null;
        if(RefuseTermination.Value)error=5;
        else if(!TerminateJobObject(_job,1))error=Marshal.GetLastWin32Error();
        var clock=Stopwatch.StartNew();
        int? left;
        while((left=ActiveProcesses) is null or >0&&clock.Elapsed<wait)Thread.Sleep(25);
        if(left is 0)return;
        throw new EngineTerminationException("No se pudo confirmar que el parcheador original terminó al cancelar: "+
            (left is null?"Windows no informa de los procesos de su grupo":left+" proceso(s) de su grupo siguen activos")+
            (error is {} e?" (no se pudo terminar el grupo: "+new Win32Exception(e).Message+")":"")+".");
    }
    public void Dispose()
    {
        if(_disposed)return;
        _disposed=true;CloseHandle(_process);CloseHandle(_job);
    }
    /// <summary>One argument as the command line of a new process reads it (the rules <see cref="ProcessStartInfo.ArgumentList"/> follows).</summary>
    internal static string Quote(string argument)
    {
        if(argument.Length>0&&argument.IndexOfAny([' ','\t','\n','\v','"'])<0)return argument;
        var text=new System.Text.StringBuilder("\"");
        for(int i=0;i<argument.Length;i++)
        {
            int slashes=0;
            while(i<argument.Length&&argument[i]=='\\'){slashes++;i++;}
            if(i==argument.Length){text.Append('\\',slashes*2);break;}
            if(argument[i]=='"')text.Append('\\',slashes*2+1).Append('"');
            else text.Append('\\',slashes).Append(argument[i]);
        }
        return text.Append('"').ToString();
    }

    private const uint CreateSuspended=0x4,CreateNoWindow=0x08000000;
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct StartupInfo
    {
        public int Size;public string? Reserved,Desktop,Title;public int X,Y,XSize,YSize,XCountChars,YCountChars,FillAttribute,Flags;
        public short ShowWindow,Reserved2;public IntPtr Reserved3,StdInput,StdOutput,StdError;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation{public IntPtr Process,Thread;public int ProcessId,ThreadId;}
    [StructLayout(LayoutKind.Sequential)]
    private struct BasicAccounting
    {
        public long TotalUserTime,TotalKernelTime,ThisPeriodTotalUserTime,ThisPeriodTotalKernelTime;
        public uint TotalPageFaultCount,TotalProcesses,ActiveProcesses,TotalTerminatedProcesses;
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)]
    private static extern IntPtr CreateJobObjectW(IntPtr attributes,string? name);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)][return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessW(string? application,System.Text.StringBuilder commandLine,IntPtr processAttributes,IntPtr threadAttributes,
        [MarshalAs(UnmanagedType.Bool)]bool inheritHandles,uint flags,IntPtr environment,string? directory,ref StartupInfo startup,out ProcessInformation information);
    [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
    [DllImport("kernel32.dll",SetLastError=true)]private static extern uint ResumeThread(IntPtr thread);
    [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateJobObject(IntPtr job,uint exitCode);
    [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(IntPtr process,uint exitCode);
    [DllImport("kernel32.dll",SetLastError=true)]private static extern uint WaitForSingleObject(IntPtr handle,uint milliseconds);
    [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeProcess(IntPtr process,out uint exitCode);
    [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryInformationJobObject(IntPtr job,int informationClass,ref BasicAccounting information,int length,IntPtr returned);
    [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]private static extern bool CloseHandle(IntPtr handle);
}
