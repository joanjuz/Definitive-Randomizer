using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using pk3DS.Core;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using Button=System.Windows.Controls.Button;
using TabControl=System.Windows.Controls.TabControl;
using DataGrid=System.Windows.Controls.DataGrid;

/// <summary>
/// Profile manager (P1.5): library, import of every supported format, explicit edits, dependency-aware selection, seeds, planning and
/// application through the existing runner, undo/redo of an application, the WPF view and off-screen captures. Synthetic projects, synthetic
/// executors and the production legacy engine executor (the other real executors are accredited by the Profile V2 suites); no ROM, not in game.
/// </summary>
internal static class ProfileManagerChecks
{
    private static readonly DateTime Now=new(2026,12,17,12,0,0,DateTimeKind.Utc);
    private const string Banner="ExeFS/banner.bin",Header="ExeFS/header.bin";
    private static string G(int n)=>new Guid(n,0x0015,0x4015,[0x80,0x15,0,0,0,0,0,9]).ToString("D");

    /// <summary>Writes the target bytes: drawn from the scoped generator (random types) or the fixed value. Tests only.</summary>
    private sealed class Synthetic:ProfileOperationExecutor
    {
        internal readonly List<string> Ran=[];
        internal TaskCompletionSource? Gate;
        internal override IReadOnlyCollection<string> Types=>["moves.randomize","personal.modify","trainers.randomize"];
        internal override string? ConfigProblem(ProfileV2Operation op)=>op.Config["target"] is JsonValue?null:"Falta target.";
        internal override IReadOnlyCollection<string>? MayWrite(ProfileV2Operation op,GameProjectSession session)=>[Target(op)];
        internal static string Target(ProfileV2Operation op)=>op.Config["target"]!.GetValue<string>().Replace('/','\\');
        internal override async Task<ProfileUnitResult> ExecuteAsync(ProfileUnitContext c,CancellationToken token)
        {
            if(Gate is not null)await Gate.Task.WaitAsync(token);
            token.ThrowIfCancellationRequested();
            return Execute(c);
        }
        internal override ProfileUnitResult Execute(ProfileUnitContext c)
        {
            var op=c.Operation;Ran.Add(op.Id);
            byte[] bytes=c.Stage.Read(Target(op));
            for(int i=0;i<16;i++)bytes[i]=op.Rng.Mode=="none"?(byte)op.Config["value"]!.GetValue<int>():(byte)Util.Rand.Next(256);
            c.Stage.Write(Target(op),bytes);
            return new(){Potential=op.Rng.Mode=="none"?"exact":"seeded"};
        }
    }

    private static ProfileV2Operation Op(int n,string type,string mode,string target,int value=0,HistoryRngRecord? seed=null,string[]? dependsOn=null,string? stream=null)=>
        new(G(n),type,OperationTypeRegistry.Get(type).Algorithm,"Operación "+n,new JsonObject{["target"]=target,["value"]=value},new(mode,seed,stream),[],["game:usum"],[],[],[],
            new("complete",[]),new(mode=="none"?"exact":"seeded"),"",DependsOn:dependsOn);
    private static ProfileV2Document Doc(ProfileV2Seed seed,ProfileV2Operation[] ops,string family="USUM",ProfileV2Stream[]? streams=null)=>
        ProfileV2.Read(ProfileV2.Write(new ProfileV2Document(ProfileV2.Format,ProfileV2.Version,G(1000),"Perfil del gestor","","","2026-12-17T12:00:00Z","2026-12-17T12:00:00Z",
            new("Definitive Randomizer","1.1.0-preview.5"),family=="USUM"?new("3ds","USUM",7,["US","UM"]):new("3ds","XY",6,["X","Y"]),new("1.1.0-preview.5",[]),seed,ops,new(),
            new("complete",[]),new("none"),new("profile-v2"),[],new("","",""),streams)));
    private static readonly ProfileV2Seed PerRun=new(DrSeed.Scheme,ProfileV2.PerRun);

