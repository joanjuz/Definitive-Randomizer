using System.Globalization;
using pk3DS.Core;
using pk3DS.Core.Structures;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services.RomAnalysis;

internal enum RuleConfidence{High,Medium,Undetermined}

/// <summary>What a profile that keeps the structure of a ROM does with one table.</summary>
internal enum TraitChoice
{
    /// <summary>The values of the ROM, exactly: they are part of how it was designed.</summary>
    Keep,
    /// <summary>The values of the ROM, and over them a new draw of what its rule draws.</summary>
    Randomize,
    /// <summary>The table stays as in the clean game.</summary>
    Omit,
}
/// <summary>
/// The draw that explains the random part of a table. <see cref="Run"/> repeats it with the editor of the table over a project that already
/// has the values of the ROM: what it does not draw (levels, team sizes, AI…) stays.
/// </summary>
/// <param name="Fresh">Values drawn near the original ones: they are drawn from the clean game, not from an earlier draw. Null: none.</param>
internal sealed record DeducedRule(string Title,RuleConfidence Confidence,IReadOnlyList<string> Evidence,Action<GameProjectSession,RngContext> Run,Func<AnalysisTableResult,int,string,bool>? Fresh=null);
/// <summary>One changed table: what characterizes the ROM and is kept, and what can be drawn again.</summary>
internal sealed record TableTraits(string Table,string Title,IReadOnlyList<string> Kept,DeducedRule? Rule)
{
    /// <summary>Only what is clearly random is drawn again without asking; the rest is kept as the ROM has it.</summary>
    internal TraitChoice Default=>Rule?.Confidence==RuleConfidence.High?TraitChoice.Randomize:TraitChoice.Keep;
}

/// <summary>
/// Tells what characterizes a ROM from what was drawn at random in it, and with which options the editors would draw it again. It measures the
/// result, so it never knows the original seed or tool: every rule says what it saw and how sure it is.
/// </summary>
internal static class RuleInference
{
    private const double Nearly=.85,Most=.6;
    private static readonly HashSet<int> Legends=[..Legal.Legendary_6,..Legal.Legendary_USUM,..ExpandedSpecies.Legendary89],Mythicals=[..Legal.Mythical_6,..Legal.Mythical_USUM,..ExpandedSpecies.Mythical89];
    private static readonly int[] GenerationEnds=[151,251,386,493,649,721,807,905,1025];
    /// <summary>Items whose random replacement no editor makes: the ones worn by the story.</summary>
    private const int FirstMachine=328,LastMachine=427,RareCandy=50;

    internal static IReadOnlyList<TableTraits> Deduce(RomAnalysisReport report,GameProjectSession clean,GameProjectSession target)
    {
        var traits=new List<TableTraits>();
        foreach(var table in report.Tables.Where(t=>t.Records>0&&t.Problem is null))
        {
            var c=new Context(table,clean,target);
            var rule=table.Table.Key switch
            {
                "pokemon"=>Pokemon(c),"moves"=>Moves(c),"evolutions"=>Evolutions(c),"learnsets"=>Learnsets(c),"egg-moves"=>EggMoves(c),"machines"=>Machines(c),"machines7"=>Machines7(c),"tutors"=>Tutors(c),"tutors7"=>Tutors7(c),
                "encounters"=>Encounters(c),"statics"=>Statics(c),"statics7"=>Statics7(c),"trades"=>Trades(c),"trainers"=>Trainers(c),"field-items"=>FieldItems(c),"field-items7"=>FieldItems7(c),"pickup"=>Pickup(c),"shops"=>Shops(c),"shops7"=>Shops7(c),_=>null,
            };
            if(table.Table.Key=="type-chart")TypeChart(c);
            if(rule is null&&c.Kept.Count==0)c.Kept.Add(table.Changes.Records.Count+" registros cambian sin seguir un patrón aleatorio.");
            traits.Add(new(table.Table.Key,table.Table.Title,c.Kept,rule));
        }
        return traits;
    }

    // ---- measurements ------------------------------------------------------------------------------------------------------

    private sealed class Context(AnalysisTableResult table,GameProjectSession clean,GameProjectSession target)
    {
        internal AnalysisTableResult Table=>table;
        internal GameProjectSession Clean=>clean;
        internal GameProjectSession Target=>target;
        internal bool Gen7=>target.Generation==7;
        /// <summary>The generations whose species the game has.</summary>
        internal int Generations=>target.GameConfiguration.Limits.Expanded?9:Gen7?7:6;
        /// <summary>What characterizes the ROM in this table and is kept.</summary>
        internal List<string> Kept {get;}=[];
        internal static int N(string value)=>int.Parse(value,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture);
        /// <summary>Clean and ROM value of a field in the records both have.</summary>
        internal IEnumerable<(int Id,int Old,int New)> Pairs(string field)=>table.Clean.Records.Where(r=>r.Value.ContainsKey(field)&&Has(r.Key,field)).Select(r=>(r.Key,N(r.Value[field]),N(table.Target.Records[r.Key][field])));
        private bool Has(int id,string field)=>table.Target.Records.TryGetValue(id,out var r)&&r.ContainsKey(field);
        internal IEnumerable<(string Old,string New)> Texts(string field)=>table.Clean.Records.Where(r=>r.Value.ContainsKey(field)&&Has(r.Key,field)).Select(r=>(r.Value[field],table.Target.Records[r.Key][field]));
        /// <summary>Base stats of the game the result was drawn over: the ones of the ROM.</summary>
        internal int Bst(int species)=>species>0&&species<target.GameConfiguration.Personal.Table.Length?target.GameConfiguration.Personal[species].BST:0;
    }
    private static double Share<T>(IReadOnlyCollection<T> all,Func<T,bool> test)=>all.Count==0?0:(double)all.Count(test)/all.Count;
    private static string Percent(double share)=>(share*100).ToString("0",CultureInfo.InvariantCulture)+" %";
    private static RuleConfidence Level(double share)=>share>=Nearly?RuleConfidence.High:share>=Most?RuleConfidence.Medium:RuleConfidence.Undetermined;
    private static double Quantile(IEnumerable<double> values,double q){double[] v=values.Order().ToArray();return v.Length==0?0:v[Math.Min(v.Length-1,(int)(v.Length*q))];}
    private static int Generation(int species){int i=Array.FindIndex(GenerationEnds,end=>species<=end);return i<0?0:i+1;}

