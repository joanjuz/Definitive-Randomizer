using System;

namespace pk3DS.Core.NX;

/// <summary>
/// No bag against trainers in Sword/Shield 1.3.2. The function that prepares the battle menu (.text 0x802C70) hides the bag, and the
/// Poké Ball shortcut, in the battles of the tower and between players (opponents 2 and 3); with the patch it does so for trainers (1) too.
/// Wild battles (0) and Max Raid Battles (4) are as before. The function is the same, byte by byte and at the same address, in both games.
/// </summary>
public static class SwordShieldTrainerBag
{
    public const string Algorithm="swsh-trainer-bag-off-v1";
    public const int TextOffset=0x802DCC;
    private static readonly byte[] Original={0x08,0x00,0x00,0x32,0x1F,0x0D,0x00,0x71,0x40,0xFB,0xFF,0x54}; // orr w8,w0,#1 ; cmp w8,#3 ; b.eq hide
    private static readonly byte[] Patch={0x08,0x04,0x00,0x51,0x1F,0x09,0x00,0x71,0x49,0xFB,0xFF,0x54};    // sub w8,w0,#1 ; cmp w8,#2 ; b.ls hide
    public static bool Supports(string titleId)=>SwordShieldExeFs.Supports(titleId);
    public static byte[] Build(string titleId,ReadOnlySpan<byte> main)=>SwordShieldExeFs.Build(titleId,main,TextOffset,Original,Patch,"Combatir sin mochila","El menú de combate no tiene los bytes esperados; no se aplica el parche.");
}
