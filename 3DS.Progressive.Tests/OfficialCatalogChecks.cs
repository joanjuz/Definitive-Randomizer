using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Services;

/// <summary>
/// Official catalog manifest (P2.2-B, docs/contracts/OFFICIAL_CATALOG.md): strict reading of every document, SHA-256 and application version,
/// per-title selection (D-03 c: USUM US/UM, XY with and without Player Level Caps or Persistent Items, ORAS with Rare Candy only in Omega Ruby,
/// SM with one document), precomposed variants that never run together (D-05), reduced families (D-07), per-run documents with deterministic
/// identities (D-02), the 4 MiB limit and the plan of every family with the default selection and with each add-on. Synthetic manifest and
/// documents built here, synthetic projects, a synthetic executor and plans only: no official profile, no packaged resource, no ROM, not in game.
/// </summary>
internal static class OfficialCatalogChecks
{
    private const string App="test-catalog-1";
    private const string Banner="ExeFS/banner.bin",Header="ExeFS/header.bin";

    /// <summary>Plans only. Execution is not under test here.</summary>
    private sealed class Synthetic:ProfileOperationExecutor
    {
        internal override IReadOnlyCollection<string> Types=>["moves.randomize","personal.modify","trainers.randomize","patch.player-level-caps","patch.persistent-items","patch.rare-candy"];
        internal override string? ConfigProblem(ProfileV2Operation op)=>op.Config["target"] is JsonValue?null:"Falta target.";
        internal override IReadOnlyCollection<string>? MayWrite(ProfileV2Operation op,GameProjectSession session)=>[op.Config["target"]!.GetValue<string>().Replace('/','\\')];
        internal override ProfileUnitResult Execute(ProfileUnitContext c)=>throw new InvalidOperationException("La suite del catálogo solo planifica.");
    }
    private static readonly ProfileExecutorRegistry Executors=new([new Synthetic()]);

    // ---- synthetic authoring -----------------------------------------------------------------------------------------

    private sealed record Spec(string Slot,string Type,string Mode,string[]? Conflicts=null,string[]? DependsOn=null);

    private static readonly Dictionary<string,(GameVersion Version,string Game,ulong[] Titles)> Families=new()
    {
        ["XY"]=(GameVersion.XY,"xy",[0x0004000000055D00UL,0x0004000000055E00UL]),["ORAS"]=(GameVersion.ORAS,"oras",[0x000400000011C400UL,0x000400000011C500UL]),
        ["SM"]=(GameVersion.SM,"sm",[]),["USUM"]=(GameVersion.USUM,"usum",[0x00040000001B5000UL,0x00040000001B5100UL]),
    };

    private static byte[] Author(string key,string family,string file,Spec[] specs,string? policy=null,string? id=null,string[]? games=null)
    {
        string Op(string slot)=>OfficialCatalog.OperationId(key,slot);
        var ops=specs.Select((s,i)=>new ProfileV2Operation(Op(s.Slot),s.Type,OperationTypeRegistry.Get(s.Type).Algorithm,s.Slot,
            new JsonObject{["target"]=i%2==0?Banner:Header,["value"]=i},new(s.Mode),[],["game:"+Families[family].Game],[],(s.Conflicts??[]).Select(Op).ToArray(),[],
            new("complete",[]),new(s.Mode=="none"?"exact":"seeded"),"",DependsOn:s.DependsOn?.Select(Op).ToArray())).ToArray();
        var spec=ProfileV2.Platforms["3ds"][family];
        var d=new ProfileV2Document(ProfileV2.Format,ProfileV2.Version,id??OfficialCatalog.ProfileId(key,file),key+" sintético","Definitive Randomizer","",
            "2026-12-17T12:00:00Z","2026-12-17T12:00:00Z",new("Definitive Randomizer",App),new("3ds",family,spec.Generation,games??spec.Games),new(App,[]),
            policy==ProfileV2.Fixed?new(DrSeed.Scheme,ProfileV2.Fixed,"42"):new(DrSeed.Scheme,ProfileV2.PerRun),ops,new(),new("complete",[]),new("none"),
            new("profile-v2"),[],new("","",""));
        return ProfileV2.Write(d);
    }

    // Slots shared by every family. «personal» is the base of the variant slot of the two add-ons that reconfigure it (D-05).
    private static Spec[] Base(params Spec[] extra)=>
    [
        new("species","moves.randomize","derived"),
        new("personal","personal.modify","none"),
        new("personal-types","personal.modify","none",["personal"]),
        new("personal-abilities","personal.modify","none",["personal","personal-types"]),
        new("personal-types-abilities","personal.modify","none",["personal","personal-types","personal-abilities"]),
        new("trainers","trainers.randomize","derived"),
        new("boss-moves","trainers.randomize","derived"),
        new("inverse","moves.randomize","derived"),
        ..extra,
    ];
    private static string[] Ids(string key,params string[] slots)=>slots.Select(s=>OfficialCatalog.OperationId(key,s)).ToArray();

