using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using pk3DS.Core;
using pk3DS.Core.Maps.Gen6;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

/// <summary>
/// P1.3-E: deterministic reproduction of dr-seed-1 operations on private copies of a real 3DS extraction. Never run on an
/// original extraction, a ROM or a save; every write goes to new copies under the output folder.
/// <list type="bullet">
/// <item>A: the sequence with dr-seed-1 contexts (master <see cref="MasterA"/>), in one session.</item>
/// <item>B: the same sequence on an identical copy, each step reproduced explicitly from the contexts A recorded in its
/// history (the draws of a draft one by one), reopening the project before every step; then undo, redo and re-execution.</item>
/// <item>C: the same sequence with another master.</item>
/// </list>
/// A and B must match file by file (sorted SHA-256 manifests of RomFS, ExeFS and the root headers); C must differ in the
/// operations that draw. History and application metadata are listed apart and never compared as game content.
/// </summary>
internal static class DeterministicMatrixProbe
{
    internal const ulong MasterA=0x5EED_0001_3E00_0001UL,MasterC=0x5EED_0002_3E00_0002UL;
    internal const string GameManifest="game-manifest.txt",AppManifest="app-manifest.txt";
    private static readonly LevelUpRandomSettings LevelUp=new(false,true,60,true,12,true,true,40,true,true);
    private static readonly Gen7MartState AllShopSteps=new(RandomRegular:true,RandomBP:true,BanCapsule:true);
    private static readonly string[] HeaderFiles=["HeaderNCCH.bin","HeaderNCCH0.bin","HeaderNCCH1.bin","HeaderNCCH6.bin","HeaderNCCH7.bin","HeaderExeFS.bin","DecryptedExHeader.bin","LogoLZ.bin","PlainRGN.bin"];
    private static readonly string[] GameFolders=["ExtractedRomFS","ExtractedExeFS"];
    private const int LegacySeed=-3;

    private enum Mode{Original,Replay,Other}
    /// <summary>The random source of one step: a new operation (A, C) or the explicit reproduction of what A recorded (B).</summary>
    private sealed class Draws(Mode mode,ulong master,string step,HistoryOperationRecord? recorded)
    {
        private int _next;
        internal RngContext Next()
        {
            int draw=_next++;
            if(mode!=Mode.Replay)return RngContext.ForOperation(master,Id(step,draw));
            var records=recorded!.Config["Draws"] is JsonArray array?array.Select(n=>System.Text.Json.JsonSerializer.Deserialize<HistoryRngRecord>(n)!).ToArray():[recorded.Rng!];
            return RngContext.Reproduce(records[draw]);
        }
        /// <summary>A legacy entry point: the recorded int seed in B, the fixed one otherwise (legacy seeds do not derive from a master).</summary>
        internal int Legacy()=>mode==Mode.Replay?recorded!.Rng!.Seed32:LegacySeed;
    }
    private sealed record Step(string Name,string Type,Func<GameConfig,bool> Applies,Action<GameProjectSession,Draws> Run,bool Legacy=false,bool Draws=true);
    private sealed record Result(Step Step,HistoryEntry Entry,HistoryOperationRecord Op);

    internal static Guid Id(string step,int draw)=>new(MD5.HashData(Encoding.UTF8.GetBytes("p1.3-e/"+step+"#"+draw)));
    private static Dictionary<string,int> Options(IProjectEditor editor,params (string Key,int Value)[] values)
    {
        var options=EditorValues.Flatten(editor.RandomOptions);foreach(var (k,v) in values)options[k]=v;return options;
    }
    private static int[] All(IProjectEditor editor)=>editor.Entries.Select(e=>e.Id).ToArray();

