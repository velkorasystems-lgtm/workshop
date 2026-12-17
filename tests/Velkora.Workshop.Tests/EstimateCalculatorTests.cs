using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Tests;

/// <summary>The Toyota Raize example from the proposal, revision 2 of the main estimate.</summary>
public class EstimateCalculatorTests
{
    private static long _id;
    private static EstimateLine L(int no, Section s, string d, decimal amount, PartBasis b = PartBasis.None) =>
        new() { Id = ++_id, LineNo = no, Section = s, Description = d, Amount = amount, Basis = b };

    private static RevisionDecision D(EstimateLine l, AssessorCode c, decimal? amount = null, string? group = null, int? refNo = null,
        Section? moved = null, decimal? pct = null) =>
        new() { LineId = l.Id, Code = c, AllowedAmount = amount, GroupLabel = group, RefLineNo = refNo, MovedToSection = moved, CustomerPercent = pct };

    private static (List<EstimateLine> lines, Revision rev) Raize()
    {
        var bumper = L(1, Section.Parts, "F/Bumper", 45000, PartBasis.RC);
        var fog = L(4, Section.Parts, "Fog lamp LH", 9000, PartBasis.RC);
        var head = L(6, Section.Parts, "Head lamp LH", 60000, PartBasis.RC);
        var bonnet = L(8, Section.Parts, "Bonnet", 38000, PartBasis.RC);
        var radiator = L(10, Section.Parts, "Radiator", 30000, PartBasis.RC);
        var cowl = L(11, Section.Parts, "Fog lamp cowl LH", 7000, PartBasis.RC);
        var grill = L(12, Section.Parts, "Lower grill", 16000, PartBasis.AP);
        var rainPost = L(14, Section.Parts, "Rain post member bar", 12000, PartBasis.RC);
        var clips = L(22, Section.Misc, "Bumper clips", 2000);
        var tape = L(23, Section.Misc, "Double tape", 2000);
        var rr31 = L(31, Section.RemoveRefit, "Remove and refit 31 to 38", 12800);
        var rr46 = L(46, Section.RemoveRefit, "Remove and refit 46 to 52", 6200);
        var apost = L(53, Section.Repair, "A post LH", 18000);
        var fender = L(54, Section.Repair, "Fender mounting", 15000);
        var mount = L(55, Section.Repair, "Head lamp mount panel", 15000);
        var bench = L(56, Section.Repair, "Car-o-liner bench", 18000);
        var paint = L(58, Section.Paint, "F/Bumper, bonnet, hinge, fender LH", 54000);
        var paintA = L(62, Section.Paint, "A post LH", 12500);
        var lines = new List<EstimateLine> { bumper, fog, head, bonnet, radiator, cowl, grill, rainPost, clips, tape, rr31, rr46, apost, fender, mount, bench, paint, paintA };

        var rev = new Revision
        {
            RevisionNo = 2, IsLocked = true,
            Groups = [new() { Label = "A", AllowedAmount = 9400 }, new() { Label = "B", AllowedAmount = 12000 }, new() { Label = "C", AllowedAmount = 51000 }],
            Decisions =
            [
                D(bumper, AssessorCode.Allowed, 38000), D(fog, AssessorCode.UseSame), D(head, AssessorCode.Allowed, 52000),
                D(bonnet, AssessorCode.Allowed, 6500, moved: Section.Repair), D(radiator, AssessorCode.UseSame),
                D(cowl, AssessorCode.Allowed, 6000), D(grill, AssessorCode.Allowed, 14000),
                D(rainPost, AssessorCode.Allowed, 4800, moved: Section.Repair),
                D(clips, AssessorCode.OwnersAccount, pct: 50), D(tape, AssessorCode.OwnersAccount, pct: 50),
                D(rr31, AssessorCode.Grouped, group: "A"), D(rr46, AssessorCode.Ref, refNo: 31),
                D(apost, AssessorCode.Deleted), D(fender, AssessorCode.Grouped, group: "B"), D(mount, AssessorCode.Grouped, group: "B"),
                D(bench, AssessorCode.Deleted), D(paint, AssessorCode.Grouped, group: "C"), D(paintA, AssessorCode.Deleted),
            ],
        };
        return (lines, rev);
    }

