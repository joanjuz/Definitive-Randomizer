using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core.Randomizers;

namespace ThreeDS.Progressive.Services;

/// <summary>One file of the profile library: the profile it holds, or why it cannot be read (the file is never touched).</summary>
internal sealed record ProfileLibraryEntry(string Path,ProfileV2Document? Document,string? Error,DateTime ModifiedUtc)
{
    internal string Name=>Document?.Name??System.IO.Path.GetFileName(Path);
}

/// <summary>A profile read or converted from a file the user chose. Nothing is saved: the manager keeps it as an unsaved draft.</summary>
internal sealed record ProfileImport(ProfileV2Document Document,string SourceFormat,IReadOnlyList<string> Notes);

/// <summary>
/// The profile manager's library (P1.5): a folder of Profile V2 files (<c>*.drprofile.json</c>), one per profile, named by its identity.
/// Reading never repairs or rewrites a file; saving writes only the profile's own file; removing moves it to <c>eliminados</c>, never deletes it.
/// </summary>
internal sealed class ProfileLibrary(string root)
{
    internal const string RootVariable="DR_PROFILE_LIBRARY",RemovedFolder="eliminados";
    internal string Root=>root;
    internal static string DefaultRoot=>Environment.GetEnvironmentVariable(RootVariable) is {Length:>0} custom?custom:
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DefinitiveRandomizer","profiles");

