using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using pk3DS.Core.BDSP;
using pk3DS.Core.Modding.Research;
using ThreeDS.Progressive.Services;
using CheckBox=System.Windows.Controls.CheckBox;
using TextBox=System.Windows.Controls.TextBox;
using UserControl=System.Windows.Controls.UserControl;

namespace ThreeDS.Progressive;

/// <summary>
/// The page of each mechanic of <see cref="GameCodeTweaksService"/>: it shows what the project has and turns it on or off. The operation goes to the
/// history with only what changed, and to the profiles made from it.
/// </summary>
internal sealed class CodeTweaksView:UserControl
{
    internal sealed record Option(string Key,string Title,string Help);
    internal sealed record Page(string Section,string Title,string Description,IReadOnlyList<Option> Options,string? Note=null);
    private static readonly Page[] Pages=
    [
        new("TweakExperience","Experiencia de los combates","Cambia cuánta experiencia dan los combates.",[new(CodeTweaks3ds.Exp,"Experiencia de los combates (%)","")]),
        new("TweakBattle","Combates","La velocidad de los combates, la mochila contra entrenadores y la mecánica de afecto.",
        [
            new(CodeTweaks3ds.Fast,"Combates más rápidos","Las barras de PS y de experiencia se mueven cuatro veces más rápido y cada mensaje espera la mitad. Los menús y las animaciones de los movimientos no cambian."),
            new(CodeTweaks3ds.Bag,"Sin mochila contra entrenadores","En los combates contra entrenadores no se pueden usar objetos de la mochila. Contra salvajes sigue igual."),
            new(CodeTweaks3ds.Affection,"Quitar la mecánica de afecto en combate","Los Pokémon con mucho cariño dejan de esquivar, aguantar con 1 PS, curarse solos o acertar más golpes críticos.")
        ]),
        new("TweakObey","Obediencia","Los Pokémon de intercambio te obedecen a cualquier nivel.",[new(CodeTweaks3ds.Obey,"Los Pokémon intercambiados siempre obedecen","Los que recibes en un intercambio te hacen caso siempre, tengan el nivel que tengan y sin importar cuántas medallas lleves. Así puedes usarlos hasta el tope de nivel que elijas.")]),
        new("TweakAbility","Habilidad sorpresa","La Cápsula Habilidad no te dice a qué habilidad va a cambiar.",[new(GameSecretTexts.Ability,"No decir la habilidad nueva","Al usar la cápsula, el juego solo pregunta si quieres cambiar la habilidad del Pokémon. La descubres cuando ya ha cambiado. Vale para todos los idiomas del juego.")]),
        new("TweakTrades","Intercambio sorpresa","Los personajes no te dicen qué Pokémon te van a dar.",[new(GameSecretTexts.Trades,"No decir qué Pokémon recibes","El diálogo nombra solo el Pokémon que te piden; el que te dan aparece como «Pokémon» y lo descubres al recibirlo. Vale para todos los idiomas del juego.")],GameSecretTexts.OneWay),
        new("TweakEndless","Objetos de uso infinito","Caramelos Raros, repelentes y curas que no se gastan.",
        [
            new(CodeTweaks3ds.Candy,"Caramelo Raro infinito","Al usar un Caramelo Raro no se gasta."),
            new(CodeTweaks3ds.Repel,"Repelente infinito","El Repelente, el Superrepelente y el Máximo Repelente no se gastan."),
            new(CodeTweaks3ds.Cure,"Cura infinita","Restaurar Todo, Revivir Máximo, Elixir Máximo y Ceniza Sagrada no se gastan fuera de combate. En combate se gastan como siempre.")
        ],"Necesitas tener al menos uno en la mochila. Si los vendes o los tiras, se pierden."),
        new("TweakSingle","Compra única","Las tiendas especiales venden una sola unidad de cada objeto.",[new(CodeTweaks3ds.Single,"Comprar cada objeto una sola vez","Vale para las tiendas especiales que cobran dinero. El mostrador normal de los Centros Pokémon, las tiendas de PB y las MT siguen igual.")]),
        new("TweakCenter","Centro Pokémon rápido","La enfermera cura al equipo sin la animación ni los mensajes de en medio.",[new(GameCodeTweaksService.Center,"Centro Pokémon rápido","La pregunta de antes y la despedida siguen igual.")]),
        new("TweakNurse","Motes y recordador en el Centro","La enfermera también cambia motes y recuerda movimientos.",[new(CodeTweaks3ds.Nurse,"Motes y movimientos con la enfermera","Habla con ella manteniendo R para cambiar el mote de un Pokémon, o manteniendo L para que recuerde un movimiento. Sin botones, cura como siempre.")],
            "Son los servicios del propio juego, con sus condiciones: recordar un movimiento cuesta una Escama Corazón y los Pokémon intercambiados no cambian de mote. Si en las opciones del juego usas L como A, habla con la enfermera pulsando A."),
        new("TweakText","Texto instantáneo","Cada mensaje aparece completo.",[new(CodeTweaks3ds.Text,"Texto instantáneo","Vale para la velocidad de texto rápida: elígela en las opciones del juego. Las otras dos siguen igual.")]),
    ];
    /// <summary>The pages this game has: in Gen7 the single purchase is in the shops and the obedience, beside the Mega forms.</summary>
    internal static IEnumerable<Page> For(GameProjectSession project)=>GameCodeTweaksService.Supports(project)?Pages.Where(p=>(p.Section!="TweakSingle"||GameCodeTweaksService.SupportsSinglePurchase(project))&&(p.Section!="TweakObey"||GameCodeTweaksService.SupportsObedience(project))):[];
    internal static bool Offers(GameProjectSession project,string section)=>For(project).Any(p=>p.Section==section);
    private readonly GameProjectSession _project;private readonly Page _page;private readonly Func<Task> _back;
    internal MechanicView? View{get;private set;}
    internal CodeTweaksView(GameProjectSession project,string section,Action back)
    {
        _project=project;_page=Pages.Single(p=>p.Section==section);_back=()=>{back();return Task.CompletedTask;};Show(null);
    }

