using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CyberManager.Shared;
using CyberManager.Shared.Dtos;

namespace CyberManager.Admin.Views;

/// <summary>
/// Cobros de Pago Móvil y conciliación con los avisos de crédito que llegan por
/// SMS o correo. El cajero crea el cobro, el cliente paga desde su banco y el
/// aviso reenviado al servidor lo verifica automáticamente.
/// </summary>
public sealed class PagoMovilView : UserControl, IRefreshable
{
    private readonly DataGrid _charges = Kit.Table(
        Kit.Col("Cobro", nameof(PagoMovilChargeRow.Number), 105),
        Kit.Col("Creado", nameof(PagoMovilChargeRow.Created), 120),
        Kit.Col("Monto Bs", nameof(PagoMovilChargeRow.AmountVes), 110, "{0:N2}"),
        Kit.Col("Monto USD", nameof(PagoMovilChargeRow.AmountUsd), 95, "{0:N2}"),
        Kit.Col("Referencia", nameof(PagoMovilChargeRow.Reference), 120),
        Kit.Col("Pagador", nameof(PagoMovilChargeRow.Payer), 190),
        Kit.Col("Vence", nameof(PagoMovilChargeRow.Expires), 120),
        Kit.Col("Estado", nameof(PagoMovilChargeRow.Status), 110));

    private readonly DataGrid _payments = Kit.Table(
        Kit.Col("Referencia", nameof(PagoMovilPaymentRow.Reference), 130),
        Kit.Col("Recibido", nameof(PagoMovilPaymentRow.Received), 120),
        Kit.Col("Monto Bs", nameof(PagoMovilPaymentRow.AmountVes), 110, "{0:N2}"),
        Kit.Col("Monto USD", nameof(PagoMovilPaymentRow.AmountUsd), 95, "{0:N2}"),
        Kit.Col("Pagador", nameof(PagoMovilPaymentRow.Payer), 190),
        Kit.Col("Origen", nameof(PagoMovilPaymentRow.Source), 90),
        Kit.Col("Cobro", nameof(PagoMovilPaymentRow.ChargeNumber), 105),
        Kit.Col("Estado", nameof(PagoMovilPaymentRow.Status), 110));

    private readonly ComboBox _chargeFilter = Kit.Combo(new[]
    {
        new Option<PagoMovilChargeStatus?>(null, "Todos los estados"),
        new Option<PagoMovilChargeStatus?>(PagoMovilChargeStatus.Pending, "Pendientes"),
        new Option<PagoMovilChargeStatus?>(PagoMovilChargeStatus.Verified, "Verificados"),
        new Option<PagoMovilChargeStatus?>(PagoMovilChargeStatus.Rejected, "Rechazados"),
        new Option<PagoMovilChargeStatus?>(PagoMovilChargeStatus.Expired, "Vencidos")
    });

