using CyberManager.Shared.Domain;

namespace CyberManager.Shared.Dtos;

// ---- fidelización ----

public record LoyaltySummaryDto(int CustomerId, int Balance, int EarnedTotal, int RedeemedTotal,
    decimal PointsPerUsd, decimal UsdPerPoint);

public record LoyaltyLedgerDto(long Id, int CustomerId, LoyaltyEntryType Type, int Points,
    int BalanceAfter, string? Reference, string Description, DateTime CreatedUtc);

public record SaveLoyaltyAdjustmentRequest(int CustomerId, int Points, string Description);

// ---- tienda web ----

public record StoreLoginRequest(string? Username, string? Password);
public record StoreLoginResponse(string Token, int CustomerId, string CustomerName, DateTime ExpiresUtc);
public record StoreMeDto(int CustomerId, string CustomerName, decimal Balance, int Points,
    int PrepaidMinutes, decimal PointsPerUsd, decimal UsdPerPoint);

public record StoreCatalogDto(
    List<ProductDto> Products, List<CategoryDto> Categories, List<TimePackageDto> Packages,
    decimal PointsPerUsd, decimal UsdPerPoint, string BusinessName);

public record StoreOrderItemDto(int ProductId, string Description, decimal Quantity,
    decimal UnitPrice, decimal TaxRate, decimal Total);

public record StoreOrderDto(
    long Id, string Number, int? CustomerId, string? CustomerName, int? StationId, int? SessionId,
    List<StoreOrderItemDto> Items, decimal Subtotal, decimal Discount, decimal Tax, decimal Total,
    int PointsUsed, StoreOrderStatus Status, string? RejectionReason, long? SaleId,
    DateTime CreatedUtc, DateTime? ResolvedUtc);

public record CreateStoreOrderRequest(
    List<StoreOrderItemRequest> Items, int PointsToUse = 0, int? StationId = null);
public record StoreOrderItemRequest(int ProductId, decimal Quantity);
public record StoreOrderDecisionRequest(string? Reason = null);

// ---- tarjetas PIN ----

public record PinCardDto(int Id, string Label, string? Last4, int Minutes, decimal CreditUsd,
    int? ProductId, PinCardStatus Status, int? CustomerId, DateTime? ActivatedUtc,
    DateTime? RedeemedUtc, DateTime CreatedUtc);

public record GeneratePinCardsRequest(int Count, int Minutes, decimal CreditUsd,
    int? ProductId = null, string? LabelPrefix = null);
public record GeneratedCodesDto(List<string> Codes);

public record RedeemPinCardRequest(string Code);

// ---- hotspot ----

public record HotspotProfileDto(int Id, string Name, int Minutes, int? SpeedLimitKbps,
    bool Active, DateTime CreatedUtc, int? ZoneId = null, string? Description = null);
public record SaveHotspotProfileRequest(string Name, int Minutes, int? SpeedLimitKbps, bool Active,
    int? ZoneId = null, string? Description = null);

/// <summary>Configuración completa de una zona Wi-Fi.</summary>
public sealed class HotspotZoneDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Ssid { get; set; }
    public string? NetworkStart { get; set; }
    public string? NetworkEnd { get; set; }
    public string? Gateway { get; set; }
    public string? DnsServers { get; set; }
    public HotspotProviderKind Provider { get; set; }
    public string? ControllerHost { get; set; }
    public int? ControllerPort { get; set; }
    public string? ControllerUsername { get; set; }
    public bool HasControllerSecret { get; set; }
    public bool ControllerUseSsl { get; set; }
    public bool ControllerAllowInvalidCert { get; set; }
    public string? ControllerProfile { get; set; }
    public string PortalTitle { get; set; } = string.Empty;
    public string? PortalMessage { get; set; }
    public string? PortalLogoPath { get; set; }
    public string PortalLanguage { get; set; } = "es";
    public bool RequireTerms { get; set; }
    public string? TermsText { get; set; }
    public bool AllowVouchers { get; set; }
    public bool AllowCustomerLogin { get; set; }
    public int CustomerSessionMinutes { get; set; }
    public bool FreeTrialEnabled { get; set; }
    public int FreeTrialMinutes { get; set; }
    public bool AllowPurchases { get; set; }
    public bool ShowDataUsage { get; set; }
    public int SimultaneousSessions { get; set; }
    public int MaxDevices { get; set; }
    public int AutoRestartHours { get; set; }
    public int LogRetentionDays { get; set; }
    public string? AllowedPorts { get; set; }
    public string? WalledGarden { get; set; }
    public string? BlockedMacs { get; set; }
    public int? DefaultProfileId { get; set; }
    public string? DefaultProfileName { get; set; }
    public bool Active { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
    public int ActiveSessions { get; set; }
    public int TotalSessions { get; set; }
}

