using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services.RomAnalysis;

/// <summary>The values of one table as its editor reads them: record → field → value. Numbers and flags only, never names or texts.</summary>
internal sealed class AnalysisValues
{
    internal SortedDictionary<int,SortedDictionary<string,string>> Records {get;}=[];
    internal Dictionary<int,string> Unreadable {get;}=[];
    internal int Fields=>Records.Values.Sum(r=>r.Count);

    /// <summary>One line per record: <c>id⇥field=value⇥field=value</c>. The canonical form of a table and the content of a profile.</summary>
    internal string Text()
    {
        var b=new StringBuilder();
        foreach(var (id,fields) in Records)
        {
            if(fields.Count==0)continue;
            b.Append(id.ToString(CultureInfo.InvariantCulture));
            foreach(var (key,value) in fields)b.Append('\t').Append(key).Append('=').Append(value);
            b.Append('\n');
        }
        return b.ToString();
    }
    internal string Sha256()=>ProjectHistory.Hash(Encoding.UTF8.GetBytes(Text()));
    /// <summary>Strict reader of <see cref="Text"/>: anything that is not its canonical form is refused.</summary>
    internal static AnalysisValues Parse(string text)
    {
        var values=new AnalysisValues();
        foreach(string line in text.Split('\n',StringSplitOptions.RemoveEmptyEntries))
        {
            string[] cells=line.Split('\t');
            if(cells.Length<2||!int.TryParse(cells[0],NumberStyles.None,CultureInfo.InvariantCulture,out int id))throw new InvalidDataException("Los valores de la ROM no tienen el formato esperado.");
            var fields=new SortedDictionary<string,string>(StringComparer.Ordinal);
            foreach(string cell in cells.Skip(1))
            {
                int at=cell.IndexOf('=');
                if(at<1||!fields.TryAdd(cell[..at],cell[(at+1)..]))throw new InvalidDataException("Los valores de la ROM repiten un campo o no lo nombran.");
            }
            if(!values.Records.TryAdd(id,fields))throw new InvalidDataException("Los valores de la ROM repiten el registro "+id+".");
        }
        if(values.Text()!=text)throw new InvalidDataException("Los valores de la ROM no están en su forma canónica.");
        return values;
    }
}

/// <summary>
/// One table the analysis understands: how to read it whole and which files leave it with given values. The editors do both; there is no
/// second reader or writer of a format.
/// </summary>
internal abstract class AnalysisTable(string key,string title)
{
    internal string Key=>key;
    internal string Title=>title;
    internal abstract AnalysisValues Read(GameProjectSession session);
    /// <summary>The files with the named fields replaced. It writes nothing; a value the editor does not accept is refused.</summary>
    internal abstract IReadOnlyList<FileChange> Prepare(GameProjectSession session,AnalysisValues edits);
    /// <summary>Every file <see cref="Prepare"/> may return.</summary>
    internal abstract IEnumerable<string> Files(GameProjectSession session);
    internal virtual string NameOf(GameProjectSession session,int id)=>"#"+id;
    /// <summary>Drops from <paramref name="changes"/> what the record does not use (a team slot past its count).</summary>
    internal virtual void Trim(int id,SortedDictionary<string,string> target,SortedDictionary<string,string> changes){}

    protected static string Table(GameProjectSession s,string name)=>Path.Combine(s.GameConfiguration.RomFS,s.GameConfiguration.GetGARCFileName(name));
    protected static IEnumerable<string> Code(GameProjectSession s)=>HistoryCapture.Code(s.GameConfiguration).Select(f=>f.Path);
    protected static string Rom(GameProjectSession s,string name)=>Path.Combine(s.GameConfiguration.RomFS,name);
    protected static SortedDictionary<string,string> Strings(IEnumerable<KeyValuePair<string,int>> fields)=>
        new(fields.ToDictionary(p=>p.Key,p=>p.Value.ToString(CultureInfo.InvariantCulture)),StringComparer.Ordinal);
    protected static Dictionary<string,int> Numbers(SortedDictionary<string,string> fields)=>fields.ToDictionary(p=>p.Key,p=>Number(p.Key,p.Value));
    protected static int Number(string field,string value)=>int.TryParse(value,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out int n)?n:
        throw new InvalidDataException("«"+field+"» no es un número entero.");
    protected static IReadOnlyDictionary<int,IReadOnlyDictionary<string,int>> Numbers(AnalysisValues edits)=>
        edits.Records.ToDictionary(p=>p.Key,p=>(IReadOnlyDictionary<string,int>)Numbers(p.Value));

