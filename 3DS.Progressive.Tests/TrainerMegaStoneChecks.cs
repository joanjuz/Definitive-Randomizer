using System.IO;
using pk3DS.Core;
using pk3DS.Core.Structures;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services.ProgressiveLegacy;
using static TrainerMovePowerScenario;

/// <summary>
/// Gen7 trainers: a Pokémon whose Mega stone makes the engine pick another Mega keeps the stone that matches the new
/// species, also with random items and Smart Items on, while the other Pokémon keep receiving their items. The guaranteed Mega
/// slot, the Z-Move slot and the early encounters need the story rosters of the real game and are audited on real tables
/// (see the P5 report). Synthetic, in memory.
/// </summary>
internal static class TrainerMegaStoneChecks
{
    private static TrainerPoke7 Pk(byte[] team,int slot)=>new(team.Skip(slot*32).Take(32).ToArray());
    private static void Put(byte[] team,int slot,TrainerPoke7 pk)=>pk.Write().CopyTo(team,slot*32);

    internal static void Run(Action<bool,string> check)
    {
        foreach(var version in new[]{GameVersion.SM,GameVersion.USUM})
        {
            using var f=Create(version);string v=version.ToString();
            var stones=GiftEditor6.GetMegaDictionary(f.Game);
            int stone=stones.Values.First()[0];
            var original=ModuleChecks.Read(f,"trpoke");
            // Trainers 1–3: the first Pokémon holds a Mega stone, the second one nothing.
            for(int t=1;t<=3;t++)
            {
                var a=Pk(original[t],0);a.Item=stone;Put(original[t],0,a);
                var b=Pk(original[t],1);b.Item=0;Put(original[t],1,b);
            }
            byte[][] Fresh()=>original.Select(b=>b.ToArray()).ToArray();
            (byte[][] Headers,byte[][] Teams) Run(string? template,int seed,params (string,int)[] values)
            {
                var host=new TrainerLogicHost(f.Game,ModuleChecks.Read(f,"trdata"),Fresh());
                if(template is not null)host.Restore(template);
                return host.Run(Options(host,0,values),seed);
            }

            // Random items and Smart Items: the replaced Mega holders keep their stone; the others still get items.
            foreach(var (label,values) in new[]{("random items",new[]{("CHK_RandomPKM",1),("CHK_RandomItems",1),("CHK_ReplaceMega",1)}),
                ("Smart Items",new[]{("CHK_RandomPKM",1),("CHK_RandomItems",1),("CHK_ReplaceMega",1),("CHK_SmartHeldItems",1),("CHK_SmartItemsNormalTrainers",1),("CHK_SmartItemsImportantTrainers",1),("CHK_SmartItemsBosses",1),("CB_SmartHeldItemModeNormal",2),("CB_SmartHeldItemModeImportant",2),("CB_SmartHeldItemModeBoss",2)})})
            {
                int total=0,wrong=0,others=0,withItem=0;
                for(int seed=1;seed<=30;seed++)
                {
                    var (_,teams)=Run(null,seed,values);
                    for(int t=1;t<=3;t++)
                    {
                        var first=Pk(teams[t],0);total++;
                        if(!stones.TryGetValue(first.Species,out var ok)||!ok.Contains(first.Item))wrong++;
                        others++;if(Pk(teams[t],1).Item>0)withItem++;
                    }
                }
                check(wrong==0,v+" ("+label+") a Pokémon that held a Mega stone ends with the stone of its new Mega species ("+wrong+" of "+total+" without it)");
                // The synthetic project has no item names, so the Smart pickers return no item: only the shared gate is checked there.
                if(label=="random items")check(withItem*2>others,v+" ("+label+") the other Pokémon still receive items ("+withItem+" of "+others+")");
            }

            // «Ensure Post-Game Mega Evolutions» off: the holder is one more Pokémon, and no stone stays with a species that cannot use it.
            int megas=0,strays=0;
            foreach(int items in new[]{0,1})for(int seed=1;seed<=30;seed++)
            {
                var (_,teams)=Run(null,seed,("CHK_RandomPKM",1),("CHK_RandomItems",items));
                for(int t=1;t<=3;t++)
                {
                    var first=Pk(teams[t],0);bool held=stones.Values.Any(s=>s.Contains(first.Item)),own=held&&stones.TryGetValue(first.Species,out var ok)&&ok.Contains(first.Item);
                    if(own)megas++;if(items==0&&held&&!own)strays++;
                }
            }
            check(megas<18&&strays==0,v+" without «Ensure Mega Evolutions» the holders are no longer Megas ("+megas+" of 180) nor keep a useless stone ("+strays+")");

            // Items off: the original stone stays untouched with the original species.
            var kept=Run(null,5,("CHK_RandomItems",0));
            check(Enumerable.Range(1,3).All(t=>Pk(kept.Teams[t],0).Item==stone),v+" without item randomization the stone is untouched");
        }
    }

