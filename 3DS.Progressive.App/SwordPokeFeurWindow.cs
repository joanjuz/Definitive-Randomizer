using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using pk3DS.Core.NX;
using ThreeDS.Progressive.Services.Switch;
using TabControl=System.Windows.Controls.TabControl;
using Binding=System.Windows.Data.Binding;
using HorizontalAlignment=System.Windows.HorizontalAlignment;
using Button=System.Windows.Controls.Button;
using TextBox=System.Windows.Controls.TextBox;
using CheckBox=System.Windows.Controls.CheckBox;
using ComboBox=System.Windows.Controls.ComboBox;
using Label=System.Windows.Controls.Label;
using DataGrid=System.Windows.Controls.DataGrid;
namespace ThreeDS.Progressive;
internal sealed class PokeFeurCapRow
{
    public string Stage {get;init;}="";
    public string Level {get;set;}="100";
}
internal sealed class SwordPokeFeurWindow:Window
{
    internal event Action? Changed;
    internal Action? EmbeddedClose {get;set;}
    internal Action<string>? EmbeddedNavigate {get;set;}
    internal bool IsWorking=>_busy;
    private Window DialogOwner=>IsVisible?this:Owner??this;
    private void CloseEditor(){if(EmbeddedClose is not null)EmbeddedClose();else Close();}
    internal FrameworkElement TakePage(){var page=(FrameworkElement)Content;void ClearCancel(DependencyObject node){if(node is Button b)b.IsCancel=false;foreach(var child in LogicalTreeHelper.GetChildren(node).OfType<DependencyObject>())ClearCancel(child);}ClearCancel(page);Content=null;return page;}
    // No submenu: the workspace sidebar chooses the section (0 runtime encounters, 1 level caps and EXP, 2 tools).
    private static readonly string[] SectionTitles={"Encuentros del runtime","Level caps y EXP","Mecánicas"};
    private readonly TextBlock _sectionTitle=new(){FontSize=22,TextWrapping=TextWrapping.Wrap};
    private PokeFeurOptions? _synced;
    internal void SelectTab(int index)
    {
        if(index==2)ShowMechanic(null);
        _tabs.SelectedIndex=index;_sectionTitle.Text=_game+" · "+SectionTitles[Math.Clamp(index,0,SectionTitles.Length-1)];
        // Another page (encounters) may have changed the shared runtime configuration: show it, unless a preview is pending here.
        if(!_busy&&_pending is null&&!ReferenceEquals(_synced,_project.PokeFeurCurrent)){_synced=_project.PokeFeurCurrent;SetOptions(_synced??new PokeFeurOptions());}
    }
    private readonly string _game;
    private readonly SwordShieldProject _project;
    private PokeFeurPackage? _package;
    private PokeFeurPreview? _pending;
    private bool _busy;
    private readonly TabControl _tabs=new();
    private readonly TextBox _packagePath=new(){IsReadOnly=true},_seed=new(){IsReadOnly=true},_visiblePool=new(),_battlePool=new(),_multiplier=new(),_shiny=new(),_spawns=new();
    private readonly CheckBox _random=new(){Content="Activar randomizador de encuentros del runtime"},_caps=new(){Content="Activar level caps de EXP"},_autoCaps=new(){Content="Derivar los 9 caps de los jefes de esta sesión"},_exp=new(){Content="Modificar ganancia de EXP"},_share=new(){Content="Repartir Exp. activado"},_fully=new(){Content="Retirar el límite por completo"},_chain=new(){Content="Conservar la cadena después de un Pokémon con aura brillante"};
    internal void UseTrainerCaps(){_caps.IsChecked=true;_autoCaps.IsChecked=true;_capMode.SelectedIndex=0;}
    private readonly ComboBox _visible=new(){IsEditable=false,ItemsSource=new[]{"Original · conservar modelos","Aleatorio en cada encuentro","Aleatorio por zona","Aleatorio global","Descubrimiento · original hasta revelar","Descubrimiento · señuelo aleatorio"}},_battle=new(){IsEditable=false,ItemsSource=new[]{"Original","Aleatorio en cada encuentro","Aleatorio por zona","Aleatorio global"}},_capMode=new(){IsEditable=false,ItemsSource=new[]{"Por medallas · gimnasios y Liga","Comparar receptor y derrotado"}};
    private readonly Dictionary<PokeFeurFeature,CheckBox> _features=new();
    private readonly DataGrid _capGrid=new(){AutoGenerateColumns=false,CanUserAddRows=false,CanUserDeleteRows=false,EnableRowVirtualization=true,FrozenColumnCount=1};
    private readonly List<PokeFeurCapRow> _rows=Enumerable.Range(0,9).Select(i=>new PokeFeurCapRow{Stage=i<8?$"{i} medallas · Gimnasio {i+1}":"8 medallas · Campeón"}).ToList();
    private readonly TextBox _details=new(){IsReadOnly=true,AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MinHeight=170};
    private readonly TextBlock _status=new(){TextWrapping=TextWrapping.Wrap};
    private readonly Button _prepare=new(){Content="Previsualizar"},_apply=new(){Content="Añadir al mod",IsEnabled=false},_remove=new(){Content="Retirar runtime"},_install=new(){Content="Instalar configuración SD…"},_close=new(){Content="Cerrar",IsCancel=true};
    internal SwordPokeFeurWindow(SwordShieldProject project)
    {
        _project=project;string game=project.Identity.TitleId=="01008DB008C2C000"?"Escudo":"Espada";_game=game;Title=game+" · encuentros, EXP y herramientas";Width=1000;Height=790;MinWidth=560;MinHeight=420;MaxWidth=SystemParameters.WorkArea.Width;MaxHeight=SystemParameters.WorkArea.Height;WindowStartupLocation=WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty,"Bg");SetResourceReference(ForegroundProperty,"TextMain");NameScope.SetNameScope(this,new NameScope());
        var root=new Grid{Margin=new Thickness(16)};Content=root;root.RowDefinitions.Add(new(){Height=GridLength.Auto});root.RowDefinitions.Add(new(){Height=new GridLength(1,GridUnitType.Star)});root.RowDefinitions.Add(new(){Height=GridLength.Auto});root.RowDefinitions.Add(new(){Height=GridLength.Auto});
        var header=new StackPanel();root.Children.Add(header);_sectionTitle.Text=game+" · encuentros, level caps y herramientas";header.Children.Add(_sectionTitle);
        header.Children.Add(new TextBlock{Text=(game=="Escudo"?"Escudo: comprobado de forma automática; combate sorpresa, captura, menús y herramientas aún sin probar en el juego. ":"Combate sorpresa, captura y menús probados en el juego. Los level caps y las demás funciones aún no se han probado en el juego. ")+"Previsualizar o añadir no escribe en la extracción ni en la SD.",TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,10)});
        Grid.SetRow(_tabs,1);root.Children.Add(_tabs);var package=Tab("Runtime y recetas");Field(package,"Runtime integrado y verificado (GPL-3.0)",_packagePath,"PokePackagePath");
        package.Children.Add(new TextBlock{Text="El runtime y sus scripts están integrados en la aplicación: no necesitas descargar ni importar un paquete. Se verifica su integridad antes de usarlos. La configuración SD es compartida entre mods PokeFeur; cierra el juego antes de instalarla.",TextWrapping=TextWrapping.Wrap});
        Action(package,"Importar receta runtime…",LoadRecipe);Action(package,"Guardar receta runtime…",SaveRecipe);package.Children.Add(new TextBlock{Text="Las recetas contienen opciones, pools y caps; no contienen ROM, ejecutables ni rutas personales. No son un Global Template de 3DS.",TextWrapping=TextWrapping.Wrap});
        var enc=Tab("Encuentros");Check(enc,_random,"PokeRandomizer");Field(enc,"Semilla aleatoria",_seed,"PokeSeed");Action(enc,"Nueva semilla aleatoria",()=>{_seed.Text=SwitchSeed.New64().ToString(CultureInfo.InvariantCulture);Invalidate();});Field(enc,"Pokémon visible",_visible,"PokeVisibleMode");Field(enc,"Pokémon de combate",_battle,"PokeBattleMode");Field(enc,"Pool visible · IDs separados por comas; vacío = presentes",_visiblePool,"PokeVisiblePool");Field(enc,"Pool de combate · IDs separados por comas; vacío = presentes",_battlePool,"PokeBattlePool");
        enc.Children.Add(new TextBlock{Text="Los pools usan especies base presentes en la extracción. Para el combate sorpresa, elige «Original» como Pokémon visible y «Aleatorio en cada encuentro» como Pokémon de combate. Descubrimiento guarda progreso en SD; no se reinicia automáticamente. Los demás modos aún no se han probado en el juego.",TextWrapping=TextWrapping.Wrap});
        var exp=Tab("Level caps y EXP");Check(exp,_caps,"PokeCaps");Field(exp,"Modo de level cap",_capMode,"PokeCapMode");Check(exp,_autoCaps,"PokeAutoCaps");Action(exp,"Leer caps de jefes actuales",()=>_ = DeriveCapsAsync());
        exp.Children.Add(new TextBlock{Text="Nueve límites de 1 a 100: uno antes de cada gimnasio y otro para el Campeón. El modo automático toma el nivel máximo de cada equipo actual; si cambian después, hay que actualizar la vista previa.",TextWrapping=TextWrapping.Wrap});
        _capGrid.Columns.Add(new DataGridTextColumn{Header="Progreso",Binding=new Binding("Stage"),IsReadOnly=true,Width=new DataGridLength(2,DataGridLengthUnitType.Star)});_capGrid.Columns.Add(new DataGridTextColumn{Header="Level cap (1–100)",Binding=new Binding("Level"){UpdateSourceTrigger=UpdateSourceTrigger.PropertyChanged},Width=new DataGridLength(1,DataGridLengthUnitType.Star)});_capGrid.ItemsSource=_rows;_capGrid.MinHeight=180;_capGrid.MaxHeight=320;DarkGridTheme.Apply(_capGrid);AutomationProperties.SetName(_capGrid,"Nueve level caps por medallas");RegisterName("PokeCapGrid",_capGrid);exp.Children.Add(_capGrid);
        Check(exp,_exp,"PokeExpRuntime");Field(exp,"Multiplicador EXP (0,01–100)",_multiplier,"PokeExpMultiplier");Check(exp,_share,"PokeExpShare");
        BuildMechanics(Tab("Herramientas"));
        var preview=Tab("Vista previa");preview.Children.Add(_details);AutomationProperties.SetName(_details,"Configuración y recursos preparados, de solo lectura");RegisterName("PokeDetails",_details);
        var footer=new WrapPanel{Margin=new Thickness(0,10,0,6)};Grid.SetRow(footer,2);root.Children.Add(footer);foreach(var b in new[]{_prepare,_apply,_remove,_install,_close}){b.Margin=new Thickness(0,0,8,6);EditorPresentation.StyleAction(b,b==_apply?EditorPresentation.ActionRole.Primary:EditorPresentation.ActionRole.Secondary);footer.Children.Add(b);}
        // The recipes and the preview are not sections of their own: they stay below every section.
        var packageItem=(TabItem)_tabs.Items[0];var previewItem=(TabItem)_tabs.Items[4];_tabs.Items.Remove(previewItem);_tabs.Items.Remove(packageItem);
        var packageContent=(FrameworkElement)packageItem.Content;var previewContent=(FrameworkElement)previewItem.Content;packageItem.Content=null;previewItem.Content=null;packageContent.MaxHeight=previewContent.MaxHeight=240;
        var hidden=new Style(typeof(TabItem));hidden.Setters.Add(new Setter(UIElement.VisibilityProperty,Visibility.Collapsed));hidden.Setters.Add(new Setter(System.Windows.Controls.Control.ForegroundProperty,new DynamicResourceExtension("TextMain")));_tabs.SetResourceReference(ForegroundProperty,"TextMain");_tabs.ItemContainerStyle=hidden;_tabs.BorderThickness=new Thickness(0);_tabs.Padding=new Thickness(0);
        root.Children.Remove(footer);var bottom=new StackPanel();Grid.SetRow(bottom,2);root.Children.Add(bottom);
        bottom.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty,"TextMain");bottom.Children.Add(new Expander{Header="Vista previa de la configuración",Content=previewContent,Margin=new Thickness(0,8,0,0)});
        bottom.Children.Add(new Expander{Header="Runtime y recetas",Content=packageContent,Margin=new Thickness(0,4,0,0)});bottom.Children.Add(footer);
        Grid.SetRow(_status,3);root.Children.Add(_status);AutomationProperties.SetLiveSetting(_status,AutomationLiveSetting.Polite);
        RegisterName("PokePreview",_prepare);RegisterName("PokeApply",_apply);RegisterName("PokeInstallSd",_install);RegisterName("PokeRemove",_remove);
        _prepare.Click+=async(_,_)=>await PreviewAsync();_apply.Click+=(_,_)=>Apply();_remove.Click+=(_,_)=>{try{_project.RemovePokeFeur();Changed?.Invoke();Invalidate();_status.Text="Runtime retirado de la sesión; los cambios de Pokémon y ROMFS se conservan.";}catch(Exception e){Error(e);}};_install.Click+=(_,_)=>InstallSd();_close.Click+=(_,_)=>CloseEditor();Closing+=(_,e)=>{if(_busy)e.Cancel=true;};
        _capGrid.CellEditEnding+=(_,_)=>Invalidate();_autoCaps.Checked+=(_,_)=>_capGrid.IsReadOnly=true;_autoCaps.Unchecked+=(_,_)=>_capGrid.IsReadOnly=false;
        SetOptions(project.PokeFeurCurrent??new PokeFeurOptions());
        SetPackage(PokeFeurPackage.BuiltIn(_project.Identity.TitleId));
        Refresh();Loaded+=(_,_)=>_tabs.Focus();
    }
    // «Mecánicas» as in the other games: a card for each one, and its options in a page of its own. The controls are the same ones from the start,
    // so the preview, the recipes and what is applied do not depend on the page that is open.
    private readonly record struct Mechanic(string Name,string Description,FrameworkElement Page,CheckBox[] Boxes,TextBlock State,Button Open,Func<bool>? Active=null);
    private readonly List<Mechanic> _mechanics=[];
    private StackPanel _mechanicsPage=new();
    private FrameworkElement? _mechanicsHub;
    internal IReadOnlyList<string> MechanicNames=>[.._mechanics.Select(m=>m.Name)];
    private void BuildMechanics(StackPanel host)
    {
        _mechanicsPage=host;host.Margin=new Thickness(0,8,6,12);
        foreach(var feature in PokeFeurOptions.AvailableCatalog)_features.Add(feature.Feature,new CheckBox{Content="Activar "+char.ToLower(feature.Label[0],CultureInfo.CurrentCulture)+feature.Label[1..],Margin=new Thickness(0,5,0,5)});
        var grid=new TileGrid{MinTileWidth=300,Gap=12};_mechanicsHub=grid;
        // Two features that change the same thing share a card.
        PokeFeurFeature[][] cards=[[PokeFeurFeature.OverworldShiny],[PokeFeurFeature.UncapLevel],[PokeFeurFeature.Glimwood],[PokeFeurFeature.Following],[PokeFeurFeature.Fishing],[PokeFeurFeature.Synchronization],[PokeFeurFeature.EarlyBike],[PokeFeurFeature.Camera,PokeFeurFeature.FreeCamera],[PokeFeurFeature.PcMenu],[PokeFeurFeature.RuntimeStatus]];
        foreach(var card in cards.Concat(PokeFeurOptions.AvailableCatalog.Where(f=>!cards.Any(c=>c.Contains(f.Feature))).Select(f=>new[]{f.Feature})))
        {
            var infos=card.Select(c=>PokeFeurOptions.AvailableCatalog.First(f=>f.Feature==c)).ToArray();
            string name=card.Length>1?"Cámara":infos[0].Label,description=card.Length>1?"Ajusta la cámara o muévela libremente durante la partida.":infos[0].Description;
            var page=new StackPanel{Margin=new Thickness(12,0,12,0)};
            var back=new Button{Content="← Mecánicas",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(-14,0,0,8)};EditorPresentation.StyleAction(back,EditorPresentation.ActionRole.Tertiary);AutomationProperties.SetName(back,"Volver a Mecánicas");back.Click+=(_,_)=>ShowMechanic(null);page.Children.Add(back);
            page.Children.Add(new TextBlock{Text=name,FontSize=20,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});page.Children.Add(MechanicView.Soft(description,6));
            var inside=new StackPanel();var panel=new Border{Child=inside,Margin=new Thickness(0,14,0,0)};panel.SetResourceReference(StyleProperty,"EditorPanel");page.Children.Add(panel);
            foreach(var info in infos)
            {
                Check(inside,_features[info.Feature],"PokeFeature"+info.Feature);
                if(infos.Length>1)inside.Children.Add(MechanicView.Soft(info.Description,0));
            }
            switch(card[0])
            {
                case PokeFeurFeature.OverworldShiny:Field(inside,"Probabilidad añadida (0–100)",_shiny,"PokeShinyBoost");break;
                case PokeFeurFeature.Glimwood:Field(inside,"Pokémon a la vez (1–20)",_spawns,"PokeSpawns");break;
                case PokeFeurFeature.UncapLevel:Check(inside,_fully,"PokeFullyUncap");break;
                case PokeFeurFeature.Fishing:Check(inside,_chain,"PokeFishingChain");break;
            }
            page.Children.Add(MechanicView.Soft("Para que llegue al juego: «Previsualizar», «Añadir al mod» e instala la configuración en la SD.",12));
            var tile=HubCard.Create(name,description,tag:card[0]==PokeFeurFeature.Underworld?"Experimental":null);
            var row=new WrapPanel();((StackPanel)tile.Child).Children.Add(row);
            var open=new Button{Content="Abrir",Margin=new Thickness(0,0,12,0)};EditorPresentation.StyleAction(open,EditorPresentation.ActionRole.Secondary);AutomationProperties.SetName(open,"Abrir "+name);open.Click+=(_,_)=>ShowMechanic(name);row.Children.Add(open);
            var state=new TextBlock{VerticalAlignment=VerticalAlignment.Center,FontWeight=FontWeights.SemiBold};state.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");row.Children.Add(state);
            grid.Children.Add(tile);_mechanics.Add(new(name,description,page,[..card.Select(c=>_features[c])],state,open));
        }
        TypeChartCard(grid);
        PageCard(grid,new("Prices","Tienda por medallas","Vende piedras, objetos evolutivos y mentas en los Centros Pokémon según tus medallas.",v=>BdspMechanics.BadgeShop(v,_project.SoldByBadges(),pk3DS.Core.NX.SwordShieldBadgeShop.Groups,[..Enumerable.Range(0,1608).Select(_project.ItemName)],
            "Conservan su precio, salvo las mentas: cuestan 3000 ₽, porque en el juego no se venden por dinero. Se incluyen al exportar el mod.")),
            ()=>_project.SoldByBadges() is not null,o=>{_project.SellByBadges(o.BadgeShop!);return "Tiendas cambiadas. Se incluyen al exportar el mod.";});
        CodeCards(grid);
        ShowMechanic(null);
    }
    private sealed record CodeOption(string Name,string Help,Func<SwitchCodeTweaks,bool> Get,Func<SwitchCodeTweaks,bool,SwitchCodeTweaks> Set);
    /// <summary>The small changes of the program: each page shows what the project has and turns it on or off.</summary>
    private void CodeCards(TileGrid grid)
    {
        void Card(string key,string name,string description,string? note,params CodeOption[] options)=>PageCard(grid,new(key,name,description,v=>
        {
            var now=_project.CodeTweaks;_wantedTweaks=now;
            foreach(var option in options)
            {
                var check=new CheckBox{Content=option.Name,IsChecked=option.Get(now),Margin=new Thickness(0,option==options[0]?0:14,0,0)};AutomationProperties.SetName(check,option.Name);
                // The page only says that something changed; the whole state goes in «_wantedTweaks».
                v.Add(check,o=>{bool on=check.IsChecked==true;_wantedTweaks=option.Set(_wantedTweaks,on);return on==option.Get(now)?o:o with{PersistentItems=true};});
                v.Note(option.Help);
            }
            if(note is not null)v.Note(note);
        },Tag:ThreeDS.Progressive.Mechanic.Code),()=>options.Any(o=>o.Get(_project.CodeTweaks)),_=>_project.SetCodeTweaks(_wantedTweaks)?"Aplicado. Se incluye al exportar el mod.":"No hay cambios que aplicar.");
        Card("Endless","Objetos de uso infinito","Caramelos Raros, repelentes y curas que no se gastan.","Necesitas tener al menos uno en la mochila. Si los vendes o los tiras, se pierden.",
            new("Caramelo Raro infinito","Al usar Caramelos Raros no se gastan. Los Caramelos Exp. se gastan como siempre.",t=>t.EndlessCandy,(t,on)=>t with{EndlessCandy=on}),
            new("Repelente infinito","El Repelente, el Superrepelente y el Máximo Repelente no se gastan.",t=>t.EndlessRepel,(t,on)=>t with{EndlessRepel=on}),
            new("Cura infinita","Restaurar Todo, Revivir Máximo y Elixir Máximo no se gastan fuera de combate. En combate se gastan como siempre.",t=>t.EndlessCure,(t,on)=>t with{EndlessCure=on}));
        Card("Obedience","Obediencia","Los Pokémon de intercambio te obedecen a cualquier nivel.",null,
            new CodeOption("Los Pokémon intercambiados siempre obedecen","Los que recibes en un intercambio te hacen caso siempre, tengan el nivel que tengan y sin importar cuántas medallas lleves. Así puedes usarlos hasta el tope de nivel que elijas.",t=>t.TradesObey,(t,on)=>t with{TradesObey=on}));
        Card("SecretTrades","Intercambio sorpresa","Los personajes no te dicen qué Pokémon te van a dar.","La Cápsula y el Parche Habilidad ya preguntan en este juego sin decir la habilidad nueva.",
            new CodeOption("No decir qué Pokémon recibes","El diálogo nombra solo el Pokémon que te piden; el que te dan aparece como «Pokémon» y lo descubres al recibirlo. Vale para todos los idiomas del juego.",t=>t.SecretTrades,(t,on)=>t with{SecretTrades=on}));
        Card("Persistent","Objetos persistentes","Los objetos que se gastan en combate vuelven al terminar.",null,
            new CodeOption("Objetos persistentes","Las bayas, la Banda Focus y los demás objetos que se gastan o te quitan vuelven al terminar el combate. Lo que consigas de un salvaje con un Pokémon que no llevaba nada te lo quedas.",t=>t.PersistentItems,(t,on)=>t with{PersistentItems=on}));
        Card("Speed","Texto y combates","Texto instantáneo y combates más rápidos.",null,
            new("Texto instantáneo","Vale para la velocidad de texto rápida: elígela en las opciones del juego. Las otras dos siguen igual.",t=>t.InstantText,(t,on)=>t with{InstantText=on}),
            new("Combates más rápidos","Las barras de PS y de experiencia se mueven hasta cuatro veces más rápido y cada mensaje espera la mitad. Los menús y las animaciones de los movimientos no cambian.",t=>t.FastBattles,(t,on)=>t with{FastBattles=on}));
        Card("QuickCenter","Centro Pokémon rápido","La enfermera cura al equipo sin la animación ni los mensajes de en medio.",null,
            new CodeOption("Centro Pokémon rápido","La pregunta de antes y la despedida siguen igual.",t=>t.QuickCenter,(t,on)=>t with{QuickCenter=on}));
        PageCard(grid,new("SinglePurchase","Compra única","Las tiendas especiales venden una sola unidad de cada objeto.",v=>
        {
            var now=_project.CodeTweaks;_wantedTweaks=now;const string name="Comprar cada objeto una sola vez";
            var check=new CheckBox{Content=name,IsChecked=now.SinglePurchase};AutomationProperties.SetName(check,name);
            v.Add(check,o=>{bool on=check.IsChecked==true;_wantedTweaks=_wantedTweaks with{SinglePurchase=on,UnlimitedItems=on?_wantedTweaks.UnlimitedItems:null};return on==now.SinglePurchase?o:o with{PersistentItems=true};});
            v.Note("Vale para las tiendas especiales que cobran con dinero. El mostrador principal, las MT, los ingredientes de curri y lo que se paga con PB o vatios siguen igual.");
            v.Note("La partida recuerda cada objeto comprado, da igual en qué tienda. Si lo vuelves a pedir, te dice que no puedes llevar más.");
            var free=SwordShieldSinglePurchase.Parse(now.UnlimitedItems);var picker=new BdspSinglePurchasePicker(_project.SoldInSpecialShops(),free,[..Enumerable.Range(0,1608).Select(_project.ItemName)]);
            v.Note("Marca los objetos que se puedan comprar sin límite:");
            v.Add(picker,o=>
            {
                string? items=SwordShieldSinglePurchase.Text(picker.Boxes.Where(b=>b.Box.IsChecked==true).Select(b=>b.Item));
                if(items==now.UnlimitedItems||check.IsChecked!=true&&now.SinglePurchase)return o;
                if(check.IsChecked!=true)throw new ArgumentException("Activa también la compra única: los objetos sin límite son para ella.");
                _wantedTweaks=_wantedTweaks with{UnlimitedItems=items};return o with{PersistentItems=true};
            });
        },Tag:ThreeDS.Progressive.Mechanic.Code),()=>_project.CodeTweaks.SinglePurchase,_=>_project.SetCodeTweaks(_wantedTweaks)?"Aplicado. Se incluye al exportar el mod.":"No hay cambios que aplicar.");
    }
    private SwitchCodeTweaks _wantedTweaks=new();
    /// <summary>The type chart is a patch of the program, not of the runtime: it has its own button and does not need the preview.</summary>
    private void TypeChartCard(TileGrid grid)
    {
        const string name="Tabla de tipos",description="Cambia la eficacia entre tipos: inversa, al azar o casilla a casilla.";
        var page=new StackPanel{Margin=new Thickness(12,0,12,0)};var tile=HubCard.Create(name,description,tag:null);
        var row=new WrapPanel();((StackPanel)tile.Child).Children.Add(row);
        var open=new Button{Content="Abrir",Margin=new Thickness(0,0,12,0)};EditorPresentation.StyleAction(open,EditorPresentation.ActionRole.Secondary);AutomationProperties.SetName(open,"Abrir "+name);row.Children.Add(open);
        var state=new TextBlock{VerticalAlignment=VerticalAlignment.Center,FontWeight=FontWeights.SemiBold};state.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");row.Children.Add(state);
        _openTypeChart=()=>{BuildTypeChart(page,name,description);ShowMechanic(name);};open.Click+=(_,_)=>_openTypeChart();
        grid.Children.Add(tile);_mechanics.Add(new(name,description,page,[],state,open));
    }
    /// <summary>A mechanic that changes the files of the game, not the runtime: the same page as in the other games, with its own button.</summary>
    private void PageCard(TileGrid grid,ThreeDS.Progressive.Mechanic mechanic,Func<bool> active,Func<pk3DS.Core.NDS.NdsTweakOptions,string> apply)
    {
        var host=new ContentControl();var tile=HubCard.Create(mechanic.Name,mechanic.Description,tag:mechanic.Tag);
        var row=new WrapPanel();((StackPanel)tile.Child).Children.Add(row);
        var open=new Button{Content="Abrir",Margin=new Thickness(0,0,12,0)};EditorPresentation.StyleAction(open,EditorPresentation.ActionRole.Secondary);AutomationProperties.SetName(open,"Abrir "+mechanic.Name);row.Children.Add(open);
        var state=new TextBlock{VerticalAlignment=VerticalAlignment.Center,FontWeight=FontWeights.SemiBold};state.SetResourceReference(TextBlock.ForegroundProperty,"TextMain");row.Children.Add(state);
        void Build(string? message=null)
        {
            try{host.Content=new MechanicView(mechanic,[],o=>{string done=apply(o);Changed?.Invoke();Build(done);return done;},()=>{ShowMechanic(null);return Task.CompletedTask;},message){Background=System.Windows.Media.Brushes.Transparent};}
            catch(Exception e)when(e is System.IO.IOException or System.IO.InvalidDataException or NotSupportedException){host.Content=MechanicView.Soft(mechanic.Name+" no disponible: "+MechanicView.Problem(e),8);}
        }
        open.Click+=(_,_)=>{Build();ShowMechanic(mechanic.Name);};
        grid.Children.Add(tile);_mechanics.Add(new(mechanic.Name,mechanic.Description,host,[],state,open,active));
    }
    private Action? _openTypeChart;
    internal TypeChartChoices? TypeChartPage{get;private set;}
    internal string ApplyTypeChart()
    {
        if(TypeChartPage is not {} choices)throw new InvalidOperationException("Abre primero la tabla de tipos.");
        if(choices.Mode==pk3DS.Core.NDS.NdsTypeChartMode.Keep&&choices.Cells is null)return "Elige una tabla nueva o cambia alguna casilla.";
        _project.ChangeTypeChart(new(){Mode=choices.Mode,Immunities=choices.KeepImmunities,Cells=choices.Cells,Seed=SwitchSeed.New32()});Changed?.Invoke();
        return _project.TypeChartHistory[^1].Changes.Count+" relaciones cambiadas. Se incluyen al exportar el mod, en su carpeta del ejecutable.";
    }
    private void BuildTypeChart(StackPanel page,string name,string description,string? message=null)
    {
        page.Children.Clear();TypeChartPage=null;
        var back=new Button{Content="← Mecánicas",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(-14,0,0,8)};EditorPresentation.StyleAction(back,EditorPresentation.ActionRole.Tertiary);AutomationProperties.SetName(back,"Volver a Mecánicas");back.Click+=(_,_)=>ShowMechanic(null);page.Children.Add(back);
        page.Children.Add(new TextBlock{Text=name,FontSize=20,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap});page.Children.Add(MechanicView.Soft(description,6));
        var inside=new StackPanel();var panel=new Border{Child=inside,Margin=new Thickness(0,14,0,0)};panel.SetResourceReference(StyleProperty,"EditorPanel");page.Children.Add(panel);
        try{inside.Children.Add(TypeChartPage=new(_project.TypeChart(),SwordShieldProject.TypeChartNames));}
        catch(Exception e)when(e is System.IO.IOException or System.IO.InvalidDataException or NotSupportedException){inside.Children.Add(MechanicView.Soft("Tabla de tipos no disponible: "+MechanicView.Problem(e),0));return;}
        var status=MechanicView.Soft(message??"",8);AutomationProperties.SetLiveSetting(status,AutomationLiveSetting.Polite);
        var apply=new Button{Content="Aplicar tabla de tipos",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,12,0,0)};EditorPresentation.StyleAction(apply,EditorPresentation.ActionRole.Primary);inside.Children.Add(apply);inside.Children.Add(status);
        apply.Click+=(_,_)=>{try{string done=ApplyTypeChart();if(TypeChartPage!.Mode==pk3DS.Core.NDS.NdsTypeChartMode.Keep&&TypeChartPage.Cells is null)status.Text=done;else BuildTypeChart(page,name,description,done);}catch(Exception e){Error(e);}};
    }
    /// <summary>The page of a mechanic, or the cards.</summary>
    internal void ShowMechanic(string? name)
    {
        foreach(var m in _mechanics)m.State.Text=(m.Active is {} active?Active(active):m.Boxes.Any(b=>b.IsChecked==true)||m.Boxes.Length==0&&_project.TypeChartChanged)?"Activada":"";
        static bool Active(Func<bool> f){try{return f();}catch(Exception e)when(e is System.IO.IOException or System.IO.InvalidDataException or NotSupportedException){return false;}}
        _mechanicsPage.Children.Clear();_mechanicsPage.Children.Add(name is null?_mechanicsHub!:_mechanics.First(m=>m.Name==name).Page);
        (_mechanicsPage.Parent as ScrollViewer)?.ScrollToTop();
    }
    private StackPanel Tab(string title){var p=new StackPanel{Margin=new Thickness(12)};_tabs.Items.Add(new TabItem{Header=title,Content=new ScrollViewer{Content=p,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled}});return p;}
    private void Field(StackPanel p,string label,System.Windows.Controls.Control c,string name){var l=new Label{Content=label,Target=c};AutomationProperties.SetLabeledBy(c,l);p.Children.Add(l);p.Children.Add(c);c.Margin=new Thickness(0,0,0,8);RegisterName(name,c);if(c is TextBox t&&!t.IsReadOnly)t.TextChanged+=(_,_)=>Invalidate();if(c is ComboBox combo)combo.SelectionChanged+=(_,_)=>Invalidate();}
    private void Check(StackPanel p,CheckBox c,string name){p.Children.Add(c);RegisterName(name,c);AutomationProperties.SetName(c,c.Content?.ToString()??name);c.Checked+=(_,_)=>Invalidate();c.Unchecked+=(_,_)=>Invalidate();}
    private void Action(StackPanel p,string label,Action action){var b=new Button{Content=label,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,5,0,8)};EditorPresentation.StyleAction(b,EditorPresentation.ActionRole.Secondary);b.Click+=(_,_)=>{try{action();}catch(Exception e){Error(e);}};p.Children.Add(b);}
    private void Error(Exception e)=>StudioDialog.Error(DialogOwner,"Runtime PokeFeur",e.Message);
    private void Invalidate(){_pending=null;_details.Text="Opciones modificadas. Genera una nueva vista previa.";Refresh();}
    private void Refresh(){_tabs.IsEnabled=!_busy;_prepare.IsEnabled=_close.IsEnabled=!_busy;_apply.IsEnabled=!_busy&&_pending is not null;_install.IsEnabled=_remove.IsEnabled=!_busy&&_project.PokeFeurEnabled;}
    internal void SetPackage(PokeFeurPackage package){_package=package;_packagePath.Text=package.Folder;Invalidate();_status.Text="Runtime integrado verificado · "+PokeFeurPackage.Commit[..12];}
    internal void SetOptions(PokeFeurOptions o)
    {
        o.ValidateFeatureAvailability();
        _seed.Text=o.Seed.ToString(CultureInfo.InvariantCulture);_random.IsChecked=o.Randomizer;_visible.SelectedIndex=(int)o.Visible;_battle.SelectedIndex=(int)o.Battle;_visiblePool.Text=string.Join(",",o.VisiblePool);_battlePool.Text=string.Join(",",o.BattlePool);_caps.IsChecked=o.Caps;_capMode.SelectedIndex=(int)o.CapMode;_autoCaps.IsChecked=o.CapsFromTrainers;for(int i=0;i<9&&i<o.StoryCaps.Count;i++)_rows[i].Level=o.StoryCaps[i].ToString(CultureInfo.InvariantCulture);_capGrid.Items.Refresh();_exp.IsChecked=o.ExpRuntime;_multiplier.Text=o.ExpMultiplier.ToString(CultureInfo.InvariantCulture);_share.IsChecked=o.ExpShare;_shiny.Text=o.ShinyBoost.ToString(CultureInfo.InvariantCulture);_spawns.Text=o.GlimwoodSpawns.ToString(CultureInfo.InvariantCulture);_fully.IsChecked=o.FullyUncap;_chain.IsChecked=o.KeepFishingChain;foreach(var pair in _features)pair.Value.IsChecked=o.Features.Contains(pair.Key);Invalidate();
    }
    internal PokeFeurOptions Options()
    {
        _capGrid.CommitEdit(DataGridEditingUnit.Cell,true);_capGrid.CommitEdit(DataGridEditingUnit.Row,true);
        int Number(string s,string label){if(!int.TryParse(s,NumberStyles.Integer,CultureInfo.InvariantCulture,out int value))throw new ArgumentException("Valor inválido: "+label);return value;}
        int[] Pool(string s)=>s.Split(new[]{',',';',' ','\n','\r','\t'},StringSplitOptions.RemoveEmptyEntries).Select(v=>Number(v,"ID de especie")).ToArray();
        if(!ulong.TryParse(_seed.Text,NumberStyles.None,CultureInfo.InvariantCulture,out ulong seed))throw new ArgumentException("Semilla inválida.");if(!double.TryParse(_multiplier.Text.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out double multiplier))throw new ArgumentException("Multiplicador inválido.");
        return new(){Seed=seed,Randomizer=_random.IsChecked==true,Visible=(PokeFeurVisibleMode)_visible.SelectedIndex,Battle=(PokeFeurBattleMode)_battle.SelectedIndex,VisiblePool=Pool(_visiblePool.Text),BattlePool=Pool(_battlePool.Text),Caps=_caps.IsChecked==true,CapMode=(PokeFeurCapMode)_capMode.SelectedIndex,CapsFromTrainers=_autoCaps.IsChecked==true,StoryCaps=_rows.Select(r=>Number(r.Level,"level cap")).ToArray(),ExpRuntime=_exp.IsChecked==true,ExpMultiplier=multiplier,ExpShare=_share.IsChecked==true,ShinyBoost=Number(_shiny.Text,"shiny"),GlimwoodSpawns=Number(_spawns.Text,"spawns"),FullyUncap=_fully.IsChecked==true,KeepFishingChain=_chain.IsChecked==true,Features=_features.Where(p=>p.Value.IsChecked==true).Select(p=>p.Key).ToArray()};
    }
    internal async Task PreviewAsync()
    {
        if(_busy)return;
        try{var options=Options();if(_project.PokeFeurCurrent?.Seed==options.Seed){_seed.Text=SwitchSeed.New64().ToString(CultureInfo.InvariantCulture);options=Options();}_pending=null;_busy=true;Refresh();_status.Text="Verificando origen, opciones y recursos…";var package=_package;_pending=await Task.Run(()=>_project.PreviewPokeFeur(package,options));
            if(_pending.Caps.Count>0){for(int i=0;i<9;i++)_rows[i].Level=_pending.Caps[i].Level.ToString(CultureInfo.InvariantCulture);_capGrid.Items.Refresh();}
            _details.Text=(_pending.Options.Enabled?"Se añadirá el runtime externo al mod. No se sustituye el main del juego.\n":"No se activará el runtime. Se retirará su configuración de la sesión si existe.\n")+"\nRecursos:\n"+string.Join("\n",_pending.Hashes.Select(p=>p.Key+" · "+p.Value))+"\n\n"+_pending.Options.Config();_tabs.SelectedIndex=4;_status.Text="Vista previa preparada. Añadir al mod registra las opciones; instalar en SD es una acción separada.";}
        catch(Exception e){_pending=null;Error(e);}finally{_busy=false;Refresh();}
    }
    private void Apply(){if(_pending is null||_busy)return;try{_project.ApplyPokeFeur(_pending);Changed?.Invoke();_pending=null;_status.Text="Runtime añadido a la sesión. "+_project.RuntimeSdStatus(SwordShieldProject.DefaultRyujinxSd);Refresh();}catch(Exception e){_pending=null;Refresh();Error(e);}}
    private async Task DeriveCapsAsync(){if(_busy)return;try{_busy=true;Refresh();var rows=await Task.Run(()=>_project.PokeFeurTrainerCaps());for(int i=0;i<9;i++)_rows[i].Level=rows[i].Level.ToString(CultureInfo.InvariantCulture);_capGrid.Items.Refresh();Invalidate();_status.Text=string.Join(" · ",rows.Select(r=>$"Jefe {r.Trainer}: {r.Level}"));}catch(Exception e){Error(e);}finally{_busy=false;Refresh();}}
    private void LoadRecipe(){var d=new Microsoft.Win32.OpenFileDialog{Filter="Receta runtime (*.json)|*.json"};if(d.ShowDialog(DialogOwner)!=true)return;if(new FileInfo(d.FileName).Length>200000)throw new InvalidDataException("Receta demasiado grande.");var o=PokeFeurOptions.ReadRecipe(File.ReadAllText(d.FileName)).Normalize(_project.PokeFeurPresentPool());SetOptions(o with{Seed=SwitchSeed.New64()});_status.Text="Receta cargada con una nueva semilla aleatoria. No se ha aplicado; genera una vista previa.";}
    private void SaveRecipe(){var options=Options().Normalize(_project.PokeFeurPresentPool());var d=new Microsoft.Win32.SaveFileDialog{Filter="Receta runtime (*.json)|*.json",FileName="runtime-espada.json"};if(d.ShowDialog(DialogOwner)==true)File.WriteAllText(d.FileName,options.RecipeJson());}
    private void InstallSd()
    {
        try{if(Options().Normalize(_project.PokeFeurPresentPool()).RecipeJson()!=_project.PokeFeurCurrent?.RecipeJson())throw new InvalidOperationException("Hay opciones sin añadir al mod. Previsualízalas y añádelas antes de instalar en SD.");using var d=new System.Windows.Forms.FolderBrowserDialog{Description="Selecciona la raíz SD de Ryujinx (sdcard)",ShowNewFolderButton=false,SelectedPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Ryujinx","sdcard")};if(d.ShowDialog()!=System.Windows.Forms.DialogResult.OK)return;var plan=_project.PreviewPokeSd(d.SelectedPath);bool replace=false;if(plan.Backup is not null){replace=StudioDialog.Confirm(DialogOwner,"Configuración SD existente","La configuración actual es distinta. ¿Instalar la de esta sesión conservando una copia de seguridad?",$"Destino: {plan.Destination}\nAnterior: {plan.ExistingHash}\nNueva: {plan.NewHash}\nCopia: {plan.Backup}");if(!replace)return;}_project.InstallPokeSd(plan,replace);_status.Text="Configuración SD verificada: "+plan.Destination+(plan.Backup is not null?" · copia: "+plan.Backup:"");}catch(Exception e){Error(e);}
    }
}
