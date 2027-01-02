using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using pk3DS.Core;
using pk3DS.Core.CTR;
using pk3DS.Core.Randomizers;
using pk3DS.Core.Structures;
using pk3DS.Core.Structures.PersonalInfo;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;

// P2.2-F: a temporary folder per process, so parallel runs never count each other's staging folders.
PrivateTemp.Use();
if(args.Length==4&&args[0]=="--usum-mint-icons-real-copies"){UsumMintIconChecks.RealCopies(args[1],args[2],args[3]);return;}
if(RunnerCatalog.IsHelp(args)){RunnerCatalog.Print();return;}
if(args.Length>2&&args[0]=="--nds-trainers-probe"){NdsTrainerParityChecks.Probe(args[1],args.Skip(2));return;}
if(args.Length==2&&args[0]=="--usum-mints-arm-fixtures"){UsumNatureMintChecks.ArmFixtures(args[1]);return;}
if(args.Length==4&&args[0]=="--usum-mints-real-copies"){UsumNatureMintChecks.RealCopies(args[1],args[2],args[3]);return;}
if(args.Length==4&&args[0]=="--usum-mints-rebuild"){
    var mintProject=GameProjectSession.Open(args[1],false);
    if(new UsumNatureMintService(mintProject).Inspect().State!=pk3DS.Core.Modding.Research.UsumMintState.Installed)throw new InvalidDataException("El proyecto no tiene mentas reconocidas.");
    bool hasMintIcons=new UsumMintIconService(mintProject).Inspect().State==pk3DS.Core.Modding.Research.UsumMintState.Installed;
    var built=new GameRomRebuildService(mintProject).BuildAsync(RomRebuildKind.Full3DS,args[2]).GetAwaiter().GetResult();
    Console.WriteLine($"Mint full rebuild: {built.File}, {built.Bytes} bytes, SHA256 {built.Hash}");
    RealRebuildChecks.VerifyExisting(args[1],args[2],args[3]);
    var reopened=GameProjectSession.Open(args[3],false);
    if(new UsumNatureMintService(reopened).Inspect().State!=pk3DS.Core.Modding.Research.UsumMintState.Installed)throw new InvalidDataException("Las mentas no persistieron tras reconstruir/reextraer.");
    if(hasMintIcons&&new UsumMintIconService(reopened).Inspect().State!=pk3DS.Core.Modding.Research.UsumMintState.Installed)throw new InvalidDataException("Mint icons did not persist after rebuild/extraction.");
    Console.WriteLine("PASS MintRebuildRoundtrip recognized after full rebuild and byte-exact extraction; gameplay NOT tested.");return;
}
if(args.Length==2&&args[0]=="--definitive-game-data-profile-fixtures"){await DefinitiveProfileProvenanceChecks.WriteFixtures(args[1]);Console.WriteLine("Exported synthetic DGD profile provenance fixtures.");return;}
if(args.Length==2&&args[0]=="--definitive-game-data-caps-fixtures"){DefinitiveGameDataCapsChecks.WriteFixtures(args[1]);Console.WriteLine("Exported synthetic DGD playerLevelCaps fixtures.");return;}
if(args.Length==2&&args[0]=="--definitive-game-data-fixture"){DefinitiveGameDataChecks.WriteInteropFixture(args[1]);Console.WriteLine("Exported synthetic DGD interop fixture.");return;}
if(args.Length==3&&args[0]=="--extract-independent-image"){var extraction=new GameRomExtractionService().ExtractAsync(args[1],args[2]).GetAwaiter().GetResult();Console.WriteLine($"PASS EXTRACTION: {extraction.Files} files; source SHA256 {extraction.SourceSha256}; {extraction.Folder}");return;}
if(args.Length==3&&args[0]=="--audit-catch-templates"){CatchZoneReferenceAudit.Run(args[1],args[2]);return;}
if(args.Length>2&&args[0]=="--check-catch-real-copies"){CatchZoneRealCopyChecks.Run(args[1],args.Skip(2));return;}
if(args.Length>1&&args[0]=="--read-only-roms"){RealRomReadChecks.Run(args.Skip(1));return;}
if(args.Length>1&&args[0]=="--read-static-profiles"){StaticStarterChecks.RunReal(args.Skip(1));return;}
if(args.Length>1&&args[0]=="--read-field6"){FieldItems6Checks.RunReal(args.Skip(1));return;}
if(args.Length>1&&args[0]=="--read-hm6"){HmReferenceChecks.Run(args.Skip(1));return;}
if(args.Length>1&&args[0]=="--read-facilities"){BattleFacilityChecks.RunReal(args.Skip(1));return;}
if(args.Length is 2 or 3&&args[0]=="--interrupt-transaction-races")
{
    if(args.Length==3&&args[2] is not ("commit" or "recover" or "commit-vacated" or "standalone-vacated" or "standalone-recover" or "garc" or "garc-reader" or "standalone-writer"))
    {RunnerCatalog.RejectUnknown(args);return;}
    TransactionRaceChecks.InterruptChild(args[1],args.Length==3?args[2]:"commit");return;
}
if(args.Length>=3&&args[0]=="--nds-project-store-child"){Environment.Exit(NdsProjectStoreChecks.ChildMain(args[1..]));return;}
if(args.Length==2&&args[0]=="--interrupt-save-check"){RecoveryChecks.InterruptChild(args[1]);return;}
if(args.Length>1&&args[0]=="--read-tm6-compatibility"){Tm6CompatibilityChecks.RunReal(args.Skip(1));return;}
if(args.Length>2&&args[0]=="--check-catch-batch-real-copies"){CatchZoneRealCopyChecks.Run(args[1],args.Skip(2),batch:true);return;}
if(args.Length>2&&args[0]=="--check-shiny-independent-copies"){ShinyRunnerChecks.Run(args[1],args.Skip(2));return;}
if(args.Length>2&&args[0]=="--check-real-rebuild-roundtrip"){RealRebuildChecks.Run(args[1],args.Skip(2));return;}
if(args.Length==4&&args[0]=="--verify-existing-rebuild"){RealRebuildChecks.VerifyExisting(args[1],args[2],args[3]);return;}
if(args.Length>2&&args[0]=="--check-full-batch-real"){FullBatchRealChecks.Run(args[1],args.Skip(2));return;}
if(args.Length>2&&args[0]=="--check-tutors6-independent-copies"){Tutor6RunnerChecks.Run(args[1],args.Skip(2));return;}
if(args.Length>2&&args[0]=="--check-tutors6-full-batch-real"){FullBatchRealChecks.Run(args[1],args.Skip(2),tutors:true);return;}
if(args.Length>1&&args[0]=="--read-title-movies"){TitleMovieChecks.ReadReal(args.Skip(1));return;}
if(args.Length==3&&args[0]=="--check-title-movie-roundtrip"){TitleMovieChecks.RoundtripReal(args[1],args[2]);return;}
if(args.Length>1&&args[0]=="--read-titles6"){TitleScreenChecks.ReadReal(args.Skip(1));return;}
if(args.Length>2&&args[0]=="--check-statics7-full-batch-real"){FullBatchRealChecks.Run(args[1],args.Skip(2),statics:true);return;}
if(args.Length>2&&args[0]=="--check-master-full-batch-real"){FullBatchRealChecks.Run(args[1],args.Skip(2),master:true);return;}
if(args.Length>2&&args[0]=="--check-tutors7-full-batch-real"){FullBatchRealChecks.Run(args[1],args.Skip(2),tutors7:true);return;}
if(args.Length>2&&args[0]=="--check-marts6-full-batch-real"){FullBatchRealChecks.Run(args[1],args.Skip(2),marts6:true);return;}
if(args.Length>2&&args[0]=="--check-marts7-full-batch-real"){FullBatchRealChecks.Run(args[1],args.Skip(2),marts7:true);return;}
if(args.Length>1&&args[0]=="--read-machine7-recipes"){RealMachine7Checks.Run(args.Skip(1));return;}
if(args.Length>1&&args[0]=="--review73-real"){Review73Checks.RunReal(args.Skip(1));return;}
if(args.Length==3&&args[0]=="--nds-gen5-w2-probe"){NdsGen5RandomizerChecks.ProbeSequel(args[1],args[2]);return;}
if(args.Length>2&&args[0]=="--nds-data-probe"){NdsDataChecks.Probe(args[1],args.Skip(2));return;}
if(args.Length>2&&args[0]=="--nds-romhack-probe"){NdsGen4Checks.ProbeRomhacks(args[1],args.Skip(2));return;}
if(args.Length>2&&args[0]=="--nds-gen4-probe"){NdsGen4Checks.Probe(args[1],args.Skip(2));return;}
if(args.Length==3&&args[0]=="--nds-map-layout-probe"){PlatinumMapLayoutChecks.Probe(args[2],args[1]);return;}
if(args.Length==3&&args[0]=="--nds-events-probe"){NdsEventChecks.Probe(args[2],args[1]);return;}
if(args.Length>2&&args[0]=="--nds-gen5-items-probe"){NdsGen5RandomizerChecks.ProbeItems(args[1],args.Skip(2));return;}
if(args.Length>2&&args[0]=="--nds-gen5-starters-probe"){NdsGen5RandomizerChecks.ProbeStarters(args[1],args.Skip(2));return;}
if(args.Length>2&&args[0]=="--nds-gen5-random-probe"){NdsGen5RandomizerChecks.Probe(args[1],args.Skip(2));return;}
if(args.Length>1&&args[0]=="--nds-gen5-probe"){NdsChecks.ProbeGen5(args.Skip(1));return;}
if(args.Length>2&&args[0]=="--nds-roundtrip-probe"){NdsChecks.Probe(args[1],args.Skip(2));return;}
if(args.Length>1&&args[0]=="--requested-real"){RequestedIntegrationChecks.RunReal(args.Skip(1));return;}
using var state=new TestState();
int checks = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception("FAIL: " + name);
    Console.WriteLine("PASS: " + name); Interlocked.Increment(ref checks);
}
void Reject(Action action, string name)
{
    try { action(); } catch (Exception e) when (e is ArgumentException or IOException or InvalidDataException or InvalidOperationException)
    { Check(true, name); return; }
    throw new Exception("FAIL: expected rejection: " + name);
}
if(args.Length==4&&args[0]=="--check-trades6-package-copy"){PackagedTradeProbe.Run(args[1],args[2],args[3]);return;}
if(args.Length==1&&args[0]=="--pokefeur-only"){PokeFeurChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} PokeFeur checks.");return;}
if(args.Length==1&&args[0]=="--swsh-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;SwordShieldChecks.RunUi(Check);SwordShieldRandomizationChecks.RunUi(Check);SwordShieldGameplayChecks.RunUi(Check);SwordSurpriseIntegrationChecks.RunUi(Check); PokeFeurChecks.RunUi(Check);SwitchExpansionChecks.RunUi(Check);SwitchVisualChecks.RunUi(Check);SwitchParityChecks.RunUi(Check);SwitchTableChecks.RunUi(Check);SwitchAutomationChecks.RunUi(Check);DivineSwordChecks.RunUi(Check);SwitchPolishChecks.RunUi(Check);SwitchShieldChecks.RunUi(Check);SwitchFieldTmChecks.RunUi(Check);SwitchProfileChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} SWSH UI component checks (off-screen; not interactive).");return;
}
if(args.Length==1&&args[0]=="--nds-official-only"){NdsOfficialChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} DS official profile and Batch checks (synthetic; not gameplay).");return;}
if(args.Length==1&&args[0]=="--nds-upr-only"){NdsUprChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} DS option checks (synthetic; not gameplay).");return;}
if(args.Length>2&&args[0]=="--nds-own-code-real"){NdsOwnCodeProbe.Run(args[1],args.Skip(2));return;}
if(args.Length>2&&args[0]=="--nds-upr-probe"){NdsUprChecks.Probe(args[1],args.Skip(2));return;}
if(args.Length==1&&args[0]=="--nds-rom-analysis-only"){NdsRomAnalysisChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} DS ROM analysis checks (synthetic; not gameplay).");return;}
if(args.Length==1&&args[0]=="--swsh-rom-analysis-only"){SwitchRomAnalysisChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} Sword/Shield mod analysis checks (synthetic; not gameplay).");return;}
if(args.Length==1&&args[0]=="--swsh-profiles-only"){SwitchProfileChecks.Run(Check,Reject);SwitchOfficialAuthoring.Check(Check);SwitchUndoChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} Sword/Shield Profile V2 checks (synthetic; not gameplay).");return;}
if(args.Length==1&&args[0]=="--swsh-editors-only"){SwitchEditorParityChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} Sword/Shield editor parity checks (synthetic; not gameplay).");return;}
if(args.Length is 2 or 3&&args[0]=="--swsh-data-real")
{
    string game=args[1];bool shield=game.Contains("Escudo",StringComparison.OrdinalIgnoreCase)||game.Contains("Shield",StringComparison.OrdinalIgnoreCase);
    (string Name,Action Run)[] parts=[("runtime",()=>{SwitchAffectionRealChecks.Run(game,Check);SwitchTrainerBagRealChecks.Run(game,Check);SwitchTradeAnyRealChecks.Run(game,Check);SwitchCodeTweaksRealChecks.Run(game,Check);SwitchStarterModelChecks.Run(game,Check);}),
        ("events",()=>SwitchEventRealChecks.Run(game,Check)),("machines",()=>SwitchMachineRealChecks.Run(game,Check)),("economy",()=>{SwitchEconomyRealChecks.Run(game,Check);SwitchEggMoveRealChecks.Run(game,Check);}),("personal",()=>SwitchPersonalRealChecks.Run(game,Check)),
        ("trainers",()=>SwitchTrainerRealChecks.Run(game,shield,Check)),("teams",()=>SwitchTeamsRealChecks.Run(game,Check)),("forms",()=>{SwitchEvolutionTemplateRealChecks.Run(game,Check);SwitchFormRealChecks.Run(game,shield,Check);})];
    if(args.Length==3)parts=parts.Where(p=>p.Name==args[2]).ToArray() is {Length:1} one?one:throw new ArgumentException("Parte desconocida: "+args[2]);
    foreach(var part in parts){var clock=System.Diagnostics.Stopwatch.StartNew();part.Run();Console.WriteLine($"  {part.Name}: {clock.Elapsed.TotalSeconds:0} s");}
    Console.WriteLine($"Completed {checks} Sword/Shield data checks (real extraction, read-only; not gameplay).");return;
}
if(args.Length==1&&args[0]=="--swsh-evolutions-only"){SwitchEvolutionChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} Sword/Shield evolution checks (synthetic; not gameplay).");return;}
if(args.Length==1&&args[0]=="--swsh-field-tms-only"){SwitchFieldTmChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} field TM checks (synthetic; not gameplay).");return;}
if(args.Length==3&&args[0]=="--swsh-field-tms-probe"){SwitchFieldTmChecks.Probe(args[1],args[2]);return;}
if(args.Length==1&&args[0]=="--swsh-parity-only"){SwitchParityChecks.Run(Check,Reject);SwitchWorldChecks.Run(Check,Reject);SwitchTableChecks.Run(Check,Reject);SwitchAutomationChecks.Run(Check,Reject);DivineSwordChecks.Run(Check,Reject);SwitchPolishChecks.Run(Check,Reject);SwitchShieldChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} Switch parity checks (synthetic; not gameplay).");return;}
if(args.Length==3&&args[0]=="--official-author"){Environment.Exit(NdsOfficialAuthoring.Run(args[1],args[2]));}
if(args.Length>=7&&args[0]=="--nds-official-batch"){Environment.Exit(NdsOfficialProbe.Batch(args[1],args[2],args[3],args[4],int.Parse(args[5]),args[6],args[7..]));}
if(args.Length is 3 or 4&&args[0]=="--nds-official-real"){Environment.Exit(NdsOfficialProbe.Run(args[1],args[2],args.Length==4?args[3]:null));}
if(args.Length==4&&args[0]=="--nds-rom-analysis-real"){Environment.Exit(NdsRomAnalysisProbe.Run(args[1],args[2],args[3]));}
if(args.Length==3&&args[0]=="--nds-romhack-survey"){Environment.Exit(RomAnalysisProbe.NdsSurvey(args[1],args[2]));}
if(args.Length==3&&args[0]=="--rom-extraction-real"){Environment.Exit(await RomAnalysisProbe.Extract(args[1],args[2]));}
if(args.Length is 4 or 5&&args[0]=="--swsh-rom-analysis-real"){Environment.Exit(SwitchRomAnalysisProbe.Run(args[1],args[2],args[3],args.Length==5?args[4]:""));}
if(args.Length is 4 or 5&&args[0]=="--rom-analysis-real"){Environment.Exit(await RomAnalysisProbe.Run(args[1],args[2],args[3],args.Length==5?args[4]:""));}
if(args.Length is 3 or 4&&args[0]=="--swsh-official-real"){Environment.Exit(SwitchOfficialProbe.Run(args[1],args[2],args.Length==4?args[3]:null));}
if(args.Length==3&&args[0]=="--swsh-e2e-real"){Environment.Exit(SwitchEndToEndProbe.Run(args[1],args[2]));}
if(args.Length==3&&args[0]=="--swsh-legacy-engines"){SwitchLegacyEngineProbe.Run(args[1],args[2]);return;}
if(args.Length==3&&args[0]=="--swsh-global-probe"){SwitchAutomationChecks.Probe(args[1],args[2]);return;}
if(args.Length==3&&args[0]=="--swsh-version-probe"){SwitchShieldChecks.Probe(args[1],args[2]);return;}
if(args.Length==2&&args[0]=="--swsh-polish-probe"){SwitchPolishChecks.Probe(args[1]);return;}
if(args.Length==2&&args[0]=="--swsh-divine-probe"){DivineSwordChecks.Probe(args[1]);return;}
if(args.Length==2&&args[0]=="--swsh-table-probe"){SwitchTableChecks.Probe(args[1]);return;}
if(args.Length==2&&args[0]=="--swsh-parity-probe"){SwitchParityChecks.Probe(args[1]);return;}
if(args.Length==1&&args[0]=="--swsh-only"){SwordShieldChecks.Run(Check,Reject);SwordShieldRandomizationChecks.Run(Check,Reject);SwordShieldGameplayChecks.Run(Check,Reject);SwordSurpriseChecks.Run(Check,Reject);SwordSurpriseIntegrationChecks.Run(Check,Reject);PokeFeurChecks.Run(Check,Reject);SwitchExpansionChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} SWSH prototype checks (synthetic; not gameplay).");return;}
if(args.Length==3&&args[0]=="--swsh-visual-preview"){SwitchVisualChecks.Preview(args[1],args[2]);return;}
if(args.Length==1&&args[0]=="--swsh-expansion-only"){SwitchExpansionChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} Switch expansion checks.");return;}
if(args.Length==3&&args[0]=="--swsh-expansion-probe"){SwitchExpansionChecks.Probe(args[1],args[2]);return;}
if(args.Length==4&&args[0]=="--pokefeur-probe"){PokeFeurRealChecks.Probe(args[1],args[2],args[3]);return;}
if(args.Length==3&&args[0]=="--sword-surprise-probe"){SwordSurpriseIntegrationChecks.Probe(args[1],args[2]);return;}
if(args.Length==2&&args[0]=="--sword-surprise-audit"){SwordSurpriseChecks.Probe(args[1]);return;}
if(args.Length==3&&args[0]=="--swsh-gameplay-probe"){SwordShieldGameplayChecks.Probe(args[1],args[2]);return;}
if(args.Length==2&&args[0]=="--swsh-read-only"){SwordShieldChecks.ProbeReal(args[1],null);return;}
if(args.Length==4&&args[0]=="--swsh-random-probe"){SwordShieldRandomizationChecks.ProbeReal(args[1],args[2],uint.Parse(args[3],System.Globalization.CultureInfo.InvariantCulture));return;}
if(args.Length==3&&args[0]=="--swsh-probe-mod"){SwordShieldChecks.ProbeReal(args[1],args[2]);return;}
if(args.Length==2&&args[0]=="--single-purchase-backend"){SinglePurchaseChecks.Backend(args[1],Check).GetAwaiter().GetResult();Console.WriteLine($"Completed {checks} single-purchase backend checks.");return;}
if(args.Length==1&&args[0]=="--gen7-adjust-only"){Gen7AdjustmentChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} Gen7 adjustment checks.");return;}
if(args.Length==3&&args[0]=="--gen7-adjust-real"){Gen7AdjustmentChecks.Run(Check,Reject);Gen7AdjustmentChecks.RealCopies(args[1],args[2],Check,Reject);Console.WriteLine($"Completed {checks} Gen7 adjustment checks with real copies.");return;}
if(args.Length==3&&args[0]=="--arm-audit-export"){RelearnerPatchChecks.Export(args[1],args[2],Check);Console.WriteLine($"Completed {checks} ARM audit export checks.");return;}
if(args.Length==4&&args[0]=="--relearner-real"){RelearnerPatchChecks.Run(args[1],args[2],args[3],Check);Console.WriteLine($"Completed {checks} USUM relearner checks with real copies.");return;}
if(args.Length==1&&args[0]=="--single-purchase-only"){SinglePurchaseChecks.Schema(Check,Reject);Console.WriteLine($"Completed {checks} single-purchase schema checks.");return;}
if(args.Length==3&&args[0]=="--single-purchase-copies"){SinglePurchaseChecks.Schema(Check,Reject);SinglePurchaseChecks.RealCopies(args[1],args[2],Check,Reject);Console.WriteLine($"Completed {checks} single-purchase copy/integration checks.");return;}
if(args.Length==1&&args[0]=="--interaction-lock-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;var app=new ThreeDS.Progressive.App();app.InitializeComponent();InteractionLockChecks.Run(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} interaction lock checks.");return;
}
if(args.Length==1&&args[0]=="--remote-sprites-only"){RemoteSpriteChecks.Run(Check).GetAwaiter().GetResult();Console.WriteLine($"Completed {checks} remote sprite checks.");return;}
if(args.Length==1&&args[0]=="--global-options-only"){GlobalEditorBridgeChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} global checks.");return;}
if(args.Length==1&&args[0]=="--requested-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;var app=new ThreeDS.Progressive.App();app.InitializeComponent();RequestedIntegrationChecks.RunUi(Check);Review73Checks.RunUi(Check);EditorConvenienceChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});
    thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)throw failure;
    Console.WriteLine($"Completed {checks} requested UI checks.");return;
}
if(args.Length is >=2 and <=4&&args[0]=="--visual-audit"){Exception? failure=null;var ui=new Thread(()=>{try{VisualAudit.Run(args[1],args.ElementAtOrDefault(2) is {Length:>0} source and not "-"?source:null,Check,args.ElementAtOrDefault(3));}catch(Exception ex){failure=ex;}});ui.SetApartmentState(ApartmentState.STA);ui.Start();ui.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} visual audit checks.");return;}
if(args.Length>=3&&args[0]=="--visual-audit-ds"){Exception? failure=null;var ui=new Thread(()=>{try{VisualAudit.RunDs(args[1],args.Skip(2).ToArray(),Check);}catch(Exception ex){failure=ex;}});ui.SetApartmentState(ApartmentState.STA);ui.Start();ui.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} DS visual audit checks.");return;}
if(args.Length==3&&args[0]=="--visual-audit-bdsp"){Exception? failure=null;var ui=new Thread(()=>{try{VisualAudit.RunBdsp(args[1],args[2],Check);}catch(Exception ex){failure=ex;}});ui.SetApartmentState(ApartmentState.STA);ui.Start();ui.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} BDSP visual audit checks.");return;}
if(args.Length==2&&args[0]=="--trainer-power-probe"){var ui=new Thread(()=>{using ThreeDS.Progressive.Services.Nds.NdsSession s=Directory.Exists(args[1])?ThreeDS.Progressive.Services.Bdsp.BdspSession.Open(args[1],null):ThreeDS.Progressive.Services.Nds.NdsProject.Open(args[1],false);BdspUiChecks.PowerDefaults(s);});ui.SetApartmentState(ApartmentState.STA);ui.Start();ui.Join();return;}
if(args.Length==1&&args[0]=="--ui-text-only"){UiTextChecks.Run(Check);Console.WriteLine($"Completed {checks} interface text checks.");return;}
if(args.Length==1&&args[0]=="--all-ui-only"){Exception? failure=null;var ui=new Thread(()=>{try{UiSmoke.Run(Check);RequestedIntegrationChecks.RunUi(Check);Review73Checks.RunUi(Check); UtilityCompletionUiChecks.Run(Check);TitleScreenChecks.RunUi(Check);TitleMovieChecks.RunUi(Check); Tutor6CompatibilityChecks.RunUi(Check); RomToolUiChecks.Run(Check); GlobalEditorBridgeChecks.RunUi(Check); FieldItems6Checks.RunUi(Check); FeatureVisibilityChecks.Run(Check);MasterBatchChecks.RunUi(Check); Tm6CompatibilityChecks.RunUi(Check); GlobalCompletionChecks.RunUi(Check); BattleFacilityChecks.RunUi(Check); BatchGen6Checks.RunUi(Check);}catch(Exception ex){failure=ex;}});ui.SetApartmentState(ApartmentState.STA);ui.Start();ui.Join();if(failure is not null)throw failure;Console.WriteLine($"Completed {checks} UI checks.");return;}
if(args.Length==1&&args[0]=="--mega-diagnostic-only")
{
    MegaAbilityDiagnosticChecks.Run(Check,Reject);
    MegaAbilityDiagnosticChecks.RunComparison(Check,Reject);
    Exception? failure=null;var ui=new Thread(()=>{try{ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;MegaAbilityDiagnosticChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});
    ui.SetApartmentState(ApartmentState.STA);ui.Start();ui.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    Console.WriteLine($"Completed {checks} Mega Evolution ability diagnosis checks.");return;
}
if(args.Length==1&&args[0]=="--optional-templates-only")
{
    OptionalTemplateChecks.Run(Check,Reject);
    Exception? failure=null;var thread=new Thread(()=>{try{ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;var app=new ThreeDS.Progressive.App();app.InitializeComponent();OptionalTemplateChecks.Ui(Check);}catch(Exception ex){failure=ex;}});
    thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    Console.WriteLine($"Completed {checks} optional template checks (synthetic and off-screen; not in game).");return;
}
if(args.Length==1&&args[0]=="--stable-polish-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();StablePolishChecks.Run(Check,Reject);}catch(Exception ex){failure=ex;}});
    thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    Console.WriteLine($"Completed {checks} stable polish checks (off-screen; not interactive).");return;
}
if(args.Length==1&&args[0]=="--mega-ability-sync-only")
{
    MegaAbilitySyncChecks.Run(Check,Reject);
    MegaAbilitySyncChecks.RunBinary(Check,Reject);
    MegaAbilitySyncChecks.RunService(Check);
    Console.WriteLine($"Completed {checks} Mega Ability Sync checks.");return;
}
if(args.Length==3&&args[0]=="--mega-ability-sync-real")
{
    MegaAbilitySyncChecks.RunReal(args[1],args[2],Check);
    Console.WriteLine($"Completed {checks} Mega Ability Sync checks on real files (read only).");return;
}
if(args.Length==1&&args[0]=="--rks-only")
{
    RksUnlockChecks.Run(Check,Reject);
    Console.WriteLine($"Completed {checks} RKS System unlock checks (synthetic; not in game).");return;
}
if(args.Length==5&&args[0]=="--rks-real")
{
    RksUnlockChecks.RunReal(args[1],args[2],args[3],args[4],Check);
    Console.WriteLine($"Completed {checks} RKS System unlock checks on real files (in memory; not in game).");return;
}
if(args.Length==1&&args[0]=="--disguise-only")
{
    DisguiseUnlockChecks.Run(Check,Reject);
    Console.WriteLine($"Completed {checks} Disguise unlock checks (synthetic; not in game).");return;
}
if(args.Length==3&&args[0]=="--disguise-integrity-probe"){using var probeState=new TestState();DisguiseIntegrityProbe.Probe(args[1],args[2]);return;}
if(args.Length==4&&args[0]=="--disguise-integrity-rebuild"){DisguiseIntegrityProbe.Rebuild(args[1],args[2],args[3]);return;}
if(args.Length==4&&args[0]=="--disguise-real")
{
    DisguiseUnlockChecks.RunReal(args[1],args[2],args[3],Check);
    Console.WriteLine($"Completed {checks} Disguise unlock checks on real files (in memory; not in game).");return;
}
if(args.Length==3&&args[0]=="--hotfix03-candidate-probe"){using var probeState=new TestState();Hotfix03CandidateProbe.Probe(args[1],args[2]);return;}
if(args.Length==4&&args[0]=="--hotfix03-candidate-rebuild"){Hotfix03CandidateProbe.Rebuild(args[1],args[2],args[3]);return;}
if(args.Length==4&&args[0]=="--usum-expansion-official"){await UsumExpansionChecks.RunOfficial(args[1],args[2],args[3],Check);Console.WriteLine($"Completed {checks} checks of the official profiles on a real USUM Expansion copy (light copies; not in game).");return;}
if(args.Length is 3 or 4&&args[0]=="--usum-expansion-patches"){UsumExpansionPatchProbe.Run(args[1],args[2],args.Length==4?args[3]:"");return;}
if(args.Length==1&&args[0]=="--nds-boundless-only"){NdsBoundlessChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} Boundless Black 2 checks (synthetic ROM; not in game).");return;}
if(args.Length==3&&args[0]=="--nds-boundless-batch"){NdsBoundlessReal.Batch(args[1],args[2],Check,Reject);Console.WriteLine($"Completed {checks} Boundless Black 2 Batch checks on the real ROM (not in game).");return;}
if(args.Length==4&&args[0]=="--nds-boundless-officials"){NdsBoundlessReal.Officials(args[1],args[2],args[3].Split(','),Check);Console.WriteLine($"Completed {checks} Boundless Black 2 official profile checks on the real ROM (not in game).");return;}
if(args.Length==3&&args[0]=="--nds-boundless-real"){NdsBoundlessReal.Run(args[1],args[2],Check);Console.WriteLine($"Completed {checks} Boundless Black 2 checks on the real ROM (not in game).");return;}
if(args.Length==3&&args[0]=="--nds-matrix-single"){NdsMatrixProbe.Single(args[1],args[2]);return;}
if(args.Length==4&&args[0]=="--profile-apply-real")
{
    await ProfileApplyReal.Run(args[1],args[2],args[3],Check);
    Console.WriteLine($"Completed {checks} checks of a profile applied to a copy of a real extraction (not in game).");return;
}
if(args.Length==3&&args[0]=="--profile-batch-real")
{
    // No TestState: the copies carry the history kept in the project, as in the application.
    await ProfileBatchReal.Run(args[1],args[2],Check);
    Console.WriteLine($"Completed {checks} profile-based Batch checks on a real extraction (two ROMs, repetition of one ROM, equivalence with the runner, source unchanged; not in game).");return;
}
if(args.Length is 4 or 5&&args[0]=="--official-batch-real")
{
    await ProfileBatchReal.Official(args[1],args[2],args[3],args.Length==5?args[4]:null,Check);
    Console.WriteLine($"Completed {checks} checks of a Batch with an official profile on a real extraction (two ROMs and their guides, source unchanged; not in game).");return;
}
if(args.Length>=3&&args[0]=="--profile-migration-real")
{
    // No TestState: the copies keep their history next to them, as in the application. Every check runs; failures are listed at the end.
    var failed=new List<string>();
    ProfileMigrationReal.Run(args[1],args[2..],(ok,name)=>{if(ok)Check(true,name);else{failed.Add(name);Console.WriteLine("FAIL: "+name);}});
    Console.WriteLine($"Completed {checks} migration checks on copies of real data ({failed.Count} failed; originals only read; not in game).");
    if(failed.Count>0){Environment.ExitCode=1;}
    return;
}
if(args.Length==3&&args[0]=="--profile-v2-real")
{
    using var realState=new TestState();await ProfileRealAccreditation.Run(args[1],args[2],Check);
    Console.WriteLine($"Completed {checks} Profile V2 checks on private copies of a real extraction (editor against runner; not in game).");return;
}
if(args.Length==3&&args[0]=="--seed-matrix-real")
{
    using var matrixState=new TestState();DeterministicMatrixProbe.Run(args[1],args[2],Check);
    Console.WriteLine($"Completed {checks} deterministic matrix checks on private copies of a real extraction (not in game).");return;
}
if(args.Length==3&&args[0]=="--seed-matrix-single")
{
    using var singleState=new TestState();DeterministicMatrixProbe.Single(args[1],args[2],Check);
    Console.WriteLine($"Completed {checks} checks of one seeded sequence on a light private copy (not in game).");return;
}
if(args.Length is >=3 and <=5&&args[0]=="--mod-audit-options"){using var auditState=new TestState();ModRandomAudit.Options(args[1],args[2],args.Length>3?args[3]:null,args.Length>4?args[4]:null);return;}
if(args.Length==5&&args[0]=="--mod-audit-apply"){using var auditState=new TestState();ModRandomAudit.Apply(args[1],args[2],args[3],ulong.Parse(args[4]));return;}
if(args.Length==1&&args[0]=="--usum-expansion-only")
{
    using var expansionState=new TestState();UsumExpansionChecks.Run(Check);
    Console.WriteLine($"Completed {checks} USUM Expansion checks with synthetic tables.");return;
}
if(args.Length==4&&args[0]=="--usum-expansion-profile")
{
    await UsumExpansionChecks.RunProfile(args[1],args[2],args[3],Check);
    Console.WriteLine($"Completed {checks} profile checks on a real USUM Expansion copy (light copies; not in game).");return;
}
if(args.Length==3&&args[0]=="--usum-expansion-real")
{
    using var expansionState=new TestState();UsumExpansionChecks.RunReal(args[1],args[2],Check);
    Console.WriteLine($"Completed {checks} checks of a randomized USUM Expansion copy (read only; not in game).");return;
}
if(args.Length==4&&args[0]=="--seed-matrix-verify")
{
    DeterministicMatrixProbe.Verify(args[1],args[2],args[3],Check);
    Console.WriteLine($"Completed {checks} checks of an existing rebuild (no rebuild; not in game).");return;
}
if(args.Length==2&&args[0]=="--seed-matrix-report")
{
    using var reportState=new TestState();DeterministicMatrixProbe.Report(args[1],Check);
    Console.WriteLine($"Completed {checks} checks of a matrix history (read only).");return;
}
if(args.Length==4&&args[0]=="--seed-matrix-rebuild")
{
    DeterministicMatrixProbe.Rebuild(args[1],args[2],args[3],Check);
    Console.WriteLine($"Completed {checks} rebuild checks of a matrix copy (not in game).");return;
}
if(args.Length==3&&args[0]=="--cro-preventive-real")
{
    CroPreventiveIntegrityChecks.RunReal(args[1],args[2],Check);
    Console.WriteLine($"Completed {checks} preventive CRO/CRR integrity checks on real files (temporary projects; not in game).");return;
}
if(args.Length==1&&args[0]=="--cro-editors-only")
{
    CroEditorIntegrityChecks.Run(Check);
    Console.WriteLine($"Completed {checks} preventive CRO/CRR integrity checks of the CRO editors (synthetic; not in game).");return;
}
if(args.Length==4&&args[0]=="--cro-editors-candidates"){CroEditorCandidates.Run(args[1],args[2],args[3],Check);Console.WriteLine($"Completed {checks} INTEG-CRO-04 candidate checks (copies, one rebuild per candidate, reextraction compared). Gameplay NOT tested.");return;}
if(args.Length==6&&args[0]=="--cro-editors-real")
{
    CroEditorIntegrityChecks.RunReal(args[1],args[2],args[3],args[4],args[5],Check);
    Console.WriteLine($"Completed {checks} preventive CRO/CRR integrity checks of the CRO editors on real files (temporary projects; not in game).");return;
}
if(args.Length==1&&args[0]=="--multitype-only")
{
    MultitypeUnlockChecks.Run(Check,Reject);
    Console.WriteLine($"Completed {checks} Multitype unlock checks (synthetic; not in game).");return;
}
if(args.Length==5&&args[0]=="--multitype-real")
{
    MultitypeUnlockChecks.RunReal(args[1],args[2],args[3],args[4],Check);
    Console.WriteLine($"Completed {checks} Multitype unlock checks on real files (in memory; not in game).");return;
}
if(args.Length==1&&args[0]=="--rare-candy-only")
{
    RareCandyMultiUseChecks.Run(Check,Reject);
    RareCandyMultiUseChecks.RunService(Check);
    RareCandyUsumChecks.Run(Check,Reject);
    Console.WriteLine($"Completed {checks} Rare Candy multi-use checks (synthetic; not in game).");return;
}
if(args.Length is 3 or 4&&args[0]=="--rare-candy-usum-real")
{
    RareCandyUsumChecks.RunReal(args[1],args[2],args.Length==4?args[3]:null,Check);
    Console.WriteLine($"Completed {checks} USUM Rare Candy multi-use checks on real files (in memory and temporary fixtures; not in game).");return;
}
if(args.Length==4&&args[0]=="--rare-candy-project")
{
    RareCandyMultiUseChecks.RunProject(args[1],args[2],args[3],Check);
    Console.WriteLine($"Completed {checks} Rare Candy multi-use checks on a private project copy; gameplay NOT tested.");return;
}
if(args.Length is 3 or 4&&args[0]=="--rare-candy-real")
{
    RareCandyMultiUseChecks.RunReal(args[1],args[2],args.Length==4?args[3]:null,Check);
    Console.WriteLine($"Completed {checks} Rare Candy multi-use checks on a real Omega Ruby copy (read only; not in game).");return;
}
if(args.Length is 2 or 3&&args[0]=="--usum-bag-coexistence-real")
{
    UsumBagCoexistenceChecks.RunReal(args[1],args.Length==3?args[2]:null,Check);
    Console.WriteLine($"Completed {checks} USUM Bag.cro coexistence checks on real files (in memory; not in game).");return;
}
if(args.Length==1&&args[0]=="--gen6-persistent-items-ui-only")
{
    Exception? failure=null;var ui=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();Gen6PersistentItemsChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});
    ui.SetApartmentState(ApartmentState.STA);ui.Start();ui.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    Console.WriteLine($"Completed {checks} Gen6 Persistent Items UI checks.");return;
}
if(args.Length==1&&args[0]=="--gen6-persistent-items-only")
{
    Gen6PersistentItemsChecks.Run(Check,Reject);
    Console.WriteLine($"Completed {checks} Gen6 Persistent Items synthetic patch and transaction checks.");return;
}
if(args.Length==1&&args[0]=="--xy-integration-only"){XYIntegrationChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} XY integration synthetic checks (Player Level Caps, recipe contract, trainer classes); no gameplay validated.");return;}
if(args.Length==1&&args[0]=="--gen6-mints-only")
{
    Gen6MintPolicyChecks.Run(Check,Reject);
    Console.WriteLine($"Completed {checks} Gen6 mint synthetic policy, native patch and transaction checks; no gameplay validated.");return;
}
if(args.Length==1&&args[0]=="--patch-capability-only")
{
    PatchCapabilityChecks.Run(Check,Reject);
    PatchCapabilityChecks.RunPersistentItems(Check,Reject);
    PatchInteractionChecks.Run(Check,Reject);
    PatchCapabilityChecks.RunShinyRate(Check,Reject);
    Exception? failure=null;var ui=new Thread(()=>{try{ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;PatchCapabilityChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});
    ui.SetApartmentState(ApartmentState.STA);ui.Start();ui.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    Console.WriteLine($"Completed {checks} patch capability checks.");return;
}
if(args.Length==1&&args[0]=="--profiles-only")
{
    ShareableProfileChecks.Run(Check,Reject);
    ShareableProfileChecks.RunExecutor(Check).GetAwaiter().GetResult();
    Exception? failure=null;var ui=new Thread(()=>{try{ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;ShareableProfileChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});
    ui.SetApartmentState(ApartmentState.STA);ui.Start();ui.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    Console.WriteLine($"Completed {checks} shareable profile checks.");return;
}
if(args.Length==1&&args[0]=="--player-caps-recipe-only"){PlayerLevelCapRecipeChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} Player Level Caps recipe checks.");return;}
if(args.Length==1&&args[0]=="--definitive-game-data-only")
{
    DefinitiveGameDataChecks.Run(Check,Reject);
    await DefinitiveProfileProvenanceChecks.Run(Check);
    Exception? failure=null;var ui=new Thread(()=>{try{DefinitiveGameDataChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});
    ui.SetApartmentState(ApartmentState.STA);ui.Start();ui.Join();if(failure is not null)throw failure;
    Console.WriteLine($"Completed {checks} Definitive Game Data checks.");return;
}
if(args.Length==4&&args[0]=="--usum-mints-distribution-real-copies"){await UsumMintDistributionRealChecks.Run(args[1],args[2],args[3],Check);Console.WriteLine($"Completed {checks} private mint distribution checks.");return;}
if(args.Length==1&&args[0]=="--usum-mints-distribution-only"){UsumMintDistributionChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} USUM mint distribution checks.");return;}
if(args.Length is 3 or 4&&args[0]=="--rerandomize-cycle-probe"){RerandomizeCycleChecks.Run(args[1],args[2],Check,args.Length==4?args[3]:null);Console.WriteLine($"Completed {checks} private re-extraction cycle checks; gameplay NOT tested.");return;}
if(args.Length==3&&args[0]=="--usum-mints-project-regression"){UsumMintProjectRegressionChecks.Run(args[1],args[2],Check);Console.WriteLine($"Completed {checks} private USUM mint project regression checks.");return;}
if(args.Length==1&&args[0]=="--usum-mints-only"){UsumNatureMintChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} USUM mint checks.");return;}
if(args.Length==4&&args[0]=="--usum-mints-compatibility-probe"){UsumNatureMintChecks.CompatibilityProbe(args[1],args[2],args[3],Check,Reject);Console.WriteLine($"Completed {checks} USUM mint compatibility checks (real code/Bag; synthetic items/texts).");return;}
if(args.Length==1&&args[0]=="--usum-mints-ui-only"){
    Exception? failure=null;var thread=new Thread(()=>{try{UsumNatureMintChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});
    thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)throw failure;
    Console.WriteLine($"Completed {checks} USUM mint UI checks.");return;
}
if(args.Length==1&&args[0]=="--requested-only"){RequestedIntegrationChecks.Run(Check,Reject);Review73Checks.Run(Check,Reject);Console.WriteLine($"Completed {checks} requested checks.");return;}
if(args.Length==1&&args[0]=="--trades6-only"){Trade6Checks.Run(Check,Reject);Console.WriteLine($"Completed {checks} Gen6 trade checks.");return;}
if(args.Length==1&&args[0]=="--usum-mint-icons-only"){UsumMintIconChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} mint icon checks.");return;}
if(args.Length==1&&args[0]=="--sm-marts-only"){MartSmChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} SM mart checks.");return;}
if(args.Length==1&&args[0]=="--native-wild7-only"){NativeGen7WildChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} native Wild Gen7 checks.");return;}
if(args.Length==1&&args[0]=="--starter-text-only"){StarterTextChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} starter text checks.");return;}
if(args.Length==1&&args[0]=="--tm6-compatibility-only"){Tm6CompatibilityChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} Gen6 TM/HM compatibility checks.");return;}
if(args.Length==1&&args[0]=="--shiny-batch-only"){ShinyBatchChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} Shiny Batch checks.");return;}
if(args.Length==1&&args[0]=="--catch-batch-only"){CatchBatchChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} Catch Zones Batch checks.");return;}
if(args.Length==1&&args[0]=="--native-gen6-only"){NativeGen6BatchChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} native Gen6 Batch checks.");return;}
if(args.Length==1&&args[0]=="--batch-gen6-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{BatchGen6Checks.RunUi(Check);}catch(Exception ex){failure=ex;}});
    thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)throw failure;
    Console.WriteLine($"Completed {checks} targeted Gen6 Batch checks.");return;
}
if(args.Length==1&&args[0]=="--statics7-batch-only"){NativeGen7StaticChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} native Gen7 static checks.");return;}
if(args.Length==1&&args[0]=="--master-batch-only"){MasterBatchChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} native master batch checks.");return;}
if(args.Length>=4&&args[0]=="--portable-history-probe"&&(args[1]=="export"&&args.Length==7||args[1]=="import"&&args.Length==5&&args[4] is "recipe" or "profile"||args[1]=="batch"&&args.Length==5)){PortableHistoryProbe.Run(args,Check);Console.WriteLine($"Completed {checks} portable history real-copy checks; gameplay NOT tested.");return;}
if(args.Length==1&&args[0]=="--trainer-mega-stone-only"){TrainerMegaStoneChecks.Run(Check);TrainerMegaStoneChecks.RunGen6(Check);Console.WriteLine($"Completed {checks} trainer Mega stone checks (synthetic; no ROM, not in game).");return;}
if(args.Length==1&&args[0]=="--trainer-move-power-only"){TrainerMovePowerChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} Progressive Move Power checks (synthetic; no ROM, not in game).");return;}
if(args.Length==1&&args[0]=="--trainer-move-power-reference"){TrainerMovePowerScenario.PrintReference();return;}
if(args.Length==1&&args[0]=="--parity-options-only"){ParityOptionsChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} checks of the options shared with DS (synthetic).");return;}
if(args.Length>=3&&args[0]=="--mechanics3ds-real"){Mechanics3dsRealChecks.Run(args[1],args[2],args[3..],Check);Console.WriteLine($"Completed {checks} checks of the 3DS code mechanics on copies of real files (not gameplay).");return;}
if(args.Length==3&&args[0]=="--swsh-maps-real")
{
    Exception? failure=null;var thread=new Thread(()=>{try{ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;var app=new ThreeDS.Progressive.App();app.InitializeComponent();SwitchMapChecks.Real(args[1],args[2],Check);}catch(Exception ex){failure=ex;}});
    thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    Console.WriteLine($"Completed {checks} checks of the Sword/Shield map editor (real extraction, only read; not gameplay).");return;
}
if(args.Length is 2 or 3&&args[0]=="--parity-options-real"){if(args.Length==2)ParityOptionsChecks.Real(args[1],Check);else if(args[2]=="badges")ParityOptionsChecks.BadgeShop(args[1],Check);else if(args[2]=="taught")ParityOptionsChecks.Taught(args[1],Check);else if(args[2]=="templates")GameTemplateChecks.Real(args[1],Check);else if(args[2]=="studio")GameTemplateChecks.Studio(args[1],Check);else if(args[2]=="guided")GuidedGameChecks.Run(args[1],Check);else if(args[2]=="facilities")FacilityChecks.Real(args[1],Check);else throw new ArgumentException("Parte desconocida: "+args[2]);Console.WriteLine($"Completed {checks} checks of the options shared with DS on a real game (nothing written).");return;}
if(args.Length==1&&args[0]=="--text-bank-only"){TextBankChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} checks of the text editor (synthetic).");return;}
if(args.Length==2&&args[0]=="--text-bank-real"){TextBankChecks.Real(args[1],Check);Console.WriteLine($"Completed {checks} checks of the text editor on a real game (nothing written in it).");return;}
if(args.Length==1&&args[0]=="--pre-evolution-moves-only"){PreEvolutionMovesChecks.Run(Check);Console.WriteLine($"Completed {checks} checks of the moves of pre-evolutions (synthetic).");return;}
if(args.Length==2&&args[0]=="--pre-evolution-moves-real"){PreEvolutionMovesChecks.Real(args[1],Check);Console.WriteLine($"Completed {checks} checks of the moves of pre-evolutions on a real game (nothing written).");return;}
if(args.Length==1&&args[0]=="--levelup-power-only"){LevelUpPowerScalingChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} Level Up power scaling checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--portable-history-only"){PortableHistoryChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} portable history checks (synthetic USUM/XY tables; no ROM, not in game).");return;}
if(args.Length==1&&args[0]=="--tm-default-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;var app=new ThreeDS.Progressive.App();app.InitializeComponent();MasterBatchChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});
    thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)throw failure;
    Console.WriteLine($"Completed {checks} TM default and master UI component checks.");return;
}
if(args.Length==1&&args[0]=="--tm7-text-only"){TmDescriptionChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} TM description checks.");return;}
if(args.Length==1&&args[0]=="--title-movies-only"){TitleMovieChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} movie checks.");return;}
if(args.Length==1&&args[0]=="--performance-only"){PerformanceChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} performance integrity checks.");return;}
if(args.Length==1&&args[0]=="--pickup-only"){PickupChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} Pickup checks.");return;}
if(args.Length==1&&(args[0]=="--global-apply-only"||args[0]=="--global-apply-ui-only"))
{
    if(args[0]=="--global-apply-only")GlobalApplicationChecks.Run(Check,Reject).GetAwaiter().GetResult();
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;GlobalApplicationChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} global application checks (synthetic replay; UI off-screen).");return;
}
if(args.Length==1&&args[0]=="--guidance-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;GuidanceChecks.Run(Check,Reject);GuidanceChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} guidance checks (off-screen, not interactive).");return;
}
if(args.Length==1&&args[0]=="--undo-template-regression-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{UndoTemplateRegressionChecks.Run(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} undo/template regression checks.");return;
}
if(args.Length==1&&args[0]=="--transaction-races-only"){TransactionRaceChecks.Run(Check);Console.WriteLine($"Completed {checks} transaction race checks.");return;}
if(args.Length==1&&args[0]=="--undo-toctou-only"){UndoToctouChecks.Run(Check);Console.WriteLine($"Completed {checks} undo TOCTOU checks.");return;}
if(args.Length is 1 or 2&&args[0]=="--history-capture-only")
{
    HistoryCaptureChecks.Run(Check,Reject,args.ElementAtOrDefault(1));
    if(args.Length==2&&args[1]!="closing"){Console.WriteLine($"Completed {checks} history capture checks ({args[1]}).");return;}
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;HistoryCaptureChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    Console.WriteLine($"Completed {checks} history capture checks (synthetic USUM/XY tables; no ROM, not in game).");return;
}
if(args.Length==1&&args[0]=="--profile-v2-conversion-only"){ProfileV2ConversionChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} Profile V2 conversion checks (Global Template v1, Profile V1, legacy stream and xy-v1, contents, export; synthetic, no ROM, no project, not in game).");return;}
if(args.Length==1&&args[0]=="--profile-v2-history-only"){ProfileV2HistoryChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} Profile V2 history checks (creation from the effective history, identities and seeds, embedded legacy streams, composed blocks, omissions; synthetic, read only, no ROM, not in game).");return;}
if(args.Length is 1 or 2&&args[0]=="--profile-runner-only"){ProfileRunnerChecks.Run(Check,Reject,args.ElementAtOrDefault(1)).GetAwaiter().GetResult();Console.WriteLine($"Completed {checks} Profile V2 runner checks (planning, synthetic executors, transactions and Historial V3, application undo/redo, legacy blocks against the original engine; synthetic projects, no ROM, not in game).");return;}
if(args.Length is 1 or 2&&args[0]=="--profile-executors-only"){ProfileExecutorChecks.Run(Check,args.ElementAtOrDefault(1)).GetAwaiter().GetResult();Console.WriteLine($"Completed {checks} Profile V2 executor checks (main randomizers against the editors in XY, ORAS, SM and USUM; configuration, seeds, isolation, History V3, mixed profiles; synthetic projects, no ROM, not in game).");return;}
if(args.Length==1&&args[0]=="--profile-manual-review-only"){ProfileManualChecks.Review(Check).GetAwaiter().GetResult();Console.WriteLine($"Completed {checks} Profile V2 manual edit review checks (declared conditions through History V3, pending saves; synthetic projects, no ROM, not in game).");return;}
if(args.Length==1&&args[0]=="--profile-templates-review-only"){ProfileTemplateChecks.RunReview(Check).GetAwaiter().GetResult();Console.WriteLine($"Completed {checks} Profile V2 template review checks (composed block conditions, built-in balance rules against the editor, mixed application with C2, C3, C4, D1 and D2: undo, redo and failure; synthetic projects, no ROM, not in game).");return;}
if(args.Length==1&&args[0]=="--profile-restore-review-only"){ProfileV2HistoryChecks.RestoreReview(Check);Console.WriteLine($"Completed {checks} Profile V2 restoration review checks (a map edit and its local restoration left out together only with complete evidence; synthetic journals, read only, no ROM, not in game).");return;}
if(args.Length==1&&args[0]=="--profile-maps-review-only"){ProfileMapChecks.RunReview(Check).GetAwaiter().GetResult();Console.WriteLine($"Completed {checks} Profile V2 map review checks (compressed members read as the map editor reads them, local restorations with incomplete evidence, read dependencies of a proposal; synthetic projects and journals, no ROM, not in game).");return;}
if(args.Length==1&&args[0]=="--profile-native-review-only"){ProfileNativeChecks.Review(Check).GetAwaiter().GetResult();Console.WriteLine($"Completed {checks} Profile V2 native mechanic review checks (R01 read dependencies of runs with and without changes, order kept by the rebuilt profile; R02 Shiny Rate with and without DEFINITIVE_BATCH_REPLAY; synthetic, no ROM, not in game).");return;}
if(args.Length==1&&args[0]=="--profile-gameplay-review-only"){ProfileGameplayChecks.Review(Check).GetAwaiter().GetResult();Console.WriteLine($"Completed {checks} Profile V2 gameplay review checks (R01 registry of the earlier phases, R02 SHA-256 inventory of the relearner stage, R03 cancellation while the engine runs, R04 class name evidence; synthetic, no ROM, not in game).");return;}
if(args.Length is 6 or 10&&args[0]=="--official-catalog-manager")
{
    int fail=0;void Report(bool ok,string m){Console.WriteLine((ok?"PASS ":"FAIL ")+m);if(!ok)fail++;}
    var sources=(args.Length==10?OfficialCatalogAuthoring.Titles:["X","OR","S","UM"]).Select((t,i)=>(t,args[2+i])).ToArray();
    Exception? failure=null;
    var thread=new Thread(()=>{try{ProfileManagerChecks.Real(args[1],sources,Report,m=>Console.WriteLine("NOTE "+m));}catch(Exception ex){failure=ex;}});
    thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();
    if(failure is not null){Console.WriteLine("FAIL "+failure);fail++;}
    Console.WriteLine(fail==0?"PASS OFFICIAL CATALOG MANAGER":"FAIL OFFICIAL CATALOG MANAGER: "+fail);
    Environment.Exit(fail==0?0:1);
}
if(args.Length==1&&args[0]=="--profile-manager-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{ProfileManagerChecks.Run(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} profile manager checks (P1.5: library, import of every format, edits, selection, seeds, plan, apply, undo/redo, view and captures; synthetic executors and the production legacy engine on synthetic projects, no ROM, not in game).");return;
}
if(args.Length==1&&args[0]=="--profile-integration-only"){ProfileIntegrationChecks.Run(Check).GetAwaiter().GetResult();Console.WriteLine($"Completed {checks} profile integration checks (editor → Historial V3 → Profile V2 → library → export/import → runner and Batch → Historial V3, undo/redo, migration of older histories and recipe assets; synthetic, no ROM, not in game).");return;}
if(args.Length is 1 or 2&&args[0]=="--profile-batch-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{ProfileBatchChecks.Run(Check,args.ElementAtOrDefault(1));}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} profile-based Batch checks (P1.6: plan, per-ROM dr-seed-1 seeds, several ROMs, repetition from the manifest, equivalence with the runner, recorded and regenerated seeds, converted recipe through the legacy engine, selection, failures, cancellation, isolated copies, view and captures; synthetic projects and a stand-in rebuild, no ROM, not in game).");return;
}
if(args.Length==1&&args[0]=="--profile-regenerate-characterization-only"){ProfileRegenerateCharacterizationChecks.Run(Check);Console.WriteLine($"Completed {checks} H-01 characterization checks («Nuevas semillas, mismas reglas» on Gen7 TM and USUM tutor drafts, Gen7 shops and studio templates with ProfileRunner and ProfileBatch; keeps their recorded seed so they plan and repeat in every ROM (P2.2-H01), Gen6 TMs as control; D-10 Better Movesets without random species, XY and USUM; synthetic projects, plans only, no ROM, not in game).");return;}
if(args.Length is 11 or 12&&args[0] is "--official-catalog-author" or "--official-catalog-evidence")
{
    int fail=0;var sources=OfficialCatalogAuthoring.Titles.Select((t,i)=>(t,args[3+i])).ToDictionary(p=>p.t,p=>p.Item2);
    void Report(bool ok,string m){Console.WriteLine((ok?"PASS ":"FAIL ")+m);if(!ok)fail++;}
    if(args[0]=="--official-catalog-author")
    {
        OfficialCatalogAuthoring.RelearnerIncluded=args.Length==12&&args[11]=="relearner";
        await OfficialCatalogAuthoring.Author(args[1],args[2],sources,Report,m=>Console.WriteLine("NOTE "+m));
    }
    else await OfficialCatalogAuthoring.Evidence(args[1],args[2],sources,Report,m=>Console.WriteLine("NOTE "+m),args.Length==12?args[11]:null);
    Console.WriteLine(fail==0?"PASS OFFICIAL CATALOG "+args[0][19..].ToUpperInvariant():"FAIL OFFICIAL CATALOG: "+fail);
    Environment.Exit(fail==0?0:1);
}
if(args.Length==4&&args[0]=="--official-catalog-relearner")
{
    int fail=0;
    bool works=await OfficialCatalogAuthoring.Relearner(args[1],new Dictionary<string,string>{["US"]=args[2],["UM"]=args[3]},(ok,m)=>{Console.WriteLine((ok?"PASS ":"FAIL ")+m);if(!ok)fail++;},m=>Console.WriteLine("NOTE "+m));
    Console.WriteLine("RELEARNER "+(works?"INCLUDED":"EXCLUDED"));
    Environment.Exit(fail==0?0:1);
}
if(args.Length==1&&args[0]=="--level-guide-only"){LevelGuideChecks.Run(Check);Console.WriteLine($"Completed {checks} level guide checks (story order of milestones, important trainers and bosses per window for XY, ORAS, SM and USUM, unplaced trainers, Totems and the Ultra Necrozma ceiling, absent parts, installed and absent Player Level Caps, header, synthetic projects read without species, moves or items and without changing bytes or history, file rules; synthetic only, no ROM, not in game).");return;}
if(args.Length==1&&args[0]=="--rom-analysis-only"){RomAnalysisChecks.Ui(()=>RomAnalysisChecks.Run(Check));Console.WriteLine($"Completed {checks} ROM analysis checks (synthetic X/Y, ORAS and USUM projects).");return;}
if(args.Length==1&&args[0]=="--official-catalog-only"){OfficialCatalogChecks.Run(Check);OfficialCatalogRuntimeChecks.Run(Check).GetAwaiter().GetResult();Console.WriteLine($"Completed {checks} official catalog checks (manifest strict reading, SHA-256 and application version, per-title selection for USUM, XY, ORAS and SM, precomposed variants never together, reduced families, per-run documents with deterministic identities, 4 MiB limit, ProfileRunner plan of every family with the default selection and every add-on; synthetic manifest, documents and projects, plans only, no ROM, not in game).");return;}
if(args.Length==1&&args[0]=="--profile-accreditation-only"){ProfileAccreditationChecks.Run(Check).GetAwaiter().GetResult();Console.WriteLine($"Completed {checks} Profile V2 accreditation checks (P1.4-E: Wild template properties, installed trainer tables as evidence, stored recipe order; synthetic, no ROM, not in game).");return;}
if(args.Length==1&&args[0]=="--profile-native-transversal-only"){ProfileTransversalChecks.Run(Check).GetAwaiter().GetResult();Console.WriteLine($"Completed {checks} Profile V2 transversal native checks (P1.4-D4-D: trades.accept-any in USUM, BattlePatch with battle code in template.csv and the studio, Gen7 studio shops with their recorded CRO/CRR mode, single purchase and its white list, the recorded Disguise repair, the general repair refusal, the blocked X/Y reminder repair and preventive Mega, composition with late failure, undo and redo; synthetic projects, no ROM, not in game).");return;}
if(args.Length==1&&args[0]=="--profile-native-addons-only"){ProfileAddonChecks.Run(Check).GetAwaiter().GetResult();Console.WriteLine($"Completed {checks} Profile V2 native add-on checks (patch.player-level-caps, patch.nature-mints, patch.nature-mints-icons, patch.persistent-items, patch.alpha-system and patch.mega-ability-sync against their installers; recorded tables and CRO modes, environment independence, local pinned icon images, experimental and accredited-only X/Y variants refused, strict instructions, byte conditions, installed states, composition on one Battle.cro with undo, redo and late failure; synthetic files and catalogs, no ROM, not in game).");return;}
if(args.Length==1&&args[0]=="--profile-native-gameplay-only"){ProfileGameplayChecks.Run(Check).GetAwaiter().GetResult();Console.WriteLine($"Completed {checks} Profile V2 native gameplay patch checks (patch.catch-zones, patch.move-relearner, patch.mega-unlock, patch.trainer-classes, patch.rare-candy, patch.disguise and patch.multitype against their installers; manifest identity, engine isolation, strict instructions, byte conditions, installed states, blocked variants, shared files, mixed profiles with undo and redo; synthetic files, manifest, profiles and engine stand-in, no ROM, not in game).");return;}
if(args.Length is 1 or 2&&args[0]=="--profile-native-integrity-only"){ProfileNativeChecks.Run(Check,args.ElementAtOrDefault(1)).GetAwaiter().GetResult();Console.WriteLine($"Completed {checks} Profile V2 native mechanic checks (patch.cro-integrity, trades.accept-any, patch.o-power, patch.shiny-rate and patch.gen7-adjustments against their installers; strict instructions, byte conditions, CRO inventory and CRR option, idempotence, code.bin aliases, blocked variants, mixed profiles with undo and redo; synthetic binaries, CROs and texts, no ROM, not in game).");return;}
if(args.Length is 1 or 2&&args[0]=="--profile-maps-only"){ProfileMapChecks.Run(Check,args.ElementAtOrDefault(1)).GetAwaiter().GetResult();Console.WriteLine($"Completed {checks} Profile V2 map checks (map.npc-view, map.npc-move, map.nurse, map.catch-zone, map.trainer-facing and map.visible-grass against their editors; strict instructions, conditions, Gen7 identity, X/Y grass seeds, blocked variants, local restorations, mixed profiles; synthetic projects, no ROM, not in game).");return;}
if(args.Length is 1 or 2&&args[0]=="--profile-templates-only"){ProfileTemplateChecks.Run(Check,args.ElementAtOrDefault(1)).GetAwaiter().GetResult();Console.WriteLine($"Completed {checks} Profile V2 template checks (template.csv and template.authored against their editors; custom, shipped and built-in balance, evolutions, the five studio kinds, content and rules, seeds, blocks, native mechanics, mixed profiles; synthetic projects, no ROM, not in game).");return;}
if(args.Length==1&&args[0]=="--king-shield-only"){KingShield6Checks.Run(Check,Reject);Console.WriteLine($"Completed {checks} King's Shield checks (synthetic, not in game).");return;}
if(args.Length==1&&args[0]=="--profile-economy-only"){ProfileManualChecks.Economy(Check).GetAwaiter().GetResult();Console.WriteLine($"Completed {checks} item price profile checks (record.edit item-prices; synthetic, no ROM, not in game).");return;}
if(args.Length is 1 or 2&&args[0]=="--profile-manual-only"){ProfileManualChecks.Run(Check,args.ElementAtOrDefault(1)).GetAwaiter().GetResult();Console.WriteLine($"Completed {checks} Profile V2 manual edit checks (record.edit and records.without-megas against their editors; absolute, relative and after-random edits, preconditions, CRO modes, History V3, mixed profiles; synthetic projects, no ROM, not in game).");return;}
if(args.Length is 1 or 2&&args[0]=="--profile-editors-only"){ProfileSecondaryChecks.Run(Check,args.ElementAtOrDefault(1)).GetAwaiter().GetResult();Console.WriteLine($"Completed {checks} Profile V2 secondary editor checks (TMs, tutors, shops, trades, statics, field items and Pickup against their editors; CRO modes, History V3, mixed profiles; synthetic projects, no ROM, not in game).");return;}
if(args.Length==1&&args[0]=="--profile-v2-only"){ProfileV2Checks.Run(Check,Reject);Console.WriteLine($"Completed {checks} Profile V2 checks (contract, reader and writer, integrity, registry; synthetic, no ROM, no project, not in game).");return;}
if(args.Length==1&&args[0]=="--history-v3-only"){HistoryV3Checks.Run(Check,Reject);Console.WriteLine($"Completed {checks} history extension checks (synthetic; no ROM, not in game).");return;}
if(args.Length==1&&args[0]=="--seed-integration-only")
{
    // Off-screen STA thread: the move editor's tool route is part of the checks.
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();SeedIntegrationChecks.Run(Check,Reject);}catch(Exception ex){failure=ex;}});
    thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    Console.WriteLine($"Completed {checks} seed integration checks (dr-seed-1 in the main and secondary 3DS randomizations; synthetic XY/ORAS/SM/USUM tables, no ROM, not in game).");return;
}
if(args.Length==1&&args[0]=="--input-equivalence-only")
{
    // Off-screen STA thread, as for seed integration: the trainer engine runs its own STA host.
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();InputEquivalenceChecks.Run(Check,Reject);}catch(Exception ex){failure=ex;}});
    thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    Console.WriteLine($"Completed {checks} input equivalence checks (session tables versus credited files; synthetic XY/ORAS/SM/USUM tables, no ROM, not in game).");return;
}
if(args.Length==1&&args[0]=="--seed-only"){SeedChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} seed checks (dr-seed-1 vectors, contexts, scopes; synthetic, no ROM, not in game).");return;}
if(args.Length==1&&args[0]=="--history-inspection-only"){HistoryInspectionChecks.Run(Check);Console.WriteLine($"Completed {checks} history inspection checks.");return;}
if(args.Length==1&&args[0]=="--rebuild-stability-only"){RebuildStabilityChecks.Run(Check);Console.WriteLine($"Completed {checks} rebuild stability checks.");return;}
if(args.Length==1&&args[0]=="--rom-extraction-only"){RomExtractionChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} ROM extraction checks (synthetic containers).");return;}
if(args.Length==1&&args[0]=="--rebuild-cache-only"){RebuildCacheChecks.Run(Check);Console.WriteLine($"Completed {checks} rebuild cache checks.");return;}
if(args.Length==1&&args[0]=="--titles6-only"){TitleScreenChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} Gen6 title checks.");return;}
if(args.Length==1&&args[0]=="--tutors6-only"){Tutor6Checks.Run(Check,Reject);Tutor6CompatibilityChecks.Run(Check,Reject);BatchSourcePolicyChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} ORAS tutor checks.");return;}
if(args.Length==1&&args[0]=="--utility-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;var app=new ThreeDS.Progressive.App();app.InitializeComponent();UtilityCompletionUiChecks.Run(Check);TitleScreenChecks.RunUi(Check);TitleMovieChecks.RunUi(Check);Tutor6CompatibilityChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});
    thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)throw failure;
    Console.WriteLine($"Completed {checks} utility and ORAS tutor UI checks.");return;
}
if(args.Length==1&&args[0]=="--nds-ui-only"){Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;NdsUiChecks.RunUi(Check);TextBankChecks.Ui(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)throw failure;Console.WriteLine($"Completed {checks} DS randomizer UI checks (off-screen; not interactive).");return;}
if(args.Length==3&&args[0]=="--trainer-dump"){TrainerDump.Run(args[1],args[2]);return;}
if(args.Length==2&&args[0]=="--place-names"){PlaceNameChecks.Real(args[1]);return;}
if(args.Length==5&&args[0]=="--xy-rom-check"){XYRecipeProbe.CheckRom(args[1],args[2],args[3],args[4],Check);Console.WriteLine($"Completed {checks} X/Y checks on one re-extracted Batch ROM (not in game).");return;}
if(args.Length==6&&args[0]=="--xy-recipe-probe"){XYRecipeProbe.Run(args[1],args[2],args[3],args[4],int.Parse(args[5]),Check);Console.WriteLine($"Completed {checks} X/Y recipe checks on real Batch ROMs (rebuilt and re-extracted; not in game).");return;}
if(args.Length>=3&&args[0]=="--xy-integration-probe")
{
    // Writes only inside the given isolated project copy and undoes its own history entries.
    string mode=args[1],root=args[2];
    if(mode=="inspect"&&args.Length==3)XYIntegrationProbe.Inspect(root);
    else if(mode=="preview"&&args.Length==3)XYIntegrationProbe.PreviewOnly(root,Check);
    else if(mode=="order"&&args.Length>3)XYIntegrationProbe.Order(root,args[3..],Check);
    else if(mode=="apply"&&args.Length>3)XYIntegrationProbe.Apply(root,args[3..],Check);
    else{Console.Error.WriteLine("Uso: --xy-integration-probe inspect|preview <proyecto> | order|apply <proyecto> <pasos...>");Environment.Exit(2);}
    Console.WriteLine($"Completed {checks} XY integration checks on a real project copy (not in game).");return;
}
if(args.Length==4&&args[0]=="--template-load-probe")
{
    // Read only: loads a Global Template, or a history exported from «Historial», as the app does, and prints what it holds.
    var loaded=ThreeDS.Progressive.Services.GlobalTemplateDocument.Load(args[1],args[2],int.Parse(args[3],System.Globalization.CultureInfo.InvariantCulture));
    Console.WriteLine($"{loaded.Name} · {loaded.Game} · {loaded.Actions.Count} acciones · {loaded.SettingsCount} líneas RandSettings · {ThreeDS.Progressive.Services.ManualOperations.Read(loaded).Length} modificaciones exactas");
    foreach(string action in loaded.Actions)Console.WriteLine("  "+action);
    return;
}
if(args.Length>=2&&args[0]=="--story-probe"){Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;TrainerStoryChecks.Probe(args[1..],Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)throw failure;Console.WriteLine($"Completed {checks} story chronology checks (real data in memory; nothing written).");return;}
if(args.Length>=2&&args[0]=="--xy-curve-probe"){Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;XYCurveProbe.Run(args[1..],Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)throw failure;Console.WriteLine($"Completed {checks} X/Y trainer curve checks (real data in memory; nothing written).");return;}
if(args.Length>=3&&args[0]=="--xy-scaling-report"){Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;XYScalingV2Probe.Run(args[1],args[2..],Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)throw failure;Console.WriteLine($"Completed {checks} X/Y trainer scaling V2 checks (real data in memory; sources not written).");return;}
if(args.Length==2&&args[0]=="--xy-scaling-persistence-probe"){Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;XYScalingV2Probe.RunPersistence(args[1],Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)throw failure;Console.WriteLine($"Completed {checks} X/Y trainer scaling persistence checks (real data in memory; source not written).");return;}
if(args.Length==3&&args[0]=="--nds-ui-probe"){Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;NdsUiChecks.Probe(args[1],args[2]);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)throw failure;return;}
if(args.Length==1&&args[0]=="--nds-map-layout-only"){PlatinumMapLayoutChecks.Run(Check);Console.WriteLine($"Completed {checks} Platinum map layout checks (synthetic).");return;}
if(args.Length==3&&args[0]=="--nds-map-terrain-probe"){PlatinumTerrainChecks.Probe(args[2],args[1]);return;}
if(args.Length==3&&args[0]=="--nds-npc-structure-probe"){NdsNpcStructureChecks.Probe(args[2],args[1]);return;}
if(args.Length==1&&args[0]=="--nds-npc-structure-only"){NdsNpcStructureChecks.Run(Check);Console.WriteLine($"Completed {checks} DS structural NPC checks (synthetic).");return;}
if(args.Length==5&&args[0]=="--nds-live-ui-probe")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;NdsLiveUiProbe.Run(args[1],args[2],int.Parse(args[3]),int.Parse(args[4]));}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();return;
}
if(args.Length>=3&&args[0]=="--universal-open-live-probe"){Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();UniversalOpenLiveProbe.Run(args[1],args[2..]);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();return;}
if(args.Length==1&&args[0]=="--nds-project-format-only"){NdsProjectFormatChecks.Run(Check);Console.WriteLine($"Completed {checks} DS project format checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--nds-project-resilience-only"){Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;NdsProjectResilienceChecks.Run(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} DS project resilience checks (synthetic ROMs, real file system; UI off-screen).");return;}
if(args.Length>=4&&args[0]=="--nds-project-resilience-probe"&&int.TryParse(args[2],out int resilienceOperations)&&resilienceOperations is >=20 and <=5000){NdsProjectResilienceChecks.Probe(args[1],resilienceOperations,args[3..]);return;}
if(args.Length==1&&args[0]=="--nds-project-open-only"){NdsProjectOpenChecks.Run(Check);Console.WriteLine($"Completed {checks} DS project opening checks (synthetic ROMs, real file system).");return;}
if(args.Length==1&&args[0]=="--nds-project-transactions-only"){NdsProjectTransactionChecks.Run(Check);Console.WriteLine($"Completed {checks} DS project transaction checks (synthetic ROMs, real file system).");return;}
if(args.Length>=3&&args[0]=="--nds-project-transactions-probe"){NdsProjectTransactionChecks.Probe(args[1],args[2..]);return;}
if(args.Length==1&&args[0]=="--nds-project-store-only"){NdsProjectStoreChecks.Run(Check);Console.WriteLine($"Completed {checks} DS project store checks (real file system, temporary folder).");return;}
if(args.Length==2&&args[0]=="--nds-project-store-probe"){NdsProjectStoreChecks.Run(Check,args[1]);Console.WriteLine($"Completed {checks} DS project store checks (real file system, {args[1]}).");return;}
if(args.Length>=4&&args[0]=="--nds-project-save-bench"&&int.TryParse(args[2],out int benchRandomizations)&&benchRandomizations is >=1 and <=200){NdsProjectSaveBench.Run(args[1],benchRandomizations,args[3..]);return;}
if(args.Length>=3&&args[0]=="--nds-project-measure"){NdsProjectMeasure.Run(args[1],args[2..]);return;}
if(args.Length==1&&args[0]=="--universal-open-only"){Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;UniversalOpenChecks.Run(Check);UniversalOpenChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)throw failure;Console.WriteLine($"Completed {checks} universal open checks (synthetic and off-screen; not interactive).");return;}
if(args.Length==1&&args[0]=="--project-detector-only"){ProjectDetectorChecks.Run(Check);Console.WriteLine($"Completed {checks} project detector checks (synthetic).");return;}
if(args.Length>=3&&args[0]=="--project-detector-probe"){ProjectDetectorChecks.Probe(args[1],args[2..]);return;}
if(args.Length==3&&args[0]=="--nds-npc-script-probe"){NdsNpcScriptChecks.Probe(args[2],args[1]);return;}
if(args.Length==1&&args[0]=="--nds-npc-script-only"){NdsNpcScriptChecks.Run(Check);Console.WriteLine($"Completed {checks} DS NPC script checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--nds-npc-script-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;NdsNpcScriptChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} DS NPC script UI checks (off-screen).");return;
}
if(args.Length==1&&args[0]=="--nds-npc-structure-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;NdsNpcStructureChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} DS structural NPC UI checks (off-screen).");return;
}
if(args.Length==1&&args[0]=="--nds-npc-drag-only"){NdsNpcDragChecks.Run(Check);Console.WriteLine($"Completed {checks} DS NPC drag checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--nds-npc-drag-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;NdsNpcDragChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} DS NPC drag UI checks (off-screen).");return;
}
if(args.Length==1&&args[0]=="--nds-map-terrain-only"){PlatinumTerrainChecks.Run(Check);Console.WriteLine($"Completed {checks} DS map terrain checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--nds-map-terrain-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;NdsMapCanvasChecks.RunTerrainUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} DS map terrain UI checks (off-screen).");return;
}
if(args.Length==3&&args[0]=="--nds-map-props-probe"){PlatinumPropsChecks.Probe(args[2],args[1]);return;}
if(args.Length==3&&args[0]=="--nds-map-props-ui-probe"){Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;PlatinumPropsChecks.ProbeUi(args[2],args[1]);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();return;}
if(args.Length==1&&args[0]=="--nds-map-props-only"){PlatinumPropsChecks.Run(Check);Console.WriteLine($"Completed {checks} DS map props checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--nds-map-props-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;PlatinumPropsChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} DS map props UI checks (off-screen).");return;
}
if(args.Length==1&&args[0]=="--nds-map-canvas-only"){NdsMapCanvasChecks.Run(Check);Console.WriteLine($"Completed {checks} DS map canvas model checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--nds-map-canvas-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;NdsMapCanvasChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} DS map canvas UI checks (off-screen).");return;
}
if(args.Length==1&&args[0]=="--nds-events-only"){NdsEventChecks.Run(Check);Console.WriteLine($"Completed {checks} NDS event checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--nds-events-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;NdsEventChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} NDS event UI checks (off-screen).");return;
}
if(args.Length==1&&args[0]=="--nds-trainer-vision-only"){NdsTrainerVisionChecks.Run(Check);Console.WriteLine($"Completed {checks} DS trainer facing and sight checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--nds-trainer-vision-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;NdsTrainerVisionChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} DS trainer facing and sight UI checks (off-screen).");return;
}
if(args.Length==1&&args[0]=="--nds-map-render-only"){NdsMapRenderChecks.Run(Check);Console.WriteLine($"Completed {checks} DS map graphics checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--nds-map-render-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;NdsMapRenderChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} DS map graphics UI checks (off-screen).");return;
}
if(args.Length==3&&args[0]=="--nds-map-render-ui-probe")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;NdsMapRenderChecks.ProbeUi(args[1],args[2]);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();return;
}
if(args.Length==1&&args[0]=="--nds-event-editing-only"){NdsEventEditingChecks.Run(Check);Console.WriteLine($"Completed {checks} DS object, warp and trigger editing checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--nds-event-editing-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;NdsEventEditingChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} DS object, warp and trigger editing UI checks (off-screen).");return;
}
if(args.Length==3&&args[0]=="--nds-event-editing-probe"){NdsEventEditingChecks.Probe(args[1],args[2]);return;}
if(args.Length==1&&args[0]=="--nds-gen4-profile-only"){NdsGen4ProfileChecks.Run(Check);Console.WriteLine($"Completed {checks} DS Gen 4 map editor profile checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--nds-gen4-profile-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;NdsGen4ProfileChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} DS Gen 4 map editor profile UI checks (off-screen).");return;
}
if(args.Length==1&&args[0]=="--bdsp-only"){BdspChecks.Run(Check);Console.WriteLine($"Completed {checks} Brilliant Diamond and Shining Pearl checks (synthetic).");return;}
if(args.Length is 1 or 3&&args[0] is "--bdsp-ui-only" or "--bdsp-ui-probe"){if((args[0]=="--bdsp-ui-only")!=(args.Length==1))throw new ArgumentException("Argumentos de "+args[0]);Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;if(args.Length==1)BdspUiChecks.Run(Check);else BdspUiChecks.Probe(args[1],args[2],Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)throw failure;Console.WriteLine($"Completed {checks} Brilliant Diamond and Shining Pearl workspace checks (off-screen).");return;}
if(args.Length==4&&args[0]=="--bdsp-probe"){Exception? failure=null;var ui=new Thread(()=>{try{if(args[3]=="maps"){var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();}BdspChecks.Probe(args[1],args[2],args[3],Check);}catch(Exception ex){failure=ex;}});ui.SetApartmentState(ApartmentState.STA);ui.Start();ui.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} checks on the real extraction.");return;}
if(args.Length==1&&args[0]=="--nds-sister-only"){NdsSisterChecks.Run(Check);Console.WriteLine($"Completed {checks} checks of Pearl, SoulSilver and Black 2 (synthetic).");return;}
if(args.Length==3&&args[0]=="--nds-stack-probe"){NdsSisterChecks.Stack(args[1],args[2],Check);Console.WriteLine($"Completed {checks} checks on the real ROM.");return;}
if(args.Length==1&&args[0]=="--codec-only"){CodecChecks.Run(Check);Console.WriteLine($"Completed {checks} codec, archive and error report checks (synthetic).");return;}
if(args.Length==2&&args[0]=="--swsh-trainer-bag-real"){SwitchTrainerBagRealChecks.Run(args[1],Check);Console.WriteLine($"Completed {checks} checks of the bag in trainer battles on a real Sword/Shield program.");return;}
if(args.Length==2&&args[0]=="--swsh-stages-real"){foreach(bool shield in new[]{false,true})WildAreaChecks.SwordShield(args[1],shield,Check);Console.WriteLine($"Completed {checks} checks of stages and zones on a real Sword/Shield extraction.");return;}
if(args.Length==2&&args[0]=="--trainer-stages-real"){WildAreaChecks.Trainers(args[1],Check);Console.WriteLine($"Completed {checks} checks of trainer stages and double battles on the real extraction.");return;}
if(args.Length==2&&args[0]=="--wild-areas-real"){WildAreaChecks.Real(args[1],Check);Console.WriteLine($"Completed {checks} checks of wild Pokémon by map on the real extraction.");return;}
if(args.Length is 2 or 3&&args[0]=="--performance-probe"){if(args.Length==3&&args[2]=="Window")PerformanceProbe.Window(args[1]);else PerformanceProbe.Run(args[1],args.Length==3?args[2]:null);return;}
if(args.Length==6&&args[0]=="--engine-package-compare"){EnginePackageProbe.Run(args[1],args[2],args[3],args[4],args[5],Check);Console.WriteLine($"Completed {checks} checks of the original engine in two packages (real copy; not in game).");return;}
if(args.Length==3&&args[0]=="--nds-sister-probe"){NdsSisterChecks.Probe(args[1],args[2],Check);Console.WriteLine($"Completed {checks} checks on the real ROM.");return;}
if(args.Length==3&&args[0]=="--nds-gen4-map-editor-probe"){NdsGen4ProfileChecks.Probe(args[1],args[2]);return;}
if(args.Length==1&&args[0]=="--nds-gen4-hgss-only"){NdsGen4HeartGoldChecks.Run(Check);Console.WriteLine($"Completed {checks} DS HeartGold map editor checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--nds-gen4-hgss-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;NdsGen4HeartGoldChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} DS HeartGold map editor UI checks (off-screen).");return;
}
if(args.Length==2&&args[0]=="--nds-gen4-hgss-measure"){NdsGen4HeartGoldChecks.Probe(null,args[1]);return;}
if(args.Length==3&&args[0]=="--nds-gen4-hgss-probe"){NdsGen4HeartGoldChecks.Probe(args[1],args[2]);return;}
if(args.Length==1&&args[0]=="--nds-gen5-black-only"){NdsGen5BlackChecks.Run(Check);Console.WriteLine($"Completed {checks} DS Black map editor checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--nds-gen5-black-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;NdsGen5BlackChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} DS Black map editor UI checks (off-screen).");return;
}
if(args.Length==3&&args[0]=="--nds-gen5-black-probe"){NdsGen5BlackChecks.Probe(args[1],args[2]);return;}
if(args.Length==1&&args[0]=="--nds-gen5-white-only"){NdsGen5WhiteChecks.Run(Check);Console.WriteLine($"Completed {checks} DS White map editor checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--nds-gen5-white-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;NdsGen5WhiteChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} DS White map editor UI checks (off-screen).");return;
}
if(args.Length==4&&args[0]=="--nds-gen5-white-probe"){NdsGen5WhiteChecks.Probe(args[1],args[2],args[3]);return;}
if(args.Length==1&&args[0]=="--nds-gen5-white2-only"){NdsGen5White2Checks.Run(Check);Console.WriteLine($"Completed {checks} DS White 2 map editor checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--nds-gen5-white2-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;NdsGen5White2Checks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} DS White 2 map editor UI checks (off-screen).");return;
}
if(args.Length==3&&args[0]=="--nds-gen5-white2-probe"){NdsGen5White2Checks.Probe(args[1],args[2]);return;}
if(args.Length==1&&args[0]=="--nds-gen5-buildings-only"){NdsGen5BuildingsChecks.Run(Check);Console.WriteLine($"Completed {checks} DS Gen5 building checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--nds-gen5-buildings-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;NdsGen5BuildingsChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} DS Gen5 building UI checks (off-screen).");return;
}
if(args.Length==3&&args[0]=="--nds-gen5-buildings-probe"){NdsGen5BuildingsChecks.Probe(args[1],args[2]);return;}
if(args.Length==3&&args[0]=="--nds-gen5-black-view-probe")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;NdsGen5BlackChecks.ViewProbe(args[1],args[2]);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();return;
}
if(args.Length>=3&&args[0]=="--nds-map-render-gallery-probe")
{
    foreach(var r in NdsMapRenderGallery.Probe(args[1],args[2],args.Length>3?args[3..]:null))
        Console.WriteLine($"{r.Map,3} {r.Name,-44} bloques {r.Blocks,2} tri {r.Triangles,6} sinTex {r.Untextured,3} propsOmitidos {r.Skipped,2} {r.Milliseconds,5} ms | alineación mejor {r.BestShift} solape {r.Overlap:P0} en (0,0) {r.OverlapAtZero:P0} props {r.PropTiles} (props sobre libre {r.PropOnClear:P1})");
    return;
}
if(args.Length is 4 or 5&&args[0]=="--map3ds-gen7-ui-probe")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;Map3dsGen7Checks.ProbeUi(args[1],args[2],int.Parse(args[3]),args.Length==5&&args[4]=="diagnostico");}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();return;
}
if(args.Length==5&&args[0]=="--map3ds-gen7-ground-probe"){Map3dsGen7Checks.GroundProbe(args[1],args[2],int.Parse(args[3]),int.Parse(args[4]));return;}
if(args.Length==2&&args[0]=="--map3ds-gen6-facing-probe"){Map3dsGen6Checks.FacingProbe(args[1]);return;}
if(args.Length==3&&args[0]=="--map3ds-gen7-event-dump"){Map3dsGen7Checks.EventDump(args[1],args[2]);return;}
if(args.Length==2&&args[0]=="--map3ds-gen7-warps-probe"){Map3dsGen7Checks.WarpsProbe(args[1]);return;}
if(args.Length==4&&args[0]=="--map3ds-gen7-npc-move-probe"){Map3dsGen7NpcMoveChecks.Probe(args[1],int.Parse(args[2]),int.Parse(args[3]));return;}
if(args.Length==8&&args[0]=="--map3ds-gen7-npc-move-rebuild"){Map3dsGen7NpcMoveChecks.Rebuild(args[1],args[2],args[3],int.Parse(args[4]),int.Parse(args[5]),int.Parse(args[6]),int.Parse(args[7]));return;}
if(args.Length==1&&args[0]=="--map3ds-gen7-only"){Map3dsGen7Checks.Run(Check);Console.WriteLine($"Completed {checks} Gen7 map reader checks (synthetic).");return;}
if(args.Length==5&&args[0]=="--map3ds-gen7-render-probe"){Map3dsGen7Checks.RenderProbe(args[1],args[2],int.Parse(args[3]),int.Parse(args[4]));return;}
if(args.Length==1&&args[0]=="--map3ds-render-only"){Map3dsRenderChecks.Run(Check);Console.WriteLine($"Completed {checks} 3DS map graphics checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--map3ds-render-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;Map3dsRenderChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} 3DS map graphics UI checks (off-screen).");return;
}
if(args.Length==8&&args[0]=="--map3ds-npc-move-rebuild"){Map3dsNpcMoveChecks.Rebuild(args[1],args[2],args[3],int.Parse(args[4]),int.Parse(args[5]),int.Parse(args[6]),int.Parse(args[7]));return;}
if(args.Length==6&&args[0]=="--map3ds-npc-move-probe"){Map3dsNpcMoveChecks.Probe(args[1],int.Parse(args[2]),int.Parse(args[3]),int.Parse(args[4]),int.Parse(args[5]));return;}
if(args.Length==1&&args[0]=="--map3ds-trainer-facing-only"){Map3dsTrainerFacingChecks.Run(Check);Console.WriteLine($"Completed {checks} 3DS trainer facing checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--map3ds-trainer-facing-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;Map3dsTrainerFacingChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} 3DS trainer facing UI checks (off-screen).");return;
}
if(args.Length is 5 or 6&&args[0]=="--map3ds-trainer-facing-probe-gen6"){Map3dsTrainerFacingChecks.ProbeGen6(args[1],int.Parse(args[2]),int.Parse(args[3]),double.Parse(args[4],System.Globalization.CultureInfo.InvariantCulture),args.Length==6?int.Parse(args[5]):null);return;}
if(args.Length==5&&args[0]=="--map3ds-trainer-facing-probe-gen7"){Map3dsTrainerFacingChecks.ProbeGen7(args[1],int.Parse(args[2]),int.Parse(args[3]),double.Parse(args[4],System.Globalization.CultureInfo.InvariantCulture));return;}
if(args.Length is 7 or 8&&args[0]=="--map3ds-trainer-facing-rebuild"){Map3dsTrainerFacingChecks.Rebuild(args[1],args[2],args[3],int.Parse(args[4]),int.Parse(args[5]),double.Parse(args[6],System.Globalization.CultureInfo.InvariantCulture),args.Length==8?int.Parse(args[7]):null);return;}
if(args.Length==1&&args[0]=="--map3ds-nurse-only"){Map3dsNurseChecks.Run(Check);Console.WriteLine($"Completed {checks} 3DS nurse checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--map3ds-reminder-only"){Map3dsReminderChecks.Run(Check);Console.WriteLine($"Completed {checks} XY move reminder checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--map3ds-reminder-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;Map3dsReminderUiChecks.Run(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} move reminder UI checks (off-screen).");return;
}
if(args.Length==1&&args[0]=="--map3ds-nurse-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;Map3dsNurseChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} 3DS nurse UI checks (off-screen).");return;
}
if(args.Length is 5 or 6&&args[0]=="--map3ds-add-nurse-probe"){Map3dsNurseChecks.Probe(args[1],int.Parse(args[2]),int.Parse(args[3]),int.Parse(args[4]),args.Length==6?double.Parse(args[5],System.Globalization.CultureInfo.InvariantCulture):180);return;}
if(args.Length==7&&args[0]=="--map3ds-add-nurse-rebuild"){Map3dsNurseChecks.Rebuild(args[1],args[2],args[3],int.Parse(args[4]),int.Parse(args[5]),int.Parse(args[6]));return;}
if(args.Length==1&&args[0]=="--map3ds-catch-zones-only"){Map3dsCatchZoneChecks.Run(Check);Console.WriteLine($"Completed {checks} 3DS catch zone checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--map3ds-catch-zones-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;Map3dsCatchZoneChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} 3DS catch zone UI checks (off-screen).");return;
}
if(args.Length is 8 or 9&&args[0]=="--map3ds-catch-zone-probe"&&(args.Length==8||args[8]=="--sin-dejar")){Map3dsCatchZoneChecks.Probe(args[1],int.Parse(args[2]),int.Parse(args[3]),int.Parse(args[4]),int.Parse(args[5]),int.Parse(args[6]),int.Parse(args[7]),args.Length==8);return;}
if(args.Length==3&&args[0]=="--map3ds-catch-zone-rebuild"){Map3dsCatchZoneChecks.Rebuild(args[1],args[2]);return;}
if(args.Length==1&&args[0]=="--map3ds-gen7-catch-zones-only"){Map3dsGen7CatchZoneChecks.Run(Check);Console.WriteLine($"Completed {checks} USUM catch zone checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--map3ds-gen7-catch-zones-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;Map3dsGen7CatchZoneChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} USUM catch zone UI checks (off-screen).");return;
}
if(args.Length==8&&args[0]=="--map3ds-gen7-catch-zone-probe"){Map3dsGen7CatchZoneChecks.Probe(args[1],int.Parse(args[2]),int.Parse(args[3]),int.Parse(args[4]),int.Parse(args[5]),int.Parse(args[6]),int.Parse(args[7]));return;}
if(args.Length==3&&args[0]=="--map3ds-gen7-catch-zone-ui-probe"){Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;Map3dsGen7CatchZoneChecks.UiProbe(args[1],args[2]);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();return;}
if(args.Length==4&&args[0]=="--map3ds-gen7-encounter-overlap"){Map3dsGen7EncounterResearch.Overlap(args[1],int.Parse(args[2]),int.Parse(args[3]));return;}
if(args.Length==2&&args[0]=="--map3ds-gen7-encounter-candidates"){Map3dsGen7EncounterResearch.Candidates(args[1]);return;}
if(args.Length==2&&args[0]=="--map3ds-gen7-encounter-box-scale"){Map3dsGen7EncounterResearch.BoxScale(args[1]);return;}
if(args.Length==3&&args[0]=="--map3ds-gen7-encounter-mask-bits"){Map3dsGen7EncounterResearch.MaskBits(args[1],int.Parse(args[2]));return;}
if(args.Length==3&&args[0]=="--map3ds-gen7-encounter-attribute-candidates"){Map3dsGen7EncounterResearch.AttributeCandidates(args[1],args[2]);return;}
if(args.Length==4&&args[0]=="--map3ds-gen7-encounter-area-info"){Map3dsGen7EncounterResearch.AreaInfo(args[1],int.Parse(args[2]),Convert.ToUInt32(args[3],16));return;}
if(args.Length==5&&args[0]=="--map3ds-gen7-encounter-reach"){Map3dsGen7EncounterResearch.Reach(args[1],int.Parse(args[2]),Convert.ToUInt32(args[3],16),float.Parse(args[4],System.Globalization.CultureInfo.InvariantCulture));return;}
if(args.Length==3&&args[0]=="--map3ds-gen7-grass-models"){Map3dsGen7EncounterResearch.GrassModels(args[1],int.Parse(args[2]));return;}
if(args.Length==7&&args[0]=="--map3ds-gen7-ground-map"){Map3dsGen7EncounterResearch.GroundMap(args[1],int.Parse(args[2]),int.Parse(args[3]),int.Parse(args[4]),int.Parse(args[5]),int.Parse(args[6]));return;}
if(args.Length==2&&args[0]=="--map3ds-gen7-grass-verify"){Map3dsGen7EncounterResearch.GrassVerify(args[1]);return;}
if(args.Length==1&&args[0]=="--map3ds-gen7-visible-grass-only"){Map3dsGen7VisibleGrassChecks.Run(Check);Console.WriteLine($"Completed {checks} USUM visible grass checks (synthetic).");return;}
if(args.Length==8&&args[0]=="--map3ds-gen7-visible-grass-probe"){Map3dsGen7VisibleGrassChecks.Probe(args[1],int.Parse(args[2]),int.Parse(args[3]),int.Parse(args[4]),int.Parse(args[5]),args[6],int.Parse(args[7]));return;}
if(args.Length==6&&args[0]=="--map3ds-gen7-grass-plan"){Map3dsGen7EncounterResearch.GrassPlan(args[1],int.Parse(args[2]),int.Parse(args[3]),int.Parse(args[4]),int.Parse(args[5]));return;}
if(args.Length==3&&args[0]=="--map3ds-gen7-image-blocks"){Map3dsGen7CatchZoneChecks.ImageContainsBlocks(args[1],args[2]);return;}
if(args.Length==5&&args[0]=="--map3ds-gen7-grass-scan"){Map3dsGen7EncounterResearch.GrassScan(args[1],int.Parse(args[2]),int.Parse(args[3]),int.Parse(args[4]));return;}
if(args.Length==1&&args[0]=="--map3ds-gen7-grass-editor-only"){Map3dsGen7GrassEditorChecks.Run(Check);Console.WriteLine($"Completed {checks} USUM visible grass editor checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--map3ds-gen7-grass-editor-ui-only"){Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;Map3dsGen7GrassEditorChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} USUM visible grass editor UI checks (off-screen).");return;}
if(args.Length==6&&args[0]=="--map3ds-gen7-grass-editor-probe"){Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;Map3dsGen7GrassEditorChecks.Probe(args[1],int.Parse(args[2]),int.Parse(args[3]),int.Parse(args[4]),int.Parse(args[5]));}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();return;}
if(args.Length==3&&args[0]=="--map3ds-gen7-grass-summary"){var gb=pk3DS.Core.Maps.Gen7.Gen7MapBackend.FromConfig(GameProjectSession.Open(Path.GetFullPath(args[1]),false).GameConfiguration);foreach(var ar in args[2].Split(',').Select(int.Parse))Console.WriteLine($"{ar:000}: "+ThreeDS.Progressive.Map3dsEditorView.GrassEncounterSummary(gb,ar));return;}
if(args.Length==6&&args[0]=="--map3ds-gen7-nurse-plan"){var nb=pk3DS.Core.Maps.Gen7.Gen7MapBackend.FromConfig(GameProjectSession.Open(Path.GetFullPath(args[1]),false).GameConfiguration);Console.WriteLine(nb.NurseSummary);var nt=nb.NurseTemplate;if(nt is not null)Console.WriteLine($"Plantilla: {nt.Count} enfermeras, CP {nt.Character.Length} B, forma de conversación en {pk3DS.Core.Maps.Gen7.Gen7Nurse.FirstPoint(nt.Talk)}, cuerpo en {pk3DS.Core.Maps.Gen7.Gen7Nurse.FirstPoint(nt.Body)}");foreach(var f in args[5].Split(',')){var c=nb.ValidateAddNurse(int.Parse(args[2]),int.Parse(args[3]),int.Parse(args[4]),double.Parse(f,System.Globalization.CultureInfo.InvariantCulture));Console.WriteLine($"[{f}°] {(c.Allowed?"OK":"NO")}: {c.Reason}");}return;}
if(args.Length==1&&args[0]=="--map3ds-gen7-nurse-only"){Map3dsGen7NurseChecks.Run(Check);Console.WriteLine($"Completed {checks} USUM nurse checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--map3ds-gen7-nurse-ui-only"){Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;Map3dsGen7NurseChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} USUM nurse UI checks (off-screen).");return;}
if(args.Length==6&&args[0]=="--map3ds-gen7-nurse-probe"){Map3dsGen7NurseChecks.Probe(args[1],int.Parse(args[2]),int.Parse(args[3]),int.Parse(args[4]),double.Parse(args[5],System.Globalization.CultureInfo.InvariantCulture));return;}
if(args.Length==3&&args[0]=="--map3ds-gen7-nurse-restore"){var ns=new ThreeDS.Progressive.Services.Map3dsGen7NurseService(GameProjectSession.Open(Path.GetFullPath(args[1]),false));int na=int.Parse(args[2]);Console.WriteLine($"Restaurable: {ns.CanRestore(na)}");if(ns.CanRestore(na)){var np=ns.PreviewRestore(na);ns.Apply(np);Console.WriteLine("Restaurado: "+np.Action);}return;}
if(args.Length==3&&args[0]=="--map3ds-gen7-reach-audit"){var rb=pk3DS.Core.Maps.Gen7.Gen7MapBackend.FromConfig(GameProjectSession.Open(Path.GetFullPath(args[1]),false).GameConfiguration);int tn=0,tok=0,skip=0;foreach(var ar in args[2]=="all"?rb.Zones.Select(z=>z.Id).ToArray():args[2].Split(',').Select(int.Parse).ToArray()){var au=rb.ReachabilityAudit(ar);if(au is not {} r){skip++;continue;}tn+=r.Npcs;tok+=r.Reachable;if(r.Unreachable.Count>0)Console.WriteLine($"área {ar:000}: {r.Reachable}/{r.Npcs}; fuera: {string.Join("; ",r.Unreachable.Take(6))}");}Console.WriteLine($"Total: {tok}/{tn} NPC alcanzables; áreas sin llegada de warp: {skip}");return;}
if(args.Length==3&&args[0]=="--map3ds-gen7-area-names"){var anb=pk3DS.Core.Maps.Gen7.Gen7MapBackend.FromConfig(GameProjectSession.Open(Path.GetFullPath(args[1]),false).GameConfiguration);foreach(var ar in args[2].Split(',').Select(int.Parse))Console.WriteLine(anb.Zones.FirstOrDefault(z=>z.Id==ar)?.Name??$"{ar:000} · ?");return;}
if(args.Length==3&&args[0]=="--map3ds-gen7-catch-zone-rebuild"){Map3dsGen7CatchZoneChecks.Rebuild(args[1],args[2]);return;}
if(args.Length==3&&args[0]=="--map3ds-gen7-encounter-research"){Map3dsGen7EncounterResearch.Run(args[1],args[2]);return;}
if(args.Length==2&&args[0]=="--map3ds-gen7-encounter-verify"){Map3dsGen7EncounterResearch.Verify(args[1]);return;}
if(args.Length==4&&args[0]=="--map3ds-gen7-encounter-species"){Map3dsGen7EncounterResearch.Species(args[1],int.Parse(args[2]),int.Parse(args[3]));return;}
if(args.Length==7&&args[0]=="--map3ds-gen7-encounter-plan"){Map3dsGen7EncounterResearch.Plan(args[1],int.Parse(args[2]),int.Parse(args[3]),int.Parse(args[4]),int.Parse(args[5]),int.Parse(args[6]));return;}
if(args.Length==4&&args[0]=="--map3ds-gen7-encounter-triangles"){Map3dsGen7EncounterResearch.Triangles(args[1],int.Parse(args[2]),Convert.ToUInt32(args[3],16));return;}
if(args.Length==1&&args[0]=="--map3ds-gen6-only"){Map3dsGen6Checks.Run(Check);Console.WriteLine($"Completed {checks} Gen6 map and event reader checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--map3ds-gen6-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;Map3dsGen6Checks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} 3DS map editor UI checks (off-screen).");return;
}
if(args.Length is 4 or 5&&args[0]=="--map3ds-gen6-ui-probe")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;Map3dsGen6Checks.ProbeUi(args[1],args[2],int.Parse(args[3]),args.Length==5&&args[4]=="graficos");}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();return;
}
if(args.Length==5&&args[0]=="--map3ds-gen6-render-probe"){Map3dsGen6Checks.RenderProbe(args[1],args[2],int.Parse(args[3]),int.Parse(args[4]));return;}
if(args.Length==3&&args[0]=="--map3ds-gen6-probe"){Map3dsGen6Checks.Probe(args[1],args[2]);return;}
if(args.Length==3&&args[0]=="--nds-map-render-probe"){NdsMapRenderChecks.Probe(args[1],args[2]);return;}
if(args.Length==3&&args[0]=="--nds-trainer-vision-probe"){NdsTrainerVisionChecks.Probe(args[1],args[2]);return;}
if(args.Length==1&&args[0]=="--nds-trainers-only"){NdsTrainerParityChecks.Run(Check);Console.WriteLine($"Completed {checks} DS trainer parity checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--nds-only"){NdsChecks.Run(Check,Reject);NdsGen5RandomizerChecks.Run(Check,Reject);NdsGen4Checks.Run(Check,Reject);NdsDataChecks.Run(Check,Reject);NdsTrainerParityChecks.Run(Check);NdsEventChecks.Run(Check);Console.WriteLine($"Completed {checks} NDS container checks (synthetic).");return;}
if(args.Length==1&&args[0]=="--legacy-parity-only"){LegacyParityChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} app/LegacyBatch parity checks.");return;}
if(args.Length==1&&args[0]=="--batch80-only"){Machine6Checks.Run(Check,Reject);RegressionFixes.Run(Check,Reject);Console.WriteLine($"Completed {checks} Batch regression checks.");return;}
if(args.Length>2&&args[0]=="--export-local-english-for-text-research"){TextClassificationChecks.ExportEnglish(args[1],args.Skip(2));return;}
if(args.Length==2&&args[0]=="--diagnose-text-catalogue"){TextClassificationChecks.Diagnose(args[1]);return;}
if(args.Length>1&&args[0]=="--read-text-classification"){TextClassificationChecks.ReadReal(args.Skip(1));return;}
if(args.Length==1&&args[0]=="--editor-modules-only"){ModuleChecks.Run(Check,Reject);RecoveryChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} editor and recovery checks.");return;}
if(args.Length>1&&args[0]=="--template-studio-shops-copies"){TemplateStudioChecks.ShopCopies(Check,args.Skip(1).ToArray());Console.WriteLine($"Completed {checks} isolated shop template checks.");return;}
if(args.Length is >=1 and <=3&&args[0]=="--mart-layout-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;MartLayoutChecks.Run(Check,args.Length>1?args[1]:null,args.Length>2?args[2]:null);app.Shutdown();}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} mart layout checks (off-screen, not interactive).");return;
}
if(args.Length==1&&args[0]=="--mart-selector-only"||args.Length==2&&args[0]=="--mart-selector-usum-copy")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;MartSelectorChecks.Run(Check,args.Length==2?args[1]:null);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} mart selector checks (WPF off-screen).");return;
}
if(args.Length==1&&args[0]=="--rebuild-marts-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;RebuildMartUiChecks.Run(Check);MartSelectorChecks.Run(Check);MartSmChecks.Run(Check,Reject);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} rebuild and mart UI checks (off-screen, not interactive).");return;
}
if(args.Length==1&&args[0]=="--item-icons-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{var app=new ThreeDS.Progressive.App();app.InitializeComponent();WpfTestHost.SuppressStartup();ItemIconChecks.Run(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} item icon checks (components off-screen).");return;
}
if(args.Length==1&&args[0]=="--visual-redesign-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{VisualRedesignChecks.Run(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();Console.WriteLine($"Completed {checks} visual redesign checks.");return;
}
if(args.Length>=1&&args[0]=="--description-preview-fonts")
{
    Exception? failure=null;var thread=new Thread(()=>{try{ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;var app=new ThreeDS.Progressive.App();app.InitializeComponent();DescriptionPreviewChecks.Run(Check,Reject,args.Skip(1).ToArray());}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)throw failure;Console.WriteLine($"Completed {checks} description preview checks.");return;
}
if(args.Length==1&&args[0]=="--template-latest-only"){TemplateLatestChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} numeric identity checks.");return;}
if(args.Length==1&&args[0]=="--template-latest-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;var app=new ThreeDS.Progressive.App();app.InitializeComponent();TemplateLatestChecks.Ui(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)throw failure;Console.WriteLine($"Completed {checks} latest template UI checks.");return;
}
if(args.Length==1&&args[0]=="--template-feedback-only"){TemplateFeedbackChecks.Logic(Check,Reject);Console.WriteLine($"Completed {checks} template feedback checks.");return;}
if(args.Length>1&&args[0]=="--template-feedback-copies"){TemplateFeedbackChecks.Copies(Check,Reject,args.Skip(1).ToArray());Console.WriteLine($"Completed {checks} addition copy checks.");return;}
if(args.Length==1&&args[0]=="--template-feedback-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;var app=new ThreeDS.Progressive.App();app.InitializeComponent();TemplateFeedbackChecks.Ui(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)throw failure;Console.WriteLine($"Completed {checks} template feedback UI checks.");return;
}
if(args.Length==1&&args[0]=="--template-tables-only"){TemplateChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} checks of the move and stat templates of 3DS.");return;}
if(args.Length==1&&args[0]=="--template-studio-only"){TemplateStudioChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} template studio checks.");return;}
if(args.Length==1&&args[0]=="--template-studio-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{ThreeDS.Progressive.StudioDialog.AutomatedChecks=true;var app=new ThreeDS.Progressive.App();app.InitializeComponent();TemplateStudioChecks.Ui(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)throw failure;Console.WriteLine($"Completed {checks} template studio UI checks.");return;
}
if(args.Length==1&&args[0]=="--general-manual-only"){GeneralManualChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} general manual checks.");return;}
if(args.Length==1&&args[0]=="--manual-edits-only"){ManualEditChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} manual edit checks.");return;}
if(args.Length==1&&args[0]=="--text-commands-only"){TextCommandChecks.Run(Check);Console.WriteLine($"Completed {checks} text command checks.");return;}
if(args.Length==1&&args[0]=="--text-commands-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{TextCommandChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)throw failure;Console.WriteLine($"Completed {checks} text command UI checks.");return;
}
if(args.Length==1&&args[0]=="--text-classification-ui-only")
{
    Exception? failure=null;var thread=new Thread(()=>{try{TextClassificationChecks.RunUi(Check);}catch(Exception ex){failure=ex;}});thread.SetApartmentState(ApartmentState.STA);thread.Start();thread.Join();if(failure is not null)throw failure;Console.WriteLine($"Completed {checks} text classification UI checks.");return;
}
if(args.Length==1&&args[0]=="--text-classification-only"){TextClassificationChecks.Run(Check);Console.WriteLine($"Completed {checks} text classification checks.");return;}
if(args.Length==1&&args[0]=="--text-search-only"){StoryRandomChecks.Run(Check,Reject);Console.WriteLine($"Completed {checks} text search and story checks.");return;}
// Without arguments run the full regression; --synthetic-only skips the WPF checks. Anything else is a typo or a wrong argument count.
if(args.Length>0&&!(args.Length==1&&args[0]=="--synthetic-only")){RunnerCatalog.RejectUnknown(args);return;}
TitleMovieChecks.Run(Check,Reject);
NativeGen7WildChecks.Run(Check,Reject);Gen7ShinyRecipeChecks.Run(Check,Reject);StarterTextChecks.Run(Check,Reject);TitleScreenChecks.Run(Check,Reject);
NativeGen7StaticChecks.Run(Check,Reject);
MasterBatchChecks.Run(Check,Reject);
TmDescriptionChecks.Run(Check,Reject);
Gen7FieldReplayChecks.Run(Check,Reject);Gen7RecipeChecks.Run(Check,Reject);
MartSmChecks.Run(Check,Reject);
bool Equal(byte[][] a, byte[][] b) => a.Length == b.Length && a.Select((r,i) => r.SequenceEqual(b[i])).All(x => x);

foreach (var version in new[] { GameVersion.XY, GameVersion.ORAS, GameVersion.SM, GameVersion.USUM })
{
    using var f = new Fixture(version);
    string tag = version.ToString();
    var baseline = f.PersonalRecords;
    var disk = File.ReadAllBytes(f.PersonalPath);
    var all = f.Session.Entries.Select(e => e.Index).ToArray();
    var options = new BatchSettings { Seed = 78123, Stats = true, Shuffle = true, Types = true, Abilities = true,
        Items = true, Eggs = true, Catch = true, Tms = true, Hms = f.Game.Generation == 6,
        TypeTutors = true, SpecialTutors = f.Session.SupportsSpecialTutors };
    var preview = f.Session.PreviewPersonal(BatchAction.PersonalRandomize, options, all);
    Check(File.ReadAllBytes(f.PersonalPath).SequenceEqual(disk), tag + " preview writes nothing");
    Check(Equal(f.PersonalRecords, baseline), tag + " preview does not mutate live config");
    Check(Equal(preview.CopyRecords(), f.Session.PreviewPersonal(BatchAction.PersonalRandomize, options, all).CopyRecords()), tag + " same seed identical bytes");
    Check(!Equal(preview.CopyRecords(), f.Session.PreviewPersonal(BatchAction.PersonalRandomize, options with { Seed = 9821 }, all).CopyRecords()), tag + " different seeds change results");
    {
        // Files of the working directory never change the result (nor make it fail).
        string previous = Environment.CurrentDirectory, folder = Path.Combine(Path.GetTempPath(), "personal-cwd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllLines(Path.Combine(folder, "bannedabilites.txt"), ["1", "2", "3"]);
            File.WriteAllLines(Path.Combine(folder, "bannedabilities.txt"), Enumerable.Range(1, 60).Select(i => i.ToString()));
            Environment.CurrentDirectory = folder;
            Check(Equal(preview.CopyRecords(), f.Session.PreviewPersonal(BatchAction.PersonalRandomize, options, all).CopyRecords()), tag + " working-directory files do not change the result");
        }
        finally { Environment.CurrentDirectory = previous; Directory.Delete(folder, true); }
    }
    var expected = new PersonalTable((byte[])baseline[^1].Clone(), version).Table;
    Util.ReseedRand(options.Seed);
    var original = new PersonalRandomizer(expected, f.Game)
    {
        TypeCount = 18, ModifyStats = true, ShuffleStats = true, StatsToRandomize = [true,true,true,true,true,true],
        StatDeviation = 25, ModifyTypes = true, SameTypeChance = 50, ModifyAbilities = true, AllowWonderGuard = false,
        ModifyHeldItems = true, ModifyCatchRate = true, ModifyEggGroup = true, SameEggGroupChance = 50,
        ModifyLearnsetTM = true, ModifyLearnsetHM = f.Game.Generation == 6, ModifyLearnsetTypeTutors = true,
        ModifyLearnsetMoveTutors = f.Session.SupportsSpecialTutors,
    };
    original.Execute();
    Check(Equal(expected.Select(p => p.Write()).ToArray(), preview.CopyRecords()[..^1]), tag + " exact Core randomizer parity");
    Check(preview.CopyRecords()[292][0] == 1, tag + " Shedinja HP protected");
    Check(preview.CopyRecords()[..^1].SelectMany(r => r).SequenceEqual(preview.CopyRecords()[^1]), tag + " master table rebuilt");
    var subset = f.Session.PreviewPersonal(BatchAction.PersonalModify, new BatchSettings { SetCatch = true, CatchValue = 201 }, [1, 5]);
    Check(subset.ChangedCount == 2 && subset.ScopeCount == 2, tag + " scope and diff count");
    Check(baseline.Where((r,i) => i is not (1 or 5) && i != baseline.Length-1).Select((r,i) => r)
        .SequenceEqual(subset.CopyRecords().Where((r,i) => i is not (1 or 5) && i != baseline.Length-1), ByteArrayComparer.Instance), tag + " excluded records preserved");
    Check(subset.CopyRecords()[1].Where((b,i) => i != 8).SequenceEqual(baseline[1].Where((b,i) => i != 8)), tag + " modifier changes only requested byte");
    var noOp = f.Session.PreviewPersonal(BatchAction.PersonalModify, new BatchSettings(), all);
    Check(Equal(noOp.CopyRecords(), baseline) && noOp.ChangedCount == 0, tag + " no-op preserves every byte");
    Reject(() => f.Session.PreviewPersonal(BatchAction.PersonalModify,
        new BatchSettings { ClearCompatibility = true, FullTms = true }, [1]), tag + " incompatible options rejected");
    Reject(() => f.Session.PreviewPersonal(BatchAction.PersonalModify,
        new BatchSettings { ScaleExperience = true, ExperiencePercent = 10000 }, [1]), tag + " EXP overflow rejected");
    var quick = f.Session.PreviewPersonal(BatchAction.PersonalModify,
        new BatchSettings { RemoveEvs = true, QuickHatch = true, SlowGrowth = true, SetCatch = true, CatchValue = 255,
            SetCall = f.Game.Generation == 7, CallValue = 29 }, [1]);
    var qp = new PersonalTable(quick.CopyRecords()[1], version).Table[0];
    Check(qp.HatchCycles == 1 && qp.EXPGrowth == 5 && qp.EV_HP == 0 && qp.CatchRate == 255 &&
        (f.Game.Generation != 7 || qp.EscapeRate == 29), tag + " coherent modifiers");
    var clear = f.Session.PreviewPersonal(BatchAction.PersonalModify, new BatchSettings { ClearCompatibility = true }, [1]);
    var cp = new PersonalTable(clear.CopyRecords()[1], version).Table[0];
    Check(!cp.TMHM.Take(100).Any(x => x), tag + " clears all 100 TMs");
    Check(cp.TMHM.Skip(100).SequenceEqual(f.Game.Personal[1].TMHM.Skip(100)), tag + " clear preserves HMs and reserved TM bits");
    Check(cp.TypeTutors.Skip(version == GameVersion.XY ? 7 : 8).SequenceEqual(f.Game.Personal[1].TypeTutors.Skip(version == GameVersion.XY ? 7 : 8)), tag + " clear preserves reserved tutor bits");
    var full = f.Session.PreviewPersonal(BatchAction.PersonalModify, new BatchSettings { FullTms = true,
        FullHms = f.Game.Generation == 6, FullTypeTutors = true, FullSpecialTutors = f.Session.SupportsSpecialTutors }, [1]);
    var fp = new PersonalTable(full.CopyRecords()[1], version).Table[0];
    int hm = version == GameVersion.XY ? 5 : f.Game.Generation == 6 ? 7 : 0;
    Check(fp.TMHM.Take(100 + hm).All(x => x) && fp.TMHM.Skip(100 + hm).SequenceEqual(f.Game.Personal[1].TMHM.Skip(100 + hm)), tag + " full compatibility preserves reserved bits");
    int[] count = version == GameVersion.ORAS ? [15,17,16,15] : version == GameVersion.USUM ? [67] : [];
    Check(count.Select((n,k) => fp.SpecialTutors[k].Take(n).All(x => x) && fp.SpecialTutors[k].Skip(n).SequenceEqual(f.Game.Personal[1].SpecialTutors[k].Skip(n))).All(x => x), tag + " special tutor boundaries");
    f.Session.ApplyPersonalPreview(subset);
    Check(Equal(f.PersonalRecords, subset.CopyRecords()), tag + " apply readback exact bytes");
    Reject(() => f.Session.ApplyPersonalPreview(preview), tag + " stale preview rejected after save");
    Reject(() => f.Session.ApplyPersonalPreview(subset), tag + " already applied preview rejected");
    f.Session.SavePersonal(1, f.Session.ReadPersonal(1) with { Attack = 123 });
    Check(f.Session.ReadPersonal(1).Attack == 123, tag + " individual save after bulk");
    Check(!Directory.EnumerateFiles(f.Root,"*.tmp",SearchOption.AllDirectories).Any(), tag + " no transaction debris");
    var ban = f.Session.PreviewPersonal(BatchAction.BanTrappingAbilities, new BatchSettings(), [2]);
    var bp = new PersonalTable(ban.CopyRecords()[2],version).Table[0];
    Check(!bp.Abilities.Any(PersonalRandomizer.IsTrappingAbility), tag + " deterministic trapping ability replacement");
    f.Session.ApplyPersonalPreview(ban);
    Check(f.Session.TrappingAbilitiesBanned, tag + " ban persists in session");
    var bannedRandom = f.Session.PreviewPersonal(BatchAction.PersonalRandomize, new BatchSettings { Abilities=true }, all);
    Check(!new PersonalTable(bannedRandom.CopyRecords()[^1],version).Table.Skip(1).SelectMany(p=>p.Abilities).Any(PersonalRandomizer.IsTrappingAbility),tag + " subsequent randomization honors ban");

    string table = f.Session.ExportPersonalTable([1,5]);
    Check(table.Split(Environment.NewLine).Length==3 && table.Contains("EXP base") && table.Contains("Habilidad oculta"),tag + " full saved personal table with Spanish headers");
    var moves = new GameMoveService(f.Session);
    string mtable = moves.ExportMoveTable([1,5]);
    Check(mtable.Split(Environment.NewLine).Length==3 && mtable.Contains("Efecto Z") && mtable.Contains("Flags (hex)"),tag + " full saved move table");
    byte[][] mbase = f.MoveRecords;
    int[] mids = moves.Entries.Select(m=>m.Id).ToArray();
    var mp = moves.PreviewMoves(BatchAction.MoveRandomize, new BatchSettings { Seed=97, MoveTypes=true, MoveCategories=true },mids);
    Check(Equal(f.MoveRecords,mbase),tag + " move preview is read-only");
    Check(Equal(mp.CopyRecords(),moves.PreviewMoves(BatchAction.MoveRandomize,new BatchSettings {Seed=97,MoveTypes=true,MoveCategories=true},mids).CopyRecords()),tag + " move seed reproducible");
    Check(mp.CopyRecords()[165].SequenceEqual(mbase[165]) && mp.CopyRecords()[174].SequenceEqual(mbase[174]), tag + " protected moves unchanged");
    Check(mp.CopyRecords().Select((r,i)=>r.Where((b,n)=>n is not (0 or 2)).SequenceEqual(mbase[i].Where((b,n)=>n is not (0 or 2)))).All(x=>x), tag + " move randomization preserves Z/effects/flags");
    Check(mp.CopyRecords().Select((r,i)=>mbase[i][2] != 0 || r[2]==0).All(x=>x), tag + " status moves stay status");
    var met = moves.PreviewMoves(BatchAction.Metronome,new BatchSettings(),mids);
    Check(met.CopyRecords()[118][5]==40 && met.CopyRecords()[33][5]==1 && met.CopyRecords()[1][5]==0,tag + " Metronome PP semantics");
    Check(met.CopyRecords().Select((r,i)=>r.Where((b,n)=>n!=5).SequenceEqual(mbase[i].Where((b,n)=>n!=5))).All(x=>x), tag + " Metronome only edits PP");
    Check(met.CopyRecords()[117][5]==0 && met.CopyRecords()[32][5]==0,tag + " Metronome uses real IDs rather than UI indices");
    var oneMove = moves.PreviewMoves(BatchAction.Metronome,new BatchSettings(),[118]);
    Check(oneMove.ChangedCount==1 && mbase.Where((r,i)=>i!=118).SequenceEqual(oneMove.CopyRecords().Where((r,i)=>i!=118),ByteArrayComparer.Instance),tag + " selected move scope");
    moves.ApplyMovePreview(mp);
    Check(Equal(f.MoveRecords,mp.CopyRecords()),tag + " XY/WD move commit readback");
    Reject(()=>moves.ApplyMovePreview(met),tag + " stale move preview rejected");
    var moveDraft=moves.Read(1) with { Power=84 };
    moves.Save(1,moveDraft);
    Check(moves.Read(1).Power==84,tag + " individual move save after bulk");
    var pending=moves.PreviewMoves(BatchAction.Metronome,new BatchSettings(),mids);
    byte[] edited=File.ReadAllBytes(f.MovePath); edited[^1]^=1; File.WriteAllBytes(f.MovePath,edited);
    Reject(()=>moves.ApplyMovePreview(pending),tag + " external move write rejected");
    Check(File.ReadAllBytes(f.MovePath).SequenceEqual(edited),tag + " external move data not overwritten");
    var personalPending=f.Session.PreviewPersonal(BatchAction.PersonalModify,new BatchSettings {SetCatch=true,CatchValue=47},[1]);
    byte[] other=File.ReadAllBytes(f.PersonalPath);other[^1]^=1;File.WriteAllBytes(f.PersonalPath,other);
    Reject(()=>f.Session.ApplyPersonalPreview(personalPending),tag + " external personal write rejected");
    Check(File.ReadAllBytes(f.PersonalPath).SequenceEqual(other),tag + " external personal data not overwritten");
}

using(var a=new Fixture(GameVersion.USUM))
using(var b=new Fixture(GameVersion.USUM))
{
    var p=a.Session.PreviewPersonal(BatchAction.PersonalModify,new BatchSettings {SetCatch=true,CatchValue=37},[1]);
    Reject(()=>b.Session.ApplyPersonalPreview(p),"cross-session personal proposal rejected");
    var ma=new GameMoveService(a.Session);var mb=new GameMoveService(b.Session);
    var mp=ma.PreviewMoves(BatchAction.Metronome,new BatchSettings(),[1]);
    Reject(()=>mb.ApplyMovePreview(mp),"cross-session move proposal rejected");
    var copy=p.CopyRecords();copy[1][0]=0;
    Check(p.CopyRecords()[1][0]!=0,"preview records cannot be mutated through returned copies");
    var malformed=a.PersonalRecords;malformed[^1][0]^=1;
    new GARCFile(new GARC.MemGARC(File.ReadAllBytes(a.PersonalPath)),a.Game.GetGARCReference("personal"),a.PersonalPath){Files=malformed}.Save();
    a.Game.InitializePersonal();
    var bad=Fixture.CreateSession(a.Game,a.Root,a.PersonalPath);
    Reject(()=>bad.PreviewPersonal(BatchAction.PersonalModify,new BatchSettings {SetCatch=true},[1]),"inconsistent master table rejected");
    Reject(()=>BatchAlgorithms.Validate(new BatchSettings {Deviation=101}),"invalid stat deviation rejected");
    Reject(()=>BatchAlgorithms.Validate(new BatchSettings {CatchValue=256}),"invalid capture rejected");
    Reject(()=>b.Session.PreviewPersonal(BatchAction.PersonalModify,new BatchSettings(),[0]),"entry zero protected");
    Reject(()=>b.Session.PreviewPersonal(BatchAction.PersonalModify,new BatchSettings(),[]),"empty scope rejected");
}
RequestedIntegrationChecks.Run(Check,Reject);Review73Checks.Run(Check,Reject);
TemplateChecks.Run(Check, Reject);
ModuleChecks.Run(Check, Reject);
StaticGen6Checks.Run(Check, Reject);
CroEditorIntegrityChecks.Run(Check);
SwordShieldChecks.Run(Check, Reject); SwordShieldRandomizationChecks.Run(Check, Reject); SwordShieldGameplayChecks.Run(Check, Reject); SwordSurpriseChecks.Run(Check, Reject); SwordSurpriseIntegrationChecks.Run(Check, Reject); PokeFeurChecks.Run(Check, Reject);
StaticStarterChecks.Run(Check, Reject);
Gen6MechanicsChecks.Run(Check, Reject);
CroIntegrityChecks.Run(Check, Reject); SinglePurchaseChecks.Schema(Check,Reject); Gen7AdjustmentChecks.Run(Check,Reject);
RomExtractionChecks.Run(Check, Reject);
PickupChecks.Run(Check, Reject);
Machine6Checks.Run(Check, Reject);
Mart6Checks.Run(Check, Reject);
OPowerChecks.Run(Check, Reject);
CatchZoneChecks.Run(Check, Reject);
CatchZoneIntegrationChecks.Run(Check, Reject);
Gen6EncounterOrderChecks.Run(Check, Reject);
Trade6Checks.Run(Check, Reject);
Economy6Checks.Run(Check, Reject);
KingShield6Checks.Run(Check, Reject);
Gen6ScriptChecks.Run(Check, Reject);
FieldItems6Checks.Run(Check, Reject);
RecoveryChecks.Run(Check, Reject);
GlobalEditorBridgeChecks.Run(Check, Reject);
EvolutionParityChecks.Run(Check, Reject);
BattleFacilityChecks.Run(Check, Reject);
RestoreChecks.Run(Check, Reject);
BatchGen6Checks.Run(Check, Reject);XYIntegrationChecks.Run(Check,Reject); NativeGen6BatchChecks.Run(Check,Reject);
CatchBatchChecks.Run(Check,Reject);
ShinyBatchChecks.Run(Check,Reject);
GlobalCompletionChecks.Run(Check,Reject);
AesCtrChecks.Run(Check);
RebuildCacheChecks.Run(Check);
RebuildStabilityChecks.Run(Check);
HistoryInspectionChecks.Run(Check);
DefinitiveGameDataChecks.Run(Check,Reject);
GuidanceChecks.Run(Check,Reject);
StoryRandomChecks.Run(Check,Reject);
SelectedRestoreChecks.Run(Check,Reject);
IconChecks.Run(Check,Reject);
GraphicsChecks.Run(Check,Reject);
GarcShuffleChecks.Run(Check,Reject);
Tutor6Checks.Run(Check,Reject);
Tutor6CompatibilityChecks.Run(Check,Reject);
BatchSourcePolicyChecks.Run(Check,Reject);
Tm6CompatibilityChecks.Run(Check,Reject);
// Explicit headless mode keeps interactive smoke suites available in the default run.
if (OperatingSystem.IsWindows() && !(args.Length == 1 && args[0] == "--synthetic-only"))
{
    Exception? failure = null;
    var ui = new Thread(() => { try { UiSmoke.Run(Check);RequestedIntegrationChecks.RunUi(Check);Review73Checks.RunUi(Check); UtilityCompletionUiChecks.Run(Check);TitleScreenChecks.RunUi(Check);TitleMovieChecks.RunUi(Check); Tutor6CompatibilityChecks.RunUi(Check); RomToolUiChecks.Run(Check); GlobalEditorBridgeChecks.RunUi(Check); FieldItems6Checks.RunUi(Check); FeatureVisibilityChecks.Run(Check);MasterBatchChecks.RunUi(Check); Tm6CompatibilityChecks.RunUi(Check); GlobalCompletionChecks.RunUi(Check); BattleFacilityChecks.RunUi(Check); BatchGen6Checks.RunUi(Check); } catch(Exception ex) { failure = ex; } });
    ui.SetApartmentState(ApartmentState.STA); ui.Start(); ui.Join();
    if (failure is not null) throw new Exception("WPF smoke checks failed", failure);
}
Console.WriteLine($"Completed {checks} regression checks with synthetic XY, ORAS, SM and USUM data.");

sealed class ByteArrayComparer : IEqualityComparer<byte[]>
{
    public static readonly ByteArrayComparer Instance=new();
    public bool Equals(byte[]? a,byte[]? b)=>a is not null && b is not null && a.SequenceEqual(b);
    public int GetHashCode(byte[] a)=>a.Length;
}
sealed class Fixture : IDisposable
{
    public string Root {get;}=Path.Combine(Path.GetTempPath(),"3ds-progressive-tests-"+Guid.NewGuid().ToString("N"));
    public GameConfig Game {get;}
    public GameProjectSession Session {get;}
    public string PersonalPath=>Path.Combine(Game.RomFS,Game.GetGARCFileName("personal"));
    public string MovePath=>Path.Combine(Game.RomFS,Game.GetGARCFileName("move"));
    public byte[][] PersonalRecords=>new GARC.MemGARC(File.ReadAllBytes(PersonalPath)).Files;
    public byte[][] MoveRecords {get {var outer=new GARC.MemGARC(File.ReadAllBytes(MovePath)).Files;return Game.XY?outer:Mini.UnpackMini(outer[0],"WD");}}
    public Fixture(GameVersion version)
    {
        Directory.CreateDirectory(Root);
        Game=new GameConfig(version){RomFS=Path.Combine(Root,"RomFS"),ExeFS=Path.Combine(Root,"ExeFS")};
        Directory.CreateDirectory(Game.RomFS);Directory.CreateDirectory(Game.ExeFS);
        var refs=version switch {GameVersion.XY=>GARCReference.GARCReference_XY,GameVersion.ORAS=>GARCReference.GARCReference_AO,
            GameVersion.SM=>GARCReference.GARCReference_SN,_=>GARCReference.GARCReference_US};
        var text=version switch {GameVersion.XY=>TextReference.GameText_XY,GameVersion.ORAS=>TextReference.GameText_AO,
            GameVersion.SM=>TextReference.GameText_SM,_=>TextReference.GameText_USUM};
        Set("Files",refs);Set("GameText",text);Set("Info",new GameInfo(Game));
        Set("Variables",Game.Generation==7?TextVariableCode.VariableCodes_SM:version==GameVersion.XY?TextVariableCode.VariableCodes_XY:TextVariableCode.VariableCodes_AO);
        string[][] names=Enumerable.Range(0,text.Max(t=>t.Index)+1).Select(_=>Enumerable.Range(0,1000).Select(i=>"Entry"+i).ToArray()).ToArray();
        names[text.First(t=>t.Name==TextName.Types).Index]=Enumerable.Range(0,18).Select(i=>"Type"+i).ToArray();
        names[text.First(t=>t.Name==TextName.SpeciesNames).Index][289]="Slaking";
        Set("GameTextStrings",names);
        int size=version==GameVersion.XY?0x40:version==GameVersion.ORAS?0x50:0x54;
        byte[][] personal=Enumerable.Range(0,840).Select(i=>
        {
            byte[] data=Enumerable.Range(0,size).Select(n=>(byte)((n*17+i*3)%256)).ToArray();
            data[0x1C]=data[0x1D]=0;
            var p=new PersonalTable(data,version).Table[0];
            p.HP=i==292?1:60;p.ATK=80;p.DEF=70;p.SPE=75;p.SPA=65;p.SPD=70;p.Types=[1,2];
            p.CatchRate=100;p.FormeCount=1;p.BaseEXP=1000;p.EXPGrowth=0;
            p.Abilities=i==2?[23,71,23]:[1,2,3];p.EggGroups=[1,2];p.Items=[1,2,3];
            return p.Write();
        }).ToArray();
        byte[][] full=personal.Append(personal.SelectMany(r=>r).ToArray()).ToArray();
        WriteGarc(PersonalPath,full,Game.GetGARCReference("personal"));Game.InitializePersonal();
        byte[][] moves=Enumerable.Range(0,800).Select(i=>
        {
            // Distinct opaque bytes around fields; custom flag/Z data must survive.
            byte[] data=new byte[Game.Generation==7?0x28:0x22];
            data[^1]=0xA3;data[0x1F]=0x53;data[0x1E]=0xD7;
            Move m=Game.Generation==7?new Move7(data):new Move6(data);m.Type=2;m.Category=i%3;m.Power=75;m.Accuracy=100;m.PP=15;
            return m.Write();
        }).ToArray();
        WriteGarc(MovePath,Game.XY?moves:[Mini.PackMini(moves,"WD")],Game.GetGARCReference("move"));Game.InitializeMoves();
        Session=CreateSession(Game,Root,PersonalPath);
    }
    internal void WriteGarc(string path,byte[][] files,GARCReference reference)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var garc=GARC.PackGARC(files,Game.GARCVersion,4);new GARCFile(garc,reference,path).Save();
    }
    void Set(string name,object value)=>typeof(GameConfig).GetProperty(name)!.SetValue(Game,value);
    public static GameProjectSession CreateSession(GameConfig game,string root,string path)=>(GameProjectSession)
        typeof(GameProjectSession).GetConstructors(BindingFlags.Instance|BindingFlags.NonPublic).Single().Invoke([game,root,path]);
    public void Dispose()=>Directory.Delete(Root,true);
}