    [Fact]
    public void Raize_revision_two_matches_the_proposal_figures()
    {
        var (lines, rev) = Raize();
        var s = EstimateCalculator.Summarise(lines, rev, 50m);

        Assert.Equal(110000m, s.InsurerBySection[Section.Parts]);
        Assert.Equal(2000m, s.InsurerBySection[Section.Misc]);
        Assert.Equal(9400m, s.InsurerBySection[Section.RemoveRefit]);
        Assert.Equal(23300m, s.InsurerBySection[Section.Repair]);
        Assert.Equal(51000m, s.InsurerBySection[Section.Paint]);
        Assert.Equal(195700m, s.InsurerTotal);
        Assert.Equal(2000m, s.CustomerTotal);
        Assert.Equal(0, s.PendingLines);
        Assert.Empty(EstimateCalculator.Validate(lines, rev));
    }

    [Fact]
    public void Section_breakdown_adds_up_to_the_insurer_total()
    {
        var (lines, rev) = Raize();
        var s = EstimateCalculator.Summarise(lines, rev, 50m);
        Assert.Equal(s.InsurerTotal, s.InsurerBySection.Values.Sum());
        Assert.Equal(s.InsurerTotal, s.Lines.Sum(l => l.Insurer) + s.Groups.Sum(g => g.Amount));
    }

    [Fact]
    public void Ref_line_belongs_to_the_group_of_the_line_it_points_to()
    {
        var (lines, rev) = Raize();
        var s = EstimateCalculator.Summarise(lines, rev, 50m);
        Assert.Equal("A", s.Lines.Single(l => l.LineNo == 46).Group);
        Assert.Equal([31, 46], s.Groups.Single(g => g.Label == "A").LineNos);
    }

    [Fact]
    public void Dismantle_and_report_and_parts_without_price_are_pending()
    {
        var bumper = L(1, Section.Parts, "F/Bumper", 45000, PartBasis.RC);
        var fog = L(4, Section.Parts, "Fog lamp", 9000, PartBasis.RC);
        var rev = new Revision { IsLocked = true, Decisions = [D(bumper, AssessorCode.Allowed), D(fog, AssessorCode.DismantleReport)] };
        var s = EstimateCalculator.Summarise([bumper, fog], rev, 50m);
        Assert.Equal(2, s.PendingLines);
        Assert.Equal(0m, s.InsurerTotal);
    }

    [Fact]
    public void Lines_added_after_the_last_revision_are_not_assessed()
    {
        var a = L(1, Section.Repair, "Bonnet", 6000);
        var b = L(2, Section.Repair, "Radiator support", 6000);
        var rev = new Revision { IsLocked = true, Decisions = [D(a, AssessorCode.Allowed, 5000)] };
        var s = EstimateCalculator.Summarise([a, b], rev, 50m);
        Assert.Equal(LineState.NotAssessed, s.Lines.Single(l => l.LineNo == 2).State);
        Assert.Equal(1, s.PendingLines);
        Assert.Equal(5000m, s.InsurerTotal);
    }

    [Theory]
    [InlineData(2000, 50, 1000, 1000)]
    [InlineData(1001, 50, 500.50, 500.50)]
    [InlineData(0.05, 50, 0.02, 0.03)]
    [InlineData(999.99, 33.33, 666.69, 333.30)]
    [InlineData(1500, 0, 1500, 0)]
    [InlineData(1500, 100, 0, 1500)]
    public void Owners_account_split_always_adds_up(decimal amount, decimal pct, decimal insurer, decimal customer)
    {
        var l = L(1, Section.Misc, "Clips", amount);
        var rev = new Revision { IsLocked = true, Decisions = [D(l, AssessorCode.OwnersAccount, pct: pct)] };
        var s = EstimateCalculator.Summarise([l], rev, 50m);
        Assert.Equal(insurer, s.InsurerTotal);
        Assert.Equal(customer, s.CustomerTotal);
        Assert.Equal(Money.Round(amount), s.InsurerTotal + s.CustomerTotal);
    }

