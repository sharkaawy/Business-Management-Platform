using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Inventory;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Inventory;
using Bmp.Domain.Platform;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>CNT-1..4, STK-9, ROL-5: stock counts, their snapshot, recomputation and the adjustment they leave behind.</summary>
public sealed class StockCountTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task Starting_a_count_snapshots_every_balance_in_the_warehouse()
    {
        var s = await Setup();
        var shelf = await AddLocation(s, "A1");
        await Opening(s, 10, 2m);
        await Receive(s, 4, 2m, shelf);
        var count = await CreateCount(s);

        (await Start(s, count)).IsSuccess.ShouldBeTrue();

        var view = (await Get(s, count)).Value;
        view.Status.ShouldBe(StockCountStatus.InProgress);
        view.Lines.Select(l => (l.LocationId, l.SystemAtStart, l.Counted)).ShouldBe([(null, 10m, null), (shelf, 4m, null)], ignoreOrder: true);
    }

    [Fact]
    public async Task An_approved_count_sets_each_balance_to_the_counted_quantity_and_leaves_a_count_adjustment()
    {
        var s = await Setup();
        var other = await NewProduct(s);
        await Opening(s, 10, 5m);
        await Opening(s, 6, 3m, other);
        var count = await CreateStarted(s);

        await Record(s, count, new CountedLine(s.Product, null, 7m), new CountedLine(other, null, 9m));
        (await Submit(s, count)).IsSuccess.ShouldBeTrue();
        (await Approve(s.Accountant, s, count)).IsSuccess.ShouldBeTrue();

        (await Balance(s, s.Product)).ShouldBe(7m);
        (await Balance(s, other)).ShouldBe(9m);

        var view = (await Get(s, count)).Value;
        view.Status.ShouldBe(StockCountStatus.Approved);
        view.Lines.Single(l => l.ProductId == s.Product).FinalDifference.ShouldBe(-3m);
        view.Lines.Single(l => l.ProductId == other).FinalDifference.ShouldBe(3m);

        await using var db = fixture.Create(s.Activity).Db;
        var movements = await db.Set<StockMovement>().Where(m => m.ReferenceType == StockReferenceType.StockCount && m.ReferenceId == count).ToListAsync();
        movements.Select(m => (m.ProductId, m.MovementType, m.Quantity.Value)).ShouldBe(
            [(s.Product, StockMovementType.StockCountOut, 3m), (other, StockMovementType.StockCountIn, 3m)], ignoreOrder: true);
        movements.Single(m => m.ProductId == other).UnitCost.Value.ShouldBe(3m); // an increase is valued at the warehouse's average

        var adjustment = (await _host.Run<GetAdjustmentQuery, Result<AdjustmentView>>(s.Owner, new GetAdjustmentQuery(view.AdjustmentId!.Value), s.Activity)).Value;
        (adjustment.Kind, adjustment.Status, adjustment.Reason).ShouldBe((AdjustmentKind.Count, AdjustmentStatus.Posted, AdjustmentReason.Count));
        adjustment.Lines.Select(l => l.Quantity).OrderBy(q => q).ShouldBe([-3m, 3m]);
        await using var check = fixture.Create(s.Activity).Db;
        (await check.Set<StockAdjustment>().SingleAsync(a => a.Id == view.AdjustmentId)).StockCountId.ShouldBe(count);
    }

    [Fact]
    public async Task The_difference_is_recomputed_against_the_live_balance_at_approval()
    {
        var s = await Setup();
        await Opening(s, 10, 1m);
        var count = await CreateStarted(s);

        await Adjust(s, -2m);                       // the warehouse keeps trading: 10 -> 8 after the snapshot
        await Record(s, count, new CountedLine(s.Product, null, 7m));
        await Submit(s, count);
        (await Approve(s.Accountant, s, count)).IsSuccess.ShouldBeTrue();

        (await Balance(s, s.Product)).ShouldBe(7m);                                   // the shelf is the truth
        var line = (await Get(s, count)).Value.Lines.Single();
        (line.SystemAtStart, line.SystemAtApproval, line.FinalDifference).ShouldBe((10m, 8m, -1m)); // -1, not -3
    }

    [Fact]
    public async Task Uncounted_lines_are_left_alone_and_a_count_with_no_differences_posts_nothing()
    {
        var s = await Setup();
        var other = await NewProduct(s);
        await Opening(s, 10, 1m);
        await Opening(s, 5, 1m, other);
        var count = await CreateStarted(s);

        await Record(s, count, new CountedLine(s.Product, null, 10m)); // the other product is not counted
        await Submit(s, count);
        await Approve(s.Accountant, s, count);

        (await Balance(s, other)).ShouldBe(5m);
        var view = (await Get(s, count)).Value;
        (view.Status, view.AdjustmentId).ShouldBe((StockCountStatus.Approved, null));
        await using var db = fixture.Create(s.Activity).Db;
        (await db.Set<StockMovement>().CountAsync(m => m.ReferenceId == count)).ShouldBe(0);
    }

    [Fact]
    public async Task A_product_that_was_not_in_the_snapshot_can_be_counted_and_is_found()
    {
        var s = await Setup();
        var found = await NewProduct(s);
        var count = await CreateStarted(s); // empty warehouse

        (await Record(s, count, new CountedLine(found, null, 4m))).IsSuccess.ShouldBeTrue();
        (await Record(s, count, new CountedLine(await NewProduct(s, track: false), null, 1m))).Error!.Code.ShouldBe("MST-3");
        await Submit(s, count);
        await Approve(s.Accountant, s, count);

        (await Balance(s, found)).ShouldBe(4m);
        var line = (await Get(s, count)).Value.Lines.Single();
        (line.SystemAtStart, line.SystemAtApproval, line.FinalDifference).ShouldBe((0m, 0m, 4m));
    }

    [Fact]
    public async Task Counting_works_per_location()
    {
        var s = await Setup();
        var shelf = await AddLocation(s, "A1");
        await Opening(s, 10, 1m);
        await Receive(s, 4, 1m, shelf);
        var count = await CreateStarted(s);

        await Record(s, count, new CountedLine(s.Product, null, 10m), new CountedLine(s.Product, shelf, 1m));
        await Submit(s, count);
        await Approve(s.Accountant, s, count);

        await using var db = fixture.Create(s.Activity).Db;
        var balances = await db.Set<StockBalance>().Where(b => b.ProductId == s.Product).ToListAsync();
        balances.Select(b => (b.LocationId, b.Quantity.Value)).ShouldBe([(null, 10m), (shelf, 1m)], ignoreOrder: true);
    }

    [Fact]
    public async Task Only_one_count_is_open_per_warehouse_and_it_is_released_by_approval_or_cancel()
    {
        var s = await Setup();
        await Opening(s, 1, 1m);
        var first = await CreateCount(s);

        (await _host.Run<CreateCountCommand, Result<Guid>>(s.Storekeeper, new CreateCountCommand(s.Warehouse), s.Activity)).Error!.Code.ShouldBe("CNT-4");

        (await _host.Run<CancelCountCommand, Result>(s.Storekeeper, new CancelCountCommand(first), s.Activity)).IsSuccess.ShouldBeTrue();
        var second = await CreateStarted(s);
        (await _host.Run<CreateCountCommand, Result<Guid>>(s.Storekeeper, new CreateCountCommand(s.Warehouse), s.Activity)).Error!.Code.ShouldBe("CNT-4");

        await Record(s, second, new CountedLine(s.Product, null, 1m));
        await Submit(s, second);
        await Approve(s.Accountant, s, second);
        (await _host.Run<CreateCountCommand, Result<Guid>>(s.Storekeeper, new CreateCountCommand(s.Warehouse), s.Activity)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task In_freeze_mode_the_warehouse_stops_moving_until_the_count_ends()
    {
        var s = await Setup();
        await Opening(s, 10, 1m);
        await SetMode(s, StockCountMode.Freeze);
        var count = await CreateStarted(s);

        (await FrozenAsync(s)).ShouldBeTrue();
        (await TryAdjust(s, -1m)).Error!.Code.ShouldBe("CNT-2");

        await Record(s, count, new CountedLine(s.Product, null, 9m));
        await Submit(s, count);
        (await Approve(s.Accountant, s, count)).IsSuccess.ShouldBeTrue(); // the count itself may post into the frozen warehouse

        (await FrozenAsync(s)).ShouldBeFalse();
        (await Balance(s, s.Product)).ShouldBe(9m);
        (await TryAdjust(s, -1m)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Cancelling_a_frozen_count_unfreezes_the_warehouse()
    {
        var s = await Setup();
        await SetMode(s, StockCountMode.Freeze);
        var count = await CreateStarted(s);
        (await FrozenAsync(s)).ShouldBeTrue();

        await _host.Run<CancelCountCommand, Result>(s.Storekeeper, new CancelCountCommand(count), s.Activity);

        (await FrozenAsync(s)).ShouldBeFalse();
    }

    [Fact]
    public async Task The_workflow_is_enforced_in_order_and_input_is_validated()
    {
        var s = await Setup();
        await Opening(s, 10, 1m);
        var count = await CreateCount(s);

        (await Record(s, count, new CountedLine(s.Product, null, 1m))).Error!.Code.ShouldBe("CNT-1"); // not started
        (await Submit(s, count)).Error!.Code.ShouldBe("CNT-1");
        await Start(s, count);
        (await Start(s, count)).Error!.Code.ShouldBe("CNT-1");
        (await Submit(s, count)).Error!.Code.ShouldBe("CNT-1");                                          // nothing counted yet
        (await Record(s, count, new CountedLine(s.Product, null, -1m))).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Record(s, count, new CountedLine(s.Product, null, 1.0005m))).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Record(s, count, new CountedLine(s.Product, null, 1m), new CountedLine(s.Product, null, 2m))).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Approve(s.Accountant, s, count)).Error!.Code.ShouldBe("CNT-1");                           // not submitted
    }

    [Fact]
    public async Task Approval_needs_a_different_user_and_the_approve_permission()
    {
        var s = await Setup();
        await Opening(s, 10, 1m);
        var count = await CreateStarted(s);
        await Record(s, count, new CountedLine(s.Product, null, 9m));
        await Submit(s, count);

        (await Approve(s.Storekeeper, s, count)).Error!.Code.ShouldBe("ROL-6");   // counts, does not approve
        (await _host.Run<CreateCountCommand, Result<Guid>>(s.Accountant, new CreateCountCommand(s.Warehouse), s.Activity)).Error!.Code.ShouldBe("ROL-6");

        await SetSelfApproval(s, false);
        var own = await _host.Run<ApproveCountCommand, Result>(s.Owner, new ApproveCountCommand(count), s.Activity);
        own.IsSuccess.ShouldBeTrue(); // the owner did not create this count, so a different user approves it
    }

    [Fact]
    public async Task The_creator_cannot_approve_their_own_count_unless_self_approval_is_allowed()
    {
        var s = await Setup();
        await Opening(s, 10, 1m);
        var count = (await _host.Run<CreateCountCommand, Result<Guid>>(s.Owner, new CreateCountCommand(s.Warehouse), s.Activity)).Value;
        await _host.Run<StartCountCommand, Result>(s.Owner, new StartCountCommand(count), s.Activity);
        await _host.Run<RecordCountCommand, Result>(s.Owner, new RecordCountCommand(count, [new CountedLine(s.Product, null, 9m)]), s.Activity);
        await _host.Run<SubmitCountCommand, Result>(s.Owner, new SubmitCountCommand(count), s.Activity);

        (await _host.Run<ApproveCountCommand, Result>(s.Owner, new ApproveCountCommand(count), s.Activity)).Error!.Code.ShouldBe("ROL-5");

        await SetSelfApproval(s, true);
        (await _host.Run<ApproveCountCommand, Result>(s.Owner, new ApproveCountCommand(count), s.Activity)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Counts_of_one_Activity_are_invisible_to_another()
    {
        var s = await Setup();
        var other = await Setup();
        var count = await CreateCount(s);

        (await _host.Run<GetCountQuery, Result<CountView>>(other.Owner, new GetCountQuery(count), other.Activity)).Error!.Type.ShouldBe(ErrorType.NotFound);
        (await _host.Run<ListCountsQuery, Result<IReadOnlyList<CountSummary>>>(other.Owner, new ListCountsQuery(), other.Activity)).Value.ShouldBeEmpty();
    }

    // ---------------------------------------------------------------------------------------------------------------

    private sealed record Scene(Guid Activity, Guid Owner, Guid Accountant, Guid Storekeeper, Guid Warehouse, Guid Product);

    private async Task<Scene> Setup()
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Count Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        var accountant = await AddMember(activity, SystemRoles.Accountant);
        var storekeeper = await AddMember(activity, SystemRoles.Storekeeper);
        var warehouse = (await _host.Run<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(owner, new ListWarehousesQuery(), activity)).Value.Single().Id;
        var scene = new Scene(activity, owner, accountant, storekeeper, warehouse, Guid.Empty);
        return scene with { Product = await NewProduct(scene) };
    }

    private async Task<Guid> PcsId(Scene s) =>
        (await _host.Run<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(s.Owner, new ListUnitsQuery(), s.Activity)).Value.Single(u => u.Code == "PCS").Id;

    private async Task<Guid> NewProduct(Scene s, bool track = true)
    {
        var input = new ProductInput(null, $"Item {Guid.NewGuid():N}", null, ProductType.Goods, null, await PcsId(s), null, track, null);
        return (await _host.Run<CreateProductCommand, Result<Guid>>(s.Owner, new CreateProductCommand(input, null, null, null), s.Activity)).Value;
    }

    private async Task<Guid> AddLocation(Scene s, string code) =>
        (await _host.Run<AddLocationCommand, Result<Guid>>(s.Owner, new AddLocationCommand(s.Warehouse, code, code), s.Activity)).Value;

    private async Task Opening(Scene s, decimal quantity, decimal cost, Guid? product = null) =>
        (await _host.Run<PostOpeningBalanceCommand, Result<Guid>>(
            s.Owner, new PostOpeningBalanceCommand(s.Warehouse, [new StockLineInput(product ?? s.Product, null, await PcsId(s), quantity, cost, null)]), s.Activity))
        .IsSuccess.ShouldBeTrue();

    /// <summary>A found-stock adjustment into one location, once the opening balance exists.</summary>
    private async Task Receive(Scene s, decimal quantity, decimal cost, Guid location)
    {
        var id = (await _host.Run<CreateAdjustmentCommand, Result<Guid>>(
            s.Storekeeper, new CreateAdjustmentCommand(s.Warehouse, AdjustmentReason.Found, "test", [new StockLineInput(s.Product, location, await PcsId(s), quantity, cost, null)]), s.Activity)).Value;
        await _host.Run<SubmitAdjustmentCommand, Result>(s.Storekeeper, new SubmitAdjustmentCommand(id), s.Activity);
        (await _host.Run<ApproveAdjustmentCommand, Result>(s.Accountant, new ApproveAdjustmentCommand(id), s.Activity)).IsSuccess.ShouldBeTrue();
    }

    private async Task<Result> TryAdjust(Scene s, decimal difference)
    {
        var created = await _host.Run<CreateAdjustmentCommand, Result<Guid>>(
            s.Storekeeper, new CreateAdjustmentCommand(s.Warehouse, AdjustmentReason.Loss, "test", [new StockLineInput(s.Product, null, await PcsId(s), difference, difference > 0 ? 1m : null, null)]), s.Activity);
        await _host.Run<SubmitAdjustmentCommand, Result>(s.Storekeeper, new SubmitAdjustmentCommand(created.Value), s.Activity);
        return await _host.Run<ApproveAdjustmentCommand, Result>(s.Accountant, new ApproveAdjustmentCommand(created.Value), s.Activity);
    }

    private async Task Adjust(Scene s, decimal difference) => (await TryAdjust(s, difference)).IsSuccess.ShouldBeTrue();

    private async Task<Guid> CreateCount(Scene s) =>
        (await _host.Run<CreateCountCommand, Result<Guid>>(s.Storekeeper, new CreateCountCommand(s.Warehouse), s.Activity)).Value;

    private async Task<Guid> CreateStarted(Scene s)
    {
        var id = await CreateCount(s);
        (await Start(s, id)).IsSuccess.ShouldBeTrue();
        return id;
    }

    private Task<Result> Start(Scene s, Guid id) => _host.Run<StartCountCommand, Result>(s.Storekeeper, new StartCountCommand(id), s.Activity);

    private Task<Result> Record(Scene s, Guid id, params CountedLine[] lines) =>
        _host.Run<RecordCountCommand, Result>(s.Storekeeper, new RecordCountCommand(id, lines), s.Activity);

    private Task<Result> Submit(Scene s, Guid id) => _host.Run<SubmitCountCommand, Result>(s.Storekeeper, new SubmitCountCommand(id), s.Activity);

    private Task<Result> Approve(Guid user, Scene s, Guid id) => _host.Run<ApproveCountCommand, Result>(user, new ApproveCountCommand(id), s.Activity);

    private Task<Result<CountView>> Get(Scene s, Guid id) => _host.Run<GetCountQuery, Result<CountView>>(s.Owner, new GetCountQuery(id), s.Activity);

    private async Task SetMode(Scene s, StockCountMode mode) =>
        (await _host.Run<UpdateActivitySettingsCommand, Result>(
            s.Owner, new UpdateActivitySettingsCommand(new ActivitySettingsValues(false, false, false, mode, null, 0, null, null)), s.Activity)).IsSuccess.ShouldBeTrue();

    private async Task SetSelfApproval(Scene s, bool allowed) =>
        (await _host.Run<UpdateActivitySettingsCommand, Result>(
            s.Owner, new UpdateActivitySettingsCommand(new ActivitySettingsValues(false, false, allowed, StockCountMode.Recompute, null, 0, null, null)), s.Activity)).IsSuccess.ShouldBeTrue();

    private async Task<bool> FrozenAsync(Scene s)
    {
        await using var db = fixture.Create(s.Activity).Db;
        return await db.Set<Warehouse>().Where(w => w.Id == s.Warehouse).Select(w => w.IsFrozen).SingleAsync();
    }

    private async Task<decimal> Balance(Scene s, Guid product)
    {
        await using var db = fixture.Create(s.Activity).Db;
        return (await db.Set<StockBalance>().Where(b => b.ProductId == product).ToListAsync()).Sum(b => b.Quantity.Value);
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