    private static Fixture Project(GameVersion version)
    {
        var f=new Fixture(version);ModuleChecks.CreateArchives(f);GlobalApplicationChecks.PrepareOpenable(f);return f;
    }
    private static Dictionary<string,string> Files(Fixture f)=>GlobalTemplateApplication.Snapshot(f.Session);
    private static bool Same(Dictionary<string,string> a,Dictionary<string,string> b)=>a.Count==b.Count&&a.All(p=>b.GetValueOrDefault(p.Key)==p.Value);
    private static string Sha(string path)=>ProjectHistory.Hash(File.ReadAllBytes(path));
    private static string Temp(string name){string p=Path.Combine(Path.GetTempPath(),"DR-p15-"+name+"-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(p);return p;}

    internal static void Run(Action<bool,string> check)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        if(Application.Current is null){var app=new App();app.InitializeComponent();WpfTestHost.SuppressStartup();}
        StudioDialog.AutomatedChecks=true;
        // Never the user's library: the main window's manager uses the default root.
        string isolated=Temp("default-library");string? previous=Environment.GetEnvironmentVariable(ProfileLibrary.RootVariable);
        Environment.SetEnvironmentVariable(ProfileLibrary.RootVariable,isolated);
        try
        {
            Library(check);
            Imports(check);
            Editing(check);
            Selection(check);
            Ui(check);
            Earlier(check);
            Officials(check);
        }
        finally{Environment.SetEnvironmentVariable(ProfileLibrary.RootVariable,previous);Directory.Delete(isolated,true);}
    }

    // ---- library -------------------------------------------------------------------------------------------------------

    private static void Library(Action<bool,string> check)
    {
        string root=Temp("library");
        try
        {
            var library=new ProfileLibrary(root);
            check(library.List().Count==0,"Library_EmptyFolderListsNothing");
            var d=Doc(PerRun,[Op(1,"moves.randomize","derived",Banner)]);
            var saved=library.Save(d);
            check(File.Exists(library.PathOf(d))&&library.List().Single().Document!.Integrity.DocumentSha256==saved.Integrity.DocumentSha256&&library.Contains(d),"Library_SavesOneFileNamedByIdentityAndReadsItBack");
            string broken=Path.Combine(root,"roto"+ProfileV2.Extension);File.WriteAllText(broken,"{\"format\":\"definitive-randomizer-profile\",\"version\":2}");string brokenSha=Sha(broken);
            var listed=library.List();
            check(listed.Count==2&&listed.Single(e=>e.Path==broken) is {Document:null,Error.Length:>0}&&Sha(broken)==brokenSha,"Library_UnreadableFileIsListedWithItsReasonAndNeverRewritten");
            string moved=library.Remove(library.PathOf(d));string again=library.Save(d) is not null?library.Remove(library.PathOf(d)):"";
            check(File.Exists(moved)&&File.Exists(again)&&moved!=again&&Path.GetDirectoryName(moved)==Path.Combine(root,ProfileLibrary.RemovedFolder)&&!File.Exists(library.PathOf(d)),
                "Library_RemovingMovesToEliminadosWithoutReplacingEarlierRemovals");
            bool refused=false;try{library.Remove(Path.Combine(Path.GetTempPath(),"otro"+ProfileV2.Extension));}catch(InvalidOperationException){refused=true;}
            check(refused,"Library_RemovesOnlyItsOwnFiles");
            string? previous=Environment.GetEnvironmentVariable(ProfileLibrary.RootVariable);
            Environment.SetEnvironmentVariable(ProfileLibrary.RootVariable,root);
            check(ProfileLibrary.DefaultRoot==root,"Library_RootCanBeRedirectedForIsolation");
            Environment.SetEnvironmentVariable(ProfileLibrary.RootVariable,null);
            check(ProfileLibrary.DefaultRoot.EndsWith(Path.Combine("DefinitiveRandomizer","profiles"),StringComparison.OrdinalIgnoreCase),"Library_DefaultsToLocalApplicationData");
            Environment.SetEnvironmentVariable(ProfileLibrary.RootVariable,previous);
        }
        finally{Directory.Delete(root,true);}
    }

    // ---- import --------------------------------------------------------------------------------------------------------

    private static void Imports(Action<bool,string> check)
    {
        using var f=Project(GameVersion.USUM);
        string folder=Temp("imports");
        try
        {
            var v2=Doc(PerRun,[Op(1,"moves.randomize","derived",Banner)]);
            string v2Path=Path.Combine(folder,"perfil"+ProfileV2.Extension);ProfileV2.Save(v2,v2Path);string v2Sha=Sha(v2Path);
            var imported=ProfileLibrary.Import(File.ReadAllBytes(v2Path),"USUM",Now);
            check(imported.SourceFormat=="profile-v2"&&imported.Document.Integrity.DocumentSha256==v2.Integrity.DocumentSha256&&Sha(v2Path)==v2Sha,"Import_ProfileV2IsReadAsIsAndTheFileIsUntouched");

            var gt=GlobalTemplateDocument.Empty("USUM",7);ShinyRateTemplate.Capture(gt,new(333,true));
            string gtPath=Path.Combine(folder,"receta.json");File.WriteAllText(gtPath,gt.ToJson());string gtSha=Sha(gtPath);
            var fromGt=ProfileLibrary.Import(File.ReadAllBytes(gtPath),"USUM",Now,"receta");
            check(fromGt.SourceFormat=="gt-v1"&&fromGt.Document.Target.Family=="USUM"&&fromGt.Document.Operations.Length>0&&fromGt.Document.Provenance.SourceFormat=="gt-v1"&&Sha(gtPath)==gtSha,
                "Import_GlobalTemplateIsConvertedWithTheP14Converter");
            var any=GlobalTemplateDocument.Empty("ANY",7);ShinyRateTemplate.Capture(any,new(100,false));
            check(ProfileLibrary.Import(Encoding.UTF8.GetBytes(any.ToJson()),"USUM",Now).Document.Target.Family=="USUM","Import_AnyGameRecipeTakesTheProjectFamily");

            var v1=ShareableProfile.Create(f.Session,gt,"Perfil V1","Autora","");
            string v1Path=Path.Combine(folder,"v1"+ShareableProfile.Extension);v1.Save(v1Path);string v1Sha=Sha(v1Path);
            var fromV1=ProfileLibrary.Import(File.ReadAllBytes(v1Path),"USUM",Now);
            check(fromV1.SourceFormat=="profile-v1"&&fromV1.Document.Provenance.SourceFormat=="profile-v1"&&fromV1.Document.Operations.Length>0&&Sha(v1Path)==v1Sha,"Import_ProfileV1IsConvertedWithTheP14Converter");

            bool rejected=false;try{ProfileLibrary.Import(Encoding.UTF8.GetBytes("no es json"),"USUM",Now);}catch(ProfileV2Exception e){rejected=e.Code=="json-invalid";}
            check(rejected,"Import_InvalidFileIsRejectedWithItsReason");
            rejected=false;try{ProfileLibrary.Import([0xFF,0xFE,0x00],"USUM",Now);}catch(ProfileV2Exception e){rejected=e.Code=="encoding-invalid";}
            check(rejected,"Import_BinaryFileIsRejected");
            var altered=JsonNode.Parse(File.ReadAllText(v2Path))!.AsObject();altered["name"]="Alterado";
            rejected=false;try{ProfileLibrary.Import(Encoding.UTF8.GetBytes(altered.ToJsonString()),"USUM",Now);}catch(ProfileV2Exception){rejected=true;}
            check(rejected,"Import_AlteredProfileV2IsRejectedByTheStrictReader");
        }
        finally{Directory.Delete(folder,true);}
    }

    // ---- edits ---------------------------------------------------------------------------------------------------------

    private static void Editing(Action<bool,string> check)
    {
        var a=Op(1,"moves.randomize","derived",Banner);var b=Op(2,"personal.modify","none",Header,5,dependsOn:[G(1)]);var c=Op(3,"trainers.randomize","derived",Header) with {After=[G(2)],Conflicts=[]};
        var d=Doc(PerRun,[a,b,c]);
        var meta=ProfileEditing.Metadata(d,"  Nuevo nombre ","Autora","línea 1\r\nlínea 2",Now);
        check(meta.Name=="Nuevo nombre"&&meta.Author=="Autora"&&meta.Description=="línea 1\nlínea 2"&&meta.Id==d.Id&&meta.Integrity.OperationsSha256==d.Integrity.OperationsSha256,
            "Edit_MetadataChangesOnlyPresentationNeverOperations");
        bool rejected=false;try{ProfileEditing.Metadata(d," ","","",Now);}catch(ProfileV2Exception){rejected=true;}
        check(rejected,"Edit_EmptyNameIsRejectedByTheContract");
        var renamed=ProfileEditing.RenameOperation(d,G(1),"Movimientos",Now);
        check(renamed.Operations[0].Title=="Movimientos"&&renamed.Operations[0].Id==G(1)&&renamed.Operations[0].Rng==a.Rng&&renamed.Operations.Select(o=>o.Id).SequenceEqual(d.Operations.Select(o=>o.Id)),
            "Edit_RenamingKeepsIdentitySeedAndOrder");

        var fixedSeed=ProfileEditing.Seed(d,true,"12345678901234567890",Now);
        check(fixedSeed.Seed is {Policy:"fixed",Master:"12345678901234567890"}&&ProfileEditing.Seed(fixedSeed,false,null,Now).Seed is {Policy:"per-run",Master:null},"Seed_PolicyCanBeFixedAndReleased");
        rejected=false;try{ProfileEditing.Seed(d,true,"-4",Now);}catch(ProfileV2Exception e){rejected=e.Code=="seed-invalid";}
        check(rejected,"Seed_NonCanonicalMasterIsRejected");
        check(ulong.TryParse(ProfileEditing.NewMaster(d),out _),"Seed_NewMasterIsAValidUInt64");

        var legacy=RngContext.Legacy(-77,RngContext.GlobalUtilRand).Describe();
        var withStream=Doc(PerRun,[Op(1,"moves.randomize","explicit",Banner,seed:legacy),Op(4,"trainers.randomize","derived",Header)]);
        var scope=ProfileEditing.RegenerationScope(withStream);
        var regenerated=ProfileEditing.Regenerate(withStream,Now,()=>42);
        check(scope==(1,0,0)&&regenerated.Operations[0].Rng.Mode=="derived"&&regenerated.Operations[0].Rng.Seed is null&&regenerated.Operations[0].Id==G(1)&&
              regenerated.Operations[0].Config.ToJsonString()==withStream.Operations[0].Config.ToJsonString()&&regenerated.Operations[1].Rng==withStream.Operations[1].Rng,
            "Seed_RegenerateTurnsRecordedSeedsIntoDerivedOnesKeepingRules");

        // Converted recipe: one legacy stream; it never fixes legacy-int32 nor regenerates, and is removed only whole.
        var gt=GlobalTemplateDocument.Empty("USUM",7);ShinyRateTemplate.Capture(gt,new(333,true));
        var converted=ProfileV2Converter.FromGlobalTemplate(Encoding.UTF8.GetBytes(gt.ToJson()),new(Now)).Document;
        rejected=false;try{ProfileEditing.Seed(converted,true,"5",Now);}catch(ProfileV2Exception){rejected=true;}
        check(!ProfileEditing.CanFix(converted)&&rejected,"Seed_LegacyInt32RecipeCannotBeFixed");
        rejected=false;try{ProfileEditing.Regenerate(converted,Now);}catch(ProfileV2Exception){rejected=true;}
        check(rejected&&ProfileEditing.RegenerationScope(converted)==(0,0,0),"Seed_ConvertedRecipeDoesNotRegenerate");

        check(ProfileEditing.RemovalProblem(d,[G(1)]) is {} dep&&dep.Contains("depende"),"Remove_ADependencyOfAKeptOperationIsRefused");
        check(ProfileEditing.RemovalProblem(d,d.Operations.Select(o=>o.Id).ToArray()) is not null,"Remove_EveryOperationIsRefused");
        var removed=ProfileEditing.Remove(d,[G(2)],Now);
        check(removed.Operations.Select(o=>o.Id).SequenceEqual([G(1),G(3)])&&removed.Operations[1].After.Length==0&&removed.Coverage.Level=="partial"&&
              removed.Coverage.Omitted.Any(o=>o.Reason==ProfileEditing.RemovedReason&&o.What.Contains("Operación 2")),"Remove_DeclaresTheOmissionAndDropsDanglingOrder");
        check(ProfileEditing.RemovalProblem(converted,[converted.Operations[0].Id]) is not null||converted.Operations.Length==1,"Remove_ConvertedRecipeIsOneStream");
    }

    // ---- selection -------------------------------------------------------------------------------------------------------

    private static void Selection(Action<bool,string> check)
    {
        var d=Doc(PerRun,[Op(1,"moves.randomize","derived",Banner),Op(2,"personal.modify","none",Header,5,dependsOn:[G(1)]),Op(3,"trainers.randomize","derived",Header)]);
        var all=d.Operations.Select(o=>o.Id).ToHashSet();
        var (off,also)=ProfileEditing.Toggle(d,all,G(1),false);
        check(!off.Contains(G(1))&&!off.Contains(G(2))&&off.Contains(G(3))&&also.SequenceEqual(["Operación 2"])&&ProfileV2.SelectionProblem(d,off) is null,"Select_UntickingRemovesWhatDependsOnIt");
        var (on,also2)=ProfileEditing.Toggle(d,new HashSet<string>{G(3)},G(2),true);
        check(on.SetEquals([G(1),G(2),G(3)])&&also2.SequenceEqual(["Operación 1"])&&ProfileV2.SelectionProblem(d,on) is null,"Select_TickingAddsItsDependencies");
        var gt=GlobalTemplateDocument.Empty("USUM",7);ShinyRateTemplate.Capture(gt,new(333,true));
        var converted=ProfileV2Converter.FromGlobalTemplate(Encoding.UTF8.GetBytes(gt.ToJson()),new(Now)).Document;
        var (none,_)=ProfileEditing.Toggle(converted,converted.Operations.Select(o=>o.Id).ToHashSet(),converted.Operations[0].Id,false);
        check(none.Count==0,"Select_ConvertedRecipeMovesAsOneStream");
    }

    // ---- view --------------------------------------------------------------------------------------------------------------

    private static void Ui(Action<bool,string> check)
    {
        using var f=Project(GameVersion.USUM);
        string root=Temp("ui");
        try
        {
            var synthetic=new Synthetic();
            var executors=new ProfileExecutorRegistry([new ProfileLegacyExecutor(),synthetic]);
            var library=new ProfileLibrary(root);
            int reloads=0;
            var view=new ProfileManagerView(f.Session,new GlobalTemplateView(f.Session),()=>{reloads++;return Task.CompletedTask;},library,executors,()=>Now);
            Layout(view,1280,800);
            check(view.Current is null&&view.Entries.Count==0&&view.Tabs.Items.Count==2&&view.Recipes is not null&&Texts(view).Any(t=>t.Contains("Aún no tienes perfiles")),"Ui_EmptyLibraryExplainsWhatToDo");
            Capture(view,1280,800,"perfiles-vacio");

            var before=Files(f);int entries=f.Session.History.Read().Entries.Count;
            var d=Doc(PerRun,[Op(1,"moves.randomize","derived",Banner),Op(2,"personal.modify","none",Header,9,dependsOn:[G(1)]),Op(3,"trainers.randomize","derived",Header)]);
            string source=Path.Combine(root,"..","p15-source-"+Guid.NewGuid().ToString("N")+ProfileV2.Extension);ProfileV2.Save(d,source);
            view.ImportPath(source);Layout(view,1280,800);
            check(view.Current?.Id==d.Id&&view.Dirty&&view.Selection.Count==3&&view.StatusText.Contains("Perfil (versión 2)")&&Same(before,Files(f))&&f.Session.History.Read().Entries.Count==entries,
                "Ui_ImportShowsAnUnsavedDraftAndWritesNothing");
            check(view.Compatibility(view.Current!).Compatible&&Texts(view).Any(t=>t.Contains("Compatible con este proyecto")),"Ui_CompatibilityIsShownForTheOpenProject");
            check(ProfileManagerView.Unusable(1)=="1 operación no se puede aplicar"&&ProfileManagerView.Unusable(2)=="2 operaciones no se pueden aplicar","Ui_UnusableCountAgreesInNumber");
            Capture(view,1280,800,"perfiles-importado");
            view.SaveDraft();
            check(!view.Dirty&&view.Entries.Count==1&&library.Contains(d),"Ui_SaveStoresTheDraftInTheLibrary");

            var also=view.Toggle(G(1),false);
            check(also.SequenceEqual(["Operación 2"])&&view.Selection.SetEquals([G(3)]),"Ui_SelectionFollowsDependencies");
            view.SetSelection(d.Operations.Select(o=>o.Id));

            view.MakePlan();
            check(view.LastPlan is {Executable:true} p&&p.Units.Count==3&&Same(before,Files(f))&&f.Session.History.Read().Entries.Count==entries,"Ui_PlanIsExecutableAndWritesNothing");
            SelectTab(view,3);Layout(view,1280,800);Capture(view,1280,800,"perfiles-plan");

            var report=Wait(view.ApplyAsync());
            check(report is not null&&synthetic.Ran.SequenceEqual([G(1),G(2),G(3)])&&!Same(before,Files(f))&&reloads==1&&view.LastReport==report&&report!.Reversible,
                "Ui_ApplyRunsThroughTheRunnerOnceInOrder");
            check(Idle(view),"Ui_ControlsRecoverAfterSuccess");
            // P2.2-G: the level guide beside the project, outside RomFS/ExeFS (the snapshot above does not see it).
            check(view.LastGuideError is null&&view.LastGuide==LevelGuide.ProjectPath(f.Session.ProjectRoot)&&File.Exists(view.LastGuide)&&
                File.ReadAllText(view.LastGuide).Contains("Perfil: "+d.Name+" · perfil de usuario",StringComparison.Ordinal)&&
                Texts(view).Any(t=>t.Contains("Guía de niveles: ",StringComparison.Ordinal)),"Ui_ApplyWritesTheLevelGuideBesideTheProject");
            var apps=ProfileApplications.List(f.Session);
            check(apps.Count==1&&apps[0].ProfileId==d.Id&&apps[0].Applied&&apps[0].Irreversible is null&&apps[0].Entries==3,"Ui_ApplicationIsRecordedInHistoryV3");
            check(ProfileManagerView.Summary(report!).Contains("No verificada"),"Ui_ReportSeparatesPotentialFromVerification");
            SelectTab(view,3);Layout(view,1280,800);Capture(view,1280,800,"perfiles-aplicado");

            var state=view.Snapshot();
            var reopened=new ProfileManagerView(f.Session,new GlobalTemplateView(f.Session),null,library,executors,()=>Now);reopened.Restore(state);Layout(reopened,1280,800);
            check(reopened.Current?.Id==d.Id&&!reopened.Dirty&&reopened.LastReport==report&&Texts(reopened).Any(t=>t.Contains("Perfil aplicado")),"Ui_StateSurvivesTheProjectReload");

            var applied=Files(f);
            string guide=LevelGuide.ProjectPath(f.Session.ProjectRoot);
            Wait(view.UndoOrRedo(apps[0]));
            check(Same(before,Files(f))&&!ProfileApplications.List(f.Session)[0].Applied&&reloads==2,"Ui_UndoRestoresTheWholeApplication");
            // P2.2-J: the guide follows the history: removed when no profile is in force, written again on redo.
            check(!File.Exists(guide)&&view.LastGuide is null&&view.StatusText.Contains("Guía de niveles retirada",StringComparison.Ordinal),"Ui_UndoRemovesTheLevelGuideOfTheUndoneProfile");
            Wait(view.UndoOrRedo(ProfileApplications.List(f.Session)[0]));
            check(Same(applied,Files(f))&&ProfileApplications.List(f.Session)[0].Applied&&synthetic.Ran.Count==3,"Ui_RedoRestoresWithoutRunningAgain");
            check(File.Exists(guide)&&view.LastGuide==guide&&File.ReadAllText(guide).Contains("regenerada tras deshacer o rehacer",StringComparison.Ordinal)&&
                File.ReadAllText(guide).Contains("Perfil: "+d.Name+" · perfil de usuario",StringComparison.Ordinal),"Ui_RedoWritesTheLevelGuideAgain");

            // Cancelling a run changes nothing; leaving is refused while it runs.
            view.MakePlan();var current=Files(f);int count=f.Session.History.Read().Entries.Count;
            synthetic.Gate=new TaskCompletionSource();
            var running=view.ApplyAsync();Pump();
            check(view.Running&&!view.ConfirmLeave()&&view.CancelButton is {Visibility:Visibility.Visible,IsEnabled:true},"Ui_LeavingIsRefusedWhileApplyingAndCancelIsOffered");
            // While it runs: every control that could replace, edit, save, remove, plan or start something else is disabled...
            Layout(view,1280,800);
            check(view.SideActions is {IsEnabled:false}&&!view.LibraryList.IsEnabled&&view.DetailTabs!.SelectedIndex==3&&view.DetailTabs.Items.OfType<TabItem>().Take(3).All(t=>!t.IsEnabled)&&
                  view.Tabs.Items.OfType<TabItem>().Skip(1).All(t=>!t.IsEnabled)&&view.PlanButton is {IsEnabled:false}&&
                  Buttons(view).Where(b=>!ReferenceEquals(b,view.CancelButton)&&b.IsVisible).All(b=>!b.IsEnabled),"Ui_RunningDisablesEverythingButCancel");
            // ...and the actions themselves are refused, whatever calls them.
            var shown=view.Current;string shownSha=shown!.Integrity.DocumentSha256;var libraryBefore=Directory.GetFiles(root,"*",SearchOption.AllDirectories).Select(Sha).ToArray();
            var appsBefore=ProfileApplications.List(f.Session);
            view.CreateFromHistory();view.ImportPath(source);view.SaveDraft();view.MakePlan();view.SetSelection([G(3)]);view.Toggle(G(1),false);
            view.Edit(x=>ProfileEditing.Metadata(x,"Otro","","",Now),"x");view.ExportTo(shown,Path.Combine(root,"durante"+ProfileV2.Extension));
            var second=view.ApplyAsync();Wait(view.UndoOrRedo(appsBefore[0]));
            check(ReferenceEquals(view.Current,shown)&&view.Current!.Integrity.DocumentSha256==shownSha&&view.Selection.Count==3&&view.Running&&
                  second.IsCompleted&&second.Result is null&&Directory.GetFiles(root,"*",SearchOption.AllDirectories).Select(Sha).SequenceEqual(libraryBefore)&&
                  Same(current,Files(f))&&f.Session.History.Read().Entries.Count==count&&view.StatusText.Contains("aplicación en curso"),"Ui_RunningRefusesEveryOtherAction");
            view.CancelButton!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            check(Wait(running) is null&&Same(current,Files(f))&&f.Session.History.Read().Entries.Count==count&&view.StatusText.Contains("cancelada"),"Ui_CancellingLeavesTheProjectUnchanged");
            Layout(view,1280,800);
            check(Idle(view)&&ProfileApplications.List(f.Session).Count==appsBefore.Count,"Ui_ControlsRecoverAfterCancel");
            synthetic.Gate=null;

            // A blocked plan explains why; nothing runs.
            view.SetSelection([G(3)]);
            var withUnknownSeed=Doc(new(DrSeed.Scheme,ProfileV2.Fixed,"5"),[Op(5,"moves.randomize","derived",Banner)]);
            var blockedPlan=ProfileRunner.Plan(withUnknownSeed,f.Session,new(){Master=6},executors);
            check(!blockedPlan.Executable&&blockedPlan.Problems.Any(x=>x.Code=="seed-fixed"),"Ui_FixedSeedRefusesAnotherMasterInThePlan");
            var other=Doc(PerRun,[Op(1,"moves.randomize","derived",Banner) with {Requires=["game:xy"]}],family:"XY");
            string xyPath=Path.Combine(root,"..","p15-xy-"+Guid.NewGuid().ToString("N")+ProfileV2.Extension);ProfileV2.Save(other,xyPath);
            view.ImportPath(xyPath);Layout(view,1280,800);
            check(!view.Compatibility(view.Current!).Compatible&&view.PlanButton is {IsEnabled:false}&&Texts(view).Any(t=>t.Contains("no aplicarlo aquí")),
                "Ui_OtherGameProfileCanBeReviewedButNotApplied");
            SelectTab(view,0);Layout(view,1280,800);Capture(view,1280,800,"perfiles-otro-juego");
            File.Delete(xyPath);File.Delete(source);

            // Created from the history: the profile of what was applied, with its recorded seeds.
            view.CreateFromHistory();Layout(view,1280,800);
            check(view.Current is {} fromHistory&&fromHistory.Provenance.SourceFormat=="history-v3"&&fromHistory.Operations.Length==3&&view.Dirty,"Ui_CreateFromHistoryShowsTheAppliedOperations");
            SelectTab(view,1);Layout(view,1280,800);var opsGrid=Descendants<DataGrid>(view).First();opsGrid.SelectedIndex=0;Layout(view,1280,800);
            check(Texts(view).Any(t=>t.Contains("Configuración: ")),"Ui_OperationDetailShowsRequirementsAndConfiguration");Capture(view,1280,800,"perfiles-operaciones");opsGrid.SelectedIndex=-1;
            SelectTab(view,2);Layout(view,1280,800);Capture(view,1280,800,"perfiles-semillas");
            foreach(var (w,h) in new[]{(1093,614),(1536,864)})
            {
                foreach(int tab in new[]{0,1,2,3})
                {
                    SelectTab(view,tab);Layout(view,w,h);
                    var issues=VisualAudit.Inspect(view).ToArray();
                    check(issues.Length==0,$"Ui_NoClippingAt{w}x{h}Tab{tab} "+string.Join(" | ",issues));
                }
            }
            SelectTab(view,1);Capture(view,1093,614,"perfiles-operaciones-pequena");
            view.SaveDraft();

            // Exporting writes only the chosen file and round-trips through the strict reader.
            string exported=Path.Combine(root,"..","p15-export-"+Guid.NewGuid().ToString("N")+ProfileV2.Extension);
            view.ExportTo(view.Current!,exported);
            check(ProfileV2.Load(exported).Integrity.DocumentSha256==view.Current!.Integrity.DocumentSha256&&!File.ReadAllText(exported).Contains(f.Root.Replace("\\","\\\\")),"Ui_ExportIsPortable");
            File.Delete(exported);
        }
        finally{Directory.Delete(root,true);}
        MainWindowRoute(check);
        ProductionExecutors(check);
    }

    /// <summary>The manager with the production registry: a converted Global Template runs through the legacy engine executor.</summary>
    private static void ProductionExecutors(Action<bool,string> check)
    {
        using var f=Project(GameVersion.USUM);
        string root=Temp("prod");
        try
        {
            var view=new ProfileManagerView(f.Session,new GlobalTemplateView(f.Session),null,new ProfileLibrary(Path.Combine(root,"lib")),null,()=>Now);
            // An engine failure (the shiny patch needs a real code.bin) is reported and changes nothing.
            var shiny=GlobalTemplateDocument.Empty("USUM",7);ShinyRateTemplate.Capture(shiny,new(333,true));
            string shinyPath=Path.Combine(root,"shiny.json");File.WriteAllText(shinyPath,shiny.ToJson());
            var before=Files(f);int entries=f.Session.History.Read().Entries.Count;
            view.ImportPath(shinyPath);view.MakePlan();
            check(view.LastPlan is {Executable:true}&&Wait(view.ApplyAsync()) is null&&view.StatusText.Contains("El proyecto no cambió")&&Same(before,Files(f))&&f.Session.History.Read().Entries.Count==entries,
                "Production_EngineFailureIsReportedAndChangesNothing");
            check(Idle(view),"Production_ControlsRecoverAfterFailure");
            // A converted recipe runs through the legacy engine executor of the default registry.
            var moves=GlobalTemplateDocument.Empty("USUM",7);NativeMasterBatchBridge.Capture(moves,new MasterBatchState(BatchAction.MoveRandomize,new(){MoveTypes=true},0),7);
            moves.SetSection("Actions",new JsonArray(new JsonObject{["Id"]="moves.randomize",["Parameters"]=new JsonObject()}));
            string path=Path.Combine(root,"movimientos.json");File.WriteAllText(path,moves.ToJson());
            view.ImportPath(path);view.MakePlan();
            check(view.LastPlan is {Executable:true}&&Same(before,Files(f)),"Production_ConvertedRecipePlansWithTheDefaultExecutors "+string.Join(" | ",view.LastPlan?.Problems.Select(p=>p.Code+": "+p.Message)??[]));
            // P2.2-G: a guide that cannot be written (a folder holds its name) never fails the application.
            string blocked=LevelGuide.ProjectPath(f.Session.ProjectRoot);if(File.Exists(blocked))File.Delete(blocked);Directory.CreateDirectory(blocked);
            var report=Wait(view.ApplyAsync());
            check(report is not null&&!Same(before,Files(f))&&ProfileApplications.List(f.Session).Single().Applied,"Production_ConvertedRecipeAppliesThroughTheLegacyEngine "+view.StatusText);
            check(report is not null&&view.LastReport==report&&view.LastGuide is null&&view.LastGuideError is {Length:>0}&&Directory.Exists(blocked),
                "Production_AGuideFailureLeavesTheApplicationApplied");
            Directory.Delete(blocked);
            Wait(view.UndoOrRedo(ProfileApplications.List(f.Session).Single()));
            check(Same(before,Files(f)),"Production_UndoRestoresTheProject");
        }
        finally{Directory.Delete(root,true);}
    }

    /// <summary>
    /// P1.7: data of earlier versions in the manager. A history whose entries describe no operation (every entry before Historial V3) is refused
    /// with the way to the classic recipe, and nothing changes; a recipe file with its CSV beside it is imported with that CSV.
    /// </summary>
    private static void Earlier(Action<bool,string> check)
    {
        using var f=Project(GameVersion.USUM);
        string root=Temp("earlier");
        try
        {
            string banner=Path.Combine(f.Root,Banner.Replace('/','\\'));byte[] was=File.ReadAllBytes(banner);byte[] now=(byte[])was.Clone();now[0]^=0x5A;
            f.Session.History.Commit([new FileChange(banner,was,now)],"Editor anterior","Cambio sin describir",[],new Dictionary<string,string>{{"Scope","All"}});
            var before=Files(f);int entries=f.Session.History.Read().Entries.Count;
            var view=new ProfileManagerView(f.Session,new GlobalTemplateView(f.Session),null,new ProfileLibrary(Path.Combine(root,"biblioteca")),null,()=>Now);
            Layout(view,1280,800);
            // In automated checks the error dialog throws instead of showing; the status line was written before it, as the user sees it.
            string? dialog=null;
            try{Buttons(view).First(b=>b.Content as string=="Crear desde el historial").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
            catch(InvalidOperationException e)when(e.Message.StartsWith("Perfiles:",StringComparison.Ordinal)){dialog=e.Message;}
            Pump();
            check(dialog is not null&&dialog.Contains("«Cargar»")&&view.Current is null&&view.StatusText.Contains("entry-undescribed")&&view.StatusText.Contains("«Receta clásica (Global Template)»")&&
                  Same(before,Files(f))&&f.Session.History.Read().Entries.Count==entries,"Ui_EarlierHistoryRefusedWithTheClassicWay");
            Capture(view,1280,800,"perfiles-historial-anterior");

            string csv="Entry,Pokemon,HP\n1,,90\n";byte[] csvBytes=Encoding.UTF8.GetBytes(csv);
            var gt=GlobalTemplateDocument.Empty("USUM",7);
            NativeMasterBatchBridge.Capture(gt,new MasterBatchState(BatchAction.MoveRandomize,new(){MoveTypes=true},0),7);
            gt.SetSection("Actions",new JsonArray(new JsonObject{["Id"]="moves.randomize",["Parameters"]=new JsonObject()}));
            gt.SetSection("Assets",new JsonArray(new JsonObject{["Role"]="pokemon-stats",["FileName"]="stats.csv",["Sha256"]=ProjectHistory.Hash(csvBytes)}));
            string folder=Path.Combine(root,"recetas");Directory.CreateDirectory(folder);string recipe=Path.Combine(folder,"receta anterior.json");
            File.WriteAllText(recipe,gt.ToJson(),new UTF8Encoding(false));File.WriteAllBytes(Path.Combine(folder,"stats.csv"),csvBytes);
            byte[] bytes=File.ReadAllBytes(recipe);
            view.ImportPath(recipe);Layout(view,1280,800);
            check(view.Current is {} d&&d.Embedded.ContainsKey(ProjectHistory.Hash(csvBytes))&&view.Selection.Count==d.Operations.Length&&d.Operations.All(o=>o.Coverage.Omitted.All(x=>!x.What.StartsWith("dependency:",StringComparison.Ordinal)))&&
                  view.Snapshot().Notes.Any(n=>n.Contains("stats.csv",StringComparison.Ordinal))&&File.ReadAllBytes(recipe).AsSpan().SequenceEqual(bytes)&&Same(before,Files(f)),
                  "Ui_RecipeImportedWithTheCsvBesideIt");
            Capture(view,1280,800,"perfiles-receta-anterior");
        }
        finally{try{Directory.Delete(root,true);}catch(IOException){}}
    }

    private static void MainWindowRoute(Action<bool,string> check)
    {
        using var f=Project(GameVersion.USUM);
        var main=new MainWindow{ShowInTaskbar=false,ShowActivated=false,Left=-32000,Top=-32000};
        try
        {
            main.Show();main.LoadProject(f.Session);main.ChooseExperience(false);
            var button=(Button)main.FindName("GlobalTemplateButton");
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));Pump();
            var hosted=((ContentControl)main.FindName("SectionHost")).Content;
            check(hosted is ProfileManagerView {Recipes:GlobalTemplateView}&&button.Content?.ToString()?.Contains("Perfiles")==true,"Ui_NavigationOpensTheManagerWithTheClassicRecipeInside");
        }
        finally{main.Close();}
    }

