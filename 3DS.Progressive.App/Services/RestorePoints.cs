using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace ThreeDS.Progressive.Services;

/// <summary>Files an entry replaced, as they were before it (relative path, hashes and stored copy).</summary>
internal sealed record RestorePointFile(string Path,string BeforeSha256,string AfterSha256,string Blob);
/// <summary><see cref="Group"/> (P1.4-C2): the application several points belong to; they are kept or pruned together. Absent in older points.</summary>
internal sealed record RestorePointManifest(Guid Entry,DateTimeOffset Time,string Title,string? Section,IReadOnlyList<RestorePointFile> Files,string? Group=null);

/// <summary>
/// Restore points for «Deshacer»: after a verified commit, the original bytes of the game files it replaced are copied
/// next to the history («.progressive-restore», excluded from backups). Best effort: a restore point can never make a save
/// fail. Only the newest <see cref="Keep"/> points are kept and a commit larger than <see cref="MaxBytes"/> gets none.
/// Undoing checks that the files are still exactly as the entry left them, writes the originals back in one verified
/// transaction and records it as «Restaurar archivos · deshacer …», which recipes do not replay.
/// </summary>
internal static class RestorePoints
{
    internal const string FolderName=".progressive-restore";
    internal const int Keep=8;
    internal const long MaxBytes=256L*1024*1024;
    private static readonly JsonSerializerOptions Json=new(){WriteIndented=true};
    private static string Root(string storage)=>Path.Combine(storage,FolderName);
    private static string Hash(ReadOnlySpan<byte> data)=>Convert.ToHexString(SHA256.HashData(data));

