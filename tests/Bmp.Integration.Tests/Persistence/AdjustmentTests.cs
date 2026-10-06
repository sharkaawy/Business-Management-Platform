using Bmp.Application.Abstractions;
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

/// <summary>ADJ-1..3, ROL-5, P-4, STK-9: adjustments, their approval and opening balances.</summary>
public sealed class AdjustmentTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task A_storekeeper_proposes_an_accountant_approves_and_the_movements_are_posted()
    {
        var s = await Setup();
        await OpeningBalance(s, 10, 4m);
        var id = (await Create(s.Storekeeper, s, Reason(AdjustmentReason.Damage), Line(s, -3), Line(s, 5, cost: 6m))).Value;

        (await Submit(s.Storekeeper, s, id)).IsSuccess.ShouldBeTrue();
        (await Approve(s.Accountant, s, id)).IsSuccess.ShouldBeTrue();

        var view = (await Get(s.Owner, s, id)).Value;
        view.Status.ShouldBe(AdjustmentStatus.Posted);
        view.Number.ShouldStartWith("ADJ-");
        view.ApprovedBy.ShouldBe(s.Accountant);
        (await Balance(s)).ShouldBe(12m); // 10 - 3 + 5

        await using var db = fixture.Create(s.Activity).Db;
        var movements = await db.Set<StockMovement>().Where(m => m.ReferenceId == id).OrderBy(m => m.Direction).ToListAsync();
        movements.Select(m => (m.MovementType, m.Quantity.Value)).ShouldBe([(StockMovementType.AdjustmentOut, 3m), (StockMovementType.AdjustmentIn, 5m)]);
        movements.ShouldAllBe(m => m.ReferenceType == StockReferenceType.StockAdjustment);
    }

    [Fact]
    public async Task Approval_needs_a_different_user_unless_the_Activity_allows_self_approval()
    {
        var s = await Setup();
        await OpeningBalance(s, 10, 1m);
        var id = (await Create(s.Owner, s, Reason(AdjustmentReason.Found), Line(s, 1, cost: 1m))).Value;
        await Submit(s.Owner, s, id);

        (await Approve(s.Owner, s, id)).Error!.Code.ShouldBe("ROL-5");
        (await Get(s.Owner, s, id)).Value.Status.ShouldBe(AdjustmentStatus.Submitted);

        await SetSelfApproval(s, true);
        (await Approve(s.Owner, s, id)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task The_workflow_permissions_are_separate()
    {
        var s = await Setup();
        await OpeningBalance(s, 10, 1m);

        (await Create(s.Accountant, s, Reason(AdjustmentReason.Loss), Line(s, -1))).Error!.Code.ShouldBe("ROL-6"); // the accountant approves, does not propose
        var id = (await Create(s.Storekeeper, s, Reason(AdjustmentReason.Loss), Line(s, -1))).Value;
        await Submit(s.Storekeeper, s, id);
        (await Approve(s.Storekeeper, s, id)).Error!.Code.ShouldBe("ROL-6");
        (await Reject(s.Storekeeper, s, id, "no")).Error!.Code.ShouldBe("ROL-6");
    }

    [Fact]
    public async Task A_rejected_adjustment_moves_no_stock_and_cannot_be_approved_later()
    {
        var s = await Setup();
        await OpeningBalance(s, 10, 1m);
        var id = (await Create(s.Storekeeper, s, Reason(AdjustmentReason.Loss), Line(s, -4))).Value;
        await Submit(s.Storekeeper, s, id);

        (await Reject(s.Accountant, s, id, "Count it again")).IsSuccess.ShouldBeTrue();

        var view = (await Get(s.Owner, s, id)).Value;
        (view.Status, view.RejectedReason).ShouldBe((AdjustmentStatus.Rejected, "Count it again"));
        (await Approve(s.Accountant, s, id)).Error!.Code.ShouldBe("ADJ-1");
        (await Balance(s)).ShouldBe(10m);
    }

    [Fact]
    public async Task Only_a_draft_can_be_edited_and_only_a_draft_with_lines_can_be_submitted()
    {
        var s = await Setup();
        await OpeningBalance(s, 10, 1m);
        var id = (await Create(s.Storekeeper, s, Reason(AdjustmentReason.Loss), Line(s, -1))).Value;

        (await Revise(s.Storekeeper, s, id, Reason(AdjustmentReason.Damage), Line(s, -2))).IsSuccess.ShouldBeTrue();
        (await Get(s.Owner, s, id)).Value.Lines.Single().Quantity.ShouldBe(-2m);

        await Submit(s.Storekeeper, s, id);
        (await Revise(s.Storekeeper, s, id, Reason(AdjustmentReason.Damage), Line(s, -2))).Error!.Code.ShouldBe("ADJ-1");
        (await Submit(s.Storekeeper, s, id)).Error!.Code.ShouldBe("ADJ-1");
    }

    [Fact]
    public async Task Lines_are_validated_before_anything_is_saved()
    {
        var s = await Setup();

        (await Create(s.Storekeeper, s, Reason(AdjustmentReason.Loss))).Error!.Type.ShouldBe(ErrorType.Validation);                                  // no lines
        (await Create(s.Storekeeper, s, Reason(AdjustmentReason.Loss), Line(s, 0))).Error!.Type.ShouldBe(ErrorType.Validation);                     // zero
        (await Create(s.Storekeeper, s, Reason(AdjustmentReason.Loss), Line(s, 2))).Error!.Type.ShouldBe(ErrorType.Validation);                     // increase without cost (STK-7)
        (await Create(s.Storekeeper, s, Reason(AdjustmentReason.Other), Line(s, -1))).Error!.Type.ShouldBe(ErrorType.Validation);                  // "Other" needs a note
        (await Create(s.Storekeeper, s, Reason(AdjustmentReason.Opening), Line(s, 1, cost: 1m))).Error!.Type.ShouldBe(ErrorType.Validation);        // opening is not a manual reason
        (await Create(s.Storekeeper, s, Reason(AdjustmentReason.Loss), Line(s, -1) with { Quantity = -1.0005m })).Error!.Type.ShouldBe(ErrorType.Validation); // 4 decimals
        (await Create(s.Storekeeper, s, Reason(AdjustmentReason.Loss), Line(s, -1) with { ProductId = Guid.NewGuid() })).Error!.Type.ShouldBe(ErrorType.NotFound);
        (await Create(s.Storekeeper, s, Reason(AdjustmentReason.Loss), Line(s, -1) with { ProductId = await NewProduct(s, track: false) })).Error!.Code.ShouldBe("MST-3");
    }

    [Fact]
    public async Task A_line_in_a_larger_unit_moves_base_units_by_the_products_own_factor()
    {
        var s = await Setup();
        var box = await UnitId(s, "BOX");
        (await _host.Run<AddProductUnitCommand, Result>(s.Owner, new AddProductUnitCommand(s.Product, box, 12m, null), s.Activity)).IsSuccess.ShouldBeTrue();

        var id = (await Create(s.Storekeeper, s, Reason(AdjustmentReason.Found), new StockLineInput(s.Product, null, box, 2m, 12m, null))).Value; // 2 boxes at 12.000 a box
        await Submit(s.Storekeeper, s, id);
        await Approve(s.Accountant, s, id);

        (await Balance(s)).ShouldBe(24m);
        var line = (await Get(s.Owner, s, id)).Value.Lines.Single();
        (line.Quantity, line.BaseQuantity).ShouldBe((2m, 24m));
        await using var db = fixture.Create(s.Activity).Db;
        (await db.Set<StockMovement>().SingleAsync(m => m.ReferenceId == id)).Quantity.Value.ShouldBe(24m);

        var other = await UnitId(s, "CTN"); // a unit the product does not have
        (await Create(s.Storekeeper, s, Reason(AdjustmentReason.Found), new StockLineInput(s.Product, null, other, 1m, 1m, null))).Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    [Fact]
    public async Task A_failing_posting_leaves_the_adjustment_waiting_for_approval()
    {
        var s = await Setup();
        await OpeningBalance(s, 2, 1m);
        var id = (await Create(s.Storekeeper, s, Reason(AdjustmentReason.Loss), Line(s, -5))).Value; // more than is there
        await Submit(s.Storekeeper, s, id);

        (await Approve(s.Accountant, s, id)).Error!.Code.ShouldBe("STK-10");

        (await Get(s.Owner, s, id)).Value.Status.ShouldBe(AdjustmentStatus.Submitted);
        (await Balance(s)).ShouldBe(2m);
    }

    [Fact]
    public async Task Costs_are_omitted_without_the_valuation_permission()
    {
        var s = await Setup();
        await OpeningBalance(s, 1, 9m);
        var id = (await Create(s.Storekeeper, s, Reason(AdjustmentReason.Found), Line(s, 1, cost: 7m))).Value;

        (await Get(s.Storekeeper, s, id)).Value.Lines.Single().UnitCost.ShouldBeNull();
        (await Get(s.Owner, s, id)).Value.Lines.Single().UnitCost.ShouldBe(7m);
    }

    [Fact]
    public async Task An_opening_balance_posts_at_once_for_the_owner_only_and_only_once()
    {
        var s = await Setup();

        (await _host.Run<PostOpeningBalanceCommand, Result<Guid>>(s.Storekeeper, new PostOpeningBalanceCommand(s.Warehouse, [Line(s, 5, cost: 2m)]), s.Activity))
            .Error!.Code.ShouldBe("ROL-6");
        var id = (await OpeningBalance(s, 5, 2m)).Value;

        var view = (await Get(s.Owner, s, id)).Value;
        (view.Kind, view.Status, view.Reason).ShouldBe((AdjustmentKind.OpeningBalance, AdjustmentStatus.Posted, AdjustmentReason.Opening));
        (await Balance(s)).ShouldBe(5m);
        (await OpeningBalance(s, 5, 2m)).Error!.Code.ShouldBe("STK-9");
        (await _host.Run<PostOpeningBalanceCommand, Result<Guid>>(s.Owner, new PostOpeningBalanceCommand(s.Warehouse, await WithUnits(s, [Line(s, -1)])), s.Activity))
            .Error!.Type.ShouldBe(ErrorType.Validation); // an opening balance only adds stock
    }

    [Fact]
    public async Task A_member_limited_to_other_branches_cannot_adjust_this_warehouse()
    {
        var s = await Setup();
        var limited = await AddMember(s.Activity, SystemRoles.Storekeeper, BranchScope.Assigned); // storekeepers are branch-limited by default

        (await Create(limited, s, Reason(AdjustmentReason.Loss), Line(s, -1))).Error!.Code.ShouldBe("BRN-3");

        await using (var db = fixture.Create(s.Activity).Db)
        {
            var membership = await db.Set<ActivityMembership>().SingleAsync(m => m.UserId == limited);
            var main = await db.Set<Branch>().SingleAsync(b => b.IsMain);
            db.Add(ActivityMembershipBranch.Create(membership.Id, main.Id));
            await db.SaveChangesAsync();
        }

        (await Create(limited, s, Reason(AdjustmentReason.Loss), Line(s, -1))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Adjustments_of_one_Activity_are_invisible_to_another()
    {
        var s = await Setup();
        var other = await Setup();
        var id = (await Create(s.Storekeeper, s, Reason(AdjustmentReason.Found), Line(s, 1, cost: 1m))).Value;

        (await Get(other.Owner, other, id)).Error!.Type.ShouldBe(ErrorType.NotFound);
        (await _host.Run<ListAdjustmentsQuery, Result<IReadOnlyList<AdjustmentSummary>>>(other.Owner, new ListAdjustmentsQuery(), other.Activity)).Value.ShouldBeEmpty();
    }

    // ---------------------------------------------------------------------------------------------------------------

    private sealed record Scene(Guid Activity, Guid Owner, Guid Accountant, Guid Storekeeper, Guid Warehouse, Guid Product);

    private sealed record Header(AdjustmentReason Reason, string? Note);

    private static Header Reason(AdjustmentReason reason) => new(reason, reason == AdjustmentReason.Other ? null : "test");

    private static StockLineInput Line(Scene s, decimal quantity, decimal? cost = null) => new(s.Product, null, Guid.Empty, quantity, cost, null);

    private async Task<Scene> Setup()
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Adjust Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        var accountant = await AddMember(activity, SystemRoles.Accountant, BranchScope.All);
        var storekeeper = await AddMember(activity, SystemRoles.Storekeeper, BranchScope.All);
        var warehouse = (await _host.Run<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(owner, new ListWarehousesQuery(), activity)).Value.Single().Id;
        var scene = new Scene(activity, owner, accountant, storekeeper, warehouse, Guid.Empty);
        return scene with { Product = await NewProduct(scene) };
    }

    private async Task<Guid> UnitId(Scene s, string code) =>
        (await _host.Run<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(s.Owner, new ListUnitsQuery(), s.Activity)).Value.Single(u => u.Code == code).Id;

    private async Task<Guid> NewProduct(Scene s, bool track = true)
    {
        var pcs = await UnitId(s, "PCS");
        var input = new ProductInput(null, $"Item {Guid.NewGuid():N}", null, ProductType.Goods, null, pcs, null, track, null);
        return (await _host.Run<CreateProductCommand, Result<Guid>>(s.Owner, new CreateProductCommand(input, null, null, null), s.Activity)).Value;
    }

    /// <summary>Lines are written with <c>Guid.Empty</c> as the unit and get the product's base unit here.</summary>
    private async Task<IReadOnlyList<StockLineInput>> WithUnits(Scene s, StockLineInput[] lines)
    {
        var pcs = await UnitId(s, "PCS");
        return [.. lines.Select(l => l.UnitId == Guid.Empty ? l with { UnitId = pcs } : l)];
    }

    private async Task<Result<Guid>> Create(Guid user, Scene s, Header header, params StockLineInput[] lines) =>
        await _host.Run<CreateAdjustmentCommand, Result<Guid>>(user, new CreateAdjustmentCommand(s.Warehouse, header.Reason, header.Note, await WithUnits(s, lines)), s.Activity);

    private async Task<Result> Revise(Guid user, Scene s, Guid id, Header header, params StockLineInput[] lines) =>
        await _host.Run<ReviseAdjustmentCommand, Result>(user, new ReviseAdjustmentCommand(id, header.Reason, header.Note, await WithUnits(s, lines)), s.Activity);

    private Task<Result> Submit(Guid user, Scene s, Guid id) => _host.Run<SubmitAdjustmentCommand, Result>(user, new SubmitAdjustmentCommand(id), s.Activity);

    private Task<Result> Approve(Guid user, Scene s, Guid id) => _host.Run<ApproveAdjustmentCommand, Result>(user, new ApproveAdjustmentCommand(id), s.Activity);

    private Task<Result> Reject(Guid user, Scene s, Guid id, string reason) => _host.Run<RejectAdjustmentCommand, Result>(user, new RejectAdjustmentCommand(id, reason), s.Activity);

    private Task<Result<AdjustmentView>> Get(Guid user, Scene s, Guid id) => _host.Run<GetAdjustmentQuery, Result<AdjustmentView>>(user, new GetAdjustmentQuery(id), s.Activity);

    private async Task<Result<Guid>> OpeningBalance(Scene s, decimal quantity, decimal cost) =>
        await _host.Run<PostOpeningBalanceCommand, Result<Guid>>(s.Owner, new PostOpeningBalanceCommand(s.Warehouse, await WithUnits(s, [Line(s, quantity, cost)])), s.Activity);

    private async Task SetSelfApproval(Scene s, bool allowed) =>
        (await _host.Run<UpdateActivitySettingsCommand, Result>(
            s.Owner, new UpdateActivitySettingsCommand(new ActivitySettingsValues(false, false, allowed, StockCountMode.Recompute, null, 0, null, null)), s.Activity))
        .IsSuccess.ShouldBeTrue();

    private async Task<decimal> Balance(Scene s)
    {
        await using var db = fixture.Create(s.Activity).Db;
        return (await db.Set<StockBalance>().Where(b => b.ProductId == s.Product).ToListAsync()).Sum(b => b.Quantity.Value);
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
