using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

/// <summary>
/// One bill of the job (a claim, or the customer's own work) with what was approved on it and its share of the job's real
/// cost. Parts go to the bill of the line they were bought for; labour by what was entered per bill; materials, outside work
/// and expenses by the panels painted on each bill (by approved value when nothing was painted). The bills add up to the job.
/// </summary>
public sealed record BillProfit(string Bill, long? BillId, decimal Panels, decimal Approved, decimal Labour, decimal Materials, decimal Parts,
    decimal Expenses, decimal Cost, decimal Profit, decimal MarginPercent);

public sealed record JobExpenseLine(DateOnly Date, string Category, string Description, string PaidTo, decimal Amount, JobCharge? Charge, decimal? BillPrice);

/// <summary>
/// Everything about one job's money in one place: what was estimated, what the assessor approved (by section and by who
/// pays), what it actually cost (labour, materials, parts, expenses, commission), what was billed and collected, and the profit.
/// Approved amounts come from the estimate calculator; costs, billing and payments come from the posted journal and the
/// records behind it. The Finance job view and the JOB DETAILS Excel export both read this, so they always agree.
/// </summary>
public sealed record JobFinance(
    long JobId, string JobNo, JobType JobType, IReadOnlyList<JobCategory> Categories, JobStatus Status, string Stage,
    DateTimeOffset InAt, DateTimeOffset? OutAt, string Province, string PlateNo, string Make, string Model, string Customer,
    string Insurers, string Advisor, string Denters, string Painters, int PaintedPanels, int TouchUps,
    // Estimated and approved (sale side)
    decimal Estimated, decimal ApprovedTotal, decimal ApprovedInsurer, decimal ApprovedCustomer, decimal ApprovedOnSupplementaries, int PendingLines,
    bool WorkBeforeApproval,
    decimal DentingInsurance, decimal ConsumablesInsurance, decimal DentingPersonal, decimal PaintingInsurance, decimal PaintingPersonal,
    decimal MechanicalApproved, decimal PartsApproved,
    // Actual cost
    decimal DentingLabour, decimal PaintingLabour, decimal MechanicalLabour, decimal OtherLabour, decimal LabourTotal,
    decimal PaintMaterials, decimal DentingMaterials, decimal ConsumablesCost, decimal MaterialsTotal, decimal PartsCost,
    decimal JobExpenses, decimal Commission, string CommissionTo, IReadOnlyList<JobExpenseLine> Expenses, decimal CostTotal,
    decimal RepaintLoss, IReadOnlyList<string> RepaintJobs,
    // Billing and collection
    decimal Charges, decimal InsurerInvoiced, decimal CustomerInvoiced, decimal Invoiced, decimal Deductions, decimal Discounts,
    decimal ReceivedCash, decimal ReceivedCheque, decimal ReceivedBank, decimal Received, decimal Outstanding, bool Billed,
    // Result
    decimal Revenue, bool RevenueIsEstimate, decimal Profit, decimal MarginPercent, decimal ProfitAfterRepaints,
    decimal LabourMargin, decimal PartsMargin, IReadOnlyList<BillProfit>? Bills = null);

public sealed class JobFinanceService(WorkshopDb db)
{
    public const string CommissionCategory = "Commission";

