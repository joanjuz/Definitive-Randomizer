using System.IO;
using System.Text.Json.Serialization;
using pk3DS.Core.Randomizers;

namespace ThreeDS.Progressive.Services;

/// <summary>A named internal stream of an operation and the seed it was given.</summary>
internal sealed record HistoryRngStream(string Name,string Seed,int Seed32);
/// <summary>
/// How a <c>dr-seed-1</c> seed was obtained: master → ROM (<see cref="Rom"/>, <see cref="RomSeed"/>) → operation key
/// (<see cref="Operation"/>) → effective seed, and the streams derived from it. <see cref="Mode"/> is <c>derived</c> when the
/// key is the identity of the operation that ran, <c>explicit</c> when a recorded seed was reproduced under another identity.
/// </summary>
internal sealed record HistoryRngDerivation(string Mode,int? Rom,string RomSeed,string Operation,string Effective,string Generator,HistoryRngStream[] Streams);
/// <summary>What a random operation actually used, as it is stored in the history extension.</summary>
internal sealed record HistoryRngRecord(string Scheme,string? Master,int Seed32,string Isolation,string[] Streams,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] HistoryRngDerivation? Derivation=null);

/// <summary>
/// The random source of one operation. Responsibilities:
/// <list type="bullet">
/// <item><b>Creation</b>: only the application layer (editor, profile, Batch) creates a context, with <see cref="ForOperation"/>
/// (new seeds from a master), <see cref="Reproduce"/> (an explicit seed from the history) or <see cref="Legacy"/> (the seeds the
/// current generators create). Services never create seeds.</item>
/// <item><b>Consumption</b>: the service runs inside <see cref="Scope"/> (or seeds its own generator with <see cref="Seed32"/> in the
/// legacy local scheme) and asks for internal streams with <see cref="Stream"/>.</item>
/// <item><b>Recording</b>: the capture stores <see cref="Describe"/> after the run: what was actually used, streams included.</item>
/// </list>
/// </summary>
internal sealed class RngContext
{
    internal const string LegacyScheme="legacy-int32",DerivedScheme=DrSeed.Scheme;
    internal const string Scoped="scoped",LocalRandom="local-random",GlobalUtilRand="global-util-rand";
    internal const string DerivedMode="derived",ExplicitMode="explicit";
    /// <summary>The seeded <see cref="System.Random(int)"/> algorithm of .NET, the only generator of the current engines.</summary>
    internal const string Generator="system-random-int32-v1";
    private readonly HistoryRngRecord _record;
    private readonly List<HistoryRngStream> _streams=[];
    private RngContext(HistoryRngRecord record)
    {
        if(Problem(record) is {} problem)throw new InvalidDataException(problem);
        _record=record;
    }

    /// <summary>A seed as the current generators create it: every <see cref="int"/> value is kept, negative ones included.</summary>
    internal static RngContext Legacy(int seed,string isolation)=>new(new HistoryRngRecord(LegacyScheme,null,seed,isolation,[]));
    /// <summary>New seeds: <c>s_op = Derive(S_rom, "op", operationId)</c> with <c>S_rom = master</c> outside Batch.</summary>
    internal static RngContext ForOperation(ulong master,Guid operationId,int? rom=null)=>Create(DerivedMode,master,operationId,rom);
    /// <summary>
    /// The same seed a recorded operation used, for an exact reproduction. A <c>dr-seed-1</c> record keeps its master, ROM and key
    /// (the new instance may have another identity); a <c>legacy-int32</c> record keeps its seed and generator. Streams start empty
    /// and give the recorded seeds again when they are asked for by name.
    /// </summary>
    internal static RngContext Reproduce(HistoryRngRecord recorded)
    {
        if(Problem(recorded) is {} problem)throw new InvalidDataException(problem);
        if(recorded.Derivation is not {} d)return Legacy(recorded.Seed32,recorded.Isolation);
        return Create(ExplicitMode,DrSeed.Parse(recorded.Master!),Guid.ParseExact(d.Operation,"D"),d.Rom);
    }
    private static RngContext Create(string mode,ulong master,Guid operationId,int? rom)
    {
        if(rom<0)throw new ArgumentOutOfRangeException(nameof(rom));
        ulong romSeed=DrSeed.ForRom(master,rom??0),effective=DrSeed.ForOperation(romSeed,operationId);
        return new(new HistoryRngRecord(DerivedScheme,DrSeed.Format(master),DrSeed.ToSeed32(effective),Scoped,[],
            new HistoryRngDerivation(mode,rom,DrSeed.Format(romSeed),operationId.ToString("D"),DrSeed.Format(effective),Generator,[])));
    }

