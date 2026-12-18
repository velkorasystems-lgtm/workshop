using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;
using Velkora.Workshop.Core.Services;
using Velkora.Workshop.Core.Storage;

namespace Velkora.Workshop.Tests;

public class DocumentTests(GaragesFixture f) : IClassFixture<GaragesFixture>
{
    private static readonly IClock Clock = new SystemClock();
    private static readonly byte[] Pdf = "%PDF-1.4\n% test file\n"u8.ToArray();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vwt-files-" + Guid.NewGuid().ToString("N")[..6]);

    private async Task<(Actor owner, long jobId, DocumentService docs)> Setup(Velkora.Workshop.Core.Data.WorkshopDb db, string plate)
    {
        var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
        var owner = new Actor(u.Id, u.Role, u.DisplayName);
        var ins = await db.Insurers.FirstOrDefaultAsync() ?? await new MasterService(db, Clock).AddInsurerAsync(owner, "Insurer");
        var job = await new JobService(db, Clock).CreateAsync(owner, new CreateJobRequest(JobType.Insurance, null, "C", "0770000000", "", "WP", plate,
            "Toyota", "Raize", BodyType.Suv, ins.Id, "", "", LocalTime.Today(Clock), null, null, ""));
        return (owner, job.Id, new DocumentService(db, new LocalFileStore(_root, f.A.Slug), Clock));
    }

