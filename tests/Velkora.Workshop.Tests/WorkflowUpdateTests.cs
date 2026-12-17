using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Services;
using Velkora.Workshop.Core.Storage;

namespace Velkora.Workshop.Tests;

/// <summary>1.1.0: several kinds of work and claims when a job is opened, check-in, work order filled from estimates,
/// documents replaced with history, job finance and the JOB DETAILS export.</summary>
public class WorkflowUpdateTests(GaragesFixture f) : IClassFixture<GaragesFixture>
{
    private static readonly IClock Clock = new SystemClock();
    private static DateOnly Today => LocalTime.Today(Clock);
    private static readonly byte[] Pdf = "%PDF-1.4\n% test file\n"u8.ToArray();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vwt-wf-" + Guid.NewGuid().ToString("N")[..6]);

    private static async Task<Actor> Owner(WorkshopDb db)
    {
        var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
        return new Actor(u.Id, u.Role, u.DisplayName);
    }

    private static CreateJobRequest Request(string plate, long? insurerId, IReadOnlyList<JobCategory>? cats = null, IReadOnlyList<NewClaimInput>? more = null) =>
        new(insurerId is null ? JobType.Personal : JobType.Insurance, null, "W. Fernando", "0711234567", "", "WP", plate, "Suzuki", "Wagon R", BodyType.Hatchback,
            insurerId, insurerId is null ? "" : "A-100", "", insurerId is null ? null : Today, null, null, "", Categories: cats, MoreClaims: more);

    private static async Task Assess(WorkshopDb db, Actor owner, long estimateId, params (Section Section, string Text, decimal Amount, AssessorCode Code, decimal? Allowed)[] lines)
    {
        var es = new EstimateService(db, Clock);
        var ids = new List<long>();
        foreach (var l in lines)
            ids.Add((await es.AddLineAsync(owner, estimateId, new LineInput(null, l.Section, l.Text, l.Section == Section.Parts ? PartBasis.RC : PartBasis.None, 1, l.Amount))).Id);
        var h = new RevisionHeader(Today, "Mr. Assessor", "Black", "");
        var rev = await es.StartRevisionAsync(owner, estimateId, h);
        rev = await es.SaveRevisionAsync(owner, rev.Id, new SaveRevisionRequest(rev.Version, h,
            ids.Select((id, i) => new DecisionInput(id, lines[i].Code, lines[i].Section == Section.Parts ? PartBasis.RC : PartBasis.None, lines[i].Allowed, null, null, null,
                lines[i].Code == AssessorCode.OwnersAccount ? 50m : null, "")).ToList(), []));
        await es.LockWithSheetAsync(db, owner, rev.Id, rev.Version);
    }

    [Fact]
    public async Task A_job_can_have_several_kinds_of_work_and_claims_from_the_start()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var ms = new MasterService(db, Clock);
        var a = await ms.AddInsurerAsync(owner, "WF Insurer A");
        var b = await ms.AddInsurerAsync(owner, "WF Insurer B");
        var jobs = new JobService(db, Clock);

        // Claims need the insurance box ticked, and the same claim can't be entered twice.
        await Assert.ThrowsAsync<BusinessRuleException>(() => jobs.CreateAsync(owner, Request("WF-1", null, [JobCategory.Personal], [new(a.Id, "X-1", "", Today)])));
        await Assert.ThrowsAsync<BusinessRuleException>(() => jobs.CreateAsync(owner, Request("WF-1", a.Id, [JobCategory.Insurance], [new(a.Id, "A-100", "", Today)])));

        var job = await jobs.CreateAsync(owner, Request("WF-1", a.Id, [JobCategory.Insurance, JobCategory.Personal, JobCategory.Mechanical],
            [new(b.Id, "B-200", "P-2", Today), new(a.Id, "A-300", "", Today)]));
        Assert.Equal(JobType.Insurance, job.JobType);
        Assert.Contains("/INS/", job.JobNo);
        Assert.Equal(JobCategories.All, job.Categories);
        var ests = await db.Estimates.AsNoTracking().Where(e => e.JobId == job.Id).OrderBy(e => e.Number).ToListAsync();
        Assert.Equal(["Main", "CL1", "CL2", "C3"], ests.Select(e => e.Label));
        Assert.Equal(b.Id, ests[1].InsurerId);
        Assert.True(ests[3].PaidByCustomer);