    public async Task<JobFinance> GetAsync(Actor actor, long jobId, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.ProfitView);
        if (!await db.Jobs.AnyAsync(j => j.Id == jobId, ct)) throw new NotFoundException("Job not found.");
        return (await BuildAsync([jobId], ct)).Single();
    }

    /// <summary>Jobs that were in the garage at any time in the period: came in on or before its end, and not finished before its start.</summary>
    public async Task<IReadOnlyList<JobFinance>> ForPeriodAsync(Actor actor, DateOnly from, DateOnly to, bool repaints, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.ProfitView);
        if (to < from) throw new BusinessRuleException("to", "The end date is before the start date.");
        if (to.DayNumber - from.DayNumber > 400) throw new BusinessRuleException("to", "Choose a period of up to a year.");
        var end = new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), LocalTime.Offset).ToUniversalTime();
        var ids = await db.Jobs.AsNoTracking()
            .Where(j => j.VehicleInAt < end && j.Status != JobStatus.Cancelled && (repaints ? j.JobType == JobType.Repaint : j.JobType != JobType.Repaint))
            .OrderBy(j => j.VehicleInAt).Select(j => j.Id).ToListAsync(ct);
        var all = await BuildAsync(ids, ct);
        return all.Where(f => f.OutAt is null || DateOnly.FromDateTime(LocalTime.ToLocal(f.OutAt.Value).DateTime) >= from).ToList();
    }

    private async Task<List<JobFinance>> BuildAsync(IReadOnlyList<long> ids, CancellationToken ct)
    {
        if (ids.Count == 0) return [];
        var jobs = await db.Jobs.AsNoTracking().Where(j => ids.Contains(j.Id))
            .Include(j => j.Customer).Include(j => j.Vehicle).Include(j => j.Insurer).Include(j => j.Panels)
            .Include(j => j.Estimates).ThenInclude(e => e.Lines)
            .Include(j => j.Estimates).ThenInclude(e => e.Revisions).ThenInclude(r => r.Decisions)
            .Include(j => j.Estimates).ThenInclude(e => e.Revisions).ThenInclude(r => r.Groups)
            .AsSplitQuery().ToListAsync(ct);
        var pct = (await db.Profile.AsNoTracking().FirstOrDefaultAsync(ct))?.DefaultCustomerPercent ?? 50m;
        var insurers = await db.Insurers.AsNoTracking().ToDictionaryAsync(i => i.Id, i => i.Name, ct);
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        var prices = await PartPrices.LoadAsync(db, ids, ct);
        var materialCharges = await Materials.LoadAsync(db, ids, ct);
        // Once the materials are on the customer's bill, the bill is the figure: a later price change doesn't move it.
        var billedMaterials = await db.InvoiceLines.AsNoTracking().Where(l => l.Estimate == MoneyService.MaterialsLabel)
            .Join(db.Invoices.Where(i => ids.Contains(i.JobId) && i.Kind == InvoiceKind.Customer), l => l.InvoiceId, i => i.Id, (l, i) => new { i.JobId, l.Amount })
            .GroupBy(x => x.JobId).Select(g => new { g.Key, Amount = g.Sum(x => x.Amount) }).ToDictionaryAsync(x => x.Key, x => x.Amount, ct);
        var sections = await db.WorkSections.AsNoTracking().Include(s => s.Assignments).ThenInclude(a => a.Employee)
            .Where(s => ids.Contains(s.JobId)).ToListAsync(ct);
        var earnings = await db.WorkerEarnings.AsNoTracking().Where(e => ids.Contains(e.JobId)).ToListAsync(ct);
        var expenses = await db.Expenses.AsNoTracking().Where(e => e.JobId != null && ids.Contains(e.JobId.Value)).OrderBy(e => e.Date).ToListAsync(ct);
        var invoices = await db.Invoices.AsNoTracking().Where(i => ids.Contains(i.JobId)).ToListAsync(ct);
        var receipts = await db.Receipts.AsNoTracking().Where(r => ids.Contains(r.JobId) && r.ChequeState != ChequeState.Bounced).ToListAsync(ct);
        var garageRate = (await db.Profile.AsNoTracking().FirstOrDefaultAsync(ct))?.PaintRatePerPanel ?? 2500m;
        var counts = await db.PaintPanelCounts.AsNoTracking().Where(c => ids.Contains(c.JobId)).ToListAsync(ct);
        var labourLines = await db.LabourLines.AsNoTracking().Where(l => ids.Contains(l.JobId)).ToListAsync(ct);
        var partLines = await db.SupplierBillLines.AsNoTracking().Where(l => l.LineId != null)
            .Join(db.SupplierBills.Where(b => b.JobId != null && ids.Contains(b.JobId.Value) && b.CancelledAt == null), l => l.BillId, b => b.Id,
                (l, b) => new { JobId = b.JobId!.Value, LineId = l.LineId!.Value, l.Amount }).ToListAsync(ct);
        var closedAt = await db.Audit.AsNoTracking().Where(a => a.JobId != null && ids.Contains(a.JobId.Value) && a.Action == "status_closed")
            .GroupBy(a => a.JobId!.Value).Select(g => new { JobId = g.Key, At = g.Max(a => a.At) }).ToDictionaryAsync(x => x.JobId, x => x.At, ct);

        // Posted costs and income for these jobs, and for their repaints.
        var repaintJobs = await db.Jobs.AsNoTracking().Where(j => j.RepaintOfJobId != null && ids.Contains(j.RepaintOfJobId.Value) && j.Status != JobStatus.Cancelled)
            .Select(j => new { j.Id, j.JobNo, Of = j.RepaintOfJobId!.Value }).ToListAsync(ct);
        var ledgerJobs = ids.Concat(repaintJobs.Select(r => r.Id)).ToList();
        var lines = await db.Journal.AsNoTracking().Where(e => e.JobId != null && ledgerJobs.Contains(e.JobId.Value))
            .SelectMany(e => e.Lines.Select(l => new { JobId = e.JobId!.Value, e.Source, e.SourceId, l.AccountCode, l.Debit, l.Credit })).ToListAsync(ct);
        // A reversal is classified like the entry it reverses.
        var reversed = lines.Where(l => l.Source == "reversal").Select(l => l.SourceId).Distinct().ToList();
        var originalSource = reversed.Count == 0 ? new Dictionary<long, (string, long)>()
            : await db.Journal.AsNoTracking().Where(e => reversed.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => (e.Source, e.SourceId), ct);
        var movementIds = lines.Where(l => l.Source == "stock_movement").Select(l => l.SourceId)
            .Concat(originalSource.Values.Where(v => v.Item1 == "stock_movement").Select(v => v.Item2)).Distinct().ToList();
        var movementSection = movementIds.Count == 0 ? new Dictionary<long, WorkSection?>()
            : await db.StockMovements.AsNoTracking().Where(m => movementIds.Contains(m.Id)).ToDictionaryAsync(m => m.Id, m => m.Section, ct);

        var result = new List<JobFinance>();
        foreach (var job in jobs.OrderBy(j => j.VehicleInAt))
        {
            var mine = lines.Where(l => l.JobId == job.Id).ToList();
            decimal Dr(int acc) => mine.Where(l => l.AccountCode == acc).Sum(l => l.Debit - l.Credit);
            decimal Cr(int acc) => mine.Where(l => l.AccountCode == acc).Sum(l => l.Credit - l.Debit);

            // Approved, by section and by who pays.
            // Work the customer pays for and the assessor never sees (a personal or mechanical job, or work outside a claim)
            // is approved at the estimate, the same way the invoice bills it.
            var views = job.Estimates.Select(e => (Est: e, View: EstimateService.BuildView(e, pct))).ToList();
            var sums = views.Select(v => MoneyService.CustomerSummary(job, v.Est, pct, prices)).ToList();
            var outcomes = sums.SelectMany(s => s.Lines).ToList();
            decimal Ins(params Section[] secs) => sums.Sum(s => secs.Sum(sec => s.InsurerBySection.GetValueOrDefault(sec)));
            // Owner's account shares the garage bears are never collected, so they are not counted as approved income.
            decimal Cus(params Section[] secs) => outcomes.Where(l => secs.Contains(l.EffectiveSection)).Sum(l => l.Customer - l.Waived);
            var approvedInsurer = sums.Sum(s => s.InsurerTotal);
            var approvedCustomer = sums.Sum(s => s.CustomerTotal - s.CustomerWaived);
            // A job with no claim bills the materials used at their selling price in place of the estimate's miscellaneous,
            // the same as its invoice (the difference falls in the denting and miscellaneous column below).
            var materialsTotal = billedMaterials.TryGetValue(job.Id, out var onBill) ? onBill
                : materialCharges.TryGetValue(job.Id, out var used) ? used.Sum(m => m.Amount) : 0m;
            var materialsShift = Materials.IsTraditional(job) && materialsTotal > 0
                ? materialsTotal - outcomes.Where(l => l.EffectiveSection == Section.Misc).Sum(l => l.Customer - l.Waived) : 0m;
            approvedCustomer += materialsShift;
            var dentIns = Ins(Section.Repair, Section.RemoveRefit);
            var consIns = Ins(Section.Misc);
            var dentPer = Cus(Section.Repair, Section.RemoveRefit, Section.Misc);
            var paintIns = Ins(Section.Paint);
            var paintPer = Cus(Section.Paint);
            var mech = Ins(Section.Mechanical) + Cus(Section.Mechanical);
            var partsApproved = Ins(Section.Parts) + Cus(Section.Parts);
            // Any rounding left between the section split and the estimate totals stays with denting, so the columns add up.
            var gap = approvedInsurer + approvedCustomer - (dentIns + consIns + dentPer + paintIns + paintPer + mech + partsApproved);
            dentPer += gap;
            var onSups = views.Select((v, i) => (v.Est, Sum: sums[i])).Where(v => v.Est.Number > 0).Sum(v => v.Sum.InsurerTotal + v.Sum.CustomerTotal - v.Sum.CustomerWaived);

            // Labour: what each worker was written for the job when the costing sheet was locked.
            var earn = earnings.Where(e => e.JobId == job.Id).ToList();
            decimal Pay(WorkSection s) => earn.Where(e => e.Section == s).Sum(e => e.Amount);
            var labourTotal = Dr(Ledger.LabourCost);
            var dentPay = Pay(WorkSection.Denting);
            var paintPay = Pay(WorkSection.Painting);
            var mechPay = Pay(WorkSection.Mechanical);
            var otherPay = labourTotal - dentPay - paintPay - mechPay;

            // Materials split by where they were used: paint, denting, or the insurance other consumables part of the sheet.
            decimal paintMat = 0, dentMat = 0, consMat = 0;
            foreach (var l in mine.Where(l => l.AccountCode == Ledger.MaterialsCost))
            {
                var (src, srcId) = l.Source == "reversal" && originalSource.TryGetValue(l.SourceId, out var o) ? o : (l.Source, l.SourceId);
                var amount = l.Debit - l.Credit;
                var section = src == "stock_movement" ? movementSection.GetValueOrDefault(srcId) : null;
                if (src == "paint_mix" || section == WorkSection.Painting) paintMat += amount;
                else if (section == WorkSection.Denting) dentMat += amount;
                else consMat += amount; // consumables rows, outside work on the sheet (wheel alignment, AC re-gas)
            }
            var materials = Dr(Ledger.MaterialsCost);
            var partsCost = Dr(Ledger.PartsCost);
            var jobExp = expenses.Where(e => e.JobId == job.Id).ToList();
            var commission = jobExp.Where(e => e.Category == CommissionCategory).Sum(e => e.Amount);
            var otherExpenses = Dr(Ledger.JobExpenses) - commission;
            var costTotal = labourTotal + materials + partsCost + otherExpenses + commission;

            var repaintIds = repaintJobs.Where(r => r.Of == job.Id).Select(r => r.Id).ToList();
            var repaintLoss = lines.Where(l => repaintIds.Contains(l.JobId) && l.AccountCode is Ledger.LabourCost or Ledger.MaterialsCost or Ledger.PartsCost or Ledger.JobExpenses)
                .Sum(l => l.Debit - l.Credit);

            // Billing and money in.
            var inv = invoices.Where(i => i.JobId == job.Id).ToList();
            var rec = receipts.Where(r => r.JobId == job.Id).ToList();
            var billed = inv.Count > 0;
            var deductions = Dr(Ledger.InsurerDeductions);
            var discounts = Dr(Ledger.Discounts);
            var charges = Cr(Ledger.ChargesIncome);
            var revenueBooked = Cr(Ledger.RepairIncome) + Cr(Ledger.PartsIncome) + charges - deductions - discounts;
            // Before billing, the expected revenue is what was approved (plus charges and less free services when billed).
            var revenue = billed ? revenueBooked : approvedInsurer + approvedCustomer;
            var received = rec.Sum(r => r.Amount);
            var outstanding = billed ? inv.Sum(i => i.Balance) + rec.Where(r => r.IsAdvance && r.AppliedToInvoiceId == null).Sum(r => -r.Amount)
                : approvedInsurer + approvedCustomer - received;
            var profit = revenue - costTotal;

            var secs = sections.Where(s => s.JobId == job.Id).ToList();
            string Team(WorkSection s) => string.Join(" / ", secs.Where(x => x.Section == s).SelectMany(x => x.Assignments).Select(a => a.Employee!.Name).Distinct());
            var allDone = secs.Count > 0 && secs.All(s => s.Status >= SectionStatus.Done);
            DateTimeOffset? outAt = closedAt.TryGetValue(job.Id, out var c) ? c : allDone || job.Status == JobStatus.Completed ? secs.Max(s => s.DoneAt) : null;
            var claimInsurers = job.Estimates.Where(e => e.IsClaim && e.InsurerId != null).Select(e => insurers.GetValueOrDefault(e.InsurerId!.Value, ""));
            var insurerNames = string.Join(", ", (job.JobType == JobType.Insurance && job.Insurer is not null ? new[] { job.Insurer.Name } : []).Concat(claimInsurers).Distinct());
            var stage = WorkTasks.StageOf(job, job.Estimates.Any(e => e.Number == 0 && e.Revisions.Any(r => r.IsLocked)),
                job.Estimates.FirstOrDefault(e => e.Number == 0)?.CreatedAt, secs).Stage;
            var labourApproved = dentIns + consIns + dentPer + paintIns + paintPer + mech;

            // The job's bills, each with its approved amount and its share of the cost.
            var heads = Bills.ClaimHeads(job).Select(h => (long?)h.Id).ToList();
            if (heads.Count == 0 || job.Estimates.Any(e => Bills.Of(job, e) is null)) heads.Add(null);
            var billOfEstimate = job.Estimates.ToDictionary(e => e.Id, e => Bills.Of(job, e));
            var billOfLine = job.Estimates.SelectMany(e => e.Lines).ToDictionary(l => l.Id, l => billOfEstimate[l.EstimateId]);
            var approvedOf = heads.Select(h => views.Select((v, i) => (v.Est, Sum: sums[i])).Where(v => billOfEstimate[v.Est.Id] == h)
                .Sum(v => v.Sum.InsurerTotal + v.Sum.CustomerTotal) + (h is null ? materialsShift : 0m)).ToList();
            var paint = JobWork.Paint(job, JobWork.Lines(job, pct), garageRate, counts.Where(x => x.JobId == job.Id).ToDictionary(x => x.LineId, x => x.Panels));
            var panelsOf = heads.Select(h => paint.Bills.Where(b => b.Bill == h).Sum(b => b.Panels)).ToList();
            var labourOf = heads.Select(h => paint.Bills.Where(b => b.Bill == h).Sum(b => b.Amount)
                + labourLines.Where(l => l.JobId == job.Id && l.ClaimEstimateId == h).Sum(l => l.Amount)).ToList();
            var partsOf = heads.Select(h => partLines.Where(p => p.JobId == job.Id && billOfLine.TryGetValue(p.LineId, out var b) && b == h).Sum(p => p.Amount)).ToList();
            IReadOnlyList<decimal> Split(decimal amount, params List<decimal>[] weights) =>
                Money.Allocate(amount, weights.FirstOrDefault(w => w.Sum() > 0) ?? heads.Select(_ => 1m).ToList());
            var bLabour = Split(labourTotal, labourOf, panelsOf, approvedOf);
            var bMaterials = Split(materials, panelsOf, approvedOf);
            var bParts = Split(partsCost, partsOf, approvedOf);
            var bExpenses = Split(otherExpenses + commission, panelsOf, approvedOf);
            var billProfits = heads.Select((h, i) =>
            {
                var cost = bLabour[i] + bMaterials[i] + bParts[i] + bExpenses[i];
                var gain = approvedOf[i] - cost;
                return new BillProfit(Bills.Name(job, h), h, panelsOf[i], approvedOf[i], bLabour[i], bMaterials[i], bParts[i], bExpenses[i], cost, gain,
                    approvedOf[i] == 0 ? 0 : Math.Round(gain * 100 / approvedOf[i], 1, MidpointRounding.AwayFromZero));
            }).ToList();

            result.Add(new JobFinance(job.Id, job.JobNo, job.JobType, JobCategories.List(job.Categories), job.Status, WorkTasks.StageName(stage),
                job.VehicleInAt, outAt, job.Vehicle!.Province, job.Vehicle.PlateNo, job.Vehicle.Make, job.Vehicle.Model, job.Customer!.Name,
                insurerNames, job.AdvisorId is { } a ? users.GetValueOrDefault(a, "") : "", Team(WorkSection.Denting), Team(WorkSection.Painting),
                job.Panels.Count(p => JobQueries.Painted.Contains(p.Work)), job.Panels.Count(p => p.Work == PanelWork.TouchUp),
                sums.Sum(s => s.EstimateTotal), approvedInsurer + approvedCustomer, approvedInsurer, approvedCustomer, onSups, sums.Sum(s => s.PendingLines),
                job.WorkAllowedBeforeApproval,
                dentIns, consIns, dentPer, paintIns, paintPer, mech, partsApproved,
                dentPay, paintPay, mechPay, otherPay, labourTotal,
                paintMat, dentMat, consMat, materials, partsCost,
                otherExpenses, commission, string.Join(", ", jobExp.Where(e => e.Category == CommissionCategory && e.PaidTo != "").Select(e => e.PaidTo).Distinct()),
                jobExp.Select(e => new JobExpenseLine(e.Date, e.Category, e.Description, e.PaidTo, e.Amount, e.Charge, e.BillPrice)).ToList(), costTotal,
                repaintLoss, repaintJobs.Where(r => r.Of == job.Id).Select(r => r.JobNo).ToList(),
                charges, inv.Where(i => i.Kind == InvoiceKind.Insurer).Sum(i => i.Total), inv.Where(i => i.Kind == InvoiceKind.Customer).Sum(i => i.Total),
                inv.Sum(i => i.Total), deductions, discounts,
                rec.Where(r => r.Method == ReceiptMethod.Cash).Sum(r => r.Amount), rec.Where(r => r.Method == ReceiptMethod.Cheque).Sum(r => r.Amount),
                rec.Where(r => r.Method is ReceiptMethod.Bank or ReceiptMethod.Card).Sum(r => r.Amount), received, outstanding, billed,
                revenue, !billed, profit, revenue == 0 ? 0 : Math.Round(profit * 100 / revenue, 1, MidpointRounding.AwayFromZero), profit - repaintLoss,
                labourApproved - (labourTotal + materials), partsApproved - partsCost, billProfits));
        }
        return result;
    }

    /// <summary>True when no insurance claim covers the estimate, matching how the invoice decides who is billed.</summary>
    private static bool CustomerOwn(Job job, Estimate e) =>
        e.PaidByCustomer || (!e.IsClaim && e.ClaimEstimateId is null && job.JobType != JobType.Insurance);
}
