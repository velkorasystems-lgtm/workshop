using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;

using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

/// <summary>The signed in user making a request.</summary>
/// <summary>
/// Who is doing something. Added and Removed are the owner's changes to this login's rights on top of its position
/// (Settings, logins); empty for most people.
/// </summary>
public sealed record Actor(long UserId, Role Role, string Name, IReadOnlyCollection<Permission>? Added = null, IReadOnlyCollection<Permission>? Removed = null);

public interface IClock { DateTimeOffset Now { get; } }

public sealed class SystemClock : IClock { public DateTimeOffset Now => DateTimeOffset.UtcNow; }

public static class Audit
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        ReferenceHandler = ReferenceHandler.IgnoreCycles,
    };

    public static string? Snapshot(object? value) => value is null ? null : JsonSerializer.Serialize(value, Json);

    /// <summary>Adds an audit row to the current unit of work. It is saved with the change it describes.</summary>
    public static void Add(WorkshopDb db, IClock clock, Actor? actor, string action, string entity, object id, object? before = null, object? after = null, long? jobId = null) =>
        db.Audit.Add(new AuditEntry
        {
            JobId = jobId ?? (entity == "job" && id is long l ? l : null),
            At = clock.Now,
            UserId = actor?.UserId,
            Action = action,
            Entity = entity,
            EntityId = id.ToString() ?? "",
            Before = Snapshot(before),
            After = Snapshot(after),
        });
}

public static class Counters
{
    /// <summary>
    /// Hands out the next number of a series. Runs inside the caller's transaction: the row stays locked
    /// until commit, so two users never get the same number, and a rolled back job does not leave a gap.
    /// </summary>
    public static async Task<long> NextAsync(WorkshopDb db, string key, CancellationToken ct = default)
    {
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Counters must be used inside a transaction.");
        var rows = await db.Database
            .SqlQuery<long>($"INSERT INTO counters (key, next) VALUES ({key}, 2) ON CONFLICT (key) DO UPDATE SET next = counters.next + 1 RETURNING next - 1 AS \"Value\"")
            .ToListAsync(ct);
        return rows[0];
    }

    /// <summary>The number the next call to NextAsync will give, without using it.</summary>
    public static async Task<long> PeekAsync(WorkshopDb db, string key, CancellationToken ct = default)
    {
        var rows = await db.Database.SqlQuery<long>($"SELECT next AS \"Value\" FROM counters WHERE key = {key}").ToListAsync(ct);
        return rows.Count > 0 ? rows[0] : 1;
    }

    public static async Task SetNextAsync(WorkshopDb db, string key, long next, CancellationToken ct = default) =>
        await db.Database.ExecuteSqlAsync($"INSERT INTO counters (key, next) VALUES ({key}, {next}) ON CONFLICT (key) DO UPDATE SET next = {next}", ct);

    /// <summary>The parts dealer's quotation numbers, running across all jobs.</summary>
    public const string QuoteNo = "QUOTE:NO";
}

/// <summary>Document types the system itself looks for.</summary>
public static class DocumentTypes
{
    public const int InventorySheet = 2;
    public const int AssessorSheet = 3;
    /// <summary>Photos of the finished vehicle, taken by the service advisor or workshop manager.</summary>
    public const int FinishPhotos = 7;
    /// <summary>The salvage report for the insurer, signed and scanned back in.</summary>
    public const int SignedSalvageReport = 8;
}
