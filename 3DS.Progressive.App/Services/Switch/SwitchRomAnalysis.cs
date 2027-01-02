using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Services.RomAnalysis;
namespace ThreeDS.Progressive.Services.Switch;

/// <summary>What a mod changes in one part of Sword/Shield, and the recipe actions that repeat it exactly.</summary>
internal sealed record SwitchChanges(string Key,string Title,int Values,IReadOnlyList<SwitchRecipeAction> Exact,IReadOnlyList<string> Excluded);
internal sealed record SwitchRomReport(string Game,IReadOnlyList<SwitchChanges> Parts,IReadOnlyList<AnalysisFile> Files,IReadOnlyList<string> Notes)
{
    internal bool HasChanges=>Parts.Any(p=>p.Values>0);
}
/// <summary>The value of a cell in the clean game and in the mod.</summary>
internal sealed record SwitchCell(string Key,int Entry,int Slot,string Field,int Old,int New,string Group="");

/// <summary>
/// Compares a finished Sword/Shield mod with the clean game. A mod is one folder or several, each with romfs or exefs, as emulators and
/// Atmosphère load them over the game. Everything is read from a private copy of the small tables: the game and the mod are never written.
/// </summary>
internal sealed class SwitchRomAnalysis:IDisposable
{
    // The tables the editors of the app read; everything else of a mod is content that does not travel in a profile.
    private static readonly string[] Folders=["bin/pml","bin/trainer","bin/script_event_data","bin/appli/shop","bin/appli/chika/data_table"];
    private static readonly string[] Single=[SwordShieldGameplay.EncountersPath,SwordShieldGameplay.PlacementPath,"bin/script/param/script_id/script_id_record.bin"];
    private static readonly (string Path,string Sha)[] CleanFiles=
    [
        (SwordShieldProject.PersonalRelativePath,"A1D7FBEE6A2C729D5BD9E26241C76CF12F961AA0468D060894D225E59AE7A8AC"),(SwordShieldDataEditor.LearnPath,"F93C3479B64B6D5CBF2902F21C6904A965C7E6430FA39174311F7DDD9196DA1A"),(SwordShieldDataEditor.ItemPath,"234151198BA918EA21479C166979C608E00FF7B0A765A085C2D34966C43E3703"),(SwordShieldDataEditor.ShopPath,"C8A237087F6EBD395ABECE459BDE2E3DA32CF624A2ADD921FE44ED8F8C3612AC"),
        ("bin/script_event_data/event_encount_data.bin","5D31D4C0D6039FB34682F58AC8FBB5A17FE839E05E78795E95238F7C4529A006"),("bin/script_event_data/add_poke.bin","1C3D0D8C8B6BC1D1EC5D1D68120DCA263C75B865CB32B5099F9E63FB0853419B"),("bin/script_event_data/field_trade.bin","49096240682C27CF0E4E655E45D558A1255E150BCB8FB7F2BC752A0F71274474"),
        (SwordShieldGameplay.EncountersPath,"C6CC5C505EDC7336C1155C48D18542DD9D3DEB6ADC5D8DE6AE5A6BA30F43723A"),(SwordShieldGameplay.PlacementPath,"A4249CEA8FBA46F6F26D9483A6C3C9048A780018859ADB611943EA1762709C33"),
    ];
    private static readonly (string Folder,string Sha)[] CleanFolders=[("bin/trainer/trainer_data","D0609CCDD6D410F46318D1327DAC156543E39F429C4E7D7BE3CC30C869E72591"),("bin/trainer/trainer_poke","E8DF6CAA736BD8BA8CC529847E98E3E4275B028B40EF8D72FD21998CDA30EEA7"),("bin/pml/waza","1EBA763FC5ADDA5CFC3AAF8BA3E92343AE54ED1E27ED626F15A38B7B2AA1CC5A"),("bin/pml/evolution","205802FD681809ED861E1A2643AF83C0476FA46E6BED0F8DC761FDAF2886CFA2")];
    private static readonly (SwordShieldDataSection Section,string Key,string Title)[] Sections=
    [
        (SwordShieldDataSection.Moves,"moves","Movimientos"),(SwordShieldDataSection.EggMoves,"egg-moves","Movimientos huevo"),(SwordShieldDataSection.Items,"items","Precio de los objetos"),(SwordShieldDataSection.Statics,"statics","Pokémon estáticos"),
        (SwordShieldDataSection.Gifts,"gifts","Pokémon regalados"),(SwordShieldDataSection.Trades,"trades","Intercambios"),(SwordShieldDataSection.Shops,"shops","Tiendas"),(SwordShieldDataSection.Pickup,"pickup","Recogida"),(SwordShieldDataSection.Facilities,"facilities","Instalaciones de combate"),(SwordShieldDataSection.MoveLists,"move-lists","Movimientos de las MT y DT"),(SwordShieldDataSection.Maps,"maps","Mapas"),
    ];

    private readonly string _stage=Path.Combine(Path.GetTempPath(),"DefinitiveRandomizer-swsh-analysis-"+Guid.NewGuid().ToString("N"));
    private readonly List<string> _notes=[];
    private readonly SortedDictionary<string,string> _mod=new(StringComparer.Ordinal);
    internal SwordShieldProject Clean {get;}
    internal SwordShieldProject Mod {get;}
    internal PokeFeurOptions? Runtime {get;private set;}
    /// <summary>The cells of each part, in both games, for the rules of «Misma estructura».</summary>
    internal Dictionary<string,IReadOnlyList<SwitchCell>> Cells {get;}=[];
    /// <summary>Whole trainers in both games: the teams may have another size.</summary>
    internal IReadOnlyDictionary<int,(SwordShieldTrainerRow Clean,SwordShieldTrainerRow Mod)> Trainers {get;private set;}=new Dictionary<int,(SwordShieldTrainerRow,SwordShieldTrainerRow)>();
    /// <summary>The rows of each species in both games: the mod may add evolutions.</summary>
    internal IReadOnlyDictionary<int,(byte[] Clean,byte[] Mod)> Evolutions {get;private set;}=new Dictionary<int,(byte[],byte[])>();

