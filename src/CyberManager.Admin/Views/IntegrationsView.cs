using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CyberManager.Shared;
using CyberManager.Shared.Dtos;

namespace CyberManager.Admin.Views;

/// <summary>
/// Operación de los módulos incorporados de CyberPlanet. No duplica catálogo,
/// clientes ni ventas: solo gestiona los flujos que no existían en CyberManager.
/// </summary>
public sealed class IntegrationsView : UserControl, IRefreshable
{
    private readonly DataGrid _orders = Kit.Table(
        Kit.Col("Pedido", nameof(StoreOrderRow.Number), 110),
        Kit.Col("Cliente", nameof(StoreOrderRow.Customer), 170),
        Kit.Col("Productos", nameof(StoreOrderRow.Items)),
        Kit.Col("Total", nameof(StoreOrderRow.Total), 90, "{0:N2}"),
        Kit.Col("Puntos", nameof(StoreOrderRow.Points), 80),
        Kit.Col("Estado", nameof(StoreOrderRow.Status), 100),
        Kit.Col("Creado", nameof(StoreOrderRow.Created), 130));

    private readonly DataGrid _cards = Kit.Table(
        Kit.Col("Etiqueta", nameof(PinCardRow.Label), 130),
        Kit.Col("Código", nameof(PinCardRow.Code), 100),
        Kit.Col("Minutos", nameof(PinCardRow.Minutes), 90),
        Kit.Col("Crédito", nameof(PinCardRow.Credit), 90, "{0:N2}"),
        Kit.Col("Cliente", nameof(PinCardRow.Customer), 160),
        Kit.Col("Estado", nameof(PinCardRow.Status), 100),
        Kit.Col("Creado", nameof(PinCardRow.Created), 130));

    private readonly DataGrid _profiles = Kit.Table(
        Kit.Col("Perfil", nameof(HotspotProfileRow.Name), 180),
        Kit.Col("Minutos", nameof(HotspotProfileRow.Minutes), 90),
        Kit.Col("Velocidad", nameof(HotspotProfileRow.Speed), 120),
        Kit.Col("Estado", nameof(HotspotProfileRow.Status), 90));

    private readonly DataGrid _vouchers = Kit.Table(
        Kit.Col("Voucher", nameof(HotspotVoucherRow.Label), 130),
        Kit.Col("Código", nameof(HotspotVoucherRow.Code), 100),
        Kit.Col("Perfil", nameof(HotspotVoucherRow.Profile), 150),
        Kit.Col("Vence", nameof(HotspotVoucherRow.Expires), 130),
        Kit.Col("Estado", nameof(HotspotVoucherRow.Status), 100));

    private readonly DataGrid _sessions = Kit.Table(
        Kit.Col("Sesión", nameof(HotspotSessionRow.Id), 80),
        Kit.Col("Voucher", nameof(HotspotSessionRow.Voucher), 130),
        Kit.Col("Cliente", nameof(HotspotSessionRow.Customer), 160),
        Kit.Col("MAC", nameof(HotspotSessionRow.Mac), 160),
        Kit.Col("Termina", nameof(HotspotSessionRow.Ends), 130),
        Kit.Col("Estado", nameof(HotspotSessionRow.Status), 100));

    private readonly DataGrid _prints = Kit.Table(
        Kit.Col("Trabajo", nameof(PrintJobRow.Id), 80),
        Kit.Col("Equipo", nameof(PrintJobRow.Station), 150),
        Kit.Col("Archivo", nameof(PrintJobRow.FileName), 190),
        Kit.Col("Páginas", nameof(PrintJobRow.Pages), 80),
        Kit.Col("Copias", nameof(PrintJobRow.Copies), 70),
        Kit.Col("Costo", nameof(PrintJobRow.Cost), 80, "{0:N2}"),
        Kit.Col("Estado", nameof(PrintJobRow.Status), 100),
        Kit.Col("Creado", nameof(PrintJobRow.Created), 130));

    private readonly CheckBox _storeEnabled = new() { Content = "Tienda web (portal del cliente)" };
    private readonly CheckBox _hotspotEnabled = new() { Content = "Hotspot Wi-Fi" };
    private readonly CheckBox _printEnabled = new() { Content = "Aprobación de impresiones" };
    private readonly TextBox _pointsPerUsd = new();
    private readonly TextBox _earnPercent = new();

