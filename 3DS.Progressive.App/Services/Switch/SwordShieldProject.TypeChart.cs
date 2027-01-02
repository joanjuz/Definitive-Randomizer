using System.IO;
using System.Text.Json.Serialization;
using pk3DS.Core.NDS;
using pk3DS.Core.NX;
namespace ThreeDS.Progressive.Services.Switch;
internal sealed record SwordShieldTypeChartOperation(string Algorithm,SwitchTypeChartReplay Options,IReadOnlyList<Gen5Change> Changes,string SourceMainSha256,string? PatchSha256,string InputRevision,string ResultRevision);
/// <summary>What was chosen, not its result: a random chart is another one with another seed.</summary>
internal sealed record SwitchTypeChartReplay
{
    [JsonConverter(typeof(JsonStringEnumConverter<NdsTypeChartMode>))] public NdsTypeChartMode Mode {get;init;}
    public bool Immunities {get;init;}
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string? Cells {get;init;}
    public uint Seed {get;init;}
}
/// <summary>The type chart of the battles: an IPS32 patch for exefs/main by Build ID (see <see cref="SwordShieldTypeChart"/>).</summary>
internal sealed partial class SwordShieldProject
{
    private byte[]? _typeChart,_typeChartPatch,_originalChart;
    private readonly List<SwordShieldTypeChartOperation> _typeChartHistory=new();
    internal bool TypeChartChanged=>_typeChartPatch is not null;
    internal IReadOnlyList<SwordShieldTypeChartOperation> TypeChartHistory=>_typeChartHistory.AsReadOnly();
    private byte[] Main()
    {
        string path=Path.Combine(Root,"exefs/main");CheckNoLinks(path);byte[] main=File.ReadAllBytes(path);
        if(_dependencies.TryGetValue("exefs/main",out var known)&&known!=Hash(main))throw new IOException("exefs/main cambió desde que se abrió el proyecto.");
        return main;
    }
    private byte[] OriginalChart()=>_originalChart??=SwordShieldTypeChart.Read(Main());
    internal NdsTypeChart TypeChart()=>NdsTypeChart.FromValues(_typeChart??OriginalChart());
    internal void ChangeTypeChart(SwitchTypeChartReplay options)=>Guarded(()=>
    {
        RequireEditable();VerifySource();
        var before=TypeChart();var after=before.With(options.Mode,options.Seed,options.Immunities).WithCells(options.Cells);var changes=before.Changes(after,TypeChartNames).ToArray();
        if(changes.Length==0)return;
        byte[] main=Main(),values=after.ToValues();byte[]? patch=values.AsSpan().SequenceEqual(OriginalChart())?null:SwordShieldTypeChart.Build(Identity.TitleId,main,values);
        string input=RevisionHash,hash=Hash(main);_dependencies.TryAdd("exefs/main",hash);_typeChart=patch is null?null:values;_typeChartPatch=patch;
        _typeChartHistory.Add(new(SwordShieldTypeChart.Algorithm,options,changes,hash,patch is null?null:Hash(patch),input,RevisionHash));
        AppendRecipe(RecipeAction("runtime.type-chart",options));
    });
    internal static readonly string[] TypeChartNames=["Normal","Lucha","Volador","Veneno","Tierra","Roca","Bicho","Fantasma","Acero","Fuego","Agua","Planta","Eléctrico","Psíquico","Hielo","Dragón","Siniestro","Hada"];
    private string TypeChartRevision(string revision)=>_typeChartPatch is {} patch?Hash(System.Text.Encoding.UTF8.GetBytes(revision+"|"+SwordShieldTypeChart.Algorithm+"|"+Hash(patch))):revision;
    private void CopyTypeChartTo(SwordShieldProject target){target._typeChart=_typeChart;target._typeChartPatch=_typeChartPatch;target._originalChart=_originalChart;target._typeChartHistory.Clear();target._typeChartHistory.AddRange(_typeChartHistory);}
    private void ResetTypeChart(){_typeChart=_typeChartPatch=null;_typeChartHistory.Clear();}
}
