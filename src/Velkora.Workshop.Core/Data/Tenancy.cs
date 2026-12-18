using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Npgsql;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Services;

namespace Velkora.Workshop.Core.Data;

public sealed class TenantOptions
{
    /// <summary>Server connection without a database name, for example Host=db;Username=velkora_app;Password=...</summary>
    public string Server { get; set; } = "";

    /// <summary>
    /// The login that owns the databases: it creates them, upgrades them and gives the everyday login its rights. When
    /// set, Server should be a limited login that can read and write rows but can't change tables, drop them or switch
    /// off the guards on the history tables. When empty, Server does both jobs (one login, as on the Render trial).
    /// </summary>
    public string AdminServer { get; set; } = "";

    /// <summary>True when the everyday login is a separate, limited one.</summary>
    public bool SeparateRuntimeLogin => AdminServer.Length > 0 && RuntimeUser != new NpgsqlConnectionStringBuilder(AdminServer).Username;

    public string RuntimeUser => new NpgsqlConnectionStringBuilder(Server).Username ?? "";
    public string ControlDatabase { get; set; } = "velkora_control";

    /// <summary>The database the app connects to when it creates a new one. A URL style Server sets it to the URL's database.</summary>
    public string AdminDatabase { get; set; } = "postgres";

    /// <summary>
    /// Hosting services such as Render give the database as a URL (postgresql://user:password@host:port/database).
    /// Turns that into the key=value form Npgsql reads, and keeps the URL's database as the admin database,
    /// since a managed server may not let the app use the "postgres" database. A key=value Server is left as it is.
    /// </summary>
    public void Normalize()
    {
        Server = NormalizeOne(Server, setAdminDb: AdminServer is not { Length: > 0 });
        if (AdminServer is { Length: > 0 }) AdminServer = NormalizeOne(AdminServer, setAdminDb: true);
        else AdminServer = "";
    }

    private string NormalizeOne(string? value, bool setAdminDb)
    {
        var s = (value ?? "").Trim();
        if (!s.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase) && !s.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase))
            return s;
        var uri = new Uri(s);
        var b = new NpgsqlConnectionStringBuilder { Host = uri.Host, Port = uri.IsDefaultPort || uri.Port <= 0 ? 5432 : uri.Port };
        var user = uri.UserInfo.Split(':', 2);
        b.Username = Uri.UnescapeDataString(user[0]);
        if (user.Length > 1) b.Password = Uri.UnescapeDataString(user[1]);
        foreach (var part in uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            if (kv.Length == 2 && kv[0].Equals("sslmode", StringComparison.OrdinalIgnoreCase)
                && Enum.TryParse<SslMode>(kv[1].Replace("-", ""), true, out var mode)) b.SslMode = mode;
        }
        var db = Uri.UnescapeDataString(uri.AbsolutePath.Trim('/'));
        if (db.Length > 0 && setAdminDb) AdminDatabase = db;
        return b.ConnectionString;
    }

    /// <summary>
    /// Connections each garage may hold at once. Several garages share one Postgres server, whose limit (max_connections,
    /// 100 by default) must stay above the garages times this number, plus a few for backups and admin. When all are busy a
    /// request waits for one to come free instead of failing. Set "Maximum Pool Size" in Server to change it.
    /// </summary>
    public const int DefaultPoolSize = 20;

    public string For(string database) => Build(Server, database, DefaultPoolSize);

    /// <summary>The owning login's connection, for creating and upgrading databases. A small pool: it is used rarely.</summary>
    public string AdminFor(string database) => Build(AdminServer.Length > 0 ? AdminServer : Server, database, 4);

    private static string Build(string server, string database, int pool)
    {
        var b = new NpgsqlConnectionStringBuilder(server) { Database = database };
        if (!server.Contains("Maximum Pool Size", StringComparison.OrdinalIgnoreCase) && !server.Contains("MaxPoolSize", StringComparison.OrdinalIgnoreCase))
            b.MaxPoolSize = pool;
        return b.ConnectionString;
    }
}

