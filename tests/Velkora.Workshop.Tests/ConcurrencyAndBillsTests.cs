using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Services;

namespace Velkora.Workshop.Tests;

/// <summary>Several people on the same job at once, and which bill each estimate belongs to.</summary>
public class ConcurrencyAndBillsTests(GaragesFixture f) : IClassFixture<GaragesFixture>
{
    private static readonly IClock Clock = new SystemClock();
    private static DateOnly Today => LocalTime.Today(Clock);

    private static async Task<Actor> Owner(WorkshopDb db)
    {
        var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
        return new Actor(u.Id, u.Role, u.DisplayName);
    }

    private static Task<Job> NewJob(WorkshopDb db, Actor owner, JobType type, string plate, long? insurerId) =>
        new JobService(db, Clock).CreateAsync(owner, new CreateJobRequest(type, null, "C. Test", "0771239876", "", "WP", plate, "Toyota", "Axio", BodyType.Sedan,
            insurerId, insurerId is null ? "" : $"CL-{plate}", "", insurerId is null ? null : Today, null, null, ""));

    /// <summary>The assessor marks the parts to buy, with no price yet: they wait for the quotation.</summary>
    private static async Task<long> MarkPart(WorkshopDb db, Actor owner, long estimateId, string part)
    {
        var es = new EstimateService(db, Clock);
        var line = await es.AddLineAsync(owner, estimateId, new LineInput(null, Section.Parts, part, PartBasis.RC, 1, 10000m));
        var h = new RevisionHeader(Today, "", "", "");
        var rev = await es.StartRevisionAsync(owner, estimateId, h);
        rev = await es.SaveRevisionAsync(owner, rev.Id, new SaveRevisionRequest(rev.Version, h,
            [new DecisionInput(line.Id, AssessorCode.Allowed, PartBasis.RC, null, null, null, null, null, "")], []));
        await es.LockWithSheetAsync(db, owner, rev.Id, rev.Version);
        return line.Id;
    }

    [Fact]
    public async Task Six_people_adding_lines_to_one_estimate_at_once_all_get_saved_with_their_own_numbers()
    {
        long estimateId;
        await using (var db = f.Db(f.A))
        {
            var owner = await Owner(db);
            var job = await NewJob(db, owner, JobType.Personal, "CB-1", null);
            estimateId = (await db.Estimates.FirstAsync(e => e.JobId == job.Id && e.Number == 0)).Id;
        }
        // Six separate connections, like six browsers.
        await Task.WhenAll(Enumerable.Range(1, 6).Select(async i =>
        {
            await using var db = f.Db(f.A);
            var owner = await Owner(db);
            await new EstimateService(db, Clock).AddLineAsync(owner, estimateId, new LineInput(null, Section.Repair, $"Panel {i}", PartBasis.None, 1, 1000m * i));
        }));
        await using var check = f.Db(f.A);
        var lines = await check.EstimateLines.AsNoTracking().Where(l => l.EstimateId == estimateId).OrderBy(l => l.LineNo).ToListAsync();
        Assert.Equal([1, 2, 3, 4, 5, 6], lines.Select(l => l.LineNo));
        Assert.Equal(21000m, lines.Sum(l => l.Amount));
    }

