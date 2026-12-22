using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Switch;

/// <summary>
/// The Sword/Shield family of the official catalog (OF-01 to OF-08; the inverse profiles need a type chart editor that SWSH lacks). One
/// document per profile serves both editions: every option is edition-neutral and the engines choose the tables of the open game. The
/// documents are built from options only, with no extraction, so the runner rebuilds them and compares the bytes of the repository. The
/// 3DS documents and their manifest entries are copied as they are: this tool never authors them (see <see cref="OfficialCatalogAuthoring"/>).
/// </summary>
internal static class SwitchOfficialAuthoring
{
    internal const string CatalogVersion="2026.12-of10",MinApp="1.1.0-preview.8",Family=SwitchProfiles.Family;
    private static readonly DateTime Stamp=new(2026,12,22,0,0,0,DateTimeKind.Utc);

    /// <summary>Gym leaders and rivals/other bosses, as <see cref="SwordShieldProject.TrainerKind"/> classifies them in both editions (checked by the real probe).</summary>
    internal static readonly int[] Bosses=[32,36,37,66,77,78,107,108,109,110,111,112,135,136,144,146,147,148,164,210,211,212,213,217,218,219,220,258,259,260,261,262,263,264,265,266,267,288,289,293,344,345,346,347,348,349,357,358,363,364,365,387,388,389,390,391,392,393,394,395,413];
    internal static readonly int[] Important=[4,5,6,7,8,9,121,122,123,124,125,126,127,128,129,130,131,132,133,134,138,143,145,149,153,154,155,156,157,158,175,189,190,191,192,193,195,196,197,198,199,202,203,204,214,215,216,221,222,223,224,225,226,227,228,229,230,231,232,233,234,235,236,237,238,239,240,248,249,250,251,252,253,254,255,256,257,268,269,312,313,314,315,316,317,318,319,320,321,322,323,328,329,330,339,340,341,342,343,350,351,352,353,354,355,356,359,360,361,362,368,369,371,372,373,374,375,376,377,378,379,380,381,382,383,384,385,386,396,397,414,415,416,417,418,419,420,429,430,431,432,433,434];
    private static int[] BossesAndImportant=>[..Bosses.Concat(Important).Order()];
    /// <summary>The nine story milestones with the leaders of both editions, and the highest level of each team (the caps of the chronology).</summary>
    internal static readonly (int[] Trainers,int Cap)[] Milestones=[([32],20),([36],24),([37],27),([77,78],36),([108],38),([135,136],42),([107],46),([144],48),([149],65)];

    /// <summary>One operation. <see cref="Addon"/> null is the default selection; <see cref="VariantOf"/> is the slot it replaces when its add-on is chosen (D-05).</summary>
    internal sealed record Op(string Slot,string Title,string Kind,JsonNode Parameters,string? Addon=null,string? VariantOf=null);
    internal sealed record Def(string Key,string Summary,string[] Missing,Op[] Operations,string[]? Warnings=null)
    {
        internal string File=>Key+"."+Family+".drprofile.json";
    }

    // ---- operations ---------------------------------------------------------------------------------------------------------

    private static Op Data(string slot,string title,SwordShieldDataSection section,SwordShieldDataOptions options)=>new(slot,title,"data.random",JsonSerializer.SerializeToNode(new SwitchDataReplay(section,options,null,null))!);
    private static Op Play(string slot,string title,SwordShieldGameplayOptions options)=>new(slot,title,"gameplay.random",JsonSerializer.SerializeToNode(options)!);
    private static readonly SwordShieldFormOptions Forms=new();
    private static readonly SwordShieldSpeciesFilter NoLegends=new(Legends:false,Mythicals:false);

