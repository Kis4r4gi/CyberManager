using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CyberManager.Shared;
using CyberManager.Shared.Domain;
using CyberManager.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace CyberManager.Server.Services;

/// <summary>
/// Cobros de Pago Móvil y conciliación contra los avisos de crédito que llegan
/// por SMS o correo. La verificación se hace contra la cuenta del comercio; el
/// servidor nunca se conecta al banco ni guarda credenciales bancarias.
/// </summary>
public class PagoMovilService
{
    private readonly Data.AppDbContext _db;
    private readonly ExchangeRateService _rates;
    private readonly SettingsService _settings;
    private readonly RealtimeService _realtime;

    public PagoMovilService(Data.AppDbContext db, ExchangeRateService rates,
        SettingsService settings, RealtimeService realtime)
    {
        _db = db;
        _rates = rates;
        _settings = settings;
        _realtime = realtime;
    }

    // ---- cobros ----

    public async Task<List<PagoMovilChargeDto>> ListChargesAsync(DateTime? from, DateTime? to,
        PagoMovilChargeStatus? status, int take = 300)
    {
        await ExpireOverdueAsync();

        var start = (from ?? DateTime.UtcNow.AddDays(-7)).ToUniversalTime();
        var end = (to ?? DateTime.UtcNow.AddDays(1)).ToUniversalTime();

        var query = _db.PagoMovilCharges.AsNoTracking()
            .Where(c => c.CreatedUtc >= start && c.CreatedUtc <= end);
        if (status is PagoMovilChargeStatus value) query = query.Where(c => c.Status == value);

        var charges = await query
            .OrderByDescending(c => c.CreatedUtc)
            .Take(Math.Clamp(take, 1, 1000))
            .ToListAsync();

        return await MapChargesAsync(charges);
    }

