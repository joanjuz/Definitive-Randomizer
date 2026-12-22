using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using ThreeDS.Progressive.Services.RomAnalysis;

namespace ThreeDS.Progressive.Services;

/// <summary>Executors of the ROM analysis.</summary>
internal static class Profile3dsAnalysis
{
    internal static readonly string[] Types=["analysis.values"];
    internal static ProfileOperationExecutor[] All()=>[new ProfileAnalysisValuesExecutor()];
}

/// <summary>
/// <c>analysis.values</c>: the changed values of one table of an analysed ROM. It runs only over the table it was compared with
/// (<c>BaseSha256</c>, over the decoded values) and writes through the editor of that table; it draws nothing.
/// </summary>
internal sealed class ProfileAnalysisValuesExecutor:ProfileSecondaryExecutor
{
    internal override IReadOnlyCollection<string> Types=>Profile3dsAnalysis.Types;
    private static AnalysisTable Table(ProfileV2Operation op)=>AnalysisTable.Find(Str(op.Config["Table"]))!;
    internal static JsonObject Config(AnalysisTable table,AnalysisValues clean,AnalysisValues changes)=>new()
    {
        ["Table"]=table.Key,["Records"]=changes.Records.Count,["Values"]=changes.Fields,["BaseSha256"]=clean.Sha256(),["ValuesSha256"]=changes.Sha256(),
    };
    protected override string? Validate(ProfileV2Operation op)=>
        new ProfileConfigCheck(op.Config).Value("Table",n=>n is JsonValue v&&v.TryGetValue(out string? key)&&AnalysisTable.Find(key) is not null,"debe ser una tabla del análisis")
            .Number("Records",1,ushort.MaxValue).Number("Values",1,int.MaxValue).Value("BaseSha256",Profile3dsTemplates.Hex,"debe ser un SHA-256").Sha("ValuesSha256",op.Embedded).Problem()??
        (op.Embedded.Length==1?null:"Lleva los valores de su tabla incorporados, y solo esos.");
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>Table(op).Files(session);

    private static AnalysisValues Values(ProfileV2Operation op,byte[] content)
    {
        var values=AnalysisValues.Parse(new UTF8Encoding(false,true).GetString(content));
        if(values.Records.Count!=Int(op.Config["Records"])||values.Fields!=Int(op.Config["Values"]))throw new InvalidDataException("Los valores incorporados no son los que declara la operación.");
        return values;
    }
    protected override string? Incompatible(ProfileV2Document d,ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        var table=Table(op);
        if(CleanReference.FamilyOf(session) is null||!AnalysisTable.For(session).Contains(table))return "«"+table.Title+"» de una ROM analizada no se puede aplicar a este juego.";
        _=Values(op,ProfileV2Legacy.Bytes(d.Embedded[Str(op.Config["ValuesSha256"])]));
        return table.Read(session).Sha256()==Str(op.Config["BaseSha256"])?null:
            NotClean(table);
    }
    private static string NotClean(AnalysisTable table)=>"«"+table.Title+"» no es la tabla limpia con la que se comparó la ROM: aplica este perfil sobre un proyecto limpio del mismo juego.";
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;var table=Table(op);var edits=Values(op,context.Content(Str(op.Config["ValuesSha256"])));
        // Checked again on the copy: an earlier operation, or a project changed since it was opened, may have edited the table.
        if(table.Read(staged).Sha256()!=Str(op.Config["BaseSha256"]))throw new InvalidDataException(NotClean(table));
        using var mode=CroPreventiveIntegrity.Use(CroIntegrityMode.Preventive);
        foreach(var file in table.Prepare(staged,edits))if(file.Changed)Put(context,file.Path,file.Proposed());
        return new(){Reads=table.Files(staged).Where(File.Exists).Select(p=>(context.Stage.NameOf(Path.GetRelativePath(context.Stage.Root,p)),ProjectHistory.Hash(File.ReadAllBytes(Path.Combine(context.Session.ProjectRoot,Path.GetRelativePath(context.Stage.Root,p)))))).ToArray()};
    }
}