    private static Op RemoveTrade=>Data("remove-trade","Evoluciones sin intercambio",SwordShieldDataSection.Evolutions,new(0){Evolution=new(Operation:3)});
    private static Op OpenTrades=>new("trades-accept-any","Intercambios que aceptan cualquier Pokémon","runtime.trade-any",JsonSerializer.SerializeToNode(new SwitchTradeAnyReplay(true))!);
    private static Op Machines=>Data("machine-compatibility","Compatibilidad de MT, DT y tutores con los movimientos aprendidos",SwordShieldDataSection.Machines,new(0){Machines=new(Sanity:true,Follow:true,TutorSanity:true,TutorFollow:true)});
    private static Op FieldItems=>Play("field-items","Objetos y MT del suelo",new(0,VisibleItems:true,HiddenItems:true){FieldTms=true});
    private static Op Shops(string slot,string title,bool special,bool banCapsule)=>Data(slot,title,SwordShieldDataSection.Shops,new(0,SpecialShopsOnly:special){Shops=new(true,true,banCapsule)});

    /// <summary>Static battles, gifts and trades: similar BST, legendaries only for legendaries, basic starters, story legendaries kept (P09).</summary>
    private static IEnumerable<Op> Events(bool chaos=false)
    {
        var e=chaos?new SwordShieldEventOptions(Legends:true,Mythicals:false,NoLegendGifts:true){Forms=Forms,ProtectStoryLegends=true}:
            new SwordShieldEventOptions(Legends:false,Mythicals:false,SimilarBst:true,BstTolerance:30,LegendToLegend:true,NoLegendGifts:true,BasicStarter:true){Forms=Forms,ProtectStoryLegends=true};
        yield return Data("statics","Pokémon estáticos",SwordShieldDataSection.Statics,new(0){Event=e});
        yield return Data("gifts","Pokémon regalados e iniciales",SwordShieldDataSection.Gifts,new(0){Event=e});
        yield return Data("trades","Intercambios del juego",SwordShieldDataSection.Trades,new(0){Event=e});
    }
    private static SwordShieldBstRange[] Ranges(OfficialCatalogAuthoring.Curve c)
    {
        var d=SwordShieldBstRange.Defaults;
        // As the 3DS profiles (P2.2-F): the Standard curve keeps the editors' first three rows and writes the calibrated last three.
        (int Min,int Max)[] rows=c.Bst?.Select(b=>(b.MinBst,b.MaxBst)).ToArray()??[..d.Take(3).Select(r=>(r.MinBst,r.MaxBst)),(320,500),(380,560),(420,680)];
        return d.Select((r,i)=>r with{MinBst=rows[i].Min,MaxBst=rows[i].Max}).ToArray();
    }
    private static Op Wild(OfficialCatalogAuthoring.Curve c)=>Play("wild","Salvajes con BST progresivo",new(0,VisibleEncounters:true,HiddenEncounters:true){SpeciesFilter=NoLegends,Forms=Forms,ProgressiveBst=true,BstRanges=Ranges(c)});
    private static Op WildSimilar=>Play("wild","Salvajes de BST similar",new(0,VisibleEncounters:true,HiddenEncounters:true){SpeciesFilter=NoLegends,Forms=Forms});
    private static Op Raids(string? addon,bool rewards)=>Play("raids",rewards?"Incursiones Dinamax y sus recompensas":"Incursiones Dinamax",new(0){Raids=new(),RaidRewards=rewards?new():null}) with{Addon=addon};
    private static Op Adventures(string? addon)=>Play("dynamax-adventures","Aventuras Dinamax",new(0){Adventures=new()}) with{Addon=addon};