    private static IEnumerable<Step> Steps()
    {
        static bool Any(GameConfig _)=>true;
        static bool Gen6(GameConfig c)=>c.Generation==6;
        static bool Gen7(GameConfig c)=>c.Generation==7;
        yield return new("Personal","personal.randomize",Any,(s,d)=>{var p=s.PreviewPersonal(BatchAction.PersonalRandomize,new BatchSettings{Types=true,Abilities=true,Stats=true},s.Entries.Select(e=>e.Index).ToArray(),d.Next());s.ApplyPersonalPreview(p);});
        yield return new("Movimientos","moves.randomize",Any,(s,d)=>{var m=new GameMoveService(s);m.ApplyMovePreview(m.PreviewMoves(BatchAction.MoveRandomize,new BatchSettings{MoveTypes=true,MoveCategories=true},m.Entries.Select(e=>e.Id).ToArray(),d.Next()));});
        yield return new("Level Up","level-up-moves.randomize",Any,(s,d)=>{var l=new GameLevelUpService(s);l.ApplyRandomization(l.PrepareSeededRandomization(LevelUp,d.Next()));});
        yield return new("Movimientos huevo","egg-moves.randomize",Any,(s,d)=>{var e=new GameEggMoveService(s);e.Apply(e.Preview(Options(e,("Count",7)),All(e),d.Next()));});
        yield return new("Evoluciones","evolutions.randomize",Any,(s,d)=>{var e=new GameEvolutionService(s);e.Apply(e.Preview(Options(e,("Operation",1)),All(e),d.Next()));});
        yield return new("Encuentros salvajes","encounters.randomize",Any,(s,d)=>{var e=new GameEncounterService(s);e.Apply(e.PreviewRecords(Options(e),All(e),d.Next()));});
        yield return new("Entrenadores","trainers.randomize",Any,(s,d)=>{var t=new GameTrainerService(s);var o=Options(t);if(s.Generation==6)o["CHK_StoryMEvos"]=0;t.Apply(t.Preview(o,All(t),d.Next()));});
        yield return new("Estáticos Gen6","statics.randomize",Gen6,(s,d)=>{var e=new GameStaticEncounter6Service(s);e.Apply(e.Preview(Options(e,("ScaleLevels",1),("LevelFlat",5)),All(e),d.Next()));});
        yield return new("Estáticos Gen7","statics.randomize",Gen7,(s,d)=>{var e=new GameStaticEncounterService(s);e.Apply(e.PreviewRecords(Options(e,("ScaleLevels",1),("LevelFlat",3)),All(e),d.Next()));});
        yield return new("Intercambios Gen6","trades.randomize",Gen6,(s,d)=>{var e=new GameTrade6Service(s);e.Apply(e.Preview(Options(e,("Offers",1)),All(e),d.Next()));});
        yield return new("MT/MO Gen6","machines.randomize",Gen6,(s,d)=>{var e=new GameMachine6Service(s);e.Apply(e.Preview(Options(e,("Tms",1),("Field",0)),All(e),d.Next()));});
        // Gen7 TM draft: two draws with a hand edit between them, saved once.
        yield return new("MT Gen7 (borrador)","machines.randomize",Gen7,(s,d)=>{var e=new GameMachineTutorService(s);e.RandomizeMachines(d.Next());
            var row=e.Machines.First(r=>r.MoveId!=1);row.MoveId=1;e.RandomizeMachines(d.Next());e.SaveMachines();});
        yield return new("Tutores ORAS","tutors.randomize",c=>c.ORAS,(s,d)=>{var e=new GameTutor6Service(s);e.Apply(e.Preview(Options(e,("Moves",1),("Prices",1)),All(e),d.Next()));});
        // USUM tutor draft: two draws with a hand edit between them.
        yield return new("Tutores USUM (borrador)","tutors.randomize",c=>c.USUM,(s,d)=>{var e=new GameMachineTutorService(s);e.RandomizeTutorMoves(d.Next());
            e.Tutors[0].MoveId=1;e.RandomizeTutorMoves(d.Next());e.ApplyTutorEdits(e.PreviewTutorEdits());});
        yield return new("Tiendas Gen6","shops.randomize",Gen6,(s,d)=>{var e=new GameMart6Service(s);e.Apply(e.Preview(Options(e,("Operation",0),("UseChecks",0),("SpecialOnly",0),("KeepX",1)),All(e),d.Next()));});
        yield return new("Tiendas Gen7 (flujos)","shops.randomize",Gen7,(s,d)=>{var e=new GameMartService(s);e.Apply(NativeGen7MartBridge.Prepare(e,AllShopSteps,d.Next()));});
        yield return new("Pickup","pickup.randomize",Any,(s,d)=>{var e=new GamePickupService(s);e.Apply(e.Preview(e.Randomize(e.Read(),d.Next())));});
        yield return new("Objetos de campo Gen6","field-items.randomize",Gen6,(s,d)=>{var e=new GameFieldItems6Service(s);e.Apply(e.Preview(Options(e),All(e),d.Next()));});
        yield return new("Objetos de campo Gen7","field-items.randomize",Gen7,(s,d)=>{var e=new GameFieldItemsService(s);e.Apply(e.Preview(Options(e,("ExcludeKey",1)),All(e),d.Next()));});
        yield return new("Tótem BST","statics.totem-bst",c=>c.USUM,(s,d)=>{var e=new GameStaticEncounterService(s);e.Apply(e.PreviewTotemRules(TotemRules(e),true,d.Next()));});
        // X/Y random grass repair: a cell of Ciudad Fluxus (zone 211, no table on a clean copy) with the table of zone 276, which has no
        // normal grass (the HOTFIX-01 diagnosis), so the grass is drawn.
        yield return new("Hierba de zona de captura X/Y","map.catch-zone",c=>c.XY,(s,d)=>{var e=new Map3dsCatchZoneService(s);
            e.Apply(e.Preview(Gen6MapBackend.FromConfig(s.GameConfiguration),211,[(60,58)],276,d.Next));});
        // legacy-int32: the explicit int entry point of the wild encounters, last, over the dr-seed-1 tables above.
        yield return new("Encuentros salvajes (legacy-int32)","encounters.randomize",Any,(s,d)=>{var e=new GameEncounterService(s);e.Apply(e.Preview(Options(e),All(e),d.Legacy()));},Legacy:true);
        // The existing «Reconstruir hashes CRO y CRR» tool, deterministic and without a seed: the Gen6 static editor writes DllField.cro
        // and DllPoke3Select.cro without their hashes (behaviour older than P1.3, reported apart), so the copy ends consistent.
        yield return new("Hashes CRO y CRR (herramienta)","patch.cro-integrity",_=>true,(s,_)=>{var e=new GameCroIntegrityService(s);var p=e.Preview(true);if(p.Changes.Count>0)e.Apply(p);},Draws:false);
    }
    private static TotemRuleRow[] TotemRules(GameStaticEncounterService statics)
    {
        var rules=statics.TotemRules().ToArray();foreach(var r in rules)r.Use=false;
        var first=rules.First(r=>r.Id==4);first.Use=true;first.MinBST=1;first.MaxBST=1530;return rules;
    }

