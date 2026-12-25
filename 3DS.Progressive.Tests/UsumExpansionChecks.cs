using System.IO;
using System.Reflection;
using pk3DS.Core;
using pk3DS.Core.CTR;
using pk3DS.Core.Randomizers;
using pk3DS.Core.Structures;
using pk3DS.Core.Structures.PersonalInfo;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

/// <summary>Ultra Sun/Ultra Moon projects whose tables were enlarged (USUM Expansion): limits, nine-bit abilities, draws and rejections.</summary>
internal static class UsumExpansionChecks
{
    private const int Species=1025,Rows=1031,Moves=921,Items=1024,Abilities=320;

    internal static void Run(Action<bool,string> check)
    {
        void Reject(Action action,string part,string name)
        {
            string? message=null;try{action();}catch(InvalidDataException ex){message=ex.Message;}
            check(message?.Contains(part,StringComparison.Ordinal)==true,name);
        }
        foreach(var version in new[]{GameVersion.XY,GameVersion.ORAS,GameVersion.SM,GameVersion.USUM})
        {
            using var plain=new Fixture(version);
            var limits=GameLimits.Read(plain.Game);var original=GameLimits.Original(version);
            check(!limits.Expanded&&limits.Species==original.Species&&limits.Move==original.Move&&limits.Item==original.Item&&limits.Ability==original.Ability
                &&limits.EmptyMoves.Count==0&&limits.UnusedAbilities.Count==0&&limits.MegaForms.Count==0,$"Expansion_{version}_OriginalGameKeepsItsConstants");
        }
        using(var plain=new Fixture(GameVersion.USUM))
        {
            var picker=new SpeciesRandomizer(plain.Game){G7=true,G8=true,G9=true,L=true,E=true};
            check(picker.GetAllowedSpeciesPool().Max()==807,"Expansion_OriginalPoolNeverPasses807");
            check(ReferenceEquals(ExpandedSpecies.FinalEvolutions(plain.Game),Legal.FinalEvolutions_7)&&ReferenceEquals(ExpandedSpecies.Legendaries(plain.Game),Legal.Legendary_USUM)
                &&ReferenceEquals(ExpandedSpecies.Mythicals(plain.Game),Legal.Mythical_USUM)&&ReferenceEquals(ExpandedSpecies.BasicStarters(plain.Game),Legal.BasicStarters_7),"Expansion_OriginalListsAreTheSameObjects");
            Family(plain,807);check(!GameLimits.Read(plain.Game).Expanded,"Expansion_OriginalFamilyTableIsNotExpanded");
            string family=Path.Combine(plain.Game.RomFS,"a/0/1/8");
            plain.WriteGarc(family,Enumerable.Range(0,Species+2).Select(_=>new byte[4]).ToArray(),plain.Game.GetGARCReference("personal"));
            check(GameLimits.FamilySpecies(family) is null&&!GameLimits.Read(plain.Game).Expanded,"Expansion_AnotherTableInItsPlaceIsNotExpanded");
            File.WriteAllBytes(family,[]);check(GameLimits.FamilySpecies(family) is null,"Expansion_EmptyFamilyTableIsNotExpanded");
        }

        // Nine-bit abilities: the high bits live in byte 0x53, whose other bits are kept.
        var data=new byte[0x54];data[0x53]=0xF8;var info=new PersonalInfoSM(data);
        info.Abilities=[320,25,256];
        check(info.Abilities.SequenceEqual([320,25,256])&&info.Write()[0x53]==(0xF8|1|4),"Expansion_AbilitiesUseNineBitsAndKeepTheRestOfTheByte");
        info.Abilities=[65,300,1];
        check(info.Abilities.SequenceEqual([65,300,1])&&info.Write()[0x53]==(0xF8|2),"Expansion_ReplacingAHighAbilityClearsItsBit");
        var low=new PersonalInfoSM(new byte[0x54]);low.Abilities=[233,1,2];check(low.Write()[0x53]==0,"Expansion_OriginalAbilitiesLeaveTheByteAtZero");

        using var f=new Fixture(GameVersion.USUM);var game=Expand(f);var l=game.Limits;
        check(l is {Expanded:true,Species:Species,Move:Moves-1,Item:Items-1,Ability:Abilities-1}&&game.MaxSpeciesID==Species&&game.Info.MaxSpeciesID==Species,"Expansion_LimitsComeFromTheTables");
        check(l.EmptyMoves.SetEquals([730,757])&&!l.EmptyMoves.Contains(729),"Expansion_MovesWithoutDataAreExcluded");
        check(!l.UnusedAbilities.Contains(310)&&l.UnusedAbilities.Contains(301)&&l.UnusedAbilities.Contains(318)&&l.UnusedAbilities.Where(a=>a<=233).ToHashSet().SetEquals([161,176,197,208,210,211]),"Expansion_AbilitiesWithoutOwnerOrNameAreExcluded");
        check(ExpandedSpecies.BoundAbilities.All(l.UnusedAbilities.Contains)&&!new[]{121,209,225}.Any(l.UnusedAbilities.Contains),"Expansion_AbilitiesOfOneSpeciesAreExcludedUnlessAPatchOpensThem");
        // Random evolutions: never into itself (nor a form into its own species), and the shared type is the one of the Pokémon that evolves.
        byte[] Route(int target){var bytes=new byte[64];for(int k=0;k<8;k++){BitConverter.GetBytes((ushort)4).CopyTo(bytes,k*8);BitConverter.GetBytes((ushort)target).CopyTo(bytes,k*8+4);bytes[k*8+7]=20;}return bytes;}
        var typed=game.Personal.Table.Take(808).Select(p=>p.Types.ToArray()).ToArray();
        for(int s=1;s<=807;s++)game.Personal[s].Types=[s%18,s%18];
        var routes=Enumerable.Range(0,808).Select(s=>(EvolutionSet)new EvolutionSet7(Route(s==0?1:s%807+1))).ToArray();
        using(RngContext.ForOperation(11,Guid.NewGuid()).Scope())
        {
            var engine=new EvolutionRandomizer(game,routes);engine.Randomizer.rBST=false;engine.Randomizer.rType=true;engine.Randomizer.L=engine.Randomizer.E=engine.Randomizer.G7=true;engine.Randomizer.Initialize();engine.Execute();
        }
        check(Enumerable.Range(1,807).All(s=>routes[s].PossibleEvolutions.All(e=>e.Species!=s&&e.Species%18==s%18)),"Evolutions_NeverIntoItselfAndSharingTheTypeOfTheOneThatEvolves");
        for(int s=1;s<=807;s++)game.Personal[s].Types=typed[s];
        check(game.Personal.GetRowSpecies(25,game.MaxSpeciesID)==25&&Enumerable.Range(1,game.MaxSpeciesID).Where(s=>game.Personal[s].FormeCount>1).All(s=>game.Personal.GetRowSpecies(game.Personal.GetFormIndex(s,1),game.MaxSpeciesID)==s),"Personal_FormRowsKnowTheirSpecies");
        // «Expandir» to fewer moves than the set has, with its levels kept.
        var longer=new Learnset[]{new Learnset6([33,0,1,0,45,0,3,0,52,0,7,0,55,0,9,0,0xFF,0xFF,0xFF,0xFF])};
        using(RngContext.ForOperation(7,Guid.NewGuid()).Scope())new LearnsetRandomizer(game,longer){Expand=true,ExpandTo=2,Spread=false}.Execute();
        check(longer[0].Levels.SequenceEqual([1,3])&&longer[0].Moves.Length==2,"Expansion_ASetLongerThanTheChosenSizeKeepsItsFirstLevels");
        check(l.MegaForms.SetEquals([(6,1),(6,2),(870,1)])&&l.MegaStones[6].SequenceEqual([660,678])&&l.MegaStones[870].SequenceEqual([1019]),"Expansion_MegasComeFromTheTable");

        int[] Pool(bool g8,bool g9,bool legendary,bool mythical)=>new SpeciesRandomizer(game){G1=false,G2=false,G3=false,G4=false,G5=false,G6=false,G8=g8,G9=g9,L=legendary,E=mythical}.GetAllowedSpeciesPool();
        check(Pool(true,false,true,true).Order().SequenceEqual(Enumerable.Range(808,98))&&Pool(false,true,true,true).Order().SequenceEqual(Enumerable.Range(906,120)),"Expansion_GenerationsCoverTheirRange");
        check(!Pool(true,true,false,false).Intersect([888,1007,984,1010,808,893,1025]).Any()&&Pool(true,true,true,false).Contains(1007)&&!Pool(true,true,true,false).Contains(1025)&&Pool(true,true,false,true).Contains(1025),"Expansion_LegendariesParadoxAndMythicalsFollowTheirSwitch");
        var finals=ExpandedSpecies.FinalEvolutions(game);
        check(finals.Contains(1019)&&finals.Contains(983)&&!finals.Contains(625)&&!finals.Contains(1012)&&finals.Distinct().Count()==finals.Length&&!finals.Intersect(ExpandedSpecies.Legendary89).Any(),"Expansion_FinalEvolutionsAreUpdated");
        check(ExpandedSpecies.Forms(game,6,false).SequenceEqual([0])&&ExpandedSpecies.Forms(game,6,true).Length==3&&ExpandedSpecies.Forms(game,870,false).SequenceEqual([0])&&ExpandedSpecies.Forms(game,52,false).SequenceEqual([0,1,2]),"Expansion_BattleFormsNeedTheirSwitchAndRegionalOnesDoNot");

        using(RngContext.ForOperation(0x1234UL,Guid.NewGuid()).Scope())
        {
            var moves=new MoveRandomizer(game){rSTAB=false};var drawn=Enumerable.Range(0,600).SelectMany(_=>moves.GetRandomMoveset([1,2])).ToHashSet();
            check(drawn.Contains(920)&&!drawn.Overlaps(l.EmptyMoves)&&drawn.Max()==920,"Expansion_MoveDrawsReachTheLastMoveWithoutEmptyOnes");
            var table=game.Personal.Table;var randomizer=new PersonalRandomizer(table,game){ModifyAbilities=true};
            for(int i=1;i<table.Length;i++)randomizer.Randomize(table[i],i);
            var abilities=table.Skip(1).SelectMany(p=>p.Abilities).ToHashSet();
            check(abilities.Contains(310)&&!abilities.Overlaps(l.UnusedAbilities)&&abilities.Min()>0,"Expansion_AbilityDrawsReachNewOnesWithoutUnusedSlots");
        }
        game.InitializePersonal();

        // The classic engine is closed with their reason before reading anything.
        if(ReferenceEquals(f.Session.GameConfiguration,game))
        {
            string? Refusal(Action action){try{action();}catch(NotSupportedException ex){return ex.Message;}return null;}
            check(Refusal(()=>new BatchRomExecution(f.Session).Preflight(new("none.json",Path.GetTempPath(),"x",1,false,false,true)))==BatchRomExecution.ExpandedNotice,"Expansion_ClassicBatchIsRefusedWithItsReason");
        }
        else throw new InvalidOperationException("The fixture session has another configuration.");
        // The official profiles are adapted when chosen: every profile, alone and with each of its add-ons, for both titles.
        if(OfficialCatalogResources.Current.Catalog is {} catalog)
        {
            int seen=0;var bad=new List<string>();
            foreach(var p in catalog.Manifest.Profiles.Where(p=>p.Families.Any(x=>x.Family=="USUM")))
                foreach(ulong title in new[]{0x00040000001B5000UL,0x00040000001B5100UL})
                    foreach(string[] addons in p.Addons.Where(a=>a.Families.Contains("USUM")).Select(a=>new[]{a.Key}).Prepend([]))
                    {
                        var plain=catalog.Select(p.Key,"USUM",title,addons);string before=plain.Document.Integrity.DocumentSha256;var s=OfficialCatalog.ForExpansion(plain);seen++;
                        var document=ProfileV2.Read(ProfileV2.Write(s.Document));var ids=document.Operations.Select(o=>o.Id).ToHashSet();
                        bool Generations(ProfileV2Operation o,string section,string prefix)=>o.Config[section] is not System.Text.Json.Nodes.JsonObject c||c[prefix+"7"] is not {} seven||c[prefix+"8"]?.ToJsonString()==seven.ToJsonString()&&c[prefix+"9"]?.ToJsonString()==seven.ToJsonString();
                        if(document.Operations.Any(o=>!o.Requires.Contains(GameProjectSession.ExpandedSpeciesCapability)||!Generations(o,"Options","G")||!Generations(o,"Controls","CHK_G"))
                            ||!s.Selection.All(ids.Contains)||s.Selection.Count==0||ProfileV2.SelectionProblem(document,s.Selection.ToArray(),ProfileOperationRegistry.Default) is not null||plain.Document.Integrity.DocumentSha256!=before||catalog.Official(document) is not null
                            ||!document.Operations.Any(o=>o.Config["Options"]?["G9"] is not null||o.Config["Controls"]?["CHK_G9"] is not null))bad.Add(p.Key+"+"+string.Join("+",addons));
                    }
            // The exception of the four installers is only for adapted operations: the original ones keep declaring every byte they change.
            var original=catalog.Select("OF-03","USUM",0x00040000001B5000UL,[]).Document.Operations;var adapted=OfficialCatalog.ForExpansion(catalog.Select("OF-03","USUM",0x00040000001B5000UL,[])).Document.Operations;
            check(!original.Any(OfficialCatalog.InstallerChecks)&&!original.Any(o=>OfficialCatalog.InstallerChecks(o with{Preconditions=[]}))
                &&adapted.Where(OfficialCatalog.InstallerChecks).Select(o=>o.Type).Order().SequenceEqual(["patch.mega-ability-sync","patch.move-relearner","patch.nature-mints","patch.persistent-items","patch.player-level-caps","patch.rare-candy","trades.accept-any"]),"Expansion_OnlyAdaptedInstallersSkipRecordedHashes");
            check(seen>=16&&bad.Count==0,$"Expansion_OfficialProfilesAreAdapted ({seen}) "+string.Join(", ",bad));
        }
        else throw new InvalidOperationException("The official catalog did not load.");
        // The pocket table grows with the items; the original one still ends at 959.
        var pockets=new byte[Items/2];pk3DS.Core.Modding.Research.UsumItemPocketTable.Write(pockets,1023,4);
        check(pk3DS.Core.Modding.Research.UsumItemPocketTable.Read(pockets,1023)==4,"Expansion_PocketTableCoversNewItems");
        Reject(()=>pk3DS.Core.Modding.Research.UsumItemPocketTable.Read(new byte[480],960),"960 registros","Expansion_OriginalPocketTableKeepsItsLimit");

        // Each table that disagrees is named in the rejection.
        var sets=game.Learnsets;Set(game,"Learnsets",sets.Take(976).ToArray());Reject(()=>GameLimits.Read(game),"976 filas de movimientos por nivel","Expansion_ShortLevelUpTableIsRejected");Set(game,"Learnsets",sets);
        Family(f,1000);Reject(()=>GameLimits.Read(game),"las formas alternativas empiezan en la fila 1026","Expansion_FamilyAndFormsMustAgree");Family(f,Species);
        check(GameLimits.Read(game).Expanded,"Expansion_ConsistentTablesAreAcceptedAgain");
    }
    private static void Set(GameConfig game,string name,object value)=>typeof(GameConfig).GetProperty(name)!.SetValue(game,value);
    private static void Family(Fixture f,int species)
    {
        byte[][] rows=Enumerable.Range(0,species+1).Select(i=>BitConverter.GetBytes((ushort)i)).ToArray();
        f.WriteGarc(Path.Combine(f.Game.RomFS,"a/0/1/8"),[..rows,rows.SelectMany(r=>r).ToArray()],f.Game.GetGARCReference("personal"));
    }
    /// <summary>Enlarges a synthetic Ultra Sun: 1025 species, forms from row 1026 and new moves, items and abilities.</summary>
    private static GameConfig Expand(Fixture f)
    {
        var game=f.Game;Family(f,Species);
        byte[] Row(int id)
        {
            var p=new PersonalInfoSM(new byte[0x54]);
            p.HP=p.ATK=p.DEF=p.SPA=p.SPD=p.SPE=70;p.Types=[1,2];p.FormeCount=id is 6 or 52?3:id==870?2:1;
            p.Abilities=[id==1?310:id==2?318:id==3?234:65,1,2];
            byte[] raw=p.Write();
            int first=id switch{6=>1026,52=>1028,870=>1030,_=>0};BitConverter.GetBytes((ushort)first).CopyTo(raw,0x1C);return raw;
        }
        byte[][] personal=Enumerable.Range(0,Rows).Select(Row).ToArray();
        f.WriteGarc(f.PersonalPath,[..personal,personal.SelectMany(r=>r).ToArray()],game.GetGARCReference("personal"));game.InitializePersonal();
        byte[][] moves=Enumerable.Range(0,Moves).Select(i=>{var m=new Move7(new byte[0x28]);m.Type=i%18;m.Category=i%3;m.Power=70;m.Accuracy=100;m.PP=i is 730 or 757?0:10;return m.Write();}).ToArray();
        f.WriteGarc(f.MovePath,[Mini.PackMini(moves,"WD")],game.GetGARCReference("move"));game.InitializeMoves();
        void Table(string name,int count,Func<int,byte[]> row)=>f.WriteGarc(Path.Combine(game.RomFS,game.GetGARCFileName(name)),Enumerable.Range(0,count).Select(row).ToArray(),game.GetGARCReference(name));
        Table("levelup",Rows,_=>[1,0,1,0,255,255,255,255]);game.InitializeLearnset();
        Table("evolution",Rows,_=>new byte[0x40]);game.InitializeEvos();
        Table("item",Items,_=>new byte[0x24]);
        static byte[] Mega(params (int Form,int Item)[] slots)
        {
            var raw=new byte[16];
            for(int i=0;i<slots.Length;i++){raw[i*8]=(byte)slots[i].Form;raw[i*8+2]=1;BitConverter.GetBytes((ushort)slots[i].Item).CopyTo(raw,i*8+4);}
            return raw;
        }
        Table("megaevo",Rows,i=>i switch{6=>Mega((1,660),(2,678)),870=>Mega((1,1019)),_=>Mega()});
        var names=(string[][])typeof(GameConfig).GetProperty("GameTextStrings")!.GetValue(game)!;
        void Names(TextName name,int count,params int[] blank)=>names[game.GameText.First(t=>t.Name==name).Index]=Enumerable.Range(0,count).Select(i=>blank.Contains(i)?"—":"Nombre"+i).ToArray();
        Names(TextName.SpeciesNames,Species+1);Names(TextName.MoveNames,Moves);Names(TextName.ItemNames,Items);Names(TextName.AbilityNames,Abilities,318);
        typeof(GameConfig).GetMethod("InitializeGameInfo",BindingFlags.Instance|BindingFlags.NonPublic)!.Invoke(game,null);
        return game;
    }

