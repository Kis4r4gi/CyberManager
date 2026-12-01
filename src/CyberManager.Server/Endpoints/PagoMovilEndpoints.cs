using System.Text.Json;
using System.Text.Json.Serialization;
using CyberManager.Server.Services;
using CyberManager.Shared;
using CyberManager.Shared.Dtos;

namespace CyberManager.Server.Endpoints;

/// <summary>
/// Cobros de Pago Móvil y recepción de avisos de crédito. El endpoint de ingesta
/// es anónimo porque lo consume el reenviador de SMS/correo, pero exige un token
/// propio del módulo (nunca credenciales del banco).
/// </summary>
public static class PagoMovilEndpoints
{
    private const string TokenHeader = "X-PagoMovil-Token";

    public static IEndpointRouteBuilder MapPagoMovilEndpoints(this IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/pagos-movil").WithTags("Pago Móvil").RequireAuthorization();

        g.MapGet("/charges", async (DateTime? from, DateTime? to, PagoMovilChargeStatus? status,
            int? take, PagoMovilService service) =>
            Results.Ok(await service.ListChargesAsync(from, to, status, take ?? 300)));

        g.MapPost("/charges", async (CreatePagoMovilChargeRequest req, HttpContext http,
            PagoMovilService service) =>
            Results.Ok(await service.CreateChargeAsync(req, http.User.UserId())));

        g.MapPost("/charges/{id:long}/verify", async (long id, VerifyPagoMovilChargeRequest req,
            HttpContext http, PagoMovilService service) =>
            Results.Ok(await service.VerifyChargeAsync(id, req, http.User.UserId())));

        g.MapPost("/charges/{id:long}/reject", async (long id, RejectPagoMovilChargeRequest req,
            HttpContext http, PagoMovilService service) =>
            Results.Ok(await service.RejectChargeAsync(id, req.Reason, http.User.UserId())));

        g.MapGet("/payments", async (PagoMovilPaymentStatus? status, int? take,
            PagoMovilService service) =>
            Results.Ok(await service.ListPaymentsAsync(status, take ?? 200)));

        // Registro manual de un aviso (el cajero pega el SMS o correo en la consola).
        g.MapPost("/payments", async (PagoMovilIngestRequest req, PagoMovilService service) =>
            Results.Ok(await service.IngestAsync(req)));

        g.MapPost("/payments/{id:long}/assign", async (long id, AssignPagoMovilPaymentRequest req,
            HttpContext http, PagoMovilService service) =>
            Results.Ok(await service.AssignPaymentAsync(id, req.ChargeId, http.User.UserId())));

        g.MapPost("/parse", async (PagoMovilParseRequest req, PagoMovilService service) =>
            Results.Ok(await service.ParseAsync(req.Text)));

        // Solo el administrador ve el token de ingesta y los parámetros de conciliación.
        g.MapGet("/settings", async (HttpContext http, PagoMovilService service) =>
            Results.Ok(await service.GetSettingsAsync(http))).RequireAuthorization("Admin");

        g.MapPut("/settings", async (PagoMovilSettingsRequest req, HttpContext http, PagoMovilService service) =>
            Results.Ok(await service.SaveSettingsAsync(req, http))).RequireAuthorization("Admin");

        g.MapPost("/settings/token", async (HttpContext http, PagoMovilService service) =>
            Results.Ok(await service.ResetTokenAsync(http))).RequireAuthorization("Admin");

        // ---- ingesta anónima con token propio ----
        g.MapPost("/ingest", async (HttpContext http, PagoMovilService service) =>
        {
            var token = http.Request.Headers[TokenHeader].FirstOrDefault()
                        ?? http.Request.Query["token"].FirstOrDefault();
            if (!await service.ValidateIngestTokenAsync(token))
                return Results.Json(new { message = "Token de Pago Móvil inválido." }, statusCode: 401);

            PagoMovilIngestRequest? request = null;
            string? text = null;

            if (http.Request.HasJsonContentType())
            {
                var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
                {
                    Converters = { new JsonStringEnumConverter() }
                };
                request = await http.Request.ReadFromJsonAsync<PagoMovilIngestRequest>(options);
                text = request?.Text;
            }
            else if (http.Request.HasFormContentType)
            {
                var form = await http.Request.ReadFormAsync();
                text = form["text"].FirstOrDefault() ?? form["message"].FirstOrDefault();
            }
            else
            {
                using var reader = new StreamReader(http.Request.Body);
                text = await reader.ReadToEndAsync();
            }

            var result = await service.IngestAsync(new PagoMovilIngestRequest(
                text ?? string.Empty,
                request?.Source,
                request?.Sender,
                request?.ReceivedUtc));
            return Results.Ok(result);
        }).AllowAnonymous();

        return app;
    }
}
