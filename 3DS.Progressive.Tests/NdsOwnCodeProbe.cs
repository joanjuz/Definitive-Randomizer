using System.IO;
using System.Security.Cryptography;
using pk3DS.Core.BDSP;
using pk3DS.Core.NDS;
using ThreeDS.Progressive.Services.Nds;


/// <summary>The mechanics of Diamond, Platinum and HeartGold with code of their own, on the owner's dumps. The copies stay in the folder for verify.py.</summary>
internal static class NdsOwnCodeProbe
{
    internal static void Run(string output,IEnumerable<string> roms)
    {
        int checks=0,failed=0;void Check(bool ok,string name){checks++;if(!ok)failed++;Console.WriteLine((ok?"PASS ":"FAIL ")+name);}
        bool Refuses(Action a){try{a();return false;}catch(Exception e) when(e is ArgumentException or InvalidDataException){return true;}}
        // One byte: the badges are compared with zero instead of eight.
        static bool OnlyTheBadges(byte[] before,byte[] after,byte compare)=>before.Length==after.Length&&Enumerable.Range(0,before.Length).Where(i=>before[i]!=after[i]).ToArray() is [var at]&&before[at]==8&&after[at]==0&&after[at+1]==compare;
        static string Hash(string path){using var s=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(s));}
        if(Directory.Exists(output))throw new IOException("La carpeta de salida ya existe: "+output);
        Directory.CreateDirectory(output);
        var all=new NdsTweakOptions{ExperiencePercent=250,PlayerLevelCaps="16,24,30,34,40,44,48,54,66",ShinyRolls=64,PersistentItems=true,EndlessCandy=true,EndlessRepel=true,EndlessCure=true,BadgeShop="2,-1,5,6",SinglePurchase=true,UnlimitedItems="4,17",RememberMoves=true,RenameInMenu=true,SeveralCandies=true,SwitchChanges=BdspChange.NoTrainerBag|BdspChange.TradesObey|BdspChange.SecretTrades};
        foreach(string source in roms.Select(Path.GetFullPath))
        {
            string before=Hash(source),code;
            using(var rom=NdsRom.Open(source))
            {
                var game=NdsUprChecks.Game.Open(rom);code=game.Code;string T(string n)=>$"Nds_OwnCode_{code}_{n}";
                // The trades without the name of the Pokémon given: some lines of some dialogues, and only once.
                void Secret(IReadOnlyList<GameTextBankFile> said,Func<IReadOnlyList<GameTextBankFile>> read,int lines)
                {
                    var secret=new NdsTweakOptions{SwitchChanges=BdspChange.SecretTrades};var kept=game.Tweak(secret);var now=read();
                    var changed=said.Zip(now).SelectMany(f=>f.First.Lines.Zip(f.Second.Lines)).Where(l=>l.First!=l.Second).ToArray();
                    Check(kept.Files.Count==1&&kept.Arm9 is null&&kept.Overlays.Count==0&&kept.Changes.Count==1&&said.Count==now.Count&&said.Zip(now).All(f=>f.First.Lines.Count==f.Second.Lines.Count)&&changed.Length==lines&&changed.All(l=>l.Second.Contains("Pokémon",StringComparison.OrdinalIgnoreCase))&&Refuses(()=>game.Tweak(secret)),T("SecretTrades")+" "+changed.Length);
                }
                if(!game.Gen4){Check(Refuses(()=>game.Tweak(new(){ShinyRolls=5000}))&&Refuses(()=>game.Tweak(new(){SeveralCandies=true})),T("Gen5Refuses"));
                    // Shiny: the overlay of the field, and the number can change later.
                    byte[] wild5=game.D5.ReadOverlay(game.D5.Profile.FieldOverlay);var rolls5=new[]{8,512,1024,64}.Select(n=>game.Tweak(new(){ShinyRolls=n})).ToArray();
                    Check(NdsTweaks.ShinyProblem(game.D5) is null&&rolls5.All(r=>r.Overlays.Count==1&&r.Files.Count==0&&r.Changes.Count==1)&&rolls5[0].Changes[0].Before==1&&rolls5[1].Changes[0].Before==8&&rolls5[2].Changes[0].Before is 511 or 512&&rolls5[3].Changes[0].Before is >1018 and <=1024
                        &&game.D5.ReadOverlay(game.D5.Profile.FieldOverlay).Where((b,i)=>b!=wild5[i]).Count() is >3 and <153,T("Shiny"));
                    File.WriteAllBytes(Path.Combine(output,code+"-wild.bin"),game.D5.ReadOverlay(game.D5.Profile.FieldOverlay));
                    var original=game.D5.CopyNarc(Gen5Profile.Scripts).Files;var fast=new NdsTweakOptions{SwitchChanges=BdspChange.QuickCenter};var done=game.Tweak(fast);var after=game.D5.CopyNarc(Gen5Profile.Scripts).Files;
                    int script=Enumerable.Range(0,original.Count).Single(i=>!original[i].SequenceEqual(after[i]));var moved=Enumerable.Range(0,original[script].Length).Where(i=>original[script][i]!=after[script][i]).ToArray();
                    foreach(int start in moved.Where(i=>!moved.Contains(i-1)))Console.WriteLine($"  script {script} 0x{start:X}: {Convert.ToHexString(original[script],start,20)} -> {Convert.ToHexString(after[script],start,20)}");
                    Check(done.Files.Count==1&&done.Arm9 is null&&done.Overlays.Count==0&&original[script].Length==after[script].Length&&moved.Length is >15 and <25&&Refuses(()=>game.Tweak(fast)),T("QuickCenter"));
                    // The nurse: a menu after «No» that can grow later, its lines at the end of her texts and one routine in the overlay of the scripts.
                    int talk=game.D5.Profile.Sequel?512:346,order=game.D5.Profile.Sequel?12:10;var said=game.D5.CopyNarc(Gen5Profile.TextStory).Files;byte[] orders=game.D5.ReadOverlay(order);
                    var name5=game.Tweak(new(){RenameInMenu=true});byte[] only=game.D5.CopyNarc(Gen5Profile.Scripts).Files[script];var rest=game.Tweak(new(){RememberMoves=true,ChangeNature=true});
                    var nurse=game.D5.CopyNarc(Gen5Profile.Scripts).Files;var says=game.D5.CopyNarc(Gen5Profile.TextStory).Files;var lines5=Gen5Text.Read(says[talk]);
                    Check(NdsTweaks.NurseProblem(game.D5) is null&&name5.Files.Count==2&&name5.Overlays.Count==0&&name5.Changes.Count==1&&rest.Files.Count==1&&rest.Overlays.Count==1&&rest.Changes.Count==2&&only.Length<nurse[script].Length
                        &&Enumerable.Range(0,nurse.Count).All(i=>i==script||nurse[i].SequenceEqual(original[i]))&&Enumerable.Range(0,after[script].Length).Count(i=>nurse[script][i]!=after[script][i]) is >0 and <5
                        &&Enumerable.Range(0,says.Count).All(i=>i==talk||says[i].SequenceEqual(said[i]))&&lines5.Take(lines5.Count-17).SequenceEqual(Gen5Text.Read(said[talk]))&&lines5[^1]=="No, thanks"&&lines5[^6]=="Attack"
                        &&game.D5.ReadOverlay(order).Where((b,i)=>b!=orders[i]).Count() is >20 and <57,T("Nurse")+$" {nurse[script].Length-after[script].Length}");
                    File.WriteAllBytes(Path.Combine(output,code+"-nurse.bin"),nurse[script]);File.WriteAllBytes(Path.Combine(output,code+"-orders.bin"),game.D5.ReadOverlay(order));File.WriteAllBytes(Path.Combine(output,code+"-says.bin"),says[talk]);
                    // The battles: only their overlay and the one of the team screen change, and each number can change later.
                    byte[] battle5=game.D5.ReadOverlay(game.D5.Profile.BattleOverlay),screen5=game.D5.ReadOverlay(game.D5.Profile.TeamScreenOverlay);const string caps5="12,18,24,30,34,40,46,52,60";
                    Check(NdsTweaks.BattleProblem(game.D5) is null&&Refuses(()=>game.Tweak(new(){PlayerLevelCaps="12,18"}))&&Refuses(()=>game.Tweak(new(){ExperiencePercent=5000}))&&Refuses(()=>game.Tweak(new(){SwitchChanges=BdspChange.FastBattles})),T("BattleRefuses"));
                    var held5=game.Tweak(new(){PersistentItems=true,SwitchChanges=BdspChange.NoTrainerBag});
                    Check(held5.Overlays.Count==1&&held5.Files.Count==0&&held5.Changes.Count==2&&Refuses(()=>game.Tweak(new(){PersistentItems=true}))&&Refuses(()=>game.Tweak(new(){SwitchChanges=BdspChange.NoTrainerBag}))
                        &&game.D5.ReadOverlay(game.D5.Profile.BattleOverlay).Where((b,i)=>b!=battle5[i]).Count() is >12 and <26,T("BattleItems"));
                    byte[] asks5=game.D5.ReadOverlay(game.D5.Profile.BattleOverlay);var obey5=game.Tweak(new(){SwitchChanges=BdspChange.TradesObey});
                    Check(obey5.Overlays.Count==1&&obey5.Files.Count==0&&obey5.Changes.Count==1&&OnlyTheBadges(asks5,game.D5.ReadOverlay(game.D5.Profile.BattleOverlay),0x2E)&&Refuses(()=>game.Tweak(new(){SwitchChanges=BdspChange.TradesObey})),T("TradesObey"));
                    Secret(NdsTexts.Files(game.D5,Gen5Profile.TextStory),()=>NdsTexts.Files(game.D5,Gen5Profile.TextStory),game.D5.Profile.Sequel?20:10);
                    var half5=game.Tweak(new(){ExperiencePercent=50});var levels5=game.Tweak(new(){PlayerLevelCaps=caps5});var more5=game.Tweak(new(){ExperiencePercent=250});var up5=game.Tweak(new(){PlayerLevelCaps="12,18,24,30,34,40,46,52,65"});game.Tweak(new(){PlayerLevelCaps=caps5});
                    Check(half5.Overlays.Count==1&&half5.Changes.Single() is{Before:100,After:50}&&levels5.Overlays.Count==2&&levels5.Changes.Count==9&&more5.Changes.Single() is{Before:50,After:250}&&up5.Changes.Single() is{Before:60,After:65}
                        &&!screen5.SequenceEqual(game.D5.ReadOverlay(game.D5.Profile.TeamScreenOverlay)),T("Experience"));
                    // Endless items: each can come later, and the level caps stay.
                    int bagAt=game.D5.Profile.BagOverlay;byte[] bag5=game.D5.ReadOverlay(bagAt);var sweet=game.Tweak(new(){EndlessCandy=true});var rest5=game.Tweak(new(){EndlessRepel=true,EndlessCure=true});
                    Check(NdsTweaks.EndlessProblem(game.D5) is null&&sweet.Overlays.Count==1&&sweet.Changes.Count==1&&rest5.Changes.Count==2&&rest5.Overlays.Count==(game.D5.Profile.Sequel?3:2)&&game.D5.ReadOverlay(bagAt).Where((b,i)=>b!=bag5[i]).Count() is 3 or 4
                        &&Refuses(()=>game.Tweak(new(){EndlessCandy=true}))&&Refuses(()=>game.Tweak(new(){EndlessRepel=true}))&&Refuses(()=>game.Tweak(new(){EndlessCure=true}))&&game.Tweak(new(){PlayerLevelCaps="12,18,24,30,34,40,46,52,66"}).Changes.Count==1,T("Endless"));game.Tweak(new(){PlayerLevelCaps=caps5});
                    File.WriteAllBytes(Path.Combine(output,code+"-battle.bin"),game.D5.ReadOverlay(game.D5.Profile.BattleOverlay));File.WriteAllBytes(Path.Combine(output,code+"-screen.bin"),game.D5.ReadOverlay(game.D5.Profile.TeamScreenOverlay));
                    var shops=game.D5.Shops();var first=game.Tweak(new(){BadgeShop="1,3,5"});var with=game.D5.Shops();int[] steps=game.D5.Profile.Sequel?[0,1,2,3,4,5]:[0,16,20,23,24,25];var groups=NdsTweaks.ShopGroupsOf(game.D5);
                    int[] opens=[1,2,3];
                    Check(NdsTweaks.SoldByBadges(game.D5)=="1,3,5"&&first.Changes.Count==3&&steps.Select((s,i)=>with[s].OrderBy(x=>x).SequenceEqual(shops[s].Concat(groups.Where((_,g)=>opens[g]<=i).SelectMany(g=>g.Items)).OrderBy(x=>x))).All(x=>x)
                        &&Enumerable.Range(0,shops.Count).Except(steps).All(s=>with[s].SequenceEqual(shops[s])),T("BadgeShop")+" "+with[steps[5]].Count);
                    Check(Refuses(()=>game.Tweak(new(){BadgeShop="1,3,5"}))&&Refuses(()=>game.Tweak(new(){BadgeShop="2,3,5"}))&&game.Tweak(new(){BadgeShop="-1,8,0"}).Changes.Count==3&&NdsTweaks.SoldByBadges(game.D5)=="-1,8,0"
                        &&game.Tweak(new(){BadgeShop="-1,-1,-1"}).Changes.Count==2&&NdsTweaks.SoldByBadges(game.D5) is null&&steps.All(s=>game.D5.Shops()[s].OrderBy(x=>x).SequenceEqual(shops[s].OrderBy(x=>x))),T("BadgeShopChanges"));game.Tweak(new(){BadgeShop="1,3,5"});var five=game.D5.Shops();
                    // Only the overlay of the field changes, and the list can change later.
                    int most=NdsTweaks.MostUnlimited(game.D5);var (sold5,free5)=NdsTweaks.SpecialShops(game.D5);string many=string.Join(',',sold5.Take(most+1));
                    Check(most is >=5 and <=20&&sold5.Count is >40&&free5.Count==0&&Refuses(()=>game.Tweak(new(){UnlimitedItems="4"}))&&Refuses(()=>game.Tweak(new(){SinglePurchase=true,UnlimitedItems=many})),T("SingleRefuses")+$" {sold5.Count} {most}");
                    var once=game.Tweak(new(){SinglePurchase=true,UnlimitedItems="4,17"});
                    Check(once.Files.Count==0&&once.Arm9 is null&&once.Overlays.Count==1&&once.Changes.Count==2&&NdsTweaks.SpecialShops(game.D5).Unlimited.SequenceEqual([4,17])&&Refuses(()=>game.Tweak(new(){SinglePurchase=true}))&&game.Tweak(new(){UnlimitedItems="0"}).Changes.Count==1&&NdsTweaks.SpecialShops(game.D5).Unlimited.Count==0
                        &&game.Tweak(new(){UnlimitedItems="4,17"}).Changes.Count==1,T("SinglePurchase"));
                    File.WriteAllBytes(Path.Combine(output,code+"-field.bin"),game.D5.ReadOverlay(game.D5.Profile.FieldOverlay));
                    using(var project=NdsProject.Open(source,false))
                    {
                        var levels5b=project.LeaderLevels();Check(project.SeveralTeams&&project.OwnBattles&&project.EndlessUse&&project.ShinyWild&&project.NurseServices&&project.OwnCodeProblem is not null&&project.CapNames.Count==9&&levels5b.Count==9&&levels5b[0] is >10 and <16&&levels5b[8] is >50 and <65,T("Offered")+" "+string.Join(",",levels5b));
                        string one=Path.Combine(output,code+"-a.nds"),two=Path.Combine(output,code+"-b.nds");var tweaks=new NdsTweakOptions{BadgeShop="1,3,5",SinglePurchase=true,UnlimitedItems="4,17",SwitchChanges=BdspChange.QuickCenter|BdspChange.NoTrainerBag|BdspChange.TradesObey|BdspChange.SecretTrades,PersistentItems=true,ExperiencePercent=250,PlayerLevelCaps=caps5,EndlessCandy=true,EndlessRepel=true,EndlessCure=true,ShinyRolls=64,RememberMoves=true,RenameInMenu=true,ChangeNature=true};
                        project.Apply(project.PreviewTweaks(tweaks));var recipe=project.CaptureGlobal();project.Export(one);
                        using(var copy=NdsProject.Open(source,false)){copy.ApplyGlobal(recipe,newSeeds:false);copy.Export(two);}
                        using(var ready=NdsRom.Open(one)){var data=Gen5Data.Open(ready,false).WithDraft(new Dictionary<string,byte[]>(),new Dictionary<int,byte[]>());
                            // The places are looked for in the original program, so a saved game is compared by its bytes.
                            Check(project.SoldByBadges=="1,3,5"&&project.AppliedTweaks.Single()==tweaks&&Hash(one)==Hash(two)&&(game.D5.Profile.Sequel?data.Shops().Zip(five).All(s=>s.First.SequenceEqual(s.Second)):ready.ReadOverlay(game.D5.Profile.ShopOverlay).AsSpan().SequenceEqual(game.D5.ShopOverlay()))
                                &&rom.Files.All(f=>game.Changed(f)||ready.ReadFile(f.Path).AsSpan().SequenceEqual(rom.ReadFile(f))),$"Nds_OwnCode_{code}_Project");}
                        File.Delete(one);File.Delete(two);
                    }
                    // Several teams: the table after the last trainer, the teams after it and the function of the overlay of the field.
                    var single5=game.Trainers();int had5=game.Table(Gen5Profile.TrainerData).Files.Count;var chosen5=new Gen5RandomizerOptions(5){Trainers=Gen5SpeciesMode.Random,TeamVariants=2};
                    Check(Refuses(()=>game.Species(chosen5 with{TeamVariants=5}))&&Refuses(()=>game.Species(chosen5 with{Trainers=Gen5SpeciesMode.Keep})),T("SeveralTeamsRefuses"));
                    game.Species(chosen5);var teams5=game.Trainers();var several5=teams5.GroupBy(t=>t.Owner).Where(g=>g.Count()>1).ToArray();
                    Check(several5.Length is >20 and <=250&&several5.All(g=>g.Count()==2&&g.Select(t=>t.TeamNumber).OrderBy(x=>x).SequenceEqual([1,2])&&g.All(t=>t.Name==g.First().Name&&t.TrainerClass==g.First().TrainerClass&&t.Team.Select(p=>p.Level).SequenceEqual(g.First().Team.Select(p=>p.Level))))
                        &&several5.Count(g=>g.Select(t=>string.Join(",",t.Team.Select(p=>p.Species))).Distinct().Count()==2)>several5.Length*9/10&&teams5.Count==single5.Count+several5.Length&&game.Table(Gen5Profile.TrainerData).Files.Count==had5+1+several5.Length&&game.Table(Gen5Profile.TrainerPokemon).Files.Count==had5+1+several5.Length,T("SeveralTeams")+$" {several5.Length} {had5}");
                    game.Trainers(new(6){DoubleChance=100,MinTeamSize=2,MaxIvs=true});var ruled5=game.Trainers();Check(ruled5.Count==teams5.Count&&ruled5.GroupBy(t=>t.Owner).All(g=>g.Select(t=>t.BattleType).Distinct().Count()==1&&g.All(t=>t.Team.Count==0||t.Team.All(p=>p.Difficulty==255))),T("SeveralTeamsWithRules"));
                    int field5=game.D5.Profile.Sequel?12:10;File.WriteAllBytes(Path.Combine(output,code+"-teams.bin"),game.D5.ReadOverlay(field5));File.WriteAllBytes(Path.Combine(output,code+"-table.bin"),game.Table(Gen5Profile.TrainerData).Files[had5]);
                    continue;}
                int size=game.D4.Arm9().Length;
                var bag=game.Tweak(new(){SwitchChanges=BdspChange.NoTrainerBag});Check(bag.Arm9 is null&&bag.Overlays.Count==1&&bag.Changes.Count==1,T("OnlyTheBattleOverlay"));
                Check(Refuses(()=>game.Tweak(new(){SwitchChanges=BdspChange.NoTrainerBag})),T("BagOnlyOnce"));
                byte[] asks=game.D4.ReadOverlay(game.D4.Profile.BattleOverlay);var obey=game.Tweak(new(){SwitchChanges=BdspChange.TradesObey});
                Check(obey.Arm9 is null&&obey.Overlays.Count==1&&obey.Files.Count==0&&obey.Changes.Count==1&&OnlyTheBadges(asks,game.D4.ReadOverlay(game.D4.Profile.BattleOverlay),0x28)&&Refuses(()=>game.Tweak(new(){SwitchChanges=BdspChange.TradesObey})),T("TradesObey"));
                Secret(NdsTexts.Files(game.D4,Gen4Profile.Text),()=>NdsTexts.Files(game.D4,Gen4Profile.Text),game.D4.Profile.Kind==Gen4Kind.HeartGoldSoulSilver?23:9);
                var made=game.Tweak(new(){ExperiencePercent=250});Check(made.Arm9!.Length>size&&made.Changes.Single().Before==100,T("Grows")+$" {made.Arm9.Length-size}");
                int grown=made.Arm9.Length;
                made=game.Tweak(all with{ExperiencePercent=300,SwitchChanges=0});
                Check(made.Arm9!.Length==grown&&made.Changes.Single(c=>c.Field.StartsWith("Experiencia",StringComparison.Ordinal)).Before==250,T("StacksOnTheSameBlock")+" "+string.Join("; ",made.Changes.Select(c=>$"{c.Field} {c.Before}→{c.After}")));
                Check(Refuses(()=>game.Tweak(new(){PersistentItems=true}))&&Refuses(()=>game.Tweak(new(){EndlessCandy=true}))&&Refuses(()=>game.Tweak(new(){PlayerLevelCaps="5"}))&&Refuses(()=>game.Tweak(new(){RenameInMenu=true}))&&Refuses(()=>game.Tweak(new(){DiggingBans="11"}))&&Refuses(()=>game.Tweak(new(){RememberMoves=true})),T("RefusesTwiceAndUnknown"));
                MenuScript(game,rom,(ok,name)=>Check(ok,T(name)));
                Check(NdsTweaks.SoldByBadges(game.D4)=="2,-1,5,6"&&Refuses(()=>game.Tweak(new(){BadgeShop="1,2,3"}))&&game.Tweak(new(){BadgeShop="1,4,-1,6"}).Changes.Count==3&&NdsTweaks.SoldByBadges(game.D4)=="1,4,-1,6"&&game.Tweak(new(){BadgeShop="-1,-1,-1,-1"}).Changes.Count==3&&game.Tweak(new(){BadgeShop="2,4,5,6"}).Changes.Count==4,T("BadgeShop"));
                var (sold,free)=NdsTweaks.SpecialShops(game.D4);Check(free.SequenceEqual([4,17])&&sold.Contains(4)&&sold.Contains(46)&&sold.All(i=>i is >0 and <537)&&Refuses(()=>game.Tweak(new(){SinglePurchase=true}))&&game.Tweak(new(){UnlimitedItems="4"}).Changes.Count==1&&NdsTweaks.SpecialShops(game.D4).Unlimited.SequenceEqual([4]),T("SinglePurchase")+" "+sold.Count);
                var center=new NdsTweakOptions{SwitchChanges=BdspChange.QuickCenter};var quick=game.Tweak(center);Check(quick.Files.Count==1&&quick.Arm9 is null&&quick.Overlays.Count==0&&quick.Changes.Count==1&&Refuses(()=>game.Tweak(center)),T("QuickCenter"));
                var single=game.Trainers();int had=game.Table(Gen4Profile.TrainerData).Files.Count;var chosen=new Gen5RandomizerOptions(5){Trainers=Gen5SpeciesMode.Random,TeamVariants=3};
                Check(Refuses(()=>game.Species(chosen with{TeamVariants=5}))&&Refuses(()=>game.Species(chosen with{Trainers=Gen5SpeciesMode.Keep}))&&Refuses(()=>game.Species(chosen with{TeamStyles=true,TeamVariants=0})),T("SeveralTeamsRefuses"));
                game.Species(chosen);var teams=game.Trainers();var several=teams.GroupBy(t=>t.Owner).Where(g=>g.Count()>1).ToArray();
                Check(several.Length is >20 and <=160&&several.All(g=>g.Count()==3&&g.Select(t=>t.TeamNumber).OrderBy(x=>x).SequenceEqual([1,2,3])&&g.All(t=>t.Name==g.First().Name&&t.TrainerClass==g.First().TrainerClass&&t.Team.Select(p=>p.Level).SequenceEqual(g.First().Team.Select(p=>p.Level))))
                    &&several.Count(g=>g.Select(t=>string.Join(",",t.Team.Select(p=>p.Species))).Distinct().Count()==3)>several.Length*9/10&&teams.Count==single.Count+several.Length*2&&game.Table(Gen4Profile.TrainerData).Files.Count==had+several.Length*2,T("SeveralTeams")+" "+several.Length);
                game.Trainers(new(6){DoubleChance=100,MinTeamSize=2,MaxIvs=true});var ruled=game.Trainers();Check(ruled.Count==teams.Count&&ruled.GroupBy(t=>t.Owner).All(g=>g.Select(t=>t.BattleType).Distinct().Count()==1&&g.All(t=>t.Team.Count==0||t.Team.All(p=>p.Difficulty==255))),T("SeveralTeamsWithRules"));
                game.Tweak(new(){FastestText=true,ReusableTms=true,LowerCaseNames=true});Check(true,T("OtherMechanicsOnTop"));
                string path=Path.Combine(output,code+".nds");game.Export(path);
                using var saved=NdsRom.Open(path);var again=NdsUprChecks.Game.Open(saved,false);var names=again.Source.ItemNames;
                Check(names[134]=="Endless Candy"&&names[133]=="Endless Repel"&&names[132]=="Endless Cure"&&names[131]=="Move Album"&&names[130]=="Name Tag"&&names[129]=="Nature Mint"&&names[50]=="Rare Candy",T("NamesInTheSavedRom"));
                // A compressed program keeps in its parameters where the compressed data ends.
                byte[] written=again.D4.Arm9(),wanted=game.D4.Arm9();int[] other=written.Length==wanted.Length?[..Enumerable.Range(0,written.Length).Where(i=>written[i]!=wanted[i])]:[0,written.Length];
                Check(other.Length==0||(code=="IPKE"&&other[^1]-other[0]<4&&other[0]<0x4000),T("SavedProgram"));
                Check(rom.Files.Count==saved.Files.Count&&rom.Files.All(f=>game.Changed(f)||saved.ReadFile(f.Path).AsSpan().SequenceEqual(rom.ReadFile(f))),T("OtherFilesIntact"));
            }
            using(var project=NdsProject.Open(source,false))
            {
                string T(string n)=>$"Nds_OwnCode_{code}_Project_{n}";string first=Path.Combine(output,code+"-a.nds"),second=Path.Combine(output,code+"-b.nds");
                var levels=project.LeaderLevels();Check(project.OwnCodeProblem is null&&project.CapNames.Count==9&&levels.Count==9&&levels[0] is >10 and <20,T("LeaderLevels")+" "+string.Join(",",levels));
                var options=all with{PlayerLevelCaps=string.Join(',',levels)};
                project.Apply(project.PreviewTweaks(options));Check(project.AppliedTweaks.Single()==options,T("History"));Check(project.SoldByBadges=="2,-1,5,6",T("BadgeShop"));
                int boss=project.Trainers().First(t=>NdsTrainerTools.Kind(t.ClassName,t.Name).StartsWith("Jefes")).Id;var manual=project.PreviewTrainerEdits(new Dictionary<string,int>{[boss+":Teams"]=2,[project.Trainers().Max(t=>t.Id)+1+":P0.Level"]=77});project.Apply(manual);
                var after=project.Trainers();Check(after.Count(t=>t.Owner==boss)==2&&after.Single(t=>t.Owner==boss&&t.TeamNumber==2).Team[0].Level==77&&after.Single(t=>t.Id==boss).Team[0].Level!=77,T("OneMoreTeamByHand"));
                project.Apply(project.PreviewTrainers("Entrenadores",new(8){Trainers=Gen5SpeciesMode.SimilarBst,TeamVariants=4},new(8){DoubleChance=50,MinTeamSize=3}));Check(project.Trainers().Count(t=>t.Owner==boss)==4,T("FourTeams"));
                var recipe=project.CaptureGlobal();project.Export(first);
                using(var other=NdsProject.Open(source,false)){other.ApplyGlobal(recipe,newSeeds:false);other.Export(second);}
                Check(Hash(first)==Hash(second),T("SameRomFromTheTemplate"));
                using(var hack=NdsProject.Open(first,true))Check(hack.OwnCodeProblem is not null&&hack.Trainers().Count==project.Trainers().Count,T("OpensAsAChangedRom"));
                File.Delete(first);File.Delete(second);
            }
            Check(Hash(source)==before,$"Nds_OwnCode_{code}_SourceUnchanged");
        }
        Console.WriteLine($"Completed {checks} DS own code checks on real dumps; {failed} failed.");if(failed>0)Environment.Exit(1);
    }

    /// <summary>The script of the two items, followed command by command in each case, and that the rest of the file is where it was.</summary>
    private static void MenuScript(NdsUprChecks.Game game,NdsRom rom,Action<bool,string> check)
    {
        bool johto=game.Kind is not (Gen4Kind.DiamondPearl or Gen4Kind.Platinum);int file=game.Kind==Gen4Kind.DiamondPearl?205:johto?3:211,bank=game.Kind==Gen4Kind.DiamondPearl?199:johto?40:213;
        var one=NdsUprChecks.Game.Open(rom,false);byte[] was=one.Table(Gen4Profile.Scripts).Files[file],now=game.Table(Gen4Profile.Scripts).Files[file];
        int count=Entries(was);static int Entries(byte[] s){int n=0;while(BitConverter.ToUInt16(s,n*4)!=0xFD13)n++;return n;}
        static int Start(byte[] s,int i)=>i*4+4+BitConverter.ToInt32(s,i*4);
        check(Entries(now)==count+1&&Enumerable.Range(0,count).All(i=>Start(now,i)==Start(was,i)+4)&&now.AsSpan(count*4+4,was.Length-count*4).SequenceEqual(was.AsSpan(count*4)),"MenuScriptFile");
        var lines=Gen4Text.Read(game.Table(Gen4Profile.Text).Files[bank]);
        // Commands: how many two-byte values each one has.
        var words=johto?new Dictionary<int,int>{[0x60]=0,[0x61]=0,[0xAE]=4,[0xAF]=0,[0x15D]=0,[0x15F]=1,[0x96]=0,[0x162]=2,[0x1D2]=2,[0x1D3]=1,[0x1D5]=1,[0x29]=2,[0xAD]=2,[0x32]=0,[0x35]=0,[0x45]=3,[0x46]=3,[0x47]=0,[0x1DB]=4,[0x7E]=3}
            :new Dictionary<int,int>{[0x60]=0,[0x61]=0,[0xBC]=4,[0xBD]=0,[0x191]=0,[0x193]=1,[0xA1]=0,[0x198]=2,[0x21F]=2,[0x221]=1,[0x223]=1,[0x28]=2,[0xBB]=2,[0x31]=0,[0x34]=0,[0x45]=3,[0x46]=3,[0x47]=0,[0x21E]=4,[0x7C]=3};
        int pick=johto?0x15F:0x193,species=johto?0x162:0x198,can=johto?0x1D2:0x21F,learn=johto?0x1D3:0x221,name=johto?0xAD:0xBB,say=johto?0x2D:0x2C,screen=johto?0xAE:0xBC,change=johto?0x1DB:0x21E,spend=johto?0x7E:0x7C;
        var options=new List<string>();string Follow(int item,int slot,int kind,int moves,int choice=0,int changed=1)
        {
            var vars=new Dictionary<int,int>{[0x8000]=item};var seen=new List<string>();bool equal=false;int at=Start(now,count),dark=0,list=0;options.Clear();ushort Next(){ushort v=BitConverter.ToUInt16(now,at);at+=2;return v;}
            for(int step=0;step<120;step++)
            {
                int c=Next();
                if(c==2)return string.Join(" ",seen)+(dark==0?"":" DARK");
                if(c==0x11){int v=vars[Next()];equal=v==Next();continue;}
                if(c==0x1C){int cond=now[at++],to=BitConverter.ToInt32(now,at);at+=4;if(cond==1?equal:cond==5?!equal:throw new InvalidDataException())at+=to;continue;}
                if(c==say){seen.Add(lines[now[at++]]);continue;}
                int[] a=[..Enumerable.Range(0,words[c]).Select(_=>(int)Next())];
                if(c==screen)dark=a[2]==0?1:0;else if(c==pick)vars[a[0]]=slot;else if(c==species)vars[a[1]]=vars[a[0]]==slot?kind:-1;else if(c==can)vars[a[0]]=vars[a[1]]==slot?moves:-1;
                else if(c==learn)seen.Add("learn"+vars[a[0]]+(dark==1?"":"!"));else if(c==name)seen.Add("name"+vars[a[0]]+(dark==1?"":"!"));else if(c==0x45)list=a[2];else if(c==0x46){if(a[2]!=options.Count||a[1]!=255)throw new InvalidDataException();options.Add(lines[a[0]]);}else if(c==0x47)vars[list]=choice;
                else if(c==change){if(a[0]!=0x4D4E)throw new InvalidDataException();seen.Add("change"+vars[a[1]]+"."+vars[a[2]]);vars[a[3]]=changed;}else if(c==spend)seen.Add("spend"+a[0]+"x"+a[1]);else if(c is 0x60 or 0x61)seen.Add(c==0x60?"lock":"free");
            }
            return "endless";
        }
        string[] told=[Follow(131,255,1,1),Follow(131,2,0,1),Follow(131,2,25,0),Follow(131,3,25,1),Follow(130,255,1,1),Follow(130,2,0,1),Follow(130,4,25,0),Follow(129,255,1,1),Follow(129,1,0,1),Follow(129,1,25,0,0xFFFE),Follow(129,1,25,0,3),Follow(129,1,25,0,3,0)];
        const string egg="lock An Egg can’t do that. free",none="lock That Pokémon has no moves\\nto remember. free";
        check(told.SequenceEqual(["lock free",egg,none,"lock learn3 free","lock free",egg,"lock name4 free","lock free",egg,"lock Which nature should it have? free","lock Which nature should it have? change1.3 spend129x1 The Pokémon’s nature changed! free","lock Which nature should it have? change1.3 It won’t have any effect. free"]),"MenuScript "+string.Join(" | ",told));
        check(options.Count==25&&options[0]=="Hardy"&&options[3]=="Adamant (+Attack, -Sp. Atk)"&&options[10]=="Timid (+Speed, -Attack)"&&options[24]=="Quirky","MintNatures");
        var first=one.Tweak(new(){RenameInMenu=true});byte[] script=one.Table(Gen4Profile.Scripts).Files[file];var second=one.Tweak(new(){RememberMoves=true});var third=one.Tweak(new(){BadgeShop="-1,-1,-1,0"});
        check(first.Changes.Count==1&&second.Changes.Count==1&&third.Changes.Count==2&&script.AsSpan().SequenceEqual(one.Table(Gen4Profile.Scripts).Files[file])&&script.AsSpan().SequenceEqual(now),"MenuItemsOneByOne");
    }
}
