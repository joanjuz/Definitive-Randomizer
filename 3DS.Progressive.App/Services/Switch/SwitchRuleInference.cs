using System.Text.Json;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Services.RomAnalysis;
namespace ThreeDS.Progressive.Services.Switch;

/// <summary>How a mod treats one part: what characterizes it and, when it was drawn at random, the actions that draw it again.</summary>
/// <param name="Layout">Kept data the draw starts from (team sizes, levels, evolution methods).</param>
/// <param name="After">Kept data the draw would lose.</param>
internal sealed record SwitchTrait(string Key,string Title,IReadOnlyList<string> Kept,string? Rule,RuleConfidence Confidence,IReadOnlyList<string> Evidence,
    IReadOnlyList<SwitchRecipeAction> Layout,IReadOnlyList<SwitchRecipeAction> Draw,IReadOnlyList<SwitchRecipeAction> After)
{
    internal TraitChoice Default=>Rule is not null&&Confidence==RuleConfidence.High?TraitChoice.Randomize:TraitChoice.Keep;
}

/// <summary>
/// The rules of <see cref="RuleInference"/> for Sword/Shield: measures the values of a mod against the clean game, never the tool that made
/// it. Every measure is shown to the user, who can keep or leave out each part.
/// </summary>
internal static class SwitchRuleInference
{
    private const double Most=.8;
    private static double Share<T>(IReadOnlyCollection<T> all,Func<T,bool> test)=>all.Count==0?0:(double)all.Count(test)/all.Count;
    private static string Percent(double v)=>Math.Round(v*100).ToString("0")+" %";
    private static SwitchRecipeAction Action<T>(string kind,T value)=>new(kind,JsonSerializer.SerializeToElement(value));
    private static SwitchRecipeAction Random(SwordShieldDataSection section,SwordShieldDataOptions o)=>Action("data.random",new SwitchDataReplay(section,o,null,null));

    private sealed record Facts(double Changed,int Generations,bool Legends,bool Mythicals,double Spread,int Kinds)
    {
        internal bool Similar=>Spread<=.35;
        internal SwordShieldSpeciesFilter Filter=>new(Generations,Legends,Mythicals);
        internal IEnumerable<string> Describe()
        {
            yield return "Cambia de especie el "+Percent(Changed)+", con "+Kinds+" especies distintas.";
            var g=Enumerable.Range(1,8).Where(n=>(Generations>>n&1)==1).ToArray();if(g.Length<8)yield return "Generaciones: "+string.Join(", ",g)+".";
            yield return Legends?"Aparecen legendarios.":"No aparecen legendarios.";
            if(Similar)yield return "El poder de las especies se parece al original.";
        }
    }

