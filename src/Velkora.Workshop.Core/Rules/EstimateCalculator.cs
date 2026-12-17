using Velkora.Workshop.Core.Domain;

namespace Velkora.Workshop.Core.Rules;

public enum LineState
{
    /// <summary>No locked revision covers this line yet.</summary>
    NotAssessed = 0,
    Approved = 1,
    /// <summary>DR, or a part still waiting for its approved price.</summary>
    Pending = 2,
    /// <summary>US, NN or deleted. Nothing allowed.</summary>
    NotAllowed = 3,
    /// <summary>Paid through a group amount.</summary>
    InGroup = 4,
    /// <summary>Marked DR or TR and moved to the DR supplementary. Counted there, not here.</summary>
    MovedToDr = 5,
}

public static class LineStates
{
    /// <summary>Nothing more happens to this line on its own estimate: not allowed, or moved to the DR supplementary.</summary>
    public static bool IsOut(this LineState s) => s is LineState.NotAllowed or LineState.MovedToDr;
}

/// <summary>
/// Customer is the owner's account share the customer is billed for. Waived is the part of it the garage bears for him
/// (the front desk ticked it): it still shows on his bill and comes off again as a discount.
/// </summary>
public sealed record LineOutcome(
    long LineId, int LineNo, Section Section, Section EffectiveSection, string Description,
    decimal EstimateAmount, LineState State, AssessorCode? Code, decimal Insurer, decimal Customer, string? Group, decimal Waived = 0m);

public sealed record GroupOutcome(string Label, Section Section, decimal Amount, IReadOnlyList<int> LineNos);

public sealed record EstimateSummary(
    int? RevisionNo,
    decimal EstimateTotal,
    decimal InsurerTotal,
    decimal CustomerTotal,
    IReadOnlyDictionary<Section, decimal> InsurerBySection,
    int PendingLines,
    IReadOnlyList<LineOutcome> Lines,
    IReadOnlyList<GroupOutcome> Groups)
{
    /// <summary>Owner's account shares the garage bears for the customer.</summary>
    public decimal CustomerWaived => Lines.Sum(l => l.Waived);
}

/// <summary>
/// What the customer pays for one spare part on work he pays for himself (no insurance claim): the price the garage typed when
/// it bought the part, or nothing when he brought the part himself and only the fitting is charged.
/// </summary>
public sealed record PartPrice(decimal? SellingPrice, bool CustomerOwn);

/// <summary>
/// The only place approved amounts are worked out. Screens, invoices and reports all call this.
/// </summary>
public static class EstimateCalculator
{
    /// <summary>
    /// The customer's own work priced the traditional way: a spare part is charged at the price the garage set when it bought
    /// it, or not at all when the customer brought it. A part not bought yet stays at the estimate, the price he agreed to.
    /// Only for estimates on the customer's bill; an insurance claim is priced by the assessor.
    /// </summary>
    public static EstimateSummary WithPartPrices(EstimateSummary s, IReadOnlyDictionary<long, PartPrice> prices)
    {
        if (prices.Count == 0) return s;
        var lines = s.Lines.Select(l =>
        {
            if (l.EffectiveSection != Section.Parts || l.State != LineState.Approved || !prices.TryGetValue(l.LineId, out var p)) return l;
            var amount = p.CustomerOwn ? 0m : p.SellingPrice is { } sp ? Money.Round(sp) : l.Customer;
            return l with { Customer = amount, Insurer = 0m, Waived = 0m };
        }).ToList();
        return s with { Lines = lines, CustomerTotal = lines.Sum(l => l.Customer) };
    }

