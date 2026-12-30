using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using CyberManager.Desktop.Api;
using CyberManager.Shared;
using CyberManager.Shared.Dtos;

namespace CyberManager.Desktop.Api;

/// <summary>Acceso tipado a la API del servidor.</summary>
public class CyberApi : ApiClient
{
    public CyberApi(string baseUrl, TimeSpan? timeout = null) : base(baseUrl, timeout) { }

    // ---- auth ----
    public async Task<LoginResponse> LoginAsync(string username, string password)
    {
        var result = await PostAsync<LoginResponse>("/api/auth/login", new LoginRequest(username, password));
        Token = result.Token;
        return result;
    }

    public Task LogoutAsync()
    {
        Token = null;
        return Task.CompletedTask;
    }

    public Task<string> GetCurrentUsernameAsync()
        => GetAsync<string>("/api/auth/me");

    // ---- tablero / equipos ----
    public Task<DashboardDto> DashboardAsync() => GetAsync<DashboardDto>("/api/dashboard");
    public Task<List<StationDto>> StationsAsync() => GetAsync<List<StationDto>>("/api/stations");
    public Task<List<SessionDto>> ActiveSessionsAsync() => GetAsync<List<SessionDto>>("/api/sessions/active");
    public Task<BootstrapDto> BootstrapAsync() => GetAsync<BootstrapDto>("/api/catalog");

    public Task<SessionDto> StartSessionAsync(StartSessionRequest req) => PostAsync<SessionDto>("/api/sessions/start", req);
    public Task<SessionConsumptionDto> SessionConsumptionAsync(int id) => GetAsync<SessionConsumptionDto>($"/api/sessions/{id}/consumption");
    public Task<SessionDto> StopSessionAsync(int id, StopSessionRequest req) => PostAsync<SessionDto>($"/api/sessions/{id}/stop", req);
    public Task<SessionDto> ExtendSessionAsync(int id, ExtendSessionRequest req) => PostAsync<SessionDto>($"/api/sessions/{id}/extend", req);
    public Task<SessionDto> PauseSessionAsync(int id, bool pause) => PostAsync<SessionDto>($"/api/sessions/{id}/pause", new PauseSessionRequest(id, pause));
    public Task<SessionDto> TransferSessionAsync(int id, int target) => PostAsync<SessionDto>($"/api/sessions/{id}/transfer", new TransferSessionRequest(id, target));

    public Task CommandAsync(int stationId, AgentCommandType command, string? argument = null)
        => PostAsync($"/api/stations/{stationId}/command", new StationCommandRequest(command, argument));

    public Task<StationDto> MaintenanceAsync(int stationId, bool enabled)
        => PostAsync<StationDto>($"/api/stations/{stationId}/maintenance?enabled={enabled.ToString().ToLower()}", new { });

    /// <summary>Envía un paquete Wake on LAN al equipo (requiere MAC configurada).</summary>
    public Task WakeStationAsync(int stationId)
        => PostAsync($"/api/stations/{stationId}/wake", new { });

    public Task<StationDto> SaveStationAsync(int? id, SaveStationRequest req)
        => id is int sid ? PutAsync<StationDto>($"/api/stations/{sid}", req) : PostAsync<StationDto>("/api/stations", req);

    public Task DeleteStationAsync(int id) => DeleteAsync($"/api/stations/{id}");

    public Task<bool> StationHasActiveSessionsAsync(int id)
        => GetAsync<bool>($"/api/stations/{id}/has-active-sessions");

    public Task<StationDto> DeactivateStationAsync(int id)
        => PostAsync<StationDto>($"/api/stations/{id}/deactivate", new { Active = false });

    public Task<StationConfigDto> StationConfigAsync(int id) => GetAsync<StationConfigDto>($"/api/stations/{id}/config");

    public Task<object> RegenerateTokenAsync(int id) => PostAsync<object>($"/api/stations/{id}/token", new { });
    public Task ReorderStationsAsync(List<int> stationIds)
        => PostAsync("/api/stations/reorder", new ReorderStationsRequest(stationIds));

    // ---- descubrimiento y actualización de clientes ----
    /// <summary>Busca en la red local las estaciones instaladas (UDP 5092/5093).</summary>
    public Task<List<DiscoveredStationDto>> ScanNetworkAsync()
        => PostAsync<List<DiscoveredStationDto>>("/api/stations/scan", new { });

    /// <summary>Da de alta o actualiza los equipos encontrados y les envía su token.</summary>
    public Task<DiscoveryApplyResult> ApplyDiscoveryAsync(List<DiscoveryApplyItem> stations)
        => PostAsync<DiscoveryApplyResult>("/api/stations/scan/apply",
            new ApplyDiscoveryRequest(stations));

    public Task<ClientUpdateStatusDto> ClientUpdateStatusAsync()
        => GetAsync<ClientUpdateStatusDto>("/api/client-update/status");

