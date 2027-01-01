using System.IO;
using System.Text.Json.Nodes;
using pk3DS.Core.NDS;
using ThreeDS.Progressive.Services.RomAnalysis;

namespace ThreeDS.Progressive.Services.Nds;

/// <summary>One value of the clean game and of the ROM.</summary>
internal sealed record NdsValue(string Key,int Entry,string Local,int Old,int New,NdsValueKind Kind);
/// <param name="Exact">Recipe operations that give the clean game the values of the ROM.</param>
internal sealed record NdsChanges(string Key,string Title,int Values,IReadOnlyList<JsonObject> Exact,IReadOnlyList<string> Excluded);
internal sealed record NdsRomReport(string Game,IReadOnlyList<NdsChanges> Parts,IReadOnlyList<AnalysisFile> Files,IReadOnlyList<string> Notes)
{
    internal bool HasChanges=>Parts.Any(p=>p.Values>0);
}

/// <summary>
/// Compares a DS ROM with the clean game through the tables the editors know, and builds the operations that repeat it. Every operation is
/// applied to a clean game in memory as it is found, so what the report includes is what the profile gives. Both ROMs are only read.
/// </summary>
internal sealed class NdsRomAnalysis:IDisposable
{
    internal static readonly (string Key,NdsSection Section)[] Sections=
    [
        ("pokemon",NdsSection.Pokemon),("moves",NdsSection.Moves),("evolutions",NdsSection.Evolutions),("learnsets",NdsSection.Learnsets),("egg-moves",NdsSection.EggMoves),("tm-moves",NdsSection.MoveLists),
        ("machines",NdsSection.Machines),("tutors",NdsSection.Tutors),("trainers",NdsSection.Trainers),("encounters",NdsSection.Encounters),("statics",NdsSection.Statics),("trades",NdsSection.Trades),
        ("starters",NdsSection.Starters),("field-items",NdsSection.FieldItems),("items",NdsSection.Items),("pickup",NdsSection.Pickup),("shops",NdsSection.Shops),("facilities",NdsSection.Facilities),("maps",NdsSection.Maps),
    ];
    private static readonly Dictionary<string,string> FieldTables=new(){["pokemon"]=Gen5Profile.PokemonStats,["moves"]=Gen5Profile.Moves,["trainers"]=Gen5Profile.TrainerData,["encounters"]=Gen5Profile.WildPokemon,["trades"]=Gen5Profile.Trades};
    private readonly string _clean,_hack;
    private readonly Func<NdsSession> _open;
    // What only a DS ROM has: tables by file, scripts and code.
    private readonly NdsProject? _hackRom,_cleanRom;
    private readonly bool _anyBase;
    private readonly IReadOnlyDictionary<NdsSection,string> _refused,_notes;
    private readonly Dictionary<NdsSection,Dictionary<string,NdsCell>> _located=[];
    private readonly HashSet<string> _skipped=[];
    /// <summary>The clean game with the tables of the ROM over it.</summary>
    internal NdsSession Hack {get;}
    internal NdsSession Clean {get;}
    internal Dictionary<string,IReadOnlyList<NdsValue>> Values {get;}=[];
    internal string GameCode=>Hack.GameCode;

    internal NdsRomAnalysis(string clean,string hack,bool anyBase=false){_clean=clean;_anyBase=anyBase;_hack=hack;Hack=_hackRom=NdsProject.OpenOver(clean,hack,out _refused,out _notes,anyBase);Clean=_cleanRom=NdsProject.Open(clean,anyBase);_open=()=>NdsProject.Open(_clean,_anyBase);}
    /// <summary>A mod of Brilliant Diamond or Shining Pearl over the game it changes.</summary>
    internal NdsRomAnalysis(Bdsp.BdspSession game,string mod){_clean=game.Files.Root;_hack=mod;var hack=game.OpenOver(mod);Hack=hack;_refused=new Dictionary<NdsSection,string>();_notes=new Dictionary<NdsSection,string>();Clean=game.Clean();_open=game.Clean;}
    public void Dispose(){Hack.Dispose();Clean.Dispose();}
    /// <summary>A section as the ROM has it. What scripts hold is found by its context, never read at a fixed position.</summary>
    internal Dictionary<string,NdsCell> Of(NdsSection section)=>_located.TryGetValue(section,out var cells)?cells:_located[section]=Locate(section);
    private Dictionary<string,NdsCell> Locate(NdsSection section)
    {
        if(_hackRom is not {} hackRom||_cleanRom is not {} cleanRom||section is not (NdsSection.Statics or NdsSection.Starters))return Read(Hack,section);
        var clean=Read(Clean,section);IReadOnlyDictionary<string,int> found;
        if(section==NdsSection.Statics)found=NdsScriptLocator.Statics(GameCode,Hack.MaxSpecies,cleanRom.Table(Gen5Profile.Scripts),hackRom.Table(Gen5Profile.Scripts));
        else
        {
            var starters=hackRom.FindStarters(cleanRom);found=starters is null||starters.Distinct().Count()!=3?new Dictionary<string,int>():starters.Select((s,i)=>("0:Starter"+(i+1),s)).ToDictionary(x=>x.Item1,x=>x.s);
            // The item of the starter is in a script: it is only read where that script has not moved.
            if(found.Count>0&&hackRom.ReadStarterProblem() is null&&Read(Hack,section).TryGetValue("0:Item",out var item))found=found.Append(new("0:Item",item.Value)).ToDictionary(p=>p.Key,p=>p.Value);
        }
        return clean.Where(p=>found.ContainsKey(p.Key)).ToDictionary(p=>p.Key,p=>p.Value with{Value=found[p.Key]});
    }

