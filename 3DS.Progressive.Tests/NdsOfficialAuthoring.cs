using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core.NDS;
using pk3DS.Core.Randomizers;
using ThreeDS.Progressive.Services;
using ThreeDS.Progressive.Services.Nds;

/// <summary>
/// The Nintendo DS families of the official catalog (OF-01 to OF-10), and the one of Brilliant Diamond and Shining Pearl (OF-01 to OF-08), which
/// are read and changed by the same engine. Each game is a family with its own document; those two share theirs. As the Sword/Shield ones (<see cref="SwitchOfficialAuthoring"/>), they are built from options
/// and from the story chronology only, with no ROM, so the runner rebuilds them and compares the bytes of the repository.
/// </summary>
internal static class NdsOfficialAuthoring
{
    internal const string CatalogVersion="2026.12-of13",MinApp="1.1.0-preview.11";
    private static readonly DateTime Stamp=new(2026,12,22,0,0,0,DateTimeKind.Utc);
    // A romhack without a story chronology has no official profiles yet.
    internal static readonly string[] Families=[..ProfileV2.Platforms[NdsProfiles.Platform].Keys.Where(g=>NdsProfiles.OfficialFamily(g)==g),NdsProfiles.BdspFamily];
    private static bool Bdsp(string game)=>game==NdsProfiles.BdspFamily;
    private static (int Generation,string[] Games) Spec(string game)=>ProfileV2.Platforms[NdsProfiles.PlatformOf(game)][game];
    internal static string StoryKey(string game)=>NdsProfiles.StoryKeyOf(game);

    internal sealed record Op(string Slot,string Title,JsonObject Parameters,string? Addon=null,string? VariantOf=null);
    internal sealed record Def(string Key,string Game,string Summary,string[] Missing,Op[] Operations,string[] Warnings)
    {
        internal string File=>Key+"."+Game+".drprofile.json";
    }

    // ---- operations ---------------------------------------------------------------------------------------------------------

    private static JsonNode Json<T>(T options)=>JsonSerializer.SerializeToNode(options,NdsProject.RecipeJson)!;
    private static Op Data(string slot,string title,NdsSection section,NdsDataOptions options)=>new(slot,title,new(){["Kind"]="Data",["Section"]=section.ToString(),["Action"]=title,["Options"]=Json(options)});
    private static Op Species(string slot,string title,Gen5RandomizerOptions options)=>new(slot,title,new(){["Kind"]="Species",["Action"]=title,["Options"]=Json(options)});
    private static Op Trainers(string slot,string title,Gen5RandomizerOptions species,NdsTrainerOptions tools)=>new(slot,title,new(){["Kind"]="Trainers",["Action"]=title,["Options"]=Json(species),["Tools"]=Json(tools)});
    private static Op Tweaks(string slot,string title,NdsTweakOptions options)=>new(slot,title,new(){["Kind"]="Tweaks",["Options"]=Json(options)});

