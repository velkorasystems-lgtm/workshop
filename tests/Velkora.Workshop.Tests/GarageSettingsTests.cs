using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Services;

namespace Velkora.Workshop.Tests;

/// <summary>Second round of changes from the garage (1.4.0): its own ways of working, the plate dropdown and the owner's log.</summary>
public class GarageSettingsTests(GaragesFixture f) : IClassFixture<GaragesFixture>
{
    private static readonly IClock Clock = new SystemClock();
    private static DateOnly Today => LocalTime.Today(Clock);

    private static async Task<Actor> Owner(WorkshopDb db)
    {
        var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
        return new Actor(u.Id, u.Role, u.DisplayName);
    }

    private static Task<Job> NewJob(WorkshopDb db, Actor owner, string plate, string name = "S. Fernando", string phone = "0712223334") =>
        new JobService(db, Clock).CreateAsync(owner, new CreateJobRequest(JobType.Personal, null, name, phone, "", "WP", plate, "Suzuki", "Swift", BodyType.Hatchback,
            null, "", "", null, null, null, ""));

    private static async Task Settings(WorkshopDb db, Actor owner, bool? techLogins = null, bool? finishPhotos = null)
    {
        var ms = new MasterService(db, Clock);
        var p = await ms.ProfileAsync();
        await ms.SaveProfileAsync(owner, new ProfileInput(p.Name, p.Address, p.Phones, p.Email, p.RegistrationNo, p.DefaultCustomerPercent,
            TechnicianLogins: techLogins, FinishPhotosBeforeInvoice: finishPhotos));
    }

    [Fact]
    public async Task With_technician_logins_off_a_technician_cannot_sign_in_or_be_given_a_login()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var emp = await new WorkOrderService(db, Clock).SaveEmployeeAsync(owner, null, new EmployeeInput("Kamal Silva", Trade.Painter, "", true));
        var ms = new MasterService(db, Clock);
        await ms.CreateUserAsync(owner, new CreateUserRequest("kamal", "Kamal Silva", Role.Technician, "Kamal-pass-12", emp.Id));
        var auth = new AuthService(db, Clock);
        var signedIn = await auth.SignInAsync("kamal", "Kamal-pass-12", "", "");
        Assert.True(signedIn.Ok);

        await Settings(db, owner, techLogins: false);
        // His open session ends, and he can't sign in again.
        Assert.Null(await new AuthService(f.Db(f.A), Clock).ValidateAsync(signedIn.Token));
        var r = await auth.SignInAsync("kamal", "Kamal-pass-12", "", "");
        Assert.False(r.Ok);
        Assert.Contains("Technicians don't sign in", r.Error);
        var emp2 = await new WorkOrderService(db, Clock).SaveEmployeeAsync(owner, null, new EmployeeInput("Nimal Perera", Trade.Tinker, "", true));
        await Assert.ThrowsAsync<BusinessRuleException>(() => ms.CreateUserAsync(owner, new CreateUserRequest("nimal", "Nimal Perera", Role.Technician, "Nimal-pass-12", emp2.Id)));
        // A wrong password still gets the plain answer, so the setting tells nobody whether the login exists.
        Assert.Equal((await auth.SignInAsync("nobody-here", "wrong", "", "")).Error, (await auth.SignInAsync("kamal", "wrong", "", "")).Error);

