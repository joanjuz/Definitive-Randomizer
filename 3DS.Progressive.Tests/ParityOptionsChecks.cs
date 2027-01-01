using System.IO;
using pk3DS.Core;
using pk3DS.Core.BDSP;
using pk3DS.Core.NDS;
using pk3DS.Core.NX;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Nds;
using ThreeDS.Progressive.Services.Switch;

/// <summary>The options that DS had and 3DS and Sword/Shield did not: move numbers, starters and evolutions. On real games nothing is written.</summary>
internal static class ParityOptionsChecks
{
    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        // Species = type; two types for the even ones.
        IReadOnlyList<int> Types(int s)=>s%2==0?[s%18,(s+1)%18]:[s%18,s%18];int Bst(int s)=>200+s;int[] all=[..Enumerable.Range(1,180)];
        int[] Trio(StarterRules rules,int seed){var random=new Random(seed);var picker=new StarterRules.Picker(rules,Types,Bst);return [..Enumerable.Range(0,3).Select(i=>picker.Pick(0,i,all,random.Next))];}
        for(int seed=0;seed<40;seed++)
        {
            int[] a=Trio(new(1),seed),b=Trio(new(2),seed),c=Trio(new(3),seed),d=Trio(new(0,true,250,300),seed);
            check(Types(a[0]).Contains(11)&&Types(a[1]).Contains(9)&&Types(a[2]).Contains(10)&&b.Select(s=>Types(s)[0]).Distinct().Count()==3&&Types(c[0]).Intersect(Types(c[1])).Intersect(Types(c[2])).Any()&&
                d.All(s=>s%2==1&&Bst(s) is >=250 and <=300)&&new[]{a,b,c,d}.All(t=>t.Distinct().Count()==3),"Starters_EveryRule_"+seed);
        }
        reject(()=>Trio(new(0,false,900),1),"Starters_WithoutThreeSpeciesItSaysSo");
        check(!new StarterRules().Active&&new StarterRules(0,false,0,1).Active,"Starters_OffByDefault");
        // Evolutions: 1→2→3, 4→5, 6→7 and 8.
        var original=new Dictionary<int,HashSet<int>>{[1]=[2],[2]=[3],[4]=[5],[6]=[7]};
        for(int seed=0;seed<40;seed++)
        {
            var random=new Random(seed);var plan=new EvolutionLimits.Planner(new(true,true,true,true),original,Enumerable.Range(1,60),Bst,_=>true);var made=new Dictionary<int,int>();
            foreach(int from in original.Keys)made[from]=plan.Next(from,original[from].Single(),_=>true,[],random.Next);
            int Length(int s){int n=0;while(made.TryGetValue(s,out int next)&&n<9){s=next;n++;}return n;}
            check(made.All(m=>m.Value>m.Key&&!original[m.Key].Contains(m.Value))&&made.Values.Distinct().Count()==4&&made.Keys.All(s=>Length(s)<=2),"Evolutions_EveryLimit_"+seed);
        }
        EvolutionSlot S(int method,int to,int argument=0,int level=0)=>new(){Method=method,Argument=argument,Level=level,Species=to};
        EvolutionSlot[] Easy(EasierEvolutions rules,params EvolutionSlot[] slots){rules.Apply(slots,849);return slots;}
        check(Easy(new(20),S(1,9))[0] is {Method:4,Level:20}&&Easy(new(20),S(2,9))[0] is {Method:32,Level:20},"Evolutions_FriendshipByLevel");
        var eevee=Easy(new(20,35),S(8,1,83),S(2,2),S(3,3),S(26,4),S(27,5),S(29,6,17));
        check(eevee[1] is {Method:32,Level:20}&&eevee[2] is {Method:33,Level:20}&&eevee[3] is {Method:8,Argument:85}&&eevee[4] is {Method:8,Argument:849}&&eevee[5].Method==29,"Evolutions_EeveeKeepsEveryOneReachable");
        check(Easy(new(0,35),S(16,9,170),S(6,9,5))[0] is {Method:4,Level:35,Argument:0}&&Easy(new(0,35),S(28,9,0,30))[0] is {Method:4,Level:30},"Evolutions_PlacesByLevelKeepTheirOwn");
        check(Easy(new(Time:true),S(2,9))[0].Method==1&&Easy(new(Time:true),S(2,8),S(3,9)).Select(s=>s.Method).SequenceEqual([2,3])&&Easy(new(Time:true),S(32,9,0,39))[0] is {Method:4,Level:39}&&Easy(new(Time:true),S(20,9,326))[0] is {Method:4,Level:35,Argument:0},"Evolutions_NoTimeOfDayUnlessItChooses");
        check(Easy(new(MaxLevel:30),S(4,9,0,55),S(4,9,0,16),S(8,9,80)).Select(s=>s.Level).SequenceEqual([30,16,0]),"Evolutions_MaximumLevel");
        check(EvolutionInheritance.Order([(2,3),(1,2),(5,3),(7,7)]).SequenceEqual([(1,2),(2,3)]),"Inheritance_PreEvolutionsFirst");
        check(EvolutionInheritance.Order([(1,2),(2,1),(2,3)]) is {Count:2} cycle&&cycle.Contains((2,3)),"Inheritance_ACycleEnds");
        // Type charts of the newer games: values, cells one by one and back.
        {
            byte[] values=BdspTypeChart.Original;var chart=NdsTypeChart.FromValues(values);
            check(chart.ToValues().SequenceEqual(values)&&chart.Types.Count==18&&chart.Effect[7,0]==0&&chart.Effect[17,15]==200&&values.Count(v=>v==0)==8,"TypeChart_ValuesRoundTrip");
            var cells=chart.WithCells("0:7:100,17:15:0");check(chart.CellsTo(cells)=="0:7:100,17:15:0"&&chart.CellsTo(chart) is null&&chart.WithCells(null)==chart&&cells.ToValues().Zip(values).Count(x=>x.First!=x.Second)==2,"TypeChart_CellsOneByOne");
            foreach(string bad in new[]{"0:18:100","0:1:25","0:1","a:1:100","0:1:100,"})reject(()=>chart.WithCells(bad),"TypeChart_Refuses_"+bad);
            foreach(var mode in new[]{NdsTypeChartMode.Random,NdsTypeChartMode.Balanced,NdsTypeChartMode.KeepIdentities})
            {
                var made=chart.With(mode,5);check(made.ToValues().Order().SequenceEqual(values.Order())&&!made.ToValues().SequenceEqual(values)&&made.ToValues().SequenceEqual(chart.With(mode,5).ToValues())&&!made.ToValues().SequenceEqual(chart.With(mode,6).ToValues()),"TypeChart_18Types_"+mode);
            }
            check(System.Text.Json.JsonSerializer.Serialize(new NdsTweakOptions())==System.Text.Json.JsonSerializer.Serialize(new NdsTweakOptions{ChartCells=null})&&!System.Text.Json.JsonSerializer.Serialize(new NdsTweakOptions()).Contains("Chart"),"TypeChart_RecordedOnlyWhenUsed");
        }
        // Shops: what the draw left out takes the place of something else.
        for(int seed=0;seed<30;seed++)
        {
            var random=new Random(seed);var drawn=Enumerable.Range(0,40).Select(_=>random.Next(75,115)).ToArray();var wanted=GuaranteedShopItems.List(3,7);var next=(int[])drawn.Clone();
            foreach(var (at,item) in GuaranteedShopItems.Place(drawn,[55,56],wanted,random.Next))next[at]=item;
            check(wanted.Except([55,56]).All(next.Contains)&&wanted.Length==wanted.Distinct().Count()&&!next.Contains(55),"Shops_GuaranteedItems_"+seed);
        }
        reject(()=>GuaranteedShopItems.Place([1,2,3],[],GuaranteedShopItems.List(2,6),n=>0),"Shops_TooFewPlaces");
        // A team: 1→2→3 is the grass starter.
        for(int seed=0;seed<30;seed++)
        {
            var random=new Random(seed);var wild=new HashSet<int>{5,20,40,60,80,100,120,140,160};var rules=new TrainerTeamRules(new(true,true,true,true),"ORAS",s=>(Types(s)[0],Types(s)[1]),wild,[1,10,30],[(1,2),(2,3),(20,21)],random.Next);
            rules.Start(527);var team=Enumerable.Range(0,4).Select(i=>rules.Starter(527,i,4,false)??rules.Fit(1+random.Next(180),-1,()=>1+random.Next(180),()=>all,Bst)).ToArray();
            check(team[3]==3&&team.Take(3).All(s=>wild.Contains(s)||s==21)&&team.Distinct().Count()==4&&rules.Starter(289,2,3,true)==3&&rules.Starter(289,2,3,false)==2&&rules.Starter(290,2,2,false) is null&&rules.Starter(290,1,2,false)==10&&rules.Starter(50,0,1,false) is null,"Teams_EveryRule_"+seed);
        }
        // Recipes of before.
        var groups=new[]{new EditorGroup("x",[new("A","A",1,0,1),new("StarterTypes","B",0,0,3),new("Starters.StarterMinBst","C",0,0,800)])};
        EditorValues.Validate(groups,new Dictionary<string,int>{["A"]=1});reject(()=>EditorValues.Validate(groups,new Dictionary<string,int>{["StarterTypes"]=1}),"LaterOptions_OnlyTheNewOnesMayBeMissing");
        reject(()=>EditorValues.Validate(groups,new Dictionary<string,int>{["A"]=1,["StarterTypes"]=4}),"LaterOptions_StillHaveARange");
        check(HistoryCapture.Options(new Dictionary<string,int>{["A"]=0,["StarterTypes"]=0,["Starters.StarterMinBst"]=300}).Select(p=>p.Key).SequenceEqual(["A","Starters.StarterMinBst"]),"LaterOptions_AreRecordedOnlyWhenUsed");
        CodeMechanicsChecks.Run(check,reject);
        string plain=System.Text.Json.JsonSerializer.Serialize(new SwordShieldDataOptions(1){Evolution=new(),Event=new()});
        check(!new[]{"RandomPower","RandomPp","Limits","NoTime","MaxLevel","\"Starters\""}.Any(plain.Contains),"LaterOptions_SwordShieldRecipesSayNothingOfThem");
        check(!System.Text.Json.JsonSerializer.Serialize(new BatchSettings()).Contains("MovePower"),"LaterOptions_MoveSettingsSayNothingOfThem");
    }

    internal static void Real(string path,Action<bool,string> check)
    {
        if(path.EndsWith(".nds",StringComparison.OrdinalIgnoreCase)){Ds(path,check);return;}
        if(Directory.Exists(Path.Combine(path,"romfs","bin","pml"))){Switch(path,check);return;}
        var session=GameProjectSession.Open(path,false);string game=session.GameName+": ";var config=session.GameConfiguration;bool gen7=session.Generation==7;
        // Moves.
        var moves=new GameMoveService(session);int[] every=[..moves.Entries.Select(e=>e.Id)];
        BatchPreview Moves(BatchSettings s)=>moves.PreviewMoves(BatchAction.MoveRandomize,s with{Seed=5},every);
        var numbers=Moves(new(){MovePower=true,MoveAccuracy=true,MovePp=true});
        pk3DS.Core.Structures.Move[] Read(BatchPreview p)=>[..p.CopyRecords().Select(r=>gen7?(pk3DS.Core.Structures.Move)new pk3DS.Core.Structures.Move7(r):new pk3DS.Core.Structures.Move6(r))];
        var before=config.Moves;var after=Read(numbers);
        check(every.Where(i=>before[i].Power>1&&i is not (165 or 174)).All(i=>after[i].Power is >=20 and <=150&&after[i].Power%5==0)&&every.Where(i=>before[i].Power<=1).All(i=>after[i].Power==before[i].Power)&&
            every.Where(i=>before[i].Accuracy is >0 and <=100&&i is not (165 or 174)).All(i=>after[i].Accuracy is >=50 and <=100)&&every.Where(i=>before[i].Accuracy is 0 or >100).All(i=>after[i].Accuracy==before[i].Accuracy)&&
            every.Where(i=>i is not (165 or 174)).All(i=>after[i].PP is >=5 and <=40)&&every.All(i=>after[i].Type==before[i].Type&&after[i].Category==before[i].Category),game+"move power, accuracy and PP in their ranges, nothing else changes");
        int values=every.Sum(i=>(after[i].Power!=before[i].Power?1:0)+(after[i].Accuracy!=before[i].Accuracy?1:0)+(after[i].PP!=before[i].PP?1:0));check(values>1000,$"{game}{values} values change in {numbers.Changes.Count} moves");
        // Evolutions that inherit.
        {
            int[] ids=[..session.Entries.Select(e=>e.Index)];var settings=new BatchSettings{Seed=8,Types=true,Abilities=true};
            pk3DS.Core.Structures.PersonalInfo.PersonalInfo[] Rows(BatchPreview p)=>new pk3DS.Core.Structures.PersonalInfo.PersonalTable(p.CopyRecords()[^1],config.Version).Table;
            var own=Rows(session.PreviewPersonal(BatchAction.PersonalRandomize,settings,ids));var preview=session.PreviewPersonal(BatchAction.PersonalRandomize,settings with{FollowEvolutions=true},ids);var passed=Rows(preview);
            var edges=GameTmCompatibilityService.EvolutionEdges(own,config.Evolutions,config.MaxSpeciesID);var family=EvolutionInheritance.Order(edges);var evolved=family.Select(p=>p.Child).ToHashSet();
            check(family.Count>350&&family.All(p=>passed[p.Child].Types.SequenceEqual(passed[p.Parent].Types)&&passed[p.Child].Abilities.SequenceEqual(passed[p.Parent].Abilities)),$"{game}{family.Count} evolved Pokémon take the types and abilities of the one before");
            check(ids.Where(i=>!evolved.Contains(i)).All(i=>passed[i].Types.SequenceEqual(own[i].Types)&&passed[i].Abilities.SequenceEqual(own[i].Abilities))&&ids.All(i=>passed[i].Stats.SequenceEqual(own[i].Stats)),game+"the rest get what they got without the option");
            var types=Rows(session.PreviewPersonal(BatchAction.PersonalRandomize,settings with{Abilities=false,FollowEvolutions=true},ids));check(ids.All(i=>types[i].Abilities.SequenceEqual(config.Personal[i].Abilities)),game+"with only random types the abilities stay");
            check(preview.Capture!.Config["FollowEvolutions"]?.GetValue<bool>()==true&&session.PreviewPersonal(BatchAction.PersonalRandomize,settings,ids).Capture!.Config["FollowEvolutions"] is null,game+"inheriting is recorded only when used");
        }
        // Starters.
        IProjectEditor statics=gen7?new GameStaticEncounterService(session):new GameStaticEncounter6Service(session);
        int[] starters=[..statics.Entries.Where(e=>gen7?((GameStaticEncounterService)statics).SectionOf(e.Id)=="Regalos"&&e.Number<3:e.Name.StartsWith("Inicial",StringComparison.Ordinal)).Select(e=>e.Id)];
        Dictionary<string,int> Off(IProjectEditor e)=>EditorValues.Flatten(e.RandomOptions);
        Dictionary<string,int> With(IProjectEditor e,params (string,int)[] set){var o=Off(e);foreach(var (k,v) in set)o[k]=v;return o;}
        Dictionary<int,Dictionary<string,int>> After(IProjectEditor e,EditorProposal p,int[] ids)
        {
            var fields=ids.ToDictionary(i=>i,i=>e.Read(i).SelectMany(g=>g.Fields).ToDictionary(f=>f.Key));var made=fields.ToDictionary(r=>r.Key,r=>r.Value.ToDictionary(f=>f.Key,f=>f.Value.Value));
            foreach(var c in p.Changes.Where(c=>c.Key is not null&&fields.ContainsKey(c.Id)))made[c.Id][c.Key!]=fields[c.Id][c.Key!].Choices?.FirstOrDefault(x=>x.Display==c.After)?.Id??int.Parse(c.After);
            return made;
        }
        int[] all=[..statics.Entries.Select(e=>e.Id)];int[] Types(int s)=>config.Personal[s].Types;int Bst(int s)=>config.Personal[s].BST;
        int[][] Trios(params (string,int)[] set)=>[..After(statics,statics.Preview(With(statics,set),all),starters).OrderBy(r=>Array.IndexOf(starters,r.Key)).Select(r=>r.Value["Species"]).Chunk(3)];
        for(int i=0;i<4;i++)
        {
            int[][] kinds=Trios(("StarterTypes",1)),apart=Trios(("StarterTypes",2)),same=Trios(("StarterTypes",3)),strength=Trios(("StarterSingleType",1),("StarterMinBst",300),("StarterMaxBst",420));
            check(starters.Length==(gen7?3:session.GameConfiguration.ORAS?12:6)&&kinds.All(t=>Types(t[0]).Contains(11)&&Types(t[1]).Contains(9)&&Types(t[2]).Contains(10))&&apart.All(t=>t.Select(s=>Types(s)[0]).Distinct().Count()==3)&&
                same.All(t=>Types(t[0]).Intersect(Types(t[1])).Intersect(Types(t[2])).Any())&&strength.SelectMany(t=>t).All(s=>Types(s).Distinct().Count()==1&&Bst(s) is >=300 and <=420)&&kinds.Concat(apart).Concat(same).Concat(strength).All(t=>t.Distinct().Count()==3),
                $"{game}the {starters.Length} starters follow every rule ({string.Join(" ",kinds[0])}; {string.Join(" ",same[0])})");
        }
        // Evolutions.
        var evolution=new GameEvolutionService(session);int[] rows=[..evolution.Entries.Select(e=>e.Id)];int Row(int id)=>config.Personal.GetRowSpecies(id,config.MaxSpeciesID);
        (int Id,int From,int To,int Method,int Level)[] Links(Dictionary<int,Dictionary<string,int>> r)=>[..r.SelectMany(p=>Enumerable.Range(0,8).Where(i=>p.Value[$"E{i}.Method"]!=0).Select(i=>(p.Key,Row(p.Key),p.Value[$"E{i}.Species"],p.Value[$"E{i}.Method"],gen7?p.Value[$"E{i}.Level"]:p.Value[$"E{i}.Method"] is 4 or >=9 and <=15 or 23 or 24 or 28 or >=30 and <=34?p.Value[$"E{i}.Argument"]:0)))];
        var old=Links(rows.ToDictionary(i=>i,i=>EditorValues.Flatten(evolution.Read(i))));
        (int Id,int From,int To,int Method,int Level)[] Made(params (string,int)[] set)=>Links(After(evolution,evolution.Preview(With(evolution,set),rows),rows));
        int Chain((int Id,int From,int To,int Method,int Level)[] links){var to=links.ToLookup(l=>l.From,l=>l.To);int Deep(int s,int n)=>n>20?n:to[s].Select(t=>Deep(t,n+1)).DefaultIfEmpty(n).Max();return links.Max(l=>Deep(l.From,0));}
        foreach(int operation in new[]{0,1})
        {
            var free=Made(("Operation",operation));var limited=Made(("Operation",operation),("EvoThreeStages",1),("EvoNewTarget",1),("EvoStronger",1),("EvoOneOrigin",1),("OriginalBST",1),("Legends",0));
            var known=old.ToLookup(l=>l.From,l=>l.To);int shared=limited.Select(l=>(l.From,l.To)).Distinct().GroupBy(l=>l.To).Count(g=>g.Count()>1),weaker=limited.Count(l=>Bst(l.To)<=Bst(l.From));
            check(free.Length==old.Length&&limited.Length==old.Length&&Chain(limited)<=2&&Chain(free)>2&&limited.All(l=>!known[l.From].Contains(l.To)&&l.To!=l.From)&&weaker<=limited.Length/50&&shared<=limited.Length/50,
                $"{game}evolutions with limits ({operation}): {Chain(limited)} in a row at most ({Chain(free)} without them), {weaker} weaker, {shared} shared");
        }
        var easy=Made(("Operation",0),("Species",0),("EvoFriendship",22),("EvoSpecial",35),("EvoTime",1),("EvoMaxLevel",40));
        check(easy.Length==old.Length&&easy.Zip(old).All(p=>p.First.To==p.Second.To)&&!easy.Any(l=>l.Level>40)&&!easy.Any(l=>l.Method is 1 or 16 or 19 or 20 or 22 or 25 or 26 or 27 or 28 or 30 or 31 or 39)&&easy.Count(l=>l.Method is 2 or 3)==0,
            $"{game}easier evolutions: nothing by friendship, place, partner or beauty and none above level 40 ({easy.Zip(old).Count(p=>p.First!=p.Second)} change; by day or night: {easy.Count(l=>l.Method is 32 or 33)})");
        var trade=Made(("Operation",3),("EvoMaxLevel",30));check(!trade.Any(l=>l.Method is 5 or 6 or 7||l.Level>30),game+"easier evolutions also with «Eliminar intercambios»");
        Teams(session,game,check);
        Shops(session,game,check);
        if(session.Generation==7)
        {
            var open=new GameStaticEncounterService(session).PreviewTradeAcceptAny();
            check(open.Files.Count(file=>file.Changed)==2&&open.Changes.Count>5&&open.Changes.All(c=>c.Before!=c.After),$"{game}{open.Changes.Count} trades can accept any Pokémon (code and table)");
        }
        {
            var chart=new GameTypeChartService(session);byte[] was=chart.Read();check(was.SequenceEqual(BdspTypeChart.Original),game+"the type chart is the one of every game since X/Y");
            foreach(var mode in new[]{NdsTypeChartMode.Random,NdsTypeChartMode.Balanced,NdsTypeChartMode.KeepIdentities,NdsTypeChartMode.Inverse})
            {
                byte[] made=chart.Randomize(mode,mode==NdsTypeChartMode.Inverse,RngContext.ForOperation(5,new Guid(9,2,3,4,5,6,7,8,9,10,11)));var file=chart.Preview(made,repairCro:true);
                check(made.Count(v=>v==0)==8&&file.Changes.Count>50&&chart.Drawn!.Config["Mode"]!.GetValue<string>()==mode.ToString()&&chart.PrepareValues(made)[0].Changed,$"{game}type chart {mode}: {file.Changes.Count} cells");
            }
        }
        // The recipe of before gives what it gave.
        foreach(IProjectEditor editor in new[]{statics,evolution})
        {
            var plain=Off(editor);var earlier=plain.Where(o=>!LaterOptions.Is(o.Key)).ToDictionary(o=>o.Key,o=>o.Value);var rng=RngContext.ForOperation(77,new Guid(1,2,3,4,5,6,7,8,9,10,11));
            EditorProposal P(Dictionary<string,int> o)=>editor switch{GameStaticEncounterService s=>s.PreviewRecords(o,all,rng),GameStaticEncounter6Service s=>s.Preview(o,all,rng),_=>evolution.Preview(o,rows,rng)};
            var (x,y)=(P(plain),P(earlier));check(x.Files.Zip(y.Files).All(f=>f.First.Proposed().AsSpan().SequenceEqual(f.Second.Proposed()))&&x.Capture!.Config.ToJsonString()==y.Capture!.Config.ToJsonString()&&!LaterOptions.Keys.Any(x.Capture.Config.ToJsonString().Contains),game+editor.Title+": a recipe of before gives the same and is recorded the same");
        }
    }

    internal static void Taught(string root,Action<bool,string> check)=>SwitchTaught(SwordShieldProject.Open(root),"Swsh: ",check);
    /// <summary>What the TMs, TRs and tutors of Sword and Shield teach: table, texts, executable and scripts, and what follows them.</summary>
    private static void SwitchTaught(SwordShieldProject project,string game,Action<bool,string> check)
    {
        const SwordShieldDataSection section=SwordShieldDataSection.MoveLists;var rows=project.ReadData(section);string before=project.RevisionHash;project.UndoEnabled=true;
        check(rows.Count==200&&rows.Where(c=>c.Entry==0).Select(c=>c.Value).SequenceEqual(SwordShieldMachines.Original.Machines)&&rows.Where(c=>c.Entry==1).Select(c=>c.Value).SequenceEqual(SwordShieldMachines.Original.Records),game+"the 100 TMs and 100 TRs are those of the game");
        check(project.TutorsProblem() is null&&project.TutorMoves().Count==26,game+"the tutors are found in the executable and their scripts");
        // By hand: Megapunch becomes Pound (1), and its text in every language says what Pound does.
        project.ApplyData(project.PreviewData(section,[new(rows[0].Key,1)]));int languages=project.TextGroups.Count;string Info(string l,int line)=>project.TextFiles(l).Single(f=>f.Key==l+"/common/iteminfo").Lines[line];
        check(languages>5&&project.TextGroups.All(l=>Info(l.Key,1230)==project.TextFiles(l.Key).Single(f=>f.Key==l.Key+"/common/wazainfo").Lines[1]),game+"the item of a TM describes its new move in every language");
        project.ApplyData(project.PreviewData(section,[new(rows[0].Key,rows[0].Value)]));check(!project.HasChanges,game+"the original move leaves the files as they were");project.Undo();project.Undo();
        // Drawn: none twice, and the lists that were not asked for stay.
        var drawn=project.PreviewData(section,null,new(5){MoveLists=new(true,false,100,true)}).Result;var again=project.PreviewData(section,null,new(5){MoveLists=new(true,false,100,true)}).Result;var stats=project.ReadData(SwordShieldDataSection.Moves).Where(c=>c.Field=="Potencia").ToDictionary(c=>c.Entry,c=>c.Value);
        check(drawn.Changes.Count>90&&drawn.Changes.SequenceEqual(again.Changes)&&drawn.Changes.Select(c=>c.After).Concat(rows.Where(r=>r.Entry==1).Select(r=>r.Value)).GroupBy(m=>m).All(g=>g.Count()==1)&&drawn.Changes.Count(c=>stats[c.After]<50)<12,$"{game}{drawn.Changes.Count} drawn TMs are different, leave the TRs and are good ({drawn.Changes.Count(c=>stats[c.After]<50)} of variable power)");
        project.ApplyData(project.PreviewData(section,null,new(5){MoveLists=new()}));
        int changed=project.RandomizeTutors(new(){Seed=7,GoodPercent=50});var tutors=project.TutorMoves();var machines=project.ReadData(section).Select(c=>c.Value).ToHashSet();
        check(changed>=25&&tutors.Distinct().Count()==26&&!tutors.Any(machines.Contains)&&project.CurrentFile("bin/script/amx/waza_oshie_gattai.amx") is not null,$"{game}{changed} drawn tutors, none repeated nor taught by a machine");
        // The compatibility rule follows the new moves.
        var sane=project.PreviewData(SwordShieldDataSection.Machines,null,new(1){Machines=new(Sanity:true,TutorSanity:true)}).Result.Changes;var learned=project.ReadAllLearnsets();var taught=new SwordShieldTaught([..project.ReadData(section).Where(c=>c.Entry==0).Select(c=>c.Value)],[..project.ReadData(section).Where(c=>c.Entry==1).Select(c=>c.Value)],[..tutors.Take(8)],[..tutors.Skip(8)]);
        var cells=project.ReadData(SwordShieldDataSection.Machines).ToDictionary(c=>(c.Location,c.Field));check(sane.Count>100&&sane.All(c=>cells[(c.Location,c.Field)] is var cell&&learned[cell.Entry].Any(m=>m.Move==taught.Move(cell.Field,cell.Slot))),game+"guaranteed compatibility looks at the moves taught now");
        string wrong="";try{project.ChangeTutors(new Dictionary<int,int>{[0]=tutors[1]});}catch(System.IO.InvalidDataException e){wrong=e.Message;}check(wrong.Length>0,game+"the same move is not left in two tutors of a group");
        // The recipe gives the same with its seeds.
        var recipe=project.CaptureGlobal();string made=project.RevisionHash;while(project.CanUndo)project.Undo();check(project.RevisionHash==before&&!project.HasChanges&&project.TutorHistory.Count==0,game+"undo leaves the lists as in the game");
        var replay=project.PreviewGlobal(recipe,default,true);project.ApplyGlobal(replay);check(project.RevisionHash==made&&recipe.ToJsonString().Contains("tutors.random"),game+"the recipe of the lists and the tutors gives the same");while(project.CanUndo)project.Undo();
        project.ChangeTutors(new Dictionary<int,int>{[0]=1});project.ChangeTutors(new Dictionary<int,int>{[0]=520});check(!project.HasChanges&&!project.TutorsChanged,game+"a tutor given back leaves no patch");while(project.CanUndo)project.Undo();project.UndoEnabled=false;
    }

    /// <summary>What Sword and Shield find with Pickup: read, edited, drawn and packed again.</summary>
    private static void SwitchPickup(SwordShieldProject project,string game,Action<bool,string> check)
    {
        const SwordShieldDataSection section=SwordShieldDataSection.Pickup;var rows=project.ReadData(section);var items=rows.Where(c=>c.Entry==0).ToArray();
        check(items.Length==30&&items[0].Value==17&&rows.Where(c=>c.Entry>0).GroupBy(c=>c.Entry).Count(g=>g.Count()==30&&g.Sum(c=>c.Value)==100)==10,game+"Pickup has 30 items and ten lists of percentages that add up to 100");
        string Reject(params (int Entry,int Slot,int Value)[] edits){try{project.PreviewData(section,edits.Select(e=>new SwordShieldDataEdit(rows.Single(c=>c.Entry==e.Entry&&c.Slot==e.Slot).Key,e.Value)).ToArray());return "";}catch(InvalidDataException e){return e.Message;}}
        check(Reject((1,0,29)).Contains("suman 99")&&Reject((1,0,29),(1,1,11))==""&&Reject((0,0,0))!="",game+"the percentages of a level have to add up to 100");
        foreach(int mode in new[]{1,2,3})
        {
            var made=project.PreviewData(section,null,new(77){Pickup=new(mode,true,true)}).Result;var now=items.ToDictionary(c=>c.Location,c=>c.Value);foreach(var c in made.Changes)now[c.Location]=c.After;int[] drawn=[..now.Values];
            check(made.Changes.All(c=>c.Field=="Objeto")&&(mode==1?drawn.Order().SequenceEqual(items.Select(c=>c.Value).Order()):drawn.All(i=>SwordShieldGameplay.IsAllowedItem(i)&&i!=231))&&(mode!=3||drawn.Distinct().Count()==30)&&made.Changes.Count>20,$"{game}Pickup drawn in mode {mode}");
        }
        string before=project.RevisionHash;project.UndoEnabled=true;
        project.ApplyData(project.PreviewData(section,[new(items[3].Key,1129),new(rows.Single(c=>c.Entry==10&&c.Slot==29).Key,rows.Single(c=>c.Entry==10&&c.Slot==29).Value)]));
        project.ApplyData(project.PreviewData(section,null,new(9){Pickup=new(3)}));var kinds=project.CaptureGlobal()["Actions"]!.ToJsonString();
        var encounters=project.ReadWorld(false).Count;check(project.ReadData(section).Single(c=>c.Entry==0&&c.Slot==0).Value!=17&&kinds.Contains("Pickup")&&encounters>1000,game+"Pickup goes to the recipe and the wild tables of the same file still read");
        project.Undo();check(project.ReadData(section).Single(c=>c.Entry==0&&c.Slot==3).Value==1129,game+"undo gives back the edited Pickup");project.Undo();check(project.RevisionHash==before&&!project.HasChanges,game+"undo leaves Pickup as in the game");
        check(!System.Text.Json.JsonSerializer.Serialize(new SwordShieldDataOptions(1)).Contains("Pickup"),game+"Pickup is recorded only when used");
        var editor=new SwordShieldRecordEditor(project,section);check(editor.Entries.Count==11&&editor.Read(1)[0].Name.Contains(project.ItemName(17))&&editor.Preview(EditorValues.Flatten(editor.RandomOptions),[..editor.Entries.Select(e=>e.Id)]).Changes.Count>20,game+"the Pickup page names each percentage with its item");
    }

    /// <summary>What items cost and do and what Pickup finds, on a real DS ROM.</summary>
    private static void Ds(string rom,Action<bool,string> check)
    {
        using var project=NdsProject.Open(rom,false);string game=project.Game+": ";int gen=project.Generation,scale=gen==5?10:1;
        Dictionary<string,NdsCell> Now(NdsSection s)=>project.Read(s).ToDictionary(c=>c.Key);
        check(project.SectionProblem(NdsSection.Items) is null&&project.SectionProblem(NdsSection.Pickup) is null,game+"items and Pickup can be edited");
        var items=Now(NdsSection.Items);int V(string key)=>items.TryGetValue(key,out var c)?c.Value:-1;
        // Potion, Full Heal, Ether, HP Up, Pomeg Berry, Repel, Iron Ball, Leftovers, Max Revive and Sitrus Berry.
        check((V("17:Price"),V("17:Heal"),V("27:Cure1"),V("27:Cure6"),V("38:Pp"),V("45:Effort0"),V("169:Effort0"),V("79:Steps"),V("278:Fling"),V("234:Force"),V("45:Friend0"),V("17:Friend0"),V("4:Price"))==(300,20,1,0,10,10,-10,100,130,10,5,-1,200),
            game+"the items read as the game has them "+string.Join(" ",new[]{"17:Price","17:Heal","27:Cure1","27:Cure6","38:Pp","45:Effort0","169:Effort0","79:Steps","278:Fling","234:Force","45:Friend0","17:Friend0","4:Price"}.Select(k=>k+"="+V(k))));
        check(items.Values.Select(c=>c.Entry).Distinct().Count() is >300 and <640&&items.Values.All(c=>c.EntryName.Length>0&&!c.EntryName.StartsWith("??")),$"{game}{items.Values.Select(c=>c.Entry).Distinct().Count()} items, without the key ones");
        void Edit(NdsSection s,params (string Key,int Value)[] edits)=>project.Apply(project.PreviewEdits(s,edits.ToDictionary(e=>e.Key,e=>e.Value)));
        string Reject(NdsSection s,string key,int value){try{project.PreviewEdits(s,new Dictionary<string,int>{[key]=value});return "";}catch(ArgumentException e){return e.Message;}}
        Edit(NdsSection.Items,("17:Price",1200),("17:Heal",50),("27:Cure1",0),("169:Effort0",-4),("79:Steps",250),("45:Friend0",-7));var after=Now(NdsSection.Items);
        var changed=items.Keys.Where(k=>after[k].Value!=items[k].Value).ToHashSet();check(changed.SetEquals(["17:Price","17:Heal","27:Cure1","169:Effort0","79:Steps","45:Friend0"])&&after["169:Effort0"].Value==-4&&after["45:Friend0"].Value==-7,game+"only what was edited changes: "+string.Join(" ",changed));
        check(Reject(NdsSection.Items,"4:Price",0).Contains("venta")&&(gen==4||Reject(NdsSection.Items,"4:Price",205).Contains("múltiplo")),game+"what a shop sells keeps a price");
        Edit(NdsSection.Items,[..changed.Select(k=>(k,items[k].Value))]);check(Now(NdsSection.Items).All(p=>p.Value.Value==items[p.Key].Value),game+"the original values can be written back");
        var prices=project.PreviewData("Precios",NdsSection.Items,new(6){ItemPriceLow=50,ItemPriceHigh=150}).Result;check(prices.Changes.Count>200&&prices.Changes.All(c=>c.After>0&&c.After%10==0),$"{game}{prices.Changes.Count} random prices");
        var pickup=Now(NdsSection.Pickup);check(pickup.Count==29&&pickup["0:Common0"].Value==17&&pickup["0:Common17"].Value==41&&pickup["0:Rare0"].Value==25&&pickup["0:Rare9"].Value==234,game+"Pickup has 18 common and 11 rare items");
        Edit(NdsSection.Pickup,("0:Common0",50),("0:Rare10",80));project.Apply(project.PreviewData("Recogida",NdsSection.Pickup,new(4){PickupItems=Gen5ItemMode.Random,PickupNoBad=true}));var drawn=Now(NdsSection.Pickup);
        Edit(NdsSection.Pickup,("0:Common3",1));check(drawn.Count(p=>p.Value.Value!=pickup[p.Key].Value)>20&&Now(NdsSection.Pickup)["0:Common3"].Value==1,game+"Pickup is edited, drawn and edited again");
        string folder=Path.Combine(Path.GetTempPath(),"nds-items-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        try
        {
            Edit(NdsSection.Items,("17:Price",1200));var cells=Now(NdsSection.Pickup);string made=Path.Combine(folder,"a.nds"),again=Path.Combine(folder,"b.nds");project.Export(made);var recipe=project.CaptureGlobal();
            using(var other=NdsProject.Open(rom,false)){other.ApplyGlobal(recipe,newSeeds:false);other.Export(again);}
            check(File.ReadAllBytes(made).AsSpan().SequenceEqual(File.ReadAllBytes(again)),game+"the recipe gives the same ROM");
            using var open=NdsProject.Open(made,true);check(open.Read(NdsSection.Items).Single(c=>c.Key=="17:Price").Value==1200,game+"the new ROM opens with the new price");
        }
        finally{Directory.Delete(folder,true);}
    }

    /// <summary>The counter of the Pokémon Centers of Sword and Shield by badges: every list, the prices, the recipe, the undo and the analysis.</summary>
    internal static void BadgeShop(string root,Action<bool,string> check)=>SwitchBadgeShop(SwordShieldProject.Open(root),root,"Swsh: ",check);
    private static void SwitchBadgeShop(SwordShieldProject project,string root,string game,Action<bool,string> check)
    {
        string temp=Path.Combine(Path.GetTempPath(),"swsh-badges-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try
        {
            string before=project.RevisionHash;project.UndoEnabled=true;Dictionary<string,int> Shops()=>project.ReadData(SwordShieldDataSection.Shops).ToDictionary(c=>c.Key,c=>c.Value);int Price(int id)=>project.ReadData(SwordShieldDataSection.Items).First(c=>c.Entry==id&&c.Field=="Precio").Value;
            var first=Shops();int normal=project.ReadData(SwordShieldDataSection.Shops).Max(c=>c.Entry)-1;int[][] Stages()=>[..Enumerable.Range(0,9).Select(s=>project.ReadData(SwordShieldDataSection.Shops).Where(c=>c.Entry==normal&&c.Slot/10000==s).Select(c=>c.Value).ToArray())];var was=Stages();
            check(project.SoldByBadges() is null&&Price(1231)==20,game+"nothing is sold by badges at first");
            void Is(string wanted)
            {
                project.SellByBadges(wanted);int[] badges=SwordShieldBadgeShop.Parse(wanted);var now=Stages();
                check(project.SoldByBadges()==wanted&&Enumerable.Range(0,9).All(s=>now[s].SequenceEqual(was[s].Concat(SwordShieldBadgeShop.Groups.Zip(badges).Where(g=>g.Second>=0&&s>=g.Second).SelectMany(g=>g.First.Items)))||now[s].Order().SequenceEqual(was[s].Concat(SwordShieldBadgeShop.Groups.Zip(badges).Where(g=>g.Second>=0&&s>=g.Second).SelectMany(g=>g.First.Items)).Order())),game+"the counter sells by badges "+wanted);
                var all=Shops();check(first.All(p=>all[p.Key]==p.Value)&&Price(1231)==(badges[^1]<0?20:3000)&&Price(1251)==Price(1231)&&Price(80)==3000,game+"the other products and prices stay "+wanted);
            }
            Is("2,4,5,5,6");Is("0,8,-1,3,-1");Is("8,8,8,8,8");Is("0,0,0,0,0");Is("2,4,5,5,6");
            int undone=0;foreach(string bad in new[]{"1,2,3","9,0,0,0,0","a,0,0,0,0"})try{project.SellByBadges(bad);}catch(ArgumentException){undone++;}check(undone==3,game+"wrong badges are refused");
            var recipe=project.CaptureGlobal();var profile=SwitchProfiles.FromRecipe(recipe,"p",DateTime.UtcNow);check(profile.Operations.Count()==5&&profile.Operations.All(o=>o.Title=="Tienda por medallas"&&o.Config.ToJsonString().Contains("BadgeShop")),game+"the shop goes to the recipe and to Profile V2");
            project.Export(Path.Combine(temp,"mod"),SwitchModLayout.Ryujinx);byte[] file=File.ReadAllBytes(Path.Combine(temp,"mod/romfs",SwordShieldDataEditor.ShopPath));check(SwordShieldBadgeShop.Read(file)=="2,4,5,5,6"&&file.Length<20000,game+"the mod has the shops");
            var other=SwordShieldProject.Open(root);other.ApplyGlobal(other.PreviewGlobal(SwitchProfiles.ToRecipe(profile,other.Identity,77)));other.Export(Path.Combine(temp,"again"),SwitchModLayout.Ryujinx);
            check(File.ReadAllBytes(Path.Combine(temp,"again/romfs",SwordShieldDataEditor.ShopPath)).AsSpan().SequenceEqual(file),game+"the profile gives the same shops");
            project.ApplyData(project.PreviewData(SwordShieldDataSection.Shops,null,new(4){Shops=new()}));check(project.SoldByBadges() is null&&Stages()[8].Length==was[8].Length+SwordShieldBadgeShop.Groups.Sum(g=>g.Items.Count),game+"random shops draw the added products too");
            for(int i=0;i<6;i++)project.Undo();check(!project.HasChanges&&project.RevisionHash==before&&project.SoldByBadges() is null,game+"undo takes the badge shop away");project.UndoEnabled=false;
            project.SellByBadges("2,-1,-1,-1,-1");project.SellByBadges("-1,-1,-1,-1,-1");check(project.SoldByBadges() is null&&Stages().Zip(was).All(p=>p.First.SequenceEqual(p.Second)),game+"nothing is sold by badges again");project.Reset();
        }
        finally{Directory.Delete(temp,true);}
    }

    private static void SwitchChart(SwordShieldProject project,string root,string game,Action<bool,string> check)
    {
        byte[] main=File.ReadAllBytes(Path.Combine(root,"exefs/main"));check(SwordShieldTypeChart.Read(main).SequenceEqual(BdspTypeChart.Original),game+"the type chart is in the constants of the program");
        string temp=Path.Combine(Path.GetTempPath(),"swsh-chart-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
        try
        {
            string before=project.RevisionHash;bool clean=!project.HasChanges;project.UndoEnabled=true;
            project.ChangeTypeChart(new(){Mode=NdsTypeChartMode.Random,Seed=5});byte[] now=project.TypeChart().ToValues();
            project.ChangeTypeChart(new(){Cells="0:0:200,1:1:0"});byte[] cells=project.TypeChart().ToValues();
            check(clean&&project.HasChanges&&project.RevisionHash!=before&&now.SequenceEqual(NdsTypeChart.FromValues(BdspTypeChart.Original).With(NdsTypeChartMode.Random,5).ToValues())&&cells[0]==8&&cells[19]==0&&cells.Skip(20).SequenceEqual(now.Skip(20)),game+"a random type chart and two cells over it");
            project.Export(Path.Combine(temp,"mod"),SwitchModLayout.Ryujinx);byte[] ips=File.ReadAllBytes(Path.Combine(temp,"mod/exefs",SwordShieldExeFs.FileName(project.Identity.TitleId)));
            byte[] constants=SwordSurpriseMod.ReadSegment(main,1);int at=(int)System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(ips.AsSpan(5))-0x100-BitConverter.ToInt32(main,0x24);
            check(ips.Length==5+6+324+4&&constants.AsSpan(at,324).SequenceEqual(BdspTypeChart.Original)&&ips.AsSpan(11,324).SequenceEqual(cells),game+"the patch covers exactly the chart");
            var recipe=project.CaptureGlobal();var profile=SwitchProfiles.FromRecipe(recipe,"p",DateTime.UtcNow);
            check(profile.Operations.Count(o=>o.Type=="nx.runtime.type-chart"&&o.Config.ToJsonString().Contains("Seed"))==2,game+"the type chart goes to the recipe and to Profile V2");
            project.Undo();project.Undo();check(!project.HasChanges&&project.RevisionHash==before&&project.TypeChart().ToValues().SequenceEqual(BdspTypeChart.Original),game+"undo takes the type chart away");
            project.ChangeTypeChart(new(){Mode=NdsTypeChartMode.Inverse});project.ChangeTypeChart(new(){Cells=project.TypeChart().CellsTo(NdsTypeChart.FromValues(BdspTypeChart.Original))});check(!project.TypeChartChanged&&project.RevisionHash==before,game+"back to the original values there is no patch");project.Reset();project.UndoEnabled=false;
        }
        finally{Directory.Delete(temp,true);}
    }

    private static void Shops(GameProjectSession session,string game,Action<bool,string> check)
    {
        var rng=RngContext.ForOperation(91,new Guid(2,2,3,4,5,6,7,8,9,10,11));var priced=ItemPrices.Buyable(session.GameConfiguration);int[] wanted=[..GuaranteedShopItems.List(3,session.Generation).Where(priced)];
        for(int special=0;special<2;special++)
        {
            int[] free,sure;string without,with;
            if(session.Generation==6)
            {
                var e=new GameMart6Service(session);(int[] Items,EditorProposal P) Made(int guaranteed,bool draft)
                {
                    var o=EditorValues.Flatten(e.RandomOptions);o["Operation"]=0;o["SpecialOnly"]=special;o["KeepX"]=1;o["UseChecks"]=draft?1:0;o["Randomize"]=1;if(guaranteed==0)o.Remove("Guaranteed");else o["Guaranteed"]=guaranteed;
                    var p=e.Preview(o,[..e.Entries.Select(x=>x.Id)],rng);var items=e.ReadAllItems();foreach(var c in p.Changes){int slot=int.Parse(c.Field.Split(' ').Last())-1;items[c.Id-1][slot]=int.Parse(new string([..c.After.TakeWhile(char.IsDigit)]));}return ([..items.SelectMany(x=>x)],p);
                }
                var draft=Made(3,true);check(wanted.All(draft.Items.Contains)&&draft.P.Capture!.Config["Options"]!["Guaranteed"]!.GetValue<int>()==3,$"{game}shops with the combined presets sell every guaranteed item (special {special})");
                var a=Made(0,false);var b=Made(3,false);(free,sure)=(a.Items,b.Items);without=a.P.Capture!.Config.ToJsonString();with=b.P.Capture!.Config.ToJsonString();
            }
            else
            {
                (int[] Items,string Config) Made(int guaranteed){var e=new GameMartService(session);using var mode=CroPreventiveIntegrity.Use(CroIntegrityMode.Legacy);var p=NativeGen7MartBridge.Prepare(e,new(RandomRegular:true,SpecialsOnly:special==1,Guaranteed:guaranteed),rng);return ([..e.RegularShops.SelectMany(s=>s.Rows).Select(r=>r.ItemId)],p.Capture!.Config.ToJsonString());}
                var a=Made(0);var b=Made(3);(free,sure,without,with)=(a.Items,b.Items,a.Config,b.Config);
            }
            int differ=free.Zip(sure).Count(x=>x.First!=x.Second);
            check(free.Length==sure.Length&&wanted.Length>=30&&wanted.All(sure.Contains)&&!wanted.All(free.Contains)&&differ<=wanted.Length&&!without.Contains("Guaranteed")&&with.Contains("Guaranteed"),$"{game}random shops sell the {wanted.Length} guaranteed items ({wanted.Count(free.Contains)} without it, {differ} products give their place, special {special})");
        }
    }

    /// <summary>Rules of whole teams on every trainer of the game.</summary>
    private static void Teams(GameProjectSession session,string game,Action<bool,string> check)
    {
        var config=session.GameConfiguration;var trainers=new GameTrainerService(session);int[] all=[..trainers.Entries.Select(e=>e.Id)];
        trainers.SelectOptionsEntry(1);var plain=EditorValues.Flatten(trainers.RandomOptions);plain["CHK_RandomPKM"]=1;
        var original=all.ToDictionary(i=>i,i=>EditorValues.Flatten(trainers.Read(i)));var rng=RngContext.ForOperation(77,new Guid(1,2,3,4,5,6,7,8,9,10,11));
        var fields=all.ToDictionary(i=>i,i=>trainers.Read(i).SelectMany(g=>g.Fields).ToDictionary(f=>f.Key));
        (Dictionary<int,int[]> Teams,EditorProposal Proposal,Dictionary<int,Dictionary<string,int>> Rows) Made(params (string,int)[] set)
        {
            var o=new Dictionary<string,int>(plain);foreach(var (k,v) in set)o[k]=v;var p=trainers.Preview(o,all,rng);
            var rows=original.ToDictionary(r=>r.Key,r=>new Dictionary<string,int>(r.Value));
            foreach(var c in p.Changes.Where(c=>c.Key is not null))rows[c.Id][c.Key!]=fields[c.Id].TryGetValue(c.Key!,out var f)&&f.Choices?.FirstOrDefault(x=>x.Display==c.After) is {} choice?choice.Id:int.TryParse(c.After,out int number)?number:rows[c.Id].GetValueOrDefault(c.Key!);
            return (rows.ToDictionary(r=>r.Key,r=>Enumerable.Range(0,r.Value["Count"]).Select(i=>r.Value[$"P{i}.Species"]).ToArray()),p,rows);
        }
        int[] Types(int s)=>[..config.Personal[s].Types.Distinct()];
        double Mixed(Dictionary<int,int[]> t)=>t.Values.Where(x=>x.Length is >1 and <5).Average(x=>x.SelectMany(Types).GroupBy(y=>y).All(g=>g.Count()==1)?1.0:0);
        var free=Made();var strict=Made(("GlobalTeams.RivalStarter",1),("GlobalTeams.NoRepeats",1),("GlobalTeams.DiverseTypes",1));
        int Repeated(Dictionary<int,int[]> t)=>t.Values.Count(x=>x.Distinct().Count()!=x.Length);var themedTeams=session.Generation==6?Made(("CHK_TypeTheme",1),("GlobalTeams.NoRepeats",1)).Teams:strict.Teams;
        check(Repeated(strict.Teams)==0&&Repeated(themedTeams)==0,$"{game}no team repeats a species ({Repeated(free.Teams)} without it)");
        check(Mixed(strict.Teams)>.97&&Mixed(free.Teams)<.9,$"{game}varied types in {Mixed(strict.Teams):P0} of the teams ({Mixed(free.Teams):P0} without it)");
        int[] first=session.Generation==7?[722,725,728]:config.XY?[650,653,656]:[252,255,258];var lines=first.SelectMany(s=>new[]{s,s+1,s+2}).ToHashSet();
        var rivals=all.Where(i=>original[i] is var r&&Enumerable.Range(0,r["Count"]).Count(n=>lines.Contains(r[$"P{n}.Species"]))==1).ToArray();
        string Kept(int i){var r=original[i];int slot=Enumerable.Range(0,r["Count"]).First(n=>lines.Contains(r[$"P{n}.Species"]));var t=strict.Teams[i];int was=r[$"P{slot}.Species"],now=t[Math.Min(slot,t.Length-1)];return now==was||t.Length>1&&slot==t.Length-1&&t[^2]==was?"":$"{i}[{slot}] {was} -> {string.Join(" ",t)} level {strict.Rows[i][$"P{Math.Min(slot,t.Length-1)}.Level"]}";}
        var lost=rivals.Select(Kept).Where(x=>x!="").ToArray();check(rivals.Length>=30&&lost.Length==0&&rivals.Any(i=>!free.Teams[i].Any(lines.Contains)),$"{game}the {rivals.Length} rival teams keep their starter ({lost.Length} do not: {string.Join("; ",lost.Take(8))})");
        var local=Made(("GlobalTeams.LocalSpecies",1));var wild=new GameEncounterService(session);var seen=wild.Entries.SelectMany(e=>wild.Read(e.Id).SelectMany(g=>g.Fields).Where(f=>f.Key.EndsWith("Species",StringComparison.Ordinal)&&f.Value>0).Select(f=>f.Value)).ToHashSet();
        var families=TrainerTeamRules.Families(seen,Enumerable.Range(1,config.MaxSpeciesID).ToDictionary(s=>s,s=>config.Evolutions[s].PossibleEvolutions.Where(e=>e.Method!=0&&e.Species>0).Select(e=>e.Species).ToArray()));
        int outside=local.Teams.Values.Sum(t=>t.Count(s=>!families.Contains(s))),total=local.Teams.Values.Sum(t=>t.Length);
        check(outside<=total/200&&free.Teams.Values.Sum(t=>t.Count(s=>!families.Contains(s)))>total/20,$"{game}only species of the wild and their families ({families.Count}; {outside} of {total} outside)");
        var recorded=free.Proposal.Capture!.Config["Controls"]!.AsObject().Select(p=>p.Key);check(!recorded.Any(k=>k.StartsWith("GlobalTeams.",StringComparison.Ordinal))&&strict.Proposal.Capture!.Config["Controls"]!.AsObject().Count(p=>p.Key.StartsWith("GlobalTeams.",StringComparison.Ordinal))==3,game+"the rules are recorded only when used");
        // A run recorded before them.
        var earlier=plain.Where(p=>!p.Key.StartsWith("GlobalTeams.",StringComparison.Ordinal)).ToDictionary(p=>p.Key,p=>p.Value);
        check(new GameTrainerService(session) is var fresh&&fresh.Preview(earlier,all,rng).Files.Zip(free.Proposal.Files).All(f=>f.First.Proposed().AsSpan().SequenceEqual(f.Second.Proposed())),game+"a run recorded before gives the same teams");
        var renamed=Made(("GlobalTeams.ShuffleNames",1)).Proposal;var banks=GameTrainerService.NameBanks(config).ToArray();int nameBank=config.GameText.First(t=>t.Name==TextName.TrainerNames).Index;var special=trainers.GetRuleRows().Select(r=>r.Id).ToHashSet();
        var written=banks.Select(b=>{string path=Path.Combine(config.RomFS,b.Reference);var f=renamed.Files.Single(x=>x.Path==path);return (Was:new pk3DS.Core.CTR.GARC.MemGARC(File.ReadAllBytes(path)).Files,Now:new pk3DS.Core.CTR.GARC.MemGARC(f.Proposed()).Files);}).ToArray();
        var swaps=renamed.Changes.Where(c=>c.Field=="Nombre").ToArray();
        check(swaps.Length>150&&swaps.All(c=>!special.Contains(c.Id))&&written.Length==(session.Generation==6?8:9)+(written.Length==10?1:0)&&written.All(w=>w.Was.Length==w.Now.Length&&w.Was.Select((r,i)=>i==nameBank||r.AsSpan().SequenceEqual(w.Now[i])).All(x=>x)&&
            NameShuffle.Lines(w.Was[nameBank]).Select(l=>string.Join(",",l)).ToHashSet().SetEquals(NameShuffle.Lines(w.Now[nameBank]).Select(l=>string.Join(",",l)))&&NameShuffle.Rearrange(w.Was[nameBank],new Dictionary<int,int>()).AsSpan().SequenceEqual(w.Was[nameBank]))&&
            written.All(w=>new TextFile(config,w.Now[nameBank],config.RemapCharacters).Lines.Length==NameShuffle.Lines(w.Was[nameBank]).Length),$"{game}{swaps.Length} ordinary trainers trade names in {written.Length} languages and no name is lost");
        if(session.Generation!=7)return;
        var themed=Made(("CHK_TypeTheme",1));double one=themed.Teams.Values.Where(t=>t.Length>1).Average(t=>t.SelectMany(Types).GroupBy(x=>x).Max(g=>g.Count())==t.Length?1.0:0);
        check(one>.95,$"{game}one type by trainer: {one:P0} of the teams");
        var spreads=Made(("GlobalTeams.RandomNatures",1),("GlobalTeams.RandomEvs",1),("CHK_RandomPKM",0)).Proposal.Files.Select(f=>f.Proposed()).ToArray();
        var made=Made(("GlobalTeams.RandomNatures",1),("GlobalTeams.RandomEvs",1),("CHK_RandomPKM",0)).Rows;string[] evs=[..made.Values.First(r=>r["Count"]>0).Keys.Where(k=>k.StartsWith("P0.EV",StringComparison.Ordinal))];
        check(evs.Length==6&&made.Values.Where(r=>r["Count"]>0).All(r=>evs.Sum(k=>r[k])==508&&evs.All(k=>r[k]<=252))&&made.Values.Where(r=>r["Count"]>0).Select(r=>r["P0.Nature"]).Distinct().Count()==25&&made.All(r=>r.Value["Count"]<=original[r.Key]["Count"]&&Enumerable.Range(0,r.Value["Count"]).All(n=>r.Value[$"P{n}.Species"]==original[r.Key][$"P{n}.Species"])),$"{game}random natures and 508 EVs without changing species ({string.Join("; ",made.Where(r=>r.Value["Count"]>0&&(evs.Sum(k=>r.Value[k])!=508||r.Value["Count"]!=original[r.Key]["Count"]||Enumerable.Range(0,r.Value["Count"]).Any(n=>r.Value[$"P{n}.Species"]!=original[r.Key][$"P{n}.Species"]))).Take(4).Select(r=>r.Key+": "+string.Join(" ",r.Value.Where(v=>v.Key=="Count"||v.Key.StartsWith("P0.",StringComparison.Ordinal)).Select(v=>v.Key+"="+v.Value+(original[r.Key].GetValueOrDefault(v.Key)==v.Value?"":"*")))))})");
    }

    private static void SwitchTeams(SwordShieldProject project,string game,Action<bool,string> check)
    {
        const string folder="bin/trainer/trainer_poke/";
        var plain=new SwordShieldGameplayOptions(6,Trainers:true,SimilarBst:true){RandomizeTrainerSpecies=true,TrainerRules=new(){SpeciesMoves=true},TrainerExtras=new(false,false,false,50,false,false,false,false,false,false,3,false,true)};
        IReadOnlyDictionary<string,byte[]> Files(SwordShieldGameplayOptions o)=>project.PreviewGameplay(o).Result.Files();
        Dictionary<int,(int Species,int Form,int Level,int[] Moves)[]> Teams(IReadOnlyDictionary<string,byte[]> files)
        {
            var made=new Dictionary<int,(int,int,int,int[])[]>();
            foreach(string file in Directory.EnumerateFiles(Path.Combine(project.Root,"romfs",folder),"*.bin"))
            {
                byte[] d=files.TryGetValue(folder+Path.GetFileName(file),out var changed)?changed:File.ReadAllBytes(file);int U(int at)=>BitConverter.ToUInt16(d,at);
                made[int.Parse(Path.GetFileNameWithoutExtension(file)["trainer_poke_".Length..])]=[..Enumerable.Range(0,d.Length/32).Select(i=>(U(i*32+12),U(i*32+14),U(i*32+10),Enumerable.Range(0,4).Select(m=>U(i*32+18+m*2)).ToArray()))];
            }
            return made;
        }
        var table=project.Entries.GroupBy(e=>(e.Species,e.Form)).ToDictionary(g=>g.Key,g=>g.First());int[] Types(int s)=>[..new[]{(int)SwordShieldField.Type1,(int)SwordShieldField.Type2}.Select(t=>table[(s,0)].Values[t]).Distinct()];
        var original=Teams(new Dictionary<string,byte[]>());var before=Files(plain);var free=Teams(before);var extras=plain.TrainerExtras!;
        var strict=Teams(Files(plain with{TrainerExtras=extras with{Team=new(true,true,false,true)}}));
        int Repeated(Dictionary<int,(int Species,int,int,int[])[]> t)=>t.Values.Count(x=>x.Select(m=>m.Species).Distinct().Count()!=x.Length);
        double Mixed(Dictionary<int,(int Species,int,int,int[])[]> t)=>t.Values.Where(x=>x.Length is >1 and <5).Average(x=>x.SelectMany(m=>Types(m.Species)).GroupBy(y=>y).All(g=>g.Count()==1)?1.0:0);
        check(Repeated(strict)==0&&Repeated(free)>0,$"{game}no team repeats a species ({Repeated(free)} do without it)");
        check(Mixed(strict)>.97&&Mixed(free)<.9,$"{game}varied types in {Mixed(strict):P0} of the teams ({Mixed(free):P0} without it)");
        var lines=Enumerable.Range(810,9).ToHashSet();var rivals=original.Where(t=>t.Value.Count(m=>lines.Contains(m.Species))==1&&t.Value.Length>1).ToArray();
        var kept=rivals.Where(r=>strict[r.Key].Any(m=>m.Species==r.Value.First(x=>lines.Contains(x.Species)).Species)).Select(r=>r.Key).ToArray();
        check(kept.Length>=9&&rivals.Any(r=>!free[r.Key].Any(m=>lines.Contains(m.Species))),$"{game}{kept.Length} of {rivals.Length} teams with a starter keep it (others: {string.Join(" ",rivals.Select(r=>r.Key).Except(kept))})");
        var local=Teams(Files(plain with{TrainerExtras=extras with{Team=new(false,false,true,false)}}));
        var wild=project.ReadWorld(false).Where(c=>c.Field=="Especie").Select(c=>c.Value).ToHashSet();var links=project.ReadData(SwordShieldDataSection.Evolutions).GroupBy(c=>(c.Entry,c.Slot)).Select(g=>(g.Key.Entry,To:g.First(c=>c.Field=="Especie").Value,Method:g.First(c=>c.Field=="Método").Value)).Where(l=>l.Method!=0);
        var byIndex=project.Entries.GroupBy(e=>e.Index).ToDictionary(g=>g.Key,g=>g.First().Species);var families=TrainerTeamRules.Families(wild,links.GroupBy(l=>byIndex.GetValueOrDefault(l.Entry)).Where(g=>g.Key>0).ToDictionary(g=>g.Key,g=>g.Select(l=>l.To).ToArray()));
        int outside=local.Values.Sum(t=>t.Count(m=>!families.Contains(m.Species))),free2=free.Values.Sum(t=>t.Count(m=>!families.Contains(m.Species)));check(outside*50<=free2,$"{game}only species of the wild and their families ({families.Count}; {outside} outside, {free2} without it)");
        var info=project.ReadData(SwordShieldDataSection.Moves).GroupBy(c=>c.Entry).ToDictionary(g=>g.Key,g=>(Type:g.First(c=>c.Field=="Tipo").Value,Category:g.First(c=>c.Field=="Categoría").Value,Power:g.First(c=>c.Field=="Potencia").Value));bool Attack(int m)=>m>0&&info[m].Category!=0&&info[m].Power>1;
        foreach(bool random in new[]{true,false})
        {
            var made=Teams(Files(plain with{RandomizeTrainerSpecies=random,TrainerRules=plain.TrainerRules with{MinAttacks=3,MinStab=1}}));var mons=made.Values.SelectMany(t=>t).ToArray();
            int few=mons.Count(m=>m.Moves.Any(x=>x!=0)&&m.Moves.Count(Attack)<3),own=mons.Count(m=>m.Moves.Any(x=>x!=0)&&table.TryGetValue((m.Species,m.Form),out var e)&&!m.Moves.Any(x=>Attack(x)&&(info[x].Type==e.Values[(int)SwordShieldField.Type1]||info[x].Type==e.Values[(int)SwordShieldField.Type2])));
            check(few==0&&own==0&&mons.All(m=>m.Moves.Where(x=>x!=0).Distinct().Count()==m.Moves.Count(x=>x!=0))&&(random||made.All(t=>t.Value.Select(m=>m.Species).SequenceEqual(original[t.Key].Select(m=>m.Species)))),$"{game}at least three attacks and one of its type ({(random?"new":"original")} species; {few} and {own} of {mons.Length} without)");
        }
        // Only the bosses.
        int[] bosses=[..original.Keys.Where(id=>project.TrainerKind(id).StartsWith("Jefes",StringComparison.Ordinal))];
        var scoped=Files(plain with{TrainerRules=plain.TrainerRules with{MinAttacks=4,MinimumScope=bosses}});var changed2=scoped.Keys.Union(before.Keys).Where(k=>!(scoped.TryGetValue(k,out var a)&&before.TryGetValue(k,out var b)&&a.AsSpan().SequenceEqual(b))).Select(k=>int.Parse(Path.GetFileNameWithoutExtension(k)["trainer_poke_".Length..])).ToArray();
        check(changed2.Length>0&&changed2.All(bosses.Contains),$"{game}the minimum only for the chosen trainers ({changed2.Length} of {bosses.Length})");
        var grown=Teams(Files(plain with{TrainerRules=plain.TrainerRules with{Growth=[new(2,bosses),new(1,[..original.Keys.Except(bosses)])]}}));
        int Wanted(int id)=>original[id].Length is var was&&was==0?0:Math.Max(was,Math.Min(SwordShieldTrainerRules.TeamTarget(id),was+(bosses.Contains(id)?2:1)));var odd=grown.Where(t=>t.Key>0).Where(t=>t.Value.Length!=Wanted(t.Key)||t.Value.Any(m=>m.Species==0||m.Level==0)).ToArray();
        check(odd.Length==0,$"{game}two more Pokémon for the bosses and one for the others ({string.Join("; ",odd.Take(5).Select(t=>$"{t.Key}: {original[t.Key].Length} -> {t.Value.Length}, {string.Join(" ",t.Value.Select(m=>m.Species+"@"+m.Level))}"))})");
        int[] ordinary=[..original.Keys.Where(id=>project.TrainerKind(id)=="Normal")];var named=project.PreviewGameplay(plain with{RandomizeTrainerSpecies=false,TrainerRules=new(){ShuffleNames=ordinary}}).Result;var texts=named.Files().Where(f=>f.Key.StartsWith("bin/message/")).ToArray();int traded=named.Changes.Count(c=>c.Field=="Nombre");
        check(traded>150&&texts.Length>=9&&texts.All(f=>{var was=pk3DS.Core.NameShuffle.Lines(File.ReadAllBytes(Path.Combine(project.Root,"romfs",f.Key)));var now=pk3DS.Core.NameShuffle.Lines(f.Value);SwordShieldText.Read(f.Value);return was.Length==now.Length&&was.Select(l=>string.Join(",",l)).ToHashSet().SetEquals(now.Select(l=>string.Join(",",l)))&&Enumerable.Range(0,was.Length).Except(ordinary).All(i=>was[i].SequenceEqual(now[i]));})&&
            pk3DS.Core.NameShuffle.Rearrange(File.ReadAllBytes(Path.Combine(project.Root,"romfs",texts[0].Key)),new Dictionary<int,int>()).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(project.Root,"romfs",texts[0].Key))),$"{game}{traded} ordinary trainers trade names in {texts.Length} languages and no name is lost");
        string json=System.Text.Json.JsonSerializer.Serialize(plain);check(!json.Contains("MinAttacks")&&!json.Contains("Growth")&&!json.Contains("ShuffleNames")&&!json.Contains("\"Team\"")&&!json.Contains("MinimumScope"),game+"the rules are recorded only when used");
    }

    private static void Switch(string path,Action<bool,string> check)
    {
        var project=SwordShieldProject.Open(path);const string game="Swsh: ";
        IReadOnlyList<SwordShieldDataChange> Made(SwordShieldDataSection section,SwordShieldDataOptions o)=>project.PreviewData(section,null,o).Result.Changes;
        var numbers=Made(SwordShieldDataSection.Moves,new(5,RandomTypes:false,RandomCategories:false){ClassicMoves=true,RandomPower=true,RandomAccuracy=true,RandomPp=true});
        check(numbers.Count>1000&&numbers.All(c=>c.Field switch{"Potencia"=>c.Before>1&&c.After is >=20 and <=150,"Precisión"=>c.Before is >0 and <=100&&c.After is >=50 and <=100,"PP"=>c.After is >=5 and <=40,_=>false}),game+"move power, accuracy and PP in their ranges ("+numbers.Count+")");
        {
            var alone=new SwordShieldRandomOptions(8,true,true);SwordShieldPersonalEntry[] Rows(SwordShieldRandomOptions o)=>[..new SwordShieldPersonalTable(project.PreviewRandom(o).Result).Entries()];
            var own=Rows(alone).ToDictionary(e=>e.Index);var passed=Rows(alone with{FollowEvolutions=true}).ToDictionary(e=>e.Index);var first=project.Entries.ToDictionary(e=>e.Index);
            bool Fixed(int i)=>project.Entries.Any(e=>e.Species==first[i].Species&&Enumerable.Range(9,3).Any(f=>SwordShieldPersonalRandomizer.IsProtectedAbility(e.Values[f])));bool Same(IReadOnlyList<int> a,IReadOnlyList<int> b)=>new[]{6,7,9,10,11}.All(f=>a[f]==b[f]);
            var pairs=EvolutionInheritance.Order(SwordShieldMachines.Edges(project.ReadData(SwordShieldDataSection.Evolutions),new SwordShieldPersonalTable(project.PreviewRandom(alone).Result))).Where(p=>first[p.Child].Species!=0&&!Fixed(p.Child)&&!Fixed(p.Parent)).ToArray();var evolved=pairs.Select(p=>p.Child).ToHashSet();
            check(pairs.Length>250&&pairs.All(p=>Same(passed[p.Child].Values,passed[p.Parent].Values))&&first.Keys.Where(i=>!evolved.Contains(i)).All(i=>Same(passed[i].Values,own[i].Values)),$"{game}{pairs.Length} evolved Pokémon take the types and abilities of the one before, and the rest what they got");
        }
        SwitchPickup(project,game,check);SwitchTeams(project,game,check);SwitchChart(project,project.Root,game,check);
        {
            var shopRows=project.ReadData(SwordShieldDataSection.Shops);int[] sure=[..GuaranteedShopItems.List(3,8).Where(SwordShieldGameplay.IsAllowedItem)];
            foreach(bool special in new[]{false,true})
            {
                int[] Sold(int guaranteed){var now=shopRows.ToDictionary(c=>c.Resource+"|"+c.Location+"|"+c.Field,c=>c.Value);foreach(var c in Made(SwordShieldDataSection.Shops,new(5,SpecialShopsOnly:special){Shops=new(){Guaranteed=guaranteed}}))now[c.Resource+"|"+c.Location+"|"+c.Field]=c.After;return [..now.Values];}
                int[] free=Sold(0),sold=Sold(3);check(sure.Length>=40&&sure.All(sold.Contains)&&!sure.All(free.Contains)&&free.Length==sold.Length,$"{game}random shops sell the {sure.Length} guaranteed items ({sure.Count(free.Contains)} without it, special {special})");
            }
            check(!System.Text.Json.JsonSerializer.Serialize(new SwordShieldShopOptions()).Contains("Guaranteed"),game+"the guaranteed items are recorded only when used");
        }
        var editor=new SwordShieldRecordEditor(project,SwordShieldDataSection.Gifts);var personal=project.Entries.GroupBy(e=>e.Index).ToDictionary(g=>g.Key,g=>g.First());
        int[] all=[..editor.Entries.Select(e=>e.Id)];
        Dictionary<string,int> With(IProjectEditor e,params (string,int)[] set){var o=EditorValues.Flatten(e.RandomOptions);foreach(var (k,v) in set)o[k]=v;return o;}
        // Grookey, Scorbunny and Sobble, by what each one was.
        var table=project.Entries.Where(e=>e.Form==0).GroupBy(e=>e.Species).ToDictionary(g=>g.Key,g=>g.First());int[] Types(int s)=>[table[s].Values[(int)SwordShieldField.Type1],table[s].Values[(int)SwordShieldField.Type2]];
        for(int i=0;i<3;i++)
        {
            int[] Trio(params (string,int)[] set){var c=editor.Preview(With(editor,set),all).Changes.Where(x=>x.Field=="Especie"&&x.Before is "810" or "813" or "816").ToDictionary(x=>int.Parse(x.Before),x=>int.Parse(x.After));return [..new[]{810,813,816}.Select(s=>c.GetValueOrDefault(s,s))];}
            int[] kinds=Trio(("StarterTypes",1)),apart=Trio(("StarterTypes",2)),same=Trio(("StarterTypes",3)),strength=Trio(("StarterSingleType",1),("StarterMinBst",300),("StarterMaxBst",420));
            check(Types(kinds[0]).Contains(11)&&Types(kinds[1]).Contains(9)&&Types(kinds[2]).Contains(10)&&apart.Select(s=>Types(s)[0]).Distinct().Count()==3&&Types(same[0]).Intersect(Types(same[1])).Intersect(Types(same[2])).Any()&&strength.All(s=>Types(s).Distinct().Count()==1&&table[s].BST is >=300 and <=420),
                game+"the starters follow every rule ("+string.Join(" ",kinds)+")");
        }
        var cells=project.ReadData(SwordShieldDataSection.Evolutions);
        Dictionary<string,int> Evolved(SwordShieldEvolutionOptions o){var values=cells.ToDictionary(c=>c.Key,c=>c.Value);foreach(var c in Made(SwordShieldDataSection.Evolutions,new(9){Evolution=o}))values[c.Resource+"|"+c.Location.Replace(" / ","|")+"|"+c.Field]=c.After;return values;}
        (int From,int To,int Method,int Level)[] Links(Dictionary<string,int> v)=>[..cells.GroupBy(c=>(c.Resource,c.Entry,c.Slot)).Select(g=>g.ToDictionary(c=>c.Field,c=>v[c.Key])).Zip(cells.GroupBy(c=>(c.Resource,c.Entry,c.Slot)).Select(g=>g.Key.Entry)).Where(p=>p.First["Método"]!=0).Select(p=>(personal[p.Second].Species,p.First["Especie"],p.First["Método"],p.First["Nivel"]))];
        int Chain((int From,int To,int Method,int Level)[] links){var to=links.ToLookup(l=>l.From,l=>l.To);int Deep(int s,int n)=>n>20?n:to[s].Select(t=>Deep(t,n+1)).DefaultIfEmpty(n).Max();return links.Max(l=>Deep(l.From,0));}
        var old=Links(cells.ToDictionary(c=>c.Key,c=>c.Value)).ToLookup(l=>l.From,l=>l.To);
        foreach(int operation in new[]{0,1})
        {
            var free=Links(Evolved(new(operation)));var limited=Links(Evolved(new(operation,SimilarBst:true,Legends:false){Limits=new(true,true,true,true)}));
            int weaker=limited.Count(l=>table[l.To].BST<=table[l.From].BST),shared=limited.Select(l=>(l.From,l.To)).Distinct().GroupBy(l=>l.To).Count(g=>g.Count()>1);
            check(Chain(limited)<=2&&Chain(free)>2&&limited.All(l=>!old[l.From].Contains(l.To))&&weaker<=limited.Length/50&&shared<=limited.Length/50,$"{game}evolutions with limits ({operation}): {Chain(limited)} in a row at most ({Chain(free)} without them), {weaker} weaker, {shared} shared");
        }
        var easy=Links(Evolved(new(0,Species:false){NoTime=true,MaxLevel=30}));check(easy.All(l=>l.Level<=30)&&!easy.Any(l=>l.Method is 19 or 20),$"{game}easier evolutions: none above level 30 ({easy.Count(l=>l.Method is 2 or 3 or 32 or 33)} still choose by the time of day)");
    }
}
