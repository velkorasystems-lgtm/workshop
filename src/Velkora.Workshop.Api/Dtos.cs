using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Services;

namespace Velkora.Workshop.Api;

// What the API sends back. Entities are never returned directly, so nothing private (like password hashes) leaks.

public sealed record SignInBody(string? Username, string? Password, bool KeepSignedIn = false);
public sealed record VersionBody(uint Version);
public sealed record DepositBody(uint Version, long? BankAccountId = null);
public sealed record DateBody(DateOnly? Date = null);
public sealed record NameBody(string? Name);
public sealed record ActiveBody(bool Active);

public sealed record MeDto(long Id, string DisplayName, string Role, IReadOnlyList<string> Permissions, string GarageName);

public sealed record CustomerDto(long Id, string Name, string Phone, string Address);
public sealed record VehicleDto(long Id, string Province, string PlateNo, string Make, string Model, BodyType BodyType);
public sealed record InsurerDto(long Id, string Name, bool IsActive, string Address);
public sealed record PanelDto(string PanelId, PanelWork Work);

public sealed record JobDto(
    long Id, uint Version, string JobNo, JobType JobType, JobStatus Status, BodyType BodyType,
    CustomerDto Customer, VehicleDto Vehicle, InsurerDto? Insurer,
    string ClaimNo, string PolicyNo, DateOnly? AccidentDate, DateTimeOffset VehicleInAt, int? MileageIn, string Notes,
    bool WorkAllowedBeforeApproval, string WorkAllowedBy, string WorkAllowedHow, DateTimeOffset? WorkAllowedAt,
    DateTimeOffset? WorkRequestedAt, string? WorkRequestedBy,
    IReadOnlyList<EstimateCard> Estimates, JobTotals Totals, IReadOnlyList<PanelDto> Panels, int PaintedPanels, DateTimeOffset CreatedAt,
    DateOnly? PromisedOn, long? AdvisorId, string? AdvisorName, string AssessorName,
    IReadOnlyList<JobStep> Steps, int WorkDone, Stage Stage, int Documents, int PartLines, int Sections,
    JobLink? RepaintOf, IReadOnlyList<RepaintLink> Repaints, int TouchUps, IReadOnlyList<JobCategory> Categories, DateTimeOffset? InventorySheetAt,
    string BillTo, string AgentName, decimal? AgentCommission);

public sealed record LineDto(long Id, int LineNo, Section Section, string Description, PartBasis Basis, decimal Quantity, decimal Amount, bool Locked, string PanelId, PanelWork? PanelWork, string Report, bool MovedToDr, long? SourceLineId, uint Version);
public sealed record DecisionDto(long LineId, AssessorCode Code, PartBasis Basis, decimal? AllowedAmount, Section? MovedToSection,
    string? GroupLabel, int? RefLineNo, decimal? CustomerPercent, string Remark, bool GarageBears = false);
public sealed record GroupDto(string Label, decimal AllowedAmount);
public sealed record RevisionDto(long Id, uint Version, int RevisionNo, DateOnly VisitDate, string AssessorName, string Pen, string Notes,
    bool IsLocked, DateTimeOffset? LockedAt, IReadOnlyList<DecisionDto> Decisions, IReadOnlyList<GroupDto> Groups);
public sealed record EstimateDto(long Id, long JobId, uint Version, string Label, string EstimateNo, IReadOnlyList<LineDto> Lines,
    IReadOnlyList<RevisionDto> Revisions, long? OpenRevisionId, EstimateSummary Summary, decimal DefaultCustomerPercent, bool PaidByCustomer,
    bool IsClaim, long? ClaimEstimateId, long? InsurerId, string ClaimNo, string PolicyNo, DateOnly? AccidentDate, long? AdvisorId, bool IsDr);

public sealed record DeleteJobBody(string? Reason);

public sealed record AdvisorBody(long? AdvisorId);

public sealed record UserDto(long Id, string Username, string DisplayName, Role Role, bool IsActive, long? EmployeeId,
    IReadOnlyList<string>? Added = null, IReadOnlyList<string>? Removed = null, IReadOnlyList<string>? Effective = null, bool IsSupport = false);
public sealed record PasswordBody(string? Password);
public sealed record OwnPasswordBody(string? Current, string? Password);
public sealed record ProfileDto(string Name, string Address, string Phones, string Email, string RegistrationNo, decimal DefaultCustomerPercent, decimal TargetMarginPercent,
    string SignInTagline, string SignInServices, string BankAccountName, string BankAccountNo, string BankName, string BankBranch,
    string LetterSignatory, string LetterSignatoryTitle, string JobNoPrefix, long NextJobNo, decimal PettyCashFloat,
    string QuoteName, string QuoteAddress, string QuotePhone, string QuoteEmail, string QuoteRegNo, string QuoteFooter, long NextQuoteNo,
    bool TechnicianLogins, bool FinishPhotosBeforeInvoice, decimal PaintRatePerPanel);

