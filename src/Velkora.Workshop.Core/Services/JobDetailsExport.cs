using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

/// <summary>
/// The garage's monthly workbook in its own layout: the JOB DETAILS sheet (one row per job, columns in the garage's order),
/// the Re-Paint Jobs sheet and the EXP sheet of running expenses. Every figure is a value taken from
/// <see cref="JobFinanceService"/> and the expense records, never worked out again with spreadsheet formulas, so the
/// workbook matches the Finance screen. Only the totals row uses SUM.
/// </summary>
public sealed class JobDetailsExport(WorkshopDb db)
{
    private const string Money = "#,##0.00";

    public async Task<byte[]> BuildAsync(Actor actor, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.ProfitView);
        var finance = new JobFinanceService(db);
        var jobs = await finance.ForPeriodAsync(actor, from, to, repaints: false, ct);
        var repaints = await finance.ForPeriodAsync(actor, from, to, repaints: true, ct);
        var originals = await db.Jobs.AsNoTracking().Where(j => j.RepaintOfJobId != null).Select(j => new { j.Id, Of = j.RepaintOfJobId }).ToListAsync(ct);
        var jobNos = await db.Jobs.AsNoTracking().Where(j => originals.Select(o => o.Of).Contains(j.Id)).ToDictionaryAsync(j => j.Id, j => j.JobNo, ct);
        var garage = (await db.Profile.AsNoTracking().FirstOrDefaultAsync(ct))?.Name ?? "";
        var initials = string.Concat(garage.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpperInvariant(w[0])));
        if (initials.Length == 0) initials = "Cost";

        using var wb = new XLWorkbook();
        var title = $"{from:d MMM yyyy} to {to:d MMM yyyy}";
        Sheet(wb.AddWorksheet("JOB DETAILS"), $"JOB DETAILS, {title}", jobs, initials, null);
        Sheet(wb.AddWorksheet("Re-Paint Jobs"), $"RE-PAINT JOBS, {title}", repaints, initials,
            id => originals.FirstOrDefault(o => o.Id == id)?.Of is { } of ? jobNos.GetValueOrDefault(of, "") : "");
        await ExpensesSheet(wb.AddWorksheet("EXP"), from, to, ct);
        using var ms = new MemoryStream();
        wb.SaveAs(ms);
        return ms.ToArray();
    }

    private static void Sheet(IXLWorksheet ws, string title, IReadOnlyList<JobFinance> rows, string initials, Func<long, string>? referOf)
    {
        // The repaint sheet has the garage's extra "Refer Job No" column after the job number; everything else moves one right.
        var shift = referOf is null ? 0 : 1;
        int C(int col) => col <= 1 ? col : col + shift;
        ws.Cell(1, 1).Value = title;
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 13;

        void Head(int col, string text, int rows = 3, int cols = 1, int row = 2)
        {
            var r = ws.Range(row, C(col), row + rows - 1, C(col) + cols - 1);
            if (rows > 1 || cols > 1) r.Merge();
            r.FirstCell().Value = text;
        }
        Head(1, "Job Number");
        if (referOf is not null) { var r = ws.Range(2, 2, 4, 2); r.Merge(); r.FirstCell().Value = "Refer Job No"; }
        Head(2, "IN Date"); Head(3, "Vehicle Number"); Head(4, "Model"); Head(5, "Insurance Company"); Head(6, "OUT Date");
        Head(7, "Labour Cost & Profit", rows: 1, cols: 15);
        Head(7, "Denter", rows: 2, row: 3);
        Head(8, "Approved For Denting", rows: 1, cols: 3, row: 3);
        ws.Cell(4, C(8)).Value = "Insurance"; ws.Cell(4, C(9)).Value = "Insurance Other Consumable"; ws.Cell(4, C(10)).Value = "Personal";
        Head(11, "Cost", rows: 2, row: 3);
        Head(12, "Painter", rows: 2, row: 3);
        Head(13, "Approved For Painting", rows: 1, cols: 2, row: 3);
        ws.Cell(4, C(13)).Value = "Insurance"; ws.Cell(4, C(14)).Value = "Personal";
        Head(15, "Panel Qty", rows: 2, row: 3);
        Head(16, "Cost", rows: 2, row: 3);
        Head(17, "Insurance Other Consumable Cost", rows: 2, row: 3);
        Head(18, "Paint & Consumables (Material Cost)", rows: 2, row: 3);
        Head(19, "Total Labour Cost", rows: 2, row: 3);
        Head(20, "Total Approved Amount", rows: 2, row: 3);
        Head(21, "Profit of Labour and Consumables", rows: 2, row: 3);
        Head(22, "Spare Parts Cost & Profit", rows: 1, cols: 3);
        Head(22, "Insurance / Non", rows: 2, row: 3);
        Head(23, initials, rows: 2, row: 3);
        Head(24, "Profit of Spare Parts", rows: 2, row: 3);
        Head(25, "Total Profit of Job");
        Head(26, "Denting & Painting Commission");
        Head(27, "S/P Commission");
        Head(28, "Commission Person");
        Head(29, "Total Commission");
        Head(30, "Insurance Full Payment");
        Head(31, "Personal Full Payment");
        Head(32, "Total Job Value");
        Head(33, "Cash Income");
        Head(34, "Cheque Income");
        Head(35, "Bank Deposit Income");
        Head(36, "Full Payment");
        Head(37, "Customer Discount");
        Head(38, "Outstanding");
        Head(39, "Job Status");
        Head(40, "REMARK");
        // Added after the garage's own columns, so their order is kept: mechanical work, which the old sheet had no place for.
        Head(41, "Approved Mechanical");
        Head(42, "Mechanical Labour Cost");
        var last = C(42);
        var head = ws.Range(2, 1, 4, last);
        head.Style.Font.Bold = true;
        head.Style.Alignment.WrapText = true;
        head.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        head.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        head.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8F2DC");
        head.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
        head.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;

        var row = 5;
        foreach (var f in rows)
        {
            void V(int col, object? v)
            {
                var cell = ws.Cell(row, C(col));
                switch (v)
                {
                    case null: break;
                    case decimal d: cell.Value = d; cell.Style.NumberFormat.Format = Money; break;
                    case int i: cell.Value = i; break;
                    case DateTime t: cell.Value = t; cell.Style.DateFormat.Format = "dd/mm/yyyy"; break;
                    default: cell.Value = v.ToString(); break;
                }
            }
            DateTime Local(DateTimeOffset t) => LocalTime.ToLocal(t).DateTime.Date;
            V(1, f.JobNo);
            if (referOf is not null) ws.Cell(row, 2).Value = referOf(f.JobId);
            V(2, Local(f.InAt)); V(3, $"{f.Province} {f.PlateNo}".Trim()); V(4, $"{f.Make} {f.Model}".Trim());
            V(5, f.Insurers.Length > 0 ? f.Insurers : "Non"); V(6, f.OutAt is { } o ? Local(o) : null);
            V(7, f.Denters); V(8, f.DentingInsurance); V(9, f.ConsumablesInsurance); V(10, f.DentingPersonal); V(11, f.DentingLabour);
            V(12, f.Painters); V(13, f.PaintingInsurance); V(14, f.PaintingPersonal); V(15, f.PaintedPanels); V(16, f.PaintingLabour);
            V(17, f.ConsumablesCost); V(18, f.PaintMaterials + f.DentingMaterials); V(19, f.LabourTotal);
            var approvedLabour = f.DentingInsurance + f.ConsumablesInsurance + f.DentingPersonal + f.PaintingInsurance + f.PaintingPersonal + f.MechanicalApproved;
            V(20, approvedLabour); V(21, f.LabourMargin);
            V(22, f.PartsApproved); V(23, f.PartsCost); V(24, f.PartsMargin);
            V(25, f.Profit);
            V(28, f.CommissionTo); V(29, f.Commission);
            V(30, f.ApprovedInsurer); V(31, f.ApprovedCustomer + f.Charges); V(32, f.ApprovedTotal + f.Charges);
            V(33, f.ReceivedCash); V(34, f.ReceivedCheque); V(35, f.ReceivedBank); V(36, f.Received);
            V(37, f.Discounts); V(38, f.Outstanding);
            V(39, f.Status switch { JobStatus.Closed or JobStatus.Completed => "COMPLETE", JobStatus.Cancelled => "CANCELLED", _ => f.Stage.ToUpperInvariant() });
            var remark = new List<string>();
            if (f.TouchUps > 0) remark.Add($"{f.TouchUps} touch-up panel{(f.TouchUps == 1 ? "" : "s")}");
            if (f.WorkBeforeApproval) remark.Add("work before approval");
            if (f.PendingLines > 0) remark.Add($"{f.PendingLines} lines with the assessor");
            if (f.RepaintJobs.Count > 0) remark.Add($"repainted under {string.Join(", ", f.RepaintJobs)} (loss {f.RepaintLoss:N2})");
            if (f.Deductions > 0) remark.Add($"insurer deducted {f.Deductions:N2}");
            if (f.JobExpenses > 0) remark.Add($"job expenses {f.JobExpenses:N2}");
            if (f.RevenueIsEstimate) remark.Add("not billed yet, profit on approved amounts");
            V(40, string.Join("; ", remark));
            V(41, f.MechanicalApproved); V(42, f.MechanicalLabour);
            row++;
        }
        if (rows.Count > 0)
        {
            ws.Cell(row, 1).Value = "Total";
            ws.Cell(row, 1).Style.Font.Bold = true;
            foreach (var col in new[] { 8, 9, 10, 11, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 41, 42 })
            {
                var c = ws.Cell(row, C(col));
                c.FormulaA1 = $"SUM({ws.Cell(5, C(col)).Address}:{ws.Cell(row - 1, C(col)).Address})";
                c.Style.Font.Bold = true;
                if (col != 15) c.Style.NumberFormat.Format = Money;
            }
            var body = ws.Range(5, 1, row, last);
            body.Style.Border.InsideBorder = XLBorderStyleValues.Hair;
            body.Style.Border.OutsideBorder = XLBorderStyleValues.Thin;
        }
        else ws.Cell(5, 1).Value = "No jobs in this period.";
        ws.Columns(1, last).Width = 14;
        ws.Column(C(40)).Width = 40;
        ws.Row(4).Height = 45;
        ws.SheetView.Freeze(4, 1);
    }

    private async Task ExpensesSheet(IXLWorksheet ws, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var cats = MoneyService.Categories;
        var rows = await db.Expenses.AsNoTracking().Where(e => e.Kind == ExpenseKind.Expense && e.Date >= from && e.Date <= to)
            .OrderBy(e => e.Date).ThenBy(e => e.Id).ToListAsync(ct);
        var jobNos = await db.Jobs.AsNoTracking().Where(j => rows.Select(r => r.JobId).Contains(j.Id)).ToDictionaryAsync(j => j.Id, j => j.JobNo, ct);
        ws.Range(1, 1, 2, 1).Merge().FirstCell().Value = "DATE";
        ws.Range(1, 2, 2, 2).Merge().FirstCell().Value = "DESCRIPTION";
        ws.Range(1, 3, 1, 2 + cats.Length).Merge().FirstCell().Value = "ANALYSIS OF PAYMENTS";
        for (var i = 0; i < cats.Length; i++) ws.Cell(2, 3 + i).Value = cats[i];
        ws.Range(1, 3 + cats.Length, 2, 3 + cats.Length).Merge().FirstCell().Value = "JOB";
        var head = ws.Range(1, 1, 2, 3 + cats.Length);
        head.Style.Font.Bold = true;
        head.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        head.Style.Alignment.WrapText = true;
        head.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8F2DC");
        var row = 3;
        foreach (var e in rows)
        {
            ws.Cell(row, 1).Value = e.Date.ToDateTime(TimeOnly.MinValue);
            ws.Cell(row, 1).Style.DateFormat.Format = "dd/mm/yyyy";
            ws.Cell(row, 2).Value = e.PaidTo.Length > 0 ? $"{e.Description} ({e.PaidTo})" : e.Description;
            var col = Array.IndexOf(cats, e.Category);
            var cell = ws.Cell(row, 3 + (col < 0 ? cats.Length - 1 : col));
            cell.Value = e.Amount;
            cell.Style.NumberFormat.Format = Money;
            if (e.JobId is { } j) ws.Cell(row, 3 + cats.Length).Value = jobNos.GetValueOrDefault(j, "");
            row++;
        }
        if (rows.Count == 0) { ws.Cell(3, 2).Value = "No expenses in this period."; return; }
        ws.Cell(row, 2).Value = "Total";
        ws.Cell(row, 2).Style.Font.Bold = true;
        for (var i = 0; i < cats.Length; i++)
        {
            var c = ws.Cell(row, 3 + i);
            c.FormulaA1 = $"SUM({ws.Cell(3, 3 + i).Address}:{ws.Cell(row - 1, 3 + i).Address})";
            c.Style.Font.Bold = true;
            c.Style.NumberFormat.Format = Money;
        }
        ws.Column(1).Width = 12;
        ws.Column(2).Width = 40;
        ws.Columns(3, 3 + cats.Length).Width = 15;
        ws.SheetView.Freeze(2, 2);
    }
}
