using System.IO;
using System.Security.Cryptography;
using pk3DS.Core;
using pk3DS.Core.CTR;
using pk3DS.Core.Structures;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services.ProgressiveLegacy;

/// <summary>
/// Synthetic trainer game for Progressive Move Power, built only with APIs that existed before the option (so the same
/// scenario run on the previous code gives the reference results of the option off). Moves with real ids and powers,
/// one learnset for every species and three trainers whose Pokémon end at levels 16/16, 8/50 and 30/85.
/// </summary>
internal static class TrainerMovePowerScenario
{
    internal const int Seed=7331;
    internal static readonly int[][] Levels=[[16,16],[8,50],[30,85]];

    /// <summary>(id, category, type, power, min hits, max hits) — ids and powers of the real moves.</summary>
    internal static readonly (int Id,int Category,int Type,int Power,int HitMin,int HitMax)[] Moves=
    [
        (1,1,0,40,0,0),(2,1,1,50,0,0),(10,1,0,40,0,0),(16,2,2,40,0,0),(64,1,2,35,0,0),(33,1,0,40,0,0),
        (45,0,0,0,0,0),(14,0,0,0,0,0),(52,2,9,40,0,0),(53,2,9,90,0,0),(682,1,9,180,0,0),(89,1,4,100,0,0),
        (331,1,11,25,2,5),(24,1,1,30,2,2),(44,1,16,60,0,0),(12,1,0,0,0,0),(69,1,1,0,0,0),(49,2,0,0,0,0),
        (67,1,1,0,0,0),(68,1,1,0,0,0),(500,2,13,20,0,0),(600,1,0,0,0,0),
    ];
    internal static readonly int[] LearnMoves=[33,45,2,16,52,24,44,53,89,331,682,12,69,67];
    internal static readonly int[] LearnLevels=[1,1,1,3,5,8,12,16,20,24,30,35,40,45];

    internal static Fixture Create(GameVersion version)
    {
        var f=new Fixture(version);ModuleChecks.CreateArchives(f);
        var records=f.MoveRecords;bool g7=f.Game.Generation==7;
        foreach(var (id,category,type,power,min,max) in Moves)
        {
            Move m=g7?new Move7(records[id]):new Move6(records[id]);
            m.Category=category;m.Type=type;m.Power=power;m.HitMin=min;m.HitMax=max;m.Accuracy=100;
            records[id]=m.Write();
        }
        WriteMoves(f,records);
        var learn=new Learnset6(new byte[4]){Moves=LearnMoves,Levels=LearnLevels};
        f.WriteGarc(ModuleChecks.PathFor(f,"levelup"),Enumerable.Range(0,840).Select(_=>learn.Write()).ToArray(),f.Game.GetGARCReference("levelup"));
        f.Game.InitializeLearnset();
        var teams=ModuleChecks.Read(f,"trpoke");
        for(int t=1;t<=3;t++)
            for(int p=0;p<2;p++)SetLevel(f,teams[t],p,Levels[t-1][p]);
        f.WriteGarc(ModuleChecks.PathFor(f,"trpoke"),teams,f.Game.GetGARCReference("trpoke"));
        return f;
    }
    internal static void WriteMoves(Fixture f,byte[][] records)
    {
        f.WriteGarc(f.MovePath,f.Game.XY?records:[Mini.PackMini(records,"WD")],f.Game.GetGARCReference("move"));
        f.Game.InitializeMoves();
    }
    private static int Size(Fixture f)=>f.Game.Generation==7?32:18;
    private static void SetLevel(Fixture f,byte[] team,int slot,int level)
    {
        int at=slot*Size(f);
        if(f.Game.Generation==7){var pk=new TrainerPoke7(team.Skip(at).Take(32).ToArray()){Level=level};pk.Write().CopyTo(team,at);}
        else BitConverter.GetBytes((ushort)level).CopyTo(team,at+2);
    }

    /// <summary>Level and moves of every Pokémon of trainers 1–3 in an output.</summary>
    internal static List<(int Trainer,int Slot,int Level,int[] Moves)> Team(Fixture f,byte[][] teams)
    {
        var result=new List<(int,int,int,int[])>();
        for(int t=1;t<=3;t++)
        {
            byte[] team=teams[t];int size=Size(f);
            for(int p=0;p*size<team.Length;p++)
            {
                int at=p*size;
                if(f.Game.Generation==7){var pk=new TrainerPoke7(team.Skip(at).Take(32).ToArray());result.Add((t,p,pk.Level,pk.Moves.ToArray()));}
                else result.Add((t,p,BitConverter.ToUInt16(team,at+2),Enumerable.Range(0,4).Select(i=>(int)BitConverter.ToUInt16(team,at+10+i*2)).ToArray()));
            }
        }
        return result;
    }

