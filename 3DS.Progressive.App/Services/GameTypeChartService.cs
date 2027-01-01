using System.IO;
using System.Security.Cryptography;
using pk3DS.Core.NDS;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

/// <summary>Gen6 vanilla CRO offsets and Gen7 TypeChart7 signature; in-memory edits until verified commit.</summary>
internal sealed class GameTypeChartService
{
    private const int TypeCount=18;
    private readonly GameProjectSession _project;
    private readonly string _codePath;
    private byte[] _fingerprint;
    private static readonly byte[] Signature=[
        0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00,
        0xC3, 0x00, 0x00, 0x00, 0xCB, 0x00, 0x00, 0x00, 0xD3, 0x00, 0x00, 0x00, 0xDB, 0x00, 0x00, 0x00,
        0xF3, 0x00, 0x00, 0x00, 0xFB, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00,
        0x02, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x02, 0x00, 0x00, 0x00,
    ];
    internal string[] Types=>_project.Types.Take(TypeCount).ToArray();
    internal GameTypeChartService(GameProjectSession project)
    {
        _project=project;
        string exe=project.GameConfiguration.ExeFS;
        _codePath=project.Generation==6 ? Path.Combine(project.GameConfiguration.RomFS,"DllBattle.cro") : new[]{Path.Combine(exe,".code.bin"),Path.Combine(exe,"code.bin")}
            .FirstOrDefault(File.Exists)??throw new FileNotFoundException("Falta code.bin sin comprimir.");
        byte[] source=File.ReadAllBytes(_codePath);
        if(project.Generation==7&&source.Length%0x200!=0)throw new InvalidDataException("code.bin no está descomprimido.");
        _fingerprint=SHA256.HashData(source);
        _=FindOffset(source);
    }
    private int FindOffset(byte[] raw)
    {
        if(_project.Generation==6)
        {
            int offset=_project.GameConfiguration.ORAS?0xDB428:0xD12A8;
            if(raw.Length<offset+TypeCount*TypeCount||!raw.AsSpan(0x80,4).SequenceEqual("CRO0"u8)||raw.AsSpan(offset,TypeCount*TypeCount).ToArray().Any(x=>x is not (0 or 2 or 4 or 8)))
                throw new InvalidDataException("DllBattle.cro no contiene una tabla de tipos Gen6 válida.");
            return offset;
        }
        int at=raw.AsSpan().IndexOf(Signature);
        if(at<0||at+Signature.Length+TypeCount*TypeCount>raw.Length)
            throw new InvalidDataException("No se encontró la firma de la tabla de tipos Gen7.");
        if(raw.AsSpan(at+1).IndexOf(Signature)>=0)
            throw new InvalidDataException("Se detectaron múltiples firmas; tabla de tipos ambigua.");
        int start=at+Signature.Length;
        if(raw.AsSpan(start,TypeCount*TypeCount).ToArray().Any(x=>x is not (0 or 2 or 4 or 8)))
            throw new InvalidDataException("Valores no reconocidos en la tabla de tipos del ejecutable.");
        return start;
    }
    /// <summary>
    /// The static.crr change that matches <paramref name="cro"/>, the proposed DllBattle.cro, or null: only when that CRO's own hashes are
    /// correct (repaired) and the table changes. The other CROs are hashed as they are and never rewritten.
    /// </summary>
    private FileChange? Crr(byte[] cro)
    {
        string romfs=_project.GameConfiguration.RomFS,crrPath=CroPreventiveIntegrity.CrrPath(romfs);
        if(!File.Exists(crrPath)||!cro.AsSpan().SequenceEqual(CroIntegrity.Rebuild(cro)))return null;
        var images=Directory.GetFiles(romfs).Where(p=>Path.GetExtension(p).Equals(".cro",StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal)
            .Select(p=>Path.GetFullPath(p).Equals(Path.GetFullPath(_codePath),StringComparison.OrdinalIgnoreCase)?cro:File.ReadAllBytes(p)).ToArray();
        byte[] before=File.ReadAllBytes(crrPath),after=CroIntegrity.RebuildCrr(before,images);
        return before.AsSpan().SequenceEqual(after)?null:new FileChange(crrPath,before,after);
    }
    internal static byte[] Inverse(byte[] table)
    {
        if(table.Length!=324||table.Any(v=>v is not (0 or 2 or 4 or 8)))throw new ArgumentException("Tabla de tipos inválida.");
        return table.Select(v=>(byte)(v switch {0 or 2=>8,8=>2,_=>4})).ToArray();
    }
    internal byte[] Read()
    {
        byte[] source=GarcTransaction.ReadUnchanged(_codePath,_fingerprint);
        return source.AsSpan(FindOffset(source),TypeCount*TypeCount).ToArray();
    }
    internal (FileChange File,IReadOnlyList<BatchChange> Changes) Preview(byte[] changed,bool repairCro=false)
    {
        if(changed.Length!=TypeCount*TypeCount||changed.Any(x=>x is not (0 or 2 or 4 or 8)))
            throw new ArgumentException("La tabla debe contener 324 valores 0, 2, 4 u 8.");
        byte[] before=GarcTransaction.ReadUnchanged(_codePath,_fingerprint);
        int offset=FindOffset(before);
        byte[] result=(byte[])before.Clone();
        changed.CopyTo(result,offset);
        var original=before.AsSpan(offset,changed.Length);
        var changes=new List<BatchChange>();
        for(int i=0;i<changed.Length;i++)
        {
            if(original[i]==changed[i])continue;
            changes.Add(new(i/TypeCount,Types[i/TypeCount],
                "Defiende "+Types[i%TypeCount],original[i].ToString(),changed[i].ToString()));
        }
        if(_project.Generation==6&&changes.Count>0&&(repairCro||(_project.GameConfiguration.XY&&Gen6PersistentItemsPatcher.HasAppliedPattern(before))))result=CroIntegrity.Rebuild(result);
        return(new FileChange(_codePath,before,result),changes);
    }
    /// <summary>Every file that leaves the chart with those values: the table, and in Gen6 its CRO hashes and static.crr. Nothing is written.</summary>
    internal IReadOnlyList<FileChange> PrepareValues(byte[] changed)
    {
        var file=Preview(changed,repairCro:true).File;
        return _project.Generation==6&&file.Changed&&Crr(file.Proposed()) is {} crr?[file,crr]:[file];
    }
    /// <summary>A random chart, or the inverse one with as many immunities as before, from the one there is; nothing is written.</summary>
    internal byte[] Randomize(NdsTypeChartMode mode,bool randomImmunities,RngContext rng)
    {
        using var isolated=OperationSeeds.Isolate(rng);
        byte[] table=NdsTypeChart.FromValues(Read()).With(mode,unchecked((uint)rng.Seed32),randomImmunities).ToValues();
        _drawn=(table,HistoryCapture.Seeded("type-chart.randomize",new(){["Mode"]=mode.ToString(),["RandomImmunities"]=randomImmunities},rng));
        return table;
    }
    private (byte[] Table,CapturedOperation Capture)? _drawn;
    /// <summary>What recorded the last <see cref="Randomize"/>.</summary>
    internal CapturedOperation? Drawn=>_drawn?.Capture;
    internal void Apply(FileChange file,IReadOnlyList<BatchChange> changes)
    {
        if(_drawn is {} drawn&&file.Proposed() is var made&&made.AsSpan(FindOffset(made),324).SequenceEqual(drawn.Table))
        {
            GarcTransaction.ReadUnchanged(file.Path,file.Fingerprint);
            var written=new List<FileChange>{file};if(_project.Generation==6&&Crr(made) is {} hashes)written.Add(hashes);
            _project.History.Commit(written,"Mecánicas y CRO","Randomizar tabla de tipos",changes,new Dictionary<string,string>{{"CellsChanged",changes.Count.ToString()}},operation:HistoryCapture.Describe(_project.History.ProjectRoot,drawn.Capture,written));
            _drawn=null;_fingerprint=SHA256.HashData(File.ReadAllBytes(_codePath));return;
        }
        byte[] proposed=file.Proposed(),previous=file.Original();int at=FindOffset(proposed),old=FindOffset(previous);
        var cells=new System.Text.Json.Nodes.JsonArray();
        for(int i=0;i<324;i++)if(previous[old+i]!=proposed[at+i])cells.Add(new System.Text.Json.Nodes.JsonObject{["Record"]=i,["Field"]="Effectiveness",["Value"]=proposed[at+i],["Previous"]=previous[old+i]});
        using var manual=ManualOperationScope.Begin("typechart","typechart",new{Values=proposed.AsSpan(at,324).ToArray()},new System.Text.Json.Nodes.JsonObject{["Cells"]=cells});
        GarcTransaction.ReadUnchanged(file.Path,file.Fingerprint);
        // Gen6 (P2.4): a repaired DllBattle.cro also gets its hash in static.crr, as Persistent Items does, so CRO and CRR stay coherent.
        var files=new List<FileChange>{file};
        if(_project.Generation==6&&Crr(proposed) is {} crr)files.Add(crr);
        _project.History.Commit(files,"Mecánicas y CRO","Editar tabla de tipos",changes,
            new Dictionary<string,string>{{"CellsChanged",changes.Count.ToString()},
                {"SourceSHA",Convert.ToHexString(_fingerprint)}});
        _fingerprint=SHA256.HashData(File.ReadAllBytes(_codePath));
    }
}
