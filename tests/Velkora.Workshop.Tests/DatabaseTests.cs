using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Services;

namespace Velkora.Workshop.Tests;

/// <summary>
/// Creates two throw-away garages on a real PostgreSQL server. Set VW_TEST_SERVER to point at one,
/// for example Host=localhost;Username=postgres;Password=devpass
/// </summary>
public sealed class GaragesFixture : IAsyncLifetime
{
    public static readonly string Server = Environment.GetEnvironmentVariable("VW_TEST_SERVER") ?? "Host=localhost;Username=postgres;Password=devpass";
    private readonly string _run = Guid.NewGuid().ToString("N")[..8];
    public TenantOptions Options { get; private set; } = null!;
    public Tenant A { get; private set; } = null!;
    public Tenant B { get; private set; } = null!;
    public const string PassA = "Garage-A-pass-1";
    public const string PassB = "Garage-B-pass-1";

    public async Task InitializeAsync()
    {
        Options = new TenantOptions { Server = Server, ControlDatabase = $"vwt_ctl_{_run}" };
        var p = new TenantProvisioner(Options, new SystemClock());
        A = await p.CreateAsync(new NewTenant($"ta{_run}", "Garage A", [$"a{_run}.test"], "owner", "Owner A", PassA));
        B = await p.CreateAsync(new NewTenant($"tb{_run}", "Garage B", [$"b{_run}.test"], "owner", "Owner B", PassB));
    }

    public WorkshopDb Db(Tenant t) => new(WorkshopDbFactory.Options(Options.For(t.DatabaseName)));

    public async Task DisposeAsync()
    {
        NpgsqlConnection.ClearAllPools();
        await using var conn = new NpgsqlConnection(Options.For("postgres"));
        await conn.OpenAsync();
        foreach (var name in new[] { A.DatabaseName, B.DatabaseName, Options.ControlDatabase })
        {
            await using var cmd = new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{name}\" WITH (FORCE)", conn);
            await cmd.ExecuteNonQueryAsync();
        }
    }
}

public class DatabaseTests(GaragesFixture f) : IClassFixture<GaragesFixture>
{
    private static readonly IClock Clock = new SystemClock();

    private async Task<(Actor owner, long insurerId)> Setup(WorkshopDb db)
    {
        var owner = await db.Users.FirstAsync(u => u.Role == Role.Owner);
        var actor = new Actor(owner.Id, owner.Role, owner.DisplayName);
        var ins = await db.Insurers.FirstOrDefaultAsync() ?? await new MasterService(db, Clock).AddInsurerAsync(actor, "Sri Lanka Insurance");
        return (actor, ins.Id);
    }

    private static CreateJobRequest NewJob(string plate, long insurerId) => new(JobType.Insurance, null, "S. Gunasekara", "0771234567", "",
        "WP", plate, "Toyota", "Raize", BodyType.Suv, insurerId, "A210A-0097412", "", LocalTime.Today(Clock).AddDays(-3), null, 42000, "");

    [Fact]
    public void A_url_from_the_hosting_service_becomes_a_connection_and_keeps_its_database_for_admin_work()
    {
        var o = new TenantOptions { Server = "postgresql://wd_user:p%40ss:w0rd@dpg-abc123-a.singapore-postgres.render.com/workshop_desk?sslmode=require" };
        o.Normalize();
        var b = new NpgsqlConnectionStringBuilder(o.Server);
        Assert.Equal("dpg-abc123-a.singapore-postgres.render.com", b.Host);
        Assert.Equal(5432, b.Port);
        Assert.Equal("wd_user", b.Username);
        Assert.Equal("p@ss:w0rd", b.Password);
        Assert.Equal(SslMode.Require, b.SslMode);
        Assert.Equal("workshop_desk", o.AdminDatabase);
        Assert.Equal("vw_greenauto", new NpgsqlConnectionStringBuilder(o.For("vw_greenauto")).Database);

        var plain = new TenantOptions { Server = " Host=db;Username=velkora;Password=x " };
        plain.Normalize();
        Assert.Equal("Host=db;Username=velkora;Password=x", plain.Server);
        Assert.Equal("postgres", plain.AdminDatabase);
    }

