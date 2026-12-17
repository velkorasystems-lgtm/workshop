using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

public sealed record EstimateCard(long Id, string Label, string EstimateNo, int? LatestRevision, bool HasOpenRevision,
    int LineCount, decimal EstimateTotal, decimal InsurerTotal, decimal CustomerTotal, int PendingLines, bool PaidByCustomer = false,
    bool IsClaim = false, long? ClaimEstimateId = null, long? InsurerId = null, string ClaimNo = "", string PolicyNo = "", DateOnly? AccidentDate = null, bool IsDr = false);

/// <summary>One part the assessor marked DR or TR, followed from his mark to its purchase.</summary>
public sealed record DrPart(long LineId, long EstimateId, string Estimate, string From, string Description, string Report, DateOnly? MarkedOn,
    string Status, decimal? Allowed, bool Decided, bool Bought, bool Received);

public sealed record JobTotals(decimal EstimateTotal, decimal InsurerTotal, decimal CustomerTotal, int PendingLines);

public sealed record JobStep(string Name, string State, string? Label);

public sealed record JobDetail(Job Job, IReadOnlyList<EstimateCard> Estimates, JobTotals Totals, int PaintedPanels,
    IReadOnlyList<JobStep> Steps, int WorkDone, Stage Stage, string? AdvisorName, int Documents, int PartLines, int Sections,
    JobLink? RepaintOf, IReadOnlyList<RepaintLink> Repaints, int TouchUps, DateTimeOffset? InventorySheetAt = null, string? WorkRequestedBy = null, bool SeesMoney = false);

public sealed record JobLink(long Id, string JobNo);

/// <summary>A repaint sub job as shown on the job it belongs to: why, which panels, and where it stands.</summary>
public sealed record RepaintLink(long Id, string JobNo, string Notes, JobStatus Status, DateTimeOffset OpenedAt, IReadOnlyList<string> Panels);

public sealed record PanelInput(string PanelId, PanelWork Work);

public sealed record SavePanelsRequest(uint Version, BodyType BodyType, IReadOnlyList<PanelInput> Panels);


public sealed class JobQueries(WorkshopDb db, IClock clock)
{
    public static readonly HashSet<PanelWork> Painted = [PanelWork.Paint, PanelWork.DentPaint, PanelWork.ReplacePaint];