        // A personal job that later gets a claim becomes an insurance and personal job.
        var p = await jobs.CreateAsync(owner, Request("WF-2", null, [JobCategory.Personal]));
        await new EstimateService(db, Clock).AddClaimAsync(owner, p.Id, new NewClaimInput(b.Id, "B-900", "", Today));
        Assert.Equal(JobCategory.Insurance | JobCategory.Personal, (await db.Jobs.AsNoTracking().FirstAsync(j => j.Id == p.Id)).Categories);
    }

    [Fact]
    public async Task Check_in_is_shown_incomplete_until_the_signed_sheet_is_attached_and_does_not_hold_up_the_job()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var job = await new JobService(db, Clock).CreateAsync(owner, Request("WF-3", null, [JobCategory.Personal]));
        var q = new JobQueries(db, Clock);
        var steps = (await q.GetAsync(owner, job.Id)).Steps;
        Assert.Equal("Check-in", steps[0].Name);
        Assert.Equal("todo", steps[0].State);
        Assert.Equal("current", steps[1].State);
        Assert.DoesNotContain(steps, s => s.Name == "QC");

        var docs = new DocumentService(db, new LocalFileStore(_root, f.A.Slug), Clock);
        await docs.UploadAsync(owner, job.Id, 2, "sheet.pdf", "", new MemoryStream(Pdf));
        var detail = await q.GetAsync(owner, job.Id);
        Assert.Equal("done", detail.Steps[0].State);
        Assert.NotNull(detail.InventorySheetAt);
    }

    [Fact]
    public async Task Work_order_fills_itself_from_customer_work_at_once_and_from_claims_after_the_assessor()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var ins = await new MasterService(db, Clock).AddInsurerAsync(owner, "WF Insurer C");
        var jobs = new JobService(db, Clock);
        var es = new EstimateService(db, Clock);

        var personal = await jobs.CreateAsync(owner, Request("WF-4", null, [JobCategory.Personal]));
        var pm = await db.Estimates.FirstAsync(e => e.JobId == personal.Id && e.Number == 0);
        await es.AddLineAsync(owner, pm.Id, new LineInput(null, Section.Paint, "Bonnet", PartBasis.None, 1, 15000m));
        Assert.Equal([WorkSection.Painting], await db.WorkSections.Where(s => s.JobId == personal.Id).Select(s => s.Section).ToListAsync());

        var claim = await jobs.CreateAsync(owner, Request("WF-5", ins.Id, [JobCategory.Insurance]));
        var cm = await db.Estimates.FirstAsync(e => e.JobId == claim.Id && e.Number == 0);
        await es.AddLineAsync(owner, cm.Id, new LineInput(null, Section.Mechanical, "Check brakes", PartBasis.None, 1, 1000m));
        // Since 1.2 the work order is made as soon as lines go on the estimate, claim or not.
        Assert.Equal([WorkSection.Mechanical], await db.WorkSections.Where(s => s.JobId == claim.Id).Select(s => s.Section).ToListAsync());
        await es.DeleteLineAsync(owner, (await db.EstimateLines.FirstAsync(l => l.EstimateId == cm.Id)).Id);
        await Assess(db, owner, cm.Id, (Section.Repair, "Door", 9000m, AssessorCode.Allowed, 9000m), (Section.Paint, "Fender paint", 7000m, AssessorCode.NotNecessary, null));
        Assert.Equal([WorkSection.Denting, WorkSection.Mechanical, WorkSection.Painting],
            await db.WorkSections.Where(s => s.JobId == claim.Id).OrderBy(s => s.Section).Select(s => s.Section).ToListAsync());
    }

    [Fact]
    public async Task A_replaced_document_keeps_the_old_copy_and_a_signed_sheet_belongs_to_its_visit()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var ins = await new MasterService(db, Clock).AddInsurerAsync(owner, "WF Insurer D");
        var job = await new JobService(db, Clock).CreateAsync(owner, Request("WF-6", ins.Id, [JobCategory.Insurance]));
        var main = await db.Estimates.FirstAsync(e => e.JobId == job.Id && e.Number == 0);
        await Assess(db, owner, main.Id, (Section.Repair, "Bumper", 8000m, AssessorCode.Allowed, 8000m));
        var rev = await db.Revisions.FirstAsync(r => r.EstimateId == main.Id);
        var docs = new DocumentService(db, new LocalFileStore(_root, f.A.Slug), Clock);

        await Assert.ThrowsAsync<BusinessRuleException>(() => docs.UploadAsync(owner, job.Id, 1, "x.pdf", "", new MemoryStream(Pdf), revisionId: rev.Id));
        var signed = await docs.UploadAsync(owner, job.Id, DocumentService.SignedAssessorSheet, "signed.pdf", "", new MemoryStream(Pdf), revisionId: rev.Id);
        Assert.Equal(rev.Id, signed.RevisionId);

        var first = await docs.UploadAsync(owner, job.Id, 1, "claim.pdf", "", new MemoryStream(Pdf));
        var tech = new Actor(owner.UserId, Role.Technician, "Tech");
        await Assert.ThrowsAsync<ForbiddenException>(() => docs.UploadAsync(tech, job.Id, 1, "claim2.pdf", "", new MemoryStream(Pdf), replacesId: first.Id));
        var second = await docs.UploadAsync(owner, job.Id, 9, "claim2.pdf", "", new MemoryStream(Pdf), replacesId: first.Id);
        Assert.Equal(1, second.DocumentTypeId); // keeps the type of the copy it replaces
        await Assert.ThrowsAsync<BusinessRuleException>(() => docs.UploadAsync(owner, job.Id, 1, "claim3.pdf", "", new MemoryStream(Pdf), replacesId: first.Id));
        var list = await docs.ListAsync(owner, job.Id);
        Assert.NotNull(list.Documents.Single(d => d.Id == first.Id).ReplacedAt);
        Assert.Equal(1, list.Checklist.Single(c => c.DocumentTypeId == 1).Count);

        // Opening a document is logged.
        var (_, s) = await docs.OpenAsync(owner, second.Id); s.Dispose();
        Assert.True(await db.Audit.AnyAsync(a => a.Action == "open" && a.EntityId == second.Id.ToString()));
    }

    [Fact]
    public async Task Job_finance_splits_approved_amounts_and_costs_and_the_excel_shows_the_same_figures()
    {
        await using var db = f.Db(f.B);
        var owner = await Owner(db);
        var ins = await new MasterService(db, Clock).AddInsurerAsync(owner, "WF Insurer E");
        var job = await new JobService(db, Clock).CreateAsync(owner, Request("WF-7", ins.Id, [JobCategory.Insurance]));
        var main = await db.Estimates.FirstAsync(e => e.JobId == job.Id && e.Number == 0);
        await Assess(db, owner, main.Id,
            (Section.Repair, "Rear door", 20000m, AssessorCode.Allowed, 18000m),
            (Section.Paint, "Rear door paint", 12000m, AssessorCode.OwnersAccount, 12000m),
            (Section.Misc, "Clips and tape", 3000m, AssessorCode.Allowed, 2500m),
            (Section.Mechanical, "Wheel alignment", 2000m, AssessorCode.Allowed, 2000m));

        var m = new MoneyService(db, Clock);
        // Commission is a job cost only, and the person paid must be named.
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Expense, Today, "Commission", "Referral", null, 1500m, Ledger.Cash, job.Id, JobCharge.CostOnly)));
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Expense, Today, "Commission", "Referral", null, 1500m, Ledger.Cash, job.Id, JobCharge.ChargeCustomer, 1500m, "Nimal")));
        await m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Expense, Today, "Commission", "Referral", null, 1500m, Ledger.Cash, job.Id, JobCharge.CostOnly, null, "Nimal"));

        var fin = await new JobFinanceService(db).GetAsync(owner, job.Id);
        Assert.Equal(18000m, fin.DentingInsurance);
        Assert.Equal(6000m, fin.PaintingInsurance);   // OA at 50%: half the insurer's,
        Assert.Equal(6000m, fin.PaintingPersonal);    // half the customer's
        Assert.Equal(2500m, fin.ConsumablesInsurance);
        Assert.Equal(2000m, fin.MechanicalApproved);
        Assert.Equal(fin.ApprovedTotal, fin.DentingInsurance + fin.ConsumablesInsurance + fin.DentingPersonal + fin.PaintingInsurance + fin.PaintingPersonal
            + fin.MechanicalApproved + fin.PartsApproved);
        Assert.Equal(1500m, fin.Commission);
        Assert.Equal("NIMAL", fin.CommissionTo);
        Assert.Equal(1500m, fin.CostTotal);
        Assert.True(fin.RevenueIsEstimate);
        Assert.Equal(fin.ApprovedTotal - 1500m, fin.Profit);

        // The workbook carries the same figures, in the garage's columns.
        var bytes = await new JobDetailsExport(db).BuildAsync(owner, Today.AddDays(-1), Today);
        using var wb = new XLWorkbook(new MemoryStream(bytes));
        var ws = wb.Worksheet("JOB DETAILS");
        Assert.Equal("Job Number", ws.Cell("A2").GetString());
        Assert.Equal("Approved For Denting", ws.Cell("H3").GetString());
        Assert.Equal("Total Commission", ws.Cell("AC2").GetString());
        var row = ws.RowsUsed().First(r => r.Cell(1).GetString() == job.JobNo);
        Assert.Equal(18000m, row.Cell("H").GetValue<decimal>());
        Assert.Equal(2500m, row.Cell("I").GetValue<decimal>());
        Assert.Equal(6000m, row.Cell("N").GetValue<decimal>());
        Assert.Equal(1500m, row.Cell("AC").GetValue<decimal>());
        Assert.Equal(fin.Profit, row.Cell("Y").GetValue<decimal>());
        Assert.True(wb.TryGetWorksheet("Re-Paint Jobs", out _));
        Assert.True(wb.TryGetWorksheet("EXP", out _));

        // Other roles can't see a job's profit.
        await Assert.ThrowsAsync<ForbiddenException>(() => new JobFinanceService(db).GetAsync(new Actor(owner.UserId, Role.Accounts, "Acc"), job.Id));
    }

    [Fact]
    public async Task A_personal_job_is_approved_at_its_estimate_like_the_invoice_bills_it()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var es = new EstimateService(db, Clock);
        var job = await new JobService(db, Clock).CreateAsync(owner, Request("WF-9", null, [JobCategory.Personal, JobCategory.Mechanical]));
        var main = await db.Estimates.FirstAsync(e => e.JobId == job.Id && e.Number == 0);
        await es.AddLineAsync(owner, main.Id, new LineInput(null, Section.Repair, "Door", PartBasis.None, 1, 8000m));
        await es.AddLineAsync(owner, main.Id, new LineInput(null, Section.Paint, "Door paint", PartBasis.None, 1, 12000m));
        await es.AddLineAsync(owner, main.Id, new LineInput(null, Section.Mechanical, "Brake service", PartBasis.None, 1, 4500m));

        var fin = await new JobFinanceService(db).GetAsync(owner, job.Id);
        Assert.Equal(24500m, fin.ApprovedTotal);
        Assert.Equal(24500m, fin.ApprovedCustomer);
        Assert.Equal(0m, fin.ApprovedInsurer);
        Assert.Equal(8000m, fin.DentingPersonal);
        Assert.Equal(12000m, fin.PaintingPersonal);
        Assert.Equal(4500m, fin.MechanicalApproved);
        Assert.Equal(0, fin.PendingLines);
    }

    [Fact]
    public async Task A_customer_bill_says_how_much_is_above_the_approved_amount()
    {
        await using var db = f.Db(f.B);
        var owner = await Owner(db);
        var ins = await new MasterService(db, Clock).AddInsurerAsync(owner, "WF Insurer F");
        var job = await new JobService(db, Clock).CreateAsync(owner, Request("WF-8", ins.Id, [JobCategory.Insurance]));
        var main = await db.Estimates.FirstAsync(e => e.JobId == job.Id && e.Number == 0);
        await Assess(db, owner, main.Id, (Section.Paint, "Roof paint", 10000m, AssessorCode.OwnersAccount, 10000m));
        var wo = new WorkOrderService(db, Clock);
        foreach (var s in await db.WorkSections.AsNoTracking().Where(x => x.JobId == job.Id).ToListAsync())
            await wo.UpdateSectionAsync(owner, s.Id, new UpdateSectionRequest(s.Version, SectionStatus.Done, "", null, []));
        var m = new MoneyService(db, Clock);
        var bill = await m.GetAsync(owner, await m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Customer, null)));
        Assert.Equal(5000m, bill.Total);
        Assert.Equal(5000m, bill.AboveApproved);
        var insurer = await m.GetAsync(owner, await m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Insurer, null)));
        Assert.Equal(0m, insurer.AboveApproved);
    }
}
