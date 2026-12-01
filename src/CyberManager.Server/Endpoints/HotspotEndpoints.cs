using CyberManager.Server.Security;
using CyberManager.Server.Services;
using CyberManager.Shared;
using CyberManager.Shared.Domain;
using CyberManager.Shared.Dtos;

namespace CyberManager.Server.Endpoints;

/// <summary>Portal cautivo del hotspot y administración de zonas, perfiles y vouchers.</summary>
public static class HotspotEndpoints
{
    public static IEndpointRouteBuilder MapHotspotEndpoints(this IEndpointRouteBuilder app)
    {
        // Portal cautivo: no usa credenciales de administración, solo el código del
        // voucher, la cuenta prepaga del cliente o la prueba gratuita por dispositivo.
        var portal = app.MapGroup("/api/hotspot").WithTags("Hotspot").AllowAnonymous();

        portal.MapGet("/config", async (int? zoneId, HotspotService hotspot)
            => Results.Ok(await hotspot.PublicConfigAsync(zoneId)));

        portal.MapPost("/login", async (HotspotLoginRequest req, HttpContext http,
            HotspotService hotspot) => Results.Ok(await hotspot.LoginAsync(req,
                ClientIp(http), http.Request.Headers.UserAgent.ToString(),
                http.RequestAborted)));

        portal.MapPost("/customer-login", async (HotspotCustomerLoginRequest req, HttpContext http,
            HotspotService hotspot) => Results.Ok(await hotspot.CustomerLoginAsync(req,
                ClientIp(http), http.Request.Headers.UserAgent.ToString(),
                http.RequestAborted)));

        portal.MapPost("/free-trial", async (HotspotFreeTrialRequest req, HttpContext http,
            HotspotService hotspot) => Results.Ok(await hotspot.FreeTrialAsync(req,
                ClientIp(http), http.Request.Headers.UserAgent.ToString(),
                http.RequestAborted)));

        portal.MapPost("/logout", async (HotspotEndRequest req, HotspotService hotspot,
            CancellationToken ct) =>
        {
            if (req.SessionId is int id)
                await hotspot.EndAsync(id, HotspotSessionStatus.Ended,
                    HotspotEndReason.UserLogout, ct);
            else
                await hotspot.EndByMacAsync(req.MacAddress ?? string.Empty, ct);
            return Results.NoContent();
        });

        portal.MapGet("/session/{id:int}", async (int id, HotspotService hotspot,
            CancellationToken ct) => Results.Ok(await hotspot.SessionStatusAsync(id, ct)));

        portal.MapGet("/profiles", async (int? zoneId, HotspotService hotspot)
            => Results.Ok((await hotspot.ProfilesAsync(false, zoneId)).Select(p => new {
                p.Id, p.Name, p.Minutes, p.SpeedLimitKbps })));

        var admin = app.MapGroup("/api/admin/hotspot").WithTags("Hotspot")
            .RequireAuthorization("Admin");

        // ---- zonas ----
        admin.MapGet("/zones", async (HotspotService hotspot)
            => Results.Ok(await hotspot.ZonesAsync()));

        admin.MapPost("/zones", async (SaveHotspotZoneRequest req, HotspotService hotspot)
            => Results.Ok(await hotspot.SaveZoneAsync(null, req)));

        admin.MapPut("/zones/{id:int}", async (int id, SaveHotspotZoneRequest req,
            HotspotService hotspot) => Results.Ok(await hotspot.SaveZoneAsync(id, req)));

        admin.MapPost("/zones/{id:int}/active", async (int id, bool active,
            HotspotService hotspot) =>
            Results.Ok(await hotspot.SetZoneActiveAsync(id, active)));

        admin.MapPost("/zones/{id:int}/free-trial", async (int id,
            HotspotFreeTrialSettingsRequest req, HotspotService hotspot) =>
            Results.Ok(await hotspot.SetFreeTrialAsync(id, req.Enabled, req.Minutes)));

        admin.MapPost("/zones/{id:int}/test", async (int id, HotspotService hotspot)
            => Results.Ok(await hotspot.TestZoneAsync(id)));

        admin.MapDelete("/zones/{id:int}", async (int id, HotspotService hotspot) =>
        {
            await hotspot.DeleteZoneAsync(id);
            return Results.NoContent();
        });

        admin.MapGet("/overview", async (HotspotService hotspot)
            => Results.Ok(await hotspot.OverviewAsync()));

        // ---- perfiles ----
        admin.MapGet("/profiles", async (int? zoneId, HotspotService hotspot)
            => Results.Ok(await hotspot.ProfilesAsync(true, zoneId)));

        admin.MapPost("/profiles", async (SaveHotspotProfileRequest req, HotspotService hotspot)
            => Results.Ok(await hotspot.SaveProfileAsync(null, req)));

        admin.MapPut("/profiles/{id:int}", async (int id, SaveHotspotProfileRequest req,
            HotspotService hotspot) => Results.Ok(await hotspot.SaveProfileAsync(id, req)));

        // ---- vouchers ----
        admin.MapGet("/vouchers", async (HotspotService hotspot, PinCardStatus? status,
            int take = 200, int? zoneId = null)
            => Results.Ok(await hotspot.VouchersAsync(status, take, zoneId)));

        admin.MapPost("/vouchers", async (GenerateHotspotVouchersRequest req, HotspotService hotspot)
            => Results.Ok(new { Codes = await hotspot.GenerateVouchersAsync(req) }));

        // ---- sesiones ----
        admin.MapGet("/sessions", async (HotspotService hotspot, bool activeOnly = false,
            int take = 200, int? zoneId = null)
            => Results.Ok(await hotspot.SessionsAsync(activeOnly, take, zoneId)));

        admin.MapPost("/sessions/{id:int}/end", async (int id, HotspotSessionStatus? status,
            HotspotEndReason? reason, HotspotService hotspot, CancellationToken ct) =>
        {
            await hotspot.EndAsync(id, status ?? HotspotSessionStatus.Ended,
                reason ?? HotspotEndReason.AdminEnded, ct);
            return Results.NoContent();
        });

        return app;
    }

    /// <summary>
    /// IP real del equipo. Se toma del socket y, si hay un proxy delante, del primer
    /// valor de <c>X-Forwarded-For</c>. Nunca se confía en la IP que envía el navegador.
    /// </summary>
    private static string? ClientIp(HttpContext http)
    {
        var forwarded = http.Request.Headers["X-Forwarded-For"].FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(forwarded))
        {
            var first = forwarded.Split(',')[0].Trim();
            if (first.Length > 0) return first;
        }
        return http.Connection.RemoteIpAddress?.MapToIPv4().ToString();
    }
}
