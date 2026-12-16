using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace ThreeDS.Progressive.Services.ProgressiveLegacy;

/// <summary>
/// One read of an installed trainer table: the SHA-256 and the lines come from the same bytes (P1.4-E R01). The lines are decoded as
/// <see cref="File.ReadAllLines(string)"/> does: UTF-8 by default, the encoding of a byte order mark when there is one, and lines split
/// on CR LF, LF or CR, without a trailing empty line.
/// </summary>
internal static class TrainerTableSnapshot
{
    /// <summary>Test seam: how the bytes are read. Called once per load.</summary>
    internal static Func<string,byte[]> ReadBytes { get; set; } = File.ReadAllBytes;

    internal static (string[] Lines,string Sha256) Read(string path)
    {
        byte[] bytes=ReadBytes(path);
        var lines=new List<string>();
        using(var reader=new StreamReader(new MemoryStream(bytes,false),Encoding.UTF8,detectEncodingFromByteOrderMarks:true))
            for(string? line;(line=reader.ReadLine()) is not null;)lines.Add(line);
        return (lines.ToArray(),Convert.ToHexString(SHA256.HashData(bytes)));
    }
}