public sealed record InvoiceDto(long Id, uint Version, string Number, InvoiceKind Kind, DateOnly Date, string Status,
    long JobId, string JobNo, string Province, string PlateNo, string Vehicle, string BillTo, string BillToLine2, string ClaimNo,
    decimal Total, decimal Received, decimal Deducted, decimal Credited, decimal Balance, string PendingOverride,
    IReadOnlyList<InvoiceLineView> Lines, IReadOnlyList<NamedAmount> ByEstimate, decimal CustomerShare, string CustomerName,
    long? OtherInvoiceId, string? OtherInvoiceNumber, decimal? OtherInvoiceTotal, IReadOnlyList<ReceiptView> Receipts,
    IReadOnlyList<DatedAmount> Deductions, IReadOnlyList<DatedAmount> CreditNotes, GarageDto Garage,
    string CustomerPhone, string CustomerAddress, string Make, string Model, DateTimeOffset IssuedAt,
    decimal Discount, decimal Gross, decimal AboveApproved);
public sealed record NamedAmount(string Name, decimal Amount);
public sealed record DatedAmount(string? Number, DateOnly Date, decimal Amount, string Reason);
public sealed record GarageDto(string Name, string Address, string Phones, string Email, string RegistrationNo);
public sealed record ProfitDto(Period Period, decimal NetProfit, decimal Sales, int JobsInvoiced, decimal PartsMargin, decimal PartsSold, decimal Deductions, int DeductionCount,
    IReadOnlyList<MoneyLine> Lines, decimal GrossFromJobs, IReadOnlyList<NamedAmount> Months, IReadOnlyList<TypeRow> ByType, IReadOnlyList<InsurerRow> ByInsurer);
public sealed record TypeRow(string Type, int Jobs, decimal Gross);
public sealed record InsurerRow(string Insurer, int Jobs, decimal MarginPercent);

public static class Map
{
    public static InvoiceDto Invoice(InvoiceView v) => new(v.Id, v.Version, v.Number, v.Kind, v.Date, v.Status, v.JobId, v.JobNo, v.Province, v.PlateNo, v.Vehicle,
        v.BillTo, v.BillToLine2, v.ClaimNo, v.Total, v.Received, v.Deducted, v.Credited, v.Balance, v.PendingOverride, v.Lines,
        v.ByEstimate.Select(x => new NamedAmount(x.Label, x.Amount)).ToList(), v.CustomerShare, v.CustomerName, v.OtherInvoiceId, v.OtherInvoiceNumber, v.OtherInvoiceTotal,
        v.Receipts, v.Deductions.Select(d => new DatedAmount(null, d.Date, d.Amount, d.Reason)).ToList(),
        v.CreditNotes.Select(c => new DatedAmount(c.Number, c.Date, c.Amount, c.Reason)).ToList(),
        new GarageDto(v.Garage.Name, v.Garage.Address, v.Garage.Phones, v.Garage.Email, v.Garage.RegistrationNo),
        v.CustomerPhone, v.CustomerAddress, v.Make, v.Model, v.IssuedAt, v.Discount, v.Gross, v.AboveApproved);

    public static ProfitDto Profit(ProfitView p) => new(p.Period, p.NetProfit, p.Sales, p.JobsInvoiced, p.PartsMargin, p.PartsSold, p.Deductions, p.DeductionCount,
        p.Lines, p.GrossFromJobs, p.Months.Select(m => new NamedAmount(m.Month, m.Net)).ToList(),
        p.ByType.Select(t => new TypeRow(t.Type, t.Jobs, t.Gross)).ToList(), p.ByInsurer.Select(i => new InsurerRow(i.Insurer, i.Jobs, i.MarginPercent)).ToList());

    public static JobDto Job(JobDetail d)
    {
        var j = d.Job;
        return new JobDto(j.Id, j.Version, j.JobNo, j.JobType, j.Status, j.BodyType,
            new CustomerDto(j.Customer!.Id, j.Customer.Name, j.Customer.Phone, j.Customer.Address),
            new VehicleDto(j.Vehicle!.Id, j.Vehicle.Province, j.Vehicle.PlateNo, j.Vehicle.Make, j.Vehicle.Model, j.Vehicle.BodyType),
            j.Insurer is null ? null : new InsurerDto(j.Insurer.Id, j.Insurer.Name, j.Insurer.IsActive, j.Insurer.Address),
            j.ClaimNo, j.PolicyNo, j.AccidentDate, j.VehicleInAt, j.MileageIn, j.Notes,
            j.WorkAllowedBeforeApproval, j.WorkAllowedBy, j.WorkAllowedHow, j.WorkAllowedAt,
            j.WorkRequestedAt, d.WorkRequestedBy,
            d.Estimates, d.Totals, j.Panels.OrderBy(p => p.PanelId).Select(p => new PanelDto(p.PanelId, p.Work)).ToList(), d.PaintedPanels, j.CreatedAt,
            j.PromisedOn, j.AdvisorId, d.AdvisorName, j.AssessorName, d.Steps, d.WorkDone, d.Stage, d.Documents, d.PartLines, d.Sections,
            d.RepaintOf, d.Repaints, d.TouchUps, JobCategories.List(j.Categories), d.InventorySheetAt,
            j.BillTo, j.AgentName, d.SeesMoney ? j.AgentCommission : null);
    }

