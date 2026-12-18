using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

/// <summary>
/// A person on a section, with his share when the section's pay is split (two painters share the panels). Labour amounts are
/// not set here: the accountant enters them on the costing sheet from the workshop manager's paper. Amount is refused.
/// </summary>
public sealed record AssignmentInput(long EmployeeId, decimal SharePercent = 0, decimal? Amount = null);

public sealed record UpdateSectionRequest(uint Version, SectionStatus Status, string? Notes, decimal? JobAmount, IReadOnlyList<AssignmentInput> Assignments,
    bool? JigMounting = null, string? BoothLineUp = null);

public sealed record AssignmentView(long EmployeeId, string Name, Trade Trade, decimal SharePercent, decimal? Amount);

/// <summary>Labour entered on the costing sheet for a section: who, on which bill, how much. Only for those who see job amounts.</summary>
public sealed record SectionLabour(string Bill, string Name, decimal Amount);

public sealed record SectionView(long Id, uint Version, WorkSection Section, string Code, string SubNo, SectionStatus Status, string Notes,
    decimal? JobAmount, decimal? SuggestedAmount, DateTimeOffset? StartedAt, DateTimeOffset? DoneAt, DateTimeOffset? QcAt,
    IReadOnlyList<AssignmentView> Assignments, IReadOnlyList<WorkTask> Tasks, int Progress, decimal ApprovedValue,
    bool? JigMounting, string BoothLineUp, IReadOnlyList<string> DrItems, IReadOnlyList<SectionLabour> Labour);

/// <summary>A paint line on the painting sheet with the panels it counts. Amounts are null for those who don't see job amounts.</summary>
public sealed record PaintLineView(long LineId, int LineNo, string Estimate, string Description, string Bill, PanelWork? Work, decimal Panels, bool PanelsSet);
public sealed record PaintBillView(string Bill, decimal Panels, decimal? Amount);
public sealed record PaintSheetView(decimal? Rate, bool RateSet, decimal? GarageRate, IReadOnlyList<PaintLineView> Lines, IReadOnlyList<PaintBillView> Bills,
    decimal Panels, decimal? Amount);

public sealed record WorkOrderView(long JobId, string JobNo, uint JobVersion, BodyType BodyType, PaintSheetView Paint, IReadOnlyList<string> Bills,
    string Province, string PlateNo, string Vehicle, string Customer, string Advisor, int? RevisionNo, DateOnly? PromisedOn, string JobNotes, IReadOnlyList<SectionView> Sections,
    bool HasParts = true, bool NotApproved = false, string WorkAllowedBy = "", string WorkAllowedHow = "");

/// <summary>Panels counted for each paint line, and the painter's rate on this job (empty for the garage's rate).</summary>
public sealed record PaintCountInput(long LineId, decimal Panels);
public sealed record SavePaintRequest(uint JobVersion, decimal? Rate, IReadOnlyList<PaintCountInput> Counts);

public sealed record EmployeeInput(string? Name, Trade Trade, string? Phone, bool IsActive, PayBasis PayBasis = PayBasis.PerJob);

public sealed class WorkOrderService(WorkshopDb db, IClock clock)
{
    public static string Code(WorkSection s) => s switch
    {
        WorkSection.Denting => "DT", WorkSection.Painting => "PT", WorkSection.SpareParts => "SP",
        WorkSection.Mechanical => "MC", _ => "MS",
    };