    /// <summary>Every option of the 3DS trainer view off; each profile turns on its own.</summary>
    private static readonly SwordShieldTrainerExtras Plain=new(MaxIVs:false,RandomAbilities:false,RandomItems:false,NoFixedDamage:false,MaxAI:false,RandomShinies:false);
    /// <summary>
    /// Nearly every trainer Pokémon of SWSH carries four explicit moves, which would stay those of the original species. A minimum power of 1
    /// makes the engine take the moves from the new species' own list (status moves allowed) in every category; the better movesets add to it.
    /// </summary>
    private static readonly SwordShieldTrainerOptions OwnMoves=new(){MinMovePower=1};
    private static SwordShieldGameplayOptions Trainers(SwordShieldTrainerOptions rules,SwordShieldTrainerExtras extras,bool species=true)=>
        new(0,Trainers:true){RandomizeTrainerSpecies=species,TrainerRules=rules,TrainerExtras=extras,SpeciesFilter=NoLegends,Forms=Forms};
    private static SwordShieldTrainerOptions Quality(SwordShieldTrainerOptions rules,int[]? strong,int[]? better,int[]? smart,int mode)=>
        rules with{StrongestAttackStat=true,StrongScope=strong,BetterMovesets=true,IncludeMachines=true,BetterScope=better,SmartItems=true,SmartItemScope=smart,SmartItemMode=mode};

    // ---- profiles -----------------------------------------------------------------------------------------------------------

    private const string Runtime="Los límites de nivel y la experiencia usan el módulo de ejecución PokeFeur: el mod se exporta solo para Ryujinx y la configuración se copia aparte a la SD. Con Atmosphère elige «Sin módulo de ejecución».";
    private const string TradePatch="Los intercambios abiertos usan un parche del ejecutable para la versión 1.3.2, comprobado por análisis de archivos.";
    private static readonly string[] QolMissing=["Objetos persistentes (Persistent Items)","Caramelo Raro reutilizable","Eclosión rápida"];
    private static readonly string[] ProgressiveMissing=["Potencia progresiva en los movimientos por nivel",..QolMissing];
    private static Op RuntimeOptions(string title,double exp)=>new("player-level-caps",title,"runtime.options",JsonSerializer.SerializeToNode(new PokeFeurOptions{Seed=0,Caps=true,CapMode=PokeFeurCapMode.StoryGymLeague,CapsFromTrainers=true,ExpRuntime=exp!=1,ExpMultiplier=exp})!);

    /// <summary>OF-03 and its Nuzlocke variants, in the order a recipe requires: random data and world first, executable and runtime last.</summary>
    private static Op[] Progressive(OfficialCatalogAuthoring.Curve c,SwordShieldTrainerOptions rules,SwordShieldTrainerExtras extras,bool banCapsule,Op[] runtime)=>
    [
        RemoveTrade,
        Data("level-up","Movimientos por nivel",SwordShieldDataSection.Learnsets,new(0){LearnStabPercent=50,LearnStartWithFour=true,LearnSpreadTo=60,LearnExcludeFixedDamage=true}),
        Data("egg-moves","Movimientos huevo",SwordShieldDataSection.EggMoves,new(0){EggMoves=new(Expand:false,Stab:true,StabPercent:50)}),
        Machines,
        ..Events(),
        Wild(c),
        Play("trainers","Entrenadores con BST, niveles y potencia progresivos",Trainers(rules with{StoryScaling=true,StoryGap=c.PreviousGap},extras with{ForceFullyEvolved=true}) with
            {ProgressiveBst=true,BstRanges=Ranges(c),MovePower=new(OfficialCatalogAuthoring.PowerTable(c),true)}),
        Shops("shops","Tiendas especiales",true,banCapsule),
        FieldItems,
        Raids("raids",true),
        Adventures("dynamax-adventures"),
        OpenTrades,
        ..runtime,
    ];
    /// <summary>D-05: the runtime is the base and its removal the option, so the same profile can also be exported for Atmosphère.</summary>
    private static Op[] DefaultRuntime(string title,double exp)=>[RuntimeOptions(title,exp),new("no-runtime","Sin módulo de ejecución","runtime.remove",JsonValue.Create(true),"no-runtime","player-level-caps")];

