using Bmp.Application.Abstractions;
using Bmp.Application.Activities;
using Bmp.Application.Branches;
using Bmp.Application.Inventory;
using Bmp.Domain.Common;
using Bmp.Domain.Inventory;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>BRN-3, BRN-4: once a member is limited to some branches, every query for a branch-scoped document is limited with them.</summary>
public sealed class BranchScopeFilterTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task A_restricted_scope_sees_only_the_documents_of_its_branches_and_an_empty_one_sees_none()
    {
        var tenant = fixture.NewTenant();
        var first = await AdjustmentLeakSeed.AdjustmentAsync(fixture, tenant);  // each seed makes its own branch
        var second = await AdjustmentLeakSeed.AdjustmentAsync(fixture, tenant);
        var transfer = await TransferLeakSeed.TransferAsync(fixture, tenant);
        var branchOfFirst = await BranchOf<StockAdjustment>(tenant, first);

        (await Visible<StockAdjustment>(tenant, restrictTo: null)).ShouldBe([first, second], ignoreOrder: true); // unrestricted: Owner, scope All, a job
        (await Visible<StockAdjustment>(tenant, restrictTo: [branchOfFirst])).ShouldBe([first]);
        (await Visible<StockAdjustment>(tenant, restrictTo: [])).ShouldBeEmpty(); // assigned to nothing: fail closed
        (await Visible<StockTransfer>(tenant, restrictTo: [])).ShouldBeEmpty();
        (await Visible<StockTransfer>(tenant, restrictTo: null)).ShouldBe([transfer]);
        (await Visible<StockMovement>(tenant, restrictTo: [])).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_tenant_context_answers_for_the_branches_it_was_restricted_to()
    {
        var tenant = fixture.NewTenant();
        var branch = Guid.NewGuid();
        using var scope = _host.Scope(Guid.NewGuid(), tenant);
        var context = scope.ServiceProvider.GetRequiredService<ITenantContext>();

        context.CanAccessBranch(branch).ShouldBeTrue(); // not restricted yet
        scope.ServiceProvider.GetRequiredService<ITenantScope>().RestrictBranches(new HashSet<Guid> { branch });

        context.CanAccessBranch(branch).ShouldBeTrue();
        context.CanAccessBranch(Guid.NewGuid()).ShouldBeFalse();
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Parallel_attempts_to_open_a_count_in_one_warehouse_give_one_count_and_clean_CNT_4_answers()
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Race Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        var warehouse = (await _host.Run<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(owner, new ListWarehousesQuery(), activity)).Value.Single().Id;

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => _host.Run<CreateCountCommand, Result<Guid>>(owner, new CreateCountCommand(warehouse), activity))));

        results.Count(r => r.IsSuccess).ShouldBe(1);
        results.Where(r => r.IsFailure).ShouldAllBe(r => r.Error!.Code == "CNT-4");
    }

    [Fact]
    public async Task Balances_and_valuations_follow_their_warehouses_branch()
    {
        var tenant = fixture.NewTenant();
        var first = await StockLeakSeed.BalanceAsync(fixture, tenant);   // each seed makes its own branch and warehouse
        var second = await StockLeakSeed.BalanceAsync(fixture, tenant);
        var branchOfFirst = await BranchOfBalance(tenant, first);

        (await Visible<StockBalance>(tenant, restrictTo: null)).ShouldBe([first, second], ignoreOrder: true);
        (await Visible<StockBalance>(tenant, restrictTo: [branchOfFirst])).ShouldBe([first]);
        (await Visible<StockBalance>(tenant, restrictTo: [])).ShouldBeEmpty();
        (await Visible<StockValuation>(tenant, restrictTo: [])).ShouldBeEmpty();
    }

    private async Task<Guid> BranchOfBalance(Guid tenant, Guid balanceId)
    {
        await using var db = fixture.Create(tenant).Db;
        var warehouse = await db.Set<StockBalance>().Where(b => b.Id == balanceId).Select(b => b.WarehouseId).SingleAsync();
        return await db.Set<Bmp.Domain.Core.Warehouse>().Where(w => w.Id == warehouse).Select(w => w.BranchId).SingleAsync();
    }

    private async Task<Guid> BranchOf<T>(Guid tenant, Guid id)
        where T : TenantEntity, IBranchScoped
    {
        await using var db = fixture.Create(tenant).Db;
        return await db.Set<T>().Where(e => e.Id == id).Select(e => e.BranchId).SingleAsync();
    }

    private async Task<List<Guid>> Visible<T>(Guid tenant, Guid[]? restrictTo)
        where T : TenantEntity
    {
        using var scope = _host.Scope(Guid.NewGuid(), tenant);
        scope.ServiceProvider.GetRequiredService<ITenantScope>().RestrictBranches(restrictTo?.ToHashSet());
        return await scope.ServiceProvider.GetRequiredService<IAppDbContext>().Set<T>().Select(e => e.Id).ToListAsync();
    }
}
