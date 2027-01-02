using System.IO;
using pk3DS.Core.NX;
namespace ThreeDS.Progressive.Services.Switch;
internal sealed record SwordShieldTradeAnyOperation(string Algorithm,bool Enabled,string SourceMainSha256,string? PatchSha256,string InputRevision,string ResultRevision);
internal sealed record SwitchTradeAnyReplay(bool Enabled);
/// <summary>«Aceptar cualquier Pokémon en los intercambios»: wildcards in field_trade.bin, applied at export over the final file, plus an ExeFS patch that keeps eggs out (see <see cref="SwordShieldTradeAnyMon"/>).</summary>
internal sealed partial class SwordShieldProject
{
    internal const string ExeFsPatchFolder="DefinitiveRandomizer";
    private byte[]? _tradeAnyPatch;
    private readonly List<SwordShieldTradeAnyOperation> _tradeAnyHistory=new();
    internal bool TradesAcceptAny=>_tradeAnyPatch is not null;
    internal bool TradeAnySupported=>SwordShieldTradeAnyMon.Supports(Identity.TitleId);
    internal IReadOnlyList<SwordShieldTradeAnyOperation> TradeAnyHistory=>_tradeAnyHistory.AsReadOnly();
    internal void SetTradesAcceptAny(bool enabled)=>Guarded(()=>SetTradesAcceptAnyCore(enabled));
    private void SetTradesAcceptAnyCore(bool enabled)
    {
        RequireEditable();VerifySource();
        if(enabled==TradesAcceptAny)return;
        string path=Path.Combine(Root,"exefs/main");CheckNoLinks(path);byte[] main=File.ReadAllBytes(path);string mainHash=Hash(main);
        if(_dependencies.TryGetValue("exefs/main",out var known)&&known!=mainHash)throw new IOException("exefs/main cambió desde que se abrió el proyecto.");
        byte[]? patch=null;
        if(enabled){patch=SwordShieldTradeAnyMon.Build(Identity.TitleId,main);_=SwordShieldTradeAnyMon.AcceptAny(CurrentTradeFile());}
        string before=RevisionHash;_dependencies.TryAdd("exefs/main",mainHash);_tradeAnyPatch=patch;
        _tradeAnyHistory.Add(new(SwordShieldTradeAnyMon.Algorithm,enabled,mainHash,patch is null?null:Hash(patch),before,RevisionHash));
        AppendRecipe(RecipeAction("runtime.trade-any",new SwitchTradeAnyReplay(enabled)));
    }
    private byte[] CurrentTradeFile()
    {
        if(_gameplayDraft.TryGetValue(SwordShieldTradeAnyMon.Path,out var edited))return edited;
        string path=Path.Combine(Root,"romfs",SwordShieldTradeAnyMon.Path);CheckNoLinks(path);return File.ReadAllBytes(path);
    }
    private string TradeAnyRevision(string revision)=>TradesAcceptAny?Hash(System.Text.Encoding.UTF8.GetBytes(revision+"|"+SwordShieldTradeAnyMon.Algorithm)):revision;
    private bool HasExeFsPatch=>AffectionRemoved||TrainerBagHidden||TradesAcceptAny||TypeChartChanged||TutorsChanged||_codeTweaksPatch is not null||HasSeveralTeams||HasReminderLevels;
    private byte[] ExeFsPatch()=>SwordShieldExeFs.Combine(new[]{_affectionPatch,_tradeAnyPatch,_trainerBagPatch,_typeChartPatch,_tutorPatch,CodePatch()}.OfType<byte[]>());
    // Ryujinx reads one <BuildId>.ips from the mod's exefs folder; Atmosphère, from atmosphere/exefs_patches/<name>/.
    private string ExeFsPatchPath(SwitchModLayout layout)=>layout==SwitchModLayout.Ryujinx?"exefs/"+SwordShieldExeFs.FileName(Identity.TitleId):$"atmosphere/exefs_patches/{ExeFsPatchFolder}/{SwordShieldExeFs.FileName(Identity.TitleId)}";
    private void ExportExeFsPatches(string stage,SwitchModLayout layout)
    {
        if(TradesAcceptAny)
        {
            byte[] trade=SwordShieldTradeAnyMon.AcceptAny(CurrentTradeFile());
            string root=layout==SwitchModLayout.Ryujinx?stage:Path.Combine(stage,"atmosphere/contents",Identity.TitleId);
            string romfs=Path.Combine(root,"romfs",SwordShieldTradeAnyMon.Path);Directory.CreateDirectory(Path.GetDirectoryName(romfs)!);File.WriteAllBytes(romfs,trade);
            if(!File.ReadAllBytes(romfs).AsSpan().SequenceEqual(trade))throw new IOException("Falló la reapertura de "+SwordShieldTradeAnyMon.Path);
        }
        if(!HasExeFsPatch)return;
        byte[] patch=ExeFsPatch();string path=Path.Combine(stage,ExeFsPatchPath(layout));Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllBytes(path,patch);
        if(!File.ReadAllBytes(path).AsSpan().SequenceEqual(patch))throw new IOException("Falló la reapertura del parche del ejecutable.");
    }
    private IEnumerable<object> ExeFsResources()
    {
        if(TradesAcceptAny){string path=Path.Combine(Root,"romfs",SwordShieldTradeAnyMon.Path);yield return new{Resource="romfs/"+SwordShieldTradeAnyMon.Path,SourceSha256=Hash(File.ReadAllBytes(path)),ResultSha256=Hash(SwordShieldTradeAnyMon.AcceptAny(CurrentTradeFile()))};}
        if(HasExeFsPatch)yield return new{Resource="exefs/"+SwordShieldExeFs.FileName(Identity.TitleId),SourceSha256=_dependencies["exefs/main"],ResultSha256=Hash(ExeFsPatch())};
    }
    private void CopyTradeAnyTo(SwordShieldProject target){target._tradeAnyPatch=_tradeAnyPatch is null?null:(byte[])_tradeAnyPatch.Clone();target._tradeAnyHistory.Clear();target._tradeAnyHistory.AddRange(_tradeAnyHistory);}
    private void ResetTradeAny(){_tradeAnyPatch=null;_tradeAnyHistory.Clear();}
}
