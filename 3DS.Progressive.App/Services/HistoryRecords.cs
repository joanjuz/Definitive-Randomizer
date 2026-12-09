using System.IO;
using System.Text.Json.Nodes;
using pk3DS.Core.CTR;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// Preconditions over the records an edit affects, never over the whole ROM: GARC members (move tables packed in one member
/// are split), or the changed byte ranges of a flat file. Only fingerprints are kept; no game content.
/// </summary>
internal static class HistoryRecords
{
    private const int MaxRanges=64,Gap=16;

    /// <summary>A member of an archive, fingerprinted as the editor reads it (decompressed).</summary>
    internal static HistoryReference Member(string root,string path,int member,byte[] bytes)=>
        new("record",HistoryCapture.Reference(root,path)+"#"+member,ProjectHistory.Hash(bytes));

    /// <summary>What the records this change writes contained before it.</summary>
    internal static IReadOnlyList<HistoryReference> Before(string root,IEnumerable<FileChange> files)=>
        files.Where(f=>f.Changed).SelectMany(f=>Before(HistoryCapture.Reference(root,f.Path),f.Original(),f.Proposed())).ToArray();

    private static IEnumerable<HistoryReference> Before(string name,byte[] before,byte[] after)
    {
        if(Members(before) is {} old&&Members(after) is {} next&&old.Length==next.Length)
        {
            // The last member of a Personal archive repeats all the others: it would turn any edit into a whole table condition.
            bool master=old.Length>2&&old[..^1].Sum(m=>(long)m.Length)==old[^1].Length;
            for(int i=0;i<old.Length-(master?1:0);i++)
            {
                if(old[i].AsSpan().SequenceEqual(next[i]))continue;
                if(Packed(old[i]) is {} parts&&Packed(next[i]) is {} updated&&parts.Length==updated.Length)
                    for(int j=0;j<parts.Length;j++){if(!parts[j].AsSpan().SequenceEqual(updated[j]))yield return new("record",name+"#"+i+"/"+j,ProjectHistory.Hash(parts[j]));}
                else yield return new("record",name+"#"+i,ProjectHistory.Hash(old[i]));
            }
            yield break;
        }
        var ranges=before.Length==after.Length?Ranges(before,after):null;
        if(ranges is null){yield return new("file",name,ProjectHistory.Hash(before));yield break;}
        foreach(var (start,length) in ranges)yield return new("record",$"{name}@0x{start:X}+{length}",ProjectHistory.Hash(before.AsSpan(start,length).ToArray()));
    }
    /// <summary>
    /// Whether a <c>record</c> precondition written by <see cref="Before(string,IEnumerable{FileChange})"/> still holds: a member,
    /// a packed part (<c>file#i/j</c>) or a byte range (<c>file@0xSTART+LENGTH</c>). Null when the reference cannot be read as one.
    /// </summary>
    internal static bool? Holds(IProfileFiles files,HistoryReference p)
    {
        if(p.Kind!="record"||p.Sha256 is null)return null;
        int at=p.Ref.LastIndexOf("@0x",StringComparison.Ordinal),hash=p.Ref.LastIndexOf('#');
        if(at<0&&hash<0)return null;
        string file=p.Ref[..(at>=0?at:hash)].Replace('/',Path.DirectorySeparatorChar),where=p.Ref[(at>=0?at+3:hash+1)..];
        var numbers=where.Split(at>=0?'+':'/');
        if(!files.Exists(file))return false;
        byte[] bytes=files.Read(file),found;
        if(at>=0)
        {
            if(numbers.Length!=2||!int.TryParse(numbers[0],System.Globalization.NumberStyles.HexNumber,null,out int start)||!int.TryParse(numbers[1],out int length)||start<0||length<=0)return null;
            if((long)start+length>bytes.Length)return false;
            found=bytes.AsSpan(start,length).ToArray();
        }
        else
        {
            if(numbers.Length is <1 or >2||!int.TryParse(numbers[0],out int member)||member<0||Members(bytes) is not {} members)return null;
            if(member>=members.Length)return false;
            found=members[member];
            if(numbers.Length==2)
            {
                if(!int.TryParse(numbers[1],out int part)||part<0||Packed(found) is not {} parts)return null;
                if(part>=parts.Length)return false;
                found=parts[part];
            }
        }
        return string.Equals(ProjectHistory.Hash(found),p.Sha256,StringComparison.OrdinalIgnoreCase);
    }
    private static byte[][]? Members(byte[] bytes)
    {
        if(bytes.Length<4||!bytes.AsSpan(0,4).SequenceEqual("CRAG"u8))return null;
        try{return new GARC.MemGARC(bytes).Files;}
        catch(Exception ex)when(ex is InvalidDataException or ArgumentException or IndexOutOfRangeException or IOException){return null;}
    }
    private static byte[][]? Packed(byte[] member)
    {
        if(member.Length<8||member[0]!=(byte)'W'||member[1]!=(byte)'D')return null;
        try{return Mini.UnpackMini(member,"WD");}
        catch(Exception ex)when(ex is InvalidDataException or ArgumentException or IndexOutOfRangeException){return null;}
    }
    private static List<(int Start,int Length)>? Ranges(byte[] before,byte[] after)
    {
        var ranges=new List<(int Start,int Length)>();
        for(int i=0;i<before.Length;i++)
        {
            if(before[i]==after[i])continue;
            if(ranges.Count>0&&i-(ranges[^1].Start+ranges[^1].Length)<=Gap)ranges[^1]=(ranges[^1].Start,i-ranges[^1].Start+1);
            else{if(ranges.Count==MaxRanges)return null;ranges.Add((i,1));}
        }
        return ranges;
    }

