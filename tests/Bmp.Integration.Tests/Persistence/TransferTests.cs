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

/// <summary>TRF-1..4, STK-15, ROL-5, P-4: transfers between warehouses.</summary>
public sealed class TransferTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task A_posted_transfer_moves_stock_out_and_in_at_the_sources_average_cost()
    {
        var s = await Setup();
        await Receive(s, s.Main, 10, 4m);
        await Receive(s, s.Main, 10, 6m); // average 5

        var id = await CreateApproved(s, Line(s, 4));
        (await Post(s.Storekeeper, s, id)).IsSuccess.ShouldBeTrue();

        (await Balance(s, s.Main)).ShouldBe(16m);
        (await Balance(s, s.Second)).ShouldBe(4m);
        await using var db = fixture.Create(s.Activity).Db;
        var movements = await db.Set<StockMovement>().Where(m => m.ReferenceType == StockReferenceType.StockTransfer && m.ReferenceId == id).ToListAsync();
        movements.Select(m => (m.MovementType, m.WarehouseId, m.UnitCost.Value, m.TotalCost.Amount)).ToHashSet().ShouldBe(
            [(StockMovementType.TransferOut, s.Main, 5m, 20m), (StockMovementType.TransferIn, s.Second, 5m, 20m)], ignoreOrder: true);
        var destination = await db.Set<StockValuation>().SingleAsync(v => v.WarehouseId == s.Second && v.ProductId == s.Product);
        (destination.AverageCost.Value, destination.TotalValue.Amount).ShouldBe((5m, 20m)); // STK-15
        var source = await db.Set<StockValuation>().SingleAsync(v => v.WarehouseId == s.Main && v.ProductId == s.Product);
        (source.Quantity.Value, source.TotalValue.Amount).ShouldBe((16m, 80m));

        var view = (await Get(s.Owner, s, id)).Value;
        (view.Status, view.Number).ShouldBe((TransferStatus.Posted, view.Number));
        view.Number.ShouldStartWith("TRF-");
        view.Lines.Single().UnitCost.ShouldBe(5m);
    }

    [Fact]
    public async Task Transfers_move_between_the_chosen_locations()
    {
        var s = await Setup();
        var shelfA = await AddLocation(s, s.Main, "A1");
        var shelfB = await AddLocation(s, s.Second, "B1");
        await Receive(s, s.Main, 10, 1m, shelfA);

        var id = await CreateApproved(s, Line(s, 6) with { SourceLocationId = shelfA, DestinationLocationId = shelfB });
        (await Post(s.Storekeeper, s, id)).IsSuccess.ShouldBeTrue();

        await using var db = fixture.Create(s.Activity).Db;
        var balances = await db.Set<StockBalance>().Where(b => b.ProductId == s.Product).ToListAsync();
        balances.Select(b => (b.WarehouseId, b.LocationId, b.Quantity.Value)).OrderBy(b => b.Item3).ShouldBe(
            [(s.Main, (Guid?)shelfA, 4m), (s.Second, (Guid?)shelfB, 6m)], ignoreOrder: true);
    }

    [Fact]
    public async Task A_transfer_needs_two_different_warehouses_of_this_Activity_and_valid_lines()
    {
        var s = await Setup();
        var other = await Setup();

        (await Create(s.Storekeeper, s, s.Main, s.Main, Line(s, 1))).Error!.Code.ShouldBe("TRF-1");
        (await Create(s.Storekeeper, s, s.Main, other.Main, Line(s, 1))).Error!.Type.ShouldBe(ErrorType.NotFound);
        (await Create(s.Storekeeper, s, s.Main, s.Second)).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Create(s.Storekeeper, s, s.Main, s.Second, Line(s, 0))).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Create(s.Storekeeper, s, s.Main, s.Second, Line(s, -2))).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Create(s.Storekeeper, s, s.Main, s.Second, Line(s, 1) with { ProductId = await NewProduct(s, track: false) })).Error!.Code.ShouldBe("MST-3");
    }

    [Fact]
    public async Task Approval_needs_a_different_user_unless_self_approval_is_allowed_and_posting_needs_approval()
    {
        var s = await Setup();
        await Receive(s, s.Main, 5, 1m);
        var id = (await Create(s.Owner, s, s.Main, s.Second, Line(s, 1))).Value;

        (await Post(s.Owner, s, id)).Error!.Code.ShouldBe("TRF-4");        // still a draft
        (await Approve(s.Owner, s, id)).Error!.Code.ShouldBe("ROL-5");

        await SetSelfApproval(s, true);
        (await Approve(s.Owner, s, id)).IsSuccess.ShouldBeTrue();
        (await Post(s.Owner, s, id)).IsSuccess.ShouldBeTrue();
        (await Post(s.Owner, s, id)).Error!.Code.ShouldBe("TRF-4");        // already posted
    }

    [Fact]
    public async Task Without_enough_stock_the_transfer_stays_approved_and_nothing_moves()
    {
        var s = await Setup();
        await Receive(s, s.Main, 2, 1m);
        var id = await CreateApproved(s, Line(s, 5));

        (await Post(s.Storekeeper, s, id)).Error!.Code.ShouldBe("STK-10");

        (await Get(s.Owner, s, id)).Value.Status.ShouldBe(TransferStatus.Approved);
        (await Balance(s, s.Main)).ShouldBe(2m);
        (await Balance(s, s.Second)).ShouldBe(0m);
        await using var db = fixture.Create(s.Activity).Db;
        (await db.Set<StockMovement>().CountAsync(m => m.ReferenceId == id)).ShouldBe(0);
    }

    [Fact]
    public async Task A_second_line_that_fails_rolls_the_whole_transfer_back()
    {
        var s = await Setup();
        var other = await NewProduct(s);
        await Receive(s, s.Main, 5, 1m);
        var id = await CreateApproved(s, Line(s, 2), Line(s, 1) with { ProductId = other }); // nothing of the second product

        (await Post(s.Storekeeper, s, id)).Error!.Code.ShouldBe("STK-10");

        (await Balance(s, s.Main)).ShouldBe(5m);
        (await Balance(s, s.Second)).ShouldBe(0m);
    }

    [Fact]
    public async Task A_posted_transfer_is_undone_by_a_reverse_transfer_once()
    {
        var s = await Setup();
        await Receive(s, s.Main, 10, 3m);
        var id = await CreateApproved(s, Line(s, 4));
        await Post(s.Storekeeper, s, id);

        var reverse = (await Reverse(s.Storekeeper, s, id)).Value;
        var view = (await Get(s.Owner, s, reverse)).Value;
        (view.Status, view.SourceWarehouseId, view.DestinationWarehouseId, view.ReversalOfTransferId).ShouldBe((TransferStatus.Draft, s.Second, s.Main, id));

        (await Reverse(s.Storekeeper, s, id)).Error!.Type.ShouldBe(ErrorType.Conflict);
        await Approve(s.Accountant, s, reverse);
        (await Post(s.Storekeeper, s, reverse)).IsSuccess.ShouldBeTrue();

        (await Balance(s, s.Main)).ShouldBe(10m);
        (await Balance(s, s.Second)).ShouldBe(0m);
        await using var db = fixture.Create(s.Activity).Db;
        (await db.Set<StockValuation>().SingleAsync(v => v.WarehouseId == s.Main && v.ProductId == s.Product)).TotalValue.Amount.ShouldBe(30m);
    }

    [Fact]
    public async Task Only_a_posted_transfer_can_be_reversed_and_a_cancelled_reverse_can_be_redone()
    {
        var s = await Setup();
        await Receive(s, s.Main, 10, 1m);
        var draft = (await Create(s.Storekeeper, s, s.Main, s.Second, Line(s, 1))).Value;
        (await Reverse(s.Storekeeper, s, draft)).Error!.Code.ShouldBe("TRF-4");

        var posted = await CreateApproved(s, Line(s, 1));
        await Post(s.Storekeeper, s, posted);
        var first = (await Reverse(s.Storekeeper, s, posted)).Value;
        (await Cancel(s.Storekeeper, s, first)).IsSuccess.ShouldBeTrue();
        (await Reverse(s.Storekeeper, s, posted)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Draft_and_approved_transfers_can_be_cancelled_but_not_posted_ones_or_edited_ones()
    {
        var s = await Setup();
        await Receive(s, s.Main, 10, 1m);
        var draft = (await Create(s.Storekeeper, s, s.Main, s.Second, Line(s, 1))).Value;

        (await Revise(s.Storekeeper, s, draft, Line(s, 2))).IsSuccess.ShouldBeTrue();
        (await Get(s.Owner, s, draft)).Value.Lines.Single().Quantity.ShouldBe(2m);
        (await Cancel(s.Storekeeper, s, draft)).IsSuccess.ShouldBeTrue();
        (await Approve(s.Accountant, s, draft)).Error!.Code.ShouldBe("TRF-4"); // cancelled

        var posted = await CreateApproved(s, Line(s, 1));
        await Post(s.Storekeeper, s, posted);
        (await Cancel(s.Storekeeper, s, posted)).Error!.Code.ShouldBe("TRF-4");
        (await Revise(s.Storekeeper, s, posted, Line(s, 3))).Error!.Code.ShouldBe("TRF-4");
    }

    [Fact]
    public async Task A_line_in_a_larger_unit_moves_base_units()
    {
        var s = await Setup();
        var box = await UnitId(s, "BOX");
        await _host.Run<AddProductUnitCommand, Result>(s.Owner, new AddProductUnitCommand(s.Product, box, 12m, null), s.Activity);
        await Receive(s, s.Main, 30, 1m);

        var id = await CreateApproved(s, new TransferLine(s.Product, box, 2m, null, null));
        await Post(s.Storekeeper, s, id);

        (await Balance(s, s.Second)).ShouldBe(24m);
    }

    [Fact]
    public async Task Roles_and_branches_limit_who_can_work_on_a_transfer()
    {
        var s = await Setup();
        await Receive(s, s.Main, 5, 1m);

        (await Create(s.Accountant, s, s.Main, s.Second, Line(s, 1))).Error!.Code.ShouldBe("ROL-6");   // approves, does not propose
        var id = (await Create(s.Storekeeper, s, s.Main, s.Second, Line(s, 1))).Value;
        (await Approve(s.Storekeeper, s, id)).Error!.Code.ShouldBe("ROL-6");

        var limited = await AddMember(s.Activity, SystemRoles.Storekeeper, BranchScope.Assigned);
        (await Create(limited, s, s.Main, s.Second, Line(s, 1))).Error!.Code.ShouldBe("BRN-3");
    }

    [Fact]
    public async Task Costs_are_omitted_without_the_valuation_permission_and_other_Activities_see_nothing()
    {
        var s = await Setup();
        var other = await Setup();
        await Receive(s, s.Main, 5, 8m);
        var id = await CreateApproved(s, Line(s, 1));
        await Post(s.Storekeeper, s, id);

        (await Get(s.Storekeeper, s, id)).Value.Lines.Single().UnitCost.ShouldBeNull();
        (await Get(s.Owner, s, id)).Value.Lines.Single().UnitCost.ShouldBe(8m);
        (await Get(other.Owner, other, id)).Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    // ---------------------------------------------------------------------------------------------------------------

    private sealed record Scene(Guid Activity, Guid Owner, Guid Accountant, Guid Storekeeper, Guid Main, Guid Second, Guid Product);

    private static TransferLine Line(Scene s, decimal quantity) => new(s.Product, Guid.Empty, quantity, null, null);

    private async Task<Scene> Setup()
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Transfer Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        var accountant = await AddMember(activity, SystemRoles.Accountant, BranchScope.All);
        var storekeeper = await AddMember(activity, SystemRoles.Storekeeper, BranchScope.All);

        var main = (await _host.Run<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(owner, new ListWarehousesQuery(), activity)).Value.Single();
        var second = (await _host.Run<CreateWarehouseCommand, Result<Guid>>(owner, new CreateWarehouseCommand(main.BranchId, "SECOND", "Second", null, null), activity)).Value;
        var scene = new Scene(activity, owner, accountant, storekeeper, main.Id, second, Guid.Empty);
        return scene with { Product = await NewProduct(scene) };
    }

    private async Task<Guid> UnitId(Scene s, string code) =>
        (await _host.Run<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(s.Owner, new ListUnitsQuery(), s.Activity)).Value.Single(u => u.Code == code).Id;

    private async Task<Guid> NewProduct(Scene s, bool track = true)
    {
        var input = new ProductInput(null, $"Item {Guid.NewGuid():N}", null, ProductType.Goods, null, await UnitId(s, "PCS"), null, track, null);
        return (await _host.Run<CreateProductCommand, Result<Guid>>(s.Owner, new CreateProductCommand(input, null, null, null), s.Activity)).Value;
    }

    private async Task<Guid> AddLocation(Scene s, Guid warehouse, string code) =>
        (await _host.Run<AddLocationCommand, Result<Guid>>(s.Owner, new AddLocationCommand(warehouse, code, code), s.Activity)).Value;

    /// <summary>Stock arrives through an approved adjustment, as it would after the opening balance.</summary>
    private async Task Receive(Scene s, Guid warehouse, decimal quantity, decimal cost, Guid? location = null)
    {
        var pcs = await UnitId(s, "PCS");
        var created = await _host.Run<CreateAdjustmentCommand, Result<Guid>>(
            s.Owner, new CreateAdjustmentCommand(warehouse, AdjustmentReason.Found, "test", [new StockLineInput(s.Product, location, pcs, quantity, cost, null)]), s.Activity);
        created.IsSuccess.ShouldBeTrue();
        await _host.Run<SubmitAdjustmentCommand, Result>(s.Owner, new SubmitAdjustmentCommand(created.Value), s.Activity);
        (await _host.Run<ApproveAdjustmentCommand, Result>(s.Accountant, new ApproveAdjustmentCommand(created.Value), s.Activity)).IsSuccess.ShouldBeTrue();
    }

    private async Task<IReadOnlyList<TransferLine>> WithUnits(Scene s, TransferLine[] lines)
    {
        var pcs = await UnitId(s, "PCS");
        return [.. lines.Select(l => l.UnitId == Guid.Empty ? l with { UnitId = pcs } : l)];
    }

    private async Task<Result<Guid>> Create(Guid user, Scene s, Guid source, Guid destination, params TransferLine[] lines) =>
        await _host.Run<CreateTransferCommand, Result<Guid>>(user, new CreateTransferCommand(source, destination, null, null, await WithUnits(s, lines)), s.Activity);

    private async Task<Guid> CreateApproved(Scene s, params TransferLine[] lines)
    {
        var id = (await Create(s.Storekeeper, s, s.Main, s.Second, lines)).Value;
        (await Approve(s.Accountant, s, id)).IsSuccess.ShouldBeTrue();
        return id;
    }

    private async Task<Result> Revise(Guid user, Scene s, Guid id, params TransferLine[] lines) =>
        await _host.Run<ReviseTransferCommand, Result>(user, new ReviseTransferCommand(id, new DateOnly(2026, 10, 6), null, await WithUnits(s, lines)), s.Activity);

    private Task<Result> Approve(Guid user, Scene s, Guid id) => _host.Run<ApproveTransferCommand, Result>(user, new ApproveTransferCommand(id), s.Activity);

    private Task<Result> Post(Guid user, Scene s, Guid id) => _host.Run<PostTransferCommand, Result>(user, new PostTransferCommand(id), s.Activity);

    private Task<Result> Cancel(Guid user, Scene s, Guid id) => _host.Run<CancelTransferCommand, Result>(user, new CancelTransferCommand(id), s.Activity);

    private Task<Result<Guid>> Reverse(Guid user, Scene s, Guid id) => _host.Run<ReverseTransferCommand, Result<Guid>>(user, new ReverseTransferCommand(id), s.Activity);

    private Task<Result<TransferView>> Get(Guid user, Scene s, Guid id) => _host.Run<GetTransferQuery, Result<TransferView>>(user, new GetTransferQuery(id), s.Activity);

    private async Task SetSelfApproval(Scene s, bool allowed) =>
        (await _host.Run<UpdateActivitySettingsCommand, Result>(
            s.Owner, new UpdateActivitySettingsCommand(new ActivitySettingsValues(false, false, allowed, StockCountMode.Recompute, null, 0, null, null)), s.Activity))
        .IsSuccess.ShouldBeTrue();

    private async Task<decimal> Balance(Scene s, Guid warehouse)
    {
        await using var db = fixture.Create(s.Activity).Db;
        return (await db.Set<StockBalance>().Where(b => b.ProductId == s.Product && b.WarehouseId == warehouse).ToListAsync()).Sum(b => b.Quantity.Value);
    }

    private async Task<Guid> AddMember(Guid activity, string systemRole, BranchScope scope)
    {
        var user = await fixture.NewUser();
        await using var db = fixture.Create(activity).Db;
        var role = await db.Set<Role>().SingleAsync(r => r.SystemRoleKey == systemRole);
        var membership = ActivityMembership.Member(user, scope);
        db.Add(membership);
        membership.AssignRole(role.Id, fixture.Clock.UtcNow.UtcDateTime, fixture.User.UserId);
        await db.SaveChangesAsync();
        return user;
    }
}