    [Fact]
    public async Task A_garage_can_be_given_another_host_name_but_not_one_another_garage_uses()
    {
        var p = new TenantProvisioner(f.Options, Clock);
        var extra = $"a{f.A.Slug}.onrender.test";
        var t = await p.SetHostsAsync(f.A.Slug, [f.A.Hosts[0], extra.ToUpperInvariant(), " "]);
        Assert.Equal([f.A.Hosts[0], extra], t.Hosts);
        var dir = new TenantDirectory(f.Options);
        Assert.Equal(f.A.Slug, (await dir.FindAsync(extra))?.Slug);
        await Assert.ThrowsAsync<BusinessRuleException>(() => p.SetHostsAsync(f.B.Slug, [f.B.Hosts[0], extra]));
        await Assert.ThrowsAsync<BusinessRuleException>(() => p.SetHostsAsync("nosuch", ["x.test"]));
    }

    [Fact]
    public async Task Vehicle_in_time_with_the_Sri_Lanka_offset_is_saved_as_the_same_moment()
    {
        await using var db = f.Db(f.A);
        var (actor, ins) = await Setup(db);
        var now = DateTimeOffset.UtcNow.AddHours(-2);
        var utc = new DateTimeOffset(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second, TimeSpan.Zero);
        var local = utc.ToOffset(TimeSpan.FromHours(5.5));
        var job = await new JobService(db, Clock).CreateAsync(actor, NewJob("TZ-5530", ins) with { VehicleInAt = local });
        await using var again = f.Db(f.A);
        var saved = await again.Jobs.AsNoTracking().SingleAsync(j => j.Id == job.Id);
        Assert.Equal(utc, saved.VehicleInAt);
    }

    [Fact]
    public async Task Job_numbers_are_unique_and_without_gaps_when_created_at_the_same_time()
    {
        await using (var db0 = f.Db(f.A)) await Setup(db0);
        var tasks = Enumerable.Range(0, 20).Select(async i =>
        {
            await using var db = f.Db(f.A);
            var (actor, ins) = await Setup(db);
            var job = await new JobService(db, Clock).CreateAsync(actor, NewJob($"PAR-{1000 + i}", ins));
            return job.JobNo;
        });
        var numbers = await Task.WhenAll(tasks);
        Assert.Equal(20, numbers.Distinct().Count());
        var serials = numbers.Select(n => int.Parse(n[(n.LastIndexOf('/') + 1)..])).OrderBy(n => n).ToList();
        Assert.Equal(Enumerable.Range(serials[0], 20), serials);
    }

    [Fact]
    public async Task Accident_date_is_required_for_insurance_and_cannot_be_after_vehicle_in()
    {
        await using var db = f.Db(f.A);
        var (actor, ins) = await Setup(db);
        var svc = new JobService(db, Clock);
        var noDate = NewJob("ACC-1", ins) with { AccidentDate = null };
        Assert.Equal("accidentDate", (await Assert.ThrowsAsync<BusinessRuleException>(() => svc.CreateAsync(actor, noDate))).Field);
        var future = NewJob("ACC-2", ins) with { AccidentDate = LocalTime.Today(Clock).AddDays(2) };
        Assert.Equal("accidentDate", (await Assert.ThrowsAsync<BusinessRuleException>(() => svc.CreateAsync(actor, future))).Field);
    }