    private static readonly Gen5RandomizerOptions NoLegends=new(0){BanGameLegends=true,BanMythicals=true};
    private static Gen5RandomizerOptions Progressive(OfficialCatalogAuthoring.Curve c)
    {
        var d=Gen5BstRange.Defaults;
        // As the 3DS and Switch profiles (P2.2-F): the Standard curve keeps the editors' first three rows and writes the calibrated last three.
        (int Min,int Max)[] rows=c.Bst?.Select(b=>(b.MinBst,b.MaxBst)).ToArray()??[..d.Take(3).Select(r=>(r.MinBst,r.MaxBst)),(320,500),(380,560),(420,680)];
        return NoLegends with{BstRanges=d.Select((r,i)=>r with{MinBst=rows[i].Min,MaxBst=rows[i].Max}).ToArray()};
    }
    private static Op RemoveTrade=>Data("remove-trade","Evoluciones sin intercambio",NdsSection.Evolutions,new(0){RemoveTradeEvolutions=true});
    private static Op Starters=>Species("starters","Iniciales de tres etapas",NoLegends with{Starters=Gen5StarterMode.Random,ThreeStageStarters=true});
    private static Op FieldItems=>Species("field-items","Objetos del suelo barajados",new(0){FieldItems=Gen5ItemMode.Shuffle});
    /// <summary>Fixed encounters and trades: similar BST, and legendaries only for legendaries, so the story ones stay legendary.</summary>
    private static IEnumerable<Op> Events(bool chaos=false)
    {
        yield return Starters;
        yield return Data("statics","Pokémon estáticos y regalados",NdsSection.Statics,new(0){Statics=NdsStaticMode.Random,StaticBanMythicals=true,StaticSimilarBst=!chaos,StaticLegendToLegend=true});
        yield return Data("trades","Pokémon de los intercambios del juego",NdsSection.Trades,new(0){TradeGiven=true});
    }
    private static IEnumerable<Op> Compatibility(string game)
    {
        yield return Data("machine-compatibility","Compatibilidad de MT con los movimientos aprendidos",NdsSection.Machines,new(0){MachineSanity=true,MachineFollowEvolutions=true});
        if(HasTutors(game))yield return Data("tutor-compatibility","Compatibilidad de los tutores con los movimientos aprendidos",NdsSection.Tutors,new(0){TutorSanity=true,TutorFollowEvolutions=true});
    }
    internal static bool HasTutors(string game)=>game is "PT" or "HG" or "W2";
    private static bool Gen4(string game)=>Spec(game).Generation==4;

    private static readonly NdsTrainerCategories All=new(),BossesAndImportant=new(){Normal=false},Bosses=new(){Normal=false,Important=false};
    /// <summary>The trainer extras every random profile has: maximum IVs and AI, useful random items, and the moves of the new species at its level.</summary>
    private static NdsTrainerOptions Improved(string game)=>new(0){BanGameLegends=true,BanMythicals=true,Moves=NdsTrainerMoveMode.LevelUp,NoFixedDamage=true,MaxIvs=true,MaxAi=true,RandomAbilities=!Gen4(game),Items=NdsTrainerItemMode.Random,BanBadItems=true};
    private static NdsTrainerOptions Quality(NdsTrainerOptions rules,NdsTrainerCategories strong,NdsTrainerCategories better,NdsTrainerCategories smart,int quality)=>
        rules with{StrongestStat=true,StrongStatFor=strong,BetterMovesets=true,BetterFor=better,SmartItems=true,SmartItemsFor=smart,SmartQualityNormal=quality,SmartQualityImportant=quality,SmartQualityBoss=quality};

