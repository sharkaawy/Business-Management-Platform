using Bmp.Application.Authorization;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>Phase 1.11: the seeded platform data is in the database, complete and consistent with the code.</summary>
public sealed class SeedPersistenceTests(DbFixture fixture) : IClassFixture<DbFixture>
{
    [Fact]
    public async Task Plans_modules_and_limits_are_seeded()
    {
        await using var db = fixture.Create(null).Db;

        (await db.Set<Plan>().Select(p => p.Code).ToListAsync()).Order().ShouldBe(PlanCatalog.All.Select(p => p.Code).Order());
        (await db.Set<PlanModule>().CountAsync()).ShouldBe(PlanCatalog.All.Sum(p => p.Modules.Count));
        (await db.Set<LimitDefinition>().CountAsync()).ShouldBe(LimitKeys.All.Count);
        (await db.Set<PlanLimit>().CountAsync()).ShouldBe(PlanCatalog.All.Sum(p => p.Limits.Count));

        var trial = await db.Set<Plan>().SingleAsync(p => p.IsTrial);
        trial.TrialDays.ShouldBe(14);
        trial.BillingCycle.ShouldBeNull();
        (await db.Set<PlanLimit>().Where(l => l.PlanId == trial.Id && l.LimitKey == LimitKeys.MaxUsers).Select(l => l.Value).SingleAsync()).ShouldBe(3);
    }

    [Fact]
    public async Task Unlimited_limits_read_as_unlimited()
    {
        await using var db = fixture.Create(null).Db;
        var pro = await db.Set<Plan>().SingleAsync(p => p.Code == "PRO_M");

        var users = await db.Set<PlanLimit>().SingleAsync(l => l.PlanId == pro.Id && l.LimitKey == LimitKeys.MaxUsers);
        var storage = await db.Set<PlanLimit>().SingleAsync(l => l.PlanId == pro.Id && l.LimitKey == LimitKeys.MaxStorage);

        users.IsUnlimited.ShouldBeTrue();
        storage.IsUnlimited.ShouldBeFalse();
    }

    [Fact]
    public async Task System_role_templates_carry_the_documented_permissions()
    {
        await using var db = fixture.Create(null).Db;

        (await db.Set<SystemRoleTemplate>().CountAsync()).ShouldBe(SystemRoles.All.Count);
        (await db.Set<SystemRoleTemplatePermission>().CountAsync()).ShouldBe(SystemRoles.All.Sum(r => r.Permissions.Count));

        var cashier = await db.Set<SystemRoleTemplatePermission>().Where(p => p.TemplateKey == SystemRoles.Cashier).Select(p => p.PermissionCode).ToListAsync();
        cashier.Order().ShouldBe(SystemRoles.All.Single(r => r.Key == SystemRoles.Cashier).Permissions.Order());
    }

    [Fact]
    public async Task Oman_tax_templates_have_an_open_ended_rate_from_the_VAT_start_date()
    {
        await using var db = fixture.Create(null).Db;

        var templates = await db.Set<TaxTemplate>().Where(t => t.CountryCode == "OM").ToListAsync();
        templates.Select(t => t.TaxType).Order().ShouldBe([TaxType.Standard, TaxType.ZeroRated, TaxType.Exempt]);

        var standard = templates.Single(t => t.TaxType == TaxType.Standard);
        var rate = await db.Set<TaxTemplateRate>().SingleAsync(r => r.TaxTemplateId == standard.Id);
        rate.Rate.ShouldBe(5m);
        rate.EffectiveFrom.ShouldBe(new DateOnly(2021, 4, 16));
        rate.EffectiveTo.ShouldBeNull();
    }
}
