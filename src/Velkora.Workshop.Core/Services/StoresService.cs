using Microsoft.EntityFrameworkCore;
using Npgsql;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

/// <summary>The only way stock changes. Quantity and average cost are updated with each movement, under a row lock.</summary>
public static class Stock
{
    public static async Task<Dictionary<long, StockItem>> LockAsync(WorkshopDb db, IEnumerable<long> itemIds, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Stock must be changed inside a transaction.");
        var ids = itemIds.Distinct().OrderBy(i => i).ToArray();
        var items = await db.StockItems.FromSqlInterpolated($"SELECT *, xmin FROM stock_items WHERE id = ANY({ids}) ORDER BY id FOR UPDATE").ToListAsync(ct);
        if (items.Count != ids.Length) throw new BusinessRuleException("itemId", "An item was not found. Reload the page.");
        return items.ToDictionary(i => i.Id);
    }

    public static StockMovement Move(WorkshopDb db, IClock clock, Actor actor, StockItem item, MovementType type, decimal qty,
        decimal? unitCostIn, long? jobId = null, WorkSection? section = null, string reference = "", string note = "", bool atHandover = false)
    {
        qty = Money.RoundQty(qty);
        if (qty == 0) throw new BusinessRuleException("quantity", "Quantity can't be zero.");
        decimal unit;
        if (qty > 0)
        {
            unit = Math.Round(unitCostIn ?? item.AvgCost, 4, MidpointRounding.AwayFromZero);
            if (unit < 0) throw new BusinessRuleException("unitCost", "Cost can't be negative.");
            var value = item.QtyOnHand * item.AvgCost + qty * unit;
            item.QtyOnHand += qty;
            item.AvgCost = item.QtyOnHand > 0 ? Math.Round(value / item.QtyOnHand, 4, MidpointRounding.AwayFromZero) : unit;
        }
        else
        {
            if (item.QtyOnHand + qty < 0)
                throw new BusinessRuleException("quantity", $"Only {item.QtyOnHand:0.####} {item.Unit} of {item.Name} in stock.");
            unit = item.AvgCost;
            item.QtyOnHand += qty;
        }
        var m = new StockMovement
        {
            ItemId = item.Id, Type = type, Quantity = qty, UnitCost = unit, Value = Money.Round(qty * unit), JobId = jobId, Section = section,
            Reference = reference.Length > 60 ? reference[..60] : reference, Note = note.Length > 300 ? note[..300] : note,
            AtHandover = atHandover, At = clock.Now, By = actor.UserId,
        };
        db.StockMovements.Add(m);
        return m;
    }
}

public sealed record StockItemInput(string? Name, StockCategory Category, string? Unit, decimal ReorderLevel, bool IsActive, decimal? OpeningQty, decimal? OpeningCost,
    decimal? SellingPrice = null, string? Reason = null);

/// <summary>Applied: the item changed now. Otherwise the change waits for the owner.</summary>
public sealed record SaveItemResult(long Id, bool Applied);

public sealed record ItemChangeRow(long Id, long ItemId, string Item, string Name, StockCategory Category, string Unit, decimal ReorderLevel, decimal? SellingPrice,
    bool IsActive, string Reason, string RequestedBy, DateTimeOffset RequestedAt, string WasName, StockCategory WasCategory, string WasUnit, decimal WasReorderLevel,
    decimal? WasSellingPrice, bool WasActive, decimal? NewCost = null, decimal WasCost = 0);

public sealed record StockRow(long Id, uint Version, string Name, StockCategory Category, string Unit, decimal Qty, decimal ReorderLevel,
    decimal AvgCost, decimal Value, string Status, bool IsActive, decimal? SellingPrice = null, bool ChangeWaiting = false);

public sealed record GrnLine(long ItemId, decimal Quantity, decimal UnitCost);

public sealed record GoodsReceivedRequest(long SupplierId, string? BillNo, PaymentTerms Terms, DateOnly? BillDate, IReadOnlyList<GrnLine> Lines);

public sealed record RequestInput(long JobId, WorkSection Section, long ItemId, decimal Quantity, bool Extra, string? Reason, long? EmployeeId);

public sealed record IssueInput(long JobId, WorkSection Section, long ItemId, decimal Quantity, string? Note, bool AtHandover);

public sealed record AdjustInput(long ItemId, decimal Quantity, string? Reason, decimal? UnitCost = null);

public sealed record OpeningLine(long ItemId, decimal Quantity, decimal UnitCost);

public sealed record RequestRow(long Id, uint Version, long JobId, string Province, string PlateNo, WorkSection Section, string Code,
    long ItemId, string Item, string Unit, decimal Quantity, bool Extra, bool Approved, string Reason, string? Employee, RequestState State, string StoreNote, DateTimeOffset At);

public sealed record IssueRow(long Id, string Item, string Unit, decimal Quantity, decimal Value, long? JobId, string? Province, string? PlateNo,
    WorkSection? Section, MovementType Type, DateTimeOffset At);

public sealed record PartToReceive(long BillLineId, long BillId, string Supplier, string BillNo, long JobId, string Province, string PlateNo,
    string Description, decimal Amount, DateTimeOffset? ReceivedAt);

public sealed record StoresOverview(decimal StockValue, int Items, int BelowReorder, int IssuedToday, decimal OwedToShops, int ShopsOwed,
    IReadOnlyList<RequestRow> Requests, IReadOnlyList<IssueRow> Recent, IReadOnlyList<PartToReceive> Parts, IReadOnlyList<StockRow> Stock);

