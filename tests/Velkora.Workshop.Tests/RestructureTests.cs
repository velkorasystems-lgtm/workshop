using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Services;

namespace Velkora.Workshop.Tests;

/// <summary>Several claims on one job, job expenses and free services, stock rate changes, the finance statements and regular customers.</summary>
public class RestructureTests(GaragesFixture f) : IClassFixture<GaragesFixture>
{
    private static readonly IClock Clock = new SystemClock();
    private static DateOnly Today => LocalTime.Today(Clock);

    private static async Task<Actor> Owner(WorkshopDb db)
    {
        var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
        return new Actor(u.Id, u.Role, u.DisplayName);
    }

    /// <summary>Adds lines to an estimate and has the assessor allow every one of them in full.</summary>
    private static async Task Assess(WorkshopDb db, Actor owner, long estimateId, params (Section Section, string Text, decimal Amount)[] lines)
    {
        var es = new EstimateService(db, Clock);
        var added = new List<long>();
        foreach (var l in lines)
            added.Add((await es.AddLineAsync(owner, estimateId, new LineInput(null, l.Section, l.Text, l.Section == Section.Parts ? PartBasis.RC : PartBasis.None, 1, l.Amount))).Id);
        var h = new RevisionHeader(Today, "Mr. Assessor", "Black", "");
        var rev = await es.StartRevisionAsync(owner, estimateId, h);
        rev = await es.SaveRevisionAsync(owner, rev.Id, new SaveRevisionRequest(rev.Version, h,
            added.Select((id, i) => new DecisionInput(id, AssessorCode.Allowed, lines[i].Section == Section.Parts ? PartBasis.RC : PartBasis.None, lines[i].Amount, null, null, null, null, "")).ToList(), []));
        await es.LockWithSheetAsync(db, owner, rev.Id, rev.Version);
    }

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

    private static async Task<Job> NewJob(WorkshopDb db, Actor owner, JobType type, string plate, long? insurerId, string name = "R. Perera", string phone = "0771234567") =>
        await new JobService(db, Clock).CreateAsync(owner, new CreateJobRequest(type, null, name, phone, "", "WP", plate, "Toyota", "Axio", BodyType.Sedan,
            insurerId, insurerId is null ? "" : "CL-1", "", insurerId is null ? null : Today, null, null, ""));

    [Fact]
    public async Task Each_claim_gets_its_own_insurer_invoice_and_its_supplementaries_go_on_it()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var ms = new MasterService(db, Clock);
        var ins1 = await ms.AddInsurerAsync(owner, "First Insurance");
        var ins2 = await ms.AddInsurerAsync(owner, "Second Insurance");
        var job = await NewJob(db, owner, JobType.Insurance, "RS-1", ins1.Id);
        var es = new EstimateService(db, Clock);
        var main = await db.Estimates.FirstAsync(e => e.JobId == job.Id && e.Number == 0);
        await Assess(db, owner, main.Id, (Section.Repair, "Front bumper", 20000m));

        // The same claim number with the same insurer is refused; a second claim form is accepted.
        await Assert.ThrowsAsync<BusinessRuleException>(() => es.AddClaimAsync(owner, job.Id, new NewClaimInput(ins1.Id, "CL-1", "", Today)));
        var claim2 = await es.AddClaimAsync(owner, job.Id, new NewClaimInput(ins2.Id, "B-77", "P-9", Today));
        Assert.Equal("CL1", claim2.Label);
        await Assess(db, owner, claim2.Id, (Section.Repair, "Rear door", 15000m));
        var sup = await es.AddSupplementaryAsync(owner, job.Id, default, false, claim2.Id);
        Assert.Equal(claim2.Id, sup.ClaimEstimateId);
        await Assess(db, owner, sup.Id, (Section.Paint, "Rear door paint", 5000m));
        await PassQc(db, owner, job.Id);

        var m = new MoneyService(db, Clock);
        var ready = await m.ReadinessAsync(owner, job.Id);
        Assert.Equal(2, ready.Claims!.Count);
        Assert.Equal(20000m, ready.Claims!.Single(c => c.EstimateId == main.Id).Amount);
        Assert.Equal(20000m, ready.Claims!.Single(c => c.EstimateId == claim2.Id).Amount); // the claim and its supplementary
        Assert.Equal(40000m, ready.InsurerAmount);

