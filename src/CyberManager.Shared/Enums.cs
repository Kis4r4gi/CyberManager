namespace CyberManager.Shared;

public enum UserRole
{
    Admin = 0,
    Cashier = 1,
    Technician = 2
}

public enum StationStatus
{
    Offline = 0,
    Available = 1,
    InUse = 2,
    Paused = 3,
    Maintenance = 4,
    Reserved = 5
}

/// <summary>Tipo de equipo atendido por el local.</summary>
public enum StationKind
{
    /// <summary>Computadora personal.</summary>
    Pc = 0,
    /// <summary>Consola de videojuegos.</summary>
    Console = 1,
    /// <summary>Otro equipo (TV, sala, etc.).</summary>
    Other = 2
}

public enum SessionType
{
    Postpaid = 0,
    Prepaid = 1,
    Free = 2
}

public enum SessionStatus
{
    Active = 0,
    Paused = 1,
    Closed = 2,
    Cancelled = 3
}

public enum PaymentMethod
{
    /// <summary>Efectivo en bolívares.</summary>
    Cash = 0,
    /// <summary>Punto de venta / tarjeta en bolívares.</summary>
    Card = 1,
    Transfer = 2,
    CustomerBalance = 3,
    Mixed = 4,
    /// <summary>Efectivo en dólares.</summary>
    CashUsd = 5,
    /// <summary>Cargado a la cuenta de la estación; se cobra al cerrar la sesión.</summary>
    Pending = 6,
    /// <summary>Pago Móvil venezolano (cobro electrónico en bolívares).</summary>
    PagoMovil = 7,
    /// <summary>Biopago venezolano (cobro electrónico en bolívares).</summary>
    Biopago = 8
}

public enum Currency
{
    /// <summary>Dólar estadounidense (moneda base del sistema).</summary>
    Usd = 0,
    /// <summary>Bolívar (moneda de pago).</summary>
    Ves = 1
}

public enum RateSource
{
    Manual = 0,
    Bcv = 1,
    Paralelo = 2
}

public enum InvoiceType
{
    Ticket = 0,
    Factura = 1,
    NotaEntrega = 2
}

/// <summary>Tipo de documento de identidad del cliente en el punto de venta.</summary>
public enum CustomerDocumentType
{
    /// <summary>Cédula de identidad (persona natural).</summary>
    Personal = 0,
    /// <summary>RIF (persona natural con registro fiscal o persona jurídica).</summary>
    Fiscal = 1
}

public enum StockMovementType
{
    Initial = 0,
    Purchase = 1,
    Sale = 2,
    Adjustment = 3,
    Waste = 4,
    Return = 5
}

public enum CashMovementType
{
    Opening = 0,
    Sale = 1,
    Deposit = 2,
    Withdrawal = 3,
    Expense = 4,
    Refund = 5,
    TimeSale = 6
}

public enum SaleStatus
{
    Completed = 0,
    Cancelled = 1
}

public enum ReservationStatus
{
    Pending = 0,
    Confirmed = 1,
    InProgress = 2,
    Completed = 3,
    Cancelled = 4,
    NoShow = 5
}

public enum CustomerTransactionType
{
    Recharge = 0,
    Consumption = 1,
    Refund = 2,
    Adjustment = 3,
    Credit = 4
}

public enum AgentCommandType
{
    Lock = 0,
    Unlock = 1,
    Shutdown = 2,
    Restart = 3,
    Logoff = 4,
    Message = 5,
    KillProcess = 6,
    Screenshot = 7,
    SetKiosk = 8,
    SyncState = 9,
    /// <summary>Ajusta el volumen maestro del equipo. Argumento: porcentaje 0-100.</summary>
    SetVolume = 10,
    /// <summary>Silencia el audio del equipo.</summary>
    Mute = 11,
    /// <summary>Reactiva el audio del equipo.</summary>
    Unmute = 12,
    /// <summary>Bloquea teclado y mouse hasta recibir <see cref="UnlockInput"/>.</summary>
    LockInput = 13,
    UnlockInput = 14,
    /// <summary>Apaga el monitor; se enciende con <see cref="MonitorOn"/> o con cualquier tecla.</summary>
    MonitorOff = 15,
    MonitorOn = 16,
    /// <summary>Abre la pantalla de administrador del cliente en la estación.</summary>
    OpenClient = 17,
    /// <summary>Muestra al instante un fondo aleatorio en la pantalla de bloqueo.</summary>
    PlayRandomWallpaper = 18,
    /// <summary>Abre en el terminal la carpeta local donde se cachean los videos promocionales.</summary>
    OpenPromoCacheFolder = 19
}