    /// <summary>
    /// <c>--usum-expansion-real &lt;copia con el mod&gt; &lt;copia randomizada&gt;</c> (read only): reopens a project randomized by
    /// <c>--seed-matrix-single</c> and checks every table against the limits of the project.
    /// </summary>
    internal static void RunReal(string source,string randomized,Action<bool,string> check,bool everything=true)
    {
        var before=GameProjectSession.Open(source,false);var after=GameProjectSession.Open(randomized,false);
        var game=after.GameConfiguration;var l=game.Limits;
        Console.WriteLine($"species {l.Species}, moves {l.Move} ({l.EmptyMoves.Count} empty), items {l.Item}, abilities {l.Ability} (excluded: {string.Join(",",l.UnusedAbilities.Order())}), Mega forms {l.MegaForms.Count}, stones for {l.MegaStones.Count} species");
        check(l.Expanded&&before.GameConfiguration.Limits.Expanded,"The project is recognised as enlarged");
        var original=before.GameConfiguration;
        foreach(var (index,p) in original.Personal.Table.Select((p,i)=>(i,p)).Where(x=>x.p.Abilities.Any(l.UnusedAbilities.Contains)))
            Console.WriteLine($"mod: row {index} has the unnamed ability {string.Join("/",p.Abilities)}");

        var species=new HashSet<int>();var moves=new HashSet<int>();var bad=new List<string>();
        void Pokemon(string where,int s,int form)
        {
            species.Add(s);
            if(s<1||s>l.Species)bad.Add($"{where}: species {s}");
            else if(form!=30&&form>0&&form>=game.Personal.Table[s].FormeCount)bad.Add($"{where}: {s} form {form} of {game.Personal.Table[s].FormeCount}");
            else if(form>0&&l.MegaForms.Contains((s,form)))bad.Add($"{where}: {s} has the battle form {form}");
        }
        void Move(string where,int m){if(m==0)return;moves.Add(m);if(m>l.Move||l.EmptyMoves.Contains(m)||Legal.Z_Moves.Contains(m))bad.Add($"{where}: move {m}");}
        void Editor(IProjectEditor old,IProjectEditor now,string name)
        {
            int start=bad.Count,changed=0;species.Clear();moves.Clear();
            foreach(var entry in now.Entries)
            {
                var a=EditorValues.Flatten(old.Read(entry.Id));var b=EditorValues.Flatten(now.Read(entry.Id));
                foreach(var (key,value) in b)
                {
                    if(a.GetValueOrDefault(key,-1)==value)continue;
                    if(key.EndsWith("Species",StringComparison.Ordinal)&&value>0){changed++;Pokemon(name+" "+entry.Id+" "+key,value,b.GetValueOrDefault(key[..^7]+"Form"));}
                    else if(key.Contains("Move",StringComparison.Ordinal)&&!key.StartsWith("Has",StringComparison.Ordinal)){changed++;Move(name+" "+entry.Id+" "+key,value);}
                }
            }
            Console.WriteLine($"{name}: {changed} values changed; {species.Count(s=>s>807)} of {species.Count} species and {moves.Count(m=>m>728)} of {moves.Count} moves are new");
            check(bad.Count==start,$"{name}: every changed species, form and move exists and can be used"+(bad.Count>start?" · "+string.Join("; ",bad.Skip(start).Take(8)):""));
            check((changed>0||!everything)&&(species.Count<60||species.Any(s=>s>807))&&(!everything&&species.Count<60||moves.Count<60||moves.Any(m=>m>728)),$"{name}: the new content takes part");
        }
        Editor(new GameEncounterService(before),new GameEncounterService(after),"Salvajes");
        Editor(new GameTrainerService(before),new GameTrainerService(after),"Entrenadores");
        Editor(new GameStaticEncounterService(before),new GameStaticEncounterService(after),"Estáticos");
        Editor(new GameEggMoveService(before),new GameEggMoveService(after),"Movimientos huevo");

        foreach(var (editor,keys) in new (IProjectEditor,string[])[]{(new GameEncounterService(after),["G8","G9"]),(new GameStaticEncounterService(after),["G8","G9"]),(new GameTrainerService(after),["CHK_G8","CHK_G9"])})
            check(keys.All(k=>editor.RandomOptions.SelectMany(g=>g.Fields).Count(x=>x.Key==k)==1),$"{editor.Title}: offers generations 8 and 9");

        int[] levelUp=game.Learnsets.Where((s,i)=>i>0&&!s.Moves.SequenceEqual(original.Learnsets[i].Moves)).SelectMany(s=>s.Moves).Distinct().ToArray();
        check((levelUp.Any(m=>m>728)||!everything&&levelUp.Length<60)&&!levelUp.Any(m=>m>l.Move||l.EmptyMoves.Contains(m)),$"Level Up: {levelUp.Count(m=>m>728)} new moves of {levelUp.Length}, none without data");
        int[] targets=game.Evolutions.SelectMany(e=>e.PossibleEvolutions).Where(e=>e.Method>0).Select(e=>e.Species).Distinct().ToArray();
        check(targets.Any(s=>s>807)&&targets.All(s=>s>=1&&s<=l.Species),$"Evoluciones: {targets.Count(s=>s>807)} new species of {targets.Length}");
        int[] abilities=game.Personal.Table.Skip(1).SelectMany(p=>p.Abilities).Distinct().ToArray();
        int[] unnamed=abilities.Where(l.UnusedAbilities.Contains).Where(a=>everything||!original.Personal.Table.Any(p=>p.Abilities.Contains(a))).ToArray();
        check(abilities.Any(a=>a>255)&&unnamed.Length==0&&abilities.Max()<=l.Ability,$"Habilidades: {abilities.Count(a=>a>233)} new of {abilities.Length}, none without name");
        var machines=new GameMachineTutorService(after);
        int[] taught=[..machines.Machines.Select(m=>m.MoveId),..machines.Tutors.Select(t=>t.MoveId)];
        check(taught.All(m=>m>0&&m<=l.Move&&!l.EmptyMoves.Contains(m)),$"MT y tutores: {taught.Count(m=>m>728)} new moves of {taught.Length}");
        check(game.Personal.Table.Length==original.Personal.Table.Length&&game.Learnsets.Length==original.Learnsets.Length&&game.Moves.Length==original.Moves.Length,"The tables keep their size");
    }