    private static string Hash(string path){using var stream=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(stream));}
    /// <summary>Sorted SHA-256 manifest of the game components: RomFS, ExeFS and the root headers. Paths relative, '/' separated.</summary>
    internal static SortedDictionary<string,(long Bytes,string Sha)> Game(string root)
    {
        var result=new SortedDictionary<string,(long,string)>(StringComparer.Ordinal);
        foreach(string folder in GameFolders)
            foreach(string file in Directory.GetFiles(Path.Combine(root,folder),"*",SearchOption.AllDirectories).Where(f=>!NotExeFs(root,f)))
                result[Path.GetRelativePath(root,file).Replace('\\','/')]=(new FileInfo(file).Length,Hash(file));
        foreach(string name in HeaderFiles){string path=Path.Combine(root,name);if(File.Exists(path))result[name]=(new FileInfo(path).Length,Hash(path));}
        return result;
    }
    /// <summary>Application metadata: anything in the copy outside the game components (must be nothing) and its state folder (history, restore points).</summary>
    private static SortedDictionary<string,(long Bytes,string Sha)> App(string root)
    {
        var game=Game(root);var result=new SortedDictionary<string,(long,string)>(StringComparer.Ordinal);
        foreach(string file in Directory.GetFiles(root,"*",SearchOption.AllDirectories))
        {
            string relative=Path.GetRelativePath(root,file).Replace('\\','/');
            if(!game.ContainsKey(relative))result[relative]=(new FileInfo(file).Length,Hash(file));
        }
        if(Directory.Exists(State(root)))
            foreach(string file in Directory.GetFiles(State(root),"*",SearchOption.AllDirectories))
                result["state/"+Path.GetRelativePath(State(root),file).Replace('\\','/')]=(new FileInfo(file).Length,Hash(file));
        return result;
    }
    internal static void Write(string path,SortedDictionary<string,(long Bytes,string Sha)> manifest)=>
        File.WriteAllLines(path,manifest.Select(p=>$"{p.Value.Sha} {p.Value.Bytes} {p.Key}"));
    internal static SortedDictionary<string,(long Bytes,string Sha)> Read(string path)=>new(File.ReadAllLines(path).Select(l=>l.Split(' ',3)).ToDictionary(p=>p[2],p=>(long.Parse(p[1]),p[0])),StringComparer.Ordinal);
    internal static (string[] Added,string[] Removed,string[] Modified) Compare(SortedDictionary<string,(long Bytes,string Sha)> from,SortedDictionary<string,(long Bytes,string Sha)> to)=>
        (to.Keys.Except(from.Keys).ToArray(),from.Keys.Except(to.Keys).ToArray(),from.Keys.Intersect(to.Keys).Where(k=>from[k]!=to[k]).ToArray());

    private static void Copy(string source,string target)
    {
        Directory.CreateDirectory(target);
        foreach(string folder in GameFolders)CopyTree(Path.Combine(source,folder),Path.Combine(target,folder),f=>!NotExeFs(source,f));
        foreach(string name in HeaderFiles){string path=Path.Combine(source,name);if(File.Exists(path))File.Copy(path,Path.Combine(target,name));}
    }
    /// <summary>
    /// The names of the ExeFS entries in <c>HeaderExeFS.bin</c> (<c>.code</c> is <c>code.bin</c>). A file of the extracted ExeFS folder
    /// that is not one of them (for instance a duplicate <c>banner.bnr</c> left by another tool) is not a game component: it is not
    /// copied or compared, and <see cref="Extras"/> lists it in the report.
    /// </summary>
    private static HashSet<string> ExeFsEntries(string root)
    {
        byte[] header=File.ReadAllBytes(Path.Combine(root,"HeaderExeFS.bin"));var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for(int i=0;i<10;i++){string name=Encoding.ASCII.GetString(header,i*16,8).TrimEnd('\0');if(name.Length>0)names.Add(name.TrimStart('.')+".bin");}
        return names;
    }
    private static bool NotExeFs(string root,string file)=>Path.GetDirectoryName(file)!.Equals(Path.Combine(root,"ExtractedExeFS"),StringComparison.OrdinalIgnoreCase)&&!ExeFsEntries(root).Contains(Path.GetFileName(file));
    internal static string[] Extras(string root)=>Directory.GetFiles(Path.Combine(root,"ExtractedExeFS")).Where(f=>NotExeFs(root,f)).Select(Path.GetFileName).Order(StringComparer.Ordinal).ToArray()!;
    private static void CopyTree(string source,string target,Func<string,bool>? include=null)
    {
        if((File.GetAttributes(source)&FileAttributes.ReparsePoint)!=0)throw new IOException("Do not copy links.");Directory.CreateDirectory(target);
        foreach(string file in Directory.GetFiles(source).Where(f=>include?.Invoke(f)??true))
        {if((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0)throw new IOException("Do not copy links.");File.Copy(file,Path.Combine(target,Path.GetFileName(file)));}
        foreach(string child in Directory.GetDirectories(source))CopyTree(child,Path.Combine(target,Path.GetFileName(child)));
    }
    private static int CroPending(GameProjectSession project)=>new GameCroIntegrityService(project).Preview(true).Changes.Count;

    /// <summary>Runs the sequence on one copy. <paramref name="recorded"/> is A's record of every step (B only).</summary>
    /// <summary>Each copy keeps its history and restore points in its own state folder next to it (application metadata, never game content).</summary>
    private static string State(string root)=>root+"-state";
    private static void Use(string root){Directory.CreateDirectory(State(root));Environment.SetEnvironmentVariable("PROGRESSIVE_STATE_DIR",State(root));}
    private static List<Result> Sequence(string root,Mode mode,ulong master,IReadOnlyList<Result>? recorded,Action<bool,string> check,string label)
    {
        Use(root);
        var session=GameProjectSession.Open(root,false);var steps=Steps().Where(s=>s.Applies(session.GameConfiguration)).ToArray();
        var results=new List<Result>();
        for(int i=0;i<steps.Length;i++)
        {
            var step=steps[i];
            if(mode==Mode.Replay)session=GameProjectSession.Open(root,false);
            int before=session.History.Read().Entries.Count;
            var source=recorded?.SingleOrDefault(r=>r.Step.Name==step.Name)?.Op;
            if(mode==Mode.Replay&&source is null){Console.WriteLine($"{label} {mode} {step.Name}: not recorded by A, skipped");continue;}
            step.Run(session,new Draws(mode,master,step.Name,source));
            if(!step.Draws&&session.History.Read().Entries.Count==before){Console.WriteLine($"{label} {mode} {step.Name}: nothing to do, no entry");continue;}
            var snapshot=session.History.ReadExtended();var entry=snapshot.Document.Entries[^1];var op=snapshot.Links[entry.Id].Op!;
            bool recordedOk=session.History.Read().Entries.Count==before+1&&op.Type==step.Type&&(!step.Draws?op.Rng is null:RngContext.Problem(op.Rng!) is null&&(step.Legacy
                ?op.Rng is {Scheme:"legacy-int32",Master:null}
                :mode==Mode.Replay
                    ?op.Rng is {Scheme:"dr-seed-1",Derivation.Mode:"explicit"}&&op.Rng.Derivation.Operation==source!.Rng!.Derivation!.Operation&&op.Rng.Seed32==source.Rng!.Seed32
                    :op.Rng is {Scheme:"dr-seed-1",Derivation.Mode:"derived"}&&op.Rng.Master==DrSeed.Format(master)));
            check(recordedOk,$"{label} {mode} {step.Name}: recorded as {step.Type} with {(!step.Draws?"no seed":step.Legacy?"its legacy-int32 context":mode==Mode.Replay?"its explicit dr-seed-1 context":"its derived dr-seed-1 context")}"+(recordedOk?"":$" (got {op.Type}, {op.Rng?.Scheme})"));
            results.Add(new(step,entry,op));
        }
        return results;
    }
    private static string Files(HistoryEntry entry)=>string.Join(";",entry.Files.OrderBy(f=>f.Path,StringComparer.Ordinal).Select(f=>f.Path+"="+f.BeforeSha256+">"+f.AfterSha256));

    /// <summary><c>--seed-matrix-real &lt;extracción verificada&gt; &lt;salida nueva&gt;</c></summary>
    internal static void Run(string source,string output,Action<bool,string> check)
    {
        source=Path.GetFullPath(source);output=Path.GetFullPath(output);
        if(Directory.Exists(output)||File.Exists(output))throw new IOException("Use a new output folder.");
        if(output.StartsWith(source+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||source.StartsWith(output+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Output and source must be separate.");
        Directory.CreateDirectory(output);var report=new List<string>();void Note(string line){Console.WriteLine(line);report.Add(line);}
        var original=Game(source);Write(Path.Combine(output,"source-"+GameManifest),original);
        string label=Path.GetFileName(source);
        Note($"{label}: source {original.Count} game files; ExeFS entries {string.Join(", ",ExeFsEntries(source).Order(StringComparer.Ordinal))}; not ExeFS entries, not copied: {(Extras(source) is {Length:>0} extras?string.Join(", ",extras):"none")}");
        string a=Path.Combine(output,"A"),b=Path.Combine(output,"B"),c=Path.Combine(output,"C");
        foreach(string copy in new[]{a,b,c})
        {
            Copy(source,copy);
            var start=Game(copy);
            check(start.Count==original.Count&&start.All(p=>original.TryGetValue(p.Key,out var o)&&o==p.Value),$"{label} {Path.GetFileName(copy)}: the copy starts identical to the source ({start.Count} files)");
        }
        Use(a);int croBefore=CroPending(GameProjectSession.Open(a,false));
        Note($"{label}: CRO/CRR pending before = {croBefore}");

        var runA=Sequence(a,Mode.Original,MasterA,null,check,label);
        var runB=Sequence(b,Mode.Replay,MasterA,runA,check,label);
        var runC=Sequence(c,Mode.Other,MasterC,null,check,label);

        Note($"{label}: step | type | context A | files | A=B | A≠C");
        check(runA.Select(r=>r.Step.Name).SequenceEqual(runB.Select(r=>r.Step.Name))&&runA.Select(r=>r.Step.Name).SequenceEqual(runC.Select(r=>r.Step.Name)),$"{label}: A, B and C ran the same steps");
        for(int i=0;i<runA.Count;i++)
        {
            var (x,y,z)=(runA[i],runB[i],runC[i]);
            bool same=Files(x.Entry)==Files(y.Entry);bool varies=Files(x.Entry)!=Files(z.Entry);
            check(same,$"{label} {x.Step.Name}: B reproduces A file by file (paths, before and after SHA-256)");
            Note($"{label}: {x.Step.Name} | {x.Op.Type} | {(x.Op.Rng is {} r?$"{r.Scheme} seed32={r.Seed32}{(r.Streams.Length>0?" streams="+string.Join(",",r.Streams):"")}":"sin semilla")}{(x.Op.Config["Draws"] is JsonArray d?" draws="+d.Count:"")} | {x.Entry.Files.Count(f=>f.BeforeSha256!=f.AfterSha256)}/{x.Entry.Files.Count} | {(same?"=":"DIFF")} | {(varies?"varies":"same")}");
        }
        string[] mustVary=["Personal","Movimientos","Level Up","Movimientos huevo","Evoluciones","Encuentros salvajes","Entrenadores","Pickup"];
        foreach(string name in mustVary)
        {
            int i=runA.FindIndex(r=>r.Step.Name==name);
            check(i>=0&&Files(runA[i].Entry)!=Files(runC[i].Entry),$"{label} {name}: another master gives another result");
        }

        // Manifests after the sequence.
        var ma=Game(a);var mb=Game(b);var mc=Game(c);
        foreach(var (name,m) in new[]{("A",ma),("B",mb),("C",mc)})
        {
            Write(Path.Combine(output,name+"-"+GameManifest),m);var app=App(Path.Combine(output,name));Write(Path.Combine(output,name+"-"+AppManifest),app);
            check(!app.Keys.Any(k=>!k.StartsWith("state/",StringComparison.Ordinal)),$"{label} {name}: no application file inside the game folders ({app.Count} metadata files in its state folder)");
        }
        var (added,removed,modified)=Compare(original,ma);
        Note($"{label}: A vs source: added {added.Length}, removed {removed.Length}, modified {modified.Length}: {string.Join(", ",modified)}");
        check(added.Length==0&&removed.Length==0,$"{label}: the sequence adds and removes no game file");
        var ab=Compare(ma,mb);
        check(ab.Added.Length==0&&ab.Removed.Length==0&&ab.Modified.Length==0,$"{label}: A and B game manifests are identical ({ma.Count} files)");
        var ac=Compare(ma,mc);
        Note($"{label}: A vs C: modified {ac.Modified.Length}: {string.Join(", ",ac.Modified)}");
        check(ac.Modified.Length>0,$"{label}: C differs from A");
        Use(a);int croAfter=CroPending(GameProjectSession.Open(a,false));
        Note($"{label}: CRO/CRR pending after A = {croAfter}");
        check(croBefore!=0||croAfter==0,$"{label}: the sequence keeps the CRO/CRR integrity of the source");
        check(Compare(original,Game(source)) is {Added.Length:0,Removed.Length:0,Modified.Length:0},$"{label}: the source extraction is unchanged");

        // B: undo, redo (undo of the undo) and re-execution from the record, then the same manifest as A.
        Use(b);var history=GameProjectSession.Open(b,false).History;
        // The last two randomizations with a restore point (commits over RestorePoints.MaxBytes keep none) whose files no later step
        // touches, undone newest first.
        var chosen=new List<Result>();
        for(int k=runB.Count-1;k>=0&&chosen.Count<2;k--)
        {
            var r=runB[k];
            bool later=runB.Skip(k+1).Where(x=>!chosen.Contains(x)).Any(x=>x.Entry.Files.Any(f=>r.Entry.Files.Any(g=>g.Path==f.Path)));
            if(r.Step.Draws&&!later&&RestorePoints.Find(history.StorageDirectory,r.Entry.Id) is not null)chosen.Add(r);
            else Note($"{label} B: «{r.Step.Name}» not undone here ({(!r.Step.Draws?"no seed":later?"a later step touches its files":"no restore point, over the size limit")})");
        }
        check(chosen.Count==2,$"{label} B: two randomizations can be undone");
        var (lastStep,previousStep)=(chosen[0],chosen[1]);
        var last=lastStep.Entry;var previous=previousStep.Entry;
        RestorePoints.Undo(history,b,last.Id);
        check(last.Files.All(f=>Hash(Path.Combine(b,f.Path))==f.BeforeSha256),$"{label} B: undo restores the files of «{lastStep.Step.Name}»");
        var undo=history.Read().Entries[^1];
        string? redoBlocked=RestorePoints.WhyNot(history.StorageDirectory,b,undo.Id);
        if(redoBlocked is null)
        {
            RestorePoints.Undo(history,b,undo.Id);
            check(last.Files.All(f=>Hash(Path.Combine(b,f.Path))==f.AfterSha256),$"{label} B: redo (undo of the undo) restores the applied files");
            RestorePoints.Undo(history,b,history.Read().Entries[^1].Id);
        }
        else Note($"{label} B: redo by restore point not available: {redoBlocked}");
        RestorePoints.Undo(history,b,previous.Id);
        check(previous.Files.All(f=>Hash(Path.Combine(b,f.Path))==f.BeforeSha256),$"{label} B: undo of «{previousStep.Step.Name}» after the last one restores its files");
        foreach(var r in new[]{previousStep,lastStep}.Select(x=>runA.Single(a=>a.Step.Name==x.Step.Name)))
        {
            var session=GameProjectSession.Open(b,false);
            r.Step.Run(session,new Draws(Mode.Replay,MasterA,r.Step.Name,r.Op));
        }
        var redone=Game(b);var again=Compare(ma,redone);
        check(again.Added.Length==0&&again.Removed.Length==0&&again.Modified.Length==0,$"{label} B: after undo and re-execution from the record the game manifest equals A");
        Write(Path.Combine(output,"B-final-"+GameManifest),redone);
        File.WriteAllLines(Path.Combine(output,"matrix.txt"),report);
        Console.WriteLine($"{label}: matrix written to {Path.Combine(output,"matrix.txt")}. Gameplay NOT tested.");
    }

    /// <summary><c>--seed-matrix-rebuild &lt;copia A&gt; &lt;imagen nueva&gt; &lt;reextracción nueva&gt;</c>: one Full3DS rebuild, reextracted and compared with A's manifest.</summary>
    internal static void Rebuild(string copy,string image,string reextract,Action<bool,string> check)
    {
        copy=Path.GetFullPath(copy);var expected=Game(copy);
        var project=GameProjectSession.Open(copy,false);
        var built=new GameRomRebuildService(project).BuildAsync(RomRebuildKind.Full3DS,image).GetAwaiter().GetResult();
        Console.WriteLine($"Image: {built.File}, {built.Bytes} bytes, SHA256 {built.Hash}");
        new GameRomExtractionService(copy).ExtractAsync(image,reextract).GetAwaiter().GetResult();
        // The reextraction names the folders RomFS/ExeFS and the ExHeader exheader.bin; .code.bin is the decompressed code.
        var got=new SortedDictionary<string,(long,string)>(StringComparer.Ordinal);
        foreach(string file in Directory.GetFiles(reextract,"*",SearchOption.AllDirectories))
        {
            string relative=Path.GetRelativePath(reextract,file).Replace('\\','/');
            if(relative.StartsWith("RomFS/",StringComparison.Ordinal))relative="ExtractedRomFS/"+relative[6..];
            else if(relative.StartsWith("ExeFS/",StringComparison.Ordinal))relative="ExtractedExeFS/"+(relative=="ExeFS/.code.bin"?"code.bin":relative[6..]);
            else continue;
            got[relative]=(new FileInfo(file).Length,Hash(file));
        }
        var gameExpected=new SortedDictionary<string,(long,string)>(expected.Where(p=>p.Key.StartsWith("Extracted",StringComparison.Ordinal)).ToDictionary(),StringComparer.Ordinal);
        var diff=Compare(gameExpected,got);
        Console.WriteLine($"Reextraction vs copy: added {diff.Added.Length} [{string.Join(", ",diff.Added)}], removed {diff.Removed.Length} [{string.Join(", ",diff.Removed)}], modified {diff.Modified.Length} [{string.Join(", ",diff.Modified)}]");
        check(diff.Added.Length==0&&diff.Removed.Length==0&&diff.Modified.Length==0,$"Reextraction: RomFS and ExeFS match the copy file by file ({gameExpected.Count} files)");
        byte[] exh=File.ReadAllBytes(Path.Combine(reextract,"exheader.bin")),source=File.ReadAllBytes(Path.Combine(copy,"DecryptedExHeader.bin"));
        // The rebuild stores code.bin compressed, so the ExHeader differs only in the code-size fields that compression changes.
        int[] differing=Enumerable.Range(0,Math.Min(exh.Length,source.Length)).Where(i=>exh[i]!=source[i]).ToArray();
        Console.WriteLine($"ExHeader: {exh.Length} bytes vs {source.Length}; differing offsets: {string.Join(",",differing.Select(i=>"0x"+i.ToString("X")))}");
        check(exh.AsSpan(0x200).SequenceEqual(source.AsSpan(0x200,exh.Length-0x200)),"Reextraction: ExHeader ACI and access descriptor (0x200+) identical to the source");
        check(Compare(expected,Game(copy)) is {Added.Length:0,Removed.Length:0,Modified.Length:0},"The copy did not change during the rebuild");
        Console.WriteLine("Gameplay NOT tested.");
    }
}
