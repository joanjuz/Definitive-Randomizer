using System.Buffers.Binary;
using System.IO;
using pk3DS.Core.NX;

/// <summary>P08: alternate forms of trainers, wild encounters and events on a real Sword/Shield extraction (read-only; not gameplay).</summary>
internal static class SwitchFormRealChecks
{
    internal static void Run(string root,bool shield,Action<bool,string> check)
    {
        string R(string relative)=>Path.Combine(root,"romfs",relative.Replace('/',Path.DirectorySeparatorChar));
        byte[] personal=File.ReadAllBytes(R(SwordShieldDataEditor.PersonalPath));
        var present=new SwordShieldPersonalTable(personal).Entries().GroupBy(e=>(e.Species,e.Form)).ToDictionary(g=>g.Key,g=>g.First());
        bool Safe(int species,int form,bool battle=false)=>present.ContainsKey((species,form))&&!SwordShieldForms.IsUnsafe(species,form)&&(battle||form==0||species is not (646 or 800 or 898));

        // Picker rules on the real table.
        var all=new SwordShieldFormOptions(true,true,true);
        check(SwordShieldForms.Allowed(555,present,all).All(f=>f is 0 or 2)&&SwordShieldForms.Allowed(888,present,all).SequenceEqual([0])&&SwordShieldForms.Allowed(890,present,all).SequenceEqual([0]),"SwshForms_BattleOnlyFormsNeverPlaced");
        check(SwordShieldForms.Allowed(52,present,new(true,false,false)).SequenceEqual([0])&&SwordShieldForms.Allowed(52,present,new()).Length>1,"SwshForms_RegionalFormsFollowTheOption");
        check(SwordShieldForms.Allowed(898,present,new()).SequenceEqual([0])&&SwordShieldForms.Allowed(898,present,all).Length>1,"SwshForms_FusionsOnlyWhenAllowed");
        check(SwordShieldForms.Pick(52,present,null,_=>1)==0,"SwshForms_NoOptionsKeepFormZero");

        // Trainers.
        var source=new Dictionary<string,byte[]>(StringComparer.Ordinal);
        foreach(string f in Directory.GetFiles(R("bin/trainer/trainer_poke"),"*.bin"))source["bin/trainer/trainer_poke/"+Path.GetFileName(f)]=File.ReadAllBytes(f);
        foreach(string f in Directory.GetFiles(R("bin/trainer/trainer_data"),"*.bin"))source["bin/trainer/trainer_data/"+Path.GetFileName(f)]=File.ReadAllBytes(f);
        IEnumerable<(int Species,int Form)> Team(SwordShieldFormOptions? forms)
        {
            var r=SwordShieldGameplay.Generate(source,personal,shield,new SwordShieldGameplayOptions(31,Trainers:true){RandomizeTrainerSpecies=true,Forms=forms});
            foreach(var p in r.Files().Where(p=>p.Key.Contains("trainer_poke")))for(int i=0;i+32<=p.Value.Length;i+=32)yield return(BinaryPrimitives.ReadUInt16LittleEndian(p.Value.AsSpan(i+12)),BinaryPrimitives.ReadUInt16LittleEndian(p.Value.AsSpan(i+14)));
        }
        var withForms=Team(new()).ToArray();
        check(withForms.All(m=>Safe(m.Species,m.Form))&&withForms.Count(m=>m.Form!=0)>10,"SwshForms_TrainerFormsArePresentAndSafe");
        check(withForms.Where(m=>m.Form!=0).Any(m=>SwordShieldForms.IsRegional(m.Species,m.Form)),"SwshForms_TrainersReceiveRegionalForms");
        check(Team(null).All(m=>m.Form==0),"SwshForms_TrainersOldRecipesKeepFormZero");
        check(Team(new()).SequenceEqual(withForms),"SwshForms_TrainersDeterministic");

        // Wild encounters.
        var world=new Dictionary<string,byte[]>(StringComparer.Ordinal){[SwordShieldGameplay.EncountersPath]=File.ReadAllBytes(R(SwordShieldGameplay.EncountersPath))};
        (int Species,int Form)[] Wild(SwordShieldFormOptions? forms)
        {
            var r=SwordShieldGameplay.Generate(world,personal,shield,new SwordShieldGameplayOptions(31,VisibleEncounters:true,HiddenEncounters:true){Forms=forms});
            var byLocation=r.Changes.GroupBy(c=>c.Location).ToArray();
            return byLocation.Where(g=>g.Any(c=>c.Field=="Forma")&&g.Any(c=>c.Field=="Especie")).Select(g=>(g.First(c=>c.Field=="Especie").After,g.First(c=>c.Field=="Forma").After)).ToArray();
        }
        var wild=Wild(new());
        check(wild.Length>20&&wild.All(m=>Safe(m.Species,m.Form)),"SwshForms_WildFormsArePresentAndSafe");
        check(Wild(new(true,false,false)).All(m=>!SwordShieldForms.IsRegional(m.Species,m.Form)),"SwshForms_WildWithoutRegionalForms");
        check(Wild(null).All(m=>m.Form==0),"SwshForms_WildOldRecipesKeepFormZero");

        // W08: Max Raid Battles.
        (int Species,int Form,int Ability,int Gmax)[] Raids(byte[] archive)
        {
            var pack=new SwitchGfPack(archive);var fb=new SwitchFlatBuffer(pack.Read(pack.Find(SwordShieldRaidOptions.Member)));var list=new List<(int,int,int,int)>();
            foreach(int t in fb.Tables(fb.Root,0,true))foreach(int e in fb.Tables(t,2,true)){int sp=fb.Field(e,1),fo=fb.Field(e,2),ab=fb.Field(e,4,1),gm=fb.Field(e,5,1);list.Add((sp<0?0:fb.I32(sp),fo<0?0:fb.I32(fo),ab<0?0:fb.Data[ab],gm<0?0:fb.Data[gm]));}
            return list.ToArray();
        }
        byte[] archiveBefore=world[SwordShieldGameplay.EncountersPath];var raidsBefore=Raids(archiveBefore);
        var raided=SwordShieldGameplay.Generate(world,personal,shield,new SwordShieldGameplayOptions(31){Raids=new(),Forms=new()});var raidsAfter=Raids(raided.Files()[SwordShieldGameplay.EncountersPath]);
        check(raidsBefore.Length>500&&raidsAfter.Length==raidsBefore.Length&&raidsAfter.Count(r=>r.Species!=0)==raidsBefore.Count(r=>r.Species!=0),"SwshRaids_SameTablesAndEntries");
        check(raidsAfter.Where(r=>r.Species!=0).All(r=>Safe(r.Species,r.Form)&&!SwordShieldEvolutions.IsLegend(r.Species)&&!SwordShieldEvolutions.IsMythical(r.Species))&&raidsAfter.Zip(raidsBefore).Count(z=>z.First.Species!=z.Second.Species)>raidsBefore.Length/2,"SwshRaids_PresentSafeSpeciesWithoutLegends");
        check(raidsAfter.All(r=>r.Gmax==0)&&raidsBefore.Any(r=>r.Gmax!=0)&&raidsAfter.Where(r=>r.Species!=0).All(r=>r.Ability is 0 or 4),"SwshRaids_NoGigantamaxAndRandomAbility");
        var pack=new SwitchGfPack(archiveBefore);var afterPack=new SwitchGfPack(raided.Files()[SwordShieldGameplay.EncountersPath]);
        check(Enumerable.Range(0,pack.Count).Where(i=>i!=pack.Find(SwordShieldRaidOptions.Member)).All(i=>pack.Read(i).AsSpan().SequenceEqual(afterPack.Read(i))),"SwshRaids_OnlyTheRaidTableChanges");
        var wildOnly=SwordShieldGameplay.Generate(world,personal,shield,new SwordShieldGameplayOptions(31,VisibleEncounters:true,HiddenEncounters:true));
        check(new SwitchGfPack(wildOnly.Files()[SwordShieldGameplay.EncountersPath]).Read(pack.Find(SwordShieldRaidOptions.Member)).AsSpan().SequenceEqual(pack.Read(pack.Find(SwordShieldRaidOptions.Member))),"SwshRaids_OldRecipesLeaveRaids");
        var withLegends=Raids(SwordShieldGameplay.Generate(world,personal,shield,new SwordShieldGameplayOptions(31){Raids=new(false,true)}).Files()[SwordShieldGameplay.EncountersPath]);
        check(withLegends.Any(r=>SwordShieldEvolutions.IsLegend(r.Species)||SwordShieldEvolutions.IsMythical(r.Species)),"SwshRaids_LegendsOnlyWhenChosen");

        // C11: Max Raid rewards.
        int[] Rewards(byte[] archive,string member)
        {
            var p=new SwitchGfPack(archive);var fb=new SwitchFlatBuffer(p.Read(p.Find(member)));var list=new List<int>();
            foreach(int t in fb.Tables(fb.Root,0,true))foreach(int e in fb.Tables(t,1,true)){int at=fb.Field(e,1);list.Add(at<0?0:fb.I32(at));}
            return list.ToArray();
        }
        var rewarded=SwordShieldGameplay.Generate(world,personal,shield,new SwordShieldGameplayOptions(31){RaidRewards=new()}).Files()[SwordShieldGameplay.EncountersPath];
        bool sameShape=true,trsStay=true,allowed=true;int changedRewards=0,totalRewards=0;
        foreach(string member in SwordShieldRaidRewardOptions.Members)
        {
            int[] before=Rewards(archiveBefore,member),after=Rewards(rewarded,member);sameShape&=before.Length==after.Length&&before.Length>0;totalRewards+=before.Length;
            foreach(var (b,a) in before.Zip(after)){if(b!=a)changedRewards++;if(SwordShieldRaidRewardOptions.IsTr(b)!=SwordShieldRaidRewardOptions.IsTr(a))trsStay=false;if(b!=a&&!SwordShieldRaidRewardOptions.IsTr(a)&&!SwordShieldGameplay.IsAllowedItem(a))allowed=false;}
        }
        check(sameShape&&changedRewards>totalRewards/2,"SwshRaidRewards_RandomizedSameTables");
        check(trsStay&&allowed,"SwshRaidRewards_TrsStayTrsAndItemsAllowed");
        var rewardPack=new SwitchGfPack(rewarded);var rewardMembers=SwordShieldRaidRewardOptions.Members.Select(pack.Find).ToHashSet();
        check(Enumerable.Range(0,pack.Count).Where(i=>!rewardMembers.Contains(i)).All(i=>pack.Read(i).AsSpan().SequenceEqual(rewardPack.Read(i))),"SwshRaidRewards_OnlyTheRewardTablesChange");
        var noCandies=SwordShieldGameplay.Generate(world,personal,shield,new SwordShieldGameplayOptions(31){RaidRewards=new(false,true)}).Files()[SwordShieldGameplay.EncountersPath];
        bool candiesGone=true,restKept=true,hadCandies=false;
        foreach(string member in SwordShieldRaidRewardOptions.Members)
            foreach(var (b,a) in Rewards(archiveBefore,member).Zip(Rewards(noCandies,member)))
            {
                if(SwordShieldRaidRewardOptions.IsExpCandy(b))hadCandies=true;
                if(SwordShieldRaidRewardOptions.IsExpCandy(a))candiesGone=false;
                if(!SwordShieldRaidRewardOptions.IsExpCandy(b)&&a!=b)restKept=false;
            }
        check(hadCandies&&candiesGone&&restKept,"SwshRaidRewards_NoCandiesOnlyReplacesCandies");
        var randomNoCandies=SwordShieldGameplay.Generate(world,personal,shield,new SwordShieldGameplayOptions(32){RaidRewards=new(true,true)}).Files()[SwordShieldGameplay.EncountersPath];
        check(SwordShieldRaidRewardOptions.Members.All(m=>Rewards(randomNoCandies,m).All(a=>!SwordShieldRaidRewardOptions.IsExpCandy(a))),"SwshRaidRewards_RandomWithoutCandies");
        check(SwordShieldRaidRewardOptions.Members.All(m=>new SwitchGfPack(raided.Files()[SwordShieldGameplay.EncountersPath]).Read(pack.Find(m)).AsSpan().SequenceEqual(pack.Read(pack.Find(m)))),"SwshRaidRewards_OldRecipesLeaveRewards");

        // C11: Dynamax Adventures. Legendary bosses stay; the rest are present, safe, not legendary, without Gigantamax and with
        // the last four level-up moves of their level.
        var adventureSource=new Dictionary<string,byte[]>(StringComparer.Ordinal){[SwordShieldAdventureOptions.Path]=File.ReadAllBytes(R(SwordShieldAdventureOptions.Path)),[SwordShieldDataEditor.LearnPath]=File.ReadAllBytes(R(SwordShieldDataEditor.LearnPath))};
        (bool Single,int Species,int Form,int Gmax,int Level,int[] Moves)[] Adventure(byte[] data)
        {
            var fb=new SwitchFlatBuffer(data);var list=new List<(bool,int,int,int,int,int[])>();
            foreach(int e in fb.Tables(fb.Root,0,true)){int s=fb.Field(e,0,1),sp=fb.Field(e,8),fo=fb.Field(e,3,1),gm=fb.Field(e,4),lv=fb.Field(e,7);list.Add((s>=0&&fb.Data[s]!=0,sp<0?0:fb.I32(sp),fo<0?0:fb.Data[fo],gm<0?0:fb.I32(gm),lv<0?0:fb.I32(lv),Enumerable.Range(21,4).Select(f=>fb.Field(e,f) is var a&&a>=0?fb.I32(a):0).ToArray()));}
            return list.ToArray();
        }
        var adventureBefore=Adventure(adventureSource[SwordShieldAdventureOptions.Path]);
        var adventureFiles=SwordShieldGameplay.Generate(adventureSource,personal,shield,new SwordShieldGameplayOptions(31){Adventures=new(),Forms=new()}).Files();
        var adventureAfter=Adventure(adventureFiles[SwordShieldAdventureOptions.Path]);
        byte[] learnTable=adventureSource[SwordShieldDataEditor.LearnPath];
        int[] Natural(int species,int form,int level)=>SwordShieldMovePower.Natural(SwordShieldMovePower.LearnedUpTo(learnTable,present.TryGetValue((species,form),out var en)?en.Index:present[(species,0)].Index,level));
        var pairs=adventureBefore.Zip(adventureAfter).ToArray();
        check(adventureBefore.Length>200&&adventureAfter.Length==adventureBefore.Length&&pairs.Where(p=>p.First.Single).All(p=>p.First.Species==p.Second.Species&&p.First.Moves.SequenceEqual(p.Second.Moves)),"SwshAdventures_LegendaryBossesStay");
        var rentals=pairs.Where(p=>!p.First.Single).Select(p=>p.Second).ToArray();
        check(rentals.All(r=>Safe(r.Species,r.Form)&&!SwordShieldEvolutions.IsLegend(r.Species)&&!SwordShieldEvolutions.IsMythical(r.Species)&&r.Gmax==1)&&pairs.Count(p=>!p.First.Single&&p.First.Species!=p.Second.Species)>rentals.Length/2,"SwshAdventures_PresentSafeSpeciesWithoutGigantamax");
        // A row stored with fewer than four moves (Ditto) has no field for the others and is left as it is.
        var rentalPairs=pairs.Where(p=>!p.First.Single).ToArray();
        check(rentalPairs.All(p=>p.First.Moves.Any(m=>m==0)?p.Second.Species==p.First.Species&&p.Second.Moves.SequenceEqual(p.First.Moves):p.Second.Moves.All(m=>m>0)&&p.Second.Moves.SequenceEqual(Natural(p.Second.Species,p.Second.Form,p.Second.Level))),"SwshAdventures_FourLevelUpMovesOfTheirLevel");
        check(adventureFiles.Keys.SequenceEqual([SwordShieldAdventureOptions.Path])&&!SwordShieldGameplay.Generate(adventureSource,personal,shield,new SwordShieldGameplayOptions(31)).Files().Any(),"SwshAdventures_OnlyTheirTableAndOldRecipesLeaveIt");

        // C11: wild levels in percent, alone: only the level bytes change, each one scaled and clamped to 1–100.
        var leveled=new SwitchGfPack(SwordShieldGameplay.Generate(world,personal,shield,new SwordShieldGameplayOptions(31){WildLevelPercent=150}).Files()[SwordShieldGameplay.EncountersPath]);
        bool levelsScaled=true,onlyLevels=true;int scaledLevels=0;
        foreach(string member in new[]{"encount_symbol_"+(shield?"t":"k")+".bin","encount_"+(shield?"t":"k")+".bin"})
        {
            int index=pack.Find(member);var fb=new SwitchFlatBuffer(pack.Read(index));byte[] after=leveled.Read(index);var levelAt=new HashSet<int>();
            foreach(int zone in fb.Tables(fb.Root,1,true))foreach(int sub in fb.Tables(zone,1,true))foreach(int field in new[]{0,1}){int at=fb.Field(sub,field,1);if(at>=0)levelAt.Add(at);}
            if(after.Length!=fb.Data.Length){onlyLevels=false;continue;}
            for(int i=0;i<after.Length;i++)
            {
                if(levelAt.Contains(i)){int b=fb.Data[i];int expected=b==0?0:Math.Clamp((int)Math.Round(b*1.5,MidpointRounding.AwayFromZero),1,100);if(after[i]!=expected)levelsScaled=false;else if(b!=0)scaledLevels++;}
                else if(after[i]!=fb.Data[i])onlyLevels=false;
            }
        }
        check(levelsScaled&&onlyLevels&&scaledLevels>100,"SwshWildLevels_OnlyLevelsScaledAndClamped");
        check(Enumerable.Range(0,pack.Count).Where(i=>i!=pack.Find("encount_symbol_"+(shield?"t":"k")+".bin")&&i!=pack.Find("encount_"+(shield?"t":"k")+".bin")).All(i=>pack.Read(i).AsSpan().SequenceEqual(leveled.Read(i))),"SwshWildLevels_OtherTablesUntouched");

        // Events (statics and gifts); the three starters keep form 0.
        foreach(var section in new[]{SwordShieldDataSection.Statics,SwordShieldDataSection.Gifts})
        {
            string path=SwordShieldDataEditor.EventPath(section);var files=new Dictionary<string,byte[]>(StringComparer.Ordinal){[path]=File.ReadAllBytes(R(path))};
            if(section==SwordShieldDataSection.Gifts)files[SwordShieldGameplay.PlacementPath]=File.ReadAllBytes(R(SwordShieldGameplay.PlacementPath));
            (int Entry,int Species,int Form)[] Events(SwordShieldFormOptions? forms)
            {
                var r=SwordShieldDataEditor.Randomize(section,files,personal,new SwordShieldDataOptions(31){Event=new(){Forms=forms}});
                var after=SwordShieldDataEditor.Read(section,r.Files().Aggregate(new Dictionary<string,byte[]>(files),(d,p)=>{d[p.Key]=p.Value;return d;}),personal);
                return after.GroupBy(c=>c.Entry).Where(g=>g.Any(c=>c.Field=="Forma")&&g.Any(c=>c.Field=="Especie")).Select(g=>(g.Key,g.First(c=>c.Field=="Especie").Value,g.First(c=>c.Field=="Forma").Value)).ToArray();
            }
            var events=Events(new());var original=Events(null);
            if(section==SwordShieldDataSection.Statics)
            {
                var story=SwordShieldDataEditor.Read(section,files,personal).Where(c=>c.Field=="Especie"&&c.Value is 888 or 889 or 890).ToArray();
                var kept=SwordShieldDataEditor.Randomize(section,files,personal,new SwordShieldDataOptions(31){Event=new(){ProtectStoryLegends=true}});
                var old=SwordShieldDataEditor.Randomize(section,files,personal,new SwordShieldDataOptions(31){Event=new()});
                check(story.Length>0&&!kept.Changes.Any(c=>story.Any(s=>s.Location==c.Location))&&old.Changes.Any(c=>story.Any(s=>s.Location==c.Location)),"SwshEvents_StoryLegendsProtectedOnlyWithTheOption");
            }
            check(events.All(e=>Safe(e.Species,e.Form)||original.Contains(e)),"SwshForms_"+section+"_FormsArePresentAndSafe");
            if(section==SwordShieldDataSection.Gifts)
            {
                var r=SwordShieldDataEditor.Randomize(section,files,personal,new SwordShieldDataOptions(31){Event=new(){Forms=new(true,true,true)}});
                check(SwordShieldStarterModels.Gifts(r.Files()[path]).All(g=>g.Form==0),"SwshForms_StartersKeepFormZero");
            }
        }
    }
}
