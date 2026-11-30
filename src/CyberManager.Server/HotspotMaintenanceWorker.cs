using CyberManager.Server.Services;

namespace CyberManager.Server;

/// <summary>
/// Cada 30 segundos revisa las sesiones WiFi: expira las que cumplieron su tiempo,
/// cierra las de zonas apagadas y sincroniza el tráfico real con el controlador.
/// Si el módulo está desactivado, cierra las sesiones abiertas y no hace nada más.
/// </summary>
public sealed class HotspotMaintenanceWorker : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<HotspotMaintenanceWorker> _log;

    public HotspotMaintenanceWorker(IServiceScopeFactory scopes,
        ILogger<HotspotMaintenanceWorker> log)
    {
        _scopes = scopes;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Error al mantener las sesiones WiFi");
            }

            if (!await timer.WaitForNextTickAsync(stoppingToken)) return;
        }
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = _scopes.CreateScope();
        var hotspot = scope.ServiceProvider.GetRequiredService<HotspotService>();
        await hotspot.MaintenanceAsync(ct);
    }
}
