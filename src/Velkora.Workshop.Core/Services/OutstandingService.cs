using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

/// <summary>
/// One invoice still owed to the garage. Party is who pays it: the insurer, the customer, or whoever the customer's bill
/// goes to. PartPaid: some has come in already.
/// </summary>
public sealed record ReceivableRow(long InvoiceId, string Number, long JobId, string JobNo, DateOnly JobMonth, string Province, string PlateNo, string Model,
    DateOnly? AccidentDate, string Party, string PartyKind, bool Mechanical, decimal Total, decimal Received, decimal Balance, bool PartPaid, string Note, int Days);

/// <summary>A shop bill for a job's spare parts not fully paid. OnCheque: paid by a cheque not cleared yet.</summary>
public sealed record PartPayableRow(long BillId, string BillNo, long JobId, string JobNo, DateOnly BillDate, string Supplier, string PlateNo, string Model, string Insurer,
    decimal Total, decimal Paid, decimal Owed, decimal OnCheque, DateOnly? Due);

/// <summary>What is owed to one stores supplier, by the month of the bill (same order as Months).</summary>
public sealed record MaterialSupplierRow(string Supplier, IReadOnlyList<decimal> Owed, decimal Earlier, decimal Total);

public sealed record CommissionRow(long JobId, string JobNo, string PlateNo, string Agent, decimal Agreed, decimal Paid, decimal Owed);

/// <summary>
/// The outstanding report the garage keeps: what it has to receive (insurers, customers, bill to parties), what it has to pay
/// (spare parts by job and shop, stores materials by shop and month, agents' commission, workers), and the cheques written to
/// shops still to be paid by the bank. Every figure comes from the invoices, bills and payments themselves.
/// </summary>
public sealed record OutstandingDetail(DateOnly AsOf,
    decimal FromInsurers, decimal FromCustomers, decimal ToReceive, decimal PartsOwed, decimal MaterialsOwed, decimal CommissionOwed, decimal WorkersOwed,
    decimal ChequesToClear, decimal ToPay,
    IReadOnlyList<ReceivableRow> Receivables, IReadOnlyList<PartPayableRow> Parts, IReadOnlyList<DateOnly> Months, IReadOnlyList<MaterialSupplierRow> Materials,
    IReadOnlyList<decimal> MaterialsBoughtByMonth, IReadOnlyList<decimal> MaterialsOwedByMonth, IReadOnlyList<WrittenCheque> Cheques, IReadOnlyList<CommissionRow> Commissions);

public sealed class OutstandingService(WorkshopDb db, IClock clock)
{
    public async Task<OutstandingDetail> GetAsync(Actor actor, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.MoneyView);
        var today = LocalTime.Today(clock);

        // To receive: every invoice with a balance.
        var open = await db.Invoices.AsNoTracking().Include(i => i.Lines).Where(i => i.Total > i.Received + i.Deducted + i.Credited).OrderBy(i => i.Date).ThenBy(i => i.Id).ToListAsync(ct);
        var jobIds = open.Select(i => i.JobId).Distinct().ToList();
        var jobs = await db.Jobs.AsNoTracking().Include(j => j.Vehicle).Include(j => j.Customer).Include(j => j.Estimates).Where(j => jobIds.Contains(j.Id)).ToDictionaryAsync(j => j.Id, ct);
        var insurers = await db.Insurers.AsNoTracking().ToDictionaryAsync(i => i.Id, i => i.Name, ct);
        var receivables = open.Select(i =>
        {
            var j = jobs[i.JobId];
            var party = i.Kind == InvoiceKind.Insurer ? (i.InsurerId is { } iid ? insurers.GetValueOrDefault(iid, "Insurer") : "Insurer")
                : j.BillTo.Length > 0 ? j.BillTo : j.Customer!.Name;
            var kind = i.Kind == InvoiceKind.Insurer ? "Insurer" : j.BillTo.Length > 0 ? "Bill to" : "Customer";
            var head = i.ClaimEstimateId is { } ce ? j.Estimates.FirstOrDefault(e => e.Id == ce) : null;
            var accident = head is { Number: > 0 } ? head.AccidentDate : j.AccidentDate;
            var note = i.Kind == InvoiceKind.Insurer ? (head is { Number: > 0 } ? head.ClaimNo : j.ClaimNo)
                : i.Lines.Count == 1 ? i.Lines[0].Description : i.Lines.Any(l => l.Description.Contains("OWNER'S ACCOUNT")) ? "OWNER'S ACCOUNT SHARE" : "";
            var local = LocalTime.ToLocal(j.VehicleInAt);
            return new ReceivableRow(i.Id, i.Number, j.Id, j.JobNo, new DateOnly(local.Year, local.Month, 1), j.Vehicle!.Province, j.Vehicle.PlateNo, j.Vehicle.Model,
                accident, party, kind, WorkTasks.IsMechanicalJob(j), i.Total, i.Received, i.Balance, i.Received + i.Credited > 0, note, today.DayNumber - i.Date.DayNumber);
        }).ToList();

        // Cheques written to shops that the bank has not paid yet.
        var cheques = await new PurchasingService(db, clock).ChequesWrittenAsync(actor, true, ct);
        var chequeByBill = await db.SupplierPayments.AsNoTracking().Where(p => p.Method == PayMethod.Cheque && p.ChequeState == SupplierChequeState.Written)
            .GroupBy(p => p.BillId).Select(g => new { g.Key, Amount = g.Sum(p => p.Amount) }).ToDictionaryAsync(x => x.Key, x => x.Amount, ct);

