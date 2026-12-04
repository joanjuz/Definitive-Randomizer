using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// Versioned canonical encodings used by the history extension: explicit field order and lengths, so the hashes do not
/// depend on indentation, escaping or JSON property order. Any change to an encoding needs a new tag.
/// </summary>
internal static class HistoryCanonical
{
    internal const string Entry="drc-entry-1",Json="drc-json-1";
    private static readonly UTF8Encoding Strict=new(false,true);

    /// <summary>
    /// <see cref="HistoryEntry.Section"/> is left out: it is presentation, and versions that do not know it drop it when
    /// they rewrite the journal.
    /// </summary>
    internal static string EntrySha256(HistoryEntry entry)=>Hash(Entry,writer=>
    {
        Text(writer,entry.Id.ToString("D"));writer.Write(entry.Time.UtcTicks);writer.Write((int)entry.Time.Offset.TotalMinutes);
        Text(writer,entry.Module);Text(writer,entry.Action);Text(writer,entry.Kind);writer.Write(entry.ChangedValueCount);
        writer.Write(entry.Changes.Count);
        foreach(var c in entry.Changes){writer.Write(c.Id);Text(writer,c.Name);Text(writer,c.Field);Text(writer,c.Before);Text(writer,c.After);Text(writer,c.Key);}
        writer.Write(entry.Parameters.Count);
        foreach(var pair in entry.Parameters.OrderBy(p=>p.Key,StringComparer.Ordinal)){Text(writer,pair.Key);Text(writer,pair.Value);}
        writer.Write(entry.Files.Count);
        foreach(var f in entry.Files){Text(writer,f.Path);Text(writer,f.BeforeSha256);Text(writer,f.AfterSha256);}
    });
    internal static string JsonSha256(JsonNode node)
    {
        var element=JsonSerializer.SerializeToElement(node);
        return Hash(Json,writer=>Value(writer,element));
    }
    private static void Value(BinaryWriter writer,JsonElement element)
    {
        writer.Write((byte)element.ValueKind);
        switch(element.ValueKind)
        {
            case JsonValueKind.Object:
                var properties=element.EnumerateObject().OrderBy(p=>p.Name,StringComparer.Ordinal).ToArray();writer.Write(properties.Length);
                foreach(var property in properties){Text(writer,property.Name);Value(writer,property.Value);}
                break;
            case JsonValueKind.Array:
                writer.Write(element.GetArrayLength());foreach(var item in element.EnumerateArray())Value(writer,item);
                break;
            case JsonValueKind.String:Text(writer,element.GetString());break;
            // Numbers keep their literal text: no floating point round trip.
            case JsonValueKind.Number:Text(writer,element.GetRawText());break;
        }
    }
    private static void Text(BinaryWriter writer,string? value)
    {
        if(value is null){writer.Write(-1);return;}
        byte[] bytes=Strict.GetBytes(value);writer.Write(bytes.Length);writer.Write(bytes);
    }
    private static string Hash(string tag,Action<BinaryWriter> write)
    {
        using var stream=new MemoryStream();
        using(var writer=new BinaryWriter(stream,Strict,leaveOpen:true)){Text(writer,tag);write(writer);}
        return Convert.ToHexString(SHA256.HashData(stream.ToArray()));
    }
}
