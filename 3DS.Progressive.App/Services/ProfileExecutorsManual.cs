using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using ThreeDS.Progressive.Models;

namespace ThreeDS.Progressive.Services;

// Executors of the manual edits of Profile V2 (P1.4-D1). Contract in docs/contracts/PROFILE_V2.md, «Ediciones manuales».
// They add no edit engine: the editor's own Save (or preview) runs on the stage with only the values the history recorded. A Save
// that commits is diverted (ProjectHistory.Divert): its files go to the stage and nothing reaches the project, its journal or its
// restore points; the run is recorded once, by the runner. Fields the edit does not name keep what the earlier operations left.

internal static class Profile3dsManual
{
    internal static readonly string[] Types=["record.edit","records.without-megas"];
    internal static ProfileOperationExecutor[] All()=>[new ProfileRecordEditExecutor(),new ProfileWithoutMegasExecutor()];
}

/// <summary>
/// <c>record.edit</c>, dispatched by the recorded <c>Kind</c>. The contract (<see cref="HistoryManualCapture.Structural"/>), never the
/// declared classification, decides which preconditions a run needs; the classification it records is recomputed from the history of
/// the project and the operations this application already ran.
/// </summary>
internal sealed class ProfileRecordEditExecutor:ProfileSecondaryExecutor
{
    internal const string NoTitle="El editor de instalaciones de combate depende del título de la instalación, que la captura no registró: la edición no se puede reproducir.";
    internal const string NoOrder="La captura del aprendizaje no registró el orden de sus filas (formato anterior): no se reconstruye un orden supuesto.";
    /// <summary>Record editors whose manual edit can run: the editors of the capture minus native mechanics (D4) and the facilities.</summary>
    internal static readonly string[] Editors=ManualOperations.RecordEditors.Where(e=>!HistoryManualCapture.Native.Contains(e)&&e!=nameof(GameBattleFacilityService)).ToArray();
    private static readonly string[] Kinds=["pokemon","record","move","learnset","typechart","machines7","tutors7","personal-flags","pickup","shops6","shops7",GameItemService.PriceKind];
    private readonly ProfileShopsExecutor _shops=new();

    internal override IReadOnlyCollection<string> Types=>["record.edit"];
    private static string Kind(ProfileV2Operation op)=>op.Config["Kind"] is JsonValue v&&v.TryGetValue(out string? kind)?kind:"";
    private static bool Shops(ProfileV2Operation op)=>Kind(op) is "shops6" or "shops7";

    // ---- configuration ------------------------------------------------------------------------------------------------------

