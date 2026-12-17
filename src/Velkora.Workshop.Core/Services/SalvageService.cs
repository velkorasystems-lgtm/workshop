using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

public sealed record SalvageInput(string? Description, long? JobId, long? LineId, string? Note);
public sealed record SalvageSale(uint Version, decimal Price, string? Buyer, PayMethod PaidBy, DateOnly Date);
public sealed record SalvageClose(uint Version, string? Note);

public sealed record SalvageRow(long Id, uint Version, string Description, long? JobId, string JobNo, string Vehicle, string Note, SalvageStatus Status,
    decimal? SalePrice, string Buyer, PayMethod? PaidBy, DateOnly? ClosedOn, string CloseNote, DateTimeOffset CreatedAt, string AddedBy);

public sealed record SalvageView(IReadOnlyList<SalvageRow> Items, int InStock, decimal SoldThisMonth, bool CanAdd, bool CanSell, bool CanUndo);

/// <summary>
/// Old parts kept after repairs. Adding and scrapping is the store keeper's; a sale takes money, so it needs the right to
/// record receipts, and posts Cash or Bank against salvage income. The parts cost the garage nothing, so there is no stock
/// value to take off, and the income is never put on the job it came from.
/// </summary>
public sealed class SalvageService(WorkshopDb db, IClock clock)
{
    private static void RequireViewer(Actor a)
    {
        if (!Permissions.Has(a, Permission.StoresEdit) && !Permissions.Has(a, Permission.ReceiptsRecord) && !Permissions.Has(a, Permission.ProfitView))
            throw new ForbiddenException("You don't have permission to do this.");
    }

    public async Task<SalvageView> ListAsync(Actor actor, bool all, CancellationToken ct = default, long? jobId = null)
    {
        RequireViewer(actor);
        var q = db.Salvage.AsNoTracking();
        // The list shows what is in the yard, and what left it in the last 90 days unless everything is asked for.
        var since = LocalTime.Today(clock).AddDays(-90);
        if (jobId is { } jid) q = q.Where(s => s.JobId == jid);
        else if (!all) q = q.Where(s => s.Status == SalvageStatus.InStock || s.ClosedOn >= since);
        var items = await q.OrderBy(s => s.Status).ThenByDescending(s => s.CreatedAt).Take(1000).ToListAsync(ct);
        var jobIds = items.Where(i => i.JobId != null).Select(i => i.JobId!.Value).Distinct().ToList();
        var jobs = await db.Jobs.AsNoTracking().Where(j => jobIds.Contains(j.Id)).Include(j => j.Vehicle)
            .ToDictionaryAsync(j => j.Id, j => (j.JobNo, Vehicle: $"{j.Vehicle!.Province} {j.Vehicle.PlateNo}, {j.Vehicle.Make} {j.Vehicle.Model}".Trim()), ct);
        var userIds = items.Select(i => i.CreatedBy).Distinct().ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        var month = new DateOnly(LocalTime.Today(clock).Year, LocalTime.Today(clock).Month, 1);
        var sold = await db.Salvage.Where(s => s.Status == SalvageStatus.Sold && s.ClosedOn >= month).SumAsync(s => s.SalePrice ?? 0, ct);
        var inStock = await db.Salvage.CountAsync(s => s.Status == SalvageStatus.InStock, ct);
        return new SalvageView(items.Select(i =>
        {
            var j = i.JobId is { } id && jobs.TryGetValue(id, out var x) ? x : ("", "");
            return new SalvageRow(i.Id, i.Version, i.Description, i.JobId, j.Item1, j.Item2, i.Note, i.Status, i.SalePrice, i.Buyer, i.PaidBy, i.ClosedOn, i.CloseNote,
                i.CreatedAt, users.GetValueOrDefault(i.CreatedBy, ""));
        }).ToList(), inStock, sold,
            Permissions.Has(actor, Permission.StoresEdit), Permissions.Has(actor, Permission.ReceiptsRecord), Roles.IsTop(actor.Role));
    }

