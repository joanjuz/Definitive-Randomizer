using System.IO;
using System.Text.Json.Serialization;
using pk3DS.Core.NX;
namespace ThreeDS.Progressive.Services.Switch;
internal sealed record SwordShieldTutorChange(int Tutor,int Before,int After);
internal sealed record SwordShieldTutorOperation(string Algorithm,uint? Seed,IReadOnlyList<SwordShieldTutorChange> Changes,string SourceMainSha256,string? PatchSha256,string InputRevision,string ResultRevision);
/// <summary>«tutors.random»: the rules and the seed of a draw.</summary>
internal sealed record SwitchTutorRandomReplay
{
    public bool Type {get;init;}=true;
    public bool Armor {get;init;}=true;
    public int GoodPercent {get;init;}
    public bool NoBroken {get;init;}
    public uint Seed {get;init;}
}
/// <summary>«tutors.manual»: tutor (0–7 of a type, 8–25 of the Isle of Armor) → move.</summary>
internal sealed record SwitchTutorManualReplay(IReadOnlyDictionary<int,int> Moves);
/// <summary>The moves of the tutors: an IPS32 patch for exefs/main and the scripts of the type tutors (see <see cref="SwordShieldTutors"/>).</summary>
internal sealed partial class SwordShieldProject
{
    private int[]? _tutors;
    private byte[]? _tutorPatch;
    private readonly List<SwordShieldTutorOperation> _tutorHistory=new();
    internal bool TutorsChanged=>_tutorPatch is not null;
    internal IReadOnlyList<SwordShieldTutorOperation> TutorHistory=>_tutorHistory.AsReadOnly();
    private static int[] GameTutors()=>[..SwordShieldMachines.TypeTutorMoves,..SwordShieldMachines.ArmorTutorMoves];
    internal IReadOnlyList<int> TutorMoves()=>_tutors??GameTutors();
    /// <summary>Why the tutors of this extraction cannot change, or null.</summary>
    internal string? TutorsProblem()
    {
        try{_=SwordShieldTutors.Build(Identity.TitleId,Main(),GameTutors());foreach(string script in SwordShieldTutors.Scripts)_=SwordShieldTutors.ReplaceScript(script,TutorScript(script),GameTutors());return null;}
        catch(Exception e) when(e is IOException or InvalidDataException or NotSupportedException or UnauthorizedAccessException){return e.Message;}
    }
    // Reading does not make the script part of the session.
    private byte[] TutorScript(string name)
    {string relative=SwordShieldTutors.ScriptFolder+name;if(_gameplayOriginal.TryGetValue(relative,out var known))return known;string path=Path.Combine(Root,"romfs",relative);CheckNoLinks(path);return File.ReadAllBytes(path);}
    internal int ChangeTutors(IReadOnlyDictionary<int,int> moves){int n=0;Guarded(()=>n=SetTutors(moves,null));return n;}
    internal int RandomizeTutors(SwitchTutorRandomReplay options){int n=0;Guarded(()=>n=RandomizeTutorsCore(options));return n;}
    private int RandomizeTutorsCore(SwitchTutorRandomReplay options)
    {
        RequireEditable();VerifySource();bool Wanted(int i)=>i<SwordShieldTutors.TypeCount?options.Type:options.Armor;
        var now=TutorMoves();int[] all=[..Enumerable.Range(0,SwordShieldTutors.Count)],drawn=[..all.Where(Wanted)];if(drawn.Length==0)throw new InvalidDataException("Elige qué tutores cambian.");
        var moves=SwordShieldMoveLists.Draw([..drawn.Select(i=>"tutor/"+i)],all.Where(i=>!Wanted(i)).Select(i=>now[i]).Concat(ReadData(SwordShieldDataSection.MoveLists).Select(c=>c.Value)),LoadData(SwordShieldDataSection.Moves),_draft,options.GoodPercent,options.NoBroken,(key,n)=>SwordShieldGameplay.Pick(options.Seed,key,n));
        return SetTutors(drawn.Zip(moves).ToDictionary(p=>p.First,p=>p.Second),options);
    }
    private int SetTutors(IReadOnlyDictionary<int,int> moves,SwitchTutorRandomReplay? random)
    {
        RequireEditable();VerifySource();var before=TutorMoves();
        if(moves.Keys.Any(i=>i is <0 or >=SwordShieldTutors.Count))throw new InvalidDataException("Tutor desconocido.");
        var usable=UsableMoves().ToHashSet();if(moves.FirstOrDefault(p=>p.Value!=before[p.Key]&&!usable.Contains(p.Value)) is {Value:not 0} bad)throw new InvalidDataException(MoveName(bad.Value)+" no se puede usar en este juego.");
        var changes=moves.Where(p=>before[p.Key]!=p.Value).OrderBy(p=>p.Key).Select(p=>new SwordShieldTutorChange(p.Key,before[p.Key],p.Value)).ToArray();if(changes.Length==0)return 0;
        int[] after=[..before];foreach(var c in changes)after[c.Tutor]=c.After;
        // A menu with the same move twice would offer it twice.
        foreach(var list in new[]{after[..SwordShieldTutors.TypeCount],after[SwordShieldTutors.TypeCount..]})if(list.GroupBy(m=>m).FirstOrDefault(g=>g.Count()>1) is {} twice)throw new InvalidDataException(MoveName(twice.Key)+" está en dos tutores del mismo grupo.");
        byte[] main=Main();string hash=Hash(main);bool same=after.SequenceEqual(GameTutors());byte[]? patch=same?null:SwordShieldTutors.Build(Identity.TitleId,main,after);
        var scripts=SwordShieldTutors.Scripts.ToDictionary(s=>SwordShieldTutors.ScriptFolder+s,s=>SwordShieldTutors.ReplaceScript(s,TutorScript(s),after));
        string input=RevisionHash;
        foreach(var (path,made) in scripts){_=LoadGameplay(path);if(made.AsSpan().SequenceEqual(_gameplayOriginal[path]))_gameplayDraft.Remove(path);else _gameplayDraft[path]=made;}
        _dependencies.TryAdd("exefs/main",hash);_tutors=same?null:after;_tutorPatch=patch;
        _tutorHistory.Add(new(SwordShieldTutors.Algorithm,random?.Seed,changes,hash,patch is null?null:Hash(patch),input,RevisionHash));
        AppendRecipe(random is null?RecipeAction("tutors.manual",new SwitchTutorManualReplay(changes.ToDictionary(c=>c.Tutor,c=>c.After))):RecipeAction("tutors.random",random));return changes.Length;
    }
    private string TutorRevision(string revision)=>_tutors is {} moves?Hash(System.Text.Encoding.UTF8.GetBytes(revision+"|"+SwordShieldTutors.Algorithm+"|"+string.Join(",",moves))):revision;
    private void CopyTutorsTo(SwordShieldProject target){target._tutors=_tutors?.ToArray();target._tutorPatch=_tutorPatch;target._tutorHistory.Clear();target._tutorHistory.AddRange(_tutorHistory);}
    private void ResetTutors(){_tutors=null;_tutorPatch=null;_tutorHistory.Clear();}