    private static Op[] Classic(bool metronome)
    {
        var trainers=Trainers(OwnMoves,new());
        return
        [
            ..metronome?new[]{Data("metronome","Movimientos en modo Metrónomo",SwordShieldDataSection.Moves,new(0){Metronome=true})}:[],
            RemoveTrade,
            ..metronome?new[]{Data("level-up-metronome","Movimientos por nivel: solo Metrónomo",SwordShieldDataSection.Learnsets,new(0){Metronome=true})}:[],
            WildSimilar,
            ..Events(),
            Play("trainers",metronome?"Entrenadores de BST similar con Metrónomo":"Entrenadores de BST similar",trainers),
            ..metronome?[]:new[]{FieldItems},
            Raids(null,false),
            ..metronome?[]:new[]{Adventures("dynamax-adventures")},
        ];
    }

    private static Op[] Competitive()
    {
        var rules=Quality(new(),null,null,null,2);var extras=new SwordShieldTrainerExtras(SixPokemon:true,RandomAbilities:false,RandomItems:false);
        return
        [
            RemoveTrade,Wild(OfficialCatalogAuthoring.Standard),
            Play("trainers","Entrenadores competitivos con sus especies originales",Trainers(rules,extras,species:false)),
            Play("trainers-random","Entrenadores competitivos con especies aleatorias",Trainers(rules,extras)) with{Addon="random-species",VariantOf="trainers"},
            Raids("raids",true),Adventures("dynamax-adventures"),OpenTrades,
        ];
    }

    private static Op[] Chaos()=>
    [
        Data("moves","Tipo y categoría de los movimientos",SwordShieldDataSection.Moves,new(0){ClassicMoves=true}),
        new("personal","Estadísticas, tipos, habilidades y objetos de los Pokémon","personal.random",JsonSerializer.SerializeToNode(new SwordShieldRandomOptions(0,true,true){StatVariation=true,Deviation=50,SingleTypeChance=40,HeldItems=true,EggGroups=true,BanTrappingAbilities=true})!),
        RemoveTrade,
        Data("evolutions","Evoluciones",SwordShieldDataSection.Evolutions,new(0){Evolution=new(Operation:1,Legends:false,Mythicals:false)}),
        Data("level-up","Movimientos por nivel",SwordShieldDataSection.Learnsets,new(0){LearnStabPercent=25,LearnStartWithFour=true,LearnExcludeFixedDamage=true}),
        Data("egg-moves","Movimientos huevo",SwordShieldDataSection.EggMoves,new(0){EggMoves=new(Expand:false,Stab:false)}),
        Data("machine-compatibility","Compatibilidad de MT, DT y tutores",SwordShieldDataSection.Machines,new(0){Machines=new(Random:true,Sanity:true,Follow:true,TutorSanity:true,TutorFollow:true)}),
        ..Events(chaos:true),
        Play("wild","Salvajes",new(0,VisibleEncounters:true,HiddenEncounters:true,SimilarBst:false){SpeciesFilter=new(Mythicals:false),Forms=Forms}),
        Play("trainers","Entrenadores",Trainers(OwnMoves,new()) with{SimilarBst=false,SpeciesFilter=new(Mythicals:false)}),
        Shops("shops","Todas las tiendas",false,false),
        FieldItems,
        Raids(null,true) with{Parameters=JsonSerializer.SerializeToNode(new SwordShieldGameplayOptions(0){Raids=new(SimilarBst:false),RaidRewards=new()})!},
        Adventures(null) with{Parameters=JsonSerializer.SerializeToNode(new SwordShieldGameplayOptions(0){Adventures=new(SimilarBst:false)})!},
    ];

