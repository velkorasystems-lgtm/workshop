using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

public sealed record SheetHeader(string JobNo, string Province, string PlateNo, string Make, string Model, string Customer, string Address,
    string Phone, string Insurer, JobType JobType);

/// <summary>
/// One row as shown and printed. Issued is what stores had already given the job before the sheet was locked
/// (units, or grams of that colour); the sheet's quantity can't be less than that.
/// </summary>
public sealed record SheetLine(long? RowId, CostSheetPart Part, CostRowKind Kind, string Label, string Detail, long? StockItemId, string Unit,
    decimal? Quantity, decimal Issued, decimal? Rate, decimal Amount, string ColourCode, string ColourName, decimal? ChargeAmount,
    long? SupplierId, string BillNo, PaymentTerms? Terms, string Note, string? Problem);

/// <summary>A labour line: what was done, on which bill, who did it and his pay.</summary>
public sealed record LabourLineView(string Description, decimal Amount, string Bill = "", long? BillId = null, long? EmployeeId = null, string Name = "");

/// <summary>A section's labour on one bill.</summary>
public sealed record LabourBill(string Bill, long? BillId, decimal Amount, string Note);

public sealed record LabourView(WorkSection Section, string Title, IReadOnlyList<LabourLineView> Lines, decimal Amount,
    IReadOnlyList<string> People, bool FromPanels, string Note, IReadOnlyList<LabourBill>? ByBill = null);

/// <summary>A bill on the job, for choosing where labour goes.</summary>
public sealed record BillChoice(long? Id, string Name);

/// <summary>One line of the job's cost summary. Group is Painting, Denting or Other; IsTotal marks a group's total.</summary>
public sealed record CostSummaryLine(string Name, decimal Amount, string Group = "", bool IsTotal = false);

public sealed record CostSheetView(long JobId, SheetHeader Header, uint? Version, string State, IReadOnlyList<JobStep> Steps,
    IReadOnlyList<SheetLine> Paint, IReadOnlyList<SheetLine> Denting, IReadOnlyList<SheetLine> Insurance, IReadOnlyList<LabourView> Labour,
    decimal PaintTotal, decimal RightTotal, IReadOnlyList<string> Painters, IReadOnlyList<string> Denters,
    bool SignedByStoreKeeper, bool SignedByWorkshopManager, string Note, string? EnteredBy, string? LockedBy,
    IReadOnlyList<CostSummaryLine> Summary, decimal Total, IReadOnlyList<string> Blocking, bool CanSave, bool CanLock,
    IReadOnlyList<BillChoice>? Bills = null, decimal? PaintRate = null,
    IReadOnlyList<MaterialCharge>? Selling = null, bool Traditional = false, PaintSheet? Painting = null);

/// <summary>
/// The painted lines on the costing sheet, each with the share of a panel the painter is paid (the workshop manager's
/// note: a quarter, a half, three quarters or the full panel), at the rate per panel. ByPanels is false when the workshop
/// manager set one amount for the painting instead.
/// </summary>
public sealed record PaintSheet(uint JobVersion, decimal Rate, bool RateSet, bool ByPanels, IReadOnlyList<PaintLine> Lines);

public sealed record SheetEntryInput(long? RowId, CostSheetPart Part, long? StockItemId, string? ColourCode, decimal Quantity, decimal? Amount,
    long? SupplierId, string? BillNo, PaymentTerms? Terms, string? Note);

/// <summary>A labour line as the accountant types it from the workshop manager's paper. Bill is empty for the customer's bill.</summary>
public sealed record LabourInput(WorkSection Section, string? Description, decimal Amount, long? Bill = null, long? EmployeeId = null);

public sealed record CostSheetSave(uint? Version, IReadOnlyList<SheetEntryInput> Entries, IReadOnlyList<LabourInput> Labour,
    bool SignedByStoreKeeper, bool SignedByWorkshopManager, string? Note, long? PainterId = null);

public sealed record CostRowView(long Id, CostSheetPart Part, string Label, string Detail, CostRowKind Kind, long? StockItemId, string? StockItemName,
    string? Unit, int SortOrder, bool IsActive);

public sealed record CostRowInput(long? Id, CostSheetPart Part, string? Label, string? Detail, CostRowKind Kind, long? StockItemId, bool IsActive);

/// <summary>
/// The costing sheet. The garage keeps its paper sheet: printed with the work order, filled by hand, signed by the store keeper and
/// the workshop manager. The store keeper, who marked what was taken, enters the quantities; rates come from stores and paint formulas, so the cost works itself out.
/// Someone other than the typist checks it against the paper and locks it. Locking takes the materials out of stock (anything stores
/// already issued to the job counts towards the sheet, so nothing is counted twice), allocates the parts and writes each worker's pay.
/// </summary>
public sealed class CostingService(WorkshopDb db, IClock clock)
{
    private static readonly WorkSection[] LabourOrder = [WorkSection.Denting, WorkSection.Painting, WorkSection.Mechanical, WorkSection.SpareParts, WorkSection.Misc];

    private static string LabourTitle(WorkSection s) => s switch
    {
        WorkSection.Denting => "Denting and tinkering",
        WorkSection.Painting => "Painting",
        WorkSection.Mechanical => "Mechanical section (labour)",
        WorkSection.SpareParts => "Spare parts fitting",
        _ => "Other work",
    };

    private static WorkSection SectionOf(CostSheetPart p) => p switch
    {
        CostSheetPart.Paint => WorkSection.Painting,
        CostSheetPart.Denting => WorkSection.Denting,
        _ => WorkSection.Misc,
    };

    private static CostSheetPart PartOf(WorkSection? s) => s switch
    {
        WorkSection.Painting => CostSheetPart.Paint,
        WorkSection.Denting => CostSheetPart.Denting,
        _ => CostSheetPart.InsuranceConsumables,
    };

    private static void RequireViewer(Actor actor) =>
        Permissions.RequireAny(actor, Permission.CostSheetEnter, Permission.CostSheetLock, Permission.MoneyView);

    /// <summary>The bills labour can go on: each claim, and the customer's bill when the job has customer work.</summary>
    private static List<BillChoice> BillChoices(Job job)
    {
        var list = Bills.ClaimHeads(job).Select(h => new BillChoice(h.Id, Bills.Name(job, h.Id))).ToList();
        if (list.Count == 0 || job.Estimates.Any(e => Bills.Of(job, e) is null)) list.Add(new BillChoice(null, Bills.Name(job, null)));
        return list;
    }

    /// <summary>Pay owed to one person for one section on one bill.</summary>
    private sealed record Earn(long EmployeeId, WorkSection Section, long? Bill, decimal Amount);

