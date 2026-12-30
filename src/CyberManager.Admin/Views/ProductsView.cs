using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CyberManager.Admin.Services;
using CyberManager.Shared;
using CyberManager.Shared.Dtos;

namespace CyberManager.Admin.Views;

public sealed class ProductsView : UserControl, IRefreshable
{
    private readonly DataGrid _productsGrid;
    private readonly DataGrid _categoriesGrid;
    private readonly DataGrid _ratesGrid;
    private readonly DataGrid _packagesGrid;
    private readonly DataGrid _zonesGrid;
    private readonly ServerAddressBar _zoneServerAddressBar = new();
    private readonly TextBox _productSearchBox = new();
    private readonly TextBox _categorySearchBox = new();
    private readonly TextBox _rateSearchBox = new();
    private readonly TextBox _packageSearchBox = new();
    private readonly TextBox _zoneSearchBox = new();

    private List<ProductDto> _products = new();
    private List<CategoryDto> _categories = new();
    private List<RateDto> _rates = new();
    private List<TimePackageDto> _packages = new();
    private List<ZoneDto> _zones = new();

    public ProductsView()
    {
        _productsGrid = Kit.Table(
            Kit.Col("Código", nameof(ProductRow.Sku), 110),
            Kit.Col("Producto", nameof(ProductRow.Name)),
            Kit.Col("Categoría", nameof(ProductRow.Category), 140),
            Kit.Col("Precio USD", nameof(ProductRow.Price), 100, "{0:N2}"),
            Kit.Col("Costo", nameof(ProductRow.Cost), 90, "{0:N2}"),
            Kit.Col("Stock", nameof(ProductRow.Stock), 80),
            Kit.Col("Mínimo", nameof(ProductRow.MinStock), 80),
            Kit.Col("IVA", nameof(ProductRow.Tax), 70),
            Kit.Col("Puntos", nameof(ProductRow.Points), 80),
            Kit.Col("Promo", nameof(ProductRow.Promo), 150),
            Kit.Col("Estado", nameof(ProductRow.Status), 100));

        _categoriesGrid = Kit.Table(
            Kit.Col("Categoría", nameof(CategoryRow.Name)),
            Kit.Col("Color", nameof(CategoryRow.Color), 110),
            Kit.Col("Orden", nameof(CategoryRow.SortOrder), 80),
            Kit.Col("Estado", nameof(CategoryRow.Status), 110));

        _ratesGrid = Kit.Table(
            Kit.Col("Tarifa", nameof(RateRow.Name)),
            Kit.Col("Precio por hora", nameof(RateRow.Price), 130, "{0:N2}"),
            Kit.Col("Mínimo (min)", nameof(RateRow.Minimum), 110),
            Kit.Col("Bloque (min)", nameof(RateRow.Block), 110),
            Kit.Col("Estado", nameof(RateRow.Status), 110));

        _packagesGrid = Kit.Table(
            Kit.Col("Paquete", nameof(PackageRow.Name)),
            Kit.Col("Minutos", nameof(PackageRow.Minutes), 100),
            Kit.Col("Bono", nameof(PackageRow.Bonus), 90),
            Kit.Col("Precio USD", nameof(PackageRow.Price), 110, "{0:N2}"),
            Kit.Col("Estado", nameof(PackageRow.Status), 110));

        _zonesGrid = Kit.Table(
            Kit.Col("Zona", nameof(ZoneRow.Name)),
            Kit.Col("Color", nameof(ZoneRow.Color), 110),
            Kit.Col("Orden", nameof(ZoneRow.SortOrder), 80),
            Kit.Col("Estado", nameof(ZoneRow.Status), 110));

        var tabs = new TabControl { Margin = new Thickness(0, 4, 0, 0) };
        tabs.Items.Add(new TabItem { Header = "Productos", Content = BuildProductTab() });
        tabs.Items.Add(new TabItem { Header = "Categorías", Content = BuildCategoryTab() });
        tabs.Items.Add(new TabItem { Header = "Tarifas de tiempo", Content = BuildRateTab() });
        tabs.Items.Add(new TabItem { Header = "Paquetes de tiempo", Content = BuildPackageTab() });
        tabs.Items.Add(new TabItem { Header = "Zonas", Content = BuildZoneTab() });

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(Kit.PageHeader("Productos y tarifas",
            "Catálogo de productos, precios con IVA incluido, tarifas por hora, paquetes y zonas del local.",
            Kit.Button("Actualizar", "GhostButton", () => _ = RefreshAsync())));
        Grid.SetRow(tabs, 1);
        root.Children.Add(tabs);

        Content = root;

        _productsGrid.MouseDoubleClick += (_, _) => EditProduct();
        AttachProductMenu();
        _categoriesGrid.MouseDoubleClick += (_, _) => EditCategory();
        _ratesGrid.MouseDoubleClick += (_, _) => EditRate();
        _packagesGrid.MouseDoubleClick += (_, _) => EditPackage();
        _zonesGrid.MouseDoubleClick += (_, _) => EditZone();

        Loaded += async (_, _) => await Ui.Run(RefreshAsync, "No se pudo cargar el catálogo");
    }