    [Fact]
    public async Task A_line_changed_by_someone_else_is_not_overwritten()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var job = await NewJob(db, owner, JobType.Personal, "CB-2", null);
        var est = await db.Estimates.FirstAsync(e => e.JobId == job.Id && e.Number == 0);
        var es = new EstimateService(db, Clock);
        var line = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Repair, "Bonnet", PartBasis.None, 1, 5000m));
        var loaded = (await db.EstimateLines.AsNoTracking().SingleAsync(l => l.Id == line.Id)).Version;

        await using (var other = f.Db(f.A))
            await new EstimateService(other, Clock).UpdateLineAsync(owner, line.Id, new LineInput(1, Section.Repair, "Bonnet", PartBasis.None, 1, 6000m, Version: loaded));
        await using var mine = f.Db(f.A);
        var ex = await Assert.ThrowsAsync<ConflictException>(() =>
            new EstimateService(mine, Clock).UpdateLineAsync(owner, line.Id, new LineInput(1, Section.Repair, "Bonnet", PartBasis.None, 1, 7000m, Version: loaded)));
        Assert.Contains("Someone else changed this line", ex.Message);
        Assert.Equal(6000m, (await mine.EstimateLines.AsNoTracking().SingleAsync(l => l.Id == line.Id)).Amount);
        // Without the version the change is refused too.
        await Assert.ThrowsAsync<BusinessRuleException>(() =>
            new EstimateService(mine, Clock).UpdateLineAsync(owner, line.Id, new LineInput(1, Section.Repair, "Bonnet", PartBasis.None, 1, 7000m)));
    }

    [Fact]
    public async Task Each_estimate_belongs_to_one_bill_and_a_quotation_holds_one_claims_parts()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var ms = new MasterService(db, Clock);
        var ins1 = await ms.AddInsurerAsync(owner, "Bills First Insurance");
        var ins2 = await ms.AddInsurerAsync(owner, "Bills Second Insurance");
        var job = await NewJob(db, owner, JobType.Insurance, "CB-3", ins1.Id);
        var es = new EstimateService(db, Clock);
        var main = await db.Estimates.FirstAsync(e => e.JobId == job.Id && e.Number == 0);
        var front = await MarkPart(db, owner, main.Id, "Head lamp LH");
        var claim2 = await es.AddClaimAsync(owner, job.Id, new NewClaimInput(ins2.Id, "B-CB3", "", Today));
        var rear = await MarkPart(db, owner, claim2.Id, "Tail lamp RH");
        var sup1 = await es.AddSupplementaryAsync(owner, job.Id, default, false);
        var sup2 = await es.AddSupplementaryAsync(owner, job.Id, default, false, claim2.Id);
        var own = await es.AddSupplementaryAsync(owner, job.Id, default, true);

        var full = await db.Jobs.AsNoTracking().Include(j => j.Estimates).SingleAsync(j => j.Id == job.Id);
        long? BillOf(long id) => Bills.Of(full, full.Estimates.Single(e => e.Id == id));
        Assert.Equal(main.Id, BillOf(main.Id));
        Assert.Equal(main.Id, BillOf(sup1.Id));
        Assert.Equal(claim2.Id, BillOf(claim2.Id));
        Assert.Equal(claim2.Id, BillOf(sup2.Id));
        Assert.Null(BillOf(own.Id));
        Assert.Equal(["Claim 1", "Claim 2", "Customer"], new long?[] { main.Id, claim2.Id, null }.Select(b => Bills.Name(full, b)));

        var pur = new PurchasingService(db, Clock);
        var mixed = await Assert.ThrowsAsync<BusinessRuleException>(() => pur.SendQuotationAsync(owner, job.Id,
            new SendQuotationRequest(Today, "", [new QuotationLineInput(front, 12000m, ""), new QuotationLineInput(rear, 9000m, "")])));
        Assert.Contains("different claims", mixed.Message);
        await pur.SendQuotationAsync(owner, job.Id, new SendQuotationRequest(Today, "", [new QuotationLineInput(front, 12000m, "")]));
        var d = await pur.SendQuotationAsync(owner, job.Id, new SendQuotationRequest(Today, "", [new QuotationLineInput(rear, 9000m, "")]));
        Assert.Equal(2, d.Quotations.Count);
    }

    [Fact]
    public void Each_garage_holds_a_limited_number_of_database_connections()
    {
        var o = new TenantOptions { Server = "Host=db;Username=velkora;Password=x" };
        Assert.Contains("Maximum Pool Size=20", o.For("vw_garage"));
        var own = new TenantOptions { Server = "Host=db;Username=velkora;Password=x;Maximum Pool Size=8" };
        Assert.Contains("Maximum Pool Size=8", own.For("vw_garage"));
    }
}