    private static OfficialDocumentEntry Entry(string key,string file,byte[] bytes,string[] titles,string[] extraDefault,bool inverse)
    {
        var addons=new List<OfficialAddonOperations>{new("boss-moves",Ids(key,"boss-moves"))};
        if(inverse)addons.Add(new("inverse",Ids(key,"inverse")));
        return new(file,Convert.ToHexString(SHA256.HashData(bytes)),titles,Ids(key,["species","personal","trainers",..extraDefault]),addons.ToArray(),
        [
            new(Ids(key,"personal")[0],
            [
                new(["random-types"],Ids(key,"personal-types")[0]),new(["random-abilities"],Ids(key,"personal-abilities")[0]),
                new(["random-abilities","random-types"],Ids(key,"personal-types-abilities")[0]),
            ]),
        ]);
    }

    private sealed class Catalog
    {
        internal readonly Dictionary<string,byte[]> Files=new(StringComparer.Ordinal);
        internal OfficialCatalogManifest Manifest=null!;
        internal byte[] Bytes=>JsonSerializer.SerializeToUtf8Bytes(Manifest,ProfileV2.Options);
        internal OfficialCatalog Load(string app=App)=>OfficialCatalog.Load(Bytes,n=>Files.GetValueOrDefault(n),app);
        internal OfficialDocumentEntry Add(string key,string family,string file,string[] titles,Spec[] specs,string[]? extraDefault=null,bool inverse=true)
        {
            byte[] b=Author(key,family,file,specs);Files[file]=b;return Entry(key,file,b,titles,extraDefault??[],inverse);
        }
    }

    private static OfficialAddon[] Addons(params string[] families)=>
    [
        new("random-types","Tipos aleatorios",families,[],[]),
        new("random-abilities","Habilidades aleatorias",families,[],[]),
        new("boss-moves","Movimientos de jefes",families,["inverse"],[]),
        new("inverse","Combates inversos",families.Where(f=>f is "XY" or "USUM").ToArray(),["boss-moves"],
            ["H-03: los selectores de entrenadores evalúan con la tabla de tipos original; con la inversa eligen mal."]),
    ];

    /// <summary>The warning of OF-90's default selection in SM (manifest format 2, P2.2-J).</summary>
    internal const string FamilyWarning="Aviso sintético de la selección por defecto en SM (H-01).";

    /// <summary>
    /// OF-90: every family. XY split by Player Level Caps, ORAS by Rare Candy (Omega Ruby only), USUM per title, SM one reduced document.
    /// OF-91: XY and ORAS without title-bound pieces (one document each). OF-92: XY split by Persistent Items.
    /// </summary>
    private static Catalog Build()
    {
        var c=new Catalog();
        const string a="OF-90",b="OF-91",p="OF-92";
        var of90=new OfficialProfileEntry(a,"Sintético completo",
        [
            new("XY",OfficialCatalog.Complete,[],
            [
                c.Add(a,"XY",a+".XY.X.drprofile.json",["X"],Base(new Spec("caps","patch.player-level-caps","none")),["caps"]),
                c.Add(a,"XY",a+".XY.Y.drprofile.json",["Y"],Base(new Spec("caps","patch.player-level-caps","none")),["caps"]),
            ]),
            new("ORAS",OfficialCatalog.Complete,[],
            [
                c.Add(a,"ORAS",a+".ORAS.OR.drprofile.json",["OR"],Base(new Spec("candy","patch.rare-candy","none")),["candy"],inverse:false),
                c.Add(a,"ORAS",a+".ORAS.drprofile.json",["AS"],Base(),inverse:false),
            ]),
            new("SM",OfficialCatalog.Reduced,["Player Level Caps","Persistent Items"],[c.Add(a,"SM",a+".SM.drprofile.json",["S","M"],Base(),inverse:false)],[FamilyWarning]),
            new("USUM",OfficialCatalog.Complete,[],
            [
                c.Add(a,"USUM",a+".USUM.US.drprofile.json",["US"],Base()),
                c.Add(a,"USUM",a+".USUM.UM.drprofile.json",["UM"],Base()),
            ]),
        ],Addons("XY","ORAS","SM","USUM"));
        var of91=new OfficialProfileEntry(b,"Sintético sin piezas por título",
        [
            new("XY",OfficialCatalog.Complete,[],[c.Add(b,"XY",b+".XY.drprofile.json",["X","Y"],Base())]),
            new("ORAS",OfficialCatalog.Complete,[],[c.Add(b,"ORAS",b+".ORAS.drprofile.json",["OR","AS"],Base(),inverse:false)]),
        ],Addons("XY","ORAS"));
        var of92=new OfficialProfileEntry(p,"Sintético con objetos persistentes",
        [
            new("XY",OfficialCatalog.Complete,[],
            [
                c.Add(p,"XY",p+".XY.X.drprofile.json",["X"],Base(new Spec("persistent","patch.persistent-items","none")),["persistent"]),
                c.Add(p,"XY",p+".XY.Y.drprofile.json",["Y"],Base()),
            ]),
        ],Addons("XY"));
        c.Manifest=new(OfficialCatalog.Format,OfficialCatalog.Version,"2026.12-synthetic",App,[of90,of91,of92]);
        return c;
    }

    /// <summary>The synthetic catalog for the profile manager's checks (P2.2-D): a reduced SM, add-ons with a conflict, a warning and variants.</summary>
    internal static OfficialCatalogState SyntheticState()=>new(Build().Load(),null,null);

    // ---- checks ------------------------------------------------------------------------------------------------------

