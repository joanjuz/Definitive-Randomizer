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
/// Authoring tool of the official catalog (P2.2-C for OF-03, P2.2-I for OF-01, OF-02 and OF-04 to OF-08). Runner option, never part of the
/// application. Each document is built on a private copy of a clean extraction of its title: the editors apply the profile (Roadmaps P2/04 §2
/// with the adjustments of P2/08) and record the history, the profile is created from that history, and the identities are rewritten to the
/// catalog's deterministic ones (<see cref="OfficialCatalog.OperationId"/> with the slot in <c>section</c>), seeds become <c>derived</c> and the
/// policy <c>per-run</c>. Every document is read back with the strict reader, planned in each title it declares and the manifest is written.
/// Only the profiles of <see cref="Authored"/> are authored in this version (P2.2-K: OF-04 and OF-05); the documents and manifest entries of the
/// others are copied byte for byte from the repository catalog. Same extractions and configuration, same bytes. The documents carry configuration, identities, fingerprints and positions only: <see cref="ContentFindings"/>
/// reports anything that could be game data, as a failure. Extractions are only read.
/// </summary>
internal static class OfficialCatalogAuthoring
{
    internal const string Key="OF-03",Name="Definitive Progressive",CatalogVersion="2026.12-of09";
    /// <summary>Only draws the seeds of the capture; every document derives its own per run.</summary>
    private const ulong AuthorMaster=0x0F03_2026_1217UL;
    private static readonly Dictionary<string,int> On=new(){["Enable"]=1};

    // ---- curves (P2/04 §1) ----------------------------------------------------------------------------------------------

    /// <summary>
    /// A difficulty curve: the six Progressive BST rows (wild and trainers), the Move Power table of the trainer template and of the level-up
    /// caps, and the trainer scaling. <see cref="Bst"/> null keeps the editors' rows 1–3 and writes the calibrated rows 4–6 (Standard, P2.2-F).
    /// </summary>
    internal sealed record Curve(string Name,(int MinBst,int MaxBst)[]? Bst,int[] Power,int CurvePower,int PreviousGap,int LevelBoost);
    private static readonly (int MinLevel,int MaxLevel)[] BstRows=[(1,10),(11,20),(21,30),(31,40),(41,50),(51,100)];
    internal static readonly Curve Standard=new("Estándar",null,[55,65,75,85,95,110,120,140,160,250],160,2,0);
    /// <summary>P2.2-K (D-06): from level 31 every BST row is below the Standard one (P2.2-F), as it already was up to level 30.</summary>
    internal static readonly Curve Soft=new("Suave",[(180,300),(200,360),(260,430),(300,480),(340,530),(380,640)],[50,60,70,80,90,100,110,130,150,250],140,3,0);
    /// <summary>04: «libre por encima de 60 con FullRandom»; the editor has six fixed rows and the last is 51–100, so the row keeps 500–720 (P2.2-I). Row 21–30 starts lower (300–470, it was 310–480) so the step from 11–20 is softer (P2.2-K), and row 31–40 too (340–510, it was 380–550), so no step stands out (P2.3).</summary>
    internal static readonly Curve Hard=new("Exigente",[(200,340),(250,410),(300,470),(340,510),(440,610),(500,720)],[60,70,85,95,110,120,140,160,250,250],180,1,110);
    /// <summary>The Move Power table of a curve: the level ranges of the editors' default table with the curve's maximum power.</summary>
    internal static IReadOnlyList<TrainerMovePowerRange> PowerTable(Curve c)
    {
        var d=TrainerMovePowerTable.Default;
        if(d.Count!=c.Power.Length)throw new InvalidDataException("La tabla de Move Power del editor no tiene "+c.Power.Length+" tramos.");
        return ReferenceEquals(c,Standard)?d:d.Select((r,i)=>r with {MaxPower=c.Power[i]}).ToArray();
    }

