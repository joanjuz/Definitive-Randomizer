using System.IO;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// Mega Ability Sync for Pokémon X/Y link battles between games whose Personal tables differ. The game resolves the Ability of a Mega Evolution
/// from its own table; with this patch each game adds, after the party it already sends (0x618 bytes), a 12-byte appendix with the Ability each of
/// its Pokémon gets when it Mega Evolves. The receiver keeps it with its two copies of the remote party (the HT memory text field) and applies it
/// when that Pokémon Mega Evolves. The player's own party and a partner run by the game are never touched, and without a valid appendix the
/// battle is the original one: both players need the patch.
/// <para>
/// X and Y ship the same DllBattle.cro and the pml routines called here are identical and at the same addresses, so one block covers both. The rest of
/// the module and of code.bin is accredited by <see cref="Gen6MintRuntimeDependencies"/> before anything is written. The block is the assembled
/// reference kept with the research notes; it lies in the zero padding of the code segment, after the Player Level Caps bridge.
/// </para>
/// </summary>
internal static class Gen6MegaAbilitySyncPatch
{
    internal enum State { Original, Installed, Partial }
    internal const string Protocol = "1";
    internal const int Base = 0xCD400, PaddingEnd = 0xCE000, CodeStart = 0x180;
    internal static int Size => Block.Length * 4;
    internal static IReadOnlyList<uint> Words => Block;
    /// <summary>Text segment size with the block, whether or not Player Level Caps is installed before it.</summary>
    internal static uint TextSize => (uint)(Base + Size - CodeStart);
    internal static readonly (int At, uint Original, int Target, string Role)[] Sites =
    [
        (0x1743C, 0xEBFFA4B0, 0xCD408, "tamaño del paquete del equipo"),
        (0x17464, 0xEBFFA4A8, 0xCD414, "envío del equipo"),
        (0x17994, 0xEBFFA360, 0xCD518, "recepción del equipo"),
        (0x0A80C, 0xEBFFD70E, 0xCD610, "megaevolución en la vista del combate"),
        (0x1BBAC, 0xEBFF9226, 0xCD610, "megaevolución en el cálculo del combate"),
    ];
    private static readonly uint[] Block =
    [
        0x5953414D, 0x36000001, 0xE3A00E62, 0xE2800004, 0xE12FFF1E, 0xE92D41F0, 0xE1A04000, 0xE1A05001,
        0xEBFCCCB9, 0xE2856C06, 0xE2866018, 0xE59F0218, 0xE5860000, 0xE1A00004, 0xEBFCCC77, 0xE1A08000,
        0xE3A07000, 0xE3A00000, 0xE1570008, 0x2A000003, 0xE1A00004, 0xE1A01007, 0xEBFCCC71, 0xEB000013,
        0xE0861007, 0xE5C10004, 0xE2877001, 0xE3570006, 0xBAFFFFF3, 0xE1A00006, 0xEB000003, 0xE5C6000A,
        0xE3A00000, 0xE5C6000B, 0xE8BD81F0, 0xE3A0105A, 0xE3A02004, 0xE7D03002, 0xE0211003, 0xE2822001,
        0xE352000A, 0xBAFFFFFA, 0xE1A00001, 0xE12FFF1E, 0xE92D4070, 0xE1B04000, 0x0A000014, 0xE59F0190,
        0xE5900000, 0xE1A01004, 0xE59FC188, 0xE12FFF3C, 0xE1A05000, 0xE1A00004, 0xEBFCCD2D, 0xE1500005,
        0x0A00000A, 0xE1A00004, 0xE59FC16C, 0xE12FFF3C, 0xE1A06000, 0xE1A00004, 0xEBFCCC6F, 0xE1A01005,
        0xE1A02006, 0xE59FC154, 0xE12FFF3C, 0xE8BD8070, 0xE3A00000, 0xE8BD8070, 0xE92D47F0, 0xE5998058,
        0xE2864B02, 0xE5D44015, 0xE1A06000, 0xE207A0FF, 0xEBFCCC79, 0xE154000A, 0x0A000026, 0xE3A09000,
        0xE1A0000A, 0xEBFE7D7B, 0xE1B07000, 0x0A000021, 0xE2872C17, 0xE1D207B2, 0xE3500003, 0x1A00001D,
        0xE1D207B0, 0xE59F10E4, 0xE1500001, 0x1A00000B, 0xE2875C06, 0xE2855018, 0xE5950000, 0xE59F10C8,
        0xE1500001, 0x1A000005, 0xE1A00005, 0xEBFFFFBE, 0xE5D5100A, 0xE1500001, 0x1A000000, 0xE1A09005,
        0xE3A04000, 0xE3A05000, 0xE3590000, 0x10890004, 0x15D05004, 0xE3550000, 0x13855CA5, 0xE1A00008,
        0xEB000005, 0xE1A00006, 0xEB000003, 0xE2844001, 0xE3540006, 0xBAFFFFF2, 0xE8BD87F0, 0xE92D4080,
        0xE1B07000, 0x0A000008, 0xEBFCCC0B, 0xE1540000, 0x2A000005, 0xE1A00007, 0xE1A01004, 0xEBFCCB18,
        0xE3A01011, 0xE1A02005, 0xEBFCCD7F, 0xE8BD8080, 0xE92D4070, 0xE1A04000, 0xEBFCCB8B, 0xE594000C,
        0xE59FC03C, 0xE12FFF3C, 0xE1A05000, 0xE1A00425, 0xE35000A5, 0x1A000003, 0xE594000C, 0xE20510FF,
        0xE59FC020, 0xE12FFF3C, 0xE8BD8070, 0x0153414D, 0x00000624, 0x005D1838, 0x0049EF90, 0x004A1224,
        0x001688C8, 0x004A07EC, 0x00168278,
    ];

