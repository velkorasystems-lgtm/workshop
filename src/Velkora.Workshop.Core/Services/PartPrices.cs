using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

/// <summary>
/// The prices set for spare parts on work the customer pays for himself. Read by purchasing, the invoice and the job's
/// finances, so they always charge the same amount (see <see cref="EstimateCalculator.WithPartPrices"/>).
/// </summary>
public static class PartPrices
{
    public static async Task<Dictionary<long, PartPrice>> LoadAsync(WorkshopDb db, IReadOnlyCollection<long> jobIds, CancellationToken ct) =>
        await db.PartPurchases.AsNoTracking().Where(p => jobIds.Contains(p.JobId) && (p.SellingPrice != null || p.CustomerOwn))
            .ToDictionaryAsync(p => p.LineId, p => new PartPrice(p.SellingPrice, p.CustomerOwn), ct);
}
