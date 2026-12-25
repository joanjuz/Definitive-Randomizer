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

    internal static void Copy(string source,string target)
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
    /// <summary>Throws when the integrity of the copy is not credited, as an editor that is about to write a CRO finds it.</summary>
    private static void CroPreventive(string root)
    {
        if(CroPending(GameProjectSession.Open(root,false))>0)throw new InvalidDataException("CRO/CRR hashes do not match");
    }
    private static int CroPending(GameProjectSession project)=>new GameCroIntegrityService(project).Preview(true).Changes.Count;

    /// <summary>Runs the sequence on one copy. <paramref name="recorded"/> is A's record of every step (B only).</summary>
    /// <summary>Each copy keeps its history and restore points in its own state folder next to it (application metadata, never game content).</summary>
    private static string State(string root)=>root+"-state";
    internal static void Use(string root){Directory.CreateDirectory(State(root));Environment.SetEnvironmentVariable("PROGRESSIVE_STATE_DIR",State(root));}
    private static List<Result> Sequence(string root,Mode mode,ulong master,IReadOnlyList<Result>? recorded,Action<bool,string> check,string label,string[]? names=null)
    {
        Use(root);
        var session=GameProjectSession.Open(root,false);var steps=Steps().Where(s=>s.Applies(session.GameConfiguration)&&(names is not {Length:>0}||names.Contains(s.Name))).ToArray();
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

    /// <summary>
    /// <c>--seed-matrix-single &lt;extracción&gt; &lt;salida nueva&gt;</c>: sequence A once, on a light copy (archives over <see cref="Heavy"/>,
    /// models and textures no step reads, are left empty). Two builds that write the same manifest generate the same game.
    /// </summary>
    internal static string Single(string source,string output,Action<bool,string> check)
    {
        source=Path.GetFullPath(source);output=Path.GetFullPath(output);
        if(Directory.Exists(output)||File.Exists(output))throw new IOException("Use a new output folder.");
        string copy=Path.Combine(output,"A");Light(source,copy);
        SortedDictionary<string,(long Bytes,string Sha)> All()=>LightGame(copy);
        Repair(copy);
        var before=All();Sequence(copy,Mode.Original,MasterA,null,check,Path.GetFileName(source));var after=All();
        Write(Path.Combine(output,GameManifest),after);
        var (added,removed,modified)=Compare(before,after);
        Console.WriteLine($"added {string.Join(", ",added)}; removed {removed.Length}; modified {modified.Length}: {string.Join(", ",modified)}");
        return copy;
    }
    internal static SortedDictionary<string,(long Bytes,string Sha)> LightGame(string copy)=>new(Directory.GetFiles(copy,"*",SearchOption.AllDirectories)
        .ToDictionary(f=>Path.GetRelativePath(copy,f).Replace('\\','/'),f=>(new FileInfo(f).Length,Hash(f))),StringComparer.Ordinal);
    /// <summary>The steps of sequence A named (all when empty), as the editors record them, on a copy already made.</summary>
    internal static void Steps(string copy,Action<bool,string> check,params string[] names)=>Sequence(copy,Mode.Original,MasterA,null,check,Path.GetFileName(copy),names);
    internal static void Light(string source,string copy)
    {
        const long Heavy=40L<<20;
        Directory.CreateDirectory(copy);
        foreach(string folder in new[]{"ExtractedRomFS","ExtractedExeFS","RomFS","ExeFS"}.Select(f=>Path.Combine(source,f)).Where(Directory.Exists))
            foreach(string file in Directory.GetFiles(folder,"*",SearchOption.AllDirectories))
            {
                string target=Path.Combine(copy,Path.GetRelativePath(source,file));Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if(new FileInfo(file).Length>Heavy&&!file.EndsWith(Path.Combine("a","0","8","2"))&&!file.EndsWith(Path.Combine("a","0","8","3"))&&!file.EndsWith(Path.Combine("a","0","1","3"))&&!file.EndsWith(Path.Combine("a","0","4","1")))File.WriteAllBytes(target,[]);else File.Copy(file,target);
            }
    }
    /// <summary>A mod can ship CROs with stale internal hashes: the editors that touch a CRO ask for this repair first, as a user would do it.</summary>
    internal static void Repair(string copy)
    {
        Use(copy);
        try{CroPreventive(copy);}
        catch(InvalidDataException e)
        {
            Console.WriteLine("CRO/CRR repaired first: "+e.Message.Split('.')[0]);
            var integrity=new GameCroIntegrityService(GameProjectSession.Open(copy,false));integrity.Apply(integrity.Preview(true));
        }
    }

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

    /// <summary><c>--seed-matrix-rebuild &lt;copia A&gt; &lt;imagen nueva&gt; &lt;reextracción nueva&gt;</c>: one Full3DS rebuild, then <see cref="Verify"/>.</summary>
    internal static void Rebuild(string copy,string image,string reextract,Action<bool,string> check)
    {
        var project=GameProjectSession.Open(Path.GetFullPath(copy),false);
        var built=new GameRomRebuildService(project).BuildAsync(RomRebuildKind.Full3DS,image).GetAwaiter().GetResult();
        Console.WriteLine($"Image: {built.File}, {built.Bytes} bytes, SHA256 {built.Hash}");
        new GameRomExtractionService(copy).ExtractAsync(image,reextract).GetAwaiter().GetResult();
        Verify(copy,image,reextract,check);
    }

    private static readonly (int Start,int End,string Name,bool Allowed)[] NcchFields=
    [
        (0x000,0x100,"firma RSA",true),(0x100,0x104,"magia NCCH",false),(0x104,0x108,"tamaño del contenido",true),(0x108,0x110,"ID de partición",false),
        (0x110,0x112,"código de creador (CTRUtil fija «01», CTR.cs)",true),(0x112,0x114,"versión NCCH",false),(0x114,0x118,"semilla de verificación",true),(0x118,0x120,"ID de programa",false),
        (0x120,0x130,"reservado",true),(0x130,0x150,"hash del logo",true),(0x150,0x160,"código de producto",false),(0x160,0x180,"hash del ExHeader",true),
        (0x180,0x184,"tamaño del ExHeader",false),(0x184,0x188,"reservado",true),(0x188,0x18F,"indicadores",false),(0x18F,0x190,"indicador de cifrado",true),
        (0x190,0x1A0,"regiones plain y logo",true),(0x1A0,0x1C0,"regiones ExeFS y RomFS",true),(0x1C0,0x1E0,"hash del superbloque ExeFS",true),(0x1E0,0x200,"hash del superbloque RomFS",true),
    ];
    /// <summary>
    /// <c>--seed-matrix-verify &lt;copia A&gt; &lt;imagen&gt; &lt;reextracción existente&gt;</c>: checks an existing rebuild without rebuilding.
    /// RomFS and ExeFS file by file; the whole ExHeader (length and every differing byte; only the compressed-code flag may change);
    /// the whole NCCH header field by field (identity unchanged; signature, sizes, regions, hashes and the crypto flag are the
    /// rebuild's own); plain region and logo identical to the source.
    /// </summary>
    internal static void Verify(string copy,string image,string reextract,Action<bool,string> check)
    {
        copy=Path.GetFullPath(copy);var expected=Game(copy);
        string imageHash=Hash(image);var manifest=System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(reextract,"extraction-manifest.json")))!;
        Console.WriteLine($"Image: {image}, {new FileInfo(image).Length} bytes, SHA256 {imageHash}");
        check(string.Equals(manifest["SourceSha256"]!.GetValue<string>(),imageHash,StringComparison.OrdinalIgnoreCase),"The reextraction was made from this image (SHA-256 in extraction-manifest.json)");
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

        // ExHeader, whole: SCI flags at 0x0D, bit 0 = code.bin compressed in ExeFS.
        byte[] exh=File.ReadAllBytes(Path.Combine(reextract,"exheader.bin")),source=File.ReadAllBytes(Path.Combine(copy,"DecryptedExHeader.bin"));
        int[] differing=Enumerable.Range(0,Math.Max(exh.Length,source.Length)).Where(i=>i>=exh.Length||i>=source.Length||exh[i]!=source[i]).ToArray();
        Console.WriteLine($"ExHeader: {exh.Length} bytes (source {source.Length}); differing bytes: {(differing.Length==0?"none":string.Join(", ",differing.Select(i=>$"0x{i:X} {(i<source.Length?source[i].ToString("X2"):"--")}→{(i<exh.Length?exh[i].ToString("X2"):"--")}")))}");
        bool compressed=manifest["CodeDecompressed"]!.GetValue<bool>();
        check(exh.Length==source.Length,"ExHeader: same length as the source");
        check(differing.All(i=>i==0xD&&(exh[i]^source[i])==1&&(exh[i]&1)==1&&compressed),
            "ExHeader: no difference, or only bit 0 of 0x0D (compressed code.bin) set by the rebuild, which stores code.bin compressed (CodeDecompressed in the reextraction)");

        // NCCH header, whole, field by field.
        string headerPath=new[]{"HeaderNCCH0.bin","HeaderNCCH.bin"}.Select(n=>Path.Combine(copy,n)).First(File.Exists);
        byte[] all=File.ReadAllBytes(headerPath),old=all[^0x200..],ncch=File.ReadAllBytes(Path.Combine(reextract,"ncchheader.bin"));
        check(ncch.Length==0x200,"NCCH header: 0x200 bytes");
        foreach(var (start,end,name,allowed) in NcchFields)
        {
            bool same=old.AsSpan(start,end-start).SequenceEqual(ncch.AsSpan(start,end-start));
            if(!same)Console.WriteLine($"NCCH 0x{start:X3}-0x{end-1:X3} {name}: {Convert.ToHexString(old,start,Math.Min(16,end-start))}… → {Convert.ToHexString(ncch,start,Math.Min(16,end-start))}…{(allowed?" (propio de la reconstrucción)":"")}");
            if(!allowed)check(same,$"NCCH header: {name} unchanged");
        }
        check(ncch[0x110]==(byte)'0'&&ncch[0x111]==(byte)'1',"NCCH header: maker code «01», the value CTRUtil writes in every rebuild (CTR.cs)");
        check(SHA256.HashData(exh.AsSpan(0,0x400)).AsSpan().SequenceEqual(ncch.AsSpan(0x160,0x20)),"NCCH header: its ExHeader hash matches the reextracted ExHeader");
        foreach(var (rebuilt,original) in new[]{("plain.bin","PlainRGN.bin"),("logo.bcma.lz","LogoLZ.bin")})
        {
            string a=Path.Combine(reextract,rebuilt),b=Path.Combine(copy,original);
            check(File.Exists(a)==File.Exists(b)&&(!File.Exists(a)||File.ReadAllBytes(a).AsSpan().SequenceEqual(File.ReadAllBytes(b))),$"{rebuilt}: identical to the source {original}");
        }
        check(Compare(expected,Game(copy)) is {Added.Length:0,Removed.Length:0,Modified.Length:0},"The copy is unchanged");
        Console.WriteLine("Gameplay NOT tested.");
    }

    /// <summary>
    /// <c>--seed-matrix-report &lt;salida de --seed-matrix-real&gt;</c>, read only: from the histories of A, B and C.
    /// For each step of C, whether its inputs (files it replaced, dependencies and preconditions) equal those of A: then the
    /// difference comes from the seed alone; otherwise the seed and the earlier steps both change it. And the entries B recorded
    /// after the sequence: undo, redo and re-execution.
    /// </summary>
    internal static void Report(string output,Action<bool,string> check)
    {
        output=Path.GetFullPath(output);
        (HistoryEntry Entry,HistoryExtensionEntry? Link)[] Read(string name)
        {
            string root=Path.Combine(output,name);Use(root);var snapshot=GameProjectSession.Open(root,false).History.ReadExtended();
            return snapshot.Document.Entries.Select(e=>(e,snapshot.Links.TryGetValue(e.Id,out var l)?l:null)).ToArray();
        }
        var a=Read("A");var b=Read("B");var c=Read("C");
        static Dictionary<string,string?> Inputs(HistoryEntry e,HistoryOperationRecord op)=>
            e.Files.Select(f=>("file:"+f.Path.Replace('\\','/'),(string?)f.BeforeSha256))
            .Concat(op.Dependencies.Concat(op.Preconditions).Select(r=>(r.Kind+":"+r.Ref.Replace('\\','/'),r.Sha256)))
            .GroupBy(x=>x.Item1).ToDictionary(g=>g.Key,g=>g.First().Item2);
        check(a.Length==c.Length,"A and C have the same number of entries");
        Console.WriteLine("paso | operación | resultado A≠C | entradas A=C | causa | entradas distintas");
        for(int i=0;i<a.Length;i++)
        {
            var (ea,la)=a[i];var (ec,lc)=c[i];
            if(la?.Op is not {} oa||lc?.Op is not {} oc)continue;
            var (ia,ic)=(Inputs(ea,oa),Inputs(ec,oc));
            string[] other=ia.Keys.Union(ic.Keys).Where(k=>!ia.TryGetValue(k,out var x)||!ic.TryGetValue(k,out var y)||!string.Equals(x,y,StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToArray();
            bool result=!ea.Files.Select(f=>f.Path+f.AfterSha256).SequenceEqual(ec.Files.Select(f=>f.Path+f.AfterSha256));
            string cause=!result?"sin variación":oa.Rng is null?"sin semilla: solo entradas":other.Length==0?"solo semilla":"semilla y pasos anteriores";
            Console.WriteLine($"{i+1} | {oa.Type} | {(result?"sí":"no")} | {(other.Length==0?"sí":"no")} | {cause} | {string.Join(", ",other)}");
        }
        int n=a.Length;
        Console.WriteLine($"B: {b.Length} entries, {n} from the sequence; afterwards:");
        foreach(var (e,l) in b.Skip(n))
            Console.WriteLine($"  {e.Action} | {(l?.Reversal is {} r?$"reversal {r.Effect} of {r.UndoOf}":l?.Op is {} o?$"op {o.Type} {o.Rng?.Scheme} {o.Rng?.Derivation?.Mode} operation={o.Rng?.Derivation?.Operation}":"no record")} | files {string.Join(", ",e.Files.Select(f=>f.Path.Replace('\\','/')))}");
        check(b.Length>n,"B recorded the undo, redo and re-execution entries");
    }
}