    public async Task RefreshAsync()
    {
        var bootstrap = await App.Api.BootstrapAsync();
        _products = await App.Api.ProductsAsync(includeInactive: true);
        _categories = await App.Api.CategoriesAsync();
        _rates = await App.Api.RatesAsync();
        _packages = await App.Api.PackagesAsync();
        _zones = await App.Api.ZonesAsync();

        RenderProducts();
        RenderCategories();
        RenderRates();
        RenderPackages();
        RenderZones();

        try { await _zoneServerAddressBar.RefreshAsync(); }
        catch { /* se reintenta en el próximo refresco */ }
    }

    // ================= Productos =================
    private Grid BuildProductTab()
    {
        _productSearchBox.ToolTip = L.T("Buscar producto por nombre o código");
        _productSearchBox.TextChanged += (_, _) => RenderProducts();

        var actions = Kit.HStack(8,
            Kit.Button("Agregar", "PrimaryButton", NewProduct),
            Kit.Button("Editar", "GhostButton", EditProduct),
            Kit.Button("Activar / desactivar", "GhostButton", ToggleProduct),
            Kit.Button("Eliminar", "DangerButton", DeleteProduct));

        return ListTab("Los precios se capturan con IVA incluido; el sistema desglosa el impuesto al facturar.",
            actions, _productsGrid, SearchBox("Buscar producto", _productSearchBox));
    }

    /// <summary>Vuelve a construir las filas del catálogo aplicando el filtro de búsqueda.</summary>
    private void RenderProducts()
    {
        var query = (_productSearchBox.Text ?? string.Empty).Trim();
        IEnumerable<ProductDto> rows = _products;
        if (!string.IsNullOrWhiteSpace(query))
        {
            rows = rows.Where(p =>
                (p.Name?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (p.Sku?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false) ||
                (p.CategoryName?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false));
        }

        _productsGrid.ItemsSource = rows
            .OrderBy(p => p.Name)
            .Select(p => new ProductRow(p))
            .ToList();
    }

    private static Grid ListTab(string description, FrameworkElement actions, DataGrid grid,
        FrameworkElement? search = null)
    {
        var root = new Grid { Margin = new Thickness(0, 14, 0, 0) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        root.Children.Add(new TextBlock
        {
            Text = description,
            Style = Kit.Style("Muted"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 10)
        });

        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        actions.HorizontalAlignment = HorizontalAlignment.Left;
        header.Children.Add(actions);

        if (search is not null)
        {
            search.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(search, 1);
            header.Children.Add(search);
        }

        Grid.SetRow(header, 1);
        root.Children.Add(header);

        Grid.SetRow(grid, 2);
        grid.Margin = new Thickness(0, 12, 0, 0);
        root.Children.Add(grid);

        return root;
    }

    /// <summary>Buscador compacto con etiqueta para la barra de acciones de una pestaña.</summary>
    private static StackPanel SearchBox(string label, TextBox box)
    {
        box.Width = 210;
        box.VerticalAlignment = VerticalAlignment.Center;
        box.Margin = new Thickness(0, 0, 0, 0);

        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(16, 0, 0, 0)
        };
        panel.Children.Add(new TextBlock
        {
            Text = L.T(label),
            Style = Kit.Style("Label"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 8, 0)
        });
        panel.Children.Add(box);
        return panel;
    }

    private void NewProduct()
    {
        var dialog = new ProductDialog(_categories) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true || dialog.Result is null) return;

        _ = Ui.Run(async () =>
        {
            await App.Api.SaveProductAsync(null, dialog.Result);
            await RefreshAsync();
        }, "No se pudo guardar el producto");
    }

    private void EditProduct()
    {
        if (_productsGrid.SelectedItem is not ProductRow row) return;
        var dialog = new ProductDialog(_categories, row.Source) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true || dialog.Result is null) return;