    private static uint Word(byte[] b, int at) => BitConverter.ToUInt32(b, at);
    private static void Put(byte[] b, int at, uint v) => BitConverter.GetBytes(v).CopyTo(b, at);
    private static int SegmentSizeAt(byte[] cro) => checked((int)Word(cro, 0xC8)) + 4;
    private static bool Same(byte[] cro)
    {
        for (int i = 0; i < Block.Length; i++) if (Word(cro, Base + i * 4) != Block[i]) return false;
        return true;
    }

    /// <summary>All-or-none: the five calls, the block and the segment size. A mixture is Partial and is never repaired.</summary>
    internal static State Inspect(byte[] cro)
    {
        if (cro.Length < PaddingEnd || SegmentSizeAt(cro) is var size && (size < 0x80 || size + 4 > cro.Length)) throw new InvalidDataException("DllBattle.cro truncado.");
        int own = Sites.Count(s => Word(cro, s.At) == Gen6XYPlayerCapsPatch.Bl(s.At, s.Target)), original = Sites.Count(s => Word(cro, s.At) == s.Original);
        bool sized = Word(cro, SegmentSizeAt(cro)) == TextSize;
        if (own == Sites.Length && sized && Same(cro)) return State.Installed;
        if (own + original != Sites.Length) throw new InvalidDataException("Una llamada que usa Mega Ability Sync fue modificada por otra herramienta.");
        return own == 0 && !sized && cro.AsSpan(Base, Size).IndexOfAnyExcept((byte)0) < 0 ? State.Original : State.Partial;
    }
    internal static bool IsInstalled(byte[] cro)
    {
        try { return Inspect(cro) == State.Installed; } catch (InvalidDataException) { return false; }
    }

    /// <summary>
    /// The module without this patch, with everything else as it is (CRO hashes are not rebuilt). Only an exact installation is reverted: any other
    /// content is returned untouched, so the accredited shape of the module decides, as for Player Level Caps.
    /// </summary>
    internal static byte[] Revert(byte[] cro)
    {
        if (!IsInstalled(cro)) return cro;
        byte[] result = (byte[])cro.Clone();
        foreach (var s in Sites) Put(result, s.At, s.Original);
        Array.Clear(result, Base, Size);
        bool bridge = result.AsSpan(Gen6XYPlayerCapsPatch.Bridge, Gen6XYPlayerCapsPatch.BridgeSize).IndexOfAnyExcept((byte)0) >= 0;
        Put(result, SegmentSizeAt(result), bridge ? Gen6XYPlayerCapsPatch.TextSizeInstalled : Gen6XYPlayerCapsPatch.TextSizeOriginal);
        return result;
    }

    /// <summary>Installs (or removes) on a copy and rebuilds the CRO hashes. Neutral when it already is as asked.</summary>
    internal static byte[] Patch(byte[] source, bool enable)
    {
        var state = Inspect(source);
        if (state == State.Partial) throw new InvalidDataException("Mega Ability Sync X/Y está instalado parcialmente; deshazlo desde el historial.");
        byte[] cro = (byte[])source.Clone();
        if (enable && state == State.Original)
        {
            foreach (var s in Sites) Put(cro, s.At, Gen6XYPlayerCapsPatch.Bl(s.At, s.Target));
            for (int i = 0; i < Block.Length; i++) Put(cro, Base + i * 4, Block[i]);
            Put(cro, SegmentSizeAt(cro), TextSize);
        }
        else if (!enable) cro = (byte[])Revert(cro).Clone();
        cro = CroIntegrity.Rebuild(cro);
        if (Inspect(cro) != (enable ? State.Installed : State.Original)) throw new InvalidDataException("Falló la verificación de Mega Ability Sync X/Y.");
        return cro;
    }
}