    internal static IReadOnlyList<SwitchTrait> Deduce(SwitchRomAnalysis a,SwitchRomReport report)
    {
        var entries=a.Mod.Entries.GroupBy(e=>(e.Species,e.Form)).ToDictionary(g=>g.Key,g=>g.First());
        int Bst(int species)=>entries.TryGetValue((species,0),out var e)?e.Values.Take(6).Sum():0;
        Facts Measure(IReadOnlyCollection<(int Old,int New)> pairs)
        {
            var moved=pairs.Where(p=>p.Old!=p.New).ToArray();int generations=0;foreach(var p in moved)generations|=1<<SwordShieldEvents.Generation(p.New);
            var spread=moved.Where(p=>Bst(p.Old)>0&&Bst(p.New)>0).Select(p=>Math.Abs(Bst(p.New)-Bst(p.Old))/(double)Bst(p.Old)).Order().ToArray();
            // A few draws leave a generation out by chance.
            return new(Share(pairs,p=>p.Old!=p.New),moved.Length<150?0x1FE:generations&0x1FE,Share(moved,p=>SwordShieldEvolutions.IsLegend(p.New))>.004,Share(moved,p=>SwordShieldEvolutions.IsMythical(p.New))>.002,
                spread.Length==0?1:spread[(int)(spread.Length*.9)],moved.Select(p=>p.New).Distinct().Count());
        }
        bool Drawn(Facts f,int samples)=>f.Changed>=Most&&f.Kinds>=Math.Min(20,Math.Max(2,samples/4));
        static string Row(SwitchCell c)=>c.Key[..c.Key.LastIndexOf('|')];

        SwitchTrait? Of(SwitchChanges part)
        {
            var kept=new List<string>();var evidence=new List<string>();var layout=new List<SwitchRecipeAction>();var draw=new List<SwitchRecipeAction>();var after=new List<SwitchRecipeAction>();
            string? rule=null;var confidence=RuleConfidence.High;var cells=a.Cells.GetValueOrDefault(part.Key)??[];var changed=cells.Where(c=>c.Old!=c.New).ToArray();
            SwitchTrait Done()
            {if(kept.Count==0&&rule is null)kept.Add("Todos los valores que cambian.");return new(part.Key,part.Title,kept,rule,confidence,evidence,layout,draw,after);}
            SwordShieldFormOptions Forms(IEnumerable<int> forms){var all=forms.ToArray();return new(Random:Share(all,f=>f>0)>.01,Regional:true,Battle:false);}
            switch(part.Key)
            {
                case "pokemon":
                {
                    double Of(string prefix)=>Share(cells.Where(c=>c.Field.StartsWith(prefix,StringComparison.Ordinal)).ToArray(),c=>c.Old!=c.New);
                    int Kinds(string prefix)=>changed.Where(c=>c.Field.StartsWith(prefix,StringComparison.Ordinal)).Select(c=>c.New).Distinct().Count();
                    bool abilities=Of("Ability")>=Most&&Kinds("Ability")>50,items=Of("Item")>=Most&&Kinds("Item")>50,types=Of("Type")>=.7;
                    var stats=cells.Where(c=>c.Slot<6).GroupBy(c=>c.Entry).ToArray();bool moved=Share(stats,g=>g.Any(c=>c.Old!=c.New))>=Most,shuffled=moved&&Share(stats,g=>g.Select(c=>c.Old).Order().SequenceEqual(g.Select(c=>c.New).Order()))>=.95;
                    if(abilities)evidence.Add("Habilidades: cambia el "+Percent(Of("Ability"))+".");if(items)evidence.Add("Objetos que llevan los salvajes: cambia el "+Percent(Of("Item"))+".");
                    if(types)evidence.Add("Tipos: cambia el "+Percent(Of("Type"))+".");if(shuffled)evidence.Add("Las estadísticas de cada Pokémon se reparten de otra forma.");
                    var fields=changed.Where(c=>!(abilities&&c.Field.StartsWith("Ability",StringComparison.Ordinal)||items&&c.Field.StartsWith("Item",StringComparison.Ordinal)||types&&c.Field.StartsWith("Type",StringComparison.Ordinal)||shuffled&&c.Slot<6)).ToArray();
                    if(evidence.Count==0)return Done();
                    rule="Datos aleatorios de los Pokémon";draw.Add(Action("personal.random",new SwordShieldRandomOptions(0,types,abilities,Stats:shuffled){RedistributeStats=shuffled,HeldItems=items,AllowWonderGuard=changed.Any(c=>c.Field.StartsWith("Ability",StringComparison.Ordinal)&&c.New==25)}));
                    if(fields.Length>0){kept.Add("El resto de los datos: "+fields.Length+" valores, como estadísticas o puntos de esfuerzo.");after.AddRange(Only(part,fields));}
                    return Done();
                }
                case "learnsets":
                {
                    var moves=cells.Where(c=>c.Field=="Move"&&c.Old>0&&c.New>0).ToArray();double share=Share(moves,c=>c.Old!=c.New);bool levels=cells.Any(c=>c.Field=="Level"&&c.Old!=c.New);
                    if(share<Most)return Done();
                    var usable=a.Mod.ReadData(SwordShieldDataSection.Moves).Where(c=>c.Field=="Tipo").ToDictionary(c=>c.Entry,c=>c.Value);var types=a.Mod.Entries.ToDictionary(e=>e.Index,e=>(e.Values[6],e.Values[7]));
                    double own=Share(moves,c=>types.TryGetValue(c.Entry,out var t)&&usable.TryGetValue(c.New,out int type)&&(type==t.Item1||type==t.Item2));
                    rule="Movimientos por nivel aleatorios";evidence.Add("Cambia el "+Percent(share)+" de los movimientos; el "+Percent(own)+" son del tipo del Pokémon.");
                    if(levels){confidence=RuleConfidence.Medium;evidence.Add("Los niveles y la cantidad de movimientos también cambian, y al sortear vuelven a ser los del juego limpio.");}else kept.Add("Los niveles a los que se aprende cada movimiento, que son los del juego.");
                    draw.Add(Random(SwordShieldDataSection.Learnsets,own>=.25?new(0){LearnStabPercent=(int)Math.Round(own*100)}:new(0)));return Done();
                }
                case "evolutions":
                {
                    static (int Method,int Argument,int Species,int Form,int Level) Read(byte[] b,int i)=>(b[i*8]|b[i*8+1]<<8,b[i*8+2]|b[i*8+3]<<8,b[i*8+4]|b[i*8+5]<<8,b[i*8+6],b[i*8+7]);
                    var rows=a.Evolutions.SelectMany(r=>Enumerable.Range(0,9).Select(i=>(Id:r.Key,Slot:i,Old:Read(r.Value.Clean,i),New:Read(r.Value.Mod,i)))).ToArray();
                    int methods=rows.Count(r=>r.Old.Method>0&&(r.Old.Method,r.Old.Argument,r.Old.Level)!=(r.New.Method,r.New.Argument,r.New.Level)),added=rows.Count(r=>r.Old.Method==0&&r.New.Method>0);
                    if(methods>0)kept.Add("Los métodos y niveles de evolución: cambian "+methods+".");if(added>0)kept.Add("Las "+added+" evoluciones añadidas.");
                    var existing=rows.Where(r=>r.Old.Method>0&&r.New.Method>0).Select(r=>(r.Old.Species,r.New.Species)).ToArray();var f=Measure(existing);
                    if(!Drawn(f,existing.Length))return Done();
                    rule="Evoluciones a especies aleatorias";evidence.AddRange(f.Describe());
                    // The methods of the mod over the species of the game: the draw changes the species and nothing else.
                    var table=a.Evolutions.Select(r=>(r.Key,Row:Methods(r.Value.Clean,r.Value.Mod),r.Value.Clean)).Where(r=>!r.Row.AsSpan().SequenceEqual(r.Clean)).ToDictionary(r=>r.Key,r=>Convert.ToHexString(r.Row));
                    static byte[] Methods(byte[] clean,byte[] mod){var b=(byte[])mod.Clone();for(int i=0;i<9;i++)if((clean[i*8]|clean[i*8+1])!=0&&(mod[i*8]|mod[i*8+1])!=0)clean.AsSpan(i*8+4,3).CopyTo(b.AsSpan(i*8+4));return b;}
                    if(table.Count>0)layout.Add(Action("tables.layout",new SwordShieldTableValues{Evolutions=table}));
                    draw.Add(Random(SwordShieldDataSection.Evolutions,new(0){Evolution=new(Operation:0,SimilarBst:f.Similar,Legends:f.Legends,Mythicals:f.Mythicals)}));return Done();
                }
                case "moves":
                {
                    double types=Share(cells.Where(c=>c.Field=="Tipo").ToArray(),c=>c.Old!=c.New),categories=Share(cells.Where(c=>c.Field=="Categoría"&&c.Old>0).ToArray(),c=>c.Old!=c.New);bool t=types>=.7,k=categories>=.35;
                    if(!t&&!k)return Done();
                    rule="Datos aleatorios de los movimientos";if(t)evidence.Add("Tipo: cambia el "+Percent(types)+".");if(k)evidence.Add("Categoría: cambia el "+Percent(categories)+".");
                    draw.Add(Random(SwordShieldDataSection.Moves,new(0,RandomTypes:t,RandomCategories:k){ClassicMoves=true}));
                    var fields=changed.Where(c=>!(t&&c.Field=="Tipo"||k&&c.Field=="Categoría")).ToArray();if(fields.Length>0){kept.Add("Potencia, precisión, PP y prioridad: "+fields.Length+" valores.");after.AddRange(Only(part,fields));}
                    return Done();
                }
                case "machines":
                {
                    var groups=cells.GroupBy(c=>c.Field).Select(g=>(g.Key,Changed:Share(g.ToArray(),c=>c.Old!=c.New),On:Share(g.ToArray(),c=>c.New==1))).ToArray();var drawn=groups.Where(g=>g.Changed>=.25).ToArray();
                    if(drawn.Length==0)return Done();
                    double on=drawn.Average(g=>g.On);rule="Compatibilidad aleatoria";evidence.Add("Cada Pokémon aprende el "+Percent(on)+" de las máquinas ("+string.Join(", ",drawn.Select(g=>g.Key))+").");
                    if(groups.Length>drawn.Length)evidence.Add("Al sortear también cambian los tutores que el mod deja como estaban.");
                    draw.Add(Random(SwordShieldDataSection.Machines,new(0,CompatibilityPercent:(int)Math.Round(on*100))));return Done();
                }
                case "statics" or "gifts" or "trades":
                {
                    var species=cells.Where(c=>c.Field=="Especie").Select(c=>(c.Old,c.New)).ToArray();var f=Measure(species);var levels=changed.Where(c=>c.Field=="Nivel").ToArray();
                    if(levels.Length>0)kept.Add("Los niveles: "+levels.Length+" cambian.");
                    if(!Drawn(f,species.Length))return Done();
                    var section=SwitchRomAnalysis.SectionOf(part.Key);rule="Especies aleatorias";evidence.AddRange(f.Describe());evidence.Add("Los legendarios de la historia se quedan como en el juego.");
                    draw.Add(Random(section,new(0){Event=new(Generations:f.Generations,Legends:f.Legends,Mythicals:f.Mythicals,SimilarBst:f.Similar,NoLegendGifts:!f.Legends){Forms=Forms(cells.Where(c=>c.Field=="Forma").Select(c=>c.New)),ProtectStoryLegends=true}}));
                    after.AddRange(Only(part,levels));return Done();
                }
                case "trainers":return Trainers(kept,evidence,layout,draw,part);
                case "encounters":
                {
                    var rows=cells.Where(c=>c.Field=="Especie").ToArray();var visible=rows.Where(c=>c.Key.StartsWith("encount_symbol",StringComparison.Ordinal)).ToArray();var hidden=rows.Except(visible).ToArray();
                    bool v=Share(visible,c=>c.Old!=c.New)>=Most,h=Share(hidden,c=>c.Old!=c.New)>=Most;var levels=changed.Where(c=>c.Field is "Nivel mínimo" or "Nivel máximo").ToArray();
                    if(levels.Length>0)kept.Add("Los niveles: "+levels.Length+" cambian.");if(!v&&!h)return Done();
                    var f=Measure((v&&h?rows:v?visible:hidden).Select(c=>(c.Old,c.New)).ToArray());rule="Pokémon salvajes aleatorios"+(v&&h?"":v?" (los visibles)":" (los de la hierba)");evidence.AddRange(f.Describe());
                    draw.Add(Action("gameplay.random",new SwordShieldGameplayOptions(0,VisibleEncounters:v,HiddenEncounters:h,SimilarBst:f.Similar){SpeciesFilter=f.Filter,Forms=Forms(cells.Where(c=>c.Field=="Forma").Select(c=>c.New))}));
                    after.AddRange(Only(part,levels));return Done();
                }
                case "field-items":
                {
                    var visible=cells.Where(c=>c.Group.Contains("visible",StringComparison.Ordinal)).ToArray();var hidden=cells.Except(visible).ToArray();bool v=Share(visible,c=>c.Old!=c.New)>=.7,h=Share(hidden,c=>c.Old!=c.New)>=.7;
                    if(!v&&!h){if(changed.Length<100||changed.Select(c=>c.New).Distinct().Count()<40)return Done();confidence=RuleConfidence.Undetermined;v=visible.Any(c=>c.Old!=c.New);h=hidden.Any(c=>c.Old!=c.New);}
                    rule="Objetos aleatorios";evidence.Add("Cambia el "+Percent(Share(cells.ToArray(),c=>c.Old!=c.New))+" de los objetos del suelo, con "+changed.Select(c=>c.New).Distinct().Count()+" distintos.");
                    draw.Add(Action("gameplay.random",new SwordShieldGameplayOptions(0,VisibleItems:v,HiddenItems:h)));return Done();
                }
                case "shops":
                {
                    double share=Share(cells.ToArray(),c=>c.Old!=c.New);if(share<.5)return Done();
                    rule="Tiendas con objetos aleatorios";evidence.Add("Cambia el "+Percent(share)+" de los objetos a la venta.");draw.Add(Random(SwordShieldDataSection.Shops,new(0){Shops=new()}));after.AddRange(part.Exact.Where(x=>x.Kind=="data.random"));return Done();
                }
                case "runtime":
                {
                    var o=a.Runtime!;if(o.Randomizer)kept.Add("Los salvajes al azar del módulo: el juego los sortea mientras juegas.");if(o.Caps)kept.Add("Los límites de nivel: "+string.Join(", ",o.StoryCaps)+".");
                    if(o.Features.Count>0)kept.Add("Las opciones activas: "+string.Join(", ",PokeFeurOptions.Catalog.Where(f=>o.Features.Contains(f.Feature)).Select(f=>f.Label))+".");return Done();
                }
                default:return Done();
            }
        }
        SwitchTrait Trainers(List<string> kept,List<string> evidence,List<SwitchRecipeAction> layout,List<SwitchRecipeAction> draw,SwitchChanges part)
        {
            var exact=part.Exact.Count==0?[]:part.Exact[0].Parameters.Deserialize<SwordShieldTableValues>()!.Trainers!.Keys.ToHashSet();
            var rows=a.Trainers.Where(r=>exact.Contains(r.Key)).ToArray();var mons=rows.SelectMany(r=>r.Value.Mod.Team.Select((m,i)=>(Mon:new TrainerMon(m),Old:i<r.Value.Clean.Team.Count?new TrainerMon(r.Value.Clean.Team[i]):(TrainerMon?)null))).ToArray();
            var pairs=mons.Where(m=>m.Old is not null).Select(m=>(Old:m.Old!.Value,New:m.Mon)).ToArray();
            int levels=pairs.Count(p=>p.Old.Level!=p.New.Level),sizes=rows.Count(r=>r.Value.Clean.Team.Count!=r.Value.Mod.Team.Count),ai=rows.Count(r=>r.Value.Clean.Header[24..26]!=r.Value.Mod.Header[24..26]);
            if(levels>0)kept.Add("Los niveles de los equipos.");if(sizes>0)kept.Add("Cuántos Pokémon lleva cada uno: cambia en "+sizes+" entrenadores.");if(ai>0)kept.Add("La IA.");
            var f=Measure(pairs.Select(p=>(p.Old.Species,p.New.Species)).ToArray());
            if(!Drawn(f,pairs.Length))return new(part.Key,part.Title,kept.Count==0?["Todos los valores que cambian."]:kept,null,RuleConfidence.High,evidence,[],[],[]);
            evidence.AddRange(f.Describe());
            var held=mons.Where(m=>m.Mon.Item>0).ToArray();bool items=held.Length>=mons.Length*.7&&held.Select(m=>m.Mon.Item).Distinct().Count()>=50;
            if(items)evidence.Add("El "+Percent(held.Length/(double)mons.Length)+" lleva objeto, con "+held.Select(m=>m.Mon.Item).Distinct().Count()+" distintos.");else if(held.Length>0)kept.Add("Los objetos equipados.");
            bool abilities=mons.Select(m=>m.Mon.Ability).Distinct().Count()>=3&&Share(pairs,p=>p.Old.Ability!=p.New.Ability)>=.4;if(abilities)evidence.Add("La habilidad varía.");
            bool natures=Share(pairs,p=>p.Old.Nature!=p.New.Nature)>=.7&&mons.Select(m=>m.Mon.Nature).Distinct().Count()>=20;if(natures)evidence.Add("La naturaleza varía.");
            double shiny=Share(mons,m=>m.Mon.Shiny);bool shinies=shiny>=.01&&Share(pairs,p=>p.Old.Shiny!=p.New.Shiny)>=.01;if(shinies)evidence.Add("El "+Percent(shiny)+" es variocolor.");
            bool none=Share(mons,m=>m.Mon.Moves.All(x=>x==0))>=.9;evidence.Add(none?"Usan los movimientos de su nivel.":"Los movimientos se eligen entre los que aprende cada especie.");
            var evolves=a.Evolutions.Where(e=>(e.Value.Mod[0]|e.Value.Mod[1])!=0).Select(e=>e.Key).ToHashSet();
            var high=mons.Where(m=>m.Mon.Level>=50).ToArray();bool final=high.Length>=60&&Share(high,m=>!(entries.TryGetValue((m.Mon.Species,m.Mon.Form),out var e)&&evolves.Contains(e.Index)))>=.98;if(final)evidence.Add("Desde el nivel 50 todos están en su evolución final.");
            // The mod's trainers with the species (and moves) of the game: the draw replaces those and leaves levels, sizes, stats and AI alone.
            layout.Add(Action("tables.layout",new SwordShieldTableValues{Trainers=rows.ToDictionary(r=>r.Key,r=>r.Value.Mod with{Team=r.Value.Mod.Team.Select((m,i)=>
            {
                var from=new TrainerMon(r.Value.Clean.Team[Math.Min(i,r.Value.Clean.Team.Count-1)]);return new TrainerMon(m).With(from.Species,from.Form,none?[0,0,0,0]:from.Moves);
            }).ToArray()})}));
            draw.Add(Action("gameplay.random",new SwordShieldGameplayOptions(0,Trainers:true,SimilarBst:f.Similar){RandomizeTrainerSpecies=true,SpeciesFilter=f.Filter,Forms=Forms2(mons.Select(m=>m.Mon.Form)),TrainerScope=rows.Select(r=>r.Key).ToArray(),
                TrainerRules=none?new():new(){MinMovePower=1},TrainerExtras=new(MaxIVs:false,RandomAbilities:abilities,RandomItems:items,NoFixedDamage:false,MaxAI:false,RandomShinies:shinies,ShinyChance:Math.Clamp((int)Math.Round(shiny*100),1,100),ForceFullyEvolved:final){RandomNatures=natures}}));
            return new(part.Key,part.Title,kept,"Equipos con especies aleatorias",RuleConfidence.High,evidence,layout,draw,[]);
        }
        SwordShieldFormOptions Forms2(IEnumerable<int> forms){var all=forms.ToArray();return new(Random:Share(all,f=>f>0)>.01,Regional:true,Battle:false);}
        return report.Parts.Where(p=>p.Values>0).Select(Of).Where(t=>t is not null).Select(t=>t!).ToArray();
    }