    public IntegrationsView()
    {
        var tabs = new TabControl { Margin = new Thickness(0, 4, 0, 0) };
        tabs.Items.Add(new TabItem
        {
            Header = "Tienda web",
            Content = Section("Pedidos de la tienda",
                "Los pedidos se aprueban aquí y se convierten en ventas reales de CyberManager.",
                _orders,
                Kit.Button("Aprobar", "SuccessButton", ApproveOrder),
                Kit.Button("Rechazar", "DangerButton", RejectOrder),
                Kit.Button("Actualizar", "GhostButton", () => _ = Ui.Run(RefreshAsync)))
        });
        tabs.Items.Add(new TabItem
        {
            Header = "Tarjetas PIN",
            Content = Section("Tarjetas prepagas",
                "Los códigos se guardan con hash; el saldo y los minutos van a la cuenta del cliente.",
                _cards,
                Kit.Button("Generar", "PrimaryButton", GenerateCards),
                Kit.Button("Desactivar", "DangerButton", DisableCard),
                Kit.Button("Actualizar", "GhostButton", () => _ = Ui.Run(RefreshAsync)))
        });
        tabs.Items.Add(new TabItem
        {
            Header = "Hotspot",
            Content = HotspotTab()
        });
        tabs.Items.Add(new TabItem
        {
            Header = "Impresión",
            Content = Section("Cola de impresión",
                "El archivo solo puede descargarse después de aprobar el trabajo.",
                _prints,
                Kit.Button("Aprobar", "SuccessButton", () => DecidePrint(true)),
                Kit.Button("Rechazar", "DangerButton", () => DecidePrint(false)),
                Kit.Button("Actualizar", "GhostButton", () => _ = Ui.Run(RefreshAsync)))
        });
        tabs.Items.Add(new TabItem
        {
            Header = "Configuración",
            Content = ConfigTab()
        });

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.Children.Add(Kit.PageHeader("Integraciones",
            "Tienda web, puntos, PIN, Wi-Fi e impresión controlada, sobre la base existente del sistema."));
        Grid.SetRow(tabs, 1);
        root.Children.Add(tabs);
        Content = root;
    }

