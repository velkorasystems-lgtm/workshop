using Microsoft.AspNetCore.Hosting;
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

/// <summary>The changes made after the 1.7.1 audit: support login, rate approval, customer versions, private letterheads.</summary>
public class AuditFixesTests(GaragesFixture f) : IClassFixture<GaragesFixture>
{
    private static readonly IClock Clock = new SystemClock();

    private static async Task<Actor> Owner(WorkshopDb db) => Permissions.ActorFor(await db.Users.FirstAsync(x => x.Role == Role.Owner));

    [Fact]
    public async Task The_support_login_is_made_from_the_server_marked_for_the_garage_and_reset_by_running_it_again()
    {
        var p = new TenantProvisioner(f.Options, Clock);
        var (_, user, first) = await p.SupportLoginAsync(f.A.Slug);
        Assert.Equal(MasterService.SupportUsername, user);
        Assert.True(first.Length >= 16);

        await using var db = f.Db(f.A);
        var auth = new AuthService(db, Clock);
        Assert.True((await auth.SignInAsync(user, first, "", "")).Ok);
        var row = await db.Users.AsNoTracking().SingleAsync(u => u.Username == user);
        Assert.True(row.IsSupport);
        Assert.Equal(Role.Admin, row.Role);

        // The owner sees it, marked, and can switch it off.
        var owner = await Owner(db);
        var ms = new MasterService(db, Clock);
        Assert.True((await ms.UsersAsync(owner)).Single(u => u.Username == user).IsSupport);
        await ms.SetUserActiveAsync(owner, row.Id, false);
        Assert.False((await auth.SignInAsync(user, first, "", "")).Ok);

        // With the owner's agreement it is switched back on with a new password; the old password stops working.
        db.ChangeTracker.Clear();
        var (_, _, second) = await p.SupportLoginAsync(f.A.Slug, reactivate: true);
        Assert.NotEqual(first, second);
        await using var db2 = f.Db(f.A);
        var auth2 = new AuthService(db2, Clock);
        Assert.False((await auth2.SignInAsync(user, first, "", "")).Ok);
        Assert.True((await auth2.SignInAsync(user, second, "", "")).Ok);
        Assert.Single(await db2.Users.Where(u => u.IsSupport).ToListAsync());
        Assert.Equal(1, await db2.Audit.CountAsync(a => a.Action == "support_login_reset" && a.EntityId == row.Id.ToString()));
        Assert.Equal(1, await db2.Audit.CountAsync(a => a.Action == "support_login_reactivated" && a.EntityId == row.Id.ToString()));
        // While it is on, running it again just gives a new password.
        var (_, _, third) = await p.SupportLoginAsync(f.A.Slug);
        Assert.NotEqual(second, third);
    }

    [Fact]
    public async Task A_store_keepers_new_rate_waits_for_the_owner_and_revalues_the_stock_when_approved()
    {
        await using var db = f.Db(f.B);
        var owner = await Owner(db);
        var st = new StoresService(db, Clock);
        var item = await st.SaveItemAsync(owner, null, new StockItemInput("AF Masking tape", StockCategory.Consumables, "rolls", 0, true, 10, 200, SellingPrice: 300m));
        var keeper = new Actor(owner.UserId, Role.StoreKeeper, "sk");

        Assert.False(await st.RateChangeAsync(keeper, item.Id, 250m, "Shop price went up"));
        db.ChangeTracker.Clear();
        Assert.Equal(200m, (await db.StockItems.AsNoTracking().SingleAsync(i => i.Id == item.Id)).AvgCost);
        var change = Assert.Single((await st.ItemChangesAsync(owner)).Where(c => c.ItemId == item.Id));
        Assert.Equal((250m, 200m), (change.NewCost, change.WasCost));

        // A store keeper can't approve it himself.
        await Assert.ThrowsAsync<ForbiddenException>(() => st.DecideChangeAsync(keeper, change.Id, true, ""));
        await st.DecideChangeAsync(owner, change.Id, true, "");
        db.ChangeTracker.Clear();
        Assert.Equal(250m, (await db.StockItems.AsNoTracking().SingleAsync(i => i.Id == item.Id)).AvgCost);
        var moved = await db.StockMovements.AsNoTracking().SingleAsync(m => m.ItemId == item.Id && m.Type == MovementType.RateChange);
        Assert.Equal(500m, moved.Value);

        // A second request turned down leaves the rate as it is.
        Assert.False(await st.RateChangeAsync(keeper, item.Id, 400m, "Typo"));
        var again = Assert.Single((await st.ItemChangesAsync(owner)).Where(c => c.ItemId == item.Id));
        await st.DecideChangeAsync(owner, again.Id, false, "Not right");
        db.ChangeTracker.Clear();
        Assert.Equal(250m, (await db.StockItems.AsNoTracking().SingleAsync(i => i.Id == item.Id)).AvgCost);
        Assert.True(await st.RateChangeAsync(owner, item.Id, 260m, "Owner sets it"));
    }

