using System.Security.Cryptography;
using System.Text;
using CyberManager.Server.Data;
using CyberManager.Server.Security;
using CyberManager.Shared;
using CyberManager.Shared.Domain;
using CyberManager.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace CyberManager.Server.Services;

/// <summary>
/// Control de zona WiFi: zonas, perfiles, vouchers, portal cautivo, prueba gratuita
/// por dispositivo y sincronización con el controlador de red. Si la zona está en
/// modo solo sesión no se simula un bloqueo: se informa que el router no corta el
/// tráfico y se guarda el tiempo en la base.
/// </summary>
public class HotspotService
{
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    private readonly AppDbContext _db;
    private readonly SettingsService _settings;
    private readonly RealtimeService _realtime;
    private readonly HotspotProviderFactory _providers;
    private readonly PrepaidService _prepaid;
    private readonly SecretProtector _secrets;

    public HotspotService(AppDbContext db, SettingsService settings, RealtimeService realtime,
        HotspotProviderFactory providers, PrepaidService prepaid, SecretProtector secrets)
    {
        _db = db;
        _settings = settings;
        _realtime = realtime;
        _providers = providers;
        _prepaid = prepaid;
        _secrets = secrets;
    }

    private async Task RequireEnabledAsync()
    {
        if (!await _settings.GetBoolAsync(SettingsKeys.HotspotEnabled, false))
            throw new AppException("El módulo de zona WiFi no está habilitado.", 403);
    }

    // ===================== zonas =====================