    /// <summary>
    /// The levels first, in their own operation, so the species, the forced evolutions and the moves after it follow the new levels. With a boost,
    /// each leader and the Champion gets the boosted cap of the chronology, and the Elite Four that cap plus their order; the rest climb towards them.
    /// </summary>
    private static Op Levels(string game,OfficialCatalogAuthoring.Curve c)
    {
        NdsTrainerLevelCap[] caps=c.LevelBoost==0?[]:[..TrainerStoryProfile.Load(StoryKey(game))!.Stages.SelectMany(s=>s.Milestones.Select((id,i)=>
            new NdsTrainerLevelCap(id,Math.Min(100,SwitchOfficialAuthoring.Boosted(s.BaseCap)+(s.Milestones.Count==4?i:0)),false)))];
        return Trainers("trainer-levels","Niveles de los entrenadores según la historia",new(0),new(0){ScaleBetweenCaps=true,StoryScaling=true,CapGap=c.PreviousGap,LevelCaps=caps});
    }
    private static Op[] ProgressiveOps(string game,OfficialCatalogAuthoring.Curve c,NdsTrainerOptions rules,int evolve)=>
    [
        RemoveTrade,
        Data("level-up","Movimientos por nivel",NdsSection.Learnsets,new(0){Learnsets=NdsLearnsetMode.Random,SameTypePercent=50,StartWithFour=true,SpreadLevelsTo=60,ExcludeFixedDamage=true,AllowHmMoves=false,OrderByPower=true,PowerCaps=OfficialCatalogAuthoring.PowerTable(c)}),
        Data("egg-moves","Movimientos huevo",NdsSection.EggMoves,new(0){EggMoves=NdsLearnsetMode.Random,SameTypePercent=50,ExcludeFixedDamage=true,AllowHmMoves=false}),
        ..Compatibility(game),
        ..Events(),
        Species("wild","Salvajes con BST progresivo",Progressive(c) with{Wild=Gen5SpeciesMode.ProgressiveBst}),
        Levels(game,c),
        Trainers("trainers","Entrenadores con BST progresivo",Progressive(c) with{Trainers=Gen5SpeciesMode.ProgressiveBst,ForceFullyEvolvedLevel=evolve},rules with{MovePower=OfficialCatalogAuthoring.PowerTable(c),GuaranteeOffensive=true}),
        FieldItems,
        QualityOfLife,
    ];
    /// <summary>Eggs hatch after one cycle, and every shop with ordinary products sells Rare Candy for 10: the DS form of the reusable one of 3DS.</summary>
    private static Op QualityOfLife=>Tweaks("quality-of-life","Eclosión rápida y Caramelo Raro barato",new(){FastEggHatching=true,CheapRareCandy=true});
    private static Op[] VanillaPlus=>[RemoveTrade,Trainers("trainers","Movimientos mejorados de los líderes",new(0),new(0){BetterMovesets=true,BetterFor=Bosses,NoFixedDamage=true}),QualityOfLife];
    /// <summary>The inverse type chart: nothing else reads it, so its place does not change any result.</summary>
    private static Op Inverse=>Tweaks("inverse-types","Tabla de tipos inversa",new(){TypeChart=NdsTypeChartMode.Inverse});
    private static Op[] Classic(string game,bool metronome)=>
    [
        RemoveTrade,
        ..metronome?new[]{Data("level-up-metronome","Movimientos por nivel: solo Metrónomo",NdsSection.Learnsets,new(0){Learnsets=NdsLearnsetMode.Metronome}),
            Data("egg-moves-metronome","Movimientos huevo: solo Metrónomo",NdsSection.EggMoves,new(0){EggMoves=NdsLearnsetMode.Metronome})}:[],
        Species("wild","Salvajes de BST similar",NoLegends with{Wild=Gen5SpeciesMode.SimilarBst}),
        ..Events(),
        Trainers("trainers",metronome?"Entrenadores de BST similar con Metrónomo":"Entrenadores de BST similar",NoLegends with{Trainers=Gen5SpeciesMode.SimilarBst},Improved(game) with{Moves=metronome?NdsTrainerMoveMode.Metronome:NdsTrainerMoveMode.LevelUp}),
        ..metronome?[]:new[]{FieldItems},
    ];
    private static Op[] Competitive(string game)
    {
        var rules=Quality(Improved(game),All,All,All,2) with{SixForImportant=true,RandomAbilities=false,ItemClause=true};
        return
        [
            RemoveTrade,Species("wild","Salvajes con BST progresivo",Progressive(OfficialCatalogAuthoring.Standard) with{Wild=Gen5SpeciesMode.ProgressiveBst}),
            Trainers("trainers","Entrenadores competitivos con sus especies originales",NoLegends,rules),
            Trainers("trainers-random","Entrenadores competitivos con especies aleatorias",NoLegends with{Trainers=Gen5SpeciesMode.SimilarBst},rules) with{Addon="random-species",VariantOf="trainers"},
            QualityOfLife,
        ];
    }
    private static Op[] Chaos(string game)=>
    [
        Data("moves","Tipo y categoría de los movimientos",NdsSection.Moves,new(0){MoveTypes=true,MoveCategories=true}),
        Data("personal","Estadísticas, tipos, habilidades y objetos de los Pokémon",NdsSection.Pokemon,new(0){Stats=NdsStatsMode.Vary,StatDeviation=50,Types=true,SingleTypePercent=40,Abilities=true,BanTrapAbilities=true,FollowEvolutions=false,WildHeldItems=true}),
        RemoveTrade,
        Data("evolutions","Evoluciones",NdsSection.Evolutions,new(0){RandomEvolutions=true}),
        Data("level-up","Movimientos por nivel",NdsSection.Learnsets,new(0){Learnsets=NdsLearnsetMode.Random,SameTypePercent=25,StartWithFour=true,ExcludeFixedDamage=true,AllowHmMoves=false}),
        Data("egg-moves","Movimientos huevo",NdsSection.EggMoves,new(0){EggMoves=NdsLearnsetMode.Random,SameTypePercent=0,AllowHmMoves=false}),
        Data("machine-compatibility","Compatibilidad de MT",NdsSection.Machines,new(0){Machines=NdsMachineMode.Random}),
        ..HasTutors(game)?new[]{Data("tutor-compatibility","Compatibilidad de los tutores",NdsSection.Tutors,new(0){Tutors=NdsMachineMode.Random})}:[],
        ..Events(chaos:true),
        Species("wild","Salvajes",new(0){Wild=Gen5SpeciesMode.Random,BanMythicals=true}),
        Trainers("trainers","Entrenadores",new(0){Trainers=Gen5SpeciesMode.Random,BanMythicals=true},Improved(game) with{BanGameLegends=false}),
        Species("shops","Tiendas barajadas",new(0){Shops=Gen5ItemMode.Shuffle}),
        FieldItems,
    ];
    /// <summary>The add-on every Gen4 profile has; the Gen5 ARM9 that would need the same patch is never modified.</summary>
    private static Op[] WithQuickPlay(string game,Op[] operations)=>!Gen4(game)?operations:
        [..operations,Tweaks("quick-play","Partida rápida",new(){FastestText=true,RunWithoutRunningShoes=true,FastDistortionWorld=game=="PT"}) with{Addon="quick-play"}];

