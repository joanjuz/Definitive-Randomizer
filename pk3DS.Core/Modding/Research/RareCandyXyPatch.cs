// SPDX-License-Identifier: GPL-3.0-only
#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace pk3DS.Core.Modding.Research;

/// <summary>
/// Several Rare Candies at once in Pokémon X and Y. Only DllBag.cro (the same file in both games) and static.crr are written: the routine goes
/// in the zero padding between the code and the data of the module, whose code segment grows to cover it. What it does is explained in
/// native/3ds/rare-candy-xy/candy.s. The nature mints also write DllBag.cro: each patch judges the module without the other one.
/// </summary>
public static class RareCandyXyPatch
{
    public const string CapabilityId = "xy.rare-candy-multiuse", ProfileId = "X / Y · DllBag.cro (común a los dos juegos)";
    public const ulong XTitleId = 0x0004000000055D00, YTitleId = 0x0004000000055E00;
    public const string OriginalBagSha256 = "572FDD6305CF086B204938BD4558A3E806B1D8875FF2D9D424104F0A852854A2";
    /// <summary>End of .bss (0x660918) to the end of its page: nobody owns it. The routine uses the last 16 bytes.</summary>
    public const uint StateAddress = 0x660FF0;
    private const uint BssEnd = 0x660918;
    private const int MarkerOffset = 0x1D0, SegmentTable = 0xC8;
    private static ReadOnlySpan<byte> Marker => "XYCANDY1"u8;

    private static readonly (int Offset, string Role, uint Original, int Entry)[] Hooks =
    [
        (0x6AB0, "Respuesta de la ventana de cantidad", 0xE350000B, RareCandyXyPayload.Window),
        (0x2B00, "Usar: abrir la ventana de cantidad", 0xE92D43F0, RareCandyXyPayload.Use),
        (0x370C, "Fin de un caramelo: usar el siguiente", 0xE5940130, RareCandyXyPayload.Finished),
    ];

    public static bool Supports(ulong? titleId) => titleId is XTitleId or YTitleId;

    /// <summary>Where the routine is, or -1. The three hooks must lead to it.</summary>
    private static int Find(byte[] bag)
    {
        if (bag.Length < 0x7000) return -1;
        int target = Target(bag, Hooks[0].Offset);
        int block = target < 0 ? -1 : target - Hooks[0].Entry;
        if (block < 0x180 || block > bag.Length - RareCandyXyPayload.Size || !bag.AsSpan(block + MarkerOffset, 8).SequenceEqual(Marker)) return -1;
        return Hooks.All(h => Target(bag, h.Offset) == block + h.Entry) ? block : -1;
    }

    private static int Target(byte[] bag, int at)
    {
        uint word = BitConverter.ToUInt32(bag, at);
        return word >> 24 == 0xEA ? at + 8 + ((int)(word << 8) >> 6) : -1;
    }

    public static bool HasRoutine(byte[] bag) => Find(bag) >= 0;

    /// <summary>The module without the routine, for the patch that has to judge the rest; the same array when it is not (exactly) installed.</summary>
    public static byte[] Without(byte[] bag)
    {
        int block = Find(bag);
        if (block < 0 || !bag.AsSpan(block, RareCandyXyPayload.Size).SequenceEqual(Payload(block, BitConverter.ToUInt32(bag, block + MarkerOffset + 8)))) return bag;
        byte[] result = (byte[])bag.Clone();
        uint size = BitConverter.ToUInt32(bag, block + MarkerOffset + 8);
        result.AsSpan(block, RareCandyXyPayload.Size).Clear();
        foreach (var hook in Hooks) BitConverter.GetBytes(hook.Original).CopyTo(result, hook.Offset);
        BitConverter.GetBytes(size).CopyTo(result, BitConverter.ToInt32(bag, SegmentTable) + 4);
        return CroSegmentExpander.TryUpdateHashes(result, out _) ? result : bag;
    }

    /// <summary>The module with the routine at the end of the padding after its code. Its hooks must be the original ones.</summary>
    public static byte[] With(byte[] bag)
    {
        int table = BitConverter.ToInt32(bag, SegmentTable);
        uint text = BitConverter.ToUInt32(bag, table), size = BitConverter.ToUInt32(bag, table + 4), data = BitConverter.ToUInt32(bag, table + 12);
        long block = (long)data - RareCandyXyPayload.Size;
        if (text != 0x180 || block < text + size || data > bag.Length || bag.AsSpan((int)(text + size), (int)(data - text - size)).ContainsAnyExcept((byte)0))
            throw new InvalidDataException("El relleno tras el código de DllBag.cro no está libre.");
        if (Hooks.Any(h => BitConverter.ToUInt32(bag, h.Offset) != h.Original)) throw new InvalidDataException("Otra modificación ocupa un punto que necesita el parche.");
        byte[] result = (byte[])bag.Clone();
        Payload((int)block, size).CopyTo(result, (int)block);
        foreach (var hook in Hooks) BitConverter.GetBytes(Branch(hook.Offset, (int)block + hook.Entry)).CopyTo(result, hook.Offset);
        BitConverter.GetBytes(data - text).CopyTo(result, table + 4);
        if (!CroSegmentExpander.TryUpdateHashes(result, out string error)) throw new InvalidDataException("No se pudieron recalcular los hashes de DllBag.cro: " + error);
        return result;
    }