    private readonly TextBlock _summary = new()
    {
        Style = Kit.Style("Muted"),
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 8, 0, 0)
    };

    // ---- configuración (solo administrador) ----
    private readonly CheckBox _enabled = new() { Content = "Verificación de Pago Móvil activada" };
    private readonly CheckBox _autoVerify = new() { Content = "Aplicar automáticamente el crédito al cobro compatible" };
    private readonly TextBox _tolerance = new();
    private readonly TextBox _window = new();
    private readonly TextBox _token = new() { IsReadOnly = true, FontFamily = new FontFamily("Consolas") };
    private readonly TextBox _localUrls = new() { IsReadOnly = true, FontFamily = new FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap, MinHeight = 54 };
    private readonly TextBox _publicUrl = new() { IsReadOnly = true, FontFamily = new FontFamily("Consolas") };
    private readonly TextBox _pairing = new() { IsReadOnly = true, FontFamily = new FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap, MinHeight = 70 };
    private readonly TextBox _sample = new() { Height = 90, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _parseResult = new() { Style = Kit.Style("Muted"), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _endpoint = new() { Style = Kit.Style("Muted"), TextWrapping = TextWrapping.Wrap };
    private bool _settingsLoaded;
    private bool _loading;

    public PagoMovilView()
    {
        var tabs = new TabControl { Margin = new Thickness(0, 4, 0, 0) };
        tabs.Items.Add(new TabItem { Header = "Cobros", Content = ChargesTab() });
        tabs.Items.Add(new TabItem { Header = "Avisos de crédito", Content = PaymentsTab() });
        if (App.Session.Role == UserRole.Admin)
            tabs.Items.Add(new TabItem { Header = "Configuración", Content = SettingsTab() });

        _chargeFilter.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            _ = Ui.Run(RefreshChargesAsync, "No se pudieron cargar los cobros");
        };

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        root.Children.Add(Kit.PageHeader("Pago Móvil",
            "Cobre en bolívares y verifique el crédito con los avisos del banco, sin conectarse a la banca en línea."));

        Grid.SetRow(tabs, 1);
        root.Children.Add(tabs);
        root.Children.Add(_summary);
        Grid.SetRow(_summary, 2);

        Content = root;

        Loaded += (_, _) =>
        {
            if (App.Realtime is not null) App.Realtime.EventReceived += OnRealtimeEvent;
        };
        Unloaded += (_, _) =>
        {
            if (App.Realtime is not null) App.Realtime.EventReceived -= OnRealtimeEvent;
        };
    }

    private void OnRealtimeEvent(RealtimeEvent e)
    {
        if (e.Type != "PagoMovilChanged") return;
        Dispatcher.BeginInvoke(() => _ = Ui.Run(async () =>
        {
            await RefreshChargesAsync();
            await RefreshPaymentsAsync();
        }));
    }

    // ===================== Cobros =====================

    private UIElement ChargesTab()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var toolbar = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        toolbar.ColumnDefinitions.Add(new ColumnDefinition());
        toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var filter = Kit.HStack(8, new TextBlock
        {
            Text = "Estado",
            VerticalAlignment = VerticalAlignment.Center
        }, _chargeFilter);
        toolbar.Children.Add(filter);

        var actions = Kit.HStack(8,
            Kit.Button("Nuevo cobro", "PrimaryButton", NewCharge),
            Kit.Button("Verificar", "SuccessButton", VerifyCharge),
            Kit.Button("Rechazar", "DangerButton", RejectCharge),
            Kit.Button("Actualizar", "GhostButton", () => _ = Ui.Run(RefreshAsync)));
        actions.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(actions, 2);
        toolbar.Children.Add(actions);
        root.Children.Add(toolbar);

        Grid.SetRow(_charges, 1);
        root.Children.Add(_charges);
        return root;
    }

    private void NewCharge()
    {
        _ = Ui.Run(async () =>
        {
            var rate = await App.Api.TodayRateAsync();
            var dialog = new PagoMovilChargeDialog(rate.Rate)
            {
                Owner = Window.GetWindow(this)
            };
            if (dialog.ShowDialog() != true || dialog.Result is null) return;

            var charge = await App.Api.CreatePagoMovilChargeAsync(dialog.Result);
            await RefreshChargesAsync();
            Ui.Info($"Cobro {charge.Number} creado por Bs {charge.AmountVes:N2} " +
                    $"($ {charge.AmountUsd:N2}).\n\n" +
                    "El cliente paga desde su banco con la referencia indicada. " +
                    "El cobro se verifica solo cuando llega el aviso.", "Cobro creado");
        }, "No se pudo crear el cobro de Pago Móvil");
    }

    private void VerifyCharge()
    {
        if (_charges.SelectedItem is not PagoMovilChargeRow row)
        {
            Ui.Info("Seleccione un cobro pendiente en la lista.");
            return;
        }
        if (row.Source.Status == PagoMovilChargeStatus.Verified)
        {
            Ui.Info("Ese cobro ya está verificado.");
            return;
        }
        if (row.Source.Status == PagoMovilChargeStatus.Rejected)
        {
            Ui.Info("Ese cobro fue rechazado. Cree uno nuevo para verificarlo.");
            return;
        }

        _ = Ui.Run(async () =>
        {
            var dialog = new VerifyPagoMovilDialog(row.Source)
            {
                Owner = Window.GetWindow(this)
            };
            if (dialog.ShowDialog() != true || dialog.Result is null) return;

            await App.Api.VerifyPagoMovilChargeAsync(row.Source.Id, dialog.Result);
            await RefreshChargesAsync();
            await RefreshPaymentsAsync();
            Ui.Info($"Cobro {row.Number} verificado.", "Pago Móvil");
        }, "No se pudo verificar el cobro");
    }

    private void RejectCharge()
    {
        if (_charges.SelectedItem is not PagoMovilChargeRow row)
        {
            Ui.Info("Seleccione un cobro pendiente en la lista.");
            return;
        }
        if (row.Source.Status != PagoMovilChargeStatus.Pending)
        {
            Ui.Info("Solo se pueden rechazar cobros pendientes.");
            return;
        }

        _ = Ui.Run(async () =>
        {
            var dialog = new ReasonDialog("Rechazar cobro", row.Number)
            {
                Owner = Window.GetWindow(this)
            };
            if (dialog.ShowDialog() != true) return;

            await App.Api.RejectPagoMovilChargeAsync(row.Source.Id, dialog.Reason);
            await RefreshChargesAsync();
        }, "No se pudo rechazar el cobro");
    }

    private async Task RefreshChargesAsync()
    {
        var status = (_chargeFilter.SelectedItem as Option<PagoMovilChargeStatus?>)?.Value;
        var charges = await App.Api.PagoMovilChargesAsync(status: status);

        _loading = true;
        try
        {
            _charges.ItemsSource = charges.Select(c => new PagoMovilChargeRow(c)).ToList();
        }
        finally
        {
            _loading = false;
        }
    }

    // ===================== Avisos =====================

    private UIElement PaymentsTab()
    {
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var header = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        header.Children.Add(new TextBlock
        {
            Text = "Cada referencia se registra una sola vez. Si el aviso no coincide con un cobro, " +
                   "puede aplicarlo manualmente a un cobro pendiente.",
            Style = Kit.Style("Muted"),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0)
        });

        var actions = Kit.HStack(8,
            Kit.Button("Asignar a cobro", "PrimaryButton", AssignPayment),
            Kit.Button("Actualizar", "GhostButton", () => _ = Ui.Run(RefreshAsync)));
        actions.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(actions, 1);
        header.Children.Add(actions);
        root.Children.Add(header);

        Grid.SetRow(_payments, 1);
        root.Children.Add(_payments);
        return root;
    }

    private void AssignPayment()
    {
        if (_payments.SelectedItem is not PagoMovilPaymentRow row)
        {
            Ui.Info("Seleccione un aviso de crédito en la lista.");
            return;
        }
        if (row.Source.ChargeId is not null)
        {
            Ui.Info($"Ese crédito ya está aplicado al cobro {row.Source.ChargeNumber}.");
            return;
        }

        _ = Ui.Run(async () =>
        {
            var charges = await App.Api.PagoMovilChargesAsync(status: PagoMovilChargeStatus.Pending);
            if (charges.Count == 0)
            {
                Ui.Info("No hay cobros pendientes para asignar.");
                return;
            }

            var dialog = new AssignPagoMovilPaymentDialog(row.Source, charges)
            {
                Owner = Window.GetWindow(this)
            };
            if (dialog.ShowDialog() != true || dialog.ChargeId is null) return;

            await App.Api.AssignPagoMovilPaymentAsync(row.Source.Id, dialog.ChargeId.Value);
            await RefreshChargesAsync();
            await RefreshPaymentsAsync();
            Ui.Info("Crédito aplicado al cobro.", "Pago Móvil");
        }, "No se pudo asignar el crédito");
    }

    private async Task RefreshPaymentsAsync()
    {
        var payments = await App.Api.PagoMovilPaymentsAsync();
        _payments.ItemsSource = payments.Select(p => new PagoMovilPaymentRow(p)).ToList();
    }

    // ===================== Configuración =====================

    private UIElement SettingsTab()
    {
        var panel = new StackPanel();
        panel.Children.Add(new TextBlock { Text = "Recepción de avisos", Style = Kit.Style("H2") });
        panel.Children.Add(Kit.Muted(
            "El sistema no consulta al banco: recibe el texto del aviso de crédito por SMS o correo " +
            "y lo compara con los cobros pendientes por monto, referencia y últimos cuatro dígitos del teléfono."));

        panel.Children.Add(_enabled);
        panel.Children.Add(_autoVerify);

        var limits = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        limits.ColumnDefinitions.Add(new ColumnDefinition());
        limits.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(12) });
        limits.ColumnDefinitions.Add(new ColumnDefinition());
        var tolerance = new StackPanel();
        tolerance.Children.Add(Kit.Label("Diferencia aceptada (Bs)"));
        tolerance.Children.Add(Kit.QuantityStepper(_tolerance, step: 1m, minimum: 0m, boxWidth: 72));
        var window = new StackPanel();
        window.Children.Add(Kit.Label("Minutos hacia atrás para buscar el cobro"));
        window.Children.Add(Kit.QuantityStepper(_window, step: 1m, minimum: 1m, boxWidth: 72));
        Grid.SetColumn(tolerance, 0);
        Grid.SetColumn(window, 2);
        limits.Children.Add(tolerance);
        limits.Children.Add(window);
        panel.Children.Add(limits);

        var tokenBox = new Grid { Margin = new Thickness(0, 12, 0, 0) };
        tokenBox.ColumnDefinitions.Add(new ColumnDefinition());
        tokenBox.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        tokenBox.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        tokenBox.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        tokenBox.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_token, 0);
        tokenBox.Children.Add(_token);
        var copy = Kit.Button("Copiar", "GhostButton", CopyToken);
        Grid.SetColumn(copy, 2);
        tokenBox.Children.Add(copy);
        var reset = Kit.Button("Regenerar", "DangerButton", ResetToken);
        Grid.SetColumn(reset, 4);
        tokenBox.Children.Add(reset);
        panel.Children.Add(Kit.Label("Token para el reenviador de SMS o correo"));
        panel.Children.Add(tokenBox);

        panel.Children.Add(Kit.Label("Direcciones locales del servidor (para la APK en WiFi)"));
        panel.Children.Add(CopyRow(_localUrls, () => CopyText(_localUrls.Text, "Direcciones copiadas.")));

        panel.Children.Add(Kit.Label("Dirección de Internet (opcional, CYBERMANAGER_PUBLIC_URL)"));
        panel.Children.Add(CopyRow(_publicUrl, () => CopyText(_publicUrl.Text, "Dirección copiada.")));

        panel.Children.Add(Kit.Label("Configuración para la APK (copiar y pegar en “Importar configuración”)"));
        panel.Children.Add(CopyRow(_pairing, () => CopyText(_pairing.Text, "Configuración copiada."), "Copiar config"));

        _endpoint.Margin = new Thickness(0, 10, 0, 0);
        panel.Children.Add(Kit.Card(_endpoint, 12));

        var save = Kit.Button("Guardar configuración", "PrimaryButton", SaveSettings, 220);
        save.HorizontalAlignment = HorizontalAlignment.Left;
        save.Margin = new Thickness(0, 14, 0, 0);
        panel.Children.Add(save);

        panel.Children.Add(new Separator { Margin = new Thickness(0, 18, 0, 14) });
        panel.Children.Add(new TextBlock { Text = "Probar un aviso", Style = Kit.Style("H2") });
        panel.Children.Add(Kit.Muted(
            "Pegue el texto tal como llega en el SMS o correo. Solo se interpreta; no registra el crédito."));
        panel.Children.Add(_sample);
        var test = Kit.Button("Interpretar mensaje", "GhostButton", ParseSample, 200);
        test.HorizontalAlignment = HorizontalAlignment.Left;
        test.Margin = new Thickness(0, 10, 0, 0);
        panel.Children.Add(test);
        _parseResult.Margin = new Thickness(0, 8, 0, 0);
        panel.Children.Add(_parseResult);

        return Kit.Scroll(panel);
    }

    private UIElement CopyRow(TextBox box, Action copy, string label = "Copiar")
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 8) };
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(box, 0);
        row.Children.Add(box);
        var button = Kit.Button(label, "GhostButton", copy);
        Grid.SetColumn(button, 2);
        row.Children.Add(button);
        return row;
    }

    private void CopyText(string text, string okMessage)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            Clipboard.SetText(text);
            Ui.Info(okMessage);
        }
        catch
        {
            Ui.Info("No se pudo copiar. Seleccione el texto y cópielo manualmente.");
        }
    }

    private void CopyToken() => CopyText(_token.Text, "Token copiado al portapapeles.");

    private void ResetToken()
    {
        if (!Ui.Confirm("¿Regenerar el token de recepción?\n\n" +
                        "El reenviador de SMS o correo dejará de funcionar hasta que actualice el token.",
                "Regenerar token"))
            return;

        _ = Ui.Run(async () =>
        {
            var settings = await App.Api.ResetPagoMovilTokenAsync();
            ApplySettings(settings);
            Ui.Info("Token regenerado. Actualícelo en el reenviador.", "Pago Móvil");
        }, "No se pudo regenerar el token");
    }

    private void SaveSettings()
    {
        if (!decimal.TryParse(_tolerance.Text.Trim(), NumberStyles.Number,
                CultureInfo.CurrentCulture, out var tolerance) || tolerance < 0)
        {
            Ui.Info("La diferencia aceptada debe ser un número mayor o igual a cero.");
            return;
        }
        if (!int.TryParse(_window.Text.Trim(), out var window) || window < 1)
        {
            Ui.Info("Los minutos de búsqueda deben ser un número entero mayor que cero.");
            return;
        }

        _ = Ui.Run(async () =>
        {
            var settings = await App.Api.SavePagoMovilSettingsAsync(
                new PagoMovilSettingsRequest(_enabled.IsChecked == true, tolerance, window,
                    _autoVerify.IsChecked == true));
            ApplySettings(settings);
            Ui.Info("Configuración de Pago Móvil guardada.");
        }, "No se pudo guardar la configuración");
    }

    private void ParseSample()
    {
        if (string.IsNullOrWhiteSpace(_sample.Text))
        {
            Ui.Info("Pegue el texto de un aviso para interpretarlo.");
            return;
        }

        _ = Ui.Run(async () =>
        {
            var result = await App.Api.ParsePagoMovilAsync(_sample.Text.Trim());
            if (!result.Parsed)
            {
                _parseResult.Text = $"No interpretado: {result.Error}";
                return;
            }

            var parts = new List<string>();
            if (result.Reference is not null) parts.Add($"Referencia: {result.Reference}");
            if (result.AmountVes is decimal amount) parts.Add($"Monto: Bs {amount:N2}");
            if (result.PayerPhone is not null) parts.Add($"Teléfono: {result.PayerPhone}");
            if (result.PayerBank is not null) parts.Add($"Banco: {result.PayerBank}");
            if (result.PaidUtc is DateTime paid) parts.Add($"Fecha: {paid.ToLocalTime():dd/MM/yyyy HH:mm}");
            _parseResult.Text = string.Join(" · ", parts);
        }, "No se pudo interpretar el mensaje");
    }

    private void ApplySettings(PagoMovilSettingsDto settings)
    {
        _enabled.IsChecked = settings.Enabled;
        _autoVerify.IsChecked = settings.AutoVerify;
        _tolerance.Text = settings.ToleranceVes.ToString("0.##", CultureInfo.CurrentCulture);
        _window.Text = settings.WindowMinutes.ToString(CultureInfo.CurrentCulture);
        _token.Text = settings.IngestToken;
        _localUrls.Text = settings.LocalUrls.Count == 0
            ? "No se detectaron IPs locales."
            : string.Join(Environment.NewLine, settings.LocalUrls);
        _publicUrl.Text = string.IsNullOrWhiteSpace(settings.PublicUrl)
            ? "No configurada. Opcional: defina la variable de entorno CYBERMANAGER_PUBLIC_URL (ej. https://mi-servidor.ejemplo)."
            : settings.PublicUrl;
        _pairing.Text = settings.PairingPayload;
        _endpoint.Text =
            $"Reenviador: POST {App.ServerUrl.TrimEnd('/')}/api/pagos-movil/ingest\n" +
            $"Encabezado: X-PagoMovil-Token: {settings.IngestToken}\n" +
            "Cuerpo: {\"text\":\"texto del aviso\"} o el texto plano del SMS.\n\n" +
            "En la APK: toque “Importar configuración”, pegue el JSON copiado desde la consola y guarde.";
    }

    // ===================== Carga =====================

    public async Task RefreshAsync()
    {
        await RefreshChargesAsync();
        await RefreshPaymentsAsync();

        var charges = (await App.Api.PagoMovilChargesAsync()).ToList();
        var pending = charges.Count(c => c.Status == PagoMovilChargeStatus.Pending && !c.Expired);
        var unmatched = (await App.Api.PagoMovilPaymentsAsync(PagoMovilPaymentStatus.Unmatched)).Count;
        _summary.Text =
            $"{pending} cobro(s) pendiente(s) · {unmatched} aviso(s) sin conciliar · " +
            $"{charges.Count(c => c.Status == PagoMovilChargeStatus.Verified)} verificado(s) en los últimos días.";

        if (App.Session.Role != UserRole.Admin || _settingsLoaded) return;
        _settingsLoaded = true;
        ApplySettings(await App.Api.PagoMovilSettingsAsync());
    }
}

