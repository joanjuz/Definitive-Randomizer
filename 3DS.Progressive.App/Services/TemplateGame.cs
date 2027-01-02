using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ThreeDS.Progressive.Models;
namespace ThreeDS.Progressive.Services;

/// <summary>What the template creator needs from the open game: its names and choices, its files and how a template is applied.</summary>
internal abstract class TemplateGame
{
    /// <summary>A checked or applied template: the changes and, apart, what this game cannot take.</summary>
    internal sealed record Outcome(IReadOnlyList<BatchChange> Changes,IReadOnlyList<string> Notes);

    internal abstract IReadOnlyList<TemplateChoice> Kinds {get;}
    internal abstract AuthoredTemplate Create(string kind);
    internal abstract AuthoredTemplate Import(string kind,string path);
    internal virtual bool CanImportProgressive(string kind)=>false;
    internal virtual AuthoredTemplate Progressive(string kind)=>throw new InvalidOperationException("Este juego no tiene un template incluido.");
    internal virtual void Prepare(AuthoredTemplate d){}
    internal abstract void Canonicalize(AuthoredTemplate d);
    internal abstract void Validate(AuthoredTemplate d);
    internal abstract IReadOnlyList<string> Columns(string kind);
    internal abstract string Help(string kind);
    internal abstract IReadOnlyList<TemplateChoice>? Choices(string key,AuthoredTemplate d);
    /// <summary>The items of the catalogue of allowed and forbidden ones.</summary>
    internal abstract IReadOnlyList<(int Id,string Name)> Catalogue {get;}
    /// <summary>Type and category a move has now, with the numbers of the template.</summary>
    internal abstract (int Type,int Category) Move(int id);
    internal virtual IReadOnlyList<TemplateChoice> BattleChoices(int move)=>[];
    /// <summary>What the argument of an evolution method names, or null when it is a number.</summary>
    internal virtual string? ArgumentKey(int method)=>method switch{6 or 8 or 17 or 18 or 19 or 20 or 42=>"Item",21=>"Move",22=>"Source",29=>"Type",_=>null};
    internal abstract Outcome Run(AuthoredTemplate d,int seed,bool apply);
    internal abstract string AppliedNote {get;}

    protected static TemplateChoice[] Named(IEnumerable<string> names,string first="Conservar")=>[new("",first),..names.Select((n,i)=>new TemplateChoice(i.ToString(System.Globalization.CultureInfo.InvariantCulture),$"{i:000} · {n}"))];
    /// <summary>Choices whose number is not their place, or that leave some out.</summary>
    protected static TemplateChoice[] Listed(IEnumerable<(int Id,string Name)> names,string first)=>[new("",first),..names.Select(n=>new TemplateChoice(n.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),$"{n.Id:000} · {n.Name}"))];
    /// <summary>The fields of a move that mean the same in every game.</summary>
    protected static IReadOnlyList<TemplateChoice>? MoveChoices(string key)=>key switch
    {
        "Category"=>Named(["Estado","Físico","Especial"]),"Quality"=>Named(MoveEditorCatalog.QualityNames),"Targeting"=>Named(MoveEditorCatalog.TargetNames),"Inflict"=>Named(MoveEditorCatalog.InflictionNames),
        "UserStat" or "TargetStat" or "Stat1" or "Stat2" or "Stat3"=>Named(MoveEditorCatalog.StatNames),"ZEffect"=>Named(MoveEditorCatalog.ZEffectNames),
        "ClearFlags" or "ClearStatEffects"=>[new("false","No"),new("true","Sí")],_=>null
    };
}

