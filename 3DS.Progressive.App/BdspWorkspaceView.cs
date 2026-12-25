using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using pk3DS.Core.BDSP;
using ThreeDS.Progressive.Services;
using Button=System.Windows.Controls.Button;
using CheckBox=System.Windows.Controls.CheckBox;
using ComboBox=System.Windows.Controls.ComboBox;
using HorizontalAlignment=System.Windows.HorizontalAlignment;
using Orientation=System.Windows.Controls.Orientation;
using TextBox=System.Windows.Controls.TextBox;
using UserControl=System.Windows.Controls.UserControl;
namespace ThreeDS.Progressive;

/// <summary>Brilliant Diamond and Shining Pearl: options by section and one action that writes a new mod. The extraction is only read.</summary>
internal sealed class BdspWorkspaceView:UserControl
{
    private readonly Window _owner;
    private readonly IReadOnlyList<string> _species;
    private readonly ContentControl _page=new(){HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
    private readonly Dictionary<string,(string Label,Button Button)> _navigation=new();
    private readonly TextBlock _status=new(){TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4,15,0,0)};
    private readonly TextBox _seed=new(){MinWidth=220};
    private bool _atmosphere;
    internal BdspProject? Project{get;}
    internal BdspOptions Options{get;private set;}=new();
    internal string SeedText{get=>_seed.Text;set=>_seed.Text=value;}
    internal string StatusText=>_status.Text;
    internal bool Busy{get;private set;}
    internal string CurrentRoute{get;private set;}="";

    private static readonly (string Value,string Text)[] Pick=[("Keep","Sin cambios"),("Similar","Aleatorio con fuerza parecida"),("Random","Aleatorio")];