    /// <summary>A species drawn for another, with the level of the slot.</summary>
    private sealed record Swap(int Old,int New,int Level);
    private sealed record SpeciesFacts(double Changed,bool[] Generations,bool Legends,bool Events,double Spread,bool Progressive,int Samples,int LegendCount);
    /// <summary>What the replaced species say: how many change, which generations and legendaries appear, and how near their base stats are.</summary>
    private static SpeciesFacts Species(Context c,IReadOnlyCollection<Swap> swaps)
    {
        var changed=swaps.Where(s=>s.Old!=s.New&&s.New>0).ToArray();
        var generations=new bool[c.Generations+1];
        // A generation is out when none of its species appears although chance would have brought several.
        for(int g=1;g<=c.Generations;g++)
        {
            int size=GenerationEnds[g-1]-(g==1?0:GenerationEnds[g-2]);
            generations[g]=changed.Any(s=>Generation(s.New)==g)||changed.Length*(double)size/GenerationEnds[c.Generations-1]<5;
        }
        int legends=changed.Count(s=>Legends.Contains(s.New)),mythicals=changed.Count(s=>Mythicals.Contains(s.New));
        double spread=changed.Length<10?.1:Quantile(changed.Where(s=>c.Bst(s.Old)>0).Select(s=>Math.Abs(c.Bst(s.New)-c.Bst(s.Old))/(double)c.Bst(s.Old)),.95);
        var leveled=changed.Where(s=>s.Level>1).ToArray();
        return new(Share(swaps,s=>s.Old!=s.New),generations,legends>0,mythicals>0,spread,
            leveled.Length>=60&&Correlation(leveled.Select(s=>(double)s.Level).ToArray(),leveled.Select(s=>(double)c.Bst(s.New)).ToArray())>=.45,changed.Length,legends+mythicals);
    }
    private static double Correlation(double[] x,double[] y)
    {
        double mx=x.Average(),my=y.Average(),xy=0,xx=0,yy=0;
        for(int i=0;i<x.Length;i++){xy+=(x[i]-mx)*(y[i]-my);xx+=(x[i]-mx)*(x[i]-mx);yy+=(y[i]-my)*(y[i]-my);}
        return xx==0||yy==0?0:xy/Math.Sqrt(xx*yy);
    }
    private static List<string> Describe(SpeciesFacts f)
    {
        var text=new List<string>{Percent(f.Changed)+" de las especies cambian ("+f.Samples+")."};
        int[] missing=Enumerable.Range(1,f.Generations.Length-1).Where(g=>!f.Generations[g]).ToArray();
        text.Add(missing.Length==0?"Aparecen todas las generaciones.":"No aparece ninguna especie de la generación "+string.Join(", ",missing)+".");
        text.Add(f.LegendCount==0?"Sin legendarios ni míticos.":f.LegendCount+" legendarios o míticos.");
        return text;
    }
    /// <summary>The percentage that explains the levels (<c>round(level × p)</c>, at most 100), when nearly all of them follow it.</summary>
    private static (int Percent,double Fit)? Scale(IReadOnlyCollection<(int Old,int New)> levels)
    {
        var used=levels.Where(l=>l.Old>=5&&l.New is >0 and <100).ToArray();
        if(used.Length<10||Share(used,l=>l.Old!=l.New)<Most)return null;
        int percent=(int)Math.Round(100*Quantile(used.Select(l=>l.New/(double)l.Old),.5));
        // The median is quantized by the small levels: the best whole percentage around it.
        percent=Enumerable.Range(percent-8,17).Where(p=>p is >=10 and <=300).OrderByDescending(p=>used.Count(l=>Math.Abs(l.New-l.Old*p/100.0)<=1)).ThenBy(p=>p%5==0?0:1).ThenBy(p=>Math.Abs(p-percent)).First();
        double fit=Share(used,l=>Math.Abs(l.New-l.Old*percent/100.0)<=1);
        return fit>=Most?(percent,fit):null;
    }
    private static RuleConfidence Worst(params RuleConfidence[] all)=>all.Max();
    private static Dictionary<string,int> Options(IProjectEditor editor,IReadOnlyDictionary<string,int> values)
    {
        var options=EditorValues.Flatten(editor.RandomOptions);
        foreach(var (key,value) in values)if(options.ContainsKey(key))options[key]=value;
        return options;
    }
    private static int[] All(IProjectEditor editor)=>editor.Entries.Select(e=>e.Id).ToArray();
    private static void Generations(Dictionary<string,int> options,SpeciesFacts f,string prefix="G"){for(int g=1;g<f.Generations.Length;g++)options[prefix+g]=f.Generations[g]?1:0;}
    private static int Tolerance(double spread)=>Math.Clamp((int)Math.Ceiling(spread*20)*5,5,100);

    // ---- one deduction per editor ------------------------------------------------------------------------------------------

