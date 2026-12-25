using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ThreeDS.Progressive.Services;

internal sealed record HistoryImport(HistoryDocument Document,HistoryExtensionSnapshot Extension,IReadOnlyDictionary<string,byte[]> Blobs);

public sealed partial class ProjectHistory
{
    internal const string BlobFolder=".progressive-blobs";
    internal string ExtensionPath=>Path.ChangeExtension(_path,null)+".v3.json";
    /// <summary>Why the last commit could not extend the history as requested, or what it had to set aside; otherwise null.</summary>
    internal string? ExtensionNotice {get;private set;}

    /// <summary>The journal with its verified extension. Reading never creates, repairs or rewrites the extension.</summary>
    internal HistoryExtensionSnapshot ReadExtended()
    {
        lock(_gate)
        {
            var document=Read();
            var (state,root,problem)=LoadExtension(out _);
            return HistoryExtensionFile.Link(document,root,state,problem,ReadBlob);
        }
    }
    private (HistoryExtensionState State,JsonObject? Root,string? Problem) LoadExtension(out byte[]? bytes)
    {
        bytes=null;
        if(!File.Exists(ExtensionPath))return (HistoryExtensionState.Absent,null,null);
        if(new FileInfo(ExtensionPath).Length>HistoryExtensionFile.MaxBytes)return (HistoryExtensionState.Incompatible,null,"La extensión del historial es demasiado grande para esta versión.");
        bytes=File.ReadAllBytes(ExtensionPath);
        return HistoryExtensionFile.Parse(bytes);
    }
    private string BlobPath(string sha)=>Path.Combine(StorageDirectory,BlobFolder,sha.ToUpperInvariant());
    private byte[]? ReadBlob(string sha)
    {
        try{string path=BlobPath(sha);return File.Exists(path)&&new FileInfo(path).Length<=HistoryExtensionFile.MaxBytes?File.ReadAllBytes(path):null;}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){return null;}
    }
    /// <summary>Content-addressed and written before the commit: an orphan left by a failed commit is harmless.</summary>
    private void StoreBlob(byte[] bytes)
    {
        string sha=Hash(bytes),path=BlobPath(sha);
        if(!File.Exists(path))CreateFile(path,bytes);
        else if(Hash(File.ReadAllBytes(path))!=sha)throw new InvalidDataException("Un contenido incorporado del historial está alterado: "+path);
    }
    /// <summary>Creates a new file that is never seen half written.</summary>
    private static void CreateFile(string path,byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None)){stream.Write(bytes);stream.Flush(true);}
            File.Move(temporary,path);
        }
        finally{if(File.Exists(temporary))File.Delete(temporary);}
    }

    /// <summary>Rejects a malformed description before anything is written.</summary>
    private HistoryOperationRecord Describe(HistoryOperation operation)
    {
        var type=OperationTypeRegistry.Get(operation.Type);var config=(JsonObject)operation.Config.DeepClone();
        string[] requires=[..operation.Requires];if(Requirement is {} own&&!requires.Contains(own,StringComparer.Ordinal))requires=[..requires,own];
        var record=new HistoryOperationRecord(operation.OperationId.ToString("D"),Guid.NewGuid().ToString("D"),operation.ApplicationId.ToString("D"),
            type.Id,type.Algorithm,type.Kind,config,HistoryCanonical.JsonSha256(config),operation.Rng?.Describe(),
            [..operation.Dependencies],[..operation.Preconditions],operation.Embedded.Select(Hash).Distinct().ToArray(),
            operation.Coverage,new(operation.Potential),operation.Reason,
            requires.Length>0?requires:null,operation.DependsOn.Count>0?[..operation.DependsOn]:null,
            operation.Mandatory.Count>0?[..operation.Mandatory]:null);
        if(HistoryExtensionFile.Problem(record) is {} problem)throw new InvalidDataException(problem);
        if(!HistoryExtensionFile.Valid(operation.Application))throw new InvalidDataException("La aplicación de la operación no es válida.");
        return record;
    }

    /// <summary>
    /// The extension change that must join the commit of the entry <paramref name="entryId"/>, or null when there is nothing
    /// to add: an ordinary edit never touches the extension.
    /// </summary>
    private FileChange? PrepareExtension(HistoryDocument before,byte[] journal,Guid entryId,HistoryOperation? operation,HistoryOperationRecord? record)=>
        PrepareExtension(before,journal,[(entryId,operation,record)]);

    /// <summary>
    /// The extension change for several new entries of one commit (a profile application, P1.4-C2), in journal order. Each row is what
    /// the single-entry form would add; the extension is read and written once.
    /// </summary>
    private FileChange? PrepareExtension(HistoryDocument before,byte[] journal,IReadOnlyList<(Guid Entry,HistoryOperation? Operation,HistoryOperationRecord? Record)> rows)
    {
        ExtensionNotice=null;
        // Hashed as it will be read back from the journal.
        var after=Normalize(JsonSerializer.Deserialize<HistoryDocument>(journal,Json)!);
        bool exists=File.Exists(ExtensionPath);
        var work=new List<(HistoryEntry Entry,HistoryOperation? Operation,HistoryOperationRecord? Record,Guid Target)>();
        foreach(var (entryId,operation,record) in rows)
        {
            var entry=after.Entries.Last(e=>e.Id==entryId);
            Guid target=Guid.Empty;
            bool undo=entry.Parameters.TryGetValue("UndoOf",out var raw)&&Guid.TryParse(raw,out target);
            if(record is null&&!(undo&&exists))continue;
            work.Add((entry,operation,record,target));
        }
        if(work.Count==0)return null;
        var (state,root,problem)=LoadExtension(out var source);
        if(state==HistoryExtensionState.Incompatible){ExtensionNotice=problem+" Se conserva sin cambios; esta operación queda sin extensión.";return null;}
        var reversals=new Dictionary<Guid,HistoryReversalRecord>();
        if(work.Any(w=>w.Record is null))
        {
            if(root is null)ExtensionNotice=problem;
            else
            {
                var links=HistoryExtensionFile.Link(before,root,state,null,ReadBlob).Links;
                foreach(var w in work.Where(w=>w.Record is null))
                    if(links.TryGetValue(w.Target,out var link))reversals[w.Entry.Id]=HistoryExtensionFile.Reverse(w.Target,link);
            }
            work.RemoveAll(w=>w.Record is null&&!reversals.ContainsKey(w.Entry.Id));
            if(work.Count==0)return null;
        }
        if(state==HistoryExtensionState.Corrupt)
        {
            string aside=ExtensionPath+".corrupt-"+DateTime.UtcNow.ToString("yyyyMMdd'T'HHmmssfffffff'Z'",System.Globalization.CultureInfo.InvariantCulture);
            File.Move(ExtensionPath,aside);
            ExtensionNotice=problem+" Se conservó intacta como "+Path.GetFileName(aside)+".";
            root=null;
        }
        if(root is null)
        {
            // The transaction requires a target. An empty extension adds nothing to the journal.
            source=HistoryExtensionFile.Bytes(HistoryExtensionFile.Empty());CreateFile(ExtensionPath,source);
            root=HistoryExtensionFile.Parse(source).Root!;
        }
        var entries=(JsonObject)root["Entries"]!;var applications=(JsonObject)root["Applications"]!;
        foreach(var (entry,operation,record,_) in work)
        {
            string key=entry.Id.ToString("D");
            if(entries.ContainsKey(key))throw new InvalidDataException("La extensión ya describe la nueva entrada.");
            if(record is not null)
            {
                var application=JsonSerializer.SerializeToNode(operation!.Application)!;
                if(applications.TryGetPropertyValue(record.ApplicationId,out var existing))
                {
                    if(!JsonNode.DeepEquals(existing,application))throw new InvalidDataException("La aplicación ya está registrada con otros datos.");
                    if(entries.Any(p=>p.Value is JsonObject row&&row["Op"] is JsonObject op&&op["ApplicationId"]?.ToString()==record.ApplicationId&&op["OperationId"]?.ToString()==record.OperationId))
                        throw new InvalidDataException("La operación ya figura en esta aplicación.");
                }
                else applications[record.ApplicationId]=application;
                foreach(byte[] bytes in operation.Embedded)StoreBlob(bytes);
            }
            entries[key]=JsonSerializer.SerializeToNode(new HistoryExtensionEntry(HistoryCanonical.Entry,HistoryCanonical.EntrySha256(entry),record,reversals.GetValueOrDefault(entry.Id)));
        }
        root["Journal"]=new JsonObject{["Path"]=Path.GetFileName(_path),["EntryCount"]=after.Entries.Count,["LastEntryId"]=work[^1].Entry.Id.ToString("D"),["Sha256"]=Hash(journal)};
        byte[] proposed=HistoryExtensionFile.Bytes(root);
        if(proposed.LongLength>HistoryExtensionFile.MaxBytes)throw new InvalidDataException("La extensión del historial superaría su tamaño máximo.");
        return new FileChange(ExtensionPath,source!,proposed);
    }

    /// <summary>The journal, plus its extension and embedded contents when there is one. Returns what could not be verified or travel.</summary>
    public IReadOnlyList<string> Export(string path)
    {
        lock(_gate)
        {
            var document=Read();
            var (state,root,problem)=LoadExtension(out _);
            if(root is null)
            {
                File.WriteAllBytes(path,JsonSerializer.SerializeToUtf8Bytes(document,Json));
                return state==HistoryExtensionState.Absent?[]:[problem+" No se incluyó en la exportación; el archivo original se conserva."];
            }
            var snapshot=HistoryExtensionFile.Link(document,root,state,null,ReadBlob);
            var blobs=new JsonObject();
            foreach(string sha in snapshot.Links.Values.Where(l=>l.Op is not null).SelectMany(l=>l.Op!.Embedded).Distinct(StringComparer.OrdinalIgnoreCase))
                if(!snapshot.UnavailableBlobs.Contains(sha))blobs[sha]=Convert.ToBase64String(ReadBlob(sha)!);
            var export=JsonSerializer.SerializeToNode(document,Json)!.AsObject();
            export["Version"]=HistoryExtensionFile.Version;export["Extensions"]=root;export["Blobs"]=blobs;
            var report=snapshot.Report();export["Diagnostics"]=new JsonArray(report.Select(line=>(JsonNode)JsonValue.Create(line)!).ToArray());
            File.WriteAllBytes(path,JsonSerializer.SerializeToUtf8Bytes(export,Json));
            // Returns only what could not be verified or travel; coverage and the full report go inside the file.
            return snapshot.Diagnostics.Where(d=>!d.Informational).Select(d=>d.Message).ToArray();
        }
    }
    /// <summary>Reads an export with its extension, without writing into any project. Older exports have no extension.</summary>
    internal static HistoryImport? TryImportExport(string json)
    {
        if(TryParseExport(json) is not {} document)return null;
        var root=JsonNode.Parse(json)!.AsObject();
        var blobs=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        if(root["Blobs"] is JsonObject stored)
            foreach(var (sha,value) in stored)
                if(value is JsonValue text&&text.TryGetValue(out string? base64))
                    try{blobs[sha]=Convert.FromBase64String(base64!);}catch(FormatException){}
        var (state,extension,problem)=root["Extensions"] is {} node?HistoryExtensionFile.Parse(JsonSerializer.SerializeToUtf8Bytes(node)):(HistoryExtensionState.Absent,null,null);
        var snapshot=HistoryExtensionFile.Link(document,extension,state,problem,sha=>blobs.GetValueOrDefault(sha));
        foreach(string sha in blobs.Where(b=>!Convert.ToHexString(SHA256.HashData(b.Value)).Equals(b.Key,StringComparison.OrdinalIgnoreCase)).Select(b=>b.Key).ToArray())blobs.Remove(sha);
        return new(document,snapshot,blobs);
    }
}
