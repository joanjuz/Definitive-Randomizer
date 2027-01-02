using System.Globalization;
using ThreeDS.Progressive.Services;

namespace ThreeDS.Progressive.Models;

/// <summary>An editable record. <see cref="Number"/> is the number shown when it differs from the internal ID (static encounters: index within their section, from 0 as in pk3DS).</summary>
public sealed record RecordEntry(int Id,string Name) {public int? Number {get;init;} public string Display=>$"#{Number??Id:000} · {Name}";}
public sealed record EditorField(string Key,string Label,int Value,int Min,int Max,IReadOnlyList<MoveChoice>? Choices=null,int Scale=1);
public sealed record EditorGroup(string Name,IReadOnlyList<EditorField> Fields,bool Expanded=true);
public sealed class EditorProposal
{
    internal Guid Owner {get;}
    internal IReadOnlyList<FileChange> Files {get;}
    public string Action {get;}
    public int Seed {get;}
    public IReadOnlyList<BatchChange> Changes {get;}
    internal IReadOnlyDictionary<string,string> Parameters {get;}
    internal IReadOnlyList<(string Path,byte[] Fingerprint)> Dependencies {get;}
    internal Services.CapturedOperation? Capture {get;init;}
    internal bool CanApply=>Changes.Count>0||Capture?.Relevant==true;
    /// <summary>Says with the preview what was left out; every line is shown.</summary>
    internal EditorProposal Warned(IReadOnlyCollection<string> notes)
    {
        if(notes.Count==0)return this;var all=(Dictionary<string,string>)Parameters;
        all["Warnings"]=string.Join("\n",notes);all["WarningCount"]=notes.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);all["WarningsShown"]="1";return this;
    }
    internal EditorProposal Captured(Services.CapturedOperation? capture)=>new(Owner,Action,Seed,Files,Changes,Parameters,Dependencies){Capture=capture};
    internal EditorProposal(Guid owner,string action,int seed,IEnumerable<FileChange> files,
        IEnumerable<BatchChange> changes,IReadOnlyDictionary<string,string> parameters,IEnumerable<(string Path,byte[] Fingerprint)>? dependencies=null)
    {Owner=owner;Action=action;Seed=seed;Files=files.ToArray();Changes=changes.ToArray();Parameters=new Dictionary<string,string>(parameters);Dependencies=dependencies?.ToArray()??[];}
}
public interface ITemplateProjectEditor
{
    string TemplateButton {get;}
    string DefaultTemplatePath {get;}
    /// <summary>What the template does, said before choosing it.</summary>
    string TemplateHelp=>"Se conservarán las evoluciones originales y se añadirán o actualizarán las rutas del CSV.";
    EditorProposal PreviewTemplate(string path,IReadOnlyList<int> scope);
}
public interface IOptionTemplateProjectEditor
{
    void ImportOptions(string path);
    void ExportOptions(string path,IReadOnlyDictionary<string,int> options);
    string CaptureOptions(IReadOnlyDictionary<string,int> options);
    void RestoreOptions(string json);
}
public interface IProjectEditor
{
    string Title {get;}
    IReadOnlyList<RecordEntry> Entries {get;}
    IReadOnlyList<EditorGroup> Read(int id);
    void Save(int id,IReadOnlyDictionary<string,int> values);
    IReadOnlyList<EditorGroup> RandomOptions {get;}
    EditorProposal Preview(IReadOnlyDictionary<string,int> options,IReadOnlyList<int> scope);
    void Apply(EditorProposal proposal);
}
internal static class EditorValues
{
    internal static Dictionary<string,int> Flatten(IEnumerable<EditorGroup> groups)=>groups.SelectMany(g=>g.Fields).ToDictionary(f=>f.Key,f=>f.Value);
    internal static void Validate(IEnumerable<EditorGroup> groups,IReadOnlyDictionary<string,int> values)
    {
        foreach(var field in groups.SelectMany(g=>g.Fields))
            if(!values.TryGetValue(field.Key,out int v))
            {
                // Recorded before the project had those species: the generation stays out of the draw.
                if(field.Key is "G8" or "G9"||LaterOptions.Is(field.Key))continue;
                throw new ArgumentException($"{field.Label}: debe estar entre {field.Min} y {field.Max}.");
            }
            else if(v<field.Min||v>field.Max)
                throw new ArgumentException($"{field.Label}: debe estar entre {field.Min} y {field.Max}.");
    }
    internal static IReadOnlyList<BatchChange> Diff(int id,string name,IEnumerable<EditorGroup> before,IEnumerable<EditorGroup> after)
    {
        var old=before.SelectMany(g=>g.Fields).ToDictionary(f=>f.Key);
        return after.SelectMany(g=>g.Fields.Select(f=>(Field:f,Group:g.Name)))
            .Where(p=>old[p.Field.Key].Value!=p.Field.Value)
            .Select(p=>new BatchChange(id,name,p.Group+" · "+p.Field.Label,Label(old[p.Field.Key]),Label(p.Field),p.Field.Key)).ToArray();
    }
    private static string Label(EditorField f)=>f.Choices?.FirstOrDefault(c=>c.Id==f.Value)?.Display??f.Value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Opt-in presentation capability; storage and game-specific rules stay in the provider.</summary>
public interface ITrainerEditorPresentation { bool UsesTrainerLayout {get;} }

public sealed record TrainerRuleIdentity(int Id,string Group,string Name,int Ace);
public interface ITrainerTableMetadata { TrainerRuleIdentity TrainerIdentity(int id); }

/// <summary>Header of a record that is one species (sprite, name, type badges and stat total), as the 3DS Pokémon editor shows it.</summary>
public sealed record RecordSummary(int Species,string Title,string Subtitle,IReadOnlyList<string> Badges,int Total);
public interface IRecordSummary { RecordSummary? Summary(int id,IReadOnlyDictionary<string,int> values); }

/// <summary>Editors with the Level Caps and Trainer Move Rules tables of <c>TrainerRulesWindow</c> (3DS and Nintendo DS).</summary>
public interface ITrainerRuleTableEditor
{
    IReadOnlyList<TrainerRuleTableRow> GetRuleRows();
    void UpdateRuleRows(IReadOnlyList<TrainerRuleTableRow> rows,bool levelCaps);
}

/// <summary>Trainers: the Progressive Move Power table (maximum power of trainer moves by final level).</summary>
public interface ITrainerMovePowerEditor
{
    /// <summary>The option that switches the table on.</summary>
    string MovePowerOption=>ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerLogicHost.MovePowerKey;
    IReadOnlyList<pk3DS.Core.Randomizers.TrainerMovePowerRange> GetMovePowerRanges();
    void SetMovePowerRanges(IReadOnlyList<pk3DS.Core.Randomizers.TrainerMovePowerRange> ranges);
}

public interface IContextualRecordEditor { IReadOnlyList<EditorGroup> ReadContext(int id,IReadOnlyDictionary<string,int> values); }

public interface ITableEditorPresentation { bool UsesRecordTable {get;} }

/// <summary>Evolution editors: the catalog that the method argument refers to (item, move, species or type), or null when it is a number.</summary>
public interface IEvolutionArgumentCatalog { IReadOnlyList<MoveChoice>? ArgumentChoices(int method); string? ArgumentLabel(int method); }

/// <summary>One field pickup as the field items view shows it. Read-only: values come from the editor's current data.</summary>
public sealed record FieldItemInfo(int Id,int Area,bool Hidden,int Item,string ItemName,bool Machine,bool Key);
/// <summary>Field item editors that can describe every pickup (area, visible or hidden, item) for the overview cards.</summary>
public interface IFieldItemPresentation { FieldItemInfo Info(int id); }

/// <summary>Records split into sections (pk3DS tabs, e.g. gifts / static / trades); the list shows one section at a time.</summary>
public interface IRecordSections { IReadOnlyList<string> Sections {get;} string SectionOf(int id); }

public interface IWildEditorPresentation { bool UsesWildLayout {get;} }

public interface IOptionTemplatePresentation { string ImportOptionsLabel {get;} string ExportOptionsLabel {get;} }
