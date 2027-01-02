using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

/// <summary>Sun / Moon and Ultra Sun / Ultra Moon: faithfully invokes the researched dual-hook installer in memory,
/// then commits Battle.cro + code.bin + history in one validated file transaction.</summary>
internal sealed class GamePlayerLevelCapService
{
    private readonly GameProjectSession _project;
    private readonly string _battlePath,_codePath;
    private readonly Guid _owner=Guid.NewGuid();
    private byte[] _battleHash,_codeHash;
    internal bool Supported {get;}
    internal string Status {get;private set;}="";
    internal GamePlayerLevelCapService(GameProjectSession project)
    {
        _project=project;Supported=Supports(project);
        var config=project.GameConfiguration;
        _battlePath=Find(config.RomFS,"Battle.cro",true);
        _codePath=Find(config.ExeFS,"code.bin",false);
        _battleHash=File.Exists(_battlePath)?SHA256.HashData(File.ReadAllBytes(_battlePath)):[];
        _codeHash=File.Exists(_codePath)?SHA256.HashData(File.ReadAllBytes(_codePath)):[];
        RefreshState();
    }
    internal static bool Supports(GameProjectSession project)=>project.GameConfiguration.USUM||project.GameConfiguration.SM;
    /// <summary>The researched table of the open game.</summary>
    internal LevelCapTable Defaults=>_project.GameConfiguration.SM?LevelCapTable.SunMoon():LevelCapTable.Default();
    /// <summary>What a template of this game says in its «Game» field.</summary>
    internal string Family=>_project.GameConfiguration.SM?"SM":"USUM";
    internal static string ScopeOf(string family)=>"Player Level Caps "+family+" · Battle.cro + code.bin";
    internal static string Find(string root,string filename,bool nested)
    {
        if(!Directory.Exists(root))return Path.Combine(root,filename);
        var direct=nested?new[]{Path.Combine(root,filename),Path.Combine(root,"dll",filename)}:
            new[]{Path.Combine(root,".code.bin"),Path.Combine(root,filename)};
        foreach(var path in direct)if(File.Exists(path))return path;
        return Directory.EnumerateFiles(root,nested?filename:"*code*.bin",
            nested?SearchOption.AllDirectories:SearchOption.TopDirectoryOnly).FirstOrDefault()
            ??Path.Combine(root,filename);
    }
    private (byte[] Battle,byte[] Code) Read()
    {
        if(!Supported)throw new NotSupportedException("Player Level Caps solo admite Sol, Luna, Ultrasol y Ultraluna.");
        if(!File.Exists(_battlePath)||!File.Exists(_codePath))
            throw new FileNotFoundException("Se necesitan Battle.cro y code.bin descomprimido.");
        byte[] battle=GarcTransaction.ReadUnchanged(_battlePath,_battleHash);
        byte[] code=GarcTransaction.ReadUnchanged(_codePath,_codeHash);
        if(battle.Length<0x180||Encoding.ASCII.GetString(battle,0x80,4)!="CRO0")
            throw new InvalidDataException("Battle.cro no tiene la cabecera CRO0 esperada.");
        if(code.Length==0||(code.Length&0x1FF)!=0)
            throw new InvalidDataException("code.bin debe estar descomprimido y alineado a 0x200.");
        return(battle,code);
    }
    internal void RefreshState()
    {
        if(!Supported){Status="Solo disponible para Sol, Luna, Ultrasol y Ultraluna.";return;}
        try
        {
            _=Read();
            Status=Describe(Capability());
        }
        catch(Exception ex){Status="Sin parche disponible: "+ex.Message;}
    }
    /// <summary>Read-only capability report of the saved files. A file that is missing is reported, not thrown.</summary>
    internal PatchCapabilityReport Capability()
    {
        static byte[]? Bytes(string path){try{return File.Exists(path)?File.ReadAllBytes(path):null;}catch(IOException){return null;}catch(UnauthorizedAccessException){return null;}}
        return LevelCapPatch.InspectCapability(Bytes(_battlePath)!,Bytes(_codePath)!);
    }
    internal static string LevelName(PatchCapabilityLevel level)=>level switch
    {
        PatchCapabilityLevel.Verified=>"verificada",PatchCapabilityLevel.CompatibleByAdaptation=>"compatible por adaptación",
        PatchCapabilityLevel.Conflict=>"conflicto",_=>"no acreditada"
    };
    internal static string Describe(PatchCapabilityReport report)=>
        "Compatibilidad "+LevelName(report.Level)+". "+report.Summary+" "+string.Join(" ",report.Resources.Select(r=>r.Resource+": "+r.Evidence));
    internal LevelCapTable StartingTable()
    {
        if(Supported)
            try
            {
                var (battle,_)=Read();
                if(LevelCapPatch.TryReadInstalledBattleTable(battle,out var installed)&&installed is not null)
                    return installed;
            }
            catch(IOException){}
            catch(InvalidDataException){}
        return Defaults;
    }
    internal LevelCapInstallPreview Preview(LevelCapTable table)
    {
        if(table.Validate() is {Count:>0} problems)
            throw new InvalidDataException("Player Level Caps: "+problems[0]);
        if(_project.GameConfiguration.SM&&!LevelCapTable.IsSunMoon(table))
            throw new InvalidDataException("Player Level Caps: la tabla usa condiciones de historia que no son de Sol y Luna.");
        var (battle,code)=Read();
        var install=LevelCapPatch.InstallManaged(battle,code,table);
        if(!install.Success)
            throw new InvalidDataException("No se escribirá nada. "+Describe(LevelCapPatch.InspectCapability(battle,code))+" · "+
                string.Join(" | ",install.Sites.Select(s=>s.ToString())));
        // HOTFIX-03: Battle.cro and its static.crr entry in the same transaction (legacy recipes: Battle.cro only).
        var integrity=CroPreventiveIntegrity.Prepare(_battlePath,_project.GameConfiguration.RomFS,battle,install.BattleCro,0);
        string report=string.Join(Environment.NewLine,install.Sites.Select(x=>x.ToString()));
        if(integrity.Summary.Length>0)report+=Environment.NewLine+integrity.Summary;
        return new(_owner,table,[..integrity.Files,new FileChange(_codePath,code,install.CodeBin)],report)
            {Integrity=integrity.Parameters,IntegrityChanges=integrity.Changes,Dependencies=integrity.Dependencies};
    }
    /// <summary><paramref name="recordManual"/> (Profile V2, P1.4-D4-C) records the table whatever DEFINITIVE_BATCH_REPLAY says; the default keeps the legacy replay as it was.</summary>
    internal void Apply(LevelCapInstallPreview proposal,bool recordManual=false)
    {
        using var manual=!recordManual&&Environment.GetEnvironmentVariable("DEFINITIVE_BATCH_REPLAY")=="1"?null:ManualOperationScope.Begin("playercaps","playercaps",new{Table=proposal.Table});
        CroPreventiveIntegrity.Mark(proposal.Integrity);
        if(proposal.Owner!=_owner)throw new InvalidOperationException("Vista previa de otro proyecto.");
        foreach(var (path,fingerprint) in proposal.Dependencies)GarcTransaction.ReadUnchanged(path,fingerprint);
        CroPreventiveIntegrity.Verify(_battlePath,proposal.Integrity,proposal.Dependencies);
        foreach(var file in proposal.Files)GarcTransaction.ReadUnchanged(file.Path,file.Fingerprint);
        var parameters=new Dictionary<string,string>{{"Scope",ScopeOf(Family)},
            {"Flags",string.Join(";",proposal.Table.Entries.Select(e=>$"{e.Kind}/{e.FlagOffset:X4}/{e.FlagBit:X4}/Lv{e.Cap}"))}};
        foreach(var (k,v) in proposal.Integrity)parameters[k]=v;
        int count=proposal.Table.Entries.Count;
        _project.History.Commit(proposal.Files,"Mecánicas y CRO","Instalar Player Level Caps",
            proposal.Table.Entries.Select((entry,i)=>new BatchChange(i,entry.Label,
                "Cap / "+entry.Kind,"",entry.Cap.ToString())).Concat(proposal.IntegrityChanges.Select((c,i)=>c with {Id=count+i})),parameters);
        _battleHash=SHA256.HashData(File.ReadAllBytes(_battlePath));
        _codeHash=SHA256.HashData(File.ReadAllBytes(_codePath));
        RefreshState();
    }
    // Only trainer fights whose save-derived checkpoint is researched in Progressive.
    // Each label must match a checkpoint label of LevelCapTable exactly; otherwise that fight is silently skipped.
    internal static readonly (int Trainer,string Label)[] ProvenTrainers=
    [
        (23,"Defeat Kahuna Hala"),(90,"Defeat Olivia - Mayla"),
        (235,"Defeat Guzma"),(154,"Defeat Nanu - Denio"),(131,"Defeat Lusamine"),
        (497,"Defeat Hapu - Hela"),(416,"Defeat Gladion - Mount Lanakila"),
        (156,"Elite Four - Kahili"),(489,"Elite Four - Molayne (Lario)"),
        (153,"Elite Four - Olivia (Mayla)"),(149,"Elite Four - Acerola (Zarala)"),
        (496,"Defeat Champion Hau (Tilo)")
    ];
    internal static readonly (int Trainer,string Label)[] SunMoonTrainers=
    [
        (23,"Defeat Kahuna Hala"),(90,"Defeat Olivia - Mayla"),(235,"Defeat Guzma"),(154,"Defeat Nanu - Denio"),(131,"Defeat Lusamine"),
        (155,"Defeat Hapu - Hela"),(158,"Defeat Lusamine - Ultra Space"),(152,"Elite Four - Hala"),(153,"Elite Four - Olivia (Mayla)"),
        (149,"Elite Four - Acerola (Zarala)"),(156,"Elite Four - Kahili"),(129,"Defeat Professor Kukui")
    ];
    internal LevelCapTable SyncFromTrainerRules(LevelCapTable current,out int updated)
    {
        var trainers=new GameTrainerService(_project).GetRuleRows()
            .Where(x=>x.CapUse).ToDictionary(x=>x.Id,x=>x.Cap>0?x.Cap:x.Ace);
        return ApplyTrainerLevels(current,trainers,out updated,_project.GameConfiguration.SM?SunMoonTrainers:ProvenTrainers);
    }
    /// <summary>Copies the level of each proven trainer (trainer ID → level) into its checkpoint; caps never go backwards.</summary>
    internal static LevelCapTable ApplyTrainerLevels(LevelCapTable current,IReadOnlyDictionary<int,int> trainers,out int updated,(int Trainer,string Label)[]? proven=null)
    {
        var result=current.Entries.ToList();
        updated=0;
        foreach(var (trainer,label) in proven??ProvenTrainers)
        {
            if(!trainers.TryGetValue(trainer,out int level))continue;
            int i=result.FindIndex(x=>x.Label==label);
            if(i<0)continue;
            if(level is <1 or >100)continue;
            if(result[i].Cap==level)continue;
            result[i]=result[i] with {Cap=(byte)level};updated++;
        }
        byte previous=0;
        for(int i=0;i<result.Count;i++)
        {
            byte level=(byte)Math.Max(previous,result[i].Cap);
            result[i]=result[i] with {Cap=level};previous=level;
        }
        var table=new LevelCapTable {Entries=result};
        if(table.Validate().Count>0)
            throw new InvalidDataException("Los niveles sincronizados no superan la validación de Player Level Caps.");
        return table;
    }
}
internal sealed record LevelCapInstallPreview(Guid Owner,LevelCapTable Table,
    IReadOnlyList<FileChange> Files,string Report)
{
    /// <summary>HOTFIX-03 integrity mode and outcome (history parameters), its preview lines and the other CROs it depends on.</summary>
    internal IReadOnlyDictionary<string,string> Integrity {get;init;}=new Dictionary<string,string>();
    internal IReadOnlyList<BatchChange> IntegrityChanges {get;init;}=[];
    internal IReadOnlyList<(string Path,byte[] Fingerprint)> Dependencies {get;init;}=[];
}