    private static DeducedRule? Trainers(Context c)
    {
        var trainers=c.Table.Clean.Records.Where(r=>c.Table.Target.Records.ContainsKey(r.Key)).Select(r=>(Old:r.Value,New:c.Table.Target.Records[r.Key])).ToArray();
        int V(SortedDictionary<string,string> r,string field)=>Context.N(r[field]);
        var team=trainers.SelectMany(t=>Enumerable.Range(0,V(t.New,"Count")).Select(i=>(t.Old,t.New,P:"P"+i+".",Both:i<V(t.Old,"Count")))).ToArray();
        var both=team.Where(m=>m.Both).ToArray();if(both.Length==0)return null;
        var teams=c.Table.Clean.Records;
        var options=new Dictionary<string,int>{["CHK_RandomGift"]=0,["CHK_MaxDiffAI"]=0,["CHK_RandomAbilities"]=0,["CHK_MaxDiffPKM"]=0,["CB_Moves"]=0,["CHK_ForceHighPower"]=0,["CHK_NoFixedDamage"]=0,["CHK_Damage"]=0,
            ["CHK_STAB"]=0,["CHK_RandomPKM"]=0,["CHK_StoryMEvos"]=0,["CHK_RandomItems"]=0,
            // The same switches of the Gen7 engine, which has them on by default.
            ["CHK_MaxAI"]=0,["CHK_RandomShiny"]=0,["CHK_ReplaceMega"]=0,["CHK_RandomMegaForm"]=0,["CHK_RandomClass"]=0,["CHK_6PKM"]=0};
        // Gen7 has no mark for a chosen moveset: an empty one is the one of its level.
        bool Moveset(SortedDictionary<string,string> r,string slot)=>c.Gen7?Enumerable.Range(0,4).Any(i=>V(r,slot+"Move"+i)>0):V(r,"HasMoves")==1;
        var evidence=new List<string>();
        var f=Species(c,both.Select(m=>new Swap(V(m.Old,m.P+"Species"),V(m.New,m.P+"Species"),V(m.New,m.P+"Level"))).ToArray());
        {
            options["CHK_RandomPKM"]=1;Generations(options,f,"CHK_G");options["CHK_L"]=f.Legends?1:0;options["CHK_E"]=f.Events?1:0;evidence.AddRange(Describe(f));
            if(f.Spread<=.2){options["CHK_BST"]=1;evidence.Add("Especies de poder parecido: el 95 % queda a menos del "+Percent(f.Spread)+".");}
            else if(f.Progressive){options["CHK_ProgressiveBST"]=1;evidence.Add("El poder de las especies crece con el nivel (BST progresivo con los rangos del editor; confianza media).");}
            var final=team.Where(m=>V(m.New,m.P+"Level")>=50).ToArray();
            if(final.Length>=30&&Share(final,m=>(c.Gen7?ExpandedSpecies.FinalEvolutions(c.Target.GameConfiguration):Legal.FinalEvolutions_6).Contains(V(m.New,m.P+"Species"))||Legends.Contains(V(m.New,m.P+"Species"))||Mythicals.Contains(V(m.New,m.P+"Species")))>=.98)
            {options["CHK_ForceFullyEvolved"]=1;options["NUD_ForceFullyEvolved"]=50;evidence.Add("Desde el nivel 50 todos están en su evolución final.");}
            var groups=trainers.Where(t=>V(t.New,"Count")>=3).ToArray();
            double themed=Share(groups,t=>Themed(c,Enumerable.Range(0,V(t.New,"Count")).Select(i=>V(t.New,"P"+i+".Species"))));
            if(themed>=.8){options["CHK_TypeTheme"]=1;evidence.Add(Percent(themed)+" de los equipos de tres o más comparten un tipo.");}
        }
        if(Scale(both.Select(m=>(V(m.Old,m.P+"Level"),V(m.New,m.P+"Level"))).ToArray()) is {} scale)
            c.Kept.Add("Niveles: alrededor del "+scale.Percent+" % de los originales, cada uno con el suyo.");
        else if(both.Any(m=>V(m.Old,m.P+"Level")!=V(m.New,m.P+"Level")))c.Kept.Add("Niveles de cada Pokémon.");
        double items=Share(team,m=>V(m.New,m.P+"Item")>0),had=Share(both,m=>V(m.Old,m.P+"Item")>0);
        int kinds=team.Select(m=>V(m.New,m.P+"Item")).Distinct().Count();
        if(items>=Nearly&&had<Most&&kinds>=30)
        {options["CHK_RandomItems"]=1;evidence.Add(Percent(items)+" llevan objeto, con "+kinds+" distintos.");}
        else if(both.Any(m=>V(m.Old,m.P+"Item")!=V(m.New,m.P+"Item")))c.Kept.Add("Objetos equipados.");
        double abilities=Share(both,m=>V(m.Old,m.P+"Ability")!=V(m.New,m.P+"Ability"));
        if(abilities>=Most&&team.Select(m=>V(m.New,m.P+"Ability")).Distinct().Count()>=3){options["CHK_RandomAbilities"]=1;evidence.Add("La habilidad varía entre las tres ranuras ("+Percent(abilities)+" cambian).");}
        bool Differ(params string[] fields)=>both.Any(m=>fields.Any(f=>V(m.Old,m.P+f)!=V(m.New,m.P+f)));
        if(c.Gen7)
        {
            if(Differ("IV0","IV1","IV2","IV3","IV4","IV5"))c.Kept.Add("IV de cada Pokémon.");
            if(Differ("EV0","EV1","EV2","EV3","EV4","EV5"))c.Kept.Add("Puntos de esfuerzo de cada Pokémon.");
        }
        else if(Differ("IVs"))c.Kept.Add("Dificultad de IV de cada Pokémon.");
        if(trainers.Any(t=>V(t.Old,"AI")!=V(t.New,"AI")))c.Kept.Add("IA de los entrenadores.");
        int prizes=c.Gen7?0:trainers.Count(t=>V(t.Old,"Prize")!=V(t.New,"Prize"));if(prizes>0)c.Kept.Add("Premios de los entrenadores ("+prizes+" cambian).");
        int sized=trainers.Count(t=>V(t.Old,"Count")!=V(t.New,"Count"));if(sized>0)c.Kept.Add("Tamaño de los equipos ("+sized+" cambian).");
        double classes=Share(trainers,t=>V(t.Old,"Class")!=V(t.New,"Class"));
        if(classes>=Most){options["CHK_RandomClass"]=1;evidence.Add(Percent(classes)+" cambian de clase.");}else if(classes>0)c.Kept.Add("Clases de entrenador.");
        // Moves
        var moved=team.Where(m=>Moveset(m.New,m.P)).ToArray();
        double original=Share(both,m=>Moveset(m.Old,m.P)),now=Share(team,m=>Moveset(m.New,m.P));
        double changedMoves=Share(both,m=>Moveset(m.New,m.P)&&Enumerable.Range(0,4).Any(i=>V(m.Old,m.P+"Move"+i)!=V(m.New,m.P+"Move"+i)));
        if(now>=Nearly&&changedMoves>=Most)
        {
            int[] Set((SortedDictionary<string,string> Old,SortedDictionary<string,string> New,string P,bool Both) m)=>Enumerable.Range(0,4).Select(i=>V(m.New,m.P+"Move"+i)).Where(x=>x>0).ToArray();
            var learnsets=new GameLevelUpService(c.Target).ReadAll();var moves=new GameMoveService(c.Target);
            var data=moves.Entries.ToDictionary(e=>e.Id,e=>moves.Read(e.Id));
            double level=Share(moved,m=>learnsets.TryGetValue(V(m.New,m.P+"Species"),out var rows)&&Set(m) is {Length:>0} set&&set.All(x=>rows.Any(r=>r.Move==x&&r.Level<=V(m.New,m.P+"Level"))));
            double metronome=Share(moved,m=>Set(m) is {Length:>0} set&&set.All(x=>x==118));
            options["CB_Moves"]=metronome>=Nearly?3:level>=Nearly?2:1;
            evidence.Add(options["CB_Moves"] switch{3=>"Todos usan Metrónomo.",2=>"Llevan los movimientos de su nivel ("+Percent(level)+").",_=>"Movimientos aleatorios: antes los tenía asignados el "+Percent(original)+" y ahora el "+Percent(now)+"."});
            if(options["CB_Moves"]==1)
            {
                int Attacks(int[] set)=>set.Count(x=>data.TryGetValue(x,out var d)&&d.Category!=0);
                bool Own(int x,int species)=>data.TryGetValue(x,out var d)&&d.Category!=0&&species<c.Target.GameConfiguration.Personal.Table.Length&&c.Target.GameConfiguration.Personal[species].Types.Contains(d.Type);
                for(int n=4;n>=2;n--)if(Share(moved,m=>Attacks(Set(m))>=n)>=.97){options["CHK_Damage"]=1;options["NUD_Damage"]=n;evidence.Add("Todos tienen al menos "+n+" ataques.");break;}
                for(int n=4;n>=1;n--)if(Share(moved,m=>Set(m).Count(x=>Own(x,V(m.New,m.P+"Species")))>=n)>=.95){options["CHK_STAB"]=1;options["NUD_STAB"]=n;evidence.Add("Todos tienen al menos "+n+" ataques de su tipo.");break;}
                if(moved.Length>=300&&!moved.Any(m=>Set(m).Any(x=>x is 49 or 82))){options["CHK_NoFixedDamage"]=1;evidence.Add("No aparecen movimientos de daño fijo.");}
            }
        }
        bool near=options.GetValueOrDefault("CHK_BST")==1;
        return new("Pokémon de los entrenadores",Level(f.Changed),evidence,(s,r)=>{var e=new GameTrainerService(s);e.Apply(e.Preview(Options(e,options),All(e),r));},
            near?(t,id,field)=>(field.EndsWith(".Species",StringComparison.Ordinal)||field.EndsWith(".Form",StringComparison.Ordinal))&&field[1]-'0'<V(teams[id],"Count"):null);
    }
    private static bool Themed(Context c,IEnumerable<int> species)
    {
        HashSet<int>? shared=null;
        foreach(int s in species)
        {
            if(s<1||s>=c.Target.GameConfiguration.Personal.Table.Length)return false;
            var types=c.Target.GameConfiguration.Personal[s].Types.Select(t=>(int)t);
            if(shared is null)shared=[..types];else shared.IntersectWith(types);
        }
        return shared?.Count>0;
    }