    private static UIElement Section(string title, string subtitle, DataGrid grid, params Button[] buttons)
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = title, Style = Kit.Style("H2") });
        text.Children.Add(Kit.Muted(subtitle));
        header.Children.Add(text);
        var actions = Kit.HStack(8, buttons);
        actions.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(actions, 1);
        header.Children.Add(actions);
        root.Children.Add(header);

        Grid.SetRow(grid, 1);
        root.Children.Add(grid);
        return root;
    }

    private UIElement HotspotTab()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.Children.Add(new TextBlock
        {
            Text = "Wi-Fi de corta duración",
            Style = Kit.Style("H2"),
            VerticalAlignment = VerticalAlignment.Center
        });
        var actions = Kit.HStack(8,
            Kit.Button("Perfil", "GhostButton", SaveProfile),
            Kit.Button("Generar vouchers", "PrimaryButton", GenerateVouchers),
            Kit.Button("Cerrar sesión", "DangerButton", EndSession),
            Kit.Button("Actualizar", "GhostButton", () => _ = Ui.Run(RefreshAsync)));
        Grid.SetColumn(actions, 1);
        header.Children.Add(actions);
        root.Children.Add(header);

        AddGrid(root, _profiles, 1, "Perfiles");
        AddGrid(root, _vouchers, 2, "Vouchers");
        AddGrid(root, _sessions, 3, "Sesiones activas");
        return root;
    }

    private static void AddGrid(Grid parent, DataGrid grid, int row, string label)
    {
        var box = new Grid();
        box.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        box.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        box.Children.Add(new TextBlock
        {
            Text = label,
            Style = Kit.Style("Label"),
            Margin = new Thickness(0, 4, 0, 4)
        });
        Grid.SetRow(grid, 1);
        box.Children.Add(grid);
        Grid.SetRow(box, row);
        parent.Children.Add(box);
    }

    private UIElement ConfigTab()
    {
        var card = new StackPanel();
        card.Children.Add(new TextBlock { Text = "Módulos", Style = Kit.Style("H2") });
        card.Children.Add(Kit.Muted("Los módulos nuevos están desactivados hasta que los habilite aquí."));
        card.Children.Add(_storeEnabled);
        card.Children.Add(_hotspotEnabled);
        card.Children.Add(_printEnabled);

        var points = new Grid { Margin = new Thickness(0, 16, 0, 0) };
        points.ColumnDefinitions.Add(new ColumnDefinition());
        points.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        points.ColumnDefinitions.Add(new ColumnDefinition());
        var left = new StackPanel();
        left.Children.Add(new TextBlock { Text = "Puntos por USD", Style = Kit.Style("Label") });
        left.Children.Add(_pointsPerUsd);
        var right = new StackPanel();
        right.Children.Add(new TextBlock { Text = "Retorno en ventas (%)", Style = Kit.Style("Label") });
        right.Children.Add(_earnPercent);
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 2);
        points.Children.Add(left);
        points.Children.Add(right);
        card.Children.Add(points);

        var save = Kit.Button("Guardar configuración", "PrimaryButton", SaveConfig, 220);
        save.HorizontalAlignment = HorizontalAlignment.Left;
        save.Margin = new Thickness(0, 16, 0, 0);
        card.Children.Add(save);
        return card;
    }

    private void SaveConfig()
    {
        var points = decimal.TryParse(_pointsPerUsd.Text.Trim(), NumberStyles.Number,
            CultureInfo.CurrentCulture, out var parsedPoints) ? Math.Max(1m, parsedPoints) : 100m;
        var earn = decimal.TryParse(_earnPercent.Text.Trim(), NumberStyles.Number,
            CultureInfo.CurrentCulture, out var parsedEarn) ? Math.Max(0m, parsedEarn) : 0m;
        var values = new Dictionary<string, string>
        {
            ["StoreEnabled"] = _storeEnabled.IsChecked == true ? "true" : "false",
            ["HotspotEnabled"] = _hotspotEnabled.IsChecked == true ? "true" : "false",
            ["PrintApprovalEnabled"] = _printEnabled.IsChecked == true ? "true" : "false",
            ["PointsPerUsd"] = points.ToString(CultureInfo.InvariantCulture),
            ["LoyaltyEarnPercent"] = earn.ToString(CultureInfo.InvariantCulture)
        };
        _ = Ui.Run(async () =>
        {
            await App.Api.SaveSettingsAsync(values);
            Ui.Info("Configuración guardada.");
        }, "No se pudo guardar la configuración");
    }

    public async Task RefreshAsync()
    {
        var settings = await App.Api.SettingsAsync();
        _storeEnabled.IsChecked = settings.TryGetValue("StoreEnabled", out var store) && store == "true";
        _hotspotEnabled.IsChecked = settings.TryGetValue("HotspotEnabled", out var hotspot) && hotspot == "true";
        _printEnabled.IsChecked = settings.TryGetValue("PrintApprovalEnabled", out var print) && print == "true";
        _pointsPerUsd.Text = settings.GetValueOrDefault("PointsPerUsd", "100");
        _earnPercent.Text = settings.GetValueOrDefault("LoyaltyEarnPercent", "2");

        var orders = await App.Api.StoreOrdersAsync();
        _orders.ItemsSource = orders.Select(o => new StoreOrderRow(o)).ToList();

        var cards = await App.Api.PinCardsAsync();
        _cards.ItemsSource = cards.Select(c => new PinCardRow(c)).ToList();

        var profiles = await App.Api.HotspotProfilesAsync();
        _profiles.ItemsSource = profiles.Select(p => new HotspotProfileRow(p)).ToList();

        var vouchers = await App.Api.HotspotVouchersAsync();
        _vouchers.ItemsSource = vouchers.Select(v => new HotspotVoucherRow(v)).ToList();

        var sessions = await App.Api.HotspotSessionsAsync();
        _sessions.ItemsSource = sessions.Select(s => new HotspotSessionRow(s)).ToList();

        var prints = await App.Api.PrintJobsAsync();
        _prints.ItemsSource = prints.Select(j => new PrintJobRow(j)).ToList();
    }

    private void ApproveOrder()
    {
        if (_orders.SelectedItem is not StoreOrderRow row) return;
        _ = Ui.Run(async () =>
        {
            await App.Api.ApproveStoreOrderAsync(row.Source.Id);
            await RefreshAsync();
            Ui.Info($"Pedido {row.Number} aprobado y convertido en venta.");
        }, "No se pudo aprobar el pedido");
    }

    private void RejectOrder()
    {
        if (_orders.SelectedItem is not StoreOrderRow row) return;
        var dialog = new ReasonDialog("Rechazar pedido", $"Pedido {row.Number}");
        if (dialog.ShowDialog() != true) return;
        _ = Ui.Run(async () =>
        {
            await App.Api.RejectStoreOrderAsync(row.Source.Id, dialog.Reason);
            await RefreshAsync();
        }, "No se pudo rechazar el pedido");
    }

    private void GenerateCards()
    {
        _ = Ui.Run(async () =>
        {
            var products = await App.Api.ProductsAsync();
            var dialog = new GeneratePinCardsDialog(products) { Owner = Window.GetWindow(this) };
            if (dialog.ShowDialog() != true || dialog.Result is null) return;
            var codes = await App.Api.GeneratePinCardsAsync(dialog.Result);
            await RefreshAsync();
            Ui.Info("Tarjetas generadas:\n" + string.Join("\n", codes.Codes));
        }, "No se pudieron generar las tarjetas PIN");
    }

    private void DisableCard()
    {
        if (_cards.SelectedItem is not PinCardRow row) return;
        _ = Ui.Run(async () =>
        {
            await App.Api.DisablePinCardAsync(row.Source.Id);
            await RefreshAsync();
        }, "No se pudo desactivar la tarjeta");
    }

    private void SaveProfile()
    {
        var dialog = new HotspotProfileDialog(null) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() != true || dialog.Result is null) return;
        _ = Ui.Run(async () =>
        {
            await App.Api.SaveHotspotProfileAsync(null, dialog.Result);
            await RefreshAsync();
        }, "No se pudo guardar el perfil Wi-Fi");
    }

    private void GenerateVouchers()
    {
        _ = Ui.Run(async () =>
        {
            var profiles = (await App.Api.HotspotProfilesAsync()).Where(p => p.Active).ToList();
            if (profiles.Count == 0)
            {
                Ui.Info("Cree primero un perfil Wi-Fi.");
                return;
            }
            var products = await App.Api.ProductsAsync();
            var dialog = new GenerateVouchersDialog(profiles, products) { Owner = Window.GetWindow(this) };
            if (dialog.ShowDialog() != true || dialog.Result is null) return;
            var codes = await App.Api.GenerateHotspotVouchersAsync(dialog.Result);
            await RefreshAsync();
            Ui.Info("Vouchers generados:\n" + string.Join("\n", codes.Codes));
        }, "No se pudieron generar los vouchers");
    }

    private void EndSession()
    {
        if (_sessions.SelectedItem is not HotspotSessionRow row) return;
        _ = Ui.Run(async () =>
        {
            await App.Api.EndHotspotSessionAsync(row.Source.Id, HotspotSessionStatus.Ended);
            await RefreshAsync();
        }, "No se pudo cerrar la sesión Wi-Fi");
    }

    private void DecidePrint(bool approve)
    {
        if (_prints.SelectedItem is not PrintJobRow row) return;
        string? reason = null;
        if (!approve)
        {
            var dialog = new ReasonDialog("Rechazar impresión", row.FileName);
            if (dialog.ShowDialog() != true) return;
            reason = dialog.Reason;
        }
        _ = Ui.Run(async () =>
        {
            await App.Api.DecidePrintJobAsync(row.Source.Id, approve, reason);
            await RefreshAsync();
        }, "No se pudo resolver la impresión");
    }
}

