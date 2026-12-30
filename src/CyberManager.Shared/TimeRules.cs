namespace CyberManager.Shared;

/// <summary>
/// Reglas de compra y ampliación de tiempo: el mínimo y único bloque adicional
/// que el cliente puede adquirir son 30 minutos.
/// </summary>
public static class TimeRules
{
    public const int MinimumMinutes = 30;
    public const int ExtensionMinutes = 30;
}
