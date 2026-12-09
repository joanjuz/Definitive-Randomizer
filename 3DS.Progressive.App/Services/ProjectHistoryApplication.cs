using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// One entry of a multi-entry commit (a Profile V2 application, P1.4-C2, or the block undo of one). <see cref="Files"/> are the changes of
/// this step alone, from the state the previous step left: before and after hashes are the real intermediate ones. With
/// <see cref="Template"/> the step is a Global Template application, recorded exactly as <see cref="ProjectHistory.CommitGlobalTemplate"/>
/// records it (master entry plus its per-action rows).
/// </summary>
internal sealed record HistoryStep(string Module,string Action,IReadOnlyDictionary<string,string> Parameters,IReadOnlyList<FileChange> Files,HistoryOperation? Operation)
{
    internal GlobalTemplateDocument? Template {get;init;}
    internal int Seed {get;init;}
    internal string? Section {get;init;}
}

/// <summary>What a multi-entry commit wrote for each step: its journal entry and, when it was described, its V3 record.</summary>
internal sealed record HistoryStepResult(HistoryEntry Entry,HistoryOperationRecord? Record);

public sealed partial class ProjectHistory
{
    /// <summary>Journal parameter that groups the entries of one Profile V2 application (its <c>ApplicationId</c>).</summary>
    internal const string ProfileApplicationKey="ProfileApplication";
    /// <summary>Test seam: runs in <see cref="CommitSequence"/> after everything is prepared and right before the transaction starts.</summary>
    internal Action? BeforeCommit {get;set;}

    /// <summary>
    /// Commits several entries in one verified transaction: the game files go from their current bytes to the bytes of the last step
    /// (<paramref name="final"/>), and the journal and its extension receive every entry, in order. Either everything is written or
    /// nothing is (same <see cref="FileTransaction"/> and <see cref="RecoveryJournal"/> as a single commit). Each step keeps its own
    /// restore point, grouped under <paramref name="group"/> so that pruning never separates the points of one application.
    /// </summary>
    /// <remarks>
    /// With <paramref name="recover"/> false (a Profile V2 application, P1.4-D1) an interrupted save is refused, never recovered, from
    /// the first read until the transaction begins; the other callers keep the ordinary recovery.
    /// </remarks>
    internal IReadOnlyList<HistoryStepResult> CommitSequence(IReadOnlyList<HistoryStep> steps,IReadOnlyList<FileChange> final,string expectedHistoryHash,string group,
        bool recover=true)
    {
        if(steps.Count==0)throw new ArgumentException("Una aplicación sin pasos no se registra.",nameof(steps));
        if(Diverted)throw new InvalidOperationException("Una aplicación no se registra sobre un staging desviado.");
        var results=new List<HistoryStepResult>();
        lock(_gate)
        {
            HistoryDocument current;
            if(recover){RecoverPending();ExtensionNotice=null;current=Read();}
            else{ExtensionNotice=null;current=ReadWithoutRecovery();}
            if(Hash(JsonSerializer.SerializeToUtf8Bytes(current))!=expectedHistoryHash)throw new IOException("El historial cambió durante la aplicación: no se ha escrito nada.");
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            bool created=!File.Exists(_path);
            if(created)File.WriteAllBytes(_path,JsonSerializer.SerializeToUtf8Bytes(current,Json));
            byte[] original=File.ReadAllBytes(_path);
            var entries=new List<HistoryEntry>(current.Entries);
            var rows=new List<(Guid Entry,HistoryOperation? Operation,HistoryOperationRecord? Record)>();
            var points=new List<(HistoryEntry Entry,FileChange[] Files)>();
            var undone=new List<Guid>();
            foreach(var step in steps)
            {
                var changed=step.Files.Where(f=>f.Changed).ToArray();
                var files=changed.Select(f=>new HistoryFile(Path.GetRelativePath(_root,f.Path),Hash(f.Original()),Hash(f.Proposed()))).ToArray();
                var record=step.Operation is null?null:Describe(step.Operation);
                HistoryEntry master;
                if(step.Template is {} template)
                {
                    var built=GlobalTemplateEntries(template,step.Seed,files,step.Parameters,changed.Length==0);
                    master=built[0];entries.AddRange(built);
                }
                else
                {
                    var parameters=new Dictionary<string,string>(step.Parameters);
                    bool undo=parameters.TryGetValue("UndoOf",out var raw)&&Guid.TryParse(raw,out var target);
                    if(undo)undone.Add(Guid.Parse(raw!));
                    // Same rule as a single commit: a described operation, or the undo of one that changed nothing, is still recorded.
                    if(changed.Length==0)
                    {
                        if(step.Operation is null&&!(undo&&entries.Any(e=>e.Id==Guid.Parse(raw!)&&e.Parameters.ContainsKey(NoFileChanges))))
                            throw new InvalidDataException("Un paso sin cambios ni operación descrita no se registra.");
                        parameters[NoFileChanges]="true";
                    }
                    master=new HistoryEntry(Guid.NewGuid(),DateTimeOffset.UtcNow,step.Module,step.Action,[],parameters,files,"Action");
                    master=master with {Section=step.Section??SectionProgress.RouteFor(master)};
                    entries.Add(master);
                }
                rows.Add((master.Id,step.Operation,record));points.Add((master,changed));results.Add(new(master,record));
            }
            byte[] proposed=JsonSerializer.SerializeToUtf8Bytes(current with {Version=2,Entries=entries},Json);
            bool extensionCreated=!File.Exists(ExtensionPath);
            var extension=PrepareExtension(current,proposed,rows);
            // A described step must reach the extension: an application is never left half described.
            if(extension is null&&results.Any(r=>r.Record is not null))
                throw new InvalidDataException((ExtensionNotice??"No se pudo extender el historial.")+" No se ha escrito nada.");
            var game=final.Where(f=>f.Changed).ToArray();
            // A file the steps change and change back (A → B → A) has no net change, but the entries say it held A: it is held and
            // checked by the same transaction, never rewritten, so the journal cannot describe a file someone changed meanwhile.
            var paths=new HashSet<string>(game.Select(f=>f.Path),StringComparer.OrdinalIgnoreCase);
            var hold=steps.SelectMany(s=>s.Files.Where(f=>f.Changed)).Where(f=>paths.Add(f.Path)).Select(f=>new FileChange(f.Path,f.Original(),f.Original())).ToArray();
            FileChange[] transaction=[..game,new FileChange(_path,original,proposed),..extension is null?Array.Empty<FileChange>():[extension]];
            BeforeCommit?.Invoke();
            // Right before the transaction: a save interrupted meanwhile is still refused, not recovered nor replaced.
            if(!recover)
                try{RejectPending();}
                catch(InterruptedSaveException)
                {
                    // Refused before the transaction: the empty journal and extension this call created are taken back, nothing else exists.
                    if(created)File.Delete(_path);
                    if(extensionCreated&&File.Exists(ExtensionPath))File.Delete(ExtensionPath);
                    throw;
                }
            using var recovery=RecoveryJournal.Begin(_path+".pending",_root,_path,transaction,ExtensionPath);
            FileTransaction.Commit(transaction,AfterReplace,recovery,hold);
            foreach(var (entry,files) in points)RestorePoints.Save(StorageDirectory,_root,entry,files,group);
            // As a single undo: the restore point of an undone entry is spent; redo uses the point of the undo entry.
            foreach(var id in undone)RestorePoints.Discard(StorageDirectory,id);
        }
        try{Committed?.Invoke();}catch(Exception){}
        return results;
    }

