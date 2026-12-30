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

        g.MapPost("/install/manual", async (HttpRequest http, ServerUpdateService update,
            CancellationToken ct) =>
        {
            if (!http.HasFormContentType)
                return Results.BadRequest(new { error = "Debe enviar un archivo ZIP mediante multipart/form-data." });

            var form = await http.ReadFormAsync(ct);
            var file = form.Files.GetFile("file");
            if (file is null || file.Length == 0)
                return Results.BadRequest(new { error = "Seleccione un archivo ZIP." });

            var extension = Path.GetExtension(file.FileName);
            if (!extension.Equals(".zip", StringComparison.OrdinalIgnoreCase))
                return Results.BadRequest(new { error = "El archivo debe tener extensión .zip." });

            var tempDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "CyberManager", "Updates", "uploads");
            Directory.CreateDirectory(tempDir);
            var tempZip = Path.Combine(tempDir, $"manual-{Guid.NewGuid():N}.zip");

            await using (var stream = File.Create(tempZip))
                await file.CopyToAsync(stream, ct);

            try
            {
                return Results.Ok(update.StartManual(tempZip));
            }
            catch (InvalidOperationException ex)
            {
                try { File.Delete(tempZip); } catch { }
                return Results.BadRequest(new { error = ex.Message });
            }
            catch (InvalidDataException ex)
            {
                try { File.Delete(tempZip); } catch { }
                return Results.BadRequest(new { error = ex.Message });
            }
        }).RequireAuthorization("Admin").DisableAntiforgery();

        g.MapGet("/install/status", (ServerUpdateService update) => Results.Ok(update.GetStatus()))
            .RequireAuthorization("Admin");

        return app;
    }
}
