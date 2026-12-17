using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

/// <summary>
/// Advances paid to workers come off their next pay. A worker paid by the job has them taken off job pay as soon as the
/// costing sheet books it (and before any job pay is paid out). A monthly worker has them taken off the next salary paid.
/// Oldest advance first.
/// </summary>
public static class WorkerAdvances
{
    public static async Task<decimal> OpenAsync(WorkshopDb db, long employeeId, CancellationToken ct) =>
        await db.WorkerAdvances.Where(a => a.EmployeeId == employeeId && a.Recovered < a.Amount).SumAsync(a => a.Amount - a.Recovered, ct);

    /// <summary>Takes open advances off job pay he is owed and not yet paid.</summary>
    public static async Task ApplyAsync(WorkshopDb db, IClock clock, Actor actor, long employeeId, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Advances are set off inside a transaction.");
        // A monthly worker's advance comes off his salary, never off job pay.
        if (await db.Employees.AnyAsync(e => e.Id == employeeId && e.PayBasis == PayBasis.Monthly, ct)) return;
        var open = await db.WorkerAdvances.FromSqlInterpolated(
            $"SELECT * FROM worker_advances WHERE employee_id = {employeeId} AND recovered < amount ORDER BY id FOR UPDATE").ToListAsync(ct);
        if (open.Count == 0) return;
        var owed = await db.WorkerEarnings.FromSqlInterpolated($"SELECT * FROM worker_earnings WHERE employee_id = {employeeId} AND amount > paid ORDER BY id FOR UPDATE").ToListAsync(ct);
        if (owed.Count == 0) return;
        var name = await db.Employees.Where(e => e.Id == employeeId).Select(e => e.Name).FirstAsync(ct);
        foreach (var a in open)
        {
            var take = 0m;
            foreach (var o in owed)
            {
                var part = Math.Min(a.Amount - a.Recovered - take, o.Amount - o.Paid);
                if (part <= 0) continue;
                o.Paid += part;
                take += part;
                if (a.Recovered + take == a.Amount) break;
            }
            if (take == 0) continue;
            a.Recovered += take;
            Ledger.Post(db, clock, actor, LocalTime.Today(clock), $"Advance set off against job pay, {name}", "advance_setoff", a.Id, null,
                Ledger.Dr(Ledger.WagesPayable, take), Ledger.Cr(Ledger.WorkerAdvances, take));
        }
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Takes an amount of his open advances off the salary being paid now: that part of the salary is paid by the advance
    /// he already had. Returns a note for the payment.
    /// </summary>
    public static async Task<string> OffSalaryAsync(WorkshopDb db, IClock clock, Actor actor, long employeeId, decimal amount, DateOnly date, long expenseId, CancellationToken ct)
    {
        if (amount < 0) throw new BusinessRuleException("advanceOff", "The advance to take off can't be negative.");
        var open = await db.WorkerAdvances.FromSqlInterpolated(
            $"SELECT * FROM worker_advances WHERE employee_id = {employeeId} AND recovered < amount ORDER BY id FOR UPDATE").ToListAsync(ct);
        var total = open.Sum(a => a.Amount - a.Recovered);
        if (amount > total) throw new BusinessRuleException("advanceOff", total == 0 ? "He has no advance to take off." : $"His open advances are {total:N2}. Take off that or less.");
        var left = amount;
        foreach (var a in open)
        {
            var take = Math.Min(left, a.Amount - a.Recovered);
            a.Recovered += take;
            left -= take;
            if (left == 0) break;
        }
        var name = await db.Employees.Where(e => e.Id == employeeId).Select(e => e.Name).FirstAsync(ct);
        Ledger.Post(db, clock, actor, date, $"Advance set off against salary, {name}", "advance_setoff_salary", expenseId, null,
            Ledger.Dr(Ledger.Salaries, amount), Ledger.Cr(Ledger.WorkerAdvances, amount));
        return $"Advance of {amount:N2} taken off";
    }
}
