using Microsoft.EntityFrameworkCore;
using Npgsql;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

public sealed record TextSuggestion(string Value, int Used);

/// <summary>
/// Offers what was typed before in the same box, after the first two letters, so the same names and descriptions are
/// spelled the same way every time. Only the boxes listed here can be asked for; each names its table, column and the
/// right needed to see it.
/// </summary>
public sealed class SuggestService(WorkshopDb db)
{
    private sealed record Source(string Table, string Column, Permission[] Need);

    private static readonly Permission[] AnyJob = [Permission.JobsView];
    private static readonly Permission[] Money = [Permission.ExpensesRecord, Permission.SupplierPay, Permission.MoneyView];

    private static readonly Dictionary<string, Source> Sources = new(StringComparer.Ordinal)
    {
        ["expense.description"] = new("expenses", "description", Money),
        ["expense.paidTo"] = new("expenses", "paid_to", Money),
        ["labour.description"] = new("labour_lines", "description", [Permission.CostSheetEnter, Permission.CostSheetLock]),
        ["salvage.description"] = new("salvage_items", "description", AnyJob),
        ["salvage.buyer"] = new("salvage_items", "buyer", AnyJob),
        ["assessor"] = new("revisions", "assessor_name", AnyJob),
        ["chequeBank"] = new("receipts", "cheque_bank", [Permission.ReceiptsRecord, Permission.MoneyView]),
        ["deductionReason"] = new("insurer_deductions", "reason", [Permission.ReceiptsRecord, Permission.MoneyView]),
        ["vehicle.make"] = new("vehicles", "make", AnyJob),
        ["vehicle.model"] = new("vehicles", "model", AnyJob),
        ["part.description"] = new("supplier_bill_lines", "description", [Permission.PurchasingEdit, Permission.StoresEdit, Permission.SupplierPay]),
        ["order.description"] = new("purchase_order_lines", "description", [Permission.PurchasingEdit]),
        ["priceShop"] = new("revision_decisions", "price_shop", [Permission.PurchasingEdit, Permission.RevisionsEdit]),
        ["customer.address"] = new("customers", "address", AnyJob),
        ["job.billTo"] = new("jobs", "bill_to", AnyJob),
        ["job.agent"] = new("jobs", "agent_name", AnyJob),
    };

    public static bool Knows(string field) => Sources.ContainsKey(field);

    public async Task<IReadOnlyList<TextSuggestion>> SuggestAsync(Actor actor, string field, string? q, CancellationToken ct = default)
    {
        if (!Sources.TryGetValue(field ?? "", out var src)) throw new BusinessRuleException("field", "Unknown box.");
        Permissions.RequireAny(actor, src.Need);
        var term = Text.Clean(q);
        if (term.Length < 2) return [];
        var esc = term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
        // Table and column come from the fixed list above, never from the request; the typed text goes in as parameters.
        var sql = $"""
            SELECT {src.Column} AS "Value", count(*)::int AS "Used"
            FROM {src.Table}
            WHERE {src.Column} ILIKE @any ESCAPE '\' AND {src.Column} <> ''
            GROUP BY {src.Column}
            ORDER BY ({src.Column} ILIKE @start ESCAPE '\') DESC, count(*) DESC, {src.Column}
            LIMIT 8
            """;
        return await db.Database.SqlQueryRaw<TextSuggestion>(sql,
                new NpgsqlParameter("any", $"%{esc}%"), new NpgsqlParameter("start", $"{esc}%"))
            .ToListAsync(ct);
    }
}
