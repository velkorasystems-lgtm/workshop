using Velkora.Workshop.Core.Domain;

namespace Velkora.Workshop.Core.Services;

/// <summary>
/// A job can carry several bills: one per insurance claim, and the customer's own bill. Every estimate belongs to exactly one
/// of them. Invoices, quotations, the work order and costing all ask this class, so they always agree.
/// </summary>
public static class Bills
{
    /// <summary>The estimate that heads each insurance claim on the job: the main estimate of an insurance job, then each further claim.</summary>
    public static IReadOnlyList<Estimate> ClaimHeads(Job job)
    {
        var heads = new List<Estimate>();
        var main = job.Estimates.FirstOrDefault(e => e.Number == 0);
        if (main is not null && job.JobType == JobType.Insurance && job.InsurerId is not null) heads.Add(main);
        heads.AddRange(job.Estimates.Where(e => e.IsClaim).OrderBy(e => e.Number));
        return heads;
    }

    /// <summary>
    /// The claim an estimate is billed with (the id of the estimate heading that claim), or null when it is on the customer's
    /// own bill. Supplementaries and the DR supplementary of a claim belong to that claim.
    /// </summary>
    public static long? Of(Job job, Estimate e)
    {
        if (e.PaidByCustomer) return null;
        var main = job.Estimates.FirstOrDefault(x => x.Number == 0);
        var head = e.Number == 0 || e.IsClaim ? e.Id : e.ClaimEstimateId ?? main?.Id;
        return head is { } h && ClaimHeads(job).Any(c => c.Id == h) ? h : null;
    }

    /// <summary>A short name for a bill, as staff say it: Claim 1, Claim 2, or Customer.</summary>
    public static string Name(Job job, long? claim)
    {
        if (claim is null) return "Customer";
        var heads = ClaimHeads(job);
        var i = heads.ToList().FindIndex(h => h.Id == claim);
        return i < 0 ? "Claim" : heads.Count == 1 ? "Claim" : $"Claim {i + 1}";
    }
}
