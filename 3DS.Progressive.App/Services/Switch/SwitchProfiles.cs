using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using pk3DS.Core.NX;
using pk3DS.Core.Randomizers;

namespace ThreeDS.Progressive.Services.Switch;

/// <summary>
/// Sword/Shield in Profile V2 (SWSH-009, docs/contracts/SWSH_PROFILE_V2.md): target <c>switch</c>/<c>SWSH</c>/8, one operation type
/// <c>nx.&lt;acción&gt;</c> per SwitchGlobal v1 action, whose configuration is the action's parameters. A run derives each random
/// operation's seed with <c>dr-seed-1</c> from the run master and the operation identity, and replays the recipe through
/// <see cref="SwordShieldProject.PreviewGlobal"/> keeping those seeds; the same master and profile give the same mod.
/// </summary>
internal static class SwitchProfiles
{
    internal const string Platform="switch",Family="SWSH",SourceFormat="swsh-global-v1",SwordTitle="0100ABF008968000",ShieldTitle="01008DB008C2C000";
    internal const int Generation=8;
    internal static readonly string[] Games=["SW","SH"];
    internal const string Prefix="nx.";
    // Random actions draw with a seed; the others replay recorded values.
    private static readonly (string Kind,string Type)[] Kinds=[("personal.random",OperationTypeRegistry.Random),("data.random",OperationTypeRegistry.Random),
        ("gameplay.random",OperationTypeRegistry.Random),("runtime.options",OperationTypeRegistry.Random),("personal.manual",OperationTypeRegistry.FixedValues),
        ("data.manual",OperationTypeRegistry.FixedValues),("learnset.manual",OperationTypeRegistry.FixedValues),("tables.layout",OperationTypeRegistry.FixedValues),("tables.manual",OperationTypeRegistry.FixedValues),("world.manual",OperationTypeRegistry.FixedValues),("text.manual",OperationTypeRegistry.FixedValues),("tutors.random",OperationTypeRegistry.Random),("tutors.manual",OperationTypeRegistry.FixedValues),
        ("runtime.remove",OperationTypeRegistry.Deterministic),("runtime.affection",OperationTypeRegistry.Deterministic),("runtime.trainer-bag",OperationTypeRegistry.Deterministic),("runtime.trade-any",OperationTypeRegistry.Deterministic),("runtime.type-chart",OperationTypeRegistry.Random),("runtime.code-tweaks",OperationTypeRegistry.Deterministic)];
    private static readonly HashSet<string> Seeded=["personal.random","data.random","gameplay.random","runtime.options","runtime.type-chart","tutors.random"];

    internal static string GameOf(string titleId)=>titleId==SwordTitle?"SW":titleId==ShieldTitle?"SH":throw new InvalidDataException("Title ID de Espada/Escudo desconocido: "+titleId);

    internal static ulong TitleIdOf(string game)=>ulong.Parse(game=="SW"?SwordTitle:game=="SH"?ShieldTitle:throw new InvalidDataException("Edición desconocida: "+game),System.Globalization.NumberStyles.HexNumber,System.Globalization.CultureInfo.InvariantCulture);

    internal static IEnumerable<ProfileOperationContract> Contracts()=>Kinds.Select(k=>new ProfileOperationContract(new OperationType(Prefix+k.Kind,k.Type),
        Set(Platform),Set(Family),ProfileConfigSchema.OpenV1,
        Seeded.Contains(k.Kind)?Set(ProfileOperationRegistry.RngDerived):Set(ProfileOperationRegistry.RngNone),Seeded.Contains(k.Kind)?Set(DrSeed.Scheme):Set(),
        [],[],[],false,Seeded.Contains(k.Kind)?"seeded":"exact",ProfileOperationRegistry.ExecutorAvailable,Set(),null));

