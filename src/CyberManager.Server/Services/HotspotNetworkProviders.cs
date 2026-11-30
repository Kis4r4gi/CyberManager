using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CyberManager.Server.Security;
using CyberManager.Shared;
using CyberManager.Shared.Domain;

namespace CyberManager.Server.Services;

public sealed record HotspotProviderTestResult(bool Success, string Message, int LatencyMs);

public sealed record HotspotProviderGrant(bool Success, string Message, string? ProviderUser = null);

public sealed record HotspotProviderActiveSession(string ProviderUser, string? MacAddress,
    string? IpAddress, long BytesIn, long BytesOut, DateTime LastSeenUtc);

public sealed record HotspotProviderSyncResult(bool Success, string Message,
    IReadOnlyList<HotspotProviderActiveSession> Sessions);

/// <summary>
/// Control real del acceso Wi-Fi. La implementación de solo sesión no bloquea el
/// tráfico; la de MikroTik crea usuarios en el hotspot del router y los revoca.
/// </summary>
public interface IHotspotNetworkProvider
{
    HotspotProviderKind Kind { get; }
    Task<HotspotProviderTestResult> TestAsync(HotspotZone zone, CancellationToken ct);
    Task<HotspotProviderGrant> AuthorizeAsync(HotspotZone zone, HotspotSession session,
        string password, CancellationToken ct);
    Task<HotspotProviderGrant> RevokeAsync(HotspotZone zone, HotspotSession session,
        CancellationToken ct);
    Task<HotspotProviderSyncResult> SyncAsync(HotspotZone zone, CancellationToken ct);
}

public sealed class HotspotProviderFactory
{
    private readonly IHttpClientFactory _http;
    private readonly SecretProtector _secrets;

    public HotspotProviderFactory(IHttpClientFactory http, SecretProtector secrets)
    {
        _http = http;
        _secrets = secrets;
    }

    public IHotspotNetworkProvider Create(HotspotZone zone) => zone.Provider switch
    {
        HotspotProviderKind.MikroTikRouterOs => new MikroTikHotspotProvider(_http, _secrets),
        _ => new SessionOnlyHotspotProvider()
    };
}

/// <summary>
/// Modo seguro por defecto: el portal controla el tiempo, pero no puede cortar la
/// navegación. Se informa al operador y al cliente en lugar de simular un bloqueo.
/// </summary>
public sealed class SessionOnlyHotspotProvider : IHotspotNetworkProvider
{
    public const string Warning =
        "La zona está en modo solo sesión: el tiempo se controla en CyberManager, " +
        "pero el router no bloquea el tráfico. Configure un controlador MikroTik para el corte real.";

    public HotspotProviderKind Kind => HotspotProviderKind.SessionOnly;

    public Task<HotspotProviderTestResult> TestAsync(HotspotZone zone, CancellationToken ct)
        => Task.FromResult(new HotspotProviderTestResult(true,
            "Modo solo sesión: no hay controlador conectado. " + Warning, 0));

    public Task<HotspotProviderGrant> AuthorizeAsync(HotspotZone zone, HotspotSession session,
        string password, CancellationToken ct)
        => Task.FromResult(new HotspotProviderGrant(true, Warning));

    public Task<HotspotProviderGrant> RevokeAsync(HotspotZone zone, HotspotSession session,
        CancellationToken ct)
        => Task.FromResult(new HotspotProviderGrant(true, "Sesión cerrada en CyberManager."));

    public Task<HotspotProviderSyncResult> SyncAsync(HotspotZone zone, CancellationToken ct)
        => Task.FromResult(new HotspotProviderSyncResult(false,
            "La zona no tiene controlador MikroTik; no hay tráfico que sincronizar.",
            Array.Empty<HotspotProviderActiveSession>()));
}

