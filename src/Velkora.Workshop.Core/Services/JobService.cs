using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

public static class LocalTime
{
    /// <summary>Sri Lanka has no daylight saving, so a fixed offset is exact.</summary>
    public static readonly TimeSpan Offset = TimeSpan.FromHours(5.5);
    public static DateTimeOffset ToLocal(DateTimeOffset t) => t.ToOffset(Offset);
    public static DateOnly Today(IClock clock) => DateOnly.FromDateTime(ToLocal(clock.Now).DateTime);
    /// <summary>Midnight at the start of a local day, in UTC for the database.</summary>
    public static DateTimeOffset StartOf(DateOnly d) => new DateTimeOffset(d.ToDateTime(TimeOnly.MinValue), Offset).ToUniversalTime();
}

/// <summary>
/// Job numbers run on one counter for every kind of job, as on the garage's paper: GAL/INS/1250, then GAL/PER/1251.
/// The first part is the garage's prefix, or the initials of its name. The garage sets the next number in Settings
/// so the system carries on from its own running number.
/// </summary>
public static class JobNumbers
{
    public const string CounterKey = "JOB:NO";

    public static readonly IReadOnlyDictionary<JobType, string> TypeCode = new Dictionary<JobType, string>
    {
        [JobType.Insurance] = "INS", [JobType.Personal] = "PER", [JobType.Mechanical] = "MEC", [JobType.Repaint] = "RPT",
    };

    public static string PrefixOf(GarageProfile? p)
    {
        if (p is null) return "JOB";
        if (!string.IsNullOrWhiteSpace(p.JobNoPrefix)) return p.JobNoPrefix.Trim().ToUpperInvariant();
        var initials = string.Concat(p.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => char.IsLetter(w[0])).Select(w => char.ToUpperInvariant(w[0])));
        return initials.Length == 0 ? "JOB" : initials;
    }

    public static async Task<string> NextAsync(WorkshopDb db, JobType type, CancellationToken ct)
    {
        var prefix = PrefixOf(await db.Profile.AsNoTracking().FirstOrDefaultAsync(ct));
        var n = await Counters.NextAsync(db, CounterKey, ct);
        return $"{prefix}/{TypeCode[type]}/{n}";
    }

    /// <summary>The number the next job will get.</summary>
    public static async Task<long> PeekAsync(WorkshopDb db, CancellationToken ct)
    {
        var rows = await db.Database.SqlQuery<long>($"SELECT next AS \"Value\" FROM counters WHERE key = {CounterKey}").ToListAsync(ct);
        return rows.Count > 0 ? rows[0] : 1;
    }

    /// <summary>The highest running number already used with this prefix, so the next one can't clash with it.</summary>
    public static async Task<long> HighestUsedAsync(WorkshopDb db, string prefix, CancellationToken ct)
    {
        var like = prefix + "/%";
        var nos = await db.Jobs.IgnoreQueryFilters().AsNoTracking().Where(j => EF.Functions.Like(j.JobNo, like)).Select(j => j.JobNo).ToListAsync(ct);
        return nos.Select(n => long.TryParse(n[(n.LastIndexOf('/') + 1)..], out var v) ? v : 0).DefaultIfEmpty(0).Max();
    }

    public static async Task SetNextAsync(WorkshopDb db, long next, CancellationToken ct) =>
        await db.Database.ExecuteSqlAsync($"INSERT INTO counters (key, next) VALUES ({CounterKey}, {next}) ON CONFLICT (key) DO UPDATE SET next = {next}", ct);
}

public sealed record CreateJobRequest(
    JobType JobType,
    long? CustomerId, string? CustomerName, string? CustomerPhone, string? CustomerAddress,
    string? Province, string? PlateNo, string? Make, string? Model, BodyType? BodyType,
    long? InsurerId, string? ClaimNo, string? PolicyNo, DateOnly? AccidentDate,
    DateTimeOffset? VehicleInAt, int? MileageIn, string? Notes,
    DateOnly? PromisedOn = null, long? AdvisorId = null, string? AssessorName = null,
    IReadOnlyList<JobCategory>? Categories = null, IReadOnlyList<NewClaimInput>? MoreClaims = null);

public sealed record JobPartiesInput(string? BillTo, string? AgentName, decimal? AgentCommission);