        _ = Ui.Run(async () =>
        {
            await App.Api.SaveProductAsync(row.Source.Id, dialog.Result);
            await RefreshAsync();
        }, "No se pudo guardar el producto");
    }

    /// <summary>
    /// Menú desplegable sobre cada producto. Solo se instala para administradores;
    /// los cajeros no tienen acceso a la vista de productos.
    /// </summary>
    private void AttachProductMenu()
    {
        if (App.Session.Role != UserRole.Admin) return;

        var menu = new ContextMenu
        {
            Background = Kit.Brush("SurfaceBrush"),
            Foreground = Kit.Brush("TextBrush"),
            BorderBrush = Kit.Brush("BorderBrush"),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(4)
        };
        menu.Items.Add(ProductMenuItem("Editar producto…", EditProduct));
        menu.Items.Add(new Separator { Margin = new Thickness(0, 4, 0, 4) });
        menu.Items.Add(ProductMenuItem("Activar / desactivar", ToggleProduct));
        menu.Items.Add(ProductMenuItem("Eliminar producto", DeleteProduct, danger: true));

        menu.Opened += (_, _) =>
        {
            var row = _productsGrid.SelectedItem as ProductRow;
            foreach (var item in menu.Items.OfType<MenuItem>())
                item.IsEnabled = row is not null;
        };

        _productsGrid.ContextMenu = menu;

        // El clic derecho debe seleccionar la fila antes de abrir el menú.
        _productsGrid.PreviewMouseRightButtonDown += (_, e) =>
        {
            var row = FindAncestor<DataGridRow>(e.OriginalSource as DependencyObject);
            if (row is null) return;
            row.IsSelected = true;
            _productsGrid.SelectedItem = row.Item;
        };
    }

    private static MenuItem ProductMenuItem(string header, Action click, bool danger = false)
    {
        var item = new MenuItem
        {
            Header = header,
            Foreground = Kit.Brush(danger ? "DangerBrush" : "TextBrush"),
            Background = Brushes.Transparent,
            Padding = new Thickness(12, 7, 12, 7),
            FontSize = 12.5
        };
        item.Click += (_, _) => click();
        return item;
    }

    private static T? FindAncestor<T>(DependencyObject? current) where T : DependencyObject
    {
        while (current is not null)
        {
            if (current is T match) return match;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    private void ToggleProduct()
    {
        if (_productsGrid.SelectedItem is not ProductRow row) return;
        var product = row.Source;
        if (!Ui.Confirm($"¿{(product.Active ? "Desactivar" : "Activar")} {product.Name}?", "Producto")) return;

        _ = Ui.Run(async () =>
        {
            var request = new SaveProductRequest(product.Sku, product.Name, product.CategoryId,
                product.Price, product.Cost, product.Stock, product.MinStock, product.Unit,
                product.IsService, product.TaxRate, !product.Active);
            await App.Api.SaveProductAsync(product.Id, request);
            await RefreshAsync();
        }, "No se pudo actualizar el producto");
    }

    private void DeleteProduct()
    {
        if (_productsGrid.SelectedItem is not ProductRow row)
        {
            Ui.Info("Seleccione un producto de la lista.", "Productos");
            return;
        }

        if (!Ui.Confirm(
                $"¿Eliminar {row.Name} del catálogo? Dejará de aparecer en la caja y en la pantalla del cliente. " +
                "Las ventas anteriores conservan su historial.",
                "Eliminar producto"))
            return;

        _ = Ui.Run(async () =>
        {
            await App.Api.DeleteProductAsync(row.Source.Id);
            await RefreshAsync();
        }, "No se pudo eliminar el producto");
    }

    // ================= Categorías =================
    private Grid BuildCategoryTab()
    {
        _categorySearchBox.ToolTip = L.T("Buscar categoría por nombre");
        _categorySearchBox.TextChanged += (_, _) => RenderCategories();

        var actions = Kit.HStack(8,
            Kit.Button("Nueva categoría", "PrimaryButton", NewCategory),
            Kit.Button("Editar", "GhostButton", EditCategory),
            Kit.Button("Eliminar", "DangerButton", DeleteCategory));

        return ListTab("Agrupe productos para encontrarlos más rápido en la caja y en la pantalla del cliente.",
            actions, _categoriesGrid, SearchBox("Buscar categoría", _categorySearchBox));
    }

    /// <summary>Vuelve a construir las categorías aplicando el filtro de búsqueda.</summary>
    private void RenderCategories()
    {
        var query = (_categorySearchBox.Text ?? string.Empty).Trim();
        IEnumerable<CategoryDto> rows = _categories;
        if (!string.IsNullOrWhiteSpace(query))
            rows = rows.Where(c => c.Name?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);

        _categoriesGrid.ItemsSource = rows
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new CategoryRow(c))
            .ToList();
    }

    private void NewCategory()
    {
        var dialog = new CategoryDialog { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true || dialog.Result is null) return;

        _ = Ui.Run(async () =>
        {
            await App.Api.SaveCategoryAsync(null, dialog.Result);
            await RefreshAsync();
        }, "No se pudo guardar la categoría");
    }

    private void EditCategory()
    {
        if (_categoriesGrid.SelectedItem is not CategoryRow row) return;
        var dialog = new CategoryDialog(row.Source) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true || dialog.Result is null) return;

        _ = Ui.Run(async () =>
        {
            await App.Api.SaveCategoryAsync(row.Source.Id, dialog.Result);
            await RefreshAsync();
        }, "No se pudo guardar la categoría");
    }

    private void DeleteCategory()
    {
        if (_categoriesGrid.SelectedItem is not CategoryRow row)
        {
            Ui.Info("Seleccione una categoría de la lista.", "Categorías");
            return;
        }

        if (!Ui.Confirm(
                $"¿Eliminar la categoría {row.Name}? Los productos asignados se conservarán, " +
                "pero la categoría dejará de ofrecerse en el catálogo.",
                "Eliminar categoría"))
            return;

        _ = Ui.Run(async () =>
        {
            await App.Api.DeleteCategoryAsync(row.Source.Id);
            await RefreshAsync();
        }, "No se pudo eliminar la categoría");
    }

    // ================= Tarifas =================
    private Grid BuildRateTab()
    {
        _rateSearchBox.ToolTip = L.T("Buscar tarifa por nombre");
        _rateSearchBox.TextChanged += (_, _) => RenderRates();

        var actions = Kit.HStack(8,
            Kit.Button("Agregar", "PrimaryButton", NewRate),
            Kit.Button("Editar", "GhostButton", EditRate),
            Kit.Button("Eliminar", "DangerButton", DeleteRate));

        return ListTab("La tarifa se aplica por minuto; el mínimo y el bloque definen cómo se redondea el cobro.",
            actions, _ratesGrid, SearchBox("Buscar tarifa", _rateSearchBox));
    }

    /// <summary>Vuelve a construir las tarifas aplicando el filtro de búsqueda.</summary>
    private void RenderRates()
    {
        var query = (_rateSearchBox.Text ?? string.Empty).Trim();
        IEnumerable<RateDto> rows = _rates;
        if (!string.IsNullOrWhiteSpace(query))
            rows = rows.Where(r => r.Name?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);

        _ratesGrid.ItemsSource = rows
            .OrderBy(r => r.PricePerHour)
            .Select(r => new RateRow(r))
            .ToList();
    }

    private void NewRate()
    {
        var dialog = new RateDialog { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true || dialog.Result is null) return;

        _ = Ui.Run(async () =>
        {
            await App.Api.SaveRateAsync(null, dialog.Result);
            await RefreshAsync();
        }, "No se pudo guardar la tarifa");
    }

    private void EditRate()
    {
        if (_ratesGrid.SelectedItem is not RateRow row) return;
        var dialog = new RateDialog(row.Source) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true || dialog.Result is null) return;

        _ = Ui.Run(async () =>
        {
            await App.Api.SaveRateAsync(row.Source.Id, dialog.Result);
            await RefreshAsync();
        }, "No se pudo guardar la tarifa");
    }

    private void DeleteRate()
    {
        if (_ratesGrid.SelectedItem is not RateRow row)
        {
            Ui.Info("Seleccione una tarifa de la lista.", "Tarifas");
            return;
        }

        if (!Ui.Confirm($"¿Eliminar la tarifa {row.Name}? Dejará de estar disponible para nuevas sesiones.",
                "Eliminar tarifa"))
            return;

        _ = Ui.Run(async () =>
        {
            await App.Api.DeleteRateAsync(row.Source.Id);
            await RefreshAsync();
        }, "No se pudo eliminar la tarifa");
    }

    // ================= Paquetes =================
    private Grid BuildPackageTab()
    {
        _packageSearchBox.ToolTip = L.T("Buscar paquete por nombre");
        _packageSearchBox.TextChanged += (_, _) => RenderPackages();

        var actions = Kit.HStack(8,
            Kit.Button("Nuevo paquete", "PrimaryButton", NewPackage),
            Kit.Button("Editar", "GhostButton", EditPackage),
            Kit.Button("Eliminar", "DangerButton", DeletePackage));

        return ListTab("Paquetes prepagados con minutos de bono, por ejemplo 60 + 15 minutos.",
            actions, _packagesGrid, SearchBox("Buscar paquete", _packageSearchBox));
    }

    /// <summary>Vuelve a construir los paquetes aplicando el filtro de búsqueda.</summary>
    private void RenderPackages()
    {
        var query = (_packageSearchBox.Text ?? string.Empty).Trim();
        IEnumerable<TimePackageDto> rows = _packages;
        if (!string.IsNullOrWhiteSpace(query))
            rows = rows.Where(p => p.Name?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);

        _packagesGrid.ItemsSource = rows
            .OrderBy(p => p.Minutes)
            .Select(p => new PackageRow(p))
            .ToList();
    }

    private void NewPackage()
    {
        var dialog = new PackageDialog { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true || dialog.Result is null) return;

        _ = Ui.Run(async () =>
        {
            await App.Api.SavePackageAsync(null, dialog.Result);
            await RefreshAsync();
        }, "No se pudo guardar el paquete");
    }

    private void EditPackage()
    {
        if (_packagesGrid.SelectedItem is not PackageRow row) return;
        var dialog = new PackageDialog(row.Source) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true || dialog.Result is null) return;

        _ = Ui.Run(async () =>
        {
            await App.Api.SavePackageAsync(row.Source.Id, dialog.Result);
            await RefreshAsync();
        }, "No se pudo guardar el paquete");
    }

    private void DeletePackage()
    {
        if (_packagesGrid.SelectedItem is not PackageRow row)
        {
            Ui.Info("Seleccione un paquete de la lista.", "Paquetes");
            return;
        }

        if (!Ui.Confirm($"¿Eliminar el paquete {row.Name}? Dejará de ofrecerse en la caja.",
                "Eliminar paquete"))
            return;

        _ = Ui.Run(async () =>
        {
            await App.Api.DeletePackageAsync(row.Source.Id);
            await RefreshAsync();
        }, "No se pudo eliminar el paquete");
    }

    // ================= Zonas =================
    private Grid BuildZoneTab()
    {
        _zoneSearchBox.ToolTip = L.T("Buscar zona por nombre");
        _zoneSearchBox.TextChanged += (_, _) => RenderZones();

        var actions = Kit.HStack(8,
            Kit.Button("Nueva zona", "PrimaryButton", NewZone),
            Kit.Button("Editar", "GhostButton", EditZone),
            Kit.Button("Eliminar", "DangerButton", DeleteZone),
            _zoneServerAddressBar);

        return ListTab("Las zonas agrupan equipos (VIP, estándar, consolas) y pueden tener tarifas distintas.",
            actions, _zonesGrid, SearchBox("Buscar zona", _zoneSearchBox));
    }

    /// <summary>Vuelve a construir las zonas aplicando el filtro de búsqueda.</summary>
    private void RenderZones()
    {
        var query = (_zoneSearchBox.Text ?? string.Empty).Trim();
        IEnumerable<ZoneDto> rows = _zones;
        if (!string.IsNullOrWhiteSpace(query))
            rows = rows.Where(z => z.Name?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false);

        _zonesGrid.ItemsSource = rows
            .OrderBy(z => z.SortOrder).ThenBy(z => z.Name)
            .Select(z => new ZoneRow(z))
            .ToList();
    }

    private void NewZone()
    {
        var dialog = new ZoneDialog { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true || dialog.Result is null) return;

        _ = Ui.Run(async () =>
        {
            await App.Api.SaveZoneAsync(null, dialog.Result);
            await RefreshAsync();
        }, "No se pudo guardar la zona");
    }

    private void EditZone()
    {
        if (_zonesGrid.SelectedItem is not ZoneRow row) return;
        var dialog = new ZoneDialog(row.Source) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true || dialog.Result is null) return;

        _ = Ui.Run(async () =>
        {
            await App.Api.SaveZoneAsync(row.Source.Id, dialog.Result);
            await RefreshAsync();
        }, "No se pudo guardar la zona");
    }

    private void DeleteZone()
    {
        if (_zonesGrid.SelectedItem is not ZoneRow row)
        {
            Ui.Info("Seleccione una zona de la lista.", "Zonas");
            return;
        }

        if (!Ui.Confirm($"¿Eliminar la zona {row.Name}? No debe tener equipos asignados.",
                "Eliminar zona"))
            return;

        _ = Ui.Run(async () =>
        {
            await App.Api.DeleteZoneAsync(row.Source.Id);
            await RefreshAsync();
        }, "No se pudo eliminar la zona");
    }
}