    /// <summary>A map instruction: identifiers and effective parameters, with the affected records as preconditions.</summary>
    internal static CapturedOperation Map(string type,IReadOnlyDictionary<string,string> parameters,IReadOnlyList<HistoryReference> preconditions,JsonObject? details=null)
    {
        var config=Instruction(parameters);
        // Fingerprint of the records this edit leaves: a later restoration names the operation it undoes with it.
        if(parameters.TryGetValue("RestoreBlob",out var result))config["ResultKey"]=result;
        foreach(var (key,value) in details??[])config[key]=value?.DeepClone();
        return new(type,config){Preconditions=preconditions,Potential="exact"};
    }
    /// <summary>
    /// Putting back an earlier state from the local backup is not running an instruction again: it is recorded as a
    /// restoration of the instance that left the current records, and it cannot be reproduced from the history.
    /// </summary>
    internal static CapturedOperation Restoration(ProjectHistory history,IReadOnlyDictionary<string,string> parameters,string currentKey,IReadOnlyList<HistoryReference> preconditions)
    {
        var config=Instruction(parameters);config["RestoresKey"]=currentKey;
        var restored=history.ReadExtended().Effective().LastOrDefault(e=>e.Operation.Config["ResultKey"]?.GetValue<string>()==currentKey);
        if(restored.Operation is not null)config["RestoresInstance"]=restored.Operation.InstanceId;
        // Without coverage: nothing in it can travel, so whatever contains it is never complete.
        return new("map.restore",config){Preconditions=preconditions,Coverage="none",Potential="none",Reason="Restaura un respaldo local; no se puede repetir desde el historial."};
    }
    private static JsonObject Instruction(IReadOnlyDictionary<string,string> parameters)
    {
        var values=new JsonObject();
        foreach(var pair in parameters.OrderBy(p=>p.Key,StringComparer.Ordinal))
            if(pair.Key is not ("ActionId" or "RestoreBlob" or "Gameplay"))values[pair.Key]=pair.Value;
        return new(){["Instruction"]=parameters["ActionId"],["Parameters"]=values};
    }
    internal static JsonArray Cells(IEnumerable<(int X,int Y)> cells)=>
        new(cells.Distinct().OrderBy(c=>c.Y).ThenBy(c=>c.X).Select(c=>(JsonNode)HistoryCapture.Numbers([c.X,c.Y])).ToArray());
}
