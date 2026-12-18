using Microsoft.EntityFrameworkCore;
using Velkora.Workshop.Core.Data;
using Velkora.Workshop.Core.Domain;
using Velkora.Workshop.Core.Rules;

namespace Velkora.Workshop.Core.Services;

public sealed record CustomerRow(long Id, string Name, string Phone, string Address, int Vehicles, int Jobs, DateTimeOffset? LastVisit, decimal Owes);

public sealed record CustomerVehicle(long Id, string Province, string PlateNo, string Make, string Model, BodyType BodyType, int Jobs, DateTimeOffset? LastVisit);

public sealed record CustomerJob(long Id, string JobNo, JobType JobType, JobStatus Status, string Province, string PlateNo, string? Insurer, DateTimeOffset VehicleInAt);

public sealed record CustomerBill(long Id, string Number, InvoiceKind Kind, DateOnly Date, string JobNo, decimal Total, decimal Balance);

public sealed record CustomerDetail(long Id, string Name, string Phone, string Address, DateTimeOffset CreatedAt, IReadOnlyList<CustomerVehicle> Vehicles,
    IReadOnlyList<CustomerJob> Jobs, IReadOnlyList<CustomerBill> Bills, decimal Billed, decimal Owes, uint Version = 0);

public sealed record CustomerInput(string? Name, string? Phone, string? Address, uint? Version = null);

/// <summary>The garage's customers: one record per person, with every vehicle he has brought in and every job.</summary>
public sealed class CustomerService(WorkshopDb db, IClock clock)
{
    public async Task<IReadOnlyList<CustomerRow>> ListAsync(Actor actor, string? q, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var term = Text.Clean(q);
        var query = db.Customers.AsNoTracking();
        if (term.Length > 0)
        {
            var like = "%" + term.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
            var key = Text.PlateKey(term);
            query = query.Where(c => EF.Functions.ILike(c.Name, like, "\\") || c.Phone.Contains(term)
                || (key.Length >= 3 && db.Vehicles.Any(v => v.CustomerId == c.Id && v.PlateKey.Contains(key))));
        }
        var money = Permissions.Has(actor, Permission.MoneyView);
        // Ordered on plain columns first; EF can't order by a property of the record built in the projection.
        var rows = await query
            .Select(c => new
            {
                c.Id, c.Name, c.Phone, c.Address,
                Vehicles = db.Vehicles.Count(v => v.CustomerId == c.Id),
                Jobs = db.Jobs.Count(j => j.CustomerId == c.Id),
                LastVisit = db.Jobs.Where(j => j.CustomerId == c.Id).Max(j => (DateTimeOffset?)j.VehicleInAt),
                Owes = money ? db.Invoices.Where(i => i.CustomerId == c.Id && i.Kind == InvoiceKind.Customer).Sum(i => i.Total - i.Received - i.Deducted - i.Credited) : 0m,
            })
            .OrderByDescending(c => c.LastVisit).ThenBy(c => c.Name).Take(200).ToListAsync(ct);
        return rows.Select(c => new CustomerRow(c.Id, c.Name, c.Phone, c.Address, c.Vehicles, c.Jobs, c.LastVisit, c.Owes)).ToList();
    }

    public async Task<CustomerDetail> GetAsync(Actor actor, long id, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsView);
        var c = await db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Customer not found.");
        var jobs = await db.Jobs.AsNoTracking().Where(j => j.CustomerId == id).OrderByDescending(j => j.VehicleInAt)
            .Select(j => new CustomerJob(j.Id, j.JobNo, j.JobType, j.Status, j.Vehicle!.Province, j.Vehicle.PlateNo, j.Insurer != null ? j.Insurer.Name : null, j.VehicleInAt))
            .ToListAsync(ct);
        // A vehicle is his if it is on his name now or he brought it in before.
        var vehicles = await db.Vehicles.AsNoTracking().Where(v => v.CustomerId == id || db.Jobs.Any(j => j.CustomerId == id && j.VehicleId == v.Id))
            .Select(v => new CustomerVehicle(v.Id, v.Province, v.PlateNo, v.Make, v.Model, v.BodyType,
                db.Jobs.Count(j => j.VehicleId == v.Id && j.CustomerId == id), db.Jobs.Where(j => j.VehicleId == v.Id).Max(j => (DateTimeOffset?)j.VehicleInAt)))
            .ToListAsync(ct);
        var bills = Permissions.InvoiceReaders.Any(p => Permissions.Has(actor, p))
            ? await db.Invoices.AsNoTracking().Where(i => i.CustomerId == id && i.Kind == InvoiceKind.Customer).OrderByDescending(i => i.Id)
                .Join(db.Jobs, i => i.JobId, j => j.Id, (i, j) => new CustomerBill(i.Id, i.Number, i.Kind, i.Date, j.JobNo, i.Total, i.Total - i.Received - i.Deducted - i.Credited))
                .ToListAsync(ct)
            : [];
        return new CustomerDetail(c.Id, c.Name, c.Phone, c.Address, c.CreatedAt, vehicles.OrderByDescending(v => v.LastVisit).ToList(), jobs, bills,
            bills.Sum(b => b.Total), bills.Sum(b => b.Balance), c.Version);
    }

    public async Task<Customer> UpdateAsync(Actor actor, long id, CustomerInput r, CancellationToken ct = default)
    {
        Permissions.Require(actor, Permission.JobsEdit);
        var c = await db.Customers.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Customer not found.");
        // The version the screen was showing: a save made from an older copy is refused, not silently written over.
        if (r.Version is { } v) db.Entry(c).Property(x => x.Version).OriginalValue = v;
        var before = new { c.Name, c.Phone, c.Address };
        c.Name = Text.Required(r.Name, "name", "Customer name", 120);
        c.Phone = Text.Required(r.Phone, "phone", "Phone", 40);
        c.Address = Text.Optional(r.Address, "address", "Address", 300);
        Audit.Add(db, clock, actor, "update", "customer", c.Id, before, new { c.Name, c.Phone, c.Address });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateConcurrencyException) { throw new ConflictException("Someone else changed this customer just now. Reload to see their change, then edit again."); }
        return c;
    }
}