/// <summary>Tipo de regla del módulo NetFiltroWeb.</summary>
public enum WebFilterRuleKind
{
    /// <summary>Sitio o dominio exacto (bloquea también sus subdominios).</summary>
    Domain = 0,
    /// <summary>Palabra clave que se busca en el nombre del sitio.</summary>
    Keyword = 1
}

/// <summary>Movimiento del programa de puntos (ledger inmutable).</summary>
public enum LoyaltyEntryType
{
    Earn = 0,
    Redeem = 1,
    Adjustment = 2,
    Refund = 3
}

/// <summary>Estado de un pedido de la tienda web.</summary>
public enum StoreOrderStatus
{
    Pending = 0,
    Approved = 1,
    Rejected = 2,
    Cancelled = 3
}

/// <summary>Estado de una tarjeta PIN prepaga.</summary>
public enum PinCardStatus
{
    Available = 0,
    Activated = 1,
    Redeemed = 2,
    Disabled = 3
}

/// <summary>Estado de una sesión del hotspot.</summary>
public enum HotspotSessionStatus
{
    Active = 0,
    Ended = 1,
    Expired = 2,
    Cancelled = 3
}

/// <summary>
/// Cómo controla la zona el acceso a la red. <c>SessionOnly</c> no bloquea tráfico:
/// el portal solo controla el tiempo en la base. <c>MikroTikRouterOs</c> crea y
/// revoca usuarios en el hotspot del router por su API REST.
/// </summary>
public enum HotspotProviderKind
{
    SessionOnly = 0,
    MikroTikRouterOs = 1
}

/// <summary>Motivo por el que terminó una sesión Wi-Fi.</summary>
public enum HotspotEndReason
{
    None = 0,
    UserLogout = 1,
    Expired = 2,
    AdminEnded = 3,
    ZoneDisabled = 4,
    ProviderError = 5,
    ProviderSessionClosed = 6,
    DeviceLimit = 7
}

/// <summary>Estado de un trabajo de impresión enviado a aprobación.</summary>
public enum PrintJobStatus
{
    Pending = 0,
    Approved = 1,
    Rejected = 2,
    Printed = 3,
    Failed = 4
}

/// <summary>Orden en el que cada estación recorre los fondos activos.</summary>
public enum WallpaperOrder
{
    /// <summary>Sigue el orden configurado en la galería.</summary>
    Ordered = 0,
    /// <summary>Elige el siguiente fondo al azar en cada equipo.</summary>
    Random = 1
}

/// <summary>Efecto aplicado al cambiar de fondo en la pantalla de bloqueo.</summary>
public enum WallpaperTransition
{
    /// <summary>Cambio inmediato, sin animación.</summary>
    None = 0,
    /// <summary>Aparece con un fundido suave.</summary>
    Fade = 1,
    /// <summary>Entra deslizándose desde el lateral.</summary>
    Slide = 2,
    /// <summary>Entra con un ligero zoom.</summary>
    Zoom = 3
}

public enum StationEventType
{
    Started = 0,
    Paused = 1,
    Resumed = 2,
    Ended = 3,
    Extended = 4,
    Warning = 5,
    Locked = 6,
    Unlocked = 7,
    Offline = 8,
    Online = 9
}

/// <summary>Estado de un cobro pendiente de Pago Móvil.</summary>
public enum PagoMovilChargeStatus
{
    /// <summary>Esperando el crédito en la cuenta del negocio.</summary>
    Pending = 0,
    /// <summary>El crédito llegó y se aplicó al cobro.</summary>
    Verified = 1,
    /// <summary>Un cajero descartó el cobro.</summary>
    Rejected = 2,
    /// <summary>Venció el plazo sin recibir el pago.</summary>
    Expired = 3
}

/// <summary>Origen del dato: captura manual, mensaje de texto o correo.</summary>
public enum PagoMovilSource
{
    Manual = 0,
    Sms = 1,
    Email = 2,
    /// <summary>Carga masiva o integración externa.</summary>
    Import = 3
}

/// <summary>Estado de un crédito de Pago Móvil recibido por aviso.</summary>
public enum PagoMovilPaymentStatus
{
    /// <summary>Llegó pero no coincide con ningún cobro pendiente.</summary>
    Unmatched = 0,
    /// <summary>Se aplicó a un cobro pendiente.</summary>
    Matched = 1,
    /// <summary>Se descartó (mensaje ajeno o pago duplicado).</summary>
    Ignored = 2
}