    /// <summary>A SwitchGlobal v1 recipe as a Profile V2 document: same actions, order and parameters; the seeds belong to each run.</summary>
    internal static ProfileV2Document FromRecipe(JsonObject recipe,string name,DateTime utcNow,string? appVersion=null,ulong? fixedMaster=null)
    {
        if(recipe["Format"]?.GetValue<string>()!="DefinitiveRandomizer.SwitchGlobal"||recipe["Version"]?.GetValue<int>()!=1)throw new ProfileV2Exception("format-unknown","Se requiere un Global Template de Switch v1.");
        string game=GameOf(recipe["TitleId"]?.GetValue<string>()??"");
        if(recipe["Actions"] is not JsonArray actions||actions.Count==0)throw new ProfileV2Exception("operations-empty","La receta no contiene acciones.");
        var operations=new List<ProfileV2Operation>();
        foreach(var node in actions)
        {
            var action=node?.Deserialize<SwitchRecipeAction>()??throw new ProfileV2Exception("operation-invalid","Acción vacía.");
            if(!Kinds.Any(k=>k.Kind==action.Kind))throw new ProfileV2Exception("type-unknown","Acción de Switch sin tipo de perfil: "+action.Kind);
            var parameters=JsonNode.Parse(action.Parameters.GetRawText())!;
            // The recorded seed is not part of the profile: a run derives its own.
            if(Seeded.Contains(action.Kind))Unseed(action.Kind,parameters);
            var type=new OperationType(Prefix+action.Kind,Kinds.First(k=>k.Kind==action.Kind).Type);bool seeded=Seeded.Contains(action.Kind);
            operations.Add(new(Guid.NewGuid().ToString("D"),type.Id,type.Algorithm,Title(action.Kind,parameters),new JsonObject{["parameters"]=parameters},
                new(seeded?ProfileOperationRegistry.RngDerived:ProfileOperationRegistry.RngNone),[],[],[],[],[],new("complete",[]),new(seeded?"seeded":"exact"),""));
        }
        string now=ProfileV2.Utc(utcNow),app=appVersion??typeof(SwitchProfiles).Assembly.GetName().Version?.ToString()??"0";
        var d=new ProfileV2Document(ProfileV2.Format,ProfileV2.Version,Guid.NewGuid().ToString("D"),name.Trim(),"","",now,now,new("Definitive Randomizer",app),
            new(Platform,Family,Generation,[game]),new(app,[]),fixedMaster is {} m?new(DrSeed.Scheme,ProfileV2.Fixed,DrSeed.Format(m)):new(DrSeed.Scheme,ProfileV2.PerRun),
            operations.ToArray(),[],new("complete",[]),new("none"),new(SourceFormat,ProjectHistory.Hash(System.Text.Encoding.UTF8.GetBytes(recipe.ToJsonString())),null,null,null),[],new("","",""));
        return ProfileV2.Read(ProfileV2.Write(d));
    }

