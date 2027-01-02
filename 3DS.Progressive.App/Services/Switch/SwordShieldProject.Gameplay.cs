using System.IO;
using System.Text;
using pk3DS.Core.NX;

namespace ThreeDS.Progressive.Services.Switch;
internal sealed record SwordShieldGameplayOperation(string Algorithm,SwordShieldGameplayOptions Options,IReadOnlyList<SwordShieldGameplayChange> Changes,int EligibleSlots,int SkippedItems,string InputSha256,string ResultSha256,IReadOnlyList<string>? Warnings=null,SwordShieldFieldTmReport? FieldTms=null);
internal sealed class SwordShieldGameplayPreview
{
    internal Guid Owner { get; }
    internal string Revision { get; }
    internal SwordShieldGameplayOptions Options { get; }
    internal SwordShieldGameplayResult Result { get; }
    internal SwordShieldGameplayPreview(Guid owner,string revision,SwordShieldGameplayOptions options,SwordShieldGameplayResult result)
    {Owner=owner;Revision=revision;Options=options;Result=result;}
}
internal sealed partial class SwordShieldProject
{
    private readonly Dictionary<string,IReadOnlyList<string>> _catalogs=new(StringComparer.Ordinal);
    internal string SpeciesName(int id)=>CatalogName("monsname",id);
    internal string AbilityName(int id)=>CatalogName("tokusei",id);
    internal string MoveName(int id)=>CatalogName("wazaname",id);
    private Dictionary<int,SwordShieldPersonalEntry>? _eggOwners;
    // Egg-move files keep their form table, so the owner of each file is read once.
    internal string EggMoveName(int file){_eggOwners??=SwordShieldEggMoves.Owners(LoadData(SwordShieldDataSection.EggMoves),_draft);return _eggOwners.TryGetValue(file,out var owner)?Entries.FirstOrDefault(e=>e.Index==owner.Index)?.Name??"Entrada "+owner.Index:"Tabla "+file;}
    internal string ItemName(int id)=>CatalogName("itemname",id);
    internal string TrainerName(int id)=>CatalogName("trname",SwordShieldTeams.Owner(id))+(SwordShieldTeams.IsExtra(id)?" · equipo "+SwordShieldTeams.Number(id):"");
    private IReadOnlyList<int>? _towerClasses;
    // The names of these trainers are drawn by the game in each battle: only their class is known.
    internal string TowerTrainerName(int id){_towerClasses??=SwordShieldTower.Classes(LoadData(SwordShieldDataSection.Facilities)[SwordShieldTower.TrainerPath]);return id<_towerClasses.Count?CatalogName("trtype",_towerClasses[id]):"";}
    private string CatalogName(string bank,int id)
    {
        if(!_catalogs.TryGetValue(bank,out var names))
        {
            names=Array.Empty<string>();
            foreach(string language in new[]{"Spanish","English"})
            {
                string path=Path.Combine(Root,"romfs/bin/message",language,"common",bank+".dat");
                if(!File.Exists(path))continue;CheckNoLinks(path);names=SwordShieldText.Read(File.ReadAllBytes(path));break;
            }
            _catalogs.Add(bank,names);
        }
        return id>=0&&id<names.Count?names[id]:"";
    }
    private readonly Dictionary<string,byte[]> _gameplayOriginal=new(StringComparer.Ordinal);
    private readonly Dictionary<string,byte[]> _gameplayDraft=new(StringComparer.Ordinal);
    private string[]? _trainerPaths;
    private readonly List<SwordShieldGameplayOperation> _gameplayHistory=new();
    internal IReadOnlyList<SwordShieldGameplayOperation> GameplayHistory=>_gameplayHistory.AsReadOnly();
    internal string RevisionHash=>CodeTweaksRevision(TutorRevision(TypeChartRevision(TrainerBagRevision(TradeAnyRevision(AffectionRevision(BaseRevisionHash))))));
    private string BaseRevisionHash=>_gameplayDraft.Count==0 && _surpriseDraft.Count==0 && _pokeDraft.Count==0 ? DraftHash : Hash(Encoding.UTF8.GetBytes(DraftHash+string.Join("",_gameplayDraft.Concat(_surpriseDraft).Concat(_pokeDraft).OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>p.Key+Hash(p.Value)))));
    /// <summary>A romfs file with the edits of the session, or null when nothing changed it (ROM analysis).</summary>
    internal byte[]? CurrentFile(string relative)=>relative==PersonalRelativePath?(byte[])_draft.Clone():_gameplayDraft.TryGetValue(relative,out var draft)?(byte[])draft.Clone():null;
    private byte[] LoadGameplay(string relative)
    {
        if(!_gameplayOriginal.TryGetValue(relative,out var data))
        {
            string path=Path.Combine(Root,"romfs",relative);CheckNoLinks(path);data=File.ReadAllBytes(path);
            _gameplayOriginal.Add(relative,data);_dependencies.Add("romfs/"+relative,Hash(data));
        }
        return _gameplayDraft.TryGetValue(relative,out var draft)?draft:data;
    }
    internal SwordShieldGameplayPreview PreviewGameplay(SwordShieldGameplayOptions options)
    {
        RequireEditable();VerifySource();
        SwordShieldBattlePolicy.Validate(options);
        options=options with{WorldScope=options.WorldScope is null?null:Array.AsReadOnly(options.WorldScope.ToArray()),BstRanges=Array.AsReadOnly(options.BstRanges.ToArray()),TrainerScope=options.TrainerScope is null?null:Array.AsReadOnly(options.TrainerScope.ToArray()),TrainerRules=options.TrainerRules with{ItemModes=Array.AsReadOnly(options.TrainerRules.ItemModes.ToArray()),BetterScope=options.TrainerRules.BetterScope is {} better?Array.AsReadOnly(better.ToArray()):null,StrongScope=options.TrainerRules.StrongScope is {} strong?Array.AsReadOnly(strong.ToArray()):null,PowerScope=options.TrainerRules.PowerScope is {} power?Array.AsReadOnly(power.ToArray()):null,SmartItemScope=options.TrainerRules.SmartItemScope is {} smart?Array.AsReadOnly(smart.ToArray()):null,Levels=Array.AsReadOnly(options.TrainerRules.Levels.ToArray()),BannedMoves=Array.AsReadOnly(options.TrainerRules.BannedMoves.ToArray()),MoveRules=Array.AsReadOnly(options.TrainerRules.MoveRules.ToArray())}};
        SwordShieldBattlePolicy.Validate(options);var input=new Dictionary<string,byte[]>(StringComparer.Ordinal);
        void Load(string path)=>input[path]=LoadGameplay(path);
        if(options.Trainers)
        {
            string folder=Path.Combine(Root,"romfs/bin/trainer/trainer_poke");CheckNoLinks(folder);
            var trainerPaths=Directory.EnumerateFiles(folder,"*.bin").OrderBy(p=>p,StringComparer.Ordinal).ToArray();
            if(_trainerPaths is not null&&!trainerPaths.SequenceEqual(_trainerPaths))throw new IOException("Cambió el listado de entrenadores. Vuelve a abrir el proyecto.");
            _trainerPaths=trainerPaths;
            foreach(string file in trainerPaths)
            {
                string path="bin/trainer/trainer_poke/"+Path.GetFileName(file);Load(path);
                Load(path.Replace("/trainer_poke/","/trainer_data/",StringComparison.Ordinal).Replace("trainer_poke_","trainer_data_",StringComparison.Ordinal));
            }
            foreach(string extra in ExtraTeams())input[extra]=_gameplayDraft[extra];
            if(options.TeamVariants is not null){if(!SwordShieldCodeTweaks.Supports(Identity.TitleId))throw new NotSupportedException("Varios equipos por entrenador no disponibles en esta versión.");_=SwordShieldCodeTweaks.Build(Identity.TitleId,Main(),new(){SeveralTeams=true});}
        }
        // Progressive Move Power reads the move data and the level-up sets of the session.
        if(options.Trainers&&options.MovePower is not null){foreach(var pair in LoadData(SwordShieldDataSection.Moves))input[pair.Key]=pair.Value;foreach(var pair in LoadData(SwordShieldDataSection.Learnsets))input[pair.Key]=pair.Value;}
        if(options.Trainers&&options.RandomizeTrainerSpecies&&options.TrainerRules.SpeciesMoves)
            foreach(var section in new[]{SwordShieldDataSection.Moves,SwordShieldDataSection.Learnsets})foreach(var pair in LoadData(section))input[pair.Key]=pair.Value;
        if(options.Trainers&&(options.TrainerRules.NeedsMoves||options.TrainerRules.SmartItems))
        {
            foreach(var pair in LoadData(SwordShieldDataSection.Moves))input[pair.Key]=pair.Value;
            if(options.TrainerRules.NeedsMoves)foreach(var pair in LoadData(SwordShieldDataSection.Learnsets))input[pair.Key]=pair.Value;
            if(options.TrainerRules.SmartItems)foreach(var pair in LoadData(SwordShieldDataSection.Items))input[pair.Key]=pair.Value;
        }
        if(options.Trainers&&options.TrainerRules.ShuffleNames is not null)
            foreach(string folder in Directory.GetDirectories(Path.Combine(Root,"romfs/bin/message")).Order(StringComparer.Ordinal)){string path="bin/message/"+Path.GetFileName(folder)+"/common/trname.dat";if(File.Exists(Path.Combine(Root,"romfs",path)))Load(path);}
        if(options.Trainers&&options.TrainerRules.NeedsMinimum)foreach(var section in new[]{SwordShieldDataSection.Moves,SwordShieldDataSection.Learnsets})foreach(var pair in LoadData(section))input[pair.Key]=pair.Value;
        if(options.Trainers&&options.TrainerRules.IncludeMachines&&MachinesChanged)Load(SwordShieldDataEditor.ItemPath);
        if(options.Trainers&&options.TrainerExtras is {} extras)
        {
            if(extras.NeedsEvolutions)foreach(var pair in LoadData(SwordShieldDataSection.Evolutions))input[pair.Key]=pair.Value;
            if(extras.Team is {LocalSpecies:true})Load(SwordShieldGameplay.EncountersPath);
            if(extras.NeedsMoves)foreach(var pair in LoadData(SwordShieldDataSection.Moves))input.TryAdd(pair.Key,pair.Value);
        }
        if(options.VisibleEncounters||options.HiddenEncounters||options.Raids is not null||options.RaidRewards is not null||options.WildLevelPercent is not (null or 100))Load(SwordShieldGameplay.EncountersPath);
        if(options.NoEarlyWildEvolutions&&(options.VisibleEncounters||options.HiddenEncounters))foreach(var pair in LoadData(SwordShieldDataSection.Evolutions))input[pair.Key]=pair.Value;
        if(options.Adventures is not null){Load(SwordShieldAdventureOptions.Path);foreach(var pair in LoadData(SwordShieldDataSection.Learnsets))input[pair.Key]=pair.Value;}
        if(options.VisibleItems||options.HiddenItems||options.FieldTms){Load(SwordShieldGameplay.PlacementPath);Load(SwordShieldGameplay.ItemHashesPath);}
        var result=SwordShieldGameplay.Generate(input,_draft,Identity.TitleId=="01008DB008C2C000",options,options.TrainerExtras?.Team is {RivalStarter:true}?StarterGifts():null);VerifySource();
        return new(_id,RevisionHash,options,result);
    }
    /// <summary>What Leon gives now instead of Grookey, Scorbunny and Sobble, in that order.</summary>
    private int[] StarterGifts()
    {
        var files=LoadData(SwordShieldDataSection.Gifts);string path=SwordShieldDataEditor.EventPath(SwordShieldDataSection.Gifts);
        Dictionary<int,int> Read(IReadOnlyDictionary<string,byte[]> source,byte[] personal)=>SwordShieldDataEditor.Read(SwordShieldDataSection.Gifts,source,personal).Where(c=>c.Field=="Especie").GroupBy(c=>c.Entry).ToDictionary(g=>g.Key,g=>g.First().Value);
        var original=Read(new Dictionary<string,byte[]>{{path,_gameplayOriginal[path]}},_original);var now=Read(files,_draft);
        return new[]{810,813,816}.Select(starter=>original.Where(e=>e.Value==starter).Select(e=>e.Key).DefaultIfEmpty(-1).First() is >=0 and var entry?now[entry]:starter).ToArray();
    }
    internal void ApplyGameplay(SwordShieldGameplayPreview preview)=>Guarded(()=>ApplyGameplayCore(preview));
    private void ApplyGameplayCore(SwordShieldGameplayPreview preview)
    {
        RequireEditable();VerifySource();if(preview.Owner!=_id||preview.Revision!=RevisionHash)throw new InvalidOperationException("Vista previa desactualizada o de otro proyecto.");
        if(preview.Result.Changes.Count==0)return;
        var recipe=CaptureGameplayAction(preview);string before=RevisionHash;
        if(preview.Options.TeamVariants is not null)_dependencies.TryAdd("exefs/main",Hash(Main()));
        foreach(var pair in preview.Result.Files())
        {if(pair.Value.AsSpan().SequenceEqual(Before(pair.Key)))_gameplayDraft.Remove(pair.Key);else _gameplayDraft[pair.Key]=pair.Value;}
        _gameplayHistory.Add(new(SwordShieldGameplay.Algorithm,preview.Options,preview.Result.Changes,preview.Result.EligibleSlots,preview.Result.SkippedItems,before,RevisionHash,preview.Result.Warnings,preview.Result.FieldTms));AppendRecipe(recipe);
    }
    private IReadOnlyList<SwordShieldGameplayChange> GameplayNetChanges()=>_gameplayHistory.SelectMany(h=>h.Changes).GroupBy(c=>(c.Resource,c.Location,c.Field)).Select(g=>g.First() with {After=g.Last().After}).Where(c=>c.Before!=c.After).ToArray();
    private IEnumerable<object> ExportResources()
    {
        if(!_draft.AsSpan().SequenceEqual(_original))yield return new{Resource="romfs/"+PersonalRelativePath,SourceSha256=SourceHash,ResultSha256=DraftHash};
        foreach(var p in _surpriseDraft.OrderBy(p=>p.Key,StringComparer.Ordinal))yield return new{Resource=p.Key,SourceSha256=p.Key=="exefs/main"?_dependencies["exefs/main"]:null,ResultSha256=Hash(p.Value)};
        foreach(var p in _pokeDraft.OrderBy(p=>p.Key,StringComparer.Ordinal))yield return new{Resource=p.Key,SourceSha256=p.Key=="exefs/main.npdm"?_dependencies["exefs/main.npdm"]:p.Key=="romfs/"+ScriptRegistryRelative?Hash(_gameplayOriginal[ScriptRegistryRelative]):null,ResultSha256=Hash(p.Value)};
        foreach(var r in ExeFsResources())yield return r;
        foreach(var p in _gameplayDraft.Where(p=>!(TradesAcceptAny&&p.Key==SwordShieldTradeAnyMon.Path)).OrderBy(p=>p.Key,StringComparer.Ordinal))yield return new{Resource="romfs/"+p.Key,SourceSha256=Before(p.Key) is {Length:>0} source?Hash(source):null,ResultSha256=Hash(p.Value)};
    }
    private void ExportGameplay(string stage,SwitchModLayout layout)
    {
        foreach(var pair in _gameplayDraft)
        {
            string root=layout==SwitchModLayout.Ryujinx?stage:Path.Combine(stage,"atmosphere/contents",Identity.TitleId);
            string path=Path.Combine(root,"romfs",pair.Key);Directory.CreateDirectory(Path.GetDirectoryName(path)!);File.WriteAllBytes(path,pair.Value);
            if(!File.ReadAllBytes(path).AsSpan().SequenceEqual(pair.Value))throw new IOException("Falló la reapertura de "+pair.Key);
        }
    }
}