/// <summary>X/Y, Omega Ruby/Alpha Sapphire, Sun/Moon and the Ultra games: the template is stored and recorded as one operation.</summary>
internal sealed class TemplateGame3ds(GameProjectSession project):TemplateGame
{
    internal GameProjectSession Project=>project;
    internal override IReadOnlyList<TemplateChoice> Kinds=>[new("Moves","Movimientos"),new("Evolutions","Evoluciones"),new("Stats","Estadísticas Pokémon"),new("FieldItems","Objetos del mapa"),new("Shops","Tiendas")];
    internal override AuthoredTemplate Create(string kind)=>AuthoredTemplate.Create(project,kind);
    internal override AuthoredTemplate Import(string kind,string path)=>AuthoredTemplate.Import(project,kind,path);
    internal override bool CanImportProgressive(string kind)=>AuthoredTemplate.CanImportProgressive(project,kind);
    internal override AuthoredTemplate Progressive(string kind)=>AuthoredTemplate.Progressive(project,kind);
    internal override void Prepare(AuthoredTemplate d)=>d.PrepareMetadata(project);
    internal override void Canonicalize(AuthoredTemplate d)=>d.CanonicalizeIds(project);
    internal override void Validate(AuthoredTemplate d)=>d.ValidateShape(project);
    internal override IReadOnlyList<string> Columns(string kind)=>AuthoredTemplate.Columns(kind,project.Generation);
    internal override IReadOnlyList<(int,string)> Catalogue=>[..Enumerable.Range(1,project.ItemNames.Count-1).Select(i=>(i,project.ItemNames[i]))];
    internal override (int,int) Move(int id)
    {
        if(id<1||id>=project.GameConfiguration.Moves.Length)throw new InvalidDataException("Movimiento fuera del catálogo de este juego.");
        var move=project.GameConfiguration.Moves[id];return (move.Type,move.Category);
    }
    internal override IReadOnlyList<TemplateChoice> BattleChoices(int move)=>BattlePatchCatalogue.For(project,move);
    internal override string Help(string kind)=>kind switch
    {
        "Moves"=>"Añade movimientos y elige sus cambios. Las casillas vacías conservan el valor del juego; el tipo y la categoría se completan al elegir el movimiento. BattlePatch empieza en None: pasa el cursor para ver su función. Las descripciones se aplican al banco de español. Usar guarda una copia y registra el template para Global/Batch, después de randomizar.",
        "Evolutions"=>"Cada fila añade o actualiza una ruta de evolución. Elige origen, destino, método, nivel y argumento. El argumento puede ser un objeto o un valor del método; las otras rutas se conservan.",
        "Stats"=>"Elige una especie o forma y escribe solo las estadísticas que quieres modificar (1–255). Las casillas vacías conservan sus valores.",
        "FieldItems"=>"Configura las opciones y el catálogo de objetos en la segunda pestaña. Si hay permitidos, forman el catálogo de reemplazo; los prohibidos nunca se eligen. Importar Progressive muestra el catálogo del motor para personalizarlo. Usar randomiza los recogibles; Batch utiliza la semilla de cada ROM.",
        _=>"Añade un objeto y elige desde qué avance de la historia se vende. Se añade una ranura en esa tienda y en las etapas posteriores; se conserva todo el inventario existente, las tiendas especiales y BP. Si el objeto ya está disponible, no se duplica."
    };
    internal override IReadOnlyList<TemplateChoice>? Choices(string key,AuthoredTemplate d)=>key switch
    {
        "Move"=>[..Named(project.MoveNames.Take(project.GameConfiguration.Moves.Length),"Elegir movimiento…").Where(c=>c.Value!="0")],
        "Source" or "Target" or "Entry"=>Listed(project.Entries.Where(e=>key=="Entry"||e.Index<=project.GameConfiguration.MaxSpeciesID).Select(e=>(e.Index,e.Name)),"Elegir Pokémon…"),
        "Type"=>Named(project.Types),
        "Item"=>[..Named(project.ItemNames,"Elegir objeto…").Where(c=>c.Value!="0")],
        "Method"=>EvolutionMethods(),"Stage"=>d.ShopLabels,_=>MoveChoices(key)
    };
    private TemplateChoice[] EvolutionMethods()
    {
        var service=new GameEvolutionService(project);var field=service.Read(service.Entries[0].Id).SelectMany(g=>g.Fields).First(f=>f.Key=="E0.Method");return field.Choices?.Select(c=>new TemplateChoice(c.Id.ToString(),c.Display)).ToArray()??[];
    }
    internal override Outcome Run(AuthoredTemplate d,int seed,bool apply)
    {
        if(!apply){d.Run(project,seed,true);return new(d.LastChanges,[]);}
        var payload=AuthoredTemplate.Store(project,d);payload["Seed"]=seed;using var block=HistoryBlock.Authored(d,seed);d.Run(project,seed,false,payload);project.History.RecordTemplateUse(payload);return new(d.LastChanges,[]);
    }
    internal override string AppliedNote=>"Global Template incluirá el archivo y Batch lo reproducirá al final.";
}