    private static DeducedRule? Encounters(Context c)
    {
        var slots=c.Table.Clean.Records.Where(r=>c.Table.Target.Records.ContainsKey(r.Key)).SelectMany(r=>r.Value.Keys.Where(k=>k.EndsWith(".Species",StringComparison.Ordinal)).Select(k=>k[..^7])
            .Select(p=>(Record:r.Key,Slot:p,Old:Context.N(r.Value[p+"Species"]),New:Context.N(c.Table.Target.Records[r.Key][p+"Species"]),OldMax:Context.N(r.Value[Levels(p)+"Max"]),NewMax:Context.N(c.Table.Target.Records[r.Key][Levels(p)+"Max"]),
                OldMin:Context.N(r.Value[Levels(p)+"Min"]),NewMin:Context.N(c.Table.Target.Records[r.Key][Levels(p)+"Min"])))).Where(s=>s.Old>0).ToArray();
        // In Gen7 the levels are the ones of the whole table, not of each slot.
        string Levels(string slot)=>c.Gen7?"":slot;
        if(slots.Length==0)return null;
        var f=Species(c,slots.Select(s=>new Swap(s.Old,s.New,s.NewMax)).ToArray());
        if(Scale(slots.Select(s=>(s.OldMax,s.NewMax)).ToArray()) is {} scale)c.Kept.Add("Niveles: alrededor del "+scale.Percent+" % de los originales, cada uno con el suyo.");
        else if(slots.Any(s=>s.OldMax!=s.NewMax||s.OldMin!=s.NewMin))c.Kept.Add(c.Gen7?"Niveles de cada tabla.":"Niveles de cada casilla.");
        var options=new Dictionary<string,int>{["Species"]=1,["Legends"]=f.Legends?1:0,["Events"]=f.Events?1:0,["ModifyLevel"]=0,["BST"]=0};
        Generations(options,f);var evidence=Describe(f);var confidence=Level(f.Changed);bool near=f.Spread<=.6;
        if(near){options["SimilarBST"]=1;options["BST"]=Tolerance(f.Spread);evidence.Add("Poder parecido al original: tolerancia del "+options["BST"]+" %.");}
        else if(f.Progressive){options["Progressive"]=1;evidence.Add("El poder crece con el nivel (BST progresivo con los rangos del editor; confianza media).");}
        if(c.Gen7)
        {
            // An SOS slot repeats the ordinary one of its position when the tool copied them.
            var calls=slots.Where(s=>s.Slot[1] is >='1' and <='7').ToArray();
            if(calls.Length>=60&&Share(calls,s=>c.Table.Target.Records[s.Record]["S0."+s.Slot[3..]+"Species"]==s.New.ToString(CultureInfo.InvariantCulture))>=.95)
            {options["SlotMode"]=3;evidence.Add("Los aliados SOS son las mismas especies que los encuentros normales.");}
            if(slots.Any(s=>s.New==0))c.Kept.Add("Casillas que la ROM deja vacías.");
            int rates=c.Table.Changes.Records.Values.Count(v=>v.Keys.Any(k=>k.StartsWith("Rate",StringComparison.Ordinal)));if(rates>0)c.Kept.Add("Probabilidades de aparición ("+rates+" tablas).");
        }
        var repeated=slots.Where(s=>s.New>0).GroupBy(s=>s.Old).Where(g=>g.Select(x=>x.Record).Distinct().Count()>=3).ToArray();
        if(repeated.Length>=10&&Share(repeated,g=>g.Select(x=>x.New).Distinct().Count()==1)>=Nearly)
        {evidence.Add("Cada especie se cambia siempre por la misma en todo el juego: al volver a sortear, cada casilla irá por su cuenta.");confidence=Worst(confidence,RuleConfidence.Medium);}
        var original=c.Table.Clean.Records;
        // The species of a slot: «Species» in Gen6 keys «n.Species» and in Gen7 «Sg.n.Species».
        bool Used(int id,string field)=>original[id][field[..field.LastIndexOf('.')]+".Species"]!="0";
        return new("Especies salvajes",confidence,evidence,(s,r)=>{var e=new GameEncounterService(s);e.Apply(e.PreviewSeeded(Options(e,options),All(e),r));},
            near?(t,id,field)=>(field.EndsWith(".Species",StringComparison.Ordinal)||field.EndsWith(".Form",StringComparison.Ordinal))&&Used(id,field):null);
    }

    private static DeducedRule? Statics(Context c)
    {
        var pairs=c.Pairs("Species").Where(p=>p.Old>0).ToArray();var level=c.Pairs("Level").ToDictionary(p=>p.Id);
        var f=Species(c,pairs.Select(p=>new Swap(p.Old,p.New,level[p.Id].New)).ToArray());
        if(level.Values.Any(l=>l.Old!=l.New))c.Kept.Add("Nivel de cada encuentro y regalo.");
        if(c.Pairs("ShinyLock").Any(p=>p.Old!=p.New))c.Kept.Add("Bloqueos de variocolor.");
        var options=new Dictionary<string,int>{["Species"]=1,["Legends"]=f.Legends?1:0,["Events"]=f.Events?1:0,["Forms"]=1,["ScaleLevels"]=0,["BST"]=0};
        Generations(options,f);var evidence=Describe(f);bool near=f.Spread<=.45;
        if(near){options["BST"]=Tolerance(f.Spread);evidence.Add("Poder parecido al original: tolerancia del "+options["BST"]+" %.");}
        var legends=pairs.Where(p=>Legends.Contains(p.Old)||Mythicals.Contains(p.Old)).ToArray();
        if(legends.Length>=4&&legends.All(p=>Legends.Contains(p.New)||Mythicals.Contains(p.New))){options["LegendToLegend"]=1;evidence.Add("Los legendarios se cambian por otros legendarios.");}
        var item=c.Pairs("Item").ToArray();
        if(Share(item,p=>p.Old!=p.New)>=Most&&item.Select(p=>p.New).Distinct().Count()>=item.Length/2){options["Items"]=1;evidence.Add("Llevan objetos al azar.");}
        if(Share(c.Pairs("Ability").ToArray(),p=>p.Old!=p.New)>=Most){options["Abilities"]=1;evidence.Add("Habilidad al azar.");}
        return new("Especies de estáticos, regalos e iniciales",Level(f.Changed),evidence,(s,r)=>{var e=new GameStaticEncounter6Service(s);e.Apply(e.Preview(Options(e,options),All(e),r));},
            near?(t,id,field)=>field is "Species" or "Form" or "Gender":null);
    }

    private static DeducedRule? Trades(Context c)
    {
        var clean=c.Table.Clean.Records[1];var found=c.Table.Target.Records[1];
        bool open=clean.Keys.Where(k=>k.StartsWith("Request",StringComparison.Ordinal)).All(k=>found[k]=="0");double offers=Share(clean.Keys.Where(k=>k.StartsWith("Offer",StringComparison.Ordinal)).ToArray(),k=>found[k]!=clean[k]);
        if(open)c.Kept.Add("Los intercambios aceptan cualquier Pokémon."+(found.Any(k=>k.Key.StartsWith("Selector",StringComparison.Ordinal)&&k.Value=="0")?" La ROM no cambia la lista del PC, que puede seguir ofreciendo solo la especie original.":""));
        if(!open)return null;
        return new("Ofertas de los intercambios",Level(offers),[Percent(offers)+" de las ofertas cambian."],
            (s,r)=>{var e=new GameTrade6Service(s);e.Apply(e.Preview(Options(e,new Dictionary<string,int>{["Offers"]=1}),All(e),r));});
    }

    private static DeducedRule? Evolutions(Context c)
    {
        var rows=Enumerable.Range(0,8).SelectMany(i=>c.Pairs("E"+i+".Method").Join(c.Pairs("E"+i+".Species"),m=>m.Id,s=>s.Id,(m,s)=>(OldMethod:m.Old,NewMethod:m.New,Old:s.Old,New:s.New))).Where(r=>r.OldMethod>0).ToArray();
        // The three trade methods of Gen6: plain, with an item and for another species.
        var trades=rows.Where(r=>r.OldMethod is 5 or 6 or 7).ToArray();
        if(trades.Length>0&&trades.All(r=>r.NewMethod is not (5 or 6 or 7)))c.Kept.Add("Ninguna evolución necesita intercambio.");
        int methods=rows.Count(r=>r.OldMethod!=r.NewMethod),levels=Enumerable.Range(0,8).Sum(i=>c.Table.Changes.Records.Values.Count(v=>v.ContainsKey("E"+i+".Argument")));
        if(methods>0)c.Kept.Add("Métodos de evolución ("+methods+" cambian).");
        if(levels>0)c.Kept.Add("Niveles, objetos y condiciones de evolución ("+levels+" cambian).");
        double species=Share(rows,r=>r.Old!=r.New);if(species<Most)return null;
        var f=Species(c,rows.Select(r=>new Swap(r.Old,r.New,0)).ToArray());bool near=f.Spread<=.2;
        var options=new Dictionary<string,int>{["Operation"]=1,["OriginalBST"]=near?1:0,["Legends"]=f.Legends?1:0,["Events"]=f.Events?1:0};
        return new("Especie a la que evoluciona cada Pokémon",Level(species),[Percent(species)+" de las evoluciones llevan a otra especie.",..near?new[]{"Especies de poder parecido."}:[]],
            (s,r)=>{var e=new GameEvolutionService(s);e.Apply(e.Preview(Options(e,options),All(e),r));},near?(t,id,field)=>field.EndsWith(".Species",StringComparison.Ordinal)&&t.Clean.Records[id][field]!="0":null);
    }