// ===================== Filas =====================

public sealed class StoreOrderRow
{
    public StoreOrderRow(StoreOrderDto o)
    {
        Source = o;
        Number = o.Number;
        Customer = o.CustomerName ?? "—";
        Items = string.Join(", ", o.Items.Select(i => $"{i.Description} ×{i.Quantity:N0}"));
        Total = o.Total;
        Points = o.PointsUsed;
        Status = o.Status.ToString();
        Created = o.CreatedUtc.ToLocalTime().ToString("dd/MM HH:mm");
    }

    public StoreOrderDto Source { get; }
    public string Number { get; }
    public string Customer { get; }
    public string Items { get; }
    public decimal Total { get; }
    public int Points { get; }
    public string Status { get; }
    public string Created { get; }
}

public sealed class PinCardRow
{
    public PinCardRow(PinCardDto c)
    {
        Source = c;
        Label = c.Label;
        Code = c.Last4 is null ? "—" : $"••••{c.Last4}";
        Minutes = c.Minutes;
        Credit = c.CreditUsd;
        Customer = c.CustomerId?.ToString() ?? "—";
        Status = c.Status.ToString();
        Created = c.CreatedUtc.ToLocalTime().ToString("dd/MM HH:mm");
    }

    public PinCardDto Source { get; }
    public string Label { get; }
    public string Code { get; }
    public int Minutes { get; }
    public decimal Credit { get; }
    public string Customer { get; }
    public string Status { get; }
    public string Created { get; }
}

