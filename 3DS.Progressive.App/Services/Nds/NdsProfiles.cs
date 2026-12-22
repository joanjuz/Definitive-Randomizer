using System.Text;
using System.Text.Json.Nodes;
using pk3DS.Core.Randomizers;

namespace ThreeDS.Progressive.Services.Nds;

/// <summary>
/// DS games in Profile V2 (docs/contracts/NDS_PROFILE_V2.md): platform <c>nds</c>, one family per game and one operation type
/// <c>nds.&lt;tipo&gt;</c> per NdsGlobal v1 kind, whose configuration is that operation. A run derives the seed of each random operation with
/// <c>dr-seed-1</c>, so the same profile and master give the same ROM.
/// </summary>
internal static class NdsProfiles
{
    internal const string Platform="nds",Prefix="nds.",SourceFormat="nds-global-v1";
    private static readonly (string Kind,string Id,string Type)[] Kinds=
    [
        ("Species","species",OperationTypeRegistry.Random),("Trainers","trainers",OperationTypeRegistry.Random),("Data","data",OperationTypeRegistry.Random),("Tweaks","tweaks",OperationTypeRegistry.Random),
        ("Edit","edit",OperationTypeRegistry.FixedValues),("TrainerEdit1","trainer-edit",OperationTypeRegistry.FixedValues),("Learnset","learnset",OperationTypeRegistry.FixedValues),("Fields","fields",OperationTypeRegistry.FixedValues),
    ];
    private static readonly Dictionary<string,string> Games=new(StringComparer.Ordinal){["ADAE"]="D",["CPUE"]="PT",["IPKE"]="HG",["IRBO"]="B",["IRAS"]="W",["IRDO"]="W2"};
    internal static string GameOf(string code)=>Games.TryGetValue(code,out string? game)?game:throw new ProfileV2Exception("target-unsupported","Este juego de DS no admite perfiles: "+code+".");
    internal static string NameOf(string game)=>game switch{"D"=>"Diamante","PT"=>"Platino","HG"=>"Oro HeartGold","B"=>"Negro","W"=>"Blanco","W2"=>"Blanco 2",_=>game};
    private static bool Seeded(string type)=>type==OperationTypeRegistry.Random;

    internal static IEnumerable<ProfileOperationContract> Contracts()=>Kinds.Select(k=>new ProfileOperationContract(new OperationType(Prefix+k.Id,k.Type),Set(Platform),Set([..Games.Values]),ProfileConfigSchema.OpenV1,
        Seeded(k.Type)?Set(ProfileOperationRegistry.RngDerived):Set(ProfileOperationRegistry.RngNone),Seeded(k.Type)?Set(DrSeed.Scheme):Set(),[],[],[],false,Seeded(k.Type)?"seeded":"exact",ProfileOperationRegistry.ExecutorAvailable,Set(),null));

    /// <summary>A recipe (the history of a project, or what an analysis found) as a profile: same operations, order and options; each run draws its own seeds.</summary>
    internal static ProfileV2Document FromRecipe(JsonObject recipe,string name,DateTime utcNow,string description="")
    {
        if(recipe["Format"]?.GetValue<string>()!=NdsProject.GlobalFormat||recipe["Version"]?.GetValue<int>()!=1)throw new ProfileV2Exception("format-unknown","Se requiere un Global Template de DS v1.");
        string game=GameOf(recipe["Game"]?.GetValue<string>()??"");
        if(recipe["Operations"] is not JsonArray {Count:>0} source)throw new ProfileV2Exception("operations-empty","La receta no contiene operaciones.");
        var operations=new List<ProfileV2Operation>();
        foreach(var node in source)
        {
            if(node is not JsonObject op)throw new ProfileV2Exception("operation-invalid","Operación vacía.");
            string kind=op["Kind"]?.GetValue<string>()??"";var known=Kinds.FirstOrDefault(k=>k.Kind==kind);if(known.Kind is null)throw new ProfileV2Exception("type-unknown","Operación de DS sin tipo de perfil: "+kind);
            var parameters=(JsonObject)op.DeepClone();if(Seeded(known.Type))Seed(parameters,0);
            var type=new OperationType(Prefix+known.Id,known.Type);
            operations.Add(new(Guid.NewGuid().ToString("D"),type.Id,type.Algorithm,Title(op),new JsonObject{["parameters"]=parameters},new(Seeded(known.Type)?ProfileOperationRegistry.RngDerived:ProfileOperationRegistry.RngNone),
                [],[],[],[],[],new("complete",[]),new(Seeded(known.Type)?"seeded":"exact"),""));
        }
        string now=ProfileV2.Utc(utcNow),app=typeof(NdsProfiles).Assembly.GetName().Version?.ToString()??"0";
        return ProfileV2.Read(ProfileV2.Write(new ProfileV2Document(ProfileV2.Format,ProfileV2.Version,Guid.NewGuid().ToString("D"),name.Trim(),"",description,now,now,new("Definitive Randomizer",app),
            new(Platform,game,ProfileV2.Platforms[Platform][game].Generation,[game]),new(app,[]),new(DrSeed.Scheme,ProfileV2.PerRun),operations.ToArray(),[],new("complete",[]),new("none"),
            new(SourceFormat,ProjectHistory.Hash(Encoding.UTF8.GetBytes(recipe.ToJsonString())),null,null,null),[],new("","",""))));
    }

