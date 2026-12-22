using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace pk3DS.Core.Modding.Research;

/// <summary>
/// What the shops and tutors of an Ultra Sun or Ultra Moon Shop.cro sell, read only. It also reads a module whose shops were shortened in place
/// (smaller counts, same pointers), as other tools leave it: the editors, which rebuild the tables, only take the layout of the game.
/// </summary>
public sealed record Gen7ShopValues(ushort[][] Regular,(ushort Item,ushort Price)[][] BattlePoints,(ushort Move,ushort Price)[][] Tutors)
{
    private const int BpShops=7,TutorShops=4;

    public static bool TryRead(byte[] shopCro,out Gen7ShopValues values,out string error)
    {
        values=null;
        if(Gen7ShopCroLayout.TryRead(shopCro,out var layout,out error))
        {
            values=new(layout.RegularMarts.Inventories.Select(i=>(ushort[])i.Clone()).ToArray(),
                Contiguous(shopCro,layout.BPItems.DataStart,layout.BPItems.Counts),Contiguous(shopCro,layout.BPTutors.DataStart,layout.BPTutors.Counts));
            return true;
        }
        if(!CroRelocationMap.TryCreate(shopCro,out var map,out string problem)){error=problem;return false;}
        uint[] targets=map.References.Where(r=>r.TargetFileBacked).Select(r=>r.TargetAddress).Distinct().Order().ToArray();
        var found=targets.SelectMany((_,i)=>new[]{Shortened(shopCro,targets,i,i-Gen7ExpandedMartTable.RegularMartCount),Shortened(shopCro,targets,i,i+3)}).Where(v=>v is not null).ToArray();
        if(found.Length!=1)return false;
        values=found[0];error=string.Empty;return true;
    }

    /// <summary>
    /// The tables of the game around the counts at <paramref name="at"/> (tutors, Battle Points, shops): the 28 shops right before or after
    /// them, then the 7 Battle Points shops and the 4 tutors, each with its own pointer and none longer than the place it has.
    /// </summary>
    private static Gen7ShopValues Shortened(byte[] data,uint[] targets,int at,int shopsAt)
    {
        const int regular=Gen7ExpandedMartTable.RegularMartCount;
        int pointsAt=Math.Max(at+3,shopsAt+regular);long counts=targets[at];if(shopsAt<0||pointsAt+BpShops+TutorShops>targets.Length||targets[at+1]!=counts+TutorShops||targets[at+2]!=counts+TutorShops+BpShops)return null;
        long lengths=counts+TutorShops+BpShops;if(lengths+regular+1>data.Length||data[lengths+regular]!=0xFF)return null;
        ushort U(long offset)=>BitConverter.ToUInt16(data,checked((int)offset));
        // The end of a table is where the next one starts; the last tutors have the rest of the module.
        bool Fits(int index,int bytes)=>targets[index]%2==0&&targets[index]+(long)bytes<=(index+1<targets.Length?targets[index+1]:data.Length);
        var shops=new ushort[regular][];
        for(int i=0;i<regular;i++)
        {
            int count=data[lengths+i],index=shopsAt+i;if(count is 0 or >Gen7ExpandedMartTable.MaximumSlotsPerMart||!Fits(index,count*2))return null;
            shops[i]=Enumerable.Range(0,count).Select(n=>U(targets[index]+n*2L)).ToArray();
        }
        (ushort,ushort)[][] Pairs(int first,long table,int groups)
        {
            var result=new (ushort,ushort)[groups][];
            for(int i=0;i<groups;i++)
            {
                int count=data[table+i],index=first+i;if(count==0||!Fits(index,count*4))return null;
                result[i]=Enumerable.Range(0,count).Select(n=>(U(targets[index]+n*4L),U(targets[index]+n*4L+2))).ToArray();
            }
            return result;
        }
        var points=Pairs(pointsAt,counts+TutorShops,BpShops);var tutors=points is null?null:Pairs(pointsAt+BpShops,counts,TutorShops);
        return tutors is null?null:new(shops,points,tutors);
    }
    private static (ushort,ushort)[][] Contiguous(byte[] data,uint start,IReadOnlyList<byte> counts)
    {
        int cursor=checked((int)start);
        return counts.Select(count=>Enumerable.Range(0,count).Select(_=>{var pair=(BitConverter.ToUInt16(data,cursor),BitConverter.ToUInt16(data,cursor+2));cursor+=4;return pair;}).ToArray()).ToArray();
    }
}
