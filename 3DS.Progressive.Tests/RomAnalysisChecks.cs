using pk3DS.Core.Modding.Research;
using System.IO;
using System.Text.Json.Nodes;
using pk3DS.Core;
using pk3DS.Core.CTR;
using ThreeDS.Progressive;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.RomAnalysis;

/// <summary>
/// <c>--rom-analysis-only</c>: the ROM analysis over synthetic X/Y and ORAS projects. The «ROM» is a copy of the clean project with bytes changed
/// directly in its archives, so the comparison is not checked against the code that writes it. Real ROMs: <c>--rom-analysis-real</c>.
/// </summary>
internal static class RomAnalysisChecks
{
    private static readonly DateTime Now=new(2026,12,21,12,0,0,DateTimeKind.Utc);
    /// <summary>Runs on a WPF thread with the application's styles; <see cref="ProfileManagerChecks.Wait(Task,double)"/> pumps it.</summary>
    internal static void Ui(Func<Task> work)
    {
        Exception? failure=null;
        var thread=new Thread(()=>
        {
            try
            {
                StudioDialog.AutomatedChecks=true;var app=new App();app.InitializeComponent();WpfTestHost.SuppressStartup();
                SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext());
                ProfileManagerChecks.Wait(work(),600);app.Shutdown();
            }
            catch(Exception e){failure=e;}
        });
        thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
        if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
    internal static async Task Run(Action<bool,string> check)
    {
        using var state=new TestState();
        Values(check);
        using var clean=Project();
        string rom=Path.Combine(Path.GetTempPath(),"progressive-rom-analysis-"+Guid.NewGuid().ToString("N"));
        try
        {
            OfficialCatalogAuthoring.CopyTree(clean.Root,rom);
            File.WriteAllBytes(Path.Combine(rom,"HeaderNCCH0.bin"),ProfileGameplayChecks.Ncch(0x0004000000055D00));
            var same=RomAnalyzer.Run(clean.Session,Open(rom),declaredClean:true);
            check(same is {HasChanges:false,Game:"X"}&&same.Tables.All(t=>t.Changes.Fields==0&&t.Excluded.Count==0),"Compare_IdenticalCopyHasNoChanges");
            check(same.Files.All(f=>f.State==AnalysisFileState.Same),"Compare_IdenticalCopyHasNoFiles "+string.Join(", ",same.Files.Select(f=>f.Path)));
            Moves(clean,rom,g=>{g[33][3]=99;g[33][5]=7;g[45][4]=55;});
            File.WriteAllBytes(Path.Combine(rom,"RomFS","extra.bin"),[1,2,3]);
            Compared(clean,rom,check);
            await Applied(clean,rom,check);
            Rejected(clean,rom,check);
            Panel(clean,rom,check);
        }
        finally{Directory.Delete(rom,true);}
        Mega(check);
        await Oras(check);
        await Usum(check);
        await ProfileSecondaryChecks.FreshDraws(check);
    }
    private static Fixture Project(){var f=new Fixture(GameVersion.XY);ModuleChecks.CreateArchives(f);GlobalApplicationChecks.PrepareOpenable(f);return f;}
    private static GameProjectSession Open(string root)=>GameProjectSession.Open(root,recoverInterruptedSave:false,historyStorage:root);
    private static void Moves(Fixture f,string root,Action<byte[][]> edit)
    {
        string path=Path.Combine(root,Path.GetRelativePath(f.Root,f.MovePath));var files=new GARC.MemGARC(File.ReadAllBytes(path)).Files;edit(files);
        f.WriteGarc(path,files,f.Game.GetGARCReference("move"));
    }
    private static bool Refuses(Action act,string text){try{act();return false;}catch(Exception e)when(e.Message.Contains(text,StringComparison.OrdinalIgnoreCase)){return true;}}