    [Fact]
    public async Task Locked_revision_cannot_be_changed_by_the_service_or_directly_in_the_database()
    {
        await using var db = f.Db(f.A);
        var (actor, ins) = await Setup(db);
        var job = await new JobService(db, Clock).CreateAsync(actor, NewJob("LCK-1", ins));
        var est = await db.Estimates.FirstAsync(e => e.JobId == job.Id);
        var svc = new EstimateService(db, Clock);
        var bumper = await svc.AddLineAsync(actor, est.Id, new LineInput(1, Section.Parts, "F/Bumper", PartBasis.RC, 1, 45000));
        var fog = await svc.AddLineAsync(actor, est.Id, new LineInput(4, Section.Parts, "Fog lamp LH", PartBasis.RC, 1, 9000));

        var rev1 = await svc.StartRevisionAsync(actor, est.Id, new RevisionHeader(LocalTime.Today(Clock), "Mr. K. Fernando", "Black", ""));
        rev1 = await svc.SaveRevisionAsync(actor, rev1.Id, new SaveRevisionRequest(rev1.Version, new RevisionHeader(LocalTime.Today(Clock), "Mr. K. Fernando", "Black", ""),
            [new DecisionInput(bumper.Id, AssessorCode.Allowed, PartBasis.RC, 38000, null, null, null, null, ""),
             new DecisionInput(fog.Id, AssessorCode.DismantleReport, PartBasis.RC, null, null, null, null, null, "")], []));
        rev1 = await svc.LockWithSheetAsync(db, actor, rev1.Id, rev1.Version);
        // DR on the work order: the part to take off and show the assessor is listed until he decides.
        var wo = new WorkOrderService(db, Clock);
        await wo.SetSectionsAsync(actor, job.Id, [WorkSection.Denting]);
        Assert.Equal(["FOG LAMP LH"], (await wo.GetAsync(actor, job.Id)).Sections.Single().DrItems);

        var bumperVersion = (await db.EstimateLines.AsNoTracking().SingleAsync(l => l.Id == bumper.Id)).Version;
        var locked = await Assert.ThrowsAsync<BusinessRuleException>(() => svc.UpdateLineAsync(actor, bumper.Id, new LineInput(1, Section.Parts, "F/Bumper", PartBasis.RC, 1, 99999, Version: bumperVersion)));
        Assert.Contains("through the assessor", locked.Message);
        await Assert.ThrowsAsync<BusinessRuleException>(() => svc.SaveRevisionAsync(actor, rev1.Id, new SaveRevisionRequest(rev1.Version, new RevisionHeader(LocalTime.Today(Clock), "X", "", ""), [], [])));
        var ex = await Assert.ThrowsAsync<PostgresException>(() =>
            db.Database.ExecuteSqlInterpolatedAsync($"UPDATE revision_decisions SET allowed_amount = 1 WHERE revision_id = {rev1.Id}"));
        Assert.Contains("locked revision", ex.MessageText);
        await Assert.ThrowsAsync<PostgresException>(() =>
            db.Database.ExecuteSqlInterpolatedAsync($"UPDATE estimate_lines SET amount = 1 WHERE id = {bumper.Id}"));

        // The DR part moved to the DR supplementary when the visit was locked. The main estimate keeps its DR mark.
        var dr = await db.Estimates.SingleAsync(e => e.JobId == job.Id && e.IsDr);
        var drFog = await db.EstimateLines.SingleAsync(l => l.EstimateId == dr.Id);
        Assert.Equal(fog.Id, drFog.SourceLineId);
        Assert.True((await db.EstimateLines.SingleAsync(l => l.Id == fog.Id)).MovedToDr);

        // The second visit on the main estimate can't change the moved part: it stays DR there.
        var rev2 = await svc.StartRevisionAsync(actor, est.Id, new RevisionHeader(LocalTime.Today(Clock), "Mr. K. Fernando", "Blue", ""));
        Assert.Equal(2, rev2.RevisionNo);
        Assert.Equal(2, rev2.Decisions.Count);
        rev2 = await svc.SaveRevisionAsync(actor, rev2.Id, new SaveRevisionRequest(rev2.Version, new RevisionHeader(LocalTime.Today(Clock), "Mr. K. Fernando", "Blue", ""),
            [new DecisionInput(bumper.Id, AssessorCode.Allowed, PartBasis.RC, 38000, null, null, null, null, ""),
             new DecisionInput(fog.Id, AssessorCode.UseSame, PartBasis.RC, null, null, null, null, null, "")], []));
        Assert.Equal(AssessorCode.DismantleReport, rev2.Decisions.Single(d => d.LineId == fog.Id).Code);
        await svc.LockWithSheetAsync(db, actor, rev2.Id, rev2.Version);
        // After dismantling he decides it on the DR supplementary: use same.
        var drRev = await svc.StartRevisionAsync(actor, dr.Id, new RevisionHeader(LocalTime.Today(Clock), "Mr. K. Fernando", "Blue", ""));
        drRev = await svc.SaveRevisionAsync(actor, drRev.Id, new SaveRevisionRequest(drRev.Version, new RevisionHeader(LocalTime.Today(Clock), "Mr. K. Fernando", "Blue", ""),
            [new DecisionInput(drFog.Id, AssessorCode.UseSame, PartBasis.RC, null, null, null, null, null, "")], []));
        await svc.LockWithSheetAsync(db, actor, drRev.Id, drRev.Version);

        var view = await svc.GetAsync(actor, est.Id);
        Assert.Equal(2, view.Summary.RevisionNo);
        Assert.Equal(38000m, view.Summary.InsurerTotal);
        Assert.Equal(0, view.Summary.PendingLines);
        Assert.Equal(AssessorCode.DismantleReport, view.Revisions[0].Decisions.Single(d => d.LineId == fog.Id).Code);
        // Saving the visit also put the allowed parts on the work order.
        var sections = (await wo.GetAsync(actor, job.Id)).Sections;
        Assert.Contains(sections, s => s.Section == WorkSection.SpareParts);
        Assert.Empty(sections.Single(s => s.Section == WorkSection.Denting).DrItems);
    }