    public async Task<List<HotspotZoneDto>> ZonesAsync()
    {
        var zones = await _db.HotspotZones.AsNoTracking().OrderBy(z => z.Name).ToListAsync();
        var active = await _db.HotspotSessions
            .Where(s => s.Status == HotspotSessionStatus.Active && s.ZoneId != null)
            .GroupBy(s => s.ZoneId!.Value)
            .Select(g => new { ZoneId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ZoneId, x => x.Count);
        var total = await _db.HotspotSessions
            .Where(s => s.ZoneId != null)
            .GroupBy(s => s.ZoneId!.Value)
            .Select(g => new { ZoneId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ZoneId, x => x.Count);
        var profileNames = await _db.HotspotProfiles.AsNoTracking()
            .ToDictionaryAsync(p => p.Id, p => p.Name);

        return zones.Select(z => ToZoneDto(z,
            active.GetValueOrDefault(z.Id), total.GetValueOrDefault(z.Id),
            z.DefaultProfileId is int pid ? profileNames.GetValueOrDefault(pid) : null)).ToList();
    }

    public async Task<HotspotZoneDto> SaveZoneAsync(int? id, SaveHotspotZoneRequest req)
    {
        var name = (req.Name ?? string.Empty).Trim();
        if (name.Length == 0) throw new AppException("El nombre de la zona es obligatorio.");
        if (await _db.HotspotZones.AnyAsync(z => z.Id != id && z.Name.ToLower() == name.ToLower()))
            throw new AppException("Ya existe una zona WiFi con ese nombre.", 409);

        if (req.FreeTrialEnabled && (req.FreeTrialMinutes < 10 || req.FreeTrialMinutes > 30))
            throw new AppException("La prueba gratuita debe durar entre 10 y 30 minutos.");
        if (req.AllowCustomerLogin && (req.CustomerSessionMinutes < 1 || req.CustomerSessionMinutes > 1440))
            throw new AppException("Los minutos para clientes registrados deben estar entre 1 y 1440.");
        if (req.SimultaneousSessions < 0) throw new AppException("Las sesiones simultáneas no pueden ser negativas.");
        if (req.MaxDevices < 0) throw new AppException("El máximo de equipos no puede ser negativo.");
        if (req.LogRetentionDays is < 1 or > 3650)
            throw new AppException("La retención del historial debe estar entre 1 y 3650 días.");
        if (req.ControllerPort is int port && (port < 1 || port > 65535))
            throw new AppException("El puerto del controlador debe estar entre 1 y 65535.");

        var hasSecret = !string.IsNullOrWhiteSpace(req.ControllerSecret);
        if (req.Provider == HotspotProviderKind.MikroTikRouterOs)
        {
            if (string.IsNullOrWhiteSpace(req.ControllerHost))
                throw new AppException("Indique la dirección del controlador MikroTik.");
            if (string.IsNullOrWhiteSpace(req.ControllerUsername))
                throw new AppException("Indique el usuario del controlador MikroTik.");
            if (!hasSecret && (id is null
                || !await _db.HotspotZones.AnyAsync(z => z.Id == id && z.ControllerSecretCipher != null)))
                throw new AppException("Indique la contraseña del controlador MikroTik.");
        }

        if (req.DefaultProfileId is int profileId)
        {
            var profile = await _db.HotspotProfiles.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == profileId)
                ?? throw AppException.NotFound("Perfil WiFi");
            if (profile.ZoneId is int zoneId && id is int currentId && zoneId != currentId)
                throw new AppException("El perfil predeterminado pertenece a otra zona.");
        }

        var zone = id is int zid
            ? await _db.HotspotZones.FirstOrDefaultAsync(z => z.Id == zid)
              ?? throw AppException.NotFound("Zona WiFi")
            : new HotspotZone { CreatedUtc = DateTime.UtcNow };

        var wasActive = zone.Active;
        zone.Name = name;
        zone.Description = TrimOrNull(req.Description);
        zone.Ssid = TrimOrNull(req.Ssid);
        zone.NetworkStart = TrimOrNull(req.NetworkStart);
        zone.NetworkEnd = TrimOrNull(req.NetworkEnd);
        zone.Gateway = TrimOrNull(req.Gateway);
        zone.DnsServers = TrimOrNull(req.DnsServers);
        zone.Provider = req.Provider;
        zone.ControllerHost = TrimOrNull(req.ControllerHost);
        zone.ControllerPort = req.ControllerPort;
        zone.ControllerUsername = TrimOrNull(req.ControllerUsername);
        if (hasSecret) zone.ControllerSecretCipher = ProtectSecret(req.ControllerSecret);
        zone.ControllerUseSsl = req.ControllerUseSsl;
        zone.ControllerAllowInvalidCert = req.ControllerAllowInvalidCert;
        zone.ControllerProfile = TrimOrNull(req.ControllerProfile);
        zone.PortalTitle = string.IsNullOrWhiteSpace(req.PortalTitle) ? "Wi-Fi" : req.PortalTitle.Trim();
        zone.PortalMessage = TrimOrNull(req.PortalMessage);
        zone.PortalLogoPath = TrimOrNull(req.PortalLogoPath);
        zone.PortalLanguage = string.IsNullOrWhiteSpace(req.PortalLanguage) ? "es" : req.PortalLanguage.Trim();
        zone.RequireTerms = req.RequireTerms;
        zone.TermsText = TrimOrNull(req.TermsText);
        zone.AllowVouchers = req.AllowVouchers;
        zone.AllowCustomerLogin = req.AllowCustomerLogin;
        zone.CustomerSessionMinutes = Math.Clamp(req.CustomerSessionMinutes, 1, 1440);
        zone.FreeTrialEnabled = req.FreeTrialEnabled;
        zone.FreeTrialMinutes = Math.Clamp(req.FreeTrialMinutes, 10, 30);
        zone.AllowPurchases = req.AllowPurchases;
        zone.ShowDataUsage = req.ShowDataUsage;
        zone.SimultaneousSessions = Math.Max(0, req.SimultaneousSessions);
        zone.MaxDevices = Math.Max(0, req.MaxDevices);
        zone.AutoRestartHours = Math.Clamp(req.AutoRestartHours, 0, 720);
        zone.LogRetentionDays = Math.Clamp(req.LogRetentionDays, 1, 3650);
        zone.AllowedPorts = TrimOrNull(req.AllowedPorts);
        zone.WalledGarden = TrimOrNull(req.WalledGarden);
        zone.BlockedMacs = TrimOrNull(req.BlockedMacs);
        zone.DefaultProfileId = req.DefaultProfileId;
        zone.Active = req.Active;
        zone.UpdatedUtc = DateTime.UtcNow;

        if (id is null) _db.HotspotZones.Add(zone);
        await _db.SaveChangesAsync();

        if (wasActive && !zone.Active)
            await CloseZoneSessionsAsync(zone, HotspotEndReason.ZoneDisabled,
                "La zona WiFi se desactivó.");

        var active = await _db.HotspotSessions.CountAsync(s =>
            s.ZoneId == zone.Id && s.Status == HotspotSessionStatus.Active);
        var total = await _db.HotspotSessions.CountAsync(s => s.ZoneId == zone.Id);
        var profileName = zone.DefaultProfileId is int pid2
            ? await _db.HotspotProfiles.Where(p => p.Id == pid2).Select(p => p.Name).FirstOrDefaultAsync()
            : null;
        return ToZoneDto(zone, active, total, profileName);
    }

    public async Task<HotspotZoneDto> SetZoneActiveAsync(int id, bool active)
    {
        var zone = await _db.HotspotZones.FirstOrDefaultAsync(z => z.Id == id)
                   ?? throw AppException.NotFound("Zona WiFi");
        zone.Active = active;
        zone.UpdatedUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        if (!active)
            await CloseZoneSessionsAsync(zone, HotspotEndReason.ZoneDisabled,
                "La zona WiFi se desactivó.");

        var activeCount = await _db.HotspotSessions.CountAsync(s =>
            s.ZoneId == zone.Id && s.Status == HotspotSessionStatus.Active);
        var total = await _db.HotspotSessions.CountAsync(s => s.ZoneId == zone.Id);
        var profileName = zone.DefaultProfileId is int pid
            ? await _db.HotspotProfiles.Where(p => p.Id == pid).Select(p => p.Name).FirstOrDefaultAsync()
            : null;
        return ToZoneDto(zone, activeCount, total, profileName);
    }

    /// <summary>
    /// Activa o desactiva la prueba gratuita de una zona sin pasar por el editor
    /// completo. Cada dispositivo puede usarla una sola vez por zona.
    /// </summary>
    public async Task<HotspotZoneDto> SetFreeTrialAsync(int id, bool enabled, int minutes)
    {
        if (enabled && (minutes < 10 || minutes > 30))
            throw new AppException("La prueba gratuita debe durar entre 10 y 30 minutos.");

        var zone = await _db.HotspotZones.FirstOrDefaultAsync(z => z.Id == id)
                   ?? throw AppException.NotFound("Zona WiFi");

        zone.FreeTrialEnabled = enabled;
        zone.FreeTrialMinutes = Math.Clamp(minutes, 10, 30);
        zone.UpdatedUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        var activeCount = await _db.HotspotSessions.CountAsync(s =>
            s.ZoneId == zone.Id && s.Status == HotspotSessionStatus.Active);
        var total = await _db.HotspotSessions.CountAsync(s => s.ZoneId == zone.Id);
        var profileName = zone.DefaultProfileId is int pid
            ? await _db.HotspotProfiles.Where(p => p.Id == pid).Select(p => p.Name).FirstOrDefaultAsync()
            : null;
        return ToZoneDto(zone, activeCount, total, profileName);
    }

    public async Task DeleteZoneAsync(int id)
    {
        var zone = await _db.HotspotZones.FirstOrDefaultAsync(z => z.Id == id)
                   ?? throw AppException.NotFound("Zona WiFi");
        if (await _db.HotspotSessions.AnyAsync(s => s.ZoneId == id))
            throw new AppException("La zona tiene historial de sesiones. Desactívela en lugar de eliminarla.", 409);
        if (await _db.HotspotVouchers.AnyAsync(v => v.ZoneId == id))
            throw new AppException("La zona tiene vouchers emitidos. Desactívela en lugar de eliminarla.", 409);

        await _db.HotspotProfiles.Where(p => p.ZoneId == id)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.ZoneId, (int?)null));
        await _db.HotspotFreeTrials.Where(t => t.ZoneId == id).ExecuteDeleteAsync();
        _db.HotspotZones.Remove(zone);
        await _db.SaveChangesAsync();
    }

    public async Task<HotspotZoneTestResultDto> TestZoneAsync(int id)
    {
        var zone = await _db.HotspotZones.AsNoTracking().FirstOrDefaultAsync(z => z.Id == id)
                   ?? throw AppException.NotFound("Zona WiFi");
        var provider = _providers.Create(zone);
        var result = await provider.TestAsync(zone, CancellationToken.None);
        return new HotspotZoneTestResultDto(result.Success, result.Message, result.LatencyMs);
    }

    public async Task<HotspotOverviewDto> OverviewAsync()
    {
        var enabled = await _settings.GetBoolAsync(SettingsKeys.HotspotEnabled, false);
        return new HotspotOverviewDto(
            enabled,
            await _db.HotspotZones.CountAsync(),
            await _db.HotspotZones.CountAsync(z => z.Active),
            await _db.HotspotSessions.CountAsync(s => s.Status == HotspotSessionStatus.Active),
            await _db.HotspotVouchers.CountAsync(v => v.Status == PinCardStatus.Available),
            await _db.HotspotSessions.SumAsync(s => (long?)s.BytesIn) ?? 0,
            await _db.HotspotSessions.SumAsync(s => (long?)s.BytesOut) ?? 0);
    }

    // ===================== perfiles =====================

    public async Task<List<HotspotProfileDto>> ProfilesAsync(bool includeInactive = true,
        int? zoneId = null)
    {
        var q = _db.HotspotProfiles.AsNoTracking().AsQueryable();
        if (!includeInactive) q = q.Where(p => p.Active);
        if (zoneId is int id) q = q.Where(p => p.ZoneId == null || p.ZoneId == id);
        return await q.OrderBy(p => p.Name).Select(p => new HotspotProfileDto(
            p.Id, p.Name, p.Minutes, p.SpeedLimitKbps, p.Active, p.CreatedUtc,
            p.ZoneId, p.Description)).ToListAsync();
    }

    public async Task<HotspotProfileDto> SaveProfileAsync(int? id, SaveHotspotProfileRequest req)
    {
        if (string.IsNullOrWhiteSpace(req.Name)) throw new AppException("El nombre es obligatorio.");
        if (req.Minutes <= 0) throw new AppException("Los minutos deben ser mayores que cero.");
        if (req.ZoneId is int zoneId && !await _db.HotspotZones.AnyAsync(z => z.Id == zoneId))
            throw AppException.NotFound("Zona WiFi");
        if (await _db.HotspotProfiles.AnyAsync(p => p.Name.ToLower() == req.Name.Trim().ToLower()
                                                    && p.Id != id))
            throw new AppException("Ya existe un perfil con ese nombre.", 409);

        var profile = id is int pid
            ? await _db.HotspotProfiles.FirstOrDefaultAsync(p => p.Id == pid)
              ?? throw AppException.NotFound("Perfil WiFi")
            : new HotspotProfile { CreatedUtc = DateTime.UtcNow };

        profile.Name = req.Name.Trim();
        profile.Description = TrimOrNull(req.Description);
        profile.Minutes = req.Minutes;
        profile.SpeedLimitKbps = req.SpeedLimitKbps is int speed && speed > 0 ? speed : null;
        profile.ZoneId = req.ZoneId;
        profile.Active = req.Active;
        if (id is null) _db.HotspotProfiles.Add(profile);
        await _db.SaveChangesAsync();

        return new HotspotProfileDto(profile.Id, profile.Name, profile.Minutes,
            profile.SpeedLimitKbps, profile.Active, profile.CreatedUtc,
            profile.ZoneId, profile.Description);
    }

    // ===================== vouchers =====================

    public async Task<List<string>> GenerateVouchersAsync(GenerateHotspotVouchersRequest req)
    {
        await RequireEnabledAsync();
        var profile = await _db.HotspotProfiles.FirstOrDefaultAsync(p => p.Id == req.ProfileId && p.Active)
                      ?? throw AppException.NotFound("Perfil WiFi");
        if (req.ProductId is int pid && !await _db.Products.AnyAsync(p => p.Id == pid))
            throw AppException.NotFound("Producto");

        var zone = await ResolveZoneForVoucherAsync(req.ZoneId, profile);
        if (req.ZoneId is int requestedZone && zone.Id != requestedZone)
            throw new AppException("El perfil pertenece a otra zona WiFi.");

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
                ZoneId = zone.Id,
                ProductId = req.ProductId,
                Status = PinCardStatus.Available,
                ExpiresUtc = expires,
                CreatedUtc = DateTime.UtcNow
            });
            codes.Add(code);
        }
        await _db.SaveChangesAsync();
        await _realtime.BroadcastEventAsync("HotspotVouchersGenerated",
            $"{count} voucher(s) WiFi generado(s)");
        return codes;
    }

    public async Task<List<HotspotVoucherDto>> VouchersAsync(PinCardStatus? status = null,
        int take = 200, int? zoneId = null)
    {
        take = Math.Clamp(take, 1, 1000);
        var q = _db.HotspotVouchers.AsNoTracking().Include(v => v.Profile).AsQueryable();
        if (status is PinCardStatus s) q = q.Where(v => v.Status == s);
        if (zoneId is int zid) q = q.Where(v => v.ZoneId == zid);
        var rows = await q.OrderByDescending(v => v.Id).Take(take).ToListAsync();
        var zones = await _db.HotspotZones.AsNoTracking()
            .ToDictionaryAsync(z => z.Id, z => z.Name);
        return rows.Select(v => new HotspotVoucherDto(v.Id, v.Label, v.Last4, v.ProfileId,
            v.Profile?.Name ?? string.Empty, v.ProductId, v.Status, v.CustomerId,
            v.ExpiresUtc, v.ActivatedUtc, v.CreatedUtc, v.ZoneId,
            v.ZoneId is int id ? zones.GetValueOrDefault(id) : null)).ToList();
    }

    // ===================== portal y sesiones =====================

    public async Task<HotspotPublicConfigDto> PublicConfigAsync(int? zoneId)
    {
        var zones = await _db.HotspotZones.AsNoTracking()
            .Where(z => z.Active).OrderBy(z => z.Name).ToListAsync();
        var allZones = zones.Select(z => new HotspotPublicZoneDto(z.Id, z.Name, z.Ssid)).ToList();

        if (!await _settings.GetBoolAsync(SettingsKeys.HotspotEnabled, false))
            return new HotspotPublicConfigDto(false, null, string.Empty, null, "WiFi desactivado",
                "El módulo de zona WiFi está desactivado. Consulte en caja.", null, "es",
                false, null, false, false, false, 0, false,
                new List<HotspotPublicProfileDto>(), allZones);

        var zone = zoneId is int id
            ? zones.FirstOrDefault(z => z.Id == id)
            : zones.FirstOrDefault();
        if (zone is null)
            return new HotspotPublicConfigDto(false, null, string.Empty, null, "Sin zona WiFi",
                "No hay una zona WiFi activa configurada.", null, "es",
                false, null, false, false, false, 0, false,
                new List<HotspotPublicProfileDto>(), allZones);

        var profiles = await _db.HotspotProfiles.AsNoTracking()
            .Where(p => p.Active && (p.ZoneId == null || p.ZoneId == zone.Id))
            .OrderBy(p => p.Minutes)
            .Select(p => new HotspotPublicProfileDto(p.Id, p.Name, p.Minutes, p.SpeedLimitKbps))
            .ToListAsync();

        return new HotspotPublicConfigDto(true, zone.Id, zone.Name, zone.Ssid,
            zone.PortalTitle, zone.PortalMessage, zone.PortalLogoPath, zone.PortalLanguage,
            zone.RequireTerms, zone.TermsText, zone.AllowVouchers, zone.AllowCustomerLogin,
            zone.FreeTrialEnabled, zone.FreeTrialMinutes, zone.ShowDataUsage, profiles, allZones);
    }

    public async Task<HotspotLoginResultDto> LoginAsync(HotspotLoginRequest req,
        string? ipAddress, string? userAgent, CancellationToken ct = default)
    {
        await RequireEnabledAsync();
        await ExpireDueAsync(ct);
        var normalized = Normalize(req.Code);
        if (normalized.Length < 6) throw new AppException("El código WiFi no es válido.");

        var mac = NormalizeMac(req.MacAddress);
        var last4 = normalized[^4..];
        var candidates = await _db.HotspotVouchers.Include(v => v.Profile)
            .Where(v => v.Status == PinCardStatus.Available && v.Last4 == last4)
            .ToListAsync(ct);
        var voucher = candidates.FirstOrDefault(v =>
            v.Profile is { Active: true }
            && PasswordHasher.Verify(normalized, v.CodeHash, v.CodeSalt));
        if (voucher is null)
            throw new AppException("El código WiFi no es válido o ya fue usado.", 404);
        if (voucher.ExpiresUtc is DateTime expires && expires < DateTime.UtcNow)
            throw new AppException("El voucher WiFi está vencido.");

        var zone = await ResolveZoneForVoucherAsync(req.ZoneId, voucher.Profile!, voucher.ZoneId);
        if (req.ZoneId is int requested && voucher.ZoneId is int voucherZone && voucherZone != requested)
            throw new AppException("El voucher pertenece a otra zona WiFi.");
        EnsureTerms(zone, req.AcceptTerms);
        EnsureNotBlocked(zone, mac);

        var deviceKey = BuildDeviceKey(mac, ipAddress, userAgent);
        await EnsureNoActiveDeviceAsync(zone.Id, deviceKey, ct);
        await EnsureZoneCapacityAsync(zone.Id, ct);

        if (voucher.Profile!.ZoneId is int profileZone && profileZone != zone.Id)
            throw new AppException("El perfil del voucher pertenece a otra zona WiFi.");

        return await StartSessionAsync(zone, voucher.Profile, voucher.Profile.Minutes, voucher,
            voucher.CustomerId, mac, ipAddress, userAgent, deviceKey, false,
            GenerateProviderPassword(), ct);
    }

    public async Task<HotspotLoginResultDto> CustomerLoginAsync(HotspotCustomerLoginRequest req,
        string? ipAddress, string? userAgent, CancellationToken ct = default)
    {
        await RequireEnabledAsync();
        await ExpireDueAsync(ct);
        var customer = await _prepaid.AuthenticateAsync(req.Username, req.Password);
        var zone = await ResolveZoneAsync(req.ZoneId, true);
        if (!zone.AllowCustomerLogin)
            throw new AppException("El acceso con cuenta de cliente no está habilitado en esta zona.", 403);
        EnsureTerms(zone, req.AcceptTerms);

        var mac = NormalizeMac(req.MacAddress);
        EnsureNotBlocked(zone, mac);
        var deviceKey = BuildDeviceKey(mac, ipAddress, userAgent);
        await EnsureNoActiveDeviceAsync(zone.Id, deviceKey, ct);
        await EnsureZoneCapacityAsync(zone.Id, ct);
        await EnsureCustomerDeviceLimitAsync(zone, customer.Id, deviceKey, ct);

        var profile = await ResolveProfileAsync(zone, null);
        var minutes = Math.Clamp(zone.CustomerSessionMinutes, 1, 1440);
        var voucher = CreateInternalVoucher(zone, profile, customer.Id, $"CLIENTE-{customer.Id:D4}");
        return await StartSessionAsync(zone, profile, minutes, voucher, customer.Id,
            mac, ipAddress, userAgent, deviceKey, false, GenerateProviderPassword(), ct);
    }

    public async Task<HotspotLoginResultDto> FreeTrialAsync(HotspotFreeTrialRequest req,
        string? ipAddress, string? userAgent, CancellationToken ct = default)
    {
        await RequireEnabledAsync();
        await ExpireDueAsync(ct);
        var zone = await ResolveZoneAsync(req.ZoneId, true);
        if (!zone.FreeTrialEnabled)
            throw new AppException("La prueba gratuita no está habilitada en esta zona.", 403);
        EnsureTerms(zone, req.AcceptTerms);

        var mac = NormalizeMac(req.MacAddress);
        EnsureNotBlocked(zone, mac);
        var deviceKey = BuildDeviceKey(mac, ipAddress, userAgent);
        if (await _db.HotspotFreeTrials.AnyAsync(t => t.ZoneId == zone.Id && t.DeviceKey == deviceKey, ct))
            throw new AppException("Este dispositivo ya usó la prueba gratuita en esta zona.", 409);
        await EnsureNoActiveDeviceAsync(zone.Id, deviceKey, ct);
        await EnsureZoneCapacityAsync(zone.Id, ct);

        var profile = await ResolveProfileAsync(zone, null);
        var minutes = Math.Clamp(zone.FreeTrialMinutes, 10, 30);
        var voucher = CreateInternalVoucher(zone, profile, null,
            $"PRUEBA-{Guid.NewGuid():N}"[..13]);
        var result = await StartSessionAsync(zone, profile, minutes, voucher, null,
            mac, ipAddress, userAgent, deviceKey, true, GenerateProviderPassword(), ct);

        _db.HotspotFreeTrials.Add(new HotspotFreeTrial
        {
            ZoneId = zone.Id,
            DeviceKey = deviceKey,
            MacAddress = mac.Length > 0 ? mac : null,
            IpAddress = TrimOrNull(ipAddress),
            SessionId = result.SessionId,
            StartedUtc = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();
        return result;
    }

    public async Task<HotspotSessionStatusDto> SessionStatusAsync(int sessionId,
        CancellationToken ct = default)
    {
        var session = await _db.HotspotSessions.AsNoTracking()
            .Include(s => s.Voucher).ThenInclude(v => v!.Profile)
            .FirstOrDefaultAsync(s => s.Id == sessionId, ct)
            ?? throw AppException.NotFound("Sesión WiFi");

        if (session.Status == HotspotSessionStatus.Active && session.EndsUtc <= DateTime.UtcNow)
        {
            await EndAsync(session.Id, HotspotSessionStatus.Expired,
                HotspotEndReason.Expired, ct);
            session = await _db.HotspotSessions.AsNoTracking()
                .Include(s => s.Voucher).ThenInclude(v => v!.Profile)
                .FirstAsync(s => s.Id == sessionId, ct);
        }

        var zone = session.ZoneId is int zoneId
            ? await _db.HotspotZones.AsNoTracking().FirstOrDefaultAsync(z => z.Id == zoneId, ct)
            : null;
        var remaining = session.Status == HotspotSessionStatus.Active
            ? Math.Max(0, (int)Math.Ceiling((session.EndsUtc - DateTime.UtcNow).TotalSeconds))
            : 0;

        return new HotspotSessionStatusDto(session.Id, session.Status, session.StartedUtc,
            session.EndsUtc, session.EndedUtc, remaining, zone?.Name,
            session.Voucher?.Profile?.Name, zone?.ShowDataUsage ?? true,
            session.BytesIn, session.BytesOut, session.IsFreeTrial);
    }

    public async Task EndAsync(int sessionId,
        HotspotSessionStatus status = HotspotSessionStatus.Ended,
        HotspotEndReason reason = HotspotEndReason.AdminEnded,
        CancellationToken ct = default)
    {
        var session = await _db.HotspotSessions.FirstOrDefaultAsync(s => s.Id == sessionId, ct)
                      ?? throw AppException.NotFound("Sesión WiFi");
        await EndInternalAsync(session, status, reason, ct);
    }

    public async Task EndByMacAsync(string mac, CancellationToken ct = default)
    {
        var normalized = NormalizeMac(mac);
        if (normalized.Length == 0) return;
        var session = await _db.HotspotSessions
            .Where(s => s.Status == HotspotSessionStatus.Active && s.MacAddress == normalized)
            .OrderByDescending(s => s.Id).FirstOrDefaultAsync(ct);
        if (session is not null)
            await EndInternalAsync(session, HotspotSessionStatus.Ended,
                HotspotEndReason.UserLogout, ct);
    }

    public async Task<List<HotspotSessionDto>> SessionsAsync(bool activeOnly = false,
        int take = 200, int? zoneId = null)
    {
        await ExpireDueAsync();
        take = Math.Clamp(take, 1, 1000);
        var q = _db.HotspotSessions.AsNoTracking().Include(s => s.Voucher).ThenInclude(v => v!.Profile)
            .Include(s => s.Customer).AsQueryable();
        if (activeOnly) q = q.Where(s => s.Status == HotspotSessionStatus.Active);
        if (zoneId is int id) q = q.Where(s => s.ZoneId == id);
        var rows = await q.OrderByDescending(s => s.Id).Take(take).ToListAsync();
        var zones = await _db.HotspotZones.AsNoTracking().ToDictionaryAsync(z => z.Id, z => z.Name);
        return rows.Select(s => new HotspotSessionDto(s.Id, s.VoucherId,
            s.Voucher?.Label ?? string.Empty, s.CustomerId, s.Customer?.Name, s.MacAddress,
            s.IpAddress, s.StartedUtc, s.EndsUtc, s.EndedUtc, s.Status,
            s.ZoneId, s.ZoneId is int id ? zones.GetValueOrDefault(id) : null,
            s.DeviceName, s.BytesIn, s.BytesOut, s.LastSeenUtc, s.EndReason,
            s.IsFreeTrial)).ToList();
    }

    public async Task ExpireDueAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var due = await _db.HotspotSessions
            .Where(s => s.Status == HotspotSessionStatus.Active && s.EndsUtc <= now)
            .ToListAsync(ct);
        foreach (var session in due)
            await EndInternalAsync(session, HotspotSessionStatus.Expired,
                HotspotEndReason.Expired, ct);
    }

    /// <summary>
    /// Tarea periódica: expira sesiones, cierra las de zonas desactivadas y sincroniza
    /// el tráfico real con el controlador. No hace nada si el módulo está apagado.
    /// </summary>
    public async Task MaintenanceAsync(CancellationToken ct = default)
    {
        if (!await _settings.GetBoolAsync(SettingsKeys.HotspotEnabled, false))
        {
            var active = await _db.HotspotSessions
                .Where(s => s.Status == HotspotSessionStatus.Active).ToListAsync(ct);
            foreach (var session in active)
                await EndInternalAsync(session, HotspotSessionStatus.Cancelled,
                    HotspotEndReason.ZoneDisabled, ct);
            return;
        }

        await ExpireDueAsync(ct);

        var zones = await _db.HotspotZones.AsNoTracking()
            .Where(z => z.Active).ToListAsync(ct);
        foreach (var zone in zones)
        {
            var activeSessions = await _db.HotspotSessions
                .Where(s => s.ZoneId == zone.Id && s.Status == HotspotSessionStatus.Active)
                .ToListAsync(ct);
            if (activeSessions.Count == 0) continue;

            if (zone.Provider == HotspotProviderKind.SessionOnly) continue;

            var provider = _providers.Create(zone);
            var sync = await provider.SyncAsync(zone, ct);
            if (!sync.Success) continue;

            var byUser = sync.Sessions
                .Where(s => !string.IsNullOrWhiteSpace(s.ProviderUser))
                .GroupBy(s => s.ProviderUser, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

            foreach (var session in activeSessions)
            {
                var user = session.ProviderUser ?? string.Empty;
                if (byUser.TryGetValue(user, out var live))
                {
                    session.BytesIn = Math.Max(session.BytesIn, live.BytesIn);
                    session.BytesOut = Math.Max(session.BytesOut, live.BytesOut);
                    session.LastSeenUtc = live.LastSeenUtc;
                    session.LastSyncUtc = DateTime.UtcNow;
                }
                else if (session.LastSyncUtc is DateTime lastSync
                         && lastSync < DateTime.UtcNow.AddMinutes(-2))
                {
                    await EndInternalAsync(session, HotspotSessionStatus.Ended,
                        HotspotEndReason.ProviderSessionClosed, ct);
                }
                else
                {
                    session.LastSyncUtc = DateTime.UtcNow;
                }
            }
            await _db.SaveChangesAsync(ct);
        }
    }

    // ===================== internos =====================

    private async Task<HotspotLoginResultDto> StartSessionAsync(HotspotZone zone,
        HotspotProfile profile, int minutes, HotspotVoucher voucher, int? customerId,
        string mac, string? ipAddress, string? userAgent, string deviceKey, bool freeTrial,
        string providerPassword, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var session = new HotspotSession
        {
            Voucher = voucher,
            ZoneId = zone.Id,
            CustomerId = customerId,
            MacAddress = mac,
            IpAddress = TrimOrNull(ipAddress),
            DeviceName = DescribeDevice(userAgent),
            UserAgent = TrimOrNull(userAgent),
            DeviceKey = deviceKey,
            ProviderUser = $"cm-{Guid.NewGuid():N}"[..19],
            IsFreeTrial = freeTrial,
            SpeedLimitKbps = profile.SpeedLimitKbps,
            StartedUtc = now,
            EndsUtc = now.AddMinutes(minutes),
            Status = HotspotSessionStatus.Active,
            EndReason = HotspotEndReason.None
        };

        var provider = _providers.Create(zone);
        var grant = await provider.AuthorizeAsync(zone, session, providerPassword, ct);
        if (!grant.Success)
            throw new AppException($"No se pudo abrir el acceso en la red: {grant.Message}", 502);

        voucher.Status = PinCardStatus.Activated;
        voucher.ActivatedUtc = now;
        _db.HotspotSessions.Add(session);
        try
        {
            await _db.SaveChangesAsync(ct);
        }
        catch
        {
            await provider.RevokeAsync(zone, session, CancellationToken.None);
            throw;
        }

        var warning = zone.Provider == HotspotProviderKind.SessionOnly
            ? SessionOnlyHotspotProvider.Warning
            : null;
        await _realtime.BroadcastEventAsync("HotspotSessionStarted",
            $"WiFi {zone.Name}: {(freeTrial ? "prueba gratuita" : voucher.Label)} por {minutes} min",
            session.Id);

        return new HotspotLoginResultDto(session.Id, minutes, profile.Name, session.EndsUtc,
            zone.Id, zone.Name, warning, freeTrial);
    }

    private async Task EndInternalAsync(HotspotSession session, HotspotSessionStatus status,
        HotspotEndReason reason, CancellationToken ct)
    {
        if (session.Status != HotspotSessionStatus.Active) return;

        if (session.ZoneId is int zoneId)
        {
            var zone = await _db.HotspotZones.AsNoTracking().FirstOrDefaultAsync(z => z.Id == zoneId, ct);
            if (zone is not null)
            {
                var provider = _providers.Create(zone);
                await provider.RevokeAsync(zone, session, ct);
            }
        }

        session.Status = status;
        session.EndedUtc = DateTime.UtcNow;
        session.EndReason = reason;
        await _db.SaveChangesAsync(ct);
        await _realtime.BroadcastEventAsync("HotspotSessionEnded",
            $"Sesión WiFi {session.Id} finalizada ({reason})", session.Id);
    }

    private async Task CloseZoneSessionsAsync(HotspotZone zone, HotspotEndReason reason,
        string message)
    {
        var sessions = await _db.HotspotSessions
            .Where(s => s.ZoneId == zone.Id && s.Status == HotspotSessionStatus.Active)
            .ToListAsync();
        foreach (var session in sessions)
            await EndInternalAsync(session, HotspotSessionStatus.Cancelled, reason,
                CancellationToken.None);
        if (sessions.Count > 0)
            await _realtime.BroadcastEventAsync("HotspotZoneClosed",
                $"{message} Se cerraron {sessions.Count} sesión(es).", zone.Id);
    }

    private async Task<HotspotZone> ResolveZoneAsync(int? zoneId, bool requireActive)
    {
        HotspotZone? zone;
        if (zoneId is int id)
            zone = await _db.HotspotZones.FirstOrDefaultAsync(z => z.Id == id);
        else
            zone = await _db.HotspotZones.Where(z => z.Active)
                .OrderBy(z => z.Id).FirstOrDefaultAsync();

        if (zone is null)
            throw new AppException("No hay una zona WiFi configurada.", 404);
        if (requireActive && !zone.Active)
            throw new AppException("La zona WiFi está desactivada.", 403);
        return zone;
    }

    private async Task<HotspotZone> ResolveZoneForVoucherAsync(int? requestedZone,
        HotspotProfile profile, int? voucherZone = null)
    {
        var zoneId = voucherZone ?? profile.ZoneId ?? requestedZone;
        return await ResolveZoneAsync(zoneId, true);
    }

    private async Task<HotspotProfile> ResolveProfileAsync(HotspotZone zone, int? requested)
    {
        if (requested is int id)
        {
            var requestedProfile = await _db.HotspotProfiles.FirstOrDefaultAsync(p =>
                p.Id == id && p.Active);
            if (requestedProfile is null) throw AppException.NotFound("Perfil WiFi");
            if (requestedProfile.ZoneId is int zoneId && zoneId != zone.Id)
                throw new AppException("El perfil pertenece a otra zona WiFi.");
            return requestedProfile;
        }

        if (zone.DefaultProfileId is int defaultId)
        {
            var defaultProfile = await _db.HotspotProfiles
                .FirstOrDefaultAsync(p => p.Id == defaultId && p.Active);
            if (defaultProfile is not null
                && (defaultProfile.ZoneId is null || defaultProfile.ZoneId == zone.Id))
                return defaultProfile;
        }

        var fallback = await _db.HotspotProfiles
            .Where(p => p.Active && (p.ZoneId == null || p.ZoneId == zone.Id))
            .OrderBy(p => p.Id).FirstOrDefaultAsync();
        return fallback ?? throw new AppException(
            "La zona no tiene un perfil WiFi activo. Cree uno en Integraciones → Hotspot.");
    }

    private async Task EnsureZoneCapacityAsync(int zoneId, CancellationToken ct)
    {
        var zone = await _db.HotspotZones.AsNoTracking().FirstAsync(z => z.Id == zoneId, ct);
        if (zone.SimultaneousSessions <= 0) return;
        var active = await _db.HotspotSessions.CountAsync(s =>
            s.ZoneId == zoneId && s.Status == HotspotSessionStatus.Active, ct);
        if (active >= zone.SimultaneousSessions)
            throw new AppException(
                $"La zona alcanzó el máximo de {zone.SimultaneousSessions} sesiones simultáneas.", 409);
    }

    private async Task EnsureNoActiveDeviceAsync(int zoneId, string deviceKey,
        CancellationToken ct)
    {
        if (await _db.HotspotSessions.AnyAsync(s => s.ZoneId == zoneId
            && s.Status == HotspotSessionStatus.Active && s.DeviceKey == deviceKey, ct))
            throw new AppException("Este dispositivo ya tiene una sesión WiFi activa.", 409);
    }

    private async Task EnsureCustomerDeviceLimitAsync(HotspotZone zone, int customerId,
        string deviceKey, CancellationToken ct)
    {
        if (zone.MaxDevices <= 0) return;
        var devices = await _db.HotspotSessions
            .Where(s => s.ZoneId == zone.Id && s.CustomerId == customerId
                        && s.Status == HotspotSessionStatus.Active && s.DeviceKey != null)
            .Select(s => s.DeviceKey!)
            .Distinct()
            .ToListAsync(ct);
        if (devices.Contains(deviceKey, StringComparer.Ordinal)) return;
        if (devices.Count >= zone.MaxDevices)
            throw new AppException(
                $"El cliente alcanzó el máximo de {zone.MaxDevices} dispositivos en esta zona.", 409);
    }

    private static void EnsureTerms(HotspotZone zone, bool accepted)
    {
        if (zone.RequireTerms && !accepted)
            throw new AppException("Debe aceptar las condiciones de uso para conectarse.");
    }

    private static void EnsureNotBlocked(HotspotZone zone, string mac)
    {
        if (mac.Length == 0 || string.IsNullOrWhiteSpace(zone.BlockedMacs)) return;
        var blocked = zone.BlockedMacs
            .Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(NormalizeMac);
        if (blocked.Contains(mac, StringComparer.Ordinal))
            throw new AppException("Este dispositivo está bloqueado en la zona WiFi.", 403);
    }

    private HotspotVoucher CreateInternalVoucher(HotspotZone zone, HotspotProfile profile,
        int? customerId, string label)
    {
        var code = GenerateCode();
        var normalized = Normalize(code);
        var (hash, salt) = PasswordHasher.Create(normalized);
        var now = DateTime.UtcNow;
        return new HotspotVoucher
        {
            Label = label,
            CodeHash = hash,
            CodeSalt = salt,
            Last4 = normalized[^4..],
            ProfileId = profile.Id,
            Profile = profile,
            ZoneId = zone.Id,
            CustomerId = customerId,
            Status = PinCardStatus.Activated,
            ActivatedUtc = now,
            CreatedUtc = now
        };
    }

    private HotspotZoneDto ToZoneDto(HotspotZone z, int activeSessions, int totalSessions,
        string? defaultProfileName) => new()
    {
        Id = z.Id,
        Name = z.Name,
        Description = z.Description,
        Ssid = z.Ssid,
        NetworkStart = z.NetworkStart,
        NetworkEnd = z.NetworkEnd,
        Gateway = z.Gateway,
        DnsServers = z.DnsServers,
        Provider = z.Provider,
        ControllerHost = z.ControllerHost,
        ControllerPort = z.ControllerPort,
        ControllerUsername = z.ControllerUsername,
        HasControllerSecret = !string.IsNullOrWhiteSpace(z.ControllerSecretCipher),
        ControllerUseSsl = z.ControllerUseSsl,
        ControllerAllowInvalidCert = z.ControllerAllowInvalidCert,
        ControllerProfile = z.ControllerProfile,
        PortalTitle = z.PortalTitle,
        PortalMessage = z.PortalMessage,
        PortalLogoPath = z.PortalLogoPath,
        PortalLanguage = z.PortalLanguage,
        RequireTerms = z.RequireTerms,
        TermsText = z.TermsText,
        AllowVouchers = z.AllowVouchers,
        AllowCustomerLogin = z.AllowCustomerLogin,
        CustomerSessionMinutes = z.CustomerSessionMinutes,
        FreeTrialEnabled = z.FreeTrialEnabled,
        FreeTrialMinutes = z.FreeTrialMinutes,
        AllowPurchases = z.AllowPurchases,
        ShowDataUsage = z.ShowDataUsage,
        SimultaneousSessions = z.SimultaneousSessions,
        MaxDevices = z.MaxDevices,
        AutoRestartHours = z.AutoRestartHours,
        LogRetentionDays = z.LogRetentionDays,
        AllowedPorts = z.AllowedPorts,
        WalledGarden = z.WalledGarden,
        BlockedMacs = z.BlockedMacs,
        DefaultProfileId = z.DefaultProfileId,
        DefaultProfileName = defaultProfileName,
        Active = z.Active,
        CreatedUtc = z.CreatedUtc,
        UpdatedUtc = z.UpdatedUtc,
        ActiveSessions = activeSessions,
        TotalSessions = totalSessions
    };

    private string? ProtectSecret(string? secret) => _secrets.Protect(secret);

    private static string? TrimOrNull(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string GenerateProviderPassword()
        => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    private static string BuildDeviceKey(string mac, string? ipAddress, string? userAgent)
    {
        if (mac.Length > 0) return "mac:" + mac;
        if (!string.IsNullOrWhiteSpace(ipAddress)) return "ip:" + ipAddress.Trim();
        var hash = Convert.ToHexString(SHA256.HashData(
            Encoding.UTF8.GetBytes(userAgent ?? "desconocido")));
        return "ua:" + hash[..16];
    }

    private static string DescribeDevice(string? userAgent)
    {
        var ua = userAgent ?? string.Empty;
        if (ua.Contains("Android", StringComparison.OrdinalIgnoreCase)) return "Android";
        if (ua.Contains("iPhone", StringComparison.OrdinalIgnoreCase)) return "iPhone";
        if (ua.Contains("iPad", StringComparison.OrdinalIgnoreCase)) return "iPad";
        if (ua.Contains("Windows", StringComparison.OrdinalIgnoreCase)) return "Windows";
        if (ua.Contains("Macintosh", StringComparison.OrdinalIgnoreCase)) return "Mac";
        if (ua.Contains("Linux", StringComparison.OrdinalIgnoreCase)) return "Linux";
        return "Dispositivo";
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
    {
        var normalized = new string((value ?? string.Empty)
            .Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        if (normalized.Length > 12) normalized = normalized[^12..];
        return normalized;
    }
}