    /// <summary>Ejecuta el solucionador de problemas con reglas y, si se pide, IA en la nube.</summary>
    public Task<TroubleshootReportDto> DiagnoseAsync(TroubleshootRequestDto request)
        => PostAsync<TroubleshootReportDto>("/api/troubleshoot/diagnose", request);

    /// <summary>Avisa a estaciones y agentes que hay un paquete de cliente nuevo.</summary>
    public Task NotifyClientUpdateAsync(int? stationId = null)
        => PostAsync(stationId is int id
            ? $"/api/client-update/notify?stationId={id}"
            : "/api/client-update/notify", new { });

    // ---- catálogo ----
    public Task<List<ProductDto>> ProductsAsync(bool includeInactive = false)
        => GetAsync<List<ProductDto>>($"/api/products?includeInactive={includeInactive.ToString().ToLower()}");

    public Task<ProductDto> SaveProductAsync(int? id, SaveProductRequest req)
        => id is int pid ? PutAsync<ProductDto>($"/api/products/{pid}", req) : PostAsync<ProductDto>("/api/products", req);

    public Task DeleteProductAsync(int id) => DeleteAsync($"/api/products/{id}");

    public Task<List<CategoryDto>> CategoriesAsync() => GetAsync<List<CategoryDto>>("/api/categories");
    public Task<CategoryDto> SaveCategoryAsync(int? id, SaveCategoryRequest req)
        => id is int cid ? PutAsync<CategoryDto>($"/api/categories/{cid}", req) : PostAsync<CategoryDto>("/api/categories", req);

    public Task DeleteCategoryAsync(int id) => DeleteAsync($"/api/categories/{id}");

    public Task<List<RateDto>> RatesAsync() => GetAsync<List<RateDto>>("/api/rates");
    public Task<RateDto> SaveRateAsync(int? id, SaveRateRequest req)
        => id is int rid ? PutAsync<RateDto>($"/api/rates/{rid}", req) : PostAsync<RateDto>("/api/rates", req);

    public Task DeleteRateAsync(int id) => DeleteAsync($"/api/rates/{id}");

    public Task<List<ZoneDto>> ZonesAsync() => GetAsync<List<ZoneDto>>("/api/zones");
    public Task<ZoneDto> SaveZoneAsync(int? id, SaveZoneRequest req)
        => id is int zid ? PutAsync<ZoneDto>($"/api/zones/{zid}", req) : PostAsync<ZoneDto>("/api/zones", req);

    public Task DeleteZoneAsync(int id) => DeleteAsync($"/api/zones/{id}");

    public Task<List<TimePackageDto>> PackagesAsync() => GetAsync<List<TimePackageDto>>("/api/time-packages");
    public Task<TimePackageDto> SavePackageAsync(int? id, SaveTimePackageRequest req)
        => id is int pid ? PutAsync<TimePackageDto>($"/api/time-packages/{pid}", req) : PostAsync<TimePackageDto>("/api/time-packages", req);

    public Task DeletePackageAsync(int id) => DeleteAsync($"/api/time-packages/{id}");

    // ---- ventas ----
    public Task<SaleDto> CreateSaleAsync(CreateSaleRequest req) => PostAsync<SaleDto>("/api/sales", req);
    public Task<List<SaleDto>> SalesAsync(DateTime from, DateTime to)
        => GetAsync<List<SaleDto>>($"/api/sales?from={from:O}&to={to:O}");

    /// <summary>Busca tickets antiguos por número, cliente/RIF o producto dentro de un rango.</summary>
    public Task<List<SaleDto>> SearchSalesAsync(DateTime from, DateTime to, string? number = null,
        string? customer = null, string? product = null, SaleStatus? status = null, int? take = null)
    {
        var query = new List<string> { $"from={from:O}", $"to={to:O}" };
        if (!string.IsNullOrWhiteSpace(number)) query.Add($"number={Uri.EscapeDataString(number.Trim())}");
        if (!string.IsNullOrWhiteSpace(customer)) query.Add($"customer={Uri.EscapeDataString(customer.Trim())}");
        if (!string.IsNullOrWhiteSpace(product)) query.Add($"product={Uri.EscapeDataString(product.Trim())}");
        if (status is SaleStatus value) query.Add($"status={value}");
        if (take is int limit) query.Add($"take={limit}");
        return GetAsync<List<SaleDto>>($"/api/sales?{string.Join('&', query)}");
    }

    public Task<SaleDto> CancelSaleAsync(long id) => PostAsync<SaleDto>($"/api/sales/{id}/cancel", new { });
    public Task<InvoiceDto> InvoiceAsync(long id) => GetAsync<InvoiceDto>($"/api/sales/{id}/invoice");

