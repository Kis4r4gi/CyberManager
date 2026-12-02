using CyberManager.Server.Services;
using CyberManager.Shared.Dtos;

namespace CyberManager.Server.Endpoints;

/// <summary>Consulta de nuevas versiones publicadas en GitHub.</summary>
public static class UpdateEndpoints
{
    public static IEndpointRouteBuilder MapUpdateEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/updates").WithTags("Actualizaciones").RequireAuthorization();

        g.MapGet("/latest", async (bool? refresh, bool? cached, UpdateReminderService updates,
            CancellationToken ct) =>
            Results.Ok(cached == true
                ? await updates.GetCachedStatusAsync()
                : await updates.GetStatusAsync(refresh == true, ct)));

        g.MapPost("/dismiss", async (DismissUpdateRequest request, UpdateReminderService updates,
            CancellationToken ct) =>
        {
            await updates.DismissAsync(request.Version);
            return Results.Ok(await updates.GetStatusAsync(false, ct));
        });

        // Descarga e instala el paquete publicado en GitHub y reinicia el servidor.
        // Solo el Administrador puede iniciar una actualización.
        g.MapPost("/install", (StartServerUpdateRequest request, ServerUpdateService update) =>
        {
            try
            {
                return Results.Ok(update.Start(request.Version));
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).RequireAuthorization("Admin");

        g.MapGet("/install/status", (ServerUpdateService update) => Results.Ok(update.GetStatus()))
            .RequireAuthorization("Admin");

        return app;
    }
}