    protected override string? Validate(ProfileV2Operation op)
    {
        string kind=Kind(op);
        if(!Kinds.Contains(kind))return "Edición manual desconocida: «"+op.Config["Kind"]+"». No se inventa cómo aplicarla.";
        if(Shops(op))
        {
            string prefix="La configuración de "+op.Type+" no se puede ejecutar: ";
            return _shops.ConfigProblem(op) is {} shop?shop.StartsWith(prefix,StringComparison.Ordinal)?shop[prefix.Length..]:shop:null;
        }
        var c=CroMarker(new ProfileConfigCheck(op.Config).Literal("Kind",kind)).Value("Classification",n=>n.GetValueKind()==JsonValueKind.String,"debe ser un texto",optional:true)
            .Flag("RequiresPreconditions",optional:true).Value("AfterRandom",n=>n is JsonArray a&&a.All(x=>x is JsonValue v&&v.GetValueKind()==JsonValueKind.String),"debe ser una lista de identificadores",optional:true);
        static bool Scalar(JsonNode n)=>n is JsonValue v&&v.GetValueKind() is JsonValueKind.Number or JsonValueKind.String or JsonValueKind.True or JsonValueKind.False;
        switch(kind)
        {
            case "pokemon":
                c.Rows("Edits",e=>e.Number("Record",1,4095).Text("Field").Value("Value",n=>n.GetValueKind()==JsonValueKind.String,"debe ser un texto")
                    .Value("Previous",n=>n.GetValueKind()==JsonValueKind.String,"debe ser un texto",optional:true),min:1);
                if(c.Problem() is {} p1)return p1;
                return Objects(op.Config["Edits"]).Select(e=>Int(e["Record"])).Distinct().Count()==1?null:"Una edición de Pokémon cambia un único registro.";
            case "record":
                c.Value("Editor",n=>n is JsonValue v&&v.TryGetValue(out string? e)&&ManualOperations.RecordEditors.Contains(e),"debe ser un editor de registros conocido")
                    .Number("Record",0,65535).Rows("Edits",e=>e.Text("Field").Number("Value",int.MinValue,int.MaxValue).Number("Previous",int.MinValue,int.MaxValue,optional:true),min:1);
                if(c.Problem() is {} p2)return p2;
                string editor=Str(op.Config["Editor"]);
                if(editor==nameof(GameBattleFacilityService))return NoTitle;
                if(HistoryManualCapture.Native.Contains(editor))return "«"+editor+"» es una mecánica nativa: no es una edición manual de datos (P1.4-D4).";
                return Duplicate(op.Config,e=>Str(e["Field"]));
            case "move":
                c.Number("Record",1,4095).Rows("Edits",e=>e.Text("Field").Value("Value",Scalar,"debe ser un valor simple").Value("Previous",Scalar,"debe ser un valor simple",optional:true),min:1);
                return c.Problem()??Duplicate(op.Config,e=>Str(e["Field"]));
            case "learnset":
                if(op.Config["Reordered"] is null)return NoOrder;
                void Row(ProfileConfigCheck e)=>e.Number("Level",1,356).Number("Move",1,ushort.MaxValue).Number("At",0,99);
                return c.Number("Record",1,4095).Rows("Added",Row,max:100).Rows("Removed",Row,max:100)
                    .Rows("Reordered",e=>e.Number("Level",1,356).List("Order",0,99),max:100).Problem()??
                    (op.Config["Added"]!.AsArray().Count+op.Config["Removed"]!.AsArray().Count+op.Config["Reordered"]!.AsArray().Count==0?"El aprendizaje no cambia ninguna fila.":null);
            case "typechart":
                return c.Rows("Edits",e=>e.Number("Record",0,323).Literal("Field","Effectiveness").Value("Value",n=>n is JsonValue v&&v.TryGetValue(out int x)&&x is 0 or 2 or 4 or 8,"debe ser 0, 2, 4 u 8")
                    .Number("Previous",0,255,optional:true),min:1).Problem()??Duplicate(op.Config,e=>Int(e["Record"]).ToString());
            case "machines7":
                return c.Flag("SynchronizeDescriptions",optional:true).Rows("Edits",e=>e.Number("Record",1,100).Literal("Field","MoveId").Number("Value",0,ushort.MaxValue).Number("Previous",0,ushort.MaxValue,optional:true),min:1)
                    .Problem()??Duplicate(op.Config,e=>Int(e["Record"]).ToString());
            case "tutors7":
                return c.Rows("Edits",e=>e.Number("Record",1,67).Value("Field",n=>n is JsonValue v&&v.TryGetValue(out string? f)&&f is "MoveId" or "Price","debe ser MoveId o Price")
                    .Number("Value",0,ushort.MaxValue).Number("Previous",0,ushort.MaxValue,optional:true),min:1).Problem()??Duplicate(op.Config,e=>Int(e["Record"])+"."+Str(e["Field"]));
            case GameItemService.PriceKind:
                return c.Rows("Edits",e=>e.Number("Record",1,4095).Literal("Field","Price").Value("Value",n=>n is JsonValue v&&v.TryGetValue(out int x)&&x is >=0 and <=655350&&x%10==0,"debe ser un múltiplo de 10 entre 0 y 655350")
                    .Number("Previous",0,655350,optional:true),min:1,max:4095).Problem()??Duplicate(op.Config,e=>Int(e["Record"]).ToString());
            case "personal-flags":
                c.Rows("Edits",e=>e.Number("Id",1,4095).Number("Size",1,4096).Number("Offset",0,4095).Number("Mask",1,255).Number("Bits",0,255),min:1,max:65536);
                if(c.Problem() is {} p3)return p3;
                return Objects(op.Config["Edits"]).Any(e=>Int(e["Offset"])>=Int(e["Size"])||(Int(e["Bits"])&~Int(e["Mask"]))!=0)?"Una compatibilidad manual queda fuera de su registro o de su máscara.":
                    Duplicate(op.Config,e=>Int(e["Id"])+"@"+Int(e["Offset"]));
            default: // pickup
                c.Rows("Edits",e=>e.Number("Record",0,4095).Value("Field",n=>n is JsonValue v&&v.TryGetValue(out string? f)&&(f is "Item" or "AddRow" or "RemoveRow"||f.Length==5&&f.StartsWith("Rate",StringComparison.Ordinal)&&char.IsAsciiDigit(f[4])),
                    "debe ser Item, Rate0–Rate9, AddRow o RemoveRow").Number("Value",0,ushort.MaxValue,optional:true).Number("Previous",0,ushort.MaxValue,optional:true)
                    .List("Rates",0,100,optional:true,count:10),min:1);
                if(c.Problem() is {} p4)return p4;
                foreach(var e in Objects(op.Config["Edits"]))
                {
                    string f=Str(e["Field"]);
                    if(f!="RemoveRow"&&e["Value"] is null)return "Una edición de Pickup no tiene valor.";
                    if(f=="AddRow"!=(e["Rates"] is not null))return "Solo una fila añadida lleva sus probabilidades.";
                }
                return Duplicate(op.Config,e=>Int(e["Record"])+"."+Str(e["Field"]));
        }
    }
    private static string? Duplicate(JsonObject config,Func<JsonObject,string> key)=>
        Objects(config["Edits"]).GroupBy(key).FirstOrDefault(g=>g.Count()>1) is {} twice?"La edición repite «"+twice.Key+"».":null;

    // ---- files and compatibility ---------------------------------------------------------------------------------------------

