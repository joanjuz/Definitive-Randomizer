using System.IO;
using pk3DS.Core;
using pk3DS.Core.CTR;
using pk3DS.Core.Structures;
using pk3DS.Core.Structures.PersonalInfo;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

/// <summary>
/// P1.3-D: the inputs Historial V3 credits are the ones the randomizations read. An open session whose tables differ from the
/// files (changed by another session, by undo, by hand) and a session opened anew give the same bytes for the same operation;
/// a legacy seed keeps its inherited result and says it is not credited; a proposal whose inputs changed is rejected without
/// writing. Synthetic XY/ORAS/SM/USUM tables through the real services; no ROM, not in game.
/// </summary>
internal static class InputEquivalenceChecks
{
    private static readonly Guid A=SeedIntegrationChecks.A,B=SeedIntegrationChecks.B;
    private static RngContext Op(Guid id)=>SeedIntegrationChecks.Op(id);
    private static readonly GameVersion[] Versions=[GameVersion.XY,GameVersion.ORAS,GameVersion.SM,GameVersion.USUM];
    private static readonly LevelUpRandomSettings LevelUp=new(false,true,60,true,12,true,true,40,true,true);

    internal static void Run(Action<bool,string> check,Action<Action,string> reject)
    {
        Core(check);
        foreach(var version in Versions)
        {
            Personal(version,check);
            Moves(version,check);
            UndoRedo(version,check);
            Stale(version,check,reject);
            Missing(version,check,reject);
        }
        Machines(check,reject);
        Draws(check,reject);
        Concurrency(check,reject);
        UnchangedTarget(check,reject);
        Marts(check,reject);
        if(OperatingSystem.IsWindows())foreach(var version in new[]{GameVersion.XY,GameVersion.USUM})Trainers(version,check);
    }

    // ---- fixtures -------------------------------------------------------------------------------------------------------