    [Fact]
    public async Task Two_people_editing_one_customer_the_later_save_from_an_old_copy_is_refused()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var c = new Customer { Name = "AF VERSION TEST", Phone = "0771112223", CreatedAt = Clock.Now };
        db.Customers.Add(c);
        await db.SaveChangesAsync();
        var cs = new CustomerService(db, Clock);
        var shown = (await cs.GetAsync(owner, c.Id)).Version;

        db.ChangeTracker.Clear();
        await cs.UpdateAsync(owner, c.Id, new CustomerInput("AF Version Test", "0771112224", "", shown));
        db.ChangeTracker.Clear();
        await Assert.ThrowsAsync<ConflictException>(() => cs.UpdateAsync(owner, c.Id, new CustomerInput("AF Version Test", "0779999999", "", shown)));
        db.ChangeTracker.Clear();
        Assert.Equal("0771112224", (await db.Customers.AsNoTracking().SingleAsync(x => x.Id == c.Id)).Phone);
    }

    [Fact]
    public async Task Only_the_main_logo_is_public_and_the_cookie_is_secure_outside_development()
    {
        await using (var db = f.Db(f.A))
        {
            var owner = await Owner(db);
            var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
            var wo = new WorkOrderService(db, Clock);
            await wo.SaveLogoAsync(owner, png, default, WorkOrderService.LogoSlot);
            await wo.SaveLogoAsync(owner, png, default, WorkOrderService.LetterheadTop);
        }
        Environment.SetEnvironmentVariable("Tenancy__Server", f.Options.Server);
        Environment.SetEnvironmentVariable("Tenancy__ControlDatabase", f.Options.ControlDatabase);
        await using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b.UseEnvironment("Production"));
        var web = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri($"http://{f.A.Hosts[0]}") });
        web.DefaultRequestHeaders.Add("X-Velkora-Request", "1");
        Assert.Equal(HttpStatusCode.OK, (await web.GetAsync("/api/garage/logo")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await web.GetAsync("/api/garage/logo?slot=2")).StatusCode);

        var signIn = await web.PostAsJsonAsync("/api/auth/sign-in", new { username = "owner", password = GaragesFixture.PassA });
        Assert.Equal(HttpStatusCode.OK, signIn.StatusCode);
        Assert.Contains("secure", string.Join(";", signIn.Headers.GetValues("Set-Cookie")), StringComparison.OrdinalIgnoreCase);

        // A forwarded host from a browser can't choose another garage.
        var spoof = new HttpRequestMessage(HttpMethod.Get, "/api/garage");
        spoof.Headers.Add("X-Forwarded-Host", f.B.Hosts[0]);
        var garage = await (await web.SendAsync(spoof)).Content.ReadFromJsonAsync<Dictionary<string, object>>();
        Assert.Equal("Garage A", garage!["name"].ToString());
    }

    [Fact]
    public async Task A_garage_set_up_with_two_logins_works_through_the_limited_one_which_owns_nothing()
    {
        var run = Guid.NewGuid().ToString("N")[..8];
        var role = $"vwt_rt_{run}";
        await using (var admin = new NpgsqlConnection(f.Options.For("postgres")))
        {
            await admin.OpenAsync();
            await using var create = new NpgsqlCommand($"CREATE ROLE {role} LOGIN PASSWORD 'Limited-pass-{run}' NOSUPERUSER NOCREATEDB NOCREATEROLE", admin);
            await create.ExecuteNonQueryAsync();
        }
        var runtime = new NpgsqlConnectionStringBuilder(GaragesFixture.Server) { Username = role, Password = $"Limited-pass-{run}" }.ConnectionString;
        var o = new TenantOptions { AdminServer = GaragesFixture.Server, Server = runtime, ControlDatabase = $"vwt_ctl2_{run}" };
        o.Normalize();
        Assert.True(o.SeparateRuntimeLogin);
        var p = new TenantProvisioner(o, Clock);
        Tenant? t = null;
        try
        {
            t = await p.CreateAsync(new NewTenant($"tr{run}", "Two Logins", [$"r{run}.test"], "owner", "Owner R", "Two-logins-pass-1"));
            await p.MigrateAllAsync();

            // Every day work through the limited login: sign in, open a job, bill it.
            await using (var db = new WorkshopDb(WorkshopDbFactory.Options(o.For(t.DatabaseName))))
            {
                Assert.True((await new AuthService(db, Clock).SignInAsync("owner", "Two-logins-pass-1", "", "")).Ok);
                var owner = await Owner(db);
                var job = await new JobService(db, Clock).CreateAsync(owner, new CreateJobRequest(JobType.Personal, null, "Two Logins", "0771234500", "", "WP",
                    $"TL-{run[..4]}", "Toyota", "Axio", BodyType.Sedan, null, "", "", LocalTime.Today(Clock), null, null, ""));
                Assert.NotEmpty(job.JobNo);
                Assert.True(await db.Audit.AnyAsync());
            }
            await using (var ctl = ControlDbFactory.Create(o)) Assert.Single(await ctl.Tenants.ToListAsync());

            // What the limited login may do, from the catalog: no tables of its own, nothing created, history guards untouchable,
            // the control database read only and the list of upgrades read only.
            await using var conn = new NpgsqlConnection(o.For(t.DatabaseName));
            await conn.OpenAsync();
            async Task<object?> One(string sql) { await using var c = new NpgsqlCommand(sql, conn); return await c.ExecuteScalarAsync(); }
            Assert.Equal(0L, await One($"SELECT count(*) FROM pg_tables WHERE schemaname = 'public' AND tableowner = '{role}'"));
            Assert.Equal(false, await One($"SELECT has_schema_privilege('{role}', 'public', 'CREATE')"));
            Assert.Equal(false, await One($"SELECT has_table_privilege('{role}', 'public.audit_log', 'TRUNCATE') OR has_table_privilege('{role}', 'public.audit_log', 'TRIGGER')"));
            Assert.Equal(false, await One($"SELECT has_table_privilege('{role}', 'public.\"__EFMigrationsHistory\"', 'INSERT')"));
            Assert.Equal(true, await One($"SELECT has_table_privilege('{role}', 'public.jobs', 'SELECT,INSERT,UPDATE,DELETE')"));
            await using var cconn = new NpgsqlConnection(o.For(o.ControlDatabase));
            await cconn.OpenAsync();
            await using (var c = new NpgsqlCommand($"SELECT has_table_privilege('{role}', 'public.tenants', 'SELECT'), has_table_privilege('{role}', 'public.tenants', 'INSERT')", cconn))
            await using (var r = await c.ExecuteReaderAsync())
            {
                Assert.True(await r.ReadAsync());
                Assert.True(r.GetBoolean(0));
                Assert.False(r.GetBoolean(1));
            }
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var admin = new NpgsqlConnection(f.Options.For("postgres"));
            await admin.OpenAsync();
            foreach (var sql in new[] { t is null ? "" : $"DROP DATABASE IF EXISTS \"{t.DatabaseName}\" WITH (FORCE)",
                         $"DROP DATABASE IF EXISTS \"{o.ControlDatabase}\" WITH (FORCE)", $"DROP ROLE IF EXISTS {role}" })
            {
                if (sql.Length == 0) continue;
                await using var cmd = new NpgsqlCommand(sql, admin);
                await cmd.ExecuteNonQueryAsync();
            }
        }
    }

    [Fact]
    public async Task Starting_with_a_limited_login_that_does_not_exist_gives_a_plain_message()
    {
        var o = new TenantOptions
        {
            AdminServer = GaragesFixture.Server, ControlDatabase = f.Options.ControlDatabase,
            Server = new NpgsqlConnectionStringBuilder(GaragesFixture.Server) { Username = "no_such_login_here", Password = "x" }.ConnectionString,
        };
        o.Normalize();
        var e = await Assert.ThrowsAsync<TenancySetupException>(() => new TenantProvisioner(o, Clock).MigrateAllAsync());
        Assert.Contains("CREATE ROLE", e.Message);
    }

    [Fact]
    public async Task A_rate_waiting_and_a_details_change_waiting_can_both_be_there_and_the_owners_own_rate_settles_the_waiting_one()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var st = new StoresService(db, Clock);
        var item = await st.SaveItemAsync(owner, null, new StockItemInput("AF Body filler", StockCategory.Consumables, "tins", 0, true, 4, 1000, SellingPrice: 1500m));
        var keeper = new Actor(owner.UserId, Role.StoreKeeper, "sk");
        Assert.False(await st.RateChangeAsync(keeper, item.Id, 1200m, "Shop price up"));
        db.ChangeTracker.Clear();
        var edit = await st.SaveItemAsync(keeper, item.Id, new StockItemInput("AF Body filler", StockCategory.Consumables, "tins", 2, true, null, null, SellingPrice: 1600m));
        Assert.False(edit.Applied);
        Assert.Equal(2, (await st.ItemChangesAsync(owner)).Count(c => c.ItemId == item.Id));

        // The owner sets a rate himself: the store keeper's waiting rate is settled, the details change still waits.
        db.ChangeTracker.Clear();
        Assert.True(await st.RateChangeAsync(owner, item.Id, 1300m, "Checked the bill"));
        var left = Assert.Single((await st.ItemChangesAsync(owner)).Where(c => c.ItemId == item.Id));
        Assert.Null(left.NewCost);
        db.ChangeTracker.Clear();
        Assert.Equal(1300m, (await db.StockItems.AsNoTracking().SingleAsync(i => i.Id == item.Id)).AvgCost);
    }

    [Fact]
    public async Task The_support_login_is_not_switched_back_on_or_made_again_without_reactivate()
    {
        var p = new TenantProvisioner(f.Options, Clock);
        var (_, user, _) = await p.SupportLoginAsync(f.B.Slug);
        await using var db = f.Db(f.B);
        var owner = await Owner(db);
        var ms = new MasterService(db, Clock);
        var row = await db.Users.AsNoTracking().SingleAsync(u => u.Username == user);
        await ms.SetUserActiveAsync(owner, row.Id, false);
        var off = await Assert.ThrowsAsync<BusinessRuleException>(() => p.SupportLoginAsync(f.B.Slug));
        Assert.Contains("switched the support login off", off.Message);

        db.ChangeTracker.Clear();
        await ms.DeleteUserAsync(owner, row.Id);
        var gone = await Assert.ThrowsAsync<BusinessRuleException>(() => p.SupportLoginAsync(f.B.Slug));
        Assert.Contains("deleted the support login", gone.Message);

        var (_, _, pass) = await p.SupportLoginAsync(f.B.Slug, reactivate: true);
        await using var db2 = f.Db(f.B);
        Assert.True((await new AuthService(db2, Clock).SignInAsync(user, pass, "", "")).Ok);
        Assert.True(await db2.Audit.AnyAsync(a => a.Action == "support_login_reactivated"));
        Assert.DoesNotContain(await new MasterService(db2, Clock).PeopleAsync(await Owner(db2)), x => x.Name == "VELKORA SUPPORT");
    }
}
