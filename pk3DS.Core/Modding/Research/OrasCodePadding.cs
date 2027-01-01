using System;

namespace pk3DS.Core.Modding.Research;

/// <summary>
/// Who owns each part of the zero padding after .text in Omega Ruby and Alpha Sapphire (file 0x479604–0x47A000). «Caramelos Raros
/// personalizados» uses 0x479690–0x479A24; Player Level Caps uses the block below. Each patch leaves the other's block alone.
/// </summary>
public static class OrasCodePadding
{
    public const int CapsStart = 0x479B00, CapsSize = 256;
    /// <summary>The routines of <see cref="CodeTweaks3ds"/>: the endless items (128 bytes) and, after them, the single purchase of the special shops.</summary>
    public const int TweaksStart = 0x479C00, TweaksSize = 0x400;
    /// <summary>The end of that block is for the routine of <see cref="TrainerTeams3ds"/>.</summary>
    public const int TeamsStart = 0x479F80;
    /// <summary>Before it, the routine of <see cref="NurseHelp3ds"/>.</summary>
    public const int NurseStart = 0x479F40;
    public static bool HasTweaks(byte[] code) => code.Length >= TweaksStart + TweaksSize && (CodeTweaks3ds.HasRoutine("ORAS", code) || NurseHelp3ds.Read("ORAS", code) == true || TrainerTeams3ds.Read("ORAS", code) == true);
    /// <summary>«ORLC», first word of the Player Level Caps routine.</summary>
    public const uint CapsMarker = 0x434C524F;
    public static bool HasCaps(byte[] code) => code.Length >= CapsStart + CapsSize && BitConverter.ToUInt32(code, CapsStart) == CapsMarker;
}