    public async Task<JobDetail> GetAsync(Actor actor, long id, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var job = await db.Jobs.AsNoTracking()
            .Include(j => j.Customer).Include(j => j.Vehicle).Include(j => j.Insurer).Include(j => j.Panels)
            .Include(j => j.Estimates).ThenInclude(e => e.Lines)
            .Include(j => j.Estimates).ThenInclude(e => e.Revisions).ThenInclude(r => r.Decisions)
            .Include(j => j.Estimates).ThenInclude(e => e.Revisions).ThenInclude(r => r.Groups)
            .AsSplitQuery()
            .FirstOrDefaultAsync(j => j.Id == id, ct) ?? throw new NotFoundException("Job not found.");
        var pct = (await db.Profile.AsNoTracking().FirstOrDefaultAsync(ct))?.DefaultCustomerPercent ?? 50m;
        var cards = job.Estimates.OrderBy(e => e.Number).Select(e =>
        {
            var v = EstimateService.BuildView(e, pct);
            return new EstimateCard(e.Id, e.Label, e.EstimateNo, v.Summary.RevisionNo, v.OpenRevisionId is not null,
                v.Lines.Count, v.Summary.EstimateTotal, v.Summary.InsurerTotal, v.Summary.CustomerTotal, v.Summary.PendingLines, e.PaidByCustomer,
                e.IsClaim, e.ClaimEstimateId, e.InsurerId, e.ClaimNo, e.PolicyNo, e.AccidentDate, e.IsDr);
        }).ToList();
        var totals = new JobTotals(cards.Sum(c => c.EstimateTotal), cards.Sum(c => c.InsurerTotal), cards.Sum(c => c.CustomerTotal), cards.Sum(c => c.PendingLines));

        var sections = await db.WorkSections.AsNoTracking().Include(x => x.TasksDone).Where(x => x.JobId == id).OrderBy(x => x.Section).ToListAsync(ct);
        var lines = job.Estimates.SelectMany(e => EstimateService.BuildView(e, pct).Summary.Lines).ToList();
        var progress = sections.Select(x => WorkTasks.Progress(WorkTasks.Build(x.Section, lines, job, x.TasksDone), x.Status)).ToList();
        var main = job.Estimates.FirstOrDefault(e => e.Number == 0);
        var mainLocked = main?.Revisions.Where(r => r.IsLocked).OrderBy(r => r.RevisionNo).FirstOrDefault();
        var (stage, current, _) = WorkTasks.StageOf(job, mainLocked is not null, main?.CreatedAt, sections);
        var firstLine = await db.Audit.AsNoTracking().Where(a => a.JobId == id && a.Action == "add_line").OrderBy(a => a.Id).Select(a => (DateTimeOffset?)a.At).FirstOrDefaultAsync(ct);

        string D(DateTimeOffset? t) => t is { } v ? LocalTime.ToLocal(v).ToString("d MMM") : "";
        // The signed paper inventory sheet is kept by uploading it as the "Vehicle inventory sheet" document (type 2).
        var sheetAt = await db.JobDocuments.AsNoTracking().Where(d => d.JobId == id && d.DocumentTypeId == 2).OrderBy(d => d.Id).Select(d => (DateTimeOffset?)d.UploadedAt).FirstOrDefaultAsync(ct);
        // The job card shows a short list of stages (1.1.0): check-in, estimate (with the assessor for claims), parts when
        // there are any, workshop, invoice and paid. Each is worked out here from the records, never typed in.
        var raw = new List<(string Name, bool Done, string? Label)>
        {
            ("Check-in", sheetAt is not null, sheetAt is not null ? D(sheetAt) : "Signed sheet missing"),
        };
        // Every claim on the job goes to its assessor: the main estimate of an insurance job and each further claim.
        var claimHeads = job.Estimates.Where(e => e.IsClaim || (e.Number == 0 && job.JobType == JobType.Insurance)).ToList();
        if (claimHeads.Count > 0)
        {
            var lockedAt = claimHeads.Select(e => e.Revisions.Where(r => r.IsLocked).Min(r => (DateTimeOffset?)r.LockedAt)).ToList();
            var assessed = lockedAt.Count(t => t is not null);
            var allAssessed = assessed == claimHeads.Count;
            raw.Add(("Estimate and assessor", allAssessed,
                allAssessed ? D(lockedAt.Max())
                : lines.Count == 0 ? "Estimate not started"
                : job.WorkAllowedBeforeApproval ? "Working before approval"
                : claimHeads.Count > 1 ? $"{assessed} of {claimHeads.Count} claims assessed" : "With the assessor"));
        }
        else raw.Add(("Estimate", lines.Count > 0, lines.Count > 0 ? D(firstLine ?? main?.CreatedAt) : null));
        // Parts are done when every spare part still allowed on the estimates has been bought, received by stores and allocated to the job.
        var partLineIds = lines.Where(l => l.EffectiveSection == Section.Parts && !l.State.IsOut()).Select(l => l.LineId).ToList();
        var allocations = partLineIds.Count == 0 ? [] : await db.PartPurchases.AsNoTracking()
            .Where(p => p.JobId == id && partLineIds.Contains(p.LineId) && p.BillLineId != null)
            .Join(db.SupplierBillLines, p => p.BillLineId, b => b.Id, (p, b) => new { p.LineId, b.BillId, b.AllocatedAt })
            .Join(db.SupplierBills.Where(b => b.CancelledAt == null), x => x.BillId, b => b.Id, (x, b) => new { x.LineId, x.AllocatedAt })
            .ToListAsync(ct);
        var allocated = allocations.Where(a => a.AllocatedAt != null).Select(a => a.LineId).Distinct().Count();
        if (partLineIds.Count > 0)
        {
            var partsDone = allocated == partLineIds.Count;
            raw.Add(("Parts", partsDone, partsDone ? D(allocations.Max(a => a.AllocatedAt)) : allocated > 0 ? $"{allocated} of {partLineIds.Count} allocated" : null));
        }
        var work = sections.Where(x => x.Section != WorkSection.SpareParts).ToList();
        var workDone = work.Count > 0 && work.All(x => x.Status >= SectionStatus.Done);
        var doneCount = work.Count(x => x.Status >= SectionStatus.Done);
        raw.Add(("Workshop", workDone, workDone ? D(work.Max(x => x.DoneAt))
            : work.Count == 0 ? "No work order yet"
            : current is not null && current.Status == SectionStatus.InProgress ? $"In {WorkTasks.StageName(stage).ToLowerInvariant()}, {doneCount} of {work.Count} done"
            : $"{doneCount} of {work.Count} sections done"));

        var invoices = await db.Invoices.AsNoTracking().Where(i => i.JobId == id).ToListAsync(ct);
        // Billing is done when each claim with approved work has its insurer invoice and the customer's share has its bill.
        var claimIds = claimHeads.Select(e => e.Id).ToHashSet();
        long ClaimOf(Estimate e) => e.IsClaim ? e.Id : e.ClaimEstimateId ?? (main?.Id ?? 0);
        var claimsToBill = cards.Where(c => !c.PaidByCustomer && c.InsurerTotal > 0)
            .Select(c => ClaimOf(job.Estimates.First(e => e.Id == c.Id))).Where(claimIds.Contains).Distinct().ToList();
        var expected = claimsToBill.Count + (totals.CustomerTotal > 0 || invoices.Any(i => i.Kind == InvoiceKind.Customer) ? 1 : 0);
        var made = claimsToBill.Count(cid => invoices.Any(i => i.Kind == InvoiceKind.Insurer && i.ClaimEstimateId == cid))
            + (invoices.Any(i => i.Kind == InvoiceKind.Customer) ? 1 : 0);
        var billedAll = invoices.Count > 0 && made >= expected;
        raw.Add(("Invoice", billedAll, billedAll ? invoices.Min(i => i.Date).ToString("d MMM") : invoices.Count > 0 ? $"{made} of {expected} made" : null));
        var paid = invoices.Count > 0 && invoices.All(i => i.Balance == 0);
        raw.Add(("Paid", paid, paid ? "Paid" : invoices.Count > 0 ? $"{invoices.Sum(i => i.Balance):N0} due" : null));
        // A missing check-in sheet is shown as a warning but does not hold up the stage the job is really at.
        var firstOpen = raw.FindIndex(1, r => !r.Done);
        var steps = raw.Select((r, i) => new JobStep(r.Name, r.Done ? "done" : i == firstOpen ? "current" : "todo", r.Label)).ToList();

        var advisor = job.AdvisorId is { } aid ? await db.Users.AsNoTracking().Where(u => u.Id == aid).Select(u => u.DisplayName).FirstOrDefaultAsync(ct) : null;
        var docs = await db.JobDocuments.AsNoTracking().CountAsync(d => d.JobId == id && d.DeletedAt == null, ct);
        var repaintOf = job.RepaintOfJobId is { } ro ? await db.Jobs.AsNoTracking().Where(j => j.Id == ro).Select(j => new JobLink(j.Id, j.JobNo)).FirstOrDefaultAsync(ct) : null;
        var subs = await db.Jobs.AsNoTracking().Where(j => j.RepaintOfJobId == job.Id && j.DeletedAt == null).OrderBy(j => j.Id)
            .Select(j => new { j.Id, j.JobNo, j.Notes, j.Status, j.CreatedAt }).ToListAsync(ct);
        var subIds = subs.Select(x => x.Id).ToList();
        var subPanels = await db.PanelMarks.AsNoTracking().Where(p => subIds.Contains(p.JobId)).OrderBy(p => p.Id).ToListAsync(ct);
        var repaints = subs.Select(x => new RepaintLink(x.Id, x.JobNo, x.Notes, x.Status, x.CreatedAt,
            subPanels.Where(p => p.JobId == x.Id).Select(p => p.PanelId).ToList())).ToList();
        return new JobDetail(job, cards, totals, job.Panels.Count(p => Painted.Contains(p.Work)), steps,
            progress.Count == 0 ? 0 : (int)Math.Round(progress.Average()), stage, advisor, docs,
            lines.Count(l => l.EffectiveSection == Section.Parts && !l.State.IsOut()), sections.Count,
            repaintOf, repaints, job.Panels.Count(p => p.Work == PanelWork.TouchUp), sheetAt,
            job.WorkRequestedBy is { } wr ? await db.Users.AsNoTracking().Where(u => u.Id == wr).Select(u => u.DisplayName).FirstOrDefaultAsync(ct) : null,
            Permissions.Has(actor, Permission.MoneyView) || Permissions.Has(actor, Permission.ProfitView));
    }

