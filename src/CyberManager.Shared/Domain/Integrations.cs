using CyberManager.Shared;

namespace CyberManager.Shared.Domain;

/// <summary>
/// Movimiento de puntos de fidelización. Es un ledger inmutable: el saldo del cliente
/// se recalcula sumando entradas y nunca se edita una entrada existente.
/// </summary>
public class LoyaltyLedgerEntry
{
    public long Id { get; set; }
    public int CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public LoyaltyEntryType Type { get; set; }
    public int Points { get; set; }
    public int BalanceAfter { get; set; }
    /// <summary>Clave de idempotencia (número de venta, pedido, etc.).</summary>
    public string? Reference { get; set; }
    public string Description { get; set; } = string.Empty;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Tarjeta PIN prepaga. El código nunca se guarda en texto plano: se usa el mismo
/// hasher PBKDF2 que las cuentas de la consola y del cliente.
/// </summary>
public class PinCard
{
    public int Id { get; set; }
    public string Label { get; set; } = string.Empty;
    public string CodeHash { get; set; } = string.Empty;
    public string CodeSalt { get; set; } = string.Empty;
    public string? Last4 { get; set; }
    public int Minutes { get; set; }
    public decimal CreditUsd { get; set; }
    /// <summary>Producto existente usado para vender/controlar el stock de la tarjeta.</summary>
    public int? ProductId { get; set; }
    public Product? Product { get; set; }
    public PinCardStatus Status { get; set; } = PinCardStatus.Available;
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public DateTime? ActivatedUtc { get; set; }
    public DateTime? RedeemedUtc { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Pedido de la tienda web. No duplica la entidad Sale: la venta se crea con el
/// servicio de ventas existente solo cuando el pedido es aprobado.
/// </summary>
public class StoreOrder
{
    public long Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public int? StationId { get; set; }
    public Station? Station { get; set; }
    public int? SessionId { get; set; }
    public string ItemsJson { get; set; } = "[]";
    public decimal Subtotal { get; set; }
    public decimal Discount { get; set; }
    public decimal Tax { get; set; }
    public decimal Total { get; set; }
    public int PointsUsed { get; set; }
    public StoreOrderStatus Status { get; set; } = StoreOrderStatus.Pending;
    public string? RejectionReason { get; set; }
    /// <summary>Venta generada al aprobar el pedido.</summary>
    public long? SaleId { get; set; }
    public int? ResolvedByUserId { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ResolvedUtc { get; set; }
}

/// <summary>Perfil de acceso inalámbrico (equivalente moderno del hotspot de CyberPlanet).</summary>
public class HotspotProfile
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public int Minutes { get; set; }
    public int? SpeedLimitKbps { get; set; }
    public bool Active { get; set; } = true;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>Voucher Wi-Fi. Se vende como un Product existente y se canjea en el portal.</summary>
public class HotspotVoucher
{
    public int Id { get; set; }
    public string Label { get; set; } = string.Empty;
    public string CodeHash { get; set; } = string.Empty;
    public string CodeSalt { get; set; } = string.Empty;
    public string? Last4 { get; set; }
    public int ProfileId { get; set; }
    public HotspotProfile? Profile { get; set; }
    public int? ProductId { get; set; }
    public int? CustomerId { get; set; }
    public PinCardStatus Status { get; set; } = PinCardStatus.Available;
    public DateTime? ExpiresUtc { get; set; }
    public DateTime? ActivatedUtc { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>Sesión Wi-Fi abierta en el portal cautivo.</summary>
public class HotspotSession
{
    public int Id { get; set; }
    public int VoucherId { get; set; }
    public HotspotVoucher? Voucher { get; set; }
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public string MacAddress { get; set; } = string.Empty;
    public string? IpAddress { get; set; }
    public DateTime StartedUtc { get; set; } = DateTime.UtcNow;
    public DateTime EndsUtc { get; set; }
    public DateTime? EndedUtc { get; set; }
    public HotspotSessionStatus Status { get; set; } = HotspotSessionStatus.Active;
}

/// <summary>
/// Trabajo de impresión pendiente de aprobación. El archivo se guarda en disco con
/// TTL; la base solo conserva metadatos. La impresión final la hace el agente o el
/// equipo mediante el endpoint de descarga.
/// </summary>
public class PrintJob
{
    public int Id { get; set; }
    public int? StationId { get; set; }
    public Station? Station { get; set; }
    public int? CustomerId { get; set; }
    public string FileName { get; set; } = "documento.pdf";
    public string ContentType { get; set; } = "application/pdf";
    public string FilePath { get; set; } = string.Empty;
    public int Pages { get; set; } = 1;
    public int Copies { get; set; } = 1;
    public string PrinterName { get; set; } = string.Empty;
    public decimal Cost { get; set; }
    public PrintJobStatus Status { get; set; } = PrintJobStatus.Pending;
    public int? ApprovedByUserId { get; set; }
    public string? RejectionReason { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime? ResolvedUtc { get; set; }
}
