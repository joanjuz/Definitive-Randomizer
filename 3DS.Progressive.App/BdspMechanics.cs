using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using pk3DS.Core.BDSP;
using pk3DS.Core.NDS;
using ThreeDS.Progressive.Services.Bdsp;
using ComboBox=System.Windows.Controls.ComboBox;
using HorizontalAlignment=System.Windows.HorizontalAlignment;
using TextBox=System.Windows.Controls.TextBox;

namespace ThreeDS.Progressive;

/// <summary>The mechanics of Brilliant Diamond and Shining Pearl.</summary>
internal static class BdspMechanics
{
    private static readonly string[] CapNames=["Roco","Gardenia","Brega","Mananti","Fantina","Acerón","Inverna","Lectro","Liga"];
    private static readonly int[] Rolls=[0,2,4,8,16,32,64,128];

    internal static IReadOnlyList<Mechanic> Of(BdspSession session)
    {
        const string code=Mechanic.Code;
        List<Mechanic> all=
        [
            new("Experience","Experiencia","Cambia cuánta experiencia dan los combates y quién la recibe.",v=>{Experience(v," También cambia la experiencia por capturar.");Small(v,"Experience");},code),
            new("Caps","Tope de nivel","Un nivel máximo para tus Pokémon hasta vencer a cada líder y ganar la Liga.",v=>Caps(v,CapNames,session.Data.LeaderLevels),code),
            new("Obedience","Obediencia","Los Pokémon de intercambio te obedecen a cualquier nivel.",v=>Small(v,"Obedience"),code),
            new("Battle","Combates","Velocidad de los combates, mochila y mecánica de afecto.",v=>Small(v,"Battle"),code),
            new("Types","Tabla de tipos","Cambia la eficacia entre tipos: inversa, al azar o casilla a casilla.",v=>NdsMechanics.Chart(v,session.Data.TypeChartProblem,()=>(session.Data.TypeChart,session.Data.TypeNames))),
            new("Doubles","Combates dobles y varios equipos","Convierte combates en dobles y da a líderes, Alto Mando y rivales hasta cuatro equipos: el juego elige uno en cada combate. Se configuran al randomizar entrenadores, o a mano en cada uno.",null,code,"Trainers"),
            new("Text","Texto instantáneo","Cada línea de los mensajes aparece completa.",v=>Small(v,"Text"),code),
            new("Catching","Captura","Lo fácil que es atrapar a los Pokémon salvajes.",v=>
            {
                v.Switch("Captura más fácil","Todas las especies tienen el ratio de captura más alto (255).",o=>o.GuaranteedCatch,o=>o with{GuaranteedCatch=true});Small(v,"Catching");
            },code),
            new("Shiny","Probabilidad de shiny","Cuántas veces tira el juego para que un Pokémon salga shiny.",v=>Shiny(v,4096,"Vale para salvajes, Subsuelo, regalos y huevos, y también para los Pokémon de los entrenadores. El Amuleto Iris y el Poké Radar siguen sumando."),code),
            new("Endless","Objetos de uso infinito","Repelente, caramelo, cura y MT que no se gastan.",v=>
            {
                const string shop=" Es un objeto clave nuevo: se compra una sola vez, por 10 ₽, en cualquier tienda Pokémon.";
                v.Switch("Repelente Infinito","Se enciende al usarlo y se apaga al volver a usarlo."+shop,o=>o.EndlessRepel,o=>o with{EndlessRepel=true});
                v.Switch("Caramelo Infinito","Eliges cuántos niveles sube de una vez y respeta los topes de nivel."+shop,o=>o.EndlessCandy,o=>o with{EndlessCandy=true});
                v.Switch("Cura Infinita","Cura del todo a tu equipo en cualquier sitio, también en el Subsuelo, salvo durante un combate."+shop,o=>o.EndlessCure,o=>o with{EndlessCure=true});
                Small(v,"Endless");
            },code),
            new("Held","Objetos en combate","Qué pasa con los objetos equipados que se gastan, se pierden o se roban.",v=>
            {
                v.Switch("Objetos persistentes","Las bayas, la Banda Focus y los demás objetos que se gastan, se lanzan o te quitan vuelven al terminar el combate, contra entrenadores y contra salvajes. Lo que robes o cambies a un Pokémon salvaje te lo quedas. No afecta a la Torre Batalla ni a los combates en línea.",o=>o.PersistentItems,o=>o with{PersistentItems=true});
                Small(v,"Held");
            },code),
            new("Center","Centro Pokémon","La enfermera cura al equipo sin animaciones ni mensajes de en medio.",v=>
            {
                Small(v,"Center");v.Note("Para curar sin volver al Centro, mira la Cura Infinita en «Objetos de uso infinito».");
            }),
            new("Digging","Excavación del Subsuelo","Qué objetos salen al excavar y cuánto aguanta la pared.",v=>Digging(v,session),code),
            new("Underground","Pokémon del Subsuelo","Qué Pokémon salen en las guaridas, cómo se ven y la bicicleta en los túneles.",v=>Small(v,"Underground"),code),
            new("Legends","Legendarios","Qué pasa cuando debilitas a un legendario en lugar de capturarlo.",v=>Small(v,"Legends")),
            new("Events","Pokémon de evento y de cierto día","Los que piden un regalo por internet, una partida de otro juego o un día concreto.",v=>Small(v,"Events")),
            new("Wild","Miel y Poké Radar","Quita esperas y mala suerte a dos formas de encontrar Pokémon.",v=>Small(v,"Wild"),code),
            new("Menu","Menú del equipo","Recordar movimientos y cambiar el mote sin ir a ningún personaje.",v=>
            {
                v.Switch("Recordar movimientos","Opción gratuita al elegir un Pokémon del equipo. Solo aparece si tiene algún movimiento que recordar.",o=>o.RememberMoves,o=>o with{RememberMoves=true});
                v.Switch("Cambiar el mote","Si dejas el mote vacío, el Pokémon recupera el nombre de su especie.",o=>o.RenameInMenu,o=>o with{RenameInMenu=true});
            },code),
            new("Info","Información de los Pokémon","Datos que el juego esconde o enseña tarde.",v=>Small(v,"Info"),code),
            new("Breeding","Crianza y entrenamiento","Huevos, puntos de esfuerzo y Superentrenamiento.",v=>
            {
                v.Switch("Eclosión rápida","Los huevos se abren tras un solo ciclo de pasos.",o=>o.FastEggHatching,o=>o with{FastEggHatching=true});
                v.Switch("Sin puntos de esfuerzo al ganar combates",null,o=>o.NoEvYields,o=>o with{NoEvYields=true});Small(v,"Breeding");
            }),
            new("Prices","Tiendas y precios","Objetos evolutivos y mentas por medallas, precios y Caramelo Raro barato.",v=>
            {
                v.Switch("Precios equilibrados de objetos","Cada objeto cuesta según lo útil que es. Pensado para tiendas randomizadas.",o=>o.BalancedPrices,o=>o with{BalancedPrices=true});
                v.Switch("Caramelo Raro barato en las tiendas (10 ₽)","Se añade a todas las tiendas Pokémon.",o=>o.CheapRareCandy,o=>o with{CheapRareCandy=true});BadgeShop(v,session.Data.SoldByBadges,BdspBadgeShop.Groups,session.Data.ItemNames,$"Las piedras y los demás objetos conservan su precio. Las mentas pasan de 20 a {BdspBadgeShop.MintPrice} ₽.");
            }),
            new("SinglePurchase","Compra única","Las tiendas especiales venden una sola unidad de cada objeto.",v=>SinglePurchase(v,new(session.Data),"Vale para el segundo mostrador de las tiendas Pokémon, las tiendas especiales, los Grandes Almacenes y los puestos de la Torre Batalla. El mostrador principal, las pegatinas y el Subsuelo siguen igual.","Cada tienda recuerda lo que ya te vendió, y te lo dice si lo vuelves a pedir."),code),
            new("Trades","Intercambios","Los personajes aceptan cualquier Pokémon y no dicen cuál te dan.",v=>
            {
                v.Switch("Aceptar cualquier Pokémon","Vale cualquiera que no sea un huevo, aunque el diálogo siga nombrando el que pedían.",o=>o.TradeAnyPokemon,o=>o with{TradeAnyPokemon=true});Small(v,"Trades");
                v.Note("La Cápsula y el Parche Habilidad ya preguntan en este juego sin decir la habilidad nueva.");
            },code),
            new("Graphics","Imagen","El desenfoque del mapa.",v=>Small(v,"Graphics"),code),
        ];
        // The change of the program and its data go in two folders of the mod.
        return [..all.Select(m=>m.Tag==code?m with{Note="Modifica el programa del juego: al instalar el mod, copia siempre juntas sus carpetas exefs y romfs."}:m)];
    }

