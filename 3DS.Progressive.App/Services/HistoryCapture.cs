using System.IO;
using System.Security.Cryptography;
using ThreeDS.Progressive.Models;
using System.Text;
using System.Text.Json.Nodes;
using pk3DS.Core;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// What a proposal actually ran with, frozen when it was prepared: later changes in the interface never reach it.
/// <see cref="Reads"/> are the other files the randomization read, with the fingerprint they had then.
/// </summary>
internal sealed record CapturedOperation(string Type,JsonObject Config)
{
    internal RngContext? Rng {get;init;}
    internal IReadOnlyList<(string Path,byte[] Fingerprint)> Reads {get;init;}=[];
    /// <summary>The session tables verified before the draw; they must still be held when the proposal is applied.</summary>
    internal IReadOnlyList<SessionInputs> Inputs {get;init;}=[];
    internal IReadOnlyList<byte[]> Embedded {get;init;}=[];
    internal IReadOnlyList<HistoryReference> Preconditions {get;init;}=[];
    internal string Coverage {get;init;}="complete";
    internal string Potential {get;init;}="rules";
    internal string? Reason {get;init;}
    /// <summary>
    /// A rule worth recording even when it changed nothing this time: a randomization, a template, or a compatibility
    /// rule over randomizable data. Enabling what is already enabled is not.
    /// </summary>
    internal bool Relevant=>Rng is not null||Embedded.Count>0||Type is "template.csv" or "machines.compatibility" or "tutors.compatibility";
}

internal static class HistoryCapture
{
    internal const string SharedGenerator="Usa el generador global compartido y estados estáticos sin aislar.";
    internal const string SessionTables="Usa tablas cargadas en la sesión; la equivalencia de entradas no está verificada.";
    private static readonly AsyncLocal<int> Suppressed=new();

    /// <summary>
    /// Replays of recipes, templates and Batch run the same editor services. They are not captured as editor operations:
    /// their identity belongs to the recipe that runs them.
    /// </summary>
    internal static IDisposable Suppress(){Suppressed.Value++;return new Release();}
    internal static bool IsSuppressed=>Suppressed.Value>0||Environment.GetEnvironmentVariable("DEFINITIVE_BATCH_REPLAY")=="1";
    private sealed class Release:IDisposable{private bool _done;public void Dispose(){if(!_done){_done=true;Suppressed.Value--;}}}
    private static readonly AsyncLocal<bool> Diverted=new();
    /// <summary>
    /// P1.4-D4-D R03: while a profile diverts an editor's commits to its stage (<see cref="ProjectHistory.Divert"/>), the editor's own description
    /// of each commit, with the files it read and their fingerprints, still reaches the stage's sink. Nothing else of the suppression changes (the
    /// replay's seeds, inputs and modes stay those of a replay) and nothing is recorded: the sink is the only reader, and it checks every read on
    /// the stage itself.
    /// </summary>
    internal static IDisposable DescribeDiverted(){bool previous=Diverted.Value;Diverted.Value=true;return new Restore(previous);}
    private sealed class Restore(bool previous):IDisposable{public void Dispose()=>Diverted.Value=previous;}

    /// <summary>The description that joins the commit of <paramref name="targets"/>; each applied proposal is a new application.</summary>
    internal static HistoryOperation? Describe(string root,CapturedOperation? capture,IReadOnlyList<FileChange> targets)
    {
        if(capture is null||IsSuppressed&&!Diverted.Value)return null;
        if(!IsSuppressed)foreach(var inputs in capture.Inputs)inputs.EnsureIntact();
        // Previous fingerprints: of every file the commit may write, and of the other files that were read.
        var files=targets.Select(f=>(f.Path,f.Fingerprint)).Concat(capture.Reads)
            .Select(f=>new HistoryReference("file",Reference(root,f.Path),Convert.ToHexString(f.Fingerprint)))
            .DistinctBy(r=>r.Ref,StringComparer.OrdinalIgnoreCase).OrderBy(r=>r.Ref,StringComparer.Ordinal).ToArray();
        // A dr-seed-1 operation keeps the identity its seed was derived from, created before it drew anything.
        var rng=capture.Rng;
        return new HistoryOperation(capture.Type,capture.Config,Guid.NewGuid(),HistoryApplication.Editor(rng?.Master is {} master?pk3DS.Core.Randomizers.DrSeed.Format(master):null))
        {OperationId=rng is {Mode:RngContext.DerivedMode,OperationKey:{} key}?key:Guid.NewGuid(),Rng=rng,Preconditions=capture.Preconditions,Dependencies=files,Embedded=capture.Embedded,Coverage=capture.Coverage,Potential=capture.Potential,Reason=capture.Reason};
    }
    /// <summary>Project-relative path; a file outside the project keeps only its name (its content travels embedded).</summary>
    internal static string Reference(string root,string path)
    {
        string relative=Path.GetRelativePath(root,path).Replace('\\','/');
        return Path.IsPathRooted(relative)||relative==".."||relative.StartsWith("../",StringComparison.Ordinal)?"external:"+Path.GetFileName(path):relative;
    }

    /// <summary>A randomization with its own generator over session tables: reproducible rules and seed, not yet an accredited result.</summary>
    internal static CapturedOperation Seeded(string type,JsonObject config,int seed,IReadOnlyList<(string Path,byte[] Fingerprint)>? reads=null,IReadOnlyList<byte[]>? embedded=null)=>
        Seeded(type,config,RngContext.Legacy(seed,RngContext.LocalRandom),reads,embedded);
    internal static CapturedOperation Seeded(string type,JsonObject config,RngContext rng,IReadOnlyList<(string Path,byte[] Fingerprint)>? reads=null,IReadOnlyList<byte[]>? embedded=null)=>
        new(type,config){Rng=rng,Potential="seeded",Reason=SessionTables,Reads=reads??[],Embedded=embedded??[]};
    internal static JsonNode Scope(IReadOnlyList<int> ids,int total)=>ids.Count==total?JsonValue.Create("All")!:Numbers(ids);
    internal static JsonArray Numbers(IEnumerable<int> values)=>new(values.Select(v=>(JsonNode)JsonValue.Create(v)).ToArray());
    internal static JsonObject Options(IReadOnlyDictionary<string,int> options,IEnumerable<string>? keys=null)
    {
        var result=new JsonObject();
        foreach(string key in (keys??options.Keys).Order(StringComparer.Ordinal))if(options.TryGetValue(key,out int value)&&!LaterOptions.Unused(key,value))result[key]=value;
        return result;
    }
    internal static byte[] Text(string text)=>Encoding.UTF8.GetBytes(text);

    internal static List<(string Path,byte[] Fingerprint)> Code(GameConfig config)=>
        (Directory.Exists(config.ExeFS)?Directory.EnumerateFiles(config.ExeFS):[]).Where(p=>Path.GetFileNameWithoutExtension(p).Contains("code"))
            .Select(p=>(p,SHA256.HashData(File.ReadAllBytes(p)))).ToList();
}
