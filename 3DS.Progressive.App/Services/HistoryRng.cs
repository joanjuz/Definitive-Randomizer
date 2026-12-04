using System.Globalization;
using System.IO;

namespace ThreeDS.Progressive.Services;

/// <summary>What a random operation actually used, as it is stored in the history extension.</summary>
internal sealed record HistoryRngRecord(string Scheme,string? Master,int Seed32,string Isolation,string[] Streams);

/// <summary>
/// Preliminary random-source contract. The application layer creates it; services only consume it and the capture stores
/// <see cref="Describe"/>. No generator changes yet: it records seeds, it does not derive them.
/// </summary>
internal sealed record RngContext
{
    internal const string LegacyScheme="legacy-int32",DerivedScheme="dr-seed-1";
    internal const string Scoped="scoped",LocalRandom="local-random",GlobalUtilRand="global-util-rand";
    private readonly HistoryRngRecord _record;
    private RngContext(HistoryRngRecord record)
    {
        if(Problem(record) is {} problem)throw new InvalidDataException(problem);
        _record=record;
    }
    /// <summary>A seed as the current generators create it: every <see cref="int"/> value is kept, negative ones included.</summary>
    internal static RngContext Legacy(int seed,string isolation)=>new(new HistoryRngRecord(LegacyScheme,null,seed,isolation,[]));
    /// <summary>A seed of the new scheme, already derived by the caller.</summary>
    internal static RngContext Derived(ulong master,int seed32)=>new(new HistoryRngRecord(DerivedScheme,master.ToString(CultureInfo.InvariantCulture),seed32,Scoped,[]));
    internal HistoryRngRecord Describe()=>_record with {Streams=[.._record.Streams]};

    /// <summary>Canonical decimal text of an unsigned 64-bit master seed (never a JSON number).</summary>
    internal static bool IsMaster(string? text)=>text is not null&&ulong.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out var value)&&value.ToString(CultureInfo.InvariantCulture)==text;
    internal static string? Problem(HistoryRngRecord record)
    {
        if(record.Streams is null||record.Streams.Any(string.IsNullOrWhiteSpace))return "Flujos de aleatoriedad no válidos.";
        if(record.Isolation is not (Scoped or LocalRandom or GlobalUtilRand))return "Aislamiento de aleatoriedad desconocido.";
        return record.Scheme switch
        {
            LegacyScheme=>record.Master is null?null:"El esquema heredado no admite semilla maestra.",
            DerivedScheme=>!IsMaster(record.Master)?"Semilla maestra no válida.":record.Seed32<0?"El esquema nuevo no admite semillas negativas de 32 bits.":
                record.Isolation!=Scoped?"El esquema nuevo requiere un generador aislado.":null,
            _=>"Esquema de semillas desconocido."
        };
    }
}
