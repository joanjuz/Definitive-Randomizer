using System.IO;
using pk3DS.Core.Modding.Research;
using State = ThreeDS.Progressive.Services.Gen6XYPlayerCapsPatch.State;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// Player Level Caps for Omega Ruby and Alpha Sapphire: the routine of native/3ds/player-level-caps-oras, its three code.bin hooks and
/// the DllBattle.cro EXP bridge. Every address was located again in each title; nothing is shared with X/Y but the design. The routine
/// lives in the zero padding of the last .text page, after «Caramelos Raros personalizados» (<see cref="OrasCodePadding"/>), so the
/// ExHeader is only read. Recognition is all-or-none: a mixture is a partial installation and is rejected, never repaired.
/// </summary>
internal static class OrasPlayerCapsPatch
{
    internal const int Start = OrasCodePadding.CapsStart, Size = OrasCodePadding.CapsSize, Table = 0xF4, CapCount = 10;
    internal const int Clamp = 0x2B5420, BattleHook = 0x7884C, Bridge = 0xD762C, BridgeSize = 20;
    private const int RootGetter = 0x4E348, CodeLength = 0x530000;
    internal const uint TextSizeOriginal = 0xD74A8, TextSizeInstalled = Bridge + BridgeSize - Gen6XYPlayerCapsPatch.CodeStart, Version = 1;
    private const uint CompareR0 = 0x100000 + Start + 8;
    private static readonly uint[] BridgeWords = [0xE92D5000, 0xE59FC004, 0xE12FFF3C, 0xE8BD9000, CompareR0];
    internal static readonly string[] Milestones = ["Petra", "Marcial", "Erico", "Candela", "Norman", "Alana", "Vito y Leti", "Plubio", "Alto Mando", "Máximo"];

    internal static (int At, uint Original, int Target)[] Hooks(ulong title) => title switch
    {
        RareCandyMultiUsePatch.OmegaRubyTitleId => [(0x36DCDC, 0xE3500064U, Start + 8), (0x36CF00, 0xE3590064U, Start + 0x20), (0x2B541C, 0xE3550064U, Start + 0x30)],
        RareCandyMultiUsePatch.AlphaSapphireTitleId => [(0x36DCD4, 0xE3500064U, Start + 8), (0x36CEF8, 0xE3590064U, Start + 0x20), (0x2B541C, 0xE3550064U, Start + 0x30)],
        _ => throw new InvalidDataException("Título sin perfil: se admiten Rubí Omega y Zafiro Alfa."),
    };
    private static uint TextEnd(ulong title) => title == RareCandyMultiUsePatch.OmegaRubyTitleId ? 0x479604U : 0x4795FCU;

    private static void Need(bool condition, string message) { if (!condition) throw new InvalidDataException(message); }
    private static uint Word(byte[] b, int at) => BitConverter.ToUInt32(b, at);
    private static void Put(byte[] b, int at, uint v) => BitConverter.GetBytes(v).CopyTo(b, at);
    private static uint Bl(int at, int to) => Gen6XYPlayerCapsPatch.Bl(at, to);

    private static byte[]? _template;
    /// <summary>The generated routine with a neutral table (ten caps of 100).</summary>
    internal static byte[] Template()
    {
        if (_template is null)
        {
            using var stream = typeof(OrasPlayerCapsPatch).Assembly.GetManifestResourceStream("OrasPlayerCaps.Payload")
                ?? throw new InvalidDataException("Falta la rutina nativa de Player Level Caps de Rubí Omega y Zafiro Alfa.");
            using var reader = new StreamReader(stream);
            byte[] b = Convert.FromHexString(reader.ReadToEnd().Trim());
            Need(b.Length == Size && Word(b, 0) == OrasCodePadding.CapsMarker && Word(b, 4) == Version && b.AsSpan(Table, CapCount).ToArray().All(x => x == 100)
                && b[Table + 10] == 0 && b[Table + 11] == 0, "Rutina nativa de Player Level Caps desconocida.");
            _template = b;
        }
        return (byte[])_template.Clone();
    }

    /// <summary>ExHeader map of the accredited revision: the padding used by the routine is inside the last mapped .text page.</summary>
    internal static void RequireExheader(byte[] exheader, ulong title)
    {
        Need(exheader.Length >= 0x400 && Word(exheader, 0x10) == 0x100000 && Word(exheader, 0x14) == 0x47A && Word(exheader, 0x18) == TextEnd(title)
            && Word(exheader, 0x30) == 0x5EC000 && Word(exheader, 0x38) == 0x439F4, "El ExHeader no coincide con la revisión acreditada.");
    }

