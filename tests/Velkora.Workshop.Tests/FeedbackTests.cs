using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Services;

namespace Velkora.Workshop.Tests;

/// <summary>Points the garage raised after walking through 0.8.0.</summary>
public class FeedbackTests(GaragesFixture f) : IClassFixture<GaragesFixture>
{
    private static readonly IClock Clock = new SystemClock();
    private static DateOnly Today => LocalTime.Today(Clock);

    private static async Task<Actor> Owner(WorkshopDb db)
    {
        var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
        return new Actor(u.Id, u.Role, u.DisplayName);
    }

    private static async Task<(long jobId, long estimateId)> InsuranceJob(WorkshopDb db, Actor owner, string plate, params (Section s, string d, decimal a)[] lines)
    {
        var ins = await db.Insurers.FirstOrDefaultAsync() ?? await new MasterService(db, Clock).AddInsurerAsync(owner, "HNB General Insurance");
        var job = await new JobService(db, Clock).CreateAsync(owner, new CreateJobRequest(JobType.Insurance, null, "K. Kumara", "0770000000", "Divulapitiya", "WP", plate,
            "Honda", "Insight", BodyType.Sedan, ins.Id, "C-77", "", Today, null, null, ""));
        var est = await db.Estimates.FirstAsync(e => e.JobId == job.Id);
        var es = new EstimateService(db, Clock);
        foreach (var (s, d, a) in lines) await es.AddLineAsync(owner, est.Id, new LineInput(null, s, d, PartBasis.None, 1, a));
        return (job.Id, est.Id);
    }

    private static async Task Assess(WorkshopDb db, Actor owner, long estimateId)
    {
        var es = new EstimateService(db, Clock);
        var h = new RevisionHeader(Today, "Mr. A. Silva", "", "");
        var rev = await es.StartRevisionAsync(owner, estimateId, h);
        var lines = await db.EstimateLines.Where(l => l.EstimateId == estimateId).ToListAsync();
        rev = await es.SaveRevisionAsync(owner, rev.Id, new SaveRevisionRequest(rev.Version, h,
            lines.Select(l => new DecisionInput(l.Id, AssessorCode.Allowed, PartBasis.None, l.Amount, null, null, null, null, "")).ToList(), []));
        await es.LockWithSheetAsync(db, owner, rev.Id, rev.Version);
    }

    [Fact]
    public async Task Opening_stock_takes_a_cost_once_and_a_count_found_can_carry_its_own_cost()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var st = new StoresService(db, Clock);
        var tape = await st.SaveItemAsync(owner, null, new StockItemInput("Masking tape FB1", StockCategory.Consumables, "roll", 0, true, null, null, SellingPrice: 100m));
        var disc = await st.SaveItemAsync(owner, null, new StockItemInput("Flap disc FB1", StockCategory.Consumables, "piece", 0, true, null, null, SellingPrice: 100m));
        var stockBefore = await db.JournalLines.Where(l => l.AccountCode == Ledger.Stock).SumAsync(l => l.Debit - l.Credit);

        await st.OpeningStockAsync(owner, [new OpeningLine(tape.Id, 12, 450), new OpeningLine(disc.Id, 5, 380)]);
        var rows = (await st.ItemsAsync(owner)).Where(i => i.Id == tape.Id || i.Id == disc.Id).ToDictionary(i => i.Id);
        Assert.Equal(12m, rows[tape.Id].Qty);
        Assert.Equal(450m, rows[tape.Id].AvgCost);
        Assert.Equal(1900m, rows[disc.Id].Value);
        Assert.Equal(stockBefore + 7300m, await db.JournalLines.Where(l => l.AccountCode == Ledger.Stock).SumAsync(l => l.Debit - l.Credit));

        // Only once, and only before anything else moved.
        await Assert.ThrowsAsync<BusinessRuleException>(() => st.OpeningStockAsync(owner, [new OpeningLine(tape.Id, 1, 450)]));

        // A count finds 4 more rolls bought at 600: the average moves to (12 x 450 + 4 x 600) / 16.
        await st.AdjustAsync(owner, new AdjustInput(tape.Id, 4, "Count, box found in the store room", 600));
        var after = (await st.ItemsAsync(owner)).Single(i => i.Id == tape.Id);
        Assert.Equal(16m, after.Qty);
        Assert.Equal(487.5m, after.AvgCost);
        // Missing stock always goes out at the average cost, whatever is typed.
        await st.AdjustAsync(owner, new AdjustInput(tape.Id, -2, "Count", 1));
        var m = await db.StockMovements.Where(x => x.ItemId == tape.Id).OrderBy(x => x.Id).LastAsync();
        Assert.Equal(-975m, m.Value);

