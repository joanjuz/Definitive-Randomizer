using System.IO;
using pk3DS.Core.NX;
namespace ThreeDS.Progressive.Services.Switch;
internal sealed record SwordShieldDataOperation(SwordShieldDataSection Section,uint? Seed,IReadOnlyList<SwordShieldDataChange> Changes,string InputRevision,string ResultRevision,SwordShieldDataOptions? Options=null,IReadOnlyList<int>? Scope=null);
internal sealed record SwordShieldDataPreview(Guid Owner,string Revision,SwordShieldDataSection Section,uint? Seed,SwordShieldDataResult Result,SwordShieldDataOptions? Options=null,IReadOnlyList<int>? Scope=null)
{
    /// <summary>Whole level-up lists saved from the Level Up view (recipe "learnset.manual"); null for cell edits and randomizers.</summary>
    internal IReadOnlyDictionary<int,IReadOnlyList<SwordShieldLearnMove>>? Learnsets {get;init;}
    /// <summary>Whole records of a table, with the kind of its action ("tables.layout" before the draws, "tables.manual" after them).</summary>
    internal (string Kind,SwordShieldTableValues Values)? Tables {get;init;}
}
internal sealed partial class SwordShieldProject
{
    private readonly List<SwordShieldDataOperation> _dataHistory=new();
    private readonly Dictionary<string,string[]> _dataListings=new(StringComparer.Ordinal);
    internal IReadOnlyList<SwordShieldDataOperation> DataHistory=>_dataHistory.AsReadOnly();
    private Dictionary<string,byte[]> LoadData(SwordShieldDataSection section)
    {
        RequireEditable();VerifySource();var files=new Dictionary<string,byte[]>(StringComparer.Ordinal);
        void Load(string path)=>files[path]=LoadGameplay(path);
        void Folder(string relative,string pattern){string path=Path.Combine(Root,"romfs",relative);CheckNoLinks(path);var listing=Directory.GetFiles(path,pattern).OrderBy(p=>p,StringComparer.Ordinal).ToArray();if(listing.Length==0||listing.Length>2000)throw new InvalidDataException("Listado de datos incompatible: "+relative);if(_dataListings.TryGetValue(relative,out var old)&&!listing.SequenceEqual(old))throw new IOException("Cambió el listado de datos: "+relative);_dataListings[relative]=listing;foreach(string file in listing)Load(relative+"/"+Path.GetFileName(file));}
        switch(section){case SwordShieldDataSection.TrainerTeams:Folder("bin/trainer/trainer_poke","*.bin");Folder("bin/trainer/trainer_data","*.bin");foreach(string extra in ExtraTeams())files[extra]=_gameplayDraft[extra];break;case SwordShieldDataSection.Moves:Folder("bin/pml/waza","*.wazabin");break;case SwordShieldDataSection.Learnsets:Load(SwordShieldDataEditor.LearnPath);Folder("bin/pml/waza","*.wazabin");break;case SwordShieldDataSection.Evolutions:Folder("bin/pml/evolution","evo_*.bin");break;case SwordShieldDataSection.EggMoves:Folder("bin/pml/tamagowaza","tamagowaza_*.bin");Folder("bin/pml/waza","*.wazabin");break;case SwordShieldDataSection.Machines:if(File.Exists(Path.Combine(Root,"romfs",SwordShieldDataEditor.LearnPath)))Load(SwordShieldDataEditor.LearnPath);if(Directory.Exists(Path.Combine(Root,"romfs","bin","pml","evolution")))Folder("bin/pml/evolution","evo_*.bin");break;case SwordShieldDataSection.Items:Load(SwordShieldDataEditor.ItemPath);break;case SwordShieldDataSection.Shops:Load(SwordShieldDataEditor.ShopPath);break;case SwordShieldDataSection.Pickup:Load(SwordShieldGameplay.EncountersPath);break;case SwordShieldDataSection.MoveLists:Load(SwordShieldDataEditor.ItemPath);break;case SwordShieldDataSection.Facilities:Load(SwordShieldTower.TrainerPath);Load(SwordShieldTower.PokemonPath);break;case SwordShieldDataSection.Maps:Load(SwordShieldGameplay.PlacementPath);break;default:Load(SwordShieldDataEditor.EventPath(section));if(section==SwordShieldDataSection.Gifts&&File.Exists(Path.Combine(Root,"romfs",SwordShieldGameplay.PlacementPath)))Load(SwordShieldGameplay.PlacementPath);break;}
        // The compatibility rules follow what the machines and the tutors teach now.
        if(section==SwordShieldDataSection.Machines){if(MachinesChanged)Load(SwordShieldDataEditor.ItemPath);if(_tutors is {} tutors)files[SwordShieldMoveLists.TutorsKey]=SwordShieldTutors.Pack(tutors);}
        return files;
    }
    // Reading the lists does not make the item table part of a session that did not change it.
    private bool MachinesChanged
    {get{string path=Path.Combine(Root,"romfs",SwordShieldDataEditor.ItemPath);if(!_gameplayDraft.TryGetValue(SwordShieldDataEditor.ItemPath,out var items)){if(!File.Exists(path))return false;CheckNoLinks(path);items=File.ReadAllBytes(path);}
        var taught=SwordShieldMoveLists.Of(new Dictionary<string,byte[]>{[SwordShieldDataEditor.ItemPath]=items});return !taught.Machines.SequenceEqual(SwordShieldMachines.Original.Machines)||!taught.Records.SequenceEqual(SwordShieldMachines.Original.Records);}}
    internal IReadOnlyList<SwordShieldDataCell> ReadData(SwordShieldDataSection section,int? entry=null)
    {var files=LoadData(section);var result=SwordShieldDataEditor.Read(section,files,_draft,entry);VerifySource();return result;}
    /// <summary>Level-up moves of one personal entry with every applied change, any length (Level Up view).</summary>
    internal IReadOnlyList<SwordShieldLearnMove> ReadLearnset(int entry)=>SwordShieldLearnsets.Read(LoadData(SwordShieldDataSection.Learnsets)[SwordShieldDataEditor.LearnPath],entry);
    internal IReadOnlyDictionary<int,IReadOnlyList<SwordShieldLearnMove>> ReadAllLearnsets()=>SwordShieldLearnsets.ReadAll(LoadData(SwordShieldDataSection.Learnsets)[SwordShieldDataEditor.LearnPath]);
    /// <summary>Moves of the pre-evolutions that do not fit in the lists of a proposal.</summary>
    internal int PreEvolutionsLeftOut(SwordShieldDataPreview preview)
    {
        var files=LoadData(SwordShieldDataSection.Learnsets);foreach(var pair in LoadData(SwordShieldDataSection.Evolutions))files[pair.Key]=pair.Value;
        if(preview.Result.Files().TryGetValue(SwordShieldDataEditor.LearnPath,out var learn))files[SwordShieldDataEditor.LearnPath]=learn;
        return SwordShieldLearnsets.PreEvolutionsLeftOut(files,_draft);
    }
    internal IReadOnlyList<int> UsableMoves()=>SwordShieldDataEditor.UsableMoves(LoadData(SwordShieldDataSection.Moves));
    internal static IReadOnlyDictionary<int,IReadOnlyList<SwordShieldLearnMove>> LearnsetsOf(SwordShieldDataPreview preview)=>
        preview.Result.Files().TryGetValue(SwordShieldDataEditor.LearnPath,out var learn)?SwordShieldLearnsets.ReadAll(learn):new Dictionary<int,IReadOnlyList<SwordShieldLearnMove>>();
    internal SwordShieldDataPreview PreviewLearnsets(IReadOnlyDictionary<int,IReadOnlyList<SwordShieldLearnMove>> sets)
    {
        var files=LoadData(SwordShieldDataSection.Learnsets);var result=SwordShieldLearnsets.Replace(files,sets);VerifySource();
        return new(_id,RevisionHash,SwordShieldDataSection.Learnsets,null,result){Learnsets=sets.ToDictionary(p=>p.Key,p=>(IReadOnlyList<SwordShieldLearnMove>)p.Value.ToArray())};
    }
    internal SwordShieldDataPreview PreviewTables(string kind,SwordShieldTableValues values)
    {
        var section=values.Section;var result=SwordShieldTables.Apply(values,LoadData(section),_draft);VerifySource();
        return new(_id,RevisionHash,section,null,result){Tables=(kind,values)};
    }
    internal SwordShieldDataPreview PreviewData(SwordShieldDataSection section,IReadOnlyList<SwordShieldDataEdit>? edits,SwordShieldDataOptions? options=null,IReadOnlyList<int>? scope=null)
    {
        if(scope is not null&&(options?.LearnExtended==true||options?.Metronome==true&&section==SwordShieldDataSection.Learnsets))throw new ArgumentException("Las opciones de Level Up (expandir, STAB, niveles) se aplican a todos los Pokémon, sin alcance.");var files=LoadData(section);if(section==SwordShieldDataSection.MoveLists&&options is not null){foreach(var pair in LoadData(SwordShieldDataSection.Moves))files[pair.Key]=pair.Value;if(_tutors is {} tutors)files[SwordShieldMoveLists.TutorsKey]=SwordShieldTutors.Pack(tutors);}if(options?.BadgeShop is not null&&section==SwordShieldDataSection.Shops)foreach(var pair in LoadData(SwordShieldDataSection.Items))files.TryAdd(pair.Key,pair.Value);if(options?.SpecialShopsOnly==true&&section==SwordShieldDataSection.Shops)options=options with{SpecialShopEntries=Array.AsReadOnly(SwordShieldShopClassification.SpecialShopIds(_gameplayOriginal[SwordShieldDataEditor.ShopPath]).ToArray())};if(section==SwordShieldDataSection.Learnsets&&options is {Metronome:false}&&(options.LearnPreEvolutions||SwordShieldLearnsets.HasReminderLevels(files[SwordShieldDataEditor.LearnPath])))foreach(var pair in LoadData(SwordShieldDataSection.Evolutions))files[pair.Key]=pair.Value;if(options?.ThreeStageStarters==true){foreach(var pair in LoadData(SwordShieldDataSection.Evolutions))files[pair.Key]=pair.Value;if(section==SwordShieldDataSection.Gifts){string giftPath=SwordShieldDataEditor.EventPath(section);var original=new Dictionary<string,byte[]>{{giftPath,_gameplayOriginal[giftPath]}};var entries=SwordShieldDataEditor.Read(section,original,_original).Where(c=>c.Field=="Especie"&&c.Value is 810 or 813 or 816).Select(c=>c.Entry).ToArray();if(entries.Length==0)throw new InvalidDataException("No se reconocen los registros de los iniciales en la extracción original. No se aplicará una suposición a regalos distintos.");options=options with{StarterEntries=Array.AsReadOnly(entries)};}}// Egg moves may grow (Expand): the randomizer applies the scope itself.
        var recordScope=scope;if(section==SwordShieldDataSection.EggMoves&&options?.EggMoves is {} egg&&scope is not null){options=options with{EggMoves=egg with{Entries=Array.AsReadOnly(scope.ToArray())}};scope=null;}
        var result=options is null?SwordShieldDataEditor.Edit(section,files,_draft,edits??Array.Empty<SwordShieldDataEdit>()):SwordShieldDataEditor.Randomize(section,files,_draft,options);if(scope is not null)
        {
            var rows=SwordShieldDataEditor.Read(section,files,_draft);var ids=rows.Select(c=>c.Entry).ToHashSet();if(scope.Count==0||scope.Any(id=>!ids.Contains(id)))throw new ArgumentException("Alcance inválido.");
            if(section==SwordShieldDataSection.Learnsets&&SwordShieldLearnsets.HasReminderLevels(files[SwordShieldDataEditor.LearnPath])){result=SwordShieldLearnsets.Only(files,result,scope.Distinct());VerifySource();return new(_id,RevisionHash,section,options?.Seed,result,options,recordScope?.ToArray());}
            var combined=files.ToDictionary(p=>p.Key,p=>p.Value);foreach(var pair in result.Files())combined[pair.Key]=pair.Value;
            var changed=SwordShieldDataEditor.Read(section,combined,combined.TryGetValue(PersonalRelativePath,out var p)?p:_draft).ToDictionary(c=>c.Key);
            var scoped=rows.Where(c=>scope.Contains(c.Entry)&&changed[c.Key].Value!=c.Value).Select(c=>new SwordShieldDataEdit(c.Key,changed[c.Key].Value)).ToArray();result=SwordShieldDataEditor.Edit(section,files,_draft,scoped);
        }
        if(section==SwordShieldDataSection.MoveLists)result=WithMachineTexts(result);
        VerifySource();return new(_id,RevisionHash,section,options?.Seed,result,options,recordScope?.ToArray());}
    /// <summary>The badges each group of <see cref="SwordShieldBadgeShop"/> asks for in the Pokémon Centers now; null when they sell none.</summary>
    internal string? SoldByBadges()=>SwordShieldBadgeShop.Read(LoadData(SwordShieldDataSection.Shops)[SwordShieldDataEditor.ShopPath]);
    /// <summary>What the special shops sell now and the single purchase can limit.</summary>
    internal IReadOnlyList<int> SoldInSpecialShops()
    {
        var files=LoadData(SwordShieldDataSection.Shops);var special=SwordShieldShopClassification.SpecialShopIds(files[SwordShieldDataEditor.ShopPath]).ToHashSet();
        return [..SwordShieldDataEditor.Read(SwordShieldDataSection.Shops,files,_draft,null).Where(c=>c.Field=="Objeto"&&special.Contains(c.Entry)&&SwordShieldSinglePurchase.Covers(c.Value)).Select(c=>c.Value).Distinct().Order()];
    }
    internal void SellByBadges(string badges)=>ApplyData(PreviewData(SwordShieldDataSection.Shops,null,new(0){BadgeShop=badges}));
    internal void ApplyData(SwordShieldDataPreview preview)=>Guarded(()=>ApplyDataCore(preview));
    private void ApplyDataCore(SwordShieldDataPreview preview)
    {
        RequireEditable();VerifySource();if(preview.Owner!=_id||preview.Revision!=RevisionHash)throw new InvalidOperationException("Vista previa desactualizada o ajena a este proyecto.");if(preview.Result.Changes.Count==0)return;
        var recipe=CaptureDataAction(preview);string before=RevisionHash;foreach(var p in preview.Result.Files()){if(p.Key==PersonalRelativePath)_draft=p.Value;else if(p.Value.AsSpan().SequenceEqual(Before(p.Key)))_gameplayDraft.Remove(p.Key);else _gameplayDraft[p.Key]=p.Value;}
        _dataHistory.Add(new(preview.Section,preview.Seed,preview.Result.Changes,before,RevisionHash,preview.Options,preview.Scope));AppendRecipe(recipe);
    }
    private IReadOnlyList<SwordShieldDataChange> DataNetChanges()=>_dataHistory.SelectMany(h=>h.Changes).GroupBy(c=>(c.Resource,c.Location,c.Field)).Select(g=>g.First() with{After=g.Last().After}).Where(c=>c.Before!=c.After).ToArray();
    private void VerifyDataListings(){foreach(var p in _dataListings){string path=Path.Combine(Root,"romfs",p.Key);CheckNoLinks(path);string pattern=p.Key=="bin/pml/waza"?"*.wazabin":p.Key=="bin/pml/evolution"?"evo_*.bin":"*.bin";if(!Directory.GetFiles(path,pattern).OrderBy(f=>f,StringComparer.Ordinal).SequenceEqual(p.Value))throw new IOException("Cambió el listado de datos: "+p.Key);}}
}
