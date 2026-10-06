using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Catalog;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Platform;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>CFG-6, TAX-4, ACT-2: the per-Activity settings row.</summary>
public sealed class ActivitySettingsTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task A_new_Activity_starts_with_the_documented_defaults()
    {
        var (activity, owner) = await NewActivity();

        var view = (await Get(activity, owner)).Value;

        view.Values.ShouldBe(new ActivitySettingsValues(false, false, false, StockCountMode.Recompute, null, 0, null, null));
        view.PricesIncludeTaxLocked.ShouldBeFalse();
    }

    [Fact]
    public async Task Settings_can_be_changed_and_each_Activity_keeps_its_own()
    {
        var (activity, owner) = await NewActivity();
        var (other, otherOwner) = await NewActivity();
        var values = new ActivitySettingsValues(true, true, false, StockCountMode.Freeze, 14, 30, "Thank you", "شكرا");

        (await Update(activity, owner, values)).IsSuccess.ShouldBeTrue();

        (await Get(activity, owner)).Value.Values.ShouldBe(values);
        (await Get(other, otherOwner)).Value.Values.PricesIncludeTax.ShouldBeFalse();
    }

    [Fact]
    public async Task Out_of_range_values_are_rejected_together()
    {
        var (activity, owner) = await NewActivity();
        var bad = Defaults() with { ReturnWindowDays = -1, DefaultPaymentTermDays = 5000, InvoiceFooterText = new string('x', 1001) };

        var result = await Update(activity, owner, bad);

        result.Error!.Type.ShouldBe(ErrorType.Validation);
        result.Error.Details!.Keys.ShouldBe(["ReturnWindowDays", "DefaultPaymentTermDays", "InvoiceFooterText"], ignoreOrder: true);
    }

    [Fact]
    public async Task Prices_include_tax_is_fixed_once_the_first_invoice_is_issued()
    {
        var (activity, owner) = await NewActivity();
        await LockPricesIncludeTax(activity);

        (await Get(activity, owner)).Value.PricesIncludeTaxLocked.ShouldBeTrue();
        (await Update(activity, owner, Defaults() with { PricesIncludeTax = true })).Error!.Code.ShouldBe("TAX-4");
        (await Update(activity, owner, Defaults() with { DefaultPaymentTermDays = 15 })).IsSuccess.ShouldBeTrue(); // other settings stay editable
        (await Update(activity, owner, Defaults() with { DefaultPaymentTermDays = 20 })).IsSuccess.ShouldBeTrue(); // unchanged flag is fine
    }

    [Fact]
    public async Task Changes_are_audited_with_before_and_after_values()
    {
        var (activity, owner) = await NewActivity();
        await Update(activity, owner, Defaults() with { AllowSelfApproval = true });

        await using var db = fixture.Create(activity).Db;
        var entry = await db.Set<Bmp.Domain.Audit.AuditLog>().SingleAsync(a => a.ActivityId == activity && a.Action == "Settings.Updated");
        entry.OldValues!.ShouldContain("\"AllowSelfApproval\":false");
        entry.NewValues!.ShouldContain("\"AllowSelfApproval\":true");
    }

    [Fact]
    public async Task Viewing_and_changing_follow_the_settings_permissions()
    {
        var (activity, owner) = await NewActivity();
        var cashier = await AddMember(activity, SystemRoles.Cashier);
        var manager = await AddMember(activity, SystemRoles.Manager); // Settings.View only

        (await Get(activity, manager)).IsSuccess.ShouldBeTrue();
        (await Update(activity, manager, Defaults() with { ReturnWindowDays = 7 })).Error!.Code.ShouldBe("ROL-6");
        (await Update(activity, owner, Defaults() with { ReturnWindowDays = 7 })).IsSuccess.ShouldBeTrue();
        (await Get(activity, cashier)).Error!.Code.ShouldBe("ROL-6");
        (await Update(activity, cashier, Defaults())).Error!.Code.ShouldBe("ROL-6");
    }

    private static ActivitySettingsValues Defaults() => new(false, false, false, StockCountMode.Recompute, null, 0, null, null);

    private Task<Result<ActivitySettingsView>> Get(Guid activity, Guid user) =>
        _host.Run<GetActivitySettingsQuery, Result<ActivitySettingsView>>(user, new GetActivitySettingsQuery(), activity);

    private Task<Result> Update(Guid activity, Guid user, ActivitySettingsValues values) =>
        _host.Run<UpdateActivitySettingsCommand, Result>(user, new UpdateActivitySettingsCommand(values), activity);

    private async Task LockPricesIncludeTax(Guid activity)
    {
        await using var db = fixture.Create(activity).Db;
        (await db.Set<ActivitySettings>().SingleAsync()).LockPricesIncludeTax(fixture.Clock.UtcNow.UtcDateTime);
        await db.SaveChangesAsync();
    }

    private async Task<(Guid Activity, Guid Owner)> NewActivity()
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Settings Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        return (activity, owner);
    }

    private async Task<Guid> AddMember(Guid activity, string systemRole)
    {
        var user = await fixture.NewUser();
        await using var db = fixture.Create(activity).Db;
        var role = await db.Set<Role>().SingleAsync(r => r.SystemRoleKey == systemRole);
        var membership = ActivityMembership.Member(user, BranchScope.All);
        db.Add(membership);
        membership.AssignRole(role.Id, fixture.Clock.UtcNow.UtcDateTime, fixture.User.UserId);
        await db.SaveChangesAsync();
        return user;
    }
}
