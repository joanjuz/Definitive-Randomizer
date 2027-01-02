using System.Globalization;
using System.IO;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Models;
namespace ThreeDS.Progressive.Services.Switch;

/// <summary>The template creator in Sword and Shield.</summary>
internal sealed class SwitchTemplateGame:CellTemplateGame
{
    private readonly SwordShieldProject _project;
    private readonly Lazy<Dictionary<int,(int Type,int Category)>> _moves;
    private readonly Lazy<string[]> _moveNames,_itemNames,_entryNames;
    private readonly Lazy<(int Id,string Name)[]> _species,_forms,_items;
    internal SwitchTemplateGame(SwordShieldProject project)
    {
        _project=project;
        _moves=new(()=>project.ReadData(SwordShieldDataSection.Moves).Where(c=>c.Field is "Tipo" or "Categoría").GroupBy(c=>c.Entry).ToDictionary(g=>g.Key,g=>(g.First(c=>c.Field=="Tipo").Value,g.First(c=>c.Field=="Categoría").Value)));
        _moveNames=new(()=>[..Enumerable.Range(0,827).Select(i=>Safe(project.MoveName,i))]);_itemNames=new(()=>[..Enumerable.Range(0,1608).Select(i=>Safe(project.ItemName,i))]);_entryNames=new(()=>[..Enumerable.Range(0,2048).Select(i=>i<899?Safe(project.SpeciesName,i):"")]);
        _species=new(()=>[..project.Entries.Where(e=>e.Present&&e.Species>0&&e.Form==0).Select(e=>(e.Species,e.Name)).DistinctBy(e=>e.Species).OrderBy(e=>e.Species)]);
        _forms=new(()=>[..project.Entries.Where(e=>e.Present&&e.Species>0).Select(e=>(e.Index,e.Form==0?e.Name:e.Name+" · forma "+e.Form))]);
        _items=new(()=>[..project.WorldItemIds().Select(i=>(i,ItemNames[i]))]);
    }
    private static string Safe(Func<int,string> name,int id){try{return name(id);}catch(Exception e) when(e is ArgumentException or InvalidDataException or IndexOutOfRangeException or KeyNotFoundException){return "";}}
    protected override int Generation=>8;
    protected override string Game=>_project.Identity.Game;
    protected override string[] MoveNames=>_moveNames.Value;
    protected override string[] ItemNames=>_itemNames.Value;
    protected override string[] Types=>SwitchTemplates.Types;
    protected override string[] EntryNames=>_entryNames.Value;
    protected override IEnumerable<int> MoveIds=>_moves.Value.Keys.Where(m=>m>0).Order();
    protected override IEnumerable<(int Id,string Name)> Species=>_species.Value;
    protected override IEnumerable<(int Id,string Name)> Forms=>_forms.Value;
    protected override bool SavesForms=>true;
    protected override IReadOnlyList<TemplateChoice> Methods=>[..SwordShieldRecordEditor.EvolutionMethods.Where(m=>m.Id>0).Select(m=>new TemplateChoice(m.Id.ToString(CultureInfo.InvariantCulture),m.Name))];
    internal override (int Type,int Category) Move(int id)=>_moves.Value.TryGetValue(id,out var move)?move:throw new InvalidDataException("Movimiento fuera del catálogo de este juego.");
    internal override IReadOnlyList<(int Id,string Name)> Catalogue=>_items.Value;
    protected override IReadOnlyList<(string Key,string Label,bool On)> ItemOptions=>[("Visible","Randomizar visibles",true),("Hidden","Randomizar ocultos",true)];
    protected override IReadOnlyList<TemplateChoice> ShopPlaces()
    {
        var editor=new SwordShieldRecordEditor(_project,SwordShieldDataSection.Shops);var names=editor.Entries.ToDictionary(e=>e.Id,e=>e.Name);
        return [.._project.ReadData(SwordShieldDataSection.Shops).Where(c=>c.Field=="Objeto").Select(c=>new TemplateChoice(c.Key,$"{names.GetValueOrDefault(c.Entry,"Tienda "+c.Entry)} · etapa {c.Slot/10000} · hueco {c.Slot%10000+1} · {ItemNames[c.Value]}"))];
    }
    protected override Outcome Csv(string kind,string path,bool apply)
    {
        if(kind!="Stats")return Through(new SwordShieldRecordEditor(_project,kind=="Moves"?SwordShieldDataSection.Moves:SwordShieldDataSection.Evolutions),path,apply);
        var edits=SwitchTemplates.Stats(_project,path);var preview=_project.PreviewPersonalEdits(edits.Edits.Select(e=>{string[] key=e.Key.Split(':');return new SwitchPersonalEdit(int.Parse(key[0],CultureInfo.InvariantCulture),key[1],e.Value);}).ToArray());
        if(apply&&preview.Changes.Count>0)_project.Apply(preview);
        var names=Forms.ToDictionary(f=>f.Id,f=>f.Name);return new([..preview.Changes.Select(c=>new BatchChange(c.Entry,names.GetValueOrDefault(c.Entry,"#"+c.Entry),c.Field,T(c.Before),T(c.After)))],edits.Notes);
    }
    protected override Outcome Shops(IReadOnlyDictionary<string,int> edits,bool apply)
    {
        var preview=_project.PreviewData(SwordShieldDataSection.Shops,edits.Select(e=>new SwordShieldDataEdit(e.Key,e.Value)).ToArray());
        if(apply&&preview.Result.Changes.Count>0)_project.ApplyData(preview);
        return new([..preview.Result.Changes.Select(c=>new BatchChange(0,c.Location,c.Field,ItemNames[c.Before],ItemNames[c.After]))],[]);
    }
    protected override Outcome Items(IReadOnlyDictionary<string,int> options,IReadOnlyList<int>? pool,uint seed,bool apply)
    {
        bool visible=options.GetValueOrDefault("Visible")==1,hidden=options.GetValueOrDefault("Hidden")==1;if(!visible&&!hidden)throw new ArgumentException("Elige los objetos visibles, los ocultos o los dos.");
        var preview=_project.PreviewGameplay(new SwordShieldGameplayOptions(seed,VisibleItems:visible,HiddenItems:hidden){ItemPool=pool});
        if(apply&&preview.Result.Changes.Count>0)_project.ApplyGameplay(preview);
        return new([..preview.Result.Changes.Select(c=>new BatchChange(0,c.Location,c.Field,c.Before is >0 and <1608?ItemNames[c.Before]:T(c.Before),c.After is >0 and <1608?ItemNames[c.After]:T(c.After)))],[]);
    }
    private static string T(int value)=>value.ToString(CultureInfo.InvariantCulture);
}