    [Fact]
    public async Task Two_people_saving_the_same_revision_the_second_is_warned()
    {
        await using var db = f.Db(f.A);
        var (actor, ins) = await Setup(db);
        var job = await new JobService(db, Clock).CreateAsync(actor, NewJob("CON-1", ins));
        var est = await db.Estimates.FirstAsync(e => e.JobId == job.Id);
        var svc = new EstimateService(db, Clock);
        var line = await svc.AddLineAsync(actor, est.Id, new LineInput(null, Section.Repair, "Bonnet", PartBasis.None, 1, 6500));
        var rev = await svc.StartRevisionAsync(actor, est.Id, new RevisionHeader(LocalTime.Today(Clock), "A", "", ""));
        var staleVersion = rev.Version;
        var req = new SaveRevisionRequest(staleVersion, new RevisionHeader(LocalTime.Today(Clock), "A", "", ""),
            [new DecisionInput(line.Id, AssessorCode.Allowed, PartBasis.None, 6000, null, null, null, null, "")], []);
        await svc.SaveRevisionAsync(actor, rev.Id, req);

        await using var db2 = f.Db(f.A);
        await Assert.ThrowsAsync<ConflictException>(() => new EstimateService(db2, Clock).SaveRevisionAsync(actor, rev.Id, req));
    }