    /// <summary>Add-ons every profile has: trainers without Dynamax after the trainer operation, and no affection in battle at the end.</summary>
    private static Op[] WithCommonAddons(Op[] operations)
    {
        int at=Array.FindLastIndex(operations,o=>o.Slot.StartsWith("trainers",StringComparison.Ordinal))+1;
        return
        [
            ..operations.Take(at),
            Play("no-dynamax","Entrenadores sin Dinamax ni Gigamax",Trainers(new(),Plain with{NoDynamax=true},species:false)) with{Addon="no-dynamax"},
            ..operations.Skip(at),
            new("no-affection","Sin mecánica de afecto en combate","runtime.affection",JsonSerializer.SerializeToNode(new SwitchAffectionReplay(true))!,"no-affection"),
        ];
    }

    private static readonly SwordShieldTrainerExtras Improved=new();
    internal static readonly Def[] Profiles=[..new Def[]
    {
        new("OF-01","La aventura original sin evolución por intercambio, con intercambios que aceptan cualquier Pokémon y movimientos mejorados para los líderes de gimnasio. No cambia ninguna especie.",QolMissing,
            [RemoveTrade,Play("trainers","Movimientos mejorados de los líderes",Trainers(new(){BetterMovesets=true,IncludeMachines=true,BetterScope=Bosses},Plain with{NoFixedDamage=true},species:false)),OpenTrades],[TradePatch]),
        new("OF-02","Randomizer clásico: salvajes, estáticos, regalos, intercambios, incursiones y entrenadores con especies aleatorias de BST similar, con objetos y MT del suelo aleatorios. Sin progresión ni mejoras de calidad de vida.",[],Classic(false)),
        new("OF-03","Randomización progresiva: el BST de salvajes y entrenadores, los niveles de los entrenadores según la historia y la potencia de sus movimientos crecen con la aventura. Los rivales y jefes tienen mejores movimientos y objetos, y seis Pokémon.",ProgressiveMissing,
            Progressive(OfficialCatalogAuthoring.Standard,Quality(OwnMoves,BossesAndImportant,BossesAndImportant,BossesAndImportant,1),Improved with{SixPokemon=true,EvolveLevel=45},false,
                [RuntimeOptions("Límites de nivel del jugador",1) with{Addon="runtime-caps"}]),[TradePatch]),
        new("OF-04","Definitive Progressive para Nuzlocke (curva Suave): límites de nivel del jugador iguales a los de los jefes, experiencia al 150 % y movimientos y objetos de entrenador mejorados solo en los líderes.",ProgressiveMissing,
            Progressive(OfficialCatalogAuthoring.Soft,Quality(OwnMoves,BossesAndImportant,Bosses,Bosses,1),Improved with{EvolveLevel=45},false,DefaultRuntime("Límites de nivel del jugador y experiencia al 150 %",1.5)),[Runtime,TradePatch]),
        new("OF-05","Definitive Progressive para Nuzlocke exigente (curva Exigente): entrenadores un 10 % más fuertes con IV e IA máximos, seis Pokémon para rivales y jefes, movimientos y objetos mejorados en todas las categorías, límites de nivel iguales a los de los jefes y sin Cápsula Habilidad en las tiendas especiales.",ProgressiveMissing,
            Progressive(OfficialCatalogAuthoring.Hard,Quality(OwnMoves,null,null,null,2) with{LevelPercent=OfficialCatalogAuthoring.Hard.LevelBoost,
                Levels=Milestones.SelectMany(m=>m.Trainers.Select(t=>new SwordShieldTrainerLevel(t,Boosted(m.Cap)))).ToArray()},Improved with{SixPokemon=true,EvolveLevel=35},true,DefaultRuntime("Límites de nivel del jugador",1)),[Runtime,TradePatch]),
        new("OF-06","Entrenadores con sus especies originales y movimientos, objetos y estadísticas de nivel competitivo en todas las categorías, IV e IA máximos y seis Pokémon para rivales y jefes; salvajes progresivos (curva Estándar), evoluciones sin intercambio e intercambios abiertos.",[],Competitive(),[TradePatch]),
        new("OF-07","Todo aleatorio: tipos y categorías de movimientos, estadísticas, tipos, habilidades y compatibilidades de los Pokémon, evoluciones, movimientos por nivel y huevo, salvajes, estáticos, regalos, intercambios, entrenadores, tiendas, objetos y MT del suelo, incursiones y Aventuras Dinamax. Conserva las protecciones de la historia.",[],Chaos()),
        new("OF-08","Todos los movimientos son Metrónomo (los demás quedan sin PP) sobre especies aleatorias de BST similar en salvajes, estáticos, regalos, intercambios, incursiones y entrenadores.",[],Classic(true)),
    }.Select(d=>d with{Operations=WithCommonAddons(d.Operations)})];
    internal static int Boosted(int cap)=>(int)Math.Round(cap*OfficialCatalogAuthoring.Hard.LevelBoost/100.0,MidpointRounding.AwayFromZero);