        // With two claims, the claim must be named.
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Insurer, null)));
        var receivable = await Bal(db, Ledger.InsurerReceivable);
        var i1 = await m.GetAsync(owner, await m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Insurer, null, main.Id)));
        var i2 = await m.GetAsync(owner, await m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Insurer, null, claim2.Id)));
        Assert.Equal(20000m, i1.Total);
        Assert.Equal(20000m, i2.Total);
        Assert.Equal("B-77", i2.ClaimNo);
        Assert.Contains("SECOND INSURANCE", i2.BillTo);
        Assert.Equal(40000m, await Bal(db, Ledger.InsurerReceivable) - receivable);
        // A claim is invoiced once.
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Insurer, null, claim2.Id)));
        var invoiceStep = (await new JobQueries(db, Clock).GetAsync(owner, job.Id)).Steps.Single(s => s.Name == "Invoice");
        Assert.Equal("done", invoiceStep.State);
    }

    [Fact]
    public async Task A_free_service_shows_at_its_price_and_comes_off_as_a_discount_and_a_charge_goes_on_the_bill()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var job = await NewJob(db, owner, JobType.Personal, "RS-2", null);
        var main = await db.Estimates.FirstAsync(e => e.JobId == job.Id && e.Number == 0);
        await new EstimateService(db, Clock).AddLineAsync(owner, main.Id, new LineInput(null, Section.Repair, "Bonnet repair", PartBasis.None, 1, 30000m));
        var m = new MoneyService(db, Clock);

        // Expense on a job needs a choice of who pays.
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Expense, Today, "Repair and maintenance", "Wheel alignment", null, 2500m, Ledger.Cash, job.Id)));
        var jobExpBefore = await Bal(db, Ledger.JobExpenses);
        await m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Expense, Today, "Repair and maintenance", "Wheel alignment", null, 2500m, Ledger.Cash, job.Id, JobCharge.FreeService, 3000m));
        await m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Expense, Today, "Repair and maintenance", "Body wash", null, 800m, Ledger.Cash, job.Id, JobCharge.ChargeCustomer, 1200m));
        await m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Expense, Today, "Repair and maintenance", "Tow to the garage", null, 4000m, Ledger.Cash, job.Id, JobCharge.CostOnly));
        Assert.Equal(7300m, await Bal(db, Ledger.JobExpenses) - jobExpBefore);

        await PassQc(db, owner, job.Id);
        var ready = await m.ReadinessAsync(owner, job.Id);
        Assert.Equal(31200m, ready.CustomerAmount); // repair plus the charged body wash; the tow is the garage's cost
        Assert.Equal(3000m, ready.FreeServices);

        var income = await Bal(db, Ledger.ChargesIncome);
        var discounts = await Bal(db, Ledger.Discounts);
        var cust = await Bal(db, Ledger.CustomerReceivable);
        var bill = await m.GetAsync(owner, await m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Customer, null)));
        Assert.Equal(34200m, bill.Gross);   // 30,000 + 1,200 + 3,000 at the normal price
        Assert.Equal(3000m, bill.Discount);
        Assert.Equal(31200m, bill.Total);
        Assert.Contains(bill.Lines, l => l.Description.Contains("WHEEL ALIGNMENT") && l.Amount == 3000m);
        Assert.DoesNotContain(bill.Lines, l => l.Description.Contains("Tow"));
        Assert.Equal(-4200m, await Bal(db, Ledger.ChargesIncome) - income);  // credit 1,200 + 3,000
        Assert.Equal(3000m, await Bal(db, Ledger.Discounts) - discounts);
        Assert.Equal(31200m, await Bal(db, Ledger.CustomerReceivable) - cust);

        // Once the bill is made, a new charge or free service can't be added; a job cost still can.
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Expense, Today, "Repair and maintenance", "Polish", null, 500m, Ledger.Cash, job.Id, JobCharge.ChargeCustomer, 700m)));
        await m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Expense, Today, "Repair and maintenance", "Fuel", null, 300m, Ledger.Cash, job.Id, JobCharge.CostOnly));
    }

    [Fact]
    public async Task A_rate_change_revalues_the_stock_and_posts_the_difference()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var st = new StoresService(db, Clock);
        var item = await st.SaveItemAsync(owner, null, new StockItemInput("Masking tape RS", StockCategory.Consumables, "roll", 0, true, null, null, SellingPrice: 100m));
        await st.OpeningStockAsync(owner, [new OpeningLine(item.Id, 10m, 300m)]);
        var stock = await Bal(db, Ledger.Stock);
        var adj = await Bal(db, Ledger.StockAdjustments);
        await Assert.ThrowsAsync<BusinessRuleException>(() => st.RateChangeAsync(owner, item.Id, 350m, ""));
        await st.RateChangeAsync(owner, item.Id, 350m, "New supplier price");
        var row = (await st.ItemsAsync(owner)).Single(x => x.Id == item.Id);
        Assert.Equal(350m, row.AvgCost);
        Assert.Equal(3500m, row.Value);
        Assert.Equal(500m, await Bal(db, Ledger.Stock) - stock);
        Assert.Equal(-500m, await Bal(db, Ledger.StockAdjustments) - adj);
        // The movements still add up to the stock value.
        Assert.Equal(3500m, await db.StockMovements.Where(x => x.ItemId == item.Id).SumAsync(x => x.Value));
        await st.RateChangeAsync(owner, item.Id, 280m, "Price came down");
        Assert.Equal(2800m, await db.StockMovements.Where(x => x.ItemId == item.Id).SumAsync(x => x.Value));
        Assert.Equal(-200m, await Bal(db, Ledger.Stock) - stock);
    }

    [Fact]
    public async Task Finance_statements_tie_to_the_ledger_and_the_balance_sheet_balances()
    {
        await using var db = f.Db(f.B);
        var owner = await Owner(db);
        var job = await NewJob(db, owner, JobType.Personal, "RS-3", null);
        var main = await db.Estimates.FirstAsync(e => e.JobId == job.Id && e.Number == 0);
        await new EstimateService(db, Clock).AddLineAsync(owner, main.Id, new LineInput(null, Section.Repair, "Fender repair", PartBasis.None, 1, 25000m));
        var m = new MoneyService(db, Clock);
        await m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Expense, Today, "Repair and maintenance", "Wheel alignment", null, 2000m, Ledger.Cash, job.Id, JobCharge.FreeService, 2500m));
        await m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Expense, Today, "Rent and utilities", "CEB bill", null, 6000m, Ledger.Bank));
        await PassQc(db, owner, job.Id);
        var billId = await m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Customer, null));
        var bill = await m.GetAsync(owner, billId);
        await m.ReceiveAsync(owner, billId, new ReceiptInput(bill.Version, 10000m, Today, ReceiptMethod.Cash, "", "", "", null, null, null));

        var fin = await new FinanceService(db, Clock).GetAsync(owner, null, null);
        var i = fin.Income;
        Assert.True(fin.Balance.Balances);
        Assert.Equal(27500m, i.GrossRevenue);
        Assert.Equal(25000m, i.NetRevenue);                      // the free service comes off as a discount
        Assert.Equal(i.NetRevenue - i.TotalCostOfJobs, i.GrossProfit);
        Assert.Equal(i.GrossProfit - i.TotalOverheads, i.NetProfit);
        Assert.Contains(i.CostOfJobs, l => l.Account == Ledger.JobExpenses && l.Amount == 2000m);
        Assert.Contains(i.Overheads, l => l.Name == "Rent and utilities" && l.Amount == 6000m);
        Assert.Equal(15000m, fin.Receivable);
        Assert.Equal(fin.Cash.Opening + fin.Cash.TotalIn - fin.Cash.TotalOut, fin.Cash.Closing);
        Assert.Equal(await Bal(db, Ledger.Cash) + await Bal(db, Ledger.Bank), fin.Cash.Closing);
        var row = fin.Jobs.Single(j => j.JobId == job.Id);
        Assert.Equal(25000m, row.Income);
        Assert.Equal(2000m, row.JobExpenses);
        // The trial balance is zero: every entry has equal debits and credits.
        Assert.Equal(0m, await db.JournalLines.SumAsync(l => l.Debit - l.Credit));
    }

    [Fact]
    public async Task A_regular_customer_keeps_one_record_with_all_his_vehicles()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var a = await NewJob(db, owner, JobType.Personal, "RS-4", null, "Kamal Silva", "077 555 1212");
        var b = await NewJob(db, owner, JobType.Personal, "RS-5", null, " Kamal Silva ", "+94775551212");
        Assert.Equal(a.CustomerId, b.CustomerId);
        var c = await new CustomerService(db, Clock).GetAsync(owner, a.CustomerId);
        Assert.Equal(2, c.Vehicles.Count);
        Assert.Equal(2, c.Jobs.Count);
        // The Customers page list: search by name, by phone and by another vehicle's number.
        var cs = new CustomerService(db, Clock);
        Assert.Equal(2, (await cs.ListAsync(owner, "kamal")).Single(x => x.Id == a.CustomerId).Vehicles);
        Assert.Contains(await cs.ListAsync(owner, "555"), x => x.Id == a.CustomerId);
        Assert.Contains(await cs.ListAsync(owner, "RS-5"), x => x.Id == a.CustomerId);
        Assert.Contains(await cs.ListAsync(owner, null), x => x.Id == a.CustomerId);
        // A different person with the same phone is a different customer.
        var other = await NewJob(db, owner, JobType.Personal, "RS-6", null, "Nimal Silva", "0775551212");
        Assert.NotEqual(a.CustomerId, other.CustomerId);
    }
}
