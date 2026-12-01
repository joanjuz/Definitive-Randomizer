using System.IO;
using System.Text.Json.Nodes;
using pk3DS.Core;
using pk3DS.Core.Structures;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

/// <summary>Ordered history recipes: dependencies between operations, coverage and the original engine's step execution.</summary>
internal static partial class PortableHistoryChecks
{
    private static string Types(Fixture f,string name,IEnumerable<int> moves,int type)
    {
        var rows=moves.Select(m=>new Dictionary<string,string>{["Move"]=m.ToString(),["Type"]=type.ToString(),["BattlePatch"]=""}).ToArray();
        return Csv(f,name,"Moves",rows[0],rows[1..]);
    }
    private static void Replay(GameProjectSession target,GlobalTemplateDocument doc,int seed)
    {
        string? previous=Environment.GetEnvironmentVariable("DEFINITIVE_TEMPLATE_SEED");Environment.SetEnvironmentVariable("DEFINITIVE_TEMPLATE_SEED",seed.ToString());
        try{ManualEditTemplate.ValidateSession(target,doc);ManualEditTemplate.Apply(target,doc);}finally{Environment.SetEnvironmentVariable("DEFINITIVE_TEMPLATE_SEED",previous);}
    }

    /// <summary>
    /// E1-E5: deterministic templates and randomizations interleaved and repeated replay in history order, so a later
    /// operation works on what the earlier one produced; undoing the last one rebuilds the effective sequence.
    /// </summary>
    private static void Order(GameVersion version,Action<bool,string> check)
    {
        string game=version.ToString();
        using var source=new Fixture(version);ModuleChecks.CreateArchives(source);var p=source.Session;int gen=p.Generation;
        Move L(byte[] d)=>gen==7?new Move7(d):new Move6(d);
        int[] early=Enumerable.Range(40,20).ToArray(),late=Enumerable.Range(60,20).ToArray();
        void Randomize(int seed){var m=new GameMoveService(p);m.ApplyMovePreview(m.PreviewMoves(BatchAction.MoveRandomize,new BatchSettings{Seed=seed,MoveTypes=true},m.Entries.Select(e=>e.Id).ToArray()));}
        Randomize(11);                                                   // R1
        ApplyMoveCsv(source,Types(source,"tipos_antes.csv",early,6));    // T: before R2
        Randomize(12);                                                   // R2: works on T's result
        ApplyMoveCsv(source,Types(source,"tipos_despues.csv",late,7));   // U: after the last randomization
        string stats=Path.Combine(source.Root,"external-templates","stats.csv");
        File.WriteAllText(stats,"Entry,Pokemon,HP,ATK,DEF,SPA,SPD,SPE,Notes\n"+string.Concat(Enumerable.Range(1,10).Select(i=>i+",,120,110,100,90,80,70,\n")));
        p.ApplyPersonalPreview(p.PreviewPersonal(BatchAction.PersonalModify,new BatchSettings{PersonalTemplate=true,TemplatePath=stats},p.Entries.Select(e=>e.Index).ToArray()));  // S
        p.ApplyPersonalPreview(p.PreviewPersonal(BatchAction.PersonalRandomize,new BatchSettings{Seed=13,Stats=true},p.Entries.Select(e=>e.Index).ToArray()));            // P over S
        var recipe=GlobalTemplateDocument.FromHistory(p.History.Read(),game,gen,null);
        var kinds=ManualOperations.Read(recipe).Select(o=>o["Kind"]!.GetValue<string>()+":"+(o["Payload"]!["Action"]?.GetValue<string>()??o["Payload"]!["Source"]?["FileName"]?.GetValue<string>())).ToArray();
        check(kinds.SequenceEqual(new[]{"batch-action:MoveRandomize","template-csv:tipos_antes.csv","batch-action:MoveRandomize","template-csv:tipos_despues.csv","batch-action:PersonalModify","batch-action:PersonalRandomize"}),game+" E4: repeated randomizations and the templates between them are all kept, in history order");
        Directory.Delete(Path.Combine(source.Root,"external-templates"),true);
        // E5: undo the last randomization now (restore points keep only the most recent ones); the effective sequence ends with the stats template.
        RestorePoints.Undo(p.History,source.Root,p.History.Read().Entries.Last().Id);
        var undone=GlobalTemplateDocument.FromHistory(p.History.Read(),game,gen,null);
        bool StatsAre(GameProjectSession s,int species){var v=s.ReadPersonal(species);return v.HP==120&&v.Attack==110&&v.Defense==100&&v.SpecialAttack==90&&v.SpecialDefense==80&&v.Speed==70;}
        foreach(int seed in new[]{21,22})
        {
            using var target=new Fixture(version);ModuleChecks.CreateArchives(target);Replay(target.Session,recipe,seed);var m=target.MoveRecords;
            check(!early.All(i=>L(m[i]).Type==6),game+" E1/E4: a template applied before a randomization is randomized again in the replay (seed "+seed+")");
            check(late.All(i=>L(m[i]).Type==7),game+" E3: a template applied after the randomization keeps its values (seed "+seed+")");
            check(!Enumerable.Range(1,10).All(i=>StatsAre(target.Session,i)),game+" E2: the Pokémon randomization works on the stats template's values (seed "+seed+")");
        }
        check(!ManualOperations.Read(undone).Any(o=>o["Payload"]!["Action"]?.GetValue<string>()=="PersonalRandomize"),game+" E5: the undone randomization leaves the recipe");
        using var after=new Fixture(version);ModuleChecks.CreateArchives(after);Replay(after.Session,undone,23);
        check(Enumerable.Range(1,10).All(i=>StatsAre(after.Session,i))&&File.ReadAllBytes(after.PersonalPath).SequenceEqual(File.ReadAllBytes(source.PersonalPath)),game+" E5/E10: after undo the Pokémon table equals the source project, without the CSV");
    }