    public async Task<WorkOrderView> GetAsync(Actor actor, long jobId, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var job = await db.Jobs.AsNoTracking().Include(j => j.Panels).Include(j => j.Vehicle).Include(j => j.Customer)
                      .Include(j => j.Estimates).ThenInclude(e => e.Lines)
                      .Include(j => j.Estimates).ThenInclude(e => e.Revisions).ThenInclude(r => r.Decisions)
                      .Include(j => j.Estimates).ThenInclude(e => e.Revisions).ThenInclude(r => r.Groups)
                      .AsSplitQuery().FirstOrDefaultAsync(j => j.Id == jobId, ct)
                  ?? throw new NotFoundException("Job not found.");
        var sections = await db.WorkSections.AsNoTracking().Include(s => s.Assignments).ThenInclude(a => a.Employee).Include(s => s.TasksDone)
            .Where(s => s.JobId == jobId).OrderBy(s => s.Section).AsSplitQuery().ToListAsync(ct);
        var pct = (await db.Profile.AsNoTracking().FirstOrDefaultAsync(ct))?.DefaultCustomerPercent ?? 50m;
        var summaries = job.Estimates.Select(e => EstimateService.BuildView(e, pct).Summary).ToList();
        var lines = summaries.SelectMany(x => x.Lines).ToList();
        var work = JobWork.Lines(job, pct);
        var paint = await JobWork.PaintAsync(db, job, work, ct);
        var garageRate = (await db.Profile.AsNoTracking().FirstOrDefaultAsync(ct))?.PaintRatePerPanel;
        var showMoney = Permissions.Has(actor, Permission.JobAmountsSet) || Permissions.Has(actor, Permission.CostSheetEnter);
        var bills = Bills.ClaimHeads(job).Select(h => (long?)h.Id).Concat(job.Estimates.Any(e => Bills.Of(job, e) is null) ? [null] : []).ToList();
        var billNames = bills.Select(b => Bills.Name(job, b)).ToList();
        var employees = await db.Employees.AsNoTracking().ToDictionaryAsync(e => e.Id, e => e.Name, ct);
        var advisor = job.AdvisorId is { } aid ? await db.Users.AsNoTracking().Where(u => u.Id == aid).Select(u => u.DisplayName).FirstOrDefaultAsync(ct) : null;
        var labour = showMoney ? await db.LabourLines.AsNoTracking().Where(l => l.JobId == jobId).OrderBy(l => l.Id).ToListAsync(ct) : [];
        decimal Approved(params Section[] secs) => summaries.Sum(x => secs.Sum(sec => x.InsurerBySection[sec]))
            + lines.Where(l => secs.Contains(l.EffectiveSection)).Sum(l => l.Customer);
        // DR: the assessor wants these parts taken off and shown to him before he decides. The work order lists them per section.
        var reports = job.Estimates.SelectMany(e => e.Lines.Select(l => (l.Id, R: EstimateService.ReportOf(e, l.Id)))).Where(x => x.R.Length > 0).ToDictionary(x => x.Id, x => x.R);
        // Still to be shown to the assessor: parts on the DR supplementary he has not decided, and any line still marked DR or TR.
        IReadOnlyList<string> DrItems(WorkSection ws) => lines.Where(l => (reports.ContainsKey(l.LineId) && l.State is LineState.NotAssessed or LineState.Pending
            || l.Code is AssessorCode.DismantleReport or AssessorCode.TestRun && l.State == LineState.Pending) && ws switch
        {
            WorkSection.Painting => l.EffectiveSection == Section.Paint,
            WorkSection.Denting => l.EffectiveSection is Section.Parts or Section.Repair or Section.RemoveRefit or Section.Misc,
            WorkSection.SpareParts => l.EffectiveSection == Section.Parts,
            WorkSection.Mechanical => l.EffectiveSection == Section.Mechanical,
            _ => false,
        }).Select(l => l.Description).Distinct().ToList();
        var mainRev = job.Estimates.Where(e => e.Number == 0).Select(e => e.Revisions.Where(r => r.IsLocked).Select(r => (int?)r.RevisionNo).Max()).FirstOrDefault();
        var estLabel = work.ToDictionary(w => w.Line.Id, w => w.Estimate.Label);
        var sheet = new PaintSheetView(showMoney ? paint.Rate : null, paint.RateSet, showMoney ? garageRate : null,
            paint.Lines.Select(p => new PaintLineView(p.LineId, p.LineNo, estLabel[p.LineId], p.Description, p.BillName, p.Work, p.Panels, p.PanelsSet)).ToList(),
            paint.Bills.Select(b => new PaintBillView(b.BillName, b.Panels, showMoney ? b.Amount : null)).ToList(), paint.Panels, showMoney ? paint.Amount : null);
        return new WorkOrderView(job.Id, job.JobNo, job.Version, job.BodyType, sheet, billNames,
            job.Vehicle!.Province, job.Vehicle.PlateNo, $"{job.Vehicle.Make} {job.Vehicle.Model}".Trim(), job.Customer?.Name ?? "", advisor ?? "",
            mainRev, job.PromisedOn, job.Notes,
            sections.Select(s =>
        {
            decimal? suggested = s.Section == WorkSection.Painting && paint.Panels > 0 ? paint.Amount : null;
            var amount = s.JobAmount ?? suggested;
            var tasks = WorkTasks.Build(s.Section, lines, job, s.TasksDone, reports);
            var approved = s.Section switch
            {
                WorkSection.Denting => Approved(Section.Repair, Section.RemoveRefit),
                WorkSection.Painting => Approved(Section.Paint),
                WorkSection.SpareParts => Approved(Section.Parts),
                WorkSection.Mechanical => Approved(Section.Mechanical),
                _ => Approved(Section.Misc),
            };
            return new SectionView(s.Id, s.Version, s.Section, Code(s.Section), $"{job.JobNo}-{Code(s.Section)}", s.Status, s.Notes,
                showMoney ? s.JobAmount : null, showMoney ? suggested : null, s.StartedAt, s.DoneAt, s.QcAt,
                s.Assignments.OrderByDescending(a => a.SharePercent).Select(a => new AssignmentView(a.EmployeeId, a.Employee!.Name, a.Employee.Trade, a.SharePercent,
                    showMoney ? a.Amount ?? (amount is { } am ? Money.Share(am, a.SharePercent) : null) : null)).ToList(),
                tasks, WorkTasks.Progress(tasks, s.Status), approved, s.JigMounting, s.BoothLineUp, DrItems(s.Section),
                s.Section == WorkSection.Painting
                    ? paint.Bills.Where(b => b.Amount > 0).Select(b => new SectionLabour(b.BillName, $"{b.Panels:0.##} panels", b.Amount)).ToList()
                    : labour.Where(l => l.Section == s.Section).Select(l => new SectionLabour(Bills.Name(job, l.ClaimEstimateId),
                        l.EmployeeId is { } e ? employees.GetValueOrDefault(e, "") : l.Description, l.Amount)).ToList());
        }).ToList(), lines.Any(l => l.EffectiveSection == Section.Parts && !l.State.IsOut()),
            // Work started on the assessor's word before his approval: printed and shown so nobody takes it as approved.
            job.WorkAllowedBeforeApproval && lines.Any(l => l.State is LineState.NotAssessed or LineState.Pending), job.WorkAllowedBy, job.WorkAllowedHow);
    }

