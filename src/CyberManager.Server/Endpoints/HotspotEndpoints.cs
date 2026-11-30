using CyberManager.Server.Endpoints;
using CyberManager.Server.Security;
using CyberManager.Server.Services;
using CyberManager.Shared;
using CyberManager.Shared.Domain;
using CyberManager.Shared.Dtos;

namespace CyberManager.Server.Endpoints;

/// <summary>Portal cautivo del hotspot y administración de perfiles/vouchers.</summary>
public static class HotspotEndpoints
{
    public static IEndpointRouteBuilder MapHotspotEndpoints(this IEndpointRouteBuilder app)
    {
        // Portal cautivo: no usa credenciales de administración, solo el código del voucher.
        var portal = app.MapGroup("/api/hotspot").WithTags("Hotspot").AllowAnonymous();

        portal.MapPost("/login", async (HotspotLoginRequest req, HotspotService hotspot)
            => Results.Ok(await hotspot.LoginAsync(req)));

        portal.MapPost("/logout", async (HotspotEndRequest req, HotspotService hotspot) =>
        {
            if (req.SessionId is int id) await hotspot.EndAsync(id);
            else await hotspot.EndByMacAsync(req.MacAddress ?? string.Empty);
            return Results.NoContent();
        });

        portal.MapGet("/profiles", async (HotspotService hotspot)
            => Results.Ok((await hotspot.ProfilesAsync(false)).Select(p => new {
                p.Id, p.Name, p.Minutes, p.SpeedLimitKbps })));

        var admin = app.MapGroup("/api/admin/hotspot").WithTags("Hotspot")
            .RequireAuthorization("Admin");

        admin.MapGet("/profiles", async (HotspotService hotspot)
            => Results.Ok(await hotspot.ProfilesAsync()));

        admin.MapPost("/profiles", async (SaveHotspotProfileRequest req, HotspotService hotspot)
            => Results.Ok(await hotspot.SaveProfileAsync(null, req)));

        admin.MapPut("/profiles/{id:int}", async (int id, SaveHotspotProfileRequest req,
            HotspotService hotspot) => Results.Ok(await hotspot.SaveProfileAsync(id, req)));

        admin.MapGet("/vouchers", async (HotspotService hotspot, PinCardStatus? status, int take = 200)
            => Results.Ok(await hotspot.VouchersAsync(status, take)));

        admin.MapPost("/vouchers", async (GenerateHotspotVouchersRequest req, HotspotService hotspot)
            => Results.Ok(new { Codes = await hotspot.GenerateVouchersAsync(req) }));

        admin.MapGet("/sessions", async (HotspotService hotspot, bool activeOnly = false, int take = 200)
            => Results.Ok(await hotspot.SessionsAsync(activeOnly, take)));

        admin.MapPost("/sessions/{id:int}/end", async (int id, HotspotSessionStatus status,
            HotspotService hotspot) =>
        {
            await hotspot.EndAsync(id, status);
            return Results.NoContent();
        });

        return app;
    }
}