// ================= Filas =================
public sealed class ProductRow
{
    public ProductRow(ProductDto product)
    {
        Source = product;
        Sku = product.Sku;
        Name = product.Name;
        Category = product.CategoryName ?? "General";
        Stock = product.IsService ? "Servicio" : $"{product.Stock:N0} {product.Unit}";
        MinStock = product.IsService ? "—" : product.MinStock.ToString("N0");
        Tax = $"{product.TaxRate:N0}%";
        Points = product.PointsPrice > 0 ? product.PointsPrice.ToString("N0") : "—";
        Promo = product.PromoLabel ?? "—";
        Status = product.Active ? (product.LowStock ? "Stock bajo" : "Activo") : "Inactivo";
        StatusBrush = !product.Active ? "#8FA4C4" : product.LowStock ? "#F59E0B" : "#22C55E";
        Price = product.Price;
        Cost = product.Cost;
    }

    public ProductDto Source { get; }
    public string Sku { get; }
    public string Name { get; }
    public string Category { get; }
    public decimal Price { get; }
    public decimal Cost { get; }
    public string Stock { get; }
    public string MinStock { get; }
    public string Tax { get; }
    public string Points { get; }
    public string Promo { get; }
    public string Status { get; }
    public string StatusBrush { get; }
}

public sealed class CategoryRow
{
    public CategoryRow(CategoryDto category)
    {
        Source = category;
        Name = category.Name;
        Color = category.Color;
        SortOrder = category.SortOrder;
        Status = category.Active ? "Activa" : "Inactiva";
    }

