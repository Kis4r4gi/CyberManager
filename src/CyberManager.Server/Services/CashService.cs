using CyberManager.Shared;
using CyberManager.Shared.Domain;
using CyberManager.Shared.Dtos;
using Microsoft.EntityFrameworkCore;

namespace CyberManager.Server.Services;

public class CashService
{
    private readonly Data.AppDbContext _db;
    private readonly ExchangeRateService _rates;
    private readonly CashTerminalContext _terminal;

    public CashService(Data.AppDbContext db, ExchangeRateService rates, CashTerminalContext terminal)
    {
        _db = db;
        _rates = rates;
        _terminal = terminal;
    }

    /// <summary>Caja/terminal que hace la petición.</summary>
    public string CurrentTerminal => _terminal.Name;

    public Task<CashSession?> GetOpenAsync() => GetOpenAsync(_terminal.Name);

    public async Task<CashSession?> GetOpenAsync(string terminal)
        => await _db.CashSessions
            .Include(x => x.Movements)
            .Where(x => x.IsOpen && x.Terminal == terminal)
            .OrderByDescending(x => x.OpenedUtc)
            .FirstOrDefaultAsync();

    /// <summary>Turno abierto por su identificador, sin importar la caja que lo abrió.</summary>
    public async Task<CashSession?> GetOpenByIdAsync(int cashSessionId)
        => await _db.CashSessions
            .Include(x => x.Movements)
            .Where(x => x.IsOpen && x.Id == cashSessionId)
            .FirstOrDefaultAsync();

    public async Task<CashSessionDto> GetCurrentAsync()
    {
        var cs = await GetOpenAsync() ?? throw new AppException("No hay una caja abierta.", 409);
        return await ToDtoAsync(cs);
    }

    public async Task<CashSessionDto> OpenAsync(CashOpenRequest req, int userId)
    {
        var terminal = _terminal.Name;
        if (await _db.CashSessions.AnyAsync(x => x.IsOpen && x.Terminal == terminal))
            throw new AppException($"Ya existe una caja abierta en {terminal}. Cierre ese turno primero.", 409);

        var rate = req.ExchangeRate ?? await _rates.GetRateAsync();
        if (rate <= 0) throw new AppException("Debe registrar la tasa del día antes de abrir la caja.");

        var cs = new CashSession
        {
            OpenedByUserId = userId,
            OpenedUtc = DateTime.UtcNow,
            OpeningAmount = req.OpeningAmount,
            OpeningExchangeRate = rate,
            IsOpen = true,
            Terminal = terminal,
            Notes = req.Notes
        };
        _db.CashSessions.Add(cs);
        await _db.SaveChangesAsync();

        _db.CashMovements.Add(new CashMovement
        {
            CashSessionId = cs.Id,
            Type = CashMovementType.Opening,
            PaymentMethod = PaymentMethod.Cash,
            Amount = req.OpeningAmount,
            ExchangeRate = rate,
            AmountVes = Money.ToVes(req.OpeningAmount, rate),
            Description = "Fondo inicial de caja",
            UserId = userId
        });
        await _db.SaveChangesAsync();

        return await ToDtoAsync(cs);
    }

    public async Task<CashMovement> AddMovementAsync(int cashSessionId, CashMovementType type, PaymentMethod method,
        decimal amountUsd, string description, int? userId, long? saleId = null, int? sessionId = null, decimal? rate = null)
    {
        if (amountUsd == 0) throw new AppException("El monto del movimiento no puede ser cero.");
        var r = rate ?? await _rates.GetRateAsync();
        var m = new CashMovement
        {
            CashSessionId = cashSessionId,
            Type = type,
            PaymentMethod = method,
            Amount = amountUsd,
            ExchangeRate = r,
            AmountVes = Money.ToVes(amountUsd, r),
            Description = description,
            UserId = userId,
            SaleId = saleId,
            SessionId = sessionId
        };
        _db.CashMovements.Add(m);
        await _db.SaveChangesAsync();
        return m;
    }

    public async Task<CashSessionDto> AddManualMovementAsync(CashMovementRequest req, int userId)
    {
        var cs = await GetOpenAsync() ?? throw new AppException("No hay una caja abierta.", 409);
        if (req.Amount <= 0) throw new AppException("El monto debe ser mayor que cero.");

        var signed = req.Type switch
        {
            CashMovementType.Withdrawal or CashMovementType.Expense or CashMovementType.Refund => -req.Amount,
            _ => req.Amount
        };

        await AddMovementAsync(cs.Id, req.Type, req.Method, signed, req.Description, userId);
        return await ToDtoAsync(cs);
    }

