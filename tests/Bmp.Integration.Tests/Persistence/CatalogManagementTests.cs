using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Catalog;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Platform;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>MST-7 (category tree), ACT-2 / E-9 (unit seed): units and categories.</summary>
public sealed class CatalogManagementTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task A_new_Activity_gets_the_standard_units_and_each_Activity_has_its_own_copy()
    {
        var (activity, owner) = await NewActivity();
        var (otherActivity, otherOwner) = await NewActivity();

        var units = (await Call<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(activity, owner, new ListUnitsQuery())).Value;
        units.Select(u => u.Code).ShouldBe(["PCS", "BOX", "CTN", "KG", "G", "L", "M", "HR", "SRV"], ignoreOrder: true);
        units.Single(u => u.Code == "PCS").AllowsFraction.ShouldBeFalse();
        units.Single(u => u.Code == "KG").AllowsFraction.ShouldBeTrue();

        var others = (await Call<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(otherActivity, otherOwner, new ListUnitsQuery())).Value;
        others.Select(u => u.Id).Intersect(units.Select(u => u.Id)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Unit_codes_are_unique_per_Activity_whatever_their_case()
    {
        var (activity, owner) = await NewActivity();

        (await CreateUnit(activity, owner, "dozen")).IsSuccess.ShouldBeTrue();
        (await CreateUnit(activity, owner, "DOZEN")).Error!.Type.ShouldBe(ErrorType.Conflict);
        (await CreateUnit(activity, owner, "pcs")).Error!.Type.ShouldBe(ErrorType.Conflict); // seeded
        (await CreateUnit(activity, owner, "bad code!")).Error!.Type.ShouldBe(ErrorType.Validation);
    }

    [Fact]
    public async Task A_unit_can_be_deactivated_and_reactivated()
    {
        var (activity, owner) = await NewActivity();
        var id = (await CreateUnit(activity, owner, "PACK")).Value;

        (await Call<SetUnitStatusCommand, Result>(activity, owner, new SetUnitStatusCommand(id, false))).IsSuccess.ShouldBeTrue();
        (await Units(activity, owner)).Single(u => u.Id == id).Status.ShouldBe(RecordStatus.Inactive);

        (await Call<SetUnitStatusCommand, Result>(activity, owner, new SetUnitStatusCommand(id, true))).IsSuccess.ShouldBeTrue();
        (await Units(activity, owner)).Single(u => u.Id == id).Status.ShouldBe(RecordStatus.Active);
    }

    [Fact]
    public async Task Categories_form_a_tree_and_the_list_shows_it_in_order()
    {
        var (activity, owner) = await NewActivity();
        var food = (await CreateCategory(activity, owner, null, "Food")).Value;
        var drinks = (await CreateCategory(activity, owner, food, "Drinks")).Value;
        await CreateCategory(activity, owner, drinks, "Juice");
        await CreateCategory(activity, owner, null, "Clothes");

        var list = (await Call<ListCategoriesQuery, Result<IReadOnlyList<CategoryView>>>(activity, owner, new ListCategoriesQuery())).Value;

        list.Select(c => c.Path).ShouldBe(["Clothes", "Food", "Food / Drinks", "Food / Drinks / Juice"]);
        list.Select(c => c.Depth).ShouldBe([0, 0, 1, 2]);
    }

    [Fact]
    public async Task Moving_a_category_under_itself_or_a_descendant_is_rejected()
    {
        var (activity, owner) = await NewActivity();
        var a = (await CreateCategory(activity, owner, null, "A")).Value;
        var b = (await CreateCategory(activity, owner, a, "B")).Value;
        var c = (await CreateCategory(activity, owner, b, "C")).Value;

        (await Move(activity, owner, a, c)).Error!.Code.ShouldBe("MST-7");
        (await Move(activity, owner, a, b)).Error!.Code.ShouldBe("MST-7");
        (await Move(activity, owner, a, a)).Error!.Code.ShouldBe("MST-7");
        (await Move(activity, owner, c, null)).IsSuccess.ShouldBeTrue();
        (await Move(activity, owner, b, c)).IsSuccess.ShouldBeTrue(); // C is no longer below B
    }

    [Fact]
    public async Task A_category_with_active_children_cannot_be_deactivated()
    {
        var (activity, owner) = await NewActivity();
        var parent = (await CreateCategory(activity, owner, null, "Parent")).Value;
        var child = (await CreateCategory(activity, owner, parent, "Child")).Value;

        (await SetCategory(activity, owner, parent, false)).Error!.Code.ShouldBe("MST-7");
        (await SetCategory(activity, owner, child, false)).IsSuccess.ShouldBeTrue();
        (await SetCategory(activity, owner, parent, false)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Category_codes_are_optional_but_unique_when_given()
    {
        var (activity, owner) = await NewActivity();

        (await CreateCategory(activity, owner, null, "One", code: null)).IsSuccess.ShouldBeTrue();
        (await CreateCategory(activity, owner, null, "Two", code: null)).IsSuccess.ShouldBeTrue();
        (await CreateCategory(activity, owner, null, "Three", code: "grocery")).IsSuccess.ShouldBeTrue();
        (await CreateCategory(activity, owner, null, "Four", code: "GROCERY")).Error!.Type.ShouldBe(ErrorType.Conflict);
    }

    [Fact]
    public async Task A_parent_from_another_Activity_is_not_found()
    {
        var (activity, owner) = await NewActivity();
        var (otherActivity, otherOwner) = await NewActivity();
        var foreign = (await CreateCategory(otherActivity, otherOwner, null, "Foreign")).Value;

        (await CreateCategory(activity, owner, foreign, "Child")).Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    [Fact]
    public async Task Only_holders_of_Products_Manage_may_change_units_and_categories()
    {
        var (activity, owner) = await NewActivity();
        var cashier = await AddMember(activity, SystemRoles.Cashier); // Products.View only

        (await Units(activity, cashier)).ShouldNotBeEmpty();
        (await CreateUnit(activity, cashier, "NOPE")).Error!.Code.ShouldBe("ROL-6");
        (await CreateCategory(activity, cashier, null, "Nope")).Error!.Code.ShouldBe("ROL-6");
    }

    private async Task<IReadOnlyList<UnitView>> Units(Guid activity, Guid user) =>
        (await Call<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(activity, user, new ListUnitsQuery())).Value;

    private Task<Result<Guid>> CreateUnit(Guid activity, Guid user, string code) =>
        Call<CreateUnitCommand, Result<Guid>>(activity, user, new CreateUnitCommand(code, $"Unit {code}", null, false));

    private Task<Result<Guid>> CreateCategory(Guid activity, Guid user, Guid? parent, string name, string? code = null) =>
        Call<CreateCategoryCommand, Result<Guid>>(activity, user, new CreateCategoryCommand(parent, code, name, null));

    private Task<Result> Move(Guid activity, Guid user, Guid id, Guid? parent)
    {
        // keep the current name: the command carries it
        return Call<UpdateCategoryCommand, Result>(activity, user, new UpdateCategoryCommand(id, "Renamed", null, parent));
    }

    private Task<Result> SetCategory(Guid activity, Guid user, Guid id, bool active) =>
        Call<SetCategoryStatusCommand, Result>(activity, user, new SetCategoryStatusCommand(id, active));

    private Task<TResult> Call<TRequest, TResult>(Guid activity, Guid user, TRequest request) => _host.Run<TRequest, TResult>(user, request, activity);

    private async Task<(Guid Activity, Guid Owner)> NewActivity()
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Catalog Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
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
