using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Velkora.Workshop.Api;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Services;

var builder = WebApplication.CreateBuilder(args);

var tenantOptions = new TenantOptions();
builder.Configuration.GetSection("Tenancy").Bind(tenantOptions);
tenantOptions.Normalize();
if (!tenantOptions.SeparateRuntimeLogin && !builder.Environment.IsDevelopment())
    Console.WriteLine("Note: the app and the database upgrades use one PostgreSQL login. Set Tenancy:AdminServer to the owning login and Tenancy:Server to a limited one (docs/DEPLOYMENT.md).");
if (string.IsNullOrWhiteSpace(tenantOptions.Server))
{
    Console.Error.WriteLine($"""
        The PostgreSQL connection is not set (environment: {builder.Environment.EnvironmentName}).
        On a development PC run this once in src/Velkora.Workshop.Api:
          dotnet user-secrets set "Tenancy:Server" "Host=localhost;Port=5432;Username=postgres;Password=YOUR_PASSWORD"
        User secrets are only read in the Development environment. "dotnet run" sets it from
        Properties/launchSettings.json; otherwise set ASPNETCORE_ENVIRONMENT=Development first.
        On a server, set the Tenancy__Server environment variable instead.
        """);
    return 1;
}

builder.Services.AddSingleton(tenantOptions);
builder.Services.AddSingleton<TenantDirectory>();
builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddSingleton<TenantProvisioner>();
builder.Services.AddScoped<TenantContext>();
builder.Services.AddScoped(sp =>
{
    var tenant = sp.GetRequiredService<TenantContext>().Required;
    return new WorkshopDb(WorkshopDbFactory.Options(tenantOptions.For(tenant.DatabaseName)));
});
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<JobService>();
builder.Services.AddScoped<JobQueries>();
builder.Services.AddScoped<EstimateService>();
builder.Services.AddScoped<SuggestService>();
builder.Services.AddScoped<MasterService>();
builder.Services.AddScoped<WorkOrderService>();
builder.Services.AddScoped<WorkshopService>();
builder.Services.AddScoped<PurchasingService>();
builder.Services.AddScoped<StoresService>();
builder.Services.AddScoped<PaintService>();
builder.Services.AddScoped<CostingService>();
builder.Services.AddScoped<SalvageService>();
builder.Services.AddScoped<SalvageReportService>();
builder.Services.AddScoped<OutstandingService>();
builder.Services.AddScoped<RepaintService>();
builder.Services.AddScoped<MoneyService>();
builder.Services.AddScoped<BankService>();
builder.Services.AddScoped<ReportsService>();
builder.Services.AddScoped<FinanceService>();
builder.Services.AddScoped<JobFinanceService>();
builder.Services.AddScoped<JobDetailsExport>();
builder.Services.AddScoped<CustomerService>();
var filesRoot = builder.Configuration["Files:Root"] is { Length: > 0 } fr ? fr : Path.Combine(builder.Environment.ContentRootPath, "data", "files");
builder.Services.AddScoped<Velkora.Workshop.Core.Storage.IFileStore>(sp =>
    new Velkora.Workshop.Core.Storage.LocalFileStore(filesRoot, sp.GetRequiredService<TenantContext>().Required.Slug));
builder.Services.AddScoped<DocumentService>();
builder.Services.AddScoped<BackupService>();

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    o.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
});
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("sign-in", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});
builder.Services.Configure<ForwardedHeadersOptions>(o =>
{
    // The app runs behind one reverse proxy (Cloudflare Tunnel or nginx) on the same server or its private network. Only
    // that proxy's forwarded client address and scheme are believed; a forwarded host is never used, so a header can't
    // choose the garage. Proxy:TrustedNetworks replaces the default list (Render's own proxy needs "0.0.0.0/0,::/0",
    // which is safe there because the service can only be reached through it).
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    o.ForwardLimit = 1;
    o.KnownIPNetworks.Clear();
    o.KnownProxies.Clear();
    var trusted = builder.Configuration["Proxy:TrustedNetworks"] is { Length: > 0 } list
        ? list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        : ["127.0.0.0/8", "::1/128", "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16", "fc00::/7"];
    foreach (var n in trusted) o.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(n));
});
builder.WebHost.ConfigureKestrel(k => k.Limits.MaxRequestBodySize = 2 * 1024 * 1024);

var app = builder.Build();

// Command line jobs: create a garage, or upgrade every garage database.
try
{
    if (args.Length > 0 && args[0] is "tenant-add" or "tenant-list" or "tenant-hosts" or "support-login" or "migrate")
    {
        await Cli.RunAsync(app.Services, args);
        return 0;
    }
    await app.Services.GetRequiredService<TenantProvisioner>().MigrateAllAsync();
}
catch (Exception ex) when (args.Length > 0 && ex is Velkora.Workshop.Core.Rules.BusinessRuleException or ArgumentException)
{
    // A mistake in a command, such as a garage that already exists. Show the reason, not a stack trace.
    Console.Error.WriteLine(ex.Message);
    return 1;
}
catch (TenancySetupException ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
catch (Npgsql.NpgsqlException ex) when (ex is Npgsql.PostgresException { SqlState: "28P01" or "28000" } || ex.InnerException is System.Net.Sockets.SocketException)
{
    Console.Error.WriteLine($"""
        Could not connect to PostgreSQL: {ex.Message}
        Check that PostgreSQL is running and that the user name and password in Tenancy:Server are right.
        On a development PC: dotnet user-secrets set "Tenancy:Server" "Host=localhost;Port=5432;Username=postgres;Password=YOUR_PASSWORD"
        """);
    return 1;
}

app.UseForwardedHeaders();
app.UseApiErrors();
app.UseSecurityHeaders();
app.UseRateLimiter();
app.UseTenants();
app.UseCsrfGuard();
app.UseSessions();
app.UseDefaultFiles();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = c =>
    {
        if (c.File.Name == "index.html") c.Context.Response.Headers.CacheControl = "no-store";
    },
});
app.MapApi();
app.MapFallback(async ctx =>
{
    if (ctx.Request.Path.StartsWithSegments("/api")) { ctx.Response.StatusCode = 404; return; }
    var index = Path.Combine(app.Environment.WebRootPath ?? "wwwroot", "index.html");
    if (!File.Exists(index)) { ctx.Response.StatusCode = 404; return; }
    ctx.Response.ContentType = "text/html; charset=utf-8";
    // no-store keeps the page out of the browser's back and forward cache, so Back after signing out can't show the old screens.
    ctx.Response.Headers.CacheControl = "no-store";
    await ctx.Response.SendFileAsync(index);
});

app.Run();
return 0;

public partial class Program;
