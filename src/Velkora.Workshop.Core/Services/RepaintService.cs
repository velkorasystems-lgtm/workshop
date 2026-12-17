using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

public sealed record RepaintItemQty(long ItemId, decimal Quantity);
public sealed record RepaintSave(uint? Version, IReadOnlyList<RepaintItemQty> Items, string? Note);
public sealed record RepaintDecide(uint Version, decimal Amount);
public sealed record RepaintClose(uint Version);

public sealed record RepaintLineView(long ItemId, string Name, StockCategory Category, string Unit, decimal Quantity, decimal Value, decimal AvgCost, decimal InStock);
public sealed record RepaintMixView(string ColourCode, string ColourName, decimal Grams, decimal Value);
public sealed record RepaintPainter(long EmployeeId, string Name, decimal SharePercent, decimal? Amount, decimal Recovered, bool WrittenOff);
public sealed record RepaintSheetView(long JobId, string JobNo, uint? Version, long? OriginalJobId, string OriginalJobNo, string Reason,
    IReadOnlyList<RepaintLineView> Lines, IReadOnlyList<RepaintMixView> Mixed, decimal MaterialCost, DateTimeOffset? SavedAt, string SavedBy, string Note,
    decimal? Deduction, DateTimeOffset? DecidedAt, string DecidedBy, IReadOnlyList<RepaintPainter> Painters,
    bool CanSave, bool CanDecide, bool CanWriteOff, IReadOnlyList<string>? Panels = null, BodyType BodyType = BodyType.Sedan, JobStatus Status = JobStatus.Open);
public sealed record RepaintRow(long JobId, string JobNo, long? OriginalJobId, string OriginalJobNo, string Province, string PlateNo, string Vehicle,
    DateTimeOffset OpenedAt, string Reason, JobStatus Status, decimal MaterialCost, decimal? Deduction, decimal Recovered, string Painters, bool Saved, bool Decided);
public sealed record RepaintList(IReadOnlyList<RepaintRow> Rows, decimal MaterialCost, decimal Deducted, decimal Recovered, decimal Loss);

/// <summary>
/// Repaints: paint work done again at the garage's cost. The accountant types the repaint costing sheet and saving it
/// takes the items out of stores. The workshop manager or owner then decides how much of the material cost the painters
/// of the first job bear; it is split by their shares on that job and taken from their pay. The painter is not paid for
/// the repaint itself.
/// </summary>
public sealed class RepaintService(WorkshopDb db, IClock clock)
{
    private static readonly MovementType[] Used = [MovementType.Issue, MovementType.Return, MovementType.PaintMix];

    private static bool CanDecide(Actor a) => Permissions.Has(a, Permission.JobAmountsSet) || Roles.IsTop(a.Role);

    private static void RequireViewer(Actor a)
    {
        if (!Permissions.Has(a, Permission.CostSheetEnter) && !CanDecide(a) && !Permissions.Has(a, Permission.ProfitView))
            throw new ForbiddenException("You don't have permission to do this.");
    }