    private static readonly OfficialAddon[] Addons=
    [
        new("no-affection","Sin afecto en combate",[Family],[],["Quita del combate los efectos del afecto (aguantar, curarse, esquivar y críticos). Es un parche del ejecutable para la versión 1.3.2, comprobado por análisis de archivos y todavía sin confirmar en juego."]),
        new("no-dynamax","Entrenadores sin Dinamax ni Gigamax",[Family],[],["Ningún entrenador usa Dinamax ni Gigamax. El jugador y las incursiones no cambian."]),
        new("raids","Incursiones y recompensas aleatorias",[Family],[],[]),
        new("dynamax-adventures","Aventuras Dinamax aleatorias",[Family],[],["Los legendarios del final de cada Aventura no cambian."]),
        new("runtime-caps","Límites de nivel del jugador",[Family],[],["Límites de nivel iguales a los de los jefes. Usan el módulo de ejecución PokeFeur: el mod se exporta solo para Ryujinx y la configuración se copia aparte a la SD."]),
        new("no-runtime","Sin módulo de ejecución (Atmosphère)",[Family],[],["Quita los límites de nivel del jugador y los cambios de experiencia, para poder exportar el mod con el formato de Atmosphère."]),
    ];

    // ---- documents and manifest ---------------------------------------------------------------------------------------------

    internal static (byte[] Bytes,OfficialDocumentEntry Entry) Build(Def def,string name)
    {
        string Id(string slot)=>OfficialCatalog.OperationId(def.Key,slot);
        var contracts=SwitchProfiles.Contracts().ToDictionary(c=>c.Id,StringComparer.Ordinal);
        string[] Conflicts(Op op)=>[..(op.VariantOf is {} b?[b]:Array.Empty<string>()).Concat(def.Operations.Where(o=>o.VariantOf==op.Slot).Select(o=>o.Slot)).Select(Id)];
        var operations=def.Operations.Select(op=>
        {
            var contract=contracts[SwitchProfiles.Prefix+op.Kind];bool seeded=contract.RngModes.Contains(ProfileOperationRegistry.RngDerived);
            return new ProfileV2Operation(Id(op.Slot),contract.Id,contract.Type.Algorithm,op.Title,new JsonObject{["parameters"]=op.Parameters.DeepClone()},
                new(seeded?ProfileOperationRegistry.RngDerived:ProfileOperationRegistry.RngNone),[],[],[],Conflicts(op),[],new("complete",[]),new(seeded?"seeded":"exact"),"");
        }).ToArray();
        string now=ProfileV2.Utc(Stamp);var spec=ProfileV2.Platforms[SwitchProfiles.Platform][Family];
        var d=new ProfileV2Document(ProfileV2.Format,ProfileV2.Version,OfficialCatalog.ProfileId(def.Key,def.File),name,"Definitive Randomizer",
            "Perfil oficial "+def.Key+" (Espada/Escudo). "+def.Summary+" Semilla nueva en cada ejecución.",now,now,new("Definitive Randomizer",CatalogVersion),
            new(SwitchProfiles.Platform,Family,spec.Generation,spec.Games),new(MinApp,[]),new(pk3DS.Core.Randomizers.DrSeed.Scheme,ProfileV2.PerRun),operations,[],new("complete",[]),new("none"),new("profile-v2"),[],new("","",""));
        byte[] bytes=ProfileV2.Write(d);
        var entry=new OfficialDocumentEntry(def.File,Convert.ToHexString(SHA256.HashData(bytes)),spec.Games,[..def.Operations.Where(o=>o.Addon is null).Select(o=>Id(o.Slot))],
            [..def.Operations.Where(o=>o.Addon is not null&&o.VariantOf is null).GroupBy(o=>o.Addon!).Select(g=>new OfficialAddonOperations(g.Key,[..g.Select(o=>Id(o.Slot))]))],
            [..def.Operations.Where(o=>o.VariantOf is not null).GroupBy(o=>o.VariantOf!).Select(g=>new OfficialVariantSlot(Id(g.Key),[..g.Select(o=>new OfficialVariant([o.Addon!],Id(o.Slot)))]))]);
        return (bytes,entry);
    }

