using System.Text.Json;

namespace ThreeDS.Progressive.Services;

/// <summary>
/// What the configuration of an operation may contain. <see cref="Open"/> keeps every key as written (it is part of the fingerprint);
/// a closed schema lists its fields and their JSON kinds and rejects anything else.
/// </summary>
internal sealed record ProfileConfigSchema(int Version,bool Open,IReadOnlyDictionary<string,JsonValueKind> Fields,IReadOnlyList<string> Required)
{
    internal static readonly ProfileConfigSchema OpenV1=new(1,true,new Dictionary<string,JsonValueKind>(),[]);
}

/// <summary>
/// The Profile V2 contract of one operation type. It extends the history registry (<see cref="OperationTypeRegistry"/>): same
/// identifiers, kinds and algorithm versions. Known, valid, executable, potentially reproducible and verified are separate questions:
/// a registered type says nothing about its executor (<see cref="Executor"/>), and no type is ever verified by the registry.
/// </summary>
internal sealed record ProfileOperationContract(OperationType Type,IReadOnlySet<string> Platforms,IReadOnlySet<string> Families,ProfileConfigSchema Config,
    IReadOnlySet<string> RngModes,IReadOnlySet<string> SeedSchemes,IReadOnlyList<string> Capabilities,IReadOnlyList<string> MustRunAfter,
    IReadOnlyList<string> Conflicts,bool RequiresRecordPreconditions,string MaxPotential,string Executor,IReadOnlySet<string> CroModes,string? NotPortable)
{
    internal string Id=>Type.Id;
    internal string Kind=>Type.Kind;
    internal bool Portable=>NotPortable is null;
    internal bool Executable=>Executor==ProfileOperationRegistry.ExecutorAvailable;
}

/// <summary>
/// Profile V2 operation registry. Every history type is listed with its profile contract, plus the profile-only legacy types of a
/// converted Global Template v1 (P1.4-B): <c>legacy-engine-block</c> (the engine actions with their settings), <c>legacy-manual-operation</c>
/// (one manual operation of the recipe, verbatim) and <c>legacy-manual-values</c> (its exact Pokémon values). The three legacy types run
/// with <see cref="ProfileLegacyExecutor"/> (P1.4-C2, one shared stream per unit), the main randomizers and the secondary editors with
/// <see cref="Profile3dsExecutors"/> (P1.4-C3 and C4); every other type declares none until its executor exists.
/// </summary>
internal sealed class ProfileOperationRegistry
{
    internal const string LegacyBlock="legacy-engine-block",LegacyBlockEngine="global-template-v1",LegacySharedStream="legacy-shared-stream";
    internal const string LegacyManual="legacy-manual-operation",LegacyValues="legacy-manual-values";
    internal const string ExecutorNone="none",ExecutorAvailable="available";
    internal const string RngNone="none",RngDerived=RngContext.DerivedMode,RngExplicit=RngContext.ExplicitMode,RngShared="shared";
    internal static readonly string[] Families3ds=["XY","ORAS","SM","USUM"];
    private static readonly string[] Potentials=["none","rules","seeded","exact"];
    internal static int Rank(string? potential)=>Array.IndexOf(Potentials,potential);
    internal static string Min(IEnumerable<string> potentials)=>potentials.Select(Rank).DefaultIfEmpty(Rank("exact")).Min() is int r and >=0?Potentials[r]:"none";

    private readonly Dictionary<string,ProfileOperationContract> _types;
    internal ProfileOperationRegistry(IEnumerable<ProfileOperationContract> types)=>_types=types.ToDictionary(t=>t.Id,StringComparer.Ordinal);
    internal IReadOnlyCollection<ProfileOperationContract> All=>_types.Values;
    internal ProfileOperationContract? Find(string? id)=>id is not null&&_types.TryGetValue(id,out var t)?t:null;

    internal static readonly ProfileOperationRegistry Default=Build();

