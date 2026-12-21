using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using pk3DS.Core.Randomizers;
using pk3DS.Core.Structures;

namespace pk3DS.Core.NX;

/// <summary>Progressive Move Power (3DS P4) for Sword/Shield trainers: the shared <see cref="TrainerMovePowerFilter"/> on the moves of this game.</summary>
public sealed record SwordShieldMovePowerOptions(IReadOnlyList<TrainerMovePowerRange> Ranges,bool GuaranteeOffensive=false)
{
    public static SwordShieldMovePowerOptions Default {get;}=new(TrainerMovePowerTable.Default);
}

public static class SwordShieldMovePower
{
    /// <summary>Move data indexed by move ID, from bin/pml/waza (type, category, power and hits; the rest is not used by the filter).</summary>
    public static IReadOnlyList<Move> MoveData(IReadOnlyDictionary<string,byte[]> files)
    {
        var moves=new Dictionary<int,Move>();
        foreach(var p in files.Where(p=>p.Key.StartsWith("bin/pml/waza/",StringComparison.Ordinal)&&p.Key.EndsWith(".wazabin",StringComparison.Ordinal)))
        {
            var fb=new SwitchFlatBuffer(p.Value);int root=fb.Root;
            int Byte(int field){int at=fb.Field(root,field,1);return at<0?0:fb.Data[at];}
            int idAt=fb.Field(root,1);if(idAt<0)continue;int id=fb.I32(idAt);if(id<=0||id>=1000||Byte(2)==0)continue;
            var m=new Move7(new byte[0x28]){Type=Byte(3),Category=Byte(5),Power=Byte(6)};m.HitMax=Byte(10);m.HitMin=Byte(11);moves[id]=m;
        }
        int max=moves.Count==0?0:moves.Keys.Max();var list=new Move[max+1];foreach(var p in moves)list[p.Key]=p.Value;return list;
    }

    /// <summary>Level-up moves of a personal entry up to <paramref name="level"/>, in learning order.</summary>
    public static int[] LearnedUpTo(byte[] learnTable,int entry,int level)
    {
        var moves=new List<int>();
        for(int slot=0;slot<65;slot++)
        {
            int at=entry*0x104+slot*4;if(at+4>learnTable.Length)break;
            int move=BinaryPrimitives.ReadUInt16LittleEndian(learnTable.AsSpan(at)),learned=BinaryPrimitives.ReadUInt16LittleEndian(learnTable.AsSpan(at+2));
            if(move==0xFFFF)break;if(learned<=level&&move>0)moves.Add(move);
        }
        return moves.ToArray();
    }

    /// <summary>The moves the game gives a Pokémon without a moveset: the last four learned up to its level.</summary>
    public static int[] Natural(int[] learned)
    {
        var distinct=new List<int>();foreach(int m in learned){distinct.Remove(m);distinct.Add(m);}
        var last=distinct.Skip(Math.Max(0,distinct.Count-4)).ToArray();var result=new int[4];last.CopyTo(result,0);return result;
    }
}