    internal static void Run(Action<bool,string> check)
    {
        void Guard(string name,Action body){try{body();}catch(Exception e){check(false,name+": "+e.GetType().Name+" "+e.Message);}}
        Guard("Catalog_Loads",()=>Loads(check));
        Guard("Catalog_Identities",()=>Identities(check));
        Guard("Catalog_Plans",()=>Plans(check));
        Guard("Catalog_Titles",()=>Titles(check));
        Guard("Catalog_Variants",()=>Variants(check));
        Guard("Catalog_AddonVariants",()=>AddonVariants(check));
        Guard("Catalog_Clashes",()=>Clashes(check));
        Guard("Catalog_Rejections",()=>Rejections(check));
        Guard("Catalog_Selection",()=>SelectionRejections(check));
        Guard("Catalog_Folder",()=>Folder(check));
    }

    private static void Loads(Action<bool,string> check)
    {
        var c=Build();var catalog=c.Load();
        check(catalog.Documents.Count==c.Files.Count&&c.Files.Count==11,"Catalog_LoadsEveryDocumentOfTheManifest ("+catalog.Documents.Count+")");
        bool strict=c.Files.All(p=>ProfileV2.Read(p.Value).Integrity.DocumentSha256==catalog.Documents[p.Key].Integrity.DocumentSha256);
        check(strict,"Catalog_EveryDocumentPassesTheStrictReader");
        check(c.Files.Values.All(b=>b.Length<ProfileV2.MaxBytes),"Catalog_EveryDocumentIsUnder4MiB (max "+c.Files.Values.Max(b=>b.Length)+" bytes)");
        check(c.Manifest.Profiles.SelectMany(p=>p.Families).SelectMany(f=>f.Documents).All(e=>e.Sha256==Convert.ToHexString(SHA256.HashData(c.Files[e.File]))),
            "Catalog_HashesMatchTheDocuments");
        var any=catalog.Documents.Values.First();
        check(catalog.Official(any) is not null&&catalog.Official(ProfileV2.Duplicate(any,Guid.NewGuid(),"Copia",DateTime.UtcNow)) is null,
            "Catalog_OfficialRecognisesOnlyItsOwnDocuments (a duplicate is a user profile)");
        check(OfficialCatalog.CurrentAppVersion is {Length:>0} v&&!v.Contains('+'),"Catalog_CurrentAppVersionHasNoCommitSuffix ("+OfficialCatalog.CurrentAppVersion+")");
    }

    private static void Identities(Action<bool,string> check)
    {
        var c=Build();var catalog=c.Load();
        check(catalog.Documents.Values.All(d=>d.Seed.Policy==ProfileV2.PerRun&&d.Seed.Master is null&&d.Seed.Scheme==DrSeed.Scheme),"Catalog_DocumentsArePerRunWithoutMaster (D-02)");
        check(catalog.Documents.All(p=>p.Value.Id==OfficialCatalog.ProfileId(p.Key.Split('.')[0],p.Key)),"Catalog_ProfileIdentitiesAreDeterministic");
        check(catalog.Documents.All(p=>p.Value.Operations.All(o=>o.Id==OfficialCatalog.OperationId(p.Key.Split('.')[0],o.Title))),"Catalog_OperationIdentitiesAreDeterministicPerSlot");
        var us=catalog.Documents["OF-90.USUM.US.drprofile.json"];var um=catalog.Documents["OF-90.USUM.UM.drprofile.json"];
        check(us.Operations.Select(o=>o.Id).SequenceEqual(um.Operations.Select(o=>o.Id))&&us.Id!=um.Id,"Catalog_ARuleKeepsItsIdentityAcrossTitlesAndTheDocumentsDiffer");
        var again=Build();
        check(c.Files.All(p=>again.Files[p.Key].AsSpan().SequenceEqual(p.Value))&&again.Bytes.AsSpan().SequenceEqual(c.Bytes),"Catalog_AuthoringTwiceGivesIdenticalBytes");
        string id=OfficialCatalog.Id("OF-01","operation","x");
        check(id==OfficialCatalog.Id("OF-01","operation","x")&&id!=OfficialCatalog.Id("OF-01","operation","y")&&id[14]=='8'&&"89ab".Contains(id[19])&&ProfileV2.IsId(id),
            "Catalog_IdIsAStableVersion8Guid ("+id+")");
    }

    private static Fixture Project(string family,ulong? title)
    {
        var f=new Fixture(Families[family].Version);
        if(title is {} t)File.WriteAllBytes(Path.Combine(f.Root,"HeaderNCCH0.bin"),ProfileGameplayChecks.Ncch(t));
        return f;
    }

    private static IEnumerable<string[]> Subsets(string[] keys)=>Enumerable.Range(0,1<<keys.Length).Select(m=>keys.Where((_,i)=>(m>>i&1)==1).ToArray());

