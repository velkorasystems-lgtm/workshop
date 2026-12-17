using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Services;

namespace Velkora.Workshop.Tests;

/// <summary>Changes asked for after the garage tried the system (1.2.0).</summary>
public class GarageVisitTests(GaragesFixture f) : IClassFixture<GaragesFixture>
{
    private static readonly IClock Clock = new SystemClock();
    private static DateOnly Today => LocalTime.Today(Clock);

    private static async Task<Actor> Owner(WorkshopDb db)
    {
        var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
        return new Actor(u.Id, u.Role, u.DisplayName);
    }

    private static CreateJobRequest Request(string plate, long? insurerId) =>
        new(insurerId is null ? JobType.Personal : JobType.Insurance, null, "R. Perera", "0719876543", "", "WP", plate, "Toyota", "Vitz", BodyType.Hatchback,
            insurerId, insurerId is null ? "" : "GV-" + plate, "", insurerId is null ? null : Today, null, null, "");

    [Fact]
    public async Task Job_numbers_carry_on_from_the_garage_running_number_on_one_counter()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var ms = new MasterService(db, Clock);
        var p = await ms.ProfileAsync();
        await ms.SaveProfileAsync(owner, new ProfileInput(p.Name, p.Address, p.Phones, p.Email, p.RegistrationNo, p.DefaultCustomerPercent, JobNoPrefix: "gal", NextJobNo: 1250));
        var ins = await ms.AddInsurerAsync(owner, "GV Insurer numbers");
        var jobs = new JobService(db, Clock);
        var a = await jobs.CreateAsync(owner, Request("GV-N1", ins.Id));
        var b = await jobs.CreateAsync(owner, Request("GV-N2", null));
        Assert.Equal("GAL/INS/1250", a.JobNo);
        Assert.Equal("GAL/PER/1251", b.JobNo);
        // The next number can't go back over a number already used.
        await Assert.ThrowsAsync<BusinessRuleException>(() => ms.SaveProfileAsync(owner, new ProfileInput(p.Name, p.Address, p.Phones, p.Email, p.RegistrationNo, p.DefaultCustomerPercent, NextJobNo: 1251)));
        Assert.Equal(1252, await ms.NextJobNoAsync());
    }

    [Fact]
    public async Task Only_the_owner_deletes_a_job_and_not_one_with_money_on_it()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var jobs = new JobService(db, Clock);
        var job = await jobs.CreateAsync(owner, Request("GV-D1", null));
        var desk = new Actor(owner.UserId, Role.FrontDesk, "Desk");
        await Assert.ThrowsAsync<ForbiddenException>(() => jobs.DeleteAsync(desk, job.Id, "Opened twice"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => jobs.DeleteAsync(owner, job.Id, ""));
        var admin = new Actor(owner.UserId, Role.Admin, "Admin");
        await jobs.DeleteAsync(admin, job.Id, "Opened twice");
        Assert.False(await db.Jobs.AnyAsync(j => j.Id == job.Id));
        Assert.True(await db.Jobs.IgnoreQueryFilters().AnyAsync(j => j.Id == job.Id && j.DeletedAt != null));
        Assert.DoesNotContain((await jobs.ListAsync(owner, "GV-D1", null, 1, 25)).Items, x => x.Id == job.Id);

        var paid = await jobs.CreateAsync(owner, Request("GV-D2", null));
        await new MoneyService(db, Clock).PayOutAsync(owner, new ExpenseInput(ExpenseKind.Expense, Today, "Outside services", "Towing", null, 3000m, Ledger.Cash, paid.Id, JobCharge.CostOnly));
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => jobs.DeleteAsync(owner, paid.Id, "Mistake"));
        Assert.Contains("money is booked", ex.Message);
    }

    [Fact]
    public async Task A_DR_part_the_assessor_does_not_replace_is_refitted()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var ins = await new MasterService(db, Clock).AddInsurerAsync(owner, "GV Insurer US");
        var job = await new JobService(db, Clock).CreateAsync(owner, Request("GV-US1", ins.Id));
        var es = new EstimateService(db, Clock);
        var est = await db.Estimates.FirstAsync(e => e.JobId == job.Id && e.Number == 0);
        var bumper = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "Front bumper", PartBasis.RC, 1, 40000m));
        var lamp = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "Head lamp LH", PartBasis.RC, 1, 30000m));
        var h = new RevisionHeader(Today, "", "", "");
        var rev = await es.StartRevisionAsync(owner, est.Id, h);
        rev = await es.SaveRevisionAsync(owner, rev.Id, new SaveRevisionRequest(rev.Version, h, [
            new DecisionInput(bumper.Id, AssessorCode.DismantleReport, PartBasis.RC, null, null, null, null, null, ""),
            new DecisionInput(lamp.Id, AssessorCode.DismantleReport, PartBasis.RC, null, null, null, null, null, ""),
        ], []));
        await es.LockWithSheetAsync(db, owner, rev.Id, rev.Version);
        var dr = await db.Estimates.Include(e => e.Lines).SingleAsync(e => e.JobId == job.Id && e.IsDr);
        var w = new WorkOrderService(db, Clock);
        await w.SetSectionsAsync(owner, job.Id, [WorkSection.Denting, WorkSection.SpareParts]);
        var sp = (await w.GetAsync(owner, job.Id)).Sections.Single(s => s.Section == WorkSection.SpareParts);
        Assert.All(sp.Tasks, t => Assert.Equal(("DR", true), (t.Report, t.Waiting)));

        // After dismantling: the bumper can be used again, the lamp is replaced.
        rev = await es.StartRevisionAsync(owner, dr.Id, h);
        rev = await es.SaveRevisionAsync(owner, rev.Id, new SaveRevisionRequest(rev.Version, h, [
            new DecisionInput(dr.Lines.Single(l => l.Description == "FRONT BUMPER").Id, AssessorCode.UseSame, PartBasis.RC, null, null, null, null, null, ""),
            new DecisionInput(dr.Lines.Single(l => l.Description == "HEAD LAMP LH").Id, AssessorCode.Allowed, PartBasis.RC, 28000m, null, null, null, null, ""),
        ], []));
        await es.LockWithSheetAsync(db, owner, rev.Id, rev.Version);
        var wo = await w.GetAsync(owner, job.Id);
        sp = wo.Sections.Single(s => s.Section == WorkSection.SpareParts);
        Assert.Equal(["HEAD LAMP LH", "Refit FRONT BUMPER, use same"], sp.Tasks.Select(t => t.Text));
        Assert.All(sp.Tasks, t => Assert.Equal(("", false), (t.Report, t.Waiting)));
        Assert.Contains(wo.Sections.Single(s => s.Section == WorkSection.Denting).Tasks, t => t.Text == "Refit FRONT BUMPER, use same");
        // Every DR part is decided, so nothing holds the invoice back for DR any more.
        Assert.Equal(0, (await new MoneyService(db, Clock).ReadinessAsync(owner, job.Id)).DrPending);
    }

    [Fact]
    public async Task A_visit_needs_its_signed_sheet_and_a_DR_line_is_shown_apart_on_the_invoice()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var ins = await new MasterService(db, Clock).AddInsurerAsync(owner, "GV Insurer DR");
        var job = await new JobService(db, Clock).CreateAsync(owner, Request("GV-R1", ins.Id));
        var es = new EstimateService(db, Clock);
        var est = await db.Estimates.FirstAsync(e => e.JobId == job.Id && e.Number == 0);
        var mount = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "Radiator support", PartBasis.RC, 1, 30000m));
        var repair = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Repair, "Bonnet", PartBasis.MR, 1, 8000m));
        Assert.Equal(PartBasis.MR, (await db.EstimateLines.FirstAsync(l => l.Id == repair.Id)).Basis);
        var h = new RevisionHeader(Today, "", "", "");
        var rev = await es.StartRevisionAsync(owner, est.Id, h);
        rev = await es.SaveRevisionAsync(owner, rev.Id, new SaveRevisionRequest(rev.Version, h, [
            new DecisionInput(mount.Id, AssessorCode.DismantleReport, PartBasis.RC, null, null, null, null, null, ""),
            new DecisionInput(repair.Id, AssessorCode.Allowed, PartBasis.MR, 7000m, null, null, null, null, ""),
        ], []));
        // No assessor name is needed, but the signed sheet is.
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => es.LockRevisionAsync(owner, rev.Id, rev.Version));
        Assert.Equal("sheet", ex.Field);
        await es.LockWithSheetAsync(db, owner, rev.Id, rev.Version);

        // The DR part went to the claim's DR supplementary. It is on the work order to dismantle, and no invoice can be made.
        var dr = await db.Estimates.Include(e => e.Lines).SingleAsync(e => e.JobId == job.Id && e.IsDr);
        Assert.Equal("DR", dr.Label);
        var drMount = dr.Lines.Single();
        Assert.Equal(("RADIATOR SUPPORT", "DR", mount.Id), (drMount.Description, drMount.Report, drMount.SourceLineId));
        var mainView = await es.GetAsync(owner, est.Id);
        Assert.Equal(8000m, mainView.Summary.EstimateTotal);
        Assert.Equal(0, mainView.Summary.PendingLines);
        var woSvc = new WorkOrderService(db, Clock);
        var before = await woSvc.GetAsync(owner, job.Id);
        Assert.Equal("DR", before.Sections.Single(s => s.Section == WorkSection.SpareParts).Tasks.Single().Report);
        Assert.Equal(["RADIATOR SUPPORT"], before.Sections.Single(s => s.Section == WorkSection.SpareParts).DrItems);
        var m = new MoneyService(db, Clock);
        var block = await Assert.ThrowsAsync<BusinessRuleException>(() => m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Insurer, "Owner says go", est.Id)));
        Assert.Equal("dr", block.Field);
        Assert.Equal(1, (await m.ReadinessAsync(owner, job.Id)).DrPending);
        await Assert.ThrowsAsync<BusinessRuleException>(() => es.AddLineAsync(owner, dr.Id, new LineInput(null, Section.Parts, "Something else", PartBasis.RC, 1, 1m)));
        await Assert.ThrowsAsync<BusinessRuleException>(() => es.DeleteLineAsync(owner, drMount.Id));

        // After dismantling, the assessor decides it on the DR supplementary and allows it.
        rev = await es.StartRevisionAsync(owner, dr.Id, h);
        rev = await es.SaveRevisionAsync(owner, rev.Id, new SaveRevisionRequest(rev.Version, h, [
            new DecisionInput(drMount.Id, AssessorCode.Allowed, PartBasis.RC, 26000m, null, null, null, null, ""),
        ], []));
        await es.LockWithSheetAsync(db, owner, rev.Id, rev.Version);
        var list = await new JobQueries(db, Clock).DrPartsAsync(owner, job.Id);
        Assert.Equal(("Main, line 1", "Allowed", 26000m, true), (list.Single().From, list.Single().Status, list.Single().Allowed, list.Single().Decided));

        var wo = await woSvc.GetAsync(owner, job.Id);
        var sp = wo.Sections.Single(s => s.Section == WorkSection.SpareParts);
        // Decided, so it is ordinary fitting work now: no DR mark and nothing waiting.
        Assert.Equal(("", false), (sp.Tasks.Single().Report, sp.Tasks.Single().Waiting));
        Assert.Empty(sp.DrItems);

        var invId = await m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Insurer, "Billing for the test", est.Id));
        var inv = await m.GetAsync(owner, invId);
        Assert.Equal("DR", inv.Lines.Single(l => l.Description == "RADIATOR SUPPORT").Report);
        Assert.Equal(26000m, inv.Lines.Single(l => l.Description == "RADIATOR SUPPORT").Amount);
        Assert.Equal("", inv.Lines.Single(l => l.Description == "BONNET").Report);
        Assert.Equal("BONNET", inv.Lines[0].Description);
        Assert.Equal(33000m, inv.Total);
    }

    [Fact]
    public async Task Paint_lines_mark_the_diagram_and_open_the_work_order_at_once()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var ins = await new MasterService(db, Clock).AddInsurerAsync(owner, "GV Insurer paint");
        var job = await new JobService(db, Clock).CreateAsync(owner, Request("GV-P1", ins.Id));
        var es = new EstimateService(db, Clock);
        var est = await db.Estimates.FirstAsync(e => e.JobId == job.Id && e.Number == 0);
        await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "Front door RH", PartBasis.RC, 1, 50000m));
        await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Paint, "Front door RH", PartBasis.None, 1, 9000m, "fdoor_r", PanelWork.Paint));
        await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Paint, "Spoiler touch up", PartBasis.None, 1, 3000m, "spoiler", PanelWork.TouchUp));
        await Assert.ThrowsAsync<BusinessRuleException>(() => es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Paint, "Wing", PartBasis.None, 1, 1m, "wing")));
        var marks = await db.PanelMarks.Where(p => p.JobId == job.Id).ToDictionaryAsync(p => p.PanelId, p => p.Work);
        Assert.Equal(PanelWork.Paint, marks["fdoor_r"]);
        Assert.Equal(PanelWork.TouchUp, marks["spoiler"]);
        Assert.Equal([WorkSection.Painting, WorkSection.SpareParts], await db.WorkSections.Where(s => s.JobId == job.Id).OrderBy(s => s.Section).Select(s => s.Section).ToListAsync());

        await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Paint, "Full paint", PartBasis.None, 1, 120000m, "full"));
        marks = await db.PanelMarks.Where(p => p.JobId == job.Id).ToDictionaryAsync(p => p.PanelId, p => p.Work);
        Assert.Equal(PanelWork.Paint, marks["roof"]);
        Assert.Equal(PanelWork.Paint, marks["spoiler"]);
        Assert.False(marks.ContainsKey("windscreen"));
    }

    [Fact]
    public async Task The_manager_names_the_people_and_their_shares_without_amounts()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var job = await new JobService(db, Clock).CreateAsync(owner, Request("GV-L1", null));
        var w = new WorkOrderService(db, Clock);
        var a = await w.SaveEmployeeAsync(owner, null, new EmployeeInput("GV Tinker", Trade.Tinker, "", true));
        var b = await w.SaveEmployeeAsync(owner, null, new EmployeeInput("GV Helper", Trade.Helper, "", true));
        await w.SetSectionsAsync(owner, job.Id, [WorkSection.Denting]);
        var s = (await w.GetAsync(owner, job.Id)).Sections.Single();
        await Assert.ThrowsAsync<BusinessRuleException>(() => w.UpdateSectionAsync(owner, s.Id, new UpdateSectionRequest(s.Version, SectionStatus.InProgress, "", null,
            [new(a.Id, Amount: 9000m), new(b.Id, Amount: 3500m)])));
        await w.UpdateSectionAsync(owner, s.Id, new UpdateSectionRequest(s.Version, SectionStatus.InProgress, "", null, [new(a.Id), new(b.Id)]));
        var v = (await w.GetAsync(owner, job.Id)).Sections.Single();
        Assert.Null(v.JobAmount);
        Assert.All(v.Assignments, x => Assert.Null(x.Amount));
        Assert.Equal(100m, v.Assignments.Sum(x => x.SharePercent));
    }

    [Fact]
    public async Task Petty_cash_is_spent_from_the_float_and_topped_up_from_cash_in_hand()
    {
        await using var db = f.Db(f.B);
        var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
        var owner = new Actor(u.Id, u.Role, u.DisplayName);
        var ms = new MasterService(db, Clock);
        var p = await ms.ProfileAsync();
        await ms.SaveProfileAsync(owner, new ProfileInput(p.Name, p.Address, p.Phones, p.Email, p.RegistrationNo, p.DefaultCustomerPercent, PettyCashFloat: 10000m));
        var m = new MoneyService(db, Clock);
        await m.CashMoveAsync(owner, new CashMoveInput(CashMoveKind.OwnerIn, Today, 50000m, "Opening"));
        await m.CashMoveAsync(owner, new CashMoveInput(CashMoveKind.CashToPetty, Today, 10000m, null));
        await m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Expense, Today, "Food and beverage", "Tea for staff", null, 2500m, Ledger.PettyCash));
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Expense, Today, "Food and beverage", "Too much", null, 8000m, Ledger.PettyCash)));
        var day = await m.PettyCashAsync(owner, Today);
        Assert.Equal(10000m, day.Float);
        Assert.Equal(7500m, day.Closing);
        Assert.Equal(2500m, day.TopUpNeeded);
        Assert.Equal(10000m, day.ToppedUp);
        Assert.Equal(2500m, day.Spent);
    }

    [Fact]
    public async Task A_DR_part_is_quoted_and_bought_only_after_the_assessor_decides_it_and_the_quotation_has_the_dealers_number()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var master = new MasterService(db, Clock);
        var ins = await master.AddInsurerAsync(owner, "GV Insurer DR buy");
        var job = await new JobService(db, Clock).CreateAsync(owner, Request("GV-D1", ins.Id));
        var es = new EstimateService(db, Clock);
        var est = await db.Estimates.FirstAsync(e => e.JobId == job.Id && e.Number == 0);
        var hinge = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "Dicky door hinges", PartBasis.RC, 2, 12000m));
        var lamp = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "Tail lamp RH", PartBasis.RC, 1, 22000m));
        var h = new RevisionHeader(Today, "", "", "");
        var rev = await es.StartRevisionAsync(owner, est.Id, h);
        rev = await es.SaveRevisionAsync(owner, rev.Id, new SaveRevisionRequest(rev.Version, h, [
            new DecisionInput(hinge.Id, AssessorCode.DismantleReport, PartBasis.RC, null, null, null, null, null, ""),
            new DecisionInput(lamp.Id, AssessorCode.Allowed, PartBasis.RC, 20000m, null, null, null, null, ""),
        ], []));
        await es.LockWithSheetAsync(db, owner, rev.Id, rev.Version);
        var dr = await db.Estimates.Include(e => e.Lines).SingleAsync(e => e.JobId == job.Id && e.IsDr);
        var drHinge = dr.Lines.Single();

        var pur = new PurchasingService(db, Clock);
        var d = await pur.GetAsync(owner, job.Id);
        // The moved line is gone from buying; the DR supplementary's copy waits for the assessor.
        Assert.DoesNotContain(d.Parts, p => p.LineId == hinge.Id);
        Assert.Equal(PartStage.WaitingDr, d.Parts.Single(p => p.LineId == drHinge.Id).Stage);
        // The lamp was priced at the visit, so no quotation was made and the step says so instead of showing done.
        var q = d.Steps.Single(s => s.Name == "Quotation to assessor");
        Assert.Equal(("skipped", "None made"), (q.State, q.Label));
        Assert.Equal("done", d.Steps.Single(s => s.Name == "Assessor allows prices").State);

        var shop = (await pur.SaveSupplierAsync(owner, null, new SupplierInput("GV DR shop", "", "", 30, true))).Id;
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => pur.SavePurchasesAsync(owner, job.Id,
            new SavePurchasesRequest(Today, [new PurchaseInput(drHinge.Id, "", shop, "DR-1", PaymentTerms.Credit, 9000m)])));
        Assert.Contains("DR", ex.Message);

        // After dismantling he marks it to buy, with no price yet: it now goes on the parts quotation like any part.
        rev = await es.StartRevisionAsync(owner, dr.Id, h);
        rev = await es.SaveRevisionAsync(owner, rev.Id, new SaveRevisionRequest(rev.Version, h, [
            new DecisionInput(drHinge.Id, AssessorCode.Allowed, PartBasis.RC, null, null, null, null, null, ""),
        ], []));
        await es.LockWithSheetAsync(db, owner, rev.Id, rev.Version);
        d = await pur.GetAsync(owner, job.Id);
        Assert.Equal(PartStage.ToQuote, d.Parts.Single(p => p.LineId == drHinge.Id).Stage);

        // The quotation goes out in the dealer's name with the dealer's own running number, continuing from his book.
        var gp = await master.ProfileAsync();
        await master.SaveProfileAsync(owner, new ProfileInput(gp.Name, gp.Address, gp.Phones, gp.Email, gp.RegistrationNo, gp.DefaultCustomerPercent, QuoteName: "Auto Zone Lanka", QuotePhone: "076 666 3050", NextQuoteNo: 7019));
        Assert.Equal(7019, await master.NextQuoteNoAsync());
        d = await pur.SendQuotationAsync(owner, job.Id, new SendQuotationRequest(Today, "", [new QuotationLineInput(drHinge.Id, 13000m, "")]));
        Assert.Equal(7019, d.Quotations.Single().QuoteNo);
        Assert.Equal(2m, d.Quotations.Single().Lines.Single().Quantity);
        Assert.Equal(7020, await master.NextQuoteNoAsync());
        await Assert.ThrowsAsync<BusinessRuleException>(() => master.SaveProfileAsync(owner, new ProfileInput(gp.Name, gp.Address, gp.Phones, gp.Email, gp.RegistrationNo, gp.DefaultCustomerPercent, NextQuoteNo: 7019)));
        Assert.Equal("Auto Zone Lanka", (await master.ProfileAsync()).QuoteName);

        // His price comes back; now it can be bought, still marked DR.
        rev = await es.StartRevisionAsync(owner, dr.Id, h);
        rev = await es.SaveRevisionAsync(owner, rev.Id, new SaveRevisionRequest(rev.Version, h, [
            new DecisionInput(drHinge.Id, AssessorCode.Allowed, PartBasis.RC, 10000m, null, null, null, null, ""),
        ], []));
        await es.LockWithSheetAsync(db, owner, rev.Id, rev.Version);
        d = await pur.GetAsync(owner, job.Id);
        var row = d.Parts.Single(p => p.LineId == drHinge.Id);
        Assert.Equal((PartStage.Allowed, "DR"), (row.Stage, row.Report));
        await pur.SavePurchasesAsync(owner, job.Id, new SavePurchasesRequest(Today, [new PurchaseInput(drHinge.Id, "", shop, "DR-1", PaymentTerms.Credit, 9000m)]));
        Assert.True((await new JobQueries(db, Clock).DrPartsAsync(owner, job.Id)).Single().Bought);
    }
}
