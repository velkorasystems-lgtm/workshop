using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Services;

namespace Velkora.Workshop.Tests;

public class WorkOrderTests(GaragesFixture f) : IClassFixture<GaragesFixture>
{
    private static readonly IClock Clock = new SystemClock();

    private async Task<(Actor owner, long jobId, long tinker, long painter)> Setup(Velkora.Workshop.Core.Data.WorkshopDb db, string plate)
    {
        var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
        var owner = new Actor(u.Id, u.Role, u.DisplayName);
        var ins = await db.Insurers.FirstOrDefaultAsync() ?? await new MasterService(db, Clock).AddInsurerAsync(owner, "Insurer");
        var job = await new JobService(db, Clock).CreateAsync(owner, new CreateJobRequest(JobType.Insurance, null, "C", "0770000000", "", "WP", plate,
            "Toyota", "Raize", BodyType.Suv, ins.Id, "", "", LocalTime.Today(Clock), null, null, ""));
        var w = new WorkOrderService(db, Clock);
        var t = await w.SaveEmployeeAsync(owner, null, new EmployeeInput("Ruwan " + plate, Trade.Tinker, "", true));
        var p = await w.SaveEmployeeAsync(owner, null, new EmployeeInput("Nimal " + plate, Trade.Painter, "", true));
        return (owner, job.Id, t.Id, p.Id);
    }

    [Fact]
    public async Task Shares_must_add_up_QC_is_refused_and_done_completes_the_job()
    {
        await using var db = f.Db(f.A);
        var (owner, jobId, tinker, painter) = await Setup(db, "WO-1");
        var w = new WorkOrderService(db, Clock);
        await w.SetSectionsAsync(owner, jobId, [WorkSection.Denting]);
        var s = (await w.GetAsync(owner, jobId)).Sections.Single();

        await Assert.ThrowsAsync<BusinessRuleException>(() => w.UpdateSectionAsync(owner, s.Id,
            new UpdateSectionRequest(s.Version, SectionStatus.InProgress, "", null, [new(tinker, 60), new(painter, 30)])));
        await Assert.ThrowsAsync<BusinessRuleException>(() => w.UpdateSectionAsync(owner, s.Id,
            new UpdateSectionRequest(s.Version, SectionStatus.QcPassed, "", null, [new(tinker, 100)])));

        await w.UpdateSectionAsync(owner, s.Id, new UpdateSectionRequest(s.Version, SectionStatus.InProgress, "", null, [new(tinker, 60), new(painter, 40)]));
        var view = await w.GetAsync(owner, jobId);
        Assert.Equal([60m, 40m], view.Sections[0].Assignments.OrderByDescending(a => a.SharePercent).Select(a => a.SharePercent));
        Assert.Equal(JobStatus.InWorkshop, (await db.Jobs.AsNoTracking().FirstAsync(j => j.Id == jobId)).Status);

        s = view.Sections[0];
        await w.UpdateSectionAsync(owner, s.Id, new UpdateSectionRequest(s.Version, SectionStatus.Done, "", null, [new(tinker, 60), new(painter, 40)]));
        // QC is no longer a step: every section done completes the job, and reopening one takes it back.
        Assert.Equal(JobStatus.Completed, (await db.Jobs.AsNoTracking().FirstAsync(j => j.Id == jobId)).Status);
        s = (await w.GetAsync(owner, jobId)).Sections[0];
        await Assert.ThrowsAsync<BusinessRuleException>(() => w.UpdateSectionAsync(owner, s.Id, new UpdateSectionRequest(s.Version, SectionStatus.QcPassed, "", null, [new(tinker, 60), new(painter, 40)])));
        await w.UpdateSectionAsync(owner, s.Id, new UpdateSectionRequest(s.Version, SectionStatus.InProgress, "", null, [new(tinker, 60), new(painter, 40)]));
        Assert.Equal(JobStatus.InWorkshop, (await db.Jobs.AsNoTracking().FirstAsync(j => j.Id == jobId)).Status);

        // A started section can't be removed.
        await Assert.ThrowsAsync<BusinessRuleException>(() => w.SetSectionsAsync(owner, jobId, []));
    }

    [Fact]
    public async Task Panel_rates_by_type_are_still_kept_but_only_the_workshop_manager_and_owner_set_them()
    {
        await using var db = f.Db(f.A);
        var (owner, _, _, _) = await Setup(db, "WO-2");
        var w = new WorkOrderService(db, Clock);
        await w.SavePanelRatesAsync(new Actor(owner.UserId, Role.WorkshopManager, "WM"), [new PanelRate { PanelType = "bonnet", PaintRate = 4500, TouchUpRate = 1500 }]);
        await Assert.ThrowsAsync<ForbiddenException>(() => w.SavePanelRatesAsync(new Actor(owner.UserId, Role.FrontDesk, "fd"), []));
    }

    [Fact]
    public async Task Logo_must_be_a_real_png_or_jpeg()
    {
        await using var db = f.Db(f.B);
        var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
        var w = new WorkOrderService(db, Clock);
        var owner = new Actor(u.Id, u.Role, u.DisplayName);
        await Assert.ThrowsAsync<BusinessRuleException>(() => w.SaveLogoAsync(owner, "<svg onload=alert(1)>"u8.ToArray()));
        await w.SaveLogoAsync(owner, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0]);
        Assert.Equal("image/png", (await w.LogoAsync())!.ContentType);
    }
}