    /// <summary>
    /// <c>--usum-expansion-profile &lt;copia con el mod&gt; &lt;extracción original&gt; &lt;salida nueva&gt;</c>: the profile of a randomized enlarged
    /// project reproduces it file by file on another copy, is refused with its reason by the original game, and a profile recorded in the
    /// original game still plans on the enlarged one. Light copies; both sources are only read.
    /// </summary>
    internal static async Task RunProfile(string mod,string plain,string output,Action<bool,string> check)
    {
        output=Path.GetFullPath(output);if(Directory.Exists(output))throw new IOException("Use a new output folder.");
        string a=Path.Combine(output,"A"),b=Path.Combine(output,"B"),c=Path.Combine(output,"C");
        DeterministicMatrixProbe.Light(mod,a);DeterministicMatrixProbe.Light(mod,b);DeterministicMatrixProbe.Light(plain,c);
        DeterministicMatrixProbe.Repair(a);DeterministicMatrixProbe.Steps(a,check);
        var profile=ProfileExecutorChecks.FromHistory(GameProjectSession.Open(a,false));
        check(profile.Operations.Length>10&&profile.Operations.All(o=>o.Requires.Contains(GameProjectSession.ExpandedSpeciesCapability)),$"Every operation of the profile ({profile.Operations.Length}) requires the enlarged game");

        DeterministicMatrixProbe.Use(b);
        var plan=ProfileRunner.Plan(profile,GameProjectSession.Open(b,false),new());
        check(plan.Executable,"The profile plans on another enlarged copy "+string.Join(" | ",plan.Problems.Select(p=>p.Operation+" "+p.Message)));
        await ProfileRunner.ExecuteAsync(plan,GameProjectSession.Open(b,false));
        var (added,removed,modified)=DeterministicMatrixProbe.Compare(DeterministicMatrixProbe.LightGame(a),DeterministicMatrixProbe.LightGame(b));
        check(added.Length+removed.Length+modified.Length==0,"The profile leaves exactly the files of the editors "+string.Join(", ",modified.Take(8)));

        DeterministicMatrixProbe.Use(c);
        var refused=ProfileRunner.Plan(profile,GameProjectSession.Open(c,false),new());
        check(!refused.Executable&&refused.Problems.Count(p=>p.Code=="requirement-unmet"&&p.Message.Contains("USUM Expansion",StringComparison.Ordinal))==profile.Operations.Length,"The original game refuses it with its reason");
        DeterministicMatrixProbe.Steps(c,check,"Encuentros salvajes","Entrenadores","Estáticos Gen7","Level Up");
        var old=ProfileExecutorChecks.FromHistory(GameProjectSession.Open(c,false));
        check(old.Operations.Length==4&&old.Operations.All(o=>!o.Requires.Contains(GameProjectSession.ExpandedSpeciesCapability)),"A profile of the original game carries no new requirement");
        DeterministicMatrixProbe.Use(b);
        var accepted=ProfileRunner.Plan(old,GameProjectSession.Open(b,false),new());
        check(accepted.Executable,"A profile of the original game plans on the enlarged one "+string.Join(" | ",accepted.Problems.Select(p=>p.Operation+" "+p.Message)));
    }