    [Fact]
    public void No_revision_means_nothing_is_approved_yet()
    {
        var (lines, _) = Raize();
        var s = EstimateCalculator.Summarise(lines, null, 50m);
        Assert.Equal(0m, s.InsurerTotal);
        Assert.Equal(lines.Count, s.PendingLines);
        Assert.Equal(lines.Sum(l => l.Amount), s.EstimateTotal);
    }

    [Fact]
    public void Validate_catches_missing_decisions_bad_groups_and_refs()
    {
        var a = L(1, Section.RemoveRefit, "R and R", 5000);
        var b = L(2, Section.RemoveRefit, "R and R", 5000);
        var c = L(3, Section.Repair, "Bonnet", 6000);
        var d = L(4, Section.Repair, "Fender", 6000);
        var rev = new Revision
        {
            Groups = [new() { Label = "A", AllowedAmount = 4000 }, new() { Label = "Z", AllowedAmount = 100 }],
            Decisions = [D(a, AssessorCode.Grouped, group: "B"), D(b, AssessorCode.Ref, refNo: 3), D(c, AssessorCode.Allowed)],
        };
        var errors = EstimateCalculator.Validate([a, b, c, d], rev).Select(e => e.Message).ToList();
        Assert.Contains(errors, e => e.Contains("Line 4 has no assessor decision"));
        Assert.Contains(errors, e => e.Contains("Line 1: choose a group"));
        Assert.Contains(errors, e => e.Contains("Line 2: ref must point"));
        Assert.Contains(errors, e => e.Contains("Line 3: enter the allowed amount"));
        Assert.Contains(errors, e => e.Contains("Group A has no lines"));
    }

    [Fact]
    public void A_part_may_be_allowed_without_a_price_until_purchasing_gets_one()
    {
        var p = L(1, Section.Parts, "Head lamp", 60000, PartBasis.RC);
        var rev = new Revision { Decisions = [D(p, AssessorCode.Allowed)] };
        Assert.Empty(EstimateCalculator.Validate([p], rev));
    }
}

public class PermissionAndTextTests
{
    [Theory]
    [InlineData("CAB-7735", "CAB7735")]
    [InlineData(" cab 7735 ", "CAB7735")]
    [InlineData("wp cab-7735", "WPCAB7735")]
    public void Plate_key_ignores_spaces_dashes_and_case(string plate, string key) => Assert.Equal(key, Text.PlateKey(plate));

    [Fact]
    public void Only_owner_and_workshop_manager_can_allow_work_before_approval()
    {
        var allowed = Enum.GetValues<Role>().Where(r => Permissions.Has(r, Permission.WorkBeforeApproval)).ToList();
        Assert.Equal([Role.Owner, Role.WorkshopManager, Role.Admin], allowed);
    }

    [Fact]
    public void Only_owner_sees_profit()
    {
        var allowed = Enum.GetValues<Role>().Where(r => Permissions.Has(r, Permission.ProfitView)).ToList();
        Assert.Equal([Role.Owner, Role.Admin], allowed);
    }

    [Theory]
    [InlineData(10.005, 10.01)]
    [InlineData(-10.005, -10.01)]
    [InlineData(2.675, 2.68)]
    public void Money_rounds_half_away_from_zero(decimal value, decimal expected) => Assert.Equal(expected, Money.Round(value));
}

public class DiagramContractTests
{
    [Fact]
    public void Every_panel_in_the_web_diagrams_is_accepted_by_the_server()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "web/src/assets/bodies.json"))) dir = dir.Parent;
        Assert.NotNull(dir);
        var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(dir!.FullName, "web/src/assets/bodies.json")));
        var ids = json.RootElement.EnumerateObject()
            .SelectMany(b => b.Value.GetProperty("els").EnumerateArray())
            .Where(e => e.TryGetProperty("p", out _)).Select(e => e.GetProperty("p").GetString()!).Distinct().ToList();
        Assert.Equal(7, json.RootElement.EnumerateObject().Count());
        Assert.All(ids, id => Assert.True(Velkora.Workshop.Core.Services.PanelIds.IsValid(id), $"Unknown panel {id}"));
    }
}