    // ---- caja ----
    public Task<CashSessionDto> CashCurrentAsync() => GetAsync<CashSessionDto>("/api/cash/current");
    public Task<CashSessionDto> CashOpenAsync(CashOpenRequest req) => PostAsync<CashSessionDto>("/api/cash/open", req);
    public Task<CashSessionDto> CashAdjustOpeningAsync(CashOpeningAdjustmentRequest req)
        => PostAsync<CashSessionDto>("/api/cash/opening-amount", req);
    public Task<CashSessionDto> CashCloseAsync(CashCloseRequest req) => PostAsync<CashSessionDto>("/api/cash/close", req);
    public Task<CashSessionDto> CashMovementAsync(CashMovementRequest req) => PostAsync<CashSessionDto>("/api/cash/movements", req);
    public Task<List<CashReportRow>> CashHistoryAsync(DateTime from, DateTime to)
        => GetAsync<List<CashReportRow>>($"/api/reports/cash?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");

    // ---- inventario ----
    public Task<List<StockMovementDto>> StockMovementsAsync(int? productId = null)
        => GetAsync<List<StockMovementDto>>($"/api/stock/movements{(productId is int p ? $"?productId={p}" : string.Empty)}");

    public Task AddStockMovementAsync(StockMovementRequest req) => PostAsync("/api/stock/movements", req);
    public Task<List<SupplierDto>> SuppliersAsync() => GetAsync<List<SupplierDto>>("/api/suppliers");
    public Task<SupplierDto> SaveSupplierAsync(int? id, SaveSupplierRequest req)
        => id is int sid ? PutAsync<SupplierDto>($"/api/suppliers/{sid}", req) : PostAsync<SupplierDto>("/api/suppliers", req);
    public Task<List<PurchaseDto>> PurchasesAsync() => GetAsync<List<PurchaseDto>>("/api/purchases");
    public Task CreatePurchaseAsync(CreatePurchaseRequest req) => PostAsync("/api/purchases", req);

    // ---- pagos a proveedores ----
    public Task<List<SupplierBalanceDto>> SupplierBalancesAsync() => GetAsync<List<SupplierBalanceDto>>("/api/suppliers/balances");
    public Task<List<SupplierPaymentDto>> SupplierPaymentsAsync(int supplierId) => GetAsync<List<SupplierPaymentDto>>($"/api/suppliers/{supplierId}/payments");
    public Task<SupplierPaymentDto> CreateSupplierPaymentAsync(int supplierId, CreateSupplierPaymentRequest req) => PostAsync<SupplierPaymentDto>($"/api/suppliers/{supplierId}/payments", req);

    public Task<List<SupplierPaymentDto>> AllSupplierPaymentsAsync(DateTime? from = null, DateTime? to = null)
    {
        var query = new List<string>();
        if (from is DateTime f) query.Add($"from={f:yyyy-MM-dd}");
        if (to is DateTime t) query.Add($"to={t:yyyy-MM-dd}");
        var suffix = query.Count > 0 ? $"?{string.Join('&', query)}" : string.Empty;
        return GetAsync<List<SupplierPaymentDto>>($"/api/supplier-payments{suffix}");
    }

