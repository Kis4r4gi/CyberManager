using CyberManager.Server.Data;
using CyberManager.Server.Security;
using CyberManager.Server.Services;
using CyberManager.Shared;
using CyberManager.Shared.Domain;
using CyberManager.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace CyberManager.Server.Endpoints;

/// <summary>
/// Administración de los módulos incorporados de CyberPlanet. Todo se apoya en los
/// servicios y entidades existentes (ventas, clientes, filtro y estaciones).
/// </summary>
public static class IntegrationAdminEndpoints
{
    public static IEndpointRouteBuilder MapIntegrationAdminEndpoints(this IEndpointRouteBuilder app)
    {
        MapStoreAdmin(app);
        MapLoyaltyAdmin(app);
        MapPinAdmin(app);
        MapPrint(app);
        MapWebFilterImport(app);
        return app;
    }

    private static void MapStoreAdmin(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/admin/store").WithTags("Tienda web")
            .RequireAuthorization("Admin");

        g.MapGet("/orders", async (StoreService store, StoreOrderStatus? status, int take = 200)
            => Results.Ok(await store.ListAsync(status, take)));

        g.MapPost("/orders/{id:long}/approve", async (long id, HttpContext http, StoreService store)
            => Results.Ok(await store.ApproveAsync(id, http.User.UserId())));

        g.MapPost("/orders/{id:long}/reject", async (long id, HttpContext http,
            StoreOrderDecisionRequest req, StoreService store)
            => Results.Ok(await store.RejectAsync(id, http.User.UserId(), req.Reason)));
    }

    private static void MapLoyaltyAdmin(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/admin/loyalty").WithTags("Puntos")
            .RequireAuthorization("Admin");

        g.MapGet("/{customerId:int}", async (int customerId, LoyaltyService loyalty)
            => Results.Ok(await loyalty.SummaryAsync(customerId)));

        g.MapGet("/{customerId:int}/history", async (int customerId, LoyaltyService loyalty, int take = 100)
            => Results.Ok(await loyalty.HistoryAsync(customerId, take)));

        g.MapPost("/adjust", async (SaveLoyaltyAdjustmentRequest req, LoyaltyService loyalty)
            => Results.Ok(await loyalty.AdjustAsync(req)));
    }

    private static void MapPinAdmin(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/admin/pincards").WithTags("Tarjetas PIN")
            .RequireAuthorization("Admin");

        g.MapGet("/", async (PinCardService cards, PinCardStatus? status, int take = 200)
            => Results.Ok(await cards.ListAsync(status, take)));

        g.MapPost("/", async (GeneratePinCardsRequest req, PinCardService cards)
            => Results.Ok(new { Codes = await cards.GenerateAsync(req) }));

        g.MapDelete("/{id:int}", async (int id, PinCardService cards) =>
        {
            await cards.DisableAsync(id);
            return Results.NoContent();
        });
    }

