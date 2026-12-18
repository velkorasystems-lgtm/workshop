using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Services;

namespace Velkora.Workshop.Tests;

/// <summary>
/// The painter is paid per panel (2,500 unless changed), counted from the paint lines of each bill. Other labour is typed on
/// the costing sheet by the accountant, per bill and per person, from the workshop manager's paper.
/// </summary>
public class PaintAndLabourTests(GaragesFixture f) : IClassFixture<GaragesFixture>
{
    private static readonly IClock Clock = new SystemClock();
    private static DateOnly Today => LocalTime.Today(Clock);

    private static async Task<Actor> Owner(WorkshopDb db)
    {
        var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
        return new Actor(u.Id, u.Role, u.DisplayName);
    }

    /// <summary>A job with two claims and the customer's own work, each with paint lines.</summary>
    private static async Task<(long jobId, long claim1, long claim2, Dictionary<string, long> lines)> TwoClaims(WorkshopDb db, Actor owner, string plate)
    {
        var ms = new MasterService(db, Clock);
        var ins1 = await ms.AddInsurerAsync(owner, $"Paint One {plate}");
        var ins2 = await ms.AddInsurerAsync(owner, $"Paint Two {plate}");
        var job = await new JobService(db, Clock).CreateAsync(owner, new CreateJobRequest(JobType.Insurance, null, "P. Test", "0771112223", "", "WP", plate,
            "Toyota", "Axio", BodyType.Sedan, ins1.Id, $"CL-{plate}", "", Today, null, null, ""));
        var es = new EstimateService(db, Clock);
        var main = await db.Estimates.FirstAsync(e => e.JobId == job.Id && e.Number == 0);
        var claim2 = await es.AddClaimAsync(owner, job.Id, new NewClaimInput(ins2.Id, $"B-{plate}", "", Today));
        var own = await es.AddSupplementaryAsync(owner, job.Id, default, true);
        var ids = new Dictionary<string, long>();
        async Task Add(long est, string name, string panel, PanelWork? work) =>
            ids[name] = (await es.AddLineAsync(owner, est, new LineInput(null, Section.Paint, name, PartBasis.None, 1, 10000, panel, work))).Id;
        await Add(main.Id, "Front bumper", "fbumper", PanelWork.Paint);
        await Add(main.Id, "Bonnet", "bonnet", PanelWork.Paint);
        await Add(main.Id, "Fender RH", "fender_r", PanelWork.TouchUp);
        await Add(claim2.Id, "Rear bumper", "rbumper", PanelWork.Paint);
        // Typed without choosing a panel: still a paint line, counted as one panel.
        await Add(own.Id, "Boot lid", "", null);
        return (job.Id, main.Id, claim2.Id, ids);
    }

    [Fact]
    public async Task Painter_is_paid_per_panel_on_each_bill_and_the_counts_and_rate_can_be_changed()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var (jobId, _, _, lines) = await TwoClaims(db, owner, "PL-1");
        var w = new WorkOrderService(db, Clock);
        await w.SetSectionsAsync(owner, jobId, [WorkSection.Painting]);

        // Claim: two panels and a touch-up (half) = 2.5 panels. Claim 2: one. Customer: one. At the garage's 2,500.
        var v = await w.GetAsync(owner, jobId);
        Assert.Equal(2500m, v.Paint.Rate);
        Assert.Equal(["Claim 1", "Claim 2", "Customer"], v.Paint.Bills.Select(b => b.Bill));
        Assert.Equal([6250m, 2500m, 2500m], v.Paint.Bills.Select(b => b.Amount!.Value));
        Assert.Equal(4.5m, v.Paint.Panels);
        Assert.Equal(11250m, v.Paint.Amount);
        Assert.Equal(11250m, v.Sections.Single().SuggestedAmount);
        // The painting tasks are one per paint line, each tagged with its bill.
        Assert.Equal(5, v.Sections.Single().Tasks.Count);
        Assert.Contains(v.Sections.Single().Tasks, t => t.Bill == "Claim 2" && t.Text.Contains("REAR BUMPER"));

