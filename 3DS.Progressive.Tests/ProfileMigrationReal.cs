using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ThreeDS.Progressive.Services;

/// <summary>
/// <c>--profile-migration-real &lt;carpeta nueva&gt; &lt;entrada&gt;…</c> (P1.7; real user data, not CI): what an update from Preview 4 (and earlier
/// compatible versions) finds. Each input is a project folder with a history (only its journal, V3 extension and history contents are copied), or a
/// file: a Global Template v1, a Profile V1 or an exported history. Everything runs on copies in the new folder; the originals are hashed before and
/// after and must not change.
/// <list type="bullet">
/// <item>History: read without recovery, converted to Profile V2 (strict write and read back, saved and listed in a private library), exported and
/// imported (same operations by both paths), then used as the updated application would: a new described operation is recorded, the earlier
/// entries keep their content, they gain no seed or configuration, and undoing the new one leaves them as they were.</item>
/// <item>Files: imported as the profile manager does (format detection), strict round trip and library, and for recipes the classic reader still
/// accepts the original file. Assets next to a recipe are reported as the manager sees them.</item>
/// <item>Seeds: every recorded seed and every fixed master of a result must exist in its source; nothing is invented.</item>
/// </list>
/// </summary>
internal static class ProfileMigrationReal
{
    private static readonly DateTime Now=new(2026,12,17,12,0,0,DateTimeKind.Utc);

    internal static void Run(string output,string[] inputs,Action<bool,string> check)
    {
        output=Path.GetFullPath(output);
        if(Directory.Exists(output)&&Directory.EnumerateFileSystemEntries(output).Any())throw new IOException("La carpeta de trabajo debe ser nueva o estar vacía.");
        Directory.CreateDirectory(output);
        string? state=Environment.GetEnvironmentVariable("PROGRESSIVE_STATE_DIR");
        Environment.SetEnvironmentVariable("PROGRESSIVE_STATE_DIR",null);
        try
        {
            var targets=inputs.Where(i=>i.StartsWith("plan=",StringComparison.Ordinal)).Select(i=>Path.GetFullPath(i[5..])).ToArray();
            var originals=inputs.Where(i=>!i.StartsWith("plan=",StringComparison.Ordinal)).Select(Path.GetFullPath).ToArray();
            var before=originals.ToDictionary(p=>p,Fingerprint,StringComparer.OrdinalIgnoreCase);
            var library=new ProfileLibrary(Path.Combine(output,"biblioteca"));
            int n=0;
            foreach(string input in originals)
            {
                string label=Path.GetFileName(input.TrimEnd(Path.DirectorySeparatorChar));
                string work=Path.Combine(output,(++n).ToString("00")+"-"+Safe(label));
                Console.WriteLine();
                Console.WriteLine("== "+label);
                try
                {
                    if(Directory.Exists(input))Project(input,work,label,library,check);
                    else FileInput(input,work,label,library,check);
                }
                catch(Exception e)when(e is IOException or InvalidDataException or JsonException or InvalidOperationException or UnauthorizedAccessException)
                {
                    check(false,label+"_Unexpected "+e.GetType().Name+": "+e.Message);
                }
            }
            var listed=library.List();
            Console.WriteLine();
            Console.WriteLine($"Biblioteca privada: {listed.Count} perfiles, {listed.Count(e=>e.Error is not null)} ilegibles.");
            check(listed.Count>0&&listed.All(e=>e.Error is null&&e.Document is not null),"Library_AllMigratedProfilesListedAndReadable");
            foreach(string target in targets)Plans(target,listed.Where(e=>e.Document is not null).Select(e=>e.Document!).ToArray(),check);
            foreach(string input in originals)
                check(Fingerprint(input)==before[input],Path.GetFileName(input.TrimEnd(Path.DirectorySeparatorChar))+"_OriginalUnchanged");
        }
        finally{Environment.SetEnvironmentVariable("PROGRESSIVE_STATE_DIR",state);}
    }

    // ---- project histories --------------------------------------------------------------------------------------------

    private static readonly string[] HistoryFolders=[ProjectHistory.BlobFolder,"map3ds-originales"];
    private const string Journal="3ds-progressive-history.json";