    private static DeducedRule? Learnsets(Context c)
    {
        var rows=c.Texts("Rows").Select(t=>(Old:Rows(t.Old),New:Rows(t.New))).Where(t=>t.Old.Length>0).ToArray();
        double changed=Share(rows,r=>r.Old.Length!=r.New.Length||r.Old.Zip(r.New).Count(p=>p.First.Move!=p.Second.Move)>r.Old.Length/2);
        var moves=new GameMoveService(c.Target);var data=moves.Entries.ToDictionary(e=>e.Id,e=>moves.Read(e.Id));
        var evidence=new List<string>{Percent(changed)+" de los aprendizajes cambian casi todos sus movimientos."};
        if(Share(rows,r=>r.New.All(m=>m.Move==118))>=Nearly){c.Kept.Add("Todos aprenden solo Metrónomo.");return null;}
        if(rows.Any(r=>!r.Old.Select(m=>m.Level).SequenceEqual(r.New.Select(m=>m.Level))))c.Kept.Add("Niveles de aprendizaje y cantidad de movimientos.");
        var pairs=c.Table.Target.Records.Where(r=>c.Table.Clean.Records.ContainsKey(r.Key)).SelectMany(r=>Rows(r.Value["Rows"]).Select(m=>(Species:r.Key,m.Move,m.Level))).Where(m=>data.ContainsKey(m.Move)).ToArray();
        bool Own((int Species,int Move,int Level) m)=>data[m.Move].Category!=0&&c.Target.GameConfiguration.Personal[m.Species].Types.Contains(data[m.Move].Type);
        double stab=Share(pairs,Own);
        var strong=pairs.Where(m=>data[m.Move].Power>1&&m.Level>1).ToArray();
        double power=strong.Length<100?0:Correlation(strong.Select(m=>(double)m.Level).ToArray(),strong.Select(m=>(double)data[m.Move].Power).ToArray());
        // Chance alone gives about one attack of the own type in ten.
        bool bias=stab>=.2;int percent=Math.Clamp((int)Math.Round(stab*20)*5,5,100);
        if(bias)evidence.Add(Percent(stab)+" son ataques del propio tipo.");else evidence.Add("Sin preferencia por los ataques del propio tipo ("+Percent(stab)+").");
        if(power>=.3)evidence.Add("La potencia crece con el nivel (confianza media).");
        bool fixedDamage=!pairs.Any(m=>m.Move is 49 or 82);if(fixedDamage)evidence.Add("No aparecen movimientos de daño fijo.");
        bool hms=pairs.Any(m=>m.Move is 15 or 19 or 57 or 70 or 127);
        // The rows of the ROM are already there: their number and levels stay, only the moves are drawn.
        var settings=new LevelUpRandomSettings(hms,bias,percent,false,1,false,false,1,fixedDamage,power>=.3);
        return new("Movimientos que aprende cada Pokémon",Level(changed),evidence,(s,r)=>{var e=new GameLevelUpService(s);e.ApplyRandomization(e.PrepareSeededRandomization(settings,r));});
    }
    private static (int Level,int Move)[] Rows(string text)=>text.Length==0?[]:text.Split(',').Select(r=>r.Split(':')).Select(r=>(Context.N(r[0]),Context.N(r[1]))).ToArray();

    private static DeducedRule? EggMoves(Context c)
    {
        var records=c.Table.Clean.Records.Select(r=>(Old:Moves(r.Value),New:c.Table.Target.Records.TryGetValue(r.Key,out var t)?Moves(t):[])).Where(r=>r.Old.Length>0).ToArray();
        static int[] Moves(SortedDictionary<string,string> r)=>r.Where(p=>p.Key.StartsWith("Move",StringComparison.Ordinal)).Select(p=>Context.N(p.Value)).Where(m=>m>0).ToArray();
        double changed=Share(records,r=>r.New.Count(m=>!r.Old.Contains(m))>r.Old.Length/2);
        if(records.Any(r=>r.Old.Length!=r.New.Length))c.Kept.Add("Cantidad de movimientos huevo.");
        return new("Movimientos huevo",Level(changed),[Percent(changed)+" de las especies cambian casi todos."],
            (s,r)=>{var e=new GameEggMoveService(s);e.Apply(e.Preview(Options(e,new Dictionary<string,int>{["Expand"]=0,["STAB"]=0}),All(e),r));});
    }

    private static DeducedRule? Machines(Context c)
    {
        var clean=c.Table.Clean.Records[1];var found=c.Table.Target.Records[1];
        string[] tm=clean.Keys.Where(k=>k.StartsWith("TM",StringComparison.Ordinal)).ToArray(),hm=clean.Keys.Where(k=>k.StartsWith("HM",StringComparison.Ordinal)).ToArray();
        double tms=Share(tm,k=>clean[k]!=found[k]),hms=Share(hm,k=>clean[k]!=found[k]);
        return new("Movimientos de las MT",Level(tms),[Percent(tms)+" de las MT enseñan otro movimiento.",..hms>=Most?new[]{"También las MO."}:[]],
            (s,r)=>{var e=new GameMachine6Service(s);e.Apply(e.Preview(Options(e,new Dictionary<string,int>{["Tms"]=1,["Hms"]=hms>=Most?1:0,["Field"]=0}),All(e),r));});
    }

    /// <summary>The ORAS tutors: the moves can be drawn again; the prices are a decision of the ROM.</summary>
    private static DeducedRule? Tutors(Context c)
    {
        int prices=c.Pairs("Price").Count(p=>p.Old!=p.New);if(prices>0)c.Kept.Add(c.Pairs("Price").All(p=>p.New==0)?"Todos los tutores son gratis.":"Precios de los tutores ("+prices+" cambian).");
        double moves=Share(c.Pairs("Move").ToArray(),p=>p.Old!=p.New);if(moves==0)return null;
        bool hms=c.Pairs("Move").Any(p=>p.New is 15 or 19 or 57 or 70 or 127 or 249 or 291);
        return new("Movimientos de los tutores",Level(moves),[Percent(moves)+" de los tutores enseñan otro movimiento."],
            (s,r)=>{var e=new GameTutor6Service(s);e.Apply(e.Preview(Options(e,new Dictionary<string,int>{["Moves"]=1,["Hms"]=hms?1:0,["Prices"]=0}),All(e),r));});
    }

