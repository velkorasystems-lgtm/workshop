using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Velkora.Workshop.Core.Domain;

namespace Velkora.Workshop.Core.Data;

/// <summary>One garage's database. Every garage has its own database with this schema.</summary>
public sealed class WorkshopDb(DbContextOptions<WorkshopDb> options) : DbContext(options)
{
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ApplyCaps();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        ApplyCaps();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, string[]> CapsProps = new();

    /// <summary>Puts the fields marked [Caps] into block letters on every new or changed row, whichever service saved it.</summary>
    private void ApplyCaps()
    {
        foreach (var e in ChangeTracker.Entries())
        {
            if (e.State is not (EntityState.Added or EntityState.Modified)) continue;
            var props = CapsProps.GetOrAdd(e.Entity.GetType(), t => t.GetProperties()
                .Where(p => p.PropertyType == typeof(string) && p.IsDefined(typeof(CapsAttribute), false)).Select(p => p.Name).ToArray());
            foreach (var name in props)
            {
                var p = e.Property(name);
                if (p.CurrentValue is string v && v.Length > 0)
                {
                    var up = v.ToUpperInvariant();
                    if (!string.Equals(up, v, StringComparison.Ordinal)) p.CurrentValue = up;
                }
            }
        }
    }
    public DbSet<GarageProfile> Profile => Set<GarageProfile>();
    public DbSet<BankAccount> BankAccounts => Set<BankAccount>();
    public DbSet<PaymentCard> Cards => Set<PaymentCard>();
    public DbSet<PettyCashCount> PettyCounts => Set<PettyCashCount>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Session> Sessions => Set<Session>();
    public DbSet<AuditEntry> Audit => Set<AuditEntry>();
    public DbSet<Counter> Counters => Set<Counter>();
    public DbSet<Customer> Customers => Set<Customer>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<Insurer> Insurers => Set<Insurer>();
    public DbSet<Job> Jobs => Set<Job>();
    public DbSet<Estimate> Estimates => Set<Estimate>();
    public DbSet<EstimateLine> EstimateLines => Set<EstimateLine>();
    public DbSet<Revision> Revisions => Set<Revision>();
    public DbSet<RevisionDecision> RevisionDecisions => Set<RevisionDecision>();
    public DbSet<RevisionGroup> RevisionGroups => Set<RevisionGroup>();
    public DbSet<PartQuotation> PartQuotations => Set<PartQuotation>();
    public DbSet<PurchaseOrder> PurchaseOrders => Set<PurchaseOrder>();
    public DbSet<PurchaseOrderLine> PurchaseOrderLines => Set<PurchaseOrderLine>();
    public DbSet<PartQuotationLine> PartQuotationLines => Set<PartQuotationLine>();
    public DbSet<PanelMark> PanelMarks => Set<PanelMark>();
    public DbSet<GarageLogo> Logo => Set<GarageLogo>();
    public DbSet<Employee> Employees => Set<Employee>();
    public DbSet<PanelRate> PanelRates => Set<PanelRate>();
    public DbSet<WorkOrderSection> WorkSections => Set<WorkOrderSection>();
    public DbSet<WorkAssignment> WorkAssignments => Set<WorkAssignment>();
    public DbSet<WorkTaskDone> WorkTasksDone => Set<WorkTaskDone>();
    public DbSet<DocumentType> DocumentTypes => Set<DocumentType>();
    public DbSet<JobDocument> JobDocuments => Set<JobDocument>();
    public DbSet<InventoryItem> InventoryItems => Set<InventoryItem>();
    public DbSet<VehicleInventory> VehicleInventories => Set<VehicleInventory>();
    public DbSet<VehicleInventoryLine> VehicleInventoryLines => Set<VehicleInventoryLine>();
    public DbSet<BackupDevice> BackupDevices => Set<BackupDevice>();
    public DbSet<BackupCopy> BackupCopies => Set<BackupCopy>();
    public DbSet<Supplier> Suppliers => Set<Supplier>();
    public DbSet<PartQuote> PartQuotes => Set<PartQuote>();
    public DbSet<PartPurchase> PartPurchases => Set<PartPurchase>();
    public DbSet<SupplierBill> SupplierBills => Set<SupplierBill>();
    public DbSet<SupplierBillLine> SupplierBillLines => Set<SupplierBillLine>();
    public DbSet<SupplierPayment> SupplierPayments => Set<SupplierPayment>();
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<JournalEntry> Journal => Set<JournalEntry>();
    public DbSet<JournalLine> JournalLines => Set<JournalLine>();
    public DbSet<StockItem> StockItems => Set<StockItem>();
    public DbSet<StockItemChange> StockItemChanges => Set<StockItemChange>();
    public DbSet<StockMovement> StockMovements => Set<StockMovement>();
    public DbSet<MaterialRequest> MaterialRequests => Set<MaterialRequest>();
    public DbSet<PaintMachine> PaintMachines => Set<PaintMachine>();
    public DbSet<PaintBase> PaintBases => Set<PaintBase>();
    public DbSet<PaintFormula> PaintFormulas => Set<PaintFormula>();
    public DbSet<PaintFormulaLine> PaintFormulaLines => Set<PaintFormulaLine>();
    public DbSet<PaintMix> PaintMixes => Set<PaintMix>();
    public DbSet<PaintMixLine> PaintMixLines => Set<PaintMixLine>();
    public DbSet<CostingSheet> CostingSheets => Set<CostingSheet>();
    public DbSet<CostSheetRow> CostSheetRows => Set<CostSheetRow>();
    public DbSet<CostSheetEntry> CostSheetEntries => Set<CostSheetEntry>();
    public DbSet<LabourLine> LabourLines => Set<LabourLine>();
    public DbSet<PaintPanelCount> PaintPanelCounts => Set<PaintPanelCount>();
    public DbSet<WorkerEarning> WorkerEarnings => Set<WorkerEarning>();
    public DbSet<Invoice> Invoices => Set<Invoice>();
    public DbSet<InvoiceLine> InvoiceLines => Set<InvoiceLine>();
    public DbSet<Receipt> Receipts => Set<Receipt>();
    public DbSet<InsurerDeduction> InsurerDeductions => Set<InsurerDeduction>();
    public DbSet<CreditNote> CreditNotes => Set<CreditNote>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<SalvageItem> Salvage => Set<SalvageItem>();
    public DbSet<SalvageReport> SalvageReports => Set<SalvageReport>();
    public DbSet<WorkerAdvance> WorkerAdvances => Set<WorkerAdvance>();
    public DbSet<SalvageReportLine> SalvageReportLines => Set<SalvageReportLine>();
    public DbSet<RepaintSheet> RepaintSheets => Set<RepaintSheet>();
    public DbSet<WorkerDeduction> WorkerDeductions => Set<WorkerDeduction>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<BankAccount>(e =>
        {
            e.ToTable("bank_accounts");
            e.Property(x => x.Name).HasMaxLength(60);
            e.Property(x => x.Bank).HasMaxLength(60);
            e.Property(x => x.Branch).HasMaxLength(60);
            e.Property(x => x.AccountNo).HasMaxLength(30);
            e.HasIndex(x => x.Name).IsUnique();
            // The garage's first account: every bank line from before 1.7.0 belongs to it.
            e.HasData(new BankAccount { Id = 1, Name = "MAIN ACCOUNT", IsActive = true, CreatedAt = new DateTimeOffset(2026, 12, 13, 0, 0, 0, TimeSpan.Zero) });
        });
        b.Entity<PaymentCard>(e =>
        {
            e.ToTable("payment_cards");
            e.Property(x => x.Last4).HasMaxLength(4).IsFixedLength();
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Bank).HasMaxLength(60);
            e.HasOne<BankAccount>().WithMany().HasForeignKey(x => x.BankAccountId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_card_last4", "last4 ~ '^[0-9]{4}$'"));
            e.ToTable(t => t.HasCheckConstraint("ck_card_debit_account", "kind <> 'Debit' OR bank_account_id IS NOT NULL"));
        });
        b.Entity<PettyCashCount>(e =>
        {
            e.ToTable("petty_cash_counts");
            e.Property(x => x.Expected).HasPrecision(18, 2);
            e.Property(x => x.Counted).HasPrecision(18, 2);
            e.Property(x => x.Difference).HasPrecision(18, 2);
            e.HasIndex(x => x.Date).IsUnique();
            e.ToTable(t => t.HasCheckConstraint("ck_petty_count", "counted >= 0 AND difference = counted - expected"));
        });
        b.Entity<GarageProfile>(e =>
        {
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.DefaultCustomerPercent).HasPrecision(5, 2);
            e.Property(x => x.TargetMarginPercent).HasPrecision(5, 2).HasDefaultValue(20m);
            e.Property(x => x.SignInTagline).HasMaxLength(80).HasDefaultValue("");
            e.Property(x => x.SignInServices).HasMaxLength(200).HasDefaultValue("");
            e.Property(x => x.JobNoPrefix).HasMaxLength(10).HasDefaultValue("");
            e.Property(x => x.PettyCashFloat).HasPrecision(14, 2).HasDefaultValue(0m);
            e.Property(x => x.TechnicianLogins).HasDefaultValue(true);
            e.Property(x => x.PaintRatePerPanel).HasPrecision(14, 2).HasDefaultValue(2500m);
            e.Property(x => x.FinishPhotosBeforeInvoice).HasDefaultValue(false);
            e.Property(x => x.QuoteName).HasMaxLength(100).HasDefaultValue("");
            e.Property(x => x.QuoteAddress).HasMaxLength(200).HasDefaultValue("");
            e.Property(x => x.QuotePhone).HasMaxLength(60).HasDefaultValue("");
            e.Property(x => x.QuoteEmail).HasMaxLength(100).HasDefaultValue("");
            e.Property(x => x.QuoteRegNo).HasMaxLength(40).HasDefaultValue("");
            e.Property(x => x.QuoteFooter).HasMaxLength(200).HasDefaultValue("");
            e.ToTable(t => t.HasCheckConstraint("ck_profile_single_row", "id = 1"));
        });

        b.Entity<User>(e =>
        {
            e.HasIndex(x => x.Username).IsUnique();
            e.Property(x => x.Username).HasMaxLength(60);
            e.Property(x => x.DisplayName).HasMaxLength(100);
            e.Property(x => x.Role).HasConversion<string>().HasMaxLength(30);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.SetNull);
            e.Property(x => x.PermissionsAdded).HasDefaultValueSql("'{}'::text[]");
            e.Property(x => x.PermissionsRemoved).HasDefaultValueSql("'{}'::text[]");
            e.ToTable(t => t.HasCheckConstraint("ck_user_deleted_inactive", "deleted_at IS NULL OR NOT is_active"));
        });

        b.Entity<Session>(e =>
        {
            e.HasIndex(x => x.TokenHash).IsUnique();
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<AuditEntry>(e =>
        {
            e.ToTable("audit_log");
            e.HasIndex(x => new { x.Entity, x.EntityId });
            e.HasIndex(x => x.At);
            e.HasIndex(x => x.JobId);
            e.Property(x => x.Before).HasColumnType("jsonb");
            e.Property(x => x.After).HasColumnType("jsonb");
        });

        b.Entity<Counter>(e => { e.HasKey(x => x.Key); e.Property(x => x.Key).HasMaxLength(40); });

        b.Entity<Customer>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(120);
            e.Property(x => x.Phone).HasMaxLength(40);
            e.HasIndex(x => x.Phone);
            e.Property(x => x.Version).IsRowVersion();
        });

        b.Entity<Vehicle>(e =>
        {
            e.HasIndex(x => x.PlateKey).IsUnique();
            e.Property(x => x.PlateNo).HasMaxLength(20);
            e.Property(x => x.PlateKey).HasMaxLength(20);
            e.Property(x => x.Province).HasMaxLength(4);
            e.Property(x => x.BodyType).HasConversion<string>().HasMaxLength(20);
            e.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Insurer>(e => { e.HasIndex(x => x.Name).IsUnique(); e.Property(x => x.Name).HasMaxLength(100); });

        b.Entity<Job>(e =>
        {
            e.HasIndex(x => x.JobNo).IsUnique();
            e.HasIndex(x => x.Status);
            e.Property(x => x.PaintRatePerPanel).HasPrecision(14, 2);
            e.Property(x => x.BillTo).HasMaxLength(100);
            e.Property(x => x.AgentName).HasMaxLength(100);
            e.Property(x => x.AgentCommission).HasPrecision(14, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_job_agent_commission", "agent_commission IS NULL OR agent_commission >= 0"));
            e.Property(x => x.JobNo).HasMaxLength(30);
            e.Property(x => x.JobType).HasConversion<string>().HasMaxLength(20);
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.RepaintOfJobId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_job_repaint", "(job_type = 'Repaint') = (repaint_of_job_id IS NOT NULL)"));
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.BodyType).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.AssessorName).HasMaxLength(100);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.AdvisorId).OnDelete(DeleteBehavior.Restrict);
            // A deleted job is kept for the audit and hidden from every query.
            e.HasQueryFilter(x => x.DeletedAt == null);
            e.Property(x => x.Version).IsRowVersion();
            e.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Vehicle).WithMany().HasForeignKey(x => x.VehicleId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Insurer).WithMany().HasForeignKey(x => x.InsurerId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_job_insurer", "job_type <> 'Insurance' OR insurer_id IS NOT NULL"));
            // Bit set of insurance (1), personal (2) and mechanical (4) work. Every job except a repaint has at least one.
            e.Property(x => x.Categories).HasConversion<int>();
            e.ToTable(t => t.HasCheckConstraint("ck_job_categories", "categories BETWEEN 0 AND 7 AND (job_type = 'Repaint' OR categories > 0)"));
        });

        b.Entity<Estimate>(e =>
        {
            e.HasIndex(x => new { x.JobId, x.Number }).IsUnique();
            e.HasIndex(x => x.EstimateNo).IsUnique();
            e.Property(x => x.Version).IsRowVersion();
            e.Ignore(x => x.Label);
            e.HasOne(x => x.Job).WithMany(j => j.Estimates).HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Estimate>().WithMany().HasForeignKey(x => x.ClaimEstimateId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Insurer>().WithMany().HasForeignKey(x => x.InsurerId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.ClaimNo).HasMaxLength(40);
            e.Property(x => x.PolicyNo).HasMaxLength(40);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.AdvisorId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_estimate_number", "number >= 0");
                // A further claim has its insurer; only the main estimate or a further claim opens a claim.
                t.HasCheckConstraint("ck_estimate_claim", "NOT is_claim OR (number > 0 AND insurer_id IS NOT NULL AND NOT paid_by_customer AND claim_estimate_id IS NULL)");
            });
        });

        b.Entity<EstimateLine>(e =>
        {
            e.HasIndex(x => new { x.EstimateId, x.LineNo }).IsUnique();
            e.Property(x => x.Version).IsRowVersion();
            e.Property(x => x.Section).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Basis).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Amount).HasPrecision(14, 2);
            e.Property(x => x.Quantity).HasPrecision(14, 4);
            e.Property(x => x.Description).HasMaxLength(200);
            e.Property(x => x.PanelId).HasMaxLength(30).HasDefaultValue("");
            e.Property(x => x.PanelWork).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Report).HasMaxLength(2).HasDefaultValue("");
            e.HasOne<EstimateLine>().WithMany().HasForeignKey(x => x.SourceLineId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.SourceLineId).IsUnique();
            e.HasOne<Estimate>().WithMany(x => x.Lines).HasForeignKey(x => x.EstimateId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_line_amount", "amount >= 0");
                t.HasCheckConstraint("ck_line_qty", "quantity > 0");
                t.HasCheckConstraint("ck_line_no", "line_no > 0");
            });
        });

        b.Entity<Revision>(e =>
        {
            e.HasIndex(x => new { x.EstimateId, x.RevisionNo }).IsUnique();
            e.Property(x => x.Version).IsRowVersion();
            e.HasOne<Estimate>().WithMany(x => x.Revisions).HasForeignKey(x => x.EstimateId).OnDelete(DeleteBehavior.Restrict);
            // Only one revision can be open for editing at a time.
            e.HasIndex(x => x.EstimateId).IsUnique().HasFilter("is_locked = false").HasDatabaseName("ux_revision_one_open");
        });

        b.Entity<RevisionDecision>(e =>
        {
            e.HasIndex(x => new { x.RevisionId, x.LineId }).IsUnique();
            e.Property(x => x.PriceShop).HasMaxLength(100).HasDefaultValue("");
            e.Property(x => x.PriceShopPhone).HasMaxLength(40).HasDefaultValue("");
            e.Property(x => x.Code).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Basis).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.MovedToSection).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.AllowedAmount).HasPrecision(14, 2);
            e.Property(x => x.CustomerPercent).HasPrecision(5, 2);
            e.Property(x => x.GroupLabel).HasMaxLength(10);
            e.HasOne<Revision>().WithMany(x => x.Decisions).HasForeignKey(x => x.RevisionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<EstimateLine>().WithMany().HasForeignKey(x => x.LineId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<RevisionGroup>(e =>
        {
            e.HasIndex(x => new { x.RevisionId, x.Label }).IsUnique();
            e.Property(x => x.AllowedAmount).HasPrecision(14, 2);
            e.Property(x => x.Label).HasMaxLength(10);
            e.HasOne<Revision>().WithMany(x => x.Groups).HasForeignKey(x => x.RevisionId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_group_amount", "allowed_amount >= 0"));
        });

        b.Entity<PanelMark>(e =>
        {
            e.HasIndex(x => new { x.JobId, x.PanelId }).IsUnique();
            e.Property(x => x.PanelId).HasMaxLength(30);
            e.Property(x => x.Work).HasConversion<string>().HasMaxLength(20);
            e.HasOne<Job>().WithMany(x => x.Panels).HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<GarageLogo>(e =>
        {
            e.ToTable("garage_logo", t => t.HasCheckConstraint("ck_logo_single_row", "id IN (1, 2, 3, 4, 5)"));
            e.Property(x => x.Id).ValueGeneratedNever();
            e.Property(x => x.ContentType).HasMaxLength(40);
        });

        b.Entity<Employee>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Phone).HasMaxLength(40);
            e.Property(x => x.Trade).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.PayBasis).HasConversion<string>().HasMaxLength(10).HasDefaultValue(PayBasis.PerJob).HasSentinel((PayBasis)0);
        });

        b.Entity<PanelRate>(e =>
        {
            e.ToTable("panel_type_rates");
            e.HasKey(x => x.PanelType);
            e.Property(x => x.PanelType).HasMaxLength(20);
            e.Property(x => x.PaintRate).HasPrecision(14, 2);
            e.Property(x => x.TouchUpRate).HasPrecision(14, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_panel_type_rate", "paint_rate >= 0 AND touch_up_rate >= 0"));
        });

        b.Entity<WorkOrderSection>(e =>
        {
            e.ToTable("work_sections", t => t.HasCheckConstraint("ck_section_amount", "job_amount IS NULL OR job_amount >= 0"));
            e.HasIndex(x => new { x.JobId, x.Section }).IsUnique();
            e.Property(x => x.BoothLineUp).HasMaxLength(100).HasDefaultValue("");
            e.Property(x => x.Section).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.JobAmount).HasPrecision(14, 2);
            e.Property(x => x.Notes).HasMaxLength(1000);
            e.Property(x => x.Version).IsRowVersion();
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<WorkTaskDone>(e =>
        {
            e.ToTable("work_tasks_done");
            e.HasIndex(x => new { x.SectionId, x.TaskKey }).IsUnique();
            e.Property(x => x.TaskKey).HasMaxLength(40);
            e.HasOne<WorkOrderSection>().WithMany(x => x.TasksDone).HasForeignKey(x => x.SectionId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<WorkAssignment>(e =>
        {
            e.ToTable("work_assignments", t => t.HasCheckConstraint("ck_assignment_share", "share_percent > 0 AND share_percent <= 100"));
            e.HasIndex(x => new { x.SectionId, x.EmployeeId }).IsUnique();
            e.Property(x => x.SharePercent).HasPrecision(5, 2);
            e.Property(x => x.Amount).HasPrecision(14, 2);
            e.HasOne<WorkOrderSection>().WithMany(x => x.Assignments).HasForeignKey(x => x.SectionId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(x => x.Employee).WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<DocumentType>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(80);
            e.HasIndex(x => x.Name).IsUnique();
            // Starting list. The owner can rename, add and switch these off in Settings.
            e.HasData(
                new DocumentType { Id = 1, Name = "Claim form", RequiredInsurance = true, SortOrder = 1 },
                new DocumentType { Id = 2, Name = "Vehicle inventory sheet", RequiredInsurance = true, RequiredPersonal = true, RequiredMechanical = true, SortOrder = 2 },
                new DocumentType { Id = 3, Name = "Signed assessor sheet", RequiredInsurance = true, SortOrder = 3 },
                new DocumentType { Id = 4, Name = "Photos", SortOrder = 4 },
                new DocumentType { Id = 5, Name = "Supplier bill", SortOrder = 5 },
                new DocumentType { Id = Services.DocumentTypes.FinishPhotos, Name = "Finish photos", SortOrder = 6 },
                new DocumentType { Id = Services.DocumentTypes.SignedSalvageReport, Name = "Signed salvage report", SortOrder = 7 },
                new DocumentType { Id = 6, Name = "Other", SortOrder = 9 });
        });

        b.Entity<JobDocument>(e =>
        {
            e.HasIndex(x => x.JobId);
            e.HasIndex(x => x.PcCopiedAt);
            e.Property(x => x.FileName).HasMaxLength(200);
            e.Property(x => x.ContentType).HasMaxLength(60);
            e.Property(x => x.Sha256).HasMaxLength(64);
            e.Property(x => x.StorageKey).HasMaxLength(200);
            e.Property(x => x.Note).HasMaxLength(300);
            e.Property(x => x.DeleteReason).HasMaxLength(300);
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Revision>().WithMany().HasForeignKey(x => x.RevisionId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<JobDocument>().WithMany().HasForeignKey(x => x.ReplacesId).OnDelete(DeleteBehavior.Restrict);
            // A copy can be replaced only once; the replacement chain stays a straight line.
            e.HasIndex(x => x.ReplacesId).IsUnique().HasFilter("replaces_id IS NOT NULL");
            e.HasIndex(x => x.RevisionId);
            e.HasOne(x => x.DocumentType).WithMany().HasForeignKey(x => x.DocumentTypeId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<InventoryItem>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(80);
            e.HasIndex(x => x.Name).IsUnique();
            string[] items = ["Spare wheel", "Jack and handle", "Wheel spanner", "Tool kit", "Radio or head unit", "Floor mats", "Wheel caps",
                "Mud flaps", "Owner's manual", "Service book", "Keys and remote", "Cigarette lighter", "Antenna", "First aid kit", "Personal items"];
            e.HasData(items.Select((n, i) => new InventoryItem { Id = i + 1, Name = n, SortOrder = i + 1 }));
        });

        b.Entity<VehicleInventory>(e =>
        {
            e.ToTable("vehicle_inventories");
            e.HasIndex(x => x.JobId).IsUnique();
            e.Property(x => x.FuelLevel).HasMaxLength(10);
            e.Property(x => x.Remarks).HasMaxLength(1000);
            e.Property(x => x.Version).IsRowVersion();
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<VehicleInventoryLine>(e =>
        {
            e.ToTable("vehicle_inventory_lines");
            e.Property(x => x.ItemName).HasMaxLength(80);
            e.Property(x => x.State).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Note).HasMaxLength(200);
            e.HasOne<VehicleInventory>().WithMany(x => x.Lines).HasForeignKey(x => x.InventoryId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<BackupDevice>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(80);
            e.HasIndex(x => x.KeyHash).IsUnique();
        });

        b.Entity<BackupCopy>(e =>
        {
            e.HasKey(x => new { x.DeviceId, x.DocumentId });
            e.HasOne<BackupDevice>().WithMany().HasForeignKey(x => x.DeviceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<JobDocument>().WithMany().HasForeignKey(x => x.DocumentId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Supplier>(e =>
        {
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Phone).HasMaxLength(40);
            e.Property(x => x.Address).HasMaxLength(300);
            e.ToTable(t => t.HasCheckConstraint("ck_supplier_credit_days", "credit_days BETWEEN 0 AND 365"));
        });

        b.Entity<PartQuote>(e =>
        {
            e.ToTable("part_quotes", t => t.HasCheckConstraint("ck_quote_price", "price >= 0"));
            e.HasIndex(x => new { x.LineId, x.SupplierId }).IsUnique();
            e.HasIndex(x => x.JobId);
            e.Property(x => x.Price).HasPrecision(14, 2);
            e.HasOne<EstimateLine>().WithMany().HasForeignKey(x => x.LineId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<PurchaseOrder>(e =>
        {
            e.HasIndex(x => x.OrderNo).IsUnique();
            e.HasIndex(x => x.JobId);
            e.Property(x => x.OrderNo).HasMaxLength(30);
            e.Property(x => x.Notes).HasMaxLength(300);
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<PurchaseOrderLine>(e =>
        {
            e.HasIndex(x => new { x.OrderId, x.LineId }).IsUnique();
            e.Property(x => x.Description).HasMaxLength(200);
            e.Property(x => x.Quantity).HasPrecision(12, 3);
            e.Property(x => x.Price).HasPrecision(14, 2);
            e.HasOne<EstimateLine>().WithMany().HasForeignKey(x => x.LineId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable("purchase_order_lines", t => t.HasCheckConstraint("ck_po_line", "quantity > 0 AND price >= 0"));
        });

        b.Entity<PartQuotation>(e =>
        {
            e.HasIndex(x => new { x.JobId, x.No }).IsUnique();
            e.HasIndex(x => x.QuoteNo).IsUnique();
            e.Property(x => x.Notes).HasMaxLength(300);
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.QuotationId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable("part_quotations", t => t.HasCheckConstraint("ck_part_quotation_no", "no > 0"));
        });

        b.Entity<PartQuotationLine>(e =>
        {
            e.HasIndex(x => new { x.QuotationId, x.LineId }).IsUnique();
            e.HasIndex(x => x.LineId);
            e.Property(x => x.Price).HasPrecision(14, 2);
            e.Property(x => x.ReferenceShop).HasMaxLength(100);
            e.HasOne<EstimateLine>().WithMany().HasForeignKey(x => x.LineId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable("part_quotation_lines", t => t.HasCheckConstraint("ck_part_quotation_price", "price > 0"));
        });

        b.Entity<PartPurchase>(e =>
        {
            e.HasIndex(x => x.LineId).IsUnique();
            e.HasIndex(x => x.JobId);
            e.Property(x => x.PriceCheckedFrom).HasMaxLength(100);
            e.Property(x => x.Version).IsRowVersion();
            e.HasOne<EstimateLine>().WithMany().HasForeignKey(x => x.LineId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SupplierBillLine>().WithMany().HasForeignKey(x => x.BillLineId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.SellingPrice).HasPrecision(14, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_part_own_not_bought", "NOT customer_own OR (bill_line_id IS NULL AND selling_price IS NULL)"));
            e.ToTable(t => t.HasCheckConstraint("ck_part_selling_price", "selling_price IS NULL OR selling_price >= 0"));
        });

        b.Entity<SupplierBill>(e =>
        {
            e.ToTable("supplier_bills", t =>
            {
                t.HasCheckConstraint("ck_bill_total", "total >= 0");
                t.HasCheckConstraint("ck_bill_paid", "paid >= 0 AND paid <= total");
            });
            e.HasIndex(x => new { x.SupplierId, x.BillKey }).IsUnique().HasFilter("cancelled_at IS NULL").HasDatabaseName("ux_bill_once_per_supplier");
            e.Property(x => x.CancelReason).HasMaxLength(200);
            e.HasIndex(x => x.JobId);
            e.Property(x => x.BillNo).HasMaxLength(40);
            e.Property(x => x.BillKey).HasMaxLength(40);
            e.Property(x => x.Terms).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Total).HasPrecision(14, 2);
            e.Property(x => x.Paid).HasPrecision(14, 2);
            e.Property(x => x.Version).IsRowVersion();
            e.HasOne(x => x.Supplier).WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<SupplierBillLine>(e =>
        {
            e.ToTable("supplier_bill_lines", t => t.HasCheckConstraint("ck_bill_line_amount", "amount >= 0"));
            e.HasIndex(x => x.LineId);
            e.Property(x => x.Description).HasMaxLength(200);
            e.Property(x => x.Amount).HasPrecision(14, 2);
            e.Property(x => x.Quantity).HasPrecision(14, 4);
            e.HasOne<StockItem>().WithMany().HasForeignKey(x => x.StockItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<SupplierBill>().WithMany(x => x.Lines).HasForeignKey(x => x.BillId).OnDelete(DeleteBehavior.Cascade);
        });

        b.Entity<SupplierPayment>(e =>
        {
            e.ToTable("supplier_payments", t => t.HasCheckConstraint("ck_payment_amount", "amount > 0"));
            e.HasIndex(x => x.BillId);
            e.Property(x => x.Amount).HasPrecision(14, 2);
            e.Property(x => x.Method).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Reference).HasMaxLength(60);
            e.HasOne<SupplierBill>().WithMany().HasForeignKey(x => x.BillId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.ChequeNo).HasMaxLength(20);
            e.Property(x => x.ChequeState).HasConversion<string>().HasMaxLength(12);
            e.HasIndex(x => x.ChequeState);
            e.HasOne<BankAccount>().WithMany().HasForeignKey(x => x.BankAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PaymentCard>().WithMany().HasForeignKey(x => x.CardId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_payment_cheque", "method <> 'Cheque' OR (cheque_no <> '' AND cheque_date IS NOT NULL AND cheque_state IS NOT NULL)"));
        });

        b.Entity<Account>(e =>
        {
            e.HasKey(x => x.Code);
            e.Property(x => x.Code).ValueGeneratedNever();
            e.Property(x => x.Name).HasMaxLength(80);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(12);
            e.HasData(Rules.Ledger.Chart.Select(a => new Account { Code = a.Code, Name = a.Name, Type = a.Type, IsSystem = true }));
        });

        b.Entity<JournalEntry>(e =>
        {
            e.ToTable("journal_entries");
            e.HasIndex(x => new { x.Source, x.SourceId });
            e.HasIndex(x => x.Date);
            e.HasIndex(x => x.JobId);
            e.Property(x => x.Memo).HasMaxLength(200);
            e.Property(x => x.Source).HasMaxLength(30);
        });

        b.Entity<JournalLine>(e =>
        {
            e.ToTable("journal_lines", t => t.HasCheckConstraint("ck_journal_side",
                "debit >= 0 AND credit >= 0 AND (debit = 0) <> (credit = 0)"));
            e.HasIndex(x => x.AccountCode);
            e.HasIndex(x => x.SupplierId);
            e.Property(x => x.Debit).HasPrecision(14, 2);
            e.Property(x => x.Credit).HasPrecision(14, 2);
            e.HasOne<JournalEntry>().WithMany(x => x.Lines).HasForeignKey(x => x.EntryId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountCode).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<BankAccount>().WithMany().HasForeignKey(x => x.BankAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.BankAccountId);
            e.HasOne<PaymentCard>().WithMany().HasForeignKey(x => x.CardId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.CardId);
            // Every line on the Bank account names which bank account it is in, and every credit card line its card.
            e.ToTable(t => t.HasCheckConstraint("ck_journal_bank_account", "account_code <> 1010 OR bank_account_id IS NOT NULL"));
            e.ToTable(t => t.HasCheckConstraint("ck_journal_card", "account_code <> 2160 OR card_id IS NOT NULL"));
        });

        b.Entity<StockItemChange>(e =>
        {
            e.ToTable("stock_item_changes");
            e.HasOne<StockItem>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            // One pending change of the item's details and one pending change of its rate at a time; they are decided apart.
            e.HasIndex(x => x.ItemId, "ix_stock_item_changes_pending_details").IsUnique().HasFilter("state = 'Pending' AND new_cost IS NULL");
            e.HasIndex(x => x.ItemId, "ix_stock_item_changes_pending_rate").IsUnique().HasFilter("state = 'Pending' AND new_cost IS NOT NULL");
            e.Property(x => x.Version).IsRowVersion();
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Unit).HasMaxLength(12);
            e.Property(x => x.Category).HasConversion<string>().HasMaxLength(15);
            e.Property(x => x.State).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.ReorderLevel).HasPrecision(14, 4);
            e.Property(x => x.SellingPrice).HasPrecision(14, 2);
            e.Property(x => x.Reason).HasMaxLength(200);
            e.Property(x => x.DecisionNote).HasMaxLength(200);
        });

        b.Entity<StockItem>(e =>
        {
            e.ToTable("stock_items", t => t.HasCheckConstraint("ck_stock_reorder", "reorder_level >= 0"));
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Unit).HasMaxLength(12);
            e.Property(x => x.Category).HasConversion<string>().HasMaxLength(15);
            e.Property(x => x.ReorderLevel).HasPrecision(14, 4);
            e.Property(x => x.QtyOnHand).HasPrecision(14, 4);
            e.Property(x => x.AvgCost).HasPrecision(14, 4);
            e.Property(x => x.SellingPrice).HasPrecision(14, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_stock_selling_price", "selling_price IS NULL OR selling_price >= 0"));
            e.Property(x => x.Version).IsRowVersion();
        });

        b.Entity<StockMovement>(e =>
        {
            // A rate change moves value only, so it is the one movement with no quantity.
            e.ToTable("stock_movements", t => t.HasCheckConstraint("ck_movement_qty", "quantity <> 0 OR type = 'RateChange'"));
            e.HasIndex(x => x.ItemId);
            e.HasIndex(x => x.JobId);
            e.HasIndex(x => x.At);
            e.Property(x => x.Type).HasConversion<string>().HasMaxLength(15);
            e.Property(x => x.Section).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Quantity).HasPrecision(14, 4);
            e.Property(x => x.UnitCost).HasPrecision(14, 4);
            e.Property(x => x.Value).HasPrecision(14, 2);
            e.Property(x => x.Reference).HasMaxLength(60);
            e.Property(x => x.Note).HasMaxLength(300);
            e.HasOne<StockItem>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<MaterialRequest>(e =>
        {
            e.ToTable("material_requests", t => t.HasCheckConstraint("ck_request_qty", "quantity > 0"));
            e.HasIndex(x => x.State);
            e.Property(x => x.Section).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.State).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Quantity).HasPrecision(14, 4);
            e.Property(x => x.Reason).HasMaxLength(300);
            e.Property(x => x.StoreNote).HasMaxLength(300);
            e.Property(x => x.Version).IsRowVersion();
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<StockItem>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<PaintMachine>(e =>
        {
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.Name).HasMaxLength(60);
            e.Property(x => x.ChargePerGram).HasPrecision(10, 4);
        });

        b.Entity<PaintBase>(e =>
        {
            e.ToTable("paint_bases", t => t.HasCheckConstraint("ck_base_price", "price_per_kg >= 0"));
            e.HasIndex(x => new { x.MachineId, x.Code }).IsUnique();
            e.Property(x => x.Code).HasMaxLength(20);
            e.Property(x => x.Name).HasMaxLength(80);
            e.Property(x => x.Swatch).HasMaxLength(9);
            e.Property(x => x.PricePerKg).HasPrecision(14, 2);
            e.HasOne<PaintMachine>().WithMany().HasForeignKey(x => x.MachineId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.StockItem).WithMany().HasForeignKey(x => x.StockItemId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<PaintFormula>(e =>
        {
            e.HasIndex(x => new { x.MachineId, x.ColourKey, x.Variant }).IsUnique();
            e.Property(x => x.ColourCode).HasMaxLength(40);
            e.Property(x => x.ColourKey).HasMaxLength(40);
            e.Property(x => x.Name).HasMaxLength(100);
            e.Property(x => x.Variant).HasMaxLength(40);
            e.HasOne<PaintMachine>().WithMany().HasForeignKey(x => x.MachineId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<PaintFormulaLine>(e =>
        {
            e.ToTable("paint_formula_lines", t => t.HasCheckConstraint("ck_formula_grams", "grams_per1000 > 0"));
            e.Property(x => x.GramsPer1000).HasPrecision(10, 4);
            e.HasOne<PaintFormula>().WithMany(x => x.Lines).HasForeignKey(x => x.FormulaId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<PaintBase>().WithMany().HasForeignKey(x => x.BaseId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<PaintMix>(e =>
        {
            e.ToTable("paint_mixes", t => t.HasCheckConstraint("ck_mix_grams", "grams > 0"));
            e.HasIndex(x => x.JobId);
            e.Property(x => x.ColourCode).HasMaxLength(40);
            e.Property(x => x.ColourName).HasMaxLength(100);
            e.Property(x => x.Grams).HasPrecision(14, 2);
            e.Property(x => x.BaseCost).HasPrecision(14, 2);
            e.Property(x => x.ChargePerGram).HasPrecision(10, 4);
            e.Property(x => x.MachineCharge).HasPrecision(14, 2);
            e.Property(x => x.Total).HasPrecision(14, 2);
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PaintFormula>().WithMany().HasForeignKey(x => x.FormulaId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<PaintMixLine>(e =>
        {
            e.Property(x => x.Grams).HasPrecision(14, 2);
            e.Property(x => x.PricePerKg).HasPrecision(14, 2);
            e.Property(x => x.Cost).HasPrecision(14, 2);
            e.HasOne<PaintMix>().WithMany(x => x.Lines).HasForeignKey(x => x.MixId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<PaintBase>().WithMany().HasForeignKey(x => x.BaseId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<CostingSheet>(e =>
        {
            e.HasKey(x => x.JobId);
            e.Property(x => x.JobId).ValueGeneratedNever();
            e.Property(x => x.Note).HasMaxLength(1000);
            e.Property(x => x.Version).IsRowVersion();
            e.HasOne<Job>().WithOne().HasForeignKey<CostingSheet>(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<CostSheetRow>(e =>
        {
            e.Property(x => x.Part).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Label).HasMaxLength(60);
            e.Property(x => x.Detail).HasMaxLength(20);
            e.HasOne<StockItem>().WithMany().HasForeignKey(x => x.StockItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.Part, x.SortOrder });
            e.ToTable(t => t.HasCheckConstraint("ck_cost_row_stock", "kind = 'Stock' OR stock_item_id IS NULL"));
            e.HasData(Rules.CostSheetDefaults.Rows());
        });

        b.Entity<CostSheetEntry>(e =>
        {
            e.Property(x => x.Part).HasConversion<string>().HasMaxLength(30);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Terms).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.ColourCode).HasMaxLength(20);
            e.Property(x => x.BillNo).HasMaxLength(40);
            e.Property(x => x.Note).HasMaxLength(100);
            e.Property(x => x.Quantity).HasPrecision(14, 4);
            e.Property(x => x.Amount).HasPrecision(14, 2);
            e.HasIndex(x => x.JobId);
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<CostSheetRow>().WithMany().HasForeignKey(x => x.RowId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<StockItem>().WithMany().HasForeignKey(x => x.StockItemId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Supplier>().WithMany().HasForeignKey(x => x.SupplierId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t =>
            {
                t.HasCheckConstraint("ck_cost_entry_qty", "quantity >= 0");
                t.HasCheckConstraint("ck_cost_entry_amount", "amount IS NULL OR amount > 0");
            });
        });

        b.Entity<RepaintSheet>(e =>
        {
            e.ToTable("repaint_sheets", t => t.HasCheckConstraint("ck_repaint_deduction", "deduction IS NULL OR (deduction >= 0 AND deduction <= material_cost)"));
            e.HasKey(x => x.JobId);
            e.Property(x => x.Note).HasMaxLength(300);
            e.Property(x => x.MaterialCost).HasPrecision(14, 2);
            e.Property(x => x.Deduction).HasPrecision(14, 2);
            e.Property(x => x.Version).IsRowVersion();
            e.HasOne<Job>().WithOne().HasForeignKey<RepaintSheet>(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<WorkerDeduction>(e =>
        {
            e.ToTable("worker_deductions", t => t.HasCheckConstraint("ck_deduction", "amount > 0 AND recovered >= 0 AND recovered <= amount"));
            e.Property(x => x.Amount).HasPrecision(14, 2);
            e.Property(x => x.Recovered).HasPrecision(14, 2);
            e.HasIndex(x => new { x.RepaintJobId, x.EmployeeId }).IsUnique();
            e.HasIndex(x => x.EmployeeId);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.RepaintJobId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<WorkerAdvance>(e =>
        {
            e.ToTable("worker_advances");
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Expense>().WithMany().HasForeignKey(x => x.ExpenseId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.EmployeeId);
            e.HasIndex(x => x.ExpenseId).IsUnique();
            e.Property(x => x.Amount).HasPrecision(14, 2);
            e.Property(x => x.Recovered).HasPrecision(14, 2);
            e.ToTable(t => t.HasCheckConstraint("ck_advance_recovered", "amount > 0 AND recovered >= 0 AND recovered <= amount"));
        });

        b.Entity<SalvageReport>(e =>
        {
            e.ToTable("salvage_reports");
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Estimate>().WithMany().HasForeignKey(x => x.ClaimEstimateId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<JobDocument>().WithMany().HasForeignKey(x => x.SignedDocumentId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.JobId, x.Number }).IsUnique();
            e.HasIndex(x => x.ClaimEstimateId);
            e.Property(x => x.Note).HasMaxLength(300);
            e.HasMany(x => x.Lines).WithOne().HasForeignKey(x => x.ReportId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("ck_salvage_report_signed", "signed_document_id IS NULL OR signed_at IS NOT NULL"));
        });
        b.Entity<SalvageReportLine>(e =>
        {
            e.ToTable("salvage_report_lines");
            e.HasOne<EstimateLine>().WithMany().HasForeignKey(x => x.LineId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.ReportId, x.LineId }).IsUnique();
            e.Property(x => x.Description).HasMaxLength(300);
            e.Property(x => x.Quantity).HasPrecision(12, 4);
            e.ToTable(t => t.HasCheckConstraint("ck_salvage_line_qty", "quantity > 0"));
        });

        b.Entity<SalvageItem>(e =>
        {
            e.ToTable("salvage_items", t =>
            {
                t.HasCheckConstraint("ck_salvage_sale", "(status = 'Sold') = (sale_price IS NOT NULL AND sale_price > 0 AND paid_by IS NOT NULL)");
                t.HasCheckConstraint("ck_salvage_closed", "(status = 'InStock') = (closed_on IS NULL)");
            });
            e.Property(x => x.Description).HasMaxLength(120);
            e.Property(x => x.Note).HasMaxLength(200);
            e.Property(x => x.Buyer).HasMaxLength(100);
            e.Property(x => x.CloseNote).HasMaxLength(200);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.PaidBy).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.SalePrice).HasPrecision(14, 2);
            e.Property(x => x.Version).IsRowVersion();
            e.HasIndex(x => x.Status);
            e.HasIndex(x => x.JobId);
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<EstimateLine>().WithMany().HasForeignKey(x => x.LineId).OnDelete(DeleteBehavior.SetNull);
        });
        b.Entity<PaintPanelCount>(e =>
        {
            e.ToTable("paint_panel_counts", t => t.HasCheckConstraint("ck_paint_panels", "panels >= 0 AND panels <= 10"));
            e.HasKey(x => x.LineId);
            e.Property(x => x.Panels).HasPrecision(5, 2);
            e.HasIndex(x => x.JobId);
            e.HasOne<EstimateLine>().WithMany().HasForeignKey(x => x.LineId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        });
        b.Entity<LabourLine>(e =>
        {
            e.Property(x => x.Section).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Description).HasMaxLength(100);
            e.Property(x => x.Amount).HasPrecision(14, 2);
            e.HasIndex(x => x.JobId);
            e.HasOne<Estimate>().WithMany().HasForeignKey(x => x.ClaimEstimateId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_labour_amount", "amount > 0"));
        });

        b.Entity<WorkerEarning>(e =>
        {
            e.ToTable("worker_earnings", t => t.HasCheckConstraint("ck_earning", "amount >= 0 AND paid >= 0 AND paid <= amount"));
            e.HasIndex(x => new { x.JobId, x.Section, x.EmployeeId }).IsUnique();
            e.HasIndex(x => x.EmployeeId);
            e.Property(x => x.Section).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Amount).HasPrecision(14, 2);
            e.Property(x => x.Paid).HasPrecision(14, 2);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Invoice>(e =>
        {
            e.ToTable("invoices", t => t.HasCheckConstraint("ck_invoice_amounts",
                "total >= 0 AND discount >= 0 AND received >= 0 AND deducted >= 0 AND credited >= 0 AND received + deducted + credited <= total"));
            e.Ignore(x => x.Balance);
            e.HasIndex(x => x.Number).IsUnique();
            // One insurer invoice per claim, one customer bill per job.
            // One main invoice per claim and one main customer bill per job; supplementary invoices come after them.
            e.HasIndex(x => x.ClaimEstimateId).IsUnique().HasFilter("kind = 'Insurer' AND NOT is_supplementary");
            e.HasIndex(x => x.JobId).IsUnique().HasFilter("kind = 'Customer' AND NOT is_supplementary").HasDatabaseName("ix_invoices_one_customer_bill");
            e.Property(x => x.Discount).HasPrecision(14, 2);
            e.HasOne<Estimate>().WithMany().HasForeignKey(x => x.ClaimEstimateId).OnDelete(DeleteBehavior.Restrict);
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(10);
            foreach (var p in new[] { "Total", "Received", "Deducted", "Credited" }) e.Property<decimal>(p).HasPrecision(14, 2);
            e.Property(x => x.PendingOverride).HasMaxLength(200);
            e.Property(x => x.Version).IsRowVersion();
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Insurer>().WithMany().HasForeignKey(x => x.InsurerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Customer>().WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<InvoiceLine>(e =>
        {
            e.Property(x => x.Estimate).HasMaxLength(10);
            e.Property(x => x.Section).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.Description).HasMaxLength(300);
            e.Property(x => x.Amount).HasPrecision(14, 2);
            e.Property(x => x.Report).HasMaxLength(4).HasDefaultValue("");
            e.HasOne<Invoice>().WithMany(x => x.Lines).HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Receipt>(e =>
        {
            e.HasOne<BankAccount>().WithMany().HasForeignKey(x => x.BankAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PaymentCard>().WithMany().HasForeignKey(x => x.CardId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable("receipts", t => t.HasCheckConstraint("ck_receipt_amount", "amount > 0"));
            e.HasIndex(x => x.Number).IsUnique();
            e.HasIndex(x => x.InvoiceId);
            e.HasIndex(x => x.JobId);
            e.HasIndex(x => x.Date);
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.Amount).HasPrecision(14, 2);
            e.Property(x => x.Method).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.ChequeState).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Reference).HasMaxLength(60);
            e.Property(x => x.ChequeNo).HasMaxLength(20);
            e.Property(x => x.ChequeBank).HasMaxLength(60);
            e.Property(x => x.Version).IsRowVersion();
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Invoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<InsurerDeduction>(e =>
        {
            e.ToTable("insurer_deductions", t => t.HasCheckConstraint("ck_deduction_amount", "amount > 0"));
            e.Property(x => x.Amount).HasPrecision(14, 2);
            e.Property(x => x.Reason).HasMaxLength(200);
            e.HasOne<Invoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Invoice>().WithMany().HasForeignKey(x => x.CustomerInvoiceId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<CreditNote>(e =>
        {
            e.ToTable("credit_notes", t => t.HasCheckConstraint("ck_credit_amount", "amount > 0"));
            e.HasIndex(x => x.Number).IsUnique();
            e.Property(x => x.Number).HasMaxLength(20);
            e.Property(x => x.Amount).HasPrecision(14, 2);
            e.Property(x => x.Reason).HasMaxLength(300);
            e.HasOne<Invoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
        });

        b.Entity<Expense>(e =>
        {
            e.HasOne<BankAccount>().WithMany().HasForeignKey(x => x.BankAccountId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<PaymentCard>().WithMany().HasForeignKey(x => x.CardId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable("expenses", t => t.HasCheckConstraint("ck_expense_amount", "amount > 0"));
            e.HasIndex(x => x.Date);
            e.HasIndex(x => x.EmployeeId);
            e.Property(x => x.Kind).HasConversion<string>().HasMaxLength(10);
            e.Property(x => x.Category).HasMaxLength(40);
            e.Property(x => x.PaidTo).HasMaxLength(100);
            e.Property(x => x.Reference).HasMaxLength(60);
            e.Property(x => x.Description).HasMaxLength(200);
            e.Property(x => x.Amount).HasPrecision(14, 2);
            e.HasOne<Employee>().WithMany().HasForeignKey(x => x.EmployeeId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => x.JobId);
            e.Property(x => x.Charge).HasConversion<string>().HasMaxLength(20);
            e.Property(x => x.BillPrice).HasPrecision(14, 2);
            e.HasOne<Job>().WithMany().HasForeignKey(x => x.JobId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<Invoice>().WithMany().HasForeignKey(x => x.InvoiceId).OnDelete(DeleteBehavior.Restrict);
            e.ToTable(t => t.HasCheckConstraint("ck_expense_job_charge",
                "(job_id IS NULL AND charge IS NULL AND bill_price IS NULL) OR (job_id IS NOT NULL AND charge IS NOT NULL AND (charge = 'CostOnly' OR bill_price >= 0))"));
        });

        SnakeCase.Apply(b);
    }
}

internal static class SnakeCase
{
    public static void Apply(ModelBuilder b)
    {
        foreach (var entity in b.Model.GetEntityTypes())
        {
            if (entity.GetTableName() is { } table && !table.Contains('_') && table != table.ToLowerInvariant())
                entity.SetTableName(Convert(table));
            foreach (var p in entity.GetProperties())
            {
                if (p.Name == nameof(Job.Version)) continue; // mapped to the xmin system column
                p.SetColumnName(Convert(p.GetColumnName(StoreObjectIdentifier.Table(entity.GetTableName()!, null)) ?? p.Name));
            }
            foreach (var k in entity.GetKeys()) k.SetName(Convert(k.GetName() ?? ""));
            foreach (var fk in entity.GetForeignKeys()) fk.SetConstraintName(Convert(fk.GetConstraintName() ?? ""));
            foreach (var ix in entity.GetIndexes())
                if (ix.GetDatabaseName() is { } n && !n.StartsWith("ux_")) ix.SetDatabaseName(Convert(n));
        }
    }

    public static string Convert(string name)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            var c = name[i];
            if (char.IsUpper(c) && i > 0 && name[i - 1] != '_' && (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1]))))
                sb.Append('_');
            sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }
}
