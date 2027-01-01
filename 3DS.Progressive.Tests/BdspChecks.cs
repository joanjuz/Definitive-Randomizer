using System.IO;
using System.Text.Json.Nodes;
using pk3DS.Core.BDSP;
using pk3DS.Core.NDS;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Bdsp;
using ThreeDS.Progressive.Services.Nds;

/// <summary>Brilliant Diamond and Shining Pearl: containers and contracts and, with the real extraction, every section, option and mod.</summary>
internal static class BdspChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var random=new Random(5);
        foreach(int size in new[]{0,1,12,13,300,200_000})
        {
            byte[] noise=new byte[size],plain=new byte[size];random.NextBytes(noise);for(int i=0;i<size;i++)plain[i]=(byte)(i/7%5);
            foreach(byte[] data in new[]{noise,plain})check(Lz4.Decompress(Lz4.Compress(data),size).AsSpan().SequenceEqual(data),$"Bdsp_Lz4_{size}");
        }
        check(Lz4.Compress(new byte[100_000]).Length<1000,"Bdsp_Lz4_Compresses");
        bool Refused(Action a){try{a();return false;}catch(Exception e)when(e is InvalidDataException or ProfileV2Exception or InvalidOperationException){return true;}}
        check(Refused(()=>UnityBundle.Read(new byte[64])),"Bdsp_NotABundleIsRefused");
        string empty=Path.Combine(Path.GetTempPath(),"bdsp-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(empty);
        try
        {
            check(!BdspProject.LooksLike(empty),"Bdsp_AnEmptyFolderIsNotAGame");check(Refused(()=>BdspProject.Open(empty)),"Bdsp_AnEmptyFolderIsRefused");
            string file=Path.Combine(empty,"t.json");
            foreach(string bad in new[]{"{}","[1]",Recipe("BD").ToJsonString().Replace("BdspGlobal","NdsGlobal"),Recipe("BD").ToJsonString().Replace("\"Version\":1","\"Version\":2")}){File.WriteAllText(file,bad);check(Refused(()=>BdspSession.ReadGlobal(file)),"Bdsp_ABadTemplateIsRefused");}
            BdspSession.WriteGlobal(file,Recipe("SP"));check(JsonNode.DeepEquals(BdspSession.ReadGlobal(file),Recipe("SP")),"Bdsp_ATemplateRoundTrips");
        }
        finally{Directory.Delete(empty,true);}
        // Profiles: one family for both games, on the Switch platform and apart from Sword/Shield and DS.
        var d=NdsProfiles.FromRecipe(Recipe("BD"),"Prueba",new DateTime(2026,1,1,0,0,0,DateTimeKind.Utc));
        check(d.Target is{Platform:"switch",Family:"BDSP",Generation:8}&&d.Target.Games.SequenceEqual(["BD","SP"])&&d.Operations.All(o=>o.Type.StartsWith("bdsp.",StringComparison.Ordinal)),"Bdsp_AProfileIsForBothGames");
        check(NdsProfiles.IsFor(d,"BD")&&NdsProfiles.IsFor(d,"SP")&&!NdsProfiles.IsFor(d,"D")&&!NdsProfiles.IsFor(d,"P"),"Bdsp_AProfileIsNotForTheDsGames");
        var a=NdsProfiles.ToRecipe(d,"BD",7);var b=NdsProfiles.ToRecipe(d,"SP",7);
        check(a["Format"]!.GetValue<string>()==BdspSession.Format&&b["Game"]!.GetValue<string>()=="SP"&&JsonNode.DeepEquals(a["Operations"],b["Operations"])&&!JsonNode.DeepEquals(a["Operations"],NdsProfiles.ToRecipe(d,"BD",7,1)["Operations"]),"Bdsp_EachRunDerivesItsSeeds");
        check(Refused(()=>NdsProfiles.ToRecipe(d,"ADAE",7)),"Bdsp_ADsGameRefusesTheProfile");
        var ds=(JsonObject)Recipe("ADAE");ds["Format"]=NdsProject.GlobalFormat;var dsProfile=NdsProfiles.FromRecipe(ds,"DS",DateTime.UtcNow);
        check(dsProfile.Target.Platform=="nds"&&Refused(()=>NdsProfiles.ToRecipe(dsProfile,"BD",7)),"Bdsp_ADsProfileIsRefused");
        string text=System.Text.Encoding.UTF8.GetString(ProfileV2.Write(d));check(ProfileV2.Write(ProfileV2.Read(ProfileV2.Write(d))).AsSpan().SequenceEqual(ProfileV2.Write(d))&&!text.Contains("contentBase64",StringComparison.Ordinal),"Bdsp_TheProfileRoundTrips");
    }
    private static JsonNode? Json<T>(T o)=>System.Text.Json.JsonSerializer.SerializeToNode(o,NdsSession.RecipeJson);
    private static JsonObject Recipe(string game)=>new(){["Format"]=BdspSession.Format,["Version"]=1,["Game"]=game,["Title"]="x",["Operations"]=new JsonArray(
        new JsonObject{["Kind"]="Species",["Action"]="Randomizar encuentros",["Options"]=Json(new Gen5RandomizerOptions(3){Wild=Gen5SpeciesMode.SimilarBst})},new JsonObject{["Kind"]="Edit",["Section"]="Trades",["Edits"]=new JsonObject{["0:Given"]=1}})};

    private static readonly NdsSection[] Sections=[..Enum.GetValues<NdsSection>().Where(s=>s!=NdsSection.Tutors)];
    private static string Print(BdspSession p)=>string.Join("|",Sections.Select(s=>string.Join(",",p.Read(s).Select(c=>c.Key+"="+c.Value))))+string.Join(",",p.ReadTrainerFields().Select(c=>c.Value));
    private static string Differ(BdspSession a,BdspSession b)=>string.Join(" | ",Sections.Select(s=>(s,a.Read(s),b.Read(s))).Append((NdsSection.Trainers,a.ReadTrainerFields(),b.ReadTrainerFields())).Select(x=>{var other=x.Item3.ToDictionary(c=>c.Key,c=>c.Value);var d=x.Item2.Where(c=>other.GetValueOrDefault(c.Key,-1)!=c.Value).ToArray();return d.Length==0&&x.Item2.Count==x.Item3.Count?"":$"{x.Item1} {d.Length} ({x.Item2.Count}/{x.Item3.Count}): "+string.Join(", ",d.Take(6).Select(c=>c.Key+" "+c.Value+"≠"+other.GetValueOrDefault(c.Key,-1)));}).Where(t=>t.Length>0));
    private static readonly NdsTrainerOptions Rules=new(11){MinTeamSize=3,SixForImportant=true,Moves=NdsTrainerMoveMode.LevelUp,Items=NdsTrainerItemMode.Random,SmartItems=true,BanBadItems=true,RandomAbilities=true,MaxIvs=true,MaxAi=true,BetterMovesets=true,NoFixedDamage=true,ShuffleNames=true,ShuffleClassNames=true};
    /// <summary>Every section with nearly every option, in the order a player would follow.</summary>
    internal static void Everything(NdsSession p,uint seed)
    {
        void Data(NdsSection s,NdsDataOptions o)=>p.Apply(p.PreviewData("Randomizar "+s,s,o));
        Data(NdsSection.Pokemon,new(seed){Stats=NdsStatsMode.Shuffle,Types=true,SingleTypePercent=40,Abilities=true,BanTrapAbilities=true,BanNegativeAbilities=true,BanWeakAbilities=true,EnsureTwoAbilities=true,FollowEvolutions=true,WildHeldItems=true,MinCatchRate=45});
        Data(NdsSection.Moves,new(seed){MovePower=true,MoveAccuracy=true,MovePp=true,MoveTypes=true});
        Data(NdsSection.MoveLists,new(seed){RandomTmMoves=true,KeepFieldMoves=true,ExcludeBrokenMoves=true});
        Data(NdsSection.Learnsets,new(seed){Learnsets=NdsLearnsetMode.Random,SameTypePercent=40,ExcludeFixedDamage=true});
        Data(NdsSection.EggMoves,new(seed){EggMoves=NdsLearnsetMode.Random,SameTypePercent=30});
        Data(NdsSection.Evolutions,new(seed){RandomEvolutions=true,RemoveTradeEvolutions=true,EvolutionForceGrowth=true});
        Data(NdsSection.Machines,new(seed){Machines=NdsMachineMode.TypeBased,MachinePercent=50,KeepHms=true});
        var any=new Gen5RandomizerOptions(seed);
        p.Apply(p.PreviewRandom("Iniciales",any with{Starters=Gen5StarterMode.Random,ThreeStageStarters=true}));
        p.Apply(p.PreviewTrainers("Entrenadores",any with{Trainers=Gen5SpeciesMode.SimilarBst,RivalKeepsStarter=true,NoRepeatedTrainerSpecies=true,TrainerLevelPercent=20,ForceFullyEvolvedLevel=45},Rules with{Seed=seed}));
        p.Apply(p.PreviewRandom("Encuentros",any with{Wild=Gen5SpeciesMode.SimilarBst,WildLevelPercent=10}));
        Data(NdsSection.Statics,new(seed){Statics=NdsStaticMode.Random,StaticLegendToLegend=true});
        Data(NdsSection.Trades,new(seed){TradeGiven=true,TradeRequested=true,TradeItems=true});
        p.Apply(p.PreviewRandom("Objetos",any with{FieldItems=Gen5ItemMode.Random,BanBadItems=true}));
        p.Apply(p.PreviewRandom("Tiendas",any with{Shops=Gen5ItemMode.Random}));
        Data(NdsSection.Items,new(seed){ItemPriceLow=80,ItemPriceHigh=120,ItemPoints=true});Data(NdsSection.Pickup,new(seed){PickupItems=Gen5ItemMode.Random});
        p.Apply(p.PreviewTweaks(new(){FastEggHatching=true,BalancedPrices=true,CheapRareCandy=true,TradeAnyPokemon=true,PersistentItems=true,EndlessRepel=true,EndlessCandy=true,EndlessCure=true,ExperiencePercent=150,PlayerLevelCaps="16,30,38,46,54,58,65,81,100",ShinyRolls=8,RememberMoves=true,RenameInMenu=true,DiggingBans="11,12,28,29,30",DiggingAdds="23,62,65",BadgeShop="2,4,5,6",SinglePurchase=true,UnlimitedItems="4,50",SwitchChanges=BdspSmallChange.All.Aggregate(BdspChange.None,(a,c)=>a|c.Key)}));
    }

    /// <summary><c>--bdsp-probe &lt;extraction&gt; &lt;new folder&gt; &lt;part&gt;</c>: the extraction is only read. The parts do not depend on each other.</summary>
    internal static void Probe(string root,string output,string part,Action<bool,string> check)
    {
        var clock=System.Diagnostics.Stopwatch.StartNew();var game=BdspSession.Open(root,null);string g=game.GameCode;
        void C(bool ok,string n)=>check(ok,$"BdspReal_{g}_{n} [{clock.Elapsed.TotalSeconds:0} s]");
        switch(part){case "cells":Cells(game,C);break;case "extras":Extras(game,C);break;case "digging":Digging(game,C);break;case "maps":BdspMapChecks.Run(game,output,C);break;case "items":Items(game,C);break;case "options":Options(game,C);break;case "chart":Chart(game,output,C);break;case "teams":Teams(game,output,C);break;case "mod":Mod(game,output,C);break;case "profiles":Profiles(game,output,C);break;case "analysis":Analysis(game,output,C);break;default:throw new ArgumentException("Parte desconocida: "+part);}
        BdspProject.Open(root);C(true,"SourceUnchanged");
    }

    // ---- by hand -------------------------------------------------------------------------------------------------------------------
    private static void Cells(BdspSession p,Action<bool,string> C)
    {
        string first=Print(p);
        foreach(var s in Sections)
        {
            var cells=p.Read(s);C(cells.Count>0&&cells.Select(c=>c.Key).Distinct().Count()==cells.Count&&cells.All(c=>c.Value>=c.Min&&c.Value<=c.Max),$"Read_{s} {cells.Count} valores, {cells.Select(c=>c.Entry).Distinct().Count()} entradas; {string.Join(" · ",cells.Where(c=>c.Value<c.Min||c.Value>c.Max).Take(3).Select(c=>c.EntryName+" "+c.Field+" "+c.Value))}");
            // One value of each field changes, is read back and nothing else of the section moves; undo brings everything back.
            if(s==NdsSection.Starters)continue;
            var edits=cells.GroupBy(c=>System.Text.RegularExpressions.Regex.Replace(c.Local,"[0-9]+","#")).Select(f=>f.Where(c=>c.Max>c.Min&&(s!=NdsSection.Evolutions||p.Read(s).First(x=>x.Key==c.Entry+":"+c.Local.Split('.')[0]+".Method").Value==4)).ElementAtOrDefault(3)).OfType<NdsCell>().ToDictionary(c=>c.Key,c=>Other(p,c));
            // What Pickup finds at a level adds up to 100.
            if(s==NdsSection.Pickup){edits.Remove(edits.Keys.Single(k=>!k.StartsWith("0:",StringComparison.Ordinal)));edits["1:Rate0"]=30;edits["1:Rate1"]=30;}
            p.Apply(p.PreviewEdits(s,edits));var after=p.Read(s).ToDictionary(c=>c.Key,c=>c.Value);var wrong=cells.Where(c=>after.GetValueOrDefault(c.Key,-1)!=edits.GetValueOrDefault(c.Key,c.Value)).Where(c=>s!=NdsSection.Trainers||!c.Local.Contains(".Move",StringComparison.Ordinal)).ToArray();
            // A trainer's Pokémon that changes species learns its own moves. Ability 1 carries the ones that repeat it; changing how a species evolves clears what it asked for.
            C(edits.Count>0&&wrong.Length==0&&p.Data.ChangedFiles().Count>0,$"Edit_{s} {edits.Count} campos, {wrong.Length} distintos {string.Join(",",wrong.Take(4).Select(w=>w.Key+"="+after.GetValueOrDefault(w.Key,-1)))}");
            p.Undo();
        }
        C(Print(p)==first&&p.Data.ChangedFiles().Count==0&&!p.HasChanges,"UndoBringsEverythingBack");
        // Trainers by hand: the shared form, a team that grows and one that shrinks.
        var form=p.ReadTrainerFields();var trainer=p.Trainers().First(t=>t.Team.Count==2&&t.BattleType==0);int id=trainer.Id;
        p.Apply(p.PreviewTrainerEdits(new Dictionary<string,int>{[id+":Count"]=3,[id+":P2.Species"]=25,[id+":P2.Level"]=30,[id+":P0.Species"]=6,[id+":P0.Level"]=50,[id+":P1.Nature"]=3,[id+":P1.EV1"]=252,[id+":P1.IV0"]=31}));
        var now=p.Trainers().First(t=>t.Id==id);
        C(now.Team.Count==3&&now.Team[2] is{Species:25,Level:30}&&now.Team[2].Moves[0]>0&&now.Team[0].Species==6&&now.Team.All(m=>m.AbilitySlot>0),"ATeamGrows "+string.Join(" / ",now.Team.Select(m=>p.SpeciesNames[m.Species]+" "+string.Join(",",m.Moves.Select(x=>p.MoveNames[x])))));
        var fields=p.ReadTrainerFields().Where(c=>c.Entry==id).ToDictionary(c=>c.Local,c=>c.Value);C(fields["P1.Nature"]==3&&fields["P1.EV1"]==252&&fields["P1.IV0"]==31,"NatureEvsAndIvsAreSaved");
        p.Apply(p.PreviewTrainerEdits(new Dictionary<string,int>{[id+":Count"]=1}));C(p.Trainers().First(t=>t.Id==id).Team.Count==1,"ATeamShrinks");
        bool Refused(Action a){try{a();return false;}catch(ArgumentException){return true;}}
        C(Refused(()=>p.PreviewTrainerEdits(new Dictionary<string,int>{[id+":P1.EV0"]=252,[id+":P1.EV1"]=252,[id+":P1.EV2"]=252}))&&Refused(()=>p.PreviewTrainerEdits(new Dictionary<string,int>{[id+":P0.Species"]=494}))&&Refused(()=>p.PreviewEdits(NdsSection.Learnsets,new Dictionary<string,int>{["1:M0.Move"]=165})),"ImpossibleValuesAreRefused");
        p.Reset();C(Print(p)==first,"DiscardBringsEverythingBack");
        // Level Up lists of any length.
        var list=new NdsLearnsetMove[]{new(33,1),new(45,1),new(22,9)};p.Apply(p.PreviewLearnsets("Prueba",new Dictionary<int,IReadOnlyList<NdsLearnsetMove>>{[1]=list}));C(p.ReadLearnset(1).SequenceEqual(list),"ALearnsetIsReplaced");p.Undo();
        // Hideaways: whoever can appear at a moment of the story has a weight then, before and after a draw. Hideaway 20 has none in the original.
        int Weightless(bool ask)
        {
            var bytes=p.Data.ChangedFiles().TryGetValue(BdspProject.Underground,out var b)?b:p.Files.Read(BdspProject.Underground);var a=UnityAssets.Read(UnityBundle.Read(bytes).Main);
            var weights=a.Open(a.Assets.Single(x=>x.Name=="UgPokemonData"))["table"].Items.ToDictionary(x=>x["monsno"].Int,x=>x["flagrate"].Items.Select(w=>w.Int).ToArray());
            return a.Assets.Where(x=>x.Name.StartsWith("UgEncount_",StringComparison.Ordinal)&&(ask||x.Name!="UgEncount_20")).SelectMany(x=>a.Open(x)["table"].Items.ToArray()).Sum(r=>weights[r["monsno"].Int].Skip(r["zukanflag"].Int-1).Count(w=>w==0));
        }
        int before=Weightless(false);p.Apply(p.PreviewRandom("Salvajes",new Gen5RandomizerOptions(5){Wild=Gen5SpeciesMode.Random}));int drawn=Weightless(true);p.Undo();
        C(before==0&&drawn==0,$"EveryHideawayPokemonCanAppear {before} {drawn}");
        // Starters: gift, names, rival and the question of the briefcase in ten languages, twice.
        foreach(int[] three in new[]{new[]{1,4,7},[152,155,158]})
        {
            p.Apply(p.PreviewEdits(NdsSection.Starters,new Dictionary<string,int>{["0:Starter1"]=three[0],["0:Starter2"]=three[1],["0:Starter3"]=three[2]}));
            var rival=p.Trainers().Where(t=>p.OriginalTrainers().First(o=>o.Id==t.Id).Team.Any(m=>m.Species is >=387 and <=395)&&NdsTrainerTools.Kind(t.ClassName,t.Name)!="Boss").ToArray();
            C(p.Read(NdsSection.Starters).Select(c=>c.Value).SequenceEqual(three),"StartersChange "+string.Join(", ",three.Select(s=>p.SpeciesNames[s])));
            var texts=Briefcase(p);C(texts.Count==30&&texts.All(t=>t.Text.Contains(t.Name,StringComparison.Ordinal))&&!texts.Any(t=>t.Text.Contains("Turtwig",StringComparison.Ordinal)),"TheBriefcaseSaysTheNewNames "+texts.First(t=>t.Language=="spanish").Text+" | "+texts.First(t=>t.Language=="english").Text);
        }
        var scripts=UnityAssets.Read(UnityBundle.Read(p.Data.ChangedFiles()[BdspProject.Scripts]).Main);
        C(scripts.Assets.Where(a=>a.Name is "d27r0101" or "r201" or "t02r0101").All(a=>scripts.Open(a)["Scripts"].Items.Select(s=>s["Label"].Text).Where(l=>l.StartsWith("dr_",StringComparison.Ordinal)) is var l&&l.Distinct().Count()==l.Count()),"TheSecondChangeAddsNothingToTheScripts");
        // Mesprit and Cresselia: the program of this game has them where the patch says, and a mod with others is read back.
        C(p.Files.CodeMatches(),"TheProgramIsAsMeasuredWhereThePatchChangesIt");
        // The picture of the briefcase (39 words) stopped the game with some starters: it is no longer written, and a mod that has it is still read.
        var game=p.Files.Game;C(p.Data.StartersChange&&!p.Data.StarterPictures&&p.Data.CodePatch() is null,"NewStartersDoNotChangeTheProgram");
        var picture=BdspCodePatch.Write([..BdspStarterView.Changes(game,[304,173,390],[0.7f,1.02f,1f])])!;C(picture.Length==9+39*10&&BdspCodePatch.Read(game,picture,out var none)&&none is null,"AModWithTheOldPicturesIsStillRead");
        var broken=(byte[])picture.Clone();broken[5+3*10+9]^=1;C(!BdspCodePatch.Read(game,broken,out _),"AnotherPatchIsNotTakenForThisOne");p.Reset();var pair=p.Read(NdsSection.Statics).TakeLast(2).ToArray();
        C(pair[0].Value==481&&pair[1].Value==488&&p.Data.CodePatch() is null,"TheRoamingPairIsInTheList "+pair[0].EntryName+", "+pair[1].EntryName);
        C(Refused(()=>p.PreviewEdits(NdsSection.Statics,new Dictionary<string,int>{[pair[0].Key]=488})),"TheRoamingPairMustDiffer");
        p.Apply(p.PreviewEdits(NdsSection.Statics,new Dictionary<string,int>{[pair[0].Key]=144,[pair[1].Key]=1}));C(p.Data.CodePatch() is {Length:189} two&&BdspCodePatch.Read(game,two,out var flee)&&flee!.SequenceEqual([144,1])&&p.Read(NdsSection.Statics).TakeLast(2).Select(c=>c.Value).SequenceEqual([144,1]),"TheRoamingPairChanges");
        p.Apply(p.PreviewEdits(NdsSection.Starters,new Dictionary<string,int>{["0:Starter1"]=74}));C(p.Data.CodePatch() is {Length:189},"TheStartersAddNothingToThePatchOfThePair");
        p.Reset();Trades(p,C);p.Reset();HeldItems(p,C);p.Reset();LongerLearnsets(p,C);p.Reset();Story(p,C);
        p.Reset();C(form.Count==p.ReadTrainerFields().Count,"TheFormKeepsItsFields "+form.Count);
        C(SameKeys(p),"BothGamesHaveTheSamePlaces");
    }
    private static int Other(BdspSession p,NdsCell c)=>c.Kind switch
    {
        NdsValueKind.Move=>c.Value==33?45:33,NdsValueKind.Item=>c.Value==17?26:17,NdsValueKind.Species=>c.Value==25?1:25,_=>c.Local=="Steps"?c.Value+5:c.Value<c.Max?c.Value+1:c.Value-1,
    };
    private static List<(string Language,string Name,string Text)> Briefcase(BdspSession p)
    {
        var made=p.Data.ChangedFiles();var list=new List<(string,string,string)>();var names=UnityAssets.Read(UnityBundle.Read(p.Files.Read(BdspProject.Names)).Main);int[] three=[..p.Read(NdsSection.Starters).Select(c=>c.Value)];
        foreach(string language in BdspProject.Languages)
        {
            string Text(UnityAssets a,string asset,string label)=>string.Join("",a.Open(asset)["labelDataArray"].Items.First(l=>l["labelName"].Text==label)["wordDataArray"].Items.Select(w=>w["str"].Text));
            var file=UnityAssets.Read(UnityBundle.Read(made["Message/"+language]).Main);for(int i=0;i<3;i++)list.Add((language,Text(names,language+"_ss_monsname",$"MONSNAME_{three[i]:000}"),Text(file,language+"_dp_scenario1","8-EV_POKESELECT_0"+(i+2))));
        }
        return list;
    }
    // A profile holds on both games only while their places are the same; the other game is next to this one when it is there.
    private static bool SameKeys(BdspSession p)
    {
        string other=Path.Combine(Path.GetDirectoryName(p.Files.Root)!,p.GameCode=="BD"?"Perla Reluciente":"Diamante Brillante");if(!Directory.Exists(other)){Console.WriteLine("  (la otra versión no está)");return true;}
        var q=BdspSession.Open(other,null);return q.GameCode!=p.GameCode&&Sections.All(s=>{var mine=p.Read(s).Select(c=>c.Key).ToHashSet();var theirs=q.Read(s).Select(c=>c.Key).ToHashSet();bool same=mine.SetEquals(theirs);if(!same)Console.WriteLine($"  {s}: {mine.Except(theirs).Count()} y {theirs.Except(mine).Count()} claves propias, p. ej. {mine.Except(theirs).FirstOrDefault()} {theirs.Except(mine).FirstOrDefault()}");return same;});
    }

    // ---- one option at a time ---------------------------------------------------------------------------------------------------------
    private static void Options(BdspSession game,Action<bool,string> C)
    {
        const string M=BdspProject.Masterdatas,S=BdspProject.Settings,E=BdspProject.Scripts,P=BdspProject.Personal,U=BdspProject.Underground;string[] texts=[..BdspProject.Languages.Select(l=>"Message/"+l)];var o=new Gen5RandomizerOptions(5);var d=new NdsDataOptions(5);var t=new NdsTrainerOptions(5);
        (string Name,Func<BdspSession,NdsPreview> Make,string[] Files)[] all=
        [
            ("Wild",p=>p.PreviewRandom("x",o with{Wild=Gen5SpeciesMode.Random}),[S,U]),("WildGlobal",p=>p.PreviewRandom("x",o with{Wild=Gen5SpeciesMode.SimilarBst,WildGlobalMapping=true}),[S,U]),("WildAll",p=>p.PreviewRandom("x",o with{Wild=Gen5SpeciesMode.Random,CatchEmAll=true}),[S,U]),
            ("WildThemes",p=>p.PreviewRandom("x",o with{Wild=Gen5SpeciesMode.ProgressiveBst,WildTypeThemes=true}),[S,U]),("WildLevels",p=>p.PreviewRandom("x",o with{WildLevelPercent=20}),[S,U]),
            ("Trainers",p=>p.PreviewTrainers("x",o with{Trainers=Gen5SpeciesMode.Random},t),[M]),("TrainerLevels",p=>p.PreviewTrainers("x",o with{TrainerLevelPercent=30},t),[M]),("TrainerThemes",p=>p.PreviewTrainers("x",o with{Trainers=Gen5SpeciesMode.SimilarBst,TypeThemedTrainers=true,EvenTrainers=true,LocalTrainers=true,DiverseTypes=true,EliteUnique=1},t),[M]),
            ("Metronome",p=>p.PreviewTrainers("x",o,t with{Moves=NdsTrainerMoveMode.Metronome}),[M]),("Size",p=>p.PreviewTrainers("x",o,t with{MinTeamSize=6,ExtraBoss=2}),[M]),("Items",p=>p.PreviewTrainers("x",o,t with{Items=NdsTrainerItemMode.Random,ConsumableItems=true,ItemOnlyForAce=true}),[M]),("Ai",p=>p.PreviewTrainers("x",o,t with{MaxAi=true}),[M]),
            ("Spreads",p=>p.PreviewTrainers("x",o,t with{RandomNatures=true,RandomEvs=true,ShinyPercent=30}),[M]),("Names",p=>p.PreviewTrainers("x",o,t with{ShuffleNames=true,ShuffleClassNames=true}),[M]),("Caps",p=>p.PreviewTrainers("x",o,t with{LevelCaps=[new(175,20,false),new(240,30,true)],ScaleBetweenCaps=true}),[M]),("Power",p=>p.PreviewTrainers("x",o,t with{Moves=NdsTrainerMoveMode.Random,MovePower=pk3DS.Core.Randomizers.TrainerMovePowerTable.Default,GuaranteeOffensive=true}),[M]),
            ("Starters",p=>p.PreviewRandom("x",o with{Starters=Gen5StarterMode.Random}),[E,M,..texts]),("FieldShuffle",p=>p.PreviewRandom("x",o with{FieldItems=Gen5ItemMode.Shuffle}),[E]),("Shops",p=>p.PreviewRandom("x",o with{Shops=Gen5ItemMode.Random,ShopEvolutionItems=true,ShopBattleItems=true}),[M]),
            ("Stats",p=>p.PreviewData("x",NdsSection.Pokemon,d with{Stats=NdsStatsMode.Vary,StatDeviation=30}),[P]),("Types",p=>p.PreviewData("x",NdsSection.Pokemon,d with{Types=true}),[P,U]),("Abilities",p=>p.PreviewData("x",NdsSection.Pokemon,d with{Abilities=true}),[P,M]),("Growth",p=>p.PreviewData("x",NdsSection.Pokemon,d with{StandardizeGrowth=true,SetCatchRate=200,WildHeldItems=true}),[P]),
            ("Moves",p=>p.PreviewData("x",NdsSection.Moves,d with{MovePower=true,MoveTypes=true,MoveCategories=true}),[P]),("Learnsets",p=>p.PreviewData("x",NdsSection.Learnsets,d with{Learnsets=NdsLearnsetMode.Random,StartWithFour=true,SpreadLevelsTo=70,OrderByPower=true}),[P,M]),("Egg",p=>p.PreviewData("x",NdsSection.EggMoves,d with{EggMoves=NdsLearnsetMode.Random}),[P]),
            ("NoTrade",p=>p.PreviewData("x",NdsSection.Evolutions,d with{RemoveTradeEvolutions=true}),[P]),("Easier",p=>p.PreviewData("x",NdsSection.Evolutions,d with{EasierEvolutions=true,RemoveTimeEvolutions=true,MaxEvolutionLevel=30}),[P]),("EveryLevel",p=>p.PreviewData("x",NdsSection.Evolutions,d with{EvolveEveryLevel=true}),[P]),("RandomEvolutions",p=>p.PreviewData("x",NdsSection.Evolutions,d with{RandomEvolutions=true,EvolutionThreeStages=true,EvolutionNoConvergence=true}),[P]),
            ("Machines",p=>p.PreviewData("x",NdsSection.Machines,d with{Machines=NdsMachineMode.Full}),[P]),("MachineSanity",p=>p.PreviewData("x",NdsSection.Machines,d with{MachineSanity=true,MachineFollowEvolutions=true}),[P]),("TmMoves",p=>p.PreviewData("x",NdsSection.MoveLists,d with{RandomTmMoves=true}),[P,..texts]),
            ("Statics",p=>p.PreviewData("x",NdsSection.Statics,d with{Statics=NdsStaticMode.Random,StaticLevelPercent=20}),[E]),("Trades",p=>p.PreviewData("x",NdsSection.Trades,d with{TradeGiven=true,TradeRequested=true}),[M,E,BdspProject.UiTables,..texts]),("TradesGiven",p=>p.PreviewData("x",NdsSection.Trades,d with{TradeGiven=true}),[M,..texts]),("TradeItems",p=>p.PreviewData("x",NdsSection.Trades,d with{TradeItems=true}),[M]),("AnyTrade",p=>p.PreviewTweaks(new(){TradeAnyPokemon=true}),[E,BdspProject.UiTables]),("SecretTrades",p=>p.PreviewTweaks(new(){SwitchChanges=BdspChange.SecretTrades}),texts),
            ("KeepItems",p=>p.PreviewTweaks(new(){PersistentItems=true}),[]),("Repel",p=>p.PreviewTweaks(new(){EndlessRepel=true}),[P,M,..texts]),("EndlessCure",p=>p.PreviewTweaks(new(){EndlessCure=true}),[P,M,..texts]),("Experience",p=>p.PreviewTweaks(new(){ExperiencePercent=250}),[]),("Doubles",p=>p.PreviewTrainers("x",o,t with{DoubleChance=50}),[M]),("Variants",p=>p.PreviewTrainers("x",o with{Trainers=Gen5SpeciesMode.SimilarBst,TeamVariants=4},t with{NoEarlyEvolutions=true,MiddleStageLevel=20}),[M]),("WildPlace",p=>p.PreviewRandom("x",o with{Wild=Gen5SpeciesMode.Random,WildArea=NdsWildArea.Place,NoEarlyWildEvolutions=true}),[S,U]),
            ("EndlessCandy",p=>p.PreviewTweaks(new(){EndlessCandy=true}),[P,M,..texts]),("PlayerCaps",p=>p.PreviewTweaks(new(){PlayerLevelCaps="16,30,38,46,54,58,65,81,100"}),[]),("Shiny",p=>p.PreviewTweaks(new(){ShinyRolls=16}),[]),("Digging",p=>p.PreviewTweaks(new(){DiggingBans="11,12,45"}),[BdspProject.Digging]),("DiggingStones",p=>p.PreviewTweaks(new(){DiggingAdds="23,62,63,64,65"}),[BdspProject.Digging,P,..texts]),("BadgeShop",p=>p.PreviewTweaks(new(){BadgeShop="2,4,5,6"}),[P,M]),("SinglePurchase",p=>p.PreviewTweaks(new(){SinglePurchase=true,UnlimitedItems="4,50"}),[BdspProject.UiTables,..texts]),("ItemPrices",p=>p.PreviewData("x",NdsSection.Items,d with{ItemPriceLow=50,ItemPriceHigh=200,ItemPoints=true}),[P]),("Pickup",p=>p.PreviewData("x",NdsSection.Pickup,d with{PickupItems=Gen5ItemMode.Even,PickupNoBad=true}),[M]),("PickupShuffle",p=>p.PreviewData("x",NdsSection.Pickup,d with{PickupItems=Gen5ItemMode.Shuffle}),[M]),("Remember",p=>p.PreviewTweaks(new(){RememberMoves=true}),[BdspProject.UiTables,..texts]),("SmallChanges",p=>p.PreviewTweaks(new(){SwitchChanges=BdspSmallChange.All.Aggregate(BdspChange.None,(a,c)=>a|c.Key)}),[E,BdspProject.Settings,BdspProject.Underground,..texts]),("Rename",p=>p.PreviewTweaks(new(){RenameInMenu=true}),[BdspProject.UiTables,..texts]),("LongerLearnsets",p=>p.PreviewData("x",NdsSection.Learnsets,d with{Learnsets=NdsLearnsetMode.Random,LearnExpandTo=25}),[P,M]),("Hatching",p=>p.PreviewTweaks(new(){FastEggHatching=true}),[P]),("NoEffort",p=>p.PreviewTweaks(new(){NoEvYields=true}),[P]),("Catch",p=>p.PreviewTweaks(new(){GuaranteedCatch=true}),[P]),("Prices",p=>p.PreviewTweaks(new(){BalancedPrices=true}),[P]),("Candy",p=>p.PreviewTweaks(new(){CheapRareCandy=true}),[P,M]),
        ];
        var lines=new System.Collections.Concurrent.ConcurrentBag<(string,bool,string)>();foreach(var s in Sections)game.Read(s);
        Parallel.ForEach(all,new ParallelOptions{MaxDegreeOfParallelism=4},x=>
        {
            var p=game.Clean();try{var made=x.Make(p);p.Apply(made);var files=p.Data.ChangedFiles().Keys.Order().ToArray();string bad=Problems(p);lines.Add((x.Name,made.Result.Changes.Count>0&&files.ToHashSet().SetEquals(x.Files)&&bad=="",$"{made.Result.Changes.Count} cambios en {string.Join(", ",files)} {bad}"));}
            catch(Exception e){lines.Add((x.Name,false,e.GetType().Name+": "+e.Message+" "+e.StackTrace?.Split('\n').FirstOrDefault(l=>l.Contains("Bdsp"))?.Trim()));}
        });
        foreach(var (name,ok,text) in lines.OrderBy(l=>l.Item1))C(ok,"Option_"+name+" "+text);
        // Natures, EVs and shinies.
        {
            var p=game.Clean();p.Apply(p.PreviewTrainers("x",o,t with{RandomNatures=true,RandomEvs=true,ShinyPercent=30}));var rows=p.ReadTrainerFields().GroupBy(c=>c.Entry).ToDictionary(g=>g.Key,g=>g.ToDictionary(c=>c.Local,c=>c.Value));var was=game.Clean().ReadTrainerFields().ToDictionary(c=>c.Key,c=>c.Value);
            var mons=p.Trainers().SelectMany(x=>Enumerable.Range(0,x.Team.Count).Select(i=>(x.Id,i))).ToArray();int[] sums=[..mons.Select(m=>Enumerable.Range(0,6).Sum(e=>rows[m.Id][$"P{m.i}.EV{e}"]))];double shiny=mons.Average(m=>p.Data.IsShinyTrainer(m.Id,m.i)?1.0:0);
            C(sums.All(x=>x==508)&&mons.Select(m=>rows[m.Id][$"P{m.i}.Nature"]).Distinct().Count()==25&&(mons.Length<200||shiny is >.2 and <.4)&&p.ReadTrainerFields().Where(c=>!c.Local.Contains(".EV")&&!c.Local.Contains(".Nature")).All(c=>was[c.Key]==c.Value),$"TrainersGetNaturesEvsAndShinies ({mons.Length} Pokémon, {shiny:P0} shiny)");
            string json=System.Text.Json.JsonSerializer.Serialize(new NdsTrainerOptions(1));C(!json.Contains("RandomNatures")&&!json.Contains("RandomEvs")&&!json.Contains("ShinyPercent"),"TheNewTrainerOptionsAreWrittenOnlyWhenUsed");
        }
        // «6 Pokémon» of the cap table: only the marked trainer grows, whatever the general maximum; «Máx. 3» goes first.
        {
            var original=game.Clean().Trainers().ToDictionary(x=>x.Id,x=>x.Team.Count);Dictionary<int,Gen5Trainer> Caps(params NdsTrainerLevelCap[] caps){var p=game.Clean();p.Apply(p.PreviewTrainers("x",o,t with{LevelCaps=caps,MaxTeamSize=5}));return p.Trainers().ToDictionary(x=>x.Id);}
            var six=Caps(new NdsTrainerLevelCap(240,30,false){Six=true},new NdsTrainerLevelCap(243,40,true){Six=true},new(175,16,false));
            C(original[240]<6&&six[240].Team.Count==6&&six[240].Team.All(m=>m.Level==30&&m.Species>0&&m.Moves.Any(v=>v>0))&&six[243].Team.Count==3&&six[175].Team.Count==original[175]&&original.All(x=>x.Key==240||x.Key==243||six[x.Key].Team.Count==Math.Min(5,x.Value)),"SixPokemonForTheMarkedTrainers");
            C(!System.Text.Json.JsonSerializer.Serialize(new NdsTrainerLevelCap(1,2,false)).Contains("Six")&&System.Text.Json.JsonSerializer.Deserialize<NdsTrainerLevelCap>(System.Text.Json.JsonSerializer.Serialize(new NdsTrainerLevelCap(1,2,false){Six=true}))!.Six,"SixPokemonIsWrittenOnlyWhenOn");
        }
        bool Refused(Func<BdspSession,NdsPreview> f){try{f(game.Clean());return false;}catch(ArgumentException){return true;}}
        C(Refused(p=>p.PreviewTweaks(new(){ExperiencePercent=5}))&&Refused(p=>p.PreviewTweaks(new(){ExperiencePercent=1001}))&&Refused(p=>p.PreviewRandom("x",o with{Trainers=Gen5SpeciesMode.Random,TeamVariants=5}))&&Refused(p=>p.PreviewRandom("x",o with{RandomStarterItem=true,Starters=Gen5StarterMode.Random})),"WhatTheseGamesLackIsRefused");
    }

    /// <summary>A trade asks for the same Pokémon in the table, the script, the window and the dialogue; with the tweak, for none, and the program agrees.</summary>
    /// <summary>The languages whose dialogue still says the original Pokémon of a trade or the one it gives now.</summary>
    private static string[] Secret(BdspSession p,string[] labels,string[] files)
    {
        var all=p.Data.ChangedFiles();var names=UnityAssets.Read(UnityBundle.Read(p.Files.Read(BdspProject.Names)).Main);int[] given=[..p.Read(NdsSection.Trades).Where(c=>c.Local=="Given").Select(c=>c.Value)],asked=[..p.Read(NdsSection.Trades).Where(c=>c.Local=="Requested").Select(c=>c.Value)],first=[63,441,93,129];
        return [..BdspProject.Languages.Where(l=>
        {
            var own=names.Open(names.Assets.Single(x=>x.Name==l+"_ss_monsname"))["labelDataArray"].Items;string Name(int s)=>own.Single(n=>n["labelName"].Text==$"MONSNAME_{s:000}")["wordDataArray"][0]["str"].Text;var a=UnityAssets.Read(UnityBundle.Read(all["Message/"+l]).Main);
            return labels.Select((t,i)=>(Trade:i,Text:string.Join(" ",a.Open(a.Assets.Single(x=>x.Name==l+"_dp_scenario"+files[i]))["labelDataArray"].Items.Where(x=>x["labelName"].Text.StartsWith(t[..^2],StringComparison.Ordinal)).SelectMany(x=>x["wordDataArray"].Items).Select(w=>w["str"].Text))))
                .Any(x=>new[]{given[x.Trade],first[x.Trade]}.Where(s=>s!=asked[x.Trade]).Any(s=>x.Text.Contains(Name(s),StringComparison.Ordinal)));
        })];
    }
    private static void Trades(BdspSession p,Action<bool,string> C)
    {
        string[] scripts=["c03r0201","c04r0301","c09r0101","w226r0101"],labels=["73-msg_c03r0201_girl3_01","9-msg_c04r0301_babyboy1_01","196-msg_c09r0101_woman2_01","63-msg_w226r0101_01_03"],files=["1","2","2","3"];
        // From the files that are written, not from the session.
        (int[] Script,int[] Window,string[] Texts) Made(string language)
        {
            var changed=p.Data.ChangedFiles();UnityValue Open(string file,string asset){var a=UnityAssets.Read(UnityBundle.Read(changed.TryGetValue(file,out var b)?b:p.Files.Read(file)).Main);return a.Open(a.Assets.Single(x=>x.Name==asset));}
            return ([..scripts.Select(s=>new BdspScript(Open(BdspProject.Scripts,s)).TradeAsks())],[..Open(BdspProject.UiTables,"UIDatabase")["BoxOpenParam"].Items.Skip(15).Take(4).Select(b=>b["MonsNo"][0].Int)],
                [..labels.Select((l,i)=>string.Join(" ",Open("Message/"+language,language+"_dp_scenario"+files[i])["labelDataArray"].Items.Single(x=>x["labelName"].Text==l)["wordDataArray"].Items.Select(w=>w["str"].Text)))]);
        }
        int[] Asked()=>[..p.Read(NdsSection.Trades).Where(c=>c.Local=="Requested").Select(c=>c.Value)];
        var first=Made("spanish");C(first.Script.SequenceEqual([66,418,308,456])&&first.Window.SequenceEqual(first.Script)&&Asked().SequenceEqual(first.Script)&&!p.Data.TradesTakeAny&&p.Data.CodePatch() is null,"TheOriginalTradesAgree "+string.Join(" | ",first.Texts));
        // The second trade asks for what the first gave and the other way round: names must not be mixed.
        p.Apply(p.PreviewEdits(NdsSection.Trades,new Dictionary<string,int>{["0:Requested"]=63,["0:Given"]=66,["1:Requested"]=25,["2:Requested"]=133,["3:Requested"]=7}));
        var other=Made("spanish");C(other.Script.SequenceEqual([63,25,133,7])&&other.Window.SequenceEqual(other.Script)&&Asked().SequenceEqual(other.Script)&&p.Data.CodePatch() is null,"AskingForAnotherChangesEveryPlace");
        C(other.Texts.Select((t,i)=>t.Contains(p.SpeciesNames[other.Script[i]],StringComparison.Ordinal)&&(i==0||!t.Contains(p.SpeciesNames[first.Script[i]],StringComparison.Ordinal))).All(x=>x)&&other.Texts[0].Contains("Machop",StringComparison.Ordinal),"TheDialogueSaysTheNewNames "+string.Join(" | ",other.Texts));
        var all=p.Data.ChangedFiles();var silent=BdspProject.Languages.Where(l=>
        {
            var names=UnityAssets.Read(UnityBundle.Read(p.Files.Read(BdspProject.Names)).Main);var own=names.Open(names.Assets.Single(x=>x.Name==l+"_ss_monsname"))["labelDataArray"].Items;var a=UnityAssets.Read(UnityBundle.Read(all["Message/"+l]).Main);
            return !labels.Select((t,i)=>string.Join(" ",a.Open(a.Assets.Single(x=>x.Name==l+"_dp_scenario"+files[i]))["labelDataArray"].Items.Single(x=>x["labelName"].Text==t)["wordDataArray"].Items.Select(w=>w["str"].Text)).Contains(own.Single(n=>n["labelName"].Text==$"MONSNAME_{other.Script[i]:000}")["wordDataArray"][0]["str"].Text,StringComparison.Ordinal)).All(x=>x);
        }).ToArray();C(silent.Length==0,"TheTenLanguagesSayTheNewNames "+string.Join(", ",silent));
        p.Apply(p.PreviewTweaks(new(){TradeAnyPokemon=true}));var any=Made("english");
        C(any.Script.All(s=>s==0)&&any.Window.All(s=>s==0)&&p.Data.TradesTakeAny&&Asked().SequenceEqual(other.Script)&&p.Data.CodePatch() is {Length:19} patch&&BdspCodePatch.Read(p.Files.Game,patch,out var none)&&none is null,"AnyPokemonIsTaken "+string.Join(" | ",any.Texts));
        var bad=p.Data.CodePatch()!;bad[11]^=1;C(!BdspCodePatch.Read(p.Files.Game,bad,out _),"AnotherPatchInTheTradesIsNotTaken");
        p.Apply(p.PreviewEdits(NdsSection.Trades,new Dictionary<string,int>{["1:Requested"]=1}));C(Made("english") is var still&&still.Script.All(s=>s==0)&&still.Window.All(s=>s==0),"ALaterEditKeepsTakingAny");
        // Kept to itself: the one given is no longer named in any language, a later edit keeps it so and undoing brings it back.
        p.Apply(p.PreviewTweaks(new(){SwitchChanges=BdspChange.SecretTrades}));C(Secret(p,labels,files) is var told&&told.Length==0,"SecretTradesInTenLanguages "+string.Join(", ",told));
        C(Made("spanish").Texts.Select((x,i)=>x.Contains(p.SpeciesNames[Asked()[i]],StringComparison.Ordinal)&&x.Contains("Pokémon",StringComparison.Ordinal)).All(x=>x),"SecretTradesStillAsk "+string.Join(" | ",Made("spanish").Texts));
        C(p.PreviewTweaks(new(){SwitchChanges=BdspChange.SecretTrades}).Result.Changes.Count==0,"SecretTradesOnlyOnce");
        p.Apply(p.PreviewEdits(NdsSection.Trades,new Dictionary<string,int>{["2:Given"]=25,["3:Requested"]=10}));C(Secret(p,labels,files).Length==0&&Made("spanish").Texts[3].Contains(p.SpeciesNames[10],StringComparison.Ordinal),"ALaterEditKeepsTheSecret");
        p.Undo();p.Undo();
        p.Undo();p.Undo();var back=Made("spanish");C(back.Script.SequenceEqual(other.Script)&&back.Window.SequenceEqual(other.Script)&&p.Data.CodePatch() is null,"UndoBringsTheSpeciesBack");
        p.Undo();C(p.Data.ChangedFiles().Count==0,"UndoLeavesTheOriginal");
    }

    /// <summary>Held items come back: only the program changes, whole or not at all, next to the other patches, and a mod with it is read back.</summary>
    private static void HeldItems(BdspSession p,Action<bool,string> C)
    {
        var game=p.Files.Game;p.Apply(p.PreviewTweaks(new(){PersistentItems=true}));var patch=p.Data.CodePatch()!;
        C(p.Data.ItemsReturn&&p.Data.ChangedFiles().Count==0&&patch.Length==9+11*10&&BdspCodePatch.Read(game,patch,out var none,out bool back,out _)&&back&&none is null,"HeldItemsComeBackWithOnlyAPatch");
        var bad=(byte[])patch.Clone();bad[5+3*10+9]^=1;C(!BdspCodePatch.Read(game,bad,out _)&&!BdspCodePatch.Read(game,[..patch[..5],..patch[15..]],out _),"HalfOfThatPatchIsNotTaken");
        string folder=Path.Combine(Path.GetTempPath(),"bdsp-items-"+Guid.NewGuid().ToString("N"));
        try
        {
            foreach(bool console in new[]{false,true})
            {
                string made=Path.Combine(folder,console?"sd":"ryujinx");p.Export(made,console);var mod=p.Files.Over(made);
                C(mod is{OtherPatches:0}&&p.Data.Over(mod).FindTweaks() is{PersistentItems:true}found&&found==new NdsTweakOptions{PersistentItems=true}&&File.ReadAllText(Path.Combine(made,"LEEME.txt")).Contains("objetos equipados",StringComparison.Ordinal),"AModWithOnlyThePatchIsReadBack "+(console?"consola":"Ryujinx"));
            }
        }
        finally{if(Directory.Exists(folder))Directory.Delete(folder,true);}
        p.Apply(p.PreviewEdits(NdsSection.Starters,new Dictionary<string,int>{["0:Starter1"]=74}));p.Apply(p.PreviewTweaks(new(){TradeAnyPokemon=true}));
        C(p.Data.CodePatch() is{}all&&all.Length==9+(1+11)*10&&BdspCodePatch.Read(game,all,out _,out bool still,out _)&&still,"HeldItemsStayNextToTheOtherPatches");
        p.Undo();p.Undo();p.Undo();C(!p.Data.ItemsReturn&&p.Data.CodePatch() is null&&p.Data.FindTweaks() is null,"UndoTakesThePatchAway");
    }
    private static HashSet<string> Places(byte[] patch)=>[..Enumerable.Range(0,(patch.Length-9)/10).Select(w=>Convert.ToHexString(patch,5+w*10,4))];
    /// <summary>What needs code of its own: each one alone and all together are written, read back from a mod and undone, and half of one is not taken.</summary>
    private static void Extras(BdspSession p,Action<bool,string> C)
    {
        const string caps="16,30,38,46,54,58,65,81,100";var game=p.Files.Game;
        NdsTweakOptions[] each=[new(){EndlessRepel=true},new(){EndlessCandy=true},new(){PlayerLevelCaps=caps},new(){ShinyRolls=2},new(){ShinyRolls=128},new(){RememberMoves=true},new(){RenameInMenu=true},new(){RememberMoves=true,RenameInMenu=true},new(){EndlessCure=true},new(){ExperiencePercent=10},new(){ExperiencePercent=1000},..BdspSmallChange.All.Select(c=>new NdsTweakOptions{SwitchChanges=c.Key}),
            new(){EndlessRepel=true,EndlessCandy=true,EndlessCure=true,ExperiencePercent=250,PlayerLevelCaps="5,5,20,20,20,50,60,70,100",ShinyRolls=8,RememberMoves=true,RenameInMenu=true,SwitchChanges=BdspSmallChange.All.Aggregate(BdspChange.None,(a,c)=>a|c.Key)}];int[] words=[62+23,4+23+16,104,4,4,257,257,257,39+23,3,3,2,3,2,0,1,2,49,47,11,61,0,2,0,0,0,0,2,2,0,2,1,2,0,2,24,1,689+23+16];
        for(int i=0;i<each.Length;i++)
        {
            p.Apply(p.PreviewTweaks(each[i]));if(words[i]==0){C(p.Data.CodePatch() is null&&p.Data.Extras==new BdspExtras()&&p.Data.FindTweaks()==each[i]&&p.Data.ChangedFiles().Count==(each[i].SwitchChanges==BdspChange.SecretTrades?BdspProject.Languages.Count():1)&&p.Data.Tweaks(each[i]).Changes.Count==0,$"Extras_{i}_IsOnlyData {each[i].SwitchChanges}");p.Undo();C(p.Data.FindTweaks() is null,$"Extras_{i}_IsUndone");continue;}
            var patch=p.Data.CodePatch()!;bool read=BdspCodePatch.Read(game,patch,out _,out bool items,out var found);
            C(read&&!items&&found==p.Data.Extras&&patch.Length==9+words[i]*10&&p.Data.FindTweaks()==each[i],$"Extras_{i}_AreReadBack {found}");
            // Each word of the patch counts: another value or a missing one is another patch.
            // Without the only word of a change, the patch is the one of all the others.
            bool Fewer(byte[] less)=>BdspCodePatch.Read(game,less,out _,out bool _,out var rest)&&!(rest with{Changes=found.Changes}==found&&(found.Changes&~rest.Changes) is BdspChange.NoExpShare or BdspChange.NoBlur or BdspChange.EndlessWall);
            bool any=Enumerable.Range(0,words[i]).Where(w=>w%7==0||words[i]<20).Any(w=>{var bad=(byte[])patch.Clone();bad[5+w*10+9]^=0x40;return BdspCodePatch.Read(game,bad,out _)||Fewer([..patch[..(5+w*10)],..patch[(15+w*10)..]]);});
            C(!any,$"Extras_{i}_HalfOfItIsNotTaken");
            // The objects of a mod made before they were key items: the same patch without what keeps the shop to one of each.
            if(each[i]==new NdsTweakOptions{EndlessRepel=true}||each[i]==new NdsTweakOptions{EndlessCandy=true}||each[i]==new NdsTweakOptions{EndlessCure=true})
            {
                p.Undo();p.Apply(p.PreviewTweaks(new(){ShinyRolls=2}));var rolls=Places(p.Data.CodePatch()!);p.Undo();p.Apply(p.PreviewTweaks(each[i]));
                var others=each.Take(9).Where(o=>o!=each[i]&&(o.EndlessRepel||o.EndlessCandy||o.EndlessCure)).ToArray();p.Undo();p.Apply(p.PreviewTweaks(others[0]));var shared=Places(p.Data.CodePatch()!);p.Undo();p.Apply(p.PreviewTweaks(each[i]));
                byte[] old=[..patch[..5],..Enumerable.Range(0,words[i]).Select(w=>patch[(5+w*10)..(15+w*10)]).Where(w=>!shared.Contains(Convert.ToHexString(w[..4]))).SelectMany(w=>w),..patch[^4..]];
                C(old.Length==9+(words[i]-23)*10&&BdspCodePatch.Read(game,old,out _,out bool _,out var before)&&before==found&&!rolls.Overlaps(shared),$"Extras_{i}_OlderModsAreRead");
                // And the candy of a mod made before it asked how many levels to raise: the words of the candy itself are the first ones.
                if(each[i].EndlessCandy)
                {
                    var asks=BdspOwnCode.Changes(game,new(){SeveralCandies=true}).Select(w=>w.Place).ToHashSet();var candy=BdspOwnCode.Changes(game,new(){EndlessCandy=true}).Select(w=>w.Place).ToHashSet();
                    byte[] one=[..patch[..5],..Enumerable.Range(0,words[i]).Select(w=>patch[(5+w*10)..(15+w*10)]).Where(w=>!asks.Contains((int)Convert.ToUInt32(Convert.ToHexString(w[..4]),16)-0x100)).SelectMany(w=>w),..patch[^4..]];
                    C(asks.Count==16&&!asks.Overlaps(candy)&&one.Length==9+(words[i]-16)*10&&BdspCodePatch.Read(game,one,out _,out bool _,out var single)&&single==found,$"Extras_{i}_TheCandyOfOlderModsIsRead");
                }
            }
            if(i<each.Length-1)p.Undo();
        }
        // Everything is on: the flags that keep each legendary Pokémon away are only lowered, Spear Pillar gets ready again, and nothing else of the scripts moves.
        {
            var now=UnityAssets.Read(UnityBundle.Read(p.Data.ChangedFiles()[BdspProject.Scripts]).Main);var was=UnityAssets.Read(UnityBundle.Read(p.Files.Read(BdspProject.Scripts)).Main);var differ=new List<string>();int lowered=0,more=0;
            string Say(UnityValue c)=>string.Join(' ',(c.IsList?c:c["Arg"]).Items.Select(a=>a["argType"].Int+":"+a["data"].Int));
            foreach(var a in was.Assets)
            {
                if(!was.Open(a).FieldNames.Contains("Scripts"))continue;
                foreach(var (x,y) in was.Open(a)["Scripts"].Items.Zip(now.Open(now.Assets.Single(b=>b.Id==a.Id))["Scripts"].Items))
                {
                    string[] before=[..x["Commands"].Items.Select(Say)],after=[..y["Commands"].Items.Select(Say)];if(before.SequenceEqual(after))continue;
                    differ.Add(x["Label"].Text);more+=after.Length-before.Length;lowered+=before.Zip(after).Count(z=>z.First.StartsWith("0:41 3:",StringComparison.Ordinal)&&z.Second=="0:43"+z.First[4..]);
                }
            }
            Console.WriteLine("  guiones: "+string.Join(", ",differ));string[] caught=[..differ.Where(d=>d.EndsWith("_capture_ng",StringComparison.Ordinal))];
            // The events and the days: one answer in each place, without adding or taking commands.
            string[] events=["ev_t03_madam","ev_t03_gentleman","ev_t01r0202_is_put_tenkainofue","ev_05r0116_flag_change_tenkainofue","ev_05r0116_is_put_tenkainofue","pos_tenkainofue_main","ev_fld_item_307_is","ev_c02_check_c02r0401_entry","ev_c02r0401_flag_change_check2","ev_c02r0401_flag_change_check3","ev_d30r0101_flag_change","ev_r224_flag_change","ev_d18_flag_change","ev_d02_flag_change","ev_d25r0106_sppoke_01"];
            C(differ.Where(events.Contains).Order().SequenceEqual(events.Order()),"TheEventsChangeWhereTheyAskAndNowhereElse");differ.RemoveAll(events.Contains);
            // Eight places; the script of one of them is twice in the game, and both copies change.
            C(caught.Distinct().Count()==8&&caught.Length==9&&lowered==9&&differ.Count(d=>d.EndsWith("_scene_04",StringComparison.Ordinal))==2&&differ.Contains("ev_d31r0101_tokkun_02_00")&&differ.Except(["_pc_kaifuku_yes","ev_pc_kaihuku_after","gold_pc_kaihuku_02"]).Count()==11&&differ.Count==15&&more==2*2+1-1-22,"OnlyTheLegendariesAndTheTrainingChangeInTheScripts "+differ.Count+" "+lowered+" "+more);
        }
        // The menu: two rows after the 112 of the game, and their texts, with an index of their own, in ten languages; doing it again adds nothing.
        UnityValue Open(string file,string asset)=>UnityAssets.Read(UnityBundle.Read(p.Data.ChangedFiles()[file]).Main).Open(asset);string Text(UnityValue row)=>string.Join("",row["wordDataArray"].Items.Select(w=>w["str"].Text));
        var rows=Open(BdspProject.UiTables,"UIDatabase")["ContextMenu"].Items;C(rows.Count==114&&rows[112]["MessageLabel"].Text=="SS_pokelist_60"&&rows[113]["MessageLabel"].Text=="SS_pokelist_61"&&rows.Skip(112).All(r=>r["MessageFile"].Text=="ss_pokelist"),"TheMenuHasTwoMoreRows");
        var said=BdspProject.Languages.Select(l=>
        {
            var list=Open("Message/"+l,l+"_ss_pokelist")["labelDataArray"].Items;var bags=Open("Message/"+l,l+"_ss_bag")["labelDataArray"].Items;var bag=bags.Single(x=>x["labelName"].Text=="DP_menu_msg2_2255_01");var off=Open("Message/"+l,l+"_dp_scenario3")["labelDataArray"].Items.Single(x=>x["labelName"].Text=="91-msg_spray_01");
            bool ok=list.Select((x,i)=>x["labelIndex"].Int==i&&x["arrayIndex"].Int==i).All(x=>x)&&list.Count(x=>x["labelName"].Text is "SS_pokelist_60" or "SS_pokelist_61")==2&&Text(bag)==Text(off)&&Text(bag).Length>0&&bags.TakeLast(2).Contains(bag)&&bags.TakeLast(2).Select((x,i)=>x["labelIndex"].Int==bags.Count-2+i&&x["arrayIndex"].Int==bags.Count-2+i).All(x=>x)&&Text(bags.Single(x=>x["labelName"].Text=="SS_bag_111"))!=Text(bag);
            return (Ok:ok,Line:$"{l}: {Text(list[^2])} / {Text(list[^1])} / {Text(bag)}");
        }).ToArray();foreach(var line in said)Console.WriteLine("  "+line.Line);C(said.All(x=>x.Ok),"TheTenLanguagesHaveTheTexts");
        // The candy and the repellent: the row of the Rare Candy or the Max Repel with its own number, valid, not for sale nor to be held; sold once in every shop, never drawn; named and described in ten languages with letters each one already has.
        foreach(var (from,slot,price,title) in new[]{(50,124,4800,"Caramelo Infinito"),(77,125,700,"Repelente Infinito"),(77,123,700,"Cura Infinita")})
        {
        var goods=Open(BdspProject.Personal,"ItemTable")["Item"];var (rare,jar)=(goods[from],goods[slot]);C(jar["no"].Int==slot&&jar["price"].Int==10&&(jar["flags0"].Int&0x80000042)==2&&jar["fld_pocket"].Int==8&&goods.Items.Count(r=>r["fld_pocket"].Int==8&&r["sort"].Int==jar["sort"].Int)==1&&rare["price"].Int==price&&jar.FieldNames.Except(slot==123?["no","price","flags0","fld_pocket","sort","iconid"]:["no","price","flags0","fld_pocket","sort"]).All(f=>jar[f].Int==rare[f].Int)&&goods.Items.Select((r,i)=>r["no"].Int==i).All(x=>x)&&(slot!=123||jar["iconid"].Int==goods[44]["iconid"].Int),$"Item_{slot}_WorksAsTheOneItIsLike");
        C(p.Read(NdsSection.Shops).Where(c=>c.Value==slot).ToArray() is{Length:1}sold&&sold[0].EntryName.StartsWith("Todas las tiendas",StringComparison.Ordinal)&&p.ItemNames[slot]==title,$"EveryShopSellsItem_{slot}_Once");
        foreach(string l in BdspProject.Languages)
        {
            var before=UnityAssets.Read(UnityBundle.Read(p.Files.Read("Message/"+l)).Main);var letters=before.Assets.Where(a=>a.Name.Contains("ss_item",StringComparison.Ordinal)||a.Name.Contains("dp_scenario",StringComparison.Ordinal)||a.Name.Contains("ss_",StringComparison.Ordinal)).SelectMany(a=>before.Open(a)["labelDataArray"].Items).SelectMany(r=>r["wordDataArray"].Items).SelectMany(w=>w["str"].Text).ToHashSet();
            string[] forms=["ss_itemname","ss_itemname_acc","ss_itemname_classified","ss_itemname_acc_classified","ss_itemname_plural","ss_itemname_plural_classified","ss_iteminfo"];var made=UnityAssets.Read(UnityBundle.Read(p.Data.ChangedFiles()["Message/"+l]).Main);
            var rows1=forms.Select(f=>made.Open(l+"_"+f)["labelDataArray"].Items).ToArray();var mine=rows1.Select(r=>r[slot]).ToArray();string all=string.Join("|",mine.Select(Text));
            string[] added=[..Open("Message/"+l,l+"_ss_pokelist")["labelDataArray"].Items.TakeLast(2).Select(Text)];string none=new([..(all+string.Concat(added)).Where(c=>c!='|'&&!letters.Contains(c)).Distinct()]);
            C(none==""&&mine.All(r=>r["labelIndex"].Int==slot&&r["arrayIndex"].Int==slot&&r["wordDataArray"].Items.All(w=>w["strWidth"].Float<=760))&&mine.Take(6).All(r=>r["labelName"].Text=="ITEMNAME_"+slot)&&mine[6]["labelName"].Text=="ITEMINFO_"+slot,$"Item_{slot}_IsNamed_{l} "+Text(mine[0])+" "+none);
        }
        p.Apply(p.PreviewRandom("Tiendas",new Gen5RandomizerOptions(3){Shops=Gen5ItemMode.Random,FieldItems=Gen5ItemMode.Random}));C(p.Read(NdsSection.Shops).Count(c=>c.Value==slot)==1&&p.Read(NdsSection.FieldItems).All(c=>c.Value!=slot),$"Item_{slot}_IsNeverDrawn");p.Undo();
        }
        C(p.PreviewTweaks(each[^1]).Result.Changes.Count==0&&p.PreviewTweaks(new(){ShinyRolls=16,PlayerLevelCaps=caps}).Result.Changes.Count==2,"DoingItAgainAddsNothing");
        p.Apply(p.PreviewTweaks(new(){PersistentItems=true,TradeAnyPokemon=true}));p.Apply(p.PreviewEdits(NdsSection.Statics,p.Read(NdsSection.Statics).TakeLast(2).Select((c,i)=>(c.Key,Value:i==0?144:1)).ToDictionary(x=>x.Key,x=>x.Value)));
        string folder=Path.Combine(Path.GetTempPath(),"bdsp-extras-"+Guid.NewGuid().ToString("N"));
        try
        {
            foreach(bool console in new[]{false,true})
            {
                string made=Path.Combine(folder,console?"sd":"ryujinx");p.Export(made,console);var mod=p.Files.Over(made);
                C(mod is{OtherPatches:0}&&p.Data.Over(mod).FindTweaks()==each[^1] with{PersistentItems=true,TradeAnyPokemon=true}&&File.ReadAllText(Path.Combine(made,"LEEME.txt")) is var help&&new[]{"Repelente Infinito","Caramelo Infinito","topes de nivel","1 entre 512","menú de cada","el afecto"}.All(t=>help.Contains(t,StringComparison.Ordinal)),"AModWithEverythingIsReadBack "+(console?"consola":"Ryujinx"));
            }
        }
        finally{if(Directory.Exists(folder))Directory.Delete(folder,true);}
        p.Undo();p.Undo();p.Undo();C(p.Data.CodePatch() is null&&p.Data.ChangedFiles().Count==0&&p.Data.FindTweaks() is null,"UndoTakesTheExtrasAway");
        bool Refused(NdsTweakOptions o){try{p.PreviewTweaks(o);return false;}catch(ArgumentException){return true;}}
        C(new[]{"16,30","16,30,38,46,54,58,65,81,101","16,30,20,46,54,58,65,81,100","0,30,38,46,54,58,65,81,100","a,30,38,46,54,58,65,81,100"}.All(t=>Refused(new(){PlayerLevelCaps=t}))&&Refused(new(){ShinyRolls=1025})&&Refused(new(){ShinyRolls=-1})&&Refused(new(){ShinyRolls=1}),"ImpossibleCapsAndRollsAreRefused");
        int[] own=p.Data.LeaderLevels();C(own.SequenceEqual([14,22,30,30,36,39,42,49,66]),"TheProposedCapsAreTheLeaders "+string.Join(", ",own));
    }
    /// <summary>What is found by digging: names, bans, the way back, the mod that is written and what would leave a wall that cannot be filled.</summary>
    internal static void Digging(BdspSession game,Action<bool,string> C)
    {
        var p=game.Clean();var added=p.Data.Buried().Where(b=>b.Added).ToArray();var all=p.Data.Buried().Where(b=>!b.Added).ToArray();var groups=all.GroupBy(b=>b.Group).ToDictionary(g=>g.Key,g=>g.Count());
        C(added.Select(b=>b.Item).SequenceEqual([110,107,108,109,849,537,235,322,323])&&p.Data.BuriedAdds.Count==0&&all.Length==60&&groups["Gemas"]==10&&groups["Piedras evolutivas"]==6&&groups["Fósiles"]==7&&groups["Tablas"]==17&&all.All(b=>b.Name.Length>0&&b.Weights.Count==6)&&p.Data.BuriedBans.Count==0,"Digging_Everything "+string.Join(", ",all.Select(b=>$"{b.Id}:{b.Item}:{b.Name}"))+" · "+string.Join(',',p.Data.BuriedBans));
        string Only(Func<BdspBuried,bool> comes)=>string.Join(',',all.Where(b=>!comes(b)).Select(b=>b.Id));
        string evolution=Only(b=>b.Group=="Piedras evolutivas"),spheres=Only(b=>b.Item==0||b.Group=="Piedras evolutivas");
        foreach(var (bans,left) in new[]{(evolution,6),(spheres,16),("45,11,11, 12",57)})
        {
            var made=p.PreviewTweaks(new(){DiggingBans=bans});p.Apply(made);
            C(made.Result.Changes.Count==60-left&&p.Data.BuriedBans.Count==60-left&&p.Data.ChangedFiles().Keys.SequenceEqual([BdspProject.Digging])&&p.Data.CodePatch() is null,"Digging_Bans_"+left);
            string folder=Path.Combine(Path.GetTempPath(),"dig-"+Guid.NewGuid().ToString("N"));
            try
            {
                p.Export(folder,false);string text=File.ReadAllText(Path.Combine(folder,"cambios.txt"));var read=game.OpenOver(folder);var found=read.Data.FindTweaks();
                C(found==new NdsTweakOptions{DiggingBans=string.Join(',',p.Data.BuriedBans)}&&text.Contains("Excavación del Subsuelo"),"Digging_IsReadFromTheMod_"+left);
                var again=game.Clean();again.ApplyGlobal(BdspSession.ReadGlobal(Path.Combine(folder,BdspSession.RecipeName)),false);
                C(again.Data.ChangedFiles()[BdspProject.Digging].AsSpan().SequenceEqual(p.Data.ChangedFiles()[BdspProject.Digging])&&p.Differences(read,default).Count==0,"Digging_TheRecipeRepeatsIt_"+left);
            }
            finally{if(Directory.Exists(folder))Directory.Delete(folder,true);}
            p.Undo();C(p.Data.BuriedBans.Count==0&&p.Data.ChangedFiles().Count==0,"Digging_Undo_"+left);
        }
        p.Apply(p.PreviewTweaks(new(){DiggingBans=evolution}));p.Apply(p.PreviewTweaks(new(){DiggingBans="11"}));C(p.Data.BuriedBans.SequenceEqual([11]),"Digging_TheLastChoiceCounts");
        p.Apply(p.PreviewTweaks(new(){DiggingBans="0"}));C(p.Data.BuriedBans.Count==0&&p.Data.ChangedFiles().Count==0,"Digging_AllBack");
        bool Refused(string bans){try{p.PreviewTweaks(new(){DiggingBans=bans});return false;}catch(ArgumentException){return true;}}
        C(new[]{Only(_=>false),Only(b=>b.Group=="Tablas"),Only(b=>b.Group=="Fósiles"),Only(b=>b.Item is 1808 or 1809),"23","62","-1","x","11,,12"}.All(Refused),"Digging_ImpossibleChoicesAreRefused");
        // The stones that the game never buries: alone, with everything else, and the way back.
        bool RefusedToo(string? bans,string adds){try{p.PreviewTweaks(new(){DiggingBans=bans,DiggingAdds=adds});return false;}catch(ArgumentException){return true;}}
        C(new[]{"11","61","70","x","23,,62"}.All(a=>RefusedToo(null,a))&&RefusedToo(Only(_=>false),"63,65")&&RefusedToo(Only(_=>false),"65"),"Digging_ImpossibleStonesAreRefused");
        foreach(var (bans,adds) in new[]{((string?)null,"23"),(null,"62,63,64,65"),(evolution,"23,62,63,64,65"),(evolution,"23,62,63,64,65,66,67,68,69"),(Only(_=>false),"64,23")})
        {
            var made=p.PreviewTweaks(new(){DiggingBans=bans,DiggingAdds=adds});p.Apply(made);int[] ids=[..adds.Split(',').Select(int.Parse).Order()];int banned=bans?.Split(',').Length??0;
            var files=p.Data.ChangedFiles();C(made.Result.Changes.Count==banned+ids.Length&&p.Data.BuriedAdds.SequenceEqual(ids)&&p.Data.BuriedBans.Count==banned&&files.Count==(adds=="23"||ids.SequenceEqual([23])?1:12)&&p.Data.CodePatch() is null,$"Digging_Adds_{adds}_{banned} "+files.Count);
            string folder=Path.Combine(Path.GetTempPath(),"dig-"+Guid.NewGuid().ToString("N"));
            try
            {
                p.Export(folder,false);var read=game.OpenOver(folder);var again=game.Clean();again.ApplyGlobal(BdspSession.ReadGlobal(Path.Combine(folder,BdspSession.RecipeName)),false);
                C(read.Data.FindTweaks()==new NdsTweakOptions{DiggingBans=bans is null?null:string.Join(',',p.Data.BuriedBans),DiggingAdds=string.Join(',',ids)}&&p.Differences(read,default).Count==0,"Digging_StonesAreReadFromTheMod_"+adds);
                C(again.Data.ChangedFiles() is var same&&same.Count==files.Count&&same.All(f=>f.Value.AsSpan().SequenceEqual(files[f.Key])),"Digging_TheRecipeRepeatsTheStones_"+adds);
            }
            finally{if(Directory.Exists(folder))Directory.Delete(folder,true);}
            p.Undo();C(p.Data.BuriedAdds.Count==0&&p.Data.ChangedFiles().Count==0,"Digging_UndoStones_"+adds);
        }
        p.Apply(p.PreviewTweaks(new(){DiggingBans="11",DiggingAdds="62,63"}));p.Apply(p.PreviewTweaks(new(){DiggingAdds="23,64"}));C(p.Data.BuriedAdds.SequenceEqual([23,64])&&p.Data.BuriedBans.SequenceEqual([11]),"Digging_StonesAndBansAreApart");
        p.Apply(p.PreviewTweaks(new(){DiggingBans="0",DiggingAdds="0"}));C(p.Data.ChangedFiles().Count==0,"Digging_StonesAllBack "+string.Join(", ",p.Data.ChangedFiles().Keys));
        // The hideaways with everything they have: at any of the six moments each species has a weight.
        p.Apply(p.PreviewTweaks(new(){SwitchChanges=BdspChange.EarlyHideaways}));
        C(BdspTableChanges.EveryHideawaySpeciesCanAppear(p.Data.Tables)&&!BdspTableChanges.EveryHideawaySpeciesCanAppear(game.Clean().Data.Tables)&&p.Data.ChangedFiles().Keys.SequenceEqual([BdspProject.Underground]),"Hideaways_EverythingFromTheStart");p.Undo();
        // What the shops sell by badges: read from the mod, repeated by the recipe, changed and taken off.
        bool NoShop(string sold){try{p.PreviewTweaks(new(){BadgeShop=sold});return false;}catch(ArgumentException){return true;}}
        C(new[]{"1","1,2,3","1,2,3,9","1,2,3,-2","a,1,2,3","1,2,3,4,9","1,2,3,4,5,6"}.All(NoShop),"BadgeShop_WrongBadgesAreRefused");
        foreach(string sold in new[]{"2,4,5,6","0,-1,-1,8","-1,3,-1,-1","-1,-1,-1,-1,0","2,4,5,6,3"})
        {
            int amount=BdspBadgeShop.Groups.Zip(BdspBadgeShop.Parse(sold)).Where(g=>g.Second!=-1).Sum(g=>g.First.Items.Count);var made=p.PreviewTweaks(new(){BadgeShop=sold});p.Apply(made);string folder=Path.Combine(Path.GetTempPath(),"shop-"+Guid.NewGuid().ToString("N"));
            try
            {
                p.Export(folder,false);var read=game.OpenOver(folder);var again=game.Clean();again.ApplyGlobal(BdspSession.ReadGlobal(Path.Combine(folder,BdspSession.RecipeName)),false);var files=p.Data.ChangedFiles();
                C(made.Result.Changes.Count==amount&&read.Data.FindTweaks()==new NdsTweakOptions{BadgeShop=sold}&&p.Differences(read,default).Count==0&&p.Data.CodePatch() is null,"BadgeShop_IsReadFromTheMod_"+sold+" "+amount);
                C(again.Data.ChangedFiles() is var same&&same.Count==files.Count&&same.All(f=>f.Value.AsSpan().SequenceEqual(files[f.Key])),"BadgeShop_TheRecipeRepeatsIt_"+sold);
            }
            finally{if(Directory.Exists(folder))Directory.Delete(folder,true);}
            p.Undo();
        }
        p.Apply(p.PreviewTweaks(new(){BadgeShop="2,4,5,6"}));p.Apply(p.PreviewTweaks(new(){BadgeShop="1,4,-1,6"}));C(p.Data.SoldByBadges=="1,4,-1,6","BadgeShop_TheLastChoiceCounts");
        p.Apply(p.PreviewTweaks(new(){BadgeShop="-1,-1,-1,-1"}));C(p.Data.SoldByBadges is null&&p.Data.ChangedFiles().Count==0,"BadgeShop_AllBack "+string.Join(", ",p.Data.ChangedFiles().Keys));
    }
    /// <summary>One of each object in the special shops, what objects cost and do, and Pickup: read from the mod, repeated by the recipe and taken back.</summary>
    private static void Items(BdspSession game,Action<bool,string> C)
    {
        var p=game.Clean();bool Refused(Action a){try{a();return false;}catch(ArgumentException){return true;}}
        void Both(string name,NdsTweakOptions? tweaks,params NdsSection[] sections)
        {
            string folder=Path.Combine(Path.GetTempPath(),"items-"+Guid.NewGuid().ToString("N"));
            try
            {
                p.Export(folder,false);var read=game.OpenOver(folder);var again=game.Clean();again.ApplyGlobal(BdspSession.ReadGlobal(Path.Combine(folder,BdspSession.RecipeName)),false);var files=p.Data.ChangedFiles();
                C(read.Data.FindTweaks()==tweaks&&p.Differences(read,default).Count==0&&(p.Data.CodePatch() is null)==(tweaks is null)&&(p.Data.CodePatch()??[]).AsSpan().SequenceEqual(read.Data.CodePatch()??[])&&sections.All(s=>read.Read(s).Select(c=>c.Value).SequenceEqual(p.Read(s).Select(c=>c.Value))),name+"_IsReadFromTheMod");
                C(again.Data.ChangedFiles() is var same&&same.Count==files.Count&&same.All(f=>f.Value.AsSpan().SequenceEqual(files[f.Key]))&&(again.Data.CodePatch()??[]).AsSpan().SequenceEqual(p.Data.CodePatch()??[]),name+"_TheRecipeRepeatsIt");
                using var analysis=new NdsRomAnalysis(game,folder);var report=analysis.Run();using var repeated=game.Clean();foreach(var part in report.Parts)foreach(var op in part.Exact)repeated.Apply(repeated.Replay(op));
                C(report.Files.Count==0&&report.Parts.All(x=>x.Excluded.Count==0)&&repeated.Data.ChangedFiles() is var found&&found.Count==files.Count&&found.All(f=>f.Value.AsSpan().SequenceEqual(files[f.Key])),name+"_TheAnalysisRepeatsIt "+string.Join(" | ",report.Parts.SelectMany(x=>x.Excluded).Concat(report.Files.Select(f=>f.ToString())).Take(3)));
            }
            finally{if(Directory.Exists(folder))Directory.Delete(folder,true);}
        }
        var sold=p.Data.SoldInSpecialShops;C(sold.Count>100&&sold.All(i=>p.ItemNames[i].Length>0),"Single_WhatIsSold "+sold.Count);
        C(new[]{"x","-1","5000","50,,4"}.All(bad=>Refused(()=>p.PreviewTweaks(new(){SinglePurchase=true,UnlimitedItems=bad})))&&Refused(()=>p.PreviewTweaks(new(){UnlimitedItems="50"})),"Single_WrongListsAreRefused");
        var made=p.PreviewTweaks(new(){SinglePurchase=true});p.Apply(made);C(made.Result.Changes.Count==1,"Single_OneChange");Both("Single",new(){SinglePurchase=true});
        // The code of the program has each product at its place: what every shop sells is not limited at the second counter.
        uint[] table=BdspSinglePurchase.Counters(p.Data.Tables);C(table.Count(w=>w!=0) is >150 and <=205&&table.Where(w=>w!=0).Distinct().Count()==table.Count(w=>w!=0),"Single_ProductsWithAMark "+table.Count(w=>w!=0));
        p.Apply(p.PreviewTweaks(new(){SinglePurchase=true,UnlimitedItems="50,4,4"}));C(p.Data.Extras.Unlimited=="4,50","Single_TheListIsInOrder");Both("SingleList",new(){SinglePurchase=true,UnlimitedItems="4,50"});
        p.Apply(p.PreviewTweaks(new(){SinglePurchase=true}));C(p.Data.Extras.Unlimited=="4,50","Single_AskingAgainKeepsTheList");p.Undo();
        p.Apply(p.PreviewTweaks(new(){SinglePurchase=true,UnlimitedItems="0"}));C(p.Data.Extras is{SinglePurchase:true,Unlimited:""},"Single_TheListIsEmptied");
        // Another object in a shop: the mark of its place is the same and the code asks for the new one.
        var slot=p.Read(NdsSection.Shops).First(c=>c.EntryName.StartsWith("Tienda especial",StringComparison.Ordinal));int other=slot.Value==50?17:50;p.Apply(p.PreviewEdits(NdsSection.Shops,new Dictionary<string,int>{[slot.Key]=other}));
        uint[] moved=BdspSinglePurchase.Counters(p.Data.Tables);C(table.Zip(moved).Count(x=>x.First!=x.Second)==1&&table.Zip(moved).Single(x=>x.First!=x.Second) is var one&&one.First>>16==one.Second>>16&&(one.Second&0xFFFF)==other,"Single_FollowsTheShops");Both("SingleShops",new(){SinglePurchase=true},NdsSection.Shops);
        while(p.HasChanges)p.Undo();C(p.Data.ChangedFiles().Count==0&&p.Data.CodePatch() is null,"Single_UndoTakesItAway");
        // Objects, one of each kind of effect.
        var cells=p.Read(NdsSection.Items).ToDictionary(c=>c.Key);string V(int item)=>string.Join(",",cells.Values.Where(c=>c.Entry==item).Select(c=>c.Local+"="+c.Value));
        C(V(17)=="Price=300,Points=0,Heal=20,Cure15=0,Cure16=0,Cure17=0,Cure18=0,Cure19=0,Cure20=0,Cure21=0,Fling=30"&&V(45)=="Price=9800,Points=1,Effort_wk_prm_hp_exp=10,Fling=30,Friend1=4,Friend2=2,Friend3=0"&&V(34).EndsWith("Friend1=-5,Friend2=-5,Friend3=-10",StringComparison.Ordinal)&&V(38).Contains("Pp=10",StringComparison.Ordinal)&&V(57).Contains("Boost_wk_atc_up=2",StringComparison.Ordinal)&&V(77).Contains("Steps=250",StringComparison.Ordinal)&&!cells.Values.Any(c=>c.Entry is 123 or 124 or 125 or 428),"Items_TheOriginalValues "+V(17)+" / "+V(77));
        var edits=new Dictionary<string,int>{["17:Price"]=1,["17:Heal"]=255,["17:Cure16"]=1,["18:Cure16"]=0,["45:Effort_wk_prm_hp_exp"]=100,["169:Effort_wk_prm_hp_exp"]=-50,["34:Friend3"]=100,["38:Pp"]=127,["57:Boost_wk_atc_up"]=6,["77:Steps"]=1000,["45:Points"]=7,["234:Fling"]=250};
        p.Apply(p.PreviewEdits(NdsSection.Items,edits));var now=p.Read(NdsSection.Items).ToDictionary(c=>c.Key,c=>c.Value);C(cells.All(c=>now[c.Key]==edits.GetValueOrDefault(c.Key,c.Value.Value))&&p.Data.ChangedFiles().Keys.SequenceEqual([BdspProject.Personal]),"Items_AreEdited");Both("Items",null,NdsSection.Items);p.Undo();
        C(Refused(()=>p.PreviewEdits(NdsSection.Items,new Dictionary<string,int>{["77:Steps"]=251}))&&Refused(()=>p.PreviewEdits(NdsSection.Items,new Dictionary<string,int>{["4:Price"]=0}))&&Refused(()=>p.PreviewEdits(NdsSection.Items,new Dictionary<string,int>{["45:Points"]=0}))&&Refused(()=>p.PreviewEdits(NdsSection.Items,new Dictionary<string,int>{["17:Price"]=1000000}))&&Refused(()=>p.PreviewData("x",NdsSection.Items,new(1){ItemPriceLow=90,ItemPriceHigh=10})),"Items_WrongValuesAreRefused");
        p.Apply(p.PreviewData("x",NdsSection.Items,new(5){ItemPriceLow=50,ItemPriceHigh=150}));C(p.Read(NdsSection.Items).All(c=>cells[c.Key].Value is var was&&(c.Local!="Price"?c.Value==was:was==0?c.Value==0:c.Value>=Math.Max(10,was/2-5)&&c.Value<=was*1.5+10)),"Items_PricesStayInTheirRange");Both("Prices",null,NdsSection.Items);p.Undo();
        // Pickup.
        var first=p.Read(NdsSection.Pickup).ToDictionary(c=>c.Key,c=>c.Value);C(first.Count==29*11&&first["0:Item0"]==17&&first["1:Rate0"]==35&&first["10:Rate17"]==30&&Enumerable.Range(1,10).All(l=>first.Where(c=>c.Key.StartsWith(l+":",StringComparison.Ordinal)).Sum(c=>c.Value)==100),"Pickup_TheOriginalValues");
        C(Refused(()=>p.PreviewEdits(NdsSection.Pickup,new Dictionary<string,int>{["1:Rate0"]=36})),"Pickup_MustAddUpTo100");
        p.Apply(p.PreviewEdits(NdsSection.Pickup,new Dictionary<string,int>{["0:Item0"]=50,["1:Rate0"]=40,["1:Rate1"]=20}));Both("Pickup",null,NdsSection.Pickup);p.Undo();
        p.Apply(p.PreviewData("x",NdsSection.Pickup,new(5){PickupItems=Gen5ItemMode.Random}));C(p.Read(NdsSection.Pickup).All(c=>c.Entry==0||c.Value==first[c.Key])&&p.Read(NdsSection.Pickup).Count(c=>c.Entry==0&&c.Value!=first[c.Key])>20,"Pickup_RandomKeepsTheChances");Both("PickupRandom",null,NdsSection.Pickup);
    }
    /// <summary>Abra knows one move in the original; its list grows as in the 3DS games, and without the option it is what it was.</summary>
    private static void LongerLearnsets(BdspSession p,Action<bool,string> C)
    {
        const int abra=63;var o=new NdsDataOptions(9){Learnsets=NdsLearnsetMode.Random};var before=p.ReadLearnset(abra);
        // One species (Dragonite) is already out of order in the game.
        var odd=Enumerable.Range(1,493).Where(i=>p.ReadLearnset(i) is var l&&l.Zip(l.Skip(1)).Any(x=>x.First.Level>x.Second.Level)).Select(i=>i-1).ToHashSet();C(odd.Count<=1,"OnlyOneOriginalListIsOutOfOrder");
        IReadOnlyList<NdsLearnsetMove> With(NdsDataOptions options,out int shortest,out int longest){p.Apply(p.PreviewData("x",NdsSection.Learnsets,options));var made=Enumerable.Range(1,493).Select(p.ReadLearnset).ToArray();(shortest,longest)=(made.Min(l=>l.Count),made.Max(l=>l.Count));var mine=made[abra-1];bool ordered=made.Select((l,i)=>(l,i)).All(x=>odd.Contains(x.i)||x.l.Zip(x.l.Skip(1)).All(y=>y.First.Level<=y.Second.Level))&&made.All(l=>l.All(m=>m.Move>0&&m.Level is >=0 and <=100));p.Undo();C(ordered,"EveryLearnsetIsInOrder "+string.Join(" | ",made.Select((l,i)=>(l,i)).Where(x=>x.l.Zip(x.l.Skip(1)).Any(y=>y.First.Level>y.Second.Level)||x.l.Any(m=>m.Move==0)).Take(3).Select(x=>p.SpeciesNames[x.i+1]+": "+string.Join(",",x.l.Select(m=>m.Level+"/"+m.Move)))));return mine;}
        var alone=With(o,out _,out _);C(before.Count==1&&alone.Count==1,"AbraHasOneMoveAndKeepsOneWithoutTheOption");
        var four=With(o with{StartWithFour=true},out int least,out _);C(least>=4&&four.Take(4).All(m=>m.Level==1)&&four.Take(4).Select(m=>m.Move).Distinct().Count()==4,"StartingWithFourGivesFourToEverySpecies "+string.Join(", ",four.Select(m=>m.Level+" "+p.MoveNames[m.Move])));
        var long1=With(o with{StartWithFour=true,LearnExpandTo=25,SpreadLevelsTo=79},out int min,out int max);C(min>=25&&long1.Count==25&&max<=31&&long1.Select(m=>m.Move).Distinct().Count()==25&&long1[^1].Level>=70,$"EveryListGrows entre {min} y {max}; Abra llega al nivel {long1[^1].Level}");
        C(long1.SequenceEqual(With(o with{StartWithFour=true,LearnExpandTo=25,SpreadLevelsTo=79},out _,out _)),"TheSameSeedGivesTheSameLists");
    }
    /// <summary>The chronology is that of these games: nobody is stronger than the next Leader in the original, and known places are where they are played.</summary>
    private static void Story(BdspSession p,Action<bool,string> C)
    {
        foreach(int version in new[]{1,2})Story(p,version,(ok,name)=>C(ok,name+" v"+version));
    }
    private static void Story(BdspSession p,int version,Action<bool,string> C)
    {
        var story=pk3DS.Core.Randomizers.TrainerStoryProfile.Load("BDSP",version)!;var teams=p.OriginalTrainers().Where(t=>t.Team.Count>0).ToDictionary(t=>t.Id,t=>t.Team.Max(m=>m.Level));
        C(story.Stages.All(s=>s.Milestones.All(teams.ContainsKey)&&s.Milestones.Max(m=>teams[m])==s.BaseCap||s.Milestones.Count>1),"TheLeadersAreTheOnesOfTheGame "+string.Join(", ",story.Stages.Select(s=>s.BaseCap)));
        var over=story.Points.Where(x=>x.Value.Stage<story.Stages.Count&&teams.TryGetValue(x.Key,out int level)&&level>story.Stages[x.Value.Stage].Milestones.Max(m=>teams[m])).Select(x=>x.Key).ToArray();
        C(over.Length==0,"NobodyIsStrongerThanTheNextLeader "+string.Join(", ",over.Take(5)));
        // The Trainers' School is fought before the rival of Route 203, and with caps that are not lower than the ones of the game nobody goes below its own level.
        C(new[]{264,267}.All(k=>story.Points[k] is{Stage:0}at&&at.Order<story.Points[176].Order&&at.Order>story.Points[1].Order),"TheSchoolIsBeforeTheRival");
        int[] caps=[16,30,38,46,54,58,65,81,100,100];int? Cap(IReadOnlyList<int> m)=>caps[story.Stages.ToList().FindIndex(s=>s.Milestones.SequenceEqual(m))];int? Own(int id)=>teams.TryGetValue(id,out int a)?a:null;
        var scaled=story.Points.Where(x=>x.Value.Stage<story.Stages.Count&&teams.ContainsKey(x.Key)&&!story.IsMilestone(x.Key)).ToDictionary(x=>x.Key,x=>story.Target(x.Key,Cap,Own,2)!.Value);
        var lower=scaled.Where(x=>x.Value<Math.Min(teams[x.Key],caps[story.Points[x.Key].Stage]-2)).Select(x=>x.Key).ToArray();C(lower.Length==0&&scaled.All(x=>x.Value<caps[story.Points[x.Key].Stage]),"NobodyGoesBelowItsLevelNorOverTheCap "+string.Join(", ",lower.Take(5)));
        C(scaled[176]==9&&scaled[264] is>=6 and<=8&&scaled[267]==scaled[264],$"TheRivalIsAt {scaled[176]} AndTheSchoolAt {scaled[264]}");
        int? Low(IReadOnlyList<int> m)=>Math.Max(3,Cap(m)!.Value/3);C(story.Target(176,Low,Own,2)<5,"ALowerCapStillLowersThem");
        var missing=teams.Keys.Where(k=>!story.Points.ContainsKey(k)).ToArray();C(missing.Length<=1,"EveryTrainerHasItsPlace, menos "+string.Join(", ",missing));
    }

    /// <summary>What a made game cannot have, or nothing.</summary>
    private static string Problems(BdspSession p)
    {
        var bad=new List<string>();var moves=p.Read(NdsSection.Moves).Select(c=>c.Entry).ToHashSet();
        foreach(var s in Sections)
        {
            var odd=p.Read(s).Where(c=>c.Value<c.Min||c.Value>c.Max||c.Kind==NdsValueKind.Move&&c.Value!=0&&!moves.Contains(c.Value)||c.Kind==NdsValueKind.Item&&c.Value!=0&&p.ItemNames[c.Value].Length==0||c.Kind==NdsValueKind.Ability&&c.Value!=0&&p.AbilityNames[c.Value].Length==0).ToArray();
            if(odd.Length>0)bad.Add($"{s}: {odd.Length} valores ({odd[0].EntryName} {odd[0].Field} {odd[0].Value})");
        }
        var own=p.Trainers();int orphans=own.Sum(t=>t.Team.Count(m=>m.AbilitySlot==0)),was=p.OriginalTrainers().Sum(t=>t.Team.Count(m=>m.AbilitySlot==0));if(orphans>was)bad.Add($"{orphans} Pokémon de entrenador con una habilidad que no es de su especie (antes {was})");
        int Mute(IReadOnlyList<Gen5Trainer> l)=>l.Sum(t=>t.Team.Count(m=>m.Moves.All(x=>x==0)));if(Mute(own)>Mute(p.OriginalTrainers()))bad.Add($"{Mute(own)} Pokémon de entrenador sin movimientos (antes {Mute(p.OriginalTrainers())})");
        return string.Join("; ",bad);
    }

    // ---- the type chart, which the program reads from its metadata ------------------------------------------------------------------------
    private static void Chart(BdspSession game,string output,Action<bool,string> C)
    {
        var p=game.Clean();var original=NdsTypeChart.FromValues(BdspTypeChart.Original);C(p.Data.TypeChartProblem is null&&p.Data.TypeChart.CellsTo(original) is null,"Chart_TheMetadataAreThere");
        byte[] metadata=p.Files.ReadMetadata();int n=0;
        foreach(var options in new NdsTweakOptions[]{new(){TypeChart=NdsTypeChartMode.Inverse},new(){TypeChart=NdsTypeChartMode.Balanced,Seed=4},new(){ChartCells="0:7:100,17:15:50"}})
        {
            string folder=Path.Combine(output,"chart"+n++);p.Apply(p.PreviewTweaks(options));var want=original.With(options.TypeChart,p.AppliedTweaks[^1].Seed).WithCells(options.ChartCells);
            byte[] file=p.Data.ChangedFiles()[BdspProject.Metadata];int differ=file.Zip(metadata).Count(x=>x.First!=x.Second);
            C(want.CellsTo(p.Data.TypeChart) is null&&file.Length==metadata.Length&&differ==original.CellsTo(want)!.Split(',').Length&&p.Data.ChangedFiles().Count==1&&p.Data.CodePatch() is null,$"Chart_OnlyItsCellsChange_{n} {differ}");
            p.Export(folder,false);C(File.ReadAllBytes(Path.Combine(folder,"romfs/Data/Managed/Metadata/global-metadata.dat")).AsSpan().SequenceEqual(file),"Chart_IsWrittenWhereTheGameReadsIt_"+n);
            var read=game.OpenOver(folder);C(want.CellsTo(read.Data.TypeChart) is null&&NdsTypeChart.FromValues(BdspTypeChart.Original).WithCells(read.Data.FindTweaks()!.ChartCells).CellsTo(want) is null,"Chart_AModIsRead_"+n);
            var again=game.Clean();again.ApplyGlobal(BdspSession.ReadGlobal(Path.Combine(folder,BdspSession.RecipeName)),newSeeds:false);C(again.Data.ChangedFiles()[BdspProject.Metadata].AsSpan().SequenceEqual(file),"Chart_TheRecipeRepeatsIt_"+n);
            p.Undo();C(p.Data.ChangedFiles().Count==0,"Chart_Undo_"+n);
        }
    }
    // ---- everything together, written and read again -----------------------------------------------------------------------------------
    private static void Mod(BdspSession p,string output,Action<bool,string> C)
    {
        Everything(p,77);C(Problems(p)=="","EverythingTogetherIsPossible "+Problems(p));
        foreach(var h in p.History)Console.WriteLine($"  {h.Action}: {h.Changes.Count} · {(h.Changes.Count>0?p.Describe(h.Changes[h.Changes.Count/2]):"")}");
        int[] ab=[..p.Read(NdsSection.Pokemon).Where(c=>c.Kind==NdsValueKind.Ability&&c.Value>0&&c.Entry is not (292 or 351 or 421 or 493)).Select(c=>c.Value)];C(!ab.Any(a=>a is 25 or 23 or 71 or 54 or 100 or 103 or 112 or 129 or 57 or 58 or 107 or 108 or 118 or 119 or 121)&&ab.GroupBy(a=>a).Max(k=>k.Count())<60,"BannedAbilitiesNeverAppear "+ab.Distinct().Count()+" distintas: "+string.Join(", ",ab.GroupBy(a=>a).OrderByDescending(k=>k.Count()).Take(3).Select(k=>p.AbilityNames[k.Key]+" "+k.Count()))+" "+string.Join(",",ab.Where(a=>a is 25 or 23 or 71 or 54 or 100 or 103 or 112 or 129 or 57 or 58 or 107 or 108 or 118 or 119 or 121).Distinct()));
        var evolutions=Gen5Randomizer.EvolutionTargets(p.Read(NdsSection.Evolutions));C(Enumerable.Range(1,493).All(s=>{var seen=new HashSet<int>();var todo=new Queue<int>([s]);while(todo.TryDequeue(out int x))foreach(int n in evolutions.GetValueOrDefault(x)??[]){if(n==s)return false;if(seen.Add(n))todo.Enqueue(n);}return true;})&&!p.Read(NdsSection.Evolutions).Any(c=>c.Field=="Método"&&c.Value is 5 or 6 or 7),"EvolutionsNeverComeBackNorNeedATrade");
        C(p.Read(NdsSection.Encounters).Zip(p.Clean().Read(NdsSection.Encounters)).Where(z=>z.Second.Value==201&&z.Second.Kind==NdsValueKind.Species).All(z=>z.First.Value==201),"TheRuinsKeepUnown");
        var line=p.Read(NdsSection.Starters).Select(c=>c.Value).ToHashSet();foreach(int s in line.ToArray()){var todo=new Queue<int>([s]);while(todo.TryDequeue(out int x))foreach(int n in evolutions.GetValueOrDefault(x)??[])if(line.Add(n))todo.Enqueue(n);}
        var rivals=p.OriginalTrainers().Where(t=>NdsTrainerTools.Kind(t.ClassName,t.Name)!="Normal"&&t.Team.Any(m=>m.Species is >=387 and <=395)).ToArray();int kept=rivals.Count(t=>p.Trainers().First(n=>n.Id==t.Id).Team.Any(m=>line.Contains(m.Species)));Console.WriteLine($"  equipos con un inicial: {rivals.Length}, lo conservan {kept}");
        C(p.Export(output,false)==p.Data.ChangedFiles().Count&&File.Exists(Path.Combine(output,"exefs",p.Files.Game.BuildId+".ips"))&&File.Exists(Path.Combine(output,BdspSession.RecipeName))&&File.ReadAllLines(Path.Combine(output,"cambios.txt")).Length>1000,"TheModIsWritten");
        var read=p.Clean().OpenOver(output);C(Print(read)==Print(p),"TheModReadsAsTheProject");
        var again=p.Clean();again.ApplyGlobal(BdspSession.ReadGlobal(Path.Combine(output,BdspSession.RecipeName)),newSeeds:false);var x1=p.Data.ChangedFiles();var x2=again.Data.ChangedFiles();C(x1.Count==x2.Count&&x1.All(f=>x2[f.Key].AsSpan().SequenceEqual(f.Value)),"TheRecipeRepeatsTheModByteByByte");
        // Saved after each change, and undone and discarded in the file too.
        string store=output+"-store";var saved=BdspSession.Open(p.Files,store);saved.Apply(saved.PreviewEdits(NdsSection.Trades,new Dictionary<string,int>{["0:Given"]=1}));saved.Apply(saved.PreviewTweaks(new(){NoEvYields=true}));
        var opened=BdspSession.Open(p.Files,store);C(opened.History.Count==2&&Print(opened)==Print(saved),"TheProjectIsSavedByItself "+opened.SaveNote);opened.Undo();C(BdspSession.Open(p.Files,store).History.Count==1,"UndoIsSavedToo");
        string file=Directory.GetFiles(store,"*.json").Single();File.WriteAllText(file,File.ReadAllText(file).Replace("0:Given","9:Given"));var broken=BdspSession.Open(p.Files,store);C(broken.History.Count==0&&Directory.GetFiles(store,"*.bak").Length==1&&broken.SaveNote.Contains("quedan en"),"ADamagedSaveIsKeptAside "+broken.SaveNote);
        bool Refused(Action a){try{a();return false;}catch(IOException){return true;}}C(Refused(()=>p.Export(output,false))&&Refused(()=>p.Export(Path.Combine(p.Files.Root,"mod"),false)),"NothingIsOverwrittenNorWrittenInTheExtraction");
        p.Export(output+"-sd",true);C(Directory.Exists(Path.Combine(output+"-sd","atmosphere/contents",p.Files.Game.TitleId,"romfs"))&&File.Exists(Path.Combine(output+"-sd","atmosphere/exefs_patches/Randomizer-"+p.GameCode,p.Files.Game.BuildId+".ips"))&&Print(p.Clean().OpenOver(output+"-sd"))==Print(p),"AConsoleModReadsTheSame");
    }

    private static void Profiles(BdspSession p,string output,Action<bool,string> C)
    {
        Everything(p,5);var d=NdsProfiles.FromRecipe(p.CaptureGlobal(),"Todo",DateTime.UtcNow);C(d.Operations.Length==p.History.Count,"TheHistoryBecomesAProfile "+d.Operations.Length);
        p.Reset();var plan=NdsProfiles.Plan(p,d,99);C(!p.HasChanges&&plan.Changes>5000,$"PlanningChangesNothing {plan.Changes} cambios");foreach(string l in plan.Levels)Console.WriteLine("  "+l);C(plan.Levels.Count>0,"TheGuideKnowsTheBosses");
        NdsProfiles.Apply(p,plan);Directory.CreateDirectory(output);
        var mods=NdsProfiles.Batch(p,d,99,2,output,"lote");var report=JsonNode.Parse(File.ReadAllText(Path.Combine(output,"lote-lote.json")))!;
        C(mods.Count==2&&Print(p.Clean().OpenOver(mods[0]))==Print(p),"TheFirstModOfABatchIsThePlan");C(NdsProfiles.Sum(mods[0])!=NdsProfiles.Sum(mods[1])&&report["Roms"]!.AsArray()[1]!["Sha256"]!.GetValue<string>()==NdsProfiles.Sum(mods[1]),"TheReportSignsEachMod");
    }

    /// <summary>Double battles against one trainer, trainers with several teams and one replacement by place: drawn, by hand, written, read back, repeated and undone.</summary>
    private static void Teams(BdspSession p,string output,Action<bool,string> C)
    {
        var o=new Gen5RandomizerOptions(21){Trainers=Gen5SpeciesMode.Random,TeamVariants=3};var rules=new NdsTrainerOptions(21){DoubleChance=100,MinTeamSize=2,NoEarlyEvolutions=true,MiddleStageLevel=25,MaxIvs=true};int count=p.Trainers().Count;string before=Print(p);
        p.Apply(p.PreviewTrainers("Entrenadores",o,rules));var all=p.Trainers();var owners=all.GroupBy(t=>t.Owner).ToArray();var several=owners.Where(g=>g.Count()>1).ToArray();
        C(p.Data.HasDoubles&&p.Data.HasSeveralTeams&&p.Data.CodePatch() is {} patch&&BdspCodePatch.Read(p.Files.Game,patch,out _)&&p.Data.Extras==new BdspExtras()&&p.Data.FindTweaks() is null,"Teams_TheProgramKnowsThem");
        C(several.Length>40&&several.All(g=>g.Count()==3&&g.Select(t=>t.TeamNumber).SequenceEqual([1,2,3])&&g.Select(t=>string.Join(",",t.Team.Select(m=>m.Species))).Distinct().Count()==3&&g.Select(t=>t.Team.Max(m=>m.Level)).Distinct().Count()==1&&NdsTrainerTools.Kind(g.First().ClassName,g.First().Name)!="Normal")&&all.Count==count+2*several.Length,$"Teams_ThreeEach {several.Length}: "+string.Join(" / ",several[0].Select(t=>t.Label+" "+string.Join(",",t.Team.Select(m=>p.SpeciesNames[m.Species]+" "+m.Level)))));
        var cells=p.ReadTrainerFields().ToDictionary(c=>c.Key,c=>c.Value);int doubles=owners.Count(g=>cells.GetValueOrDefault(g.Key+":Double")==1);
        C(doubles>400&&owners.Where(g=>cells.GetValueOrDefault(g.Key+":Double")==1).All(g=>g.All(t=>t.Team.Count>1&&t.BattleType==1)),"Teams_DoublesHaveTwoPokemon "+doubles);
        foreach(var who in Enum.GetValues<NdsDoubleTrainers>())
        {
            var q=p.Clean();q.Apply(q.PreviewTrainers("Entrenadores",new(21),new(21){DoubleChance=100,MinTeamSize=2,DoubleFor=who}));var doubled=q.ReadTrainerFields().Where(c=>c.Key.EndsWith(":Double",StringComparison.Ordinal)&&c.Value==1).Select(c=>c.Key[..^7]).ToHashSet();
            var kinds=q.Trainers().Where(t=>doubled.Contains(t.Id.ToString())).Select(t=>NdsTrainerTools.Kind(t.ClassName,t.Name)).GroupBy(k=>k).ToDictionary(g=>g.Key,g=>g.Count());
            C(kinds.Count>0&&kinds.Keys.All(k=>who switch{NdsDoubleTrainers.Bosses=>k.StartsWith("Jefes",StringComparison.Ordinal),NdsDoubleTrainers.Important=>k!="Normal",NdsDoubleTrainers.Normal=>k=="Normal",_=>true})&&(who!=NdsDoubleTrainers.All||kinds.ContainsKey("Normal")&&kinds.Count>2),$"Teams_DoublesFor_{who} "+string.Join(", ",kinds.Select(k=>k.Key+" "+k.Value)));
        }
        var stages=new NdsStages(p.Read(NdsSection.Evolutions),21);var early=all.SelectMany(t=>t.Team).Where(m=>stages.NotBefore(m.Species,m.Level)!=m.Species&&!(m.Level>=25&&Enumerable.Range(1,493).Any(s=>s!=m.Species&&stages.Middle(s)==m.Species))||m.Level>=25&&stages.Middle(m.Species)!=m.Species&&stages.NotBefore(stages.Middle(m.Species),m.Level)==stages.Middle(m.Species)).ToArray();
        C(early.Length==0&&Problems(p)=="","Teams_NobodyIsAheadOfItsLevel "+string.Join(", ",early.Take(4).Select(m=>p.SpeciesNames[m.Species]+" "+m.Level))+" "+Problems(p));
        C(cells.Where(c=>System.Text.RegularExpressions.Regex.IsMatch(c.Key,@":P\d\.IV\d$")&&all.First(t=>c.Key.StartsWith(t.Id+":",StringComparison.Ordinal)).Team.Count>c.Key[c.Key.IndexOf(":P",StringComparison.Ordinal)+2]-(int)(char)48).All(c=>c.Value==31),"Teams_TheRulesReachEveryTeam");
        // By hand: one more team, its Pokémon, a double battle and the way back.
        int id=owners.First(g=>g.Count()==1&&g.First().Team.Count==2&&g.First().BattleType==1).Key;p.Apply(p.PreviewTrainerEdits(new Dictionary<string,int>{[id+":Teams"]=2}));
        var mine=p.Trainers().Where(t=>t.Owner==id).ToArray();var same=p.Trainers().Where(t=>t.Owner!=id).Select(t=>(t.Owner,t.TeamNumber,string.Join(",",t.Team.Select(m=>m.Species)))).ToHashSet();
        C(mine.Length==2&&mine[0].Team.Select(m=>m.Species).SequenceEqual(mine[1].Team.Select(m=>m.Species))&&all.Where(t=>t.Owner!=id).All(t=>same.Contains((t.Owner,t.TeamNumber,string.Join(",",t.Team.Select(m=>m.Species))))),"Teams_OneMoreByHandMovesNoOther");
        p.Apply(p.PreviewTrainerEdits(new Dictionary<string,int>{[mine[1].Id+":P0.Species"]=25,[mine[1].Id+":P0.Level"]=44}));C(p.Trainers().Single(t=>t.Id==mine[1].Id).Team[0] is{Species:25,Level:44}&&p.Trainers().Single(t=>t.Id==id).Team[0].Species==mine[0].Team[0].Species,"Teams_EachIsEditedApart");
        bool Refused(Action a){try{a();return false;}catch(ArgumentException){return true;}}
        C(Refused(()=>p.PreviewTrainerEdits(new Dictionary<string,int>{[id+":Double"]=1,[mine[1].Id+":Count"]=1}))&&Refused(()=>p.PreviewTrainerEdits(new Dictionary<string,int>{[id+":Teams"]=5})),"Teams_ADoubleBattleNeedsTwoInEachTeam");
        // Written, read back, repeated by the recipe and by the analysis.
        string made=Print(p);p.Export(output,false);C(Print(p.Clean().OpenOver(output))==made&&File.ReadAllText(Path.Combine(output,"LEEME.txt")) is var help&&help.Contains("varios equipos",StringComparison.Ordinal)&&help.Contains("combates dobles",StringComparison.Ordinal),"Teams_TheModReadsAsTheProject");
        var again=p.Clean();again.ApplyGlobal(BdspSession.ReadGlobal(Path.Combine(output,BdspSession.RecipeName)),newSeeds:false);C(p.Data.ChangedFiles().All(f=>again.Data.ChangedFiles()[f.Key].AsSpan().SequenceEqual(f.Value))&&again.Data.CodePatch()!.AsSpan().SequenceEqual(p.Data.CodePatch()),"Teams_TheRecipeRepeatsThem");
        using(var a=new NdsRomAnalysis(p,output)){var report=a.Run();var copy=p.Clean();NdsProfiles.Apply(copy,NdsProfiles.Plan(copy,NdsAnalysisProfile.Faithful(a,report,"Copia",DateTime.UtcNow),1));C(Print(copy)==made,"Teams_TheAnalysisRepeatsThem "+Differ(copy,p));}
        p.Apply(p.PreviewTrainerEdits(p.Trainers().Where(t=>t.Owner==t.Id&&t.TeamNumber==1).Where(t=>p.Trainers().Any(x=>x.Owner==t.Id&&x.Id!=t.Id)).ToDictionary(t=>t.Id+":Teams",_=>1)));C(!p.Data.HasSeveralTeams&&p.Trainers().Count==count,"Teams_BackToOneEach");
        p.Reset();C(Print(p)==before&&p.Data.CodePatch() is null&&p.Data.ChangedFiles().Count==0,"Teams_DiscardBringsEverythingBack");
        // A style for each extra team: only a preference, so the first teams are the same as without it, and new moves and items leave the rain where it was.
        foreach(var mode in new[]{Gen5SpeciesMode.Random,Gen5SpeciesMode.SimilarBst})
        {
            var styled=o with{TeamVariants=4,Trainers=mode,NoRepeatedTrainerSpecies=true,TeamStyles=true};string Firsts()=>string.Join("|",p.Trainers().Where(t=>t.TeamNumber==1).Select(t=>string.Join(",",t.Team.Select(m=>m.Species+":"+m.HeldItem+":"+string.Join(".",m.Moves)))));
            p.Apply(p.PreviewRandom("x",styled with{TeamStyles=false}));string plain=Firsts();var without=p.Trainers();p.Undo();p.Apply(p.PreviewRandom("x",styled));var made4=p.Trainers();var fits=p.Data.StyleFits(styled);
            string Share(IReadOnlyList<Gen5Trainer> teams)=>string.Join(" ",new[]{2,3,4}.Select(n=>teams.Where(t=>t.TeamNumber==n).SelectMany(t=>t.Team.Select((m,i)=>fits(BdspData.StyleOf(n),i,m.Species,m.Level))).ToArray() is var hits?hits.Count(h=>h)*100/hits.Length:0));
            int[] share=[..Share(made4).Split(' ').Select(int.Parse)],chance=[..Share(without).Split(' ').Select(int.Parse)];var rainy=made4.Where(t=>t.TeamNumber==4).ToArray();
            C(Firsts()==plain&&share.All(x=>x>=(mode==Gen5SpeciesMode.Random?95:75))&&chance.All(x=>x<65)&&fits(BdspTeamStyle.Rain,1,134,50)&&fits(BdspTeamStyle.Rain,1,25,50)&&!fits(BdspTeamStyle.Rain,1,6,50),$"Teams_Styles_{mode} con {Share(made4)} % sin {Share(without)} %");
            C(rainy.Length>40&&rainy.Count(t=>t.Team[0].HeldItem==285&&t.Team[0].Moves.Contains(240))>=rainy.Length*(mode==Gen5SpeciesMode.Random?95:75)/100&&Problems(p)=="",$"Teams_Rain_{mode} {rainy.Count(t=>t.Team[0].Moves.Contains(240))}/{rainy.Length} "+Problems(p));
            if(mode==Gen5SpeciesMode.SimilarBst){var strong=p.Clean().Trainers().ToDictionary(t=>t.Id);var bst=p.Data.BaseStats();C(made4.Where(t=>t.TeamNumber>1).All(t=>t.Team.Zip(strong[t.Owner].Team).All(z=>Math.Abs(bst[z.First.Species].Total-bst[z.Second.Species].Total)<=Math.Max(60,bst[z.Second.Species].Total/5))),"Teams_StylesKeepTheStrength");p.Undo();continue;}
            var had=rainy.Where(t=>t.Team[0].HeldItem==285).Select(t=>t.Id).ToHashSet();p.Apply(p.PreviewTrainers("Entrenadores",new(22),new(22){Moves=NdsTrainerMoveMode.Better,Items=NdsTrainerItemMode.Smart,MinTeamSize=3}));
            C(had.Count>40&&p.Trainers().Where(t=>had.Contains(t.Id)).All(t=>t.Team[0].HeldItem==285&&t.Team[0].Moves.Count(m=>m==240)==1)&&Problems(p)=="","Teams_NewMovesKeepTheRain "+Problems(p));
            string both=Print(p),folder=output+"-estilos";p.Export(folder,false);var repeat=p.Clean();repeat.ApplyGlobal(BdspSession.ReadGlobal(Path.Combine(folder,BdspSession.RecipeName)),newSeeds:false);C(Print(repeat)==both&&Print(p.Clean().OpenOver(folder))==both,"Teams_TheRecipeRepeatsTheStyles");p.Reset();
        }
        // Wild Pokémon: in a place, a species is always replaced by the same one, whatever the way it is met.
        var was=p.Read(NdsSection.Encounters).Where(c=>c.Kind==NdsValueKind.Species&&c.Value is not (0 or 201)).ToArray();var wild=new Gen5RandomizerOptions(4){Wild=Gen5SpeciesMode.Random};
        int Most(Gen5RandomizerOptions options,Func<NdsCell,string> area){p.Apply(p.PreviewRandom("x",options));var now=p.Read(NdsSection.Encounters).ToDictionary(c=>c.Key,c=>c.Value);p.Undo();return was.GroupBy(c=>(area(c),c.Value)).Max(g=>g.Select(c=>now[c.Key]).Distinct().Count());}
        string Zone(NdsCell c)=>c.EntryName.Split(" · zona ")[0];int none=Most(wild,c=>c.Entry.ToString()),map=Most(wild with{WildArea=NdsWildArea.Map},c=>c.Entry.ToString()),place=Most(wild with{WildArea=NdsWildArea.Place},Zone),apart=Most(wild with{WildArea=NdsWildArea.Map},Zone);
        C(none>1&&map==1&&place==1&&apart>1,$"Wild_OneReplacementByMapAndPlace {none} {map} {place} {apart}");
        p.Apply(p.PreviewRandom("x",wild with{NoEarlyWildEvolutions=true}));var level=p.Read(NdsSection.Encounters).ToDictionary(c=>c.Key,c=>c.Value);var ahead=was.Where(c=>level.TryGetValue(c.Key.Replace(".Species",".MaxLevel"),out int l)&&stages.NotBefore(level[c.Key],l)!=level[c.Key]).ToArray();
        C(ahead.Length==0,"Wild_NobodyIsAheadOfItsLevel "+string.Join(", ",ahead.Take(4).Select(c=>c.Key+" "+p.SpeciesNames[level[c.Key]])));p.Undo();
    }

    private static void Analysis(BdspSession p,string output,Action<bool,string> C)
    {
        Everything(p,31);p.Export(output,false);using var a=new NdsRomAnalysis(p,output);var report=a.Run();
        foreach(var x in report.Parts)Console.WriteLine($"  {x.Title}: {x.Values} · {string.Join(" | ",x.Excluded.Take(3))}");foreach(var f in report.Files)Console.WriteLine($"  {f.Path}: {f.State} {f.Detail}");
        var d=NdsAnalysisProfile.Faithful(a,report,"Copia",DateTime.UtcNow);var made=p.Clean();NdsProfiles.Apply(made,NdsProfiles.Plan(made,d,1));
        C(Print(made)==Print(p),"TheAnalysisRepeatsTheMod "+Differ(made,p));C(report.Files.All(f=>f.State!=ThreeDS.Progressive.Services.RomAnalysis.AnalysisFileState.NotIncluded),"NothingIsLeftOut "+report.Files.Count);
        var traits=NdsRuleInference.Deduce(a,report);foreach(var t in traits)Console.WriteLine($"  {t.Title}: {t.Rule??"—"} ({t.Confidence})");C(traits.Count(t=>t.Rule is not null)>=8,"TheRulesAreFound");
        var again=NdsAnalysisProfile.Structure(a,report,traits,new Dictionary<string,ThreeDS.Progressive.Services.RomAnalysis.TraitChoice>(),"Estructura",DateTime.UtcNow);var other=p.Clean();NdsProfiles.Apply(other,NdsProfiles.Plan(other,again,2));C(Print(other)!=Print(p)&&Problems(other)=="","TheStructureIsDrawnAgain "+Problems(other));
    }
}