    private static DeducedRule? Pokemon(Context c)
    {
        int[] ids=c.Clean.Entries.Select(e=>e.Index).ToArray();
        double Changed(string field)=>Share(c.Texts(field).ToArray(),p=>p.Old!=p.New);
        var draw=new BatchSettings();var drawn=new List<string>();bool near=false;var levels=new List<RuleConfidence>();
        string[] stats=["HP","Attack","Defense","Speed","SpecialAttack","SpecialDefense"];
        double[] stat=stats.Select(Changed).ToArray();
        if(stat.Average()>=.5)
        {
            var records=c.Table.Clean.Records.Where(r=>c.Table.Target.Records.ContainsKey(r.Key)).Select(r=>(Old:stats.Select(s=>Context.N(r.Value[s])).ToArray(),New:stats.Select(s=>Context.N(c.Table.Target.Records[r.Key][s])).ToArray())).ToArray();
            bool shuffle=Share(records,r=>r.Old.Order().SequenceEqual(r.New.Order()))>=Nearly;
            double deviation=Quantile(records.SelectMany(r=>r.Old.Zip(r.New)).Where(p=>p.First>=20).Select(p=>Math.Abs(p.Second-p.First)/(double)p.First),.98);
            draw=draw with{Stats=true,Shuffle=shuffle,StatSlots=stat.Select(s=>s>=.3).ToArray(),Deviation=shuffle?0:Math.Clamp((decimal)Math.Ceiling(deviation*20)*5,1,100)};
            near=!shuffle;drawn.Add(shuffle?"Las estadísticas base se barajan dentro de cada Pokémon.":"Las estadísticas base varían hasta un "+draw.Deviation+" %.");levels.Add(Level(stat.Max()));
        }
        double types=Share(c.Table.Clean.Records.Where(r=>c.Table.Target.Records.ContainsKey(r.Key)).ToArray(),r=>r.Value["FirstType"]!=c.Table.Target.Records[r.Key]["FirstType"]||r.Value["SecondType"]!=c.Table.Target.Records[r.Key]["SecondType"]);
        if(types>=Most)
        {
            double single=Share(c.Table.Target.Records.Values,r=>r["FirstType"]==r["SecondType"]);
            draw=draw with{Types=true,SingleTypeChance=(decimal)Math.Round(single*100)};drawn.Add("Tipos aleatorios ("+Percent(types)+" cambian; "+Percent(single)+" con un solo tipo).");levels.Add(Level(types));
        }
        double abilities=(Changed("Ability1")+Changed("Ability2")+Changed("AbilityHidden"))/3;
        if(abilities>=Most)
        {
            bool wonder=c.Table.Target.Records.Any(r=>r.Key!=292&&(r.Value["Ability1"]=="25"||r.Value["Ability2"]=="25"||r.Value["AbilityHidden"]=="25"));
            bool traps=!c.Table.Target.Records.Values.Any(r=>new[]{r["Ability1"],r["Ability2"],r["AbilityHidden"]}.Any(a=>a is "23" or "42" or "71"));
            draw=draw with{Abilities=true,WonderGuard=wonder,BanTraps=traps};
            drawn.Add("Habilidades aleatorias ("+Percent(abilities)+" cambian)"+(wonder?", con Superguarda":"")+(traps?", sin habilidades que atrapan":"")+".");levels.Add(Level(abilities));
        }
        double items=(Changed("Item1")+Changed("Item2")+Changed("Item3"))/3;
        if(items>=Most&&c.Table.Target.Records.Values.Select(r=>r["Item1"]).Distinct().Count()>=50){draw=draw with{Items=true};drawn.Add("Objetos salvajes aleatorios ("+Percent(items)+" cambian).");levels.Add(Level(items));}
        double eggs=Share(c.Texts("EggGroup1").ToArray(),p=>p.Old!=p.New);if(eggs>=Most){draw=draw with{Eggs=true};drawn.Add("Grupos huevo aleatorios.");levels.Add(Level(eggs));}
        var catches=c.Pairs("CatchRate").ToArray();var common=catches.GroupBy(p=>p.New).OrderByDescending(g=>g.Count()).First();
        if(Share(catches,p=>p.Old!=p.New)>=.5)
        {
            if(common.Count()>=catches.Length*Nearly)c.Kept.Add("Ratio de captura "+common.Key+" para todos.");
            else if(catches.Select(p=>p.New).Distinct().Count()>=100){draw=draw with{Catch=true};drawn.Add("Ratio de captura aleatorio.");}
        }
        var flags=c.Texts("TmFlags").ToArray();
        double bits=Share(flags.SelectMany(f=>f.Old.Take(100).Zip(f.New.Take(100))).ToArray(),b=>b.First!=b.Second),on=Share(flags.SelectMany(f=>f.New.Take(100)).ToArray(),b=>b=='1');
        double hmBits=Share(flags.SelectMany(f=>f.Old.Skip(100).Take(5).Zip(f.New.Skip(100).Take(5))).ToArray(),b=>b.First!=b.Second),hmOn=Share(flags.SelectMany(f=>f.New.Skip(100).Take(5)).ToArray(),b=>b=='1');
        if(on>=.99&&bits>.1)c.Kept.Add("Todos aprenden todas las MT.");
        else if(bits>=.25){draw=draw with{Tms=true};drawn.Add("Compatibilidad con MT aleatoria.");}
        if(hmOn>=.99&&hmBits>.1)c.Kept.Add("Todos aprenden todas las MO.");
        else if(hmBits>=.25){draw=draw with{Hms=true};drawn.Add("Compatibilidad con MO aleatoria.");}
        foreach(var (field,name,type) in new[]{("TutorFlags","los tutores de tipo",true),("SpecialTutorFlags","los tutores especiales",false)})
        {
            var pairs=c.Texts(field).ToArray();double moved=Share(pairs.SelectMany(f=>f.Old.Zip(f.New)).ToArray(),b=>b.First!=b.Second),learnt=Share(pairs.SelectMany(f=>f.New).ToArray(),b=>b=='1');
            if(moved<=.1)continue;
            if(learnt>=.99)c.Kept.Add("Todos pueden usar "+name+".");
            else if(moved>=.25){draw=type?draw with{TypeTutors=true}:draw with{SpecialTutors=true};drawn.Add("Compatibilidad aleatoria con "+name+".");}
        }
        foreach(var (name,fields) in new[]{("Eclosión de los huevos",new[]{"HatchCycles"}),("Puntos de esfuerzo que da cada Pokémon",new[]{"EvHp","EvAttack","EvDefense","EvSpeed","EvSpecialAttack","EvSpecialDefense"}),
            ("Experiencia y crecimiento",new[]{"BaseExperience","ExperienceGrowth"}),("Estadísticas base",draw.Stats?[]:stats),("Tipos",draw.Types?[]:new[]{"FirstType","SecondType"}),("Habilidades",draw.Abilities?[]:new[]{"Ability1","Ability2","AbilityHidden"}),
            ("Objetos salvajes",draw.Items?[]:new[]{"Item1","Item2","Item3"})})
        {
            int count=c.Table.Changes.Records.Values.Count(v=>fields.Any(v.ContainsKey));if(count>0)c.Kept.Add(name+" ("+count+" Pokémon).");
        }
        if(drawn.Count==0)return null;
        return new("Datos de cada Pokémon",levels.Count==0?RuleConfidence.Medium:Worst([..levels]),drawn,(s,r)=>s.ApplyPersonalPreview(s.PreviewPersonal(BatchAction.PersonalRandomize,draw,ids,r)),
            near?(t,id,field)=>stats.Contains(field):null);
    }

    private static DeducedRule? Moves(Context c)
    {
        double types=Share(c.Texts("Type").ToArray(),p=>p.Old!=p.New),categories=Share(c.Texts("Category").Where(p=>p.Old!="0").ToArray(),p=>p.Old!=p.New);
        bool type=types>=Most,category=categories>=.35;if(!type&&!category)return null;
        var settings=new BatchSettings{MoveTypes=type,MoveCategories=category};
        return new("Tipo o categoría de los movimientos",type?Level(types):RuleConfidence.High,[..type?new[]{Percent(types)+" cambian de tipo."}:[],..category?new[]{Percent(categories)+" cambian entre físico y especial."}:[]],
            (s,r)=>{var e=new GameMoveService(s);e.ApplyMovePreview(e.PreviewMoves(BatchAction.MoveRandomize,settings,e.Entries.Select(x=>x.Id).ToArray(),r));});
    }