    /// <summary>Sets a section's status and the times that go with it.</summary>
    public static void ApplyStatus(WorkOrderSection s, SectionStatus status, Actor actor, DateTimeOffset now)
    {
        if (status == s.Status) return;
        if (status >= SectionStatus.InProgress && s.StartedAt is null) s.StartedAt = now;
        if (status >= SectionStatus.Done && s.DoneAt is null) s.DoneAt = now;
        // QC is no longer a step (1.1.0). QcAt and QcBy stay on sections finished before that.
        if (status < SectionStatus.Done) { s.QcAt = null; s.QcBy = null; }
        if (status < SectionStatus.Done) s.DoneAt = null;
        s.Status = status;
    }

    /// <summary>Started work puts the job in the workshop; every section done completes it.</summary>
    public static void AdvanceJob(Job job, IReadOnlyCollection<SectionStatus> all)
    {
        if (job.Status == JobStatus.Open && all.Any(x => x >= SectionStatus.InProgress)) job.Status = JobStatus.InWorkshop;
        if (job.Status is JobStatus.Open or JobStatus.InWorkshop && all.Count > 0 && all.All(x => x >= SectionStatus.Done)) job.Status = JobStatus.Completed;
        // A section reopened after the job was completed takes the job back into the workshop.
        if (job.Status == JobStatus.Completed && all.Any(x => x < SectionStatus.Done)) job.Status = JobStatus.InWorkshop;
    }

