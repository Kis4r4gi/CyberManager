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
        Kit.Col("Zona", nameof(HotspotSessionRow.Zone), 120),
        Kit.Col("Voucher", nameof(HotspotSessionRow.Voucher), 130),
        Kit.Col("Cliente", nameof(HotspotSessionRow.Customer), 160),
        Kit.Col("MAC", nameof(HotspotSessionRow.Mac), 160),
        Kit.Col("Termina", nameof(HotspotSessionRow.Ends), 130),
        Kit.Col("Estado", nameof(HotspotSessionRow.Status), 100));

    private readonly DataGrid _zones = Kit.Table(
        Kit.Col("Zona", nameof(HotspotZoneRow.Name), 180),
        Kit.Col("SSID", nameof(HotspotZoneRow.Ssid), 130),
        Kit.Col("Red", nameof(HotspotZoneRow.Network), 160),
        Kit.Col("Controlador", nameof(HotspotZoneRow.Controller), 150),
        Kit.Col("Sesiones", nameof(HotspotZoneRow.Sessions), 90),
        Kit.Col("Prueba gratis", nameof(HotspotZoneRow.FreeTrial), 105),
        Kit.Col("Estado", nameof(HotspotZoneRow.Status), 100));

    private readonly TextBlock _zoneSummary = new() { Style = Kit.Style("Muted"), TextWrapping = TextWrapping.Wrap };
    private readonly CheckBox _hotspotModuleSwitch = new() { Content = "Módulo de zona WiFi activado" };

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
            Header = "Zonas WiFi",
            Content = ZonesTab()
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

    private bool _loadingZones;

    private UIElement ZonesTab()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var header = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var title = new StackPanel();
        title.Children.Add(new TextBlock
        {
            Text = "Control de zona WiFi",
            Style = Kit.Style("H2"),
            VerticalAlignment = VerticalAlignment.Center
        });
        title.Children.Add(Kit.Muted(
            "Red, portal cautivo, pruebas gratuitas y control del router. " +
            "En modo solo sesión el tiempo se controla aquí, pero el router no corta el tráfico."));
        header.Children.Add(title);
        var actions = Kit.HStack(8,
            Kit.Button("Nueva zona", "PrimaryButton", () => EditZone(null)),
            Kit.Button("Editar", "GhostButton", EditSelectedZone),
            Kit.Button("Prueba gratis", "GhostButton", EditFreeTrial),
            Kit.Button("Activar / desactivar", "GhostButton", ToggleZone),
            Kit.Button("Probar conexión", "GhostButton", TestZone),
            Kit.Button("Eliminar", "DangerButton", DeleteZone),
            Kit.Button("Actualizar", "GhostButton", () => _ = Ui.Run(RefreshAsync)));
        actions.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(actions, 1);
        header.Children.Add(actions);
        root.Children.Add(header);

        var status = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        status.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        status.ColumnDefinitions.Add(new ColumnDefinition());
        _hotspotModuleSwitch.Margin = new Thickness(0, 0, 16, 0);
        _hotspotModuleSwitch.VerticalAlignment = VerticalAlignment.Center;
        _hotspotModuleSwitch.Click += (_, _) => ToggleHotspotModule();
        status.Children.Add(_hotspotModuleSwitch);
        Grid.SetColumn(_zoneSummary, 1);
        _zoneSummary.VerticalAlignment = VerticalAlignment.Center;
        status.Children.Add(_zoneSummary);
        Grid.SetRow(status, 1);
        root.Children.Add(status);

        Grid.SetRow(_zones, 2);
        root.Children.Add(_zones);

        var note = Kit.Muted(
            "El portal cautivo se abre en /hotspot. Los vouchers se venden desde Integraciones → Hotspot. " +
            "La prueba gratuita se habilita por zona y se concede una vez por dispositivo.");
        note.Margin = new Thickness(0, 8, 0, 0);
        Grid.SetRow(note, 3);
        root.Children.Add(note);
        return root;
    }

    private void ToggleHotspotModule()
    {
        if (_loadingZones) return;
        var enabled = _hotspotModuleSwitch.IsChecked == true;
        _ = Ui.Run(async () =>
        {
            await App.Api.SaveSettingsAsync(new Dictionary<string, string>
            {
                ["HotspotEnabled"] = enabled ? "true" : "false"
            });
            _hotspotEnabled.IsChecked = enabled;
            await RefreshAsync();
            Ui.Info(enabled
                ? "Módulo de zona WiFi activado. El portal /hotspot ya recibe conexiones."
                : "Módulo de zona WiFi desactivado. Se cerraron las sesiones abiertas.");
        }, "No se pudo cambiar el estado del módulo WiFi");
    }

    private void EditSelectedZone()
    {
        if (_zones.SelectedItem is not HotspotZoneRow row)
        {
            Ui.Info("Seleccione una zona WiFi en la lista.");
            return;
        }
        EditZone(row.Source);
    }

    private void EditZone(HotspotZoneDto? zone)
    {
        _ = Ui.Run(async () =>
        {
            var profiles = await App.Api.HotspotProfilesAsync();
            var dialog = new HotspotZoneDialog(zone, profiles) { Owner = Window.GetWindow(this) };
            if (dialog.ShowDialog() != true || dialog.Result is null) return;
            await App.Api.SaveHotspotZoneAsync(zone?.Id, dialog.Result);
            await RefreshAsync();
            Ui.Info(zone is null ? "Zona WiFi creada." : "Zona WiFi actualizada.");
        }, "No se pudo guardar la zona WiFi");
    }

    private void EditFreeTrial()
    {
        if (_zones.SelectedItem is not HotspotZoneRow row)
        {
            Ui.Info("Seleccione una zona WiFi en la lista.");
            return;
        }

        _ = Ui.Run(async () =>
        {
            var dialog = new HotspotFreeTrialDialog(row.Source)
            {
                Owner = Window.GetWindow(this)
            };
            if (dialog.ShowDialog() != true) return;

            await App.Api.SetHotspotZoneFreeTrialAsync(row.Source.Id,
                dialog.Enabled, dialog.Minutes);
            await RefreshAsync();
            Ui.Info(dialog.Enabled
                ? $"Prueba gratuita activada: cada dispositivo puede conectarse {dialog.Minutes} minutos " +
                  "una sola vez en esta zona."
                : "Prueba gratuita desactivada para esta zona.", "Prueba gratuita WiFi");
        }, "No se pudo cambiar la prueba gratuita");
    }

    private void ToggleZone()
    {
        if (_zones.SelectedItem is not HotspotZoneRow row)
        {
            Ui.Info("Seleccione una zona WiFi en la lista.");
            return;
        }
        _ = Ui.Run(async () =>
        {
            await App.Api.SetHotspotZoneActiveAsync(row.Source.Id, !row.Source.Active);
            await RefreshAsync();
        }, "No se pudo cambiar el estado de la zona WiFi");
    }

    private void TestZone()
    {
        if (_zones.SelectedItem is not HotspotZoneRow row)
        {
            Ui.Info("Seleccione una zona WiFi en la lista.");
            return;
        }
        _ = Ui.Run(async () =>
        {
            var result = await App.Api.TestHotspotZoneAsync(row.Source.Id);
            Ui.Info($"{result.Message}\n\nTiempo de respuesta: {result.LatencyMs} ms",
                result.Success ? "Conexión correcta" : "Sin conexión con el controlador");
        }, "No se pudo probar la conexión");
    }

    private void DeleteZone()
    {
        if (_zones.SelectedItem is not HotspotZoneRow row)
        {
            Ui.Info("Seleccione una zona WiFi en la lista.");
            return;
        }
        if (!Ui.Confirm(
                $"¿Eliminar la zona «{row.Name}»?\n\nSolo se puede eliminar si no tiene sesiones ni vouchers. " +
                "Si ya tiene historial, desactívela en su lugar.",
                "Eliminar zona WiFi"))
            return;
        _ = Ui.Run(async () =>
        {
            await App.Api.DeleteHotspotZoneAsync(row.Source.Id);
            await RefreshAsync();
        }, "No se pudo eliminar la zona WiFi");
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

        var overview = await App.Api.HotspotOverviewAsync();
        _loadingZones = true;
        _hotspotModuleSwitch.IsChecked = overview.Enabled;
        _loadingZones = false;
        _zoneSummary.Text =
            $"{overview.ActiveZones} de {overview.Zones} zona(s) activa(s) · " +
            $"{overview.ActiveSessions} sesión(es) abierta(s) · " +
            $"{overview.AvailableVouchers} voucher(s) disponibles · " +
            $"tráfico {FormatBytes(overview.BytesIn + overview.BytesOut)}";

        var orders = await App.Api.StoreOrdersAsync();
        _orders.ItemsSource = orders.Select(o => new StoreOrderRow(o)).ToList();

        var cards = await App.Api.PinCardsAsync();
        _cards.ItemsSource = cards.Select(c => new PinCardRow(c)).ToList();

        var zones = await App.Api.HotspotZonesAsync();
        _zones.ItemsSource = zones.Select(z => new HotspotZoneRow(z)).ToList();

        var profiles = await App.Api.HotspotProfilesAsync();
        _profiles.ItemsSource = profiles.Select(p => new HotspotProfileRow(p)).ToList();

        var vouchers = await App.Api.HotspotVouchersAsync();
        _vouchers.ItemsSource = vouchers.Select(v => new HotspotVoucherRow(v)).ToList();

        var sessions = await App.Api.HotspotSessionsAsync();
        _sessions.ItemsSource = sessions.Select(s => new HotspotSessionRow(s)).ToList();

        var prints = await App.Api.PrintJobsAsync();
        _prints.ItemsSource = prints.Select(j => new PrintJobRow(j)).ToList();
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "0 MB";
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        var value = (double)bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }
        return $"{value:0.#} {units[unit]}";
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
        _ = Ui.Run(async () =>
        {
            var existing = (_profiles.SelectedItem as HotspotProfileRow)?.Source;
            var zones = await App.Api.HotspotZonesAsync();
            var dialog = new HotspotProfileDialog(existing, zones) { Owner = Window.GetWindow(this) };
            if (dialog.ShowDialog() != true || dialog.Result is null) return;
            await App.Api.SaveHotspotProfileAsync(existing?.Id, dialog.Result);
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
            var zones = await App.Api.HotspotZonesAsync();
            var dialog = new GenerateVouchersDialog(profiles, products, zones) { Owner = Window.GetWindow(this) };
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

public sealed class HotspotZoneRow
{
    public HotspotZoneRow(HotspotZoneDto z)
    {
        Source = z;
        Name = z.Name;
        Ssid = string.IsNullOrWhiteSpace(z.Ssid) ? "—" : z.Ssid!;
        Network = string.IsNullOrWhiteSpace(z.NetworkStart)
            ? "—"
            : $"{z.NetworkStart} → {z.NetworkEnd ?? "?"}";
        Controller = z.Provider == HotspotProviderKind.MikroTikRouterOs
            ? $"{z.ControllerHost ?? "sin host"}:{z.ControllerPort ?? 80}"
            : "Solo sesión";
        Sessions = z.ActiveSessions == 0
            ? "—"
            : $"{z.ActiveSessions} activa(s)";
        FreeTrial = z.FreeTrialEnabled ? $"{z.FreeTrialMinutes} min" : "No";
        Status = z.Active ? "Activa" : "Inactiva";
    }

    public HotspotZoneDto Source { get; }
    public string Name { get; }
    public string Ssid { get; }
    public string Network { get; }
    public string Controller { get; }
    public string Sessions { get; }
    public string FreeTrial { get; }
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
        Zone = s.ZoneName ?? "—";
        Voucher = s.IsFreeTrial ? "Prueba gratuita" : s.VoucherLabel;
        Customer = s.CustomerName ?? "—";
        Mac = string.IsNullOrWhiteSpace(s.MacAddress) ? "—" : s.MacAddress;
        Ends = s.EndsUtc.ToLocalTime().ToString("dd/MM HH:mm");
        Status = s.Status.ToString();
    }

    public HotspotSessionDto Source { get; }
    public int Id { get; }
    public string Zone { get; }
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

        _count = AddStepper(new TextBox { Text = "10" }, "Cantidad", minimum: 1m);
        _minutes = AddStepper(new TextBox { Text = "60" }, "Minutos por tarjeta", step: 5m);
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
    private readonly TextBox _description;
    private readonly ComboBox _zone;
    private readonly CheckBox _active;

    public SaveHotspotProfileRequest? Result { get; private set; }

    public HotspotProfileDialog(HotspotProfileDto? profile, List<HotspotZoneDto> zones)
        : base(profile is null ? "Nuevo perfil Wi-Fi" : $"Editar {profile.Name}",
            "Perfil de acceso usado por los vouchers del portal cautivo.")
    {
        _name = Add(new TextBox { Text = profile?.Name ?? string.Empty }, "Nombre del perfil");
        _description = Add(new TextBox { Text = profile?.Description ?? string.Empty },
            "Descripción (opcional)");
        _minutes = AddStepper(
            new TextBox { Text = (profile?.Minutes ?? 60).ToString(CultureInfo.InvariantCulture) },
            "Minutos de conexión", step: 5m, minimum: 1m);
        _speed = AddStepper(new TextBox { Text = profile?.SpeedLimitKbps?.ToString() ?? string.Empty },
            "Límite de velocidad Kbps (vacío = sin límite)", minimum: 1m);

        var zoneOptions = new List<Option<int?>> { new(null, "Todas las zonas") };
        zoneOptions.AddRange(zones.OrderBy(z => z.Name)
            .Select(z => new Option<int?>(z.Id, z.Name)));
        _zone = AddCombo("Zona WiFi", zoneOptions);
        var zoneOption = zoneOptions.FirstOrDefault(o => o.Value == profile?.ZoneId);
        if (zoneOption is not null) _zone.SelectedItem = zoneOption;

        _active = AddCheck("Perfil activo", profile?.Active ?? true);
    }

    protected override void OnAccept()
    {
        if (string.IsNullOrWhiteSpace(_name.Text))
            throw new InvalidOperationException("Indique el nombre del perfil.");
        var speed = int.TryParse(_speed.Text.Trim(), out var parsed) && parsed > 0 ? parsed : (int?)null;
        Result = new SaveHotspotProfileRequest(_name.Text.Trim(), ParseInt(_minutes, "Minutos", 1),
            speed, _active.IsChecked == true,
            (_zone.SelectedItem as Option<int?>)?.Value,
            string.IsNullOrWhiteSpace(_description.Text) ? null : _description.Text.Trim());
        base.OnAccept();
    }
}

public sealed class GenerateVouchersDialog : FormDialog
{
    private readonly ComboBox _profile;
    private readonly ComboBox _product;
    private readonly ComboBox _zone;
    private readonly TextBox _count;
    private readonly TextBox _days;
    private readonly TextBox _prefix;

    public GenerateHotspotVouchersRequest? Result { get; private set; }

    public GenerateVouchersDialog(List<HotspotProfileDto> profiles, List<ProductDto> products,
        List<HotspotZoneDto> zones)
        : base("Generar vouchers Wi-Fi", "Los códigos se muestran una sola vez.")
    {
        var profileOptions = profiles.OrderBy(p => p.Name)
            .Select(p => new Option<int>(p.Id, $"{p.Name} · {p.Minutes} min")).ToList();
        _profile = AddCombo("Perfil", profileOptions);

        var zoneOptions = new List<Option<int?>> { new(null, "La zona del perfil") };
        zoneOptions.AddRange(zones.OrderBy(z => z.Name)
            .Select(z => new Option<int?>(z.Id, z.Name)));
        _zone = AddCombo("Zona WiFi", zoneOptions);

        var productOptions = new List<Option<int?>> { new(null, "Sin producto asociado") };
        productOptions.AddRange(products.Where(p => p.Active).OrderBy(p => p.Name)
            .Select(p => new Option<int?>(p.Id, p.Name)));
        _product = AddCombo("Producto que controla el stock (opcional)", productOptions);

        _count = AddStepper(new TextBox { Text = "10" }, "Cantidad", minimum: 1m);
        _days = AddStepper(new TextBox { Text = "7" }, "Vigencia en días (0 = sin vencimiento)");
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
            string.IsNullOrWhiteSpace(_prefix.Text) ? null : _prefix.Text.Trim(),
            (_zone.SelectedItem as Option<int?>)?.Value);
        base.OnAccept();
    }
}

