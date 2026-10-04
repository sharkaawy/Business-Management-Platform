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

/// <summary>The production context plus <see cref="Probe"/>; every convention applies to it unchanged.</summary>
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

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Probe>(b =>
        {
            b.ToTable("Probe", "core");
            b.Property(x => x.Name).HasMaxLength(100);
        });
        base.OnModelCreating(modelBuilder);
    }
}
