using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

/// <summary>A replaced part the insurer paid for, which can go on a salvage report.</summary>
public sealed record SalvagePart(long LineId, string Estimate, string Description, decimal Quantity, int? OnReport);

/// <summary>One claim on the job: its parts, and whether a signed salvage report is in for it.</summary>
public sealed record SalvageClaim(long ClaimEstimateId, string Name, IReadOnlyList<SalvagePart> Parts, bool Signed);

public sealed record SalvageReportLineView(long LineId, string Description, decimal Quantity);

public sealed record SalvageReportRow(long Id, int Number, long ClaimEstimateId, string Claim, DateOnly Date, string Note, IReadOnlyList<SalvageReportLineView> Lines,
    long? SignedDocumentId, DateTimeOffset? SignedAt, string SignedBy, bool Cancelled, string CreatedBy);

public sealed record SalvageReportsView(IReadOnlyList<SalvageClaim> Claims, IReadOnlyList<SalvageReportRow> Reports, bool CanMake);

/// <summary>Everything the printed report shows.</summary>
public sealed record SalvageReportPrint(SalvageReportRow Report, long JobId, string JobNo, string Province, string PlateNo, string Make, string Customer,
    string Insurer, string ClaimNo, string PolicyNo, DateOnly? AccidentDate);

public sealed record MakeSalvageReport(long ClaimEstimateId, IReadOnlyList<long> LineIds, DateOnly? Date, string? Note);
public sealed record SignSalvageReport(long DocumentId);

/// <summary>
/// Salvage reports: the replaced parts handed back to the insurer, chosen part by part, printed on the letterhead and signed.
/// The signed copy is scanned back in; until then the insurer can't be invoiced for a claim that has parts.
/// </summary>
public sealed class SalvageReportService(WorkshopDb db, IClock clock)
{
    private static void RequireMaker(Actor a) => Permissions.RequireAny(a, Permission.PurchasingEdit, Permission.JobsEdit);

    private async Task<Job> JobAsync(long jobId, CancellationToken ct) =>
        await db.Jobs.AsNoTracking().Include(j => j.Estimates).ThenInclude(e => e.Lines)
            .Include(j => j.Estimates).ThenInclude(e => e.Revisions).ThenInclude(r => r.Decisions)
            .Include(j => j.Estimates).ThenInclude(e => e.Revisions).ThenInclude(r => r.Groups)
            .FirstOrDefaultAsync(j => j.Id == jobId && j.DeletedAt == null, ct) ?? throw new NotFoundException("Job not found.");

    /// <summary>Parts on a claim the insurer pays for: allowed parts with an insurer share, from every estimate of that claim.</summary>
    private static List<(long LineId, string Estimate, string Description, decimal Quantity)> PartsOf(Job job, long claim, decimal pct) =>
        job.Estimates.Where(e => Bills.Of(job, e) == claim).OrderBy(e => e.Number).SelectMany(e =>
        {
            var qty = e.Lines.ToDictionary(l => l.Id, l => l.Quantity);
            return EstimateService.BuildView(e, pct).Summary.Lines
                .Where(l => l.EffectiveSection == Section.Parts && l.State == LineState.Approved && l.Insurer > 0)
                .Select(l => (l.LineId, e.Label, l.Description, qty.GetValueOrDefault(l.LineId, 1m)));
        }).ToList();

    /// <summary>
    /// Why the insurer can't be invoiced for this claim yet, or null. A claim with parts needs a signed salvage report.
    /// </summary>
    public static async Task<string?> MissingAsync(WorkshopDb db, Job job, long claim, decimal pct, CancellationToken ct)
    {
        if (PartsOf(job, claim, pct).Count == 0) return null;
        var signed = await db.SalvageReports.AnyAsync(r => r.JobId == job.Id && r.ClaimEstimateId == claim && r.CancelledAt == null && r.SignedDocumentId != null
            && db.JobDocuments.Any(d => d.Id == r.SignedDocumentId && d.DeletedAt == null), ct);
        if (signed) return null;
        var made = await db.SalvageReports.AnyAsync(r => r.JobId == job.Id && r.ClaimEstimateId == claim && r.CancelledAt == null, ct);
        return made ? "Upload the signed salvage report for this claim first (Parts tab, Salvage report)."
                    : "Make the salvage report for this claim's parts and upload the signed copy first (Parts tab, Salvage report).";
    }

