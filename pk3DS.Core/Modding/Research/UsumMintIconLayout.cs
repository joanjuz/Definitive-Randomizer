using System;
using System.IO;
using System.Linq;

namespace pk3DS.Core.Modding.Research;

/// <summary>Item-to-image table in the two explicitly fingerprinted USUM executables.</summary>
public static class UsumMintIconLayout
{
    public const int TableOffset = 0x4BC8BC;
    public const int ItemCount = 960;
    public const int OriginalImageCount = 769;
    public const int InstalledImageCount = OriginalImageCount + 21;
    public const string ArchivePath = "a/0/6/1";
    public static int OriginalImage(int itemId, Gen7MintForm form = null) => itemId == 622 ? 492 : (form ?? Gen7MintForm.Ultra).Images - 1;
    public static bool HasMapping(byte[] code, bool installed)
    {
        var form = Gen7MintForm.OfCode(code);
        if (code.Length < form.IconTable + form.Items * 4) return false;
        return UsumNatureMintCatalog.Mints.Select((mint, i) =>
            BitConverter.ToUInt32(code, form.IconTable + mint.ItemId * 4) ==
            (uint)(installed ? form.Images + i : OriginalImage(mint.ItemId, form))).All(matches => matches);
    }
    /// <summary>Normalize only our exact 21-word mapping; callers still verify every other protected executable region.</summary>
    public static byte[] NormalizeCode(byte[] code)
    {
        if (!HasMapping(code, true)) return code;
        byte[] normalized = (byte[])code.Clone();
        foreach (var mint in UsumNatureMintCatalog.Mints)
            BitConverter.GetBytes(OriginalImage(mint.ItemId, Gen7MintForm.OfCode(code))).CopyTo(normalized, Gen7MintForm.OfCode(code).IconTable + mint.ItemId * 4);
        return normalized;
    }
    public static byte[] InstallMapping(byte[] code)
    {
        if (!HasMapping(code, false)) throw new InvalidDataException("La tabla de iconos de las mentas no conserva sus referencias originales.");
        byte[] result = (byte[])code.Clone(); var form = Gen7MintForm.OfCode(code);
        for (int i = 0; i < UsumNatureMintCatalog.Mints.Count; i++)
            BitConverter.GetBytes(form.Images + i).CopyTo(result, form.IconTable + UsumNatureMintCatalog.Mints[i].ItemId * 4);
        return result;
    }
}