        // The bonnet took a panel and a half, and this job is paid at 3,000 a panel.
        var job = await db.Jobs.AsNoTracking().FirstAsync(j => j.Id == jobId);
        await Assert.ThrowsAsync<BusinessRuleException>(() => w.SavePaintAsync(owner, jobId, new SavePaintRequest(job.Version, 3000m, [new(lines["Bonnet"], 1.3m)])));
        await Assert.ThrowsAsync<BusinessRuleException>(() => w.SavePaintAsync(owner, jobId, new SavePaintRequest(job.Version, 3000m, [new(999_999_999, 1m)])));
        await Assert.ThrowsAsync<ConflictException>(() => w.SavePaintAsync(owner, jobId, new SavePaintRequest(job.Version + 1, 3000m, [new(lines["Bonnet"], 1.5m)])));
        await w.SavePaintAsync(owner, jobId, new SavePaintRequest(job.Version, 3000m, [new(lines["Bonnet"], 1.5m), new(lines["Front bumper"], 1m)]));
        v = await w.GetAsync(owner, jobId);
        Assert.Equal([9000m, 3000m, 3000m], v.Paint.Bills.Select(b => b.Amount!.Value));
        // Only the count that differs from the usual is kept.
        Assert.Equal(1, await db.PaintPanelCounts.CountAsync(c => c.JobId == jobId));

