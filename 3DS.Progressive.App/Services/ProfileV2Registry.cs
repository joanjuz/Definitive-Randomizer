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
/// Profile V2 operation registry. Every history type is listed with its profile contract, plus <c>legacy-engine-block</c>, which exists
/// only in profiles until its converter (P1.4-B) and executor (P1.4-C) arrive. No executor is available yet.
/// </summary>
internal sealed class ProfileOperationRegistry
{
    internal const string LegacyBlock="legacy-engine-block",LegacyBlockEngine="global-template-v1",LegacySharedStream="legacy-shared-stream";
    internal const string ExecutorNone="none",ExecutorAvailable="available";
    internal const string RngNone="none",RngDerived=RngContext.DerivedMode,RngExplicit=RngContext.ExplicitMode;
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
            ["map.npc-view"]=["XY","ORAS","USUM"],["map.npc-move"]=["XY","ORAS","USUM"],["map.nurse"]=["XY","ORAS","USUM"],
            ["map.catch-zone"]=["XY","ORAS","USUM"],["map.trainer-facing"]=["XY","ORAS","USUM"],["map.move-reminder"]=["XY","ORAS"],
            ["map.visible-grass"]=["USUM"],["map.restore"]=["USUM"],["patch.nature-mints-icons"]=["XY","USUM"],["patch.persistent-items"]=["XY","USUM"],
            ["patch.move-relearner"]=["USUM"],
        };
        // Highest potential capacity per type (HISTORIAL_V3_MATRIZ.md). Random types are «seeded» unless the matrix says otherwise.
        var potential=new Dictionary<string,string>(StringComparer.Ordinal){["moves.randomize"]="exact"};
        // Reserved CRO/CRR integrity modes (INTEG-CRO-04, HOTFIX-03): the operations whose recipes carry the marker today, and the block.
        string[] cro=["record.edit","shops.randomize","shops.presets","tutors.randomize","tutors.presets","patch.player-level-caps",LegacyBlock];
        // Never in a profile: they carry or restore game content, or are local by contract (HISTORIAL_EXTENSION_V3.md).
        var local=new Dictionary<string,string>(StringComparer.Ordinal)
        {
            ["text.edit"]="Textos del juego: local.",["text.randomize"]="Textos del juego: local.",["garc.shuffle"]="GARC: local.",
            ["resource.replace"]="Recursos: local.",["local.restore"]="Restauración local de archivos.",["map.restore"]="Restauración local de un mapa.",
            ["patch.cro-recipes"]="Las recetas CRO externas contienen bytes del juego.",
            ["global-template.apply"]="Un Global Template se incorpora como legacy-engine-block.",
        };
        var all=OperationTypeRegistry.All.Select(t=>Contract(t,families.GetValueOrDefault(t.Id)??Families3ds,
            potential.GetValueOrDefault(t.Id)??(t.Kind==OperationTypeRegistry.Random?"seeded":"exact"),
            cro.Contains(t.Id),local.GetValueOrDefault(t.Id))).ToList();
        all.Add(new(new OperationType(LegacyBlock,OperationTypeRegistry.Random),Set("3ds"),Set(Families3ds),new ProfileConfigSchema(1,false,
                new Dictionary<string,JsonValueKind>{["engine"]=JsonValueKind.String,["actions"]=JsonValueKind.Array,["randSettings"]=JsonValueKind.Object,
                    ["masterBatches"]=JsonValueKind.Object,["rngSemantics"]=JsonValueKind.String},["engine","actions","randSettings","masterBatches","rngSemantics"]),
            Set(RngDerived,RngExplicit),Set(RngContext.DerivedScheme,RngContext.LegacyScheme),[],[],[],false,"seeded",ExecutorNone,
            Set(CroPreventiveIntegrity.Legacy,CroPreventiveIntegrity.Preventive),null));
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
