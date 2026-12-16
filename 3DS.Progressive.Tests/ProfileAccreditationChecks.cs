using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using pk3DS.Core;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.ProgressiveLegacy;


/// <summary>
/// P1.4-E, portability and contracts (synthetic): the Wild template keeps what this version does not edit, the trainer engine's
/// installed tables are contextual evidence with their effective hash, and a stored recipe converted directly states that it does not
/// accredit the order of its original history. No ROM, not in game.
/// </summary>
internal static class ProfileAccreditationChecks
{
    private static readonly DateTime Now=new(2026,12,16,12,0,0,DateTimeKind.Utc);
    private static string Sha(byte[] bytes)=>Convert.ToHexString(SHA256.HashData(bytes));

    internal static async Task Run(Action<bool,string> check)
    {
        using var state=new TestState();
        WildRanges(check);
        await WildCycle(check);
        TableNotes(check);
        if(OperatingSystem.IsWindows())
        {
            await InstalledTables(GameVersion.XY,check);
            await InstalledTables(GameVersion.USUM,check);
        }
        await ManualOrderConversion(check);
    }

    // ---- Wild template: properties of WildTemplateV1, WildProgressiveV1 and WildRangeV1 ------------------------------------

    private static WildRangeV1 Range(int min,int max,string? note=null)=>new()
    {
        MinLevel=min,MaxLevel=max,MinBST=400,MaxBST=440,
        Extra=note is null?null:new(){["note"]=System.Text.Json.JsonDocument.Parse("\""+note+"\"").RootElement.Clone()}
    };
    private static string? Note(WildRangeV1 r)=>r.Extra?.TryGetValue("note",out var v)==true?v.GetString():null;

    private static void WildRanges(Action<bool,string> check)
    {
        // Same number of rows: the properties follow the row, even when its values were edited.
        var rebuilt=new List<WildRangeV1>{Range(1,50),Range(51,100)};rebuilt[1].MaxBST=445;
        GameEncounterService.KeepRangeExtras([Range(51,100,"b"),Range(1,50,"a")],rebuilt);
        check(Note(rebuilt[0])=="a"&&Note(rebuilt[1])=="b","WildRanges_SameRowsKeepTheirPropertiesInLevelOrder");
        // A split or merge: only a row left exactly as it was keeps them; the others went with the edit.
        var split=new List<WildRangeV1>{Range(1,25),Range(26,50),Range(51,100)};
        GameEncounterService.KeepRangeExtras([Range(1,50,"a"),Range(51,100,"b")],split);
        check(Note(split[0]) is null&&Note(split[1]) is null&&Note(split[2])=="b","WildRanges_SplitKeepsOnlyUntouchedRows");
        var plain=new List<WildRangeV1>{Range(1,100)};
        GameEncounterService.KeepRangeExtras([Range(1,100)],plain);
        check(plain[0].Extra is null,"WildRanges_NothingInventedWithoutProperties");
    }

    private const string WildTemplate="""
        {"version":1,"name":"Extra","game":"USUM","custom":"root",
         "progressiveBST":{"enabled":true,"tag":"p","ranges":[
           {"minLevel":51,"maxLevel":100,"minBST":400,"maxBST":440,"fullRandom":false,"note":"b"},
           {"minLevel":1,"maxLevel":50,"minBST":400,"maxBST":440,"fullRandom":false,"note":"a"}]}}
        """;

