using System.IO;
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
        ("Edit","edit",OperationTypeRegistry.FixedValues),("TrainerEdit1","trainer-edit",OperationTypeRegistry.FixedValues),("Learnset","learnset",OperationTypeRegistry.FixedValues),("Text","text",OperationTypeRegistry.FixedValues),("Fields","fields",OperationTypeRegistry.FixedValues),
    ];
    private static readonly Dictionary<string,string> Games=new(StringComparer.Ordinal){["ADAE"]="D",["CPUE"]="PT",["IPKE"]="HG",["IRBO"]="B",["IRAS"]="W",["IRDO"]="W2",["IMWE"]="BB2",["APAE"]="P",["IPGS"]="SS",["IRES"]="B2",["BD"]="BD",["SP"]="SP"};
    internal static string GameOf(string code)=>Games.TryGetValue(code,out string? game)?game:throw new ProfileV2Exception("target-unsupported","Este juego de DS no admite perfiles: "+code+".");
    internal static string NameOf(string game)=>game switch{"D"=>"Diamante","PT"=>"Platino","HG"=>"Oro HeartGold","B"=>"Negro","W"=>"Blanco","W2"=>"Blanco 2","P"=>"Perla","SS"=>"Plata SoulSilver","B2"=>"Negro 2","BB2"=>"Boundless Black 2","BD"=>"Diamante Brillante","SP"=>"Perla Reluciente",BdspFamily=>"Diamante Brillante y Perla Reluciente",_=>game};
    // Brilliant Diamond and Shining Pearl run the same operations, on the Switch platform and with their own types. They share one family: both have
    // the same trainers, zones and scripts, so a profile of one holds on the other.
    internal const string BdspFamily="BDSP",BdspPlatform="switch",BdspPrefix="bdsp.",BdspSourceFormat="bdsp-global-v1";
    private static bool Bdsp(string game)=>game is "BD" or "SP" or BdspFamily;
    internal static string PlatformOf(string game)=>Bdsp(game)?BdspPlatform:Platform;
    internal static string FamilyOf(string game)=>Bdsp(game)?BdspFamily:game;
    private static string PrefixOf(string game)=>Bdsp(game)?BdspPrefix:Prefix;
    private static string FormatOf(string game)=>Bdsp(game)?ThreeDS.Progressive.Services.Bdsp.BdspSession.Format:NdsProject.GlobalFormat;
    /// <summary>Whether a profile of the library is for this game.</summary>
    internal static bool IsFor(ProfileV2Document d,string game)=>d.Target.Platform==PlatformOf(game)&&d.Target.Family==FamilyOf(game)&&d.Target.Games.Contains(game);
    internal static bool IsFamily(string family)=>family==BdspFamily||Games.ContainsValue(family);
    internal static string CodeOf(string game)=>Games.Single(g=>g.Value==game).Key;
    /// <summary>The story chronology of the game (<see cref="TrainerStoryProfile"/>).</summary>
    internal static string StoryKeyOf(string game)=>game switch{"D" or "P"=>"DP","PT"=>"Pt","HG" or "SS"=>"HGSS","B" or "W"=>"BW","W2" or "B2"=>"B2W2","BD" or "SP" or BdspFamily=>BdspFamily,_=>""};
    private static bool Seeded(string type)=>type==OperationTypeRegistry.Random;

    internal static IEnumerable<ProfileOperationContract> Contracts()=>Contracts(Prefix,Platform,[..Games.Values.Where(g=>!Bdsp(g))],Kinds).Concat(Contracts(BdspPrefix,BdspPlatform,[BdspFamily],Kinds.Where(k=>k.Kind!="Fields")));
    private static IEnumerable<ProfileOperationContract> Contracts(string prefix,string platform,string[] families,IEnumerable<(string Kind,string Id,string Type)> kinds)=>kinds.Select(k=>new ProfileOperationContract(new OperationType(prefix+k.Id,k.Type),Set(platform),Set(families),ProfileConfigSchema.OpenV1,
        Seeded(k.Type)?Set(ProfileOperationRegistry.RngDerived):Set(ProfileOperationRegistry.RngNone),Seeded(k.Type)?Set(DrSeed.Scheme):Set(),[],[],[],false,Seeded(k.Type)?"seeded":"exact",ProfileOperationRegistry.ExecutorAvailable,Set(),null));

    /// <summary>A recipe (the history of a project, or what an analysis found) as a profile: same operations, order and options; each run draws its own seeds.</summary>
    internal static ProfileV2Document FromRecipe(JsonObject recipe,string name,DateTime utcNow,string description="")
    {
        string game=GameOf(recipe["Game"]?.GetValue<string>()??""),family=FamilyOf(game),platform=PlatformOf(game);var known=ProfileV2.Platforms[platform][family];
        if(recipe["Format"]?.GetValue<string>()!=FormatOf(game)||recipe["Version"]?.GetValue<int>()!=1)throw new ProfileV2Exception("format-unknown","Se requiere un Global Template v1 de "+NameOf(game)+".");
        if(recipe["Operations"] is not JsonArray {Count:>0} source)throw new ProfileV2Exception("operations-empty","La receta no contiene operaciones.");
        var operations=new List<ProfileV2Operation>();
        foreach(var node in source)
        {
            if(node is not JsonObject op)throw new ProfileV2Exception("operation-invalid","Operación vacía.");
            operations.Add(Operation(op,Guid.NewGuid().ToString("D"),Title(op),family));
        }
        string now=ProfileV2.Utc(utcNow),app=typeof(NdsProfiles).Assembly.GetName().Version?.ToString()??"0";
        return ProfileV2.Read(ProfileV2.Write(new ProfileV2Document(ProfileV2.Format,ProfileV2.Version,Guid.NewGuid().ToString("D"),name.Trim(),"",description,now,now,new("Definitive Randomizer",app),
            new(platform,family,known.Generation,known.Games),new(app,[]),new(DrSeed.Scheme,ProfileV2.PerRun),operations.ToArray(),[],new("complete",[]),new("none"),
            new(Bdsp(game)?BdspSourceFormat:SourceFormat,ProjectHistory.Hash(Encoding.UTF8.GetBytes(recipe.ToJsonString())),null,null,null),[],new("","",""))));
    }

    /// <summary>One recipe operation as a profile operation, without its seed: each run derives it.</summary>
    internal static ProfileV2Operation Operation(JsonObject op,string id,string title,string family="")
    {
        string kind=op["Kind"]?.GetValue<string>()??"";var known=Kinds.FirstOrDefault(k=>k.Kind==kind);if(known.Kind is null)throw new ProfileV2Exception("type-unknown","Operación sin tipo de perfil: "+kind);
        var parameters=(JsonObject)op.DeepClone();bool seeded=Seeded(known.Type);if(seeded)Seed(parameters,0);
        var type=new OperationType(PrefixOf(family)+known.Id,known.Type);
        return new(id,type.Id,type.Algorithm,title,new JsonObject{["parameters"]=parameters},new(seeded?ProfileOperationRegistry.RngDerived:ProfileOperationRegistry.RngNone),[],[],[],[],[],new("complete",[]),new(seeded?"seeded":"exact"),"");
    }

    /// <summary>
    /// The recipe of one run (ROM <paramref name="rom"/> of a Batch, from 0): the operations of the profile in order, each random one with its own
    /// seed. <paramref name="selection"/> limits it to some operations (an official profile with its add-ons); the seeds do not depend on it.
    /// </summary>
    internal static JsonObject ToRecipe(ProfileV2Document d,string gameCode,ulong master,int rom=0,IReadOnlyCollection<string>? selection=null)
    {
        string game=GameOf(gameCode);
        if(d.Target.Platform!=PlatformOf(game))throw new ProfileV2Exception("target-unsupported","El perfil no es de "+(Bdsp(game)?NameOf(BdspFamily):"Nintendo DS")+".");
        if(d.Target.Family!=FamilyOf(game)||!d.Target.Games.Contains(game))throw new ProfileV2Exception("family-incompatible","El perfil es de "+(IsFamily(d.Target.Family)?string.Join(", ",d.Target.Games.Select(NameOf)):d.Target.Family)+" y el juego abierto es "+NameOf(game)+".");
        if(d.Seed.Policy==ProfileV2.Fixed)master=DrSeed.Parse(d.Seed.Master!);
        var chosen=(selection??d.Operations.Select(o=>o.Id)).ToHashSet(StringComparer.Ordinal);
        if(chosen.Count==0)throw new ProfileV2Exception("operations-empty","La selección no contiene operaciones.");
        if(ProfileV2.SelectionProblem(d,chosen) is {} problem)throw new ProfileV2Exception("selection-invalid",problem);
        var operations=new JsonArray();
        foreach(var op in d.Operations.Where(o=>chosen.Contains(o.Id)))
        {
            var known=Kinds.FirstOrDefault(k=>PrefixOf(game)+k.Id==op.Type);if(known.Kind is null)throw new ProfileV2Exception("type-unknown","Operación sin ejecutor en este juego: "+op.Type);
            if(op.Config["parameters"]?.DeepClone() is not JsonObject parameters||parameters["Kind"]?.GetValue<string>()!=known.Kind)throw new ProfileV2Exception("config-invalid","La configuración de "+op.Type+" no es válida.");
            if(Seeded(known.Type))Seed(parameters,(uint)DrSeed.ToSeed32(DrSeed.ForOperation(DrSeed.ForRom(master,rom),Guid.ParseExact(op.Id,"D"))));
            operations.Add((JsonNode)parameters);
        }
        return new(){["Format"]=FormatOf(game),["Version"]=1,["Game"]=gameCode,["Title"]=d.Name,["Operations"]=operations};
    }

    /// <summary>Runs the profile on a twin of the project: the recipe to apply and how many values it changes. The project does not change.</summary>
    internal static NdsProfilePlan Plan(NdsSession project,ProfileV2Document d,ulong master,IReadOnlyCollection<string>? selection=null)
    {
        var recipe=ToRecipe(d,project.GameCode,master,0,selection);int revision=project.Revision;
        using var twin=project.Twin();int before=twin.History.Count;twin.ApplyGlobal(recipe,newSeeds:false);
        return new(recipe,revision,twin.History.Count-before,twin.History.Skip(before).Sum(o=>o.Changes.Count),LevelGuide(twin));
    }
    internal static void Apply(NdsSession project,NdsProfilePlan plan)
    {
        if(project.Revision!=plan.Revision)throw new InvalidOperationException("El proyecto ha cambiado desde que preparaste el plan. Planifica de nuevo.");
        project.ApplyGlobal(plan.Recipe,newSeeds:false);
    }

    internal const string BoundlessNotice="Boundless Black 2 (beta): son las opciones del perfil de Blanco 2 aplicadas a las 1025 especies y a los datos del hack. Los niveles parten de los del propio hack, que no se han medido, y la tabla de tipos no cambia.";
    /// <summary>The catalog family a game takes its official profiles from: Pearl, SoulSilver and Black 2 use those of their sister, with the same trainers and tables, and Boundless Black 2 adapts those of White 2.</summary>
    internal static string OfficialFamily(string game)=>game switch{"BB2" or "B2"=>"W2","P"=>"D","SS"=>"HG","BD" or "SP"=>BdspFamily,_=>game};
    /// <summary>The official profile of the catalog for this game, with the add-ons chosen: each DS game is a family with one document.</summary>
    internal static OfficialSelection Select(OfficialCatalog catalog,string key,string game,IReadOnlyCollection<string> addons)=>
        Bdsp(game)?catalog.Select(key,BdspFamily,null,addons):game=="BB2"?ForBoundless(catalog.Select(key,OfficialFamily(game),null,addons)):OfficialFamily(game)!=game?ForSister(catalog.Select(key,OfficialFamily(game),null,addons),game):catalog.Select(key,game,null,addons);

    /// <summary>The selection of a game for its sister: the same operations, which only carry options, in a document of its own.</summary>
    private static OfficialSelection ForSister(OfficialSelection s,string game)
    {
        string source=s.Document.Target.Family;
        return s with{Document=ProfileV2.Seal(s.Document with{Id=OwnId(s,game),Description=s.Document.Description.Replace(NameOf(source),NameOf(game)+", desde el de "+NameOf(source),StringComparison.Ordinal),
            Target=s.Document.Target with{Family=game,Games=[game]}})};
    }
    private static string OwnId(OfficialSelection s,string game)=>new Guid(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(s.Document.Id+"/"+game))[..16]).ToString("D");

    /// <summary>
    /// The selection of White 2 for Boundless Black 2. Those profiles only carry options, with no ids of the game, so they hold on the hack; the type
    /// chart is the exception, since it keeps its own in code that is not changed. Operations keep their identities; the document gets its own.
    /// </summary>
    internal static OfficialSelection ForBoundless(OfficialSelection s)
    {
        static bool Kept(ProfileV2Operation o)=>o.Config["parameters"]?["Options"] is not {} options||options["TypeChart"]?.GetValue<string>() is null or "Keep"&&options["ChartCells"] is null;
        var gone=s.Document.Operations.Where(o=>!Kept(o)).Select(o=>o.Id).ToHashSet(StringComparer.Ordinal);
        string[] Rest(string[] ids)=>ids.Where(i=>!gone.Contains(i)).ToArray();
        var operations=s.Document.Operations.Where(o=>!gone.Contains(o.Id)).Select(o=>o with{After=Rest(o.After),Conflicts=Rest(o.Conflicts),DependsOn=o.DependsOn is null?null:Rest(o.DependsOn) is {Length:>0} rest?rest:null}).ToArray();
        var document=ProfileV2.Seal(s.Document with{Id=OwnId(s,"BB2"),Description=s.Document.Description.Replace("Blanco 2","Boundless Black 2, desde el de Blanco 2",StringComparison.Ordinal),
            Target=s.Document.Target with{Family="BB2",Games=["BB2"]},Operations=operations});
        var selection=s.Selection.Where(i=>!gone.Contains(i)).ToArray();
        if(selection.Length==0)throw new OfficialCatalogException("operations-empty",s.Profile.Key+" no tiene operaciones para Boundless Black 2.");
        // An add-on with nothing left to run in this game is not offered.
        var documentAddons=s.Entry.Addons.Where(a=>a.Operations.Any(o=>!gone.Contains(o))).Select(a=>a.Addon).ToHashSet(StringComparer.Ordinal);
        var profile=s.Profile with{Addons=s.Profile.Addons.Where(a=>documentAddons.Contains(a.Key)||!a.Families.Contains("W2")).ToArray()};
        return s with{Profile=profile,Document=document,Selection=selection,Addons=s.Addons.Where(documentAddons.Contains).ToArray(),Warnings=[BoundlessNotice,..s.Warnings]};
    }
    /// <summary>A user profile with the operations an official selection runs, and only those. They keep their identities, so the same master gives the same ROM.</summary>
    internal static ProfileV2Document CopyOf(OfficialSelection s,DateTime utcNow)
    {
        var chosen=s.Selection.ToHashSet(StringComparer.Ordinal);string name=s.Document.Name+" (copia)";
        var operations=s.Document.Operations.Where(o=>chosen.Contains(o.Id)).Select(o=>o with{Conflicts=o.Conflicts.Where(chosen.Contains).ToArray()}).ToArray();
        return ProfileV2.Duplicate(s.Document with{Operations=operations},Guid.NewGuid(),name.Length>120?name[..120]:name,utcNow);
    }

    /// <summary>The highest level of each story boss in the project as it is now. Empty on a romhack whose bosses are not those of the chronology.</summary>
    internal static IReadOnlyList<string> LevelGuide(NdsSession project)
    {
        if(TrainerStoryProfile.Load(StoryKeyOf(GameOf(project.GameCode))) is not {} story)return [];
        static Dictionary<int,int> Aces(IReadOnlyList<pk3DS.Core.NDS.Gen5Trainer> trainers)=>trainers.Where(t=>t.Team.Count>0).ToDictionary(t=>t.Id,t=>t.Team.Max(p=>p.Level));
        var original=Aces(project.OriginalTrainers());if(!story.Matches(id=>original.TryGetValue(id,out int a)?a:null))return [];
        var now=Aces(project.Trainers());return [..story.Stages.Select(s=>s.Name+": "+string.Join(" / ",s.Milestones.Where(now.ContainsKey).Select(id=>now[id]).Distinct()))];
    }

    internal const string BatchFormat="DefinitiveRandomizer.NdsBatch";
    /// <summary>
    /// A Batch of a profile: ROM i (from 0) is the run of ROM i of the master, as in 3DS and Sword/Shield, from the source ROM and not from the
    /// session. Next to the ROMs, <c>nombre-lote.json</c> records what is needed to repeat it: profile, operations, master and SHA-256 of each ROM.
    /// </summary>
    internal static IReadOnlyList<string> Batch(NdsSession project,ProfileV2Document d,ulong master,int count,string folder,string name,OfficialSelection? official=null,IProgress<string>? progress=null,CancellationToken cancel=default)
    {
        if(d.Seed.Policy==ProfileV2.Fixed)master=DrSeed.Parse(d.Seed.Master!);
        string code=project.GameCode,report=Path.Combine(folder,name+"-lote.json");var selection=official?.Selection;
        ToRecipe(d,code,master,0,selection);
        if(File.Exists(report))throw new IOException("Ya existe "+report+"; elige otro nombre o carpeta.");
        var roms=new JsonArray();
        void Report()=>File.WriteAllText(report,new JsonObject{["Format"]=BatchFormat,["Version"]=1,["Game"]=code,["Profile"]=new JsonObject{["Id"]=d.Id,["Name"]=d.Name,["OperationsSha256"]=d.Integrity.OperationsSha256,
            ["Operations"]=selection is null?null:new JsonArray([..selection.Select(o=>(JsonNode?)o)]),["Addons"]=official is null?null:new JsonArray([..official.Addons.Select(a=>(JsonNode?)a)])},
            ["Seed"]=new JsonObject{["Scheme"]=DrSeed.Scheme,["Master"]=DrSeed.Format(master)},["Requested"]=count,["Roms"]=roms.DeepClone()}.ToJsonString(NdsSession.RecipeJson),new UTF8Encoding(false));
        return project.Batch(rom=>ToRecipe(d,code,master,rom,selection),newSeeds:false,count,folder,name,progress,cancel,(made,path)=>
        {
            roms.Add((JsonNode)new JsonObject{["Rom"]=roms.Count+1,["File"]=Path.GetFileName(path),["Sha256"]=Sum(path),["Bosses"]=new JsonArray([..LevelGuide(made).Select(l=>(JsonNode?)l)])});
            Report();
        });
    }

    /// <summary>SHA-256 of a ROM, or of the game files of a mod folder with their names, in order.</summary>
    internal static string Sum(string path)
    {
        using var sha=System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        void Add(string file){using var stream=File.OpenRead(file);byte[] buffer=new byte[1<<20];for(int n;(n=stream.Read(buffer))>0;)sha.AppendData(buffer,0,n);}
        if(!Directory.Exists(path))Add(path);
        else foreach(string file in Directory.EnumerateFiles(path,"*",SearchOption.AllDirectories).Where(f=>f.Contains("StreamingAssets",StringComparison.Ordinal)).Order(StringComparer.Ordinal)){sha.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(path,file).Replace('\\','/')));Add(file);}
        return Convert.ToHexString(sha.GetHashAndReset());
    }
    private static void Seed(JsonObject op,uint seed){foreach(string key in new[]{"Options","Tools"})if(op[key] is JsonObject o)o["Seed"]=seed;}
    private static string Title(JsonObject op)
    {
        string? action=op["Action"]?.GetValue<string>();
        string section=op["Section"]?.GetValue<string>() is {} s&&Enum.TryParse<pk3DS.Core.NDS.NdsSection>(s,out var known)?NdsSession.SectionName(known):"";
        string title=op["Kind"]!.GetValue<string>() switch{"Edit"=>"Editar "+section,"TrainerEdit1"=>"Entrenadores: equipos, niveles y objetos","Learnset"=>"Movimientos por nivel","Text"=>"Textos","Fields"=>"Datos adicionales de "+Table(op["Table"]?.GetValue<string>()),"Tweaks"=>"Mecánicas",_=>action??"Randomizar "+section};
        return title.Length>120?title[..120]:title;
    }
    private static string Table(string? key)=>key switch{"PokemonStats"=>"los Pokémon","Moves"=>"los movimientos","TrainerData"=>"los entrenadores","WildPokemon"=>"las zonas de captura",_=>key??""};
    private static HashSet<string> Set(params string[] values)=>new(values,StringComparer.Ordinal);
}
internal sealed record NdsProfilePlan(JsonObject Recipe,int Revision,int Operations,int Changes,IReadOnlyList<string> Levels);