    public CategoryDto Source { get; }
    public string Name { get; }
    public string Color { get; }
    public int SortOrder { get; }
    public string Status { get; }
}

public sealed class RateRow
{
    public RateRow(RateDto rate)
    {
        Source = rate;
        Name = rate.Name;
        Price = rate.PricePerHour;
        Minimum = rate.MinimumMinutes;
        Block = rate.BillingBlockMinutes;
        Status = rate.Active ? "Activa" : "Inactiva";
    }

    public RateDto Source { get; }
    public string Name { get; }
    public decimal Price { get; }
    public int Minimum { get; }
    public int Block { get; }
    public string Status { get; }
}

public sealed class PackageRow
{
    public PackageRow(TimePackageDto package)
    {
        Source = package;
        Name = package.Name;
        Minutes = package.Minutes;
        Bonus = package.BonusMinutes;
        Price = package.Price;
        Status = package.Active ? "Activo" : "Inactivo";
    }

    public TimePackageDto Source { get; }
    public string Name { get; }
    public int Minutes { get; }
    public int Bonus { get; }
    public decimal Price { get; }
    public string Status { get; }
}

public sealed class ZoneRow
{
    public ZoneRow(ZoneDto zone)
    {
        Source = zone;
        Name = zone.Name;
        Color = zone.Color;
        SortOrder = zone.SortOrder;
        Status = zone.Active ? "Activa" : "Inactiva";
    }