public sealed class PagoMovilChargeRow
{
    public PagoMovilChargeRow(PagoMovilChargeDto c) => Source = c;

    public PagoMovilChargeDto Source { get; }
    public string Number => Source.Number;
    public string Created => Source.CreatedUtc.ToLocalTime().ToString("dd/MM HH:mm");
    public decimal AmountVes => Source.AmountVes;
    public decimal AmountUsd => Source.AmountUsd;
    public string Reference => Source.Reference ?? string.Empty;
    public string Payer => string.Join(" · ",
        new[] { Source.PayerPhone, Source.PayerBank }.Where(v => !string.IsNullOrWhiteSpace(v)));
    public string Expires => Source.ExpiresUtc.ToLocalTime().ToString("dd/MM HH:mm");
    public string Status => Source.Status switch
    {
        PagoMovilChargeStatus.Pending when Source.Expired => "Vencido",
        PagoMovilChargeStatus.Pending => "Pendiente",
        PagoMovilChargeStatus.Verified => "Verificado",
        PagoMovilChargeStatus.Rejected => "Rechazado",
        PagoMovilChargeStatus.Expired => "Vencido",
        _ => Source.Status.ToString()
    };
}

public sealed class PagoMovilPaymentRow
{
    public PagoMovilPaymentRow(PagoMovilPaymentDto p) => Source = p;