    private static async Task WildCycle(Action<bool,string> check)
    {
        // Editor → History V3: the effective template keeps every property this version does not edit, at every level.
        JsonObject Template(GameProjectSession s,HistoryOperationRecord op)=>JsonNode.Parse(File.ReadAllBytes(
            Path.Combine(s.History.StorageDirectory,ProjectHistory.BlobFolder,op.Config["TemplateSha256"]!.GetValue<string>())))!.AsObject();
        ProfileV2Document profile;Dictionary<string,string> result;string recorded;
        using(var f=ProfileExecutorChecks.Project(GameVersion.USUM))
        {
            var s=ProfileExecutorChecks.Open(f);var e=new GameEncounterService(s);
            e.RestoreOptions(WildTemplate);
            var options=ProfileExecutorChecks.Options(e,("Progressive",1),("BST.1.MaxBST",445));
            e.Apply(e.PreviewSeeded(options,ProfileExecutorChecks.All(e),ProfileExecutorChecks.Seed(41)));
            var s2=ProfileExecutorChecks.Open(f);var op=s2.History.ReadExtended().Effective().Last().Operation;
            var t=Template(s2,op);var ranges=t["progressiveBST"]!["ranges"]!.AsArray();
            check(t["custom"]?.GetValue<string>()=="root"&&t["progressiveBST"]!["tag"]?.GetValue<string>()=="p"&&
                  ranges[0]!["note"]?.GetValue<string>()=="a"&&ranges[1]!["note"]?.GetValue<string>()=="b"&&ranges[1]!["maxBST"]!.GetValue<int>()==445,
                  "WildCycle_EditorKeepsPropertiesOfTemplateProgressiveAndRanges");
            recorded=op.Config["TemplateSha256"]!.GetValue<string>();
            profile=ProfileExecutorChecks.FromHistory(ProfileExecutorChecks.Open(f));result=ProfileExecutorChecks.Files(ProfileExecutorChecks.Open(f));
        }
        // Profile V2 → plan → runner → History V3 → rebuilt profile: the same bytes and the same template, byte for byte.
        using(var f=ProfileExecutorChecks.Project(GameVersion.USUM))
        {
            var s=ProfileExecutorChecks.Open(f);var plan=ProfileRunner.Plan(profile,s,new());
            check(plan.Executable,"WildCycle_ProfilePlans");
            var report=await ProfileRunner.ExecuteAsync(plan,s);
            var after=ProfileExecutorChecks.Open(f);
            check(ProfileExecutorChecks.Same(result,ProfileExecutorChecks.Files(after)),"WildCycle_RunnerWritesTheSameBytes");
            var op=after.History.ReadExtended().Effective().Last().Operation;
            check(op.Config["TemplateSha256"]!.GetValue<string>()==recorded&&Template(after,op)["progressiveBST"]!["ranges"]![1]!["note"]?.GetValue<string>()=="b",
                "WildCycle_RunnerRecordsTheSameTemplate");
            var rebuilt=ProfileExecutorChecks.FromHistory(after);
            check(rebuilt.Operations.Single().Config["TemplateSha256"]!.GetValue<string>()==recorded&&rebuilt.Embedded.ContainsKey(recorded),"WildCycle_RebuiltProfileKeepsTheTemplate");
            check(!report.Units.Single().Warnings.Any(w=>w.StartsWith("La configuración efectiva normaliza",StringComparison.Ordinal)),"WildCycle_NoNormalizationNeeded");
        }
    }

    // ---- Installed trainer tables: contextual evidence, never a condition ------------------------------------------------

    private static void TableNotes(Action<bool,string> check)
    {
        string held=TrainerLogicHost.HeldItemsTable,a=new('A',64),b=new('B',64);
        HistoryReference Input(string sha)=>new("file","external:"+held,sha);
        check(ProfileTrainersExecutor.TableNotes(null,[(held,a)]).SequenceEqual([ProfileTrainersExecutor.InstalledTables]),"Tables_UnrecordedKeepsTheGeneralNotice");
        check(ProfileTrainersExecutor.TableNotes([Input(a)],[(held,a)]).Count==0,"Tables_SameHashNoNotice");
        check(ProfileTrainersExecutor.TableNotes([Input(b)],[(held,a)]) is [var other]&&other.Contains("no es la que registró",StringComparison.Ordinal)&&other.Contains(held,StringComparison.Ordinal),
            "Tables_OtherHashIsStated");
        check(ProfileTrainersExecutor.TableNotes([Input(a)],[]).Count==0&&ProfileTrainersExecutor.TableNotes(null,[]).Count==0,"Tables_NothingReadNothingSaid");
    }

