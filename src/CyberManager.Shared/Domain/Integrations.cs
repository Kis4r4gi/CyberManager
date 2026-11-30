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

/// <summary>
/// Zona Wi-Fi: agrupa la red, el portal y el controlador de uno o varios puntos de
/// acceso. Es la configuración que CyberPlanet guardaba en una única fila; aquí se
/// pueden definir varias zonas (sucursales, SSID o routers distintos).
/// </summary>
public class HotspotZone
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    /// <summary>SSID que se muestra en el portal y en el panel.</summary>
    public string? Ssid { get; set; }

    // ---- red ----
    public string? NetworkStart { get; set; }
    public string? NetworkEnd { get; set; }
    public string? Gateway { get; set; }
    public string? DnsServers { get; set; }

    // ---- controlador ----
    public HotspotProviderKind Provider { get; set; } = HotspotProviderKind.SessionOnly;
    public string? ControllerHost { get; set; }
    public int? ControllerPort { get; set; }
    public string? ControllerUsername { get; set; }
    /// <summary>Contraseña cifrada con Data Protection; nunca se expone en la API.</summary>
    public string? ControllerSecretCipher { get; set; }
    public bool ControllerUseSsl { get; set; }
    public bool ControllerAllowInvalidCert { get; set; }
    /// <summary>Perfil de hotspot que existe en el router (por ejemplo, <c>default</c>).</summary>
    public string? ControllerProfile { get; set; }

    // ---- portal ----
    public string PortalTitle { get; set; } = "Wi-Fi";
    public string? PortalMessage { get; set; }
    public string? PortalLogoPath { get; set; }
    public string PortalLanguage { get; set; } = "es";
    public bool RequireTerms { get; set; }
    public string? TermsText { get; set; }
    public bool AllowVouchers { get; set; } = true;
    public bool AllowCustomerLogin { get; set; }
    /// <summary>Minutos que recibe un cliente registrado al entrar sin voucher.</summary>
    public int CustomerSessionMinutes { get; set; } = 60;
    /// <summary>Permite una prueba gratuita por dispositivo, sin voucher.</summary>
    public bool FreeTrialEnabled { get; set; }
    /// <summary>Duración de la prueba gratuita en minutos (10 a 30).</summary>
    public int FreeTrialMinutes { get; set; } = 15;
    public bool AllowPurchases { get; set; }
    public bool ShowDataUsage { get; set; } = true;

    // ---- límites y operación ----
    /// <summary>Máximo de sesiones simultáneas en la zona (0 = sin límite).</summary>
    public int SimultaneousSessions { get; set; }
    /// <summary>Máximo de equipos recordados por cliente (0 = sin límite).</summary>
    public int MaxDevices { get; set; }
    /// <summary>Reinicio preventivo del portal cada N horas (0 = desactivado).</summary>
    public int AutoRestartHours { get; set; }
    public int LogRetentionDays { get; set; } = 30;
    /// <summary>Puertos permitidos antes de autenticarse, separados por coma.</summary>
    public string? AllowedPorts { get; set; }
    /// <summary>Dominios o IP que no requieren autenticación (walled garden).</summary>
    public string? WalledGarden { get; set; }
    /// <summary>MAC bloqueadas manualmente, separadas por coma.</summary>
    public string? BlockedMacs { get; set; }

    public int? DefaultProfileId { get; set; }
    public bool Active { get; set; } = true;
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedUtc { get; set; } = DateTime.UtcNow;
}

/// <summary>Perfil de acceso inalámbrico (equivalente moderno del hotspot de CyberPlanet).</summary>
public class HotspotProfile
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public int Minutes { get; set; }
    public int? SpeedLimitKbps { get; set; }
    /// <summary>Zona a la que pertenece; <c>null</c> = disponible en todas.</summary>
    public int? ZoneId { get; set; }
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
    public int? ZoneId { get; set; }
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
    public int? ZoneId { get; set; }
    public int? CustomerId { get; set; }
    public Customer? Customer { get; set; }
    public string MacAddress { get; set; } = string.Empty;
    public string? IpAddress { get; set; }
    public string? DeviceName { get; set; }
    public string? UserAgent { get; set; }
    /// <summary>Clave estable del dispositivo para límites y pruebas gratuitas.</summary>
    public string? DeviceKey { get; set; }
    /// <summary>Usuario creado en el controlador (MikroTik) para esta sesión.</summary>
    public string? ProviderUser { get; set; }
    public bool IsFreeTrial { get; set; }
    /// <summary>Velocidad contratada en Kbps (copia del perfil al iniciar).</summary>
    public int? SpeedLimitKbps { get; set; }
    public long BytesIn { get; set; }
    public long BytesOut { get; set; }
    public DateTime? LastSeenUtc { get; set; }
    public DateTime? LastSyncUtc { get; set; }
    public DateTime StartedUtc { get; set; } = DateTime.UtcNow;
    public DateTime EndsUtc { get; set; }
    public DateTime? EndedUtc { get; set; }
    public HotspotSessionStatus Status { get; set; } = HotspotSessionStatus.Active;
    public HotspotEndReason EndReason { get; set; } = HotspotEndReason.None;
}

/// <summary>
/// Registro de una prueba gratuita ya usada por un dispositivo. Evita que el mismo
/// equipo reclame la prueba varias veces en la misma zona.
/// </summary>
public class HotspotFreeTrial
{
    public int Id { get; set; }
    public int ZoneId { get; set; }
    /// <summary>MAC normalizada o, si no se conoce, IP del equipo.</summary>
    public string DeviceKey { get; set; } = string.Empty;
    public string? MacAddress { get; set; }
    public string? IpAddress { get; set; }
    public int? SessionId { get; set; }
    public DateTime StartedUtc { get; set; } = DateTime.UtcNow;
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
