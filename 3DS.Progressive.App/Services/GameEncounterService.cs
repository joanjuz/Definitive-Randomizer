using System.IO;
using pk3DS.Core;
using pk3DS.Core.CTR;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

public sealed partial class GameEncounterService : ArchiveProjectEditor, IOptionTemplateProjectEditor
{
    private sealed record Location(int File,int Table,int Offset,int Map,string Name,string Place);
    private readonly Dictionary<int,Location> _locations=[];
    private readonly (string Name,int Count)[] _types;
    private List<(int MinLevel,int MaxLevel,int MinBST,int MaxBST,bool FullRandom)> _bstRanges=
    [
        (1,10,180,320,false),(11,20,220,380,false),(21,30,280,450,false),
        (31,40,340,520,false),(41,50,400,580,false),(51,100,480,680,false)
    ];
    internal void RestoreRangeOptions(IReadOnlyDictionary<string,int> values)
    {
        var groups=values.Where(p=>p.Key.StartsWith("BST.",StringComparison.Ordinal))
            .GroupBy(p=>int.Parse(p.Key.Split('.')[1])).OrderBy(p=>p.Key).ToArray();
        if(groups.Length==0)return;
        _bstRanges=groups.Select(g=>
        {
            int V(string name)=>g.First(p=>p.Key.EndsWith("."+name,StringComparison.Ordinal)).Value;
            return (V("MinLevel"),V("MaxLevel"),V("MinBST"),V("MaxBST"),V("FullRandom")==1);
        }).ToList();
    }

    // Gen7 shares encdata with map/event resources: only every eleventh
    // member at index 9 contains encounter tables. Keep all other members opaque.
    protected override bool NeedsArchiveRecord(string archive,int index)=>Config.Generation!=7||archive!="encdata"||index%11==9;

    protected override bool CacheDisplayRecords=>true;
    /// <summary>
    /// Where a record is stored: unlike its position in the list, it does not move when a ROM adds zones (ROM analysis). The archive file in
    /// Gen6; in Gen7, also its table and whether it is the night one.
    /// </summary>
    internal int PlaceOf(int id){var l=_locations[id];return Config.Generation==6?l.File:checked(l.File*1000+l.Table*2+(l.Offset==4?0:1));}

    internal (int Map,string Place) AreaOf(int id)=>(_locations[id].Map,_locations[id].Place);

