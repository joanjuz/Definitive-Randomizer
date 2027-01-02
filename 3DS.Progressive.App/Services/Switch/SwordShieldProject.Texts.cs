using System.IO;
using pk3DS.Core;
using pk3DS.Core.NDS;
using pk3DS.Core.NX;
namespace ThreeDS.Progressive.Services.Switch;
internal sealed record SwordShieldTextChange(int Line,string Before,string After);
internal sealed record SwordShieldTextOperation(string File,IReadOnlyList<SwordShieldTextChange> Changes,string InputRevision,string ResultRevision);
/// <summary>Lines of one message file: «Spanish/common/wazaname» and the new text of each line.</summary>
internal sealed record SwitchTextReplay(string File,IReadOnlyDictionary<int,string> Lines);
/// <summary>The texts of the game, by hand (see <see cref="SwordShieldText"/>): the files of romfs/bin/message, by language.</summary>
internal sealed partial class SwordShieldProject
{
    private const string MessageRoot="bin/message/";
    private static readonly (string Key,string Label)[] Languages=[("Spanish","Español"),("English","Inglés"),("French","Francés"),("German","Alemán"),("Italian","Italiano"),("JPN","Japonés (kana)"),("JPN_KANJI","Japonés (kanji)"),("Korean","Coreano"),("Simp_Chinese","Chino simplificado"),("Trad_Chinese","Chino tradicional")];
    private readonly List<SwordShieldTextOperation> _textHistory=new();
    internal IReadOnlyList<SwordShieldTextOperation> TextHistory=>_textHistory.AsReadOnly();
    internal IReadOnlyList<(string Key,string Label)> TextGroups=>[..Languages.Where(l=>Directory.Exists(Path.Combine(Root,"romfs",MessageRoot+l.Key)))];
    internal IReadOnlyList<GameTextBankFile> TextFiles(string language)
    {
        if(!Languages.Any(l=>l.Key==language))throw new ArgumentException("Idioma desconocido: "+language);
        var files=new List<GameTextBankFile>();
        foreach(string folder in new[]{"common","script"})
        {
            string path=Path.Combine(Root,"romfs",MessageRoot+language,folder);if(!Directory.Exists(path))continue;CheckNoLinks(path);
            foreach(string file in Directory.GetFiles(path,"*.dat").Order(StringComparer.Ordinal))
            {
                string key=language+"/"+folder+"/"+Path.GetFileNameWithoutExtension(file);
                files.Add(new(key,folder=="common"?TextTitles.Of(Path.GetFileNameWithoutExtension(file)):"Historia y diálogos",SwordShieldText.Lines(CurrentText(key))));
            }
        }
        return files;
    }
    private static string TextPath(string file)
    {
        var parts=file.Split('/');
        if(parts.Length!=3||!Languages.Any(l=>l.Key==parts[0])||parts[1] is not ("common" or "script")||parts[2].Length==0||parts[2].Any(c=>!char.IsAsciiLetterOrDigit(c)&&c is not ('_' or '-')))throw new InvalidDataException("Archivo de texto desconocido: "+file);
        return MessageRoot+file+".dat";
    }
    // Reading does not make the file part of the session: only the ones that change are.
    private byte[] CurrentText(string file)
    {
        string relative=TextPath(file);if(_gameplayDraft.TryGetValue(relative,out var draft))return draft;if(_gameplayOriginal.TryGetValue(relative,out var original))return original;
        string path=Path.Combine(Root,"romfs",relative);CheckNoLinks(path);return File.Exists(path)?File.ReadAllBytes(path):throw new InvalidDataException("El juego no tiene ese archivo de texto: "+file);
    }
    internal int ChangeText(string file,IReadOnlyDictionary<int,string> lines){int changed=0;Guarded(()=>changed=ChangeTextCore(file,lines));return changed;}
    private int ChangeTextCore(string file,IReadOnlyDictionary<int,string> lines)
    {
        RequireEditable();VerifySource();string path=TextPath(file);
        var now=SwordShieldText.Lines(CurrentText(file));if(lines.Keys.Any(l=>l<0||l>=now.Count))throw new InvalidDataException(file+": línea fuera del archivo.");
        var changes=lines.Where(p=>now[p.Key]!=p.Value).OrderBy(p=>p.Key).Select(p=>new SwordShieldTextChange(p.Key,now[p.Key],p.Value)).ToArray();if(changes.Length==0)return 0;
        byte[] made=SwordShieldText.Replace(LoadGameplay(path),changes.ToDictionary(c=>c.Line,c=>c.After));string before=RevisionHash;
        // A line written back as it was has the bytes of the game again.
        if(made.AsSpan().SequenceEqual(_gameplayOriginal[path]))_gameplayDraft.Remove(path);else _gameplayDraft[path]=made;
        _textHistory.Add(new(file,changes,before,RevisionHash));AppendRecipe(RecipeAction("text.manual",new SwitchTextReplay(file,changes.ToDictionary(c=>c.Line,c=>c.After))));return changes.Length;
    }
    private int TextNetChanges()=>_textHistory.SelectMany(h=>h.Changes.Select(c=>(h.File,c.Line,c.Before,c.After))).GroupBy(c=>(c.File,c.Line)).Count(g=>g.First().Before!=g.Last().After);
}