    /// <summary>Every DR and TR part on the job in one list: where it was marked, what the assessor decided, and buying.</summary>
    public async Task<IReadOnlyList<DrPart>> DrPartsAsync(Actor actor, long jobId, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var job = await db.Jobs.AsNoTracking()
            .Include(j => j.Estimates).ThenInclude(e => e.Lines)
            .Include(j => j.Estimates).ThenInclude(e => e.Revisions).ThenInclude(r => r.Decisions)
            .Include(j => j.Estimates).ThenInclude(e => e.Revisions).ThenInclude(r => r.Groups)
            .AsSplitQuery().FirstOrDefaultAsync(j => j.Id == jobId, ct) ?? throw new NotFoundException("Job not found.");
        var pct = (await db.Profile.AsNoTracking().FirstOrDefaultAsync(ct))?.DefaultCustomerPercent ?? 50m;
        var source = job.Estimates.SelectMany(e => e.Lines.Select(l => (Est: e, Line: l))).ToDictionary(x => x.Line.Id);
        var drLines = job.Estimates.Where(e => e.IsDr).SelectMany(e => EstimateService.BuildView(e, pct).Summary.Lines.Select(o => (Est: e, O: o))).ToList();
        var ids = drLines.Select(x => x.O.LineId).ToList();
        var bought = await db.PartPurchases.AsNoTracking().Where(p => ids.Contains(p.LineId) && p.BillLineId != null)
            .Join(db.SupplierBillLines, p => p.BillLineId, b => b.Id, (p, b) => new { p.LineId, b.BillId, b.ReceivedAt })
            .Join(db.SupplierBills.Where(b => b.CancelledAt == null), x => x.BillId, b => b.Id, (x, b) => new { x.LineId, x.ReceivedAt })
            .ToListAsync(ct);
        var list = new List<DrPart>();
        foreach (var (est, o) in drLines.OrderBy(x => x.Est.Number).ThenBy(x => x.O.LineNo))
        {
            var line = est.Lines.First(l => l.Id == o.LineId);
            string from = "";
            DateOnly? marked = null;
            if (line.SourceLineId is { } sid && source.TryGetValue(sid, out var src))
            {
                from = $"{src.Est.Label}, line {src.Line.LineNo}";
                marked = src.Est.Revisions.Where(r => r.IsLocked && r.Decisions.Any(d => d.LineId == sid && d.Code is AssessorCode.DismantleReport or AssessorCode.TestRun))
                    .OrderBy(r => r.RevisionNo).Select(r => (DateOnly?)r.VisitDate).FirstOrDefault();
            }
            var status = o.State switch
            {
                LineState.NotAssessed => "Waiting for the assessor",
                LineState.Pending when o.Code is AssessorCode.DismantleReport or AssessorCode.TestRun => "Marked DR again",
                LineState.Pending => "Allowed, price to come",
                LineState.InGroup => "Allowed in a group",
                LineState.Approved when o.Code == AssessorCode.OwnersAccount => "Owner's account",
                LineState.Approved => "Allowed",
                _ => o.Code switch
                {
                    AssessorCode.UseSame => "Use same", AssessorCode.NotNecessary => "Not necessary", AssessorCode.NotApproved => "Not approved",
                    _ => "Not allowed",
                },
            };
            var b = bought.FirstOrDefault(x => x.LineId == o.LineId);
            list.Add(new DrPart(o.LineId, est.Id, est.Label, from, o.Description, line.Report, marked, status,
                o.State == LineState.Approved ? o.Insurer + o.Customer : null, o.State is not (LineState.NotAssessed or LineState.Pending),
                b is not null, b?.ReceivedAt is not null));
        }
        return list;
    }

