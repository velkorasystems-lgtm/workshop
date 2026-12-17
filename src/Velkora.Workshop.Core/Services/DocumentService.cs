using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Storage;

namespace Velkora.Workshop.Core.Services;

public sealed record DocumentView(long Id, int DocumentTypeId, string DocumentType, string FileName, string ContentType, long SizeBytes,
    string Note, string UploadedBy, DateTimeOffset UploadedAt, DateTimeOffset? PcCopiedAt, bool OnServer,
    long? RevisionId = null, long? ReplacesId = null, DateTimeOffset? ReplacedAt = null);

public sealed record ChecklistItem(int DocumentTypeId, string Name, bool Required, int Count);

public sealed record JobDocuments(IReadOnlyList<DocumentView> Documents, IReadOnlyList<ChecklistItem> Checklist, int MissingRequired);

public sealed record DocumentTypeInput(int? Id, string? Name, bool RequiredInsurance, bool RequiredPersonal, bool RequiredMechanical, int SortOrder, bool IsActive);

public sealed record InventoryLineInput(string? ItemName, InventoryState State, int? Quantity, string? Note);
public sealed record SaveInventoryRequest(uint? Version, string? FuelLevel, int? Mileage, string? Remarks, IReadOnlyList<InventoryLineInput> Lines);

public sealed class DocumentService(WorkshopDb db, IFileStore files, IClock clock)
{
    public const long MaxBytes = 15 * 1024 * 1024;