    /// <summary>
    /// The job's labour, section by section and bill by bill, and who is paid what. Painting comes from the panels painted on
    /// each bill at the rate per panel, shared between the painters by their share. Other sections come from the lines the
    /// accountant entered. Jobs entered before 1.5.0 keep the section amount the workshop manager set, split by share.
    /// </summary>
    private async Task<(List<(WorkOrderSection Section, decimal Amount, List<LabourBill> ByBill)> Sections, List<Earn> Earns, PaintLabour Paint)>
        LabourAsync(long jobId, CancellationToken ct)
    {
        var job = await JobWork.LoadJobAsync(db, jobId, ct);
        var pct = (await db.Profile.AsNoTracking().FirstOrDefaultAsync(ct))?.DefaultCustomerPercent ?? 50m;
        var paint = await JobWork.PaintAsync(db, job, JobWork.Lines(job, pct), ct);
        var sections = await db.WorkSections.AsNoTracking().Include(s => s.Assignments).Where(s => s.JobId == jobId).ToListAsync(ct);
        var lines = await db.LabourLines.AsNoTracking().Where(l => l.JobId == jobId).OrderBy(l => l.Id).ToListAsync(ct);
        var result = new List<(WorkOrderSection, decimal, List<LabourBill>)>();
        var earns = new List<Earn>();

        // Shares are rounded; any cent left over goes to the first person so the total is exact.
        void Split(WorkOrderSection s, long? bill, decimal amount)
        {
            if (amount <= 0 || s.Assignments.Count == 0) return;
            var given = s.Assignments.All(a => a.Amount is not null) && s.Assignments.Sum(a => a.Amount!.Value) == amount;
            var shares = s.Assignments.OrderByDescending(a => a.SharePercent).ThenBy(a => a.EmployeeId)
                .Select(a => (a.EmployeeId, Amount: given ? a.Amount!.Value : Money.Share(amount, a.SharePercent))).ToList();
            var cents = amount - shares.Sum(x => x.Amount);
            shares[0] = (shares[0].EmployeeId, shares[0].Amount + cents);
            earns.AddRange(shares.Where(x => x.Amount != 0).Select(x => new Earn(x.EmployeeId, s.Section, bill, x.Amount)));
        }

        foreach (var s in sections)
        {
            var byBill = new List<LabourBill>();
            if (s.Section == WorkSection.Painting)
            {
                if (s.JobAmount is { } set)
                {
                    // Set by the workshop manager before 1.5.0: shared across the bills by their panels.
                    var parts = Money.Allocate(set, paint.Bills.Select(b => b.Panels).ToList());
                    for (var i = 0; i < paint.Bills.Count; i++) byBill.Add(new LabourBill(paint.Bills[i].BillName, paint.Bills[i].Bill, parts[i], "Set on the work order"));
                    if (paint.Bills.Count == 0) byBill.Add(new LabourBill(Bills.Name(job, null), null, set, "Set on the work order"));
                }
                else byBill.AddRange(paint.Bills.Select(b => new LabourBill(b.BillName, b.Bill, b.Amount, $"{b.Panels:0.##} {(b.Panels == 1 ? "panel" : "panels")} at {paint.Rate:#,0.##}")));
                foreach (var b in byBill) Split(s, b.BillId, b.Amount);
            }
            else
            {
                var mine = lines.Where(l => l.Section == s.Section).ToList();
                if (mine.Count > 0)
                {
                    foreach (var l in mine)
                        if (l.EmployeeId is { } e) { if (l.Amount != 0) earns.Add(new Earn(e, s.Section, l.ClaimEstimateId, l.Amount)); }
                        else Split(s, l.ClaimEstimateId, l.Amount);
                    byBill.AddRange(mine.GroupBy(l => l.ClaimEstimateId).Select(g => new LabourBill(Bills.Name(job, g.Key), g.Key, g.Sum(l => l.Amount), "")));
                }
                else if (s.JobAmount is { } set && set > 0)
                {
                    byBill.Add(new LabourBill(Bills.Name(job, null), null, set, "Set on the work order"));
                    Split(s, null, set);
                }
            }
            result.Add((s, byBill.Sum(b => b.Amount), byBill));
        }
        return (result, earns, paint);
    }

    // ------------------------------------------------------------------ reading

    private sealed record Loaded(Job Job, CostingSheet? Sheet, List<CostSheetRow> Rows, List<CostSheetEntry> Entries, Dictionary<long, StockItem> Items,
        Dictionary<long, (decimal Qty, decimal Value, WorkSection? Section)> Issued, Dictionary<string, (decimal Grams, decimal Value)> Mixed, Dictionary<string, (string Name, decimal? PerGram)> Formulas,
        List<(SupplierBillLine Line, string BillNo, long SupplierId)> Outside);

    private async Task<Loaded> LoadAsync(Actor actor, long jobId, CancellationToken ct)
    {
        var job = await db.Jobs.AsNoTracking().Include(j => j.Vehicle).Include(j => j.Customer).Include(j => j.Estimates).FirstOrDefaultAsync(j => j.Id == jobId, ct)
                  ?? throw new NotFoundException("Job not found.");
        var sheet = await db.CostingSheets.AsNoTracking().FirstOrDefaultAsync(c => c.JobId == jobId, ct);
        var rows = await db.CostSheetRows.AsNoTracking().OrderBy(r => r.Part).ThenBy(r => r.SortOrder).ThenBy(r => r.Id).ToListAsync(ct);
        var entries = await db.CostSheetEntries.AsNoTracking().Where(e => e.JobId == jobId).OrderBy(e => e.Id).ToListAsync(ct);

        // What stores issued (less returns) and what paint was mixed for the job before the sheet was locked.
        var moves = await db.StockMovements.AsNoTracking().Where(m => m.JobId == jobId && (m.Type == MovementType.Issue || m.Type == MovementType.Return)).ToListAsync(ct);
        var issued = moves.GroupBy(m => m.ItemId).ToDictionary(g => g.Key, g => (Qty: -g.Sum(m => m.Quantity), Value: -g.Sum(m => m.Value), Section: g.OrderBy(m => m.Id).Last().Section));
        var mixes = await db.PaintMixes.AsNoTracking().Where(m => m.JobId == jobId).ToListAsync(ct);
        var mixed = mixes.GroupBy(m => PaintService.ColourKey(m.ColourCode)).ToDictionary(g => g.Key, g => (Grams: g.Sum(m => m.Grams), Value: g.Sum(m => m.Total)));

        var itemIds = rows.Where(r => r.StockItemId != null).Select(r => r.StockItemId!.Value)
            .Concat(entries.Where(e => e.StockItemId != null).Select(e => e.StockItemId!.Value)).Concat(issued.Keys).Distinct().ToList();
        var items = await db.StockItems.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);

