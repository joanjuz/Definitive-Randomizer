#nullable enable
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace pk3DS.Core.NX;

/// <summary>Egg Moves with the 3DS «Opciones originales» (pk3DS EggMoveRandomizer): expand to a count, share of STAB moves.</summary>
public sealed record SwordShieldEggMoveOptions(bool Expand=true,int Count=18,bool Stab=true,int StabPercent=33)
{
    // Files limited by the editor scope; null randomizes every present Pokémon.
    public IReadOnlyList<int>? Entries {get;init;}
}

/// <summary>
/// bin/pml/tamagowaza/tamagowaza_NNNN.bin: u16 form table index, u16 count, count × u16 moves (pkNX EggMoves8).
/// File N is species N; the other forms of a species are at its form table index + form − 1.
/// </summary>
public static class SwordShieldEggMoves
{
    public const string Folder="bin/pml/tamagowaza/";
    public const int MaxMoves=40;
    // Struggle, Hyperspace Fury, Dark Void (as the 3DS Gen7 editor) and the Max/G-Max moves.
    private static readonly HashSet<int> Banned=[165,621,464,..Enumerable.Range(743,32)];

    public static string PathOf(int file)=>$"{Folder}tamagowaza_{file:0000}.bin";
    public static bool TryFile(string path,out int file){file=-1;return path.StartsWith(Folder,StringComparison.Ordinal)&&path.EndsWith(".bin",StringComparison.Ordinal)&&int.TryParse(Path.GetFileNameWithoutExtension(path).Replace("tamagowaza_",""),out file)&&file>=0;}

    public static (int FormTable,int[] Moves) Parse(byte[] data)
    {
        if(data.Length<4)throw new InvalidDataException("Movimientos huevo incompatibles.");
        int count=BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(2));if(count>MaxMoves||data.Length!=4+count*2&&data.Length!=(4+count*2+3&~3))throw new InvalidDataException("Movimientos huevo incompatibles.");
        return (BinaryPrimitives.ReadUInt16LittleEndian(data),Enumerable.Range(0,count).Select(i=>(int)BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4+i*2))).ToArray());
    }
    public static byte[] Write(int formTable,IReadOnlyList<int> moves)
    {
        var data=new byte[4+moves.Count*2];BinaryPrimitives.WriteUInt16LittleEndian(data,(ushort)formTable);BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(2),(ushort)moves.Count);
        for(int i=0;i<moves.Count;i++)BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4+i*2),(ushort)moves[i]);return data;
    }

    /// <summary>Personal entry of every egg-move file that belongs to a present Pokémon.</summary>
    public static Dictionary<int,SwordShieldPersonalEntry> Owners(IReadOnlyDictionary<string,byte[]> files,byte[] personal)
    {
        var table=new SwordShieldPersonalTable(personal);var entries=table.Entries().Where(e=>e.Species>0).ToArray();var owners=new Dictionary<int,SwordShieldPersonalEntry>();
        foreach(var e in entries.Where(e=>e.Form==0))
        {
            if(!files.TryGetValue(PathOf(e.Species),out var data))continue;owners[e.Species]=e;int forms=Parse(data).FormTable;
            if(forms>0&&forms!=e.Species)foreach(var form in entries.Where(x=>x.Species==e.Species&&x.Form>0))if(files.ContainsKey(PathOf(forms+form.Form-1)))owners.TryAdd(forms+form.Form-1,form);
        }
        return owners;
    }

    public static SwordShieldDataResult Randomize(IReadOnlyDictionary<string,byte[]> files,byte[] personal,uint seed,SwordShieldEggMoveOptions options)
    {
        if(options.Count is <1 or >MaxMoves||options.StabPercent is <0 or >100)throw new ArgumentOutOfRangeException(nameof(options));
        var moves=SwordShieldDataEditor.Read(SwordShieldDataSection.Moves,files,personal).GroupBy(c=>c.Entry).ToDictionary(g=>g.Key,g=>g.First(c=>c.Field=="Tipo").Value);
        int[] pool=SwordShieldDataEditor.UsableMoves(files).Where(m=>m>0&&!Banned.Contains(m)&&moves.ContainsKey(m)).OrderBy(m=>m).ToArray();
        if(pool.Length<options.Count)throw new InvalidDataException("No hay movimientos suficientes para los movimientos huevo.");
        var result=new Dictionary<string,byte[]>(StringComparer.Ordinal);var changes=new List<SwordShieldDataChange>();
        foreach(var (file,owner) in Owners(files,personal).Where(p=>p.Value.Present&&(options.Entries is null||options.Entries.Contains(p.Key))).OrderBy(p=>p.Key))
        {
            string path=PathOf(file);var (forms,before)=Parse(files[path]);int count=options.Expand?options.Count:before.Length;if(count==0)continue;
            int[] types=[owner.Values[(int)SwordShieldField.Type1],owner.Values[(int)SwordShieldField.Type2]];
            var stab=pool.Where(m=>types.Contains(moves[m])).ToArray();int stabCount=options.Stab?Math.Min(stab.Length,options.StabPercent*count/100):0;
            var chosen=new List<int>();int draw=0;
            int Pick(int n){var hash=SHA256.HashData(Encoding.UTF8.GetBytes($"swsh-egg-v1|{seed}|{file}|{draw++}"));return (int)(BinaryPrimitives.ReadUInt32LittleEndian(hash)%(uint)n);}
            while(chosen.Count<stabCount){int m=stab[Pick(stab.Length)];if(!chosen.Contains(m))chosen.Add(m);}
            while(chosen.Count<count){int m=pool[Pick(pool.Length)];if(!chosen.Contains(m))chosen.Add(m);}
            var after=Write(forms,chosen);if(after.AsSpan().SequenceEqual(files[path]))continue;result[path]=after;
            for(int i=0;i<Math.Max(before.Length,count);i++){int b=i<before.Length?before[i]:0,a=i<count?chosen[i]:0;if(a!=b)changes.Add(new(path,$"{file} / {i}","Movimiento "+(i+1),b,a));}
        }
        return new(result,changes);
    }
}