    private static async Task InstalledTables(GameVersion version,Action<bool,string> check)
    {
        string v=version.ToString();bool gen6=version==GameVersion.XY;
        string table="external:"+TrainerLogicHost.HeldItemsTable;
        ProfileV2Document profile;Dictionary<string,string> result;
        using(var f=ProfileExecutorChecks.Project(version,true))
        {
            var s=ProfileExecutorChecks.Open(f);var t=new GameTrainerService(s);var o=ProfileExecutorChecks.Options(t);
            if(gen6)o["CHK_StoryMEvos"]=0;
            if(o.ContainsKey("CHK_RandomItems"))o["CHK_RandomItems"]=1;
            t.Apply(t.Preview(o,[1,2],ProfileExecutorChecks.Seed(42)));
            var op=ProfileExecutorChecks.Open(f).History.ReadExtended().Effective().Last().Operation;
            var read=op.Dependencies.FirstOrDefault(d=>d.Ref==table);
            if(gen6)
            {
                string installed=Path.Combine(AppContext.BaseDirectory,"Templates",TrainerLogicHost.HeldItemsTable);
                check(read is {Sha256.Length:64}&&(!File.Exists(installed)||read.Sha256==Sha(File.ReadAllBytes(installed)))&&
                      !op.Preconditions.Any(p=>p.Ref.StartsWith("external:",StringComparison.Ordinal)),v+" Tables_EditorRecordsTheEffectiveHashAsEvidence");
            }
            else check(!op.Dependencies.Any(d=>d.Ref.StartsWith("external:trainer_",StringComparison.Ordinal)),v+" Tables_Gen7ReadsNone");
            profile=ProfileExecutorChecks.FromHistory(ProfileExecutorChecks.Open(f));result=ProfileExecutorChecks.Files(ProfileExecutorChecks.Open(f));
        }
        var unit=profile.Operations.Single();
        if(gen6)check(unit.Inputs?.Any(i=>i.Ref==table)==true&&!unit.Preconditions.Any(p=>p.Ref==table),v+" Tables_ProfileCarriesThemAsInputs");

        async Task<(ProfileRunReport Report,Dictionary<string,string> Files,ProfileV2Document Rebuilt)> Run(ProfileV2Document d)
        {
            using var f=ProfileExecutorChecks.Project(version,true);var s=ProfileExecutorChecks.Open(f);
            var plan=ProfileRunner.Plan(d,s,new());
            if(!plan.Executable)throw new Exception("FAIL: "+v+" the trainer profile does not plan: "+string.Join(" · ",plan.Problems.Select(p=>p.Code+": "+p.Message)));
            var report=await ProfileRunner.ExecuteAsync(plan,s);
            return (report,ProfileExecutorChecks.Files(ProfileExecutorChecks.Open(f)),ProfileExecutorChecks.FromHistory(ProfileExecutorChecks.Open(f)));
        }
        bool General(ProfileRunReport r)=>r.Units.Single().Warnings.Contains(ProfileTrainersExecutor.InstalledTables);
        bool Other(ProfileRunReport r)=>r.Units.Single().Warnings.Any(w=>w.Contains("no es la que registró",StringComparison.Ordinal));

        var same=await Run(profile);
        check(ProfileExecutorChecks.Same(result,same.Files)&&!General(same.Report)&&!Other(same.Report),v+" Tables_SameTablesRunWithoutNotice");
        if(!gen6)return;
        check(same.Rebuilt.Operations.Single().Inputs?.FirstOrDefault(i=>i.Ref==table)?.Sha256==unit.Inputs!.First(i=>i.Ref==table).Sha256,v+" Tables_RebuiltProfileKeepsTheEvidence");
        // Another recorded hash is stated, and never blocks: it is not a precondition.
        var other=ProfileExecutorChecks.Reseal(profile with {Operations=[unit with {Inputs=unit.Inputs!.Select(i=>i.Ref==table?i with {Sha256=new string('0',64)}:i).ToArray()}]});
        var changed=await Run(other);
        check(ProfileExecutorChecks.Same(result,changed.Files)&&Other(changed.Report)&&!General(changed.Report),v+" Tables_OtherRecordedHashIsStatedNotBlocking");
        // A profile recorded before P1.4-E: the general notice, as before.
        var earlier=ProfileExecutorChecks.Reseal(profile with {Operations=[unit with {Inputs=unit.Inputs!.Where(i=>i.Ref!=table).ToArray()}]});
        var old=await Run(earlier);
        check(ProfileExecutorChecks.Same(result,old.Files)&&General(old.Report),v+" Tables_EarlierProfileKeepsTheGeneralNotice");
    }

