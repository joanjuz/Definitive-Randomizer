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
            foreach(var (label,values) in new[]{("random items",new[]{("CHK_RandomPKM",1),("CHK_RandomItems",1)}),
                ("Smart Items",new[]{("CHK_RandomPKM",1),("CHK_RandomItems",1),("CHK_SmartHeldItems",1),("CHK_SmartItemsNormalTrainers",1),("CHK_SmartItemsImportantTrainers",1),("CHK_SmartItemsBosses",1),("CB_SmartHeldItemModeNormal",2),("CB_SmartHeldItemModeImportant",2),("CB_SmartHeldItemModeBoss",2)})})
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

            // Items off: the original stone stays untouched with the original species.
            var kept=Run(null,5,("CHK_RandomItems",0));
            check(Enumerable.Range(1,3).All(t=>Pk(kept.Teams[t],0).Item==stone),v+" without item randomization the stone is untouched");
        }
    }
}
