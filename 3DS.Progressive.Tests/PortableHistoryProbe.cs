using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

/// <summary>
/// Private real-copy probe for portable history. It only writes to the copies and folders it is given and never to
/// the clean extraction or to the user's templates. Stages run in separate processes so the import starts from a clean
/// state directory, without the templates or the history of the source project.
///   export &lt;work&gt; &lt;source copy&gt; &lt;evolutions CSV&gt; &lt;second evolutions CSV&gt; &lt;moves CSV&gt;
///   import &lt;work&gt; &lt;clean copy&gt; recipe|profile
///   batch  &lt;work&gt; &lt;clean copy&gt; &lt;new output folder&gt;
/// Uses only APIs that also exist before the change, so the same probe reproduces the defect on the previous code.
/// </summary>
internal static class PortableHistoryProbe
{
    // Tables whose bytes must be reproduced exactly; Personal is randomized and must follow the seed.
    private static readonly string[] Deterministic=["evolution","move"];
    private static string Hash(byte[] b)=>Convert.ToHexString(SHA256.HashData(b));
    private static string Hash(string path){using var s=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(s));}
    private static string Garc(GameProjectSession s,string name)=>Path.Combine(s.GameConfiguration.RomFS,s.GameConfiguration.GetGARCFileName(name));
    private static void State(string work,string name){string dir=Path.Combine(work,"state-"+name);Directory.CreateDirectory(dir);Environment.SetEnvironmentVariable("PROGRESSIVE_STATE_DIR",dir);}
    private static void Report(string work,string stage,JsonObject data)
    {
        string path=Path.Combine(work,"out","report-"+stage+".json");Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path,data.ToJsonString(new JsonSerializerOptions{WriteIndented=true}));Console.WriteLine(data.ToJsonString(new JsonSerializerOptions{WriteIndented=true}));
    }
    private static JsonObject Tables(GameProjectSession s)
    {
        var node=new JsonObject();foreach(string name in Deterministic.Append("personal"))node[name]=Hash(Garc(s,name));
        // Move descriptions (Spanish text bank) and Battle.cro carry the rest of a move template.
        node["gametext-es"]=Hash(Path.Combine(s.GameConfiguration.RomFS,s.GameConfiguration.GetGARCReference("gametext").GetRelativeGARC(6).Reference));
        node["Battle.cro"]=Hash(Path.Combine(s.GameConfiguration.RomFS,"Battle.cro"));
        // The interleaved Global Template installs a deterministic code patch.
        node["code.bin"]=Hash(Directory.EnumerateFiles(s.GameConfiguration.ExeFS).Single(f=>Path.GetFileName(f).TrimStart('.').Equals("code.bin",StringComparison.OrdinalIgnoreCase)));
        return node;
    }
    private static readonly string[] Compared=["evolution","move","gametext-es","Battle.cro","code.bin"];

    internal static void Run(string[] args,Action<bool,string> strict)
    {
        // Every expectation is reported (and the report written) before the stage fails.
        var failures=new List<string>();
        void check(bool ok,string name){if(ok)strict(true,name);else{Console.WriteLine("FAIL: "+name);failures.Add(name);}}
        switch(args[1])
        {
            case "export":Export(args[2],args[3],args[4],args[5],args[6],check);break;
            case "import":Import(args[2],args[3],args[4],check);break;
            case "batch":Batch(args[2],args[3],args[4],check);break;
            default:throw new ArgumentException("Etapa desconocida: "+args[1]);
        }
        strict(failures.Count==0,"Portable history probe "+args[1]+": "+string.Join("; ",failures));
    }

    private static void Export(string work,string source,string evolutions,string second,string moves,Action<bool,string> check)
    {
        Directory.CreateDirectory(work);State(work,"source");
        // The probe works on copies of the user's templates; the copies are removed before the import.
        string templates=Path.Combine(work,"templates");Directory.CreateDirectory(templates);
        var originals=new JsonObject();
        string Copy(string path,string name){originals[path]=Hash(path);string target=Path.Combine(templates,name);File.Copy(path,target,false);return target;}
        string evoA=Copy(evolutions,"evoluciones_propietario.csv"),evoB=Copy(second,"evoluciones_segundo.csv"),moveCsv=Copy(moves,"movimientos_propietario.csv");

        var s=GameProjectSession.Open(source,false);var report=new JsonObject{["Source"]="copia privada",["Game"]=s.GameName,["Before"]=Tables(s)};
        // B. A stats template (its CSV is removed later with the others), then a randomization that works on its values.
        string stats=Path.Combine(templates,"estadisticas_prueba.csv");
        File.WriteAllText(stats,"Entry,Pokemon,HP,ATK,DEF,SPA,SPD,SPE,Notes\n1,,60,62,63,80,80,60,Prueba\n4,,49,62,43,70,55,75,Prueba\n7,,54,58,75,50,74,43,Prueba\n");
        s.ApplyPersonalPreview(s.PreviewPersonal(BatchAction.PersonalModify,new BatchSettings{PersonalTemplate=true,TemplatePath=stats},s.Entries.Select(e=>e.Index).ToArray()));
        var personal=s.PreviewPersonal(BatchAction.PersonalRandomize,new BatchSettings{Seed=4242,Types=true,Abilities=true},s.Entries.Select(e=>e.Index).ToArray());s.ApplyPersonalPreview(personal);
        // 1. Owner's evolution CSV.
        var evo=new GameEvolutionService(s);var all=evo.Entries.Select(e=>e.Id).ToArray();
        evo.Apply(evo.PreviewTemplate(evoA,all));
        // A. A Global Template applied between operations (deterministic code patch): the recipe becomes ordered.
        var global=GlobalTemplateDocument.Empty(s.GameName,s.Generation);
        global.SetSection("Actions",new JsonArray(new JsonObject{["Id"]=Gen7Adjustments.ObedienceActionId,["Parameters"]=new JsonObject()}));
        using(var preview=new GlobalTemplateApplication(s).PreviewAsync(global).GetAwaiter().GetResult())new GlobalTemplateApplication(s).Apply(preview);
        s=GameProjectSession.Open(source,false);
        // 2-3. A second evolution CSV on the same module, then the owner's move balance CSV.
        evo=new GameEvolutionService(s);evo.Apply(evo.PreviewTemplate(evoB,all));
        var mv=new GameMoveService(s);
        mv.ApplyMovePreview(mv.PreviewMoves(BatchAction.MoveBalance,new BatchSettings{Seed=0,TemplatePath=moveCsv,BattlePatches=true,MoveDescriptions=true},mv.Entries.Select(e=>e.Id).ToArray()));
        // 4. Manual edits afterwards.
        mv=new GameMoveService(s);mv.Save(1,mv.Read(1) with{Power=mv.Read(1).Power+5});
        evo=new GameEvolutionService(s);var bulbasaur=EditorValues.Flatten(evo.Read(1));bulbasaur["E0.Level"]=18;evo.Save(1,bulbasaur);
        // 5. A manual edit that is undone must not reach the recipe.
        mv=new GameMoveService(s);mv.Save(2,mv.Read(2) with{Power=150});
        var undone=s.History.Read().Entries.Last();RestorePoints.Undo(s.History,s.ProjectRoot,undone.Id);
        // 6. Close and reopen.
        s=GameProjectSession.Open(source,false);
        report["Expected"]=Tables(s);
        var history=s.History.Read();report["HistoryEntries"]=history.Entries.Count;
        report["HistoryTemplateEntries"]=new JsonArray(history.Entries.Where(e=>e.Parameters.ContainsKey("TemplateFile")||e.Action=="Balance y templates").Select(e=>(JsonNode)new JsonObject{["Action"]=e.Action,["HasCsv"]=e.Parameters.ContainsKey("TemplateCSV"),["File"]=e.Parameters.GetValueOrDefault("TemplateFile")??""}).ToArray());
        string sourceHistory=Hash(JsonSerializer.SerializeToUtf8Bytes(history));
        // 7. Global Template from the history, then 8. a shareable profile.
        string output=Path.Combine(work,"out");Directory.CreateDirectory(output);
        var recipe=GlobalTemplateDocument.FromHistory(history,s.GameName,s.Generation,null);
        recipe.VerifyCoverage(s);
        report["RecipeSteps"]=new JsonArray((recipe.Section("ProgressiveApp")?["Sequence"]?["Steps"]?.AsArray()??[]).Select(x=>(JsonNode)JsonValue.Create(x!["Kind"]!.GetValue<string>()+(x["Keys"] is JsonArray k?"×"+k.Count:""))!).ToArray());
        report["RecipeCoverageComplete"]=recipe.CoverageComplete;
        report["RecipeCompletes"]=NativeRecipeCompletion.TryComplete(s,recipe);
        string recipePath=Path.Combine(output,"receta_historial.json");recipe.Save(recipePath);s.History.Export(Path.Combine(output,"historial.json"));
        string json=File.ReadAllText(recipePath);
        report["RecipeActions"]=new JsonArray(recipe.Actions.Select(a=>(JsonNode)JsonValue.Create(a)!).ToArray());
        report["RecipeOperations"]=new JsonArray(ManualOperations.Read(recipe).Select(o=>(JsonNode)JsonValue.Create(o["Kind"]!.GetValue<string>())!).ToArray());
        report["RecipeEmbedsOwnerEvolutionRows"]=json.Contains(File.ReadLines(evoA).Skip(1).First().Split(',')[0]+",",StringComparison.Ordinal)&&json.Contains("Csv",StringComparison.Ordinal);
        report["RecipeMentionsTemplateFolder"]=json.Contains(templates,StringComparison.OrdinalIgnoreCase)||json.Contains(templates.Replace("\\","\\\\"),StringComparison.OrdinalIgnoreCase);
        report["RecipeCoverage"]=JsonNode.Parse(json)?["ProgressiveApp"]?["HistoryCoverage"]?.DeepClone();
        report["RecipeMissing"]=JsonNode.Parse(json)?["ProgressiveApp"]?["ManualEdits"]?["MissingHistoryPayloads"]?.DeepClone();
        try
        {
            var profile=ShareableProfile.Create(s,recipe,"Perfil portátil","","Templates del propietario, ediciones y randomización");
            profile.Save(Path.Combine(output,"perfil"+ShareableProfile.Extension));
            report["Profile"]=new JsonObject{["Sections"]=new JsonArray(profile.Sections.Select(x=>(JsonNode)JsonValue.Create(x.Id)!).ToArray()),["Omitted"]=new JsonArray(profile.Omitted.Select(o=>(JsonNode)JsonValue.Create(o.What+" × "+o.Count+": "+o.Reason)!).ToArray())};
        }
        catch(Exception e){report["Profile"]="ERROR: "+e.Message;}
        // 14. Exporting did not touch the source project, its history or the user's templates.
        var after=GameProjectSession.Open(source,false);
        check(Hash(JsonSerializer.SerializeToUtf8Bytes(after.History.Read()))==sourceHistory&&Tables(after).ToJsonString()==report["Expected"]!.ToJsonString(),"Exporting left the source project and its history unchanged");
        check(originals.All(p=>Hash(p.Key)==p.Value!.GetValue<string>()),"The user's template files were only read");
        Report(work,"export",report);
    }

    private static JsonObject Expected(string work,string node="Expected")=>JsonNode.Parse(File.ReadAllText(Path.Combine(work,"out","report-export.json")))![node]!.AsObject();

    private static void Import(string work,string target,string kind,Action<bool,string> check)
    {
        State(work,"import-"+kind);
        check(!Directory.Exists(Path.Combine(work,"templates")),"The template copies are absent during the import");
        var s=GameProjectSession.Open(target,false);
        check(s.History.Read().Entries.Count==0,"The clean copy starts without history");
        GlobalTemplateDocument recipe;
        if(kind=="recipe")recipe=GlobalTemplateDocument.Load(Path.Combine(work,"out","receta_historial.json"),s.GameName,s.Generation);
        else
        {
            var profile=ShareableProfile.Load(Path.Combine(work,"out","perfil"+ShareableProfile.Extension));var evaluation=profile.Evaluate(s);
            recipe=profile.Select(evaluation,evaluation.Sections.Where(r=>r.Selectable).Select(r=>r.Section.Id).ToArray());
        }
        var report=new JsonObject{["Kind"]=kind,["Actions"]=new JsonArray(recipe.Actions.Select(a=>(JsonNode)JsonValue.Create(a)!).ToArray())};
        // The application path of «Global Template»: preview in an isolated workspace, then apply to the project.
        using(var preview=new GlobalTemplateApplication(s).PreviewAsync(recipe).GetAwaiter().GetResult())
        {report["PreviewSeed"]=preview.Seed;report["PreviewWarnings"]=new JsonArray(preview.Warnings.Select(w=>(JsonNode)JsonValue.Create(w)!).ToArray());new GlobalTemplateApplication(s).Apply(preview);}
        s=GameProjectSession.Open(target,false);
        var actual=Tables(s);var expected=Expected(work);report["Actual"]=actual.DeepClone();
        foreach(string table in Compared)
        {
            bool same=actual[table]!.GetValue<string>()==expected[table]!.GetValue<string>();report["Same-"+table]=same;
            check(same,kind+": "+table+" reproduced byte for byte without the original CSVs");
        }
        string clean=Expected(work,"Before")["personal"]!.GetValue<string>();report["PersonalRandomized"]=actual["personal"]!.GetValue<string>()!=clean;
        check(actual["personal"]!.GetValue<string>()!=clean&&actual["personal"]!.GetValue<string>()!=expected["personal"]!.GetValue<string>(),kind+": the Pokémon randomization of the history ran again with a new seed");
        Report(work,"import-"+kind,report);
    }

    private static void Batch(string work,string target,string output,Action<bool,string> check)
    {
        State(work,"batch");
        var s=GameProjectSession.Open(target,false);var expected=Expected(work);var report=new JsonObject();var personals=new List<string>();
        for(int run=1;run<=2;run++)
        {
            string folder=Path.Combine(output,"run"+run);Directory.CreateDirectory(folder);
            var journal=new BatchRomExecution(s).RunAsync(new RomBatchOptions(Path.Combine(work,"out","receta_historial.json"),folder,"p1",1,true,false,true),_=>{}).GetAwaiter().GetResult();
            var rom=journal.Roms.Single();report["Run"+run+"Seed"]=rom.Seed;report["Run"+run+"Rom"]=rom.Sha256;
            // The editable project of this ROM (KeepEditableProjects) holds the staged result.
            string editable=Path.Combine(folder,"p1_01_Project");
            var built=GameProjectSession.Open(editable,false);var tables=Tables(built);report["Run"+run]=tables.DeepClone();
            foreach(string table in Compared)check(tables[table]!.GetValue<string>()==expected[table]!.GetValue<string>(),"Batch run "+run+": "+table+" keeps the deterministic modifications");
            personals.Add(tables["personal"]!.GetValue<string>());
            // Re-extraction is only repeated on request (PORTABLE_PROBE_REEXTRACT=1): the rebuild path itself is not under test.
            if(run==1&&Environment.GetEnvironmentVariable("PORTABLE_PROBE_REEXTRACT")=="1")
            {
                // 13. Rebuilt ROM → new extraction → same files as the staged project.
                var staged=Manifest(built.GameConfiguration.RomFS);
                Directory.Delete(editable,true);
                string extracted=Path.Combine(folder,"reextraido");
                new GameRomExtractionService().ExtractAsync(rom.File,extracted).GetAwaiter().GetResult();
                var again=GameProjectSession.Open(extracted,false);var reread=Manifest(again.GameConfiguration.RomFS);
                bool exact=staged.Count==reread.Count&&staged.All(p=>reread.TryGetValue(p.Key,out var h)&&h==p.Value);
                report["ReextractionFiles"]=reread.Count;report["ReextractionByteExact"]=exact;
                check(exact,"Batch run 1: the re-extracted RomFS matches the staged project file by file");
                foreach(string table in Compared)check(Tables(again)[table]!.GetValue<string>()==expected[table]!.GetValue<string>(),"Batch run 1 re-extracted: "+table+" keeps the deterministic modifications");
                Directory.Delete(extracted,true);File.Delete(rom.File);
            }
            else{Directory.Delete(editable,true);File.Delete(rom.File);}
        }
        check(report["Run1Seed"]?.ToString()!=report["Run2Seed"]?.ToString()&&personals[0]!=personals[1],"Two Batch runs used different seeds and produced different random data");
        Report(work,"batch",report);
    }
    private static Dictionary<string,string> Manifest(string root)=>Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories)
        .ToDictionary(p=>Path.GetRelativePath(root,p).Replace('\\','/'),Hash,StringComparer.OrdinalIgnoreCase);
}