    /// <summary>
    /// P2.2-F (D-06, Standard of OF-03): the Progressive BST rows 4–6 of wild encounters and trainers. Rows 1–3 keep the editors' Standard
    /// (180–320, 220–380, 280–450). Soft and Hard write their six rows (P2.2-I).
    /// </summary>
    private static readonly (int Row,int MinLevel,int MaxLevel,int MinBst,int MaxBst)[] CalibratedBst=[(3,31,40,320,500),(4,41,50,380,560),(5,51,100,420,680)];
    private static (string,int)[] BstOptions(IProjectEditor e,Curve curve)
    {
        var defaults=EditorValues.Flatten(e.RandomOptions);
        var rows=curve.Bst is null?CalibratedBst:curve.Bst.Select((b,i)=>(i,BstRows[i].MinLevel,BstRows[i].MaxLevel,b.MinBst,b.MaxBst)).ToArray();
        var values=new List<(string,int)>();
        foreach(var (row,lo,hi,min,max) in rows)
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

    // ---- profiles ---------------------------------------------------------------------------------------------------------

    internal sealed record Doc(string File,string Family,string Source,string[] Titles);
    /// <summary>A family of a profile: <c>complete</c>, or <c>reduced</c> with the pieces it lacks (D-07).</summary>
    internal sealed record FamilyStatus(string Status,string[] Missing);
    /// <summary>
    /// An official profile. <see cref="PerTitle"/>: XY and ORAS carry a title-bound piece (Persistent Items or Player Level Caps in X/Y, Rare
    /// Candy in Omega Ruby), so they get one document per title (D-03 c); otherwise one document per family built on X and Omega Ruby. USUM always
    /// has two documents and SM one. <see cref="Frozen"/>: copied from the repository catalog, never authored again.
    /// </summary>
    internal sealed record Profile(string Key,string Name,string Generator,DateTime Stamp,bool PerTitle,bool Frozen,string Summary,string[] Notes,
        IReadOnlyDictionary<string,FamilyStatus> Families,Func<string,string,IReadOnlySet<string>,IEnumerable<Step>> Steps)
    {
        /// <summary>
        /// The profile's add-ons (P2.2-J, P2/05 and P2/08). A profile with add-ons keeps the documents of the repository catalog as its
        /// default selection, byte for byte in every default operation, and adds the operations a capture with every add-on records.
        /// </summary>
        internal AddonDef[] Addons {get;init;}=[];
        /// <summary>Warnings of the default selection per family (manifest format 2).</summary>
        internal IReadOnlyDictionary<string,string[]> FamilyWarnings {get;init;}=new Dictionary<string,string[]>();
        /// <summary>The Gen6 families split per title; <see cref="PerTitle"/> means both (P2.2-J: OF-02 only XY, for the Persistent Items of «qol»).</summary>
        internal string[]? SplitFamilies {get;init;}
        /// <summary>The generator of a family without add-ons, whose published document is kept byte for byte (P2.2-J).</summary>
        internal string? KeptGenerator {get;init;}
        internal string GeneratorOf(string family)=>Addons.Length>0&&!Addons.Any(a=>a.Families.Contains(family))?KeptGenerator??Generator:Generator;
        internal Doc[] Docs
        {
            get
            {
                var split=SplitFamilies??(PerTitle?["XY","ORAS"]:[]);
                return
                [
                    ..split.Contains("XY")?new Doc[]{new(Key+".XY.X.drprofile.json","XY","X",["X"]),new(Key+".XY.Y.drprofile.json","XY","Y",["Y"])}:[new(Key+".XY.drprofile.json","XY","X",["X","Y"])],
                    ..split.Contains("ORAS")?new Doc[]{new(Key+".ORAS.OR.drprofile.json","ORAS","OR",["OR"]),new(Key+".ORAS.AS.drprofile.json","ORAS","AS",["AS"])}:[new(Key+".ORAS.drprofile.json","ORAS","OR",["OR","AS"])],
                    new(Key+".SM.drprofile.json","SM","S",["S","M"]),
                    new(Key+".USUM.US.drprofile.json","USUM","US",["US"]),new(Key+".USUM.UM.drprofile.json","USUM","UM",["UM"]),
                ];
            }
        }
    }
    private static readonly FamilyStatus Complete=new(OfficialCatalog.Complete,[]);
    private static IReadOnlyDictionary<string,FamilyStatus> AllComplete=>new Dictionary<string,FamilyStatus>{["XY"]=Complete,["ORAS"]=Complete,["SM"]=Complete,["USUM"]=Complete};
    private const string GenSix="Los entrenadores Gen6 usan la tabla instalada de entrenadores como evidencia; los movesets mejorados tienen la probabilidad fija (D-04).";
    private const string FixedSeedGen7="En Sol/Luna y Ultra Sol/Ultra Luna, {0} conservan la semilla registrada (H-01): esa parte sale igual en cada ejecución.";
    private static readonly DateTime Of03Stamp=new(2026,12,17,0,0,0,DateTimeKind.Utc),Of05Stamp=new(2026,12,19,0,0,0,DateTimeKind.Utc),Of06Stamp=new(2026,12,20,0,0,0,DateTimeKind.Utc),Of08Stamp=new(2026,12,21,0,0,0,DateTimeKind.Utc);
    private const string Of05="2026.12-of05",Of06="2026.12-of06";
    /// <summary>The application version the documents kept from earlier catalogs name as their minimum (P2.3): their bytes do not change with the application.</summary>
    private const string KeptMinApp="1.1.0-preview.4";
    internal static string MinApp(Profile p)=>Authored.ContainsKey(p.Key)?OfficialCatalog.CurrentAppVersion:KeptMinApp;
    /// <summary>The profiles this version authors, with the operations whose configuration may change; every other profile is copied from the repository catalog.</summary>
    internal static readonly IReadOnlyDictionary<string,string[]> Authored=new Dictionary<string,string[]>
    {
        // P2.4: every profile gains the «inverse» add-on; OF-03 retimes its USUM caps add-on; FormBST in Gen7 progressive wild encounters.
        ["OF-01"]=[],["OF-02"]=[],["OF-03"]=["patch.player-level-caps","encounters.randomize"],["OF-04"]=["encounters.randomize"],["OF-05"]=["encounters.randomize"],
        ["OF-06"]=["encounters.randomize"],["OF-07"]=[],["OF-08"]=[],["OF-09"]=[],["OF-10"]=[],
    };
    /// <summary>P2.4: profiles whose default selection changes in a family (FormBST in Gen7 progressive wild encounters): captured again, not kept.</summary>
    internal static bool FreshDefault(string key,string family)=>key is "OF-03" or "OF-04" or "OF-05" or "OF-06"&&family is "SM" or "USUM";
    /// <summary>An add-on of the manifest (<see cref="OfficialAddon"/>).</summary>
    internal sealed record AddonDef(string Key,string Name,string[] Families,string[] Conflicts,string[] Warnings);
    private static readonly string[] AllFamilies=["XY","ORAS","SM","USUM"];
    private const string H01Gen7="En Sol/Luna y Ultra Sol/Ultra Luna, {0} conservan la semilla registrada (H-01): esa parte sale igual en cada ejecución.";
    private static Dictionary<string,string[]> Gen7Warning(string sm,string usum)=>new(){["SM"]=[string.Format(H01Gen7.Replace("Sol/Luna y Ultra Sol/Ultra Luna","Sol y Luna"),sm)],["USUM"]=[string.Format(H01Gen7.Replace("Sol/Luna y Ultra Sol/Ultra Luna","Ultra Sol y Ultra Luna"),usum)]};
    /// <summary>Shiny Boost (P2/05): four rerolls, about five times the original rate.</summary>
    private const int ShinyRerolls=4;

    /// <summary>
    /// What OF-04 and OF-05 change in OF-03 (P2/04 §2 with the adjustments of P2/08). <see cref="ScaledCaps"/> (P2.2-K): the player's caps are the
    /// aces the trainer engine gives each boss with the profile's options (level boost included), not those of the clean game.
    /// </summary>
    internal sealed record ProgressiveSettings(Curve Curve,bool PlayerCaps,bool CatchZones,BatchSettings Personal,bool SixPokemon,(bool,bool,bool) Strong,
        (bool,bool,bool) Better,(bool,bool,bool) Smart,int ItemQuality,int FullyEvolvedLevel,bool BanCapsule,bool MaxDifficulty=false,bool ScaledCaps=false);
    private static readonly ProgressiveSettings Of03=new(Standard,false,false,new(){QuickHatch=true},true,(false,true,true),(false,true,true),(false,true,true),1,45,false);
    private static readonly ProgressiveSettings Of04=Of03 with {Curve=Soft,PlayerCaps=true,CatchZones=true,Personal=new(){QuickHatch=true,ScaleExperience=true,ExperiencePercent=150},
        SixPokemon=false,Better=Bosses,Smart=Bosses};
    private static readonly ProgressiveSettings Of05Settings=Of04 with {Curve=Hard,Personal=new(){QuickHatch=true},SixPokemon=true,Strong=Everyone,Better=Everyone,Smart=Everyone,ItemQuality=2,
        FullyEvolvedLevel=35,BanCapsule=true,MaxDifficulty=true,ScaledCaps=true};

    internal static readonly Profile[] Profiles=
    [
        new("OF-01","Vanilla Plus",Of06,Of05Stamp,true,false,
            "La aventura original con mejoras de calidad de vida, sin evolución por intercambio, eclosión rápida y movimientos mejorados para los jefes. No cambia ninguna especie.",
            [GenSix],
            new Dictionary<string,FamilyStatus>{["XY"]=Complete,["ORAS"]=Complete,["USUM"]=Complete,
                ["SM"]=new(OfficialCatalog.Reduced,["Objetos persistentes (Persistent Items)","Caramelo Raro reutilizable","Intercambios que aceptan cualquier Pokémon"])},
            Inv(VanillaPlus)){Addons=
            [
                new("catch-zones","Catch Zones",["XY","ORAS"],[],[]),
                new("shiny-boost","Shiny Boost",AllFamilies,[],["Shiny Rate con "+ShinyRerolls+" intentos: unas cinco veces la probabilidad original de encontrar un Pokémon variocolor."]),
                InverseAddon,
            ]},
        new("OF-02","Classic Randomizer",Of06,Of05Stamp,false,false,
            "Randomizer clásico: salvajes, estáticos, intercambios y entrenadores con especies aleatorias de BST similar, MT y tutores aleatorios, objetos de campo y Pickup. Sin progresión ni mejoras de calidad de vida.",
            [string.Format(FixedSeedGen7,"las MT y los tutores")],AllComplete,Inv((f,t,a)=>Classic(f,t,metronome:false,a))){Generator=Of06,KeptGenerator=Of05,SplitFamilies=["XY"],Addons=
            [
                // ORAS: Alpha Sapphire's B-QOL is only the open trades, which OF-02 randomizes; Rare Candy alone would split ORAS per title for Omega Ruby.
                new("qol","Calidad de vida",["XY","SM","USUM"],[],["Añade los parches de calidad de vida de la familia (los de Definitive Progressive, sin intercambios abiertos)."]),
                InverseAddon,
            ],FamilyWarnings=Gen7Warning("las MT","las MT y los tutores")},
        new(Key,Name,Of06,Of03Stamp,true,true,"",[],AllComplete,Inv((f,t,a)=>Progressive(f,t,Of03,a))){KeptGenerator="2026.12-of04",Addons=
            [
                // USUM: both change CRO whose hashes static.crr keeps in one table; since P2.4 the pair is composed with precomposed variants.
                new("player-level-caps","Player Level Caps",["XY","USUM"],[],["Límites de nivel del jugador iguales a los topes de los entrenadores del juego limpio; en X/Y dependen de las medallas."]),
                new("gen7-machines-shops","MT, tutores y tiendas aleatorios",["SM","USUM"],[],
                    ["Las MT, los tutores de Ultra Sol/Ultra Luna y las tiendas conservan la semilla registrada (H-01): esa parte sale igual en cada ejecución."]),
                InverseAddon,
            ]},
        new("OF-04","Progressive Nuzlocke",CatalogVersion,Of08Stamp,true,false,
            "Definitive Progressive para Nuzlocke (curva Suave): límites de nivel del jugador sincronizados con los entrenadores donde existen, experiencia al 150 %, Catch Zones en Gen6 y movimientos y objetos de entrenador mejorados solo en los jefes.",
            [GenSix],
            new Dictionary<string,FamilyStatus>{["XY"]=Complete,["USUM"]=Complete,["ORAS"]=new(OfficialCatalog.Reduced,["Player Level Caps"]),
                ["SM"]=new(OfficialCatalog.Reduced,["Player Level Caps","Objetos persistentes (Persistent Items)","Caramelo Raro reutilizable"])},
            Inv((f,t,a)=>Progressive(f,t,Of04,a))){Addons=[InverseAddon]},
        new("OF-05","Hardcore Nuzlocke",CatalogVersion,Of08Stamp,true,false,
            "Definitive Progressive para Nuzlocke exigente (curva Exigente): entrenadores con IV máximos, IA máxima, seis Pokémon, movimientos, objetos y estadísticas mejorados en todas las categorías, límites de nivel iguales a los de los entrenadores donde existen y sin Cápsula Habilidad en las tiendas Gen6.",
            [GenSix],
            new Dictionary<string,FamilyStatus>{["XY"]=Complete,["USUM"]=Complete,["ORAS"]=new(OfficialCatalog.Reduced,["Player Level Caps"]),
                ["SM"]=new(OfficialCatalog.Reduced,["Player Level Caps","Objetos persistentes (Persistent Items)","Caramelo Raro reutilizable"])},
            Inv((f,t,a)=>Progressive(f,t,Of05Settings,a))){Addons=[InverseAddon]},
        new("OF-06","Competitive Challenge",Of06,Of05Stamp,true,false,
            "Entrenadores con sus especies originales y movimientos, objetos y estadísticas de nivel competitivo en todas las categorías, IV e IA máximos y seis Pokémon; salvajes progresivos (curva Estándar) y mejoras de calidad de vida. En Gen6 las tiendas venden Caramelos Raros y plumas EV.",
            [GenSix],AllComplete,Inv(Competitive)){Generator=Of06,Addons=
            [
                new("random-species","Especies aleatorias (Competitive Random)",AllFamilies,[],["Los entrenadores pasan a tener especies aleatorias de BST similar, sin legendarios, con los mismos movimientos, objetos y estadísticas de nivel competitivo."]),
                InverseAddon,
            ]},
        new("OF-07","Chaos Randomizer",Of05,Of05Stamp,false,false,
            "Todo aleatorio: tipos y categorías de movimientos, estadísticas, tipos, habilidades y compatibilidades de los Pokémon, evoluciones, movimientos por nivel y huevo, MT y tutores, salvajes, estáticos, intercambios, entrenadores, tiendas, objetos de campo y Pickup. Conserva las protecciones técnicas.",
            [string.Format(FixedSeedGen7,"las MT, los tutores de Ultra Sol/Ultra Luna y las tiendas")],AllComplete,Inv((f,t,_)=>Chaos(f,t))){Generator=Of05,Addons=[InverseAddon],FamilyWarnings=Gen7Warning("las MT y las tiendas","las MT, los tutores y las tiendas")},
        new("OF-08","Metronome Challenge",Of05,Of05Stamp,false,false,
            "Todos los movimientos son Metrónomo (los demás quedan sin PP) sobre especies aleatorias de BST similar en salvajes, estáticos, intercambios y entrenadores.",
            [],AllComplete,Inv((f,t,a)=>Classic(f,t,metronome:true,a))){Generator=Of05,Addons=[InverseAddon]},
        // P2.4: the inverse profiles (D-08, D-09 A): OF-01 and OF-07 with the inverse type chart as their last operation.
        new("OF-09","Inverse Vanilla",CatalogVersion,Of09Stamp,true,false,
            "Vanilla Plus con combates inversos: la tabla de tipos se invierte (las inmunidades y resistencias pasan a ser superefectivas y lo superefectivo pasa a ser poco eficaz).",
            [GenSix,InverseNote],
            new Dictionary<string,FamilyStatus>{["XY"]=Complete,["ORAS"]=Complete,["USUM"]=Complete,
                ["SM"]=new(OfficialCatalog.Reduced,["Objetos persistentes (Persistent Items)","Caramelo Raro reutilizable","Intercambios que aceptan cualquier Pokémon"])},
            (f,t,a)=>VanillaPlus(f,t,a).Append(InverseTypes)),
        new("OF-10","Inverse Chaos",CatalogVersion,Of09Stamp,false,false,
            "Chaos Randomizer con combates inversos: todo aleatorio y la tabla de tipos invertida.",
            [string.Format(FixedSeedGen7,"las MT, los tutores de Ultra Sol/Ultra Luna y las tiendas")],AllComplete,(f,t,_)=>Chaos(f,t).Append(InverseTypes)){FamilyWarnings=Gen7Warning("las MT y las tiendas","las MT, los tutores y las tiendas")},
    ];
    internal static Profile Of03Profile=>Profiles.Single(p=>p.Key==Key);
    private static readonly IReadOnlySet<string> Empty=new HashSet<string>(StringComparer.Ordinal);
    /// <summary>The documents of OF-03 (D-03 c): US and UM; X and Y (Persistent Items); Omega Ruby with Rare Candy and Alpha Sapphire without; one SM document built on Sun.</summary>
    internal static Doc[] Docs=>Of03Profile.Docs;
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

    /// <summary>One editor action. <see cref="Check"/>, when present, runs on the project right after the action (D-10).</summary>
    internal sealed record Step(string Slot,string Type,Func<GameProjectSession,RngContext,Task> Apply)
    {
        internal Func<GameProjectSession,Action<bool,string>,Action<string>,string,Task>? Check {get;init;}
        /// <summary>The add-on this step belongs to (P2.2-J); null for the default selection.</summary>
        internal string? Addon {get;init;}
        /// <summary>A precomposed variant (D-05): the slot of the default operation it replaces when its add-on is chosen.</summary>
        internal string? VariantOf {get;init;}
    }
    private static Step Of(string addon,Step step)=>step with {Addon=addon};
    // ---- inverse battles (P2.4: D-08, D-09 A, D-13) --------------------------------------------------------------------------
    internal const string InverseKey="inverse";
    private const string InverseNote="Los movimientos y objetos «inteligentes» de los entrenadores se eligen con la tabla de tipos normal (H-03): con la inversa no optimizan.";
    private static readonly DateTime Of09Stamp=new(2026,12,22,0,0,0,DateTimeKind.Utc);
    private static AddonDef InverseAddon=>new(InverseKey,"Combates inversos",AllFamilies,[],
        ["Invierte la tabla de tipos: inmunidades y resistencias pasan a ser superefectivas, y lo superefectivo, poco eficaz. "+InverseNote]);
    /// <summary>
    /// The inverse type chart as the last operation: no generator reads the chart (P2/06 §4), so its place does not change any result, and
    /// nothing after it records the bytes it changes. In Gen6 the editor repairs DllBattle.cro and its static.crr entry.
    /// </summary>
    private static Step InverseTypes=>new("inverse-types","record.edit",(s,_)=>
    {
        var chart=new GameTypeChartService(s);var preview=chart.Preview(GameTypeChartService.Inverse(chart.Read()),repairCro:true);
        if(preview.Changes.Count>0)chart.Apply(preview.File,preview.Changes);return Task.CompletedTask;
    });
    /// <summary>The steps of a profile with «inverse» as an add-on after the rest when it is chosen.</summary>
    private static Func<string,string,IReadOnlySet<string>,IEnumerable<Step>> Inv(Func<string,string,IReadOnlySet<string>,IEnumerable<Step>> steps)=>
        (f,t,a)=>a.Contains(InverseKey)?steps(f,t,a).Append(Of(InverseKey,InverseTypes)):steps(f,t,a);
    private static Step CatchZones=>new("catch-zones","patch.catch-zones",(s,_)=>{var e=new GameCatchZoneService(s);e.Apply(e.Preview());return Task.CompletedTask;});
    private static Step ShinyBoost=>new("shiny-boost","patch.shiny-rate",(s,_)=>{var e=new GameShinyRateService(s);var p=e.Preview(ShinyRerolls,false);e.Apply(p.File,p.Changes,false);return Task.CompletedTask;});

    private static Dictionary<string,int> Set(IProjectEditor e,params (string Key,int Value)[] values)=>Set(e.RandomOptions,values);
    private static Dictionary<string,int> Set(IReadOnlyList<EditorGroup> groups,params (string Key,int Value)[] values)
    {
        var options=EditorValues.Flatten(groups);
        foreach(var (k,v) in values){if(!options.ContainsKey(k))throw new InvalidDataException("El editor no tiene la opción "+k+".");options[k]=v;}
        return options;
    }

    // ---- shared blocks ----------------------------------------------------------------------------------------------------

    /// <summary>B-QOL of the family, without Player Level Caps (H-02: title-bound pieces only in their title's document).</summary>
    private static IEnumerable<Step> Qol(string family,string title)
    {
        bool gen6=family is "XY" or "ORAS",usum=family=="USUM";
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
    }
    private static Step RemoveTrade=>new("remove-trade","evolutions.remove-trade",(s,_)=>{var e=new GameEvolutionService(s);e.Apply(e.Preview(Set(e,("Operation",3)),All(e),null));return Task.CompletedTask;});
    private static Step Personal(BatchSettings settings)=>
        new("quick-hatch","personal.modify",(s,_)=>{s.ApplyPersonalPreview(s.PreviewPersonal(BatchAction.PersonalModify,settings,s.Entries.Select(e=>e.Index).ToArray()));return Task.CompletedTask;});
    /// <summary>Progressive wild encounters (OF-03, OF-06): Progressive BST of the curve, no legendaries, distinct species per row.</summary>
    private static Step ProgressiveWild(bool gen6,Curve curve)=>new("wild","encounters.randomize",(s,r)=>
    {
        var e=new GameEncounterService(s);
        var o=Set(e,[("Progressive",1),("Legends",0),("Events",0),("UniquePerTable",1),("RelaxBST",1),("ModifyLevel",1),("LevelScale",100),..BstOptions(e,curve)]);
        // P2.4: in Gen7 the drawn form also keeps to the range (Rotom's appliances, Floette's form 5 above it).
        if(!gen6){o["PreservePlaceholders"]=1;o["FormBST"]=1;}
        e.Apply(e.PreviewSeeded(o,All(e),r));return Task.CompletedTask;
    });
    /// <summary>The trainer randomizer with its Gen6 or Gen7 option names; <paramref name="template"/> edits the trainer template before the preview.</summary>
    private static Step Trainers(string family,IEnumerable<(string,int)> options,Action<GameTrainerService>? template=null)=>new("trainers","trainers.randomize",(s,r)=>
    {
        var t=new GameTrainerService(s);
        var values=Set(t,[..options]);
        template?.Invoke(t);
        t.Apply(t.Preview(values,All(t),r));return Task.CompletedTask;
    });
    /// <summary>Trainer quality options by category: strong stat, better movesets (with TMs) and Smart Items.</summary>
    private static IEnumerable<(string,int)> Quality(bool gen6,(bool Normal,bool Important,bool Boss) strong,(bool Normal,bool Important,bool Boss) better,(bool Normal,bool Important,bool Boss) smart,int itemQuality)
    {
        static int B(bool b)=>b?1:0;
        bool anyStrong=strong.Normal||strong.Important||strong.Boss,anyBetter=better.Normal||better.Important||better.Boss,anySmart=smart.Normal||smart.Important||smart.Boss;
        if(gen6)return [("GlobalMoves.StrongStat",B(anyStrong)),("GlobalMoves.StrongNormal",B(strong.Normal)),("GlobalMoves.StrongImportant",B(strong.Important)),("GlobalMoves.StrongBoss",B(strong.Boss)),
            ("CHK_BetterMovesets",B(anyBetter)),("GlobalMoves.BetterNormal",B(better.Normal)),("GlobalMoves.BetterImportant",B(better.Important)),("GlobalMoves.BetterBoss",B(better.Boss)),
            ("GlobalMoves.IncludeTMs",B(anyBetter)),("GlobalMoves.BetterChance",100),
            ("GlobalItems.Smart",B(anySmart)),("GlobalItems.Normal",B(smart.Normal)),("GlobalItems.Important",B(smart.Important)),("GlobalItems.Boss",B(smart.Boss)),
            ("GlobalItems.QualityNormal",itemQuality),("GlobalItems.QualityImportant",itemQuality),("GlobalItems.QualityBoss",itemQuality)];
        return [("CHK_StrongStat",B(anyStrong)),("CHK_StrongStatNormalTrainers",B(strong.Normal)),("CHK_StrongStatImportantTrainers",B(strong.Important)),("CHK_StrongStatBosses",B(strong.Boss)),
            ("CHK_BetterMovesets",B(anyBetter)),("CHK_BetterMovesetsNormalTrainers",B(better.Normal)),("CHK_BetterMovesetsImportantTrainers",B(better.Important)),("CHK_BetterMovesetsBosses",B(better.Boss)),
            ("CHK_BetterMovesetsIncludeTMs",B(anyBetter)),
            ("CHK_SmartHeldItems",B(anySmart)),("CHK_SmartItemsNormalTrainers",B(smart.Normal)),("CHK_SmartItemsImportantTrainers",B(smart.Important)),("CHK_SmartItemsBosses",B(smart.Boss)),
            ("CB_SmartHeldItemModeNormal",itemQuality),("CB_SmartHeldItemModeImportant",itemQuality),("CB_SmartHeldItemModeBoss",itemQuality)];
    }
    /// <summary>No progression in the trainer randomizer: no Progressive BST, Level Caps or Move Power.</summary>
    private static readonly (string,int)[] NoProgression=[("CHK_ProgressiveBST",0),("CHK_LevelCaps",0),("GlobalMoves.MovePower",0)];
    /// <summary>B-PROT of the trainer randomizer.</summary>
    private static readonly (string,int)[] TrainerProtection=[("CHK_NoFixedDamage",1),("CHK_E",0)];
    private static readonly (bool,bool,bool) None=(false,false,false),Bosses=(false,false,true),Everyone=(true,true,true);
    private static (string,int) Ai(bool gen6,bool on)=>(gen6?"CHK_MaxDiffAI":"CHK_MaxAI",on?1:0);
    /// <summary>
    /// Original species (D-10, P2.2-I): Gen6 «Megaevoluciones de historia» (on by default) gives eleven X/Y and twenty-one ORAS story trainers
    /// a Mega Evolution, which changes the form; off when the species are kept. Gen7 has no such switch.
    /// </summary>
    private static (string,int)[] KeepSpecies(bool gen6)=>gen6?[("CHK_RandomPKM",0),("CHK_StoryMEvos",0)]:[("CHK_RandomPKM",0)];

    /// <summary>
    /// D-10 in real data: with <c>CHK_RandomPKM=0</c> the trainers keep species, form and level in every original slot, and Better Movesets
    /// changes moves. Compared on the project before and after the trainer step.
    /// </summary>
    private static Step WithSpeciesKept(Step step)
    {
        Dictionary<int,int[][]>? before=null;
        return step with
        {
            Apply=async (s,r)=>{before=Teams(s);await step.Apply(s,r);},
            Check=(s,check,note,label)=>
            {
                var after=Teams(s);int slots=0,kept=0,moved=0,trimmed=0;
                foreach(var (id,team) in before!)
                    for(int i=0;i<team.Length;i++)
                    {
                        // The USUM engine always keeps one Pokémon in Hau's first battles (trainers 9–11 and 491–493), whatever the options.
                        if(i>=after[id].Length&&s.GameConfiguration.USUM&&id is 9 or 10 or 11 or 491 or 492 or 493){trimmed++;continue;}
                        slots++;var a=after[id];
                        if(i<a.Length&&a[i][0]==team[i][0]&&a[i][1]==team[i][1]&&a[i][2]==team[i][2])kept++;
                        if(i<a.Length&&!a[i][3..].SequenceEqual(team[i][3..]))moved++;
                    }
                note(label+": D-10 especies conservadas "+kept+"/"+slots+" ranuras originales; movimientos cambiados en "+moved+
                    (trimmed>0?"; "+trimmed+" ranuras del primer combate de Hau recortadas por el motor (regla fija de USUM)":"")+".");
                foreach(var (id,team) in before!)
                    for(int i=0;i<team.Length;i++)
                        if(i>=after[id].Length||!after[id][i][..3].SequenceEqual(team[i][..3]))
                            note(label+": D-10 entrenador "+id+" ranura "+i+": especie/forma/nivel "+string.Join("/",team[i][..3])+" → "+(i<after[id].Length?string.Join("/",after[id][i][..3]):"ausente")+".");
                check(slots>0&&kept==slots&&moved>0,label+": D-10 CHK_RandomPKM=0 keeps species, form and level in every original slot and Better Movesets changes moves ("+kept+"/"+slots+", "+moved+" changed)");
                return Task.CompletedTask;
            },
        };
    }
    /// <summary>Species, form, level and the four moves of every slot of every trainer.</summary>
    private static Dictionary<int,int[][]> Teams(GameProjectSession s)
    {
        var t=new GameTrainerService(s);var teams=new Dictionary<int,int[][]>();
        foreach(var entry in t.Entries)
        {
            var f=t.Read(entry.Id).SelectMany(g=>g.Fields).GroupBy(x=>x.Key).ToDictionary(g=>g.Key,g=>g.First().Value);
            teams[entry.Id]=Enumerable.Range(0,f["Count"]).Select(i=>new[]{f[$"P{i}.Species"],f[$"P{i}.Form"],f[$"P{i}.Level"],f[$"P{i}.Move0"],f[$"P{i}.Move1"],f[$"P{i}.Move2"],f[$"P{i}.Move3"]}).ToArray();
        }
        return teams;
    }

    private static Step Pickup(bool mints)=>new("pickup","pickup.randomize",(s,r)=>{var e=new GamePickupService(s){MintInclusion=mints};e.Apply(e.Preview(e.Randomize(e.Read(),r)));return Task.CompletedTask;});
    /// <summary>B-PROT field items over the whole scope (OF-02, OF-07).</summary>
    private static Step FieldItems(bool gen6)=>new("field-items","field-items.randomize",(s,r)=>
    {
        if(gen6){var e=new GameFieldItems6Service(s);e.Apply(e.Preview(Set(e,("ExcludeKey",1),("ExcludeMachines",1),("Safe",1)),All(e),r));}
        else{var e=new GameFieldItemsService(s);e.Apply(e.Preview(Set(e,("ExcludeKey",1),("ExcludeMachines",1)),All(e),r));}
        return Task.CompletedTask;
    });
    /// <summary>TMs (and ORAS/USUM tutors) with a new seed in Gen6 and the Gen7 drafts that keep their recorded seed (H-01).</summary>
    private static IEnumerable<Step> MachinesAndTutors(string family,bool compatibility)
    {
        bool gen6=family is "XY" or "ORAS";
        if(gen6)yield return new("machines","machines.randomize",(s,r)=>{var e=new GameMachine6Service(s);e.Apply(e.Preview(Set(e,("Tms",1),("Hms",0),("Field",0)),All(e),r));return Task.CompletedTask;});
        else yield return new("machines","machines.randomize",(s,r)=>{var e=new GameMachineTutorService(s);e.RandomizeMachines(r);e.SaveMachines();return Task.CompletedTask;});
        if(compatibility)yield return new("machine-compatibility","machines.compatibility",(s,_)=>{var e=new GameTmCompatibilityService(s);e.Apply(e.Preview(sanity:true,follow:true));return Task.CompletedTask;});
        if(family=="ORAS")
        {
            yield return new("tutors","tutors.randomize",(s,r)=>{var e=new GameTutor6Service(s);e.Apply(e.Preview(Set(e,("Moves",1),("Hms",0)),All(e),r));return Task.CompletedTask;});
            if(compatibility)yield return new("tutor-compatibility","tutors.compatibility",(s,_)=>{var e=new GameTutor6CompatibilityService(s);e.Apply(e.Preview(sanity:true,follow:true));return Task.CompletedTask;});
        }
        if(family=="USUM")yield return new("tutors","tutors.randomize",(s,r)=>{var e=new GameMachineTutorService(s);e.RandomizeTutorMoves(r);e.ApplyTutorEdits(e.PreviewTutorEdits());return Task.CompletedTask;});
    }

    // ---- OF-03, OF-04 and OF-05 -----------------------------------------------------------------------------------------

    /// <summary>OF-03 and its Nuzlocke variants in canonical order (P2/07 §1): native patches, Personal, evolutions, learnsets, TMs and tutors, encounters, trainers, items.</summary>
    internal static IEnumerable<Step> Progressive(string family,string title,ProgressiveSettings p,IReadOnlySet<string> addons)
    {
        bool caps=p.PlayerCaps||addons.Contains("player-level-caps"),gen7Extras=family is "SM" or "USUM"&&addons.Contains("gen7-machines-shops");
        Step Caps(Step step)=>p.PlayerCaps?step:Of("player-level-caps",step);
        bool gen6=family is "XY" or "ORAS",usum=family=="USUM";
        // 1. B-QOL of the family.
        foreach(var step in Qol(family,title))yield return step;
        // Player Level Caps in B-QOL, before anything random (07): synchronized with the caps the trainer engine will use, read from the clean
        // game (X/Y: the ten milestones; USUM: the researched checkpoints). After the trainers, its X/Y CRR precondition would record the CROs
        // of the random gifts and statics, and a new seed would break it (real pass of P2.2-I).
        if(caps&&family=="XY")
            yield return Caps(new("player-level-caps","patch.player-level-caps",(s,_)=>
            {
                var e=new GameXYPlayerCapsService(s);
                var rules=p.ScaledCaps?BossAces(s,family,p).Select(x=>(Id:x.Key,CapUse:true,Cap:x.Value,Ace:x.Value)):new GameTrainerService(s).GetRuleRows().Select(x=>(x.Id,x.CapUse,x.Cap,x.Ace));
                e.Apply(e.Preview(GameXYPlayerCapsService.FromTrainerRules(GameXYPlayerCapsService.OriginalAces,rules,out int _)));return Task.CompletedTask;
            }));
        if(caps&&usum)
            yield return Caps(new("player-level-caps","patch.player-level-caps",(s,_)=>
            {
                var e=new GamePlayerLevelCapService(s);
                // OF-05: the aces of the engine; OF-04 (P2.3): those of the clean game; the add-on of OF-03 (P2.4): the levels of
                // the trainer rules (cap, or ace without one). All three with the trials held below the next boss.
                var table=p.ScaledCaps?BossTable(e.StartingTable(),BossAces(s,family,p)):p.PlayerCaps?BossTable(e.StartingTable(),CapTrainers(family).ToDictionary(id=>id,id=>TrainerAce(s,id))):
                    BossTable(e.StartingTable(),new GameTrainerService(s).GetRuleRows().Where(x=>x.CapUse).ToDictionary(x=>x.Id,x=>x.Cap>0?x.Cap:x.Ace));
                e.Apply(e.Preview(table));return Task.CompletedTask;
            }));
        if(p.CatchZones&&gen6)yield return new("catch-zones","patch.catch-zones",(s,_)=>{var e=new GameCatchZoneService(s);e.Apply(e.Preview());return Task.CompletedTask;});
        // 4. Personal.
        yield return Personal(p.Personal);
        // 5. Evolutions.
        yield return RemoveTrade;
        // 6. Learnsets, capped with the Move Power table of the curve.
        yield return new("level-up","level-up-moves.randomize",(s,r)=>
        {
            var l=new GameLevelUpService(s);
            l.ApplyRandomization(l.PrepareSeededRandomization(new LevelUpRandomSettings(AllowHms:false,BiasByType:true,StabPercent:50,Expand:false,ExpandTo:12,
                StartWithFour:true,Spread:true,SpreadTo:60,ExcludeFixedDamage:true,ScalePowerByLevel:true){PowerCaps=PowerTable(p.Curve)},r));
            return Task.CompletedTask;
        });
        yield return new("egg-moves","egg-moves.randomize",(s,r)=>
        {
            var e=new GameEggMoveService(s);var o=gen6?Set(e,("Expand",0),("STAB",1),("STABPercent",50),("Hms",0)):Set(e,("Expand",0),("STAB",1),("STABPercent",50));
            e.Apply(e.Preview(o,All(e),r));return Task.CompletedTask;
        });
        // 7. TMs and tutors (Gen6 only: Gen7 drafts keep their recorded seed, H-01).
        if(gen6)foreach(var step in MachinesAndTutors(family,compatibility:true))yield return step;
        // «MT, tutores y tiendas aleatorios» (P2.2-J, P2/04 OF-03): the Gen7 drafts that keep their recorded seed (H-01), as an add-on.
        else if(gen7Extras)foreach(var step in MachinesAndTutors(family,compatibility:true))yield return Of("gen7-machines-shops",step);
        // 8. Encounters.
        yield return ProgressiveWild(gen6,p.Curve);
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
            // P2.2-F: cap = ace of the next boss − 1. Only Ribombee (static 162) is above it, below Hapu; Ultra Necrozma (160) has no rule.
            yield return new("totem-level-caps","statics.totem-level-caps",(s,r)=>
            {
                var e=new GameStaticEncounterService(s);var rows=e.TotemRules().ToArray();
                int hapu=TrainerAce(s,497);
                foreach(var row in rows){row.Use=row.Id==162&&row.CurrentLevel>=hapu;row.LevelCap=row.Use?hapu-1:0;}
                if(!rows.Any(x=>x.Use))throw new InvalidDataException("Ribombee ya está por debajo de Hapu: los topes no cambian nada.");
                e.Apply(e.PreviewTotemRules(rows,false));return Task.CompletedTask;
            });
        }
        // 9. Trainers: Progressive BST, scaling and Move Power of the curve, fully evolved from a level, strong stats, better movesets and Smart Items by category.
        if(OperatingSystem.IsWindows())
        {
            var trainers=new Step("trainers","trainers.randomize",(s,r)=>
            {
                var t=new GameTrainerService(s);t.Apply(ProgressiveTrainers(t,family,p,r));return Task.CompletedTask;
            });
            yield return p.ScaledCaps&&caps&&family is "XY" or "USUM"?trainers with {Check=CapsFollowBosses}:trainers;
        }
        // 10. Items.
        if(gen6)
            yield return new("shops","shops.randomize",(s,r)=>
            {
                var e=new GameMart6Service(s);
                var o=p.BanCapsule?Set(e,("Operation",0),("UseChecks",1),("Randomize",1),("SpecialOnly",1),("KeepX",1),("BanCapsule",1)):Set(e,("Operation",0),("UseChecks",0),("SpecialOnly",1),("KeepX",1));
                e.Apply(e.Preview(o,All(e),r));return Task.CompletedTask;
            });
        if(gen7Extras)
            yield return Of("gen7-machines-shops",new("shops","shops.randomize",(s,r)=>
            {
                var e=new GameMartService(s);e.Apply(NativeGen7MartBridge.Prepare(e,new Gen7MartState(RandomRegular:true,SpecialsOnly:true),r));return Task.CompletedTask;
            }));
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
        yield return Pickup(usum);
    }

