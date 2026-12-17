using Microsoft.EntityFrameworkCore;
using Npgsql;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

public sealed record SupplierInput(string? Name, string? Phone, string? Address, int CreditDays, bool IsActive);

public sealed record SupplierRow(long Id, string Name, string Phone, string Address, int CreditDays, bool IsActive, decimal Balance, bool IsCustomerParts = false);

public sealed record Bought(long BillId, long SupplierId, string Supplier, string BillNo, PaymentTerms Terms, decimal Cost, bool BillPaid,
    DateTimeOffset? ReceivedAt = null, DateTimeOffset? AllocatedAt = null);

public sealed record PartRow(long LineId, string Estimate, int LineNo, string Description, PartBasis Basis, LineState State,
    AssessorCode? Code, decimal? Approved, IReadOnlyDictionary<long, decimal> Quotes, string PriceCheckedFrom, decimal? Target,
    Bought? Bought, decimal? Margin, decimal? MarginPercent,
    PartStage Stage, decimal? QuotedPrice, int? QuotationNo, DateOnly? QuotedOn, string AssessorShop, string AssessorShopPhone, string OrderNo = "", string Report = "",
    bool Customer = false, decimal? Agreed = null, decimal? SellingPrice = null, bool CustomerOwn = false);

/// <summary>Where a part is between the assessor's visit and buying it.</summary>
public enum PartStage
{
    /// <summary>The assessor has not seen the estimate yet.</summary>
    WaitingAssessor = 1,
    /// <summary>The assessor marked the part to be bought. The garage sends its quotation.</summary>
    ToQuote = 2,
    /// <summary>On a quotation sent to the assessor. He allows a price after checking with his shops.</summary>
    WithAssessor = 3,
    /// <summary>Dismantle and report, or another open decision.</summary>
    Open = 4,
    /// <summary>The assessor allowed a price. Buy at it or below.</summary>
    Allowed = 5,
    /// <summary>Marked DR or TR. Not bought until the assessor sees it again and allows it in a later revision.</summary>
    WaitingDr = 6,
    /// <summary>
    /// Work the customer pays for himself. No assessor and no quotation: the service advisor finds the price, the customer
    /// agrees, and the garage buys it at a selling price it sets, or the customer brings the part.
    /// </summary>
    Customer = 7,
}

public sealed record OrderLineView(long LineId, string Description, decimal Quantity, decimal Price);

public sealed record OrderView(long Id, string OrderNo, long SupplierId, string Supplier, string SupplierPhone, DateOnly Date, string Notes, decimal Total, bool Cancelled,
    IReadOnlyList<OrderLineView> Lines);

public sealed record OrderPrint(OrderView Order, long JobId, string JobNo, string Province, string PlateNo, string Vehicle);

public sealed record OrderLineInput(long LineId, decimal Quantity, decimal Price);

public sealed record CreateOrderRequest(long SupplierId, DateOnly? Date, string? Notes, IReadOnlyList<OrderLineInput> Lines);

public sealed record QuotationLineView(long LineId, string Estimate, int LineNo, string Description, PartBasis Basis, decimal Price, string ReferenceShop, decimal Quantity = 1m);

public sealed record QuotationView(long Id, int No, int? QuoteNo, DateOnly SentOn, string Notes, decimal Total, IReadOnlyList<QuotationLineView> Lines);

public sealed record QuotationLineInput(long LineId, decimal Price, string? ReferenceShop);

public sealed record SendQuotationRequest(DateOnly? SentOn, string? Notes, IReadOnlyList<QuotationLineInput> Lines);

public sealed record AssessorPriceInput(long LineId, decimal? Allowed, string? Shop, string? Phone);

public sealed record AssessorPricesRequest(DateOnly? Date, string? AssessorName, IReadOnlyList<AssessorPriceInput> Lines, long? SheetDocumentId = null,
    IReadOnlyList<long>? SheetDocumentIds = null);

public sealed record BillRow(long Id, uint Version, long SupplierId, string Supplier, string BillNo, long? JobId, string JobNo, string PlateNo,
    DateOnly BillDate, PaymentTerms Terms, DateOnly? DueDate, decimal Total, decimal Paid, decimal Balance, int Parts, bool Cancelled, bool CustomerParts = false);

public sealed record JobPurchasing(long JobId, string JobNo, string Province, string PlateNo, string Vehicle, string? Insurer,
    decimal TargetMarginPercent, IReadOnlyList<SupplierRow> QuoteSuppliers, IReadOnlyList<PartRow> Parts,
    decimal QuoteTotal, decimal ApprovedTotal, decimal TargetTotal, decimal CostTotal, decimal? MarginPercent,
    IReadOnlyList<JobStep> Steps, IReadOnlyList<BillRow> Bills, IReadOnlyList<QuotationView> Quotations, IReadOnlyList<OrderView> Orders);

public sealed record QuoteInput(long LineId, long SupplierId, decimal? Price);

/// <summary>SellingPrice and CustomerOwn are for parts on the customer's own bill only.</summary>
public sealed record PurchaseInput(long LineId, string? PriceCheckedFrom, long? SupplierId, string? BillNo, PaymentTerms? Terms, decimal? Cost,
    decimal? SellingPrice = null, bool CustomerOwn = false);

public sealed record SavePurchasesRequest(DateOnly? BillDate, IReadOnlyList<PurchaseInput> Rows);

/// <summary>Bank: from BankAccountId. Card: the debit card CardId. Cheque: ChequeNo and ChequeDate, from BankAccountId; the bank pays it when it clears.</summary>
public sealed record PayBillRequest(uint Version, decimal Amount, DateOnly PaidOn, PayMethod Method, string? Reference,
    long? BankAccountId = null, long? CardId = null, string? ChequeNo = null, DateOnly? ChequeDate = null);

/// <summary>A cheque the garage wrote to a shop or a person, and where it stands.</summary>
public sealed record WrittenCheque(long PaymentId, string ChequeNo, DateOnly ChequeDate, DateOnly WrittenOn, decimal Amount, long SupplierId, string PaidTo,
    string BillNo, long? JobId, string JobNo, long? BankAccountId, string Account, SupplierChequeState State, DateTimeOffset? StateAt);

public sealed record PurchasingJob(long JobId, string JobNo, string Province, string PlateNo, string Vehicle, string? Insurer,
    int Parts, int Bought, int Waiting, decimal Approved, decimal Cost, int Received = 0, int Allocated = 0);

public sealed record PurchasingOverview(IReadOnlyList<PurchasingJob> Jobs, IReadOnlyList<BillRow> CreditBills, IReadOnlyList<SupplierRow> Balances);

public sealed class PurchasingService(WorkshopDb db, IClock clock)
{
    public static string BillKey(string billNo) => new(billNo.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());

    // Suppliers

    public async Task<IReadOnlyList<SupplierRow>> SuppliersAsync(Actor actor, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        await CustomerPartsSupplierAsync(ct);
        var balances = await BalancesAsync(ct);
        return (await db.Suppliers.AsNoTracking().OrderBy(s => s.IsCustomerParts).ThenBy(s => s.Name).ToListAsync(ct))
            .Select(s => new SupplierRow(s.Id, s.Name, s.Phone, s.Address, s.CreditDays, s.IsActive, balances.GetValueOrDefault(s.Id), s.IsCustomerParts)).ToList();
    }

    public const string CustomerPartsName = "CUSTOMER'S OWN PART";

