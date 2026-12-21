using System.IO;
using pk3DS.Core.NX;
namespace ThreeDS.Progressive.Services.Switch;
internal sealed record SwordShieldAffectionOperation(string Algorithm,bool Removed,string SourceMainSha256,string? PatchSha256,string InputRevision,string ResultRevision);
internal sealed record SwitchAffectionReplay(bool Removed);
/// <summary>«Quitar la mecánica de afecto»: an IPS32 patch for exefs/main by Build ID (see <see cref="SwordShieldAffection"/>).</summary>
internal sealed partial class SwordShieldProject
{
    internal const string AffectionPatchFolder="DefinitiveRandomizer-afecto";
    private byte[]? _affectionPatch;
    private readonly List<SwordShieldAffectionOperation> _affectionHistory=new();
    internal bool AffectionRemoved=>_affectionPatch is not null;
    internal bool AffectionSupported=>SwordShieldAffection.Supports(Identity.TitleId);
    internal IReadOnlyList<SwordShieldAffectionOperation> AffectionHistory=>_affectionHistory.AsReadOnly();
    internal void SetAffectionRemoved(bool removed)=>Guarded(()=>SetAffectionRemovedCore(removed));
    private void SetAffectionRemovedCore(bool removed)
    {
        RequireEditable();VerifySource();
        if(removed==AffectionRemoved)return;
        string path=Path.Combine(Root,"exefs/main");CheckNoLinks(path);byte[] main=File.ReadAllBytes(path);string mainHash=Hash(main);
        if(_dependencies.TryGetValue("exefs/main",out var known)&&known!=mainHash)throw new IOException("exefs/main cambió desde que se abrió el proyecto.");
        byte[]? patch=removed?SwordShieldAffection.Build(Identity.TitleId,main):null;
        string before=RevisionHash;_dependencies.TryAdd("exefs/main",mainHash);_affectionPatch=patch;
        _affectionHistory.Add(new(SwordShieldAffection.Algorithm,removed,mainHash,patch is null?null:Hash(patch),before,RevisionHash));
        AppendRecipe(RecipeAction("runtime.affection",new SwitchAffectionReplay(removed)));
    }
    private string AffectionRevision(string revision)=>AffectionRemoved?Hash(System.Text.Encoding.UTF8.GetBytes(revision+"|"+SwordShieldAffection.Algorithm)):revision;
    // Ryujinx reads IPS patches from the mod's exefs folder; Atmosphère from atmosphere/exefs_patches/<name>/.
    private string AffectionExportPath(SwitchModLayout layout)=>layout==SwitchModLayout.Ryujinx?"exefs/"+SwordShieldAffection.FileName(Identity.TitleId):$"atmosphere/exefs_patches/{AffectionPatchFolder}/{SwordShieldAffection.FileName(Identity.TitleId)}";
    private void ExportAffection(string stage,SwitchModLayout layout)
    {
        if(_affectionPatch is not {} patch)return;
        string path=Path.Combine(stage,AffectionExportPath(layout));Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllBytes(path,patch);
        if(!File.ReadAllBytes(path).AsSpan().SequenceEqual(patch))throw new IOException("Falló la reapertura del parche de afecto.");
    }
    private void CopyAffectionTo(SwordShieldProject target){target._affectionPatch=_affectionPatch is null?null:(byte[])_affectionPatch.Clone();target._affectionHistory.Clear();target._affectionHistory.AddRange(_affectionHistory);}
    private void ResetAffection(){_affectionPatch=null;_affectionHistory.Clear();}
}
