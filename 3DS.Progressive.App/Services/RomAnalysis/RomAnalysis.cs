using System.IO;
using pk3DS.Core.CTR;

namespace ThreeDS.Progressive.Services.RomAnalysis;

/// <summary>What a file of the analysed ROM is worth to a faithful copy.</summary>
internal enum AnalysisFileState
{
    /// <summary>The copy leaves the same content.</summary>
    Same,
    /// <summary>The copy leaves part of it; the rest has no editor or no valid value.</summary>
    Partial,
    /// <summary>No editor of the analysis reads it: it is reported and never included.</summary>
    NotIncluded,
}
/// <param name="Path">Relative path, always as <c>RomFS/…</c> or <c>ExeFS/…</c>.</param>
internal sealed record AnalysisFile(string Path,AnalysisFileState State,string What,string Detail);

/// <summary>The differences of one table.</summary>
internal sealed record AnalysisTableResult(AnalysisTable Table,AnalysisValues Clean,AnalysisValues Target,AnalysisValues Changes,IReadOnlyList<string> Excluded,string? Problem)
{
    internal int Records=>Changes.Records.Count;
    internal bool Changed=>Records>0||Excluded.Count>0||Problem is not null;
}
internal sealed record RomAnalysisReport(string Game,string GameName,string CleanRoot,string TargetRoot,bool DeclaredClean,
    IReadOnlyList<AnalysisTableResult> Tables,IReadOnlyList<AnalysisFile> Files,IReadOnlyList<string> Notes)
{
    internal string Family=>CleanReference.FamilyOfGame(Game);
    /// <summary>Both copies carry the same enlarged tables: the profile asks for them.</summary>
    internal bool Expanded {get;init;}
    internal bool HasChanges=>Tables.Any(t=>t.Records>0);
    /// <summary>True when the copy leaves every file of the ROM with the same content.</summary>
    internal bool Complete=>Files.All(f=>f.State==AnalysisFileState.Same)&&Tables.All(t=>t.Problem is null&&t.Excluded.Count==0);
}

/// <summary>
/// Compares a finished ROM with the clean game, table by table, and says what a profile can and cannot carry. Both extractions are only
/// read; the check of the copy runs on a private temporary folder.
/// </summary>
internal static class RomAnalyzer
{
    /// <param name="filesToo">False compares the tables only, without the check of every file.</param>
    /// <param name="declaredClean">The user says <paramref name="clean"/> is clean although its fingerprints are unknown.</param>
    internal static RomAnalysisReport Run(GameProjectSession clean,GameProjectSession target,bool declaredClean=false,Action<string>? progress=null,CancellationToken token=default,bool filesToo=true)
    {
        if(CleanReference.FamilyOf(clean) is not {} family||CleanReference.FamilyOf(target) is not {} other)throw new NotSupportedException("El análisis de ROM solo admite los juegos de Nintendo 3DS de sexta y séptima generación.");
        if(family!=other)throw new InvalidDataException("La ROM es de "+CleanReference.TextOf(other)+" y la base limpia, de "+CleanReference.TextOf(family)+". Usa la base del mismo juego.");
        var (limits,mine)=(clean.GameConfiguration.Limits,target.GameConfiguration.Limits);
        if((limits.Expanded||mine.Expanded)&&(limits.Expanded,limits.Species,limits.Move,limits.Item)!=(mine.Expanded,mine.Species,mine.Move,mine.Item))
            throw new InvalidDataException("Las dos copias no llevan la misma ampliación. Para analizar un juego con USUM Expansion usa como base ese mismo mod sin randomizar, de la misma versión.");
        var check=CleanReference.Check(clean,token);
        if(check.State==CleanState.Modified||check.State==CleanState.Unknown&&!declaredClean)
            throw new InvalidDataException(check.State==CleanState.Modified?"La base no está limpia: cambian "+string.Join(", ",check.Changed)+".":"No se reconoce la base como un juego limpio.");
        string? game=CleanReference.GameOf(target);
        if(check.Game is not null&&game is not null&&check.Game!=game)
            throw new InvalidDataException("La ROM es "+CleanReference.Names[game]+" y la base limpia es "+check.GameName+". Usa la base del mismo juego.");
        game??=check.Game??throw new InvalidDataException("No se pudo saber si la ROM es "+CleanReference.TextOf(family)+".");
        var notes=new List<string>();
        if(CleanReference.GameOf(target) is null)notes.Add("La ROM no identifica su título; se compara con "+check.GameName+".");
        bool updated=CleanReference.HasUpdate(target)&&!CleanReference.HasUpdate(clean);
        if(updated)notes.Add("La ROM lleva una actualización oficial del juego: su código y sus módulos son de otra versión. El perfil copia los datos, no la actualización.");
        var tables=new List<AnalysisTableResult>();
        foreach(var table in AnalysisTable.For(clean))
        {
            token.ThrowIfCancellationRequested();progress?.Invoke("Comparando: "+table.Title);
            tables.Add(Compare(table,clean,target));
        }
        progress?.Invoke("Comparando el resto de archivos…");
        IReadOnlyList<AnalysisFile> files=filesToo?Files(clean,target,tables,progress,token):[];
        return new(game,CleanReference.Names[game],clean.ProjectRoot,target.ProjectRoot,declaredClean&&!check.IsClean,tables,files,notes){Expanded=limits.Expanded};
    }

