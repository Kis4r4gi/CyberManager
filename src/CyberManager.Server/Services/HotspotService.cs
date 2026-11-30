using System.Security.Cryptography;
using CyberManager.Server.Data;
using CyberManager.Server.Security;
using CyberManager.Server.Services;
using CyberManager.Shared;
using CyberManager.Shared.Domain;
using CyberManager.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace CyberManager.Server.Services;

/// <summary>
/// Hotspot Wi-Fi moderno: perfiles y vouchers en la base del servidor y portal
/// cautivo. El proveedor de red se abstrae para poder conectar RADIUS (NPS,
/// FreeRADIUS, MikroTik, UniFi) sin drivers de kernel.
/// </summary>
public class HotspotService
{
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    private readonly AppDbContext _db;
    private readonly SettingsService _settings;
    private readonly RealtimeService _realtime;

    public HotspotService(AppDbContext db, SettingsService settings, RealtimeService realtime)
    {
        _db = db;
        _settings = settings;
        _realtime = realtime;
    }

    private async Task RequireEnabledAsync()
    {
        if (!await _settings.GetBoolAsync(SettingsKeys.HotspotEnabled, false))
            throw new AppException("El hotspot no está habilitado.", 403);
    }

    // ---- perfiles ----

    public async Task<List<HotspotProfileDto>> ProfilesAsync(bool includeInactive = true)
    {
        var q = _db.HotspotProfiles.AsNoTracking().AsQueryable();
        if (!includeInactive) q = q.Where(p => p.Active);
        return await q.OrderBy(p => p.Name).Select(p => new HotspotProfileDto(
            p.Id, p.Name, p.Minutes, p.SpeedLimitKbps, p.Active, p.CreatedUtc)).ToListAsync();
    }