    /// <summary>The manifest with the SWSH family rebuilt. Everything of the 3DS families stays as it is; an earlier SWSH family is replaced.</summary>
    internal static (OfficialCatalogManifest Manifest,Dictionary<string,byte[]> Documents) Compose(OfficialCatalogManifest current,string appVersion)
    {
        var documents=new Dictionary<string,byte[]>(StringComparer.Ordinal);
        var profiles=current.Profiles.Select(p=>
        {
            var families=p.Families.Where(f=>f.Family!=Family).ToArray();
            var addons=p.Addons.Where(a=>a.Families.Any(f=>f!=Family)).Select(a=>a with{Families=[..a.Families.Where(f=>f!=Family)]}).ToArray();
            if(Profiles.SingleOrDefault(d=>d.Key==p.Key) is not {} def)return p with{Families=families,Addons=addons};
            var (bytes,entry)=Build(def,p.Name);documents.Add(def.File,bytes);
            var used=def.Operations.Select(o=>o.Addon).OfType<string>().ToHashSet(StringComparer.Ordinal);
            return p with
            {
                Families=[..families,new OfficialFamilyEntry(Family,def.Missing.Length==0?OfficialCatalog.Complete:OfficialCatalog.Reduced,def.Missing,[entry],def.Warnings??[])],
                // An add-on both platforms share (random-species) only gains the family; the others are its own.
                Addons=[..addons.Select(a=>used.Contains(a.Key)?a with{Families=[..a.Families,Family]}:a),..Addons.Where(a=>used.Contains(a.Key))],
            };
        }).ToArray();
        return (current with{CatalogVersion=CatalogVersion,AppVersion=appVersion,Profiles=profiles},documents);
    }

    internal static OfficialCatalogManifest ReadManifest(string folder)=>JsonSerializer.Deserialize<OfficialCatalogManifest>(File.ReadAllBytes(Path.Combine(folder,OfficialCatalog.ManifestFile)),ProfileV2.Options)!;

    /// <summary><c>--swsh-official-author &lt;catálogo&gt; &lt;salida nueva&gt;</c>: a whole catalog folder with the SWSH family rebuilt and the 3DS documents copied byte for byte.</summary>
    internal static int Run(string folder,string output)
    {
        if(Directory.Exists(output)&&Directory.EnumerateFileSystemEntries(output).Any())throw new IOException("Usa una carpeta nueva: "+output);
        Directory.CreateDirectory(output);var current=ReadManifest(folder);var (manifest,documents)=Compose(current,OfficialCatalog.CurrentAppVersion);
        foreach(var entry in manifest.Profiles.SelectMany(p=>p.Families).Where(f=>f.Family!=Family).SelectMany(f=>f.Documents))File.Copy(Path.Combine(folder,entry.File),Path.Combine(output,entry.File));
        foreach(var p in documents)File.WriteAllBytes(Path.Combine(output,p.Key),p.Value);
        File.WriteAllBytes(Path.Combine(output,OfficialCatalog.ManifestFile),JsonSerializer.SerializeToUtf8Bytes(manifest,ProfileV2.Options));
        var catalog=OfficialCatalog.Load(output);
        Console.WriteLine($"Catalog {manifest.CatalogVersion} for {manifest.AppVersion}: {catalog.Documents.Count} documents, {documents.Count} of Sword/Shield ("+string.Join(", ",documents.Select(p=>p.Key+" "+p.Value.Length))+").");
        return 0;
    }