/// <summary>Finds the garage for a request from its host name. Cached for a minute.</summary>
public sealed class TenantDirectory(TenantOptions options)
{
    private ConcurrentDictionary<string, Tenant> _byHost = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset _loadedAt = DateTimeOffset.MinValue;
    private readonly SemaphoreSlim _lock = new(1, 1);

    public async Task<Tenant?> FindAsync(string host, CancellationToken ct = default)
    {
        if (DateTimeOffset.UtcNow - _loadedAt > TimeSpan.FromMinutes(1)) await ReloadAsync(ct);
        return _byHost.TryGetValue(host, out var t) && t.IsActive ? t : null;
    }

    public async Task ReloadAsync(CancellationToken ct = default)
    {
        await _lock.WaitAsync(ct);
        try
        {
            await using var db = ControlDbFactory.Create(options);
            var tenants = await db.Tenants.AsNoTracking().ToListAsync(ct);
            var map = new ConcurrentDictionary<string, Tenant>(StringComparer.OrdinalIgnoreCase);
            foreach (var t in tenants) foreach (var h in t.Hosts) map[h] = t;
            _byHost = map;
            _loadedAt = DateTimeOffset.UtcNow;
        }
        finally { _lock.Release(); }
    }
}

public static class ControlDbFactory
{
    public static ControlDb Create(TenantOptions o) =>
        new(new DbContextOptionsBuilder<ControlDb>().UseNpgsql(o.For(o.ControlDatabase)).Options);

    public static ControlDb CreateAdmin(TenantOptions o) =>
        new(new DbContextOptionsBuilder<ControlDb>().UseNpgsql(o.AdminFor(o.ControlDatabase)).Options);
}

public static class WorkshopDbFactory
{
    public static DbContextOptions<WorkshopDb> Options(string connectionString) =>
        new DbContextOptionsBuilder<WorkshopDb>().UseNpgsql(connectionString).Options;
}

/// <summary>A setup problem with a plain explanation, printed at start up instead of a stack trace.</summary>
public sealed class TenancySetupException(string message) : Exception(message);

public sealed record NewTenant(string Slug, string Name, IReadOnlyList<string> Hosts, string OwnerUsername, string OwnerName, string OwnerPassword);

/// <summary>Creates and upgrades garage databases.</summary>
public sealed class TenantProvisioner(TenantOptions options, IClock clock)
{
    private static readonly Regex SlugRx = new("^[a-z][a-z0-9]{1,30}$");

    public async Task EnsureControlAsync(CancellationToken ct = default)
    {
        await CreateDatabaseIfMissingAsync(options.ControlDatabase, ct);
        await using var db = ControlDbFactory.CreateAdmin(options);
        await db.Database.MigrateAsync(ct);
        await GrantRuntimeAsync(options.ControlDatabase, ct);
    }