    /// <summary>The trainer proposal of a progressive profile: OF-03 exactly as authored in P2.2-C/F, the others with their curve and categories.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static EditorProposal ProgressiveTrainers(GameTrainerService t,string family,ProgressiveSettings p,RngContext r)
    {
        bool gen6=family is "XY" or "ORAS";
        var c=p.Curve;
        var common=new List<(string,int)>{("CHK_RandomPKM",1),("CHK_ProgressiveBST",1),("CHK_LevelCaps",1),("GlobalCaps.ApplyPrevious",1),("GlobalCaps.PreviousGap",c.PreviousGap),
            ("GlobalMoves.MovePower",1),("GlobalMoves.MovePowerGuarantee",1),("CB_Moves",2),("CHK_ForceFullyEvolved",1),("NUD_ForceFullyEvolved",p.FullyEvolvedLevel),("CHK_6PKM",p.SixPokemon?1:0),
            ("CHK_NoFixedDamage",1),("CHK_E",0),("CHK_L",0)};
        if(family!="USUM")common.Add(("GlobalCaps.Story",1));
        // The chronology these profiles were calibrated with.
        common.Add(("GlobalCaps.StoryVersion",family=="XY"?2:1));
        if(family=="XY")common.AddRange([("GlobalCaps.CurvePower",c.CurvePower)]);
        if(ReferenceEquals(p,Of03))
        {
            // OF-03 exactly as authored in P2.2-C/F (frozen in the catalog).
            if(gen6)common.AddRange([("GlobalMoves.StrongStat",1),("GlobalMoves.StrongNormal",0),("GlobalMoves.StrongImportant",1),("GlobalMoves.StrongBoss",1),
                ("CHK_BetterMovesets",1),("GlobalMoves.BetterNormal",0),("GlobalMoves.BetterImportant",1),("GlobalMoves.BetterBoss",1),("GlobalMoves.IncludeTMs",1),
                ("GlobalMoves.BetterChance",100),("GlobalItems.Smart",1),("GlobalItems.Normal",0),("GlobalItems.Important",1),("GlobalItems.Boss",1)]);
            else common.AddRange([("CHK_StrongStat",1),("CHK_StrongStatNormalTrainers",0),("CHK_StrongStatImportantTrainers",1),("CHK_StrongStatBosses",1),
                ("CHK_BetterMovesets",1),("CHK_BetterMovesetsNormalTrainers",0),("CHK_BetterMovesetsImportantTrainers",1),("CHK_BetterMovesetsBosses",1),("CHK_BetterMovesetsIncludeTMs",1),
                ("CHK_SmartHeldItems",1),("CHK_SmartItemsNormalTrainers",0),("CHK_SmartItemsImportantTrainers",1),("CHK_SmartItemsBosses",1)]);
        }
        else
        {
            common.AddRange(Quality(gen6,p.Strong,p.Better,p.Smart,p.ItemQuality));
            if(p.MaxDifficulty)common.AddRange([("CHK_MaxDiffPKM",1),Ai(gen6,true)]);
            if(c.LevelBoost>0)common.AddRange([("CHK_Level",1),(gen6?"NUD_Level":"NUD_LevelBoost",c.LevelBoost)]);
        }
        var options=Set(t,[..common,..BstOptions(t,c)]);
        if(!ReferenceEquals(c,Standard))t.SetMovePowerRanges(PowerTable(c));
        if(!gen6)
        {
            // P2.2-F: Gen7 story guard (template LevelCaps.StoryGuard).
            var template=JsonNode.Parse(t.CaptureOptions(options))!;template["LevelCaps"]!["StoryGuard"]=true;t.RestoreOptions(template.ToJsonString());
        }
        return t.Preview(options,All(t),r);
    }

