using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

public sealed record PersonOnJob(long EmployeeId, string Name, Trade Trade, decimal SharePercent);

public sealed record BoardCard(long JobId, string JobNo, JobType JobType, string Province, string PlateNo, string Vehicle, string Customer,
    string? Insurer, Stage Stage, WorkSection? Section, DateTimeOffset Since, int Days, IReadOnlyList<PersonOnJob> Team,
    decimal Value, bool ValueApproved, DateOnly? PromisedOn, bool WorkBeforeApproval, int Progress,
    JobCategory Categories = JobCategory.None, long? AdvisorId = null, IReadOnlyList<long>? Workers = null, bool Overdue = false);

public sealed record AttentionItem(string Kind, string Title, string Detail, string? Link, string? LinkText);

public sealed record HomeView(int OpenJobs, int InWorkshop, int Ready, int WorkBeforeApproval, double? AvgDays, double? AvgDaysBefore,
    int FinishedLast30, IReadOnlyDictionary<Stage, int> Stages, IReadOnlyList<BoardCard> Vehicles, IReadOnlyList<AttentionItem> Attention,
    PersonalWork? Personal = null);

/// <summary>One kind of job this month: how many came in, and the gross profit of those invoiced (null when not shown).</summary>
public sealed record JobTypeLine(string Type, int Jobs, decimal? Profit);

/// <summary>
/// Work customers pay for themselves: what they still owe on personal mechanical jobs and on personal paint and denting
/// jobs, and this month's jobs and profit by kind of job.
/// </summary>
public sealed record PersonalWork(decimal DueMechanical, int DueMechanicalJobs, decimal DuePaint, int DuePaintJobs, decimal DueOnClaims, int DueOnClaimsJobs,
    IReadOnlyList<JobTypeLine> ThisMonth);

public sealed record ActivityItem(long Id, DateTimeOffset At, string? UserName, string Text, long? JobId, string? Province, string? PlateNo);

public sealed record LivePerson(string Kind, long Id, string Name, string Role, string Doing, string? Province, string? PlateNo,
    string Dot, int DoneToday);

public sealed record WeekCount(long EmployeeId, string Name, Trade Trade, int Sections);

public sealed record LiveView(IReadOnlyList<LivePerson> People, IReadOnlyList<ActivityItem> JustNow, IReadOnlyList<WeekCount> Week);

public sealed record MyJob(long SectionId, uint Version, long JobId, string JobNo, string Province, string PlateNo, string Vehicle,
    WorkSection Section, string SubNo, SectionStatus Status, decimal MySharePercent, IReadOnlyList<PersonOnJob> Others,
    IReadOnlyList<WorkTask> Tasks, int Progress, string Notes);

public sealed record EstimateRow(long Id, string EstimateNo, string Label, long JobId, string JobNo, string Province, string PlateNo,
    string Vehicle, string? Insurer, string State, int? RevisionNo, decimal EstimateTotal, decimal Approved, int PendingLines, DateTimeOffset CreatedAt);

public sealed class WorkshopService(WorkshopDb db, IClock clock)
{
    private static readonly JobStatus[] OpenStatuses = [JobStatus.Open, JobStatus.InWorkshop, JobStatus.Completed];

    private sealed record Loaded(Job Job, IReadOnlyList<WorkOrderSection> Sections, IReadOnlyList<LineOutcome> Lines,
        decimal Value, bool Approved, bool MainAssessed, DateTimeOffset? MainCreatedAt);

    private async Task<List<Loaded>> LoadAsync(IQueryable<Job> jobs, CancellationToken ct)
    {
        var list = await jobs.AsNoTracking()
            .Include(j => j.Customer).Include(j => j.Vehicle).Include(j => j.Insurer).Include(j => j.Panels)
            .Include(j => j.Estimates).ThenInclude(e => e.Lines)
            .Include(j => j.Estimates).ThenInclude(e => e.Revisions).ThenInclude(r => r.Decisions)
            .Include(j => j.Estimates).ThenInclude(e => e.Revisions).ThenInclude(r => r.Groups)
            .AsSplitQuery().ToListAsync(ct);
        var ids = list.Select(j => j.Id).ToList();
        var sections = await db.WorkSections.AsNoTracking()
            .Include(s => s.Assignments).ThenInclude(a => a.Employee).Include(s => s.TasksDone)
            .Where(s => ids.Contains(s.JobId)).AsSplitQuery().ToListAsync(ct);
        var pct = (await db.Profile.AsNoTracking().FirstOrDefaultAsync(ct))?.DefaultCustomerPercent ?? 50m;
        return list.Select(j =>
        {
            var views = j.Estimates.OrderBy(e => e.Number).Select(e => (e, v: EstimateService.BuildView(e, pct))).ToList();
            var withLines = views.Where(x => x.v.Lines.Count > 0).ToList();
            var approved = withLines.Count > 0 && withLines.All(x => x.v.Summary.RevisionNo is not null || x.e.PaidByCustomer);
            var value = views.Sum(x => x.v.Summary.RevisionNo is not null || x.e.PaidByCustomer ? x.v.Summary.InsurerTotal + x.v.Summary.CustomerTotal : x.v.Summary.EstimateTotal);
            var main = views.FirstOrDefault(x => x.e.Number == 0);
            return new Loaded(j, sections.Where(s => s.JobId == j.Id).OrderBy(s => s.Section).ToList(),
                views.SelectMany(x => x.v.Summary.Lines).ToList(), value, approved,
                main.v?.Summary.RevisionNo is not null, main.e?.CreatedAt);
        }).ToList();
    }

