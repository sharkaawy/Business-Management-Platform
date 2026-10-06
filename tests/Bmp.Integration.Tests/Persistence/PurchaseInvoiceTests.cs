using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Inventory;
using Bmp.Application.Purchasing;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Inventory;
using Bmp.Domain.Platform;
using Bmp.Domain.Purchasing;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>PUR-2, PUR-3, PUR-5, NUM-2, TAX-5..8, INV-3, INV-11: purchase invoices from draft to posted.</summary>
public sealed class PurchaseInvoiceTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private static readonly DateOnly Today = new(2026, 10, 6);

    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task Posting_numbers_the_invoice_snapshots_tax_and_receives_the_stock_at_net_unit_cost()
    {
        var s = await Setup();
        var box = await UnitId(s, "BOX");
        await _host.Run<AddProductUnitCommand, Result>(s.Owner, new AddProductUnitCommand(s.Product, box, 12m, null), s.Activity);

        // 2 boxes of 12 at 30.000, 6.000 off, 5% VAT; plus freight 5.000 zero-rated that never touches stock
        var id = (await Create(s, "SI-100", [
            new PurchaseInvoiceLine(s.Product, null, box, 2m, 30m, 6m, s.Vat, null, null),
            new PurchaseInvoiceLine(null, "Freight", null, 1m, 5m, 0m, s.ZeroRated, null, null)])).Value;
        (await Post(s, id)).IsSuccess.ShouldBeTrue();

        var view = (await Get(s, id)).Value;
        (view.Status, view.DisplayNumber).ShouldBe((PurchaseInvoiceStatus.Posted, "PINV-000001"));
        (view.Subtotal, view.DiscountTotal, view.TaxableTotal, view.ZeroRatedTotal, view.TaxTotal, view.Total, view.Balance)
            .ShouldBe((65m, 6m, 54m, 5m, 2.7m, 61.7m, 61.7m));
        view.SupplierName.ShouldBe("Acme");
        var product = view.Lines.First();
        (product.Description, product.BaseQuantity, product.NetAmount, product.TaxType, product.TaxRate, product.TaxAmount).ShouldBe(("Item", 24m, 54m, TaxType.Standard, 5m, 2.7m));

        (await Balance(s)).ShouldBe(24m);
        await using var db = fixture.Create(s.Activity).Db;
        var movement = await db.Set<StockMovement>().SingleAsync(m => m.ReferenceId == id);
        (movement.MovementType, movement.Quantity.Value, movement.UnitCost.Value, movement.TotalCost.Amount, movement.ReferenceType)
            .ShouldBe((StockMovementType.PurchaseReceipt, 24m, 2.25m, 54m, StockReferenceType.PurchaseInvoice));
        (await Drift(s)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Numbers_are_gapless_and_a_failed_post_consumes_none()
    {
        var s = await Setup();
        var noWarehouse = (await Create(s, "SI-1", [Line(s, 1m, 1m)], warehouse: false)).Value;
        (await Post(s, noWarehouse)).Error!.Code.ShouldBe("PUR-3"); // a stocked line with nowhere to go, before any number is spent

        var first = (await Create(s, "SI-2", Line(s, 1m, 1m))).Value;
        var second = (await Create(s, "SI-3", Line(s, 1m, 1m))).Value;
        await Post(s, first);
        await Post(s, second);

        (await Get(s, first)).Value.DisplayNumber.ShouldBe("PINV-000001");
        (await Get(s, second)).Value.DisplayNumber.ShouldBe("PINV-000002");
    }

    [Fact]
    public async Task A_failure_after_the_number_was_taken_rolls_the_number_back()
    {
        var s = await Setup();
        var order = await ApprovedOrder(s, 5m);
        var tooMuch = (await Create(s, "SI-1", [Line(s, 9m, 1m) with { PurchaseOrderItemId = order.ItemId }], order.Id)).Value;

        (await Post(s, tooMuch)).Error!.Code.ShouldBe("PUR-3"); // 9 against an order for 5, found only after the number and the stock

        (await Get(s, tooMuch)).Value.Status.ShouldBe(PurchaseInvoiceStatus.Draft);
        (await Balance(s)).ShouldBe(0m);
        var fine = (await Create(s, "SI-2", Line(s, 1m, 1m))).Value;
        await Post(s, fine);
        (await Get(s, fine)).Value.DisplayNumber.ShouldBe("PINV-000001"); // the failed attempt left no gap
    }

    [Fact]
    public async Task A_supplier_invoice_number_is_used_once_per_supplier()
    {
        var s = await Setup();
        var other = (await _host.Run<CreateSupplierCommand, Result<Guid>>(
            s.Owner, new CreateSupplierCommand(new PartyInput("SUP2", "Beta", null, null, null, null, null, null, null, null), null), s.Activity)).Value;

        var first = (await Create(s, "inv-77", Line(s, 1m, 1m))).Value;
        (await Create(s, "INV-77", Line(s, 1m, 1m))).Error!.Code.ShouldBe("PUR-5");
        (await Create(s, "INV-77", [Line(s, 1m, 1m)], supplier: other)).IsSuccess.ShouldBeTrue(); // another supplier may use it
        var second = (await Create(s, "INV-78", Line(s, 1m, 1m))).Value;
        (await Revise(s, second, "inv-77")).Error!.Code.ShouldBe("PUR-5");

        (await _host.Run<DeletePurchaseInvoiceCommand, Result>(s.Buyer, new DeletePurchaseInvoiceCommand(first), s.Activity)).IsSuccess.ShouldBeTrue();
        (await Revise(s, second, "inv-77")).IsSuccess.ShouldBeTrue(); // deleting the draft freed the number
    }

    [Fact]
    public async Task The_tax_rate_is_the_one_in_force_on_the_invoice_date_and_a_line_without_tax_is_refused()
    {
        var s = await Setup();
        var local = (await _host.Run<CreateTaxCommand, Result<Guid>>(
            s.Owner, new CreateTaxCommand("LOCAL", "Local", null, TaxType.Standard, 5m, new DateOnly(2026, 1, 1)), s.Activity)).Value;
        await _host.Run<AddTaxRateCommand, Result>(s.Owner, new AddTaxRateCommand(local, 7m, new DateOnly(2026, 6, 1)), s.Activity);

        var early = (await Create(s, "SI-1", [Line(s, 1m, 100m) with { TaxId = local }], invoiceDate: new DateOnly(2026, 3, 1))).Value;
        var late = (await Create(s, "SI-2", [Line(s, 1m, 100m) with { TaxId = local }], invoiceDate: new DateOnly(2026, 9, 1))).Value;
        await Post(s, early);
        await Post(s, late);

        (await Get(s, early)).Value.TaxTotal.ShouldBe(5m);
        (await Get(s, late)).Value.TaxTotal.ShouldBe(7m);

        var noTax = (await Create(s, "SI-3", new PurchaseInvoiceLine(null, "Freight", null, 1m, 5m, 0m, null, null, null))).Value;
        (await Post(s, noTax)).Error!.Code.ShouldBe("TAX-1");
        (await Get(s, noTax)).Value.Status.ShouldBe(PurchaseInvoiceStatus.Draft);
    }

    [Fact]
    public async Task A_product_line_without_a_tax_takes_the_products_default_and_a_switched_off_tax_is_refused_at_post()
    {
        var s = await Setup(productTax: true);
        var id = (await Create(s, "SI-1", [Line(s, 1m, 100m) with { TaxId = null }])).Value;

        (await Post(s, id)).IsSuccess.ShouldBeTrue();
        (await Get(s, id)).Value.TaxTotal.ShouldBe(5m); // the product's default VAT

        var draft = (await Create(s, "SI-2", Line(s, 1m, 100m))).Value;
        await _host.Run<SetTaxStatusCommand, Result>(s.Owner, new SetTaxStatusCommand(s.Vat, false), s.Activity);
        (await Post(s, draft)).Error!.Code.ShouldBe("TAX-8");
        (await Create(s, "SI-3", Line(s, 1m, 100m))).Error!.Type.ShouldBe(ErrorType.NotFound); // nor can a new draft pick it
    }

    [Fact]
    public async Task Tax_inclusive_prices_come_from_the_Activity_setting_at_post_time()
    {
        var s = await Setup();
        await _host.Run<UpdateActivitySettingsCommand, Result>(
            s.Owner, new UpdateActivitySettingsCommand(new ActivitySettingsValues(true, false, false, StockCountMode.Recompute, null, 0, null, null)), s.Activity);
        var id = (await Create(s, "SI-1", Line(s, 1m, 105m))).Value;

        await Post(s, id);

        var view = (await Get(s, id)).Value;
        (view.PricesIncludeTax, view.TaxableTotal, view.TaxTotal, view.Total).ShouldBe((true, 100m, 5m, 105m));
        (await Balance(s)).ShouldBe(1m);
        await using var db = fixture.Create(s.Activity).Db;
        (await db.Set<StockMovement>().SingleAsync(m => m.ReferenceId == id)).UnitCost.Value.ShouldBe(100m); // stock carries the net cost
    }

    [Fact]
    public async Task Receiving_against_an_order_updates_it_and_cannot_exceed_it()
    {
        var s = await Setup();
        var order = await ApprovedOrder(s, 10m);

        var first = (await Create(s, "SI-1", [Line(s, 4m, 1m) with { PurchaseOrderItemId = order.ItemId }], order.Id)).Value;
        await Post(s, first);
        (await Order(s, order.Id)).Should4(PurchaseOrderStatus.PartiallyReceived, 4m);

        var second = (await Create(s, "SI-2", [Line(s, 6m, 1m) with { PurchaseOrderItemId = order.ItemId }], order.Id)).Value;
        await Post(s, second);
        (await Order(s, order.Id)).Should4(PurchaseOrderStatus.Received, 10m);

        var third = (await Create(s, "SI-3", [Line(s, 1m, 1m) with { PurchaseOrderItemId = order.ItemId }], order.Id)).Value;
        (await Post(s, third)).Error!.Code.ShouldBe("PUR-1"); // the order is fully received
    }

    [Fact]
    public async Task An_order_link_must_be_the_same_suppliers_and_name_a_matching_line()
    {
        var s = await Setup();
        var order = await ApprovedOrder(s, 10m);
        var other = (await _host.Run<CreateSupplierCommand, Result<Guid>>(
            s.Owner, new CreateSupplierCommand(new PartyInput("SUP2", "Beta", null, null, null, null, null, null, null, null), null), s.Activity)).Value;
        var link = Line(s, 1m, 1m) with { PurchaseOrderItemId = order.ItemId };

        (await Create(s, "SI-1", [link], order.Id, supplier: other)).Error!.Code.ShouldBe("PUR-3");
        (await Create(s, "SI-2", [link])).Error!.Type.ShouldBe(ErrorType.Validation); // a line link needs the order named
        (await Create(s, "SI-3", [link with { ProductId = await NewProduct(s) }], order.Id)).Error!.Code.ShouldBe("PUR-3");
    }

    [Fact]
    public async Task Untracked_products_and_free_text_lines_add_no_stock()
    {
        var s = await Setup();
        var service = await NewProduct(s, track: false);
        var pcs = await UnitId(s, "PCS");
        var id = (await Create(s, "SI-1", [
            new PurchaseInvoiceLine(service, null, pcs, 2m, 10m, 0m, s.Vat, null, null),
            new PurchaseInvoiceLine(null, "Courier", null, 1m, 3m, 0m, s.Vat, null, null)])).Value;

        (await Post(s, id)).IsSuccess.ShouldBeTrue();

        await using var db = fixture.Create(s.Activity).Db;
        (await db.Set<StockMovement>().CountAsync(m => m.ReferenceId == id)).ShouldBe(0);
        (await Get(s, id)).Value.Total.ShouldBe(24.15m); // 23.000 + 5% tax
    }

    [Fact]
    public async Task A_posted_invoice_is_final()
    {
        var s = await Setup();
        var id = (await Create(s, "SI-1", Line(s, 1m, 1m))).Value;
        await Post(s, id);

        (await Revise(s, id, "SI-1X")).Error!.Code.ShouldBe("PUR-2");
        (await Post(s, id)).Error!.Code.ShouldBe("PUR-2");
        (await _host.Run<DeletePurchaseInvoiceCommand, Result>(s.Buyer, new DeletePurchaseInvoiceCommand(id), s.Activity)).Error!.Code.ShouldBe("PUR-2");
        (await Get(s, id)).Value.SupplierInvoiceNumber.ShouldBe("SI-1");
    }

    [Fact]
    public async Task The_due_date_defaults_from_the_supplier_terms_and_cannot_precede_the_invoice()
    {
        var s = await Setup();
        await _host.Run<UpdateSupplierCommand, Result>(
            s.Owner, new UpdateSupplierCommand(s.Supplier, new PartyInput("SUP1", "Acme", null, null, null, null, null, null, null, 45), null), s.Activity);

        var id = (await Create(s, "SI-1", Line(s, 1m, 1m))).Value;

        var view = (await Get(s, id)).Value;
        view.DueDate.ShouldBe(view.InvoiceDate.AddDays(45));
        (await _host.Run<CreatePurchaseInvoiceCommand, Result<Guid>>(
            s.Buyer, new CreatePurchaseInvoiceCommand(s.Branch, s.Supplier, "SI-2", Today, Today, Today.AddDays(-1), s.Warehouse, null, null, [Line(s, 1m, 1m)]), s.Activity))
            .Error!.Type.ShouldBe(ErrorType.Validation);
    }

    [Fact]
    public async Task Roles_and_Activities_limit_who_sees_and_posts_invoices()
    {
        var s = await Setup();
        var other = await Setup();
        var id = (await Create(s, "SI-1", Line(s, 1m, 1m))).Value;

        (await _host.Run<GetPurchaseInvoiceQuery, Result<PurchaseInvoiceView>>(s.Viewer, new GetPurchaseInvoiceQuery(id), s.Activity)).Error!.Code.ShouldBe("ROL-6");
        (await _host.Run<PostPurchaseInvoiceCommand, Result>(s.Viewer, new PostPurchaseInvoiceCommand(id), s.Activity)).Error!.Code.ShouldBe("ROL-6");
        (await _host.Run<GetPurchaseInvoiceQuery, Result<PurchaseInvoiceView>>(other.Owner, new GetPurchaseInvoiceQuery(id), other.Activity)).Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    // ---------------------------------------------------------------------------------------------------------------

    private sealed record Scene(Guid Activity, Guid Owner, Guid Buyer, Guid Viewer, Guid Branch, Guid Warehouse, Guid Supplier, Guid Product, Guid Vat, Guid ZeroRated);

    private async Task<Scene> Setup(bool productTax = false)
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Invoice Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        var buyer = await AddMember(activity, SystemRoles.Manager);
        var viewer = await AddMember(activity, SystemRoles.Storekeeper);
        var warehouse = (await _host.Run<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(owner, new ListWarehousesQuery(), activity)).Value.Single();
        var supplier = (await _host.Run<CreateSupplierCommand, Result<Guid>>(
            owner, new CreateSupplierCommand(new PartyInput("SUP1", "Acme", null, "OM123", null, null, null, "Muscat", null, null), null), activity)).Value;
        var taxes = (await _host.Run<ListTaxesQuery, Result<IReadOnlyList<TaxView>>>(owner, new ListTaxesQuery(), activity)).Value;
        var scene = new Scene(activity, owner, buyer, viewer, warehouse.BranchId, warehouse.Id, supplier, Guid.Empty,
            taxes.Single(t => t.Code == "VAT-STD").Id, taxes.Single(t => t.Code == "VAT-ZERO").Id);
        return scene with { Product = await NewProduct(scene, taxId: productTax ? scene.Vat : null) };
    }

    private async Task<Guid> UnitId(Scene s, string code) =>
        (await _host.Run<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(s.Owner, new ListUnitsQuery(), s.Activity)).Value.Single(u => u.Code == code).Id;

    private async Task<Guid> NewProduct(Scene s, bool track = true, Guid? taxId = null)
    {
        var input = new ProductInput(null, track ? "Item" : "Service", null, ProductType.Goods, null, await UnitId(s, "PCS"), taxId, track, null);
        return (await _host.Run<CreateProductCommand, Result<Guid>>(s.Owner, new CreateProductCommand(input, null, null, null), s.Activity)).Value;
    }

    private PurchaseInvoiceLine Line(Scene s, decimal quantity, decimal cost) =>
        new(s.Product, null, PcsOf(s), quantity, cost, 0m, s.Vat, null, null);

    private Guid PcsOf(Scene s) => _pcs.GetOrAdd(s.Activity, _ => UnitId(s, "PCS").GetAwaiter().GetResult());

    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, Guid> _pcs = new();

    private Task<Result<Guid>> Create(Scene s, string number, PurchaseInvoiceLine line) => Create(s, number, [line]);

    private Task<Result<Guid>> Create(
        Scene s, string number, IReadOnlyList<PurchaseInvoiceLine> lines, Guid? orderId = null, Guid? supplier = null, bool warehouse = true, DateOnly? invoiceDate = null) =>
        _host.Run<CreatePurchaseInvoiceCommand, Result<Guid>>(
            s.Buyer, new CreatePurchaseInvoiceCommand(s.Branch, supplier ?? s.Supplier, number, Today, invoiceDate, null, warehouse ? s.Warehouse : null, orderId, null, lines), s.Activity);

    private Task<Result> Revise(Scene s, Guid id, string number) =>
        _host.Run<RevisePurchaseInvoiceCommand, Result>(
            s.Buyer, new RevisePurchaseInvoiceCommand(id, number, Today, Today, Today.AddDays(30), s.Warehouse, null, null, [Line(s, 1m, 1m)]), s.Activity);

    private Task<Result> Post(Scene s, Guid id) => _host.Run<PostPurchaseInvoiceCommand, Result>(s.Buyer, new PostPurchaseInvoiceCommand(id), s.Activity);

    private Task<Result<PurchaseInvoiceView>> Get(Scene s, Guid id) =>
        _host.Run<GetPurchaseInvoiceQuery, Result<PurchaseInvoiceView>>(s.Owner, new GetPurchaseInvoiceQuery(id), s.Activity);

    private sealed record OrderRef(Guid Id, Guid ItemId);

    private async Task<OrderRef> ApprovedOrder(Scene s, decimal quantity)
    {
        var id = (await _host.Run<CreatePurchaseOrderCommand, Result<Guid>>(
            s.Owner, new CreatePurchaseOrderCommand(s.Branch, s.Supplier, s.Warehouse, null, null, null, [new PurchaseLine(s.Product, PcsOf(s), quantity, 1m)]), s.Activity)).Value;
        (await _host.Run<ApprovePurchaseOrderCommand, Result>(s.Buyer, new ApprovePurchaseOrderCommand(id), s.Activity)).IsSuccess.ShouldBeTrue();
        var view = (await _host.Run<GetPurchaseOrderQuery, Result<PurchaseOrderView>>(s.Owner, new GetPurchaseOrderQuery(id), s.Activity)).Value;
        return new OrderRef(id, view.Lines.Single().Id);
    }

    private async Task<(PurchaseOrderStatus Status, decimal Received)> Order(Scene s, Guid id)
    {
        var view = (await _host.Run<GetPurchaseOrderQuery, Result<PurchaseOrderView>>(s.Owner, new GetPurchaseOrderQuery(id), s.Activity)).Value;
        return (view.Status, view.Lines.Single().ReceivedBaseQuantity);
    }

    private async Task<decimal> Balance(Scene s)
    {
        await using var db = fixture.Create(s.Activity).Db;
        return (await db.Set<StockBalance>().Where(b => b.ProductId == s.Product).ToListAsync()).Sum(b => b.Quantity.Value);
    }

    private async Task<IReadOnlyList<StockDrift>> Drift(Scene s) =>
        (await _host.Run<ReconcileStockQuery, Result<IReadOnlyList<StockDrift>>>(s.Owner, new ReconcileStockQuery(), s.Activity)).Value;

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

internal static class PurchaseInvoiceTestExtensions
{
    /// <summary>Asserts an order's status and received quantity in one line.</summary>
    public static void Should4(this (PurchaseOrderStatus Status, decimal Received) actual, PurchaseOrderStatus status, decimal received) =>
        (actual.Status, actual.Received).ShouldBe((status, received));
}
