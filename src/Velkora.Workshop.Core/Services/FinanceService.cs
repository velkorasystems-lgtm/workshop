using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

public sealed record StatementLine(string Name, decimal Amount, int? Account = null, string? Note = null);

/// <summary>Profit and loss for a period, on the accrual basis: income when it is invoiced, costs when they are incurred.</summary>
public sealed record IncomeStatement(
    IReadOnlyList<StatementLine> Revenue, decimal GrossRevenue,
    IReadOnlyList<StatementLine> RevenueDeductions, decimal NetRevenue,
    IReadOnlyList<StatementLine> CostOfJobs, decimal TotalCostOfJobs,
    decimal GrossProfit, decimal GrossMarginPercent,
    IReadOnlyList<StatementLine> Overheads, decimal TotalOverheads,
    decimal NetProfit, decimal NetMarginPercent);

/// <summary>Cash and bank together: what came in and went out in the period, by where it came from or went to.</summary>
public sealed record CashStatement(decimal Opening, IReadOnlyList<StatementLine> In, decimal TotalIn, IReadOnlyList<StatementLine> Out, decimal TotalOut,
    decimal Closing, decimal OwnerIn, decimal OwnerOut);

/// <summary>What the garage has and owes on the last day of the period.</summary>
public sealed record BalanceSheet(IReadOnlyList<StatementLine> Assets, decimal TotalAssets, IReadOnlyList<StatementLine> Liabilities, decimal TotalLiabilities,
    decimal OwnerCapital, decimal RetainedProfit, decimal TotalEquity, bool Balances);

public sealed record JobProfitRow(long JobId, string JobNo, string Province, string PlateNo, string Vehicle, JobType JobType, string? Insurer,
    decimal Income, decimal Parts, decimal Materials, decimal Labour, decimal JobExpenses, decimal Deductions, decimal Profit, decimal MarginPercent);

public sealed record FinanceMonth(string Month, decimal Revenue, decimal GrossProfit, decimal NetProfit);

public sealed record FinanceView(Period Period, IncomeStatement Income, CashStatement Cash, BalanceSheet Balance,
    IReadOnlyList<JobProfitRow> Jobs, IReadOnlyList<FinanceMonth> Months, decimal Receivable, decimal Payable, decimal StockValue);

/// <summary>
/// The garage's finance, built only from the ledger, so every figure here adds back to the same journal entries.
/// Technicians' job and panel pay is a cost of the jobs; salaries of everyone else are an overhead.
/// </summary>
public sealed class FinanceService(WorkshopDb db, IClock clock)
{
    private static readonly int[] RevenueAccounts = [Ledger.RepairIncome, Ledger.PartsIncome, Ledger.ChargesIncome, Ledger.SalvageIncome];
    private static readonly int[] ContraRevenue = [Ledger.InsurerDeductions, Ledger.Discounts];
    private static readonly int[] JobCostAccounts = [Ledger.PartsCost, Ledger.MaterialsCost, Ledger.LabourCost, Ledger.JobExpenses];
    private static readonly int[] OverheadAccounts = [Ledger.Salaries, Ledger.StockAdjustments, Ledger.GeneralExpenses];
    private static readonly int[] CashAccounts = [Ledger.Cash, Ledger.Bank];

    private sealed record Row(long EntryId, DateOnly Date, int Account, decimal Debit, decimal Credit, string Source, long SourceId, long? JobId);

    private Task<List<Row>> RowsAsync(DateOnly? from, DateOnly to, CancellationToken ct) =>
        db.Journal.AsNoTracking().Where(e => (from == null || e.Date >= from) && e.Date <= to)
            .SelectMany(e => e.Lines.Select(l => new Row(e.Id, e.Date, l.AccountCode, l.Debit, l.Credit, e.Source, e.SourceId, e.JobId))).ToListAsync(ct);

    public Period PeriodOf(DateOnly? from, DateOnly? to)
    {
        var today = LocalTime.Today(clock);
        var t = to ?? today;
        var f = from ?? new DateOnly(t.Year, t.Month, 1);
        if (f > t) throw new BusinessRuleException("from", "The start date is after the end date.");
        if (t.DayNumber - f.DayNumber > 3660) throw new BusinessRuleException("from", "Choose ten years or less.");
        var label = f.Day == 1 && t == new DateOnly(f.Year, f.Month, 1).AddMonths(1).AddDays(-1) ? f.ToString("MMMM yyyy")
            : f.Day == 1 && f.Year == t.Year && f.Month == t.Month && t == today ? $"{f:MMMM yyyy} to date" : $"{f:d MMM yyyy} to {t:d MMM yyyy}";
        return new Period(f, t, label);
    }

    public async Task<FinanceView> GetAsync(Actor actor, DateOnly? from, DateOnly? to, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.ProfitView);
        var p = PeriodOf(from, to);
        var names = Ledger.Chart.ToDictionary(a => a.Code, a => a.Name);
        var rows = await RowsAsync(p.From, p.To, ct);

        var income = await StatementAsync(rows, names, ct);
        var cash = await CashAsync(rows, p, ct);
        var balance = await BalanceAsync(p.To, ct);
        var jobs = await JobsAsync(rows, ct);