    /// <summary>The exact actions of a part, limited to some cells.</summary>
    private static IEnumerable<SwitchRecipeAction> Only(SwitchChanges part,IReadOnlyCollection<SwitchCell> cells)
    {
        if(cells.Count==0)yield break;
        foreach(var action in part.Exact)switch(action.Kind)
        {
            case "personal.manual":{var keys=cells.Select(c=>(c.Entry,c.Field)).ToHashSet();var e=action.Parameters.Deserialize<SwitchPersonalEdit[]>()!.Where(x=>keys.Contains((x.Entry,x.Field))).ToArray();if(e.Length>0)yield return Action(action.Kind,e);break;}
            case "data.manual":{var keys=cells.Select(c=>c.Key).ToHashSet();var d=action.Parameters.Deserialize<SwitchDataReplay>()!;var e=d.Edits!.Where(x=>keys.Contains(x.Key)).ToArray();if(e.Length>0)yield return Action(action.Kind,d with{Edits=e});break;}
            case "world.manual":{var keys=cells.Select(c=>c.Key).ToHashSet();var w=action.Parameters.Deserialize<SwitchWorldReplay>()!;var e=w.All().Where(x=>keys.Contains(x.Region+"|"+x.Group+"|"+x.Field)).ToArray();if(e.Length>0)yield return Action(action.Kind,SwitchWorldReplay.Pack(w.Items,e));break;}
        }
    }
}