    public async Task<Job> SavePanelsAsync(Actor actor, long jobId, SavePanelsRequest r, CancellationToken ct = default)
    {
        // The service advisor marks the panels at inspection; the workshop manager can change them.
        Permissions.RequireAny(actor, Permission.WorkOrdersEdit, Permission.EstimatesEdit);
        var job = await db.Jobs.Include(j => j.Panels).FirstOrDefaultAsync(j => j.Id == jobId, ct) ?? throw new NotFoundException("Job not found.");
        if (await db.CostingSheets.AnyAsync(c => c.JobId == jobId && c.AllocatedAt != null, ct))
            throw new BusinessRuleException("panels", "The costing sheet is locked and the painter has been paid for these panels. They can't change now.");
        if (job.Version != r.Version) throw new ConflictException("Someone else changed this job. Reload it and try again.");
        if (!Enum.IsDefined(r.BodyType)) throw new BusinessRuleException("bodyType", "Choose the body type.");
        if (r.Panels.Count > 80) throw new BusinessRuleException("panels", "Too many panels.");
        var ids = new HashSet<string>();
        var marks = new List<PanelMark>();
        foreach (var p in r.Panels)
        {
            var pid = Text.Clean(p.PanelId);
            if (!PanelIds.IsValid(pid)) throw new BusinessRuleException("panels", $"Unknown panel '{pid}'.");
            if (!Enum.IsDefined(p.Work)) throw new BusinessRuleException("panels", "Choose the work for each panel.");
            if (!ids.Add(pid)) throw new BusinessRuleException("panels", $"Panel '{pid}' is marked twice.");
            marks.Add(new PanelMark { JobId = job.Id, PanelId = pid, Work = p.Work });
        }
        var before = new { job.BodyType, panels = job.Panels.Select(x => new { x.PanelId, x.Work }).ToList() };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            job.BodyType = r.BodyType;
            db.Entry(job).Property(x => x.BodyType).IsModified = true;
            db.PanelMarks.RemoveRange(job.Panels);
            await db.SaveChangesAsync(ct);
            db.PanelMarks.AddRange(marks);
            Audit.Add(db, clock, actor, "save_panels", "job", job.Id, before, new { job.BodyType, panels = marks.Select(x => new { x.PanelId, x.Work }) });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("Someone else changed this job. Reload it and try again."); }
        return job;
    }
}

