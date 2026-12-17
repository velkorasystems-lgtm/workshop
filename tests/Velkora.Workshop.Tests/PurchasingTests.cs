using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Services;

namespace Velkora.Workshop.Tests;

public class PurchasingTests(GaragesFixture f) : IClassFixture<GaragesFixture>
{
    private static readonly IClock Clock = new SystemClock();

    /// <summary>A job with two approved parts (bumper 38,000 and head lamp 52,000) and one waiting for the assessor.</summary>
    private static async Task<(Actor owner, long jobId, long bumper, long lamp, long fog)> Job(WorkshopDb db, string plate)
    {
        var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
        var owner = new Actor(u.Id, u.Role, u.DisplayName);
        var ins = await db.Insurers.FirstOrDefaultAsync() ?? await new MasterService(db, Clock).AddInsurerAsync(owner, "Insurer");
        var job = await new JobService(db, Clock).CreateAsync(owner, new CreateJobRequest(JobType.Insurance, null, "C", "0770000000", "", "WP", plate,
            "Toyota", "Raize", BodyType.Suv, ins.Id, "", "", LocalTime.Today(Clock), null, null, ""));
        var est = await db.Estimates.FirstAsync(e => e.JobId == job.Id);
        var es = new EstimateService(db, Clock);
        var bumper = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "F/Bumper", PartBasis.RC, 1, 45000));
        var lamp = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "Head lamp LH", PartBasis.RC, 1, 60000));
        var fog = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "Fog lamp LH", PartBasis.RC, 1, 9000));
        var h = new RevisionHeader(LocalTime.Today(Clock), "Mr. K. Fernando", "Black", "");
        var rev = await es.StartRevisionAsync(owner, est.Id, h);
        rev = await es.SaveRevisionAsync(owner, rev.Id, new SaveRevisionRequest(rev.Version, h,
            [new DecisionInput(bumper.Id, AssessorCode.Allowed, PartBasis.RC, 38000, null, null, null, null, ""),
             new DecisionInput(lamp.Id, AssessorCode.Allowed, PartBasis.RC, 52000, null, null, null, null, ""),
             new DecisionInput(fog.Id, AssessorCode.DismantleReport, PartBasis.RC, null, null, null, null, null, "")], []));
        await es.LockWithSheetAsync(db, owner, rev.Id, rev.Version);
        return (owner, job.Id, bumper.Id, lamp.Id, fog.Id);
    }

    private static async Task<long> Shop(WorkshopDb db, Actor owner, string name) =>
        (await db.Suppliers.FirstOrDefaultAsync(s => s.Name == name))?.Id
        ?? (await new PurchasingService(db, Clock).SaveSupplierAsync(owner, null, new SupplierInput(name, "", "", 30, true))).Id;

    private static async Task<decimal> Balance(WorkshopDb db, int account) =>
        await db.JournalLines.Where(l => l.AccountCode == account).SumAsync(l => l.Debit - l.Credit);

    [Fact]
    public async Task Same_bill_on_another_job_is_refused_and_target_and_margin_are_worked_out()
    {
        await using var db = f.Db(f.A);
        var (owner, job1, bumper1, lamp1, _) = await Job(db, "PU-1");
        var (_, job2, bumper2, _, _) = await Job(db, "PU-2");
        var shop = await Shop(db, owner, "Fernando Auto");
        var p = new PurchasingService(db, Clock);

        var view = await p.GetAsync(owner, job1);
        Assert.Equal(30400m, view.Parts.First(x => x.LineId == bumper1).Target); // 20% below 38,000

        await p.SavePurchasesAsync(owner, job1, new SavePurchasesRequest(null,
            [new(bumper1, "Auto Zone Lanka", shop, "FA-2291", PaymentTerms.Credit, 29500), new(lamp1, "", shop, "fa 2291", PaymentTerms.Credit, 41000)]));
        view = await p.GetAsync(owner, job1);
        var bill = Assert.Single(view.Bills);
        Assert.Equal(70500m, bill.Total);
        Assert.Equal(22.4m, view.Parts.First(x => x.LineId == bumper1).MarginPercent);

        var e = await Assert.ThrowsAsync<BusinessRuleException>(() => p.SavePurchasesAsync(owner, job2, new SavePurchasesRequest(null,
            [new(bumper2, "", shop, "FA2291", PaymentTerms.Credit, 29000)])));
        Assert.Contains("already recorded on job", e.Message);
    }

    [Fact]
    public async Task Above_the_approved_price_needs_the_owner()
    {
        await using var db = f.Db(f.A);
        var (owner, job, bumper, _, fog) = await Job(db, "PU-3");
        var shop = await Shop(db, owner, "JKS Nippon");
        var p = new PurchasingService(db, Clock);
        var buyer = new Actor(owner.UserId, Role.Purchasing, "Tharaka");
        await Assert.ThrowsAsync<BusinessRuleException>(() => p.SavePurchasesAsync(buyer, job, new SavePurchasesRequest(null,
            [new(bumper, "", shop, "J-100", PaymentTerms.Cash, 38800)])));
        // A DR part waits for the assessor's next visit and can't be bought yet.
        await Assert.ThrowsAsync<BusinessRuleException>(() => p.SavePurchasesAsync(buyer, job, new SavePurchasesRequest(null, [new(fog, "", shop, "J-101", PaymentTerms.Cash, 5400)])));
        db.ChangeTracker.Clear(); // a new request starts with a fresh context
        await p.SavePurchasesAsync(owner, job, new SavePurchasesRequest(null, [new(bumper, "", shop, "J-100", PaymentTerms.Cash, 38800)]));
        var bills = (await p.GetAsync(owner, job)).Bills;
        Assert.All(bills, b => Assert.Equal(0m, b.Balance)); // cash bills are paid when entered
    }

    [Fact]
    public async Task Bills_are_paid_once_up_to_the_balance_and_the_ledger_balances()
    {
        await using var db = f.Db(f.B);
        var (owner, job, bumper, lamp, _) = await Job(db, "PU-4");
        var shop = await Shop(db, owner, "Auto Zone Lanka");
        var p = new PurchasingService(db, Clock);
        var stockBefore = await Balance(db, Ledger.Stock);
        var payableBefore = await Balance(db, Ledger.SupplierPayable);
        await p.SavePurchasesAsync(owner, job, new SavePurchasesRequest(null,
            [new(bumper, "", shop, "AZ-7781", PaymentTerms.Credit, 30000), new(lamp, "", shop, "AZ-7781", PaymentTerms.Credit, 40000)]));
        var bill = (await p.GetAsync(owner, job)).Bills.Single();
        Assert.Equal(70000m, await Balance(db, Ledger.Stock) - stockBefore);
        Assert.Equal(-70000m, await Balance(db, Ledger.SupplierPayable) - payableBefore);

        await Assert.ThrowsAsync<BusinessRuleException>(() => p.PayAsync(owner, bill.Id, new PayBillRequest(bill.Version, 70000.01m, LocalTime.Today(Clock), PayMethod.Bank, "")));
        await p.PayAsync(owner, bill.Id, new PayBillRequest(bill.Version, 50000m, LocalTime.Today(Clock), PayMethod.Bank, "CHQ 1001"));
        // A second click with the old version is refused instead of paying twice.
        await Assert.ThrowsAsync<ConflictException>(() => p.PayAsync(owner, bill.Id, new PayBillRequest(bill.Version, 20000m, LocalTime.Today(Clock), PayMethod.Bank, "")));
        bill = (await p.GetAsync(owner, job)).Bills.Single();
        Assert.Equal(20000m, bill.Balance);
        await p.PayAsync(owner, bill.Id, new PayBillRequest(bill.Version, 20000m, LocalTime.Today(Clock), PayMethod.Cash, ""));
        Assert.Equal(payableBefore, await Balance(db, Ledger.SupplierPayable));

        // Every entry balances, and the database refuses an entry that doesn't.
        var unbalanced = await db.Journal.Select(e => e.Lines.Sum(l => l.Debit) - e.Lines.Sum(l => l.Credit)).Where(x => x != 0).CountAsync();
        Assert.Equal(0, unbalanced);
        Assert.Throws<InvalidOperationException>(() => Ledger.Post(db, Clock, owner, LocalTime.Today(Clock), "x", "test", 1, null, Ledger.Dr(Ledger.Cash, 10), Ledger.Cr(Ledger.Bank, 9)));
        db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task Cancelled_bill_is_reversed_and_its_parts_can_be_bought_again()
    {
        await using var db = f.Db(f.B);
        var (owner, job, bumper, _, _) = await Job(db, "PU-5");
        var shop = await Shop(db, owner, "Lanka Parts Center");
        var p = new PurchasingService(db, Clock);
        var stockBefore = await Balance(db, Ledger.Stock);
        await p.SavePurchasesAsync(owner, job, new SavePurchasesRequest(null, [new(bumper, "", shop, "LP-1", PaymentTerms.Credit, 30000)]));
        var bill = (await p.GetAsync(owner, job)).Bills.Single();
        await Assert.ThrowsAsync<ForbiddenException>(() => p.CancelBillAsync(new Actor(owner.UserId, Role.Purchasing, "x"), bill.Id, "wrong shop"));
        await p.CancelBillAsync(owner, bill.Id, "Wrong shop");
        Assert.Equal(stockBefore, await Balance(db, Ledger.Stock));
        Assert.Null((await p.GetAsync(owner, job)).Parts.First(x => x.LineId == bumper).Bought);
        // The same number can be used again once the mistaken bill is cancelled.
        await p.SavePurchasesAsync(owner, job, new SavePurchasesRequest(null, [new(bumper, "", shop, "LP-1", PaymentTerms.Credit, 29000)]));
        Assert.Equal(29000m, (await p.GetAsync(owner, job)).Parts.First(x => x.LineId == bumper).Bought!.Cost);
    }
}
