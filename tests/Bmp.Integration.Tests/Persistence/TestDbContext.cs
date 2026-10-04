using Bmp.Application.Abstractions;
using Bmp.Domain.Common;
using Bmp.Infrastructure.Auditing;
using Bmp.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>A tenant entity used to test the DbContext conventions before real entities exist.</summary>
internal sealed class Probe : TenantEntity, IAudited, IHasRowVersion
{
    public string Name { get; set; } = string.Empty;

    [Sensitive]
    public string? Secret { get; set; }

    public Money Price { get; set; }

    public Cost UnitCost { get; set; }

    public Quantity Stock { get; set; }

    public DateTime? SeenAtUtc { get; set; }

    public byte[] RowVersion { get; private set; } = [];
}

/// <summary>Principal for FK tests; self-reference like a category tree (MST-7).</summary>
internal sealed class ProbeOwner : TenantEntity
{
    public string Name { get; set; } = string.Empty;

    public Guid? ParentId { get; set; }

    public ProbeOwner? Parent { get; set; }

    public List<ProbeItem> Items { get; } = [];
}

/// <summary>Dependent referencing another tenant table (E-2), default delete behaviour (E-6: no action).</summary>
internal sealed class ProbeItem : TenantEntity
{
    public Guid OwnerId { get; set; }

    public ProbeOwner? Owner { get; set; }
}

/// <summary>Document line with an explicit cascade, the one allowed exception (E-6).</summary>
internal sealed class ProbeLine : TenantEntity
{
    public Guid OwnerId { get; set; }
}

/// <summary>The production context plus probe entities; every convention applies to them unchanged.</summary>
internal sealed class TestDbContext(
    DbContextOptions<TestDbContext> options,
    ITenantContext tenant,
    ICurrentUser user,
    IClock clock,
    AuditBuffer audit,
    IRequestContext request)
    : AppDbContext(options, tenant, user, clock, audit, request)
{
    public DbSet<Probe> Probes => Set<Probe>();

    public DbSet<ProbeOwner> ProbeOwners => Set<ProbeOwner>();

    public DbSet<ProbeItem> ProbeItems => Set<ProbeItem>();

    public DbSet<ProbeLine> ProbeLines => Set<ProbeLine>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Probe>(b =>
        {
            b.ToTable("Probe", "core");
            b.Property(x => x.Name).HasMaxLength(100);
        });
        modelBuilder.Entity<ProbeOwner>(b =>
        {
            b.ToTable("ProbeOwner", "core");
            b.HasOne(x => x.Parent).WithMany().HasForeignKey(x => x.ParentId);
            b.HasMany(x => x.Items).WithOne(x => x.Owner).HasForeignKey(x => x.OwnerId);
        });
        modelBuilder.Entity<ProbeItem>().ToTable("ProbeItem", "core");
        modelBuilder.Entity<ProbeLine>(b =>
        {
            b.ToTable("ProbeLine", "core");
            b.HasOne<ProbeOwner>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
        });
        base.OnModelCreating(modelBuilder);
    }
}
