using CyberManager.Server.Data;
using CyberManager.Server.Security;
using CyberManager.Server.Services;
using CyberManager.Shared;
using CyberManager.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace CyberManager.Server.Endpoints;

/// <summary>API del portal de clientes: catálogo, pedidos, puntos y tarjetas PIN.</summary>
public static class StoreEndpoints
{
    public static IEndpointRouteBuilder MapStoreEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/store/login", async (StoreLoginRequest req, PrepaidService prepaid,
            TokenService tokens, SettingsService settings) =>
        {
            if (!await settings.GetBoolAsync(SettingsKeys.StoreEnabled, false))
                throw new AppException("La tienda web no está habilitada.", 403);
            var customer = await prepaid.AuthenticateAsync(req.Username, req.Password);
            var (token, expires) = tokens.CreateCustomerToken(customer);
            return Results.Ok(new StoreLoginResponse(token, customer.Id, customer.Name, expires));
        }).AllowAnonymous().WithTags("Tienda web");

        var g = app.MapGroup("/api/store").WithTags("Tienda web").RequireAuthorization("Customer");

        g.MapGet("/me", async (HttpContext http, StoreService store)
            => Results.Ok(await store.MeAsync(http.User.CustomerId())));

        g.MapGet("/catalog", async (StoreService store) => Results.Ok(await store.CatalogAsync()));

        g.MapGet("/orders", async (HttpContext http, StoreService store)
            => Results.Ok(await store.MineAsync(http.User.CustomerId())));

        g.MapPost("/orders", async (HttpContext http, CreateStoreOrderRequest req, StoreService store)
            => Results.Ok(await store.CreateAsync(http.User.CustomerId(), req)));

        g.MapDelete("/orders/{id:long}", async (HttpContext http, long id, StoreService store) =>
        {
            await store.CancelByCustomerAsync(id, http.User.CustomerId());
            return Results.NoContent();
        });

        g.MapPost("/pin/redeem", async (HttpContext http, RedeemPinCardRequest req,
            PinCardService cards) => Results.Ok(await cards.RedeemAsync(http.User.CustomerId(), req.Code)));

        g.MapGet("/loyalty", async (HttpContext http, LoyaltyService loyalty)
            => Results.Ok(await loyalty.SummaryAsync(http.User.CustomerId())));

        g.MapGet("/loyalty/history", async (HttpContext http, LoyaltyService loyalty, int take = 100)
            => Results.Ok(await loyalty.HistoryAsync(http.User.CustomerId(), take)));

        return app;
    }
}