    /// <summary>The recipe of one run: the operations of the profile in order, each random one with its own seed.</summary>
    internal static JsonObject ToRecipe(ProfileV2Document d,NdsProject project,ulong master)
    {
        string game=GameOf(project.Identity.Profile.GameCode);
        if(d.Target.Platform!=Platform)throw new ProfileV2Exception("target-unsupported","El perfil no es de Nintendo DS.");
        if(!d.Target.Games.Contains(game))throw new ProfileV2Exception("family-incompatible","El perfil es de "+string.Join(", ",d.Target.Games.Select(NameOf))+" y la ROM abierta es de "+NameOf(game)+".");
        if(d.Seed.Policy==ProfileV2.Fixed)master=DrSeed.Parse(d.Seed.Master!);
        var operations=new JsonArray();
        foreach(var op in d.Operations)
        {
            var known=Kinds.FirstOrDefault(k=>Prefix+k.Id==op.Type);if(known.Kind is null)throw new ProfileV2Exception("type-unknown","Operación sin ejecutor de DS: "+op.Type);
            if(op.Config["parameters"]?.DeepClone() is not JsonObject parameters||parameters["Kind"]?.GetValue<string>()!=known.Kind)throw new ProfileV2Exception("config-invalid","La configuración de "+op.Type+" no es válida.");
            if(Seeded(known.Type))Seed(parameters,(uint)DrSeed.ToSeed32(DrSeed.ForOperation(DrSeed.ForRom(master,0),Guid.ParseExact(op.Id,"D"))));
            operations.Add((JsonNode)parameters);
        }
        return new(){["Format"]=NdsProject.GlobalFormat,["Version"]=1,["Game"]=project.Identity.Profile.GameCode,["Title"]=d.Name,["Operations"]=operations};
    }

    /// <summary>Runs the profile on a twin of the project: the recipe to apply and how many values it changes. The project does not change.</summary>
    internal static NdsProfilePlan Plan(NdsProject project,ProfileV2Document d,ulong master)
    {
        var recipe=ToRecipe(d,project,master);int revision=project.Revision;
        using var twin=project.Twin();int before=twin.History.Count;twin.ApplyGlobal(recipe,newSeeds:false);
        return new(recipe,revision,twin.History.Count-before,twin.History.Skip(before).Sum(o=>o.Changes.Count));
    }
    internal static void Apply(NdsProject project,NdsProfilePlan plan)
    {
        if(project.Revision!=plan.Revision)throw new InvalidOperationException("El proyecto ha cambiado desde que preparaste el plan. Planifica de nuevo.");
        project.ApplyGlobal(plan.Recipe,newSeeds:false);
    }

    private static void Seed(JsonObject op,uint seed){foreach(string key in new[]{"Options","Tools"})if(op[key] is JsonObject o)o["Seed"]=seed;}
    private static string Title(JsonObject op)
    {
        string? action=op["Action"]?.GetValue<string>();
        string section=op["Section"]?.GetValue<string>() is {} s&&Enum.TryParse<pk3DS.Core.NDS.NdsSection>(s,out var known)?NdsProject.SectionName(known):"";
        string title=op["Kind"]!.GetValue<string>() switch{"Edit"=>"Editar "+section,"TrainerEdit1"=>"Entrenadores: equipos, niveles y objetos","Learnset"=>"Movimientos por nivel","Fields"=>"Datos adicionales de "+Table(op["Table"]?.GetValue<string>()),"Tweaks"=>"Ajustes del juego",_=>action??"Randomizar "+section};
        return title.Length>120?title[..120]:title;
    }
    private static string Table(string? key)=>key switch{"PokemonStats"=>"los Pokémon","Moves"=>"los movimientos","TrainerData"=>"los entrenadores","WildPokemon"=>"las zonas de captura",_=>key??""};
    private static HashSet<string> Set(params string[] values)=>new(values,StringComparer.Ordinal);
}
internal sealed record NdsProfilePlan(JsonObject Recipe,int Revision,int Operations,int Changes);