    private static ProfileOperationRegistry Build()
    {
        // Families from HISTORIAL_V3_MATRIZ.md where an editor is missing in a family; «según juego» stays open (the patch checks it).
        var families=new Dictionary<string,string[]>(StringComparer.Ordinal)
        {
            ["tutors.randomize"]=["ORAS","USUM"],["tutors.presets"]=["ORAS","USUM"],["tutors.compatibility"]=["ORAS","USUM"],
            // Gen7 trades belong to the static encounter editor (statics.randomize); the Totem rules and the gift baseline are Gen7 only.
            ["trades.randomize"]=["XY","ORAS"],["statics.totem-bst"]=["USUM"],["statics.totem-level-caps"]=["USUM"],["statics.gift-baseline"]=["SM","USUM"],
            ["map.npc-view"]=["XY","ORAS","SM","USUM"],["map.npc-move"]=["XY","ORAS","SM","USUM"],["map.nurse"]=["XY","ORAS","SM","USUM"],
            ["map.catch-zone"]=["XY","ORAS","SM","USUM"],["map.trainer-facing"]=["XY","ORAS","SM","USUM"],["map.move-reminder"]=["XY","ORAS"],
            ["map.visible-grass"]=["SM","USUM"],["map.restore"]=["SM","USUM"],["patch.nature-mints-icons"]=["XY","ORAS","SM","USUM"],["patch.persistent-items"]=["XY","ORAS","SM","USUM"],
            ["patch.move-relearner"]=["SM","USUM"],
            // The editor offers it only in Gen7 (Gen7Adjustments.PreviewNoMegas).
            ["records.without-megas"]=["SM","USUM"],
            // P1.4-D4-A: the O-Power editor exists only in Gen6 and the Gen7 adjustments only in Gen7 (their services refuse the other generation).
            ["patch.o-power"]=["XY","ORAS"],["patch.gen7-adjustments"]=["SM","USUM"],
            // P1.4-D4-B: the families their installers accept (each one checks the title and the executable).
            ["patch.catch-zones"]=["XY","ORAS"],["patch.mega-unlock"]=["USUM"],["patch.trainer-classes"]=["XY"],["patch.rare-candy"]=["XY","ORAS","SM","USUM"],["patch.code-tweaks"]=["XY","ORAS","SM","USUM"],
            ["patch.disguise"]=["USUM"],["analysis.values"]=["XY","ORAS","SM","USUM"],["patch.multitype"]=["USUM"],
            // P1.4-D4-C: the families of the installers (Player Level Caps and the mints: X/Y and USUM; the icons and Persistent Items above).
            ["patch.player-level-caps"]=["XY","ORAS","SM","USUM"],["patch.nature-mints"]=["XY","ORAS","SM","USUM"],["patch.alpha-system"]=["USUM"],["patch.mega-ability-sync"]=["XY","USUM"],
        };
        // Highest potential capacity per type (HISTORIAL_V3_MATRIZ.md). Random types are «seeded» unless the matrix says otherwise.
        var potential=new Dictionary<string,string>(StringComparer.Ordinal){["moves.randomize"]="exact"};
        // Reserved CRO/CRR integrity modes (INTEG-CRO-04, HOTFIX-03): the operations whose recipes carry the marker today, and the block.
        // P1.4-D4-D: studio templates, for their Gen7 shops only (the mode their part recorded; the executor refuses it anywhere else).
        string[] cro=["record.edit","shops.randomize","shops.presets","tutors.randomize","tutors.presets","statics.randomize","patch.player-level-caps",LegacyBlock,"template.authored"];
        // Never in a profile: they carry or restore game content, or are local by contract (HISTORIAL_EXTENSION_V3.md).
        var local=new Dictionary<string,string>(StringComparer.Ordinal)
        {
            ["text.edit"]="Textos del juego: local.",["text.randomize"]="Textos del juego: local.",["garc.shuffle"]="GARC: local.",
            ["resource.replace"]="Recursos: local.",["local.restore"]="Restauración local de archivos.",["map.restore"]="Restauración local de un mapa.",
            ["patch.cro-recipes"]="Las recetas CRO externas contienen bytes del juego.",
            ["global-template.apply"]="Un Global Template se incorpora como legacy-engine-block.",
        };
        // Types with an executor in production (P1.4-C3, C4, D1, D2, D3, D4-A, D4-B and D4-C). Their configuration stays open to read: the executor validates it to run it.
        var executable=Profile3dsExecutors.Every.ToHashSet(StringComparer.Ordinal);
        var all=OperationTypeRegistry.All.Select(t=>Contract(t,families.GetValueOrDefault(t.Id)??Families3ds,
            potential.GetValueOrDefault(t.Id)??(t.Kind==OperationTypeRegistry.Random?"seeded":"exact"),
            cro.Contains(t.Id),local.GetValueOrDefault(t.Id))).Select(c=>executable.Contains(c.Id)?c with {Executor=ExecutorAvailable}:c)
            // P1.4-D3: an X/Y catch zone over a table without normal grass draws it with its recorded seed (dr-seed-1 from the editor,
            // legacy-int32 from a replay). The other variants draw nothing and keep «none»; no other map edit draws.
            .Select(c=>c.Id=="map.catch-zone"?c with {RngModes=Set(RngNone,RngExplicit),SeedSchemes=Set(RngContext.DerivedScheme,RngContext.LegacyScheme)}:c).ToList();
        // Schema 2 (P1.4-B): actions with their parameters, RandSettings as the array Global Template v1 stores, the rest of the recipe
        // («recipe») and its assets; «step» places the block in the shared stream of a converted recipe. Schema 1 (P1.4-A) was never written.
        all.Add(new(new OperationType(LegacyBlock,OperationTypeRegistry.Random),Set("3ds"),Set(Families3ds),new ProfileConfigSchema(2,false,
                new Dictionary<string,JsonValueKind>{["engine"]=JsonValueKind.String,["actions"]=JsonValueKind.Array,["randSettings"]=JsonValueKind.Array,
                    ["masterBatches"]=JsonValueKind.Object,["rngSemantics"]=JsonValueKind.String,["recipe"]=JsonValueKind.Object,["assets"]=JsonValueKind.Array,
                    ["step"]=JsonValueKind.Number},["engine","actions","randSettings","masterBatches","rngSemantics","recipe","assets"]),
            Set(RngDerived,RngExplicit,RngShared),Set(RngContext.DerivedScheme,RngContext.LegacyScheme),[],[],[],false,"seeded",ExecutorAvailable,
            Set(CroPreventiveIntegrity.Legacy,CroPreventiveIntegrity.Preventive),null));
        var manual=new Dictionary<string,JsonValueKind>{["engine"]=JsonValueKind.String,["step"]=JsonValueKind.Number,["phase"]=JsonValueKind.String,["manualVersion"]=JsonValueKind.Number};
        all.Add(new(new OperationType(LegacyManual,OperationTypeRegistry.Random),Set("3ds"),Set(Families3ds),
            new ProfileConfigSchema(1,false,new Dictionary<string,JsonValueKind>(manual){["operation"]=JsonValueKind.Object},[..manual.Keys,"operation"]),
            Set(RngShared),Set(),[],[],[],false,"seeded",ExecutorAvailable,Set(CroPreventiveIntegrity.Legacy,CroPreventiveIntegrity.Preventive),null));
        all.Add(new(new OperationType(LegacyValues,OperationTypeRegistry.Random),Set("3ds"),Set(Families3ds),
            new ProfileConfigSchema(1,false,new Dictionary<string,JsonValueKind>(manual){["entries"]=JsonValueKind.Array},[..manual.Keys,"entries"]),
            Set(RngShared),Set(),[],[],[],false,"seeded",ExecutorAvailable,Set(),null));
        // SWSH-009: Sword/Shield operations (platform switch), one per SwitchGlobal v1 action, run by SwitchProfiles.
        all.AddRange(Switch.SwitchProfiles.Contracts());
        // DS operations (platform nds), one per NdsGlobal v1 kind, run by NdsProfiles.
        all.AddRange(Nds.NdsProfiles.Contracts());
        return new(all);
    }
    private static ProfileOperationContract Contract(OperationType type,string[] families,string maxPotential,bool writesCro,string? notPortable)=>new(type,
        Set("3ds"),Set(families),ProfileConfigSchema.OpenV1,
        type.Kind==OperationTypeRegistry.Random?Set(RngDerived,RngExplicit):Set(RngNone),
        type.Kind==OperationTypeRegistry.Random?Set(RngContext.DerivedScheme,RngContext.LegacyScheme):Set(),
        [],[],[],type.Kind==OperationTypeRegistry.MapEdit,maxPotential,ExecutorNone,
        writesCro?Set(CroPreventiveIntegrity.Legacy,CroPreventiveIntegrity.Preventive):Set(),notPortable);
    private static HashSet<string> Set(params string[] values)=>new(values,StringComparer.Ordinal);
}