    private static DeducedRule? FieldItems(Context c)
    {
        var all=c.Pairs("Item").ToArray();double changed=Share(all,p=>p.Old!=p.New);
        // The editor can keep machines and key items: what is left decides.
        var free=all.Where(p=>p.Old is <FirstMachine or >LastMachine).ToArray();double loose=Share(free,p=>p.Old!=p.New);
        var machines=all.Where(p=>p.Old is >=FirstMachine and <=LastMachine).ToArray();bool keep=machines.Length>0&&Share(machines,p=>p.Old==p.New)>=.95;
        bool shuffled=all.Select(p=>p.Old).Order().SequenceEqual(all.Select(p=>p.New).Order());
        return new("Objetos del suelo",Level(loose),[Percent(changed)+" cambian.",shuffled?"Son los mismos objetos en otro sitio.":"Salen de todo el catálogo de objetos.",..keep?new[]{"Las MT se quedan en su sitio."}:[]],
            (s,r)=>{var e=new GameFieldItems6Service(s);e.Apply(e.Preview(Options(e,new Dictionary<string,int>{["RandomPool"]=shuffled?0:1,["ExcludeMachines"]=keep?1:0,["ExcludeKey"]=1,["Safe"]=1}),All(e),r));});
    }

    private static DeducedRule? Pickup(Context c)
    {
        double changed=Share(c.Pairs("Item").ToArray(),p=>p.Old!=p.New);
        if(c.Gen7&&c.Table.Changes.Records.Values.Any(v=>v.Keys.Any(k=>k!="Item")))c.Kept.Add("Probabilidades de Recogida.");
        return new("Objetos de Recogida",Level(changed),[Percent(changed)+" de los objetos cambian."],(s,r)=>{var e=new GamePickupService(s);e.Apply(e.Preview(e.Randomize(e.Read(),r)));});
    }

    private static DeducedRule? Shops(Context c)
    {
        int regularShops=c.Target.GameConfiguration.ORAS?10:9;
        var rows=c.Table.Clean.Records.Keys.Where(c.Table.Target.Records.ContainsKey).Select(id=>(Id:id,Old:Items(c.Table.Clean,id),New:Items(c.Table.Target,id))).ToArray();
        static int[] Items(AnalysisValues v,int id)=>v.Records[id]["Items"].Split(',').Select(Context.N).ToArray();
        (int Id,int Item,int Was)[] Slots(bool special)=>rows.Where(r=>r.Id>regularShops==special).SelectMany(r=>r.New.Select((item,i)=>(r.Id,item,i<r.Old.Length?r.Old[i]:0))).ToArray();
        double special=Share(Slots(true),s=>!rows.First(r=>r.Id==s.Id).Old.Contains(s.Item)),regular=Share(Slots(false),s=>!rows.First(r=>r.Id==s.Id).Old.Contains(s.Item));
        var changed=rows.Where(r=>!r.Old.SequenceEqual(r.New)).ToArray();int kinds=changed.Where(r=>r.Id>regularShops).SelectMany(r=>r.New).Distinct().Count(),places=changed.Where(r=>r.Id>regularShops).Sum(r=>r.New.Length);
        // A random stock hardly repeats items; the same few in many shops is a choice.
        bool drawn=special>=Most&&kinds>=places*.6;
        if(rows.Any(r=>r.Old.Length!=r.New.Length))c.Kept.Add("Cantidad de objetos de cada tienda.");
        if(rows.Where(r=>r.Id<=regularShops).All(r=>r.New.Contains(RareCandy))&&!rows.Any(r=>r.Id<=regularShops&&r.Old.Contains(RareCandy)))c.Kept.Add("Las tiendas normales venden Caramelo Raro.");
        if(!drawn)c.Kept.Add("Surtido elegido en "+changed.Length+" tiendas.");else if(regular<Most&&changed.Any(r=>r.Id<=regularShops))c.Kept.Add("Surtido de las tiendas normales.");
        return new("Surtido de las tiendas especiales",drawn?Level(special):RuleConfidence.Undetermined,[Percent(special)+" de los objetos de las tiendas especiales son nuevos.",..drawn&&regular>=Most?new[]{"También cambian las tiendas normales."}:[]],
            (s,r)=>{var e=new GameMart6Service(s);e.Apply(e.Preview(Options(e,new Dictionary<string,int>{["Operation"]=0,["SpecialOnly"]=drawn&&regular>=Most?0:1,["KeepX"]=1}),All(e),r));});
    }

    // ---- Gen7 editors --------------------------------------------------------------------------------------------------------

    /// <summary>Gifts, static encounters and trades share a table; each part is drawn only when the ROM drew it.</summary>
    private static DeducedRule? Statics7(Context c)
    {
        static string Part(SortedDictionary<string,string> r)=>r.ContainsKey("Request")?"Trades":r.ContainsKey("Egg")?"Gifts":"Static";
        var all=c.Table.Clean.Records.Where(r=>c.Table.Target.Records.ContainsKey(r.Key)&&r.Value["Species"]!="0")
            .Select(r=>(Part:Part(r.Value),Old:r.Value,New:c.Table.Target.Records[r.Key],Was:Context.N(r.Value["Species"]),Now:Context.N(c.Table.Target.Records[r.Key]["Species"]))).ToArray();
        var options=new Dictionary<string,int>{["Species"]=1,["ScaleLevels"]=0,["Gifts"]=0,["Static"]=0,["Trades"]=0};
        var drawn=all.GroupBy(x=>x.Part).Where(g=>Share(g.ToArray(),x=>x.Was!=x.Now)>=Most).Select(g=>g.Key).ToHashSet();foreach(string part in drawn)options[part]=1;
        if(all.Any(x=>x.Old["Level"]!=x.New["Level"]))c.Kept.Add("Nivel de cada encuentro y regalo.");
        if(all.Any(x=>x.Part!="Trades"&&x.Old["ShinyLock"]!=x.New["ShinyLock"]))c.Kept.Add("Bloqueos de variocolor.");
        if(all.Any(x=>x.Part=="Static"&&x.Old["Aura"]!=x.New["Aura"]))c.Kept.Add("Auras de los tótems.");
        var trades=all.Where(x=>x.Part=="Trades").ToArray();
        if(trades.Length>0&&trades.All(x=>x.New["Request"]=="0"))c.Kept.Add("Los intercambios aceptan cualquier Pokémon.");
        var used=all.Where(x=>drawn.Contains(x.Part)).ToArray();if(used.Length==0)return null;
        var f=Species(c,used.Select(x=>new Swap(x.Was,x.Now,Context.N(x.New["Level"]))).ToArray());
        options["Legends"]=f.Legends?1:0;options["Events"]=f.Events?1:0;Generations(options,f);var evidence=Describe(f);bool near=f.Spread<=.45;
        options["SimilarBST"]=near?1:0;options["BST"]=near?Tolerance(f.Spread):0;if(near)evidence.Add("Poder parecido al original: tolerancia del "+options["BST"]+" %.");
        bool Legend(int s)=>Legends.Contains(s)||Mythicals.Contains(s);
        var legends=used.Where(x=>x.Part=="Static"&&Legend(x.Was)).ToArray();
        options["LegendToLegend"]=legends.Length>=4&&legends.All(x=>Legend(x.Now))?1:0;if(options["LegendToLegend"]==1)evidence.Add("Los legendarios se cambian por otros legendarios.");
        var received=used.Where(x=>x.Part!="Static").ToArray();options["NoLegendGifts"]=received.Any(x=>Legend(x.Now))?0:1;
        if(received.Length>=20&&options["NoLegendGifts"]==1&&f.Legends)evidence.Add("Ningún regalo ni intercambio es legendario.");
        options["AllowMega"]=used.Any(x=>Legal.IsMegaForm(x.Now,Context.N(x.New["Form"])))?1:0;if(options["AllowMega"]==1)evidence.Add("Aparecen formas Mega.");
        var items=used.Select(x=>(Old:x.Old["Item"],New:x.New["Item"])).ToArray();
        options["RandomItems"]=Share(items,p=>p.Old!=p.New&&p.New is not ("0" or "-1"))>=Most&&items.Select(p=>p.New).Distinct().Count()>=items.Length/3?1:0;if(options["RandomItems"]==1)evidence.Add("Llevan objetos al azar.");
        options["RandomAbilities"]=Share(used,x=>x.Old["Ability"]!=x.New["Ability"])>=Most?1:0;if(options["RandomAbilities"]==1)evidence.Add("Habilidad al azar.");
        var moves=used.Where(x=>x.Part=="Gifts").ToArray();
        options["GiftMoves"]=Share(moves,x=>x.Old["Move"]!=x.New["Move"]&&x.New["Move"]!="0")>=Most?1:0;if(options["GiftMoves"]==1)evidence.Add("Los regalos llevan un movimiento especial al azar.");
        return new("Especies de estáticos, regalos e intercambios",Level(f.Changed),evidence,(s,r)=>{var e=new GameStaticEncounterService(s);e.Apply(e.PreviewRecords(Options(e,options),All(e),r));},
            near?(t,id,field)=>field is "Species" or "Form" or "Gender"&&drawn.Contains(Part(t.Clean.Records[id])):null);
    }

