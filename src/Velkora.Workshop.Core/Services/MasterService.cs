using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

public sealed record VehicleMatch(long VehicleId, string Province, string PlateNo, string Make, string Model, long CustomerId,
    string CustomerName, string CustomerPhone, int Jobs);

public sealed record VehicleLookup(long VehicleId, string Province, string PlateNo, string Make, string Model, BodyType BodyType,
    long CustomerId, string CustomerName, string CustomerPhone, string CustomerAddress, IReadOnlyList<JobListItem> PastJobs);

public sealed record CreateUserRequest(string? Username, string? DisplayName, Role Role, string? Password, long? EmployeeId = null);

public sealed record UserItem(long Id, string Username, string DisplayName, Role Role, bool IsActive, DateTimeOffset CreatedAt, long? EmployeeId,
    IReadOnlyList<string> Added, IReadOnlyList<string> Removed, IReadOnlyList<string> Effective, bool IsSupport = false);

/// <summary>A login's position and the rights the owner gave or took away for him.</summary>
public sealed record UserAccessInput(Role Role, IReadOnlyList<string>? Added, IReadOnlyList<string>? Removed, string? DisplayName = null);

public sealed record PersonItem(long Id, string Name, Role Role);

public sealed record ProfileInput(string? Name, string? Address, string? Phones, string? Email, string? RegistrationNo, decimal DefaultCustomerPercent, decimal? TargetMarginPercent = null,
    string? SignInTagline = null, string? SignInServices = null, string? BankAccountName = null, string? BankAccountNo = null,
    string? BankName = null, string? BankBranch = null, string? LetterSignatory = null, string? LetterSignatoryTitle = null,
    string? JobNoPrefix = null, long? NextJobNo = null, decimal? PettyCashFloat = null,
    string? QuoteName = null, string? QuoteAddress = null, string? QuotePhone = null, string? QuoteEmail = null, string? QuoteRegNo = null,
    string? QuoteFooter = null, long? NextQuoteNo = null, bool? TechnicianLogins = null, bool? FinishPhotosBeforeInvoice = null,
    decimal? PaintRatePerPanel = null);

public sealed record InsurerInput(string? Name, string? Address, bool IsActive);

public sealed class MasterService(WorkshopDb db, IClock clock)
{
    public async Task<VehicleLookup?> FindVehicleAsync(Actor actor, string plate, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var key = Text.PlateKey(plate);
        if (key.Length < 3) return null;
        var v = await db.Vehicles.AsNoTracking().Include(x => x.Customer).FirstOrDefaultAsync(x => x.PlateKey == key, ct);
        if (v is null) return null;
        var jobs = await db.Jobs.AsNoTracking().Where(j => j.VehicleId == v.Id).OrderByDescending(j => j.VehicleInAt).Take(10)
            .Select(j => new JobListItem(j.Id, j.JobNo, j.JobType, j.Status, v.Province, v.PlateNo, (v.Make + " " + v.Model).Trim(),
                j.Customer!.Name, j.Insurer != null ? j.Insurer.Name : null, j.VehicleInAt, j.AccidentDate, j.WorkAllowedBeforeApproval))
            .ToListAsync(ct);
        return new(v.Id, v.Province, v.PlateNo, v.Make, v.Model, v.BodyType, v.CustomerId, v.Customer!.Name, v.Customer.Phone, v.Customer.Address, jobs);
    }