    internal static bool Expected(Exception e)=>e is IOException or InvalidDataException or ArgumentException or InvalidOperationException or NotSupportedException or KeyNotFoundException or IndexOutOfRangeException or OverflowException;
    /// <summary>Whether a file is a ROM of this game with the original tables, the base every value is compared with.</summary>
    internal static bool IsClean(string path,string gameCode)
    {
        try{using var p=NdsProject.Open(path,false);return p.Identity.Profile.GameCode==gameCode;}
        catch(Exception e)when(Expected(e)){return false;}
    }
    internal static string CodeOf(string path){using var rom=NdsRom.Open(path);return NdsIdentity.Profiles.FirstOrDefault(p=>p.GameCode==rom.Header.GameCode&&p.Version==rom.Header.Version)?.GameCode??throw new InvalidDataException($"Juego de NDS no admitido: {rom.Header.GameCode} revisión {rom.Header.Version} ({rom.Header.Title}).");}

    /// <summary>A section of a project as values by key; the level-up moves by position, whatever the length of the list.</summary>
    internal static Dictionary<string,NdsCell> Read(NdsSession p,NdsSection section)
    {
        if(section==NdsSection.Learnsets)return p.ReadAllLearnsets().SelectMany(l=>l.Value.OrderBy(m=>m.Level).SelectMany((m,i)=>new[]
        {
            new NdsCell(l.Key,Name(p,l.Key),"","Movimiento",i+".Move",m.Move,1,p.MoveNames.Count-1,NdsValueKind.Move),new NdsCell(l.Key,Name(p,l.Key),"","Nivel",i+".Level",m.Level,1,pk3DS.Core.Randomizers.ReminderLevels.IsMarked(m.Level)?0x164:100,NdsValueKind.Number)
        })).ToDictionary(c=>c.Key);
        return (section==NdsSection.Trainers?p.ReadTrainerFields():p.Read(section)).ToDictionary(c=>c.Key);
    }
    private static string Name(NdsSession p,int species)=>species<p.SpeciesNames.Count?p.SpeciesNames[species]:"#"+species;

    internal NdsRomReport Run(Action<string>? progress=null,CancellationToken token=default)
    {
        var parts=new List<NdsChanges>();var notes=new List<string>();using var made=_open();
        if(made is Bdsp.BdspSession bdsp&&Hack is Bdsp.BdspSession mod)
        {
            // First of all: one of them adds a product to the shops.
            Values["tweaks"]=[];var exact=new List<JsonObject>();
            if(mod.Data.FindTweaks() is {} tweaks){var p=bdsp.PreviewTweaks(tweaks);bdsp.Apply(p);exact.Add(p.Recipe);}
            parts.Add(new("tweaks","Mecánicas",exact.Count,exact,[]));
        }
        // The starters bring those of the rival with them, and his teams may have been changed later.
        foreach(var (key,section) in made is Bdsp.BdspSession?[..Sections.OrderBy(s=>s.Section==NdsSection.Starters?0:1)]:Sections)
        {
            token.ThrowIfCancellationRequested();string title=NdsProject.SectionName(section);progress?.Invoke("Comparando "+title.ToLowerInvariant()+"…");
            if(made.SectionProblem(section) is not null)continue;
            if(_refused.TryGetValue(section,out string? why)){parts.Add(new(key,title,0,[],["No se pueden leer: "+why+"."]));continue;}
            try{parts.Add(Part(made,key,section,title,token));}
            catch(Exception e)when(Expected(e)){parts.Add(new(key,title,0,[],["No se pueden leer: "+e.Message]));}
        }
        progress?.Invoke("Revisando el resto de la ROM…");var files=Files(made,notes,token);
        return new(NdsProfiles.GameOf(GameCode),parts,files,notes);
    }