    // ---- profiles -----------------------------------------------------------------------------------------------------------

    private static readonly string[] Qol=["Intercambios que aceptan cualquier Pokémon","Objetos persistentes (Persistent Items)"];
    private const string NoCaps="Nintendo DS no tiene límites de nivel del jugador: usa como tope el nivel de cada líder, que aparece en el plan y en el informe del lote.";
    private const string NoCapsBdsp="El programa no cambia el nivel de los jugadores en Diamante Brillante y Perla Reluciente: usa como tope el nivel de cada líder, que aparece en el plan y en el informe del lote.";
    private const string InverseNote="Los movimientos mejorados y los objetos «inteligentes» de los entrenadores se eligen con la tabla de tipos normal: con la inversa no optimizan.";
    private const string MachinesKeep="Las MT y los tutores siguen enseñando sus movimientos.",MachinesKeepBdsp="Las MT siguen enseñando sus movimientos, y también el recordador.";

    internal static readonly Def[] Profiles=[..Families.SelectMany(Of)];
    private static IEnumerable<Def> Of(string game)=>new Def[]
    {
        new("OF-01",game,"La aventura original sin evolución por intercambio, con eclosión rápida, Caramelo Raro barato en las tiendas y movimientos mejorados para los líderes de gimnasio, el Alto Mando y el Campeón. No cambia ninguna especie.",Qol,VanillaPlus,[]),
        new("OF-02",game,"Randomizer clásico: iniciales, salvajes, estáticos, intercambios y entrenadores con especies aleatorias de BST similar, y objetos del suelo barajados. Sin progresión ni mejoras de calidad de vida.",[],Classic(game,false),[]),
        new("OF-03",game,"Randomización progresiva: el BST de salvajes y entrenadores y los niveles de los entrenadores según la historia crecen con la aventura. La potencia de los movimientos por nivel y de los entrenadores sigue la misma curva. Los rivales y jefes tienen mejores movimientos y objetos, y seis Pokémon.",Qol,
            ProgressiveOps(game,OfficialCatalogAuthoring.Standard,Quality(Improved(game),BossesAndImportant,BossesAndImportant,BossesAndImportant,1) with{SixForImportant=true},45),[]),
        new("OF-04",game,"Definitive Progressive para Nuzlocke (curva Suave): movimientos y objetos de entrenador mejorados solo en los jefes.",["Límites de nivel del jugador","Experiencia al 150 %",..Qol],
            ProgressiveOps(game,OfficialCatalogAuthoring.Soft,Quality(Improved(game),BossesAndImportant,Bosses,Bosses,1),45),[Bdsp(game)?NoCapsBdsp:NoCaps]),
        new("OF-05",game,"Definitive Progressive para Nuzlocke exigente (curva Exigente): jefes un 10 % por encima de su nivel y el resto en camino hacia ellos, con IV e IA máximos, seis Pokémon para rivales y jefes, y movimientos y objetos mejorados en todas las categorías.",["Límites de nivel del jugador",..Qol],
            ProgressiveOps(game,OfficialCatalogAuthoring.Hard,Quality(Improved(game),All,All,All,2) with{SixForImportant=true},35),[Bdsp(game)?NoCapsBdsp:NoCaps]),
        new("OF-06",game,"Entrenadores con sus especies originales y movimientos y objetos de nivel competitivo en todas las categorías, IV e IA máximos y seis Pokémon para rivales y jefes; salvajes progresivos (curva Estándar) y evoluciones sin intercambio.",["Intercambios que aceptan cualquier Pokémon"],Competitive(game),[]),
        new("OF-07",game,"Todo aleatorio: tipos y categorías de los movimientos, estadísticas, tipos, habilidades y compatibilidades de los Pokémon, evoluciones, movimientos por nivel y huevo, iniciales, salvajes, estáticos, intercambios, entrenadores, tiendas y objetos del suelo.",[],Chaos(game),[]),
        new("OF-08",game,"Los Pokémon solo aprenden Metrónomo y los entrenadores solo usan Metrónomo, sobre especies aleatorias de BST similar en iniciales, salvajes, estáticos, intercambios y entrenadores.",[],Classic(game,true),[Bdsp(game)?MachinesKeepBdsp:MachinesKeep]),
        new("OF-09",game,"Vanilla Plus con combates inversos: la tabla de tipos se invierte (las inmunidades y resistencias pasan a ser superefectivas y lo superefectivo pasa a ser poco eficaz).",Qol,[..VanillaPlus,Inverse],[InverseNote]),
        new("OF-10",game,"Chaos Randomizer con combates inversos: todo aleatorio y la tabla de tipos invertida.",[],[..Chaos(game),Inverse],[]),
    // The type chart of Brilliant Diamond and Shining Pearl is in the program of the game: there are no inverse battles.
    }.Where(d=>!Bdsp(game)||d.Key is not ("OF-09" or "OF-10")).Select(d=>Bdsp(game)?d:d with{Operations=WithQuickPlay(game,d.Key is "OF-09" or "OF-10"?d.Operations:[..d.Operations,Inverse with{Addon=OfficialCatalogAuthoring.InverseKey}])});

