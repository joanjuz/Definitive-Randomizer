using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using pk3DS.Core.BDSP;
using pk3DS.Core.NDS;
using ThreeDS.Progressive.Services.Nds;
using ComboBox=System.Windows.Controls.ComboBox;

namespace ThreeDS.Progressive;

/// <summary>The mechanics of the Nintendo DS games: only the ones the open ROM has.</summary>
internal static class NdsMechanics
{
    internal static IReadOnlyList<Mechanic> Of(NdsProject project)
    {
        bool gen4=project.Generation==4,program=project.Arm9TweaksProblem is null,code=gen4&&program,shoes=!gen4||program;
        const string patch=Mechanic.Code;
        var all=new List<Mechanic>();
        bool own=project.OwnCodeProblem is null;
        if(project.OwnBattles)
        {
            all.Add(new("Experience","Experiencia","Cambia cuánta experiencia dan los combates.",v=>BdspMechanics.Experience(v),patch));
            all.Add(new("Caps","Tope de nivel","Un nivel máximo para tus Pokémon hasta vencer a cada líder y ganar la Liga.",v=>BdspMechanics.Caps(v,project.CapNames,project.LeaderLevels),patch));
            all.Add(new("Obedience","Obediencia","Los Pokémon de intercambio te obedecen a cualquier nivel.",v=>v.Switch("Los Pokémon intercambiados siempre obedecen","Los que recibes en un intercambio te hacen caso siempre, tengan el nivel que tengan y sin importar cuántas medallas lleves. Así puedes usarlos hasta el tope de nivel que elijas.",
                o=>o.SwitchChanges.HasFlag(BdspChange.TradesObey),o=>o with{SwitchChanges=o.SwitchChanges|BdspChange.TradesObey}),patch));
            all.Add(new("Battle","Combates","La mochila en los combates contra entrenadores.",v=>v.Switch("Sin mochila contra entrenadores","En los combates contra entrenadores no se pueden usar objetos de la mochila. Contra salvajes sigue igual.",
                o=>o.SwitchChanges.HasFlag(BdspChange.NoTrainerBag),o=>o with{SwitchChanges=o.SwitchChanges|BdspChange.NoTrainerBag}),patch));
        }
        all.Add(new("Speed",gen4?"Texto y barras":"Combates más rápidos",gen4?"Texto instantáneo y barras de PS y experiencia más rápidas.":"Barras de PS y experiencia más rápidas.",v=>
        {
            if(code)v.Switch("Texto instantáneo",null,o=>o.FastestText,o=>o with{FastestText=true});
            v.Switch("Barras de PS y experiencia más rápidas",null,o=>o.FasterBars,o=>o with{FasterBars=true});
        },patch));
        if(shoes||project.IsPlatinum)all.Add(new("Travel","Viaje",project.IsPlatinum?"Correr sin las Deportivas y Mundo Distorsión más corto.":"Correr desde el principio, sin las Deportivas.",v=>
        {
            if(shoes)v.Switch("Correr sin las Deportivas",null,o=>o.RunWithoutRunningShoes,o=>o with{RunWithoutRunningShoes=true});
            if(project.IsPlatinum)v.Switch("Mundo Distorsión más rápido",null,o=>o.FastDistortionWorld,o=>o with{FastDistortionWorld=true});
        },patch));
        all.Add(new("Doubles","Combates dobles","Convierte en dobles una parte de los combates contra entrenadores. Se configura al randomizar entrenadores.",null,patch,"Trainers"));
        all.Add(new("Catching","Captura","Todas las Poké Ball atrapan a la primera.",v=>v.Switch("Captura garantizada",null,o=>o.GuaranteedCatch,o=>o with{GuaranteedCatch=true}),patch));
        if(own)
        {
            all.Add(new("Shiny","Probabilidad de shiny","Cuántas veces tira el juego para que un Pokémon salga shiny.",v=>BdspMechanics.Shiny(v,8192,"Vale para salvajes, regalos y huevos. No cambia los Pokémon de los entrenadores."),patch));
            all.Add(new("Endless","Objetos de uso infinito","Repelente, caramelo y cura que no se gastan.",v=>
            {
                const string key=" Es un objeto clave nuevo: aparece en la mochila la primera vez que la abres desde el menú.";
                v.Switch("Repelente Infinito","Se enciende al usarlo y se apaga al volver a usarlo."+key,o=>o.EndlessRepel,o=>o with{EndlessRepel=true});
                v.Switch("Caramelo Infinito","Sube un nivel cada vez y respeta los topes de nivel."+key,o=>o.EndlessCandy,o=>o with{EndlessCandy=true});
                v.Switch("Cura Infinita","Cura del todo a tu equipo en cualquier sitio, salvo durante un combate."+key,o=>o.EndlessCure,o=>o with{EndlessCure=true});
            },patch));
            all.Add(new("Candies","Varios caramelos seguidos","Sube varios niveles sin volver a la mochila.",v=>
                v.Switch("Seguir dando caramelos con R","Usa un caramelo y mantén pulsado R: el Pokémon sigue subiendo de nivel mientras te queden caramelos y no llegue al tope. Se para si puede aprender un movimiento, y la evolución llega al soltar R. Vale para el Caramelo Raro y el Caramelo Infinito.",
                    o=>o.SeveralCandies,o=>o with{SeveralCandies=true}),patch));
            all.Add(new("Menu","Recordar movimientos y motes","Dos objetos clave para hacerlo sin ir a ningún personaje.",v=>
            {
                const string key=" Es un objeto clave nuevo: aparece en la mochila la primera vez que la abres desde el menú y se puede registrar para usarlo con un botón.";
                v.Switch("Recordar movimientos","Eliges un Pokémon y se abre la pantalla del recordador de movimientos, gratis."+key,o=>o.RememberMoves,o=>o with{RememberMoves=true});
                v.Switch("Cambiar el mote","Eliges un Pokémon y se abre el teclado. También sirve con los que vienen de intercambios."+key,o=>o.RenameInMenu,o=>o with{RenameInMenu=true});
            },patch));
        }
        if(project.ShinyWild)all.Add(new("Shiny","Probabilidad de shiny","Cuántas veces tira el juego para que un Pokémon salvaje salga shiny.",v=>BdspMechanics.Shiny(v,8192,"Vale para los salvajes, también los de la historia. Los regalos, los huevos y los entrenadores siguen igual."),patch));
        if(project.NurseServices)all.Add(new("Menu","Recordar movimientos, motes y naturaleza","La enfermera te lo ofrece cuando le dices que no quieres curar.",v=>
        {
            v.Switch("Recordar movimientos","Eliges un Pokémon y se abre la pantalla del recordador de movimientos, gratis.",o=>o.RememberMoves,o=>o with{RememberMoves=true});
            v.Switch("Cambiar el mote","Eliges un Pokémon y se abre el teclado. También sirve con los que vienen de intercambios.",o=>o.RenameInMenu,o=>o with{RenameInMenu=true});
            v.Switch("Cambiar la naturaleza","Eliges qué característica crece más y cuál menos. Cuesta 3000 ₽, como las mentas de otros juegos, y el Pokémon conserva todo lo demás.",o=>o.ChangeNature,o=>o with{ChangeNature=true});
            v.Note("Habla con la enfermera de un Centro Pokémon y responde que no: verás un menú con lo que actives aquí.");
        },patch));
        if(project.EndlessUse)all.Add(new("Endless","Objetos de uso infinito","Repelentes, caramelos y curas que no se gastan.",v=>
        {
            const string need=" Necesitas tener al menos uno; venderlo o tirarlo sí lo quita.";
            v.Switch("Repelentes infinitos","El Repelente, el Superrepelente y el Máximo Repelente no se gastan."+need,o=>o.EndlessRepel,o=>o with{EndlessRepel=true});
            v.Switch("Caramelo Raro infinito","No se gasta y respeta los topes de nivel. Puedes seguir usándolo sin salir de la pantalla del equipo."+need,o=>o.EndlessCandy,o=>o with{EndlessCandy=true});
            v.Switch("Curas infinitas","Restaurar Todo, Revivir Máximo y Elixir Máximo no se gastan fuera de los combates; en combate, sí."+need,o=>o.EndlessCure,o=>o with{EndlessCure=true});
        },patch));
        if(project.OwnBattles)all.Add(new("Held","Objetos en combate","Qué pasa con los objetos equipados que se gastan, se pierden o se roban.",v=>
                v.Switch("Objetos persistentes","Las bayas, la Banda Focus y los demás objetos que se gastan, se lanzan o te quitan vuelven al terminar el combate. "+(gen4?"Lo que robes con un Pokémon que no llevaba nada te lo quedas.":"Vale contra entrenadores y contra salvajes. Contra salvajes, un Pokémon que no llevaba nada se queda lo que consiga."),o=>o.PersistentItems,o=>o with{PersistentItems=true}),patch));
        all.Add(new("Types","Tipos",gen4&&!project.IsDiamond?"Tabla de tipos nueva y formas de Rotom con su tipo.":"Tabla de tipos de juegos posteriores, inversa o aleatoria.",v=>Types(v,project,gen4),patch));
        all.Add(new("Breeding","Crianza y entrenamiento","Huevos y puntos de esfuerzo.",v=>
        {
            v.Switch("Eclosión rápida","Los huevos se abren tras un solo ciclo de pasos.",o=>o.FastEggHatching,o=>o with{FastEggHatching=true});
            v.Switch("Sin puntos de esfuerzo al ganar combates",null,o=>o.NoEvYields,o=>o with{NoEvYields=true});
        }));
        all.Add(new("Prices","Tiendas y precios",own||project.ShopsOpen?"Objetos evolutivos por medallas, precios y Caramelo Raro barato.":"Precios de los objetos y Caramelo Raro barato.",v=>
        {
            v.Switch("Precios equilibrados de objetos","Cada objeto cuesta según lo útil que es. Pensado para tiendas randomizadas.",o=>o.BalancedPrices,o=>o with{BalancedPrices=true});
            v.Switch("Caramelo Raro barato en las tiendas (10 ₽)",null,o=>o.CheapRareCandy,o=>o with{CheapRareCandy=true});
            if(own)BdspMechanics.BadgeShop(v,project.SoldByBadges,project.ShopGroups,project.ItemNames,"Conservan su precio. El resto del mostrador sigue apareciendo con las mismas medallas que en el juego. La menta cuesta 3000 ₽: al usarla eliges la naturaleza, y el Pokémon conserva sexo, habilidad y si es shiny.");
            else if(project.ShopsOpen)BdspMechanics.BadgeShop(v,project.SoldByBadges,project.ShopGroups,project.ItemNames,"Conservan su precio. En este juego el mostrador solo cambia con 1, 3, 5, 7 y 8 medallas.",NdsTweaks.Gen5ShopBadges);
        }));
        if(own)all.Add(new("SinglePurchase","Compra única","Las tiendas especiales venden una sola unidad de cada objeto.",v=>
        {
            var (sold,free)=project.SpecialShops();
            BdspMechanics.SinglePurchase(v,new(sold,free,project.ItemNames),"Vale para el segundo mostrador de las tiendas Pokémon, las tiendas especiales y los grandes almacenes. El mostrador principal, los premios y las pegatinas siguen igual.","Cada tienda recuerda lo que ya te vendió. Si lo vuelves a pedir, te dice que no tienes dinero o que ya lo compraste.");
        },patch));
        else if(project.MostUnlimited is >0 and var most)all.Add(new("SinglePurchase","Compra única","Las tiendas especiales venden una sola unidad de cada objeto.",v=>
        {
            var (sold,free)=project.SpecialShops();
            BdspMechanics.SinglePurchase(v,new(sold,free,project.ItemNames),"Vale para el segundo mostrador de los Centros Pokémon y las tiendas especiales que cobran con dinero. El mostrador principal y lo que se paga con puntos siguen igual.",$"Cada tienda recuerda lo que ya te vendió: aparece agotado, como las MT, y si lo pides te dice que no puedes llevar más. En este juego caben hasta {most} objetos sin límite.");
        },patch));
        all.Add(new("Trades","Intercambios","Los personajes aceptan cualquier Pokémon y no dicen cuál te dan.",v=>
        {
            v.Switch("Aceptar cualquier Pokémon","Vale cualquiera que no sea un huevo, aunque el diálogo siga nombrando el que pedían.",o=>o.TradeAnyPokemon,o=>o with{TradeAnyPokemon=true});
            var secret=BdspSmallChange.All.Single(c=>c.Key==BdspChange.SecretTrades);
            v.Switch(secret.Title,"El diálogo nombra solo el Pokémon que te piden; el que te dan aparece como «Pokémon» y lo descubres al recibirlo.",o=>o.SwitchChanges.HasFlag(secret.Key),o=>o with{SwitchChanges=o.SwitchChanges|secret.Key});
        }));
        all.Add(new("Center","Centro Pokémon","La enfermera cura al equipo sin animaciones ni mensajes de en medio.",v=>
        {
            v.Switch("Centro Pokémon sin esperas","La enfermera cura al equipo en cuanto aceptas. El Pokérus y la despedida se conservan.",o=>o.SwitchChanges.HasFlag(BdspChange.QuickCenter),o=>o with{SwitchChanges=o.SwitchChanges|BdspChange.QuickCenter});
            if(own)v.Note("Para curar sin volver al Centro, mira la Cura Infinita en «Objetos de uso infinito».");
        }));
        if(code)all.Add(new("Machines","MT y MO","MT que no se gastan y movimientos de MO que se pueden olvidar.",v=>
        {
            v.Switch("MT reutilizables",null,o=>o.ReusableTms,o=>o with{ReusableTms=true});
            v.Switch("Movimientos de MO que se pueden olvidar",null,o=>o.ForgettableHms,o=>o with{ForgettableHms=true});
        },patch));
        all.Add(new("Pickup",gen4?"Objetos de Recogida":"Recogida y Huevo Suerte",gen4?"Lo que encuentran los Pokémon con Recogida.":"Lo que encuentran los Pokémon con Recogida y el Huevo Suerte que regalan en la historia.",v=>
        {
            v.Switch("Objetos de Recogida aleatorios","Usa una semilla nueva en cada lote.",o=>o.RandomPickupItems,o=>o with{RandomPickupItems=true});
            if(!gen4)v.Switch("Sin Huevo Suerte de regalo",null,o=>o.NoFreeLuckyEgg,o=>o with{NoFreeLuckyEgg=true});
        },patch));
        if(gen4)all.Add(new("Dex","Pokédex y nombres","Pokédex Nacional desde el inicio y nombres en minúsculas.",v=>
        {
            v.Switch("Pokédex Nacional desde el inicio",null,o=>o.NationalDexAtStart,o=>o with{NationalDexAtStart=true});
            v.Switch("Nombres de Pokémon en minúsculas",null,o=>o.LowerCaseNames,o=>o with{LowerCaseNames=true});
        }));
        else all.Add(new("Sound","Sonido","La música de PS bajos.",v=>v.Switch("Sin música de PS bajos",null,o=>o.DisableLowHpMusic,o=>o with{DisableLowHpMusic=true}),patch));
        return all;
    }