    private NdsChanges Part(NdsSession session,string key,NdsSection section,string title,CancellationToken token)
    {
        var made=session;var rom=session as NdsProject;var old=Read(made,section);var now=Of(section);var excluded=new List<string>();var exact=new List<JsonObject>();
        Values[key]=now.Where(p=>old.ContainsKey(p.Key)).Select(p=>new NdsValue(p.Key,p.Value.Entry,p.Value.Local,old[p.Key].Value,p.Value.Value,old[p.Key].Kind)).ToArray();
        void Do(NdsPreview p){if(p.Result.Changes.Count==0)return;made.Apply(p);exact.Add(p.Recipe);}
        if(_notes.TryGetValue(section,out string? note))excluded.Add(note);
        void Skip(string cell,string text){_skipped.Add(key+"|"+cell);excluded.Add(text);}
        // A batch is refused as a whole: the records that cause it are found by halves and left out with their reason.
        void Batch<T>(IReadOnlyList<(int Entry,string Name,T Value)> all,Func<IReadOnlyList<T>,NdsPreview> make)
        {
            var good=new List<T>();Try(all);if(good.Count>0)Do(make(good));
            void Try(IReadOnlyList<(int Entry,string Name,T Value)> some)
            {
                token.ThrowIfCancellationRequested();if(some.Count==0)return;
                try{make(some.Select(x=>x.Value).ToArray());good.AddRange(some.Select(x=>x.Value));}
                catch(Exception e)when(e is ArgumentException or InvalidDataException or InvalidOperationException)
                {
                    if(some.Count==1){Skip(some[0].Entry.ToString(),some[0].Name+": "+e.Message);return;}
                    Try(some.Take(some.Count/2).ToArray());Try(some.Skip(some.Count/2).ToArray());
                }
            }
        }
        if(section==NdsSection.Learnsets)
        {
            var before=made.ReadAllLearnsets();int limit=made.LearnsetLimit,cut=0;
            var wanted=Hack.ReadAllLearnsets().Where(p=>before.TryGetValue(p.Key,out var b)&&!b.SequenceEqual(p.Value)).Select(p=>
            {
                if(p.Value.Count<=limit)return p;
                // The ROM changes the code to hold longer lists. What goes first is what a Pokémon only gets back from the Move Reminder:
                // the oldest moves of level 1.
                var list=p.Value.OrderBy(m=>m.Level).ToList();while(list.Count>limit&&list.Count(m=>m.Level<=1)>1)list.RemoveAt(0);
                if(list.Count<=limit){cut++;_skipped.Add(key+"|"+p.Key);}return KeyValuePair.Create(p.Key,(IReadOnlyList<NdsLearnsetMove>)list);
            }).ToArray();
            if(cut>0)excluded.Add(cut+" Pokémon tienen más de "+limit+" movimientos por nivel, el máximo del juego: se quitan los primeros de nivel 1 que sobran.");
            Batch(wanted.Select(p=>(p.Key,Name(Hack,p.Key),p)).ToArray(),x=>made.PreviewLearnsets("Movimientos por nivel",x.ToDictionary(p=>p.Key,p=>p.Value)));
        }
        else
        {
            // The extra teams of a trainer have to exist before their Pokémon can be written.
            if(section==NdsSection.Trainers&&now.Values.Where(c=>c.Local=="Teams"&&old.TryGetValue(c.Key,out var o)&&o.Value!=c.Value).ToDictionary(c=>c.Key,c=>c.Value) is {Count:>0} teams)
            {
                Do(made.PreviewTrainerEdits(teams));old=Read(made,section);
                Values[key]=now.Where(p=>old.ContainsKey(p.Key)).Select(p=>new NdsValue(p.Key,p.Value.Entry,p.Value.Local,old[p.Key].Value,p.Value.Value,old[p.Key].Kind)).ToArray();
            }
            var groups=new List<(int,string,Dictionary<string,int>)>();
            // An added nurse is repeated further down, not value by value.
            foreach(var g in now.Values.Where(c=>section!=NdsSection.Maps||!c.EntryName.Contains("· DR_NURSE_",StringComparison.Ordinal)).GroupBy(c=>c.Entry))
            {
                var first=g.First();string name=section==NdsSection.Trainers?"Entrenador "+g.Key+" ("+first.EntryName+")":first.EntryName;
                var here=g.Where(c=>old.ContainsKey(c.Key)).ToArray();if(here.Length==0){Skip(g.Key.ToString(),name+": no existe en el juego limpio.");continue;}
                var edits=here.Where(c=>c.Value!=old[c.Key].Value).ToDictionary(c=>c.Key,c=>c.Value);
                if(section==NdsSection.Trainers)Team(g.Key,here.ToDictionary(c=>c.Local,c=>c.Value),old,edits);
                foreach(var bad in edits.Where(e=>e.Value<old[e.Key].Min||e.Value>old[e.Key].Max).ToArray())
                {edits.Remove(bad.Key);Skip(bad.Key,name+" · "+old[bad.Key].Field+": el juego limpio no tiene el valor "+bad.Value+".");}
                if(g.Count()>here.Length&&key!="encounters")excluded.Add(name+": tiene "+(g.Count()-here.Length)+" valores más que en el juego limpio.");
                if(edits.Count>0)groups.Add((g.Key,name,edits));
            }
            foreach(var gone in old.Values.Where(c=>key!="encounters"&&!now.ContainsKey(c.Key)).GroupBy(c=>c.Entry))excluded.Add(gone.First().EntryName+(section is NdsSection.Statics or NdsSection.Starters?": no se encuentra en los scripts de la ROM.":": tiene "+gone.Count()+" valores menos que en el juego limpio."));
            // The ground, the nurses and the wild Pokémon of another zone are not values the clean game has.
            if(section==NdsSection.Maps&&Hack is Bdsp.BdspSession there&&made is Bdsp.BdspSession clean)
                groups.AddRange(there.Data.MapChangesSince(clean.Data).GroupBy(e=>int.Parse(e.Key.Split(':')[0])).Select(g=>(g.Key,"Zona "+g.Key,g.ToDictionary(e=>e.Key,e=>e.Value))));
            Batch(groups,x=>{var all=x.SelectMany(d=>d).ToDictionary(p=>p.Key,p=>p.Value);return section==NdsSection.Trainers?made.PreviewTrainerEdits(all):made.PreviewEdits(section,all);});
        }
        if(rom is not null&&FieldTables.TryGetValue(key,out string? table)&&rom.HasTable(table))
        {
            var edits=NdsRecordFields.Differences(made.Generation,made.MaxSpecies,table,rom.Table(table),_hackRom!.Table(table),out _);
            // A species left out of the cells would come back here as the bytes of its slot.
            if(key=="encounters"){var zones=_skipped.Where(k=>k.StartsWith("encounters|",StringComparison.Ordinal)).Select(k=>k["encounters|".Length..].Split(':')[0]).ToHashSet();foreach(string k in edits.Keys.Where(k=>zones.Contains(Zone(k,made.Generation).ToString())).ToArray())edits.Remove(k);}
            if(edits.Count>0)Do(made.PreviewFields(table,edits));
            // The rate of a zone turns its kinds of encounter on and off, so what is missing is only known now.
            if(key=="encounters"){var after=Read(made,section);int zones=now.Values.Where(c=>!after.ContainsKey(c.Key)).Concat(after.Values.Where(c=>!now.ContainsKey(c.Key))).Select(c=>c.Entry).Distinct().Count();if(zones>0)excluded.Add((zones==1?"1 zona tiene":zones+" zonas tienen")+" huecos que la ROM quita o añade: esos se quedan como en el juego limpio.");}
        }
        int values=exact.Sum(Count);
        return new(key,title,values,exact,excluded);
    }
    private static int Zone(string key,int generation){var p=key.Split(':');int file=int.Parse(p[0]);return generation==5?file*4+int.Parse(p[1])/232:file;}
    internal static int Count(JsonObject op)=>(op["Edits"] as JsonObject)?.Count??(op["Sets"] as JsonObject)?.Count??1;