/// <summary>
/// Editor completo de una zona WiFi: red, portal, sesiones, límites, prueba gratuita
/// y controlador. La contraseña del controlador viaja cifrada y nunca se muestra.
/// </summary>
/// <summary>
/// Cambio rápido de la prueba gratuita por dispositivo: una vez por zona y con
/// una duración de 10 a 30 minutos.
/// </summary>
public sealed class HotspotFreeTrialDialog : FormDialog
{
    private readonly CheckBox _enabled;
    private readonly TextBox _minutes;

    public bool Enabled { get; private set; }
    public int Minutes { get; private set; }

    public HotspotFreeTrialDialog(HotspotZoneDto zone)
        : base("Prueba gratuita por dispositivo",
            $"Zona: {zone.Name}. Cada equipo puede usarla una sola vez en esta zona.")
    {
        _enabled = AddCheck("Permitir prueba gratuita por dispositivo", zone.FreeTrialEnabled);
        _minutes = AddStepper(new TextBox
        {
            Text = zone.FreeTrialMinutes.ToString(CultureInfo.InvariantCulture)
        }, "Minutos de conexión gratis (10 a 30)", step: 5m, minimum: 10m, maximum: 30m);
        AddNote("El portal ofrece «Iniciar prueba gratuita» cuando la zona la tiene habilitada. " +
                "El control se hace por MAC, luego por IP y, como respaldo, por el navegador.");
    }