    // ---- player caps of OF-05 (P2.2-K) ------------------------------------------------------------------------------------

    /// <summary>The trainers the player's caps follow: the ten X/Y milestones or the proven USUM checkpoints.</summary>
    private static int[] CapTrainers(string family)=>family=="XY"?[..GameXYPlayerCapsService.Milestones.SelectMany(m=>m.Trainers)]:[..GamePlayerLevelCapService.ProvenTrainers.Select(x=>x.Trainer)];
    /// <summary>
    /// The ace (highest level) the trainer engine gives each boss on the clean game with the profile's options: level boost, its rounding, the
    /// level caps and the story guard. Nothing is written. Two unrelated seeds must agree: the caps never depend on one.
    /// </summary>
    private static Dictionary<int,int> BossAces(GameProjectSession s,string family,ProgressiveSettings p)
    {
        if(!OperatingSystem.IsWindows())throw new PlatformNotSupportedException();
        Dictionary<int,int> Aces(ulong master)
        {
            var t=new GameTrainerService(s);
            var changed=ProgressiveTrainers(t,family,p,RngContext.ForOperation(master,Guid.Parse(OfficialCatalog.OperationId("OF-05","trainers")))).Changes
                .Where(c=>c.Key is not null).GroupBy(c=>c.Id).ToDictionary(g=>g.Key,g=>g.GroupBy(c=>c.Key!).ToDictionary(x=>x.Key,x=>x.Last().After,StringComparer.Ordinal));
            return CapTrainers(family).ToDictionary(id=>id,id=>
            {
                var before=t.Read(id).SelectMany(g=>g.Fields).GroupBy(f=>f.Key).ToDictionary(g=>g.Key,g=>g.First().Value);
                int Value(string key)=>changed.TryGetValue(id,out var mine)&&mine.TryGetValue(key,out var text)?int.Parse(text,System.Globalization.CultureInfo.InvariantCulture):before[key];
                return Enumerable.Range(0,Value("Count")).Max(i=>Value($"P{i}.Level"));
            });
        }
        var first=Aces(AuthorMaster);var second=Aces(~AuthorMaster);
        if(first.Any(x=>second[x.Key]!=x.Value))throw new InvalidDataException("El as de un jefe depende de la semilla: los topes no se pueden fijar.");
        return first;
    }
    /// <summary>
    /// The USUM table with the bosses' aces (OF-05 since P2.2-K, OF-04 since P2.3). A trial has no trainer and keeps its researched level, but never
    /// above the cap of the next boss: caps cannot go backwards, so the fixed 66 of the last trial would lift Hapu, Gladion and the Elite Four over
    /// their aces. Ultra Necrozma is a boss without a trainer: it keeps its own level (60), which is the floor of what follows.
    /// </summary>
    internal static pk3DS.Core.Modding.Research.LevelCapTable BossTable(pk3DS.Core.Modding.Research.LevelCapTable table,IReadOnlyDictionary<int,int> aces)
    {
        var bosses=GamePlayerLevelCapService.ProvenTrainers.Where(x=>aces.ContainsKey(x.Trainer)).ToDictionary(x=>x.Label,x=>aces[x.Trainer],StringComparer.Ordinal);
        return GamePlayerLevelCapService.ApplyTrainerLevels(HoldTrials(table,bosses),aces,out int _);
    }
    /// <summary>
    /// The rule of P2.3 on a USUM table: a trial (an entry «Clear …», without trainer) never goes above the level of the next boss, taken from
    /// <paramref name="bosses"/> by label or, without it, from the table itself. Caps cannot go backwards, so a trial above its next boss lifts
    /// every boss after it (the fixed 66 of Mina's trial over Hapu, Gladion and the Elite Four).
    /// </summary>
    private static pk3DS.Core.Modding.Research.LevelCapTable HoldTrials(pk3DS.Core.Modding.Research.LevelCapTable table,IReadOnlyDictionary<string,int> bosses)
    {
        var entries=table.Entries.ToList();int next=100;
        for(int i=entries.Count-1;i>=0;i--)
            if(bosses.TryGetValue(entries[i].Label,out int ace))next=ace;
            else if(!entries[i].Label.StartsWith("Clear ",StringComparison.Ordinal))next=entries[i].Cap;
            else if(entries[i].Cap>next)entries[i]=entries[i] with {Cap=(byte)next};
        return new(){Entries=entries};
    }
    /// <summary>After the trainers: every installed cap is the final ace of its boss, or the previous cap when that one is higher (caps never go backwards).</summary>
    private static Task CapsFollowBosses(GameProjectSession s,Action<bool,string> check,Action<string> note,string label)
    {
        (string Name,int Cap,int[] Trainers)[] rows;
        if(s.GameConfiguration.XY)
        {
            var caps=new GameXYPlayerCapsService(s).Inspect().Caps??throw new InvalidDataException("Sin Player Level Caps.");
            rows=GameXYPlayerCapsService.Milestones.Select((m,i)=>(m.Label,caps[i],m.Trainers)).ToArray();
        }
        else rows=new GamePlayerLevelCapService(s).StartingTable().Entries.Select(e=>(e.Label,(int)e.Cap,GamePlayerLevelCapService.ProvenTrainers.Where(x=>x.Label==e.Label).Select(x=>x.Trainer).ToArray())).ToArray();
        for(int i=0;i<rows.Length;i++)
        {
            var (name,cap,trainers)=rows[i];
            if(trainers.Length==0){note(label+": tope "+name+" "+cap+" (sin entrenador).");continue;}
            int ace=trainers.Max(id=>TrainerAce(s,id));
            check(cap==Math.Max(ace,i==0?0:rows[i-1].Cap),label+": cap "+name+" "+cap+" follows its boss's ace "+ace);
        }
        return Task.CompletedTask;
    }

