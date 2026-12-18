using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using static ProfileSecondaryChecks;

/// <summary>
/// Authoring tool of the official catalog (P2.2-C, OF-03 Definitive Progressive). Runner option, never part of the application. Each document is
/// built on a private copy of a clean extraction of its title: the editors apply OF-03 (Roadmaps P2/04 §2, Standard curve) and record the
/// history, the profile is created from that history, and the identities are rewritten to the catalog's deterministic ones (<see cref="OfficialCatalog.OperationId"/>
/// with the slot in <c>section</c>), seeds become <c>derived</c> and the policy <c>per-run</c>. Every document is read back with the strict
/// reader and the manifest is written. Same extractions and configuration, same bytes. The documents carry configuration, identities,
/// fingerprints and positions only: <see cref="ContentFindings"/> reports anything that could be game data, as a failure. Extractions are only read.
/// </summary>
internal static class OfficialCatalogAuthoring
{
    internal const string Key="OF-03",Name="Definitive Progressive",CatalogVersion="2026.12-of04";
    private static readonly DateTime Stamp=new(2026,12,17,0,0,0,DateTimeKind.Utc);
    /// <summary>Only draws the seeds of the capture; every document derives its own per run.</summary>
    private const ulong AuthorMaster=0x0F03_2026_1217UL;
    private static readonly Dictionary<string,int> On=new(){["Enable"]=1};
    /// <summary>
    /// P2.2-F (D-06, Standard of OF-03): the Progressive BST rows 4–6 of wild encounters and trainers. Rows 1–3 keep the editors' Standard
    /// (180–320, 220–380, 280–450); Soft and Hard are not touched.
    /// </summary>
    private static readonly (int Row,int MinLevel,int MaxLevel,int MinBst,int MaxBst)[] CalibratedBst=[(3,31,40,320,500),(4,41,50,380,560),(5,51,100,420,680)];
    private static (string,int)[] BstOptions(IProjectEditor e)
    {
        var defaults=EditorValues.Flatten(e.RandomOptions);
        var values=new List<(string,int)>();
        foreach(var (row,lo,hi,min,max) in CalibratedBst)
        {
            string k=$"BST.{row}.";
            if(defaults[k+"MinLevel"]!=lo||defaults[k+"MaxLevel"]!=hi)throw new InvalidDataException($"El editor no tiene el tramo {lo}–{hi} en la fila {row+1} de Progressive BST.");
            values.AddRange([(k+"MinBST",min),(k+"MaxBST",max)]);
        }
        return [..values];
    }
    /// <summary>Highest level of a trainer's team in the project.</summary>
    private static int TrainerAce(GameProjectSession s,int id)
    {
        var f=new GameTrainerService(s).Read(id).SelectMany(g=>g.Fields).GroupBy(x=>x.Key).ToDictionary(g=>g.Key,g=>g.First().Value);
        return Enumerable.Range(0,f["Count"]).Max(i=>f[$"P{i}.Level"]);
    }
    /// <summary>P2.2-F: Gen6 field items keep their Rare Candy slots (item 50): they leave the scope, so the randomization never draws them.</summary>
    private const int RareCandy=50;

    internal sealed record Doc(string File,string Family,string Source,string[] Titles);
    /// <summary>The seven documents of OF-03 (D-03 c): US and UM; X and Y (Persistent Items); Omega Ruby with Rare Candy and Alpha Sapphire without; one SM document built on Sun.</summary>
    internal static readonly Doc[] Docs=
    [
        new("OF-03.XY.X.drprofile.json","XY","X",["X"]),new("OF-03.XY.Y.drprofile.json","XY","Y",["Y"]),
        new("OF-03.ORAS.OR.drprofile.json","ORAS","OR",["OR"]),new("OF-03.ORAS.AS.drprofile.json","ORAS","AS",["AS"]),
        new("OF-03.SM.drprofile.json","SM","S",["S","M"]),
        new("OF-03.USUM.US.drprofile.json","USUM","US",["US"]),new("OF-03.USUM.UM.drprofile.json","USUM","UM",["UM"]),
    ];
    internal static readonly string[] Titles=["X","Y","OR","AS","S","M","US","UM"];

