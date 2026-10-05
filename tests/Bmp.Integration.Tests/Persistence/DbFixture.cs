using Bmp.Infrastructure.Auditing;
using Bmp.Infrastructure.Tenancy;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>One database per test class, created from the <see cref="TestDbContext"/> model.</summary>
public sealed class DbFixture : IAsyncLifetime
{
    private readonly string _connectionString = TestSql.NewDatabase("Ctx");

    internal FakeClock Clock { get; } = new();

    internal FakeUser User { get; } = new();

    public async Task InitializeAsync()
    {
        await using var db = Create(null).Db;
        await db.Database.EnsureCreatedAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db = Create(null).Db;
        await db.Database.EnsureDeletedAsync();
    }

    /// <summary>Creates an Activity row: every tenant row needs one (FK to platform.Activity).</summary>
    internal Guid NewTenant()
    {
        using var db = Create(null).Db;
        var activity = Bmp.Domain.Platform.Activity.Register(
            "Test", null, $"REG-{Guid.NewGuid():N}", null, "OM", "OMR", "Asia/Muscat", "ar-OM");
        db.Add(activity);
        db.SaveChanges();
        return activity.Id;
    }

    /// <summary>A fresh context, optionally inside a tenant scope, sharing the fixture's clock and user.</summary>
    internal (TestDbContext Db, AuditBuffer Audit) Create(Guid? activityId)
    {
        var tenant = new TenantContext();
        if (activityId.HasValue)
        {
            tenant.Begin(activityId.Value);
        }

        return CreateWith(tenant);
    }

    /// <summary>A fresh context bound to a caller-owned tenant holder, for code that opens its own scope.</summary>
    internal (TestDbContext Db, AuditBuffer Audit) CreateWith(TenantContext tenant)
    {
        var audit = new AuditBuffer();
        var options = new DbContextOptionsBuilder<TestDbContext>().UseSqlServer(_connectionString).Options;
        return (new TestDbContext(options, tenant, User, Clock, audit, new FakeRequest()), audit);
    }
}
