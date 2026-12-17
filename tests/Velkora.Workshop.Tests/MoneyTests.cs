using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Services;

namespace Velkora.Workshop.Tests;

public class MoneyTests(GaragesFixture f) : IClassFixture<GaragesFixture>
{
    private static readonly IClock Clock = new SystemClock();
    private static DateOnly Today => LocalTime.Today(Clock);

    /// <summary>Insurance job: bumper 38,000 and repair 9,000 approved, clips 4,000 on owner's account at 50%, fog lamp still DR.</summary>
    private static async Task<(Actor owner, long jobId, long estimateId, long fogId)> Job(WorkshopDb db, string plate, bool decideFog = false)
    {
        var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
        var owner = new Actor(u.Id, u.Role, u.DisplayName);
        var ins = await db.Insurers.FirstOrDefaultAsync() ?? await new MasterService(db, Clock).AddInsurerAsync(owner, "Insurer");
        var job = await new JobService(db, Clock).CreateAsync(owner, new CreateJobRequest(JobType.Insurance, null, "S. Gunasekara", "0770000000", "", "WP", plate,
            "Toyota", "Raize", BodyType.Suv, ins.Id, "A210A", "", Today, null, null, ""));
        var est = await db.Estimates.FirstAsync(e => e.JobId == job.Id);
        var es = new EstimateService(db, Clock);
        var bumper = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "F/Bumper", PartBasis.RC, 1, 45000));
        var repair = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Repair, "Bonnet", PartBasis.None, 1, 12000));
        var clips = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Misc, "Bumper clips", PartBasis.None, 1, 4000));
        var fog = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "Fog lamp LH", PartBasis.RC, 1, 9000));
        var h = new RevisionHeader(Today, "Mr. K. Fernando", "Black", "");
        var rev = await es.StartRevisionAsync(owner, est.Id, h);
        rev = await es.SaveRevisionAsync(owner, rev.Id, new SaveRevisionRequest(rev.Version, h,
            [new DecisionInput(bumper.Id, AssessorCode.Allowed, PartBasis.RC, 38000, null, null, null, null, ""),
             new DecisionInput(repair.Id, AssessorCode.Allowed, PartBasis.None, 9000, null, null, null, null, ""),
             new DecisionInput(clips.Id, AssessorCode.OwnersAccount, PartBasis.None, 4000, null, null, null, 50, ""),
             decideFog ? new DecisionInput(fog.Id, AssessorCode.UseSame, PartBasis.RC, null, null, null, null, null, "")
                       : new DecisionInput(fog.Id, AssessorCode.Allowed, PartBasis.RC, null, null, null, null, null, "")], [])); // waiting for its price
        await es.LockWithSheetAsync(db, owner, rev.Id, rev.Version);
        return (owner, job.Id, est.Id, fog.Id);
    }

    /// <summary>Opens one work order section and takes it through QC, so the job can be billed.</summary>
    private static async Task PassQc(WorkshopDb db, Actor owner, long jobId)
    {
        var wo = new WorkOrderService(db, Clock);
        await wo.SetSectionsAsync(owner, jobId, [WorkSection.Denting]);
        foreach (var status in new[] { SectionStatus.Done })
        {
            var s = await db.WorkSections.AsNoTracking().SingleAsync(x => x.JobId == jobId);
            await wo.UpdateSectionAsync(owner, s.Id, new UpdateSectionRequest(s.Version, status, "", null, []));
        }
    }

    private static Task<decimal> Bal(WorkshopDb db, int account) => db.JournalLines.Where(l => l.AccountCode == account).SumAsync(l => l.Debit - l.Credit);

    [Fact]
    public async Task Pending_lines_stop_every_invoice_even_the_owners()
    {
        await using var db = f.Db(f.A);
        var (owner, jobId, _, _) = await Job(db, "MO-1");
        var m = new MoneyService(db, Clock);
        var accounts = new Actor(owner.UserId, Role.Accounts, "Priyanka");
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.CreateInvoiceAsync(accounts, jobId, new CreateInvoiceRequest(InvoiceKind.Insurer, "")));
        // What the assessor allows decides the bill, so not even the owner can invoice past an undecided line.
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => m.CreateInvoiceAsync(owner, jobId, new CreateInvoiceRequest(InvoiceKind.Insurer, "Assessor agreed by phone, sheet to follow")));
        Assert.Equal("pending", ex.Field);
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.CreateInvoiceAsync(owner, jobId, new CreateInvoiceRequest(InvoiceKind.Customer, "Customer collecting today")));
        Assert.False(await db.Invoices.AnyAsync(i => i.JobId == jobId));
    }

    [Fact]
    public async Task Payments_cheques_deductions_and_credit_notes_keep_the_balance_right()
    {
        await using var db = f.Db(f.A);
        var (owner, jobId, _, _) = await Job(db, "MO-2", decideFog: true);
        var m = new MoneyService(db, Clock);
        var accounts = new Actor(owner.UserId, Role.Accounts, "Priyanka");
        var receivable = await Bal(db, Ledger.InsurerReceivable);
        // Accounts can't bill until the work has passed QC.
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.CreateInvoiceAsync(accounts, jobId, new CreateInvoiceRequest(InvoiceKind.Insurer, "")));
        Assert.False((await m.ReadinessAsync(accounts, jobId)).WorkPassedQc);
        await PassQc(db, owner, jobId);
        Assert.True((await m.ReadinessAsync(accounts, jobId)).WorkPassedQc);
        // The claim has parts: the insurer is invoiced only once the signed salvage report is in.
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.CreateInvoiceAsync(accounts, jobId, new CreateInvoiceRequest(InvoiceKind.Insurer, "")));
        await SignedSalvage(db, owner, jobId);
        var id = await m.CreateInvoiceAsync(accounts, jobId, new CreateInvoiceRequest(InvoiceKind.Insurer, ""));
        Assert.Equal(49000m, await Bal(db, Ledger.InsurerReceivable) - receivable);
        var inv = await m.GetAsync(owner, id);

        await Assert.ThrowsAsync<BusinessRuleException>(() => m.ReceiveAsync(accounts, id, new ReceiptInput(inv.Version, 49000.01m, Today, ReceiptMethod.Bank, "", null, null, null, null, null)));
        // Cheque for 45,500 dated tomorrow, the insurer kept 3,500 back.
        await m.ReceiveAsync(accounts, id, new ReceiptInput(inv.Version, 45500m, Today, ReceiptMethod.Cheque, "", "004418", "Bank of Ceylon", Today.AddDays(1), 3500m, "Paint allowed lower"));
        await Assert.ThrowsAsync<ConflictException>(() => m.ReceiveAsync(accounts, id, new ReceiptInput(inv.Version, 1, Today, ReceiptMethod.Cash, "", null, null, null, null, null)));
        inv = await m.GetAsync(owner, id);
        Assert.Equal(0m, inv.Balance);
        Assert.Equal("Paid", inv.Status);
        var cheque = inv.Receipts.Single();
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.ChequeAsync(accounts, cheque.Id, cheque.Version, ChequeState.Deposited)); // dated tomorrow
        await m.ChequeAsync(accounts, cheque.Id, cheque.Version, ChequeState.Bounced);
        inv = await m.GetAsync(owner, id);
        Assert.Equal(45500m, inv.Balance);

        var tech = new Actor(owner.UserId, Role.Technician, "t");
        await Assert.ThrowsAsync<ForbiddenException>(() => m.GetAsync(tech, id));
        await Assert.ThrowsAsync<ForbiddenException>(() => m.ListAsync(new Actor(owner.UserId, Role.StoreKeeper, "s"), null));
        await Assert.ThrowsAsync<ForbiddenException>(() => m.CreditNoteAsync(accounts, id, new CreditNoteInput(inv.Version, 500, "Rounding")));
        await m.CreditNoteAsync(owner, id, new CreditNoteInput(inv.Version, 500, "Agreed discount"));
        Assert.Equal(45000m, (await m.GetAsync(owner, id)).Balance);
        var outstanding = await new ReportsService(db, Clock).OutstandingAsync(owner);
        Assert.Equal(outstanding.Ages.Sum(a => a.Total), outstanding.OwedToUs);
    }

    [Fact]
    public async Task Advance_is_set_against_the_customer_bill()
    {
        await using var db = f.Db(f.B);
        var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
        var owner = new Actor(u.Id, u.Role, u.DisplayName);
        var job = await new JobService(db, Clock).CreateAsync(owner, new CreateJobRequest(JobType.Personal, null, "M. Silva", "0779988776", "", "WP", "MO-3",
            "Toyota", "Vitz", BodyType.Hatchback, null, "", "", null, null, null, ""));
        var est = await db.Estimates.FirstAsync(e => e.JobId == job.Id);
        await new EstimateService(db, Clock).AddLineAsync(owner, est.Id, new LineInput(null, Section.Repair, "Rear buffer", PartBasis.None, 1, 23000));
        var m = new MoneyService(db, Clock);
        await m.AdvanceAsync(owner, job.Id, new AdvanceInput(10000, Today, ReceiptMethod.Cash, "", null, null, null));
        await PassQc(db, owner, job.Id);
        var cb = await m.GetAsync(owner, await m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Customer, "")));
        Assert.Equal(23000m, cb.Total);
        Assert.Equal(13000m, cb.Balance);
        Assert.Equal(0m, await db.JournalLines.Where(l => l.AccountCode == Ledger.CustomerAdvances).SumAsync(l => l.Debit - l.Credit)
            - await db.Receipts.Where(r => r.IsAdvance && r.AppliedToInvoiceId == null).SumAsync(r => -r.Amount));
    }

    [Fact]
    public async Task Worker_is_paid_only_what_he_earned()
    {
        await using var db = f.Db(f.B);
        var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
        var owner = new Actor(u.Id, u.Role, u.DisplayName);
        var emp = await new WorkOrderService(db, Clock).SaveEmployeeAsync(owner, null, new EmployeeInput("Kasun MO4", Trade.Tinker, "", true));
        var job = await new JobService(db, Clock).CreateAsync(owner, new CreateJobRequest(JobType.Personal, null, "C", "0770000000", "", "WP", "MO-4",
            "Toyota", "Vitz", BodyType.Hatchback, null, "", "", null, null, null, ""));
        db.WorkerEarnings.Add(new WorkerEarning { EmployeeId = emp.Id, JobId = job.Id, Section = WorkSection.Denting, Amount = 21250, At = Clock.Now });
        await db.SaveChangesAsync();
        var m = new MoneyService(db, Clock);
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Worker, Today, null, "", emp.Id, 21250.01m, Ledger.Cash)));
        await m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Worker, Today, null, "", emp.Id, 20000, Ledger.Cash));
        Assert.Equal(1250m, (await m.WorkerBalancesAsync(default))[emp.Id]);
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Expense, Today, "Snacks", "Tea", null, 500, Ledger.Cash)));
        await m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Expense, Today, "Food and beverage", "Tea time", null, 1000, Ledger.Cash));
        var r = new ReportsService(db, Clock);
        var ex = await r.ExpensesAsync(owner, "today");
        Assert.Contains(ex.Entries, e => e.What == "TEA TIME" && e.Amount == 1000);
        Assert.NotNull(await r.CashFlowAsync(owner, "month"));
        Assert.NotNull(await r.ProfitAsync(owner, null));
        await Assert.ThrowsAsync<ForbiddenException>(() => r.ProfitAsync(new Actor(owner.UserId, Role.Accounts, "x"), null));

        // Worker pay for the month: earned from costing, paid from Expenses, and the two add up to the balance.
        var pay = await WorkerPay.MonthAsync(db, Clock, new Actor(owner.UserId, Role.WorkshopManager, "wm"), null);
        var row = pay.Rows.Single(x => x.EmployeeId == emp.Id);
        Assert.Equal((1, 21250m, 20000m, 1250m), (row.Jobs, row.Earned, row.Paid, row.Balance));
        Assert.Equal(pay.Rows.Sum(x => x.Paid), pay.Weeks.Sum(w => w.Amount));
        Assert.Equal(pay.Period.From, pay.Weeks[0].From);
        Assert.Equal(pay.Period.To, pay.Weeks[^1].To);
        await Assert.ThrowsAsync<ForbiddenException>(() => WorkerPay.MonthAsync(db, Clock, new Actor(owner.UserId, Role.Technician, "t"), null));
    }

    [Fact]
    public async Task Owner_money_and_banking_move_cash_without_counting_as_income_or_cost()
    {
        await using var db = f.Db(f.B);
        var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
        var owner = new Actor(u.Id, u.Role, u.DisplayName);
        var accounts = new Actor(u.Id, Role.Accounts, "a");
        var m = new MoneyService(db, Clock);
        var r = new ReportsService(db, Clock);
        var before = await r.CashFlowAsync(owner, "today");
        await Assert.ThrowsAsync<ForbiddenException>(() => m.CashMoveAsync(accounts, new CashMoveInput(CashMoveKind.OwnerIn, Today, 1000, "")));
        await m.CashMoveAsync(owner, new CashMoveInput(CashMoveKind.OwnerIn, Today, 50000, "Opening cash"));
        await m.CashMoveAsync(accounts, new CashMoveInput(CashMoveKind.CashToBank, Today, 30000, ""));
        var cash = await Bal(db, Ledger.Cash);
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.CashMoveAsync(accounts, new CashMoveInput(CashMoveKind.CashToBank, Today, Math.Max(0, cash) + 1, "")));
        var after = await r.CashFlowAsync(owner, "today");
        Assert.Equal(before.MoneyOut, after.MoneyOut);
        Assert.Equal(before.MoneyIn, after.MoneyIn);
        Assert.Equal(before.OwnerNet + 50000, after.OwnerNet);
        Assert.Equal(before.Closing + 50000, after.Closing);
        Assert.Equal(before.Bank + 30000, after.Bank);
    }

    [Fact]
    public async Task A_repaint_points_to_the_first_job_is_never_billed_and_the_service_advisor_sees_no_money()
    {
        await using var db = f.Db(f.B);
        var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
        var owner = new Actor(u.Id, u.Role, u.DisplayName);
        var jobs = new JobService(db, Clock);
        var first = await jobs.CreateAsync(owner, new CreateJobRequest(JobType.Personal, null, "R. Perera", "0771112222", "", "WP", "RP-1001",
            "Toyota", "Axio", BodyType.Sedan, null, "", "", null, null, null, ""));
        await Assert.ThrowsAsync<BusinessRuleException>(() => jobs.CreateAsync(owner, new CreateJobRequest(JobType.Repaint, null, "R", "1", "", "WP", "RP-1002",
            "T", "A", BodyType.Sedan, null, "", "", null, null, null, "")));
        await Assert.ThrowsAsync<BusinessRuleException>(() => jobs.CreateRepaintAsync(owner, first.Id, " ", ["bonnet"]));
        // Not before the first job's costing sheet is entered, and only with panels picked.
        await Assert.ThrowsAsync<BusinessRuleException>(() => jobs.CreateRepaintAsync(owner, first.Id, "Paint lifting", ["bonnet"]));
        db.CostingSheets.Add(new CostingSheet { JobId = first.Id, EnteredAt = Clock.Now, EnteredBy = owner.UserId });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<BusinessRuleException>(() => jobs.CreateRepaintAsync(owner, first.Id, "Paint lifting", []));
        await Assert.ThrowsAsync<BusinessRuleException>(() => jobs.CreateRepaintAsync(owner, first.Id, "Paint lifting", ["windscreen"]));
        var repaint = await jobs.CreateRepaintAsync(owner, first.Id, "Paint lifting on the bonnet edge", ["bonnet", "fender_l"]);
        Assert.Equal(first.JobNo + "/R1", repaint.JobNo);
        Assert.Equal(["bonnet", "fender_l"], await db.PanelMarks.Where(p => p.JobId == repaint.Id).OrderBy(p => p.Id).Select(p => p.PanelId).ToListAsync());
        var second = await jobs.CreateRepaintAsync(owner, first.Id, "Fender again", ["fender_l"]);
        Assert.Equal(first.JobNo + "/R2", second.JobNo);
        // Sub jobs show on the first job in the list, not as jobs of their own.
        var list = await jobs.ListAsync(owner, first.JobNo, null, 1, 50);
        Assert.Equal(2, list.Items.Single().Repaints);
        Assert.Equal((first.CustomerId, first.VehicleId), (repaint.CustomerId, repaint.VehicleId));
        await Assert.ThrowsAsync<BusinessRuleException>(() => jobs.CreateRepaintAsync(owner, repaint.Id, "again", ["bonnet"]));
        await Assert.ThrowsAsync<BusinessRuleException>(() => new MoneyService(db, Clock).CreateInvoiceAsync(owner, repaint.Id, new CreateInvoiceRequest(InvoiceKind.Customer, "")));
        var detail = await new JobQueries(db, Clock).GetAsync(owner, first.Id);
        Assert.Equal([repaint.JobNo, second.JobNo], detail.Repaints.Select(r => r.JobNo));

        var advisor = new Actor(u.Id, Role.ServiceAdvisor, "SA");
        Assert.True(Permissions.Has(Role.ServiceAdvisor, Permission.EstimatesEdit));
        await Assert.ThrowsAsync<ForbiddenException>(() => new MoneyService(db, Clock).ListAsync(advisor, null));
        await Assert.ThrowsAsync<ForbiddenException>(() => new CostingService(db, Clock).GetAsync(advisor, first.Id));
    }

    /// <summary>A salvage report for every allowed part of the job's claim, with a signed copy on file.</summary>
    internal static async Task SignedSalvage(WorkshopDb db, Actor owner, long jobId)
    {
        var sr = new SalvageReportService(db, Clock);
        var claim = (await sr.GetAsync(owner, jobId)).Claims.First();
        var rep = await sr.MakeAsync(owner, jobId, new MakeSalvageReport(claim.ClaimEstimateId, claim.Parts.Select(p => p.LineId).ToList(), null, null));
        var doc = new JobDocument { JobId = jobId, DocumentTypeId = DocumentTypes.SignedSalvageReport, FileName = "salvage.pdf", ContentType = "application/pdf",
            StorageKey = $"t/{Guid.NewGuid():N}", Sha256 = new string('0', 64), UploadedBy = owner.UserId, UploadedAt = Clock.Now };
        db.JobDocuments.Add(doc);
        await db.SaveChangesAsync();
        await sr.SignAsync(owner, rep.Id, new SignSalvageReport(doc.Id));
    }
}