    private static void Values(Action<bool,string> check)
    {
        var v=new AnalysisValues();v.Records[10]=new(StringComparer.Ordinal){["B"]="2",["A"]="-1"};v.Records[2]=new(StringComparer.Ordinal){["Items"]="1,2,3"};
        string text=v.Text();var back=AnalysisValues.Parse(text);
        check(back.Text()==text&&back.Sha256()==v.Sha256()&&back.Fields==3&&text.IndexOf("Items",StringComparison.Ordinal)<text.IndexOf("A=",StringComparison.Ordinal),"Values_CanonicalRoundTrip");
        foreach(var (bad,name) in new[]{("x\tA=1\n","id"),("1\tA\n","field"),(text+text,"order")})
        {
            bool refused;try{_=AnalysisValues.Parse(bad);refused=false;}catch(Exception e)when(e is InvalidDataException or FormatException or ArgumentException){refused=true;}
            check(refused,"Values_Rejects_"+name);
        }
        check(AnalysisTable.All.Select(t=>t.Key).Distinct().Count()==AnalysisTable.All.Count&&AnalysisTable.All.All(t=>ReferenceEquals(AnalysisTable.Find(t.Key),t))&&AnalysisTable.Find("nope") is null,"Tables_UniqueKeys");
    }
    private static void Compared(Fixture clean,string rom,Action<bool,string> check)
    {
        var before=GlobalTemplateApplication.Snapshot(clean.Session);var other=GlobalTemplateApplication.Snapshot(Open(rom));
        var report=RomAnalyzer.Run(clean.Session,Open(rom),declaredClean:true);
        var moves=report.Tables.Single(t=>t.Table.Key=="moves");
        check(moves.Changes.Records.Keys.SequenceEqual([33,45])&&moves.Changes.Records[33].Values.Order().SequenceEqual(["7","99"])&&moves.Changes.Records[45].Values.SequenceEqual(["55"]),"Compare_FindsExactlyTheChangedValues "+moves.Changes.Text().Replace('\t',' ').Replace('\n','/'));
        check(report.Tables.Where(t=>t!=moves).All(t=>t.Records==0),"Compare_OtherTablesUntouched");
        check(report.Files.Any(f=>f.Path=="RomFS/extra.bin"&&f.State==AnalysisFileState.NotIncluded)&&report.Files.Any(f=>f.What=="Movimientos"&&f.State==AnalysisFileState.Same)&&!report.Complete,"Compare_ReportsWhatAProfileCannotRepeat");
        var beforeNow=GlobalTemplateApplication.Snapshot(clean.Session);var otherNow=GlobalTemplateApplication.Snapshot(Open(rom));
        check(before.Count==beforeNow.Count&&before.All(p=>beforeNow[p.Key]==p.Value)&&other.Count==otherNow.Count&&other.All(p=>otherNow[p.Key]==p.Value),"Compare_OnlyReads");
        check(!Directory.EnumerateDirectories(Path.GetTempPath(),AnalysisStage.Prefix+"*").Any(),"Compare_LeavesNoTemporaries");
        using var cancel=new CancellationTokenSource();cancel.Cancel();bool stopped=false;
        try{RomAnalyzer.Run(clean.Session,Open(rom),true,null,cancel.Token);}catch(OperationCanceledException){stopped=true;}
        check(stopped,"Compare_Cancels");
    }
    private static async Task Applied(Fixture clean,string rom,Action<bool,string> check)
    {
        var report=RomAnalyzer.Run(clean.Session,Open(rom),declaredClean:true);
        var profile=ProfileV2.Read(ProfileV2.Write(AnalysisProfile.Faithful(report,"Copia",Now)));
        check(profile.Operations is [{Type:"analysis.values"}]&&profile.Provenance.SourceFormat=="rom-analysis"&&profile.Target.Games.SequenceEqual(["X","Y"]),"Profile_Faithful");
        check(ProfileV2.Write(profile).AsSpan().SequenceEqual(ProfileV2.Write(AnalysisProfile.Faithful(report,"Copia",Now) with {Id=profile.Id,Operations=profile.Operations})),"Profile_ReadsBackEqual");
        var traits=RuleInference.Deduce(report,clean.Session,Open(rom));
        check(traits is [{Table:"moves",Default:TraitChoice.Keep}],"Deduce_TwoChangedMovesAreKept");
        check(Refuses(()=>AnalysisProfile.Structure(report,clean.Session,traits,new Dictionary<string,TraitChoice>{["moves"]=TraitChoice.Omit},"Vacío",Now),""),"Profile_NothingIncludedIsRefused");
        var structure=AnalysisProfile.Structure(report,clean.Session,traits,new Dictionary<string,TraitChoice>(),"Estructura",Now);
        check(structure.Operations is [{Type:"analysis.values"}],"Profile_StructureKeepsWhatIsNotRandom");
        using var made=Project();
        var plan=ProfileRunner.Plan(profile,made.Session,new());check(plan.Executable,"Run_Plans "+string.Join(" ",plan.Problems.Select(p=>p.Message)));
        if(!plan.Executable)return;
        int entries=made.Session.History.Read().Entries.Count;
        await ProfileRunner.ExecuteAsync(plan,made.Session);
        check(File.ReadAllBytes(made.MovePath).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(rom,Path.GetRelativePath(clean.Root,clean.MovePath)))),"Run_LeavesTheArchiveOfTheRom");
        var history=made.Session.History.Read().Entries;
        check(history.Count>entries&&history[^1].Action.Length>0,"Run_IsInTheHistory");
        // The session still holds what it read before: the copy the runner makes is checked too.
        bool stale=false;try{var late=ProfileRunner.Plan(profile,made.Session,new());if(late.Executable)await ProfileRunner.ExecuteAsync(late,made.Session);else stale=true;}catch(Exception e)when(e is ProfileRunException or InvalidDataException){stale=true;}
        check(stale,"Run_RefusedFromAStaleSession");
        var again=ProfileRunner.Plan(profile,Open(made.Root),new());
        check(!again.Executable&&again.Problems.Any(p=>p.Message.Contains("tabla limpia")),"Run_RefusedOverAModifiedTable "+again.Executable+string.Join(" ",again.Problems.Select(p=>p.Code+": "+p.Message)));
        var from=ProfileV2FromHistory.FromProject(made.Session.History,new(Now));
        check(from.Document.Operations.Any(o=>o.Type=="analysis.values"),"History_GivesTheOperationBack");
    }
    private static void Rejected(Fixture clean,string rom,Action<bool,string> check)
    {
        check(Refuses(()=>RomAnalyzer.Run(clean.Session,Open(rom)),"No se reconoce"),"Reference_UnknownMustBeDeclared");
        check(Refuses(()=>RomAnalyzer.Run(Open(rom),clean.Session,true),"no está limpia"),"Reference_ModifiedIsRefusedEvenDeclared");
        using var usum=new Fixture(GameVersion.USUM);
        check(Refuses(()=>RomAnalyzer.Run(usum.Session,clean.Session,true),"mismo juego"),"Reference_OtherGamesRefused");
        var report=RomAnalyzer.Run(clean.Session,Open(rom),declaredClean:true);var d=AnalysisProfile.Faithful(report,"Copia",Now);var executor=new ProfileAnalysisValuesExecutor();
        foreach(var (key,value,name) in new (string,JsonNode,string)[]{("Table","nope","table"),("Records",9,"count"),("ValuesSha256",new string('0',64),"content")})
        {
            var config=d.Operations[0].Config.DeepClone().AsObject();config[key]=value;bool refused;
            try{refused=!ProfileRunner.Plan(ProfileV2.Read(ProfileV2.Write(d with {Operations=[d.Operations[0] with {Config=config}]})),clean.Session,new()).Executable;}
            catch(Exception e)when(e is ProfileV2Exception or InvalidDataException){refused=true;}
            check(refused,"Run_RejectsTampered_"+name);
        }
    }
    private static void Panel(Fixture clean,string rom,Action<bool,string> check)
    {
        string root=Path.Combine(Path.GetTempPath(),"progressive-rom-panel-"+Guid.NewGuid().ToString("N"));
        try
        {
            var view=new ProfileManagerView(clean.Session,new GlobalTemplateView(clean.Session),null,new ProfileLibrary(root),null,()=>Now);
            view.OpenRomAnalysis();var panel=view.Analysis!;ProfileManagerChecks.Wait(panel.Started);ProfileManagerChecks.Layout(view,1280,800);
            check(!panel.AnalyzeButton.IsEnabled&&panel.CleanText.Contains("No se reconoce"),"Panel_AsksForACleanGame");
            ProfileManagerChecks.Wait(panel.SetRomAsync(rom));ProfileManagerChecks.Wait(panel.SetCleanAsync(rom));
            check(panel.CleanText.Contains("no está limpia")&&!panel.AnalyzeButton.IsEnabled,"Panel_RefusesAModifiedBase");
            ProfileManagerChecks.Wait(panel.SetCleanAsync(clean.Root));
            check(!panel.AnalyzeButton.IsEnabled&&panel.Declare.Visibility==System.Windows.Visibility.Visible,"Panel_UnknownBaseNeedsTheDeclaration");
            panel.Declare.IsChecked=true;check(panel.AnalyzeButton.IsEnabled,"Panel_DeclaredBaseIsEnough");
            ProfileManagerChecks.Wait(panel.AnalyzeAsync());
            check(panel.Report is {HasChanges:true}&&!panel.Working&&panel.Choices["moves"]==TraitChoice.Keep,"Panel_ShowsTheReport");
            panel.SetMode(false);ProfileManagerChecks.Capture(view,1280,900,"analisis-rom-sintetico");
            ProfileManagerChecks.Wait(panel.CreateAsync());ProfileManagerChecks.Layout(view,1280,800);
            check(view.Current is {Operations.Length:1}&&view.Dirty&&view.StatusText.Contains("Perfil creado desde la ROM"),"Panel_CreatesAnUnsavedProfile");
            check(!Directory.Exists(root)||!Directory.EnumerateFiles(root).Any(),"Panel_SavesNothingByItself");
            view.OpenRomAnalysis();
        }
        finally{if(Directory.Exists(root))Directory.Delete(root,true);}
        using var usum=Usum();
        var other=new ProfileManagerView(usum.Session,new GlobalTemplateView(usum.Session),null,new ProfileLibrary(root),null,()=>Now);ProfileManagerChecks.Layout(other,1280,800);
        check(other.SideActions is System.Windows.Controls.WrapPanel bar&&bar.Children.OfType<System.Windows.Controls.Button>().Any(b=>(b.Content as string)?.Contains("ROM")==true),"Panel_OfferedInGen7");
        if(Directory.Exists(root))Directory.Delete(root,true);
        static Fixture Usum(){var f=new Fixture(GameVersion.USUM);ModuleChecks.CreateArchives(f);GlobalApplicationChecks.PrepareOpenable(f);return f;}
    }
    /// <summary>ORAS: its own profile target, the tutors only it has, and no mixing with X/Y.</summary>
    private static async Task Oras(Action<bool,string> check)
    {
        static Fixture Make()
        {
            var f=new Fixture(GameVersion.ORAS);ModuleChecks.CreateArchives(f);GlobalApplicationChecks.PrepareOpenable(f);
            // One code.bin with both tables: the machines of the openable project over the one of the tutors.
            string code=Path.Combine(f.Game.ExeFS,"code.bin");byte[] machines=File.ReadAllBytes(code)[0x400100..0x400300];Tutor6Checks.Setup(f);
            byte[] both=File.ReadAllBytes(code);machines.CopyTo(both,0x400100);File.WriteAllBytes(code,both);return f;
        }
        using var clean=Make();string rom=Path.Combine(Path.GetTempPath(),"progressive-rom-analysis-"+Guid.NewGuid().ToString("N"));
        try
        {
            OfficialCatalogAuthoring.CopyTree(clean.Root,rom);File.WriteAllBytes(Path.Combine(rom,"HeaderNCCH0.bin"),ProfileGameplayChecks.Ncch(0x000400000011C400));
            // Here the moves are packed in one file, with the offset of each one at the start.
            Moves(clean,rom,g=>g[0][BitConverter.ToInt32(g[0],4+4*33)+3]=99);
            // The move and the price of a tutor, written where the game keeps them: the shop and the list of its venue.
            string code=new[]{".code.bin","code.bin"}.Select(n=>Path.Combine(clean.Game.ExeFS,n)).First(File.Exists),copy=Path.Combine(rom,Path.GetRelativePath(clean.Root,code));
            byte[] bytes=File.ReadAllBytes(copy);var layout=Gen6TutorLayout.Read(bytes,clean.Session.MoveNames.Count);
            int was=BitConverter.ToUInt16(bytes,layout.Shop+5*8),move=was==44?45:44;
            BitConverter.GetBytes((ushort)move).CopyTo(bytes,layout.Shop+5*8);BitConverter.GetBytes((ushort)move).CopyTo(bytes,layout.List+2*Gen6TutorLayout.ListSlots[5]);bytes[layout.Shop+7*8+4]=0;File.WriteAllBytes(copy,bytes);
            var report=RomAnalyzer.Run(clean.Session,Open(rom),declaredClean:true);var tutors=report.Tables.Single(t=>t.Table.Key=="tutors");
            check(report is {Game:"OR",Family:"ORAS"}&&tutors.Changes.Records.Keys.SequenceEqual([5,7])&&tutors.Changes.Records[5]["Move"]==move.ToString()&&tutors.Changes.Records[7]["Price"]=="0","Oras_FindsTheTutors "+string.Join(",",tutors.Changes.Records.Keys)+tutors.Problem);
            var traits=RuleInference.Deduce(report,clean.Session,Open(rom));
            check(traits.Single(t=>t.Table=="tutors") is {Default:TraitChoice.Keep,Rule:not null} trait&&trait.Kept.Any(k=>k.Contains("Precios")),"Oras_DeducesTheTutors");
            var profile=ProfileV2.Read(ProfileV2.Write(AnalysisProfile.Faithful(report,"Copia",Now)));
            check(profile.Target is {Family:"ORAS"}&&profile.Target.Games.SequenceEqual(["OR","AS"])&&profile.Operations.Length==2,"Oras_Profile");
            var drawn=AnalysisProfile.Structure(report,clean.Session,traits,new Dictionary<string,TraitChoice>{["tutors"]=TraitChoice.Randomize,["moves"]=TraitChoice.Omit},"Estructura",Now);
            check(drawn.Target.Games.SequenceEqual(["OR","AS"])&&drawn.Operations.Select(o=>o.Type).SequenceEqual(["analysis.values","tutors.randomize"]),"Oras_StructureDrawsTheTutors "+string.Join(",",drawn.Operations.Select(o=>o.Type)));
            using var made=Make();var plan=ProfileRunner.Plan(profile,made.Session,new());check(plan.Executable,"Oras_Plans "+string.Join(" ",plan.Problems.Select(p=>p.Message)));
            if(plan.Executable)
            {
                await ProfileRunner.ExecuteAsync(plan,made.Session);
                check(File.ReadAllBytes(Path.Combine(made.Root,Path.GetRelativePath(clean.Root,code))).AsSpan().SequenceEqual(bytes)&&File.ReadAllBytes(made.MovePath).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(rom,Path.GetRelativePath(clean.Root,clean.MovePath)))),"Oras_LeavesTheFilesOfTheRom");
            }
            using var xy=Project();
            check(Refuses(()=>RomAnalyzer.Run(xy.Session,Open(rom),true),"mismo juego"),"Oras_RefusesTheBaseOfAnotherGame");
            check(!ProfileRunner.Plan(profile,xy.Session,new()).Executable&&AnalysisTable.For(xy.Session).All(t=>t.Key!="tutors"),"Oras_ProfileIsNotForXY");
        }
        finally{if(Directory.Exists(rom))Directory.Delete(rom,true);}
    }
    /// <summary>USUM: its own target, the values Gen7 keeps in other places and a shop module whose stock another tool shortened in place.</summary>
    private static async Task Usum(Action<bool,string> check)
    {
        static Fixture Make()=>ProfileSecondaryChecks.Project(GameVersion.USUM,ProfileSecondaryChecks.UsumShopSetup);
        using var clean=Make();var session=Open(clean.Root);string rom=Path.Combine(Path.GetTempPath(),"progressive-rom-analysis-"+Guid.NewGuid().ToString("N"));
        try
        {
            OfficialCatalogAuthoring.CopyTree(clean.Root,rom);File.WriteAllBytes(Path.Combine(rom,"HeaderNCCH0.bin"),ProfileGameplayChecks.Ncch(0x00040000001B5000));
            string shop=Path.Combine(rom,"RomFS","Shop.cro");byte[] cro=File.ReadAllBytes(shop);
            check(Gen7ShopCroLayout.TryRead(cro,out var layout,out string why)&&Gen7ShopValues.TryRead(cro,out var whole,out _)&&whole.Regular.Length==28&&whole.BattlePoints.Length==7&&whole.Tutors.Length==4,"Usum_ReadsTheShops "+why);
            // One slot fewer in the first shop and another item in the second one, with every pointer where it was.
            cro[layout.RegularMarts.CountTableAddress]-=1;int second=checked((int)layout.RegularMarts.DataStart)+layout.RegularMarts.Inventories[0].Length*2;
            BitConverter.GetBytes((ushort)50).CopyTo(cro,second);File.WriteAllBytes(shop,cro);
            bool read=Gen7ShopValues.TryRead(cro,out var shorter,out _);
            check(!Gen7ShopCroLayout.TryRead(cro,out _,out _)&&read&&shorter.Regular[0].Length==layout.RegularMarts.Inventories[0].Length-1&&shorter.Regular[1][0]==50,"Usum_ReadsShortenedShops");
            byte[] broken=[..cro];broken[layout.RegularMarts.CountTableAddress+1]=0x7F;check(!Gen7ShopValues.TryRead(broken,out _,out string refused)&&refused.Length>0,"Usum_RefusesShopsThatDoNotFit");
            var report=RomAnalyzer.Run(session,Open(rom),declaredClean:true);var shops=report.Tables.Single(t=>t.Table.Key=="shops7");
            check(report is {Game:"US",Family:"USUM"}&&shops.Changes.Records.Keys.SequenceEqual([1,2]),"Usum_FindsTheShops "+string.Join(",",shops.Changes.Records.Keys)+shops.Problem);
            var profile=ProfileV2.Read(ProfileV2.Write(AnalysisProfile.Faithful(report,"Copia",Now)));
            check(profile.Target is {Family:"USUM",Generation:7}&&profile.Target.Games.SequenceEqual(["US","UM"])&&profile.Operations.Length==1,"Usum_Profile");
            using var made=Make();var target=Open(made.Root);var plan=ProfileRunner.Plan(profile,target,new());check(plan.Executable,"Usum_Plans "+string.Join(" ",plan.Problems.Select(p=>p.Message)));
            if(plan.Executable)
            {
                await ProfileRunner.ExecuteAsync(plan,target);
                check(Gen7ShopValues.TryRead(File.ReadAllBytes(Path.Combine(made.Root,"RomFS","Shop.cro")),out var now,out _)&&now.Regular[0].SequenceEqual(shorter.Regular[0])&&now.Regular[1].SequenceEqual(shorter.Regular[1])&&
                      now.Tutors.SelectMany(t=>t).SequenceEqual(shorter.Tutors.SelectMany(t=>t)),"Usum_LeavesTheShopsOfTheRom");
            }
            using var oras=new Fixture(GameVersion.ORAS);
            check(!ProfileRunner.Plan(profile,oras.Session,new()).Executable&&AnalysisTable.For(oras.Session).All(t=>t.Key!="shops7"),"Usum_ProfileIsNotForORAS");
        }
        finally{if(Directory.Exists(rom))Directory.Delete(rom,true);}
    }
    /// <summary>The Mega Evolution records of X/Y hold three slots; an earlier reader refused every species.</summary>
    private static void Mega(Action<bool,string> check)
    {
        using var f=Project();byte[][] rows=Enumerable.Range(0,800).Select(_=>new byte[24]).ToArray();
        BitConverter.GetBytes((ushort)1).CopyTo(rows[3],0);BitConverter.GetBytes((ushort)1).CopyTo(rows[3],2);BitConverter.GetBytes((ushort)659).CopyTo(rows[3],4);
        f.WriteGarc(Path.Combine(f.Game.RomFS,f.Game.GetGARCFileName("megaevo")),rows,f.Game.GetGARCReference("megaevo"));
        var editor=new GameMegaEvolutionService(f.Session);var values=editor.Read(3).SelectMany(g=>g.Fields).ToDictionary(f=>f.Key,f=>f.Value);
        check(values.Values.Contains(659)&&values.Keys.Count(k=>k.EndsWith("Form",StringComparison.Ordinal))==3,"Mega_XyRecordsHaveThreeSlots "+string.Join(",",values.Keys));
    }
}