    private void Show(string? message)
    {
        try
        {
            var service=new GameCodeTweaksService(_project);bool texts=_page.Options.Any(o=>GameSecretTexts.IsText(o.Key));var (now,blocked)=service.State(texts);
            var wanted=new Dictionary<string,int>(StringComparer.Ordinal);string? unlimited=null;
            View=new(new(_page.Section,_page.Title,_page.Description,v=>
            {
                foreach(var option in _page.Options)
                {
                    bool free=!blocked.ContainsKey(option.Key)&&!(option.Key==GameSecretTexts.Trades&&now[option.Key]==1);
                    // The page only asks what to do: the marker says that something was chosen, and the values go in «wanted».
                    if(option.Key==CodeTweaks3ds.Exp)
                    {
                        var row=new WrapPanel{IsEnabled=free};row.Children.Add(new TextBlock{Text=option.Title,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0)});
                        var box=new TextBox{Width=80,MaxLength=4,Text=now[option.Key].ToString()};AutomationProperties.SetName(box,"Experiencia de los combates en porcentaje");row.Children.Add(box);
                        v.Add(row,o=>
                        {
                            if(!int.TryParse(box.Text.Trim(),out int percent)||percent<CodeTweaks3ds.LeastExperience||percent>service.MostExperience)throw new ArgumentException($"La experiencia debe estar entre {CodeTweaks3ds.LeastExperience} y {service.MostExperience} %.");
                            wanted.Remove(option.Key);if(percent==now[option.Key])return o;
                            wanted[option.Key]=percent;return o with{ExperiencePercent=percent};
                        });
                        v.Note($"100 es la del juego, 200 el doble y 50 la mitad; de {CodeTweaks3ds.LeastExperience} a {service.MostExperience}. Los topes de nivel se respetan igual.");
                    }
                    else
                    {
                        var check=new CheckBox{Content=option.Title,IsChecked=now[option.Key]==1,IsEnabled=free};AutomationProperties.SetName(check,option.Title);
                        v.Add(check,o=>
                        {
                            int value=check.IsChecked==true?1:0;wanted.Remove(option.Key);if(value==now[option.Key])return o;
                            wanted[option.Key]=value;return o with{ExperiencePercent=100};
                        });
                        v.Help(option.Help);
                        if(option.Key!=CodeTweaks3ds.Single)continue;
                        v.Note("Cuando ya lo compraste, la tienda lo marca y avisa de que ya lo tienes. Si cancelas o no te llega el dinero, no cuenta. Empieza una partida nueva y no cambies después el orden de lo que venden esas tiendas: la partida recuerda el hueco de cada producto. Valen los primeros "+Gen6SinglePurchase.SlotsPerShop(GameCodeTweaksService.FamilyOf(_project)!)+" productos de cada tienda.");
                        v.Card("Objetos sin límite");v.Note("Los objetos marcados se pueden comprar las veces que quieras.");
                        var picker=new BdspSinglePurchasePicker(GameCodeTweaksService.SoldOnce(_project),Gen6SinglePurchase.Parse(service.Unlimited),_project.ItemNames){Margin=new Thickness(0,8,0,0),IsEnabled=free};
                        string List()=>picker.Items==BdspSinglePurchase.None?"":picker.Items;string had=List();
                        v.Add(picker,o=>
                        {
                            unlimited=null;if(List()==had)return o;
                            if(check.IsChecked!=true)throw new ArgumentException("Activa también la compra única: los objetos sin límite son para ella.");
                            unlimited=List();return o with{ExperiencePercent=100};
                        });
                    }
                }
                foreach(string why in _page.Options.Where(o=>blocked.ContainsKey(o.Key)).Select(o=>blocked[o.Key]).Distinct())v.Note("No disponible: "+why);
            },Note:_page.Note),[],_=>
            {
                var proposal=service.Change(wanted,unlimited);service.Apply(proposal);int count=proposal.Changes.Count(c=>c.Name=="Mecánicas de código");
                string done=count==1?"1 cambio aplicado. Queda en el Historial y se incluye al reconstruir la ROM.":count+" cambios aplicados. Quedan en el Historial y se incluyen al reconstruir la ROM.";
                Show(done);return done;
            },_back,message);
            Content=View;
        }
        catch(Exception e)when(e is IOException or InvalidDataException or NotSupportedException){View=null;Content=new Border{Padding=new Thickness(24,0,24,0),Child=MechanicView.Soft(_page.Title+" no disponible: "+MechanicView.Problem(e),24)};}
    }
}
