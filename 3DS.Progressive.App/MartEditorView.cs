using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using ThreeDS.Progressive.Models;
using ThreeDS.Progressive.Services;
using Brush = System.Windows.Media.Brush;
using Button = System.Windows.Controls.Button;
using MenuItem = System.Windows.Controls.MenuItem;
using ContextMenu = System.Windows.Controls.ContextMenu;
using ComboBox = System.Windows.Controls.ComboBox;
using CheckBox = System.Windows.Controls.CheckBox;
using DataGrid = System.Windows.Controls.DataGrid;
using ListBox = System.Windows.Controls.ListBox;
using Panel = System.Windows.Controls.Panel;
using TabControl = System.Windows.Controls.TabControl;
using Control = System.Windows.Controls.Control;
using Binding = System.Windows.Data.Binding;
using UserControl = System.Windows.Controls.UserControl;

namespace ThreeDS.Progressive;

/// <summary>Native dark WPF editor for real USUM Shop.cro regular/BP inventories.</summary>
internal sealed class MartEditorView : UserControl
{
    private readonly Button[] _recipeFlags=Enumerable.Range(0,8).Select(_=>new Button()).ToArray();
    private readonly bool[] _recipeSelected=new bool[8];
    /// <summary>
    /// The operation of the next save, created before anything is drawn. Rebuilding the preview keeps it (same seeds); «Generar
    /// vista previa» and every save start a new one.
    /// </summary>
    private RngContext _previewRng=OperationSeeds.ForLocalEditor();
    // Single purchase white list chosen here; null keeps the one already in Shop.cro.
    private IReadOnlyList<ushort>? _exempt;
    internal Gen7MartState RememberRecipe()=>new(_recipeSelected[0],_recipeSelected[1],_recipeSelected[2],_recipeSelected[3],_recipeSelected[4],_recipeSelected[5],_specialOnly.IsChecked==true,_protectX.IsChecked==true,_recipeSelected[6],_exempt,_recipeSelected[7],Math.Max(0,_guaranteed.SelectedIndex));
    internal void RestoreRecipe(Gen7MartState s){bool[] flags=[s.RandomRegular,s.RandomBP,s.Candies,s.Vitamins,s.FreeMega,s.BanCapsule,s.SinglePurchase,s.AddMints];for(int i=0;i<flags.Length;i++)SetRecipeSelection(i,flags[i]);_guaranteed.SelectedIndex=s.Guaranteed;_specialOnly.IsChecked=s.SpecialsOnly;_protectX.IsChecked=s.ProtectX;_exempt=s.Exempt;}
    private readonly GameProjectSession _project;
    private GameMartService _service;
    private MartShopPreview? _pending;
    private GameMartService? _preparedService;
    // Shop selectors: one vertical list per kind in the left column. _tabs keeps choosing which table is shown.
    private readonly ListBox _regularPicker = new();
    private readonly ListBox _bpPicker = new();
    private readonly DataGrid _regularGrid;
    private readonly DataGrid _bpGrid;
    private readonly ListBox _changes = new() { Height = 126 };
    private readonly TextBlock _status;
    private readonly TextBlock _shopTitle = new() { FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _shopDetail = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 8) };
    private readonly Button _apply;
    private readonly Button _add, _delete;
    private readonly CheckBox _specialOnly = new() { Content = "Solo tiendas especiales" };
    private readonly ComboBox _guaranteed = MartWorkspace.Guaranteed();
    private readonly CheckBox _protectX = new() { Content = "Conservar objetos X", IsChecked = true };
    private readonly TabControl _tabs = new();
    private readonly MartWorkspace _workspace;
    private readonly IReadOnlyList<MoveChoice> _items;
    private bool _dirty, _loading;

    internal MartEditorView(GameProjectSession project)
    {
        project.RefreshMintItemNames();
        _project = project;
        _service = new GameMartService(project);
        _items = project.ItemNames.Select((name, id) =>
            new MoveChoice(id, string.IsNullOrWhiteSpace(name) ? $"Objeto #{id}" : name)).ToArray();
        Background = (Brush)FindResource("Bg");
        // Below this height the editor scrolls as a page (main window) instead of crushing the table.
        MinHeight = MartWorkspace.MinimumHeight;
        var foreground = (Brush)FindResource("TextMain");
        var soft = (Brush)FindResource("TextSoft");
        var root = new DockPanel { Margin = new Thickness(20) };
        Content = root;
        var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(heading, Dock.Top);
        root.Children.Add(heading);
        heading.Children.Add(new TextBlock
        {
            Text = project.GameConfiguration.USUM?"Tiendas y BP · Ultra Sol / Ultra Luna":"Tiendas y BP · Sol / Luna",
            FontSize = 23, FontWeight = FontWeights.SemiBold, Foreground = foreground
        });
        TextBlock description;
        heading.Children.Add(description = new TextBlock
        {
            Text = project.GameConfiguration.USUM?"28 tiendas normales con ranuras ampliables y 7 tiendas BP con precios editables. " +
                   "Lectura real de Shop.cro mediante relocaciones; cambios aislados hasta confirmar.":"24 tiendas normales y 6 tiendas BP con ranuras fijas y precios editables. Cambios aislados hasta confirmar.",
            Foreground = soft, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0)
        });
        MartWorkspace.FitDescription(this, description);

        // Right column: actions on the selected shop, recipe options grouped by purpose, and the preview/apply
        // pair pinned at the bottom so it never scrolls out of reach.
        var options = new StackPanel();
        var inventory = new StackPanel();
        options.Children.Add(inventory);
        MartWorkspace.Heading(inventory, "Inventario de la tienda", first: true);
        _add = MartWorkspace.Action(inventory, "+ Añadir ranura", AddSlot);
        _delete = MartWorkspace.Action(inventory, "− Eliminar ranura", DeleteSlot);
        foreach (var slotButton in new[] { _add, _delete })
        {
            slotButton.ToolTip = "Solo en tiendas normales. Las tiendas BP tienen ranuras fijas.";
            ToolTipService.SetShowOnDisabled(slotButton, true);
        }
        if(!_service.CanResize)inventory.Visibility=_add.Visibility=_delete.Visibility=Visibility.Collapsed;
        // One panel for every recipe option (and «Restablecer opciones»), with group headings between them.
        var recipes=new StackPanel();options.Children.Add(recipes);
        MartWorkspace.Heading(recipes, "Opciones de la vista previa y de Global/Batch", first: !_service.CanResize);
        string[] labels=["Randomizar tiendas","Randomizar BP","Caramelos raros",project.GameConfiguration.USUM?"Vitaminas 252 EV":"Objetos de entrenamiento EV","Megapiedras gratis (en BP)","Prohibir Cápsula Habilidad","Solo un objeto en tiendas especiales","21 mentas en stocks generales (0–7)"];
        for(int i=0;i<_recipeFlags.Length;i++)
        {
            int index=i;var button=_recipeFlags[i];button.Content=labels[i];MartWorkspace.Stack(button);
            System.Windows.Automation.AutomationProperties.SetName(button,labels[i]);
            button.Click+=(_,_)=>{SetRecipeSelection(index,true);Dirty();Preview();};
            var remove=new MenuItem{Header="Quitar de la vista previa y de Global/Batch"};
            remove.Click+=(_,_)=>{SetRecipeSelection(index,false);Dirty();Preview();};
            button.ContextMenu=new ContextMenu{Items={remove}};
            SetRecipeSelection(i,i==6&&_service.HasSinglePurchase);
            if(i==7)button.Visibility=project.GameConfiguration.USUM?Visibility.Visible:Visibility.Collapsed;
            if(i==6){button.ToolTip="Una unidad de cada objeto por tienda especial. No afecta a tiendas por pruebas ni BP. Se conserva al guardar y reiniciar; Global/Batch lo aplica a los inventarios finales.";}
        }
        MartWorkspace.Caption(recipes, "Pulsa para incluir; botón derecho para quitar.");
        MartWorkspace.Heading(recipes, "Randomización");
        recipes.Children.Add(_recipeFlags[0]);
        recipes.Children.Add(_recipeFlags[1]);
        foreach (var check in new[] { _specialOnly, _protectX })
        {
            check.Margin = new Thickness(0, 2, 0, 6);
            recipes.Children.Add(check);
        }
        MartWorkspace.Caption(recipes, MartWorkspace.GuaranteedLabel);
        recipes.Children.Add(_guaranteed);
        MartWorkspace.Heading(recipes, "Objetos especiales");
        foreach (int i in new[] { 2, 3, 4, 7 }) recipes.Children.Add(_recipeFlags[i]);
        recipes.Children.Add(new UsumMintPoolControl(project,Dirty));
        MartWorkspace.Heading(recipes, "Restricciones");
        recipes.Children.Add(_recipeFlags[5]);
        recipes.Children.Add(_recipeFlags[6]);
        var whitelist=MartWorkspace.Action(recipes,"Lista blanca de compra única…",EditWhitelist);
        whitelist.ToolTip="Objetos que se pueden comprar sin límite aunque esté activa la compra única. Se guarda en Shop.cro y en Global/Batch.";
        var reset=MartWorkspace.Action(recipes,"Restablecer opciones",()=>{for(int i=0;i<_recipeSelected.Length;i++)SetRecipeSelection(i,false);Dirty();Preview();});
        reset.Margin=new Thickness(0,8,0,6);reset.SetResourceReference(StyleProperty,"TertiaryButton");
        var commit = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
        MartWorkspace.Heading(commit, "Vista previa y guardado", first: true);
        MartWorkspace.Action(commit, "Generar vista previa", RegeneratePreview);
        _apply = MartWorkspace.Action(commit, "Aplicar y verificar", Apply);
        _apply.SetResourceReference(StyleProperty, "PrimaryButton");
        _apply.HorizontalContentAlignment = System.Windows.HorizontalAlignment.Center;
        _apply.IsEnabled = false;
        var actionsPane = new DockPanel();
        var commitFrame = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Child = commit };
        commitFrame.SetResourceReference(Border.BorderBrushProperty, "Stroke");
        DockPanel.SetDock(commitFrame, Dock.Bottom);
        actionsPane.Children.Add(commitFrame);
        actionsPane.Children.Add(MartWorkspace.Scroll(options, gutter: 4));

        _regularGrid = CreateGrid(false);
        _bpGrid = CreateGrid(true);
        _regularGrid.SelectionChanged += (_, _) => UpdateButtons();
        // The tab headers are not shown: the shop lists choose the table. Keeping the TabControl preserves its
        // selection (normal/BP) as the single source of truth for the add/delete actions.
        var tabsTemplate = new ControlTemplate(typeof(TabControl));
        var selectedContent = new FrameworkElementFactory(typeof(ContentPresenter));
        selectedContent.SetValue(ContentPresenter.ContentSourceProperty, "SelectedContent");
        tabsTemplate.VisualTree = selectedContent;
        _tabs.Template = tabsTemplate;
        _tabs.Focusable = false;
        _tabs.Items.Add(new TabItem { Header = "Tiendas normales", Content = _regularGrid });
        _tabs.Items.Add(new TabItem { Header = "Tiendas BP", Content = _bpGrid });
        // Without a tab strip no container is generated, so the first table is not selected automatically.
        _tabs.SelectedIndex = 0;
        _tabs.SelectionChanged += (_, e) =>
        {
            if (e.Source == _tabs) UpdateButtons();
        };

        // Left column: every shop in one vertical list, normal shops first and BP shops after their own heading.
        var shopsContent = new StackPanel();
        MartWorkspace.Heading(shopsContent, $"Tiendas normales · {_service.RegularShops.Count}", first: true);
        shopsContent.Children.Add(_regularPicker);
        MartWorkspace.Heading(shopsContent, $"Tiendas BP · {_service.BpShops.Count}");
        shopsContent.Children.Add(_bpPicker);
        ConfigurePicker(false, "Tiendas normales");
        ConfigurePicker(true, "Tiendas BP");
        var shopsPane = MartWorkspace.Card(MartWorkspace.Scroll(shopsContent));

        // Centre column: the inventory of the selected shop, then the proposed changes and the status.
        var center = new DockPanel();
        _shopTitle.Foreground = foreground;
        _shopDetail.Foreground = soft;
        var shopHeading = MartWorkspace.ShopHeading(_shopTitle, _shopDetail);
        DockPanel.SetDock(shopHeading, Dock.Top);
        center.Children.Add(shopHeading);
        var bottom = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(bottom, Dock.Bottom);
        center.Children.Add(bottom);
        center.Children.Add(_tabs);
        bottom.Children.Add(new TextBlock
        {
            Text = "CAMBIOS PROPUESTOS · Antes → Después",
            Foreground = soft, FontSize = 11, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 6)
        });
        _changes.Background = (Brush)FindResource("Panel");
        _changes.Foreground = foreground;
        bottom.Children.Add(_changes);
        _status = new TextBlock
        {
            Text = "Selecciona una tienda para editar. No se escribirá nada hasta aplicar.",
            Foreground = soft, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 7, 0, 0)
        };
        bottom.Children.Add(_status);

        _workspace = new MartWorkspace(shopsPane, center, MartWorkspace.Card(actionsPane)) { Margin = new Thickness(0, 14, 0, 0) };
        _workspace.FitChanges(_changes, 126);
        root.Children.Add(_workspace);
        BindShops();
        _specialOnly.Checked+=(_,_)=>Dirty();_specialOnly.Unchecked+=(_,_)=>Dirty();
        _guaranteed.SelectionChanged+=(_,_)=>Dirty();
        _protectX.Checked+=(_,_)=>Dirty();_protectX.Unchecked+=(_,_)=>Dirty();
    }

    private void SetRecipeSelection(int index,bool selected)
    {
        _recipeSelected[index]=selected;
        var button=_recipeFlags[index];
        button.SetResourceReference(StyleProperty,selected?"PrimaryButton":"SecondaryButton");
        MartWorkspace.ShowIncluded(button,selected);
        button.ToolTip=selected?"Incluido en la vista previa y en Global/Batch. Botón derecho para quitarlo.":"Añadir a la vista previa sin quitar las otras acciones.";
        if(index==6)button.ToolTip+=" Una unidad de cada objeto por tienda especial, independiente de otras tiendas. No afecta a tiendas por pruebas ni BP. Una política ya guardada en la ROM permanece instalada.";
        System.Windows.Automation.AutomationProperties.SetItemStatus(button,selected?"Incluido":"Sin incluir");
    }

    private DataGrid CreateGrid(bool bp)
    {
        var grid = new DataGrid
        {
            AutoGenerateColumns = false, CanUserAddRows = false, CanUserDeleteRows = false,
            CanUserReorderColumns = false, HeadersVisibility = DataGridHeadersVisibility.Column,
            RowHeaderWidth = 0, RowHeight = 35, ColumnHeaderHeight = 36,
            Background = (Brush)FindResource("Panel"),
            RowBackground = (Brush)FindResource("Panel"),
            AlternatingRowBackground = (Brush)FindResource("Surface"),
            Foreground = (Brush)FindResource("TextMain"),
            BorderBrush = (Brush)FindResource("Stroke"),
            BorderThickness = new Thickness(1),
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            HorizontalGridLinesBrush = (Brush)FindResource("Stroke")
        };
        var header = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader));
        header.Setters.Add(new Setter(Control.BackgroundProperty, (Brush)FindResource("Surface")));
        header.Setters.Add(new Setter(Control.ForegroundProperty, (Brush)FindResource("TextMain")));
        header.Setters.Add(new Setter(Control.BorderBrushProperty, (Brush)FindResource("Stroke")));
        header.Setters.Add(new Setter(Control.PaddingProperty, new Thickness(10, 6, 10, 6)));
        grid.ColumnHeaderStyle = header;
        grid.Columns.Add(new DataGridTextColumn
        {
            Header = "#", Width = 48, IsReadOnly = true,
            Binding = new Binding(nameof(MartSlotRow.Number))
        });
        // A search popup takes keyboard focus outside the DataGrid. An editing-only
        // ComboBox is then committed and removed before the user chooses a result.
        // Keep one live, bound selector in the cell so the search writes to the row.
        var itemSelector = new FrameworkElementFactory(typeof(ComboBox));
        itemSelector.SetResourceReference(FrameworkElement.StyleProperty, "GridComboBox");
        itemSelector.SetValue(ComboBox.ItemsSourceProperty, _items);
        itemSelector.SetValue(ComboBox.DisplayMemberPathProperty, nameof(MoveChoice.Display));
        itemSelector.SetValue(ComboBox.SelectedValuePathProperty, nameof(MoveChoice.Id));
        itemSelector.SetValue(ComboBox.IsSynchronizedWithCurrentItemProperty, false);
        itemSelector.SetValue(FrameworkElement.ToolTipProperty, "Busca un objeto por nombre o número y elige un resultado.");
        itemSelector.SetValue(System.Windows.Automation.AutomationProperties.NameProperty, "Objeto de la ranura");
        itemSelector.SetBinding(ComboBox.SelectedValueProperty, new Binding(nameof(MartSlotRow.ItemId))
        { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        grid.Columns.Add(new DataGridTemplateColumn
        {
            Header = "Objeto", Width = new DataGridLength(1, DataGridLengthUnitType.Star),
            IsReadOnly = true, // The bound child edits directly; no transient DataGrid editor.
            CellTemplate = new DataTemplate { VisualTree = itemSelector }
        });
        if (!bp && _service.CanResize)
        {
            var removeButton = new FrameworkElementFactory(typeof(Button));
            removeButton.SetValue(Button.ContentProperty, "Quitar");
            removeButton.SetValue(Button.PaddingProperty, new Thickness(9, 3, 9, 3));
            removeButton.SetValue(Button.MarginProperty, new Thickness(3, 2, 3, 2));
            removeButton.AddHandler(Button.ClickEvent, new RoutedEventHandler((sender, args) =>
            {
                if (sender is Button { DataContext: MartSlotRow row })
                {
                    DeleteSpecificRow(row);
                    args.Handled = true;
                }
            }));
            grid.Columns.Add(new DataGridTemplateColumn
            {
                Header = "Acción", Width = 84,
                CellTemplate = new DataTemplate { VisualTree = removeButton }
            });
        }
        if (bp)
            grid.Columns.Add(new DataGridTextColumn
            {
                Header = "Precio BP", Width = 110,
                Binding = new Binding(nameof(MartSlotRow.Price))
                { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus,
                    ValidatesOnExceptions = true }
            });
        return grid;
    }

    private void ConfigurePicker(bool bp, string name)
    {
        var picker = bp ? _bpPicker : _regularPicker;
        MartWorkspace.ConfigureShopList(picker, name);
        picker.SelectionChanged += (_, e) =>
        {
            if (_loading || e.Source != picker) return;
            if (bp) { CommitGrid(_bpGrid); _bpGrid.ItemsSource = (picker.SelectedItem as MartShop)?.Rows; }
            else { CommitGrid(_regularGrid); _regularGrid.ItemsSource = (picker.SelectedItem as MartShop)?.Rows; }
            Show(bp);
            UpdateButtons();
        };
        // Clicking or tabbing into a list shows its table, even when its selected shop does not change.
        picker.GotKeyboardFocus += (_, _) => { if (!_loading) Show(bp); };
    }

    private void Show(bool bp)
    {
        int index = bp ? 1 : 0;
        if (_tabs.SelectedIndex == index) return;
        CommitBoth();
        _tabs.SelectedIndex = index;
    }

    /// <summary>Title of the shown table and which list reads as the active one.</summary>
    private void UpdateShopHeading()
    {
        bool bp = _tabs.SelectedIndex == 1;
        MartWorkspace.SetListActive(_regularPicker, !bp);
        MartWorkspace.SetListActive(_bpPicker, bp);
        var shop = (bp ? _bpPicker : _regularPicker).SelectedItem as MartShop;
        _shopTitle.Text = shop?.Name ?? (bp ? "Tiendas BP" : "Tiendas normales");
        _shopDetail.Text = shop is null ? "" : bp
            ? $"Sede BP · {shop.Rows.Count} objetos · el precio en BP se edita en la tabla"
            : $"Ubicación / progreso en historia · {shop.Rows.Count} ranuras" +
              (_service.CanResize ? $" (máximo {pk3DS.Core.Modding.Research.Gen7ExpandedMartTable.MaximumSlotsPerMart})" : "");
    }

    private void BindShops()
    {
        _loading = true;
        _regularPicker.ItemsSource = _service.RegularShops;
        _bpPicker.ItemsSource = _service.BpShops;
        foreach (MartShop shop in _service.RegularShops.Concat(_service.BpShops))
        {
            shop.Rows.CollectionChanged += RowsChanged;
            foreach (var row in shop.Rows) row.PropertyChanged += SlotChanged;
        }
        _regularPicker.SelectedIndex = 0;
        _bpPicker.SelectedIndex = 0;
        _regularGrid.ItemsSource = _service.RegularShops[0].Rows;
        _bpGrid.ItemsSource = _service.BpShops[0].Rows;
        _loading = false;
        _dirty = false;
        _pending = null;
        _preparedService = null;
        _changes.ItemsSource = null;
        UpdateButtons();
    }

    private void RowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems is not null)
            foreach (MartSlotRow row in e.OldItems) row.PropertyChanged -= SlotChanged;
        if (e.NewItems is not null)
            foreach (MartSlotRow row in e.NewItems) row.PropertyChanged += SlotChanged;
        Dirty();
        if (!_loading) UpdateShopHeading();
    }
    private void SlotChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Dirty();
    private void EditWhitelist()
    {
        var window=new SinglePurchaseWhitelistWindow(_items,_exempt??_service.SinglePurchaseExempt){Owner=Window.GetWindow(this)};
        if(window.ShowDialog()!=true)return;
        _exempt=window.Selected;
        // The white list only means something with the single purchase.
        SetRecipeSelection(6,true);Dirty();Preview();
    }
    private void Dirty()
    {
        if (_loading) return;
        _dirty = true;
        _pending = null;
        _preparedService = null;
        _apply.IsEnabled = false;
        _changes.ItemsSource = null;
        _status.Text = "Ediciones pendientes. Genera una nueva vista previa antes de guardar.";
    }
    private static void CommitGrid(DataGrid grid)
    {
        grid.CommitEdit(DataGridEditingUnit.Cell, true);
        grid.CommitEdit(DataGridEditingUnit.Row, true);
    }
    private void CommitBoth() { CommitGrid(_regularGrid); CommitGrid(_bpGrid); }
    private void UpdateButtons()
    {
        bool regular = _tabs.SelectedIndex == 0;
        _add.IsEnabled = regular;
        _delete.IsEnabled = regular && _regularPicker.SelectedItem is MartShop shop &&
            shop.Rows.Count > 1 && _regularGrid.SelectedItem is MartSlotRow;
        UpdateShopHeading();
    }
    private void AddSlot()
    {
        CommitBoth();
        if (_regularPicker.SelectedItem is not MartShop shop) return;
        if (shop.Rows.Count >= pk3DS.Core.Modding.Research.Gen7ExpandedMartTable.MaximumSlotsPerMart)
        {
            StudioDialog.Error(Window.GetWindow(this), "Tiendas", "Se alcanzó el máximo de ranuras de la tienda."); return;
        }
        int item = (_regularGrid.SelectedItem as MartSlotRow)?.ItemId ?? shop.Rows[^1].ItemId;
        shop.Rows.Add(new MartSlotRow(shop.Rows.Count + 1, item));
        _regularGrid.SelectedItem = shop.Rows[^1];
        UpdateButtons();
    }
    private void DeleteSlot()
    {
        CommitBoth();
        if (_regularGrid.SelectedItem is MartSlotRow selected) DeleteSpecificRow(selected);
    }
    private void DeleteSpecificRow(MartSlotRow row)
    {
        if (_regularPicker.SelectedItem is not MartShop shop ||
            shop.Rows.Count <= 1 || !shop.Rows.Contains(row)) return;
        CommitBoth();
        if (!GameMartService.TryRemoveRegularSlot(shop, row)) return;
        _regularGrid.Items.Refresh();
        UpdateButtons();
    }
    private void FreeMega()
    {
        CommitBoth();
        if (!StudioDialog.Confirm(Window.GetWindow(this), "Megapiedras BP",
            "¿Poner a 0 BP todas las megapiedras de Battle Tree? Solo cambia los precios, no los objetos.")) return;
        _service.FreeMegaStoneBP();
        Dirty();
    }
    private void Preset(Func<int> action, string name)
    {
        CommitBoth();
        try
        {
            int count = action();
            Dirty();
            _regularGrid.Items.Refresh();
            _bpGrid.Items.Refresh();
            _status.Text = $"{name}: {count} cambios preparados. Revisa las tablas y genera la vista previa antes de guardar.";
        }
        catch (Exception ex) { StudioDialog.Error(Window.GetWindow(this), name, ex.Message); }
    }
    private void RegeneratePreview()
    {
        _previewRng=OperationSeeds.ForLocalEditor();
        Preview();
    }
    private void Preview()
    {
        CommitBoth();
        try
        {
            var draft=new GameMartService(_project);
            for(int i=0;i<_service.RegularShops.Count;i++)
            {draft.RegularShops[i].Rows.Clear();foreach(var row in _service.RegularShops[i].Rows)draft.RegularShops[i].Rows.Add(new(row.Number,row.ItemId,row.Price));}
            for(int i=0;i<_service.BpShops.Count;i++)for(int j=0;j<_service.BpShops[i].Rows.Count;j++)
            {draft.BpShops[i].Rows[j].ItemId=_service.BpShops[i].Rows[j].ItemId;draft.BpShops[i].Rows[j].Price=_service.BpShops[i].Rows[j].Price;}
            _pending = NativeGen7MartBridge.Prepare(draft,RememberRecipe(),OperationSeeds.Again(_previewRng));
            _preparedService=draft;
            _dirty = _pending.CanApply;
            _changes.ItemsSource = _pending.Changes.Take(150)
                .Select(c => $"{c.Name} · {c.Field}: {c.Before} → {c.After}").ToArray();
            _apply.IsEnabled = _pending.CanApply;
            _status.Text = $"{_pending.Changes.Count} diferencias; tamaño Shop.cro " +
                $"{_pending.Rebuild.OriginalFileSize:N0} → {_pending.Rebuild.FinalFileSize:N0} bytes. " +
                (_pending.ItemOutput is null ? "" : "Incluye GARC de objetos (precios y flags EV). ") +
                (_pending.ExtraFiles?.Any(f=>f.Changed)==true?"Incluye mensaje de compra única e integridad CRR. ":"") +
                (_pending.Changes.Count > 150 ? "Se muestran las primeras 150. " : "") +
                "La ROM original sigue intacta.";
        }
        catch (Exception ex)
        {
            _pending = null;
            _preparedService = null;
            _apply.IsEnabled = false;
            StudioDialog.Error(Window.GetWindow(this), "Vista previa de tiendas", ex.Message);
        }
    }
    private void Apply()
    {
        CommitBoth();
        if (_pending is null || _preparedService is null) return;
        if (!StudioDialog.Confirm(Window.GetWindow(this), "Guardar tiendas",
            $"¿Aplicar {_pending.Changes.Count} diferencias a Shop.cro? " +
            "El archivo se verificará antes de escribir y se añadirá al historial.")) return;
        try
        {
            _preparedService.Apply(_pending);
            _previewRng = OperationSeeds.ForLocalEditor();
            _loading = true;
            _service = new GameMartService(_project);
            BindShops();
            _loading = false;
            _status.Text = "Shop.cro guardado, releído y registrado en el historial.";
        }
        catch (Exception ex) { _loading = false; StudioDialog.Error(Window.GetWindow(this), "Guardar tiendas", ex.Message); }
    }
    internal bool ConfirmLeave() =>
        !_dirty || StudioDialog.Confirm(Window.GetWindow(this), "Tiendas con cambios",
            "Hay modificaciones de tiendas sin guardar. ¿Descartarlas y salir?");
}