    public static EstimateSummary Summarise(IEnumerable<EstimateLine> lines, Revision? latestLocked, decimal defaultCustomerPercent, bool paidByCustomer = false)
    {
        var ordered = lines.OrderBy(l => l.LineNo).ToList();
        if (paidByCustomer)
        {
            // Customer's own work: no assessor, the customer pays every line at the garage's price.
            var own = ordered.Select(l => new LineOutcome(l.Id, l.LineNo, l.Section, l.Section, l.Description, Money.Round(l.Amount),
                LineState.Approved, null, 0m, Money.Round(l.Amount), null)).ToList();
            return new EstimateSummary(null, own.Sum(o => o.EstimateAmount), 0m, own.Sum(o => o.Customer),
                Enum.GetValues<Section>().ToDictionary(s => s, _ => 0m), 0, own, []);
        }
        var decisions = latestLocked?.Decisions.ToDictionary(d => d.LineId) ?? new Dictionary<long, RevisionDecision>();
        var groupAmounts = latestLocked?.Groups.ToDictionary(g => g.Label, g => Money.Round(g.AllowedAmount)) ?? new Dictionary<string, decimal>();

        var outcomes = new List<LineOutcome>();
        foreach (var line in ordered)
        {
            if (line.MovedToDr)
            {
                outcomes.Add(new(line.Id, line.LineNo, line.Section, line.Section, line.Description, line.Amount,
                    LineState.MovedToDr, decisions.TryGetValue(line.Id, out var md) ? md.Code : null, 0m, 0m, null));
                continue;
            }
            if (!decisions.TryGetValue(line.Id, out var d))
            {
                outcomes.Add(new(line.Id, line.LineNo, line.Section, line.Section, line.Description, line.Amount,
                    LineState.NotAssessed, null, 0m, 0m, null));
                continue;
            }

            var section = d.MovedToSection ?? line.Section;
            var (state, insurer, customer) = d.Code switch
            {
                AssessorCode.Allowed when d.AllowedAmount is null => (LineState.Pending, 0m, 0m),
                AssessorCode.Allowed => (LineState.Approved, Money.Round(d.AllowedAmount.Value), 0m),
                // A spare part on owner's account is still quoted and priced by the assessor; the customer's share is of that price.
                AssessorCode.OwnersAccount when d.AllowedAmount is null && section == Section.Parts => (LineState.Pending, 0m, 0m),
                AssessorCode.OwnersAccount => SplitOa(d.AllowedAmount ?? line.Amount, d.CustomerPercent ?? defaultCustomerPercent),
                AssessorCode.DismantleReport or AssessorCode.TestRun => (LineState.Pending, 0m, 0m),
                AssessorCode.Grouped or AssessorCode.Ref => (LineState.InGroup, 0m, 0m),
                _ => (LineState.NotAllowed, 0m, 0m),
            };
            string? group = d.Code switch
            {
                AssessorCode.Grouped => d.GroupLabel,
                AssessorCode.Ref => GroupOfLine(d.RefLineNo, ordered, decisions),
                _ => null,
            };
            outcomes.Add(new(line.Id, line.LineNo, line.Section, section, line.Description, line.Amount,
                state, d.Code, insurer, customer, group, d.Code == AssessorCode.OwnersAccount && d.GarageBears ? customer : 0m));
        }

        var groups = outcomes
            .Where(o => o.Code == AssessorCode.Grouped && o.Group is not null)
            .GroupBy(o => o.Group!)
            .Select(g =>
            {
                var first = g.OrderBy(o => o.LineNo).First();
                var nos = outcomes.Where(o => o.Group == g.Key).Select(o => o.LineNo).OrderBy(n => n).ToList();
                return new GroupOutcome(g.Key, first.EffectiveSection, groupAmounts.GetValueOrDefault(g.Key), nos);
            })
            .OrderBy(g => g.LineNos[0])
            .ToList();

        var bySection = Enum.GetValues<Section>().ToDictionary(s => s, _ => 0m);
        foreach (var o in outcomes) bySection[o.EffectiveSection] += o.Insurer;
        foreach (var g in groups) bySection[g.Section] += g.Amount;

        return new EstimateSummary(
            latestLocked?.RevisionNo,
            ordered.Where(l => !l.MovedToDr).Sum(l => Money.Round(l.Amount)),
            bySection.Values.Sum(),
            outcomes.Sum(o => o.Customer),
            bySection,
            outcomes.Count(o => o.State is LineState.Pending or LineState.NotAssessed),
            outcomes,
            groups);
    }

