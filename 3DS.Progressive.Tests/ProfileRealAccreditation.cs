using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using pk3DS.Core;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Services;

/// <summary>One editor call that records one Profile V2 operation, usable on a real project of the listed versions.</summary>
internal sealed record RealCase(string Block,string Type,string Label,GameVersion[] Games,Action<GameProjectSession> Apply);

/// <summary>
/// <c>--profile-v2-real &lt;extracción verificada (solo lectura)&gt; &lt;salida nueva&gt;</c> (P1.4 closure): Profile V2 on private copies of
/// a real extraction. A: every editor case of the synthetic suites that applies to this game, one after another, as the editors record them.
/// B: the profile built from A's history, planned and run in one application. Per operation: the same type, configuration, seed and written
/// files as the editor; at the end, the same game files, and the profile rebuilt from B equal to A's. Never touches the source; A stays as
/// the candidate of the family.
/// </summary>
internal static class ProfileRealAccreditation
{
    private sealed record Row(RealCase Case,string Editor,string? OperationId=null);

    private static readonly Dictionary<string,int> On=new(){["Enable"]=1};

    /// <summary>D4-B and D4-C with the production services (the synthetic suites use stand-in profiles).</summary>
    private static IEnumerable<RealCase> Patches()
    {
        GameVersion[] usum=[GameVersion.USUM],gen6=[GameVersion.XY,GameVersion.ORAS];
        yield return new("D4-B","patch.catch-zones","Catch Zones (manifiesto distribuido)",gen6,s=>{var e=new GameCatchZoneService(s);e.Apply(e.Preview());});
        yield return new("D4-B","patch.trainer-classes","clases de entrenador",[GameVersion.XY],s=>{var e=new GameXYTrainerClassService(s);e.Apply(e.Preview());});
        yield return new("D4-B","patch.mega-unlock","Mega desde el inicio",usum,s=>{var e=new GameMegaUnlockService(s);var (file,changes)=e.Preview();e.Apply(file,changes);});
        yield return new("D4-B","patch.multitype","Multitipo",usum,s=>new GameMultitypeUnlockService(s).Save(1,On));
        yield return new("D4-C","patch.alpha-system","Sistema Alfa",usum,s=>new GameRksUnlockService(s).Save(1,On));
        yield return new("D4-C","patch.mega-ability-sync","Mega Ability Sync",usum,s=>new GameMegaAbilitySyncService(s).Save(1,On));
        yield return new("D4-C","patch.persistent-items","Persistent Items",usum,s=>new GamePersistentItemsService(s).Save(1,On));
        yield return new("D4-C","patch.player-level-caps","Player Level Caps",usum,s=>
        {
            var t=LevelCapTable.Default();var e=new GamePlayerLevelCapService(s);
            e.Apply(e.Preview(new LevelCapTable{Entries=t.Entries.Select((x,i)=>i==0?x with {Cap=17}:x).ToList()}));
        });
        yield return new("D4-C","patch.nature-mints","mentas",usum,s=>{var e=new UsumNatureMintService(s);e.Apply(e.Inspect());});
        yield return new("D4-B","patch.rare-candy","Caramelos Raros personalizados",[GameVersion.ORAS,GameVersion.USUM],s=>new GameRareCandyMultiUseService(s).Save(1,On));
        yield return new("D4-B","patch.disguise","Disfraz",usum,s=>new GameDisguiseUnlockService(s).Save(1,On));
        yield return new("C4","shops.presets","Caramelos Raros en tiendas Gen7",[GameVersion.SM,GameVersion.USUM],s=>{var e=new GameMartService(s);e.AddRareCandies();e.Apply(e.Prepare());});
        yield return new("D4-C","patch.player-level-caps","Player Level Caps X/Y",[GameVersion.XY],s=>{var e=new GameXYPlayerCapsService(s);e.Apply(e.Preview([15,20,25,30,35,40,45,50,55,60]));});
        yield return new("D4-C","patch.persistent-items","Persistent Items X/Y",[GameVersion.XY],s=>new GameGen6PersistentItemsService(s).Save(1,On));
    }