/// <summary>Panel ids shared with the car diagram drawings in the web app.</summary>
public static class PanelIds
{
    private static readonly HashSet<string> Valid = Build();

    private static HashSet<string> Build()
    {
        var set = new HashSet<string> { "fbumper", "rbumper", "bonnet", "windscreen", "roof", "rearglass", "boot", "grille", "spoiler" };
        foreach (var side in new[] { "l", "r" })
            foreach (var p in new[] { "fender", "fdoor", "rdoor", "quarter", "apillar", "bpillar", "cpillar", "fwindow", "rwindow", "headlamp", "taillamp" })
                set.Add($"{p}_{side}");
        return set;
    }

    public static bool IsValid(string id) => Valid.Contains(id);

    /// <summary>The panel without its side: "fender_l" is a "fender". Painter rates are kept per type.</summary>
    public static string TypeOf(string id) => id.Split('_')[0];

    public static readonly string[] Types = ["fbumper", "bonnet", "fender", "fdoor", "rdoor", "quarter", "boot", "spoiler", "rbumper", "roof", "apillar", "bpillar", "cpillar", "grille", "headlamp", "taillamp", "windscreen", "rearglass", "fwindow", "rwindow"];

    /// <summary>"full" on a paint line means a full paint: every body panel.</summary>
    public const string FullPaint = "full";