        var months = new List<FinanceMonth>();
        for (var i = 5; i >= 0; i--)
        {
            var first = new DateOnly(p.To.Year, p.To.Month, 1).AddMonths(-i);
            var last = first.AddMonths(1).AddDays(-1);
            var mrows = await RowsAsync(first, last, ct);
            var s = await StatementAsync(mrows, names, ct);
            months.Add(new FinanceMonth(first.ToString("MMM"), s.NetRevenue, s.GrossProfit, s.NetProfit));
        }
        var bal = balance.Assets.ToDictionary(a => a.Account ?? 0, a => a.Amount);
        return new FinanceView(p, income, cash, balance, jobs, months,
            bal.GetValueOrDefault(Ledger.InsurerReceivable) + bal.GetValueOrDefault(Ledger.CustomerReceivable),
            balance.Liabilities.Where(l => l.Account == Ledger.SupplierPayable).Sum(l => l.Amount), bal.GetValueOrDefault(Ledger.Stock));
    }

    private static decimal Net(IEnumerable<Row> rows, int account, bool creditNormal) =>
        rows.Where(r => r.Account == account).Sum(r => creditNormal ? r.Credit - r.Debit : r.Debit - r.Credit);

    private static decimal Pct(decimal part, decimal whole) => whole == 0 ? 0 : Math.Round(part * 100 / whole, 1, MidpointRounding.AwayFromZero);

    private async Task<IncomeStatement> StatementAsync(List<Row> rows, Dictionary<int, string> names, CancellationToken ct)
    {
        var revenue = RevenueAccounts.Select(a => new StatementLine(names[a], Net(rows, a, true), a)).ToList();
        var deductions = ContraRevenue.Select(a => new StatementLine(names[a], Net(rows, a, false), a)).ToList();
        var costs = JobCostAccounts.Select(a => new StatementLine(names[a], Net(rows, a, false), a)).ToList();

        // Running expenses are shown by the category they were entered under.
        var general = rows.Where(r => r.Account == Ledger.GeneralExpenses).ToList();
        var expenseIds = general.Where(r => r.Source == "expense").Select(r => r.SourceId).Distinct().ToList();
        var categories = expenseIds.Count == 0 ? [] : await db.Expenses.AsNoTracking().Where(x => expenseIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Category, ct);
        var overheads = new List<StatementLine> { new(names[Ledger.Salaries], Net(rows, Ledger.Salaries, false), Ledger.Salaries, "Office and other staff. Technicians' job pay is in the cost of jobs.") };
        overheads.AddRange(general.GroupBy(r => r.Source == "expense" ? categories.GetValueOrDefault(r.SourceId, "Other") : "Other")
            .Select(g => new StatementLine(g.Key, g.Sum(r => r.Debit - r.Credit), Ledger.GeneralExpenses)).OrderByDescending(l => l.Amount));
        overheads.Add(new StatementLine(names[Ledger.StockAdjustments], Net(rows, Ledger.StockAdjustments, false), Ledger.StockAdjustments));

        var gross = revenue.Sum(l => l.Amount);
        var net = gross - deductions.Sum(l => l.Amount);
        var cost = costs.Sum(l => l.Amount);
        var gp = net - cost;
        var oh = overheads.Sum(l => l.Amount);
        return new IncomeStatement(revenue, gross, deductions, net, costs, cost, gp, Pct(gp, net),
            overheads.Where(l => l.Amount != 0 || l.Account == Ledger.Salaries).ToList(), oh, gp - oh, Pct(gp - oh, net));
    }

    private async Task<CashStatement> CashAsync(List<Row> rows, Period p, CancellationToken ct)
    {
        var opening = await db.JournalLines.Where(l => CashAccounts.Contains(l.AccountCode) && db.Journal.Any(e => e.Id == l.EntryId && e.Date < p.From))
            .SumAsync(l => l.Debit - l.Credit, ct);
        var inn = new Dictionary<string, decimal>();
        var outt = new Dictionary<string, decimal>();
        decimal ownerIn = 0, ownerOut = 0;
        foreach (var entry in rows.GroupBy(r => r.EntryId))
        {
            var legs = entry.ToList();
            var delta = legs.Where(l => CashAccounts.Contains(l.Account)).Sum(l => l.Debit - l.Credit);
            if (delta == 0) continue; // cash banked or drawn moves nothing in total
            var other = legs.Where(l => !CashAccounts.Contains(l.Account)).OrderByDescending(l => l.Debit + l.Credit).FirstOrDefault();
            var name = other?.Account switch
            {
                Ledger.InsurerReceivable => "Received from insurers",
                Ledger.CustomerReceivable or Ledger.CustomerAdvances => "Received from customers",
                Ledger.ChequesInHand => "Cheques banked",
                Ledger.SupplierPayable => "Paid to shops",
                Ledger.WagesPayable => "Job pay to technicians",
                Ledger.Salaries => "Salaries",
                Ledger.JobExpenses => "Job expenses",
                Ledger.GeneralExpenses => "Running expenses",
                Ledger.OwnerCapital => delta > 0 ? "Owner put in" : "Owner took out",
                Ledger.SalvageIncome => delta > 0 ? "Salvage parts sold" : "Salvage sale undone",
                Ledger.Stock or Ledger.MaterialsCost or Ledger.PartsCost => "Paid for stock and parts",
                _ => delta > 0 ? "Other money in" : "Other money out",
            };
            if (other?.Account == Ledger.OwnerCapital) { if (delta > 0) ownerIn += delta; else ownerOut -= delta; }
            if (delta > 0) inn[name] = inn.GetValueOrDefault(name) + delta;
            else outt[name] = outt.GetValueOrDefault(name) - delta;
        }
        var ins = inn.Select(kv => new StatementLine(kv.Key, kv.Value)).OrderByDescending(l => l.Amount).ToList();
        var outs = outt.Select(kv => new StatementLine(kv.Key, kv.Value)).OrderByDescending(l => l.Amount).ToList();
        return new CashStatement(opening, ins, ins.Sum(l => l.Amount), outs, outs.Sum(l => l.Amount), opening + ins.Sum(l => l.Amount) - outs.Sum(l => l.Amount), ownerIn, ownerOut);
    }

    private async Task<BalanceSheet> BalanceAsync(DateOnly asOf, CancellationToken ct)
    {
        var totals = await db.JournalLines.Where(l => db.Journal.Any(e => e.Id == l.EntryId && e.Date <= asOf))
            .GroupBy(l => l.AccountCode).Select(g => new { g.Key, Dr = g.Sum(l => l.Debit), Cr = g.Sum(l => l.Credit) }).ToListAsync(ct);
        var by = totals.ToDictionary(t => t.Key, t => t.Dr - t.Cr);
        var chart = Ledger.Chart.ToDictionary(a => a.Code);
        var assets = Ledger.Chart.Where(a => a.Type == AccountType.Asset).Select(a => new StatementLine(a.Name, by.GetValueOrDefault(a.Code), a.Code)).ToList();
        var liabilities = Ledger.Chart.Where(a => a.Type == AccountType.Liability).Select(a => new StatementLine(a.Name, -by.GetValueOrDefault(a.Code), a.Code)).ToList();
        var capital = -by.GetValueOrDefault(Ledger.OwnerCapital);
        // Profit kept in the business since the start: every income less every expense.
        var retained = -totals.Where(t => chart.TryGetValue(t.Key, out var a) && a.Type is AccountType.Income or AccountType.Expense).Sum(t => t.Dr - t.Cr);
        var ta = assets.Sum(a => a.Amount);
        var tl = liabilities.Sum(l => l.Amount);
        return new BalanceSheet(assets, ta, liabilities, tl, capital, retained, capital + retained, ta == tl + capital + retained);
    }

    private async Task<List<JobProfitRow>> JobsAsync(List<Row> rows, CancellationToken ct)
    {
        // Jobs billed in the period, with everything ever booked to them, so a job's profit is complete.
        var jobIds = rows.Where(r => r.Source == "invoice" && r.JobId != null).Select(r => r.JobId!.Value)
            .Concat(rows.Where(r => r.JobId != null && r.Account == Ledger.LabourCost).Select(r => r.JobId!.Value)).Distinct().ToList();
        if (jobIds.Count == 0) return [];
        var all = await db.Journal.AsNoTracking().Where(e => e.JobId != null && jobIds.Contains(e.JobId.Value))
            .SelectMany(e => e.Lines.Select(l => new { JobId = e.JobId!.Value, l.AccountCode, l.Debit, l.Credit })).ToListAsync(ct);
        var jobs = await db.Jobs.AsNoTracking().Where(j => jobIds.Contains(j.Id))
            .Select(j => new { j.Id, j.JobNo, j.Vehicle!.Province, j.Vehicle.PlateNo, j.Vehicle.Make, j.Vehicle.Model, j.JobType, Insurer = j.Insurer != null ? j.Insurer.Name : null })
            .ToListAsync(ct);
        return jobs.Select(j =>
        {
            var legs = all.Where(a => a.JobId == j.Id).ToList();
            decimal Cr(params int[] acc) => legs.Where(l => acc.Contains(l.AccountCode)).Sum(l => l.Credit - l.Debit);
            decimal Dr(params int[] acc) => legs.Where(l => acc.Contains(l.AccountCode)).Sum(l => l.Debit - l.Credit);
            var inc = Cr(RevenueAccounts) - Dr(Ledger.Discounts);
            var ded = Dr(Ledger.InsurerDeductions);
            var parts = Dr(Ledger.PartsCost); var mat = Dr(Ledger.MaterialsCost); var lab = Dr(Ledger.LabourCost); var exp = Dr(Ledger.JobExpenses);
            var profit = inc - ded - parts - mat - lab - exp;
            return new JobProfitRow(j.Id, j.JobNo, j.Province, j.PlateNo, $"{j.Make} {j.Model}".Trim(), j.JobType, j.Insurer, inc, parts, mat, lab, exp, ded, profit, Pct(profit, inc - ded));
        }).OrderByDescending(r => r.Profit).ToList();
    }
}
