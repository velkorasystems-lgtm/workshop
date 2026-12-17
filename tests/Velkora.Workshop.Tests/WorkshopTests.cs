using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Services;

namespace Velkora.Workshop.Tests;

public class WorkshopTests(GaragesFixture f) : IClassFixture<GaragesFixture>
{
    private static readonly IClock Clock = new SystemClock();

    private static async Task<(Actor owner, long jobId, long tinker, long estimateId)> Setup(Velkora.Workshop.Core.Data.WorkshopDb db, string plate)
    {
        var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
        var owner = new Actor(u.Id, u.Role, u.DisplayName);
        var ins = await db.Insurers.FirstOrDefaultAsync() ?? await new MasterService(db, Clock).AddInsurerAsync(owner, "Insurer");
        var job = await new JobService(db, Clock).CreateAsync(owner, new CreateJobRequest(JobType.Insurance, null, "C", "0770000000", "", "WP", plate,
            "Suzuki", "Every", BodyType.Van, ins.Id, "", "", LocalTime.Today(Clock), null, null, ""));
        var est = await db.Estimates.FirstAsync(e => e.JobId == job.Id);
        var es = new EstimateService(db, Clock);
        await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Repair, "Front buffer", PartBasis.None, 1, 9000));
        await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Repair, "LHS/Apron", PartBasis.None, 1, 12000));
        await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.Parts, "LHS/Headlamp", PartBasis.RC, 1, 0));
        await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.RemoveRefit, "Buffer", PartBasis.None, 1, 1000));
        await es.AddLineAsync(owner, est.Id, new LineInput(null, Section.RemoveRefit, "Lamp", PartBasis.None, 1, 1000));
        var t = await new WorkOrderService(db, Clock).SaveEmployeeAsync(owner, null, new EmployeeInput("Ruwan " + plate, Trade.Tinker, "", true));
        return (owner, job.Id, t.Id, est.Id);
    }

    [Fact]
    public async Task Denting_list_comes_from_the_estimate_and_ticking_moves_the_job()
    {
        await using var db = f.Db(f.A);
        var (owner, jobId, tinker, _) = await Setup(db, "WS-1");
        var w = new WorkOrderService(db, Clock);
        await w.SetSectionsAsync(owner, jobId, [WorkSection.Denting]);
        var s = (await w.GetAsync(owner, jobId)).Sections.Single();
        Assert.Equal(["FRONT BUFFER, repair", "LHS/APRON, repair", "Fit LHS/HEADLAMP", "Remove and refit, 2 items"], s.Tasks.Select(t => t.Text));
        Assert.Equal(0, s.Progress);

        var ws = new WorkshopService(db, Clock);
        await ws.TickAsync(owner, s.Id, s.Tasks[0].Key, true);
        s = (await w.GetAsync(owner, jobId)).Sections.Single();
        Assert.Equal(25, s.Progress);
        Assert.Equal(SectionStatus.InProgress, s.Status);
        Assert.Equal(JobStatus.InWorkshop, (await db.Jobs.AsNoTracking().FirstAsync(j => j.Id == jobId)).Status);
        await Assert.ThrowsAsync<BusinessRuleException>(() => ws.TickAsync(owner, s.Id, "L999999", true));

        // The job card shows it on the activity list.
        var activity = await ws.ActivityAsync(owner, jobId, 10);
        Assert.Contains(activity, a => a.Text == "ticked FRONT BUFFER, repair");
    }

    [Fact]
    public async Task Technician_can_only_work_on_his_own_section_and_cannot_reopen_it()
    {
        await using var db = f.Db(f.A);
        var (owner, jobId, tinker, _) = await Setup(db, "WS-2");
        var w = new WorkOrderService(db, Clock);
        await w.SetSectionsAsync(owner, jobId, [WorkSection.Denting, WorkSection.Painting]);
        var view = await w.GetAsync(owner, jobId);
        var dent = view.Sections.First(x => x.Section == WorkSection.Denting);
        var paint = view.Sections.First(x => x.Section == WorkSection.Painting);
        await w.UpdateSectionAsync(owner, dent.Id, new UpdateSectionRequest(dent.Version, SectionStatus.NotStarted, "", null, [new(tinker, 100)]));

        var m = new MasterService(db, Clock);
        var login = await m.CreateUserAsync(owner, new CreateUserRequest("ruwan.ws2", "Ruwan", Role.Technician, "Ruwan#2026pass", tinker));
        var tech = new Actor(login.Id, Role.Technician, "Ruwan");
        var ws = new WorkshopService(db, Clock);

        var mine = await ws.MyJobsAsync(tech);
        var job = Assert.Single(mine);
        Assert.Equal(WorkSection.Denting, job.Section);

        await Assert.ThrowsAsync<ForbiddenException>(() => ws.TickAsync(tech, paint.Id, "x", true));
        await ws.TickAsync(tech, dent.Id, job.Tasks[0].Key, true);
        dent = (await w.GetAsync(owner, jobId)).Sections.First(x => x.Section == WorkSection.Denting);
        await ws.MoveAsync(tech, dent.Id, dent.Version, SectionStatus.Done);
        dent = (await w.GetAsync(owner, jobId)).Sections.First(x => x.Section == WorkSection.Denting);
        await Assert.ThrowsAsync<ForbiddenException>(() => ws.MoveAsync(tech, dent.Id, dent.Version, SectionStatus.InProgress));
        await Assert.ThrowsAsync<BusinessRuleException>(() => ws.TickAsync(tech, dent.Id, job.Tasks[0].Key, false));
        await ws.MoveAsync(owner, dent.Id, dent.Version, SectionStatus.InProgress);
        Assert.Equal(SectionStatus.InProgress, (await w.GetAsync(owner, jobId)).Sections.First(x => x.Section == WorkSection.Denting).Status);
    }

    [Fact]
    public async Task Stage_follows_the_assessor_and_the_work_order()
    {
        await using var db = f.Db(f.A);
        var (owner, jobId, tinker, _) = await Setup(db, "WS-3");
        var ws = new WorkshopService(db, Clock);
        Assert.Equal(Stage.WithAssessor, (await ws.BoardAsync(owner)).Single(c => c.JobId == jobId).Stage);

        var job = await db.Jobs.AsNoTracking().FirstAsync(j => j.Id == jobId);
        await new JobService(db, Clock).SetWorkBeforeApprovalAsync(owner, jobId, new WorkBeforeApprovalRequest(job.Version, true, "Mr. K. Fernando", "By phone"));
        // Allowing the work fills the work order from the estimate, so the job goes straight to waiting for parts.
        var w = new WorkOrderService(db, Clock);
        Assert.Contains((await w.GetAsync(owner, jobId)).Sections, s => s.Section == WorkSection.SpareParts);
        Assert.Equal(Stage.Parts, (await ws.BoardAsync(owner)).Single(c => c.JobId == jobId).Stage);

        await w.SetSectionsAsync(owner, jobId, [WorkSection.SpareParts, WorkSection.Denting]);
        Assert.Equal(Stage.Parts, (await ws.BoardAsync(owner)).Single(c => c.JobId == jobId).Stage);
        var dent = (await w.GetAsync(owner, jobId)).Sections.First(x => x.Section == WorkSection.Denting);
        await ws.MoveAsync(owner, dent.Id, dent.Version, SectionStatus.InProgress);
        var card = (await ws.BoardAsync(owner)).Single(c => c.JobId == jobId);
        Assert.Equal(Stage.Denting, card.Stage);
        Assert.Contains((await ws.HomeAsync(owner)).Attention, a => a.Kind == "approval");

        // The live board shows the tinker on denting and the owner's latest action.
        var live = await ws.LiveAsync(owner);
        Assert.Contains(live.People, p => p.Kind == "staff" && p.Id == tinker || p.Kind == "user" && p.Id == owner.UserId);
        Assert.NotEmpty(live.JustNow);
        await Assert.ThrowsAsync<ForbiddenException>(() => ws.LiveAsync(new Actor(owner.UserId, Role.FrontDesk, "Front desk")));
    }
}