    public ZoneDto Source { get; }
    public string Name { get; }
    public string Color { get; }
    public int SortOrder { get; }
    public string Status { get; }
}

// ================= Diálogos =================
public sealed class ProductDialog : FormDialog
{
    private readonly TextBox _sku;
    private readonly TextBox _name;
    private readonly ComboBox _category;
    private readonly TextBox _price;
    private readonly TextBox _cost;
    private readonly TextBox _stock;
    private readonly TextBox _minStock;
    private readonly TextBox _unit;
    private readonly TextBox _tax;
    private readonly TextBox _points;
    private readonly TextBox _promo;
    private readonly CheckBox _service;
    private readonly CheckBox _active;

    public SaveProductRequest? Result { get; private set; }

    public ProductDialog(List<CategoryDto> categories, ProductDto? product = null)
        : base(product is null ? "Nuevo producto" : $"Editar {product.Name}",
            "El precio se escribe con IVA incluido. El stock solo aplica a productos físicos.")
    {
        _sku = Add(new TextBox { Text = product?.Sku ?? string.Empty }, "Código / SKU");
        _name = Add(new TextBox { Text = product?.Name ?? string.Empty }, "Nombre del producto");

        var categoryOptions = new List<Option<int?>> { new(null, "Sin categoría") };
        categoryOptions.AddRange(categories.Where(c => c.Active).OrderBy(c => c.Name)
            .Select(c => new Option<int?>(c.Id, c.Name)));
        _category = AddCombo("Categoría", categoryOptions);
        if (product?.CategoryId is int categoryId)
        {
            var option = categoryOptions.FirstOrDefault(o => o.Value == categoryId);
            if (option is not null) _category.SelectedItem = option;
        }

        _price = Add(new TextBox { Text = Money(product?.Price) }, "Precio de venta (USD, IVA incluido)");
        _cost = Add(new TextBox { Text = Money(product?.Cost) }, "Costo (USD)");
        _stock = AddStepper(new TextBox { Text = (product?.Stock ?? 0).ToString("0.##") }, "Stock actual");
        _minStock = AddStepper(new TextBox { Text = (product?.MinStock ?? 0).ToString("0.##") },
            "Stock mínimo para alerta");
        _unit = Add(new TextBox { Text = product?.Unit ?? "und" }, "Unidad de medida");
        _tax = Add(new TextBox { Text = (product?.TaxRate ?? 16m).ToString("0.##") }, "IVA (%)");
        _points = AddStepper(new TextBox { Text = (product?.PointsPrice ?? 0).ToString("N0") },
            "Precio en puntos (0 = no canjeable)", step: 10m, boxWidth: 60);
        _promo = Add(new TextBox { Text = product?.PromoLabel ?? string.Empty }, "Etiqueta promocional (opcional)");

        _service = AddCheck("Es un servicio (no controla inventario)", product?.IsService ?? false);
        _active = AddCheck("Producto activo", product?.Active ?? true);
    }