    /// <summary>What the trainer editor asks for: only members of the team, items and moves only when the team has them, and the form with every new species.</summary>
    private static void Team(int id,Dictionary<string,int> now,Dictionary<string,NdsCell> old,Dictionary<string,int> edits)
    {
        foreach(string key in edits.Keys.ToArray())
        {
            string local=key[(key.IndexOf(':')+1)..];if(local[0]!='P')continue;
            if(local[1]-'0'>=now["Count"]||local.EndsWith(".Item",StringComparison.Ordinal)&&now["HasItems"]==0||local.Contains(".Move",StringComparison.Ordinal)&&now["HasMoves"]==0)edits.Remove(key);
        }
        for(int i=0;i<now["Count"];i++)if(edits.ContainsKey($"{id}:P{i}.Species"))edits[$"{id}:P{i}.Form"]=now[$"P{i}.Form"];
        // Brilliant Diamond and Shining Pearl store both, and a new species or level brings its own unless they are given.
        if(!now.ContainsKey("P0.Nature"))return;
        for(int i=0;i<now["Count"];i++)
        {
            bool species=edits.ContainsKey($"{id}:P{i}.Species");
            foreach(string field in species?["Ability","Gender","Move1","Move2","Move3","Move4"]:edits.ContainsKey($"{id}:P{i}.Level")?["Move1","Move2","Move3","Move4"]:Array.Empty<string>())
                if(now.TryGetValue($"P{i}.{field}",out int v))edits[$"{id}:P{i}.{field}"]=v;
        }
    }

    /// <summary>Values of the ROM a made project does not have, by part, among those the analysis says it repeats.</summary>
    internal IEnumerable<(string Key,int Wrong,int All)> Compare(NdsSession made,Func<string,bool>? only=null)
    {
        foreach(var (key,section) in Sections)
        {
            if(!Values.ContainsKey(key))continue;
            var clean=Read(made,section);var hack=Of(section);int all=0,wrong=0;
            foreach(var c in hack.Values)
            {
                if(_skipped.Contains(key+"|"+c.Entry)||_skipped.Contains(key+"|"+c.Key)||!clean.TryGetValue(c.Key,out var v)&&section!=NdsSection.Learnsets||only is not null&&!only(key+"|"+c.Local))continue;
                if(section==NdsSection.Trainers&&c.Local[0]=='P'&&(c.Local[1]-'0'>=hack[c.Entry+":Count"].Value))continue;
                all++;if(v is null||v.Value!=c.Value)wrong++;
            }
            yield return (key,wrong,all);
        }
    }
    /// <summary>Records of each table whose bytes are not those of the ROM.</summary>
    internal IEnumerable<(string Table,int Different,int All)> CompareTables(NdsProject made)
    {
        foreach(string key in made.TablePaths.Keys)
        {
            var a=made.Table(key).Files;var b=_hackRom!.Table(key).Files;int n=Math.Max(a.Count,b.Count),different=0;
            var headsA=key=="TrainerPokemon"?made.Table("TrainerData").Files:null;var headsB=headsA is null?null:_hackRom.Table("TrainerData").Files;
            for(int i=0;i<n;i++)if(i>=a.Count||i>=b.Count||!a[i].AsSpan().SequenceEqual(b[i])&&!Read(made,key,a[i],headsA,i).SequenceEqual(Read(_hackRom,key,b[i],headsB,i)))different++;
            yield return (key,different,n);
        }
        // Tools leave old data or padding after what the game reads: the members of a team, a list up to its end mark, and zeros at the end.
        static ReadOnlySpan<byte> Read(NdsProject p,string key,byte[] record,IReadOnlyList<byte[]>? heads,int index)
        {
            int length=record.Length;
            if(heads is not null&&index<heads.Count&&heads[index].Length>3)length=Math.Min(length,heads[index][3]*p.TeamMemberSize(heads[index][0]));
            if(key=="Learnsets"){int step=p.Generation==5?4:2;for(int at=0;at+2<=length;at+=step)if(record[at]==0xFF&&record[at+1]==0xFF){length=at;break;}}
            return record.AsSpan(0,length).TrimEnd((byte)0);
        }
    }