public sealed class StoresService(WorkshopDb db, IClock clock)
{
    public static string StatusOf(StockItem i) =>
        i.ReorderLevel <= 0 ? "OK" : i.QtyOnHand < i.ReorderLevel ? "Reorder" : i.QtyOnHand < i.ReorderLevel * 1.5m ? "Getting low" : "OK";

    private static StockRow Row(StockItem i, bool waiting = false) => new(i.Id, i.Version, i.Name, i.Category, i.Unit, i.QtyOnHand, i.ReorderLevel, i.AvgCost,
        Money.Round(i.QtyOnHand * i.AvgCost), StatusOf(i), i.IsActive, i.SellingPrice, waiting);

    public async Task<IReadOnlyList<StockRow>> ItemsAsync(Actor actor, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var waiting = (await db.StockItemChanges.AsNoTracking().Where(c => c.State == ChangeState.Pending).Select(c => c.ItemId).ToListAsync(ct)).ToHashSet();
        return (await db.StockItems.AsNoTracking().OrderBy(i => i.Category).ThenBy(i => i.Name).ToListAsync(ct)).Select(i => Row(i, waiting.Contains(i.Id))).ToList();
    }

    /// <summary>
    /// Every item has a selling price: it is what a customer paying for his own work is charged for each unit used.
    /// </summary>
    private static decimal CleanSelling(decimal? p)
    {
        if (p is null or 0) throw new BusinessRuleException("sellingPrice", "Enter the selling price of one unit.");
        if (p < 0 || p > 10_000_000m) throw new BusinessRuleException("sellingPrice", "Selling price is not valid.");
        return Money.Round(p.Value);
    }

    /// <summary>How the item is counted (pcs, L, kg, rolls). A number here is a quantity typed in the wrong box.</summary>
    private static string CleanUnit(string? u)
    {
        var unit = Text.Required(u, "unit", "Unit", 12);
        if (!unit.Any(char.IsLetter)) throw new BusinessRuleException("unit", "Unit is how the item is counted, such as pcs, L, kg or rolls. Type the quantity in Opening stock.");
        return unit;
    }

    /// <summary>
    /// A change to an item someone other than the owner asked for, waiting for approval. A newer request for the same item
    /// replaces the one still waiting.
    /// </summary>
    private async Task<SaveItemResult> RequestChangeAsync(Actor actor, StockItem item, StockItemInput r, CancellationToken ct)
    {
        var name = Text.Required(r.Name, "name", "Item name", 100).ToUpperInvariant();
        var unit = CleanUnit(r.Unit);
        var selling = CleanSelling(r.SellingPrice);
        var reorder = Money.RoundQty(r.ReorderLevel);
        if (await db.StockItems.AnyAsync(i => i.Name == name && i.Id != item.Id, ct)) throw new BusinessRuleException("name", "An item with this name is already in the list.");
        if (name == item.Name && r.Category == item.Category && unit == item.Unit && reorder == item.ReorderLevel && selling == item.SellingPrice && r.IsActive == item.IsActive)
            throw new BusinessRuleException("name", "Nothing is changed.");
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(7500101, {(int)item.Id})", ct);
        foreach (var old in await db.StockItemChanges.Where(c => c.ItemId == item.Id && c.State == ChangeState.Pending && c.NewCost == null).ToListAsync(ct))
        {
            old.State = ChangeState.Replaced;
            old.DecidedAt = clock.Now;
        }
        await db.SaveChangesAsync(ct);
        var c = new StockItemChange
        {
            ItemId = item.Id, Name = name, Category = r.Category, Unit = unit, ReorderLevel = reorder, SellingPrice = selling, IsActive = r.IsActive,
            Reason = Text.Optional(r.Reason, "reason", "Reason", 200), RequestedAt = clock.Now, RequestedBy = actor.UserId,
        };
        db.StockItemChanges.Add(c);
        await db.SaveChangesAsync(ct);
        Audit.Add(db, clock, actor, "request_change", "stock_item", item.Id, new { item.Name, item.Category, item.Unit, item.ReorderLevel, item.SellingPrice, item.IsActive },
            new { c.Name, c.Category, c.Unit, c.ReorderLevel, c.SellingPrice, c.IsActive, c.Reason });
        await db.SaveChangesAsync(ct);
        return new SaveItemResult(item.Id, false);
    }

    /// <summary>Changes to stores items waiting for the owner, oldest first.</summary>
    public async Task<IReadOnlyList<ItemChangeRow>> ItemChangesAsync(Actor actor, CancellationToken ct = default)
    {
        Permissions.RequireAny(actor, Permission.StoreEditsApprove, Permission.StoresEdit);
        var rows = await db.StockItemChanges.AsNoTracking().Where(c => c.State == ChangeState.Pending).OrderBy(c => c.Id)
            .Join(db.StockItems, c => c.ItemId, i => i.Id, (c, i) => new { c, i }).ToListAsync(ct);
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        return rows.Select(x => new ItemChangeRow(x.c.Id, x.i.Id, x.i.Name, x.c.Name, x.c.Category, x.c.Unit, x.c.ReorderLevel, x.c.SellingPrice, x.c.IsActive, x.c.Reason,
            users.GetValueOrDefault(x.c.RequestedBy, ""), x.c.RequestedAt, x.i.Name, x.i.Category, x.i.Unit, x.i.ReorderLevel, x.i.SellingPrice, x.i.IsActive,
            x.c.NewCost, x.i.AvgCost)).ToList();
    }

