using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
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
        if(gen4)all.Add(new("Speed","Texto y barras","Texto instantáneo y barras de PS y experiencia más rápidas.",v=>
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
        all.Add(new("Types","Tipos",gen4&&!project.IsDiamond?"Tabla de tipos nueva y formas de Rotom con su tipo.":"Tabla de tipos de juegos posteriores, inversa o aleatoria.",v=>Types(v,project,gen4),patch));
        all.Add(new("Breeding","Crianza y entrenamiento","Huevos y puntos de esfuerzo.",v=>
        {
            v.Switch("Eclosión rápida","Los huevos se abren tras un solo ciclo de pasos.",o=>o.FastEggHatching,o=>o with{FastEggHatching=true});
            v.Switch("Sin puntos de esfuerzo al ganar combates",null,o=>o.NoEvYields,o=>o with{NoEvYields=true});
        }));
        all.Add(new("Prices","Tiendas y precios","Precios de los objetos y Caramelo Raro barato.",v=>
        {
            v.Switch("Precios equilibrados de objetos","Cada objeto cuesta según lo útil que es. Pensado para tiendas randomizadas.",o=>o.BalancedPrices,o=>o with{BalancedPrices=true});
            v.Switch("Caramelo Raro barato en las tiendas (10 ₽)",null,o=>o.CheapRareCandy,o=>o with{CheapRareCandy=true});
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
        view.Card("Tabla de tipos nueva");
        var now=view.Last(o=>o.TypeChart,c=>c!=NdsTypeChartMode.Keep,NdsTypeChartMode.Keep);if(now!=NdsTypeChartMode.Keep)view.Applied();
        var chart=new ComboBox{MinWidth=320,HorizontalAlignment=System.Windows.HorizontalAlignment.Left,ItemsSource=new[]{"La del juego","Inversa","Aleatoria (mismas cantidades)","Aleatoria equilibrada","Aleatoria con el carácter de cada tipo"},SelectedIndex=(int)now};AutomationProperties.SetName(chart,"Tabla de tipos");
        // A chart is made from the original one, so it is chosen once.
        chart.IsEnabled=now==NdsTypeChartMode.Keep;view.Add(chart,o=>chart.IsEnabled?o with{TypeChart=(NdsTypeChartMode)chart.SelectedIndex}:o);
        var immunities=view.Switch("Inversa: conservar el número de inmunidades",null,o=>o.InverseImmunities,o=>o with{InverseImmunities=true});
        void Enable()=>immunities.IsEnabled=chart.IsEnabled&&chart.SelectedIndex==(int)NdsTypeChartMode.Inverse;chart.SelectionChanged+=(_,_)=>Enable();Enable();
        if(project.TypeChartProblem is {} own){types.IsEnabled=chart.IsEnabled=immunities.IsEnabled=false;view.Note("Tabla de tipos no disponible: "+own+".");}
        else view.Note("Las aleatorias usan una semilla nueva en cada lote.");
    }
}