    // ---- official catalog (P2.2-D) ---------------------------------------------------------------------------------------

    private static readonly (GameVersion Version,ulong Title,string File)[] OfficialTitles=
    [
        (GameVersion.XY,0x0004000000055D00UL,"OF-03.XY.X.drprofile.json"),(GameVersion.XY,0x0004000000055E00UL,"OF-03.XY.Y.drprofile.json"),
        (GameVersion.ORAS,0x000400000011C400UL,"OF-03.ORAS.OR.drprofile.json"),(GameVersion.ORAS,0x000400000011C500UL,"OF-03.ORAS.AS.drprofile.json"),
        (GameVersion.SM,0x0004000000164800UL,"OF-03.SM.drprofile.json"),(GameVersion.SM,0x0004000000175E00UL,"OF-03.SM.drprofile.json"),
        (GameVersion.USUM,0x00040000001B5000UL,"OF-03.USUM.US.drprofile.json"),(GameVersion.USUM,0x00040000001B5100UL,"OF-03.USUM.UM.drprofile.json"),
    ];
    /// <summary>A project whose NCCH header names <paramref name="title"/>, as an extraction leaves it; none when null.</summary>
    private static Fixture Titled(GameVersion version,ulong? title)
    {
        var f=Project(version);
        if(title is {} t)File.WriteAllBytes(Path.Combine(f.Root,"HeaderNCCH0.bin"),ProfileGameplayChecks.Ncch(t));
        return f;
    }
    private static ProfileManagerView Manager(Fixture f,ProfileLibrary library,ProfileExecutorRegistry? executors=null,OfficialCatalogState? catalog=null)=>
        new(f.Session,new GlobalTemplateView(f.Session),null,library,executors,()=>Now,catalog);