    /// <summary>A session opened anew on the same files: its own <see cref="GameConfig"/>, loaded from disk.</summary>
    private static GameProjectSession Fresh(Fixture f)
    {
        var game=new GameConfig(f.Game.Version){RomFS=f.Game.RomFS,ExeFS=f.Game.ExeFS};
        foreach(string name in new[]{"Files","GameText","Variables","GameTextStrings"})
            typeof(GameConfig).GetProperty(name)!.SetValue(game,typeof(GameConfig).GetProperty(name)!.GetValue(f.Game));
        typeof(GameConfig).GetProperty("Info")!.SetValue(game,new GameInfo(game));
        game.InitializePersonal();game.InitializeMoves();
        if(File.Exists(ModuleChecks.PathFor(f,"levelup")))game.InitializeLearnset();
        if(File.Exists(ModuleChecks.PathFor(f,"evolution")))game.InitializeEvos();
        return Fixture.CreateSession(game,f.Root,f.PersonalPath);
    }
    /// <summary>Whether the session's table holds exactly what its file loads.</summary>
    private static bool Equivalent(GameConfig game,string table)
    {
        var memory=game.TableRecords(table);var disk=game.TableRecords(table,File.ReadAllBytes(Path.Combine(game.RomFS,game.GetGARCReference(table).Reference)));
        return memory is not null&&disk is not null&&memory.Length==disk.Length&&memory.Zip(disk).All(p=>p.First.SequenceEqual(p.Second));
    }
    // Changes written by someone else (another session, a tool, a restored copy): the files change, this session's memory does not.
    private static void ChangePersonal(Fixture f,int salt)
    {
        var files=ModuleChecks.Read(f,"personal");int n=files.Length-1;
        for(int i=1;i<n;i++)
        {
            var p=new PersonalTable((byte[])files[i].Clone(),f.Game.Version).Table[0];
            p.HP=20+(i*37+salt)%180;p.ATK=20+(i*53+salt)%160;p.DEF=20+(i*29+salt)%150;p.Types=[(i+salt)%18,(i*7+salt)%18];
            files[i]=(byte[])p.Write().Clone();
        }
        files[^1]=files.Take(n).SelectMany(x=>x).ToArray();
        f.WriteGarc(f.PersonalPath,files,f.Game.GetGARCReference("personal"));
    }
    private static void ChangeMoves(Fixture f,int salt)
    {
        var records=f.MoveRecords;bool g7=f.Game.Generation==7;
        for(int i=1;i<records.Length;i++)
        {
            Move m=g7?new Move7(records[i]):new Move6(records[i]);
            m.Type=(i+salt)%18;m.Power=10+(i*13+salt)%140;m.Category=1+(i+salt)%2;records[i]=(byte[])m.Write().Clone();
        }
        f.WriteGarc(f.MovePath,f.Game.XY?records:[Mini.PackMini(records,"WD")],f.Game.GetGARCReference("move"));
    }
    private static void ChangeLearnsets(Fixture f,int salt)
    {
        var files=ModuleChecks.Read(f,"levelup");
        for(int i=1;i<files.Length;i++)files[i]=new Learnset6(new byte[4]){Moves=[1+(i+salt)%600,33,45,1+(i*7+salt)%600],Levels=[1,5,9,14]}.Write();
        f.WriteGarc(ModuleChecks.PathFor(f,"levelup"),files,f.Game.GetGARCReference("levelup"));
    }
    private static void ChangeEvolutions(Fixture f,int salt)
    {
        var files=ModuleChecks.Read(f,"evolution");
        for(int i=1;i<files.Length;i++)
        {
            EvolutionSet set=f.Game.Generation==6?new EvolutionSet6(files[i]):new EvolutionSet7(files[i]);
            if(set.PossibleEvolutions.Length==0)continue;
            set.PossibleEvolutions[0].Method=4;set.PossibleEvolutions[0].Argument=10+(i+salt)%40;set.PossibleEvolutions[0].Species=1+(i*11+salt)%700;
            files[i]=set.Write();
        }
        f.WriteGarc(ModuleChecks.PathFor(f,"evolution"),files,f.Game.GetGARCReference("evolution"));
    }
    private static Dictionary<string,int> Options(IProjectEditor editor,params (string Key,int Value)[] values)
    {
        var options=EditorValues.Flatten(editor.RandomOptions);foreach(var (k,v) in values)options[k]=v;return options;
    }
    private static readonly (string,int)[] Bst=[("SimilarBST",1),("BST",10),("RelaxBST",1)];
    private static byte[] Bytes(EditorProposal p)=>p.Files.SelectMany(x=>x.Proposed()).ToArray();
    private static string Ref(Fixture f,string table)=>Path.GetRelativePath(f.Root,ModuleChecks.PathFor(f,table)).Replace('\\','/');
    private static bool Credits(CapturedOperation? c,Fixture f,string table)=>c is not null&&c.Reads.Any(r=>
        Path.GetFullPath(r.Path).Equals(Path.GetFullPath(ModuleChecks.PathFor(f,table)),StringComparison.OrdinalIgnoreCase)&&
        r.Fingerprint.SequenceEqual(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(ModuleChecks.PathFor(f,table)))));
    private static bool Recorded(Fixture f,string table)
    {
        var snapshot=f.Session.History.ReadExtended();var op=snapshot.Links[snapshot.Document.Entries[^1].Id].Op!;
        return op.Dependencies.Any(d=>d.Ref==Ref(f,table)&&d.Sha256==ProjectHistory.Hash(File.ReadAllBytes(ModuleChecks.PathFor(f,table))));
    }
    private static int Count(Fixture f)=>f.Session.History.Read().Entries.Count;

    // ---- checks ---------------------------------------------------------------------------------------------------------

    /// <summary>Core: a table read back from memory or from its archive goes through the same parser and leaves memory untouched.</summary>
    private static void Core(Action<bool,string> check)
    {
        foreach(var version in Versions)
        {
            using var f=HistoryCaptureChecks.Create(version);f.Game.InitializeLearnset();f.Game.InitializeEvos();
            check(GameConfig.SessionTables.All(t=>Equivalent(f.Game,t)),version+" core: every session table loaded from disk reads back as its file");
            var entry=f.Game.Personal.Table[5];int hp=entry.HP;entry.TMHM[0]=!entry.TMHM[0];
            byte[] snapshot=entry.Snapshot();
            check(!Equivalent(f.Game,"personal"),version+" core: a record changed only in memory is detected");
            check(entry.HP==hp&&entry.Snapshot().SequenceEqual(snapshot),version+" core: reading a record back writes nothing into it");
            var personal=f.Game.Personal;byte[][] held=personal.Table.Select(p=>p.Snapshot()).ToArray();
            f.Game.LoadTable("personal",File.ReadAllBytes(f.PersonalPath));
            check(!ReferenceEquals(personal,f.Game.Personal)&&Equivalent(f.Game,"personal")&&Equivalent(f.Game,"move"),version+" core: LoadTable reloads only that table, from the given bytes");
            check(personal.Table.Select(p=>p.Snapshot()).Zip(held).All(x=>x.First.SequenceEqual(x.Second)),version+" core: reloading replaces the table; the objects an engine already holds keep their records");
        }
    }

    /// <summary>
    /// Personal changed outside this session, then wild encounters and evolutions that read it (validation 1, 2 and 9).
    /// </summary>
    private static void Personal(GameVersion version,Action<bool,string> check)
    {
        string label=version+" Personal";
        using var f=HistoryCaptureChecks.Create(version);
        var wild=new GameEncounterService(f.Session);int[] all=wild.Entries.Select(e=>e.Id).ToArray();var o=Options(wild,Bst);
        byte[] legacyBefore=Bytes(wild.Preview(o,all,77)),drawnBefore=Bytes(wild.PreviewRecords(o,all,Op(A)));
        ChangePersonal(f,3);
        check(!Equivalent(f.Game,"personal"),label+": the open session holds Personal as it was before the change on disk");
        // Legacy seed: the session as it always read it; the result is the inherited one and the record says so.
        var legacy=wild.Preview(o,all,77);
        check(Bytes(legacy).SequenceEqual(legacyBefore),label+": a legacy-int32 seed keeps its inherited result (the session tables, as before)");
        check(legacy.Capture is {Potential:"rules"} c&&!Credits(c,f,"personal")&&c.Reason!.Contains("personal",StringComparison.Ordinal)&&!Equivalent(f.Game,"personal"),
            label+": the legacy record does not credit the Personal file it did not read, says why, and leaves the session as it was");
        // New operation: the open session and a new one read the same inputs and give the same bytes.
        var open=wild.PreviewRecords(o,all,Op(A));
        check(Equivalent(f.Game,"personal")&&f.Game.Moves is not null,label+": a new operation reloads only the table that differed");
        var fresh=new GameEncounterService(Fresh(f)).PreviewRecords(o,all,Op(A));
        check(Bytes(open).SequenceEqual(Bytes(fresh)),label+": encounters · same operation and seed in the open session and in a new one give the same bytes");
        check(!Bytes(open).SequenceEqual(drawnBefore),label+": encounters · the result does depend on Personal (the change is not invisible)");
        check(Credits(open.Capture,f,"personal")&&open.Capture!.Reason==SessionInputs.Verified,label+": encounters · the record credits the Personal file the operation read");
        var legacyNow=wild.Preview(o,all,77);
        check(legacyNow.Capture is {Potential:"seeded"}&&Credits(legacyNow.Capture,f,"personal"),label+": a legacy seed over tables equal to their files keeps its credit");
        // Evolutions with similar BST, after another change.
        ChangePersonal(f,9);
        var evo=new GameEvolutionService(f.Session);int[] ids=evo.Entries.Select(e=>e.Id).ToArray();var eo=Options(evo,("Operation",1),("OriginalBST",1));
        var a=evo.Preview(eo,ids,Op(A));var b=new GameEvolutionService(Fresh(f)).Preview(eo,ids,Op(A));
        check(Bytes(a).SequenceEqual(Bytes(b))&&Credits(a.Capture,f,"personal"),label+": evolutions · the open session and a new one give the same bytes and credit Personal");
        a=evo.Preview(eo,ids,Op(A));evo.Apply(a);
        check(Recorded(f,"personal"),label+": Historial V3 keeps the Personal fingerprint of the bytes read");
    }

    /// <summary>Moves changed outside, then Level Up with STAB and Progressive Move Power, and egg moves (validation 3 and 9).</summary>
    private static void Moves(GameVersion version,Action<bool,string> check)
    {
        string label=version+" moves";
        using var f=HistoryCaptureChecks.Create(version);
        var noScale=LevelUp with {ScalePowerByLevel=false};
        byte[] legacyBefore=new GameLevelUpService(f.Session).PrepareSeededRandomization(noScale,55).Output;
        byte[] drawnBefore=new GameLevelUpService(f.Session).PrepareSeededRandomization(LevelUp,Op(A)).Output;
        ChangeMoves(f,5);
        var legacy=new GameLevelUpService(f.Session).PrepareSeededRandomization(noScale,55);
        check(legacy.Output.SequenceEqual(legacyBefore)&&legacy.Capture is {Potential:"rules"}&&!Credits(legacy.Capture,f,"move"),
            label+": Level Up with a legacy seed and no power order keeps its inherited result and does not credit the move file");
        var open=new GameLevelUpService(f.Session).PrepareSeededRandomization(LevelUp,Op(A));
        var fresh=new GameLevelUpService(Fresh(f)).PrepareSeededRandomization(LevelUp,Op(A));
        check(open.Output.SequenceEqual(fresh.Output)&&!open.Output.SequenceEqual(drawnBefore),label+": Level Up with Progressive Move Power · open and new session give the same bytes, which depend on the moves");
        check(Credits(open.Capture,f,"move")&&Credits(open.Capture,f,"personal"),label+": Level Up · the record credits the move and Personal files read");
        ChangeMoves(f,11);
        var eggs=new GameEggMoveService(f.Session);int[] ids=eggs.Entries.Select(e=>e.Id).ToArray();var eo=Options(eggs,("Count",7),("STAB",1),("STABPercent",80));
        var a=eggs.Preview(eo,ids,Op(B));var b=new GameEggMoveService(Fresh(f)).Preview(eo,ids,Op(B));
        check(Bytes(a).SequenceEqual(Bytes(b))&&Credits(a.Capture,f,"move"),label+": egg moves · open and new session give the same bytes and credit the move file");
        // The legacy power order always reloaded the move file whole: it still does, and gives what a new session gives.
        ChangeMoves(f,17);
        var scaled=new GameLevelUpService(f.Session).PrepareSeededRandomization(LevelUp,56);
        var scaledFresh=new GameLevelUpService(Fresh(f)).PrepareSeededRandomization(LevelUp,56);
        check(scaled.Output.SequenceEqual(scaledFresh.Output)&&scaled.Capture is {Potential:"seeded"}&&Credits(scaled.Capture,f,"move"),
            label+": Level Up with a legacy seed and the power order keeps reloading the move file, as before");
    }

    /// <summary>Undo leaves the session holding the undone Personal; redo puts it back (validation 6).</summary>
    private static void UndoRedo(GameVersion version,Action<bool,string> check)
    {
        string label=version+" undo/redo";
        using var f=HistoryCaptureChecks.Create(version);var s=f.Session;
        var settings=new BatchSettings{Seed=1,Stats=true,Types=true};int[] scope=s.Entries.Select(e=>e.Index).ToArray();
        s.ApplyPersonalPreview(s.PreviewPersonal(BatchAction.PersonalRandomize,settings,scope,Op(B)));
        var entry=s.History.Read().Entries[^1];byte[] randomized=File.ReadAllBytes(f.PersonalPath);
        RestorePoints.Undo(s.History,f.Root,entry.Id);
        check(!Equivalent(f.Game,"personal"),label+": after undo the open session still holds the randomized Personal");
        var wild=new GameEncounterService(s);int[] all=wild.Entries.Select(e=>e.Id).ToArray();var o=Options(wild,Bst);
        var open=wild.PreviewRecords(o,all,Op(A));var fresh=new GameEncounterService(Fresh(f)).PreviewRecords(o,all,Op(A));
        check(Bytes(open).SequenceEqual(Bytes(fresh))&&Credits(open.Capture,f,"personal"),label+": a dependent randomization after undo reads the restored Personal, as a new session does");
        // Redo: undoing the undo restores the files; the session keeps the Personal it had.
        RestorePoints.Undo(s.History,f.Root,s.History.Read().Entries[^1].Id);
        check(File.ReadAllBytes(f.PersonalPath).SequenceEqual(randomized)&&!Equivalent(f.Game,"personal"),label+": after redo the file is the randomized one again and the open session holds the previous Personal");
        var evo=new GameEvolutionService(s);int[] ids=evo.Entries.Select(e=>e.Id).ToArray();var eo=Options(evo,("Operation",1),("OriginalBST",1));
        var a=evo.Preview(eo,ids,Op(A));var b=new GameEvolutionService(Fresh(f)).Preview(eo,ids,Op(A));
        check(Bytes(a).SequenceEqual(Bytes(b))&&Credits(a.Capture,f,"personal"),label+": a dependent randomization after redo reads the redone Personal, as a new session does");
    }

    /// <summary>A dependency changed between preview and application: rejected, nothing written (validation 7).</summary>
    private static void Stale(GameVersion version,Action<bool,string> check,Action<Action,string> reject)
    {
        string label=version+" stale";
        using var f=HistoryCaptureChecks.Create(version);
        var evo=new GameEvolutionService(f.Session);int[] ids=evo.Entries.Select(e=>e.Id).ToArray();
        var proposal=evo.Preview(Options(evo,("Operation",1),("OriginalBST",1)),ids,Op(A));
        string target=ModuleChecks.PathFor(f,"evolution");byte[] before=File.ReadAllBytes(target);int count=Count(f);
        ChangePersonal(f,4);
        Exception? error=null;try{evo.Apply(proposal);}catch(Exception ex){error=ex;}
        check(error is StaleProposalException {Dependency:var d}&&d==Ref(f,"personal"),label+": evolutions · Personal changed after the preview: the application is rejected and names it");
        check(File.ReadAllBytes(target).SequenceEqual(before)&&Count(f)==count,label+": evolutions · nothing written and nothing recorded");
        var again=evo.Preview(Options(evo,("Operation",1),("OriginalBST",1)),ids,Op(A));evo.Apply(again);
        check(Count(f)==count+1&&Recorded(f,"personal"),label+": a new preview over the current files applies");
        // Without STAB: the synthetic moves share one type, which the changed Personal types no longer guarantee.
        var eggs=new GameEggMoveService(f.Session);var p=eggs.Preview(Options(eggs,("Count",7),("STAB",0)),eggs.Entries.Select(e=>e.Id).ToArray(),Op(B));
        string eggPath=ModuleChecks.PathFor(f,"eggmove");before=File.ReadAllBytes(eggPath);count=Count(f);
        ChangeMoves(f,8);
        reject(()=>eggs.Apply(p),label+": egg moves · the move file changed after the preview: rejected");
        check(File.ReadAllBytes(eggPath).SequenceEqual(before)&&Count(f)==count,label+": egg moves · nothing written and nothing recorded");
    }

    /// <summary>A session table missing or unreadable: a new operation refuses it, a legacy one says it is not credited (validation 8).</summary>
    private static void Missing(GameVersion version,Action<bool,string> check,Action<Action,string> reject)
    {
        string label=version+" missing";
        using var f=HistoryCaptureChecks.Create(version);int count=Count(f);
        var eggs=new GameEggMoveService(f.Session);int[] eggIds=eggs.Entries.Select(e=>e.Id).ToArray();
        byte[] moves=File.ReadAllBytes(f.MovePath);
        File.WriteAllBytes(f.MovePath,moves.Take(64).ToArray());
        reject(()=>eggs.Preview(Options(eggs,("Count",7)),eggIds,Op(A)),label+": an unreadable move file stops a new operation before it draws");
        File.WriteAllBytes(f.MovePath,moves);
        var wild=new GameEncounterService(f.Session);int[] all=wild.Entries.Select(e=>e.Id).ToArray();var o=Options(wild,Bst);
        byte[] legacyBefore=Bytes(wild.Preview(o,all,91));byte[] personal=File.ReadAllBytes(f.PersonalPath);
        File.Delete(f.PersonalPath);
        reject(()=>wild.PreviewRecords(o,all,Op(A)),label+": a missing Personal file stops a new operation");
        var legacy=wild.Preview(o,all,91);
        check(Bytes(legacy).SequenceEqual(legacyBefore)&&legacy.Capture is {Potential:"rules"}&&!Credits(legacy.Capture,f,"personal"),
            label+": a legacy seed without the Personal file keeps its inherited result and credits nothing for it");
        File.WriteAllBytes(f.PersonalPath,personal);
        check(Count(f)==count,label+": nothing was recorded");
    }

    /// <summary>TM draws read the number of moves of the session; the draft keeps the move file it read (validation 5).</summary>
    private static void Machines(Action<bool,string> check,Action<Action,string> reject)
    {
        string label="USUM MT";
        using var f=new Fixture(GameVersion.USUM);HistoryCaptureChecks.SetupMachines7(f,tutors:false);
        ChangeMoves(f,6);
        check(!Equivalent(f.Game,"move"),label+": the open session holds the moves as they were");
        var open=new GameMachineTutorService(f.Session);open.RandomizeMachines(Op(A));var (files,_)=open.PrepareMachines(false);
        var other=new GameMachineTutorService(Fresh(f));other.RandomizeMachines(Op(A));var (freshFiles,_)=other.PrepareMachines(false);
        check(files.SelectMany(x=>x.Proposed()).SequenceEqual(freshFiles.SelectMany(x=>x.Proposed()))&&Equivalent(f.Game,"move"),
            label+": the open session reloads the moves and draws what a new session draws");
        int count=Count(f);string code=files.First(x=>x.Changed).Path;byte[] before=File.ReadAllBytes(code);
        ChangeMoves(f,7);
        reject(()=>open.SaveMachines(),label+": the move file changed after the draw: the draft is rejected");
        check(File.ReadAllBytes(code).SequenceEqual(before)&&Count(f)==count,label+": nothing written and nothing recorded");
        var retry=new GameMachineTutorService(f.Session);retry.RandomizeMachines(Op(A));retry.SaveMachines();
        check(Count(f)==count+1&&Recorded(f,"move"),label+": a new draw over the current files is saved and credits the move file");
    }

    /// <summary>
    /// Several draws of one Gen7 draft that read different versions of the move file are not merged into one fingerprint: the
    /// draft is rejected. Draws over the same file keep one fingerprint (review point 1).
    /// </summary>
    private static void Draws(Action<bool,string> check,Action<Action,string> reject)
    {
        foreach(bool tutors in new[]{false,true})
        {
            string label="USUM "+(tutors?"tutors":"MT")+" draws";
            using var f=new Fixture(GameVersion.USUM);HistoryCaptureChecks.SetupMachines7(f,tutors:tutors);int count=Count(f);
            var e=new GameMachineTutorService(f.Session);
            void Draw(Guid id){if(tutors)e.RandomizeTutorMoves(Op(id));else e.RandomizeMachines(Op(id));}
            void Save(){if(tutors)e.ApplyTutorEdits(e.PreviewTutorEdits());else e.SaveMachines();}
            var written=Directory.EnumerateFiles(f.Root,"*",SearchOption.AllDirectories).Where(p=>!p.Contains("history",StringComparison.OrdinalIgnoreCase))
                .ToDictionary(p=>p,File.ReadAllBytes);
            Draw(A);ChangeMoves(f,13);Draw(B);
            Exception? error=null;try{Save();}catch(Exception ex){error=ex;}
            check(error is StaleProposalException,label+": two draws over different move files: rejected, not merged into one fingerprint");
            check(Count(f)==count&&written.Where(p=>p.Key!=f.MovePath).All(p=>File.ReadAllBytes(p.Key).SequenceEqual(p.Value)),label+": nothing written and nothing recorded");
            var again=new GameMachineTutorService(f.Session);e=again;Draw(A);Draw(B);Save();
            var op=f.Session.History.ReadExtended().Links[f.Session.History.Read().Entries[^1].Id].Op!;
            check(Count(f)==count+1&&op.Dependencies.Count(d=>d.Ref==Ref(f,"move"))==1&&Recorded(f,"move"),label+": two draws over the same move file save with its single fingerprint");
        }
    }

    /// <summary>
    /// The verification lock does not cover the draw that follows: a table replaced after it (another operation reloaded it)
    /// makes the proposal stale, even with the same file on disk. Untouched tables never reject (review point 2).
    /// </summary>
    private static void Concurrency(Action<bool,string> check,Action<Action,string> reject)
    {
        using var f=HistoryCaptureChecks.Create(GameVersion.SM);
        var wild=new GameEncounterService(f.Session);int[] all=wild.Entries.Select(e=>e.Id).ToArray();var o=Options(wild,Bst);
        var eggs=new GameEggMoveService(f.Session);int[] eggIds=eggs.Entries.Select(e=>e.Id).ToArray();var eo=Options(eggs,("Count",7));
        var a=wild.PreviewRecords(o,all,Op(A));var b=eggs.Preview(eo,eggIds,Op(B));int count=Count(f);
        wild.Apply(a);eggs.Apply(b);
        check(Count(f)==count+2,"SM concurrency: two proposals over the same untouched tables both apply");
        a=wild.PreviewRecords(o,all,Op(A));count=Count(f);f.Game.InitializePersonal();f.Game.InitializeMoves();wild.Apply(a);
        check(Count(f)==count+1,"SM concurrency: reloading the same contents (as editors do after saving) rejects nothing");
        a=wild.PreviewRecords(o,all,Op(A));count=Count(f);string target=ModuleChecks.PathFor(f,"encdata");byte[] before=File.ReadAllBytes(target);
        // Another operation reloads Personal with other contents while this proposal waits.
        ChangePersonal(f,31);_=new GameEvolutionService(f.Session).Preview(Options(new GameEvolutionService(f.Session),("Operation",1)),[1],Op(B));
        Exception? error=null;try{wild.Apply(a);}catch(Exception ex){error=ex;}
        check(error is StaleProposalException {Dependency:"personal"}&&File.ReadAllBytes(target).SequenceEqual(before)&&Count(f)==count,
            "SM concurrency: a table reloaded with other contents after the verification makes the waiting proposal stale; nothing written");
        // A record changed in memory after the verification, with the file as it was credited.
        a=wild.PreviewRecords(o,all,Op(A));f.Game.Personal.Table[3].HP++;error=null;try{wild.Apply(a);}catch(Exception ex){error=ex;}
        check(error is StaleProposalException {Dependency:"personal"}&&File.ReadAllBytes(target).SequenceEqual(before)&&Count(f)==count,
            "SM concurrency: a table changed in memory after the verification makes the waiting proposal stale, though its file is unchanged");
        f.Game.Personal.Table[3].HP--;
        // A → B → A while the proposal waits: another editor saves Personal (reload B) and the save is undone (reload A).
        var original=File.ReadAllBytes(f.PersonalPath);a=wild.PreviewRecords(o,all,Op(A));count=Count(f);
        ChangePersonal(f,32);f.Game.InitializePersonal();File.WriteAllBytes(f.PersonalPath,original);f.Game.InitializePersonal();
        error=null;try{wild.Apply(a);}catch(Exception ex){error=ex;}
        check(error is StaleProposalException {Dependency:"personal"}&&File.ReadAllBytes(target).SequenceEqual(before)&&Count(f)==count,
            "SM concurrency: contents that changed and came back (A, B, A) while the proposal waited make it stale; nothing written");
        // A table not loaded when the proposal was prepared and loaded since is not the one it read.
        // (Set directly, without a reload, so only the digest can tell.)
        string evoPath=ModuleChecks.PathFor(f,"evolution");f.Game.InitializeEvos();var evolutions=f.Game.Evolutions;var property=typeof(GameConfig).GetProperty("Evolutions")!;
        File.Move(evoPath,evoPath+".aside");property.SetValue(f.Game,null);
        var absent=SessionInputs.Prepare(f.Game,false,"evolution");
        Exception? still=null;try{absent.EnsureIntact();}catch(Exception ex){still=ex;}
        property.SetValue(f.Game,evolutions);File.Move(evoPath+".aside",evoPath);
        Exception? loaded=null;try{absent.EnsureIntact();}catch(Exception ex){loaded=ex;}
        check(evolutions is not null&&absent.Divergent.Contains("evolution")&&still is null&&loaded is StaleProposalException {Dependency:"evolution"},
            "SM concurrency: a table absent at preparation stays intact while absent, and is not taken as intact once present (null against a digest)");
        a=wild.PreviewRecords(o,all,Op(A));wild.Apply(a);
        check(Count(f)==count+1,"SM concurrency: prepared again over the current table, it applies");
    }

    /// <summary>A target left unchanged keeps its credited fingerprint: changed outside, the operation is not recorded (review point 3).</summary>
    private static void UnchangedTarget(Action<bool,string> check,Action<Action,string> reject)
    {
        using var f=HistoryCaptureChecks.Create(GameVersion.USUM);var history=f.Session.History;
        string path=ModuleChecks.PathFor(f,"evolution");byte[] bytes=File.ReadAllBytes(path);
        var files=new[]{new FileChange(path,bytes,bytes)};
        var capture=new CapturedOperation("evolutions.customize",new System.Text.Json.Nodes.JsonObject{["Scope"]="All"}){Rng=Op(A),Potential="seeded"};
        var operation=HistoryCaptureDescribe(f,capture,files);int count=Count(f);
        ChangeEvolutions(f,21);byte[] changed=File.ReadAllBytes(path);
        Exception? error=null;try{history.Commit(files,"Evoluciones","Randomizar Evoluciones",[],null,operation:operation);}catch(Exception ex){error=ex;}
        check(error is StaleProposalException {Dependency:var d}&&d==Ref(f,"evolution")&&Count(f)==count&&File.ReadAllBytes(path).SequenceEqual(changed),
            "USUM unchanged target: changed outside before applying, the operation without changes is rejected; nothing written or recorded");
        var evo=new GameEvolutionService(f.Session);int[] ids=evo.Entries.Select(e=>e.Id).ToArray();
        var none=evo.Preview(Options(evo,("Operation",0),("Species",0),("Trade",0)),ids,Op(A));
        ChangeEvolutions(f,22);count=Count(f);
        reject(()=>evo.Apply(none),"USUM unchanged target: through the editor, a proposal without changes over a target changed outside is rejected");
        check(Count(f)==count,"USUM unchanged target: through the editor nothing is recorded");
    }
    private static HistoryOperation HistoryCaptureDescribe(Fixture f,CapturedOperation capture,IReadOnlyList<FileChange> files)=>
        HistoryCapture.Describe(f.Session.History.ProjectRoot,capture,files)!;

    /// <summary>Gen7 shops credit the item archive with the bytes the preview patched, never the file read later (review point 4).</summary>
    private static void Marts(Action<bool,string> check,Action<Action,string> reject)
    {
        using var f=new Fixture(GameVersion.SM);string[] names=HistoryCaptureChecks.SetupMartsSm(f);
        names[16]="Rare Candy";f.Game.GameTextStrings[f.Game.GameText.First(t=>t.Name==TextName.ItemNames).Index]=names;
        var session=Fixture.CreateSession(f.Game,f.Root,f.PersonalPath);
        string itemPath=ModuleChecks.PathFor(f,"item");
        var random=NativeGen7MartBridge.Prepare(new GameMartService(session),new Gen7MartState(RandomRegular:true),Op(A));
        check(random.ItemOriginal is null&&random.Capture is not null&&!random.Capture.Reads.Any(r=>Path.GetFullPath(r.Path).Equals(Path.GetFullPath(itemPath),StringComparison.OrdinalIgnoreCase)),
            "SM shops: randomized inventories read only item names; the item archive is not credited");
        var e=new GameMartService(session);e.AddRareCandies();var candy=e.Prepare();
        byte[] consumed=candy.ItemOriginal!;
        ChangeItems(f);
        check(candy.Capture!.Reads.Single(r=>Path.GetFullPath(r.Path).Equals(Path.GetFullPath(itemPath),StringComparison.OrdinalIgnoreCase)).Fingerprint
            .SequenceEqual(System.Security.Cryptography.SHA256.HashData(consumed)),"SM shops: the price patch credits the item bytes it patched, taken when it read them");
        int count=Count(f);byte[] changed=File.ReadAllBytes(itemPath);
        reject(()=>e.Apply(candy),"SM shops: the item archive changed after the preview: rejected");
        check(Count(f)==count&&File.ReadAllBytes(itemPath).SequenceEqual(changed),"SM shops: nothing written and nothing recorded");
        var again=new GameMartService(session);again.AddRareCandies();var fresh=again.Prepare();again.Apply(fresh);
        var op=f.Session.History.ReadExtended().Links[f.Session.History.Read().Entries[^1].Id].Op!;
        check(op.Dependencies.Any(d=>d.Ref==Ref(f,"item")&&d.Sha256==ProjectHistory.Hash(changed)),"SM shops: prepared again, the record keeps the fingerprint of the item bytes it read");
    }
    private static void ChangeItems(Fixture f)
    {
        var files=ModuleChecks.Read(f,"item");
        for(int i=1;i<files.Length;i++){var item=new Item(files[i]){BuyPrice=700+i};files[i]=item.Write();}
        f.WriteGarc(ModuleChecks.PathFor(f,"item"),files,f.Game.GetGARCReference("item"));
    }

    /// <summary>Trainers read Personal, moves, Level Up and evolutions from the session (validation 2, 3 and 4).</summary>
    private static void Trainers(GameVersion version,Action<bool,string> check)
    {
        string label=version+" trainers";
        using var f=TrainerMovePowerScenario.Create(version);f.Game.InitializeEvos();
        var t=new GameTrainerService(f.Session);var o=Options(t);if(f.Game.Generation==6)o["CHK_StoryMEvos"]=0;
        o[ThreeDS.Progressive.Services.ProgressiveLegacy.TrainerLogicHost.MovePowerKey]=1;o["CB_Moves"]=2;
        ChangePersonal(f,2);ChangeMoves(f,3);ChangeLearnsets(f,4);ChangeEvolutions(f,5);
        check(new[]{"personal","move","levelup","evolution"}.All(n=>!Equivalent(f.Game,n)),label+": the open session holds all four tables as they were");
        var open=t.Preview(o,[1,2,3],Op(A));
        check(new[]{"personal","move","levelup","evolution"}.All(n=>Equivalent(f.Game,n)),label+": the four tables that differed are reloaded");
        var fresh=new GameTrainerService(Fresh(f));fresh.RestoreOptions(t.CaptureOptions(o));
        var other=fresh.Preview(o,[1,2,3],Op(A));
        check(Bytes(open).SequenceEqual(Bytes(other)),label+": Progressive Move Power and Better Movesets · open and new session give the same bytes");
        check(new[]{"personal","move","levelup","evolution"}.All(n=>Credits(open.Capture,f,n))&&open.Capture!.Reason==SessionInputs.Verified,
            label+": the record credits the four files the engine read");
        // Nothing differs now: no table is loaded again.
        var personal=f.Game.Personal;var moves=f.Game.Moves;_=t.Preview(o,[1,2,3],Op(A));
        check(ReferenceEquals(personal,f.Game.Personal)&&ReferenceEquals(moves,f.Game.Moves),label+": tables equal to their files are not reloaded");
    }
}