public sealed record UpdateJobRequest(
    uint Version, long? InsurerId, string? ClaimNo, string? PolicyNo, DateOnly? AccidentDate,
    int? MileageIn, string? Notes, BodyType BodyType, JobStatus Status,
    DateOnly? PromisedOn = null, long? AdvisorId = null, string? AssessorName = null, IReadOnlyList<JobCategory>? Categories = null);

/// <summary>
/// Starting work before the assessor's approval. Anyone who handles the job asks (Allowed true), naming who gave the word
/// and how. The workshop manager or owner approves (Allowed true), declines (Decline true) or stops it (Allowed false).
/// </summary>
public sealed record WorkBeforeApprovalRequest(uint Version, bool Allowed, string? AllowedBy, string? How, bool Decline = false);

public sealed record JobListItem(
    long Id, string JobNo, JobType JobType, JobStatus Status, string Province, string PlateNo, string Vehicle,
    string Customer, string? Insurer, DateTimeOffset VehicleInAt, DateOnly? AccidentDate, bool WorkAllowedBeforeApproval, JobCategory Categories = JobCategory.None,
    int Repaints = 0);

public sealed record Page<T>(IReadOnlyList<T> Items, int Total, int PageNo, int PageSize);

public sealed class JobService(WorkshopDb db, IClock clock)
{
    public async Task<Job> CreateAsync(Actor actor, CreateJobRequest r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsCreate);
        // Several kinds of work can be ticked. The main type (job number prefix, main estimate) follows from them.
        var cats = r.Categories is { Count: > 0 } ? JobCategories.From(r.Categories) : JobCategories.Of(r.JobType);
        if ((cats & ~JobCategories.All) != 0 || cats == JobCategory.None) throw new BusinessRuleException("categories", "Choose what kind of job this is.");
        if (r.Categories is { Count: > 0 }) r = r with { JobType = JobCategories.MainType(cats) };
        if (!Enum.IsDefined(r.JobType)) throw new BusinessRuleException("jobType", "Choose the job type.");
        if (r.JobType == JobType.Repaint) throw new BusinessRuleException("jobType", "Open a repaint from the job card of the job being redone.");
        var moreClaims = r.MoreClaims ?? [];
        if (moreClaims.Count > 0 && r.JobType != JobType.Insurance) throw new BusinessRuleException("categories", "Tick Insurance claim to add claims.");
        if (moreClaims.Count > 9) throw new BusinessRuleException("moreClaims", "Add up to ten claims when opening the job; more can be added from the job card.");
        var plate = Text.Required(r.PlateNo, "plateNo", "Vehicle number", 20).ToUpperInvariant();
        var plateKey = Text.PlateKey(plate);
        if (plateKey.Length < 3) throw new BusinessRuleException("plateNo", "Vehicle number is not valid.");
        // PostgreSQL keeps times in UTC. A time sent with the Sri Lanka offset (+05:30) is the same moment, so convert it first.
        var vehicleIn = (r.VehicleInAt ?? clock.Now).ToUniversalTime();
        if (vehicleIn > clock.Now.AddMinutes(5)) throw new BusinessRuleException("vehicleInAt", "Vehicle in time can't be in the future.");
        ValidateClaim(r.JobType, r.InsurerId, r.AccidentDate, DateOnly.FromDateTime(LocalTime.ToLocal(vehicleIn).DateTime));
        if (r.InsurerId is { } iid && !await db.Insurers.AnyAsync(i => i.Id == iid && i.IsActive, ct))
            throw new BusinessRuleException("insurerId", "Choose an insurer from the list.");
        if (r.MileageIn is < 0) throw new BusinessRuleException("mileageIn", "Mileage can't be negative.");
        await ValidatePlanAsync(r.PromisedOn, r.AdvisorId, DateOnly.FromDateTime(LocalTime.ToLocal(vehicleIn).DateTime), ct);

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        Customer customer;
        if (r.CustomerId is { } cid)
            customer = await db.Customers.FirstOrDefaultAsync(c => c.Id == cid, ct)
                       ?? throw new BusinessRuleException("customerId", "Customer not found.");
        else if (await SameCustomerAsync(r.CustomerName, r.CustomerPhone, ct) is { } known)
            customer = known; // a regular customer typed in again: keep one record with all his vehicles and jobs
        else
        {
            customer = new Customer
            {
                Name = Text.Required(r.CustomerName, "customerName", "Customer name", 120),
                Phone = Text.Required(r.CustomerPhone, "customerPhone", "Customer phone", 40),
                Address = Text.Optional(r.CustomerAddress, "customerAddress", "Address", 300),
                CreatedAt = clock.Now,
            };
            db.Customers.Add(customer);
            await db.SaveChangesAsync(ct);
            Audit.Add(db, clock, actor, "create", "customer", customer.Id, after: customer);
        }