    /// <summary>
    /// P2.2-D: the catalog shipped in the application (embedded byte for byte), the «Oficiales» section for each title, read-only display,
    /// «Duplicar para editar», a catalog of another version, the reduced warning, add-ons with conflicts and variants, and a run through
    /// the same runner as a user profile. Synthetic projects; the real catalog plans and runs on extraction copies outside this suite.
    /// </summary>
    private static void Officials(Action<bool,string> check)
    {
        string root=Temp("official");
        try
        {
            void Guard(string name,Action body){try{body();}catch(Exception e){check(false,name+": "+e.GetType().Name+" "+e.Message);}}
            Guard("Official_Resources",()=>OfficialResources(check));
            Guard("Official_Titles",()=>OfficialSelectionPerTitle(check,root));
            Guard("Official_ReadOnly",()=>OfficialReadOnlyAndDuplicate(check,root));
            Guard("Official_Version",()=>OfficialOtherVersion(check,root));
            Guard("Official_Synthetic",()=>OfficialSyntheticRun(check,root));
        }
        finally{try{Directory.Delete(root,true);}catch(IOException){}}
    }

    private static void OfficialResources(Action<bool,string> check)
    {
        var shipped=OfficialCatalogResources.Current;
        check(shipped.Catalog is not null&&shipped.Code is null,"Official_EmbeddedCatalogLoads "+shipped.Code+" "+shipped.Error);
        if(shipped.Catalog is null)return;
        var entries=shipped.Catalog.Manifest.Profiles.SelectMany(p=>p.Families).SelectMany(x=>x.Documents).ToArray();
        int expected=OfficialCatalogAuthoring.Profiles.Sum(p=>p.Docs.Length)+SwitchOfficialAuthoring.Profiles.Length+NdsOfficialAuthoring.Profiles.Length;
        check(entries.Length==expected&&entries.All(e=>OfficialCatalogResources.Read(e.File) is {} b&&Convert.ToHexString(SHA256.HashData(b))==e.Sha256),
            "Official_EmbeddedDocumentsHaveTheManifestFingerprints ("+entries.Length+")");
        var names=OfficialCatalogResources.Names;
        check(names.SequenceEqual(entries.Select(e=>e.File).Append(OfficialCatalog.ManifestFile).Order(StringComparer.Ordinal)),"Official_OnlyTheCatalogIsEmbedded ("+string.Join(", ",names)+")");
        string? folder=OfficialCatalogRuntimeChecks.CatalogFolder();
        check(folder is not null&&names.All(n=>File.ReadAllBytes(Path.Combine(folder,n)).AsSpan().SequenceEqual(OfficialCatalogResources.Read(n))),"Official_EmbeddedBytesAreTheRepositoryFiles");
        check(OfficialCatalogResources.Read("no-existe.json") is null,"Official_AnAbsentResourceIsNull");
    }

