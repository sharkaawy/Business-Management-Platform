using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Querying;
using Bmp.Application.Users;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Platform;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>BRN-1..9, WRH, ACT-2 (seed), PLN-8 (MAX_BRANCHES, MAX_WAREHOUSES): branches, warehouses and locations.</summary>
public sealed class BranchManagementTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task A_new_Activity_starts_with_its_main_branch_and_default_warehouse()
    {
        var (activity, owner) = await NewActivity();

        var branches = (await Call<ListBranchesQuery, Result<IReadOnlyList<BranchView>>>(activity, owner, new ListBranchesQuery())).Value;
        var warehouses = (await Call<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(activity, owner, new ListWarehousesQuery())).Value;

        var main = branches.Single();
        main.IsMain.ShouldBeTrue();
        main.Code.ShouldBe("MAIN");
        main.Status.ShouldBe(RecordStatus.Active);
        warehouses.Single().BranchId.ShouldBe(main.Id);
        warehouses.Single().Code.ShouldBe("MAIN-WH");
    }

    [Fact]
    public async Task Branch_codes_are_unique_per_Activity_whatever_their_case()
    {
        var (activity, owner) = await NewActivity(); // trial: MAX_BRANCHES = 1, so give the Activity room first
        await Override(activity, LimitKeys.MaxBranches, 5);

        (await CreateBranch(activity, owner, "dubai")).IsSuccess.ShouldBeTrue();
        (await CreateBranch(activity, owner, "DUBAI")).Error!.Type.ShouldBe(ErrorType.Conflict);
        (await CreateBranch(activity, owner, "MAIN")).Error!.Code.ShouldBe("BRN-2");
        (await CreateBranch(activity, owner, "bad code!")).Error!.Type.ShouldBe(ErrorType.Validation);
    }

    [Fact]
    public async Task The_trial_plan_allows_one_branch_and_two_warehouses()
    {
        var (activity, owner) = await NewActivity();

        (await CreateBranch(activity, owner, "SECOND")).Error!.Code.ShouldBe("PLN-8");

        var main = await MainBranch(activity);
        (await CreateWarehouse(activity, owner, main, "WH2")).IsSuccess.ShouldBeTrue(); // 1 of 2 used by the seed
        (await CreateWarehouse(activity, owner, main, "WH3")).Error!.Code.ShouldBe("PLN-8");
    }

    [Fact]
    public async Task The_main_branch_cannot_be_deactivated_but_the_main_flag_can_move()
    {
        var (activity, owner) = await NewActivity();
        await Override(activity, LimitKeys.MaxBranches, 5);
        var main = await MainBranch(activity);
        var second = (await CreateBranch(activity, owner, "SECOND")).Value;
        await DeactivateAllWarehouses(activity, owner, except: null); // so only the main-flag rule is in play

        (await Call<DeactivateBranchCommand, Result>(activity, owner, new DeactivateBranchCommand(main))).Error!.Code.ShouldBeOneOf("BRN-1", "BRN-8");

        (await Call<SetMainBranchCommand, Result>(activity, owner, new SetMainBranchCommand(second))).IsSuccess.ShouldBeTrue();
        var branches = (await Call<ListBranchesQuery, Result<IReadOnlyList<BranchView>>>(activity, owner, new ListBranchesQuery())).Value;
        branches.Count(b => b.IsMain).ShouldBe(1);
        branches.Single(b => b.IsMain).Id.ShouldBe(second);
    }

    [Fact]
    public async Task A_branch_with_active_warehouses_is_not_deactivated_and_an_inactive_one_cannot_be_main()
    {
        var (activity, owner) = await NewActivity();
        await Override(activity, LimitKeys.MaxBranches, 5);
        var second = (await CreateBranch(activity, owner, "SECOND")).Value;
        var warehouse = (await CreateWarehouse(activity, owner, second, "SEC-WH")).Value;

        (await Call<DeactivateBranchCommand, Result>(activity, owner, new DeactivateBranchCommand(second))).Error!.Code.ShouldBe("BRN-8");

        (await Call<DeactivateWarehouseCommand, Result>(activity, owner, new DeactivateWarehouseCommand(warehouse))).IsSuccess.ShouldBeTrue();
        (await Call<DeactivateBranchCommand, Result>(activity, owner, new DeactivateBranchCommand(second))).IsSuccess.ShouldBeTrue();
        (await Call<SetMainBranchCommand, Result>(activity, owner, new SetMainBranchCommand(second))).Error!.Code.ShouldBe("BRN-1");
        (await CreateWarehouse(activity, owner, second, "LATE")).Error!.Code.ShouldBe("BRN-8"); // an inactive branch takes no new warehouses
    }

    [Fact]
    public async Task Reactivating_a_branch_respects_the_limit()
    {
        var (activity, owner) = await NewActivity();
        await Override(activity, LimitKeys.MaxBranches, 2);
        var second = (await CreateBranch(activity, owner, "SECOND")).Value;
        (await Call<DeactivateBranchCommand, Result>(activity, owner, new DeactivateBranchCommand(second))).IsSuccess.ShouldBeTrue();
        (await CreateBranch(activity, owner, "THIRD")).IsSuccess.ShouldBeTrue(); // takes the freed place

        (await Call<ActivateBranchCommand, Result>(activity, owner, new ActivateBranchCommand(second))).Error!.Code.ShouldBe("PLN-8");
    }

    [Fact]
    public async Task Warehouse_codes_are_unique_each_belongs_to_one_branch_and_the_last_active_one_stays()
    {
        var (activity, owner) = await NewActivity();
        var main = await MainBranch(activity);
        var warehouse = (await CreateWarehouse(activity, owner, main, "wh-2")).Value;

        (await CreateWarehouse(activity, owner, main, "WH-2")).Error!.Type.ShouldBe(ErrorType.Conflict);
        (await CreateWarehouse(activity, owner, Guid.NewGuid(), "WH-9")).Error!.Type.ShouldBe(ErrorType.NotFound);

        (await Call<DeactivateWarehouseCommand, Result>(activity, owner, new DeactivateWarehouseCommand(warehouse))).IsSuccess.ShouldBeTrue();
        var seeded = (await Call<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(activity, owner, new ListWarehousesQuery())).Value.Single(w => w.Code == "MAIN-WH");
        (await Call<DeactivateWarehouseCommand, Result>(activity, owner, new DeactivateWarehouseCommand(seeded.Id))).Error!.Code.ShouldBe("WRH-3");
    }

    [Fact]
    public async Task Locations_have_unique_codes_per_warehouse_and_can_be_switched_off()
    {
        var (activity, owner) = await NewActivity();
        var warehouse = (await Call<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(activity, owner, new ListWarehousesQuery())).Value.Single().Id;

        var location = (await Call<AddLocationCommand, Result<Guid>>(activity, owner, new AddLocationCommand(warehouse, "a-1", "Aisle 1"))).Value;
        (await Call<AddLocationCommand, Result<Guid>>(activity, owner, new AddLocationCommand(warehouse, "A-1", "Again"))).Error!.Type.ShouldBe(ErrorType.Conflict);
        (await Call<SetLocationStatusCommand, Result>(activity, owner, new SetLocationStatusCommand(warehouse, location, false))).IsSuccess.ShouldBeTrue();

        var view = (await Call<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(activity, owner, new ListWarehousesQuery())).Value.Single();
        view.Locations.Single().Code.ShouldBe("A-1");
        view.Locations.Single().Status.ShouldBe(RecordStatus.Inactive);
        (await Call<SetLocationStatusCommand, Result>(activity, owner, new SetLocationStatusCommand(warehouse, Guid.NewGuid(), true))).Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    [Fact]
    public async Task Members_are_limited_to_assigned_branches_and_one_branch_becomes_their_default()
    {
        var (activity, owner) = await NewActivity();
        await Override(activity, LimitKeys.MaxBranches, 5);
        var main = await MainBranch(activity);
        var second = (await CreateBranch(activity, owner, "SECOND")).Value;
        var cashier = await AddMember(activity, SystemRoles.Cashier);

        (await Call<AssignMemberBranchesCommand, Result>(activity, owner, new AssignMemberBranchesCommand(cashier.MembershipId, [second]))).IsSuccess.ShouldBeTrue();
        await using (var db = fixture.Create(activity).Db)
        {
            var membership = await db.Set<ActivityMembership>().SingleAsync(m => m.Id == cashier.MembershipId);
            membership.BranchScope.ShouldBe(BranchScope.Assigned);
            membership.DefaultBranchId.ShouldBe(second); // BRN-9
        }

        (await Call<AssignMemberBranchesCommand, Result>(activity, owner, new AssignMemberBranchesCommand(cashier.MembershipId, [main, second]))).IsSuccess.ShouldBeTrue();
        var listed = (await Call<ListMembersQuery, Result<PagedResult<MemberView>>>(activity, owner, new ListMembersQuery())).Value.Items.Single(m => m.MembershipId == cashier.MembershipId);
        listed.Branches.Order().ShouldBe(new[] { "Main Branch", "Branch SECOND" }.Order());
        await using (var db = fixture.Create(activity).Db)
        {
            (await db.Set<ActivityMembership>().SingleAsync(m => m.Id == cashier.MembershipId)).DefaultBranchId.ShouldBeNull();
        }

        // back to "All branches": the assignment list is cleared
        (await Call<SetMemberBranchScopeCommand, Result>(activity, owner, new SetMemberBranchScopeCommand(cashier.MembershipId, BranchScope.All))).IsSuccess.ShouldBeTrue();
        await using var check = fixture.Create(activity).Db;
        (await check.Set<ActivityMembershipBranch>().CountAsync(a => a.MembershipId == cashier.MembershipId)).ShouldBe(0);
    }

    [Fact]
    public async Task Branch_assignment_is_validated_and_owners_are_never_narrowed()
    {
        var (activity, owner) = await NewActivity();
        var main = await MainBranch(activity);
        var cashier = await AddMember(activity, SystemRoles.Cashier);
        var ownerMembership = (await Call<ListMembersQuery, Result<PagedResult<MemberView>>>(activity, owner, new ListMembersQuery())).Value.Items.First(m => m.IsPrimaryOwner);

        (await Call<AssignMemberBranchesCommand, Result>(activity, owner, new AssignMemberBranchesCommand(cashier.MembershipId, []))).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Call<AssignMemberBranchesCommand, Result>(activity, owner, new AssignMemberBranchesCommand(cashier.MembershipId, [Guid.NewGuid()]))).Error!.Type.ShouldBe(ErrorType.NotFound);
        (await Call<AssignMemberBranchesCommand, Result>(activity, owner, new AssignMemberBranchesCommand(ownerMembership.MembershipId, [main]))).Error!.Code.ShouldBe("BRN-3");
    }

    [Fact]
    public async Task Only_holders_of_the_branch_and_warehouse_permissions_may_manage()
    {
        var (activity, owner) = await NewActivity();
        var main = await MainBranch(activity);
        var cashier = await AddMember(activity, SystemRoles.Cashier);   // views branches and warehouses, manages neither
        var storekeeper = await AddMember(activity, SystemRoles.Storekeeper); // Warehouses.Manage but not Branches.Manage

        (await Call<ListBranchesQuery, Result<IReadOnlyList<BranchView>>>(activity, cashier.Id, new ListBranchesQuery())).IsSuccess.ShouldBeTrue();
        (await CreateBranch(activity, cashier.Id, "NOPE")).Error!.Code.ShouldBe("ROL-6");
        (await CreateWarehouse(activity, cashier.Id, main, "NOPE")).Error!.Code.ShouldBe("ROL-6");
        (await CreateBranch(activity, storekeeper.Id, "NOPE")).Error!.Code.ShouldBe("ROL-6");
        (await CreateWarehouse(activity, storekeeper.Id, main, "SK-WH")).IsSuccess.ShouldBeTrue();
    }

    private Task<Result<Guid>> CreateBranch(Guid activity, Guid user, string code) =>
        Call<CreateBranchCommand, Result<Guid>>(activity, user, new CreateBranchCommand(code, $"Branch {code}", null, null, null, null));

    private Task<Result<Guid>> CreateWarehouse(Guid activity, Guid user, Guid branch, string code) =>
        Call<CreateWarehouseCommand, Result<Guid>>(activity, user, new CreateWarehouseCommand(branch, code, $"Warehouse {code}", null, null));

    private async Task DeactivateAllWarehouses(Guid activity, Guid owner, Guid? except)
    {
        // keep one active (the last one cannot go), switch the rest off so a branch can be deactivated in isolation
        var warehouses = (await Call<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(activity, owner, new ListWarehousesQuery())).Value;
        foreach (var warehouse in warehouses.Where(w => w.Id != except && w.Status == RecordStatus.Active).Skip(1))
        {
            await Call<DeactivateWarehouseCommand, Result>(activity, owner, new DeactivateWarehouseCommand(warehouse.Id));
        }
    }

    private async Task Override(Guid activity, string key, long value) =>
        (await _host.Run<Bmp.Application.Subscriptions.SetLimitOverrideCommand, Result>(
            Guid.NewGuid(), new Bmp.Application.Subscriptions.SetLimitOverrideCommand(activity, key, value, "Test room", null), platformAdmin: true))
        .IsSuccess.ShouldBeTrue();

    private async Task<Guid> MainBranch(Guid activity)
    {
        await using var db = fixture.Create(activity).Db;
        return await db.Set<Branch>().Where(b => b.IsMain).Select(b => b.Id).SingleAsync();
    }

    private Task<TResult> Call<TRequest, TResult>(Guid activity, Guid user, TRequest request) => _host.Run<TRequest, TResult>(user, request, activity);

    private async Task<(Guid Activity, Guid Owner)> NewActivity()
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Branch Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        return (activity, owner);
    }

    private async Task<(Guid Id, Guid MembershipId)> AddMember(Guid activity, string systemRole)
    {
        var user = await fixture.NewUser();
        await using var db = fixture.Create(activity).Db;
        var role = await db.Set<Role>().SingleAsync(r => r.SystemRoleKey == systemRole);
        var membership = ActivityMembership.Member(user, BranchScope.All);
        db.Add(membership);
        membership.AssignRole(role.Id, fixture.Clock.UtcNow.UtcDateTime, fixture.User.UserId);
        await db.SaveChangesAsync();
        return (user, membership.Id);
    }
}