    /// <summary>Vehicles whose number starts with or contains what was typed, with their owner, for the new job dropdown.</summary>
    public async Task<IReadOnlyList<VehicleMatch>> SearchVehiclesAsync(Actor actor, string? q, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var key = Text.PlateKey(q ?? "");
        if (key.Length < 2) return [];
        return await db.Vehicles.AsNoTracking().Where(v => v.PlateKey.Contains(key))
            .OrderBy(v => v.PlateKey.StartsWith(key) ? 0 : 1).ThenBy(v => v.PlateKey).Take(8)
            .Select(v => new VehicleMatch(v.Id, v.Province, v.PlateNo, v.Make, v.Model, v.CustomerId, v.Customer!.Name, v.Customer.Phone,
                db.Jobs.Count(j => j.VehicleId == v.Id)))
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Customer>> SearchCustomersAsync(Actor actor, string? q, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var term = Text.Clean(q);
        if (term.Length < 2) return [];
        var like = "%" + term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
        return await db.Customers.AsNoTracking()
            .Where(c => EF.Functions.ILike(c.Name, like, "\\") || c.Phone.Contains(term))
            .OrderBy(c => c.Name).Take(20).ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Insurer>> InsurersAsync(Actor actor, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        return await db.Insurers.AsNoTracking().OrderBy(i => i.Name).ToListAsync(ct);
    }

    public async Task<Insurer> AddInsurerAsync(Actor actor, string? name, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.InsurersManage);
        var n = Text.Required(name, "name", "Insurer name", 100);
        if (await db.Insurers.AnyAsync(i => i.Name.ToLower() == n.ToLower(), ct))
            throw new BusinessRuleException("name", "This insurer is already on the list.");
        var ins = new Insurer { Name = n, Address = KnownInsurers.AddressFor(n) };
        db.Insurers.Add(ins);
        await db.SaveChangesAsync(ct);
        Audit.Add(db, clock, actor, "create", "insurer", ins.Id, after: ins);
        await db.SaveChangesAsync(ct);
        return ins;
    }

    public async Task<Insurer> SaveInsurerAsync(Actor actor, long id, InsurerInput r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.InsurersManage);
        var ins = await db.Insurers.FirstOrDefaultAsync(i => i.Id == id, ct) ?? throw new NotFoundException("Insurer not found.");
        var before = new { ins.Name, ins.Address, ins.IsActive };
        var n = Text.Required(r.Name, "name", "Insurer name", 100);
        if (await db.Insurers.AnyAsync(i => i.Id != id && i.Name.ToLower() == n.ToLower(), ct))
            throw new BusinessRuleException("name", "This insurer is already on the list.");
        ins.Name = n;
        ins.Address = Text.Optional(r.Address, "address", "Address", 300);
        ins.IsActive = r.IsActive;
        Audit.Add(db, clock, actor, "update", "insurer", ins.Id, before, new { ins.Name, ins.Address, ins.IsActive });
        await db.SaveChangesAsync(ct);
        return ins;
    }

    public static readonly string[] LetterKinds = ["claim-release", "claim-and-towing", "towing-release", "advance-customer", "advance-garage", "delivery-order"];