        // Front desk and the painter's workshop see the panels but not the money, and can't change them.
        var fd = new Actor(owner.UserId, Role.FrontDesk, "Front desk");
        var seen = await w.GetAsync(fd, jobId);
        Assert.Null(seen.Paint.Rate);
        Assert.All(seen.Paint.Bills, b => Assert.Null(b.Amount));
        Assert.Equal(5m, seen.Paint.Panels);
        job = await db.Jobs.AsNoTracking().FirstAsync(j => j.Id == jobId);
        await Assert.ThrowsAsync<ForbiddenException>(() => w.SavePaintAsync(fd, jobId, new SavePaintRequest(job.Version, 1m, [])));
    }

    [Fact]
    public async Task The_accountant_enters_the_painters_share_of_each_panel_on_the_costing_sheet()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var (jobId, _, _, lines) = await TwoClaims(db, owner, "PL-Q");
        await new WorkOrderService(db, Clock).SetSectionsAsync(owner, jobId, [WorkSection.Painting]);
        var c = new CostingService(db, Clock);
        var accounts = new Actor(owner.UserId, Role.Accounts, "Accounts");

        // Every painted line is on the costing sheet: a full panel each, the touch up at a half, at the garage's 2,500.
        var p = (await c.GetAsync(accounts, jobId)).Painting!;
        Assert.True(p.ByPanels);
        Assert.Equal(2500m, p.Rate);
        decimal Of(IReadOnlyList<PaintLine> ls, string name) => ls.Single(l => l.LineId == lines[name]).Panels;
        Assert.Equal(5, p.Lines.Count);
        Assert.Equal((1m, 1m, 0.5m, 1m, 1m), (Of(p.Lines, "Front bumper"), Of(p.Lines, "Bonnet"), Of(p.Lines, "Fender RH"), Of(p.Lines, "Rear bumper"), Of(p.Lines, "Boot lid")));

        // From the workshop manager's note: the bonnet a quarter, the touch up three quarters, the boot lid a half.
        var w = new WorkOrderService(db, Clock);
        PaintCountInput[] Counts(params (string Name, decimal Panels)[] set) =>
            p.Lines.Select(l => new PaintCountInput(l.LineId, set.FirstOrDefault(x => lines[x.Name] == l.LineId) is { Name: not null } x ? x.Panels : l.Panels)).ToArray();
        await Assert.ThrowsAsync<BusinessRuleException>(() => w.SavePaintAsync(accounts, jobId, new SavePaintRequest(p.JobVersion, null, Counts(("Bonnet", 0.3m)))));
        await w.SavePaintAsync(accounts, jobId, new SavePaintRequest(p.JobVersion, null, Counts(("Bonnet", 0.25m), ("Fender RH", 0.75m), ("Boot lid", 0.5m))));

        db.ChangeTracker.Clear();
        var view = await c.GetAsync(accounts, jobId);
        var after = view.Painting!.Lines;
        Assert.Equal((1m, 0.25m, 0.75m, 1m, 0.5m), (Of(after, "Front bumper"), Of(after, "Bonnet"), Of(after, "Fender RH"), Of(after, "Rear bumper"), Of(after, "Boot lid")));
        // Claim 1: 1 + 0.25 + 0.75 = 2 panels = 5,000. Claim 2: 1 = 2,500. Customer: 0.5 = 1,250.
        var painting = view.Labour.Single(l => l.Section == WorkSection.Painting);
        Assert.Equal(8750m, painting.Amount);
        Assert.Equal([5000m, 2500m, 1250m], painting.ByBill!.Select(b => b.Amount));
        // The work order's painting sheet shows the same.
        Assert.Equal([5000m, 2500m, 1250m], (await w.GetAsync(owner, jobId)).Paint.Bills.Select(b => b.Amount!.Value));
    }

    [Fact]
    public async Task The_work_order_refuses_labour_amounts_and_the_costing_sheet_takes_them_per_bill_and_person()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var (jobId, claim1, claim2, _) = await TwoClaims(db, owner, "PL-2");
        var w = new WorkOrderService(db, Clock);
        var denter = await w.SaveEmployeeAsync(owner, null, new EmployeeInput("PL Denter", Trade.Tinker, "", true));
        var fitter = await w.SaveEmployeeAsync(owner, null, new EmployeeInput("PL Fitter", Trade.Helper, "", true));
        var mech = await w.SaveEmployeeAsync(owner, null, new EmployeeInput("PL Mechanic", Trade.Mechanic, "", true));
        await w.SetSectionsAsync(owner, jobId, [WorkSection.Denting, WorkSection.Mechanical]);
        var s = (await w.GetAsync(owner, jobId)).Sections.First(x => x.Section == WorkSection.Denting);

        // The workshop manager names who works; the amounts are not his to type here any more.
        await Assert.ThrowsAsync<BusinessRuleException>(() => w.UpdateSectionAsync(owner, s.Id,
            new UpdateSectionRequest(s.Version, SectionStatus.InProgress, "", null, [new(denter.Id, Amount: 9000m)])));
        await Assert.ThrowsAsync<BusinessRuleException>(() => w.UpdateSectionAsync(owner, s.Id,
            new UpdateSectionRequest(s.Version, SectionStatus.InProgress, "", 9000m, [new(denter.Id, 100)])));
        await w.UpdateSectionAsync(owner, s.Id, new UpdateSectionRequest(s.Version, SectionStatus.InProgress, "", null, [new(denter.Id, 100)]));

        var c = new CostingService(db, Clock);
        var view = await c.GetAsync(owner, jobId);
        Assert.Equal(["Claim 1", "Claim 2", "Customer"], view.Bills!.Select(b => b.Name));

        CostSheetSave Sheet(uint? v, params LabourInput[] labour) => new(v, [], labour, false, false, "");
        // A bill that is not on this job, a person who is not on the staff list, and painting typed by hand are all refused.
        await Assert.ThrowsAsync<BusinessRuleException>(() => c.SaveAsync(owner, jobId, Sheet(null, new LabourInput(WorkSection.Denting, "Dent", 1000, Bill: 999_999_999))));
        await Assert.ThrowsAsync<BusinessRuleException>(() => c.SaveAsync(owner, jobId, Sheet(null, new LabourInput(WorkSection.Denting, "Dent", 1000, claim1, 999_999_999))));
        await Assert.ThrowsAsync<BusinessRuleException>(() => c.SaveAsync(owner, jobId, Sheet(null, new LabourInput(WorkSection.Painting, "Paint", 1000, claim1))));

        // Denting: a lump sum for each claim to the denter on the work order; the fitter named on the line; the mechanic on claim 2.
        await c.SaveAsync(owner, jobId, Sheet(null,
            new LabourInput(WorkSection.Denting, "Front", 10800, claim1),
            new LabourInput(WorkSection.Denting, "Rear", 4000, claim2),
            new LabourInput(WorkSection.Denting, "Fitting, front", 1500, claim1, fitter.Id),
            new LabourInput(WorkSection.Mechanical, "Radiator support", 3000, claim2, mech.Id)));
        view = await c.GetAsync(owner, jobId);
        var dent = view.Labour.Single(l => l.Section == WorkSection.Denting);
        Assert.Equal(16300m, dent.Amount);
        Assert.Equal([12300m, 4000m], dent.ByBill!.Select(b => b.Amount));
        Assert.Equal("PL FITTER", dent.Lines.Single(l => l.EmployeeId == fitter.Id).Name);
        Assert.Equal(3000m, view.Labour.Single(l => l.Section == WorkSection.Mechanical).Amount);
        Assert.DoesNotContain(view.Blocking, b => b.Contains("nobody to pay"));
        // The section's amount on the work order is no longer written by the sheet.
        Assert.Null((await db.WorkSections.AsNoTracking().FirstAsync(x => x.Id == s.Id)).JobAmount);

        // A mechanical line with nobody named and nobody on that section has no one to pay.
        await c.SaveAsync(owner, jobId, Sheet(view.Version, new LabourInput(WorkSection.Mechanical, "Radiator support", 3000, claim2)));
        view = await c.GetAsync(owner, jobId);
        Assert.Contains(view.Blocking, b => b.Contains("Mechanical") && b.Contains("nobody to pay"));
    }

    [Fact]
    public async Task Each_bill_has_its_own_profit_and_the_bills_add_up_to_the_job()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var (jobId, _, _, _) = await TwoClaims(db, owner, "PL-3");
        var fin = new JobFinanceService(db);
        var one = await fin.GetAsync(owner, jobId);
        Assert.Equal(["Claim 1", "Claim 2", "Customer"], one.Bills!.Select(b => b.Bill));
        Assert.Equal([2.5m, 1m, 1m], one.Bills!.Select(b => b.Panels));
        // The customer's own work is approved at its estimate; the claims wait for the assessor.
        Assert.Equal(10000m, one.Bills![2].Approved);

        // Every job this garage has, whatever the tests did to it: the bills add back to the job to the cent.
        var all = await fin.ForPeriodAsync(owner, Today.AddDays(-300), Today, false);
        Assert.NotEmpty(all);
        foreach (var j in all)
        {
            Assert.Equal(j.ApprovedTotal, j.Bills!.Sum(b => b.Approved));
            Assert.Equal(j.CostTotal, j.Bills!.Sum(b => b.Cost));
            Assert.Equal(j.LabourTotal, j.Bills!.Sum(b => b.Labour));
            Assert.Equal(j.PartsCost, j.Bills!.Sum(b => b.Parts));
        }
    }

    [Fact]
    public async Task Allocate_splits_to_the_cent_and_always_adds_up()
    {
        Assert.Equal([3333.34m, 3333.33m, 3333.33m], Money.Allocate(10000m, [1m, 1m, 1m]));
        Assert.Equal([6250m, 2500m], Money.Allocate(8750m, [2.5m, 1m]));
        Assert.Equal([100m, 0m], Money.Allocate(100m, [0m, 0m]));
        Assert.Empty(Money.Allocate(100m, []));
        var r = new Random(7);
        for (var i = 0; i < 500; i++)
        {
            var amount = Math.Round((decimal)r.NextDouble() * 100000m, 2);
            var weights = Enumerable.Range(0, r.Next(1, 6)).Select(_ => (decimal)r.Next(0, 9) / 2m).ToList();
            Assert.Equal(amount, Money.Allocate(amount, weights).Sum());
        }
        await Task.CompletedTask;
    }
}