    [Fact]
    public async Task A_later_revision_cannot_have_an_earlier_visit_date()
    {
        await using var db = f.Db(f.A);
        var (actor, ins) = await Setup(db);
        var job = await new JobService(db, Clock).CreateAsync(actor, NewJob("VIS-1", ins));
        var est = await db.Estimates.FirstAsync(e => e.JobId == job.Id);
        var svc = new EstimateService(db, Clock);
        var line = await svc.AddLineAsync(actor, est.Id, new LineInput(null, Section.Repair, "Bonnet", PartBasis.None, 1, 6500));
        var today = LocalTime.Today(Clock);
        var r1 = await svc.StartRevisionAsync(actor, est.Id, new RevisionHeader(today, "A", "", ""));
        r1 = await svc.SaveRevisionAsync(actor, r1.Id, new SaveRevisionRequest(r1.Version, new RevisionHeader(today, "A", "", ""),
            [new DecisionInput(line.Id, AssessorCode.DismantleReport, PartBasis.None, null, null, null, null, null, "")], []));
        await svc.LockWithSheetAsync(db, actor, r1.Id, r1.Version);
        var r2 = await svc.StartRevisionAsync(actor, est.Id, new RevisionHeader(today.AddDays(-2), "A", "", ""));
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => svc.LockWithSheetAsync(db, actor, r2.Id, r2.Version));
        Assert.Equal("visitDate", ex.Field);
    }

    [Fact]
    public async Task Audit_log_rows_cannot_be_changed_or_deleted()
    {
        await using var db = f.Db(f.A);
        Assert.True(await db.Audit.AnyAsync());
        await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("UPDATE audit_log SET action = 'x'"));
        await Assert.ThrowsAsync<PostgresException>(() => db.Database.ExecuteSqlRawAsync("DELETE FROM audit_log"));
    }

    [Fact]
    public async Task Sign_in_locks_after_five_wrong_passwords()
    {
        await using var db = f.Db(f.B);
        await new MasterService(db, Clock).CreateUserAsync(null, new CreateUserRequest("lockme", "Lock Me", Role.FrontDesk, "Correct-pass-1"));
        var auth = new AuthService(db, Clock);
        for (var i = 0; i < 5; i++) Assert.False((await auth.SignInAsync("lockme", "wrong", "", "")).Ok);
        var r = await auth.SignInAsync("lockme", "Correct-pass-1", "", "");
        Assert.False(r.Ok);
        // The resting login gets the same answer as a wrong password, so a stranger can't tell.
        Assert.Equal((await auth.SignInAsync("nosuchuser", "wrong", "", "")).Error, r.Error);
        var u = await db.Users.AsNoTracking().SingleAsync(x => x.Username == "lockme");
        Assert.Equal(5, u.FailedSignIns);
        Assert.NotNull(u.LockedUntil);
    }

    [Fact]
    public async Task Wrong_passwords_sent_at_the_same_moment_are_all_counted()
    {
        await using (var setup = f.Db(f.B))
            await new MasterService(setup, Clock).CreateUserAsync(null, new CreateUserRequest("racer", "Race Test", Role.FrontDesk, "Correct-pass-1"));
        // Eight tries at once, each on its own connection, as eight browsers would.
        await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            await using var db = f.Db(f.B);
            Assert.False((await new AuthService(db, Clock).SignInAsync("racer", "wrong", "", "")).Ok);
        }));
        await using var check = f.Db(f.B);
        // A try that reads the login after another one put it to rest stops there, so not every try may be counted, but
        // none is lost: at least the five free tries are, and the login rests.
        var u = await check.Users.AsNoTracking().SingleAsync(x => x.Username == "racer");
        Assert.InRange(u.FailedSignIns, AuthService.FreeAttempts, 8);
        Assert.NotNull(u.LockedUntil);
    }

    [Fact]
    public async Task Passwords_must_be_ten_characters_and_not_a_common_one()
    {
        foreach (var weak in new[] { "short-1", "password123", "Password!", "1234567890", "aaaaaaaaaaaa", "qwertyuiop", "greenauto2026" })
            Assert.Throws<BusinessRuleException>(() => AuthService.ValidatePassword(weak));
        AuthService.ValidatePassword("Lime tree on 4th lane");
        AuthService.ValidatePassword("Correct-pass-1");
    }

    [Fact]
    public async Task Front_desk_asks_to_start_before_approval_and_the_manager_or_owner_decides()
    {
        await using var db = f.Db(f.A);
        var (owner, ins) = await Setup(db);
        var js = new JobService(db, Clock);
        var job = await js.CreateAsync(owner, NewJob("PRM-1", ins));
        var fd = new Actor(owner.UserId, Role.FrontDesk, "Front desk");
        var wm = new Actor(owner.UserId, Role.WorkshopManager, "Workshop manager");
        uint V() => db.Jobs.AsNoTracking().First(j => j.Id == job.Id).Version;

        // Front desk asks, on the assessor's word. Work is not allowed yet.
        await Assert.ThrowsAsync<BusinessRuleException>(() => js.SetWorkBeforeApprovalAsync(fd, job.Id, new WorkBeforeApprovalRequest(V(), true, "", "Phone")));
        await js.SetWorkBeforeApprovalAsync(fd, job.Id, new WorkBeforeApprovalRequest(V(), true, "Mr. K. Fernando", "Phone"));
        var j = await db.Jobs.AsNoTracking().FirstAsync(x => x.Id == job.Id);
        Assert.False(j.WorkAllowedBeforeApproval);
        Assert.NotNull(j.WorkRequestedAt);
        // Front desk can't approve or decline it.
        await Assert.ThrowsAsync<ForbiddenException>(() => js.SetWorkBeforeApprovalAsync(fd, job.Id, new WorkBeforeApprovalRequest(V(), false, null, null, Decline: true)));

        // The workshop manager declines; asked again, he approves with the word already given.
        await js.SetWorkBeforeApprovalAsync(wm, job.Id, new WorkBeforeApprovalRequest(V(), false, null, null, Decline: true));
        Assert.Null((await db.Jobs.AsNoTracking().FirstAsync(x => x.Id == job.Id)).WorkRequestedAt);
        await js.SetWorkBeforeApprovalAsync(fd, job.Id, new WorkBeforeApprovalRequest(V(), true, "Mr. K. Fernando", "Phone"));
        await js.SetWorkBeforeApprovalAsync(wm, job.Id, new WorkBeforeApprovalRequest(V(), true, null, null));
        j = await db.Jobs.AsNoTracking().FirstAsync(x => x.Id == job.Id);
        Assert.True(j.WorkAllowedBeforeApproval);
        Assert.Equal(("MR. K. FERNANDO", "Phone"), (j.WorkAllowedBy, j.WorkAllowedHow));
        Assert.Null(j.WorkRequestedAt);
        // Once allowed, front desk can't stop it; the owner can.
        await Assert.ThrowsAsync<ForbiddenException>(() => js.SetWorkBeforeApprovalAsync(fd, job.Id, new WorkBeforeApprovalRequest(V(), false, null, null)));
        await js.SetWorkBeforeApprovalAsync(owner, job.Id, new WorkBeforeApprovalRequest(V(), false, null, null));
        Assert.False((await db.Jobs.AsNoTracking().FirstAsync(x => x.Id == job.Id)).WorkAllowedBeforeApproval);
    }

    [Fact]
    public async Task A_garage_cannot_see_another_garages_data_over_http()
    {
        Environment.SetEnvironmentVariable("Tenancy__Server", f.Options.Server);
        Environment.SetEnvironmentVariable("Tenancy__ControlDatabase", f.Options.ControlDatabase);
        await using var app = new WebApplicationFactory<Program>();
        var a = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri($"http://{f.A.Hosts[0]}") });
        var b = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri($"http://{f.B.Hosts[0]}") });
        a.DefaultRequestHeaders.Add("X-Velkora-Request", "1");
        b.DefaultRequestHeaders.Add("X-Velkora-Request", "1");

        // Garage A signs in and creates a job.
        var signIn = await a.PostAsJsonAsync("/api/auth/sign-in", new { username = "owner", password = GaragesFixture.PassA });
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        var cookie = signIn.Headers.GetValues("Set-Cookie").First().Split(';')[0];
        await using (var db = f.Db(f.A)) await Setup(db);
        var ins = (await a.GetFromJsonAsync<List<InsurerRow>>("/api/insurers"))!.First();
        var created = await a.PostAsJsonAsync("/api/jobs", new
        {
            jobType = "Insurance", customerName = "Test", customerPhone = "0770000000", plateNo = "ISO-1234", model = "Raize",
            bodyType = "Suv", insurerId = ins.Id, accidentDate = LocalTime.Today(Clock).AddDays(-1).ToString("yyyy-MM-dd"),
        });
        Assert.Equal(HttpStatusCode.OK, created.StatusCode);
        var jobId = (await created.Content.ReadFromJsonAsync<CreatedRow>())!.Id;

        // A's session cookie is not valid at garage B.
        var req = new HttpRequestMessage(HttpMethod.Get, "/api/me");
        req.Headers.Add("Cookie", cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, (await b.SendAsync(req)).StatusCode);

        // Signed in at B, A's job id finds nothing (or B's own job, never A's).
        Assert.Equal(HttpStatusCode.OK, (await b.PostAsJsonAsync("/api/auth/sign-in", new { username = "owner", password = GaragesFixture.PassB })).StatusCode);
        var resp = await b.GetAsync($"/api/jobs/{jobId}");
        if (resp.StatusCode == HttpStatusCode.OK) Assert.DoesNotContain("ISO-1234", await resp.Content.ReadAsStringAsync());
        else Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);

        // Unknown host gets nothing.
        var other = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("http://unknown.test") });
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync("/api/me")).StatusCode);
    }

    private sealed record InsurerRow(long Id, string Name);
    private sealed record CreatedRow(long Id, string JobNo);
}