        await Settings(db, owner, techLogins: true);
        Assert.True((await auth.SignInAsync("kamal", "Kamal-pass-12", "", "")).Ok);
    }

    [Fact]
    public async Task With_finish_photos_required_no_invoice_until_they_are_uploaded()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var job = await NewJob(db, owner, "GS-1");
        var main = await db.Estimates.FirstAsync(e => e.JobId == job.Id && e.Number == 0);
        await new EstimateService(db, Clock).AddLineAsync(owner, main.Id, new LineInput(null, Section.Repair, "Bonnet repair", PartBasis.None, 1, 12000m));
        await Settings(db, owner, finishPhotos: true);
        try
        {
            var m = new MoneyService(db, Clock);
            Assert.True((await m.ReadinessAsync(owner, job.Id)).FinishPhotosMissing);
            var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Customer, "Owner says go")));
            Assert.Equal("finishPhotos", ex.Field);

            // Photos of another kind don't count.
            db.JobDocuments.Add(Doc(job.Id, 4));
            await db.SaveChangesAsync();
            Assert.True((await m.ReadinessAsync(owner, job.Id)).FinishPhotosMissing);

            db.JobDocuments.Add(Doc(job.Id, DocumentTypes.FinishPhotos));
            await db.SaveChangesAsync();
            Assert.False((await m.ReadinessAsync(owner, job.Id)).FinishPhotosMissing);
            var inv = await m.GetAsync(owner, await m.CreateInvoiceAsync(owner, job.Id, new CreateInvoiceRequest(InvoiceKind.Customer, "Work checked on the floor")));
            Assert.Equal(12000m, inv.Total);
        }
        finally { await Settings(db, owner, finishPhotos: false); }
    }

    private static JobDocument Doc(long jobId, int type) => new()
    {
        JobId = jobId, DocumentTypeId = type, FileName = "car.jpg", ContentType = "image/jpeg", SizeBytes = 1, Sha256 = new string('0', 64),
        StorageKey = $"test/{Guid.NewGuid():N}", UploadedBy = 1, UploadedAt = DateTimeOffset.UtcNow,
    };

    [Fact]
    public async Task The_accountant_names_the_painter_on_the_costing_sheet_when_the_work_order_has_none()
    {
        await using var db = f.Db(f.A);
        var owner = await Owner(db);
        var job = await NewJob(db, owner, "GS-2");
        var wo = new WorkOrderService(db, Clock);
        await wo.SetSectionsAsync(owner, job.Id, [WorkSection.Painting]);
        var painter = await wo.SaveEmployeeAsync(owner, null, new EmployeeInput("Sahan Painter", Trade.Painter, "", true));
        var other = await wo.SaveEmployeeAsync(owner, null, new EmployeeInput("Ruwan Painter", Trade.Painter, "", true));
        var cs = new CostingService(db, Clock);
        await cs.SaveAsync(owner, job.Id, new CostSheetSave(null, [], [], false, false, "", painter.Id));
        var section = await db.WorkSections.Include(s => s.Assignments).AsNoTracking().SingleAsync(s => s.JobId == job.Id);
        Assert.Equal(painter.Id, section.Assignments.Single().EmployeeId);
        Assert.Equal(["SAHAN PAINTER"], (await cs.GetAsync(owner, job.Id)).Painters);
        // Once named, the work order is where it changes.
        var v = (await cs.GetAsync(owner, job.Id)).Version;
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => cs.SaveAsync(owner, job.Id, new CostSheetSave(v, [], [], false, false, "", other.Id)));
        Assert.Equal("painterId", ex.Field);
    }

    [Fact]
    public async Task Typing_part_of_a_plate_lists_saved_vehicles_with_their_owner()
    {
        await using var db = f.Db(f.B);
        var owner = await Owner(db);
        await NewJob(db, owner, "CAA-5434", "Malith Perera", "0771112223");
        await NewJob(db, owner, "CAB-7735", "N. Senarath", "0773334445");
        var ms = new MasterService(db, Clock);
        var hits = await ms.SearchVehiclesAsync(owner, "caa-5");
        Assert.Equal(("CAA-5434", "MALITH PERERA", 1), (hits.Single().PlateNo, hits.Single().CustomerName, hits.Single().Jobs));
        Assert.Equal(2, (await ms.SearchVehiclesAsync(owner, "CA")).Count);
        Assert.Empty(await ms.SearchVehiclesAsync(owner, "C"));
    }

    [Fact]
    public async Task The_owners_log_shows_everything_and_filters_by_job()
    {
        await using var db = f.Db(f.B);
        var owner = await Owner(db);
        var a = await NewJob(db, owner, "LOG-1");
        var b = await NewJob(db, owner, "LOG-2");
        var w = new WorkshopService(db, Clock);
        var all = await w.LogAsync(owner, Today, Today, null, null, 200);
        Assert.Contains(all, x => x.JobId == a.Id && x.Text == "opened the job");
        Assert.Contains(all, x => x.JobId == b.Id);
        var one = await w.LogAsync(owner, null, null, b.JobNo, null, 200);
        Assert.All(one, x => Assert.Equal(b.Id, x.JobId));
        Assert.NotEmpty(one);
        var tech = new Actor(owner.UserId, Role.FrontDesk, "Front desk");
        await Assert.ThrowsAsync<ForbiddenException>(() => w.LogAsync(tech, null, null, null, null, 10));
    }
}
