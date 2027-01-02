using System.IO;
using System.Security.Cryptography;
using pk3DS.Core;
using pk3DS.Core.CTR;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// The two rule changes of <see cref="GameCodeTweaksService"/> that are texts (<see cref="SecretNames"/>), in every language the project has: the question of the
/// Ability Capsule, which goes on and off, and the dialogues of the trades, which lose a name and only get it back by undoing the operation.
/// </summary>
internal sealed class GameSecretTexts
{
    internal const string Ability="SecretAbility",Trades="SecretTrades",OneWay="Para que los diálogos vuelvan a decir qué Pokémon recibes, deshaz el cambio en el Historial.";
    internal static bool IsText(string key)=>key is Ability or Trades;
    private sealed record Archive(int Language,string Path,GARCReference Reference,byte[] Bytes,byte[] Hash){internal byte[][] Files=>_files??=new GARC.MemGARC(Bytes).Files;private byte[][]? _files;}
    private readonly string _family;private readonly List<Archive> _texts=[],_stories=[];
    internal GameSecretTexts(GameProjectSession project,string family)
    {
        _family=family;
        foreach(var (bank,list) in new[]{("gametext",_texts),("storytext",_stories)})
            foreach(var (language,path,reference) in Places(project,family,bank))
                if(File.Exists(path)&&File.ReadAllBytes(path) is {Length:>0} bytes)list.Add(new(language,path,reference,bytes,SHA256.HashData(bytes)));
    }
    private static IEnumerable<(int Language,string Path,GARCReference Reference)> Places(GameProjectSession project,string family,string bank)
    {
        var first=project.GameConfiguration.GetGARCReference(bank);
        return Enumerable.Range(0,SecretNames.Languages(family)).Select(l=>{var r=first.GetRelativeGARC(l,bank);return (l,Path.Combine(project.GameConfiguration.RomFS,r.Reference),r);});
    }
    /// <summary>The archives that these changes read or write.</summary>
    internal static IEnumerable<string> Paths(GameProjectSession project,string family)=>new[]{"gametext","storytext"}.SelectMany(b=>Places(project,family,b)).Select(p=>p.Path).Where(File.Exists);

    private byte[]? Entry(Archive archive,int file)=>file<archive.Files.Length?archive.Files[file]:null;
    private bool? Kept(Archive text)
    {
        try{return Entry(text,SecretNames.AbilityFile(_family)) is {} file?SecretNames.AbilityKept(_family,text.Language,file):null;}
        catch(InvalidDataException){return null;}
    }
    /// <summary>The dialogue files of a language that still say a name, without it.</summary>
    private Dictionary<int,byte[]> Named(Archive story)
    {
        var made=new Dictionary<int,byte[]>();
        if(_texts.Find(t=>t.Language==story.Language) is not {} text||Entry(text,SecretNames.NamesFile(_family)) is not {} names)return made;
        foreach(int id in SecretNames.TradeFiles(_family))
            try{if(Entry(story,id) is {} file&&SecretNames.Trades(_family,story.Language,id,file,names) is var next&&!ReferenceEquals(next,file))made[id]=next;}
            catch(Exception e)when(e is InvalidDataException or ArgumentOutOfRangeException){/* Another tool wrote that file in its own way: it stays. */}
        return made;
    }
    /// <summary>What is on now (1), and why one of them cannot be changed.</summary>
    internal (Dictionary<string,int> Now,Dictionary<string,string> Blocked) State()
    {
        var now=new Dictionary<string,int>(StringComparer.Ordinal);var blocked=new Dictionary<string,string>(StringComparer.Ordinal);
        bool?[] kept=[.._texts.Select(Kept).Where(k=>k is not null)];now[Ability]=kept.Length>0&&kept.All(k=>k==true)?1:0;
        if(kept.Length==0)blocked[Ability]="La pregunta de la Cápsula Habilidad no es la del juego, o faltan los textos.";
        now[Trades]=_stories.Count>0&&_texts.Count>0&&_stories.All(s=>Named(s).Count==0)?1:0;
        if(_stories.Count==0||_texts.Count==0)blocked[Trades]="Faltan los diálogos del juego.";
        return (now,blocked);
    }
    /// <summary>The archives with the changes asked for, and the ones that were only read.</summary>
    internal (List<FileChange> Files,List<(string Path,byte[] Hash)> Read) Change(bool? ability,bool trades)
    {
        var files=new List<FileChange>();var read=new List<(string,byte[])>();
        void Write(Archive archive,Dictionary<int,byte[]> made)
        {
            if(made.Count==0){read.Add((archive.Path,archive.Hash));return;}
            var records=(byte[][])archive.Files.Clone();foreach(var (id,bytes) in made)records[id]=bytes;
            files.Add(new(archive.Path,archive.Bytes,GarcTransaction.Build(archive.Bytes,archive.Reference,records,preserveRecordSize:false)));
        }
        foreach(var text in _texts)
            Write(text,ability is {} keep&&Kept(text) is {} now&&now!=keep?new(){[SecretNames.AbilityFile(_family)]=SecretNames.KeepAbility(_family,text.Language,text.Files[SecretNames.AbilityFile(_family)],keep)}:[]);
        if(trades)foreach(var story in _stories)Write(story,Named(story));
        return (files,read);
    }
}
