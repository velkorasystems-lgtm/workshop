using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Services;

namespace Velkora.Workshop.Tests;

/// <summary>Locking an assessor visit needs its signed sheet. Tests attach a stand-in record without a file.</summary>
public static class SheetHelper
{
    public static async Task AttachSheetAsync(this WorkshopDb db, long revisionId)
    {
        var jobId = await db.Revisions.Where(r => r.Id == revisionId)
            .Join(db.Estimates.IgnoreQueryFilters(), r => r.EstimateId, e => e.Id, (r, e) => e.JobId).FirstAsync();
        db.JobDocuments.Add(new JobDocument
        {
            JobId = jobId, DocumentTypeId = DocumentService.SignedAssessorSheet, FileName = "sheet.pdf", ContentType = "application/pdf",
            SizeBytes = 1, Sha256 = new string('0', 64), StorageKey = $"test/{Guid.NewGuid():N}", UploadedBy = 1, UploadedAt = DateTimeOffset.UtcNow,
            RevisionId = revisionId,
        });
        await db.SaveChangesAsync();
    }

    /// <summary>A signed sheet on the job, not yet tied to a visit, as uploaded before the assessor's prices are entered.</summary>
    public static async Task<long> LooseSheetAsync(this WorkshopDb db, long jobId)
    {
        var d = new JobDocument
        {
            JobId = jobId, DocumentTypeId = DocumentService.SignedAssessorSheet, FileName = "prices.pdf", ContentType = "application/pdf",
            SizeBytes = 1, Sha256 = new string('0', 64), StorageKey = $"test/{Guid.NewGuid():N}", UploadedBy = 1, UploadedAt = DateTimeOffset.UtcNow,
        };
        db.JobDocuments.Add(d);
        await db.SaveChangesAsync();
        return d.Id;
    }

    /// <summary>Attaches the signed sheet, then locks the visit.</summary>
    public static async Task<Revision> LockWithSheetAsync(this EstimateService es, WorkshopDb db, Actor actor, long revisionId, uint version)
    {
        await db.AttachSheetAsync(revisionId);
        return await es.LockRevisionAsync(actor, revisionId, version);
    }
}
