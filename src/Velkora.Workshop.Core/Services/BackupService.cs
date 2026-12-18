using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Storage;

namespace Velkora.Workshop.Core.Services;

public sealed record PendingFile(long Id, string Folder, string FileName, string Sha256, long SizeBytes);

public sealed record DeviceView(long Id, string Name, DateTimeOffset CreatedAt, DateTimeOffset? LastSeenAt, DateTimeOffset? LastCopyAt, bool Active);

public sealed record BackupStatus(int Waiting, DateTimeOffset? LastCopyAt, int ActiveDevices);

/// <summary>
/// The office PC copy. A small program on the garage's PC signs in with a device key, downloads each new
/// document into a folder per job, checks the SHA-256 and confirms. Nothing is ever pushed to the PC.
/// </summary>
public sealed class BackupService(WorkshopDb db, IFileStore files, IClock clock)
{
    public async Task<(BackupDevice Device, string Key)> CreateDeviceAsync(Actor actor, string? name, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.SettingsManage);
        var key = "vwb_" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var d = new BackupDevice { Name = Text.Required(name, "name", "PC name", 80), KeyHash = AuthService.HashToken(key), CreatedAt = clock.Now };
        db.BackupDevices.Add(d);
        await db.SaveChangesAsync(ct);
        Audit.Add(db, clock, actor, "create", "backup_device", d.Id, after: new { d.Name });
        await db.SaveChangesAsync(ct);
        return (d, key);
    }

    public async Task RevokeDeviceAsync(Actor actor, long id, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.SettingsManage);
        var d = await db.BackupDevices.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Device not found.");
        d.RevokedAt ??= clock.Now;
        Audit.Add(db, clock, actor, "revoke", "backup_device", d.Id);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<DeviceView>> DevicesAsync(Actor actor, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.SettingsManage);
        return await db.BackupDevices.AsNoTracking().OrderBy(d => d.Name)
            .Select(d => new DeviceView(d.Id, d.Name, d.CreatedAt, d.LastSeenAt, d.LastCopyAt, d.RevokedAt == null)).ToListAsync(ct);
    }

    public async Task<BackupStatus> StatusAsync(CancellationToken ct = default)
    {
        var waiting = await db.JobDocuments.CountAsync(d => d.PcCopiedAt == null && d.DeletedAt == null && d.RemovedFromServerAt == null, ct);
        var last = await db.BackupDevices.Where(d => d.RevokedAt == null).MaxAsync(d => (DateTimeOffset?)d.LastCopyAt, ct);
        var devices = await db.BackupDevices.CountAsync(d => d.RevokedAt == null, ct);
        return new BackupStatus(waiting, last, devices);
    }

    public async Task<BackupDevice?> AuthenticateAsync(string? key, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(key) || key.Length > 100 || !key.StartsWith("vwb_")) return null;
        var hash = AuthService.HashToken(key);
        var d = await db.BackupDevices.FirstOrDefaultAsync(x => x.KeyHash == hash && x.RevokedAt == null, ct);
        if (d is null) return null;
        d.LastSeenAt = clock.Now;
        await db.SaveChangesAsync(ct);
        return d;
    }

    /// <summary>The files this PC has not copied yet. A new PC gets every file still on the server.</summary>
    public async Task<IReadOnlyList<PendingFile>> PendingAsync(BackupDevice device, int limit, CancellationToken ct = default)
    {
        var rows = await db.JobDocuments.AsNoTracking()
            .Where(d => d.DeletedAt == null && d.RemovedFromServerAt == null && !db.BackupCopies.Any(c => c.DeviceId == device.Id && c.DocumentId == d.Id))
            .OrderBy(d => d.Id).Take(Math.Clamp(limit, 1, 200))
            .Join(db.Jobs, d => d.JobId, j => j.Id, (d, j) => new { d, j.JobNo, j.VehicleId })
            .Join(db.Vehicles, x => x.VehicleId, v => v.Id, (x, v) => new { x.d, x.JobNo, v.PlateNo, v.Model })
            .Join(db.DocumentTypes, x => x.d.DocumentTypeId, t => t.Id, (x, t) => new { x.d, x.JobNo, x.PlateNo, x.Model, Type = t.Name })
            .ToListAsync(ct);
        return rows.Select(x => new PendingFile(x.d.Id,
            Safe($"{x.JobNo.Replace('/', '-')} {x.PlateNo} {x.Model}"),
            Safe($"{x.Type} {LocalTime.ToLocal(x.d.UploadedAt):yyyy-MM-dd} {x.d.Id} {x.d.FileName}"),
            x.d.Sha256, x.d.SizeBytes)).ToList();
    }

    /// <summary>Folder and file names that are safe on Windows.</summary>
    public static string Safe(string name)
    {
        var bad = new HashSet<char>("<>:\"/\\|?*");
        var s = new string(name.Select(c => bad.Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).Trim(' ', '.');
        return s.Length > 150 ? s[..150] : s;
    }

    /// <summary>
    /// A file this PC still has to copy. A key can't be used to read files the PC already has or that were deleted, and
    /// every download is in the activity log.
    /// </summary>
    public async Task<Stream> OpenAsync(BackupDevice device, long id, CancellationToken ct = default)
    {
        var d = await db.JobDocuments.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.DeletedAt == null && x.RemovedFromServerAt == null
                    && !db.BackupCopies.Any(c => c.DeviceId == device.Id && c.DocumentId == x.Id), ct)
                ?? throw new NotFoundException("Document not found.");
        var stream = await files.OpenAsync(d.StorageKey, ct) ?? throw new NotFoundException("File missing from storage.");
        Audit.Add(db, clock, null, "backup_download", "document", d.Id, after: new { Device = device.Name }, jobId: d.JobId);
        await db.SaveChangesAsync(ct);
        return stream;
    }

    /// <summary>The PC says it has the file. Accepted only if its hash matches the one taken at upload.</summary>
    public async Task ConfirmAsync(BackupDevice device, long id, string? sha256, CancellationToken ct = default)
    {
        var d = await db.JobDocuments.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Document not found.");
        if (!string.Equals(d.Sha256, Text.Clean(sha256), StringComparison.OrdinalIgnoreCase))
            throw new BusinessRuleException("sha256", "The copy on the PC does not match. It will be downloaded again.");
        if (d.PcCopiedAt is null)
        {
            d.PcCopiedAt = clock.Now;
            d.PcCopiedByDevice = device.Id;
        }
        if (!await db.BackupCopies.AnyAsync(c => c.DeviceId == device.Id && c.DocumentId == d.Id, ct))
            db.BackupCopies.Add(new BackupCopy { DeviceId = device.Id, DocumentId = d.Id, CopiedAt = clock.Now });
        var dev = await db.BackupDevices.FirstAsync(x => x.Id == device.Id, ct);
        dev.LastCopyAt = clock.Now;
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: "23505" })
        {
            // The same PC confirmed the same file twice at once; the first confirm already counts.
        }
    }
}
