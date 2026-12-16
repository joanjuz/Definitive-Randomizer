using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// One application made of several editor commits (a studio template). Every commit that writes is a part of the block,
/// with its own identity and dependencies, and none of its inner editor operations is recorded on its own. Only the
/// record that closes the application attests it: without it, or with any part reverted, the block is incomplete.
/// </summary>
internal sealed class HistoryBlock:IDisposable
{
    internal const string Start="start",Part="part",Complete="complete";
    private static readonly AsyncLocal<HistoryBlock?> Slot=new();
    private readonly HistoryBlock? _previous=Slot.Value;
    private readonly CapturedOperation _capture;
    private readonly Guid _application=Guid.NewGuid();
    private readonly HistoryApplication _identity=HistoryApplication.Editor();
    private readonly List<Guid> _parts=[];
    private bool _pendingPart;
    private HistoryBlock(CapturedOperation capture){_capture=capture;Slot.Value=this;}
    internal static HistoryBlock? Current=>Slot.Value;
    public void Dispose()=>Slot.Value=_previous;

    /// <summary>
    /// The description of this commit: a part when it writes, the closing record when it records the use. <paramref name="read"/> are the
    /// dependencies the editor itself described for this commit (P1.4-D4-D R03): the files its installer read without writing them (the CRO
    /// inventory and static.crr of preventive integrity, text banks) stay with the part, with the fingerprints they were read with.
    /// </summary>
    internal HistoryOperation? Describe(string root,IReadOnlyList<FileChange> targets,bool closing,IReadOnlyList<HistoryReference>? read=null)
    {
        _pendingPart=!closing;
        if(!closing&&targets.Count==0)return null;
        var config=(JsonObject)_capture.Config.DeepClone();
        config["Block"]=_application.ToString("D");config["Role"]=closing?Complete:_parts.Count==0?Start:Part;
        if(closing)config["Parts"]=new JsonArray(_parts.Select(id=>(JsonNode)JsonValue.Create(id.ToString("D"))!).ToArray());
        var capture=_capture with
        {
            Config=config,Coverage=closing?"complete":"partial",Potential=closing?"seeded":"rules",
            Reason=closing?HistoryCapture.SessionTables:"Parte de un template compuesto: la aplicación solo está completa con su registro de cierre."
        };
        if(HistoryCapture.Describe(root,capture,targets) is not {} operation)return null;
        var extra=closing?[]:(read??[]).Where(r=>r.Kind=="file"&&r.Sha256 is not null&&operation.Dependencies.All(d=>!string.Equals(d.Ref,r.Ref,StringComparison.OrdinalIgnoreCase))).ToArray();
        var dependencies=operation.Dependencies.Concat(extra).DistinctBy(r=>r.Ref,StringComparer.OrdinalIgnoreCase).OrderBy(r=>r.Ref,StringComparer.Ordinal).ToArray();
        return operation with {ApplicationId=_application,Application=_identity,Dependencies=dependencies};
    }
    /// <summary>Called after the verified commit that carried the last description.</summary>
    internal void Recorded(Guid entry){if(_pendingPart)_parts.Add(entry);}

    /// <summary>A template of the studio: its own rules and options travel embedded.</summary>
    internal static HistoryBlock Authored(AuthoredTemplate template,int seed)=>new(AuthoredCapture(template,seed));
    /// <summary>What a studio template records about itself (also what a profile run must show it ran with, P1.4-D2).</summary>
    internal static CapturedOperation AuthoredCapture(AuthoredTemplate template,int seed)
    {
        byte[] content=JsonSerializer.SerializeToUtf8Bytes(template);
        var config=new JsonObject{["TemplateKind"]=template.Kind,["TemplateSha256"]=ProjectHistory.Hash(content),["Seed"]=seed};
        return new CapturedOperation("template.authored",config){Rng=RngContext.Legacy(seed,RngContext.LocalRandom),Embedded=[content]};
    }
}
