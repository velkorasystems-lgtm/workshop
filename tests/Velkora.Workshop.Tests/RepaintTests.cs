using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Services;

namespace Velkora.Workshop.Tests;

/// <summary>
/// A repaint is costed on its own sheet: saving it takes the items out of stores. The workshop manager or owner decides
/// what the first job's painters bear, split by their shares, and it comes off their pay now or later.
/// </summary>
public class RepaintTests(GaragesFixture f) : IClassFixture<GaragesFixture>
{
    private static readonly IClock Clock = new SystemClock();
    private static DateOnly Today => LocalTime.Today(Clock);

    private static async Task<Actor> Owner(WorkshopDb db)
    {
        var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
        return new Actor(u.Id, u.Role, u.DisplayName);
    }

    private static Task<decimal> Balance(WorkshopDb db, int account) => db.JournalLines.Where(l => l.AccountCode == account).SumAsync(l => l.Debit - l.Credit);

    [Fact]
    public async Task The_repaint_sheet_moves_stock_and_the_painters_bear_what_the_manager_decides()
    {
        await using var db = f.Db(f.B);
        var owner = await Owner(db);
        var accounts = new Actor(owner.UserId, Role.Accounts, "Accounts");
        var manager = new Actor(owner.UserId, Role.WorkshopManager, "Manager");
        var frontDesk = new Actor(owner.UserId, Role.FrontDesk, "Front desk");
        var jobs = new JobService(db, Clock);
        var first = await jobs.CreateAsync(owner, new CreateJobRequest(JobType.Personal, null, "R. Test", "0773334445", "", "WP", "RP-1",
            "Honda", "Fit", BodyType.Hatchback, null, "", "", null, null, null, ""));
        var w = new WorkOrderService(db, Clock);
        var a = await w.SaveEmployeeAsync(owner, null, new EmployeeInput("RP Painter A", Trade.Painter, "", true));
        var b = await w.SaveEmployeeAsync(owner, null, new EmployeeInput("RP Painter B", Trade.Painter, "", true));
        await w.SetSectionsAsync(owner, first.Id, [WorkSection.Painting]);
        var s = (await w.GetAsync(owner, first.Id)).Sections.Single();
        await w.UpdateSectionAsync(owner, s.Id, new UpdateSectionRequest(s.Version, SectionStatus.InProgress, "", null, [new(a.Id, 60), new(b.Id, 40)]));
        // Painter A is owed 5,000 from an earlier job; B is owed nothing yet.
        db.WorkerEarnings.Add(new WorkerEarning { EmployeeId = a.Id, JobId = first.Id, Section = WorkSection.Denting, Amount = 5000, At = Clock.Now });
        await db.SaveChangesAsync();

        var thinner = await new StoresService(db, Clock).SaveItemAsync(owner, null, new StockItemInput("RP Thinner", StockCategory.Paint, "litre", 0, true, 20, 1000, SellingPrice: 100m));
        var tape = await new StoresService(db, Clock).SaveItemAsync(owner, null, new StockItemInput("RP Masking tape", StockCategory.Consumables, "roll", 0, true, 10, 250, SellingPrice: 100m));
        db.CostingSheets.Add(new CostingSheet { JobId = first.Id, EnteredAt = Clock.Now, EnteredBy = owner.UserId });
        await db.SaveChangesAsync();
        var repaint = await jobs.CreateRepaintAsync(owner, first.Id, "Paint lifting on the bonnet edge", ["bonnet"]);
        var rp = new RepaintService(db, Clock);

        // The ordinary costing sheet is not for repaints, and front desk can't enter the repaint sheet.
        await Assert.ThrowsAsync<BusinessRuleException>(() => new CostingService(db, Clock).SaveAsync(owner, repaint.Id, new CostSheetSave(null, [], [], false, false, "")));
        await Assert.ThrowsAsync<ForbiddenException>(() => rp.SaveAsync(frontDesk, repaint.Id, new RepaintSave(null, [new(thinner.Id, 1)], "")));
        // Nothing to decide before the sheet is entered.
        await Assert.ThrowsAsync<BusinessRuleException>(() => rp.DecideAsync(manager, repaint.Id, new RepaintDecide(0, 0)));

        var stockBefore = await Balance(db, Ledger.Stock);
        await rp.SaveAsync(accounts, repaint.Id, new RepaintSave(null, [new(thinner.Id, 3), new(tape.Id, 2)], "Bonnet redone"));
        var v = await rp.GetAsync(accounts, repaint.Id);
        Assert.Equal(3500m, v.MaterialCost);
        Assert.Equal(17m, (await db.StockItems.AsNoTracking().FirstAsync(i => i.Id == thinner.Id)).QtyOnHand);
        Assert.Equal(-3500m, await Balance(db, Ledger.Stock) - stockBefore);
        Assert.Equal(["RP PAINTER A", "RP PAINTER B"], v.Painters.Select(p => p.Name));
        Assert.False(v.CanDecide);

        // Saved again with one litre less: it goes back to stores.
        await Assert.ThrowsAsync<ConflictException>(() => rp.SaveAsync(accounts, repaint.Id, new RepaintSave(v.Version + 1, [new(thinner.Id, 2)], "")));
        await rp.SaveAsync(accounts, repaint.Id, new RepaintSave(v.Version, [new(thinner.Id, 2)], "Bonnet redone"));
        v = await rp.GetAsync(manager, repaint.Id);
        Assert.Equal(2500m, v.MaterialCost);
        Assert.Equal(18m, (await db.StockItems.AsNoTracking().FirstAsync(i => i.Id == thinner.Id)).QtyOnHand);
        Assert.True(v.CanDecide);

        // Accounts can't decide; more than the cost is refused. The manager has the painters bear 2,000.
        await Assert.ThrowsAsync<ForbiddenException>(() => rp.DecideAsync(accounts, repaint.Id, new RepaintDecide(v.Version!.Value, 1000)));
        await Assert.ThrowsAsync<BusinessRuleException>(() => rp.DecideAsync(manager, repaint.Id, new RepaintDecide(v.Version!.Value, 2500.01m)));
        var wagesBefore = await Balance(db, Ledger.WagesPayable);
        await rp.DecideAsync(manager, repaint.Id, new RepaintDecide(v.Version!.Value, 2000));
        v = await rp.GetAsync(owner, repaint.Id);
        Assert.Equal([(1200m, 1200m), (800m, 0m)], v.Painters.Select(p => (p.Amount!.Value, p.Recovered)));
        // A is owed 1,200 less at once; B's part waits for his next pay.
        Assert.Equal(3800m, await db.WorkerEarnings.Where(e => e.EmployeeId == a.Id).SumAsync(e => e.Amount - e.Paid));
        Assert.Equal(1200m, await Balance(db, Ledger.WagesPayable) - wagesBefore);
        // Closed now: no more saving, issuing or changing it.
        await Assert.ThrowsAsync<BusinessRuleException>(() => rp.SaveAsync(accounts, repaint.Id, new RepaintSave(v.Version, [new(thinner.Id, 1)], "")));
        await Assert.ThrowsAsync<BusinessRuleException>(() => rp.DecideAsync(owner, repaint.Id, new RepaintDecide(v.Version!.Value, 0)));
        await Assert.ThrowsAsync<BusinessRuleException>(() => new StoresService(db, Clock).IssueAsync(owner, new IssueInput(repaint.Id, WorkSection.Painting, tape.Id, 1, "", false)));

        // B earns 500 on another job: all of it goes to the repaint; 300 is still to come.
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            db.WorkerEarnings.Add(new WorkerEarning { EmployeeId = b.Id, JobId = first.Id, Section = WorkSection.Painting, Amount = 500, At = Clock.Now });
            await db.SaveChangesAsync();
            await WorkerDeductions.ApplyAsync(db, Clock, owner, b.Id, default);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        db.ChangeTracker.Clear();
        v = await rp.GetAsync(owner, repaint.Id);
        Assert.Equal(500m, v.Painters.Single(p => p.EmployeeId == b.Id).Recovered);
        Assert.Equal(0m, await db.WorkerEarnings.Where(e => e.EmployeeId == b.Id).SumAsync(e => e.Amount - e.Paid));

        // Only the owner lets off the last 300.
        Assert.True(v.CanWriteOff);
        await Assert.ThrowsAsync<ForbiddenException>(() => rp.WriteOffAsync(manager, repaint.Id, new RepaintClose(v.Version!.Value)));
        await rp.WriteOffAsync(owner, repaint.Id, new RepaintClose(v.Version!.Value));
        var row = (await rp.ListAsync(owner)).Rows.Single(r => r.JobId == repaint.Id);
        Assert.Equal((2500m, 2000m, 1700m, true), (row.MaterialCost, row.Deduction!.Value, row.Recovered, row.Decided));
        var pay = await WorkerPay.MonthAsync(db, Clock, owner, Today);
        Assert.Equal(0m, pay.Rows.Single(r => r.EmployeeId == b.Id).ToRecover);
        Assert.Equal(1200m, pay.Rows.Single(r => r.EmployeeId == a.Id).Deducted);
    }
}