    /// <summary>
    /// The SwitchGlobal recipe of one run: the profile's operations in order, each random one with its dr-seed-1 seed. <paramref name="selection"/>
    /// limits it to some operations (an official profile with its add-ons); null means all of them. The seeds do not depend on the selection.
    /// </summary>
    internal static JsonObject ToRecipe(ProfileV2Document d,SwordShieldIdentity identity,ulong master,int rom=0,IReadOnlyCollection<string>? selection=null)
    {
        if(d.Target.Platform!=Platform||d.Target.Family!=Family)throw new ProfileV2Exception("target-unsupported","El perfil no es de Espada/Escudo.");
        if(!d.Target.Games.Contains(GameOf(identity.TitleId)))throw new ProfileV2Exception("family-incompatible","El perfil es de "+string.Join(", ",d.Target.Games)+" y el proyecto abierto es "+GameOf(identity.TitleId)+".");
        if(d.Seed.Policy==ProfileV2.Fixed)master=DrSeed.Parse(d.Seed.Master!);
        var chosen=(selection??d.Operations.Select(o=>o.Id)).ToHashSet(StringComparer.Ordinal);
        if(chosen.Count==0)throw new ProfileV2Exception("operations-empty","La selección no contiene operaciones.");
        if(ProfileV2.SelectionProblem(d,chosen) is {} problem)throw new ProfileV2Exception("selection-invalid",problem);
        var operations=d.Operations.Where(o=>chosen.Contains(o.Id)).ToArray();
        var actions=new JsonArray();
        foreach(var op in operations)
        {
            if(!op.Type.StartsWith(Prefix,StringComparison.Ordinal))throw new ProfileV2Exception("type-unknown","Operación sin ejecutor de Switch: "+op.Type);
            string kind=op.Type[Prefix.Length..];var parameters=op.Config["parameters"]!.DeepClone();
            if(Seeded.Contains(kind))Reseed(kind,parameters,DrSeed.ForOperation(DrSeed.ForRom(master,rom),Guid.ParseExact(op.Id,"D")));
            actions.Add(new JsonObject{["Kind"]=kind,["Parameters"]=parameters});
        }
        return new JsonObject{["Format"]="DefinitiveRandomizer.SwitchGlobal",["Version"]=1,["Name"]=d.Name,["TitleId"]=identity.TitleId,["BuildId"]=identity.BuildId,
            ["RuntimeProvider"]=operations.Any(o=>o.Type==Prefix+"runtime.options")?PokeFeurPackage.Commit:null,["Actions"]=actions};
    }

    /// <summary>Applies a profile to the project with the run master: the recipe preview, never a write until the caller applies it.</summary>
    internal static SwitchGlobalPreview Preview(SwordShieldProject project,ProfileV2Document d,ulong master,CancellationToken token=default,IReadOnlyCollection<string>? selection=null)=>
        project.PreviewGlobal(ToRecipe(d,project.Identity,master,selection:selection),token,keepSeeds:true);

    /// <summary>The official profile of the catalog for the edition of a project, with the add-ons chosen.</summary>
    internal static OfficialSelection Select(OfficialCatalog catalog,string key,SwordShieldIdentity identity,IReadOnlyCollection<string> addons)=>
        catalog.Select(key,Family,TitleIdOf(GameOf(identity.TitleId)),addons);

    /// <summary>
    /// A user profile with the operations an official selection runs, and only those: precomposed variants exclude each other, and the
    /// library applies whole profiles. Operation identities are kept, so the same master gives the same mod as the official one.
    /// </summary>
    internal static ProfileV2Document CopyOf(OfficialSelection s,DateTime utcNow)
    {
        var chosen=s.Selection.ToHashSet(StringComparer.Ordinal);string name=s.Document.Name+" (copia)";
        var operations=s.Document.Operations.Where(o=>chosen.Contains(o.Id)).Select(o=>o with{Conflicts=o.Conflicts.Where(chosen.Contains).ToArray()}).ToArray();
        return ProfileV2.Duplicate(s.Document with{Operations=operations},Guid.NewGuid(),name.Length>120?name[..120]:name,utcNow);
    }

    /// <summary>Whether a selection prepares the runtime module, which this version only exports for Ryujinx.</summary>
    internal static bool NeedsRuntime(ProfileV2Document d,IReadOnlyCollection<string>? selection=null)=>
        d.Operations.Any(o=>o.Type==Prefix+"runtime.options"&&(selection is null||selection.Contains(o.Id)));

