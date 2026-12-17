using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

public sealed record Period(DateOnly From, DateOnly To, string Label);

public sealed record MoneyLine(string Name, decimal Amount, string? Note = null);

public sealed record PaidOutRow(long Id, DateOnly Date, DateTimeOffset At, ExpenseKind Kind, string Category, string What, string PaidFrom, string By, decimal Amount);

public sealed record ExpensesView(Period Period, decimal PaidOut, decimal WorkerPayments, int WorkerCount, int WorkerEntries, decimal Daily, int DailyEntries,
    decimal StillToPay, decimal WorkersOwed, decimal BillsOwed, IReadOnlyList<PaidOutRow> Entries, IReadOnlyList<MoneyLine> ByCategory,
    IReadOnlyList<MoneyLine> StillToPayList, IReadOnlyList<WorkerBalance> Workers, IReadOnlyList<string> Categories);

public sealed record WorkerBalance(long EmployeeId, string Name, decimal Earned, decimal Paid, decimal Balance);

public sealed record AgeRow(string From, int Invoices, decimal D30, decimal D60, decimal D90, decimal Over90, decimal Total, long? OldestInvoiceId, string? OldestJobNo);

public sealed record OweRow(string Name, DateOnly? Due, decimal Amount, string? Note);

public sealed record OutstandingView(decimal OwedToUs, decimal Insurers, decimal Customers, decimal WeOwe, decimal Suppliers, decimal Workers,
    decimal ComingIn14, decimal GoingOut14, IReadOnlyList<AgeRow> Ages, AgeRow Totals, IReadOnlyList<OweRow> WeOweRows, string? Oldest);

public sealed record CashDay(DateOnly Date, decimal In, decimal Out);

public sealed record ChequeRow(long ReceiptId, uint Version, string From, string ChequeNo, string Bank, DateOnly? Dated, decimal Amount, string JobNo);

public sealed record CashFlowView(Period Period, decimal CashAndBank, decimal Opening, decimal MoneyIn, decimal InsurersIn, decimal CustomersIn,
    decimal MoneyOut, decimal SuppliersOut, decimal WorkersOut, decimal ExpensesOut, decimal Closing, decimal Cash, decimal Bank,
    decimal ChequesInHand, IReadOnlyList<CashDay> Days, IReadOnlyList<ChequeRow> Cheques, decimal OwnerNet);

public sealed record ProfitView(Period Period, decimal NetProfit, decimal Sales, int JobsInvoiced, decimal PartsMargin, decimal PartsSold, decimal Deductions, int DeductionCount,
    IReadOnlyList<MoneyLine> Lines, decimal GrossFromJobs, IReadOnlyList<(string Month, decimal Net)> Months,
    IReadOnlyList<(string Type, int Jobs, decimal Gross)> ByType, IReadOnlyList<(string Insurer, int Jobs, decimal MarginPercent)> ByInsurer);

/// <summary>
/// Money on the home page. Without a date filter, collected is for today and invoiced for this month. With one, both are
/// for the chosen days, along with the jobs that came in and were finished.
/// </summary>
public sealed record MoneyKpis(decimal CollectedToday, decimal CashToday, decimal BankToday, decimal ChequeToday, decimal DueFromInsurers, int InsurerInvoices,
    decimal Over60, decimal InvoicedThisMonth, int InvoicesThisMonth, DateOnly? From = null, DateOnly? To = null, int JobsIn = 0, int JobsFinished = 0);

public sealed class ReportsService(WorkshopDb db, IClock clock)
{
    public Period PeriodOf(string? range, DateOnly? month = null)
    {
        var today = LocalTime.Today(clock);
        if (month is { } m) { var first = new DateOnly(m.Year, m.Month, 1); return new(first, first.AddMonths(1).AddDays(-1), first.ToString("MMMM yyyy")); }
        return range switch
        {
            "today" => new(today, today, today.ToString("dddd d MMMM")),
            "month" => new(new DateOnly(today.Year, today.Month, 1), today, "This month"),
            _ => new(today.AddDays(-6), today, "Last 7 days"),
        };
    }