    private int DaysSince(DateTimeOffset t) =>
        Math.Max(0, LocalTime.Today(clock).DayNumber - DateOnly.FromDateTime(LocalTime.ToLocal(t).DateTime).DayNumber);

    private BoardCard Card(Loaded x)
    {
        var (stage, section, since) = WorkTasks.StageOf(x.Job, x.MainAssessed, x.MainCreatedAt, x.Sections);
        var team = (section ?? x.Sections.FirstOrDefault(s => s.Assignments.Count > 0))?.Assignments
            .OrderByDescending(a => a.SharePercent)
            .Select(a => new PersonOnJob(a.EmployeeId, a.Employee!.Name, a.Employee.Trade, a.SharePercent)).ToList() ?? [];
        var progress = section is null ? (stage == Stage.Ready || stage == Stage.WaitingQc ? 100 : 0)
            : WorkTasks.Progress(WorkTasks.Build(section.Section, x.Lines, x.Job, section.TasksDone), section.Status);
        var v = x.Job.Vehicle!;
        return new BoardCard(x.Job.Id, x.Job.JobNo, x.Job.JobType, v.Province, v.PlateNo, $"{v.Make} {v.Model}".Trim(), x.Job.Customer!.Name,
            x.Job.Insurer?.Name, stage, section?.Section, since, DaysSince(since), team, x.Value, x.Approved, x.Job.PromisedOn,
            x.Job.WorkAllowedBeforeApproval, progress, x.Job.Categories, x.Job.AdvisorId,
            x.Sections.SelectMany(s => s.Assignments).Select(a => a.EmployeeId).Distinct().ToList(),
            x.Job.PromisedOn is { } due && due < LocalTime.Today(clock) && stage != Stage.Ready);
    }

    public async Task<IReadOnlyList<BoardCard>> BoardAsync(Actor actor, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var loaded = await LoadAsync(db.Jobs.Where(j => OpenStatuses.Contains(j.Status)), ct);
        return loaded.Select(Card).OrderByDescending(c => c.Days).ThenBy(c => c.JobNo).ToList();
    }