    /// <summary>
    /// Gives the everyday login what it needs in one database, and nothing more: connect, and read and write rows.
    /// It can't change or drop tables, or switch off the guards on the history tables. Run after every upgrade, so new
    /// tables are covered. Does nothing when there is only one login.
    /// </summary>
    public async Task GrantRuntimeAsync(string database, CancellationToken ct = default)
    {
        if (!options.SeparateRuntimeLogin) return;
        if (!Regex.IsMatch(database, "^[a-z_][a-z0-9_]{1,62}$")) throw new ArgumentException("Bad database name.");
        var name = options.RuntimeUser;
        var role = "\"" + name.Replace("\"", "\"\"") + "\"";
        await using var conn = new NpgsqlConnection(options.AdminFor(database));
        await conn.OpenAsync(ct);
        await using (var check = new NpgsqlCommand("SELECT 1 FROM pg_roles WHERE rolname = @n", conn))
        {
            check.Parameters.AddWithValue("n", name);
            if (await check.ExecuteScalarAsync(ct) is null)
                throw new TenancySetupException($"""
                    The database login "{name}" in Tenancy:Server does not exist yet. Make it once as the owning login, then start again:
                      CREATE ROLE {role} LOGIN PASSWORD '...' NOSUPERUSER NOCREATEDB NOCREATEROLE;
                    On the own server: see "Two database logins" in docs/DEPLOYMENT.md.
                    """);
        }
        // The control database only says which garage is which: the app reads it and never writes to it.
        var rows = database == options.ControlDatabase ? "SELECT" : "SELECT, INSERT, UPDATE, DELETE";
        // Names can't be parameters; the database name is checked above and the role name is quoted.
        foreach (var sql in new[]
        {
            $"GRANT CONNECT ON DATABASE \"{database}\" TO {role}",
            $"GRANT USAGE ON SCHEMA public TO {role}",
            $"REVOKE ALL ON ALL TABLES IN SCHEMA public FROM {role}",
            $"GRANT {rows} ON ALL TABLES IN SCHEMA public TO {role}",
            $"GRANT USAGE, SELECT, UPDATE ON ALL SEQUENCES IN SCHEMA public TO {role}",
            // The list of upgrades applied is the owning login's business; the app may only read it.
            $"REVOKE INSERT, UPDATE, DELETE ON TABLE \"__EFMigrationsHistory\" FROM {role}",
            "REVOKE CREATE ON SCHEMA public FROM PUBLIC",
        })
        {
            await using var cmd = new NpgsqlCommand(sql, conn);
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    public sealed record TenantSummary(string Slug, string Name, IReadOnlyList<string> Hosts, bool IsActive, string Owner);

    /// <summary>Every garage with its addresses and the owner's login, for the tenant-list command.</summary>
    public async Task<IReadOnlyList<TenantSummary>> ListAsync(CancellationToken ct = default)
    {
        await using var control = ControlDbFactory.CreateAdmin(options);
        var list = new List<TenantSummary>();
        foreach (var t in await control.Tenants.AsNoTracking().OrderBy(t => t.Slug).ToListAsync(ct))
        {
            string owner;
            try
            {
                await using var db = new WorkshopDb(WorkshopDbFactory.Options(options.AdminFor(t.DatabaseName)));
                owner = await db.Users.AsNoTracking().Where(u => u.Role == Role.Owner).OrderBy(u => u.Id)
                    .Select(u => u.Username + " (" + u.DisplayName + ")").FirstOrDefaultAsync(ct) ?? "none";
            }
            catch (Npgsql.PostgresException) { owner = "database not reachable"; }
            list.Add(new TenantSummary(t.Slug, t.Name, t.Hosts, t.IsActive, owner));
        }
        return list;
    }

    public async Task<Tenant> CreateAsync(NewTenant n, CancellationToken ct = default)
    {
        if (!SlugRx.IsMatch(n.Slug)) throw new BusinessRuleException("slug", "Slug must be 2 to 31 lower case letters or digits, starting with a letter.");
        if (n.Hosts.Count == 0) throw new BusinessRuleException("hosts", "Give at least one host name.");
        await EnsureControlAsync(ct);
        await using var control = ControlDbFactory.CreateAdmin(options);
        if (await control.Tenants.AnyAsync(t => t.Slug == n.Slug, ct)) throw new BusinessRuleException("slug", "A garage with this slug already exists.");

        var dbName = $"vw_{n.Slug}";
        await CreateDatabaseIfMissingAsync(dbName, ct);
        await using (var db = new WorkshopDb(WorkshopDbFactory.Options(options.AdminFor(dbName))))
        {
            await db.Database.MigrateAsync(ct);
            var masters = new MasterService(db, clock);
            await masters.SaveProfileAsync(null, new ProfileInput(n.Name, "", "", "", "", 50m), ct);
            await masters.CreateUserAsync(null, new CreateUserRequest(n.OwnerUsername, n.OwnerName, Role.Owner, n.OwnerPassword), ct);
        }
        await GrantRuntimeAsync(dbName, ct);
        var tenant = new Tenant
        {
            Slug = n.Slug, Name = Text.Required(n.Name, "name", "Garage name", 120),
            Hosts = n.Hosts.Select(h => h.Trim().ToLowerInvariant()).ToList(), DatabaseName = dbName, CreatedAt = clock.Now,
        };
        control.Tenants.Add(tenant);
        await control.SaveChangesAsync(ct);
        return tenant;
    }

    /// <summary>Makes or resets the supplier's support login in one garage. Returns the username and the new password.</summary>
    public async Task<(string Garage, string Username, string Password)> SupportLoginAsync(string slug, bool reactivate = false, CancellationToken ct = default)
    {
        await EnsureControlAsync(ct);
        await using var control = ControlDbFactory.CreateAdmin(options);
        var t = await control.Tenants.AsNoTracking().FirstOrDefaultAsync(x => x.Slug == slug, ct) ?? throw new BusinessRuleException("slug", $"No garage with slug {slug}.");
        await using var db = new WorkshopDb(WorkshopDbFactory.Options(options.AdminFor(t.DatabaseName)));
        var pass = await new MasterService(db, clock).SupportLoginAsync(reactivate, ct);
        return (t.Name, MasterService.SupportUsername, pass);
    }

    /// <summary>Replaces the host names a garage answers on, for example when it moves to its own domain.</summary>
    public async Task<Tenant> SetHostsAsync(string slug, IReadOnlyList<string> hosts, CancellationToken ct = default)
    {
        var clean = hosts.Select(h => h.Trim().ToLowerInvariant()).Where(h => h.Length > 0).Distinct().ToList();
        if (clean.Count == 0) throw new BusinessRuleException("hosts", "Give at least one host name.");
        await EnsureControlAsync(ct);
        await using var control = ControlDbFactory.CreateAdmin(options);
        var t = await control.Tenants.FirstOrDefaultAsync(x => x.Slug == slug, ct) ?? throw new BusinessRuleException("slug", $"No garage with slug {slug}.");
        var others = await control.Tenants.AsNoTracking().Where(x => x.Slug != slug).ToListAsync(ct);
        if (others.FirstOrDefault(o => o.Hosts.Any(clean.Contains)) is { } taken)
            throw new BusinessRuleException("hosts", $"A host name is already used by {taken.Name}.");
        t.Hosts = clean;
        await control.SaveChangesAsync(ct);
        return t;
    }

    /// <summary>Applies pending migrations to every garage database. Run at start up before taking requests.</summary>
    public async Task MigrateAllAsync(CancellationToken ct = default)
    {
        await EnsureControlAsync(ct);
        await using var control = ControlDbFactory.CreateAdmin(options);
        foreach (var t in await control.Tenants.AsNoTracking().ToListAsync(ct))
        {
            await using var db = new WorkshopDb(WorkshopDbFactory.Options(options.AdminFor(t.DatabaseName)));
            await db.Database.MigrateAsync(ct);
            await GrantRuntimeAsync(t.DatabaseName, ct);
        }
    }

    private async Task CreateDatabaseIfMissingAsync(string name, CancellationToken ct)
    {
        if (!Regex.IsMatch(name, "^[a-z_][a-z0-9_]{1,62}$")) throw new ArgumentException("Bad database name.");
        await using var conn = new NpgsqlConnection(options.AdminFor(options.AdminDatabase));
        await conn.OpenAsync(ct);
        await using var check = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = @n", conn);
        check.Parameters.AddWithValue("n", name);
        if (await check.ExecuteScalarAsync(ct) is not null) return;
        // The name is checked against a strict pattern above; CREATE DATABASE can't take a parameter.
        await using var create = new NpgsqlCommand($"CREATE DATABASE \"{name}\"", conn);
        await create.ExecuteNonQueryAsync(ct);
    }
}

// Used by "dotnet ef migrations add" only.
public sealed class WorkshopDbDesignFactory : IDesignTimeDbContextFactory<WorkshopDb>
{
    public WorkshopDb CreateDbContext(string[] args) =>
        new(WorkshopDbFactory.Options(Environment.GetEnvironmentVariable("VW_DESIGN_DB") ?? "Host=localhost;Database=vw_design;Username=postgres"));
}

public sealed class ControlDbDesignFactory : IDesignTimeDbContextFactory<ControlDb>
{
    public ControlDb CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<ControlDb>().UseNpgsql(Environment.GetEnvironmentVariable("VW_DESIGN_DB") ?? "Host=localhost;Database=velkora_control;Username=postgres").Options);
}
