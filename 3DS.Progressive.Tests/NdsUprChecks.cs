using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using pk3DS.Core.NDS;

/// <summary>Options taken from Universal Pokémon Randomizer for DS games: synthetic data here, the owner's dumps in <see cref="Probe"/>.</summary>
internal static class NdsUprChecks
{
    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        Chart(check,reject);Prices(check);Items(check,reject);Starters(check,reject);Wild(check);Stages(check);Teams(check);Power(check,reject);
    }

    // Two battle overlays with a small chart: Normal ½ on Rock and Steel and nothing on Ghost, Fighting double on Normal and nothing on Ghost, Water double on Fire.
    private static byte[] Overlay(int generation)
    {
        var bytes=Enumerable.Repeat((byte)0x33,400).ToArray();
        if(generation==4){new byte[]{0,5,5, 0,8,5, 1,0,20, 1,6,5, 11,10,20, 10,11,5, 0xFE,0xFE,0, 0,7,0, 1,7,0, 0xFF,0xFF,0}.CopyTo(bytes,40);return bytes;}
        for(int i=0;i<289;i++)bytes[40+i]=4;void Set(int a,int d,int v)=>bytes[40+a*17+d]=(byte)v;
        Set(0,5,2);Set(0,8,2);Set(0,7,0);Set(1,0,8);Set(1,6,2);Set(1,7,0);Set(10,9,8);Set(9,10,2);return bytes;
    }

    private static void Chart(Action<bool,string> check,Action<Action,string> reject)
    {
        foreach(int g in new[]{4,5})
        {
            string T(string n)=>"NdsChart_Gen"+g+"_"+n;byte[] original=Overlay(g);int fire=g==4?10:9,water=g==4?11:10;
            var chart=NdsTypeChart.Read(g,original,original);
            check(chart.Types.Count==17&&chart.Effect[0,5]==50&&chart.Effect[1,0]==200&&chart.Effect[1,7]==0&&chart.Effect[water,fire]==200&&chart.Effect[3,4]==100,T("ReadsTheList"));
            byte[] same=(byte[])original.Clone();chart.Write(g,same,original);var again=NdsTypeChart.Read(g,same,original);
            check(Same(chart,again)&&(g==4||same.AsSpan().SequenceEqual(original)),T("WritesWhatItRead"));
            var inverse=chart.With(NdsTypeChartMode.Inverse,1);
            check(inverse.Effect[0,5]==200&&inverse.Effect[1,0]==50&&inverse.Effect[1,7]==200&&inverse.Effect[3,4]==100,T("Inverse"));
            var immune=chart.With(NdsTypeChartMode.Inverse,1,true);check(Count(immune,0)==2&&Count(immune,50)==0&&Count(immune,200)==Count(inverse,200),T("InverseKeepsTheNumberOfImmunities"));
            foreach(var mode in new[]{NdsTypeChartMode.Random,NdsTypeChartMode.Balanced,NdsTypeChartMode.KeepIdentities})
            {
                var made=chart.With(mode,7);check(new[]{0,50,100,200}.All(v=>Count(made,v)==Count(chart,v))&&Same(made,chart.With(mode,7))&&!Same(made,chart),T(mode+"KeepsTheAmounts"));
                if(mode==NdsTypeChartMode.Balanced)check(new[]{0,50,200}.All(v=>chart.Types.Max(t=>made.Attacking(t,v))<=chart.Types.Max(t=>chart.Attacking(t,v))&&chart.Types.Max(t=>made.Defending(t,v))<=chart.Types.Max(t=>chart.Defending(t,v))),T("BalancedHasNoNewExtremes"));
                if(mode==NdsTypeChartMode.KeepIdentities)check(chart.Types.All(t=>new[]{0,50,200}.All(v=>made.Attacking(t,v)==chart.Attacking(t,v)&&made.Defending(t,v)==chart.Defending(t,v))),T("IdentitiesStay"));
                byte[] written=(byte[])original.Clone();made.Write(g,written,original);
                check(Same(NdsTypeChart.Read(g,written,original),made)&&written.AsSpan(0,40).SequenceEqual(original.AsSpan(0,40))&&written.AsSpan(40+(g==4?30:289)).SequenceEqual(original.AsSpan(40+(g==4?30:289))),T(mode+"WritesOnlyTheChart"));
            }
            check(chart.Changes(inverse,[]).Count()==8,T("ListsWhatChanges"));
            reject(()=>NdsTypeChart.Read(g,new byte[400],new byte[400]),T("RefusesAnUnknownOverlay"));
        }
    }
    private static int Count(NdsTypeChart c,int value)=>c.Types.Sum(t=>c.Attacking(t,value));
    private static bool Same(NdsTypeChart a,NdsTypeChart b)=>a.Types.All(x=>b.Types.All(y=>a.Effect[x,y]==b.Effect[x,y]));

    private static void Prices(Action<bool,string> check)
    {
        check(NdsItemPrices.Gen4[1]==3000&&NdsItemPrices.Gen5[50]==10000&&NdsItemPrices.Gen4[328]==3000&&NdsItemPrices.Gen5[328]==10000,"NdsPrices_ByGeneration");
        check(NdsItemPrices.Record(4,true,111)==111&&NdsItemPrices.Record(4,true,112)==-1&&NdsItemPrices.Record(4,true,135)==112&&NdsItemPrices.Record(4,false,112)==112&&NdsItemPrices.Record(4,false,135)==113&&NdsItemPrices.Record(5,false,135)==135,"NdsPrices_SkipTheUnusedIds");
    }

    private static readonly int[] EvolutionItems=[80,81,82,83,84,85,107,108,109,110,221,226,227,233,235,252,321,322,323,324,325,326,327];

    private static void Items(Action<bool,string> check,Action<Action,string> reject)
    {
        int[] items=Enumerable.Repeat(17,120).ToArray(),shops=Enumerable.Range(0,120).Select(i=>i/12).ToArray();var plain=new Gen5RandomizerOptions(5){FieldItems=Gen5ItemMode.Random,Shops=Gen5ItemMode.Random};
        check(NdsItemPools.Field(plain with{FieldItems=Gen5ItemMode.Shuffle},4,false,[1,2,3,4,5]).SequenceEqual(Gen5Randomizer.Shuffle([1,2,3,4,5],5,"field")),"NdsItems_ShuffleStays");
        foreach(int g in new[]{4,5})
        {
            Func<int,bool> movable=g==4?Gen4Randomizer.IsMovableItem:Gen5Randomizer.IsMovableItem;string T(string n)=>$"NdsItems_Gen{g}_{n}";
            var field=NdsItemPools.Field(plain,g,false,items);check(field.All(movable)&&field.Distinct().Count()>50&&field.SequenceEqual(NdsItemPools.Field(plain,g,false,items)),T("RandomField"));
            var even=NdsItemPools.Field(plain with{FieldItems=Gen5ItemMode.Even},g,false,items);check(even.Distinct().Count()==120,T("EvenDoesNotRepeat"));
            var strict=plain with{BanBadItems=true,BanRegularShopItems=true,BanOverpoweredShopItems=true,BanLuckyEgg=true,BanCollectorItems=true,ShopEvolutionItems=true,ShopBattleItems=true,Shops=Gen5ItemMode.Even};
            var shop=NdsItemPools.Shops(strict,g,true,items,shops);
            check(EvolutionItems.Concat(Enumerable.Range(55,8)).All(shop.Contains)&&(g==4||shop.Contains(537)),T("GuaranteedItems"));
            check(!shop.Any(i=>i is 1 or 4 or 17 or 50 or 92 or 137 or 160 or 231 or 236 or 587),T("ExcludedItems"));
            check(Enumerable.Range(0,10).All(s=>shop.Skip(s*12).Take(12).Distinct().Count()==12)&&Enumerable.Range(0,10).All(s=>NdsItemPools.Shops(plain,g,true,items,shops).Skip(s*12).Take(12).Distinct().Count()==12),T("ShopsDoNotRepeat"));
        }
        reject(()=>NdsItemPools.Shops(plain with{ShopEvolutionItems=true},4,false,[17],[0]),"NdsItems_RefusesTooFewPlaces");
    }

    // Species 1–60: two types in turn, strength growing with the number.
    private static readonly Gen5BaseStats[] Stats=Enumerable.Range(0,61).Select(i=>{var row=new byte[8];row[6]=(byte)(i%17);row[7]=(byte)(i%2==0?i%17:(i+3)%17);return new Gen5BaseStats(i,(byte)(40+i),(byte)(40+i),(byte)(40+i),(byte)(40+i),(byte)(40+i),(byte)(40+i),row[6],row[7]);}).ToArray();
    private static bool Has(int s,int t)=>Stats[s].Type1==t||Stats[s].Type2==t;

    private static void Starters(Action<bool,string> check,Action<Action,string> reject)
    {
        var o=new Gen5RandomizerOptions(3){Starters=Gen5StarterMode.Random};
        int[] Take(Gen5RandomizerOptions options,uint seed=3)=>Gen5Randomizer.PickStarters(seed,60,Gen5Randomizer.StarterPool(options,()=>[],60,Stats),options.StarterTypes,Stats);
        check(Take(o).SequenceEqual(Gen5Randomizer.PickStarters(3,60,null)),"NdsStarters_WithoutLimitsStay");
        for(uint seed=1;seed<6;seed++)
        {
            var typed=Take(o with{StarterTypes=Gen5StarterTypes.GrassFireWater},seed);check(Has(typed[0],11)&&Has(typed[1],9)&&Has(typed[2],10)&&typed.Distinct().Count()==3,"NdsStarters_GrassFireWater"+seed);
            var gen4=Gen5Randomizer.PickStarters(seed,60,null,Gen5StarterTypes.GrassFireWater,Stats,gen5:false);check(Has(gen4[0],12)&&Has(gen4[1],10)&&Has(gen4[2],11),"NdsStarters_Gen4TypeNumbers"+seed);
            check(Take(o with{StarterTypes=Gen5StarterTypes.Different},seed).Select(s=>(int)Stats[s].Type1).Distinct().Count()==3,"NdsStarters_Different"+seed);
            var same=Take(o with{StarterTypes=Gen5StarterTypes.Same},seed);check(same.Distinct().Count()==3&&Enumerable.Range(0,17).Any(t=>same.All(s=>Has(s,t))),"NdsStarters_Same"+seed);
        }
        check(Take(o with{StarterSingleType=true,StarterMinBst=300,StarterMaxBst=420}).All(s=>Stats[s].Type1==Stats[s].Type2&&Stats[s].Total is >=300 and <=420),"NdsStarters_SingleTypeAndStrength");
        reject(()=>Take(o with{StarterMinBst=2000,StarterTypes=Gen5StarterTypes.Same}),"NdsStarters_RefusesImpossibleLimits");
    }

    private static void Wild(Action<bool,string> check)
    {
        var o=new Gen5RandomizerOptions(8){Wild=Gen5SpeciesMode.Random,CatchEmAll=true,WildTypeThemes=true,UniqueWildPerTable=true};var pick=Gen5Randomizer.SpeciesPicker(Stats,60,o);
        var every=NdsWildRules.EveryOnce(true,o,60,pick);var drawn=Enumerable.Range(0,60).Select(i=>every(o.Wild,"w/"+i,1+i%50,5)).ToArray();
        check(drawn.Distinct().Count()==60&&every(o.Wild,"w/7",8,5)==drawn[7],"NdsWild_EverySpeciesOnce");
        check(ReferenceEquals(NdsWildRules.EveryOnce(false,o,60,pick),pick),"NdsWild_OffChangesNothing");
        int themed=0;for(int t=0;t<10;t++){var table=NdsWildRules.Themed(o,Stats,60,"t"+t,pick);var species=Enumerable.Range(1,4).Select(i=>table(o.Wild,$"t{t}/{i}",i,5)).ToArray();if(Enumerable.Range(0,17).Any(type=>species.All(s=>Has(s,type))))themed++;}
        check(themed==10,"NdsWild_OneTypePerTable");
        var unique=Gen5Randomizer.UniquePicker(o,NdsWildRules.Themed(o,Stats,60,"z",pick));check(Enumerable.Range(1,12).Select(i=>unique(o.Wild,"z/"+i,i,5)).Distinct().Count()==12,"NdsWild_ThemeFillsUpWithoutRepeating");
    }

    private static void Stages(Action<bool,string> check)
    {
        string[] methods=["—","Amistad","Nivel","Nivel (macho)","Piedra"];
        NdsCell Cell(int entry,string field,int value,NdsValueKind kind=NdsValueKind.Species)=>new(entry,"","",field,field,value,0,1000,kind){Options=kind==NdsValueKind.Option?methods:null};
        // 1→2 (16) →3 (36); 4→5 by a stone →6 by friendship; the baby 172→7; 8→9 at 30 or with a stone; 10→11→10 goes round in circles.
        NdsCell[] evolutions=[..new[]{(1,0,2,16,2),(2,0,3,36,3),(4,0,4,0,5),(5,0,1,0,6),(172,0,1,0,7),(8,0,2,30,9),(8,1,4,0,9),(10,0,2,20,11),(11,0,2,40,10)}
            .SelectMany(e=>new[]{Cell(e.Item1,$"E{e.Item2}.Method",e.Item3,NdsValueKind.Option),Cell(e.Item1,$"E{e.Item2}.Param",e.Item4,NdsValueKind.Number),Cell(e.Item1,$"E{e.Item2}.Species",e.Item5)})];
        var stages=new NdsStages(evolutions,1);
        check(stages.NotBefore(3,36)==3&&stages.NotBefore(3,35)==2&&stages.NotBefore(3,15)==1&&stages.NotBefore(2,16)==2&&stages.NotBefore(1,1)==1,"NdsStages_ByLevel");
        check(stages.NotBefore(5,25)==5&&stages.NotBefore(5,24)==4&&stages.NotBefore(6,36)==6&&stages.NotBefore(6,35)==5&&stages.NotBefore(7,1)==7&&stages.NotBefore(9,25)==9&&stages.NotBefore(9,24)==8,"NdsStages_WithoutALevel");
        check(stages.NotBefore(11,1) is 10 or 11&&stages.NotBefore(50,1)==50,"NdsStages_CirclesEnd");
        check(stages.Middle(1)==2&&stages.Middle(2)==2&&stages.Middle(3)==3&&stages.Middle(4)==5&&stages.Middle(8)==8,"NdsStages_Middle");
        // The same species in two tables of a map, and in two maps of a place.
        var o=new Gen5RandomizerOptions(8){Wild=Gen5SpeciesMode.Random};int Pick(Gen5RandomizerOptions options,params (string Map,string Place,string Method)[] all){var picker=new NdsWildPicker(options,Stats,60,Gen5Randomizer.SpeciesPicker(Stats,60,options),()=>evolutions);return all.Select((a,i)=>picker.Pick($"{a.Map}/{i}",$"wild/{a.Map}/{i}/20",a.Map,a.Place,a.Method,20,5+i)).Distinct().Count();}
        var spots=new[]{("1","Ruta","land"),("1","Ruta","water"),("2","Ruta","land"),("3","Cueva","land")};
        check(Pick(o,spots)>2&&Pick(o with{WildArea=NdsWildArea.Map},spots[..2])==1&&Pick(o with{WildArea=NdsWildArea.Map},spots)>1&&Pick(o with{WildArea=NdsWildArea.Place},spots[..3])==1&&Pick(o with{WildArea=NdsWildArea.Place,WildSplitMethods=true},spots[..3])==2,"NdsWild_OneReplacementByArea");
        var early=new NdsWildPicker(o with{NoEarlyWildEvolutions=true},Stats,60,(_,_,_,_,_)=>3,()=>evolutions);check(early.Pick("t","a","1","","land",20,10)==1&&early.Pick("t","b","1","","land",20,20)==2&&early.Pick("t","c","1","","land",20,40)==3,"NdsWild_NoEarlyEvolutions");
        check(!System.Text.Json.JsonSerializer.Serialize(new Gen5RandomizerOptions(1)).Contains("WildArea")&&!System.Text.Json.JsonSerializer.Serialize(new NdsTrainerOptions(1)).Contains("NoEarly")&&!System.Text.Json.JsonSerializer.Serialize(new NdsTrainerOptions(1)).Contains("DoubleFor")&&!System.Text.Json.JsonSerializer.Serialize(new NdsTweakOptions()).Contains("Experience"),"NdsStages_OlderRecipesAreTheSame");
    }

    private static void Teams(Action<bool,string> check)
    {
        NdsCell Cell(int entry,string field,int value,NdsValueKind kind=NdsValueKind.Species)=>new(entry,"","",field,field,value,0,1000,kind);
        // 1→2→3 are the original starter and its line; 10→11→12 the new one. Species 20 has Wonder Guard, 30–35 live in the wild.
        NdsCell[] evolutions=[..new[]{(1,2),(2,3),(10,11),(11,12),(30,40)}.SelectMany(e=>new[]{Cell(e.Item1,"E0.Method",4,NdsValueKind.Option),Cell(e.Item1,"E0.Species",e.Item2)})];
        NdsCell[] Read(NdsSection s)=>s switch{NdsSection.Evolutions=>evolutions,NdsSection.Pokemon=>[Cell(20,"Ability1",25,NdsValueKind.Ability)],NdsSection.Encounters=>[..Enumerable.Range(30,6).Select(i=>Cell(1,"S"+i,i))],_=>[]};
        NdsTeamRules Rules(Gen5RandomizerOptions o)=>new(o,Stats,60,Read,()=>evolutions,()=>([1,4,7],[10,13,16]));
        var plain=new Gen5RandomizerOptions(4){Trainers=Gen5SpeciesMode.Random};var pick=Gen5Randomizer.SpeciesPicker(Stats,60,plain);
        Gen5TrainerPokemon[] team=[..Enumerable.Range(0,6).Select(i=>new Gen5TrainerPokemon(50,0,10+i,0,0,0,0,[]))];
        int[] Draw(NdsTeamRules rules,string kind,int trainer,Func<int,int>? original=null,int level=50){rules.Start(kind);return [..Enumerable.Range(0,6).Select(i=>rules.Pick(pick,plain.Trainers,$"trainer/{trainer}/{i}",original?.Invoke(i)??50,level,null,team))];}
        check(Draw(Rules(plain),"Normal",1).SequenceEqual(Enumerable.Range(0,6).Select(i=>pick(plain.Trainers,$"trainer/1/{i}",50,50))),"NdsTeams_OffChangesNothing");
        var rival=Rules(plain with{RivalKeepsStarter=true});var kept=Draw(rival,"Importantes · Rivales",2,i=>i+1);check(kept[0]==10&&kept[1]==11&&kept[2]==12&&kept[3]==13,"NdsTeams_RivalKeepsTheStarterAndItsStage");
        check(Draw(rival,"Normal",2,i=>i+1).SequenceEqual(Draw(Rules(plain),"Normal",2)),"NdsTeams_OnlyTheRival");
        var different=Rules(plain with{NoRepeatedTrainerSpecies=true});check(Enumerable.Range(0,20).All(t=>Draw(different,"Normal",t).Distinct().Count()==6),"NdsTeams_NoRepeats");
        var diverse=Rules(plain with{DiverseTypes=true});check(Enumerable.Range(0,20).All(t=>{var d=Draw(diverse,"Normal",t);return Enumerable.Range(0,4).All(i=>Enumerable.Range(0,i).All(j=>!Has(d[i],Stats[d[j]].Type1)&&!Has(d[i],Stats[d[j]].Type2)));}),"NdsTeams_DiverseTypes");
        var local=Rules(plain with{LocalTrainers=true});check(Enumerable.Range(0,20).SelectMany(t=>Draw(local,"Normal",t)).All(s=>s is >=30 and <=35 or 40),"NdsTeams_LocalSpeciesWithTheirFamily");
        var guard=Rules(plain with{NoEarlyWonderGuard=true});check(Enumerable.Range(0,60).SelectMany(t=>Draw(guard,"Normal",t,null,10)).All(s=>s!=20)&&Enumerable.Range(0,60).SelectMany(t=>Draw(guard,"Normal",t)).Contains(20),"NdsTeams_WonderGuardOnlyLater");
        var elite=Rules(plain with{EliteUnique=2});var top=Draw(elite,"Jefes · Alto Mando y Campeón",1)[4..];check(Enumerable.Range(2,60).SelectMany(t=>Draw(elite,"Normal",t)).All(s=>!top.Contains(s)),"NdsTeams_EliteFourKeepTheirBest");
    }

    private static void Power(Action<bool,string> check,Action<Action,string> reject)
    {
        int[] powers=new int[200];powers[10]=90;powers[11]=40;powers[12]=250;powers[13]=60;powers[3]=15;
        int[] moves=[10,12,45,13,11,3];NdsMovePower.Order(moves,m=>powers[m]);check(moves.SequenceEqual([11,12,45,3,13,10]),"NdsPower_OrdersOnlyComparableAttacks "+string.Join(",",moves));
        check(NdsMovePower.Good(10,90,100)&&!NdsMovePower.Good(10,90,70)&&NdsMovePower.Good(10,110,70)&&!NdsMovePower.Good(32,100,100),"NdsPower_GoodAttacks");
        reject(()=>NdsMovePower.Validate([new(5,10,1,50)]),"NdsPower_RefusesAnIncompleteTable");
    }

    /// <summary>Every option on the owner's dumps: applied, exported to <paramref name="output"/>, read back and deleted. The dumps are only read.</summary>
    internal static void Probe(string output,IEnumerable<string> roms)
    {
        int checks=0;var failed=new List<string>();void Check(bool ok,string name){checks++;Console.WriteLine((ok?"PASS ":"FAIL ")+name);if(!ok)failed.Add(name);}
        Directory.CreateDirectory(output);
        foreach(string source in roms.Select(Path.GetFullPath))
        {
            string before=Hash(source),code;string target=Path.Combine(output,Guid.NewGuid().ToString("N")[..8]+".nds");
            using(var rom=NdsRom.Open(source))
            {
                var game=Game.Open(rom);code=game.Code;string T(string n)=>$"Upr_Real_{code}_{n}";
                Randomizers(game,Check,T);
                Tweaks(game,target,Check,T);
            }
            File.Delete(target);Check(Hash(source)==before,$"Upr_Real_{code}_SourceUnchanged");
        }
        Console.WriteLine($"Completed {checks} DS option checks on real dumps; {failed.Count} failed.");if(failed.Count>0)Environment.Exit(1);
    }

    /// <summary>One game of either generation with the changes stacked so far.</summary>
    internal sealed class Game
    {
        private Gen4Data? _g4;private Gen5Data? _g5;private readonly Dictionary<string,byte[]> _files=new();private readonly Dictionary<int,byte[]> _overlays=new();private byte[]? _arm9;private readonly HashSet<int> _packed=new();
        internal static Game Open(NdsRom rom,bool original=true)
        {
            var game=new Game();if(Gen4Profile.All.Any(p=>p.GameCode==NdsIdentity.Identify(rom).Profile.GameCode))game._g4=Gen4Data.Open(rom,original);else game._g5=Gen5Data.Open(rom,original);return game;
        }
        internal bool Gen4=>_g4 is not null;internal int Generation=>Gen4?4:5;internal string Code=>_g4?.Profile.GameCode??_g5!.Profile.GameCode;internal Gen4Kind? Kind=>_g4?.Profile.Kind;internal bool Sequel=>_g5?.Profile.Sequel==true;
        internal Gen4Data D4=>_g4!.WithDraft(_files,_overlays,_arm9);internal Gen5Data D5=>_g5!.WithDraft(_files,_overlays);
        internal NdsDataSource Source=>Gen4?NdsDataSource.Of(D4):NdsDataSource.Of(D5);
        internal IReadOnlyList<NdsCell> Read(NdsSection s)=>Gen4?NdsCells.Read(D4,s):NdsCells.Read(D5,s);
        internal Narc Table(string key)=>Gen4?D4.CopyNarc(key):D5.CopyNarc(key);
        internal NdsTypeChart Chart(Game? clean=null)=>Gen4?NdsTypeChart.Read(4,D4.ReadOverlay(D4.Profile.BattleOverlay),(clean??this)._g4!.ReadOverlay(D4.Profile.BattleOverlay)):NdsTypeChart.Read(5,D5.ReadOverlay(D5.Profile.BattleOverlay),(clean??this)._g5!.ReadOverlay(D5.Profile.BattleOverlay));
        internal Gen5RandomizerResult Tweak(NdsTweakOptions o)=>Stack(Gen4?NdsTweaks.Apply(D4,o):NdsTweaks.Apply(D5,o));
        internal Gen5RandomizerResult Data(NdsSection s,NdsDataOptions o)=>Stack(Gen4?NdsDataRandomizer.Generate(D4,s,o):NdsDataRandomizer.Generate(D5,s,o));
        internal Gen5RandomizerResult Species(Gen5RandomizerOptions o)=>Stack(Gen4?Gen4Randomizer.Generate(D4,o):Gen5Randomizer.Generate(D5,o));
        internal Gen5RandomizerResult Trainers(NdsTrainerOptions o)=>Stack(Gen4?NdsTrainerTools.Generate(D4,o):NdsTrainerTools.Generate(D5,o));
        internal IReadOnlyList<Gen5Trainer> Trainers()=>Gen4?D4.Trainers():D5.Trainers();
        private Gen5RandomizerResult Stack(Gen5RandomizerResult r)
        {
            foreach(var (p,b) in r.Files)_files[p]=b;foreach(var (i,b) in r.Overlays)_overlays[i]=b;_arm9=r.Arm9??_arm9;_packed.UnionWith(r.RecompressOverlays);return r;
        }
        internal bool Changed(NdsFileEntry f)=>_files.ContainsKey(f.Path)||(_overlays.Count>0&&(_g4?.IsOverlay(f.Id,_overlays.Keys)??_g5!.IsOverlay(f.Id,_overlays.Keys)));
        internal void Export(string path){var all=new Gen5RandomizerResult(_files,[],_overlays){Arm9=_arm9,RecompressOverlays=_packed};if(Gen4)_g4!.Export(path,all);else _g5!.Export(path,all);}
    }

    private static void Tweaks(Game game,string target,Action<bool,string> check,Func<string,string> T)
    {
        var chart=game.Chart();int[] amounts=[0,50,100,200];
        check(chart.Attacking(0,0)==1&&Count(chart,0)==7&&Count(chart,200)==46&&chart.Effect[1,0]==200,T("KnowsTheTypeChart")+$" ({string.Join("/",amounts.Select(v=>Count(chart,v)))})");
        foreach(var mode in new[]{NdsTypeChartMode.KeepIdentities,NdsTypeChartMode.Balanced,NdsTypeChartMode.Random})
        {
            var r=game.Tweak(new(){TypeChart=mode,Seed=3});var now=game.Chart();
            check(amounts.All(v=>Count(now,v)==Count(chart,v))&&r.Changes.Count>40,T("Chart"+mode)+" "+r.Changes.Count);
        }
        var current=game.Chart();game.Tweak(new(){TypeChart=NdsTypeChartMode.Inverse,InverseImmunities=true,Seed=4});check(Count(game.Chart(),0)==7&&Same(game.Chart(),current.With(NdsTypeChartMode.Inverse,4,true)),T("ChartInverse"));
        bool g4=game.Gen4,rotom=game.Kind is not null and not Gen4Kind.DiamondPearl;
        var all=new NdsTweakOptions{ReusableTms=g4,ForgettableHms=g4,FasterBars=true,LowerCaseNames=g4,RotomTypes=rotom,FastEggHatching=true,NoEvYields=true,BalancedPrices=true,CheapRareCandy=true,NoFreeLuckyEgg=!g4,TradeAnyPokemon=true};
        foreach(var other in new NdsTweakOptions[]{new(){DiggingBans="11"},new(){DiggingAdds="23"},new(){UnlimitedItems="50"},new(){SwitchChanges=pk3DS.Core.BDSP.BdspChange.NoAffection}}.Concat(game.Gen4?[]:[new(){SeveralCandies=true}]))
            try{game.Tweak(other);check(false,T("SwitchOnlyTweaksAreRefused"));}catch(ArgumentException){}
        check(true,T("SwitchOnlyTweaksAreRefused"));
        foreach(var other in new Gen5RandomizerOptions[]{new(1){Trainers=Gen5SpeciesMode.Random,TeamVariants=5},new(1){Trainers=Gen5SpeciesMode.Random,TeamStyles=true},new(1){Wild=Gen5SpeciesMode.Random,WildArea=NdsWildArea.Place}})
            try{game.Species(other);check(false,T("SwitchOnlyRandomizersAreRefused"));}catch(ArgumentException){}
        check(true,T("SwitchOnlyRandomizersAreRefused"));
        var made=game.Tweak(all);foreach(var c in made.Changes.Where(c=>c.Location.StartsWith("Ajustes",StringComparison.Ordinal)))Console.WriteLine($"  {c.Location}: {c.Field} {c.Before} → {c.After}");
        int open=made.Changes.Single(c=>c.Location.EndsWith("con cualquier Pokémon",StringComparison.Ordinal)).After;check(open==(game.Kind is Gen4Kind.DiamondPearl or Gen4Kind.Platinum?4:g4?10:game.D5.Profile.Sequel?7:5),T("OpenTrades")+" "+open);
        var stats=game.Table("PokemonStats").Files;check(stats.Skip(1).Where(f=>f.Length>20).All(f=>f[g4?17:19]<=1&&(BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(10))&0xFFF)==0),T("EggsAndEffort"));
        if(rotom)check(new[]{10,11,15,2,12}.Select((t,i)=>stats[503+i][7]==t&&stats[503+i][6]==13).All(x=>x),T("RotomForms")+" "+string.Join(" ",stats.Skip(494).Select(f=>f[6]+"/"+f[7])));
        if(g4)check(game.Source.SpeciesNames[25]=="Pikachu"&&game.Source.SpeciesNames[122] is "Mr. Mime"&&game.Source.SpeciesNames[83].EndsWith("d",StringComparison.Ordinal),T("Names")+" "+game.Source.SpeciesNames[83]);
        var shops=game.Read(NdsSection.Shops).GroupBy(c=>c.Entry).ToArray();check(shops.Count(s=>s.Any(c=>c.Value==50))>3,T("CandyInShops")+$" {shops.Count(s=>s.Any(c=>c.Value==50))} de {shops.Length}");
        int Price(int item)=>BinaryPrimitives.ReadUInt16LittleEndian(game.Table("ItemData").Files[NdsItemPrices.Record(game.Generation,game.Kind==Gen4Kind.DiamondPearl,item)])*(g4?1:10);
        check(Price(50)==10&&Price(4)==200&&Price(1)==3000&&Price(135)==10000&&Price(221)==5000,T("Prices"));
        foreach(var one in new NdsTweakOptions[]{g4?new(){ReusableTms=true}:new(){NoFreeLuckyEgg=true},new(){TradeAnyPokemon=true}}){bool twice=false;try{game.Tweak(one);}catch(InvalidDataException){twice=true;}check(twice,T("OnlyOnce"));}
        game.Export(target);using var exported=NdsRom.Open(target);var again=Game.Open(exported,false);check(Same(again.Chart(game),game.Chart())&&again.Read(NdsSection.Shops).Select(c=>c.Value).SequenceEqual(game.Read(NdsSection.Shops).Select(c=>c.Value))&&again.Table("ItemData").Write().AsSpan().SequenceEqual(game.Table("ItemData").Write()),T("ExportReadsBack"));
    }
    // The randomizer options, each on top of the last, as a player would stack them.
    private static void Randomizers(Game game,Action<bool,string> check,Func<string,string> T)
    {
        Dictionary<int,Dictionary<string,int>> Table(NdsSection s)=>game.Read(s).GroupBy(c=>c.Entry).ToDictionary(g=>g.Key,g=>g.ToDictionary(c=>c.Local,c=>c.Value));
        bool g4=game.Gen4;var source=game.Source;int max=source.MaxSpecies;
        // Abilities and growth.
        var before=Table(NdsSection.Pokemon);
        game.Data(NdsSection.Pokemon,new(1){Abilities=true,FollowEvolutions=true,BanNegativeAbilities=true,BanWeakAbilities=true,EnsureTwoAbilities=true,StandardizeGrowth=true,GrowthForAll=true,GrowthRate=4});
        var species=Table(NdsSection.Pokemon);int[] banned=[54,100,103,112,129,57,58,107,108,118,119];
        check(species.Where(p=>p.Key>0&&p.Key<=max&&before[p.Key]["Ability1"]!=0&&p.Key!=292).All(p=>!banned.Contains(p.Value["Ability1"])&&!banned.Contains(p.Value["Ability2"])&&p.Value["Ability2"]!=0&&p.Value["Ability2"]!=p.Value["Ability1"]),T("TwoGoodAbilities"));
        check(species.Where(p=>p.Key>0&&p.Key<=max).All(p=>p.Value["Growth"]==4),T("OneGrowthRate"));
        // Move categories, then level-up moves that grow in power.
        var old=Table(NdsSection.Moves);game.Data(NdsSection.Moves,new(2){MoveCategories=true});var moves=Table(NdsSection.Moves);
        int changed=moves.Count(m=>m.Value["Category"]!=old[m.Key]["Category"]);check(changed>60&&moves.All(m=>(m.Value["Category"]==source.StatusCategory)==(old[m.Key]["Category"]==source.StatusCategory)),T("MoveCategories")+" "+changed);
        var table=pk3DS.Core.Randomizers.TrainerMovePowerTable.Default;
        game.Data(NdsSection.Learnsets,new(3){Learnsets=NdsLearnsetMode.Random,GoodDamagingPercent=60,ExcludeBrokenMoves=true,OrderByPower=true,PowerCaps=table});
        int over=0,disorder=0,attacks=0,total=0;
        foreach(var set in Table(NdsSection.Learnsets).Values)
        {
            decimal last=0;
            for(int i=0;set.TryGetValue("M"+i+".Move",out int move);i++)
            {
                total++;if(NdsMovePower.Broken.Contains(move))over+=1000;if(!moves.TryGetValue(move,out var m)||!NdsMovePower.Scalable(move,m["Power"]))continue;
                attacks++;decimal power=NdsMovePower.Effective(move,m["Power"]);if(power>NdsMovePower.Cap(table,set["M"+i+".Level"]))over++;if(power<last)disorder++;last=power;
            }
        }
        check(over==0&&disorder==0&&attacks>total/2,T("LevelUpPower")+$" {attacks} ataques de {total}; {over} por encima, {disorder} fuera de orden");
        // The machines of Black, White and White 2 are in the DSi ARM9, which is never changed.
        if(g4)
        {
        game.Data(NdsSection.MoveLists,new(4){RandomTmMoves=true,GoodMachinePercent=100,ExcludeBrokenMoves=true});
        check(game.Read(NdsSection.MoveLists).Where(c=>c.Entry==0).Count(c=>moves.TryGetValue(c.Value,out var m)&&NdsMovePower.Good(c.Value,m["Power"],m["Accuracy"]))>=80,T("GoodMachines"));
        }
        // Evolutions.
        var original=Next(game.Read(NdsSection.Evolutions));
        foreach(uint seed in new uint[]{5,6,7})
        {
            game.Data(NdsSection.Evolutions,new(seed){RandomEvolutions=true,EvolutionSameType=true,EvolutionThreeStages=true,EvolutionForceGrowth=true,EvolutionForceChange=seed==5,EvolutionNoConvergence=true,EasierEvolutions=true});
            var next=Next(game.Read(NdsSection.Evolutions));int Bst(int s)=>Enumerable.Range(0,6).Sum(i=>species[s]["Stat"+i]);
            int Depth(int s,int limit=9)=>limit==0?99:next.TryGetValue(s,out var to)&&to.Length>0?1+to.Max(t=>Depth(t,limit-1)):0;
            int all=next.Sum(e=>e.Value.Length),type=next.Sum(e=>e.Value.Count(t=>Share(species,e.Key,t))),grow=next.Sum(e=>e.Value.Count(t=>Bst(t)>Bst(e.Key))),targets=next.SelectMany(e=>e.Value).Distinct().Count();
            check(next.Keys.All(s=>Depth(s)<=2)&&all>=original.Sum(e=>e.Value.Length)&&type>=all*9/10&&grow>=all*9/10&&targets>=all*9/10,T("LimitedEvolutions"+seed)+$" {all}: {type} con su tipo, {grow} más fuertes, {targets} destinos");
            if(seed==5)check(next.All(e=>!e.Value.Any(t=>original[e.Key].Contains(t))),T("EvolutionsChange"));
        }
        check(game.Read(NdsSection.Evolutions).Where(c=>c.Local.EndsWith(".Method")).All(c=>!(source.EvolutionMethods[c.Value] is "Nivel en campo magnético" or "Belleza" or "Con Pokémon en el equipo" or "Nivel junto a Roca Musgo" or "Nivel junto a Roca Hielo")),T("EasierEvolutions"));
        // Species: starters, wild, teams.
        var o=new Gen5RandomizerOptions(8){Wild=Gen5SpeciesMode.Random,CatchEmAll=true};game.Species(o);
        int wild=game.Read(NdsSection.Encounters).Where(c=>c.Kind==NdsValueKind.Species&&c.Value>0).Select(c=>c.Value).Distinct().Count();check(wild==max,T("CatchEmAll")+$" {wild} de {max}");
        game.Species(o with{CatchEmAll=false,WildTypeThemes=true,Seed=9});game.Species(o with{Wild=Gen5SpeciesMode.Keep,Starters=Gen5StarterMode.Random,StarterTypes=Gen5StarterTypes.GrassFireWater,StarterMaxBst=400,Seed=10});
        int[] starters=[..(g4?game.D4.Starters():game.D5.Starters())],wanted=g4?[12,10,11]:[11,9,10];
        check(Enumerable.Range(0,3).All(i=>species[starters[i]]["Type1"]==wanted[i]||species[starters[i]]["Type2"]==wanted[i]),T("StarterTypes")+" "+string.Join(", ",starters.Select(s=>source.SpeciesNames[s])));
        var first=game.Trainers();
        game.Species(new(11){Trainers=Gen5SpeciesMode.SimilarBst,RivalKeepsStarter=true,NoRepeatedTrainerSpecies=true,EliteUnique=2,TypeThemedTrainers=true,ThemeOnlyImportant=true,NoEarlyWonderGuard=true});
        var now=game.Trainers();int[] before3=[..(g4?game.D4.OriginalStarters():game.D5.OriginalStarters())];
        // Every place where a rival had one of the three first starters has the new one now.
        var rivals=first.Where(t=>NdsTrainerTools.Kind(t.ClassName,t.Name).Contains("Rivales")).ToArray();int kept=0,places=0;
        foreach(var t in rivals)for(int i=0;i<t.Team.Count;i++)if(Array.IndexOf(before3,t.Team[i].Species) is >=0 and var at){places++;if(now.First(x=>x.Id==t.Id).Team[i].Species==starters[at])kept++;}
        check(places>0&&kept==places,T("RivalKeepsStarter")+$" {kept} de {places}");
        check(now.All(t=>t.Team.Select(p=>p.Species).Distinct().Count()==t.Team.Count||rivals.Any(r=>r.Id==t.Id)),T("TeamsWithoutRepeats"));
        // Power by level on the final teams, extra members and one item for the strongest.
        game.Trainers(new(12){MovePower=table,GuaranteeOffensive=true,ExtraBoss=1,ExtraNormal=1,Items=NdsTrainerItemMode.Random,ConsumableItems=true,ItemOnlyForAce=true,Moves=NdsTrainerMoveMode.Random});
        var final=game.Trainers();int strong=0,none=0,items=0;
        foreach(var t in final.Where(t=>t.Team.Count>0))
        {
            if(t.Team.Count(p=>p.HeldItem>0)>1)items++;
            foreach(var p in t.Team)
            {
                var own=p.Moves.Where(m=>m>0).ToArray();if(own.Length==0||own.All(m=>moves[m]["Category"]==source.StatusCategory))none++;
                strong+=own.Count(m=>NdsMovePower.Scalable(m,moves[m]["Power"])&&NdsMovePower.Effective(m,moves[m]["Power"])>NdsMovePower.Cap(table,p.Level));
            }
        }
        check(strong==0&&none==0&&items==0,T("TrainerPower")+$" {strong} por encima, {none} sin ataques, {items} con más de un objeto");
        check(first.Where(t=>t.Team.Count is >0 and <6).All(t=>NdsTrainerTools.Kind(t.ClassName,t.Name) is var k&&final.First(x=>x.Id==t.Id).Team.Count==t.Team.Count+(k=="Normal"||k.StartsWith("Jefes")?1:0)),T("ExtraMembers"));
        // Items and gifts.
        game.Species(new(13){FieldItems=Gen5ItemMode.Even,Shops=Gen5ItemMode.Random,BanBadItems=true,BanOverpoweredShopItems=true,BanLuckyEgg=true,ShopEvolutionItems=true,ShopBattleItems=true});
        var shop=game.Read(NdsSection.Shops).Select(c=>c.Value).ToHashSet();check(EvolutionItems.All(shop.Contains)&&Enumerable.Range(55,8).All(shop.Contains),T("ShopItems"));
        var statics=Table(NdsSection.Statics);game.Data(NdsSection.Statics,new(14){StaticLevelPercent=20});var raised=Table(NdsSection.Statics);
        check(statics.Count>0&&statics.Where(s=>s.Value.ContainsKey("Level")).All(s=>raised[s.Key]["Level"]==Math.Clamp((int)Math.Round(s.Value["Level"]*1.2),1,100)&&raised[s.Key]["Species"]==s.Value["Species"]),T("StaticLevels")+" "+statics.Count);
        var trades=Table(NdsSection.Trades);game.Data(NdsSection.Trades,new(15){TradeItems=true,TradeIvs=true});var traded=Table(NdsSection.Trades);
        check(trades.Count>0&&traded.All(t=>t.Value.ContainsKey("Iv5"))&&traded.Any(t=>t.Value["Iv0"]!=trades[t.Key]["Iv0"]),T("Trades")+" "+string.Join(" ",trades.Values.Select(t=>string.Join("/",Enumerable.Range(0,6).Select(i=>t.GetValueOrDefault("Iv"+i,-1))))));
        game.Data(NdsSection.Evolutions,new(16){EvolveEveryLevel=true});var every=Table(NdsSection.Evolutions);
        check(every.Where(e=>e.Key>0&&e.Key<=max).All(e=>e.Value["E0.Method"]==4&&e.Value["E0.Param"]==1&&e.Value["E0.Species"]!=e.Key&&e.Value.GetValueOrDefault("E1.Method")==0),T("EvolveEveryLevel"));
    }
    private static bool Share(Dictionary<int,Dictionary<string,int>> species,int a,int b)=>new[]{"Type1","Type2"}.Any(x=>new[]{"Type1","Type2"}.Any(y=>species[a][x]==species[b][y]));
    private static Dictionary<int,int[]> Next(IReadOnlyList<NdsCell> cells)=>Gen5Randomizer.EvolutionTargets(cells);
    private static string Hash(string path){using var f=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(f));}
}
