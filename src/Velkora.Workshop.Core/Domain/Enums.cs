namespace Velkora.Workshop.Core.Domain;

/// <summary>A repaint redoes paint on an earlier job. It is never billed; its cost is the garage's loss.</summary>
public enum JobType { Insurance = 1, Personal = 2, Mechanical = 3, Repaint = 4 }

/// <summary>
/// The kinds of work on one job. A job can have more than one: an insurance claim with personal bodywork and a mechanical
/// repair on the same visit. Stored as a bit set. The job number prefix still follows one main type.
/// </summary>
[Flags]
public enum JobCategory { None = 0, Insurance = 1, Personal = 2, Mechanical = 4 }

public static class JobCategories
{
    public const JobCategory All = JobCategory.Insurance | JobCategory.Personal | JobCategory.Mechanical;
    public static IReadOnlyList<JobCategory> List(JobCategory c) =>
        new[] { JobCategory.Insurance, JobCategory.Personal, JobCategory.Mechanical }.Where(x => c.HasFlag(x)).ToList();
    public static JobCategory From(IEnumerable<JobCategory>? list) => (list ?? []).Aggregate(JobCategory.None, (a, x) => a | x);
    public static JobCategory Of(JobType t) => t switch
    {
        JobType.Insurance => JobCategory.Insurance, JobType.Personal => JobCategory.Personal,
        JobType.Mechanical => JobCategory.Mechanical, _ => JobCategory.None,
    };
    /// <summary>The main type, used for the job number: insurance if there is a claim, else personal, else mechanical.</summary>
    public static JobType MainType(JobCategory c) =>
        c.HasFlag(JobCategory.Insurance) ? JobType.Insurance : c.HasFlag(JobCategory.Personal) ? JobType.Personal : JobType.Mechanical;
}

public enum JobStatus { Open = 1, InWorkshop = 2, Completed = 3, Closed = 4, Cancelled = 5 }

/// <summary>Estimate sections in the order they print on the assessor sheet.</summary>
public enum Section { Parts = 1, Misc = 2, RemoveRefit = 3, Repair = 4, Paint = 5, Mechanical = 6 }

/// <summary>How a spare part is priced. RC and SH are treated alike.</summary>
public enum PartBasis { None = 0, RC = 1, SH = 2, AP = 3, MR = 4 }

/// <summary>The assessor's decision on one estimate line in one revision.</summary>
public enum AssessorCode
{
    /// <summary>Allowed at AllowedAmount. A part with no amount yet is waiting for the parts price approval.</summary>
    Allowed = 1,
    /// <summary>DR, dismantle and report. Still open.</summary>
    DismantleReport = 2,
    /// <summary>US, use same. Nothing allowed.</summary>
    UseSame = 3,
    /// <summary>NN, not necessary. Nothing allowed.</summary>
    NotNecessary = 4,
    /// <summary>OA, owner's account. The customer pays CustomerPercent of the allowed amount.</summary>
    OwnersAccount = 5,
    /// <summary>Struck out by the assessor.</summary>
    Deleted = 6,
    /// <summary>Part of a group allowed as one amount.</summary>
    Grouped = 7,
    /// <summary>"ref (n)": included in the group of line n, no amount of its own.</summary>
    Ref = 8,
    /// <summary>Not approved. Nothing allowed.</summary>
    NotApproved = 9,
    /// <summary>TR, test run report. Still open until the assessor sees the test run.</summary>
    TestRun = 10,
}

/// <summary>What is done to a panel. A touch-up paints part of a panel only and is paid at its own rate.</summary>
public enum PanelWork { Replace = 1, ReplacePaint = 2, DentPaint = 3, Paint = 4, RemoveRefit = 5, TouchUp = 6 }

public enum BodyType { Sedan = 1, Hatchback = 2, Wagon = 3, Suv = 4, Kei = 5, Van = 6, DoubleCab = 7 }

public enum Role { Owner = 1, WorkshopManager = 2, FrontDesk = 3, Purchasing = 4, StoreKeeper = 5, Accounts = 6, Technician = 7, ServiceAdvisor = 8, Admin = 9 }

public static class Roles
{
    /// <summary>The owner and the system administrator: every right, and the few things kept to the owner.</summary>
    public static bool IsTop(Role r) => r is Role.Owner or Role.Admin;
}

public enum Trade { Tinker = 1, Painter = 2, Mechanic = 3, Helper = 4, Office = 5, Manager = 6 }

/// <summary>Work order sections. The job number gets the code as a suffix, for example INS/2026/12/00034-DT.</summary>
public enum WorkSection { Denting = 1, Painting = 2, SpareParts = 3, Mechanical = 4, Misc = 5 }

public enum SectionStatus { NotStarted = 1, InProgress = 2, Done = 3, QcPassed = 4 }

/// <summary>The three parts of the paper costing sheet.</summary>
public enum CostSheetPart { Paint = 1, Denting = 2, InsuranceConsumables = 3 }

/// <summary>How a costing sheet row is costed: from a stores item, from a paint formula by colour code, or from a shop's bill.</summary>
public enum CostRowKind { Stock = 1, Paint = 2, Charge = 3 }