    /// <summary>
    /// X/Y and ORAS: random held items are drawn from the legal pool when the installed table has no rules (it used to keep the items it
    /// found), and a table with rules still decides. Gen7 has no table.
    /// </summary>
    internal static void RunGen6(Action<bool,string> check)
    {
        using var state=new TestState();
        foreach(var version in new[]{GameVersion.XY,GameVersion.ORAS})
        {
            using var f=new Fixture(version);ModuleChecks.CreateArchives(f);
            bool oras=version==GameVersion.ORAS;
            int[] Items(byte[][] headers,byte[][] teams)=>Enumerable.Range(1,3).SelectMany(t=>new TrainerData6(headers[t],teams[t],oras).Team.Select(p=>(int)p.Item)).ToArray();
            (int[] Items,byte[][] Teams) Run(int seed,params (string,int)[] values)
            {
                var host=new TrainerLogicHost(f.Game,ModuleChecks.Read(f,"trdata"),ModuleChecks.Read(f,"trpoke"));
                var output=host.Run(Options(host,0,values),seed);return (Items(output.Headers,output.Teams),output.Teams);
            }
            var before=Items(ModuleChecks.Read(f,"trdata"),ModuleChecks.Read(f,"trpoke"));
            var on=Enumerable.Range(1,10).Select(seed=>Run(seed,("CHK_RandomItems",1))).ToArray();var drawn=on.SelectMany(r=>r.Items).ToArray();
            check(drawn.All(i=>i>0)&&drawn.Distinct().Count()>=20,version+" random held items are drawn ("+drawn.Distinct().Count()+" different of "+drawn.Length+")");
            check(Run(1,("CHK_RandomItems",1)).Teams.Zip(on[0].Teams).All(p=>p.First.SequenceEqual(p.Second)),version+" the same seed gives the same items");
            check(Run(1,("CHK_RandomItems",0)).Items.SequenceEqual(before),version+" without the option the items are kept");
            var clause=Enumerable.Range(1,10).Select(seed=>Run(seed,("CHK_RandomItems",1),("CHK_ItemClause",1)).Items).ToArray();
            check(clause.All(r=>r.Chunk(2).All(team=>team[0]!=team[1])),version+" Item Clause: no repeated item in a team");
            int[] Prizes(int seed,params (string,int)[] values)
            {
                var host=new TrainerLogicHost(f.Game,ModuleChecks.Read(f,"trdata"),ModuleChecks.Read(f,"trpoke"));var output=host.Run(Options(host,0,values),seed);
                return Enumerable.Range(1,3).Select(t=>(int)new TrainerData6(output.Headers[t],output.Teams[t],oras).Prize).ToArray();
            }
            var prizes=Enumerable.Range(1,3).Select(t=>(int)new TrainerData6(ModuleChecks.Read(f,"trdata")[t],ModuleChecks.Read(f,"trpoke")[t],oras).Prize).ToArray();
            check(Enumerable.Range(1,5).All(seed=>Prizes(seed,("CHK_RandomGift",0),("NUD_GiftPercent",100)).SequenceEqual(prizes)),version+" random prizes off: the chance does not turn them on");
            check(Prizes(1,("CHK_RandomGift",1),("NUD_GiftPercent",100)).All(p=>p>0)&&Prizes(1,("NUD_GiftPercent",100),("CHK_RandomGift",1)).All(p=>p>0),version+" random prizes on: every trainer at 100 %");
            check(Enumerable.Range(1,12).SelectMany(seed=>Prizes(seed,("CHK_RandomGift",1),("NUD_GiftPercent",50))).Count(p=>p>0) is >6 and <30,version+" random prizes follow the chance");
            int[] Levels(int scale,params (string,int)[] values)
            {
                byte[][] headers=ModuleChecks.Read(f,"trdata"),teams=ModuleChecks.Read(f,"trpoke");
                // Trainer 1 starts below level 5, the floor X/Y applies when it does scale.
                teams[1][2]=3;var host=new TrainerLogicHost(f.Game,headers,teams);var output=host.Run(Options(host,0,[..values,("NUD_Level",scale)]),1);
                return Enumerable.Range(1,3).SelectMany(t=>new TrainerData6(output.Headers[t],output.Teams[t],oras).Team.Select(p=>(int)p.Level)).ToArray();
            }
            check(new[]{100,200}.All(scale=>Levels(scale,("CHK_Level",0)).SequenceEqual([3,11,10,11,10,11])),version+" level change off: the percentage does not turn it on");
            check(Levels(200,("CHK_Level",1)).SequenceEqual([6,22,20,22,20,22]),version+" level change on: every level doubles");
            string previous=TrainerLogicHost.InstalledTablesFolder,folder=Path.Combine(Path.GetTempPath(),"held-items-"+Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(folder);foreach(string file in Directory.EnumerateFiles(previous))File.Copy(file,Path.Combine(folder,Path.GetFileName(file)));
                TrainerLogicHost.InstalledTablesFolder=folder;string table=Path.Combine(folder,TrainerLogicHost.HeldItemsTable);
                File.WriteAllText(table,"Any | 1 | 100 | 100 | Clear | POOL\n");check(Run(1,("CHK_RandomItems",1)).Items.All(i=>i==0),version+" a table with rules decides");
                File.WriteAllText(table,"Any | 99 | 100 | 100 | Clear | POOL\n");check(Run(1,("CHK_RandomItems",1)).Items.SequenceEqual(before),version+" a table whose rules do not match keeps the item");
            }
            finally{TrainerLogicHost.InstalledTablesFolder=previous;Directory.Delete(folder,true);}
        }
    }
}