    internal static void Save(string storage,string projectRoot,HistoryEntry entry,IReadOnlyList<FileChange> files,string? group=null)
    {
        try
        {
            BeforeSave?.Invoke(entry.Id);
            var game=files.Where(f=>f.Changed).ToArray();
            // An operation without file changes gets an empty point: undoing it only records that it no longer applies.
            if(game.Length==0&&!entry.Parameters.ContainsKey(ProjectHistory.NoFileChanges)||game.Sum(f=>(long)f.OriginalBytes.Length)>MaxBytes)return;
            string folder=Path.Combine(Root(storage),entry.Id.ToString("N"));
            Directory.CreateDirectory(folder);
            var rows=new List<RestorePointFile>();
            for(int i=0;i<game.Length;i++)
            {
                var original=game[i].OriginalBytes;string blob=$"{i:000}.bin";
                File.WriteAllBytes(Path.Combine(folder,blob),original);
                rows.Add(new(Path.GetRelativePath(projectRoot,game[i].Path),Hash(original),Hash(game[i].ProposedBytes),blob));
            }
            var title=ThreeDS.Progressive.SectionProgress.Describe(entry).Title;
            File.WriteAllText(Path.Combine(folder,"manifest.json"),JsonSerializer.Serialize(new RestorePointManifest(entry.Id,entry.Time,title,entry.Section,rows,group),Json));
            Prune(storage);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException){}
    }
    private static void Prune(string storage)
    {
        var points=Directory.Exists(Root(storage))?new DirectoryInfo(Root(storage)).GetDirectories().OrderByDescending(d=>d.CreationTimeUtc).ToArray():[];
        RestorePointManifest? Of(DirectoryInfo d)=>Find(storage,Guid.TryParse(d.Name,out var id)?id:Guid.Empty);
        // Empty points are counted apart, so they never evict the copies of real file changes. The points of one application
        // (Group) count as one and are kept or removed together, whatever each holds: its block undo needs all of them. A group with
        // any file copy counts with the file points.
        var groups=points.GroupBy(d=>Of(d)?.Group??d.Name).ToArray();
        foreach(var kind in groups.GroupBy(g=>g.All(d=>Of(d) is {Files.Count:0})))
            foreach(var old in kind.Skip(Keep).SelectMany(g=>g))
                try{old.Delete(true);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    /// <summary>Test seam: runs as a restore point starts to be saved; an exception there leaves the entry without a point (best effort).</summary>
    internal static Action<Guid>? BeforeSave {get;set;}
    /// <summary>Whether the entry has a complete restore point (manifest and every copy), without looking at the project.</summary>
    internal static bool Complete(string storage,Guid entry)=>Find(storage,entry) is {} manifest&&
        manifest.Files.All(f=>File.Exists(Path.Combine(Root(storage),entry.ToString("N"),f.Blob)));
    /// <summary>Removes the point of an entry that was undone (its undo entry now owns the way back).</summary>
    internal static void Discard(string storage,Guid entry)
    {
        try{string folder=Path.Combine(Root(storage),entry.ToString("N"));if(Directory.Exists(folder))Directory.Delete(folder,true);}
        catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal static RestorePointManifest? Find(string storage,Guid entry)
    {
        string path=Path.Combine(Root(storage),entry.ToString("N"),"manifest.json");
        try{return File.Exists(path)?JsonSerializer.Deserialize<RestorePointManifest>(File.ReadAllText(path)):null;}
        catch(Exception ex) when(ex is IOException or JsonException or UnauthorizedAccessException){return null;}
    }
    /// <summary>Null when the entry can be undone; otherwise why not.</summary>
    internal static string? WhyNot(string storage,string projectRoot,Guid entry)
    {
        var manifest=Find(storage,entry);
        if(manifest is null)return "No hay punto de restauración para este cambio (solo se guardan los últimos "+Keep+").";
        foreach(var file in manifest.Files)
        {
            string path=Path.Combine(projectRoot,file.Path);
            if(!File.Exists(path))return "Falta el archivo "+file.Path+".";
            if(!string.Equals(Hash(File.ReadAllBytes(path)),file.AfterSha256,StringComparison.OrdinalIgnoreCase))
                return "Un cambio posterior modificó "+file.Path+". Deshaz antes los cambios más recientes.";
            if(!File.Exists(Path.Combine(Root(storage),entry.ToString("N"),file.Blob)))return "El punto de restauración está incompleto.";
        }
        return null;
    }
    /// <summary>Writes back the files as they were before the entry and records it in the history.</summary>
    internal static void Undo(ProjectHistory history,string projectRoot,Guid entry)
    {
        string storage=history.StorageDirectory;
        if(WhyNot(storage,projectRoot,entry) is string reason)throw new InvalidOperationException(reason);
        var manifest=Find(storage,entry)!;
        string folder=Path.Combine(Root(storage),entry.ToString("N"));
        var changes=new List<FileChange>();
        foreach(var file in manifest.Files)
        {
            string path=Path.Combine(projectRoot,file.Path);byte[] original=File.ReadAllBytes(Path.Combine(folder,file.Blob));
            if(!string.Equals(Hash(original),file.BeforeSha256,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("La copia de "+file.Path+" no coincide con su huella.");
            // Validate the same captured bytes that FileChange will fingerprint; WhyNot is only a preflight.
            byte[] current=File.ReadAllBytes(path);
            if(!string.Equals(Hash(current),file.AfterSha256,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Un cambio posterior modificó "+file.Path+". Deshaz antes los cambios más recientes.");
            changes.Add(new FileChange(path,current,original));
        }
        history.Commit(changes,"Restauración","Restaurar archivos · deshacer «"+manifest.Title+"»",[],
            new Dictionary<string,string>{{"UndoOf",entry.ToString()}},section:manifest.Section);
        try{Directory.Delete(folder,true);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    /// <summary>
    /// Undoes several entries in one verified transaction (P1.4-C2: the block undo or redo of a Profile V2 application). The entries are
    /// given newest first and undone in that order, each from the state the previous undo leaves, exactly as consecutive single undos
    /// would; either all of them are undone or none. Returns the undo entries, oldest first.
    /// </summary>
    internal static IReadOnlyList<HistoryEntry> UndoSequence(ProjectHistory history,string projectRoot,IReadOnlyList<Guid> newestFirst,string group)
    {
        string storage=history.StorageDirectory;
        if(newestFirst.Count==0)throw new InvalidOperationException("No hay cambios que deshacer.");
        string expected=ProjectHistory.Hash(JsonSerializer.SerializeToUtf8Bytes(history.Read()));
        // The files as each undo leaves them, starting from the project as it is now.
        var state=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        var originals=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        // Each project file is read once: the bytes checked are the bytes the transaction expects, so a change made after the check is
        // refused by the transaction and never becomes the original.
        byte[] Current(string path)
        {
            if(state.TryGetValue(path,out var bytes))return bytes;
            bytes=File.ReadAllBytes(path);originals[path]=bytes;return bytes;
        }
        var steps=new List<HistoryStep>();
        foreach(var entry in newestFirst)
        {
            var manifest=Find(storage,entry)??throw new InvalidOperationException("No hay punto de restauración para este cambio (solo se guardan los últimos "+Keep+").");
            string folder=Path.Combine(Root(storage),entry.ToString("N"));
            var changes=new List<FileChange>();
            foreach(var file in manifest.Files)
            {
                string path=Path.Combine(projectRoot,file.Path);
                if(!File.Exists(path))throw new InvalidOperationException("Falta el archivo "+file.Path+".");
                string blob=Path.Combine(folder,file.Blob);
                if(!File.Exists(blob))throw new InvalidOperationException("El punto de restauración está incompleto.");
                byte[] original=File.ReadAllBytes(blob),current=Current(path);
                if(!string.Equals(Hash(original),file.BeforeSha256,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("La copia de "+file.Path+" no coincide con su huella.");
                if(!string.Equals(Hash(current),file.AfterSha256,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Un cambio posterior modificó "+file.Path+". Deshaz antes los cambios más recientes.");
                changes.Add(new FileChange(path,current,original));state[path]=original;
            }
            steps.Add(new HistoryStep("Restauración","Restaurar archivos · deshacer «"+manifest.Title+"»",new Dictionary<string,string>{{"UndoOf",entry.ToString()}},changes,null){Section=manifest.Section});
        }
        var final=originals.Select(p=>new FileChange(p.Key,p.Value,state[p.Key])).ToArray();
        return history.CommitSequence(steps,final,expected,group).Select(r=>r.Entry).ToArray();
    }
    /// <summary>The newest entry that still can be undone, for «Deshacer último cambio».</summary>
    internal static HistoryEntry? LatestUndoable(ProjectHistory history,string projectRoot)
    {
        foreach(var entry in history.Read().Entries.Reverse())
        {
            // «Deshacer último cambio» looks for file changes; an operation without them is undone from the history.
            if(entry.Parameters.ContainsKey("UndoOf")||entry.Parameters.ContainsKey(ProjectHistory.NoFileChanges))continue;
            if(Find(history.StorageDirectory,entry.Id) is null)continue;
            return WhyNot(history.StorageDirectory,projectRoot,entry.Id) is null?entry:null;
        }
        return null;
    }
}