    /// <summary>Notes on the job's activity list that a letter to the insurer was printed, so the office can see it went out.</summary>
    public async Task RecordLetterAsync(Actor actor, long jobId, string? kind, IReadOnlyList<string>? parts, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        if (kind is null || !LetterKinds.Contains(kind)) throw new BusinessRuleException("kind", "Choose a letter.");
        var job = await db.Jobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == jobId, ct) ?? throw new NotFoundException("Job not found.");
        if (job.InsurerId is null) throw new BusinessRuleException("kind", "Letters to the insurer are for insurance jobs.");
        Audit.Add(db, clock, actor, "print_letter", "job", jobId, after: new { kind, parts }, jobId: jobId);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<UserItem>> UsersAsync(Actor actor, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.UsersManage);
        var users = await db.Users.AsNoTracking().Where(u => u.DeletedAt == null).OrderBy(u => u.DisplayName).ToListAsync(ct);
        return users.Select(Item).ToList();
    }

    private static UserItem Item(User u)
    {
        var a = Permissions.ActorFor(u);
        return new UserItem(u.Id, u.Username, u.DisplayName, u.Role, u.IsActive, u.CreatedAt, u.EmployeeId,
            u.PermissionsAdded.Order().ToList(), u.PermissionsRemoved.Order().ToList(), Permissions.For(a), u.IsSupport);
    }

    /// <summary>What each position can do before any change for one person, so the screen can show the ticks.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> RoleDefaults(Actor actor)
    {
        Permissions.Require(actor, Permission.UsersManage);
        return Enum.GetValues<Role>().ToDictionary(r => r.ToString(), r => Permissions.For(r));
    }

    /// <summary>The owner's or administrator's logins can only be changed by the owner.</summary>
    private static void GuardTop(Actor actor, User u)
    {
        if ((u.Role is Role.Owner or Role.Admin) && actor.Role != Role.Owner && u.Id != actor.UserId)
            throw new ForbiddenException("Only the owner can change the owner's or the system administrator's login.");
    }

    private async Task<User> LiveUserAsync(long id, CancellationToken ct) =>
        await db.Users.FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null, ct) ?? throw new NotFoundException("User not found.");

    /// <summary>Changes a login's position and the rights added or taken away for him. Takes effect on his next request.</summary>
    public async Task<UserItem> SetAccessAsync(Actor actor, long userId, UserAccessInput r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.UsersManage);
        if (!Enum.IsDefined(r.Role)) throw new BusinessRuleException("role", "Choose a position.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7400101)", ct);
        var u = await LiveUserAsync(userId, ct);
        GuardTop(actor, u);
        if ((r.Role is Role.Owner or Role.Admin) && actor.Role != Role.Owner) throw new ForbiddenException("Only the owner can make someone owner or system administrator.");
        if (u.Id == actor.UserId && r.Role != u.Role) throw new BusinessRuleException("role", "You can't change your own position.");
        if (u.Role == Role.Owner && r.Role != Role.Owner && !await db.Users.AnyAsync(x => x.Id != u.Id && x.Role == Role.Owner && x.IsActive && x.DeletedAt == null, ct))
            throw new BusinessRuleException("role", "The garage needs at least one active owner login.");
        if (r.Role == Role.Technician && u.Role != Role.Technician && (await db.Profile.AsNoTracking().FirstOrDefaultAsync(ct))?.TechnicianLogins == false)
            throw new BusinessRuleException("role", "Technicians don't sign in at this garage.");
        List<string> Clean(IReadOnlyList<string>? names, string field)
        {
            var list = new List<string>();
            foreach (var n in names ?? [])
            {
                if (!Enum.TryParse<Permission>(n, out var p) || !Enum.IsDefined(p)) throw new BusinessRuleException(field, $"Unknown right {n}.");
                if (field == "added" && Permissions.OwnerOnly.Contains(p)) throw new BusinessRuleException(field, "Managing logins stays with the owner and the system administrator.");
                if (!list.Contains(p.ToString())) list.Add(p.ToString());
            }
            return list;
        }
        var defaults = Permissions.Defaults(r.Role).Select(p => p.ToString()).ToHashSet();
        // Keep only real changes: an added right he already has by position, or a removed one he never had, means nothing.
        var added = Clean(r.Added, "added").Where(n => !defaults.Contains(n)).ToList();
        var removed = Clean(r.Removed, "removed").Where(defaults.Contains).ToList();
        if (r.Role is Role.Owner or Role.Admin) { added.Clear(); removed.Clear(); }
        var before = new { u.Role, Added = u.PermissionsAdded.ToList(), Removed = u.PermissionsRemoved.ToList(), u.DisplayName };
        u.Role = r.Role;
        u.PermissionsAdded = added;
        u.PermissionsRemoved = removed;
        if (r.DisplayName is not null) u.DisplayName = Text.Required(r.DisplayName, "displayName", "Name", 100);
        Audit.Add(db, clock, actor, "set_access", "user", u.Id, before, new { u.Role, Added = added, Removed = removed, u.DisplayName });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return Item(u);
    }

    /// <summary>
    /// The owner sets a new password for a login, for when he forgets his. Passwords are never shown, because only a
    /// one way hash is kept. When no password is given one is made up and returned once. His sessions are signed out.
    /// </summary>
    public async Task<string> SetPasswordAsync(Actor actor, long userId, string? password, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.UsersManage);
        var u = await LiveUserAsync(userId, ct);
        GuardTop(actor, u);
        var pass = string.IsNullOrEmpty(password) ? MakePassword() : password;
        u.PasswordHash = AuthService.HashPassword(pass);
        u.FailedSignIns = 0;
        u.LockedUntil = null;
        if (u.Id != actor.UserId) await RevokeSessionsAsync(u.Id, ct);
        Audit.Add(db, clock, actor, "set_password", "user", u.Id);
        await db.SaveChangesAsync(ct);
        return pass;
    }

    private async Task RevokeSessionsAsync(long userId, CancellationToken ct)
    {
        foreach (var x in await db.Sessions.Where(x => x.UserId == userId && x.RevokedAt == null).ToListAsync(ct)) x.RevokedAt = clock.Now;
    }

    public const string SupportUsername = "velkora.support";

    /// <summary>
    /// Makes the supplier's support login, or gives it a new password and switches it back on. Run only from the server
    /// (support-login), never from the app. Signs it out everywhere and returns the new password, shown once.
    /// </summary>
    /// <remarks>
    /// When the owner switched the login off or deleted it, that is his decision: it is refused unless reactivate is
    /// given, which should only be done with his agreement. The reason is printed so the operator sees it.
    /// </remarks>
    public async Task<string> SupportLoginAsync(bool reactivate = false, CancellationToken ct = default)
    {
        var u = await db.Users.FirstOrDefaultAsync(x => x.IsSupport && x.DeletedAt == null, ct);
        if (!reactivate)
        {
            if (u is { IsActive: false })
                throw new BusinessRuleException("support", "The garage owner switched the support login off. Ask him first; then run it again with --reactivate.");
            if (u is null && await db.Users.AnyAsync(x => x.IsSupport && x.DeletedAt != null, ct))
                throw new BusinessRuleException("support", "The garage owner deleted the support login. Ask him first; then run it again with --reactivate.");
        }
        var pass = MakePassword(16);
        if (u is null)
        {
            if (await db.Users.AnyAsync(x => x.Username == SupportUsername, ct))
                throw new BusinessRuleException("username", $"The username {SupportUsername} is taken by another login.");
            u = new User { Username = SupportUsername, DisplayName = "Velkora support", Role = Role.Admin, IsSupport = true, CreatedAt = clock.Now };
            db.Users.Add(u);
        }
        else await RevokeSessionsAsync(u.Id, ct);
        u.PasswordHash = AuthService.HashPassword(pass);
        u.IsActive = true;
        u.FailedSignIns = 0;
        u.LockedUntil = null;
        await db.SaveChangesAsync(ct);
        Audit.Add(db, clock, null, reactivate ? "support_login_reactivated" : "support_login_reset", "user", u.Id);
        await db.SaveChangesAsync(ct);
        return pass;
    }

    /// <summary>Letters and digits, without ones that look alike (0 O 1 l I).</summary>
    private static string MakePassword(int length = 10)
    {
        const string chars = "abcdefghjkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        return new string(Enumerable.Range(0, length).Select(_ => chars[System.Security.Cryptography.RandomNumberGenerator.GetInt32(chars.Length)]).ToArray());
    }

    /// <summary>
    /// Deletes a login: it leaves the lists and can never sign in. The row is kept so his name stays on the work he did.
    /// The username is freed for a new login.
    /// </summary>
    public async Task DeleteUserAsync(Actor actor, long userId, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.UsersManage);
        if (userId == actor.UserId) throw new BusinessRuleException("user", "You can't delete your own login.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(7400101)", ct);
        var u = await LiveUserAsync(userId, ct);
        GuardTop(actor, u);
        if (u.Role == Role.Owner && !await db.Users.AnyAsync(x => x.Id != u.Id && x.Role == Role.Owner && x.IsActive && x.DeletedAt == null, ct))
            throw new BusinessRuleException("user", "The garage needs at least one active owner login.");
        var before = new { u.Username, u.DisplayName, u.Role };
        u.IsActive = false;
        u.DeletedAt = clock.Now;
        u.EmployeeId = null;
        var tag = $"~deleted{u.Id}";
        u.Username = (u.Username.Length + tag.Length > 60 ? u.Username[..(60 - tag.Length)] : u.Username) + tag;
        await RevokeSessionsAsync(u.Id, ct);
        Audit.Add(db, clock, actor, "delete", "user", u.Id, before);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Active logins, for pickers such as the service advisor. Any signed in user can see names and positions.</summary>
    public async Task<IReadOnlyList<PersonItem>> PeopleAsync(Actor actor, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        // The supplier's support login is nobody's service advisor or technician, so it is never offered in pickers.
        return await db.Users.AsNoTracking().Where(u => u.IsActive && !u.IsSupport).OrderBy(u => u.DisplayName)
            .Select(u => new PersonItem(u.Id, u.DisplayName, u.Role)).ToListAsync(ct);
    }

    /// <summary>Links a login to a staff member, so a technician sees his own jobs on his phone.</summary>
    public async Task LinkStaffAsync(Actor actor, long userId, long? employeeId, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.UsersManage);
        var u = await LiveUserAsync(userId, ct);
        if (employeeId is { } e)
        {
            if (!await db.Employees.AnyAsync(x => x.Id == e && x.IsActive, ct)) throw new BusinessRuleException("employeeId", "Choose an active staff member.");
            if (await db.Users.AnyAsync(x => x.EmployeeId == e && x.Id != userId, ct)) throw new BusinessRuleException("employeeId", "Another login is already linked to this staff member.");
        }
        var before = new { u.EmployeeId };
        u.EmployeeId = employeeId;
        Audit.Add(db, clock, actor, "link_staff", "user", userId, before, new { u.EmployeeId });
        await db.SaveChangesAsync(ct);
    }

    public async Task<User> CreateUserAsync(Actor? actor, CreateUserRequest r, CancellationToken ct = default)
    {
        if (actor is not null) Permissions.Require(actor, Permission.UsersManage);
        if (!Enum.IsDefined(r.Role)) throw new BusinessRuleException("role", "Choose a position.");
        if (actor is not null && (r.Role is Role.Owner or Role.Admin) && actor.Role != Role.Owner)
            throw new ForbiddenException("Only the owner can make someone owner or system administrator.");
        var username = Text.Required(r.Username, "username", "Username", 60).ToLowerInvariant();
        if (!username.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-'))
            throw new BusinessRuleException("username", "Username can only have letters, numbers, dots, dashes and underscores.");
        if (await db.Users.AnyAsync(u => u.Username == username, ct)) throw new BusinessRuleException("username", "This username is taken.");
        if (r.Role == Role.Technician && (await db.Profile.AsNoTracking().FirstOrDefaultAsync(ct))?.TechnicianLogins == false)
            throw new BusinessRuleException("role", "Technicians don't sign in at this garage. Add them as staff; the workshop manager puts them on the work order.");
        var user = new User
        {
            Username = username,
            DisplayName = Text.Required(r.DisplayName, "displayName", "Name", 100),
            Role = r.Role,
            PasswordHash = AuthService.HashPassword(r.Password ?? ""),
            CreatedAt = clock.Now,
        };
        if (r.EmployeeId is { } emp)
        {
            if (!await db.Employees.AnyAsync(x => x.Id == emp && x.IsActive, ct)) throw new BusinessRuleException("employeeId", "Choose an active staff member.");
            if (await db.Users.AnyAsync(x => x.EmployeeId == emp, ct)) throw new BusinessRuleException("employeeId", "Another login is already linked to this staff member.");
            user.EmployeeId = emp;
        }
        db.Users.Add(user);
        await db.SaveChangesAsync(ct);
        Audit.Add(db, clock, actor, "create", "user", user.Id, after: new { user.Username, user.DisplayName, user.Role });
        await db.SaveChangesAsync(ct);
        return user;
    }

    public async Task SetUserActiveAsync(Actor actor, long userId, bool active, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.UsersManage);
        if (userId == actor.UserId && !active) throw new BusinessRuleException("user", "You can't switch off your own login.");
        var u = await LiveUserAsync(userId, ct);
        GuardTop(actor, u);
        if (!active && u.Role == Role.Owner && !await db.Users.AnyAsync(x => x.Id != u.Id && x.Role == Role.Owner && x.IsActive && x.DeletedAt == null, ct))
            throw new BusinessRuleException("user", "The garage needs at least one active owner login.");
        u.IsActive = active;
        if (!active)
            await db.Sessions.Where(s => s.UserId == userId && s.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevokedAt, clock.Now), ct);
        Audit.Add(db, clock, actor, active ? "activate" : "deactivate", "user", userId);
        await db.SaveChangesAsync(ct);
    }

    public Task<long> NextJobNoAsync(CancellationToken ct = default) => JobNumbers.PeekAsync(db, ct);
    public Task<long> NextQuoteNoAsync(CancellationToken ct = default) => Counters.PeekAsync(db, Counters.QuoteNo, ct);

    public async Task<GarageProfile> ProfileAsync(CancellationToken ct = default) =>
        await db.Profile.AsNoTracking().FirstOrDefaultAsync(ct) ?? new GarageProfile();

    public async Task<GarageProfile> SaveProfileAsync(Actor? actor, ProfileInput p, CancellationToken ct = default)
    {
        if (actor is not null) Permissions.Require(actor, Permission.SettingsManage);
        if (p.DefaultCustomerPercent is < 0 or > 100) throw new BusinessRuleException("defaultCustomerPercent", "Customer share must be between 0 and 100%.");
        var row = await db.Profile.FirstOrDefaultAsync(ct);
        var before = row is null ? null : new { row.Name, row.Address, row.Phones, row.Email, row.RegistrationNo, row.DefaultCustomerPercent };
        if (row is null) { row = new GarageProfile(); db.Profile.Add(row); }
        row.Name = Text.Required(p.Name, "name", "Garage name", 120);
        row.Address = Text.Optional(p.Address, "address", "Address", 300);
        row.Phones = Text.Optional(p.Phones, "phones", "Phone numbers", 200);
        row.Email = Text.Optional(p.Email, "email", "Email", 120);
        row.RegistrationNo = Text.Optional(p.RegistrationNo, "registrationNo", "Registration number", 40);
        row.DefaultCustomerPercent = p.DefaultCustomerPercent;
        if (p.TargetMarginPercent is { } tm)
        {
            if (tm is < 0 or > 90) throw new BusinessRuleException("targetMarginPercent", "Target margin must be between 0 and 90%.");
            row.TargetMarginPercent = tm;
        }
        if (p.SignInTagline is not null) row.SignInTagline = Text.Optional(p.SignInTagline, "signInTagline", "Sign in page tagline", 80);
        if (p.SignInServices is not null) row.SignInServices = Text.Optional(p.SignInServices, "signInServices", "Services on the sign in page", 200);
        if (p.BankAccountName is not null) row.BankAccountName = Text.Optional(p.BankAccountName, "bankAccountName", "Account name", 120);
        if (p.BankAccountNo is not null) row.BankAccountNo = Text.Optional(p.BankAccountNo, "bankAccountNo", "Account number", 40);
        if (p.BankName is not null) row.BankName = Text.Optional(p.BankName, "bankName", "Bank", 80);
        if (p.BankBranch is not null) row.BankBranch = Text.Optional(p.BankBranch, "bankBranch", "Branch", 80);
        if (p.LetterSignatory is not null) row.LetterSignatory = Text.Optional(p.LetterSignatory, "letterSignatory", "Who signs the garage's letters", 100);
        if (p.LetterSignatoryTitle is not null) row.LetterSignatoryTitle = Text.Optional(p.LetterSignatoryTitle, "letterSignatoryTitle", "Title", 60);
        if (p.JobNoPrefix is not null)
        {
            var px = Text.Optional(p.JobNoPrefix, "jobNoPrefix", "Job number prefix", 10).ToUpperInvariant();
            if (!px.All(char.IsAsciiLetterOrDigit)) throw new BusinessRuleException("jobNoPrefix", "Use letters and numbers only, for example GAL.");
            row.JobNoPrefix = px;
        }
        if (p.PettyCashFloat is { } pf)
        {
            if (pf is < 0 or > 10_000_000m) throw new BusinessRuleException("pettyCashFloat", "Enter the petty cash amount.");
            row.PettyCashFloat = Money.Round(pf);
        }
        if (p.QuoteName is not null) row.QuoteName = Text.Optional(p.QuoteName, "quoteName", "Name on the parts quotation", 100);
        if (p.QuoteAddress is not null) row.QuoteAddress = Text.Optional(p.QuoteAddress, "quoteAddress", "Address", 200);
        if (p.QuotePhone is not null) row.QuotePhone = Text.Optional(p.QuotePhone, "quotePhone", "Hot line", 60);
        if (p.QuoteEmail is not null) row.QuoteEmail = Text.Optional(p.QuoteEmail, "quoteEmail", "Email", 100);
        if (p.QuoteRegNo is not null) row.QuoteRegNo = Text.Optional(p.QuoteRegNo, "quoteRegNo", "Business reg. no.", 40);
        if (p.QuoteFooter is not null) row.QuoteFooter = Text.Optional(p.QuoteFooter, "quoteFooter", "Line under the table", 200);
        if (p.FinishPhotosBeforeInvoice is { } fp) row.FinishPhotosBeforeInvoice = fp;
        if (p.PaintRatePerPanel is { } pr)
        {
            if (pr is < 0 or > 1_000_000m) throw new BusinessRuleException("paintRatePerPanel", "Enter the painter's rate per panel.");
            row.PaintRatePerPanel = Money.Round(pr);
        }
        if (p.TechnicianLogins is { } tl && tl != row.TechnicianLogins)
        {
            row.TechnicianLogins = tl;
            // Switching them off ends any technician still signed in.
            if (!tl)
            {
                var techs = db.Users.Where(u => u.Role == Role.Technician).Select(u => u.Id);
                await db.Sessions.Where(x => techs.Contains(x.UserId) && x.RevokedAt == null).ExecuteUpdateAsync(x => x.SetProperty(y => y.RevokedAt, clock.Now), ct);
            }
        }
        long? nextQuote = null;
        if (p.NextQuoteNo is { } nq && nq != await Counters.PeekAsync(db, Counters.QuoteNo, ct))
        {
            if (nq is < 1 or > 99_999_999) throw new BusinessRuleException("nextQuoteNo", "Enter the next quotation number.");
            var usedQ = await db.PartQuotations.MaxAsync(x => (int?)x.QuoteNo, ct) ?? 0;
            if (nq <= usedQ) throw new BusinessRuleException("nextQuoteNo", $"Quotation number {usedQ} is already used. The next number must be higher.");
            nextQuote = nq;
        }
        long? nextNo = null;
        if (p.NextJobNo is { } next && next != await JobNumbers.PeekAsync(db, ct))
        {
            if (next is < 1 or > 99_999_999) throw new BusinessRuleException("nextJobNo", "Enter the next job number.");
            var used = await JobNumbers.HighestUsedAsync(db, JobNumbers.PrefixOf(row), ct);
            if (next <= used) throw new BusinessRuleException("nextJobNo", $"Job number {used} is already used. The next number must be higher.");
            nextNo = next;
        }
        Audit.Add(db, clock, actor, "update", "profile", 1, before, new { row.Name, row.Address, row.Phones, row.Email, row.RegistrationNo, row.DefaultCustomerPercent, row.TargetMarginPercent, row.SignInTagline, row.SignInServices,
            row.BankAccountName, row.BankAccountNo, row.BankName, row.BankBranch, row.LetterSignatory, row.LetterSignatoryTitle, row.JobNoPrefix, row.PettyCashFloat, nextJobNo = nextNo,
            row.QuoteName, row.QuoteAddress, row.QuotePhone, row.QuoteEmail, row.QuoteRegNo, row.QuoteFooter, nextQuoteNo = nextQuote,
            row.TechnicianLogins, row.FinishPhotosBeforeInvoice, row.PaintRatePerPanel });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);
        if (nextNo is { } nn) await JobNumbers.SetNextAsync(db, nn, ct);
        if (nextQuote is { } qn) await Counters.SetNextAsync(db, Counters.QuoteNo, qn, ct);
        await tx.CommitAsync(ct);
        return row;
    }
}
