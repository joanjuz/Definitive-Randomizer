using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using pk3DS.Core.Randomizers;

namespace ThreeDS.Progressive.Services.RomAnalysis;

/// <summary>
/// Turns an analysis into a Profile V2. The faithful one repeats the exact values over a clean game, as many times as wanted; the other
/// keeps what characterizes the ROM and draws again, with new seeds, what was random in it. Neither carries texts, graphics, code or files of the ROM.
/// </summary>
internal static class AnalysisProfile
{
    internal const string Source="rom-analysis";
    private static string App=>typeof(AnalysisProfile).Assembly.GetName().Version?.ToString()??"0";

    /// <summary>A profile that leaves a clean game with the values of the ROM in the chosen tables (all of them by default).</summary>
    internal static ProfileV2Document Faithful(RomAnalysisReport report,string name,DateTime utcNow,IReadOnlyCollection<string>? tables=null)
    {
        var chosen=report.Tables.Where(t=>t.Records>0&&(tables is null||tables.Contains(t.Table.Key))).ToArray();
        if(chosen.Length==0)throw new InvalidOperationException("No hay valores que copiar: la ROM no cambia ninguna de las tablas elegidas.");
        return Document(report,name,utcNow,"Repite los valores exactos de una ROM de "+report.GameName+" sobre un juego limpio.",Values(chosen,null,report.Expanded));
    }
    /// <summary>
    /// A profile that rebuilds the design of the ROM: first its values in every table that is kept or drawn, then a new draw of the tables
    /// chosen to be drawn. The editors run once on a private copy of the clean game to describe their own operations.
    /// </summary>
    internal static ProfileV2Document Structure(RomAnalysisReport report,GameProjectSession clean,IReadOnlyCollection<TableTraits> traits,IReadOnlyDictionary<string,TraitChoice> choices,string name,DateTime utcNow,
        Action<string>? progress=null,CancellationToken token=default)
    {
        TraitChoice Choice(TableTraits t)=>choices.TryGetValue(t.Table,out var c)?c:t.Default;
        var run=traits.Where(t=>t.Rule is not null&&Choice(t)==TraitChoice.Randomize).ToArray();
        var used=traits.Where(t=>Choice(t)!=TraitChoice.Omit).Select(t=>t.Table).ToHashSet();
        var tables=report.Tables.Where(t=>t.Records>0&&used.Contains(t.Table.Key)).Select(t=>run.FirstOrDefault(r=>r.Table==t.Table.Key)?.Rule!.Fresh is {} fresh?Without(t,fresh):t).Where(t=>t.Records>0).ToArray();
        if(used.Count==0)throw new InvalidOperationException("Elige al menos un apartado.");
        if(run.Length==0)return Document(report,name,utcNow,"Repite el diseño de una ROM de "+report.GameName+" sobre un juego limpio.",Values(tables,null,report.Expanded));
        progress?.Invoke("Preparando una copia temporal…");
        using var stage=new AnalysisStage(clean);
        foreach(var table in tables)stage.Apply(table.Table,table.Changes);
        foreach(var part in run)
        {
            token.ThrowIfCancellationRequested();progress?.Invoke("Sorteando: "+part.Rule!.Title);
            try{part.Rule!.Run(stage.Session(),OperationSeeds.NewOperation());}
            catch(Exception e)when(e is InvalidDataException or ArgumentException or InvalidOperationException or NotSupportedException or IOException)
            {throw new InvalidOperationException("«"+part.Rule!.Title+"» no se puede volver a sortear: "+e.Message,e);}
        }
        string description="Conserva el diseño de una ROM de "+report.GameName+" y vuelve a sortear su parte aleatoria en cada aplicación.";
        var made=ProfileV2FromHistory.FromProject(stage.Session().History,new(utcNow,name,Description:description)).Document;
        if(made.Coverage.Omitted.Length>0)throw new InvalidOperationException("Alguna regla no se pudo describir en el perfil: "+string.Join("; ",made.Coverage.Omitted.Select(o=>o.Reason)));
        made=ProfileEditing.Regenerate(made with {Seed=new(DrSeed.Scheme,ProfileV2.PerRun),Verifications=[]},utcNow);
        // The Gen7 drafts would repeat the draw made here to describe them: they draw in each run instead.
        made=made with {Operations=made.Operations.Select(o=>ProfileSecondaryExecutor.Fresh(o)??o).ToArray()};
        made=made with {Target=made.Target with {Games=CleanReference.GamesOf(CleanReference.FamilyOf(clean)!)}};
        if(tables.Length==0)return ProfileEditing.Check(made);
        var values=Values(tables,made.Embedded,report.Expanded);
        return ProfileEditing.Check(made with {Operations=[..values.Operations,..made.Operations],Embedded=values.Embedded,Provenance=new(Source)});
    }
    private static AnalysisTableResult Without(AnalysisTableResult t,Func<AnalysisTableResult,int,string,bool> fresh)
    {
        var changes=new AnalysisValues();
        foreach(var (id,fields) in t.Changes.Records)
        {
            var kept=new SortedDictionary<string,string>(fields.Where(f=>!fresh(t,id,f.Key)).ToDictionary(),StringComparer.Ordinal);
            if(kept.Count>0)changes.Records[id]=kept;
        }
        return t with {Changes=changes};
    }
    private static (ProfileV2Operation[] Operations,Dictionary<string,ProfileV2Content> Embedded) Values(IEnumerable<AnalysisTableResult> tables,IReadOnlyDictionary<string,ProfileV2Content>? with,bool expanded)
    {
        var embedded=new Dictionary<string,ProfileV2Content>(with??new Dictionary<string,ProfileV2Content>(),StringComparer.Ordinal);var operations=new List<ProfileV2Operation>();var type=OperationTypeRegistry.Get("analysis.values");
        foreach(var table in tables)
        {
            string content=table.Changes.Text(),sha=ProjectHistory.Hash(Encoding.UTF8.GetBytes(content));
            embedded[sha]=new("text/plain",content);
            JsonObject config=ProfileAnalysisValuesExecutor.Config(table.Table,table.Clean,table.Changes);
            operations.Add(new(Guid.NewGuid().ToString("D"),type.Id,type.Algorithm,"Valores · "+table.Table.Title,config,new(ProfileOperationRegistry.RngNone),[sha],expanded?[GameProjectSession.ExpandedSpeciesCapability]:[],[],[],[],new("complete",[]),new("exact"),""));
        }
        return (operations.ToArray(),embedded);
    }
    private static ProfileV2Document Document(RomAnalysisReport report,string name,DateTime utcNow,string description,(ProfileV2Operation[] Operations,Dictionary<string,ProfileV2Content> Embedded) values)
    {
        if(string.IsNullOrWhiteSpace(name))throw new InvalidOperationException("Escribe un nombre para el perfil.");
        string now=ProfileV2.Utc(utcNow);
        return ProfileEditing.Check(new(ProfileV2.Format,ProfileV2.Version,Guid.NewGuid().ToString("D"),name.Trim(),"",description,now,now,new("Definitive Randomizer",App),
            new("3ds",report.Family,ProfileV2.Platforms["3ds"][report.Family].Generation,CleanReference.GamesOf(report.Family)),new(App,[]),new(DrSeed.Scheme,ProfileV2.PerRun),values.Operations,values.Embedded,new("complete",[]),new("none"),new(Source),[],new("","","")));
    }
}