    /// <summary>Every family and title: the default selection and every add-on alone plan with ProfileRunner; every combination never runs two variants together.</summary>
    private static void Plans(Action<bool,string> check)
    {
        var c=Build();var catalog=c.Load();
        foreach(var profile in c.Manifest.Profiles)
            foreach(var family in profile.Families)
            {
                var titles=Families[family.Family].Titles;
                IEnumerable<ulong?> list=titles.Length==0?new ulong?[]{null}:titles.Select(t=>(ulong?)t);
                foreach(ulong? title in list)
                {
                    using var f=Project(family.Family,title);
                    string label=$"Catalog_Plan {profile.Key} {family.Family} {(title is null?"(sin título)":OfficialCatalog.Titles[title.Value].Title)}";
                    var applicable=profile.Addons.Where(a=>a.Families.Contains(family.Family)).Select(a=>a.Key).ToArray();
                    foreach(var addons in new[]{Array.Empty<string>()}.Concat(applicable.Select(a=>new[]{a})))
                    {
                        var s=catalog.Select(profile.Key,f.Session,addons);
                        var plan=ProfileRunner.Plan(s.Document,f.Session,new(){Selection=s.Selection,Master=7},Executors);
                        check(plan.Executable&&plan.Units.Count==s.Selection.Count,label+" "+(addons.Length==0?"por defecto":addons[0])+ProfileSecondaryChecks.Why(plan));
                    }
                    bool exclusive=true;int planned=0;
                    foreach(var addons in Subsets(applicable))
                    {
                        OfficialSelection s;
                        try{s=catalog.Select(profile.Key,f.Session,addons);}
                        catch(OfficialCatalogException e)when(e.Code=="addons-conflict"){continue;}
                        var members=s.Entry.Variants.Select(v=>v.Options.Select(o=>o.Operation).Prepend(v.Base).Count(s.Selection.Contains));
                        exclusive&=members.All(n=>n==1);
                        if(ProfileRunner.Plan(s.Document,f.Session,new(){Selection=s.Selection,Master=7},Executors).Executable)planned++;
                    }
                    int expected=Subsets(applicable).Count(x=>!(x.Contains("boss-moves")&&x.Contains("inverse")));
                    check(exclusive&&planned==expected,label+": every compatible combination plans and takes exactly one variant per slot ("+planned+"/"+expected+")");
                }
            }
    }

    private static void Titles(Action<bool,string> check)
    {
        var catalog=Build().Load();
        string File_(string key,string family,ulong? title)
        {
            using var f=Project(family,title);return catalog.Select(key,f.Session,[]).Entry.File;
        }
        bool Has(string key,string family,ulong? title,string slot)
        {
            using var f=Project(family,title);return catalog.Select(key,f.Session,[]).Selection.Contains(OfficialCatalog.OperationId(key,slot));
        }
        check(File_("OF-90","USUM",0x00040000001B5000UL)=="OF-90.USUM.US.drprofile.json"&&File_("OF-90","USUM",0x00040000001B5100UL)=="OF-90.USUM.UM.drprofile.json",
            "Catalog_Title_UsumUltraSunAndUltraMoonPickTheirDocument");
        check(File_("OF-90","XY",0x0004000000055D00UL)=="OF-90.XY.X.drprofile.json"&&File_("OF-90","XY",0x0004000000055E00UL)=="OF-90.XY.Y.drprofile.json"&&
              Has("OF-90","XY",0x0004000000055E00UL,"caps"),"Catalog_Title_XyWithLevelCapsPicksPerTitle");
        check(File_("OF-92","XY",0x0004000000055D00UL)=="OF-92.XY.X.drprofile.json"&&Has("OF-92","XY",0x0004000000055D00UL,"persistent")&&
              !Has("OF-92","XY",0x0004000000055E00UL,"persistent"),"Catalog_Title_XyWithPersistentItemsPicksPerTitle");
        check(File_("OF-91","XY",0x0004000000055D00UL)=="OF-91.XY.drprofile.json"&&File_("OF-91","XY",0x0004000000055E00UL)=="OF-91.XY.drprofile.json"&&
              File_("OF-91","XY",null)=="OF-91.XY.drprofile.json","Catalog_Title_XyWithoutTitlePiecesSharesOneDocumentAndNeedsNoTitle");
        check(File_("OF-90","ORAS",0x000400000011C400UL)=="OF-90.ORAS.OR.drprofile.json"&&Has("OF-90","ORAS",0x000400000011C400UL,"candy")&&
              File_("OF-90","ORAS",0x000400000011C500UL)=="OF-90.ORAS.drprofile.json"&&!Has("OF-90","ORAS",0x000400000011C500UL,"candy"),
            "Catalog_Title_OrasRareCandyOnlyInOmegaRuby");
        check(File_("OF-90","SM",null)=="OF-90.SM.drprofile.json"&&File_("OF-90","SM",0x0004000000175E00UL)=="OF-90.SM.drprofile.json","Catalog_Title_SmHasOneDocument");
        using(var f=Project("SM",null))
        {
            var s=catalog.Select("OF-90",f.Session,[]);
            check(s.Reduced&&s.Warnings.Count==2&&s.Warnings[0].Contains("Player Level Caps")&&s.Warnings[0].Contains("reducido"),"Catalog_ReducedFamilyListsItsMissingPieces (D-07)");
            // P2.2-J: the family's default warnings come right after the reduced state, then those of the add-ons chosen.
            var t=catalog.Select("OF-90",f.Session,["boss-moves"]);
            check(s.Warnings[1]==FamilyWarning&&t.Warnings.SequenceEqual(s.Warnings),"Catalog_FamilyWarningsFollowTheReducedState (format 2)");
            var usum=catalog.Select("OF-90","USUM",0x00040000001B5000UL,[]);
            check(usum.Warnings.Count==0,"Catalog_FamiliesWithoutWarningsHaveNone");
        }
        Expect(check,"title-unknown",()=>File_("OF-90","USUM",null),"Catalog_Title_UsumWithoutHeaderIsRefused");
        Expect(check,"title-unknown",()=>File_("OF-90","XY",0x0004000000099900UL),"Catalog_Title_UnknownTitleIdIsRefusedWhenTheFamilyIsSplit");
        Expect(check,"title-mismatch",()=>File_("OF-90","USUM",0x0004000000055D00UL),"Catalog_Title_AnotherFamilysTitleIsRefused");
        Expect(check,"title-mismatch",()=>File_("OF-91","XY",0x00040000001B5000UL),"Catalog_Title_AnotherFamilysTitleIsRefusedEvenWithOneDocument");
    }