    // ---- clientes ----
    public Task<List<CustomerDto>> CustomersAsync(string? q = null, bool includeInactive = false)
    {
        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(q)) query.Add($"q={Uri.EscapeDataString(q)}");
        if (includeInactive) query.Add("includeInactive=true");
        var suffix = query.Count > 0 ? $"?{string.Join('&', query)}" : string.Empty;
        return GetAsync<List<CustomerDto>>($"/api/customers{suffix}");
    }

    public Task<CustomerDto> SaveCustomerAsync(int? id, SaveCustomerRequest req)
        => id is int cid ? PutAsync<CustomerDto>($"/api/customers/{cid}", req) : PostAsync<CustomerDto>("/api/customers", req);

    public Task DeleteCustomerAsync(int id) => DeleteAsync($"/api/customers/{id}");

    public Task<CustomerDto> RechargeAsync(int id, RechargeRequest req) => PostAsync<CustomerDto>($"/api/customers/{id}/recharge", req);
    public Task<List<CustomerTransactionDto>> CustomerTransactionsAsync(int id) => GetAsync<List<CustomerTransactionDto>>($"/api/customers/{id}/transactions");

    // ---- reservas ----
    public Task<List<ReservationDto>> ReservationsAsync() => GetAsync<List<ReservationDto>>("/api/reservations");
    public Task SaveReservationAsync(int? id, SaveReservationRequest req)
    {
        if (id is int rid) return PutAsync($"/api/reservations/{rid}", req);
        return PostAsync("/api/reservations", req);
    }
    public Task CancelReservationAsync(int id) => DeleteAsync($"/api/reservations/{id}");

    // ---- tasas ----
    public Task<ExchangeRateDto> TodayRateAsync() => GetAsync<ExchangeRateDto>("/api/exchange-rates/today");
    public Task<ExchangeRateDto> SetRateAsync(SetExchangeRateRequest req) => PostAsync<ExchangeRateDto>("/api/exchange-rates", req);
    public Task<BcvRateDto> FetchBcvRateAsync() => PostAsync<BcvRateDto>("/api/exchange-rates/bcv", new { });
    public Task<List<ExchangeRateDto>> RateHistoryAsync() => GetAsync<List<ExchangeRateDto>>("/api/exchange-rates");

    // ---- reportes ----
    public Task<ReportSummaryDto> ReportSummaryAsync(DateTime from, DateTime to)
        => GetAsync<ReportSummaryDto>($"/api/reports/summary?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");
    public Task<List<SalesReportRow>> ReportSalesAsync(DateTime from, DateTime to)
        => GetAsync<List<SalesReportRow>>($"/api/reports/sales?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");
    public Task<List<ProductReportRow>> ReportProductsAsync(DateTime from, DateTime to)
        => GetAsync<List<ProductReportRow>>($"/api/reports/products?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");
    public Task<List<StationReportRow>> ReportStationsAsync(DateTime from, DateTime to)
        => GetAsync<List<StationReportRow>>($"/api/reports/stations?from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");
    public Task<List<InventoryReportRow>> ReportInventoryAsync() => GetAsync<List<InventoryReportRow>>("/api/reports/inventory");
    public Task<DailyClosingDto> DailyClosingAsync(DateTime date)
        => GetAsync<DailyClosingDto>($"/api/reports/daily-closing?date={date:yyyy-MM-dd}");

    public Task<DailyReportEmailResultDto> SendDailyClosingEmailAsync(DateTime date, bool force = false)
        => PostAsync<DailyReportEmailResultDto>(
            $"/api/reports/daily-closing/email?date={date:yyyy-MM-dd}&force={(force ? "true" : "false")}",
            new DailyReportEmailRequest(date, force));

    public Task<DailyReportEmailResultDto> SendTestEmailAsync(TestEmailRequest? request = null)
        => PostAsync<DailyReportEmailResultDto>("/api/reports/daily-closing/email/test",
            request ?? new TestEmailRequest());

    // ---- galería de fondos ----
    public Task<List<WallpaperDto>> WallpapersAsync() => GetAsync<List<WallpaperDto>>("/api/wallpapers");
    public Task<WallpaperPlaylistDto> WallpaperPlaylistAsync() => GetAsync<WallpaperPlaylistDto>("/api/wallpapers/playlist");
    public Task<byte[]> WallpaperFileAsync(int id) => GetBytesAsync($"/api/wallpapers/{id}/file");

    public Task<WallpaperDto> UploadWallpaperAsync(string fileName, byte[] data, string contentType,
        string? name = null, int? sortOrder = null)
    {
        var fields = new List<KeyValuePair<string, string>>();
        if (!string.IsNullOrWhiteSpace(name))
            fields.Add(new KeyValuePair<string, string>("name", name));
        if (sortOrder is int order)
            fields.Add(new KeyValuePair<string, string>("sortOrder", order.ToString()));

        return PostFileAsync<WallpaperDto>("/api/wallpapers", "file", fileName, contentType, data, fields);
    }

    /// <summary>Reemplaza la imagen de un fondo existente (sincronización desde la carpeta local).</summary>
    public Task<WallpaperDto> UpdateWallpaperFileAsync(int id, string fileName, byte[] data,
        string contentType, string? name = null, int? sortOrder = null, bool? active = null)
    {
        var fields = new List<KeyValuePair<string, string>>();
        if (!string.IsNullOrWhiteSpace(name))
            fields.Add(new KeyValuePair<string, string>("name", name));
        if (sortOrder is int order)
            fields.Add(new KeyValuePair<string, string>("sortOrder", order.ToString()));
        if (active is bool isActive)
            fields.Add(new KeyValuePair<string, string>("active", isActive.ToString()));

        return PutFileAsync<WallpaperDto>($"/api/wallpapers/{id}/file", "file", fileName,
            contentType, data, fields);
    }

    public Task<WallpaperDto> UpdateWallpaperAsync(int id, SaveWallpaperRequest req) => PutAsync<WallpaperDto>($"/api/wallpapers/{id}", req);

    public Task DeleteWallpaperAsync(int id) => DeleteAsync($"/api/wallpapers/{id}");

    public Task<WallpaperPlaylistDto> ApplyWallpaperAsync(ApplyWallpaperSettingsRequest req) => PostAsync<WallpaperPlaylistDto>("/api/wallpapers/apply", req);

    // ---- videos promocionales ----
    public Task<List<PromoVideoDto>> PromoVideosAsync() => GetAsync<List<PromoVideoDto>>("/api/promo-videos");
    public Task<PromoVideoPlaylistDto> PromoVideoPlaylistAsync() => GetAsync<PromoVideoPlaylistDto>("/api/promo-videos/playlist");

    /// <summary>Sube un video leyéndolo del disco en bloques, sin cargarlo en memoria.</summary>
    public Task<PromoVideoDto> UploadPromoVideoAsync(string filePath, string? name = null, int? sortOrder = null)
    {
        var fileName = Path.GetFileName(filePath);
        var fields = new List<KeyValuePair<string, string>>
        {
            new("name", string.IsNullOrWhiteSpace(name)
                ? Path.GetFileNameWithoutExtension(filePath)
                : name.Trim())
        };
        if (sortOrder is int order)
            fields.Add(new KeyValuePair<string, string>("sortOrder", order.ToString()));

        return PostFileStreamAsync<PromoVideoDto>("/api/promo-videos", "file", fileName,
            PromoSettings.ContentType(Path.GetExtension(filePath)), File.OpenRead(filePath), fields);
    }

    /// <summary>Descarga un video a un archivo local sin cargarlo entero en memoria.</summary>
    public Task DownloadPromoVideoAsync(int id, string destination)
        => DownloadToFileAsync($"/api/promo-videos/{id}/file", destination);

    public Task<PromoVideoDto> UpdatePromoVideoAsync(int id, SavePromoVideoRequest req) => PutAsync<PromoVideoDto>($"/api/promo-videos/{id}", req);

    public Task DeletePromoVideoAsync(int id) => DeleteAsync($"/api/promo-videos/{id}");

    public Task<PromoVideoPlaylistDto> RefreshPromoVideosAsync() => PostAsync<PromoVideoPlaylistDto>("/api/promo-videos/refresh", new { });

    // ---- NetFiltroWeb ----
    public Task<List<WebFilterRuleDto>> WebFilterRulesAsync() => GetAsync<List<WebFilterRuleDto>>("/api/webfilter");

    public Task<WebFilterRuleDto> SaveWebFilterRuleAsync(int? id, SaveWebFilterRuleRequest req)
        => id is int rid
            ? PutAsync<WebFilterRuleDto>($"/api/webfilter/{rid}", req)
            : PostAsync<WebFilterRuleDto>("/api/webfilter", req);

    public Task DeleteWebFilterRuleAsync(int id) => DeleteAsync($"/api/webfilter/{id}");

    public Task<object> RestoreWebFilterDefaultsAsync() => PostAsync<object>("/api/webfilter/restore", new { });

    // ---- respaldos de la base de datos ----
    public Task<BackupListDto> BackupsAsync() => GetAsync<BackupListDto>("/api/backups");

    public Task<BackupFileDto> CreateBackupAsync() => PostAsync<BackupFileDto>("/api/backups", new { });

    /// <summary>Cambia la carpeta de respaldos del servidor. Null restablece la predeterminada.</summary>
    public Task<BackupListDto> SetBackupFolderAsync(string? folder)
        => PutAsync<BackupListDto>("/api/backups/folder", new SetBackupFolderRequest(folder));

    public Task<byte[]> DownloadBackupAsync(string fileName) => GetBytesAsync($"/api/backups/{Uri.EscapeDataString(fileName)}/download");

    public Task<RestoreBackupResultDto> RestoreStoredBackupAsync(string fileName) => PostAsync<RestoreBackupResultDto>(
        $"/api/backups/{Uri.EscapeDataString(fileName)}/restore", new { });

    public Task<RestoreBackupResultDto> RestoreBackupUploadAsync(string fileName, byte[] data) => PostFileAsync<RestoreBackupResultDto>("/api/backups/restore-upload", "file",
        fileName, "application/octet-stream", data);

    // ---- configuración / usuarios ----
    public Task<Dictionary<string, string>> SettingsAsync() => GetAsync<Dictionary<string, string>>("/api/settings");
    public Task<Dictionary<string, string>> SaveSettingsAsync(Dictionary<string, string> values) => PutAsync<Dictionary<string, string>>("/api/settings", values);

    // ---- logo del negocio ----
    public Task<BusinessLogoDto> BusinessLogoAsync() => GetAsync<BusinessLogoDto>("/api/settings/business-logo");

    public Task<BusinessLogoDto> SaveBusinessLogoAsync(string dataUrl)
        => PutAsync<BusinessLogoDto>("/api/settings/business-logo", new SaveBusinessLogoRequest(dataUrl));

    public Task DeleteBusinessLogoAsync() => DeleteAsync("/api/settings/business-logo");
    public Task<List<UserDto>> UsersAsync() => GetAsync<List<UserDto>>("/api/users");
    public Task<UserDto> CreateUserAsync(CreateUserRequest req) => PostAsync<UserDto>("/api/users", req);
    public Task<UserDto> UpdateUserAsync(int id, UpdateUserRequest req) => PutAsync<UserDto>($"/api/users/{id}", req);
    public Task DeactivateUserAsync(int id) => DeleteAsync($"/api/users/{id}");
    public Task DeleteUserPermanentlyAsync(int id) => DeleteAsync($"/api/users/{id}/permanent");

    // ---- notas compartidas ----
    public Task<List<SharedNoteDto>> SharedNotesAsync() => GetAsync<List<SharedNoteDto>>("/api/shared-notes");

    public Task<SharedNoteDto> CreateSharedNoteAsync(string text)
        => PostAsync<SharedNoteDto>("/api/shared-notes", new SaveSharedNoteRequest(text));

    public Task DeleteSharedNoteAsync(long id) => DeleteAsync($"/api/shared-notes/{id}");

    // ---- Pago Móvil ----
    public Task<List<PagoMovilChargeDto>> PagoMovilChargesAsync(DateTime? from = null,
        DateTime? to = null, PagoMovilChargeStatus? status = null, int take = 300)
    {
        var args = new List<string> { $"take={take}" };
        if (from is DateTime f) args.Add($"from={Uri.EscapeDataString(f.ToUniversalTime().ToString("O"))}");
        if (to is DateTime t) args.Add($"to={Uri.EscapeDataString(t.ToUniversalTime().ToString("O"))}");
        if (status is PagoMovilChargeStatus s) args.Add($"status={s}");
        return GetAsync<List<PagoMovilChargeDto>>($"/api/pagos-movil/charges?{string.Join("&", args)}");
    }

    public Task<PagoMovilChargeDto> CreatePagoMovilChargeAsync(CreatePagoMovilChargeRequest req)
        => PostAsync<PagoMovilChargeDto>("/api/pagos-movil/charges", req);

    public Task<PagoMovilChargeDto> VerifyPagoMovilChargeAsync(long id, VerifyPagoMovilChargeRequest req)
        => PostAsync<PagoMovilChargeDto>($"/api/pagos-movil/charges/{id}/verify", req);

    public Task<PagoMovilChargeDto> RejectPagoMovilChargeAsync(long id, string? reason)
        => PostAsync<PagoMovilChargeDto>($"/api/pagos-movil/charges/{id}/reject",
            new RejectPagoMovilChargeRequest(reason));

    public Task<List<PagoMovilPaymentDto>> PagoMovilPaymentsAsync(PagoMovilPaymentStatus? status = null,
        int take = 200)
        => GetAsync<List<PagoMovilPaymentDto>>(
            $"/api/pagos-movil/payments?take={take}{(status is PagoMovilPaymentStatus s ? $"&status={s}" : string.Empty)}");

    public Task<PagoMovilPaymentDto> AssignPagoMovilPaymentAsync(long paymentId, long chargeId)
        => PostAsync<PagoMovilPaymentDto>($"/api/pagos-movil/payments/{paymentId}/assign",
            new AssignPagoMovilPaymentRequest(chargeId));

    public Task<PagoMovilIngestResult> IngestPagoMovilAsync(PagoMovilIngestRequest req)
        => PostAsync<PagoMovilIngestResult>("/api/pagos-movil/payments", req);

    public Task<PagoMovilParseResult> ParsePagoMovilAsync(string text)
        => PostAsync<PagoMovilParseResult>("/api/pagos-movil/parse", new PagoMovilParseRequest(text));

    public Task<PagoMovilSettingsDto> PagoMovilSettingsAsync()
        => GetAsync<PagoMovilSettingsDto>("/api/pagos-movil/settings");

    public Task<PagoMovilSettingsDto> SavePagoMovilSettingsAsync(PagoMovilSettingsRequest req)
        => PutAsync<PagoMovilSettingsDto>("/api/pagos-movil/settings", req);

    public Task<PagoMovilSettingsDto> ResetPagoMovilTokenAsync()
        => PostAsync<PagoMovilSettingsDto>("/api/pagos-movil/settings/token", new { });

    // ---- actualizaciones publicadas en GitHub ----
    public Task<UpdateInfoDto> LatestUpdateAsync(bool refresh = false, bool cached = false)
        => GetAsync<UpdateInfoDto>(
            $"/api/updates/latest?refresh={(refresh ? "true" : "false")}&cached={(cached ? "true" : "false")}");

    public Task<UpdateInfoDto> DismissUpdateAsync(string version) => PostAsync<UpdateInfoDto>("/api/updates/dismiss", new DismissUpdateRequest(version));

    /// <summary>Pide al servidor que descargue, instale y reinicie con la versión indicada.</summary>
    public Task<ServerUpdateStatusDto> StartServerUpdateAsync(string version)
        => PostAsync<ServerUpdateStatusDto>("/api/updates/install",
            new StartServerUpdateRequest(version));

    /// <summary>Consulta el avance de la actualización del servidor.</summary>
    public Task<ServerUpdateStatusDto> ServerUpdateStatusAsync()
        => GetAsync<ServerUpdateStatusDto>("/api/updates/install/status");

    /// <summary>Envía un paquete ZIP seleccionado manualmente para actualizar el servidor.</summary>
    public Task<ServerUpdateStatusDto> StartManualServerUpdateAsync(string fileName, byte[] data)
        => PostFileAsync<ServerUpdateStatusDto>("/api/updates/install/manual", "file", fileName,
            "application/zip", data);

    /// <summary>Comprueba que el servidor esté activo y con qué versión responde.</summary>
    public Task<ServerHealthDto> HealthAsync()
        => GetAsync<ServerHealthDto>("/api/health");

    // ---- integración de funcionalidades CyberPlanet ----
    public Task<List<StoreOrderDto>> StoreOrdersAsync(StoreOrderStatus? status = null)
        => GetAsync<List<StoreOrderDto>>($"/api/admin/store/orders{(status is StoreOrderStatus s ? $"?status={s}" : string.Empty)}");

    public Task<StoreOrderDto> ApproveStoreOrderAsync(long id)
        => PostAsync<StoreOrderDto>($"/api/admin/store/orders/{id}/approve", new { });

    public Task<StoreOrderDto> RejectStoreOrderAsync(long id, string? reason)
        => PostAsync<StoreOrderDto>($"/api/admin/store/orders/{id}/reject", new StoreOrderDecisionRequest(reason));

    public Task<LoyaltySummaryDto> LoyaltyAsync(int customerId) => GetAsync<LoyaltySummaryDto>($"/api/admin/loyalty/{customerId}");
    public Task<List<LoyaltyLedgerDto>> LoyaltyHistoryAsync(int customerId)
        => GetAsync<List<LoyaltyLedgerDto>>($"/api/admin/loyalty/{customerId}/history");

    public Task<LoyaltyLedgerDto> AdjustLoyaltyAsync(SaveLoyaltyAdjustmentRequest req)
        => PostAsync<LoyaltyLedgerDto>("/api/admin/loyalty/adjust", req);

    public Task<List<PinCardDto>> PinCardsAsync(PinCardStatus? status = null)
        => GetAsync<List<PinCardDto>>($"/api/admin/pincards{(status is PinCardStatus s ? $"?status={s}" : string.Empty)}");

    public Task<GeneratedCodesDto> GeneratePinCardsAsync(GeneratePinCardsRequest req)
        => PostAsync<GeneratedCodesDto>("/api/admin/pincards", req);

    public Task DisablePinCardAsync(int id) => DeleteAsync($"/api/admin/pincards/{id}");

    public Task<List<HotspotProfileDto>> HotspotProfilesAsync()
        => GetAsync<List<HotspotProfileDto>>("/api/admin/hotspot/profiles");

    public Task<HotspotProfileDto> SaveHotspotProfileAsync(int? id, SaveHotspotProfileRequest req)
        => id is int pid
            ? PutAsync<HotspotProfileDto>($"/api/admin/hotspot/profiles/{pid}", req)
            : PostAsync<HotspotProfileDto>("/api/admin/hotspot/profiles", req);

    public Task<GeneratedCodesDto> GenerateHotspotVouchersAsync(GenerateHotspotVouchersRequest req)
        => PostAsync<GeneratedCodesDto>("/api/admin/hotspot/vouchers", req);

    public Task<List<HotspotVoucherDto>> HotspotVouchersAsync(PinCardStatus? status = null)
        => GetAsync<List<HotspotVoucherDto>>($"/api/admin/hotspot/vouchers{(status is PinCardStatus s ? $"?status={s}" : string.Empty)}");

    public Task<List<HotspotSessionDto>> HotspotSessionsAsync(bool activeOnly = false)
        => GetAsync<List<HotspotSessionDto>>($"/api/admin/hotspot/sessions?activeOnly={activeOnly.ToString().ToLower()}");

    public Task EndHotspotSessionAsync(int id, HotspotSessionStatus status)
        => PostAsync($"/api/admin/hotspot/sessions/{id}/end?status={status}", new { });

    // ---- control de zona WiFi ----
    public Task<HotspotOverviewDto> HotspotOverviewAsync()
        => GetAsync<HotspotOverviewDto>("/api/admin/hotspot/overview");

    public Task<List<HotspotZoneDto>> HotspotZonesAsync()
        => GetAsync<List<HotspotZoneDto>>("/api/admin/hotspot/zones");

    public Task<HotspotZoneDto> SaveHotspotZoneAsync(int? id, SaveHotspotZoneRequest req)
        => id is int zid
            ? PutAsync<HotspotZoneDto>($"/api/admin/hotspot/zones/{zid}", req)
            : PostAsync<HotspotZoneDto>("/api/admin/hotspot/zones", req);

    public Task<HotspotZoneDto> SetHotspotZoneActiveAsync(int id, bool active)
        => PostAsync<HotspotZoneDto>(
            $"/api/admin/hotspot/zones/{id}/active?active={active.ToString().ToLower()}", new { });

    public Task<HotspotZoneDto> SetHotspotZoneFreeTrialAsync(int id, bool enabled, int minutes)
        => PostAsync<HotspotZoneDto>($"/api/admin/hotspot/zones/{id}/free-trial",
            new HotspotFreeTrialSettingsRequest(enabled, minutes));

    public Task<HotspotZoneTestResultDto> TestHotspotZoneAsync(int id)
        => PostAsync<HotspotZoneTestResultDto>($"/api/admin/hotspot/zones/{id}/test", new { });

    public Task DeleteHotspotZoneAsync(int id) => DeleteAsync($"/api/admin/hotspot/zones/{id}");

    public Task<List<PrintJobDto>> PrintJobsAsync(PrintJobStatus? status = null)
        => GetAsync<List<PrintJobDto>>($"/api/admin/print{(status is PrintJobStatus s ? $"?status={s}" : string.Empty)}");

    public Task<PrintJobDto> DecidePrintJobAsync(int id, bool approve, string? reason)
        => PostAsync<PrintJobDto>($"/api/admin/print/{id}/{(approve ? "approve" : "reject")}",
            new PrintDecisionRequest(reason));

    public Task<WebFilterImportResult> ImportWebFilterAsync(ImportWebFilterRequest req)
        => PostAsync<WebFilterImportResult>("/api/webfilter/import", req);
}