    private static IEnumerable<RealCase> All(GameVersion version,string work)
    {
        string csv=Path.Combine(work,"stats.csv");
        File.WriteAllText(csv,"Entry,Pokemon,HP,ATK,DEF,SPA,SPD,SPE\n1,,111,112,113,114,115,116\n25,,99,,,,,\n",Encoding.UTF8);
        var native=ProfileNativeChecks.Real().ToArray();var patches=Patches().ToArray();
        // First what needs the original data (Catch Zones checks every file against its source; trade randomization already accepts any
        // Pokémon); CRO and CRR integrity last: it repairs what the editors before it left.
        // The D4-C installers also refuse a CRO/CRR integrity already outdated by earlier edits: they go first too.
        string[] first=["patch.catch-zones","trades.accept-any","patch.rare-candy","patch.disguise","patch.nature-mints","patch.mega-ability-sync","patch.persistent-items","patch.player-level-caps"];
        bool First(RealCase c)=>first.Contains(c.Type)||c.Label.StartsWith("Caramelos Raros en tiendas",StringComparison.Ordinal);
        return [..patches.Concat(native).Where(First),..ProfileExecutorChecks.Real(version,csv),..ProfileSecondaryChecks.Real(),..ProfileManualChecks.Real(),
            ..ProfileTemplateChecks.Real(work),..ProfileMapChecks.Real(),..native.Where(c=>c.Type!="patch.cro-integrity"&&!First(c)),
            ..patches.Where(c=>!First(c)),..native.Where(c=>c.Type=="patch.cro-integrity")];
    }

    private static GameVersion Family(GameConfig c)=>c.XY?GameVersion.XY:c.ORAS?GameVersion.ORAS:c.SM?GameVersion.SM:GameVersion.USUM;
    private static string Sha(JsonObject o)=>HistoryCanonical.JsonSha256(o);
    /// <summary>
    /// What both sides must share: without a composite's bookkeeping (one record in the runner, start, parts and close in the editor) and
    /// with every instance an <c>AfterRandom</c> names written as its operation (the runner gives each application new instances).
    /// </summary>
    private static string Normal(JsonObject config,IReadOnlyDictionary<string,string> operationOf)
    {
        var copy=(JsonObject)config.DeepClone();
        foreach(string k in new[]{"Block","Role","Parts","HistoryEntry","AppliedUtc"})copy.Remove(k);
        // How a draw's seed was reached (derived by the editor, explicit in the runner) is provenance, as ProfileEquivalence reads it.
        if(copy["Draws"] is JsonArray draws)foreach(var draw in draws)if(draw?["Derivation"] is JsonObject derivation)derivation.Remove("Mode");
        void Walk(JsonNode? node)
        {
            if(node is JsonObject o)
            {
                if(o["AfterRandom"] is JsonArray after)o["AfterRandom"]=new JsonArray(after.Select(n=>(JsonNode)JsonValue.Create(operationOf.GetValueOrDefault(n!.GetValue<string>(),n.GetValue<string>()))!).OrderBy(n=>n.GetValue<string>(),StringComparer.Ordinal).ToArray());
                foreach(var (_,child) in o.ToArray())Walk(child);
            }
            else if(node is JsonArray array)foreach(var child in array)Walk(child);
        }
        Walk(copy);
        return Sha(copy);
    }
    /// <summary>The accredited normalization of <c>ProfileEquivalence</c>: an editor that does not record its CRO mode ran with the one the runner records.</summary>
    private static JsonObject Marked(JsonObject run,JsonObject editor)
    {
        if(editor["CroIntegrity"] is not null||run["CroIntegrity"] is null)return run;
        var copy=(JsonObject)run.DeepClone();copy.Remove("CroIntegrity");return copy;
    }
    /// <summary>The files an operation left, by its last write: for a composite of the editor, every record of its block.</summary>
    private static string Files(IEnumerable<HistoryEntry> entries)
    {
        var last=new SortedDictionary<string,string>(StringComparer.Ordinal);
        foreach(var e in entries)foreach(var f in e.Files)last[f.Path]=f.AfterSha256;
        return string.Join(";",last.Select(p=>p.Key+">"+p.Value));
    }

