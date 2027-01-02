using System.IO;
using System.Security.Cryptography;
using pk3DS.Core;
using pk3DS.Core.CTR;
using pk3DS.Core.Structures;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

public sealed class LevelUpMoveEntry : System.ComponentModel.INotifyPropertyChanged
{
    private int _level,_move;
    public int Level {get=>_level;set{if(_level==value)return;_level=value;PropertyChanged?.Invoke(this,new(nameof(Level)));}}
    // Notifies the change so the read-only move details (type, power…) of the level-up table follow the edit.
    public int Move {get=>_move;set{if(_move==value)return;_move=value;PropertyChanged?.Invoke(this,new(nameof(Move)));}}
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
}
/// <summary>Level-up moves behind <c>LevelUpView</c>: the 3DS GARC editor and the Nintendo DS learnsets.</summary>
public interface ILevelUpSource
{
    IReadOnlyList<PokemonListEntry> Entries {get;}
    IReadOnlyList<MoveChoice> Moves {get;}
    int Generation {get;}
    /// <summary>Most moves one species may have: what the game loads on 3DS (25 or 27); on DS the longest list of the game, which loads them into a fixed buffer.</summary>
    int MaxMoves {get;}
    /// <summary>Gen4 keeps the level in seven bits (<see cref="ReminderLevels"/>).</summary>
    bool ShortLevels=>false;
    /// <summary>Moves the per-species «Randomizar» may pick (moves the game can use).</summary>
    IReadOnlyList<int> RandomMovePool {get;}
    IReadOnlyList<LevelUpMoveEntry> Read(int species);
    void Save(int species,IReadOnlyList<LevelUpMoveEntry> rows);
    LevelUpBatchPreview PrepareRandomization(LevelUpRandomSettings settings,bool metronome=false);
    /// <summary>Evolved Pokémon get the level-up moves of their pre-evolutions for the move reminder: at level 1, or at the level of the pre-evolution.</summary>
    LevelUpBatchPreview PreparePreEvolutions(bool keepLevels=false);
    IReadOnlyDictionary<int,IReadOnlyList<LevelUpMoveEntry>> PreviewLearnsets(LevelUpBatchPreview preview);
    void ApplyRandomization(LevelUpBatchPreview preview);
    string ExportCsv();
}