    private static DeducedRule? Machines7(Context c)
    {
        double moves=Share(c.Pairs("Move").ToArray(),p=>p.Old!=p.New);
        return new("Movimientos de las MT",Level(moves),[Percent(moves)+" de las MT enseñan otro movimiento."],(s,r)=>{var e=new GameMachineTutorService(s);e.RandomizeMachines(r);e.SaveMachines(true);});
    }

    private static DeducedRule? Tutors7(Context c)
    {
        int prices=c.Pairs("Price").Count(p=>p.Old!=p.New);if(prices>0)c.Kept.Add(c.Pairs("Price").All(p=>p.New==0)?"Todos los tutores son gratis.":"Precios de los tutores ("+prices+" cambian).");
        var pairs=c.Pairs("Move").ToArray();double moves=Share(pairs,p=>p.Old!=p.New);if(moves==0)return null;
        // The same few moves everywhere are a choice, not a draw.
        int kinds=pairs.Select(p=>p.New).Distinct().Count();
        if(kinds<pairs.Length*.6){c.Kept.Add(kinds==1?"Todos los tutores enseñan el mismo movimiento.":"Movimientos elegidos para los tutores ("+kinds+" distintos).");return null;}
        return new("Movimientos de los tutores",Level(moves),[Percent(moves)+" de los tutores enseñan otro movimiento."],(s,r)=>{var e=new GameMachineTutorService(s);e.RandomizeTutorMoves(r);e.ApplyTutorEdits(e.PreviewTutorEdits());});
    }

    private static DeducedRule? FieldItems7(Context c)
    {
        var all=c.Pairs("Item").ToArray();double changed=Share(all,p=>p.Old!=p.New);
        bool Machine(int item)=>item is >=FirstMachine and <=LastMachine or >=618 and <=620 or >=690 and <=694;
        var machines=all.Where(p=>Machine(p.Old)).ToArray();bool keep=machines.Length==0||Share(machines,p=>p.Old==p.New)>=.95;
        double loose=Share(all.Where(p=>!Machine(p.Old)).ToArray(),p=>p.Old!=p.New);
        return new("Objetos del suelo",Level(loose),[Percent(changed)+" cambian.","Al volver a sortear, los objetos que puso la ROM se reparten en otros sitios.",..keep?new[]{"Las MT se quedan en su sitio."}:[]],
            (s,r)=>{var e=new GameFieldItemsService(s);e.Apply(e.Preview(Options(e,new Dictionary<string,int>{["IncludeEI"]=1,["IncludeEB"]=1,["ExcludeMachines"]=keep?1:0,["ExcludeKey"]=1}),All(e),r));});
    }

    private static DeducedRule? Shops7(Context c)
    {
        const int general=8,points=101;
        static int[] Items(AnalysisValues v,int id)=>v.Records[id]["Items"].Split(',').Select(x=>Context.N(x.Split(':')[0])).ToArray();
        var rows=c.Table.Clean.Records.Keys.Where(c.Table.Target.Records.ContainsKey).Select(id=>(Id:id,Old:Items(c.Table.Clean,id),New:Items(c.Table.Target,id))).ToArray();
        var changed=rows.Where(r=>c.Table.Changes.Records.ContainsKey(r.Id)).ToArray();
        // A random stock hardly repeats items; the same few in many shops is a choice.
        // The shops of machines left as they were are not part of the draw.
        static bool Sells(int[] items)=>items.All(i=>i is >=FirstMachine and <=LastMachine);
        (double New,bool Drawn) Stock(Func<int,bool> which)
        {
            var part=rows.Where(r=>which(r.Id)).ToArray();var slots=part.Where(r=>!Sells(r.Old)||!r.Old.SequenceEqual(r.New)).SelectMany(r=>r.New.Select(i=>(Item:i,Added:!r.Old.Contains(i)))).ToArray();double added=Share(slots,s=>s.Added);
            return (added,added>=Most&&slots.Select(s=>s.Item).Distinct().Count()>=slots.Length*.6);
        }
        var special=Stock(id=>id>general&&id<points);var normal=Stock(id=>id<=general);var battle=Stock(id=>id>=points);
        if(rows.Any(r=>r.Old.Length!=r.New.Length))c.Kept.Add("Cantidad de objetos de cada tienda.");
        if(rows.Where(r=>r.Id<=general).All(r=>r.New.Contains(RareCandy))&&!rows.Any(r=>r.Id<=general&&r.Old.Contains(RareCandy)))c.Kept.Add("Las tiendas normales venden Caramelo Raro.");
        if(!normal.Drawn&&changed.Any(r=>r.Id<=general))c.Kept.Add("Surtido de las tiendas normales.");
        if(!battle.Drawn&&changed.Any(r=>r.Id>=points))c.Kept.Add("Surtido y precios de las tiendas de Puntos de Batalla.");
        if(!special.Drawn&&changed.Any(r=>r.Id>general&&r.Id<points))c.Kept.Add("Surtido elegido de las tiendas especiales.");
        if(!special.Drawn&&!battle.Drawn)return null;
        var state=new Gen7MartState(special.Drawn,battle.Drawn,false,false,false,false,!normal.Drawn,true);
        return new("Surtido de las tiendas"+(special.Drawn&&!normal.Drawn?" especiales":""),Level(Math.Max(special.Drawn?special.New:0,battle.Drawn?battle.New:0)),
            [..special.Drawn?new[]{Percent(special.New)+" de los objetos de las tiendas especiales son nuevos."}:[],..normal.Drawn?new[]{"También cambian las tiendas normales."}:[],..battle.Drawn?new[]{"Las tiendas de Puntos de Batalla también se sortearon."}:[]],
            (s,r)=>{var e=new GameMartService(s);var preview=NativeGen7MartBridge.Prepare(e,state,r);if(preview.CanApply)e.Apply(preview);});
    }

    private static void TypeChart(Context c)
    {
        static byte[] Chart(AnalysisValues v)=>v.Records.Values.Select(r=>byte.Parse(r["Effectiveness"],CultureInfo.InvariantCulture)).ToArray();
        c.Kept.Add(GameTypeChartService.Inverse(Chart(c.Table.Clean)).AsSpan().SequenceEqual(Chart(c.Table.Target))?"Combates inversos.":c.Table.Records+" efectividades entre tipos.");
    }
}