    private static bool Expected(Exception e)=>e is InvalidDataException or ArgumentException or InvalidOperationException or NotSupportedException or IOException or IndexOutOfRangeException or OverflowException or FormatException;

    private static AnalysisTableResult Compare(AnalysisTable table,GameProjectSession clean,GameProjectSession target)
    {
        var changes=new AnalysisValues();var excluded=new List<string>();AnalysisValues original,found;
        try{original=table.Read(clean);}
        catch(Exception e)when(Expected(e)){return new(table,new(),new(),changes,excluded,"No se pudo leer en el juego limpio: "+e.Message);}
        try{found=table.Read(target);}
        catch(Exception e)when(Expected(e)){return new(table,original,new(),changes,excluded,"No se pudo leer en la ROM: "+e.Message);}
        foreach(var (id,fields) in found.Records)
        {
            if(!original.Records.TryGetValue(id,out var before))
            {
                excluded.Add((table.NameOf(target,id) is {Length:>0} added?added:"Registro "+id)+(original.Unreadable.ContainsKey(id)?": no se puede leer en el juego limpio.":": lo añade la ROM y el juego limpio no lo tiene."));
                continue;
            }
            if(!before.Keys.SequenceEqual(fields.Keys)){excluded.Add(table.NameOf(clean,id)+": tiene otra estructura ("+before.Count+" → "+fields.Count+" campos).");continue;}
            var changed=new SortedDictionary<string,string>(fields.Where(f=>before[f.Key]!=f.Value).ToDictionary(),StringComparer.Ordinal);
            table.Trim(id,fields,changed);
            if(changed.Count>0)changes.Records[id]=changed;
        }
        foreach(var (id,why) in found.Unreadable)if(!original.Unreadable.ContainsKey(id))excluded.Add(table.NameOf(clean,id)+": "+why);
        foreach(int id in original.Records.Keys.Where(id=>!found.Records.ContainsKey(id)&&!found.Unreadable.ContainsKey(id)))excluded.Add(table.NameOf(clean,id)+": falta en la ROM.");
        // What the editor would refuse is left out record by record, with its reason: the rest still travels.
        foreach(var (id,why) in Refused(table,clean,changes))
        {
            string name=table.NameOf(clean,id) is {Length:>0} text?text:"#"+id;var kept=Accepted(table,clean,id,changes.Records[id]);int all=changes.Records[id].Count;
            if(kept.Count>0)changes.Records[id]=kept;else changes.Records.Remove(id);
            excluded.Add(name+": "+(kept.Count>0?(all-kept.Count)+" de "+all+" valores sin incluir. ":"")+why);
        }
        return new(table,original,found,changes,excluded,null);
    }
    private static Dictionary<int,string> Refused(AnalysisTable table,GameProjectSession clean,AnalysisValues changes)
    {
        var refused=new Dictionary<int,string>();
        void Try(int[] ids)
        {
            if(ids.Length==0)return;
            var part=new AnalysisValues();foreach(int id in ids)part.Records[id]=changes.Records[id];
            try{_=table.Prepare(clean,part);}
            catch(Exception e)when(Expected(e))
            {
                if(ids.Length==1){refused[ids[0]]=e.Message;return;}
                Try(ids[..(ids.Length/2)]);Try(ids[(ids.Length/2)..]);
            }
        }
        Try(changes.Records.Keys.ToArray());
        return refused;
    }