    public PagoMovilPaymentDto Source { get; }
    public string Reference => Source.Reference;
    public string Received => Source.ReceivedUtc.ToLocalTime().ToString("dd/MM HH:mm");
    public decimal AmountVes => Source.AmountVes;
    public decimal AmountUsd => Source.AmountUsd;
    public string Payer => string.Join(" · ",
        new[] { Source.PayerPhone, Source.PayerBank }.Where(v => !string.IsNullOrWhiteSpace(v)));
    public string SourceName => Source.Source switch
    {
        PagoMovilSource.Sms => "SMS",
        PagoMovilSource.Email => "Correo",
        PagoMovilSource.Import => "Importado",
        _ => "Manual"
    };
    public string ChargeNumber => Source.ChargeNumber ?? string.Empty;
    public string Status => Source.Status switch
    {
        PagoMovilPaymentStatus.Unmatched => "Sin conciliar",
        PagoMovilPaymentStatus.Matched => "Aplicado",
        PagoMovilPaymentStatus.Ignored => "Descartado",
        _ => Source.Status.ToString()
    };
}

// ===================== Diálogos =====================

/// <summary>Datos de un cobro nuevo. Se puede indicar el monto en bolívares o en dólares.</summary>
public sealed class PagoMovilChargeDialog : FormDialog
{
    private readonly TextBox _amountVes;
    private readonly TextBox _amountUsd;
    private readonly TextBox _reference;
    private readonly TextBox _phone;
    private readonly TextBox _bank;
    private readonly TextBox _notes;
    private readonly TextBox _expires;