    /// <summary>The section of the manager chooses the document of every title from the project's NCCH header (D-03 c).</summary>
    private static void OfficialSelectionPerTitle(Action<bool,string> check,string root)
    {
        int n=0;
        foreach(var (version,title,file) in OfficialTitles)
        {
            using var f=Titled(version,title);
            var view=Manager(f,new ProfileLibrary(Path.Combine(root,"t"+n++)));Layout(view,1280,800);
            var only=view.Officials.SingleOrDefault(o=>o.Key=="OF-03");
            check(only is {Key:"OF-03",Problem:null}&&only.Selection?.Entry.File==file&&view.OfficialNotice.Length==0&&view.Current is null,
                $"Official_Title{title:X16}SelectsItsDocumentInTheManager ({only?.Selection?.Entry.File??only?.Problem})");
            // P2.2-I: every profile of the catalog is listed with the document of its title.
            var keys=OfficialCatalogAuthoring.Profiles.Select(p=>p.Key).ToArray();
            check(view.Officials.Select(o=>o.Key).SequenceEqual(keys)&&view.Officials.All(o=>o.Problem is null&&o.Selection is {} chosen&&(!OfficialCatalog.Titles.TryGetValue(title,out var known)||chosen.Entry.Titles.Contains(known.Title))),
                $"Official_Title{title:X16}ListsEveryProfileWithItsDocument ("+string.Join(", ",view.Officials.Select(o=>o.Key+"="+(o.Selection?.Entry.File??o.Problem)))+")");
        }
        using var bare=Titled(GameVersion.USUM,null);
        var unknown=Manager(bare,new ProfileLibrary(Path.Combine(root,"t-bare")));
        unknown.OpenOfficial("OF-03");
        check(unknown.Officials.Single(o=>o.Key=="OF-03") is {Selection:null,Problem:{Length:>0}}&&unknown.Officials.All(o=>o.Problem is {Length:>0})&&unknown.Current is null&&unknown.StatusText.Contains("No se puede abrir"),
            "Official_WithoutATitleThePerTitleDocumentIsNotGuessed");
    }

    private static void OfficialReadOnlyAndDuplicate(Action<bool,string> check,string root)
    {
        using var f=Titled(GameVersion.USUM,0x00040000001B5100UL);
        var library=new ProfileLibrary(Path.Combine(root,"dup"));
        var view=Manager(f,library);Layout(view,1280,800);
        // As the app hosts it in a 1093×614 window: about 423 high once the frame takes its part, nothing open, «Oficiales» listed and an empty
        // library. The folder row («Abrir carpeta») and the lists must fit without clipping (CI of #205).
        // 350 is tighter than the app's frame: the sections above must give way, never the folder row.
        var folderButton=Buttons(view).First(b=>b.Content as string=="Abrir carpeta");
        foreach(var (w,h) in new[]{(1093,614),(1093,423),(1093,350)})
        {
            Layout(view,w,h);var framed=VisualAudit.Inspect(view).ToArray();
            double bottom=folderButton.TransformToAncestor(view).Transform(new Point(0,folderButton.ActualHeight)).Y;
            check(view.OfficialList.Visibility==Visibility.Visible&&bottom<=h+0.5&&framed.Length==0,
                $"Official_FolderRowFitsWithTheOfficialsAt{w}x{h} (bottom {bottom:0.#}) "+string.Join(" | ",framed));
        }
        Layout(view,1280,800);
        var before=Files(f);int entries=f.Session.History.Read().Entries.Count;
        view.OpenOfficial("OF-03");Layout(view,1280,800);
        var shown=view.Current;var official=view.CurrentOfficial;
        check(official?.Entry.File=="OF-03.USUM.UM.drprofile.json"&&shown is not null&&!view.Dirty&&view.Selection.SetEquals(official.Selection)&&Same(before,Files(f))&&
              f.Session.History.Read().Entries.Count==entries,"Official_OpensReadOnlyWithTheCatalogSelectionAndWritesNothing");
        if(shown is null||official is null)return;
        string[] labels=Buttons(view).Select(b=>b.Content as string??"").ToArray();
        check(labels.Contains("Duplicar para editar")&&!labels.Any(l=>l is "Guardar en la biblioteca" or "Guardar cambios" or "Duplicar" or "Exportar…" or "Exportar como Global Template…" or "Retirar de la biblioteca…"),
            "Official_OnlyDuplicateForEditingIsOffered ("+string.Join(", ",labels.Where(l=>l.Length>0))+")");
        check(!Descendants<TextBox>(view).Any()&&Texts(view).Any(t=>t=="Oficial · solo lectura")&&Texts(view).Any(t=>t.Contains("Completo: incluye todas las piezas")),"Official_SummaryHasNoEditableField");
        Capture(view,1280,800,"perfiles-oficial");
        SelectTab(view,1);Layout(view,1280,800);
        var grid=Descendants<DataGrid>(view).First();string[] opLabels=Buttons(view).Select(b=>b.Content as string??"").ToArray();
        check(grid.Columns[0].IsReadOnly&&!opLabels.Any(l=>l is "Marcar todas" or "Desmarcar todas" or "Quitar del perfil…"),"Official_OperationsCannotBeTickedRemovedOrRenamed");
        Capture(view,1280,800,"perfiles-oficial-operaciones");
        string sha=shown.Integrity.DocumentSha256;var selection=view.Selection.ToArray();
        view.SaveDraft();view.Edit(x=>ProfileEditing.Metadata(x,"Otro","","",Now),"x");view.Toggle(selection[0],false);view.SetSelection([]);
        check(ReferenceEquals(view.Current,shown)&&view.Current!.Integrity.DocumentSha256==sha&&view.Selection.SetEquals(selection)&&library.List().Count==0&&!view.Dirty&&view.StatusText.Contains("solo lectura"),
            "Official_EditsSavesAndSelectionChangesAreRefused");
        foreach(var (w,h) in new[]{(1093,614),(1536,864)})
            foreach(int tab in new[]{0,1,2,3})
            {
                SelectTab(view,tab);Layout(view,w,h);
                var issues=VisualAudit.Inspect(view).ToArray();
                check(issues.Length==0,$"Official_NoClippingAt{w}x{h}Tab{tab} "+string.Join(" | ",issues));
            }
        SelectTab(view,3);Capture(view,1280,800,"perfiles-oficial-aplicar");

        var copy=view.DuplicateOfficial();Layout(view,1280,800);
        check(copy is not null&&copy.Id!=shown.Id&&copy.Provenance.DuplicatedFrom==shown.Id&&copy.Name==shown.Name+" (copia)"&&library.Contains(copy)&&view.Entries.Count==1&&
              view.CurrentOfficial is null&&!view.Dirty&&view.Current?.Id==copy.Id&&view.Selection.SetEquals(official.Selection),"Official_DuplicateSavesAUserCopyWithANewIdentity");
        var catalog=OfficialCatalogResources.Current.Catalog!;
        check(copy is not null&&catalog.Official(copy) is null&&catalog.Official(shown) is not null&&catalog.Documents[official.Entry.File].Integrity.DocumentSha256==sha,
            "Official_TheCopyIsAUserProfileAndTheOfficialDocumentIsUnchanged");
        labels=Buttons(view).Select(b=>b.Content as string??"").ToArray();
        view.Edit(x=>ProfileEditing.Metadata(x,"Mi OF-03","","",Now),"ok");
        check(labels.Contains("Guardar cambios")&&labels.Contains("Retirar de la biblioteca…")&&view.Current?.Name=="Mi OF-03"&&view.Dirty,"Official_TheCopyCanBeEdited");
        check(Same(before,Files(f))&&f.Session.History.Read().Entries.Count==entries,"Official_DuplicatingChangesNeitherTheProjectNorItsHistory");
    }