    private IReadOnlyList<AnalysisFile> Files(NdsSession session,List<string> notes,CancellationToken token)
    {
        if(session is Bdsp.BdspSession mod)return mod.Differences((Bdsp.BdspSession)Hack,token);
        var made=(NdsProject)session;
        var list=new List<AnalysisFile>();using var clean=NdsRom.Open(_clean);using var hack=NdsRom.Open(_hack);
        var tables=CompareTables(made).ToDictionary(t=>made.TablePaths[t.Table],t=>t);var before=clean.Files.Where(f=>!string.IsNullOrEmpty(f.Path)).GroupBy(f=>f.Path).ToDictionary(g=>g.Key,g=>g.First());
        foreach(var f in hack.Files.Where(f=>!string.IsNullOrEmpty(f.Path)))
        {
            token.ThrowIfCancellationRequested();
            if(!before.TryGetValue(f.Path,out var c)){list.Add(new(f.Path,AnalysisFileState.NotIncluded,"Archivos nuevos","El juego limpio no los tiene."));continue;}
            if(tables.TryGetValue(f.Path,out var t))
            {
                if(t.Different>0)list.Add(new(f.Path,t.Table is "Text" or "TextStrings" or "TextStory" or "Scripts" or "PokemonGraphics" or "StarterGraphics"?AnalysisFileState.NotIncluded:AnalysisFileState.Partial,What(t.Table),
                    t.Different+" de "+t.All+" registros tienen datos que el perfil no lleva."));
                continue;
            }
            if(f.Length!=c.Length||!hack.ReadFile(f).AsSpan().SequenceEqual(clean.ReadFile(c)))list.Add(new(f.Path,AnalysisFileState.NotIncluded,"Otros archivos del juego","Gráficos, mapas, sonido u otros datos sin editor."));
        }
        static byte[]? Try(Func<byte[]> read){try{return read();}catch(InvalidDataException){return null;}}
        if(!(Try(hack.ReadArm9)??[]).AsSpan().SequenceEqual(Try(clean.ReadArm9)??[]))list.Add(new("arm9",AnalysisFileState.NotIncluded,"Código del juego","Los cambios de código no se copian, solo las tablas que contiene."));
        foreach(var o in hack.Overlays)
        {
            token.ThrowIfCancellationRequested();if(!clean.Overlays.Any(x=>x.Id==o.Id)){list.Add(new("overlay "+o.Id,AnalysisFileState.NotIncluded,"Código del juego","Código nuevo."));continue;}
            if(!(Try(()=>hack.ReadOverlay(o.Id))??[]).AsSpan().SequenceEqual(Try(()=>clean.ReadOverlay(o.Id))??[]))list.Add(new("overlay "+o.Id,AnalysisFileState.NotIncluded,"Código del juego","Los cambios de código no se copian, solo las tablas que contiene."));
        }
        if(Hack.Source.TypeNames.Count>0&&_hackRom!.Table(Hack.Generation==4?Gen4Profile.Text:Gen5Profile.TextStrings).Files.Count!=made.Table(Hack.Generation==4?Gen4Profile.Text:Gen5Profile.TextStrings).Files.Count)notes.Add("La ROM añade textos al juego: los nombres nuevos no se repiten.");
        return list;
    }
    private static string What(string table)=>table switch
    {
        "Text" or "TextStrings" or "TextStory"=>"Textos","Scripts"=>"Scripts de los mapas","PokemonGraphics" or "StarterGraphics"=>"Gráficos","PokemonStats"=>"Datos de los Pokémon","TrainerData" or "TrainerPokemon"=>"Entrenadores",
        "WildPokemon"=>"Pokémon salvajes","Moves"=>"Movimientos","Learnsets"=>"Movimientos por nivel","Evolutions"=>"Evoluciones","EggMoves"=>"Movimientos huevo","Trades"=>"Intercambios","ShopItems"=>"Tiendas",_=>table,
    };

    internal JsonObject Recipe(IEnumerable<JsonObject> operations)=>new(){["Format"]=Hack.RecipeFormat,["Version"]=1,["Game"]=GameCode,["Title"]=Hack.Game,["Operations"]=new JsonArray(operations.Select(o=>(JsonNode?)o.DeepClone()).ToArray())};
}

/// <summary>What characterizes one part of a ROM and how it can be drawn again. <see cref="Draw"/> runs over the values of the ROM.</summary>
internal sealed record NdsTrait(string Key,string Title,IReadOnlyList<string> Kept,string? Rule,RuleConfidence Confidence,IReadOnlyList<string> Evidence,IReadOnlyList<JsonObject> Draw)
{
    internal TraitChoice Default=>Rule is not null&&Confidence==RuleConfidence.High?TraitChoice.Randomize:TraitChoice.Keep;
}

/// <summary>
/// The rules of <see cref="RuleInference"/> for DS. A table with no random pattern is kept, and species, items and moves can still be drawn
/// again when the user chooses it: then the new species have a strength similar to the ones the ROM put there.
/// </summary>
internal static class NdsRuleInference
{
    private const double Most=.75;
    private static double Share<T>(IReadOnlyCollection<T> all,Func<T,bool> test)=>all.Count==0?0:(double)all.Count(test)/all.Count;
    private static string Percent(double v)=>Math.Round(v*100).ToString("0")+" %";