    public async Task<JobDocuments> ListAsync(Actor actor, long jobId, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var job = await db.Jobs.AsNoTracking().FirstOrDefaultAsync(j => j.Id == jobId, ct) ?? throw new NotFoundException("Job not found.");
        var docs = await db.JobDocuments.AsNoTracking().Include(d => d.DocumentType)
            .Where(d => d.JobId == jobId && d.DeletedAt == null).OrderBy(d => d.UploadedAt).ToListAsync(ct);
        var users = await db.Users.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.DisplayName, ct);
        var types = await db.DocumentTypes.AsNoTracking().Where(t => t.IsActive).OrderBy(t => t.SortOrder).ThenBy(t => t.Name).ToListAsync(ct);
        // Replaced copies stay listed as history but don't count towards what the job has.
        var current = docs.Where(d => d.ReplacedAt == null).ToList();
        var checklist = types.Select(t => new ChecklistItem(t.Id, t.Name, t.RequiredFor(job), current.Count(d => d.DocumentTypeId == t.Id))).ToList();
        return new JobDocuments(
            docs.Select(d => new DocumentView(d.Id, d.DocumentTypeId, d.DocumentType!.Name, d.FileName, d.ContentType, d.SizeBytes, d.Note,
                users.GetValueOrDefault(d.UploadedBy, ""), d.UploadedAt, d.PcCopiedAt, d.RemovedFromServerAt is null, d.RevisionId, d.ReplacesId, d.ReplacedAt)).ToList(),
            checklist, checklist.Count(c => c.Required && c.Count == 0));
    }

    public async Task<int> MissingRequiredAsync(long jobId, CancellationToken ct = default)
    {
        var job = await db.Jobs.AsNoTracking().FirstAsync(j => j.Id == jobId, ct);
        var types = await db.DocumentTypes.AsNoTracking().Where(t => t.IsActive).ToListAsync(ct);
        var have = await db.JobDocuments.AsNoTracking().Where(d => d.JobId == jobId && d.DeletedAt == null && d.ReplacedAt == null).Select(d => d.DocumentTypeId).Distinct().ToListAsync(ct);
        return types.Count(t => t.RequiredFor(job) && !have.Contains(t.Id));
    }

    /// <summary>Signed assessor sheets are document type 3.</summary>
    public const int SignedAssessorSheet = 3;

    public async Task<JobDocument> UploadAsync(Actor actor, long jobId, int documentTypeId, string? fileName, string? note, Stream content, CancellationToken ct = default,
        long? revisionId = null, long? replacesId = null)
    {
        Permissions.Require(actor, Permission.JobsView);
        if (!await db.Jobs.AnyAsync(j => j.Id == jobId, ct)) throw new NotFoundException("Job not found.");
        JobDocument? old = null;
        if (replacesId is { } rid)
        {
            // Replacing changes what the job holds, so it needs the right to edit jobs; the old copy is kept as history.
            Permissions.Require(actor, Permission.JobsEdit);
            old = await db.JobDocuments.FirstOrDefaultAsync(d => d.Id == rid && d.JobId == jobId && d.DeletedAt == null, ct)
                  ?? throw new BusinessRuleException("replacesId", "The document to replace is not on this job.");
            if (old.ReplacedAt is not null) throw new BusinessRuleException("replacesId", "That copy has already been replaced. Replace the newest copy.");
            documentTypeId = old.DocumentTypeId;
            revisionId ??= old.RevisionId;
        }
        if (revisionId is { } rev)
        {
            var ok = await db.Revisions.AnyAsync(r => r.Id == rev && db.Estimates.Any(e => e.Id == r.EstimateId && e.JobId == jobId), ct);
            if (!ok) throw new BusinessRuleException("revisionId", "That assessor visit is not on this job.");
            if (documentTypeId != SignedAssessorSheet) throw new BusinessRuleException("documentTypeId", "Attach a signed assessor sheet to an assessor visit.");
        }
        if (!await db.DocumentTypes.AnyAsync(t => t.Id == documentTypeId && t.IsActive, ct))
            throw new BusinessRuleException("documentTypeId", "Choose what kind of document this is.");

        // Read into memory (max 15 MB) to check the type, size and hash before anything is stored.
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int n;
        while ((n = await content.ReadAsync(chunk, ct)) > 0)
        {
            buffer.Write(chunk, 0, n);
            if (buffer.Length > MaxBytes) throw new BusinessRuleException("file", "The file is larger than 15 MB.");
        }
        if (buffer.Length == 0) throw new BusinessRuleException("file", "The file is empty.");
        var bytes = buffer.ToArray();
        var type = FileSniffer.ContentType(bytes.AsSpan(0, Math.Min(16, bytes.Length)))
                   ?? throw new BusinessRuleException("file", "Only PDF, JPEG, PNG and WEBP files can be attached.");
        var hash = Convert.ToHexStringLower(SHA256.HashData(bytes));
        var name = CleanName(fileName, type);
        var key = $"jobs/{jobId}/{Guid.NewGuid():N}{FileSniffer.Extension(type)}";

        await files.PutAsync(key, new MemoryStream(bytes), ct);
        var doc = new JobDocument
        {
            JobId = jobId, DocumentTypeId = documentTypeId, FileName = name, ContentType = type, SizeBytes = bytes.Length, Sha256 = hash,
            StorageKey = key, Note = Text.Optional(note, "note", "Note", 300), UploadedBy = actor.UserId, UploadedAt = clock.Now,
            RevisionId = revisionId, ReplacesId = old?.Id,
        };
        db.JobDocuments.Add(doc);
        if (old is not null) old.ReplacedAt = clock.Now;
        try
        {
            await db.SaveChangesAsync(ct);
            Audit.Add(db, clock, actor, old is null ? "upload" : "replace", "job_document", doc.Id, old is null ? null : new { old.Id, old.FileName, old.Sha256 },
                new { doc.JobId, doc.DocumentTypeId, doc.FileName, doc.SizeBytes, doc.Sha256, doc.RevisionId }, jobId: doc.JobId);
            await db.SaveChangesAsync(ct);
        }
        catch
        {
            await files.DeleteAsync(key, CancellationToken.None);
            throw;
        }
        return doc;
    }

    private static string CleanName(string? fileName, string type)
    {
        var raw = Path.GetFileName(Text.Clean(fileName));
        var safe = new string(raw.Select(c => char.IsLetterOrDigit(c) || c is ' ' or '-' or '_' or '.' ? c : '_').ToArray()).Trim(' ', '.');
        if (safe.Length == 0) safe = "document";
        if (safe.Length > 120) safe = safe[..120];
        var ext = FileSniffer.Extension(type);
        return safe.EndsWith(ext, StringComparison.OrdinalIgnoreCase) || (ext == ".jpg" && safe.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)) ? safe : safe + ext;
    }

    public async Task<(JobDocument Doc, Stream Content)> OpenAsync(Actor actor, long documentId, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var doc = await db.JobDocuments.AsNoTracking().FirstOrDefaultAsync(d => d.Id == documentId && d.DeletedAt == null, ct)
                  ?? throw new NotFoundException("Document not found.");
        if (doc.RemovedFromServerAt is not null)
            throw new BusinessRuleException("document", "This document is kept on the office PC copy now. Open it from the job's folder there.");
        var stream = await files.OpenAsync(doc.StorageKey, ct) ?? throw new NotFoundException("The file is missing from storage. Please tell Velkora support.");
        // Every opening of a job document is logged, so the owner can see who looked at a claim form or bill.
        Audit.Add(db, clock, actor, "open", "job_document", doc.Id, after: new { doc.FileName }, jobId: doc.JobId);
        await db.SaveChangesAsync(ct);
        return (doc, stream);
    }

    /// <summary>Only the owner removes a document, with a reason. The record stays for the audit trail.</summary>
    public async Task DeleteAsync(Actor actor, long documentId, string? reason, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.DocumentsDelete);
        var doc = await db.JobDocuments.FirstOrDefaultAsync(d => d.Id == documentId && d.DeletedAt == null, ct) ?? throw new NotFoundException("Document not found.");
        doc.DeleteReason = Text.Required(reason, "reason", "Reason", 300);
        doc.DeletedAt = clock.Now;
        doc.DeletedBy = actor.UserId;
        Audit.Add(db, clock, actor, "delete", "job_document", doc.Id, new { doc.FileName, doc.JobId }, new { doc.DeleteReason }, doc.JobId);
        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<DocumentType>> TypesAsync(CancellationToken ct = default) =>
        await db.DocumentTypes.AsNoTracking().OrderBy(t => t.SortOrder).ThenBy(t => t.Name).ToListAsync(ct);

    public async Task SaveTypeAsync(Actor actor, DocumentTypeInput r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.SettingsManage);
        var t = r.Id is { } id ? await db.DocumentTypes.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Document type not found.")
                               : new DocumentType();
        var before = r.Id is null ? null : new { t.Name, t.RequiredInsurance, t.RequiredPersonal, t.RequiredMechanical, t.IsActive };
        t.Name = Text.Required(r.Name, "name", "Name", 80);
        t.RequiredInsurance = r.RequiredInsurance;
        t.RequiredPersonal = r.RequiredPersonal;
        t.RequiredMechanical = r.RequiredMechanical;
        t.SortOrder = r.SortOrder;
        t.IsActive = r.IsActive;
        if (r.Id is null) db.DocumentTypes.Add(t);
        await db.SaveChangesAsync(ct);
        Audit.Add(db, clock, actor, r.Id is null ? "create" : "update", "document_type", t.Id, before, new { t.Name, t.RequiredInsurance, t.RequiredPersonal, t.RequiredMechanical, t.IsActive });
        await db.SaveChangesAsync(ct);
    }

    // Vehicle inventory check-in

    public async Task<VehicleInventory?> InventoryAsync(Actor actor, long jobId, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        return await db.VehicleInventories.AsNoTracking().Include(v => v.Lines).FirstOrDefaultAsync(v => v.JobId == jobId, ct);
    }

    public async Task<IReadOnlyList<InventoryItem>> InventoryItemsAsync(CancellationToken ct = default) =>
        await db.InventoryItems.AsNoTracking().OrderBy(i => i.SortOrder).ThenBy(i => i.Name).ToListAsync(ct);

    public async Task SaveInventoryItemsAsync(Actor actor, IReadOnlyList<string> names, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.SettingsManage);
        var clean = names.Select(n => Text.Required(n, "items", "Item name", 80)).ToList();
        if (clean.Distinct(StringComparer.OrdinalIgnoreCase).Count() != clean.Count) throw new BusinessRuleException("items", "An item is listed twice.");
        var all = await db.InventoryItems.ToListAsync(ct);
        foreach (var i in all) i.IsActive = clean.Contains(i.Name, StringComparer.OrdinalIgnoreCase);
        for (var k = 0; k < clean.Count; k++)
        {
            var hit = all.FirstOrDefault(i => string.Equals(i.Name, clean[k], StringComparison.OrdinalIgnoreCase));
            if (hit is null) db.InventoryItems.Add(new InventoryItem { Name = clean[k], SortOrder = k + 1 });
            else hit.SortOrder = k + 1;
        }
        Audit.Add(db, clock, actor, "update", "inventory_items", "all", all.Where(i => i.IsActive).Select(i => i.Name), clean);
        await db.SaveChangesAsync(ct);
    }

    public async Task SaveInventoryAsync(Actor actor, long jobId, SaveInventoryRequest r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsEdit);
        if (!await db.Jobs.AnyAsync(j => j.Id == jobId, ct)) throw new NotFoundException("Job not found.");
        if (r.Mileage is < 0) throw new BusinessRuleException("mileage", "Mileage can't be negative.");
        if (r.Lines.Count > 100) throw new BusinessRuleException("lines", "Too many items.");
        var inv = await db.VehicleInventories.Include(v => v.Lines).FirstOrDefaultAsync(v => v.JobId == jobId, ct);
        if (inv is not null && r.Version != inv.Version) throw new ConflictException("Someone else changed this check-in. Reload and try again.");
        var before = inv is null ? null : new { inv.FuelLevel, inv.Mileage, inv.Remarks, lines = inv.Lines.Select(l => new { l.ItemName, l.State, l.Quantity, l.Note }).ToList() };
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            if (inv is null)
            {
                inv = new VehicleInventory { JobId = jobId };
                db.VehicleInventories.Add(inv);
            }
            else db.VehicleInventoryLines.RemoveRange(inv.Lines);
            inv.FuelLevel = Text.Optional(r.FuelLevel, "fuelLevel", "Fuel level", 10);
            inv.Mileage = r.Mileage;
            inv.Remarks = Text.Optional(r.Remarks, "remarks", "Remarks", 1000);
            inv.CheckedBy = actor.UserId;
            inv.CheckedAt = clock.Now;
            await db.SaveChangesAsync(ct);
            foreach (var l in r.Lines)
            {
                if (!Enum.IsDefined(l.State)) throw new BusinessRuleException("lines", "Each item must be present, missing or not applicable.");
                if (l.Quantity is < 0 or > 99) throw new BusinessRuleException("lines", "Quantity must be between 0 and 99.");
                db.VehicleInventoryLines.Add(new VehicleInventoryLine
                {
                    InventoryId = inv.Id, ItemName = Text.Required(l.ItemName, "lines", "Item", 80), State = l.State, Quantity = l.Quantity,
                    Note = Text.Optional(l.Note, "lines", "Note", 200),
                });
            }
            Audit.Add(db, clock, actor, "save_inventory", "job", jobId, before, new { inv.FuelLevel, inv.Mileage, inv.Remarks, lines = r.Lines });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("Someone else changed this check-in. Reload and try again."); }
    }
}