    protected override void OnAccept()
    {
        var enabled = _enabled.IsChecked == true;
        var minutes = ParseInt(_minutes, "Minutos de prueba gratuita", 0);
        if (enabled && (minutes < 10 || minutes > 30))
            throw new InvalidOperationException("La prueba gratuita debe durar entre 10 y 30 minutos.");

        Enabled = enabled;
        Minutes = enabled ? minutes : 15;
        base.OnAccept();
    }
}

public sealed class HotspotZoneDialog : FormDialog
{
    private readonly TextBox _name;
    private readonly TextBox _description;
    private readonly TextBox _ssid;
    private readonly TextBox _networkStart;
    private readonly TextBox _networkEnd;
    private readonly TextBox _gateway;
    private readonly TextBox _dns;
    private readonly ComboBox _provider;
    private readonly TextBox _controllerHost;
    private readonly TextBox _controllerPort;
    private readonly TextBox _controllerUser;
    private readonly PasswordBox _controllerSecret;
    private readonly CheckBox _controllerSsl;
    private readonly CheckBox _controllerInvalidCert;
    private readonly TextBox _controllerProfile;
    private readonly TextBox _portalTitle;
    private readonly TextBox _portalMessage;
    private readonly TextBox _portalLogo;
    private readonly ComboBox _portalLanguage;
    private readonly CheckBox _requireTerms;
    private readonly TextBox _terms;
    private readonly CheckBox _allowVouchers;
    private readonly CheckBox _allowCustomerLogin;
    private readonly TextBox _customerMinutes;
    private readonly CheckBox _freeTrial;
    private readonly TextBox _freeTrialMinutes;
    private readonly CheckBox _allowPurchases;
    private readonly CheckBox _showDataUsage;
    private readonly TextBox _simultaneous;
    private readonly TextBox _maxDevices;
    private readonly TextBox _autoRestart;
    private readonly TextBox _logRetention;
    private readonly TextBox _allowedPorts;
    private readonly TextBox _walledGarden;
    private readonly TextBox _blockedMacs;
    private readonly ComboBox _defaultProfile;
    private readonly CheckBox _active;