    public static EstimateDto Estimate(EstimateView v, decimal defaultPercent)
    {
        var locked = v.LockedLineIds.ToHashSet();
        return new EstimateDto(v.Estimate.Id, v.Estimate.JobId, v.Estimate.Version, v.Estimate.Label, v.Estimate.EstimateNo,
            v.Lines.Select(l => new LineDto(l.Id, l.LineNo, l.Section, l.Description, l.Basis, l.Quantity, l.Amount, locked.Contains(l.Id), l.PanelId, l.PanelWork,
                EstimateService.ReportOf(v.Estimate, l.Id), l.MovedToDr, l.SourceLineId, l.Version)).ToList(),
            v.Revisions.Select(Revision).ToList(), v.OpenRevisionId, v.Summary, defaultPercent, v.Estimate.PaidByCustomer,
            v.Estimate.IsClaim, v.Estimate.ClaimEstimateId, v.Estimate.InsurerId, v.Estimate.ClaimNo, v.Estimate.PolicyNo, v.Estimate.AccidentDate, v.Estimate.AdvisorId, v.Estimate.IsDr);
    }

    public static RevisionDto Revision(Revision r) => new(r.Id, r.Version, r.RevisionNo, r.VisitDate, r.AssessorName, r.Pen, r.Notes, r.IsLocked, r.LockedAt,
        r.Decisions.Select(d => new DecisionDto(d.LineId, d.Code, d.Basis, d.AllowedAmount, d.MovedToSection, d.GroupLabel, d.RefLineNo, d.CustomerPercent, d.Remark, d.GarageBears)).ToList(),
        r.Groups.OrderBy(g => g.Label).Select(g => new GroupDto(g.Label, g.AllowedAmount)).ToList());

    public static ProfileDto Profile(GarageProfile p, long nextJobNo, long nextQuoteNo) => new(p.Name, p.Address, p.Phones, p.Email, p.RegistrationNo, p.DefaultCustomerPercent, p.TargetMarginPercent, p.SignInTagline, p.SignInServices,
        p.BankAccountName, p.BankAccountNo, p.BankName, p.BankBranch, p.LetterSignatory, p.LetterSignatoryTitle, JobNumbers.PrefixOf(p), nextJobNo, p.PettyCashFloat,
        p.QuoteName, p.QuoteAddress, p.QuotePhone, p.QuoteEmail, p.QuoteRegNo, p.QuoteFooter, nextQuoteNo,
        p.TechnicianLogins, p.FinishPhotosBeforeInvoice, p.PaintRatePerPanel);
}

public sealed record SectionsBody(IReadOnlyList<WorkSection> Sections);
public sealed record TickBody(string? Key, bool Done);
public sealed record QuotesBody(IReadOnlyList<QuoteInput> Quotes);
public sealed record VersionNoteBody(uint Version, string? Note);
public sealed record PricesBody(IReadOnlyList<BasePrice> Prices);
public sealed record NoteBody(string? Note);
public sealed record RepaintBody(string? Note, IReadOnlyList<string>? Panels);
public sealed record MoveBody(uint Version, SectionStatus Status);
public sealed record StaffLinkBody(long? EmployeeId);
public sealed record EmployeeDto(long Id, string Name, Trade Trade, string Phone, bool IsActive);
public sealed record PanelRateDto(string PanelType, string Name, decimal PaintRate, decimal TouchUpRate);
public sealed record LogoBody(string? Base64, int? Slot = null);

public sealed record ReasonBody(string? Reason);
public sealed record NamesBody(IReadOnlyList<string> Names);
public sealed record ConfirmBody(long Id, string? Sha256);
public sealed record InventoryDto(long Id, uint Version, string FuelLevel, int? Mileage, string Remarks, DateTimeOffset CheckedAt,
    IReadOnlyList<InventoryLineInput> Lines);

public sealed record OpeningBody(IReadOnlyList<Velkora.Workshop.Core.Services.OpeningLine>? Lines);
public sealed record LetterBody(string? Kind, IReadOnlyList<string>? Parts);
public sealed record RateBody(decimal UnitCost, string? Reason);