    /// <summary>A private copy of a whole extraction; the source is only read.</summary>
    internal static void CopyTree(string source,string target)
    {
        if(Directory.Exists(target))throw new IOException("La copia ya existe: "+target);
        foreach(string file in Directory.EnumerateFiles(source,"*",SearchOption.AllDirectories))
        {
            string to=Path.Combine(target,Path.GetRelativePath(source,file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);File.Copy(file,to);
        }
    }

    internal sealed record Step(string Slot,string Type,Func<GameProjectSession,RngContext,Task> Apply);

    private static Dictionary<string,int> Set(IProjectEditor e,params (string Key,int Value)[] values)=>Set(e.RandomOptions,values);
    private static Dictionary<string,int> Set(IReadOnlyList<EditorGroup> groups,params (string Key,int Value)[] values)
    {
        var options=EditorValues.Flatten(groups);
        foreach(var (k,v) in values){if(!options.ContainsKey(k))throw new InvalidDataException("El editor no tiene la opción "+k+".");options[k]=v;}
        return options;
    }

    /// <summary>OF-03 in canonical order (P2/07 §1): native patches, Personal, evolutions, learnsets, TMs and tutors, encounters, trainers, items.</summary>
    internal static IEnumerable<Step> Steps(string family,string title)
    {
        bool gen6=family is "XY" or "ORAS",usum=family=="USUM";
        // 1. B-QOL of the family, without Player Level Caps (H-02: title-bound pieces only in their title's document).
        if(family=="XY")
        {
            yield return new("trainer-classes","patch.trainer-classes",(s,_)=>{var e=new GameXYTrainerClassService(s);e.Apply(e.Preview());return Task.CompletedTask;});
            yield return new("persistent-items","patch.persistent-items",(s,_)=>{new GameGen6PersistentItemsService(s).Save(1,On);return Task.CompletedTask;});
        }
        if(family=="ORAS"&&title=="OR")
            yield return new("rare-candy","patch.rare-candy",(s,_)=>{new GameRareCandyMultiUseService(s).Save(1,On);return Task.CompletedTask;});
        if(gen6)
            yield return new("trades-accept-any","trades.accept-any",(s,_)=>{var e=new GameTrade6Service(s);e.Apply(e.Preview(Set(e,("Offers",0)),All(e),RngContext.Legacy(0,RngContext.LocalRandom)));return Task.CompletedTask;});
        if(usum)
        {
            yield return new("mega-ability-sync","patch.mega-ability-sync",(s,_)=>{new GameMegaAbilitySyncService(s).Save(1,On);return Task.CompletedTask;});
            yield return new("persistent-items","patch.persistent-items",(s,_)=>{new GamePersistentItemsService(s).Save(1,On);return Task.CompletedTask;});
            yield return new("nature-mints","patch.nature-mints",(s,_)=>{var e=new UsumNatureMintService(s);e.Apply(e.Inspect());return Task.CompletedTask;});
            yield return new("rare-candy","patch.rare-candy",(s,_)=>{new GameRareCandyMultiUseService(s).Save(1,On);return Task.CompletedTask;});
            if(RelearnerIncluded)yield return new("move-relearner","patch.move-relearner",async (s,_)=>{var e=new GameUsumRelearnerService(s);e.Apply(await e.PrepareAsync(_=>{}));});
        }
        if(family is "SM" or "USUM")
            yield return new("obedience","patch.gen7-adjustments",(s,_)=>{Gen7Adjustments.ApplyObedience(s,Gen7Adjustments.PreviewObedience(s)??throw new InvalidDataException("Obediencia sin cambios."));return Task.CompletedTask;});
        if(usum)
        {
            yield return new("ultra-warp-hint","patch.gen7-adjustments",(s,_)=>{var (files,changes)=Gen7Adjustments.PreviewUltraWarpHint(s);Gen7Adjustments.ApplyUltraWarpHint(s,files,changes);return Task.CompletedTask;});
            yield return new("trades-accept-any","trades.accept-any",(s,_)=>{var e=new GameStaticEncounterService(s);e.Apply(e.PreviewTradeAcceptAny());return Task.CompletedTask;});
        }
        // 4. Personal.
        yield return new("quick-hatch","personal.modify",(s,_)=>{s.ApplyPersonalPreview(s.PreviewPersonal(BatchAction.PersonalModify,new(){QuickHatch=true},s.Entries.Select(e=>e.Index).ToArray()));return Task.CompletedTask;});
        // 5. Evolutions.
        yield return new("remove-trade","evolutions.remove-trade",(s,_)=>{var e=new GameEvolutionService(s);e.Apply(e.Preview(Set(e,("Operation",3)),All(e),null));return Task.CompletedTask;});
        // 6. Learnsets.
        yield return new("level-up","level-up-moves.randomize",(s,r)=>
        {
            var l=new GameLevelUpService(s);
            l.ApplyRandomization(l.PrepareSeededRandomization(new LevelUpRandomSettings(AllowHms:false,BiasByType:true,StabPercent:50,Expand:false,ExpandTo:12,
                StartWithFour:true,Spread:true,SpreadTo:60,ExcludeFixedDamage:true,ScalePowerByLevel:true){PowerCaps=TrainerMovePowerTable.Default},r));
            return Task.CompletedTask;
        });
        yield return new("egg-moves","egg-moves.randomize",(s,r)=>
        {
            var e=new GameEggMoveService(s);var o=gen6?Set(e,("Expand",0),("STAB",1),("STABPercent",50),("Hms",0)):Set(e,("Expand",0),("STAB",1),("STABPercent",50));
            e.Apply(e.Preview(o,All(e),r));return Task.CompletedTask;
        });
        // 7. TMs and tutors (Gen6 only: Gen7 drafts keep their recorded seed, H-01).
        if(gen6)
        {
            yield return new("machines","machines.randomize",(s,r)=>{var e=new GameMachine6Service(s);e.Apply(e.Preview(Set(e,("Tms",1),("Hms",0),("Field",0)),All(e),r));return Task.CompletedTask;});
            yield return new("machine-compatibility","machines.compatibility",(s,_)=>{var e=new GameTmCompatibilityService(s);e.Apply(e.Preview(sanity:true,follow:true));return Task.CompletedTask;});
        }
        if(family=="ORAS")
        {
            yield return new("tutors","tutors.randomize",(s,r)=>{var e=new GameTutor6Service(s);e.Apply(e.Preview(Set(e,("Moves",1),("Hms",0)),All(e),r));return Task.CompletedTask;});
            yield return new("tutor-compatibility","tutors.compatibility",(s,_)=>{var e=new GameTutor6CompatibilityService(s);e.Apply(e.Preview(sanity:true,follow:true));return Task.CompletedTask;});
        }
        // 8. Encounters.
        yield return new("wild","encounters.randomize",(s,r)=>
        {
            var e=new GameEncounterService(s);
            var o=Set(e,[("Progressive",1),("Legends",0),("Events",0),("UniquePerTable",1),("RelaxBST",1),("ModifyLevel",1),("LevelScale",100),..BstOptions(e)]);
            if(!gen6)o["PreservePlaceholders"]=1;
            e.Apply(e.PreviewSeeded(o,All(e),r));return Task.CompletedTask;
        });
        yield return new("statics","statics.randomize",(s,r)=>
        {
            if(gen6)
            {
                var e=new GameStaticEncounter6Service(s);
                e.Apply(e.Preview(Set(e,("BST",30),("LegendToLegend",1),("BasicStarter",1),("RemoveLocks",0),("PreserveMega",1)),All(e),r));
            }
            else
            {
                var e=new GameStaticEncounterService(s);
                e.Apply(e.PreviewRecords(Set(e,("SimilarBST",1),("BST",30),("LegendToLegend",1),("BasicStarter",1),("ForceTotem",1),("NoLegendGifts",1),("ShinyLock",1),("RemoveLocks",0)),All(e),r));
            }
            return Task.CompletedTask;
        });
        if(usum)
        {
            yield return new("totem-bst","statics.totem-bst",(s,r)=>{var e=new GameStaticEncounterService(s);e.Apply(e.PreviewTotemRules(e.TotemRules().ToArray(),true,r));return Task.CompletedTask;});
            // P2.2-F: cap = OF-03 ace of the next boss − 1. Only Ribombee (static 162) is above it, below Hapu; Ultra Necrozma (160) has no rule.
            yield return new("totem-level-caps","statics.totem-level-caps",(s,r)=>
            {
                var e=new GameStaticEncounterService(s);var rows=e.TotemRules().ToArray();
                int hapu=TrainerAce(s,497);
                foreach(var row in rows){row.Use=row.Id==162&&row.CurrentLevel>=hapu;row.LevelCap=row.Use?hapu-1:0;}
                if(!rows.Any(x=>x.Use))throw new InvalidDataException("Ribombee ya está por debajo de Hapu: los topes no cambian nada.");
                e.Apply(e.PreviewTotemRules(rows,false));return Task.CompletedTask;
            });
        }
        // 9. Trainers: Progressive BST, Standard scaling and Move Power, fully evolved from 45, six Pokémon, strong stats, better movesets and Smart Items for important trainers and bosses.
        if(OperatingSystem.IsWindows())
            yield return new("trainers","trainers.randomize",(s,r)=>
            {
                var t=new GameTrainerService(s);
                var common=new List<(string,int)>{("CHK_RandomPKM",1),("CHK_ProgressiveBST",1),("CHK_LevelCaps",1),("GlobalCaps.ApplyPrevious",1),("GlobalCaps.PreviousGap",2),
                    ("GlobalMoves.MovePower",1),("GlobalMoves.MovePowerGuarantee",1),("CB_Moves",2),("CHK_ForceFullyEvolved",1),("NUD_ForceFullyEvolved",45),("CHK_6PKM",1),
                    ("CHK_NoFixedDamage",1),("CHK_E",0),("CHK_L",0)};
                if(family!="USUM")common.Add(("GlobalCaps.Story",1));
                if(family=="XY")common.AddRange([("GlobalCaps.StoryVersion",2),("GlobalCaps.CurvePower",160)]);
                if(gen6)common.AddRange([("GlobalMoves.StrongStat",1),("GlobalMoves.StrongNormal",0),("GlobalMoves.StrongImportant",1),("GlobalMoves.StrongBoss",1),
                    ("CHK_BetterMovesets",1),("GlobalMoves.BetterNormal",0),("GlobalMoves.BetterImportant",1),("GlobalMoves.BetterBoss",1),("GlobalMoves.IncludeTMs",1),
                    ("GlobalMoves.BetterChance",100),("GlobalItems.Smart",1),("GlobalItems.Normal",0),("GlobalItems.Important",1),("GlobalItems.Boss",1)]);
                else common.AddRange([("CHK_StrongStat",1),("CHK_StrongStatNormalTrainers",0),("CHK_StrongStatImportantTrainers",1),("CHK_StrongStatBosses",1),
                    ("CHK_BetterMovesets",1),("CHK_BetterMovesetsNormalTrainers",0),("CHK_BetterMovesetsImportantTrainers",1),("CHK_BetterMovesetsBosses",1),("CHK_BetterMovesetsIncludeTMs",1),
                    ("CHK_SmartHeldItems",1),("CHK_SmartItemsNormalTrainers",0),("CHK_SmartItemsImportantTrainers",1),("CHK_SmartItemsBosses",1)]);
                common.AddRange(BstOptions(t));
                var options=Set(t,[..common]);
                if(!gen6)
                {
                    // P2.2-F: Gen7 story guard (template LevelCaps.StoryGuard).
                    var template=JsonNode.Parse(t.CaptureOptions(options))!;template["LevelCaps"]!["StoryGuard"]=true;t.RestoreOptions(template.ToJsonString());
                }
                t.Apply(t.Preview(options,All(t),r));return Task.CompletedTask;
            });
        // 10. Items.
        if(gen6)
            yield return new("shops","shops.randomize",(s,r)=>{var e=new GameMart6Service(s);e.Apply(e.Preview(Set(e,("Operation",0),("UseChecks",0),("SpecialOnly",1),("KeepX",1)),All(e),r));return Task.CompletedTask;});
        yield return new("field-items","field-items.randomize",(s,r)=>
        {
            if(gen6)
            {
                var e=new GameFieldItems6Service(s);
                var scope=e.Entries.Select(x=>x.Id).Where(id=>e.Read(id).SelectMany(g=>g.Fields).First(f=>f.Key=="Item").Value!=RareCandy).ToArray();
                e.Apply(e.Preview(Set(e,("ExcludeKey",1),("ExcludeMachines",1),("Safe",1),("RandomPool",1)),scope,r));
            }
            else{var e=new GameFieldItemsService(s);e.Apply(e.Preview(Set(e,("ExcludeKey",1),("ExcludeMachines",1)),All(e),r));}
            return Task.CompletedTask;
        });
        yield return new("pickup","pickup.randomize",(s,r)=>{var e=new GamePickupService(s){MintInclusion=usum};e.Apply(e.Preview(e.Randomize(e.Read(),r)));return Task.CompletedTask;});
    }

    /// <summary>Decided by the relearner characterization (P2.2-C §3); set before authoring.</summary>
    internal static bool RelearnerIncluded {get;set;}

    // ---- move relearner characterization (P2.2-C §3) --------------------------------------------------------------------

    private static Dictionary<string,string> Hashes(string root)=>Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories)
        .ToDictionary(f=>Path.GetRelativePath(root,f).Replace('\\','/'),f=>Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))),StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// <c>--official-catalog-relearner &lt;work&gt; &lt;US&gt; &lt;UM&gt;</c>: installs <c>patch.move-relearner</c> on a copy of each title in the default (preventive) integrity
    /// mode and reports the files it changes (static.crr included), what the history records, the profile operation, and the plan in its own
    /// title (then applied on a fresh copy) and in the other one. Returns whether it works in both titles.
    /// </summary>
    internal static async Task<bool> Relearner(string work,IReadOnlyDictionary<string,string> sources,Action<bool,string> check,Action<string> note)
    {
        if(Directory.Exists(work))throw new IOException("Usa una carpeta nueva: "+work);
        bool works=true;
        foreach(var (title,other) in new[]{("US","UM"),("UM","US")})
        {
            string copy=Path.Combine(work,"install-"+title);CopyTree(sources[title],copy);
            var before=Hashes(copy);
            var s=GameProjectSession.Open(copy,false);
            note(title+": modo de integridad CRO "+CroPreventiveIntegrity.Mode+".");
            try{var e=new GameUsumRelearnerService(s);e.Apply(await e.PrepareAsync(_=>{}));}
            catch(Exception e){note(title+": no se instala: "+e.GetType().Name+" "+e.Message.Split('\n')[0]);works=false;continue;}
            var after=Hashes(copy);
            var changed=after.Where(p=>!before.TryGetValue(p.Key,out var h)||h!=p.Value).Select(p=>p.Key).Where(k=>!k.StartsWith(".progressive",StringComparison.OrdinalIgnoreCase)&&!k.Contains("history",StringComparison.OrdinalIgnoreCase)).ToArray();
            note(title+": archivos cambiados ("+changed.Length+"): "+string.Join(", ",changed.Take(40))+(changed.Length>40?" …":""));
            note(title+": static.crr "+(changed.Any(c=>c.EndsWith("static.crr",StringComparison.OrdinalIgnoreCase))?"CAMBIA":"sin cambios")+".");
            var entries=GameProjectSession.Open(copy,false).History.ReadExtended().Effective().ToArray();
            foreach(var entry in entries)note(title+": historial "+entry.Operation.Type+" "+JsonSerializer.Serialize(entry.Operation,ProfileV2.Options).Length+" bytes.");
            var doc=ProfileV2FromHistory.FromProject(GameProjectSession.Open(copy,false).History,new(Stamp,"relearner "+title,AppVersion:OfficialCatalog.CurrentAppVersion)).Document;
            foreach(var op in doc.Operations)note(title+": operación de perfil "+op.Type+" rng="+op.Rng.Mode+" config="+op.Config?.ToJsonString()+" embebidos="+doc.Embedded.Count);
            note(title+": contenido del juego: "+(ContentFindings(doc) is {Count:>0} found?string.Join(" | ",found):"ninguno")+".");
            foreach(var (target,label) in new[]{(title,"propio"),(other,"otro")})
            {
                string fresh=Path.Combine(work,"plan-"+title+"-on-"+target);CopyTree(sources[target],fresh);
                var plan=ProfileRunner.Plan(doc,GameProjectSession.Open(fresh,false),new(){Master=7});
                note(title+" en "+target+" ("+label+"): "+(plan.Executable?"planifica":"rechaza "+string.Join("; ",plan.Problems.Select(p=>p.Code+": "+p.Message.Split('\n')[0]))));
                if(target==title)
                {
                    if(!plan.Executable){works=false;continue;}
                    var report=await ProfileRunner.ExecuteAsync(plan,GameProjectSession.Open(fresh,false));
                    var applied=Hashes(fresh).Where(p=>changed.Contains(p.Key,StringComparer.OrdinalIgnoreCase)).All(p=>p.Value==after[p.Key]);
                    note(title+": aplicado por perfil, cobertura "+report.Coverage+", mismos bytes que la instalación "+applied+".");
                    works&=applied;
                }
                else check(!plan.Executable,title+" relearner profile is refused in "+target);
                Directory.Delete(fresh,true);
            }
            Directory.Delete(copy,true);
        }
        return works;
    }

    // ---- authoring ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// <c>--official-catalog-author &lt;output&gt; &lt;work&gt; &lt;X&gt; &lt;Y&gt; &lt;OR&gt; &lt;AS&gt; &lt;S&gt; &lt;M&gt; &lt;US&gt; &lt;UM&gt; [relearner]</c>. Output and work are new folders.
    /// </summary>
    internal static async Task Author(string output,string work,IReadOnlyDictionary<string,string> sources,Action<bool,string> check,Action<string> note)
    {
        foreach(string folder in new[]{output,work})if(Directory.Exists(folder)||File.Exists(folder))throw new IOException("Usa carpetas nuevas: "+folder);
        Directory.CreateDirectory(output);Directory.CreateDirectory(work);
        var entries=new List<OfficialFamilyEntry>();
        foreach(var family in Docs.GroupBy(d=>d.Family))
        {
            var documents=new List<OfficialDocumentEntry>();
            foreach(var doc in family)
            {
                byte[] bytes=await AuthorOne(doc,sources[doc.Source],Path.Combine(work,Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(doc.File))),check,note);
                File.WriteAllBytes(Path.Combine(output,doc.File),bytes);
                var read=ProfileV2.Read(bytes);
                documents.Add(new(doc.File,Convert.ToHexString(SHA256.HashData(bytes)),doc.Titles,read.Operations.Select(o=>o.Id).ToArray(),[],[]));
            }
            entries.Add(new(family.Key,OfficialCatalog.Complete,[],documents.ToArray()));
        }
        var manifest=new OfficialCatalogManifest(OfficialCatalog.Format,OfficialCatalog.Version,CatalogVersion,OfficialCatalog.CurrentAppVersion,
            [new OfficialProfileEntry(Key,Name,entries.ToArray(),[])]);
        File.WriteAllBytes(Path.Combine(output,OfficialCatalog.ManifestFile),JsonSerializer.SerializeToUtf8Bytes(manifest,ProfileV2.Options));
        var catalog=OfficialCatalog.Load(output);
        check(catalog.Documents.Count==Docs.Length,"Author: the catalog loads with its "+Docs.Length+" documents");
    }

    private static async Task<byte[]> AuthorOne(Doc doc,string source,string work,Action<bool,string> check,Action<string> note)
    {
        string project=Path.Combine(work,"project");
        CopyTree(source,project);
        var slots=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var step in Steps(doc.Family,doc.Source))
        {
            var s=GameProjectSession.Open(project,false);
            var before=s.History.ReadExtended().Effective().Select(e=>e.Operation.OperationId).ToHashSet(StringComparer.Ordinal);
            var rng=RngContext.ForOperation(AuthorMaster,Guid.Parse(OfficialCatalog.OperationId(Key,step.Slot)));
            try{await step.Apply(s,rng);}
            catch(Exception e){throw new InvalidDataException(doc.File+": «"+step.Slot+"» ("+step.Type+") no se aplica: "+e.GetType().Name+" "+e.Message.Split('\n')[0],e);}
            var added=GameProjectSession.Open(project,false).History.ReadExtended().Effective().Select(e=>e.Operation).Where(o=>!before.Contains(o.OperationId)).ToArray();
            if(added.Length==0){note(doc.File+": «"+step.Slot+"» sin cambios sobre la extracción limpia; no entra en el documento.");continue;}
            for(int i=0;i<added.Length;i++)
            {
                if(added[i].Type!=step.Type)throw new InvalidDataException(doc.File+": «"+step.Slot+"» registró "+added[i].Type+", se esperaba "+step.Type+".");
                slots[added[i].OperationId]=added.Length==1?step.Slot:step.Slot+"-"+(i+1);
            }
        }
        var history=ProfileV2FromHistory.FromProject(GameProjectSession.Open(project,false).History,
            new(Stamp,Name,ProfileId:Guid.Parse(OfficialCatalog.ProfileId(Key,doc.File)),AppVersion:OfficialCatalog.CurrentAppVersion)).Document;
        // The document as the editors captured it, only for the evidence (it carries game values): never written to the catalog.
        var captured=Officialize(history,doc,slots,clean:false);
        Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(work)!,"capturados"));
        File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(work)!,"capturados",doc.File),ProfileV2.Write(captured));
        var official=Officialize(history,doc,slots);
        var findings=ContentFindings(official);
        foreach(var f in findings)check(false,doc.File+": posible contenido del juego: "+f);
        check(findings.Count==0,doc.File+": carries configuration, identities, fingerprints and positions only");
        byte[] bytes=ProfileV2.Write(official);
        var read=ProfileV2.Read(bytes);
        check(read.Integrity.DocumentSha256==official.Integrity.DocumentSha256||ProfileV2.Write(read).AsSpan().SequenceEqual(bytes),doc.File+": the strict reader reads it back");
        note(doc.File+": "+read.Operations.Length+" operaciones, "+bytes.Length+" bytes.");
        return bytes;
    }

    // ---- evidence per title (P2.2-C §5) -----------------------------------------------------------------------------------

    /// <summary>
    /// <c>--official-catalog-evidence &lt;catalog&gt; &lt;work&gt; &lt;X&gt; … &lt;UM&gt;</c>: on copies of the eight clean extractions, the catalog selects the document of each
    /// title; every document plans and applies completely with ProfileRunner in each of its titles; a single-title document is refused in
    /// the other title of its family. Sizes are reported.
    /// </summary>
    internal static async Task Evidence(string folder,string work,IReadOnlyDictionary<string,string> sources,Action<bool,string> check,Action<string> note,string? captured=null)
    {
        if(Directory.Exists(work))throw new IOException("Usa una carpeta nueva: "+work);
        var catalog=OfficialCatalog.Load(folder);
        foreach(var doc in Docs)
        {
            long size=new FileInfo(Path.Combine(folder,doc.File)).Length;
            check(size<ProfileV2.MaxBytes,doc.File+" is under 4 MiB ("+size+" bytes)");
        }
        foreach(string title in Titles)
        {
            var mine=Docs.Single(d=>d.Titles.Contains(title));
            string plan=Path.Combine(work,"plan-"+title);CopyTree(sources[title],plan);
            var session=GameProjectSession.Open(plan,false);
            var selection=catalog.Select(Key,session,[]);
            check(selection.Entry.File==mine.File,title+": the catalog selects "+mine.File+" (got "+selection.Entry.File+")");
            foreach(var doc in Docs.Where(d=>d.Family==mine.Family))
            {
                var document=ProfileV2.Read(File.ReadAllBytes(Path.Combine(folder,doc.File)));
                var p=ProfileRunner.Plan(document,GameProjectSession.Open(plan,false),new(){Master=AuthorMaster});
                if(doc.Titles.Contains(title))
                {
                    check(p.Executable,doc.File+" plans in "+title+(p.Executable?"":": "+string.Join("; ",p.Problems.Select(x=>x.Code+" "+x.Message.Split('\n')[0]))));
                    if(!p.Executable)continue;
                    string apply=Path.Combine(work,"apply-"+title);CopyTree(sources[title],apply);
                    var report=await ProfileRunner.ExecuteAsync(ProfileRunner.Plan(document,GameProjectSession.Open(apply,false),new(){Master=AuthorMaster}),GameProjectSession.Open(apply,false));
                    check(report.Units.Count==document.Operations.Length,doc.File+" applies its "+document.Operations.Length+" operations in "+title+" ("+report.Units.Count+" units)");
                    note(doc.File+" en "+title+": cobertura "+report.Coverage+(report.Limitations.Count>0?", limitaciones: "+string.Join(" | ",report.Limitations):"")+".");
                    // Decision 2: in SM/USUM the template with CurrentAceLevel 0 gives the bytes of the captured one, with the real levels.
                    if(captured is not null&&doc.Family is "SM" or "USUM")
                    {
                        var withLevels=ProfileV2.Read(File.ReadAllBytes(Path.Combine(captured,doc.File)));
                        string other=Path.Combine(work,"captured-"+title);CopyTree(sources[title],other);
                        var p2=ProfileRunner.Plan(withLevels,GameProjectSession.Open(other,false),new(){Master=AuthorMaster});
                        if(p2.Executable)await ProfileRunner.ExecuteAsync(p2,GameProjectSession.Open(other,false));
                        var ours=Files(GameProjectSession.Open(apply,false));var theirs=Files(GameProjectSession.Open(other,false));
                        check(p2.Executable&&Same(ours,theirs),doc.File+" in "+title+": CurrentAceLevel 0 gives the same bytes as the captured levels"+Differs(ours,theirs)+Why(p2));
                        Directory.Delete(other,true);
                    }
                    Directory.Delete(apply,true);
                }
                else
                {
                    // Decision 5 (P2.2-C): Alpha Sapphire's document carries nothing of its own title, so in Omega Ruby it plans (Omega Ruby without
                    // Rare Candy); only the catalog's per-title selection tells them apart.
                    if(doc.Source=="AS"&&title=="OR")note(doc.File+" en OR: "+(p.Executable?"planifica (sin nada propio de AS; la selección del catálogo lo distingue)":"rechaza"));
                    else check(!p.Executable,doc.File+" is refused in "+title+": "+string.Join("; ",p.Problems.Select(x=>x.Code).Distinct()));
                }
            }
            Directory.Delete(plan,true);
        }
    }
    /// <summary>Deterministic identities (slot in <c>section</c>), derived seeds, per-run policy and fixed metadata. Never changes configuration or order.</summary>
    internal static ProfileV2Document Officialize(ProfileV2Document d,Doc doc,IReadOnlyDictionary<string,string> slots,bool clean=true)
    {
        if(clean)d=Clean(d,doc);
        string Map(string id)=>slots.TryGetValue(id,out var slot)?OfficialCatalog.OperationId(Key,slot):throw new InvalidDataException(doc.File+": operación sin ranura "+id+".");
        if(d.Operations.Length!=slots.Count)throw new InvalidDataException(doc.File+": el perfil tiene "+d.Operations.Length+" operaciones y la captura registró "+slots.Count+".");
        var ops=d.Operations.Select(o=>o with
        {
            Id=Map(o.Id),After=o.After.Select(Map).ToArray(),Conflicts=o.Conflicts.Select(Map).ToArray(),DependsOn=o.DependsOn?.Select(Map).ToArray(),
        }).ToArray();
        var renamed=d with
        {
            Id=OfficialCatalog.ProfileId(Key,doc.File),Name=Name,Author="Definitive Randomizer",
            Description="Perfil oficial OF-03 ("+string.Join("/",doc.Titles)+"). Aventura aleatoria con progresión de poder, recursos y dificultad (curva Estándar). "+
                (doc.Family is "XY" or "ORAS"?"Los entrenadores Gen6 usan la tabla instalada de entrenadores como evidencia; los movesets mejorados tienen la probabilidad fija (D-04). ":"")+
                "Semilla nueva en cada ejecución.",
            CreatedUtc=ProfileV2.Utc(Stamp),ModifiedUtc=ProfileV2.Utc(Stamp),Generator=new("Definitive Randomizer",CatalogVersion),
            Seed=new(DrSeed.Scheme,ProfileV2.PerRun),Operations=ops,Provenance=new("history-v3"),Verifications=[],
        };
        var derived=ProfileEditing.Regenerate(renamed,Stamp,()=>0);
        return ProfileV2.Read(ProfileV2.Write(derived with {ModifiedUtc=ProfileV2.Utc(Stamp)}));
    }

    /// <summary>
    /// Takes out the game values the editors record (P2.2-C, coordinator decisions 1 and 2): pickup without <c>Rates</c>/<c>Rows</c> (the
    /// project keeps its table), and in SM/USUM the trainer template with <c>CurrentAceLevel</c> 0 (the engine then reads the ace from the
    /// game when it computes the caps). The template's SHA-256 and references follow.
    /// </summary>
    internal static ProfileV2Document Clean(ProfileV2Document d,Doc doc)
    {
        var embedded=new Dictionary<string,ProfileV2Content>(d.Embedded,StringComparer.Ordinal);
        var ops=d.Operations.Select(op=>
        {
            if(op.Type=="pickup.randomize")
            {
                var config=(JsonObject)op.Config.DeepClone();config.Remove("Rates");config.Remove("Rows");return op with {Config=config};
            }
            if(op.Type=="trainers.randomize"&&doc.Family is "SM" or "USUM"&&op.Config["TemplateSha256"]?.GetValue<string>() is {} sha)
            {
                var content=embedded[sha];
                string text=System.Text.RegularExpressions.Regex.Replace(content.Text,"\"CurrentAceLevel\"(\\s*):(\\s*)\\d+","\"CurrentAceLevel\"$1:${2}0");
                string zeroed=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
                embedded[zeroed]=content with {Text=text};
                if(!d.Operations.Any(o=>o!=op&&o.Embedded.Contains(sha)))embedded.Remove(sha);
                var config=(JsonObject)op.Config.DeepClone();config["TemplateSha256"]=zeroed;
                return op with {Config=config,Embedded=op.Embedded.Select(e=>e==sha?zeroed:e).ToArray()};
            }
            return op;
        }).ToArray();
        return d with {Operations=ops,Embedded=embedded};
    }

    /// <summary>
    /// What in the document could be game content, empty when nothing: embedded contents other than the two configuration templates (Gen6
    /// trainer randomizer and field items) or with values read from the game, long texts, values recorded as <c>Previous</c>/<c>Before</c>,
    /// and number tables (arrays of arrays, or long arrays) other than positions (<c>Scope</c>, <c>Rows</c> indexes).
    /// </summary>
    internal static List<string> ContentFindings(ProfileV2Document d)
    {
        var found=new List<string>();
        foreach(var (key,content) in d.Embedded)
        {
            JsonNode? node;try{node=JsonNode.Parse(content.Text??"");}catch(JsonException){found.Add("contenido "+key[..12]+" no es JSON de configuración.");continue;}
            bool trainer=node?["ProgressiveBST"] is not null&&node["LevelCaps"] is not null,fieldItems=node?["Format"]?.GetValue<string>()=="DefinitiveRandomizer.FieldItems.v1",
                wild=node?["uniquePerTable"] is not null&&node["relaxBST"] is not null&&node["game"] is not null;
            if(!trainer&&!fieldItems&&!wild){found.Add("contenido "+key[..12]+" de formato desconocido.");continue;}
            Scan(node,"embedded",found);
            if(trainer&&node!["LevelCaps"]!["Trainers"]!.AsArray().Any(t=>t!["CurrentAceLevel"]!.GetValue<int>()!=0))found.Add("contenido "+key[..12]+": CurrentAceLevel leído del juego.");
            foreach(var (path,text) in Strings(node,"embedded"))if(path is not ("embedded.Name" or "embedded.Game" or "embedded.Format" or "embedded.name" or "embedded.game"))found.Add("contenido "+key[..12]+": texto en "+path+".");
        }
        foreach(var op in d.Operations)Scan(op.Config,op.Type,found);
        return found;
    }
    private static readonly HashSet<string> Positions=new(StringComparer.Ordinal){"Scope","Records","Ids","Indexes","Exclusions","BannedMoves"};
    private static void Scan(JsonNode? node,string path,List<string> found)
    {
        switch(node)
        {
            case JsonObject o:
                foreach(var p in o)
                {
                    if(p.Key is "Previous" or "Before" or "Original")found.Add(path+"."+p.Key+": valor anterior del juego.");
                    Scan(p.Value,path+"."+p.Key,found);
                }
                break;
            case JsonArray a:
                string last=path[(path.LastIndexOf('.')+1)..];
                if(!Positions.Contains(last)&&(a.Any(x=>x is JsonArray)||a.Count>=16&&a.All(x=>x is JsonValue)))found.Add(path+": tabla de "+a.Count+" valores.");
                else for(int i=0;i<a.Count;i++)Scan(a[i],path+"["+i+"]",found);
                break;
            case JsonValue v when v.TryGetValue(out string? s)&&s.Length>200:found.Add(path+": texto de "+s.Length+" caracteres.");break;
        }
    }
    private static IEnumerable<(string,string)> Strings(JsonNode? node,string path)
    {
        switch(node)
        {
            case JsonObject o:foreach(var p in o)foreach(var x in Strings(p.Value,path+"."+p.Key))yield return x;break;
            case JsonArray a:for(int i=0;i<a.Count;i++)foreach(var x in Strings(a[i],path+"["+i+"]"))yield return x;break;
            case JsonValue v when v.TryGetValue(out string? s):yield return (path,s);break;
        }
    }
}