    // ---- TMs and TRs: the text of the item says what its move does -----------------------------------------------------------

    /// <summary>The files with the description of each changed TM and TR, in every language of the extraction.</summary>
    private SwordShieldDataResult WithMachineTexts(SwordShieldDataResult result)
    {
        var changed=result.Changes.Where(c=>c.Resource==SwordShieldDataEditor.ItemPath).ToArray();if(changed.Length==0)return result;
        byte[] items=result.Files()[SwordShieldDataEditor.ItemPath],original=_gameplayOriginal[SwordShieldDataEditor.ItemPath];var files=result.Files().ToDictionary(p=>p.Key,p=>p.Value);
        var before=result.Changes.Select(c=>c.Location).ToHashSet();var rows=SwordShieldDataEditor.Read(SwordShieldDataSection.MoveLists,new Dictionary<string,byte[]>{[SwordShieldDataEditor.ItemPath]=items},_draft).Where(c=>before.Contains(c.Location)).ToArray();
        foreach(var (language,_) in TextGroups)
        {
            string info=language+"/common/iteminfo",moveInfo=language+"/common/wazainfo";
            if(new[]{info,moveInfo}.Any(f=>!File.Exists(Path.Combine(Root,"romfs",TextPath(f)))))continue;
            string path=TextPath(info);byte[] now=LoadGameplay(path);var moves=SwordShieldText.Lines(CurrentText(moveInfo));var asInGame=SwordShieldText.Lines(_gameplayOriginal[path]);var lines=new Dictionary<int,string>();
            foreach(var row in rows)
            {
                int item=SwordShieldMoveLists.Item(row.Entry,row.Slot);if(item>=asInGame.Count||row.Value>=moves.Count)continue;
                lines[item]=SwordShieldMoveLists.Read(original,row.Entry)[row.Slot]==row.Value?asInGame[item]:moves[row.Value];
            }
            var made=SwordShieldText.Replace(now,lines);if(!made.AsSpan().SequenceEqual(now))files[path]=made;
        }
        return result.With(files);
    }
}