    internal static IReadOnlyList<NdsTrait> Deduce(NdsRomAnalysis a,NdsRomReport report)
    {
        var hack=a.Hack;var stats=a.Of(NdsSection.Pokemon);int Stat(int s,string local)=>stats.TryGetValue(s+":"+local,out var c)?c.Value:0;
        int Bst(int s)=>Enumerable.Range(0,6).Sum(i=>Stat(s,"Stat"+i));
        int newest=hack.Species.Generations;
        // Recipes are built by the project's own previews, so they are what the editors would record.
        static JsonObject Op(NdsPreview p)=>p.Recipe;

        NdsTrait Of(NdsChanges part)
        {
            var values=a.Values[part.Key];var changed=values.Where(v=>v.Old!=v.New).ToArray();var kept=new List<string>();var evidence=new List<string>();var draw=new List<JsonObject>();string? rule=null;var confidence=RuleConfidence.High;
            NdsTrait Done(){if(kept.Count==0&&rule is null)kept.Add(part.Values==1?"El único valor que cambia.":"Los "+part.Values+" valores que cambian.");return new(part.Key,part.Title,kept,rule,confidence,evidence,draw);}
            void Undetermined()=>confidence=RuleConfidence.Undetermined;
            (bool Similar,int Generations,bool Legends,bool Mythicals) Species(IReadOnlyCollection<(int Old,int New)> pairs)
            {
                var moved=pairs.Where(p=>p.Old!=p.New&&p.New>0).ToArray();double share=Share(pairs,p=>p.Old!=p.New);int kinds=moved.Select(p=>p.New).Distinct().Count();
                // The same species replaced by many different ones is a draw; a design repeats its choices.
                var fan=moved.GroupBy(p=>p.Old).Where(g=>g.Count()>=5).Select(g=>g.Select(p=>p.New).Distinct().Count()/(double)g.Count()).ToArray();double variety=fan.Length==0?(kinds>=Math.Max(3,moved.Length*.5)?1:0):fan.Average();
                bool random=share>=.85&&variety>=.6;if(!random)Undetermined();
                var spread=moved.Where(p=>Bst(p.Old)>0).Select(p=>Math.Abs(Bst(p.New)-Bst(p.Old))/(double)Bst(p.Old)).Order().ToArray();bool similar=!random||spread.Length==0||spread[(int)(spread.Length*.9)]<=.35;
                bool legends=moved.Any(p=>hack.Species.IsLegendary(p.New)&&!hack.Species.IsMythical(p.New)),mythicals=moved.Any(p=>hack.Species.IsMythical(p.New));
                int generations=0;foreach(var p in moved)generations|=1<<hack.Species.GenerationOf(p.New)-1;
                if(moved.Length<150)generations=0;else for(int g=1;g<=newest;g++)if(moved.Count(p=>hack.Species.GenerationOf(p.New)==g)<moved.Length*.01)generations&=~(1<<g-1);
                if(generations==(1<<newest)-1)generations=0;
                evidence.Add("Cambia de especie el "+Percent(share)+", con "+kinds+" especies distintas.");if(generations!=0)evidence.Add("Generaciones: "+string.Join(", ",Enumerable.Range(1,newest).Where(g=>(generations>>g-1&1)==1))+".");
                evidence.Add(legends||mythicals?"Aparecen legendarios.":"No aparecen legendarios.");evidence.Add(random?similar?"El poder de las especies se parece al original.":"El poder de las especies no sigue al original.":"Las especies nuevas tendrían un poder parecido a las de la ROM.");
                return (similar,generations,legends,mythicals);
            }
            double Moved(string prefix)=>Share(values.Where(v=>v.Local.StartsWith(prefix,StringComparison.Ordinal)).ToArray(),v=>v.Old!=v.New);
            int Kinds(string prefix)=>changed.Where(v=>v.Local.StartsWith(prefix,StringComparison.Ordinal)).Select(v=>v.New).Distinct().Count();
            switch(part.Key)
            {
                case "pokemon":
                {
                    bool abilities=Moved("Ability1")>=Most&&Kinds("Ability")>50,types=Moved("Type1")>=.7,items=Moved("Item")>=.6&&Kinds("Item")>40;
                    var rows=values.Where(v=>v.Local.StartsWith("Stat",StringComparison.Ordinal)).GroupBy(v=>v.Entry).ToArray();bool shuffled=Share(rows,g=>g.Any(v=>v.Old!=v.New))>=Most&&Share(rows,g=>g.Sum(v=>v.Old)==g.Sum(v=>v.New))>=.95;
                    if(abilities)evidence.Add("Habilidades: cambia el "+Percent(Moved("Ability1"))+".");if(types)evidence.Add("Tipos: cambia el "+Percent(Moved("Type1"))+".");if(items)evidence.Add("Objetos que llevan los salvajes: cambia el "+Percent(Moved("Item"))+".");if(shuffled)evidence.Add("Las estadísticas de cada Pokémon se reparten de otra forma.");
                    if(evidence.Count==0)return Done();
                    rule="Datos aleatorios de los Pokémon";kept.Add("El resto de los datos de cada Pokémon.");
                    draw.Add(Op(a.Clean.PreviewData("Randomizar Pokémon",NdsSection.Pokemon,new(0){Abilities=abilities,Types=types,WildHeldItems=items,Stats=shuffled?NdsStatsMode.Shuffle:NdsStatsMode.Keep,AllowWonderGuard=changed.Any(v=>v.Local.StartsWith("Ability",StringComparison.Ordinal)&&v.New==25)})));return Done();
                }
                case "moves":
                {
                    if(Moved("Type")<.7)return Done();
                    rule="Tipos aleatorios de los movimientos";evidence.Add("Cambia el tipo del "+Percent(Moved("Type"))+".");kept.Add("Potencia, precisión y PP.");draw.Add(Op(a.Clean.PreviewData("Randomizar movimientos",NdsSection.Moves,new(0){MoveTypes=true})));return Done();
                }
                case "evolutions":
                {
                    int methods=changed.Count(v=>v.Local.EndsWith(".Method",StringComparison.Ordinal)||v.Local.EndsWith(".Param",StringComparison.Ordinal));if(methods>0)kept.Add("Los métodos y niveles de evolución: "+(methods==1?"cambia 1 valor.":"cambian "+methods+" valores."));
                    var species=values.Where(v=>v.Local.EndsWith(".Species",StringComparison.Ordinal)&&v.Old>0&&v.New>0).ToArray();if(Share(species,v=>v.Old!=v.New)<Most)return Done();
                    rule="Evoluciones a especies aleatorias";evidence.Add("Cambia de especie el "+Percent(Share(species,v=>v.Old!=v.New))+" de las evoluciones.");draw.Add(Op(a.Clean.PreviewData("Randomizar evoluciones",NdsSection.Evolutions,new(0){RandomEvolutions=true})));return Done();
                }
                case "learnsets" or "egg-moves":
                {
                    var moves=values.Where(v=>v.Kind==NdsValueKind.Move).ToArray();double share=Share(moves,v=>v.Old!=v.New);
                    double Own(Func<NdsValue,int> pick)=>Share(moves,v=>MoveType(pick(v)) is var t&&(t==Stat(v.Entry,"Type1")||t==Stat(v.Entry,"Type2")));double own=Own(v=>v.New);
                    if(part.Key=="learnsets")kept.Add("Los niveles y la cantidad de movimientos de cada lista.");rule=part.Key=="learnsets"?"Movimientos por nivel aleatorios":"Movimientos huevo aleatorios";
                    // Designed lists shift positions, so a high share alone says little: a random list also draws from the whole game.
                    if(share<.9||moves.Select(v=>v.New).Distinct().Count()<hack.MoveNames.Count*.75||own>Own(v=>v.Old)*.9&&own>.4)Undetermined();
                    evidence.Add("Cambia el "+Percent(share)+" de los movimientos; el "+Percent(own)+" son del tipo del Pokémon.");
                    var o=new NdsDataOptions(0){SameTypePercent=(int)Math.Round(own*100)};
                    draw.Add(part.Key=="learnsets"?Op(a.Clean.PreviewData("Randomizar movimientos por nivel",NdsSection.Learnsets,o with{Learnsets=NdsLearnsetMode.Random})):Op(a.Clean.PreviewData("Randomizar movimientos huevo",NdsSection.EggMoves,o with{EggMoves=NdsLearnsetMode.Random})));return Done();
                }
                case "tm-moves":
                {
                    bool tms=Moved("TM")>=.8,tutors=Moved("Tutor")>=.8;if(!tms&&!tutors)return Done();
                    rule="Movimientos aleatorios de "+(tms&&tutors?"las MT y los tutores":tms?"las MT":"los tutores");evidence.Add("Cambia el "+Percent(Share(values.ToArray(),v=>v.Old!=v.New))+" de los movimientos.");draw.Add(Op(a.Clean.PreviewData("Randomizar MT y tutores",NdsSection.MoveLists,new(0){RandomTmMoves=tms,RandomTutorMoves=tutors})));return Done();
                }
                case "machines" or "tutors":
                {
                    double share=Share(values.ToArray(),v=>v.Old!=v.New),on=Share(values.ToArray(),v=>v.New==1);if(share<.25)return Done();
                    int percent=Math.Clamp((int)Math.Round(on*100),1,100);rule="Compatibilidad aleatoria";evidence.Add("Cambia el "+Percent(share)+"; cada Pokémon aprende el "+Percent(on)+".");
                    draw.Add(Op(a.Clean.PreviewData("Randomizar compatibilidad",part.Key=="machines"?NdsSection.Machines:NdsSection.Tutors,part.Key=="machines"?new(0){Machines=on>.97?NdsMachineMode.Full:NdsMachineMode.Random,MachinePercent=percent}:new(0){Tutors=on>.97?NdsMachineMode.Full:NdsMachineMode.Random,TutorPercent=percent})));return Done();
                }
                case "encounters":
                {
                    int levels=changed.Count(v=>v.Local.Contains("Level",StringComparison.Ordinal)||v.Local.Contains("Grass.L",StringComparison.Ordinal));kept.Add(levels>0?"Los niveles: "+levels+(levels==1?" cambia.":" cambian."):"Los niveles y las zonas.");
                    var s=Species(values.Where(v=>v.Local.EndsWith("Species",StringComparison.Ordinal)&&(v.Old>0||v.New>0)).Select(v=>(v.Old,v.New)).ToArray());rule="Pokémon salvajes aleatorios";
                    draw.Add(Op(a.Clean.PreviewRandom("Randomizar Pokémon salvajes",new(0){Wild=s.Similar?Gen5SpeciesMode.SimilarBst:Gen5SpeciesMode.Random,Generations=s.Generations,BanGameLegends=!s.Legends,BanMythicals=!s.Mythicals})));return Done();
                }
                case "trainers":return Trainers();
                case "statics":
                {
                    kept.Add("Los niveles.");var s=Species(values.Where(v=>v.Local=="Species").Select(v=>(v.Old,v.New)).ToArray());rule="Especies aleatorias en los encuentros fijos y regalos";
                    draw.Add(Op(a.Clean.PreviewData("Randomizar estáticos",NdsSection.Statics,new(0){Statics=s.Similar?NdsStaticMode.SimilarBst:NdsStaticMode.Random})));return Done();
                }
                case "trades":
                {
                    kept.Add("El objeto que lleva cada uno.");var given=values.Where(v=>v.Local=="Given").Select(v=>(v.Old,v.New)).ToArray();var asked=values.Where(v=>v.Local=="Requested").Select(v=>(v.Old,v.New)).ToArray();
                    Species([..given,..asked]);bool g=given.Any(p=>p.Old!=p.New),r=asked.Any(p=>p.Old!=p.New);rule="Intercambios aleatorios";if(!g&&!r)g=true;draw.Add(Op(a.Clean.PreviewData("Randomizar intercambios",NdsSection.Trades,new(0){TradeGiven=g,TradeRequested=r})));return Done();
                }
                case "starters":
                {
                    // Three species never tell a draw from a choice.
                    Undetermined();rule="Tres iniciales aleatorios";var evolutions=a.Of(NdsSection.Evolutions);int[] Next(int x)=>Enumerable.Range(0,7).Select(i=>evolutions.TryGetValue(x+":E"+i+".Species",out var c)?c.Value:0).Where(n=>n>0).ToArray();
                    var now=values.Where(v=>v.Local.StartsWith("Starter",StringComparison.Ordinal)).Select(v=>v.New).ToArray();bool three=now.All(x=>Next(x).Any(n=>Next(n).Length>0));
                    evidence.Add("Los iniciales son "+string.Join(", ",now.Select(x=>x<hack.SpeciesNames.Count?hack.SpeciesNames[x]:"#"+x))+"."+(three?" Los tres evolucionan dos veces, y los nuevos también lo harían.":""));
                    draw.Add(Op(a.Clean.PreviewRandom("Randomizar iniciales",new(0){Starters=Gen5StarterMode.Random,ThreeStageStarters=three,BanLegendaries=!now.Any(hack.Species.IsLegendary)})));return Done();
                }
                case "field-items" or "shops":
                {
                    double share=Share(values.ToArray(),v=>v.Old!=v.New);if(share<.7)Undetermined();bool shops=part.Key=="shops";
                    rule=shops?"Objetos de las tiendas repartidos al azar":"Objetos del suelo repartidos al azar";evidence.Add("Cambia el "+Percent(share)+" de los objetos.");evidence.Add("Se reparten de nuevo los mismos objetos que tiene la ROM.");
                    draw.Add(Op(a.Clean.PreviewRandom(shops?"Barajar tiendas":"Barajar objetos del suelo",shops?new(0){Shops=Gen5ItemMode.Shuffle}:new(0){FieldItems=Gen5ItemMode.Shuffle})));return Done();
                }
                default:return Done();
            }
            NdsTrait Trainers()
            {
                var cells=a.Of(NdsSection.Trainers);var team=hack.Trainers().SelectMany(t=>t.Team.Select((m,i)=>(t,m,i))).ToArray();
                var before=a.Values["trainers"].ToDictionary(v=>v.Key,v=>v.Old);int Old(int id,string local)=>before.GetValueOrDefault(id+":"+local);
                var pairs=team.Where(x=>before.ContainsKey(x.t.Id+":Count")&&x.i<Old(x.t.Id,"Count")).ToArray();
                if(pairs.Any(x=>Old(x.t.Id,$"P{x.i}.Level")!=x.m.Level))kept.Add("Los niveles de los equipos.");int sizes=changed.Count(v=>v.Local=="Count");if(sizes>0)kept.Add("Cuántos Pokémon lleva cada uno: cambia en "+sizes+" entrenadores.");
                kept.Add("La IA y la dificultad.");
                var s=Species(pairs.Select(x=>(Old(x.t.Id,$"P{x.i}.Species"),x.m.Species)).ToArray());rule="Equipos con especies aleatorias";
                double custom=Share(team,x=>x.t.HasMoves),held=Share(team,x=>x.m.HeldItem>0);int items=team.Where(x=>x.m.HeldItem>0).Select(x=>x.m.HeldItem).Distinct().Count();bool drawnItems=held>=.6&&items>=50&&confidence==RuleConfidence.High;
                if(custom>.05)evidence.Add("El "+Percent(custom)+" tiene movimientos propios: al sortear se eligen otros buenos para cada especie.");
                if(drawnItems)evidence.Add("El "+Percent(held)+" lleva objeto, con "+items+" distintos.");else if(held>0)kept.Add("Los objetos equipados.");
                var evolutions=a.Of(NdsSection.Evolutions);bool Final(int x)=>!Enumerable.Range(0,7).Any(i=>evolutions.TryGetValue(x+":E"+i+".Species",out var c)&&c.Value>0);
                var high=team.Where(x=>x.m.Level>=50).ToArray();bool final=high.Length>=60&&Share(high,x=>Final(x.m.Species))>=.95;if(final)evidence.Add("Desde el nivel 50 casi todos están en su evolución final.");
                draw.Add(Op(a.Clean.PreviewTrainers("Randomizar entrenadores",new(0){Trainers=s.Similar?Gen5SpeciesMode.SimilarBst:Gen5SpeciesMode.Random,Generations=s.Generations,BanGameLegends=!s.Legends,BanMythicals=!s.Mythicals,ForceFullyEvolvedLevel=final?50:0},
                    new(0){Moves=custom>.05?NdsTrainerMoveMode.Better:NdsTrainerMoveMode.LevelUp,Items=drawnItems?NdsTrainerItemMode.Random:NdsTrainerItemMode.Keep})));
                return Done();
            }
        }
        var moveTypes=a.Of(NdsSection.Moves);int MoveType(int move)=>moveTypes.TryGetValue(move+":Type",out var c)?c.Value:-1;
        return report.Parts.Where(p=>p.Values>0).Select(Of).ToArray();
    }
}

