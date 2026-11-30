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
    bool Active, DateTime CreatedUtc);
public record SaveHotspotProfileRequest(string Name, int Minutes, int? SpeedLimitKbps, bool Active);

public record HotspotVoucherDto(int Id, string Label, string? Last4, int ProfileId,
    string ProfileName, int? ProductId, PinCardStatus Status, int? CustomerId,
    DateTime? ExpiresUtc, DateTime? ActivatedUtc, DateTime CreatedUtc);

public record GenerateHotspotVouchersRequest(int Count, int ProfileId, int? ProductId = null,
    int? ValidityDays = null, string? LabelPrefix = null);

public record HotspotLoginRequest(string Code, string? MacAddress = null, string? IpAddress = null);
public record HotspotLoginResultDto(int SessionId, int Minutes, string ProfileName, DateTime EndsUtc);
public record HotspotEndRequest(string? MacAddress = null, int? SessionId = null);

public record HotspotSessionDto(int Id, int VoucherId, string VoucherLabel, int? CustomerId,
    string? CustomerName, string MacAddress, string? IpAddress, DateTime StartedUtc,
    DateTime EndsUtc, DateTime? EndedUtc, HotspotSessionStatus Status);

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