        var vehicle = await db.Vehicles.FirstOrDefaultAsync(v => v.PlateKey == plateKey, ct);
        if (vehicle is null)
        {
            vehicle = new Vehicle
            {
                Province = Text.Optional(r.Province, "province", "Province", 4).ToUpperInvariant(),
                PlateNo = plate,
                PlateKey = plateKey,
                Make = Text.Optional(r.Make, "make", "Make", 60),
                Model = Text.Required(r.Model, "model", "Model", 60),
                BodyType = r.BodyType ?? throw new BusinessRuleException("bodyType", "Choose the body type."),
                CustomerId = customer.Id,
                CreatedAt = clock.Now,
            };
            db.Vehicles.Add(vehicle);
            await db.SaveChangesAsync(ct);
            Audit.Add(db, clock, actor, "create", "vehicle", vehicle.Id, after: vehicle);
        }
        else if (vehicle.CustomerId != customer.Id)
        {
            Audit.Add(db, clock, actor, "change_owner", "vehicle", vehicle.Id, new { vehicle.CustomerId }, new { CustomerId = customer.Id });
            vehicle.CustomerId = customer.Id;
        }

        var local = LocalTime.ToLocal(vehicleIn);
        var jobNo = await JobNumbers.NextAsync(db, r.JobType, ct);
        var estSerial = await Counters.NextAsync(db, $"EST:{local.Year}", ct);

        var job = new Job
        {
            JobNo = jobNo,
            JobType = r.JobType,
            Categories = cats,
            CustomerId = customer.Id,
            VehicleId = vehicle.Id,
            BodyType = r.BodyType ?? vehicle.BodyType,
            InsurerId = r.InsurerId,
            ClaimNo = Text.Optional(r.ClaimNo, "claimNo", "Claim number", 40),
            PolicyNo = Text.Optional(r.PolicyNo, "policyNo", "Policy number", 40),
            AccidentDate = r.AccidentDate,
            VehicleInAt = vehicleIn,
            MileageIn = r.MileageIn,
            Notes = Text.Optional(r.Notes, "notes", "Notes", 2000),
            PromisedOn = r.PromisedOn,
            AdvisorId = r.AdvisorId,
            AssessorName = Text.Optional(r.AssessorName, "assessorName", "Assessor", 100),
            CreatedAt = clock.Now,
            CreatedBy = actor.UserId,
        };
        job.Estimates.Add(new Estimate
        {
            Number = 0,
            EstimateNo = $"EST{local:yyyy}/{estSerial:000000}",
            CreatedAt = clock.Now,
            CreatedBy = actor.UserId,
        });
        // Further claim forms brought on the same visit, each with its own estimate, assessor and invoice.
        var mainNo = job.Estimates[0].EstimateNo;
        var seen = new List<(long, string)> { (r.InsurerId ?? 0, job.ClaimNo.ToUpperInvariant()) };
        var n = 0;
        foreach (var c in moreClaims)
        {
            var claimNo = Text.Required(c.ClaimNo, "moreClaims", "Claim number of every claim", 40);
            if (c.AccidentDate is null) throw new BusinessRuleException("moreClaims", $"Enter the accident date of claim {claimNo}.");
            ValidateClaim(JobType.Insurance, c.InsurerId, c.AccidentDate, DateOnly.FromDateTime(local.DateTime));
            if (!await db.Insurers.AnyAsync(i => i.Id == c.InsurerId && i.IsActive, ct))
                throw new BusinessRuleException("moreClaims", $"Choose the insurer of claim {claimNo}.");
            if (seen.Contains((c.InsurerId, claimNo.ToUpperInvariant())))
                throw new BusinessRuleException("moreClaims", $"Claim {claimNo} is entered twice.");
            seen.Add((c.InsurerId, claimNo.ToUpperInvariant()));
            n++;
            job.Estimates.Add(new Estimate
            {
                Number = n, EstimateNo = $"{mainNo}-CL{n}", IsClaim = true, InsurerId = c.InsurerId, ClaimNo = claimNo,
                PolicyNo = Text.Optional(c.PolicyNo, "moreClaims", "Policy number", 40), AccidentDate = c.AccidentDate,
                CreatedAt = clock.Now, CreatedBy = actor.UserId,
            });
        }
        // Personal or mechanical work alongside a claim is priced on its own estimate that the customer pays.
        if (r.JobType == JobType.Insurance && (cats.HasFlag(JobCategory.Personal) || cats.HasFlag(JobCategory.Mechanical)))
        {
            n++;
            job.Estimates.Add(new Estimate { Number = n, EstimateNo = $"{mainNo}-C{n}", PaidByCustomer = true, CreatedAt = clock.Now, CreatedBy = actor.UserId });
        }
        db.Jobs.Add(job);
        await db.SaveChangesAsync(ct);
        Audit.Add(db, clock, actor, "create", "job", job.Id, after: new { job.JobNo, job.JobType, categories = JobCategories.List(cats), job.CustomerId, job.VehicleId,
            job.InsurerId, job.ClaimNo, job.AccidentDate, claims = moreClaims.Count }, jobId: job.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return job;
    }