    /// <summary>
    /// Fills the work order from the estimates once work may start: after an assessor visit is saved, when work is allowed
    /// before approval, or as soon as a customer paid estimate has lines. Adds the sections that estimate lines need
    /// (repair and remove and refit to denting, paint to painting, parts to spare parts, mechanical to mechanical) and never
    /// removes one. Lines the assessor refused don't count. Returns the sections added.
    /// </summary>
    public static async Task<IReadOnlyList<WorkSection>> AddNeededSectionsAsync(WorkshopDb db, IClock clock, Actor actor, long jobId, CancellationToken ct)
    {
        var job = await db.Jobs.AsNoTracking().Include(j => j.Estimates).ThenInclude(e => e.Lines)
            .Include(j => j.Estimates).ThenInclude(e => e.Revisions).ThenInclude(r => r.Decisions)
            .Include(j => j.Estimates).ThenInclude(e => e.Revisions).ThenInclude(r => r.Groups)
            .AsSplitQuery().FirstOrDefaultAsync(j => j.Id == jobId, ct);
        if (job is null || job.JobType == JobType.Repaint || job.Status is not (JobStatus.Open or JobStatus.InWorkshop)) return [];
        var pct = (await db.Profile.AsNoTracking().FirstOrDefaultAsync(ct))?.DefaultCustomerPercent ?? 50m;
        var outcomes = job.Estimates.SelectMany(e => EstimateService.BuildView(e, pct).Summary.Lines).ToList();
        var needed = outcomes
            .Where(l => !l.State.IsOut())
            .Select(l => l.EffectiveSection switch
            {
                Section.Parts => (WorkSection?)WorkSection.SpareParts, Section.Repair or Section.RemoveRefit => WorkSection.Denting,
                Section.Paint => WorkSection.Painting, Section.Mechanical => WorkSection.Mechanical, _ => null,
            })
            .Where(w => w is not null).Select(w => w!.Value).Distinct().ToList();
        // Parts on a mechanical job are fitted by the mechanics, so they need the mechanical repair section.
        if (WorkTasks.IsMechanicalJob(job) && outcomes.Any(l => !l.State.IsOut() && l.EffectiveSection == Section.Parts) && !needed.Contains(WorkSection.Mechanical))
            needed.Add(WorkSection.Mechanical);
        var have = await db.WorkSections.Where(s => s.JobId == jobId).Select(s => s.Section).ToListAsync(ct);
        var add = needed.Except(have).OrderBy(w => w).ToList();
        if (add.Count == 0) return [];
        foreach (var w in add) db.WorkSections.Add(new WorkOrderSection { JobId = jobId, Section = w, CreatedAt = clock.Now });
        Audit.Add(db, clock, actor, "auto_sections", "job", jobId, have.Select(x => x.ToString()), add.Select(x => x.ToString()), jobId: jobId);
        await db.SaveChangesAsync(ct);
        return add;
    }

