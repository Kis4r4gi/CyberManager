namespace CyberManager.Shared.Domain;

/// <summary>
/// Cobro pendiente de Pago Móvil. Se crea en la consola con el monto que debe
/// pagar el cliente y queda a la espera del crédito en la cuenta del negocio.
/// No consulta al banco: se verifica contra los avisos de crédito que llegan
/// por SMS o correo (o con la referencia que escribe el cajero).
/// </summary>
public class PagoMovilCharge
{
    public long Id { get; set; }
    /// <summary>Número visible del cobro (PM-000123).</summary>
    public string Number { get; set; } = string.Empty;
    /// <summary>Importe acordado en bolívares.</summary>
    public decimal AmountVes { get; set; }
    /// <summary>Equivalente en dólares con la tasa del momento del cobro.</summary>
    public decimal AmountUsd { get; set; }
    public decimal ExchangeRate { get; set; }
    /// <summary>Referencia del pago. Puede conocerse desde el inicio o completarse al verificar.</summary>
    public string? Reference { get; set; }
    public string? PayerPhone { get; set; }
    public string? PayerBank { get; set; }
    public string? Notes { get; set; }
    public PagoMovilChargeStatus Status { get; set; } = PagoMovilChargeStatus.Pending;
    public PagoMovilSource Source { get; set; } = PagoMovilSource.Manual;
    /// <summary>Venta de CyberManager asociada, si el cobro se creó para una venta.</summary>
    public long? SaleId { get; set; }
    public int? CreatedByUserId { get; set; }
    public int? VerifiedByUserId { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime ExpiresUtc { get; set; }
    public DateTime? VerifiedUtc { get; set; }
    /// <summary>Mensaje original que produjo la verificación automática, para auditoría.</summary>
    public string? RawMessage { get; set; }
}

/// <summary>
/// Crédito de Pago Móvil observado en un aviso del banco. Es único por
/// referencia: eso evita que un mismo pago se use para dos cobros.
/// </summary>
public class PagoMovilPayment
{
    public long Id { get; set; }
    public string Reference { get; set; } = string.Empty;
    public decimal AmountVes { get; set; }
    public decimal AmountUsd { get; set; }
    public decimal ExchangeRate { get; set; }
    public string? PayerPhone { get; set; }
    public string? PayerBank { get; set; }
    /// <summary>Fecha y hora del pago según el aviso del banco.</summary>
    public DateTime? PaidUtc { get; set; }
    /// <summary>Momento en que el servidor recibió el aviso.</summary>
    public DateTime ReceivedUtc { get; set; } = DateTime.UtcNow;
    public PagoMovilSource Source { get; set; } = PagoMovilSource.Sms;
    public PagoMovilPaymentStatus Status { get; set; } = PagoMovilPaymentStatus.Unmatched;
    public long? ChargeId { get; set; }
    public PagoMovilCharge? Charge { get; set; }
    /// <summary>Remitente del SMS o del correo, para diagnóstico.</summary>
    public string? Sender { get; set; }
    public string? RawMessage { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}
