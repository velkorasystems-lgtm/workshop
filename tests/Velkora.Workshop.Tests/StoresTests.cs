using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Services;

namespace Velkora.Workshop.Tests;

public class StoresTests(GaragesFixture f) : IClassFixture<GaragesFixture>
{
    private static readonly IClock Clock = new SystemClock();

    private static async Task<(Actor owner, long jobId)> Job(WorkshopDb db, string plate)
    {
        var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
        var owner = new Actor(u.Id, u.Role, u.DisplayName);
        var job = await new JobService(db, Clock).CreateAsync(owner, new CreateJobRequest(JobType.Personal, null, "C", "0770000000", "", "WP", plate,
            "Toyota", "Vitz", BodyType.Hatchback, null, "", "", null, null, null, ""));
        return (owner, job.Id);
    }

    private static async Task<long> Shop(WorkshopDb db, Actor owner, string name) =>
        (await db.Suppliers.FirstOrDefaultAsync(s => s.Name == name))?.Id
        ?? (await new PurchasingService(db, Clock).SaveSupplierAsync(owner, null, new SupplierInput(name, "", "", 30, true))).Id;

    [Fact]
    public async Task Stock_follows_its_movements_at_average_cost_and_never_goes_below_zero()
    {
        await using var db = f.Db(f.A);
        var (owner, jobId) = await Job(db, "ST-1");
        var st = new StoresService(db, Clock);
        var item = await st.SaveItemAsync(owner, null, new StockItemInput("2K clear coat ST1", StockCategory.Paint, "L", 4, true, 10, 100, SellingPrice: 100m));
        var shop = await Shop(db, owner, "Lanka Auto Paints");
        await st.GoodsReceivedAsync(owner, new GoodsReceivedRequest(shop, "LAP-1", PaymentTerms.Credit, null, [new GrnLine(item.Id, 10, 200)]));
        await st.IssueAsync(owner, new IssueInput(jobId, WorkSection.Painting, item.Id, 4, "", false));
        await Assert.ThrowsAsync<BusinessRuleException>(() => st.IssueAsync(owner, new IssueInput(jobId, WorkSection.Painting, item.Id, 20, "", false)));

        var row = (await st.ItemsAsync(owner)).Single(i => i.Id == item.Id);
        Assert.Equal(16m, row.Qty);
        Assert.Equal(150m, row.AvgCost);
        var moves = await db.StockMovements.Where(m => m.ItemId == item.Id).ToListAsync();
        Assert.Equal(row.Qty, moves.Sum(m => m.Quantity));
        Assert.Equal(-600m, moves.Single(m => m.Type == MovementType.Issue).Value);
        // The same bill number from the same shop is refused for the stores too.
        await Assert.ThrowsAsync<BusinessRuleException>(() => st.GoodsReceivedAsync(owner, new GoodsReceivedRequest(shop, "lap 1", PaymentTerms.Cash, null, [new GrnLine(item.Id, 1, 1)])));
        // Movements can't be edited in the database.
        await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlAsync($"UPDATE stock_movements SET quantity = 1 WHERE id = {moves[0].Id}"));
    }

    [Fact]
    public async Task Extra_issue_needs_the_workshop_manager()
    {
        await using var db = f.Db(f.A);
        var (owner, jobId) = await Job(db, "ST-2");
        var st = new StoresService(db, Clock);
        var item = await st.SaveItemAsync(owner, null, new StockItemInput("Masking tape ST2", StockCategory.Consumables, "rolls", 10, true, 20, 300, SellingPrice: 100m));
        var keeper = new Actor(owner.UserId, Role.StoreKeeper, "Nadeesha");
        var tech = new Actor(owner.UserId, Role.Technician, "Nimal");
        var id = await st.RequestAsync(tech, new RequestInput(jobId, WorkSection.Painting, item.Id, 2, true, "Bonnet needs a second coat", null));
        var req = await db.MaterialRequests.AsNoTracking().FirstAsync(r => r.Id == id);
        await Assert.ThrowsAsync<BusinessRuleException>(() => st.IssueRequestAsync(keeper, id, req.Version));
        await Assert.ThrowsAsync<ForbiddenException>(() => st.ApproveAsync(keeper, id, req.Version));
        await st.ApproveAsync(new Actor(owner.UserId, Role.WorkshopManager, "Asanka"), id, req.Version);
        req = await db.MaterialRequests.AsNoTracking().FirstAsync(r => r.Id == id);
        await st.IssueRequestAsync(keeper, id, req.Version);
        await Assert.ThrowsAsync<ConflictException>(() => st.IssueRequestAsync(keeper, id, req.Version));
        Assert.Equal(18m, (await st.ItemsAsync(owner)).Single(i => i.Id == item.Id).Qty);
    }

    [Fact]
    public async Task Paint_formulas_import_and_a_mix_costs_the_bases_and_takes_them_from_stock()
    {
        await using var db = f.Db(f.B);
        var (owner, jobId) = await Job(db, "ST-3");
        var p = new PaintService(db, Clock);
        var machine = await p.SaveMachineAsync(owner, null, new MachineInput("Machine ST3", 0.40m, true));
        var white = await p.AddBaseAsync(owner, new BaseInput(machine.Id, "B01", "White", 6500, "#F4F4F0", 1));
        var binder = await p.AddBaseAsync(owner, new BaseInput(machine.Id, "B18", "Binder, clear", 4200, "", 1));
        var black = await p.AddBaseAsync(owner, new BaseInput(machine.Id, "B12", "Jet black", 7200, "#111111", 0.5m));

        byte[] Book(params object[][] rows)
        {
            using var wb = new XLWorkbook();
            var ws = wb.AddWorksheet(PaintService.TemplateSheet);
            for (var c = 0; c < PaintService.TemplateColumns.Length; c++) ws.Cell(1, c + 1).Value = PaintService.TemplateColumns[c];
            for (var r = 0; r < rows.Length; r++) for (var c = 0; c < rows[r].Length; c++) ws.Cell(r + 2, c + 1).Value = XLCellValue.FromObject(rows[r][c]);
            using var ms = new MemoryStream(); wb.SaveAs(ms); return ms.ToArray();
        }
        var bad = await p.ImportAsync(owner, machine.Id, new MemoryStream(Book(["070", "White Pearl", "", "B01", 600], ["070", "White Pearl", "", "B99", 400])));
        Assert.Contains(bad.Errors, e => e.Contains("Row 3") && e.Contains("B99"));
        Assert.Equal(0, await db.PaintFormulas.CountAsync(x => x.MachineId == machine.Id));

        var ok = await p.ImportAsync(owner, machine.Id, new MemoryStream(Book(["070", "White Pearl", "", "B01", 620], ["070", "White Pearl", "", "B18", 360], ["070", "White Pearl", "", "B12", 20])));
        Assert.Equal(1, ok.Formulas);
        var formula = (await p.FindAsync(owner, machine.Id, "070")).Single();
        var preview = await p.PreviewAsync(owner, formula.Id, 450);
        Assert.Equal(450m, preview.Lines.Sum(l => l.Grams));
        Assert.Equal(180m, preview.MachineCharge);
        Assert.Equal(preview.BaseCost + 180m, preview.Total);

        // No base paint in stock yet: the mix is refused.
        await Assert.ThrowsAsync<BusinessRuleException>(() => p.RecordMixAsync(owner, new MixInput(jobId, formula.Id, 450, false)));
        var shop = await Shop(db, owner, "Paint House");
        await new StoresService(db, Clock).GoodsReceivedAsync(owner, new GoodsReceivedRequest(shop, "PH-1", PaymentTerms.Cash, null,
            [new GrnLine(white.StockItemId, 5, 6000), new GrnLine(binder.StockItemId, 5, 4000), new GrnLine(black.StockItemId, 1, 7000)]));
        await p.RecordMixAsync(owner, new MixInput(jobId, formula.Id, 450, false));
        var bases = await p.BasesAsync(owner, machine.Id);
        Assert.Equal(4.721m, bases.Single(b => b.Code == "B01").StockKg); // 279 g of white used
        Assert.NotNull(bases.Single(b => b.Code == "B01").DaysLeft);
    }

    [Fact]
    public async Task Costing_sheet_is_typed_in_by_quantity_then_checked_and_locked_and_stock_and_pay_follow_it()
    {
        await using var db = f.Db(f.B);
        var (owner, jobId) = await Job(db, "ST-4");
        var w = new WorkOrderService(db, Clock);
        var st = new StoresService(db, Clock);
        var c = new CostingService(db, Clock);
        var t1 = await w.SaveEmployeeAsync(owner, null, new EmployeeInput("Ruwan ST4", Trade.Tinker, "", true));
        var t2 = await w.SaveEmployeeAsync(owner, null, new EmployeeInput("Kasun ST4", Trade.Tinker, "", true));
        var tape = await st.SaveItemAsync(owner, null, new StockItemInput("Masking tape ST4", StockCategory.Consumables, "roll", 0, true, 20, 300, SellingPrice: 100m));
        var p320 = await st.SaveItemAsync(owner, null, new StockItemInput("Sanding paper 320 ST4", StockCategory.Paint, "sheet", 0, true, 100, 50, SellingPrice: 100m));
        var disc = await st.SaveItemAsync(owner, null, new StockItemInput("Cutting disc ST4", StockCategory.Consumables, "piece", 0, true, 10, 400, SellingPrice: 100m));
        var shop = await Shop(db, owner, "Super Tyre ST4");

        // The printed rows are linked to stores items in Settings; rates come from there.
        var rows = await c.RowsAsync(owner);
        long Row(string label, string detail = "") => rows.Single(r => r.Label == label && r.Detail == detail).Id;
        var link = new Dictionary<long, long> { [Row("Masking tape")] = tape.Id, [Row("Sanding papers", "320")] = p320.Id, [Row("Cutting disc")] = disc.Id };
        await c.SaveRowsAsync(owner, rows.Select(r => new CostRowInput(r.Id, r.Part, r.Label, r.Detail, r.Kind, link.TryGetValue(r.Id, out var x) ? x : r.StockItemId, r.IsActive)).ToList());

        await w.SetSectionsAsync(owner, jobId, [WorkSection.Denting]);
        var s = (await w.GetAsync(owner, jobId)).Sections.Single();
        await w.UpdateSectionAsync(owner, s.Id, new UpdateSectionRequest(s.Version, SectionStatus.InProgress, "", null, [new(t1.Id, 66.67m), new(t2.Id, 33.33m)]));
        // Stores gave two rolls of tape to the job while it was in the workshop.
        await st.IssueAsync(owner, new IssueInput(jobId, WorkSection.Painting, tape.Id, 2, "", false));

        var fd = new Actor(owner.UserId, Role.StoreKeeper, "Store keeper");
        CostSheetSave Sheet(uint? v, decimal tapeQty, bool signed, string paintCode = "") => new(v,
            [new(Row("Masking tape"), CostSheetPart.Paint, null, null, tapeQty, null, null, null, null, null),
             new(Row("Sanding papers", "320"), CostSheetPart.Paint, null, null, 5, null, null, null, null, null),
             new(Row("Paint, main"), CostSheetPart.Paint, null, paintCode, paintCode == "" ? 0 : 100, null, null, null, null, null),
             new(Row("Cutting disc"), CostSheetPart.Denting, null, null, 2, null, null, null, null, null),
             new(Row("Wheel alignment"), CostSheetPart.InsuranceConsumables, null, null, 0, 2500, shop, "ST4-881", PaymentTerms.Cash, null)],
            [new(WorkSection.Denting, "Front panel and fender", 10001)], signed, signed, "");
        await c.SaveAsync(fd, jobId, Sheet(null, 1, false, "ZZ9"));
        var view = await c.GetAsync(fd, jobId);
        // Less tape than stores issued, and a colour with no formula, are both flagged; nothing can be locked yet.
        Assert.Contains("at least", view.Paint.Single(l => l.Label == "Masking tape").Problem);
        Assert.Contains("No paint formula", view.Paint.Single(l => l.Label == "Paint, main").Problem);
        Assert.False(view.CanLock);
        Assert.Contains(view.Blocking, b => b.Contains("must be done"));
        Assert.Contains(view.Blocking, b => b.Contains("signed"));

        await c.SaveAsync(fd, jobId, Sheet(view.Version, 3, true));
        s = (await w.GetAsync(owner, jobId)).Sections.Single();
        Assert.Null(s.JobAmount); // labour stays on the sheet; the work order holds who did the work
        await w.UpdateSectionAsync(owner, s.Id, new UpdateSectionRequest(s.Version, SectionStatus.Done, "", null, [new(t1.Id, 66.67m), new(t2.Id, 33.33m)]));
        view = await c.GetAsync(owner, jobId);
        Assert.Empty(view.Blocking);
        Assert.Equal(900m + 250m, view.PaintTotal);   // 3 rolls at 300, 5 sheets at 50
        Assert.Equal(800m + 2500m, view.RightTotal);  // 2 discs at 400, wheel alignment bill

        await Assert.ThrowsAsync<BusinessRuleException>(() => c.LockAsync(fd, jobId, view.Version!.Value));
        // The person who typed it in can't also check it, unless they are the owner.
        await Assert.ThrowsAsync<BusinessRuleException>(() => c.LockAsync(new Actor(owner.UserId, Role.WorkshopManager, "WM"), jobId, view.Version!.Value));
        var wagesBefore = await db.JournalLines.Where(l => l.AccountCode == Ledger.WagesPayable).SumAsync(l => l.Credit - l.Debit);
        await c.LockAsync(owner, jobId, view.Version!.Value);

        var items = (await st.ItemsAsync(owner)).ToDictionary(i => i.Id);
        Assert.Equal((17m, 95m, 8m), (items[tape.Id].Qty, items[p320.Id].Qty, items[disc.Id].Qty));
        Assert.Equal(1950m, -await db.StockMovements.Where(m => m.JobId == jobId).SumAsync(m => m.Value));
        Assert.Equal(1950m + 2500m, await db.JournalLines.Where(l => l.AccountCode == Ledger.MaterialsCost)
            .Join(db.Journal.Where(e => e.JobId == jobId), l => l.EntryId, e => e.Id, (l, e) => l).SumAsync(l => l.Debit - l.Credit));
        Assert.Equal(10001m, (await db.WorkerEarnings.Where(e => e.JobId == jobId).ToListAsync()).Sum(e => e.Amount));
        Assert.Equal(10001m, await db.JournalLines.Where(l => l.AccountCode == Ledger.WagesPayable).SumAsync(l => l.Credit - l.Debit) - wagesBefore);
        var locked = await c.GetAsync(owner, jobId);
        Assert.Equal("Locked", locked.State);
        // The wheel alignment bill made at lock is counted once, in its own row, not again as outside work.
        Assert.DoesNotContain(locked.Summary, x => x.Name.StartsWith("Outside work"));
        Assert.Equal(2500m, locked.Insurance.Single(l => l.Label == "Wheel alignment").Amount);
        var lockedVersion = (await c.GetAsync(owner, jobId)).Version;
        await Assert.ThrowsAsync<BusinessRuleException>(() => c.SaveAsync(fd, jobId, Sheet(lockedVersion, 4, true)));
        await Assert.ThrowsAsync<BusinessRuleException>(() => st.IssueAsync(owner, new IssueInput(jobId, WorkSection.Denting, disc.Id, 1, "", false)));
    }
}