/// <summary>The two profiles of a Sword/Shield mod, from the actions of its analysis.</summary>
internal static class SwitchAnalysisProfile
{
    internal static ProfileV2Document Faithful(SwitchRomAnalysis a,SwitchRomReport report,string name,DateTime utcNow,IReadOnlySet<string>? included=null)=>
        Build(a,report.Parts.Where(p=>included?.Contains(p.Key)??true).SelectMany(p=>p.Exact),name,utcNow,"Repite exactamente los datos de un mod de Espada/Escudo.");

    internal static ProfileV2Document Structure(SwitchRomAnalysis a,SwitchRomReport report,IReadOnlyList<SwitchTrait> traits,IReadOnlyDictionary<string,TraitChoice> choices,string name,DateTime utcNow)
    {
        var actions=new List<SwitchRecipeAction>();
        foreach(var t in traits)
        {
            var choice=choices.GetValueOrDefault(t.Key,t.Default);if(choice==TraitChoice.Omit)continue;
            if(choice==TraitChoice.Randomize&&t.Rule is not null){actions.AddRange(t.Layout);actions.AddRange(t.Draw);actions.AddRange(t.After);}
            // Kept tables go first: what is drawn later (evolved trainers, moves) reads them.
            else actions.AddRange(report.Parts.First(p=>p.Key==t.Key).Exact.Select(x=>x.Kind=="tables.manual"?x with{Kind="tables.layout"}:x));
        }
        return Build(a,actions,name,utcNow,"Conserva la estructura de un mod de Espada/Escudo y vuelve a sortear su parte aleatoria.");
    }
    private static ProfileV2Document Build(SwitchRomAnalysis a,IEnumerable<SwitchRecipeAction> actions,string name,DateTime utcNow,string description)
    {
        static int Phase(SwitchRecipeAction x)=>x.Kind.StartsWith("runtime.",StringComparison.Ordinal)?3:x.Kind.EndsWith(".manual",StringComparison.Ordinal)?2:x.Kind=="tables.layout"?0:1;
        // The draws in the order of a Global Template: what a later one reads is already final.
        static int Module(SwitchRecipeAction x)=>x.Kind=="personal.random"?1:x.Kind=="data.random"?x.Parameters.Deserialize<SwitchDataReplay>()!.Section switch{SwordShieldDataSection.Moves=>0,SwordShieldDataSection.Evolutions=>2,SwordShieldDataSection.Learnsets=>3,SwordShieldDataSection.Machines=>4,SwordShieldDataSection.Shops=>8,_=>5}:
            x.Kind=="gameplay.random"?x.Parameters.Deserialize<SwordShieldGameplayOptions>()!.Trainers?9:6:0;
        var ordered=actions.OrderBy(Phase).ThenBy(x=>Phase(x)==1?Module(x):0).ToArray();
        if(ordered.Length==0)throw new InvalidOperationException("No hay nada que incluir: elige al menos una parte.");
        var d=SwitchProfiles.FromRecipe(a.Recipe(ordered),name,utcNow);
        return ProfileV2.Read(ProfileV2.Write(d with{Description=description}));
    }
}
