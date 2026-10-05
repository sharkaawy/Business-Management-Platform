using Bmp.Application.Abstractions;
using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Bmp.Infrastructure.Persistence;
using Bmp.Infrastructure.Tenancy;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>ACT-1..11 end to end: registration bootstrap in one transaction and the Platform Admin transitions.</summary>
public sealed class ActivityLifecycleTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    [Fact]
    public async Task Registration_creates_a_pending_Activity_its_primary_owner_and_the_system_roles()
    {
        var userId = await fixture.NewUser();

        var id = (await Register(userId, $"REG-{Guid.NewGuid():N}")).Value;

        await using var db = fixture.Create(id).Db;
        var activity = await db.Set<Activity>().SingleAsync(a => a.Id == id);
        activity.Status.ShouldBe(ActivityStatus.PendingApproval);
        activity.CurrencyCode.ShouldBe("OMR");
        activity.TimeZone.ShouldBe("Asia/Muscat");

        var owner = await db.Set<ActivityMembership>().Include(m => m.Roles).SingleAsync();
        owner.UserId.ShouldBe(userId);
        owner.IsPrimaryOwner.ShouldBeTrue();
        owner.IsOwner.ShouldBeTrue();

        var roles = await db.Set<Role>().Include(r => r.Permissions).ToListAsync();
        roles.Select(r => r.SystemRoleKey).Order().ShouldBe(SystemRoles.All.Select(r => r.Key).Order());
        roles.ShouldAllBe(r => r.IsSystemRole);
        foreach (var template in SystemRoles.All)
        {
            var role = roles.Single(r => r.SystemRoleKey == template.Key);
            role.Permissions.Select(p => p.PermissionCode).Order().ShouldBe(template.Permissions.Order(), template.Key);
            role.MaxDiscountPercent.ShouldBe(template.MaxDiscountPercent);
        }

        owner.ActiveRoleIds.ShouldBe([roles.Single(r => r.SystemRoleKey == SystemRoles.Owner).Id]);
        (await db.Set<ActivityModule>().CountAsync()).ShouldBe(0); // modules arrive with the trial at approval (CN-002)
    }

    [Fact]
    public async Task Registration_writes_an_audit_entry_in_the_same_transaction()
    {
        var id = (await Register(await fixture.NewUser(), $"REG-{Guid.NewGuid():N}")).Value;

        await using var db = fixture.Create(null).Db;
        (await db.AuditLogs.AnyAsync(a => a.Action == "Activity.Registered" && a.EntityId == id.ToString())).ShouldBeTrue();
    }

    [Fact]
    public async Task A_failure_during_setup_leaves_nothing_behind()
    {
        var reg = $"REG-{Guid.NewGuid():N}";
        var userId = await fixture.NewUser();

        await Should.ThrowAsync<InvalidOperationException>(() => Register(userId, reg, new ExplodingSeeder()));

        await using var db = fixture.Create(null).Db;
        (await db.Set<Activity>().AnyAsync(a => a.RegistrationNumber == reg)).ShouldBeFalse();
        (await db.AuditLogs.AnyAsync(a => a.UserId == userId && a.Action == "Activity.Registered")).ShouldBeFalse();
    }

    [Fact]
    public async Task Seeders_run_inside_the_new_Activitys_tenant_scope()
    {
        var seeder = new RecordingSeeder();

        var id = (await Register(await fixture.NewUser(), $"REG-{Guid.NewGuid():N}", seeder)).Value;

        seeder.SeenActivityId.ShouldBe(id);
    }

    [Fact]
    public async Task A_registration_number_is_unique_across_the_platform()
    {
        var reg = $"REG-{Guid.NewGuid():N}";
        (await Register(await fixture.NewUser(), reg)).IsSuccess.ShouldBeTrue();

        var again = await Register(await fixture.NewUser(), reg);

        again.Error!.Code.ShouldBe("ACT-11");
        again.Error.Type.ShouldBe(ErrorType.Conflict);
    }

    [Fact]
    public async Task Unknown_country_and_missing_fields_are_validation_errors()
    {
        var userId = await fixture.NewUser();

        (await Register(userId, $"REG-{Guid.NewGuid():N}", country: "ZZ")).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Register(userId, " ")).Error!.Type.ShouldBe(ErrorType.Validation);
    }

    [Fact]
    public async Task A_user_who_already_belongs_to_an_Activity_can_register_another()
    {
        var inside = fixture.NewTenant();
        var owner = await fixture.NewUser();

        // the request carries the claim of the Activity they are currently working in
        var accessor = new Microsoft.AspNetCore.Http.HttpContextAccessor
        {
            HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
            {
                User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
                    [new System.Security.Claims.Claim(BmpClaims.ActivityId, inside.ToString())], "test")),
            },
        };
        var tenant = new TenantContext(accessor);
        var (db, audit) = fixture.CreateWith(tenant);
        await using (db)
        {
            var handler = new RegisterActivityHandler(db, tenant, new FakeUser { UserId = owner }, fixture.Clock, audit, []);
            var result = await new TransactionRunner(db, audit).RunAsync(ct =>
                handler.HandleAsync(new RegisterActivityCommand("Second Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"), ct));

            result.IsSuccess.ShouldBeTrue();
            result.Value.ShouldNotBe(inside);
            tenant.ActivityId.ShouldBe(inside); // back to the claim afterwards
        }
    }

    [Fact]
    public async Task The_full_lifecycle_runs_with_an_audit_entry_and_reason_per_step()
    {
        var id = (await Register(await fixture.NewUser(), $"REG-{Guid.NewGuid():N}")).Value;
        var admin = fixture.User.UserId;

        (await Run(db => new ApproveActivityHandler(db.Db, db.Tenant, db.Audit, fixture.User, fixture.Clock)
            .HandleAsync(new ApproveActivityCommand(id)))).IsSuccess.ShouldBeTrue();
        (await Run(db => new SuspendActivityHandler(db.Db, db.Tenant, db.Tenant, db.Audit)
            .HandleAsync(new SuspendActivityCommand(id, "Unpaid")))).IsSuccess.ShouldBeTrue();
        (await Run(db => new ReactivateActivityHandler(db.Db, db.Tenant, db.Tenant, db.Audit)
            .HandleAsync(new ReactivateActivityCommand(id)))).IsSuccess.ShouldBeTrue();
        (await Run(db => new CancelActivityHandler(db.Db, db.Tenant, db.Tenant, db.Audit, fixture.Clock)
            .HandleAsync(new CancelActivityCommand(id, "Closing")))).IsSuccess.ShouldBeTrue();

        await using var check = fixture.Create(null).Db;
        var activity = await check.Set<Activity>().SingleAsync(a => a.Id == id);
        activity.Status.ShouldBe(ActivityStatus.Cancelled);
        activity.ApprovedBy.ShouldBe(admin);
        activity.ExportWindowEndsAtUtc.ShouldBe(fixture.Clock.UtcNow.UtcDateTime.AddDays(90));

        var entries = await check.AuditLogs.Where(a => a.EntityId == id.ToString() && a.Action.StartsWith("Activity.")).OrderBy(a => a.Id).ToListAsync();
        entries.Select(e => e.Action).ShouldContain("Activity.Approved");
        entries.Single(e => e.Action == "Activity.Suspended").Reason.ShouldBe("Unpaid");
        entries.Single(e => e.Action == "Activity.Cancelled").Reason.ShouldBe("Closing");
    }

    [Fact]
    public async Task An_illegal_transition_is_a_business_rule_error_and_changes_nothing()
    {
        var id = (await Register(await fixture.NewUser(), $"REG-{Guid.NewGuid():N}")).Value;

        var result = await Run(db => new SuspendActivityHandler(db.Db, db.Tenant, db.Tenant, db.Audit).HandleAsync(new SuspendActivityCommand(id, "x")));

        result.Error!.Type.ShouldBe(ErrorType.BusinessRule);
        await using var check = fixture.Create(null).Db;
        (await check.Set<Activity>().SingleAsync(a => a.Id == id)).Status.ShouldBe(ActivityStatus.PendingApproval);
    }

    [Fact]
    public async Task An_unknown_Activity_is_not_found()
    {
        var result = await Run(db => new ApproveActivityHandler(db.Db, db.Tenant, db.Audit, fixture.User, fixture.Clock)
            .HandleAsync(new ApproveActivityCommand(Guid.NewGuid())));

        result.Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    private async Task<Result<Guid>> Register(Guid userId, string registrationNumber, IActivitySeeder? seeder = null, string country = "OM")
    {
        var tenant = new TenantContext();
        var (db, audit) = fixture.CreateWith(tenant);
        await using (db)
        {
            var user = new FakeUser { UserId = userId };
            var handler = new RegisterActivityHandler(db, tenant, user, fixture.Clock, audit, seeder is null ? [] : [seeder]);
            return await new TransactionRunner(db, audit).RunAsync(ct =>
                handler.HandleAsync(new RegisterActivityCommand("Test Shop", null, registrationNumber, null, country), ct));
        }
    }

    /// <summary>Platform Admin handlers run without a tenant.</summary>
    private async Task<Result> Run(Func<(TestDbContext Db, IAuditWriter Audit, TenantContext Tenant), Task<Result>> action)
    {
        var tenant = new TenantContext();
        var (db, audit) = fixture.CreateWith(tenant);
        await using (db)
        {
            return await action((db, audit, tenant));
        }
    }

    private sealed class ExplodingSeeder : IActivitySeeder
    {
        public Task SeedAsync(Activity activity, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("setup failed");
    }

    private sealed class RecordingSeeder : IActivitySeeder
    {
        public Guid? SeenActivityId { get; private set; }

        public Task SeedAsync(Activity activity, CancellationToken cancellationToken)
        {
            SeenActivityId = activity.Id;
            return Task.CompletedTask;
        }
    }
}
