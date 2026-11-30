using Microsoft.AspNetCore.DataProtection;

namespace CyberManager.Server.Security;

/// <summary>
/// Cifra las credenciales de los controladores Wi-Fi con Data Protection. La clave
/// se guarda fuera de la base de datos, en la carpeta <c>keys</c> del servidor.
/// </summary>
public sealed class SecretProtector
{
    private readonly IDataProtector _protector;

    public SecretProtector(IDataProtectionProvider provider)
        => _protector = provider.CreateProtector("CyberManager.Hotspot.ControllerSecret.v1");

    public string? Protect(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : _protector.Protect(value.Trim());

    public string? Unprotect(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        try { return _protector.Unprotect(value); }
        catch (Exception) { return null; }
    }
}