    private static readonly string[] Gen4Families=[..Families.Where(Gen4)];
    private static readonly OfficialAddon QuickPlay=new("quick-play","Partida rápida",Gen4Families,[],["Texto instantáneo y correr desde el principio; en Platino, además, el Mundo Distorsión es más corto. Cambia el código del juego, comprobado por análisis de archivos."]);

    // ---- documents and manifest ---------------------------------------------------------------------------------------------

    internal static (byte[] Bytes,OfficialDocumentEntry Entry) Build(Def def,string name)
    {
        string Id(string slot)=>OfficialCatalog.OperationId(def.Key,slot);
        string[] Conflicts(Op op)=>[..(op.VariantOf is {} b?[b]:Array.Empty<string>()).Concat(def.Operations.Where(o=>o.VariantOf==op.Slot).Select(o=>o.Slot)).Select(Id)];
        var operations=def.Operations.Select(op=>NdsProfiles.Operation(op.Parameters,Id(op.Slot),op.Title,def.Game) with{Conflicts=Conflicts(op)}).ToArray();
        string now=ProfileV2.Utc(Stamp);var spec=Spec(def.Game);
        var d=new ProfileV2Document(ProfileV2.Format,ProfileV2.Version,OfficialCatalog.ProfileId(def.Key,def.File),name,"Definitive Randomizer",
            "Perfil oficial "+def.Key+" ("+NdsProfiles.NameOf(def.Game)+"). "+def.Summary+" Semilla nueva en cada ejecución.",now,now,new("Definitive Randomizer",CatalogVersion),
            new(NdsProfiles.PlatformOf(def.Game),def.Game,spec.Generation,spec.Games),new(MinApp,[]),new(DrSeed.Scheme,ProfileV2.PerRun),operations,[],new("complete",[]),new("none"),new("profile-v2"),[],new("","",""));
        byte[] bytes=ProfileV2.Write(d);
        return (bytes,new OfficialDocumentEntry(def.File,Convert.ToHexString(SHA256.HashData(bytes)),spec.Games,[..def.Operations.Where(o=>o.Addon is null).Select(o=>Id(o.Slot))],
            [..def.Operations.Where(o=>o.Addon is not null&&o.VariantOf is null).GroupBy(o=>o.Addon!).Select(g=>new OfficialAddonOperations(g.Key,[..g.Select(o=>Id(o.Slot))]))],
            [..def.Operations.Where(o=>o.VariantOf is not null).GroupBy(o=>o.VariantOf!).Select(g=>new OfficialVariantSlot(Id(g.Key),[..g.Select(o=>new OfficialVariant([o.Addon!],Id(o.Slot)))]))]));
    }

