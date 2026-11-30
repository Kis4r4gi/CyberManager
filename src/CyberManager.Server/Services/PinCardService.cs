using System.Security.Cryptography;
using CyberManager.Server.Data;
using CyberManager.Server.Security;
using CyberManager.Shared;
using CyberManager.Shared.Domain;
using CyberManager.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace CyberManager.Server.Services;

/// <summary>
/// Tarjetas PIN prepagas. Reutiliza los hashes PBKDF2, el monedero de minutos y el
/// saldo monetario del cliente; no crea un sistema de crédito paralelo.
/// </summary>
public class PinCardService
{
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    private readonly AppDbContext _db;
    private readonly RealtimeService _realtime;

    public PinCardService(AppDbContext db, RealtimeService realtime)
    {
        _db = db;
        _realtime = realtime;
    }

    public async Task<List<string>> GenerateAsync(GeneratePinCardsRequest req)
    {
        var count = Math.Clamp(req.Count, 1, 500);
        var prefix = string.IsNullOrWhiteSpace(req.LabelPrefix) ? "PIN" : req.LabelPrefix.Trim();
        if (req.ProductId is int pid && !await _db.Products.AnyAsync(p => p.Id == pid))
            throw AppException.NotFound("Producto");

        var codes = new List<string>();
        for (var i = 0; i < count; i++)
        {
            var code = GenerateCode();
            var normalized = Normalize(code);
            var (hash, salt) = PasswordHasher.Create(normalized);
            _db.PinCards.Add(new PinCard
            {
                Label = $"{prefix}-{i + 1:D3}",
                CodeHash = hash,
                CodeSalt = salt,
                Last4 = normalized[^4..],
                Minutes = Math.Max(0, req.Minutes),
                CreditUsd = Math.Max(0, req.CreditUsd),
                ProductId = req.ProductId,
                Status = PinCardStatus.Available,
                CreatedUtc = DateTime.UtcNow
            });
            codes.Add(code);
        }

        await _db.SaveChangesAsync();
        await _realtime.BroadcastEventAsync("PinCardsGenerated", $"{count} tarjeta(s) PIN generada(s)");
        return codes;
    }

    public async Task<List<PinCardDto>> ListAsync(PinCardStatus? status = null, int take = 200)
    {
        take = Math.Clamp(take, 1, 1000);
        var q = _db.PinCards.AsNoTracking().AsQueryable();
        if (status is PinCardStatus s) q = q.Where(x => x.Status == s);
        return await q.OrderByDescending(x => x.Id).Take(take).Select(x => new PinCardDto(
            x.Id, x.Label, x.Last4, x.Minutes, x.CreditUsd, x.ProductId, x.Status,
            x.CustomerId, x.ActivatedUtc, x.RedeemedUtc, x.CreatedUtc)).ToListAsync();
    }

    public async Task<PinCardDto> RedeemAsync(int customerId, string code)
    {
        var normalized = Normalize(code);
        if (normalized.Length < 6) throw new AppException("El código PIN no es válido.");

        var customer = await _db.Customers.FirstOrDefaultAsync(c => c.Id == customerId && c.Active)
                       ?? throw AppException.NotFound("Cliente");

        var candidates = await _db.PinCards.Where(x => x.Status == PinCardStatus.Available).ToListAsync();
        var card = candidates.FirstOrDefault(x =>
            string.Equals(x.Last4, normalized[^4..], StringComparison.Ordinal)
            && PasswordHasher.Verify(normalized, x.CodeHash, x.CodeSalt));

        if (card is null) throw new AppException("El código PIN no es válido o ya fue usado.", 404);

        await using var tx = await _db.Database.BeginTransactionAsync();
        card.Status = PinCardStatus.Redeemed;
        card.CustomerId = customerId;
        card.ActivatedUtc = DateTime.UtcNow;
        card.RedeemedUtc = DateTime.UtcNow;
        customer.PrepaidMinutes += card.Minutes;
        if (card.CreditUsd > 0)
        {
            customer.Balance = Math.Round(customer.Balance + card.CreditUsd, 2, MidpointRounding.AwayFromZero);
            _db.CustomerTransactions.Add(new CustomerTransaction
            {
                CustomerId = customerId,
                Type = CustomerTransactionType.Recharge,
                Amount = card.CreditUsd,
                BalanceAfter = customer.Balance,
                Description = $"Tarjeta PIN {card.Label}",
                UserId = null
            });
        }
        await _db.SaveChangesAsync();
        await tx.CommitAsync();

        await _realtime.BroadcastEventAsync("PinCardRedeemed",
            $"{customer.Name}: tarjeta {card.Label} (+{card.Minutes} min, ${card.CreditUsd:F2})", customerId);

        return new PinCardDto(card.Id, card.Label, card.Last4, card.Minutes, card.CreditUsd,
            card.ProductId, card.Status, card.CustomerId, card.ActivatedUtc, card.RedeemedUtc,
            card.CreatedUtc);
    }

    public async Task DisableAsync(int id)
    {
        var card = await _db.PinCards.FirstOrDefaultAsync(x => x.Id == id)
                   ?? throw AppException.NotFound("Tarjeta PIN");
        card.Status = PinCardStatus.Disabled;
        await _db.SaveChangesAsync();
    }

    private static string GenerateCode()
    {
        var chars = new char[12];
        for (var i = 0; i < chars.Length; i++)
            chars[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
        var raw = new string(chars);
        return $"{raw[..4]}-{raw[4..8]}-{raw[8..]}";
    }

    private static string Normalize(string? value)
    {
        var text = new string((value ?? string.Empty)
            .Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        return text;
    }
}
