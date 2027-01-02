using System.IO;
using System.Security.Cryptography;
using pk3DS.Core.Modding.Research;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// Player Level Caps for Pokémon X/Y: the owner-accepted native payload (native/3ds/player-level-caps-xy) and its
/// three code.bin hooks, the DllBattle.cro EXP bridge and the ExHeader code size. Pure byte operations shared by
/// the installer and by the common XY composition contract (Gen6MintRuntimeDependencies), so mints, Persistent
/// Items, the move reminder and the caps admit each other in any installation order. Recognition is all-or-none:
/// a mixture of original and installed words is a partial installation and is rejected, never repaired.
/// </summary>
internal static class Gen6XYPlayerCapsPatch
{
    internal enum State { Original, Installed, Partial }
    internal const int Start = 0x43BEDC, Size = 284, Table = 272, ArenaEnd = 0x43C000, CapCount = 10;
    internal const int Clamp = 0x29D75C, BattleHook = 0x726B8, Bridge = 0xCD380, BridgeSize = 20;
    internal const uint Marker = 0x434C5958, Version = 1, ClampOriginal = 0x83A05064, Nop = 0xE320F000;
    internal const uint BattleHookOriginal = 0xE3500064, TextSizeOriginal = 0xCD1FC, CodeStart = 0x180;
    /// <summary>Text segment size with the bridge: it ends at Bridge+20 (the bridge is 4-byte aligned after the original end 0xCD37C).</summary>
    internal const uint TextSizeInstalled = Bridge + BridgeSize - CodeStart;
    internal static readonly (int At, uint Original, int Target)[] Hooks =
        [(0x33ECCC, 0xE3500064U, 0x43BEE4), (0x33DFB8, 0xE3590064U, 0x43BEFC), (0x29D758, 0xE3550064U, 0x43BF0C)];
    private static readonly uint[] BridgeWords = [0xE92D5000, 0xE59FC004, 0xE12FFF3C, 0xE8BD9000, 0x0053BEE4];
    internal static readonly string[] Milestones = ["Violeta", "Lino", "Corelia", "Amaro", "Lem", "Valeria", "Ástrid", "Édel", "Alto Mando", "Dianta"];

    private static void Need(bool condition, string message) { if (!condition) throw new InvalidDataException(message); }
    private static uint Word(byte[] b, int at) => BitConverter.ToUInt32(b, at);
    private static void Put(byte[] b, int at, uint v) => BitConverter.GetBytes(v).CopyTo(b, at);
    internal static uint Bl(int at, int to) => 0xEB000000U | ((uint)((to - at - 8) >> 2) & 0xFFFFFFU);

    private static byte[]? _template;
    /// <summary>The generated payload with a neutral table (ten caps of 100). Verified against its marker and size.</summary>
    internal static byte[] Template()
    {
        if (_template is null)
        {
            using var stream = typeof(Gen6XYPlayerCapsPatch).Assembly.GetManifestResourceStream("XYExperimentalCaps.Payload")
                ?? throw new InvalidDataException("Falta el payload nativo de Player Level Caps X/Y.");
            using var reader = new StreamReader(stream);
            byte[] b = Convert.FromHexString(reader.ReadToEnd().Trim());
            Need(b.Length == Size && Word(b, 0) == Marker && Word(b, 4) == Version && b.AsSpan(Table, CapCount).ToArray().All(x => x == 100)
                && b[Table + 10] == 0 && b[Table + 11] == 0, "Payload nativo de Player Level Caps X/Y desconocido.");
            _template = b;
        }
        return (byte[])_template.Clone();
    }

    internal static void ValidateCaps(IReadOnlyList<int> caps) => ValidateCaps(caps, Milestones);
    internal static void ValidateCaps(IReadOnlyList<int> caps, string[] names)
    {
        Need(caps.Count == CapCount && caps.All(x => x is >= 1 and <= 100), "Se necesitan diez caps enteros de 1 a 100.");
        for (int i = 1; i < caps.Count; i++) Need(caps[i] >= caps[i - 1], "Los caps no pueden retroceder: " + names[i] + " es menor que " + names[i - 1] + ".");
    }