    /// <summary>The whole catalog: the Sword/Shield family rebuilt by its own authoring, then the DS ones. The 3DS families stay as they are.</summary>
    internal static (OfficialCatalogManifest Manifest,Dictionary<string,byte[]> Documents) Compose(OfficialCatalogManifest current,string appVersion)
    {
        var (manifest,documents)=SwitchOfficialAuthoring.Compose(current,appVersion);
        var profiles=manifest.Profiles.Select(p=>
        {
            var defs=Profiles.Where(d=>d.Key==p.Key).ToArray();if(defs.Length==0)return p;
            var families=new List<OfficialFamilyEntry>();
            foreach(var def in defs)
            {
                var (bytes,entry)=Build(def,p.Name);documents.Add(def.File,bytes);
                families.Add(new(def.Game,def.Missing.Length==0?OfficialCatalog.Complete:OfficialCatalog.Reduced,def.Missing,[entry],def.Warnings));
            }
            string[] Using(string addon)=>[..defs.Where(d=>d.Operations.Any(o=>o.Addon==addon)).Select(d=>d.Game)];
            return p with{Families=[..p.Families,..families],Addons=[..p.Addons.Select(a=>a with{Families=[..a.Families,..Using(a.Key)]}),QuickPlay]};
        }).ToArray();
        return (manifest with{CatalogVersion=CatalogVersion,Profiles=profiles},documents);
    }

