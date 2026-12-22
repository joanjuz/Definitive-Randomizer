using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core.Modding.Research;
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
    /// <summary>The tables of the 3DS games, in the order a profile applies them. <see cref="For"/>: the ones a game has.</summary>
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
        new Machine7Table(),
        new Tutor7Table(),
        new ArchiveTable("encounters","Pokémon salvajes",["encdata"],s=>new GameEncounterService(s),(e,id)=>((GameEncounterService)e).PlaceOf(id)),
        new RecordTable("statics","Estáticos, regalos e iniciales",s=>new GameStaticEncounter6Service(s),(e,v)=>{using var mode=CroPreventiveIntegrity.Use(CroIntegrityMode.Preventive);return((GameStaticEncounter6Service)e).PrepareValues(v);},
            s=>[Rom(s,"DllField.cro"),Rom(s,"DllPoke3Select.cro"),CroPreventiveIntegrity.CrrPath(s.GameConfiguration.RomFS)]),
        new Static7Table(),
        new SingleTable("trades","Intercambios",s=>new GameTrade6Service(s),(e,v)=>((GameTrade6Service)e).PrepareValues(v),Code),
        new ArchiveTable("trainers","Entrenadores",["trdata","trpoke"],s=>new GameTrainerService(s)),
        new ShopTable(),
        new Shop7Table(),
        new RecordTable("field-items","Objetos del suelo",s=>new GameFieldItems6Service(s),(e,v)=>((GameFieldItems6Service)e).Prepare(v.ToDictionary(p=>p.Key,p=>p.Value["Item"]),"Valores de una ROM",0).Files,
            s=>[Rom(s,GameFieldItems6Service.ScriptsReference(s.GameConfiguration).Reference),..Code(s),Table(s,"item")],(e,id)=>{var (file,offset)=((GameFieldItems6Service)e).PlaceOf(id);return checked((file+1)*1_000_000+offset);}),
        new RecordTable("field-items7","Objetos del suelo",s=>new GameFieldItemsService(s),(e,v)=>((GameFieldItemsService)e).PrepareValues(v.ToDictionary(p=>p.Key,p=>p.Value["Item"])),
            s=>[Table(s,"encdata")],(e,id)=>((GameFieldItemsService)e).PlaceOf(id)),
        new PickupTable(),
        new TypeChartTable(),
    ];
    internal static IReadOnlyList<AnalysisTable> For(GameProjectSession s)=>All.Where(t=>t.Key switch
    {
        "tutors"=>s.GameConfiguration.ORAS,"tutors7"=>s.GameConfiguration.USUM,
        "machines" or "statics" or "trades" or "shops" or "field-items"=>s.Generation==6,"machines7" or "statics7" or "shops7" or "field-items7"=>s.Generation==7,_=>true,
    }).ToArray();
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
            for(int i=0;i<rows.Count;i++){
                var fields=new Dictionary<string,int>{["Item"]=rows[i].Item};
                // Only Gen7 keeps the chances in the table.
                if(s.Generation==7)for(int c=0;c<rows[i].Rates.Length;c++)fields["Rate"+c]=rows[i].Rates[c];
                values.Records[i]=Strings(fields);
            }
            return values;
        }
        internal override IReadOnlyList<FileChange> Prepare(GameProjectSession s,AnalysisValues edits)
        {
            var service=new GamePickupService(s);var rows=service.Read();
            foreach(var (id,fields) in edits.Records)
            {
                if(id<0||id>=rows.Count)throw new InvalidDataException("Pickup no tiene esa fila.");
                foreach(var (field,text) in fields)
                    if(field=="Item")rows[id].Item=Number(field,text);
                    else if(s.Generation==7&&field.Length==5&&field.StartsWith("Rate",StringComparison.Ordinal)&&char.IsAsciiDigit(field[4]))rows[id].Rates[field[4]-'0']=Number(field,text);
                    else throw new InvalidDataException("Pickup no tiene el campo «"+field+"».");
            }
            return service.Preview(rows).Files;
        }
        internal override IEnumerable<string> Files(GameProjectSession s)=>s.Generation==7?[Table(s,"pickup")]:Code(s);
    }
    /// <summary>The Gen7 machines: the moves the code gives to each one, with their descriptions in the language of the game.</summary>
    private sealed class Machine7Table():AnalysisTable("machines7","MT")
    {
        internal override AnalysisValues Read(GameProjectSession s)
        {
            var values=new AnalysisValues();foreach(var row in new GameMachineTutorService(s).Machines)values.Records[row.Number]=Strings(new Dictionary<string,int>{["Move"]=row.MoveId});
            return values;
        }
        internal override IReadOnlyList<FileChange> Prepare(GameProjectSession s,AnalysisValues edits)
        {
            var service=new GameMachineTutorService(s);
            foreach(var (id,fields) in edits.Records)
            {
                if(id<1||id>service.Machines.Count||fields.Count!=1||!fields.TryGetValue("Move",out string? move))throw new InvalidDataException("No existe la MT "+id+" o ese campo.");
                service.Machines[id-1].MoveId=Number("Move",move);
            }
            return service.PrepareMachines(true).Files;
        }
        internal override IEnumerable<string> Files(GameProjectSession s)=>[..Code(s),Table(s,"gametext")];
        internal override string NameOf(GameProjectSession s,int id)=>"MT "+id.ToString("000",CultureInfo.InvariantCulture);
    }
    private static Gen7ShopValues ShopsOf(GameProjectSession s)=>Gen7ShopValues.TryRead(File.ReadAllBytes(Rom(s,"Shop.cro")),out var values,out string error)?values:
        throw new InvalidDataException("Las tiendas de Shop.cro no tienen el formato conocido: "+error);
    /// <summary>The Battle Points tutors of Ultra Sun and Ultra Moon.</summary>
    private sealed class Tutor7Table():AnalysisTable("tutors7","Tutores: movimientos y precios")
    {
        internal override AnalysisValues Read(GameProjectSession s)
        {
            var values=new AnalysisValues();int number=0;
            foreach(var (move,price) in ShopsOf(s).Tutors.SelectMany(t=>t))values.Records[++number]=Strings(new Dictionary<string,int>{["Move"]=move,["Price"]=price});
            return values;
        }
        internal override IReadOnlyList<FileChange> Prepare(GameProjectSession s,AnalysisValues edits)
        {
            var service=new GameMachineTutorService(s);
            foreach(var (id,fields) in edits.Records)
            {
                if(id<1||id>service.Tutors.Count)throw new InvalidDataException("No existe el tutor "+id+".");
                foreach(var (field,text) in fields)
                    if(field=="Move")service.Tutors[id-1].MoveId=Number(field,text);else if(field=="Price")service.Tutors[id-1].Price=Number(field,text);
                    else throw new InvalidDataException("Los tutores no tienen el campo «"+field+"».");
            }
            using var mode=CroPreventiveIntegrity.Use(CroIntegrityMode.Preventive);var preview=service.PreviewTutorEdits();
            return [new(service.ShopPath,preview.ShopOriginal,preview.ShopOutput),new(service.CodePath,preview.CodeOriginal,preview.CodeOutput),..preview.IntegrityFiles];
        }
        internal override IEnumerable<string> Files(GameProjectSession s)=>[Rom(s,"Shop.cro"),..Code(s),CroPreventiveIntegrity.CrrPath(s.GameConfiguration.RomFS)];
        internal override string NameOf(GameProjectSession s,int id)=>"Tutor "+id;
    }
    /// <summary>
    /// Gifts, static encounters, Totems and trades of Gen7. A trade without a requested species needs code in Ultra Sun and Ultra Moon: it is
    /// installed with the values, as «Accept any Pokémon» does; Sun and Moon refuse it.
    /// </summary>
    private sealed class Static7Table():AnalysisTable("statics7","Estáticos, regalos, tótems e intercambios")
    {
        internal override AnalysisValues Read(GameProjectSession s)
        {
            var values=new AnalysisValues();var all=new GameStaticEncounterService(s).ReadAll(out var unreadable);
            foreach(var (id,fields) in all)values.Records[id]=Strings(fields);
            foreach(var (id,why) in unreadable)values.Unreadable[id]=why;
            return values;
        }
        internal override IReadOnlyList<FileChange> Prepare(GameProjectSession s,AnalysisValues edits)
        {
            bool open=s.GameConfiguration.USUM&&edits.Records.Values.Any(r=>r.GetValueOrDefault("Request")=="0");
            var editor=new GameStaticEncounterService(s){OpensTrades=open};var files=editor.PrepareValues(Numbers(edits));
            if(!open)return files;
            var code=Code(s).Select(Path.GetFullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return [..files,..editor.PreviewTradeAcceptAny().Files.Where(f=>code.Contains(Path.GetFullPath(f.Path)))];
        }
        // The scene of the first choice names the three starters in every language.
        internal override IEnumerable<string> Files(GameProjectSession s)=>[Table(s,"encounterstatic"),..GameStaticEncounterService.StarterTextFiles(s.GameConfiguration),..s.GameConfiguration.USUM?Code(s):[]];
        internal override string NameOf(GameProjectSession s,int id)=>new GameStaticEncounterService(s).Entries.FirstOrDefault(e=>e.Id==id)?.Name??base.NameOf(s,id);
    }
    /// <summary>The Gen7 shops: 1–28 normal ones (<c>item,item</c>) and from 101 the ones of Battle Points (<c>item:price,item:price</c>).</summary>
    private sealed class Shop7Table():AnalysisTable("shops7","Tiendas")
    {
        internal override AnalysisValues Read(GameProjectSession s)
        {
            var values=new AnalysisValues();
            if(s.GameConfiguration.USUM)
            {
                var shops=ShopsOf(s);
                for(int i=0;i<shops.Regular.Length;i++)values.Records[i+1]=new(StringComparer.Ordinal){["Items"]=string.Join(",",shops.Regular[i])};
                for(int i=0;i<shops.BattlePoints.Length;i++)values.Records[i+101]=new(StringComparer.Ordinal){["Items"]=string.Join(",",shops.BattlePoints[i].Select(p=>p.Item+":"+p.Price))};
                return values;
            }
            var service=new GameMartService(s);
            foreach(var shop in service.RegularShops.Concat(service.BpShops))values.Records[Id(shop)]=new(StringComparer.Ordinal){["Items"]=string.Join(",",shop.Rows.Select(r=>shop.IsBP?r.ItemId+":"+r.Price:r.ItemId.ToString(CultureInfo.InvariantCulture)))};
            return values;
        }
        private static int Id(MartShop shop)=>shop.Index+(shop.IsBP?101:1);
        internal override IReadOnlyList<FileChange> Prepare(GameProjectSession s,AnalysisValues edits)
        {
            var service=new GameMartService(s);var shops=service.RegularShops.Concat(service.BpShops).ToDictionary(Id);
            foreach(var (id,fields) in edits.Records)
            {
                if(!shops.TryGetValue(id,out var shop)||fields.Count!=1||!fields.TryGetValue("Items",out string? text))throw new InvalidDataException("No existe la tienda "+id+" o ese campo.");
                string[] items=text.Split(',');
                // In Battle Points and in Sun and Moon the number of slots is fixed: the editor refuses another one.
                while(shop.Rows.Count>items.Length)shop.Rows.RemoveAt(shop.Rows.Count-1);
                for(int i=0;i<items.Length;i++)
                {
                    string[] cell=items[i].Split(':');if(cell.Length!=(shop.IsBP?2:1))throw new InvalidDataException("La tienda "+id+" no tiene el formato esperado.");
                    int item=Number("Objeto",cell[0]),price=shop.IsBP?Number("Precio",cell[1]):0;
                    if(i<shop.Rows.Count){shop.Rows[i].ItemId=item;shop.Rows[i].Price=price;}else shop.Rows.Add(new(i+1,item,price));
                }
            }
            using var mode=CroPreventiveIntegrity.Use(CroIntegrityMode.Preventive);var preview=service.Prepare();
            return [new(service.ShopPath,preview.Original,preview.Output),..preview.ExtraFiles];
        }
        internal override IEnumerable<string> Files(GameProjectSession s)=>[Rom(s,"Shop.cro"),CroPreventiveIntegrity.CrrPath(s.GameConfiguration.RomFS)];
        internal override string NameOf(GameProjectSession s,int id){var service=new GameMartService(s);return service.RegularShops.Concat(service.BpShops).FirstOrDefault(x=>Id(x)==id)?.Name??base.NameOf(s,id);}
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
        internal override IEnumerable<string> Files(GameProjectSession s)=>s.Generation==7?Code(s):[Rom(s,"DllBattle.cro"),CroPreventiveIntegrity.CrrPath(s.GameConfiguration.RomFS)];
        internal override string NameOf(GameProjectSession s,int id)=>id/18<s.Types.Count&&id%18<s.Types.Count?s.Types[id/18]+" / "+s.Types[id%18]:base.NameOf(s,id);
    }
}