    private Task<decimal> BalanceAsync(int account, DateOnly? before, CancellationToken ct) =>
        db.JournalLines.Where(l => l.AccountCode == account && (before == null || db.Journal.Any(e => e.Id == l.EntryId && e.Date < before)))
            .SumAsync(l => l.Debit - l.Credit, ct);

    private sealed record Leg(DateOnly Date, int Account, decimal Debit, decimal Credit, string Source, long SourceId, long? JobId);

    private async Task<List<Leg>> LegsAsync(DateOnly from, DateOnly to, CancellationToken ct) =>
        await db.Journal.AsNoTracking().Where(e => e.Date >= from && e.Date <= to)
            .SelectMany(e => e.Lines.Select(l => new Leg(e.Date, l.AccountCode, l.Debit, l.Credit, e.Source, e.SourceId, e.JobId))).ToListAsync(ct);

    public async Task<ExpensesView> ExpensesAsync(Actor actor, string? range, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.MoneyView);
        var p = PeriodOf(range);
        var list = await db.Expenses.AsNoTracking().Where(e => e.Date >= p.From && e.Date <= p.To).OrderByDescending(e => e.Id).ToListAsync(ct);
        var userIds = list.Select(e => e.CreatedBy).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName.Split(' ')[0], ct);
        var empIds = list.Where(e => e.EmployeeId != null).Select(e => e.EmployeeId!.Value).Distinct().ToList();
        var emps = await db.Employees.AsNoTracking().ToDictionaryAsync(e => e.Id, ct);
        var supplierPaid = await db.SupplierPayments.AsNoTracking().Where(sp => sp.PaidOn >= p.From && sp.PaidOn <= p.To)
            .Join(db.Suppliers, sp => sp.SupplierId, s => s.Id, (sp, s) => new { sp, s.Name }).ToListAsync(ct);
        var entries = list.Select(e => new PaidOutRow(e.Id, e.Date, e.CreatedAt, e.Kind, e.Category,
                e.EmployeeId is { } id ? emps[id].Name : e.Description, e.PaidFrom == Ledger.Cash ? "Cash" : e.PaidFrom == Ledger.PettyCash ? "Petty cash" : e.PaidFrom == Ledger.CreditCards ? "Credit card" : e.CardId is not null ? "Card" : "Bank", users.GetValueOrDefault(e.CreatedBy, ""), e.Amount))
            .Concat(supplierPaid.Select(x => new PaidOutRow(-x.sp.Id, x.sp.PaidOn, x.sp.CreatedAt, ExpenseKind.Expense, "Shop bills", x.Name, x.sp.Method == PayMethod.Cash ? "Cash" : "Bank", users.GetValueOrDefault(x.sp.CreatedBy, ""), x.sp.Amount)))
            .OrderByDescending(e => e.Date).ThenByDescending(e => e.At).ToList();
        var workers = list.Where(e => e.Kind == ExpenseKind.Worker).ToList();
        var daily = list.Where(e => e.Kind == ExpenseKind.Expense).ToList();
        var earned = await db.WorkerEarnings.AsNoTracking().GroupBy(e => e.EmployeeId).Select(g => new { g.Key, Earned = g.Sum(e => e.Amount), Paid = g.Sum(e => e.Paid) }).ToListAsync(ct);
        var workerRows = earned.Where(e => e.Earned - e.Paid > 0).Select(e => new WorkerBalance(e.Key, emps[e.Key].Name, e.Earned, e.Paid, e.Earned - e.Paid)).OrderByDescending(x => x.Balance).ToList();
        var bills = await db.SupplierBills.AsNoTracking().Include(b => b.Supplier).Where(b => b.CancelledAt == null && b.Total > b.Paid).OrderBy(b => b.DueDate).ToListAsync(ct);
        var workersOwed = workerRows.Sum(w => w.Balance);
        var billsOwed = bills.Sum(b => b.Total - b.Paid);
        var still = new List<MoneyLine>();
        if (workersOwed > 0) still.Add(new("Workers", workersOwed, $"{workerRows.Count} {(workerRows.Count == 1 ? "worker" : "workers")}, job and panel pay"));
        still.AddRange(bills.Take(6).Select(b => new MoneyLine($"{b.Supplier!.Name}, bill {b.BillNo}", b.Total - b.Paid, b.DueDate is { } d ? $"Due {d:ddd d MMM}" : "Cash")));
        var byCat = entries.GroupBy(e => e.Kind == ExpenseKind.Worker ? "Worker payments" : e.Category).Select(g => new MoneyLine(g.Key, g.Sum(e => e.Amount))).OrderByDescending(m => m.Amount).ToList();
        return new ExpensesView(p, entries.Sum(e => e.Amount), workers.Sum(e => e.Amount), workers.Select(w => w.EmployeeId).Distinct().Count(), workers.Count,
            daily.Sum(e => e.Amount), daily.Count, workersOwed + billsOwed, workersOwed, billsOwed, entries, byCat, still, workerRows, MoneyService.Categories);
    }

    public async Task<OutstandingView> OutstandingAsync(Actor actor, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.MoneyView);
        var today = LocalTime.Today(clock);
        var open = await db.Invoices.AsNoTracking().Where(i => i.Total > i.Received + i.Deducted + i.Credited)
            .Join(db.Jobs, i => i.JobId, j => j.Id, (i, j) => new { i, j.JobNo, Insurer = db.Insurers.Where(x => x.Id == i.InsurerId).Select(x => x.Name).FirstOrDefault() }).ToListAsync(ct);
        AgeRow Row(string name, IEnumerable<(Invoice I, string JobNo)> items)
        {
            var l = items.ToList();
            decimal In(int a, int b) => l.Where(x => today.DayNumber - x.I.Date.DayNumber >= a && today.DayNumber - x.I.Date.DayNumber <= b).Sum(x => x.I.Balance);
            var oldest = l.OrderBy(x => x.I.Date).FirstOrDefault();
            return new AgeRow(name, l.Count, In(0, 30), In(31, 60), In(61, 90), In(91, int.MaxValue), l.Sum(x => x.I.Balance), oldest.I?.Id, oldest.JobNo);
        }
        var ages = open.Where(x => x.i.Kind == InvoiceKind.Insurer).GroupBy(x => x.Insurer ?? "Insurer").Select(g => Row(g.Key, g.Select(x => (x.i, x.JobNo)))).OrderByDescending(r => r.Total).ToList();
        var customers = open.Where(x => x.i.Kind == InvoiceKind.Customer).ToList();
        if (customers.Count > 0) ages.Add(Row("Private customers", customers.Select(x => (x.i, x.JobNo))));
        var totals = Row("Total owed to us", open.Select(x => (x.i, x.JobNo)));
        var bills = await db.SupplierBills.AsNoTracking().Include(b => b.Supplier).Where(b => b.CancelledAt == null && b.Total > b.Paid).ToListAsync(ct);
        var suppliers = bills.GroupBy(b => b.Supplier!.Name).Select(g => new OweRow(g.Key, g.Min(b => b.DueDate), g.Sum(b => b.Total - b.Paid), null)).OrderBy(r => r.Due ?? today).ToList();
        var workers = (await new MoneyService(db, clock).WorkerBalancesAsync(ct)).Values.ToList();
        var rows = new List<OweRow>(suppliers);
        if (workers.Count > 0) rows.Add(new OweRow("Worker balances", null, workers.Sum(), $"{workers.Count} {(workers.Count == 1 ? "worker" : "workers")}"));
        var in14 = await db.Receipts.AsNoTracking().Where(r => r.ChequeState == ChequeState.InHand && r.ChequeDate <= today.AddDays(14)).SumAsync(r => r.Amount, ct);
        var out14 = bills.Where(b => b.DueDate <= today.AddDays(14)).Sum(b => b.Total - b.Paid);
        var over60 = open.Where(x => today.DayNumber - x.i.Date.DayNumber > 60).OrderBy(x => x.i.Date).FirstOrDefault();
        return new OutstandingView(totals.Total, open.Where(x => x.i.Kind == InvoiceKind.Insurer).Sum(x => x.i.Balance), customers.Sum(x => x.i.Balance),
            rows.Sum(r => r.Amount), suppliers.Sum(s => s.Amount), workers.Sum(), in14, out14, ages, totals, rows,
            over60 is null ? null : $"{over60.Insurer ?? "A customer"}, {over60.i.Balance:N0} over 60 days. Job {over60.JobNo}, {over60.i.Number}.");
    }

    public async Task<CashFlowView> CashFlowAsync(Actor actor, string? range, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.MoneyView);
        var p = PeriodOf(range);
        var legs = await LegsAsync(p.From, p.To, ct);
        var cashLegs = legs.Where(l => l.Account is Ledger.Cash or Ledger.Bank).ToList();
        var opening = await BalanceAsync(Ledger.Cash, p.From, ct) + await BalanceAsync(Ledger.Bank, p.From, ct);
        var cash = await BalanceAsync(Ledger.Cash, null, ct);
        var bank = await BalanceAsync(Ledger.Bank, null, ct);
        decimal In(Func<Leg, bool> f) => cashLegs.Where(f).Sum(l => l.Debit);
        decimal Out(Func<Leg, bool> f) => cashLegs.Where(f).Sum(l => l.Credit);
        // Money in is split by who paid: receipts (or banked cheques) against insurer invoices, and the rest from customers.
        var insurerReceiptIds = (await db.Receipts.AsNoTracking().Where(r => r.InvoiceId != null)
            .Join(db.Invoices.Where(i => i.Kind == InvoiceKind.Insurer), r => r.InvoiceId, i => i.Id, (r, i) => r.Id).ToListAsync(ct)).ToHashSet();
        var moneyIn = In(l => l.Source is "receipt" or "cheque_deposit");
        var insurersIn = In(l => l.Source is "receipt" or "cheque_deposit" && insurerReceiptIds.Contains(l.SourceId));
        var suppliersOut = Out(l => l.Source == "supplier_payment");
        var expenseLegs = await db.Expenses.AsNoTracking().Where(e => e.Date >= p.From && e.Date <= p.To).ToListAsync(ct);
        var workersOut = expenseLegs.Where(e => e.Kind != ExpenseKind.Expense).Sum(e => e.Amount);
        var expensesOut = expenseLegs.Where(e => e.Kind == ExpenseKind.Expense).Sum(e => e.Amount);
        // Cash banked or drawn moves money between the two places only. Owner's money is shown on its own line.
        var moneyOut = Out(l => l.Source != "cash_move");
        var ownerNet = cashLegs.Where(l => l.Source == "cash_move").Sum(l => l.Debit - l.Credit);
        var days = Enumerable.Range(0, p.To.DayNumber - p.From.DayNumber + 1).Select(i => p.From.AddDays(i))
            .Select(d => new CashDay(d, cashLegs.Where(l => l.Date == d && l.Source is not ("cheque_bounce" or "cash_move")).Sum(l => l.Debit),
                cashLegs.Where(l => l.Date == d && l.Source != "cash_move").Sum(l => l.Credit))).ToList();
        var cheques = await db.Receipts.AsNoTracking().Where(r => r.ChequeState == ChequeState.InHand)
            .Join(db.Jobs, r => r.JobId, j => j.Id, (r, j) => new { r, j.JobNo, Insurer = db.Invoices.Where(i => i.Id == r.InvoiceId).Select(i => db.Insurers.Where(x => x.Id == i.InsurerId).Select(x => x.Name).FirstOrDefault()).FirstOrDefault() ?? (j.Insurer != null ? j.Insurer.Name : null), Customer = j.Customer!.Name })
            .OrderBy(x => x.r.ChequeDate).ToListAsync(ct);
        var inv = await db.Invoices.AsNoTracking().Where(i => cheques.Select(c => c.r.InvoiceId).Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.Kind, ct);
        return new CashFlowView(p, cash + bank, opening, moneyIn, insurersIn, moneyIn - insurersIn, moneyOut, suppliersOut, workersOut, expensesOut,
            opening + cashLegs.Sum(l => l.Debit - l.Credit), cash, bank, cheques.Sum(c => c.r.Amount), days,
            cheques.Select(c => new ChequeRow(c.r.Id, c.r.Version, c.r.InvoiceId is { } i && inv.GetValueOrDefault(i) == InvoiceKind.Insurer ? c.Insurer ?? "Insurer" : c.Customer,
                c.r.ChequeNo, c.r.ChequeBank, c.r.ChequeDate, c.r.Amount, c.JobNo)).ToList(), ownerNet);
    }

    private static readonly int[] JobCosts = [Ledger.PartsCost, Ledger.MaterialsCost, Ledger.LabourCost, Ledger.Discounts];

    public async Task<ProfitView> ProfitAsync(Actor actor, DateOnly? month, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.ProfitView);
        var p = PeriodOf(null, month ?? LocalTime.Today(clock));
        var legs = await LegsAsync(p.From, p.To, ct);
        decimal Net(int account) => legs.Where(l => l.Account == account).Sum(l => l.Credit - l.Debit);
        var labourIncome = Net(Ledger.RepairIncome);
        var partsIncome = Net(Ledger.PartsIncome);
        var lines = new List<MoneyLine>
        {
            new("Labour and paint income", labourIncome), new("Parts sales", partsIncome),
            new("Parts used", Net(Ledger.PartsCost)), new("Materials and paint used", Net(Ledger.MaterialsCost)),
            new("Job and panel pay", Net(Ledger.LabourCost)), new("Discounts and credit notes", Net(Ledger.Discounts)),
        };
        var gross = lines.Sum(l => l.Amount);
        var deductions = Net(Ledger.InsurerDeductions);
        var after = new List<MoneyLine> { new("Insurer deductions", deductions), new("Daily expenses", Net(Ledger.GeneralExpenses)), new("Salaries", Net(Ledger.Salaries)) };
        var invoices = await db.Invoices.AsNoTracking().Where(i => i.Date >= p.From && i.Date <= p.To).ToListAsync(ct);
        var months = new List<(string, decimal)>();
        for (var i = 5; i >= 0; i--)
        {
            var m = p.From.AddMonths(-i);
            var ml = await LegsAsync(m, m.AddMonths(1).AddDays(-1), ct);
            months.Add((m.ToString("MMM"), ml.Where(l => l.Account >= 4000).Sum(l => l.Credit - l.Debit)));
        }
        // Gross profit per job: income and job costs posted against the job, for jobs invoiced this month.
        // Repaints are never invoiced; one counts in the month its costing sheet was locked, as a loss.
        var fromUtc = new DateTimeOffset(p.From.ToDateTime(TimeOnly.MinValue), LocalTime.Offset).ToUniversalTime();
        var toUtc = new DateTimeOffset(p.To.AddDays(1).ToDateTime(TimeOnly.MinValue), LocalTime.Offset).ToUniversalTime();
        var repaints = await db.CostingSheets.AsNoTracking().Where(c => c.AllocatedAt >= fromUtc && c.AllocatedAt < toUtc)
            .Join(db.Jobs.Where(j => j.JobType == JobType.Repaint), c => c.JobId, j => j.Id, (c, j) => j.Id).ToListAsync(ct);
        var jobIds = invoices.Select(i => i.JobId).Concat(repaints).Distinct().ToList();
        var jobs = await db.Jobs.AsNoTracking().Where(j => jobIds.Contains(j.Id)).Select(j => new { j.Id, j.JobType, Insurer = j.Insurer != null ? j.Insurer.Name : null }).ToListAsync(ct);
        var jobLegs = await db.Journal.AsNoTracking().Where(e => e.JobId != null && jobIds.Contains(e.JobId.Value))
            .SelectMany(e => e.Lines.Select(l => new { JobId = e.JobId!.Value, l.AccountCode, l.Debit, l.Credit })).ToListAsync(ct);
        var perJob = jobs.Select(j =>
        {
            var l = jobLegs.Where(x => x.JobId == j.Id).ToList();
            var income = l.Where(x => x.AccountCode is Ledger.RepairIncome or Ledger.PartsIncome).Sum(x => x.Credit - x.Debit);
            var cost = l.Where(x => JobCosts.Contains(x.AccountCode)).Sum(x => x.Debit - x.Credit);
            return (j.JobType, j.Insurer, Income: income, Gross: income - cost);
        }).ToList();
        var byType = Enum.GetValues<JobType>().Select(t => (t switch { JobType.Insurance => "Insurance", JobType.Personal => "Personal body and paint", JobType.Repaint => "Repaints (loss)", _ => "Mechanical" },
            perJob.Count(x => x.JobType == t), perJob.Where(x => x.JobType == t).Sum(x => x.Gross))).ToList();
        var byInsurer = perJob.Where(x => x.Insurer != null).GroupBy(x => x.Insurer!)
            .Select(g => (g.Key, g.Count(), g.Sum(x => x.Income) > 0 ? Math.Round(100m * g.Sum(x => x.Gross) / g.Sum(x => x.Income), 1) : 0m)).OrderByDescending(x => x.Item3).ToList();
        var partsCost = -Net(Ledger.PartsCost);
        return new ProfitView(p, gross + after.Sum(a => a.Amount), labourIncome + partsIncome, jobIds.Count, partsIncome - partsCost, partsIncome,
            -deductions, await db.InsurerDeductions.CountAsync(d => d.Date >= p.From && d.Date <= p.To && !d.CustomerPays, ct), [.. lines, .. after], gross, months, byType, byInsurer);
    }

    public async Task<MoneyKpis> KpisAsync(CancellationToken ct = default, DateOnly? from = null, DateOnly? to = null)
    {
        var today = LocalTime.Today(clock);
        var filtered = from is not null || to is not null;
        var f = from ?? today.AddYears(-20);
        var t = to ?? today;
        if (t < f) (f, t) = (t, f);
        // Money collected: a set off against what the garage owed the customer moves no money, so it is left out.
        var receipts = filtered ? await db.Receipts.AsNoTracking().Where(r => r.Date >= f && r.Date <= t && r.Method != ReceiptMethod.SetOff).ToListAsync(ct)
                                : await db.Receipts.AsNoTracking().Where(r => r.Date == today && r.Method != ReceiptMethod.SetOff).ToListAsync(ct);
        var open = await db.Invoices.AsNoTracking().Where(i => i.Kind == InvoiceKind.Insurer && i.Total > i.Received + i.Deducted + i.Credited).ToListAsync(ct);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var month = filtered ? await db.Invoices.AsNoTracking().Where(i => i.Date >= f && i.Date <= t).ToListAsync(ct)
                             : await db.Invoices.AsNoTracking().Where(i => i.Date >= monthStart).ToListAsync(ct);
        var start = new DateTimeOffset(f.ToDateTime(TimeOnly.MinValue), LocalTime.Offset);
        var end = new DateTimeOffset(t.AddDays(1).ToDateTime(TimeOnly.MinValue), LocalTime.Offset);
        var jobsIn = filtered ? await db.Jobs.CountAsync(j => j.VehicleInAt >= start && j.VehicleInAt < end, ct) : 0;
        var jobsDone = filtered ? await db.WorkSections.Where(s => s.DoneAt != null).GroupBy(s => s.JobId)
            .Where(g => g.All(s => s.DoneAt != null) && g.Max(s => s.DoneAt) >= start && g.Max(s => s.DoneAt) < end).CountAsync(ct) : 0;
        return new MoneyKpis(receipts.Sum(r => r.Amount), receipts.Where(r => r.Method == ReceiptMethod.Cash).Sum(r => r.Amount),
            receipts.Where(r => r.Method is ReceiptMethod.Bank or ReceiptMethod.Card).Sum(r => r.Amount), receipts.Where(r => r.Method == ReceiptMethod.Cheque).Sum(r => r.Amount),
            open.Sum(i => i.Balance), open.Count, open.Where(i => today.DayNumber - i.Date.DayNumber > 60).Sum(i => i.Balance), month.Sum(i => i.Total), month.Count,
            filtered ? f : null, filtered ? t : null, jobsIn, jobsDone);
    }
}

