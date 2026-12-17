using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

/// <summary>One estimate line as the workshop sees it: where it stands with the assessor and which bill it is on.</summary>
public sealed record WorkLine(Estimate Estimate, EstimateLine Line, LineOutcome Outcome, long? Bill, string BillName, string Report);

/// <summary>A paint line and the panels it counts for the painter's pay.</summary>
public sealed record PaintLine(long LineId, int LineNo, string Description, long? Bill, string BillName, PanelWork? Work, decimal Panels, bool PanelsSet);

/// <summary>The panels painted for one bill and what the painter earns on them.</summary>
public sealed record BillPaint(long? Bill, string BillName, decimal Panels, decimal Amount);

public sealed record PaintLabour(decimal Rate, bool RateSet, IReadOnlyList<PaintLine> Lines, IReadOnlyList<BillPaint> Bills)
{
    public decimal Panels => Bills.Sum(b => b.Panels);
    public decimal Amount => Bills.Sum(b => b.Amount);
}

/// <summary>
/// The job's estimate lines with their bills, and the painter's pay worked out from them. The work order, the costing sheet and
/// the job's profit all read it from here, so they show the same panels and the same amounts.
/// </summary>
public static class JobWork
{
    public static Task<Job> LoadJobAsync(WorkshopDb db, long jobId, CancellationToken ct) =>
        db.Jobs.AsNoTracking().Include(j => j.Vehicle)
            .Include(j => j.Estimates).ThenInclude(e => e.Lines)
            .Include(j => j.Estimates).ThenInclude(e => e.Revisions).ThenInclude(r => r.Decisions)
            .Include(j => j.Estimates).ThenInclude(e => e.Revisions).ThenInclude(r => r.Groups)
            .AsSplitQuery().FirstOrDefaultAsync(j => j.Id == jobId, ct)!;

    public static IReadOnlyList<WorkLine> Lines(Job job, decimal defaultPercent)
    {
        var list = new List<WorkLine>();
        foreach (var e in job.Estimates.OrderBy(e => e.Number))
        {
            var bill = Bills.Of(job, e);
            var name = Bills.Name(job, bill);
            var byId = e.Lines.ToDictionary(l => l.Id);
            foreach (var o in EstimateService.BuildView(e, defaultPercent).Summary.Lines)
                list.Add(new WorkLine(e, byId[o.LineId], o, bill, name, EstimateService.ReportOf(e, o.LineId)));
        }
        return list;
    }

    /// <summary>A paint line counts as one panel, a touch-up as half, unless someone set its count on the work order.</summary>
    public static decimal DefaultPanels(PanelWork? work) => work == PanelWork.TouchUp ? 0.5m : 1m;

    public static async Task<PaintLabour> PaintAsync(WorkshopDb db, Job job, IReadOnlyList<WorkLine> lines, CancellationToken ct)
    {
        var garageRate = (await db.Profile.AsNoTracking().FirstOrDefaultAsync(ct))?.PaintRatePerPanel ?? 2500m;
        var counts = await db.PaintPanelCounts.AsNoTracking().Where(c => c.JobId == job.Id).ToDictionaryAsync(c => c.LineId, c => c.Panels, ct);
        return Paint(job, lines, garageRate, counts);
    }

    /// <summary>The painting sheet from loaded data: each paint line with its panels, and the panels and pay on each bill.</summary>
    public static PaintLabour Paint(Job job, IReadOnlyList<WorkLine> lines, decimal garageRate, IReadOnlyDictionary<long, decimal> counts)
    {
        var rate = job.PaintRatePerPanel ?? garageRate;
        var paint = lines.Where(l => l.Outcome.EffectiveSection == Section.Paint && !l.Outcome.State.IsOut())
            .OrderBy(l => l.Estimate.Number).ThenBy(l => l.Line.LineNo)
            .Select(l => new PaintLine(l.Line.Id, l.Line.LineNo, l.Line.Description, l.Bill, l.BillName, l.Line.PanelWork,
                counts.TryGetValue(l.Line.Id, out var n) ? n : DefaultPanels(l.Line.PanelWork), counts.ContainsKey(l.Line.Id)))
            .ToList();
        var order = Bills.ClaimHeads(job).Select((h, i) => (h.Id, i)).ToDictionary(x => x.Id, x => x.i);
        var bills = paint.GroupBy(p => p.Bill).Select(g => new BillPaint(g.Key, g.First().BillName, g.Sum(p => p.Panels), Money.Round(g.Sum(p => p.Panels) * rate)))
            .OrderBy(b => b.Bill is { } id ? order.GetValueOrDefault(id, 999) : 1000).ToList();
        return new PaintLabour(rate, job.PaintRatePerPanel is not null, paint, bills);
    }
}