/// <summary>
/// Games whose templates only say which values to write (DS, Brilliant Diamond, Shining Pearl, Sword and Shield). A template is applied as
/// the editors would do it, so the history, the recipes and the profiles keep it without another kind of operation.
/// </summary>
internal abstract class CellTemplateGame:TemplateGame
{
    /// <summary>Shops of these games keep their size: a row says what an existing place sells.</summary>
    private const string Slots="Slots";
    protected abstract int Generation {get;}
    protected abstract string Game {get;}
    protected abstract string[] MoveNames {get;}
    protected abstract string[] ItemNames {get;}
    /// <summary>The types with the numbers every template uses.</summary>
    protected abstract string[] Types {get;}
    /// <summary>Names by the number of a species or, in the table of stats, of a form.</summary>
    protected abstract string[] EntryNames {get;}
    protected abstract IEnumerable<int> MoveIds {get;}
    protected abstract IEnumerable<(int Id,string Name)> Species {get;}
    protected virtual IEnumerable<(int Id,string Name)> Forms=>Species;
    protected abstract IReadOnlyList<TemplateChoice> Methods {get;}
    protected abstract IReadOnlyList<TemplateChoice> ShopPlaces();
    protected abstract IReadOnlyList<(string Key,string Label,bool On)> ItemOptions {get;}
    protected abstract Outcome Csv(string kind,string path,bool apply);
    protected abstract Outcome Shops(IReadOnlyDictionary<string,int> edits,bool apply);
    protected abstract Outcome Items(IReadOnlyDictionary<string,int> options,IReadOnlyList<int>? pool,uint seed,bool apply);