/// <summary>Direct Gen6/Gen7 Learnset6 GARC editor with immutable disk fingerprints.</summary>
/// <summary>What the level-up table shows next to a move (3DS: read from the move data of the open game).</summary>
public sealed record LevelUpMoveDetails(string Type,string Category,int Power,int Accuracy,int PP);
public sealed class GameLevelUpService:ILevelUpSource
{
    internal Func<int,LevelUpMoveDetails?> MoveDetails {get;}
    private readonly GameProjectSession _project;
    private readonly GameConfig _config;
    private readonly string _path;
    private byte[] _sha;
    public IReadOnlyList<PokemonListEntry> Entries {get;}
    public IReadOnlyList<MoveChoice> Moves {get;}
    public int Generation=>_config.Generation;
    // What the editor allows from now on; recorded randomizations keep accepting up to 100, as they were made.
    public int MaxMoves=>GameLimit;
    public IReadOnlyList<int> RandomMovePool=>Moves.Where(m=>m.Id>0&&m.Id<622&&m.Id is not (165 or 621 or 166 or 226)).Select(m=>m.Id).ToArray();
    public GameLevelUpService(GameProjectSession project)
    {
        _project=project;_config=project.GameConfiguration;
        MoveDetails=id=>id>0&&id<_config.Moves.Length&&_config.Moves[id] is {} move
            ?new LevelUpMoveDetails(move.Type>=0&&move.Type<project.Types.Count?project.Types[move.Type]:move.Type.ToString(),move.Category switch{0=>"Estado",1=>"Físico",2=>"Especial",_=>"—"},move.Power,move.Accuracy,move.PP):null;
        _path=Path.Combine(_config.RomFS,_config.GetGARCFileName("levelup"));
        if(!File.Exists(_path))throw new FileNotFoundException("Falta el archivo levelup GARC.",_path);
        _sha=SHA256.HashData(File.ReadAllBytes(_path));
        var count=new GARC.MemGARC(File.ReadAllBytes(_path)).Files.Length;
        Entries=project.Entries.Where(p=>p.Index<count).ToArray();
        Moves=project.MoveNames.Select((name,id)=>new MoveChoice(id,
            string.IsNullOrWhiteSpace(name)?$"Movimiento {id:000}":name)).ToArray();
    }
    private byte[][] ReadRecords()
    {
        byte[] source=GarcTransaction.ReadUnchanged(_path,_sha);
        return new GARC.MemGARC(source).Files;
    }
    public IReadOnlyList<LevelUpMoveEntry> Read(int species)
    {
        byte[][] records=ReadRecords();
        if(species<=0||species>=records.Length)throw new ArgumentOutOfRangeException(nameof(species));
        var set=new Learnset6(records[species]);
        return set.Moves.Select((move,i)=>new LevelUpMoveEntry{Move=move,Level=set.Levels[i]}).ToArray();
    }
    /// <summary>Every learnset from one read of the table (ROM analysis).</summary>
    internal IReadOnlyDictionary<int,LevelUpMoveEntry[]> ReadAll()
    {
        byte[][] records=ReadRecords();
        return Entries.ToDictionary(e=>e.Index,e=>{var set=new Learnset6(records[e.Index]);return set.Moves.Select((move,i)=>new LevelUpMoveEntry{Move=move,Level=set.Levels[i]}).ToArray();});
    }
    /// <summary>The file that leaves the given learnsets with those rows, in one rewrite (ROM analysis). Nothing is written.</summary>
    internal IReadOnlyList<FileChange> PrepareRows(IReadOnlyDictionary<int,LevelUpMoveEntry[]> edits)
    {
        byte[] source=GarcTransaction.ReadUnchanged(_path,_sha);byte[][] files=new GARC.MemGARC(source).Files;
        foreach(var (species,rows) in edits)
        {
            if(!Entries.Any(e=>e.Index==species))throw new ArgumentException("No existe el aprendizaje "+species+".");
            // Gen7 keeps the moves learnt on evolving at level 0.
            int first=_config.Generation==7?0:1;
            if(rows.Length>100||rows.Any(row=>row.Level<first||row.Level!=0&&!ReminderLevels.IsValid(row.Level,false)||row.Move<1||row.Move>=Moves.Count))throw new ArgumentException("El aprendizaje "+species+" tiene niveles o movimientos fuera del catálogo.");
            files[species]=new Learnset6([255,255,255,255]){Moves=rows.Select(r=>r.Move).ToArray(),Levels=rows.Select(r=>r.Level).ToArray()}.Write();
        }
        return [new FileChange(_path,source,GarcTransaction.Build(source,_config.GetGARCReference("levelup"),files,preserveRecordSize:false)),..Reminder(edits.Values.SelectMany(rows=>rows).Select(r=>r.Level))];
    }
    /// <summary>The change that makes the move reminder read the rows that are only for it; nothing when there are none or it already does.</summary>
    private FileChange[] Reminder(IEnumerable<int> levels)
    {
        if(!levels.Any(ReminderLevels.IsMarked))return [];
        string path=GamePlayerLevelCapService.Find(_config.ExeFS,"code.bin",false);byte[] code=File.ReadAllBytes(path),after=pk3DS.Core.Modding.Research.ReminderLevels3ds.Apply(code);
        return ReferenceEquals(code,after)?[]:[new FileChange(path,code,after)];
    }
    public void Save(int species,IReadOnlyList<LevelUpMoveEntry> rows)
    {
        // The previous rows, so the history extension keeps only what this edit added or removed.
        var previousRows=species>0&&species<ReadRecords().Length?Read(species):[];
        using var manual=ManualOperationScope.Begin("learnset","learnset:"+species,new{Id=species,Rows=rows},RowChanges(previousRows,rows));
        if(species<=0||!Entries.Any(e=>e.Index==species))throw new ArgumentOutOfRangeException(nameof(species));
        if(rows.Count>100)throw new ArgumentException("No se admiten más de 100 movimientos por especie.");
        if(rows.Any(row=>!ReminderLevels.IsValid(row.Level,false)||row.Move<1||row.Move>=Moves.Count))
            throw new ArgumentException("Cada movimiento debe tener un nivel 1–100 y un ID válido.");
        var ordered=rows.OrderBy(r=>r.Level).ToArray();
        byte[][] files=ReadRecords();
        var original=new Learnset6(files[species]);
        var replacement=new Learnset6([255,255,255,255])
        {
            Moves=ordered.Select(r=>r.Move).ToArray(),
            Levels=ordered.Select(r=>r.Level).ToArray()
        };
        files[species]=replacement.Write();
        string name=Entries.First(e=>e.Index==species).Name;
        var before=string.Join("; ",original.Moves.Select((m,i)=>$"{original.Levels[i]}:{m}"));
        var after=string.Join("; ",ordered.Select(r=>$"{r.Level}:{r.Move}"));
        byte[] source=GarcTransaction.ReadUnchanged(_path,_sha);
        byte[] output=GarcTransaction.Build(source,_config.GetGARCReference("levelup"),files,
            preserveRecordSize:false);
        _project.History.Commit([new FileChange(_path,source,output),..Reminder(ordered.Select(r=>r.Level))],"Level Up Moves",
            "Editar movimientos por nivel",
            before==after?[]:[new BatchChange(species,name,"Aprendizaje por nivel",before,after)]);
        _sha=SHA256.HashData(output);
        _config.InitializeLearnset();
    }
    /// <summary>
    /// What a manual learnset edit did, without repeating untouched rows: rows removed, rows added with their place among
    /// the rows of their level, and how the surviving rows of a level changed order. The order of rows of one level is
    /// data; it is recorded as positions, so the moves that were there (randomized or not) never become fixed values.
    /// </summary>
    internal static System.Text.Json.Nodes.JsonObject RowChanges(IReadOnlyList<LevelUpMoveEntry> before,IReadOnlyList<LevelUpMoveEntry> after)
    {
        var added=new System.Text.Json.Nodes.JsonArray();var removed=new System.Text.Json.Nodes.JsonArray();var reordered=new System.Text.Json.Nodes.JsonArray();
        foreach(int level in before.Concat(after).Select(r=>r.Level).Distinct().Order())
        {
            // The same stable order the editor saves.
            int[] old=before.Where(r=>r.Level==level).Select(r=>r.Move).ToArray(),next=after.Where(r=>r.Level==level).Select(r=>r.Move).ToArray();
            var used=new bool[old.Length];var source=new int[next.Length];
            for(int n=0;n<next.Length;n++)
            {
                source[n]=-1;
                for(int o=0;o<old.Length;o++)if(!used[o]&&old[o]==next[n]){source[n]=o;used[o]=true;break;}
                if(source[n]<0)added.Add(new System.Text.Json.Nodes.JsonObject{["Level"]=level,["Move"]=next[n],["At"]=n});
            }
            for(int o=0;o<old.Length;o++)if(!used[o])removed.Add(new System.Text.Json.Nodes.JsonObject{["Level"]=level,["Move"]=old[o],["At"]=o});
            // Order[i]: which of the surviving rows, counted in their previous order, now comes i-th.
            int[] survivors=Enumerable.Range(0,old.Length).Where(o=>used[o]).ToArray();
            int[] order=source.Where(o=>o>=0).Select(o=>Array.IndexOf(survivors,o)).ToArray();
            if(!order.SequenceEqual(Enumerable.Range(0,order.Length)))reordered.Add(new System.Text.Json.Nodes.JsonObject{["Level"]=level,["Order"]=HistoryCapture.Numbers(order)});
        }
        return new(){["Added"]=added,["Removed"]=removed,["Reordered"]=reordered};
    }
    public LevelUpBatchPreview PrepareRandomization(LevelUpRandomSettings settings,bool metronome=false)=>Prepare(settings,metronome,null);
    /// <summary>Randomizes from a seed the caller created, so the history can record the one actually used.</summary>
    internal LevelUpBatchPreview PrepareSeededRandomization(LevelUpRandomSettings settings,int seed)=>Prepare(settings,false,seed);
    /// <summary>A <c>dr-seed-1</c> operation of the editor: the engine is built and run inside its scope.</summary>
    internal LevelUpBatchPreview PrepareSeededRandomization(LevelUpRandomSettings settings,RngContext rng)=>Prepare(settings,false,rng.Seed32,rng);
    private LevelUpBatchPreview Prepare(LevelUpRandomSettings settings,bool metronome,int? seed,RngContext? rng=null)
    {
        if(settings.ExpandTo is <1 or >100||settings.SpreadTo is <1 or >100||
           settings.StabPercent is <0 or >100)
            throw new ArgumentException("Revisa la cantidad de movimientos, nivel final y porcentaje STAB.");
        if(settings.PowerCaps is {} caps&&pk3DS.Core.Randomizers.TrainerMovePowerTable.Validate(caps) is {Count:>0} capErrors)
            throw new ArgumentException("Topes de potencia de Level Up no válidos: "+capErrors[0]);
        byte[] before=GarcTransaction.ReadUnchanged(_path,_sha);
        byte[][] files=new GARC.MemGARC(before).Files;
        var sets=files.Select(data=>new Learnset6(data)).ToArray();
        var effective=settings;
        // The power order reads the move data now on disk (CSV balances and edits included), not a cached copy. The legacy path
        // always read the file (it reloaded it whole; now only if it differs, with the same content); a new operation reloads
        // only the tables that differ. Without the option nothing is reloaded, so the previous behaviour and its random
        // sequence stay identical.
        if(!metronome&&(settings.ScalePowerByLevel||settings.PowerCaps is not null)&&!SessionInputs.Refreshes(rng))SessionInputs.Prepare(_config,true,"move");
        // Metronome reads no table: it credits none.
        // The moves of the pre-evolutions are taken out, the own ones change and the ones of now are added again.
        bool? kept=metronome?null:PreEvolutionMoves.KeepsLevels(sets.Select(Pairs));
        if(kept is not null)
        {
            SessionInputs.Prepare(_config,true,"evolution");
            foreach(var set in sets){var own=PreEvolutionMoves.Own(Pairs(set));set.Moves=own.Select(m=>m.Move).ToArray();set.Levels=own.Select(m=>m.Level).ToArray();}
        }
        var reads=metronome?SessionInputs.Prepare(_config,rng):kept is null?SessionInputs.Prepare(_config,rng,"personal","move"):SessionInputs.Prepare(_config,rng,"personal","move","evolution");int leftOut=0;
        if(metronome)
        {
            for(int i=1;i<sets.Length;i++)
            {
                sets[i].Moves=[118];sets[i].Levels=[1];
            }
        }
        else
        {
            // A replay uses the exclusions recorded with the randomization; otherwise the editor's own.
            var banned=settings.Exclusions is {} recorded?recorded.ToHashSet():Exclusions(settings);
            if(banned.Any(id=>id<1||id>=Moves.Count))throw new ArgumentException("Las exclusiones contienen un movimiento inexistente en este juego.");
            effective=settings with{Exclusions=banned.Order().ToArray()};
            // A dr-seed-1 operation builds and runs the engine inside its scope, never on the outer generator. The legacy path
            // holds the generator exclusively while it (re)seeds and draws, without changing its seed or its shared flow.
            using IDisposable generator=rng is null?RngScope.Exclusive():rng.Scope();
            var randomizer=new LearnsetRandomizer(_config,sets)
            {
                Expand=settings.Expand,ExpandTo=settings.ExpandTo,
                Spread=settings.Spread,SpreadTo=settings.SpreadTo,
                STAB=settings.BiasByType,STABPercent=settings.StabPercent,
                STABFirst=settings.BiasByType,BannedMoves=banned.ToArray(),
                Learn4Level1=settings.StartWithFour,OrderByPower=settings.ScalePowerByLevel,
                // P2.2-F: optional; without caps nothing else is drawn.
                PowerCaps=settings.PowerCaps
            };
            // Same engine and draws; the seed only fixes where the sequence starts.
            if(rng is null&&seed is {} start)pk3DS.Core.Util.ReseedRand(start);
            randomizer.Execute();
        }
        if(kept is {} keep)
            foreach(var (id,made) in PreEvolutionMoves.Build(Lists(sets),PreEvolutionEdges(files.Length),GameLimit,keep))
            {sets[id].Moves=made.Moves.Select(m=>m.Move).ToArray();sets[id].Levels=made.Moves.Select(m=>m.Level).ToArray();leftOut+=made.LeftOut;}
        var changes=new List<BatchChange>();
        for(int i=1;i<files.Length;i++)
        {
            byte[] after=sets[i].Write();
            if(files[i].AsSpan().SequenceEqual(after))continue;
            files[i]=after;
            string name=Entries.FirstOrDefault(p=>p.Index==i)?.Name??$"Pokémon {i}";
            changes.Add(new BatchChange(i,name,"Aprendizaje por nivel",
                "Learnset original",metronome?"Metrónomo al nivel 1":"Learnset randomizado"));
        }
        byte[] result=GarcTransaction.Build(before,_config.GetGARCReference("levelup"),files,
            preserveRecordSize:false);
        return new LevelUpBatchPreview(before,result,changes,metronome?"Modo Metrónomo (todos)":"Randomizar todos",
            metronome?null:effective){Capture=Capture(metronome?null:effective,seed,reads,rng),Restored=kept is not null,LeftOut=leftOut};
    }
    internal const string PreEvolutionsType="level-up-moves.pre-evolutions",PreEvolutionsAction="Recordar movimientos de las preevoluciones";
    /// <summary>
    /// Most level-up moves the game can load for one Pokémon. X/Y and OR/AS read them into a fixed buffer of 0x68 bytes (25 moves and the end
    /// mark; checked in the code of X and Alpha Sapphire); Gen7 keeps the longest list of the original games, 27. A mod that already has a longer
    /// list made room for it.
    /// </summary>
    internal int GameLimit=>Math.Max(_config.Generation==6?25:27,ReadRecords().Max(r=>new Learnset6(r).Count));
    public LevelUpBatchPreview PreparePreEvolutions(bool keepLevels=false)
    {
        byte[] before=GarcTransaction.ReadUnchanged(_path,_sha);byte[][] files=new GARC.MemGARC(before).Files;
        // The evolutions and forms on disk now, randomized or edited included.
        var reads=SessionInputs.Prepare(_config,true,"personal","evolution");
        // Where the reminder of the game cannot be changed, without the option they go plain at level 1.
        bool marked=keepLevels||pk3DS.Core.Modding.Research.ReminderLevels3ds.Read(File.ReadAllBytes(GameCodeTweaksService.CodePath(_project))) is not null;
        var made=PreEvolutionMoves.Build(Lists(files.Select(f=>new Learnset6(f)).ToArray()),PreEvolutionEdges(files.Length),GameLimit,keepLevels,marked:marked);
        var changes=new List<BatchChange>();
        foreach(var (id,set) in made.Where(p=>p.Value.Changed))
        {
            files[id]=new Learnset6([255,255,255,255]){Moves=set.Moves.Select(m=>m.Move).ToArray(),Levels=set.Moves.Select(m=>m.Level).ToArray()}.Write();
            changes.Add(new BatchChange(id,Entries.FirstOrDefault(p=>p.Index==id)?.Name??$"Pokémon {id}","Aprendizaje por nivel",$"{set.Moves.Count-set.Added} movimientos",$"{set.Added} de sus preevoluciones"));
        }
        return new LevelUpBatchPreview(before,GarcTransaction.Build(before,_config.GetGARCReference("levelup"),files,preserveRecordSize:false),changes,PreEvolutionsAction,null)
            {LeftOut=made.Values.Sum(v=>v.LeftOut),Program=Reminder(made.Values.SelectMany(v=>v.Moves).Select(m=>m.Level)),Capture=reads.Credit(new(PreEvolutionsType,keepLevels?new System.Text.Json.Nodes.JsonObject{["Scope"]="All",["KeepLevels"]=true}:new System.Text.Json.Nodes.JsonObject{["Scope"]="All"}){Potential="exact"})};
    }
    private static IReadOnlyList<(int Move,int Level)> Pairs(Learnset set)=>set.Moves.Select((m,i)=>(m,set.Levels[i])).ToArray();
    private static Dictionary<int,IReadOnlyList<(int Move,int Level)>> Lists(Learnset[] sets)=>sets.Select((s,i)=>(s,i)).Where(x=>x.i>0).ToDictionary(x=>x.i,x=>Pairs(x.s));
    private List<(int Source,int Target)> PreEvolutionEdges(int lists)
    {
        var personal=_config.Personal.Table;int species=Math.Min(_config.MaxSpeciesID,personal.Length-1);
        var edges=GameTmCompatibilityService.EvolutionEdges(personal,_config.Evolutions,species).ToList();
        // A form with its own list that no evolution names (Meowstic ♀…) comes from the same Pokémon as its species.
        var reached=edges.Select(e=>e.Target).ToHashSet();
        for(int id=1;id<=species;id++)
            for(int form=1;form<personal[id].FormeCount;form++)
                if(personal[id].FormeIndex(id,form) is var index&&index!=id&&index>0&&index<lists&&!reached.Contains(index))
                    edges.AddRange(edges.Where(e=>e.Target==id&&e.Source!=index).Select(e=>(e.Source,index)).ToArray());
        return edges;
    }
    private static CapturedOperation Capture(LevelUpRandomSettings? settings,int? seed,SessionInputs reads,RngContext? rng)
    {
        var config=new System.Text.Json.Nodes.JsonObject{["Scope"]="All"};
        if(settings is null)return reads.Credit(new("level-up-moves.metronome",config){Potential="exact"});
        config["Settings"]=System.Text.Json.JsonSerializer.SerializeToNode(settings with{Exclusions=null});
        config["Settings"]!.AsObject().Remove("Exclusions");
        // P2.2-F: «PowerCaps» only when present, so a randomization without caps records exactly what it recorded before.
        config["Settings"]!.AsObject().Remove("PowerCaps");
        if(settings.PowerCaps is {} caps)config["Settings"]!["PowerCaps"]=LevelUpPowerCaps.ToJson(caps);
        config["Exclusions"]=HistoryCapture.Numbers(settings.Exclusions??[]);
        return reads.Credit(new("level-up-moves.randomize",config)
        {
            Rng=rng??(seed is {} used?RngContext.Legacy(used,RngContext.GlobalUtilRand):null),
            Potential=seed is null?"rules":"seeded",Reason=seed is null?"Se preparó sin una semilla registrable.":rng is null?HistoryCapture.SharedGenerator:HistoryCapture.SessionTables
        });
    }
    /// <summary>Moves the editor's randomization never picks (Struggle, Sketch, Baton Pass, Hyperspace Fury, Z-Moves, and the
    /// chosen fixed-damage and Gen6 HM exclusions). Batch's original Gen6 form keeps its own list for older recipes.</summary>
    internal HashSet<int> Exclusions(LevelUpRandomSettings settings)
    {
        var banned=new HashSet<int>([165,166,226,621]);
        banned.UnionWith(Legal.Z_Moves);
        if(settings.ExcludeFixedDamage)banned.UnionWith(MoveRandomizer.FixedDamageMoves);
        // Gen6 HM compatibility: the original game requires these machine moves.
        if(!settings.AllowHms&&_config.Generation==6)
            banned.UnionWith([15,19,57,70,127,249,291]);
        // Moves of later generations (Z-Moves, Hyperspace Fury) do not exist in this game: they cannot be excluded or learned.
        banned.RemoveWhere(id=>id<1||id>=Moves.Count);
        return banned;
    }
    /// <summary>Read the exact frozen proposed GARC without touching disk or recomputing randomization.</summary>
    public IReadOnlyDictionary<int,IReadOnlyList<LevelUpMoveEntry>> PreviewLearnsets(LevelUpBatchPreview preview)
    {
        if(preview.Original.Length==0||preview.Output.Length==0)
            throw new ArgumentException("Vista previa vacía.");
        var files=new GARC.MemGARC(preview.Output).Files;
        return Entries.Where(e=>e.Index>0&&e.Index<files.Length).ToDictionary(e=>e.Index,
            e=>
            {
                var set=new Learnset6(files[e.Index]);
                return (IReadOnlyList<LevelUpMoveEntry>)set.Moves
                    .Select((move,index)=>new LevelUpMoveEntry{Move=move,Level=set.Levels[index]})
                    .ToArray();
            });
    }
    public void ApplyRandomization(LevelUpBatchPreview preview)
    {
        byte[] before=GarcTransaction.ReadUnchanged(_path,_sha);
        if(!before.AsSpan().SequenceEqual(preview.Original))
            throw new IOException("El GARC cambió desde la vista previa. Vuelve a generar la randomización.");
        // A randomization records its complete options (never its results) so a recipe can replay it.
        if(preview.Program.Any(f=>!File.ReadAllBytes(f.Path).AsSpan().SequenceEqual(f.Original())))
            throw new IOException("El código del juego cambió desde la vista previa. Vuelve a generarla.");
        FileChange[] files=[new FileChange(_path,before,preview.Output),..preview.Program];
        _project.History.Commit(files,
            "Level Up Moves",preview.Action,preview.Changes,
            preview.Settings is {} settings?LevelUpRandomizationRecipe.HistoryParameters(settings):null,
            operation:HistoryCapture.Describe(_project.History.ProjectRoot,preview.Capture,files));
        _sha=SHA256.HashData(preview.Output);
        _config.InitializeLearnset();
    }
    public string ExportCsv()
    {
        var lines=new List<string>{"PokemonID,Pokemon,Level,MoveID,Move"};
        foreach(var entry in Entries)
            foreach(var row in Read(entry.Index))
            {
                string species="\"" + entry.Name.Replace("\"","\"\"") + "\"";
                string moveName="\"" + _project.GetMoveLabel(row.Move).Replace("\"","\"\"") + "\"";
                lines.Add($"{entry.Index},{species},{row.Level},{row.Move},{moveName}");
            }
        return string.Join(Environment.NewLine,lines);
    }
}