    /// <summary>
    /// Corrige el fondo inicial del turno abierto. El endpoint está restringido al rol
    /// Administrador; el cambio se anota en el turno para conservar la trazabilidad y
    /// recalcula el efectivo esperado de inmediato.
    /// </summary>
    public async Task<CashSessionDto> AdjustOpeningAmountAsync(CashOpeningAdjustmentRequest req, int userId)
    {
        if (req.OpeningAmount < 0)
            throw new AppException("El saldo inicial no puede ser negativo.");

        var cs = await GetOpenAsync() ?? throw new AppException("No hay una caja abierta.", 409);
        var previous = cs.OpeningAmount;
        if (previous == req.OpeningAmount) return await ToDtoAsync(cs);

        var rate = cs.OpeningExchangeRate > 0 ? cs.OpeningExchangeRate : await _rates.GetRateAsync();
        var opening = cs.Movements.FirstOrDefault(m => m.Type == CashMovementType.Opening);
        if (opening is null)
        {
            opening = new CashMovement
            {
                CashSessionId = cs.Id,
                Type = CashMovementType.Opening,
                PaymentMethod = PaymentMethod.Cash,
                ExchangeRate = rate,
                Description = "Fondo inicial de caja",
                UserId = userId
            };
            _db.CashMovements.Add(opening);
            cs.Movements.Add(opening);
        }

        cs.OpeningAmount = req.OpeningAmount;
        opening.Amount = req.OpeningAmount;
        opening.AmountVes = Money.ToVes(req.OpeningAmount, rate);

        var reason = string.IsNullOrWhiteSpace(req.Reason) ? string.Empty : $" Motivo: {req.Reason.Trim()}";
        var note = $"Fondo inicial ajustado por administrador: $ {previous:N2} → $ {req.OpeningAmount:N2} " +
                   $"({DateTime.Now:dd/MM/yyyy HH:mm}).{reason}";
        cs.Notes = string.IsNullOrWhiteSpace(cs.Notes) ? note : cs.Notes + Environment.NewLine + note;

        await _db.SaveChangesAsync();
        return await ToDtoAsync(cs);
    }

    public async Task<CashSessionDto> CloseAsync(CashCloseRequest req, int userId)
    {
        var cs = await GetOpenAsync() ?? throw new AppException("No hay una caja abierta.", 409);
        var dto = await ToDtoAsync(cs);

        cs.ClosingAmount = req.ClosingAmount;
        cs.ClosingExchangeRate = await _rates.GetRateAsync();
        cs.ExpectedAmount = dto.ExpectedAmount;
        cs.Difference = Math.Round(req.ClosingAmount - dto.ExpectedAmount, 2);
        cs.ClosedUtc = DateTime.UtcNow;
        cs.ClosedByUserId = userId;
        cs.IsOpen = false;
        cs.Notes = req.Notes ?? cs.Notes;
        await _db.SaveChangesAsync();

        return await ToDtoAsync(cs);
    }

    /// <summary>
    /// Cierra los turnos que quedaron abiertos antes de la medianoche local. Lo usa el
    /// worker automático: compara en UTC para no depender de la zona horaria de SQLite
    /// y actualiza solo las filas que siguen abiertas, de modo que un cierre manual
    /// simultáneo no se sobrescriba. Devuelve los ids realmente cerrados.
    /// </summary>
    public async Task<List<int>> AutoCloseStaleAsync(DateTime beforeUtc, CancellationToken ct = default)
    {
        var stale = await _db.CashSessions.AsNoTracking()
            .Where(x => x.IsOpen && x.OpenedUtc < beforeUtc)
            .Select(x => new { x.Id, x.OpenedByUserId, x.OpeningAmount, x.OpeningExchangeRate, x.Notes })
            .ToListAsync(ct);

        if (stale.Count == 0) return new List<int>();

        var rate = await _rates.GetRateAsync();
        var closed = new List<int>();

        foreach (var session in stale)
        {
            var movements = await _db.CashMovements.AsNoTracking()
                .Where(m => m.CashSessionId == session.Id)
                .ToListAsync(ct);

            var expected = ExpectedAmount(session.OpeningAmount, movements);
            const string note = "Cierre automático al llegar la medianoche.";
            var notes = string.IsNullOrWhiteSpace(session.Notes)
                ? note
                : session.Notes + Environment.NewLine + note;

            var affected = await _db.CashSessions
                .Where(x => x.Id == session.Id && x.IsOpen)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(x => x.IsOpen, false)
                    .SetProperty(x => x.ClosingAmount, expected)
                    .SetProperty(x => x.ExpectedAmount, expected)
                    .SetProperty(x => x.Difference, 0m)
                    .SetProperty(x => x.ClosingExchangeRate, rate > 0 ? rate : session.OpeningExchangeRate)
                    .SetProperty(x => x.ClosedUtc, DateTime.UtcNow)
                    .SetProperty(x => x.ClosedByUserId, session.OpenedByUserId)
                    .SetProperty(x => x.Notes, notes), ct);

            if (affected > 0) closed.Add(session.Id);
        }

