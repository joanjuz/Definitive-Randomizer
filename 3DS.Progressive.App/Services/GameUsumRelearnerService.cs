using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace ThreeDS.Progressive.Services;

/// <summary>Prepare the ORIGINAL USUM relearner implementation in a separate, clean
/// copy and merge only the two validated binary changes into WPF ProjectHistory.</summary>
internal sealed record RelearnerFileProposal(string Path,byte[] Before,byte[] After);
internal sealed record RelearnerPreview(IReadOnlyList<RelearnerFileProposal> Files,string Report);
internal sealed class GameUsumRelearnerService(GameProjectSession project,string? runner=null)
{
    internal const string ActionId="usum.move-relearner",OriginalEngine="USUMMoveRelearnerPatcher";
    internal bool Supported=>project.GameConfiguration.USUM;
    /// <summary>The original engine; another runner only from the internal P1.4-D4-B test seam, never from a profile.</summary>
    internal string RunnerPath=>runner??BatchRomExecution.RunnerPath;
    /// <summary>
    /// Runs the original engine on a copy of the project. <paramref name="cancellation"/> stops it while it runs: only the engine this call
    /// started and the processes it started are ended, and they are confirmed gone before the temporary files are removed
    /// (<see cref="OperationCanceledException"/>). Without a token the behaviour is the one it always had.
    /// </summary>
    internal async Task<RelearnerPreview> PrepareAsync(Action<string> progress,CancellationToken cancellation=default)
    {
        cancellation.ThrowIfCancellationRequested();
        if(!Supported)throw new NotSupportedException("USUM Relearner solo admite Ultra Sun y Ultra Moon.");
        if(!File.Exists(RunnerPath))
            throw new FileNotFoundException("Falta LegacyBatch/pk3DS.WinForms.exe.",RunnerPath);
        string stage=Path.Combine(Path.GetTempPath(),"progressive-relearner-"+Guid.NewGuid().ToString("N"));
        string request=Path.Combine(Path.GetTempPath(),"progressive-relearner-job-"+Guid.NewGuid().ToString("N")+".json");
        string root=Path.GetFullPath(project.ProjectRoot);
        await File.WriteAllTextAsync(request,JsonSerializer.Serialize(new{ProjectRoot=root,StageRoot=stage}));
        try
        {
            progress("Preparando copia limpia RomFS/ExeFS en segundo plano…");
            using var process=new Process{StartInfo=new ProcessStartInfo(RunnerPath)
            {
                UseShellExecute=false,CreateNoWindow=true,WindowStyle=ProcessWindowStyle.Hidden,
                ArgumentList={"--relearner-preview",request}
            }};
            if(!process.Start())throw new InvalidOperationException("No se pudo ejecutar el parcheador original.");
            try{await process.WaitForExitAsync(cancellation);}
            catch(OperationCanceledException){EngineProcessTree.Stop(process);throw;}
            if(process.ExitCode!=0)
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
            try{File.Delete(request);}catch(IOException){}
            try{if(Directory.Exists(stage))Directory.Delete(stage,true);}catch(IOException){}
        }
    }
    internal void Apply(RelearnerPreview preview)
    {
        if(!Supported)throw new NotSupportedException("USUM Relearner únicamente USUM.");
        foreach(var file in preview.Files)
        {
            if(!File.Exists(file.Path)||!SHA256.HashData(File.ReadAllBytes(file.Path))
                .SequenceEqual(SHA256.HashData(file.Before)))
                throw new IOException("Un archivo cambió después de la vista previa: "+file.Path);
        }
        project.History.Commit(preview.Files.Select(p=>new FileChange(p.Path,p.Before,p.After)).ToArray(),
            "Mecánicas/CRO","Aplicar USUM Relearner",[],
            new Dictionary<string,string>
            {
                ["ActionId"]=ActionId,
                ["ModifiedFiles"]=string.Join(",",preview.Files.Select(p=>Path.GetFileName(p.Path))),
                ["OriginalEngine"]=OriginalEngine
            });
    }
}

/// <summary>Ends a process this application started and the processes it started, and waits until all of them are gone.</summary>
internal static class EngineProcessTree
{
    internal static void Stop(Process root)
    {
        // Taken before ending the root: afterwards its children can no longer be told apart from other processes.
        var tree=Descendants(root);
        try
        {
            try{root.Kill(entireProcessTree:true);}catch(Exception e)when(e is InvalidOperationException or Win32Exception){}
            root.WaitForExit();
            foreach(var child in tree)
            {
                try{if(!child.HasExited)child.Kill();}catch(Exception e)when(e is InvalidOperationException or Win32Exception){}
                try{child.WaitForExit();}catch(InvalidOperationException){}
            }
        }
        finally{foreach(var child in tree)child.Dispose();}
    }
    /// <summary>The live descendants of <paramref name="root"/>: a process id reused by an unrelated process started earlier is excluded.</summary>
    internal static List<Process> Descendants(Process root)
    {
        var result=new List<Process>();
        if(!OperatingSystem.IsWindows())return result;
        var parents=new Dictionary<int,int>();
        IntPtr snapshot=CreateToolhelp32Snapshot(2,0);
        if(snapshot==IntPtr.Zero||snapshot==new IntPtr(-1))return result;
        try
        {
            var entry=new ProcessEntry{Size=(uint)Marshal.SizeOf<ProcessEntry>()};
            for(bool more=Process32FirstW(snapshot,ref entry);more;more=Process32NextW(snapshot,ref entry))
                parents[(int)entry.ProcessId]=(int)entry.ParentProcessId;
        }
        finally{CloseHandle(snapshot);}
        var pending=new Queue<(int Id,DateTime Start)>();
        try{pending.Enqueue((root.Id,root.StartTime));}catch(Exception e)when(e is InvalidOperationException or Win32Exception){return result;}
        while(pending.Count>0)
        {
            var (parent,start)=pending.Dequeue();
            foreach(int id in parents.Where(p=>p.Value==parent&&p.Key!=parent).Select(p=>p.Key))
            {
                Process child;
                try{child=Process.GetProcessById(id);}catch(ArgumentException){continue;}
                DateTime started;
                try{started=child.StartTime;}catch(Exception e)when(e is InvalidOperationException or Win32Exception){child.Dispose();continue;}
                if(started<start){child.Dispose();continue;}
                result.Add(child);pending.Enqueue((id,started));
            }
        }
        return result;
    }
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct ProcessEntry
    {
        public uint Size,Usage,ProcessId;public IntPtr DefaultHeapId;public uint ModuleId,Threads,ParentProcessId;public int PriorityBase;public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)]public string ExeFile;
    }
    [DllImport("kernel32.dll",SetLastError=true)]private static extern IntPtr CreateToolhelp32Snapshot(uint flags,uint processId);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)]private static extern bool Process32FirstW(IntPtr snapshot,ref ProcessEntry entry);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)]private static extern bool Process32NextW(IntPtr snapshot,ref ProcessEntry entry);
    [DllImport("kernel32.dll",SetLastError=true)][return:MarshalAs(UnmanagedType.Bool)]private static extern bool CloseHandle(IntPtr handle);
}