    private async Task ValidatePlanAsync(DateOnly? promised, long? advisorId, DateOnly vehicleInDate, CancellationToken ct)
    {
        if (promised is { } p && p < vehicleInDate)
            throw new BusinessRuleException("promisedOn", "Promised delivery can't be before the vehicle came in.");
        if (advisorId is { } a && !await db.Users.AnyAsync(u => u.Id == a && u.IsActive, ct))
            throw new BusinessRuleException("advisorId", "Choose an active login as the service advisor.");
    }

    /// <summary>
    /// A repaint of an earlier job: same customer and vehicle, never billed. Its materials and labour are costed on its own
    /// costing sheet and show as a loss.
    /// </summary>
    /// <summary>The customer already on record with the same phone number and name, if any.</summary>
    private async Task<Customer?> SameCustomerAsync(string? name, string? phone, CancellationToken ct)
    {
        var n = Text.Clean(name).ToLowerInvariant();
        var digits = new string((phone ?? "").Where(char.IsDigit).ToArray());
        if (n.Length == 0 || digits.Length < 9) return null;
        var tail = digits[^9..];
        // Phones are stored as typed (spaces, +94), so match the name in SQL and compare the last nine digits here.
        var candidates = await db.Customers.Where(c => c.Name.ToLower() == n).OrderBy(c => c.Id).ToListAsync(ct);
        return candidates.FirstOrDefault(c => new string(c.Phone.Where(char.IsDigit).ToArray()).EndsWith(tail));
    }