    /// <summary>Opens the sections the job needs. Sections that have started can't be removed.</summary>
    public async Task SetSectionsAsync(Actor actor, long jobId, IReadOnlyList<WorkSection> wanted, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.WorkOrdersEdit);
        if (!await db.Jobs.AnyAsync(j => j.Id == jobId, ct)) throw new NotFoundException("Job not found.");
        if (wanted.Any(w => !Enum.IsDefined(w))) throw new BusinessRuleException("sections", "Unknown section.");
        var existing = await db.WorkSections.Include(s => s.Assignments).Where(s => s.JobId == jobId).ToListAsync(ct);
        // A job whose estimates have no spare parts carries on without a spare parts section, so it never waits for parts.
        if (wanted.Contains(WorkSection.SpareParts) && existing.All(s => s.Section != WorkSection.SpareParts)
            && !await db.EstimateLines.AnyAsync(l => l.Section == Section.Parts && db.Estimates.Any(e => e.Id == l.EstimateId && e.JobId == jobId), ct))
            throw new BusinessRuleException("sections", "This job has no spare parts on its estimates, so it doesn't need a spare parts section.");
        foreach (var s in existing.Where(s => !wanted.Contains(s.Section)))
        {
            if (s.Status != SectionStatus.NotStarted || s.JobAmount is not null)
                throw new BusinessRuleException("sections", $"{s.Section} has started and can't be removed.");
            db.WorkSections.Remove(s);
        }
        foreach (var w in wanted.Distinct().Where(w => existing.All(s => s.Section != w)))
            db.WorkSections.Add(new WorkOrderSection { JobId = jobId, Section = w, CreatedAt = clock.Now });
        Audit.Add(db, clock, actor, "set_sections", "job", jobId, existing.Select(s => s.Section.ToString()), wanted.Select(w => w.ToString()));
        await db.SaveChangesAsync(ct);
    }

    public async Task<long> UpdateSectionAsync(Actor actor, long sectionId, UpdateSectionRequest r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.WorkOrdersEdit);
        var s = await db.WorkSections.Include(x => x.Assignments).FirstOrDefaultAsync(x => x.Id == sectionId, ct)
                ?? throw new NotFoundException("Section not found.");
        if (s.Version != r.Version) throw new ConflictException("Someone else changed this section. Reload and try again.");
        if (!Enum.IsDefined(r.Status)) throw new BusinessRuleException("status", "Choose a status.");
        if (r.Assignments.Select(a => a.EmployeeId).Distinct().Count() != r.Assignments.Count)
            throw new BusinessRuleException("assignments", "The same person is on the section twice.");
        // Labour amounts belong on the costing sheet, entered by the accountant per bill from the workshop manager's paper.
        if (r.Assignments.Any(a => a.Amount is not null) || (r.JobAmount is not null && r.JobAmount != s.JobAmount))
            throw new BusinessRuleException("assignments", "Labour amounts are entered on the costing sheet, per bill. The work order keeps who is on each section.");
        var assignments = r.Assignments.Select(a => a with { Amount = (decimal?)null }).ToList();
        var jobAmount = s.JobAmount;
        if (assignments.Count > 0 && assignments.Any(a => a.SharePercent != 0))
        {
            // Shares given in percent, as before amounts were entered per person.
            if (assignments.Any(a => a.SharePercent is <= 0 or > 100)) throw new BusinessRuleException("assignments", "Each share must be between 1 and 100%.");
            if (assignments.Sum(a => a.SharePercent) != 100m) throw new BusinessRuleException("assignments", "Shares must add up to 100%.");
        }
        else if (assignments.Count > 0)
        {
            // No amounts yet: the people share the section equally until the manager gives the amounts.
            var each = Math.Round(100m / assignments.Count, 2);
            assignments = assignments.Select((a, i) => a with { SharePercent = i == assignments.Count - 1 ? 100m - each * (assignments.Count - 1) : each, Amount = null }).ToList();
        }
        var ids = r.Assignments.Select(a => a.EmployeeId).ToList();
        if (await db.Employees.CountAsync(e => ids.Contains(e.Id) && e.IsActive, ct) != ids.Count)
            throw new BusinessRuleException("assignments", "Choose active staff only.");
        if (r.Status == SectionStatus.QcPassed && s.Status != SectionStatus.QcPassed)
            throw new BusinessRuleException("status", "QC is no longer a step. Mark the section done.");

        var before = new { s.Status, s.JobAmount, s.Notes, s.JigMounting, s.BoothLineUp, assignments = s.Assignments.Select(a => new { a.EmployeeId, a.SharePercent, a.Amount }).ToList() };
        ApplyStatus(s, r.Status, actor, clock.Now);
        s.Notes = Text.Optional(r.Notes, "notes", "Notes", 1000);
        s.JobAmount = jobAmount is { } a ? Money.Round(a) : null;
        if (r.JigMounting is not null) s.JigMounting = r.JigMounting;
        if (r.BoothLineUp is not null) s.BoothLineUp = Text.Optional(r.BoothLineUp, "boothLineUp", "Booth line up", 100);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            db.Entry(s).Property(x => x.Notes).IsModified = true;
            db.WorkAssignments.RemoveRange(s.Assignments);
            await db.SaveChangesAsync(ct);
            // An amount the manager gave before 1.5.0 stays with the person until the section's team is changed.
            var kept = s.Assignments.ToDictionary(a => a.EmployeeId, a => a.Amount);
            var sameTeam = kept.Keys.Order().SequenceEqual(assignments.Select(a => a.EmployeeId).Order());
            foreach (var x in assignments) db.WorkAssignments.Add(new WorkAssignment { SectionId = s.Id, EmployeeId = x.EmployeeId, SharePercent = x.SharePercent, Amount = sameTeam ? kept[x.EmployeeId] : null });

            var job = await db.Jobs.FirstAsync(j => j.Id == s.JobId, ct);
            var all = await db.WorkSections.Where(x => x.JobId == s.JobId && x.Id != s.Id).Select(x => x.Status).ToListAsync(ct);
            all.Add(s.Status);
            AdvanceJob(job, all);

            Audit.Add(db, clock, actor, "update_section", "job", s.JobId, before,
                new { s.Section, s.Status, s.JobAmount, s.Notes, s.JigMounting, s.BoothLineUp, assignments });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("Someone else changed this section. Reload and try again."); }
        return s.JobId;
    }

    /// <summary>
    /// The painting sheet: how much of a panel each paint line pays the painter (in quarters), and the rate per panel on this
    /// job. The workshop manager notes it; the accountant enters it on the costing sheet (or the manager on the work order).
    /// The painter's pay on each bill follows.
    /// </summary>
    public async Task SavePaintAsync(Actor actor, long jobId, SavePaintRequest r, CancellationToken ct = default)
    {
        Permissions.RequireAny(actor, Permission.JobAmountsSet, Permission.CostSheetEnter);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var job = await db.Jobs.FromSqlInterpolated($"SELECT *, xmin FROM jobs WHERE id = {jobId} FOR UPDATE").FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Job not found.");
        if (job.Version != r.JobVersion) throw new ConflictException("The job has just changed. Reload it and try again.");
        if (await db.CostingSheets.AnyAsync(c => c.JobId == jobId && c.AllocatedAt != null, ct))
            throw new BusinessRuleException("paint", "The costing sheet is locked, so the painter's pay is final.");
        if (r.Rate is { } rate && rate is < 0 or > 1_000_000m) throw new BusinessRuleException("rate", "Enter the rate per panel.");
        var lineIds = await db.EstimateLines.Where(l => db.Estimates.Any(e => e.Id == l.EstimateId && e.JobId == jobId)).Select(l => l.Id).ToListAsync(ct);
        if (r.Counts.Any(c => !lineIds.Contains(c.LineId))) throw new BusinessRuleException("counts", "A line is not on this job. Reload the page.");
        // A quarter, a half, three quarters or a full panel, as the workshop manager notes it; a full paint line may count several.
        if (r.Counts.Any(c => c.Panels is < 0 or > 10 || c.Panels * 4 != Math.Floor(c.Panels * 4)))
            throw new BusinessRuleException("counts", "Panels are counted in quarters, from 0 to 10.");
        if (r.Counts.Select(c => c.LineId).Distinct().Count() != r.Counts.Count) throw new BusinessRuleException("counts", "A line is listed twice.");
        var old = await db.PaintPanelCounts.Where(c => c.JobId == jobId).ToListAsync(ct);
        var panelWork = await db.EstimateLines.Where(l => lineIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.PanelWork, ct);
        var before = new { rate = job.PaintRatePerPanel, counts = old.Select(c => new { c.LineId, c.Panels }) };
        db.PaintPanelCounts.RemoveRange(old);
        // Only counts that differ from the usual are kept, so a line keeps following its paint or touch-up setting.
        var keep = r.Counts.Where(c => c.Panels != JobWork.DefaultPanels(panelWork[c.LineId])).ToList();
        db.PaintPanelCounts.AddRange(keep.Select(c => new PaintPanelCount { LineId = c.LineId, JobId = jobId, Panels = c.Panels }));
        job.PaintRatePerPanel = r.Rate is { } x ? Money.Round(x) : null;
        Audit.Add(db, clock, actor, "paint_panels", "job", jobId, before, new { rate = job.PaintRatePerPanel, counts = keep }, jobId: jobId);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("The job has just changed. Reload it and try again."); }
        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<Employee>> EmployeesAsync(Actor actor, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        return await db.Employees.AsNoTracking().OrderBy(e => e.Name).ToListAsync(ct);
    }

    public async Task<Employee> SaveEmployeeAsync(Actor actor, long? id, EmployeeInput r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.EmployeesManage);
        if (!Enum.IsDefined(r.Trade)) throw new BusinessRuleException("trade", "Choose a trade.");
        var e = id is { } x ? await db.Employees.FirstOrDefaultAsync(v => v.Id == x, ct) ?? throw new NotFoundException("Staff member not found.")
                            : new Employee { CreatedAt = clock.Now };
        if (!Enum.IsDefined(r.PayBasis)) throw new BusinessRuleException("payBasis", "Choose how he is paid.");
        var before = id is null ? null : new { e.Name, e.Trade, e.Phone, e.IsActive, e.PayBasis };
        e.Name = Text.Required(r.Name, "name", "Name", 100);
        e.Trade = r.Trade;
        e.PayBasis = r.PayBasis;
        e.Phone = Text.Optional(r.Phone, "phone", "Phone", 40);
        e.IsActive = r.IsActive;
        if (id is null) db.Employees.Add(e);
        await db.SaveChangesAsync(ct);
        Audit.Add(db, clock, actor, id is null ? "create" : "update", "employee", e.Id, before, new { e.Name, e.Trade, e.Phone, e.IsActive, e.PayBasis });
        await db.SaveChangesAsync(ct);
        return e;
    }

    public async Task<IReadOnlyList<PanelRate>> PanelRatesAsync(Actor actor, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobAmountsSet);
        return await db.PanelRates.AsNoTracking().ToListAsync(ct);
    }

    public async Task SavePanelRatesAsync(Actor actor, IReadOnlyList<PanelRate> rates, CancellationToken ct = default)
    {
        // The workshop manager decides painter rates, so he can change them, not only the owner.
        Permissions.Require(actor, Permission.JobAmountsSet);
        if (rates.Any(r => !PanelIds.Types.Contains(r.PanelType))) throw new BusinessRuleException("rates", "Unknown panel.");
        if (rates.Any(r => r.PaintRate < 0 || r.TouchUpRate < 0)) throw new BusinessRuleException("rates", "Rates must be zero or more.");
        var old = await db.PanelRates.ToListAsync(ct);
        db.PanelRates.RemoveRange(old);
        await db.SaveChangesAsync(ct);
        db.PanelRates.AddRange(rates.GroupBy(r => r.PanelType).Select(g => new PanelRate { PanelType = g.Key, PaintRate = Money.Round(g.Last().PaintRate), TouchUpRate = Money.Round(g.Last().TouchUpRate) }));
        Audit.Add(db, clock, actor, "update", "panel_rates", "all", old.Select(o => new { o.PanelType, o.PaintRate, o.TouchUpRate }), rates);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Picture slots: the logo, then the top and bottom of the letterhead printed on the garage's documents.</summary>
    /// <summary>Picture slots: the garage logo, the letterhead top and bottom, the logo for the dark menu, and the parts dealer's logo for quotations.</summary>
    public const int LogoSlot = 1, LetterheadTop = 2, LetterheadBottom = 3, MenuLogo = 4, QuoteLogo = 5;

    public async Task<GarageLogo?> LogoAsync(CancellationToken ct = default, int slot = LogoSlot) => await db.Logo.AsNoTracking().FirstOrDefaultAsync(l => l.Id == slot, ct);

    public async Task SaveLogoAsync(Actor actor, byte[] bytes, CancellationToken ct = default, int slot = LogoSlot)
    {
        Permissions.Require(actor, Permission.SettingsManage);
        if (slot is not (LogoSlot or LetterheadTop or LetterheadBottom or MenuLogo or QuoteLogo)) throw new BusinessRuleException("slot", "Choose logo or letterhead.");
        var small = slot is LogoSlot or MenuLogo or QuoteLogo;
        var what = small ? "Logo" : "Letterhead picture";
        var max = small ? 512 * 1024 : 2 * 1024 * 1024;
        if (bytes.Length == 0 || bytes.Length > max) throw new BusinessRuleException("logo", $"{what} must be a PNG or JPEG under {(small ? "500 KB" : "2 MB")}.");
        var type = bytes is [0x89, 0x50, 0x4E, 0x47, ..] ? "image/png" : bytes is [0xFF, 0xD8, 0xFF, ..] ? "image/jpeg" : null;
        if (type is null) throw new BusinessRuleException("logo", $"{what} must be a PNG or JPEG file.");
        var row = await db.Logo.FirstOrDefaultAsync(l => l.Id == slot, ct);
        if (row is null) { row = new GarageLogo { Id = slot }; db.Logo.Add(row); }
        row.Bytes = bytes;
        row.ContentType = type;
        row.UpdatedAt = clock.Now;
        Audit.Add(db, clock, actor, "update", "logo", slot, after: new { type, bytes.Length });
        await db.SaveChangesAsync(ct);
    }
}