public static class AppPaths
{
    public static string DataDir(string app)
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CyberManager", app);
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static string ConfigFile(string app) => Path.Combine(DataDir(app), "config.json");
}

public class AppConfig
{
    public string ServerUrl { get; set; } = "http://127.0.0.1:5080";
    public string? LastUsername { get; set; }
    /// <summary>Nombre de esta caja o terminal; identifica el turno de caja en el servidor.</summary>
    public string TerminalName { get; set; } = Environment.MachineName;
    public int StationId { get; set; }

    /// <summary>
    /// Token en claro: solo existe en memoria. En disco se guarda cifrado con DPAPI
    /// para que otro usuario del equipo no pueda leerlo.
    /// </summary>
    [JsonIgnore]
    public string StationToken { get; set; } = string.Empty;

    /// <summary>Token cifrado con DPAPI (ámbito del usuario actual).</summary>
    public string? StationTokenProtected { get; set; }

    /// <summary>Token en claro escrito por versiones anteriores; se migra al guardar.</summary>
    [JsonPropertyName("StationToken")]
    public string? LegacyStationToken { get; set; }

    public string? StationIpAddress { get; set; }
    public string? StationMacAddress { get; set; }
    /// <summary>Idioma de la estación: "es" o "en".</summary>
    public string Language { get; set; } = "es";

