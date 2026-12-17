using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Services;

namespace Velkora.Workshop.Tests;

/// <summary>
/// Parts after the assessor's first visit: he marks the parts to buy, the garage sends its quotation, he allows a price
/// for each part and names the shop, and the garage buys at that price or below.
/// </summary>
public class PartsQuotationTests(GaragesFixture f) : IClassFixture<GaragesFixture>
{
    private static readonly IClock Clock = new SystemClock();
    private static DateOnly Today => LocalTime.Today(Clock);

    private static async Task<Actor> Owner(WorkshopDb db)
    {
        var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
        return new Actor(u.Id, u.Role, u.DisplayName);
    }

    /// <summary>An insurance job with two parts and one repair line, assessed once: the parts marked to buy with no price.</summary>
    private static async Task<(long JobId, long EstimateId, long Door, long Lamp, long Repair)> Marked(WorkshopDb db, Actor owner, string plate)
    {
        var ins = await new MasterService(db, Clock).AddInsurerAsync(owner, "PQ Insurer " + plate);
        var job = await new JobService(db, Clock).CreateAsync(owner, new CreateJobRequest(JobType.Insurance, null, "N. Silva", "0712223334", "", "WP", plate,
            "Toyota", "Axio", BodyType.Sedan, ins.Id, "C-" + plate, "", Today, null, null, ""));
        var es = new EstimateService(db, Clock);
        var est = await db.Estimates.FirstAsync(e => e.JobId == job.Id && e.Number == 0);
        var door = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "Front door RH", PartBasis.RC, 1, 0m));
        var lamp = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "Head lamp RH", PartBasis.RC, 1, 0m));
        var rep = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Repair, "Fender RH", PartBasis.None, 1, 6000m));
        var h = new RevisionHeader(Today, "Mr. Assessor", "Red", "");
        var rev = await es.StartRevisionAsync(owner, est.Id, h);
        rev = await es.SaveRevisionAsync(owner, rev.Id, new SaveRevisionRequest(rev.Version, h, [
            new DecisionInput(door.Id, AssessorCode.Allowed, PartBasis.RC, null, null, null, null, null, ""),
            new DecisionInput(lamp.Id, AssessorCode.Allowed, PartBasis.RC, null, null, null, null, null, ""),
            new DecisionInput(rep.Id, AssessorCode.Allowed, PartBasis.None, 5000m, null, null, null, null, ""),
        ], []));
        await es.LockWithSheetAsync(db, owner, rev.Id, rev.Version);
        return (job.Id, est.Id, door.Id, lamp.Id, rep.Id);
    }

    [Fact]
    public async Task Quotation_then_assessor_prices_then_buy_at_or_below()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var (jobId, estId, door, lamp, repair) = await Marked(db, owner, "PQ-1");
        var buyer = new Actor(owner.UserId, Role.Purchasing, "Buyer");
        var desk = new Actor(owner.UserId, Role.FrontDesk, "Desk");
        var p = new PurchasingService(db, Clock);

        var d = await p.GetAsync(owner, jobId);
        Assert.All(d.Parts, x => Assert.Equal(PartStage.ToQuote, x.Stage));
        Assert.Equal("current", d.Steps.First(s => s.State != "done").State);
        Assert.Equal("Quotation to assessor", d.Steps.First(s => s.State != "done").Name);

        // Only parts the assessor marked can be quoted, the repair line can't, and the front desk can't send it.
        await Assert.ThrowsAsync<BusinessRuleException>(() => p.SendQuotationAsync(buyer, jobId, new(Today, "", [new(repair, 5000m, "")])));
        await Assert.ThrowsAsync<BusinessRuleException>(() => p.SendQuotationAsync(buyer, jobId, new(Today, "", [new(door, 0m, "")])));
        await Assert.ThrowsAsync<ForbiddenException>(() => p.SendQuotationAsync(desk, jobId, new(Today, "", [new(door, 85000m, "")])));

        d = await p.SendQuotationAsync(buyer, jobId, new(Today, "Sent by email", [new(door, 85000m, "Lanka Auto Parts"), new(lamp, 32000m, "")]));
        var q = Assert.Single(d.Quotations);
        Assert.Equal(1, q.No);
        Assert.Equal(117000m, q.Total);
        Assert.All(d.Parts, x => Assert.Equal(PartStage.WithAssessor, x.Stage));
        Assert.Equal(85000m, d.Parts.First(x => x.LineId == door).QuotedPrice);

        // The assessor allows the door now and the lamp later. Each is a new locked revision with the shop he named.
        await Assert.ThrowsAsync<ForbiddenException>(() => p.RecordAssessorPricesAsync(buyer, jobId, new(Today, null, [new(door, 78000m, "Ruwan Motors", "0112345678")])));
        await Assert.ThrowsAsync<BusinessRuleException>(() => p.RecordAssessorPricesAsync(desk, jobId, new(Today, null, [new(repair, 4000m, "", "")])));
        d = await p.RecordAssessorPricesAsync(desk, jobId, new(Today, null, [new(door, 78000m, "Ruwan Motors", "0112345678"), new(lamp, null, null, null)], await db.LooseSheetAsync(jobId)));
        var dp = d.Parts.First(x => x.LineId == door);
        Assert.Equal(PartStage.Allowed, dp.Stage);
        Assert.Equal(78000m, dp.Approved);
        Assert.Equal("RUWAN MOTORS", dp.AssessorShop);
        Assert.Equal("0112345678", dp.AssessorShopPhone);
        Assert.Equal(PartStage.WithAssessor, d.Parts.First(x => x.LineId == lamp).Stage);

        var revs = await db.Revisions.AsNoTracking().Where(r => r.EstimateId == estId).OrderBy(r => r.RevisionNo).ToListAsync();
        Assert.Equal(2, revs.Count);
        Assert.True(revs[1].IsLocked);
        Assert.Equal("MR. ASSESSOR", revs[1].AssessorName);

        // The repair line keeps what the first visit allowed.
        var view = await new EstimateService(db, Clock).GetAsync(owner, estId);
        Assert.Equal(5000m, view.Summary.Lines.First(l => l.LineId == repair).Insurer);
        Assert.Equal(83000m, view.Summary.InsurerTotal);

        d = await p.RecordAssessorPricesAsync(desk, jobId, new(Today, "Mr. Assessor", [new(lamp, 30000m, "Ruwan Motors", "0112345678")], await db.LooseSheetAsync(jobId)));
        Assert.All(d.Parts, x => Assert.Equal(PartStage.Allowed, x.Stage));
        Assert.Equal("done", d.Steps.First(s => s.Name == "Assessor allows prices").State);

        // A later visit saved from the estimate screen keeps the shop on a part whose price did not change.
        var es = new EstimateService(db, Clock);
        var h = new RevisionHeader(Today, "Mr. Assessor", "Red", "");
        var rev = await es.StartRevisionAsync(owner, estId, h);
        var dec = rev.Decisions.Select(x => new DecisionInput(x.LineId, x.Code, x.Basis, x.AllowedAmount, x.MovedToSection, x.GroupLabel, x.RefLineNo, x.CustomerPercent, x.Remark)).ToList();
        dec = dec.Select(x => x.LineId == lamp ? x with { AllowedAmount = 29000m } : x).ToList();
        rev = await es.SaveRevisionAsync(owner, rev.Id, new SaveRevisionRequest(rev.Version, h, dec, []));
        await es.LockWithSheetAsync(db, owner, rev.Id, rev.Version);
        d = await p.GetAsync(owner, jobId);
        Assert.Equal("RUWAN MOTORS", d.Parts.First(x => x.LineId == door).AssessorShop);
        Assert.Equal("", d.Parts.First(x => x.LineId == lamp).AssessorShop);

        // Buying above the allowed price still needs the owner.
        var shop = await p.SaveSupplierAsync(owner, null, new("PQ Shop " + Guid.NewGuid().ToString("N")[..5], "", "", 30, true));
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => p.SavePurchasesAsync(buyer, jobId, new SavePurchasesRequest(Today, [
            new PurchaseInput(door, "", shop.Id, "PQ-B1", PaymentTerms.Credit, 79000m)])));
        Assert.Contains("more than the insurer approved", ex.Message);
    }

    [Fact]
    public async Task No_quotation_before_the_assessor_marks_the_parts_and_no_prices_while_a_visit_is_open()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var ins = await new MasterService(db, Clock).AddInsurerAsync(owner, "PQ Insurer early");
        var job = await new JobService(db, Clock).CreateAsync(owner, new CreateJobRequest(JobType.Insurance, null, "K. Dias", "0715556667", "", "WP", "PQ-2",
            "Honda", "Fit", BodyType.Hatchback, ins.Id, "C-PQ-2", "", Today, null, null, ""));
        var es = new EstimateService(db, Clock);
        var est = await db.Estimates.FirstAsync(e => e.JobId == job.Id && e.Number == 0);
        var line = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "Bumper", PartBasis.RC, 1, 0m));
        var p = new PurchasingService(db, Clock);
        Assert.Equal(PartStage.WaitingAssessor, (await p.GetAsync(owner, job.Id)).Parts.Single().Stage);
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => p.SendQuotationAsync(owner, job.Id, new(Today, "", [new(line.Id, 20000m, "")])));
        Assert.Contains("first visit", ex.Message);

        var (jobId, estId, door, _, _) = await Marked(db, owner, "PQ-3");
        await es.StartRevisionAsync(owner, estId, new RevisionHeader(Today, "Mr. Assessor", "", ""));
        var loose = await db.LooseSheetAsync(jobId);
        await Assert.ThrowsAsync<BusinessRuleException>(() => p.RecordAssessorPricesAsync(owner, jobId, new(Today, null, [new(door, 50000m, "", "")], loose)));
        Assert.Equal(2, await db.Revisions.CountAsync(r => r.EstimateId == estId));
    }
}