public sealed class HotspotProfileRow
{
    public HotspotProfileRow(HotspotProfileDto p)
    {
        Source = p;
        Name = p.Name;
        Minutes = p.Minutes;
        Speed = p.SpeedLimitKbps?.ToString() ?? "Sin límite";
        Status = p.Active ? "Activo" : "Inactivo";
    }

    public HotspotProfileDto Source { get; }
    public string Name { get; }
    public int Minutes { get; }
    public string Speed { get; }
    public string Status { get; }
}

public sealed class HotspotVoucherRow
{
    public HotspotVoucherRow(HotspotVoucherDto v)
    {
        Source = v;
        Label = v.Label;
        Code = v.Last4 is null ? "—" : $"••••{v.Last4}";
        Profile = v.ProfileName;
        Expires = v.ExpiresUtc?.ToLocalTime().ToString("dd/MM HH:mm") ?? "Sin vencimiento";
        Status = v.Status.ToString();
    }

    public HotspotVoucherDto Source { get; }
    public string Label { get; }
    public string Code { get; }
    public string Profile { get; }
    public string Expires { get; }
    public string Status { get; }
}

public sealed class HotspotSessionRow
{
    public HotspotSessionRow(HotspotSessionDto s)
    {
        Source = s;
        Id = s.Id;
        Voucher = s.VoucherLabel;
        Customer = s.CustomerName ?? "—";
        Mac = string.IsNullOrWhiteSpace(s.MacAddress) ? "—" : s.MacAddress;
        Ends = s.EndsUtc.ToLocalTime().ToString("dd/MM HH:mm");
        Status = s.Status.ToString();
    }

    public HotspotSessionDto Source { get; }
    public int Id { get; }
    public string Voucher { get; }
    public string Customer { get; }
    public string Mac { get; }
    public string Ends { get; }
    public string Status { get; }
}

public sealed class PrintJobRow
{
    public PrintJobRow(PrintJobDto j)
    {
        Source = j;
        Id = j.Id;
        Station = j.StationName ?? "—";
        FileName = j.FileName;
        Pages = j.Pages;
        Copies = j.Copies;
        Cost = j.Cost;
        Status = j.Status.ToString();
        Created = j.CreatedUtc.ToLocalTime().ToString("dd/MM HH:mm");
    }

    public PrintJobDto Source { get; }
    public int Id { get; }
    public string Station { get; }
    public string FileName { get; }
    public int Pages { get; }
    public int Copies { get; }
    public decimal Cost { get; }
    public string Status { get; }
    public string Created { get; }
}

// ===================== Diálogos =====================

public sealed class ReasonDialog : FormDialog
{
    private readonly TextBox _reason;
    public string? Reason { get; private set; }

    public ReasonDialog(string title, string target)
        : base(title, $"Motivo opcional para «{target}».")
    {
        _reason = Add(new TextBox(), "Motivo");
    }

    protected override void OnAccept()
    {
        Reason = string.IsNullOrWhiteSpace(_reason.Text) ? null : _reason.Text.Trim();
        base.OnAccept();
    }
}

public sealed class GeneratePinCardsDialog : FormDialog
{
    private readonly TextBox _count;
    private readonly TextBox _minutes;
    private readonly TextBox _credit;
    private readonly ComboBox _product;
    private readonly TextBox _prefix;

    public GeneratePinCardsRequest? Result { get; private set; }

    public GeneratePinCardsDialog(List<ProductDto> products)
        : base("Generar tarjetas PIN", "Se muestran los códigos una sola vez; guárdelos antes de cerrar.")
    {
        var options = new List<Option<int?>> { new(null, "Sin producto asociado") };
        options.AddRange(products.Where(p => p.Active).OrderBy(p => p.Name)
            .Select(p => new Option<int?>(p.Id, p.Name)));
        _product = AddCombo("Producto que controla el stock (opcional)", options);

        _count = Add(new TextBox { Text = "10" }, "Cantidad");
        _minutes = Add(new TextBox { Text = "60" }, "Minutos por tarjeta");
        _credit = Add(new TextBox { Text = "0" }, "Crédito USD por tarjeta");
        _prefix = Add(new TextBox { Text = "PIN" }, "Prefijo de la etiqueta");
    }

