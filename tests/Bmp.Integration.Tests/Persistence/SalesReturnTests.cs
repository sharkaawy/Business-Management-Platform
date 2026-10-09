using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Inventory;
using Bmp.Application.Purchasing;
using Bmp.Application.Sales;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Inventory;
using Bmp.Domain.Platform;
using Bmp.Domain.Sales;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>RET-1..3, RET-5, RET-7, TAX-9, INV-6: sales returns against issued invoices.</summary>
public sealed class SalesReturnTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private static readonly DateOnly Today = new(2026, 10, 7);

    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task A_return_takes_back_the_original_price_and_tax_restocks_at_the_sale_cost_and_reduces_the_balance()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 10m); // 150.000 + 7.500 tax
        (await Balance(s)).ShouldBe(90m);

        var id = (await Create(s, invoice.Id, [new SalesReturnLine(invoice.ItemId, 4m, true, null)])).Value;
        (await Post(s, id)).IsSuccess.ShouldBeTrue();

        var view = (await Get(s, id)).Value;
        (view.Number, view.Status, view.Subtotal, view.TaxTotal, view.Total, view.CreditApplied, view.CreditUnapplied).ShouldBe(("SR-000001", SalesReturnStatus.Posted, 60m, 3m, 63m, 63m, 0m));
        view.Lines.Single().TaxRate.ShouldBe(5m);

        (await Balance(s)).ShouldBe(94m);
        var sale = (await Invoice(s, invoice.Id)).Value;
        (sale.CreditedAmount, sale.Balance).ShouldBe((63m, 94.5m));
        sale.Lines.Single().ReturnedBaseQuantity.ShouldBe(4m);
        await using var db = fixture.Create(s.Activity).Db;
        var movement = await db.Set<StockMovement>().SingleAsync(m => m.ReferenceId == id);
        (movement.MovementType, movement.Quantity.Value, movement.UnitCost.Value, movement.ReferenceType).ShouldBe((StockMovementType.SalesReturn, 4m, 10m, StockReferenceType.SalesReturn));
        (await Drift(s)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_return_uses_the_original_price_even_after_the_list_price_changed()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 2m);
        await _host.Run<SetProductPriceCommand, Result>(s.Manager, new SetProductPriceCommand(s.Product, await Pcs(s), 99m, null), s.Activity);

        var id = (await Create(s, invoice.Id, [new SalesReturnLine(invoice.ItemId, 1m, true, null)])).Value;
        await Post(s, id);

        (await Get(s, id)).Value.Total.ShouldBe(15.75m); // 15 + 5%, not 99
    }

    [Fact]
    public async Task Successive_returns_add_up_to_exactly_the_original_line_and_never_beyond()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 7m, price: 3.337m);
        var original = (await Invoice(s, invoice.Id)).Value.Lines.Single();

        decimal net = 0, tax = 0;
        foreach (var quantity in new[] { 3m, 2m, 2m })
        {
            var id = (await Create(s, invoice.Id, [new SalesReturnLine(invoice.ItemId, quantity, true, null)])).Value;
            (await Post(s, id)).IsSuccess.ShouldBeTrue();
            var view = (await Get(s, id)).Value;
            net += view.Subtotal;
            tax += view.TaxTotal;
        }

        (net, tax).ShouldBe((original.NetAmount, original.TaxAmount)); // no fils lost or given back twice
        var extra = (await Create(s, invoice.Id, [new SalesReturnLine(invoice.ItemId, 1m, true, null)])).Value;
        (await Post(s, extra)).Error!.Code.ShouldBe("RET-2");
        (await Balance(s)).ShouldBe(100m);
    }

    [Fact]
    public async Task Parallel_returns_of_the_last_goods_let_only_one_through()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 10m);
        var drafts = new List<Guid>();
        for (var n = 0; n < 4; n++)
        {
            drafts.Add((await Create(s, invoice.Id, [new SalesReturnLine(invoice.ItemId, 10m, true, null)])).Value);
        }

        var results = await Task.WhenAll(drafts.Select(d => Post(s, d)));

        results.Count(r => r.IsSuccess).ShouldBe(1);
        (await Balance(s)).ShouldBe(100m);
        (await Invoice(s, invoice.Id)).Value.Lines.Single().ReturnedBaseQuantity.ShouldBe(10m);
        (await Drift(s)).ShouldBeEmpty();
    }


    [Fact]
    public async Task A_return_that_sees_a_stale_invoice_fails_cleanly_instead_of_building_a_zero_value_credit_note()
    {
        // Regression for the flaky parallel test: the posted returns include a return the loaded invoice row does not know about yet.
        // Simulated by rewinding the invoice line's returned quantity after the first return committed.
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 10m);
        var first = (await Create(s, invoice.Id, [new SalesReturnLine(invoice.ItemId, 10m, true, null)])).Value;
        var second = (await Create(s, invoice.Id, [new SalesReturnLine(invoice.ItemId, 10m, true, null)])).Value;
        (await Post(s, first)).IsSuccess.ShouldBeTrue();
        await using (var db = fixture.Create(s.Activity).Db)
        {
            await db.Database.ExecuteSqlRawAsync("UPDATE [sales].[InvoiceItem] SET [ReturnedQuantity] = 0 WHERE [Id] = {0}", invoice.ItemId);
        }

        var result = await Post(s, second);

        result.Error!.Type.ShouldBe(ErrorType.Concurrency);
    }

    [Fact]
    public async Task A_damaged_return_refunds_but_does_not_restock()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 5m);

        var id = (await Create(s, invoice.Id, [new SalesReturnLine(invoice.ItemId, 2m, false, null)])).Value;
        (await Post(s, id)).IsSuccess.ShouldBeTrue();

        (await Get(s, id)).Value.Total.ShouldBe(31.5m);
        (await Balance(s)).ShouldBe(95m); // still 100 - 5
        await using var db = fixture.Create(s.Activity).Db;
        (await db.Set<StockMovement>().CountAsync(m => m.ReferenceId == id)).ShouldBe(0);
    }

    [Fact]
    public async Task What_the_return_exceeds_on_a_paid_invoice_becomes_customer_credit()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 10m);
        await using (var db = fixture.Create(s.Activity).Db)
        {
            var row = await db.Set<SalesInvoice>().SingleAsync(i => i.Id == invoice.Id);
            typeof(SalesInvoice).GetProperty(nameof(SalesInvoice.PaidAmount))!.SetValue(row, row.Total); // what payment posting will do in Phase 7
            await db.SaveChangesAsync();
        }

        var id = (await Create(s, invoice.Id, [new SalesReturnLine(invoice.ItemId, 4m, true, null)])).Value;
        await Post(s, id);

        var view = (await Get(s, id)).Value;
        (view.Total, view.CreditApplied, view.CreditUnapplied).ShouldBe((63m, 0m, 63m));
    }

    [Fact]
    public async Task The_return_window_blocks_a_late_return()
    {
        var s = await Setup();
        await _host.Run<UpdateActivitySettingsCommand, Result>(
            s.Owner, new UpdateActivitySettingsCommand(new ActivitySettingsValues(false, false, false, StockCountMode.Recompute, 5, 0, null, null)), s.Activity);
        var invoice = await IssuedInvoice(s, 3m);

        var line = new[] { new SalesReturnLine(invoice.ItemId, 1m, true, null) };
        (await Create(s, invoice.Id, line, Today.AddDays(10))).Error!.Code.ShouldBe("RET-7");
        (await Create(s, invoice.Id, line, Today.AddDays(5))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Only_an_issued_invoice_can_be_returned_and_a_returned_invoice_cannot_be_cancelled()
    {
        var s = await Setup();
        var draft = (await _host.Run<CreateSalesInvoiceCommand, Result<Guid>>(
            s.Manager, new CreateSalesInvoiceCommand(s.Branch, s.Customer, Today, null, s.Warehouse, null, [new SalesInvoiceLine(s.Product, null, await Pcs(s), 1m, null, 0m, s.Vat, null)]), s.Activity)).Value;
        (await Create(s, draft, [new SalesReturnLine(Guid.NewGuid(), 1m, true, null)])).Error!.Code.ShouldBe("RET-1");

        var invoice = await IssuedInvoice(s, 4m);
        (await Create(s, invoice.Id, [new SalesReturnLine(Guid.NewGuid(), 1m, true, null)])).Error!.Code.ShouldBe("RET-1"); // not a line of the invoice
        var id = (await Create(s, invoice.Id, [new SalesReturnLine(invoice.ItemId, 1m, true, null)])).Value;
        await Post(s, id);

        (await _host.Run<CancelSalesInvoiceCommand, Result>(s.Manager, new CancelSalesInvoiceCommand(invoice.Id, "Mistake"), s.Activity)).Error!.Code.ShouldBe("INV-6");
    }

    [Fact]
    public async Task A_posted_return_is_final_a_draft_can_be_revised_and_deleted_and_roles_limit_access()
    {
        var s = await Setup();
        var other = await Setup();
        var invoice = await IssuedInvoice(s, 6m);
        var line = new[] { new SalesReturnLine(invoice.ItemId, 1m, true, null) };
        var id = (await Create(s, invoice.Id, line)).Value;

        (await _host.Run<ReviseSalesReturnCommand, Result>(s.Manager, new ReviseSalesReturnCommand(id, s.Warehouse, Today, "changed", [new SalesReturnLine(invoice.ItemId, 2m, true, null)]), s.Activity))
            .IsSuccess.ShouldBeTrue();
        (await _host.Run<PostSalesReturnCommand, Result>(s.Storekeeper, new PostSalesReturnCommand(id), s.Activity)).Error!.Code.ShouldBe("ROL-6");
        (await _host.Run<GetSalesReturnQuery, Result<SalesReturnView>>(other.Owner, new GetSalesReturnQuery(id), other.Activity)).Error!.Type.ShouldBe(ErrorType.NotFound);

        await Post(s, id);
        (await Post(s, id)).Error!.Code.ShouldBe("INV-4");
        (await _host.Run<DeleteSalesReturnCommand, Result>(s.Manager, new DeleteSalesReturnCommand(id), s.Activity)).Error!.Code.ShouldBe("INV-4");

        var draft = (await Create(s, invoice.Id, line)).Value;
        (await _host.Run<DeleteSalesReturnCommand, Result>(s.Manager, new DeleteSalesReturnCommand(draft), s.Activity)).IsSuccess.ShouldBeTrue();
    }

    // ---------------------------------------------------------------------------------------------------------------

    private sealed record Scene(Guid Activity, Guid Owner, Guid Manager, Guid Storekeeper, Guid Branch, Guid Warehouse, Guid Customer, Guid Product, Guid Vat);

    private sealed record Sold(Guid Id, Guid ItemId);

    /// <summary>An Activity with 100 pieces of "Item" at cost 10.000, sold at a list price of 15.000 with 5% VAT.</summary>
    private async Task<Scene> Setup()
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Return Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        var warehouse = (await _host.Run<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(owner, new ListWarehousesQuery(), activity)).Value.Single();
        var customer = (await _host.Run<CreateCustomerCommand, Result<Guid>>(
            owner, new CreateCustomerCommand(new PartyInput("CUS1", "Zed", null, "OM999", null, null, null, "Muscat", null, null), CustomerType.Business, null), activity)).Value;
        var taxes = (await _host.Run<ListTaxesQuery, Result<IReadOnlyList<TaxView>>>(owner, new ListTaxesQuery(), activity)).Value;
        var scene = new Scene(
            activity, owner, await AddMember(activity, SystemRoles.Manager), await AddMember(activity, SystemRoles.Storekeeper), warehouse.BranchId, warehouse.Id, customer,
            Guid.Empty, taxes.Single(t => t.Code == "VAT-STD").Id);
        var pcs = await Pcs(scene);
        var product = (await _host.Run<CreateProductCommand, Result<Guid>>(
            owner, new CreateProductCommand(new ProductInput(null, "Item", null, ProductType.Goods, null, pcs, null, true, null), null, 15m, null), activity)).Value;
        scene = scene with { Product = product };

        var supplier = (await _host.Run<CreateSupplierCommand, Result<Guid>>(
            owner, new CreateSupplierCommand(new PartyInput("SUP1", "Acme", null, null, null, null, null, null, null, null), null), activity)).Value;
        var purchase = (await _host.Run<CreatePurchaseInvoiceCommand, Result<Guid>>(
            scene.Manager, new CreatePurchaseInvoiceCommand(
                scene.Branch, supplier, "SI-1", Today, Today, null, scene.Warehouse, null, null,
                [new PurchaseInvoiceLine(product, null, pcs, 100m, 10m, 0m, scene.Vat, null, null)]), activity)).Value;
        (await _host.Run<PostPurchaseInvoiceCommand, Result>(scene.Manager, new PostPurchaseInvoiceCommand(purchase), activity)).IsSuccess.ShouldBeTrue();
        return scene;
    }

    private async Task<Guid> Pcs(Scene s) =>
        (await _host.Run<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(s.Owner, new ListUnitsQuery(), s.Activity)).Value.Single(u => u.Code == "PCS").Id;

    private async Task<Sold> IssuedInvoice(Scene s, decimal quantity, decimal? price = null)
    {
        var id = (await _host.Run<CreateSalesInvoiceCommand, Result<Guid>>(
            s.Manager, new CreateSalesInvoiceCommand(s.Branch, s.Customer, Today, null, s.Warehouse, null, [new SalesInvoiceLine(s.Product, null, await Pcs(s), quantity, price, 0m, s.Vat, null)]), s.Activity)).Value;
        (await _host.Run<IssueSalesInvoiceCommand, Result>(s.Manager, new IssueSalesInvoiceCommand(id), s.Activity)).IsSuccess.ShouldBeTrue();
        return new Sold(id, (await Invoice(s, id)).Value.Lines.Single().Id);
    }

    private Task<Result<Guid>> Create(Scene s, Guid invoice, IReadOnlyList<SalesReturnLine> lines, DateOnly? date = null) =>
        _host.Run<CreateSalesReturnCommand, Result<Guid>>(s.Manager, new CreateSalesReturnCommand(invoice, s.Warehouse, date ?? Today, null, lines), s.Activity);

    private Task<Result> Post(Scene s, Guid id) => _host.Run<PostSalesReturnCommand, Result>(s.Manager, new PostSalesReturnCommand(id), s.Activity);

    private Task<Result<SalesReturnView>> Get(Scene s, Guid id) =>
        _host.Run<GetSalesReturnQuery, Result<SalesReturnView>>(s.Manager, new GetSalesReturnQuery(id), s.Activity);

    private Task<Result<SalesInvoiceView>> Invoice(Scene s, Guid id) =>
        _host.Run<GetSalesInvoiceQuery, Result<SalesInvoiceView>>(s.Manager, new GetSalesInvoiceQuery(id), s.Activity);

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