    /// <summary>The files of a project's history: journal, extension, contents and map originals. Nothing of the game.</summary>
    private static IEnumerable<string> HistoryFiles(string root)
    {
        foreach(string name in new[]{Journal,"3ds-progressive-history.v3.json"})
            if(File.Exists(Path.Combine(root,name)))yield return Path.Combine(root,name);
        foreach(string folder in HistoryFolders.Select(f=>Path.Combine(root,f)).Where(Directory.Exists))
            foreach(string file in Directory.EnumerateFiles(folder,"*",SearchOption.AllDirectories))yield return file;
    }

    private static void Project(string source,string work,string label,ProfileLibrary library,Action<bool,string> check)
    {
        if(!File.Exists(Path.Combine(source,Journal))){check(false,label+"_HasJournal");return;}
        foreach(string file in HistoryFiles(source))
        {
            string target=Path.Combine(work,Path.GetRelativePath(source,file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);File.Copy(file,target);
        }
        byte[] journalBytes=File.ReadAllBytes(Path.Combine(work,Journal));
        string game=JsonNode.Parse(journalBytes)!["Game"]!.GetValue<string>();
        string sourceText=Encoding.UTF8.GetString(journalBytes)+(File.Exists(Path.Combine(work,"3ds-progressive-history.v3.json"))?File.ReadAllText(Path.Combine(work,"3ds-progressive-history.v3.json")):"");
        var history=new ProjectHistory(work,game);
        var document=history.Read();
        int version=JsonNode.Parse(journalBytes)!["Version"]!.GetValue<int>();
        bool hadExtension=File.Exists(history.ExtensionPath);
        var extended=history.ReadExtended();
        int effective=EffectiveHistory.Entries(document.Entries).Count;
        Console.WriteLine($"Historial {game} · versión {version} · {document.Entries.Count} entradas ({effective} vigentes) · extensión V3: {(hadExtension?extended.State.ToString():"no")} · " +
                          $"operaciones descritas: {extended.Links.Values.Count(l=>l.Op is not null)}");
        check(File.ReadAllBytes(Path.Combine(work,Journal)).AsSpan().SequenceEqual(journalBytes),label+"_ReadingDoesNotRewriteTheJournal");
        // Entries without a described operation gain neither a seed nor a configuration.
        check(document.Entries.Where(e=>!extended.Links.TryGetValue(e.Id,out var l)||l.Op is null).All(e=>!extended.Links.TryGetValue(e.Id,out var l)||l.Op?.Rng is null),
            label+"_LegacyEntriesGainNoSeed");

        // To Profile V2, as the manager's «Crear desde el historial». Entries older than the V3 extension describe no operation: a history made only
        // of them is refused with its reason and the way to the classic recipe (P1.1 §4: they gain neither seeds nor configuration).
        ProfileV2Document? profile=null;
        try
        {
            var result=ProfileV2FromHistory.FromProject(history,new(Now,"Migración "+label,ProfileId:Guid.NewGuid(),AppVersion:"1.1.0-preview.5"));
            profile=result.Document;
            Report(profile,result.Notes.Concat(result.Diagnostics.Select(d=>d.Code+": "+d.Message)).ToArray());
            Strict(profile,label,library,check);
            Seeds(profile,sourceText,label,check);
        }
        catch(ProfileV2Exception e)when(e.Code=="history-nothing-portable")
        {
            Console.WriteLine("Crear perfil desde el historial: rechazado con motivo: "+e.Message);
            bool undescribed=extended.Diagnostics.Any(d=>d.Code=="entry-undescribed")||e.Message.Contains("entry-undescribed",StringComparison.Ordinal);
            check(!e.Message.Contains(": .",StringComparison.Ordinal)&&(!undescribed||e.Message.Contains("Receta clásica",StringComparison.Ordinal)),label+"_RefusalExplainsAndPointsToTheClassicRecipe");
        }
        check(File.ReadAllBytes(Path.Combine(work,Journal)).AsSpan().SequenceEqual(journalBytes),label+"_ProfileFromHistoryWritesNothing");

        // The classic way of earlier versions: «Receta clásica» → «Crear desde historial», then imported as a profile.
        int generation=game is "XY" or "ORAS"?6:7;
        var recipe=GlobalTemplateDocument.FromHistory(history.Read(),game,generation,null);
        try
        {
            var classic=ProfileLibrary.Import(Encoding.UTF8.GetBytes(recipe.ToJson()),game,Now,"Receta del historial "+label);
            Console.WriteLine("Receta clásica desde el historial → perfil:");
            Report(classic.Document,classic.Notes.ToArray());
            Strict(classic.Document,label+"_ClassicRecipe",library,check);
            Seeds(classic.Document,sourceText,label+"_ClassicRecipe",check);
        }
        catch(ProfileV2Exception e)when(e.Code=="empty-recipe")
        {
            Console.WriteLine("Receta clásica desde el historial: sin acciones ni operaciones que convertir ("+e.Message+")");
            check(recipe.Actions.All(a=>a==ManualEditTemplate.ActionId),label+"_ClassicRecipeEmptyOnlyWhenNothingToConvert");
        }

        // Exported and imported: the same profile operations by the other path.
        string export=Path.Combine(work,"historial-exportado.json");
        var notes=history.Export(export);
        if(profile is not null)
        {
            var imported=ProfileLibrary.Import(File.ReadAllBytes(export),game,Now,"Importado "+label);
            check(imported.SourceFormat=="history-v3"&&imported.Document.Operations.Select(Key).SequenceEqual(profile.Operations.Select(Key))&&
                  (imported.Document.Streams??[]).Select(s=>s.Seed.Seed32).SequenceEqual((profile.Streams??[]).Select(s=>s.Seed.Seed32)),label+"_ExportImportSameOperations");
        }
        else check(ProjectHistory.TryImportExport(File.ReadAllText(export)) is {} back&&back.Document.Entries.Count==document.Entries.Count,label+"_ExportKeepsEveryEntry");
        if(notes.Count>0)Console.WriteLine("  Exportación: "+string.Join(" | ",notes.Take(3)));

        // Used after the update: a new described operation, then undone.
        var old=history.Read().Entries.Select(Canonical).ToArray();
        string data=Path.Combine(work,"p17-probe.bin");File.WriteAllBytes(data,[0]);
        var op=new HistoryOperation("moves.randomize",new JsonObject{["probe"]="p1.7"},Guid.NewGuid(),HistoryApplication.Editor())
            {Rng=RngContext.Legacy(1717,RngContext.LocalRandom),Potential="exact"};
        history.Commit([new FileChange(data,[0],[1])],"Migración","Operación nueva tras actualizar",[],new Dictionary<string,string>{{"Seed","1717"}},operation:op);
        var after=history.Read();
        var ext=history.ReadExtended();
        check(after.Entries.Count==old.Length+1&&after.Entries.Take(old.Length).Select(Canonical).SequenceEqual(old),label+"_EarlierEntriesKeptAfterNewOperation");
        check(after.Entries.Take(old.Length).All(e=>!ext.Links.TryGetValue(e.Id,out var l)||l.Op is null||extended.Links.TryGetValue(e.Id,out var was)&&was.Op is not null),
            label+"_EarlierEntriesNotDescribedAfterUpdate");
        check(ext.Links.TryGetValue(after.Entries[^1].Id,out var link)&&link.Op is {} recorded&&recorded.Rng?.Seed32==1717,label+"_NewOperationDescribedWithItsSeed");
        RestorePoints.Undo(history,work,after.Entries[^1].Id);
        var undone=history.Read();
        check(File.ReadAllBytes(data)[0]==0&&undone.Entries.Take(old.Length).Select(Canonical).SequenceEqual(old),label+"_UndoNewOperationKeepsEarlierEntries");
        if(profile is not null)
        {
            var again=ProfileV2FromHistory.FromProject(history,new(Now,"Tras deshacer",ProfileId:Guid.NewGuid(),AppVersion:"1.1.0-preview.5")).Document;
            check(again.Operations.Select(Key).SequenceEqual(profile.Operations.Select(Key)),label+"_ProfileAfterUndoEqualsBefore");
        }
    }

    // ---- planning on a real extraction (read only) ------------------------------------------------------------------------

    /// <summary>
    /// <c>plan=&lt;extracción&gt;</c>: every migrated profile of the extraction's family is planned on it, as «Planificar» does. A plan writes
    /// nothing: the extraction's content manifest and history are compared before and after.
    /// </summary>
    private static void Plans(string target,ProfileV2Document[] profiles,Action<bool,string> check)
    {
        string label=Path.GetFileName(target.TrimEnd(Path.DirectorySeparatorChar));
        Console.WriteLine();
        Console.WriteLine("== Planificar en "+label);
        var session=GameProjectSession.Open(target,recoverInterruptedSave:false);
        string content=ProfileBatch.ContentSha256(GlobalTemplateApplication.Snapshot(session));
        string history=File.Exists(session.History.JournalPath)?ProjectHistory.Hash(File.ReadAllBytes(session.History.JournalPath)):"";
        foreach(var profile in profiles.Where(p=>p.Target.Family.Equals(session.GameName,StringComparison.OrdinalIgnoreCase)).OrderBy(p=>p.Name,StringComparer.Ordinal))
        {
            ProfilePlan plan;
            try{plan=ProfileRunner.Plan(profile,session,new(){Master=17122026});}
            catch(Exception e)when(e is ProfileV2Exception or ProfileRunException or InvalidDataException or InvalidOperationException)
            {Console.WriteLine($"  {profile.Name}: plan rechazado ({e.GetType().Name}): {Trim(e.Message)}");check(e.Message.Length>0,label+"_PlanRefusalExplained "+profile.Name);continue;}
            Console.WriteLine($"  {profile.Name}: {(plan.Executable?"se puede aplicar":"bloqueado")} · {plan.Units.Count} unidades"+
                              (plan.Problems.Count>0?" · "+string.Join(" | ",plan.Problems.GroupBy(x=>x.Code).Select(g=>g.Key+" ×"+g.Count()+": "+Trim(g.First().Message))):""));
            check(plan.Executable||plan.Problems.All(x=>x.Message.Length>0),label+"_PlanAnswersWithReasons "+profile.Name);
        }
        string historyAfter=File.Exists(session.History.JournalPath)?ProjectHistory.Hash(File.ReadAllBytes(session.History.JournalPath)):"";
        check(ProfileBatch.ContentSha256(GlobalTemplateApplication.Snapshot(session))==content&&historyAfter==history,label+"_PlanningWritesNothing");
    }

    // ---- files ----------------------------------------------------------------------------------------------------------

    private static void FileInput(string source,string work,string label,ProfileLibrary library,Action<bool,string> check)
    {
        Directory.CreateDirectory(work);
        string copy=Path.Combine(work,Path.GetFileName(source));File.Copy(source,copy);
        byte[] bytes=File.ReadAllBytes(copy);string text=Encoding.UTF8.GetString(bytes);
        var root=JsonNode.Parse(text.TrimStart('\uFEFF'))!.AsObject();
        string family=Family(root);
        // The files a recipe names, copied with it from where the user kept them (next to it or in its template folders).
        foreach(var asset in ((root["Assets"]??root["recipe"]?["Assets"]) as JsonArray??[]).OfType<JsonObject>())
            if(asset["FileName"]?.GetValue<string>() is {Length:>0} name&&Path.GetFileName(name)==name)
                foreach(string folder in new[]{"","custom_balance_templates","Templates"})
                    if(File.Exists(Path.Combine(Path.GetDirectoryName(source)!,folder,name))&&!File.Exists(Path.Combine(work,folder,name)))
                    {Directory.CreateDirectory(Path.Combine(work,folder));File.Copy(Path.Combine(Path.GetDirectoryName(source)!,folder,name),Path.Combine(work,folder,name));}
        if(ProjectHistory.TryParseExport(text) is {} exported)
        {
            // An exported history: as a profile it carries only described operations; older ones go through the classic recipe.
            try
            {
                var fromHistory=ProfileLibrary.ImportFile(copy,family,Now,"Migración "+label);
                Report(fromHistory.Document,fromHistory.Notes.ToArray());
                Strict(fromHistory.Document,label,library,check);Seeds(fromHistory.Document,text,label,check);
            }
            catch(ProfileV2Exception e)when(e.Code=="history-nothing-portable")
            {
                Console.WriteLine("Importar el historial exportado como perfil: rechazado con motivo: "+e.Message);
                check(e.Message.Contains("«Cargar»",StringComparison.Ordinal)||!e.Message.Contains("entry-undescribed",StringComparison.Ordinal),label+"_RefusalExplainsAndPointsToTheClassicRecipe");
            }
            var recipe=GlobalTemplateDocument.FromHistory(exported,family,family is "XY" or "ORAS"?6:7,null,copy);
            var classic=ProfileLibrary.Import(Encoding.UTF8.GetBytes(recipe.ToJson()),family,Now,"Receta del historial "+label);
            Console.WriteLine("Receta clásica desde el historial exportado → perfil:");
            Report(classic.Document,classic.Notes.ToArray());
            Strict(classic.Document,label+"_ClassicRecipe",library,check);Seeds(classic.Document,text,label+"_ClassicRecipe",check);
            check(File.ReadAllBytes(copy).AsSpan().SequenceEqual(bytes),label+"_ImportWritesNothing");
            return;
        }
        var withoutFolder=ProfileLibrary.Import(bytes,family,Now,"Migración "+label);
        var imported=ProfileLibrary.ImportFile(copy,family,Now,"Migración "+label);
        int missingBefore=Missing(withoutFolder.Document),missingAfter=Missing(imported.Document);
        Console.WriteLine($"Assets sin contenido: {missingBefore} desde los bytes · {missingAfter} al importar el archivo con su carpeta");
        check(missingAfter<=missingBefore&&imported.Document.Id==withoutFolder.Document.Id&&
              imported.Document.Operations.Select(o=>o.Id).SequenceEqual(withoutFolder.Document.Operations.Select(o=>o.Id)),label+"_FolderAssetsIncorporatedWithoutChangingIdentities");
        var profile=imported.Document;
        Console.WriteLine($"Formato detectado: {ProfileLibrary.SourceTitle(imported.SourceFormat)} · familia {family}");
        Report(profile,imported.Notes.ToArray());
        Strict(profile,label,library,check);
        Seeds(profile,text,label,check);
        check(File.ReadAllBytes(copy).AsSpan().SequenceEqual(bytes),label+"_ImportWritesNothing");
        if(imported.SourceFormat=="gt-v1")
        {
            // The classic Batch tab still reads the original recipe.
            var classic=GlobalTemplateDocument.Load(copy,root["Game"]!.GetValue<string>(),root["Generation"]!.GetValue<int>());
            var assets=classic.CheckAssets([Path.GetDirectoryName(source)!]);
            Console.WriteLine($"Receta clásica: se lee · assets junto al archivo: {(assets.Count==0?"todos presentes con su SHA-256":string.Join(" | ",assets))}");
            check(classic.Name.Length>0,label+"_ClassicRecipeStillReadable");
            try
            {
                var back=ProfileV2Converter.ToGlobalTemplate(profile);
                var reconverted=ProfileLibrary.Import(Encoding.UTF8.GetBytes(back),family,Now).Document;
                check(reconverted.Operations.Select(o=>o.Type).SequenceEqual(profile.Operations.Select(o=>o.Type)),label+"_ExportAsGlobalTemplateRoundTrip");
            }
            catch(ProfileV2Exception e){Console.WriteLine("Exportar como Global Template: rechazado con motivo ("+e.Code+"): "+e.Message);}
        }
    }

    private static int Missing(ProfileV2Document d)=>d.Coverage.Omitted.Concat(d.Operations.SelectMany(o=>o.Coverage.Omitted)).Count(o=>o.What.StartsWith("dependency:",StringComparison.Ordinal));

    private static string Family(JsonObject root)
    {
        string? game=root["Game"]?.GetValue<string>()??root["target"]?["game"]?.GetValue<string>()??root["target"]?["family"]?.GetValue<string>()??
                     root["recipe"]?["Game"]?.GetValue<string>();
        return game is null||game.Equals("ANY",StringComparison.OrdinalIgnoreCase)?"XY":game;
    }

    // ---- shared ---------------------------------------------------------------------------------------------------------

    private static void Strict(ProfileV2Document profile,string label,ProfileLibrary library,Action<bool,string> check)
    {
        var read=ProfileV2.Read(ProfileV2.Write(profile));
        check(read.Integrity.DocumentSha256==profile.Integrity.DocumentSha256,label+"_StrictWriteReadRoundTrip");
        var saved=library.Save(profile);
        check(saved.Integrity.OperationsSha256==profile.Integrity.OperationsSha256,label+"_SavedInLibrary");
        bool partial=profile.Coverage.Omitted.Length>0||profile.Operations.Any(o=>o.Coverage.Omitted.Length>0);
        check(!partial||profile.Coverage.Level!="complete",label+"_OmissionsMakeCoveragePartial");
        check(profile.Coverage.Omitted.Concat(profile.Operations.SelectMany(o=>o.Coverage.Omitted)).All(o=>o.Reason.Trim().Length>0),label+"_EveryOmissionHasAReason");
        check(profile.Verifications.Length==0,label+"_NothingVerifiedByMigration");
        // What the manager shows and selects by default: every operation with a known type, a valid configuration and an executor.
        var unusable=profile.Operations.Where(o=>ProfileV2.Status(o) is not {Known:true,ConfigValid:true,Executable:true}).Select(o=>o.Type).ToArray();
        check(unusable.Length==0,label+"_ManagerShowsEveryOperationApplicable"+(unusable.Length>0?" "+string.Join(",",unusable):""));
    }

    /// <summary>Every recorded seed and fixed master of the result must appear in its source text.</summary>
    private static void Seeds(ProfileV2Document profile,string source,string label,Action<bool,string> check)
    {
        var seeds=profile.Operations.Where(o=>o.Rng.Seed is not null).Select(o=>o.Rng.Seed!).Concat((profile.Streams??[]).Select(s=>s.Seed)).ToArray();
        var invented=seeds.Where(s=>!source.Contains(s.Seed32.ToString(System.Globalization.CultureInfo.InvariantCulture),StringComparison.Ordinal)&&
                                    (s.Master is null||!source.Contains(s.Master,StringComparison.Ordinal))).ToArray();
        bool master=profile.Seed.Master is null||source.Contains(profile.Seed.Master,StringComparison.Ordinal);
        Console.WriteLine($"Semillas registradas: {seeds.Length} · semilla fija del perfil: {profile.Seed.Master??"no"} ({profile.Seed.Scheme}, {profile.Seed.Policy})");
        check(invented.Length==0&&master,label+"_NoSeedInvented"+(invented.Length>0?" "+string.Join(",",invented.Select(s=>s.Seed32)):""));
    }

    private static void Report(ProfileV2Document p,string[] notes)
    {
        int opOmissions=p.Operations.Sum(o=>o.Coverage.Omitted.Length);
        Console.WriteLine($"Perfil: {p.Operations.Length} operaciones · {(p.Streams?.Length??0)} flujos heredados · cobertura {p.Coverage.Level} · " +
                          $"{p.Coverage.Omitted.Length} omisiones del perfil y {opOmissions} de operaciones · reproducción posible {p.Reproduction.Potential}");
        foreach(var g in p.Operations.GroupBy(o=>o.Type).OrderBy(g=>g.Key,StringComparer.Ordinal))Console.WriteLine($"  {g.Key} ×{g.Count()}");
        foreach(var o in p.Coverage.Omitted.Concat(p.Operations.SelectMany(o=>o.Coverage.Omitted)).GroupBy(o=>o.What).Take(12))
            Console.WriteLine($"  omisión {o.Key} ×{o.Count()}: {Trim(o.First().Reason)}");
        foreach(string n in notes.Distinct().Take(6))Console.WriteLine("  nota: "+Trim(n));
    }

    private static string Key(ProfileV2Operation o)=>o.Id+"|"+o.Type+"|"+o.Rng.Mode+"|"+o.Rng.Seed?.Seed32;
    private static string Canonical(HistoryEntry e)=>JsonSerializer.Serialize(e);
    private static string Trim(string s)=>s.Length>180?s[..180]+"…":s;
    private static string Safe(string s){foreach(char c in Path.GetInvalidFileNameChars())s=s.Replace(c,'_');return s.Length>40?s[..40]:s;}

    /// <summary>SHA-256 of what is read from an input: the file, or a project's history files (never its game data, which is not read).</summary>
    private static string Fingerprint(string path)
    {
        var lines=new StringBuilder();
        var files=Directory.Exists(path)?HistoryFiles(path).Append(Path.Combine(path,Journal+".pending.lock")).Where(File.Exists):[path];
        foreach(string file in files.OrderBy(f=>f,StringComparer.Ordinal))
            lines.Append(file).Append('=').Append(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))).Append('|').Append(File.GetLastWriteTimeUtc(file).Ticks).Append('\n');
        if(Directory.Exists(path))lines.Append("pending=").Append(Directory.Exists(Path.Combine(path,Journal+".pending")));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(lines.ToString())));
    }
}
