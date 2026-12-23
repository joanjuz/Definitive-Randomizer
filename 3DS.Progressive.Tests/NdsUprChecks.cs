using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using pk3DS.Core.NDS;

/// <summary>Options taken from Universal Pokémon Randomizer for DS games: synthetic data here, the owner's dumps in <see cref="Probe"/>.</summary>
internal static class NdsUprChecks
{
    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        Chart(check,reject);Prices(check);
    }

    // Two battle overlays with a small chart: Normal ½ on Rock and Steel and nothing on Ghost, Fighting double on Normal and nothing on Ghost, Water double on Fire.
    private static byte[] Overlay(int generation)
    {
        var bytes=Enumerable.Repeat((byte)0x33,400).ToArray();
        if(generation==4){new byte[]{0,5,5, 0,8,5, 1,0,20, 1,6,5, 11,10,20, 10,11,5, 0xFE,0xFE,0, 0,7,0, 1,7,0, 0xFF,0xFF,0}.CopyTo(bytes,40);return bytes;}
        for(int i=0;i<289;i++)bytes[40+i]=4;void Set(int a,int d,int v)=>bytes[40+a*17+d]=(byte)v;
        Set(0,5,2);Set(0,8,2);Set(0,7,0);Set(1,0,8);Set(1,6,2);Set(1,7,0);Set(10,9,8);Set(9,10,2);return bytes;
    }

    private static void Chart(Action<bool,string> check,Action<Action,string> reject)
    {
        foreach(int g in new[]{4,5})
        {
            string T(string n)=>"NdsChart_Gen"+g+"_"+n;byte[] original=Overlay(g);int fire=g==4?10:9,water=g==4?11:10;
            var chart=NdsTypeChart.Read(g,original,original);
            check(chart.Types.Count==17&&chart.Effect[0,5]==50&&chart.Effect[1,0]==200&&chart.Effect[1,7]==0&&chart.Effect[water,fire]==200&&chart.Effect[3,4]==100,T("ReadsTheList"));
            byte[] same=(byte[])original.Clone();chart.Write(g,same,original);var again=NdsTypeChart.Read(g,same,original);
            check(Same(chart,again)&&(g==4||same.AsSpan().SequenceEqual(original)),T("WritesWhatItRead"));
            var inverse=chart.With(NdsTypeChartMode.Inverse,1);
            check(inverse.Effect[0,5]==200&&inverse.Effect[1,0]==50&&inverse.Effect[1,7]==200&&inverse.Effect[3,4]==100,T("Inverse"));
            var immune=chart.With(NdsTypeChartMode.Inverse,1,true);check(Count(immune,0)==2&&Count(immune,50)==0&&Count(immune,200)==Count(inverse,200),T("InverseKeepsTheNumberOfImmunities"));
            foreach(var mode in new[]{NdsTypeChartMode.Random,NdsTypeChartMode.Balanced,NdsTypeChartMode.KeepIdentities})
            {
                var made=chart.With(mode,7);check(new[]{0,50,100,200}.All(v=>Count(made,v)==Count(chart,v))&&Same(made,chart.With(mode,7))&&!Same(made,chart),T(mode+"KeepsTheAmounts"));
                if(mode==NdsTypeChartMode.Balanced)check(new[]{0,50,200}.All(v=>chart.Types.Max(t=>made.Attacking(t,v))<=chart.Types.Max(t=>chart.Attacking(t,v))&&chart.Types.Max(t=>made.Defending(t,v))<=chart.Types.Max(t=>chart.Defending(t,v))),T("BalancedHasNoNewExtremes"));
                if(mode==NdsTypeChartMode.KeepIdentities)check(chart.Types.All(t=>new[]{0,50,200}.All(v=>made.Attacking(t,v)==chart.Attacking(t,v)&&made.Defending(t,v)==chart.Defending(t,v))),T("IdentitiesStay"));
                byte[] written=(byte[])original.Clone();made.Write(g,written,original);
                check(Same(NdsTypeChart.Read(g,written,original),made)&&written.AsSpan(0,40).SequenceEqual(original.AsSpan(0,40))&&written.AsSpan(40+(g==4?30:289)).SequenceEqual(original.AsSpan(40+(g==4?30:289))),T(mode+"WritesOnlyTheChart"));
            }
            check(chart.Changes(inverse,[]).Count()==8,T("ListsWhatChanges"));
            reject(()=>NdsTypeChart.Read(g,new byte[400],new byte[400]),T("RefusesAnUnknownOverlay"));
        }
    }
    private static int Count(NdsTypeChart c,int value)=>c.Types.Sum(t=>c.Attacking(t,value));
    private static bool Same(NdsTypeChart a,NdsTypeChart b)=>a.Types.All(x=>b.Types.All(y=>a.Effect[x,y]==b.Effect[x,y]));

    private static void Prices(Action<bool,string> check)
    {
        check(NdsItemPrices.Gen4[1]==3000&&NdsItemPrices.Gen5[50]==10000&&NdsItemPrices.Gen4[328]==3000&&NdsItemPrices.Gen5[328]==10000,"NdsPrices_ByGeneration");
        check(NdsItemPrices.Record(4,true,111)==111&&NdsItemPrices.Record(4,true,112)==-1&&NdsItemPrices.Record(4,true,135)==112&&NdsItemPrices.Record(4,false,112)==112&&NdsItemPrices.Record(4,false,135)==113&&NdsItemPrices.Record(5,false,135)==135,"NdsPrices_SkipTheUnusedIds");
    }

    /// <summary>Every option on the owner's dumps: applied, exported to <paramref name="output"/>, read back and deleted. The dumps are only read.</summary>
    internal static void Probe(string output,IEnumerable<string> roms)
    {
        int checks=0;var failed=new List<string>();void Check(bool ok,string name){checks++;Console.WriteLine((ok?"PASS ":"FAIL ")+name);if(!ok)failed.Add(name);}
        Directory.CreateDirectory(output);
        foreach(string source in roms.Select(Path.GetFullPath))
        {
            string before=Hash(source),code;string target=Path.Combine(output,Guid.NewGuid().ToString("N")[..8]+".nds");
            using(var rom=NdsRom.Open(source))
            {
                var game=Game.Open(rom);code=game.Code;string T(string n)=>$"Upr_Real_{code}_{n}";
                Tweaks(game,target,Check,T);
            }
            File.Delete(target);Check(Hash(source)==before,$"Upr_Real_{code}_SourceUnchanged");
        }
        Console.WriteLine($"Completed {checks} DS option checks on real dumps; {failed.Count} failed.");if(failed.Count>0)Environment.Exit(1);
    }

    /// <summary>One game of either generation with the changes stacked so far.</summary>
    internal sealed class Game
    {
        private Gen4Data? _g4;private Gen5Data? _g5;private readonly Dictionary<string,byte[]> _files=new();private readonly Dictionary<int,byte[]> _overlays=new();private byte[]? _arm9;private readonly HashSet<int> _packed=new();
        internal static Game Open(NdsRom rom,bool original=true)
        {
            var game=new Game();if(Gen4Profile.All.Any(p=>p.GameCode==NdsIdentity.Identify(rom).Profile.GameCode))game._g4=Gen4Data.Open(rom,original);else game._g5=Gen5Data.Open(rom,original);return game;
        }
        internal bool Gen4=>_g4 is not null;internal int Generation=>Gen4?4:5;internal string Code=>_g4?.Profile.GameCode??_g5!.Profile.GameCode;internal Gen4Kind? Kind=>_g4?.Profile.Kind;internal bool Sequel=>_g5?.Profile.Sequel==true;
        internal Gen4Data D4=>_g4!.WithDraft(_files,_overlays,_arm9);internal Gen5Data D5=>_g5!.WithDraft(_files,_overlays);
        internal NdsDataSource Source=>Gen4?NdsDataSource.Of(D4):NdsDataSource.Of(D5);
        internal IReadOnlyList<NdsCell> Read(NdsSection s)=>Gen4?NdsCells.Read(D4,s):NdsCells.Read(D5,s);
        internal Narc Table(string key)=>Gen4?D4.CopyNarc(key):D5.CopyNarc(key);
        internal NdsTypeChart Chart(Game? clean=null)=>Gen4?NdsTypeChart.Read(4,D4.ReadOverlay(D4.Profile.BattleOverlay),(clean??this)._g4!.ReadOverlay(D4.Profile.BattleOverlay)):NdsTypeChart.Read(5,D5.ReadOverlay(D5.Profile.BattleOverlay),(clean??this)._g5!.ReadOverlay(D5.Profile.BattleOverlay));
        internal Gen5RandomizerResult Tweak(NdsTweakOptions o)=>Stack(Gen4?NdsTweaks.Apply(D4,o):NdsTweaks.Apply(D5,o));
        internal Gen5RandomizerResult Data(NdsSection s,NdsDataOptions o)=>Stack(Gen4?NdsDataRandomizer.Generate(D4,s,o):NdsDataRandomizer.Generate(D5,s,o));
        internal Gen5RandomizerResult Species(Gen5RandomizerOptions o)=>Stack(Gen4?Gen4Randomizer.Generate(D4,o):Gen5Randomizer.Generate(D5,o));
        internal Gen5RandomizerResult Trainers(NdsTrainerOptions o)=>Stack(Gen4?NdsTrainerTools.Generate(D4,o):NdsTrainerTools.Generate(D5,o));
        private Gen5RandomizerResult Stack(Gen5RandomizerResult r)
        {
            foreach(var (p,b) in r.Files)_files[p]=b;foreach(var (i,b) in r.Overlays)_overlays[i]=b;_arm9=r.Arm9??_arm9;_packed.UnionWith(r.RecompressOverlays);return r;
        }
        internal void Export(string path){var all=new Gen5RandomizerResult(_files,[],_overlays){Arm9=_arm9,RecompressOverlays=_packed};if(Gen4)_g4!.Export(path,all);else _g5!.Export(path,all);}
    }

    private static void Tweaks(Game game,string target,Action<bool,string> check,Func<string,string> T)
    {
        var chart=game.Chart();int[] amounts=[0,50,100,200];
        check(chart.Attacking(0,0)==1&&Count(chart,0)==7&&Count(chart,200)==46&&chart.Effect[1,0]==200,T("KnowsTheTypeChart")+$" ({string.Join("/",amounts.Select(v=>Count(chart,v)))})");
        foreach(var mode in new[]{NdsTypeChartMode.KeepIdentities,NdsTypeChartMode.Balanced,NdsTypeChartMode.Random})
        {
            var r=game.Tweak(new(){TypeChart=mode,Seed=3});var now=game.Chart();
            check(amounts.All(v=>Count(now,v)==Count(chart,v))&&r.Changes.Count>40,T("Chart"+mode)+" "+r.Changes.Count);
        }
        var current=game.Chart();game.Tweak(new(){TypeChart=NdsTypeChartMode.Inverse,InverseImmunities=true,Seed=4});check(Count(game.Chart(),0)==7&&Same(game.Chart(),current.With(NdsTypeChartMode.Inverse,4,true)),T("ChartInverse"));
        bool g4=game.Gen4,rotom=game.Kind is not null and not Gen4Kind.DiamondPearl;
        var all=new NdsTweakOptions{ReusableTms=g4,ForgettableHms=g4,FasterBars=g4,LowerCaseNames=g4,RotomTypes=rotom,FastEggHatching=true,NoEvYields=true,BalancedPrices=true,CheapRareCandy=true,NoFreeLuckyEgg=!g4};
        var made=game.Tweak(all);foreach(var c in made.Changes.Where(c=>c.Location.StartsWith("Ajustes",StringComparison.Ordinal)))Console.WriteLine($"  {c.Location}: {c.Field} {c.Before} → {c.After}");
        var stats=game.Table("PokemonStats").Files;check(stats.Skip(1).Where(f=>f.Length>20).All(f=>f[g4?17:19]<=1&&(BinaryPrimitives.ReadUInt16LittleEndian(f.AsSpan(10))&0xFFF)==0),T("EggsAndEffort"));
        if(rotom)check(new[]{10,11,15,2,12}.Select((t,i)=>stats[503+i][7]==t&&stats[503+i][6]==13).All(x=>x),T("RotomForms")+" "+string.Join(" ",stats.Skip(494).Select(f=>f[6]+"/"+f[7])));
        if(g4)check(game.Source.SpeciesNames[25]=="Pikachu"&&game.Source.SpeciesNames[122] is "Mr. Mime"&&game.Source.SpeciesNames[83].EndsWith("d",StringComparison.Ordinal),T("Names")+" "+game.Source.SpeciesNames[83]);
        var shops=game.Read(NdsSection.Shops).GroupBy(c=>c.Entry).ToArray();check(shops.Count(s=>s.Any(c=>c.Value==50))>3,T("CandyInShops")+$" {shops.Count(s=>s.Any(c=>c.Value==50))} de {shops.Length}");
        int Price(int item)=>BinaryPrimitives.ReadUInt16LittleEndian(game.Table("ItemData").Files[NdsItemPrices.Record(game.Generation,game.Kind==Gen4Kind.DiamondPearl,item)])*(g4?1:10);
        check(Price(50)==10&&Price(4)==200&&Price(1)==3000&&Price(135)==10000&&Price(221)==5000,T("Prices"));
        bool twice=false;try{game.Tweak(g4?new(){ReusableTms=true}:new(){NoFreeLuckyEgg=true});}catch(InvalidDataException){twice=true;}check(twice,T("OnlyOnce"));
        game.Export(target);using var exported=NdsRom.Open(target);var again=Game.Open(exported,false);check(Same(again.Chart(game),game.Chart())&&again.Read(NdsSection.Shops).Select(c=>c.Value).SequenceEqual(game.Read(NdsSection.Shops).Select(c=>c.Value))&&again.Table("ItemData").Write().AsSpan().SequenceEqual(game.Table("ItemData").Write()),T("ExportReadsBack"));
    }
    private static string Hash(string path){using var f=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(f));}
}
