namespace CyberManager.Shared.Dtos;

public record PagoMovilChargeDto(
    long Id,
    string Number,
    decimal AmountVes,
    decimal AmountUsd,
    decimal ExchangeRate,
    string? Reference,
    string? PayerPhone,
    string? PayerBank,
    string? Notes,
    PagoMovilChargeStatus Status,
    PagoMovilSource Source,
    long? SaleId,
    DateTime CreatedUtc,
    DateTime ExpiresUtc,
    DateTime? VerifiedUtc,
    string? VerifiedBy,
    long? PaymentId,
    string? PaymentReference,
    bool Expired);

public record PagoMovilPaymentDto(
    long Id,
    string Reference,
    decimal AmountVes,
    decimal AmountUsd,
    decimal ExchangeRate,
    string? PayerPhone,
    string? PayerBank,
    DateTime? PaidUtc,
    DateTime ReceivedUtc,
    PagoMovilSource Source,
    PagoMovilPaymentStatus Status,
    long? ChargeId,
    string? ChargeNumber,
    string? Sender,
    string? RawMessage);

public record CreatePagoMovilChargeRequest(
    decimal? AmountUsd,
    decimal? AmountVes,
    string? Reference,
    string? PayerPhone,
    string? PayerBank,
    string? Notes,
    int? ExpiresMinutes = null,
    long? SaleId = null);

public record VerifyPagoMovilChargeRequest(
    string? Reference,
    string? PayerPhone,
    string? PayerBank,
    DateTime? PaidUtc,
    string? Notes);

public record AssignPagoMovilPaymentRequest(long ChargeId);

public record PagoMovilIngestRequest(
    string Text,
    PagoMovilSource? Source = null,
    string? Sender = null,
    DateTime? ReceivedUtc = null);

public record RejectPagoMovilChargeRequest(string? Reason);

public record PagoMovilParseRequest(string Text);

public record PagoMovilIngestResult(
    bool Accepted,
    bool Duplicate,
    long? PaymentId,
    bool Matched,
    long? ChargeId,
    string Message);

public record PagoMovilParseResult(
    bool Parsed,
    string? Reference,
    decimal? AmountVes,
    string? PayerPhone,
    string? PayerBank,
    DateTime? PaidUtc,
    string? Error);

public record PagoMovilSettingsDto(
    bool Enabled,
    string IngestToken,
    decimal ToleranceVes,
    int WindowMinutes,
    bool AutoVerify,
    string IngestPath,
    IReadOnlyList<string> LocalUrls,
    string? PublicUrl,
    string PairingPayload);

public record PagoMovilSettingsRequest(
    bool Enabled,
    decimal ToleranceVes,
    int WindowMinutes,
    bool AutoVerify);