/// <summary>
/// Integración con el hotspot nativo de MikroTik RouterOS 7 por su API REST.
/// Crea un usuario por sesión con límite de tiempo y velocidad, lo expulsa del
/// listado de activos al cerrar y sincroniza el consumo real de bytes.
/// </summary>
public sealed class MikroTikHotspotProvider : IHotspotNetworkProvider
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private readonly IHttpClientFactory _http;
    private readonly SecretProtector _secrets;

    public MikroTikHotspotProvider(IHttpClientFactory http, SecretProtector secrets)
    {
        _http = http;
        _secrets = secrets;
    }

    public HotspotProviderKind Kind => HotspotProviderKind.MikroTikRouterOs;

    public async Task<HotspotProviderTestResult> TestAsync(HotspotZone zone, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        using var client = CreateClient(zone, out var baseUrl);
        if (client is null)
            return new HotspotProviderTestResult(false, MissingConfiguration(zone), 0);

        try
        {
            using var response = await client.GetAsync($"{baseUrl}/system/resource", ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            watch.Stop();
            if (!response.IsSuccessStatusCode)
                return new HotspotProviderTestResult(false,
                    $"El router respondió {(int)response.StatusCode}: {Shorten(body)}",
                    (int)watch.ElapsedMilliseconds);

            var version = ExtractFirst(body, "version");
            var board = ExtractFirst(body, "board-name");
            var detail = string.Join(" · ", new[] { version, board }
                .Where(s => !string.IsNullOrWhiteSpace(s)));
            return new HotspotProviderTestResult(true,
                string.IsNullOrWhiteSpace(detail)
                    ? "Conexión correcta con RouterOS."
                    : $"Conexión correcta con RouterOS ({detail}).",
                (int)watch.ElapsedMilliseconds);
        }
        catch (Exception ex)
        {
            watch.Stop();
            return new HotspotProviderTestResult(false,
                $"No se pudo conectar con el router: {ex.Message}", (int)watch.ElapsedMilliseconds);
        }
    }

    public async Task<HotspotProviderGrant> AuthorizeAsync(HotspotZone zone, HotspotSession session,
        string password, CancellationToken ct)
    {
        using var client = CreateClient(zone, out var baseUrl);
        if (client is null) return new HotspotProviderGrant(false, MissingConfiguration(zone));

        var user = session.ProviderUser;
        if (string.IsNullOrWhiteSpace(user))
            return new HotspotProviderGrant(false, "No se generó el usuario del controlador.");

        try
        {
            // Si el router conserva un usuario anterior con el mismo nombre, se limpia.
            await RemoveUserAsync(client, baseUrl, user, ct);

            var payload = new Dictionary<string, object?>
            {
                ["name"] = user,
                ["password"] = password,
                ["profile"] = string.IsNullOrWhiteSpace(zone.ControllerProfile)
                    ? "default"
                    : zone.ControllerProfile.Trim(),
                ["comment"] = $"CyberManager · {zone.Name} · sesión {session.Id}",
                ["limit-uptime"] = FormatUptime(session.EndsUtc - session.StartedUtc)
            };

            if (session.IsFreeTrial) payload["comment"] = $"CyberManager · {zone.Name} · prueba gratuita";
            if (!string.IsNullOrWhiteSpace(session.MacAddress))
                payload["mac-address"] = session.MacAddress;
            if (session.SpeedLimitKbps is int kbps && kbps > 0)
                payload["rate-limit"] = $"{kbps}k/{kbps}k";

            using var response = await client.PutAsJsonAsync($"{baseUrl}/ip/hotspot/user", payload, ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
                return new HotspotProviderGrant(false,
                    $"El router rechazó el usuario: {(int)response.StatusCode} {Shorten(body)}");

            return new HotspotProviderGrant(true, "Acceso autorizado en el router.", user);
        }
        catch (Exception ex)
        {
            return new HotspotProviderGrant(false, $"No se pudo autorizar en el router: {ex.Message}");
        }
    }

    public async Task<HotspotProviderGrant> RevokeAsync(HotspotZone zone, HotspotSession session,
        CancellationToken ct)
    {
        using var client = CreateClient(zone, out var baseUrl);
        if (client is null) return new HotspotProviderGrant(false, MissingConfiguration(zone));

        var user = session.ProviderUser;
        if (string.IsNullOrWhiteSpace(user)) return new HotspotProviderGrant(true, "Sin usuario en el router.");

        try
        {
            await RemoveActiveAsync(client, baseUrl, user, ct);
            await RemoveUserAsync(client, baseUrl, user, ct);
            return new HotspotProviderGrant(true, "Acceso revocado en el router.", user);
        }
        catch (Exception ex)
        {
            return new HotspotProviderGrant(false, $"No se pudo revocar en el router: {ex.Message}");
        }
    }

    public async Task<HotspotProviderSyncResult> SyncAsync(HotspotZone zone, CancellationToken ct)
    {
        using var client = CreateClient(zone, out var baseUrl);
        if (client is null)
            return new HotspotProviderSyncResult(false, MissingConfiguration(zone),
                Array.Empty<HotspotProviderActiveSession>());

        try
        {
            using var response = await client.GetAsync($"{baseUrl}/ip/hotspot/active", ct);
            var body = await response.Content.ReadAsStringAsync(ct);
            if (!response.IsSuccessStatusCode)
                return new HotspotProviderSyncResult(false,
                    $"El router respondió {(int)response.StatusCode}: {Shorten(body)}",
                    Array.Empty<HotspotProviderActiveSession>());

            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return new HotspotProviderSyncResult(false, "Respuesta inesperada del router.",
                    Array.Empty<HotspotProviderActiveSession>());

            var list = new List<HotspotProviderActiveSession>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                var user = Text(item, "user");
                if (string.IsNullOrWhiteSpace(user)) continue;
                list.Add(new HotspotProviderActiveSession(
                    user,
                    Text(item, "mac-address"),
                    Text(item, "address"),
                    Number(item, "bytes-in"),
                    Number(item, "bytes-out"),
                    DateTime.UtcNow));
            }

            return new HotspotProviderSyncResult(true,
                $"{list.Count} sesión(es) activa(s) en el router.", list);
        }
        catch (Exception ex)
        {
            return new HotspotProviderSyncResult(false,
                $"No se pudo leer el router: {ex.Message}", Array.Empty<HotspotProviderActiveSession>());
        }
    }

    private async Task RemoveActiveAsync(HttpClient client, string baseUrl, string user,
        CancellationToken ct)
    {
        var id = await FindIdAsync(client, baseUrl, "/ip/hotspot/active", user, ct);
        if (id is null) return;
        using var response = await client.PostAsJsonAsync($"{baseUrl}/ip/hotspot/active/remove",
            new Dictionary<string, string> { [".id"] = id }, ct);
        await response.Content.ReadAsStringAsync(ct);
    }

    private async Task RemoveUserAsync(HttpClient client, string baseUrl, string user,
        CancellationToken ct)
    {
        var id = await FindIdAsync(client, baseUrl, "/ip/hotspot/user", user, ct);
        if (id is null) return;
        using var response = await client.PostAsJsonAsync($"{baseUrl}/ip/hotspot/user/remove",
            new Dictionary<string, string> { [".id"] = id }, ct);
        await response.Content.ReadAsStringAsync(ct);
    }

    private static async Task<string?> FindIdAsync(HttpClient client, string baseUrl, string path,
        string name, CancellationToken ct)
    {
        using var response = await client.GetAsync($"{baseUrl}{path}", ct);
        if (!response.IsSuccessStatusCode) return null;
        var body = await response.Content.ReadAsStringAsync(ct);
        using var doc = JsonDocument.Parse(body);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (!string.Equals(Text(item, "name"), name, StringComparison.Ordinal)) continue;
            return Text(item, ".id");
        }
        return null;
    }

    private HttpClient? CreateClient(HotspotZone zone, out string baseUrl)
    {
        baseUrl = string.Empty;
        if (string.IsNullOrWhiteSpace(zone.ControllerHost)
            || string.IsNullOrWhiteSpace(zone.ControllerUsername)
            || string.IsNullOrWhiteSpace(zone.ControllerSecretCipher))
            return null;

        var secret = _secrets.Unprotect(zone.ControllerSecretCipher);
        if (string.IsNullOrWhiteSpace(secret)) return null;

        var scheme = zone.ControllerUseSsl ? "https" : "http";
        var port = zone.ControllerPort ?? (zone.ControllerUseSsl ? 443 : 80);
        baseUrl = $"{scheme}://{zone.ControllerHost.Trim()}:{port}/rest";

        HttpClient client;
        if (zone.ControllerAllowInvalidCert)
        {
            var handler = new HttpClientHandler
            {
                ServerCertificateCustomValidationCallback =
                    HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
            };
            client = new HttpClient(handler);
        }
        else
        {
            client = _http.CreateClient("hotspot");
        }

        client.Timeout = Timeout;
        var token = Convert.ToBase64String(Encoding.UTF8.GetBytes(
            $"{zone.ControllerUsername.Trim()}:{secret}"));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", token);
        return client;
    }

    private static string MissingConfiguration(HotspotZone zone)
    {
        if (string.IsNullOrWhiteSpace(zone.ControllerHost))
            return "Indique la dirección del controlador MikroTik.";
        if (string.IsNullOrWhiteSpace(zone.ControllerUsername))
            return "Indique el usuario del controlador MikroTik.";
        if (string.IsNullOrWhiteSpace(zone.ControllerSecretCipher))
            return "Indique la contraseña del controlador MikroTik.";
        return "La contraseña guardada no se pudo descifrar. Vuelva a escribirla.";
    }

    private static string FormatUptime(TimeSpan span)
    {
        var total = Math.Max(1, (int)Math.Ceiling(span.TotalMinutes));
        return $"{total / 60:00}:{total % 60:00}:00";
    }

    private static string? Text(JsonElement item, string name)
        => item.TryGetProperty(name, out var value)
            ? value.ValueKind == JsonValueKind.String ? value.GetString() : value.ToString()
            : null;

    private static long Number(JsonElement item, string name)
    {
        if (!item.TryGetProperty(name, out var value)) return 0;
        return value.ValueKind switch
        {
            JsonValueKind.Number when value.TryGetInt64(out var number) => number,
            JsonValueKind.String when long.TryParse(value.GetString(), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var number) => number,
            _ => 0
        };
    }

    private static string? ExtractFirst(string json, string property)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(property, out var value))
                return value.ToString();
            if (doc.RootElement.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in doc.RootElement.EnumerateArray())
                    if (item.ValueKind == JsonValueKind.Object
                        && item.TryGetProperty(property, out var nested))
                        return nested.ToString();
            }
        }
        catch (JsonException) { }
        return null;
    }

    private static string Shorten(string value)
        => value.Length <= 180 ? value : value[..180] + "…";
}