    /// <summary>The records of an editor whose list positions depend on the content, found again by where they are stored.</summary>
    protected static IReadOnlyDictionary<int,IReadOnlyDictionary<string,int>> Placed(IProjectEditor editor,Func<IProjectEditor,int,int>? place,IReadOnlyDictionary<int,IReadOnlyDictionary<string,int>> edits)
    {
        if(place is null)return edits;
        var ids=editor.Entries.ToDictionary(e=>place(editor,e.Id),e=>e.Id);
        return edits.ToDictionary(p=>ids.TryGetValue(p.Key,out int id)?id:throw new InvalidDataException("La base no tiene el registro "+p.Key+"."),p=>p.Value);
    }
    /// <summary>The tables of the Gen6 games, in the order a profile applies them. <see cref="For"/>: the ones a game has.</summary>
    internal static readonly IReadOnlyList<AnalysisTable> All=
    [
        new JsonTable("moves","Movimientos",moves:true),
        new JsonTable("pokemon","Pokémon: estadísticas, tipos y habilidades",moves:false),
        new ArchiveTable("evolutions","Evoluciones",["evolution"],s=>new GameEvolutionService(s)),
        new ArchiveTable("megas","Megaevoluciones",["megaevo"],s=>new GameMegaEvolutionService(s)),
        new LearnsetTable(),
        new ArchiveTable("egg-moves","Movimientos huevo",["eggmove"],s=>new GameEggMoveService(s)),
        new ArchiveTable("items","Datos de objetos",["item"],s=>new GameItemService(s)),
        new SingleTable("machines","MT y MO",s=>new GameMachine6Service(s),(e,v)=>((GameMachine6Service)e).PrepareValues(v),s=>[..Code(s),Table(s,"gametext")]),
        new RecordTable("tutors","Tutores: movimientos y precios",s=>new GameTutor6Service(s),(e,v)=>((GameTutor6Service)e).PrepareValues(v),Code),
        new ArchiveTable("encounters","Pokémon salvajes",["encdata"],s=>new GameEncounterService(s),(e,id)=>((GameEncounterService)e).FileOf(id)),
        new RecordTable("statics","Estáticos, regalos e iniciales",s=>new GameStaticEncounter6Service(s),(e,v)=>{using var mode=CroPreventiveIntegrity.Use(CroIntegrityMode.Preventive);return((GameStaticEncounter6Service)e).PrepareValues(v);},
            s=>[Rom(s,"DllField.cro"),Rom(s,"DllPoke3Select.cro"),CroPreventiveIntegrity.CrrPath(s.GameConfiguration.RomFS)]),
        new SingleTable("trades","Intercambios",s=>new GameTrade6Service(s),(e,v)=>((GameTrade6Service)e).PrepareValues(v),Code),
        new ArchiveTable("trainers","Entrenadores",["trdata","trpoke"],s=>new GameTrainerService(s)),
        new ShopTable(),
        new RecordTable("field-items","Objetos del suelo",s=>new GameFieldItems6Service(s),(e,v)=>((GameFieldItems6Service)e).Prepare(v.ToDictionary(p=>p.Key,p=>p.Value["Item"]),"Valores de una ROM",0).Files,
            s=>[Rom(s,GameFieldItems6Service.ScriptsReference(s.GameConfiguration).Reference),..Code(s),Table(s,"item")],(e,id)=>{var (file,offset)=((GameFieldItems6Service)e).PlaceOf(id);return checked((file+1)*1_000_000+offset);}),
        new PickupTable(),
        new TypeChartTable(),
    ];
    internal static IReadOnlyList<AnalysisTable> For(GameProjectSession s)=>All.Where(t=>t.Key!="tutors"||s.GameConfiguration.ORAS).ToArray();
    internal static AnalysisTable? Find(string? key)=>All.FirstOrDefault(t=>t.Key==key);

