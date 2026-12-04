using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// One effective application made of several editor commits (a studio template): the whole block is recorded once, on the
/// first commit that writes (or on the record of the use when nothing was written), and the inner commits are not recorded
/// again as operations of their own.
/// </summary>
internal sealed class HistoryBlock:IDisposable
{
    private static readonly AsyncLocal<HistoryBlock?> Slot=new();
    private readonly HistoryBlock? _previous=Slot.Value;
    private readonly CapturedOperation _capture;
    private bool _recorded;
    private HistoryBlock(CapturedOperation capture){_capture=capture;Slot.Value=this;}
    internal static HistoryBlock? Current=>Slot.Value;
    public void Dispose()=>Slot.Value=_previous;

    /// <summary>The description for this commit, or null once the block is recorded. Marked only by <see cref="Recorded"/>.</summary>
    internal HistoryOperation? Describe(string root,IReadOnlyList<FileChange> targets,bool record)=>
        _recorded||targets.Count==0&&!record?null:HistoryCapture.Describe(root,_capture,targets);
    internal void Recorded()=>_recorded=true;

    /// <summary>A template of the studio: its own rules and options travel embedded.</summary>
    internal static HistoryBlock Authored(AuthoredTemplate template,int seed)
    {
        byte[] content=JsonSerializer.SerializeToUtf8Bytes(template);
        var config=new JsonObject{["TemplateKind"]=template.Kind,["TemplateSha256"]=ProjectHistory.Hash(content),["Seed"]=seed};
        return new(new CapturedOperation("template.authored",config)
        {Rng=RngContext.Legacy(seed,RngContext.LocalRandom),Embedded=[content],Potential="seeded",Reason=HistoryCapture.SessionTables});
    }
}
