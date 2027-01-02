using System.IO;
using pk3DS.Core;
using pk3DS.Core.Randomizers;
using pk3DS.Core.Structures;
using System.Security.Cryptography;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

public sealed class GameEvolutionService : ArchiveProjectEditor,ITemplateProjectEditor,IEvolutionArgumentCatalog
{
    public GameEvolutionService(GameProjectSession project):base(project,"evolution")
    {
        var records=Records()["evolution"];var species=Config.GetText(TextName.SpeciesNames);
        Entries=Enumerable.Range(1,records.Length-1).Select(i=>new RecordEntry(i,
            Project.Entries.FirstOrDefault(p=>p.Index==i)?.Name??(i<species.Length?species[i]:$"Entrada {i}"))).ToArray();
    }
    public override string Title=>"Evoluciones";
    public string TemplateButton=>"Template de evoluciones";
    public string DefaultTemplatePath=>Path.Combine(AppContext.BaseDirectory,"custom_balance_templates",$"evolutions_gen{Config.Generation}.csv");
    public EditorProposal PreviewTemplate(string path,IReadOnlyList<int> scope)
    {
        path=Path.GetFullPath(path);byte[] source=File.ReadAllBytes(path);byte[] hash=System.Security.Cryptography.SHA256.HashData(source);
        int[] ids=scope.Distinct().Order().ToArray();
        if(ids.Length==0||ids.Any(id=>!Entries.Any(e=>e.Id==id)))throw new ArgumentException("El alcance no contiene evoluciones válidas.");
        var names=Config.GetText(TextName.SpeciesNames);var items=Config.GetText(TextName.ItemNames);
        var rows=EvolutionTemplates.Load(path,names,items,Config.Generation);
        var selected=rows.Where(r=>ids.Contains(r.Source)).ToArray();
        if(selected.Length==0)throw new InvalidDataException("No hay filas del template dentro del alcance elegido.");
        var records=Records();var changes=new List<BatchChange>();
        foreach(var group in selected.GroupBy(r=>r.Source))
        {
            int id=group.Key;var before=ReadRecord(id,records);var values=EditorValues.Flatten(before);
            EvolutionTemplates.Apply(values,group,Config.Generation);
            EditorValues.Validate(before,values);WriteRecord(id,values,records);
            changes.AddRange(EditorValues.Diff(id,Entries.First(e=>e.Id==id).Name,before,ReadRecord(id,records)));
        }
        GarcTransaction.ReadUnchanged(path,hash);
        var parameters=new Dictionary<string,string>{{"ActionId","evolutions.normalize"},{"Scope",ids.Length==Entries.Count?"All":string.Join(",",ids)}};
        // The rules travel with the history entry: recipes and profiles never need the original file.
        TemplateApplicationHistory.Record(parameters,TemplateApplicationHistory.Evolutions,path,source,rows);
        return new(ProposalOwner,"Template de evoluciones",0,Build(records),changes,parameters,[(path,hash)])
        {Capture=HistoryRegistryCapture.Template(Title,"Template de evoluciones",parameters)};
    }
    public override IReadOnlyList<EditorGroup> RandomOptions=>Options;
    /// <summary>The evolution options, shared with the Sword/Shield editor (SWSH-003) so both look and behave the same.</summary>
    internal static IReadOnlyList<EditorGroup> Options=>[new("Operación",[
        F("Operation","Tipo de cambio",0,0,3,[new(0,"Ajustes personalizados"),new(1,"Randomizar con filtros"),new(2,"Evolucionar en cada nivel"),new(3,"Eliminar intercambios")])]),
        new("Filtros",[
        F("OriginalBST","Especies con BST similar",0,0,1),F("Experience","Mismo crecimiento de experiencia",0,0,1),
        F("Type","Compartir tipo con especie previa",0,0,1),F("Legends","Permitir legendarios",1,0,1),F("Events","Permitir míticos",1,0,1)]),
        new("Ajustes personalizados",[
        F("Species","Randomizar destinos de evolución",1,0,1),
        F("BST","Tolerancia BST del destino (%) · 0 = libre",30,0,100),
        F("Trade","Cambiar evoluciones por intercambio a nivel",0,0,1),
        F("TradeLevel","Nivel para evoluciones por intercambio",37,1,100)]),
        new("Límites de los destinos al azar",[
        F("EvoThreeStages","Como mucho tres etapas",0,0,1),F("EvoNewTarget","Nunca la evolución original",0,0,1),
        F("EvoStronger","Siempre a una especie más fuerte",0,0,1),F("EvoOneOrigin","Cada especie viene de una sola",0,0,1)],false),
        new("Evoluciones más fáciles",[
        F("EvoFriendship","Nivel para las de amistad y afecto (0 = sin cambios)",0,0,100),
        F("EvoSpecial","Nivel para las de lugar, lluvia, compañero o belleza (0 = sin cambios)",0,0,100),
        F("EvoTime","Quitar la hora del día",0,0,1),F("EvoMaxLevel","Nivel máximo de evolución (0 = sin cambios)",0,0,100)],false)];
    internal static EvolutionLimits LimitsOf(IReadOnlyDictionary<string,int> o)=>new(o.GetValueOrDefault("EvoThreeStages")==1,o.GetValueOrDefault("EvoNewTarget")==1,o.GetValueOrDefault("EvoStronger")==1,o.GetValueOrDefault("EvoOneOrigin")==1);
    internal static EasierEvolutions EasierOf(IReadOnlyDictionary<string,int> o)=>new(o.GetValueOrDefault("EvoFriendship"),o.GetValueOrDefault("EvoSpecial"),o.GetValueOrDefault("EvoTime")==1,o.GetValueOrDefault("EvoMaxLevel"));
    internal static readonly string[] LimitKeys=["EvoThreeStages","EvoNewTarget","EvoStronger","EvoOneOrigin"],EasierKeys=["EvoFriendship","EvoSpecial","EvoTime","EvoMaxLevel"];
    // Gen6 keeps the level of these methods in the argument.
    private bool LevelInArgument(int method)=>Config.Generation==6&&method is 4 or >=9 and <=15 or 23 or 24 or 28 or >=30 and <=34;
    private void Easier(EvolutionMethod[] evolutions,EasierEvolutions rules)
    {
        if(!rules.Active)return;
        var slots=evolutions.Select(e=>LevelInArgument(e.Method)?new EvolutionSlot{Method=e.Method,Level=e.Argument,Species=e.Species}:new EvolutionSlot{Method=e.Method,Argument=e.Argument,Level=e.Level,Species=e.Species}).ToArray();
        // Gen6 has no Ice Stone: the Dawn Stone, as in DS.
        rules.Apply(slots,Config.Generation==6?109:849);
        for(int i=0;i<slots.Length;i++){evolutions[i].Method=slots[i].Method;evolutions[i].Argument=LevelInArgument(slots[i].Method)?slots[i].Level:slots[i].Argument;if(Config.Generation==7)evolutions[i].Level=slots[i].Level;}
    }
    private EvolutionLimits.Planner Plan(EvolutionLimits limits,EvolutionSet[] sets,IReadOnlyList<int> ids)
    {
        int Row(int i)=>Config.Personal.GetRowSpecies(i,Config.MaxSpeciesID);
        var original=sets.Select((s,i)=>(Species:Row(i),Targets:s.PossibleEvolutions.Where(e=>e.Method>0&&e.Species>0).Select(e=>e.Species))).GroupBy(p=>p.Species).ToDictionary(g=>g.Key,g=>g.SelectMany(p=>p.Targets).ToHashSet());
        var drawn=ids.Select(Row).ToHashSet();
        return new(limits,original,Enumerable.Range(1,Math.Min(Config.MaxSpeciesID,Config.Personal.Table.Length-1)),s=>Config.Personal[s].BST,drawn.Contains);
    }
    private EvolutionSet[] Sets(Dictionary<string,byte[][]> records)=>records["evolution"].Select(bytes=>Config.Generation==6?(EvolutionSet)new EvolutionSet6(bytes):new EvolutionSet7(bytes)).ToArray();
    /// <summary>«Randomizar con filtros» with limits: the filters of the original engine, one draw after another.</summary>
    private void Limited(EvolutionSet[] sets,int[] ids,IReadOnlyDictionary<string,int> options,EvolutionLimits limits,int seed)
    {
        var random=new Random(seed);var plan=Plan(limits,sets,ids);
        var filter=new SpeciesRandomizer(Config){G7=Config.Generation==7,G8=Config.Limits.Expanded,G9=Config.Limits.Expanded,L=options["Legends"]==1,E=options["Events"]==1};
        var pool=filter.GetAllowedSpeciesPool().Where(s=>s>0&&s<=Config.MaxSpeciesID).ToHashSet();
        foreach(int id in ids)
        {
            int from=Config.Personal.GetRowSpecies(id,Config.MaxSpeciesID);var source=Config.Personal[id<Config.Personal.Table.Length?id:from];
            foreach(var e in sets[id].PossibleEvolutions.Where(e=>e.Method>0))
            {
                var old=Config.Personal[e.Species];var close=new List<Func<int,bool>>();
                if(options["Type"]==1)close.Add(s=>Config.Personal[s].Types.Intersect(source.Types).Any());
                if(options["Experience"]==1)close.Add(s=>Config.Personal[s].EXPGrowth==old.EXPGrowth);
                if(options["OriginalBST"]==1)close.Add(s=>Config.Personal[s].BST*11>=old.BST*10&&Config.Personal[s].BST*10<=old.BST*11);
                e.Species=plan.Next(from,e.Species,pool.Contains,close,random.Next);e.Form=0;
            }
        }
    }
    private static EditorField F(string key,string label,int value,int min,int max,IReadOnlyList<MoveChoice>? choices=null)=>new(key,label,value,min,max,choices);
    public override EditorProposal Preview(IReadOnlyDictionary<string,int> options,IReadOnlyList<int> scope)=>Preview(options,scope,OperationSeeds.ForEditor());
    /// <summary>
    /// <paramref name="rng"/> is the <c>dr-seed-1</c> operation of a direct editor action: the engine is built and run inside its
    /// scope. Null keeps the legacy seed (replays): a new <see cref="int"/> on the shared global generator, as before.
    /// </summary>
    internal EditorProposal Preview(IReadOnlyDictionary<string,int> options,IReadOnlyList<int> scope,RngContext? rng)
    {
        EditorValues.Validate(RandomOptions,options);
        if(options["Operation"]==0)
        {
            _scope=scope.Distinct().ToArray();
            var tables=SessionInputs.Prepare(Config,rng,"personal");var custom=rng is null?base.Preview(options,scope):PreviewRecords(options,scope,rng);
            return new(custom.Owner,custom.Action,custom.Seed,custom.Files,custom.Changes,custom.Parameters,custom.Dependencies)
            {Capture=Capture("evolutions.customize",options,scope,["Operation","Species","BST","Trade","TradeLevel",..LimitKeys,..EasierKeys],tables,
                rng??RngContext.Legacy(custom.Seed,RngContext.LocalRandom),"seeded",HistoryCapture.SessionTables)};
        }
        int[] ids=scope.Distinct().Order().ToArray();
        if(ids.Length==0||ids.Any(id=>!Entries.Any(e=>e.Id==id)))throw new ArgumentException("El alcance no contiene evoluciones válidas.");
        var reads=SessionInputs.Prepare(Config,rng,"personal");
        var records=Records();var sets=Sets(records);
        // A dr-seed-1 operation builds and runs the engine inside its scope, never on the outer generator. The legacy path
        // holds the generator exclusively while it reseeds and draws, without changing its seed or its shared flow.
        using IDisposable generator=rng is null?RngScope.Exclusive():rng.Scope();
        var engine=new EvolutionRandomizer(Config,sets);
        engine.Randomizer.rBST=options["OriginalBST"]==1;engine.Randomizer.rEXP=options["Experience"]==1;
        engine.Randomizer.rType=options["Type"]==1;engine.Randomizer.L=options["Legends"]==1;engine.Randomizer.E=options["Events"]==1;
        // The original games draw from generations 1 to 6 (engine default); an enlarged one uses every species it has.
        if(Config.Limits.Expanded)engine.Randomizer.G7=engine.Randomizer.G8=engine.Randomizer.G9=true;
        int seed=rng?.Seed32??RandomNumberGenerator.GetInt32(int.MaxValue);if(rng is null)Util.ReseedRand(seed);engine.Randomizer.Initialize();
        switch(options["Operation"]){case 1:if(LimitsOf(options) is {Active:true} limits)Limited(sets,ids,options,limits,seed);else engine.Execute();break;case 2:engine.ExecuteEvolveEveryLevel();engine.Execute();break;case 3:engine.ExecuteTrade();break;}
        if(options["Operation"]!=2)foreach(int id in ids)Easier(sets[id].PossibleEvolutions,EasierOf(options));
        var changes=new List<BatchChange>();
        foreach(int id in ids){var before=ReadRecord(id,records);records["evolution"][id]=sets[id].Write();changes.AddRange(EditorValues.Diff(id,Entries.First(e=>e.Id==id).Name,before,ReadRecord(id,records)));}
        var parameters=options.ToDictionary(p=>p.Key,p=>p.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        parameters["Scope"]=string.Join(",",ids);parameters["Seed"]=seed.ToString();
        parameters["ActionId"]=options["Operation"] switch{1=>"evolutions.randomize",2=>"evolutions.every-level",_=>"evolutions.remove-trade"};
        string[] filters=["Operation","OriginalBST","Experience","Type","Legends","Events",..options["Operation"]==1?[..LimitKeys,..EasierKeys]:Array.Empty<string>()];
        var capture=options["Operation"]==3?Capture("evolutions.remove-trade",options,ids,["Operation",..EasierKeys],reads,null,"exact",null):
            Capture(options["Operation"]==1?"evolutions.randomize":"evolutions.every-level",options,ids,filters,reads,
                rng??RngContext.Legacy(seed,RngContext.GlobalUtilRand),"seeded",rng is null?HistoryCapture.SharedGenerator:HistoryCapture.SessionTables);
        return new(ProposalOwner,"Evoluciones · motor original",seed,Build(records),changes,parameters){Capture=capture};
    }
    private CapturedOperation Capture(string type,IReadOnlyDictionary<string,int> options,IReadOnlyList<int> scope,string[] used,
        SessionInputs reads,RngContext? rng,string potential,string? reason)
    {
        int[] ids=scope.Distinct().Order().ToArray();
        var config=new System.Text.Json.Nodes.JsonObject{["Options"]=HistoryCapture.Options(options,used),["Scope"]=HistoryCapture.Scope(ids,Entries.Count)};
        return reads.Credit(new(type,config){Rng=rng,Potential=potential,Reason=reason});
    }
    protected override IReadOnlyList<EditorGroup> ReadRecord(int id,Dictionary<string,byte[][]> records)
    {
        byte[] record=records["evolution"][id];int size=Config.Generation==7?8:6;
        if(record.Length!=size*8)throw new InvalidDataException("La tabla de evoluciones no tiene ocho entradas válidas.");
        var groups=new List<EditorGroup>();
        for(int i=0;i<8;i++)
        {
            int at=i*size;string k=$"E{i}.";
            var fields=new List<EditorField>{Field(k+"Method","Método",BitConverter.ToUInt16(record,at),0,65535,Methods),
                Field(k+"Argument","Parámetro del método · nivel / objeto / movimiento",BitConverter.ToUInt16(record,at+2),0,65535),
                Field(k+"Species","Especie resultante",BitConverter.ToUInt16(record,at+4),0,Config.MaxSpeciesID,SpeciesChoices)};
            if(Config.Generation==7){fields.Add(Field(k+"Form","Forma resultante · -1 = conservar",unchecked((sbyte)record[at+6]),-1,127));fields.Add(Field(k+"Level","Nivel requerido",record[at+7],0,100));}
            groups.Add(new($"Evolución {i+1}",fields,i==0||record[at]!=0));
        }
        return groups;
    }
    protected override void WriteRecord(int id,IReadOnlyDictionary<string,int> values,Dictionary<string,byte[][]> records)
    {
        byte[] record=records["evolution"][id];int size=Config.Generation==7?8:6;
        for(int i=0;i<8;i++)
        {
            int at=i*size;string k=$"E{i}.";
            foreach(var pair in new[]{("Method",0),("Argument",2),("Species",4)})BitConverter.GetBytes((ushort)values[k+pair.Item1]).CopyTo(record,at+pair.Item2);
            if(Config.Generation==7){record[at+6]=unchecked((byte)(sbyte)values[k+"Form"]);record[at+7]=(byte)values[k+"Level"];}
        }
    }
    private Random? _draw;
    private EvolutionLimits.Planner? _plan;
    /// <summary>The entries of «Ajustes personalizados», for the limits.</summary>
    private IReadOnlyList<int> _scope=[];
    protected override Dictionary<string,int> Randomize(int id,IReadOnlyDictionary<string,int> options,Dictionary<string,byte[][]> records,Random random)
    {
        var values=EditorValues.Flatten(ReadRecord(id,records));
        // One generator serves the whole operation: another one is another operation.
        if(options["Species"]==1&&LimitsOf(options) is {Active:true} limits&&(!ReferenceEquals(random,_draw)||_plan is null))(_draw,_plan)=(random,Plan(limits,Sets(records),_scope));
        for(int i=0;i<8;i++)
        {
            string k=$"E{i}.";if(values[k+"Method"]==0)continue;
            if(options["Species"]==1&&values[k+"Species"]>0){
                int from=Config.Personal.GetRowSpecies(id,Config.MaxSpeciesID),old=values[k+"Species"],tolerance=options["BST"];
                values[k+"Species"]=LimitsOf(options).Active?_plan!.Next(from,old,_=>true,tolerance==0?[]:[s=>Math.Abs(Config.Personal[s].BST-Config.Personal[old].BST)*100<=Config.Personal[old].BST*tolerance],random.Next):PickSpecies(old,random,tolerance,from);if(Config.Generation==7)values[k+"Form"]=0;}
            if(options["Trade"]==1&&values[k+"Method"] is 5 or 6 or 7)
            {values[k+"Method"]=4;values[k+"Argument"]=Config.Generation==6?options["TradeLevel"]:0;if(Config.Generation==7)values[k+"Level"]=options["TradeLevel"];}
        }
        if(EasierOf(options) is {Active:true} easier)
        {
            var slots=Enumerable.Range(0,8).Select(i=>new EvolutionMethod{Method=values[$"E{i}.Method"],Argument=values[$"E{i}.Argument"],Species=values[$"E{i}.Species"],Level=values.GetValueOrDefault($"E{i}.Level")}).ToArray();
            Easier(slots,easier);
            for(int i=0;i<8;i++){values[$"E{i}.Method"]=slots[i].Method;values[$"E{i}.Argument"]=slots[i].Argument;if(Config.Generation==7)values[$"E{i}.Level"]=slots[i].Level;}
        }
        return values;
    }
    private static readonly string[] MethodNames=["Ninguna","Amistad","Amistad de día","Amistad de noche","Subir de nivel","Intercambio","Intercambio con objeto","Intercambio Shelmet/Karrablast","Usar objeto","Ataque > Defensa","Ataque = Defensa","Ataque < Defensa","Azar < 5","Azar ≥ 5","Ninjask","Shedinja","Belleza","Objeto · macho","Objeto · hembra","Objeto equipado de día","Objeto equipado de noche","Conocer movimiento","Especie en el equipo","Nivel · macho","Nivel · hembra","Zona eléctrica","Bosque","Zona fría","Consola invertida","Afecto y tipo de movimiento","Tipo Siniestro en el equipo","Lluvia","Nivel de día","Nivel de noche","Hembra · forma 1","Sin uso","Versión del juego","De día · versión","De noche · versión","Monte","Atardecer","Ultraespacio · nivel","Ultraespacio · objeto"];
    // Same method → catalog mapping as the evolution templates (TemplateStudioView.SetArgumentChoices).
    public IReadOnlyList<MoveChoice>? ArgumentChoices(int method)=>method switch
    {
        6 or 8 or 17 or 18 or 19 or 20 or 42=>Choices(TextName.ItemNames),21=>Choices(TextName.MoveNames),22=>SpeciesChoices,29=>Choices(TextName.Types),_=>null
    };
    public string? ArgumentLabel(int method)=>method switch
    {
        6 or 8 or 17 or 18 or 19 or 20 or 42=>"Objeto",21=>"Movimiento que debe conocer",22=>"Especie en el equipo",29=>"Tipo de movimiento",
        4 or 23 or 24 or 9 or 10 or 11 or 12 or 13 or 14 or 15 or 26 or 27=>"Nivel",16=>"Belleza",1 or 2 or 3=>"Amistad",_=>null
    };
    private IReadOnlyList<MoveChoice> Methods=>MethodNames.Take(Config.Generation==6?34:Config.USUM?43:40).Select((n,i)=>new MoveChoice(i,n)).ToArray();
}