    // ---- OF-01 ----------------------------------------------------------------------------------------------------------

    /// <summary>OF-01: B-QOL, no trade evolutions, quick hatching and better movesets for bosses on the original species (P2/08).</summary>
    internal static IEnumerable<Step> VanillaPlus(string family,string title,IReadOnlySet<string> addons)
    {
        bool gen6=family is "XY" or "ORAS";
        foreach(var step in Qol(family,title))yield return step;
        // Add-ons (P2.2-J): native patches after the default ones, so their preconditions are recorded on the default state.
        if(gen6&&addons.Contains("catch-zones"))yield return Of("catch-zones",CatchZones);
        if(addons.Contains("shiny-boost"))yield return Of("shiny-boost",ShinyBoost);
        yield return Personal(new(){QuickHatch=true});
        yield return RemoveTrade;
        if(OperatingSystem.IsWindows())
            yield return WithSpeciesKept(Trainers(family,[..KeepSpecies(gen6),("CB_Moves",0),..NoProgression,..TrainerProtection,("CHK_6PKM",0),("CHK_ForceFullyEvolved",0),
                ("CHK_RandomItems",0),("CHK_RandomAbilities",0),("CHK_MaxDiffPKM",0),Ai(gen6,false),gen6?("CHK_RandomGift",0):("CHK_RandomShiny",0),("CHK_RandomClass",0),
                ..Quality(gen6,None,Bosses,None,1)]));
    }

    // ---- OF-02 and OF-08 ------------------------------------------------------------------------------------------------

    /// <summary>
    /// OF-02 (P2/04 §2 with the TMs and tutors of P2/08) and OF-08: Metronome moves and level-up moves over the species blocks of OF-02 (P2/08),
    /// trainers with Metronome moves.
    /// </summary>
    internal static IEnumerable<Step> Classic(string family,string title,bool metronome,IReadOnlySet<string> addons)
    {
        bool gen6=family is "XY" or "ORAS";
        // OF-02 «qol» (P2.2-J): the B-QOL of the family without the open trades (OF-02 randomizes the trades).
        if(addons.Contains("qol"))foreach(var step in Qol(family,title).Where(x=>x.Slot!="trades-accept-any"))yield return Of("qol",step);
        if(metronome)yield return new("metronome","moves.metronome",(s,_)=>{var m=new GameMoveService(s);m.ApplyMovePreview(m.PreviewMoves(BatchAction.Metronome,new BatchSettings(),m.Entries.Select(e=>e.Id).ToArray()));return Task.CompletedTask;});
        yield return RemoveTrade;
        if(metronome)yield return new("level-up-metronome","level-up-moves.metronome",(s,_)=>
        {
            var l=new GameLevelUpService(s);
            l.ApplyRandomization(l.PrepareRandomization(new LevelUpRandomSettings(false,false,0,false,12,false,false,60,true),metronome:true));return Task.CompletedTask;
        });
        if(!metronome)foreach(var step in MachinesAndTutors(family,compatibility:false))yield return step;
        yield return new("wild","encounters.randomize",(s,r)=>
        {
            var e=new GameEncounterService(s);
            var o=Set(e,("Species",1),("Legends",0),("Events",0),("SimilarBST",1),("BST",30),("Progressive",0),("ModifyLevel",1),("LevelScale",100));
            if(!gen6){o["SlotMode"]=0;o["SOS"]=1;o["Weather"]=1;o["PreservePlaceholders"]=1;}
            e.Apply(e.PreviewSeeded(o,All(e),r));return Task.CompletedTask;
        });
        yield return new("statics","statics.randomize",(s,r)=>
        {
            if(gen6)
            {
                var e=new GameStaticEncounter6Service(s);
                e.Apply(e.Preview(Set(e,("Species",1),("BST",30),("LegendToLegend",1),("BasicStarter",1),("Gifts",1),("Static",1),("Starters",1),("RemoveLocks",0),("PreserveMega",1)),All(e),r));
            }
            else
            {
                var e=new GameStaticEncounterService(s);
                e.Apply(e.PreviewRecords(Set(e,("Species",1),("SimilarBST",1),("BST",30),("LegendToLegend",1),("BasicStarter",1),("Gifts",1),("Static",1),("Trades",1),
                    ("NoLegendGifts",1),("ShinyLock",1),("RemoveLocks",0),("Metronome",metronome?1:0)),All(e),r));
            }
            return Task.CompletedTask;
        });
        if(gen6)yield return new("trades","trades.randomize",(s,r)=>{var e=new GameTrade6Service(s);e.Apply(e.Preview(Set(e,("Offers",1)),All(e),r));return Task.CompletedTask;});
        if(OperatingSystem.IsWindows())
            yield return Trainers(family,[("CHK_RandomPKM",1),("CHK_BST",1),("CHK_L",0),("CB_Moves",metronome?3:2),..NoProgression,..TrainerProtection,..Quality(gen6,None,None,None,1)]);
        if(!metronome)
        {
            yield return FieldItems(gen6);
            yield return Pickup(false);
        }
    }

    // ---- OF-06 ----------------------------------------------------------------------------------------------------------

    /// <summary>OF-06: B-QOL, original trainer species with competitive moves, items and stats in every category (D-10), Progressive wild encounters (P2/08).</summary>
    internal static IEnumerable<Step> Competitive(string family,string title,IReadOnlySet<string> addons)
    {
        bool gen6=family is "XY" or "ORAS";
        foreach(var step in Qol(family,title))yield return step;
        yield return RemoveTrade;
        yield return ProgressiveWild(gen6,Standard);
        (string,int)[] competitive=[("CB_Moves",0),..NoProgression,..TrainerProtection,("CHK_6PKM",1),("CHK_ForceFullyEvolved",0),
            ("CHK_RandomAbilities",0),("CHK_MaxDiffPKM",1),Ai(gen6,true),..Quality(gen6,Everyone,Everyone,Everyone,2)];
        // «Competitive Random» (P2/04, D-05): a precomposed variant of the trainer operation, random species of similar BST without legendaries.
        if(OperatingSystem.IsWindows()&&addons.Contains("random-species"))
            yield return Trainers(family,[("CHK_RandomPKM",1),("CHK_BST",1),("CHK_L",0),..competitive]) with {Slot="trainers-random",Addon="random-species",VariantOf="trainers"};
        else if(OperatingSystem.IsWindows())
            yield return WithSpeciesKept(Trainers(family,[..KeepSpecies(gen6),..competitive]));
        if(gen6)yield return new("shops","shops.presets",(s,_)=>
        {
            var e=new GameMart6Service(s);
            e.Apply(e.Preview(Set(e,("Operation",0),("UseChecks",1),("Randomize",0),("Candies",1),("EVItems",1)),All(e),RngContext.Legacy(0,RngContext.LocalRandom)));return Task.CompletedTask;
        });
    }

    // ---- OF-07 ----------------------------------------------------------------------------------------------------------

