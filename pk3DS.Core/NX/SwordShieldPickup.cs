#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using pk3DS.Core.NDS;
namespace pk3DS.Core.NX;

/// <summary>What the ability Pickup finds: 1 deals the same items again, 2 draws them and 3 draws them without repeating.</summary>
public sealed record SwordShieldPickupOptions(int Mode=2,bool NoBad=false,bool NoLuckyEgg=false);

/// <summary>
/// The table of Pickup: 30 items with their percentages for each ten levels, in monohiroi_table.bin inside the archive of the wild
/// tables. Only the values that change are written: the items and percentages have their place in the file, also when they are zero.
/// </summary>
public static class SwordShieldPickup
{
    internal const string Item="Objeto",Rate="Probabilidad (%)";
    private const string File="bin/field/param/monohiroi/monohiroi_table.bin";
    private const int Brackets=10;
    public static string BracketName(int entry)=>entry==0?"Objetos que puede encontrar":$"Nivel {entry*10-9} a {entry*10} · probabilidades";
    private static int Member(SwitchGfPack pack)=>pack.Find(File) is >=0 and var i?i:throw new InvalidDataException("Falta la tabla de Recogida.");
    internal static byte[] Unpack(byte[] archive){var pack=new SwitchGfPack(archive);return pack.Read(Member(pack));}
    internal static byte[] Pack(byte[] archive,byte[] table){var pack=new SwitchGfPack(archive);return pack.Rewrite(new Dictionary<int,byte[]>{[Member(pack)]=table});}
    /// <summary>Entry 0 has the items; entries 1 to 10, how often each one appears at ten levels.</summary>
    internal static IEnumerable<(int Entry,int Slot,string Field,int Value,int Max,int Offset,int Width)> Cells(byte[] table)
    {
        var fb=new SwitchFlatBuffer(table);var rows=fb.Tables(fb.Root,0,true);if(rows.Length is 0 or >200)throw new InvalidDataException("Tabla de Recogida incompatible.");
        for(int i=0;i<rows.Length;i++)
        {
            int id=fb.Field(rows[i],0);int[] rates=fb.Vector(rows[i],1,4,true);if(id<0||rates.Length!=Brackets)throw new InvalidDataException("Fila de Recogida incompatible.");
            yield return (0,i,Item,fb.I32(id),1607,id,4);for(int level=0;level<Brackets;level++)yield return (level+1,i,Rate,fb.I32(rates[level]),100,rates[level],4);
        }
    }
    internal static void Check(byte[] table)
    {
        foreach(var level in Cells(table).Where(c=>c.Entry>0).GroupBy(c=>c.Entry))
            if(level.Sum(c=>c.Value) is not 100 and var sum)throw new InvalidDataException($"Recogida, nivel {level.Key*10-9} a {level.Key*10}: las probabilidades deben sumar 100 y ahora suman {sum}.");
    }
    internal static Dictionary<string,int> Randomize(IEnumerable<SwordShieldDataCell> cells,SwordShieldPickupOptions options,Func<string,int,int> pick)
    {
        if(options.Mode is <1 or >3)throw new ArgumentOutOfRangeException(nameof(options));
        var slots=cells.Where(c=>c.Field==Item&&SwordShieldGameplay.IsAllowedItem(c.Value)).OrderBy(c=>c.Slot).ToArray();
        var pool=options.Mode==1?slots.Select(c=>c.Value).ToList():Enumerable.Range(1,1607).Where(i=>SwordShieldGameplay.IsAllowedItem(i)&&!(options.NoBad&&NdsItemPools.Bad(i,5,true))&&!(options.NoLuckyEgg&&i==231)).ToList();
        if(pool.Count<slots.Length)throw new InvalidDataException("No quedan objetos suficientes con esas exclusiones.");
        var result=new Dictionary<string,int>();
        foreach(var slot in slots){int at=pick("pickup/"+slot.Slot,pool.Count);result[slot.Key]=pool[at];if(options.Mode!=2)pool.RemoveAt(at);}
        return result;
    }
}
