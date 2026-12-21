using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace pk3DS.Core.NX;

/// <summary>IPS32 patches for the exefs/main of Sword/Shield 1.3.2, by Build ID. Every patch checks its original bytes first.</summary>
public static class SwordShieldExeFs
{
    private const int NsoHeader=0x100;
    private static readonly Dictionary<string,string> Builds=new(StringComparer.Ordinal)
    {
        ["0100ABF008968000"]="A3B75BCD3311385AEED67FBEEB79CBB7BF02F471",
        ["01008DB008C2C000"]="A16802625E7826BF83B6F9708E475B912A9AB7DF",
    };
    public static bool Supports(string titleId)=>Builds.ContainsKey(titleId);
    public static string FileName(string titleId)=>(Builds.TryGetValue(titleId,out var build)?build:throw new NotSupportedException("Juego no compatible."))+".ips";

    /// <summary>Checks that <paramref name="main"/> is the supported 1.3.2 executable with <paramref name="original"/> at <paramref name="textOffset"/>, and returns the IPS32 patch.</summary>
    public static byte[] Build(string titleId,ReadOnlySpan<byte> main,int textOffset,byte[] original,byte[] patch,string feature,string mismatch)
    {
        if(!Builds.TryGetValue(titleId,out var build))throw new NotSupportedException(feature+" solo está disponible en Espada y Escudo.");
        if(main.Length<0x60||!main[..4].SequenceEqual("NSO0"u8))throw new InvalidDataException("exefs/main no es un NSO.");
        if(Convert.ToHexString(main.Slice(0x40,build.Length/2))!=build)throw new NotSupportedException(feature+" requiere la versión 1.3.2 del juego (Build ID distinto).");
        if(BinaryPrimitives.ReadUInt32LittleEndian(main[0x14..])!=0)throw new InvalidDataException("Segmento de código inesperado.");
        var text=SwordSurpriseMod.ReadSegment(main,0);
        if(text.Length<textOffset+patch.Length||!text.AsSpan(textOffset,original.Length).SequenceEqual(original))throw new InvalidDataException(mismatch);
        return Ips(textOffset,patch);
    }
    public static byte[] Ips(int textOffset,byte[] patch)
    {
        var ips=new List<byte>(Encoding.ASCII.GetBytes("IPS32"));
        Span<byte> head=stackalloc byte[6];BinaryPrimitives.WriteUInt32BigEndian(head,(uint)(NsoHeader+textOffset));BinaryPrimitives.WriteUInt16BigEndian(head[4..],(ushort)patch.Length);
        ips.AddRange(head.ToArray());ips.AddRange(patch);ips.AddRange(Encoding.ASCII.GetBytes("EEOF"));
        return ips.ToArray();
    }
    /// <summary>One IPS32 file with the records of several (Ryujinx reads a single &lt;BuildId&gt;.ips per mod).</summary>
    public static byte[] Combine(IEnumerable<byte[]> patches)
    {
        var all=new List<byte>(Encoding.ASCII.GetBytes("IPS32"));
        foreach(var p in patches){if(p.Length<9||!p.AsSpan(0,5).SequenceEqual("IPS32"u8)||!p.AsSpan(p.Length-4).SequenceEqual("EEOF"u8))throw new InvalidDataException("Parche IPS32 inválido.");all.AddRange(p.Skip(5).Take(p.Length-9));}
        all.AddRange(Encoding.ASCII.GetBytes("EEOF"));return all.ToArray();
    }
}