    /// <summary>The files the editor of a record saves: those of the executor of its own editor, or its archives.</summary>
    private static IEnumerable<string> EditorFiles(string editor,ProfileV2Operation op,GameProjectSession session)
    {
        IEnumerable<string> Of(ProfileOperationExecutor executor,string type)=>executor.MayWrite(op with {Type=type,Config=new JsonObject()},session)!.Select(r=>Path.Combine(session.ProjectRoot,r));
        return editor switch
        {
            nameof(GameTrainerService)=>[TablePath(session,"trdata"),TablePath(session,"trpoke")],
            nameof(GameEncounterService)=>[TablePath(session,"encdata")],
            nameof(GameEvolutionService)=>[TablePath(session,"evolution")],
            nameof(GameEggMoveService)=>[TablePath(session,"eggmove")],
            nameof(GameItemService)=>[TablePath(session,"item")],
            nameof(GameMegaEvolutionService)=>[TablePath(session,"megaevo")],
            nameof(GameStaticEncounterService) or nameof(GameStaticEncounter6Service)=>Of(new ProfileStaticsExecutor(),"statics.randomize"),
            nameof(GameMachine6Service)=>Of(new ProfileMachinesExecutor(),"machines.presets"),
            nameof(GameMart6Service)=>Of(new ProfileShopsExecutor(),"shops.presets"),
            nameof(GameFieldItemsService) or nameof(GameFieldItems6Service)=>session.Generation==7?[TablePath(session,"encdata")]:
                [RomFile(session,GameFieldItems6Service.ScriptsReference(session.GameConfiguration).Reference),..CodeFiles(session),TablePath(session,"item")],
            nameof(GameTrade6Service)=>CodeFiles(session),
            nameof(GameTutor6Service)=>CodeFiles(session),
            _=>throw new InvalidDataException("Editor sin archivos declarados: "+editor),
        };
    }
    internal static IEnumerable<string> TypeChartFiles(GameProjectSession session)=>
        session.Generation==6?[RomFile(session,"DllBattle.cro"),Crr(session)]:CodeFiles(session);
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>Kind(op) switch
    {
        "pokemon" or "personal-flags"=>[TablePath(session,"personal")],
        "move"=>[TablePath(session,"move")],
        // A row that is only for the move reminder needs it to read its level.
        "learnset"=>new[]{"Added","Removed","Reordered"}.Any(k=>op.Config[k] is JsonArray rows&&rows.Any(r=>pk3DS.Core.Randomizers.ReminderLevels.IsMarked(Int(r!["Level"]))))?[TablePath(session,"levelup"),..CodeFiles(session)]:[TablePath(session,"levelup")],
        GameItemService.PriceKind=>[TablePath(session,"item")],
        "typechart"=>TypeChartFiles(session),
        "machines7"=>[..CodeFiles(session),TablePath(session,"gametext")],
        "tutors7"=>[..CodeFiles(session),RomFile(session,"Shop.cro"),Crr(session)],
        "pickup"=>session.Generation==7?[TablePath(session,"pickup")]:CodeFiles(session),
        "shops6" or "shops7"=>_shops.MayWrite(op,session)!.Select(r=>Path.Combine(session.ProjectRoot,r)),
        _=>EditorFiles(Str(op.Config["Editor"]),op,session),
    };
    /// <summary>Whether a variant can write a CRO under a declared integrity mode (the others refuse «preventive»).</summary>
    private static bool CroVariant(ProfileV2Operation op,GameProjectSession session)=>Kind(op) switch
    {
        "tutors7"=>true,
        "record"=>Str(op.Config["Editor"])==nameof(GameStaticEncounter6Service),
        _=>false,
    };
    protected override string? Incompatible(ProfileV2Document d,ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        if(Shops(op))return _shops.Compatibility(d,[op],target,session);
        if(!CroVariant(op,session)&&CroUnused(op,"Esta edición manual") is {} unused)return unused;
        var config=op.Config;
        switch(Kind(op))
        {
            case "pokemon":
            {
                int index=Int(Objects(config["Edits"]).First()["Record"]);
                if(index>=session.EntryCount)return "El proyecto no tiene el Pokémon "+index+".";
                var values=JsonSerializer.SerializeToNode(session.ReadPersonal(index))!.AsObject();
                return Objects(config["Edits"]).Select(e=>Str(e["Field"])).FirstOrDefault(f=>!values.ContainsKey(f)) is {} unknown?"Campo de Pokémon desconocido: «"+unknown+"».":null;
            }
            case "record":
            {
                var editor=ManualOperations.Editor(session,Str(config["Editor"]),"");int id=Int(config["Record"]);
                // One of the other teams of a trainer (TrainerTeams3ds) is there once the randomization before this operation has run.
                if(editor is GameTrainerService{SeveralTeams:true}&&id>=editor.Entries.Count&&id<=pk3DS.Core.Modding.Research.TrainerTeams3ds.MostEntries&&d.Operations.TakeWhile(o=>o.Id!=op.Id).Any(o=>o.Type=="trainers.randomize"&&o.Config["Controls"]?[GameTrainerService.TeamsKey] is not null))return null;
                if(!editor.Entries.Any(e=>e.Id==id))return "El editor «"+editor.Title+"» no tiene el registro "+id+".";
                var fields=EditorValues.Flatten(editor.Read(id));
                return Objects(config["Edits"]).Select(e=>Str(e["Field"])).FirstOrDefault(f=>!fields.ContainsKey(f)) is {} unknown?"El registro "+id+" de «"+editor.Title+"» no tiene el campo «"+unknown+"».":null;
            }
            case "move":
            {
                var moves=new GameMoveService(session);int id=Int(config["Record"]);
                if(id>=session.GameConfiguration.Moves.Length)return "El proyecto no tiene el movimiento "+id+".";
                var values=JsonSerializer.SerializeToNode(moves.Read(id))!.AsObject();
                return Objects(config["Edits"]).Select(e=>Str(e["Field"])).FirstOrDefault(f=>!values.ContainsKey(f)) is {} unknown?"Campo de movimiento desconocido: «"+unknown+"».":null;
            }
            case "learnset":
                return new GameLevelUpService(session).Entries.Any(e=>e.Index==Int(config["Record"]))?null:"El proyecto no tiene el aprendizaje "+Int(config["Record"])+".";
            case GameItemService.PriceKind:
            {
                var items=new GameItemService(session).Entries.Select(e=>e.Id).ToHashSet();
                return Objects(config["Edits"]).Select(e=>Int(e["Record"])).Where(id=>!items.Contains(id)).Cast<int?>().FirstOrDefault() is {} missing?"El proyecto no tiene el objeto "+missing+".":null;
            }
            case "typechart":_=new GameTypeChartService(session);return null;
            case "machines7":
            case "tutors7":
            {
                if(session.Generation!=7)return "Las ediciones de MT y tutores de esta clase son de Gen7.";
                var service=new GameMachineTutorService(session);
                if(Kind(op)=="machines7")return service.Machines.Count==100?null:"La tabla de MT no tiene 100 filas.";
                if(!service.CanEditTutorPrices)return "El proyecto no tiene una tabla de tutores editable.";
                return Objects(config["Edits"]).Any(e=>Int(e["Record"])>service.Tutors.Count)?"El proyecto no tiene uno de los tutores.":
                    !service.CanEditTutorMoves&&Objects(config["Edits"]).Any(e=>Str(e["Field"])=="MoveId")?"El proyecto solo permite editar precios de tutores.":null;
            }
            case "personal-flags":
            {
                var records=new pk3DS.Core.CTR.GARC.MemGARC(File.ReadAllBytes(TablePath(session,"personal"))).Files;
                return Objects(config["Edits"]).Any(e=>Int(e["Id"])>=records.Length-1||records[Int(e["Id"])].Length!=Int(e["Size"]))?"Una compatibilidad manual no corresponde a la tabla Personal del proyecto.":null;
            }
            default: // pickup
                _=new GamePickupService(session);
                return session.Generation==6&&Objects(config["Edits"]).Any(e=>Str(e["Field"])!="Item")?"Pickup de XY y ORAS solo tiene objetos en 29 filas fijas.":null;
        }
    }

