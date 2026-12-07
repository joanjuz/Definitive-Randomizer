using System;
using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace pk3DS.Core.Randomizers;

/// <summary>
/// Seed scheme <c>dr-seed-1</c>: an unsigned 64-bit master seed and stable derivations by ROM, by operation and by internal stream.
/// Every value depends only on its parent seed and a stable key: never on positions, counters, the clock, hash codes or the process.
/// Any change to a step is a new scheme (<c>dr-seed-2</c>); this one is frozen by the vectors of <c>--seed-only</c>.
/// </summary>
public static class DrSeed
{
    public const string Scheme = "dr-seed-1";
    public const string RomDomain = "rom", OperationDomain = "op", StreamDomain = "stream";
    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>Canonical decimal text: no sign, no leading zeros, no separators. Never a JSON number.</summary>
    public static string Format(ulong seed) => seed.ToString(CultureInfo.InvariantCulture);

    /// <summary>Accepts only the canonical text of <see cref="Format"/>, so every seed has exactly one spelling.</summary>
    public static bool TryParse(string text, out ulong seed)
    {
        seed = 0;
        if (text is null || text.Length is 0 or > 20 || (text.Length > 1 && text[0] == '0'))
            return false;
        foreach (char c in text)
        {
            if (c is < '0' or > '9')
                return false;
        }
        return ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out seed);
    }

    public static ulong Parse(string text) => TryParse(text, out var seed) ? seed : throw new FormatException("La semilla maestra debe ser un entero decimal canónico entre 0 y 18446744073709551615.");

    /// <summary>
    /// <c>UInt64</c> little-endian of the first 8 bytes of SHA-256(UTF-8("dr-seed-1" ‖ 0x00 ‖ domain ‖ 0x00 ‖ decimal(parent) ‖ 0x00 ‖ key)).
    /// Domain and key must be non-empty, valid UTF-16 and free of U+0000, so no two inputs share an encoding.
    /// </summary>
    public static ulong Derive(ulong parent, string domain, string key)
    {
        Check(domain, nameof(domain));
        Check(key, nameof(key));
        byte[] input = Utf8.GetBytes(Scheme + "\0" + domain + "\0" + Format(parent) + "\0" + key);
        return BinaryPrimitives.ReadUInt64LittleEndian(SHA256.HashData(input));
    }

    /// <summary>Seed of ROM <paramref name="index"/> of a run: the master itself for ROM 0.</summary>
    public static ulong ForRom(ulong master, int index)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        return index == 0 ? master : Derive(master, RomDomain, index.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Effective seed of an operation: keyed by its stable identity, never by its position.</summary>
    public static ulong ForOperation(ulong application, Guid operationId)
    {
        if (operationId == Guid.Empty)
            throw new ArgumentException("Una operación necesita una identidad estable.", nameof(operationId));
        return Derive(application, OperationDomain, operationId.ToString("D"));
    }

    /// <summary>Seed of a named internal stream of an operation.</summary>
    public static ulong ForStream(ulong operation, string name) => Derive(operation, StreamDomain, name);

    /// <summary>
    /// Reduction for the current 32-bit engines: non-negative, valid for <see cref="Random(int)"/> and the X/Y replay. Many 64-bit seeds
    /// share each value (2^33 of them on average), so distinct identities do not guarantee distinct generators.
    /// </summary>
    public static int ToSeed32(ulong seed) => (int)((seed ^ (seed >> 32)) & 0x7FFFFFFF);

    /// <summary>A new master seed for a run without a fixed one. Only the application layer creates seeds.</summary>
    public static ulong NewMaster() => BinaryPrimitives.ReadUInt64LittleEndian(RandomNumberGenerator.GetBytes(8));

    private static void Check(string text, string name)
    {
        if (string.IsNullOrEmpty(text) || text.Contains('\0'))
            throw new ArgumentException("Los dominios y claves de derivación no pueden estar vacíos ni contener U+0000.", name);
        try { Utf8.GetByteCount(text); }
        catch (EncoderFallbackException e) { throw new ArgumentException("Los dominios y claves de derivación deben ser texto Unicode válido.", name, e); }
    }
}