        // To pay: shop bills. A bill for a job is spare parts; one with no job is stores materials.
        var bills = await db.SupplierBills.AsNoTracking().Include(b => b.Supplier).Where(b => b.CancelledAt == null && b.Total > b.Paid).OrderBy(b => b.BillDate).ToListAsync(ct);
        var partJobIds = bills.Where(b => b.JobId != null).Select(b => b.JobId!.Value).Distinct().ToList();
        var partJobs = await db.Jobs.AsNoTracking().Include(j => j.Vehicle).Where(j => partJobIds.Contains(j.Id))
            .Select(j => new { j.Id, j.JobNo, j.Vehicle!.PlateNo, j.Vehicle.Model, Insurer = j.Insurer != null ? j.Insurer.Name : "" }).ToDictionaryAsync(j => j.Id, ct);
        var parts = bills.Where(b => b.JobId != null).Select(b =>
        {
            var j = partJobs[b.JobId!.Value];
            return new PartPayableRow(b.Id, b.BillNo, j.Id, j.JobNo, b.BillDate, b.Supplier!.Name, j.PlateNo, j.Model, j.Insurer, b.Total, b.Paid, b.Total - b.Paid,
                chequeByBill.GetValueOrDefault(b.Id), b.DueDate);
        }).ToList();

        // Stores materials by shop and month: the last six months, and anything older in one column.
        var thisMonth = new DateOnly(today.Year, today.Month, 1);
        var months = Enumerable.Range(0, 6).Select(k => thisMonth.AddMonths(k - 5)).ToList();
        int Slot(DateOnly d) => months.FindIndex(m => d >= m && d < m.AddMonths(1));
        var materialBills = bills.Where(b => b.JobId == null).ToList();
        var materials = materialBills.GroupBy(b => b.Supplier!.Name).Select(g =>
        {
            var byMonth = months.Select((_, k) => g.Where(b => Slot(b.BillDate) == k).Sum(b => b.Total - b.Paid)).ToList();
            var earlier = g.Where(b => b.BillDate < months[0]).Sum(b => b.Total - b.Paid);
            return new MaterialSupplierRow(g.Key, byMonth, earlier, g.Sum(b => b.Total - b.Paid));
        }).OrderByDescending(r => r.Total).ToList();
        var bought = await db.SupplierBills.AsNoTracking().Where(b => b.CancelledAt == null && b.JobId == null && b.BillDate >= months[0])
            .Select(b => new { b.BillDate, b.Total }).ToListAsync(ct);
        var boughtByMonth = months.Select((_, k) => bought.Where(b => Slot(b.BillDate) == k).Sum(b => b.Total)).ToList();
        var owedByMonth = months.Select((_, k) => materials.Sum(r => r.Owed[k])).ToList();

        // Agents' commission agreed on a job, less what has been paid as Commission on that job.
        var agreed = await db.Jobs.AsNoTracking().Where(j => j.AgentCommission > 0 && j.DeletedAt == null && j.Status != JobStatus.Cancelled)
            .Select(j => new { j.Id, j.JobNo, j.Vehicle!.PlateNo, j.AgentName, Agreed = j.AgentCommission!.Value }).ToListAsync(ct);
        var agreedIds = agreed.Select(a => a.Id).ToList();
        var paidCommission = await db.Expenses.AsNoTracking().Where(e => e.JobId != null && agreedIds.Contains(e.JobId.Value) && e.Category == JobFinanceService.CommissionCategory)
            .GroupBy(e => e.JobId!.Value).Select(g => new { g.Key, Paid = g.Sum(e => e.Amount) }).ToDictionaryAsync(x => x.Key, x => x.Paid, ct);
        var commissions = agreed.Select(a => new CommissionRow(a.Id, a.JobNo, a.PlateNo, a.AgentName, a.Agreed, paidCommission.GetValueOrDefault(a.Id),
            Math.Max(0, a.Agreed - paidCommission.GetValueOrDefault(a.Id)))).Where(c => c.Owed > 0).OrderBy(c => c.Agent).ThenBy(c => c.JobNo).ToList();

        var workers = (await new MoneyService(db, clock).WorkerBalancesAsync(ct)).Values.Sum();
        var fromInsurers = receivables.Where(r => r.PartyKind == "Insurer").Sum(r => r.Balance);
        var fromCustomers = receivables.Sum(r => r.Balance) - fromInsurers;
        var partsOwed = parts.Sum(p => p.Owed);
        var materialsOwed = materials.Sum(m => m.Total);
        var commissionOwed = commissions.Sum(c => c.Owed);
        var chequesToClear = cheques.Sum(c => c.Amount);
        return new OutstandingDetail(today, fromInsurers, fromCustomers, fromInsurers + fromCustomers, partsOwed, materialsOwed, commissionOwed, workers, chequesToClear,
            partsOwed + materialsOwed + commissionOwed + workers + chequesToClear,
            receivables, parts, months, materials, boughtByMonth, owedByMonth, cheques.OrderBy(c => c.ChequeDate).ToList(), commissions);
    }
}
