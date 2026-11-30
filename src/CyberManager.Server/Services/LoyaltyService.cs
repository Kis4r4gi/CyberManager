using CyberManager.Server.Data;
using CyberManager.Shared;
using CyberManager.Shared.Domain;
using CyberManager.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace CyberManager.Server.Services;

/// <summary>
/// Programa de puntos inspirado en CyberPlanet. El saldo vive en un ledger inmutable
/// y se refleja en <see cref="Customer.LoyaltyPoints"/> para consultas rápidas.
/// </summary>
public class LoyaltyService
{
    private readonly AppDbContext _db;
    private readonly SettingsService _settings;

    public LoyaltyService(AppDbContext db, SettingsService settings)
    {
        _db = db;
        _settings = settings;
    }

    public async Task<decimal> PointsPerUsdAsync()
    {
        var value = await _settings.GetDecimalAsync(SettingsKeys.PointsPerUsd, 100m);
        return value > 0 ? value : 100m;
    }

    public async Task<decimal> UsdPerPointAsync() => 1m / await PointsPerUsdAsync();

    public async Task<int> BalanceAsync(int customerId)
    {
        var customer = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId)
                       ?? throw AppException.NotFound("Cliente");
        return customer.LoyaltyPoints;
    }

    public async Task<LoyaltySummaryDto> SummaryAsync(int customerId)
    {
        var customer = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == customerId)
                       ?? throw AppException.NotFound("Cliente");
        var rows = await _db.LoyaltyLedger.AsNoTracking()
            .Where(x => x.CustomerId == customerId)
            .Select(x => new { x.Type, x.Points })
            .ToListAsync();

        var ppu = await PointsPerUsdAsync();
        return new LoyaltySummaryDto(
            customerId, customer.LoyaltyPoints,
            rows.Where(x => x.Type == LoyaltyEntryType.Earn || x.Type == LoyaltyEntryType.Refund)
                .Sum(x => x.Points),
            rows.Where(x => x.Type == LoyaltyEntryType.Redeem).Sum(x => -x.Points),
            ppu, 1m / ppu);
    }

    public async Task<List<LoyaltyLedgerDto>> HistoryAsync(int customerId, int take = 100)
    {
        take = Math.Clamp(take, 1, 500);
        return await _db.LoyaltyLedger.AsNoTracking()
            .Where(x => x.CustomerId == customerId)
            .OrderByDescending(x => x.Id)
            .Take(take)
            .Select(x => new LoyaltyLedgerDto(x.Id, x.CustomerId, x.Type, x.Points,
                x.BalanceAfter, x.Reference, x.Description, x.CreatedUtc))
            .ToListAsync();
    }

    /// <summary>Devuelve puntos por una venta ya cobrada. Idempotente por número de venta.</summary>
    public async Task<int> EarnFromSaleAsync(int customerId, decimal totalUsd, string saleNumber)
    {
        if (totalUsd <= 0) return 0;
        var percent = await _settings.GetDecimalAsync(SettingsKeys.LoyaltyEarnPercent, 2m);
        var ppu = await PointsPerUsdAsync();
        var points = (int)Math.Floor(totalUsd * ppu * Math.Max(0, percent) / 100m);
        if (points <= 0) return 0;

        await AddAsync(customerId, LoyaltyEntryType.Earn, points,
            $"sale:{saleNumber}", $"Puntos por venta {saleNumber}");
        return points;
    }

    /// <summary>Revierte los puntos ganados por una venta anulada.</summary>
    public async Task RefundSaleAsync(int customerId, string saleNumber)
    {
        var reference = $"sale:{saleNumber}";
        var earned = await _db.LoyaltyLedger.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Reference == reference && x.CustomerId == customerId);
        if (earned is null || earned.Points <= 0) return;

        await AddAsync(customerId, LoyaltyEntryType.Refund, -earned.Points,
            $"refund:{saleNumber}", $"Reversión de puntos por anulación {saleNumber}");
    }

    /// <summary>Descuenta puntos. Lanza AppException si el saldo es insuficiente.</summary>
    public async Task RedeemAsync(int customerId, int points, string reference, string description)
    {
        if (points <= 0) return;
        if (await ExistsAsync(reference))
        {
            var existing = await _db.LoyaltyLedger.AsNoTracking()
                .FirstAsync(x => x.Reference == reference);
            if (existing.CustomerId == customerId) return;
            throw new AppException("La referencia de puntos ya fue usada por otro cliente.", 409);
        }

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == customerId)
                       ?? throw AppException.NotFound("Cliente");
        if (customer.LoyaltyPoints < points)
            throw new AppException($"Puntos insuficientes. Disponible: {customer.LoyaltyPoints}.");

        await AddAsync(customerId, LoyaltyEntryType.Redeem, -points, reference, description);
    }

    /// <summary>Ajuste manual del administrador (positivo o negativo).</summary>
    public async Task<LoyaltyLedgerDto> AdjustAsync(SaveLoyaltyAdjustmentRequest req)
    {
        if (req.Points == 0) throw new AppException("Indique una cantidad de puntos distinta de cero.");
        var reference = $"adj:{Guid.NewGuid():N}";
        var entry = await AddAsync(req.CustomerId,
            req.Points > 0 ? LoyaltyEntryType.Adjustment : LoyaltyEntryType.Redeem,
            req.Points, reference, req.Description);
        return new LoyaltyLedgerDto(entry.Id, entry.CustomerId, entry.Type, entry.Points,
            entry.BalanceAfter, entry.Reference, entry.Description, entry.CreatedUtc);
    }

    private async Task<bool> ExistsAsync(string reference)
        => await _db.LoyaltyLedger.AsNoTracking().AnyAsync(x => x.Reference == reference);

    private async Task<LoyaltyLedgerEntry> AddAsync(int customerId, LoyaltyEntryType type,
        int points, string? reference, string description)
    {
        if (!string.IsNullOrWhiteSpace(reference) && await ExistsAsync(reference))
            return await _db.LoyaltyLedger.FirstAsync(x => x.Reference == reference);

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == customerId)
                       ?? throw AppException.NotFound("Cliente");

        var balance = customer.LoyaltyPoints + points;
        if (balance < 0) throw new AppException("El ajuste dejaría un saldo de puntos negativo.");

        var entry = new LoyaltyLedgerEntry
        {
            CustomerId = customerId,
            Type = type,
            Points = points,
            BalanceAfter = balance,
            Reference = string.IsNullOrWhiteSpace(reference) ? null : reference,
            Description = description,
            CreatedUtc = DateTime.UtcNow
        };
        customer.LoyaltyPoints = balance;
        _db.LoyaltyLedger.Add(entry);
        await _db.SaveChangesAsync();
        return entry;
    }
}