    public async Task<HotspotProfileDto> SaveProfileAsync(int? id, SaveHotspotProfileRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Name)) throw new AppException("El nombre es obligatorio.");
        if (req.Minutes <= 0) throw new AppException("Los minutos deben ser mayores que cero.");
        if (await _db.HotspotProfiles.AnyAsync(p => p.Name.ToLower() == req.Name.Trim().ToLower()
                                                    && p.Id != id))
            throw new AppException("Ya existe un perfil con ese nombre.", 409);

        var profile = id is int pid
            ? await _db.HotspotProfiles.FirstOrDefaultAsync(p => p.Id == pid)
              ?? throw AppException.NotFound("Perfil Wi-Fi")
            : new HotspotProfile { CreatedUtc = DateTime.UtcNow };

        profile.Name = req.Name.Trim();
        profile.Minutes = req.Minutes;
        profile.SpeedLimitKbps = req.SpeedLimitKbps is int speed && speed > 0 ? speed : null;
        profile.Active = req.Active;
        if (id is null) _db.HotspotProfiles.Add(profile);
        await _db.SaveChangesAsync();

        return new HotspotProfileDto(profile.Id, profile.Name, profile.Minutes,
            profile.SpeedLimitKbps, profile.Active, profile.CreatedUtc);
    }

    // ---- vouchers ----

    public async Task<List<string>> GenerateVouchersAsync(GenerateHotspotVouchersRequest req)
    {
        await RequireEnabledAsync();
        var profile = await _db.HotspotProfiles.FirstOrDefaultAsync(p => p.Id == req.ProfileId && p.Active)
                      ?? throw AppException.NotFound("Perfil Wi-Fi");
        if (req.ProductId is int pid && !await _db.Products.AnyAsync(p => p.Id == pid))
            throw AppException.NotFound("Producto");
        var count = Math.Clamp(req.Count, 1, 500);
        var prefix = string.IsNullOrWhiteSpace(req.LabelPrefix) ? "WIFI" : req.LabelPrefix.Trim();
        var expires = req.ValidityDays is int days && days > 0
            ? DateTime.UtcNow.AddDays(days)
            : (DateTime?)null;

        var codes = new List<string>();
        for (var i = 0; i < count; i++)
        {
            var code = GenerateCode();
            var normalized = Normalize(code);
            var (hash, salt) = PasswordHasher.Create(normalized);
            _db.HotspotVouchers.Add(new HotspotVoucher
            {
                Label = $"{prefix}-{i + 1:D3}",
                CodeHash = hash,
                CodeSalt = salt,
                Last4 = normalized[^4..],
                ProfileId = profile.Id,
                ProductId = req.ProductId,
                Status = PinCardStatus.Available,
                ExpiresUtc = expires,
                CreatedUtc = DateTime.UtcNow
            });
            codes.Add(code);
        }
        await _db.SaveChangesAsync();
        await _realtime.BroadcastEventAsync("HotspotVouchersGenerated", $"{count} voucher(s) Wi-Fi generado(s)");
        return codes;
    }

    public async Task<List<HotspotVoucherDto>> VouchersAsync(PinCardStatus? status = null, int take = 200)
    {
        take = Math.Clamp(take, 1, 1000);
        var q = _db.HotspotVouchers.AsNoTracking().Include(v => v.Profile).AsQueryable();
        if (status is PinCardStatus s) q = q.Where(v => v.Status == s);
        var rows = await q.OrderByDescending(v => v.Id).Take(take).ToListAsync();
        return rows.Select(v => new HotspotVoucherDto(v.Id, v.Label, v.Last4, v.ProfileId,
            v.Profile?.Name ?? string.Empty, v.ProductId, v.Status, v.CustomerId,
            v.ExpiresUtc, v.ActivatedUtc, v.CreatedUtc)).ToList();
    }

    // ---- sesiones del portal ----

    public async Task<HotspotLoginResultDto> LoginAsync(HotspotLoginRequest req)
    {
        await RequireEnabledAsync();
        await ExpireDueAsync();
        var normalized = Normalize(req.Code);
        if (normalized.Length < 6) throw new AppException("El código Wi-Fi no es válido.");

        var mac = string.IsNullOrWhiteSpace(req.MacAddress)
            ? string.Empty
            : NormalizeMac(req.MacAddress);
        if (mac.Length > 0 && await _db.HotspotSessions.AnyAsync(s =>
                s.Status == HotspotSessionStatus.Active && s.MacAddress == mac))
            throw new AppException("Esta MAC ya tiene una sesión Wi-Fi activa.", 409);

        var candidates = await _db.HotspotVouchers.Include(v => v.Profile)
            .Where(v => v.Status == PinCardStatus.Available && v.Profile!.Active).ToListAsync();
        var voucher = candidates.FirstOrDefault(v =>
            string.Equals(v.Last4, normalized[^4..], StringComparison.Ordinal)
            && PasswordHasher.Verify(normalized, v.CodeHash, v.CodeSalt));

        if (voucher is null) throw new AppException("El código Wi-Fi no es válido o ya fue usado.", 404);
        if (voucher.ExpiresUtc is DateTime expires && expires < DateTime.UtcNow)
            throw new AppException("El voucher Wi-Fi está vencido.");

        var now = DateTime.UtcNow;
        var ends = now.AddMinutes(voucher.Profile!.Minutes);
        var session = new HotspotSession
        {
            VoucherId = voucher.Id,
            CustomerId = voucher.CustomerId,
            MacAddress = mac,
            IpAddress = req.IpAddress,
            StartedUtc = now,
            EndsUtc = ends,
            Status = HotspotSessionStatus.Active
        };
        voucher.Status = PinCardStatus.Activated;
        voucher.ActivatedUtc = now;
        _db.HotspotSessions.Add(session);
        await _db.SaveChangesAsync();

        await _realtime.BroadcastEventAsync("HotspotSessionStarted",
            $"Wi-Fi iniciado con {voucher.Label} por {ends - now} min", session.Id);
        return new HotspotLoginResultDto(session.Id, voucher.Profile.Minutes, voucher.Profile.Name, ends);
    }

    public async Task EndAsync(int sessionId, HotspotSessionStatus status = HotspotSessionStatus.Ended)
    {
        var session = await _db.HotspotSessions.FirstOrDefaultAsync(s => s.Id == sessionId)
                      ?? throw AppException.NotFound("Sesión Wi-Fi");
        if (session.Status != HotspotSessionStatus.Active) return;
        session.Status = status;
        session.EndedUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        await _realtime.BroadcastEventAsync("HotspotSessionEnded",
            $"Sesión Wi-Fi {session.Id} finalizada", session.Id);
    }

    public async Task EndByMacAsync(string mac)
    {
        var normalized = NormalizeMac(mac);
        if (normalized.Length == 0) return;
        var session = await _db.HotspotSessions
            .Where(s => s.Status == HotspotSessionStatus.Active && s.MacAddress == normalized)
            .OrderByDescending(s => s.Id).FirstOrDefaultAsync();
        if (session is not null) await EndAsync(session.Id);
    }

    public async Task<List<HotspotSessionDto>> SessionsAsync(bool activeOnly = false, int take = 200)
    {
        await ExpireDueAsync();
        take = Math.Clamp(take, 1, 1000);
        var q = _db.HotspotSessions.AsNoTracking().Include(s => s.Voucher).ThenInclude(v => v!.Profile)
            .Include(s => s.Customer).AsQueryable();
        if (activeOnly) q = q.Where(s => s.Status == HotspotSessionStatus.Active);
        var rows = await q.OrderByDescending(s => s.Id).Take(take).ToListAsync();
        return rows.Select(s => new HotspotSessionDto(s.Id, s.VoucherId,
            s.Voucher?.Label ?? string.Empty, s.CustomerId, s.Customer?.Name, s.MacAddress,
            s.IpAddress, s.StartedUtc, s.EndsUtc, s.EndedUtc, s.Status)).ToList();
    }

    public async Task ExpireDueAsync()
    {
        var now = DateTime.UtcNow;
        var due = await _db.HotspotSessions
            .Where(s => s.Status == HotspotSessionStatus.Active && s.EndsUtc <= now).ToListAsync();
        foreach (var s in due)
        {
            s.Status = HotspotSessionStatus.Expired;
            s.EndedUtc = now;
        }
        if (due.Count > 0) await _db.SaveChangesAsync();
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
        => new string((value ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();

    private static string NormalizeMac(string? value)
        => new string((value ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
}
