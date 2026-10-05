using Bmp.Infrastructure.Auditing;
using Bmp.Infrastructure.Tenancy;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>One database per test class, created from the <see cref="TestDbContext"/> model.</summary>
public sealed class DbFixture : IAsyncLifetime
{
    private readonly string _connectionString = TestSql.NewDatabase("Ctx");

    internal string ConnectionString => _connectionString;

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

    /// <summary>Gives an Activity a current trial subscription, so plan limits resolve (PLN-7).</summary>
    internal void AddTrial(Guid activityId)
    {
        using var db = Create(activityId).Db;
        var plan = db.Set<Bmp.Domain.Platform.Plan>().First(p => p.IsTrial);
        var start = Clock.UtcNow.UtcDateTime;
        db.Add(Bmp.Domain.Platform.Subscription.Start(plan.Id, true, start, start.AddDays(14), false));
        db.SaveChanges();
    }

    /// <summary>A limit guard over the member counter, as the host composes it.</summary>
    internal Bmp.Application.Limits.ILimitGuard GuardFor(TestDbContext db) =>
        new Bmp.Application.Limits.LimitGuard(db, Clock, [new Bmp.Application.Limits.MemberLimitCounter(db)]);

    /// <summary>An Identity user, for rows that reference one (memberships). Users belong to no tenant.</summary>
    internal async Task<Guid> NewUser() => (await NewUser(null)).Id;

    /// <summary>The same user with a chosen email address (default: a unique test address).</summary>
    internal async Task<(Guid Id, string Email)> NewUser(string? email)
    {
        await using var db = Create(null).Db;
        var user = new Bmp.Infrastructure.Identity.AppUser { Id = Guid.NewGuid(), FullName = "Test User" };
        user.UserName = user.Email = email ?? $"{user.Id:N}@test.local";
        user.NormalizedUserName = user.NormalizedEmail = user.UserName.ToUpperInvariant();
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return (user.Id, user.Email!);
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
    internal (TestDbContext Db, AuditBuffer Audit) CreateWith(TenantContext tenant, IInterceptor? interceptor = null, bool retry = false)
    {
        var audit = new AuditBuffer();
        var builder = new DbContextOptionsBuilder<TestDbContext>()
            .UseSqlServer(_connectionString, sql => { if (retry) { sql.EnableRetryOnFailure(); } });
        if (interceptor is not null)
        {
            builder.AddInterceptors(interceptor);
        }

        var options = builder.Options;
        return (new TestDbContext(options, tenant, User, Clock, audit, new FakeRequest()), audit);
    }
}
