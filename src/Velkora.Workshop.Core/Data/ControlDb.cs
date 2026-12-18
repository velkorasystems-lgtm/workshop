using Microsoft.EntityFrameworkCore;

namespace Velkora.Workshop.Core.Data;

/// <summary>A garage using the system. Each one has its own database.</summary>
public sealed class Tenant
{
    public int Id { get; set; }
    public string Slug { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Host names that belong to this garage, for example greenauto.velkora.lk.</summary>
    public List<string> Hosts { get; set; } = [];
    public string DatabaseName { get; set; } = "";
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>The small shared database that only knows which garages exist and where their data is.</summary>
public sealed class ControlDb(DbContextOptions<ControlDb> options) : DbContext(options)
{
    public DbSet<Tenant> Tenants => Set<Tenant>();

    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Tenant>(e =>
        {
            e.ToTable("tenants");
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.Slug).HasColumnName("slug").HasMaxLength(40);
            e.Property(x => x.Name).HasColumnName("name").HasMaxLength(120);
            e.Property(x => x.Hosts).HasColumnName("hosts");
            e.Property(x => x.DatabaseName).HasColumnName("database_name").HasMaxLength(63);
            e.Property(x => x.IsActive).HasColumnName("is_active");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
            e.HasIndex(x => x.Slug).IsUnique();
            e.HasIndex(x => x.DatabaseName).IsUnique();
        });
    }
}
