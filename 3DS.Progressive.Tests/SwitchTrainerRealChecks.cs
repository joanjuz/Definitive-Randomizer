using System.Buffers.Binary;
using System.IO;
using pk3DS.Core.NX;

/// <summary>Trainer randomization with the 3DS options on a real Sword/Shield extraction (read-only; not gameplay).</summary>
internal static class SwitchTrainerRealChecks
{
    internal static void Run(string root,bool shield,Action<bool,string> check)
    {
        string R(string relative)=>Path.Combine(root,"romfs",relative.Replace('/',Path.DirectorySeparatorChar));
        byte[] personal=File.ReadAllBytes(R(SwordShieldDataEditor.PersonalPath));
        var source=new Dictionary<string,byte[]>(StringComparer.Ordinal);
        foreach(var (folder,pattern) in new[]{("bin/trainer/trainer_poke","*.bin"),("bin/trainer/trainer_data","*.bin"),("bin/pml/evolution","evo_*.bin"),("bin/pml/waza","*.wazabin")})
            foreach(string f in Directory.GetFiles(R(folder),pattern))source[folder+"/"+Path.GetFileName(f)]=File.ReadAllBytes(f);
        var table=new SwordShieldPersonalTable(personal);var entries=table.Entries().GroupBy(e=>(e.Species,e.Form)).ToDictionary(g=>g.Key,g=>g.First());
        Dictionary<string,byte[]> Run(SwordShieldTrainerExtras extras,SwordShieldSpeciesFilter? filter=null,bool species=true,uint seed=21)
        {var r=SwordShieldGameplay.Generate(source,personal,shield,new SwordShieldGameplayOptions(seed,Trainers:true){RandomizeTrainerSpecies=species,TrainerExtras=extras,SpeciesFilter=filter});var d=new Dictionary<string,byte[]>(source);foreach(var p in r.Files())d[p.Key]=p.Value;return d;}
        IEnumerable<(int Id,byte[] Header,byte[] Team)> Teams(Dictionary<string,byte[]> d)=>d.Keys.Where(k=>k.StartsWith("bin/trainer/trainer_poke/")).Select(k=>(int.Parse(Path.GetFileNameWithoutExtension(k).Split('_').Last()),d[k.Replace("trainer_poke","trainer_data")],d[k])).Where(t=>t.Item2[3]>0);
        IEnumerable<byte[]> Mons(byte[] team)=>Enumerable.Range(0,team.Length/32).Select(i=>team.AsSpan(i*32,32).ToArray());
        ushort U16(byte[] b,int at)=>BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at));

        var d=Run(new());
        check(Teams(d).All(t=>t.Team.Length==t.Header[3]*32),"SwshTrainers_TeamSizesConsistent");
        check(Teams(d).SelectMany(t=>Mons(t.Team)).All(m=>(BinaryPrimitives.ReadUInt32LittleEndian(m.AsSpan(0x1C))&0x3FFFFFFF)==0x3FFFFFFF),"SwshTrainers_MaxIVs");
        check(Teams(d).SelectMany(t=>Mons(t.Team)).All(m=>((m[0]>>4)&3) is >=1 and <=3),"SwshTrainers_RandomAbilitiesOneTwoOrHidden");
        check(Teams(d).All(t=>(BinaryPrimitives.ReadUInt32LittleEndian(t.Header.AsSpan(0x0C))&SwordShieldTrainerRules.MaxAiFlags)==SwordShieldTrainerRules.MaxAiFlags),"SwshTrainers_MaxAI");
        check(Teams(d).SelectMany(t=>Mons(t.Team)).All(m=>Enumerable.Range(0,4).All(i=>U16(m,0x12+i*2) is not (49 or 82))),"SwshTrainers_NoFixedDamageMoves");
        int shiny=Teams(d).SelectMany(t=>Mons(t.Team)).Count(m=>(m[0x1F]&0x40)!=0),all=Teams(d).Sum(t=>t.Header[3]);
        check(shiny>0&&shiny*100<all*8,"SwshTrainers_ShinyChanceAroundThreePercent");
        check(Teams(d).All(t=>U16(t.Header,0)==U16(source["bin/trainer/trainer_data/"+$"trainer_data_{t.Id:000}.bin"],0)),"SwshTrainers_ClassesKeptByDefault");

        var original=Teams(new Dictionary<string,byte[]>(source)).SelectMany(t=>Mons(t.Team)).ToArray();
        check(original.Any(m=>m[0x09]!=0)&&original.Any(m=>(BinaryPrimitives.ReadUInt32LittleEndian(m.AsSpan(0x1C))>>31)!=0),"SwshTrainers_OriginalTeamsDynamaxAndGigantamax");
        var noGmax=Teams(Run(new(){NoGigantamax=true},species:false)).SelectMany(t=>Mons(t.Team)).ToArray();
        check(noGmax.All(m=>m[0x09]==0)&&noGmax.Any(m=>(BinaryPrimitives.ReadUInt32LittleEndian(m.AsSpan(0x1C))>>31)!=0),"SwshTrainers_NoGigantamaxKeepsDynamax");
        var noDmax=Teams(Run(new(){NoDynamax=true},species:false)).SelectMany(t=>Mons(t.Team)).ToArray();
        check(noDmax.All(m=>m[0x09]==0&&(BinaryPrimitives.ReadUInt32LittleEndian(m.AsSpan(0x1C))>>31)==0),"SwshTrainers_NoDynamax");
        check(Teams(Run(new(),species:false)).SelectMany(t=>Mons(t.Team)).Count(m=>m[0x09]!=0)==original.Count(m=>m[0x09]!=0),"SwshTrainers_DynamaxKeptByDefault");
        // C11: natures and EVs.
        var defaults=Teams(Run(new(),species:false)).SelectMany(t=>Mons(t.Team)).ToArray();
        check(defaults.Zip(original).All(p=>p.First.AsSpan(0x01,7).SequenceEqual(p.Second.AsSpan(0x01,7))),"SwshTrainers_NaturesAndEvsKeptByDefault");
        var natured=Teams(Run(new(){RandomNatures=true,RandomEvs=true},species:false)).SelectMany(t=>Mons(t.Team)).ToArray();
        check(natured.All(m=>m[0x01]<25)&&natured.Select(m=>m[0x01]).Distinct().Count()==25&&natured.Zip(original).Count(p=>p.First[0x01]!=p.Second[0x01])>natured.Length/2,"SwshTrainers_RandomNatures");
        check(natured.All(m=>Enumerable.Range(0x02,6).Sum(i=>m[i])==SwordShieldTrainerExtras.EvTotal&&Enumerable.Range(0x02,6).All(i=>m[i]<=SwordShieldTrainerExtras.EvMax&&m[i]%4==0))&&natured.Select(m=>Convert.ToHexString(m,0x02,6)).Distinct().Count()>natured.Length/2,"SwshTrainers_RandomEvsWithinLimits");
        var six=Run(new(SixPokemon:true));
        check(Teams(six).Where(t=>SwordShieldTrainerRules.Important.Contains(t.Id)).All(t=>t.Header[3]>=Math.Min(SwordShieldTrainerRules.TeamTarget(t.Id),6)||t.Header[3]>=SwordShieldTrainerRules.TeamTarget(t.Id))
            &&Teams(six).Where(t=>!SwordShieldTrainerRules.Important.Contains(t.Id)).All(t=>t.Header[3]==source[$"bin/trainer/trainer_data/trainer_data_{t.Id:000}.bin"][3]),"SwshTrainers_SixPokemonForImportantOnly");
        check(Teams(six).Where(t=>SwordShieldTrainerRules.MultiBattle.Contains(t.Id)).All(t=>t.Header[3]<=Math.Max(3,(int)source[$"bin/trainer/trainer_data/trainer_data_{t.Id:000}.bin"][3])),"SwshTrainers_MultiBattlesKeepThree");

        // «6 Pokémon» of the cap table: only the marked trainers, three in multi battles.
        int Before(int id)=>source[$"bin/trainer/trainer_data/trainer_data_{id:000}.bin"][3];
        var marked=Teams(d).Select(t=>t.Id).Where(id=>SwordShieldTrainerRules.Important.Contains(id)&&id is not (149 or 189 or 190)&&Before(id)<SwordShieldTrainerRules.TeamTarget(id)).Take(12).ToArray();
        var some=SwordShieldGameplay.Generate(source,personal,shield,new SwordShieldGameplayOptions(21,Trainers:true){RandomizeTrainerSpecies=true,TrainerRules=new(){Levels=[..marked.Select(id=>new SwordShieldTrainerLevel(id,33){Six=true})]}}).Files();
        check(marked.Length>5&&marked.All(id=>some[$"bin/trainer/trainer_data/trainer_data_{id:000}.bin"][3]==SwordShieldTrainerRules.TeamTarget(id)&&Mons(some[$"bin/trainer/trainer_poke/trainer_poke_{id:000}.bin"]).All(m=>U16(m,0x0A)==33&&U16(m,0x0C)>0))
            &&some.Where(f=>f.Key.Contains("trainer_data")).All(f=>marked.Any(id=>f.Key.EndsWith($"_{id:000}.bin"))),$"SwshTrainers_SixPokemonForTheMarkedTrainers ({marked.Length})");

        var evolutions=SwordShieldTrainerRules.EvolutionMap(SwordShieldDataEditor.Read(SwordShieldDataSection.Evolutions,source,personal));
        var evolved=Run(new(ForceFullyEvolved:true,EvolveLevel:1));
        check(Teams(evolved).SelectMany(t=>Mons(t.Team)).All(m=>{var key=(U16(m,0x0C),U16(m,0x0E));var e=entries.TryGetValue(key,out var x)?x:entries[(key.Item1,0)];return !evolutions.TryGetValue(e.Index,out var next)||!next.Any(n=>entries.ContainsKey(n)||entries.ContainsKey((n.Species,0)));}),"SwshTrainers_ForceFullyEvolved");

        var gen8=Run(new(),new SwordShieldSpeciesFilter(1<<8));
        check(Teams(gen8).SelectMany(t=>Mons(t.Team)).All(m=>SwordShieldEvents.Generation(U16(m,0x0C))==8),"SwshTrainers_GenerationFilter");
        var noLegends=Run(new(),new SwordShieldSpeciesFilter(Legends:false,Mythicals:false));
        check(Teams(noLegends).SelectMany(t=>Mons(t.Team)).All(m=>!SwordShieldEvolutions.IsLegend(U16(m,0x0C))&&!SwordShieldEvolutions.IsMythical(U16(m,0x0C))),"SwshTrainers_LegendFilters");

        var themed=Run(new(TypeTheme:true));
        bool Shares(byte[] team){var types=Mons(team).Select(m=>{var e=entries[(U16(m,0x0C),0)];return new[]{e.Values[(int)SwordShieldField.Type1],e.Values[(int)SwordShieldField.Type2]};}).ToArray();return types.Length==0||Enumerable.Range(0,18).Any(t=>types.All(x=>x.Contains(t)));}
        check(Teams(themed).All(t=>Shares(t.Team)),"SwshTrainers_TypeTheme");

        var classes=Run(new(RandomClass:true));var pool=SwordShieldTrainerRules.ClassPool(Teams(d).Select(t=>(int)U16(source[$"bin/trainer/trainer_data/trainer_data_{t.Id:000}.bin"],0)),true).ToHashSet();
        check(Teams(classes).All(t=>{int before=U16(source[$"bin/trainer/trainer_data/trainer_data_{t.Id:000}.bin"],0),after=U16(t.Header,0);return before==after||pool.Contains(after)&&!SwordShieldTrainerRules.SpecialClasses.Contains(before)&&!SwordShieldTrainerRules.BlacklistedClasses.Contains(before);})
            &&Teams(classes).Any(t=>U16(t.Header,0)!=U16(source[$"bin/trainer/trainer_data/trainer_data_{t.Id:000}.bin"],0)),"SwshTrainers_RandomClassesSafeAndSpecialKept");

        var world=new Dictionary<string,byte[]>(StringComparer.Ordinal){[SwordShieldGameplay.EncountersPath]=File.ReadAllBytes(R(SwordShieldGameplay.EncountersPath))};
        // 3DS Progressive Move Power: every damaging move inside the row of the final level; natural moves included.
        source[SwordShieldDataEditor.LearnPath]=File.ReadAllBytes(R(SwordShieldDataEditor.LearnPath));
        var moveData=SwordShieldMovePower.MoveData(source);var powerFilter=new pk3DS.Core.Randomizers.TrainerMovePowerFilter(pk3DS.Core.Randomizers.TrainerMovePowerTable.Default,moveData);
        var powered=SwordShieldGameplay.Generate(source,personal,shield,new SwordShieldGameplayOptions(21,Trainers:true){RandomizeTrainerSpecies=true,MovePower=SwordShieldMovePowerOptions.Default});
        var poweredTeams=new Dictionary<string,byte[]>(source);foreach(var p in powered.Files())poweredTeams[p.Key]=p.Value;
        var poweredMons=Teams(poweredTeams).SelectMany(t=>Mons(t.Team)).ToArray();
        check(moveData.Count>800&&moveData[33]?.Power==40&&moveData[33].Category==1,"SwshMovePower_ReadsMoveData");
        check(poweredMons.Length>1000&&poweredMons.All(m=>Enumerable.Range(0,4).Select(i=>(int)U16(m,0x12+i*2)).Where(v=>v>0).All(v=>powerFilter.Allows(v,U16(m,0x0A)))),"SwshMovePower_AllMovesInsideTheLevelRow");
        byte[] learnTable=source[SwordShieldDataEditor.LearnPath];int Entry(byte[] m)=>entries.TryGetValue((U16(m,0x0C),U16(m,0x0E)),out var e)?e.Index:entries[(U16(m,0x0C),0)].Index;
        var implicitMons=poweredMons.Where(m=>Enumerable.Range(0,4).All(i=>U16(m,0x12+i*2)==0)).ToArray();
        check(implicitMons.All(m=>SwordShieldMovePower.Natural(SwordShieldMovePower.LearnedUpTo(learnTable,Entry(m),U16(m,0x0A))).Where(v=>v>0).All(v=>powerFilter.Allows(v,U16(m,0x0A)))),"SwshMovePower_NaturalMovesOfEmptySetsInsideTheRow");
        check(!SwordShieldGameplay.Generate(source,personal,shield,new SwordShieldGameplayOptions(21,Trainers:true){RandomizeTrainerSpecies=true}).Changes.Any(c=>c.Field.StartsWith("Movimiento ",StringComparison.Ordinal)),"SwshMovePower_OffLeavesMoves");
        // Moves of the new species: every changed member has the last four it learns at its level, and nothing else of the draw changes.
        var usable=SwordShieldDataEditor.UsableMoves(source).ToHashSet();var own=SwordShieldGameplay.Generate(source,personal,shield,new SwordShieldGameplayOptions(21,Trainers:true){RandomizeTrainerSpecies=true,TrainerRules=new(){SpeciesMoves=true}}).Files();
        var kept=SwordShieldGameplay.Generate(source,personal,shield,new SwordShieldGameplayOptions(21,Trainers:true){RandomizeTrainerSpecies=true}).Files();int moved=0,wrong=0;
        foreach(var (path,team) in own)for(int i=0;i<team.Length/32&&path.Contains("trainer_poke");i++)
        {
            byte[] m=team[(i*32)..(i*32+32)],old=source[path][(i*32)..(i*32+32)],same=kept[path][(i*32)..(i*32+32)];var now=Enumerable.Range(0,4).Select(k=>(int)U16(m,0x12+k*2)).ToArray();var was=Enumerable.Range(0,4).Select(k=>(int)U16(old,0x12+k*2)).ToArray();
            bool changed=U16(m,0x0C)!=U16(old,0x0C)||U16(m,0x0E)!=U16(old,0x0E);
            var expected=!changed||was.All(v=>v==0)?was:SwordShieldMovePower.Natural(SwordShieldMovePower.LearnedUpTo(learnTable,Entry(m),U16(m,0x0A)).Where(usable.Contains).ToArray());
            if(!now.SequenceEqual(expected)||!m[..0x12].SequenceEqual(same[..0x12])||!m[0x1A..].SequenceEqual(same[0x1A..]))wrong++;if(changed&&!now.SequenceEqual(was))moved++;
        }
        check(moved>1000&&wrong==0,$"SwshTrainers_NewSpeciesUseTheirOwnMoves ({moved}, {wrong})");
        var wild=SwordShieldGameplay.Generate(world,personal,shield,new SwordShieldGameplayOptions(21,VisibleEncounters:true,HiddenEncounters:true){SpeciesFilter=new SwordShieldSpeciesFilter(1<<8,false,false)});
        var wildSpecies=wild.Changes.Where(c=>c.Field=="Especie").Select(c=>c.After).ToArray();
        check(wildSpecies.Length>100&&wildSpecies.All(x=>SwordShieldEvents.Generation(x)==8&&!SwordShieldEvolutions.IsLegend(x)&&!SwordShieldEvolutions.IsMythical(x)),"SwshWild_GenerationAndLegendFilters");
        var wildLegacy=SwordShieldGameplay.Generate(world,personal,shield,new SwordShieldGameplayOptions(21,VisibleEncounters:true,HiddenEncounters:true));
        check(wildLegacy.Changes.Where(c=>c.Field=="Especie").Select(c=>c.After).Distinct().Count(x=>SwordShieldEvents.Generation(x)!=8)>0,"SwshWild_OldRecipesKeepEverySpecies");
        var legacy=SwordShieldGameplay.Generate(source,personal,shield,new SwordShieldGameplayOptions(21,Trainers:true){RandomizeTrainerSpecies=true});
        check(legacy.Files().Keys.All(k=>k.Contains("trainer_poke")||k.Contains("trainer_data"))&&legacy.Changes.All(c=>c.Field is "Especie" or "Forma" or "Nivel" or "Gigantamax"),"SwshTrainers_OldRecipesKeepTheEarlierRandomizer");
        var once=Run(new(),null,true,5);var twice=Run(new(),null,true,5);check(once.Count==twice.Count&&once.All(p=>twice[p.Key].AsSpan().SequenceEqual(p.Value)),"SwshTrainers_Deterministic");
    }
}
