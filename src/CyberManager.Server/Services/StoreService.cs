using System.Text.Json;
using CyberManager.Server.Data;
using CyberManager.Server.Security;
using CyberManager.Shared;
using CyberManager.Shared.Domain;
using CyberManager.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace CyberManager.Server.Services;

/// <summary>
/// Tienda web del cliente. Reutiliza catálogo, sesiones, ventas y puntos existentes:
/// el pedido solo es un envelope de aprobación, no una venta duplicada.
/// </summary>
public class StoreService
{
    private readonly AppDbContext _db;
    private readonly SettingsService _settings;
    private readonly SaleService _sales;
    private readonly LoyaltyService _loyalty;
    private readonly RealtimeService _realtime;

    public StoreService(AppDbContext db, SettingsService settings, SaleService sales,
        LoyaltyService loyalty, RealtimeService realtime)
    {
        _db = db;
        _settings = settings;
        _sales = sales;
        _loyalty = loyalty;
        _realtime = realtime;
    }

    private async Task RequireEnabledAsync()
    {
        if (!await _settings.GetBoolAsync(SettingsKeys.StoreEnabled, false))
            throw new AppException("La tienda web no está habilitada.", 403);
    }

    public async Task<StoreCatalogDto> CatalogAsync()
    {
        await RequireEnabledAsync();
        var ppu = await _loyalty.PointsPerUsdAsync();
        var productRows = await _db.Products.AsNoTracking().Include(p => p.Category)
            .Where(p => p.Active).OrderBy(p => p.Name).ToListAsync();
        var products = productRows.Select(Mappers.ToDto).ToList();
        var categories = await _db.Categories.AsNoTracking().Where(c => c.Active)
            .OrderBy(c => c.SortOrder)
            .Select(c => new CategoryDto(c.Id, c.Name, c.Color, c.SortOrder, c.Active)).ToListAsync();
        var packageRows = await _db.TimePackages.AsNoTracking()
            .Where(p => p.Active && p.Minutes + p.BonusMinutes == TimeRules.ExtensionMinutes)
            .ToListAsync();
        var packages = packageRows.OrderBy(p => p.Price).ThenBy(p => p.Minutes)
            .Select(p => new TimePackageDto(p.Id, p.Name, p.Minutes, p.BonusMinutes, p.Price, p.Active))
            .ToList();

        return new StoreCatalogDto(products, categories, packages, ppu, 1m / ppu,
            await _settings.GetAsync(SettingsKeys.BusinessName, "CyberManager"));
    }