    /// <summary>Every option of the engine with all check boxes off except the given ones; moves from <paramref name="source"/>.</summary>
    internal static Dictionary<string,int> Options(TrainerLogicHost host,int source,params (string Key,int Value)[] values)=>Options(host.Options(),source,values);
    internal static Dictionary<string,int> Options(IEnumerable<EditorGroup> groups,int source,params (string Key,int Value)[] values)
    {
        var options=EditorValues.Flatten(groups).ToDictionary(p=>p.Key,p=>p.Value);
        foreach(string key in options.Keys.ToArray())
            if(key.StartsWith("CHK_",StringComparison.Ordinal)||key.StartsWith("Rule.",StringComparison.Ordinal)&&!key.EndsWith("LevelCap",StringComparison.Ordinal)&&!key.EndsWith(".EV",StringComparison.Ordinal))options[key]=0;
        options["CB_Moves"]=source;
        foreach(var (key,value) in values)options[key]=value;
        return options;
    }

    /// <summary>Better Movesets for every trainer category (Gen7 check boxes; Gen6 keeps its global categories on).</summary>
    internal static readonly (string,int)[] Better=[("CHK_BetterMovesets",1),("CHK_BetterMovesetsNormalTrainers",1),("CHK_BetterMovesetsImportantTrainers",1),("CHK_BetterMovesetsBosses",1)];
    /// <summary>Strong Stat for every trainer category (Gen7 check boxes; Gen6 global setting).</summary>
    internal static readonly (string,int)[] Strong=[("CHK_StrongStat",1),("CHK_StrongStatNormalTrainers",1),("CHK_StrongStatImportantTrainers",1),("CHK_StrongStatBosses",1),("GlobalMoves.StrongStat",1),("GlobalMoves.Tolerance",0),("NUD_StrongStatTolerance",0)];

    /// <summary>The scenarios whose results with the option off are pinned against the previous code.</summary>
    internal static IEnumerable<(string Name,int Source,(string,int)[] Values)> OffScenarios(int generation)=>
    [
        ("random",1,[("CHK_Damage",1),("CHK_STAB",1)]),
        ("levelup",2,[]),
        ("highpower",2,[("CHK_ForceHighPower",1),("NUD_ForceHighPower",1)]),
        ("better",2,[..Better]),
        ("strong",1,[..Strong,("CHK_Damage",1)]),
        ("metronome",3,[]),
        ("original",0,[]),
    ];

    /// <summary>SHA-256 of the output and of the next random number: equal results and equal random sequence.</summary>
    internal static string Fingerprint(byte[][] headers,byte[][] teams)
    {
        uint next=Util.Random32();
        var bytes=headers.Concat(teams).SelectMany(b=>BitConverter.GetBytes(b.Length).Concat(b)).Concat(BitConverter.GetBytes(next)).ToArray();
        return Convert.ToHexString(SHA256.HashData(bytes))[..16];
    }

    /// <summary>--trainer-move-power-reference: prints the fingerprints of <see cref="OffScenarios"/> (used to pin them).</summary>
    internal static void PrintReference()
    {
        foreach(var version in new[]{GameVersion.XY,GameVersion.ORAS,GameVersion.SM,GameVersion.USUM})
        {
            using var f=Create(version);
            foreach(var (name,source,values) in OffScenarios(f.Game.Generation))
            {
                var host=new TrainerLogicHost(f.Game,ModuleChecks.Read(f,"trdata"),ModuleChecks.Read(f,"trpoke"));
                var options=Options(host,source,values.Where(v=>options0(host).ContainsKey(v.Item1)).ToArray());
                var (h,t)=host.Run(options,Seed);
                Console.WriteLine($"[\"{version}.{name}\"]=\"{Fingerprint(h,t)}\",");
            }
        }
        static Dictionary<string,int> options0(TrainerLogicHost host)=>EditorValues.Flatten(host.Options()).ToDictionary(p=>p.Key,p=>p.Value);
    }
}
