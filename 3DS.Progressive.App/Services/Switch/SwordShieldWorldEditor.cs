using System.Globalization;
using System.Runtime.CompilerServices;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Models;
namespace ThreeDS.Progressive.Services.Switch;
internal sealed class SwordShieldWorldEditor:IProjectEditor,IOptionTemplateProjectEditor,IOptionTemplatePresentation,IWildEditorPresentation
{
    public string ImportOptionsLabel=>"Cargar template de "+RecordEditorView.InSentence(RecordEditorView.ShownTitle(Title));
    public string ExportOptionsLabel=>"Exportar template de "+RecordEditorView.InSentence(RecordEditorView.ShownTitle(Title));
    private readonly SwordShieldProject _project;
    private readonly SwordShieldOptionsStore _optionStore;
    public void ImportOptions(string path)=>_optionStore.Import(path,RandomOptions);
    public void ExportOptions(string path,IReadOnlyDictionary<string,int> values)=>_optionStore.Export(path,values,RandomOptions);
    public string CaptureOptions(IReadOnlyDictionary<string,int> values)=>_optionStore.Capture(values,RandomOptions);
    public void RestoreOptions(string json)=>_optionStore.Restore(json,RandomOptions);
    private readonly bool _items;
    private IReadOnlyList<SwordShieldWorldCell> _cells;
    private string _revision;
    private IReadOnlyList<MoveChoice>? _itemChoices;
    private readonly Guid _owner=Guid.NewGuid();
    private readonly ConditionalWeakTable<EditorProposal,SwordShieldGameplayPreview> _proposals=new();
    // Surprise battles (PokeFeur runtime encounters) prepared with a proposal of this page.
    private readonly ConditionalWeakTable<EditorProposal,PokeFeurPreview> _surprise=new();
    private static readonly MoveChoice[] SurpriseVisible=new[]{"Original · conservar modelos","Aleatorio en cada encuentro","Aleatorio por zona","Aleatorio global","Descubrimiento · original hasta revelar","Descubrimiento · señuelo aleatorio"}.Select((n,i)=>new MoveChoice(i,n)).ToArray();
    private static readonly MoveChoice[] SurpriseBattle=new[]{"Original","Aleatorio en cada encuentro","Aleatorio por zona","Aleatorio global"}.Select((n,i)=>new MoveChoice(i,n)).ToArray();
    private Dictionary<int,string> _regions=new();
    private readonly Dictionary<string,int> _regionIds=new(StringComparer.Ordinal);
    internal event Action? Changed;
    public string Title=>_items?"Objetos del mapa":"Encuentros";
    public bool UsesWildLayout=>!_items;
    internal string? FieldTmUnavailable {get;private set;}
    public IReadOnlyList<RecordEntry> Entries{get;private set;}=Array.Empty<RecordEntry>();
    internal SwordShieldWorldEditor(SwordShieldProject project,bool items){_optionStore=new(items?"FieldItems":"Encounters");_project=project;_items=items;_cells=Array.Empty<SwordShieldWorldCell>();_revision="";Refresh();}
    private void Refresh()
    {
        _cells=_project.ReadWorld(_items);_revision=_project.RevisionHash;
        var regions=_cells.Select(c=>c.Region).Distinct();
        if(_items)
        {
            var inventory=_project.InspectFieldTms(out string? unavailable);FieldTmUnavailable=unavailable;
            if(inventory is not null)regions=regions.Concat(inventory.Locations.Where(p=>p.Eligible).Select(p=>p.Area)).Distinct();
        }
        var names=regions.ToArray();foreach(string region in names)if(!_regionIds.ContainsKey(region))_regionIds[region]=_regionIds.Count+1;
        _regions=names.ToDictionary(name=>_regionIds[name],name=>name);Entries=_regions.Select(p=>new RecordEntry(p.Key,RegionLabel(p.Value))).ToArray();
    }
    private string RegionLabel(string region)
    {
        if(_items)return _project.Places?.Area(region) is string places?places+" · "+region:"Área "+region;
        if(_project.Places?.Encounters(region) is string label)return label;
        var parts=region.Split('/');return parts.Length==3?(parts[0].StartsWith("encount_symbol_",StringComparison.Ordinal)?"Visibles":"Ocultos")+" · zona "+int.Parse(parts[1]).ToString("000")+" · clima "+parts[2]:region;
    }
    private IReadOnlyList<MoveChoice>? Choices(SwordShieldWorldCell c)=>c.Field=="Especie"?_project.Entries.Where(e=>e.Form==0).Select(e=>new MoveChoice(e.Species,e.Name)).ToArray():c.Field=="Objeto"?(_itemChoices??=_project.WorldItemIds().Select(i=>new MoveChoice(i,_project.ItemName(i))).ToArray()):null;
    private string UiKey(SwordShieldWorldCell cell)=>_items?cell.Key:cell.Group.StartsWith("Pokémon ",StringComparison.Ordinal)?"S"+cell.Group.Split(' ').Last()+"."+(cell.Field=="Especie"?"Species":cell.Field=="Forma"?"Form":"Rate"):cell.Key;
    public IReadOnlyList<EditorGroup> Read(int id)
    {
        if(_revision!=_project.RevisionHash)Refresh();if(!_regions.TryGetValue(id,out var region))throw new ArgumentException("Área desconocida.");
        return _cells.Where(c=>c.Region==region).GroupBy(c=>_items?c.Group:c.Group=="Niveles"?"Niveles":"Encuentros").Select(g=>new EditorGroup(_items?_project.Places?.Group(region,g.Key)??g.Key:g.Key,g.Select(c=>new EditorField(UiKey(c),!_items&&c.Group!="Niveles"?c.Group+" · "+c.Field:c.Field,c.Value,c.Min,c.Max,Choices(c))).ToArray())).ToArray();
    }
    public void Save(int id,IReadOnlyDictionary<string,int> values)
    {
        if(_revision!=_project.RevisionHash)throw new InvalidOperationException("La sesión cambió. Vuelve a seleccionar el área antes de guardar.");EditorValues.Validate(Read(id),values);var edits=_cells.Where(c=>c.Region==_regions[id]&&values[UiKey(c)]!=c.Value).Select(c=>new SwordShieldDataEdit(c.Key,values[UiKey(c)])).ToArray();_project.ApplyGameplay(_project.PreviewWorld(_items,edits));Refresh();Changed?.Invoke();
    }
    public IReadOnlyList<EditorGroup> RandomOptions=>_optionStore.Apply(BaseRandomOptions);
    private IReadOnlyList<EditorGroup> BaseRandomOptions
    {
        get
        {
            var groups=new List<EditorGroup>{new(Title,new[]{new EditorField("Visible","Randomizar visibles",1,0,1),new EditorField("Hidden","Randomizar ocultos",1,0,1)})};
            if(_items){groups.Add(new(FieldTmUnavailable??"MT de campo · juego base 1.3.2",new[]{new EditorField("FieldTms","Randomizar MT del suelo",0,0,1),new EditorField("TmSeed","Semilla MT (0: nueva)",0,0,int.MaxValue)}));return groups;}
            // Species sources of the 3DS wild encounter randomizer (same labels and defaults).
            groups.Add(new("Especies permitidas",Enumerable.Range(1,8).Select(g=>new EditorField("G"+g,"Generación "+g,1,0,1)).Concat(new[]{new EditorField("Legends","Incluir legendarios",0,0,1),new EditorField("Events","Incluir legendarios de evento",0,0,1),
                new EditorField("MegaForms","Permitir formas de combate y fusiones durante la randomización",0,0,1),new EditorField("AlolanForms","Permitir formas regionales (Alola y Galar)",1,0,1),new EditorField("NoEarly","No usar evoluciones antes de su nivel",0,0,1),new EditorField("WildArea","Reemplazo de cada especie",0,0,3,new[]{new MoveChoice(0,"Distinto en cada ranura"),new(1,"El mismo en toda la zona"),new(3,"El mismo en todo el juego")}),new EditorField("CatchEmAll","Que aparezcan todas las especies permitidas",0,0,1),new EditorField("WildThemes","Un tipo por zona",0,0,1)}).ToArray()));
            var runtime=_project.PokeFeurCurrent;
            groups.Add(new("Combate sorpresa",new[]{new EditorField("Surprise","Activar randomizado sorpresa · el Pokémon que aparece en combate se sortea al iniciarlo (runtime en el ejecutable)",runtime?.Randomizer==true?1:0,0,1),
                new EditorField("SurpriseVisible","Pokémon visible",(int)(runtime?.Visible??PokeFeurVisibleMode.Vanilla),0,SurpriseVisible.Length-1,SurpriseVisible),
                new EditorField("SurpriseBattle","Pokémon de combate",(int)(runtime?.Battle??PokeFeurBattleMode.Random),0,SurpriseBattle.Length-1,SurpriseBattle)}));
            groups.Add(new("Niveles de salvajes",new[]{new EditorField("WildLevelPercent","Nivel de los salvajes (%)",100,1,1000)}));
            groups.Add(new("Incursiones Dinamax",new[]{new EditorField("Raids","Randomizar incursiones Dinamax",0,0,1),new EditorField("RaidSimilarBST","Mantener BST similar en incursiones",1,0,1),new EditorField("RaidLegends","Incluir legendarios en incursiones",0,0,1),new EditorField("RaidRewards","Randomizar recompensas de incursión (las DT siguen siendo DT)",0,0,1),new EditorField("RaidNoCandies","Quitar caramelos Exp. y raros de las recompensas",0,0,1)}));
            groups.Add(new("Aventuras Dinamax",new[]{new EditorField("Adventures","Randomizar Aventuras Dinamax (los legendarios se mantienen)",0,0,1),new EditorField("AdventureSimilarBST","Mantener BST similar en Aventuras Dinamax",1,0,1)}));
            groups.Add(new("Especies",new[]{new EditorField("SimilarBST","Mantener BST similar",0,0,1),new EditorField("Progressive","BST progresivo por nivel",0,0,1),new EditorField("FillEmpty","Llenar ranuras vacías existentes",0,0,1),new EditorField("EmptyMin","Tablas sin nivel · nivel mínimo",1,1,100),new EditorField("EmptyMax","Tablas sin nivel · nivel máximo",5,1,100)}));
            for(int i=0;i<SwordShieldBstRange.Defaults.Count;i++){var r=SwordShieldBstRange.Defaults[i];string key="BST."+i+".";groups.Add(new("Rango "+(i+1),new[]{new EditorField(key+"MinLevel","Nivel mínimo",r.MinLevel,1,100),new EditorField(key+"MaxLevel","Nivel máximo",r.MaxLevel,1,100),new EditorField(key+"MinBST","BST mínimo",r.MinBst,0,1530),new EditorField(key+"MaxBST","BST máximo",r.MaxBst,0,1530),new EditorField(key+"FullRandom","Full Random",0,0,1)}));}return groups;
        }
    }
    public EditorProposal Preview(IReadOnlyDictionary<string,int> options,IReadOnlyList<int> scope)
    {
        EditorValues.Validate(RandomOptions.Select(g=>g with{Fields=g.Fields.Where(f=>!f.Key.StartsWith("BST.",StringComparison.Ordinal)&&((f.Key is not ("FieldTms" or "TmSeed" or "Legends" or "Events" or "MegaForms" or "AlolanForms" or "Raids" or "RaidSimilarBST" or "RaidLegends" or "RaidRewards" or "RaidNoCandies" or "WildLevelPercent" or "NoEarly" or "WildArea" or "CatchEmAll" or "WildThemes" or "Adventures" or "AdventureSimilarBST" or "Surprise" or "SurpriseVisible" or "SurpriseBattle")&&!System.Text.RegularExpressions.Regex.IsMatch(f.Key,"^G[1-8]$"))||options.ContainsKey(f.Key))).ToArray()}),options);if(scope.Count==0||scope.Any(id=>!_regions.ContainsKey(id)))throw new ArgumentException("Alcance de áreas inválido.");
        int V(string key)=>options.GetValueOrDefault(key);var ranges=options.Where(p=>p.Key.StartsWith("BST.",StringComparison.Ordinal)).GroupBy(p=>p.Key.Split('.')[1]).Select(g=>{string key="BST."+g.Key+".";return new SwordShieldBstRange(V(key+"MinLevel"),V(key+"MaxLevel"),V(key+"MinBST"),V(key+"MaxBST"),V(key+"FullRandom")==1);}).ToArray();uint seed=_items&&V("FieldTms")==1&&V("TmSeed")>0?(uint)V("TmSeed"):SwitchSeed.New32()&int.MaxValue;
        // Options saved before the 3DS species filter lack its keys: their absence keeps every species, as before.
        var filter=!_items&&options.ContainsKey("G8")?new SwordShieldSpeciesFilter(Enumerable.Range(1,8).Where(g=>V("G"+g)==1).Aggregate(0,(m,g)=>m|1<<g),V("Legends")==1,V("Events")==1):null;
        var config=new SwordShieldGameplayOptions(seed,VisibleEncounters:!_items&&V("Visible")==1,HiddenEncounters:!_items&&V("Hidden")==1,VisibleItems:_items&&V("Visible")==1,HiddenItems:_items&&V("Hidden")==1,SimilarBst:V("SimilarBST")==1){SpeciesFilter=filter,Raids=!_items&&V("Raids")==1?new SwordShieldRaidOptions(V("RaidSimilarBST")==1,V("RaidLegends")==1):null,WildLevelPercent=!_items&&options.ContainsKey("WildLevelPercent")&&V("WildLevelPercent")!=100?V("WildLevelPercent"):null,WildArea=_items?0:V("WildArea"),WildCatchEmAll=!_items&&V("CatchEmAll")==1,WildTypeThemes=!_items&&V("WildThemes")==1,NoEarlyWildEvolutions=!_items&&V("NoEarly")==1,Adventures=!_items&&V("Adventures")==1?new SwordShieldAdventureOptions(V("AdventureSimilarBST")==1):null,RaidRewards=!_items&&(V("RaidRewards")==1||V("RaidNoCandies")==1)?new SwordShieldRaidRewardOptions(V("RaidRewards")==1,V("RaidNoCandies")==1):null,Forms=!_items&&options.ContainsKey("AlolanForms")?new SwordShieldFormOptions(true,V("AlolanForms")==1,V("MegaForms")==1):null,FieldTms=_items&&V("FieldTms")==1,FillEmptyEncounters=V("FillEmpty")==1,EmptyMinLevel=options.GetValueOrDefault("EmptyMin",1),EmptyMaxLevel=options.GetValueOrDefault("EmptyMax",5),ProgressiveBst=V("Progressive")==1,BstRanges=ranges,WorldScope=V("FillEmpty")==1&&scope.Count==Entries.Count?null:scope.Select(id=>_regions[id]).ToArray()};
        if(config.FieldTms&&FieldTmUnavailable is not null)
        {
            // Revalidate project integrity before reporting the optional MT incompatibility.
            try{_project.ReadFieldTms();}
            catch(System.IO.InvalidDataException ex){throw new InvalidOperationException(FieldTmUnavailable,ex);}
        }
        // Surprise battles share the runtime configuration with the level caps and tools: only its encounter fields change here.
        PokeFeurPreview? surprise=null;string surpriseText="";
        if(!_items&&options.ContainsKey("Surprise")&&(V("Surprise")==1||_project.PokeFeurCurrent?.Randomizer==true))
        {
            var current=_project.PokeFeurCurrent??new PokeFeurOptions();
            surprise=_project.PreviewPokeFeur(PokeFeurPackage.BuiltIn(_project.Identity.TitleId),current with{Randomizer=V("Surprise")==1,Visible=(PokeFeurVisibleMode)V("SurpriseVisible"),Battle=(PokeFeurBattleMode)V("SurpriseBattle"),Seed=SwitchSeed.New64()});
            surpriseText=V("Surprise")==1?" | Combate sorpresa activado":" | Combate sorpresa desactivado";
        }
        var data=_project.PreviewGameplay(config);var summary=data.Result.FieldTms is {} t?$" | MT: {t.Eligible} elegibles, {t.Modified} modificadas, {t.Protected} protegidas | DLC no habilitado":"";var proposal=new EditorProposal(_owner,"Randomizar "+Title+summary+surpriseText,(int)seed,Array.Empty<FileChange>(),data.Result.Changes.Select(c=>new BatchChange(0,c.Location,c.Field,c.Field=="MT del suelo"?SwordShieldFieldTms.Label(c.Before):c.Before.ToString(CultureInfo.InvariantCulture),c.Field=="MT del suelo"?SwordShieldFieldTms.Label(c.After):c.After.ToString(CultureInfo.InvariantCulture))),data.Result.FieldTms is null?new Dictionary<string,string>{{"Platform","SWSH"}}:new Dictionary<string,string>{{"Platform","SWSH"},{"Warnings",summary},{"WarningCount","1"}});_proposals.Add(proposal,data);if(surprise is not null)_surprise.Add(proposal,surprise);return proposal;
    }
    public void Apply(EditorProposal proposal){if(proposal.Owner!=_owner||!_proposals.TryGetValue(proposal,out var preview))throw new InvalidOperationException("Propuesta ajena a este editor.");_project.ApplyGameplay(preview);if(_surprise.TryGetValue(proposal,out var runtime)){_project.ApplyPokeFeur(runtime);_surprise.Remove(proposal);}_proposals.Remove(proposal);Refresh();Changed?.Invoke();}
}