    private async Task<Job> RepaintJobAsync(long jobId, CancellationToken ct)
    {
        var job = await db.Jobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == jobId && j.DeletedAt == null, ct) ?? throw new NotFoundException("Job not found.");
        if (job.JobType != JobType.Repaint) throw new BusinessRuleException("job", "This is not a repaint job.");
        return job;
    }

    /// <summary>Material cost of a job so far: what stores issued less returns, and the paint mixed for it.</summary>
    private Task<decimal> CostAsync(long jobId, CancellationToken ct) =>
        db.StockMovements.Where(m => m.JobId == jobId && Used.Contains(m.Type)).SumAsync(m => -m.Value, ct);

    private async Task<List<(long EmployeeId, string Name, decimal Share)>> PaintersAsync(long? originalJobId, CancellationToken ct)
    {
        if (originalJobId is null) return [];
        var list = await db.WorkSections.AsNoTracking().Where(s => s.JobId == originalJobId && s.Section == WorkSection.Painting)
            .SelectMany(s => s.Assignments).Join(db.Employees, a => a.EmployeeId, e => e.Id, (a, e) => new { a.EmployeeId, e.Name, a.SharePercent })
            .OrderByDescending(x => x.SharePercent).ThenBy(x => x.EmployeeId).ToListAsync(ct);
        // One painter alone carries all of it, whatever share was written.
        return list.Select(x => (x.EmployeeId, x.Name, list.Count == 1 ? 100m : x.SharePercent)).ToList();
    }

    public async Task<RepaintSheetView> GetAsync(Actor actor, long jobId, CancellationToken ct = default)
    {
        RequireViewer(actor);
        var job = await RepaintJobAsync(jobId, ct);
        var sheet = await db.RepaintSheets.AsNoTracking().FirstOrDefaultAsync(s => s.JobId == jobId, ct);
        var original = job.RepaintOfJobId is { } oid ? await db.Jobs.AsNoTracking().Where(j => j.Id == oid).Select(j => j.JobNo).FirstOrDefaultAsync(ct) : null;
        var moves = await db.StockMovements.AsNoTracking().Where(m => m.JobId == jobId && (m.Type == MovementType.Issue || m.Type == MovementType.Return)).ToListAsync(ct);
        var net = moves.GroupBy(m => m.ItemId).Select(g => (ItemId: g.Key, Qty: -g.Sum(m => m.Quantity), Value: -g.Sum(m => m.Value))).Where(x => x.Qty != 0).ToList();
        var ids = net.Select(n => n.ItemId).ToList();
        var items = await db.StockItems.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var mixes = await db.PaintMixes.AsNoTracking().Where(m => m.JobId == jobId).ToListAsync(ct);
        var mixValue = await db.StockMovements.AsNoTracking().Where(m => m.JobId == jobId && m.Type == MovementType.PaintMix).SumAsync(m => -m.Value, ct);
        var deductions = await db.WorkerDeductions.AsNoTracking().Where(d => d.RepaintJobId == jobId).ToListAsync(ct);
        var painters = await PaintersAsync(job.RepaintOfJobId, ct);
        var userIds = new[] { sheet?.SavedBy, sheet?.DecidedBy }.Where(x => x != null).Select(x => x!.Value).ToList();
        var users = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        var names = await db.Employees.AsNoTracking().ToDictionaryAsync(e => e.Id, e => e.Name, ct);

        // Painters as decided, or the first job's painters while nothing is decided yet.
        var people = deductions.Count > 0
            ? deductions.Select(d => new RepaintPainter(d.EmployeeId, names.GetValueOrDefault(d.EmployeeId, ""), painters.FirstOrDefault(p => p.EmployeeId == d.EmployeeId).Share,
                d.Amount, d.Recovered, d.WrittenOffAt != null)).ToList()
            : painters.Select(p => new RepaintPainter(p.EmployeeId, p.Name, p.Share, null, 0, false)).ToList();
        var decided = sheet?.DecidedAt != null;
        var mixedValue = mixes.GroupBy(m => PaintService.ColourKey(m.ColourCode)).Select(g => new RepaintMixView(g.First().ColourCode, g.First().ColourName, g.Sum(m => m.Grams), 0)).ToList();
        // The value of each colour, shared by grams, adds up to what the mixing took out of stock.
        var mixParts = Money.Allocate(mixValue, mixedValue.Select(m => m.Grams).ToList());
        mixedValue = mixedValue.Select((m, i) => m with { Value = mixParts[i] }).ToList();
        return new RepaintSheetView(job.Id, job.JobNo, sheet?.Version, job.RepaintOfJobId, original ?? "", job.Notes,
            net.Select(n => items[n.ItemId]).Zip(net, (i, n) => new RepaintLineView(i.Id, i.Name, i.Category, i.Unit, n.Qty, n.Value, i.AvgCost, i.QtyOnHand))
                .OrderBy(l => l.Category).ThenBy(l => l.Name).ToList(),
            mixedValue, sheet?.MaterialCost ?? await CostAsync(jobId, ct), sheet?.SavedAt, sheet?.SavedBy is { } sb ? users.GetValueOrDefault(sb, "") : "", sheet?.Note ?? "",
            sheet?.Deduction, sheet?.DecidedAt, sheet?.DecidedBy is { } db2 ? users.GetValueOrDefault(db2, "") : "", people,
            !decided && job.Status != JobStatus.Cancelled && Permissions.Has(actor, Permission.CostSheetEnter),
            !decided && sheet?.SavedAt != null && CanDecide(actor),
            decided && Roles.IsTop(actor.Role) && deductions.Any(d => d.WrittenOffAt == null && d.Recovered < d.Amount),
            await db.PanelMarks.AsNoTracking().Where(p => p.JobId == jobId).OrderBy(p => p.Id).Select(p => p.PanelId).ToListAsync(ct), job.BodyType, job.Status);
    }

    /// <summary>
    /// Saves the sheet: each item's quantity is what the repaint used in all. Stock moves to match, out for more and back
    /// in for less, so saving again corrects it. Items not listed are left as they are.
    /// </summary>
    public async Task SaveAsync(Actor actor, long jobId, RepaintSave r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.CostSheetEnter);
        if (r.Items.Select(i => i.ItemId).Distinct().Count() != r.Items.Count) throw new BusinessRuleException("items", "An item is listed twice.");
        if (r.Items.Any(i => i.Quantity is < 0 or > 100_000m)) throw new BusinessRuleException("items", "Enter the quantity used, from 0.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var job = await db.Jobs.FromSqlInterpolated($"SELECT *, xmin FROM jobs WHERE id = {jobId} FOR UPDATE").AsNoTracking().FirstOrDefaultAsync(ct)
                  ?? throw new NotFoundException("Job not found.");
        if (job.JobType != JobType.Repaint || job.DeletedAt != null) throw new BusinessRuleException("job", "This is not a repaint job.");
        if (job.Status == JobStatus.Cancelled) throw new BusinessRuleException("job", "This repaint was cancelled.");
        var sheet = await db.RepaintSheets.FirstOrDefaultAsync(s => s.JobId == jobId, ct);
        if (sheet is not null && r.Version != sheet.Version) throw new ConflictException("Someone else saved this sheet. Reload it and try again.");
        if (sheet?.DecidedAt != null) throw new BusinessRuleException("sheet", "The painters' share is decided, so the sheet is closed.");
        if (sheet is null) db.RepaintSheets.Add(sheet = new RepaintSheet { JobId = jobId });

        var net = await db.StockMovements.Where(m => m.JobId == jobId && (m.Type == MovementType.Issue || m.Type == MovementType.Return))
            .GroupBy(m => m.ItemId).Select(g => new { g.Key, Qty = -g.Sum(m => m.Quantity) }).ToDictionaryAsync(x => x.Key, x => x.Qty, ct);
        var changes = r.Items.Select(i => (i.ItemId, Diff: Money.RoundQty(i.Quantity) - net.GetValueOrDefault(i.ItemId))).Where(x => x.Diff != 0).ToList();
        var stock = changes.Count > 0 ? await Stock.LockAsync(db, changes.Select(c => c.ItemId), ct) : [];
        foreach (var (itemId, diff) in changes.OrderBy(c => c.ItemId))
        {
            var item = stock[itemId];
            var m = Stock.Move(db, clock, actor, item, diff > 0 ? MovementType.Issue : MovementType.Return, -diff, null, jobId, WorkSection.Painting,
                $"{job.JobNo} repaint sheet", "From the repaint costing sheet");
            await db.SaveChangesAsync(ct);
            if (diff > 0 && -m.Value > 0)
                Ledger.Post(db, clock, actor, LocalTime.Today(clock), $"Repaint sheet, {item.Name}, {job.JobNo}", "stock_movement", m.Id, jobId,
                    Ledger.Dr(Ledger.MaterialsCost, -m.Value), Ledger.Cr(Ledger.Stock, -m.Value));
            else if (diff < 0 && m.Value > 0)
                Ledger.Post(db, clock, actor, LocalTime.Today(clock), $"Back from the repaint sheet, {item.Name}, {job.JobNo}", "stock_movement", m.Id, jobId,
                    Ledger.Dr(Ledger.Stock, m.Value), Ledger.Cr(Ledger.MaterialsCost, m.Value));
        }
        await db.SaveChangesAsync(ct);
        sheet.SavedAt = clock.Now;
        sheet.SavedBy = actor.UserId;
        sheet.Note = Text.Optional(r.Note, "note", "Note", 300);
        sheet.MaterialCost = await CostAsync(jobId, ct);
        Audit.Add(db, clock, actor, "repaint_sheet", "job", jobId, after: new { items = r.Items, changes = changes.Count, sheet.MaterialCost }, jobId: jobId);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("Someone else saved this sheet. Reload it and try again."); }
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// The workshop manager or owner decides how much of the material cost the first job's painters bear, from nothing
    /// to all of it. It is split by their shares and taken from what they are owed; the rest from their next pay.
    /// </summary>
    public async Task DecideAsync(Actor actor, long jobId, RepaintDecide r, CancellationToken ct = default)
    {
        if (!CanDecide(actor)) throw new ForbiddenException("Only the workshop manager or the owner decides what the painters bear.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var job = await RepaintJobAsync(jobId, ct);
        var sheet = await db.RepaintSheets.FromSqlInterpolated($"SELECT *, xmin FROM repaint_sheets WHERE job_id = {jobId} FOR UPDATE").FirstOrDefaultAsync(ct)
                    ?? throw new BusinessRuleException("sheet", "The accountant enters the repaint costing sheet first.");
        if (sheet.Version != r.Version) throw new ConflictException("The sheet has just changed. Reload it and try again.");
        if (sheet.SavedAt is null) throw new BusinessRuleException("sheet", "The accountant enters the repaint costing sheet first.");
        if (sheet.DecidedAt != null) throw new BusinessRuleException("sheet", "This is already decided.");
        var cost = await CostAsync(jobId, ct);
        var amount = Money.Round(r.Amount);
        if (amount < 0 || amount > cost) throw new BusinessRuleException("amount", $"Enter an amount from 0 to the material cost, {cost:N2}.");
        var painters = await PaintersAsync(job.RepaintOfJobId, ct);
        if (amount > 0 && painters.Count == 0)
            throw new BusinessRuleException("amount", "Nobody is on the painting section of the first job. Put the painter on its work order first.");
        var shares = amount > 0 ? Money.Allocate(amount, painters.Select(p => p.Share).ToList()) : [];
        var made = new List<WorkerDeduction>();
        for (var i = 0; i < shares.Count; i++)
            if (shares[i] > 0)
                made.Add(new WorkerDeduction { EmployeeId = painters[i].EmployeeId, RepaintJobId = jobId, Amount = shares[i], At = clock.Now, By = actor.UserId });
        db.WorkerDeductions.AddRange(made);
        sheet.MaterialCost = cost;
        sheet.Deduction = amount;
        sheet.DecidedAt = clock.Now;
        sheet.DecidedBy = actor.UserId;
        Audit.Add(db, clock, actor, "repaint_deduction", "job", jobId, after: new { cost, amount, painters = made.Select(m => new { m.EmployeeId, m.Amount }) }, jobId: job.RepaintOfJobId ?? jobId);
        await db.SaveChangesAsync(ct);
        foreach (var e in made.Select(m => m.EmployeeId).Distinct()) await WorkerDeductions.ApplyAsync(db, clock, actor, e, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>The owner lets off what is still to come from the painters on this repaint. What came off stays off.</summary>
    public async Task WriteOffAsync(Actor actor, long jobId, RepaintClose r, CancellationToken ct = default)
    {
        if (!Roles.IsTop(actor.Role)) throw new ForbiddenException("Only the owner can let off the rest.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var sheet = await db.RepaintSheets.FromSqlInterpolated($"SELECT *, xmin FROM repaint_sheets WHERE job_id = {jobId} FOR UPDATE").FirstOrDefaultAsync(ct)
                    ?? throw new NotFoundException("Repaint sheet not found.");
        if (sheet.Version != r.Version) throw new ConflictException("The sheet has just changed. Reload it and try again.");
        var open = await db.WorkerDeductions.FromSqlInterpolated($"SELECT * FROM worker_deductions WHERE repaint_job_id = {jobId} AND written_off_at IS NULL AND recovered < amount FOR UPDATE").ToListAsync(ct);
        if (open.Count == 0) throw new BusinessRuleException("sheet", "Nothing is left to come off.");
        foreach (var d in open) d.WrittenOffAt = clock.Now;
        Audit.Add(db, clock, actor, "repaint_write_off", "job", jobId, after: new { rest = open.Sum(d => d.Amount - d.Recovered) }, jobId: jobId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<RepaintList> ListAsync(Actor actor, CancellationToken ct = default)
    {
        RequireViewer(actor);
        var jobs = await db.Jobs.AsNoTracking().Include(j => j.Vehicle).Where(j => j.JobType == JobType.Repaint && j.DeletedAt == null)
            .OrderByDescending(j => j.VehicleInAt).Take(500).ToListAsync(ct);
        var ids = jobs.Select(j => j.Id).ToList();
        var originals = jobs.Where(j => j.RepaintOfJobId != null).Select(j => j.RepaintOfJobId!.Value).Distinct().ToList();
        var nos = await db.Jobs.AsNoTracking().Where(j => originals.Contains(j.Id)).ToDictionaryAsync(j => j.Id, j => j.JobNo, ct);
        var sheets = await db.RepaintSheets.AsNoTracking().Where(s => ids.Contains(s.JobId)).ToDictionaryAsync(s => s.JobId, ct);
        var cost = await db.StockMovements.AsNoTracking().Where(m => m.JobId != null && ids.Contains(m.JobId.Value) && Used.Contains(m.Type))
            .GroupBy(m => m.JobId!.Value).Select(g => new { g.Key, V = -g.Sum(m => m.Value) }).ToDictionaryAsync(x => x.Key, x => x.V, ct);
        var deds = await db.WorkerDeductions.AsNoTracking().Where(d => ids.Contains(d.RepaintJobId)).ToListAsync(ct);
        var names = await db.Employees.AsNoTracking().ToDictionaryAsync(e => e.Id, e => e.Name, ct);
        var painting = await db.WorkSections.AsNoTracking().Where(s => originals.Contains(s.JobId) && s.Section == WorkSection.Painting)
            .SelectMany(s => s.Assignments.Select(a => new { s.JobId, a.EmployeeId })).ToListAsync(ct);
        var rows = jobs.Select(j =>
        {
            var sh = sheets.GetValueOrDefault(j.Id);
            var mine = deds.Where(d => d.RepaintJobId == j.Id).ToList();
            var who = mine.Count > 0 ? mine.Select(d => names.GetValueOrDefault(d.EmployeeId, "")) : painting.Where(p => p.JobId == j.RepaintOfJobId).Select(p => names.GetValueOrDefault(p.EmployeeId, ""));
            return new RepaintRow(j.Id, j.JobNo, j.RepaintOfJobId, j.RepaintOfJobId is { } o ? nos.GetValueOrDefault(o, "") : "", j.Vehicle!.Province, j.Vehicle.PlateNo,
                $"{j.Vehicle.Make} {j.Vehicle.Model}".Trim(), j.VehicleInAt, j.Notes, j.Status, cost.GetValueOrDefault(j.Id), sh?.Deduction, mine.Sum(d => d.Recovered),
                string.Join(", ", who.Where(n => n != "")), sh?.SavedAt != null, sh?.DecidedAt != null);
        }).ToList();
        var total = rows.Sum(r => r.MaterialCost);
        var deducted = rows.Sum(r => r.Deduction ?? 0);
        return new RepaintList(rows, total, deducted, rows.Sum(r => r.Recovered), total - deducted);
    }
}

/// <summary>Takes a painter's repaint deductions out of what he is owed, oldest first, and books it.</summary>
public static class WorkerDeductions
{
    public static async Task ApplyAsync(WorkshopDb db, IClock clock, Actor actor, long employeeId, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null) throw new InvalidOperationException("Deductions are applied inside a transaction.");
        var open = await db.WorkerDeductions.FromSqlInterpolated(
            $"SELECT * FROM worker_deductions WHERE employee_id = {employeeId} AND written_off_at IS NULL AND recovered < amount ORDER BY id FOR UPDATE").ToListAsync(ct);
        if (open.Count == 0) return;
        var owed = await db.WorkerEarnings.FromSqlInterpolated($"SELECT * FROM worker_earnings WHERE employee_id = {employeeId} AND amount > paid ORDER BY id FOR UPDATE").ToListAsync(ct);
        var name = await db.Employees.Where(e => e.Id == employeeId).Select(e => e.Name).FirstAsync(ct);
        var jobIds = open.Select(d => d.RepaintJobId).Distinct().ToList();
        var nos = await db.Jobs.Where(j => jobIds.Contains(j.Id)).ToDictionaryAsync(j => j.Id, j => j.JobNo, ct);
        foreach (var d in open)
        {
            var take = 0m;
            foreach (var o in owed)
            {
                var part = Math.Min(d.Amount - d.Recovered - take, o.Amount - o.Paid);
                if (part <= 0) continue;
                o.Paid += part;
                take += part;
                if (d.Recovered + take == d.Amount) break;
            }
            if (take == 0) continue;
            d.Recovered += take;
            // He is owed less, and the repaint costs the garage less by the same amount.
            Ledger.Post(db, clock, actor, LocalTime.Today(clock), $"Repaint cost from {name}, {nos[d.RepaintJobId]}", "worker_deduction", d.Id, d.RepaintJobId,
                Ledger.Dr(Ledger.WagesPayable, take), Ledger.Cr(Ledger.LabourCost, take));
        }
    }
}