    public async Task<SalvageReportsView> GetAsync(Actor actor, long jobId, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var job = await JobAsync(jobId, ct);
        var pct = (await db.Profile.AsNoTracking().FirstOrDefaultAsync(ct))?.DefaultCustomerPercent ?? 50m;
        var reports = await ReportsAsync(job, ct);
        var claims = Bills.ClaimHeads(job).Select(h =>
        {
            var active = reports.Where(r => r.ClaimEstimateId == h.Id && !r.Cancelled).ToList();
            var parts = PartsOf(job, h.Id, pct).Select(p => new SalvagePart(p.LineId, p.Estimate, p.Description, p.Quantity,
                active.FirstOrDefault(r => r.Lines.Any(l => l.LineId == p.LineId))?.Number)).ToList();
            return new SalvageClaim(h.Id, Bills.Name(job, h.Id), parts, active.Any(r => r.SignedDocumentId != null));
        }).ToList();
        return new SalvageReportsView(claims, reports, Permissions.Has(actor, Permission.PurchasingEdit) || Permissions.Has(actor, Permission.JobsEdit));
    }

    private async Task<List<SalvageReportRow>> ReportsAsync(Job job, CancellationToken ct)
    {
        var list = await db.SalvageReports.AsNoTracking().Include(r => r.Lines).Where(r => r.JobId == job.Id).OrderBy(r => r.Number).ToListAsync(ct);
        var docIds = list.Where(r => r.SignedDocumentId != null).Select(r => r.SignedDocumentId!.Value).ToList();
        var live = (await db.JobDocuments.AsNoTracking().Where(d => docIds.Contains(d.Id) && d.DeletedAt == null).Select(d => d.Id).ToListAsync(ct)).ToHashSet();
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        return list.Select(r =>
        {
            // A signed copy deleted from the job's files no longer counts.
            var doc = r.SignedDocumentId is { } d && live.Contains(d) ? d : (long?)null;
            return new SalvageReportRow(r.Id, r.Number, r.ClaimEstimateId, Bills.Name(job, r.ClaimEstimateId), r.Date, r.Note,
                r.Lines.OrderBy(l => l.Id).Select(l => new SalvageReportLineView(l.LineId, l.Description, l.Quantity)).ToList(),
                doc, doc is null ? null : r.SignedAt, doc is null || r.SignedBy is null ? "" : users.GetValueOrDefault(r.SignedBy.Value, ""),
                r.CancelledAt != null, users.GetValueOrDefault(r.CreatedBy, ""));
        }).ToList();
    }

    /// <summary>Makes a report from the parts chosen. A part can be on one live report only.</summary>
    public async Task<SalvageReportRow> MakeAsync(Actor actor, long jobId, MakeSalvageReport r, CancellationToken ct = default)
    {
        RequireMaker(actor);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM jobs WHERE id = {jobId} FOR UPDATE", ct);
        var job = await JobAsync(jobId, ct);
        if (!Bills.ClaimHeads(job).Any(h => h.Id == r.ClaimEstimateId)) throw new BusinessRuleException("claimEstimateId", "That claim is not on this job.");
        var ids = (r.LineIds ?? []).Distinct().ToList();
        if (ids.Count == 0) throw new BusinessRuleException("lineIds", "Choose the parts that go back to the insurer.");
        var pct = (await db.Profile.AsNoTracking().FirstOrDefaultAsync(ct))?.DefaultCustomerPercent ?? 50m;
        var parts = PartsOf(job, r.ClaimEstimateId, pct).ToDictionary(p => p.LineId);
        if (ids.Any(i => !parts.ContainsKey(i))) throw new BusinessRuleException("lineIds", "Only parts the insurer allowed on this claim can go on its salvage report.");
        var taken = await db.SalvageReportLines.Where(l => ids.Contains(l.LineId) && db.SalvageReports.Any(x => x.Id == l.ReportId && x.CancelledAt == null))
            .Select(l => l.LineId).ToListAsync(ct);
        if (taken.Count > 0) throw new BusinessRuleException("lineIds", $"{parts[taken[0]].Description} is already on a salvage report.");
        var today = DateOnly.FromDateTime(LocalTime.ToLocal(clock.Now).DateTime);
        var date = r.Date ?? today;
        if (date > today) throw new BusinessRuleException("date", "The date can't be in the future.");
        var rep = new SalvageReport
        {
            JobId = jobId, ClaimEstimateId = r.ClaimEstimateId, Date = date, Note = Text.Optional(r.Note, "note", "Note", 300),
            Number = (await db.SalvageReports.Where(x => x.JobId == jobId).MaxAsync(x => (int?)x.Number, ct) ?? 0) + 1,
            CreatedAt = clock.Now, CreatedBy = actor.UserId,
            Lines = ids.Select(i => new SalvageReportLine { LineId = i, Description = parts[i].Description, Quantity = parts[i].Quantity }).ToList(),
        };
        db.SalvageReports.Add(rep);
        await db.SaveChangesAsync(ct);
        Audit.Add(db, clock, actor, "make_salvage_report", "job", jobId, after: new { rep.Number, claim = Bills.Name(job, rep.ClaimEstimateId), parts = rep.Lines.Select(l => l.Description) }, jobId: jobId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ReportsAsync(job, ct)).Single(x => x.Id == rep.Id);
    }

