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
        TableSnapshots(check);
        WildRanges(check);
        await WildCycle(check);
        await WildAmbiguous(check);
        TableNotes(check);
        if(OperatingSystem.IsWindows())
        {
            await InstalledTables(GameVersion.XY,check);
            await InstalledTables(GameVersion.USUM,check);
        }
        await ManualOrderConversion(check);
        await ShopProvenance(GameVersion.XY,check);
        await ShopProvenance(GameVersion.USUM,check);
    }

    // ---- P1.4 closure: a shop draft after a randomization of the same application keeps its provenance ------------------

    /// <summary>
    /// A randomization, then a shop draft with hand edits over it, applied by the editors; the profile runs both in one application. The
    /// runner names the earlier operation in the draft's <c>AfterRandom</c> as the editor did (found on real Y and Ultra Moon data).
    /// </summary>
    private static async Task ShopProvenance(GameVersion version,Action<bool,string> check)
    {
        string v=version+" ";
        Action<Fixture> setup=version==GameVersion.XY?f=>{ModuleChecks.CreateArchives(f);Mart6Checks.Setup(f);}:ProfileSecondaryChecks.UsumShopSetup;
        int[] pool=ProfileSecondaryChecks.Pool;
        Action<GameProjectSession> first,second;
        if(version==GameVersion.XY)
        {
            first=s=>{var e=new GameMart6Service(s);e.Apply(e.Preview(ProfileExecutorChecks.Options(e,("Operation",0),("UseChecks",0),("SpecialOnly",0),("KeepX",1)),
                e.Entries.Select(x=>x.Id).ToArray(),ProfileExecutorChecks.Seed(3)));};
            second=s=>{var e=new GameMart6Service(s);var options=ProfileExecutorChecks.Options(e,("UseChecks",1),("Randomize",1));
                var draft=e.ReadAllItems().Select(a=>(int[])a.Clone()).ToArray();draft[1][0]=draft[1][0]==23?24:23;
                e.Apply(e.PrepareDraft(draft,options,e.Entries.Select(x=>x.Id).ToArray(),ProfileExecutorChecks.Seed(4)));};
        }
        else
        {
            first=s=>{var e=new GameMartService(s);e.RandomizeShops(false,false,true,-12,pool);e.Apply(e.Prepare());};
            second=s=>{var e=new GameMartService(s);e.RandomizeShops(false,false,true,41,pool);e.RegularShops[0].Rows[0].ItemId=e.RegularShops[0].Rows[0].ItemId==31?32:31;e.Apply(e.Prepare());};
        }
        static IEnumerable<JsonObject> Hands(JsonObject c)=>c["ManualBeforeRules"] is JsonObject m?[m]:
            (c["Steps"] as JsonArray??[]).OfType<JsonObject>().Where(x=>x["Action"]?.GetValue<string>()=="manual");
        static string[] After(JsonObject c)=>Hands(c).SelectMany(h=>(h["AfterRandom"] as JsonArray??[]).Select(n=>n!.GetValue<string>())).Distinct().Order(StringComparer.Ordinal).ToArray();
        ProfileV2Document profile;string[] edited;
        using(var a=ProfileSecondaryChecks.Project(version,setup))
        {
            first(ProfileExecutorChecks.Open(a));second(ProfileExecutorChecks.Open(a));
            var ops=ProfileExecutorChecks.Open(a).History.ReadExtended().Effective().Select(e=>e.Operation).ToArray();
            var instance=ops.ToDictionary(o=>o.InstanceId,o=>o.OperationId);
            edited=After(ops[^1].Config).Select(i=>instance.GetValueOrDefault(i,i)).Order(StringComparer.Ordinal).ToArray();
            check(ops.Length==2&&edited.SequenceEqual([ops[0].OperationId])&&Hands(ops[^1].Config).All(h=>h["Classification"]?.GetValue<string>()=="after-random"),
                v+"ShopProvenance_EditorNamesTheEarlierRandomization");
            profile=ProfileExecutorChecks.FromHistory(ProfileExecutorChecks.Open(a));
        }
        using(var b=ProfileSecondaryChecks.Project(version,setup))
        {
            var plan=ProfileRunner.Plan(profile,ProfileExecutorChecks.Open(b),new());
            await ProfileRunner.ExecuteAsync(plan,ProfileExecutorChecks.Open(b));
            var ran=ProfileExecutorChecks.Open(b).History.ReadExtended().Effective().Select(e=>e.Operation).ToArray();
            check(ran.Length==2&&After(ran[^1].Config).SequenceEqual(edited)&&Hands(ran[^1].Config).All(h=>h["Classification"]?.GetValue<string>()=="after-random"),
                v+"ShopProvenance_RunnerNamesTheSameOperation ["+string.Join(",",After(ran[^1].Config))+"]");
            var rebuilt=ProfileExecutorChecks.FromHistory(ProfileExecutorChecks.Open(b)).Operations[^1];
            check(After(rebuilt.Config).SequenceEqual(edited),v+"ShopProvenance_RebuiltProfileKeepsIt");
        }
    }

    // ---- Wild template: properties of WildTemplateV1, WildProgressiveV1 and WildRangeV1 ------------------------------------

    private static WildRangeV1 Range(int min,int max,string? note=null)=>new()
    {
        MinLevel=min,MaxLevel=max,MinBST=400,MaxBST=440,
        Extra=note is null?null:new(){["note"]=System.Text.Json.JsonDocument.Parse("\""+note+"\"").RootElement.Clone()}
    };
    private static string? Note(WildRangeV1 r)=>r.Extra?.TryGetValue("note",out var v)==true?v.GetString():null;

    /// <summary>The loaded rows A (1–50, "a") and B (51–100, "b"), and what <see cref="GameEncounterService.KeepRangeExtras"/> gives the rebuilt ones.</summary>
    private static (string?[] Notes,IReadOnlyList<string> Lost) Keep(params WildRangeV1[] rebuilt)
    {
        var lost=GameEncounterService.KeepRangeExtras([Range(51,100,"b"),Range(1,50,"a")],rebuilt);
        return (rebuilt.Select(Note).ToArray(),lost);
    }
    private static WildRangeV1 Edited(int min,int max,int maxBst){var r=Range(min,max);r.MaxBST=maxBst;return r;}

    private static void WildRanges(Action<bool,string> check)
    {
        // Identity by the same values or, failing that, by the same unique level interval; never by position.
        var edit=Keep(Range(1,50),Edited(51,100,445));
        check(edit.Notes.SequenceEqual(["a","b"])&&edit.Lost.Count==0,"WildRanges_EditedRowKeepsItsProperties");
        var reorder=Keep(Range(51,100),Range(1,50));
        check(reorder.Notes.SequenceEqual(["b","a"])&&reorder.Lost.Count==0,"WildRanges_OrderDoesNotMove");
        var added=Keep(Range(1,50),Range(51,100),Range(101,100));
        check(added.Notes.SequenceEqual(["a","b",null])&&added.Lost.Count==0,"WildRanges_AddedRowGetsNothing");
        var removed=Keep(Range(1,50));
        check(removed.Notes.SequenceEqual(["a"])&&removed.Lost is [var gone]&&gone.Contains("51–100",StringComparison.Ordinal),"WildRanges_RemovedRowIsStated");
        var split=Keep(Range(1,25),Range(26,50),Range(51,100));
        check(split.Notes.SequenceEqual([null,null,"b"])&&split.Lost is [var cut]&&cut.Contains("1–50",StringComparison.Ordinal),"WildRanges_SplitIsStated");
        var merged=Keep(Range(1,100));
        check(merged.Notes.SequenceEqual(new string?[]{null})&&merged.Lost.Count==2,"WildRanges_MergeIsStated");
        // The positional rule this replaces gave B's properties to the new row: now nothing is invented.
        var swapped=Keep(Range(1,50),Range(51,90));
        check(swapped.Notes.SequenceEqual(["a",null])&&swapped.Lost is [var old]&&old.Contains("51–100",StringComparison.Ordinal),"WildRanges_RemoveAndAddSameCountInventsNothing");
        var both=Keep(Edited(1,50,445),Range(51,100),Range(101,100));
        check(both.Notes.SequenceEqual(["a","b",null])&&both.Lost.Count==0,"WildRanges_EditWhileAddingKeepsBoth");
        var resized=Keep(Range(1,45),Range(46,100));
        check(resized.Notes.All(n=>n is null)&&resized.Lost.Count==2,"WildRanges_ChangedLevelsAreStated");
        // Two identical loaded rows with different properties cannot be told apart.
        var twins=new List<WildRangeV1>{Range(1,50),Range(1,50)};
        var lostTwins=GameEncounterService.KeepRangeExtras([Range(1,50,"x"),Range(1,50,"y")],twins);
        check(twins.All(r=>r.Extra is null)&&lostTwins.Count==2,"WildRanges_IndistinguishableRowsAreStated");
        var plain=new List<WildRangeV1>{Range(1,100)};
        check(GameEncounterService.KeepRangeExtras([Range(1,50),Range(51,100)],plain).Count==0&&plain[0].Extra is null,"WildRanges_NothingInventedWithoutProperties");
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
            check(op.Coverage=="complete","WildCycle_EditedRowNeedsNoDiagnostic");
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

    /// <summary>A merge leaves properties without a row: the history states it, and the profile still runs as recorded.</summary>
    private static async Task WildAmbiguous(Action<bool,string> check)
    {
        ProfileV2Document profile;Dictionary<string,string> result;
        using(var f=ProfileExecutorChecks.Project(GameVersion.USUM))
        {
            var s=ProfileExecutorChecks.Open(f);var e=new GameEncounterService(s);
            e.RestoreOptions(WildTemplate);
            var merged=new Dictionary<string,int>{["BST.0.MinLevel"]=1,["BST.0.MaxLevel"]=100,["BST.0.MinBST"]=400,["BST.0.MaxBST"]=440,["BST.0.FullRandom"]=0};
            e.RestoreRangeOptions(merged);
            e.Apply(e.PreviewSeeded(ProfileExecutorChecks.Options(e,[("Progressive",1),..merged.Select(p=>(p.Key,p.Value))]),ProfileExecutorChecks.All(e),ProfileExecutorChecks.Seed(43)));
            var op=ProfileExecutorChecks.Open(f).History.ReadExtended().Effective().Last().Operation;
            check(op.Coverage=="partial"&&op.Reason?.Contains("1–50",StringComparison.Ordinal)==true&&op.Reason.Contains("51–100",StringComparison.Ordinal),
                "WildAmbiguous_MergeIsStatedInTheHistory");
            profile=ProfileExecutorChecks.FromHistory(ProfileExecutorChecks.Open(f));result=ProfileExecutorChecks.Files(ProfileExecutorChecks.Open(f));
        }
        check(profile.Operations.Single().Coverage.Level=="partial","WildAmbiguous_ProfileKeepsTheLimitation");
        using(var f=ProfileExecutorChecks.Project(GameVersion.USUM))
        {
            var s=ProfileExecutorChecks.Open(f);var plan=ProfileRunner.Plan(profile,s,new());
            check(plan.Executable,"WildAmbiguous_ProfilePlans");
            await ProfileRunner.ExecuteAsync(plan,s);
            check(ProfileExecutorChecks.Same(result,ProfileExecutorChecks.Files(ProfileExecutorChecks.Open(f))),"WildAmbiguous_RunnerWritesTheSameBytes");
            check(ProfileExecutorChecks.FromHistory(ProfileExecutorChecks.Open(f)).Operations.Single().Coverage.Level=="partial","WildAmbiguous_RebuiltProfileStaysPartial");
        }
    }

    // ---- Installed trainer tables: one snapshot (R01) -----------------------------------------------------------------

    private static void TableSnapshots(Action<bool,string> check)
    {
        string folder=Path.Combine(Path.GetTempPath(),"dr-e1-tables-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        try
        {
            // The lines are those File.ReadAllLines gives: BOM detection, CR LF, LF and CR, no trailing empty line.
            foreach(var (name,bytes) in new[]{("utf8bom.txt",new byte[]{0xEF,0xBB,0xBF}.Concat(Encoding.UTF8.GetBytes("Any,1,100,50,Better\r\n# ñ\nb\rc\r\n")).ToArray()),
                ("utf16.txt",Encoding.Unicode.GetPreamble().Concat(Encoding.Unicode.GetBytes("x\r\ny")).ToArray()),("plain.txt",Encoding.UTF8.GetBytes("a\n\nb"))})
            {
                string path=Path.Combine(folder,name);File.WriteAllBytes(path,bytes);
                var snap=TrainerTableSnapshot.Read(path);
                check(snap.Lines.SequenceEqual(File.ReadAllLines(path))&&snap.Sha256==Sha(bytes),"TableSnapshot_DecodesAsReadAllLines · "+name);
            }
            // One read: the rules and the hash come from the same bytes, even when the file changes right after.
            string table=Path.Combine(folder,TrainerLogicHost.BetterMovesetsTable);
            byte[] a=new UTF8Encoding(false).GetBytes(TrainerBetterMovesetTemplate.DefaultText),b=Encoding.UTF8.GetBytes("# vaciada\n");
            File.WriteAllBytes(table,a);
            int expected=TrainerBetterMovesetTemplate.Load(table,[]).RuleCount;
            int calls=0;var previous=TrainerTableSnapshot.ReadBytes;
            TrainerTableSnapshot.ReadBytes=_=>++calls==1?a:b;
            try
            {
                var loaded=TrainerBetterMovesetTemplate.Load(table,[]);
                check(calls==1&&loaded.SourceSha256==Sha(a)&&loaded.RuleCount==expected&&expected>0,"TableSnapshot_BetterMovesetsRulesAndHashFromOneRead");
                calls=0;
                var held=TrainerHeldItemTemplate.Load(table,["","Poción"],[1],[]);
                check(calls==1&&held.SourceSha256==Sha(a),"TableSnapshot_HeldItemsHashFromOneRead");
            }
            finally{TrainerTableSnapshot.ReadBytes=previous;}
        }
        finally{Directory.Delete(folder,true);}
    }

    // ---- Installed trainer tables: contextual evidence, never a condition (R03) ----------------------------------------

    private static void TableNotes(Action<bool,string> check)
    {
        string held=TrainerLogicHost.HeldItemsTable,a=new('A',64),b=new('B',64);
        HistoryReference Input(string sha)=>new("file","external:"+held,sha);
        check(ProfileTrainersExecutor.TableNotes(null,[(held,a)]).SequenceEqual([ProfileTrainersExecutor.InstalledTables]),"Tables_UnrecordedKeepsTheGeneralNotice");
        check(ProfileTrainersExecutor.TableNotes([Input(a)],[(held,a)]).Count==0,"Tables_SameHashNoNotice");
        check(ProfileTrainersExecutor.TableNotes([Input(b)],[(held,a)]) is [var other]&&other.Contains("no es la que registró",StringComparison.Ordinal),"Tables_OtherHashIsStated");
        check(ProfileTrainersExecutor.TableNotes([Input(a)],[]) is [var unread]&&unread.Contains("no se ha leído",StringComparison.Ordinal),"Tables_RecordedButNotReadIsStated");
    }

    private static string Held=>"external:"+TrainerLogicHost.HeldItemsTable;

    /// <summary>A trainer run in X/Y with random items, so the engine reads the held item table.</summary>
    private static (ProfileV2Document Profile,Dictionary<string,string> Files,HistoryOperationRecord Op) RecordTrainers(GameVersion version,bool better=false,bool items=true)
    {
        using var f=ProfileExecutorChecks.Project(version,true);
        var s=ProfileExecutorChecks.Open(f);var t=new GameTrainerService(s);var o=ProfileExecutorChecks.Options(t);
        if(s.Generation==6)o["CHK_StoryMEvos"]=0;
        if(o.ContainsKey("CHK_RandomItems"))o["CHK_RandomItems"]=items?1:0;
        if(better)o["CHK_BetterMovesets"]=1;
        t.Apply(t.Preview(o,[1,2],ProfileExecutorChecks.Seed(42)));
        var op=ProfileExecutorChecks.Open(f).History.ReadExtended().Effective().Last().Operation;
        return (ProfileExecutorChecks.FromHistory(ProfileExecutorChecks.Open(f)),ProfileExecutorChecks.Files(ProfileExecutorChecks.Open(f)),op);
    }
    private sealed record TrainerRun(ProfilePlan Plan,ProfileRunReport Report,Dictionary<string,string> Files,ProfileV2Document Rebuilt)
    {
        internal bool? Inputs=>Report.InputsMatch.Values.SingleOrDefault();
        internal bool? Planned=>Plan.InputsMatch.Values.SingleOrDefault();
        internal bool Unaccredited=>Report.Notes.Any(n=>n.Contains("según las lecturas efectivas",StringComparison.Ordinal));
        internal IReadOnlyList<string> Warnings=>Report.Units.Single().Warnings;
        internal bool General=>Warnings.Contains(ProfileTrainersExecutor.InstalledTables);
        internal bool Other=>Warnings.Any(w=>w.Contains("no es la que registró",StringComparison.Ordinal));
        internal string? Recorded=>Rebuilt.Operations.Single().Inputs?.FirstOrDefault(i=>i.Ref==Held)?.Sha256;
    }
    private static async Task<TrainerRun> RunTrainers(GameVersion version,ProfileV2Document d,Action<string>? probe=null)
    {
        using var f=ProfileExecutorChecks.Project(version,true);var s=ProfileExecutorChecks.Open(f);
        var plan=ProfileRunner.Plan(d,s,new(){Probe=probe});
        if(!plan.Executable)throw new Exception("FAIL: "+version+" the trainer profile does not plan: "+string.Join(" · ",plan.Problems.Select(p=>p.Code+": "+p.Message)));
        var report=await ProfileRunner.ExecuteAsync(plan,s);
        return new(plan,report,ProfileExecutorChecks.Files(ProfileExecutorChecks.Open(f)),ProfileExecutorChecks.FromHistory(ProfileExecutorChecks.Open(f)));
    }
    private static ProfileV2Document WithInputs(ProfileV2Document d,Func<HistoryReference[],HistoryReference[]> edit)
    {
        var unit=d.Operations.Single();
        return ProfileExecutorChecks.Reseal(d with {Operations=[unit with {Inputs=edit(unit.Inputs??[])}]});
    }

    private static async Task InstalledTables(GameVersion version,Action<bool,string> check)
    {
        string v=version.ToString();
        if(version!=GameVersion.XY)
        {
            // Gen7 reads no installed table: nothing recorded, nothing said, inputs credited as usual.
            var gen7=RecordTrainers(version);
            check(!gen7.Op.Dependencies.Any(d=>d.Ref.StartsWith("external:trainer_",StringComparison.Ordinal)),v+" Tables_Gen7ReadsNone");
            var run7=await RunTrainers(version,gen7.Profile);
            check(ProfileExecutorChecks.Same(gen7.Files,run7.Files)&&!run7.General&&!run7.Other&&run7.Inputs!=false,v+" Tables_Gen7NoNotice ["+run7.Inputs+"]");
            return;
        }
        var previous=TrainerLogicHost.InstalledTablesFolder;
        string modified=Path.Combine(Path.GetTempPath(),"dr-e1-installed-"+Guid.NewGuid().ToString("N")),empty=modified+"-empty";
        Directory.CreateDirectory(modified);Directory.CreateDirectory(empty);
        try
        {
            var recorded=RecordTrainers(version);
            var input=recorded.Op.Dependencies.FirstOrDefault(d=>d.Ref==Held);
            check(input is {Sha256.Length:64}&&input.Sha256==TrainerLogicHost.InstalledTableSha256(TrainerLogicHost.HeldItemsTable)&&
                  !recorded.Op.Preconditions.Any(p=>p.Ref.StartsWith("external:",StringComparison.Ordinal)),v+" Tables_EditorRecordsTheEffectiveHashAsEvidence");
            var unit=recorded.Profile.Operations.Single();
            check(unit.Inputs?.Any(i=>i.Ref==Held)==true&&!unit.Preconditions.Any(p=>p.Ref==Held),v+" Tables_ProfileCarriesThemAsInputs");

            // 1. Same table: the evidence matches and is credited; no notice; the rebuilt profile keeps it.
            var same=await RunTrainers(version,recorded.Profile);
            check(ProfileExecutorChecks.Same(recorded.Files,same.Files)&&same.Inputs==true&&!same.General&&!same.Other&&same.Recorded==input!.Sha256&&
                  same.Report.Potential==unit.Reproduction.Potential&&!same.Report.Verified,v+" Tables_SameTableCredited ["+same.Inputs+"]");

            // 2. A modified table: the run is allowed, the difference is stated and the original context is not credited.
            foreach(string name in new[]{TrainerLogicHost.HeldItemsTable,TrainerLogicHost.BetterMovesetsTable})
                File.Copy(Path.Combine(previous,name),Path.Combine(modified,name));
            File.AppendAllText(Path.Combine(modified,TrainerLogicHost.HeldItemsTable),Environment.NewLine+"# P1.4-E"+Environment.NewLine);
            TrainerLogicHost.InstalledTablesFolder=modified;
            var changed=await RunTrainers(version,recorded.Profile);
            check(changed.Plan.Executable&&changed.Inputs==false&&changed.Plan.Notes.Any(n=>n.Contains("huellas de entrada difieren",StringComparison.Ordinal))&&
                  changed.Other&&!changed.Report.Verified,v+" Tables_ModifiedTableRunsStatedAndNotCredited ["+changed.Inputs+"]");
            check(changed.Recorded==TrainerLogicHost.InstalledTableSha256(TrainerLogicHost.HeldItemsTable)&&changed.Recorded!=input!.Sha256,v+" Tables_RebuiltProfileRecordsWhatWasRead");

            // 4. A recorded table that is no longer installed: the engine's default is read, and that is said.
            TrainerLogicHost.InstalledTablesFolder=empty;
            var missing=await RunTrainers(version,changed.Rebuilt);
            check(missing.Inputs==false&&missing.Warnings.Any(w=>w.Contains("no está instalada",StringComparison.Ordinal)),v+" Tables_UnavailableTableIsStated ["+missing.Inputs+"]");
            TrainerLogicHost.InstalledTablesFolder=previous;
            // 4. A recorded table this run does not read.
            var unused=WithInputs(recorded.Profile,i=>[..i,new("file","external:"+TrainerLogicHost.BetterMovesetsTable,TrainerLogicHost.InstalledTableSha256(TrainerLogicHost.BetterMovesetsTable))]);
            // Cierre 1: the report reads no file after the run to tell whether a recorded table was used.
            int after=0;bool done=false;var through=TrainerTableSnapshot.ReadBytes;
            TrainerTableSnapshot.ReadBytes=path=>{if(done)after++;return through(path);};
            TrainerRun notRead;
            try{notRead=await RunTrainers(version,unused,step=>{if(step=="verified")done=true;});}
            finally{TrainerTableSnapshot.ReadBytes=through;}
            check(after==0&&notRead.Inputs==false,v+" Tables_ReportReadsNoFileAfterTheRun ["+after+"]");
            check(ProfileExecutorChecks.Same(recorded.Files,notRead.Files)&&notRead.Warnings.Any(w=>w.Contains("no se ha leído",StringComparison.Ordinal)),v+" Tables_RecordedTableNotReadIsStated");
            // R03.1: the report credits what was read, not what the plan saw: the same hash but not read is not the recorded context.
            check(notRead.Planned==true&&notRead.Inputs==false&&notRead.Unaccredited&&!notRead.Report.Verified&&notRead.Report.Potential==same.Report.Potential,
                v+" Tables_RecordedSameHashNotReadIsNotCredited ["+notRead.Planned+"→"+notRead.Inputs+"]");
            check(same.Planned==true&&same.Inputs==true&&!same.Unaccredited,v+" Tables_RecordedSameHashReadIsCredited");

            // R03.1: a table read that the profile does not record, though it records another: insufficient evidence, never the same.
            var both=RecordTrainers(version,true);
            check(both.Profile.Operations.Single().Inputs?.Count(i=>i.Ref.StartsWith("external:trainer_",StringComparison.Ordinal))==2,v+" Tables_BothTablesRecorded");
            var partly=await RunTrainers(version,WithInputs(both.Profile,i=>i.Where(x=>x.Ref!="external:"+TrainerLogicHost.BetterMovesetsTable).ToArray()));
            check(ProfileExecutorChecks.Same(both.Files,partly.Files)&&partly.Inputs is null&&partly.Unaccredited&&!partly.Report.Verified,
                v+" Tables_UnrecordedTableReadIsInsufficient ["+partly.Planned+"→"+partly.Inputs+"]");

            // R03.1: the table changes after the (re)planning and before the engine reads it: the report follows the read, the run goes on.
            File.Copy(Path.Combine(previous,TrainerLogicHost.HeldItemsTable),Path.Combine(modified,TrainerLogicHost.HeldItemsTable),true);
            TrainerLogicHost.InstalledTablesFolder=modified;
            var late=await RunTrainers(version,recorded.Profile,step=>{if(step=="replanned")File.AppendAllText(Path.Combine(modified,TrainerLogicHost.HeldItemsTable),"# tarde"+Environment.NewLine);});
            check(late.Planned==true&&late.Inputs==false&&late.Other&&late.Unaccredited&&!late.Report.Verified&&late.Report.Potential==same.Report.Potential&&
                  late.Recorded==TrainerLogicHost.InstalledTableSha256(TrainerLogicHost.HeldItemsTable),v+" Tables_ChangedBeforeTheReadIsNotCredited ["+late.Planned+"→"+late.Inputs+"]");
            check(!late.Report.Notes.Contains(ProfileRunner.InputsDifferNote(late.Plan.Document.Operations.Single().Title))&&
                  late.Report.Notes.Any(n=>n.Contains("según las lecturas efectivas",StringComparison.Ordinal)),v+" Tables_PlanTrueEffectiveFalseNotesAgree");
            // Cierre 2: the plan saw another table, the engine read the recorded one: the plan's note stays, labelled, and does not contradict.
            File.AppendAllText(Path.Combine(modified,TrainerLogicHost.HeldItemsTable),"# otra"+Environment.NewLine);
            var restored=await RunTrainers(version,recorded.Profile,step=>{if(step=="replanned")File.Copy(Path.Combine(previous,TrainerLogicHost.HeldItemsTable),Path.Combine(modified,TrainerLogicHost.HeldItemsTable),true);});
            string differ=ProfileRunner.InputsDifferNote(restored.Plan.Document.Operations.Single().Title);
            check(restored.Planned==false&&restored.Inputs==true&&restored.Plan.Notes.Contains(differ)&&!restored.Report.Notes.Contains(differ)&&
                  restored.Report.Notes.Any(n=>n.StartsWith("Al planificar — ",StringComparison.Ordinal))&&!restored.Unaccredited&&
                  !restored.Report.Notes.Any(n=>n.Contains("según las lecturas efectivas",StringComparison.Ordinal)),v+" Tables_PlanFalseEffectiveTrueNotesAgree ["+restored.Planned+"→"+restored.Inputs+"]");
            TrainerLogicHost.InstalledTablesFolder=previous;

            // Cierre 3: a Gen6 profile without table fingerprints is never credited, even when no table is read.
            var plain=RecordTrainers(version,items:false);
            check(!plain.Op.Dependencies.Any(d=>d.Ref.StartsWith("external:",StringComparison.Ordinal)),v+" Tables_NoTableRead");
            var none=await RunTrainers(version,plain.Profile);
            check(ProfileExecutorChecks.Same(plain.Files,none.Files)&&none.Planned is null&&none.Inputs is null&&!none.Report.Verified,v+" Tables_Gen6WithoutFingerprintsNeverCredited ["+none.Planned+"→"+none.Inputs+"]");

            // R03.1: a read that cannot be accredited (here, every table read fails): the plan is not blocked, nothing is credited.
            var reader=TrainerTableSnapshot.ReadBytes;
            TrainerTableSnapshot.ReadBytes=_=>throw new IOException("P1.4-E prueba");
            TrainerRun failed;
            try{failed=await RunTrainers(version,recorded.Profile);}
            finally{TrainerTableSnapshot.ReadBytes=reader;}
            check(failed.Plan.Executable&&failed.Planned is null&&failed.Inputs is null&&failed.Warnings.Any(w=>w.Contains("no pudo acreditarse",StringComparison.Ordinal))&&
                  !failed.Report.Verified,v+" Tables_UnaccreditedReadIsInsufficientAndDoesNotBlock ["+failed.Planned+"→"+failed.Inputs+"]");

            // 3. A profile from before P1.4-E: the general notice, and its inputs are never credited as the same.
            var earlier=await RunTrainers(version,WithInputs(recorded.Profile,i=>i.Where(x=>x.Ref!=Held).ToArray()));
            check(ProfileExecutorChecks.Same(recorded.Files,earlier.Files)&&earlier.General&&earlier.Inputs is null,v+" Tables_EarlierProfileNotCredited ["+earlier.Inputs+"]");
        }
        finally
        {
            TrainerLogicHost.InstalledTablesFolder=previous;
            Directory.Delete(modified,true);Directory.Delete(empty,true);
        }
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