    private static void Small(MechanicView view,string mechanic)
    {
        foreach(var change in BdspSmallChange.All.Where(c=>c.Mechanic==mechanic))
            view.Switch(change.Title,change.Help,o=>o.SwitchChanges.HasFlag(change.Key),o=>o with{SwitchChanges=o.SwitchChanges|change.Key});
    }

    internal static void Experience(MechanicView view,string note="")
    {
        int now=view.Last(o=>o.ExperiencePercent,p=>p!=0,100);if(now!=100)view.Applied();
        var row=new WrapPanel();row.Children.Add(new TextBlock{Text="Experiencia de los combates (%)",VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,10,0)});
        var box=new TextBox{Width=80,MaxLength=4,Text=now.ToString()};AutomationProperties.SetName(box,"Experiencia de los combates en porcentaje");row.Children.Add(box);
        view.Add(row,o=>
        {
            if(box.Text.Trim()==now.ToString())return o;
            if(!int.TryParse(box.Text.Trim(),out int percent)||percent is <BdspExtras.LeastExperience or >BdspExtras.MostExperience)throw new ArgumentException($"La experiencia debe estar entre {BdspExtras.LeastExperience} y {BdspExtras.MostExperience} %.");
            return o with{ExperiencePercent=percent};
        });
        view.Note($"100 es la del juego, 200 el doble y 50 la mitad; de {BdspExtras.LeastExperience} a {BdspExtras.MostExperience}. Los topes de nivel se respetan igual."+note);
    }

    internal static void Caps(MechanicView view,IReadOnlyList<string> names,Func<IReadOnlyList<int>> leaders)
    {
        string applied=view.Last(o=>o.PlayerLevelCaps??"",c=>c.Length>0,"");
        if(applied.Length>0)view.Applied();
        var on=new System.Windows.Controls.CheckBox{Content="Limitar el nivel de tus Pokémon según las medallas",IsChecked=applied.Length>0};AutomationProperties.SetName(on,"Limitar el nivel de tus Pokémon según las medallas");view.Add(on);
        view.Help("Cada número es el nivel máximo hasta vencer a ese líder; el último, hasta ganar la Liga. Al llegar al tope, el Pokémon deja de ganar experiencia y los caramelos no le suben de nivel. Después de la Liga no hay tope.");
        var values=applied.Length>0?applied.Split(','):[..leaders().Select(l=>l.ToString())];var levels=new WrapPanel{Margin=new Thickness(24,8,0,0)};
        var boxes=names.Select((name,i)=>
        {
            var cell=new StackPanel{Margin=new Thickness(0,0,10,6)};var box=new TextBox{Width=64,MaxLength=3,Text=values[i]};AutomationProperties.SetName(box,"Tope de nivel hasta vencer: "+name);
            cell.Children.Add(new TextBlock{Text=name,FontSize=12,Margin=new Thickness(0,0,0,3)});cell.Children.Add(box);levels.Children.Add(cell);return box;
        }).ToArray();
        view.Add(levels,o=>on.IsChecked==true&&string.Join(',',boxes.Select(b=>b.Text.Trim())) is var caps&&caps!=applied?o with{PlayerLevelCaps=caps}:o);
        view.Help(applied.Length>0?"Estos son los topes aplicados; puedes cambiarlos y volver a aplicar.":"Los niveles iniciales son los actuales de los líderes: si vas a cambiar los entrenadores, hazlo antes.");
        void Enable(){foreach(var b in boxes)b.IsEnabled=on.IsChecked==true;}on.Checked+=(_,_)=>Enable();on.Unchecked+=(_,_)=>Enable();Enable();
        // Caps are changed here, but only the history takes them away.
        if(applied.Length>0)on.IsEnabled=false;
    }

    internal static void Shiny(MechanicView view,int odds,string note)
    {
        int now=view.Last(o=>o.ShinyRolls,r=>r!=0,0);if(now!=0)view.Applied();
        // A profile can bring a number of rolls that is not in the list.
        int[] rolls=Rolls.Contains(now)?Rolls:[..Rolls,now];
        var choice=new ComboBox{MinWidth=220,HorizontalAlignment=HorizontalAlignment.Left,SelectedIndex=Array.IndexOf(rolls,now),ItemsSource=rolls.Select(r=>r==0?$"La del juego (1 entre {odds})":$"1 entre {BdspExtras.OddsOf(r,odds)}").ToArray()};AutomationProperties.SetName(choice,"Probabilidad de shiny");
        view.Add(choice,o=>rolls[choice.SelectedIndex]==now?o:rolls[choice.SelectedIndex]==0?throw new ArgumentException("Para volver a la probabilidad del juego, deshaz la operación desde Inicio."):o with{ShinyRolls=rolls[choice.SelectedIndex]});
        view.Note(note);
    }

    private static readonly string[] ShopBadges=["No se venden","Desde el principio","Con 1 medalla",..Enumerable.Range(2,7).Select(n=>$"Con {n} medallas")];
    internal static void BadgeShop(MechanicView view,string? now,IReadOnlyList<BdspBadgeShop.Group> groups,IReadOnlyList<string> items,string note,IReadOnlyList<int>? steps=null,bool trials=false)
    {
        view.Card(trials?"A la venta según las pruebas superadas":"A la venta según las medallas");
        if(now is not null)view.Applied();
        int[] badges=now is null?[..groups.Select(_=>BdspBadgeShop.NotSold)]:[..now.Split(',').Select(int.Parse)];
        badges=[..badges,..Enumerable.Repeat(BdspBadgeShop.NotSold,groups.Count-badges.Length)];
        view.Help("Se añaden al mostrador principal de todas las tiendas Pokémon, junto a lo que ya venden.");
        // What each line of the lists means: not sold, or the badges it asks for.
        int[] values=[BdspBadgeShop.NotSold,..steps??[..Enumerable.Range(0,BdspBadgeShop.Badges+1)]];
        var boxes=groups.Select((group,i)=>
        {
            var row=new StackPanel{Margin=new Thickness(0,8,0,0)};row.Children.Add(new TextBlock{Text=group.Name,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,4)});
            var box=new ComboBox{MinWidth=220,HorizontalAlignment=HorizontalAlignment.Left,ItemsSource=values.Select(b=>trials?ShopBadges[b+1].Replace("medalla","prueba"):ShopBadges[b+1]).ToArray(),SelectedIndex=Array.IndexOf(values,badges[i]),ToolTip=string.Join(", ",group.Items.Select(n=>items[n]=="???"?group.Name:items[n]))};AutomationProperties.SetName(box,group.Name);
            row.Children.Add(box);view.Add(row);return box;
        }).ToArray();
        var suggest=new System.Windows.Controls.Button{Content="Usar el reparto recomendado",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,12,0,0)};EditorPresentation.StyleAction(suggest,EditorPresentation.ActionRole.Secondary);
        suggest.Click+=(_,_)=>{for(int i=0;i<boxes.Length;i++)boxes[i].SelectedIndex=Array.IndexOf(values,groups[i].Suggested);};
        view.Add(suggest,o=>string.Join(',',boxes.Select(b=>values[b.SelectedIndex])) is var chosen&&chosen==string.Join(',',badges)?o:o with{BadgeShop=chosen});
        view.Note(note);
    }

    internal static void SinglePurchase(MechanicView view,BdspSinglePurchasePicker picker,string where,string how)
    {
        var on=view.Switch("Comprar cada objeto una sola vez",where,o=>o.SinglePurchase,o=>o with{SinglePurchase=true});
        view.Note(how+" Si cancelas o no te llega el dinero, no cuenta. Empieza una partida nueva y no cambies después lo que venden esas tiendas: la partida recuerda el hueco de cada producto.");
        view.Card("Objetos sin límite");view.Note("Los objetos marcados se pueden comprar las veces que quieras.");
        picker.Margin=new Thickness(0,8,0,0);string was=picker.Items;
        view.Add(picker,o=>picker.Items==was?o:on.IsChecked==true?o with{SinglePurchase=true,UnlimitedItems=picker.Items}:throw new ArgumentException("Activa también la compra única: los objetos sin límite son para ella."));
    }

    private static void Digging(MechanicView view,BdspSession session)
    {
        view.Card("La pared");Small(view,"Digging");
        view.Card("Qué objetos salen");
        if(!session.Data.HasDigging){view.Note("Esta extracción no tiene los objetos que se excavan en el Subsuelo.");return;}
        if(view.Was(o=>o.DiggingBans is {Length:>0}||o.DiggingAdds is {Length:>0}))view.Applied();
        var picker=new BdspDiggingPicker(session.Data);string? bans=picker.Bans,adds=picker.Adds;
        view.Add(picker,o=>(picker.Bans==bans?o:o with{DiggingBans=picker.Bans??"0"}) is var made&&picker.Adds==adds?made:made with{DiggingAdds=picker.Adds??"0"});
    }
}
