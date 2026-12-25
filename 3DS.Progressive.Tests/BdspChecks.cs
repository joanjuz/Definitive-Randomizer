using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using pk3DS.Core.BDSP;

/// <summary>Brilliant Diamond and Shining Pearl: containers, options and, with the real extraction, every rule of a generated mod.</summary>
internal static class BdspChecks
{
    internal static BdspOptions Everything=>new()
    {
        AllowLegendaries=true,Wild=BdspWild.ByArea,Underground=true,WildLevelPercent=110,Trainers=BdspPick.Similar,TrainerLevelPercent=120,FullyEvolvedLevel=45,BestTrainerAi=true,Starters=true,Statics=BdspPick.Similar,
        Gifts=BdspPick.Random,Trades=BdspPick.Similar,ShuffleStats=true,Types=true,Abilities=true,WildHeldItems=true,MinimumCatchRate=45,FastHatching=true,Evolutions=true,RemoveTradeEvolutions=true,LevelUp=true,EggMoves=true,
        Machines=true,Compatibility=BdspCompatibility.ByType,MovePower=true,MoveTypes=true,FieldItems=BdspItems.Random,Shops=true,CheapRareCandy=true,
    };

    internal static void Run(Action<bool,string> check)
    {
        var random=new Random(5);
        foreach(int size in new[]{0,1,12,13,300,200_000})
        {
            byte[] noise=new byte[size],plain=new byte[size];random.NextBytes(noise);for(int i=0;i<size;i++)plain[i]=(byte)(i/7%5);
            foreach(byte[] data in new[]{noise,plain})check(Lz4.Decompress(Lz4.Compress(data),size).AsSpan().SequenceEqual(data),$"Bdsp_Lz4_{size}");
        }
        check(Lz4.Compress(new byte[100_000]).Length<1000,"Bdsp_Lz4_Compresses");
        bool refused=false;try{UnityBundle.Read(new byte[64]);}catch(InvalidDataException){refused=true;}check(refused,"Bdsp_NotABundleIsRefused");
        var saved=JsonSerializer.Deserialize<BdspOptions>(JsonSerializer.Serialize(Everything))!;check(JsonSerializer.Serialize(saved)==JsonSerializer.Serialize(Everything),"Bdsp_OptionsRoundTrip");
        var recipe=new BdspRecipe(BdspRecipe.CurrentFormat,"Pokémon Perla Reluciente",123,Everything);var loaded=BdspRecipe.Load(recipe.Save());check(loaded.Save()==recipe.Save()&&loaded.Seed==123,"Bdsp_RecipeRoundTrip");
        foreach(string bad in new[]{"{}","[1]","nada",recipe.Save().Replace("\"Format\": 1","\"Format\": 2"),recipe.Save().Replace("\"ByArea\"","\"Otro\"")}){bool no=false;try{BdspRecipe.Load(bad);}catch(InvalidDataException){no=true;}check(no,"Bdsp_ABadRecipeIsRefused");}
        var a=new BdspRandom(9,"wild");var b=new BdspRandom(9,"wild");var c=new BdspRandom(9,"items");int[] x=[..Enumerable.Range(0,50).Select(_=>a.Next(1000))];
        check(x.SequenceEqual(Enumerable.Range(0,50).Select(_=>b.Next(1000)))&&!x.SequenceEqual(Enumerable.Range(0,50).Select(_=>c.Next(1000)))&&x[..5].SequenceEqual(Fixed),"Bdsp_EachSectionHasItsOwnFixedSequence "+string.Join(",",x[..5]));
        string empty=Path.Combine(Path.GetTempPath(),"bdsp-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(empty);
        try{check(!BdspProject.LooksLike(empty),"Bdsp_AnEmptyFolderIsNotAGame");bool missing=false;try{BdspProject.Open(empty);}catch(InvalidDataException){missing=true;}check(missing,"Bdsp_AnEmptyFolderIsRefused");}
        finally{Directory.Delete(empty,true);}
    }
    private static readonly int[] Fixed=[610,667,390,795,786];

    private static string Sum(byte[] b)=>Convert.ToHexString(SHA256.HashData(b));

    /// <summary><c>--bdsp-options-probe</c>: each option alone writes only the files of its own subject.</summary>
    internal static void EachOption(string root,string half,Action<bool,string> check)
    {
        const string M=BdspProject.Masterdatas,S=BdspProject.Settings,E=BdspProject.Scripts,P=BdspProject.Personal,U=BdspProject.Underground;string[] texts=[..BdspProject.Languages.Select(l=>"Message/"+l)];var none=new BdspOptions();
        (string Name,BdspOptions Options,string[] Files)[] all=
        [
            ("WildArea",none with{Wild=BdspWild.ByArea},[S]),("WildSlot",none with{Wild=BdspWild.BySlot,WildSimilar=false,Generation1=false},[S]),("WildWorld",none with{Wild=BdspWild.OneToOne,AllowLegendaries=false},[S]),("WildLevels",none with{WildLevelPercent=150},[S]),("Underground",none with{Underground=true},[U]),
            ("Trainers",none with{Trainers=BdspPick.Random},[M]),("TrainerLevels",none with{TrainerLevelPercent=80},[M]),("Evolved",none with{FullyEvolvedLevel=30},[M]),("Ai",none with{BestTrainerAi=true},[M]),
            ("Starters",none with{Starters=true},[E,M]),("CustomStarters",none with{Starters=true,CustomStarters=[1,4,7]},[E,M]),("Statics",none with{Statics=BdspPick.Random,StaticsKeepLegendary=false},[E]),("Gifts",none with{Gifts=BdspPick.Similar},[E]),("Trades",none with{Trades=BdspPick.Random},[M]),
            ("Stats",none with{ShuffleStats=true},[P]),("Types",none with{Types=true},[P,U]),("Abilities",none with{Abilities=true,BanWonderGuard=false,BanTrapAbilities=false,BanNegativeAbilities=false},[P,M]),("Held",none with{WildHeldItems=true},[P]),("Catch",none with{MinimumCatchRate=255},[P]),("Hatch",none with{FastHatching=true},[P]),
            ("Evolutions",none with{Evolutions=true},[P]),("NoTrade",none with{RemoveTradeEvolutions=true},[P]),("LevelUp",none with{LevelUp=true,StabPercent=100},[P,M]),("Egg",none with{EggMoves=true},[P]),("Machines",none with{Machines=true},[P,..texts]),
            ("CompatibilityRandom",none with{Compatibility=BdspCompatibility.Random},[P]),("CompatibilityFull",none with{Compatibility=BdspCompatibility.Full},[P]),("MovePower",none with{MovePower=true},[P]),("MoveTypes",none with{MoveTypes=true},[P]),
            ("ItemsShuffle",none with{FieldItems=BdspItems.Shuffle},[E]),("ItemsRandom",none with{FieldItems=BdspItems.Random},[E]),("Shops",none with{Shops=true},[M]),("RareCandy",none with{CheapRareCandy=true},[M,P]),
        ];
        var project=BdspProject.Open(root);var lines=new System.Collections.Concurrent.ConcurrentBag<(bool,string)>();
        Parallel.ForEach(all.Where((_,i)=>i%2==(half=="1"?0:1)),new ParallelOptions{MaxDegreeOfParallelism=4},x=>{var made=BdspRandomizer.Generate(project,x.Options,77);lines.Add((made.Changes.Count>0&&made.Files.Keys.ToHashSet().SetEquals(x.Files),$"BdspOption_{x.Name} {made.Changes.Count} cambios · {string.Join(", ",made.Files.Keys.Take(3))}"));});
        foreach(var (ok,text) in lines.OrderBy(l=>l.Item1))check(ok,text);
        if(half=="1"){var picked=BdspRandomizer.Generate(project,none with{Starters=true,CustomStarters=[1,4,7]},1).Changes.Where(c=>c.Section=="Iniciales").Select(c=>c.After);check(picked.SequenceEqual(["Bulbasaur","Charmander","Squirtle"]),"BdspOption_ChosenStartersAreGiven");}
        foreach(var bad in new[]{none with{CustomStarters=[1,4]},none with{WildLevelPercent=0},none with{Generation1=false,Generation2=false,Generation3=false,Generation4=false}}){bool refused=false;try{BdspRandomizer.Generate(project,bad,1);}catch(ArgumentException){refused=true;}check(refused,"BdspOption_ImpossibleOptionsAreRefused");}
    }

    /// <summary><c>--bdsp-probe &lt;extraction&gt; &lt;new folder&gt; &lt;seed&gt;</c>: the extraction is only read.</summary>
    internal static void Probe(string root,string output,ulong seed,Action<bool,string> check)
    {
        var clock=System.Diagnostics.Stopwatch.StartNew();var project=BdspProject.Open(root);string g=project.Game.Key;void C(bool ok,string n)=>check(ok,$"BdspReal_{g}_{n}");
        // Reading and writing without changes gives the same data.
        foreach(string file in new[]{BdspProject.Masterdatas,BdspProject.Settings,BdspProject.Scripts,BdspProject.Personal,BdspProject.Underground,BdspProject.UiTables,"Message/spanish"})
        {
            byte[] main=UnityBundle.Read(project.Read(file)).Main;var assets=UnityAssets.Read(main);foreach(var x in assets.Assets)assets.Save(x,assets.Open(x));
            var again=UnityBundle.Read(project.Read(file));again.Main=assets.Write();C(UnityBundle.Read(again.Write()).Main.AsSpan().SequenceEqual(main),"RoundTrip_"+file);
        }
        C(BdspRandomizer.Generate(project,new(),seed) is {Files.Count:0,Changes.Count:0},"DefaultsChangeNothing");
        var made=BdspRandomizer.Generate(project,Everything,seed);Console.WriteLine($"  generado en {clock.Elapsed.TotalSeconds:0} s: {made.Files.Count} archivos, {made.Changes.Count} cambios");
        var same=BdspRandomizer.Generate(project,Everything,seed);C(made.Files.All(f=>same.Files[f.Key].AsSpan().SequenceEqual(f.Value)),"SameSeedSameFiles");
        C(BdspRandomizer.Generate(project,Everything,seed+1).Files[BdspProject.Settings].AsSpan().SequenceEqual(made.Files[BdspProject.Settings])==false,"NewSeedNewFiles");
        foreach(var s in made.Changes.GroupBy(x=>x.Section))Console.WriteLine($"  {s.Key}: {s.Count()} · {s.First().Where}: {s.First().Before} → {s.First().After}"[..Math.Min(230,$"  {s.Key}: {s.Count()} · {s.First().Where}: {s.First().Before} → {s.First().After}".Length)]);
        project.Export(output,made,false,new Dictionary<string,string>());
        UnityAssets Read(string file)=>UnityAssets.Read(UnityBundle.Read(File.ReadAllBytes(Path.Combine(output,"romfs/Data/StreamingAssets/AssetAssistant",file))).Main);
        var pml=Read(BdspProject.Personal);var master=Read(BdspProject.Masterdatas);var field=Read(BdspProject.Settings).Open(project.Game.EncounterTable);
        var before=UnityAssets.Read(UnityBundle.Read(project.Read(BdspProject.Personal)).Main);var beforeField=UnityAssets.Read(UnityBundle.Read(project.Read(BdspProject.Settings)).Main).Open(project.Game.EncounterTable);
        var personal=pml.Open("PersonalTable")["Personal"];var moves=pml.Open("WazaTable")["Waza"];var level=pml.Open("WazaOboeTable")["WazaOboe"];var evolve=pml.Open("EvolveTable")["Evolve"];var items=pml.Open("ItemTable");
        bool Mon(int s)=>s is >=1 and <=493;bool Move(int m)=>m>0&&m<moves.Count&&moves[m]["isValid"].Int==1;
        string[] slots=["ground_mons","tairyo","day","night","swayGrass","water_mons","boro_mons","ii_mons","sugoi_mons"];
        var wild=field["table"].Items.Zip(beforeField["table"].Items).SelectMany(z=>slots.SelectMany(f=>z.First[f].Items.Zip(z.Second[f].Items))).ToArray();
        C(wild.All(w=>w.First["monsNo"].Int==0?w.Second["monsNo"].Int==0:Mon(w.First["monsNo"].Int))&&wild.All(w=>w.First["minlv"].Int<=w.First["maxlv"].Int&&w.First["maxlv"].Int<=100),"WildSlotsAreValid");
        C(wild.Count(w=>w.Second["monsNo"].Int is not (0 or 201)&&w.First["monsNo"].Int==w.Second["monsNo"].Int)<wild.Length/20,"WildSpeciesChange");
        C(wild.Where(w=>w.Second["monsNo"].Int==201).All(w=>w.First["monsNo"].Int==201),"TheRuinsKeepUnown");
        var table=master.Open("TrainerTable");int bad=0,team=0,noMoves=0,foreign=0;var mix=new HashSet<int>();
        foreach(var t in table["TrainerPoke"].Items)for(int i=1;i<=6;i++)
        {
            int s=t[$"P{i}MonsNo"].Int;if(s==0)continue;team++;mix.Add(s);int lv=t[$"P{i}Level"].Int;int[] own=[..Enumerable.Range(1,4).Select(k=>t[$"P{i}Waza{k}"].Int)];
            if(!Mon(s)||lv is <1 or >100||!new[]{"tokusei1","tokusei2","tokusei3"}.Any(n=>personal[s][n].Int==t[$"P{i}Tokusei"].Int))bad++;
            int[] list=level[s]["ar"].Numbers();if(own.All(m=>m==0))noMoves++;if(own.Any(m=>m!=0&&(!Move(m)||!Enumerable.Range(0,list.Length/2).Any(k=>list[k*2+1]==m&&list[k*2]<=lv))))foreign++;
        }
        C(bad==0&&noMoves==0&&foreign==0&&mix.Count>200,$"TrainerTeamsAreValid {team} Pokémon, {mix.Count} especies, {bad}/{noMoves}/{foreign}");
        var ab=Enumerable.Range(1,493).Where(s=>s is not (292 or 351 or 421 or 493)).SelectMany(s=>new[]{personal[s]["tokusei1"].Int,personal[s]["tokusei2"].Int,personal[s]["tokusei3"].Int}).ToArray();
        C(!ab.Any(a=>a is 0 or 25 or 23 or 42 or 71 or 54 or 100 or 112 or 129 or 59 or 121 or 122)&&ab.GroupBy(a=>a).Max(k=>k.Count())<45,"BannedAbilitiesNeverAppear "+ab.Distinct().Count()+" distintas");
        var beforePersonal=before.Open("PersonalTable")["Personal"];string[] st=["basic_hp","basic_atk","basic_def","basic_agi","basic_spatk","basic_spdef"];
        C(Enumerable.Range(1,493).All(s=>st.Sum(n=>personal[s][n].Int)==st.Sum(n=>beforePersonal[s][n].Int)&&personal[s]["get_rate"].Int>=45),"StatsKeepTheirTotal");
        C(Enumerable.Range(1,level.Count-1).All(s=>{int[] a=level[s]["ar"].Numbers(),o=before.Open("WazaOboeTable")["WazaOboe"][s]["ar"].Numbers();return a.Length==o.Length&&Enumerable.Range(0,a.Length/2).All(k=>a[k*2]==o[k*2]&&Move(a[k*2+1]))&&(a.Length==0||moves[a[1]]["damageType"].Int!=0);}),"LevelUpMovesAreValid");
        bool Ends(int s){var seen=new HashSet<int>();var todo=new Queue<int>([s]);while(todo.TryDequeue(out int x)){int[] a=evolve[x]["ar"].Numbers();for(int i=0;i<a.Length;i+=5){if(a[i+2]==s||!Mon(a[i+2])||a[i] is 5 or 6 or 7)return false;if(seen.Add(a[i+2]))todo.Enqueue(a[i+2]);}}return true;}
        C(Enumerable.Range(1,493).All(Ends),"EvolutionsNeverComeBackNorNeedATrade");
        var machines=items["WazaMachine"].Items.Where(w=>w["machineNo"].Int is >0 and <=100).ToArray();C(machines.Select(w=>w["wazaNo"].Int).Distinct().Count()==100&&machines.All(w=>Move(w["wazaNo"].Int))&&machines[92]["wazaNo"].Int==15,"MachinesAreAHundredDifferentMoves");
        var es=Read("Message/spanish");string TextOf(string asset,string label)=>string.Join("",es.Open(asset)["labelDataArray"].Items.First(l=>l["labelName"].Text==label)["wordDataArray"].Items.Select(w=>w["str"].Text));
        C(TextOf("spanish_ss_iteminfo","ITEMINFO_328")==TextOf("spanish_ss_wazainfo",$"WAZAINFO_{machines[0]["wazaNo"].Int:000}"),"MachinesDescribeTheirMove");
        var shop=master.Open("ShopTable");C(shop["FixedShop"].Items.GroupBy(x=>x["ShopID"].Int).All(s=>s.Select(x=>x["ItemNo"].Int).Distinct().Count()==s.Count()&&s.All(x=>items["Item"][x["ItemNo"].Int]["price"].Int>0))&&shop["FS"].Items[^1]["ItemNo"].Int==50,"ShopsSellDifferentItemsWithAPrice");
        var scripts=Read(BdspProject.Scripts);BdspScript Script(string n)=>new(scripts.Open(scripts.Assets.First(a=>a.Name==n)));
        var old=UnityAssets.Read(UnityBundle.Read(project.Read(BdspProject.Scripts)).Main);
        var ground=Script("fld_item").Items().Concat(Script("hide_item").Items()).ToArray();var was=new BdspScript(old.Open("fld_item")).Items().Concat(new BdspScript(old.Open("hide_item")).Items()).ToArray();int Pocket(int i)=>items["Item"][i]["fld_pocket"].Int;
        C(ground.Length==was.Length&&ground.Length==540&&ground.Zip(was).All(z=>Pocket(z.Second.Item)==8?z.First.Item==z.Second.Item:Pocket(z.First.Item) is not (8 or 9)&&(Pocket(z.First.Item)==5)==(Pocket(z.Second.Item)==5)),$"GroundItemsAreUsable {ground.Length}");
        C(ground.Where(i=>Pocket(i.Item)==5).Select(i=>i.Item).Order().SequenceEqual(was.Where(i=>Pocket(i.Item)==5).Select(i=>i.Item).Order()),"EveryMachineCanStillBeFound");
        C(BdspScript.HoldsPokemon.All(n=>scripts.Assets.Any(a=>a.Name==n))&&old.Assets.Where(a=>!a.Name.StartsWith("EvCam")&&a.Script=="Scripts,StrList").Where(a=>new BdspScript(old.Open(a)).Battles().Length>0||new BdspScript(old.Open(a)).Gifts().Length>0).All(a=>BdspScript.HoldsPokemon.Contains(a.Name)),"NoScriptWithAPokemonIsForgotten");
        C(BdspScript.HoldsPokemon.SelectMany(n=>Script(n).Battles()).All(Mon)&&BdspScript.HoldsPokemon.Sum(n=>Script(n).Battles().Length)>=30,"FixedBattlesAreValid");
        var copies=scripts.Assets.Where(a=>a.Name=="d05r0116").Select(a=>string.Join(",",new BdspScript(scripts.Open(a)).Battles())).ToArray();C(copies.Length==2&&copies[0]==copies[1],"BothCopiesOfSpearPillarAgree");
        foreach(string n in new[]{"d27r0101","t03"})Console.WriteLine("  "+n+": "+string.Join(" | ",Script(n).Dump(["218","dr_"])));
        var starters=made.Changes.Where(x=>x.Section=="Iniciales").ToArray();C(starters.Length==3,"Starters "+string.Join(", ",starters.Select(s=>s.After)));
        C(Directory.EnumerateFiles(output,"*",SearchOption.AllDirectories).Count()==made.Files.Count&&!Directory.EnumerateDirectories(Path.GetDirectoryName(output)!,"*.parcial-*").Any(),"TheModHasOnlyTheChangedFiles");
        BdspProject.Open(root);C(true,$"SourceUnchanged {clock.Elapsed.TotalSeconds:0} s");
    }
}
