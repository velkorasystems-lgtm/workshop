using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Services;

namespace Velkora.Workshop.Tests;

public class SalvageTests(GaragesFixture f) : IClassFixture<GaragesFixture>
{
    private static readonly IClock Clock = new SystemClock();
    private static DateOnly Today => LocalTime.Today(Clock);

    private static async Task<Actor> Owner(WorkshopDb db)
    {
        var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
        return new Actor(u.Id, u.Role, u.DisplayName);
    }

    private static Task<decimal> Balance(WorkshopDb db, int account) =>
        db.JournalLines.Where(l => l.AccountCode == account).SumAsync(l => l.Credit - l.Debit);

    [Fact]
    public async Task A_sold_part_is_the_garages_income_not_the_jobs_and_only_the_owner_can_undo_it()
    {
        await using var db = f.Db(f.B);
        var owner = await Owner(db);
        var job = await new JobService(db, Clock).CreateAsync(owner, new CreateJobRequest(JobType.Personal, null, "S. Test", "0772223334", "", "WP", "SV-1",
            "Toyota", "Vitz", BodyType.Hatchback, null, "", "", null, null, null, ""));
        var est = await db.Estimates.FirstAsync(e => e.JobId == job.Id);
        var line = await new EstimateService(db, Clock).AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "Front bumper", PartBasis.None, 1, 30000));
        var sv = new SalvageService(db, Clock);
        var keeper = new Actor(owner.UserId, Role.StoreKeeper, "Stores");
        var accounts = new Actor(owner.UserId, Role.Accounts, "Accounts");

        await Assert.ThrowsAsync<BusinessRuleException>(() => sv.AddAsync(keeper, new SalvageInput("  ", job.Id, null, "")));
        await Assert.ThrowsAsync<ForbiddenException>(() => sv.AddAsync(accounts, new SalvageInput("Bumper", job.Id, null, "")));
        var item = await sv.AddAsync(keeper, new SalvageInput("Old front bumper", job.Id, line.Id, "Cracked on the left"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => sv.AddAsync(keeper, new SalvageInput("Again", job.Id, line.Id, "")));

        var incomeBefore = await Balance(db, Ledger.SalvageIncome);
        var cashBefore = -await Balance(db, Ledger.Cash);
        var v = (await sv.ListAsync(keeper, false)).Items.Single(i => i.Id == item.Id);
        // The store keeper can't take money; a cheque is not taken for salvage.
        await Assert.ThrowsAsync<ForbiddenException>(() => sv.SellAsync(keeper, item.Id, new SalvageSale(v.Version, 4000, "Lanka Auto Parts", PayMethod.Cash, Today)));
        await Assert.ThrowsAsync<BusinessRuleException>(() => sv.SellAsync(accounts, item.Id, new SalvageSale(v.Version, 4000, "", PayMethod.Cheque, Today)));
        await Assert.ThrowsAsync<BusinessRuleException>(() => sv.SellAsync(accounts, item.Id, new SalvageSale(v.Version, 4000, "", PayMethod.Cash, Today.AddDays(1))));
        await sv.SellAsync(accounts, item.Id, new SalvageSale(v.Version, 4000, "Lanka Auto Parts", PayMethod.Cash, Today));
        await Assert.ThrowsAsync<ConflictException>(() => sv.SellAsync(accounts, item.Id, new SalvageSale(v.Version, 4000, "", PayMethod.Cash, Today)));

        Assert.Equal(4000m, await Balance(db, Ledger.SalvageIncome) - incomeBefore);
        Assert.Equal(4000m, -await Balance(db, Ledger.Cash) - cashBefore);
        // Nothing of the sale is booked to the job.
        Assert.False(await db.Journal.AnyAsync(e => e.Source == "salvage_sale" && e.JobId != null));

        v = (await sv.ListAsync(owner, false)).Items.Single(i => i.Id == item.Id);
        Assert.Equal(SalvageStatus.Sold, v.Status);
        await Assert.ThrowsAsync<BusinessRuleException>(() => sv.ScrapAsync(keeper, item.Id, new SalvageClose(v.Version, "")));
        await Assert.ThrowsAsync<ForbiddenException>(() => sv.UndoAsync(accounts, item.Id, new SalvageClose(v.Version, "Wrong part")));
        await Assert.ThrowsAsync<BusinessRuleException>(() => sv.UndoAsync(owner, item.Id, new SalvageClose(v.Version, "")));
        await sv.UndoAsync(owner, item.Id, new SalvageClose(v.Version, "Buyer brought it back"));
        Assert.Equal(incomeBefore, await Balance(db, Ledger.SalvageIncome));

        // Back in stock, it can be scrapped instead; a scrapped part moves no money.
        v = (await sv.ListAsync(owner, false)).Items.Single(i => i.Id == item.Id);
        Assert.Equal(SalvageStatus.InStock, v.Status);
        await sv.ScrapAsync(keeper, item.Id, new SalvageClose(v.Version, "Too badly broken"));
        Assert.Equal(incomeBefore, await Balance(db, Ledger.SalvageIncome));
        Assert.Equal(SalvageStatus.Scrapped, (await sv.ListAsync(owner, false)).Items.Single(i => i.Id == item.Id).Status);
    }

    [Fact]
    public async Task The_database_refuses_a_sale_without_a_price()
    {
        await using var db = f.Db(f.B);
        var owner = await Owner(db);
        var item = await new SalvageService(db, Clock).AddAsync(owner, new SalvageInput("Old door", null, null, ""));
        await Assert.ThrowsAnyAsync<Exception>(() => db.Database.ExecuteSqlInterpolatedAsync($"UPDATE salvage_items SET status = 'Sold' WHERE id = {item.Id}"));
    }
}
