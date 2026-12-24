using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ThreeDS.Progressive.Services;
using Brush=System.Windows.Media.Brush;
using Button=System.Windows.Controls.Button;
using TextBox=System.Windows.Controls.TextBox;
using UserControl=System.Windows.Controls.UserControl;
using Panel=System.Windows.Controls.Panel;
using Clipboard=System.Windows.Clipboard;

namespace ThreeDS.Progressive;

/// <summary>Real system operations, not disabled navigation tiles.</summary>
internal sealed class SystemsView : UserControl
{
    private readonly GameProjectSession _project;
    private readonly Action<string> _navigate;
    private readonly Action _backup;
    private readonly Action _personalBatch;
    private readonly TextBlock _status;
    internal StudioDialog CreateGarcDialog()=>StudioDialog.Create(Window.GetWindow(this),"About GARCs",
        $"{_project.GameConfiguration.Files.Count()} GARCs · {_project.GameName}",
        string.Join(Environment.NewLine,_project.GameConfiguration.Files.Select(file=>file.Name+" → "+_project.GameConfiguration.GetGARCFileName(file.Name))),"i","Cerrar",false);
    internal SystemsView(GameProjectSession project,string section,
        Action<string> navigate,Action backup,Action personalBatch)
    {
        _project=project;_navigate=navigate;_backup=backup;_personalBatch=personalBatch;
        Background=(Brush)FindResource("Bg");
        var root=new DockPanel {Margin=new Thickness(22)};
        Content=root;
        var heading=new TextBlock
        {
            Text=section switch
            {
                "Mechanics"=>"Mecánicas y CRO",
                "PokemonTools"=>"Herramientas Pokémon",
                "RomTools"=>"Herramientas ROM",
                "Automation"=>"Automatización",
                _=>"Configuración"
            },
            FontSize=25,FontWeight=FontWeights.SemiBold,Foreground=(Brush)FindResource("TextMain"),
            Margin=new Thickness(0,0,0,14)
        };
        DockPanel.SetDock(heading,Dock.Top);root.Children.Add(heading);
        _status=new TextBlock {Foreground=(Brush)FindResource("TextSoft"),
            TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,10,0,0)};
        DockPanel.SetDock(_status,Dock.Bottom);root.Children.Add(_status);
        var scroll=new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        root.Children.Add(scroll);
        // Cards flow in as many columns as fit, so a hub shows its tools at a glance instead of one card per row.
        var stack=new TileGrid{MinTileWidth=340,Gap=12,Margin=new Thickness(0,0,6,0)};
        scroll.Content=stack;
        switch(section)
        {
            case "Mechanics":BuildMechanics(stack);break;
            case "PokemonTools":BuildPokemonTools(stack);break;
            case "RomTools":BuildRomTools(stack);break;
            case "Automation":BuildAutomation(stack);break;
            default:BuildSettings(stack);break;
        }
        // «Detalles técnicos» always closes the card, after the actions and fields the hub added to it.
        foreach(var card in stack.Children.OfType<Border>())
            if(card.Child is StackPanel body&&body.Children.OfType<Expander>().FirstOrDefault(e=>e.Tag as string==DetailsTag) is { } details)
            {body.Children.Remove(details);body.Children.Add(details);}
    }
    /// <summary>
    /// A hub card: plain-language description first; the technical description of the original tool stays one click away
    /// («Detalles técnicos»); <paramref name="tag"/> warns about advanced or code-patching tools.
    /// </summary>
    private Border Card(string name,string description,string? detail=null,string? tag=null)
    {
        var panel=new StackPanel();
        var header=new DockPanel{Margin=new Thickness(0,0,0,6)};
        if(tag is not null)
        {
            var label=new TextBlock{Text=tag,FontSize=11,FontWeight=FontWeights.SemiBold};
            label.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");
            var chip=new Border{BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(9),Padding=new Thickness(8,1,8,2),
                Margin=new Thickness(10,1,0,0),VerticalAlignment=VerticalAlignment.Top,Child=label};
            chip.SetResourceReference(Border.BorderBrushProperty,"Accent");chip.SetResourceReference(Border.BackgroundProperty,"Surface");
            System.Windows.Automation.AutomationProperties.SetName(chip,tag);
            DockPanel.SetDock(chip,Dock.Right);header.Children.Add(chip);
        }
        header.Children.Add(new TextBlock
        {
            Text=name,FontSize=16,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,
            Foreground=(Brush)FindResource("TextMain")
        });
        panel.Children.Add(header);
        panel.Children.Add(new TextBlock
        {
            Text=description,TextWrapping=TextWrapping.Wrap,
            Foreground=(Brush)FindResource("TextSoft"),Margin=new Thickness(0,0,0,12)
        });
        if(detail is not null)
        {
            var text=new TextBlock{Text=detail,TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new Thickness(24,2,0,4),
                Foreground=(Brush)FindResource("TextSoft")};
            panel.Children.Add(new Expander{Header="Detalles técnicos",IsExpanded=false,Content=text,Tag=DetailsTag,
                Margin=new Thickness(-6,4,0,0),FontSize=12});
        }
        return new Border {BorderBrush=(Brush)FindResource("Stroke"),
            Background=(Brush)FindResource("Panel"),BorderThickness=new Thickness(1),
            CornerRadius=new CornerRadius(9),Padding=new Thickness(15,14,15,12),
            Child=panel};
    }
    private const string DetailsTag="card-details";
    private static Button AddButton(Panel panel,string text,Action run)
    {
        var b=new Button {Content=text,Margin=new Thickness(0,0,9,7)};
        b.Click+=(_,_)=>{try{run();}catch(Exception ex)
        {StudioDialog.Error(Window.GetWindow(b),"Herramientas del sistema",ex.Message);}};
        // Buttons keep their natural width instead of stretching across the card.
        if(panel is StackPanel)b.HorizontalAlignment=System.Windows.HorizontalAlignment.Left;
        panel.Children.Add(b);return b;
    }
    private void ObeyTrades()
    {
        var file=Gen7Adjustments.PreviewObedience(_project);
        if(file is null){StudioDialog.Notice(Window.GetWindow(this),"Obediencia","code.bin ya tiene el ajuste: los Pokémon intercambiados obedecen siempre.");return;}
        if(!StudioDialog.Confirm(Window.GetWindow(this),"Obediencia",
            "Los Pokémon de otros entrenadores obedecerán a cualquier nivel.",
            "Tabla de obediencia de code.bin: 20 / 35 / 50 / 65 / 80 / 100 según las grandes pruebas → 100 siempre. Se comprueba que la tabla sea la original."))return;
        Gen7Adjustments.ApplyObedience(_project,file);
        _status.Text="Obediencia aplicada en code.bin y registrada en el historial.";
    }
    private void RemoveObtainableMegas()
    {
        var proposals=Gen7Adjustments.PreviewNoMegas(_project);
        var changes=proposals.SelectMany(p=>p.Proposal.Changes).ToArray();
        if(changes.Length==0){StudioDialog.Notice(Window.GetWindow(this),"Formas Mega","No hay formas Mega en salvajes, estáticos, regalos, intercambios ni evoluciones.");return;}
        if(!StudioDialog.Confirm(Window.GetWindow(this),"Formas Mega",
            $"{changes.Length} forma(s) Mega pasarán a su forma base. Los combates Totem, los entrenadores y las demás formas de combate no cambian.",
            string.Join(Environment.NewLine,changes.Take(60).Select(c=>$"{c.Name} · {c.Field}: {c.Before} → {c.After}"))+(changes.Length>60?Environment.NewLine+"…":"")))return;
        Gen7Adjustments.ApplyNoMegas(proposals);
        _status.Text=$"{changes.Length} forma(s) Mega quitadas y registradas en el historial.";
    }
    internal void OpenRebuildForChecks()=>_navigate("Rebuild");
    internal void OpenPlayerCapsForChecks()=>_navigate("PlayerCaps");
    internal void OpenCroRecipesForChecks()=>_navigate("CroRecipes");
    internal void OpenRelearnerForChecks()=>_navigate("UsumRelearner");
    private void BuildMechanics(Panel stack)
    {
        if(_project.GameConfiguration.XY)
        {
            var mints=Card("Mentas Gen6 · Pokémon X/Y","Instala las 21 mentas de naturaleza y sus iconos corregidos, también sobre datos randomizados.","Vista previa, comprobación del código nativo, integridad CRO/CRR e historial reversible.");
            AddButton((StackPanel)mints.Child,"Abrir Mentas Gen6",()=>_navigate("Gen6NatureMints"));stack.Children.Add(mints);
        }
        if(_project.GameConfiguration.USUM){
            var mints=Card("Mentas Gen7 — Ultra Sol / Ultra Luna","Instala 21 mentas consumibles y consulta el estado del parche. Cambian la naturaleza real del Pokémon.","Se comprueban huellas de US/UM y recursos; instalación transaccional y deshacer. Después puedes añadirlas manualmente desde Tiendas y BP.");
            AddButton((StackPanel)mints.Child,"Abrir Mentas Gen7",()=>_navigate("UsumNatureMints"));stack.Children.Add(mints);
        }
        if(_project.GameConfiguration.ORAS)
        {
            var tutors=Card("Tutores BP · ORAS","Qué movimientos enseñan los tutores de ORAS y cuántos BP cuestan, a mano o randomizados.","Edita y randomiza los 60 movimientos de tutor y sus precios. Sincroniza las listas de compatibilidad y la tabla de tienda.");
            AddButton((StackPanel)tutors.Child,"Abrir tutores ORAS",()=>_navigate("Tutor6"));stack.Children.Add(tutors);
        }
        if(ProjectFeatureAvailability.Supports(_project,"RareCandyMultiUse"))
        {
            // Read-only state; install and removal stay in the editor with preview and history.
            var (candyState,candyText)=GameRareCandyMultiUseService.InspectProject(_project);
            bool candyUsum=_project.GameConfiguration.USUM;
            var candy=Card(candyUsum?"Caramelos Raros personalizados · Ultra Sol / Ultra Luna":"Caramelos Raros personalizados · Rubí Omega",
                "Al usar un Caramelo Raro desde la Bolsa, el juego pregunta cuántos quieres usar y los aplica seguidos.",
                (candyUsum?GameRareCandyMultiUseService.HowItWorksUsum:GameRareCandyMultiUseService.HowItWorks)+" Instalar o retirar se hace en el editor, con vista previa e historial; después hay que reconstruir la ROM.","Parche de código");
            candy.Name="RareCandyMultiUseCard";
            var candyBox=(StackPanel)candy.Child;
            var candyStatus=new TextBlock{Text=candyText,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)};
            candyStatus.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");
            System.Windows.Automation.AutomationProperties.SetName(candyStatus,"Estado de Caramelos Raros personalizados: "+candyText);
            candyBox.Children.Insert(Math.Min(2,candyBox.Children.Count),candyStatus);
            AddButton(candyBox,"Abrir Caramelos Raros personalizados",()=>_navigate("RareCandyMultiUse")).IsEnabled=candyState!=GameRareCandyMultiUseService.CardState.Unavailable;
            stack.Children.Add(candy);
        }

        var cap=Card("Player Level Caps · USUM",
            "Pone un nivel máximo a tu equipo que sube a medida que avanzas en la historia.",
            "21 checkpoints de historia con flags y Event Work. Presets, edición de condiciones, Sync Trainer Caps y parche conjunto Battle.cro + code.bin con preview e historial.","Parche de código");
        var box=(StackPanel)cap.Child;
        var open=AddButton(box,"Abrir Player Level Caps",()=>_navigate("PlayerCaps"));
        open.IsEnabled=_project.GameConfiguration.USUM;
        if(!_project.GameConfiguration.USUM)open.ToolTip="Solo validado para Ultra Sun y Ultra Moon.";
        if(ProjectFeatureAvailability.Supports(_project,"PlayerCaps"))stack.Children.Add(cap);
        if(ProjectFeatureAvailability.Supports(_project,"PlayerCapsXY"))
        {
            var xyCaps=Card("Player Level Caps · X/Y","Límite de nivel de tu equipo según las medallas, sincronizable con Trainer Level Caps.","X e Y originales o randomizados; convive con mentas, Persistent Items y recordador. Disponible en Global Template y Batch.","code.bin + DllBattle.cro");
            AddButton((StackPanel)xyCaps.Child,"Abrir Player Level Caps X/Y",()=>_navigate("PlayerCapsXY"));stack.Children.Add(xyCaps);
            var classes=Card("Clases de entrenador · X/Y","Recupera las clases originales sin volver a randomizar los equipos.","Solo cambia la clase; con vista previa e historial.","trdata");
            AddButton((StackPanel)classes.Child,"Restaurar clases de entrenador",()=>_navigate("TrainerClassesXY"));stack.Children.Add(classes);
        }
        if(_project.GameConfiguration.XY)
        {
            var (available,_,text)=GameGen6MegaAbilitySyncService.InspectProject(_project);
            var sync=Card("Mega Ability Sync · X/Y",
                "En combates entre dos juegos de Pokémon X / Pokémon Y, cada megaevolución usa la habilidad del juego de su dueño. Los dos jugadores deben tenerlo instalado.",
                "Si solo uno lo tiene, los dos juegos se comportan como el original, sin aviso en pantalla. No cambia los combates sin conexión. Convive con Player Level Caps, Persistent Items y las mentas. Se instala o retira en el editor, con vista previa e historial; después hay que reconstruir la ROM. Comprobado en emulación de sus rutinas; falta la prueba en juego.","DllBattle.cro");
            sync.Name="MegaAbilitySyncXYCard";
            var syncBox=(StackPanel)sync.Child;var status=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8)};
            status.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");System.Windows.Automation.AutomationProperties.SetName(status,"Estado de Mega Ability Sync: "+text);
            syncBox.Children.Insert(Math.Min(2,syncBox.Children.Count),status);
            AddButton(syncBox,"Abrir Mega Ability Sync",()=>_navigate("MegaAbilitySync")).IsEnabled=available;stack.Children.Add(sync);
        }
        if(_project.GameConfiguration.USUM)
        {
            // Own card (USUM only): the state is read without writing; install, update and removal stay in the editor with its checks and history.
            var (syncState,syncText)=GameMegaAbilitySyncService.InspectProject(_project);
            var sync=Card("Mega Ability Sync · USUM",
                "En combates entre dos juegos de Ultra Sol / Ultra Luna, cada megaevolución usa la habilidad del juego de su dueño. Los dos participantes deben tener instalada una versión compatible del parche.",
                "Si solo uno tiene el parche, los dos juegos se comportan como el original, sin aviso en pantalla. No cambia los combates sin conexión. Instalar, actualizar o retirar se hace en el editor, con vista previa e historial; después hay que reconstruir la ROM.","Parche de código");
            sync.Name="MegaAbilitySyncCard";
            var syncBox=(StackPanel)sync.Child;
            var syncStatus=new TextBlock{Text=syncText,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,8),FontWeight=syncState==GameMegaAbilitySyncService.CardState.EarlierRoutine?FontWeights.SemiBold:FontWeights.Normal};
            syncStatus.SetResourceReference(TextBlock.ForegroundProperty,syncState==GameMegaAbilitySyncService.CardState.EarlierRoutine?"TextMain":"TextSoft");
            System.Windows.Automation.AutomationProperties.SetName(syncStatus,"Estado de Mega Ability Sync: "+syncText);
            syncBox.Children.Insert(Math.Min(2,syncBox.Children.Count),syncStatus);
            var openSync=AddButton(syncBox,syncState==GameMegaAbilitySyncService.CardState.EarlierRoutine?"Actualizar Mega Ability Sync":"Abrir Mega Ability Sync",()=>_navigate("MegaAbilitySync"));
            openSync.IsEnabled=syncState!=GameMegaAbilitySyncService.CardState.Unavailable;
            stack.Children.Add(sync);
        }
        var patches=Card("USUM Relearner · Cafeterías y aprendizaje",
            "Permite recordar movimientos desde las cafeterías Pokémon de Ultra Sol y Ultra Luna.",
            "Parche original CAFE.asm + Learn.asm en Ultra Sun / Ultra Moon. Copia aislada, vista previa de code.bin y StoryText, verificación de firmas e historial conjunto.","Parche de código");
        AddButton((StackPanel)patches.Child,"Abrir USUM Relearner",()=>
            _navigate("UsumRelearner")).IsEnabled=_project.GameConfiguration.USUM;
        if(ProjectFeatureAvailability.Supports(_project,"UsumRelearner"))stack.Children.Add(patches);
        var recipes=Card("CRO Recipes · Mecánicas personalizadas",
            "Aplica recetas de mecánicas de combate personalizadas (archivos JSON) con vista previa.",
            "Importar múltiples recetas JSON; resolver dependencias y relocaciones con el motor original, previsualizar Battle.cro y aplicar una sola transacción con historial.","Avanzado");
        AddButton((StackPanel)recipes.Child,"Abrir CRO Recipes",()=>
            _navigate("CroRecipes")).IsEnabled=_project.GameConfiguration.USUM;
        if(ProjectFeatureAvailability.Supports(_project,"CroRecipes"))stack.Children.Add(recipes);
        var staticCard=Card("Parcheos de encuentros e intercambios",
            "Estas tablas y ajustes están en el Inspector de Encuentros estáticos: regalos, Totem e intercambios.",
            "Gift BST Baseline, Totem BST y Level Caps por ID, Trades Accept Any Pokémon y limpieza de diálogos españoles en encuentros estáticos.");
        AddButton((StackPanel)staticCard.Child,"Abrir Encuentros estáticos",()=>_navigate("StaticEncounters")).IsEnabled=
            _project.Generation==7;
        if(_project.Generation==7)stack.Children.Add(staticCard);
        if(_project.Generation==7)
        {
            var adjustments=Card("Obediencia y formas Mega · Gen7",
                "Dos ajustes de un clic: los Pokémon intercambiados te obedecen siempre, y no se pueden conseguir formas Mega fuera de los combates.",
                "Que los Pokémon intercambiados obedezcan siempre, aunque los level caps dejen subir por encima del límite de las grandes pruebas, y que el jugador no pueda conseguir formas Mega en salvajes, estáticos, regalos, intercambios ni evoluciones. Ambos se guardan en el historial y en Global/Batch.","Parche de código");
            var panel=(StackPanel)adjustments.Child;
            AddButton(panel,"Los Pokémon intercambiados siempre obedecen",ObeyTrades);
            AddButton(panel,"Quitar formas Mega obtenibles",RemoveObtainableMegas);
            stack.Children.Add(adjustments);
        }
        var trades6=Card("Intercambios Progressive · Gen6","Edita o randomiza las ofertas de intercambio y permite entregar cualquier Pokémon.","Aceptar cualquier Pokémon y editar o randomizar las ofertas en XY/ORAS. En ORAS se habilita también el selector PC; todos los cambios se verifican y guardan juntos.");
        AddButton((StackPanel)trades6.Child,"Abrir intercambios Gen6",()=>_navigate("Trade6"));if(ProjectFeatureAvailability.Supports(_project,"Trade6"))stack.Children.Add(trades6);
        var catchZones=Card("Enable Catch Zones · Gen6","Parche de Progressive para las zonas de captura de XY/ORAS: cambia encuentros y mapas a la vez, con vista previa.","Parches Progressive para encuentros, mapas y archivos adicionales XY/ORAS. Vista previa verificada e historial conjunto; se rechazan archivos previos incompatibles.","Avanzado");
        AddButton((StackPanel)catchZones.Child,"Abrir Catch Zones",()=>_navigate("CatchZones"));if(ProjectFeatureAvailability.Supports(_project,"CatchZones"))stack.Children.Add(catchZones);
        var opower=Card("O-Powers · Gen6","Coste, duración y efecto de cada O-Power de XY/ORAS.","Costes, progresión, eficacia, duración y usabilidad de XY/ORAS. Se conservan las referencias de texto y los campos desconocidos. Otorgar S/MAX sigue requiriendo investigación.");
        AddButton((StackPanel)opower.Child,"Abrir O-Powers",()=>_navigate("OPower"));if(ProjectFeatureAvailability.Supports(_project,"OPower"))stack.Children.Add(opower);
        var item=Card("Objetos y economía",
            "Precios de los objetos y la tabla Fix Economy."+(_project.GameConfiguration.USUM?" En USUM, Persistent Items devuelve los consumibles al terminar el combate.":""),
            "Fix Economy aplica precios UPR-ZX con vista previa, filtros y guardado verificado. Los parches adicionales de CRO se incorporarán separadamente cuando existan firmas comprobadas.");
        AddButton((StackPanel)item.Child,"Abrir editor de objetos",()=>_navigate("Items"));
        if(_project.GameConfiguration.USUM)AddButton((StackPanel)item.Child,"Persistent Items · restaurar consumibles tras el combate",()=>_navigate("PersistentItems"));
        if(_project.GameConfiguration.XY)AddButton((StackPanel)item.Child,"Persistent Items · conservar objetos tras el combate",()=>_navigate("PersistentItems"));
        stack.Children.Add(item);
    }
    private void BuildPokemonTools(Panel stack)
    {
        var facility=Card(_project.Generation==6?"Battle Maison · Instalaciones de combate":"Battle Tree / Royal · Instalaciones de combate",
            "Entrenadores y equipos de la instalación de combate. Son independientes de los entrenadores de la historia.",
            "Editar entrenadores, sus opciones Pokémon, especies, objetos, naturaleza, movimientos y EV con formatos originales e historial. Exportación de datos a texto.");
        var facilityPanel=(StackPanel)facility.Child;
        AddButton(facilityPanel,_project.Generation==6?"Abrir Battle Maison":"Abrir Battle Tree",()=>_navigate("FacilityNormal"));
        AddButton(facilityPanel,_project.Generation==6?"Abrir Super Maison":"Abrir Battle Royal",()=>_navigate("FacilityAlternate"));
        stack.Children.Add(facility);
        var learn=Card("Egg Moves · Movimientos huevo",
            "Movimientos que cada especie hereda por crianza, a mano o randomizados.",
            "Editor original Gen6/Gen7, especies y formas, aprendizaje y randomizador con tamaño y STAB configurables. Vista previa y guardado con historial.");
        AddButton((StackPanel)learn.Child,"Abrir Egg Moves",()=>_navigate("EggMoves"));
        stack.Children.Add(learn);
        var mega=Card("Mega Evolutions · Evoluciones Mega",
            "Qué especies pueden megaevolucionar y con qué piedra.",
            "Edita ambas Mega formas, piedras y habilitación por especie sin perder los bytes originales. Rayquaza conserva su regla especial.");
        AddButton((StackPanel)mega.Child,"Abrir Mega Evolutions",()=>_navigate("MegaEvolutions"));
        stack.Children.Add(mega);
        var typeChart=Card("Type Chart · Efectividad de tipos",
            "Qué tipo es eficaz, poco eficaz o no afecta a cada otro tipo.",
            "Matriz editable de 18×18 para Gen6 y Gen7, con inmunidades, resistencias y supereficacia. Vista previa y guardado con historial.","Parche de código");
        AddButton((StackPanel)typeChart.Child,"Abrir Type Chart",()=>_navigate("TypeChart"))
            .IsEnabled=_project.Generation is 6 or 7;
        stack.Children.Add(typeChart);
        var shiny=Card("Shiny Rate · Frecuencia shiny",
            "Aumenta la probabilidad de encontrar Pokémon shiny, o haz que todos lo sean.",
            "Rerolls PID y Everything Shiny usando el código ARM original. Firma verificada, vista previa, restaurar vanilla e historial.","Parche de código");
        AddButton((StackPanel)shiny.Child,"Abrir Shiny Rate",()=>_navigate("ShinyRate"))
            .IsEnabled=_project.Generation is 6 or 7;
        stack.Children.Add(shiny);
        var pickup=Card("Recogida · Pickup","Objetos que encuentran los Pokémon con la habilidad Recogida.","Objetos comunes y raros Gen6; objetos y probabilidades por nivel Gen7. Randomización legal, vista previa e historial.");
        AddButton((StackPanel)pickup.Child,"Abrir Pickup",()=>_navigate("Pickup"));stack.Children.Add(pickup);
        var owse=Card("OWSE [Dev] · Mapas y scripts",
            "Explorador de zonas, encuentros y scripts de USUM. Solo lectura.",
            "Explorador experimental de zonas USUM, entradas de encuentros y scripts. " +
            "El análisis es de solo lectura hasta comprobar la compatibilidad de edición.","Experimental");
        AddButton((StackPanel)owse.Child,"Abrir OWSE [Dev]",()=>_navigate("OWSE"))
            .IsEnabled=_project.Generation==7;
        if(ProjectFeatureAvailability.Supports(_project,"OWSE"))stack.Children.Add(owse);
        var maps=Card("Editor de mapas · zonas y eventos",
            "Mapa de cada zona con sus NPC, objetos, warps y activadores.",
            "X/Y y Rubí Omega/Zafiro Alfa: modelos y texturas reales vistos desde arriba, rejilla de permisos y eventos seleccionables con sus propiedades. Ultra Sol/Ultra Luna: mundos con sus modelos reales; eventos aún no disponibles. " +
            "Solo lectura hasta verificar cada campo editable.","Experimental");
        AddButton((StackPanel)maps.Child,"Abrir editor de mapas",()=>_navigate("MapEditor3ds"));
        if(ProjectFeatureAvailability.Supports(_project,"MapEditor3ds"))stack.Children.Add(maps);
    }
    /// <summary>«Exportar registro…»: writes the randomization log to a new text file (read-only for the project).</summary>
    internal static async Task ExportLogAsync(Window? owner,GameProjectSession project,Action<string>? status=null)
    {
        var picker=new Microsoft.Win32.SaveFileDialog{Filter="Registro de texto|*.txt",FileName=$"registro-randomizado-{System.IO.Path.GetFileName(project.ProjectRoot)}.txt"};
        if(picker.ShowDialog(owner)!=true)return;
        using var interaction=UiProgress.BlockInteraction();
        UiProgress.Begin("Registro del randomizado · leyendo el proyecto…");
        try
        {
            var progress=new Progress<string>(part=>UiProgress.Stage("Registro del randomizado · "+part));
            string text=await Task.Run(()=>RandomizationLog.Build(project,progress));
            await File.WriteAllTextAsync(picker.FileName,text,new System.Text.UTF8Encoding(false));
            status?.Invoke("Registro exportado: "+picker.FileName);
            StudioDialog.Notice(owner,"Registro exportado","El archivo describe el estado actual del juego. Contiene spoilers.",picker.FileName);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidOperationException){StudioDialog.Error(owner,"Registro del randomizado",ex.Message);}
        finally{UiProgress.End();}
    }
    /// <summary>«Exportar guía de niveles…»: the level guide of the project as it is now (read-only for the project).</summary>
    internal static async Task ExportLevelGuideAsync(Window? owner,GameProjectSession project,Action<string>? status=null)
    {
        if(UiProgress.IsInteractionBlocked)return;
        var picker=new Microsoft.Win32.SaveFileDialog{Filter="Guía de texto|*.txt",FileName=$"guia-niveles-{System.IO.Path.GetFileName(project.ProjectRoot)}.txt"};
        if(picker.ShowDialog(owner)!=true)return;
        string? written=null;
        using(UiProgress.BlockInteraction())
        {
            UiProgress.Begin("Guía de niveles · leyendo el proyecto…");
            try
            {
                string text=await Task.Run(()=>LevelGuide.Build(project,LevelGuide.ManualHeader(project)));
                await Task.Run(()=>LevelGuide.Write(text,picker.FileName));
                written=picker.FileName;status?.Invoke("Guía de niveles exportada: "+written);
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException){StudioDialog.Error(owner,"Guía de niveles",ex.Message);}
            finally{UiProgress.End();}
        }
        if(written is not null)
            LevelGuideUi.Notice(owner,"Guía de niveles exportada","Niveles de líderes, jefes, entrenadores importantes y tótems tal como están ahora en el proyecto. No contiene especies.",written,written);
    }
    internal static async Task ExportTrackerDataAsync(Window? owner,GameProjectSession project,Action<string>? status=null)
    {
        if(UiProgress.IsInteractionBlocked)return;
        var picker=new Microsoft.Win32.SaveFileDialog{Filter="Definitive Game Data JSON|*.json",FileName="definitive-game-data.json",OverwritePrompt=false};
        if(picker.ShowDialog(owner)!=true)return;
        using var interaction=UiProgress.BlockInteraction();
        UiProgress.Begin("Datos para Progressive Tracker · leyendo archivos guardados…");
        try
        {
            await Task.Run(()=>DefinitiveGameData.Export(project,picker.FileName));
            status?.Invoke("Datos para Progressive Tracker exportados: "+picker.FileName);
            StudioDialog.Notice(owner,"Datos exportados","Importa este JSON en la partida correspondiente de Progressive Tracker.",
                "Se exportó el estado guardado. La revisión no puede acreditarse solo con una extracción; el Tracker lo advertirá. No se modificó el proyecto.");
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or FormatException)
        {StudioDialog.Error(owner,"Exportar datos para Progressive Tracker",ex.Message);}
        finally{UiProgress.End();}
    }
    internal static async Task ExportMegaDiagnosisAsync(Window? owner,GameProjectSession project,Action<string>? status=null)
    {
        var picker=new Microsoft.Win32.SaveFileDialog{Filter="Informe de texto|*.txt",FileName=$"megaevoluciones-habilidades-{System.IO.Path.GetFileName(project.ProjectRoot)}.txt"};
        if(picker.ShowDialog(owner)!=true)return;
        UiProgress.Begin("Megaevoluciones · leyendo la tabla Personal guardada…");
        try
        {
            var (report,text)=await Task.Run(()=>{var r=MegaAbilityDiagnostics.Inspect(project);return(r,MegaAbilityDiagnostics.Describe(project,r));});
            await File.WriteAllTextAsync(picker.FileName,text,new System.Text.UTF8Encoding(false));
            status?.Invoke("Diagnóstico exportado: "+picker.FileName);
            StudioDialog.Notice(owner,"Diagnóstico exportado",$"{report.Rows.Count} formas revisadas; {report.SlotDependent} tienen una habilidad distinta según la ranura. No se modificó el proyecto.",picker.FileName);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
        {StudioDialog.Error(owner,"Diagnóstico de megaevoluciones",ex.Message);}
        finally{UiProgress.End();}
    }
    internal static async Task CompareMegaExportsAsync(Window? owner,Action<string>? status=null)
    {
        const string filter="Datos exportados para Progressive Tracker (JSON)|*.json";
        var first=new Microsoft.Win32.OpenFileDialog{Filter=filter,Title="Primer juego · datos exportados"};
        if(first.ShowDialog(owner)!=true)return;
        var second=new Microsoft.Win32.OpenFileDialog{Filter=filter,Title="Segundo juego · datos exportados"};
        if(second.ShowDialog(owner)!=true)return;
        var output=new Microsoft.Win32.SaveFileDialog{Filter="Informe de texto|*.txt",FileName="megaevoluciones-comparacion.txt"};
        if(output.ShowDialog(owner)!=true)return;
        UiProgress.Begin("Megaevoluciones · comparando las dos exportaciones…");
        try
        {
            var report=await Task.Run(()=>MegaAbilityComparison.CompareFiles(first.FileName,second.FileName));
            await File.WriteAllTextAsync(output.FileName,MegaAbilityComparison.Describe(report),new System.Text.UTF8Encoding(false));
            status?.Invoke("Comparación exportada: "+output.FileName);
            StudioDialog.Notice(owner,"Comparación exportada",$"{report.MegasCompared} megaevoluciones comparadas; {report.MegaDifferences.Count} tienen habilidades distintas entre los dos juegos. No se modificó nada.",output.FileName);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {StudioDialog.Error(owner,"Comparación de megaevoluciones",ex.Message);}
        finally{UiProgress.End();}
    }
    private void BuildRomTools(Panel stack)
    {
        if(DefinitiveGameData.Supports(_project))
        {
            var tracker=Card("Progressive Tracker · Datos del juego",
                "Exporta los datos guardados de Ultra Sol o Ultra Luna para consultar tus cambios en una partida del Tracker.",
                "Incluye especies y formas, estadísticas base, tipos, habilidades, movimientos, evoluciones y el estado guardado de Player Level Caps. La revisión de una extracción no se da por conocida; el Tracker pide confirmarla. Las ediciones sin guardar quedan fuera.");
            AddButton((StackPanel)tracker.Child,"Exportar datos para Progressive Tracker",()=>_=ExportTrackerDataAsync(Window.GetWindow(this),_project,text=>_status.Text=text));
            stack.Children.Add(tracker);
        }
        else if(_project.GameConfiguration.Limits.Expanded)stack.Children.Add(Card("Progressive Tracker · Datos del juego",DefinitiveGameData.ExpandedNotice));
        if(MegaAbilityDiagnostics.Supports(_project))
        {
            var megas=Card("Megaevoluciones · Diagnóstico de habilidades",
                "Revisa las habilidades de las megaevoluciones guardadas y exporta un informe para comparar con otro jugador.",
                "Solo lee el proyecto. Indica qué megaevoluciones tienen una habilidad distinta según la ranura del Pokémon e incluye la huella de la tabla Personal. «Comparar con otro jugador» lee dos archivos de «Exportar datos para Progressive Tracker» y dice qué megaevoluciones difieren. No reproduce un combate ni corrige nada.");
            AddButton((StackPanel)megas.Child,"Exportar diagnóstico de megaevoluciones…",()=>_=ExportMegaDiagnosisAsync(Window.GetWindow(this),_project,text=>_status.Text=text));
            AddButton((StackPanel)megas.Child,"Comparar con otro jugador…",()=>_=CompareMegaExportsAsync(Window.GetWindow(this),text=>_status.Text=text));
            AddButton((StackPanel)megas.Child,"Abrir Mega Ability Sync",()=>_navigate("MegaAbilitySync"));
            stack.Children.Add(megas);
        }
        var log=Card("Registro del randomizado","Exporta un archivo de texto con lo que tiene ahora el juego: regalos y estáticos, equipos de entrenadores, encuentros salvajes y los cambios guardados.",
            "Solo lee el proyecto. Cada parte se lee con su editor; si una no está disponible en este juego, el registro lo indica y sigue con las demás.","Spoiler");
        AddButton((StackPanel)log.Child,"Exportar registro…",()=>_=ExportLogAsync(Window.GetWindow(this),_project,text=>_status.Text=text));
        AddButton((StackPanel)log.Child,"Exportar guía de niveles…",()=>_=ExportLevelGuideAsync(Window.GetWindow(this),_project,text=>_status.Text=text));
        stack.Children.Add(log);
        var extract=Card("Extraer ROM · CXI / 3DS",
            "Convierte una ROM .3ds o .cxi en una carpeta de proyecto que puedes editar. El archivo original no cambia.",
            "Extracción en una carpeta nueva, con verificación de archivos y sin modificar el contenedor original.");
        AddButton((StackPanel)extract.Child,"Abrir extracción",()=>_navigate("Extraction"));
        stack.Children.Add(extract);
        var rebuild=Card("Rebuild · RomFS, ExeFS y .3DS",
            "Genera la ROM jugable con todos los cambios guardados. Es el último paso.",
            "Reconstrucción original de pk3DS: RomFS, ExeFS, 3DS completo y Trimmed 3DS. " +
            "Salida externa, staging temporal, verificación SHA-256 y progreso por etapas reales.","Paso final");
        AddButton((StackPanel)rebuild.Child,"Abrir Rebuild",()=>_navigate("Rebuild"));
        stack.Children.Add(rebuild);
        var integrity=Card("Reconstruir CRO / CRR",
            "Comprueba y recalcula las firmas de los módulos CRO después de editarlos.",
            "Verifica y recalcula hashes CRO. La tabla CRR se actualiza opcionalmente, con vista previa e historial conjunto.","Avanzado");
        AddButton((StackPanel)integrity.Child,"Abrir CRO / CRR",()=>_navigate("CroIntegrity"));
        stack.Children.Add(integrity);
        var restore=Card("Restaurar archivos de un backup","Recupera solo los archivos que elijas desde un backup, sin restaurar todo el proyecto.","Recupera archivos seleccionados de RomFS/ExeFS con vista previa, fingerprints e historial.");
        AddButton((StackPanel)restore.Child,"Abrir restauración selectiva",()=>_navigate("RestoreSelected"));stack.Children.Add(restore);
        {var title=Card((_project.Generation==7?"Logos e imágenes de inicio · Gen":"Pantallas de título · Gen")+_project.Generation,_project.GameConfiguration.USUM?"Logos 2D y animaciones de inicio: editor de imágenes y vídeos MOFLEX de acceso a la partida.":"Importa y exporta imágenes del título con verificación e historial.");AddButton((StackPanel)title.Child,"Abrir pantallas de título",()=>_navigate(_project.Generation==6?"TitleScreen6":"TitleScreen7"));stack.Children.Add(title);}
        if(_project.Generation==6){var shuffle=Card("GARC Shuffler Gen6","Mezcla entre sí archivos del juego. Pide un backup antes de aplicar.","Mezcla referencias FATB a archivos simples con lista vanilla de protección y backup obligatorio.","Avanzado");AddButton((StackPanel)shuffle.Child,"Abrir GARC Shuffler",()=>_navigate("GarcShuffle"));stack.Children.Add(shuffle);}
        var graphics=Card("Imágenes BCLIM / BFLIM","Ve y convierte imágenes del juego a PNG, o de PNG a BCLIM.","Vista previa y exportación PNG; conversión a BCLIM RGBA8 en un archivo independiente.");
        AddButton((StackPanel)graphics.Child,"Abrir herramientas gráficas",()=>_navigate("Graphics"));stack.Children.Add(graphics);
        var icon=Card("Icono y metadatos SMDH","El nombre y el icono del juego que se ven en el menú de la consola.","Edita los títulos y el publisher en 16 idiomas e importa/exporta imágenes del icono con historial.");
        AddButton((StackPanel)icon.Child,"Abrir editor SMDH",()=>_navigate("SMDH"));stack.Children.Add(icon);
        var audit=Card("Auditoría de archivos de la ROM",
            "Exporta una lista con la huella de cada archivo para comparar copias. No modifica el juego.",
            "Inventario reproducible con rutas relativas, tamaño y SHA-256 de cada archivo extraído. Exporta un JSON para comparar respaldos o detectar archivos alterados; no modifica el juego.","Avanzado");
        var panel=(StackPanel)audit.Child;
        AddButton(panel,"Exportar inventario SHA-256…",async ()=>
        {
            var picker=new Microsoft.Win32.SaveFileDialog
                {Filter="Inventario JSON|*.json",FileName="3ds-progressive-inventory.json"};
            if(picker.ShowDialog(Window.GetWindow(this))!=true)return;
            string root=_project.ProjectRoot,target=picker.FileName;
            UiProgress.Begin("Calculando hashes SHA-256 de los archivos de la ROM…");
            try
            {
                var items=await Task.Run(()=>
                {
                    UiProgress.Stage("Enumerando archivos RomFS/ExeFS…");
                    var files=Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories)
                        .Where(f=>f.StartsWith(Path.Combine(root,"RomFS")+Path.DirectorySeparatorChar,
                                StringComparison.OrdinalIgnoreCase)
                            ||f.StartsWith(Path.Combine(root,"ExeFS")+Path.DirectorySeparatorChar,
                                StringComparison.OrdinalIgnoreCase))
                        .OrderBy(f=>f,StringComparer.OrdinalIgnoreCase).ToArray();
                    var result=new List<RomFile>(files.Length);
                    UiProgress.Count("Archivos localizados",0,Math.Max(files.Length,1));
                    for(int i=0;i<files.Length;i++)
                    {
                        using var input=File.OpenRead(files[i]);
                        string digest=Convert.ToHexString(SHA256.HashData(input));
                        result.Add(new RomFile(Path.GetRelativePath(root,files[i]),
                            input.Length,digest));
                        UiProgress.Count("Calculando SHA-256 · "+Path.GetFileName(files[i]),
                            i+1,Math.Max(files.Length,1));
                    }
                    return result.ToArray();
                });
                File.WriteAllText(target,JsonSerializer.Serialize(new
                {
                    Game=_project.GameName,Project=Path.GetFileName(root),
                    Files=items
                },new JsonSerializerOptions{WriteIndented=true}));
                _status.Text=$"Inventario exportado: {items.Length} archivos con SHA-256.";
            }
            catch(Exception ex)
            {
                StudioDialog.Error(Window.GetWindow(this),"Inventario de ROM",ex.Message);
                _status.Text="Error al exportar el inventario: "+ex.Message;
            }
            finally{UiProgress.End();}
        });
        stack.Children.Add(audit);
        var lz=Card("LZ11 · Compresión y descompresión",
            "Comprime o descomprime un archivo suelto en formato LZ11. El original no se reemplaza.",
            "Compatible con pk3DS vanilla. Selecciona un archivo de hasta 15 MB y un destino nuevo; no reemplaza el archivo original.","Avanzado");
        var lzButtons=new WrapPanel();((StackPanel)lz.Child).Children.Add(lzButtons);
        AddButton(lzButtons,"Descomprimir LZ11…",()=>_ = RunLz11Async(true));
        AddButton(lzButtons,"Comprimir LZ11…",()=>_ = RunLz11Async(false));
        stack.Children.Add(lz);
        var backup=Card("Backup completo verificado",
            "Copia verificada del proyecto y su historial; lo mismo que «Generar backup» en la cabecera.",
            "Copia de trabajo y su historial. Se utiliza el mismo motor ProjectBackup del editor, sin duplicar ni cambiar su política.");
        AddButton((StackPanel)backup.Child,"Crear backup del proyecto…",_backup);
        stack.Children.Add(backup);
        var exports=Card("Exportaciones de datos",
            "Cada editor exporta sus propios CSV, JSON o templates. Accesos directos:",
            "Para evitar exportaciones incompletas, se reutilizan los editores con su validación existente.");
        var buttons=new WrapPanel();((StackPanel)exports.Child).Children.Add(buttons);
        AddButton(buttons,"MT y tutores",()=>_navigate("MachineTutor"));
        AddButton(buttons,"Level Up Moves",()=>_navigate("LevelUp"));
        AddButton(buttons,"Historia y textos",()=>_navigate("GameText"));
        stack.Children.Add(exports);
    }
    private async Task RunLz11Async(bool decompress)
    {
        var input=new Microsoft.Win32.OpenFileDialog{Title=decompress?"LZ11 · Archivo comprimido":"LZ11 · Archivo original"};
        if(input.ShowDialog(Window.GetWindow(this))!=true)return;
        if(new FileInfo(input.FileName).Length>15*1024*1024)
        {
            StudioDialog.Error(Window.GetWindow(this),"LZ11","El motor vanilla limita esta operación a 15 MB.");return;
        }
        var output=new Microsoft.Win32.SaveFileDialog
        {
            Title=decompress?"Guardar archivo descomprimido":"Guardar archivo LZ11",
            FileName=Path.GetFileNameWithoutExtension(input.FileName)+(decompress?"_dec.bin":".lz")
        };
        if(output.ShowDialog(Window.GetWindow(this))!=true)return;
        string source=Path.GetFullPath(input.FileName),dest=Path.GetFullPath(output.FileName);
        if(File.Exists(dest)||string.Equals(source,dest,StringComparison.OrdinalIgnoreCase))
        {
            StudioDialog.Error(Window.GetWindow(this),"LZ11",
                "El destino debe ser un archivo nuevo y distinto del original.");return;
        }
        UiProgress.Begin(decompress?"LZ11 · Descomprimiendo…":"LZ11 · Comprimiendo…");
        try
        {
            await Task.Run(()=>
            {
                if(decompress)pk3DS.Core.CTR.LZSS.Decompress(source,dest);
                else pk3DS.Core.CTR.LZSS.Compress(source,dest);
            });
            if(!File.Exists(dest)||new FileInfo(dest).Length==0)
                throw new InvalidDataException("El motor no generó un archivo de salida válido.");
            _status.Text=$"LZ11 completado: {Path.GetFileName(dest)} · "+
                $"{new FileInfo(dest).Length:N0} bytes. Archivo fuente intacto.";
        }
        catch(Exception ex)
        {
            try{if(File.Exists(dest))File.Delete(dest);}catch(IOException){}
            StudioDialog.Error(Window.GetWindow(this),"LZ11",ex.Message);
        }
        finally{UiProgress.End();}
    }
    private void BuildAutomation(Panel stack)
    {
        var summary=Card("Randomizadores por sección",
            "Accesos directos al randomizador de cada sección. Para randomizar varias secciones de una vez, usa el Randomizado guiado de Inicio.");
        var commands=new WrapPanel();((StackPanel)summary.Child).Children.Add(commands);
        AddButton(commands,"Pokémon · Randomización masiva",_personalBatch);
        AddButton(commands,"Entrenadores",()=>_navigate("Trainers"));
        AddButton(commands,"Encuentros salvajes",()=>_navigate("Encounters"));
        AddButton(commands,"Encuentros estáticos",()=>_navigate("StaticEncounters"));
        AddButton(commands,"Level Up · Randomizar todos",()=>_navigate("LevelUp"));
        stack.Children.Add(summary);
        var templates=Card("Perfiles + Batch ROM Builder",
            "Guarda una randomización como perfil para repetirla, compartirla o aplicarla a otra copia; genera varias ROMs, cada una con su propia semilla.",
            "Los perfiles importan Global Template y perfiles anteriores; la receta clásica sigue en su pestaña. Batch construye cada .3ds con copia limpia, semilla única y manifiesto SHA-256 independiente.");
        var templateCommands=new WrapPanel();((StackPanel)templates.Child).Children.Add(templateCommands);
        AddButton(templateCommands,"Abrir perfiles",()=>_navigate("GlobalTemplate"));
        AddButton(templateCommands,"Abrir Batch ROM Builder",()=>_navigate("BatchRom"));
        stack.Children.Add(templates);
        var history=Card("Historial de ejecuciones",
            "Cada guardado confirmado registra el módulo, las opciones y los archivos afectados. Consulta el historial antes de iniciar otra randomización.");
        AddButton((StackPanel)history.Child,"Abrir historial",()=>_navigate("History"));
        stack.Children.Add(history);
    }
    private void BuildSettings(Panel stack)
    {
        var prefsLanguage=AppPreferences.Load();
        var language=Card("Options → Language · Idioma de datos del juego",
            "Idioma en que se leen los nombres, movimientos y textos del juego. No traduce la interfaz ni modifica la ROM.",
            "Selección original de pk3DS. Cambia los nombres, movimientos y textos que se LEEN " +
            "de los archivos del juego, no el idioma de los textos fijos de la interfaz WPF. " +
            "No traduce ni modifica los datos guardados en la ROM.");
        var languagePanel=(StackPanel)language.Child;
        var languagePicker=new System.Windows.Controls.ComboBox
        {
            MinWidth=260,HorizontalAlignment=System.Windows.HorizontalAlignment.Left,
            ItemsSource=new[]{"カタカナ · Japonés", "漢字 · Japonés (kanji)", "English",
                "Français", "Italiano", "Deutsch", "Español", "한국",
                "中文 (简体)", "中文 (繁體)"}.Take(_project.Generation==6?8:10).ToArray(),
            SelectedIndex=Math.Clamp(prefsLanguage.GameTextLanguageIndex,0,_project.Generation==6?7:9),
            Margin=new Thickness(0,0,0,10)
        };
        languagePanel.Children.Add(languagePicker);
        AddButton(languagePanel,"Guardar idioma y recargar proyecto",()=>
        {
            if(_project.Generation==6&&languagePicker.SelectedIndex>7)
                throw new NotSupportedException("Los juegos Gen6 no admiten los dos últimos idiomas.");
            prefsLanguage.GameTextLanguageIndex=languagePicker.SelectedIndex;
            prefsLanguage.Save();
            _navigate("ReloadLanguage");
        });
        stack.Children.Add(language);
        var help=Card("Options → About pk3DS / About GARCs",
            "Información de la aplicación y lista de archivos GARC del juego abierto.");
        var helpButtons=new WrapPanel();
        ((StackPanel)help.Child).Children.Add(helpButtons);
        AddButton(helpButtons,"About pk3DS",()=>StudioDialog.Notice(Window.GetWindow(this),
            "Acerca de Definitive Randomizer",
            "Interfaz Definitive Randomizer sobre pk3DS.Core. Proyecto abierto: "+_project.GameName+
            " · Gen "+_project.Generation+". Historial de modificaciones verificadas. " +
            "Los parches binarios necesitan validación en runtime."));
        AddButton(helpButtons,"About GARCs",()=>
        {
            if(StudioDialog.AutomatedChecks)return;
            CreateGarcDialog().ShowDialog();
        });
        stack.Children.Add(help);
        var paths=Card("Carpetas predeterminadas · solo en este equipo",
            "Se guardan en AppData local, nunca en RomFS ni ExeFS. Se reutilizan al abrir proyectos y al crear backups.");
        var panel=(StackPanel)paths.Child;
        var prefs=AppPreferences.Load();
        TextBox Field(string label,string value)
        {
            panel.Children.Add(new TextBlock{Text=label,Foreground=(Brush)FindResource("TextSoft"),
                Margin=new Thickness(0,5,0,6)});
            var box=new TextBox{Text=value,MinHeight=32,Margin=new Thickness(0,0,0,10)};
            panel.Children.Add(box);return box;
        }
        var project=Field("Carpeta inicial al abrir proyecto",prefs.DefaultProjectFolder);
        var backup=Field("Carpeta inicial para backups",prefs.DefaultBackupFolder);
        AddButton(panel,"Guardar carpetas predeterminadas",()=>
        {
            prefs.DefaultProjectFolder=project.Text.Trim();
            prefs.DefaultBackupFolder=backup.Text.Trim();
            prefs.Save();_status.Text="Preferencias guardadas en este equipo.";
        });
        stack.Children.Add(paths);
        var info=Card("Proyecto y compatibilidad",
            $"Proyecto actual: {_project.GameName}\nGeneración: {_project.Generation}\nRuta: {_project.ProjectRoot}\n" +
            "Los parches de código solo aparecen en los juegos donde se ha comprobado su compatibilidad.");
        AddButton((StackPanel)info.Child,"Copiar ruta del proyecto",()=>
        {Clipboard.SetText(_project.ProjectRoot);_status.Text="Ruta copiada al portapapeles.";});
        stack.Children.Add(info);
    }
    private sealed record RomFile(string Path,long Bytes,string Sha256);
}
