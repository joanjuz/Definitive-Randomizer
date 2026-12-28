using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using pk3DS.Core.NDS;
using ThreeDS.Progressive.Services.Bdsp;
using ThreeDS.Progressive.Services.Nds;
using Button=System.Windows.Controls.Button;
using CheckBox=System.Windows.Controls.CheckBox;
using ComboBox=System.Windows.Controls.ComboBox;
using HorizontalAlignment=System.Windows.HorizontalAlignment;
using ListBox=System.Windows.Controls.ListBox;
using Panel=System.Windows.Controls.Panel;
using UserControl=System.Windows.Controls.UserControl;
namespace ThreeDS.Progressive;

/// <summary>
/// Brilliant Diamond and Shining Pearl: the sections of the DS games in the shared editors, over a <see cref="BdspSession"/>. Changes stack and are
/// saved after each one, until «Exportar mod…» writes them. The extraction is only read.
/// </summary>
internal sealed class BdspWorkspaceView:UserControl
{
    private const string Both="Diamante Brillante y Perla Reluciente";
    private static readonly (NdsSection Section,string Route)[] Sections=
    [
        (NdsSection.Pokemon,"Pokemon"),(NdsSection.Moves,"Moves"),(NdsSection.Learnsets,"Learnsets"),(NdsSection.Evolutions,"Evolutions"),(NdsSection.MoveLists,"MoveLists"),(NdsSection.Machines,"Machines"),(NdsSection.EggMoves,"EggMoves"),
        (NdsSection.Trainers,"Trainers"),(NdsSection.Encounters,"Encounters"),(NdsSection.Statics,"Statics"),(NdsSection.Starters,"Starters"),(NdsSection.Trades,"Trades"),(NdsSection.FieldItems,"FieldItems"),(NdsSection.Shops,"Shops"),
    ];
    private static string Label(NdsSection section)=>section==NdsSection.MoveLists?"MT":NdsSession.SectionName(section);
    private readonly Window _owner;
    private readonly ContentControl _page=new(){HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
    private readonly Dictionary<string,(string Label,Button Button)> _navigation=new();
    private readonly Dictionary<string,RecordEditorView> _pages=new();
    private readonly TextBlock _status=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4,15,0,0)};
    private JsonObject? _template;
    private bool _busy;
    internal BdspSession? Session{get;}
    internal string StatusText=>_status.Text;
    internal object? PageContent=>_page.Content;
    internal bool Busy=>_busy||_page.Content is NdsProfilesView {Busy:true};
    internal string CurrentRoute{get;private set;}="";
    internal JsonObject? LoadedTemplate=>_template;
    internal event Action? ContextChanged;

    internal BdspWorkspaceView(Window owner,BdspSession? session)
    {
        _owner=owner;Session=session;
        SetResourceReference(BackgroundProperty,"Bg");SetResourceReference(ForegroundProperty,"TextMain");
        var root=new Grid{ClipToBounds=true};root.SetResourceReference(Panel.BackgroundProperty,"Bg");Content=root;
        root.ColumnDefinitions.Add(new(){Width=new GridLength(232)});root.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        var nav=new StackPanel{Margin=new Thickness(12)};root.Children.Add(new ScrollViewer{Content=nav,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        nav.Children.Add(new TextBlock{Text=Both,TextWrapping=TextWrapping.Wrap,FontWeight=FontWeights.SemiBold,Margin=new Thickness(4,8,0,12)});
        void Add(string route,string label)
        {
            var b=new Button{Content=label,HorizontalContentAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,2,0,2),Padding=new Thickness(10,8,10,8)};b.SetResourceReference(StyleProperty,"SidebarButton");b.SetResourceReference(ContentTemplateProperty,"SwitchNavigationContent");
            AutomationProperties.SetName(b,"Sección BDSP · "+label);b.Click+=async(_,_)=>await NavigateAsync(route);_navigation[route]=(label,b);nav.Children.Add(b);
        }
        void Group(string text){var h=new TextBlock{Text=text,Margin=new Thickness(10,18,0,6),FontSize=11,FontWeight=FontWeights.SemiBold};h.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");nav.Children.Add(h);}
        Add("Home","Inicio");Group("EDICIÓN");foreach(var (section,route) in Sections)Add(route,Label(section));
        Group("SISTEMAS");Add("Tweaks","Ajustes del juego");Add("Profiles","Perfiles");Add("Template","Global Template y Batch");Add("History","Historial de cambios");
        _status.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");AutomationProperties.SetName(_status,"Estado");AutomationProperties.SetLiveSetting(_status,AutomationLiveSetting.Polite);nav.Children.Add(_status);
        Grid.SetColumn(_page,1);root.Children.Add(_page);Show("Home",HomePage());UpdateStatus();
        if(session is {SaveNote.Length:>0})_status.Text=session.SaveNote;
    }

    internal IReadOnlyList<PaletteEntry> PaletteEntries(string location)=>[.._navigation.Select(p=>new PaletteEntry(p.Value.Label,location,"Sección de "+location+".",p.Key,()=>_=NavigateAsync(p.Key)))];
    /// <summary>The shared editors ask before losing what is typed and not saved.</summary>
    internal bool CanLeave()=>!Busy&&_page.Content switch{RecordEditorView record=>record.PrepareToLeave(),LevelUpView levelUp=>levelUp.ConfirmLeave(),_=>true};
    private void Changed(){UpdateStatus();ContextChanged?.Invoke();}
    /// <summary>Everything changed at once (a template, a profile, undo): the pages are made again when they are opened.</summary>
    private void Replaced(){_pages.Clear();Changed();}
    private void UpdateStatus()
    {
        if(Session is null){_status.Text="Ningún proyecto abierto.";return;}
        int n=Session.History.Count;_status.Text=Session.Game+" · "+(n==0?"sin cambios":n==1?"1 operación":n+" operaciones")+(Session.SaveNote.Length>0?"\n"+Session.SaveNote:"");
    }
    private void Show(string route,FrameworkElement content)
    {
        _page.Content=content;CurrentRoute=route;
        foreach(var (key,(_,b)) in _navigation){b.FontWeight=key==route?FontWeights.Bold:FontWeights.Normal;if(key==route)b.SetResourceReference(BackgroundProperty,"Selected");else b.ClearValue(BackgroundProperty);}
    }

    internal async Task NavigateAsync(string route)
    {
        if(Busy||route==CurrentRoute&&route is not ("Home" or "History")||!CanLeave())return;
        if(Session is null&&route!="Home"){_status.Text="Abre una extracción de Diamante Brillante o Perla Reluciente para editar.";return;}
        try
        {
            FrameworkElement content;
            switch(route)
            {
                case "Tweaks":content=TweaksPage();break;
                case "Template":content=TemplatePage();break;
                case "Profiles":content=new NdsProfilesView(Session!,Replaced);break;
                case "History":content=HistoryPage();break;
                case "MoveLists":{var view=new NdsMachineTutorView(Session!);view.Changed+=Changed;content=view;break;}
                case "Learnsets":{var source=new NdsLevelUpSource(Session!);source.Changed+=Changed;content=new LevelUpView(source);break;}
                default:
                    if(Sections.FirstOrDefault(s=>s.Route==route).Route is null){route="Home";content=HomePage();break;}
                    if(_pages.TryGetValue(route,out var cached)){cached.RefreshSession();content=cached;break;}
                    var section=Sections.First(s=>s.Route==route).Section;var session=Session!;SetBusy(true,"Cargando "+Label(section).ToLowerInvariant()+"…");
                    try{var editor=await Task.Run(()=>new NdsRecordEditor(session,section));editor.Changed+=Changed;content=_pages[route]=new RecordEditorView(editor);}
                    finally{SetBusy(false,null);}
                    break;
            }
            Show(route,content);UpdateStatus();ContextChanged?.Invoke();
        }
        catch(Exception e) when(e is IOException or InvalidDataException or InvalidOperationException or ArgumentException){Fail("No se pudo abrir la sección: ",e);}
    }

    // ---- pages ------------------------------------------------------------------------------------------------------------------
    private FrameworkElement HomePage()
    {
        var panel=new StackPanel{Margin=new Thickness(24),MaxWidth=860,HorizontalAlignment=HorizontalAlignment.Left};
        panel.Children.Add(new TextBlock{Text=Session?.Game??Both,FontSize=23,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,10)});
        panel.Children.Add(Soft("Cada sección se edita a mano o se randomiza con vista previa. Los cambios se acumulan y se guardan solos; «Exportar mod…» los escribe en una carpeta nueva. Tu extracción solo se lee."));
        if(Session is not {} session)return Scroll(panel);
        panel.Children.Add(Soft(session.Files.Root+"\nVersión 1.3.0 · archivos originales comprobados.",8));
        Card(panel,"Exportar el mod",p=>
        {
            p.Children.Add(new TextBlock{Text="Dónde lo vas a usar",Margin=new Thickness(0,10,0,0)});
            var target=new ComboBox{ItemsSource=new[]{"Ryujinx (carpeta del mod)","Consola con Atmosphère (tarjeta SD)"},SelectedIndex=session.Console?1:0,HorizontalAlignment=HorizontalAlignment.Left,MinWidth=320,Margin=new Thickness(0,4,0,0)};
            AutomationProperties.SetName(target,"Dónde lo vas a usar");target.SelectionChanged+=(_,_)=>session.Console=target.SelectedIndex==1;p.Children.Add(target);
            var row=new WrapPanel{Margin=new Thickness(0,14,0,0)};p.Children.Add(row);
            Act(row,"Exportar mod…",()=>_=ExportAsync(),EditorPresentation.ActionRole.Primary).IsEnabled=session.HasChanges;
            Act(row,"Deshacer la última operación",Undo).IsEnabled=session.History.Count>0;
            Act(row,"Descartar todos los cambios…",Discard,EditorPresentation.ActionRole.Tertiary).IsEnabled=session.History.Count>0;
        },"La carpeta incluye la lista de cambios y una receta que repite el mismo mod.");
        Card(panel,"Lo que no cambia en estos juegos",p=>
        {
            p.Children.Add(Soft("• En los combates fijos, el mapa muestra el modelo original; el combate y el grito son los del Pokémon nuevo.",6));
            p.Children.Add(Soft("• Mesprit y Cresselia, que huyen por la región, se cambian en «Estáticos y regalos». Donde despiertan se ve el modelo original; empieza una partida nueva para no mezclar los de antes.",6));
        });
        return Scroll(panel);
    }

    private FrameworkElement TweaksPage()
    {
        // The settings scroll; the button that applies them and its result are always in view.
        var page=new DockPanel();var footer=new StackPanel{Margin=new Thickness(24,12,24,12)};var bar=new Border{Child=footer,BorderThickness=new Thickness(0,1,0,0)};
        bar.SetResourceReference(Border.BorderBrushProperty,"Stroke");DockPanel.SetDock(bar,Dock.Bottom);page.Children.Add(bar);
        var panel=new StackPanel{Margin=new Thickness(24),MaxWidth=860,HorizontalAlignment=HorizontalAlignment.Left};page.Children.Add(Scroll(panel));
        panel.Children.Add(new TextBlock{Text="Ajustes del juego",FontSize=23,FontWeight=FontWeights.SemiBold});
        panel.Children.Add(Soft("Marca los que quieras y pulsa «Aplicar ajustes»; se pueden deshacer desde Inicio. Muchos modifican el programa del juego: al instalar el mod, copia siempre juntas sus carpetas exefs y romfs.",6));
        StackPanel inside=panel;void Section(string title,Action fill)=>Card(panel,title,p=>{inside=p;fill();});
        CheckBox Box(string text,string? help=null)
        {
            var box=new CheckBox{Content=text,Margin=new Thickness(0,10,0,0)};AutomationProperties.SetName(box,text);inside.Children.Add(box);
            if(help is not null)Help(help);return box;
        }
        void Help(string text){var t=Soft(text,3);t.FontSize=12;t.Margin=new Thickness(24,3,0,2);inside.Children.Add(t);}
        CheckBox catching=null!,eggs=null!,effort=null!,prices=null!,candy=null!,trades=null!,items=null!,repel=null!,candies=null!,remember=null!,rename=null!,caps=null!;
        int[] rolls=[0,2,4,8,16,32,64,128];
        var shiny=new ComboBox{MinWidth=220,ItemsSource=rolls.Select(r=>r==0?"Sin cambios (1 entre 4096)":$"1 entre {pk3DS.Core.BDSP.BdspExtras.OddsOf(r)}").ToArray(),SelectedIndex=0};AutomationProperties.SetName(shiny,"Probabilidad de shiny");
        System.Windows.Controls.TextBox[] boxes=[];
        Section("Dificultad y economía",()=>
        {
            catching=Box("Captura más fácil","Todas las especies tienen el ratio de captura más alto (255).");
            eggs=Box("Eclosión rápida","Los huevos se abren tras un solo ciclo de pasos.");
            effort=Box("Sin puntos de esfuerzo al ganar combates");
            prices=Box("Precios equilibrados de objetos");
            candy=Box("Caramelo Raro barato en las tiendas (10 ₽)");
        });
        Section("Objetos",()=>
        {
            items=Box("Objetos persistentes","Las bayas, la Banda Focus y los demás objetos que se gastan, se lanzan o te quitan vuelven al terminar el combate, contra entrenadores y contra salvajes. Lo que robes o cambies a un Pokémon salvaje te lo quedas. No afecta a la Torre Batalla ni a los combates en línea.");
            repel=Box("Repelente Infinito","Objeto nuevo, a la venta en todas las tiendas Pokémon por 10 ₽. Se enciende al usarlo y se apaga al volver a usarlo, y no se gasta. No se puede vender ni equipar. Los demás repelentes no cambian.");
            candies=Box("Caramelo Infinito","Objeto nuevo, a la venta en todas las tiendas Pokémon por 10 ₽. Sube un nivel y no se gasta. No se puede vender ni equipar, y respeta los topes de nivel. El Caramelo Raro no cambia.");
        });
        Section("Equipo e intercambios",()=>
        {
            remember=Box("Recordar movimientos desde el menú del equipo","Opción gratuita al elegir un Pokémon del equipo. Solo aparece si tiene algún movimiento que recordar.");
            rename=Box("Cambiar el mote desde el menú del equipo","Si dejas el mote vacío, el Pokémon recupera el nombre de su especie.");
            trades=Box("Intercambios: aceptar cualquier Pokémon","Los personajes aceptan cualquier Pokémon que no sea un huevo, aunque el diálogo siga nombrando el que pedían.");
        });
        Section("Tope de nivel",()=>
        {
            caps=Box("Limitar el nivel de tus Pokémon según las medallas","Cada número es el nivel máximo hasta vencer a ese líder; el último, hasta ganar la Liga. Al llegar al tope, el Pokémon deja de ganar experiencia y los caramelos no le suben de nivel. Después de la Liga no hay tope.");
            var levels=new WrapPanel{Margin=new Thickness(24,8,0,0)};inside.Children.Add(levels);
            boxes=new[]{"Roco","Gardenia","Brega","Mananti","Fantina","Acerón","Inverna","Lectro","Liga"}.Select(name=>
            {
                var cell=new StackPanel{Margin=new Thickness(0,0,10,6)};var box=new System.Windows.Controls.TextBox{Width=64,MaxLength=3};AutomationProperties.SetName(box,"Tope de nivel hasta vencer: "+name);
                cell.Children.Add(new TextBlock{Text=name,FontSize=12,Margin=new Thickness(0,0,0,3)});cell.Children.Add(box);levels.Children.Add(cell);return box;
            }).ToArray();
            Help("Los niveles iniciales son los actuales de los líderes: si vas a cambiar los entrenadores, hazlo antes.");
        });
        var own=Session!.Data.Extras.LevelCaps;var values=own.Length>0?own.Split(','):Session.Data.LeaderLevels().Select(l=>l.ToString()).ToArray();for(int i=0;i<boxes.Length;i++)boxes[i].Text=values[i];
        void Enable(){foreach(var b in boxes)b.IsEnabled=caps.IsChecked==true;}caps.Checked+=(_,_)=>Enable();caps.Unchecked+=(_,_)=>Enable();Enable();
        Section("Probabilidad de shiny",()=>
        {
            shiny.HorizontalAlignment=HorizontalAlignment.Left;shiny.Margin=new Thickness(0,10,0,0);inside.Children.Add(shiny);
            var help=Soft("Vale para salvajes, Subsuelo, regalos y huevos, y también para los Pokémon de los entrenadores. El Amuleto Iris y el Poké Radar siguen sumando.",6);help.FontSize=12;inside.Children.Add(help);
        });
        var small=new List<(pk3DS.Core.BDSP.BdspChange Key,CheckBox Box)>();
        foreach(var group in pk3DS.Core.BDSP.BdspSmallChange.All.GroupBy(c=>c.Group))
            Section(group.Key,()=>{foreach(var change in group)small.Add((change.Key,Box(change.Title,change.Help)));});
        BdspDiggingPicker? digging=null;
        if(Session.Data.HasDigging)Section("Excavación del Subsuelo",()=>inside.Children.Add(digging=new BdspDiggingPicker(Session.Data)));
        var row=new WrapPanel();footer.Children.Add(row);var result=new TextBlock{TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(4,0,0,8)};AutomationProperties.SetLiveSetting(result,AutomationLiveSetting.Polite);
        Act(row,"Aplicar ajustes",()=>
        {
            var options=new NdsTweakOptions{GuaranteedCatch=catching.IsChecked==true,FastEggHatching=eggs.IsChecked==true,NoEvYields=effort.IsChecked==true,BalancedPrices=prices.IsChecked==true,CheapRareCandy=candy.IsChecked==true,TradeAnyPokemon=trades.IsChecked==true,PersistentItems=items.IsChecked==true,
                EndlessRepel=repel.IsChecked==true,EndlessCandy=candies.IsChecked==true,RememberMoves=remember.IsChecked==true,RenameInMenu=rename.IsChecked==true,SwitchChanges=small.Where(c=>c.Box.IsChecked==true).Aggregate(pk3DS.Core.BDSP.BdspChange.None,(all,c)=>all|c.Key),ShinyRolls=rolls[shiny.SelectedIndex],PlayerLevelCaps=caps.IsChecked==true?string.Join(',',boxes.Select(b=>b.Text.Trim())):null,DiggingBans=digging?.Bans};
            if(options==new NdsTweakOptions()){result.Text="Elige al menos un ajuste.";return;}
            Session!.Apply(Session.PreviewTweaks(options));Changed();result.Text="Ajustes aplicados; se escribirán al exportar.";
        },EditorPresentation.ActionRole.Primary);
        row.Children.Add(result);return page;
    }

    private FrameworkElement TemplatePage()
    {
        var session=Session!;var panel=new StackPanel{Margin=new Thickness(24)};
        panel.Children.Add(new TextBlock{Text="Global Template y Batch",FontSize=23,FontWeight=FontWeights.SemiBold});
        panel.Children.Add(Soft("Un Global Template guarda las operaciones del historial, con sus semillas, para repetirlas. Batch genera varios mods del juego original, cada uno con semillas nuevas.",6));
        var summary=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,10,0,8)};panel.Children.Add(summary);var buttons=new WrapPanel();panel.Children.Add(buttons);
        var result=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,0)};panel.Children.Add(result);
        void ShowTemplate()=>summary.Text=_template is null?"Ningún template cargado.":$"Template de {NdsProfiles.NameOf(_template["Game"]!.GetValue<string>())} · {_template["Operations"]!.AsArray().Count} operaciones:\n"+
            string.Join("\n",_template["Operations"]!.AsArray().Select((o,i)=>$"{i+1}. {o?["Action"]?.GetValue<string>()??(o?["Section"] is {} s?"Edición manual · "+NdsSession.SectionName(Enum.Parse<NdsSection>(s.GetValue<string>())):o?["Kind"]?.GetValue<string>()=="Tweaks"?"Ajustes del juego":"Edición manual · Entrenadores")}"));
        const string filter="Template o receta de Diamante Brillante o Perla Reluciente (*.json)|*.json";
        Act(buttons,"Crear desde historial",()=>{_template=session.CaptureGlobal();ShowTemplate();result.Text=session.History.Count==0?"El historial está vacío: aplica operaciones primero.":"Template creado desde el historial.";});
        Act(buttons,"Cargar template…",()=>{var picker=new Microsoft.Win32.OpenFileDialog{Filter=filter};if(picker.ShowDialog(_owner)!=true)return;LoadTemplate(picker.FileName);ShowTemplate();result.Text="Template cargado.";});
        Act(buttons,"Guardar template…",()=>{if(_template is null)throw new InvalidOperationException("Crea o carga un template.");var picker=new Microsoft.Win32.SaveFileDialog{Filter=filter,FileName="global-bdsp.json"};if(picker.ShowDialog(_owner)!=true)return;BdspSession.WriteGlobal(picker.FileName,_template);result.Text="Template guardado.";});
        Act(buttons,"Aplicar a este proyecto",()=>
        {
            if(_template is null)throw new InvalidOperationException("Crea o carga un template.");
            int count=session.ApplyGlobal(_template,newSeeds:false);Replaced();result.Text=$"{count} operaciones aplicadas con sus semillas; se escribirán al exportar.";
        },EditorPresentation.ActionRole.Primary);
        panel.Children.Add(new TextBlock{Text="Batch",FontSize=17,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,16,0,6)});
        panel.Children.Add(new NdsBatchPanel(session,()=>_template,async(title,work)=>
        {
            using var interaction=UiProgress.BlockInteraction();SetBusy(true,title);UiProgress.Begin(session.Game+" · Batch…");
            try{var progress=new Progress<string>(s=>_status.Text=s);return await Task.Run(()=>work(progress));}
            finally{UiProgress.End();SetBusy(false,null);UpdateStatus();}
        }));
        ShowTemplate();return Scroll(panel);
    }
    /// <summary>A template holds the operations of one of the two games; the other has the same places, so it takes them too.</summary>
    internal void LoadTemplate(string path){var read=BdspSession.ReadGlobal(path);string game=read["Game"]?.GetValue<string>()??"";if(game is not ("BD" or "SP"))throw new InvalidDataException("El template no es de "+Both+".");read["Game"]=Session!.GameCode;_template=read;}

    private FrameworkElement HistoryPage()
    {
        var session=Session!;var panel=new DockPanel{Margin=new Thickness(24)};void Top(UIElement e){DockPanel.SetDock(e,Dock.Top);panel.Children.Add(e);}
        Top(new TextBlock{Text="Historial de cambios",FontSize=23,FontWeight=FontWeights.SemiBold});Top(Soft("Operaciones aplicadas, en orden. Se guardan solas y se escriben al exportar.",6));
        var row=new WrapPanel{Margin=new Thickness(0,10,0,0)};Top(row);Act(row,"Deshacer la última operación",Undo).IsEnabled=session.History.Count>0;Act(row,"Descartar todos los cambios…",Discard,EditorPresentation.ActionRole.Tertiary).IsEnabled=session.History.Count>0;
        var list=new ListBox{MinHeight=160,Margin=new Thickness(0,8,0,0)};AutomationProperties.SetName(list,"Cambios");
        list.ItemsSource=session.History.SelectMany(o=>new[]{$"== {o.Action}{(o.Seed is {} seed?" · semilla "+seed:"")} · {o.Changes.Count} cambios"}.Concat(o.Changes.Take(200).Select(session.Describe)).Concat(o.Changes.Count>200?[$"… y {o.Changes.Count-200} más: están todos en cambios.txt al exportar."]:[])).ToArray();
        panel.Children.Add(list);return panel;
    }

    // ---- actions ----------------------------------------------------------------------------------------------------------------
    internal void Undo()
    {
        if(Busy||Session is not {} session||!CanLeave())return;
        string? last=session.History.LastOrDefault()?.Action;if(!session.Undo())return;
        Replaced();Show(CurrentRoute=="History"?"History":"Home",CurrentRoute=="History"?HistoryPage():HomePage());_status.Text="Deshecho: "+last+".";
    }
    private void Discard()
    {
        if(Busy||Session is not {} session||session.History.Count==0)return;
        if(!StudioDialog.AutomatedChecks&&!StudioDialog.Confirm(_owner,session.Game,"¿Descartar todos los cambios de este proyecto? No se puede deshacer."))return;
        session.Reset();Replaced();Show("Home",HomePage());
    }
    private void Fail(string what,Exception ex){_status.Text=what+ex.Message;if(!StudioDialog.AutomatedChecks)StudioDialog.Error(_owner,Session?.Game??Both,what+ex.Message);}
    private void SetBusy(bool busy,string? status){_busy=busy;foreach(var (_,b) in _navigation.Values)b.IsEnabled=!busy;if(status is not null)_status.Text=status;}

    internal async Task ExportAsync()
    {
        if(Busy||Session is not {} session||!CanLeave())return;
        if(!session.HasChanges){_status.Text="No hay cambios que exportar.";return;}
        var picker=new Microsoft.Win32.OpenFolderDialog{Title="Elige dónde crear la carpeta del mod"};if(picker.ShowDialog(_owner)!=true)return;
        string name="Randomizer-"+session.GameCode,folder=Path.Combine(picker.FolderName,name);for(int i=2;Directory.Exists(folder);i++)folder=Path.Combine(picker.FolderName,name+"-"+i);
        await ExportToAsync(folder);
    }
    internal async Task<bool> ExportToAsync(string folder)
    {
        if(Busy||Session is not {} session)return false;
        using var interaction=UiProgress.BlockInteraction();SetBusy(true,"Escribiendo el mod…");UiProgress.Begin(session.Game+" · escribiendo el mod…");
        try
        {
            int files=await Task.Run(()=>session.Export(folder,session.Console));_status.Text=$"Mod creado: {files} archivos del juego.\n{folder}";
            if(!StudioDialog.AutomatedChecks)StudioDialog.Notice(_owner,session.Game,"Mod creado.",folder);
            return true;
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or UnauthorizedAccessException){Fail("No se pudo escribir el mod: ",ex);return false;}
        finally{UiProgress.End();SetBusy(false,null);}
    }

    // ---- small pieces -----------------------------------------------------------------------------------------------------------
    private Button Act(Panel parent,string text,Action run,EditorPresentation.ActionRole role=EditorPresentation.ActionRole.Secondary)
    {
        var b=new Button{Content=text,Margin=new Thickness(0,0,8,8)};EditorPresentation.StyleAction(b,role);AutomationProperties.SetName(b,text);parent.Children.Add(b);
        b.Click+=(_,_)=>{try{run();}catch(Exception ex) when(ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or UnauthorizedAccessException or System.Text.Json.JsonException){Fail("",ex);}};return b;
    }
    private static TextBlock Soft(string text,double top=0){var t=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,top,0,0)};t.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");return t;}
    private static ScrollViewer Scroll(FrameworkElement content)=>new(){Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
    private static void Card(StackPanel panel,string title,Action<StackPanel> fill,string? note=null)
    {
        var inside=new StackPanel();var heading=new TextBlock{Text=title};heading.SetResourceReference(StyleProperty,"SectionHeading");inside.Children.Add(heading);fill(inside);
        if(note is not null){var t=Soft(note,12);t.FontSize=12;inside.Children.Add(t);}
        var card=new Border{Child=inside,Margin=new Thickness(0,14,0,0)};card.SetResourceReference(StyleProperty,"EditorPanel");panel.Children.Add(card);
    }
}
