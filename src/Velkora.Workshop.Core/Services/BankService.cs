using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

public sealed record BankAccountInput(string? Name, string? Bank, string? Branch, string? AccountNo, bool IsActive = true);
public sealed record CardInput(string? Last4, string? Bank, long? BankAccountId, bool IsActive = true, CardKind Kind = CardKind.Debit);
public sealed record BankAccountRow(long Id, string Name, string Bank, string Branch, string AccountNo, bool IsActive, decimal Balance);
/// <summary>Owed: for a credit card, what is spent on it and not yet paid off.</summary>
public sealed record CardRow(long Id, string Last4, string Bank, long? BankAccountId, string Account, bool IsActive, CardKind Kind, decimal Owed);
public sealed record BanksView(IReadOnlyList<BankAccountRow> Accounts, IReadOnlyList<CardRow> Cards);

/// <summary>
/// The garage's bank accounts and debit cards. Every bank line in the books names its account, so each account has its
/// own balance and they still add up to the one Bank figure in the accounts.
/// </summary>
public sealed class BankService(WorkshopDb db, IClock clock)
{
    public async Task<BanksView> GetAsync(Actor actor, CancellationToken ct = default)
    {
        Permissions.RequireAny(actor, Permission.ExpensesRecord, Permission.ReceiptsRecord, Permission.SupplierPay, Permission.MoneyView, Permission.SettingsManage, Permission.PettyCash);
        var balances = await db.JournalLines.AsNoTracking().Where(l => l.AccountCode == Ledger.Bank)
            .GroupBy(l => l.BankAccountId).Select(g => new { g.Key, Bal = g.Sum(l => l.Debit - l.Credit) }).ToListAsync(ct);
        var seeBalance = Permissions.Has(actor, Permission.MoneyView);
        var accounts = await db.BankAccounts.AsNoTracking().OrderBy(a => a.Id).ToListAsync(ct);
        var cards = await db.Cards.AsNoTracking().OrderBy(c => c.Id).ToListAsync(ct);
        var owed = await db.JournalLines.AsNoTracking().Where(l => l.AccountCode == Ledger.CreditCards)
            .GroupBy(l => l.CardId).Select(g => new { g.Key, Owed = g.Sum(l => l.Credit - l.Debit) }).ToListAsync(ct);
        return new BanksView(
            accounts.Select(a => new BankAccountRow(a.Id, a.Name, a.Bank, a.Branch, a.AccountNo, a.IsActive,
                seeBalance ? balances.FirstOrDefault(b => b.Key == a.Id)?.Bal ?? 0m : 0m)).ToList(),
            cards.Select(c => new CardRow(c.Id, c.Last4, c.Bank, c.BankAccountId, accounts.FirstOrDefault(a => a.Id == c.BankAccountId)?.Name ?? "", c.IsActive, c.Kind,
                seeBalance ? owed.FirstOrDefault(o => o.Key == c.Id)?.Owed ?? 0m : 0m)).ToList());
    }

