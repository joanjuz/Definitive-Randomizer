using pk3DS.Core;
using pk3DS.Core.Structures;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services.ProgressiveLegacy;
using static TrainerMovePowerScenario;

/// <summary>
/// Gen7 trainers: a Pokémon whose Mega stone makes the engine pick another Mega keeps the stone that matches the new
/// species, also with random items and Smart Items on (the held-item pass used to overwrite it). Synthetic, in memory.
/// </summary>
internal static class TrainerMegaStoneChecks
{
    internal static void Run(Action<bool,string> check)
    {
        foreach(var version in new[]{GameVersion.SM,GameVersion.USUM})
        {
            using var f=Create(version);string v=version.ToString();
            var stones=GiftEditor6.GetMegaDictionary(f.Game);
            int stone=stones.Values.First()[0];
            var original=ModuleChecks.Read(f,"trpoke");
            // Trainers 1–3: the first Pokémon holds a Mega stone, the second one a plain item.
            for(int t=1;t<=3;t++)
            {
                var pk0=new TrainerPoke7(original[t].Take(32).ToArray()){Item=stone};pk0.Write().CopyTo(original[t],0);
                var pk1=new TrainerPoke7(original[t].Skip(32).Take(32).ToArray()){Item=0};pk1.Write().CopyTo(original[t],32);
            }
            int swapped=0,wrong=0;
            for(int seed=1;seed<=30;seed++)
            {
                var host=new TrainerLogicHost(f.Game,ModuleChecks.Read(f,"trdata"),original.Select(b=>b.ToArray()).ToArray());
                var options=Options(host,0,("CHK_RandomPKM",1),("CHK_RandomItems",1),("CHK_SmartHeldItems",1),("CHK_SmartItemsNormalTrainers",1),("CHK_SmartItemsImportantTrainers",1),("CHK_SmartItemsBosses",1));
                var (_,teams)=host.Run(options,seed);
                for(int t=1;t<=3;t++)
                {
                    var first=new TrainerPoke7(teams[t].Take(32).ToArray());
                    swapped++;
                    if(!stones.TryGetValue(first.Species,out var ok)||!ok.Contains(first.Item))wrong++;
                }
            }
            check(wrong==0,v+" a Pokémon that held a Mega stone ends with the stone of its new Mega species ("+wrong+" of "+swapped+" without it)");
        }
    }
}