    public async Task<HomeView> HomeAsync(Actor actor, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var loaded = await LoadAsync(db.Jobs.Where(j => OpenStatuses.Contains(j.Status)), ct);
        var cards = loaded.Select(Card).ToList();
        var stages = Enum.GetValues<Stage>().ToDictionary(s => s, s => cards.Count(c => c.Stage == s));

        // Average days from vehicle in to the last section done, for jobs finished in the last 30 days and the 30 before.
        var now = clock.Now;
        var recent = await db.WorkSections.AsNoTracking().Where(s => s.DoneAt >= now.AddDays(-60))
            .Select(s => s.JobId).Distinct().ToListAsync(ct);
        var finished = await db.WorkSections.AsNoTracking().Where(s => recent.Contains(s.JobId))
            .GroupBy(s => s.JobId)
            .Select(g => new { JobId = g.Key, AllDone = g.All(s => s.Status == SectionStatus.Done || s.Status == SectionStatus.QcPassed), Last = g.Max(s => s.DoneAt) })
            .ToListAsync(ct);
        var inAt = await db.Jobs.AsNoTracking().Where(j => recent.Contains(j.Id)).ToDictionaryAsync(j => j.Id, j => j.VehicleInAt, ct);
        var spans = finished.Where(f => f.AllDone && f.Last is not null)
            .Select(f => (f.Last!.Value, Days: (f.Last.Value - inAt[f.JobId]).TotalDays)).ToList();
        double? Avg(IEnumerable<double> d) { var l = d.ToList(); return l.Count == 0 ? null : Math.Round(l.Average(), 1); }
        var last30 = spans.Where(s => s.Value >= now.AddDays(-30)).ToList();

        var attention = new List<AttentionItem>();
        foreach (var c in cards.Where(c => c.Section is not null && c.Days > 3 && c.Stage is Stage.Denting or Stage.Painting or Stage.Mechanical)
                     .OrderByDescending(c => c.Days).Take(3))
        {
            var team = c.Team.Count == 0 ? "No one is assigned." : $"{string.Join(" and ", c.Team.Select(t => t.Name))}.";
            var promised = c.PromisedOn is { } p ? $" Promised for {p:ddd d MMM}." : "";
            attention.Add(new("late", $"{c.PlateNo} has been in {WorkTasks.StageName(c.Stage).ToLowerInvariant()} for {c.Days} days",
                team + promised, $"/jobs/{c.JobId}", null));
        }
        // Repaints: the accountant enters the sheet, then the workshop manager or owner decides what the painters bear.
        var enters = Permissions.Has(actor, Permission.CostSheetEnter);
        var decidesRepaint = Permissions.Has(actor, Permission.JobAmountsSet) || Roles.IsTop(actor.Role);
        if (enters || decidesRepaint)
        {
            var open = await db.Jobs.AsNoTracking().Where(j => j.JobType == JobType.Repaint && j.DeletedAt == null && j.Status != JobStatus.Cancelled)
                .Select(j => new { j.Id, j.JobNo, j.RepaintOfJobId, j.Vehicle!.PlateNo, Sheet = db.RepaintSheets.Where(s => s.JobId == j.Id).Select(s => new { s.SavedAt, s.DecidedAt, s.MaterialCost }).FirstOrDefault() })
                .Where(x => x.Sheet == null || x.Sheet.DecidedAt == null).OrderBy(x => x.Id).ToListAsync(ct);
            var toEnter = open.Where(x => x.Sheet?.SavedAt == null).ToList();
            var toDecide = open.Where(x => x.Sheet?.SavedAt != null).ToList();
            if (enters && toEnter.Count > 0)
                attention.Add(new("repaint", toEnter.Count == 1 ? $"{toEnter[0].PlateNo}: repaint costing sheet to enter" : $"{toEnter.Count} repaint costing sheets to enter",
                    $"{string.Join(", ", toEnter.Take(5).Select(x => x.JobNo))}. Saving the sheet takes the items out of stores.",
                    toEnter.Count == 1 ? $"/jobs/{toEnter[0].Id}?tab=costing" : $"/jobs/{toEnter[0].RepaintOfJobId ?? toEnter[0].Id}?tab=repaints",
                    toEnter.Count == 1 ? "Enter the sheet" : "Open the first one"));
            if (decidesRepaint)
                foreach (var x in toDecide.Take(4))
                    attention.Add(new("repaint", $"{x.PlateNo}: decide what the painters bear on repaint {x.JobNo}",
                        $"Material cost {x.Sheet!.MaterialCost:N2}. It comes off the painters' pay once you decide.", $"/jobs/{x.Id}?tab=costing", "Decide"));
        }
        // Requests to start before the assessor's approval wait for the workshop manager or owner.
        if (Permissions.Has(actor, Permission.WorkBeforeApproval))
        {
            var asked = await db.Jobs.AsNoTracking().Where(j => j.WorkRequestedAt != null && !j.WorkAllowedBeforeApproval && j.DeletedAt == null
                    && j.Status != JobStatus.Cancelled && j.Status != JobStatus.Closed)
                .OrderBy(j => j.WorkRequestedAt).Select(j => new { j.Id, j.Vehicle!.PlateNo, j.WorkAllowedBy }).ToListAsync(ct);
            foreach (var x in asked.Take(4))
                attention.Add(new("approval", $"{x.PlateNo}: asked to start work before the assessor's approval",
                    $"On the word of {x.WorkAllowedBy}. Approve or decline it on the work order.", $"/jobs/{x.Id}?tab=work", "Approve or decline"));
        }
        var wba = cards.Where(c => c.WorkBeforeApproval).ToList();
        if (wba.Count > 0)
            attention.Add(new("approval", wba.Count == 1 ? "1 job is working before assessor approval" : $"{wba.Count} jobs are working before assessor approval",
                string.Join(", ", wba.Take(6).Select(c => c.PlateNo)) + ".", wba.Count == 1 ? $"/jobs/{wba[0].JobId}" : "/jobs?flag=wba", "Open list"));
        var slow = cards.Where(c => c.Stage == Stage.WithAssessor && c.Days > 2).ToList();
        if (slow.Count > 0)
            attention.Add(new("assessor", slow.Count == 1 ? "1 estimate is with the assessor for more than 2 days" : $"{slow.Count} estimates are with the assessor for more than 2 days",
                string.Join(", ", slow.GroupBy(c => c.Insurer ?? "No insurer").Select(g => $"{g.Key} {g.Count()}")), "/estimates?state=assessor", null));
        var today = LocalTime.Today(clock);
        var overdue = cards.Where(c => c.PromisedOn is { } p && p <= today && c.Stage != Stage.Ready).ToList();
        if (overdue.Count > 0)
            attention.Add(new("promised", overdue.Count == 1 ? $"{overdue[0].PlateNo} was promised for {(overdue[0].PromisedOn == today ? "today" : overdue[0].PromisedOn!.Value.ToString("d MMM"))}" : $"{overdue.Count} vehicles promised for today or earlier are not ready",
                string.Join(", ", overdue.Take(6).Select(c => $"{c.PlateNo} in {WorkTasks.StageName(c.Stage).ToLowerInvariant()}")) + ".",
                overdue.Count == 1 ? $"/jobs/{overdue[0].JobId}" : "/workshop", null));
        var backup = await db.BackupDevices.AsNoTracking().Where(d => d.RevokedAt == null).Select(d => d.LastCopyAt).ToListAsync(ct);
        var pendingFiles = await db.JobDocuments.AsNoTracking().CountAsync(d => d.DeletedAt == null && d.PcCopiedAt == null, ct);
        var lastCopy = backup.Max();
        if (pendingFiles > 0 && (lastCopy is null || lastCopy < now.AddDays(-3)))
            attention.Add(new("backup", lastCopy is null ? "The office PC has not copied any documents yet" : $"The office PC last copied documents on {LocalTime.ToLocal(lastCopy.Value):d MMM}",
                $"{pendingFiles} files are only on the server. Check that Workshop Desk Backup runs on the office PC.", "/settings#backup", null));

        PersonalWork? personal = null;
        if (Permissions.Has(actor, Permission.MoneyView))
        {
            // What customers still owe on their own bills, by the kind of job.
            var owed = await db.Invoices.AsNoTracking().Where(i => i.Kind == InvoiceKind.Customer && i.Total > i.Received + i.Deducted + i.Credited)
                .Join(db.Jobs, i => i.JobId, j => j.Id, (i, j) => new { Balance = i.Total - i.Received - i.Deducted - i.Credited, j.Id, j.JobType, j.Categories }).ToListAsync(ct);
            bool Mech(JobType t, JobCategory c) => c == JobCategory.Mechanical || (c == JobCategory.None && t == JobType.Mechanical);
            var mech = owed.Where(x => x.JobType != JobType.Insurance && Mech(x.JobType, x.Categories)).ToList();
            var paint = owed.Where(x => x.JobType != JobType.Insurance && !Mech(x.JobType, x.Categories)).ToList();
            var claims = owed.Where(x => x.JobType == JobType.Insurance).ToList();
            var day = LocalTime.Today(clock);
            var monthStart = new DateTimeOffset(new DateOnly(day.Year, day.Month, 1).ToDateTime(TimeOnly.MinValue), LocalTime.Offset).ToUniversalTime();
            var came = await db.Jobs.AsNoTracking().Where(j => j.VehicleInAt >= monthStart && j.DeletedAt == null && j.Status != JobStatus.Cancelled && j.JobType != JobType.Repaint)
                .GroupBy(j => j.JobType).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
            var profit = Permissions.Has(actor, Permission.ProfitView) ? (await new ReportsService(db, clock).ProfitAsync(actor, null, ct)).ByType : null;
            decimal? P(string name) => profit?.FirstOrDefault(x => x.Type == name).Gross;
            personal = new PersonalWork(mech.Sum(x => x.Balance), mech.Select(x => x.Id).Distinct().Count(), paint.Sum(x => x.Balance), paint.Select(x => x.Id).Distinct().Count(),
                claims.Sum(x => x.Balance), claims.Select(x => x.Id).Distinct().Count(),
                [
                    new("Personal mechanical", came.GetValueOrDefault(JobType.Mechanical), P("Mechanical")),
                    new("Personal paint and denting", came.GetValueOrDefault(JobType.Personal), P("Personal body and paint")),
                    new("Insurance", came.GetValueOrDefault(JobType.Insurance), P("Insurance")),
                ]);
        }
        return new HomeView(cards.Count,
            cards.Count(c => c.Stage is Stage.Parts or Stage.Denting or Stage.Painting or Stage.Mechanical or Stage.WaitingQc),
            stages[Stage.Ready], wba.Count, Avg(last30.Select(s => s.Days)), Avg(spans.Except(last30).Select(s => s.Days)), last30.Count,
            stages, cards.OrderBy(c => c.Stage).ThenByDescending(c => c.Days).Take(12).ToList(), attention, personal);
    }