    internal BdspWorkspaceView(Window owner,BdspProject? project,IReadOnlyList<string> species)
    {
        _owner=owner;Project=project;_species=species;NewSeed();
        SetResourceReference(BackgroundProperty,"Bg");SetResourceReference(ForegroundProperty,"TextMain");
        var root=new Grid{ClipToBounds=true};root.SetResourceReference(System.Windows.Controls.Panel.BackgroundProperty,"Bg");Content=root;
        root.ColumnDefinitions.Add(new(){Width=new GridLength(232)});root.ColumnDefinitions.Add(new(){Width=new GridLength(1,GridUnitType.Star)});
        var nav=new StackPanel{Margin=new Thickness(12)};root.Children.Add(new ScrollViewer{Content=nav,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        nav.Children.Add(new TextBlock{Text="Diamante Brillante y Perla Reluciente",TextWrapping=TextWrapping.Wrap,FontWeight=FontWeights.SemiBold,Margin=new Thickness(4,8,0,12)});
        void Add(string route,string label)
        {
            var b=new Button{Content=label,HorizontalContentAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,2,0,2),Padding=new Thickness(10,8,10,8)};b.SetResourceReference(StyleProperty,"SidebarButton");b.SetResourceReference(ContentTemplateProperty,"SwitchNavigationContent");
            AutomationProperties.SetName(b,"Sección BDSP · "+label);b.Click+=(_,_)=>Navigate(route);_navigation[route]=(label,b);nav.Children.Add(b);
        }
        void Group(string text){var h=new TextBlock{Text=text,Margin=new Thickness(10,18,0,6),FontSize=11,FontWeight=FontWeights.SemiBold};h.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");nav.Children.Add(h);}
        Add("Home","Inicio");Group("RANDOMIZAR");Add("Encounters","Encuentros");Add("Trainers","Entrenadores");Add("Starters","Iniciales, fijos y regalos");Add("Pokemon","Pokémon");Add("Moves","Movimientos y MT");Add("Items","Objetos y tiendas");
        _status.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");AutomationProperties.SetName(_status,"Estado");AutomationProperties.SetLiveSetting(_status,AutomationLiveSetting.Polite);nav.Children.Add(_status);
        AutomationProperties.SetName(_seed,"Semilla");
        Grid.SetColumn(_page,1);root.Children.Add(_page);Navigate("Home");
    }

    internal IReadOnlyList<PaletteEntry> PaletteEntries(string location)=>[.._navigation.Select(p=>new PaletteEntry(p.Value.Label,location,"Sección de "+location+".",p.Key,()=>Navigate(p.Key)))];

    internal void Navigate(string route)
    {
        if(Busy)return;
        var panel=new StackPanel{Margin=new Thickness(24),MaxWidth=860,HorizontalAlignment=HorizontalAlignment.Left};
        panel.Children.Add(new TextBlock{Text=route=="Home"?Project?.Game.Name??"Diamante Brillante y Perla Reluciente":_navigation[route].Label,FontSize=23,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,10)});
        switch(route)
        {
            case "Encounters":
                Card(panel,"Pokémon salvajes",p=>{
                    Combo(p,"Hierba, surf, pesca, Poké Radar, miel, Jardín Trofeo y Gran Pantano",nameof(BdspOptions.Wild),[("Keep","Sin cambios"),("ByArea","Por zona: cada especie se cambia por otra en esa zona"),("BySlot","Cada aparición por separado"),("OneToOne","Una por una en todo el juego")]);
                    Check(p,"Elegir especies de fuerza parecida",nameof(BdspOptions.WildSimilar));
                    Check(p,"Subsuelo: randomizar sus guaridas y Pokémon especiales",nameof(BdspOptions.Underground));
                    Number(p,"Nivel de los salvajes (%)",nameof(BdspOptions.WildLevelPercent));
                },"Las Ruinas Sosiego conservan a Unown. Los niveles del Subsuelo no cambian.");
                Generations(panel);break;
            case "Trainers":
                Card(panel,"Equipos",p=>{
                    Combo(p,"Especies de los entrenadores",nameof(BdspOptions.Trainers),Pick);
                    Check(p,"Los líderes y el Alto Mando conservan su tipo",nameof(BdspOptions.KeepLeaderTypes));
                    Check(p,"El rival y tu compañero conservan la línea de su inicial",nameof(BdspOptions.RivalKeepsStarter));
                    Number(p,"Nivel de los entrenadores (%)",nameof(BdspOptions.TrainerLevelPercent));
                    Number(p,"Evolución final desde el nivel (0: desactivado)",nameof(BdspOptions.FullyEvolvedLevel));
                    Check(p,"Todos usan la IA de los líderes de gimnasio",nameof(BdspOptions.BestTrainerAi));
                },"Los Pokémon nuevos llevan los movimientos que aprenden a su nivel y una habilidad de su especie.");
                Generations(panel);break;
            case "Starters":
                Card(panel,"Iniciales",p=>{
                    Check(p,"Randomizar los tres iniciales",nameof(BdspOptions.Starters),()=>Navigate("Starters"));
                    if(Options.Starters){Check(p,"Solo especies con dos evoluciones",nameof(BdspOptions.StartersWithTwoEvolutions));StarterChoice(p);}
                },"El maletín sigue mostrando a Turtwig, Chimchar y Piplup: esa imagen está en el programa del juego. Recibes el Pokémon nuevo del hueco que elijas y el rival usa el suyo.");
                Card(panel,"Combates fijos",p=>{
                    Combo(p,"Legendarios y otros combates fijos",nameof(BdspOptions.Statics),Pick);
                    Check(p,"Un legendario solo se cambia por otro legendario",nameof(BdspOptions.StaticsKeepLegendary));
                },"En el mapa se ve el modelo original; el combate y el grito son los del nuevo. Mesprit y Cresselia, que se mueven por el mapa, no cambian.");
                Card(panel,"Regalos, huevos e intercambios",p=>{Combo(p,"Regalos y huevos",nameof(BdspOptions.Gifts),Pick);Combo(p,"Pokémon que te dan en los intercambios",nameof(BdspOptions.Trades),Pick);});
                Generations(panel);break;
            case "Pokemon":
                Card(panel,"Estadísticas, tipos y habilidades",p=>{
                    Check(p,"Repartir de otra forma las estadísticas base (mismo total)",nameof(BdspOptions.ShuffleStats));
                    Check(p,"Tipos aleatorios",nameof(BdspOptions.Types));
                    Check(p,"Habilidades aleatorias",nameof(BdspOptions.Abilities));
                    Check(p,"Sin Superguarda",nameof(BdspOptions.BanWonderGuard),indent:true);
                    Check(p,"Sin habilidades que impiden huir",nameof(BdspOptions.BanTrapAbilities),indent:true);
                    Check(p,"Sin habilidades negativas (Ausente, Inicio Lento…)",nameof(BdspOptions.BanNegativeAbilities),indent:true);
                },"Las evoluciones siguen a su primera etapa en estadísticas y tipos. Shedinja conserva su habilidad y sus PS.");
                Card(panel,"Captura y crianza",p=>{
                    Check(p,"Objetos aleatorios en los Pokémon salvajes",nameof(BdspOptions.WildHeldItems));
                    Number(p,"Ratio de captura mínimo (0 a 255)",nameof(BdspOptions.MinimumCatchRate));
                    Check(p,"Eclosión rápida",nameof(BdspOptions.FastHatching));
                });
                Card(panel,"Evoluciones",p=>{
                    Check(p,"Evoluciones aleatorias, siempre a una especie más fuerte",nameof(BdspOptions.Evolutions));
                    Check(p,"Evolucionar sin intercambios",nameof(BdspOptions.RemoveTradeEvolutions));
                },"Sin intercambios: por nivel (37, o 40 si necesitaba un objeto); si la especie ya evoluciona de otra forma, con una piedra.");
                break;
            case "Moves":
                Card(panel,"Movimientos que aprenden",p=>{
                    Check(p,"Movimientos por nivel aleatorios",nameof(BdspOptions.LevelUp));
                    Number(p,"Movimientos del mismo tipo que el Pokémon (%)",nameof(BdspOptions.StabPercent));
                    Check(p,"Movimientos huevo aleatorios",nameof(BdspOptions.EggMoves));
                },"El primer movimiento siempre hace daño.");
                Card(panel,"MT",p=>{
                    Check(p,"MT01 a MT92 aleatorias",nameof(BdspOptions.Machines));
                    Combo(p,"Quién puede aprenderlas",nameof(BdspOptions.Compatibility),[("Keep","Sin cambios"),("Random","Aleatorio"),("ByType","Aleatorio según el tipo"),("Full","Todos aprenden todas")]);
                },"MT93 a MT100 son las antiguas MO y no cambian. La descripción de cada MT se actualiza en todos los idiomas.");
                Card(panel,"Datos de los movimientos",p=>{Check(p,"Potencia, precisión y PP aleatorios",nameof(BdspOptions.MovePower));Check(p,"Tipos de los movimientos aleatorios",nameof(BdspOptions.MoveTypes));});
                break;
            case "Items":
                Card(panel,"Objetos del suelo y ocultos",p=>Combo(p,"Objetos",nameof(BdspOptions.FieldItems),[("Keep","Sin cambios"),("Shuffle","Mezclar los que ya hay"),("Random","Aleatorios")]),"Donde había una MT sigue habiendo una MT y no se pierde ninguna. Los objetos clave no cambian.");
                Card(panel,"Tiendas",p=>{Check(p,"Randomizar las tiendas especiales y los mostradores de cada ciudad",nameof(BdspOptions.Shops));Check(p,"Caramelo Raro por 10 en todas las tiendas",nameof(BdspOptions.CheapRareCandy));},"El mostrador normal conserva las Poké Ball y la medicina.");
                break;
            default:route="Home";Home(panel);break;
        }
        _page.Content=new ScrollViewer{Content=panel,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};CurrentRoute=route;
        foreach(var p in _navigation){var b=p.Value.Button;b.FontWeight=p.Key==route?FontWeights.Bold:FontWeights.Normal;if(p.Key==route)b.SetResourceReference(BackgroundProperty,"Selected");else b.ClearValue(BackgroundProperty);}
    }

    private void Home(StackPanel panel)
    {
        Text(panel,"Elige qué cambiar en cada sección y genera un mod nuevo. Tu extracción solo se lee: cada mod parte siempre de los archivos originales.");
        if(Project is not null)Text(panel,Project.Root+"\nVersión 1.3.0 · archivos originales comprobados.");
        Card(panel,"Generar el mod",p=>{
            Caption(p,"Semilla");var row=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,4,0,0)};(_seed.Parent as System.Windows.Controls.Panel)?.Children.Remove(_seed);row.Children.Add(_seed);
            row.Children.Add(Action("Nueva semilla",NewSeed,new Thickness(8,0,0,0)));p.Children.Add(row);
            Caption(p,"Dónde lo vas a usar");var target=new ComboBox{ItemsSource=new[]{"Ryujinx (carpeta del mod)","Consola con Atmosphère (tarjeta SD)"},SelectedIndex=_atmosphere?1:0,HorizontalAlignment=HorizontalAlignment.Left,MinWidth=320,Margin=new Thickness(0,4,0,0)};
            AutomationProperties.SetName(target,"Dónde lo vas a usar");target.SelectionChanged+=(_,_)=>_atmosphere=target.SelectedIndex==1;p.Children.Add(target);
            var make=Action("Generar mod…",()=>_=ExportAsync(),new Thickness(0,14,0,0),EditorPresentation.ActionRole.Primary);make.IsEnabled=Project is not null;p.Children.Add(make);
        },"La carpeta incluye la lista de cambios y una receta con las opciones y la semilla.");
        Card(panel,"Opciones",p=>{
            var row=new StackPanel{Orientation=Orientation.Horizontal};row.Children.Add(Action("Cargar receta…",LoadRecipe,default));row.Children.Add(Action("Restablecer opciones",()=>{Options=new();Navigate("Home");_status.Text="Opciones restablecidas.";},new Thickness(8,0,0,0)));p.Children.Add(row);
        },"Una receta repite el mismo mod. Con otra semilla usa las mismas reglas y da otro resultado.");
    }

    private void StarterChoice(StackPanel panel)
    {
        Caption(panel,"Elegirlos yo (deja los tres en «Aleatorio» para sortearlos)");
        var row=new WrapPanel{Margin=new Thickness(0,4,0,0)};string[] names=["Aleatorio",.._species.Skip(1)];var boxes=new ComboBox[3];string[] old=["Turtwig","Chimchar","Piplup"];
        void Read()=>Options=Options with{CustomStarters=boxes.All(b=>b.SelectedIndex==0)?[]:[..boxes.Select(b=>b.SelectedIndex).Where(i=>i>0)]};
        for(int i=0;i<3;i++)
        {
            var cell=new StackPanel{Margin=new Thickness(0,0,12,6)};cell.Children.Add(new TextBlock{Text="En lugar de "+old[i],FontSize=12});
            boxes[i]=new ComboBox{ItemsSource=names,SelectedIndex=Options.CustomStarters.Count==3?Options.CustomStarters[i]:0,MinWidth=170,IsTextSearchEnabled=true,Margin=new Thickness(0,4,0,0)};AutomationProperties.SetName(boxes[i],"En lugar de "+old[i]);
            cell.Children.Add(boxes[i]);row.Children.Add(cell);
        }
        foreach(var b in boxes)b.SelectionChanged+=(_,_)=>Read();panel.Children.Add(row);
    }

    private void Generations(StackPanel panel)=>Card(panel,"Especies que pueden salir",p=>{
        Check(p,"Generación 1",nameof(BdspOptions.Generation1));Check(p,"Generación 2",nameof(BdspOptions.Generation2));Check(p,"Generación 3",nameof(BdspOptions.Generation3));Check(p,"Generación 4",nameof(BdspOptions.Generation4));Check(p,"Legendarios y singulares",nameof(BdspOptions.AllowLegendaries));
    },"Vale para encuentros, entrenadores, iniciales, regalos, intercambios y evoluciones.");

    // ---- controls bound to one option -------------------------------------------------------------------------------------------
    private void Set(string property,object value)
    {
        // A record copy, so the options that a running generation reads never change under it.
        var copy=Options with{};typeof(BdspOptions).GetProperty(property)!.SetValue(copy,value);Options=copy;
    }
    private object Get(string property)=>typeof(BdspOptions).GetProperty(property)!.GetValue(Options)!;
    private void Check(StackPanel p,string text,string property,Action? after=null,bool indent=false)
    {
        var box=new CheckBox{Content=text,IsChecked=(bool)Get(property),Margin=new Thickness(indent?22:0,8,0,0)};AutomationProperties.SetName(box,text);
        box.Click+=(_,_)=>{Set(property,box.IsChecked==true);after?.Invoke();};p.Children.Add(box);
    }
    private void Combo(StackPanel p,string text,string property,(string Value,string Text)[] choices)
    {
        Caption(p,text);var type=typeof(BdspOptions).GetProperty(property)!.PropertyType;
        var box=new ComboBox{ItemsSource=choices.Select(c=>c.Text).ToArray(),SelectedIndex=Array.FindIndex(choices,c=>c.Value==Get(property).ToString()),HorizontalAlignment=HorizontalAlignment.Left,MinWidth=320,Margin=new Thickness(0,4,0,0)};
        AutomationProperties.SetName(box,text);box.SelectionChanged+=(_,_)=>{if(box.SelectedIndex>=0)Set(property,Enum.Parse(type,choices[box.SelectedIndex].Value));};p.Children.Add(box);
    }
    private void Number(StackPanel p,string text,string property)
    {
        Caption(p,text);var box=new TextBox{Text=Get(property).ToString(),Width=90,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,4,0,0),MaxLength=3};AutomationProperties.SetName(box,text);
        // Out of range is refused when the mod is made; something that is not a number goes back to the last value.
        box.TextChanged+=(_,_)=>{if(int.TryParse(box.Text,out int v))Set(property,v);};box.LostFocus+=(_,_)=>box.Text=Get(property).ToString();p.Children.Add(box);
    }
    private static void Caption(StackPanel p,string text)=>p.Children.Add(new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,10,0,0)});
    private static void Text(StackPanel p,string text){var t=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,12)};t.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");p.Children.Add(t);}
    private static Button Action(string text,Action run,Thickness margin,EditorPresentation.ActionRole role=EditorPresentation.ActionRole.Secondary)
    {
        var b=new Button{Content=text,Margin=margin,HorizontalAlignment=HorizontalAlignment.Left};EditorPresentation.StyleAction(b,role);AutomationProperties.SetName(b,text);b.Click+=(_,_)=>run();return b;
    }
    private static void Card(StackPanel panel,string title,Action<StackPanel> fill,string? note=null)
    {
        var inside=new StackPanel();var heading=new TextBlock{Text=title};heading.SetResourceReference(StyleProperty,"SectionHeading");inside.Children.Add(heading);fill(inside);
        if(note is not null){var t=new TextBlock{Text=note,TextWrapping=TextWrapping.Wrap,FontSize=12,Margin=new Thickness(0,12,0,0)};t.SetResourceReference(TextBlock.ForegroundProperty,"TextSoft");inside.Children.Add(t);}
        var card=new Border{Child=inside,Margin=new Thickness(0,0,0,14)};card.SetResourceReference(StyleProperty,"EditorPanel");panel.Children.Add(card);
    }

    // ---- actions ----------------------------------------------------------------------------------------------------------------
    private void NewSeed()=>_seed.Text=BitConverter.ToUInt32(RandomNumberGenerator.GetBytes(4)).ToString();

    private void LoadRecipe()
    {
        var picker=new Microsoft.Win32.OpenFileDialog{Filter="Receta (*.json)|*.json",Title="Cargar receta"};
        if(picker.ShowDialog(_owner)==true)LoadRecipeFrom(picker.FileName);
    }
    internal bool LoadRecipeFrom(string path)
    {
        try{var recipe=BdspRecipe.Load(File.ReadAllText(path));Options=recipe.Options;_seed.Text=recipe.Seed.ToString();Navigate("Home");_status.Text="Receta cargada.";return true;}
        catch(Exception ex) when(ex is IOException or InvalidDataException or UnauthorizedAccessException){Fail("No se pudo cargar la receta: ",ex);return false;}
    }
    private void Fail(string what,Exception ex){_status.Text=what+ex.Message;if(!StudioDialog.AutomatedChecks)StudioDialog.Error(_owner,"Diamante Brillante y Perla Reluciente",what+ex.Message);}

    internal async Task ExportAsync()
    {
        if(Busy||Project is null)return;
        var picker=new Microsoft.Win32.OpenFolderDialog{Title="Elige dónde crear la carpeta del mod"};
        if(picker.ShowDialog(_owner)!=true)return;
        string name="Randomizer-"+Project.Game.Key+"-"+_seed.Text.Trim(),folder=Path.Combine(picker.FolderName,name);
        for(int i=2;Directory.Exists(folder);i++)folder=Path.Combine(picker.FolderName,name+"-"+i);
        await ExportToAsync(folder);
    }

    internal async Task<bool> ExportToAsync(string folder)
    {
        if(Busy||Project is not {} project)return false;
        if(!ulong.TryParse(_seed.Text.Trim(),out ulong seed)){Fail("",new InvalidDataException("La semilla debe ser un número."));return false;}
        var recipe=new BdspRecipe(BdspRecipe.CurrentFormat,project.Game.Name,seed,Options);bool atmosphere=_atmosphere;
        Busy=true;using var interaction=UiProgress.BlockInteraction();UiProgress.Begin(project.Game.Name+" · generando el mod…");_status.Text="Generando el mod…";
        try
        {
            var result=await Task.Run(()=>
            {
                var made=BdspRandomizer.Generate(project,recipe.Options,seed);
                if(made.Files.Count==0)throw new InvalidDataException("No has elegido ningún cambio.");
                project.Export(folder,made,atmosphere,new Dictionary<string,string>{[BdspRecipe.FileName]=recipe.Save(),["cambios.txt"]=recipe.Report(made),["LEEME.txt"]=BdspRecipe.Instructions(project.Game,atmosphere)});
                return made;
            });
            _status.Text=$"Mod creado: {result.Changes.Count} cambios en {result.Files.Count} archivos.\n{folder}";
            if(!StudioDialog.AutomatedChecks)StudioDialog.Notice(_owner,project.Game.Name,$"Mod creado con {result.Changes.Count} cambios.",folder);
            return true;
        }
        catch(Exception ex) when(ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException){Fail("No se pudo generar el mod: ",ex);return false;}
        finally{UiProgress.End();Busy=false;}
    }
}