        var paintSvc = new PaintService(db, clock);
        var formulas = new Dictionary<string, (string, decimal?)>();
        foreach (var code in entries.Where(e => e.Kind == CostRowKind.Paint && e.ColourCode != "").Select(e => e.ColourCode).Distinct())
        {
            var f = await paintSvc.FormulaForCodeAsync(code, ct);
            decimal? perGram = null;
            if (f is not null)
            {
                var p = await paintSvc.PreviewAsync(actor with { Role = Role.Owner }, f.Id, 1000m, ct);
                perGram = Math.Round(p.Total / 1000m, 4, MidpointRounding.AwayFromZero);
            }
            formulas[PaintService.ColourKey(code)] = (f?.Name ?? "", perGram);
        }

        var outside = await db.SupplierBillLines.AsNoTracking().Where(l => l.LineId == null && l.StockItemId == null)
            .Join(db.SupplierBills.Where(b => b.JobId == jobId && b.CancelledAt == null), l => l.BillId, b => b.Id, (l, b) => new { l, b.BillNo, b.SupplierId })
            .ToListAsync(ct);
        return new Loaded(job, sheet, rows, entries, items, issued, mixed, formulas, outside.Select(o => (o.l, o.BillNo, o.SupplierId)).ToList());
    }

    private static List<SheetLine> BuildLines(Loaded d, bool locked)
    {
        var lines = new List<SheetLine>();
        var shownItems = new HashSet<long>();
        var shownCodes = new HashSet<string>();

        SheetLine Stock(long? rowId, CostSheetPart part, string label, string detail, long? itemId, CostSheetEntry? e)
        {
            var item = itemId is { } id ? d.Items.GetValueOrDefault(id) : null;
            var iss = itemId is { } i2 && shownItems.Add(i2) ? d.Issued.GetValueOrDefault(i2) : default;
            var qty = e?.Quantity;
            string? problem = null;
            if (item is null && (qty ?? 0) > 0) problem = "Not linked to a stores item. Link it in Settings, Costing sheet rows.";
            else if (iss.Qty > 0 && (qty ?? 0) < iss.Qty && !locked) problem = $"Stores issued {iss.Qty:0.####}. Enter at least that, or return the rest to stores first.";
            var extra = Math.Max(0, (qty ?? 0) - iss.Qty);
            var amount = Money.Round(iss.Value + extra * (item?.AvgCost ?? 0));
            return new SheetLine(rowId, part, CostRowKind.Stock, label, detail, itemId, item?.Unit ?? "", qty, iss.Qty, item?.AvgCost, amount, "", "", null, null, "", null, e?.Note ?? "", problem);
        }

        foreach (var part in new[] { CostSheetPart.Paint, CostSheetPart.Denting, CostSheetPart.InsuranceConsumables })
        {
            foreach (var r in d.Rows.Where(r => r.Part == part))
            {
                var e = d.Entries.FirstOrDefault(x => x.RowId == r.Id);
                if (!r.IsActive && e is null) continue;
                switch (r.Kind)
                {
                    case CostRowKind.Stock:
                        lines.Add(Stock(r.Id, part, r.Label, r.Detail, r.StockItemId, e));
                        break;
                    case CostRowKind.Paint:
                    {
                        var key = PaintService.ColourKey(e?.ColourCode ?? "");
                        var mix = key != "" && shownCodes.Add(key) ? d.Mixed.GetValueOrDefault(key) : default;
                        var f = key != "" ? d.Formulas.GetValueOrDefault(key) : default;
                        var grams = e?.Quantity;
                        string? problem = null;
                        if ((grams ?? 0) > 0 && key == "") problem = "Write the colour code.";
                        else if ((grams ?? 0) > 0 && f.PerGram is null && !locked) problem = $"No paint formula for code {e!.ColourCode}. Import it in Paint mixing first.";
                        else if (mix.Grams > 0 && (grams ?? 0) < mix.Grams && !locked) problem = $"{mix.Grams:0} g of this colour was already mixed for the job. Enter at least that.";
                        var amount = Money.Round(mix.Value + Math.Max(0, (grams ?? 0) - mix.Grams) * (f.PerGram ?? 0));
                        lines.Add(new SheetLine(r.Id, part, CostRowKind.Paint, r.Label, r.Detail, null, "g", grams, mix.Grams, f.PerGram, amount, e?.ColourCode ?? "", f.Name ?? "",
                            null, null, "", null, e?.Note ?? "", problem));
                        break;
                    }
                    default:
                    {
                        string? problem = null;
                        if (e?.Amount is > 0 && !locked && (e.SupplierId is null || e.BillNo == "" || e.Terms is null)) problem = "Choose the shop, the bill number and cash or credit.";
                        lines.Add(new SheetLine(r.Id, part, CostRowKind.Charge, r.Label, r.Detail, null, "", null, 0, null, e?.Amount ?? 0, "", "", e?.Amount,
                            e?.SupplierId, e?.BillNo ?? "", e?.Terms, e?.Note ?? "", problem));
                        break;
                    }
                }
            }
            // Paint mixed for the job in a colour that no paint row names yet: the paper must show it too.
            if (part == CostSheetPart.Paint)
                foreach (var (key, mix) in d.Mixed.Where(x => x.Value.Grams > 0 && !shownCodes.Contains(x.Key)).ToList())
                    lines.Add(new SheetLine(null, part, CostRowKind.Paint, "Paint mixed for this job", "", null, "g", null, mix.Grams, null, Money.Round(mix.Value), key, "",
                        null, null, "", null, "", locked ? null : $"Colour {key} was mixed for this job. Write it on one of the paint rows."));
            // Extra lines written under the printed rows, then anything stores issued that is not on the sheet yet.
            foreach (var e in d.Entries.Where(x => x.RowId == null && x.Part == part))
                lines.Add(Stock(null, part, d.Items.GetValueOrDefault(e.StockItemId ?? 0)?.Name ?? "Unknown item", "", e.StockItemId, e));
            foreach (var (itemId, iss) in d.Issued.Where(x => x.Value.Qty != 0 && !shownItems.Contains(x.Key) && PartOf(x.Value.Section) == part).ToList())
                lines.Add(Stock(null, part, d.Items.GetValueOrDefault(itemId)?.Name ?? "Item", "", itemId, null) with { Note = "Issued by stores" });
        }
        return lines;
    }

    public async Task<CostSheetView> GetAsync(Actor actor, long jobId, CancellationToken ct = default)
    {
        RequireViewer(actor);
        var d = await LoadAsync(actor, jobId, ct);
        var locked = d.Sheet?.AllocatedAt is not null;
        var lines = BuildLines(d, locked);

        var sections = await db.WorkSections.AsNoTracking().Include(s => s.Assignments).ThenInclude(a => a.Employee).Where(s => s.JobId == jobId).ToListAsync(ct);
        var labourLines = await db.LabourLines.AsNoTracking().Where(l => l.JobId == jobId).OrderBy(l => l.Id).ToListAsync(ct);
        var (labourBySection, earns, paint) = await LabourAsync(jobId, ct);
        var names = await db.Employees.AsNoTracking().ToDictionaryAsync(e => e.Id, e => e.Name, ct);
        var labour = new List<LabourView>();
        foreach (var sec in LabourOrder)
        {
            var s = sections.FirstOrDefault(x => x.Section == sec);
            if (s is null) continue;
            var people = s.Assignments.OrderByDescending(a => a.SharePercent).Select(a => a.Employee!.Name).ToList();
            var (_, amount, byBill) = labourBySection.First(x => x.Section.Id == s.Id);
            if (sec == WorkSection.Painting)
            {
                var note = s.JobAmount is not null ? "Set by the workshop manager on the work order"
                    : paint.Panels == 0 ? "No paint lines yet" : $"{paint.Panels:0.##} {(paint.Panels == 1 ? "panel" : "panels")} at {paint.Rate:#,0.##} a panel";
                labour.Add(new LabourView(sec, LabourTitle(sec), [], amount, people, s.JobAmount is null, note, byBill));
                continue;
            }
            var mine = labourLines.Where(l => l.Section == sec).Select(l => new LabourLineView(l.Description, l.Amount, Bills.Name(d.Job, l.ClaimEstimateId),
                l.ClaimEstimateId, l.EmployeeId, l.EmployeeId is { } e ? names.GetValueOrDefault(e, "") : "")).ToList();
            labour.Add(new LabourView(sec, LabourTitle(sec), mine, amount, people, false,
                mine.Count == 0 && s.JobAmount is not null ? "Set by the workshop manager on the work order" : "", byBill));
        }

        var parts = await db.SupplierBillLines.AsNoTracking().Where(l => l.LineId != null)
            .Join(db.SupplierBills.Where(b => b.JobId == jobId && b.CancelledAt == null), l => l.BillId, b => b.Id, (l, b) => l).ToListAsync(ct);
        // Bills made from the sheet's own charge rows at lock are already in the sheet; only older outside work is added here.
        var fromSheet = d.Entries.Where(e => e.Kind == CostRowKind.Charge && e.SupplierId != null).Select(e => (e.SupplierId!.Value, e.BillNo.Trim().ToUpperInvariant())).ToHashSet();
        var outsideTotal = d.Outside.Where(o => !fromSheet.Contains((o.SupplierId, o.BillNo.Trim().ToUpperInvariant()))).Sum(o => o.Line.Amount);
        var paintTotal = lines.Where(l => l.Part == CostSheetPart.Paint).Sum(l => l.Amount);
        var mechanical = labour.Where(l => l.Section == WorkSection.Mechanical).Sum(l => l.Amount);
        var rightTotal = lines.Where(l => l.Part != CostSheetPart.Paint).Sum(l => l.Amount) + mechanical;
        // The job's cost by kind of work: painting and denting each split into materials and labour, as the garage reads it.
        decimal LabourOf(WorkSection w) => labour.Where(l => l.Section == w).Sum(l => l.Amount);
        var dentMaterials = lines.Where(l => l.Part == CostSheetPart.Denting).Sum(l => l.Amount);
        var summary = new List<CostSummaryLine>
        {
            new("Painting materials", paintTotal, "Painting"),
            new("Painting labour", LabourOf(WorkSection.Painting), "Painting"),
            new("Painting cost", paintTotal + LabourOf(WorkSection.Painting), "Painting", true),
            new("Denting materials", dentMaterials, "Denting"),
            new("Denting labour", LabourOf(WorkSection.Denting), "Denting"),
            new("Denting cost", dentMaterials + LabourOf(WorkSection.Denting), "Denting", true),
            new("Spare parts", parts.Sum(p => p.Amount), "Other"),
            new("Insurance other consumables", lines.Where(l => l.Part == CostSheetPart.InsuranceConsumables).Sum(l => l.Amount), "Other"),
        };
        foreach (var l in labour.Where(l => l.Section is not (WorkSection.Painting or WorkSection.Denting)))
            summary.Add(new CostSummaryLine(l.Title, l.Amount, "Other"));
        if (outsideTotal > 0) summary.Add(new CostSummaryLine("Outside work recorded earlier", outsideTotal, "Other"));

        var blocking = new List<string>();
        if (sections.Count == 0) blocking.Add("The job has no work order yet.");
        else if (sections.Any(s => s.Status < SectionStatus.Done)) blocking.Add("Every work order section must be done before the sheet is locked.");
        var notReceived = parts.Count(p => p.ReceivedAt is null);
        if (notReceived > 0) blocking.Add($"{notReceived} {(notReceived == 1 ? "part has" : "parts have")} not been received by the stores.");
        if (!locked)
        {
            if (d.Sheet?.EnteredAt is null) blocking.Add("The sheet has not been typed in yet.");
            if (d.Sheet is { } sh && (!sh.SignedByStoreKeeper || !sh.SignedByWorkshopManager)) blocking.Add("Tick that the store keeper and the workshop manager signed the paper.");
            var problems = lines.Where(l => l.Problem is not null).ToList();
            if (problems.Count > 0) blocking.Add($"{problems.Count} {(problems.Count == 1 ? "row needs" : "rows need")} attention: {string.Join("; ", problems.Take(3).Select(p => $"{p.Label}{(p.Detail != "" ? " " + p.Detail : "")}"))}{(problems.Count > 3 ? "..." : "")}.");
            foreach (var l in labour.Where(l => l.Amount > 0 && earns.Where(e => e.Section == l.Section).Sum(e => e.Amount) != l.Amount))
                blocking.Add($"{l.Title} has an amount with nobody to pay it to. Name the person on the line or on the work order.");
        }

        var userIds = new[] { d.Sheet?.EnteredBy, d.Sheet?.AllocatedBy }.Where(x => x != null).Select(x => x!.Value).ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        string? Who(long? id) => id is { } x ? users.GetValueOrDefault(x) : null;
        string When(DateTimeOffset? t)
        {
            if (t is not { } v) return "";
            var l = LocalTime.ToLocal(v);
            return $"{l:d MMM}, {l:h.mm} {(l.Hour < 12 ? "am" : "pm")}";
        }
        var steps = new List<JobStep>
        {
            new("Printed with the work order", sections.Count > 0 ? "done" : "current", sections.Count > 0 ? LocalTime.ToLocal(sections.Min(s => s.CreatedAt)).ToString("d MMM") : null),
            new("Filled and signed in the workshop", d.Sheet?.SignedByStoreKeeper == true && d.Sheet.SignedByWorkshopManager ? "done" : sections.Count > 0 ? "current" : "todo", null),
            new("Typed into the system", d.Sheet?.EnteredAt is not null ? "done" : "todo", d.Sheet?.EnteredAt is null ? null : $"{When(d.Sheet.EnteredAt)}, {Who(d.Sheet.EnteredBy)}"),
            new("Checked and locked", locked ? "done" : d.Sheet?.EnteredAt is not null ? "current" : "todo", locked ? $"{When(d.Sheet!.AllocatedAt)}, {Who(d.Sheet.AllocatedBy)}" : null),
        };

        var j = d.Job;
        var v = j.Vehicle!;
        var insurer = j.InsurerId is { } iid ? await db.Insurers.AsNoTracking().Where(i => i.Id == iid).Select(i => i.Name).FirstOrDefaultAsync(ct) ?? "" : "";
        var header = new SheetHeader(j.JobNo, v.Province, v.PlateNo, v.Make, v.Model, j.Customer?.Name ?? "", j.Customer?.Address ?? "", j.Customer?.Phone ?? "", insurer, j.JobType);
        var canEdit = !locked && Permissions.Has(actor, Permission.CostSheetEnter);
        var canLock = !locked && blocking.Count == 0 && Permissions.Has(actor, Permission.CostSheetLock)
                      && (Roles.IsTop(actor.Role) || d.Sheet?.EnteredBy != actor.UserId);
        return new CostSheetView(jobId, header, d.Sheet?.Version, locked ? "Locked" : d.Sheet?.EnteredAt is not null ? "Entered" : "Not entered", steps,
            lines.Where(l => l.Part == CostSheetPart.Paint).ToList(), lines.Where(l => l.Part == CostSheetPart.Denting).ToList(),
            lines.Where(l => l.Part == CostSheetPart.InsuranceConsumables).ToList(), labour, paintTotal, rightTotal,
            labour.Where(l => l.Section == WorkSection.Painting).SelectMany(l => l.People).ToList(),
            labour.Where(l => l.Section == WorkSection.Denting).SelectMany(l => l.People).ToList(),
            d.Sheet?.SignedByStoreKeeper ?? false, d.Sheet?.SignedByWorkshopManager ?? false, d.Sheet?.Note ?? "",
            Who(d.Sheet?.EnteredBy), Who(d.Sheet?.AllocatedBy), summary, summary.Where(s => !s.IsTotal).Sum(s => s.Amount), blocking, canEdit, canLock,
            BillChoices(d.Job), paint.Rate,
            // The stores items on the sheet at their selling price. A job with no claim bills these to the customer.
            (await Materials.LoadAsync(db, [jobId], ct)).GetValueOrDefault(jobId) ?? [], Materials.IsTraditional(d.Job),
            new PaintSheet(d.Job.Version, paint.Rate, paint.RateSet,
                sections.FirstOrDefault(s => s.Section == WorkSection.Painting)?.JobAmount is null, paint.Lines));
    }

    // ------------------------------------------------------------------ typing it in

    public async Task SaveAsync(Actor actor, long jobId, CostSheetSave r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.CostSheetEnter);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var job = await db.Jobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == jobId, ct) ?? throw new NotFoundException("Job not found.");
        if (job.JobType == JobType.Repaint) throw new BusinessRuleException("job", "A repaint has its own costing sheet.");
        if (job.Status == JobStatus.Cancelled) throw new BusinessRuleException("sheet", "This job is cancelled.");
        var sheet = await db.CostingSheets.FromSqlInterpolated($"SELECT *, xmin FROM costing_sheets WHERE job_id = {jobId} FOR UPDATE").FirstOrDefaultAsync(ct);
        if (sheet is not null && sheet.Version != r.Version) throw new ConflictException("Someone else saved this sheet. Reload it and type your changes again.");
        if (sheet is null && r.Version is not null) throw new ConflictException("The sheet has changed. Reload it.");
        if (sheet?.AllocatedAt is not null) throw new BusinessRuleException("sheet", "This sheet is locked. It can't be changed.");

        // The workshop manager says who painted; when the work order doesn't name him yet, the accountant puts him on here.
        if (r.PainterId is { } painterId)
        {
            var painting = await db.WorkSections.Include(x => x.Assignments).Where(x => x.JobId == jobId && x.Section == WorkSection.Painting)
                .OrderBy(x => x.Id).FirstOrDefaultAsync(ct) ?? throw new BusinessRuleException("painterId", "Painting is not on the work order of this job.");
            if (!await db.Employees.AnyAsync(e => e.Id == painterId && e.IsActive, ct)) throw new BusinessRuleException("painterId", "Choose a painter from the staff list.");
            if (painting.Assignments.Count == 0)
            {
                painting.Assignments.Add(new WorkAssignment { EmployeeId = painterId, SharePercent = 100m });
                Audit.Add(db, clock, actor, "costing_painter", "job", jobId, after: new { painterId }, jobId: jobId);
            }
            else if (painting.Assignments.All(a => a.EmployeeId != painterId))
                throw new BusinessRuleException("painterId", "The work order already names the painter. The workshop manager changes it there.");
        }
        var rows = await db.CostSheetRows.AsNoTracking().ToDictionaryAsync(x => x.Id, ct);
        var entries = new List<CostSheetEntry>();
        var seenRows = new HashSet<long>();
        foreach (var e in r.Entries)
        {
            if (!Enum.IsDefined(e.Part)) throw new BusinessRuleException("entries", "Unknown part of the sheet.");
            var qty = Money.RoundQty(e.Quantity);
            if (qty < 0) throw new BusinessRuleException("entries", "Quantities can't be negative.");
            var amount = e.Amount is { } a ? Money.Round(a) : (decimal?)null;
            if (amount is < 0) throw new BusinessRuleException("entries", "Amounts can't be negative.");
            var note = Text.Optional(e.Note, "note", "Note", 100);
            if (e.RowId is { } rid)
            {
                var row = rows.GetValueOrDefault(rid) ?? throw new BusinessRuleException("entries", "A row of the sheet was not found. Reload the page.");
                if (!seenRows.Add(rid)) throw new BusinessRuleException("entries", $"{row.Label} {row.Detail} is on the sheet twice.".Trim());
                if (qty == 0 && amount is null or 0 && string.IsNullOrWhiteSpace(e.ColourCode)) continue;
                entries.Add(new CostSheetEntry
                {
                    JobId = jobId, RowId = rid, Part = row.Part, Kind = row.Kind, Quantity = row.Kind == CostRowKind.Charge ? 0 : qty,
                    ColourCode = row.Kind == CostRowKind.Paint ? Text.Optional(e.ColourCode, "colourCode", "Colour code", 20) : "",
                    Amount = row.Kind == CostRowKind.Charge && amount > 0 ? amount : null,
                    SupplierId = row.Kind == CostRowKind.Charge ? e.SupplierId : null,
                    BillNo = row.Kind == CostRowKind.Charge ? Text.Optional(e.BillNo, "billNo", "Bill number", 40) : "",
                    Terms = row.Kind == CostRowKind.Charge && e.Terms is { } t && Enum.IsDefined(t) ? t : null, Note = note,
                });
            }
            else
            {
                if (qty == 0) continue;
                if (e.StockItemId is not { } itemId || !await db.StockItems.AnyAsync(i => i.Id == itemId, ct))
                    throw new BusinessRuleException("entries", "Choose the stores item for each extra line.");
                entries.Add(new CostSheetEntry { JobId = jobId, Part = e.Part, Kind = CostRowKind.Stock, StockItemId = itemId, Quantity = qty, Note = note });
            }
        }
        if (entries.Where(e => e.SupplierId != null).Select(e => e.SupplierId!.Value).Distinct().ToList() is { Count: > 0 } sups
            && await db.Suppliers.CountAsync(s => sups.Contains(s.Id), ct) != sups.Count)
            throw new BusinessRuleException("entries", "Choose a shop from the list.");

        // Labour the workshop manager wrote on his paper, typed in by the accountant: per bill, and per person when he names one.
        var sections = await db.WorkSections.Where(s => s.JobId == jobId).ToListAsync(ct);
        var billJob = await JobWork.LoadJobAsync(db, jobId, ct);
        var billIds = Bills.ClaimHeads(billJob).Select(h => h.Id).ToHashSet();
        var staff = await db.Employees.Where(e => e.IsActive).Select(e => e.Id).ToListAsync(ct);
        var labour = new List<LabourLine>();
        foreach (var l in r.Labour)
        {
            if (!Enum.IsDefined(l.Section) || l.Section == WorkSection.Painting) throw new BusinessRuleException("labour", "Painting is paid from the panels on the work order's painting sheet.");
            if (l.Amount == 0 && string.IsNullOrWhiteSpace(l.Description)) continue;
            if (l.Amount is <= 0 or > 10_000_000m) throw new BusinessRuleException("labour", "Enter the amount for each labour line.");
            if (sections.All(s => s.Section != l.Section)) throw new BusinessRuleException("labour", $"There is no {LabourTitle(l.Section).ToLowerInvariant()} section on the work order.");
            if (l.Bill is { } b && !billIds.Contains(b)) throw new BusinessRuleException("labour", "Choose the bill from the list. The job's claims may have changed; reload the page.");
            if (l.Bill is null && billIds.Count > 0 && !billJob.Estimates.Any(e => Bills.Of(billJob, e) is null))
                throw new BusinessRuleException("labour", "This job has no customer bill. Choose which claim each labour line belongs to.");
            if (l.EmployeeId is { } emp && !staff.Contains(emp)) throw new BusinessRuleException("labour", "Choose the person from the staff list.");
            labour.Add(new LabourLine { JobId = jobId, Section = l.Section, Description = Text.Optional(l.Description, "description", "Work done", 100),
                Amount = Money.Round(l.Amount), ClaimEstimateId = l.Bill, EmployeeId = l.EmployeeId });
        }

        var oldEntries = await db.CostSheetEntries.Where(e => e.JobId == jobId).ToListAsync(ct);
        var oldLabour = await db.LabourLines.Where(e => e.JobId == jobId).ToListAsync(ct);
        db.CostSheetEntries.RemoveRange(oldEntries);
        db.LabourLines.RemoveRange(oldLabour);
        db.CostSheetEntries.AddRange(entries);
        db.LabourLines.AddRange(labour);
        // Before 1.5.0 the sheet copied its labour into the section's amount. When those lines are cleared, that copy goes too,
        // so it can't come back as a figure nobody entered. An amount the manager set himself on an older job stays.
        foreach (var sec in sections.Where(x => x.Section != WorkSection.Painting && oldLabour.Any(o => o.Section == x.Section) && labour.All(n => n.Section != x.Section)))
            sec.JobAmount = null;

        if (sheet is null) { sheet = new CostingSheet { JobId = jobId }; db.CostingSheets.Add(sheet); }
        sheet.EnteredAt = clock.Now;
        sheet.EnteredBy = actor.UserId;
        sheet.SignedByStoreKeeper = r.SignedByStoreKeeper;
        sheet.SignedByWorkshopManager = r.SignedByWorkshopManager;
        sheet.Note = Text.Optional(r.Note, "note", "Note", 1000);
        Audit.Add(db, clock, actor, "enter_costing", "job", jobId,
            new { entries = oldEntries.Select(e => new { e.RowId, e.StockItemId, e.ColourCode, e.Quantity, e.Amount }), labour = oldLabour.Select(l => new { l.Section, l.Description, l.Amount }) },
            new { entries = entries.Select(e => new { e.RowId, e.StockItemId, e.ColourCode, e.Quantity, e.Amount }), labour = labour.Select(l => new { l.Section, l.Description, l.Amount }),
                  r.SignedByStoreKeeper, r.SignedByWorkshopManager }, jobId: jobId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    // ------------------------------------------------------------------ check and lock

    public async Task LockAsync(Actor actor, long jobId, uint version, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.CostSheetLock);
        if (await db.Jobs.AnyAsync(j => j.Id == jobId && j.JobType == JobType.Repaint, ct)) throw new BusinessRuleException("job", "A repaint has its own costing sheet.");
        var view = await GetAsync(actor with { Role = Role.Owner }, jobId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var sheet = await db.CostingSheets.FromSqlInterpolated($"SELECT *, xmin FROM costing_sheets WHERE job_id = {jobId} FOR UPDATE").FirstOrDefaultAsync(ct)
                    ?? throw new BusinessRuleException("sheet", "The sheet has not been typed in yet.");
        if (sheet.Version != version) throw new ConflictException("The sheet has just changed. Reload it and check it again.");
        if (sheet.AllocatedAt is not null) throw new BusinessRuleException("sheet", "This sheet is already locked.");
        if (!Roles.IsTop(actor.Role) && sheet.EnteredBy == actor.UserId)
            throw new BusinessRuleException("sheet", "Someone other than the person who typed it in must check it against the paper and lock it.");
        if (view.Blocking.Count > 0) throw new BusinessRuleException("sheet", view.Blocking[0]);
        var job = await db.Jobs.AsNoTracking().FirstAsync(j => j.Id == jobId, ct);
        var d = await LoadAsync(actor with { Role = Role.Owner }, jobId, ct);
        var rows = d.Rows.ToDictionary(x => x.Id);

        // Materials: only what is on the sheet beyond what stores already issued is taken out of stock now.
        var wanted = new Dictionary<long, (decimal Qty, CostSheetPart Part)>();
        foreach (var e in d.Entries.Where(e => e.Kind == CostRowKind.Stock))
        {
            var itemId = e.RowId is { } rid ? rows[rid].StockItemId : e.StockItemId;
            if (itemId is not { } id) throw new BusinessRuleException("sheet", "A row is not linked to a stores item.");
            wanted[id] = (wanted.GetValueOrDefault(id).Qty + e.Quantity, e.Part);
        }
        foreach (var (id, iss) in d.Issued) if (!wanted.ContainsKey(id) && iss.Qty > 0) wanted[id] = (0, CostSheetPart.InsuranceConsumables);
        var stock = await Stock.LockAsync(db, wanted.Keys, ct);
        var materials = 0m;
        foreach (var (id, w) in wanted.OrderBy(x => x.Key))
        {
            var item = stock[id];
            var diff = w.Qty - d.Issued.GetValueOrDefault(id).Qty;
            if (diff < 0)
                throw new BusinessRuleException("sheet", $"{item.Name}: stores issued {d.Issued[id].Qty:0.####} {item.Unit} to this job but the sheet shows {w.Qty:0.####}. Return the rest to stores or correct the sheet.");
            if (diff == 0) continue;
            var m = Stock.Move(db, clock, actor, item, MovementType.Issue, -diff, null, jobId, SectionOf(w.Part), $"{job.JobNo} costing sheet", "From the costing sheet");
            await db.SaveChangesAsync(ct);
            var value = -m.Value;
            materials += value;
            if (value > 0)
                Ledger.Post(db, clock, actor, LocalTime.Today(clock), $"Costing sheet, {item.Name}, {job.JobNo}", "stock_movement", m.Id, jobId,
                    Ledger.Dr(Ledger.MaterialsCost, value), Ledger.Cr(Ledger.Stock, value));
        }

        // Paint: grams of each colour beyond what was already mixed for the job are mixed now from the formula.
        var paint = new PaintService(db, clock);
        foreach (var g in d.Entries.Where(e => e.Kind == CostRowKind.Paint && e.Quantity > 0).GroupBy(e => PaintService.ColourKey(e.ColourCode)))
        {
            var grams = g.Sum(e => e.Quantity);
            var diff = grams - d.Mixed.GetValueOrDefault(g.Key).Grams;
            if (diff < 0) throw new BusinessRuleException("sheet", $"Paint {g.First().ColourCode}: more was mixed for this job than the sheet shows.");
            if (diff == 0) continue;
            var f = await paint.FormulaForCodeAsync(g.First().ColourCode, ct) ?? throw new BusinessRuleException("sheet", $"No paint formula for code {g.First().ColourCode}.");
            await paint.MixCoreAsync(actor, job, f.Id, diff, true, ct);
        }

        // Charges such as a wheel alignment become the shop's bill against the job.
        foreach (var e in d.Entries.Where(e => e.Kind == CostRowKind.Charge && e.Amount > 0))
        {
            var row = rows[e.RowId!.Value];
            await OutsideBillAsync(actor, job, e.SupplierId!.Value, e.BillNo, e.Terms!.Value, row.Label, e.Amount!.Value, ct);
        }

        // Parts bought for the job are allocated, and each worker's share of the labour is written as owed to him.
        var partLines = await db.SupplierBillLines.Where(l => l.LineId != null && l.AllocatedAt == null)
            .Join(db.SupplierBills.Where(b => b.JobId == jobId && b.CancelledAt == null), l => l.BillId, b => b.Id, (l, b) => l.Id).ToListAsync(ct);
        var stores = new StoresService(db, clock);
        foreach (var id in partLines) await stores.AllocatePartCoreAsync(actor, id, ct);

        // Each person's pay, from the same figures the sheet shows: lines entered per bill, painting from the panels.
        var (bySection, earns, _) = await LabourAsync(jobId, ct);
        foreach (var (section, amount, _) in bySection.Where(x => x.Amount > 0))
            if (earns.Where(e => e.Section == section.Section).Sum(e => e.Amount) != amount)
                throw new BusinessRuleException("labour", $"{LabourTitle(section.Section)} has an amount but nobody to pay it to. Name the person on the line or on the work order.");
        foreach (var g in earns.GroupBy(e => (e.EmployeeId, e.Section)))
            db.WorkerEarnings.Add(new WorkerEarning { EmployeeId = g.Key.EmployeeId, JobId = jobId, Section = g.Key.Section, Amount = g.Sum(e => e.Amount), At = clock.Now });
        var labourTotal = earns.Sum(e => e.Amount);
        sheet.AllocatedAt = clock.Now;
        sheet.AllocatedBy = actor.UserId;
        await db.SaveChangesAsync(ct);
        // Repaint costs a painter still has to bear come off this new pay.
        foreach (var emp in earns.Select(e => e.EmployeeId).Distinct().Order()) await WorkerDeductions.ApplyAsync(db, clock, actor, emp, ct);
        // Then any advance he was paid while doing the work.
        foreach (var emp in earns.Select(e => e.EmployeeId).Distinct().Order()) await WorkerAdvances.ApplyAsync(db, clock, actor, emp, ct);
        if (labourTotal > 0)
            Ledger.Post(db, clock, actor, LocalTime.Today(clock), $"Job and panel pay, {job.JobNo}", "costing_sheet", jobId, jobId,
                Ledger.Dr(Ledger.LabourCost, labourTotal), Ledger.Cr(Ledger.WagesPayable, labourTotal));
        Audit.Add(db, clock, actor, "lock_costing", "job", jobId, after: new { materials, labour = labourTotal, parts = partLines.Count }, jobId: jobId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>A shop's bill for work done on the job, such as a wheel alignment. Inside the caller's transaction.</summary>
    private async Task OutsideBillAsync(Actor actor, Job job, long supplierId, string billNo, PaymentTerms terms, string desc, decimal amount, CancellationToken ct)
    {
        var sup = await db.Suppliers.FirstOrDefaultAsync(s => s.Id == supplierId, ct) ?? throw new BusinessRuleException("supplierId", "Choose the shop.");
        var key = PurchasingService.BillKey(billNo);
        if (await db.SupplierBills.AnyAsync(b => b.SupplierId == sup.Id && b.BillKey == key && b.CancelledAt == null, ct))
            throw new BusinessRuleException("billNo", $"Bill {billNo} from {sup.Name} is already recorded. The same bill can't be entered twice.");
        var today = LocalTime.Today(clock);
        var bill = new SupplierBill
        {
            SupplierId = sup.Id, BillNo = billNo, BillKey = key, JobId = job.Id, BillDate = today, Terms = terms, Total = amount,
            DueDate = terms == PaymentTerms.Credit ? today.AddDays(sup.CreditDays) : null, CreatedAt = clock.Now, CreatedBy = actor.UserId,
            Lines = [new SupplierBillLine { Description = desc, Amount = amount, ReceivedAt = clock.Now, ReceivedBy = actor.UserId }],
        };
        db.SupplierBills.Add(bill);
        await db.SaveChangesAsync(ct);
        Ledger.Post(db, clock, actor, today, $"{desc}, {sup.Name}, {job.JobNo}", "supplier_bill", bill.Id, job.Id,
            Ledger.Dr(Ledger.MaterialsCost, amount), Ledger.Cr(Ledger.SupplierPayable, amount, sup.Id));
        if (terms == PaymentTerms.Cash)
        {
            var pay = new SupplierPayment { SupplierId = sup.Id, BillId = bill.Id, Amount = amount, PaidOn = today, Method = PayMethod.Cash, Reference = "Cash bill", CreatedAt = clock.Now, CreatedBy = actor.UserId };
            db.SupplierPayments.Add(pay);
            bill.Paid = amount;
            await db.SaveChangesAsync(ct);
            Ledger.Post(db, clock, actor, today, $"Cash paid, {sup.Name} bill {billNo}", "supplier_payment", pay.Id, job.Id,
                Ledger.Dr(Ledger.SupplierPayable, amount, sup.Id), Ledger.Cr(Ledger.Cash, amount));
        }
    }

    // ------------------------------------------------------------------ the printed rows

    public async Task<IReadOnlyList<CostRowView>> RowsAsync(Actor actor, CancellationToken ct = default)
    {
        Permissions.RequireAny(actor, Permission.CostSheetEnter, Permission.CostSheetRows);
        return await db.CostSheetRows.AsNoTracking().OrderBy(r => r.Part).ThenBy(r => r.SortOrder).ThenBy(r => r.Id)
            .GroupJoin(db.StockItems, r => r.StockItemId, i => i.Id, (r, i) => new { r, i }).SelectMany(x => x.i.DefaultIfEmpty(), (x, i) =>
                new CostRowView(x.r.Id, x.r.Part, x.r.Label, x.r.Detail, x.r.Kind, x.r.StockItemId, i != null ? i.Name : null, i != null ? i.Unit : null, x.r.SortOrder, x.r.IsActive))
            .ToListAsync(ct);
    }

    /// <summary>Saves the printed rows in the order given. A row that has been used on a job is switched off, never deleted.</summary>
    public async Task SaveRowsAsync(Actor actor, IReadOnlyList<CostRowInput> input, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.CostSheetRows);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var rows = await db.CostSheetRows.ToDictionaryAsync(r => r.Id, ct);
        var used = (await db.CostSheetEntries.Where(e => e.RowId != null).Select(e => e.RowId!.Value).Distinct().ToListAsync(ct)).ToHashSet();
        var itemIds = input.Where(i => i.StockItemId != null).Select(i => i.StockItemId!.Value).Distinct().ToList();
        if (await db.StockItems.CountAsync(i => itemIds.Contains(i.Id), ct) != itemIds.Count) throw new BusinessRuleException("rows", "Choose stores items from the list.");
        var order = new Dictionary<CostSheetPart, int>();
        var kept = new HashSet<long>();
        foreach (var i in input)
        {
            if (!Enum.IsDefined(i.Part) || !Enum.IsDefined(i.Kind)) throw new BusinessRuleException("rows", "Unknown part or kind of row.");
            var label = Text.Required(i.Label, "label", "Row name", 60);
            CostSheetRow row;
            if (i.Id is { } id)
            {
                row = rows.GetValueOrDefault(id) ?? throw new BusinessRuleException("rows", "A row was not found. Reload the page.");
                if (used.Contains(id) && (row.Kind != i.Kind || row.Part != i.Part)) throw new BusinessRuleException("rows", $"{row.Label} is already on job sheets, so its part and kind can't change.");
                kept.Add(id);
            }
            else { row = new CostSheetRow(); db.CostSheetRows.Add(row); }
            order[i.Part] = order.GetValueOrDefault(i.Part) + 10;
            row.Part = i.Part; row.Kind = i.Kind; row.Label = label; row.Detail = Text.Optional(i.Detail, "detail", "Size or grit", 20);
            row.StockItemId = i.Kind == CostRowKind.Stock ? i.StockItemId : null; row.IsActive = i.IsActive; row.SortOrder = order[i.Part];
        }
        foreach (var (id, row) in rows.Where(x => !kept.Contains(x.Key)))
        {
            if (used.Contains(id)) row.IsActive = false;
            else db.CostSheetRows.Remove(row);
        }
        Audit.Add(db, clock, actor, "update", "cost_sheet_rows", "all", after: input);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Makes a stores item, with no stock yet, for every stock row that is not linked to one, and links it.</summary>
    public async Task<int> MakeStockItemsAsync(Actor actor, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.CostSheetRows);
        Permissions.Require(actor, Permission.StoresEdit);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var rows = await db.CostSheetRows.Where(r => r.Kind == CostRowKind.Stock && r.StockItemId == null && r.IsActive).ToListAsync(ct);
        var names = (await db.StockItems.Select(i => i.Name).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var made = 0;
        foreach (var row in rows)
        {
            var name = row.Label == "Sanding papers" ? $"Sanding paper {row.Detail}" : row.Detail != "" ? $"{row.Label} {row.Detail}" : row.Label;
            var existing = await db.StockItems.FirstOrDefaultAsync(i => i.Name == name.ToUpperInvariant(), ct);
            if (existing is null)
            {
                existing = new StockItem
                {
                    Name = name, Unit = UnitFor(row.Label), Category = row.Part == CostSheetPart.Paint ? StockCategory.Paint : row.Part == CostSheetPart.Denting ? StockCategory.Consumables : StockCategory.Mechanical,
                    IsActive = true, CreatedAt = clock.Now,
                };
                db.StockItems.Add(existing);
                await db.SaveChangesAsync(ct);
                made++;
            }
            row.StockItemId = existing.Id;
        }
        Audit.Add(db, clock, actor, "make_stock_items", "cost_sheet_rows", "all", after: new { made, linked = rows.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return made;
    }

    private static string UnitFor(string label)
    {
        var l = label.ToLowerInvariant();
        if (l.StartsWith("sanding paper")) return "sheet";
        if (l.Contains("tape")) return "roll";
        if (l.Contains("thinner") || l.Contains("lacquer") || l.Contains("oil") || l.Contains("coolant") || l.Contains("primer")) return "litre";
        if (l.Contains("cataloy") || l.Contains("filler") || l.Contains("cotton") || l.Contains("sealant")) return "kg";
        return "piece";
    }
}