/// <summary>The two profiles of a DS ROM, from the operations of its analysis.</summary>
internal static class NdsAnalysisProfile
{
    internal static ProfileV2Document Faithful(NdsRomAnalysis a,NdsRomReport report,string name,DateTime utcNow,IReadOnlySet<string>? included=null)=>
        Build(a,report.Parts.Where(p=>included?.Contains(p.Key)??true).SelectMany(p=>p.Exact),name,utcNow,a.Hack is Bdsp.BdspSession?"Repite exactamente los datos de un mod de "+a.Hack.Game+".":"Repite exactamente los datos de una ROM de Nintendo DS.");
    internal static ProfileV2Document Structure(NdsRomAnalysis a,NdsRomReport report,IReadOnlyList<NdsTrait> traits,IReadOnlyDictionary<string,TraitChoice> choices,string name,DateTime utcNow)
    {
        var chosen=traits.Where(t=>choices.GetValueOrDefault(t.Key,t.Default)!=TraitChoice.Omit).ToArray();
        // Everything the ROM set goes first; what is drawn later starts from it (levels, team sizes, strength, evolution methods).
        return Build(a,chosen.SelectMany(t=>report.Parts.First(p=>p.Key==t.Key).Exact).Concat(chosen.Where(t=>choices.GetValueOrDefault(t.Key,t.Default)==TraitChoice.Randomize).SelectMany(t=>t.Draw)),name,utcNow,
            a.Hack is Bdsp.BdspSession?"Conserva la estructura de un mod de "+a.Hack.Game+" y vuelve a sortear su parte aleatoria.":"Conserva la estructura de una ROM de Nintendo DS y vuelve a sortear su parte aleatoria.");
    }
    private static ProfileV2Document Build(NdsRomAnalysis a,IEnumerable<JsonObject> operations,string name,DateTime utcNow,string description)
    {
        var all=operations.ToArray();if(all.Length==0)throw new InvalidOperationException("No hay nada que incluir: elige al menos una parte.");
        return NdsProfiles.FromRecipe(a.Recipe(all),name,utcNow,description);
    }
}
