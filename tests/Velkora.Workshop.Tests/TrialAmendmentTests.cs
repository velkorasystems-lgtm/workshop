using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Services;

namespace Velkora.Workshop.Tests;

/// <summary>The changes Green Auto asked for after the trial (1.7.0).</summary>
public class TrialAmendmentTests(GaragesFixture f) : IClassFixture<GaragesFixture>
{
    private static readonly IClock Clock = new SystemClock();
    private static DateOnly Today => LocalTime.Today(Clock);

    private static async Task<Actor> Owner(WorkshopDb db)
    {
        var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
        return new Actor(u.Id, u.Role, u.DisplayName);
    }

    private static CreateJobRequest Request(string plate, long? insurerId, JobType type = JobType.Insurance) =>
        new(insurerId is null ? type : JobType.Insurance, null, "t. amend", "0711112223", "", "WP", plate, "toyota", "aqua", BodyType.Hatchback,
            insurerId, insurerId is null ? "" : "TA-" + plate, "", insurerId is null ? null : Today, null, null, "");

    [Fact]
    public async Task What_is_typed_is_kept_in_block_letters_and_names_cannot_repeat_in_another_case()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var job = await new JobService(db, Clock).CreateAsync(owner, Request("TA-1", null, JobType.Personal));
        var saved = await db.Jobs.Include(j => j.Customer).Include(j => j.Vehicle).AsNoTracking().FirstAsync(j => j.Id == job.Id);
        Assert.Equal(("T. AMEND", "TOYOTA", "AQUA"), (saved.Customer!.Name, saved.Vehicle!.Make, saved.Vehicle.Model));
        var est = await db.Estimates.FirstAsync(e => e.JobId == job.Id);
        var es = new EstimateService(db, Clock);
        var line = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Misc, "consumables", PartBasis.MR, 1, 2500m));
        // Miscellaneous lines take a basis too, and the amount can be corrected until the assessor sees the line.
        Assert.Equal(("CONSUMABLES", PartBasis.MR), (line.Description, line.Basis));
        var changed = await es.UpdateLineAsync(owner, line.Id, new LineInput(line.LineNo, Section.Misc, "consumables", PartBasis.MR, 1, 3000m, Version: line.Version));
        Assert.Equal(3000m, changed.Amount);

        var p = new PurchasingService(db, Clock);
        await p.SaveSupplierAsync(owner, null, new SupplierInput("ta parts shop", "", "", 30, true));
        await Assert.ThrowsAsync<BusinessRuleException>(() => p.SaveSupplierAsync(owner, null, new SupplierInput("TA Parts Shop", "", "", 30, true)));
    }

    [Fact]
    public async Task Lines_allowed_as_one_group_amount_print_as_their_items_with_one_value()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var ins = await new MasterService(db, Clock).AddInsurerAsync(owner, "TA Group Insurer");
        var job = await new JobService(db, Clock).CreateAsync(owner, Request("TA-2", ins.Id));
        var est = await db.Estimates.FirstAsync(e => e.JobId == job.Id && e.Number == 0);
        var es = new EstimateService(db, Clock);
        var a = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Repair, "Front bumper", PartBasis.None, 1, 6000m));
        var b = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Repair, "Grille", PartBasis.None, 1, 2000m));
        var c = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Repair, "Bonnet", PartBasis.None, 1, 5000m));
        var h = new RevisionHeader(Today, "", "", "");
        var rev = await es.StartRevisionAsync(owner, est.Id, h);
        rev = await es.SaveRevisionAsync(owner, rev.Id, new SaveRevisionRequest(rev.Version, h, [
            new DecisionInput(a.Id, AssessorCode.Grouped, PartBasis.None, null, null, "A", null, null, ""),
            new DecisionInput(b.Id, AssessorCode.Grouped, PartBasis.None, null, null, "A", null, null, ""),
            new DecisionInput(c.Id, AssessorCode.Allowed, PartBasis.None, 4500m, null, null, null, null, ""),
        ], [new GroupInput("A", 7000m)]));
        await es.LockWithSheetAsync(db, owner, rev.Id, rev.Version);
        var m = new MoneyService(db, Clock);
        var inv = await m.GetAsync(owner, await m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Insurer, "Test billing", est.Id)));
        var group = inv.Lines.Single(l => l.Items is not null);
        Assert.Equal(["FRONT BUMPER", "GRILLE"], group.Items);
        Assert.Equal(7000m, group.Amount);
        Assert.Equal(11500m, inv.Total);
    }

    [Fact]
    public async Task A_mechanical_job_has_its_parts_fitted_on_the_mechanical_repair_section()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var job = await new JobService(db, Clock).CreateAsync(owner, Request("TA-3", null, JobType.Mechanical));
        var est = await db.Estimates.FirstAsync(e => e.JobId == job.Id);
        var es = new EstimateService(db, Clock);
        await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "Radiator", PartBasis.None, 1, 18000m));
        await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Mechanical, "Coolant flush", PartBasis.None, 1, 3500m));
        var wo = await new WorkOrderService(db, Clock).GetAsync(owner, job.Id);
        Assert.DoesNotContain(wo.Sections, s => s.Section == WorkSection.Denting);
        var mech = wo.Sections.Single(s => s.Section == WorkSection.Mechanical);
        Assert.Equal(["COOLANT FLUSH", "Fit RADIATOR"], mech.Tasks.Select(t => t.Text));
    }

    [Fact]
    public async Task Boxes_offer_what_was_typed_before_only_to_those_who_may_see_it()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var m = new MoneyService(db, Clock);
        await m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Expense, Today, "Repair and maintenance", "Generator diesel", null, 900m, Ledger.Cash, PaidTo: "Lanka filling station"));
        await m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Expense, Today, "Repair and maintenance", "Generator diesel", null, 600m, Ledger.Cash, PaidTo: "Lanka filling station"));
        var s = new SuggestService(db);
        var hits = await s.SuggestAsync(owner, "expense.description", "gener");
        Assert.Equal(("GENERATOR DIESEL", 2), (hits.Single().Value, hits.Single().Used));
        Assert.Single(await s.SuggestAsync(owner, "expense.paidTo", "LANKA FIL"));
        Assert.Empty(await s.SuggestAsync(owner, "expense.description", "g"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => s.SuggestAsync(owner, "users; drop table jobs", "ab"));
        await Assert.ThrowsAsync<ForbiddenException>(() => s.SuggestAsync(new Actor(owner.UserId, Role.FrontDesk, "fd"), "expense.description", "gener"));
        // A typed % or _ is looked for as itself.
        Assert.Empty(await s.SuggestAsync(owner, "expense.description", "%%"));
    }

    private async Task<(Job Job, Estimate Est, EstimateService Es)> ClaimJob(WorkshopDb db, Actor owner, string plate)
    {
        var ins = await new MasterService(db, Clock).AddInsurerAsync(owner, "TA Insurer " + plate);
        var job = await new JobService(db, Clock).CreateAsync(owner, Request(plate, ins.Id));
        var est = await db.Estimates.FirstAsync(e => e.JobId == job.Id && e.Number == 0);
        return (job, est, new EstimateService(db, Clock));
    }

    private static async Task Visit(WorkshopDb db, EstimateService es, Actor owner, long estimateId, params DecisionInput[] d)
    {
        var h = new RevisionHeader(Today, "", "", "");
        var rev = await es.StartRevisionAsync(owner, estimateId, h);
        var prev = rev.Decisions.Select(x => new DecisionInput(x.LineId, x.Code, x.Basis, x.AllowedAmount, x.MovedToSection, x.GroupLabel, x.RefLineNo, x.CustomerPercent, x.Remark, x.GarageBears))
            .Where(x => d.All(n => n.LineId != x.LineId));
        rev = await es.SaveRevisionAsync(owner, rev.Id, new SaveRevisionRequest(rev.Version, h, [.. prev, .. d], []));
        await es.LockWithSheetAsync(db, owner, rev.Id, rev.Version);
    }

    [Fact]
    public async Task The_garage_can_bear_an_owners_account_share_and_it_comes_off_the_customer_bill()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var (job, est, es) = await ClaimJob(db, owner, "TA-4");
        var cons = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Misc, "Consumables", PartBasis.MR, 1, 4000m));
        var paint = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Misc, "Polish", PartBasis.MR, 1, 2000m));
        await Visit(db, es, owner, est.Id,
            new DecisionInput(cons.Id, AssessorCode.OwnersAccount, PartBasis.MR, 4000m, null, null, null, 50m, "", GarageBears: true),
            new DecisionInput(paint.Id, AssessorCode.OwnersAccount, PartBasis.MR, 2000m, null, null, null, 50m, ""));
        var s = (await es.GetAsync(owner, est.Id)).Summary;
        Assert.Equal((3000m, 3000m, 2000m), (s.InsurerTotal, s.CustomerTotal, s.CustomerWaived));
        var m = new MoneyService(db, Clock);
        Assert.Equal(1000m, (await m.ReadinessAsync(owner, job.Id)).CustomerAmount);
        var bill = await m.GetAsync(owner, await m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Customer, "Test billing")));
        // Both shares show; the one the garage bears is taken off again.
        Assert.Equal((3000m, 2000m, 1000m), (bill.Gross, bill.Discount, bill.Total));
        Assert.Contains(bill.Lines, l => l.Description.Contains("BORNE BY THE GARAGE") && l.Amount == 2000m);
        var fin = await new JobFinanceService(db).GetAsync(owner, job.Id);
        Assert.Equal((3000m, 1000m, 4000m), (fin.ApprovedInsurer, fin.ApprovedCustomer, fin.ApprovedTotal));
    }

    [Fact]
    public async Task An_owners_account_part_waits_for_its_price_and_a_part_priced_at_the_visit_skips_the_quotation()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var (job, est, es) = await ClaimJob(db, owner, "TA-5");
        var lamp = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "Head lamp", PartBasis.MR, 1, 60000m));
        var mirror = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "Mirror", PartBasis.RC, 1, 20000m));
        await Visit(db, es, owner, est.Id,
            new DecisionInput(lamp.Id, AssessorCode.OwnersAccount, PartBasis.MR, null, null, null, null, 50m, ""),
            new DecisionInput(mirror.Id, AssessorCode.Allowed, PartBasis.RC, 18000m, null, null, null, null, ""));
        var p = new PurchasingService(db, Clock);
        var parts = (await p.GetAsync(owner, job.Id)).Parts;
        Assert.Equal(PartStage.ToQuote, parts.Single(x => x.LineId == lamp.Id).Stage);
        Assert.Equal(PartStage.Allowed, parts.Single(x => x.LineId == mirror.Id).Stage);
        Assert.Equal(1, (await es.GetAsync(owner, est.Id)).Summary.PendingLines);

        var doc = await db.LooseSheetAsync(job.Id);
        await p.RecordAssessorPricesAsync(owner, job.Id, new AssessorPricesRequest(Today, null, [new(lamp.Id, 52000m, "", "")], SheetDocumentIds: [doc]));
        var s = (await es.GetAsync(owner, est.Id)).Summary;
        var o = s.Lines.Single(l => l.LineId == lamp.Id);
        Assert.Equal((LineState.Approved, 26000m, 26000m), (o.State, o.Insurer, o.Customer));
    }

    [Fact]
    public async Task A_part_the_customer_brings_is_owed_to_him_and_set_off_against_his_bill()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var (job, est, es) = await ClaimJob(db, owner, "TA-6");
        var lamp = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "Head lamp RH", PartBasis.RC, 1, 100000m));
        var cons = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Misc, "Consumables", PartBasis.MR, 1, 10000m));
        await Visit(db, es, owner, est.Id,
            new DecisionInput(lamp.Id, AssessorCode.Allowed, PartBasis.RC, 100000m, null, null, null, null, ""),
            new DecisionInput(cons.Id, AssessorCode.OwnersAccount, PartBasis.MR, 10000m, null, null, null, 50m, ""));
        var p = new PurchasingService(db, Clock);
        var own = await p.CustomerPartsSupplierAsync(default);
        Assert.Same(own, await p.CustomerPartsSupplierAsync(default));
        // He brings the lamp; the garage gives him 80,000 for it. No shop bill number is needed.
        await p.SavePurchasesAsync(owner, job.Id, new SavePurchasesRequest(Today, [new PurchaseInput(lamp.Id, null, own.Id, null, PaymentTerms.Cash, 80000m)]));
        var bill = await db.SupplierBills.AsNoTracking().SingleAsync(b => b.JobId == job.Id);
        Assert.Equal((PaymentTerms.Credit, 80000m, 0m), (bill.Terms, bill.Total, bill.Paid));
        // The insurer still pays the approved 100,000.
        var m = new MoneyService(db, Clock);
        var inv = await m.GetAsync(owner, await m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Insurer, "Test billing", est.Id)));
        Assert.Equal(105000m, inv.Total);
        // Setting off needs his bill first, and never more than he owes on it.
        await Assert.ThrowsAsync<BusinessRuleException>(() => p.PayAsync(owner, bill.Id, new PayBillRequest(bill.Version, 5000m, Today, PayMethod.SetOff, null)));
        var cb = await m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Customer, "Test billing"));
        bill = await db.SupplierBills.AsNoTracking().SingleAsync(b => b.JobId == job.Id);
        await Assert.ThrowsAsync<BusinessRuleException>(() => p.PayAsync(owner, bill.Id, new PayBillRequest(bill.Version, 6000m, Today, PayMethod.SetOff, null)));
        await p.PayAsync(owner, bill.Id, new PayBillRequest(bill.Version, 5000m, Today, PayMethod.SetOff, null));
        var after = await m.GetAsync(owner, cb);
        Assert.Equal((0m, "Paid"), (after.Balance, after.Status));
        Assert.Equal(ReceiptMethod.SetOff, after.Receipts.Single().Method);
        bill = await db.SupplierBills.AsNoTracking().SingleAsync(b => b.JobId == job.Id);
        Assert.Equal(5000m, bill.Paid);
        // The rest is paid to him in cash. A shop bill can't be set off.
        await p.PayAsync(owner, bill.Id, new PayBillRequest(bill.Version, 75000m, Today, PayMethod.Cash, null));
        Assert.Equal(0m, await db.JournalLines.Where(l => l.AccountCode == Ledger.SupplierPayable && l.SupplierId == own.Id
            && db.Journal.Any(e => e.Id == l.EntryId && e.JobId == job.Id)).SumAsync(l => l.Credit - l.Debit));
        Assert.Equal(0m, await db.JournalLines.Where(l => l.AccountCode == Ledger.CustomerReceivable
            && db.Journal.Any(e => e.Id == l.EntryId && e.JobId == job.Id)).SumAsync(l => l.Debit - l.Credit));
        await Assert.ThrowsAsync<BusinessRuleException>(() => p.SaveSupplierAsync(owner, own.Id, new SupplierInput("Renamed", "", "", 0, true)));
    }

    [Fact]
    public async Task A_supplementary_approved_after_the_invoice_goes_on_it_until_paid_then_on_a_supplementary_invoice()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var (job, est, es) = await ClaimJob(db, owner, "TA-7");
        var bumper = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Repair, "Bumper", PartBasis.None, 1, 10000m));
        await Visit(db, es, owner, est.Id, new DecisionInput(bumper.Id, AssessorCode.Allowed, PartBasis.None, 9000m, null, null, null, null, ""));
        var m = new MoneyService(db, Clock);
        var first = await m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Insurer, "Test billing", est.Id));
        // Nothing new: a second invoice is refused.
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Insurer, "Again", est.Id)));

        var s1 = await es.AddSupplementaryAsync(owner, job.Id);
        var door = await es.AddLineAsync(owner, s1.Id, new LineInput(null, Section.Repair, "Door", PartBasis.None, 1, 6000m));
        var ready = await m.ReadinessAsync(owner, job.Id);
        Assert.Equal(0m, ready.Claims!.Single().ToBill);
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Insurer, "Early", est.Id)));
        await Visit(db, es, owner, s1.Id, new DecisionInput(door.Id, AssessorCode.Allowed, PartBasis.None, 5000m, null, null, null, null, ""));
        Assert.Equal(5000m, (await m.ReadinessAsync(owner, job.Id)).Claims!.Single().ToBill);

        // Nothing paid yet: the supplementary goes on the same invoice, marked with its estimate.
        Assert.Equal(first, await m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Insurer, "Sup", est.Id)));
        var inv = await m.GetAsync(owner, first);
        Assert.Equal((14000m, false), (inv.Total, inv.IsSupplementary));
        Assert.NotNull(inv.RevisedAt);
        Assert.Contains(inv.Lines, l => l.Estimate == s1.Label && l.Amount == 5000m);
        Assert.Equal(14000m, await db.JournalLines.Where(l => l.AccountCode == Ledger.InsurerReceivable
            && db.Journal.Any(e => e.Id == l.EntryId && e.JobId == job.Id)).SumAsync(l => l.Debit - l.Credit));

        // Once the insurer has paid into it, the next supplementary gets an invoice of its own.
        await m.ReceiveAsync(owner, first, new ReceiptInput(inv.Version, 14000m, Today, ReceiptMethod.Bank, "TT", null, null, null, null, null));
        var s2 = await es.AddSupplementaryAsync(owner, job.Id);
        var boot = await es.AddLineAsync(owner, s2.Id, new LineInput(null, Section.Repair, "Boot", PartBasis.None, 1, 3000m));
        await Visit(db, es, owner, s2.Id, new DecisionInput(boot.Id, AssessorCode.Allowed, PartBasis.None, 2500m, null, null, null, null, ""));
        var second = await m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Insurer, "Sup 2", est.Id));
        Assert.NotEqual(first, second);
        var sup = await m.GetAsync(owner, second);
        Assert.Equal((2500m, true, s2.Label), (sup.Total, sup.IsSupplementary, sup.Lines.Single().Estimate));
        Assert.Equal(2, (await m.ReadinessAsync(owner, job.Id)).Claims!.Single().Invoices!.Count);
    }

    [Fact]
    public async Task Bank_accounts_and_debit_cards_keep_their_own_balances_and_shop_cheques_clear_or_cancel()
    {
        await using var db = f.Db(f.B);
        var owner = await Owner(db);
        var banks = new BankService(db, Clock);
        var sampath = await banks.SaveAccountAsync(owner, null, new BankAccountInput("Sampath current", "Sampath", "Kadawatha", "1029 5555 01"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => banks.SaveCardAsync(owner, null, new CardInput("4111111111111111", "Sampath", sampath.Id)));
        var card = await banks.SaveCardAsync(owner, null, new CardInput("4417", "Sampath", sampath.Id));
        await Assert.ThrowsAsync<ForbiddenException>(() => banks.SaveAccountAsync(new Actor(owner.UserId, Role.Accounts, "a"), null, new BankAccountInput("X", "", "", "")));

        var m = new MoneyService(db, Clock);
        var before = (await banks.GetAsync(owner)).Accounts.Single(a => a.Id == sampath.Id).Balance;
        await m.CashMoveAsync(owner, new CashMoveInput(CashMoveKind.OwnerIn, Today, 100000m, "Opening"));
        await m.CashMoveAsync(owner, new CashMoveInput(CashMoveKind.CashToBank, Today, 60000m, null, sampath.Id));
        await m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Expense, Today, "Repair and maintenance", "Compressor service", null, 7000m, Ledger.Bank, CardId: card.Id));
        var e = await db.Expenses.AsNoTracking().OrderByDescending(x => x.Id).FirstAsync();
        Assert.Equal((sampath.Id, (long?)card.Id), (e.BankAccountId!.Value, e.CardId));
        // A credit card payment is owed on the card, not taken from the bank, until the card bill is paid.
        var credit = await banks.SaveCardAsync(owner, null, new CardInput("9021", "HNB", null, true, CardKind.Credit));
        await Assert.ThrowsAsync<BusinessRuleException>(() => banks.SaveCardAsync(owner, null, new CardInput("1234", "HNB", null)));
        await m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Expense, Today, "Repair and maintenance", "Spray gun", null, 12000m, Ledger.Bank, CardId: credit.Id));
        Assert.Equal(12000m, (await banks.GetAsync(owner)).Cards.Single(c => c.Id == credit.Id).Owed);
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.CashMoveAsync(owner, new CashMoveInput(CashMoveKind.PayCreditCard, Today, 13000m, null, sampath.Id, credit.Id)));
        await m.CashMoveAsync(owner, new CashMoveInput(CashMoveKind.PayCreditCard, Today, 12000m, null, sampath.Id, credit.Id));
        Assert.Equal(0m, (await banks.GetAsync(owner)).Cards.Single(c => c.Id == credit.Id).Owed);
        // Petty cash topped up from the bank, and never more than that account holds.
        await m.CashMoveAsync(owner, new CashMoveInput(CashMoveKind.BankToPetty, Today, 3000m, null, sampath.Id));
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.CashMoveAsync(owner, new CashMoveInput(CashMoveKind.BankToCash, Today, 1_000_000m, null, sampath.Id)));
        Assert.Equal(before + 38000m, (await banks.GetAsync(owner)).Accounts.Single(a => a.Id == sampath.Id).Balance);

        // A cheque to a shop: the shop is paid now, the bank only when it clears. A cancelled cheque is owed again.
        var p = new PurchasingService(db, Clock);
        var shop = await p.SaveSupplierAsync(owner, null, new SupplierInput("TA cheque shop", "", "", 30, true));
        var stores = new StoresService(db, Clock);
        var item = await stores.SaveItemAsync(owner, null, new StockItemInput("TA cheque item", StockCategory.Consumables, "each", 0, true, 0, 100, SellingPrice: 100m));
        await stores.GoodsReceivedAsync(owner, new GoodsReceivedRequest(shop.Id, "TA-CHQ-1", PaymentTerms.Credit, Today, [new(item.Id, 10, 1000m)]));
        var bill = await db.SupplierBills.AsNoTracking().SingleAsync(b => b.SupplierId == shop.Id);
        await Assert.ThrowsAsync<BusinessRuleException>(() => p.PayAsync(owner, bill.Id, new PayBillRequest(bill.Version, 4000m, Today, PayMethod.Cheque, null, sampath.Id)));
        await p.PayAsync(owner, bill.Id, new PayBillRequest(bill.Version, 4000m, Today, PayMethod.Cheque, null, sampath.Id, null, "000451", Today));
        bill = await db.SupplierBills.AsNoTracking().SingleAsync(b => b.SupplierId == shop.Id);
        await Assert.ThrowsAsync<BusinessRuleException>(() => p.PayAsync(owner, bill.Id, new PayBillRequest(bill.Version, 1000m, Today, PayMethod.Cheque, null, sampath.Id, null, "000451", Today)));
        await p.PayAsync(owner, bill.Id, new PayBillRequest(bill.Version, 3000m, Today, PayMethod.Cheque, null, sampath.Id, null, "000452", Today.AddDays(10)));
        var open = await p.ChequesWrittenAsync(owner, true);
        Assert.Equal(2, open.Count(c => c.SupplierId == shop.Id));
        Assert.Equal(before + 38000m, (await banks.GetAsync(owner)).Accounts.Single(a => a.Id == sampath.Id).Balance);
        var first = open.Single(c => c.ChequeNo == "000451");
        var second = open.Single(c => c.ChequeNo == "000452");
        await p.SupplierChequeAsync(owner, first.PaymentId, SupplierChequeState.Cleared, Today);
        Assert.Equal(before + 34000m, (await banks.GetAsync(owner)).Accounts.Single(a => a.Id == sampath.Id).Balance);
        // A post-dated cheque can't clear early; cancelling puts the amount back on the bill.
        await Assert.ThrowsAsync<BusinessRuleException>(() => p.SupplierChequeAsync(owner, second.PaymentId, SupplierChequeState.Cleared, Today));
        await p.SupplierChequeAsync(owner, second.PaymentId, SupplierChequeState.Cancelled, Today);
        await Assert.ThrowsAsync<BusinessRuleException>(() => p.SupplierChequeAsync(owner, second.PaymentId, SupplierChequeState.Cleared, Today));
        bill = await db.SupplierBills.AsNoTracking().SingleAsync(b => b.SupplierId == shop.Id);
        Assert.Equal(4000m, bill.Paid);
        Assert.Equal(0m, await db.JournalLines.Where(l => l.AccountCode == Ledger.ChequesWritten
            && db.Journal.Any(x => x.Id == l.EntryId && x.Memo.Contains("TA-CHQ-1"))).SumAsync(l => l.Credit - l.Debit));
    }

    [Fact]
    public async Task Petty_cash_is_counted_once_a_day_and_a_shortage_is_recorded()
    {
        await using var db = f.Db(f.B);
        var owner = await Owner(db);
        var m = new MoneyService(db, Clock);
        var day = Today.AddDays(-3);
        await m.CashMoveAsync(owner, new CashMoveInput(CashMoveKind.OwnerIn, day, 20000m, "Float"));
        await m.CashMoveAsync(owner, new CashMoveInput(CashMoveKind.CashToPetty, day, 5000m, null));
        var expected = await db.JournalLines.Where(l => l.AccountCode == Ledger.PettyCash && db.Journal.Any(x => x.Id == l.EntryId && x.Date <= day)).SumAsync(l => l.Debit - l.Credit);
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.CountPettyAsync(owner, new PettyCountInput(day, expected - 150m, null)));
        var c = await m.CountPettyAsync(owner, new PettyCountInput(day, expected - 150m, "Bus fare not written"));
        Assert.Equal((-150m, expected - 150m), (c.Difference, c.Counted));
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.CountPettyAsync(owner, new PettyCountInput(day, expected, null)));
        Assert.Equal(150m, await db.JournalLines.Where(l => l.AccountCode == Ledger.PettyDifferences).SumAsync(l => l.Debit - l.Credit));
        Assert.Equal(-150m, (await m.PettyCashAsync(owner, day)).Count!.Difference);
    }

    [Fact]
    public void Rights_follow_the_position_with_the_owners_changes_for_one_person()
    {
        var fd = new Actor(1, Role.FrontDesk, "fd");
        Assert.True(Permissions.Has(fd, Permission.ReceiptsRecord));
        Assert.False(Permissions.Has(fd, Permission.ExpensesRecord));
        var changed = fd with { Added = [Permission.ExpensesRecord], Removed = [Permission.ReceiptsRecord] };
        Assert.True(Permissions.Has(changed, Permission.ExpensesRecord));
        Assert.False(Permissions.Has(changed, Permission.ReceiptsRecord));
        Assert.Throws<ForbiddenException>(() => Permissions.Require(changed, Permission.ReceiptsRecord));
        // The owner can't be cut down, so the garage can never lock itself out.
        var owner = new Actor(2, Role.Owner, "o", null, [Permission.UsersManage]);
        Assert.True(Permissions.Has(owner, Permission.UsersManage));
    }

    [Fact]
    public async Task The_owner_sets_rights_and_passwords_per_login_and_a_deleted_login_never_signs_in()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var ms = new MasterService(db, Clock);
        var auth = new AuthService(db, Clock);
        var u = await ms.CreateUserAsync(owner, new CreateUserRequest("ta.nimal", "Nimal", Role.FrontDesk, "Start-pass-1"));
        var s1 = await auth.SignInAsync("ta.nimal", "Start-pass-1", "", "");
        Assert.True(s1.Ok);

        // Rights given and taken for him, read straight from his login on his next request.
        var item = await ms.SetAccessAsync(owner, u.Id, new UserAccessInput(Role.FrontDesk, ["ExpensesRecord", "ReceiptsRecord"], ["ReceiptsRecord", "ProfitView"]));
        Assert.Equal(["ExpensesRecord"], item.Added);
        Assert.Equal(["ReceiptsRecord"], item.Removed);
        var me = Permissions.ActorFor((await auth.ValidateAsync(s1.Token))!);
        Assert.True(Permissions.Has(me, Permission.ExpensesRecord));
        Assert.False(Permissions.Has(me, Permission.ReceiptsRecord));
        // Managing logins is never given to one person, and he can't change logins himself.
        await Assert.ThrowsAsync<BusinessRuleException>(() => ms.SetAccessAsync(owner, u.Id, new UserAccessInput(Role.FrontDesk, ["UsersManage"], [])));
        await Assert.ThrowsAsync<ForbiddenException>(() => ms.SetPasswordAsync(me, owner.UserId, "Hacked-pass-1"));
        await Assert.ThrowsAsync<BusinessRuleException>(() => ms.SetAccessAsync(owner, u.Id, new UserAccessInput(Role.FrontDesk, ["NoSuchRight"], [])));

        // A system administrator can't touch the owner's login or make another owner.
        var admin = await ms.CreateUserAsync(owner, new CreateUserRequest("ta.admin", "Admin", Role.Admin, "Admin-pass-1"));
        var adminActor = Permissions.ActorFor(admin);
        await Assert.ThrowsAsync<ForbiddenException>(() => ms.SetPasswordAsync(adminActor, owner.UserId, "Hacked-pass-1"));
        await Assert.ThrowsAsync<ForbiddenException>(() => ms.SetAccessAsync(adminActor, u.Id, new UserAccessInput(Role.Owner, [], [])));
        await Assert.ThrowsAsync<BusinessRuleException>(() => ms.DeleteUserAsync(owner, owner.UserId));

        // The owner sets a new password: a made up one is returned once, the old one stops working and he is signed out.
        var pass = await ms.SetPasswordAsync(owner, u.Id, null);
        Assert.Equal(10, pass.Length);
        Assert.Null(await auth.ValidateAsync(s1.Token));
        Assert.False((await auth.SignInAsync("ta.nimal", "Start-pass-1", "", "")).Ok);
        var s2 = await auth.SignInAsync("ta.nimal", pass, "", "");
        Assert.True(s2.Ok);
        var me2 = Permissions.ActorFor((await auth.ValidateAsync(s2.Token))!);
        await Assert.ThrowsAsync<BusinessRuleException>(() => auth.ChangeOwnPasswordAsync(me2, "wrong", "Own-pass-123", s2.Token));
        await auth.ChangeOwnPasswordAsync(me2, pass, "Own-pass-123", s2.Token);
        Assert.NotNull(await auth.ValidateAsync(s2.Token));
        Assert.True((await auth.SignInAsync("ta.nimal", "Own-pass-123", "", "")).Ok);

        // Deleted: gone from the list, can't sign in, his name stays on what he did, and the username can be used again.
        Audit.Add(db, Clock, me2, "test_mark", "user", u.Id);
        await db.SaveChangesAsync();
        await ms.DeleteUserAsync(owner, u.Id);
        Assert.DoesNotContain(await ms.UsersAsync(owner), x => x.Id == u.Id);
        Assert.Null(await auth.ValidateAsync(s2.Token));
        Assert.False((await auth.SignInAsync("ta.nimal", "Own-pass-123", "", "")).Ok);
        Assert.Equal("NIMAL", (await db.Users.AsNoTracking().SingleAsync(x => x.Id == u.Id)).DisplayName);
        var again = await ms.CreateUserAsync(owner, new CreateUserRequest("ta.nimal", "Nimal Two", Role.Accounts, "Start-pass-2"));
        Assert.NotEqual(u.Id, again.Id);
        await Assert.ThrowsAsync<NotFoundException>(() => ms.SetPasswordAsync(owner, u.Id, "Revive-pass-1"));
    }

    [Fact]
    public async Task A_personal_mechanical_job_buys_parts_at_a_selling_price_with_no_quotation_and_bills_the_traditional_way()
    {
        await using var db = f.Db(f.B);
        var owner = await Owner(db);
        var job = await new JobService(db, Clock).CreateAsync(owner, Request("TA-21", null, JobType.Mechanical));
        var est = await db.Estimates.FirstAsync(e => e.JobId == job.Id);
        var es = new EstimateService(db, Clock);
        var pump = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "Water pump", PartBasis.None, 1, 12000m));
        var belt = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "Fan belt", PartBasis.None, 1, 3000m));
        await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Mechanical, "Replace water pump and belt", PartBasis.None, 1, 6000m));
        var p = new PurchasingService(db, Clock);
        var view = await p.GetAsync(owner, job.Id);
        Assert.All(view.Parts, x => Assert.Equal(PartStage.Customer, x.Stage));
        Assert.Equal(("Customer agrees the parts", "skipped"), (view.Steps[0].Name, view.Steps[1].State));
        // No quotation to the assessor for the customer's own work.
        await Assert.ThrowsAsync<BusinessRuleException>(() => p.SendQuotationAsync(owner, job.Id, new SendQuotationRequest(Today, null, [new QuotationLineInput(pump.Id, 12000m, null)])));
        var shop = await p.SaveSupplierAsync(owner, null, new SupplierInput("TA Mech shop", "", "", 30, true));
        // Buying needs what he is charged; then the pump is bought and the belt he brings himself.
        await Assert.ThrowsAsync<BusinessRuleException>(() => p.SavePurchasesAsync(owner, job.Id, new SavePurchasesRequest(Today,
            [new PurchaseInput(pump.Id, null, shop.Id, "TA21-1", PaymentTerms.Credit, 8500m)])));
        await Assert.ThrowsAsync<BusinessRuleException>(() => p.SavePurchasesAsync(owner, job.Id, new SavePurchasesRequest(Today,
            [new PurchaseInput(belt.Id, null, shop.Id, "TA21-1", PaymentTerms.Credit, 900m, CustomerOwn: true)])));
        db.ChangeTracker.Clear(); // each request has its own context; drop what the refused ones left behind
        await p.SavePurchasesAsync(owner, job.Id, new SavePurchasesRequest(Today,
            [new PurchaseInput(pump.Id, null, shop.Id, "TA21-1", PaymentTerms.Credit, 8500m, 11500m), new PurchaseInput(belt.Id, null, null, null, null, null, CustomerOwn: true)]));
        view = await p.GetAsync(owner, job.Id);
        var pumpRow = view.Parts.Single(x => x.LineId == pump.Id);
        Assert.Equal((11500m, 3000m, 12000m), (pumpRow.Approved!.Value, pumpRow.Margin!.Value, pumpRow.Agreed!.Value));
        Assert.True(view.Parts.Single(x => x.LineId == belt.Id).CustomerOwn);
        Assert.Equal("done", view.Steps.Single(x => x.Name == "Buy").State);

        // The bill: labour as agreed, the pump at its selling price, nothing for the belt he brought.
        var m = new MoneyService(db, Clock);
        Assert.Equal(17500m, (await m.ReadinessAsync(owner, job.Id)).CustomerAmount);
        var fin = (await new JobFinanceService(db).GetAsync(owner, job.Id));
        Assert.Equal(17500m, fin.ApprovedCustomer);
        var bill = await m.GetAsync(owner, await m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Customer, "Test billing")));
        Assert.Equal(17500m, bill.Total);
        Assert.DoesNotContain(bill.Lines, l => l.Description.Contains("FAN BELT"));
        Assert.Contains(bill.Lines, l => l.Description == "WATER PUMP" && l.Amount == 11500m);
        // Its price is fixed on the bill now.
        await Assert.ThrowsAsync<BusinessRuleException>(() => p.SavePurchasesAsync(owner, job.Id, new SavePurchasesRequest(Today, [new PurchaseInput(pump.Id, null, null, null, null, null, 14000m)])));
        // An insurance part can't be marked as brought by the customer this way.
        var (claimJob, claimEst, ces) = await ClaimJob(db, owner, "TA-21C");
        var lamp = await ces.AddLineAsync(owner, claimEst.Id, new LineInput(null, Section.Parts, "Lamp", PartBasis.RC, 1, 5000m));
        await Assert.ThrowsAsync<BusinessRuleException>(() => p.SavePurchasesAsync(owner, claimJob.Id, new SavePurchasesRequest(Today,
            [new PurchaseInput(lamp.Id, null, null, null, null, null, CustomerOwn: true)])));
    }

    [Fact]
    public async Task A_personal_job_bills_the_materials_used_at_selling_price_once_the_costing_sheet_is_locked()
    {
        await using var db = f.Db(f.B);
        var owner = await Owner(db);
        var job = await new JobService(db, Clock).CreateAsync(owner, Request("TA-23", null, JobType.Personal));
        var est = await db.Estimates.FirstAsync(e => e.JobId == job.Id);
        var es = new EstimateService(db, Clock);
        await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Repair, "Door dent", PartBasis.None, 1, 8000m));
        await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Misc, "Consumables", PartBasis.MR, 1, 2500m));
        var st = new StoresService(db, Clock);
        var putty = await st.SaveItemAsync(owner, null, new StockItemInput("TA Body putty", StockCategory.Consumables, "kg", 0, true, 10, 900, SellingPrice: 1500m));
        var rag = await st.SaveItemAsync(owner, null, new StockItemInput("TA Cotton rag", StockCategory.Consumables, "kg", 0, true, 10, 200, SellingPrice: 100m));
        db.CostSheetEntries.AddRange(
            new CostSheetEntry { JobId = job.Id, Part = CostSheetPart.Denting, Kind = CostRowKind.Stock, StockItemId = putty.Id, Quantity = 1.5m },
            new CostSheetEntry { JobId = job.Id, Part = CostSheetPart.Denting, Kind = CostRowKind.Stock, StockItemId = rag.Id, Quantity = 1m });
        // The rag stands for an item made before selling prices were required: it has none yet.
        (await db.StockItems.SingleAsync(i => i.Id == rag.Id)).SellingPrice = null;
        await db.SaveChangesAsync();
        var m = new MoneyService(db, Clock);
        var ready = await m.ReadinessAsync(owner, job.Id);
        // Putty at its selling price replaces the estimate's miscellaneous; the rag has no price yet and is not in the figure.
        Assert.Equal((10250m, true), (ready.CustomerAmount, ready.CostingNotLocked));
        Assert.Equal(10250m, (await new JobFinanceService(db).GetAsync(owner, job.Id)).ApprovedCustomer);
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Customer, "Test billing")));
        Assert.Equal("costing", ex.Field);
        db.CostingSheets.Add(new CostingSheet { JobId = job.Id, AllocatedAt = Clock.Now, AllocatedBy = owner.UserId, EnteredAt = Clock.Now, EnteredBy = owner.UserId });
        await db.SaveChangesAsync();
        // The bill waits until every item used has a selling price.
        var unpriced = await Assert.ThrowsAsync<BusinessRuleException>(() => m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Customer, "Test billing")));
        Assert.Contains("TA COTTON RAG", unpriced.Message);
        await st.SaveItemAsync(owner, rag.Id, new StockItemInput("TA Cotton rag", StockCategory.Consumables, "kg", 0, true, null, null, SellingPrice: 100m));
        db.ChangeTracker.Clear();
        var bill = await m.GetAsync(owner, await m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Customer, "Test billing")));
        Assert.Equal(10350m, bill.Total);
        Assert.Contains(bill.Lines, l => l.Estimate == MoneyService.MaterialsLabel && l.Description == "TA BODY PUTTY, 1.5 KG" && l.Amount == 2250m);
        Assert.DoesNotContain(bill.Lines, l => l.Description == "CONSUMABLES");
        var sheet = await new CostingService(db, Clock).GetAsync(owner, job.Id);
        Assert.True(sheet.Traditional);
        Assert.Equal(2350m, sheet.Selling!.Sum(x => x.Amount));
    }

    [Fact]
    public async Task A_stores_item_change_by_the_store_keeper_waits_for_the_owner()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var st = new StoresService(db, Clock);
        // A quantity typed in the unit box, or an item with no selling price, is refused.
        var unitErr = await Assert.ThrowsAsync<BusinessRuleException>(() => st.SaveItemAsync(owner, null, new StockItemInput("TA Clips", StockCategory.Consumables, "100", 0, true, 50, 50, SellingPrice: 80m)));
        Assert.Equal("unit", unitErr.Field);
        var priceErr = await Assert.ThrowsAsync<BusinessRuleException>(() => st.SaveItemAsync(owner, null, new StockItemInput("TA Clips", StockCategory.Consumables, "pcs", 0, true, 50, 50)));
        Assert.Equal("sellingPrice", priceErr.Field);
        var item = await st.SaveItemAsync(owner, null, new StockItemInput("TA Sanding disc", StockCategory.Consumables, "each", 5, true, null, null, SellingPrice: 100m));
        Assert.True(item.Applied);
        var keeper = new Actor(owner.UserId, Role.StoreKeeper, "sk");
        var asked = await st.SaveItemAsync(keeper, item.Id, new StockItemInput("TA Sanding disc 5in", StockCategory.Consumables, "each", 5, true, null, null, 120m, "New size"));
        Assert.False(asked.Applied);
        Assert.Equal("TA SANDING DISC", (await db.StockItems.AsNoTracking().SingleAsync(i => i.Id == item.Id)).Name);
        Assert.True((await st.ItemsAsync(owner)).Single(i => i.Id == item.Id).ChangeWaiting);
        await Assert.ThrowsAsync<BusinessRuleException>(() => st.SaveItemAsync(keeper, item.Id, new StockItemInput("TA Sanding disc", StockCategory.Consumables, "each", 5, true, null, null, SellingPrice: 100m)));
        // A second request replaces the first one still waiting.
        await st.SaveItemAsync(keeper, item.Id, new StockItemInput("TA Sanding disc 5 inch", StockCategory.Consumables, "each", 5, true, null, null, 125m, "Typo"));
        var waiting = (await st.ItemChangesAsync(owner)).Where(c => c.ItemId == item.Id).ToList();
        Assert.Equal(("TA SANDING DISC 5 INCH", 125m), (waiting.Single().Name, waiting.Single().SellingPrice!.Value));
        await Assert.ThrowsAsync<ForbiddenException>(() => st.DecideChangeAsync(keeper, waiting.Single().Id, true, null));
        await st.DecideChangeAsync(owner, waiting.Single().Id, true, null);
        var now = await db.StockItems.AsNoTracking().SingleAsync(i => i.Id == item.Id);
        Assert.Equal(("TA SANDING DISC 5 INCH", 125m), (now.Name, now.SellingPrice!.Value));
        await Assert.ThrowsAsync<BusinessRuleException>(() => st.DecideChangeAsync(owner, waiting.Single().Id, false, null));
    }

    [Fact]
    public async Task The_insurer_is_invoiced_only_after_the_signed_salvage_report_of_the_chosen_parts_is_in()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var (job, est, es) = await ClaimJob(db, owner, "TA-18");
        var bumper = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "Front bumper", PartBasis.RC, 1, 30000m));
        var clip = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "Bumper clips", PartBasis.RC, 4, 2000m));
        var oa = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "Fog lamp", PartBasis.RC, 1, 9000m));
        var dent = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Repair, "Bonnet", PartBasis.None, 1, 6000m));
        await Visit(db, es, owner, est.Id,
            new DecisionInput(bumper.Id, AssessorCode.Allowed, PartBasis.RC, 28000m, null, null, null, null, ""),
            new DecisionInput(clip.Id, AssessorCode.Allowed, PartBasis.RC, 2000m, null, null, null, null, ""),
            new DecisionInput(oa.Id, AssessorCode.NotApproved, PartBasis.RC, null, null, null, null, null, ""),
            new DecisionInput(dent.Id, AssessorCode.Allowed, PartBasis.None, 6000m, null, null, null, null, ""));
        var sr = new SalvageReportService(db, Clock);
        var claim = (await sr.GetAsync(owner, job.Id)).Claims.Single();
        // Only parts the insurer allowed can go on it; the bumper clips are not asked for, so only the bumper goes.
        Assert.Equal([bumper.Id, clip.Id], claim.Parts.Select(p => p.LineId));
        Assert.Equal(4m, claim.Parts.Single(p => p.LineId == clip.Id).Quantity);
        await Assert.ThrowsAsync<BusinessRuleException>(() => sr.MakeAsync(owner, job.Id, new MakeSalvageReport(claim.ClaimEstimateId, [oa.Id], null, null)));
        await Assert.ThrowsAsync<BusinessRuleException>(() => sr.MakeAsync(owner, job.Id, new MakeSalvageReport(claim.ClaimEstimateId, [], null, null)));
        var rep = await sr.MakeAsync(owner, job.Id, new MakeSalvageReport(claim.ClaimEstimateId, [bumper.Id], null, "Collected by the assessor"));
        Assert.Equal((1, "FRONT BUMPER"), (rep.Number, rep.Lines.Single().Description));
        await Assert.ThrowsAsync<BusinessRuleException>(() => sr.MakeAsync(owner, job.Id, new MakeSalvageReport(claim.ClaimEstimateId, [bumper.Id], null, null)));
        var print = await sr.PrintAsync(owner, rep.Id);
        Assert.Equal(("TA-18", job.JobNo), (print.PlateNo, print.JobNo));

        // Not signed yet: the insurer can't be invoiced by accounts; the owner can, only with a reason.
        var m = new MoneyService(db, Clock);
        var accounts = new Actor(owner.UserId, Role.Accounts, "acc");
        Assert.NotNull((await m.ReadinessAsync(owner, job.Id)).Claims.Single().SalvageMissing);
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => m.CreateInvoiceAsync(accounts, job.Id, new CreateInvoiceRequest(InvoiceKind.Insurer, "Test billing")));
        Assert.Equal("salvage", ex.Field);
        // A file of another kind is not the signed report.
        var other = new JobDocument { JobId = job.Id, DocumentTypeId = 4, FileName = "x.pdf", ContentType = "application/pdf", StorageKey = $"t/{Guid.NewGuid():N}", Sha256 = new string('0', 64), UploadedBy = owner.UserId, UploadedAt = Clock.Now };
        var signed = new JobDocument { JobId = job.Id, DocumentTypeId = DocumentTypes.SignedSalvageReport, FileName = "s.pdf", ContentType = "application/pdf", StorageKey = $"t/{Guid.NewGuid():N}", Sha256 = new string('0', 64), UploadedBy = owner.UserId, UploadedAt = Clock.Now };
        db.JobDocuments.AddRange(other, signed);
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<BusinessRuleException>(() => sr.SignAsync(owner, rep.Id, new SignSalvageReport(other.Id)));
        await Assert.ThrowsAsync<ForbiddenException>(() => sr.SignAsync(new Actor(owner.UserId, Role.Technician, "t"), rep.Id, new SignSalvageReport(signed.Id)));
        await sr.SignAsync(owner, rep.Id, new SignSalvageReport(signed.Id));
        Assert.Null((await m.ReadinessAsync(owner, job.Id)).Claims.Single().SalvageMissing);
        // A signed report is cancelled by the owner only.
        await Assert.ThrowsAsync<ForbiddenException>(() => sr.CancelAsync(new Actor(owner.UserId, Role.ServiceAdvisor, "sa"), rep.Id));
        // The signed copy deleted from the files no longer counts.
        signed.DeletedAt = Clock.Now;
        await db.SaveChangesAsync();
        Assert.NotNull((await m.ReadinessAsync(owner, job.Id)).Claims.Single().SalvageMissing);
        signed.DeletedAt = null;
        await db.SaveChangesAsync();
        var inv = await m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Insurer, "Test billing"));
        Assert.Equal(36000m, (await m.GetAsync(owner, inv)).Total);
    }

    [Fact]
    public async Task An_advance_comes_off_the_next_job_pay_or_salary()
    {
        await using var db = f.Db(f.B);
        var owner = await Owner(db);
        var w = new WorkOrderService(db, Clock);
        var tinker = await w.SaveEmployeeAsync(owner, null, new EmployeeInput("TA Advance tinker", Trade.Tinker, "", true));
        var monthly = await w.SaveEmployeeAsync(owner, null, new EmployeeInput("TA Advance helper", Trade.Helper, "", true, PayBasis.Monthly));
        Assert.Equal(PayBasis.Monthly, (await db.Employees.AsNoTracking().SingleAsync(e => e.Id == monthly.Id)).PayBasis);
        var m = new MoneyService(db, Clock);
        await m.CashMoveAsync(owner, new CashMoveInput(CashMoveKind.OwnerIn, Today, 100000m, "float"));
        async Task<decimal> Advances() => await db.JournalLines.Where(l => l.AccountCode == Ledger.WorkerAdvances).SumAsync(l => l.Debit - l.Credit);
        var before = await Advances();

        // Paid while the job is still going: nothing is owed yet, so it is an advance.
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Worker, Today, null, "", tinker.Id, 3000m, Ledger.Cash)));
        await m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Advance, Today, null, "Before Avurudu", tinker.Id, 3000m, Ledger.Cash));
        Assert.Equal(3000m, await WorkerAdvances.OpenAsync(db, tinker.Id, default));
        Assert.Equal(before + 3000m, await Advances());
        // His job pay of 10,000 is booked; the advance comes off it, so 7,000 is what can be paid.
        var anyJob = (await new JobService(db, Clock).CreateAsync(owner, Request("TA-27", null, JobType.Mechanical))).Id;
        db.WorkerEarnings.Add(new WorkerEarning { EmployeeId = tinker.Id, JobId = anyJob, Section = WorkSection.Denting, Amount = 10000m, At = Clock.Now });
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Worker, Today, null, "", tinker.Id, 8000m, Ledger.Cash)));
        db.ChangeTracker.Clear();
        await m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Worker, Today, null, "", tinker.Id, 7000m, Ledger.Cash));
        Assert.Equal(0m, await WorkerAdvances.OpenAsync(db, tinker.Id, default));
        Assert.Equal(0m, (await m.WorkerBalancesAsync(default)).GetValueOrDefault(tinker.Id));

        // A monthly worker: the advance comes off his salary, never off job pay he earns, and the month shows the whole salary.
        await m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Advance, Today, null, "", monthly.Id, 5000m, Ledger.Cash));
        db.WorkerEarnings.Add(new WorkerEarning { EmployeeId = monthly.Id, JobId = anyJob, Section = WorkSection.Misc, Amount = 2000m, At = Clock.Now });
        await db.SaveChangesAsync();
        await m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Worker, Today, null, "", monthly.Id, 2000m, Ledger.Cash));
        Assert.Equal(5000m, await WorkerAdvances.OpenAsync(db, monthly.Id, default));
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Salary, Today, null, "", monthly.Id, 25000m, Ledger.Cash, AdvanceOff: 6000m)));
        await Assert.ThrowsAsync<BusinessRuleException>(() => m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Advance, Today, null, "", monthly.Id, 100m, Ledger.Cash, AdvanceOff: 1m)));
        db.ChangeTracker.Clear();
        await m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Salary, Today, null, "", monthly.Id, 25000m, Ledger.Cash, AdvanceOff: 5000m));
        Assert.Equal(0m, await WorkerAdvances.OpenAsync(db, monthly.Id, default));
        Assert.Equal(before, await Advances());
        var pay = (await WorkerPay.MonthAsync(db, Clock, owner, null)).Rows.Single(r => r.EmployeeId == monthly.Id);
        Assert.Equal((30000m, 5000m, 0m), (pay.Salary, pay.Advances, pay.AdvanceOpen));
    }

    [Fact]
    public async Task Short_payments_bill_to_parties_commission_and_the_outstanding_report_add_up()
    {
        await using var db = f.Db(f.B);
        var owner = await Owner(db);
        var (job, est, es) = await ClaimJob(db, owner, "TA-28");
        var door = await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Repair, "Door", PartBasis.None, 1, 50000m));
        await Visit(db, es, owner, est.Id, new DecisionInput(door.Id, AssessorCode.Allowed, PartBasis.None, 50000m, null, null, null, null, ""));
        var m = new MoneyService(db, Clock);
        var invId = await m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Insurer, "Test billing"));
        var inv = await m.GetAsync(owner, invId);
        // The insurer pays 42,000: 5,000 excess the customer pays, 3,000 the garage bears.
        await m.ReceiveAsync(owner, invId, new ReceiptInput(inv.Version, 42000m, Today, ReceiptMethod.Cash, "", null, null, null, 5000m, "Excess", DeductionCustomerPays: true));
        inv = await m.GetAsync(owner, invId);
        await m.ReceiveAsync(owner, invId, new ReceiptInput(inv.Version, 0m, Today, ReceiptMethod.Cash, "", null, null, null, 3000m, "Paint allowed lower"));
        inv = await m.GetAsync(owner, invId);
        Assert.Equal(0m, inv.Balance);
        Assert.Contains(inv.Deductions, d => d.Reason.StartsWith("EXCESS (customer pays, CB"));
        Assert.Contains(inv.Deductions, d => d.Reason == "PAINT ALLOWED LOWER (garage bears)");
        var excessBill = await db.Invoices.AsNoTracking().SingleAsync(i => i.JobId == job.Id && i.Kind == InvoiceKind.Customer);
        Assert.Equal((5000m, true), (excessBill.Total, excessBill.IsShortPayment));
        // It stands apart from the job's own customer bill: an advance can still be taken, and readiness shows no bill.
        Assert.False((await m.ReadinessAsync(owner, job.Id)).HasCustomerBill);
        await m.AdvanceAsync(owner, job.Id, new AdvanceInput(1000m, Today, ReceiptMethod.Cash, "", null, null, null));

        // The customer's bill goes to the company that pays it; the agent who brought the job is owed his commission.
        var jobs = new JobService(db, Clock);
        await Assert.ThrowsAsync<BusinessRuleException>(() => jobs.SetPartiesAsync(owner, job.Id, new JobPartiesInput("Manju rent a car", "", 4000m)));
        await Assert.ThrowsAsync<ForbiddenException>(() => jobs.SetPartiesAsync(new Actor(owner.UserId, Role.FrontDesk, "fd"), job.Id, new JobPartiesInput("Manju rent a car", "Nadun", 4000m)));
        await jobs.SetPartiesAsync(owner, job.Id, new JobPartiesInput("Manju rent a car", "Nadun", 4000m));
        // Someone who doesn't see money can change who pays; the commission he never sees stays as it is.
        await jobs.SetPartiesAsync(new Actor(owner.UserId, Role.FrontDesk, "fd"), job.Id, new JobPartiesInput("Manju rent a car", "Nadun", null));
        Assert.Equal(4000m, (await db.Jobs.AsNoTracking().SingleAsync(j => j.Id == job.Id)).AgentCommission);
        var o = new OutstandingService(db, Clock);
        var d = await o.GetAsync(owner);
        var row = d.Receivables.Single(r => r.InvoiceId == excessBill.Id);
        Assert.Equal(("MANJU RENT A CAR", "Bill to", 5000m), (row.Party, row.PartyKind, row.Balance));
        Assert.Equal(4000m, d.Commissions.Single(c => c.JobId == job.Id).Owed);
        await m.PayOutAsync(owner, new ExpenseInput(ExpenseKind.Expense, Today, JobFinanceService.CommissionCategory, "Commission", null, 1500m, Ledger.Cash,
            job.Id, JobCharge.CostOnly, PaidTo: "Nadun"));
        d = await o.GetAsync(owner);
        Assert.Equal(2500m, d.Commissions.Single(c => c.JobId == job.Id).Owed);
        Assert.Equal(d.Receivables.Sum(r => r.Balance), d.ToReceive);
        Assert.Equal(d.PartsOwed + d.MaterialsOwed + d.CommissionOwed + d.WorkersOwed + d.ChequesToClear, d.ToPay);

        // A stores bill and a parts bill, one part paid by a cheque not cleared yet.
        var p = new PurchasingService(db, Clock);
        var shop = await p.SaveSupplierAsync(owner, null, new SupplierInput("TA Out shop", "", "", 30, true));
        var st = new StoresService(db, Clock);
        var item = await st.SaveItemAsync(owner, null, new StockItemInput("TA Out putty", StockCategory.Consumables, "kg", 0, true, null, null, SellingPrice: 100m));
        await st.GoodsReceivedAsync(owner, new GoodsReceivedRequest(shop.Id, "TAO-1", PaymentTerms.Credit, Today, [new GrnLine(item.Id, 10, 800m)]));
        d = await o.GetAsync(owner);
        var mat = d.Materials.Single(r => r.Supplier == "TA OUT SHOP");
        Assert.Equal((8000m, 8000m), (mat.Owed[^1], mat.Total));
        Assert.True(d.MaterialsBoughtByMonth[^1] >= 8000m);
        var bill = await db.SupplierBills.AsNoTracking().SingleAsync(b => b.BillNo == "TAO-1");
        await p.PayAsync(owner, bill.Id, new PayBillRequest(bill.Version, 3000m, Today, PayMethod.Cheque, "", ChequeNo: "TA9001", ChequeDate: Today));
        d = await o.GetAsync(owner);
        Assert.Equal(5000m, d.Materials.Single(r => r.Supplier == "TA OUT SHOP").Total);
        Assert.Contains(d.Cheques, c => c.ChequeNo == "TA9001" && c.Amount == 3000m);

        // Home: what customers owe on claims shows for someone who sees money.
        var home = await new WorkshopService(db, Clock).HomeAsync(owner);
        Assert.True(home.Personal!.DueOnClaims >= 5000m);
        Assert.Null((await new WorkshopService(db, Clock).HomeAsync(new Actor(owner.UserId, Role.Technician, "t"))).Personal);
    }
}