        return closed;
    }

    public async Task<List<CashReportRow>> HistoryAsync(DateTime from, DateTime to)
    {
        var sessions = await _db.CashSessions.AsNoTracking()
            .Include(x => x.Movements)
            .Where(x => x.OpenedUtc >= from && x.OpenedUtc <= to)
            .OrderByDescending(x => x.OpenedUtc)
            .ToListAsync();

        var userIds = sessions.Select(x => x.OpenedByUserId).Distinct().ToList();
        var names = await _db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName })
            .ToDictionaryAsync(u => u.Id, u => u.FullName);

        return sessions.Select(x =>
        {
            // El esperado se calcula con los movimientos: en un turno abierto la
            // columna persistida todavía no existe y el reporte mostraba cero.
            var expected = ExpectedAmount(x.OpeningAmount, x.Movements);
            var expenses = -x.Movements
                .Where(m => m.Type == CashMovementType.Expense)
                .Sum(m => m.Amount);
            return new CashReportRow(x.Id, x.OpenedUtc, x.ClosedUtc,
                names.GetValueOrDefault(x.OpenedByUserId),
                x.OpeningAmount, expected - x.OpeningAmount, expenses, expected,
                x.ClosingAmount, x.Difference, x.OpeningExchangeRate, x.ClosingExchangeRate, x.Terminal);
        }).ToList();
    }

    /// <summary>Efectivo que debería haber en el cajón según los movimientos del turno.</summary>
    private static decimal ExpectedAmount(decimal openingAmount, IEnumerable<CashMovement> movements)
    {
        var list = movements as ICollection<CashMovement> ?? movements.ToList();

        decimal Sum(CashMovementType type, params PaymentMethod[] methods) =>
            list.Where(m => m.Type == type && (methods.Length == 0 || methods.Contains(m.PaymentMethod)))
                .Sum(m => m.Amount);

        var salesCash = Sum(CashMovementType.Sale, PaymentMethod.Cash)
                        + Sum(CashMovementType.TimeSale, PaymentMethod.Cash);
        var salesCashUsd = Sum(CashMovementType.Sale, PaymentMethod.CashUsd)
                           + Sum(CashMovementType.TimeSale, PaymentMethod.CashUsd);
        var deposits = Sum(CashMovementType.Deposit);
        // Retiros, gastos y devoluciones se guardan en negativo.
        var withdrawals = Sum(CashMovementType.Withdrawal);
        var expenses = Sum(CashMovementType.Expense);
        var refunds = Sum(CashMovementType.Refund);

        return Math.Round(openingAmount + salesCash + salesCashUsd + deposits
                          + withdrawals + expenses + refunds, 2, MidpointRounding.AwayFromZero);
    }

    public async Task<CashSessionDto> ToDtoAsync(CashSession cs)
    {
        var movements = cs.Movements.Any()
            ? cs.Movements
            : await _db.CashMovements.AsNoTracking().Where(m => m.CashSessionId == cs.Id).ToListAsync();

        decimal Sum(CashMovementType t, params PaymentMethod[] methods) =>
            movements.Where(m => m.Type == t && (methods.Length == 0 || methods.Contains(m.PaymentMethod)))
                     .Sum(m => m.Amount);

        var salesCash = Sum(CashMovementType.Sale, PaymentMethod.Cash) + Sum(CashMovementType.TimeSale, PaymentMethod.Cash);
        var salesCashUsd = Sum(CashMovementType.Sale, PaymentMethod.CashUsd) + Sum(CashMovementType.TimeSale, PaymentMethod.CashUsd);
        var salesCard = Sum(CashMovementType.Sale, PaymentMethod.Card) + Sum(CashMovementType.TimeSale, PaymentMethod.Card);
        var salesTransfer = Sum(CashMovementType.Sale, PaymentMethod.Transfer)
                            + Sum(CashMovementType.TimeSale, PaymentMethod.Transfer)
                            + Sum(CashMovementType.Sale, PaymentMethod.PagoMovil)
                            + Sum(CashMovementType.TimeSale, PaymentMethod.PagoMovil);
        var salesBiopago = Sum(CashMovementType.Sale, PaymentMethod.Biopago)
                           + Sum(CashMovementType.TimeSale, PaymentMethod.Biopago);
        var deposits = Sum(CashMovementType.Deposit);
        var withdrawals = -Sum(CashMovementType.Withdrawal);
        var expenses = -Sum(CashMovementType.Expense);
        var refunds = -Sum(CashMovementType.Refund);

        var expected = ExpectedAmount(cs.OpeningAmount, movements);
        var openerName = await _db.Users.AsNoTracking().Where(u => u.Id == cs.OpenedByUserId)
            .Select(u => u.FullName).FirstOrDefaultAsync();

        return new CashSessionDto(cs.Id, cs.OpenedByUserId, openerName, cs.Terminal, cs.OpenedUtc, cs.ClosedUtc,
            cs.OpeningAmount, cs.OpeningExchangeRate, cs.ClosingExchangeRate,
            salesCash, salesCashUsd, salesCard, salesTransfer, salesBiopago, deposits, withdrawals, expenses, refunds, expected,
            cs.ClosingAmount, cs.Difference, cs.IsOpen, cs.Notes,
            movements.OrderBy(m => m.CreatedUtc).Select(m => new CashMovementDto(
                m.Id, m.Type, m.PaymentMethod, m.Amount, m.AmountVes, m.Description, m.CreatedUtc)).ToList());
    }
}