    private static string Money(decimal? value) => (value ?? 0).ToString("N2", CultureInfo.CurrentCulture);

    protected override void OnAccept()
    {
        if (string.IsNullOrWhiteSpace(_name.Text))
            throw new InvalidOperationException("Indique el nombre del producto.");

        var sku = string.IsNullOrWhiteSpace(_sku.Text)
            ? $"SKU-{DateTime.Now:HHmmss}"
            : _sku.Text.Trim();

        var categoryId = (_category.SelectedItem as Option<int?>)?.Value;
        var price = ParseDecimal(_price, "Precio", 0.01m);
        var cost = ParseDecimal(_cost, "Costo");
        var stock = ParseDecimal(_stock, "Stock");
        var minStock = ParseDecimal(_minStock, "Stock mínimo");
        var tax = ParseDecimal(_tax, "IVA");

        var points = int.TryParse(_points.Text, out var parsedPoints) ? Math.Max(0, parsedPoints) : 0;
        Result = new SaveProductRequest(sku, _name.Text.Trim(), categoryId, price, cost, stock, minStock,
            string.IsNullOrWhiteSpace(_unit.Text) ? "und" : _unit.Text.Trim(),
            _service.IsChecked == true, tax, _active.IsChecked == true,
            points, string.IsNullOrWhiteSpace(_promo.Text) ? null : _promo.Text.Trim());

        base.OnAccept();
    }
}

public sealed class CategoryDialog : FormDialog
{
    private readonly TextBox _name;
    private readonly TextBox _color;
    private readonly TextBox _sort;
    private readonly CheckBox _active;

    public SaveCategoryRequest? Result { get; private set; }

    public CategoryDialog(CategoryDto? category = null)
        : base(category is null ? "Nueva categoría" : "Editar categoría")
    {
        _name = Add(new TextBox { Text = category?.Name ?? string.Empty }, "Nombre");
        _color = Add(new TextBox { Text = category?.Color ?? "#22D3EE" }, "Color (hexadecimal)");
        _sort = AddStepper(new TextBox { Text = (category?.SortOrder ?? 0).ToString() }, "Orden", boxWidth: 50);
        _active = AddCheck("Categoría activa", category?.Active ?? true);
    }

    protected override void OnAccept()
    {
        if (string.IsNullOrWhiteSpace(_name.Text))
            throw new InvalidOperationException("Indique el nombre de la categoría.");

        Result = new SaveCategoryRequest(_name.Text.Trim(),
            string.IsNullOrWhiteSpace(_color.Text) ? "#22D3EE" : _color.Text.Trim(),
            ParseInt(_sort, "Orden"), _active.IsChecked == true);
        base.OnAccept();
    }
}

