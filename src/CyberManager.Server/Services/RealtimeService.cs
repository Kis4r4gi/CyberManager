using CyberManager.Server.Hubs;
using CyberManager.Shared;
using CyberManager.Shared.Dtos;
using Microsoft.AspNetCore.SignalR;

namespace CyberManager.Server.Services;

public class RealtimeService
{
    private readonly IHubContext<AdminHub> _admin;
    private readonly IHubContext<StationHub> _station;
    private readonly IHubContext<AgentHub> _agent;

    public RealtimeService(IHubContext<AdminHub> admin, IHubContext<StationHub> station, IHubContext<AgentHub> agent)
    {
        _admin = admin;
        _station = station;
        _agent = agent;
    }

    public Task BroadcastEventAsync(string type, string? message = null, object? payload = null)
        => _admin.Clients.All.SendAsync("Event", new RealtimeEvent(type, message, payload));

    public async Task StationChangedAsync(StationStateEvent state)
    {
        await _admin.Clients.All.SendAsync("StationState", state);
        await _station.Clients.Group($"station-{state.StationId}").SendAsync("StationState", state);
    }

    public async Task SessionWarningAsync(SessionWarningEvent warning)
    {
        await _admin.Clients.All.SendAsync("SessionWarning", warning);
        await _station.Clients.Group($"station-{warning.StationId}").SendAsync("SessionWarning", warning);
    }

    /// <summary>Envía la nueva lista de videos promocionales a todas las estaciones.</summary>
    public async Task PromoVideosChangedAsync(PromoVideoPlaylistDto playlist)
    {
        await _station.Clients.All.SendAsync("PromoVideosChanged", playlist);
        await _admin.Clients.All.SendAsync("Event",
            new RealtimeEvent("PromoVideosChanged", "Videos promocionales actualizados", playlist));
    }

    /// <summary>Envía la lista actualizada de NetFiltroWeb a las estaciones y a la consola.</summary>
    public async Task WebFilterChangedAsync(WebFilterPlaylistDto playlist)
    {
        await _station.Clients.All.SendAsync("WebFilterChanged", playlist);
        await _agent.Clients.All.SendAsync("WebFilterChanged", playlist);
        await _admin.Clients.All.SendAsync("Event",
            new RealtimeEvent("WebFilterChanged", "Lista de NetFiltroWeb actualizada", playlist));
    }

    /// <summary>Avisa a la consola y a la estación de un cambio en los pedidos de la tienda.</summary>
    public async Task StoreOrderChangedAsync(StoreOrderDto order)
    {
        await _admin.Clients.All.SendAsync("Event",
            new RealtimeEvent("StoreOrderChanged", $"Pedido {order.Number}: {order.Status}", order));
        if (order.StationId is int stationId)
            await _station.Clients.Group($"station-{stationId}").SendAsync("StoreOrderChanged", order);
    }

    /// <summary>Avisa de un cambio en las sesiones o vouchers del hotspot.</summary>
    public Task HotspotSessionChangedAsync(object payload)
        => BroadcastEventAsync("HotspotChanged", "Estado del Wi-Fi actualizado", payload);

    /// <summary>Avisa de un cambio en la cola de impresión.</summary>
    public Task PrintJobChangedAsync(PrintJobDto job)
        => BroadcastEventAsync("PrintJobChanged", $"Impresión #{job.Id}: {job.Status}", job);

    /// <summary>Avisa de un movimiento de puntos del cliente.</summary>
    public Task LoyaltyChangedAsync(int customerId, int balance)
        => BroadcastEventAsync("LoyaltyChanged", $"Puntos actualizados: {balance}", customerId);

    /// <summary>Avisa de un cambio en los cobros o créditos de Pago Móvil.</summary>
    public Task PagoMovilChangedAsync(object payload, string message)
        => BroadcastEventAsync("PagoMovilChanged", message, payload);

    /// <summary>Reenvía un evento de mouse o teclado a la estación seleccionada.</summary>
    public Task SendRemoteInputAsync(int stationId, RemoteInputEvent input)
        => _station.Clients.Group($"station-{stationId}").SendAsync("RemoteInput", input);

    /// <summary>Avisa a las consolas que hay una versión nueva lista para descargar.</summary>
    public Task UpdateAvailableAsync(UpdateInfoDto update)
        => _admin.Clients.All.SendAsync("UpdateAvailable", update);

    /// <summary>Avisa a estaciones, agentes y consolas que hay un paquete de cliente nuevo.</summary>
    public async Task ClientUpdateAvailableAsync(ClientUpdateManifestDto manifest)
    {
        await _station.Clients.All.SendAsync("ClientUpdateAvailable", manifest);
        await _agent.Clients.All.SendAsync("ClientUpdateAvailable", manifest);
        await _admin.Clients.All.SendAsync("ClientUpdateAvailable", manifest);
        await _admin.Clients.All.SendAsync("Event",
            new RealtimeEvent("ClientUpdateAvailable",
                $"Paquete de cliente {manifest.Version} disponible", manifest));
    }

    /// <summary>Avisa solo a una estación (cliente y agente) que hay un paquete nuevo.</summary>
    public async Task ClientUpdateAvailableAsync(ClientUpdateManifestDto manifest, int stationId)
    {
        await _station.Clients.Group($"station-{stationId}").SendAsync("ClientUpdateAvailable", manifest);
        await _agent.Clients.Group(AgentGroup(stationId)).SendAsync("ClientUpdateAvailable", manifest);
        await _admin.Clients.All.SendAsync("Event",
            new RealtimeEvent("ClientUpdateAvailable",
                $"Actualización de cliente {manifest.Version} enviada a la estación {stationId}",
                manifest));
    }

    public Task SendAgentCommandAsync(int stationId, AgentCommandType type, string? argument = null, int? durationSeconds = null)
    {
        var cmd = new AgentCommand(Guid.NewGuid(), type, argument, durationSeconds);
        return _agent.Clients.Group(AgentGroup(stationId)).SendAsync("Command", cmd);
    }

    public Task SendStationCommandAsync(int stationId, AgentCommandType type, string? argument = null, int? durationSeconds = null)
    {
        var cmd = new AgentCommand(Guid.NewGuid(), type, argument, durationSeconds);
        return _station.Clients.Group($"station-{stationId}").SendAsync("Command", cmd);
    }

    /// <summary>Pide a una estación una captura de pantalla para el visualizador remoto.</summary>
    public Task RequestScreenAsync(int stationId, int maxWidth = 1280, int quality = 60)
    {
        var request = new ScreenFrameRequest(stationId, Guid.NewGuid(),
            Math.Clamp(maxWidth, 320, 1920), Math.Clamp(quality, 20, 90));
        return _station.Clients.Group($"station-{stationId}").SendAsync("CaptureScreen", request);
    }

    /// <summary>Reenvía la captura a las consolas de administración conectadas.</summary>
    public Task ScreenFrameAsync(ScreenFrameResult frame)
        => _admin.Clients.All.SendAsync("ScreenFrame", frame);

    public static string AgentGroup(int stationId) => $"agent-{stationId}";
}