    /// <summary>A Batch of a profile: mod i (from 0) is the run of ROM i of the master, as the 3DS profile Batch (P1.6).</summary>
    internal static IReadOnlyList<SwitchBatchOutput> Batch(SwordShieldProject project,ProfileV2Document d,ulong master,int count,string destination,string name,SwitchModLayout layout,IProgress<string>? progress=null,CancellationToken token=default,IReadOnlyCollection<string>? selection=null)
    {
        if(d.Seed.Policy==ProfileV2.Fixed)master=DrSeed.Parse(d.Seed.Master!);
        return project.BatchGlobal(ToRecipe(d,project.Identity,master,selection:selection),count,destination,name,layout,progress,token,new(d.Id,d.Integrity.OperationsSha256,DrSeed.Format(master),rom=>ToRecipe(d,project.Identity,master,rom,selection),selection?.ToArray()));
    }
    private static JsonObject Options(string kind,JsonNode parameters)=>kind=="data.random"?parameters["Options"] as JsonObject??throw new ProfileV2Exception("config-invalid","Faltan las opciones de randomización."):parameters.AsObject();
    private static void Unseed(string kind,JsonNode parameters)=>Options(kind,parameters)["Seed"]=0;
    // The runtime writes its seed as a signed 64-bit TOML integer: the derived seed drops its top bit (those already below keep their value).
    private static void Reseed(string kind,JsonNode parameters,ulong seed)=>Options(kind,parameters)["Seed"]=kind=="runtime.options"?seed&long.MaxValue:(uint)DrSeed.ToSeed32(seed);
    private static string Title(string kind,JsonNode parameters)=>kind switch
    {
        "personal.random"=>"Randomizar Pokémon",
        "personal.manual"=>"Cambios manuales de Pokémon",
        "data.random" when parameters["Options"]?["BadgeShop"] is not null=>"Tienda por medallas",
        "data.random" or "data.manual"=>(kind=="data.random"?"Randomizar ":"Editar ")+(parameters["Section"]?.GetValueKind()==JsonValueKind.Number?((SwordShieldDataSection)parameters["Section"]!.GetValue<int>()).ToString():parameters["Section"]?.ToString()),
        "learnset.manual"=>"Level Up manual",
        "tables.layout" or "tables.manual"=>parameters["Trainers"] is not null?"Entrenadores: equipos, niveles y objetos":parameters["Machines"] is not null?"Compatibilidad de MT, DT y tutores":"Evoluciones",
        "gameplay.random"=>"Randomizar entrenadores y mundo",
        "world.manual"=>"Cambios manuales del mundo","text.manual"=>"Textos del juego","tutors.random"=>"Movimientos de los tutores al azar","tutors.manual"=>"Movimientos de los tutores",
        "runtime.options"=>"Opciones de ejecución (level caps y EXP)",
        "runtime.affection"=>parameters["Removed"]?.GetValue<bool>()==false?"Restaurar la mecánica de afecto":"Quitar la mecánica de afecto",
        "runtime.trainer-bag"=>parameters["Hidden"]?.GetValue<bool>()==false?"Mochila disponible contra entrenadores":"Sin mochila contra entrenadores",
        "runtime.code-tweaks"=>CodeTweakNames(parameters),
        "runtime.type-chart"=>"Tabla de tipos"+(parameters["Mode"]?.GetValue<string>() switch{"Inverse"=>" inversa",null or "Keep"=>" · casillas elegidas",_=>" al azar"}),
        "runtime.trade-any"=>parameters["Enabled"]?.GetValue<bool>()==false?"Intercambios con la especie original":"Intercambios que aceptan cualquier Pokémon",
        _=>"Retirar el módulo de ejecución",
    };
    private static string CodeTweakNames(JsonNode parameters)
    {
        (string Key,string Name)[] names=[("EndlessCandy","Caramelo Raro infinito"),("EndlessRepel","Repelente infinito"),("EndlessCure","Cura infinita"),("InstantText","texto instantáneo"),("FastBattles","combates más rápidos"),("PersistentItems","objetos persistentes"),("QuickCenter","Centro Pokémon rápido"),("SinglePurchase","compra única en las tiendas especiales"),("TradesObey","obediencia de los Pokémon intercambiados"),("SecretTrades","intercambios que no dicen qué Pokémon recibes")];
        string[] on=[..names.Where(n=>parameters[n.Key]?.GetValue<bool>()==true).Select(n=>n.Name)];
        string all="Mecánicas de código: "+string.Join(", ",on);
        return on.Length==0?"Mecánicas de código originales":all.Length>200?$"Mecánicas de código: {on.Length} cambios":all;
    }
    private static HashSet<string> Set(params string[] values)=>new(values,StringComparer.Ordinal);
}
