using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

/// <summary>A line as typed. Version is the line's version when it was loaded; it is needed to change a line, not to add one.</summary>
public sealed record LineInput(int? LineNo, Section Section, string? Description, PartBasis Basis, decimal Quantity, decimal Amount, string? PanelId = null, PanelWork? PanelWork = null, uint? Version = null);

public sealed record RevisionHeader(DateOnly VisitDate, string? AssessorName, string? Pen, string? Notes);

public sealed record DecisionInput(long LineId, AssessorCode Code, PartBasis Basis, decimal? AllowedAmount,
    Section? MovedToSection, string? GroupLabel, int? RefLineNo, decimal? CustomerPercent, string? Remark, bool GarageBears = false);

public sealed record GroupInput(string Label, decimal AllowedAmount);

public sealed record SaveRevisionRequest(uint Version, RevisionHeader Header, IReadOnlyList<DecisionInput> Decisions, IReadOnlyList<GroupInput> Groups);

public sealed record EstimateView(Estimate Estimate, IReadOnlyList<EstimateLine> Lines, IReadOnlyList<Revision> Revisions,
    EstimateSummary Summary, long? OpenRevisionId, IReadOnlyList<long> LockedLineIds);

public sealed record LineSuggestion(string Description, Section Section, int Used, decimal LastAmount);

public sealed record NewClaimInput(long InsurerId, string? ClaimNo, string? PolicyNo, DateOnly? AccidentDate);

public sealed class EstimateService(WorkshopDb db, IClock clock)
{
    public async Task<decimal> DefaultCustomerPercentAsync(CancellationToken ct) =>
        (await db.Profile.AsNoTracking().FirstOrDefaultAsync(ct))?.DefaultCustomerPercent ?? 50m;

    public async Task<EstimateView> GetAsync(Actor actor, long estimateId, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var est = await db.Estimates.AsNoTracking()
            .Include(e => e.Lines)
            .Include(e => e.Revisions).ThenInclude(r => r.Decisions)
            .Include(e => e.Revisions).ThenInclude(r => r.Groups)
            .AsSplitQuery()
            .FirstOrDefaultAsync(e => e.Id == estimateId, ct) ?? throw new NotFoundException("Estimate not found.");
        return BuildView(est, await DefaultCustomerPercentAsync(ct));
    }

    /// <summary>
    /// "DR" or "TR" when a locked assessor visit marked the line for a dismantle report or a test run. It stays with the
    /// line after he decides it, so the work order and the invoice can show it apart.
    /// </summary>
    /// <summary>DR or TR when the line was marked so: moved to a DR supplementary, or marked in any locked revision.</summary>
    public static string ReportOf(Estimate est, long lineId)
    {
        var line = est.Lines.FirstOrDefault(l => l.Id == lineId);
        return line is { Report.Length: > 0 } ? line.Report : ReportOf(est.Revisions, lineId);
    }

    public static string ReportOf(IEnumerable<Revision> revisions, long lineId)
    {
        var codes = revisions.Where(r => r.IsLocked).SelectMany(r => r.Decisions).Where(d => d.LineId == lineId).Select(d => d.Code).ToList();
        return codes.Contains(AssessorCode.DismantleReport) ? "DR" : codes.Contains(AssessorCode.TestRun) ? "TR" : "";
    }

    public static EstimateView BuildView(Estimate est, decimal defaultPercent)
    {
        var revisions = est.Revisions.OrderBy(r => r.RevisionNo).ToList();
        var latest = revisions.LastOrDefault(r => r.IsLocked);
        var summary = EstimateCalculator.Summarise(est.Lines, latest, defaultPercent, est.PaidByCustomer);
        var locked = revisions.Where(r => r.IsLocked).SelectMany(r => r.Decisions).Select(d => d.LineId).Distinct().ToList();
        return new(est, est.Lines.OrderBy(l => l.LineNo).ToList(), revisions, summary,
            revisions.FirstOrDefault(r => !r.IsLocked)?.Id, locked);
    }

