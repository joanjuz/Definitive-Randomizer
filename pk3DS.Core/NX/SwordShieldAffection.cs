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
    private static readonly byte[] Original={0xF3,0x0F,0x1E,0xF8,0xFD,0x7B,0x01,0xA9}; // str x19,[sp,#-0x20]! ; stp x29,x30,[sp,#0x10]
    private static readonly byte[] Patch={0xE0,0x03,0x1F,0x2A,0xC0,0x03,0x5F,0xD6};    // mov w0,wzr ; ret
    public static bool Supports(string titleId)=>SwordShieldExeFs.Supports(titleId);
    public static string FileName(string titleId)=>SwordShieldExeFs.FileName(titleId);
    /// <summary>Checks that <paramref name="main"/> is the supported 1.3.2 executable with the original bytes, and returns the IPS32 patch.</summary>
    public static byte[] Build(string titleId,ReadOnlySpan<byte> main)=>SwordShieldExeFs.Build(titleId,main,TextOffset,Original,Patch,"Quitar el afecto","La función de amistad en combate no tiene los bytes esperados; no se aplica el parche.");
    public static byte[] Ips()=>SwordShieldExeFs.Ips(TextOffset,Patch);
}