    /// <summary>P2.2-J: an add-on that changes bytes a later operation records needs a variant of that one, or a conflict with its add-on.</summary>
    private static void Clashes(Action<bool,string> check)
    {
        var d=Build().Load().Documents["OF-90.USUM.US.drprofile.json"];
        ProfileV2Operation Op(int i,params string[] refs)=>d.Operations[i] with {Preconditions=refs.Select(r=>new HistoryReference(r.Contains('@')?"record":"file",r,null)).ToArray()};
        var a=Op(0,"RomFS/.crr/static.crr@0x4A0+1152","RomFS/Battle.cro@0x20+32");     // add-on «a»
        var later=Op(1,"RomFS/.crr/static.crr@0x4A0+1152");                           // default operation after it
        var apart=Op(2,"RomFS/.crr/static.crr@0x2000+32","ExeFS/.code.bin@0x100+4");   // other bytes of the same file
        var whole=Op(3,"RomFS/Battle.cro");                                            // a file precondition covers the whole file
        IReadOnlyCollection<string> None(string _)=>[];
        var addonOf=new Dictionary<string,string>{[a.Id]="a"};
        check(OfficialCatalogAuthoring.Clashes([a,later],addonOf,[],None).Count()==1,"Catalog_Clash_DefaultOperationAfterAnAddonThatChangesItsBytes");
        check(!OfficialCatalogAuthoring.Clashes([later,a],addonOf,[],None).Any(),"Catalog_Clash_NoneWhenTheAddonComesAfter");
        check(!OfficialCatalogAuthoring.Clashes([a,apart],addonOf,[],None).Any(),"Catalog_Clash_NoneForOtherBytesOfTheSameFile");
        check(OfficialCatalogAuthoring.Clashes([a,whole],addonOf,[],None).Count()==1,"Catalog_Clash_AFilePreconditionCoversTheWholeFile");
        check(!OfficialCatalogAuthoring.Clashes([a,later],addonOf,[new(later.Id,[new(["a"],a.Id)])],None).Any(),"Catalog_Clash_NoneWithAVariantForThatAddon");
        var b=new Dictionary<string,string>{[a.Id]="a",[later.Id]="b"};
        check(OfficialCatalogAuthoring.Clashes([a,later],b,[],None).Count()==1,"Catalog_Clash_TwoAddonsOnTheSameBytes");
        check(!OfficialCatalogAuthoring.Clashes([a,later],b,[],k=>k=="a"?["b"]:[]).Any(),"Catalog_Clash_NoneWhenTheAddonsAreIncompatible");
    }

    /// <summary>
    /// P2.4: a variant whose base is an add-on operation (the pair a later add-on composes with it, B7b): it counts only with its owner chosen
    /// and another add-on of its options; the validation refuses an option without the owner or with the owner alone.
    /// </summary>
    private static void AddonVariants(Action<bool,string> check)
    {
        const string k="OF-93";const ulong us=0x00040000001B5000UL;
        var c=new Catalog();
        OfficialProfileEntry Profile_(OfficialVariantSlot[] extra)
        {
            OfficialDocumentEntry Doc(string t)=>c.Add(k,"USUM",k+".USUM."+t+".drprofile.json",[t],Base(new Spec("inverse-types","moves.randomize","derived",["inverse"]))) is var e?
                e with {Variants=[..e.Variants,..extra]}:null!;
            return new(k,"Sintético con variante de complemento",[new("USUM",OfficialCatalog.Complete,[],[Doc("US"),Doc("UM")])],Addons("USUM"));
        }
        string Id(string slot)=>OfficialCatalog.OperationId(k,slot);
        OfficialCatalog Load(OfficialVariantSlot[] extra){c.Manifest=new(OfficialCatalog.Format,OfficialCatalog.Version,"2026.12-synthetic",App,[Profile_(extra)]);return c.Load();}
        var catalog=Load([new(Id("inverse"),[new(["inverse","random-types"],Id("inverse-types"))])]);
        string[] Pick(params string[] addons)=>catalog.Select(k,"USUM",us,addons).Selection.ToArray();
        check(!Pick().Contains(Id("inverse"))&&!Pick().Contains(Id("inverse-types")),"Catalog_AddonVariant_NotChosenWithoutItsAddon");
        check(!Pick("random-types").Contains(Id("inverse-types"))&&!Pick("random-types").Contains(Id("inverse")),"Catalog_AddonVariant_TheOtherAddonAloneDoesNotTakeIt");
        check(Pick("inverse") is var alone&&alone.Contains(Id("inverse"))&&!alone.Contains(Id("inverse-types")),"Catalog_AddonVariant_TheAddonAloneKeepsItsOperation");
        check(Pick("inverse","random-types") is var pair&&pair.Contains(Id("inverse-types"))&&!pair.Contains(Id("inverse"))&&pair.Contains(Id("personal-types")),
            "Catalog_AddonVariant_ThePairTakesItsComposedOperation");
        check(Pick("inverse","random-abilities") is var other&&other.Contains(Id("inverse"))&&!other.Contains(Id("inverse-types")),"Catalog_AddonVariant_AnAddonOutsideItsOptionsKeepsTheBase");
        Expect(check,"variant-invalid",()=>Load([new(Id("inverse"),[new(["random-types"],Id("inverse-types"))])]),"Catalog_AddonVariant_AnOptionWithoutTheOwnerIsRefused");
        Expect(check,"variant-invalid",()=>Load([new(Id("inverse"),[new(["inverse"],Id("inverse-types"))])]),"Catalog_AddonVariant_AnOptionWithTheOwnerAloneIsRefused");
    }

