using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ThreeDS.Progressive.Services;

/// <summary>Synthetic checks of the history extension (document version 3). No ROM, no game tables.</summary>
internal static class HistoryV3Checks
{
    private sealed class Fixture
    {
        internal readonly string Root,Data;
        private readonly string? _storage;
        internal Fixture(string parent,string name,bool external=true)
        {
            Root=Path.Combine(parent,name,"project");Directory.CreateDirectory(Root);
            _storage=external?Path.Combine(parent,name,"state"):null;
            Data=Path.Combine(Root,"data.bin");File.WriteAllBytes(Data,[0]);
        }
        internal ProjectHistory History()=>new(Root,"USUM",_storage);
        internal string Extension=>History().ExtensionPath;
        internal string Journal=>Extension[..^".v3.json".Length]+".json";
        internal byte Value=>File.ReadAllBytes(Data)[0];
        internal FileChange Change(byte next)=>new(Data,File.ReadAllBytes(Data),[next]);
        internal HistoryEntry Commit(HistoryOperation? operation=null,ProjectHistory? history=null)
        {
            history??=History();
            history.Commit([Change((byte)(Value+1))],"Tests","Randomizar prueba",[],
                new Dictionary<string,string>{{"Scope","All"},{"Seed","-5"}},operation:operation);
            return history.Read().Entries[^1];
        }
    }
    private static HistoryOperation Operation(int seed=-123,Guid? application=null,string type="moves.randomize")=>
        new(type,new JsonObject{["power"]=true,["scope"]="All"},application??Guid.NewGuid(),HistoryApplication.Editor())
        {Rng=RngContext.Legacy(seed,RngContext.LocalRandom),Potential="exact",Dependencies=[new("file","data.bin",new string('A',64))]};
    private static JsonObject Node(string path)=>JsonNode.Parse(File.ReadAllBytes(path))!.AsObject();
    private static void Save(string path,JsonNode node)=>File.WriteAllText(path,node.ToJsonString(),new UTF8Encoding(false));
    private static bool Has(HistoryExtensionSnapshot snapshot,string code)=>snapshot.Diagnostics.Any(d=>d.Code==code);

    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        string root=Path.Combine(Path.GetTempPath(),"history-v3-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        try
        {
            Contract(check,reject);
            Persistence(root,check,reject);
            Compatibility(root,check);
            Damage(root,check);
            Interruptions(root,check,reject);
            UndoRedo(root,check);
            Unchanged(root,check,reject);
            FirstCreation(root,check,reject);
            ExportImport(root,check);
        }
        finally{try{Directory.Delete(root,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }

    private static void Contract(Action<bool,string> check,Action<Action,string> reject)
    {
        foreach(int seed in new[]{int.MinValue,-1,0,int.MaxValue})
            check(RngContext.Legacy(seed,RngContext.GlobalUtilRand).Describe().Seed32==seed,"HistoryV3_LegacySeedKept_"+seed);
        reject(()=>RngContext.Reproduce(RngContext.ForOperation(1,Guid.NewGuid()).Describe() with {Seed32=-1}),"HistoryV3_NewSchemeRejectsNegativeSeed");
        check(RngContext.ForOperation(ulong.MaxValue,Guid.NewGuid()).Describe().Master=="18446744073709551615","HistoryV3_MasterIsDecimalText");
        check(!RngContext.IsMaster("01")&&!RngContext.IsMaster("18446744073709551616")&&!RngContext.IsMaster("-1"),"HistoryV3_MasterRejectsNonCanonicalText");
        check(OperationTypeRegistry.All.All(t=>t.Knows(t.Algorithm)&&!t.Knows(t.Id+"@2")&&!t.Knows(t.Id+"@01")),"HistoryV3_RegistryAlgorithmVersions");
        check(HistoryCanonical.JsonSha256(JsonNode.Parse("{\"a\":1,\"b\":[true,\"x\"]}")!)==HistoryCanonical.JsonSha256(JsonNode.Parse("{\n  \"b\": [ true, \"x\" ],\n  \"a\": 1\n}")!),"HistoryV3_ConfigHashIgnoresLayoutAndOrder");
        check(HistoryCanonical.JsonSha256(JsonNode.Parse("{\"a\":1}")!)!=HistoryCanonical.JsonSha256(JsonNode.Parse("{\"a\":\"1\"}")!),"HistoryV3_ConfigHashKeepsTypes");
        var entry=new HistoryEntry(Guid.Parse("11111111-2222-3333-4444-555555555555"),new DateTimeOffset(2026,1,2,3,4,5,TimeSpan.Zero),"M","A",[],
            new Dictionary<string,string>{{"b","2"},{"a","1"}},[new("data.bin",new string('0',64),new string('1',64))],"Action");
        string hash=HistoryCanonical.EntrySha256(entry);
        check(hash==HistoryCanonical.EntrySha256(entry with {Parameters=new Dictionary<string,string>{{"a","1"},{"b","2"}},Section="moves"}),"HistoryV3_EntryHashIgnoresOrderAndSection");
        check(hash!=HistoryCanonical.EntrySha256(entry with {Action="B"})&&hash!=HistoryCanonical.EntrySha256(entry with {Parameters=new Dictionary<string,string>{{"a","1"},{"b","3"}}}),"HistoryV3_EntryHashDetectsChanges");
        // Fixed vector: a change of the encoding must create a new tag.
        check(hash=="EEAAAD854467B72542BEBF7090700AD779FE481E24A3011570E22575C1F2BCB0","HistoryV3_EntryHashVector");
    }

    private static void Persistence(string root,Action<bool,string> check,Action<Action,string> reject)
    {
        var f=new Fixture(root,"normal");
        f.Commit();
        check(!File.Exists(f.Extension)&&f.History().ReadExtended().State==HistoryExtensionState.Absent,"HistoryV3_OrdinaryCommitCreatesNoExtension");
        string old=Node(f.Journal)["Entries"]![0]!.ToJsonString();
        byte[] blob=Encoding.UTF8.GetBytes("id,value\n1,2\n");
        var application=Guid.NewGuid();
        var first=f.Commit(Operation(int.MinValue,application) with {Embedded=[blob]});
        var snapshot=f.History().ReadExtended();
        var op=snapshot.Links[first.Id].Op!;
        check(snapshot.State==HistoryExtensionState.Loaded&&snapshot.Links.Count==1&&snapshot.Diagnostics.Count==0,"HistoryV3_CommitLinksExtension");
        check(op.Rng!.Seed32==int.MinValue&&!first.Parameters.ContainsKey("Seed")&&first.Parameters["SeedPolicy"]=="FreshPerRun","HistoryV3_SeedOnlyInExtension");
        check(op.Reproduction is {Potential:"exact",Verified:null}&&op.Coverage=="complete","HistoryV3_PotentialIsNotVerified");
        check(snapshot.Document.Entries[0] is var previous&&!snapshot.Links.ContainsKey(previous.Id)&&snapshot.Potential(previous)=="rules","HistoryV3_OldEntryStaysRules");
        check(Node(f.Journal)["Entries"]![0]!.ToJsonString()==old,"HistoryV3_OldEntryUnchanged");
        check(Node(f.Journal)["Version"]!.GetValue<int>()==2,"HistoryV3_JournalKeepsItsVersion");
        var second=f.Commit(Operation(7,application));
        var again=f.Commit(Operation(7) with {OperationId=Guid.Parse(op.OperationId)});
        snapshot=f.History().ReadExtended();
        check(snapshot.Links.Count==3&&snapshot.Links.Values.Select(l=>l.Op!.InstanceId).Distinct().Count()==3,"HistoryV3_EveryApplicationHasItsOwnInstance");
        check(snapshot.Links[again.Id].Op!.OperationId==op.OperationId&&snapshot.Links[second.Id].Op!.ApplicationId==op.ApplicationId,"HistoryV3_OperationAndApplicationIdentity");
        byte[] journal=File.ReadAllBytes(f.Journal),extension=File.ReadAllBytes(f.Extension);byte value=f.Value;
        bool Unchanged()=>f.Value==value&&File.ReadAllBytes(f.Journal).SequenceEqual(journal)&&File.ReadAllBytes(f.Extension).SequenceEqual(extension);
        reject(()=>f.Commit(Operation(1,application) with {OperationId=Guid.Parse(op.OperationId)}),"HistoryV3_DuplicateOperationInApplicationRejected");
        reject(()=>f.Commit(Operation(1,application) with {Application=new("batch",null,null,null,"x")}),"HistoryV3_ConflictingApplicationRejected");
        reject(()=>f.Commit(Operation() with {Rng=RngContext.Legacy(1,RngContext.GlobalUtilRand)}),"HistoryV3_GlobalGeneratorCannotBeExact");
        reject(()=>f.Commit(Operation() with {Rng=null}),"HistoryV3_RandomWithoutSeedCannotBeExact");
        reject(()=>f.Commit(Operation(type:"record.edit")),"HistoryV3_FixedValuesRejectSeed");
        reject(()=>f.Commit(Operation(type:"map.nurse")),"HistoryV3_MapEditRequiresPreconditions");
        reject(()=>f.Commit(Operation() with {Type="unknown.type"}),"HistoryV3_UnregisteredTypeRejected");
        check(Unchanged(),"HistoryV3_RejectedOperationsWriteNothing");
    }

    private static void Compatibility(string root,Action<bool,string> check)
    {
        var f=new Fixture(root,"older");
        var first=f.Commit(Operation());
        // A previous version: reads the journal without knowing Section or the extension, and rewrites it with its own layout.
        var journal=Node(f.Journal);var entries=journal["Entries"]!.AsArray();
        var row=entries[0]!.AsObject();row.Remove("Section");
        row["Parameters"]=new JsonObject(row["Parameters"]!.AsObject().Reverse().Select(p=>KeyValuePair.Create(p.Key,p.Value?.DeepClone())));
        var appended=row.DeepClone().AsObject();appended["Id"]=Guid.NewGuid().ToString();entries.Add(appended);
        Save(f.Journal,journal);
        byte[] extension=File.ReadAllBytes(f.Extension);
        var snapshot=f.History().ReadExtended();
        check(snapshot.Links.ContainsKey(first.Id)&&snapshot.Links.Count==1,"HistoryV3_OlderRewriteKeepsLinks");
        check(Has(snapshot,"journal-ahead")&&snapshot.Diagnostics.All(d=>d.Informational),"HistoryV3_OlderAppendIsOnlyInformative");
        check(File.ReadAllBytes(f.Extension).SequenceEqual(extension),"HistoryV3_ReadingNeverRewritesExtension");
        f.Commit();
        check(File.ReadAllBytes(f.Extension).SequenceEqual(extension),"HistoryV3_OrdinaryCommitLeavesExtension");
        f.Commit(Operation());
        check(f.History().ReadExtended() is {Links.Count:2} resumed&&resumed.Diagnostics.Count==0,"HistoryV3_ExtendsAgainAfterOlderVersion");

        var legacy=new Fixture(root,"legacy");legacy.Commit();
        byte[] before=File.ReadAllBytes(legacy.Journal);
        var opened=legacy.History().ReadExtended();
        check(File.ReadAllBytes(legacy.Journal).SequenceEqual(before)&&!File.Exists(legacy.Extension)&&opened.Links.Count==0,"HistoryV3_OpeningAnOldProjectMigratesNothing");
    }

    private static void Damage(string root,Action<bool,string> check)
    {
        var f=new Fixture(root,"corrupt");f.Commit(Operation());
        byte[] garbage=Encoding.UTF8.GetBytes("{ not json");File.WriteAllBytes(f.Extension,garbage);
        var snapshot=f.History().ReadExtended();
        check(snapshot.State==HistoryExtensionState.Corrupt&&snapshot.Links.Count==0&&snapshot.Document.Entries.Count==1&&File.ReadAllBytes(f.Extension).SequenceEqual(garbage),"HistoryV3_CorruptExtensionKeptOnRead");
        var history=f.History();var entry=f.Commit(Operation(),history);
        var aside=Directory.GetFiles(Path.GetDirectoryName(f.Extension)!,"*.corrupt-*");
        check(aside.Length==1&&File.ReadAllBytes(aside[0]).SequenceEqual(garbage)&&history.ExtensionNotice is not null,"HistoryV3_CorruptExtensionPreservedAside");
        check(f.History().ReadExtended() is {State:HistoryExtensionState.Loaded} fresh&&fresh.Links.ContainsKey(entry.Id),"HistoryV3_NewExtensionAfterCorruption");

        var repeated=new Fixture(root,"repeated");repeated.Commit(Operation());
        File.WriteAllText(repeated.Extension,File.ReadAllText(repeated.Extension).Replace("\"Version\": 3,","\"Version\": 3, \"Version\": 3,"));
        check(repeated.History().ReadExtended().State==HistoryExtensionState.Corrupt,"HistoryV3_DuplicateJsonPropertyIsCorrupt");

        foreach(var (name,change) in new (string,Action<JsonObject>)[]{("newer",n=>n["Version"]=4),("foreign",n=>n["Extra"]=1)})
        {
            var other=new Fixture(root,name);other.Commit(Operation());
            var node=Node(other.Extension);change(node);Save(other.Extension,node);byte[] bytes=File.ReadAllBytes(other.Extension);
            var writer=other.History();int count=writer.Read().Entries.Count;
            other.Commit(Operation(),writer);
            check(File.ReadAllBytes(other.Extension).SequenceEqual(bytes)&&writer.Read().Entries.Count==count+1&&writer.ExtensionNotice is not null&&
                writer.ReadExtended().State==HistoryExtensionState.Incompatible,"HistoryV3_IncompatibleExtensionUntouched_"+name);
        }

        var altered=new Fixture(root,"altered");var kept=altered.Commit(Operation());var changed=altered.Commit(Operation());
        var journal=Node(altered.Journal);journal["Entries"]![1]!["Action"]="Randomizar otra cosa";Save(altered.Journal,journal);
        snapshot=altered.History().ReadExtended();
        check(snapshot.Links.Keys.SequenceEqual([kept.Id])&&Has(snapshot,"entry-altered")&&snapshot.Potential(snapshot.Document.Entries[1])=="rules","HistoryV3_AlteredEntryLosesItsExtension");
        altered.Commit(Operation());
        check(Node(altered.Extension)["Entries"]![changed.Id.ToString()] is not null,"HistoryV3_RejectedRecordIsNeverDeleted");

        (Fixture Fixture,Guid First,Guid Second) Pair(string name)
        {
            var pair=new Fixture(root,name);return (pair,pair.Commit(Operation()).Id,pair.Commit(Operation()).Id);
        }
        void Mutate(string name,string code,int linked,Action<JsonObject,string,string> change)
        {
            var (fixture,first,second)=Pair(name);var node=Node(fixture.Extension);change(node,first.ToString(),second.ToString());Save(fixture.Extension,node);
            var result=fixture.History().ReadExtended();
            check(result.Links.Count==linked&&Has(result,code),"HistoryV3_Diagnostic_"+name);
        }
        Mutate("instance","instance-duplicate",0,(n,a,b)=>n["Entries"]![b]!["Op"]!["InstanceId"]=n["Entries"]![a]!["Op"]!["InstanceId"]!.GetValue<string>());
        Mutate("orphan","entry-orphan",2,(n,a,_)=>n["Entries"]![Guid.NewGuid().ToString()]=n["Entries"]![a]!.DeepClone());
        Mutate("unknown-type","entry-incompatible",1,(n,a,_)=>{n["Entries"]![a]!["Op"]!["Type"]="future.type";n["Entries"]![a]!["Op"]!["Algo"]="future.type@1";});
        Mutate("newer-algorithm","entry-incompatible",1,(n,a,_)=>n["Entries"]![a]!["Op"]!["Algo"]="moves.randomize@2");
        Mutate("unknown-field","entry-invalid",1,(n,a,_)=>n["Entries"]![a]!["Op"]!["Future"]=true);
        Mutate("config","entry-invalid",1,(n,a,_)=>n["Entries"]![a]!["Op"]!["Config"]!["power"]=false);
        Mutate("application","application-missing",1,(n,a,_)=>n["Applications"]!.AsObject().Remove(n["Entries"]![a]!["Op"]!["ApplicationId"]!.GetValue<string>()));
        Mutate("canonical","entry-incompatible",1,(n,a,_)=>n["Entries"]![a]!["EntryCanonical"]="drc-entry-9");

        var blobbed=new Fixture(root,"blob");var held=blobbed.Commit(Operation() with {Embedded=[[1,2,3]]});
        string stored=Directory.GetFiles(Path.Combine(blobbed.History().StorageDirectory,ProjectHistory.BlobFolder)).Single();
        File.WriteAllBytes(stored,[9]);snapshot=blobbed.History().ReadExtended();
        check(Has(snapshot,"blob-altered")&&snapshot.Potential(held)=="none","HistoryV3_AlteredBlobDetected");
        File.Delete(stored);
        check(Has(blobbed.History().ReadExtended(),"blob-missing"),"HistoryV3_MissingBlobDetected");
    }

    private static void Interruptions(string root,Action<bool,string> check,Action<Action,string> reject)
    {
        foreach(bool external in new[]{true,false})
        {
            string label=external?"external":"inside";
            var f=new Fixture(root,"interrupted-"+label,external);f.Commit(Operation());
            byte[][] Take()=>[File.ReadAllBytes(f.Data),File.ReadAllBytes(f.Journal),File.ReadAllBytes(f.Extension)];
            bool Same(byte[][] a,byte[][] b)=>a.Zip(b).All(p=>p.First.SequenceEqual(p.Second));
            var before=Take();
            for(int step=1;step<=3;step++)
            {
                var history=f.History();int fail=step;history.AfterReplace=n=>{if(n==fail)throw new IOException("synthetic interruption");};
                reject(()=>f.Commit(Operation(),history),$"HistoryV3_FailureAfterTarget{step}_{label}");
                check(Same(before,Take()),$"HistoryV3_FailureRestoresAll{step}_{label}");
            }
            f.Commit(Operation());var after=Take();
            string[] paths=[f.Data,f.Journal,f.Extension];
            void Restore(byte[][] state){for(int i=0;i<3;i++)File.WriteAllBytes(paths[i],state[i]);}
            // A killed process: the durable manifest exists and only the first «written» targets were replaced.
            void Crash(int written,bool complete)
            {
                Restore(before);
                var changes=paths.Select((p,i)=>new FileChange(p,before[i],after[i])).ToArray();
                using var recovery=RecoveryJournal.Begin(f.Journal+".pending",f.Root,f.Journal,changes,f.Extension);
                for(int i=0;i<written;i++)File.WriteAllBytes(paths[i],after[i]);
                if(complete)recovery.MarkComplete();
            }
            for(int written=0;written<=3;written++)
            {
                Crash(written,false);
                var reopened=f.History().ReadExtended();
                check(Same(before,Take())&&reopened.Links.Count==1&&reopened.Diagnostics.Count==0,$"HistoryV3_CrashAfter{written}RecoversPrevious_{label}");
            }
            Crash(3,true);
            check(f.History().ReadExtended().Links.Count==2&&Same(after,Take()),"HistoryV3_CompletedCommitKept_"+label);
            if(!external)continue;
            Crash(2,false);
            reject(()=>RecoveryJournal.Recover(f.Journal+".pending",f.Root,f.Journal),"HistoryV3_RecoveryWithoutExtensionPathRefuses");
            f.History().Read();
            check(Same(before,Take()),"HistoryV3_RefusedRecoveryLosesNothing");
            string stranger=Path.Combine(Path.GetDirectoryName(f.Extension)!,"other.v3.json");File.WriteAllBytes(stranger,[1]);
            reject(()=>{using var _=RecoveryJournal.Begin(f.Journal+".pending",f.Root,f.Journal,[new FileChange(stranger,[1],[2])],f.Extension);},"HistoryV3_OnlyTheExactExtensionPathIsAdmitted");
        }
    }

    private static void UndoRedo(string root,Action<bool,string> check)
    {
        var f=new Fixture(root,"undo");var original=f.Commit(Operation(-77));
        var history=f.History();var instance=history.ReadExtended().Links[original.Id].Op!.InstanceId;
        RestorePoints.Undo(history,f.Root,original.Id);
        var snapshot=history.ReadExtended();var undo=snapshot.Document.Entries[^1];
        check(f.Value==0&&snapshot.Links[undo.Id].Reversal is {Effect:"revert"} revert&&revert.Instances.SequenceEqual([instance])&&!snapshot.Effective().Any(),"HistoryV3_UndoRevertsTheInstance");
        RestorePoints.Undo(history,f.Root,undo.Id);
        snapshot=history.ReadExtended();var redo=snapshot.Document.Entries[^1];
        var effective=snapshot.Effective().Single();
        check(f.Value==1&&snapshot.Links[redo.Id].Reversal is {Effect:"restore"}&&effective.Operation.InstanceId==instance&&effective.Operation.Rng!.Seed32==-77,"HistoryV3_RedoRestoresWithoutRunning");
        check(snapshot.Links.Values.Count(l=>l.Op is not null)==1&&snapshot.Diagnostics.Count==0,"HistoryV3_RedoCreatesNoOperation");
        RestorePoints.Undo(history,f.Root,redo.Id);
        snapshot=history.ReadExtended();
        check(snapshot.Links[snapshot.Document.Entries[^1].Id].Reversal is {Effect:"revert"}&&!snapshot.Effective().Any(),"HistoryV3_UndoOfRedoReverts");
        f.Commit(Operation(-77),history);
        check(history.ReadExtended().Effective().Single().Operation.InstanceId!=instance,"HistoryV3_RunningAgainIsANewInstance");

        var plain=new Fixture(root,"undo-plain");var entry=plain.Commit();
        RestorePoints.Undo(plain.History(),plain.Root,entry.Id);
        check(!File.Exists(plain.Extension),"HistoryV3_UndoOfOldEntryCreatesNoExtension");
    }

    private static void Unchanged(string root,Action<bool,string> check,Action<Action,string> reject)
    {
        var f=new Fixture(root,"unchanged");
        var history=f.History();
        // An operation that writes nothing credits the data it read as it is now: a stale fingerprint would reject it (P1.3-D).
        void Run(HistoryOperation? operation,params FileChange[] files)=>history.Commit(files,"Tests","Randomizar prueba",[],new Dictionary<string,string>{{"Scope","All"}},
            operation:operation is null?null:operation with {Dependencies=[new("file","data.bin",ProjectHistory.Hash(File.ReadAllBytes(f.Data)))]});
        Run(null,f.Change(0));Run(null);
        check(!File.Exists(f.Journal)||history.Read().Entries.Count==0,"HistoryV3_UndescribedNoChangeIsStillIgnored");
        f.Commit(history:history);
        Run(Operation(5),f.Change(f.Value));
        var entry=history.Read().Entries[^1];
        check(history.Read().Entries.Count==2&&entry.Files.Count==0&&entry.Parameters[ProjectHistory.NoFileChanges]=="true","HistoryV3_SuccessfulNoChangeIsRecorded");
        check(history.ReadExtended().Effective().Single().Operation.Rng!.Seed32==5,"HistoryV3_NoChangeKeepsItsSeed");
        byte[] journal=File.ReadAllBytes(f.Journal),extension=File.ReadAllBytes(f.Extension);
        history.AfterReplace=_=>throw new IOException("synthetic failure");
        reject(()=>Run(Operation(6)),"HistoryV3_FailedNoChangeOperation");
        history.AfterReplace=null;
        check(File.ReadAllBytes(f.Journal).SequenceEqual(journal)&&File.ReadAllBytes(f.Extension).SequenceEqual(extension),"HistoryV3_FailureLeavesNoEntry");
        check(RestorePoints.LatestUndoable(history,f.Root)?.Id==history.Read().Entries[0].Id,"HistoryV3_LastChangeSkipsOperationsWithoutChanges");
        RestorePoints.Undo(history,f.Root,entry.Id);
        var undo=history.Read().Entries[^1];
        check(f.Value==1&&undo.Files.Count==0&&!history.ReadExtended().Effective().Any()&&RestorePoints.WhyNot(history.StorageDirectory,f.Root,entry.Id) is not null,"HistoryV3_UndoOfNoChangeRevertsOnce");
        reject(()=>RestorePoints.Undo(history,f.Root,entry.Id),"HistoryV3_NoChangeCannotBeUndoneTwice");
        history=f.History();
        RestorePoints.Undo(history,f.Root,undo.Id);
        check(history.ReadExtended().Effective().Single().Entry.Id==entry.Id&&f.Value==1,"HistoryV3_RedoOfNoChange");
        for(int i=0;i<RestorePoints.Keep+3;i++)Run(Operation(i));
        check(RestorePoints.WhyNot(history.StorageDirectory,f.Root,history.Read().Entries[0].Id) is null,"HistoryV3_NoChangePointsDoNotEvictFileCopies");
    }

    private static void FirstCreation(string root,Action<bool,string> check,Action<Action,string> reject)
    {
        foreach(bool external in new[]{true,false})
        {
            string label=external?"external":"inside";
            var f=new Fixture(root,"first-"+label,external);f.Commit();
            byte[] data=File.ReadAllBytes(f.Data),journal=File.ReadAllBytes(f.Journal);
            var history=f.History();history.AfterReplace=n=>{if(n==2)throw new IOException("synthetic interruption");};
            reject(()=>f.Commit(Operation(),history),"HistoryV3_FirstCreationFailure_"+label);
            // Reading first: it is what runs the recovery.
            bool Intact()=>f.History().ReadExtended() is {Links.Count:0,Diagnostics.Count:0}&&
                File.ReadAllBytes(f.Data).SequenceEqual(data)&&File.ReadAllBytes(f.Journal).SequenceEqual(journal);
            check(Intact(),"HistoryV3_FirstCreationFailureLeavesNoLinks_"+label);
            byte[] empty=File.ReadAllBytes(f.Extension);
            f.Commit(Operation());
            byte[][] after=[File.ReadAllBytes(f.Data),File.ReadAllBytes(f.Journal),File.ReadAllBytes(f.Extension)];
            byte[][] before=[data,journal,empty];string[] paths=[f.Data,f.Journal,f.Extension];
            for(int written=0;written<=3;written++)
            {
                for(int i=0;i<3;i++)File.WriteAllBytes(paths[i],before[i]);
                using(var recovery=RecoveryJournal.Begin(f.Journal+".pending",f.Root,f.Journal,paths.Select((p,i)=>new FileChange(p,before[i],after[i])).ToArray(),f.Extension))
                    for(int i=0;i<written;i++)File.WriteAllBytes(paths[i],after[i]);
                check(Intact()&&File.ReadAllBytes(f.Extension).SequenceEqual(empty),$"HistoryV3_FirstCreationCrashAfter{written}_{label}");
            }
            // Killed before the recovery manifest existed: only the empty extension remains.
            check(Intact(),"HistoryV3_ResidualEmptyExtensionIsHarmless_"+label);
            var entry=f.Commit(Operation());
            check(f.History().ReadExtended() is {Links.Count:1,Diagnostics.Count:0} resumed&&resumed.Links.ContainsKey(entry.Id),"HistoryV3_ResidualEmptyExtensionIsReused_"+label);
        }
    }

    private static void ExportImport(string root,Action<bool,string> check)
    {
        var f=new Fixture(root,"export");byte[] blob=[4,5,6];
        string target=Path.Combine(root,"export.json");
        f.Commit();
        check(f.History().Export(target).Count==0&&File.ReadAllBytes(target).SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(f.History().Read(),new JsonSerializerOptions{WriteIndented=true})),"HistoryV3_ExportWithoutExtensionUnchanged");
        check(ProjectHistory.TryImportExport(File.ReadAllText(target)) is {Extension.State:HistoryExtensionState.Absent},"HistoryV3_OldExportImports");
        var entry=f.Commit(Operation(-9) with {Embedded=[blob]});
        check(f.History().Export(target).Count==0,"HistoryV3_ExportWithExtension");
        var imported=ProjectHistory.TryImportExport(File.ReadAllText(target))!;
        check(imported.Extension.Links[entry.Id].Op!.Rng!.Seed32==-9&&imported.Blobs.Single().Value.SequenceEqual(blob)&&imported.Extension.Diagnostics.Count==0,"HistoryV3_RoundTrip");
        check(ProjectHistory.TryParseExport(File.ReadAllText(target)) is {Entries.Count:2},"HistoryV3_PreviousReaderStillReadsExport");
        var node=Node(target);node["Blobs"]![node["Blobs"]!.AsObject().Single().Key]=Convert.ToBase64String([0]);
        imported=ProjectHistory.TryImportExport(node.ToJsonString())!;
        check(Has(imported.Extension,"blob-altered")&&imported.Blobs.Count==0,"HistoryV3_ImportRejectsAlteredBlob");
        node=Node(target);node["Entries"]![1]!["Module"]="Otro";
        check(Has(ProjectHistory.TryImportExport(node.ToJsonString())!.Extension,"entry-altered"),"HistoryV3_ImportRejectsAlteredEntry");
        byte[] garbage=[0x7B];File.WriteAllBytes(f.Extension,garbage);
        check(f.History().Export(target).Count==1&&File.ReadAllBytes(f.Extension).SequenceEqual(garbage)&&ProjectHistory.TryImportExport(File.ReadAllText(target)) is {Extension.State:HistoryExtensionState.Absent},"HistoryV3_ExportReportsUnreadableExtension");
    }
}
