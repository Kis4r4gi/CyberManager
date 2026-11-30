using CyberManager.Server.Data;
using CyberManager.Server.Services;
using CyberManager.Shared;
using CyberManager.Shared.Domain;
using CyberManager.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace CyberManager.Server.Services;

/// <summary>
/// Cola de impresión con aprobación, inspirada en el control de impresiones de
/// CyberPlanet pero sin drivers ni hooks: el archivo se guarda en disco con TTL y
/// el agente/equipo lo descarga solo después de la aprobación.
/// </summary>
public class PrintService
{
    private readonly AppDbContext _db;
    private readonly SettingsService _settings;
    private readonly RealtimeService _realtime;

    public PrintService(AppDbContext db, SettingsService settings, RealtimeService realtime)
    {
        _db = db;
        _settings = settings;
        _realtime = realtime;
    }

    private async Task RequireEnabledAsync()
    {
        if (!await _settings.GetBoolAsync(SettingsKeys.PrintApprovalEnabled, false))
            throw new AppException("La aprobación de impresiones no está habilitada.", 403);
    }

    public async Task<PrintJobDto> CreateAsync(PrintJob job)
    {
        await RequireEnabledAsync();
        if (string.IsNullOrWhiteSpace(job.FilePath) || !File.Exists(job.FilePath))
            throw new AppException("El archivo a imprimir no existe.", 400);
        job.Status = PrintJobStatus.Pending;
        job.CreatedUtc = DateTime.UtcNow;
        job.Pages = Math.Clamp(job.Pages, 1, 500);
        job.Copies = Math.Clamp(job.Copies, 1, 20);
        job.Cost = Math.Max(0, job.Cost);
        _db.PrintJobs.Add(job);
        await _db.SaveChangesAsync();

        var dto = ToDto(job);
        await _realtime.PrintJobChangedAsync(dto);
        return dto;
    }

    public async Task<List<PrintJobDto>> ListAsync(PrintJobStatus? status = null, int take = 200)
    {
        take = Math.Clamp(take, 1, 1000);
        var q = _db.PrintJobs.AsNoTracking().Include(j => j.Station).AsQueryable();
        if (status is PrintJobStatus s) q = q.Where(j => j.Status == s);
        var rows = await q.OrderByDescending(j => j.Id).Take(take).ToListAsync();
        return rows.Select(ToDto).ToList();
    }

    public async Task<PrintJobDto> DecideAsync(int id, PrintJobStatus decision, int userId, string? reason)
    {
        if (decision is not (PrintJobStatus.Approved or PrintJobStatus.Rejected))
            throw new AppException("Decisión de impresión no válida.");

        var job = await _db.PrintJobs.Include(j => j.Station).FirstOrDefaultAsync(j => j.Id == id)
                  ?? throw AppException.NotFound("Trabajo de impresión");
        if (job.Status != PrintJobStatus.Pending)
            throw new AppException("El trabajo ya fue resuelto.", 409);

        job.Status = decision;
        job.ApprovedByUserId = userId;
        job.RejectionReason = reason;
        job.ResolvedUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        var dto = ToDto(job);
        await _realtime.PrintJobChangedAsync(dto);
        return dto;
    }

    public async Task<PrintJobDto> MarkPrintedAsync(int id)
    {
        var job = await _db.PrintJobs.Include(j => j.Station).FirstOrDefaultAsync(j => j.Id == id)
                  ?? throw AppException.NotFound("Trabajo de impresión");
        if (job.Status != PrintJobStatus.Approved)
            throw new AppException("El trabajo todavía no fue aprobado.", 409);
        job.Status = PrintJobStatus.Printed;
        job.ResolvedUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync();

        var dto = ToDto(job);
        await _realtime.PrintJobChangedAsync(dto);
        return dto;
    }

    public async Task<(PrintJob Job, byte[] Bytes)> DownloadAsync(int id)
    {
        var job = await _db.PrintJobs.FirstOrDefaultAsync(j => j.Id == id)
                  ?? throw AppException.NotFound("Trabajo de impresión");
        if (job.Status != PrintJobStatus.Approved)
            throw new AppException("El trabajo no está aprobado.", 403);
        if (!File.Exists(job.FilePath))
            throw new AppException("El archivo del trabajo ya no está disponible.", 410);
        return (job, await File.ReadAllBytesAsync(job.FilePath));
    }

    public async Task CleanupAsync(TimeSpan ttl)
    {
        var cutoff = DateTime.UtcNow - ttl;
        var old = await _db.PrintJobs
            .Where(j => j.CreatedUtc < cutoff && j.Status != PrintJobStatus.Pending).ToListAsync();
        foreach (var job in old)
        {
            try { if (File.Exists(job.FilePath)) File.Delete(job.FilePath); } catch { /* ignorado */ }
        }
        if (old.Count == 0) return;
        _db.PrintJobs.RemoveRange(old);
        await _db.SaveChangesAsync();
    }

    private static PrintJobDto ToDto(PrintJob j) => new(
        j.Id, j.StationId, j.Station?.Name, j.CustomerId, j.FileName, j.ContentType,
        j.Pages, j.Copies, j.PrinterName, j.Cost, j.Status, j.RejectionReason,
        j.CreatedUtc, j.ResolvedUtc);
}