    public async Task<IReadOnlyList<ActivityItem>> ActivityAsync(Actor actor, long jobId, int take, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var rows = await db.Audit.AsNoTracking().Where(a => a.JobId == jobId && a.Action != "open").OrderByDescending(a => a.Id).Take(Math.Clamp(take, 1, 200)).ToListAsync(ct);
        return await DescribeAsync(rows, ct);
    }

    /// <summary>The owner's log: everything done in the garage, newest first, optionally for one day range or one job.</summary>
    public async Task<IReadOnlyList<ActivityItem>> LogAsync(Actor actor, DateOnly? from, DateOnly? to, string? jobNo, long? before, int take, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.AuditView);
        var q = db.Audit.AsNoTracking().Where(a => a.Action != "open");
        if (before is { } b) q = q.Where(a => a.Id < b);
        if (from is { } f) { var start = LocalTime.StartOf(f); q = q.Where(a => a.At >= start); }
        if (to is { } t) { var end = LocalTime.StartOf(t.AddDays(1)); q = q.Where(a => a.At < end); }
        if (!string.IsNullOrWhiteSpace(jobNo))
        {
            var key = jobNo.Trim();
            var ids = await db.Jobs.IgnoreQueryFilters().Where(j => j.JobNo.Contains(key)).Select(j => j.Id).Take(50).ToListAsync(ct);
            q = q.Where(a => a.JobId != null && ids.Contains(a.JobId.Value));
        }
        var rows = await q.OrderByDescending(a => a.Id).Take(Math.Clamp(take, 1, 200)).ToListAsync(ct);
        return await DescribeAsync(rows, ct);
    }

    private async Task<List<ActivityItem>> DescribeAsync(List<AuditEntry> rows, CancellationToken ct)
    {
        var userIds = rows.Where(r => r.UserId is not null).Select(r => r.UserId!.Value).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        var jobIds = rows.Where(r => r.JobId is not null).Select(r => r.JobId!.Value).Distinct().ToList();
        var plates = await db.Jobs.AsNoTracking().Where(j => jobIds.Contains(j.Id))
            .Select(j => new { j.Id, j.Vehicle!.Province, j.Vehicle.PlateNo }).ToDictionaryAsync(j => j.Id, ct);
        return rows.Select(r =>
        {
            var p = r.JobId is { } jid && plates.TryGetValue(jid, out var v) ? v : null;
            return new ActivityItem(r.Id, r.At, r.UserId is { } u ? names.GetValueOrDefault(u) : null, Describe(r), r.JobId, p?.Province, p?.PlateNo);
        }).ToList();
    }

    private static readonly Dictionary<string, string> SectionWords = new()
    {
        ["Denting"] = "denting", ["Painting"] = "painting", ["SpareParts"] = "spare parts", ["Mechanical"] = "mechanical", ["Misc"] = "miscellaneous",
    };

    /// <summary>Plain sentence for an audit row, used on the job card and the live board.</summary>
    public static string Describe(AuditEntry a)
    {
        JsonElement? after = null;
        try { if (a.After is not null) after = JsonDocument.Parse(a.After).RootElement; } catch (JsonException) { }
        string Prop(string name) => after is { ValueKind: JsonValueKind.Object } o && o.TryGetProperty(name, out var v) ? v.ToString() : "";
        var section = SectionWords.GetValueOrDefault(Prop("section"), Prop("section").ToLowerInvariant());
        return (a.Action, a.Entity) switch
        {
            ("create", "job") => "opened the job",
            ("update", "job") => "changed the job details",
            ("status_closed", _) => "closed the job",
            ("status_cancelled", _) => "cancelled the job",
            ("status_completed", _) => "marked the job completed",
            ("status_open", _) or ("status_inworkshop", _) => "reopened the job",
            ("work_allowed", _) => "allowed work to start before the assessor's approval",
            ("work_allowed_cleared", _) => "stopped work before the assessor's approval",
            ("work_requested", _) => "asked to start work before the assessor's approval",
            ("work_request_declined", _) => "declined starting work before the assessor's approval",
            ("paint_panels", _) => "counted the panels for the painter",
            ("salvage_add", _) => $"kept an old part for salvage",
            ("salvage_sell", _) => $"sold a salvage part for {Prop("SalePrice")}",
            ("salvage_scrap", _) => "scrapped a salvage part",
            ("salvage_undo", _) => "put a salvage part back in the yard",
            ("save_panels", _) => "marked panels on the car diagram",
            ("add_supplementary", _) => "added a supplementary estimate",
            ("add_customer_work", _) => "added work the customer pays for",
            ("add_claim", _) => "added another insurance claim",
            ("add_dr_supplementary", _) => "opened the DR supplementary",
            ("move_to_dr", _) => "moved DR parts to the DR supplementary",
            ("set_advisor", _) => "set the service advisor",
            ("costing_painter", _) => "named the painter on the costing sheet",
            ("delete_job", _) => "deleted the job",
            ("print_letter", _) => Prop("kind") switch
            {
                "claim-release" => "printed the claim release letter",
                "claim-and-towing" => "printed the claim and towing release letter",
                "towing-release" => "printed the towing charges letter",
                "advance-customer" => "printed the customer's advance payment request",
                "advance-garage" => "printed the garage's advance payment request",
                "delivery-order" => "printed the delivery order request",
                _ => "printed a letter",
            },
            ("opening_stock", _) => "entered opening stock",
            ("update", "insurer") => "changed an insurer",
            ("add_line", _) => "added an estimate line",
            ("update_line", _) => "changed an estimate line",
            ("delete_line", _) => "removed an estimate line",
            ("start_revision", _) => "started an assessor revision",
            ("lock_revision", _) => $"saved assessor revision {Prop("revisionNo")}",
            ("discard_revision", _) => "discarded an assessor revision",
            ("set_sections", _) => "changed the work order sections",
            ("update_section", _) or ("section_status", _) => Prop("status") switch
            {
                "InProgress" => $"started {section}",
                "Done" => $"finished {section}",
                "QcPassed" => $"passed QC for {section}",
                _ => $"updated {section}",
            },
            ("tick_task", _) => Prop("done") == "True" ? $"ticked {Prop("text")}" : $"unticked {Prop("text")}",
            ("upload", "job_document") => $"attached {Prop("fileName")}",
            ("replace", "job_document") => $"replaced a document with {Prop("fileName")}",
            ("open", "job_document") => $"opened {Prop("fileName")}",
            ("auto_sections", "job") => "filled the work order from the estimate",
            ("delete", "job_document") => "removed a document",
            ("save_inventory", _) => "saved the vehicle check-in",
            ("closed_without_documents", _) => "closed the job with documents missing",
            ("sign_in", _) => "signed in",
            ("create", "user") => "added a login",
            ("activate", "user") => "switched a login on",
            ("deactivate", "user") => "switched a login off",
            ("link_staff", _) => "linked a login to a staff member",
            ("create", "employee") => "added a staff member",
            ("update", "employee") => "changed a staff member",
            ("create", "insurer") => "added an insurer",
            ("create", "customer") => "added a customer",
            ("create", "vehicle") => "added a vehicle",
            ("change_owner", _) => "changed the owner of a vehicle",
            ("create", "backup_device") => "added an office PC for the document copy",
            ("revoke", "backup_device") => "removed an office PC from the document copy",
            ("update", "profile") => "changed the garage details",
            ("update", "logo") => "changed the garage logo",
            ("update", "panel_rates") => "changed the panel rates",
            ("save_quotes", _) => "saved shop prices for parts",
            ("send_quotation", _) => "sent the parts quotation to the assessor",
            ("assessor_prices", _) => "entered the parts prices the assessor allowed",
            ("save_purchases", _) => "recorded parts bought",
            ("pay_bill", _) => "paid a shop bill",
            ("cancel_bill", _) => "cancelled a shop bill",
            ("goods_received", _) => "received goods into stores",
            ("receive_part", _) => "received a part into stores",
            ("allocate_part", _) => "put a part on the job",
            ("request_material", _) => "asked stores for material",
            ("approve_extra", _) => "approved extra material",
            ("issue", "material_request") => "issued material from stores",
            ("adjust", _) => "corrected a stock count",
            ("paint_mix", _) => "mixed paint",
            ("hand_over_costing", _) => "handed over the costing sheet",
            ("outside_work", _) => "added outside work",
            ("allocate_costing", _) => "shared job pay to the workers",
            // Amounts are left out on purpose: technicians see the job's activity too.
            ("create_invoice", _) => Prop("kind") == "Customer" ? $"made customer bill {Prop("number")}" : $"made invoice {Prop("number")}",
            ("receive", "invoice") => "recorded a payment",
            ("advance", _) => "took an advance",
            ("credit_note", _) => $"issued credit note {Prop("number")}",
            _ => a.Action.Replace('_', ' '),
        };
    }

    public async Task<LiveView> LiveAsync(Actor actor, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.LiveBoardView);
        var now = clock.Now;
        // Postgres takes UTC only, so local midnight is converted before it is used in a query.
        var localMidnight = new DateTimeOffset(LocalTime.Today(clock).ToDateTime(TimeOnly.MinValue), LocalTime.Offset);
        var todayStart = localMidnight.ToUniversalTime();
        var weekStart = localMidnight.AddDays(-(((int)localMidnight.DayOfWeek + 6) % 7)).ToUniversalTime();

        var people = new List<LivePerson>();
        var users = await db.Users.AsNoTracking().Where(u => u.IsActive && u.EmployeeId == null).OrderBy(u => u.DisplayName).ToListAsync(ct);
        var today = await db.Audit.AsNoTracking().Where(a => a.At >= todayStart && a.UserId != null).OrderByDescending(a => a.Id).ToListAsync(ct);
        var described = await DescribeAsync(today, ct);
        foreach (var u in users)
        {
            var mine = described.Where((d, i) => today[i].UserId == u.Id).ToList();
            var last = mine.FirstOrDefault();
            var dot = last is null ? "idle" : last.At >= now.AddMinutes(-30) ? "working" : "waiting";
            people.Add(new LivePerson("user", u.Id, u.DisplayName, u.Role.ToString(), last is null ? "Not signed in today" : Capital(last.Text),
                last?.Province, last?.PlateNo, dot, mine.Count));
        }

        var sections = await db.WorkSections.AsNoTracking().Include(s => s.Assignments)
            .Where(s => s.Status == SectionStatus.InProgress || s.DoneAt >= weekStart)
            .Join(db.Jobs, s => s.JobId, j => j.Id, (s, j) => new { s, j.Vehicle!.Province, j.Vehicle.PlateNo })
            .ToListAsync(ct);
        var staff = await db.Employees.AsNoTracking().Where(e => e.IsActive && e.Trade != Trade.Office && e.Trade != Trade.Manager)
            .OrderBy(e => e.Name).ToListAsync(ct);
        var week = new List<WeekCount>();
        foreach (var e in staff)
        {
            var mine = sections.Where(x => x.s.Assignments.Any(a => a.EmployeeId == e.Id)).ToList();
            var working = mine.Where(x => x.s.Status == SectionStatus.InProgress).OrderBy(x => x.s.StartedAt).FirstOrDefault();
            var dot = working is null ? "waiting" : working.s.StartedAt < now.AddDays(-3) ? "late" : "working";
            people.Add(new LivePerson("staff", e.Id, e.Name, e.Trade.ToString(),
                working is null ? "No section in progress" : Capital(SectionWords[working.s.Section.ToString()]),
                working?.Province, working?.PlateNo, dot, mine.Count(x => x.s.DoneAt >= todayStart)));
            var n = mine.Count(x => x.s.DoneAt >= weekStart);
            if (n > 0) week.Add(new WeekCount(e.Id, e.Name, e.Trade, n));
        }

        var recent = await db.Audit.AsNoTracking().Where(a => a.UserId != null && a.Action != "sign_in" && a.Action != "open").OrderByDescending(a => a.Id).Take(12).ToListAsync(ct);
        return new LiveView(people, await DescribeAsync(recent, ct), week.OrderByDescending(w => w.Sections).ToList());
    }

    private static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    public async Task<IReadOnlyList<MyJob>> MyJobsAsync(Actor actor, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var employeeId = await db.Users.AsNoTracking().Where(u => u.Id == actor.UserId).Select(u => u.EmployeeId).FirstOrDefaultAsync(ct);
        if (employeeId is null) return [];
        var weekAgo = clock.Now.AddDays(-7);
        var sectionIds = await db.WorkAssignments.AsNoTracking().Where(a => a.EmployeeId == employeeId)
            .Join(db.WorkSections, a => a.SectionId, s => s.Id, (a, s) => s)
            // Status is stored as text, so the database compares names, never order.
            .Where(s => (s.Status != SectionStatus.Done && s.Status != SectionStatus.QcPassed) || s.DoneAt >= weekAgo).Select(s => s.JobId).Distinct().ToListAsync(ct);
        var loaded = await LoadAsync(db.Jobs.Where(j => sectionIds.Contains(j.Id)), ct);
        var result = new List<MyJob>();
        foreach (var x in loaded)
            foreach (var s in x.Sections.Where(s => s.Assignments.Any(a => a.EmployeeId == employeeId)))
            {
                var tasks = WorkTasks.Build(s.Section, x.Lines, x.Job, s.TasksDone);
                var v = x.Job.Vehicle!;
                result.Add(new MyJob(s.Id, s.Version, x.Job.Id, x.Job.JobNo, v.Province, v.PlateNo, $"{v.Make} {v.Model}".Trim(), s.Section,
                    $"{x.Job.JobNo}-{WorkOrderService.Code(s.Section)}", s.Status, s.Assignments.First(a => a.EmployeeId == employeeId).SharePercent,
                    s.Assignments.Where(a => a.EmployeeId != employeeId).Select(a => new PersonOnJob(a.EmployeeId, a.Employee!.Name, a.Employee.Trade, a.SharePercent)).ToList(),
                    tasks, WorkTasks.Progress(tasks, s.Status), s.Notes));
            }
        return result.OrderBy(r => r.Status >= SectionStatus.Done).ThenByDescending(r => r.Status == SectionStatus.InProgress).ThenBy(r => r.JobNo).ToList();
    }

    /// <summary>Ticks or unticks an item. The workshop manager, or a technician on that section, can do it.</summary>
    public async Task<WorkTask> TickAsync(Actor actor, long sectionId, string key, bool done, CancellationToken ct = default)
    {
        var s = await db.WorkSections.Include(x => x.Assignments).Include(x => x.TasksDone).FirstOrDefaultAsync(x => x.Id == sectionId, ct)
                ?? throw new NotFoundException("Section not found.");
        await RequireOnSectionAsync(actor, s, ct);
        if (s.Status >= SectionStatus.Done && !Permissions.Has(actor, Permission.WorkOrdersEdit))
            throw new BusinessRuleException("status", "This section is done. Ask the workshop manager to reopen it.");
        var loaded = (await LoadAsync(db.Jobs.Where(j => j.Id == s.JobId), ct)).Single();
        var task = WorkTasks.Build(s.Section, loaded.Lines, loaded.Job, s.TasksDone).FirstOrDefault(t => t.Key == key)
                   ?? throw new BusinessRuleException("task", "This item is no longer on the work order. Reload the page.");
        var existing = s.TasksDone.FirstOrDefault(t => t.TaskKey == key);
        if (done && existing is null) db.WorkTasksDone.Add(new WorkTaskDone { SectionId = s.Id, TaskKey = key, DoneAt = clock.Now, DoneBy = actor.UserId });
        if (!done && existing is not null) db.WorkTasksDone.Remove(existing);
        // A paint line ticked against its car panel before 1.5.0 is unticked by removing that older tick.
        if (!done && existing is null && key.StartsWith('L') && long.TryParse(key[1..], out var lineId))
        {
            var pl = await db.EstimateLines.AsNoTracking().Where(l => l.Id == lineId).Select(l => new { l.PanelId, l.PanelWork }).FirstOrDefaultAsync(ct);
            var legacy = pl is { PanelId.Length: > 0 } ? s.TasksDone.FirstOrDefault(t => t.TaskKey == $"{(pl.PanelWork == PanelWork.TouchUp ? 'T' : 'P')}{pl.PanelId}") : null;
            if (legacy is not null) db.WorkTasksDone.Remove(legacy);
        }
        if (done && s.Status == SectionStatus.NotStarted)
        {
            s.Status = SectionStatus.InProgress;
            s.StartedAt ??= clock.Now;
            var job = await db.Jobs.FirstAsync(j => j.Id == s.JobId, ct);
            if (job.Status == JobStatus.Open) job.Status = JobStatus.InWorkshop;
        }
        Audit.Add(db, clock, actor, "tick_task", "work_section", s.Id, after: new { section = s.Section, key, text = task.Text, done }, jobId: s.JobId);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { throw new ConflictException("Someone else changed this item. Reload and try again."); }
        return task with { Done = done, DoneAt = done ? clock.Now : null };
    }

    /// <summary>
    /// Moves a section along. The workshop manager can set any status and reopen a finished section.
    /// A technician on the section can start it and mark it done, nothing else.
    /// </summary>
    public async Task<long> MoveAsync(Actor actor, long sectionId, uint version, SectionStatus status, CancellationToken ct = default)
    {
        var s = await db.WorkSections.Include(x => x.Assignments).FirstOrDefaultAsync(x => x.Id == sectionId, ct)
                ?? throw new NotFoundException("Section not found.");
        if (s.Version != version) throw new ConflictException("Someone else changed this section. Reload and try again.");
        if (!Enum.IsDefined(status)) throw new BusinessRuleException("status", "Choose a status.");
        var manager = Permissions.Has(actor, Permission.WorkOrdersEdit);
        await RequireOnSectionAsync(actor, s, ct);
        if (!manager && status is not (SectionStatus.InProgress or SectionStatus.Done))
            throw new ForbiddenException("Only the workshop manager can reopen a section.");
        if (!manager && s.Status >= SectionStatus.Done)
            throw new ForbiddenException("This section is done. Only the workshop manager can reopen it.");
        if (status == SectionStatus.QcPassed && s.Status != SectionStatus.QcPassed)
            throw new BusinessRuleException("status", "QC is no longer a step. Mark the section done.");
        var before = new { s.Status };
        var job = await db.Jobs.FirstAsync(j => j.Id == s.JobId, ct);
        var others = await db.WorkSections.Where(x => x.JobId == s.JobId && x.Id != s.Id).Select(x => x.Status).ToListAsync(ct);
        WorkOrderService.ApplyStatus(s, status, actor, clock.Now);
        WorkOrderService.AdvanceJob(job, [.. others, s.Status]);
        Audit.Add(db, clock, actor, "section_status", "work_section", s.Id, before, new { section = s.Section, status }, s.JobId);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("Someone else changed this section. Reload and try again."); }
        return s.JobId;
    }

    private async Task RequireOnSectionAsync(Actor actor, WorkOrderSection s, CancellationToken ct)
    {
        if (Permissions.Has(actor, Permission.WorkOrdersEdit)) return;
        var employeeId = await db.Users.AsNoTracking().Where(u => u.Id == actor.UserId).Select(u => u.EmployeeId).FirstOrDefaultAsync(ct);
        if (employeeId is null || s.Assignments.All(a => a.EmployeeId != employeeId))
            throw new ForbiddenException("You can only update sections you are working on.");
    }

    public async Task<IReadOnlyList<EstimateRow>> EstimatesAsync(Actor actor, string? state, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var loaded = await db.Estimates.AsNoTracking()
            .Where(e => e.Job!.Status != JobStatus.Cancelled && (e.Job.Status != JobStatus.Closed || e.CreatedAt >= clock.Now.AddDays(-90)))
            .Include(e => e.Lines).Include(e => e.Revisions).ThenInclude(r => r.Decisions).Include(e => e.Revisions).ThenInclude(r => r.Groups)
            .Include(e => e.Job!).ThenInclude(j => j.Vehicle).Include(e => e.Job!).ThenInclude(j => j.Insurer)
            .AsSplitQuery().OrderByDescending(e => e.CreatedAt).Take(300).ToListAsync(ct);
        var pct = (await db.Profile.AsNoTracking().FirstOrDefaultAsync(ct))?.DefaultCustomerPercent ?? 50m;
        var rows = loaded.Select(e =>
        {
            var v = EstimateService.BuildView(e, pct);
            var st = v.Lines.Count == 0 ? "draft"
                : v.OpenRevisionId is not null ? "entering"
                : e.PaidByCustomer ? "approved"
                : v.Summary.RevisionNo is null ? (e.Job!.JobType == JobType.Insurance ? "assessor" : "customer")
                : v.Summary.PendingLines > 0 ? "pending" : "approved";
            var j = e.Job!;
            return new EstimateRow(e.Id, e.EstimateNo, e.Label, j.Id, j.JobNo, j.Vehicle!.Province, j.Vehicle.PlateNo,
                $"{j.Vehicle.Make} {j.Vehicle.Model}".Trim(), j.Insurer?.Name, st, v.Summary.RevisionNo, v.Summary.EstimateTotal,
                v.Summary.InsurerTotal + v.Summary.CustomerTotal, v.Summary.PendingLines, e.CreatedAt);
        });
        return state is { Length: > 0 } ? rows.Where(r => r.State == state).ToList() : rows.ToList();
    }
}