    public static RareCandyMultiUseInspection Inspect(ulong? titleId, byte[]? exheader, byte[]? bag, byte[]? crr)
    {
        var resources = new List<PatchResourceReport>();
        RareCandyMultiUseInspection Result(RareCandyMultiUseState state, PatchCapabilityLevel level, string summary) =>
            new(state, new PatchCapabilityReport(CapabilityId, level, resources.ToArray(), [], [], summary));
        RareCandyMultiUseInspection Reject(string summary) => Result(RareCandyMultiUseState.NotAccredited, PatchCapabilityLevel.NotAccredited, summary);
        if (!Supports(titleId)) return Reject("Datos insuficientes: el juego no es Pokémon X ni Pokémon Y.");
        if (exheader is not { Length: >= 0x40 }) return Reject("Datos insuficientes: falta el ExHeader para comprobar la memoria que usa la rutina.");
        uint end = BitConverter.ToUInt32(exheader, 0x30) + BitConverter.ToUInt32(exheader, 0x38) + BitConverter.ToUInt32(exheader, 0x3C);
        if (end != BssEnd) return Reject($"El ExHeader no coincide con la revisión conocida: la memoria del juego acaba en 0x{end:X}.");
        if (bag is null || crr is null) return Reject("Datos insuficientes: falta DllBag.cro o .crr/static.crr.");
        byte[] rehashed = (byte[])bag.Clone();
        if (bag.Length < 0x180 || !bag.AsSpan(0x80, 4).SequenceEqual("CRO0"u8) || !CroSegmentExpander.TryUpdateHashes(rehashed, out _) || !rehashed.AsSpan().SequenceEqual(bag))
            return Reject("Los hashes internos de DllBag.cro no corresponden a su contenido.");
        bool installed = HasRoutine(bag);
        byte[] rest = Without(bag);
        if (installed && ReferenceEquals(rest, bag))
            return Result(RareCandyMultiUseState.Conflict, PatchCapabilityLevel.Conflict, "La rutina instalada tiene cambios; no se sobrescribe. Restaura los archivos desde el historial.");
        var mints = new Gen6MintNativeProfile("X/Y", titleId!.Value, new string('0', 64), OriginalBagSha256);
        if (Gen6NatureMintPatch.Inspect(rest, mints).State is not (Gen6MintNativeState.Original or Gen6MintNativeState.Installed))
            return Reject("DllBag.cro tiene cambios fuera de los puntos del parche: otra revisión o una modificación.");
        byte[] hash = SHA256.HashData(bag.AsSpan(0, 0x80));
        int start = crr.Length >= 0x358 ? BitConverter.ToInt32(crr, 0x350) : -1, count = crr.Length >= 0x358 ? BitConverter.ToInt32(crr, 0x354) : 0;
        if (start < 0x358 || count < 1 || start + 32L * count > crr.Length || Enumerable.Range(0, count).Count(i => crr.AsSpan(start + 32 * i, 32).SequenceEqual(hash)) != 1)
            return Reject("static.crr no acredita DllBag.cro; usa Integridad CRO/CRR antes de instalar.");
        foreach (var hook in Hooks)
            resources.Add(new($"DllBag.cro · 0x{hook.Offset:X4}", hook.Role, installed ? PatchResourceState.OwnInstall : PatchResourceState.Original, (uint)hook.Offset,
                installed ? "Enlace a la rutina instalado." : "Instrucción original."));
        resources.Add(new("memoria · 8 bytes", "Caramelos pendientes", PatchResourceState.Original, StateAddress, $"La memoria del juego acaba en 0x{BssEnd:X6}; el resto de la página no se usa."));
        return installed
            ? Result(RareCandyMultiUseState.Installed, PatchCapabilityLevel.Verified, "Instalado. " + ProfileId + ".")
            : Result(RareCandyMultiUseState.Original, PatchCapabilityLevel.Verified, "Sin instalar; todos los puntos tienen el código original. " + ProfileId + ".");
    }

    /// <summary>Installs or removes on copies. Throws unless the files are in the other state.</summary>
    public static RareCandyUsumFiles Change(ulong? titleId, byte[] exheader, byte[] bag, byte[] crr, bool install)
    {
        var inspection = Inspect(titleId, exheader, bag, crr);
        if (inspection.State != (install ? RareCandyMultiUseState.Original : RareCandyMultiUseState.Installed))
            throw new InvalidDataException("No se escribirá nada. " + inspection.Report.Summary);
        byte[] next = install ? With(bag) : Without(bag);
        byte[] nextCrr = RareCandyMultiUsePatch.ReplaceCrrEntry(crr, SHA256.HashData(bag.AsSpan(0, 0x80)), SHA256.HashData(next.AsSpan(0, 0x80)));
        var check = Inspect(titleId, exheader, next, nextCrr);
        if (check.State != (install ? RareCandyMultiUseState.Installed : RareCandyMultiUseState.Original))
            throw new InvalidDataException("La relectura del resultado no coincide: " + check.Report.Summary);
        return new(next, nextCrr);
    }

    /// <summary>The template with its branches led from its real place to the functions of the module.</summary>
    private static byte[] Payload(int block, uint textSize)
    {
        byte[] result = RareCandyXyPayload.Create();
        for (int o = 0; o < MarkerOffset; o += 4)
        {
            uint word = BitConverter.ToUInt32(result, o);
            if ((word & 0x0E000000) != 0x0A000000 || word >> 28 == 15) continue;
            int target = RareCandyXyPayload.TemplateBase + o + 8 + ((int)(word << 8) >> 6);
            if (target >= RareCandyXyPayload.TemplateBase && target < RareCandyXyPayload.TemplateBase + RareCandyXyPayload.Size) continue;
            BitConverter.GetBytes((word & 0xFF000000) | (Branch(block + o, target) & 0xFFFFFF)).CopyTo(result, o);
        }
        Marker.CopyTo(result.AsSpan(MarkerOffset));
        BitConverter.GetBytes(textSize).CopyTo(result, MarkerOffset + 8);
        return result;
    }

    private static uint Branch(int at, int target) => 0xEA000000u | ((uint)((target - at - 8) >> 2) & 0xFFFFFF);
}