    internal static byte[] Payload(IReadOnlyList<int> caps)
    {
        ValidateCaps(caps);
        byte[] b = Template();
        for (int i = 0; i < CapCount; i++) b[Table + i] = (byte)caps[i];
        return b;
    }

    /// <summary>code.bin state. Installed requires the exact payload (any valid table), all hooks and the clamp NOP.</summary>
    internal static State InspectCode(byte[] code, out int[]? caps)
    {
        caps = null;
        Need(code.Length >= ArenaEnd, "code.bin X/Y truncado.");
        int hooks = Hooks.Count(h => Word(code, h.At) == Bl(h.At, h.Target)), originals = Hooks.Count(h => Word(code, h.At) == h.Original);
        Need(hooks + originals == Hooks.Length, "Una instrucción de Player Level Caps fue modificada por otra herramienta.");
        uint clamp = Word(code, Clamp);
        Need(clamp is ClampOriginal or Nop, "La instrucción de límite de Caramelo Raro fue modificada por otra herramienta.");
        bool arenaEmpty = code.AsSpan(Start, ArenaEnd - Start).IndexOfAnyExcept((byte)0) < 0;
        bool payload = false;
        if (!arenaEmpty)
        {
            Need(code.AsSpan(Start + Size, ArenaEnd - Start - Size).IndexOfAnyExcept((byte)0) < 0, "La arena de código de Player Level Caps contiene datos ajenos.");
            byte[] table = code.AsSpan(Start + Table, CapCount).ToArray();
            byte[] expected = Template();table.CopyTo(expected, Table);
            Need(code.AsSpan(Start, Size).SequenceEqual(expected), "La arena de código de Player Level Caps contiene un payload desconocido.");
            int[] values = table.Select(v => (int)v).ToArray();
            ValidateCaps(values);
            caps = values; payload = true;
        }
        if (hooks == Hooks.Length && clamp == Nop && payload) return State.Installed;
        if (originals == Hooks.Length && clamp == ClampOriginal && arenaEmpty) { caps = null; return State.Original; }
        caps = null; return State.Partial;
    }

    private static int SegmentSizeAt(byte[] cro)
    {
        Need(cro.Length >= 0xCC, "DllBattle.cro truncado.");
        int at = checked((int)Word(cro, 0xC8)) + 4;
        Need(at >= 0x80 && at + 4 <= cro.Length, "Tabla de segmentos de DllBattle.cro inválida.");
        return at;
    }

    /// <summary>DllBattle.cro state: EXP hook, 20-byte bridge and text segment size, all-or-none.</summary>
    internal static State InspectBattle(byte[] cro)
    {
        Need(cro.Length >= Bridge + BridgeSize && cro.Length > BattleHook + 4, "DllBattle.cro truncado.");
        // Mega Ability Sync lies after the bridge and widens the same segment: the caps are judged on the module without it.
        if (cro.Length >= Gen6MegaAbilitySyncPatch.PaddingEnd) cro = Gen6MegaAbilitySyncPatch.Revert(cro);
        int size = SegmentSizeAt(cro);
        uint hook = Word(cro, BattleHook), text = Word(cro, size);
        bool bridgeEmpty = cro.AsSpan(Bridge, BridgeSize).IndexOfAnyExcept((byte)0) < 0;
        bool bridge = Enumerable.Range(0, BridgeWords.Length).All(i => Word(cro, Bridge + i * 4) == BridgeWords[i]);
        Need(hook is BattleHookOriginal || hook == Bl(BattleHook, Bridge), "La comparación de experiencia de DllBattle.cro fue modificada por otra herramienta.");
        Need(bridgeEmpty || bridge, "El espacio del puente de Player Level Caps en DllBattle.cro contiene datos ajenos.");
        Need(text is TextSizeOriginal or TextSizeInstalled, "El tamaño del segmento de código de DllBattle.cro no está acreditado.");
        if (hook == Bl(BattleHook, Bridge) && bridge && text == TextSizeInstalled) return State.Installed;
        if (hook == BattleHookOriginal && bridgeEmpty && text == TextSizeOriginal) return State.Original;
        return State.Partial;
    }