    /// <summary>The fields of a refused record that the editor does accept together; none when it only accepts them apart.</summary>
    private static SortedDictionary<string,string> Accepted(AnalysisTable table,GameProjectSession clean,int id,SortedDictionary<string,string> fields)
    {
        bool Takes(SortedDictionary<string,string> part)
        {
            var values=new AnalysisValues();values.Records[id]=part;
            try{_=table.Prepare(clean,values);return true;}catch(Exception e)when(Expected(e)){return false;}
        }
        // The fields of a slot («E0.Method», «E0.Species») only make sense together.
        var groups=fields.GroupBy(f=>f.Key.IndexOf('.') is >0 and var at?f.Key[..at]:f.Key).Select(g=>new SortedDictionary<string,string>(g.ToDictionary(),StringComparer.Ordinal)).ToArray();
        if(groups.Length is <2 or >64)return [];
        var kept=new SortedDictionary<string,string>(groups.Where(Takes).SelectMany(g=>g).ToDictionary(),StringComparer.Ordinal);
        return kept.Count>0&&Takes(kept)?kept:[];
    }

    // ---- files ---------------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Every file that differs, and whether the changes above leave it as in the ROM: they are applied to a private copy of the clean
    /// tables and the result is compared, member by member in an archive.
    /// </summary>
    private static IReadOnlyList<AnalysisFile> Files(GameProjectSession clean,GameProjectSession target,IReadOnlyList<AnalysisTableResult> tables,Action<string>? progress,CancellationToken token)
    {
        var known=Tree(clean);var found=Tree(target);var result=new List<AnalysisFile>();
        var different=new List<string>();
        foreach(string path in known.Keys.Union(found.Keys,StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();
            if(!found.TryGetValue(path,out string? to)){result.Add(new(path,AnalysisFileState.NotIncluded,What(clean,path),"Falta en la ROM."));continue;}
            if(!known.TryGetValue(path,out string? from)){result.Add(new(path,AnalysisFileState.NotIncluded,What(clean,path),"Archivo añadido por la ROM."));continue;}
            if(!SameFile(from,to,token))different.Add(path);
        }
        if(different.Count==0)return result;
        progress?.Invoke("Comprobando la copia sobre la base limpia…");
        using var stage=new AnalysisStage(clean);
        foreach(var table in tables.Where(t=>t.Records>0)){token.ThrowIfCancellationRequested();stage.Apply(table.Table,table.Changes);}
        var applied=stage.Session();var copy=Tree(applied);
        // A file only the copy changed (an integrity table the ROM left stale) is a consequence of the edits, not a difference to report.
        foreach(string path in different)
        {
            token.ThrowIfCancellationRequested();
            if(!stage.Covers(copy[path])){result.Add(new(path,AnalysisFileState.NotIncluded,What(clean,path),Size(known[path],found[path])));continue;}
            var (left,total,unit)=Remaining(copy[path],found[path]);
            bool touched=!File.ReadAllBytes(copy[path]).AsSpan().SequenceEqual(File.ReadAllBytes(known[path]));
            result.Add(new(path,left==0?AnalysisFileState.Same:touched?AnalysisFileState.Partial:AnalysisFileState.NotIncluded,What(clean,path),
                left==0?"Queda igual que en la ROM.":"Sin interpretar: "+left+" de "+total+" "+unit+"."));
        }
        return result.OrderBy(f=>f.Path,StringComparer.Ordinal).ToArray();
    }
    private static string Size(string a,string b){long before=new FileInfo(a).Length,after=new FileInfo(b).Length;return before==after?"Mismo tamaño, otro contenido.":"Tamaño: "+before+" → "+after+" bytes.";}
    private static Dictionary<string,string> Tree(GameProjectSession s)
    {
        var files=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(string file in Directory.EnumerateFiles(s.GameConfiguration.RomFS,"*",SearchOption.AllDirectories))
            files["RomFS/"+Path.GetRelativePath(s.GameConfiguration.RomFS,file).Replace('\\','/')]=file;
        foreach(string file in Directory.EnumerateFiles(s.GameConfiguration.ExeFS))
        {
            string name=Path.GetFileName(file);
            if(name.Equals(".code.bin",StringComparison.OrdinalIgnoreCase))name="code.bin";
            // The banner, icon and logo name the title; they are not part of a profile, but a change is still told.
            files["ExeFS/"+name]=file;
        }
        return files;
    }
    private static bool SameFile(string a,string b,CancellationToken token)
    {
        if(new FileInfo(a).Length!=new FileInfo(b).Length)return false;
        using var x=new FileStream(a,FileMode.Open,FileAccess.Read,FileShare.Read,1,FileOptions.SequentialScan);
        using var y=new FileStream(b,FileMode.Open,FileAccess.Read,FileShare.Read,1,FileOptions.SequentialScan);
        byte[] p=new byte[1<<20],q=new byte[1<<20];
        while(true)
        {
            token.ThrowIfCancellationRequested();
            int n=x.ReadAtLeast(p,p.Length,false),m=y.ReadAtLeast(q,q.Length,false);
            if(n!=m||!p.AsSpan(0,n).SequenceEqual(q.AsSpan(0,m)))return false;
            if(n==0)return true;
        }
    }
    /// <summary>How much of a file the copy leaves different: members of an archive, or bytes.</summary>
    private static (int Left,int Total,string Unit) Remaining(string copy,string target)
    {
        byte[] a=File.ReadAllBytes(copy),b=File.ReadAllBytes(target);
        if(a.AsSpan().SequenceEqual(b))return (0,b.Length,"bytes");
        if(a.Length>4&&b.Length>4&&a.AsSpan(0,4).SequenceEqual("CRAG"u8)&&b.AsSpan(0,4).SequenceEqual("CRAG"u8))
        {
            try
            {
                var x=new GARC.LazyGARC(a);var y=new GARC.LazyGARC(b);
                int common=Math.Min(x.FileCount,y.FileCount),total=Math.Max(x.FileCount,y.FileCount);
                // The last member of a table the game also stores whole repeats the others: with records added it always differs.
                return (Enumerable.Range(0,common).Count(i=>!SameMember(x[i],y[i]))+total-common,total,"registros del archivo");
            }
            catch(Exception e)when(Expected(e)){}
        }
        return (Enumerable.Range(0,Math.Min(a.Length,b.Length)).Count(i=>a[i]!=b[i])+Math.Abs(a.Length-b.Length),b.Length,"bytes");
    }
    /// <summary>Equal; an empty record written as nothing in one and as zeros in the other; or the same content packed in another way.</summary>
    private static bool SameMember(byte[] a,byte[] b)=>a.AsSpan().SequenceEqual(b)||(a.Length==0||b.Length==0)&&a.All(v=>v==0)&&b.All(v=>v==0)||SamePacked(a,b);
    /// <summary>The members of the Gen7 zones: tools compress them differently and pack their parts with other gaps between them.</summary>
    private static bool SamePacked(byte[] a,byte[] b)
    {
        if(a.Length<8||b.Length<8)return false;
        try
        {
            byte[] x=Unpacked(a),y=Unpacked(b);if(x.AsSpan().SequenceEqual(y))return true;
            if(x[0] is <(byte)'A' or >(byte)'Z'||x[1] is <(byte)'A' or >(byte)'Z'||!x.AsSpan(0,2).SequenceEqual(y.AsSpan(0,2)))return false;
            string kind=System.Text.Encoding.ASCII.GetString(x,0,2);// A zone without tables is written with one empty table or with none.
            var p=Mini.UnpackMini(x,kind)?.Where(t=>t.Length>0).ToArray();var q=Mini.UnpackMini(y,kind)?.Where(t=>t.Length>0).ToArray();
            return p is not null&&q is not null&&p.Length==q.Length&&p.Zip(q).All(m=>m.First.AsSpan().TrimEnd((byte)0).SequenceEqual(m.Second.AsSpan().TrimEnd((byte)0)));
        }
        catch(Exception e)when(Expected(e)||e is IndexOutOfRangeException or OverflowException or EndOfStreamException){return false;}
    }
    private static byte[] Unpacked(byte[] data)
    {
        // LZ11 only: its header holds the size of the content.
        if(data[0]!=0x11)return data;
        using var from=new MemoryStream(data);using var to=new MemoryStream();LZSS.Decompress(from,data.Length,to);return to.ToArray();
    }
    private static string What(GameProjectSession s,string path)
    {
        if(path.StartsWith("ExeFS/",StringComparison.OrdinalIgnoreCase))return path.EndsWith("code.bin",StringComparison.OrdinalIgnoreCase)?"Código del juego":"Icono y rótulo del juego";
        string relative=path[6..];
        string? name=new[]{"encdata","trdata","trpoke","move","eggmove","levelup","evolution","megaevo","personal","item","trclass"}.FirstOrDefault(n=>
            {try{return s.GameConfiguration.GetGARCFileName(n).Replace('\\','/').Equals(relative,StringComparison.OrdinalIgnoreCase);}catch(Exception e)when(e is InvalidOperationException or ArgumentException or KeyNotFoundException or NullReferenceException){return false;}});
        if(name is not null)return name switch{"encdata"=>"Pokémon salvajes","trdata"=>"Entrenadores","trpoke"=>"Equipos de entrenadores","move"=>"Movimientos","eggmove"=>"Movimientos huevo","levelup"=>"Movimientos por nivel",
            "evolution"=>"Evoluciones","megaevo"=>"Megaevoluciones","personal"=>"Pokémon","item"=>"Objetos",_=>"Clases de entrenador"};
        if(relative.Equals(GameFieldItems6Service.ScriptsReference(s.GameConfiguration).Reference.Replace('\\','/'),StringComparison.OrdinalIgnoreCase))return "Scripts y objetos del suelo";
        if(Text(s,"gametext",relative))return "Textos del juego";
        if(Text(s,"storytext",relative))return "Textos de la historia";
        if(relative.EndsWith(".cro",StringComparison.OrdinalIgnoreCase))return "Módulo de código";
        return "Datos o gráficos sin editor en el análisis";
    }
    private static bool Text(GameProjectSession s,string name,string relative)
    {
        var reference=s.GameConfiguration.GetGARCReference(name);
        return Enumerable.Range(0,8).Any(language=>(reference.LanguageVariant?reference.GetRelativeGARC(language):reference).Reference.Replace('\\','/').Equals(relative,StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// A private temporary project made from the clean game, to run editors without touching it. Files over <see cref="Largest"/> that no
/// table uses (models, maps, sound) are empty placeholders: no editor of the analysis reads them and the game is identified by the number of files.
/// </summary>
internal sealed class AnalysisStage:IDisposable
{
    internal const string Prefix="DR-rom-analysis-";
    internal const long Largest=16*1024*1024;
    private readonly HashSet<string> _covered=new(StringComparer.OrdinalIgnoreCase);
    internal string Root {get;}
    internal AnalysisStage(GameProjectSession clean)
    {
        Root=Path.Combine(Path.GetTempPath(),Prefix+Guid.NewGuid().ToString("N"));
        var used=AnalysisTable.For(clean).SelectMany(t=>t.Files(clean)).Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach(string folder in new[]{clean.GameConfiguration.RomFS,clean.GameConfiguration.ExeFS})
                foreach(string file in Directory.EnumerateFiles(folder,"*",SearchOption.AllDirectories))
                {
                    string to=Path.Combine(Root,Path.GetRelativePath(clean.ProjectRoot,file));Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    if(new FileInfo(file).Length>Largest&&!used.Contains(Path.GetFullPath(file)))File.Create(to).Dispose();else{File.Copy(file,to);File.SetAttributes(to,FileAttributes.Normal);}
                }
            foreach(string name in ProfileStage.ContextFiles)
                if(File.Exists(Path.Combine(clean.ProjectRoot,name)))File.Copy(Path.Combine(clean.ProjectRoot,name),Path.Combine(Root,name));
        }
        catch{Dispose();throw;}
    }
    /// <summary>Opens the copy, with its own history inside it.</summary>
    internal GameProjectSession Session()=>GameProjectSession.Open(Root,recoverInterruptedSave:false,historyStorage:Root);
    internal void Apply(AnalysisTable table,AnalysisValues edits)
    {
        var session=Session();foreach(string file in table.Files(session))_covered.Add(Path.GetFullPath(file));
        foreach(var file in table.Prepare(session,edits))if(file.Changed){_covered.Add(Path.GetFullPath(file.Path));File.WriteAllBytes(file.Path,file.Proposed());}
    }
    /// <summary>Whether some table applied here may write the file.</summary>
    internal bool Covers(string path)=>_covered.Contains(Path.GetFullPath(path));
    public void Dispose()
    {
        // Only the folder this instance created, under its own prefix.
        if(!Path.GetFileName(Root).StartsWith(Prefix,StringComparison.Ordinal)||!Directory.Exists(Root))return;
        try{Directory.Delete(Root,true);}catch(Exception e)when(e is IOException or UnauthorizedAccessException){}
    }
}