    private static void Types(MechanicView view,NdsProject project,bool gen4)
    {
        var types=view.Switch("Acero ya no resiste Fantasma ni Siniestro","La tabla de tipos desde la sexta generación.",o=>o.UpdateTypeEffectiveness,o=>o with{UpdateTypeEffectiveness=true});
        // Diamond has no Rotom forms with their own type.
        if(gen4&&!project.IsDiamond)view.Switch("Formas de Rotom con su tipo de Gen5",null,o=>o.RotomTypes,o=>o with{RotomTypes=true});
        if(project.TypeChartProblem is not null)types.IsEnabled=false;
        Chart(view,project.TypeChartProblem,()=>project.TypeChart());
    }

    /// <summary>A new type chart: a whole one, or the present one match-up by match-up.</summary>
    internal static void Chart(MechanicView view,string? problem,Func<(NdsTypeChart Chart,IReadOnlyList<string> Names)> read)
    {
        view.Card("Tabla de tipos nueva");
        if(problem is null)try{_=read();}catch(System.IO.InvalidDataException e){problem=e.Message.TrimEnd('.');}
        if(problem is not null){view.Note("Tabla de tipos no disponible: "+problem+".");return;}
        var (chart,names)=read();if(view.Was(o=>o.TypeChart!=NdsTypeChartMode.Keep||o.ChartCells is not null))view.Applied();
        var choices=new TypeChartChoices(chart,names);
        view.Add(choices,o=>o with{TypeChart=choices.Mode,ChartCells=choices.Cells,InverseImmunities=choices.KeepImmunities});
        view.Note("Las aleatorias usan una semilla nueva en cada lote.");
    }
}