        // An item that never had a cost can't be counted up without one.
        var primer = await st.SaveItemAsync(owner, null, new StockItemInput("Plastic primer FB1", StockCategory.Paint, "L", 0, true, null, null, SellingPrice: 100m));
        await Assert.ThrowsAsync<BusinessRuleException>(() => st.AdjustAsync(owner, new AdjustInput(primer.Id, 2, "Count")));
    }

    [Fact]
    public async Task Customer_own_work_skips_the_assessor_and_goes_on_the_customer_bill_only()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var (jobId, mainId) = await InsuranceJob(db, owner, "FB-2", (Section.Repair, "Front bumper", 12000), (Section.Paint, "Front bumper", 15000));
        await Assess(db, owner, mainId);
        var es = new EstimateService(db, Clock);
        var own = await es.AddSupplementaryAsync(owner, jobId, default, paidByCustomer: true);
        Assert.Equal("C1", own.Label);
        await es.AddLineAsync(owner, own.Id, new LineInput(null, Section.Repair, "Rear buffer dent", PartBasis.None, 1, 8000));
        await es.AddLineAsync(owner, own.Id, new LineInput(null, Section.Paint, "Rear buffer", PartBasis.None, 1, 11000));
        await Assert.ThrowsAsync<BusinessRuleException>(() => es.StartRevisionAsync(owner, own.Id, new RevisionHeader(Today, "Mr. A. Silva", "", "")));

        var money = new MoneyService(db, Clock);
        var ready = await money.ReadinessAsync(owner, jobId);
        Assert.Equal(27000m, ready.InsurerAmount);
        Assert.Equal(19000m, ready.CustomerAmount);
        Assert.Equal(0, ready.PendingLines);

        // The own work shows on the work order straight away, with no assessor in between.
        var wos = new WorkOrderService(db, Clock);
        await wos.SetSectionsAsync(owner, jobId, [WorkSection.Denting, WorkSection.Painting]);
        var denting = (await wos.GetAsync(owner, jobId)).Sections.Single(s => s.Section == WorkSection.Denting);
        Assert.Contains(denting.Tasks, t => t.Text.StartsWith("REAR BUFFER DENT"));
    }

    [Fact]
    public async Task Customer_mechanical_work_typed_as_repair_moves_to_its_own_mechanical_repair_sheet()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var (jobId, mainId) = await InsuranceJob(db, owner, "FB-2M", (Section.Repair, "F buffer", 12000));
        await Assess(db, owner, mainId);
        var es = new EstimateService(db, Clock);
        var own = await es.AddSupplementaryAsync(owner, jobId, default, paidByCustomer: true);
        var gear = await es.AddLineAsync(owner, own.Id, new LineInput(null, Section.Repair, "Gear box service", PartBasis.None, 1, 8000));
        var wos = new WorkOrderService(db, Clock);
        Assert.Contains((await wos.GetAsync(owner, jobId)).Sections.Single(s => s.Section == WorkSection.Denting).Tasks, t => t.Text.StartsWith("GEAR BOX SERVICE"));

        // Moved to mechanical repair: it leaves the denting sheet and gets a mechanical repair sheet of its own.
        await es.UpdateLineAsync(owner, gear.Id, new LineInput(gear.LineNo, Section.Mechanical, "Gear box service", PartBasis.None, 1, 8000, Version: gear.Version));
        db.ChangeTracker.Clear();
        var wo = await wos.GetAsync(owner, jobId);
        Assert.DoesNotContain(wo.Sections.Single(s => s.Section == WorkSection.Denting).Tasks, t => t.Text.StartsWith("GEAR BOX SERVICE"));
        Assert.Contains(wo.Sections.Single(s => s.Section == WorkSection.Mechanical).Tasks, t => t.Text == "GEAR BOX SERVICE");
        Assert.Equal(8000m, (await new MoneyService(db, Clock).ReadinessAsync(owner, jobId)).CustomerAmount);
    }

    [Fact]
    public async Task Late_approval_clears_working_before_approval_and_a_job_without_parts_needs_no_parts_section()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var (jobId, mainId) = await InsuranceJob(db, owner, "FB-3", (Section.Repair, "Rear bumper", 8000), (Section.Paint, "Rear bumper", 12000));
        var jobs = new JobService(db, Clock);
        var job = await db.Jobs.AsNoTracking().FirstAsync(j => j.Id == jobId);
        await jobs.SetWorkBeforeApprovalAsync(owner, jobId, new WorkBeforeApprovalRequest(job.Version, true, "Mr. A. Silva", "Phone call"));
        Assert.True((await db.Jobs.AsNoTracking().FirstAsync(j => j.Id == jobId)).WorkAllowedBeforeApproval);

        await Assess(db, owner, mainId);
        Assert.False((await db.Jobs.AsNoTracking().FirstAsync(j => j.Id == jobId)).WorkAllowedBeforeApproval);

        var wos = new WorkOrderService(db, Clock);
        Assert.False((await wos.GetAsync(owner, jobId)).HasParts);
        await Assert.ThrowsAsync<BusinessRuleException>(() => wos.SetSectionsAsync(owner, jobId, [WorkSection.Denting, WorkSection.SpareParts]));
        await wos.SetSectionsAsync(owner, jobId, [WorkSection.Denting, WorkSection.Painting]);
        var detail = await new JobQueries(db, Clock).GetAsync(owner, jobId);
        // No spare parts on the estimates: the job card has no Parts stage at all.
        Assert.DoesNotContain(detail.Steps, s => s.Name == "Parts");
        Assert.Equal(Stage.Denting, detail.Stage);
    }

    [Fact]
    public async Task Purchasing_shows_the_stores_GRN_and_allocation_once_they_happen()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var (jobId, mainId) = await InsuranceJob(db, owner, "FB-4", (Section.Parts, "Tail lamp RH", 24000));
        await Assess(db, owner, mainId);
        var pur = new PurchasingService(db, Clock);
        var shop = (await pur.SaveSupplierAsync(owner, null, new SupplierInput("Kandy Road Auto FB4", "", "", 30, true))).Id;
        var line = (await pur.GetAsync(owner, jobId)).Parts.Single();
        await pur.SavePurchasesAsync(owner, jobId, new SavePurchasesRequest(Today, [new PurchaseInput(line.LineId, "", shop, "KR-11", PaymentTerms.Credit, 19000)]));
        string Step(JobPurchasing p, string n) => p.Steps.Single(s => s.Name == n).State;
        var p1 = await pur.GetAsync(owner, jobId);
        Assert.Equal("done", Step(p1, "Buy below price"));
        Assert.Equal("current", Step(p1, "Stores GRN"));

        var st = new StoresService(db, Clock);
        var billLine = await db.SupplierBillLines.SingleAsync(b => b.LineId == line.LineId);
        var jq = new JobQueries(db, Clock);
        Assert.NotEqual("done", (await jq.GetAsync(owner, jobId)).Steps.Single(x => x.Name == "Parts").State);
        await st.ReceivePartAsync(owner, billLine.Id);
        var p2 = await pur.GetAsync(owner, jobId);
        Assert.Equal("done", Step(p2, "Stores GRN"));
        Assert.Equal("current", Step(p2, "Allocate"));
        await st.AllocatePartAsync(owner, billLine.Id);
        // The job card's Parts step follows the allocation, not the work order.
        Assert.Equal("done", (await jq.GetAsync(owner, jobId)).Steps.Single(x => x.Name == "Parts").State);
        var p3 = await pur.GetAsync(owner, jobId);
        Assert.Equal("done", Step(p3, "Allocate"));
        Assert.NotNull(p3.Parts.Single().Bought!.AllocatedAt);
        var row = (await pur.OverviewAsync(owner)).Jobs.Single(j => j.JobId == jobId);
        Assert.Equal(1, row.Allocated);
    }

    [Fact]
    public async Task Insurers_get_their_address_for_letters_and_printing_a_letter_is_recorded()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var m = new MasterService(db, Clock);
        var ins = await m.AddInsurerAsync(owner, "Allianz Insurance FB5");
        Assert.StartsWith("ALLIANZ INSURANCE LANKA LTD", ins.Address);
        var other = await m.AddInsurerAsync(owner, "New Insurer FB5");
        Assert.Equal("", other.Address);

        var (jobId, _) = await InsuranceJob(db, owner, "FB-5", (Section.Repair, "Door", 5000));
        await m.RecordLetterAsync(owner, jobId, "claim-release", null);
        Assert.True(await db.Audit.AnyAsync(a => a.JobId == jobId && a.Action == "print_letter"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.RecordLetterAsync(owner, jobId, "anything", null));
    }
}