    /// <summary>The repository catalog: its SWSH family is exactly what this file authors, and the 3DS families keep the published bytes.</summary>
    internal static void Check(Action<bool,string> check)
    {
        string folder=OfficialCatalogRuntimeChecks.CatalogFolder()!;var manifest=ReadManifest(folder);var (again,documents)=Compose(manifest,manifest.AppVersion);
        check(JsonSerializer.Serialize(again,ProfileV2.Options)==JsonSerializer.Serialize(manifest,ProfileV2.Options)&&documents.Count==8&&documents.All(p=>File.ReadAllBytes(Path.Combine(folder,p.Key)).AsSpan().SequenceEqual(p.Value)),
            "SwshOfficial_TheRepositoryCatalogIsTheAuthoredOne");
        // The 3DS documents of 2026.12-of09, byte for byte: SHA-256 over «file sha256» lines in manifest order.
        var published=manifest.Profiles.SelectMany(p=>p.Families).Where(f=>f.Family!=Family).SelectMany(f=>f.Documents).ToArray();
        string digest=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n",published.Select(e=>e.File+" "+Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder,e.File)))))))));
        check(digest==PublishedDigest,"SwshOfficial_The3dsDocumentsKeepTheirPublishedBytes ("+published.Length+", "+digest+")");
        var catalog=OfficialCatalog.Load(folder);
        foreach(string edition in new[]{"SW","SH"})
            foreach(var def in Profiles)
            {
                var keys=catalog.Manifest.Profiles.Single(p=>p.Key==def.Key).Addons.Where(a=>a.Families.Contains(Family)).Select(a=>a.Key).ToArray();
                var combos=Enumerable.Range(0,1<<keys.Length).Select(m=>keys.Where((_,i)=>(m>>i&1)==1).ToArray()).ToArray();
                bool ok=combos.All(c=>{var s=catalog.Select(def.Key,Family,SwitchProfiles.TitleIdOf(edition),c);return s.Title==edition&&s.Entry.File==def.File&&Ordered(s);});
                check(ok,"SwshOfficial_"+def.Key+"_"+edition+"_EveryAddonCombinationIsARecipe ("+combos.Length+")");
            }
        check(catalog.Manifest.Profiles.Where(p=>p.Key is "OF-09" or "OF-10").All(p=>p.Families.All(f=>f.Family!=Family)),"SwshOfficial_InverseProfilesAreNotOffered");
    }
    /// <summary>SHA-256 of the names and fingerprints of the 3DS documents published with 2026.12-of09.</summary>
    internal const string PublishedDigest="C5B622A5719311384ECDE87E8D748C45678CED7B948E8A3074C2D21B95481576";
    /// <summary>The phases a SwitchGlobal recipe requires: random, then manual, then runtime.</summary>
    private static bool Ordered(OfficialSelection s)
    {
        var phases=s.Document.Operations.Where(o=>s.Selection.Contains(o.Id)).Select(o=>o.Type.StartsWith("nx.runtime.",StringComparison.Ordinal)?2:o.Type.EndsWith(".manual",StringComparison.Ordinal)?1:0).ToArray();
        return phases.SequenceEqual(phases.Order());
    }
}