/// <summary>Datos editables de una zona. La contraseña vacía conserva la actual.</summary>
public sealed class SaveHotspotZoneRequest
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public string? Ssid { get; set; }
    public string? NetworkStart { get; set; }
    public string? NetworkEnd { get; set; }
    public string? Gateway { get; set; }
    public string? DnsServers { get; set; }
    public HotspotProviderKind Provider { get; set; }
    public string? ControllerHost { get; set; }
    public int? ControllerPort { get; set; }
    public string? ControllerUsername { get; set; }
    public string? ControllerSecret { get; set; }
    public bool ControllerUseSsl { get; set; }
    public bool ControllerAllowInvalidCert { get; set; }
    public string? ControllerProfile { get; set; }
    public string PortalTitle { get; set; } = "Wi-Fi";
    public string? PortalMessage { get; set; }
    public string? PortalLogoPath { get; set; }
    public string PortalLanguage { get; set; } = "es";
    public bool RequireTerms { get; set; }
    public string? TermsText { get; set; }
    public bool AllowVouchers { get; set; } = true;
    public bool AllowCustomerLogin { get; set; }
    public int CustomerSessionMinutes { get; set; } = 60;
    public bool FreeTrialEnabled { get; set; }
    public int FreeTrialMinutes { get; set; } = 15;
    public bool AllowPurchases { get; set; }
    public bool ShowDataUsage { get; set; } = true;
    public int SimultaneousSessions { get; set; }
    public int MaxDevices { get; set; }
    public int AutoRestartHours { get; set; }
    public int LogRetentionDays { get; set; } = 30;
    public string? AllowedPorts { get; set; }
    public string? WalledGarden { get; set; }
    public string? BlockedMacs { get; set; }
    public int? DefaultProfileId { get; set; }
    public bool Active { get; set; } = true;
}

public record HotspotZoneTestResultDto(bool Success, string Message, int LatencyMs);

public record HotspotPublicZoneDto(int Id, string Name, string? Ssid);

public record HotspotPublicProfileDto(int Id, string Name, int Minutes, int? SpeedLimitKbps);

public record HotspotPublicConfigDto(bool Enabled, int? ZoneId, string ZoneName, string? Ssid,
    string PortalTitle, string? PortalMessage, string? PortalLogoPath, string PortalLanguage,
    bool RequireTerms, string? TermsText, bool AllowVouchers, bool AllowCustomerLogin,
    bool FreeTrialEnabled, int FreeTrialMinutes, bool ShowDataUsage,
    List<HotspotPublicProfileDto> Profiles, List<HotspotPublicZoneDto> Zones);

public record HotspotOverviewDto(bool Enabled, int Zones, int ActiveZones, int ActiveSessions,
    int AvailableVouchers, long BytesIn, long BytesOut);

public record HotspotVoucherDto(int Id, string Label, string? Last4, int ProfileId,
    string ProfileName, int? ProductId, PinCardStatus Status, int? CustomerId,
    DateTime? ExpiresUtc, DateTime? ActivatedUtc, DateTime CreatedUtc,
    int? ZoneId = null, string? ZoneName = null);

public record GenerateHotspotVouchersRequest(int Count, int ProfileId, int? ProductId = null,
    int? ValidityDays = null, string? LabelPrefix = null, int? ZoneId = null);

public record HotspotLoginRequest(string? Code, string? MacAddress = null, string? IpAddress = null,
    int? ZoneId = null, bool AcceptTerms = false);
public record HotspotCustomerLoginRequest(string? Username, string? Password, int? ZoneId = null,
    string? MacAddress = null, bool AcceptTerms = false);
public record HotspotFreeTrialRequest(int? ZoneId = null, string? MacAddress = null,
    bool AcceptTerms = false);

/// <summary>Cambio rápido de la prueba gratuita por dispositivo de una zona.</summary>
public record HotspotFreeTrialSettingsRequest(bool Enabled, int Minutes = 15);
public record HotspotLoginResultDto(int SessionId, int Minutes, string ProfileName, DateTime EndsUtc,
    int? ZoneId = null, string? ZoneName = null, string? ProviderWarning = null,
    bool IsFreeTrial = false);
public record HotspotEndRequest(string? MacAddress = null, int? SessionId = null);

public record HotspotSessionDto(int Id, int VoucherId, string VoucherLabel, int? CustomerId,
    string? CustomerName, string MacAddress, string? IpAddress, DateTime StartedUtc,
    DateTime EndsUtc, DateTime? EndedUtc, HotspotSessionStatus Status,
    int? ZoneId = null, string? ZoneName = null, string? DeviceName = null,
    long BytesIn = 0, long BytesOut = 0, DateTime? LastSeenUtc = null,
    HotspotEndReason EndReason = HotspotEndReason.None, bool IsFreeTrial = false);

public record HotspotSessionStatusDto(int Id, HotspotSessionStatus Status, DateTime StartedUtc,
    DateTime EndsUtc, DateTime? EndedUtc, int RemainingSeconds, string? ZoneName,
    string? ProfileName, bool ShowDataUsage, long BytesIn, long BytesOut, bool IsFreeTrial);

// ---- impresión ----

public record PrintJobDto(int Id, int? StationId, string? StationName, int? CustomerId,
    string FileName, string ContentType, int Pages, int Copies, string PrinterName,
    decimal Cost, PrintJobStatus Status, string? RejectionReason, DateTime CreatedUtc,
    DateTime? ResolvedUtc);

public record PrintDecisionRequest(string? Reason = null);

// ---- filtrado importado ----

public record ImportWebFilterRequest(List<WebFilterImportItem> Rules);
public record WebFilterImportItem(string Pattern, WebFilterRuleKind Kind, string? Category, string? Schedule, string? Notes);
public record WebFilterImportResult(int Added, int Skipped, int Total);
