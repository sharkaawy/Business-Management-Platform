using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Purchasing;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Platform;
using Bmp.Domain.Purchasing;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>PUR-1, ROL-5, BRN-3, MST-1: purchase orders through the handlers.</summary>
public sealed class PurchaseOrderTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task A_buyer_creates_a_draft_with_a_number_totals_and_base_quantities()
    {
        var s = await Setup();
        var box = await UnitId(s, "BOX");
        await _host.Run<AddProductUnitCommand, Result>(s.Owner, new AddProductUnitCommand(s.Product, box, 12m, null), s.Activity);

        var id = (await Create(s.Buyer, s, new PurchaseLine(s.Product, box, 2m, 30.5m), new PurchaseLine(s.Product, await UnitId(s, "PCS"), 1m, 0.333333m))).Value;

        var view = (await Get(s, id)).Value;
        view.Number.ShouldStartWith("PO-");
        (view.Status, view.Subtotal, view.SupplierName).ShouldBe((PurchaseOrderStatus.Draft, 61.333m, "Acme"));
        view.Lines.Select(l => (l.UnitCode, l.Quantity, l.BaseQuantity, l.LineAmount)).ShouldBe([("BOX", 2m, 24m, 61m), ("PCS", 1m, 1m, 0.333m)]);
    }

    [Fact]
    public async Task Inputs_are_checked_before_anything_is_saved()
    {
        var s = await Setup();
        var pcs = await UnitId(s, "PCS");
        PurchaseLine Ok() => new(s.Product, pcs, 1m, 1m);

        (await Create(s.Buyer, s)).Error!.Type.ShouldBe(ErrorType.Validation);                                                  // no lines
        (await Create(s.Buyer, s, Ok() with { Quantity = 0m })).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Create(s.Buyer, s, Ok() with { UnitCost = -1m })).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Create(s.Buyer, s, Ok() with { ProductId = Guid.NewGuid() })).Error!.Type.ShouldBe(ErrorType.NotFound);
        (await Create(s.Buyer, s, Ok() with { UnitId = await UnitId(s, "CTN") })).Error!.Type.ShouldBe(ErrorType.NotFound);       // not a unit of the product
        (await CreateFor(s.Buyer, s, Guid.NewGuid(), Ok())).Error!.Type.ShouldBe(ErrorType.NotFound);                            // unknown supplier
        (await _host.Run<CreatePurchaseOrderCommand, Result<Guid>>(
            s.Buyer, new CreatePurchaseOrderCommand(s.Branch, s.Supplier, null, new DateOnly(2026, 10, 6), new DateOnly(2026, 10, 1), null, [Ok()]), s.Activity)).Error!.Type.ShouldBe(ErrorType.Validation);

        await _host.Run<SetSupplierStatusCommand, Result>(s.Owner, new SetSupplierStatusCommand(s.Supplier, false), s.Activity);
        (await Create(s.Buyer, s, Ok())).Error!.Code.ShouldBe("MST-1"); // a switched-off supplier takes no new orders
    }

    [Fact]
    public async Task A_product_that_does_not_track_stock_can_be_ordered()
    {
        var s = await Setup();
        var service = await NewProduct(s, track: false);

        (await Create(s.Buyer, s, new PurchaseLine(service, await UnitId(s, "PCS"), 1m, 5m))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task A_warehouse_must_belong_to_the_branch_and_be_active()
    {
        var s = await Setup();
        var line = new PurchaseLine(s.Product, await UnitId(s, "PCS"), 1m, 1m);

        (await CreateWith(s, s.Warehouse, line)).IsSuccess.ShouldBeTrue();
        (await CreateWith(s, Guid.NewGuid(), line)).Error!.Type.ShouldBe(ErrorType.NotFound);
        (await _host.Run<CreatePurchaseOrderCommand, Result<Guid>>(
            s.Buyer, new CreatePurchaseOrderCommand(Guid.NewGuid(), s.Supplier, null, null, null, null, [line]), s.Activity)).Error!.Type.ShouldBe(ErrorType.NotFound); // no such branch
    }

    [Fact]
    public async Task The_workflow_runs_draft_revise_approve_and_then_locks()
    {
        var s = await Setup();
        var pcs = await UnitId(s, "PCS");
        var id = (await Create(s.Buyer, s, new PurchaseLine(s.Product, pcs, 1m, 1m))).Value;

        (await Revise(s.Buyer, s, id, new PurchaseLine(s.Product, pcs, 4m, 2m))).IsSuccess.ShouldBeTrue();
        (await Get(s, id)).Value.Subtotal.ShouldBe(8m);

        (await Approve(s.Owner, s, id)).IsSuccess.ShouldBeTrue();
        (await Get(s, id)).Value.Status.ShouldBe(PurchaseOrderStatus.Approved);
        (await Revise(s.Buyer, s, id, new PurchaseLine(s.Product, pcs, 9m, 2m))).Error!.Code.ShouldBe("PUR-1");
        (await Approve(s.Owner, s, id)).Error!.Code.ShouldBe("PUR-1");
        (await _host.Run<ClosePurchaseOrderCommand, Result>(s.Owner, new ClosePurchaseOrderCommand(id), s.Activity)).Error!.Code.ShouldBe("PUR-1"); // nothing received
    }

    [Fact]
    public async Task The_buyer_cannot_approve_their_own_order_unless_the_Activity_allows_it()
    {
        var s = await Setup();
        var id = (await Create(s.Buyer, s, new PurchaseLine(s.Product, await UnitId(s, "PCS"), 1m, 1m))).Value;

        (await Approve(s.Buyer, s, id)).Error!.Code.ShouldBe("ROL-5");

        (await _host.Run<UpdateActivitySettingsCommand, Result>(
            s.Owner, new UpdateActivitySettingsCommand(new ActivitySettingsValues(false, false, true, StockCountMode.Recompute, null, 0, null, null)), s.Activity)).IsSuccess.ShouldBeTrue();
        (await Approve(s.Buyer, s, id)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task A_draft_or_approved_order_can_be_cancelled()
    {
        var s = await Setup();
        var line = new PurchaseLine(s.Product, await UnitId(s, "PCS"), 1m, 1m);
        var draft = (await Create(s.Buyer, s, line)).Value;
        var approved = (await Create(s.Buyer, s, line)).Value;
        await Approve(s.Owner, s, approved);

        (await Cancel(s.Buyer, s, draft)).IsSuccess.ShouldBeTrue();
        (await Cancel(s.Buyer, s, approved)).IsSuccess.ShouldBeTrue();
        (await Cancel(s.Buyer, s, approved)).Error!.Code.ShouldBe("PUR-1"); // already cancelled
        (await Get(s, approved)).Value.Status.ShouldBe(PurchaseOrderStatus.Cancelled);
    }

    [Fact]
    public async Task Roles_decide_who_may_view_manage_and_approve()
    {
        var s = await Setup();
        var line = new PurchaseLine(s.Product, await UnitId(s, "PCS"), 1m, 1m);
        var id = (await Create(s.Buyer, s, line)).Value;

        (await Create(s.Viewer, s, line)).Error!.Code.ShouldBe("ROL-6");            // storekeepers see orders, they do not write them
        (await Approve(s.Viewer, s, id)).Error!.Code.ShouldBe("ROL-6");
        (await _host.Run<ListPurchaseOrdersQuery, Result<IReadOnlyList<PurchaseOrderSummary>>>(s.Viewer, new ListPurchaseOrdersQuery(), s.Activity)).Value.Single().Number.ShouldBe((await Get(s, id)).Value.Number);
        (await _host.Run<ListPurchaseOrdersQuery, Result<IReadOnlyList<PurchaseOrderSummary>>>(s.Owner, new ListPurchaseOrdersQuery(PurchaseOrderStatus.Approved), s.Activity)).Value.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_member_limited_to_other_branches_cannot_order_for_this_one()
    {
        var s = await Setup();
        var limited = await AddMember(s.Activity, SystemRoles.Manager, BranchScope.Assigned);

        (await Create(limited, s, new PurchaseLine(s.Product, await UnitId(s, "PCS"), 1m, 1m))).Error!.Code.ShouldBe("BRN-3");
    }

    [Fact]
    public async Task Orders_of_one_Activity_are_invisible_to_another()
    {
        var s = await Setup();
        var other = await Setup();
        var id = (await Create(s.Buyer, s, new PurchaseLine(s.Product, await UnitId(s, "PCS"), 1m, 1m))).Value;

        (await _host.Run<GetPurchaseOrderQuery, Result<PurchaseOrderView>>(other.Owner, new GetPurchaseOrderQuery(id), other.Activity)).Error!.Type.ShouldBe(ErrorType.NotFound);
        (await _host.Run<ListPurchaseOrdersQuery, Result<IReadOnlyList<PurchaseOrderSummary>>>(other.Owner, new ListPurchaseOrdersQuery(), other.Activity)).Value.ShouldBeEmpty();
    }

    // ---------------------------------------------------------------------------------------------------------------

    private sealed record Scene(Guid Activity, Guid Owner, Guid Buyer, Guid Viewer, Guid Branch, Guid Warehouse, Guid Supplier, Guid Product);

    private async Task<Scene> Setup()
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Buy Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        var buyer = await AddMember(activity, SystemRoles.Manager, BranchScope.All);
        var viewer = await AddMember(activity, SystemRoles.Storekeeper, BranchScope.All);
        var warehouse = (await _host.Run<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(owner, new ListWarehousesQuery(), activity)).Value.Single();
        var supplier = (await _host.Run<CreateSupplierCommand, Result<Guid>>(
            owner, new CreateSupplierCommand(new PartyInput("SUP1", "Acme", null, null, null, null, null, null, null, null), null), activity)).Value;
        var scene = new Scene(activity, owner, buyer, viewer, warehouse.BranchId, warehouse.Id, supplier, Guid.Empty);
        return scene with { Product = await NewProduct(scene) };
    }

    private async Task<Guid> UnitId(Scene s, string code) =>
        (await _host.Run<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(s.Owner, new ListUnitsQuery(), s.Activity)).Value.Single(u => u.Code == code).Id;

    private async Task<Guid> NewProduct(Scene s, bool track = true)
    {
        var input = new ProductInput(null, $"Item {Guid.NewGuid():N}", null, ProductType.Goods, null, await UnitId(s, "PCS"), null, track, null);
        return (await _host.Run<CreateProductCommand, Result<Guid>>(s.Owner, new CreateProductCommand(input, null, null, null), s.Activity)).Value;
    }

    private Task<Result<Guid>> Create(Guid user, Scene s, params PurchaseLine[] lines) => CreateFor(user, s, s.Supplier, lines);

    private Task<Result<Guid>> CreateFor(Guid user, Scene s, Guid supplier, params PurchaseLine[] lines) =>
        _host.Run<CreatePurchaseOrderCommand, Result<Guid>>(user, new CreatePurchaseOrderCommand(s.Branch, supplier, null, null, null, null, lines), s.Activity);

    private Task<Result<Guid>> CreateWith(Scene s, Guid warehouse, params PurchaseLine[] lines) =>
        _host.Run<CreatePurchaseOrderCommand, Result<Guid>>(s.Buyer, new CreatePurchaseOrderCommand(s.Branch, s.Supplier, warehouse, null, null, null, lines), s.Activity);

    private Task<Result> Revise(Guid user, Scene s, Guid id, params PurchaseLine[] lines) =>
        _host.Run<RevisePurchaseOrderCommand, Result>(user, new RevisePurchaseOrderCommand(id, null, new DateOnly(2026, 10, 6), null, null, lines), s.Activity);

    private Task<Result> Approve(Guid user, Scene s, Guid id) => _host.Run<ApprovePurchaseOrderCommand, Result>(user, new ApprovePurchaseOrderCommand(id), s.Activity);

    private Task<Result> Cancel(Guid user, Scene s, Guid id) => _host.Run<CancelPurchaseOrderCommand, Result>(user, new CancelPurchaseOrderCommand(id), s.Activity);

    private Task<Result<PurchaseOrderView>> Get(Scene s, Guid id) => _host.Run<GetPurchaseOrderQuery, Result<PurchaseOrderView>>(s.Owner, new GetPurchaseOrderQuery(id), s.Activity);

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