    public async Task<BankAccount> SaveAccountAsync(Actor actor, long? id, BankAccountInput r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.SettingsManage);
        var a = id is { } x ? await db.BankAccounts.FirstOrDefaultAsync(b => b.Id == x, ct) ?? throw new NotFoundException("Bank account not found.") : new BankAccount { CreatedAt = clock.Now };
        var before = id is null ? null : new { a.Name, a.Bank, a.Branch, a.AccountNo, a.IsActive };
        a.Name = Text.Required(r.Name, "name", "Account name", 60).ToUpperInvariant();
        a.Bank = Text.Optional(r.Bank, "bank", "Bank", 60);
        a.Branch = Text.Optional(r.Branch, "branch", "Branch", 60);
        a.AccountNo = Text.Optional(r.AccountNo, "accountNo", "Account number", 30);
        if (!r.IsActive && a.IsActive && id is not null)
        {
            if (!await db.BankAccounts.AnyAsync(b => b.Id != a.Id && b.IsActive, ct)) throw new BusinessRuleException("isActive", "Keep at least one bank account in use.");
            if (await db.Cards.AnyAsync(c => c.BankAccountId == a.Id && c.IsActive, ct)) throw new BusinessRuleException("isActive", "Stop the cards on this account first.");
        }
        a.IsActive = r.IsActive;
        if (await db.BankAccounts.AnyAsync(b => b.Name == a.Name && b.Id != a.Id, ct)) throw new BusinessRuleException("name", "Another bank account has this name.");
        if (id is null) db.BankAccounts.Add(a);
        await db.SaveChangesAsync(ct);
        Audit.Add(db, clock, actor, id is null ? "add_bank_account" : "update_bank_account", "bank_account", a.Id, before, new { a.Name, a.Bank, a.Branch, a.AccountNo, a.IsActive });
        await db.SaveChangesAsync(ct);
        return a;
    }

    public async Task<PaymentCard> SaveCardAsync(Actor actor, long? id, CardInput r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.SettingsManage);
        var c = id is { } x ? await db.Cards.FirstOrDefaultAsync(k => k.Id == x, ct) ?? throw new NotFoundException("Card not found.") : new PaymentCard { CreatedAt = clock.Now };
        var digits = new string((r.Last4 ?? "").Where(char.IsDigit).ToArray());
        // Only the last four digits are ever kept; a whole card number is refused rather than cut down.
        if (digits.Length != 4) throw new BusinessRuleException("last4", "Enter only the last four digits of the card.");
        if (!Enum.IsDefined(r.Kind)) throw new BusinessRuleException("kind", "Choose debit or credit card.");
        if (r.Kind == CardKind.Debit && r.BankAccountId is null) throw new BusinessRuleException("bankAccountId", "Choose the bank account the card takes money from.");
        if (r.BankAccountId is { } ba && !await db.BankAccounts.AnyAsync(b => b.Id == ba && b.IsActive, ct)) throw new BusinessRuleException("bankAccountId", "Choose a bank account that is in use.");
        if (id is not null && c.Kind != r.Kind && await db.JournalLines.AnyAsync(l => l.CardId == c.Id, ct)) throw new BusinessRuleException("kind", "This card has been used. Add a new card instead of changing its kind.");
        var before = id is null ? null : new { c.Last4, c.Bank, c.BankAccountId, c.IsActive, c.Kind };
        c.Last4 = digits;
        c.Bank = Text.Required(r.Bank, "bank", "Bank", 60);
        c.BankAccountId = r.BankAccountId;
        c.Kind = r.Kind;
        c.IsActive = r.IsActive;
        if (id is null) db.Cards.Add(c);
        await db.SaveChangesAsync(ct);
        Audit.Add(db, clock, actor, id is null ? "add_card" : "update_card", "card", c.Id, before, new { c.Last4, c.Bank, c.BankAccountId, c.IsActive, c.Kind });
        await db.SaveChangesAsync(ct);
        return c;
    }

    /// <summary>
    /// The bank account money moves through: the one asked for, or the garage's first account in use when none is named.
    /// A card stands for the account it belongs to.
    /// </summary>
    public static async Task<(long Account, long? Card)> ResolveAsync(WorkshopDb db, long? bankAccountId, long? cardId, CancellationToken ct)
    {
        if (cardId is { } cid)
        {
            var card = await db.Cards.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cid, ct) ?? throw new BusinessRuleException("cardId", "Choose the card.");
            if (!card.IsActive) throw new BusinessRuleException("cardId", "That card is no longer in use.");
            if (card.Kind != CardKind.Debit || card.BankAccountId is null) throw new BusinessRuleException("cardId", "That is a credit card. It is paid off from the bank later.");
            return (card.BankAccountId.Value, card.Id);
        }
        if (bankAccountId is { } bid)
        {
            var acc = await db.BankAccounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == bid, ct) ?? throw new BusinessRuleException("bankAccountId", "Choose the bank account.");
            if (!acc.IsActive) throw new BusinessRuleException("bankAccountId", "That bank account is no longer in use.");
            return (acc.Id, null);
        }
        var first = await db.BankAccounts.AsNoTracking().Where(a => a.IsActive).OrderBy(a => a.Id).Select(a => (long?)a.Id).FirstOrDefaultAsync(ct)
                    ?? throw new BusinessRuleException("bankAccountId", "Add a bank account in Settings first.");
        return (first, null);
    }

    /// <summary>
    /// Where money paid out leaves from, for a payment by bank or card: a bank account, a debit card (its bank account), or a
    /// credit card (owed on the card until its bill is paid). Returns the books account and which bank account or card.
    /// </summary>
    public static async Task<(int Ledger, long? Bank, long? Card)> PayFromAsync(WorkshopDb db, long? bankAccountId, long? cardId, CancellationToken ct)
    {
        if (cardId is { } cid)
        {
            var card = await db.Cards.AsNoTracking().FirstOrDefaultAsync(c => c.Id == cid, ct) ?? throw new BusinessRuleException("cardId", "Choose the card.");
            if (!card.IsActive) throw new BusinessRuleException("cardId", "That card is no longer in use.");
            if (card.Kind == CardKind.Credit) return (Ledger.CreditCards, null, card.Id);
            return (Ledger.Bank, card.BankAccountId, card.Id);
        }
        var (bank, _) = await ResolveAsync(db, bankAccountId, null, ct);
        return (Ledger.Bank, bank, null);
    }

    /// <summary>What one bank account holds now, from the books.</summary>
    public static Task<decimal> BalanceAsync(WorkshopDb db, long bankAccountId, CancellationToken ct) =>
        db.JournalLines.Where(l => l.AccountCode == Ledger.Bank && l.BankAccountId == bankAccountId).SumAsync(l => l.Debit - l.Credit, ct);
}