    // ---- the clean game ------------------------------------------------------------------------------------------------------

    /// <summary>The tables of an extraction that are not those of the game (1.3.2, the same in both editions). Empty when it is clean.</summary>
    internal static IReadOnlyList<string> Changed(string root)
    {
        string romfs=Path.Combine(root,"romfs");var changed=new List<string>();
        foreach(var (path,sha) in CleanFiles)if(!File.Exists(Path.Combine(romfs,path))||Hash([Path.Combine(romfs,path)])!=sha)changed.Add(path);
        foreach(var (folder,sha) in CleanFolders)
        {string path=Path.Combine(romfs,folder);if(!Directory.Exists(path)||Hash(Directory.GetFiles(path).OrderBy(Path.GetFileName,StringComparer.Ordinal))!=sha)changed.Add(folder);}
        return changed;
    }
    private static string Hash(IEnumerable<string> files)
    {using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);foreach(string f in files)sha.AppendData(File.ReadAllBytes(f));return Convert.ToHexString(sha.GetHashAndReset());}

    // ---- the mod -------------------------------------------------------------------------------------------------------------

    /// <summary>Every folder with romfs or exefs in what the user chose, in the order of their names.</summary>
    internal static IReadOnlyList<string> Layers(string folder)
    {
        folder=Path.GetFullPath(folder);if(!Directory.Exists(folder))throw new DirectoryNotFoundException("No existe la carpeta del mod: "+folder);
        var found=new List<string>();
        void Look(string path,int depth)
        {
            if(new DirectoryInfo(path).LinkTarget is not null)return;
            if(Directory.Exists(Path.Combine(path,"romfs"))||Directory.Exists(Path.Combine(path,"exefs"))){found.Add(path);return;}
            if(depth<6)foreach(string child in Directory.GetDirectories(path).Order(StringComparer.OrdinalIgnoreCase))Look(child,depth+1);
        }
        Look(folder,0);
        if(found.Count==0)throw new InvalidDataException("La carpeta no contiene ningún mod de Espada/Escudo (no hay romfs ni exefs).");
        if(found.Count>64)throw new InvalidDataException("La carpeta contiene demasiados mods ("+found.Count+"). Elige la del mod que quieres analizar.");
        return found;
    }

    internal SwitchRomAnalysis(string cleanRoot,string modFolder,Action<string>? progress=null,CancellationToken token=default)
    {
        try
        {
            progress?.Invoke("Buscando los archivos del mod…");
            var layers=Layers(modFolder);var identity=SwordShieldProject.Open(cleanRoot).Identity;
            foreach(string layer in layers)
            {
                string? title=layer.Split(Path.DirectorySeparatorChar).LastOrDefault(p=>p.Length==16&&p.All(Uri.IsHexDigit));
                if(title is not null&&!title.Equals(identity.TitleId,StringComparison.OrdinalIgnoreCase))throw new InvalidDataException("El mod es para otro juego (Title ID "+title+").");
                foreach(string kind in new[]{"romfs","exefs"})
                {
                    string from=Path.Combine(layer,kind);if(!Directory.Exists(from))continue;
                    foreach(string file in Directory.EnumerateFiles(from,"*",SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                    {
                        token.ThrowIfCancellationRequested();string relative=kind+"/"+Path.GetRelativePath(from,file).Replace('\\','/');
                        if(_mod.TryGetValue(relative,out string? other)&&Hash([other])!=Hash([file]))_notes.Add("Dos carpetas del mod traen "+relative+": se usa la de «"+Path.GetFileName(layer)+"».");
                        _mod[relative]=file;
                    }
                }
            }
            progress?.Invoke("Preparando una copia de las tablas…");
            string clean=Path.Combine(_stage,"clean"),mod=Path.Combine(_stage,"mod");
            foreach(string file in Tables(cleanRoot))
            {
                token.ThrowIfCancellationRequested();string from=Path.Combine(cleanRoot,file);Copy(from,Path.Combine(clean,file));
                // The mod is read with the executable of the game: its own only says whether the code changed.
                Copy(file.StartsWith("romfs/",StringComparison.Ordinal)&&_mod.TryGetValue(file,out string? changed)?changed:from,Path.Combine(mod,file));
            }
            foreach(var (relative,file) in _mod)if(IsTable(relative)&&!File.Exists(Path.Combine(mod,relative)))_notes.Add("El mod añade "+relative+", que no existe en el juego: no se incluye.");
            Clean=SwordShieldProject.Open(clean);Mod=SwordShieldProject.Open(mod);Clean.OwnCopy=Mod.OwnCopy=true;
            ReadRuntime(modFolder);
        }
        catch{Dispose();throw;}
    }
    private static bool IsTable(string relative)=>relative.StartsWith("romfs/",StringComparison.Ordinal)&&(Folders.Any(f=>relative.StartsWith("romfs/"+f+"/",StringComparison.Ordinal))||Single.Any(f=>relative=="romfs/"+f));
    private static IEnumerable<string> Tables(string root)
    {
        yield return "exefs/main";yield return "exefs/main.npdm";
        foreach(string f in Single)if(File.Exists(Path.Combine(root,"romfs",f)))yield return "romfs/"+f;
        string romfs=Path.Combine(root,"romfs");
        // The names of the species, moves and items, in the languages the app reads.
        var folders=Folders.Append("bin/message").Where(f=>Directory.Exists(Path.Combine(romfs,f)));
        foreach(string folder in folders)foreach(string file in Directory.EnumerateFiles(Path.Combine(romfs,folder),"*",SearchOption.AllDirectories))
        {
            string relative="romfs/"+Path.GetRelativePath(romfs,file).Replace('\\','/');
            if(folder!="bin/message"||relative.Contains("/common/",StringComparison.Ordinal)&&new[]{"monsname","wazaname","itemname","trname","trtype"}.Contains(Path.GetFileNameWithoutExtension(file)))yield return relative;
        }
    }
    private static void Copy(string from,string to){SwordShieldProject.CheckNoLinks(from);Directory.CreateDirectory(Path.GetDirectoryName(to)!);File.Copy(from,to);File.SetAttributes(to,FileAttributes.Normal);}
    private void ReadRuntime(string folder)
    {
        var configs=Directory.EnumerateFiles(Path.GetFullPath(folder),"config.toml",new EnumerationOptions{RecurseSubdirectories=true,MaxRecursionDepth=8,IgnoreInaccessible=true})
            .Where(f=>f.Replace('\\','/').EndsWith("swsh-mods-exl/config.toml",StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToArray();
        if(configs.Length==0){if(_mod.ContainsKey("exefs/subsdk9"))_notes.Add("El mod lleva un módulo de ejecución, pero su configuración no está en la carpeta (sdcard/config/swsh-mods-exl/config.toml). Añádela para incluir sus opciones.");return;}
        if(configs.Length>1)_notes.Add("Hay varias configuraciones del módulo de ejecución: se usa la primera.");
        try{Runtime=PokeFeurConfig.Read(File.ReadAllText(configs[0]),Clean.PokeFeurPresentPool(),out var ignored);if(ignored.Count>0)_notes.Add("Opciones del módulo de ejecución que no se incluyen: "+string.Join(", ",ignored)+".");}
        catch(InvalidDataException e){_notes.Add("No se pudo leer la configuración del módulo de ejecución: "+e.Message);}
        if(Runtime is {Enabled:false})Runtime=null;
    }

    // ---- comparison ----------------------------------------------------------------------------------------------------------

    internal SwitchRomReport Run(Action<string>? progress=null,CancellationToken token=default)
    {
        var parts=new List<SwitchChanges>();Cells.Clear();
        void Part(string key,string title,Func<(int Values,SwitchRecipeAction[] Exact,List<string> Excluded)> read)
        {
            token.ThrowIfCancellationRequested();progress?.Invoke("Comparando: "+title);
            try{var (values,exact,excluded)=read();parts.Add(new(key,title,values,exact,excluded));}
            catch(Exception e)when(Expected(e)){parts.Add(new(key,title,0,[],["No se pudo leer en el mod: "+e.Message]));}
        }
        Part("pokemon","Pokémon: estadísticas, tipos y habilidades",()=>
        {
            var old=Clean.Entries.ToDictionary(e=>e.Index);var cells=new List<SwitchCell>();var names=Enum.GetNames<SwordShieldField>();
            foreach(var e in Mod.Entries)if(old.TryGetValue(e.Index,out var was))for(int f=0;f<e.Values.Count;f++)cells.Add(new(e.Index+"."+names[f],e.Index,f,names[f],was.Values[f],e.Values[f],e.Index+" · "+names[f]));
            Cells["pokemon"]=cells;var changed=cells.Where(c=>c.Old!=c.New).ToArray();
            var (edits,excluded)=Accepted(changed,chosen=>Try(p=>_=new SwordShieldPersonalTable(p.PreviewPersonalEdits(chosen.Select(c=>new SwitchPersonalEdit(c.Entry,c.Field,c.New)).ToArray()).Result)));
            return (edits.Length,edits.Length==0?[]:[Personal(edits)],excluded);
        });
        Part("learnsets","Movimientos por nivel",()=>
        {
            var a=Clean.ReadAllLearnsets();var b=Mod.ReadAllLearnsets();var cells=new List<SwitchCell>();var sets=new Dictionary<int,int[][]>();
            foreach(var (id,read) in b)
            {
                if(!a.TryGetValue(id,out var before))continue;
                // The editor keeps each list by level, which is how the game reads it.
                var was=before.OrderBy(m=>m.Level).ToArray();var now=read.OrderBy(m=>m.Level).ToArray();
                for(int i=0;i<Math.Max(was.Length,now.Length);i++)
                {
                    cells.Add(new(id+"."+i+".Move",id,i,"Move",i<was.Length?was[i].Move:0,i<now.Length?now[i].Move:0));
                    cells.Add(new(id+"."+i+".Level",id,i,"Level",i<was.Length?was[i].Level:0,i<now.Length?now[i].Level:0));
                }
                if(!was.SequenceEqual(now))sets[id]=now.Select(m=>new[]{m.Move,m.Level}).ToArray();
            }
            Cells["learnsets"]=cells;var excluded=new List<string>();
            var accepted=Bisect(sets.Keys.Order().ToArray(),ids=>Try(p=>p.PreviewLearnsets(ids.ToDictionary(i=>i,i=>(IReadOnlyList<SwordShieldLearnMove>)sets[i].Select(m=>new SwordShieldLearnMove(m[0],m[1])).ToArray()))),
                (id,why)=>excluded.Add("Entrada "+id+": "+why));
            return (accepted.Length,accepted.Length==0?[]:[new("learnset.manual",JsonSerializer.SerializeToElement(new SwitchLearnsetReplay(accepted.ToDictionary(i=>i,i=>sets[i]))))],excluded);
        });
        Part("evolutions","Evoluciones",()=>
        {
            var rows=new Dictionary<int,(byte[] Clean,byte[] Mod)>();
            for(int id=1;id<SwordShieldPersonalTable.EntryCount;id++)
            {
                string path="romfs/"+SwordShieldTables.EvolutionPath(id);byte[]? a=Bytes(Clean,path),b=Bytes(Mod,path);
                if(a is not null&&b is {Length:SwordShieldTables.EvolutionSize})rows[id]=(a,b);
            }
            Evolutions=rows;
            return Tables(rows.Where(r=>!r.Value.Clean.AsSpan().SequenceEqual(r.Value.Mod)).Select(r=>r.Key),"Pokémon ",id=>rows[id].Mod.Chunk(8).Zip(rows[id].Clean.Chunk(8)).Count(p=>!p.First.AsSpan().SequenceEqual(p.Second)),
                ids=>new(){Evolutions=ids.ToDictionary(i=>i,i=>Convert.ToHexString(rows[i].Mod))});
        });
        Part("machines","Compatibilidad de MT, DT y tutores",()=>
        {
            var (cells,_)=Pair(Clean.ReadData(SwordShieldDataSection.Machines),Mod.ReadData(SwordShieldDataSection.Machines),c=>c.Key,c=>new(c.Key,c.Entry,c.Slot,c.Field,c.Value,0),c=>c.Value);Cells["machines"]=cells;
            byte[] personal=Bytes(Mod,"romfs/"+SwordShieldProject.PersonalRelativePath)!;var count=cells.Where(c=>c.Old!=c.New).GroupBy(c=>c.Entry).ToDictionary(g=>g.Key,g=>g.Count());
            return Tables(count.Keys,"Entrada ",id=>count[id],ids=>new(){Machines=ids.ToDictionary(i=>i,i=>SwordShieldTables.Machines(personal,i))});
        });
        Part("trainers","Entrenadores",()=>
        {
            var rows=new Dictionary<int,(SwordShieldTrainerRow Clean,SwordShieldTrainerRow Mod)>();var why=new List<string>();int forms=0;
            foreach(string file in Directory.GetFiles(Path.Combine(Clean.Root,"romfs/bin/trainer/trainer_poke")).Order(StringComparer.Ordinal))
            {
                if(!int.TryParse(Path.GetFileNameWithoutExtension(file).Replace("trainer_poke_",""),out int id))continue;
                SwordShieldTrainerRow? Row(SwordShieldProject p)
                {
                    byte[]? h=Bytes(p,"romfs/"+SwordShieldTables.HeaderPath(id)),t=Bytes(p,"romfs/"+SwordShieldTables.TeamPath(id));
                    try{return h is null||t is null?null:SwordShieldTables.Trainer(h,t);}catch(InvalidDataException){why.Add("Entrenador "+id+": sus datos no tienen el formato del juego.");return null;}
                }
                if(Row(Clean) is not {} a||Row(Mod) is not {} b)continue;
                rows[id]=(a,b with{Team=b.Team.Select(p=>{var m=new TrainerMon(p);if(m.Form==0||HasForm(m.Species,m.Form))return p;forms++;return m.With(form:0);}).ToArray()});
            }
            Trainers=rows;if(forms>0)_notes.Add(forms+" Pokémon de entrenadores tienen una forma que su especie no tiene: el perfil usa la forma normal, que es la que muestra el juego.");
            static int Count((SwordShieldTrainerRow Clean,SwordShieldTrainerRow Mod) r)=>r.Clean==r.Mod||r.Clean.Header==r.Mod.Header&&r.Clean.Team.SequenceEqual(r.Mod.Team)?0:Math.Max(1,Enumerable.Range(0,Math.Max(r.Clean.Team.Count,r.Mod.Team.Count)).Count(i=>i>=r.Clean.Team.Count||i>=r.Mod.Team.Count||r.Clean.Team[i]!=r.Mod.Team[i]));
            var (values,exact,excluded)=Tables(rows.Where(r=>Count(r.Value)>0).Select(r=>r.Key),"Entrenador ",id=>Count(rows[id]),ids=>new(){Trainers=ids.ToDictionary(i=>i,i=>rows[i].Mod)});
            var taken=exact.Length==0?[]:exact[0].Parameters.Deserialize<SwordShieldTableValues>()!.Trainers!.Keys.ToHashSet();_refusedTrainers.Clear();_refusedTrainers.UnionWith(rows.Where(r=>Count(r.Value)>0&&!taken.Contains(r.Key)).Select(r=>r.Key));
            excluded.AddRange(why);return (values,exact,excluded);
        });
        foreach(var (section,key,title) in Sections)Part(key,title,()=>
        {
            var (cells,missing)=Pair(Clean.ReadData(section),Mod.ReadData(section),c=>c.Key,c=>new(c.Key,c.Entry,c.Slot,c.Field,c.Value,0),c=>c.Value);Forms(cells,title);Cells[key]=cells;
            var (edits,excluded)=Accepted(cells.Where(c=>c.Old!=c.New).ToArray(),chosen=>Try(p=>p.PreviewData(section,chosen.Select(c=>new SwordShieldDataEdit(c.Key,c.New)).ToArray())));
            // What the counter of the Pokémon Centers sells by badges is products the clean game does not have.
            var added=section==SwordShieldDataSection.Shops?SoldByBadges():null;int sold=0;
            if(added is not null)foreach(var (group,badge) in SwordShieldBadgeShop.Groups.Zip(SwordShieldBadgeShop.Parse(added)))if(badge>=0){sold+=group.Items.Count;missing-=group.Items.Count*(9-badge);}
            if(missing>0)excluded.Add(missing+" valores que el juego limpio no tiene, como Pokémon añadidos a un equipo.");
            return (edits.Length+sold,[..edits.Length==0?(SwitchRecipeAction[])[]:[Data(section,edits)],..added is null?(SwitchRecipeAction[])[]:[BadgeShop(added)]],excluded);
        });
        foreach(bool items in new[]{false,true})Part(items?"field-items":"encounters",items?"Objetos del suelo":"Pokémon salvajes",()=>
        {
            var (cells,missing)=Pair(Clean.ReadWorld(items),Mod.ReadWorld(items),c=>c.Region+"|"+c.Group+"|"+c.Field,c=>new(c.Region+"|"+c.Group+"|"+c.Field,c.Member,c.Offset,c.Field,c.Value,0,c.Region+" · "+c.Group),c=>c.Value);if(!items){Forms(cells,"Pokémon salvajes");Regions(cells);}
            Cells[items?"field-items":"encounters"]=cells;
            var rows=Clean.ReadWorld(items).ToDictionary(c=>c.Region+"|"+c.Group+"|"+c.Field,c=>c.Key);
            var (edits,excluded)=Accepted(cells.Where(c=>c.Old!=c.New).ToArray(),chosen=>Try(p=>p.PreviewWorld(items,chosen.Select(c=>new SwordShieldDataEdit(rows[c.Key],c.New)).ToArray())));
            if(missing>0)excluded.Add(missing+" valores que el juego limpio no tiene.");
            return (edits.Length,edits.Length==0?[]:[World(items,edits)],excluded);
        });
        if(Runtime is {} runtime)parts.Add(new("runtime","Módulo de ejecución (salvajes al azar, límites de nivel y opciones)",1,[new("runtime.options",JsonSerializer.SerializeToElement(runtime with{Seed=0}))],[]));
        progress?.Invoke("Comparando el resto de archivos…");
        return new(SwitchProfiles.GameOf(Clean.Identity.TitleId),parts,Files(parts,token),_notes);
    }
    private static byte[]? Bytes(SwordShieldProject p,string relative){string path=Path.Combine(p.Root,relative);return File.Exists(path)?File.ReadAllBytes(path):null;}
    private HashSet<(int Species,int Form)>? _forms;
    private bool HasForm(int species,int form)=>(_forms??=Mod.Entries.Select(e=>(e.Species,e.Form)).ToHashSet()).Contains((species,form));
    /// <summary>A species drawn over another keeps at times the form of the old one, which it does not have. The game shows the normal form; the editors refuse the other.</summary>
    private void Forms(List<SwitchCell> cells,string title)
    {
        static string Row(SwitchCell c)=>c.Key[..c.Key.LastIndexOf('|')];int count=0;
        var species=cells.Where(c=>c.Field=="Especie").ToDictionary(Row,c=>c.New);
        for(int i=0;i<cells.Count;i++)if(cells[i] is {Field:"Forma",New:not (0 or 255)} c&&species.TryGetValue(Row(c),out int s)&&!HasForm(s,c.New)){cells[i]=c with{New=0};count++;}
        if(count>0)_notes.Add(title+": "+count+" Pokémon tienen una forma que su especie no tiene. El perfil usa la forma normal, que es la que muestra el juego.");
    }
    /// <summary>Chances add up by table: when one changes, its table travels whole or not at all.</summary>
    private static void Regions(List<SwitchCell> cells)
    {
        static string Region(SwitchCell c)=>c.Group[..c.Group.IndexOf(" · ",StringComparison.Ordinal)];
        var whole=cells.Where(c=>c.Field=="Probabilidad"&&c.Old!=c.New).Select(Region).ToHashSet();if(whole.Count==0)return;
        for(int i=0;i<cells.Count;i++)if(whole.Contains(Region(cells[i])))cells[i]=cells[i] with{Group=Region(cells[i])};
    }
    private (int Values,SwitchRecipeAction[] Exact,List<string> Excluded) Tables(IEnumerable<int> changed,string unit,Func<int,int> count,Func<int[],SwordShieldTableValues> values)
    {
        var excluded=new List<string>();var kept=Bisect(changed.Order().ToArray(),ids=>Try(p=>p.PreviewTables("tables.manual",values(ids))),(id,why)=>excluded.Add(unit+id+": "+why));
        return (kept.Sum(count),kept.Length==0?[]:[new("tables.manual",JsonSerializer.SerializeToElement(values(kept)))],excluded);
    }
    internal static SwitchRecipeAction Personal(IEnumerable<SwitchCell> edits)=>new("personal.manual",JsonSerializer.SerializeToElement(edits.Select(c=>new SwitchPersonalEdit(c.Entry,c.Field,c.New)).ToArray()));
    internal static SwitchRecipeAction Data(SwordShieldDataSection section,IEnumerable<SwitchCell> edits)=>
        new("data.manual",JsonSerializer.SerializeToElement(new SwitchDataReplay(section,null,edits.Select(c=>new SwordShieldDataEdit(c.Key,c.New)).ToArray(),null)));
    internal static SwitchRecipeAction BadgeShop(string badges)=>new("data.random",JsonSerializer.SerializeToElement(new SwitchDataReplay(SwordShieldDataSection.Shops,new(0){BadgeShop=badges},null,null)));
    internal string? SoldByBadges()=>Clean.SoldByBadges() is null?Mod.SoldByBadges():null;
    internal static SwitchRecipeAction World(bool items,IEnumerable<SwitchCell> edits)=>new("world.manual",JsonSerializer.SerializeToElement(SwitchWorldReplay.Pack(items,
        edits.Select(c=>{var p=c.Key.Split('|');return new SwitchWorldEdit(p[0],p[1],p[2],c.New);}))));
    internal static SwordShieldDataSection SectionOf(string key)=>Sections.First(s=>s.Key==key).Section;

    private static (List<SwitchCell> Cells,int Missing) Pair<T>(IReadOnlyList<T> clean,IReadOnlyList<T> mod,Func<T,string> key,Func<T,SwitchCell> cell,Func<T,int> value)
    {
        var now=mod.GroupBy(key).ToDictionary(g=>g.Key,g=>value(g.First()),StringComparer.Ordinal);var cells=new List<SwitchCell>();
        // A serialized table may leave out the fields that are 0: the row is there, with its species, and the field is not.
        static string Row(string k)=>k[..k.LastIndexOf('|')];var rows=now.Keys.Where(k=>k.EndsWith("|Especie",StringComparison.Ordinal)).Select(Row).ToHashSet();
        foreach(var c in clean.GroupBy(key).Select(g=>g.First()))
        {
            string k=key(c);if(now.Remove(k,out int n))cells.Add(cell(c) with{New=n});
            else if(rows.Contains(Row(k)))cells.Add(cell(c) with{New=0});
        }
        return (cells,now.Values.Count(v=>v!=0));
    }
    /// <summary>Previews an edit over the clean tables, which stay as they are. Null when the editor takes it.</summary>
    private string? Try(Action<SwordShieldProject> edit)
    {
        try{edit(Clean);return null;}
        catch(Exception e)when(Expected(e)){return e is ArgumentException?e.Message.Split(" (Parameter")[0]:e.Message;}
    }
    private readonly HashSet<string> _refused=[];
    private readonly HashSet<int> _refusedTrainers=[];
    private (SwitchCell[] Edits,List<string> Excluded) Accepted(SwitchCell[] changed,Func<SwitchCell[],string?> apply)
    {
        var excluded=new List<string>();static string Unit(SwitchCell c)=>c.Group.Length>0?c.Group:"Entrada "+c.Entry;var ids=changed.Select(Unit).Distinct().ToArray();
        var kept=Bisect(ids,chosen=>{var set=chosen.ToHashSet();return apply(changed.Where(c=>set.Contains(Unit(c))).ToArray());},(id,why)=>excluded.Add(id+": "+why)).ToHashSet();
        _refused.UnionWith(changed.Where(c=>!kept.Contains(Unit(c))).Select(c=>c.Key));return (changed.Where(c=>kept.Contains(Unit(c))).ToArray(),excluded);
    }
    /// <summary>The entries the editor takes together; the ones it refuses are left out one by one, with its reason.</summary>
    private static T[] Bisect<T>(T[] ids,Func<T[],string?> apply,Action<T,string> refused)
    {
        if(ids.Length==0||apply(ids) is not {} why)return ids;
        if(ids.Length==1){refused(ids[0],why);return [];}
        int half=ids.Length/2;return [..Bisect(ids[..half],apply,refused),..Bisect(ids[half..],apply,refused)];
    }
    internal static bool Expected(Exception e)=>e is IOException or InvalidDataException or ArgumentException or InvalidOperationException or NotSupportedException or KeyNotFoundException or IndexOutOfRangeException or OverflowException;

    /// <summary>The values of the mod that a project does not have, by part, without the ones the report leaves out.</summary>
    internal IEnumerable<(string Key,int Wrong,int All)> Compare(SwordShieldProject made)
    {
        foreach(var (key,cells) in Cells)
        {
            if(key is "learnsets")
            {
                var lists=made.ReadAllLearnsets();var moves=cells.Where(c=>c.New>0||c.Field=="Move"&&c.Old>0).ToArray();
                yield return (key,moves.Count(c=>{int now=lists.TryGetValue(c.Entry,out var l)&&c.Slot<l.Count?c.Field=="Move"?l[c.Slot].Move:l[c.Slot].Level:0;return now!=c.New;}),moves.Length);continue;
            }
            Dictionary<string,int> values=key switch
            {
                "pokemon"=>made.Entries.SelectMany(e=>e.Values.Select((v,f)=>(Key:e.Index+"."+(SwordShieldField)f,v))).ToDictionary(x=>x.Key,x=>x.v),
                "encounters" or "field-items"=>made.ReadWorld(key=="field-items").GroupBy(c=>c.Region+"|"+c.Group+"|"+c.Field).ToDictionary(g=>g.Key,g=>g.First().Value),
                _=>made.ReadData(key=="machines"?SwordShieldDataSection.Machines:SectionOf(key)).ToDictionary(c=>c.Key,c=>c.Value),
            };
            yield return (key,cells.Count(c=>values.GetValueOrDefault(c.Key,int.MinValue)!=c.New&&!_refused.Contains(c.Key)),cells.Count);
        }
        yield return ("evolutions",Evolutions.Count(e=>!Now(made,SwordShieldTables.EvolutionPath(e.Key)).AsSpan().SequenceEqual(e.Value.Mod)),Evolutions.Count);
        yield return ("trainers",Trainers.Count(t=>!_refusedTrainers.Contains(t.Key)&&Row(made,t.Key) is var r&&(r.Header!=t.Value.Mod.Header||!r.Team.SequenceEqual(t.Value.Mod.Team))),Trainers.Count);
    }
    /// <summary>Trainers whose header, team size or levels are not those of the mod.</summary>
    internal int TrainerShape(SwordShieldProject made)=>Trainers.Count(t=>!_refusedTrainers.Contains(t.Key)&&Row(made,t.Key) is var r&&(r.Header!=t.Value.Mod.Header||r.Team.Count!=t.Value.Mod.Team.Count||!r.Team.Zip(t.Value.Mod.Team).All(p=>new TrainerMon(p.First).Level==new TrainerMon(p.Second).Level)));
    private static byte[] Now(SwordShieldProject p,string relative)=>p.CurrentFile(relative)??Bytes(p,"romfs/"+relative)!;
    private static SwordShieldTrainerRow Row(SwordShieldProject p,int id)=>SwordShieldTables.Trainer(Now(p,SwordShieldTables.HeaderPath(id)),Now(p,SwordShieldTables.TeamPath(id)));

    // ---- files ---------------------------------------------------------------------------------------------------------------

    private IReadOnlyList<AnalysisFile> Files(IReadOnlyList<SwitchChanges> parts,CancellationToken token)
    {
        var result=new List<AnalysisFile>();
        foreach(var (relative,file) in _mod)
        {
            token.ThrowIfCancellationRequested();
            string what=relative switch
            {
                "exefs/main"=>"Código del juego",_ when relative.StartsWith("exefs/",StringComparison.Ordinal)=>"Módulo de ejecución",
                _ when relative.StartsWith("romfs/bin/message/",StringComparison.Ordinal)=>"Textos del juego",_ when relative.StartsWith("romfs/bin/script/",StringComparison.Ordinal)=>"Scripts",
                _ when IsTable(relative)=>"Datos del juego",_=>"Gráficos, mapas u otros archivos"
            };
            if(relative.StartsWith("exefs/",StringComparison.Ordinal)&&relative!="exefs/main"||relative.StartsWith("romfs/bin/script/",StringComparison.Ordinal))
            {if(Runtime is not null)continue;result.Add(new(relative,AnalysisFileState.NotIncluded,what,"El perfil no lleva módulos ni scripts."));continue;}
            string clean=Path.Combine(Clean.Root,relative);bool table=IsTable(relative);
            if(table&&File.Exists(clean)&&File.ReadAllBytes(clean).AsSpan().SequenceEqual(File.ReadAllBytes(file)))continue;
            if(!table)result.Add(new(relative,AnalysisFileState.NotIncluded,what,"Es contenido del juego."));
        }
        if(_mod.Keys.Any(IsTable))result.AddRange(Unread(parts,token));
        return result;
    }
    /// <summary>Applies the exact actions over the clean tables and tells which tables of the mod still differ.</summary>
    private IEnumerable<AnalysisFile> Unread(IReadOnlyList<SwitchChanges> parts,CancellationToken token)
    {
        var project=SwordShieldProject.Open(Clean.Root);project.OwnCopy=true;var actions=parts.SelectMany(p=>p.Exact).Where(a=>!a.Kind.StartsWith("runtime.",StringComparison.Ordinal)).ToArray();
        if(actions.Length>0)project.ApplyGlobal(project.PreviewGlobal(Recipe(actions),token));
        // Another tool writes these tables again from scratch: the values are compared, not the bytes.
        var rebuilt=new Dictionary<string,string>(StringComparer.Ordinal){[SwordShieldDataEditor.ShopPath]="shops",["bin/script_event_data/event_encount_data.bin"]="statics",["bin/script_event_data/add_poke.bin"]="gifts",["bin/script_event_data/field_trade.bin"]="trades",[SwordShieldGameplay.EncountersPath]="encounters",[SwordShieldGameplay.PlacementPath]="field-items",[SwordShieldDataEditor.LearnPath]="learnsets"};
        var values=Compare(project).ToDictionary(c=>c.Key,c=>c.Wrong);
        foreach(string relative in _mod.Keys.Where(IsTable).Where(r=>!r.StartsWith("romfs/bin/script/",StringComparison.Ordinal)))
        {
            token.ThrowIfCancellationRequested();string path=relative["romfs/".Length..],clean=Path.Combine(Clean.Root,relative);if(!File.Exists(clean))continue;
            byte[] was=File.ReadAllBytes(clean),now=File.ReadAllBytes(_mod[relative]),made=project.CurrentFile(path)??was;if(was.AsSpan().SequenceEqual(now))continue;
            if(rebuilt.TryGetValue(path,out string? key)&&values.TryGetValue(key,out int wrong)&&wrong==0&&!made.AsSpan().SequenceEqual(now))
            {yield return new(relative,AnalysisFileState.Partial,"Datos del juego","Los valores que edita el programa quedan iguales; el resto del archivo no se compara porque está escrito de otra forma.");continue;}
            if(path==SwordShieldProject.PersonalRelativePath)
            {
                // Pokémon that are not in the game do not count, nor the bits after the last machine and tutor.
                int rest=Enumerable.Range(0,now.Length).Count(i=>made[i]!=now[i]&&i%SwordShieldPersonalTable.EntrySize is not (>=0x28 and <0x4C or >=0xA8 and <0xAC)&&(was[i/SwordShieldPersonalTable.EntrySize*SwordShieldPersonalTable.EntrySize+0x21]&0x40)!=0);
                yield return new(relative,rest==0?AnalysisFileState.Same:AnalysisFileState.Partial,"Datos del juego",rest==0?"Los Pokémon del juego quedan igual que en el mod.":"Sin interpretar: "+rest+" bytes de Pokémon que están en el juego.");continue;
            }
            var (left,total,unit)=Left(made,now);var (before,_,_)=Left(was,now);if(before==0)continue;
            yield return new(relative,left==0?AnalysisFileState.Same:left<before?AnalysisFileState.Partial:AnalysisFileState.NotIncluded,"Datos del juego",left==0?"Queda igual que en el mod.":"Sin interpretar: "+left+" de "+total+" "+unit+".");
        }
    }
    private static (int Left,int Total,string Unit) Left(byte[] made,byte[] now)
    {
        if(made.AsSpan().SequenceEqual(now))return (0,now.Length,"bytes");
        if(now.AsSpan().StartsWith("GFLXPACK"u8))
            try
            {
                var a=new SwitchGfPack(made);var b=new SwitchGfPack(now);int common=Math.Min(a.Count,b.Count);
                return (Enumerable.Range(0,common).Count(i=>!a.Read(i).AsSpan().SequenceEqual(b.Read(i)))+Math.Max(a.Count,b.Count)-common,Math.Max(a.Count,b.Count),"archivos del paquete");
            }
            catch(Exception e)when(Expected(e)){}
        return (Enumerable.Range(0,Math.Min(made.Length,now.Length)).Count(i=>made[i]!=now[i])+Math.Abs(made.Length-now.Length),now.Length,"bytes");
    }
    internal System.Text.Json.Nodes.JsonObject Recipe(IEnumerable<SwitchRecipeAction> actions)=>new()
    {
        ["Format"]="DefinitiveRandomizer.SwitchGlobal",["Version"]=1,["Name"]="Análisis",["TitleId"]=Clean.Identity.TitleId,["BuildId"]=Clean.Identity.BuildId,
        ["Actions"]=new System.Text.Json.Nodes.JsonArray(actions.Select(a=>JsonSerializer.SerializeToNode(a)).ToArray()),
    };
    public void Dispose()
    {
        try{if(Directory.Exists(_stage))Directory.Delete(_stage,true);}
        catch(Exception e)when(e is IOException or UnauthorizedAccessException){}// A file still open: the temporary folder of the system is cleaned later.
    }
}

/// <summary>One trainer Pokémon of 32 bytes (pkNX TrainerPoke8 layout).</summary>
internal readonly struct TrainerMon(string hex)
{
    private readonly byte[] _b=Convert.FromHexString(hex);
    private int U16(int at)=>_b[at]|_b[at+1]<<8;
    internal int Ability=>_b[0]>>4&3;
    internal int Nature=>_b[1];
    internal int Level=>U16(10);
    internal int Species=>U16(12);
    internal int Form=>U16(14);
    internal int Item=>U16(16);
    internal int[] Moves=>[U16(18),U16(20),U16(22),U16(24)];
    internal bool Shiny=>(_b[31]&0x40)!=0;
    internal string With(int? species=null,int? form=null,int[]? moves=null,int? item=null)
    {
        var b=(byte[])_b.Clone();void Put(int at,int? v){if(v is {} n){b[at]=(byte)n;b[at+1]=(byte)(n>>8);}}
        Put(12,species);Put(14,form);Put(16,item);for(int i=0;i<4;i++)Put(18+i*2,moves?[i]);return Convert.ToHexString(b);
    }
}

/// <summary>Reads the configuration of the runtime module that the app writes (<see cref="PokeFeurOptions.Config"/>) and the one of its own tool.</summary>
internal static class PokeFeurConfig
{
    internal static PokeFeurOptions Read(string text,IReadOnlyList<int> present,out IReadOnlyList<string> ignored)
    {
        if(text.Length>1_000_000)throw new InvalidDataException("El archivo es demasiado grande.");
        var values=new Dictionary<string,string>(StringComparer.Ordinal);string section="";
        foreach(string raw in text.Split('\n'))
        {
            string line=raw.Trim();if(line.Length==0||line[0]=='#')continue;
            if(line[0]=='['&&line.EndsWith(']')){section=line[1..^1].Trim();continue;}
            int eq=line.IndexOf('=');if(eq<=0)throw new InvalidDataException("Línea no reconocida: "+(line.Length>60?line[..60]:line));
            string value=line[(eq+1)..].Trim();int comment=value.StartsWith('"')?value.IndexOf('"',1)+1:value.IndexOf('#');if(comment>0)value=value[..comment].Trim();
            values[section+"."+line[..eq].Trim()]=value;
        }
        bool On(string key,bool initial=false)=>values.TryGetValue(key,out string? v)?v switch{"true"=>true,"false"=>false,_=>throw new InvalidDataException(key+" no es válido.")}:initial;
        int Number(string key,int initial)=>values.TryGetValue(key,out string? v)?int.TryParse(v,System.Globalization.NumberStyles.Integer,System.Globalization.CultureInfo.InvariantCulture,out int n)?n:throw new InvalidDataException(key+" no es válido."):initial;
        double Real(string key,double initial)=>values.TryGetValue(key,out string? v)?double.TryParse(v,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out double n)?n:throw new InvalidDataException(key+" no es válido."):initial;
        T Mode<T>(string key,(string Text,T Value)[] modes,T initial)
        {if(!values.TryGetValue(key,out string? v))return initial;foreach(var m in modes)if(m.Text==v.Trim('"'))return m.Value;throw new InvalidDataException(key+" tiene un modo desconocido: "+v);}
        int[] List(string key)=>!values.TryGetValue(key,out string? v)?[]:v.StartsWith('[')&&v.EndsWith(']')?v[1..^1].Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)
            .Select(x=>int.TryParse(x,out int n)?n:throw new InvalidDataException(key+" no es válido.")).ToArray():throw new InvalidDataException(key+" no es una lista.");
        var skipped=new List<string>();var known=present.ToHashSet();
        int[] Pool(string key){var all=List(key).Distinct().ToArray();var kept=all.Where(known.Contains).ToArray();if(kept.Length<all.Length)skipped.Add((all.Length-kept.Length)+" especies que no están en el juego");return kept;}
        var features=new List<PokeFeurFeature>();
        foreach(var f in PokeFeurOptions.Catalog)if(On(f.Section+".active")){if(PokeFeurOptions.IsFeatureAvailable(f.Feature))features.Add(f.Feature);else skipped.Add(f.Label);}
        var options=new PokeFeurOptions
        {
            Seed=0,Randomizer=On("randomizer.active"),
            Visible=Mode("randomizer.visible_mode",[("vanilla",PokeFeurVisibleMode.Vanilla),("random",PokeFeurVisibleMode.Random),("zone",PokeFeurVisibleMode.Zone),("global",PokeFeurVisibleMode.Global),("decouverte",PokeFeurVisibleMode.Discovery),("decouverte_random",PokeFeurVisibleMode.RandomDiscovery)],PokeFeurVisibleMode.Vanilla),
            Battle=Mode("randomizer.battle_mode",[("vanilla",PokeFeurBattleMode.Vanilla),("random",PokeFeurBattleMode.Random),("zone",PokeFeurBattleMode.Zone),("global",PokeFeurBattleMode.Global)],PokeFeurBattleMode.Random),
            VisiblePool=Pool("randomizer.visible_pool"),BattlePool=Pool("randomizer.battle_pool"),
            Caps=On("exp_level_cap.active"),CapMode=Mode("exp_level_cap.mode",[("story_gym_league",PokeFeurCapMode.StoryGymLeague),("receiver_vs_defeated",PokeFeurCapMode.ReceiverVsDefeated)],PokeFeurCapMode.StoryGymLeague),
            ExpRuntime=On("exp_runtime.active")&&On("exp_runtime.enabled",true),ExpMultiplier=Real("exp_runtime.multiplier",1),ExpShare=On("exp_share.enabled",true),Features=features,
            ShinyBoost=Number("overworld_shiny.boosted_percentage",0),FullyUncap=On("uncap_level.fully",true),GlimwoodSpawns=Number("glimwood_overworld.maximum_spawns",1),KeepFishingChain=On("fishing_tweaks.keep_chain_after_brilliant",true),
        };
        if(List("exp_level_cap.story_caps") is {Length:>0} caps)options=options with{StoryCaps=caps};
        ignored=skipped.Distinct().ToArray();
        return options.Normalize(present) with{Seed=0};
    }
}