    internal static State InspectCode(byte[] code, ulong title, out int[]? caps)
    {
        caps = null;
        Need(code.Length == CodeLength, "code.bin no está descomprimido o no es la revisión acreditada.");
        Need(Word(code, RootGetter) == 0xE59F0004 && Word(code, RootGetter + 4) == 0xE5900000 && Word(code, RootGetter + 12) == 0x62F7C4, "code.bin no lee la partida donde se espera: otra revisión o una modificación.");
        var hooks = Hooks(title);
        int own = hooks.Count(h => Word(code, h.At) == Bl(h.At, h.Target)), originals = hooks.Count(h => Word(code, h.At) == h.Original);
        Need(own + originals == hooks.Length, "Una instrucción de Player Level Caps fue modificada por otra herramienta.");
        uint clamp = Word(code, Clamp);
        Need(clamp is Gen6XYPlayerCapsPatch.ClampOriginal or Gen6XYPlayerCapsPatch.Nop, "La instrucción de límite de Caramelo Raro fue modificada por otra herramienta.");
        bool empty = code.AsSpan(Start, Size).IndexOfAnyExcept((byte)0) < 0;
        if (!empty)
        {
            byte[] table = code.AsSpan(Start + Table, CapCount).ToArray(), expected = Template();
            table.CopyTo(expected, Table);
            Need(code.AsSpan(Start, Size).SequenceEqual(expected), "El espacio de código de Player Level Caps contiene datos ajenos.");
            caps = table.Select(v => (int)v).ToArray();
            Gen6XYPlayerCapsPatch.ValidateCaps(caps, Milestones);
        }
        if (own == hooks.Length && clamp == Gen6XYPlayerCapsPatch.Nop && !empty) return State.Installed;
        caps = null;
        return originals == hooks.Length && clamp == Gen6XYPlayerCapsPatch.ClampOriginal && empty ? State.Original : State.Partial;
    }

    private static int SegmentSizeAt(byte[] cro)
    {
        int at = checked((int)Word(cro, 0xC8)) + 4;
        Need(at >= 0x80 && at + 4 <= cro.Length, "Tabla de segmentos de DllBattle.cro inválida.");
        return at;
    }

    internal static State InspectBattle(byte[] cro)
    {
        Need(cro.Length == 0x10A000, "DllBattle.cro no tiene el tamaño acreditado.");
        uint hook = Word(cro, BattleHook), text = Word(cro, SegmentSizeAt(cro));
        bool empty = cro.AsSpan(Bridge, BridgeSize).IndexOfAnyExcept((byte)0) < 0, bridge = Enumerable.Range(0, BridgeWords.Length).All(i => Word(cro, Bridge + i * 4) == BridgeWords[i]);
        Need(hook is Gen6XYPlayerCapsPatch.BattleHookOriginal || hook == Bl(BattleHook, Bridge), "La comparación de experiencia de DllBattle.cro fue modificada por otra herramienta.");
        Need(empty || bridge, "El espacio del puente de Player Level Caps en DllBattle.cro contiene datos ajenos.");
        Need(text is TextSizeOriginal or TextSizeInstalled, "El tamaño del segmento de código de DllBattle.cro no está acreditado.");
        if (hook == Bl(BattleHook, Bridge) && bridge && text == TextSizeInstalled) return State.Installed;
        return hook == Gen6XYPlayerCapsPatch.BattleHookOriginal && empty && text == TextSizeOriginal ? State.Original : State.Partial;
    }

    internal static State Inspect(byte[] code, byte[] battle, ulong title, out int[]? caps)
    {
        var a = InspectCode(code, title, out caps);
        if (a == InspectBattle(battle)) return a;
        caps = null; return State.Partial;
    }

    /// <summary>Installs or updates (<paramref name="caps"/>) or removes (null). DllBattle.cro comes back with its hashes rebuilt.</summary>
    internal static (byte[] Code, byte[] Battle) Build(byte[] code, byte[] battle, ulong title, IReadOnlyList<int>? caps)
    {
        Need(Inspect(code, battle, title, out _) != State.Partial, "Player Level Caps está instalado parcialmente; deshazlo desde el historial.");
        code = (byte[])code.Clone(); battle = (byte[])battle.Clone();
        var hooks = Hooks(title);
        foreach (var h in hooks) Put(code, h.At, h.Original);
        Put(code, Clamp, Gen6XYPlayerCapsPatch.ClampOriginal); Array.Clear(code, Start, Size);
        Put(battle, BattleHook, Gen6XYPlayerCapsPatch.BattleHookOriginal); Array.Clear(battle, Bridge, BridgeSize); Put(battle, SegmentSizeAt(battle), TextSizeOriginal);
        if (caps is not null)
        {
            Gen6XYPlayerCapsPatch.ValidateCaps(caps, Milestones);
            byte[] payload = Template(); for (int i = 0; i < CapCount; i++) payload[Table + i] = (byte)caps[i];
            payload.CopyTo(code, Start);
            foreach (var h in hooks) Put(code, h.At, Bl(h.At, h.Target));
            Put(code, Clamp, Gen6XYPlayerCapsPatch.Nop);
            Need(CroCodeAllocator.TryCreate(battle, out var allocator, out string error), error);
            var grant = allocator.Allocate(BridgeSize, "OR/AS Player Level Caps bridge");
            Need(grant.Success && grant.Offset == Bridge && allocator.ExecutablePaddingEnd == 0xD8000, "Espacio ejecutable de DllBattle.cro no acreditado.");
            for (int i = 0; i < BridgeWords.Length; i++) Put(battle, Bridge + i * 4, BridgeWords[i]);
            Put(battle, BattleHook, Bl(BattleHook, Bridge)); Put(battle, SegmentSizeAt(battle), TextSizeInstalled);
        }
        battle = CroIntegrity.Rebuild(battle);
        Need(Inspect(code, battle, title, out var check) == (caps is null ? State.Original : State.Installed) && (caps is null || check!.SequenceEqual(caps)), "Falló la verificación de Player Level Caps.");
        return (code, battle);
    }
}