    internal static async Task Run(string source,string output,Action<bool,string> check)
    {
        source=Path.GetFullPath(source);output=Path.GetFullPath(output);
        if(Directory.Exists(output)||File.Exists(output))throw new IOException("Use a new output folder.");
        if(output.StartsWith(source+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)||source.StartsWith(output+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
            throw new IOException("Output and source must be separate.");
        Directory.CreateDirectory(output);
        var report=new List<string>();void Note(string line){Console.WriteLine(line);report.Add(line);}
        // Every difference is collected and reported in the matrix; the run fails at the end if there is any.
        var failures=new List<string>();void Soft(bool ok,string name){if(ok)check(true,name);else{failures.Add(name);Console.WriteLine("DIFF: "+name);}}
        var original=DeterministicMatrixProbe.Game(source);
        string a=Path.Combine(output,"A"),b=Path.Combine(output,"B"),work=Path.Combine(output,"work");Directory.CreateDirectory(work);
        foreach(string copy in new[]{a,b})
        {
            DeterministicMatrixProbe.Copy(source,copy);
            var start=DeterministicMatrixProbe.Game(copy);
            check(start.Count==original.Count&&start.All(p=>original.TryGetValue(p.Key,out var o)&&o==p.Value),Path.GetFileName(copy)+": the copy starts identical to the source ("+start.Count+" files)");
        }

        // A: the editors, one after another.
        DeterministicMatrixProbe.Use(a);
        var version=Family(GameProjectSession.Open(a,false).GameConfiguration);
        Note("# Profile V2 sobre "+Path.GetFileName(source)+" ("+version+")");
        var rows=new List<Row>();
        foreach(var item in All(version,work).Where(c=>c.Games.Contains(version)))
        {
            var session=GameProjectSession.Open(a,false);int before=session.History.ReadExtended().Effective().Count();
            try{item.Apply(session);}
            catch(Exception e){rows.Add(new(item,"el editor no aplica: "+e.GetType().Name+" "+e.Message.Split('\n')[0]));continue;}
            var effective=GameProjectSession.Open(a,false).History.ReadExtended().Effective().ToArray();
            if(effective.Length==before){rows.Add(new(item,"sin cambios"));continue;}
            var op=effective[^1].Operation;
            rows.Add(new(item,op.Type==item.Type?"aplicado":"registró "+op.Type,op.OperationId));
        }
        var editorA=GameProjectSession.Open(a,false);var recordedA=editorA.History.ReadExtended().Effective().ToArray();
        var profile=ProfileExecutorChecks.FromHistory(editorA);
        Note("A: "+rows.Count(r=>r.OperationId is not null)+" operaciones registradas por los editores, perfil de "+profile.Operations.Length+" operaciones.");

        var results=new Dictionary<string,string>();
        // B: one profile, one application.
        DeterministicMatrixProbe.Use(b);
        var plan=ProfileRunner.Plan(profile,GameProjectSession.Open(b,false),new());
        foreach(var p in plan.Problems)Note("plan: "+p.Code+" "+p.Operation+" "+p.Message);
        Soft(plan.Executable,"B: the profile of A's history plans on a copy of the same extraction");
        if(!plan.Executable){Finish();return;}
        var run=await ProfileRunner.ExecuteAsync(plan,GameProjectSession.Open(b,false));
        var recordedB=GameProjectSession.Open(b,false).History.ReadExtended().Effective().ToArray();
        Soft(recordedB.Length==profile.Operations.Length,"B: one record per profile operation ("+recordedB.Length+"/"+profile.Operations.Length+")");
        var gameA=DeterministicMatrixProbe.Game(a);var gameB=DeterministicMatrixProbe.Game(b);
        var (added,removed,modified)=DeterministicMatrixProbe.Compare(gameA,gameB);
        Note("Archivos del juego A frente a B: "+added.Length+" añadidos, "+removed.Length+" quitados, "+modified.Length+" distintos"+(modified.Length>0?": "+string.Join(", ",modified.Take(8)):""));
        Soft(added.Length+removed.Length+modified.Length==0,"B: the runner leaves exactly the editors' game files");
        var changed=DeterministicMatrixProbe.Compare(original,gameA);
        Note("Respecto del original: "+(changed.Added.Length+changed.Removed.Length+changed.Modified.Length)+" archivos del juego cambian.");
        Soft(!run.Verified,"B: the report never verifies");

        // Per operation, matched by identity (a profile operation keeps the history's operation id): type, configuration, seed, contents and
        // written files; then the rebuilt profile.
        var rebuilt=ProfileExecutorChecks.FromHistory(GameProjectSession.Open(b,false));
        var inB=recordedB.ToDictionary(r=>r.Operation.OperationId,StringComparer.Ordinal);
        var operationOfA=recordedA.ToDictionary(r=>r.Operation.InstanceId,r=>r.Operation.OperationId,StringComparer.Ordinal);
        var operationOfB=recordedB.ToDictionary(r=>r.Operation.InstanceId,r=>r.Operation.OperationId,StringComparer.Ordinal);
        IEnumerable<HistoryEntry> Block((HistoryEntry Entry,HistoryOperationRecord Operation) x)=>
            x.Operation.Config["Block"]?.GetValue<string>() is {} block?recordedA.Where(r=>r.Operation.Config["Block"]?.GetValue<string>()==block||
                (x.Operation.Config["Parts"] as JsonArray??[]).Any(n=>n!.GetValue<string>()==r.Operation.OperationId)).Select(r=>r.Entry):[x.Entry];
        var rebuiltById=rebuilt.Operations.ToDictionary(o=>o.Id,StringComparer.Ordinal);
        var units=run.Units.SelectMany(u=>u.Operations.Select(o=>(o,u))).ToDictionary(x=>x.o,x=>x.u,StringComparer.Ordinal);
        foreach(var x in recordedA)
        {
            string id=x.Operation.OperationId;
            var p=profile.Operations.FirstOrDefault(o=>o.Id==id);
            if(p is null&&recordedA.FirstOrDefault(c=>c.Operation.Config["Role"]?.GetValue<string>()=="complete"&&c.Operation.OperationId!=id&&Block(c).Contains(x.Entry)) is {Operation:{} whole})
            {results[id]="parte del template compuesto "+whole.OperationId;continue;}
            if(p is null)
            {
                results[id]="fuera del perfil: "+(profile.Coverage.Omitted.FirstOrDefault(o=>o.What.Contains(id,StringComparison.Ordinal)||o.What.Contains(x.Operation.Type,StringComparison.Ordinal))?.Reason??"sin omisión declarada");
                continue;
            }
            var problems=new List<string>();
            if(!inB.TryGetValue(id,out var y))problems.Add("sin registro en B");
            else
            {
                if(y.Operation.Type!=x.Operation.Type)problems.Add("tipo");
                if(Normal(Marked(y.Operation.Config,x.Operation.Config),operationOfB)!=Normal(x.Operation.Config,operationOfA))problems.Add("configuración");
                if(y.Operation.Rng?.Seed32!=x.Operation.Rng?.Seed32||(y.Operation.Rng is null)!=(x.Operation.Rng is null))problems.Add("semilla");
                if(!y.Operation.Embedded.SequenceEqual(x.Operation.Embedded))problems.Add("contenidos");
                if(Files([y.Entry])!=Files(Block(x)))problems.Add("archivos escritos");
            }
            if(!rebuiltById.TryGetValue(id,out var q)||q.Type!=p.Type||Normal(Marked(q.Config,p.Config),operationOfB)!=Normal(p.Config,operationOfA)||q.Rng.Seed?.Seed32!=p.Rng.Seed?.Seed32||!q.Requires.SequenceEqual(p.Requires)||!q.Embedded.SequenceEqual(p.Embedded))
                problems.Add("perfil reconstruido");
            string potential=units.TryGetValue(id,out var unit)?p.Reproduction.Potential+" → "+unit.Potential:"?";
            results[id]=problems.Count==0?"igual al editor ("+(x.Operation.Rng is null?"sin semilla":"semilla "+x.Operation.Rng.Seed32)+"; potencial "+potential+")":"DIFIERE: "+string.Join(", ",problems);
            Soft(problems.Count==0,version+" "+x.Operation.Type+" "+id+": runner equal to the editor on real data"+(problems.Count>0?" ("+string.Join(", ",problems)+")":""));
        }
        foreach(var o in profile.Coverage.Omitted)Note("Omisión del perfil: "+o.What+" — "+o.Reason);

        Finish();
        void Finish()
        {
        Note("");Note("| Bloque | Tipo | Caso | Editor | Runner V2 |");Note("|---|---|---|---|---|");
        foreach(var r in rows)Note("| "+r.Case.Block+" | `"+r.Case.Type+"` | "+r.Case.Label+" | "+r.Editor+" | "+(r.OperationId is {} id&&results.TryGetValue(id,out var res)?res:"—")+" |");
        File.WriteAllLines(Path.Combine(output,"MATRIZ-"+version+".md"),report,new UTF8Encoding(false));
        DeterministicMatrixProbe.Write(Path.Combine(output,"A-game.sha256"),DeterministicMatrixProbe.Game(a));
        if(Directory.Exists(work))Directory.Delete(work,true);
        check(failures.Count==0,version+": Profile V2 on real data equal to the editors ("+failures.Count+" differences: "+string.Join(" · ",failures)+")");
        }
    }
}