    // ---- run ----------------------------------------------------------------------------------------------------------------

    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        var op=context.Operation;
        if(Shops(op))
        {
            var shops=_shops.Execute(context);
            return Classified(context,shops.Config!,Changed(context,op,staged),shops with {});
        }
        if(Kind(op)=="pickup")return Pickup(context,staged);
        // The values each named field holds before the edit: one already holding its value writes nothing, as in the editor.
        var expected=new JsonArray();
        var commits=new List<ProjectHistory.StagedCommit>();
        var before=new Dictionary<string,byte[]>(StringComparer.OrdinalIgnoreCase);
        void Sink(ProjectHistory.StagedCommit commit)
        {
            foreach(var file in commit.Files.Where(f=>f.Changed))
            {
                string relative=Path.GetRelativePath(context.Stage.Root,file.Path);
                byte[] current=context.Stage.Read(relative);
                if(!current.AsSpan().SequenceEqual(file.Original()))throw new ProfileRunException("source-changed","El editor guardó sobre un estado que no es el del staging. No se ha escrito nada.");
                before.TryAdd(context.Stage.NameOf(relative),current);
                context.Stage.Write(relative,file.Proposed());
            }
            commits.Add(commit);
        }
        using(var isolated=Isolate(context))
        using(ProjectHistory.Divert(staged.ProjectRoot,Sink))
        using(CroPreventiveIntegrity.Use(CroMode(op)))
        {
            try{Apply(op,staged,expected);}
            catch(Exception e)when(e is ArgumentException or InvalidDataException or InvalidOperationException or NotSupportedException or IOException)
            {throw new ProfileRunException("executor-incompatible","La edición manual no se puede aplicar sobre el estado que dejan las operaciones anteriores: "+e.Message+" No se ha escrito nada.",e);}
        }
        var made=commits.Where(c=>c.Files.Any(f=>f.Changed)).ToArray();
        if(made.Length>1)throw new ProfileRunException("execution-mismatch","El editor registró "+made.Length+" guardados para una edición. No se ha escrito nada.");
        JsonObject effective;
        if(made.Length==0)
        {
            // Nothing to write: every named value was already there (only absolute edits can say so; the rest need their records).
            if(expected.Count>0||HistoryManualCapture.ReadsStructure(op.Config))
                throw new ProfileRunException("execution-mismatch","«"+op.Title+"» no escribió nada y su edición no se cumple en el estado de partida. No se ha escrito nada.");
            effective=Strip((JsonObject)op.Config.DeepClone());
        }
        else
        {
            var commit=made[0];
            if(commit.Operation is {} described&&described.Type!="record.edit")
                throw new ProfileRunException("execution-mismatch","El editor describió otra operación: "+described.Type+". No se ha escrito nada.");
            var parameters=new Dictionary<string,string>(commit.Parameters);
            if(commit.Manual is {} manual&&manual["Kind"]?.GetValue<string>()!="random-only")parameters["ManualOperation"]=manual.ToJsonString();
            effective=commit.Operation?.Config.DeepClone().AsObject()??HistoryManualCapture.Config(commit.Module,commit.Action,parameters,commit.Changes,commit.Evidence)??
                throw new ProfileRunException("execution-mismatch","El editor guardó sin describir la edición. No se ha escrito nada.");
            if(commit.Parameters.TryGetValue(CroPreventiveIntegrity.Key,out string? mode))effective[CroPreventiveIntegrity.Key]=mode;
            else if(CroVariant(op,staged)&&commit.Files.Any(f=>f.Changed&&Path.GetExtension(f.Path) is ".cro" or ".crr"))effective[CroPreventiveIntegrity.Key]=CroDeclared(op)??CroPreventiveIntegrity.Legacy;
        }
        // What ran must be what was asked. An absolute edit writes the named values that differ; a structural one, exactly the recorded rows.
        var declared=(JsonObject)op.Config.DeepClone();
        if(Kind(op)=="machines7"&&declared["SynchronizeDescriptions"] is null)declared["SynchronizeDescriptions"]=true;
        if(!HistoryManualCapture.ReadsStructure(declared)&&made.Length>0)declared["Edits"]=expected.DeepClone();
        var effectiveForCompare=(JsonObject)effective.DeepClone();
        if(Kind(op)=="machines7"&&effectiveForCompare["SynchronizeDescriptions"] is null)effectiveForCompare["SynchronizeDescriptions"]=true;
        if(made.Length>0&&ProfileEquivalence.Difference("record.edit",declared,effectiveForCompare,new Dictionary<string,byte[]>(),new Dictionary<string,byte[]>(),CroDeclared(op)) is {} difference)
            throw new ProfileRunException("config-mismatch","«"+op.Title+"» no puede ejecutarse como está declarada: el editor escribiría otra "+difference+". No se ha escrito nada.");
        if(made.Length>0&&effective["Edits"] is not null)effective["Edits"]=EditsOf(op.Config,effective);
        var files=made.SelectMany(c=>c.Files).Where(f=>f.Changed).ToArray();
        var fingerprints=HistoryRecords.Before(staged.ProjectRoot,files);
        if(HistoryManualCapture.Structural(effective)&&fingerprints.FirstOrDefault(p=>!op.Preconditions.Any(x=>ProfileRunner.SamePrecondition(x,p))) is {} absent)
            throw new ProfileRunException("precondition-missing","«"+op.Title+"» depende de la estructura de su registro y el perfil no declara la precondición "+absent.Kind+" "+absent.Ref+". No se ha escrito nada.");
        var warnings=new List<string>();string? potential=null,reason=null;
        string gametext=Path.GetRelativePath(staged.ProjectRoot,TablePath(staged,"gametext"));
        if(files.Any(f=>ProjectFileNames.Same(Path.GetRelativePath(staged.ProjectRoot,f.Path),gametext)))
        {potential="rules";reason=ProfileMachinesExecutor.TextLanguage;warnings.Add(ProfileMachinesExecutor.TextLanguage);}
        var changed=files.Select(f=>context.Stage.NameOf(Path.GetRelativePath(staged.ProjectRoot,f.Path)).Replace('\\','/')).ToArray();
        return Classified(context,effective,changed,new ProfileUnitResult{Potential=potential,Reason=reason,Warnings=warnings,Preconditions=fingerprints});
    }
    /// <summary>
    /// The edits recorded for the run: those the editor wrote, and the named values that already held (absolute edits), so the record
    /// keeps everything the operation asked for.
    /// </summary>
    private static JsonNode EditsOf(JsonObject declared,JsonObject effective)
    {
        if(declared["Edits"] is not JsonArray asked||effective["Edits"] is not JsonArray wrote||HistoryManualCapture.ReadsStructure(declared))return effective["Edits"]!.DeepClone();
        string Key(JsonObject e)=>(e["Record"]?.ToJsonString()??"")+"|"+(e["Field"]?.ToJsonString()??"")+"|"+(e["Id"]?.ToJsonString()??"")+"|"+(e["Offset"]?.ToJsonString()??"");
        var written=wrote.OfType<JsonObject>().ToDictionary(Key);
        return new JsonArray(asked.OfType<JsonObject>().Select(e=>(JsonNode)(written.TryGetValue(Key(e),out var w)?w.DeepClone():Strip((JsonObject)e.DeepClone(),previous:true))).ToArray());
    }
    private static JsonObject Strip(JsonObject config,bool previous=false)
    {
        foreach(string key in previous?new[]{"Previous"}:new[]{"Classification","RequiresPreconditions","AfterRandom"})config.Remove(key);
        return config;
    }

    /// <summary>The editor's own save with the recorded values; <paramref name="expected"/> receives the named values that differ.</summary>
    private static void Apply(ProfileV2Operation op,GameProjectSession staged,JsonArray expected)
    {
        var config=op.Config;
        void Expect(JsonObject edit,JsonNode? current)
        {
            var value=edit["Value"];
            if(current is null||value is null||current.ToJsonString()!=value.ToJsonString()&&!(current is JsonValue a&&value is JsonValue b&&a.ToString()==b.ToString()))
            {var copy=(JsonObject)edit.DeepClone();copy.Remove("Previous");expected.Add(copy);}
        }
        switch(Kind(op))
        {
            case "pokemon":
            {
                int index=Int(Objects(config["Edits"]).First()["Record"]);
                var node=JsonSerializer.SerializeToNode(staged.ReadPersonal(index))!.AsObject();
                foreach(var edit in Objects(config["Edits"]))
                {
                    string field=Str(edit["Field"]),text=Str(edit["Value"]);
                    JsonNode value=node[field]!.GetValueKind() switch
                    {
                        JsonValueKind.Number=>JsonValue.Create(int.Parse(text,System.Globalization.NumberStyles.AllowLeadingSign,System.Globalization.CultureInfo.InvariantCulture)),
                        JsonValueKind.True or JsonValueKind.False=>JsonValue.Create(bool.Parse(text)),
                        _=>JsonValue.Create(text),
                    };
                    if(node[field]!.ToJsonString()!=value.ToJsonString()){var copy=(JsonObject)edit.DeepClone();copy.Remove("Previous");expected.Add(copy);}
                    node[field]=value;
                }
                staged.SavePersonal(index,node.Deserialize<PersonalValues>()!);
                return;
            }
            case "record":
            {
                var editor=ManualOperations.Editor(staged,Str(config["Editor"]),"");int id=Int(config["Record"]);
                if(!editor.Entries.Any(e=>e.Id==id))throw new ProfileRunException("executor-incompatible","El editor «"+editor.Title+"» no tiene el registro "+id+". No se ha escrito nada.");
                var values=EditorValues.Flatten(editor.Read(id));
                foreach(var edit in Objects(config["Edits"])){string field=Str(edit["Field"]);Expect(edit,JsonValue.Create(values[field]));values[field]=Int(edit["Value"]);}
                editor.Save(id,values);
                return;
            }
            case "move":
            {
                var moves=new GameMoveService(staged);int id=Int(config["Record"]);
                var node=JsonSerializer.SerializeToNode(moves.Read(id))!.AsObject();
                foreach(var edit in Objects(config["Edits"])){string field=Str(edit["Field"]);Expect(edit,node[field]);node[field]=edit["Value"]!.DeepClone();}
                moves.Save(id,node.Deserialize<MoveValues>()!);
                return;
            }
            case "learnset":Learnset(staged,config);return;
            case GameItemService.PriceKind:
            {
                // As the economy screen applies it: only the prices that differ are included.
                var items=new GameItemService(staged);var rows=items.PriceRows();var byId=rows.ToDictionary(r=>r.Id);
                foreach(var row in rows)row.Included=false;
                foreach(var edit in Objects(config["Edits"]))
                {
                    var row=byId[Int(edit["Record"])];row.TargetBuy=Int(edit["Value"]);row.Included=row.TargetBuy!=row.CurrentBuy;
                    Expect(edit,JsonValue.Create(row.CurrentBuy));
                }
                if(rows.Any(r=>r.Included))items.Apply(items.PreviewEconomy(rows));
                return;
            }
            case "typechart":
            {
                var chart=new GameTypeChartService(staged);var draft=chart.Read();
                foreach(var edit in Objects(config["Edits"])){Expect(edit,JsonValue.Create((int)draft[Int(edit["Record"])]));draft[Int(edit["Record"])]=(byte)Int(edit["Value"]);}
                // As the editor saves it: with its CRO repair in Gen6.
                var preview=chart.Preview(draft,repairCro:true);
                if(preview.Changes.Count>0)chart.Apply(preview.File,preview.Changes);
                return;
            }
            case "machines7":
            {
                var machines=new GameMachineTutorService(staged);
                foreach(var edit in Objects(config["Edits"])){var row=machines.Machines[Int(edit["Record"])-1];Expect(edit,JsonValue.Create(row.MoveId));row.MoveId=Int(edit["Value"]);}
                // Every capture of this kind comes from the editor, which always rewrites the descriptions (MachineTutorView).
                machines.SaveMachines(config["SynchronizeDescriptions"]?.GetValue<bool>()??true);
                return;
            }
            case "tutors7":
            {
                var tutors=new GameMachineTutorService(staged);
                foreach(var edit in Objects(config["Edits"]))
                {
                    var row=tutors.Tutors[Int(edit["Record"])-1];bool move=Str(edit["Field"])=="MoveId";
                    Expect(edit,JsonValue.Create(move?row.MoveId:row.Price));
                    if(move)row.MoveId=Int(edit["Value"]);else row.Price=Int(edit["Value"]);
                }
                // As the editor saves it: moves and prices together where the moves can be edited, otherwise only the prices.
                if(tutors.CanEditTutorMoves)tutors.ApplyTutorEdits(tutors.PreviewTutorEdits());else tutors.SaveTutorPrices();
                return;
            }
            case "personal-flags":
            {
                string path=TablePath(staged,"personal");byte[] raw=File.ReadAllBytes(path);var records=new pk3DS.Core.CTR.GARC.MemGARC(raw).Files;
                var output=ManualOperations.PersonalFlags(staged,raw,records,config["Edits"]!.AsArray());
                using var scope=ManualOperationScope.Flags(raw,output,"profile");
                staged.History.Commit([new FileChange(path,raw,output)],"MT y tutores","Reproducir compatibilidades manuales",[]);
                return;
            }
        }
    }

    /// <summary>
    /// Rows removed, then the survivors in their recorded order, then the rows added at their recorded places, level by level. Each
    /// removed row must be the recorded move at its position; the editor captures the result again and it must say the same.
    /// </summary>
    private static void Learnset(GameProjectSession staged,JsonObject config)
    {
        var service=new GameLevelUpService(staged);int species=Int(config["Record"]);
        var current=service.Read(species).ToList();
        var added=Objects(config["Added"]).ToArray();var removed=Objects(config["Removed"]).ToArray();var reordered=Objects(config["Reordered"]).ToArray();
        var rows=new List<LevelUpMoveEntry>();
        foreach(int level in current.Select(r=>r.Level).Concat(added.Select(a=>Int(a["Level"]))).Distinct().Order())
        {
            var old=current.Where(r=>r.Level==level).ToArray();
            var gone=removed.Where(r=>Int(r["Level"])==level).ToArray();
            foreach(var r in gone)
                if(Int(r["At"])>=old.Length||old[Int(r["At"])].Move!=Int(r["Move"]))throw new InvalidDataException("El aprendizaje no tiene, en el nivel "+level+", el movimiento "+Int(r["Move"])+" que la edición quitó.");
            var survivors=old.Where((_,i)=>!gone.Any(r=>Int(r["At"])==i)).ToArray();
            int[] order=reordered.FirstOrDefault(r=>Int(r["Level"])==level) is {} o?Ints(o["Order"]):Enumerable.Range(0,survivors.Length).ToArray();
            if(order.Length!=survivors.Length||!order.Order().SequenceEqual(Enumerable.Range(0,survivors.Length)))throw new InvalidDataException("El orden registrado del nivel "+level+" no corresponde a sus filas.");
            var adds=added.Where(a=>Int(a["Level"])==level).ToArray();
            var next=new LevelUpMoveEntry?[survivors.Length+adds.Length];
            foreach(var a in adds)
            {
                int at=Int(a["At"]);
                if(at>=next.Length||next[at] is not null)throw new InvalidDataException("Una fila añadida del nivel "+level+" no tiene un lugar válido.");
                next[at]=new LevelUpMoveEntry{Level=level,Move=Int(a["Move"])};
            }
            int s=0;
            for(int i=0;i<next.Length;i++)next[i]??=survivors[order[s++]];
            rows.AddRange(next!);
        }
        service.Save(species,rows);
    }

    private ProfileUnitResult Pickup(ProfileUnitContext context,GameProjectSession staged)
    {
        var editor=new GamePickupService(staged);var rows=editor.Read();var edits=Objects(context.Operation.Config["Edits"]).ToArray();
        ProfileRunException Missing()=>new("executor-incompatible","Una edición de Pickup no corresponde a las filas del proyecto. No se ha escrito nada.");
        if(edits.Where(e=>Str(e["Field"])=="RemoveRow").Select(e=>Int(e["Record"])).DefaultIfEmpty(int.MaxValue).Min() is int cut and <int.MaxValue)
        {if(cut>=rows.Count)throw Missing();rows.RemoveRange(cut,rows.Count-cut);}
        foreach(var e in edits.Where(e=>Str(e["Field"]) is not ("AddRow" or "RemoveRow")))
        {
            int r=Int(e["Record"]);string field=Str(e["Field"]);if(r>=rows.Count)throw Missing();
            if(field=="Item")rows[r].Item=Int(e["Value"]);else rows[r].Rates[field[4]-'0']=Int(e["Value"]);
        }
        foreach(var e in edits.Where(e=>Str(e["Field"])=="AddRow").OrderBy(e=>Int(e["Record"])))
        {
            if(Int(e["Record"])!=rows.Count)throw Missing();
            rows.Add(new PickupRow{Item=Int(e["Value"]),Rates=Ints(e["Rates"])});
        }
        EditorProposal proposal;
        using(var isolated=Isolate(context))proposal=editor.Preview(rows);
        var capture=proposal.Capture??throw new ProfileRunException("execution-mismatch","La edición de Pickup no cambia nada. No se ha escrito nada.");
        if(capture.Type!="record.edit")throw new ProfileRunException("execution-mismatch","El editor describió otra operación: "+capture.Type+". No se ha escrito nada.");
        var op=context.Operation;
        if(ProfileEquivalence.Difference("record.edit",op.Config,capture.Config,new Dictionary<string,byte[]>(),new Dictionary<string,byte[]>()) is {} difference)
            throw new ProfileRunException("config-mismatch","«"+op.Title+"» no puede ejecutarse como está declarada: el editor escribiría otra "+difference+". No se ha escrito nada.");
        if(capture.Preconditions.FirstOrDefault(p=>!op.Preconditions.Any(x=>ProfileRunner.SamePrecondition(x,p))) is {} absent)
            throw new ProfileRunException("precondition-missing","«"+op.Title+"» depende de la estructura de su tabla y el perfil no declara la precondición "+absent.Kind+" "+absent.Ref+". No se ha escrito nada.");
        foreach(var file in proposal.Files)Put(context,file.Path,file.Proposed());
        var changed=proposal.Files.Where(f=>f.Changed).Select(f=>context.Stage.NameOf(Path.GetRelativePath(staged.ProjectRoot,f.Path)).Replace('\\','/')).ToArray();
        var reads=capture.Reads.Select(r=>(Relative:context.Stage.NameOf(Path.GetRelativePath(context.Stage.Root,r.Path)),Sha256:Convert.ToHexString(r.Fingerprint)))
            .Where(r=>!Path.IsPathRooted(r.Relative)&&!r.Relative.StartsWith("..",StringComparison.Ordinal)).ToArray();
        return Classified(context,(JsonObject)capture.Config.DeepClone(),changed,new ProfileUnitResult{Reads=reads,Preconditions=capture.Preconditions});
    }

    /// <summary>The files a delegated run changed on the stage, by the names the project gives them.</summary>
    private string[] Changed(ProfileUnitContext context,ProfileV2Operation op,GameProjectSession staged)=>
        MayWrite(op,staged)!.Select(r=>context.Stage.NameOf(r).Replace('\\','/')).ToArray();

    /// <summary>
    /// The classification the run really had, recomputed (never copied from the profile): after the randomizations in force on the
    /// project, or run earlier by this application, that may have written the edited records. Those of this application are named by
    /// their OperationId (as DependsOn), the others by their instance; nothing points to an instance the project does not have.
    /// </summary>
    private static ProfileUnitResult Classified(ProfileUnitContext context,JsonObject config,IReadOnlyCollection<string> files,ProfileUnitResult result)
    {
        // The history the runner validated, read without recovery: never the project's own reader, which may recover a pending save.
        var history=context.History??throw new ProfileRunException("history-unavailable","La ejecución no tiene el historial validado. No se ha escrito nada.");
        var refs=files.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var (any,instances)=HistoryManualCapture.EarlierRandom(history.Document,id=>history.Links.TryGetValue(id,out var l)&&l.Op is {Rng:not null} o?o.InstanceId:null,refs,
            id=>history.Links.TryGetValue(id,out var l)?l.Op:null,config);
        var named=instances.ToList();
        foreach(var (earlier,written) in context.Earlier)
        {
            if(earlier.Rng.Mode==ProfileOperationRegistry.RngNone||!written.Any(refs.Contains)||HistoryManualCapture.Independent(earlier.Type,earlier.Config,config))continue;
            any=true;if(!named.Contains(earlier.Id))named.Add(earlier.Id);
        }
        bool structural=HistoryManualCapture.ReadsStructure(config);
        string classification=any?HistoryManualCapture.AfterRandom:structural?HistoryManualCapture.Relative:HistoryManualCapture.Absolute;
        void Mark(JsonObject target){target.Remove("AfterRandom");HistoryManualCapture.Classify(target,classification,named);}
        // Shop drafts keep the classification on each hand step, as their editors do.
        if(config["Steps"] is JsonArray steps)foreach(var step in steps.OfType<JsonObject>().Where(s=>s["Action"]?.GetValue<string>()=="manual"))Mark(step);
        else if(config["ManualBeforeRules"] is JsonObject draft)Mark(draft);
        else Mark(config);
        bool absolute=classification==HistoryManualCapture.Absolute;
        return result with
        {
            Config=config,
            Potential=ProfileOperationRegistry.Min([result.Potential??"exact",absolute?"exact":"rules"]),
            Reason=result.Reason??(absolute?null:"La edición depende del contenido anterior del registro."),
        };
    }
}