    /// <summary>ExHeader text size: original end of code or end of the caps payload. Anything else is foreign.</summary>
    internal static State InspectExheader(byte[] exheader)
    {
        Need(exheader.Length >= 0x400, "ExHeader truncado.");
        uint size = Word(exheader, 0x18);
        Need(Word(exheader, 0x10) == 0x100000 && Word(exheader, 0x14) * 0x1000U == ArenaEnd, "Mapa ejecutable X/Y no acreditado.");
        return size switch { (uint)Start => State.Original, (uint)(Start + Size) => State.Installed, _ => throw new InvalidDataException("Tamaño de código del ExHeader no acreditado.") };
    }

    /// <summary>Consistent state of the three resources; a mixture is Partial.</summary>
    internal static State Inspect(byte[] code, byte[] battle, byte[] exheader, out int[]? caps)
    {
        var a = InspectCode(code, out caps); var b = InspectBattle(battle); var c = InspectExheader(exheader);
        if (a == b && b == c) return a;
        caps = null; return State.Partial;
    }

    /// <summary>Restores the original words in the caps-owned ranges (no-op for an original executable).</summary>
    internal static byte[] NormalizeCode(byte[] code)
    {
        var state = InspectCode(code, out _);
        Need(state != State.Partial, "Player Level Caps X/Y parcialmente instalado en code.bin; deshazlo desde el historial.");
        if (state == State.Original) return code;
        byte[] result = (byte[])code.Clone();
        foreach (var h in Hooks) Put(result, h.At, h.Original);
        Put(result, Clamp, ClampOriginal); Array.Clear(result, Start, ArenaEnd - Start);
        return result;
    }

    /// <summary>Restores the original EXP comparison, bridge space and segment size (CRO hashes are not rebuilt). Mega Ability Sync is left out: the
    /// installer puts it back.</summary>
    internal static byte[] NormalizeBattle(byte[] cro)
    {
        cro = Gen6MegaAbilitySyncPatch.Revert(cro);
        var state = InspectBattle(cro);
        Need(state != State.Partial, "Player Level Caps X/Y parcialmente instalado en DllBattle.cro; deshazlo desde el historial.");
        if (state == State.Original) return cro;
        byte[] result = (byte[])cro.Clone();
        Put(result, BattleHook, BattleHookOriginal); Array.Clear(result, Bridge, BridgeSize); Put(result, SegmentSizeAt(result), TextSizeOriginal);
        return result;
    }

    internal static byte[] NormalizeExheader(byte[] exheader)
    {
        if (InspectExheader(exheader) == State.Original) return exheader;
        byte[] result = (byte[])exheader.Clone(); Put(result, 0x18, (uint)Start); return result;
    }

    // Shape normalizations for the composition contract: only an exact installation is reverted. Any other content is
    // left untouched so the accredited shape hash (not this module) decides, exactly as before Player Level Caps existed.
    private static State? Try(Func<State> inspect) { try { return inspect(); } catch (InvalidDataException) { return null; } }
    internal static byte[] RevertCodeIfInstalled(byte[] code) => Try(() => InspectCode(code, out _)) == State.Installed ? NormalizeCode(code) : code;
    internal static byte[] RevertBattleIfInstalled(byte[] cro) => Try(() => InspectBattle(cro)) == State.Installed ? NormalizeBattle(cro) : cro;
    internal static byte[] RevertExheaderIfInstalled(byte[] exheader) => Try(() => InspectExheader(exheader)) == State.Installed ? NormalizeExheader(exheader) : exheader;