    /// <summary>
    /// <c>--usum-expansion-official &lt;copia con el mod&gt; &lt;salida nueva&gt; &lt;OF-xx[,OF-xx…]&gt;</c>: every official profile named, as the manager
    /// chooses it for an enlarged project, runs on a light copy and leaves only valid content. The source is only read; the copies are deleted.
    /// </summary>
    internal static async Task RunOfficial(string mod,string output,string keys,Action<bool,string> check)
    {
        output=Path.GetFullPath(output);if(Directory.Exists(output))throw new IOException("Use a new output folder.");
        var catalog=OfficialCatalogResources.Current.Catalog??throw new InvalidOperationException(OfficialCatalogResources.Current.Error);
        foreach(string key in keys.Split(','))
        {
            string copy=Path.Combine(output,key);DeterministicMatrixProbe.Light(mod,copy);foreach(string header in Directory.GetFiles(mod,"*header.bin"))File.Copy(header,Path.Combine(copy,Path.GetFileName(header)));DeterministicMatrixProbe.Repair(copy);DeterministicMatrixProbe.Use(copy);
            var selection=catalog.Select(key,GameProjectSession.Open(copy,false),[]);
            var read=ProfileV2.Read(ProfileV2.Write(selection.Document));
            check(read.Integrity.DocumentSha256==selection.Document.Integrity.DocumentSha256&&catalog.Official(read) is null,key+": the adapted document is valid and is a user profile once saved");
            var plan=ProfileRunner.Plan(selection.Document,GameProjectSession.Open(copy,false),new(){Master=20261223,Selection=selection.Selection});
            check(plan.Executable,key+" plans "+string.Join(" | ",plan.Problems.Select(p=>p.Code+" "+p.Message.Split('\n')[0])));
            var report=await ProfileRunner.ExecuteAsync(plan,GameProjectSession.Open(copy,false));
            check(report.Units.Count==selection.Selection.Count,$"{key}: applies its {selection.Selection.Count} operations");
            RunReal(mod,copy,check,everything:false);
            Directory.Delete(copy,true);
        }
    }
}