    private static readonly string[] Gen4Moves=["Move","Type","Category","Power","Accuracy","PP","Priority","Effect","InflictChance","Targeting","ClearFlags","SetFlags","UnsetFlags"];
    internal override IReadOnlyList<TemplateChoice> Kinds=>[new("Moves","Movimientos"),new("Evolutions","Evoluciones"),new("Stats","Estadísticas Pokémon"),new("FieldItems","Objetos del mapa"),new("Shops","Tiendas")];
    internal override IReadOnlyList<string> Columns(string kind)=>kind switch
    {
        "Moves"=>Generation==4?Gen4Moves:[..AuthoredTemplate.Columns(kind,Generation).Where(c=>c is not ("BattlePatch" or "InGameDescription"))],
        "Evolutions"=>SavesForms?["Source","Target","Method","Level","Argument","Form"]:["Source","Target","Method","Level","Argument"],
        "Shops"=>["Place","Item"],_=>AuthoredTemplate.Columns(kind,Generation)
    };
    protected virtual bool SavesForms=>false;
    internal override string Help(string kind)=>kind switch
    {
        "Moves"=>"Añade movimientos y elige sus cambios. Las casillas vacías conservan el valor del juego; el tipo y la categoría se completan al elegir el movimiento. También puedes importar un CSV hecho para 3DS: lo que este juego no tiene se deja fuera y se avisa.",
        "Evolutions"=>"Cada fila añade o actualiza una ruta de evolución. Elige origen, destino, método, nivel y argumento. El argumento puede ser un objeto o un valor del método; las otras rutas se conservan.",
        "Stats"=>"Elige un Pokémon y escribe solo las estadísticas que quieres modificar (1–255). Las casillas vacías conservan sus valores.",
        "FieldItems"=>"Marca en el catálogo qué objetos pueden salir al randomizar los recogibles. Si hay permitidos, solo salen esos; los prohibidos nunca se eligen. El historial guarda las reglas y la semilla, así que un perfil las repite y Batch hace un reparto nuevo en cada copia.",
        _=>"Elige un hueco de una tienda y qué vende. Las tiendas de este juego tienen un tamaño fijo: se cambia lo que vende cada hueco, no se añaden huecos nuevos."
    };
    internal override IReadOnlyList<TemplateChoice>? Choices(string key,AuthoredTemplate d)=>key switch
    {
        "Move"=>Listed(MoveIds.Select(m=>(m,MoveNames[m])),"Elegir movimiento…"),
        "Source" or "Target"=>Listed(Species,"Elegir Pokémon…"),"Entry"=>Listed(Forms,"Elegir Pokémon…"),"Type"=>Named(Types),
        "Item"=>Listed(ItemNames.Select((n,i)=>(i,n)).Where(p=>p.i>0&&p.n.Length>0),"Elegir objeto…"),"Method"=>Methods,"Place"=>[new("","Elegir hueco…"),..ShopPlaces()],_=>MoveChoices(key)
    };
    internal override AuthoredTemplate Create(string kind)
    {
        var d=new AuthoredTemplate{Kind=kind,Generation=Generation,Game=Game,ShopMode=kind=="Shops"?Slots:"Replace"};
        if(kind=="FieldItems")d.Options=ItemOptions.ToDictionary(o=>o.Key,o=>o.On?1:0);
        return d;
    }
    internal override void Prepare(AuthoredTemplate d){if(d.Kind=="FieldItems")d.OptionLabels=ItemOptions.ToDictionary(o=>o.Key,o=>o.Label);}
    internal override void Canonicalize(AuthoredTemplate d)=>d.RequireNumericIds();
    internal override void Validate(AuthoredTemplate d)
    {
        if(d.Rows is null||d.Options is null||d.BannedItems is null||d.AllowedItems is null)throw new InvalidDataException("Template incompleto.");
        if(d.Format!="DefinitiveRandomizer.TemplateStudio.v1"||!AuthoredTemplate.Kinds.Contains(d.Kind)||d.Generation!=Generation||d.Kind=="Shops"&&d.ShopMode!=Slots)throw new InvalidDataException("Template incompatible con el juego abierto.");
        if(d.Rows.Count>10000||d.Options.Count>100)throw new InvalidDataException("Template demasiado grande.");
        // A CSV of 3DS may bring columns that are not shown here: they are said when the template is checked.
        var fields=Columns(d.Kind).Concat(d.Kind=="Shops"?[]:AuthoredTemplate.Columns(d.Kind,7)).ToHashSet();
        if(d.Rows.Any(row=>row.Keys.Any(k=>!fields.Contains(k))||row.Values.Any(v=>v is null||v.Length>16000)))throw new InvalidDataException("Campo desconocido o texto demasiado largo.");
        if(d.Kind=="FieldItems"?d.Rows.Count>0:d.Rows.Count==0)throw new InvalidDataException(d.Kind=="FieldItems"?"Objetos del mapa usa el catálogo y sus opciones.":"Añade al menos una fila.");
        if(d.Kind!="FieldItems")return;
        var known=Catalogue.Select(i=>i.Id).ToHashSet();
        if(d.BannedItems.Concat(d.AllowedItems).Any(i=>!known.Contains(i))||d.BannedItems.Intersect(d.AllowedItems).Any())throw new InvalidDataException("El catálogo tiene objetos que este juego no puede repartir, o que están permitidos y prohibidos a la vez.");
        if(d.Options.Any(o=>o.Value is not (0 or 1)||!ItemOptions.Any(k=>k.Key==o.Key)))throw new InvalidDataException("Opciones de objetos desconocidas para este juego.");
    }
    internal override AuthoredTemplate Import(string kind,string path)
    {
        if(new FileInfo(path).Length>8*1024*1024)throw new InvalidDataException("El template supera 8 MiB.");
        string text=File.ReadAllText(path);var d=Create(kind);
        if(text.TrimStart().StartsWith('{'))
        {
            var node=JsonNode.Parse(text)!.AsObject();var read=node.Deserialize<AuthoredTemplate>()??throw new InvalidDataException("Template vacío.");
            if(kind=="FieldItems"&&node["Format"]?.GetValue<string>()=="DefinitiveRandomizer.FieldItems.v1")
            {
                if(read.Generation!=Generation)throw new InvalidDataException("Este catálogo es de otra generación: los números de sus objetos no son los mismos.");
                read.Format=d.Format;read.Kind=kind;
            }
            else if(read.Kind!=kind)throw new InvalidDataException("Elige el mismo tipo que el archivo a importar.");
            // The numbers of moves, species and items of a table are shared by every game; those of a shop or a catalogue are not.
            if(kind is "Moves" or "Evolutions" or "Stats")read.Generation=Generation;
            read.Game=Game;Canonicalize(read);Validate(read);return read;
        }
        if(kind=="Moves")d.SetMoveRows(MoveTemplates.LoadMovePatches(path,MoveNames),AuthoredTemplate.Columns(kind,5),7,Types);
        else if(kind=="Evolutions")foreach(var e in EvolutionTemplates.Load(path,EntryNames,ItemNames,8))d.Rows.Add(new(){["Source"]=T(e.Source),["Target"]=T(e.Target),["Method"]=T(e.Method),["Level"]=T(e.Level),["Argument"]=T(e.Argument),["Form"]=e.Form>0?T(e.Form):""});
        else if(kind=="Stats")foreach(var s in PokemonStatTemplates.Load(path,EntryNames))d.Rows.Add(new(){["Entry"]=T(s.Entry),["HP"]=T(s.HP),["ATK"]=T(s.ATK),["DEF"]=T(s.DEF),["SPA"]=T(s.SPA),["SPD"]=T(s.SPD),["SPE"]=T(s.SPE)});
        else throw new InvalidDataException("Este tipo de template se importa como JSON.");
        Validate(d);return d;
        static string T(int? value)=>value?.ToString(System.Globalization.CultureInfo.InvariantCulture)??"";
    }
    internal override Outcome Run(AuthoredTemplate d,int seed,bool apply)
    {
        Validate(d);
        if(d.Kind=="Shops")
        {
            var places=ShopPlaces().Select(p=>p.Value).ToHashSet();var edits=new Dictionary<string,int>();
            foreach(var row in d.Rows)
            {
                string place=row.GetValueOrDefault("Place","");int item=AuthoredTemplate.Number(row,"Item");
                if(!places.Contains(place)||item<1||item>=ItemNames.Length||ItemNames[item].Length==0)throw new InvalidDataException("Cada fila necesita un hueco y un objeto de este juego.");
                if(!edits.TryAdd(place,item))throw new InvalidDataException("Hay dos filas para el mismo hueco de una tienda.");
            }
            return Shops(edits,apply);
        }
        if(d.Kind=="FieldItems")
        {
            var pool=d.AllowedItems.Length==0&&d.BannedItems.Length==0?null:(d.AllowedItems.Length>0?d.AllowedItems:Catalogue.Select(i=>i.Id)).Except(d.BannedItems).Order().ToArray();
            return Items(d.Options,pool,(uint)seed,apply);
        }
        string temp=Path.Combine(Path.GetTempPath(),"definitive-template-"+Guid.NewGuid().ToString("N")+".csv");
        try{File.WriteAllText(temp,d.Csv(Columns(d.Kind).Union(d.Rows.SelectMany(r=>r.Keys))),new UTF8Encoding(false));return Csv(d.Kind,temp,apply);}
        finally{File.Delete(temp);}
    }
    /// <summary>The template as the editor of its section would apply it.</summary>
    protected static Outcome Through(IProjectEditor editor,string path,bool apply)
    {
        var proposal=((ITemplateProjectEditor)editor).PreviewTemplate(path,editor.Entries.Select(e=>e.Id).ToArray());
        if(apply&&proposal.Changes.Count>0)editor.Apply(proposal);
        return new(proposal.Changes,proposal.Parameters.GetValueOrDefault("Warnings","").Split('\n',StringSplitOptions.RemoveEmptyEntries));
    }
    internal override string AppliedNote=>"El historial lo guarda, y un perfil o una receta lo repiten.";
}