    /// <summary>
    /// The row that stands for parts customers bring themselves. Made the first time it is needed; two people asking at the
    /// same moment still get one row, as the second insert waits on the lock and then finds it.
    /// </summary>
    public async Task<Supplier> CustomerPartsSupplierAsync(CancellationToken ct)
    {
        var have = await db.Suppliers.FirstOrDefaultAsync(s => s.IsCustomerParts, ct);
        if (have is not null) return have;
        await using var tx = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7151001)", ct);
        have = await db.Suppliers.FirstOrDefaultAsync(s => s.IsCustomerParts, ct);
        if (have is null)
        {
            have = new Supplier { Name = CustomerPartsName, CreditDays = 0, IsActive = true, IsCustomerParts = true, CreatedAt = clock.Now };
            db.Suppliers.Add(have);
            await db.SaveChangesAsync(ct);
        }
        if (tx is not null) await tx.CommitAsync(ct);
        return have;
    }

    private async Task<Dictionary<long, decimal>> BalancesAsync(CancellationToken ct) =>
        await db.SupplierBills.AsNoTracking().Where(b => b.CancelledAt == null && b.Total > b.Paid)
            .GroupBy(b => b.SupplierId).Select(g => new { g.Key, Due = g.Sum(b => b.Total - b.Paid) })
            .ToDictionaryAsync(x => x.Key, x => x.Due, ct);

    public async Task<Supplier> SaveSupplierAsync(Actor actor, long? id, SupplierInput r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.SuppliersManage);
        if (r.CreditDays is < 0 or > 365) throw new BusinessRuleException("creditDays", "Credit days must be between 0 and 365.");
        var s = id is { } x ? await db.Suppliers.FirstOrDefaultAsync(v => v.Id == x, ct) ?? throw new NotFoundException("Shop not found.")
                            : new Supplier { CreatedAt = clock.Now };
        var before = id is null ? null : new { s.Name, s.Phone, s.Address, s.CreditDays, s.IsActive };
        if (s.IsCustomerParts) throw new BusinessRuleException("name", "This row stands for parts customers bring. It can't be changed.");
        s.Name = Text.Required(r.Name, "name", "Shop name", 100).ToUpperInvariant();
        if (s.Name == CustomerPartsName) throw new BusinessRuleException("name", "Choose another name. This one is kept for parts customers bring.");
        s.Phone = Text.Optional(r.Phone, "phone", "Phone", 40);
        s.Address = Text.Optional(r.Address, "address", "Address", 300);
        s.CreditDays = r.CreditDays;
        s.IsActive = r.IsActive;
        if (await db.Suppliers.AnyAsync(v => v.Name == s.Name && v.Id != s.Id, ct)) throw new BusinessRuleException("name", "A shop with this name is already in the list.");
        if (id is null) db.Suppliers.Add(s);
        await db.SaveChangesAsync(ct);
        Audit.Add(db, clock, actor, id is null ? "create" : "update", "supplier", s.Id, before, new { s.Name, s.Phone, s.Address, s.CreditDays, s.IsActive });
        await db.SaveChangesAsync(ct);
        return s;
    }

    // One job

    /// <summary>Customer: on the customer's own bill, outside any insurance claim.</summary>
    private sealed record PartLine(LineOutcome Line, long EstimateId, string Estimate, PartBasis Basis, string Shop, string ShopPhone, string Report, decimal Quantity = 1m,
        bool Customer = false);

    private async Task<(Job Job, List<PartLine> Lines)> LoadJobAsync(long jobId, CancellationToken ct)
    {
        var job = await db.Jobs.AsNoTracking().Include(j => j.Vehicle).Include(j => j.Insurer)
            .Include(j => j.Estimates).ThenInclude(e => e.Lines)
            .Include(j => j.Estimates).ThenInclude(e => e.Revisions).ThenInclude(r => r.Decisions)
            .Include(j => j.Estimates).ThenInclude(e => e.Revisions).ThenInclude(r => r.Groups)
            .AsSplitQuery().FirstOrDefaultAsync(j => j.Id == jobId, ct) ?? throw new NotFoundException("Job not found.");
        var pct = (await db.Profile.AsNoTracking().FirstOrDefaultAsync(ct))?.DefaultCustomerPercent ?? 50m;
        var lines = job.Estimates.OrderBy(e => e.Number).SelectMany(e =>
        {
            var basis = e.Lines.ToDictionary(l => l.Id, l => l.Basis);
            var qty = e.Lines.ToDictionary(l => l.Id, l => l.Quantity);
            var latest = e.Revisions.Where(r => r.IsLocked).OrderBy(r => r.RevisionNo).LastOrDefault();
            var shops = latest?.Decisions.ToDictionary(d => d.LineId, d => (d.PriceShop, d.PriceShopPhone)) ?? [];
            // Work on the customer's own bill never goes to the assessor: every part is to buy at the price he agreed.
            var customer = Bills.Of(job, e) is null;
            var summary = customer && !e.PaidByCustomer ? EstimateCalculator.Summarise(e.Lines, null, pct, paidByCustomer: true) : EstimateService.BuildView(e, pct).Summary;
            return summary.Lines
                .Where(l => l.EffectiveSection == Section.Parts && !l.State.IsOut())
                .Select(l =>
                {
                    var (shop, phone) = shops.GetValueOrDefault(l.LineId, ("", ""));
                    return new PartLine(l, e.Id, e.Label, basis[l.LineId], shop, phone, EstimateService.ReportOf(e, l.LineId), qty[l.LineId], customer);
                });
        }).ToList();
        return (job, lines);
    }

    private static decimal? ApprovedOf(LineOutcome l) => l.State == LineState.Approved ? l.Insurer + l.Customer : null;

    /// <summary>The assessor marked the part to be bought but has not allowed a price yet.</summary>
    private static bool AwaitingPrice(LineOutcome l) => l.Code is AssessorCode.Allowed or AssessorCode.OwnersAccount && l.State == LineState.Pending;

    /// <summary>A DR or TR part the assessor has not decided yet. It is not quoted or bought until he does.</summary>
    private static bool WaitingDr(LineOutcome l, string report) =>
        report.Length > 0 && l.State == LineState.NotAssessed || l.Code is AssessorCode.DismantleReport or AssessorCode.TestRun && l.State == LineState.Pending;

    private static PartStage StageOf(PartLine p, bool quoted) => p.Customer ? PartStage.Customer : StageOf(p.Line, quoted, p.Report);

    private static PartStage StageOf(LineOutcome l, bool quoted, string report) => WaitingDr(l, report) ? PartStage.WaitingDr : l.State switch
    {
        LineState.NotAssessed => PartStage.WaitingAssessor,
        LineState.Approved or LineState.InGroup => PartStage.Allowed,
        _ when l.Code is AssessorCode.DismantleReport or AssessorCode.TestRun => PartStage.WaitingDr,
        _ when AwaitingPrice(l) => quoted ? PartStage.WithAssessor : PartStage.ToQuote,
        _ => PartStage.Open,
    };

    private async Task<List<PartQuotation>> QuotationsAsync(long jobId, CancellationToken ct) =>
        await db.PartQuotations.AsNoTracking().Include(q => q.Lines).Where(q => q.JobId == jobId).OrderBy(q => q.No).ToListAsync(ct);

    public async Task<JobPurchasing> GetAsync(Actor actor, long jobId, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var (job, lines) = await LoadJobAsync(jobId, ct);
        var target = (await db.Profile.AsNoTracking().FirstOrDefaultAsync(ct))?.TargetMarginPercent ?? 20m;
        var lineIds = lines.Select(l => l.Line.LineId).ToList();
        var quotes = await db.PartQuotes.AsNoTracking().Where(q => lineIds.Contains(q.LineId)).ToListAsync(ct);
        var purchases = await db.PartPurchases.AsNoTracking().Where(p => lineIds.Contains(p.LineId)).ToListAsync(ct);
        var billLineIds = purchases.Where(p => p.BillLineId != null).Select(p => p.BillLineId!.Value).ToList();
        var billLines = await db.SupplierBillLines.AsNoTracking().Where(b => billLineIds.Contains(b.Id)).ToListAsync(ct);
        var bills = await db.SupplierBills.AsNoTracking().Include(b => b.Supplier).Include(b => b.Lines).Where(b => b.JobId == jobId).OrderBy(b => b.Id).ToListAsync(ct);
        var supplierIds = quotes.Select(q => q.SupplierId).Distinct().ToList();
        var balances = await BalancesAsync(ct);
        var quoteSuppliers = await db.Suppliers.AsNoTracking().Where(s => supplierIds.Contains(s.Id)).OrderBy(s => s.Name).ToListAsync(ct);
        var quotations = await QuotationsAsync(jobId, ct);
        var orders = await OrdersAsync(jobId, ct);
        var onOrder = orders.Where(o => !o.Cancelled).SelectMany(o => o.Lines.Select(l => (l.LineId, o.OrderNo))).GroupBy(x => x.LineId).ToDictionary(g => g.Key, g => g.Last().OrderNo);
        // The latest quotation each part went on.
        var sent = quotations.SelectMany(q => q.Lines.Select(l => (q, l))).GroupBy(x => x.l.LineId).ToDictionary(g => g.Key, g => g.Last());

        var parts = lines.Select(p =>
        {
            var l = p.Line;
            var pur = purchases.FirstOrDefault(x => x.LineId == l.LineId);
            var bl = pur?.BillLineId is { } bid ? billLines.FirstOrDefault(b => b.Id == bid) : null;
            var bill = bl is null ? null : bills.FirstOrDefault(b => b.Id == bl.BillId);
            // On the customer's bill the price is the garage's own: what it charges him, or nothing for a part he brought.
            decimal? agreed = p.Customer ? l.Customer : null;
            var approved = p.Customer ? (pur?.CustomerOwn == true ? null : pur?.SellingPrice ?? agreed) : ApprovedOf(l);
            decimal? tgt = approved is { } a && !p.Customer ? Money.Round(a * (100m - target) / 100m) : null;
            Bought? bought = bill is null ? null : new Bought(bill.Id, bill.SupplierId, bill.Supplier!.Name, bill.BillNo, bill.Terms, bl!.Amount, bill.Paid >= bill.Total, bl.ReceivedAt, bl.AllocatedAt);
            decimal? margin = approved is { } ap && bought is not null ? ap - bought.Cost : null;
            decimal? marginPct = margin is { } m && approved is > 0 ? Math.Round(100m * m / approved.Value, 1, MidpointRounding.AwayFromZero) : null;
            var onQuote = sent.TryGetValue(l.LineId, out var s) ? s : default;
            return new PartRow(l.LineId, p.Estimate, l.LineNo, l.Description, p.Basis, l.State, l.Code, approved,
                quotes.Where(q => q.LineId == l.LineId).ToDictionary(q => q.SupplierId, q => q.Price), pur?.PriceCheckedFrom ?? "", tgt, bought, margin, marginPct,
                StageOf(p, onQuote.l is not null), onQuote.l?.Price, onQuote.q?.No, onQuote.q?.SentOn, p.Shop, p.ShopPhone, onOrder.GetValueOrDefault(l.LineId, ""), p.Report,
                p.Customer, agreed, pur?.SellingPrice, pur?.CustomerOwn == true);
        }).ToList();

        // DR and TR parts wait for the assessor's next visit, so they are left out of the buying steps. Parts the customer brings
        // are not bought at all.
        var buy = parts.Where(p => p.Stage != PartStage.WaitingDr && !p.CustomerOwn).ToList();
        // The assessor and quotation steps are only for parts on an insurance claim.
        var claimParts = buy.Where(p => !p.Customer).ToList();
        var onlyCustomer = parts.Count > 0 && parts.All(p => p.Customer);
        var approvedTotal = parts.Sum(p => p.Approved ?? 0m);
        var costTotal = parts.Sum(p => p.Bought?.Cost ?? 0m);
        var approvedBought = parts.Where(p => p.Bought is not null && p.Approved is not null).Sum(p => p.Approved!.Value);
        decimal? totalMargin = approvedBought > 0 ? Math.Round(100m * (approvedBought - parts.Where(p => p.Bought is not null && p.Approved is not null).Sum(p => p.Bought!.Cost)) / approvedBought, 1, MidpointRounding.AwayFromZero) : null;

        string D(DateTimeOffset? t) => t is { } v ? LocalTime.ToLocal(v).ToString("d MMM") : "";
        // Done when every part has the date, under way when some have it.
        static string Step(List<DateTimeOffset?> at) => at.Count > 0 && at.All(a => a != null) ? "done" : at.Any(a => a != null) ? "current" : "todo";
        string? Last(IEnumerable<DateTimeOffset?> at) => at.Any(a => a != null) ? D(at.Max()) : null;
        var anyParts = buy.Count > 0;
        var anyClaim = claimParts.Count > 0;
        // Done only when a quotation was really sent. When the assessor gave every price at his visit, none is needed.
        var quoteState = claimParts.Any(p => p.Stage is PartStage.WaitingAssessor or PartStage.ToQuote) ? (quotations.Count > 0 ? "current" : "todo")
            : claimParts.Any(p => p.Stage == PartStage.WithAssessor) ? "current"
            : quotations.Count > 0 ? "done"
            : anyClaim || onlyCustomer ? "skipped" : "todo";
        var steps = new List<JobStep>
        {
            onlyCustomer ? new("Customer agrees the parts", "done", "No assessor")
                : new("Assessor marks parts", anyClaim && claimParts.All(p => p.Stage != PartStage.WaitingAssessor) ? "done" : "todo", null),
            new("Quotation to assessor", quoteState, quotations.Count > 0 ? quotations[^1].SentOn.ToString("d MMM") : quoteState == "skipped" ? (onlyCustomer ? "Not needed" : "None made") : null),
            onlyCustomer ? new("Selling prices set", parts.All(p => p.CustomerOwn || p.SellingPrice is not null) ? "done" : parts.Any(p => p.SellingPrice is not null) ? "current" : "todo", null)
                : new("Assessor allows prices", anyClaim && claimParts.All(p => p.Stage == PartStage.Allowed) ? "done" : claimParts.Any(p => p.Stage == PartStage.Allowed) ? "current" : "todo", null),
            new(onlyCustomer ? "Buy" : "Buy below price", anyParts && buy.All(p => p.Bought is not null) ? "done" : !anyParts && parts.Count > 0 ? "skipped" : "todo", !anyParts && parts.Count > 0 ? "Customer's own parts" : null),
            new("Stores GRN", Step(buy.Select(p => p.Bought?.ReceivedAt).ToList()), Last(buy.Select(p => p.Bought?.ReceivedAt))),
            new("Allocate", Step(buy.Select(p => p.Bought?.AllocatedAt).ToList()), Last(buy.Select(p => p.Bought?.AllocatedAt))),
        };
        var first = steps.FindIndex(s => s.State is not ("done" or "skipped"));
        if (first >= 0 && steps[first].State == "todo") steps[first] = steps[first] with { State = "current" };

        var v = job.Vehicle!;
        return new JobPurchasing(job.Id, job.JobNo, v.Province, v.PlateNo, $"{v.Make} {v.Model}".Trim(), job.Insurer?.Name, target,
            quoteSuppliers.Select(s => new SupplierRow(s.Id, s.Name, s.Phone, s.Address, s.CreditDays, s.IsActive, balances.GetValueOrDefault(s.Id))).ToList(),
            parts, parts.Sum(p => p.Quotes.Count > 0 ? p.Quotes.Values.Min() : 0m), approvedTotal,
            parts.Sum(p => p.Target ?? 0m), costTotal, totalMargin, steps, bills.Select(b => Row(b, job.JobNo, v.PlateNo)).ToList(),
            quotations.Select(q => new QuotationView(q.Id, q.No, q.QuoteNo, q.SentOn, q.Notes, q.Lines.Sum(l => l.Price), q.Lines.OrderBy(l => l.Id).Select(l =>
            {
                var p = lines.FirstOrDefault(x => x.Line.LineId == l.LineId);
                return new QuotationLineView(l.LineId, p?.Estimate ?? "", p?.Line.LineNo ?? 0, p?.Line.Description ?? "Part no longer on the estimate", p?.Basis ?? PartBasis.None, l.Price, l.ReferenceShop, p?.Quantity ?? 1m);
            }).ToList())).ToList(), orders);
    }

    private static BillRow Row(SupplierBill b, string jobNo, string plate) => new(b.Id, b.Version, b.SupplierId, b.Supplier?.Name ?? "", b.BillNo, b.JobId, jobNo, plate,
        b.BillDate, b.Terms, b.DueDate, b.Total, b.Paid, b.CancelledAt is null ? b.Total - b.Paid : 0m, b.Lines.Count, b.CancelledAt is not null, b.Supplier?.IsCustomerParts == true);

    public async Task SaveQuotesAsync(Actor actor, long jobId, IReadOnlyList<QuoteInput> quotes, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.PurchasingEdit);
        var (_, lines) = await LoadJobAsync(jobId, ct);
        var valid = lines.Select(l => l.Line.LineId).ToHashSet();
        var supplierIds = quotes.Select(q => q.SupplierId).Distinct().ToList();
        if (await db.Suppliers.CountAsync(s => supplierIds.Contains(s.Id), ct) != supplierIds.Count) throw new BusinessRuleException("supplierId", "Choose shops from the list.");
        if (quotes.Any(q => !valid.Contains(q.LineId))) throw new BusinessRuleException("lineId", "A part is no longer on this job. Reload the page.");
        if (quotes.Any(q => q.Price is < 0 or > 100_000_000m)) throw new BusinessRuleException("price", "Prices must be zero or more.");
        var existing = await db.PartQuotes.Where(q => q.JobId == jobId).ToListAsync(ct);
        foreach (var q in quotes)
        {
            var row = existing.FirstOrDefault(e => e.LineId == q.LineId && e.SupplierId == q.SupplierId);
            if (q.Price is null) { if (row is not null) db.PartQuotes.Remove(row); continue; }
            var price = Money.Round(q.Price.Value);
            if (row is null) db.PartQuotes.Add(new PartQuote { JobId = jobId, LineId = q.LineId, SupplierId = q.SupplierId, Price = price, QuotedAt = clock.Now, CreatedBy = actor.UserId });
            else if (row.Price != price) { row.Price = price; row.QuotedAt = clock.Now; }
        }
        Audit.Add(db, clock, actor, "save_quotes", "job", jobId, after: quotes);
        await db.SaveChangesAsync(ct);
    }

    private async Task<List<OrderView>> OrdersAsync(long jobId, CancellationToken ct)
    {
        var rows = await db.PurchaseOrders.AsNoTracking().Include(o => o.Lines).Where(o => o.JobId == jobId).OrderBy(o => o.Id).ToListAsync(ct);
        var ids = rows.Select(r => r.SupplierId).Distinct().ToList();
        var sup = await db.Suppliers.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        return rows.Select(o => new OrderView(o.Id, o.OrderNo, o.SupplierId, sup[o.SupplierId].Name, sup[o.SupplierId].Phone, o.Date, o.Notes,
            o.Lines.Sum(l => Money.Round(l.Price * l.Quantity)), o.CancelledAt is not null,
            o.Lines.OrderBy(l => l.Id).Select(l => new OrderLineView(l.LineId, l.Description, l.Quantity, l.Price)).ToList())).ToList();
    }

    /// <summary>
    /// A purchase order for shops that ask for one before they hand over the parts. Only parts with an allowed price
    /// that are not bought yet can go on it; a part on an open order can't go on a second one.
    /// </summary>
    public async Task<JobPurchasing> CreateOrderAsync(Actor actor, long jobId, CreateOrderRequest r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.PurchasingEdit);
        var today = LocalTime.Today(clock);
        var date = r.Date ?? today;
        if (date > today) throw new BusinessRuleException("date", "The date can't be in the future.");
        if (r.Lines.Count == 0) throw new BusinessRuleException("lines", "Tick the parts for the purchase order.");
        if (r.Lines.Select(l => l.LineId).Distinct().Count() != r.Lines.Count) throw new BusinessRuleException("lines", "A part is on the order twice.");
        var shop = await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == r.SupplierId && s.IsActive, ct) ?? throw new BusinessRuleException("supplierId", "Choose the shop.");
        var current = await GetAsync(actor, jobId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM jobs WHERE id = {jobId} FOR UPDATE", ct);
        var openLines = await db.PurchaseOrderLines.Where(l => db.PurchaseOrders.Any(o => o.Id == l.OrderId && o.JobId == jobId && o.CancelledAt == null)).Select(l => l.LineId).ToListAsync(ct);
        var po = new PurchaseOrder { JobId = jobId, SupplierId = shop.Id, Date = date, Notes = Text.Optional(r.Notes, "notes", "Notes", 300), CreatedAt = clock.Now, CreatedBy = actor.UserId };
        foreach (var l in r.Lines)
        {
            var p = current.Parts.FirstOrDefault(x => x.LineId == l.LineId) ?? throw new BusinessRuleException("lineId", "A part is no longer on this job. Reload the page.");
            if (p.Bought is not null) throw new BusinessRuleException("lineId", $"{p.Description} is already bought.");
            if (p.Stage != PartStage.Allowed) throw new BusinessRuleException("lineId", $"{p.Description} has no allowed price yet.");
            if (openLines.Contains(l.LineId)) throw new BusinessRuleException("lineId", $"{p.Description} is already on an open purchase order.");
            if (l.Quantity is <= 0 or > 10_000 || l.Price is < 0 or > 100_000_000m) throw new BusinessRuleException("lines", $"Check the quantity and price of {p.Description}.");
            po.Lines.Add(new PurchaseOrderLine { LineId = l.LineId, Description = p.Description, Quantity = l.Quantity, Price = Money.Round(l.Price) });
        }
        var n = await Counters.NextAsync(db, "PO", ct);
        po.OrderNo = $"{JobNumbers.PrefixOf(await db.Profile.AsNoTracking().FirstOrDefaultAsync(ct))}/PO/{n}";
        db.PurchaseOrders.Add(po);
        await db.SaveChangesAsync(ct);
        Audit.Add(db, clock, actor, "create_po", "job", jobId, after: new { po.OrderNo, shop = shop.Name, lines = po.Lines.Select(l => new { l.LineId, l.Quantity, l.Price }) }, jobId: jobId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, jobId, ct);
    }

    /// <summary>One purchase order with its job and vehicle, for printing.</summary>
    public async Task<OrderPrint> GetOrderAsync(Actor actor, long orderId, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var jobId = await db.PurchaseOrders.Where(o => o.Id == orderId).Select(o => (long?)o.JobId).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Purchase order not found.");
        var job = await db.Jobs.AsNoTracking().Include(j => j.Vehicle).FirstOrDefaultAsync(j => j.Id == jobId, ct) ?? throw new NotFoundException("Job not found.");
        var order = (await OrdersAsync(jobId, ct)).First(o => o.Id == orderId);
        return new OrderPrint(order, job.Id, job.JobNo, job.Vehicle!.Province, job.Vehicle.PlateNo, $"{job.Vehicle.Make} {job.Vehicle.Model}".Trim());
    }

    public async Task<JobPurchasing> CancelOrderAsync(Actor actor, long orderId, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.PurchasingEdit);
        var po = await db.PurchaseOrders.FirstOrDefaultAsync(o => o.Id == orderId, ct) ?? throw new NotFoundException("Purchase order not found.");
        if (po.CancelledAt is not null) throw new BusinessRuleException("order", "This purchase order is already cancelled.");
        po.CancelledAt = clock.Now;
        Audit.Add(db, clock, actor, "cancel_po", "job", po.JobId, after: new { po.OrderNo }, jobId: po.JobId);
        await db.SaveChangesAsync(ct);
        return await GetAsync(actor, po.JobId, ct);
    }

    /// <summary>A shop's bills, newest first, each with the job and vehicle it was for.</summary>
    public async Task<IReadOnlyList<BillRow>> SupplierBillsAsync(Actor actor, long supplierId, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var bills = await db.SupplierBills.AsNoTracking().Include(b => b.Supplier).Include(b => b.Lines)
            .Where(b => b.SupplierId == supplierId).OrderByDescending(b => b.BillDate).ThenByDescending(b => b.Id).Take(200).ToListAsync(ct);
        var ids = bills.Where(b => b.JobId != null).Select(b => b.JobId!.Value).Distinct().ToList();
        var jobs = await db.Jobs.IgnoreQueryFilters().AsNoTracking().Where(j => ids.Contains(j.Id)).Select(j => new { j.Id, j.JobNo, j.Vehicle!.PlateNo }).ToDictionaryAsync(j => j.Id, ct);
        return bills.Select(b => b.JobId is { } j && jobs.TryGetValue(j, out var x) ? Row(b, x.JobNo, x.PlateNo) : Row(b, "Stores", "")).ToList();
    }

    /// <summary>
    /// Saves the spare parts quotation sent to the assessor. Only parts he marked to be bought and has not priced yet can go
    /// on it. A part can be quoted again on a later quotation if the assessor asks.
    /// </summary>
    public async Task<JobPurchasing> SendQuotationAsync(Actor actor, long jobId, SendQuotationRequest r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.PurchasingEdit);
        var today = LocalTime.Today(clock);
        var sentOn = r.SentOn ?? today;
        if (sentOn > today) throw new BusinessRuleException("sentOn", "The date sent can't be in the future.");
        if (r.Lines.Count == 0) throw new BusinessRuleException("lines", "Tick at least one part for the quotation.");
        if (r.Lines.Select(l => l.LineId).Distinct().Count() != r.Lines.Count) throw new BusinessRuleException("lines", "A part is on the quotation twice.");
        var (job, lines) = await LoadJobAsync(jobId, ct);
        if (job.JobType == JobType.Repaint) throw new BusinessRuleException("job", "A repaint is the garage's own cost. It has no quotation.");
        var byId = lines.ToDictionary(l => l.Line.LineId);
        // Each insurer gets its own quotation: the parts on one must all belong to the same claim.
        var billOf = job.Estimates.ToDictionary(e => e.Id, e => Bills.Of(job, e));
        var billsOnQuote = r.Lines.Where(l => byId.ContainsKey(l.LineId)).Select(l => billOf[byId[l.LineId].EstimateId]).Distinct().ToList();
        if (billsOnQuote.Count > 1)
            throw new BusinessRuleException("lines", "These parts belong to different claims. Send a separate quotation for each claim.");
        if (billsOnQuote.Count == 1 && billsOnQuote[0] is null)
            throw new BusinessRuleException("lines", "These parts are on the customer's own bill. They don't go on a quotation to the assessor.");
        var q = new PartQuotation { JobId = jobId, SentOn = sentOn, Notes = Text.Optional(r.Notes, "notes", "Notes", 300), CreatedAt = clock.Now, CreatedBy = actor.UserId };
        foreach (var l in r.Lines)
        {
            if (!byId.TryGetValue(l.LineId, out var p)) throw new BusinessRuleException("lineId", "A part is no longer on this job. Reload the page.");
            if (!AwaitingPrice(p.Line))
                throw new BusinessRuleException("lineId", p.Line.State == LineState.NotAssessed
                    ? $"{p.Line.Description}: the assessor has not marked the parts yet. Lock his first visit before sending the quotation."
                    : $"{p.Line.Description} is not waiting for a price from the assessor.");
            if (l.Price is <= 0 or > 100_000_000m) throw new BusinessRuleException("price", $"Enter the garage's price for {p.Line.Description}.");
            q.Lines.Add(new PartQuotationLine { LineId = l.LineId, Price = Money.Round(l.Price), ReferenceShop = Text.Optional(l.ReferenceShop, "referenceShop", "Reference shop", 100) });
        }
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        q.No = (await db.PartQuotations.Where(x => x.JobId == jobId).MaxAsync(x => (int?)x.No, ct) ?? 0) + 1;
        // The dealer's own running number, printed on the quotation the insurer sees.
        q.QuoteNo = (int)await Counters.NextAsync(db, Counters.QuoteNo, ct);
        db.PartQuotations.Add(q);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { throw new ConflictException("Another quotation was saved at the same time. Reload the page."); }
        await tx.CommitAsync(ct);
        Audit.Add(db, clock, actor, "send_quotation", "job", jobId, after: new { q.No, q.QuoteNo, q.SentOn, total = q.Lines.Sum(l => l.Price), lines = q.Lines.Select(l => new { l.LineId, l.Price, l.ReferenceShop }) }, jobId: jobId);
        await db.SaveChangesAsync(ct);
        return await GetAsync(actor, jobId, ct);
    }

    /// <summary>
    /// Records the prices the assessor allowed for the quoted parts, with the shop he named for each. They are saved as a
    /// new locked assessor revision on each estimate concerned, so approved amounts still come from one place.
    /// </summary>
    public async Task<JobPurchasing> RecordAssessorPricesAsync(Actor actor, long jobId, AssessorPricesRequest r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.RevisionsEdit);
        var today = LocalTime.Today(clock);
        var date = r.Date ?? today;
        if (date > today) throw new BusinessRuleException("date", "The date can't be in the future.");
        var rows = r.Lines.Where(l => l.Allowed is not null).ToList();
        if (rows.Count == 0) throw new BusinessRuleException("lines", "Enter the price the assessor allowed for at least one part.");
        if (rows.Select(l => l.LineId).Distinct().Count() != rows.Count) throw new BusinessRuleException("lines", "A part is entered twice.");
        var (_, lines) = await LoadJobAsync(jobId, ct);
        var byId = lines.ToDictionary(l => l.Line.LineId);
        var clean = new List<(PartLine Part, decimal Allowed, string Shop, string Phone)>();
        foreach (var row in rows)
        {
            if (!byId.TryGetValue(row.LineId, out var p)) throw new BusinessRuleException("lineId", "A part is no longer on this job. Reload the page.");
            if (p.Line.Code is not (AssessorCode.Allowed or AssessorCode.OwnersAccount)) throw new BusinessRuleException("lineId", $"The assessor has not marked {p.Line.Description} to be bought.");
            if (row.Allowed is < 0 or > 100_000_000m) throw new BusinessRuleException("allowed", $"The allowed price for {p.Line.Description} is not valid.");
            clean.Add((p, Money.Round(row.Allowed!.Value), Text.Optional(row.Shop, "shop", "Shop", 100), Text.Optional(row.Phone, "phone", "Shop phone", 40)));
        }

        if (clean.Select(x => x.Part.EstimateId).Distinct().Count() > 1)
            throw new BusinessRuleException("lines", "These parts are on different estimates. Enter the prices for one estimate at a time, each with its own signed sheet.");
        // The assessor's signed price sheet is attached first, like every amendment.
        // The sheet can run to several pages; each page is a file of its own.
        var sheetIds = (r.SheetDocumentIds ?? []).Concat(r.SheetDocumentId is { } one ? [one] : []).Distinct().ToList();
        var sheets = sheetIds.Count == 0 ? [] : await db.JobDocuments.Where(d => sheetIds.Contains(d.Id) && d.JobId == jobId && d.ReplacedAt == null).ToListAsync(ct);
        if (sheets.Count == 0 || sheets.Count != sheetIds.Count) throw new BusinessRuleException("sheet", "Attach the assessor's signed price sheet.");
        if (sheets.Any(x => x.RevisionId is not null)) throw new BusinessRuleException("sheet", "That sheet already belongs to another assessor visit.");
        var estimates = new EstimateService(db, clock);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var made = new List<object>();
        foreach (var g in clean.GroupBy(x => x.Part.EstimateId))
        {
            var prev = await db.Revisions.AsNoTracking().Where(x => x.EstimateId == g.Key && x.IsLocked).OrderByDescending(x => x.RevisionNo).FirstAsync(ct);
            var name = string.IsNullOrWhiteSpace(r.AssessorName) ? prev.AssessorName : r.AssessorName;
            var rev = await estimates.StartRevisionAsync(actor, g.Key, new RevisionHeader(date, name, prev.Pen, "Parts prices allowed after the garage's quotation."), ct);
            foreach (var x in g)
            {
                var d = rev.Decisions.First(d => d.LineId == x.Part.Line.LineId);
                d.AllowedAmount = x.Allowed;
                d.PriceShop = x.Shop;
                d.PriceShopPhone = x.Phone;
            }
            foreach (var sheet in sheets)
            {
                sheet.RevisionId = rev.Id;
                sheet.DocumentTypeId = DocumentService.SignedAssessorSheet;
            }
            await db.SaveChangesAsync(ct);
            await estimates.LockRevisionAsync(actor, rev.Id, rev.Version, ct);
            made.Add(new { estimate = g.First().Part.Estimate, rev.RevisionNo });
        }
        Audit.Add(db, clock, actor, "assessor_prices", "job", jobId, after: new { date, revisions = made, parts = clean.Select(x => new { x.Part.Line.LineId, x.Allowed, x.Shop, x.Phone }) }, jobId: jobId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await GetAsync(actor, jobId, ct);
    }

    /// <summary>
    /// Records where each part was bought. Parts on the same shop and bill number go on one bill.
    /// A bill number already used by that shop on another job is refused, so one bill can't be paid twice.
    /// </summary>
    public async Task SavePurchasesAsync(Actor actor, long jobId, SavePurchasesRequest r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.PurchasingEdit);
        var (job, lines) = await LoadJobAsync(jobId, ct);
        var byId = lines.ToDictionary(l => l.Line.LineId);
        if (r.Rows.Any(x => !byId.ContainsKey(x.LineId))) throw new BusinessRuleException("lineId", "A part is no longer on this job. Reload the page.");
        // DR and TR parts wait for the assessor's next visit. Checked before anything is changed.
        foreach (var row in r.Rows.Where(x => x.SupplierId is not null || !string.IsNullOrWhiteSpace(x.BillNo) || x.Cost is not null))
        {
            var (line, report) = (byId[row.LineId].Line, byId[row.LineId].Report);
            if (WaitingDr(line, report))
                throw new BusinessRuleException("lineId", $"{line.Description} is marked {(report == "TR" || line.Code == AssessorCode.TestRun ? "TR" : "DR")}. It can be bought after the assessor checks it again and allows it.");
        }
        var billDate = r.BillDate ?? LocalTime.Today(clock);
        if (billDate > LocalTime.Today(clock)) throw new BusinessRuleException("billDate", "Bill date can't be in the future.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var ids = r.Rows.Select(x => x.LineId).ToList();
        var purchases = await db.PartPurchases.Where(p => ids.Contains(p.LineId)).ToListAsync(ct);
        var newBuys = new List<(PurchaseInput Row, Supplier Supplier, string BillNo, string Key, PaymentTerms Terms, decimal Cost)>();
        var supplierIds = r.Rows.Where(x => x.SupplierId is not null).Select(x => x.SupplierId!.Value).Distinct().ToList();
        var suppliers = await db.Suppliers.Where(s => supplierIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);

        // Estimates already on the job's customer bill: their part prices are fixed there.
        var billedEstimates = (await db.InvoiceLines.AsNoTracking()
            .Where(l => db.Invoices.Any(i => i.Id == l.InvoiceId && i.JobId == jobId && i.Kind == InvoiceKind.Customer && !i.IsShortPayment))
            .Select(l => l.Estimate).Distinct().ToListAsync(ct)).ToHashSet();
        foreach (var row in r.Rows)
        {
            var part = byId[row.LineId];
            var line = part.Line;
            var pur = purchases.FirstOrDefault(p => p.LineId == row.LineId);
            if (pur is null) { pur = new PartPurchase { JobId = jobId, LineId = row.LineId }; db.PartPurchases.Add(pur); purchases.Add(pur); }
            pur.PriceCheckedFrom = Text.Optional(row.PriceCheckedFrom, "priceCheckedFrom", "Price checked from", 100);
            var any = row.SupplierId is not null || !string.IsNullOrWhiteSpace(row.BillNo) || row.Cost is not null;
            if (!part.Customer)
            {
                if (row.CustomerOwn) throw new BusinessRuleException("customerOwn", $"{line.Description} is on an insurance claim. A part the customer brings is entered from the shop list as the customer's own part.");
            }
            else if (row.CustomerOwn)
            {
                if (!pur.CustomerOwn && billedEstimates.Contains(part.Estimate))
                    throw new BusinessRuleException("customerOwn", $"{line.Description} is already on the customer's bill.");
                // He brings the part: nothing is bought or charged, only the fitting.
                if (pur.BillLineId is not null) throw new BusinessRuleException("customerOwn", $"{line.Description} is already bought. Cancel that bill first if the customer brings it instead.");
                if (any) throw new BusinessRuleException("customerOwn", $"{line.Description}: a part the customer brings has no shop or bill.");
                pur.CustomerOwn = true;
                pur.SellingPrice = null;
                continue;
            }
            else
            {
                pur.CustomerOwn = false;
                if (row.SellingPrice is { } sp)
                {
                    if (sp < 0 || sp > 100_000_000m) throw new BusinessRuleException("sellingPrice", $"The price for {line.Description} is not valid.");
                    // Once the part is on the customer's bill its price is fixed there; a change goes through a credit note.
                    if (Money.Round(sp) != pur.SellingPrice && billedEstimates.Contains(part.Estimate))
                        throw new BusinessRuleException("sellingPrice", $"{line.Description} is already on the customer's bill. Its price can't change now.");
                    pur.SellingPrice = Money.Round(sp);
                }
                if (any && pur.BillLineId is null && pur.SellingPrice is null)
                    throw new BusinessRuleException("sellingPrice", $"Enter what the customer is charged for {line.Description}.");
            }
            if (pur.BillLineId is not null) continue; // Already on a bill. Change it by cancelling that bill.
            if (!any) continue;
            if (row.SupplierId is not { } sid || !suppliers.TryGetValue(sid, out var sup)) throw new BusinessRuleException("supplierId", $"Choose the shop {line.Description} was bought from.");
            // A part the customer brings has no shop bill: what the garage gives him for it is owed to him on the job.
            var billNo = sup.IsCustomerParts && string.IsNullOrWhiteSpace(row.BillNo) ? $"{job.JobNo}/OWN" : Text.Required(row.BillNo, "billNo", $"Bill number for {line.Description}", 40);
            var key = BillKey(billNo);
            if (key.Length == 0) throw new BusinessRuleException("billNo", $"Bill number for {line.Description} is not valid.");
            if (row.Cost is not { } cost || cost <= 0) throw new BusinessRuleException("cost", $"Enter what was paid for {line.Description}.");
            if (cost > 100_000_000m) throw new BusinessRuleException("cost", "Amount is too large.");
            // The approved price limits what is paid for an insurance part. On the customer's bill the garage sets its own price.
            var approved = part.Customer ? null : ApprovedOf(line);
            if (approved is { } ap && Money.Round(cost) > ap && !Permissions.Has(actor, Permission.PurchaseAboveApproved))
                throw new BusinessRuleException("cost", $"{line.Description} costs {Money.Round(cost) - ap:N0} more than the insurer approved. A purchase above the approved price needs the owner.");
            newBuys.Add((row, sup, billNo, key, sup.IsCustomerParts ? PaymentTerms.Credit : row.Terms ?? PaymentTerms.Credit, Money.Round(cost)));
        }

        foreach (var g in newBuys.GroupBy(b => (b.Supplier.Id, b.Key)))
        {
            var sup = g.First().Supplier;
            var terms = g.Select(x => x.Terms).Distinct().ToList();
            if (terms.Count > 1) throw new BusinessRuleException("terms", $"Bill {g.First().BillNo} from {sup.Name} is marked both cash and credit. Choose one.");
            var bill = await db.SupplierBills.Include(b => b.Lines).FirstOrDefaultAsync(b => b.SupplierId == sup.Id && b.BillKey == g.Key.Key && b.CancelledAt == null, ct);
            if (bill is not null && bill.JobId != jobId)
            {
                var other = bill.JobId is null ? "for the stores" : await db.Jobs.AsNoTracking().Where(j => j.Id == bill.JobId).Select(j => j.JobNo).FirstAsync(ct);
                var first = bill.Lines.FirstOrDefault();
                throw new BusinessRuleException("billNo", $"Bill {bill.BillNo} from {sup.Name} is already recorded {(bill.JobId is null ? other : $"on job {other}")}" +
                    (first is null ? "" : $" ({first.Description}, {bill.Total:N0})") + ". The same bill can't be entered twice. Check the bill with the shop, or enter the correct number.");
            }
            if (bill is not null && bill.Terms != terms[0]) throw new BusinessRuleException("terms", $"Bill {bill.BillNo} from {sup.Name} was saved as {bill.Terms.ToString().ToLowerInvariant()}. Keep the same payment.");
            if (bill is null)
            {
                bill = new SupplierBill
                {
                    SupplierId = sup.Id, BillNo = g.First().BillNo, BillKey = g.Key.Key, JobId = jobId, BillDate = billDate, Terms = terms[0],
                    DueDate = terms[0] == PaymentTerms.Credit ? billDate.AddDays(sup.CreditDays) : null, CreatedAt = clock.Now, CreatedBy = actor.UserId,
                };
                db.SupplierBills.Add(bill);
            }
            var added = 0m;
            var made = new List<(long LineId, SupplierBillLine Line)>();
            foreach (var b in g)
            {
                var bl = new SupplierBillLine { LineId = b.Row.LineId, Description = byId[b.Row.LineId].Line.Description, Amount = b.Cost };
                bill.Lines.Add(bl);
                made.Add((b.Row.LineId, bl));
                added += b.Cost;
            }
            bill.Total += added;
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23505" })
            {
                throw new ConflictException($"Bill {g.First().BillNo} from {sup.Name} was just entered by someone else. Reload the page.");
            }
            foreach (var (lineId, bl) in made) purchases.First(p => p.LineId == lineId).BillLineId = bl.Id;

            var memo = $"Bill {bill.BillNo} from {sup.Name}, {job.JobNo}";
            Ledger.Post(db, clock, actor, bill.BillDate, memo, "supplier_bill", bill.Id, jobId,
                Ledger.Dr(Ledger.Stock, added), Ledger.Cr(Ledger.SupplierPayable, added, sup.Id));
            if (bill.Terms == PaymentTerms.Cash)
            {
                var pay = new SupplierPayment { SupplierId = sup.Id, BillId = bill.Id, Amount = added, PaidOn = bill.BillDate, Method = PayMethod.Cash, Reference = "Cash bill", CreatedAt = clock.Now, CreatedBy = actor.UserId };
                db.SupplierPayments.Add(pay);
                bill.Paid += added;
                await db.SaveChangesAsync(ct);
                Ledger.Post(db, clock, actor, bill.BillDate, $"Cash paid, {memo}", "supplier_payment", pay.Id, jobId,
                    Ledger.Dr(Ledger.SupplierPayable, added, sup.Id), Ledger.Cr(Ledger.Cash, added));
            }
        }
        Audit.Add(db, clock, actor, "save_purchases", "job", jobId,
            after: new
            {
                bought = newBuys.Select(b => new { b.Row.LineId, supplier = b.Supplier.Name, b.BillNo, b.Terms, b.Cost }),
                prices = r.Rows.Where(x => byId[x.LineId].Customer).Select(x => new { x.LineId, x.SellingPrice, x.CustomerOwn }),
            });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("Someone else changed these parts. Reload and try again."); }
        await tx.CommitAsync(ct);
    }

    /// <summary>Pays a bill, never more than what is still owed on it. The version stops a double click paying twice.</summary>
    public async Task PayAsync(Actor actor, long billId, PayBillRequest r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.SupplierPay);
        if (!Enum.IsDefined(r.Method)) throw new BusinessRuleException("method", "Choose how it was paid.");
        if (r.PaidOn > LocalTime.Today(clock)) throw new BusinessRuleException("paidOn", "Payment date can't be in the future.");
        var amount = Money.Round(r.Amount);
        if (amount <= 0) throw new BusinessRuleException("amount", "Enter the amount paid.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var bill = await db.SupplierBills.FromSqlInterpolated($"SELECT *, xmin FROM supplier_bills WHERE id = {billId} FOR UPDATE").Include(b => b.Supplier).FirstOrDefaultAsync(ct)
                   ?? throw new NotFoundException("Bill not found.");
        if (bill.Version != r.Version) throw new ConflictException("This bill has just changed. Reload it before paying.");
        if (bill.CancelledAt is not null) throw new BusinessRuleException("bill", "This bill was cancelled.");
        var balance = bill.Total - bill.Paid;
        if (balance <= 0) throw new BusinessRuleException("amount", "This bill is already paid.");
        if (amount > balance) throw new BusinessRuleException("amount", $"Only {balance:N2} is owed on this bill.");
        if (r.PaidOn < bill.BillDate) throw new BusinessRuleException("paidOn", "Payment date can't be before the bill date.");
        if (r.Method == PayMethod.SetOff)
        {
            await SetOffAsync(actor, bill, amount, r.PaidOn, ct);
            await tx.CommitAsync(ct);
            return;
        }
        var pay = new SupplierPayment
        {
            SupplierId = bill.SupplierId, BillId = bill.Id, Amount = amount, PaidOn = r.PaidOn, Method = r.Method,
            Reference = Text.Optional(r.Reference, "reference", "Reference", 60), CreatedAt = clock.Now, CreatedBy = actor.UserId,
        };
        var fromAccount = Ledger.Cash;
        if (r.Method != PayMethod.Cash)
        {
            if (r.Method == PayMethod.Card && r.CardId is null) throw new BusinessRuleException("cardId", "Choose the card.");
            (fromAccount, pay.BankAccountId, pay.CardId) = await BankService.PayFromAsync(db, r.BankAccountId, r.Method == PayMethod.Card ? r.CardId : null, ct);
        }
        if (r.Method == PayMethod.Cheque)
        {
            // A cheque is owed to the bank until it clears: the shop is paid now, the bank account goes down when it clears.
            pay.ChequeNo = Text.Required(r.ChequeNo, "chequeNo", "Cheque number", 20);
            pay.ChequeDate = r.ChequeDate ?? throw new BusinessRuleException("chequeDate", "Enter the date on the cheque.");
            pay.ChequeState = SupplierChequeState.Written;
            if (await db.SupplierPayments.AnyAsync(p => p.Method == PayMethod.Cheque && p.ChequeNo == pay.ChequeNo.ToUpper() && p.BankAccountId == pay.BankAccountId
                    && p.ChequeState != SupplierChequeState.Cancelled, ct))
                throw new BusinessRuleException("chequeNo", $"Cheque {pay.ChequeNo} from this account is already recorded.");
        }
        db.SupplierPayments.Add(pay);
        bill.Paid += amount;
        await db.SaveChangesAsync(ct);
        var credit = r.Method switch
        {
            PayMethod.Cash => Ledger.Cr(Ledger.Cash, amount),
            PayMethod.Cheque => Ledger.Cr(Ledger.ChequesWritten, amount),
            _ => Ledger.Cr(fromAccount, amount, bank: pay.BankAccountId, card: pay.CardId),
        };
        Ledger.Post(db, clock, actor, r.PaidOn, $"Paid {bill.Supplier!.Name}, bill {bill.BillNo}{(r.Method == PayMethod.Cheque ? $", cheque {pay.ChequeNo}" : "")}", "supplier_payment", pay.Id, bill.JobId,
            Ledger.Dr(Ledger.SupplierPayable, amount, bill.SupplierId), credit);
        Audit.Add(db, clock, actor, "pay_bill", "supplier_bill", bill.Id, new { paid = bill.Paid - amount }, new { amount, r.Method, pay.Reference, pay.ChequeNo, pay.BankAccountId, pay.CardId }, bill.JobId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Cheques written to shops, newest first: those still to clear, or all of them.</summary>
    public async Task<IReadOnlyList<WrittenCheque>> ChequesWrittenAsync(Actor actor, bool openOnly, CancellationToken ct = default)
    {
        Permissions.RequireAny(actor, Permission.SupplierPay, Permission.MoneyView);
        var q = db.SupplierPayments.AsNoTracking().Where(p => p.Method == PayMethod.Cheque);
        if (openOnly) q = q.Where(p => p.ChequeState == SupplierChequeState.Written);
        var rows = await q.OrderByDescending(p => p.Id).Take(500)
            .Join(db.SupplierBills, p => p.BillId, b => b.Id, (p, b) => new { p, b })
            .Join(db.Suppliers, x => x.p.SupplierId, s => s.Id, (x, s) => new { x.p, x.b, Supplier = s.Name })
            .ToListAsync(ct);
        var jobIds = rows.Where(r => r.b.JobId != null).Select(r => r.b.JobId!.Value).Distinct().ToList();
        var jobs = await db.Jobs.AsNoTracking().Where(j => jobIds.Contains(j.Id)).ToDictionaryAsync(j => j.Id, j => j.JobNo, ct);
        var accounts = await db.BankAccounts.AsNoTracking().ToDictionaryAsync(a => a.Id, a => a.Name, ct);
        return rows.Select(r => new WrittenCheque(r.p.Id, r.p.ChequeNo, r.p.ChequeDate ?? r.p.PaidOn, r.p.PaidOn, r.p.Amount, r.p.SupplierId, r.Supplier, r.b.BillNo,
            r.b.JobId, r.b.JobId is { } j ? jobs.GetValueOrDefault(j, "") : "", r.p.BankAccountId, r.p.BankAccountId is { } a ? accounts.GetValueOrDefault(a, "") : "",
            r.p.ChequeState ?? SupplierChequeState.Written, r.p.ChequeStateAt)).ToList();
    }

    /// <summary>
    /// A cheque to a shop clears (the bank account pays it) or is cancelled (the shop is owed the amount again). Either
    /// happens once.
    /// </summary>
    public async Task SupplierChequeAsync(Actor actor, long paymentId, SupplierChequeState to, DateOnly? on, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.SupplierPay);
        if (to is not (SupplierChequeState.Cleared or SupplierChequeState.Cancelled)) throw new BusinessRuleException("state", "Choose cleared or cancelled.");
        var date = on ?? LocalTime.Today(clock);
        if (date > LocalTime.Today(clock)) throw new BusinessRuleException("date", "Date can't be in the future.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var pay = await db.SupplierPayments.FromSqlInterpolated($"SELECT * FROM supplier_payments WHERE id = {paymentId} FOR UPDATE").FirstOrDefaultAsync(ct)
                  ?? throw new NotFoundException("Cheque not found.");
        if (pay.Method != PayMethod.Cheque) throw new BusinessRuleException("state", "This payment is not a cheque.");
        if (pay.ChequeState != SupplierChequeState.Written) throw new BusinessRuleException("state", $"Cheque {pay.ChequeNo} is already {pay.ChequeState?.ToString().ToLowerInvariant()}.");
        var bill = await db.SupplierBills.FromSqlInterpolated($"SELECT *, xmin FROM supplier_bills WHERE id = {pay.BillId} FOR UPDATE").Include(b => b.Supplier).FirstAsync(ct);
        var memo = $"Cheque {pay.ChequeNo} to {bill.Supplier!.Name}, bill {bill.BillNo}";
        if (to == SupplierChequeState.Cleared)
        {
            if (pay.ChequeDate is { } cd && date < cd) throw new BusinessRuleException("date", $"This cheque is dated {cd:d MMM yyyy}. It can't clear before then.");
            Ledger.Post(db, clock, actor, date, $"{memo} cleared", "supplier_cheque", pay.Id, bill.JobId,
                Ledger.Dr(Ledger.ChequesWritten, pay.Amount), Ledger.Cr(Ledger.Bank, pay.Amount, bank: pay.BankAccountId ?? 1));
        }
        else
        {
            Ledger.Post(db, clock, actor, date, $"{memo} cancelled", "supplier_cheque", pay.Id, bill.JobId,
                Ledger.Dr(Ledger.ChequesWritten, pay.Amount), Ledger.Cr(Ledger.SupplierPayable, pay.Amount, bill.SupplierId));
            bill.Paid -= pay.Amount;
        }
        pay.ChequeState = to;
        pay.ChequeStateAt = clock.Now;
        Audit.Add(db, clock, actor, to == SupplierChequeState.Cleared ? "supplier_cheque_cleared" : "supplier_cheque_cancelled", "supplier_bill", bill.Id,
            null, new { pay.ChequeNo, pay.Amount, date }, bill.JobId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// What the garage owes a customer for his own part, taken off what he owes on his bill for the same job instead of paying
    /// him. Recorded as a payment on both sides; no cash or bank moves.
    /// </summary>
    private async Task SetOffAsync(Actor actor, SupplierBill bill, decimal amount, DateOnly date, CancellationToken ct)
    {
        if (bill.Supplier is not { IsCustomerParts: true }) throw new BusinessRuleException("method", "Only what is owed to a customer for his own part can be set off against his bill.");
        if (bill.JobId is not { } jobId) throw new BusinessRuleException("method", "This bill is not on a job.");
        Permissions.Require(actor, Permission.ReceiptsRecord);
        var inv = await db.Invoices.FromSqlInterpolated($"SELECT *, xmin FROM invoices WHERE job_id = {jobId} AND kind = 'Customer' ORDER BY id FOR UPDATE")
            .ToListAsync(ct);
        var open = inv.Where(i => i.Balance > 0).OrderBy(i => i.Id).FirstOrDefault()
            ?? throw new BusinessRuleException("method", "The customer has no bill with anything to pay on this job yet. Make his bill first, or pay him.");
        if (amount > open.Balance) throw new BusinessRuleException("amount", $"His bill {open.Number} has only {open.Balance:N2} left to pay. Set off that much and pay him the rest.");
        var rec = new Receipt
        {
            JobId = jobId, InvoiceId = open.Id, Date = date, Amount = amount, Method = ReceiptMethod.SetOff, Reference = $"OWN PART, {bill.BillNo}",
            CreatedAt = clock.Now, CreatedBy = actor.UserId,
            Number = $"RC{date.Year}/{await Counters.NextAsync(db, $"RC:{date.Year}", ct):000000}",
        };
        db.Receipts.Add(rec);
        open.Received += amount;
        var pay = new SupplierPayment
        {
            SupplierId = bill.SupplierId, BillId = bill.Id, Amount = amount, PaidOn = date, Method = PayMethod.SetOff,
            Reference = $"SET OFF {rec.Number}", CreatedAt = clock.Now, CreatedBy = actor.UserId,
        };
        db.SupplierPayments.Add(pay);
        bill.Paid += amount;
        await db.SaveChangesAsync(ct);
        Ledger.Post(db, clock, actor, date, $"Own part set off against {open.Number}, bill {bill.BillNo}", "supplier_payment", pay.Id, jobId,
            Ledger.Dr(Ledger.SupplierPayable, amount, bill.SupplierId), Ledger.Cr(Ledger.CustomerReceivable, amount));
        Audit.Add(db, clock, actor, "set_off_own_part", "supplier_bill", bill.Id, null, new { amount, invoice = open.Number, receipt = rec.Number }, jobId);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Cancels a bill entered by mistake. Owner only, and only while nothing has been paid on credit.</summary>
    public async Task CancelBillAsync(Actor actor, long billId, string? reason, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.BillsCancel);
        var why = Text.Required(reason, "reason", "Reason", 200);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var bill = await db.SupplierBills.FromSqlInterpolated($"SELECT *, xmin FROM supplier_bills WHERE id = {billId} FOR UPDATE")
            .Include(b => b.Supplier).Include(b => b.Lines).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Bill not found.");
        if (bill.CancelledAt is not null) throw new BusinessRuleException("bill", "This bill is already cancelled.");
        var payments = await db.SupplierPayments.Where(p => p.BillId == bill.Id).ToListAsync(ct);
        if (payments.Any(p => p.Method != PayMethod.Cash || p.Reference != "Cash bill"))
            throw new BusinessRuleException("bill", "Payments have been made on this bill. It can't be cancelled.");
        // Reverse every entry this bill made, then free its parts so they can be bought again.
        var sources = payments.Select(p => p.Id).ToList();
        var entries = await db.Journal.Include(e => e.Lines).AsNoTracking()
            .Where(e => (e.Source == "supplier_bill" && e.SourceId == bill.Id) || (e.Source == "supplier_payment" && sources.Contains(e.SourceId))).ToListAsync(ct);
        foreach (var e in entries)
            Ledger.Post(db, clock, actor, LocalTime.Today(clock), $"Reversal: {e.Memo}", "reversal", e.Id, e.JobId,
                e.Lines.Select(l => new Ledger.Leg(l.AccountCode, l.Credit, l.Debit, l.SupplierId, l.BankAccountId, l.CardId)).ToArray());
        var lineIds = bill.Lines.Select(l => l.Id).ToList();
        foreach (var p in await db.PartPurchases.Where(p => p.BillLineId != null && lineIds.Contains(p.BillLineId.Value)).ToListAsync(ct))
            p.BillLineId = null;
        bill.CancelledAt = clock.Now;
        bill.CancelledBy = actor.UserId;
        bill.CancelReason = why;
        Audit.Add(db, clock, actor, "cancel_bill", "supplier_bill", bill.Id, new { bill.BillNo, bill.Total }, new { why }, bill.JobId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<PurchasingOverview> OverviewAsync(Actor actor, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var open = await db.Jobs.AsNoTracking().Where(j => j.Status != JobStatus.Closed && j.Status != JobStatus.Cancelled)
            .Where(j => j.Estimates.Any(e => e.Lines.Any(l => l.Section == Section.Parts))).Select(j => j.Id).ToListAsync(ct);
        var jobs = new List<PurchasingJob>();
        foreach (var id in open)
        {
            var g = await GetAsync(actor, id, ct);
            var parts = g.Parts.Where(p => p.Stage != PartStage.WaitingDr).ToList();
            if (parts.Count == 0) continue;
            jobs.Add(new PurchasingJob(g.JobId, g.JobNo, g.Province, g.PlateNo, g.Vehicle, g.Insurer, parts.Count,
                parts.Count(p => p.Bought is not null), parts.Count(p => p.Bought is null), g.ApprovedTotal, g.CostTotal,
                parts.Count(p => p.Bought?.ReceivedAt != null), parts.Count(p => p.Bought?.AllocatedAt != null)));
        }
        var credit = await db.SupplierBills.AsNoTracking().Include(b => b.Supplier).Include(b => b.Lines)
            .Where(b => b.CancelledAt == null && b.Total > b.Paid).OrderBy(b => b.DueDate).ThenBy(b => b.Id).Take(100).ToListAsync(ct);
        var jobIds = credit.Where(c => c.JobId != null).Select(c => c.JobId!.Value).Distinct().ToList();
        var jobInfo = await db.Jobs.AsNoTracking().Where(j => jobIds.Contains(j.Id))
            .Select(j => new { j.Id, j.JobNo, j.Vehicle!.PlateNo }).ToDictionaryAsync(j => j.Id, ct);
        var suppliers = (await SuppliersAsync(actor, ct)).Where(s => s.Balance > 0).OrderByDescending(s => s.Balance).ToList();
        return new PurchasingOverview(jobs.OrderByDescending(j => j.Waiting).ThenBy(j => j.JobNo).ToList(),
            credit.Select(b => b.JobId is { } j ? Row(b, jobInfo[j].JobNo, jobInfo[j].PlateNo) : Row(b, "Stores", "")).ToList(), suppliers);
    }
}