    /// <summary>
    /// Opens a repaint: paint work done again at the garage's cost, kept as a sub job of the first job and numbered after it
    /// (GAL/INS/1245/R1). It has no estimate; the panels to paint again are picked from the diagram. The first job's costing
    /// sheet must be entered first, so the painters who bear the cost are known.
    /// </summary>
    public async Task<Job> CreateRepaintAsync(Actor actor, long originalJobId, string? notes, IReadOnlyList<string>? panels, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsCreate);
        var note = Text.Required(notes, "notes", "What is being redone", 2000);
        var picked = (panels ?? []).Select(Text.Clean).Where(p => p.Length > 0).Distinct().ToList();
        if (picked.Count == 0) throw new BusinessRuleException("panels", "Pick the panels to paint again on the diagram.");
        if (picked.Any(p => !PanelIds.IsValid(p) || !PanelIds.IsPainted(p))) throw new BusinessRuleException("panels", "Pick painted panels from the diagram.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Locks the first job so two repaints opened at once can't take the same number.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM jobs WHERE id = {originalJobId} FOR UPDATE", ct);
        var original = await db.Jobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == originalJobId && j.DeletedAt == null, ct) ?? throw new NotFoundException("Job not found.");
        if (original.JobType == JobType.Repaint) throw new BusinessRuleException("job", "Open the repaint from the first job, not from another repaint.");
        if (original.Status == JobStatus.Cancelled) throw new BusinessRuleException("job", "This job was cancelled.");
        if (!await db.CostingSheets.AnyAsync(c => c.JobId == original.Id && c.EnteredAt != null, ct))
            throw new BusinessRuleException("job", "Enter this job's costing sheet first. A repaint can start only after that.");
        var n = await db.Jobs.CountAsync(j => j.RepaintOfJobId == original.Id, ct) + 1;
        var local = LocalTime.ToLocal(clock.Now);
        var estSerial = await Counters.NextAsync(db, $"EST:{local.Year}", ct);
        var job = new Job
        {
            JobNo = $"{original.JobNo}/R{n}", JobType = JobType.Repaint, RepaintOfJobId = original.Id,
            CustomerId = original.CustomerId, VehicleId = original.VehicleId, BodyType = original.BodyType, VehicleInAt = clock.Now,
            Notes = note, AdvisorId = original.AdvisorId, CreatedAt = clock.Now, CreatedBy = actor.UserId,
        };
        // Kept empty: some screens read a job's first estimate. A repaint never shows or bills it.
        job.Estimates.Add(new Estimate { Number = 0, EstimateNo = $"EST{local:yyyy}/{estSerial:000000}", CreatedAt = clock.Now, CreatedBy = actor.UserId });
        db.Jobs.Add(job);
        await db.SaveChangesAsync(ct);
        db.PanelMarks.AddRange(picked.Select(p => new PanelMark { JobId = job.Id, PanelId = p, Work = PanelWork.Paint }));
        Audit.Add(db, clock, actor, "create_repaint", "job", job.Id, after: new { job.JobNo, of = original.JobNo, job.Notes, panels = picked }, jobId: original.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return job;
    }

    /// <summary>
    /// Who pays the customer's bill, and the agent who brought the job with his commission. The commission is the garage's
    /// own cost: it is owed to the agent until paid as a Commission expense on the job.
    /// </summary>
    public async Task SetPartiesAsync(Actor actor, long jobId, JobPartiesInput r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsEdit);
        var job = await db.Jobs.FirstOrDefaultAsync(j => j.Id == jobId && j.DeletedAt == null, ct) ?? throw new NotFoundException("Job not found.");
        // Money amounts are set by someone who sees money. For anyone else the commission stays as it is (he never sees it).
        var seesMoney = Permissions.Has(actor, Permission.MoneyView) || Permissions.Has(actor, Permission.ProfitView);
        if (!seesMoney && r.AgentCommission is { } typed && Money.Round(typed) != job.AgentCommission)
            throw new ForbiddenException("Only someone who sees money can set the commission.");
        var commission = !seesMoney ? job.AgentCommission : r.AgentCommission is { } c ? Money.Round(c) : (decimal?)null;
        if (commission is < 0 or > 100_000_000m) throw new BusinessRuleException("agentCommission", "Commission is not valid.");
        var agent = Text.Optional(r.AgentName, "agentName", "Agent", 100);
        if (commission > 0 && agent.Length == 0) throw new BusinessRuleException("agentName", "Enter the agent the commission is for.");
        var before = new { job.BillTo, job.AgentName, job.AgentCommission };
        job.BillTo = Text.Optional(r.BillTo, "billTo", "Bill to", 100);
        job.AgentName = agent;
        job.AgentCommission = commission == 0 ? null : commission;
        Audit.Add(db, clock, actor, "set_parties", "job", job.Id, before, new { job.BillTo, job.AgentName, job.AgentCommission }, jobId: job.Id);
        await db.SaveChangesAsync(ct);
    }

    private static void ValidateClaim(JobType type, long? insurerId, DateOnly? accident, DateOnly vehicleInDate)
    {
        if (type == JobType.Insurance)
        {
            if (insurerId is null) throw new BusinessRuleException("insurerId", "Choose the insurer for an insurance job.");
            if (accident is null) throw new BusinessRuleException("accidentDate", "Enter the accident date.");
        }
        if (accident is { } a && a > vehicleInDate)
            throw new BusinessRuleException("accidentDate", "Accident date can't be after the vehicle came in.");
        if (accident is { } b && b < vehicleInDate.AddYears(-3))
            throw new BusinessRuleException("accidentDate", "Accident date looks too old. Check the year.");
    }

    public async Task<Job> UpdateAsync(Actor actor, long id, UpdateJobRequest r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsEdit);
        var job = await db.Jobs.FirstOrDefaultAsync(j => j.Id == id, ct) ?? throw new NotFoundException("Job not found.");
        if (job.Version != r.Version) throw new ConflictException("Someone else changed this job. Reload it and try again.");
        if (!Enum.IsDefined(r.BodyType)) throw new BusinessRuleException("bodyType", "Choose the body type.");
        if (!Enum.IsDefined(r.Status)) throw new BusinessRuleException("status", "Choose a status.");
        ValidateClaim(job.JobType, r.InsurerId, r.AccidentDate, DateOnly.FromDateTime(LocalTime.ToLocal(job.VehicleInAt).DateTime));
        if (r.InsurerId is { } iid && !await db.Insurers.AnyAsync(i => i.Id == iid, ct))
            throw new BusinessRuleException("insurerId", "Choose an insurer from the list.");
        if (r.MileageIn is < 0) throw new BusinessRuleException("mileageIn", "Mileage can't be negative.");
        await ValidatePlanAsync(r.PromisedOn, r.AdvisorId, DateOnly.FromDateTime(LocalTime.ToLocal(job.VehicleInAt).DateTime), ct);

        if (r.Status == JobStatus.Closed && job.Status != JobStatus.Closed)
        {
            var types = await db.DocumentTypes.AsNoTracking().Where(t => t.IsActive).ToListAsync(ct);
            var have = await db.JobDocuments.AsNoTracking().Where(d => d.JobId == job.Id && d.DeletedAt == null).Select(d => d.DocumentTypeId).Distinct().ToListAsync(ct);
            var missing = types.Where(t => t.RequiredFor(job) && !have.Contains(t.Id)).Select(t => t.Name).ToList();
            if (missing.Count > 0 && !Roles.IsTop(actor.Role))
                throw new BusinessRuleException("status", $"Attach these documents before closing: {string.Join(", ", missing)}. Only the owner can close without them.");
            if (missing.Count > 0) Audit.Add(db, clock, actor, "closed_without_documents", "job", job.Id, after: missing);
        }
        var before = new { job.InsurerId, job.ClaimNo, job.PolicyNo, job.AccidentDate, job.MileageIn, job.Notes, job.BodyType, job.Status, job.PromisedOn, job.AdvisorId, job.AssessorName,
            categories = JobCategories.List(job.Categories) };
        if (r.Categories is not null && job.JobType != JobType.Repaint)
        {
            var cats = JobCategories.From(r.Categories);
            if ((cats & ~JobCategories.All) != 0) throw new BusinessRuleException("categories", "Unknown kind of work.");
            var ests = await db.Estimates.Where(e => e.JobId == job.Id).ToListAsync(ct);
            // The main type stays, and insurance stays while the job has a claim. A claim is added from the job card.
            cats |= JobCategories.Of(job.JobType);
            if (ests.Any(e => e.IsClaim)) cats |= JobCategory.Insurance;
            if (cats.HasFlag(JobCategory.Insurance) && !job.Categories.HasFlag(JobCategory.Insurance))
                throw new BusinessRuleException("categories", "Add the insurance claim from the job card with New insurance claim.");
            // Personal or mechanical work added to an insurance job gets the customer's own estimate.
            if (job.JobType == JobType.Insurance && (cats & (JobCategory.Personal | JobCategory.Mechanical)) != 0 && !ests.Any(e => e.PaidByCustomer))
            {
                var main = ests.First(e => e.Number == 0);
                var n = ests.Max(e => e.Number) + 1;
                db.Estimates.Add(new Estimate { JobId = job.Id, Number = n, EstimateNo = $"{main.EstimateNo}-C{n}", PaidByCustomer = true, CreatedAt = clock.Now, CreatedBy = actor.UserId });
            }
            job.Categories = cats;
        }
        job.InsurerId = r.InsurerId;
        job.ClaimNo = Text.Optional(r.ClaimNo, "claimNo", "Claim number", 40);
        job.PolicyNo = Text.Optional(r.PolicyNo, "policyNo", "Policy number", 40);
        job.AccidentDate = r.AccidentDate;
        job.MileageIn = r.MileageIn;
        job.Notes = Text.Optional(r.Notes, "notes", "Notes", 2000);
        job.BodyType = r.BodyType;
        job.Status = r.Status;
        job.PromisedOn = r.PromisedOn;
        job.AdvisorId = r.AdvisorId;
        job.AssessorName = Text.Optional(r.AssessorName, "assessorName", "Assessor", 100);
        Audit.Add(db, clock, actor, r.Status != (JobStatus)before.Status ? $"status_{r.Status.ToString().ToLowerInvariant()}" : "update", "job", job.Id, before,
            new { job.InsurerId, job.ClaimNo, job.PolicyNo, job.AccidentDate, job.MileageIn, job.Notes, job.BodyType, job.Status, job.PromisedOn, job.AdvisorId, job.AssessorName,
                categories = JobCategories.List(job.Categories) });
        await SaveAsync(ct);
        return job;
    }

    public async Task<Job> SetWorkBeforeApprovalAsync(Actor actor, long id, WorkBeforeApprovalRequest r, CancellationToken ct = default)
    {
        var decides = Permissions.Has(actor, Permission.WorkBeforeApproval);
        if (!decides) Permissions.Require(actor, Permission.JobsEdit);
        var job = await db.Jobs.FirstOrDefaultAsync(j => j.Id == id, ct) ?? throw new NotFoundException("Job not found.");
        if (job.Version != r.Version) throw new ConflictException("Someone else changed this job. Reload it and try again.");
        if (job.Status is JobStatus.Cancelled or JobStatus.Closed) throw new BusinessRuleException("job", "This job is closed.");
        var before = new { job.WorkAllowedBeforeApproval, job.WorkAllowedBy, job.WorkAllowedHow, job.WorkRequestedAt };
        string action;
        if (r.Allowed && !decides)
        {
            // A request: the workshop manager or owner still has to approve it.
            if (job.WorkAllowedBeforeApproval) throw new BusinessRuleException("job", "Work is already allowed to start.");
            job.WorkAllowedBy = Text.Required(r.AllowedBy, "allowedBy", "Who gave the word", 100);
            job.WorkAllowedHow = Text.Required(r.How, "how", "How it was given", 60);
            job.WorkRequestedAt = clock.Now;
            job.WorkRequestedBy = actor.UserId;
            action = "work_requested";
        }
        else if (r.Allowed)
        {
            // Approved by the workshop manager or owner, from a request or recorded by him directly.
            if (job.WorkAllowedBeforeApproval) throw new BusinessRuleException("job", "Work is already allowed to start.");
            var by = string.IsNullOrWhiteSpace(r.AllowedBy) && job.WorkRequestedAt is not null ? job.WorkAllowedBy : r.AllowedBy;
            var how = string.IsNullOrWhiteSpace(r.How) && job.WorkRequestedAt is not null ? job.WorkAllowedHow : r.How;
            job.WorkAllowedBy = Text.Required(by, "allowedBy", "Who gave the word", 100);
            job.WorkAllowedHow = Text.Required(how, "how", "How it was given", 60);
            job.WorkAllowedBeforeApproval = true;
            job.WorkAllowedAt = clock.Now;
            job.WorkAllowedRecordedBy = actor.UserId;
            action = "work_allowed";
        }
        else if (r.Decline)
        {
            if (!decides) throw new ForbiddenException("Only the workshop manager or the owner can decline the request.");
            if (job.WorkRequestedAt is null) throw new BusinessRuleException("job", "There is no request to decline.");
            job.WorkRequestedAt = null;
            job.WorkRequestedBy = null;
            action = "work_request_declined";
        }
        else
        {
            // Stopped by the workshop manager or owner, or a request withdrawn by the person who made it.
            if (!decides && (job.WorkAllowedBeforeApproval || job.WorkRequestedBy != actor.UserId))
                throw new ForbiddenException("Only the workshop manager or the owner can change this.");
            job.WorkAllowedBeforeApproval = false;
            job.WorkRequestedAt = null;
            job.WorkRequestedBy = null;
            action = "work_allowed_cleared";
        }
        if (action == "work_allowed") { job.WorkRequestedAt = null; job.WorkRequestedBy = null; }
        Audit.Add(db, clock, actor, action, "job", job.Id, before,
            new { job.WorkAllowedBeforeApproval, job.WorkAllowedBy, job.WorkAllowedHow, job.WorkRequestedAt });
        await SaveAsync(ct);
        // Work allowed before approval follows the estimate onto the work order, marked as not approved yet.
        if (job.WorkAllowedBeforeApproval) await WorkOrderService.AddNeededSectionsAsync(db, clock, actor, job.Id, ct);
        return job;
    }

    public async Task<Page<JobListItem>> ListAsync(Actor actor, string? q, JobStatus? status, int page, int size, CancellationToken ct = default, bool workBeforeApproval = false, bool openOnly = false,
        DateOnly? from = null, DateOnly? to = null)
    {
        Permissions.Require(actor, Permission.JobsView);
        size = Math.Clamp(size, 1, 100);
        page = Math.Max(1, page);
        // Repaints are sub jobs: they show on the job they belong to, not as jobs of their own.
        var query = db.Jobs.AsNoTracking().Where(j => j.JobType != JobType.Repaint);
        // The date the vehicle came in, by the garage's own day.
        if (from is { } f)
        {
            var start = new DateTimeOffset(f.ToDateTime(TimeOnly.MinValue), LocalTime.Offset);
            query = query.Where(j => j.VehicleInAt >= start);
        }
        if (to is { } t)
        {
            var end = new DateTimeOffset(t.AddDays(1).ToDateTime(TimeOnly.MinValue), LocalTime.Offset);
            query = query.Where(j => j.VehicleInAt < end);
        }
        if (status is { } s) query = query.Where(j => j.Status == s);
        if (workBeforeApproval) query = query.Where(j => j.WorkAllowedBeforeApproval && j.Status != JobStatus.Closed && j.Status != JobStatus.Cancelled);
        if (openOnly) query = query.Where(j => j.Status != JobStatus.Closed && j.Status != JobStatus.Cancelled);
        var term = Text.Clean(q);
        if (term.Length > 0)
        {
            var key = Text.PlateKey(term);
            var like = $"%{EscapeLike(term)}%";
            query = query.Where(j =>
                EF.Functions.ILike(j.JobNo, like, "\\") ||
                (key.Length > 0 && j.Vehicle!.PlateKey.Contains(key)) ||
                EF.Functions.ILike(j.Customer!.Name, like, "\\") ||
                j.Customer!.Phone.Contains(term) ||
                EF.Functions.ILike(j.ClaimNo, like, "\\"));
        }
        var total = await query.CountAsync(ct);
        var items = await query
            .OrderByDescending(j => j.VehicleInAt).ThenByDescending(j => j.Id)
            .Skip((page - 1) * size).Take(size)
            .Select(j => new JobListItem(j.Id, j.JobNo, j.JobType, j.Status, j.Vehicle!.Province, j.Vehicle.PlateNo,
                (j.Vehicle.Make + " " + j.Vehicle.Model).Trim(), j.Customer!.Name, j.Insurer != null ? j.Insurer.Name : null,
                j.VehicleInAt, j.AccidentDate, j.WorkAllowedBeforeApproval, j.Categories,
                db.Jobs.Count(r => r.RepaintOfJobId == j.Id && r.Status != JobStatus.Cancelled && r.DeletedAt == null)))
            .ToListAsync(ct);
        return new(items, total, page, size);
    }

    /// <summary>
    /// Deletes a job, for the owner only. A job with money on it (an invoice, a payment, a shop bill, stock or pay
    /// booked to it) can't be deleted until those are cancelled or reversed. The job is kept hidden for the audit and
    /// its number is not used again.
    /// </summary>
    public async Task DeleteAsync(Actor actor, long jobId, string? reason, CancellationToken ct = default)
    {
        if (!Roles.IsTop(actor.Role)) throw new ForbiddenException("Only the owner can delete a job.");
        var why = Text.Required(reason, "reason", "Why the job is deleted", 300);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var job = await db.Jobs.FirstOrDefaultAsync(j => j.Id == jobId, ct) ?? throw new NotFoundException("Job not found.");
        var open = await db.JournalLines.Where(l => db.Journal.Any(e => e.Id == l.EntryId && e.JobId == jobId))
            .GroupBy(l => l.AccountCode).Select(g => new { g.Key, Net = g.Sum(l => l.Debit - l.Credit) }).Where(x => x.Net != 0).CountAsync(ct);
        var problems = new List<string>();
        if (open > 0) problems.Add("money is booked to it");
        if (await db.Invoices.AnyAsync(i => i.JobId == jobId, ct)) problems.Add("it has been invoiced");
        if (await db.Receipts.AnyAsync(r => r.JobId == jobId && r.ChequeState != ChequeState.Bounced, ct)) problems.Add("a payment was taken on it");
        if (await db.SupplierBills.AnyAsync(b => b.JobId == jobId && b.CancelledAt == null, ct)) problems.Add("a shop bill is on it");
        if (await db.Jobs.AnyAsync(j => j.RepaintOfJobId == jobId, ct)) problems.Add("a repaint job was opened from it");
        if (problems.Count > 0)
            throw new BusinessRuleException("job", $"This job can't be deleted because {string.Join(", ", problems)}. Cancel or reverse those first.");
        var before = new { job.JobNo, job.Status };
        job.DeletedAt = clock.Now;
        job.DeletedBy = actor.UserId;
        job.Status = JobStatus.Cancelled;
        await SaveAsync(ct);
        Audit.Add(db, clock, actor, "delete", "job", job.Id, before, new { job.JobNo, reason = why }, jobId: job.Id);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static string EscapeLike(string s) => s.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private async Task SaveAsync(CancellationToken ct)
    {
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("Someone else changed this record. Reload it and try again."); }
    }
}
