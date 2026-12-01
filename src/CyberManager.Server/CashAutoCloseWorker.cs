using CyberManager.Server.Services;

namespace CyberManager.Server;

/// <summary>
/// Cierra automáticamente la caja al llegar la medianoche local si el turno del día
/// anterior quedó abierto. Se ejecuta en el servidor (no en la consola) para que el
/// cierre ocurra aunque no haya ninguna ventana abierta, y se repite cada 30 segundos
/// para recuperar turnos si el servicio estuvo apagado a la hora exacta.
/// </summary>
public sealed class CashAutoCloseWorker : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<CashAutoCloseWorker> _log;

    public CashAutoCloseWorker(IServiceScopeFactory scopes, ILogger<CashAutoCloseWorker> log)
    {
        _scopes = scopes;
        _log = log;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);
        do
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
                _log.LogError(ex, "Error al cerrar la caja automáticamente");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        // Media noche del día local actual, expresada en UTC. Cualquier turno abierto
        // que empezó antes de ese instante pertenece al día anterior.
        var localNow = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.Local);
        var midnightUtc = DateTime.SpecifyKind(localNow.Date, DateTimeKind.Local).ToUniversalTime();

        using var scope = _scopes.CreateScope();
        var cash = scope.ServiceProvider.GetRequiredService<CashService>();

        foreach (var id in await cash.AutoCloseStaleAsync(midnightUtc, ct))
            _log.LogInformation("Caja {CashSessionId} cerrada automáticamente al llegar la medianoche.", id);
    }
}
