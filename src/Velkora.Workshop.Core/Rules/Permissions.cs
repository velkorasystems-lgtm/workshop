using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Services;

namespace Velkora.Workshop.Core.Rules;

public enum Permission
{
    JobsView,
    JobsCreate,
    JobsEdit,
    EstimatesEdit,
    RevisionsEdit,
    WorkBeforeApproval,
    WorkOrdersEdit,
    InsurersManage,
    ProfitView,
    UsersManage,
    SettingsManage,
    AuditView,
    EmployeesManage,
    JobAmountsSet,
    DocumentsDelete,
    LiveBoardView,
    PurchasingEdit,
    SuppliersManage,
    SupplierPay,
    PurchaseAboveApproved,
    BillsCancel,
    StoresEdit,
    PaintEdit,
    InvoicesCreate,
    ReceiptsRecord,
    CreditNotes,
    ExpensesRecord,
    MoneyView,
    /// <summary>Owner's own money into or out of the business, and opening balances.</summary>
    OwnerMoney,
    /// <summary>Type in a job's paper costing sheet.</summary>
    CostSheetEnter,
    /// <summary>Check the typed sheet against the paper and lock it. Locking moves stock and writes worker pay.</summary>
    CostSheetLock,
    /// <summary>Change the printed rows of the costing sheet.</summary>
    CostSheetRows,
    /// <summary>Change a stores item straight away, and approve the changes others ask for.</summary>
    StoreEditsApprove,
    /// <summary>
    /// Look after petty cash: spend from it, top it up from cash in hand or a bank account, put back what is over the float,
    /// and count it at the end of the day. Nothing else: no other expenses, worker pay or shop bills.
    /// </summary>
    PettyCash,
}

/// <summary>Who can do what. Checked by the API on every request, never only in the browser.</summary>
public static class Permissions
{
    private static readonly Dictionary<Role, HashSet<Permission>> Map = new()
    {
        [Role.Owner] = [.. Enum.GetValues<Permission>()],
        // The system administrator: every right, to check and correct the work flow. Money is still corrected by reversing.
        [Role.Admin] = [.. Enum.GetValues<Permission>()],
        [Role.WorkshopManager] = [Permission.JobsView, Permission.JobsCreate, Permission.JobsEdit,
            Permission.WorkBeforeApproval, Permission.WorkOrdersEdit, Permission.EmployeesManage, Permission.JobAmountsSet, Permission.LiveBoardView,
            Permission.CostSheetEnter, Permission.CostSheetLock],
        // Inspects the car, decides what is to be done and follows the job through the workshop. No money.
        [Role.ServiceAdvisor] = [Permission.JobsView, Permission.JobsCreate, Permission.JobsEdit, Permission.EstimatesEdit, Permission.LiveBoardView],
        // The front desk also keeps the petty cash.
        [Role.FrontDesk] = [Permission.JobsView, Permission.JobsCreate, Permission.JobsEdit,
            Permission.EstimatesEdit, Permission.RevisionsEdit, Permission.InsurersManage, Permission.ReceiptsRecord, Permission.PettyCash],
        [Role.Purchasing] = [Permission.JobsView, Permission.PurchasingEdit, Permission.SuppliersManage],
        [Role.StoreKeeper] = [Permission.JobsView, Permission.StoresEdit, Permission.PaintEdit, Permission.CostSheetEnter, Permission.CostSheetLock, Permission.CostSheetRows],
        // The accountant types the costing sheet from the workshop manager's paper; someone else checks and locks it.
        [Role.Accounts] = [Permission.JobsView, Permission.CostSheetEnter, Permission.SuppliersManage, Permission.SupplierPay, Permission.InvoicesCreate,
            Permission.ReceiptsRecord, Permission.ExpensesRecord, Permission.MoneyView, Permission.PettyCash],
        [Role.Technician] = [Permission.JobsView],
    };

    public static bool Has(Role role, Permission permission) =>
        Map.TryGetValue(role, out var set) && set.Contains(permission);

    /// <summary>
    /// What one person may do: his position's rights, plus any the owner added for him, less any the owner took away.
    /// The owner and the system administrator keep every right, so the garage can never lock itself out.
    /// </summary>
    public static bool Has(Actor actor, Permission permission)
    {
        if (actor.Role is Role.Owner or Role.Admin) return true;
        if (actor.Removed?.Contains(permission) == true) return false;
        return Has(actor.Role, permission) || (actor.Added?.Contains(permission) == true && !OwnerOnly.Contains(permission));
    }

    public static IReadOnlyList<string> For(Actor actor) =>
        Enum.GetValues<Permission>().Where(p => Has(actor, p)).Select(p => p.ToString()).OrderBy(p => p).ToList();

    /// <summary>
    /// Rights that stay with the owner and the system administrator and are never given to one person: managing logins
    /// would let him raise his own rights.
    /// </summary>
    public static readonly Permission[] OwnerOnly = [Permission.UsersManage];

    /// <summary>The actor for a login, with the rights the owner added or took away for him. Unknown names are ignored.</summary>
    public static Actor ActorFor(User u) => new(u.Id, u.Role, u.DisplayName, Parse(u.PermissionsAdded), Parse(u.PermissionsRemoved));

    private static IReadOnlyCollection<Permission> Parse(IEnumerable<string>? names) =>
        (names ?? []).Select(n => Enum.TryParse<Permission>(n, out var p) ? p : (Permission?)null).Where(p => p is not null).Select(p => p!.Value).ToHashSet();

    /// <summary>The rights a position starts with, before any change for one person.</summary>
    public static IReadOnlyCollection<Permission> Defaults(Role role) => Map.TryGetValue(role, out var set) ? set : [];

    public static void Require(Actor actor, Permission permission)
    {
        if (!Has(actor, permission)) throw new ForbiddenException("You don't have permission to do this.");
    }

    public static void RequireAny(Actor actor, params Permission[] permissions)
    {
        if (!permissions.Any(p => Has(actor, p))) throw new ForbiddenException("You don't have permission to do this.");
    }

    public static IReadOnlyList<string> For(Role role) =>
        Map.TryGetValue(role, out var set) ? set.Select(p => p.ToString()).OrderBy(p => p).ToList() : [];

    public static void Require(Role role, Permission permission)
    {
        if (!Has(role, permission)) throw new ForbiddenException("You don't have permission to do this.");
    }

    public static void RequireAny(Role role, params Permission[] permissions)
    {
        if (!permissions.Any(p => Has(role, p))) throw new ForbiddenException("You don't have permission to do this.");
    }

    /// <summary>Invoices, receipts and amounts owed. Technicians, stores and purchasing do not see them.</summary>
    public static readonly Permission[] InvoiceReaders = [Permission.InvoicesCreate, Permission.ReceiptsRecord, Permission.MoneyView];
}