    private static readonly HashSet<string> NotPainted = ["windscreen", "rearglass", "fwindow", "rwindow", "headlamp", "taillamp"];

    public static bool IsPaintTarget(string id) => id == FullPaint || Valid.Contains(id);

    /// <summary>A body panel that is painted (not glass or a lamp).</summary>
    public static bool IsPainted(string id) => Valid.Contains(id) && !NotPainted.Contains(TypeOf(id));

    /// <summary>
    /// Marks the car diagram for a paint line on the estimate. A replaced panel becomes replace and paint; a dent stays
    /// denting and paint; a touch up never lowers a full paint. Nothing changes once the painter has been paid.
    /// </summary>
    public static async Task MarkPaintAsync(WorkshopDb db, long jobId, string id, PanelWork work, CancellationToken ct)
    {
        if (await db.CostingSheets.AnyAsync(c => c.JobId == jobId && c.AllocatedAt != null, ct)) return;
        var marks = await db.PanelMarks.Where(p => p.JobId == jobId).ToListAsync(ct);
        var targets = id == FullPaint ? Valid.Where(v => !NotPainted.Contains(TypeOf(v))).ToList() : [id];
        if (id == FullPaint) work = PanelWork.Paint;
        foreach (var t in targets)
        {
            var m = marks.FirstOrDefault(x => x.PanelId == t);
            if (m is null) { db.PanelMarks.Add(new PanelMark { JobId = jobId, PanelId = t, Work = work }); continue; }
            m.Work = (m.Work, work) switch
            {
                (PanelWork.Replace, _) => PanelWork.ReplacePaint,
                (PanelWork.TouchUp, PanelWork.Paint) => PanelWork.Paint,
                (PanelWork.RemoveRefit, _) => work,
                _ => m.Work,
            };
        }
        await db.SaveChangesAsync(ct);
    }

    public static string TypeName(string type) => Names.GetValueOrDefault(type, type);

    private static readonly Dictionary<string, string> Names = new()
    {
        ["fbumper"] = "Front bumper", ["rbumper"] = "Rear bumper", ["bonnet"] = "Bonnet", ["windscreen"] = "Windscreen",
        ["roof"] = "Roof", ["rearglass"] = "Rear glass", ["boot"] = "Boot lid or tailgate", ["grille"] = "Grille",
        ["fender"] = "Fender", ["fdoor"] = "Front door", ["rdoor"] = "Rear door", ["quarter"] = "Quarter panel",
        ["apillar"] = "A post", ["bpillar"] = "B post", ["cpillar"] = "C post", ["fwindow"] = "Front door glass",
        ["rwindow"] = "Rear door glass", ["headlamp"] = "Head lamp", ["taillamp"] = "Tail lamp", ["spoiler"] = "Spoiler",
    };

    /// <summary>Same names as the car diagram in the web app.</summary>
    public static string Name(string id)
    {
        var parts = id.Split('_');
        var name = Names.GetValueOrDefault(parts[0], parts[0]);
        return parts.Length > 1 ? $"{name} {(parts[1] == "l" ? "LH" : "RH")}" : name;
    }
}
