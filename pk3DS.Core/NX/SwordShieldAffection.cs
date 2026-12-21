using System;
using System.Collections.Generic;
using System.IO;
using System.Buffers.Binary;
using System.Text;

namespace pk3DS.Core.NX;

/// <summary>
/// Removes the battle affection of Sword/Shield 1.3.2. The battle friendship getter (.text 0x7FA2D0) returns 0, as the game itself
/// does in the battles where it turns affection off: no enduring a hit, curing a status, evading or extra critical hits, and no
/// friendship messages in battle. Return and Frustration do not use it. Found separately in each game by its signature (same address,
/// same original bytes, same ten callers); exported as an IPS32 patch named after the Build ID.
/// </summary>
public static class SwordShieldAffection
{
    public const string Algorithm="swsh-affection-off-v1";
    public const int TextOffset=0x7FA2D0;
    private const int NsoHeader=0x100;
    private static readonly byte[] Original={0xF3,0x0F,0x1E,0xF8,0xFD,0x7B,0x01,0xA9}; // str x19,[sp,#-0x20]! ; stp x29,x30,[sp,#0x10]
    private static readonly byte[] Patch={0xE0,0x03,0x1F,0x2A,0xC0,0x03,0x5F,0xD6};    // mov w0,wzr ; ret
    private static readonly Dictionary<string,string> Builds=new(StringComparer.Ordinal)
    {
        ["0100ABF008968000"]="A3B75BCD3311385AEED67FBEEB79CBB7BF02F471",
        ["01008DB008C2C000"]="A16802625E7826BF83B6F9708E475B912A9AB7DF",
    };

    public static bool Supports(string titleId)=>Builds.ContainsKey(titleId);
    public static string FileName(string titleId)=>(Builds.TryGetValue(titleId,out var build)?build:throw new NotSupportedException("Juego no compatible."))+".ips";

    /// <summary>Checks that <paramref name="main"/> is the supported 1.3.2 executable with the original bytes, and returns the IPS32 patch.</summary>
    public static byte[] Build(string titleId,ReadOnlySpan<byte> main)
    {
        if(!Builds.TryGetValue(titleId,out var build))throw new NotSupportedException("Quitar el afecto solo está disponible en Espada y Escudo.");
        if(main.Length<0x60||!main[..4].SequenceEqual("NSO0"u8))throw new InvalidDataException("exefs/main no es un NSO.");
        if(Convert.ToHexString(main.Slice(0x40,build.Length/2))!=build)throw new NotSupportedException("Quitar el afecto requiere la versión 1.3.2 del juego (Build ID distinto).");
        if(BinaryPrimitives.ReadUInt32LittleEndian(main[0x14..])!=0)throw new InvalidDataException("Segmento de código inesperado.");
        var text=SwordSurpriseMod.ReadSegment(main,0);
        if(text.Length<TextOffset+Patch.Length||!text.AsSpan(TextOffset,Original.Length).SequenceEqual(Original))throw new InvalidDataException("La función de amistad en combate no tiene los bytes esperados; no se aplica el parche.");
        return Ips();
    }

    public static byte[] Ips()
    {
        var ips=new List<byte>(Encoding.ASCII.GetBytes("IPS32"));
        Span<byte> head=stackalloc byte[6];BinaryPrimitives.WriteUInt32BigEndian(head,(uint)(NsoHeader+TextOffset));BinaryPrimitives.WriteUInt16BigEndian(head[4..],(ushort)Patch.Length);
        ips.AddRange(head.ToArray());ips.AddRange(Patch);ips.AddRange(Encoding.ASCII.GetBytes("EEOF"));
        return ips.ToArray();
    }
}