    /// <summary>E9 and C: what cannot be reproduced is removed, reported and makes the recipe and the profile partial.</summary>
    private static void Coverage(Action<bool,string> check)
    {
        using var f=new Fixture(GameVersion.USUM);ModuleChecks.CreateArchives(f);var p=f.Session;
        string file=Path.Combine(f.Root,"options.bin");File.WriteAllBytes(file,[1]);
        // A trainer randomization recorded without its template: there is no safe equivalent.
        p.History.Commit([new FileChange(file,[1],[2])],"Entrenadores","Randomizar Entrenadores",[],new Dictionary<string,string>{{"Scope","All"},{"ActionId","trainers.randomize"},{"Controls","{\"NUD_LevelBoost\":125}"}});
        var shadow=p.PreviewPersonal(BatchAction.BanTrappingAbilities,new BatchSettings(),p.Entries.Select(e=>e.Index).ToArray());
        p.ApplyPersonalPreview(shadow);
        var recipe=GlobalTemplateDocument.FromHistory(p.History.Read(),"USUM",7,null);recipe.VerifyCoverage(p);
        check(!ManualOperations.Read(recipe).Any(o=>o["Kind"]!.GetValue<string>()==HistoryOperationCapture.EditorKind)&&recipe.HistoryCoverageNotes.Any(n=>n.Contains("Entrenadores"))&&!recipe.CoverageComplete,"E9: an editor randomization without its settings is removed and reported; the recipe is partial");
        check(ManualOperations.Read(recipe).Any(o=>o["Payload"]!["Action"]?.GetValue<string>()=="BanTrappingAbilities"),"C: «Excluir Shadow Tag y Arena Trap» is reproduced as an ordered deterministic operation");
        var profile=ShareableProfile.Create(p,recipe,"Parcial","","");
        check(profile.Partial&&profile.Omitted.Any(o=>o.What=="historial"),"E9: the profile declares itself partial and lists what is left out");
    }

    /// <summary>
    /// A: operations before and after a Global Template application. The recipe becomes ordered and the original engine
    /// runs it step by step through the real application path (LegacyBatch on a synthetic project).
    /// </summary>
    private static async Task Interleaved(Action<bool,string> check)
    {
        using var source=new Fixture(GameVersion.USUM);ModuleChecks.CreateArchives(source);GlobalApplicationChecks.PrepareOpenable(source);var p=source.Session;
        int[] early=Enumerable.Range(40,20).ToArray(),late=Enumerable.Range(60,20).ToArray();
        ApplyMoveCsv(source,Types(source,"antes_del_global.csv",early,6));
        var global=GlobalTemplateDocument.Empty("USUM",7);
        NativeMasterBatchBridge.Capture(global,new MasterBatchState(BatchAction.MoveRandomize,new BatchSettings{MoveTypes=true},0),7);
        global.SetSection("Actions",new JsonArray(new JsonObject{["Id"]="moves.randomize",["Parameters"]=new JsonObject()}));
        using(var preview=await new GlobalTemplateApplication(p).PreviewAsync(global))new GlobalTemplateApplication(p).Apply(preview);
        ApplyMoveCsv(source,Types(source,"despues_del_global.csv",late,7));
        var recipe=GlobalTemplateDocument.FromHistory(p.History.Read(),"USUM",7,null);
        var steps=recipe.Section("ProgressiveApp")?["Sequence"]?["Steps"]?.AsArray().Select(s=>s!["Kind"]!.GetValue<string>()).ToArray()??[];
        check(steps.SequenceEqual(new[]{"operations","actions","operations"})&&recipe.Actions.Contains(RecipeSequence.Marker),"A: a template before a Global Template makes the recipe ordered (operations, actions, operations)");
        Directory.Delete(Path.Combine(source.Root,"external-templates"),true);
        string saved=Path.Combine(source.Root,"portable","ordenada.json");Directory.CreateDirectory(Path.GetDirectoryName(saved)!);recipe.Save(saved);
        using var target=new Fixture(GameVersion.USUM);ModuleChecks.CreateArchives(target);GlobalApplicationChecks.PrepareOpenable(target);
        var loaded=GlobalTemplateDocument.Load(saved,"USUM",7);
        using(var preview=await new GlobalTemplateApplication(target.Session).PreviewAsync(loaded))new GlobalTemplateApplication(target.Session).Apply(preview);
        var m=target.MoveRecords;
        check(!early.All(i=>new Move7(m[i]).Type==6)&&late.All(i=>new Move7(m[i]).Type==7),"A: the original engine runs the steps in order: the Global Template randomizes the earlier template, the later one keeps its values");
        check(BatchRomExecution.Supports(RecipeSequence.Marker),"8: this version runs ordered recipes; earlier ones reject the marker action");
    }
}