    public static AppConfig Load(string app)
    {
        try
        {
            var file = AppPaths.ConfigFile(app);
            if (!File.Exists(file)) return new AppConfig();
            var config = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(file)) ?? new AppConfig();
            config.StationToken = TokenProtector.Unprotect(config.StationTokenProtected)
                ?? config.LegacyStationToken
                ?? string.Empty;
            config.LegacyStationToken = null;

            // Migración: las versiones anteriores guardaban el token en claro. Se cifra
            // en la primera carga, aunque el usuario no cambie nada en la configuración.
            if (config.StationTokenProtected is null && config.StationToken.Length > 0 &&
                TokenProtector.Protect(config.StationToken) is not null)
            {
                try { config.Save(app); } catch { /* carpeta de solo lectura */ }
            }

            return config;
        }
        catch
        {
            return new AppConfig();
        }
    }

    /// <summary>
    /// Guarda la configuración de forma atómica: escribe un archivo temporal y lo
    /// mueve sobre el definitivo. Un corte de luz no deja un JSON a medias.
    /// </summary>
    public void Save(string app)
    {
        StationTokenProtected = TokenProtector.Protect(StationToken);
        // Si DPAPI no está disponible, se mantiene el formato anterior para no
        // dejar la estación sin credencial.
        LegacyStationToken = StationTokenProtected is null && StationToken.Length > 0
            ? StationToken
            : null;

        var file = AppPaths.ConfigFile(app);
        var temp = file + ".tmp";
        var json = JsonSerializer.Serialize(this, new JsonSerializerOptions
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        });

        File.WriteAllText(temp, json);
        File.Move(temp, file, overwrite: true);
    }
}

/// <summary>Respuesta pública de /api/health.</summary>
public sealed record ServerHealthDto(
    string Status,
    string App,
    string Version,
    string IpAddress,
    string ServerUrl);