    /// <summary>OF-07: everything random with B-PROT; Gen7 TMs, USUM tutors and Gen7 shops keep their recorded seed (H-01).</summary>
    internal static IEnumerable<Step> Chaos(string family,string title)
    {
        bool gen6=family is "XY" or "ORAS";
        yield return new("moves","moves.randomize",(s,r)=>{var m=new GameMoveService(s);m.ApplyMovePreview(m.PreviewMoves(BatchAction.MoveRandomize,new BatchSettings{MoveTypes=true,MoveCategories=true},m.Entries.Select(e=>e.Id).ToArray(),r));return Task.CompletedTask;});
        yield return new("personal","personal.randomize",(s,r)=>
        {
            s.ApplyPersonalPreview(s.PreviewPersonal(BatchAction.PersonalRandomize,new BatchSettings{Stats=true,Deviation=50,Types=true,SingleTypeChance=40,Abilities=true,Items=true,Catch=false,
                Eggs=true,Tms=true,TypeTutors=true,SpecialTutors=family is "ORAS" or "USUM",BanTraps=true,WonderGuard=false},s.Entries.Select(e=>e.Index).ToArray(),r));
            return Task.CompletedTask;
        });
        yield return RemoveTrade;
        yield return new("evolutions","evolutions.randomize",(s,r)=>{var e=new GameEvolutionService(s);e.Apply(e.Preview(Set(e,("Operation",1),("OriginalBST",0),("Experience",0),("Type",0),("Legends",0),("Events",0)),All(e),r));return Task.CompletedTask;});
        yield return new("level-up","level-up-moves.randomize",(s,r)=>
        {
            var l=new GameLevelUpService(s);
            l.ApplyRandomization(l.PrepareSeededRandomization(new LevelUpRandomSettings(AllowHms:false,BiasByType:false,StabPercent:25,Expand:false,ExpandTo:12,
                StartWithFour:true,Spread:false,SpreadTo:60,ExcludeFixedDamage:true,ScalePowerByLevel:false),r));
            return Task.CompletedTask;
        });
        yield return new("egg-moves","egg-moves.randomize",(s,r)=>
        {
            var e=new GameEggMoveService(s);var o=gen6?Set(e,("Expand",0),("STAB",0),("Hms",0)):Set(e,("Expand",0),("STAB",0));
            e.Apply(e.Preview(o,All(e),r));return Task.CompletedTask;
        });
        foreach(var step in MachinesAndTutors(family,compatibility:true))yield return step;
        yield return new("wild","encounters.randomize",(s,r)=>
        {
            var e=new GameEncounterService(s);
            var o=Set(e,("Species",1),("Legends",1),("Events",0),("SimilarBST",0),("MegaForms",0),("Progressive",0),("ModifyLevel",1),("LevelScale",100));
            if(!gen6)o["PreservePlaceholders"]=1;
            e.Apply(e.PreviewSeeded(o,All(e),r));return Task.CompletedTask;
        });
        yield return new("statics","statics.randomize",(s,r)=>
        {
            if(gen6)
            {
                var e=new GameStaticEncounter6Service(s);
                e.Apply(e.Preview(Set(e,("Species",1),("Legends",1),("LegendToLegend",0),("Items",1),("Abilities",1),("RemoveLocks",0),("PreserveMega",1)),All(e),r));
            }
            else
            {
                var e=new GameStaticEncounterService(s);
                e.Apply(e.PreviewRecords(Set(e,("Species",1),("Legends",1),("LegendToLegend",0),("RandomItems",1),("RandomAbilities",1),("NoLegendGifts",1),("ShinyLock",1),("RemoveLocks",0)),All(e),r));
            }
            return Task.CompletedTask;
        });
        if(gen6)yield return new("trades","trades.randomize",(s,r)=>{var e=new GameTrade6Service(s);e.Apply(e.Preview(Set(e,("Offers",1)),All(e),r));return Task.CompletedTask;});
        if(OperatingSystem.IsWindows())
            yield return Trainers(family,[("CHK_RandomPKM",1),("CHK_BST",0),("CHK_L",1),("CB_Moves",1),("CHK_RandomAbilities",1),("CHK_RandomItems",1),..NoProgression,..TrainerProtection,
                ..Quality(gen6,None,None,None,1)]);
        if(gen6)yield return new("shops","shops.randomize",(s,r)=>{var e=new GameMart6Service(s);e.Apply(e.Preview(Set(e,("Operation",0),("UseChecks",0),("SpecialOnly",0),("KeepX",1)),All(e),r));return Task.CompletedTask;});
        else yield return new("shops","shops.randomize",(s,r)=>{var e=new GameMartService(s);e.Apply(NativeGen7MartBridge.Prepare(e,new Gen7MartState(RandomRegular:true,RandomBP:true),r));return Task.CompletedTask;});
        yield return FieldItems(gen6);
        yield return Pickup(false);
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
            var doc=ProfileV2FromHistory.FromProject(GameProjectSession.Open(copy,false).History,new(Of03Stamp,"relearner "+title,AppVersion:OfficialCatalog.CurrentAppVersion)).Document;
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
    /// <c>--official-catalog-author &lt;output&gt; &lt;work&gt; &lt;X&gt; &lt;Y&gt; &lt;OR&gt; &lt;AS&gt; &lt;S&gt; &lt;M&gt; &lt;US&gt; &lt;UM&gt; [relearner]</c>. Output and work are new folders. The
    /// profiles outside <see cref="Authored"/> are copied from the repository catalog with their manifest entry; the others are authored, read back with the strict reader, scanned for game
    /// data and planned with ProfileRunner on a pristine copy of every title they declare. One project copy at a time is kept on disk.
    /// </summary>
    internal static async Task Author(string output,string work,IReadOnlyDictionary<string,string> sources,Action<bool,string> check,Action<string> note)
    {
        foreach(string folder in new[]{output,work})if(Directory.Exists(folder)||File.Exists(folder))throw new IOException("Usa carpetas nuevas: "+folder);
        string repository=OfficialCatalogRuntimeChecks.CatalogFolder()??throw new IOException("No se encuentra profiles/official.");
        var frozen=Previous(repository);
        Directory.CreateDirectory(output);Directory.CreateDirectory(work);
        var plans=new Dictionary<string,string>(StringComparer.Ordinal);
        try
        {
            foreach(string title in Titles){string copy=Path.Combine(work,"plan-"+title);CopyTree(sources[title],copy);plans[title]=copy;}
            var entries=new List<OfficialProfileEntry>();bool failed=false;
            // Authoring aid: only the listed profiles (comma separated keys); the manifest is then not written.
            var only=Environment.GetEnvironmentVariable("DR_OFFICIAL_AUTHOR_ONLY") is {Length:>0} keys?keys.Split(',',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries):null;
            // Authoring aid: documents of an earlier run of the same code are taken from this folder (the authoring is deterministic) and checked again.
            string? reuse=Environment.GetEnvironmentVariable("DR_OFFICIAL_AUTHOR_REUSE") is {Length:>0} r?r:null;
            // DR_OFFICIAL_AUTHOR_FULL=1 (P2.3): every profile is authored from the extractions; those outside Authored must come out with the published bytes.
            bool full=Environment.GetEnvironmentVariable("DR_OFFICIAL_AUTHOR_FULL")=="1";
            if(full)note("DR_OFFICIAL_AUTHOR_FULL=1: los ocho perfiles se generan desde las extracciones.");
            foreach(var profile in Profiles)
            {
                var published=frozen.Manifest.Profiles.SingleOrDefault(p=>p.Key==profile.Key);
                if(!full&&!Authored.ContainsKey(profile.Key))
                {
                    var kept=published??throw new InvalidDataException(profile.Key+" no está en el catálogo del repositorio.");
                    foreach(var e in kept.Families.SelectMany(f=>f.Documents))File.Copy(Path.Combine(repository,e.File),Path.Combine(output,e.File));
                    entries.Add(kept);note(profile.Key+": copiado del catálogo del repositorio ("+kept.Families.Sum(f=>f.Documents.Length)+" documentos, huellas intactas).");
                    continue;
                }
                var families=new List<OfficialFamilyEntry>();
                foreach(var family in profile.Docs.GroupBy(d=>d.Family))
                {
                    var documents=new List<OfficialDocumentEntry>();
                    var addons=profile.Addons.Where(a=>a.Families.Contains(family.Key)).ToArray();
                    foreach(var doc in family)
                    {
                        if(only is not null&&!only.Contains(profile.Key)){failed=true;continue;}
                        var clock=System.Diagnostics.Stopwatch.StartNew();
                        byte[] bytes;OfficialDocumentEntry entry;
                        // A family without add-ons of a profile that has them keeps its published document byte for byte (OF-02 and OF-03 in ORAS).
                        if(!full&&profile.Addons.Length>0&&addons.Length==0&&frozen.Manifest.Profiles.SingleOrDefault(p=>p.Key==profile.Key)?.Families.SingleOrDefault(f=>f.Family==family.Key)?
                            .Documents.SingleOrDefault(e=>e.File==doc.File) is {} kept)
                        {
                            bytes=File.ReadAllBytes(Path.Combine(repository,doc.File));entry=kept;
                            check(Convert.ToHexString(SHA256.HashData(bytes))==kept.Sha256&&kept.Addons.Length==0&&kept.Variants.Length==0,doc.File+": no add-on in "+family.Key+", the published document is kept byte for byte");
                        }
                        else if(reuse is not null&&File.Exists(Path.Combine(reuse,doc.File))&&(profile.Addons.Length==0||File.Exists(Path.Combine(reuse,doc.File+".entry.json"))))
                        {
                            bytes=File.ReadAllBytes(Path.Combine(reuse,doc.File));
                            var again=ProfileV2.Read(bytes);
                            check(again.Id==OfficialCatalog.ProfileId(profile.Key,doc.File)&&ContentFindings(again).Count==0&&again.Description==Description(profile,doc),doc.File+": reused from "+reuse);
                            entry=profile.Addons.Length==0?Entry(doc,bytes,again,[],[]):
                                JsonSerializer.Deserialize<OfficialDocumentEntry>(File.ReadAllBytes(Path.Combine(reuse,doc.File+".entry.json")),ProfileV2.Options)! with {Sha256=Convert.ToHexString(SHA256.HashData(bytes))};
                        }
                        else if(addons.Length==0)
                            // A document kept from an earlier catalog is authored with the generator and dates it was published with.
                            try{bytes=await AuthorOne(Authored.ContainsKey(profile.Key)||!frozen.Documents.TryGetValue(doc.File,out var dated)?profile:
                                    profile with {Generator=dated.Generator.Version,Stamp=DateTime.Parse(dated.ModifiedUtc,System.Globalization.CultureInfo.InvariantCulture,System.Globalization.DateTimeStyles.AdjustToUniversal|System.Globalization.DateTimeStyles.AssumeUniversal)},doc,sources[doc.Source],Path.Combine(work,WorkName(doc)),Empty,check,note);entry=Entry(doc,bytes,ProfileV2.Read(bytes),[],[]);}
                            catch(InvalidDataException e){check(false,doc.File+": "+e.Message);failed=true;continue;}
                        else
                            try{(bytes,entry)=await AuthorWithAddons(profile,doc,addons,frozen,repository,sources[doc.Source],Path.Combine(work,WorkName(doc)),check,note);}
                            catch(InvalidDataException e){check(false,doc.File+": "+e.Message);failed=true;continue;}
                        File.WriteAllBytes(Path.Combine(output,doc.File),bytes);
                        if(profile.Addons.Length>0)File.WriteAllBytes(Path.Combine(work,doc.File+".entry.json"),JsonSerializer.SerializeToUtf8Bytes(entry,ProfileV2.Options));
                        var read=ProfileV2.Read(bytes);
                        check(bytes.Length<ProfileV2.MaxBytes,doc.File+" is under 4 MiB ("+bytes.Length+" bytes)");
                        // Each selection the manifest offers: the default one and each add-on on its own (and every add-on together) plan in the document's titles.
                        var selections=new List<(string Label,IReadOnlyCollection<string>? Ids)>{("por defecto",entry.Default)};
                        foreach(var a in addons)selections.Add((a.Key,Selected(entry,[a.Key])));
                        if(addons.Length>1&&!addons.Any(a=>a.Conflicts.Any(c=>addons.Any(b=>b.Key==c))))selections.Add(("todos los complementos",Selected(entry,addons.Select(a=>a.Key).ToArray())));
                        foreach(string title in family.SelectMany(d=>d.Titles))
                            foreach(var (label,ids) in selections)
                            {
                                var plan=ProfileRunner.Plan(read,GameProjectSession.Open(plans[title],false),new(){Master=AuthorMaster,Selection=ids});
                                if(doc.Titles.Contains(title))
                                    check(plan.Executable&&plan.Units.Sum(u=>u.Operations.Length)==ids!.Count,doc.File+" ("+label+") plans its "+ids!.Count+" operations in "+title+Why(plan));
                                else if(label=="por defecto")note(doc.File+" en "+title+": "+(plan.Executable?"planifica":"rechaza "+string.Join(", ",plan.Problems.Select(x=>x.Code).Distinct()))+".");
                            }
                        note(doc.File+": "+clock.Elapsed.ToString(@"m\:ss")+".");
                        documents.Add(entry);
                    }
                    var status=profile.Families[family.Key];
                    families.Add(new(family.Key,status.Status,status.Missing,documents.ToArray(),profile.FamilyWarnings.GetValueOrDefault(family.Key)??[]));
                }
                entries.Add(new(profile.Key,profile.Name,families.ToArray(),profile.Addons.Select(a=>new OfficialAddon(a.Key,a.Name,a.Families,a.Conflicts,a.Warnings)).ToArray()));
            }
            if(failed){note("Catálogo incompleto"+(only is null?"":" (DR_OFFICIAL_AUTHOR_ONLY="+string.Join(",",only)+")")+": no se escribe el manifiesto.");return;}
            var manifest=new OfficialCatalogManifest(OfficialCatalog.Format,OfficialCatalog.Version,CatalogVersion,OfficialCatalog.CurrentAppVersion,entries.ToArray());
            File.WriteAllBytes(Path.Combine(output,OfficialCatalog.ManifestFile),JsonSerializer.SerializeToUtf8Bytes(manifest,ProfileV2.Options));
            var catalog=OfficialCatalog.Load(output);
            int expected=Profiles.Sum(p=>p.Docs.Length);
            check(catalog.Documents.Count==expected,"Author: the catalog loads with its "+expected+" documents ("+catalog.Documents.Count+")");
            // P2.2-K: the profiles outside Authored keep their documents and manifest entry byte for byte. P2.4: an authored profile keeps its
            // published default selection (same operations and order), and only the configuration of the listed types changes; new operations
            // belong to add-ons or variants. A profile new in this version has nothing to compare.
            foreach(var profile in Profiles)
            {
                var old=frozen.Manifest.Profiles.SingleOrDefault(p=>p.Key==profile.Key);var now=catalog.Manifest.Profiles.Single(p=>p.Key==profile.Key);
                if(old is null){note(profile.Key+": perfil nuevo en "+CatalogVersion+".");continue;}
                var files=old.Families.SelectMany(f=>f.Documents).Select(d=>d.File).ToArray();
                if(!Authored.TryGetValue(profile.Key,out var mayChange))
                {
                    check(JsonSerializer.Serialize(old,ProfileV2.Options)==JsonSerializer.Serialize(now,ProfileV2.Options)&&
                        files.All(f=>File.ReadAllBytes(Path.Combine(repository,f)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(output,f)))),"Author: "+profile.Key+" keeps its documents, add-ons and manifest entry byte for byte");
                    continue;
                }
                foreach(var entryOld in old.Families.SelectMany(f=>f.Documents))
                {
                    // A family document may have become one per title: compare with each document of this version for the same titles.
                    foreach(var entryNew in now.Families.SelectMany(f=>f.Documents).Where(e=>e.Titles.Intersect(entryOld.Titles).Any()))
                    {
                        var a=frozen.Documents[entryOld.File].Operations.Where(o=>entryOld.Default.Contains(o.Id)).ToArray();
                        var b=catalog.Documents[entryNew.File].Operations.Where(o=>entryNew.Default.Contains(o.Id)).ToArray();
                        bool same=a.Select(o=>o.Id).SequenceEqual(b.Select(o=>o.Id));
                        var changed=same?a.Zip(b).Where(x=>x.First.Config.ToJsonString()!=x.Second.Config.ToJsonString()).Select(x=>x.First.Type).Distinct().ToArray():[];
                        check(same&&changed.All(mayChange.Contains),"Author: "+entryNew.File+" keeps its default operations; configuration changed in "+string.Join(", ",changed.DefaultIfEmpty("ninguna")));
                    }
                }
            }
        }
        finally{foreach(string copy in plans.Values)try{Directory.Delete(copy,true);}catch(IOException e){note("No se pudo borrar "+copy+": "+e.Message);}}
    }