    internal string Scheme=>_record.Scheme;
    internal ulong? Master=>_record.Master is {} m?DrSeed.Parse(m):null;
    internal int? Rom=>_record.Derivation?.Rom;
    internal ulong? RomSeed=>_record.Derivation is {} d?DrSeed.Parse(d.RomSeed):null;
    internal Guid? OperationKey=>_record.Derivation is {} d?Guid.ParseExact(d.Operation,"D"):null;
    internal ulong? Effective=>_record.Derivation is {} d?DrSeed.Parse(d.Effective):null;
    /// <summary>The seed the 32-bit engines receive.</summary>
    internal int Seed32=>_record.Seed32;
    internal string Isolation=>_record.Isolation;
    internal string? Mode=>_record.Derivation?.Mode;

    /// <summary>
    /// Seed of a named internal stream (<c>Derive(s_op, "stream", name)</c>), recorded in <see cref="Describe"/>. The legacy scheme
    /// has a single shared flow and no streams.
    /// </summary>
    internal (ulong Seed,int Seed32) Stream(string name)
    {
        if(_record.Derivation is not {} d)throw new InvalidOperationException("El esquema heredado comparte un único flujo: no deriva flujos internos.");
        ulong seed=DrSeed.ForStream(DrSeed.Parse(d.Effective),name);
        lock(_streams)
            if(_streams.All(s=>s.Name!=name))_streams.Add(new(name,DrSeed.Format(seed),DrSeed.ToSeed32(seed)));
        return (seed,DrSeed.ToSeed32(seed));
    }

    /// <summary>
    /// Isolates the global generator for the run: a fresh <c>new Random(Seed32)</c> with canonical static states for the new scheme,
    /// the shared legacy flow (same seed, inherited states) for the legacy one.
    /// </summary>
    internal RngScope Scope()=>_record.Derivation is null?RngScope.EnterLegacyBlock(Seed32):RngScope.Enter(Seed32);

    internal HistoryRngRecord Describe()
    {
        lock(_streams)
        {
            if(_record.Derivation is not {} d)return _record with {Streams=[.._record.Streams]};
            return _record with {Streams=[.._streams.Select(s=>s.Name)],Derivation=d with {Streams=[.._streams]}};
        }
    }

    /// <summary>Canonical decimal text of an unsigned 64-bit master seed (never a JSON number).</summary>
    internal static bool IsMaster(string? text)=>text is not null&&DrSeed.TryParse(text,out _);
    internal static string? Problem(HistoryRngRecord record)
    {
        if(record.Streams is null||record.Streams.Any(string.IsNullOrWhiteSpace))return "Flujos de aleatoriedad no válidos.";
        if(record.Isolation is not (Scoped or LocalRandom or GlobalUtilRand))return "Aislamiento de aleatoriedad desconocido.";
        return record.Scheme switch
        {
            LegacyScheme=>record.Master is not null?"El esquema heredado no admite semilla maestra.":
                record.Derivation is not null?"El esquema heredado no deriva semillas.":null,
            DerivedScheme=>!IsMaster(record.Master)?"Semilla maestra no válida.":record.Seed32<0?"El esquema nuevo no admite semillas negativas de 32 bits.":
                record.Isolation!=Scoped?"El esquema nuevo requiere un generador aislado.":Derivation(DrSeed.Parse(record.Master!),record),
            _=>"Esquema de semillas desconocido."
        };
    }
    /// <summary>Every step is recomputed: a record whose seeds do not follow from its master and keys is rejected, never trusted.</summary>
    private static string? Derivation(ulong master,HistoryRngRecord record)
    {
        if(record.Derivation is not {} d||d.Streams is null||d.Streams.Any(s=>s is null))return "Falta la derivación de la semilla.";
        if(d.Mode is not (DerivedMode or ExplicitMode)||d.Generator!=Generator)return "Derivación de semilla desconocida.";
        if(d.Rom<0||d.RomSeed!=DrSeed.Format(DrSeed.ForRom(master,d.Rom??0)))return "La semilla de la ROM no corresponde a la semilla maestra.";
        if(!Guid.TryParseExact(d.Operation,"D",out var key)||key==Guid.Empty||key.ToString("D")!=d.Operation)return "Identidad de derivación no válida.";
        ulong effective=DrSeed.ForOperation(DrSeed.Parse(d.RomSeed),key);
        if(d.Effective!=DrSeed.Format(effective)||record.Seed32!=DrSeed.ToSeed32(effective))return "La semilla efectiva no corresponde a su derivación.";
        if(!d.Streams.Select(s=>s.Name).SequenceEqual(record.Streams)||record.Streams.Distinct(StringComparer.Ordinal).Count()!=record.Streams.Length)return "Flujos de aleatoriedad no válidos.";
        foreach(var stream in d.Streams)
        {
            ulong seed;
            try{seed=DrSeed.ForStream(effective,stream.Name);}
            catch(ArgumentException){return "Flujos de aleatoriedad no válidos.";}
            if(stream.Seed!=DrSeed.Format(seed)||stream.Seed32!=DrSeed.ToSeed32(seed))return "La semilla de un flujo no corresponde a su derivación.";
        }
        return null;
    }
}
