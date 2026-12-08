using System.IO;
using System.Security.Cryptography;
using pk3DS.Core;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// The tables a randomization reads, checked before it draws (P1.3-D). The session keeps Personal, moves, Level Up and
/// evolutions in memory (<see cref="GameConfig.SessionTables"/>); the history credits files. A file is credited only when the
/// table in memory holds exactly what that file loads.
/// <list type="bullet">
/// <item>A new operation (<c>dr-seed-1</c>, or a direct action that draws nothing) reloads only the tables that differ from
/// their file, from the same bytes it fingerprints, so an open session and a new one read the same inputs.</item>
/// <item>A <c>legacy-int32</c> seed or a replay keeps reading the session as it always did. A table that differs is not credited
/// and the record says so: the result is the inherited one and the files do not reproduce it.</item>
/// <item>The other tables are read from disk by the editor; their fingerprint is the one of the file now.</item>
/// </list>
/// The fingerprints are frozen with the proposal; <see cref="ProjectHistory"/> rejects its commit if any of them changed.
/// </summary>
internal sealed class SessionInputs
{
    internal const string Verified="Las tablas de la sesión que usa coincidían con los archivos acreditados.";
    private SessionInputs(IReadOnlyList<(string Path,byte[] Fingerprint)> reads,IReadOnlyList<string> refreshed,IReadOnlyList<string> divergent)
    {Reads=reads;Refreshed=refreshed;Divergent=divergent;}
    /// <summary>The credited files with the fingerprint of the bytes the operation reads.</summary>
    internal IReadOnlyList<(string Path,byte[] Fingerprint)> Reads {get;}
    /// <summary>Session tables loaded again because they were missing or differed from their file.</summary>
    internal IReadOnlyList<string> Refreshed {get;}
    /// <summary>Session tables a legacy run used although they differed from their file: not credited.</summary>
    internal IReadOnlyList<string> Divergent {get;}

    /// <summary>Whether a run with <paramref name="rng"/> reads verified inputs: a new operation, not a legacy seed or a replay.</summary>
    internal static bool Refreshes(RngContext? rng)=>rng is not null&&rng.Scheme!=RngContext.LegacyScheme&&!HistoryCapture.IsSuppressed;
    internal static SessionInputs Prepare(GameConfig config,RngContext? rng,params string[] names)=>Prepare(config,Refreshes(rng),names);
    internal static SessionInputs Prepare(GameConfig config,bool refresh,params string[] names)
    {
        var reads=new List<(string,byte[])>();var refreshed=new List<string>();var divergent=new List<string>();
        lock(config)
        {
            foreach(string name in names.Distinct(StringComparer.Ordinal))
            {
                if(config.GetGARCReference(name) is not {} reference)continue;
                string path=Path.Combine(config.RomFS,reference.Reference);
                bool session=GameConfig.SessionTables.Contains(name);
                if(!File.Exists(path))
                {
                    // Nothing on disk to read: an editor table is simply not there; a session table cannot be credited.
                    if(!session)continue;
                    if(refresh)throw new InvalidDataException($"Falta la tabla «{name}» del proyecto; no se puede verificar la entrada. No se preparó nada.");
                    divergent.Add(name);continue;
                }
                byte[] bytes=File.ReadAllBytes(path),fingerprint=SHA256.HashData(bytes);
                if(!session){reads.Add((path,fingerprint));continue;}
                byte[][]? memory=config.TableRecords(name),disk;
                try{disk=config.TableRecords(name,bytes);}
                catch(Exception ex) when(ex is not OutOfMemoryException)
                {
                    if(refresh)throw new InvalidDataException($"La tabla «{name}» del proyecto no se puede leer; no se puede verificar la entrada. No se preparó nada.",ex);
                    divergent.Add(name);continue;
                }
                if(memory is not null&&Same(memory,disk)){reads.Add((path,fingerprint));continue;}
                // Not loaded yet: every path loads it from disk before reading it, the legacy one included.
                if(refresh||memory is null){config.LoadTable(name,bytes);refreshed.Add(name);reads.Add((path,fingerprint));continue;}
                divergent.Add(name);
            }
        }
        return new(reads,refreshed,divergent);
    }
    private static bool Same(byte[][] a,byte[][]? b)=>b is not null&&a.Length==b.Length&&a.Zip(b).All(p=>p.First.AsSpan().SequenceEqual(p.Second));

    /// <summary>
    /// <paramref name="capture"/> with these inputs credited. A divergent legacy run keeps its seed but no longer claims that the
    /// files reproduce it: <c>seeded</c> and <c>exact</c> become <c>rules</c>, with the reason.
    /// </summary>
    internal CapturedOperation Credit(CapturedOperation capture)
    {
        var reads=capture.Reads.Concat(Reads).DistinctBy(r=>Path.GetFullPath(r.Path),StringComparer.OrdinalIgnoreCase).ToArray();
        if(Divergent.Count==0)return capture with {Reads=reads,Reason=capture.Reason==HistoryCapture.SessionTables?Verified:capture.Reason};
        string reason=$"Usó tablas de la sesión distintas de sus archivos ({string.Join(", ",Divergent)}): resultado heredado, no acreditado.";
        return capture with {Reads=reads,Potential=capture.Potential is "seeded" or "exact"?"rules":capture.Potential,
            Reason=capture.Reason is null||capture.Reason==HistoryCapture.SessionTables?reason:capture.Reason+" "+reason};
    }
}