    public async Task<SalvageItem> AddAsync(Actor actor, SalvageInput r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.StoresEdit);
        var item = new SalvageItem
        {
            Description = Text.Required(r.Description, "description", "What the part is", 120),
            Note = Text.Optional(r.Note, "note", "Note", 200), CreatedAt = clock.Now, CreatedBy = actor.UserId,
        };
        if (r.JobId is { } jobId)
        {
            var job = await db.Jobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == jobId && j.DeletedAt == null, ct)
                      ?? throw new BusinessRuleException("jobId", "Choose the job the part came off.");
            item.JobId = job.Id;
            if (r.LineId is { } lineId)
            {
                if (!await db.EstimateLines.AnyAsync(l => l.Id == lineId && db.Estimates.Any(e => e.Id == l.EstimateId && e.JobId == jobId), ct))
                    throw new BusinessRuleException("lineId", "That line is not on this job. Reload the page.");
                if (await db.Salvage.AnyAsync(s => s.LineId == lineId, ct))
                    throw new BusinessRuleException("lineId", "This part is already in the salvage list.");
                item.LineId = lineId;
            }
        }
        else if (r.LineId is not null) throw new BusinessRuleException("lineId", "Choose the job first.");
        db.Salvage.Add(item);
        await db.SaveChangesAsync(ct);
        Audit.Add(db, clock, actor, "salvage_add", "salvage", item.Id, after: new { item.Description, item.JobId, item.LineId }, jobId: item.JobId);
        await db.SaveChangesAsync(ct);
        return item;
    }

    public async Task SellAsync(Actor actor, long id, SalvageSale r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.ReceiptsRecord);
        if (r.Price is <= 0 or > 10_000_000m) throw new BusinessRuleException("price", "Enter what the buyer paid.");
        if (r.PaidBy is not (PayMethod.Cash or PayMethod.Bank)) throw new BusinessRuleException("paidBy", "Salvage is sold for cash or a bank transfer.");
        var today = LocalTime.Today(clock);
        if (r.Date > today) throw new BusinessRuleException("date", "The sale date can't be in the future.");
        if (r.Date < today.AddDays(-60)) throw new BusinessRuleException("date", "The sale date is too far back. Enter a date in the last 60 days.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var item = await LockAsync(id, r.Version, ct);
        if (item.Status != SalvageStatus.InStock) throw new BusinessRuleException("status", "This part is no longer in the salvage stock.");
        item.Status = SalvageStatus.Sold;
        item.SalePrice = Money.Round(r.Price);
        item.Buyer = Text.Optional(r.Buyer, "buyer", "Buyer", 100);
        item.PaidBy = r.PaidBy;
        item.ClosedOn = r.Date;
        item.ClosedAt = clock.Now;
        item.ClosedBy = actor.UserId;
        // Garage income, not the job's: the entry carries no job.
        Ledger.Post(db, clock, actor, r.Date, $"Salvage sold: {item.Description}{(item.Buyer != "" ? $", {item.Buyer}" : "")}", "salvage_sale", item.Id, null,
            Ledger.Dr(r.PaidBy == PayMethod.Cash ? Ledger.Cash : Ledger.Bank, item.SalePrice.Value, bank: r.PaidBy == PayMethod.Cash ? null : (await BankService.ResolveAsync(db, null, null, ct)).Account), Ledger.Cr(Ledger.SalvageIncome, item.SalePrice.Value));
        Audit.Add(db, clock, actor, "salvage_sell", "salvage", item.Id, after: new { item.SalePrice, item.Buyer, item.PaidBy, item.ClosedOn }, jobId: item.JobId);
        await SaveAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task ScrapAsync(Actor actor, long id, SalvageClose r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.StoresEdit);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var item = await LockAsync(id, r.Version, ct);
        if (item.Status != SalvageStatus.InStock) throw new BusinessRuleException("status", "This part is no longer in the salvage stock.");
        item.Status = SalvageStatus.Scrapped;
        item.CloseNote = Text.Optional(r.Note, "note", "Note", 200);
        item.ClosedOn = LocalTime.Today(clock);
        item.ClosedAt = clock.Now;
        item.ClosedBy = actor.UserId;
        Audit.Add(db, clock, actor, "salvage_scrap", "salvage", item.Id, after: new { item.CloseNote }, jobId: item.JobId);
        await SaveAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>The owner puts a part back in stock. A sale is reversed in the books, never deleted.</summary>
    public async Task UndoAsync(Actor actor, long id, SalvageClose r, CancellationToken ct = default)
    {
        if (!Roles.IsTop(actor.Role)) throw new ForbiddenException("Only the owner can undo a salvage sale or scrap.");
        var why = Text.Required(r.Note, "note", "Why it is undone", 200);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var item = await LockAsync(id, r.Version, ct);
        if (item.Status == SalvageStatus.InStock) throw new BusinessRuleException("status", "This part is already in stock.");
        var before = new { item.Status, item.SalePrice, item.Buyer, item.ClosedOn };
        if (item.Status == SalvageStatus.Sold)
        {
            var entries = await db.Journal.Include(e => e.Lines).AsNoTracking().Where(e => e.Source == "salvage_sale" && e.SourceId == item.Id).ToListAsync(ct);
            var ids = entries.Select(e => e.Id).ToList();
            var undone = await db.Journal.Where(e => e.Source == "reversal" && ids.Contains(e.SourceId)).Select(e => e.SourceId).ToListAsync(ct);
            foreach (var e in entries.Where(e => !undone.Contains(e.Id)))
                Ledger.Post(db, clock, actor, LocalTime.Today(clock), $"Reversal: {e.Memo}", "reversal", e.Id, null,
                    e.Lines.Select(l => new Ledger.Leg(l.AccountCode, l.Credit, l.Debit, l.SupplierId, l.BankAccountId, l.CardId)).ToArray());
        }
        item.Status = SalvageStatus.InStock;
        item.SalePrice = null;
        item.Buyer = "";
        item.PaidBy = null;
        item.ClosedOn = null;
        item.ClosedAt = null;
        item.ClosedBy = null;
        item.CloseNote = "";
        Audit.Add(db, clock, actor, "salvage_undo", "salvage", item.Id, before, new { reason = why }, jobId: item.JobId);
        await SaveAsync(ct);
        await tx.CommitAsync(ct);
    }

    private async Task<SalvageItem> LockAsync(long id, uint version, CancellationToken ct)
    {
        var item = await db.Salvage.FromSqlInterpolated($"SELECT *, xmin FROM salvage_items WHERE id = {id} FOR UPDATE").FirstOrDefaultAsync(ct)
                   ?? throw new NotFoundException("Salvage part not found.");
        if (item.Version != version) throw new ConflictException("Someone else changed this part. Reload the list.");
        return item;
    }

    private async Task SaveAsync(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("Someone else changed this part. Reload the list."); }
    }
}