    [Fact]
    public async Task Upload_checks_the_real_file_type_and_keeps_a_hash()
    {
        await using var db = f.Db(f.A);
        var (owner, jobId, docs) = await Setup(db, "DOC-1");
        var ex = await Assert.ThrowsAsync<BusinessRuleException>(() => docs.UploadAsync(owner, jobId, 1, "claim.pdf", "", new MemoryStream("<html>not a pdf</html>"u8.ToArray())));
        Assert.Equal("file", ex.Field);

        var d = await docs.UploadAsync(owner, jobId, 1, "../../claim form?.pdf", "", new MemoryStream(Pdf));
        Assert.Equal("application/pdf", d.ContentType);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Pdf)), d.Sha256);
        Assert.DoesNotContain("/", d.FileName);
        var (_, stream) = await docs.OpenAsync(owner, d.Id);
        using var ms = new MemoryStream(); await stream.CopyToAsync(ms); stream.Dispose();
        Assert.Equal(Pdf, ms.ToArray());
    }

    [Fact]
    public async Task Checklist_counts_missing_documents_and_only_the_owner_can_close_without_them()
    {
        await using var db = f.Db(f.A);
        var (owner, jobId, docs) = await Setup(db, "DOC-2");
        var list = await docs.ListAsync(owner, jobId);
        Assert.Equal(3, list.MissingRequired); // claim form, inventory sheet, signed assessor sheet
        await docs.UploadAsync(owner, jobId, 1, "claim.pdf", "", new MemoryStream(Pdf));
        Assert.Equal(2, (await docs.ListAsync(owner, jobId)).MissingRequired);

        var job = await db.Jobs.AsNoTracking().FirstAsync(j => j.Id == jobId);
        var fd = new Actor(owner.UserId, Role.FrontDesk, "Front desk");
        var close = new UpdateJobRequest(job.Version, job.InsurerId, "", "", job.AccidentDate, null, "", BodyType.Suv, JobStatus.Closed);
        await Assert.ThrowsAsync<BusinessRuleException>(() => new JobService(db, Clock).UpdateAsync(fd, jobId, close));
        await new JobService(db, Clock).UpdateAsync(owner, jobId, close);
    }

    [Fact]
    public async Task Only_the_owner_deletes_and_the_record_stays()
    {
        await using var db = f.Db(f.A);
        var (owner, jobId, docs) = await Setup(db, "DOC-3");
        var d = await docs.UploadAsync(owner, jobId, 4, "photo.pdf", "", new MemoryStream(Pdf));
        await Assert.ThrowsAsync<ForbiddenException>(() => docs.DeleteAsync(new Actor(owner.UserId, Role.WorkshopManager, "WM"), d.Id, "wrong file"));
        await docs.DeleteAsync(owner, d.Id, "Wrong vehicle");
        Assert.DoesNotContain((await docs.ListAsync(owner, jobId)).Documents, x => x.Id == d.Id);
        Assert.NotNull((await db.JobDocuments.AsNoTracking().FirstAsync(x => x.Id == d.Id)).DeletedAt);
    }

    [Fact]
    public void File_store_refuses_keys_that_leave_the_garage_folder()
    {
        var store = new LocalFileStore(_root, "garagea");
        Assert.Throws<ArgumentException>(() => store.PutAsync("../garageb/x.pdf", new MemoryStream(Pdf)).GetAwaiter().GetResult());
        Assert.Throws<ArgumentException>(() => new LocalFileStore(_root, "../x"));
    }

    [Fact]
    public async Task Office_pc_agent_downloads_checks_and_confirms_over_http()
    {
        await using (var db = f.Db(f.B))
        {
            var u = await db.Users.FirstAsync(x => x.Role == Role.Owner);
            var owner = new Actor(u.Id, u.Role, u.DisplayName);
            var ins = await db.Insurers.FirstOrDefaultAsync() ?? await new MasterService(db, Clock).AddInsurerAsync(owner, "Insurer");
            var job = await new JobService(db, Clock).CreateAsync(owner, new CreateJobRequest(JobType.Insurance, null, "C", "0770000000", "", "WP", "PC-1",
                "Toyota", "Raize", BodyType.Suv, ins.Id, "", "", LocalTime.Today(Clock), null, null, ""));
            await new DocumentService(db, new LocalFileStore(_root, f.B.Slug), Clock).UploadAsync(owner, job.Id, 1, "claim.pdf", "", new MemoryStream(Pdf));
        }
        Environment.SetEnvironmentVariable("Tenancy__Server", f.Options.Server);
        Environment.SetEnvironmentVariable("Tenancy__ControlDatabase", f.Options.ControlDatabase);
        Environment.SetEnvironmentVariable("Files__Root", _root);
        await using var app = new WebApplicationFactory<Program>();
        var web = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri($"http://{f.B.Hosts[0]}") });
        web.DefaultRequestHeaders.Add("X-Velkora-Request", "1");
        Assert.Equal(HttpStatusCode.OK, (await web.PostAsJsonAsync("/api/auth/sign-in", new { username = "owner", password = GaragesFixture.PassB })).StatusCode);
        var created = await (await web.PostAsJsonAsync("/api/settings/backup-devices", new { name = "Office PC" })).Content.ReadFromJsonAsync<DeviceKey>();

        var pc = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri($"http://{f.B.Hosts[0]}"), HandleCookies = false });
        pc.DefaultRequestHeaders.Add("X-Velkora-Request", "1");
        Assert.Equal(HttpStatusCode.Unauthorized, (await pc.GetAsync("/api/backup-agent/pending")).StatusCode);
        pc.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", created!.Key);
        var pending = await pc.GetFromJsonAsync<List<Pending>>("/api/backup-agent/pending");
        var item = Assert.Single(pending!);
        Assert.Contains("-INS-", item.Folder);
        Assert.Contains("PC-1", item.Folder);
        var bytes = await pc.GetByteArrayAsync($"/api/backup-agent/files/{item.Id}");
        Assert.Equal(item.Sha256, Convert.ToHexStringLower(SHA256.HashData(bytes)));
        Assert.Equal(HttpStatusCode.BadRequest, (await pc.PostAsJsonAsync("/api/backup-agent/confirm", new { id = item.Id, sha256 = new string('0', 64) })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await pc.PostAsJsonAsync("/api/backup-agent/confirm", new { id = item.Id, sha256 = item.Sha256 })).StatusCode);
        Assert.Empty((await pc.GetFromJsonAsync<List<Pending>>("/api/backup-agent/pending"))!);
        // That PC can't read the file again with its key; a replacement PC gets every file from the start.
        Assert.Equal(HttpStatusCode.NotFound, (await pc.GetAsync($"/api/backup-agent/files/{item.Id}")).StatusCode);
        var second = await (await web.PostAsJsonAsync("/api/settings/backup-devices", new { name = "New office PC" })).Content.ReadFromJsonAsync<DeviceKey>();
        var pc2 = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri($"http://{f.B.Hosts[0]}"), HandleCookies = false });
        pc2.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", second!.Key);
        Assert.Equal(item.Id, Assert.Single((await pc2.GetFromJsonAsync<List<Pending>>("/api/backup-agent/pending"))!).Id);
        Assert.Equal(item.Sha256, Convert.ToHexStringLower(SHA256.HashData(await pc2.GetByteArrayAsync($"/api/backup-agent/files/{item.Id}"))));
        // A switched off PC's key stops working.
        Assert.Equal(HttpStatusCode.OK, (await web.PostAsync($"/api/settings/backup-devices/{second.Id}/revoke", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await pc2.GetAsync("/api/backup-agent/pending")).StatusCode);

        // A key from garage B means nothing at garage A.
        var other = app.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri($"http://{f.A.Hosts[0]}"), HandleCookies = false });
        other.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", created.Key);
        Assert.Equal(HttpStatusCode.Unauthorized, (await other.GetAsync("/api/backup-agent/pending")).StatusCode);
    }

    private sealed record DeviceKey(long Id, string Name, string Key);
    private sealed record Pending(long Id, string Folder, string FileName, string Sha256, long SizeBytes);
}