    private static void OfficialOtherVersion(Action<bool,string> check,string root)
    {
        using var f=Titled(GameVersion.USUM,0x00040000001B5100UL);
        var state=OfficialCatalogResources.Load("0.0.0-otra");
        check(state is {Catalog:null,OtherVersion:true},"Official_ACatalogOfAnotherVersionDoesNotLoad ("+state.Code+")");
        var view=Manager(f,new ProfileLibrary(Path.Combine(root,"ver")),catalog:state);view.SourceTabs.SelectedIndex=1;Layout(view,1280,800);
        check(view.Officials.Count==0&&view.OfficialNotice.Contains("no corresponde a esta versión")&&Texts(view).Any(t=>t.Contains("no corresponde a esta versión")),
            "Official_AnotherVersionIsExplainedInOneLine");
        check(view.SourceTabs.Items.OfType<System.Windows.Controls.TabItem>().Select(t=>t.Header as string).SequenceEqual(["Mi biblioteca","Oficiales"])&&view.SourceTabs.ActualHeight>300,"Official_LibraryAndOfficialsAreTabsOfTheSameHeight");
        Capture(view,1280,800,"perfiles-oficial-otra-version");
        view.OpenOfficial("OF-03");
        check(view.Current is null&&view.LastPlan is null&&view.StatusText.Contains("no está disponible"),"Official_AnotherVersionCannotRun");
        var broken=Manager(f,new ProfileLibrary(Path.Combine(root,"rota")),catalog:new OfficialCatalogState(null,"document-altered","La huella no coincide."));
        check(broken.Officials.Count==0&&broken.OfficialNotice.Contains("No se pudo cargar el catálogo (document-altered)"),"Official_ALoadFailureIsShownAndTheManagerWorks");
    }

    /// <summary>The synthetic catalog: a reduced family warns first; add-ons show and enforce their conflicts and variants; a run uses the runner.</summary>
    private static void OfficialSyntheticRun(Action<bool,string> check,string root)
    {
        var catalog=OfficialCatalogChecks.SyntheticState();
        using(var f=Titled(GameVersion.SM,0x0004000000164800UL))
        {
            var synthetic=new Synthetic();var executors=new ProfileExecutorRegistry([synthetic]);
            var view=Manager(f,new ProfileLibrary(Path.Combine(root,"sm")),executors,catalog);Layout(view,1280,800);
            check(view.Officials.Select(o=>o.Key).SequenceEqual(["OF-90"])&&view.Officials[0].Selection is {Reduced:true},"Official_AReducedFamilyIsListed");
            view.OpenOfficial("OF-90");Layout(view,1280,800);
            string? first=view.CurrentOfficial?.Warnings.FirstOrDefault();
            check(first is not null&&first.Contains("reducido")&&first.Contains("Player Level Caps")&&Texts(view).FirstOrDefault(t=>t.StartsWith("⚠",StringComparison.Ordinal))=="⚠  "+first&&
                  Texts(view).Any(t=>t.StartsWith("Reducido",StringComparison.Ordinal)),"Official_ReducedIsTheFirstWarning");
            Capture(view,1280,800,"perfiles-oficial-reducido");
            var before=Files(f);
            view.MakePlan();var plan=view.LastPlan;
            check(plan is {Executable:true,Master:not null}&&Same(before,Files(f)),"Official_PlansThroughTheRunnerWithANewSeed"+(plan is null?"":" "+string.Join(" | ",plan.Problems.Select(p=>p.Code+": "+p.Message))));
            if(plan?.Master is not {} master)return;
            SelectTab(view,3);Layout(view,1280,800);
            check(Texts(view).Any(t=>t.Contains("Semilla de la aplicación: "+DrSeed.Format(master))),"Official_TheSeedIsShownInThePlan");
            var report=Wait(view.ApplyAsync());
            var app=ProfileApplications.List(f.Session).SingleOrDefault();
            check(report is not null&&report.Master==DrSeed.Format(master)&&synthetic.Ran.SequenceEqual(plan.Operations.Select(o=>o.Id))&&app?.ProfileId==view.CurrentOfficial?.Document.Id&&
                  !Same(before,Files(f))&&view.CurrentOfficial is not null&&Idle(view),"Official_RunsLikeAUserProfile");
            var masters=f.Session.History.ReadExtended().Applications.Values.Where(a=>a.ProfileId==app?.ProfileId).Select(a=>a.Master).ToArray();
            check(report is not null&&masters.SequenceEqual([report.Master]),"Official_TheSeedIsRecordedInTheHistory");
            // P2.2-J: the family's default warning is shown after the reduced state; the guide names the catalog and the add-ons chosen.
            check(view.CurrentOfficial?.Warnings is [_,OfficialCatalogChecks.FamilyWarning,..]&&Texts(view).Contains("⚠  "+OfficialCatalogChecks.FamilyWarning),"Official_TheFamilyWarningIsShown (format 2)");
            check(view.LastGuide is {} written&&File.ReadAllText(written) is var text&&text.Contains("catálogo oficial 2026.12-synthetic",StringComparison.Ordinal)&&
                text.Contains("Complementos: ninguno",StringComparison.Ordinal),"Official_TheLevelGuideNamesTheCatalogAndTheAddons");
            var reopened=Manager(f,new ProfileLibrary(Path.Combine(root,"sm")),executors,catalog);reopened.Restore(view.Snapshot());Layout(reopened,1280,800);
            check(reopened.CurrentOfficial?.Profile.Key=="OF-90"&&!reopened.Dirty&&reopened.LastReport==report,"Official_StateSurvivesTheProjectReload");
            view.MakePlan();
            check(view.LastPlan?.Master is {} again&&again!=master,"Official_EveryRunDrawsANewSeed");
        }
        using(var f=Titled(GameVersion.USUM,0x00040000001B5000UL))
        {
            var view=Manager(f,new ProfileLibrary(Path.Combine(root,"us")),new ProfileExecutorRegistry([new Synthetic()]),catalog);
            view.OpenOfficial("OF-90");Layout(view,1280,800);
            var s=view.CurrentOfficial;
            check(s is {Reduced:false,Addons.Count:0}&&s.Entry.File=="OF-90.USUM.US.drprofile.json"&&Texts(view).Any(t=>t.Contains("Incompatible con: «Combates inversos»"))&&
                  Texts(view).Any(t=>t.StartsWith("Variante",StringComparison.Ordinal)&&t.Contains("sustituye"))&&Descendants<CheckBox>(view).Count(c=>c.Content is string)==4,
                  "Official_AddonsShowTheirConflictsAndVariants");
            Capture(view,1280,800,"perfiles-oficial-complementos");
            if(s is null)return;
            view.SetAddons(["boss-moves","inverse"]);Layout(view,1280,800);
            check(view.CurrentOfficial!.Addons.Count==0&&view.StatusText.Contains("addons-conflict")&&view.Selection.SetEquals(s.Selection),"Official_ConflictingAddonsAreRefused");
            view.SetAddons(["inverse"]);Layout(view,1280,800);
            check(view.CurrentOfficial!.Addons.SequenceEqual(["inverse"])&&view.Selection.Contains(OfficialCatalog.OperationId("OF-90","inverse"))&&
                  view.CurrentOfficial.Warnings.Any(w=>w.Contains("H-03"))&&Texts(view).Any(t=>t.Contains("H-03")),"Official_AnAddonAddsItsOperationsAndItsWarning");
            view.SetAddons(["random-types","random-abilities"]);Layout(view,1280,800);
            check(view.Selection.Contains(OfficialCatalog.OperationId("OF-90","personal-types-abilities"))&&!view.Selection.Contains(OfficialCatalog.OperationId("OF-90","personal")),
                "Official_AVariantReplacesItsBase");
            view.MakePlan();
            check(view.LastPlan is {Executable:true},"Official_AVariantPlans");
            Wait(view.ApplyAsync());
            check(view.LastGuide is {} guide&&File.ReadAllText(guide).Contains("Complementos: Tipos aleatorios, Habilidades aleatorias",StringComparison.Ordinal)||
                view.LastGuide is {} g2&&File.ReadAllText(g2).Contains("Complementos: Habilidades aleatorias, Tipos aleatorios",StringComparison.Ordinal),
                "Official_TheLevelGuideListsTheAddonsChosen");
        }
        OfficialBatch(check,root,catalog);
    }