    /// <summary>The owner approves a change (the item changes now) or turns it down.</summary>
    public async Task DecideChangeAsync(Actor actor, long changeId, bool approve, string? note, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.StoreEditsApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await db.StockItemChanges.FromSqlInterpolated($"SELECT *, xmin FROM stock_item_changes WHERE id = {changeId} FOR UPDATE").FirstOrDefaultAsync(ct)
                ?? throw new NotFoundException("Change not found.");
        if (c.State != ChangeState.Pending) throw new BusinessRuleException("state", "This change is already decided.");
        if (c.NewCost is { } cost)
        {
            // A rate that is already the item's rate (set again since) is closed without revaluing anything.
            var current = await db.StockItems.AsNoTracking().Where(i => i.Id == c.ItemId).Select(i => i.AvgCost).FirstAsync(ct);
            if (approve && cost != current) await ApplyRateAsync(actor, c.ItemId, cost, c.Reason, c.RequestedBy, ct);
            c.State = approve ? ChangeState.Approved : ChangeState.Rejected;
            c.DecidedAt = clock.Now;
            c.DecidedBy = actor.UserId;
            c.DecisionNote = Text.Optional(note, "note", "Note", 200);
            if (!approve) Audit.Add(db, clock, actor, "reject_rate_change", "stock_item", c.ItemId, after: new { c.NewCost, c.DecisionNote });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return;
        }
        var item = await db.StockItems.FirstAsync(i => i.Id == c.ItemId, ct);
        var before = new { item.Name, item.Category, item.Unit, item.ReorderLevel, item.SellingPrice, item.IsActive };
        if (approve)
        {
            if (await db.StockItems.AnyAsync(i => i.Name == c.Name && i.Id != item.Id, ct)) throw new BusinessRuleException("name", $"Another item is now called {c.Name}. Turn this change down.");
            (item.Name, item.Category, item.Unit, item.ReorderLevel, item.SellingPrice, item.IsActive) = (c.Name, c.Category, c.Unit, c.ReorderLevel, c.SellingPrice, c.IsActive);
        }
        c.State = approve ? ChangeState.Approved : ChangeState.Rejected;
        c.DecidedAt = clock.Now;
        c.DecidedBy = actor.UserId;
        c.DecisionNote = Text.Optional(note, "note", "Note", 200);
        Audit.Add(db, clock, actor, approve ? "approve_change" : "reject_change", "stock_item", item.Id, before,
            approve ? new { item.Name, item.Category, item.Unit, item.ReorderLevel, item.SellingPrice, item.IsActive } : new { c.DecisionNote });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("The item changed at the same time. Reload and try again."); }
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Adds an item, or changes one. A change by anyone but the owner (or someone he gave the right to) waits for his approval.
    /// </summary>
    public async Task<SaveItemResult> SaveItemAsync(Actor actor, long? id, StockItemInput r, CancellationToken ct = default)
    {
        Permissions.RequireAny(actor, Permission.StoresEdit, Permission.StoreEditsApprove);
        if (!Enum.IsDefined(r.Category)) throw new BusinessRuleException("category", "Choose a category.");
        if (r.ReorderLevel < 0) throw new BusinessRuleException("reorderLevel", "Reorder level can't be negative.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var item = id is { } x ? await db.StockItems.FirstOrDefaultAsync(i => i.Id == x, ct) ?? throw new NotFoundException("Item not found.")
                               : new StockItem { CreatedAt = clock.Now };
        if (id is not null && !Permissions.Has(actor, Permission.StoreEditsApprove))
        {
            var waiting = await RequestChangeAsync(actor, item, r, ct);
            await tx.CommitAsync(ct);
            return waiting;
        }
        var before = id is null ? null : new { item.Name, item.Category, item.Unit, item.ReorderLevel, item.SellingPrice, item.IsActive };
        item.Name = Text.Required(r.Name, "name", "Item name", 100).ToUpperInvariant();
        item.Category = r.Category;
        item.Unit = CleanUnit(r.Unit);
        item.ReorderLevel = Money.RoundQty(r.ReorderLevel);
        item.SellingPrice = CleanSelling(r.SellingPrice);
        item.IsActive = r.IsActive;
        if (await db.StockItems.AnyAsync(i => i.Name == item.Name && i.Id != item.Id, ct)) throw new BusinessRuleException("name", "An item with this name is already in the list.");
        if (id is null) db.StockItems.Add(item);
        await db.SaveChangesAsync(ct);
        if (id is null && r.OpeningQty is > 0)
        {
            if (r.OpeningCost is not >= 0) throw new BusinessRuleException("openingCost", "Enter the cost of each unit for the opening stock.");
            var locked = (await Stock.LockAsync(db, [item.Id], ct))[item.Id];
            var m = Stock.Move(db, clock, actor, locked, MovementType.Opening, r.OpeningQty.Value, r.OpeningCost, reference: "Opening stock");
            await db.SaveChangesAsync(ct);
            if (m.Value > 0)
                Ledger.Post(db, clock, actor, LocalTime.Today(clock), $"Opening stock, {item.Name}", "stock_movement", m.Id, null,
                    Ledger.Dr(Ledger.Stock, m.Value), Ledger.Cr(Ledger.OwnerCapital, m.Value));
        }
        Audit.Add(db, clock, actor, id is null ? "create" : "update", "stock_item", item.Id, before, new { item.Name, item.Category, item.Unit, item.ReorderLevel, item.SellingPrice, item.IsActive, r.OpeningQty });
        // The owner's own change settles anything still waiting for the item.
        if (id is not null)
            foreach (var old in await db.StockItemChanges.Where(c => c.ItemId == item.Id && c.State == ChangeState.Pending && c.NewCost == null).ToListAsync(ct))
            {
                old.State = ChangeState.Replaced;
                old.DecidedAt = clock.Now;
                old.DecidedBy = actor.UserId;
            }
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("The item changed at the same time. Reload and try again."); }
        await tx.CommitAsync(ct);
        return new SaveItemResult(item.Id, true);
    }