    private static void Variants(Action<bool,string> check)
    {
        var catalog=Build().Load();
        string[] Pick(params string[] addons)=>catalog.Select("OF-90","USUM",0x00040000001B5000UL,addons).Selection.ToArray();
        string Id(string slot)=>OfficialCatalog.OperationId("OF-90",slot);
        check(Pick().Contains(Id("personal"))&&!Pick().Contains(Id("personal-types")),"Catalog_Variant_DefaultKeepsTheBase");
        check(Pick("random-types") is var t&&t.Contains(Id("personal-types"))&&!t.Contains(Id("personal")),"Catalog_Variant_OneAddonReplacesTheBase");
        check(Pick("random-abilities","random-types") is var both&&both.Contains(Id("personal-types-abilities"))&&!both.Contains(Id("personal"))&&
              !both.Contains(Id("personal-types"))&&!both.Contains(Id("personal-abilities")),"Catalog_Variant_TheCombinationTakesItsOwnPrecomposedVariant");
        var s=catalog.Select("OF-90","USUM",0x00040000001B5000UL,["inverse"]);
        check(s.Warnings.Any(w=>w.StartsWith("H-03")),"Catalog_AddonWarningsAreReturned (H-03)");
        var d=s.Document;
        check(ProfileV2.SelectionProblem(d,[Id("personal"),Id("personal-types")]) is not null,"Catalog_Variant_TheDocumentItselfRefusesTwoVariantsTogether");
        check(s.Selection.SequenceEqual(d.Operations.Select(o=>o.Id).Where(s.Selection.Contains)),"Catalog_SelectionIsInDocumentOrder");
    }

    private static void Expect(Action<bool,string> check,string code,Action action,string label)
    {
        try{action();check(false,label+": no se rechazó");}
        catch(OfficialCatalogException e){check(e.Code==code,label+" ("+e.Code+": "+e.Message+")");}
    }
    private static void Expect(Action<bool,string> check,string code,Func<object?> action,string label)=>Expect(check,code,()=>{_=action();},label);

    private static Catalog Edit(Func<OfficialCatalogManifest,OfficialCatalogManifest> edit){var c=Build();c.Manifest=edit(c.Manifest);return c;}
    private static OfficialCatalogManifest Profile(OfficialCatalogManifest m,string key,Func<OfficialProfileEntry,OfficialProfileEntry> edit)=>
        m with {Profiles=m.Profiles.Select(p=>p.Key==key?edit(p):p).ToArray()};
    private static OfficialProfileEntry Family(OfficialProfileEntry p,string family,Func<OfficialFamilyEntry,OfficialFamilyEntry> edit)=>
        p with {Families=p.Families.Select(f=>f.Family==family?edit(f):f).ToArray()};
    /// <summary>Replaces a document's bytes and keeps the manifest hash in step, so only the rule under test fails.</summary>
    private static Catalog Replace(string file,byte[] bytes,Func<OfficialDocumentEntry,OfficialDocumentEntry>? edit=null)
    {
        var c=Build();c.Files[file]=bytes;string sha=Convert.ToHexString(SHA256.HashData(bytes));
        c.Manifest=c.Manifest with {Profiles=c.Manifest.Profiles.Select(p=>p with {Families=p.Families.Select(f=>f with {Documents=f.Documents.Select(e=>
            e.File==file?(edit?.Invoke(e)??e) with {Sha256=sha}:e).ToArray()}).ToArray()}).ToArray()};
        return c;
    }

