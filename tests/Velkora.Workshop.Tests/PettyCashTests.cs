using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Services;

namespace Velkora.Workshop.Tests;

/// <summary>The front desk keeps the petty cash: tops it up, spends from it and counts it, and does nothing else with money.</summary>
public class PettyCashTests(GaragesFixture f) : IClassFixture<GaragesFixture>
{
    private static readonly IClock Clock = new SystemClock();
    private static DateOnly Today => LocalTime.Today(Clock);

    [Fact]
    public async Task The_front_desk_tops_up_spends_and_counts_petty_cash_and_every_entry_is_tracked()
    {
        await using var db = f.Db(f.A);
        var owner = Permissions.ActorFor(await db.Users.FirstAsync(x => x.Role == Role.Owner));
        var desk = new Actor(owner.UserId, Role.FrontDesk, "Front desk");
        Assert.True(Permissions.Has(desk, Permission.PettyCash));
        Assert.False(Permissions.Has(desk, Permission.ExpensesRecord));
        var m = new MoneyService(db, Clock);
        var bank = await new BankService(db, Clock).SaveAccountAsync(owner, null, new BankAccountInput("PC Commercial", "Commercial", "Homagama", "8800 1234"));
        await m.CashMoveAsync(owner, new CashMoveInput(CashMoveKind.OwnerIn, Today, 50000m, "Opening"));
        await m.CashMoveAsync(owner, new CashMoveInput(CashMoveKind.CashToBank, Today, 20000m, null, bank.Id));
        var start = (await m.PettyCashAsync(desk, Today)).Closing;

        // Topped up from cash in hand and from the bank account, and some put back to cash in hand.
        await m.CashMoveAsync(desk, new CashMoveInput(CashMoveKind.CashToPetty, Today, 3000m, null));
        await m.CashMoveAsync(desk, new CashMoveInput(CashMoveKind.BankToPetty, Today, 2000m, null, bank.Id));
        await m.CashMoveAsync(desk, new CashMoveInput(CashMoveKind.PettyToCash, Today, 500m, null));
        // Spent on a garage expense and on a job, charged to the customer.
        await m.PayOutAsync(desk, new ExpenseInput(ExpenseKind.Expense, Today, "Food and beverage", "Tea for the staff", null, 650m, Ledger.PettyCash));
        var job = await new JobService(db, Clock).CreateAsync(owner, new CreateJobRequest(JobType.Personal, null, "PC Customer", "0771234599", "", "WP",
            "PC-1001", "Toyota", "Vitz", BodyType.Hatchback, null, "", "", Today, null, null, ""));
        await m.PayOutAsync(desk, new ExpenseInput(ExpenseKind.Expense, Today, "Materials and miscellaneous", "Bulb", null, 350m, Ledger.PettyCash,
            job.Id, JobCharge.ChargeCustomer, 500m));
        // Never more than petty cash holds.
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.PayOutAsync(desk, new ExpenseInput(ExpenseKind.Expense, Today, "Transport", "Lorry hire", null, 1_000_000m, Ledger.PettyCash)));

        var day = await m.PettyCashAsync(desk, Today);
        Assert.Equal(start + 3000m + 2000m - 500m - 650m - 350m, day.Closing);
        Assert.DoesNotContain("Commission", day.Categories!);
        var mine = day.Lines.TakeLast(5).ToList();
        Assert.Equal([3000m, 2000m, 0m, 0m, 0m], mine.Select(l => l.In));
        Assert.Equal([0m, 0m, 500m, 650m, 350m], mine.Select(l => l.Out));
        Assert.All(mine, l => Assert.NotEqual("", l.By));
        Assert.Contains(mine, l => l.What.Contains("from the bank"));

        // Nothing else with money: no expense from cash or the bank, no worker pay, no commission, no banking, no reports.
        await Assert.ThrowsAsync<ForbiddenException>(() => m.PayOutAsync(desk, new ExpenseInput(ExpenseKind.Expense, Today, "Transport", "Taxi", null, 100m, Ledger.Cash)));
        await Assert.ThrowsAsync<ForbiddenException>(() => m.PayOutAsync(desk, new ExpenseInput(ExpenseKind.Expense, Today, "Transport", "Taxi", null, 100m, Ledger.Bank, BankAccountId: bank.Id)));
        var worker = await new WorkOrderService(db, Clock).SaveEmployeeAsync(owner, null, new EmployeeInput("PC Painter", Trade.Painter, "", true));
        await Assert.ThrowsAsync<ForbiddenException>(() => m.PayOutAsync(desk, new ExpenseInput(ExpenseKind.Advance, Today, null, "", worker.Id, 100m, Ledger.PettyCash)));
        await Assert.ThrowsAsync<ForbiddenException>(() => m.PayOutAsync(desk, new ExpenseInput(ExpenseKind.Expense, Today, JobFinanceService.CommissionCategory, "Agent", null, 100m,
            Ledger.PettyCash, job.Id, JobCharge.CostOnly, PaidTo: "Nadun")));
        await Assert.ThrowsAsync<ForbiddenException>(() => m.CashMoveAsync(desk, new CashMoveInput(CashMoveKind.CashToBank, Today, 100m, null, bank.Id)));
        await Assert.ThrowsAsync<ForbiddenException>(() => m.CashMoveAsync(desk, new CashMoveInput(CashMoveKind.OwnerOut, Today, 100m, "x")));
        await Assert.ThrowsAsync<ForbiddenException>(() => new ReportsService(db, Clock).ExpensesAsync(desk, "today"));

        // The end of the day count.
        var count = await m.CountPettyAsync(desk, new PettyCountInput(Today, day.Closing, null));
        Assert.Equal(0m, count.Difference);
        // A login whose owner took the right away can't touch it.
        var noPetty = desk with { Removed = [Permission.PettyCash] };
        await Assert.ThrowsAsync<ForbiddenException>(() => m.PettyCashAsync(noPetty, Today));
    }
}