/// <summary>
/// <c>records.without-megas</c>: the editor's own «quitar formas Mega obtenibles» of one Gen7 editor (wild, static, evolutions), with
/// its exclusions (Totem records keep their forms). It is not the Mega Evolution unlock patch.
/// </summary>
internal sealed class ProfileWithoutMegasExecutor:ProfileSecondaryExecutor
{
    internal static readonly string[] Editors=[nameof(GameEncounterService),nameof(GameStaticEncounterService),nameof(GameEvolutionService)];
    internal override IReadOnlyCollection<string> Types=>["records.without-megas"];
    protected override string? Validate(ProfileV2Operation op)=>new ProfileConfigCheck(op.Config).Literal("Scope","Obtainable")
        .Value("Editor",n=>n is JsonValue v&&v.TryGetValue(out string? e)&&Editors.Contains(e),"debe ser "+string.Join(", ",Editors)).Problem();
    private static ArchiveProjectEditor Editor(JsonObject config,GameProjectSession session)=>Str(config["Editor"]) switch
    {
        nameof(GameEncounterService)=>new GameEncounterService(session),
        nameof(GameStaticEncounterService)=>new GameStaticEncounterService(session),
        _=>new GameEvolutionService(session),
    };
    protected override IEnumerable<string> Files(ProfileV2Operation op,GameProjectSession session)=>Str(op.Config["Editor"]) switch
    {
        nameof(GameEncounterService)=>[TablePath(session,"encdata")],
        nameof(GameStaticEncounterService)=>new ProfileStaticsExecutor().MayWrite(op with {Type="statics.randomize"},session)!.Select(r=>Path.Combine(session.ProjectRoot,r)),
        _=>[TablePath(session,"evolution")],
    };
    protected override string? Incompatible(ProfileV2Document d,ProfileV2Operation op,ProfileTarget target,GameProjectSession session)
    {
        if(session.Generation!=7)return "Quitar las formas Mega obtenibles solo existe en Sol, Luna, Ultra Sol y Ultra Luna.";
        _=Editor(op.Config,session);return null;
    }
    protected override ProfileUnitResult Run(ProfileUnitContext context,GameProjectSession staged)
    {
        using var isolated=Isolate(context);
        return Result(context,Editor(context.Operation.Config,staged).PreviewWithoutMegas());
    }
}