/// <summary>A worker's pay. Deducted is repaint cost taken from his pay in the period; ToRecover is what is still to come off.</summary>
/// <summary>Advances: paid this month as advances. AdvanceOpen: advances not yet taken off his pay.</summary>
public sealed record WorkerPayRow(long EmployeeId, string Name, Trade Trade, bool IsActive, int Jobs, decimal Earned, decimal Paid, decimal Salary, decimal Balance,
    decimal Deducted = 0, decimal ToRecover = 0, PayBasis PayBasis = PayBasis.PerJob, decimal Advances = 0, decimal AdvanceOpen = 0);
public sealed record WeekPaid(DateOnly From, DateOnly To, decimal Amount);
public sealed record WorkerPayView(Period Period, decimal Earned, decimal Paid, decimal Salaries, decimal Balance, int Workers, IReadOnlyList<WorkerPayRow> Rows, IReadOnlyList<WeekPaid> Weeks);

public static class WorkerPay
{
    /// <summary>
    /// Job and panel pay earned in a month, what was paid out in that month, and what is still owed.
    /// Earned comes from the costing sheets, paid from Expenses. Balance is everything earned and not yet paid, whatever the month.
    /// </summary>
    public static async Task<WorkerPayView> MonthAsync(WorkshopDb db, IClock clock, Actor actor, DateOnly? month, CancellationToken ct = default)
    {
        Permissions.RequireAny(actor, Permission.MoneyView, Permission.JobAmountsSet);
        var today = LocalTime.Today(clock);
        var m = month ?? today;
        var first = new DateOnly(m.Year, m.Month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        var period = new Period(first, last, first.ToString("MMMM yyyy"));
        var from = new DateTimeOffset(first.ToDateTime(TimeOnly.MinValue), LocalTime.Offset).ToUniversalTime();
        var to = new DateTimeOffset(last.AddDays(1).ToDateTime(TimeOnly.MinValue), LocalTime.Offset).ToUniversalTime();

        var earned = await db.WorkerEarnings.AsNoTracking().Where(e => e.At >= from && e.At < to)
            .GroupBy(e => e.EmployeeId).Select(g => new { g.Key, Amount = g.Sum(e => e.Amount), Jobs = g.Select(e => e.JobId).Distinct().Count() })
            .ToDictionaryAsync(x => x.Key, ct);
        var balances = await db.WorkerEarnings.AsNoTracking().Where(e => e.Amount > e.Paid).GroupBy(e => e.EmployeeId)
            .Select(g => new { g.Key, Due = g.Sum(e => e.Amount - e.Paid) }).ToDictionaryAsync(x => x.Key, x => x.Due, ct);
        var payouts = await db.Expenses.AsNoTracking().Where(e => e.Kind != ExpenseKind.Expense && e.EmployeeId != null && e.Date >= first && e.Date <= last).ToListAsync(ct);
        var staff = await db.Employees.AsNoTracking().OrderBy(e => e.Name).ToListAsync(ct);
        var deductedIds = await db.Journal.AsNoTracking().Where(j => j.Source == "worker_deduction" && j.Date >= first && j.Date <= last).Select(j => new { j.SourceId, j.Lines.First(l => l.Debit > 0).Debit }).ToListAsync(ct);
        var dIds = deductedIds.Select(x => x.SourceId).Distinct().ToList();
        var dOwner = await db.WorkerDeductions.AsNoTracking().Where(d => dIds.Contains(d.Id)).ToDictionaryAsync(d => d.Id, d => d.EmployeeId, ct);
        var deducted = deductedIds.GroupBy(x => dOwner[x.SourceId]).ToDictionary(g => g.Key, g => g.Sum(x => x.Debit));
        var toRecover = await db.WorkerDeductions.AsNoTracking().Where(d => d.WrittenOffAt == null && d.Recovered < d.Amount).GroupBy(d => d.EmployeeId)
            .Select(g => new { g.Key, Rest = g.Sum(d => d.Amount - d.Recovered) }).ToDictionaryAsync(x => x.Key, x => x.Rest, ct);

        var advanceOpen = await db.WorkerAdvances.AsNoTracking().Where(a => a.Recovered < a.Amount).GroupBy(a => a.EmployeeId)
            .Select(g => new { g.Key, Open = g.Sum(a => a.Amount - a.Recovered) }).ToDictionaryAsync(x => x.Key, x => x.Open, ct);
        // A salary partly paid by an advance taken off is the whole salary for the month.
        var salaryOff = await db.Journal.AsNoTracking().Where(j => j.Source == "advance_setoff_salary" && j.Date >= first && j.Date <= last)
            .Join(db.Expenses, j => j.SourceId, x => x.Id, (j, x) => new { x.EmployeeId, Amount = j.Lines.Sum(l => l.Debit) }).ToListAsync(ct);
        var rows = staff.Select(s =>
        {
            var e = earned.GetValueOrDefault(s.Id);
            var mine = payouts.Where(p => p.EmployeeId == s.Id).ToList();
            return new WorkerPayRow(s.Id, s.Name, s.Trade, s.IsActive, e?.Jobs ?? 0, e?.Amount ?? 0,
                mine.Where(p => p.Kind == ExpenseKind.Worker).Sum(p => p.Amount),
                mine.Where(p => p.Kind == ExpenseKind.Salary).Sum(p => p.Amount) + salaryOff.Where(x => x.EmployeeId == s.Id).Sum(x => x.Amount),
                balances.GetValueOrDefault(s.Id), deducted.GetValueOrDefault(s.Id), toRecover.GetValueOrDefault(s.Id),
                s.PayBasis, mine.Where(p => p.Kind == ExpenseKind.Advance).Sum(p => p.Amount), advanceOpen.GetValueOrDefault(s.Id));
        }).Where(r => r.IsActive || r.Earned != 0 || r.Paid != 0 || r.Salary != 0 || r.Balance != 0 || r.ToRecover != 0 || r.Advances != 0 || r.AdvanceOpen != 0).ToList();

        // Weeks run Monday to Sunday, cut at the month edges.
        var weeks = new List<WeekPaid>();
        for (var d = first; d <= last;)
        {
            var end = d.AddDays(((int)DayOfWeek.Sunday - (int)d.DayOfWeek + 7) % 7);
            if (end > last) end = last;
            var start = d;
            weeks.Add(new WeekPaid(start, end, payouts.Where(p => p.Kind == ExpenseKind.Worker && p.Date >= start && p.Date <= end).Sum(p => p.Amount)));
            d = end.AddDays(1);
        }

        return new WorkerPayView(period, rows.Sum(r => r.Earned), rows.Sum(r => r.Paid), rows.Sum(r => r.Salary), rows.Sum(r => r.Balance),
            rows.Count(r => r.Earned != 0 || r.Balance != 0), rows, weeks);
    }
}