    public CreatePagoMovilChargeRequest? Result { get; private set; }

    public PagoMovilChargeDialog(decimal rate)
        : base("Nuevo cobro de Pago Móvil",
            $"Tasa actual: Bs {rate:N2} por USD. Indique el monto en bolívares o en dólares.")
    {
        _amountVes = Add(new TextBox(), "Monto en bolívares (Bs)");
        _amountUsd = Add(new TextBox(), "Monto en dólares (opcional si ya indicó bolívares)");
        _reference = Add(new TextBox(), "Referencia del pago (opcional)");
        _phone = Add(new TextBox(), "Teléfono del pagador (opcional)");
        _bank = Add(new TextBox(), "Banco del pagador (opcional)");
        _expires = AddStepper(new TextBox { Text = "30" }, "Minutos de vigencia del cobro",
            step: 5m, minimum: 1m);
        _notes = Add(new TextBox(), "Nota interna (opcional)");
        AddNote("El cobro queda pendiente hasta que llegue el aviso de crédito del banco " +
                "o hasta que un cajero lo verifique con la referencia.");
    }

    protected override void OnAccept()
    {
        decimal? ves = null;
        decimal? usd = null;
        if (!string.IsNullOrWhiteSpace(_amountVes.Text))
            ves = ParseDecimal(_amountVes, "Monto en bolívares");
        if (!string.IsNullOrWhiteSpace(_amountUsd.Text))
            usd = ParseDecimal(_amountUsd, "Monto en dólares");
        if (ves is null && usd is null)
            throw new InvalidOperationException("Indique el monto en bolívares o en dólares.");

        var minutes = int.TryParse(_expires.Text.Trim(), out var parsed) && parsed > 0 ? parsed : 30;
        Result = new CreatePagoMovilChargeRequest(
            usd,
            ves,
            Clean(_reference.Text),
            Clean(_phone.Text),
            Clean(_bank.Text),
            Clean(_notes.Text),
            minutes);
        base.OnAccept();
    }