    /// <summary>
    /// The repository catalog the authoring starts from. A catalog of the earlier format (1, before the family warnings of P2.2-J) is read as
    /// format 2 without warnings: the field is optional, nothing else changed. It is read
    /// with its own application version: regenerating is what a new version requires (P2.3).
    /// </summary>
    private static OfficialCatalog Previous(string folder)
    {
        var manifest=JsonNode.Parse(File.ReadAllBytes(Path.Combine(folder,OfficialCatalog.ManifestFile)))!.AsObject();
        if(manifest["version"]?.GetValue<int>()==1)manifest["version"]=OfficialCatalog.Version;
        string version=manifest["appVersion"]!.GetValue<string>();
        return OfficialCatalog.Load(Encoding.UTF8.GetBytes(manifest.ToJsonString()),name=>File.Exists(Path.Combine(folder,name))?File.ReadAllBytes(Path.Combine(folder,name)):null,version);
    }
    private static string WorkName(Doc doc)=>Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(doc.File));
    private static OfficialDocumentEntry Entry(Doc doc,byte[] bytes,ProfileV2Document read,OfficialAddonOperations[] addons,OfficialVariantSlot[] variants)=>
        new(doc.File,Convert.ToHexString(SHA256.HashData(bytes)),doc.Titles,read.Operations.Select(o=>o.Id).Where(id=>!addons.Any(a=>a.Operations.Contains(id))&&!variants.Any(v=>v.Options.Any(o=>o.Operation==id))).ToArray(),addons,variants);
    /// <summary>The operations an add-on set selects in a document, as <see cref="OfficialCatalog"/> resolves it.</summary>
    internal static string[] Selected(OfficialDocumentEntry entry,string[] addons)
    {
        var selected=new HashSet<string>(entry.Default,StringComparer.Ordinal);
        foreach(var a in entry.Addons.Where(a=>addons.Contains(a.Addon)))selected.UnionWith(a.Operations);
        foreach(var slot in entry.Variants)
            if(slot.Options.FirstOrDefault(o=>o.Addons.All(addons.Contains)) is {} option){selected.Remove(slot.Base);selected.Add(option.Operation);}
        return [..selected];
    }

    private static async Task<byte[]> AuthorOne(Profile profile,Doc doc,string source,string work,IReadOnlySet<string> addons,Action<bool,string> check,Action<string> note)
        =>ProfileV2.Write((await Capture(profile,doc,source,work,addons,check,note)).Document);

    /// <summary>
    /// A document with add-ons (P2.2-J). The default operations are those of the repository catalog's document for the family (the same
    /// bytes, so the default selection does not change); a capture with every add-on of the family adds their operations at their place in
    /// canonical order, after the default native patches, so each one records its preconditions on the state the default selection leaves.
    /// A variant (D-05) goes right after the operation it replaces and declares the conflict with it.
    /// </summary>
    private static async Task<(byte[] Bytes,OfficialDocumentEntry Entry)> AuthorWithAddons(Profile profile,Doc doc,AddonDef[] addons,OfficialCatalog published,string repository,
        string source,string work,Action<bool,string> check,Action<string> note)
    {
        var entryOf=published.Manifest.Profiles.Single(p=>p.Key==profile.Key).Families.Single(f=>f.Family==doc.Family).Documents;
        // A per-title document of this version may come from a family document of the earlier one (OF-02 with «qol»).
        var baseEntry=entryOf.FirstOrDefault(e=>e.File==doc.File)??entryOf.FirstOrDefault(e=>e.Titles.Contains(doc.Titles[0]))??throw new InvalidDataException("No hay documento previo para "+doc.File+".");
        // A published document that already has add-ons (P2.3) is reduced to its default selection: the captures must give the rest again.
        var baseDoc=published.Documents[baseEntry.File];
        if(baseEntry.Addons.Length>0||baseEntry.Variants.Length>0)
        {
            var kept=baseDoc.Operations.Where(o=>baseEntry.Default.Contains(o.Id)).ToArray();var refs=kept.SelectMany(o=>o.Embedded).ToHashSet(StringComparer.Ordinal);
            baseDoc=baseDoc with {Operations=kept,Embedded=baseDoc.Embedded.Where(e=>refs.Contains(e.Key)).ToDictionary(e=>e.Key,e=>e.Value,StringComparer.Ordinal)};
        }
        // P2.4: a default selection this version changes (FreshDefault) is captured again instead of kept from the published document.
        if(FreshDefault(profile.Key,doc.Family))
        {
            var again=(await Capture(profile,doc,source,work+"-base",Empty,check,note)).Document;
            check(again.Operations.Select(o=>o.Id).SequenceEqual(baseDoc.Operations.Select(o=>o.Id)),doc.File+": the default selection captured again has the published operations");
            baseDoc=again;
        }
        // One capture per add-on, alone (P2.2-J): an add-on's operations record their preconditions without the other add-ons, so each
        // one applies alone; two add-ons whose operations touch the same bytes cannot both hold and must be declared in conflict (Clashes).
        // With a single add-on, the capture is the one with every add-on.
        var captures=new Dictionary<string,(ProfileV2Document Doc,IReadOnlyDictionary<string,Step> Steps)>(StringComparer.Ordinal);
        foreach(var a in addons)captures[a.Key]=await Capture(profile,doc,source,addons.Length==1?work:work+"-"+a.Key,new HashSet<string>([a.Key],StringComparer.Ordinal),check,note);
        var byId=baseDoc.Operations.ToDictionary(o=>o.Id,StringComparer.Ordinal);
        var ops=new List<ProfileV2Operation>();var addonOps=new Dictionary<string,List<string>>(StringComparer.Ordinal);var variants=new List<OfficialVariantSlot>();
        var order=new List<string>();
        foreach(var step in profile.Steps(doc.Family,doc.Source,addons.Select(a=>a.Key).ToHashSet(StringComparer.Ordinal)))
        {
            // A variant step takes the place of its base: the base is not among the steps and goes right before it.
            if(step.VariantOf is {} replacedSlot&&OfficialCatalog.OperationId(profile.Key,replacedSlot) is var replacedId&&byId.ContainsKey(replacedId)&&!order.Contains(replacedId))order.Add(replacedId);
            foreach(var id in captures.Values.SelectMany(c=>c.Steps.Where(p=>p.Value.Slot==step.Slot).Select(p=>p.Key)).Concat(byId.Keys.Where(k=>k==OfficialCatalog.OperationId(profile.Key,step.Slot))))
                if(!order.Contains(id))order.Add(id);
        }
        foreach(string id in order)
        {
            if(byId.TryGetValue(id,out var same))
            {
                ops.Add(same);
                // A default operation an add-on changes the recorded state of gets a precomposed variant for that add-on (D-05).
                foreach(var (key,(captured,steps)) in captures)
                {
                    if(captured.Operations.SingleOrDefault(o=>o.Id==id) is not {} op)continue;
                    check(op.Config.ToJsonString()==same.Config.ToJsonString(),doc.File+": the capture with "+key+" records the published configuration of «"+same.Title+"»");
                    if(JsonSerializer.Serialize(op.Preconditions,ProfileV2.Options)==JsonSerializer.Serialize(same.Preconditions,ProfileV2.Options))continue;
                    if(variants.Any(v=>v.Base==id))throw new InvalidDataException(doc.File+": «"+same.Title+"» cambia de precondición con varios complementos.");
                    string optionId=OfficialCatalog.OperationId(profile.Key,steps[id].Slot+"-"+key);
                    ops.Add(op with {Id=optionId,Conflicts=op.Conflicts.Append(id).Distinct().ToArray()});
                    variants.Add(new(id,[new([key],optionId)]));
                    note(doc.File+": «"+same.Title+"» tiene una variante para "+key+": su precondición registrada cambia con el complemento.");
                }
                continue;
            }
            var (owner,(doc2,steps2))=captures.First(c=>c.Value.Steps.ContainsKey(id)&&c.Value.Steps[id].Addon==c.Key);
            var step=steps2[id];var added=doc2.Operations.Single(o=>o.Id==id);
            if(added.DependsOn?.FirstOrDefault(d=>!byId.ContainsKey(d)&&steps2[d].Addon!=owner) is {} needs)
                throw new InvalidDataException(doc.File+": «"+step.Slot+"» depende de «"+steps2[needs].Slot+"», de otro complemento.");
            if(step.VariantOf is {} replaced)
            {
                string baseId=OfficialCatalog.OperationId(profile.Key,replaced);
                if(!ops.Any(o=>o.Id==baseId))throw new InvalidDataException(doc.File+": falta «"+replaced+"», la base de la variante.");
                ops.Add(added with {Conflicts=added.Conflicts.Append(baseId).Distinct().ToArray()});
                variants.Add(new(baseId,[new([owner],id)]));
                continue;
            }
            ops.Add(added);
            (addonOps.TryGetValue(owner,out var list)?list:addonOps[owner]=[]).Add(id);
        }
        var addonOf=addonOps.SelectMany(p=>p.Value.Select(id=>(id,p.Key))).Concat(variants.SelectMany(v=>v.Options.Select(o=>(o.Operation,o.Addons[0])))).ToDictionary(x=>x.Item1,x=>x.Item2,StringComparer.Ordinal);
        // P2.4: two add-ons that touch bytes the other records are composed, not declared incompatible: a capture with both, and a
        // precomposed variant for that pair in every operation whose recorded state changes with it.
        foreach(var pair in ClashingPairs(ops,addonOf,a=>addons.Single(x=>x.Key==a).Conflicts).ToArray())
        {
            var set=new HashSet<string>(pair,StringComparer.Ordinal);
            var (both,bothSteps)=await Capture(profile,doc,source,work+"-"+string.Join("-",pair),set,check,note);
            foreach(var op in both.Operations)
            {
                // What the selection of the pair runs today in this slot: the option with exactly the chosen add-ons of the slot, or its base.
                var slot=variants.FirstOrDefault(v=>v.Base==op.Id);
                string? owner=addonOps.FirstOrDefault(x=>x.Value.Contains(op.Id)).Key;
                if(!ops.Any(o=>o.Id==op.Id)||owner is not null&&!set.Contains(owner))continue;
                var mine=slot is null?[]:pair.Where(k=>slot.Options.Any(o=>o.Addons.Contains(k))).ToArray();
                string current=slot?.Options.FirstOrDefault(o=>o.Addons.Order(StringComparer.Ordinal).SequenceEqual(mine))?.Operation??op.Id;
                var runs=ops.Single(o=>o.Id==current);
                check(runs.Config.ToJsonString()==op.Config.ToJsonString(),doc.File+": the capture with "+string.Join("+",pair)+" records the configuration of «"+op.Title+"»");
                if(JsonSerializer.Serialize(runs.Preconditions,ProfileV2.Options)==JsonSerializer.Serialize(op.Preconditions,ProfileV2.Options))continue;
                string optionId=OfficialCatalog.OperationId(profile.Key,bothSteps[op.Id].Slot+"-"+string.Join("-",pair));
                var members=slot is null?[op.Id]:slot.Options.Select(o=>o.Operation).Prepend(op.Id).ToArray();
                int at=ops.FindLastIndex(o=>members.Contains(o.Id));
                ops.Insert(at+1,op with {Id=optionId,Conflicts=op.Conflicts.Concat(members).Distinct().ToArray()});
                var option=new OfficialVariant([..pair],optionId);
                if(slot is null)variants.Add(new(op.Id,[option]));
                else variants[variants.IndexOf(slot)]=slot with {Options=[..slot.Options,option]};
                note(doc.File+": «"+op.Title+"» tiene una variante para "+string.Join("+",pair)+": su precondición registrada cambia con los dos complementos.");
            }
        }
        foreach(string clash in Clashes(ops,addonOf,variants,a=>addons.Single(x=>x.Key==a).Conflicts))throw new InvalidDataException(doc.File+": "+clash);
        var missing=baseDoc.Operations.Where(o=>!ops.Contains(o)).Select(o=>o.Title).ToArray();
        if(missing.Length>0)throw new InvalidDataException(doc.File+": la captura con complementos no registró "+string.Join(", ",missing)+" del documento publicado.");
        foreach(var a in addons)
            if(!addonOps.ContainsKey(a.Key)&&!variants.Any(v=>v.Options.Any(o=>o.Addons.Contains(a.Key))))throw new InvalidDataException(doc.File+": el complemento "+a.Key+" no registró nada.");
        var used=ops.SelectMany(o=>o.Embedded).ToHashSet(StringComparer.Ordinal);
        var embedded=baseDoc.Embedded.Concat(captures.Values.SelectMany(c=>c.Doc.Embedded)).Where(e=>used.Contains(e.Key)).GroupBy(e=>e.Key).ToDictionary(g=>g.Key,g=>g.First().Value,StringComparer.Ordinal);
        var merged=baseDoc with
        {
            Id=OfficialCatalog.ProfileId(profile.Key,doc.File),Description=Description(profile,doc),Generator=new("Definitive Randomizer",profile.Generator),
            ModifiedUtc=ProfileV2.Utc(Of09Stamp),Operations=[..ops],Embedded=embedded,
        };
        byte[] bytes=ProfileV2.Write(merged);
        var read=ProfileV2.Read(bytes);
        foreach(var op in baseDoc.Operations)
            check(JsonSerializer.Serialize(read.Operations.Single(o=>o.Id==op.Id),ProfileV2.Options)==JsonSerializer.Serialize(op,ProfileV2.Options),doc.File+": default operation «"+op.Title+"» keeps its bytes");
        var findings=ContentFindings(read);
        foreach(var f in findings)check(false,doc.File+": posible contenido del juego: "+f);
        var entry=Entry(doc,bytes,read,addonOps.Select(p=>new OfficialAddonOperations(p.Key,[..p.Value])).ToArray(),[..variants]);
        check(entry.Default.Order(StringComparer.Ordinal).SequenceEqual(baseEntry.Default.Order(StringComparer.Ordinal)),doc.File+": the default selection is the published one");
        note(doc.File+": "+read.Operations.Length+" operaciones ("+baseDoc.Operations.Length+" por defecto; "+string.Join(", ",addons.Select(a=>a.Key))+"), "+bytes.Length+" bytes.");
        return (bytes,entry);
    }

    /// <summary>
    /// P2.2-J: the bytes an operation's record and file preconditions cover, by file ("RomFS/x@0xOFF+LEN"; a file precondition covers the
    /// whole file). What an operation records is what it changes.
    /// </summary>
    internal static IEnumerable<(string File,long Start,long End)> Covered(ProfileV2Operation op)
    {
        foreach(var p in op.Preconditions)
        {
            int at=p.Ref.LastIndexOf('@');
            if(p.Kind=="file")yield return (p.Ref,0,long.MaxValue);
            else if(p.Kind=="record"&&at>0&&p.Ref[(at+1)..].Split('+') is [var off,var len]&&off.StartsWith("0x",StringComparison.Ordinal))
            {long start=Convert.ToInt64(off[2..],16);yield return (p.Ref[..at],start,start+long.Parse(len,System.Globalization.CultureInfo.InvariantCulture));}
        }
    }

    /// <summary>
    /// P2.2-J: the combinations whose recorded preconditions cannot hold. An operation of an add-on that changes bytes a later operation
    /// records breaks it, unless the later one is a variant composed for that add-on, the base it replaces, or both add-ons are in conflict.
    /// </summary>
    internal static IEnumerable<string> Clashes(IReadOnlyList<ProfileV2Operation> ops,IReadOnlyDictionary<string,string> addonOf,IReadOnlyList<OfficialVariantSlot> variants,
        Func<string,IReadOnlyCollection<string>> conflicts)
    {
        // An option composed for several add-ons (P2.4) was captured with all of them: it is checked by planning that combination.
        var composed=variants.SelectMany(v=>v.Options).Where(o=>o.Addons.Length>1).Select(o=>o.Operation).ToHashSet(StringComparer.Ordinal);
        for(int i=0;i<ops.Count;i++)
        {
            if(!addonOf.TryGetValue(ops[i].Id,out var a)||composed.Contains(ops[i].Id))continue;
            var mine=Covered(ops[i]).ToArray();
            for(int j=i+1;j<ops.Count;j++)
            {
                var other=ops[j];
                if(composed.Contains(other.Id))continue;
                if(!Covered(other).Any(c=>mine.Any(m=>m.File==c.File&&m.Start<c.End&&c.Start<m.End)))continue;
                if(addonOf.TryGetValue(other.Id,out var b))
                {
                    if(b==a||conflicts(a).Contains(b)||conflicts(b).Contains(a))continue;
                    // P2.4: the pair is composed: the later operation has a variant captured with both add-ons.
                    if(variants.Any(v=>v.Base==other.Id&&v.Options.Any(o=>o.Addons.Contains(a)&&o.Addons.Contains(b))))continue;
                    yield return "«"+other.Title+"» ("+b+") registra bytes que cambia «"+ops[i].Title+"» ("+a+"): declara "+a+" y "+b+" incompatibles.";
                }
                else if(!variants.Any(v=>v.Base==other.Id&&v.Options.Any(o=>o.Addons.SequenceEqual([a]))))
                    yield return "«"+other.Title+"» (por defecto) registra bytes que cambia «"+ops[i].Title+"» ("+a+") y no tiene variante para "+a+".";
            }
        }
    }

    /// <summary>
    /// P2.4: the pairs of add-ons, in canonical order, where an operation of the later one records bytes an operation of the earlier one
    /// changes and the two are not declared incompatible. Each pair is composed with a capture of both (<see cref="AuthorWithAddons"/>).
    /// </summary>
    internal static IEnumerable<string[]> ClashingPairs(IReadOnlyList<ProfileV2Operation> ops,IReadOnlyDictionary<string,string> addonOf,Func<string,IReadOnlyCollection<string>> conflicts)
    {
        var seen=new HashSet<string>(StringComparer.Ordinal);
        for(int i=0;i<ops.Count;i++)
        {
            if(!addonOf.TryGetValue(ops[i].Id,out var a))continue;
            var mine=Covered(ops[i]).ToArray();
            for(int j=i+1;j<ops.Count;j++)
            {
                if(!addonOf.TryGetValue(ops[j].Id,out var b)||b==a||conflicts(a).Contains(b)||conflicts(b).Contains(a))continue;
                if(!Covered(ops[j]).Any(c=>mine.Any(m=>m.File==c.File&&m.Start<c.End&&c.Start<m.End)))continue;
                string[] pair=[..new[]{a,b}.Order(StringComparer.Ordinal)];
                if(seen.Add(string.Join(",",pair)))yield return pair;
            }
        }
    }

    /// <summary>Applies the steps of a profile with an add-on set on a copy of a clean extraction and officializes the history it records.</summary>
    private static async Task<(ProfileV2Document Document,IReadOnlyDictionary<string,Step> Steps)> Capture(Profile profile,Doc doc,string source,string work,IReadOnlySet<string> addons,
        Action<bool,string> check,Action<string> note)
    {
        string project=Path.Combine(work,"project");
        CopyTree(source,project);
        try
        {
            var slots=new Dictionary<string,string>(StringComparer.Ordinal);var stepOf=new Dictionary<string,Step>(StringComparer.Ordinal);
            foreach(var step in profile.Steps(doc.Family,doc.Source,addons))
            {
                var s=GameProjectSession.Open(project,false);
                var before=s.History.ReadExtended().Effective().Select(e=>e.Operation.OperationId).ToHashSet(StringComparer.Ordinal);
                var rng=RngContext.ForOperation(AuthorMaster,Guid.Parse(OfficialCatalog.OperationId(profile.Key,step.Slot)));
                try{await step.Apply(s,rng);}
                catch(Exception e){throw new InvalidDataException(doc.File+": «"+step.Slot+"» ("+step.Type+") no se aplica: "+e.GetType().Name+" "+e.Message.Split('\n')[0],e);}
                if(step.Check is {} after)await after(GameProjectSession.Open(project,false),check,note,doc.File);
                var added=GameProjectSession.Open(project,false).History.ReadExtended().Effective().Select(e=>e.Operation).Where(o=>!before.Contains(o.OperationId)).ToArray();
                if(added.Length==0){note(doc.File+": «"+step.Slot+"» sin cambios sobre la extracción limpia; no entra en el documento.");continue;}
                for(int i=0;i<added.Length;i++)
                {
                    if(added[i].Type!=step.Type)throw new InvalidDataException(doc.File+": «"+step.Slot+"» registró "+added[i].Type+", se esperaba "+step.Type+".");
                    slots[added[i].OperationId]=added.Length==1?step.Slot:step.Slot+"-"+(i+1);
                    stepOf[OfficialCatalog.OperationId(profile.Key,slots[added[i].OperationId])]=step;
                }
            }
            var history=ProfileV2FromHistory.FromProject(GameProjectSession.Open(project,false).History,
                new(profile.Stamp,profile.Name,ProfileId:Guid.Parse(OfficialCatalog.ProfileId(profile.Key,doc.File)),AppVersion:MinApp(profile))).Document;
            // The document as the editors captured it, only for the evidence (it carries game values): never written to the catalog.
            var captured=Officialize(profile,history,doc,slots,clean:false);
            Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(work)!,"capturados"));
            File.WriteAllBytes(Path.Combine(Path.GetDirectoryName(work)!,"capturados",doc.File),ProfileV2.Write(captured));
            var official=Officialize(profile,history,doc,slots);
            var findings=ContentFindings(official);
            foreach(var f in findings)check(false,doc.File+": posible contenido del juego: "+f);
            check(findings.Count==0,doc.File+": carries configuration, identities, fingerprints and positions only");
            byte[] bytes=ProfileV2.Write(official);
            var read=ProfileV2.Read(bytes);
            check(read.Integrity.DocumentSha256==official.Integrity.DocumentSha256||ProfileV2.Write(read).AsSpan().SequenceEqual(bytes),doc.File+": the strict reader reads it back");
            note(doc.File+": "+read.Operations.Length+" operaciones ("+string.Join(", ",read.Operations.Select(o=>o.Type))+"), "+bytes.Length+" bytes.");
            return (read,stepOf);
        }
        finally{try{Directory.Delete(work,true);}catch(IOException e){note("No se pudo borrar "+work+": "+e.Message);}}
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
    internal static ProfileV2Document Officialize(Profile profile,ProfileV2Document d,Doc doc,IReadOnlyDictionary<string,string> slots,bool clean=true)
    {
        if(clean)d=Clean(d,doc);
        string Map(string id)=>slots.TryGetValue(id,out var slot)?OfficialCatalog.OperationId(profile.Key,slot):throw new InvalidDataException(doc.File+": operación sin ranura "+id+".");
        if(d.Operations.Length!=slots.Count)throw new InvalidDataException(doc.File+": el perfil tiene "+d.Operations.Length+" operaciones y la captura registró "+slots.Count+".");
        var ops=d.Operations.Select(o=>o with
        {
            Id=Map(o.Id),After=o.After.Select(Map).ToArray(),Conflicts=o.Conflicts.Select(Map).ToArray(),DependsOn=o.DependsOn?.Select(Map).ToArray(),
        }).ToArray();
        var renamed=d with
        {
            Id=OfficialCatalog.ProfileId(profile.Key,doc.File),Name=profile.Name,Author="Definitive Randomizer",Description=Description(profile,doc),
            CreatedUtc=ProfileV2.Utc(profile.Stamp),ModifiedUtc=ProfileV2.Utc(profile.Stamp),Generator=new("Definitive Randomizer",profile.Generator),
            Seed=new(DrSeed.Scheme,ProfileV2.PerRun),Operations=ops,Provenance=new("history-v3"),Verifications=[],
        };
        var derived=ProfileEditing.Regenerate(renamed,profile.Stamp,()=>0);
        return ProfileV2.Read(ProfileV2.Write(derived with {ModifiedUtc=ProfileV2.Utc(profile.Stamp)}));
    }
    /// <summary>The description of a document: OF-03 as published in P2.2-C/F; the others with their summary and the notes of their generation.</summary>
    internal static string Description(Profile profile,Doc doc)
    {
        bool gen6=doc.Family is "XY" or "ORAS";
        if(profile.Frozen)
            return "Perfil oficial OF-03 ("+string.Join("/",doc.Titles)+"). Aventura aleatoria con progresión de poder, recursos y dificultad (curva Estándar). "+
                (gen6?GenSix+" ":"")+"Semilla nueva en cada ejecución.";
        var notes=profile.Notes.Where(n=>n==GenSix?gen6:!n.Contains("(H-01)")||!gen6);
        return "Perfil oficial "+profile.Key+" ("+string.Join("/",doc.Titles)+"). "+profile.Summary+" "+string.Concat(notes.Select(n=>n+" "))+"Semilla nueva en cada ejecución.";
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
            // P2.4: the inverse type chart is written whole and nothing before it changes the chart: its cells are absolute values, without the
            // game's previous values or the (random) history instances the capture classified it after.
            if(op.Type=="record.edit"&&op.Config["Kind"]?.GetValue<string>()=="typechart")
            {
                var config=(JsonObject)op.Config.DeepClone();
                foreach(var e in config["Edits"]!.AsArray())e!.AsObject().Remove("Previous");
                config.Remove("AfterRandom");config["Classification"]="absolute";config["RequiresPreconditions"]=false;
                return op with {Config=config};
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
        foreach(var op in d.Operations)Scan(WithoutCapSummary(op),op.Type,found);
        return found;
    }
    /// <summary>
    /// USUM Player Level Caps record, beside the checkpoint table of <c>Settings.Table</c> (Progressive's researched save checkpoints and the
    /// caps), the same table as one line in <c>Parameters.Flags</c>. That line is configuration only when it is exactly the table written as
    /// <c>Kind/FlagOffset/FlagBit/LvCap</c>: then it is not scanned as a long text (P2.2-I); otherwise it is.
    /// </summary>
    private static JsonNode? WithoutCapSummary(ProfileV2Operation op)
    {
        if(op.Type!="patch.player-level-caps"||op.Config["Parameters"]?["Flags"] is not JsonValue flags||!flags.TryGetValue(out string? line)||
           op.Config["Settings"]?["Table"]?["Entries"] is not JsonArray entries)return op.Config;
        string expected;
        try{expected=string.Join(";",entries.Select(e=>$"{(pk3DS.Core.Modding.Research.LevelCapConditionKind)e!["Kind"]!.GetValue<int>()}/{e["FlagOffset"]!.GetValue<int>():X4}/{e["FlagBit"]!.GetValue<int>():X4}/Lv{e["Cap"]!.GetValue<int>()}"));}
        catch(Exception e)when(e is InvalidOperationException or FormatException or NullReferenceException){return op.Config;}
        if(line!=expected)return op.Config;
        var config=(JsonObject)op.Config.DeepClone();((JsonObject)config["Parameters"]!).Remove("Flags");
        return config;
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