    /// <summary>Links the signed copy, already uploaded to the job's files as a signed salvage report.</summary>
    public async Task SignAsync(Actor actor, long reportId, SignSalvageReport r, CancellationToken ct = default)
    {
        RequireMaker(actor);
        var rep = await db.SalvageReports.FirstOrDefaultAsync(x => x.Id == reportId, ct) ?? throw new NotFoundException("Salvage report not found.");
        if (rep.CancelledAt is not null) throw new BusinessRuleException("report", "This salvage report was cancelled.");
        var doc = await db.JobDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == r.DocumentId && d.DeletedAt == null, ct)
                  ?? throw new BusinessRuleException("documentId", "Upload the signed copy first.");
        if (doc.JobId != rep.JobId || doc.DocumentTypeId != DocumentTypes.SignedSalvageReport)
            throw new BusinessRuleException("documentId", "Upload the signed copy to this job as a signed salvage report.");
        // One signed copy is for one report: it can't stand in for the report of another claim.
        if (await db.SalvageReports.AnyAsync(x => x.Id != rep.Id && x.SignedDocumentId == doc.Id && x.CancelledAt == null, ct))
            throw new BusinessRuleException("documentId", "That signed copy is already linked to another salvage report.");
        var before = new { rep.SignedDocumentId };
        rep.SignedDocumentId = doc.Id;
        rep.SignedAt = clock.Now;
        rep.SignedBy = actor.UserId;
        Audit.Add(db, clock, actor, "sign_salvage_report", "job", rep.JobId, before, new { rep.Number, rep.SignedDocumentId }, jobId: rep.JobId);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Cancels a report so its parts can go on a new one. A signed report is cancelled by the owner only.</summary>
    public async Task CancelAsync(Actor actor, long reportId, CancellationToken ct = default)
    {
        RequireMaker(actor);
        var rep = await db.SalvageReports.FirstOrDefaultAsync(x => x.Id == reportId, ct) ?? throw new NotFoundException("Salvage report not found.");
        if (rep.CancelledAt is not null) throw new BusinessRuleException("report", "This salvage report is already cancelled.");
        if (rep.SignedDocumentId is not null && !Roles.IsTop(actor.Role)) throw new ForbiddenException("This report is signed. Only the owner can cancel it.");
        rep.CancelledAt = clock.Now;
        rep.CancelledBy = actor.UserId;
        Audit.Add(db, clock, actor, "cancel_salvage_report", "job", rep.JobId, after: new { rep.Number }, jobId: rep.JobId);
        await db.SaveChangesAsync(ct);
    }

    public async Task<SalvageReportPrint> PrintAsync(Actor actor, long reportId, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var rep = await db.SalvageReports.AsNoTracking().FirstOrDefaultAsync(x => x.Id == reportId, ct) ?? throw new NotFoundException("Salvage report not found.");
        var job = await JobAsync(rep.JobId, ct);
        var head = job.Estimates.First(e => e.Id == rep.ClaimEstimateId);
        var main = job.Estimates.First(e => e.Number == 0);
        var insurerId = head.Number == 0 ? job.InsurerId : head.InsurerId;
        var insurer = insurerId is { } iid ? await db.Insurers.AsNoTracking().Where(i => i.Id == iid).Select(i => i.Name).FirstOrDefaultAsync(ct) : null;
        var v = await db.Vehicles.AsNoTracking().FirstAsync(x => x.Id == job.VehicleId, ct);
        var customer = await db.Customers.AsNoTracking().Where(c => c.Id == job.CustomerId).Select(c => c.Name).FirstAsync(ct);
        var row = (await ReportsAsync(job, ct)).Single(x => x.Id == reportId);
        return new SalvageReportPrint(row, job.Id, job.JobNo, v.Province, v.PlateNo, v.Make, customer, insurer ?? "",
            head == main ? job.ClaimNo : head.ClaimNo, head == main ? job.PolicyNo : head.PolicyNo, head == main ? job.AccidentDate : head.AccidentDate);
    }
}
