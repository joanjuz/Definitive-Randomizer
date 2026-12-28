using System.IO;
using pk3DS.Core.NX;
namespace ThreeDS.Progressive.Services.Switch;
internal sealed record SwordShieldTrainerBagOperation(string Algorithm,bool Hidden,string SourceMainSha256,string? PatchSha256,string InputRevision,string ResultRevision);
internal sealed record SwitchTrainerBagReplay(bool Hidden);
/// <summary>«Sin mochila contra entrenadores»: an IPS32 patch for exefs/main by Build ID (see <see cref="SwordShieldTrainerBag"/>).</summary>
internal sealed partial class SwordShieldProject
{
    private byte[]? _trainerBagPatch;
    private readonly List<SwordShieldTrainerBagOperation> _trainerBagHistory=new();
    internal bool TrainerBagHidden=>_trainerBagPatch is not null;
    internal bool TrainerBagSupported=>SwordShieldTrainerBag.Supports(Identity.TitleId);
    internal IReadOnlyList<SwordShieldTrainerBagOperation> TrainerBagHistory=>_trainerBagHistory.AsReadOnly();
    internal void SetTrainerBagHidden(bool hidden)=>Guarded(()=>SetTrainerBagHiddenCore(hidden));
    private void SetTrainerBagHiddenCore(bool hidden)
    {
        RequireEditable();VerifySource();
        if(hidden==TrainerBagHidden)return;
        string path=Path.Combine(Root,"exefs/main");CheckNoLinks(path);byte[] main=File.ReadAllBytes(path);string mainHash=Hash(main);
        if(_dependencies.TryGetValue("exefs/main",out var known)&&known!=mainHash)throw new IOException("exefs/main cambió desde que se abrió el proyecto.");
        byte[]? patch=hidden?SwordShieldTrainerBag.Build(Identity.TitleId,main):null;
        string before=RevisionHash;_dependencies.TryAdd("exefs/main",mainHash);_trainerBagPatch=patch;
        _trainerBagHistory.Add(new(SwordShieldTrainerBag.Algorithm,hidden,mainHash,patch is null?null:Hash(patch),before,RevisionHash));
        AppendRecipe(RecipeAction("runtime.trainer-bag",new SwitchTrainerBagReplay(hidden)));
    }
    private string TrainerBagRevision(string revision)=>TrainerBagHidden?Hash(System.Text.Encoding.UTF8.GetBytes(revision+"|"+SwordShieldTrainerBag.Algorithm)):revision;
    private void CopyTrainerBagTo(SwordShieldProject target){target._trainerBagPatch=_trainerBagPatch is null?null:(byte[])_trainerBagPatch.Clone();target._trainerBagHistory.Clear();target._trainerBagHistory.AddRange(_trainerBagHistory);}
    private void ResetTrainerBag(){_trainerBagPatch=null;_trainerBagHistory.Clear();}
}