    /// <summary>Stock bought for the stores. The bill goes through the same once-per-shop guard as job bills.</summary>
    public async Task GoodsReceivedAsync(Actor actor, GoodsReceivedRequest r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.StoresEdit);
        if (r.Lines.Count == 0) throw new BusinessRuleException("lines", "Add at least one item.");
        if (r.Lines.Any(l => l.Quantity <= 0)) throw new BusinessRuleException("quantity", "Quantities must be more than zero.");
        if (r.Lines.Any(l => l.UnitCost < 0)) throw new BusinessRuleException("unitCost", "Costs can't be negative.");
        if (!Enum.IsDefined(r.Terms)) throw new BusinessRuleException("terms", "Choose cash or credit.");
        var date = r.BillDate ?? LocalTime.Today(clock);
        if (date > LocalTime.Today(clock)) throw new BusinessRuleException("billDate", "Bill date can't be in the future.");
        var sup = await db.Suppliers.FirstOrDefaultAsync(s => s.Id == r.SupplierId, ct) ?? throw new BusinessRuleException("supplierId", "Choose the shop.");
        var billNo = Text.Required(r.BillNo, "billNo", "Bill number", 40);
        var key = PurchasingService.BillKey(billNo);
        if (key.Length == 0) throw new BusinessRuleException("billNo", "Bill number is not valid.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var existing = await db.SupplierBills.AsNoTracking().FirstOrDefaultAsync(b => b.SupplierId == sup.Id && b.BillKey == key && b.CancelledAt == null, ct);
        if (existing is not null)
        {
            var where = existing.JobId is { } j ? $"on job {await db.Jobs.Where(x => x.Id == j).Select(x => x.JobNo).FirstAsync(ct)}" : $"for the stores on {existing.BillDate:d MMM yyyy}";
            throw new BusinessRuleException("billNo", $"Bill {existing.BillNo} from {sup.Name} is already recorded {where}. The same bill can't be entered twice.");
        }
        var items = await Stock.LockAsync(db, r.Lines.Select(l => l.ItemId), ct);
        var bill = new SupplierBill
        {
            SupplierId = sup.Id, BillNo = billNo, BillKey = key, JobId = null, BillDate = date, Terms = r.Terms,
            DueDate = r.Terms == PaymentTerms.Credit ? date.AddDays(sup.CreditDays) : null, CreatedAt = clock.Now, CreatedBy = actor.UserId,
        };
        foreach (var l in r.Lines)
        {
            var it = items[l.ItemId];
            var amount = Money.Round(l.Quantity * l.UnitCost);
            bill.Lines.Add(new SupplierBillLine { StockItemId = it.Id, Quantity = Money.RoundQty(l.Quantity), Description = it.Name, Amount = amount, ReceivedAt = clock.Now, ReceivedBy = actor.UserId });
            bill.Total += amount;
            Stock.Move(db, clock, actor, it, MovementType.Received, l.Quantity, l.UnitCost, reference: $"{sup.Name} {billNo}");
        }
        db.SupplierBills.Add(bill);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: "23505" })
        { throw new ConflictException($"Bill {billNo} from {sup.Name} was just entered by someone else. Reload the page."); }
        var memo = $"Goods received, {sup.Name} bill {billNo}";
        Ledger.Post(db, clock, actor, date, memo, "supplier_bill", bill.Id, null, Ledger.Dr(Ledger.Stock, bill.Total), Ledger.Cr(Ledger.SupplierPayable, bill.Total, sup.Id));
        if (r.Terms == PaymentTerms.Cash && bill.Total > 0)
        {
            var pay = new SupplierPayment { SupplierId = sup.Id, BillId = bill.Id, Amount = bill.Total, PaidOn = date, Method = PayMethod.Cash, Reference = "Cash bill", CreatedAt = clock.Now, CreatedBy = actor.UserId };
            db.SupplierPayments.Add(pay);
            bill.Paid = bill.Total;
            await db.SaveChangesAsync(ct);
            Ledger.Post(db, clock, actor, date, $"Cash paid, {memo}", "supplier_payment", pay.Id, null, Ledger.Dr(Ledger.SupplierPayable, bill.Total, sup.Id), Ledger.Cr(Ledger.Cash, bill.Total));
        }
        Audit.Add(db, clock, actor, "goods_received", "supplier_bill", bill.Id, after: new { supplier = sup.Name, billNo, r.Terms, bill.Total, lines = r.Lines });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task<Job> OpenJobAsync(long jobId, CancellationToken ct)
    {
        var job = await db.Jobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == jobId, ct) ?? throw new NotFoundException("Job not found.");
        if (job.Status is JobStatus.Closed or JobStatus.Cancelled) throw new BusinessRuleException("jobId", "This job is closed.");
        if (await db.CostingSheets.AnyAsync(c => c.JobId == jobId && c.AllocatedAt != null, ct))
            throw new BusinessRuleException("jobId", "This job's costing sheet is already allocated. Nothing more can be issued to it.");
        if (await db.RepaintSheets.AnyAsync(c => c.JobId == jobId && c.DecidedAt != null, ct))
            throw new BusinessRuleException("jobId", "This repaint's costing sheet is closed. Nothing more can be issued to it.");
        return job;
    }

    public async Task<long> RequestAsync(Actor actor, RequestInput r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        if (!Enum.IsDefined(r.Section)) throw new BusinessRuleException("section", "Choose the section.");
        if (r.Quantity <= 0) throw new BusinessRuleException("quantity", "Quantity must be more than zero.");
        await OpenJobAsync(r.JobId, ct);
        if (!await db.StockItems.AnyAsync(i => i.Id == r.ItemId && i.IsActive, ct)) throw new BusinessRuleException("itemId", "Choose an item from the stores list.");
        var employee = r.EmployeeId ?? await db.Users.Where(u => u.Id == actor.UserId).Select(u => u.EmployeeId).FirstOrDefaultAsync(ct);
        var req = new MaterialRequest
        {
            JobId = r.JobId, Section = r.Section, ItemId = r.ItemId, Quantity = Money.RoundQty(r.Quantity), Extra = r.Extra,
            Reason = r.Extra ? Text.Required(r.Reason, "reason", "Reason for the extra", 300) : Text.Optional(r.Reason, "reason", "Note", 300),
            EmployeeId = employee, CreatedAt = clock.Now, CreatedBy = actor.UserId,
        };
        // The workshop manager asking for an extra is the approval.
        if (r.Extra && Permissions.Has(actor, Permission.WorkOrdersEdit)) { req.ApprovedBy = actor.UserId; req.ApprovedAt = clock.Now; }
        db.MaterialRequests.Add(req);
        await db.SaveChangesAsync(ct);
        Audit.Add(db, clock, actor, "request_material", "material_request", req.Id, after: new { r.ItemId, r.Quantity, r.Section, r.Extra }, jobId: r.JobId);
        await db.SaveChangesAsync(ct);
        return req.Id;
    }

    public async Task ApproveAsync(Actor actor, long requestId, uint version, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.WorkOrdersEdit);
        var req = await db.MaterialRequests.FirstOrDefaultAsync(x => x.Id == requestId, ct) ?? throw new NotFoundException("Request not found.");
        if (req.Version != version) throw new ConflictException("This request has just changed. Reload the page.");
        if (req.State is RequestState.Issued or RequestState.Refused) throw new BusinessRuleException("state", "This request is already closed.");
        req.ApprovedBy = actor.UserId;
        req.ApprovedAt = clock.Now;
        Audit.Add(db, clock, actor, "approve_extra", "material_request", req.Id, jobId: req.JobId);
        await db.SaveChangesAsync(ct);
    }

    public async Task HoldAsync(Actor actor, long requestId, uint version, bool refuse, string? note, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.StoresEdit);
        var req = await db.MaterialRequests.FirstOrDefaultAsync(x => x.Id == requestId, ct) ?? throw new NotFoundException("Request not found.");
        if (req.Version != version) throw new ConflictException("This request has just changed. Reload the page.");
        if (req.State is RequestState.Issued or RequestState.Refused) throw new BusinessRuleException("state", "This request is already closed.");
        req.State = refuse ? RequestState.Refused : RequestState.Held;
        req.StoreNote = Text.Optional(note, "note", "Note", 300);
        Audit.Add(db, clock, actor, refuse ? "refuse_request" : "hold_request", "material_request", req.Id, after: new { req.StoreNote }, jobId: req.JobId);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Issues a requested item. An extra above the standard quantity needs the workshop manager's approval first.</summary>
    public async Task IssueRequestAsync(Actor actor, long requestId, uint version, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.StoresEdit);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var req = await db.MaterialRequests.FirstOrDefaultAsync(x => x.Id == requestId, ct) ?? throw new NotFoundException("Request not found.");
        if (req.Version != version) throw new ConflictException("This request has just changed. Reload the page.");
        if (req.State is RequestState.Issued or RequestState.Refused) throw new BusinessRuleException("state", "This request is already closed.");
        if (req.Extra && req.ApprovedAt is null) throw new BusinessRuleException("approval", "This is an extra issue. The workshop manager must approve it first.");
        var job = await OpenJobAsync(req.JobId, ct);
        var item = (await Stock.LockAsync(db, [req.ItemId], ct))[req.ItemId];
        var m = Stock.Move(db, clock, actor, item, MovementType.Issue, -req.Quantity, null, job.Id, req.Section, job.JobNo,
            req.Extra ? $"Extra: {req.Reason}" : req.Reason);
        req.State = RequestState.Issued;
        await db.SaveChangesAsync(ct);
        req.MovementId = m.Id;
        PostIssue(actor, m, item, job);
        Audit.Add(db, clock, actor, "issue", "material_request", req.Id, after: new { item.Name, req.Quantity, m.Value }, jobId: job.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private void PostIssue(Actor actor, StockMovement m, StockItem item, Job job)
    {
        var value = -m.Value;
        if (value > 0)
            Ledger.Post(db, clock, actor, LocalTime.Today(clock), $"Issued {item.Name} to {job.JobNo}", "stock_movement", m.Id, job.Id,
                Ledger.Dr(Ledger.MaterialsCost, value), Ledger.Cr(Ledger.Stock, value));
    }

    public async Task IssueAsync(Actor actor, IssueInput r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.StoresEdit);
        if (!Enum.IsDefined(r.Section)) throw new BusinessRuleException("section", "Choose the section.");
        if (r.Quantity == 0) throw new BusinessRuleException("quantity", "Enter the quantity.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var job = await OpenJobAsync(r.JobId, ct);
        var item = (await Stock.LockAsync(db, [r.ItemId], ct))[r.ItemId];
        // A negative quantity is material brought back unused.
        var m = Stock.Move(db, clock, actor, item, r.Quantity > 0 ? MovementType.Issue : MovementType.Return, -r.Quantity, null, job.Id, r.Section,
            job.JobNo, Text.Optional(r.Note, "note", "Note", 300), r.AtHandover);
        await db.SaveChangesAsync(ct);
        if (r.Quantity > 0) PostIssue(actor, m, item, job);
        else if (m.Value > 0)
            Ledger.Post(db, clock, actor, LocalTime.Today(clock), $"Returned {item.Name} from {job.JobNo}", "stock_movement", m.Id, job.Id,
                Ledger.Dr(Ledger.Stock, m.Value), Ledger.Cr(Ledger.MaterialsCost, m.Value));
        Audit.Add(db, clock, actor, r.Quantity > 0 ? "issue" : "return", "stock_item", item.Id, after: new { item.Name, r.Quantity, r.Section, m.Value, r.AtHandover }, jobId: job.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task AdjustAsync(Actor actor, AdjustInput r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.StoresEdit);
        var reason = Text.Required(r.Reason, "reason", "Reason", 300);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var item = (await Stock.LockAsync(db, [r.ItemId], ct))[r.ItemId];
        // Stock found adds at the cost given (or the average cost); stock missing always goes out at the average cost.
        if (r.UnitCost is < 0) throw new BusinessRuleException("unitCost", "Cost can't be negative.");
        if (r.Quantity > 0 && r.UnitCost is null && item.AvgCost == 0)
            throw new BusinessRuleException("unitCost", $"{item.Name} has no cost yet. Enter the cost of each unit.");
        var m = Stock.Move(db, clock, actor, item, MovementType.Adjustment, r.Quantity, r.Quantity > 0 ? r.UnitCost : null, reference: "Stock count", note: reason);
        await db.SaveChangesAsync(ct);
        var v = Math.Abs(m.Value);
        if (v > 0)
            Ledger.Post(db, clock, actor, LocalTime.Today(clock), $"Stock adjustment, {item.Name}: {reason}", "stock_movement", m.Id, null,
                m.Value > 0 ? Ledger.Dr(Ledger.Stock, v) : Ledger.Dr(Ledger.StockAdjustments, v),
                m.Value > 0 ? Ledger.Cr(Ledger.StockAdjustments, v) : Ledger.Cr(Ledger.Stock, v));
        Audit.Add(db, clock, actor, "adjust", "stock_item", item.Id, after: new { item.Name, r.Quantity, reason, m.Value });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Changes the cost of each unit of an item, for example when the shops' price has moved. The stock on hand is revalued
    /// and the difference goes to stock count and rate changes, so the books still match the shelves.
    /// </summary>
    /// <remarks>
    /// The new rate moves profit, so from anyone but the owner (or someone he gave the approve right) it waits for approval
    /// and the stock is revalued when it is approved. Returns whether the rate changed now.
    /// </remarks>
    public async Task<bool> RateChangeAsync(Actor actor, long itemId, decimal newCost, string? reason, CancellationToken ct = default)
    {
        Permissions.RequireAny(actor, Permission.StoresEdit, Permission.StoreEditsApprove);
        var why = Text.Required(reason, "reason", "Reason", 200);
        if (newCost < 0 || newCost > 100_000_000m) throw new BusinessRuleException("unitCost", "Enter a cost of zero or more.");
        newCost = Math.Round(newCost, 4, MidpointRounding.AwayFromZero);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!Permissions.Has(actor, Permission.StoreEditsApprove))
        {
            var current = await db.StockItems.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId, ct) ?? throw new NotFoundException("Item not found.");
            if (newCost == current.AvgCost) throw new BusinessRuleException("unitCost", "That is already the rate.");
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(7500101, {(int)current.Id})", ct);
            foreach (var old in await db.StockItemChanges.Where(c => c.ItemId == current.Id && c.State == ChangeState.Pending && c.NewCost != null).ToListAsync(ct))
            {
                old.State = ChangeState.Replaced;
                old.DecidedAt = clock.Now;
            }
            db.StockItemChanges.Add(new StockItemChange
            {
                ItemId = current.Id, Name = current.Name, Category = current.Category, Unit = current.Unit, ReorderLevel = current.ReorderLevel,
                SellingPrice = current.SellingPrice, IsActive = current.IsActive, NewCost = newCost, Reason = why, RequestedAt = clock.Now, RequestedBy = actor.UserId,
            });
            Audit.Add(db, clock, actor, "request_rate_change", "stock_item", current.Id, new { current.AvgCost }, new { AvgCost = newCost, why });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return false;
        }
        // A store keeper's rate still waiting is settled by this one, so approving it later can't put the older rate back.
        // Done before the item is locked, the same order as approving a change, so the two can't wait on each other.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(7500101, {(int)itemId})", ct);
        foreach (var old in await db.StockItemChanges.Where(c => c.ItemId == itemId && c.State == ChangeState.Pending && c.NewCost != null).ToListAsync(ct))
        {
            old.State = ChangeState.Replaced;
            old.DecidedAt = clock.Now;
            old.DecidedBy = actor.UserId;
        }
        await db.SaveChangesAsync(ct);
        await ApplyRateAsync(actor, itemId, newCost, why, actor.UserId, ct);
        await tx.CommitAsync(ct);
        return true;
    }

    /// <summary>Revalues the stock on hand at the new rate. Runs inside the caller's transaction.</summary>
    private async Task ApplyRateAsync(Actor actor, long itemId, decimal newCost, string why, long requestedBy, CancellationToken ct)
    {
        var item = (await Stock.LockAsync(db, [itemId], ct)).Values.SingleOrDefault() ?? throw new NotFoundException("Item not found.");
        if (newCost == item.AvgCost) throw new BusinessRuleException("unitCost", "That is already the rate.");
        var before = item.AvgCost;
        var delta = Money.Round(item.QtyOnHand * newCost) - Money.Round(item.QtyOnHand * before);
        item.AvgCost = newCost;
        var m = new StockMovement { ItemId = item.Id, Type = MovementType.RateChange, Quantity = 0, UnitCost = newCost, Value = delta,
            Reference = "Rate change", Note = why.Length > 300 ? why[..300] : why, At = clock.Now, By = requestedBy };
        db.StockMovements.Add(m);
        await db.SaveChangesAsync(ct);
        if (delta != 0)
            Ledger.Post(db, clock, actor, LocalTime.Today(clock), $"Rate change, {item.Name}: {why}", "stock_movement", m.Id, null,
                delta > 0 ? Ledger.Dr(Ledger.Stock, delta) : Ledger.Dr(Ledger.StockAdjustments, -delta),
                delta > 0 ? Ledger.Cr(Ledger.StockAdjustments, delta) : Ledger.Cr(Ledger.Stock, -delta));
        Audit.Add(db, clock, actor, "rate_change", "stock_item", item.Id, new { AvgCost = before }, new { AvgCost = newCost, item.QtyOnHand, delta, why });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Stock already on the shelves when the garage starts using the system, with what each unit cost.
    /// Allowed once per item and only before the item has any other movement, so it can't hide a later count difference.
    /// </summary>
    public async Task OpeningStockAsync(Actor actor, IReadOnlyList<OpeningLine> lines, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.StoresEdit);
        var rows = lines.Where(l => l.Quantity != 0).ToList();
        if (rows.Count == 0) throw new BusinessRuleException("lines", "Enter the quantity of at least one item.");
        if (rows.Select(l => l.ItemId).Distinct().Count() != rows.Count) throw new BusinessRuleException("lines", "An item is listed twice.");
        if (rows.Any(l => l.Quantity < 0)) throw new BusinessRuleException("quantity", "Opening quantities can't be negative.");
        if (rows.Any(l => l.UnitCost < 0 || l.UnitCost > 100_000_000m)) throw new BusinessRuleException("unitCost", "Cost can't be negative.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var ids = rows.Select(l => l.ItemId).ToList();
        var items = await Stock.LockAsync(db, ids, ct);
        if (items.Count != ids.Count) throw new NotFoundException("An item is no longer in the list.");
        var moved = await db.StockMovements.Where(m => ids.Contains(m.ItemId)).Select(m => m.ItemId).Distinct().ToListAsync(ct);
        if (moved.Count > 0)
            throw new BusinessRuleException("lines", $"{string.Join(", ", moved.Select(i => items[i].Name))} already {(moved.Count == 1 ? "has" : "have")} stock movements. Use a stock adjustment instead.");
        var today = LocalTime.Today(clock);
        foreach (var l in rows)
        {
            var item = items[l.ItemId];
            var m = Stock.Move(db, clock, actor, item, MovementType.Opening, l.Quantity, l.UnitCost, reference: "Opening stock");
            await db.SaveChangesAsync(ct);
            if (m.Value > 0)
                Ledger.Post(db, clock, actor, today, $"Opening stock, {item.Name}", "stock_movement", m.Id, null,
                    Ledger.Dr(Ledger.Stock, m.Value), Ledger.Cr(Ledger.OwnerCapital, m.Value));
        }
        Audit.Add(db, clock, actor, "opening_stock", "stock_item", string.Join(",", rows.Select(r => r.ItemId)), after: rows);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>GRN for a job's spare part: the store keeper confirms it arrived.</summary>
    public async Task ReceivePartAsync(Actor actor, long billLineId, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.StoresEdit);
        var line = await db.SupplierBillLines.FirstOrDefaultAsync(l => l.Id == billLineId && l.LineId != null, ct) ?? throw new NotFoundException("Part not found.");
        if (await db.SupplierBills.AnyAsync(b => b.Id == line.BillId && b.CancelledAt != null, ct)) throw new BusinessRuleException("bill", "This bill was cancelled.");
        if (line.ReceivedAt is not null) throw new BusinessRuleException("received", "This part is already received.");
        line.ReceivedAt = clock.Now;
        line.ReceivedBy = actor.UserId;
        var jobId = await db.SupplierBills.Where(b => b.Id == line.BillId).Select(b => b.JobId).FirstAsync(ct);
        Audit.Add(db, clock, actor, "receive_part", "supplier_bill_line", line.Id, after: new { line.Description }, jobId: jobId);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Moves a received part's cost from stock to the job.</summary>
    public async Task AllocatePartAsync(Actor actor, long billLineId, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.StoresEdit);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await AllocatePartCoreAsync(actor, billLineId, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    internal async Task AllocatePartCoreAsync(Actor actor, long billLineId, CancellationToken ct)
    {
        var line = await db.SupplierBillLines.FirstOrDefaultAsync(l => l.Id == billLineId && l.LineId != null, ct) ?? throw new NotFoundException("Part not found.");
        var bill = await db.SupplierBills.AsNoTracking().FirstAsync(b => b.Id == line.BillId, ct);
        if (bill.CancelledAt is not null) throw new BusinessRuleException("bill", "This bill was cancelled.");
        if (line.ReceivedAt is null) throw new BusinessRuleException("received", $"{line.Description} has not been received by the stores yet.");
        if (line.AllocatedAt is not null) return;
        line.AllocatedAt = clock.Now;
        line.AllocatedBy = actor.UserId;
        var jobNo = await db.Jobs.Where(j => j.Id == bill.JobId).Select(j => j.JobNo).FirstAsync(ct);
        if (line.Amount > 0)
            Ledger.Post(db, clock, actor, LocalTime.Today(clock), $"{line.Description} allocated to {jobNo}", "part_allocation", line.Id, bill.JobId,
                Ledger.Dr(Ledger.PartsCost, line.Amount), Ledger.Cr(Ledger.Stock, line.Amount));
        Audit.Add(db, clock, actor, "allocate_part", "supplier_bill_line", line.Id, after: new { line.Description, line.Amount }, jobId: bill.JobId);
    }

    public async Task<StoresOverview> OverviewAsync(Actor actor, CancellationToken ct = default)
    {
        var waiting = (await db.StockItemChanges.AsNoTracking().Where(c => c.State == ChangeState.Pending).Select(c => c.ItemId).ToListAsync(ct)).ToHashSet();
        Permissions.Require(actor, Permission.JobsView);
        var items = await db.StockItems.AsNoTracking().OrderBy(i => i.Category).ThenBy(i => i.Name).ToListAsync(ct);
        var midnight = new DateTimeOffset(LocalTime.Today(clock).ToDateTime(TimeOnly.MinValue), LocalTime.Offset).ToUniversalTime();
        var issuedToday = await db.StockMovements.CountAsync(m => m.At >= midnight && m.Type == MovementType.Issue, ct)
            + await db.PaintMixes.CountAsync(m => m.At >= midnight, ct);
        var owed = await db.SupplierBills.AsNoTracking().Where(b => b.CancelledAt == null && b.Total > b.Paid)
            .GroupBy(b => b.SupplierId).Select(g => g.Sum(b => b.Total - b.Paid)).ToListAsync(ct);

        var reqs = await db.MaterialRequests.AsNoTracking().Where(r => r.State == RequestState.Waiting || r.State == RequestState.Held)
            .OrderBy(r => r.CreatedAt).Take(50).ToListAsync(ct);
        var jobIds = reqs.Select(r => r.JobId).ToList();
        var recentMoves = await db.StockMovements.AsNoTracking().Where(m => m.JobId != null && m.Type == MovementType.Issue)
            .OrderByDescending(m => m.Id).Take(8).ToListAsync(ct);
        jobIds.AddRange(recentMoves.Select(m => m.JobId!.Value));
        var partLines = await db.SupplierBillLines.AsNoTracking().Where(l => l.LineId != null && l.AllocatedAt == null)
            .Join(db.SupplierBills.Where(b => b.CancelledAt == null && b.JobId != null), l => l.BillId, b => b.Id, (l, b) => new { l, b.SupplierId, b.BillNo, JobId = b.JobId!.Value })
            .Take(100).ToListAsync(ct);
        jobIds.AddRange(partLines.Select(p => p.JobId));
        var jobs = await db.Jobs.AsNoTracking().Where(j => jobIds.Contains(j.Id)).Select(j => new { j.Id, j.Vehicle!.Province, j.Vehicle.PlateNo }).ToDictionaryAsync(j => j.Id, ct);
        var empIds = reqs.Where(r => r.EmployeeId != null).Select(r => r.EmployeeId!.Value).ToList();
        var emps = await db.Employees.AsNoTracking().Where(e => empIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Name, ct);
        var supIds = partLines.Select(p => p.SupplierId).Distinct().ToList();
        var sups = await db.Suppliers.AsNoTracking().Where(s => supIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        var byId = items.ToDictionary(i => i.Id);

        return new StoresOverview(items.Sum(i => Money.Round(i.QtyOnHand * i.AvgCost)), items.Count(i => i.IsActive), items.Count(i => i.IsActive && StatusOf(i) == "Reorder"),
            issuedToday, owed.Sum(), owed.Count,
            reqs.Select(r => new RequestRow(r.Id, r.Version, r.JobId, jobs[r.JobId].Province, jobs[r.JobId].PlateNo, r.Section, WorkOrderService.Code(r.Section),
                r.ItemId, byId[r.ItemId].Name, byId[r.ItemId].Unit, r.Quantity, r.Extra, r.ApprovedAt is not null, r.Reason,
                r.EmployeeId is { } e ? emps.GetValueOrDefault(e) : null, r.State, r.StoreNote, r.CreatedAt)).ToList(),
            recentMoves.Select(m => new IssueRow(m.Id, byId[m.ItemId].Name, byId[m.ItemId].Unit, -m.Quantity, -m.Value, m.JobId,
                jobs[m.JobId!.Value].Province, jobs[m.JobId!.Value].PlateNo, m.Section, m.Type, m.At)).ToList(),
            partLines.Select(p => new PartToReceive(p.l.Id, p.l.BillId, sups[p.SupplierId], p.BillNo, p.JobId, jobs[p.JobId].Province, jobs[p.JobId].PlateNo,
                p.l.Description, p.l.Amount, p.l.ReceivedAt)).ToList(),
            items.Where(i => i.IsActive).Select(i => Row(i, waiting.Contains(i.Id))).ToList());
    }
}