    private static string? Clean(string value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>Verificación manual de un cobro con la referencia que da el cliente.</summary>
public sealed class VerifyPagoMovilDialog : FormDialog
{
    private readonly TextBox _reference;
    private readonly TextBox _phone;
    private readonly TextBox _bank;
    private readonly TextBox _notes;

    public VerifyPagoMovilChargeRequest? Result { get; private set; }

    public VerifyPagoMovilDialog(PagoMovilChargeDto charge)
        : base($"Verificar cobro {charge.Number}",
            $"Monto: Bs {charge.AmountVes:N2} ($ {charge.AmountUsd:N2}).")
    {
        _reference = Add(new TextBox { Text = charge.Reference ?? string.Empty },
            "Referencia del pago");
        _phone = Add(new TextBox { Text = charge.PayerPhone ?? string.Empty },
            "Teléfono del pagador (opcional)");
        _bank = Add(new TextBox { Text = charge.PayerBank ?? string.Empty },
            "Banco del pagador (opcional)");
        _notes = Add(new TextBox(), "Nota de la verificación (opcional)");
        AddNote("Use esta opción cuando el cliente muestra el comprobante y el aviso aún no llegó. " +
                "Si el crédito ya existe, se aplica y no se duplica.");
    }

    protected override void OnAccept()
    {
        if (string.IsNullOrWhiteSpace(_reference.Text))
            throw new InvalidOperationException("Indique la referencia del pago.");

        Result = new VerifyPagoMovilChargeRequest(
            _reference.Text.Trim(),
            string.IsNullOrWhiteSpace(_phone.Text) ? null : _phone.Text.Trim(),
            string.IsNullOrWhiteSpace(_bank.Text) ? null : _bank.Text.Trim(),
            null,
            string.IsNullOrWhiteSpace(_notes.Text) ? null : _notes.Text.Trim());
        base.OnAccept();
    }
}

/// <summary>Aplica un aviso de crédito que no se concilió automáticamente.</summary>
public sealed class AssignPagoMovilPaymentDialog : FormDialog
{
    private readonly ComboBox _charge;

    public long? ChargeId { get; private set; }

    public AssignPagoMovilPaymentDialog(PagoMovilPaymentDto payment, List<PagoMovilChargeDto> charges)
        : base("Asignar crédito a un cobro",
            $"Crédito Bs {payment.AmountVes:N2} · referencia {payment.Reference}.")
    {
        _charge = AddCombo("Cobro pendiente",
            charges.Select(c => new Option<PagoMovilChargeDto>(c,
                $"{c.Number} · Bs {c.AmountVes:N2} · {c.CreatedUtc.ToLocalTime():dd/MM HH:mm}")));
    }

    protected override void OnAccept()
    {
        if (_charge.SelectedItem is not Option<PagoMovilChargeDto> option)
            throw new InvalidOperationException("Seleccione un cobro pendiente.");
        ChargeId = option.Value.Id;
        base.OnAccept();
    }
}