    // ---- one class per shape of editor ---------------------------------------------------------------------------------------

    private sealed class ArchiveTable(string key,string title,string[] archives,Func<GameProjectSession,ArchiveProjectEditor> open,Func<IProjectEditor,int,int>? place=null):AnalysisTable(key,title)
    {
        internal override AnalysisValues Read(GameProjectSession s)
        {
            var values=new AnalysisValues();
            var editor=open(s);var all=editor.ReadAll(out var unreadable);
            foreach(var (id,fields) in all)values.Records[place?.Invoke(editor,id)??id]=Strings(fields);
            foreach(var (id,why) in unreadable)values.Unreadable[place?.Invoke(editor,id)??id]=why;
            return values;
        }
        internal override IReadOnlyList<FileChange> Prepare(GameProjectSession s,AnalysisValues edits){var editor=open(s);return editor.PrepareValues(Placed(editor,place,Numbers(edits)));}
        internal override IEnumerable<string> Files(GameProjectSession s)=>archives.Select(a=>Table(s,a));
        internal override string NameOf(GameProjectSession s,int id){var editor=open(s);return editor.Entries.FirstOrDefault(e=>(place?.Invoke(editor,e.Id)??e.Id)==id)?.Name??base.NameOf(s,id);}
        internal override void Trim(int id,SortedDictionary<string,string> target,SortedDictionary<string,string> changes)
        {
            if(Key!="trainers")return;
            int count=Number("Count",target["Count"]);
            foreach(string field in changes.Keys.Where(k=>k.Length>2&&k[0]=='P'&&char.IsAsciiDigit(k[1])&&k[2]=='.'&&k[1]-'0'>=count).ToArray())changes.Remove(field);
        }
    }
    /// <summary>An editor of records that is not a table of its own (a CRO, the code or a script).</summary>
    private sealed class RecordTable(string key,string title,Func<GameProjectSession,IProjectEditor> open,
        Func<IProjectEditor,IReadOnlyDictionary<int,IReadOnlyDictionary<string,int>>,IReadOnlyList<FileChange>> prepare,Func<GameProjectSession,IEnumerable<string>> files,Func<IProjectEditor,int,int>? place=null):AnalysisTable(key,title)
    {
        internal override AnalysisValues Read(GameProjectSession s)
        {
            var values=new AnalysisValues();var editor=open(s);
            foreach(var entry in editor.Entries)values.Records[place?.Invoke(editor,entry.Id)??entry.Id]=Strings(EditorValues.Flatten(editor.Read(entry.Id)));
            return values;
        }
        internal override IReadOnlyList<FileChange> Prepare(GameProjectSession s,AnalysisValues edits){var editor=open(s);return prepare(editor,Placed(editor,place,Numbers(edits)));}
        internal override IEnumerable<string> Files(GameProjectSession s)=>files(s);
        internal override string NameOf(GameProjectSession s,int id){var editor=open(s);return editor.Entries.FirstOrDefault(e=>(place?.Invoke(editor,e.Id)??e.Id)==id)?.Name??base.NameOf(s,id);}
    }
    /// <summary>An editor with a single record.</summary>
    private sealed class SingleTable(string key,string title,Func<GameProjectSession,IProjectEditor> open,
        Func<IProjectEditor,IReadOnlyDictionary<string,int>,IReadOnlyList<FileChange>> prepare,Func<GameProjectSession,IEnumerable<string>> files):AnalysisTable(key,title)
    {
        internal override AnalysisValues Read(GameProjectSession s){var values=new AnalysisValues();values.Records[1]=Strings(EditorValues.Flatten(open(s).Read(1)));return values;}
        internal override IReadOnlyList<FileChange> Prepare(GameProjectSession s,AnalysisValues edits)=>edits.Records.Keys.Any(id=>id!=1)?
            throw new InvalidDataException(Title+" solo tiene un registro."):prepare(open(s),Numbers(edits.Records[1]));
        internal override IEnumerable<string> Files(GameProjectSession s)=>files(s);
        internal override string NameOf(GameProjectSession s,int id)=>Title;
    }
    /// <summary>Pokémon and moves: the values of their models, by property.</summary>
    private sealed class JsonTable(string key,string title,bool moves):AnalysisTable(key,title)
    {
        private static SortedDictionary<string,string> Of<T>(T value)=>new(JsonSerializer.SerializeToNode(value)!.AsObject().ToDictionary(p=>p.Key,p=>p.Value!.ToString()),StringComparer.Ordinal);
        private static T Merge<T>(T value,SortedDictionary<string,string> fields)
        {
            var node=JsonSerializer.SerializeToNode(value)!.AsObject();
            foreach(var (field,text) in fields)
            {
                if(node[field] is not {} old)throw new InvalidDataException("Campo desconocido: «"+field+"».");
                node[field]=old.GetValueKind() switch
                {
                    JsonValueKind.Number=>long.TryParse(text,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out long n)?JsonValue.Create(n):throw new InvalidDataException("«"+field+"» no es un número entero."),
                    JsonValueKind.True or JsonValueKind.False=>bool.TryParse(text,out bool b)?JsonValue.Create(b):throw new InvalidDataException("«"+field+"» no es sí o no."),
                    _=>JsonValue.Create(text),
                };
            }
            return node.Deserialize<T>()!;
        }
        internal override AnalysisValues Read(GameProjectSession s)
        {
            var values=new AnalysisValues();
            if(moves){var service=new GameMoveService(s);foreach(var e in service.Entries)values.Records[e.Id]=Of(service.Read(e.Id));}
            else for(int i=1;i<s.EntryCount;i++)values.Records[i]=Of(s.ReadPersonal(i));
            return values;
        }
        internal override IReadOnlyList<FileChange> Prepare(GameProjectSession s,AnalysisValues edits)
        {
            if(!moves)return [s.PreparePersonalEdits(edits.Records.ToDictionary(p=>p.Key,p=>Merge(s.ReadPersonal(p.Key),p.Value)))];
            var service=new GameMoveService(s);return service.PrepareValues(edits.Records.ToDictionary(p=>p.Key,p=>Merge(service.Read(p.Key),p.Value)));
        }
        internal override IEnumerable<string> Files(GameProjectSession s)=>[Table(s,moves?"move":"personal")];
        internal override string NameOf(GameProjectSession s,int id)=>moves?id<s.MoveNames.Count?s.MoveNames[id]:base.NameOf(s,id):s.Entries.FirstOrDefault(e=>e.Index==id)?.Name??base.NameOf(s,id);
    }
    /// <summary>A learnset is one value: its rows in file order, <c>level:move,level:move</c>.</summary>
    private sealed class LearnsetTable():AnalysisTable("learnsets","Movimientos por nivel")
    {
        internal override AnalysisValues Read(GameProjectSession s)
        {
            var values=new AnalysisValues();
            foreach(var (id,rows) in new GameLevelUpService(s).ReadAll())
                values.Records[id]=new(StringComparer.Ordinal){["Rows"]=string.Join(",",rows.Select(r=>r.Level.ToString(CultureInfo.InvariantCulture)+":"+r.Move.ToString(CultureInfo.InvariantCulture)))};
            return values;
        }
        internal static LevelUpMoveEntry[] Rows(string text)=>text.Length==0?[]:text.Split(',').Select(row=>
        {
            int at=row.IndexOf(':');if(at<1)throw new InvalidDataException("Fila de aprendizaje no válida.");
            return new LevelUpMoveEntry{Level=Number("Nivel",row[..at]),Move=Number("Movimiento",row[(at+1)..])};
        }).ToArray();
        internal override IReadOnlyList<FileChange> Prepare(GameProjectSession s,AnalysisValues edits)=>
            new GameLevelUpService(s).PrepareRows(edits.Records.ToDictionary(p=>p.Key,p=>p.Value.Count==1&&p.Value.TryGetValue("Rows",out string? rows)?Rows(rows):throw new InvalidDataException("Un aprendizaje solo tiene filas.")));
        internal override IEnumerable<string> Files(GameProjectSession s)=>[Table(s,"levelup")];
        internal override string NameOf(GameProjectSession s,int id)=>s.Entries.FirstOrDefault(e=>e.Index==id)?.Name??base.NameOf(s,id);
    }
    /// <summary>A shop is one value: its inventory in order. A ROM may have shortened or enlarged it.</summary>
    private sealed class ShopTable():AnalysisTable("shops","Tiendas")
    {
        internal override AnalysisValues Read(GameProjectSession s)
        {
            var values=new AnalysisValues();var rows=GameMart6Service.Inventories(s);
            for(int i=0;i<rows.Length;i++)values.Records[i+1]=new(StringComparer.Ordinal){["Items"]=string.Join(",",rows[i])};
            return values;
        }
        internal override IReadOnlyList<FileChange> Prepare(GameProjectSession s,AnalysisValues edits)=>new GameMart6Service(s).PrepareInventories(edits.Records.ToDictionary(p=>p.Key,
            p=>p.Value.Count==1&&p.Value.TryGetValue("Items",out string? items)?items.Split(',').Select(i=>Number("Objeto",i)).ToArray():throw new InvalidDataException("Una tienda solo tiene inventario.")));
        internal override IEnumerable<string> Files(GameProjectSession s)=>Code(s);
        internal override string NameOf(GameProjectSession s,int id)=>new GameMart6Service(s).Entries.FirstOrDefault(e=>e.Id==id)?.Name??base.NameOf(s,id);
    }
    private sealed class PickupTable():AnalysisTable("pickup","Pickup (Recogida)")
    {
        internal override AnalysisValues Read(GameProjectSession s)
        {
            var values=new AnalysisValues();var rows=new GamePickupService(s).Read();
            for(int i=0;i<rows.Count;i++)values.Records[i]=Strings(new Dictionary<string,int>{["Item"]=rows[i].Item});
            return values;
        }
        internal override IReadOnlyList<FileChange> Prepare(GameProjectSession s,AnalysisValues edits)
        {
            var service=new GamePickupService(s);var rows=service.Read();
            foreach(var (id,fields) in edits.Records)
            {
                if(id<0||id>=rows.Count||fields.Count!=1||!fields.TryGetValue("Item",out string? item))throw new InvalidDataException("Pickup no tiene esa fila o ese campo.");
                rows[id].Item=Number("Item",item);
            }
            return service.Preview(rows).Files;
        }
        internal override IEnumerable<string> Files(GameProjectSession s)=>Code(s);
    }
    private sealed class TypeChartTable():AnalysisTable("type-chart","Tabla de tipos")
    {
        internal override AnalysisValues Read(GameProjectSession s)
        {
            var values=new AnalysisValues();byte[] chart=new GameTypeChartService(s).Read();
            for(int i=0;i<chart.Length;i++)values.Records[i]=Strings(new Dictionary<string,int>{["Effectiveness"]=chart[i]});
            return values;
        }
        internal override IReadOnlyList<FileChange> Prepare(GameProjectSession s,AnalysisValues edits)
        {
            var service=new GameTypeChartService(s);byte[] chart=service.Read();
            foreach(var (id,fields) in edits.Records)
            {
                if(id<0||id>=chart.Length||fields.Count!=1||!fields.TryGetValue("Effectiveness",out string? value))throw new InvalidDataException("La tabla de tipos no tiene esa casilla.");
                chart[id]=checked((byte)Number("Effectiveness",value));
            }
            return service.PrepareValues(chart);
        }
        internal override IEnumerable<string> Files(GameProjectSession s)=>[Rom(s,"DllBattle.cro"),CroPreventiveIntegrity.CrrPath(s.GameConfiguration.RomFS)];
        internal override string NameOf(GameProjectSession s,int id)=>id/18<s.Types.Count&&id%18<s.Types.Count?s.Types[id/18]+" / "+s.Types[id%18]:base.NameOf(s,id);
    }
}