    private static void MapPrint(IEndpointRouteBuilder app)
    {
        var g = app.MapGroup("/api/admin/print").WithTags("Impresión")
            .RequireAuthorization("Admin");

        g.MapGet("/", async (PrintService print, PrintJobStatus? status, int take = 200)
            => Results.Ok(await print.ListAsync(status, take)));

        g.MapPost("/{id:int}/approve", async (int id, HttpContext http, PrintService print)
            => Results.Ok(await print.DecideAsync(id, PrintJobStatus.Approved, http.User.UserId(), null)));

        g.MapPost("/{id:int}/reject", async (int id, HttpContext http,
            PrintDecisionRequest req, PrintService print)
            => Results.Ok(await print.DecideAsync(id, PrintJobStatus.Rejected, http.User.UserId(), req.Reason)));

        g.MapPost("/{id:int}/printed", async (int id, PrintService print)
            => Results.Ok(await print.MarkPrintedAsync(id)));

        g.MapGet("/{id:int}/file", async (int id, PrintService print) =>
        {
            var (job, bytes) = await print.DownloadAsync(id);
            return Results.File(bytes, job.ContentType, job.FileName);
        });

        // Solicitud desde una estación autenticada con su token de equipo.
        var station = app.MapGroup("/api/station/print").WithTags("Impresión").AllowAnonymous();
        station.MapPost("/", async (HttpContext http, AppDbContext db, PrintService print) =>
        {
            var st = await StationClientEndpoints.RequireStationAsync(http, db);
            var form = http.Request.Form;
            var file = form.Files.GetFile("file")
                       ?? throw new AppException("Falta el archivo a imprimir.");
            if (file.Length <= 0) throw new AppException("El archivo está vacío.");
            const int maxBytes = 20 * 1024 * 1024;
            if (file.Length > maxBytes) throw new AppException("El archivo supera los 20 MB.");

            var folder = Path.Combine(AppContext.BaseDirectory, "PrintQueue");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, $"{Guid.NewGuid():N}{Path.GetExtension(file.FileName)}");
            await using (var stream = File.Create(path))
                await file.CopyToAsync(stream);

            int.TryParse(form["pages"], out var pages);
            int.TryParse(form["copies"], out var copies);
            int.TryParse(form["customerId"], out var customerId);
            decimal.TryParse(form["cost"], out var cost);

            var job = new PrintJob
            {
                StationId = st.Id,
                CustomerId = customerId > 0 ? customerId : null,
                FileName = Path.GetFileName(file.FileName),
                ContentType = string.IsNullOrWhiteSpace(file.ContentType)
                    ? "application/octet-stream" : file.ContentType,
                FilePath = path,
                Pages = pages,
                Copies = copies,
                PrinterName = form["printerName"].ToString(),
                Cost = cost
            };
            return Results.Ok(await print.CreateAsync(job));
        });
    }

    private static void MapWebFilterImport(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/webfilter/import", async (ImportWebFilterRequest req,
            AppDbContext db, RealtimeService realtime, SettingsService settings) =>
        {
            var existing = await db.WebFilterRules.AsNoTracking()
                .Select(r => r.Pattern.ToLower()).ToListAsync();
            var known = new HashSet<string>(existing, StringComparer.OrdinalIgnoreCase);
            var now = DateTime.UtcNow;
            var added = 0;

            foreach (var item in req.Rules)
            {
                var pattern = Normalize(item.Pattern);
                if (pattern.Length == 0 || !known.Add(pattern)) continue;
                db.WebFilterRules.Add(new WebFilterRule
                {
                    Pattern = pattern,
                    Kind = item.Kind,
                    Category = item.Category,
                    Schedule = item.Schedule,
                    Active = true,
                    Notes = item.Notes,
                    CreatedUtc = now,
                    UpdatedUtc = now
                });
                added++;
            }

            if (added > 0)
            {
                await db.SaveChangesAsync();
                var rules = await db.WebFilterRules.AsNoTracking().Where(r => r.Active)
                    .OrderBy(r => r.Pattern)
                    .Select(r => new WebFilterRuleDto(r.Id, r.Pattern, r.Kind, r.Active, r.Notes,
                        r.CreatedUtc, r.UpdatedUtc, r.Category, r.Schedule))
                    .ToListAsync();
                var port = Math.Clamp(await settings.GetIntAsync(SettingsKeys.WebFilterProxyPort, 8877),
                    1024, 65535);
                await realtime.WebFilterChangedAsync(new WebFilterPlaylistDto(rules, DateTime.UtcNow,
                    await settings.GetBoolAsync(SettingsKeys.WebFilterProxyEnabled, true), port));
            }

            return Results.Ok(new WebFilterImportResult(added, req.Rules.Count - added, req.Rules.Count));
        }).WithTags("NetFiltroWeb").RequireAuthorization("Admin");
    }

    private static string Normalize(string value)
    {
        var text = (value ?? string.Empty).Trim().ToLowerInvariant();
        if (text.StartsWith("http://", StringComparison.Ordinal)) text = text[7..];
        if (text.StartsWith("https://", StringComparison.Ordinal)) text = text[8..];
        var slash = text.IndexOf('/');
        if (slash >= 0) text = text[..slash];
        if (text.StartsWith("www.", StringComparison.Ordinal)) text = text[4..];
        return text.Trim('.', ' ');
    }
}