    // ---- PV1-STRIP-ORDER: a stored recipe converted directly -------------------------------------------------------------

    private static bool Ordered(ProfileV2Document d)=>!d.Coverage.Omitted.Any(o=>o.What=="orden-manual")&&!d.Operations.Any(o=>o.Coverage.Omitted.Any(x=>x.What=="orden-manual"));

    private static async Task ManualOrderConversion(Action<bool,string> check)
    {
        const string A="typechart",B="shiny";
        string[] keys=[A+":1",B+":2",A+":3"];
        var captured=GlobalTemplateDocument.FromHistory(ProfileV2HistoryChecks.Edits(keys),"USUM",7,null);
        ProfileV2Document Convert(GlobalTemplateDocument doc)=>ProfileV2Converter.FromGlobalTemplate(Encoding.UTF8.GetBytes(doc.ToJson()),new(Now,AppVersion:"1")).Document;

        check(Ordered(Convert(captured)),"Order_MarkedRecipeConvertsWithoutLimitation");
        var old=Convert(ProfileV2HistoryChecks.Unmarked(captured));
        check(!Ordered(old)&&old.Coverage.Omitted.Single(o=>o.What=="orden-manual").Reason.Contains("receta almacenada",StringComparison.Ordinal)&&
              old.Operations.All(o=>o.Reproduction.Potential=="rules"),"Order_UnmarkedRecipeStatesItDoesNotAccreditTheHistory");
        // The stored order is what runs: nothing is regrouped or rebuilt by guessing.
        check(ProfileV2HistoryChecks.Names(old).SequenceEqual(keys),"Order_UnmarkedRecipeKeepsItsStoredOrder");
        // Back to Global Template v1: the recipe itself still states the limitation, so it is representable and converts the same again.
        string back=ProfileV2Converter.ToGlobalTemplate(old);
        var again=ProfileV2Converter.FromGlobalTemplate(Encoding.UTF8.GetBytes(back),new(Now,AppVersion:"1")).Document;
        check(!Ordered(again)&&ProfileV2HistoryChecks.Names(again).SequenceEqual(keys),"Order_UnmarkedRecipeExportsAndConvertsTheSame");
        var single=GlobalTemplateDocument.FromHistory(ProfileV2HistoryChecks.Edits(A+":1",A+":2"),"USUM",7,null);
        check(Ordered(Convert(ProfileV2HistoryChecks.Unmarked(single))),"Order_SingleKindNotLimited");

        // Profile V1: the same, whatever version wrote it; its generator is provenance, never evidence of order.
        using var project=DefinitiveGameDataChecks.Create();
        ProfileV2Document V1(GlobalTemplateDocument doc,string generator)
        {
            var root=JsonNode.Parse(ShareableProfile.Create(project.Session,doc,"Antiguo","","").ToJson())!.AsObject();
            root["generator"]=new JsonObject{["name"]="Definitive Randomizer",["version"]=generator};
            return ProfileV2Converter.FromProfileV1(Encoding.UTF8.GetBytes(root.ToJsonString()),new(Now,AppVersion:"1")).Document;
        }
        var earlier=V1(ProfileV2HistoryChecks.Unmarked(captured),"1.1.0-preview.5");
        check(!Ordered(earlier)&&earlier.Provenance.SourceFormat=="profile-v1"&&earlier.Provenance.SourceGenerator=="Definitive Randomizer 1.1.0-preview.5",
            "Order_EarlierProfileV1StatesItWhateverItsGenerator");
        check(Ordered(V1(captured,"1.0.0")),"Order_MarkedProfileV1NotLimited");
        await Task.CompletedTask;
    }
}
