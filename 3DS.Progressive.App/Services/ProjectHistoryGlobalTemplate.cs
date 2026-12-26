using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace ThreeDS.Progressive.Services;

public sealed partial class ProjectHistory
{
    internal void CommitGlobalTemplate(IReadOnlyList<FileChange> files,GlobalTemplateDocument template,int seed,string expectedHistoryHash)
    {
        if(Diverted)throw new InvalidOperationException("Un Global Template no se registra sobre un staging desviado.");
        string? warning=null;
        lock(_gate)
        {
            RecoverPending();ExtensionNotice=null;var current=Read();
            if(Hash(JsonSerializer.SerializeToUtf8Bytes(current))!=expectedHistoryHash)throw new IOException("El historial cambió desde la vista previa.");
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            if(!File.Exists(_path))File.WriteAllBytes(_path,JsonSerializer.SerializeToUtf8Bytes(current,Json));
            byte[] original=File.ReadAllBytes(_path);var entries=new List<HistoryEntry>(current.Entries);
            var changed=files.Where(file=>file.Changed).ToArray();
            var resultFiles=changed.Select(file=>new HistoryFile(Path.GetRelativePath(_root,file.Path),Hash(file.OriginalBytes),Hash(file.ProposedBytes))).ToArray();
            entries.AddRange(GlobalTemplateEntries(template,seed,resultFiles,null,changed.Length==0));
            // The application is one operation, described on its master entry; the per action rows are not operations.
            var master=entries[current.Entries.Count];string batch=master.Parameters["GlobalApplication"];
            var proposed=JsonSerializer.SerializeToUtf8Bytes(current with {Version=2,Entries=entries},Json);
            var operation=HistoryCapture.IsSuppressed?null:HistoryCapture.Describe(_root,HistoryGlobalCapture.Describe(template,seed,_root,_game,template.Generation),changed);
            if(operation is not null)operation=operation with {Application=new("legacy",null,null,null,HistoryApplication.CurrentEngine)};
            var extension=operation is null?null:PrepareExtension(current,proposed,master.Id,operation,Describe(operation));
            FileChange[] transaction=[..changed,new FileChange(_path,original,proposed),..extension is null?Array.Empty<FileChange>():[extension]];
            using var recovery=RecoveryJournal.Begin(_path+".pending",_root,_path,transaction,ExtensionPath);
            FileTransaction.Commit(transaction,AfterReplace,recovery);
            warning=Warning(master,changed.Length,operation);
            // The whole recipe is undone at once, from the entry that applied it.
            if(entries.FirstOrDefault(e=>e.Parameters.ContainsKey("GlobalTemplateSnapshot")&&e.Parameters.GetValueOrDefault("GlobalApplication")==batch) is {} applied)
                RestorePoints.Save(StorageDirectory,_root,applied,changed);
        }
        try{Committed?.Invoke();}catch(Exception){}
        if(warning is not null)try{Warned?.Invoke(warning);}catch(Exception){}
    }
}