    internal IReadOnlyList<ProfileLibraryEntry> List()
    {
        if(!Directory.Exists(root))return [];
        var entries=new List<ProfileLibraryEntry>();
        foreach(string file in Directory.EnumerateFiles(root,"*"+ProfileV2.Extension,SearchOption.TopDirectoryOnly))
        {
            DateTime modified=File.GetLastWriteTimeUtc(file);
            try{entries.Add(new(file,ProfileV2.Load(file),null,modified));}
            catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException)
            {entries.Add(new(file,null,e is ProfileV2Exception p?p.Message+" ("+p.Code+")":e.Message,modified));}
        }
        return entries.OrderByDescending(e=>e.ModifiedUtc).ThenBy(e=>e.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    internal string PathOf(ProfileV2Document d)=>System.IO.Path.Combine(root,d.Id+ProfileV2.Extension);
    internal bool Contains(ProfileV2Document d)=>File.Exists(PathOf(d));

    /// <summary>Seals, validates and writes the profile to its own file (atomic replace). Returns what was written, read back strictly.</summary>
    internal ProfileV2Document Save(ProfileV2Document d)
    {
        string path=PathOf(d);
        ProfileV2.Save(d,path);
        return ProfileV2.Load(path);
    }

    /// <summary>Moves the file to the <c>eliminados</c> subfolder, under a name that never replaces an earlier removal.</summary>
    internal string Remove(string path)
    {
        string full=System.IO.Path.GetFullPath(path);
        if(!string.Equals(System.IO.Path.GetDirectoryName(full),System.IO.Path.GetFullPath(root).TrimEnd(System.IO.Path.DirectorySeparatorChar),StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Solo se retiran perfiles de la biblioteca.");
        string folder=System.IO.Path.Combine(root,RemovedFolder);Directory.CreateDirectory(folder);
        string name=System.IO.Path.GetFileName(full),target=System.IO.Path.Combine(folder,name);
        for(int i=2;File.Exists(target);i++)target=System.IO.Path.Combine(folder,name[..^ProfileV2.Extension.Length]+"-"+i+ProfileV2.Extension);
        File.Move(full,target);
        return target;
    }

    // ---- import --------------------------------------------------------------------------------------------------------

    /// <summary>
    /// Reads any supported file as a Profile V2 draft: Profile V2 as is (strict reader), Profile V1 and Global Template v1 with the P1.4-B
    /// converters, and an exported history with <see cref="ProfileV2FromHistory"/>. Pure: the source file is only read.
    /// </summary>
    internal static ProfileImport Import(byte[] bytes,string family,DateTime utcNow,string? name=null)=>Import(bytes,family,utcNow,name,null);

    /// <summary>
    /// <see cref="Import(byte[],string,DateTime,string?)"/> of a file chosen by the user. A Global Template or Profile V1 recipe asset without embedded
    /// content (Preview 4 and earlier kept CSVs and lists next to the recipe) is incorporated when the same file, by name and SHA-256, is next to it
    /// or in its <c>custom_balance_templates</c> or <c>Templates</c> folder, as the classic recipe finds it. The file is only read.
    /// </summary>
    internal static ProfileImport ImportFile(string path,string family,DateTime utcNow,string? name=null)
    {
        string folder=System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!;
        string[] folders=[folder,System.IO.Path.Combine(folder,"custom_balance_templates"),System.IO.Path.Combine(folder,"Templates"),
            // The resource folders recipes are saved with; every file is only used with its exact SHA-256.
            ..Directory.EnumerateDirectories(folder,"*.assets")];
        byte[]? Asset(string file,string sha)=>OptionalTemplates.FindAsset(folders,file,sha) is {} found&&OptionalTemplates.Sha256(found).Equals(sha,StringComparison.OrdinalIgnoreCase)?File.ReadAllBytes(found):null;
        return Import(File.ReadAllBytes(path),family,utcNow,name,Asset);
    }

    private static ProfileImport Import(byte[] bytes,string family,DateTime utcNow,string? name,Func<string,string,byte[]?>? asset)
    {
        string text;
        try{text=new UTF8Encoding(false,true).GetString(bytes).TrimStart('﻿');}
        catch(DecoderFallbackException){throw new ProfileV2Exception("encoding-invalid","El archivo no es texto UTF-8: no es un perfil, un Global Template ni un historial.");}
        JsonNode? root;
        try{root=JsonNode.Parse(text);}
        catch(JsonException e){throw new ProfileV2Exception("json-invalid","El archivo no es JSON válido: "+e.Message);}
        if(root is not JsonObject o)throw new ProfileV2Exception("json-invalid","El archivo no contiene un objeto JSON.");
        var options=new ProfileV2ConversionOptions(utcNow,family,name,Asset:asset);
        if(o["format"] is JsonValue f&&f.GetValueKind()==JsonValueKind.String&&f.GetValue<string>()==ProfileV2.Format)
        {
            if(o["version"] is JsonValue v&&v.TryGetValue(out int version)&&version==ShareableProfile.Version)
            {
                var c=ProfileV2Converter.FromProfileV1(bytes,options);
                return new(c.Document,"profile-v1",c.Notes);
            }
            return new(ProfileV2.Read(bytes),"profile-v2",[]);
        }
        if(ProjectHistory.TryImportExport(text) is {} history)
        {
            var r=ProfileV2FromHistory.FromImport(history,new(utcNow,name));
            return new(r.Document,"history-v3",r.Notes.Concat(r.Diagnostics.Select(d=>d.Message)).ToArray());
        }
        var gt=ProfileV2Converter.FromGlobalTemplate(bytes,options);
        return new(gt.Document,"gt-v1",gt.Notes);
    }

    internal static string SourceTitle(string format)=>format switch
    {
        "profile-v2"=>"Perfil (versión 2)","profile-v1"=>"Perfil compartible (versión 1)","gt-v1"=>"Global Template",
        "history-v3"=>"Historial del proyecto","rom-analysis"=>"Análisis de una ROM",_=>format,
    };
}

/// <summary>
/// Explicit edits of a profile draft (P1.5). Each returns a sealed, validated copy; the input is never changed. Identities, order and
/// recorded seeds only change where the edit says so, and a removed operation is declared as an omission (coverage never improves).
/// </summary>
internal static class ProfileEditing
{
    internal const string RemovedReason="retirada en el gestor de perfiles";

    internal static ProfileV2Document Check(ProfileV2Document d)=>ProfileV2.Read(ProfileV2.Write(d));

    internal static ProfileV2Document Metadata(ProfileV2Document d,string name,string author,string description,DateTime utcNow)=>
        Check(d with {Name=name.Trim(),Author=author.Trim(),Description=description.Replace("\r\n","\n").Trim(),ModifiedUtc=Later(d,utcNow)});

    internal static ProfileV2Document RenameOperation(ProfileV2Document d,string id,string title,DateTime utcNow)=>
        Check(d with {Operations=d.Operations.Select(o=>o.Id==id?o with {Title=title.Trim()}:o).ToArray(),ModifiedUtc=Later(d,utcNow)});

    /// <summary>Which seed policies the profile's scheme admits (contract «Semillas»).</summary>
    internal static bool CanFix(ProfileV2Document d)=>d.Seed.Scheme!=RngContext.LegacyScheme;

    /// <summary>Sets the profile's seed policy. A fixed master must be canonical for the scheme; per-run never keeps one.</summary>
    internal static ProfileV2Document Seed(ProfileV2Document d,bool fixedSeed,string? master,DateTime utcNow)
    {
        if(fixedSeed&&!CanFix(d))throw new ProfileV2Exception("seed-invalid","Este perfil conserva el flujo de un Global Template convertido: cada ejecución sortea su semilla y no admite una fija.");
        var seed=fixedSeed?new ProfileV2Seed(d.Seed.Scheme,ProfileV2.Fixed,master?.Trim()):new ProfileV2Seed(d.Seed.Scheme,ProfileV2.PerRun);
        return Check(d with {Seed=seed,ModifiedUtc=Later(d,utcNow)});
    }

    /// <summary>A new master within the scheme's range: <c>dr-seed-1</c> UInt64, <c>xy-v1</c> 0..2^31-1.</summary>
    internal static string NewMaster(ProfileV2Document d)=>d.Seed.Scheme==ProfileV2.XySeed?
        RandomNumberGenerator.GetInt32(int.MaxValue).ToString(System.Globalization.CultureInfo.InvariantCulture):
        DrSeed.Format(BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8)));

    /// <summary>True when «Nuevas semillas» turns the recorded seed of the operation into a derived one: its type admits it and its executor does not need the recorded seed (P2.2-H01).</summary>
    private static bool Derives(ProfileV2Operation op,ProfileOperationRegistry registry,ProfileExecutorRegistry executors)=>
        op.Rng.Mode==ProfileOperationRegistry.RngExplicit&&registry.Find(op.Type)?.RngModes.Contains(ProfileOperationRegistry.RngDerived)==true&&!executors.RequiresRecordedSeed(op);

    /// <summary>What <see cref="Regenerate"/> would change: operations that would derive their seed and embedded streams that would draw a new one.</summary>
    internal static (int Operations,int Streams,int Kept) RegenerationScope(ProfileV2Document d,ProfileOperationRegistry? registry=null,ProfileExecutorRegistry? executors=null)
    {
        if(d.Seed.Scheme!=DrSeed.Scheme)return (0,0,0);
        registry??=ProfileOperationRegistry.Default;executors??=ProfileExecutorRegistry.Default;
        int ops=0,kept=0;
        foreach(var op in d.Operations.Where(o=>o.Rng.Mode==ProfileOperationRegistry.RngExplicit))
            if(Derives(op,registry,executors))ops++;else kept++;
        return (ops,d.Streams?.Length??0,kept);
    }

    /// <summary>
    /// «Nuevas semillas, mismas reglas» (contract: regenerating an embedded stream's seed is an explicit P1.5 action). Recorded seeds of
    /// operations whose type derives seeds become <c>derived</c> (from the profile's master); every embedded stream draws a new non-negative
    /// <c>legacy-int32</c> seed. Types that cannot derive keep their recorded seed. Configurations, order and identities are unchanged.
    /// </summary>
    internal static ProfileV2Document Regenerate(ProfileV2Document d,DateTime utcNow,Func<int>? draw=null,ProfileOperationRegistry? registry=null,ProfileExecutorRegistry? executors=null)
    {
        if(d.Seed.Scheme!=DrSeed.Scheme)throw new ProfileV2Exception("seed-invalid","Solo un perfil dr-seed-1 puede regenerar sus semillas: una receta convertida ya sortea la suya en cada ejecución.");
        registry??=ProfileOperationRegistry.Default;executors??=ProfileExecutorRegistry.Default;draw??=()=>RandomNumberGenerator.GetInt32(int.MaxValue);
        var ops=d.Operations.Select(o=>Derives(o,registry,executors)?
            o with {Rng=new(ProfileOperationRegistry.RngDerived)}:o).ToArray();
        var streams=d.Streams?.Select(s=>s with {Seed=s.Seed with {Seed32=draw()}}).ToArray();
        return Check(d with {Operations=ops,Streams=streams,ModifiedUtc=Later(d,utcNow)});
    }

    /// <summary>
    /// Why the operations cannot be removed from the profile, or null. A dependency of a kept operation, part of an embedded stream or part
    /// of a converted recipe's single stream cannot be removed alone; removing every operation leaves nothing to keep.
    /// </summary>
    internal static string? RemovalProblem(ProfileV2Document d,IReadOnlyCollection<string> ids)
    {
        var removed=ids.ToHashSet(StringComparer.Ordinal);
        if(removed.Count==0)return "No hay operaciones marcadas.";
        if(d.Operations.All(o=>removed.Contains(o.Id)))return "Un perfil necesita al menos una operación.";
        if(ProfileV2Legacy.IsLegacyStream(d.Seed))return "Es una receta convertida de un único flujo: quitar una parte cambiaría lo que sortea el resto.";
        foreach(var kept in d.Operations.Where(o=>!removed.Contains(o.Id)))
            if(kept.DependsOn?.FirstOrDefault(removed.Contains) is {} needed)
                return "«"+kept.Title+"» depende de «"+d.Operations.First(o=>o.Id==needed).Title+"».";
        foreach(var op in d.Operations.Where(o=>removed.Contains(o.Id)&&o.Rng.Stream is not null))
            if(d.Operations.FirstOrDefault(o=>o.Rng.Stream==op.Rng.Stream&&!removed.Contains(o.Id)) is {} other)
                return "«"+op.Title+"» comparte un flujo heredado con «"+other.Title+"»: el flujo se quita entero.";
        return null;
    }

    /// <summary>Removes operations, their order and conflict references and unused contents and streams, and declares each removal.</summary>
    internal static ProfileV2Document Remove(ProfileV2Document d,IReadOnlyCollection<string> ids,DateTime utcNow)
    {
        if(RemovalProblem(d,ids) is {} why)throw new ProfileV2Exception("selection-invalid",why);
        var removed=ids.ToHashSet(StringComparer.Ordinal);
        var kept=d.Operations.Where(o=>!removed.Contains(o.Id)).Select(o=>o with {After=o.After.Where(a=>!removed.Contains(a)).ToArray(),
            Conflicts=o.Conflicts.Where(c=>!removed.Contains(c)).ToArray()}).ToArray();
        var used=kept.SelectMany(o=>o.Embedded).ToHashSet(StringComparer.Ordinal);
        var embedded=d.Embedded.Where(p=>used.Contains(p.Key)).ToDictionary(p=>p.Key,p=>p.Value);
        var streams=d.Streams?.Where(s=>kept.Any(o=>o.Rng.Stream==s.Id)).ToArray();
        var omitted=d.Coverage.Omitted.Concat(d.Operations.Where(o=>removed.Contains(o.Id)).Select(o=>new ProfileV2Omission(Clip(o.Title+" ("+o.Type+")"),RemovedReason))).ToArray();
        return Check(d with {Operations=kept,Embedded=embedded,Streams=streams is {Length:>0}?streams:null,Coverage=d.Coverage with {Omitted=omitted},ModifiedUtc=Later(d,utcNow)});
    }

    /// <summary>
    /// The selection after the user ticks or unticks one operation, kept consistent with the profile's declared dependencies: ticking adds
    /// what it depends on; unticking removes what depends on it; an embedded stream (or a converted recipe) moves as one. Returns the new
    /// selection and the titles of the other operations that changed, so the interface can say so.
    /// </summary>
    internal static (HashSet<string> Selection,IReadOnlyList<string> AlsoChanged) Toggle(ProfileV2Document d,IReadOnlySet<string> selection,string id,bool on)
    {
        var result=new HashSet<string>(selection,StringComparer.Ordinal);
        var queue=new Queue<string>();queue.Enqueue(id);
        while(queue.Count>0)
        {
            string current=queue.Dequeue();
            if(on?!result.Add(current):!result.Remove(current))continue;
            var op=d.Operations.First(o=>o.Id==current);
            IEnumerable<string> linked=on?op.DependsOn??[]:d.Operations.Where(o=>o.DependsOn?.Contains(current)==true).Select(o=>o.Id);
            if(ProfileV2Legacy.IsLegacyStream(d.Seed))linked=linked.Concat(d.Operations.Select(o=>o.Id));
            else if(op.Rng.Stream is {} stream)linked=linked.Concat(d.Operations.Where(o=>o.Rng.Stream==stream).Select(o=>o.Id));
            foreach(string next in linked)queue.Enqueue(next);
        }
        var changed=d.Operations.Where(o=>o.Id!=id&&selection.Contains(o.Id)!=result.Contains(o.Id)).Select(o=>o.Title).ToArray();
        return (result,changed);
    }

    private static string Later(ProfileV2Document d,DateTime utcNow)
    {
        string now=ProfileV2.Utc(utcNow);
        return string.CompareOrdinal(now,d.CreatedUtc)<0?d.CreatedUtc:now;
    }
    private static string Clip(string text)=>text.Length<=200?text:text[..199]+"…";
}

/// <summary>A profile application recorded in the project's history (Historial V3), newest first, with whether it can be undone or redone whole.</summary>
internal sealed record ProfileApplicationSummary(string ApplicationId,string ProfileId,DateTimeOffset Time,int Entries,bool Applied,string? Irreversible);

internal static class ProfileApplications
{
    /// <summary>Reads the journal only. An application is «applied» while any of its changes is in force.</summary>
    internal static IReadOnlyList<ProfileApplicationSummary> List(GameProjectSession session,int max=8)
    {
        var entries=session.History.Read().Entries;
        var groups=entries.Where(e=>e.Parameters.ContainsKey(ProjectHistory.ProfileApplicationKey))
            .GroupBy(e=>e.Parameters[ProjectHistory.ProfileApplicationKey],StringComparer.Ordinal)
            .Select(g=>(Id:g.Key,Profile:g.First().Parameters.GetValueOrDefault("ProfileId")??"",Time:g.Max(e=>e.Time),Count:g.Count()))
            .OrderByDescending(g=>g.Time).Take(max).ToArray();
        return groups.Select(g=>
        {
            string? why=ProfileRunner.Irreversible(session,g.Id);
            bool applied=why is null||!why.StartsWith("La aplicación no tiene cambios vigentes",StringComparison.Ordinal);
            return new ProfileApplicationSummary(g.Id,g.Profile,g.Time,g.Count,applied,applied?why:null);
        }).ToArray();
    }
}
