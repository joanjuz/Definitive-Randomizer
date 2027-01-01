using System.IO;
using System.Text.Json;
using pk3DS.Core.NX;
namespace ThreeDS.Progressive.Services.Switch;
internal sealed record SwordShieldCodeTweaksOperation(string Algorithm,SwitchCodeTweaks Before,SwitchCodeTweaks After,string SourceMainSha256,string? PatchSha256,string InputRevision,string ResultRevision);
/// <summary>The small changes of the program: an IPS32 patch for exefs/main and the script of the nurse (see <see cref="SwordShieldCodeTweaks"/>). Each operation says the whole state, so it also takes changes off.</summary>
internal sealed partial class SwordShieldProject
{
    private SwitchCodeTweaks _codeTweaks=new();
    private byte[]? _codeTweaksPatch;
    private readonly List<SwordShieldCodeTweaksOperation> _codeTweaksHistory=new();
    internal SwitchCodeTweaks CodeTweaks=>_codeTweaks;
    internal bool CodeTweaked=>_codeTweaks!=new SwitchCodeTweaks();
    internal IReadOnlyList<SwordShieldCodeTweaksOperation> CodeTweaksHistory=>_codeTweaksHistory.AsReadOnly();
    internal bool SetCodeTweaks(SwitchCodeTweaks wanted){bool changed=false;Guarded(()=>changed=SetCodeTweaksCore(wanted));return changed;}
    private bool SetCodeTweaksCore(SwitchCodeTweaks wanted)
    {
        RequireEditable();VerifySource();if(wanted==_codeTweaks)return false;
        byte[] main=Main();string hash=Hash(main);byte[]? patch=SwordShieldCodeTweaks.Build(Identity.TitleId,main,wanted);
        const string nurse=SwordShieldCodeTweaks.NurseScript;byte[]? script=null;
        if(wanted.QuickCenter!=_codeTweaks.QuickCenter){byte[] now=LoadGameplay(nurse);script=wanted.QuickCenter?SwordShieldCodeTweaks.QuickNurse(now):_gameplayOriginal[nurse];}
        string input=RevisionHash;var before=_codeTweaks;
        if(script is not null){if(wanted.QuickCenter)_gameplayDraft[nurse]=script;else _gameplayDraft.Remove(nurse);}
        _dependencies.TryAdd("exefs/main",hash);_codeTweaks=wanted;_codeTweaksPatch=patch;
        _codeTweaksHistory.Add(new(SwordShieldCodeTweaks.Algorithm,before,wanted,hash,patch is null?null:Hash(patch),input,RevisionHash));
        AppendRecipe(RecipeAction("runtime.code-tweaks",wanted));return true;
    }
    private string CodeTweaksRevision(string revision)=>CodeTweaked?Hash(System.Text.Encoding.UTF8.GetBytes(revision+"|"+SwordShieldCodeTweaks.Algorithm+"|"+JsonSerializer.Serialize(_codeTweaks))):revision;
    private void CopyCodeTweaksTo(SwordShieldProject target){target._codeTweaks=_codeTweaks;target._codeTweaksPatch=_codeTweaksPatch;target._codeTweaksHistory.Clear();target._codeTweaksHistory.AddRange(_codeTweaksHistory);}
    /// <summary>Whether a trainer has several teams, in this project or in the files it was opened from.</summary>
    internal bool HasSeveralTeams=>ExtraTeams().Any()||(_trainerPaths??(Path.Combine(Root,"romfs/bin/trainer/trainer_poke") is var teams&&Directory.Exists(teams)?Directory.EnumerateFiles(teams,"*.bin"):[])).Any(p=>SwordShieldTeams.IsExtra(p.Replace('\\','/')));
    private IEnumerable<string> ExtraTeams()=>_gameplayDraft.Where(p=>p.Value.Length>0&&SwordShieldTeams.IsExtra(p.Key)).Select(p=>p.Key);
    // The routine that takes one of the teams goes with them.
    private byte[]? CodePatch()=>HasSeveralTeams||HasReminderLevels?SwordShieldCodeTweaks.Build(Identity.TitleId,Main(),_codeTweaks with{SeveralTeams=HasSeveralTeams,ReminderLevels=HasReminderLevels}):_codeTweaksPatch;
    /// <summary>Whether a list has moves that only the reminder offers, which the program has to read.</summary>
    internal bool HasReminderLevels
    {get{string path=Path.Combine(Root,"romfs",SwordShieldDataEditor.LearnPath);if(!_gameplayDraft.TryGetValue(SwordShieldDataEditor.LearnPath,out var learn)){if(!File.Exists(path))return false;CheckNoLinks(path);learn=File.ReadAllBytes(path);}return SwordShieldLearnsets.HasReminderLevels(learn);}}
    /// <summary>What a file was before this project: nothing, for the teams the game does not have.</summary>
    private byte[] Before(string path)=>_gameplayOriginal.TryGetValue(path,out var data)?data:SwordShieldTeams.IsExtra(path)?[]:throw new KeyNotFoundException("Recurso sin original: "+path);
    private void ResetCodeTweaks(){_codeTweaks=new();_codeTweaksPatch=null;_codeTweaksHistory.Clear();}
}