    /// <summary><c>--official-author &lt;catálogo&gt; &lt;salida nueva&gt;</c>: a whole catalog folder with the Sword/Shield and DS families rebuilt and the 3DS documents copied byte for byte.</summary>
    internal static int Run(string folder,string output)
    {
        if(Directory.Exists(output)&&Directory.EnumerateFileSystemEntries(output).Any())throw new IOException("Usa una carpeta nueva: "+output);
        Directory.CreateDirectory(output);var (manifest,documents)=Compose(SwitchOfficialAuthoring.ReadManifest(folder),OfficialCatalog.CurrentAppVersion);
        foreach(var entry in manifest.Profiles.SelectMany(p=>p.Families).SelectMany(f=>f.Documents).Where(e=>!documents.ContainsKey(e.File)))File.Copy(Path.Combine(folder,entry.File),Path.Combine(output,entry.File));
        foreach(var p in documents)File.WriteAllBytes(Path.Combine(output,p.Key),p.Value);
        File.WriteAllBytes(Path.Combine(output,OfficialCatalog.ManifestFile),JsonSerializer.SerializeToUtf8Bytes(manifest,ProfileV2.Options));
        var catalog=OfficialCatalog.Load(output);
        Console.WriteLine($"Catalog {manifest.CatalogVersion} for {manifest.AppVersion}: {catalog.Documents.Count} documents, {documents.Count} authored ({Profiles.Length} of the DS engine).");
        return 0;
    }

    /// <summary>The repository catalog: its DS families are what this file authors, and every add-on combination is a recipe of its game.</summary>
    internal static void Check(Action<bool,string> check)
    {
        string folder=OfficialCatalogRuntimeChecks.CatalogFolder()!;var manifest=SwitchOfficialAuthoring.ReadManifest(folder);var (again,documents)=Compose(manifest,manifest.AppVersion);
        check(JsonSerializer.Serialize(again,ProfileV2.Options)==JsonSerializer.Serialize(manifest,ProfileV2.Options)&&Profiles.Length==68&&documents.All(p=>File.ReadAllBytes(Path.Combine(folder,p.Key)).AsSpan().SequenceEqual(p.Value)),
            "NdsOfficial_TheRepositoryCatalogIsTheAuthoredOne");
        var catalog=OfficialCatalog.Load(folder);
        foreach(var def in Profiles)
        {
            string code=Bdsp(def.Game)?"BD":NdsProfiles.CodeOf(def.Game);
            var keys=catalog.Manifest.Profiles.Single(p=>p.Key==def.Key).Addons.Where(a=>a.Families.Contains(def.Game)).Select(a=>a.Key).ToArray();
            var combos=Enumerable.Range(0,1<<keys.Length).Select(m=>keys.Where((_,i)=>(m>>i&1)==1).ToArray()).ToArray();
            bool ok=combos.All(c=>{var s=catalog.Select(def.Key,def.Game,null,c);var recipe=NdsProfiles.ToRecipe(s.Document,code,7,0,s.Selection);
                return s.Entry.File==def.File&&recipe["Operations"]!.AsArray().Count==s.Selection.Count&&JsonNode.DeepEquals(recipe["Operations"],NdsProfiles.ToRecipe(NdsProfiles.CopyOf(s,Stamp),code,7)["Operations"]);});
            check(ok,"NdsOfficial_"+def.Key+"_"+def.Game+"_EveryAddonCombinationIsARecipe ("+combos.Length+")");
        }
        check(catalog.Manifest.Profiles.Where(p=>p.Key is "OF-09" or "OF-10").All(p=>Families.All(f=>p.Families.Any(x=>x.Family==f)!=Bdsp(f))),"NdsOfficial_InverseProfilesAreOffered");
        var one=catalog.Select("OF-03","PT",null,[]);
        check(!JsonNode.DeepEquals(NdsProfiles.ToRecipe(one.Document,"CPUE",7,0,one.Selection),NdsProfiles.ToRecipe(one.Document,"CPUE",7,1,one.Selection)),"NdsOfficial_EveryRomOfABatchHasItsOwnSeeds");
    }
}
