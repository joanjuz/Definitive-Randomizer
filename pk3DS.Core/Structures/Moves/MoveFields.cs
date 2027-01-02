#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace pk3DS.Core.Structures;

/// <summary>
/// The fields of a move beyond its type, category, power, accuracy, PP and priority. Black/White to Brilliant Diamond keep the ones of the
/// 3DS games, so one list gives every editor the same names and limits. <see cref="Offset"/> is the byte of the 3DS record, which Gen5
/// shares; <see cref="Nx"/>, the field of the Sword/Shield table; <see cref="Column"/>, the one of Brilliant Diamond.
/// </summary>
public sealed record MoveField(string Local, string Label, string Group, int Min, int Max, int Offset, int Nx, string Column, int Width = 1, int Shift = 0, int Bits = 0, IReadOnlyList<string>? Options = null)
{
    public const string Basic = "Movimiento", Effects = "Efectos", Hits = "Golpes y turnos", Stats = "Cambios de estadísticas", Marks = "Propiedades";
    /// <summary>Byte of the 32 bits of properties in a 3DS Gen7 record, and in a Gen5 one.</summary>
    public const int FlagsAt = 0x24, Gen5FlagsAt = 0x20;

    public bool IsFlag => Group == Marks;
    public bool Signed => Min < 0;
    /// <summary>The limit and names for a value: a value without a name (the game keeps a few) is a number.</summary>
    public (int Max, IReadOnlyList<string>? Options) For(int value) => Options is null || value < Options.Count ? (Options is null ? Max : Options.Count - 1, Options) : (Max, null);

    private static readonly string[] Qualities =
    [
        "Solo daño", "Provoca un estado", "Baja o sube estadísticas", "Cura al usuario", "Daño y estado", "Estado y sube estadísticas del rival", "Daño y baja estadísticas del rival",
        "Daño y sube estadísticas propias", "Daño y absorbe PS", "Fulminante", "Afecta a todo el campo", "Afecta a un lado del campo", "Obliga a cambiar", "Efecto único",
    ];
    private static readonly string[] States =
    [
        "Ninguno", "Parálisis", "Sueño", "Congelación", "Quemadura", "Veneno", "Confusión", "Enamoramiento", "Atrapado", "Pesadilla", "Maldición", "Mofa", "Tormento", "Anulación",
        "Bostezo", "Anticura", "Estado 16", "Detección", "Drenadoras", "Embargo", "Canto Mortal", "Arraigo", "Estado 22", "Estado 23", "Silencio",
    ];
    private static readonly string[] Targets =
    [
        "Un Pokémon adyacente", "Usuario o aliado", "Un aliado", "Un rival", "Todos los adyacentes", "Todos los rivales adyacentes", "Usuario y aliados", "Usuario", "Todos los Pokémon",
        "Rival al azar", "Todo el campo", "Lado rival", "Lado propio", "Contraataque",
    ];
    private static readonly string[] StatNames = ["Ninguna", "Ataque", "Defensa", "Ataque Especial", "Defensa Especial", "Velocidad", "Precisión", "Evasión", "Todas"];
    /// <summary>The properties of a move, by bit. The last two are of Sword/Shield only.</summary>
    public static readonly IReadOnlyList<string> FlagNames =
    [
        "Hace contacto", "Se carga un turno", "Descansa el turno siguiente", "Lo frena Protección", "Lo devuelve Capa Mágica", "Lo roba Robo", "Lo copia Movimiento Espejo", "Es un puñetazo",
        "Es de sonido", "No se puede usar con Gravedad", "Descongela al usuario", "Alcanza a cualquiera en triples", "Lo impide Anticura", "Atraviesa Sustituto",
        "No sirve en combates aéreos", "Anima al aliado", "Es un baile", "Lo puede elegir Metrónomo",
    ];

    public static readonly IReadOnlyList<MoveField> All =
    [
        new("Quality", "Clasificación del efecto", Effects, 0, 255, 0x01, 4, "category", Options: Qualities),
        new("Inflict", "Estado que provoca", Effects, 0, 0xFFFF, 0x08, 12, "sickID", 2, Options: States),
        new("InflictPercent", "Probabilidad de efecto", Effects, 0, 255, 0x0A, 13, "sickPer"),
        new("InflictCount", "Control de duración del estado", Effects, 0, 255, 0x0B, 14, "sickCont"),
        new("CritStage", "Etapa de crítico", Effects, 0, 255, 0x0E, 17, "criticalRank"),
        new("Flinch", "Probabilidad de retroceso", Effects, 0, 255, 0x0F, 18, "shrinkPer"),
        new("Effect", "Secuencia de efecto", Effects, 0, 0xFFFF, 0x10, 19, "aiSeqNo", 2),
        new("Recoil", "Daño absorbido (+) o de retroceso (−)", Effects, -128, 127, 0x12, 20, "damageRecoverRatio"),
        new("Heal", "Curación (% de los PS)", Effects, -128, 127, 0x13, 21, "hpRecoverRatio"),
        new("Target", "Objetivo", Effects, 0, 255, 0x14, 22, "target", Options: Targets),
        new("HitMin", "Golpes mínimos", Hits, 0, 15, 0x07, 10, "hitCountMin", Bits: 4),
        new("HitMax", "Golpes máximos", Hits, 0, 15, 0x07, 11, "hitCountMax", Shift: 4, Bits: 4),
        new("TurnMin", "Turnos mínimos", Hits, 0, 255, 0x0C, 15, "sickTurnMin"),
        new("TurnMax", "Turnos máximos", Hits, 0, 255, 0x0D, 16, "sickTurnMax"),
        .. Enumerable.Range(1, 3).SelectMany(i => new MoveField[]
        {
            new("Stat" + i, "Estadística " + i, Stats, 0, 255, 0x14 + i, 22 + i, "rankEffType" + i, Options: StatNames),
            new($"Stat{i}Stage", "Niveles " + i, Stats, -128, 127, 0x17 + i, 25 + i, "rankEffValue" + i),
            new($"Stat{i}Percent", "Probabilidad " + i, Stats, 0, 255, 0x1A + i, 28 + i, "rankEffPer" + i),
        }),
        .. FlagNames.Select((n, bit) => new MoveField("Flag" + bit, n, Marks, 0, 1, FlagsAt, 33 + bit, "flags", 4, bit, 1)),
    ];

    /// <summary>The value of this field in a 3DS Gen7 record.</summary>
    public int Read(ReadOnlySpan<byte> record, int flagsAt = FlagsAt)
    {
        int at = IsFlag ? flagsAt : Offset;
        long raw = 0;
        for (int i = 0; i < Width; i++)
            raw |= (long)record[at + i] << 8 * i;
        return Bits > 0 ? (int)(raw >> Shift) & (1 << Bits) - 1 : Signed ? unchecked((sbyte)raw) : (int)raw;
    }

    /// <summary>Writes the value of this field in a 3DS Gen7 record.</summary>
    public void Write(Span<byte> record, int value)
    {
        long raw = 0;
        for (int i = 0; i < Width; i++)
            raw |= (long)record[Offset + i] << 8 * i;
        raw = Bits > 0 ? raw & ~((1L << Bits) - 1 << Shift) | (long)value << Shift : value;
        for (int i = 0; i < Width; i++)
            record[Offset + i] = (byte)(raw >> 8 * i);
    }
}