    /// <summary>
    /// P2.2-J: Batch with an official profile, on the synthetic catalog. «Oficiales» lists the project's profiles; choosing one takes its
    /// default selection read-only, the add-ons change it as in the manager (a refused combination keeps it), every batch draws a new seed
    /// unless one is given, and each ROM's level guide names the catalog and the add-ons.
    /// </summary>
    private static void OfficialBatch(Action<bool,string> check,string root,OfficialCatalogState catalog)
    {
        using var f=Titled(GameVersion.USUM,0x00040000001B5000UL);
        var view=new ProfileBatchView(f.Session,new ProfileLibrary(Path.Combine(root,"batch-lib")),new ProfileExecutorRegistry([new Synthetic()]),ProfileBatchChecks.FakeRebuild,catalog);
        Layout(view,1280,860);
        check(view.Officials.Select(o=>o.Profile.Key).SequenceEqual(["OF-90"])&&view.Officials[0].Entry.File=="OF-90.USUM.US.drprofile.json","Batch_OfficialsListsTheProjectsProfiles");
        view.ShowOfficial(view.Officials[0]);Layout(view,1280,860);
        var s=view.CurrentOfficial!;
        check(view.Selection.SetEquals(s.Selection)&&!view.NewSeeds.IsEnabled&&view.MasterBox.Text.Length==0&&
            Descendants<CheckBox>(view).Where(c=>c.Tag is string).All(c=>!c.IsEnabled),"Batch_AnOfficialProfileIsReadOnlyWithItsDefaultSelection");
        view.SetAddons(["boss-moves","inverse"]);
        check(view.CurrentOfficial!.Addons.Count==0&&view.StatusText.Contains("addons-conflict"),"Batch_ConflictingAddonsAreRefused");
        view.SetAddons(["inverse"]);Layout(view,1280,860);
        check(view.CurrentOfficial!.Addons.SequenceEqual(["inverse"])&&view.Selection.Contains(OfficialCatalog.OperationId("OF-90","inverse"))&&
            Texts(view).Any(t=>t.Contains("H-03")),"Batch_AnAddonAddsItsOperationsAndWarning");
        Capture(view,1280,860,"lote-oficial");
        view.DestinationBox.Text=Path.Combine(root,"batch-out");view.CountBox.Text="2";
        Wait(view.PlanAsync());
        var plan=view.LastPlan;
        check(plan is {Executable:true}&&plan.Request.Official is {} o&&o.Selection.Addons.SequenceEqual(["inverse"])&&plan.Request.Master is null&&
            plan.Roms.All(r=>r.Plan.Operations.Select(x=>x.Id).ToHashSet().SetEquals(view.Selection)),"Batch_PlansTheOfficialSelectionWithANewSeed");
        Wait(view.PlanAsync());
        check(view.LastPlan is {} again&&plan is not null&&again.Master!=plan.Master,"Batch_EveryOfficialBatchDrawsANewSeed");
        Wait(view.BuildAsync());
        var guides=view.LastResult?.Roms.Select(r=>r.LevelGuide).ToArray()??[];
        check(guides.Length==2&&guides.All(g=>g is not null&&File.ReadAllText(g) is var t&&t.Contains("catálogo oficial 2026.12-synthetic",StringComparison.Ordinal)&&
            t.Contains("Complementos: Combates inversos",StringComparison.Ordinal)),"Batch_EachRomsLevelGuideNamesTheCatalogAndTheAddons");
    }