    public SaveHotspotZoneRequest? Result { get; private set; }

    public HotspotZoneDialog(HotspotZoneDto? zone, List<HotspotProfileDto> profiles)
        : base(zone is null ? "Nueva zona WiFi" : $"Editar zona · {zone.Name}",
            "Configure la red, el portal y el controlador. En modo solo sesión no hay corte real de tráfico.",
            "Guardar zona", 640)
    {
        Section("Identificación");
        _name = Add(new TextBox { Text = zone?.Name ?? string.Empty }, "Nombre de la zona");
        _description = Add(new TextBox { Text = zone?.Description ?? string.Empty }, "Descripción");
        _ssid = Add(new TextBox { Text = zone?.Ssid ?? string.Empty }, "SSID (nombre de la red inalámbrica)");

        Section("Red");
        _networkStart = Add(new TextBox { Text = zone?.NetworkStart ?? string.Empty }, "IP inicial del rango");
        _networkEnd = Add(new TextBox { Text = zone?.NetworkEnd ?? string.Empty }, "IP final del rango");
        _gateway = Add(new TextBox { Text = zone?.Gateway ?? string.Empty }, "Puerta de enlace");
        _dns = Add(new TextBox { Text = zone?.DnsServers ?? string.Empty },
            "Servidores DNS (separados por coma)");

        Section("Controlador de red");
        _provider = AddCombo("Tipo de control", new[]
        {
            new Option<HotspotProviderKind>(HotspotProviderKind.SessionOnly,
                "Solo sesión (sin corte real de tráfico)"),
            new Option<HotspotProviderKind>(HotspotProviderKind.MikroTikRouterOs,
                "MikroTik RouterOS 7 (API REST)")
        });
        var providerOption = _provider.Items.Cast<Option<HotspotProviderKind>>()
            .FirstOrDefault(o => o.Value == (zone?.Provider ?? HotspotProviderKind.SessionOnly));
        if (providerOption is not null) _provider.SelectedItem = providerOption;

        _controllerHost = Add(new TextBox { Text = zone?.ControllerHost ?? string.Empty },
            "Dirección del controlador (IP o nombre)");
        _controllerPort = AddStepper(new TextBox { Text = zone?.ControllerPort?.ToString() ?? string.Empty },
            "Puerto (vacío = 80 / 443)", minimum: 1m, maximum: 65535m);
        _controllerUser = Add(new TextBox { Text = zone?.ControllerUsername ?? string.Empty },
            "Usuario del controlador");
        _controllerSecret = Add(new PasswordBox(), "Contraseña del controlador");
        if (zone?.HasControllerSecret == true)
            AddNote("Hay una contraseña guardada. Déjela vacía para conservarla.");
        _controllerSsl = AddCheck("Usar HTTPS", zone?.ControllerUseSsl ?? false);
        _controllerInvalidCert = AddCheck("Aceptar certificado inválido (solo redes locales)",
            zone?.ControllerAllowInvalidCert ?? false);
        _controllerProfile = Add(new TextBox { Text = zone?.ControllerProfile ?? "default" },
            "Perfil de hotspot en el router");

        Section("Portal cautivo");
        _portalTitle = Add(new TextBox { Text = zone?.PortalTitle ?? "Wi-Fi" }, "Título del portal");
        _portalMessage = Add(new TextBox { Text = zone?.PortalMessage ?? string.Empty },
            "Mensaje de bienvenida");
        _portalLogo = Add(new TextBox { Text = zone?.PortalLogoPath ?? string.Empty },
            "Ruta o URL del logo (opcional)");
        _portalLanguage = AddCombo("Idioma del portal", new[]
        {
            new Option<string>("es", "Español"),
            new Option<string>("en", "Inglés")
        });
        var languageOption = _portalLanguage.Items.Cast<Option<string>>()
            .FirstOrDefault(o => o.Value == (zone?.PortalLanguage ?? "es"));
        if (languageOption is not null) _portalLanguage.SelectedItem = languageOption;

        _requireTerms = AddCheck("Exigir aceptación de términos", zone?.RequireTerms ?? false);
        _terms = Add(new TextBox
        {
            Text = zone?.TermsText ?? string.Empty,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            Height = 90,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        }, "Términos y condiciones");

        _allowVouchers = AddCheck("Permitir acceso con voucher", zone?.AllowVouchers ?? true);
        _allowCustomerLogin = AddCheck("Permitir acceso con cuenta de cliente",
            zone?.AllowCustomerLogin ?? false);
        _customerMinutes = AddStepper(new TextBox
        {
            Text = (zone?.CustomerSessionMinutes ?? 60).ToString(CultureInfo.InvariantCulture)
        }, "Minutos por sesión de cliente registrado", step: 5m, minimum: 1m);
        _freeTrial = AddCheck("Permitir prueba gratuita por dispositivo",
            zone?.FreeTrialEnabled ?? false);
        _freeTrialMinutes = AddStepper(new TextBox
        {
            Text = (zone?.FreeTrialMinutes ?? 15).ToString(CultureInfo.InvariantCulture)
        }, "Minutos de la prueba gratuita (10 a 30)", step: 5m, minimum: 10m, maximum: 30m);
        _allowPurchases = AddCheck("Permitir compras desde el portal", zone?.AllowPurchases ?? false);
        _showDataUsage = AddCheck("Mostrar consumo de datos al cliente", zone?.ShowDataUsage ?? true);

        Section("Sesiones y seguridad");
        _simultaneous = AddStepper(new TextBox
        {
            Text = (zone?.SimultaneousSessions ?? 0).ToString(CultureInfo.InvariantCulture)
        }, "Máximo de sesiones simultáneas (0 = sin límite)");
        _maxDevices = AddStepper(new TextBox
        {
            Text = (zone?.MaxDevices ?? 0).ToString(CultureInfo.InvariantCulture)
        }, "Máximo de equipos por cliente (0 = sin límite)");
        _autoRestart = AddStepper(new TextBox
        {
            Text = (zone?.AutoRestartHours ?? 0).ToString(CultureInfo.InvariantCulture)
        }, "Reinicio preventivo cada N horas (0 = desactivado)");
        _logRetention = AddStepper(new TextBox
        {
            Text = (zone?.LogRetentionDays ?? 30).ToString(CultureInfo.InvariantCulture)
        }, "Retención del historial en días", minimum: 1m);
        _allowedPorts = Add(new TextBox { Text = zone?.AllowedPorts ?? string.Empty },
            "Puertos permitidos antes de entrar (coma)");
        _walledGarden = Add(new TextBox { Text = zone?.WalledGarden ?? string.Empty },
            "Sitios permitidos sin autenticación (coma)");
        _blockedMacs = Add(new TextBox { Text = zone?.BlockedMacs ?? string.Empty },
            "MAC bloqueadas (coma)");

        Section("Operación");
        var profileOptions = new List<Option<int?>>
        {
            new(null, "Sin perfil predeterminado")
        };
        profileOptions.AddRange(profiles.Where(p => p.Active).OrderBy(p => p.Name)
            .Select(p => new Option<int?>(p.Id, $"{p.Name} · {p.Minutes} min")));
        _defaultProfile = AddCombo("Perfil predeterminado", profileOptions);
        var defaultOption = profileOptions.FirstOrDefault(o => o.Value == zone?.DefaultProfileId);
        if (defaultOption is not null) _defaultProfile.SelectedItem = defaultOption;

        _active = AddCheck("Zona activa", zone?.Active ?? true);
        AddNote("Si la zona o el módulo se desactivan, las sesiones abiertas se cierran y " +
                "el controlador revoca el acceso de inmediato.");
    }