    public async Task<EstimateLine> AddLineAsync(Actor actor, long estimateId, LineInput input, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.EstimatesEdit);
        // People adding lines to the same estimate at the same moment take turns, so each gets the next number.
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockEstimateAsync(estimateId, ct);
        var est = await db.Estimates.Include(e => e.Lines).FirstOrDefaultAsync(e => e.Id == estimateId, ct)
                  ?? throw new NotFoundException("Estimate not found.");
        if (est.IsDr) throw new BusinessRuleException("estimate", "The DR supplementary holds only the parts the assessor marked DR or TR. Add new work to a supplementary.");
        var line = new EstimateLine { EstimateId = est.Id };
        Apply(line, input, est.Lines);
        db.EstimateLines.Add(line);
        await db.SaveChangesAsync(ct);
        Audit.Add(db, clock, actor, "add_line", "estimate", est.Id, after: line, jobId: est.JobId);
        await db.SaveChangesAsync(ct);
        // The work order is made from the estimate as soon as lines are entered. A paint line also marks the car diagram.
        if (line.PanelId.Length > 0) await PanelIds.MarkPaintAsync(db, est.JobId, line.PanelId, line.PanelWork!.Value, ct);
        await WorkOrderService.AddNeededSectionsAsync(db, clock, actor, est.JobId, ct);
        await tx.CommitAsync(ct);
        return line;
    }

    public async Task<EstimateLine> UpdateLineAsync(Actor actor, long lineId, LineInput input, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.EstimatesEdit);
        var estimateId = await db.EstimateLines.Where(l => l.Id == lineId).Select(l => (long?)l.EstimateId).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Line not found.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockEstimateAsync(estimateId, ct);
        var line = await db.EstimateLines.FirstOrDefaultAsync(l => l.Id == lineId, ct) ?? throw new NotFoundException("Line not found.");
        if (input.Version is not { } v) throw new BusinessRuleException("version", "Reload the estimate before changing this line.");
        if (line.Version != v) throw new ConflictException("Someone else changed this line. Reload the estimate and try again.");
        EnsureNotDr(line);
        await EnsureNotWithAssessor(line.Id, ct);
        var siblings = await db.EstimateLines.Where(l => l.EstimateId == line.EstimateId && l.Id != line.Id).ToListAsync(ct);
        var before = new { line.LineNo, line.Section, line.Description, line.Basis, line.Quantity, line.Amount };
        Apply(line, input, siblings);
        Audit.Add(db, clock, actor, "update_line", "estimate", line.EstimateId, before, line, await JobIdOf(line.EstimateId, ct));
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("Someone else changed this line. Reload the estimate and try again."); }
        // A line moved to another section (body repair to mechanical repair) may need that section on the work order.
        if (before.Section != line.Section)
            await WorkOrderService.AddNeededSectionsAsync(db, clock, actor, await JobIdOf(line.EstimateId, ct), ct);
        await tx.CommitAsync(ct);
        return line;
    }

    public async Task DeleteLineAsync(Actor actor, long lineId, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.EstimatesEdit);
        var estimateId = await db.EstimateLines.Where(l => l.Id == lineId).Select(l => (long?)l.EstimateId).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Line not found.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockEstimateAsync(estimateId, ct);
        var line = await db.EstimateLines.FirstOrDefaultAsync(l => l.Id == lineId, ct) ?? throw new NotFoundException("Line not found.");
        EnsureNotDr(line);
        if (await db.RevisionDecisions.AnyAsync(d => d.LineId == lineId, ct))
            throw new BusinessRuleException("line", "This line is already on an assessor revision and can't be removed. Mark it as deleted in the next revision.");
        db.EstimateLines.Remove(line);
        Audit.Add(db, clock, actor, "delete_line", "estimate", line.EstimateId, line, jobId: await JobIdOf(line.EstimateId, ct));
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Holds the estimate's row until the transaction ends, so changes to its lines happen one at a time.</summary>
    private Task LockEstimateAsync(long estimateId, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM estimates WHERE id = {estimateId} FOR UPDATE", ct);

    private Task<long> JobIdOf(long estimateId, CancellationToken ct) =>
        db.Estimates.Where(e => e.Id == estimateId).Select(e => e.JobId).FirstAsync(ct);

    private static void EnsureNotDr(EstimateLine line)
    {
        if (line.MovedToDr) throw new BusinessRuleException("line", "This part was moved to the DR supplementary. Change it there.");
        if (line.SourceLineId is not null) throw new BusinessRuleException("line", "This part came from the assessor's DR mark. He decides it in the next revision of the DR supplementary.");
    }

    private async Task EnsureNotWithAssessor(long lineId, CancellationToken ct)
    {
        var used = await db.RevisionDecisions.AnyAsync(d => d.LineId == lineId &&
            db.Revisions.Any(r => r.Id == d.RevisionId && r.IsLocked), ct);
        if (used) throw new BusinessRuleException("line", "This line has been through the assessor and can't be changed. Use the next revision or a supplementary.");
    }

    private static void Apply(EstimateLine line, LineInput input, IEnumerable<EstimateLine> siblings)
    {
        if (!Enum.IsDefined(input.Section)) throw new BusinessRuleException("section", "Choose a section.");
        if (!Enum.IsDefined(input.Basis)) throw new BusinessRuleException("basis", "Choose RC, SH, AP or MR.");
        if (input.Amount < 0) throw new BusinessRuleException("amount", "Amount can't be negative.");
        if (input.Amount > 100_000_000m) throw new BusinessRuleException("amount", "Amount is too large.");
        if (input.Quantity <= 0) throw new BusinessRuleException("quantity", "Quantity must be more than zero.");
        var no = input.LineNo ?? (siblings.Select(s => s.LineNo).DefaultIfEmpty(0).Max() + 1);
        if (no <= 0) throw new BusinessRuleException("lineNo", "Line number must be more than zero.");
        if (siblings.Any(s => s.LineNo == no && s.Id != line.Id)) throw new BusinessRuleException("lineNo", $"Line {no} already exists.");
        line.LineNo = no;
        line.Section = input.Section;
        line.Description = Text.Required(input.Description, "description", "Description", 200);
        // The assessor can mark any line MR or RC, not only spare parts.
        line.Basis = input.Basis;
        // A paint line can name its panel on the car diagram, or "full" for a full paint, and say paint or touch up.
        line.PanelId = input.Section == Section.Paint ? Text.Optional(input.PanelId, "panelId", "Panel", 30) : "";
        if (line.PanelId.Length > 0 && !PanelIds.IsPaintTarget(line.PanelId)) throw new BusinessRuleException("panelId", "Choose a panel from the list.");
        line.PanelWork = line.PanelId.Length == 0 ? null : input.PanelWork is Domain.PanelWork.TouchUp ? Domain.PanelWork.TouchUp : Domain.PanelWork.Paint;
        line.Quantity = Money.RoundQty(input.Quantity);
        line.Amount = Money.Round(input.Amount);
    }

    public async Task<Estimate> AddSupplementaryAsync(Actor actor, long jobId, CancellationToken ct = default, bool paidByCustomer = false, long? claimEstimateId = null)
    {
        Permissions.Require(actor, Permission.EstimatesEdit);
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var ests = await db.Estimates.Where(e => e.JobId == jobId).ToListAsync(ct);
        var main = ests.FirstOrDefault(e => e.Number == 0) ?? throw new NotFoundException("Job not found.");
        var n = ests.Max(e => e.Number) + 1;
        var job = await db.Jobs.AsNoTracking().FirstAsync(j => j.Id == jobId, ct);
        if (job.JobType == JobType.Repaint) throw new BusinessRuleException("job", "A repaint is the garage's own cost. It has no further estimates.");
        var hasClaims = job.JobType == JobType.Insurance || ests.Any(e => e.IsClaim);
        if (paidByCustomer && !hasClaims)
            throw new BusinessRuleException("job", "This job is already paid by the customer. Add the work to its estimate or a supplementary.");
        long? claim = null;
        if (!paidByCustomer && claimEstimateId is { } cid && cid != main.Id)
        {
            // A supplementary found on a further claim goes to that claim's assessor and invoice.
            var head = ests.FirstOrDefault(e => e.Id == cid && e.IsClaim) ?? throw new BusinessRuleException("claimEstimateId", "That claim is not on this job.");
            claim = head.Id;
        }
        var sup = new Estimate { JobId = jobId, Number = n, EstimateNo = $"{main.EstimateNo}-{(paidByCustomer ? "C" : "S")}{n}", CreatedAt = clock.Now, CreatedBy = actor.UserId,
            PaidByCustomer = paidByCustomer, ClaimEstimateId = claim };
        db.Estimates.Add(sup);
        if (paidByCustomer)
        {
            var tracked = await db.Jobs.FirstAsync(j => j.Id == jobId, ct);
            if ((tracked.Categories & (JobCategory.Personal | JobCategory.Mechanical)) == 0) tracked.Categories |= JobCategory.Personal;
        }
        await db.SaveChangesAsync(ct);
        Audit.Add(db, clock, actor, paidByCustomer ? "add_customer_work" : "add_supplementary", "job", jobId, after: new { sup.Id, sup.EstimateNo, claim });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return sup;
    }

    /// <summary>
    /// Lines the garage has written before that start with (or contain) what is being typed, most used first,
    /// with the amount it was last estimated at. Saves typing the same items on every estimate.
    /// </summary>
    public async Task<IReadOnlyList<LineSuggestion>> SuggestAsync(Actor actor, string? q, Section? section, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.EstimatesEdit);
        var term = Text.Clean(q);
        if (term.Length < 2) return [];
        var esc = term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
        var query = db.EstimateLines.AsNoTracking().Where(l => EF.Functions.ILike(l.Description, "%" + esc + "%", "\\"));
        if (section is { } sec) query = query.Where(l => l.Section == sec);
        var rows = await query.GroupBy(l => new { l.Description, l.Section })
            .Select(g => new { g.Key.Description, g.Key.Section, Used = g.Count(), LastId = g.Max(l => l.Id) })
            .OrderByDescending(g => g.Used).Take(40).ToListAsync(ct);
        var ids = rows.Select(r => r.LastId).ToList();
        var amounts = await db.EstimateLines.AsNoTracking().Where(l => ids.Contains(l.Id)).ToDictionaryAsync(l => l.Id, l => l.Amount, ct);
        var lower = term.ToLowerInvariant();
        return rows.OrderByDescending(r => r.Description.ToLowerInvariant().StartsWith(lower)).ThenByDescending(r => r.Used).ThenBy(r => r.Description)
            .Take(8).Select(r => new LineSuggestion(r.Description, r.Section, r.Used, amounts.GetValueOrDefault(r.LastId))).ToList();
    }

    /// <summary>
    /// A further insurance claim on the same job: the customer claimed for other damage, on another claim form, possibly with
    /// another insurer. It gets its own estimate, assessor, revisions and insurer invoice. Works on a personal job too.
    /// </summary>
    public async Task<Estimate> AddClaimAsync(Actor actor, long jobId, NewClaimInput r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.EstimatesEdit);
        var claimNo = Text.Required(r.ClaimNo, "claimNo", "Claim number", 40);
        var policy = Text.Optional(r.PolicyNo, "policyNo", "Policy number", 40);
        if (r.AccidentDate is null) throw new BusinessRuleException("accidentDate", "Enter the accident date.");
        if (r.AccidentDate > LocalTime.Today(clock)) throw new BusinessRuleException("accidentDate", "Accident date can't be in the future.");
        var insurer = await db.Insurers.AsNoTracking().FirstOrDefaultAsync(i => i.Id == r.InsurerId && i.IsActive, ct) ?? throw new BusinessRuleException("insurerId", "Choose the insurer.");
        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.Serializable, ct);
        var job = await db.Jobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == jobId, ct) ?? throw new NotFoundException("Job not found.");
        if (job.JobType == JobType.Repaint) throw new BusinessRuleException("job", "A repaint is the garage's own cost. It has no claims.");
        if (job.Status == JobStatus.Cancelled) throw new BusinessRuleException("job", "This job is cancelled.");
        var ests = await db.Estimates.Where(e => e.JobId == jobId).ToListAsync(ct);
        var main = ests.First(e => e.Number == 0);
        var same = (job.JobType == JobType.Insurance && job.InsurerId == insurer.Id && string.Equals(job.ClaimNo, claimNo, StringComparison.OrdinalIgnoreCase))
            || ests.Any(e => e.IsClaim && e.InsurerId == insurer.Id && string.Equals(e.ClaimNo, claimNo, StringComparison.OrdinalIgnoreCase));
        if (same) throw new BusinessRuleException("claimNo", $"Claim {claimNo} with {insurer.Name} is already on this job. Add a supplementary to it instead.");
        var n = ests.Max(e => e.Number) + 1;
        var est = new Estimate { JobId = jobId, Number = n, EstimateNo = $"{main.EstimateNo}-CL{n}", CreatedAt = clock.Now, CreatedBy = actor.UserId,
            IsClaim = true, InsurerId = insurer.Id, ClaimNo = claimNo, PolicyNo = policy, AccidentDate = r.AccidentDate };
        db.Estimates.Add(est);
        var tracked = await db.Jobs.FirstAsync(j => j.Id == jobId, ct);
        tracked.Categories |= JobCategory.Insurance;
        await db.SaveChangesAsync(ct);
        Audit.Add(db, clock, actor, "add_claim", "job", jobId, after: new { est.Id, est.EstimateNo, insurer = insurer.Name, claimNo }, jobId: jobId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return est;
    }

    /// <summary>Starts the next assessor visit. Decisions are copied from the last locked revision.</summary>
    public async Task<Revision> StartRevisionAsync(Actor actor, long estimateId, RevisionHeader header, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.RevisionsEdit);
        var est = await db.Estimates.Include(e => e.Lines)
            .Include(e => e.Revisions).ThenInclude(r => r.Decisions)
            .Include(e => e.Revisions).ThenInclude(r => r.Groups)
            .AsSplitQuery()
            .FirstOrDefaultAsync(e => e.Id == estimateId, ct) ?? throw new NotFoundException("Estimate not found.");
        if (est.PaidByCustomer) throw new BusinessRuleException("revision", "Customer's own work doesn't go to the assessor.");
        if (est.Revisions.Any(r => !r.IsLocked)) throw new BusinessRuleException("revision", "Finish or discard the open revision first.");
        if (est.Lines.Count == 0) throw new BusinessRuleException("lines", "Add the estimate lines before entering the assessor's decisions.");

        var prev = est.Revisions.Where(r => r.IsLocked).OrderBy(r => r.RevisionNo).LastOrDefault();
        var rev = new Revision
        {
            EstimateId = est.Id,
            RevisionNo = (prev?.RevisionNo ?? 0) + 1,
            CreatedAt = clock.Now,
            CreatedBy = actor.UserId,
        };
        ApplyHeader(rev, header);
        if (prev is not null)
        {
            rev.Decisions.AddRange(prev.Decisions.Select(d => new RevisionDecision
            {
                LineId = d.LineId, Code = d.Code, Basis = d.Basis, AllowedAmount = d.AllowedAmount, MovedToSection = d.MovedToSection,
                GroupLabel = d.GroupLabel, RefLineNo = d.RefLineNo, CustomerPercent = d.CustomerPercent, Remark = d.Remark, GarageBears = d.GarageBears,
                PriceShop = d.PriceShop, PriceShopPhone = d.PriceShopPhone,
            }));
            rev.Groups.AddRange(prev.Groups.Select(g => new RevisionGroup { Label = g.Label, AllowedAmount = g.AllowedAmount }));
        }
        db.Revisions.Add(rev);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { throw new ConflictException("Another revision was started at the same time. Reload the estimate."); }
        Audit.Add(db, clock, actor, "start_revision", "estimate", est.Id, after: new { rev.Id, rev.RevisionNo }, jobId: est.JobId);
        await db.SaveChangesAsync(ct);
        return rev;
    }

    public async Task<Revision> SaveRevisionAsync(Actor actor, long revisionId, SaveRevisionRequest r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.RevisionsEdit);
        var rev = await db.Revisions.Include(x => x.Decisions).Include(x => x.Groups)
            .FirstOrDefaultAsync(x => x.Id == revisionId, ct) ?? throw new NotFoundException("Revision not found.");
        if (rev.IsLocked) throw new BusinessRuleException("revision", "This revision is saved and locked. Start a new revision for the next assessor visit.");
        if (rev.Version != r.Version) throw new ConflictException("Someone else changed this revision. Reload it and try again.");
        var lineIds = await db.EstimateLines.Where(l => l.EstimateId == rev.EstimateId).Select(l => l.Id).ToListAsync(ct);
        var moved = await db.EstimateLines.Where(l => l.EstimateId == rev.EstimateId && l.MovedToDr).Select(l => l.Id).ToListAsync(ct);
        var marks = await db.RevisionDecisions.Where(d => moved.Contains(d.LineId) && db.Revisions.Any(x => x.Id == d.RevisionId && x.IsLocked))
            .GroupBy(d => d.LineId).Select(g => new { g.Key, Code = g.OrderByDescending(d => d.RevisionId).First().Code }).ToDictionaryAsync(x => x.Key, x => x.Code, ct);

        if (r.Decisions.Select(d => d.LineId).Distinct().Count() != r.Decisions.Count)
            throw new BusinessRuleException("decisions", "A line has more than one decision.");
        if (r.Groups.Select(g => Text.Clean(g.Label)).Distinct(StringComparer.Ordinal).Count() != r.Groups.Count)
            throw new BusinessRuleException("groups", "Two groups have the same name.");
        var groups = new List<RevisionGroup>();
        foreach (var g in r.Groups)
        {
            var label = Text.Required(g.Label, "groups", "Group name", 10);
            if (g.AllowedAmount < 0) throw new BusinessRuleException($"group.{label}", "Group amount can't be negative.");
            groups.Add(new RevisionGroup { Label = label, AllowedAmount = Money.Round(g.AllowedAmount) });
        }
        var decisions = new List<RevisionDecision>();
        foreach (var d in r.Decisions)
        {
            if (!lineIds.Contains(d.LineId)) throw new BusinessRuleException("decisions", "A decision points to a line that is not on this estimate.");
            if (!Enum.IsDefined(d.Code) || !Enum.IsDefined(d.Basis) || (d.MovedToSection is { } ms && !Enum.IsDefined(ms)))
                throw new BusinessRuleException("decisions", "A decision has a code that is not valid.");
            if (d.AllowedAmount < 0) throw new BusinessRuleException("decisions", "Allowed amounts can't be negative.");
            if (d.CustomerPercent is < 0 or > 100) throw new BusinessRuleException("decisions", "Customer share must be between 0 and 100%.");
            // A part already moved to the DR supplementary keeps its DR or TR mark here. It is decided there.
            if (marks.TryGetValue(d.LineId, out var mark))
            {
                decisions.Add(new RevisionDecision { LineId = d.LineId, Code = mark, Basis = d.Basis, Remark = "Moved to the DR supplementary" });
                continue;
            }
            decisions.Add(new RevisionDecision
            {
                LineId = d.LineId,
                Code = d.Code,
                Basis = d.Basis,
                AllowedAmount = d.AllowedAmount is { } a && d.Code is AssessorCode.Allowed or AssessorCode.OwnersAccount ? Money.Round(a) : null,
                MovedToSection = d.Code is AssessorCode.Allowed or AssessorCode.OwnersAccount ? d.MovedToSection : null,
                GroupLabel = d.Code == AssessorCode.Grouped ? Text.Clean(d.GroupLabel) : null,
                RefLineNo = d.Code == AssessorCode.Ref ? d.RefLineNo : null,
                CustomerPercent = d.Code == AssessorCode.OwnersAccount ? d.CustomerPercent : null,
                GarageBears = d.Code == AssessorCode.OwnersAccount && d.GarageBears,
                Remark = Text.Optional(d.Remark, "remark", "Remark", 200),
            });
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            // Update the revision row first. Its version check stops two people saving over each other.
            ApplyHeader(rev, r.Header);
            db.Entry(rev).Property(x => x.AssessorName).IsModified = true;
            // The shop the assessor named for a part stays with it while its allowed price is unchanged.
            var shops = rev.Decisions.ToDictionary(x => x.LineId, x => (x.AllowedAmount, x.PriceShop, x.PriceShopPhone));
            foreach (var d in decisions)
                if (shops.TryGetValue(d.LineId, out var was) && was.AllowedAmount is not null && was.AllowedAmount == d.AllowedAmount)
                    (d.PriceShop, d.PriceShopPhone) = (was.PriceShop, was.PriceShopPhone);
            db.RevisionDecisions.RemoveRange(rev.Decisions);
            db.RevisionGroups.RemoveRange(rev.Groups);
            await db.SaveChangesAsync(ct);
            foreach (var d in decisions) { d.RevisionId = rev.Id; db.RevisionDecisions.Add(d); }
            foreach (var g in groups) { g.RevisionId = rev.Id; db.RevisionGroups.Add(g); }
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("Someone else changed this revision. Reload it and try again."); }
        return rev;
    }

    public async Task<Revision> LockRevisionAsync(Actor actor, long revisionId, uint version, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.RevisionsEdit);
        var rev = await db.Revisions.Include(x => x.Decisions).Include(x => x.Groups)
            .FirstOrDefaultAsync(x => x.Id == revisionId, ct) ?? throw new NotFoundException("Revision not found.");
        if (rev.IsLocked) throw new BusinessRuleException("revision", "This revision is already saved.");
        if (rev.Version != version) throw new ConflictException("Someone else changed this revision. Reload it and try again.");
        var lines = await db.EstimateLines.Where(l => l.EstimateId == rev.EstimateId).ToListAsync(ct);
        var errors = EstimateCalculator.Validate(lines, rev);
        if (errors.Count > 0) throw new BusinessRuleException(errors[0].Field, string.Join(" ", errors.Take(5).Select(e => e.Message)));
        // The signed amendment sheet is the garage's proof of what the assessor allowed, so it must be attached first.
        if (!await db.JobDocuments.AnyAsync(d => d.RevisionId == rev.Id && d.ReplacedAt == null, ct))
            throw new BusinessRuleException("sheet", "Attach the signed amendment sheet before saving this revision.");
        if (rev.VisitDate > LocalTime.Today(clock)) throw new BusinessRuleException("visitDate", "Visit date can't be in the future.");
        var previous = await db.Revisions.AsNoTracking()
            .Where(r => r.EstimateId == rev.EstimateId && r.IsLocked && r.RevisionNo < rev.RevisionNo)
            .OrderByDescending(r => r.RevisionNo).FirstOrDefaultAsync(ct);
        if (previous is not null && rev.VisitDate < previous.VisitDate)
            throw new BusinessRuleException("visitDate", $"Visit date can't be before revision {previous.RevisionNo} ({previous.VisitDate:d MMM yyyy}).");

        rev.IsLocked = true;
        rev.LockedAt = clock.Now;
        rev.LockedBy = actor.UserId;
        var summary = EstimateCalculator.Summarise(lines, rev, await DefaultCustomerPercentAsync(ct));
        Audit.Add(db, clock, actor, "lock_revision", "estimate", rev.EstimateId, after: new
        {
            rev.Id, rev.RevisionNo, rev.AssessorName, summary.InsurerTotal, summary.CustomerTotal, summary.PendingLines,
            decisions = rev.Decisions.Select(d => new { d.LineId, d.Code, d.AllowedAmount, d.GroupLabel, d.RefLineNo, d.CustomerPercent, d.GarageBears, d.MovedToSection }),
            groups = rev.Groups.Select(g => new { g.Label, g.AllowedAmount }),
        }, jobId: await JobIdOf(rev.EstimateId, ct));
        // The assessor has now decided every line of the main estimate, so "working before approval" no longer applies.
        var est = await db.Estimates.AsNoTracking().FirstAsync(e => e.Id == rev.EstimateId, ct);
        if (est.Number == 0 && summary.PendingLines == 0)
        {
            var job = await db.Jobs.FirstAsync(j => j.Id == est.JobId, ct);
            job.WorkRequestedAt = null;
            job.WorkRequestedBy = null;
            if (job.WorkAllowedBeforeApproval)
            {
                job.WorkAllowedBeforeApproval = false;
                Audit.Add(db, clock, actor, "work_allowed_cleared", "job", job.Id, new { WorkAllowedBeforeApproval = true },
                    new { WorkAllowedBeforeApproval = false, reason = $"Assessor approved in revision {rev.RevisionNo}" }, jobId: job.Id);
            }
        }
        // The caller may already hold a transaction (the assessor's prices lock a revision inside one).
        var own = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(ct) : null;
        try
        {
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateConcurrencyException) { throw new ConflictException("Someone else changed this revision. Reload it and try again."); }
            await MoveToDrAsync(actor, est, lines, rev, ct);
            if (own is not null) await own.CommitAsync(ct);
        }
        finally { if (own is not null) await own.DisposeAsync(); }
        // Approved work goes onto the work order by itself.
        await WorkOrderService.AddNeededSectionsAsync(db, clock, actor, est.JobId, ct);
        return rev;
    }

    /// <summary>
    /// Spare parts the assessor marked DR or TR in this revision go to the claim's DR supplementary, made the first time it
    /// is needed. He decides them there after dismantling, and they follow the same path as any part: quotation, his
    /// price, buying. The line stays on this estimate as history and is no longer counted here.
    /// </summary>
    private async Task MoveToDrAsync(Actor actor, Estimate est, List<EstimateLine> lines, Revision rev, CancellationToken ct)
    {
        if (est.PaidByCustomer || est.IsDr) return;
        var marked = rev.Decisions.Where(d => d.Code is AssessorCode.DismantleReport or AssessorCode.TestRun)
            .Join(lines.Where(l => l.Section == Section.Parts && !l.MovedToDr), d => d.LineId, l => l.Id, (d, l) => (Line: l, d.Code))
            .OrderBy(x => x.Line.LineNo).ToList();
        if (marked.Count == 0) return;
        var ests = await db.Estimates.Include(e => e.Lines).Where(e => e.JobId == est.JobId).ToListAsync(ct);
        var main = ests.First(e => e.Number == 0);
        // The claim this estimate is billed with: the main claim (empty) or a further claim on the job.
        long? claim = est.Number == 0 ? null : est.IsClaim ? est.Id : est.ClaimEstimateId;
        var dr = ests.FirstOrDefault(e => e.IsDr && e.ClaimEstimateId == claim);
        if (dr is null)
        {
            var n = ests.Max(e => e.Number) + 1;
            dr = new Estimate { JobId = est.JobId, Number = n, IsDr = true, ClaimEstimateId = claim, CreatedAt = clock.Now, CreatedBy = actor.UserId,
                EstimateNo = $"{main.EstimateNo}-DR{(claim is null ? "" : n.ToString())}" };
            db.Estimates.Add(dr);
            Audit.Add(db, clock, actor, "add_dr_supplementary", "job", est.JobId, after: new { dr.EstimateNo, claim }, jobId: est.JobId);
        }
        var next = dr.Lines.Select(l => l.LineNo).DefaultIfEmpty(0).Max();
        foreach (var (line, code) in marked)
        {
            line.MovedToDr = true;
            dr.Lines.Add(new EstimateLine
            {
                LineNo = ++next, Section = Section.Parts, Description = line.Description, Basis = line.Basis, Quantity = line.Quantity,
                Amount = line.Amount, Report = code == AssessorCode.TestRun ? "TR" : "DR", SourceLineId = line.Id,
            });
        }
        Audit.Add(db, clock, actor, "move_to_dr", "estimate", est.Id,
            after: new { revision = rev.RevisionNo, parts = marked.Select(x => new { x.Line.LineNo, x.Line.Description, x.Code }) }, jobId: est.JobId);
        await db.SaveChangesAsync(ct);
    }

    public async Task DiscardRevisionAsync(Actor actor, long revisionId, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.RevisionsEdit);
        var rev = await db.Revisions.FirstOrDefaultAsync(x => x.Id == revisionId, ct) ?? throw new NotFoundException("Revision not found.");
        if (rev.IsLocked) throw new BusinessRuleException("revision", "A saved revision can't be removed.");
        db.Revisions.Remove(rev);
        Audit.Add(db, clock, actor, "discard_revision", "estimate", rev.EstimateId, new { rev.Id, rev.RevisionNo }, jobId: await JobIdOf(rev.EstimateId, ct));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The service advisor who wrote the estimate. The job's advisor follows the main estimate's.</summary>
    public async Task SetAdvisorAsync(Actor actor, long estimateId, long? advisorId, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.EstimatesEdit);
        var est = await db.Estimates.FirstOrDefaultAsync(e => e.Id == estimateId, ct) ?? throw new NotFoundException("Estimate not found.");
        if (advisorId is { } a && !await db.Users.AnyAsync(u => u.Id == a && u.IsActive, ct))
            throw new BusinessRuleException("advisorId", "Choose a service advisor from the list.");
        var before = est.AdvisorId;
        est.AdvisorId = advisorId;
        if (est.Number == 0)
        {
            var job = await db.Jobs.FirstAsync(j => j.Id == est.JobId, ct);
            job.AdvisorId = advisorId;
        }
        Audit.Add(db, clock, actor, "set_advisor", "estimate", est.Id, new { advisorId = before }, new { advisorId }, est.JobId);
        await db.SaveChangesAsync(ct);
    }

    private static void ApplyHeader(Revision rev, RevisionHeader h)
    {
        rev.VisitDate = h.VisitDate;
        rev.AssessorName = Text.Optional(h.AssessorName, "assessorName", "Assessor name", 100);
        rev.Pen = Text.Optional(h.Pen, "pen", "Pen colour", 20);
        rev.Notes = Text.Optional(h.Notes, "notes", "Notes", 2000);
    }
}