    public async Task<PagoMovilChargeDto> GetChargeAsync(long id)
    {
        var charge = await _db.PagoMovilCharges.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == id)
            ?? throw AppException.NotFound("Cobro");
        return (await MapChargesAsync(new List<PagoMovilCharge> { charge }))[0];
    }

    public async Task<PagoMovilChargeDto> CreateChargeAsync(CreatePagoMovilChargeRequest req, int? userId)
    {
        var rate = await _rates.GetRateAsync();

        decimal amountVes;
        decimal amountUsd;
        if (req.AmountVes is decimal ves && ves > 0)
        {
            amountVes = Math.Round(ves, 2, MidpointRounding.AwayFromZero);
            amountUsd = rate > 0 ? Math.Round(amountVes / rate, 2, MidpointRounding.AwayFromZero) : 0m;
        }
        else if (req.AmountUsd is decimal usd && usd > 0)
        {
            amountUsd = Math.Round(usd, 2, MidpointRounding.AwayFromZero);
            if (rate <= 0)
                throw new AppException("Debe registrar la tasa de cambio del día antes de crear cobros en bolívares.");
            amountVes = Money.ToVes(amountUsd, rate);
        }
        else
        {
            throw new AppException("Indique el monto del cobro.");
        }

        if (amountVes <= 0)
            throw new AppException("Debe registrar la tasa de cambio del día antes de crear cobros en bolívares.");

        var reference = NormalizeReference(req.Reference);
        if (reference is { Length: > 32 })
            throw new AppException("La referencia no puede superar los 32 caracteres.");

        if (reference is not null && await _db.PagoMovilCharges.AnyAsync(c =>
                c.Reference == reference &&
                (c.Status == PagoMovilChargeStatus.Pending || c.Status == PagoMovilChargeStatus.Verified)))
            throw new AppException("Ya existe un cobro con esa referencia.");

        var minutes = Math.Clamp(req.ExpiresMinutes ?? 30, 1, 7 * 24 * 60);
        var now = DateTime.UtcNow;

        var charge = new PagoMovilCharge
        {
            // El número definitivo usa el Id; el temporal solo evita choques del índice único.
            Number = $"TMP-{Guid.NewGuid():N}",
            AmountVes = amountVes,
            AmountUsd = amountUsd,
            ExchangeRate = rate,
            Reference = reference,
            PayerPhone = CleanPhone(req.PayerPhone),
            PayerBank = Clean(req.PayerBank, 80),
            Notes = Clean(req.Notes, 500),
            Status = PagoMovilChargeStatus.Pending,
            Source = PagoMovilSource.Manual,
            SaleId = req.SaleId,
            CreatedByUserId = userId is > 0 ? userId : null,
            CreatedUtc = now,
            ExpiresUtc = now.AddMinutes(minutes)
        };

        _db.PagoMovilCharges.Add(charge);
        await _db.SaveChangesAsync();

        charge.Number = $"PM-{charge.Id:D6}";
        await _db.SaveChangesAsync();

        // Si el aviso del banco llegó antes que el cobro, se concilia de inmediato.
        if (reference is not null)
        {
            var payment = await _db.PagoMovilPayments.FirstOrDefaultAsync(p => p.Reference == reference);
            if (payment is not null && payment.ChargeId is null &&
                payment.Status != PagoMovilPaymentStatus.Ignored &&
                await AmountsMatchAsync(charge, payment, force: true))
            {
                Attach(charge, payment, userId);
                await _db.SaveChangesAsync();
            }
        }

        var dto = await GetChargeAsync(charge.Id);
        await _realtime.PagoMovilChangedAsync(dto,
            $"Cobro {dto.Number}: {StatusText(dto.Status)} · Bs {dto.AmountVes:N2} · ref {dto.Reference ?? "sin referencia"}");
        return dto;
    }

    public async Task<PagoMovilChargeDto> VerifyChargeAsync(long id, VerifyPagoMovilChargeRequest req, int? userId)
    {
        var charge = await _db.PagoMovilCharges.FirstOrDefaultAsync(c => c.Id == id)
            ?? throw AppException.NotFound("Cobro");

        if (charge.Status == PagoMovilChargeStatus.Verified)
            return await GetChargeAsync(id);
        if (charge.Status == PagoMovilChargeStatus.Rejected)
            throw new AppException("El cobro fue rechazado. Cree uno nuevo para verificarlo.");

        var reference = NormalizeReference(req.Reference) ?? NormalizeReference(charge.Reference);
        if (reference is null)
            throw new AppException("Indique la referencia del pago.");
        if (reference.Length > 32)
            throw new AppException("La referencia no puede superar los 32 caracteres.");

        var payment = await _db.PagoMovilPayments.FirstOrDefaultAsync(p => p.Reference == reference);
        if (payment is not null && payment.ChargeId is long other && other != charge.Id)
        {
            var otherCharge = await _db.PagoMovilCharges.AsNoTracking()
                .FirstOrDefaultAsync(c => c.Id == other);
            throw new AppException(
                $"La referencia ya está aplicada al cobro {otherCharge?.Number ?? $"#{other}"}.", 409);
        }

        if (payment is null)
        {
            var rate = charge.ExchangeRate > 0 ? charge.ExchangeRate : await _rates.GetRateAsync();
            payment = new PagoMovilPayment
            {
                Reference = reference,
                AmountVes = charge.AmountVes,
                AmountUsd = charge.AmountUsd,
                ExchangeRate = rate,
                PayerPhone = CleanPhone(req.PayerPhone) ?? charge.PayerPhone,
                PayerBank = Clean(req.PayerBank, 80) ?? charge.PayerBank,
                PaidUtc = req.PaidUtc?.ToUniversalTime() ?? DateTime.UtcNow,
                ReceivedUtc = DateTime.UtcNow,
                Source = PagoMovilSource.Manual,
                Status = PagoMovilPaymentStatus.Matched,
                ChargeId = charge.Id,
                RawMessage = Clean(req.Notes, 500)
            };
            _db.PagoMovilPayments.Add(payment);
        }
        else
        {
            payment.ChargeId = charge.Id;
            payment.Status = PagoMovilPaymentStatus.Matched;
            payment.PaidUtc ??= req.PaidUtc?.ToUniversalTime() ?? DateTime.UtcNow;
        }

        if (CleanPhone(req.PayerPhone) is { } phone) charge.PayerPhone = phone;
        if (Clean(req.PayerBank, 80) is { } bank) charge.PayerBank = bank;
        if (Clean(req.Notes, 500) is { } notes) charge.Notes = AppendNote(charge.Notes, notes);

        Attach(charge, payment, userId);
        await _db.SaveChangesAsync();

        var dto = await GetChargeAsync(charge.Id);
        await _realtime.PagoMovilChangedAsync(dto, $"Cobro {dto.Number} verificado");
        return dto;
    }

    public async Task<PagoMovilChargeDto> RejectChargeAsync(long id, string? reason, int? userId)
    {
        var charge = await _db.PagoMovilCharges.FirstOrDefaultAsync(c => c.Id == id)
            ?? throw AppException.NotFound("Cobro");

        if (charge.Status == PagoMovilChargeStatus.Verified)
            throw new AppException("Un cobro verificado no se puede rechazar.");
        if (charge.Status == PagoMovilChargeStatus.Rejected)
            return await GetChargeAsync(id);

        charge.Status = PagoMovilChargeStatus.Rejected;
        charge.VerifiedByUserId = userId is > 0 ? userId : null;
        charge.VerifiedUtc = DateTime.UtcNow;
        charge.RawMessage = AppendNote(charge.RawMessage,
            string.IsNullOrWhiteSpace(reason) ? "Rechazado por el cajero." : $"Rechazado: {reason.Trim()}");
        await _db.SaveChangesAsync();

        var dto = await GetChargeAsync(charge.Id);
        await _realtime.PagoMovilChangedAsync(dto, $"Cobro {dto.Number} rechazado");
        return dto;
    }

    // ---- créditos recibidos ----

    public async Task<List<PagoMovilPaymentDto>> ListPaymentsAsync(PagoMovilPaymentStatus? status, int take = 200)
    {
        var query = _db.PagoMovilPayments.AsNoTracking().Include(p => p.Charge).AsQueryable();
        if (status is PagoMovilPaymentStatus value) query = query.Where(p => p.Status == value);

        var payments = await query
            .OrderByDescending(p => p.ReceivedUtc)
            .Take(Math.Clamp(take, 1, 500))
            .ToListAsync();
        return payments.Select(ToDto).ToList();
    }

    public async Task<PagoMovilPaymentDto> AssignPaymentAsync(long paymentId, long chargeId, int? userId)
    {
        var payment = await _db.PagoMovilPayments.Include(p => p.Charge)
            .FirstOrDefaultAsync(p => p.Id == paymentId)
            ?? throw AppException.NotFound("Crédito");
        var charge = await _db.PagoMovilCharges.FirstOrDefaultAsync(c => c.Id == chargeId)
            ?? throw AppException.NotFound("Cobro");

        if (payment.ChargeId is long other && other != charge.Id)
            throw new AppException("El crédito ya está aplicado a otro cobro.", 409);
        if (charge.Status == PagoMovilChargeStatus.Verified && payment.ChargeId == charge.Id)
            return ToDto(payment);
        if (charge.Status == PagoMovilChargeStatus.Verified)
            throw new AppException("El cobro ya está verificado.");
        if (charge.Status == PagoMovilChargeStatus.Rejected)
            throw new AppException("El cobro está rechazado.");

        if (!await AmountsMatchAsync(charge, payment, force: true))
            throw new AppException("El monto del crédito no coincide con el cobro.");

        if (charge.Reference is not null && charge.Reference != payment.Reference)
            throw new AppException("La referencia del cobro no coincide con la del crédito.");

        Attach(charge, payment, userId);
        await _db.SaveChangesAsync();

        var dto = await GetChargeAsync(charge.Id);
        await _realtime.PagoMovilChangedAsync(dto, $"Crédito aplicado al cobro {dto.Number}");
        return ToDto(payment);
    }

    // ---- recepción de avisos ----

    public async Task<PagoMovilIngestResult> IngestAsync(PagoMovilIngestRequest req)
    {
        if (!await _settings.GetBoolAsync(SettingsKeys.PagoMovilEnabled, true))
            return new PagoMovilIngestResult(false, false, null, false, null,
                "La verificación de Pago Móvil está desactivada.");

        var parse = PagoMovilParser.Parse(req.Text);
        if (!parse.Parsed || parse.Reference is null || parse.AmountVes is not > 0)
            return new PagoMovilIngestResult(false, false, null, false, null,
                parse.Error ?? "No se pudo interpretar el mensaje.");

        var reference = NormalizeReference(parse.Reference);
        if (string.IsNullOrEmpty(reference))
            return new PagoMovilIngestResult(false, false, null, false, null,
                "El mensaje no contiene una referencia válida.");

        var existing = await _db.PagoMovilPayments.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Reference == reference);
        if (existing is not null)
        {
            return new PagoMovilIngestResult(true, true, existing.Id, existing.ChargeId is not null,
                existing.ChargeId, $"La referencia {reference} ya estaba registrada.");
        }

        await ExpireOverdueAsync();

        var rate = await _rates.GetRateAsync();
        var received = req.ReceivedUtc?.ToUniversalTime() ?? DateTime.UtcNow;
        var payment = new PagoMovilPayment
        {
            Reference = reference,
            AmountVes = parse.AmountVes.Value,
            AmountUsd = rate > 0 ? Math.Round(parse.AmountVes.Value / rate, 2, MidpointRounding.AwayFromZero) : 0m,
            ExchangeRate = rate,
            PayerPhone = parse.PayerPhone,
            PayerBank = parse.PayerBank,
            PaidUtc = parse.PaidUtc,
            ReceivedUtc = received,
            Source = req.Source ?? PagoMovilSource.Sms,
            Status = PagoMovilPaymentStatus.Unmatched,
            Sender = Clean(req.Sender, 160),
            RawMessage = Clean(req.Text, 2000),
            CreatedUtc = DateTime.UtcNow
        };

        _db.PagoMovilPayments.Add(payment);
        await _db.SaveChangesAsync();

        var charge = await TryMatchAsync(payment);
        if (charge is not null)
        {
            Attach(charge, payment, null);
            await _db.SaveChangesAsync();
        }

        var paymentDto = ToDto(payment);
        await _realtime.PagoMovilChangedAsync(
            charge is null ? paymentDto : await GetChargeAsync(charge.Id),
            charge is null
                ? $"Pago Móvil capturado · ref {reference} · Bs {payment.AmountVes:N2} (sin cobro asociado)"
                : $"Pago Móvil verificado · {charge.Number} · ref {reference} · Bs {payment.AmountVes:N2}");

        return new PagoMovilIngestResult(true, false, payment.Id, charge is not null, charge?.Id,
            charge is null
                ? $"Crédito por Bs {payment.AmountVes:N2} registrado; no coincide con un cobro pendiente."
                : $"Crédito aplicado al cobro {charge.Number}.");
    }

    public Task<PagoMovilParseResult> ParseAsync(string? text) => Task.FromResult(PagoMovilParser.Parse(text));

    // ---- configuración ----

    public async Task<PagoMovilSettingsDto> GetSettingsAsync(HttpContext? http = null)
    {
        var token = await _settings.GetAsync(SettingsKeys.PagoMovilIngestToken);
        if (string.IsNullOrWhiteSpace(token))
        {
            token = NewToken();
            await _settings.SetAsync(SettingsKeys.PagoMovilIngestToken, token);
        }

        var localUrls = BuildLocalUrls(http);
        var publicBase = GetPublicBase();
        var payload = BuildPairingPayload(token, localUrls, publicBase);

        return new PagoMovilSettingsDto(
            await _settings.GetBoolAsync(SettingsKeys.PagoMovilEnabled, true),
            token,
            await _settings.GetDecimalAsync(SettingsKeys.PagoMovilToleranceVes, 0.01m),
            await _settings.GetIntAsync(SettingsKeys.PagoMovilWindowMinutes, 1440),
            await _settings.GetBoolAsync(SettingsKeys.PagoMovilAutoVerify, true),
            "/api/pagos-movil/ingest",
            localUrls,
            string.IsNullOrWhiteSpace(publicBase) ? null : $"{publicBase}/api/pagos-movil/ingest",
            payload);
    }

    public async Task<PagoMovilSettingsDto> SaveSettingsAsync(PagoMovilSettingsRequest req, HttpContext? http = null)
    {
        var tolerance = Math.Clamp(req.ToleranceVes, 0m, 1000m);
        var window = Math.Clamp(req.WindowMinutes, 1, 7 * 24 * 60);

        await _settings.SetManyAsync(new[]
        {
            new KeyValuePair<string, string>(SettingsKeys.PagoMovilEnabled, req.Enabled.ToString()),
            new KeyValuePair<string, string>(SettingsKeys.PagoMovilToleranceVes,
                tolerance.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new KeyValuePair<string, string>(SettingsKeys.PagoMovilWindowMinutes, window.ToString()),
            new KeyValuePair<string, string>(SettingsKeys.PagoMovilAutoVerify, req.AutoVerify.ToString())
        });

        return await GetSettingsAsync(http);
    }

    public async Task<PagoMovilSettingsDto> ResetTokenAsync(HttpContext? http = null)
    {
        await _settings.SetAsync(SettingsKeys.PagoMovilIngestToken, NewToken());
        return await GetSettingsAsync(http);
    }

    public async Task<bool> ValidateIngestTokenAsync(string? token)
    {
        var expected = await _settings.GetAsync(SettingsKeys.PagoMovilIngestToken);
        if (string.IsNullOrWhiteSpace(expected) || string.IsNullOrWhiteSpace(token))
            return false;

        var a = Encoding.UTF8.GetBytes(expected.Trim());
        var b = Encoding.UTF8.GetBytes(token.Trim());
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    // ---- conciliación ----

    private async Task<PagoMovilCharge?> TryMatchAsync(PagoMovilPayment payment)
    {
        if (!await _settings.GetBoolAsync(SettingsKeys.PagoMovilAutoVerify, true))
            return null;

        var tolerance = await _settings.GetDecimalAsync(SettingsKeys.PagoMovilToleranceVes, 0.01m);
        var window = await _settings.GetIntAsync(SettingsKeys.PagoMovilWindowMinutes, 1440);
        tolerance = Math.Max(0m, tolerance);

        var paymentTime = payment.PaidUtc ?? payment.ReceivedUtc;
        var from = paymentTime.AddMinutes(-Math.Max(1, window));
        var to = paymentTime.AddMinutes(5);

        // El conjunto de cobros pendientes es pequeño; se filtra en memoria para
        // comparar montos y teléfonos sin depender de traducciones de EF.
        var candidates = await _db.PagoMovilCharges
            .Where(c => c.Status == PagoMovilChargeStatus.Pending)
            .ToListAsync();

        var matches = candidates
            .Where(c => c.CreatedUtc >= from && c.CreatedUtc <= to)
            .Where(c => Math.Abs(c.AmountVes - payment.AmountVes) <= tolerance)
            .Where(c => ReferenceCompatible(c, payment))
            .Where(c => PhoneCompatible(c, payment))
            .ToList();

        if (matches.Count > 1)
        {
            var exact = matches.Where(c => c.Reference is not null &&
                                           c.Reference == payment.Reference).ToList();
            if (exact.Count == 1) return exact[0];
            return null;
        }

        return matches.SingleOrDefault();
    }

    private static bool ReferenceCompatible(PagoMovilCharge charge, PagoMovilPayment payment)
        => charge.Reference is null || charge.Reference == payment.Reference;

    private static bool PhoneCompatible(PagoMovilCharge charge, PagoMovilPayment payment)
    {
        var a = LastFour(charge.PayerPhone);
        var b = LastFour(payment.PayerPhone);
        return a is null || b is null || a == b;
    }

    private static string? LastFour(string? phone)
    {
        if (string.IsNullOrWhiteSpace(phone)) return null;
        var digits = new string(phone.Where(char.IsDigit).ToArray());
        return digits.Length >= 4 ? digits[^4..] : null;
    }

    private async Task<bool> AmountsMatchAsync(PagoMovilCharge charge, PagoMovilPayment payment, bool force)
    {
        var tolerance = await _settings.GetDecimalAsync(SettingsKeys.PagoMovilToleranceVes, 0.01m);
        if (force) tolerance = Math.Max(tolerance, 0.01m);
        return Math.Abs(charge.AmountVes - payment.AmountVes) <= Math.Max(0m, tolerance);
    }

    private static void Attach(PagoMovilCharge charge, PagoMovilPayment payment, int? userId)
    {
        charge.Status = PagoMovilChargeStatus.Verified;
        charge.VerifiedUtc = DateTime.UtcNow;
        charge.VerifiedByUserId = userId is > 0 ? userId : null;
        charge.Reference = payment.Reference;
        charge.PayerPhone ??= payment.PayerPhone;
        charge.PayerBank ??= payment.PayerBank;

        payment.ChargeId = charge.Id;
        payment.Charge = charge;
        payment.Status = PagoMovilPaymentStatus.Matched;
        payment.PaidUtc ??= DateTime.UtcNow;
    }

    private async Task ExpireOverdueAsync()
    {
        var now = DateTime.UtcNow;
        var expired = await _db.PagoMovilCharges
            .Where(c => c.Status == PagoMovilChargeStatus.Pending && c.ExpiresUtc < now)
            .ToListAsync();
        if (expired.Count == 0) return;

        foreach (var charge in expired)
            charge.Status = PagoMovilChargeStatus.Expired;
        await _db.SaveChangesAsync();
    }

    // ---- utilidades ----

    private async Task<List<PagoMovilChargeDto>> MapChargesAsync(List<PagoMovilCharge> charges)
    {
        if (charges.Count == 0) return new List<PagoMovilChargeDto>();

        var ids = charges.Select(c => c.Id).ToList();
        var payments = await _db.PagoMovilPayments.AsNoTracking()
            .Where(p => p.ChargeId != null && ids.Contains(p.ChargeId.Value))
            .OrderByDescending(p => p.ReceivedUtc)
            .ToListAsync();
        var byCharge = payments
            .GroupBy(p => p.ChargeId!.Value)
            .ToDictionary(g => g.Key, g => g.First());

        var userIds = charges
            .Where(c => c.VerifiedByUserId is not null)
            .Select(c => c.VerifiedByUserId!.Value)
            .Distinct()
            .ToList();
        var users = userIds.Count == 0
            ? new Dictionary<int, string>()
            : await _db.Users.AsNoTracking()
                .Where(u => userIds.Contains(u.Id))
                .ToDictionaryAsync(u => u.Id, u => u.FullName);

        return charges.Select(c =>
        {
            byCharge.TryGetValue(c.Id, out var payment);
            string? verifiedBy = null;
            if (c.VerifiedByUserId is int uid && users.TryGetValue(uid, out var name))
                verifiedBy = name;
            return ToDto(c, payment, verifiedBy);
        }).ToList();
    }

    private static PagoMovilChargeDto ToDto(PagoMovilCharge c, PagoMovilPayment? payment, string? verifiedBy)
        => new(c.Id, c.Number, c.AmountVes, c.AmountUsd, c.ExchangeRate, c.Reference,
            c.PayerPhone, c.PayerBank, c.Notes, c.Status, c.Source, c.SaleId,
            c.CreatedUtc, c.ExpiresUtc, c.VerifiedUtc, verifiedBy,
            payment?.Id, payment?.Reference,
            c.Status == PagoMovilChargeStatus.Expired ||
            (c.Status == PagoMovilChargeStatus.Pending && c.ExpiresUtc < DateTime.UtcNow));

    private static PagoMovilPaymentDto ToDto(PagoMovilPayment p)
        => new(p.Id, p.Reference, p.AmountVes, p.AmountUsd, p.ExchangeRate,
            p.PayerPhone, p.PayerBank, p.PaidUtc, p.ReceivedUtc, p.Source, p.Status,
            p.ChargeId, p.Charge?.Number, p.Sender, p.RawMessage);

    private static string? Clean(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var trimmed = value.Trim();
        return trimmed.Length <= max ? trimmed : trimmed[..max];
    }

    private static string? CleanPhone(string? value)
    {
        var clean = Clean(value, 30);
        if (clean is null) return null;
        var digits = new string(clean.Where(char.IsDigit).ToArray());
        if (digits.Length == 12 && digits.StartsWith("58", StringComparison.Ordinal))
            digits = "0" + digits[2..];
        if (digits.Length == 10 && digits[0] == '4') digits = "0" + digits;
        return digits.Length == 0 ? null : digits;
    }

    private static string? NormalizeReference(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var builder = new StringBuilder(value.Length);
        foreach (var c in value.Trim().ToUpperInvariant())
        {
            if (char.IsLetterOrDigit(c)) builder.Append(c);
        }
        return builder.Length == 0 ? null : builder.ToString();
    }

    private static string AppendNote(string? current, string note)
    {
        if (string.IsNullOrWhiteSpace(current)) return note;
        var merged = $"{current.Trim()}\n{note}";
        return merged.Length <= 1000 ? merged : merged[^1000..];
    }

    private static string NewToken()
        => Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();

    private static string GetPublicBase()
    {
        var raw = Environment.GetEnvironmentVariable("CYBERMANAGER_PUBLIC_URL");
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        return raw.Trim().TrimEnd('/');
    }

    private static IReadOnlyList<string> BuildLocalUrls(HttpContext? http)
    {
        var urls = new List<string>();
        var port = ResolvePort(http);

        foreach (var ip in GetLocalIpv4Addresses())
            urls.Add($"http://{ip}:{port}");

        var host = http?.Request.Host.Host;
        if (!string.IsNullOrWhiteSpace(host) &&
            !host.Equals("localhost", StringComparison.OrdinalIgnoreCase) &&
            !host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase))
        {
            urls.Insert(0, $"http://{host}:{port}");
        }

        return urls
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static int ResolvePort(HttpContext? http)
    {
        var requestPort = http?.Request.Host.Port;
        if (requestPort is > 0) return requestPort.Value;

        var env = Environment.GetEnvironmentVariable("ASPNETCORE_URLS")
                  ?? Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS");
        if (!string.IsNullOrWhiteSpace(env))
        {
            foreach (var part in env.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (Uri.TryCreate(part, UriKind.Absolute, out var uri) && uri.Port > 0)
                    return uri.Port;
                if (int.TryParse(part, out var p) && p > 0) return p;
            }
        }

        var configured = Environment.GetEnvironmentVariable("CYBERMANAGER_PORT");
        if (int.TryParse(configured, out var cfg) && cfg > 0) return cfg;
        return 5080;
    }

    private static IEnumerable<string> GetLocalIpv4Addresses()
    {
        var results = new List<(string Ip, int Score)>();
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (ni.OperationalStatus != OperationalStatus.Up) continue;
            if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

            var name = ni.Name ?? string.Empty;
            var desc = ni.Description ?? string.Empty;
            if (name.Contains("vEthernet", StringComparison.OrdinalIgnoreCase) ||
                desc.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase) ||
                desc.Contains("Virtual", StringComparison.OrdinalIgnoreCase) ||
                desc.Contains("Docker", StringComparison.OrdinalIgnoreCase))
                continue;

            IPInterfaceProperties props;
            try { props = ni.GetIPProperties(); }
            catch { continue; }

            foreach (var addr in props.UnicastAddresses)
            {
                if (addr.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                var ip = addr.Address.ToString();
                if (ip.StartsWith("169.254.", StringComparison.Ordinal)) continue;
                if (IPAddress.IsLoopback(addr.Address)) continue;

                var score = 0;
                if (props.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork &&
                                                    !g.Address.Equals(IPAddress.Any)))
                    score += 10;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) score += 5;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet) score += 4;
                results.Add((ip, score));
            }
        }

        return results
            .OrderByDescending(r => r.Score)
            .ThenBy(r => r.Ip, StringComparer.Ordinal)
            .Select(r => r.Ip)
            .Distinct(StringComparer.Ordinal);
    }

    private static string BuildPairingPayload(string token, IReadOnlyList<string> localUrls, string publicBase)
    {
        var payload = new Dictionary<string, object?>
        {
            ["type"] = "cybermanager-pagomovil",
            ["version"] = 1,
            ["token"] = token,
            ["ingestPath"] = "/api/pagos-movil/ingest",
            ["localUrls"] = localUrls,
            ["publicBaseUrl"] = string.IsNullOrWhiteSpace(publicBase) ? null : publicBase
        };
        return JsonSerializer.Serialize(payload);
    }

    private static string StatusText(PagoMovilChargeStatus status) => status switch
    {
        PagoMovilChargeStatus.Pending => "pendiente",
        PagoMovilChargeStatus.Verified => "verificado",
        PagoMovilChargeStatus.Rejected => "rechazado",
        PagoMovilChargeStatus.Expired => "vencido",
        _ => status.ToString()
    };
}