/// <param name="ScalePowerByLevel">3DS only: offensive moves from lower to higher power along the learnset. Off (default)
/// keeps the fully random order; the DS and Switch sources ignore it.</param>
public sealed record LevelUpRandomSettings(bool AllowHms,bool BiasByType,int StabPercent,
    bool Expand,int ExpandTo,bool StartWithFour,bool Spread,int SpreadTo,bool ExcludeFixedDamage,bool ScalePowerByLevel=false)
{
    /// <summary>3DS, optional (P2.2-F): Move Power cap by learn level (<c>MinLevel</c>, <c>MaxLevel</c>, <c>MaxPower</c>; levels 1–100 covered
    /// once). Null keeps the behaviour, the random sequence and the record of a randomization without caps.</summary>
    public IReadOnlyList<pk3DS.Core.Randomizers.TrainerMovePowerRange>? PowerCaps {get;init;}
    /// <summary>3DS: the exact moves excluded. Null computes the editor's list; a preview carries the list it used, and a
    /// replay the one recorded in the history, so a recipe keeps the exclusions it was made with.</summary>
    public IReadOnlyList<int>? Exclusions {get;init;}
}
public sealed record LevelUpBatchPreview(byte[] Original,byte[] Output,
    IReadOnlyList<BatchChange> Changes,string Action,LevelUpRandomSettings? Settings)
{
    /// <summary>The source's own proposal (Nintendo DS); the 3DS one is the GARC above.</summary>
    public object? Token {get;init;}
    /// <summary>Moves of the pre-evolutions that did not fit in the list of the game.</summary>
    public int LeftOut {get;init;}
    /// <summary>A randomization that added the moves of the pre-evolutions again.</summary>
    public bool Restored {get;init;}
    internal CapturedOperation? Capture {get;init;}
    /// <summary>3DS: the change to the program that goes with the lists.</summary>
    internal IReadOnlyList<FileChange> Program {get;init;}=[];
    internal bool CanApply=>Changes.Count>0||Capture?.Relevant==true;
}