    protected override void OnAccept()
    {
        var count = ParseInt(_count, "Cantidad", 1);
        var minutes = ParseInt(_minutes, "Minutos", 0);
        var credit = ParseDecimal(_credit, "Crédito");
        Result = new GeneratePinCardsRequest(count, minutes, credit,
            (_product.SelectedItem as Option<int?>)?.Value,
            string.IsNullOrWhiteSpace(_prefix.Text) ? null : _prefix.Text.Trim());
        base.OnAccept();
    }
}

public sealed class HotspotProfileDialog : FormDialog
{
    private readonly TextBox _name;
    private readonly TextBox _minutes;
    private readonly TextBox _speed;
    private readonly CheckBox _active;

    public SaveHotspotProfileRequest? Result { get; private set; }

    public HotspotProfileDialog(HotspotProfileDto? profile)
        : base(profile is null ? "Nuevo perfil Wi-Fi" : $"Editar {profile.Name}",
            "Perfil de acceso usado por los vouchers del portal cautivo.")
    {
        _name = Add(new TextBox { Text = profile?.Name ?? string.Empty }, "Nombre del perfil");
        _minutes = Add(new TextBox { Text = (profile?.Minutes ?? 60).ToString(CultureInfo.InvariantCulture) },
            "Minutos de conexión");
        _speed = Add(new TextBox { Text = profile?.SpeedLimitKbps?.ToString() ?? string.Empty },
            "Límite de velocidad Kbps (vacío = sin límite)");
        _active = AddCheck("Perfil activo", profile?.Active ?? true);
    }

    protected override void OnAccept()
    {
        if (string.IsNullOrWhiteSpace(_name.Text))
            throw new InvalidOperationException("Indique el nombre del perfil.");
        var speed = int.TryParse(_speed.Text.Trim(), out var parsed) && parsed > 0 ? parsed : (int?)null;
        Result = new SaveHotspotProfileRequest(_name.Text.Trim(), ParseInt(_minutes, "Minutos", 1),
            speed, _active.IsChecked == true);
        base.OnAccept();
    }
}

public sealed class GenerateVouchersDialog : FormDialog
{
    private readonly ComboBox _profile;
    private readonly ComboBox _product;
    private readonly TextBox _count;
    private readonly TextBox _days;
    private readonly TextBox _prefix;

    public GenerateHotspotVouchersRequest? Result { get; private set; }

    public GenerateVouchersDialog(List<HotspotProfileDto> profiles, List<ProductDto> products)
        : base("Generar vouchers Wi-Fi", "Los códigos se muestran una sola vez.")
    {
        var profileOptions = profiles.OrderBy(p => p.Name)
            .Select(p => new Option<int>(p.Id, $"{p.Name} · {p.Minutes} min")).ToList();
        _profile = AddCombo("Perfil", profileOptions);

        var productOptions = new List<Option<int?>> { new(null, "Sin producto asociado") };
        productOptions.AddRange(products.Where(p => p.Active).OrderBy(p => p.Name)
            .Select(p => new Option<int?>(p.Id, p.Name)));
        _product = AddCombo("Producto que controla el stock (opcional)", productOptions);

        _count = Add(new TextBox { Text = "10" }, "Cantidad");
        _days = Add(new TextBox { Text = "7" }, "Vigencia en días (0 = sin vencimiento)");
        _prefix = Add(new TextBox { Text = "WIFI" }, "Prefijo de la etiqueta");
    }

    protected override void OnAccept()
    {
        var profile = (_profile.SelectedItem as Option<int>)?.Value
                      ?? throw new InvalidOperationException("Seleccione un perfil.");
        var days = ParseInt(_days, "Vigencia", 0);
        Result = new GenerateHotspotVouchersRequest(
            ParseInt(_count, "Cantidad", 1),
            profile,
            (_product.SelectedItem as Option<int?>)?.Value,
            days > 0 ? days : null,
            string.IsNullOrWhiteSpace(_prefix.Text) ? null : _prefix.Text.Trim());
        base.OnAccept();
    }
}
