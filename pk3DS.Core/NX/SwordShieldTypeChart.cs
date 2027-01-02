#nullable enable
using System;
using System.IO;
using System.Linq;

namespace pk3DS.Core.NX;

/// <summary>The type chart of the battles of Sword/Shield 1.3.2: 324 bytes of the constants of exefs/main, changed with an IPS32 patch.</summary>
public static class SwordShieldTypeChart
{
    public const string Algorithm = "swsh-type-chart-1";
    private const int Size = 324;
    // Normal and Fighting attacking; the rest is checked by its values.
    private static readonly byte[] Start = [4, 4, 4, 4, 4, 2, 4, 0, 2, 4, 4, 4, 4, 4, 4, 4, 4, 4, 8, 4, 2, 2, 4, 8, 2, 0, 8, 4, 4, 4, 4, 2, 8, 4, 8, 2];

    public static byte[] Read(ReadOnlySpan<byte> main) => Find(main).Chart;

    /// <summary>The patch that leaves the chart with those values, after checking that the executable is the supported one.</summary>
    public static byte[] Build(string titleId, ReadOnlySpan<byte> main, byte[] chart)
    {
        if (chart.Length != Size || chart.Any(v => v is not (0 or 2 or 4 or 8)))
            throw new ArgumentException("Tabla de tipos inválida.");
        // The same checks of the other patches: the game, the build and the shape of the program.
        _ = SwordShieldExeFs.Build(titleId, main, 0, [], [], "La tabla de tipos", "El ejecutable no es el esperado.");
        return SwordShieldExeFs.Ips(Find(main).Offset, chart);
    }

    private static (int Offset, byte[] Chart) Find(ReadOnlySpan<byte> main)
    {
        byte[] constants = SwordSurpriseMod.ReadSegment(main, 1);
        int at = constants.AsSpan().IndexOf(Start);
        if (at < 0 || at + Size > constants.Length || constants.AsSpan(at + 1).IndexOf(Start) >= 0 || constants.AsSpan(at, Size).ToArray().Any(v => v is not (0 or 2 or 4 or 8)))
            throw new InvalidDataException("No se encontró la tabla de tipos en el ejecutable.");
        // Where the constants go in memory, which is what the patch counts from.
        return (checked((int)BitConverter.ToUInt32(main[0x24..])) + at, constants.AsSpan(at, Size).ToArray());
    }
}
