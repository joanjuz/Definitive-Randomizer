using System.IO;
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
            var apps=ProfileApplications.List(f.Session);
            check(apps.Count==1&&apps[0].ProfileId==d.Id&&apps[0].Applied&&apps[0].Irreversible is null&&apps[0].Entries==3,"Ui_ApplicationIsRecordedInHistoryV3");
            check(ProfileManagerView.Summary(report!).Contains("No verificada"),"Ui_ReportSeparatesPotentialFromVerification");
            SelectTab(view,3);Layout(view,1280,800);Capture(view,1280,800,"perfiles-aplicado");

            var state=view.Snapshot();
            var reopened=new ProfileManagerView(f.Session,new GlobalTemplateView(f.Session),null,library,executors,()=>Now);reopened.Restore(state);Layout(reopened,1280,800);
            check(reopened.Current?.Id==d.Id&&!reopened.Dirty&&reopened.LastReport==report&&Texts(reopened).Any(t=>t.Contains("Perfil aplicado")),"Ui_StateSurvivesTheProjectReload");

            var applied=Files(f);
            Wait(view.UndoOrRedo(apps[0]));
            check(Same(before,Files(f))&&!ProfileApplications.List(f.Session)[0].Applied&&reloads==2,"Ui_UndoRestoresTheWholeApplication");
            Wait(view.UndoOrRedo(ProfileApplications.List(f.Session)[0]));
            check(Same(applied,Files(f))&&ProfileApplications.List(f.Session)[0].Applied&&synthetic.Ran.Count==3,"Ui_RedoRestoresWithoutRunningAgain");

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
            var report=Wait(view.ApplyAsync());
            check(report is not null&&!Same(before,Files(f))&&ProfileApplications.List(f.Session).Single().Applied,"Production_ConvertedRecipeAppliesThroughTheLegacyEngine "+view.StatusText);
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

    // ---- helpers ----------------------------------------------------------------------------------------------------------

    /// <summary>No run, and every control a run disables is usable again (plan only for a compatible profile).</summary>
    private static bool Idle(ProfileManagerView v)=>!v.Running&&v.SideActions is {IsEnabled:true}&&v.LibraryList.IsEnabled&&v.Tabs.Items.OfType<TabItem>().All(t=>t.IsEnabled)&&
        v.DetailTabs is {} d&&d.Items.OfType<TabItem>().All(t=>t.IsEnabled)&&v.CancelButton is {Visibility:Visibility.Collapsed}&&
        v.PlanButton?.IsEnabled==(v.Current is {} c&&v.Compatibility(c).Compatible)&&v.ConfirmLeave();
    private static void Pump(){for(int i=0;i<4;i++){var frame=new DispatcherFrame();Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background,()=>frame.Continue=false);Dispatcher.PushFrame(frame);}}
    private static T Wait<T>(Task<T> task){var clock=System.Diagnostics.Stopwatch.StartNew();while(!task.IsCompleted){if(clock.Elapsed.TotalSeconds>120)throw new TimeoutException();Pump();Thread.Sleep(5);}return task.GetAwaiter().GetResult();}
    private static void Wait(Task task){var clock=System.Diagnostics.Stopwatch.StartNew();while(!task.IsCompleted){if(clock.Elapsed.TotalSeconds>120)throw new TimeoutException();Pump();Thread.Sleep(5);}task.GetAwaiter().GetResult();}
    private static void Layout(FrameworkElement e,double w,double h){e.Measure(new Size(w,h));e.Arrange(new Rect(0,0,w,h));e.UpdateLayout();Pump();}
    private static void SelectTab(ProfileManagerView view,int index)
    {
        if(view.DetailTabs is not null)view.DetailTabs.SelectedIndex=index;
    }
    private static void Capture(FrameworkElement view,int w,int h,string name)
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
    private static IEnumerable<string> Texts(FrameworkElement view)=>Descendants<TextBlock>(view).Select(t=>t.Text);
}