    /// <summary>The master entry and per-action rows of a Global Template application, as <see cref="CommitGlobalTemplate"/> writes them.</summary>
    private static List<HistoryEntry> GlobalTemplateEntries(GlobalTemplateDocument template,int seed,HistoryFile[] resultFiles,IReadOnlyDictionary<string,string>? extra,bool unchanged)
    {
        var entries=new List<HistoryEntry>();string batch=Guid.NewGuid().ToString("N");
        var parameters=new Dictionary<string,string>{{"GlobalTemplateSnapshot",template.ToJson()},{"GlobalTemplateSource",template.SourcePath??""},{"GlobalApplication",batch},{"TemplateSha256",template.Sha256},{"PreviewSeed",seed.ToString(System.Globalization.CultureInfo.InvariantCulture)}};
        foreach(var (key,value) in extra??new Dictionary<string,string>())parameters.TryAdd(key,value);
        if(unchanged)parameters[NoFileChanges]="true";
        entries.Add(new(Guid.NewGuid(),DateTimeOffset.UtcNow,"Global Template","Aplicar Global Template · "+template.Name,[],parameters,resultFiles,"Action"));
        var actions=template.Section("Actions")!.AsArray().OfType<JsonObject>().ToDictionary(row=>row["Id"]!.GetValue<string>(),StringComparer.OrdinalIgnoreCase);
        foreach(string id in template.Actions)
        {
            // Execution is grouped by the original engine. Do not invent per-action binary diffs.
            // Each row attests to the shared final result; the preceding row owns the actual transaction.
            var final=resultFiles.Select(file=>file with{BeforeSha256=file.AfterSha256}).ToArray();
            var rowParameters=new Dictionary<string,string>{{"ActionId",id},{"ActionParameters",actions[id]["Parameters"]?.ToJsonString()??"{}"},{"GlobalApplication",batch},{"TemplateSha256",template.Sha256},{"ResultScope","Resultado conjunto del Global Template; diferencias no aisladas por acción"}};
            var row=new HistoryEntry(Guid.NewGuid(),DateTimeOffset.UtcNow,"Global Template",id,[],rowParameters,final,"Action");
            entries.Add(row with {Section=SectionProgress.RouteFor(row)});
        }
        return entries;
    }
}