    private void Section(string title)
        => Body.Children.Add(new TextBlock
        {
            Text = title,
            Style = Style("H2"),
            Margin = new Thickness(0, 18, 0, 2)
        });

    protected override void OnAccept()
    {
        if (string.IsNullOrWhiteSpace(_name.Text))
            throw new InvalidOperationException("Indique el nombre de la zona.");

        var provider = (_provider.SelectedItem as Option<HotspotProviderKind>)?.Value
                       ?? HotspotProviderKind.SessionOnly;
        var freeTrial = _freeTrial.IsChecked == true;
        var freeMinutes = ParseInt(_freeTrialMinutes, "Minutos de prueba gratuita", 0);
        if (freeTrial && (freeMinutes < 10 || freeMinutes > 30))
            throw new InvalidOperationException("La prueba gratuita debe durar entre 10 y 30 minutos.");

        int? controllerPort = int.TryParse(_controllerPort.Text.Trim(), out var parsedPort)
            ? parsedPort
            : null;
        if (controllerPort is int port && (port < 1 || port > 65535))
            throw new InvalidOperationException("El puerto del controlador debe estar entre 1 y 65535.");

        Result = new SaveHotspotZoneRequest
        {
            Name = _name.Text.Trim(),
            Description = NullIfEmpty(_description.Text),
            Ssid = NullIfEmpty(_ssid.Text),
            NetworkStart = NullIfEmpty(_networkStart.Text),
            NetworkEnd = NullIfEmpty(_networkEnd.Text),
            Gateway = NullIfEmpty(_gateway.Text),
            DnsServers = NullIfEmpty(_dns.Text),
            Provider = provider,
            ControllerHost = NullIfEmpty(_controllerHost.Text),
            ControllerPort = controllerPort,
            ControllerUsername = NullIfEmpty(_controllerUser.Text),
            ControllerSecret = string.IsNullOrWhiteSpace(_controllerSecret.Password)
                ? null
                : _controllerSecret.Password,
            ControllerUseSsl = _controllerSsl.IsChecked == true,
            ControllerAllowInvalidCert = _controllerInvalidCert.IsChecked == true,
            ControllerProfile = NullIfEmpty(_controllerProfile.Text),
            PortalTitle = string.IsNullOrWhiteSpace(_portalTitle.Text) ? "Wi-Fi" : _portalTitle.Text.Trim(),
            PortalMessage = NullIfEmpty(_portalMessage.Text),
            PortalLogoPath = NullIfEmpty(_portalLogo.Text),
            PortalLanguage = (_portalLanguage.SelectedItem as Option<string>)?.Value ?? "es",
            RequireTerms = _requireTerms.IsChecked == true,
            TermsText = NullIfEmpty(_terms.Text),
            AllowVouchers = _allowVouchers.IsChecked == true,
            AllowCustomerLogin = _allowCustomerLogin.IsChecked == true,
            CustomerSessionMinutes = ParseInt(_customerMinutes, "Minutos de cliente", 1),
            FreeTrialEnabled = freeTrial,
            FreeTrialMinutes = freeTrial ? freeMinutes : 15,
            AllowPurchases = _allowPurchases.IsChecked == true,
            ShowDataUsage = _showDataUsage.IsChecked == true,
            SimultaneousSessions = ParseInt(_simultaneous, "Sesiones simultáneas", 0),
            MaxDevices = ParseInt(_maxDevices, "Equipos por cliente", 0),
            AutoRestartHours = ParseInt(_autoRestart, "Reinicio preventivo", 0),
            LogRetentionDays = ParseInt(_logRetention, "Retención del historial", 1),
            AllowedPorts = NullIfEmpty(_allowedPorts.Text),
            WalledGarden = NullIfEmpty(_walledGarden.Text),
            BlockedMacs = NullIfEmpty(_blockedMacs.Text),
            DefaultProfileId = (_defaultProfile.SelectedItem as Option<int?>)?.Value,
            Active = _active.IsChecked == true
        };
        base.OnAccept();
    }

    private static string? NullIfEmpty(string value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
