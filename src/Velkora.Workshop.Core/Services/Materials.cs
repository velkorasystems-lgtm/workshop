using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

/// <summary>One stores item from the costing sheet, charged to the customer at its selling price.</summary>
public sealed record MaterialCharge(long ItemId, string Item, string Unit, decimal Quantity, decimal Rate, decimal Amount);

/// <summary>
/// Work the customer pays for himself, billed the traditional garage way: the miscellaneous on his bill is what the costing
/// sheet shows was used, each stores item at its selling price. Every item needs a selling price; the bill waits until
/// each item used has one. Paint by colour code and outside charges are not billed here: paint is in the price per panel
/// and outside work is charged as a job expense. Used by the invoice, the readiness check and the job's finances.
/// </summary>
public static class Materials
{
    /// <summary>A job with no insurance claim on it at all: a personal or mechanical job.</summary>
    public static bool IsTraditional(Job job) => Bills.ClaimHeads(job).Count == 0 && job.JobType != JobType.Repaint;

    /// <summary>Stores items used on the job's costing sheet that have no selling price yet, by name.</summary>
    public static async Task<List<string>> UnpricedAsync(WorkshopDb db, long jobId, CancellationToken ct)
    {
        var ids = await db.CostSheetEntries.AsNoTracking().Where(e => e.JobId == jobId && e.Kind == CostRowKind.Stock && e.Quantity > 0)
            .Select(e => e.StockItemId ?? db.CostSheetRows.Where(r => r.Id == e.RowId).Select(r => r.StockItemId).FirstOrDefault()).Distinct().ToListAsync(ct);
        return await db.StockItems.AsNoTracking().Where(i => ids.Contains(i.Id) && (i.SellingPrice == null || i.SellingPrice <= 0))
            .OrderBy(i => i.Name).Select(i => i.Name).ToListAsync(ct);
    }

    public static async Task<Dictionary<long, List<MaterialCharge>>> LoadAsync(WorkshopDb db, IReadOnlyCollection<long> jobIds, CancellationToken ct)
    {
        var entries = await db.CostSheetEntries.AsNoTracking().Where(e => jobIds.Contains(e.JobId) && e.Kind == CostRowKind.Stock && e.Quantity > 0)
            .Select(e => new { e.JobId, e.Quantity, Item = e.StockItemId ?? db.CostSheetRows.Where(r => r.Id == e.RowId).Select(r => r.StockItemId).FirstOrDefault() })
            .ToListAsync(ct);
        var itemIds = entries.Where(e => e.Item != null).Select(e => e.Item!.Value).Distinct().ToList();
        var items = await db.StockItems.AsNoTracking().Where(i => itemIds.Contains(i.Id) && i.SellingPrice != null && i.SellingPrice > 0).ToDictionaryAsync(i => i.Id, ct);
        return entries.Where(e => e.Item is { } id && items.ContainsKey(id))
            .GroupBy(e => e.JobId)
            .ToDictionary(g => g.Key, g => g.GroupBy(e => e.Item!.Value).Select(x =>
            {
                var i = items[x.Key];
                var qty = Money.RoundQty(x.Sum(e => e.Quantity));
                return new MaterialCharge(i.Id, i.Name, i.Unit, qty, i.SellingPrice!.Value, Money.Round(qty * i.SellingPrice!.Value));
            }).Where(m => m.Amount > 0).OrderBy(m => m.Item).ToList());
    }
}