    public async Task<StoreMeDto> MeAsync(int customerId)
    {
        var c = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == customerId)
                ?? throw AppException.NotFound("Cliente");
        var ppu = await _loyalty.PointsPerUsdAsync();
        return new StoreMeDto(c.Id, c.Name, c.Balance, c.LoyaltyPoints, c.PrepaidMinutes, ppu, 1m / ppu);
    }

    public async Task<StoreOrderDto> CreateAsync(int customerId, CreateStoreOrderRequest req)
    {
        await RequireEnabledAsync();
        if (req.Items is null || req.Items.Count == 0)
            throw new AppException("El carrito está vacío.");

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == customerId && c.Active)
                       ?? throw AppException.NotFound("Cliente");

        var items = new List<StoreOrderItemDto>();
        decimal gross = 0, tax = 0;
        foreach (var line in req.Items)
        {
            if (line.Quantity <= 0) continue;
            var product = await _db.Products.AsNoTracking().FirstOrDefaultAsync(p => p.Id == line.ProductId)
                          ?? throw AppException.NotFound("Producto");
            if (!product.Active) throw new AppException($"'{product.Name}' no está disponible.");
            if (!product.IsService && product.Stock < line.Quantity)
                throw new AppException($"Stock insuficiente de '{product.Name}'.");

            var lineTotal = Math.Round(line.Quantity * product.Price, 2, MidpointRounding.AwayFromZero);
            var lineTax = product.TaxRate > 0
                ? Math.Round(lineTotal * product.TaxRate / (100m + product.TaxRate), 2, MidpointRounding.AwayFromZero)
                : 0m;
            gross += lineTotal;
            tax += lineTax;
            items.Add(new StoreOrderItemDto(product.Id, product.Name, line.Quantity,
                product.Price, product.TaxRate, lineTotal));
        }

        if (items.Count == 0) throw new AppException("El carrito no tiene productos válidos.");

        var pointsUsed = Math.Clamp(req.PointsToUse, 0, customer.LoyaltyPoints);
        var ppu = await _loyalty.PointsPerUsdAsync();
        var discount = Math.Min(Math.Round(pointsUsed / ppu, 2, MidpointRounding.AwayFromZero), gross);
        var scale = gross > 0 ? (gross - discount) / gross : 0m;
        var subtotal = Math.Round((gross - tax) * scale, 2, MidpointRounding.AwayFromZero);
        var orderTax = Math.Round(tax * scale, 2, MidpointRounding.AwayFromZero);
        var total = Math.Round(gross - discount, 2, MidpointRounding.AwayFromZero);

        int? stationId = req.StationId;
        int? sessionId = await _db.Sessions.AsNoTracking()
            .Where(s => s.CustomerId == customerId
                        && s.Status != SessionStatus.Closed && s.Status != SessionStatus.Cancelled
                        && (!stationId.HasValue || s.StationId == stationId.Value))
            .OrderByDescending(s => s.Id)
            .Select(s => (int?)s.Id).FirstOrDefaultAsync();

        var order = new StoreOrder
        {
            Number = Guid.NewGuid().ToString("N")[..10],
            CustomerId = customerId,
            StationId = stationId,
            SessionId = sessionId,
            ItemsJson = JsonSerializer.Serialize(items),
            Subtotal = subtotal,
            Discount = discount,
            Tax = orderTax,
            Total = total,
            PointsUsed = pointsUsed,
            Status = StoreOrderStatus.Pending,
            CreatedUtc = DateTime.UtcNow
        };
        _db.StoreOrders.Add(order);
        await _db.SaveChangesAsync();
        order.Number = $"P-{order.Id:D6}";
        await _db.SaveChangesAsync();

        var dto = ToDto(order, customer.Name);
        await _realtime.StoreOrderChangedAsync(dto);
        return dto;
    }

    public async Task<StoreOrderDto> ApproveAsync(long id, int userId)
    {
        var order = await _db.StoreOrders.Include(o => o.Customer)
            .FirstOrDefaultAsync(o => o.Id == id)
            ?? throw AppException.NotFound("Pedido");
        if (order.Status != StoreOrderStatus.Pending)
            throw new AppException("El pedido ya fue resuelto.", 409);

        var items = ParseItems(order.ItemsJson);
        if (items.Count == 0) throw new AppException("El pedido no tiene productos.");

        var customerId = order.CustomerId ?? throw new AppException("El pedido no tiene cliente asociado.");
        if (order.PointsUsed > 0)
            await _loyalty.RedeemAsync(customerId, order.PointsUsed,
                $"store:{order.Number}", $"Canje en pedido {order.Number}");

        var customer = await _db.Customers.AsNoTracking().FirstAsync(c => c.Id == customerId);
        var method = order.SessionId is int
            ? PaymentMethod.Pending
            : customer.Balance >= order.Total
                ? PaymentMethod.CustomerBalance
                : throw new AppException(
                    "El cliente no tiene saldo ni sesión activa para cubrir el pedido.", 409);

        var sale = await _sales.CreateAsync(new CreateSaleRequest(
            items.Select(i => new SaleItemRequest(i.ProductId, i.Description, i.Quantity,
                i.UnitPrice, 0m, i.TaxRate)).ToList(),
            method, 0, order.Discount, customerId, order.StationId, order.SessionId,
            $"Pedido web {order.Number}"), userId);

        order.SaleId = sale.Id;
        order.Status = StoreOrderStatus.Approved;
        order.ResolvedByUserId = userId;
        order.ResolvedUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        var dto = ToDto(order, customer.Name);
        await _realtime.StoreOrderChangedAsync(dto);
        return dto;
    }

    public async Task<StoreOrderDto> RejectAsync(long id, int userId, string? reason)
    {
        var order = await _db.StoreOrders.Include(o => o.Customer).FirstOrDefaultAsync(o => o.Id == id)
                    ?? throw AppException.NotFound("Pedido");
        if (order.Status != StoreOrderStatus.Pending)
            throw new AppException("El pedido ya fue resuelto.", 409);

        order.Status = StoreOrderStatus.Rejected;
        order.RejectionReason = reason;
        order.ResolvedByUserId = userId;
        order.ResolvedUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        var dto = ToDto(order, order.Customer?.Name);
        await _realtime.StoreOrderChangedAsync(dto);
        return dto;
    }

    public async Task<StoreOrderDto> CancelByCustomerAsync(long id, int customerId)
    {
        var order = await _db.StoreOrders.Include(o => o.Customer).FirstOrDefaultAsync(o => o.Id == id)
                    ?? throw AppException.NotFound("Pedido");
        if (order.CustomerId != customerId)
            throw new AppException("El pedido no pertenece a su cuenta.", 403);
        if (order.Status != StoreOrderStatus.Pending)
            throw new AppException("El pedido ya fue resuelto.", 409);

        order.Status = StoreOrderStatus.Cancelled;
        order.ResolvedUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        var dto = ToDto(order, order.Customer?.Name);
        await _realtime.StoreOrderChangedAsync(dto);
        return dto;
    }

    public async Task<List<StoreOrderDto>> ListAsync(StoreOrderStatus? status = null, int take = 200)
    {
        take = Math.Clamp(take, 1, 500);
        var query = _db.StoreOrders.AsNoTracking().Include(o => o.Customer).AsQueryable();
        if (status is StoreOrderStatus s) query = query.Where(o => o.Status == s);
        var orders = await query.OrderByDescending(o => o.Id).Take(take).ToListAsync();
        return orders.Select(o => ToDto(o, o.Customer?.Name)).ToList();
    }

    public async Task<List<StoreOrderDto>> MineAsync(int customerId, int take = 100)
    {
        take = Math.Clamp(take, 1, 500);
        var orders = await _db.StoreOrders.AsNoTracking().Include(o => o.Customer)
            .Where(o => o.CustomerId == customerId).OrderByDescending(o => o.Id).Take(take).ToListAsync();
        return orders.Select(o => ToDto(o, o.Customer?.Name)).ToList();
    }

    private static List<StoreOrderItemDto> ParseItems(string json)
    {
        try { return JsonSerializer.Deserialize<List<StoreOrderItemDto>>(json) ?? new(); }
        catch { return new(); }
    }

    private static StoreOrderDto ToDto(StoreOrder o, string? customerName) => new(
        o.Id, o.Number, o.CustomerId, customerName, o.StationId, o.SessionId,
        ParseItems(o.ItemsJson), o.Subtotal, o.Discount, o.Tax, o.Total, o.PointsUsed,
        o.Status, o.RejectionReason, o.SaleId, o.CreatedUtc, o.ResolvedUtc);
}