    private static (LineState, decimal, decimal) SplitOa(decimal allowed, decimal customerPercent)
    {
        var whole = Money.Round(allowed);
        var customer = Money.Share(whole, Math.Clamp(customerPercent, 0m, 100m));
        return (LineState.Approved, whole - customer, customer);
    }

    private static string? GroupOfLine(int? lineNo, List<EstimateLine> lines, Dictionary<long, RevisionDecision> decisions)
    {
        var target = lines.FirstOrDefault(l => l.LineNo == lineNo);
        if (target is null || !decisions.TryGetValue(target.Id, out var td)) return null;
        return td.Code == AssessorCode.Grouped ? td.GroupLabel : null;
    }

    /// <summary>Checks a revision before it is locked. Returns problems as (field, message).</summary>
    public static List<(string Field, string Message)> Validate(IReadOnlyList<EstimateLine> lines, Revision revision)
    {
        var errors = new List<(string, string)>();
        var byId = lines.ToDictionary(l => l.Id);
        var decisions = revision.Decisions;

        foreach (var line in lines)
            if (decisions.All(d => d.LineId != line.Id))
                errors.Add(($"line.{line.LineNo}", $"Line {line.LineNo} has no assessor decision."));

        var labels = revision.Groups.Select(g => g.Label).ToList();
        if (labels.Count != labels.Distinct(StringComparer.Ordinal).Count())
            errors.Add(("groups", "Two groups have the same name."));
        foreach (var g in revision.Groups)
        {
            if (g.AllowedAmount < 0) errors.Add(($"group.{g.Label}", $"Group {g.Label} amount can't be negative."));
            if (decisions.All(d => !(d.Code == AssessorCode.Grouped && d.GroupLabel == g.Label)))
                errors.Add(($"group.{g.Label}", $"Group {g.Label} has no lines."));
        }

        foreach (var d in decisions)
        {
            if (!byId.TryGetValue(d.LineId, out var line))
            {
                errors.Add(("decisions", "A decision points to a line that is not on this estimate."));
                continue;
            }
            var f = $"line.{line.LineNo}";
            if (d.AllowedAmount < 0) errors.Add((f, $"Line {line.LineNo}: amount can't be negative."));
            switch (d.Code)
            {
                case AssessorCode.Allowed when d.AllowedAmount is null && line.Section != Section.Parts:
                    errors.Add((f, $"Line {line.LineNo}: enter the allowed amount."));
                    break;
                case AssessorCode.OwnersAccount when d.CustomerPercent is < 0 or > 100:
                    errors.Add((f, $"Line {line.LineNo}: customer share must be between 0 and 100%."));
                    break;
                case AssessorCode.Grouped when string.IsNullOrWhiteSpace(d.GroupLabel) || !labels.Contains(d.GroupLabel):
                    errors.Add((f, $"Line {line.LineNo}: choose a group that has an amount."));
                    break;
                case AssessorCode.Ref:
                    var target = lines.FirstOrDefault(l => l.LineNo == d.RefLineNo);
                    var td = target is null ? null : decisions.FirstOrDefault(x => x.LineId == target.Id);
                    if (td is null || td.Code != AssessorCode.Grouped)
                        errors.Add((f, $"Line {line.LineNo}: ref must point to a line that is in a group."));
                    break;
            }
            if (d.MovedToSection is not null && d.Code is not (AssessorCode.Allowed or AssessorCode.OwnersAccount))
                errors.Add((f, $"Line {line.LineNo}: only an approved line can move to another section."));
            if (d.MovedToSection is not null && d.MovedToSection != line.Section && line.Section != Section.Parts)
                errors.Add((f, $"Line {line.LineNo}: only spare parts can be moved to another section."));
        }
        return errors;
    }
}
