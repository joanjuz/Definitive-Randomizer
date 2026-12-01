using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core;
using pk3DS.Core.Structures;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

/// <summary>
/// Portable history: CSV templates applied from the editors must reach a Global Template and a shareable profile
/// with their own rules, so another project reproduces them after the original CSV files are gone. Synthetic fixtures
/// only (USUM and XY GARC tables built in memory); no ROM, no gameplay.
/// </summary>
internal static partial class PortableHistoryChecks
{
    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        using var state=new TestState();
        foreach(var version in new[]{GameVersion.USUM,GameVersion.XY})Journey(version,check,reject);
        foreach(var version in new[]{GameVersion.USUM,GameVersion.XY})Order(version,check);
        Coverage(check);
        Interleaved(check).GetAwaiter().GetResult();
        Compatibility(check);
        XyNativeMechanics(check);
    }

    private static string Csv(Fixture f,string name,string kind,Dictionary<string,string> first,params Dictionary<string,string>[] more)
    {
        var template=AuthoredTemplate.Create(f.Session,kind);foreach(var row in more.Prepend(first))template.Rows.Add(row);
        string folder=Path.Combine(f.Root,"external-templates");Directory.CreateDirectory(folder);
        string path=Path.Combine(folder,name);template.Export(path);return path;
    }
    private static byte[][] Evolutions(Fixture f)=>ModuleChecks.Read(f,"evolution");
    private static void ApplyEvolutionCsv(Fixture f,string path,IReadOnlyList<int>? scope=null)
    {
        var service=new GameEvolutionService(f.Session);service.Apply(service.PreviewTemplate(path,scope??service.Entries.Select(e=>e.Id).ToArray()));
    }
    private static void ApplyMoveCsv(Fixture f,string path)
    {
        var moves=new GameMoveService(f.Session);
        moves.ApplyMovePreview(moves.PreviewMoves(BatchAction.MoveBalance,new BatchSettings{Seed=0,TemplatePath=path},moves.Entries.Select(e=>e.Id).ToArray()));
    }

    private static void Journey(GameVersion version,Action<bool,string> check,Action<Action,string> reject)
    {
        string game=version.ToString();
        using var source=new Fixture(version);ModuleChecks.CreateArchives(source);
        var p=source.Session;int gen=p.Generation;

        // 0. A Batch randomization of moves before the templates (random, must follow the seed of each run).
        var tools=new GameMoveService(p);
        tools.ApplyMovePreview(tools.PreviewMoves(BatchAction.MoveRandomize,new BatchSettings{Seed=77,Stats=false,MoveTypes=true},tools.Entries.Select(e=>e.Id).ToArray()));

        // 1-3. Two different evolution CSVs, the first applied twice, and a move balance CSV: all outside the project.
        // B rewrites the route that A created (same target and method, another level): only the order tells the final level.
        string evoA=Csv(source,"mis_evoluciones.csv","Evolutions",new Dictionary<string,string>{["Source"]="1",["Target"]="25",["Method"]="4",["Level"]="22",["Argument"]="0"});
        string evoB=Csv(source,"evoluciones_extra.csv","Evolutions",new Dictionary<string,string>{["Source"]="1",["Target"]="25",["Method"]="4",["Level"]="30",["Argument"]="0"},new Dictionary<string,string>{["Source"]="4",["Target"]="7",["Method"]="4",["Level"]="30",["Argument"]="0"});
        string moveCsv=Csv(source,"balance_movimientos.csv","Moves",new Dictionary<string,string>{["Move"]="7",["Power"]="121",["Accuracy"]="90",["BattlePatch"]=""},new Dictionary<string,string>{["Move"]="9",["PP"]="31",["BattlePatch"]=""});
        ApplyEvolutionCsv(source,evoA);ApplyEvolutionCsv(source,evoB);ApplyEvolutionCsv(source,evoA,[1]);
        ApplyMoveCsv(source,moveCsv);
        // B. «Modificar Pokémon» with a stats CSV (deterministic, no randomization chosen).
        string statsCsv=Path.Combine(source.Root,"external-templates","estadisticas.csv");File.WriteAllText(statsCsv,"Entry,Pokemon,HP,ATK,DEF,SPA,SPD,SPE,Notes\n1,,120,110,100,90,80,70,Propias\n");
        p.ApplyPersonalPreview(p.PreviewPersonal(BatchAction.PersonalModify,new BatchSettings{PersonalTemplate=true,TemplatePath=statsCsv},p.Entries.Select(e=>e.Index).ToArray()));
        check(p.History.Read().Entries.Last().Parameters.GetValueOrDefault("TemplateKind")=="Stats"&&p.History.Read().Entries.Last().Parameters.ContainsKey("TemplateCSV"),game+" the stats template keeps its CSV and rules in the history");
        var history=p.History.Read();
        var evoEntries=history.Entries.Where(e=>e.Parameters.GetValueOrDefault("TemplateKind")=="Evolutions").ToArray();
        var moveEntry=history.Entries.Single(e=>e.Parameters.GetValueOrDefault("TemplateKind")=="Moves");
        check(evoEntries.Length==3&&evoEntries.All(e=>e.Parameters.ContainsKey("TemplateCSV")&&e.Parameters.ContainsKey("TemplateRules")&&e.Parameters.ContainsKey("TemplateRulesSha256")),game+" history keeps CSV text and normalized rules of each evolution template");
        // Rules, not output tables (existing contract): the before/after state is kept as file hashes.
        check(evoEntries.All(e=>e.Changes.Count==0&&e.Files.Count>0&&e.Files.All(x=>x.BeforeSha256!=x.AfterSha256))&&moveEntry.Files.Count>0,game+" template entries keep rules and before/after file hashes, not output tables");
        check(moveEntry.Parameters["TemplateFile"]=="balance_movimientos.csv"&&moveEntry.Parameters.ContainsKey("TemplateCSV")&&moveEntry.Parameters["ScopeAll"]=="true",game+" move balance history keeps its CSV, provenance and full scope");
        var route=EditorValues.Flatten(new GameEvolutionService(p).Read(1));string slot=route.First(v=>v.Key.EndsWith(".Species")&&v.Value==25).Key[..3];
        check(route[slot+(gen==6?"Argument":"Level")]==22&&route.Count(v=>v.Key.EndsWith(".Species")&&v.Value==25)==1,game+" A, B, A leaves the level of A: repeated templates matter by order");

        // 4. Manual edits after the templates.
        var evolution=new GameEvolutionService(p);var values=EditorValues.Flatten(evolution.Read(4));
        string targetField=values.First(v=>v.Value==7&&v.Key.EndsWith(".Species")).Key;values[targetField]=8;evolution.Save(4,values);
        var moves=new GameMoveService(p);moves.Save(9,moves.Read(9) with{Power=44});

        // 5. Selective undo: an extra template applied and reverted must not reach the recipe.
        string evoC=Csv(source,"evoluciones_descartadas.csv","Evolutions",new Dictionary<string,string>{["Source"]="10",["Target"]="11",["Method"]="4",["Level"]="5",["Argument"]="0"});
        byte[] beforeUndo=File.ReadAllBytes(ModuleChecks.PathFor(source,"evolution"));
        ApplyEvolutionCsv(source,evoC);var reverted=p.History.Read().Entries.Last();
        RestorePoints.Undo(p.History,source.Root,reverted.Id);
        check(File.ReadAllBytes(ModuleChecks.PathFor(source,"evolution")).SequenceEqual(beforeUndo),game+" undo restores the evolution table");

        // 6. Close and reopen: a new session and the exported history file.
        var reopened=Fixture.CreateSession(source.Game,source.Root,source.PersonalPath);
        string historyExport=Path.Combine(source.Root,"exports","historial.json");Directory.CreateDirectory(Path.GetDirectoryName(historyExport)!);reopened.History.Export(historyExport);

        // 7. Global Template from the history.
        var recipe=GlobalTemplateDocument.FromHistory(reopened.History.Read(),game,gen,null);
        var operations=ManualOperations.Read(recipe);
        var templates=operations.Where(o=>o["Kind"]!.GetValue<string>()==TemplateApplicationHistory.Kind).ToArray();
        check(templates.Length==4,game+" recipe keeps every effective template application (3 evolutions + 1 balance), none reverted");
        check(templates.Select(o=>o["Payload"]!["Source"]!["FileName"]!.GetValue<string>()).SequenceEqual(new[]{"mis_evoluciones.csv","evoluciones_extra.csv","mis_evoluciones.csv","balance_movimientos.csv"}),game+" template operations keep the history order and repeated applications");
        check(templates.All(o=>o["Payload"]!["Csv"] is not null&&o["Payload"]!["ContentSha256"] is not null),game+" template operations embed their rules");
        check(!recipe.Actions.Contains("evolutions.normalize")&&!recipe.Actions.Contains("moves.balance"),game+" custom templates never fall back to the bundled default action");
        int lastTemplate=Array.FindLastIndex(operations,o=>o["Kind"]!.GetValue<string>()==TemplateApplicationHistory.Kind);
        check(Array.FindIndex(operations,o=>o["Kind"]!.GetValue<string>()=="record")>lastTemplate&&Array.FindIndex(operations,o=>o["Kind"]!.GetValue<string>()=="move")>lastTemplate,game+" manual edits after the templates are ordered after them");
        check(operations[0]["Kind"]!.GetValue<string>()==HistoryOperationCapture.BatchKind&&operations[0]["Payload"]!["Action"]!.GetValue<string>()=="MoveRandomize"&&!recipe.Actions.Contains("moves.randomize"),game+" the Batch randomization is an ordered operation at its position (first)");
        var stats=operations.Single(o=>o["Kind"]!.GetValue<string>()==HistoryOperationCapture.BatchKind&&o["Payload"]!["Action"]!.GetValue<string>()=="PersonalModify");
        check(stats["Payload"]!["Template"]?["Csv"]?.GetValue<string>().Contains("120,110")==true,game+" the stats template travels inside its operation");
        check(!RecipeSequence.Has(recipe),game+" without a Global Template in the history the classic order is already the history order (no sequence needed)");
        check(recipe.HistoryCoverageNotes.Count==0,game+" nothing applied in this history is left without an equivalent");
        var fromFile=GlobalTemplateDocument.Load(historyExport,game,gen);
        check(ManualOperations.Read(fromFile).Count(o=>o["Kind"]!.GetValue<string>()==TemplateApplicationHistory.Kind)==4,game+" an exported history file gives the same template operations");

        // Options configured but never applied stay inert: no action selects them.
        NativeMasterBatchBridge.Capture(recipe,new MasterBatchState(BatchAction.Metronome,new BatchSettings(),0),gen);
        check(!NativeMasterBatchBridge.Selected(recipe,"Moves"),game+" remembered UI options never run in place of the applied history");
        check(NativeRecipeCompletion.TryComplete(reopened,recipe),game+" the history recipe completes as a native Batch recipe");

        string portable=Path.Combine(source.Root,"portable","receta.json");Directory.CreateDirectory(Path.GetDirectoryName(portable)!);recipe.Save(portable);
        string json=File.ReadAllText(portable);
        check(!json.Contains(source.Root,StringComparison.OrdinalIgnoreCase)&&!json.Contains(Path.GetTempPath().TrimEnd('\\'),StringComparison.OrdinalIgnoreCase),game+" the Global Template has no local path");

        // 8. Shareable profile.
        var profile=ShareableProfile.Create(reopened,recipe,"Perfil portátil","Autor","Evoluciones y balance propios");
        string profilePath=Path.Combine(source.Root,"portable","perfil"+ShareableProfile.Extension);profile.Save(profilePath);
        check(profile.Sections.Any(s=>s.Id=="manual/"+TemplateApplicationHistory.Kind)&&!profile.Omitted.Any(o=>o.What==TemplateApplicationHistory.Kind),game+" the profile carries the template operations");

        // 9. The original CSVs are removed.
        Directory.Delete(Path.Combine(source.Root,"external-templates"),true);
        check(!File.Exists(evoA)&&!File.Exists(moveCsv)&&!File.Exists(statsCsv),game+" original CSV files are gone");

        // 10-11. A clean, isolated project imports both files and reproduces the deterministic data.
        foreach(var (label,load) in new (string,Func<Fixture,GlobalTemplateDocument>)[]{
            ("Global Template",_=>GlobalTemplateDocument.Load(portable,game,gen)),
            ("perfil",target=>{var loaded=ShareableProfile.Load(profilePath);var report=loaded.Evaluate(target.Session);return loaded.Select(report,report.Sections.Where(r=>r.Selectable).Select(r=>r.Section.Id).ToArray());})})
        {
            var seeds=new[]{101,202};var results=new List<(byte[] Evolution,byte[][] Moves,byte[] Personal)>();
            foreach(int seed in seeds)
            {
                using var target=new Fixture(version);ModuleChecks.CreateArchives(target);
                var doc=load(target);
                ManualEditTemplate.ValidateSession(target.Session,doc);
                // 12. Batch sets one seed per ROM; the ordered operations run in history order with seeds derived from it.
                string? previous=Environment.GetEnvironmentVariable("DEFINITIVE_TEMPLATE_SEED");Environment.SetEnvironmentVariable("DEFINITIVE_TEMPLATE_SEED",seed.ToString());
                try{ManualEditTemplate.Apply(target.Session,doc);}finally{Environment.SetEnvironmentVariable("DEFINITIVE_TEMPLATE_SEED",previous);}
                results.Add((File.ReadAllBytes(ModuleChecks.PathFor(target,"evolution")),target.MoveRecords,File.ReadAllBytes(target.PersonalPath)));
                var replayed=target.Session.History.Read().Entries.Where(e=>e.Parameters.GetValueOrDefault("TemplateKind") is "Evolutions" or "Moves").ToArray();
                check(replayed.Length==4&&replayed.All(e=>e.Parameters.ContainsKey("TemplateCSV")),game+" "+label+": the replay records self-contained template entries again");
            }
            byte[] expected=File.ReadAllBytes(ModuleChecks.PathFor(source,"evolution"));
            check(results.All(r=>r.Evolution.SequenceEqual(expected)),game+" "+label+": evolution table identical to the source project (templates, repetition and manual edit)");
            var final=source.MoveRecords;
            Move Load(byte[] data)=>gen==7?new Move7(data):new Move6(data);
            check(results.All(r=>Load(r.Moves[7]).Power==121&&Load(r.Moves[7]).Accuracy==90&&Load(r.Moves[9]).PP==31&&Load(r.Moves[9]).Power==44),game+" "+label+": deterministic move values (balance + manual edit) reproduced with any seed");
            check(Load(final[7]).Power==121&&Load(final[9]).Power==44,game+" "+label+": source project holds the same deterministic values");
            check(Enumerable.Range(1,700).Any(i=>Load(results[0].Moves[i]).Type!=Load(results[1].Moves[i]).Type),game+" "+label+": the randomization follows each seed (different results)");
            check(results.All(r=>r.Personal.SequenceEqual(File.ReadAllBytes(source.PersonalPath))),game+" "+label+": Pokémon table identical to the source (stats template without its CSV)");
        }

        // 14. The source project and its history were not modified by exporting.
        check(p.History.Read().Entries.Count==reopened.History.Read().Entries.Count,game+" exporting does not write to the source history");
        var tampered=JsonNode.Parse(json)!.AsObject();
        var balance=tampered["ProgressiveApp"]!["ManualEdits"]!["Operations"]!.AsArray().Last(o=>o!["Kind"]!.GetValue<string>()==TemplateApplicationHistory.Kind)!["Payload"]!.AsObject();
        balance["Csv"]=balance["Csv"]!.GetValue<string>().Replace("121","122");
        reject(()=>GlobalTemplateDocument.Parse(tampered.ToJsonString(),game,gen),game+" a modified embedded CSV is rejected by its fingerprint");
    }

    /// <summary>Older histories and recipes: what is missing is reported, never invented; existing formats still load.</summary>
    private static void Compatibility(Action<bool,string> check)
    {
        using var f=new Fixture(GameVersion.USUM);ModuleChecks.CreateArchives(f);var p=f.Session;
        string csv=Csv(f,"antiguo.csv","Moves",new Dictionary<string,string>{["Move"]="7",["Power"]="99",["BattlePatch"]=""});
        ApplyMoveCsv(f,csv);
        var entry=p.History.Read().Entries.Last();
        var legacy=new Dictionary<string,string>(entry.Parameters);foreach(string key in new[]{"TemplateKind","TemplateCSV","TemplateFile","TemplateSha256","TemplateRules","TemplateRulesSha256"})legacy.Remove(key);
        var old=new HistoryDocument(2,"USUM","p",[entry with{Parameters=legacy,Changes=[]}]);
        var available=GlobalTemplateDocument.FromHistory(old,"USUM",7,null);
        check(ManualOperations.Read(available).Any(o=>o["Kind"]!.GetValue<string>()==TemplateApplicationHistory.Kind&&o["Payload"]!["Csv"]!.GetValue<string>().Contains("99")),"old balance entry embeds its CSV while the same file is still available");
        File.Delete(csv);
        var missing=GlobalTemplateDocument.FromHistory(old,"USUM",7,null);
        var reasons=missing.Section("ProgressiveApp")?["ManualEdits"]?["MissingHistoryPayloads"]?.AsArray().Select(n=>n!.GetValue<string>()).ToArray()??[];
        check(reasons.Length==1&&reasons[0].Contains("antiguo.csv"),"old balance entry without its CSV reports exactly what is missing");

        // Repeated action ids: the last parameters win and the collapse is reported.
        Dictionary<string,string> Action(string parameters)=>new Dictionary<string,string>{["ActionId"]="trainers.randomize",["ActionParameters"]=parameters};
        var repeated=new HistoryDocument(2,"USUM","p",[
            new HistoryEntry(Guid.NewGuid(),DateTimeOffset.UtcNow,"Entrenadores","Randomizar",[],Action("{\"Level\":1}"),[],"Action"),
            new HistoryEntry(Guid.NewGuid(),DateTimeOffset.UtcNow,"Entrenadores","Randomizar",[],Action("{\"Level\":2}"),[],"Action"),
            new HistoryEntry(Guid.NewGuid(),DateTimeOffset.UtcNow,"Varios","Acción sin receta",[],new Dictionary<string,string>{["Scope"]="All"},[],"Action")]);
        // Merged into a loaded recipe (classic semantics): the last parameters win and the collapse is reported.
        var collapsed=GlobalTemplateDocument.Empty("USUM",7);collapsed.MergeHistoryActions(repeated);
        var row=collapsed.Section("Actions")!.AsArray().Single(a=>a!["Id"]!.GetValue<string>()=="trainers.randomize");
        check(row!["Parameters"]!["Level"]!.GetValue<int>()==2,"repeated action keeps the parameters of its last application");
        check(collapsed.HistoryCoverageNotes.Count==2,"collapsed repetitions and actions without a recipe equivalent are reported");
        // From the history alone, an engine action without settings is reported instead of running with other settings.
        var alone=GlobalTemplateDocument.FromHistory(repeated,"USUM",7,null);
        check(!alone.Actions.Contains("trainers.randomize")&&alone.HistoryCoverageNotes.Any(n=>n.Contains("trainers.randomize"))&&!alone.CoverageComplete,"a history recipe never runs an action with settings it does not have; it is declared partial");

        // Remembered Batch options with a CSV path: the profile keeps the CSV, never the path.
        string stats=Csv(f,"balance_ui.csv","Moves",new Dictionary<string,string>{["Move"]="7",["Power"]="88",["BattlePatch"]=""});
        var doc=GlobalTemplateDocument.Empty("USUM",7);
        NativeMasterBatchBridge.Capture(doc,new MasterBatchState(BatchAction.MoveBalance,new BatchSettings{TemplatePath=stats},0),7);
        doc.SetSection("Actions",new JsonArray(new JsonObject{["Id"]="moves.balance",["Parameters"]=new JsonObject()}));
        var profile=ShareableProfile.Create(p,doc,"UI","","");
        string text=profile.ToJson();
        check(!text.Contains(f.Root,StringComparison.OrdinalIgnoreCase)&&text.Contains("balance_ui.csv"),"profile with a remembered balance CSV exports without the local path");
        File.Delete(stats);
        var selected=profile.Select(profile.Evaluate(p),["actions/moves"]);
        check(NativeMasterBatchBridge.Read(selected,"Moves") is {} state&&File.Exists(state.Settings.TemplatePath)&&File.ReadAllText(state.Settings.TemplatePath!).Contains("88"),"the embedded Batch CSV is used after the original was removed");

        // An existing recipe without the new fields keeps loading and validating as before.
        var plain=GlobalTemplateDocument.Empty("USUM",7);plain.SetSection("Actions",new JsonArray(new JsonObject{["Id"]="trainers.randomize",["Parameters"]=new JsonObject()}));
        var reparsed=GlobalTemplateDocument.Parse(plain.ToJson(),"USUM",7);
        check(reparsed.Actions.SequenceEqual(new[]{"trainers.randomize"})&&reparsed.HistoryCoverageNotes.Count==0,"recipes without template operations are unchanged");
    }
    /// <summary>X/Y native mechanics: the recipe built from the history carries their effective parameters in order, never a
    /// retired one, and keeps them only while the project really has them installed.</summary>
    private static void XyNativeMechanics(Action<bool,string> check)
    {
        using var f=new Fixture(GameVersion.XY);ModuleChecks.CreateArchives(f);
        HistoryEntry Entry(string module,string action,Dictionary<string,string> p,Guid? id=null)=>new(id??Guid.NewGuid(),DateTimeOffset.UtcNow,module,action,[],p,[],"Action");
        var mints=Entry("Mecánicas/CRO","Instalar mentas",new(){["ActionId"]=Gen6NatureMintService.ActionId});
        var icons=Entry("Mentas XY","Instalar iconos",new(){["ActionId"]=Gen6MintIconService.ActionId});
        var items=Entry("Persistent","Instalar",new(){["ActionId"]=GameGen6PersistentItemsService.ActionId,["Enable"]="1"});
        var capsOld=Entry("Player Level Caps","Instalar",new(){["ActionId"]=GameXYPlayerCapsService.ActionId,["Caps"]="12,25,32,34,37,42,48,59,65,68",["Enable"]="1"});
        var capsNew=Entry("Player Level Caps","Actualizar",new(){["ActionId"]=GameXYPlayerCapsService.ActionId,["Caps"]="16,30,37,45,47,52,65,78,82,85",["Enable"]="1"});
        var history=new HistoryDocument(2,"XY","p",[mints,icons,items,capsOld,capsNew]);
        var recipe=GlobalTemplateDocument.FromHistory(history,"XY",6,null);
        var rows=recipe.Section("Actions")!.AsArray().Select(a=>a!).ToArray();
        string[] ids=rows.Select(a=>a["Id"]!.GetValue<string>()).ToArray();
        var caps=rows.Single(a=>a["Id"]!.GetValue<string>()==GameXYPlayerCapsService.ActionId)["Parameters"]!;
        check(ids.Contains(GameGen6PersistentItemsService.ActionId)&&ids.Contains(GameXYPlayerCapsService.ActionId)&&ids.Contains(Gen6MintRecipeBridge.ActionIds[1])&&ids.Contains(Gen6MintRecipeBridge.ActionIds[2])
            &&caps["Caps"]!.GetValue<string>()=="16,30,37,45,47,52,65,78,82,85"&&caps["Sync"]!.GetValue<string>()=="none"&&ids.Count(i=>i==GameXYPlayerCapsService.ActionId)==1,
            "XyMechanics_TheRecipeCarriesTheEffectiveParametersOfTheLastApplication");
        check(!recipe.HistoryCoverageNotes.Any(n=>n.Contains("sin una configuración")),"XyMechanics_NothingIsReportedAsMissingAnyMore");
        Gen6MintRecipeBridge.ValidateDocument(recipe);
        // Retired: Enable=0 and undone entries leave the recipe.
        var retired=Entry("Persistent","Retirar",new(){["ActionId"]=GameGen6PersistentItemsService.ActionId,["Enable"]="0"});
        var noCaps=Entry("Player Level Caps","Retirar",new(){["ActionId"]=GameXYPlayerCapsService.ActionId,["Caps"]="",["Enable"]="0"});
        var without=GlobalTemplateDocument.FromHistory(new HistoryDocument(2,"XY","p",[items,capsNew,retired,noCaps,mints]),"XY",6,null);
        string[] left=without.Actions.ToArray();
        check(!left.Contains(GameGen6PersistentItemsService.ActionId)&&!left.Contains(GameXYPlayerCapsService.ActionId)&&left.Contains(Gen6MintRecipeBridge.ActionIds[1]),"XyMechanics_RetiredMechanicsAreNotInTheRecipe");
        var undo=Entry("Deshacer","Deshacer",new(){["UndoOf"]=items.Id.ToString()});
        var undone=GlobalTemplateDocument.FromHistory(new HistoryDocument(2,"XY","p",[items,mints,undo]),"XY",6,null);
        check(!undone.Actions.Contains(GameGen6PersistentItemsService.ActionId)&&undone.Actions.Contains(Gen6MintRecipeBridge.ActionIds[1]),"XyMechanics_AnUndoneInstallationIsNotInTheRecipe");
        // An entry alone does not prove the installation: a project without the mechanics drops them and says so.
        recipe.VerifyCoverage(f.Session);
        check(!recipe.Actions.Any(id=>Gen6MintRecipeBridge.ActionIds.Contains(id))&&recipe.HistoryCoverageNotes.Count(n=>n.Contains("no se incluyó en la receta"))==4&&!recipe.CoverageComplete,
            "XyMechanics_AMechanicNotInstalledInTheProjectIsReportedAndNotDeclared");
        // Other (non X/Y) recipes are unchanged.
        check(GlobalTemplateDocument.FromHistory(new HistoryDocument(2,"USUM","p",[]),"USUM",7,null).Actions.Count==0,"XyMechanics_OtherGamesAreNotAffected");
    }
}