    private static void Rejections(Action<bool,string> check)
    {
        const string us="OF-90.USUM.US.drprofile.json";
        // Integrity and version.
        var altered=Build();var bytes=(byte[])altered.Files[us].Clone();bytes[^2]^=0x20;altered.Files[us]=bytes;
        Expect(check,"document-altered",()=>altered.Load(),"Catalog_Reject_AlteredDocument");
        Expect(check,"document-altered",()=>Edit(m=>Profile(m,"OF-90",p=>Family(p,"USUM",f=>f with {Documents=[f.Documents[0] with {Sha256=new string('A',64)},f.Documents[1]]}))).Load(),
            "Catalog_Reject_AlteredHashInTheManifest");
        Expect(check,"catalog-version",()=>Build().Load("other-version"),"Catalog_Reject_AnotherApplicationVersion (D-12)");
        var missing=Build();missing.Files.Remove(us);
        Expect(check,"document-missing",()=>missing.Load(),"Catalog_Reject_MissingDocument");
        var huge=Build();huge.Files[us]=new byte[ProfileV2.MaxBytes+1];
        Expect(check,"document-too-large",()=>huge.Load(),"Catalog_Reject_DocumentOver4MiB");
        Expect(check,"document-invalid",()=>Replace(us,Encoding.UTF8.GetBytes("{\"format\":\"definitive-randomizer-profile\",\"version\":2}")).Load(),"Catalog_Reject_DocumentTheStrictReaderRefuses");
        // Manifest schema.
        var unknown=Build();var node=JsonNode.Parse(unknown.Bytes)!;node["extra"]=1;
        Expect(check,"schema",()=>OfficialCatalog.Load(Encoding.UTF8.GetBytes(node.ToJsonString()),n=>unknown.Files.GetValueOrDefault(n),App),"Catalog_Reject_UnknownManifestProperty");
        string dup=Encoding.UTF8.GetString(Build().Bytes).Replace("\"catalogVersion\"","\"catalogVersion\": \"x\", \"catalogVersion\"");
        Expect(check,"duplicate-property",()=>OfficialCatalog.Load(Encoding.UTF8.GetBytes(dup),_=>null,App),"Catalog_Reject_RepeatedManifestProperty");
        Expect(check,"format-unknown",()=>OfficialCatalog.Load("{\"format\":\"x\",\"version\":1}"u8.ToArray(),_=>null,App),"Catalog_Reject_UnknownFormat");
        // P2.2-J: format 2 only (family warnings); each warning a short line, never repeated.
        var v1=JsonNode.Parse(Build().Bytes)!;v1["version"]=1;
        Expect(check,"version-unsupported",()=>OfficialCatalog.Load(Encoding.UTF8.GetBytes(v1.ToJsonString()),n=>Build().Files.GetValueOrDefault(n),App),"Catalog_Reject_ManifestFormat1");
        Expect(check,"entry-invalid",()=>Edit(m=>Profile(m,"OF-90",p=>Family(p,"SM",f=>f with {Warnings=[FamilyWarning,FamilyWarning]}))).Load(),"Catalog_Reject_RepeatedFamilyWarning");
        Expect(check,"entry-invalid",()=>Edit(m=>Profile(m,"OF-90",p=>Family(p,"SM",f=>f with {Warnings=[" "]}))).Load(),"Catalog_Reject_BlankFamilyWarning");
        Expect(check,"entry-invalid",()=>Edit(m=>Profile(m,"OF-90",p=>Family(p,"SM",f=>f with {Warnings=[new string('x',401)]}))).Load(),"Catalog_Reject_FamilyWarningOver400Characters");
        // Documents: seed, identity and target.
        Expect(check,"seed-policy",()=>Replace(us,Author("OF-90","USUM",us,Base(),policy:ProfileV2.Fixed)).Load(),"Catalog_Reject_FixedSeed (D-02)");
        Expect(check,"profile-id",()=>Replace(us,Author("OF-90","USUM",us,Base(),id:Guid.NewGuid().ToString("D"))).Load(),"Catalog_Reject_NonDeterministicProfileId");
        Expect(check,"document-target",()=>Replace(us,Author("OF-90","USUM",us,Base(),games:["US"])).Load(),"Catalog_Reject_DocumentLimitedToOneTitle (the manifest chooses the title)");
        // Titles and D-03.
        Expect(check,"titles-coverage",()=>Edit(m=>Profile(m,"OF-90",p=>Family(p,"USUM",f=>f with {Documents=[f.Documents[0],f.Documents[1] with {Titles=["US"]}]}))).Load(),
            "Catalog_Reject_ATitleServedTwice");
        Expect(check,"title-policy",()=>Edit(m=>Profile(m,"OF-90",p=>Family(p,"USUM",f=>f with {Documents=[f.Documents[0] with {Titles=["US","UM"]}]}))).Load(),
            "Catalog_Reject_UsumWithOneDocument");
        var smSplit=Build();smSplit.Manifest=Profile(smSplit.Manifest,"OF-90",p=>Family(p,"SM",f=>f with {Documents=
            [f.Documents[0] with {Titles=["S"]},smSplit.Add("OF-90","SM","OF-90.SM.M.drprofile.json",["M"],Base(),inverse:false)]}));
        Expect(check,"title-policy",()=>smSplit.Load(),"Catalog_Reject_SmSplitByTitle");
        var xySplit=Build();xySplit.Manifest=Profile(xySplit.Manifest,"OF-91",p=>Family(p,"XY",f=>f with {Documents=
            [f.Documents[0] with {Titles=["X"]},xySplit.Add("OF-91","XY","OF-91.XY.Y.drprofile.json",["Y"],Base())]}));
        Expect(check,"title-policy",()=>xySplit.Load(),"Catalog_Reject_XySplitWithoutLevelCapsOrPersistentItems");
        Expect(check,"title-policy",()=>Replace("OF-90.ORAS.drprofile.json",Author("OF-90","ORAS","OF-90.ORAS.drprofile.json",Base(new Spec("candy","patch.rare-candy","none")))).Load(),
            "Catalog_Reject_RareCandyInTheAlphaSapphireDocument");
        var capsShared=Build();capsShared.Manifest=Profile(capsShared.Manifest,"OF-90",p=>Family(p,"XY",f=>f with {Documents=[f.Documents[0] with {Titles=["X","Y"]}]}));
        Expect(check,"title-policy",()=>capsShared.Load(),"Catalog_Reject_LevelCapsInADocumentForBothTitles");
        // Reduced, add-ons and variants.
        Expect(check,"reduced-invalid",()=>Edit(m=>Profile(m,"OF-90",p=>Family(p,"SM",f=>f with {Missing=[]}))).Load(),"Catalog_Reject_ReducedWithoutMissingPieces (D-07)");
        Expect(check,"reduced-invalid",()=>Edit(m=>Profile(m,"OF-90",p=>Family(p,"USUM",f=>f with {Missing=["x"]}))).Load(),"Catalog_Reject_CompleteWithMissingPieces");
        Expect(check,"addon-invalid",()=>Edit(m=>Profile(m,"OF-90",p=>p with {Addons=p.Addons.Select(a=>a.Key=="inverse"?a with {Conflicts=[]}:a).ToArray()})).Load(),
            "Catalog_Reject_OneSidedAddonConflict");
        Expect(check,"addon-invalid",()=>Edit(m=>Profile(m,"OF-90",p=>Family(p,"USUM",f=>f with {Documents=f.Documents.Select(e=>e with {Addons=e.Addons.Where(a=>a.Addon!="inverse").ToArray()}).ToArray()}))).Load(),
            "Catalog_Reject_ApplicableAddonWithoutOperations");
        var notExclusive=Base().Select(s=>s.Slot=="personal-abilities"?s with {Conflicts=["personal"]}:s).ToArray();
        Expect(check,"variant-not-exclusive",()=>Replace(us,Author("OF-90","USUM",us,notExclusive)).Load(),"Catalog_Reject_VariantsWithoutConflicts (D-05)");
        Expect(check,"variant-invalid",()=>Edit(m=>Profile(m,"OF-90",p=>Family(p,"USUM",f=>f with {Documents=f.Documents.Select(e=>e with {Default=[..e.Default,e.Variants[0].Options[0].Operation]}).ToArray()}))).Load(),
            "Catalog_Reject_VariantInTheDefaultSelection");
        var dependent=Base().Select(s=>s.Slot=="inverse"?s with {DependsOn=["boss-moves"]}:s).ToArray();
        Expect(check,"selection-invalid",()=>Replace(us,Author("OF-90","USUM",us,dependent)).Load(),"Catalog_Reject_AddonWhoseDependencyIsNotSelected");
    }