    /// <summary>
    /// Rejects a partial installation: a resource whose caps words are mixed, or caps installed in some resources and not in
    /// the others. Resources that are neither original nor installed for this module are judged by the contract's hashes.
    /// </summary>
    internal static void RequireConsistent(byte[] code, byte[] battle, byte[] exheader)
    {
        var states = new[] { Try(() => InspectCode(code, out _)), Try(() => InspectBattle(battle)), Try(() => InspectExheader(exheader)) };
        Need(!states.Contains(State.Partial) && (!states.Contains(State.Installed) || states.All(s => s == State.Installed)),
            "Player Level Caps X/Y parcialmente instalado; deshazlo desde el historial.");
    }

    internal static byte[] PatchCode(byte[] original, IReadOnlyList<int> caps)
    {
        Need(InspectCode(original, out _) == State.Original, "code.bin no está en estado original para Player Level Caps.");
        byte[] code = (byte[])original.Clone();
        foreach (var h in Hooks) Put(code, h.At, Bl(h.At, h.Target));
        Put(code, Clamp, Nop); Payload(caps).CopyTo(code, Start);
        Need(InspectCode(code, out var check) == State.Installed && check!.SequenceEqual(caps), "Falló la verificación del parche de code.bin.");
        return code;
    }

    /// <summary>Installs the bridge in an original DllBattle.cro and rebuilds its CRO hashes.</summary>
    internal static byte[] PatchBattle(byte[] original)
    {
        Need(InspectBattle(original) == State.Original, "DllBattle.cro no está en estado original para Player Level Caps.");
        byte[] cro = (byte[])original.Clone();
        Need(CroCodeAllocator.TryCreate(cro, out var allocator, out string error), error);
        var grant = allocator.Allocate(BridgeSize, "XY Player Level Caps bridge");
        Need(grant.Success && grant.Offset == Bridge && allocator.CodeStart == CodeStart && allocator.CodeEnd == CodeStart + TextSizeOriginal
            && allocator.ExecutablePaddingEnd == 0xCE000, "Espacio ejecutable de DllBattle.cro no acreditado.");
        for (int i = 0; i < BridgeWords.Length; i++) Put(cro, Bridge + i * 4, BridgeWords[i]);
        Put(cro, BattleHook, Bl(BattleHook, Bridge)); Put(cro, SegmentSizeAt(cro), TextSizeInstalled);
        cro = CroIntegrity.Rebuild(cro);
        Need(InspectBattle(cro) == State.Installed, "Falló la verificación del puente de DllBattle.cro.");
        return cro;
    }

    internal static byte[] PatchExheader(byte[] original, bool install)
    {
        Need(InspectExheader(original) == (install ? State.Original : State.Installed), "El ExHeader no está en el estado esperado para Player Level Caps.");
        byte[] ex = (byte[])original.Clone(); Put(ex, 0x18, (uint)(install ? Start + Size : Start)); return ex;
    }

    /// <summary>NCCH header with the ExHeader hash recomputed; requires the current hash to match the current ExHeader.</summary>
    internal static byte[] RehashHeader(byte[] header, byte[] currentExheader, byte[] nextExheader)
    {
        Need(header.Length >= 0x184 && Word(header, 0x180) == 0x400, "Cabecera NCCH sin región de hash del ExHeader acreditada.");
        Need(header.AsSpan(0x160, 32).SequenceEqual(SHA256.HashData(currentExheader.AsSpan(0, 0x400))), "El hash del ExHeader en la cabecera NCCH no coincide con el ExHeader actual.");
        byte[] result = (byte[])header.Clone(); SHA256.HashData(nextExheader.AsSpan(0, 0x400)).CopyTo(result, 0x160); return result;
    }
}