    /// <summary>
    /// P2.2-D on real extractions (outside the CI): for each title and each profile of the catalog (P2.2-I: the eight of 2026.12-of05, one
    /// after the other), a copy of its clean extraction is opened in the manager, which must list the profile with the title's document; the profile is opened read-only, planned and run from the manager (the production executors, a new
    /// seed) with complete coverage, its application and seed are in the history, and «Duplicar para editar» saves a user copy in a library of
    /// the work folder. Each copy is deleted afterwards; the originals are only read.
    /// </summary>
    internal static void Real(string work,IReadOnlyList<(string Title,string Source)> sources,Action<bool,string> check,Action<string> note)
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        if(Application.Current is null){var app=new App();app.InitializeComponent();WpfTestHost.SuppressStartup();}
        StudioDialog.AutomatedChecks=true;
        var catalog=OfficialCatalogResources.Current;
        check(catalog.Catalog is not null,"The embedded catalog loads "+catalog.Code+" "+catalog.Error);
        if(catalog.Catalog is null)return;
        Directory.CreateDirectory(work);
        // DR_OFFICIAL_MANAGER_ONLY (keys separated by commas) repeats the pass for some profiles only, after a fix.
        var only=Environment.GetEnvironmentVariable("DR_OFFICIAL_MANAGER_ONLY") is {Length:>0} keys?keys.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries):null;
        if(only is not null)note("DR_OFFICIAL_MANAGER_ONLY="+string.Join(",",only)+": solo esos perfiles.");
        // DR_OFFICIAL_MANAGER_TITLES (X, OR, S, UM, or any of the eight, separated by commas) runs some titles only, to split the pass between processes.
        if(Environment.GetEnvironmentVariable("DR_OFFICIAL_MANAGER_TITLES") is {Length:>0} titles)
        {
            var keep=titles.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries);
            sources=sources.Where(s=>keep.Contains(s.Title)).ToArray();
            note("DR_OFFICIAL_MANAGER_TITLES="+string.Join(",",keep)+": solo esos títulos.");
        }
        foreach(var (title,source) in sources)
            foreach(var profileEntry in catalog.Catalog.Manifest.Profiles.Where(p=>only is null||only.Contains(p.Key)))
            {
                // P2.2-J: the default selection, each add-on of the title's family alone and all of them together, each on its own copy.
                string family=profileEntry.Families.Single(f=>f.Documents.Any(d=>d.Titles.Contains(title))).Family;
                var applicable=profileEntry.Addons.Where(a=>a.Families.Contains(family)).ToArray();
                var addons=applicable.Select(a=>a.Key).ToArray();
                var combinations=new List<string[]>{Array.Empty<string>()};
                // DR_OFFICIAL_MANAGER_DEFAULT=1 (P2.3): the default selection only, for the closing pass over the eight titles.
                if(Environment.GetEnvironmentVariable("DR_OFFICIAL_MANAGER_DEFAULT")=="1")addons=[];
                combinations.AddRange(addons.Select(a=>new[]{a}));
                // All together only when none of them is in conflict with another (OF-03 in USUM declares its two add-ons incompatible).
                if(addons.Length>1&&!applicable.Any(a=>a.Conflicts.Any(addons.Contains)))combinations.Add(addons);
                // DR_OFFICIAL_MANAGER_ALL=1 (P2.4): only the selection with every add-on (the default one when there are none), for a short pass.
                if(Environment.GetEnvironmentVariable("DR_OFFICIAL_MANAGER_ALL")=="1")combinations=[combinations[^1]];
                foreach(var chosen in combinations)RealOne(work,title,source,profileEntry,chosen,catalog.Catalog,check,note);
            }
    }

    private static void RealOne(string work,string title,string source,OfficialProfileEntry profileEntry,string[] chosen,OfficialCatalog catalogLoaded,Action<bool,string> check,Action<string> note)
    {
            {
                string key=profileEntry.Key;
                string expected=profileEntry.Families.SelectMany(f=>f.Documents).Single(d=>d.Titles.Contains(title)).File;
                string suffix=chosen.Length==0?"":"+"+string.Join("+",chosen);
                string copy=Path.Combine(work,title+"-"+key+suffix);
                if(Directory.Exists(copy))throw new IOException("La carpeta de trabajo ya contiene "+copy+".");
                OfficialCatalogAuthoring.CopyTree(source,copy);
                string label=title+" "+key+(chosen.Length==0?"":" ["+string.Join(", ",chosen)+"]");
                try
                {
                    var session=GameProjectSession.Open(copy,false);
                    var library=new ProfileLibrary(Path.Combine(work,"biblioteca-"+title+"-"+key+suffix));
                    var view=new ProfileManagerView(session,new GlobalTemplateView(session),null,library,null,()=>DateTime.UtcNow);
                    Layout(view,1280,800);
                    var choice=view.Officials.SingleOrDefault(o=>o.Key==key);
                    check(choice?.Selection?.Entry.File==expected,label+": «Oficiales» lists "+key+" with "+expected+" (got "+(choice?.Selection?.Entry.File??choice?.Problem??"nothing")+")");
                    if(choice?.Selection is null)return;
                    view.OpenOfficial(key);Layout(view,1280,800);
                    if(chosen.Length>0){view.SetAddons(chosen);Layout(view,1280,800);}
                    var official=view.CurrentOfficial;
                    check(official is not null&&official.Addons.Order(StringComparer.Ordinal).SequenceEqual(chosen.Order(StringComparer.Ordinal)),label+": the add-ons are chosen "+view.StatusText);
                    if(official is null)return;
                    if(official.Warnings.Count>0)note(label+": "+string.Join(" | ",official.Warnings));
                    check(view.CurrentOfficial?.Entry.File==expected&&view.Selection.SetEquals(official.Selection),label+": opened read-only with the catalog selection ("+official.Selection.Count+" operations)");
                    view.MakePlan();var plan=view.LastPlan;
                    check(plan is {Executable:true,Master:not null},label+": plans from the manager"+(plan is null?" "+view.StatusText:" "+string.Join(" | ",plan.Problems.Select(p=>p.Code+": "+p.Message))));
                    if(plan?.Master is not {} master)return;
                    var clock=System.Diagnostics.Stopwatch.StartNew();
                    var report=Wait(view.ApplyAsync(),3600);
                    // A selection that leaves operations of the document out (add-ons, variants) is reported as partial, as any partial selection.
                    bool whole=official.Selection.Count==official.Document.Operations.Length;
                    check(report is not null&&report.Coverage==(whole?"complete":"partial")&&report.Master==DrSeed.Format(master)&&report.Units.Sum(u=>u.Operations.Length)==official.Selection.Count,
                        label+": runs from the manager with "+(whole?"complete":"partial")+" coverage ["+clock.Elapsed.ToString(@"m\:ss")+"] "+(report is null?view.StatusText:string.Join("; ",report.CoverageReasons)));
                    var application=ProfileApplications.List(session).SingleOrDefault();
                    var masters=session.History.ReadExtended().Applications.Values.Where(a=>a.ProfileId==application?.ProfileId).Select(a=>a.Master).ToArray();
                    check(application is {Applied:true}&&application.ProfileId==official.Document.Id&&report is not null&&masters.SequenceEqual([report.Master]),label+": the application and its seed are in the history");
                    if(report is not null)note(label+": "+report.Units.Count+" steps, "+report.Units.Sum(u=>u.Files.Length)+" files, seed "+report.Master+", reproduction "+report.Potential);
                    // P2.2-G: the level guide written beside the project, checked against the saved tables; kept outside the repositories if asked.
                    if(report is not null)
                    {
                        check(view.LastGuideError is null&&view.LastGuide is {} g&&File.Exists(g)&&Path.GetDirectoryName(g)==Path.GetFullPath(copy),label+": the level guide is beside the project "+view.LastGuideError);
                        if(view.LastGuide is {} guide&&File.Exists(guide))
                        {
                            string text=File.ReadAllText(guide);
                            string addonLine="Complementos: "+(chosen.Length==0?"ninguno":string.Join(", ",official.Addons.Select(k=>profileEntry.Addons.Single(a=>a.Key==k).Name)));
                            check(text.Contains("Perfil: "+official.Document.Name+" · catálogo oficial "+catalogLoaded.Manifest.CatalogVersion,StringComparison.Ordinal)&&
                                text.Contains(addonLine,StringComparison.Ordinal)&&text.Contains("Semilla maestra: "+report.Master,StringComparison.Ordinal),label+": the guide names the official profile, its catalog, the add-ons and the seed");
                            LevelGuideChecks.CrossCheck(session,text,check,label);
                            check(!GlobalTemplateApplication.Snapshot(session).Keys.Any(k=>k.Contains("level-caps",StringComparison.OrdinalIgnoreCase)),label+": the guide is not part of RomFS/ExeFS");
                            if(Environment.GetEnvironmentVariable("DR_LEVEL_GUIDE_EVIDENCE") is {Length:>0} evidence)
                            {Directory.CreateDirectory(evidence);File.Copy(guide,Path.Combine(evidence,title+"_"+key+suffix+"_level-caps.txt"),true);}
                        }
                        // P2.2-J: undoing the only profile applied removes the guide; redoing writes it again.
                        // Only what the manager offers: an application without every restore point cannot be undone at once (the button is off).
                        if(chosen.Length==0&&ProfileApplications.List(session).SingleOrDefault() is {Irreversible:{} why})note(label+": no se puede deshacer entera ("+why+").");
                        else if(chosen.Length==0&&ProfileApplications.List(session).SingleOrDefault() is {} applied)
                        {
                            string path=LevelGuide.ProjectPath(session.ProjectRoot);
                            Wait(view.UndoOrRedo(applied),3600);
                            bool removed=!File.Exists(path);
                            Wait(view.UndoOrRedo(ProfileApplications.List(session).Single()),3600);
                            check(removed&&File.Exists(path)&&File.ReadAllText(path).Contains("regenerada tras deshacer o rehacer",StringComparison.Ordinal),label+": undo removes the guide, redo writes it again "+view.StatusText);
                        }
                    }
                    // P2.4 (D-08 by file analysis): the type chart and the CRO/CRR integrity of every application, before the copy is deleted.
                    if(report is not null)Analyse(session,source,label,key is "OF-09" or "OF-10"||chosen.Contains(OfficialCatalogAuthoring.InverseKey),report,check,note);
                    var duplicate=view.DuplicateOfficial();
                    check(duplicate is not null&&duplicate.Provenance.DuplicatedFrom==official.Document.Id&&library.Contains(duplicate)&&catalogLoaded.Official(duplicate) is null&&view.CurrentOfficial is null,
                        label+": «Duplicar para editar» saves a user profile");
                }
                finally{try{Directory.Delete(copy,true);}catch(IOException e){note("No se pudo borrar "+copy+": "+e.Message);}}
            }
    }

    /// <summary>
    /// P2.4, D-08 validated by file analysis instead of play. With the inverse chart chosen, the chart of the copy is the inverse of the
    /// original's at the same place (0 and 2 become 8, 8 becomes 2, 4 stays) and the operation writes only the chart file (and static.crr in
    /// Gen6). For every application: each CRO the profile changed keeps its inline hashes, and static.crr lists the header hash of every CRO.
    /// </summary>
    private static void Analyse(GameProjectSession session,string source,string label,bool inverse,ProfileRunReport report,Action<bool,string> check,Action<string> note)
    {
        string romfs=session.GameConfiguration.RomFS;
        string Original(string path)=>Path.Combine(source,Path.GetRelativePath(session.ProjectRoot,path));
        var cros=Directory.GetFiles(romfs).Where(p=>Path.GetExtension(p).Equals(".cro",StringComparison.OrdinalIgnoreCase)).Order(StringComparer.Ordinal).ToArray();
        var changed=cros.Where(p=>!File.Exists(Original(p))||!File.ReadAllBytes(p).AsSpan().SequenceEqual(File.ReadAllBytes(Original(p)))).ToArray();
        string crrPath=CroPreventiveIntegrity.CrrPath(romfs);
        if(File.Exists(crrPath))
        {
            byte[] crr=File.ReadAllBytes(crrPath);var images=cros.Select(File.ReadAllBytes).ToArray();
            check(changed.All(p=>File.ReadAllBytes(p) is var b&&b.AsSpan().SequenceEqual(CroIntegrity.Rebuild(b)))&&CroIntegrity.RebuildCrr(crr,images).AsSpan().SequenceEqual(crr),
                label+": static.crr credits every CRO and the "+changed.Length+" changed CRO keep their hashes ("+string.Join(", ",changed.Select(Path.GetFileName))+")");
        }
        else note(label+": sin static.crr.");
        if(!inverse)return;
        var chart=new GameTypeChartService(session);byte[] table=chart.Read();
        string file=session.Generation==6?Path.Combine(romfs,"DllBattle.cro"):
            new[]{Path.Combine(session.GameConfiguration.ExeFS,".code.bin"),Path.Combine(session.GameConfiguration.ExeFS,"code.bin")}.First(File.Exists);
        byte[] now=File.ReadAllBytes(file),before=File.ReadAllBytes(Original(file));
        int at=now.AsSpan().IndexOf(table);
        bool inverted=at>=0&&before.Length>=at+324&&GameTypeChartService.Inverse(before.AsSpan(at,324).ToArray()).AsSpan().SequenceEqual(table)&&
            table.Count(v=>v==8)>before.AsSpan(at,324).ToArray().Count(v=>v==8);
        check(inverted,label+": the type chart of "+Path.GetFileName(file)+" is the inverse of the original at 0x"+at.ToString("X"));
        var unit=report.Units.LastOrDefault(u=>u.Type=="record.edit");
        string[] expected=session.Generation==6?["DllBattle.cro","static.crr"]:[Path.GetFileName(file)];
        check(unit is not null&&unit.Files.Select(Path.GetFileName).Order(StringComparer.Ordinal).SequenceEqual(expected.Order(StringComparer.Ordinal)),
            label+": the inverse chart writes only "+string.Join(" and ",expected)+" ("+string.Join(", ",unit?.Files??[])+")");
    }

    // ---- helpers ----------------------------------------------------------------------------------------------------------

    /// <summary>No run, and every control a run disables is usable again (plan only for a compatible profile).</summary>
    private static bool Idle(ProfileManagerView v)=>!v.Running&&v.SideActions is {IsEnabled:true}&&v.LibraryList.IsEnabled&&v.Tabs.Items.OfType<TabItem>().All(t=>t.IsEnabled)&&
        v.DetailTabs is {} d&&d.Items.OfType<TabItem>().All(t=>t.IsEnabled)&&v.CancelButton is {Visibility:Visibility.Collapsed}&&
        v.PlanButton?.IsEnabled==(v.Current is {} c&&v.Compatibility(c).Compatible)&&v.ConfirmLeave();
    private static void Pump(){for(int i=0;i<4;i++){var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,()=>frame.Continue=false);Dispatcher.PushFrame(frame);}}
    internal static T Wait<T>(Task<T> task,double seconds=120){var clock=System.Diagnostics.Stopwatch.StartNew();while(!task.IsCompleted){if(clock.Elapsed.TotalSeconds>seconds)throw new TimeoutException();Pump();Thread.Sleep(5);}return task.GetAwaiter().GetResult();}
    internal static void Wait(Task task,double seconds=120){var clock=System.Diagnostics.Stopwatch.StartNew();while(!task.IsCompleted){if(clock.Elapsed.TotalSeconds>seconds)throw new TimeoutException();Pump();Thread.Sleep(5);}task.GetAwaiter().GetResult();}
    internal static void Layout(FrameworkElement e,double w,double h){e.Measure(new Size(w,h));e.Arrange(new Rect(0,0,w,h));e.UpdateLayout();Pump();}
    private static void SelectTab(ProfileManagerView view,int index)
    {
        if(view.DetailTabs is not null)view.DetailTabs.SelectedIndex=index;
    }
    internal static void Capture(FrameworkElement view,int w,int h,string name)
    {
        Layout(view,w,h);
        var image=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);image.Render(view);
        var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(image));
        string folder=Path.Combine(AppContext.BaseDirectory,"profile-manager");Directory.CreateDirectory(folder);
        using var output=File.Create(Path.Combine(folder,name+".png"));png.Save(output);
    }
    private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T:DependencyObject
    {
        int count=VisualTreeHelper.GetChildrenCount(parent);
        for(int i=0;i<count;i++){var child=VisualTreeHelper.GetChild(parent,i);if(child is T t)yield return t;foreach(var next in Descendants<T>(child))yield return next;}
    }
    private static IEnumerable<Button> Buttons(FrameworkElement view)=>Descendants<Button>(view);
    internal static IEnumerable<string> Texts(FrameworkElement view)=>Descendants<TextBlock>(view).Select(t=>t.Text);
}
