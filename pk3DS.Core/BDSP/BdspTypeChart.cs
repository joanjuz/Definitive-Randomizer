#nullable enable
using System;
using System.IO;
using System.Linq;

namespace pk3DS.Core.BDSP;

/// <summary>
/// The type chart of the battles (<c>TypeAffinity</c>). The program fills it from the metadata of the game, where the eighteen rows of 18 bytes
/// are apart from each other, so each one is looked for by its original values.
/// </summary>
internal static class BdspTypeChart
{
    public const int Types = 18;
    /// <summary>The rows (the attacking type) as the game has them: 0, 2, 4 and 8 for ×0, ×½, ×1 and ×2.</summary>
    internal static readonly byte[] Original = [.. ("444442402444444444" + "842248208444428482" + "484442842448244444" + "444222420448444448" + "440848248842844444"
        + "428424842844448444" + "422244422248484482" + "044444484444484424" + "444448442224248448" + "444442848228448244" + "444488444822444244"
        + "442288242282444244" + "448404444482244244" + "484844442444424404" + "448484442228442844" + "444444442444444840" + "424444484444484422" + "484244442244444884").Select(c => (byte)(c - '0'))];

    private static int[] Places(byte[] metadata)
    {
        if (metadata.Length < 8 || BitConverter.ToUInt32(metadata) != 0xFAB11BAF)
            throw new InvalidDataException("Los metadatos del juego no tienen la forma esperada.");
        return [.. Enumerable.Range(0, Types).Select(row =>
        {
            var values = Original.AsSpan(row * Types, Types);
            int at = metadata.AsSpan().IndexOf(values);
            return at >= 0 && metadata.AsSpan(at + 1).IndexOf(values) < 0 ? at : throw new InvalidDataException("No se encontró la tabla de tipos en los metadatos del juego.");
        })];
    }

    internal static byte[] Write(byte[] metadata, byte[] chart)
    {
        if (chart.Length != Types * Types || chart.Any(v => v is not (0 or 2 or 4 or 8)))
            throw new ArgumentException("Tabla de tipos inválida.");
        byte[] next = (byte[])metadata.Clone();
        foreach (var (at, row) in Places(metadata).Select((at, row) => (at, row)))
            chart.AsSpan(row * Types, Types).CopyTo(next.AsSpan(at));
        return next;
    }

    /// <summary>The chart of a mod, or null when its metadata are not those of this game with only the chart changed.</summary>
    internal static byte[]? Read(byte[] mod, byte[] metadata)
    {
        if (mod.Length != metadata.Length)
            return null;
        byte[] chart = [.. Places(metadata).SelectMany(at => mod.AsSpan(at, Types).ToArray())];
        return chart.Any(v => v is not (0 or 2 or 4 or 8)) || !Write(metadata, chart).AsSpan().SequenceEqual(mod) ? null : chart;
    }
}
