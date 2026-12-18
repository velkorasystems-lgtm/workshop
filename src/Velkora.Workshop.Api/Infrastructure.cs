using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics;
using Npgsql;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Services;

namespace Velkora.Workshop.Api;

/// <summary>The garage this request belongs to, found from the host name.</summary>
public sealed class TenantContext
{
    public Tenant? Tenant { get; set; }
    public Tenant Required => Tenant ?? throw new InvalidOperationException("No garage for this request.");
}

public static class Http
{
    public const string SessionCookie = "vw_session";
    public const string CsrfHeader = "X-Velkora-Request";
    private const string ActorKey = "velkora.actor";

    public static bool SignedIn(this HttpContext ctx) => ctx.Items.ContainsKey(ActorKey);

    public static Actor Actor(this HttpContext ctx) =>
        ctx.Items[ActorKey] as Actor ?? throw new UnauthorizedAccessException();

    public static void SetActor(this HttpContext ctx, Actor actor) => ctx.Items[ActorKey] = actor;

    public static string Ip(this HttpContext ctx) => ctx.Connection.RemoteIpAddress?.ToString() ?? "";
}

public static class Middleware
{
    /// <summary>Every /api call except health must come to a known garage host.</summary>
    public static IApplicationBuilder UseTenants(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        if (ctx.Request.Path.StartsWithSegments("/api") && !ctx.Request.Path.StartsWithSegments("/api/health"))
        {
            var dir = ctx.RequestServices.GetRequiredService<TenantDirectory>();
            var tenant = await dir.FindAsync(ctx.Request.Host.Host, ctx.RequestAborted);
            if (tenant is null)
            {
                ctx.Response.StatusCode = 404;
                await ctx.Response.WriteAsJsonAsync(Errors.Body("unknown_garage", null, "This address is not set up for a garage."));
                return;
            }
            ctx.RequestServices.GetRequiredService<TenantContext>().Tenant = tenant;
        }
        await next();
    });

    /// <summary>
    /// Requests that change data must carry a custom header. Browsers can't send it from another site
    /// without a CORS preflight, and no CORS is allowed, so this blocks cross site request forgery.
    /// </summary>
    public static IApplicationBuilder UseCsrfGuard(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        var method = ctx.Request.Method;
        var unsafeMethod = !(HttpMethods.IsGet(method) || HttpMethods.IsHead(method) || HttpMethods.IsOptions(method));
        if (unsafeMethod && ctx.Request.Path.StartsWithSegments("/api"))
        {
            var origin = ctx.Request.Headers.Origin.ToString();
            var badOrigin = origin.Length > 0 && Uri.TryCreate(origin, UriKind.Absolute, out var o) &&
                            !string.Equals(o.Host, ctx.Request.Host.Host, StringComparison.OrdinalIgnoreCase);
            if (ctx.Request.Headers[Http.CsrfHeader] != "1" || badOrigin)
            {
                ctx.Response.StatusCode = 403;
                await ctx.Response.WriteAsJsonAsync(Errors.Body("csrf", null, "Request blocked. Reload the page and try again."));
                return;
            }
        }
        await next();
    });

    /// <summary>Reads the session cookie and sets the signed in user for the request.</summary>
    public static IApplicationBuilder UseSessions(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        var tenant = ctx.RequestServices.GetRequiredService<TenantContext>();
        if (tenant.Tenant is not null && ctx.Request.Cookies.TryGetValue(Http.SessionCookie, out var token))
        {
            var auth = ctx.RequestServices.GetRequiredService<AuthService>();
            var user = await auth.ValidateAsync(token, ctx.RequestAborted);
            if (user is not null) ctx.SetActor(Velkora.Workshop.Core.Rules.Permissions.ActorFor(user));
        }
        await next();
    });

    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) => app.Use(async (ctx, next) =>
    {
        var h = ctx.Response.Headers;
        h["X-Content-Type-Options"] = "nosniff";
        h["Referrer-Policy"] = "same-origin";
        h["X-Frame-Options"] = "DENY";
        h["Content-Security-Policy"] = "default-src 'self'; img-src 'self' data: blob:; frame-src blob:; style-src 'self' 'unsafe-inline'; font-src 'self' data:; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
        h["Permissions-Policy"] = "geolocation=(), microphone=()";
        // Once a browser has reached the garage over HTTPS it never tries plain HTTP again for a year.
        if (ctx.Request.IsHttps) h["Strict-Transport-Security"] = "max-age=31536000";
        await next();
    });
}

public static class Errors
{
    public static object Body(string code, string? field, string message, string? errorId = null) =>
        new { error = new { code, field, message, errorId } };

    /// <summary>Turns known errors into clear messages. Anything else is logged with an error number and never shown in detail.</summary>
    public static void UseApiErrors(this WebApplication app) => app.UseExceptionHandler(e => e.Run(async ctx =>
    {
        var ex = ctx.Features.Get<IExceptionHandlerFeature>()?.Error;
        var (status, body) = ex switch
        {
            BusinessRuleException b => (400, Body("rule", b.Field, b.Message)),
            ConflictException c => (409, Body("conflict", null, c.Message)),
            Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException => (409, Body("conflict", null, "Someone changed this at the same time. Reload and try again.")),
            NotFoundException n => (404, Body("not_found", null, n.Message)),
            ForbiddenException f => (403, Body("forbidden", null, f.Message)),
            UnauthorizedAccessException => (401, Body("signed_out", null, "Please sign in again.")),
            BadHttpRequestException or JsonException => (400, Body("bad_request", null, "Some values were not filled in correctly.")),
            _ when Find<PostgresException>(ex) is { SqlState: "23505" } => (409, Body("duplicate", null, "This record already exists. Reload and check.")),
            _ when Find<PostgresException>(ex) is { SqlState: "P0001" } => (409, Body("locked", null, "This record is locked and can't be changed.")),
            _ => (500, (object?)null),
        };
        if (status == 500)
        {
            var id = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
            app.Logger.LogError(ex, "Unhandled error {ErrorId} on {Method} {Path}", id, ctx.Request.Method, ctx.Request.Path);
            body = Body("server", null, $"Something went wrong. Error number {id}. Please tell Velkora support.", id);
        }
        ctx.Response.StatusCode = status;
        await ctx.Response.WriteAsJsonAsync(body);
    }));

    private static T? Find<T>(Exception? ex) where T : Exception
    {
        for (var e = ex; e is not null; e = e.InnerException) if (e is T t) return t;
        return null;
    }
}
