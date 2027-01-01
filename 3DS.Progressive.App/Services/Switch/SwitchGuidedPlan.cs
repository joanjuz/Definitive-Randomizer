using pk3DS.Core.NX;
using ThreeDS.Progressive.Models;
namespace ThreeDS.Progressive.Services.Switch;

/// <summary>The guided randomization of Sword and Shield.</summary>
internal sealed class SwitchGuidedPlan:SessionGuidedPlan
{
    private const string Personal="Personal";
    private static readonly (string Key,SwordShieldDataSection? Section,string Title,string Description)[] Sections=
    [
        (Personal,null,"Pokémon","Estadísticas, tipos, habilidades, objetos equipados, captura y grupos huevo."),
        ("Moves",SwordShieldDataSection.Moves,"Movimientos","Propiedades de los movimientos; los aprendizajes se eligen por separado."),
        ("Evolutions",SwordShieldDataSection.Evolutions,"Evoluciones","Destinos de las evoluciones y formas de evolucionar."),
        (LevelUp,null,"Movimientos por nivel","Movimientos aprendidos al subir de nivel."),
        ("EggMoves",SwordShieldDataSection.EggMoves,"Movimientos huevo","Movimientos heredados por crianza."),
        ("MoveLists",SwordShieldDataSection.MoveLists,"MT, DT y tutores","Los movimientos que enseñan las MT, las DT y los tutores."),
        ("Machines",SwordShieldDataSection.Machines,"Compatibilidad MT/DT","Qué Pokémon aprenden cada MT, DT o tutor."),
        ("Trainers",SwordShieldDataSection.TrainerTeams,"Entrenadores","Equipos y opciones del randomizador de entrenadores."),
        ("Wild",null,"Encuentros","Pokémon salvajes, niveles, incursiones y Aventuras Dinamax."),
        ("StaticEncounters",SwordShieldDataSection.Statics,"Encuentros estáticos","Combates fijos."),
        ("Gifts",SwordShieldDataSection.Gifts,"Regalos e iniciales","Los iniciales y los Pokémon que te regalan."),
        ("Trades",SwordShieldDataSection.Trades,"Intercambios","Intercambios con personajes del juego."),
        ("FieldItems",null,"Objetos del mapa","Objetos visibles y ocultos del mapa."),
        ("Marts",SwordShieldDataSection.Shops,"Tiendas","Lo que venden las tiendas."),
        ("Items",SwordShieldDataSection.Items,"Precios","Precios de los objetos."),
        ("Pickup",SwordShieldDataSection.Pickup,"Recogida","Lo que encuentra la habilidad Recogida."),
    ];
    private readonly SwordShieldProject _project;
    internal SwitchGuidedPlan(SwordShieldProject project){_project=project;Choices=[..Sections.Select(s=>new GuidedChoice(new(s.Key,s.Title,s.Description)))];}
    internal override string Game=>_project.Identity.Game;
    internal override IReadOnlyList<GuidedChoice> Choices {get;}
    internal override int Operations=>_project.OperationCount;
    protected override ILevelUpSource Learnsets()=>new SwordShieldLevelUpSource(_project);
    internal override IProjectEditor? CreateEditor(string key,CancellationToken cancellationToken=default)=>key switch
    {
        Personal or LevelUp=>null,"Wild" or "FieldItems"=>new SwordShieldWorldEditor(_project,key=="FieldItems"),_=>new SwordShieldRecordEditor(_project,Sections.First(s=>s.Key==key).Section!.Value)
    };
    private static readonly string[] Main=["Stats","Types","Abilities","Items","Catch","Eggs"];
    internal override bool Acts(GuidedChoice choice)=>choice.Module.Key==Personal?Main.Any(k=>choice.Values.GetValueOrDefault(k)==1):base.Acts(choice);
    protected override IReadOnlyList<EditorGroup> Special(string key)=>key!=Personal?base.Special(key):
        [new("Qué randomizar",[Flag("Stats","Estadísticas"),Flag("Types","Tipos"),Flag("Abilities","Habilidades"),Flag("Items","Objetos equipados"),Flag("Catch","Ratio de captura"),Flag("Eggs","Grupos huevo")]),
         new("Estadísticas y tipos",[Flag("Shuffle","Reordenar estadísticas"),new("Deviation","Variación de estadísticas (%)",25,0,100),new("SingleTypeChance","Probabilidad de un solo tipo (%)",50,0,100)]),
         new("Habilidades",[Flag("WonderGuard","Permitir Superguarda"),Flag("BanTraps","Prohibir habilidades que impiden escapar"),Flag("FollowEvolutions","Las evoluciones heredan los tipos y las habilidades al azar")])];
    protected override int RunSpecial(GuidedChoice choice)
    {
        if(choice.Module.Key!=Personal)return base.RunSpecial(choice);
        int V(string key)=>choice.Values.GetValueOrDefault(key);bool On(string key)=>V(key)==1;
        var preview=_project.PreviewRandom(new SwordShieldRandomOptions(SwitchSeed.New32(),On("Types"),On("Abilities"),PreserveTypeCount:false,AllowWonderGuard:On("WonderGuard"),Stats:On("Stats")&&On("Shuffle"))
        {
            StatVariation=On("Stats")&&V("Deviation")>0,Deviation=V("Deviation"),SingleTypeChance=On("Types")?V("SingleTypeChance"):null,BanTrappingAbilities=On("BanTraps"),HeldItems=On("Items"),CatchRate=On("Catch"),EggGroups=On("Eggs"),
            FollowEvolutions=On("FollowEvolutions")&&(On("Types")||On("Abilities"))
        });
        if(preview.Changes.Count>0)_project.Apply(preview);return preview.Changes.Count;
    }
}