public sealed class RateDialog : FormDialog
{
    private readonly TextBox _name;
    private readonly TextBox _price;
    private readonly TextBox _minimum;
    private readonly TextBox _block;
    private readonly CheckBox _active;

    public SaveRateRequest? Result { get; private set; }

    public RateDialog(RateDto? rate = null)
        : base(rate is null ? "Nueva tarifa" : "Editar tarifa", "El cobro se calcula por minuto y se redondea al bloque.")
    {
        _name = Add(new TextBox { Text = rate?.Name ?? string.Empty }, "Nombre");
        _price = Add(new TextBox { Text = (rate?.PricePerHour ?? 1m).ToString("N2", CultureInfo.CurrentCulture) }, "Precio por hora (USD)");
        _minimum = AddStepper(new TextBox
            {
                Text = Math.Max(rate?.MinimumMinutes ?? TimeRules.MinimumMinutes, TimeRules.MinimumMinutes).ToString()
            },
            "Minutos mínimos", step: 30m, minimum: TimeRules.MinimumMinutes);
        _block = AddStepper(new TextBox { Text = (rate?.BillingBlockMinutes ?? 1).ToString() },
            "Bloque de cobro (minutos)", minimum: 1m);
        _active = AddCheck("Tarifa activa", rate?.Active ?? true);
    }

    protected override void OnAccept()
    {
        if (string.IsNullOrWhiteSpace(_name.Text))
            throw new InvalidOperationException("Indique el nombre de la tarifa.");

        Result = new SaveRateRequest(_name.Text.Trim(),
            ParseDecimal(_price, "Precio por hora", 0.01m),
            ParseInt(_minimum, "Minutos mínimos", TimeRules.MinimumMinutes),
            ParseInt(_block, "Bloque de cobro", 1),
            _active.IsChecked == true);
        base.OnAccept();
    }
}

public sealed class PackageDialog : FormDialog
{
    private readonly TextBox _name;
    private readonly TextBox _price;
    private readonly CheckBox _active;

    public SaveTimePackageRequest? Result { get; private set; }

    public PackageDialog(TimePackageDto? package = null)
        : base(package is null ? "Nuevo paquete" : "Editar paquete")
    {
        _name = Add(new TextBox { Text = package?.Name ?? "30 minutos" }, "Nombre");
        Add(new TextBox
        {
            Text = TimeRules.ExtensionMinutes.ToString(),
            IsReadOnly = true
        }, $"Minutos incluidos (bloque único de {TimeRules.ExtensionMinutes} min)");
        AddNote("Cada vez que el cliente adquiera más tiempo se agregará exactamente esta misma cantidad.");
        _price = Add(new TextBox { Text = (package?.Price ?? 0.50m).ToString("N2", CultureInfo.CurrentCulture) }, "Precio (USD)");
        _active = AddCheck("Paquete activo", package?.Active ?? true);
    }

    protected override void OnAccept()
    {
        if (string.IsNullOrWhiteSpace(_name.Text))
            throw new InvalidOperationException("Indique el nombre del paquete.");

        Result = new SaveTimePackageRequest(_name.Text.Trim(),
            TimeRules.ExtensionMinutes, 0,
            ParseDecimal(_price, "Precio", 0.01m),
            _active.IsChecked == true);
        base.OnAccept();
    }
}

public sealed class ZoneDialog : FormDialog
{
    private readonly TextBox _name;
    private readonly TextBox _color;
    private readonly TextBox _sort;
    private readonly CheckBox _active;

    public SaveZoneRequest? Result { get; private set; }

    public ZoneDialog(ZoneDto? zone = null)
        : base(zone is null ? "Nueva zona" : "Editar zona")
    {
        _name = Add(new TextBox { Text = zone?.Name ?? string.Empty }, "Nombre");
        _color = Add(new TextBox { Text = zone?.Color ?? "#3B82F6" }, "Color (hexadecimal)");
        _sort = AddStepper(new TextBox { Text = (zone?.SortOrder ?? 0).ToString() }, "Orden", boxWidth: 50);
        _active = AddCheck("Zona activa", zone?.Active ?? true);
    }

    protected override void OnAccept()
    {
        if (string.IsNullOrWhiteSpace(_name.Text))
            throw new InvalidOperationException("Indique el nombre de la zona.");

        Result = new SaveZoneRequest(_name.Text.Trim(),
            string.IsNullOrWhiteSpace(_color.Text) ? "#3B82F6" : _color.Text.Trim(),
            ParseInt(_sort, "Orden"), _active.IsChecked == true);
        base.OnAccept();
    }
}