    public GameEncounterService(GameProjectSession project):this(project,default){}
    public GameEncounterService(GameProjectSession project,CancellationToken cancellationToken):base(project,cancellationToken,"encdata")
    {
        cancellationToken.ThrowIfCancellationRequested();
        _types=Config.XY?[("Hierba",12),("Hierba alta",12),("Flores rojas",12),("Flores amarillas",12),("Flores moradas",12),("Surf",5),("Golpe Roca",5),("Caña vieja",3),("Caña buena",3),("Supercaña",3),("Horda 60%",5),("Horda 35%",5),("Horda 5%",5)]
            :[("Hierba",12),("Hierba alta",12),("Enjambre",3),("Surf",5),("Golpe Roca",5),("Caña vieja",3),("Caña buena",3),("Supercaña",3),("Horda 60%",5),("Horda 35%",5),("Horda 5%",5)];
        var records=DisplayRecords()["encdata"];var names=new Dictionary<int,string>();
        if(Config.Generation==7)
        {
            try
            {
                var areas=Area7.GetArray(InitialArchive("encdata"),Config.GetlzGARCData("zonedata"),Config.GetlzGARCData("worlddata"),Config.GetText(TextName.metlist_000000));
                foreach(var area in areas)
                {
                    if(!string.IsNullOrWhiteSpace(area.Name))names[area.FileNumber]=area.Name;
                    _zoneIndicesByFile[area.FileNumber]=area.Zones.Select(zone=>zone.Index).ToArray();
                }
            }
            catch (Exception ex) when(ex is IOException or ArgumentException or IndexOutOfRangeException or NullReferenceException or InvalidOperationException or FormatException) { }
            for(int file=9;file<records.Length;file+=11)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if(records[file].Length==0)continue;
                byte[][] tables=Mini.UnpackMini(records[file],"EA")??throw new InvalidDataException("Tabla de encuentros EA no reconocida.");
                for(int t=0;t<tables.Length;t++)
                {
                    if(tables[t].Length==0)continue;
                    if(tables[t].Length<0x2CC)throw new InvalidDataException("Tabla de día/noche incompleta.");
                    for(int day=0;day<2;day++)
                    {
                        int id=_locations.Count+1;string area=names.GetValueOrDefault(file,$"Área {(file-9)/11:000}");
                        _locations.Add(id,new(file,t,4+day*0x164,(file-9)/11,$"{area} · tabla {t+1} · {(day==0?"Día":"Noche")}",area));
                    }
                }
            }
        }
        else
        {
            int start=Config.XY?1:2,size=Config.XY?0x178:0xF6;var zones=records[0];var places=Config.GetText(TextName.metlist_000000);
            for(int file=start;file<records.Length;file++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                byte[] record=records[file];if(record.Length<20)continue;
                int offset=checked(BitConverter.ToInt32(record,16)+(Config.XY?16:14));
                if(offset<20||offset>record.Length-size)continue;
                int map=file-start,nameOffset=map*56+28,nameId=nameOffset+1<zones.Length?zones[nameOffset]|((zones[nameOffset+1]&1)<<8):-1;
                string name=nameId>=0&&nameId<places.Length?places[nameId]:$"Mapa {map:000}";
                _locations.Add(_locations.Count+1,new(file,0,offset,map,$"{map:000} · {name}",name));
            }
        }
        ReleaseInitialSources();
        Entries=_locations.Select(p=>new RecordEntry(p.Key,p.Value.Name)).ToArray();
        if(Entries.Count==0)throw new InvalidDataException("No se encontraron tablas de encuentros editables.");
    }
    public override string Title=>"Encuentros";
    public override IReadOnlyList<EditorGroup> RandomOptions
    {
        get
        {
            var groups=new List<EditorGroup>
            {
                new("Especies permitidas",[
                    Field("Species","Randomizar especies",1,0,1),
                    Field("G1","Generación 1",1,0,1),Field("G2","Generación 2",1,0,1),
                    Field("G3","Generación 3",1,0,1),Field("G4","Generación 4",1,0,1),
                    Field("G5","Generación 5",1,0,1),Field("G6","Generación 6",1,0,1),
                    Field("G7","Generación 7",Config.Generation==7?1:0,0,Config.Generation==7?1:0),
                    ..NewGenerations(),
                    Field("Legends","Incluir legendarios",0,0,1),
                    Field("Events","Incluir legendarios de evento",0,0,1),
                    Field("SimilarBST","Mantener BST similar",0,0,1),
                    Field("MegaForms","Permitir formas Mega/batalla durante la randomización",0,0,1),
                    Field("AlolanForms","Permitir formas de Alola",1,0,1),
                    Field("UniquePerTable","Priorizar especies distintas en cada fila",0,0,1),
                    Field("RelaxBST","Usar BST más cercano si la tolerancia queda vacía",0,0,1),
                    ..(Config.Generation==7?new[]{Field("FormBST","BST progresivo también en la forma",0,0,1)}:[]),
                    Field("NoEarly","No usar evoluciones antes de su nivel",0,0,1),
                    // In Gen7 each file is already a whole place.
                    Field("WildArea","Reemplazo de cada especie",0,0,3,
                        [new(0,"Distinto en cada casilla"),new(1,"El mismo en todo el mapa"),..Config.Generation==7?Array.Empty<MoveChoice>():[new(2,"El mismo en todos los mapas con el mismo nombre")],new(3,"El mismo en todo el juego")]),
                    Field("CatchEmAll","Que aparezcan todas las especies permitidas",0,0,1),
                    Field("WildThemes","Un tipo por zona",0,0,1),
                    ..(Config.Generation==6?new[]{Field("SplitMethods","Al repartir por mapa, separar tierra, surf y pesca",0,0,1)}:[]),
                    Field("SkipInaccessible","No randomizar tablas inaccesibles (Gen7)",0,0,1),
                    Field("PreservePlaceholders","Proteger tablas internas de Pikipek",0,0,1),
                    Field("BST","Tolerancia BST (%) · 0 = libre",30,0,100),
                    Field("Progressive","BST progresivo por nivel",0,0,1)
                ]),
                new("Slots y SOS",[
                    Field("SlotMode","Aleatorización: 0 Todo / 1 Normal / 2 SOS / 3 Copiar Normal a SOS",
                        0,0,Config.Generation==7?3:0,
                        [new(0,"Todas las tablas"),new(1,"Solo encuentros normales"),
                         new(2,"Solo SOS"),new(3,"Normal + copiar a SOS")]),
                    Field("SOS","Incluir aliados SOS y clima",1,0,1),
                    Field("Weather","Randomizar fila SOS meteorológica",1,0,1),
                    Field("AllCanCallAllies","Cualquier Pokémon puede pedir ayuda SOS (rellenar slots vacíos)",0,0,1)
                ]),
                new("Niveles",[
                    Field("ModifyLevel","Modificar niveles al randomizar",1,0,1),
                    Field("LevelScale","Multiplicador de niveles (%)",100,1,500),
                    Field("LevelFlat","Ajuste plano (-100 a 100)",0,-100,100),
                    Field("KeepRange","Mantener mínimo y máximo diferenciados",1,0,1)
                ])
            };
            {
                for(int i=0;i<_bstRanges.Count;i++)
                {
                    var range=_bstRanges[i];
                    string prefix=$"BST.{i}.";
                    groups.Add(new($"Rango BST {i+1}",[
                        Field(prefix+"MinLevel","Nivel inicial",range.MinLevel,1,100),
                        Field(prefix+"MaxLevel","Nivel final",range.MaxLevel,1,100),
                        Field(prefix+"MinBST","BST mínimo",range.MinBST,1,999),
                        Field(prefix+"MaxBST","BST máximo",range.MaxBST,1,999),
                        Field(prefix+"FullRandom","Randomización libre en este rango",range.FullRandom?1:0,0,1)
                    ],false));
                }
            }
            return _wildTemplateDefaults is null ? groups : groups.Select(g=>g with
            {Fields=g.Fields.Select(f=>f with {Value=WildDefault(f.Key,f.Value)}).ToArray()}).ToArray();
        }
    }
    private byte[] Table(int id,Dictionary<string,byte[][]> records)
    {
        var l=_locations[id];return Config.Generation==7?Mini.UnpackMini(records["encdata"][l.File],"EA")[l.Table]:records["encdata"][l.File];
    }
    protected override IReadOnlyList<EditorGroup> ReadRecord(int id,Dictionary<string,byte[][]> records)
    {
        var location=_locations[id];byte[] table=Table(id,records);int offset=location.Offset;
        var groups=new List<EditorGroup>();
        if(Config.Generation==7)
        {
            var general=new List<EditorField>{Field("Min","Nivel mínimo",table[offset],0,100),Field("Max","Nivel máximo",table[offset+1],0,100)};
            for(int i=0;i<10;i++)general.Add(Field("Rate"+i,$"Probabilidad slot {i+1} (%)",table[offset+2+i],0,100));
            groups.Add(new("Niveles y probabilidades",general));
            for(int group=0;group<9;group++)
            {
                var f=new List<EditorField>();int count=group==8?6:10;
                for(int i=0;i<count;i++)
                {
                    uint raw=BitConverter.ToUInt32(table,offset+(group==8?0x14C+i*4:12+group*40+i*4));string k=$"S{group}.{i}.";
                    f.Add(Field(k+"Species",$"Slot {i+1} · especie",(int)(raw&0x7FF),0,Config.MaxSpeciesID,SpeciesChoices));
                    f.Add(Field(k+"Form",$"Slot {i+1} · forma",(int)((raw>>11)&31),0,31));
                }
                groups.Add(new(group==0?"Encuentros principales":group==8?"SOS por clima":$"Tabla SOS {group}",f,group==0));
            }
        }
        else
        {
            int slot=0;
            foreach(var type in _types)
            {
                var f=new List<EditorField>();
                for(int n=0;n<type.Count;n++,slot++)
                {
                    int at=offset+slot*4,raw=BitConverter.ToUInt16(table,at);string k=$"S{slot}.";
                    f.Add(Field(k+"Species",$"Slot {n+1} · especie",raw&0x7FF,0,Config.MaxSpeciesID,SpeciesChoices));
                    f.Add(Field(k+"Form",$"Slot {n+1} · forma",raw>>11,0,31));
                    f.Add(Field(k+"Min",$"Slot {n+1} · nivel mínimo",table[at+2],0,100));f.Add(Field(k+"Max",$"Slot {n+1} · nivel máximo",table[at+3],0,100));
                }
                groups.Add(new(type.Name,f,groups.Count==0));
            }
        }
        return groups;
    }
    protected override void WriteRecord(int id,IReadOnlyDictionary<string,int> v,Dictionary<string,byte[][]> records)
    {
        var l=_locations[id];byte[] table=Table(id,records);int o=l.Offset;
        if(Config.Generation==7)
        {
            if(v["Min"]>v["Max"])throw new ArgumentException("El nivel mínimo supera al máximo.");
            int probability=Enumerable.Range(0,10).Sum(i=>v["Rate"+i]);
            if(probability is not (0 or 100))
                throw new ArgumentException($"Las probabilidades de encuentros deben sumar 0% o 100%, no {probability}%.");
            table[o]=(byte)v["Min"];table[o+1]=(byte)v["Max"];
            for(int i=0;i<10;i++)table[o+2+i]=(byte)v["Rate"+i];
            for(int group=0;group<9;group++)for(int i=0;i<(group==8?6:10);i++)
            {
                string k=$"S{group}.{i}.";int at=o+(group==8?0x14C+i*4:12+group*40+i*4);
                uint preserved=BitConverter.ToUInt32(table,at)&0xFFFF0000u;
                BitConverter.GetBytes(preserved|(uint)v[k+"Species"]|((uint)v[k+"Form"]<<11)).CopyTo(table,at);
            }
            byte[][] tables=Mini.UnpackMini(records["encdata"][l.File],"EA");tables[l.Table]=table;
            records["encdata"][l.File]=Mini.PackMini(tables,"EA");
        }
        else
        {
            for(int i=0;i<_types.Sum(t=>t.Count);i++)
            {
                string k=$"S{i}.";int at=o+i*4;if(v[k+"Min"]>v[k+"Max"])throw new ArgumentException($"Slot {i+1}: el nivel mínimo supera al máximo.");
                BitConverter.GetBytes((ushort)(v[k+"Species"]|(v[k+"Form"]<<11))).CopyTo(table,at);
                table[at+2]=(byte)v[k+"Min"];table[at+3]=(byte)v[k+"Max"];
            }
            if(Config.ORAS)
            {
                byte[] storage=records["encdata"][1];int at=(l.Map+1)*4;
                if(at+4>storage.Length)throw new InvalidDataException("La tabla de encuentros compartida de ORAS está incompleta.");
                int target=checked(BitConverter.ToInt32(storage,at)+14);
                if(target<0||target>storage.Length-0xF4)throw new InvalidDataException("Offset compartido de ORAS fuera de rango.");
                table.AsSpan(o,0xF4).CopyTo(storage.AsSpan(target,0xF4));
            }
        }
    }
    // SMWE's slot modes: 0=all, 1=regular, 2=SOS (incl. weather),
    // 3=regular then copy into ordinary SOS. Weather must never be
    // randomized in modes 1 and 3, regardless of its checkbox.
    internal static bool ShouldRandomizeWildGroup(int group,int slotMode,
        bool includeSos,bool includeWeather)
    {
        if(slotMode is <0 or >3)throw new ArgumentOutOfRangeException(nameof(slotMode));
        return group switch
        {
            0 => slotMode!=2,
            >=1 and <=7 => includeSos && slotMode is 0 or 2,
            8 => includeSos && includeWeather && slotMode is 0 or 2,
            _ => false
        };
    }

    private protected override bool UsesOperationSeeds=>true;
    private protected override CapturedOperation CaptureRandomization(IReadOnlyDictionary<string,int> options,int[] ids,RngContext rng)
    {
        // «FormBST» (P2.4) is recorded only when on: an operation without it is the earlier behaviour, with the same bytes as before.
        var config=new System.Text.Json.Nodes.JsonObject{["Options"]=HistoryCapture.Options(options,options.Keys.Where(k=>!Later.Contains(k)||options[k]!=0)),["Scope"]=HistoryCapture.Scope(ids,Entries.Count)};
        var embedded=new List<byte[]>();
        // The effective Wild template: the loaded one (with anything this version does not edit) plus the applied options.
        if(SupportsWildTemplate){byte[] template=HistoryCapture.Text(CaptureOptions(options));embedded.Add(template);config["TemplateSha256"]=ProjectHistory.Hash(template);}
        // Before anything is drawn: the species pools read Personal from the session.
        string[] evolutions=options.GetValueOrDefault("NoEarly")==1?["evolution"]:[];
        var inputs=SessionInputs.Prepare(Config,rng,Config.Generation==7?["personal","zonedata","worlddata",..evolutions]:["personal",..evolutions]);
        var captured=HistoryCapture.Seeded("encounters.randomize",config,rng,null,embedded);
        // P1.4-E R02: properties of ranges whose identity could not be accredited are stated, never moved to another row nor dropped in silence.
        if(SupportsWildTemplate&&LostRangeProperties.Count>0)
            captured=captured with {Coverage="partial",Reason="El template Wild no conserva propiedades desconocidas de rangos que se eliminaron, dividieron, combinaron o cambiaron de niveles: "+
                string.Join("; ",LostRangeProperties)+"."};
        return inputs.Credit(captured);
    }
    /// <summary>Options added after the first recipes: without them an operation is the earlier one, and they are recorded only when used.</summary>
    internal static readonly string[] Later=["FormBST","NoEarly","WildArea","SplitMethods","CatchEmAll","WildThemes"];
    private HashSet<int> _missing=[];
    private Dictionary<string,int> _themes=[];
    private Random? _draw;
    private Dictionary<(string Place,int Original),(int Species,int Form)> _areaChoices=[];
    private Dictionary<string,HashSet<int>> _areaUsed=[];
    private pk3DS.Core.NDS.NdsStages? _stages;
    /// <summary>Land, water or fishing: the kind of encounter of a Gen6 slot.</summary>
    private string Medium(string key)
    {
        int slot=int.Parse(key[1..key.IndexOf('.')],System.Globalization.CultureInfo.InvariantCulture);
        foreach(var (name,count) in _types)
        {
            if(slot<count)return name=="Surf"?"water":name.Contains("aña",StringComparison.Ordinal)?"fishing":"land";
            slot-=count;
        }
        return "land";
    }
    protected override Dictionary<string,int> Randomize(int id,IReadOnlyDictionary<string,int> options,Dictionary<string,byte[][]> records,Random random)
    {
        var values=EditorValues.Flatten(ReadRecord(id,records));
        // Optional safeguards; both default off for vanilla backward compatibility.
        if(Config.Generation==7)
        {
            if(options["SkipInaccessible"]==1 && !AccessibleForProgression(_locations[id]))
                return values;
            if(options["PreservePlaceholders"]==1 &&
               Enumerable.Range(0,10).All(i=>values[$"S0.{i}.Species"]==731))
                return values;
        }
        if(options["SimilarBST"]==1&&options["Progressive"]==1)
            throw new ArgumentException("Elige solo un modo BST: similar o progresivo.");
        if(Config.Generation==7&&options.GetValueOrDefault("WildArea")==2)
            throw new ArgumentException("El reparto por nombre de mapa es de X/Y y Rubí Omega/Zafiro Alfa.");
        if(!Enumerable.Range(1,Config.Limits.Expanded?9:Config.Generation).Any(i=>options.GetValueOrDefault($"G{i}")==1))
            throw new ArgumentException("Selecciona al menos una generación.");
        var picker=new SpeciesRandomizer(Config)
        {
            G1=options["G1"]==1,G2=options["G2"]==1,G3=options["G3"]==1,
            G4=options["G4"]==1,G5=options["G5"]==1,G6=options["G6"]==1,
            G7=Config.Generation==7&&options["G7"]==1,G8=options.GetValueOrDefault("G8")==1,G9=options.GetValueOrDefault("G9")==1,
            L=options["Legends"]==1,E=options["Events"]==1,rBST=false
        };
        int[] allowed=picker.GetAllowedSpeciesPool().Where(species=>species>=1&&
            species<=Config.MaxSpeciesID&&species<Config.Personal.Table.Length).ToArray();
        if(allowed.Length==0)throw new InvalidDataException("El filtro no permite ninguna especie.");
        var ranges=new List<(int MinLevel,int MaxLevel,int MinBST,int MaxBST,bool FullRandom)>();
        if(options["Progressive"]==1)
        {
            for(int i=0;i<_bstRanges.Count;i++)
            {
                string k=$"BST.{i}.";
                int lo=options[k+"MinLevel"],hi=options[k+"MaxLevel"];
                int min=options[k+"MinBST"],max=options[k+"MaxBST"];
                if(lo>hi||min>max)throw new ArgumentException($"Rango BST {i+1}: valores invertidos.");
                ranges.Add((lo,hi,min,max,options[k+"FullRandom"]==1));
            }
            ranges.Sort((a,b)=>a.MinLevel.CompareTo(b.MinLevel));
            if(ranges[0].MinLevel!=1||ranges[^1].MaxLevel!=100||
               Enumerable.Range(1,ranges.Count-1).Any(i=>ranges[i].MinLevel!=ranges[i-1].MaxLevel+1))
                throw new ArgumentException("Los rangos Progressive BST deben cubrir niveles 1–100 sin huecos ni solapamientos.");
        }
        int level=Config.Generation==7&&options["Progressive"]==1
            ?ProgressionLevel(id,records,values)
            :Config.Generation==7?Math.Max(1,values["Max"]):
                Math.Max(1,values.GetValueOrDefault("S0.Max",1));
        int[] pool=allowed;
        Func<int,bool>? formFits=null;
        if(Config.Generation==7&&options["Progressive"]==1)
        {
            var range=ranges.First(r=>level>=r.MinLevel&&level<=r.MaxLevel);
            if(!range.FullRandom)pool=allowed.Where(species=>
                Config.Personal[species].BST>=range.MinBST&&Config.Personal[species].BST<=range.MaxBST).ToArray();
            // P2.4: the species is chosen by its base BST; with «FormBST» the form drawn afterwards must fit the same range.
            if(!range.FullRandom&&options.GetValueOrDefault("FormBST")==1)formFits=bst=>bst>=range.MinBST&&bst<=range.MaxBST;
        }
        // Similar BST is slot-specific, never based on the first species of the area.
        if(pool.Length==0)throw new InvalidDataException("No hay especies válidas con los filtros BST seleccionados.");
        int slotMode=options["SlotMode"],area=options.GetValueOrDefault("WildArea");
        // One generator serves the whole operation: another one is another operation.
        if(!ReferenceEquals(random,_draw))
        {
            (_draw,_areaChoices,_areaUsed,_stages)=(random,[],[],null);(_missing,_themes)=([],[]);
            // Species at their level draw nothing: the line of the chosen one is walked back.
            if(options.GetValueOrDefault("NoEarly")==1)_stages=EvolutionStages3ds.Read(Config,0);
        }
        int Scaled(int level)=>options["ModifyLevel"]==0&&Config.Generation==7?level:Math.Clamp((int)Math.Round(level*options["LevelScale"]/100.0)+options["LevelFlat"],1,100);
        var usedByRow=new Dictionary<int,HashSet<int>>();
        foreach(string key in values.Keys.Where(k=>k.EndsWith("Species")).ToArray())
        {
            int group=-1;
            if(Config.Generation==7&&key.StartsWith("S")&&key.Contains('.'))
                int.TryParse(key[1..key.IndexOf('.')],out group);
            bool weather=Config.Generation==7&&group==8;
            bool isSos=Config.Generation==7&&group is >=1 and <=7;
            bool allow=Config.Generation!=7||(
                weather?ShouldRandomizeWildGroup(8,slotMode,options["SOS"]==1,options["Weather"]==1):
                isSos?ShouldRandomizeWildGroup(group,slotMode,options["SOS"]==1,options["Weather"]==1):
                slotMode is not 2);
            if(!allow||options["Species"]!=1||values[key]<=0)continue;
            string place=area==0?"":area==3?"all":(area==1?$"m{_locations[id].Map}":"p"+_locations[id].Place)+(options.GetValueOrDefault("SplitMethods")==1&&Config.Generation==6?"/"+Medium(key):"");
            int highest=Math.Max(1,Config.Generation==7?values["Max"]:values.GetValueOrDefault(key[..^7]+"Max"));
            // The first slot of the area decides for that species, also with the strength by level.
            if(area!=0&&_areaChoices.TryGetValue((place,values[key]),out var known))
            {
                int again=_stages?.NotBefore(known.Species,Scaled(highest))??known.Species;
                values[key]=again;values[key[..^7]+"Form"]=again==known.Species?known.Form:0;
                continue;
            }
            int[] slotPool=pool;
            if(Config.Generation==6&&options["Progressive"]==1)
            {
                string prefix=key[..^7];
                int slotLevel=Math.Max(1,Math.Max(values.GetValueOrDefault(prefix+"Min"),values.GetValueOrDefault(prefix+"Max")));
                var range=ranges.First(r=>slotLevel>=r.MinLevel&&slotLevel<=r.MaxLevel);
                if(!range.FullRandom)slotPool=allowed.Where(species=>Config.Personal[species].BST>=range.MinBST&&Config.Personal[species].BST<=range.MaxBST).ToArray();
                if(slotPool.Length==0)throw new InvalidDataException($"No hay especies BST válidas para el slot {key} a nivel {slotLevel}.");
            }
            if(options["SimilarBST"]==1&&values[key]<Config.Personal.Table.Length)
            {
                int bst=Config.Personal[values[key]].BST;
                slotPool=WildSelectionPolicy.SimilarBstPool(allowed,
                    species=>Config.Personal[species].BST,bst,options["BST"],
                    options["RelaxBST"]==1);
                if(slotPool.Length==0)
                    throw new InvalidDataException($"No hay reemplazos dentro de la tolerancia BST del slot {key}. " +
                        "Aumenta la tolerancia o habilita el fallback BST.");
            }
            // One type for each table, map or place; not when a species has the same replacement in the whole game.
            if(options.GetValueOrDefault("WildThemes")==1&&area!=3)
            {
                string zone=area==0?$"t{id}":place;
                if(!_themes.TryGetValue(zone,out int theme))
                {
                    int[] types=allowed.SelectMany(s=>Config.Personal[s].Types).Distinct().Order().ToArray();
                    _themes[zone]=theme=types[random.Next(types.Length)];
                }
                // Without that type at this strength the slot keeps the others.
                int[] themed=slotPool.Where(s=>Config.Personal[s].Types.Contains(theme)).ToArray();
                if(themed.Length>0)slotPool=themed;
            }
            if(options.GetValueOrDefault("CatchEmAll")==1)
            {
                if(_missing.Count==0)_missing=[..allowed];
                // While species are missing they come first; when none has this strength or type, the closest in strength.
                int[] left=slotPool.Where(_missing.Contains).ToArray();
                if(left.Length==0)
                {
                    double middle=slotPool.Average(s=>Config.Personal[s].BST),closest=_missing.Min(s=>Math.Abs(Config.Personal[s].BST-middle));
                    left=allowed.Where(s=>_missing.Contains(s)&&Math.Abs(Config.Personal[s].BST-middle)<=closest).ToArray();
                }
                slotPool=left;
            }
            if(options["UniquePerTable"]==1)
            {
                HashSet<int>? used;
                if(area!=0){if(!_areaUsed.TryGetValue(place,out used))_areaUsed[place]=used=[];}
                else if(!usedByRow.TryGetValue(group,out used))
                    usedByRow[group]=used=new HashSet<int>();
                slotPool=WildSelectionPolicy.PreferUnseen(slotPool,used);
            }
            int chosen=WildSpeciesSelection.ChooseReplacement(slotPool,values[key],random);
            if(options["UniquePerTable"]==1)(area!=0?_areaUsed[place]:usedByRow[group]).Add(chosen);
            _missing.Remove(chosen);
            int original=values[key],form=Config.Generation==7
                ?PickWildForm(chosen,random,options["MegaForms"]==1,
                    options["AlolanForms"]==1,formFits):0;
            if(area!=0)_areaChoices[(place,original)]=(chosen,form);
            // An earlier stage has its base form: the one drawn was for the chosen species.
            int final=_stages?.NotBefore(chosen,Scaled(highest))??chosen;
            values[key]=final;
            values[key[..^7]+"Form"]=final==chosen?form:0;
        }
        if(Config.Generation==7&&slotMode==3&&options["SOS"]==1)
            WildSosRules.CopyRegularIntoSos(values);
        if(Config.Generation==7&&options["SOS"]==1&&options["AllCanCallAllies"]==1)
            WildSosRules.FillMissingAllies(values,pool,random,
                species=>PickWildForm(species,random,options["MegaForms"]==1,
                    options["AlolanForms"]==1,formFits),options["UniquePerTable"]==1);
        int Scale(int x)=>x==0?0:Math.Clamp((int)Math.Round(x*options["LevelScale"]/100.0)+options["LevelFlat"],1,100);
        if(Config.Generation==7&&options["ModifyLevel"]==0)return values;
        if(Config.Generation==7)
        {
            int min=values["Min"],max=values["Max"];
            values["Min"]=Scale(min);values["Max"]=Scale(max);
            if(options["KeepRange"]==1&&min<max&&values["Max"]<=values["Min"]&&values["Min"]<100)
                values["Max"]=values["Min"]+1;
            if(values["Min"]>values["Max"])values["Max"]=values["Min"];
        }
        else
        {
            foreach(string key in values.Keys.Where(k=>k.EndsWith(".Min")).ToArray())
            {
                string maxKey=key[..^3]+"Max";if(!values.ContainsKey(maxKey))continue;
                int lo=values[key],hi=values[maxKey];
                values[key]=Scale(lo);values[maxKey]=Scale(hi);
                if(options["KeepRange"]==1&&lo<hi&&values[maxKey]<=values[key]&&values[key]<100)
                    values[maxKey]=values[key]+1;
                if(values[key]>values[maxKey])values[maxKey]=values[key];
            }
        }
        return values;
    }
}
