using System.Globalization;
using System.IO;
using System.Runtime.CompilerServices;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Models;
namespace ThreeDS.Progressive.Services.Switch;

/// <summary>Adapts NX storage to the exact editor contract used by CTR. The shared view never writes ROM files.</summary>
internal sealed partial class SwordShieldRecordEditor:ITrainerMovePowerEditor,ITemplateProjectEditor,IProjectEditor,IOptionTemplateProjectEditor,IOptionTemplatePresentation,ITrainerEditorPresentation,ITableEditorPresentation,IEconomyEditor,ITrainerTableMetadata,IContextualRecordEditor
{
    // E03/E04: the 3DS «Template de evoluciones», only in the evolution editor (an empty label hides the button elsewhere).
    public string TemplateButton=>_section==SwordShieldDataSection.Evolutions?"Template de evoluciones":_section==SwordShieldDataSection.Moves?"Balance y templates":"";
    public string TemplateHelp=>_section==SwordShieldDataSection.Moves?"Aplica los movimientos del CSV que cargues. Sirven los de 3DS: lo que este juego no tiene se deja fuera y se avisa.":"Se conservarán las evoluciones originales y se añadirán o actualizarán las rutas del CSV.";
    public string DefaultTemplatePath=>_section!=SwordShieldDataSection.Evolutions?"":Path.Combine(AppContext.BaseDirectory,"custom_balance_templates","evolutions_gen8.csv");
    public EditorProposal PreviewTemplate(string path,IReadOnlyList<int> scope)
    {
        if(_section==SwordShieldDataSection.Moves)
        {
            var edits=SwitchTemplates.Moves(_project,path,scope.ToHashSet());var made=_project.PreviewData(_section,edits.Edits.Select(e=>new SwordShieldDataEdit(e.Key,e.Value)).ToArray());
            var moves=new EditorProposal(_owner,TemplateButton,0,Array.Empty<FileChange>(),made.Result.Changes.Select(c=>new BatchChange(int.Parse(c.Location.Split('/')[0].Trim(),CultureInfo.InvariantCulture),c.Location,c.Field,c.Before.ToString(CultureInfo.InvariantCulture),c.After.ToString(CultureInfo.InvariantCulture))).ToArray(),new Dictionary<string,string>{{"Platform","SWSH"}}).Warned(edits.Notes);
            _proposals.Add(moves,made);return moves;
        }
        if(_section!=SwordShieldDataSection.Evolutions)throw new InvalidOperationException("El template solo existe en Evoluciones y Movimientos.");
        int[] ids=scope.Distinct().Order().ToArray();if(ids.Length==0||ids.Any(id=>!Entries.Any(e=>e.Id==id)))throw new ArgumentException("El alcance no contiene evoluciones válidas.");
        string Safe(Func<int,string> name,int id){try{return name(id);}catch(Exception ex) when (ex is ArgumentException or InvalidDataException or IndexOutOfRangeException or KeyNotFoundException){return "";}}
        var species=Enumerable.Range(0,899).Select(i=>Safe(_project.SpeciesName,i)).ToArray();var items=Enumerable.Range(0,1608).Select(i=>Safe(_project.ItemName,i)).ToArray();
        var rows=EvolutionTemplates.Load(Path.GetFullPath(path),species,items,8).Where(r=>ids.Contains(r.Source)).Select(r=>new SwordShieldEvolutionRoute(r.Source,r.Target,r.Method,r.Level,r.Argument,r.Form)).ToArray();
        if(rows.Length==0)throw new InvalidDataException("No hay filas del template dentro del alcance elegido.");
        var present=_project.Entries.Where(e=>e.Form==0).Select(e=>e.Species).ToHashSet();var skipped=rows.Where(r=>!present.Contains(r.Source)||!present.Contains(r.Target)).Select(r=>$"{r.Source} → {r.Target}: la especie no está en este juego.").ToArray();
        uint seed=SwitchSeed.New32()&int.MaxValue;// The rows are already limited to the scope; the cell scope would drop the routes written in empty slots.
        var data=_project.PreviewData(_section,null,new SwordShieldDataOptions(seed){EvolutionTemplate=rows});
        var changes=data.Result.Changes.Select(c=>new BatchChange(int.Parse(c.Location.Split('/')[0].Trim(),CultureInfo.InvariantCulture),c.Location,c.Field,c.Before.ToString(CultureInfo.InvariantCulture),c.After.ToString(CultureInfo.InvariantCulture))).ToArray();
        var proposal=new EditorProposal(_owner,"Template de evoluciones",0,Array.Empty<FileChange>(),changes,new Dictionary<string,string>{{"Platform","SWSH"},{"Warnings",string.Join("\n",skipped)},{"WarningCount",skipped.Length.ToString(CultureInfo.InvariantCulture)}});
        _proposals.Add(proposal,data);return proposal;
    }
    public string ImportOptionsLabel=>"Cargar template de "+RecordEditorView.InSentence(RecordEditorView.ShownTitle(Title));
    public string ExportOptionsLabel=>"Exportar template de "+RecordEditorView.InSentence(RecordEditorView.ShownTitle(Title));
    private readonly SwordShieldProject _project;
    private readonly SwordShieldOptionsStore _optionStore;
    public void ImportOptions(string path)=>_optionStore.Import(path,RandomOptions);
    public void ExportOptions(string path,IReadOnlyDictionary<string,int> values)=>_optionStore.Export(path,values,RandomOptions);
    public string CaptureOptions(IReadOnlyDictionary<string,int> values)=>_optionStore.Capture(values,RandomOptions);
    public void RestoreOptions(string json)=>_optionStore.Restore(json,RandomOptions);
    private readonly SwordShieldDataSection _section;
    public bool UsesRecordTable=>_section is SwordShieldDataSection.Learnsets or SwordShieldDataSection.Evolutions or SwordShieldDataSection.Machines or SwordShieldDataSection.Shops or SwordShieldDataSection.Items or SwordShieldDataSection.Pickup;
    public bool UsesTrainerLayout=>_section==SwordShieldDataSection.TrainerTeams;
    private readonly ConditionalWeakTable<EditorProposal,SwordShieldGameplayPreview> _trainerProposals=new();
    private readonly ConditionalWeakTable<EditorProposal,StrongBox<bool>> _affectionProposals=new(),_bagProposals=new();
    private readonly ConditionalWeakTable<EditorProposal,StrongBox<bool>> _tradeAnyProposals=new();
    private readonly Guid _owner=Guid.NewGuid();
    private readonly ConditionalWeakTable<EditorProposal,SwordShieldDataPreview> _proposals=new();
    private IReadOnlyList<SwordShieldDataCell> _cells;
    private string _revision;
    internal event Action? Changed;
    public string Title=>UsesTrainerLayout?"Entrenadores":SwitchDataEditorView.TitleFor(_section);
    public IReadOnlyList<RecordEntry> Entries{get;private set;}
    internal SwordShieldRecordEditor(SwordShieldProject project,SwordShieldDataSection section)
    {
        _optionStore=new(section.ToString());_project=project;_section=section;_cells=project.ReadData(section);_revision=project.RevisionHash;Entries=MakeEntries();
    }
    private IReadOnlyList<RecordEntry> MakeEntries()=>_cells.GroupBy(c=>c.Entry).Select(g=>new RecordEntry(g.Key,_section switch{SwordShieldDataSection.Moves=>_project.MoveName(g.Key),SwordShieldDataSection.Items=>_project.ItemName(g.Key),SwordShieldDataSection.TrainerTeams=>_project.TrainerName(g.Key),SwordShieldDataSection.Learnsets or SwordShieldDataSection.Machines or SwordShieldDataSection.Evolutions=>_project.Entries.FirstOrDefault(e=>e.Index==g.Key)?.Name??"Entrada "+g.Key,SwordShieldDataSection.EggMoves=>_project.EggMoveName(g.Key),SwordShieldDataSection.Shops=>_project.ShopName(g.Key) is {Length:>0} shop?shop:"Tienda "+g.Key,SwordShieldDataSection.Pickup=>SwordShieldPickup.BracketName(g.Key),SwordShieldDataSection.Facilities=>g.Key<SwordShieldTower.FirstPokemon?$"Entrenador {g.Key:000} · {_project.TowerTrainerName(g.Key)}":$"Pokémon {g.Key-SwordShieldTower.FirstPokemon:000} · {TowerPokemon(g.Key-SwordShieldTower.FirstPokemon)}",_=>Title+" "+g.Key})).ToArray();
    /// <summary>The facilities are only edited, as in 3DS.</summary>
    internal bool IsFacilities=>_section==SwordShieldDataSection.Facilities;
    private Dictionary<int,int>? _towerSpecies;
    private IReadOnlyList<MoveChoice>? _towerChoices;
    private string TowerPokemon(int set){_towerSpecies??=_cells.Where(c=>c.Field=="Especie").ToDictionary(c=>c.Entry-SwordShieldTower.FirstPokemon,c=>c.Value);return _project.SpeciesName(_towerSpecies.GetValueOrDefault(set));}
    private void Refresh(){_cells=_project.ReadData(_section);_towerSpecies=null;_towerChoices=null;_revision=_project.RevisionHash;Entries=MakeEntries();}
    private string UiKey(SwordShieldDataCell cell)
    {
        if(!UsesTrainerLayout)return cell.Key;
        string field=cell.Field switch {"Especie"=>"Species","Forma"=>"Form","Nivel"=>"Level","Objeto equipado"=>"Item",_=>cell.Field.StartsWith("Movimiento ")?"Move"+cell.Field.Split(' ').Last():cell.Field.StartsWith("IV ")?"IV"+cell.Mask:cell.Field.StartsWith("EV ")?"EV"+cell.Offset:cell.Field};
        return "P"+cell.Slot+"."+field;
    }
    internal static readonly IReadOnlyList<MoveChoice> EvolutionMethods=new string[] {"Ninguna","Amistad","Amistad de día","Amistad de noche","Subir de nivel","Intercambio","Intercambio con objeto","Intercambio Shelmet/Karrablast","Usar objeto","Ataque > Defensa","Ataque = Defensa","Ataque < Defensa","Azar < 5","Azar ≥ 5","Ninjask","Shedinja","Belleza","Objeto · macho","Objeto · hembra","Objeto equipado de día","Objeto equipado de noche","Conocer movimiento","Especie en el equipo","Nivel · macho","Nivel · hembra","Zona eléctrica","Bosque","Zona fría","Consola invertida","Afecto y tipo de movimiento","Tipo Siniestro en el equipo","Lluvia","Nivel de día","Nivel de noche","Hembra · forma 1","Sin uso","Versión del juego","De día · versión","De noche · versión","Monte","Atardecer","Ultraespacio · nivel","Ultraespacio · objeto","Golpes críticos en combate","PS perdidos en combate","Girar","Naturaleza · forma aguda","Naturaleza · forma grave","Torre de las Sombras","Torre de las Aguas"}.Select((name,id)=>new MoveChoice(id,name)).ToArray();
    private IReadOnlyList<MoveChoice>? Choices(SwordShieldDataCell cell)=>cell.Field switch
    {
        "Método"=>EvolutionMethods,
        SwordShieldTower.Choice when IsFacilities=>_towerChoices??=[..Enumerable.Range(cell.Min,cell.Max-cell.Min+1).Select(i=>new MoveChoice(i,TowerPokemon(i)))],
        "Naturaleza" when IsFacilities=>pk3DS.Core.NDS.NdsCells.Natures.Select((n,i)=>new MoveChoice(i,n)).ToArray(),
        "Tipo"=>new[]{"Normal","Lucha","Volador","Veneno","Tierra","Roca","Bicho","Fantasma","Acero","Fuego","Agua","Planta","Eléctrico","Psíquico","Hielo","Dragón","Siniestro","Hada"}.Select((n,i)=>new MoveChoice(i,n)).ToArray(),
        "Categoría"=>new[]{new MoveChoice(0,"Estado"),new(1,"Físico"),new(2,"Especial")},
        "Especie"=>_project.Entries.Where(e=>e.Form==0).Select(e=>new MoveChoice(e.Species,e.Name)).ToArray(),
        "Objeto" or "Objeto equipado"=>Enumerable.Range(cell.Min,cell.Max-cell.Min+1).Select(i=>new MoveChoice(i,_project.ItemName(i))).ToArray(),
        _ when _section==SwordShieldDataSection.Moves=>pk3DS.Core.Structures.MoveField.All.FirstOrDefault(x=>x.Label==cell.Field)?.For(cell.Value).Options?.Select((n,i)=>new MoveChoice(i,n)).ToArray(),
        _ when cell.Field.StartsWith("Movimiento",StringComparison.Ordinal)=>Enumerable.Range(cell.Min,cell.Max-cell.Min+1).Select(i=>new MoveChoice(i,_project.MoveName(i))).ToArray(),
        _=>null,
    };
    public IReadOnlyList<EditorGroup> Read(int id)=>ReadContext(id,new Dictionary<string,int>());
    public IReadOnlyList<EditorGroup> ReadContext(int id,IReadOnlyDictionary<string,int> values)
    {
        if(_revision!=_project.RevisionHash)Refresh();
        var rows=_cells.Where(c=>c.Entry==id).OrderBy(c=>!UsesTrainerLayout?0:c.Field switch{"Especie"=>0,"Nivel"=>1,"Forma"=>2,"Naturaleza"=>3,"Objeto equipado"=>4,_=>5}).ToArray();if(rows.Length==0)throw new ArgumentException("Entrada desconocida.");
        EditorField Of(SwordShieldDataCell c,string label)=>new(UiKey(c),label,values.GetValueOrDefault(UiKey(c),c.Value),c.Min,c.Max,ContextChoices(c,values));
        if(IsFacilities&&id<SwordShieldTower.FirstPokemon)return [new("Pokémon entre los que elige",rows.Select(c=>Of(c,$"Opción {c.Slot+1:000}")).ToArray())];
        if(_section==SwordShieldDataSection.Moves)return [..rows.GroupBy(c=>pk3DS.Core.Structures.MoveField.All.FirstOrDefault(x=>x.Label==c.Field)?.Group??pk3DS.Core.Structures.MoveField.Basic).Select(g=>new EditorGroup(g.Key,g.Select(c=>Of(c,c.Field)).ToArray()))];
        if(IsFacilities)return [..rows.GroupBy(c=>c.Field.StartsWith("Movimiento ",StringComparison.Ordinal)?"Movimientos":c.Field.StartsWith("EV ",StringComparison.Ordinal)?pk3DS.Core.NDS.NdsCells.FacilityEffort:"Pokémon").Select(g=>new EditorGroup(g.Key,g.Select(c=>Of(c,c.Field.StartsWith("EV ",StringComparison.Ordinal)?c.Field[3..]:c.Field)).ToArray()))];
        var groups=rows.GroupBy(c=>c.Slot).Select(g=>new EditorGroup(_section==SwordShieldDataSection.TrainerTeams?"Pokémon "+(g.Key+1):_section==SwordShieldDataSection.Shops?"E"+(g.Key/10000)+" · #"+(g.Key%10000+1):"#"+(g.Key+1)+(_section==SwordShieldDataSection.Pickup&&id>0?" · "+_project.ItemName(_cells.First(c=>c.Entry==0&&c.Slot==g.Key).Value):""),g.Select(c=>new EditorField(UiKey(c),c.Field,values.GetValueOrDefault(UiKey(c),c.Value),c.Min,c.Max,ContextChoices(c,values))).ToArray(),g.Key==rows[0].Slot)).ToArray();
        return groups;
    }
    public void Save(int id,IReadOnlyDictionary<string,int> values)
    {
        if(_revision!=_project.RevisionHash)throw new InvalidOperationException("La sesión cambió. Vuelve a seleccionar la entrada antes de guardar.");
        var rows=_cells.Where(c=>c.Entry==id).ToArray();EditorValues.Validate(Read(id),values);
        var edits=rows.Where(c=>values[UiKey(c)]!=c.Value).Select(c=>new SwordShieldDataEdit(c.Key,values[UiKey(c)])).ToArray();_project.ApplyData(_project.PreviewData(_section,edits));Refresh();Changed?.Invoke();
    }
    private static EditorField Flag(string key,string label,bool initial=false)=>new(key,label,initial?1:0,0,1);
    public IReadOnlyList<EditorGroup> RandomOptions=>_optionStore.Apply(BaseRandomOptions);
    private IReadOnlyList<EditorGroup> BaseRandomOptions=>UsesTrainerLayout?TrainerOptions():_section switch
    {
        // The 3DS «Randomizar movimientos» choices and rules (status moves keep their category; Struggle and Curse stay).
        SwordShieldDataSection.Moves=>new[]{new EditorGroup("Movimientos",new[]{Flag("Types","Tipos de movimientos",true),Flag("Categories","Categoría física/especial (conservar movimientos de estado)",true),Flag("Power","Potencia (de 20 a 150)"),Flag("Accuracy","Precisión (de 50 a 100)"),Flag("PP","PP (de 5 a 40)")})},
        // The 3DS static/gift/trade editor groups, with the choices that apply to each Sword/Shield event table.
        SwordShieldDataSection.Trades when _project.TradeAnySupported=>EventOptions(_section).Append(new EditorGroup("Pokémon pedido",new[]{Flag("AcceptAny","Aceptar cualquier Pokémon en los intercambios (sin huevos) · parche del ejecutable 1.3.2",_project.TradesAcceptAny)})).ToArray(),
        SwordShieldDataSection.Statics or SwordShieldDataSection.Gifts or SwordShieldDataSection.Trades=>EventOptions(_section),
        // The 3DS shop editor «Randomización» and «Restricciones» choices that exist in Sword/Shield (no BP, candies, vitamins or Mega Stones).
        SwordShieldDataSection.Shops=>new[]{new EditorGroup("Randomización",new[]{Flag("Enabled","Randomizar tiendas",false),Flag("SpecialShopsOnly","Solo tiendas especiales",true),Flag("ProtectX","Conservar objetos X",true),new EditorField("Guaranteed","Asegurar en las tiendas randomizadas",0,0,3,new MoveChoice[]{new(0,"Ninguno"),new(1,"Objetos evolutivos"),new(2,"Objetos de combate (X)"),new(3,"Evolutivos y de combate")})}),
            new EditorGroup("Restricciones",new[]{Flag("BanCapsule","Prohibir Cápsula Habilidad",false)})},
        // The 3DS item editor «Economía» group, plus the earlier Switch price randomizer.
        SwordShieldDataSection.Items=>new[]{new EditorGroup("Economía",new[]{new EditorField("PriceScale","Multiplicador de precios (%)",100,10,500),Flag("OnlyPaid","Modificar solo objetos con precio mayor que cero",true)}),
            new EditorGroup("Precios aleatorios",new[]{Flag("Enabled","Randomizar precios (1–50 000)",false)})},
        // The 3DS «Compatibilidad de MT» and tutor compatibility cards (Sanity, Follow Evolutions), plus the Switch percent randomizer.
        SwordShieldDataSection.Machines=>new[]{new EditorGroup("Compatibilidad de MT",new[]{Flag("Sanity","Compatibilidad garantizada · movimientos aprendidos por nivel",false),Flag("Follow","Las evoluciones heredan la compatibilidad",false)}),
            new EditorGroup("Compatibilidad de tutores",new[]{Flag("TutorSanity","Compatibilidad garantizada · movimientos aprendidos por nivel",false),Flag("TutorFollow","Las evoluciones heredan la compatibilidad",false)}),
            new EditorGroup("Randomizar compatibilidad",new[]{Flag("Enabled","Randomizar compatibilidad",false),new EditorField("Percent","Probabilidad (%)",50,0,100)})},
        // SWSH-003: the very option groups of the 3DS evolution editor, so randomizing feels the same as in Gen6/7.
        // Its own friendship and special levels are in «Evoluciones difíciles».
        SwordShieldDataSection.Evolutions=>GameEvolutionService.Options.Select(g=>g with{Fields=g.Fields.Where(f=>f.Key is not ("EvoFriendship" or "EvoSpecial")).ToArray()}).Append(new EditorGroup("Evoluciones difíciles",new[]{Flag("FriendshipToLevel","Evoluciones por amistad → por nivel (día y noche se conservan)",false),new EditorField("FriendshipLevel","Nivel para evoluciones por amistad",20,1,100),
            Flag("SpecialToLevel","Evoluciones especiales → por nivel (lugar, lluvia, críticos, girar…)",false),new EditorField("SpecialLevel","Nivel para evoluciones especiales",35,1,100)})).ToArray(),
        // The 3DS «Opciones originales» of the Egg Moves editor.
        SwordShieldDataSection.EggMoves=>new[]{new EditorGroup("Opciones originales",new[]{Flag("Expand","Ampliar lista de movimientos",true),new EditorField("Count","Movimientos por especie",18,1,SwordShieldEggMoves.MaxMoves),Flag("STAB","Priorizar movimientos STAB",true),new EditorField("STABPercent","Porcentaje STAB",33,0,100)})},
        // The same choices as in the other games.
        SwordShieldDataSection.Facilities=>Array.Empty<EditorGroup>(),
        SwordShieldDataSection.Pickup=>new[]{new EditorGroup("Recogida",new[]{new EditorField("Shuffle","Objetos que encuentra (la probabilidad de cada hueco no cambia)",2,1,3,new MoveChoice[]{new(1,"Barajar"),new(2,"Aleatorios"),new(3,"Aleatorios sin repetir")})}),new EditorGroup("Objetos aleatorios",new[]{Flag("NoBad","Excluir objetos poco útiles"),Flag("NoLuckyEgg","Excluir Huevo Suerte")},false)},
        _=>new[]{new EditorGroup(Title,new[]{Flag("Enabled","Randomizar "+RecordEditorView.InSentence(RecordEditorView.ShownTitle(Title)),false)})},
    };
    private static IReadOnlyList<EditorGroup> EventOptions(SwordShieldDataSection section)
    {
        var species=new List<EditorField>{Flag("Enabled","Randomizar especies",true)};
        if(section==SwordShieldDataSection.Gifts){species.Add(Flag("BasicStarter","Iniciales básicos en los tres regalos iniciales",false));species.Add(Flag("ThreeStage","Iniciales con tres etapas evolutivas",false));}
        for(int g=1;g<=8;g++)species.Add(Flag("G"+g,"Generación "+g,true));
        species.AddRange([Flag("Legends","Permitir Pokémon legendarios",true),Flag("Events","Permitir Pokémon de evento",true),Flag("SimilarBST","Limitar especies por BST similar",false),new EditorField("BST","Tolerancia BST (%) · 0 = libre",30,0,100)]);
        if(section==SwordShieldDataSection.Statics)species.Add(Flag("ProtectStory","Conservar Zacian, Zamazenta y Eternatus de la historia",true));
        species.Add(section==SwordShieldDataSection.Statics?Flag("LegendToLegend","Reemplazar legendarios por legendarios",false):Flag("NoLegendGifts","Bloquear legendarios en regalos e intercambios",true));
        species.AddRange([Flag("Forms","Randomizar formas",true),Flag("Mega","Permitir formas de combate y fusiones",false)]);
        var starters=section==SwordShieldDataSection.Gifts?new[]{new EditorGroup("Tipos y fuerza de los iniciales",[new EditorField("StarterTypes","Tipos de los iniciales",0,0,3,[new(0,"Cualquiera"),new(1,"Planta, Fuego y Agua"),new(2,"Tres tipos distintos"),new(3,"Los tres del mismo tipo")]),
            Flag("StarterSingleType","Solo especies de un tipo"),new EditorField("StarterMinBst","BST mínimo (0 = sin límite)",0,0,800),new EditorField("StarterMaxBst","BST máximo (0 = sin límite)",0,0,800)],false)}:[];
        return [new EditorGroup("Especies permitidas",species),..starters,new EditorGroup("Alcance de randomización",[Flag("ScaleLevels","Modificar niveles",false),new EditorField("LevelScale","Multiplicar niveles (%)",100,10,300),new EditorField("LevelFlat","Sumar niveles",0,-100,100)])];
    }
    private static SwordShieldEventOptions EventConfig(IReadOnlyDictionary<string,int> o)=>new(o["Enabled"]==1,Enumerable.Range(1,8).Where(g=>o["G"+g]==1).Aggregate(0,(m,g)=>m|1<<g),o["Legends"]==1,o["Events"]==1,
        o["SimilarBST"]==1,o["BST"],o.GetValueOrDefault("LegendToLegend")==1,o.GetValueOrDefault("NoLegendGifts")==1,o.GetValueOrDefault("BasicStarter")==1,o["ScaleLevels"]==1,o["LevelScale"],o["LevelFlat"]){Forms=o.GetValueOrDefault("Forms")==1?new SwordShieldFormOptions(true,true,o.GetValueOrDefault("Mega")==1):null,ProtectStoryLegends=o.GetValueOrDefault("ProtectStory")==1,Starters=GameStaticEncounterService.StarterRulesOf(o) is {Active:true} starters?starters:null};
    private static SwordShieldEvolutionOptions EvolutionOptions(IReadOnlyDictionary<string,int> o)=>new(o["Operation"],o["OriginalBST"]==1,o["Experience"]==1,o["Type"]==1,o["Legends"]==1,o["Events"]==1,
        o["Species"]==1,o["BST"],o["Trade"]==1,o["TradeLevel"]){Friendship=o.GetValueOrDefault("FriendshipToLevel")==1,FriendshipLevel=o.GetValueOrDefault("FriendshipLevel",20),Special=o.GetValueOrDefault("SpecialToLevel")==1,SpecialLevel=o.GetValueOrDefault("SpecialLevel",35),Limits=GameEvolutionService.LimitsOf(o) is {Active:true} limits?limits:null,NoTime=o.GetValueOrDefault("EvoTime")==1,MaxLevel=o.GetValueOrDefault("EvoMaxLevel")};
    internal bool HasTradeEvolutionAction=>_section==SwordShieldDataSection.Evolutions;
    internal EditorProposal PreviewTradeRemoval()
    {
        if(!HasTradeEvolutionAction)throw new InvalidOperationException("Se requiere el editor de evoluciones.");
        // The earlier action (trade → level 37, destinations and forms kept), recorded as before.
        return Preview(EditorValues.Flatten(RandomOptions),Entries.Select(e=>e.Id).ToArray(),legacyTrade:true);
    }
    internal bool HasMetronomeAction=>_section==SwordShieldDataSection.Moves;
    /// <summary>«Modo Metrónomo» of the 3DS move editor, on the given moves.</summary>
    public EditorProposal PreviewMetronome(IReadOnlyList<int> scope)
    {
        if(!HasMetronomeAction)throw new InvalidOperationException("Se requiere el editor de movimientos.");
        return Preview(EditorValues.Flatten(RandomOptions),scope,legacyTrade:false,metronome:true);
    }
    public EditorProposal Preview(IReadOnlyDictionary<string,int> options,IReadOnlyList<int> scope)=>Preview(options,scope,legacyTrade:false);
    private EditorProposal Preview(IReadOnlyDictionary<string,int> options,IReadOnlyList<int> scope,bool legacyTrade,bool metronome=false)
    {
        if(UsesTrainerLayout)return PreviewTrainers(options,scope);
        EditorValues.Validate(RandomOptions,options);uint seed=SwitchSeed.New32()&int.MaxValue;bool enabled=options.GetValueOrDefault("Enabled")==1||options.GetValueOrDefault("Trade")==1||options.GetValueOrDefault("Types")==1||options.GetValueOrDefault("Categories")==1;
        var config=new SwordShieldDataOptions(seed,options.GetValueOrDefault("Trade")==1,options.GetValueOrDefault("Percent",50),options.GetValueOrDefault("Types")==1,options.GetValueOrDefault("Categories")==1,options.GetValueOrDefault("SimilarBST")==1,options.GetValueOrDefault("ThreeStage")==1,options.GetValueOrDefault("SpecialShopsOnly",1)==1);
        if(_section is SwordShieldDataSection.Statics or SwordShieldDataSection.Gifts or SwordShieldDataSection.Trades){enabled=true;config=config with{Event=EventConfig(options)};}
        if(_section==SwordShieldDataSection.Shops){enabled=true;config=config with{Shops=new(options["Enabled"]==1,options["ProtectX"]==1,options["BanCapsule"]==1){Guaranteed=options.GetValueOrDefault("Guaranteed")}};}
        // Items: the 3DS multiplier, unless the earlier random prices are chosen (they replace every price, as before).
        if(_section==SwordShieldDataSection.Items&&options["Enabled"]==0){enabled=true;config=config with{Items=new(options["PriceScale"],options["OnlyPaid"]==1)};}
        if(_section==SwordShieldDataSection.Machines){enabled=true;config=config with{Machines=new(options["Enabled"]==1,options["Sanity"]==1,options["Follow"]==1,options["TutorSanity"]==1,options["TutorFollow"]==1)};}
        if(_section==SwordShieldDataSection.EggMoves){enabled=true;config=config with{EggMoves=new(options["Expand"]==1,options["Count"],options["STAB"]==1,options["STABPercent"])};}
        if(_section==SwordShieldDataSection.Pickup){enabled=true;config=config with{Pickup=new(options["Shuffle"],options["NoBad"]==1,options["NoLuckyEgg"]==1)};}
        if(_section==SwordShieldDataSection.Moves)config=metronome?new SwordShieldDataOptions(seed){Metronome=true}:config with{ClassicMoves=true,RandomPower=options.GetValueOrDefault("Power")==1,RandomAccuracy=options.GetValueOrDefault("Accuracy")==1,RandomPp=options.GetValueOrDefault("PP")==1};
        enabled|=config.RandomPower||config.RandomAccuracy||config.RandomPp;
        enabled|=metronome;
        if(_section==SwordShieldDataSection.Evolutions){enabled=true;config=legacyTrade?new SwordShieldDataOptions(seed,RemoveTradeEvolutions:true):config with{RemoveTradeEvolutions=false,Evolution=EvolutionOptions(options)};}
        var data=enabled?_project.PreviewData(_section,null,config,scope):_project.PreviewData(_section,Array.Empty<SwordShieldDataEdit>());
        var changes=data.Result.Changes.Select(c=>new BatchChange(int.Parse(c.Location.Split('/')[0].Trim(),CultureInfo.InvariantCulture),c.Location,c.Field,c.Before.ToString(CultureInfo.InvariantCulture),c.After.ToString(CultureInfo.InvariantCulture))).ToArray();
        // «Aceptar cualquier Pokémon» travels with the proposal; it is its own recorded action when applied.
        bool? acceptAny=_section==SwordShieldDataSection.Trades&&options.ContainsKey("AcceptAny")&&(options["AcceptAny"]==1)!=_project.TradesAcceptAny?options["AcceptAny"]==1:null;
        if(acceptAny is bool any)changes=changes.Append(new BatchChange(0,"Intercambios (field_trade.bin y exefs/main)","Pokémon pedido",any?"Especie fija":"Cualquiera",any?"Cualquiera (sin huevos)":"Especie fija")).ToArray();
        var proposal=new EditorProposal(_owner,"Randomizar "+Title,unchecked((int)seed),Array.Empty<FileChange>(),changes,new Dictionary<string,string>{{"Platform","SWSH"},{"Seed",seed.ToString(CultureInfo.InvariantCulture)}});_proposals.Add(proposal,data);if(acceptAny is bool pending)_tradeAnyProposals.Add(proposal,new StrongBox<bool>(pending));return proposal;
    }
    public void Apply(EditorProposal proposal)
    {
        if(proposal.Owner==_owner&&_trainerProposals.TryGetValue(proposal,out var trainer)){_project.ApplyGameplay(trainer);_trainerProposals.Remove(proposal);if(_affectionProposals.TryGetValue(proposal,out var affection)){_project.SetAffectionRemoved(affection.Value);_affectionProposals.Remove(proposal);}if(_bagProposals.TryGetValue(proposal,out var bag)){_project.SetTrainerBagHidden(bag.Value);_bagProposals.Remove(proposal);}Refresh();Changed?.Invoke();return;}
        if(proposal.Owner!=_owner||!_proposals.TryGetValue(proposal,out var data))throw new InvalidOperationException("Propuesta ajena a este editor.");
        if(data.Result.Changes.Count>0||!_tradeAnyProposals.TryGetValue(proposal,out _))_project.ApplyData(data);_proposals.Remove(proposal);
        if(_tradeAnyProposals.TryGetValue(proposal,out var any)){_project.SetTradesAcceptAny(any.Value);_tradeAnyProposals.Remove(proposal);}
        Refresh();Changed?.Invoke();
    }
}