    private static void SelectionRejections(Action<bool,string> check)
    {
        var catalog=Build().Load();const ulong US=0x00040000001B5000UL;
        Expect(check,"profile-unknown",()=>catalog.Select("OF-99","USUM",US,[]),"Catalog_Select_UnknownProfile");
        Expect(check,"family-unsupported",()=>catalog.Select("OF-91","USUM",US,[]),"Catalog_Select_FamilyTheProfileDoesNotCover");
        Expect(check,"addon-unknown",()=>catalog.Select("OF-90","USUM",US,["nada"]),"Catalog_Select_UnknownAddon");
        Expect(check,"addon-inapplicable",()=>catalog.Select("OF-90","SM",null,["inverse"]),"Catalog_Select_AddonThatDoesNotApplyToTheFamily");
        Expect(check,"addons-conflict",()=>catalog.Select("OF-90","USUM",US,["boss-moves","inverse"]),"Catalog_Select_ConflictingAddons");
        // A catalog without the combined variant loads (each add-on alone is valid) and refuses the combination with a reason.
        var c=Edit(m=>Profile(m,"OF-90",p=>Family(p,"USUM",f=>f with {Documents=f.Documents.Select(e=>e with {Variants=[e.Variants[0] with {Options=e.Variants[0].Options[..2]}]}).ToArray()})));
        var partial=c.Load();
        Expect(check,"variant-missing",()=>partial.Select("OF-90","USUM",US,["random-types","random-abilities"]),"Catalog_Select_CombinationWithoutItsPrecomposedVariant");
    }

    /// <summary>The folder form reads the same files, read-only: nothing in the folder changes.</summary>
    private static void Folder(Action<bool,string> check)
    {
        var c=Build();string dir=Path.Combine(Path.GetTempPath(),"DR-p22b-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllBytes(Path.Combine(dir,OfficialCatalog.ManifestFile),c.Bytes);
            foreach(var p in c.Files)File.WriteAllBytes(Path.Combine(dir,p.Key),p.Value);
            string Snapshot()=>string.Join("|",Directory.GetFiles(dir).Order().Select(f=>Path.GetFileName(f)+":"+Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))));
            string before=Snapshot();
            var catalog=OfficialCatalog.Load(dir,App);
            check(catalog.Documents.Count==c.Files.Count&&Snapshot()==before,"Catalog_Folder_LoadsWithoutWriting");
            File.Delete(Path.Combine(dir,OfficialCatalog.ManifestFile));
            Expect(check,"manifest-missing",()=>OfficialCatalog.Load(dir,App),"Catalog_Folder_MissingManifest");
        }
        finally{Directory.Delete(dir,true);}
    }
}
