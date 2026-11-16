using Bmp.Application.Abstractions;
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
using Microsoft.Extensions.DependencyInjection;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>INV-1..11, TAX-4..7, MST-2: sales invoices from draft to issued and cancelled.</summary>
public sealed class SalesInvoiceTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private static readonly DateOnly Today = new(2026, 10, 7);

    // The scenarios are dated on a fixed day (Today, 2026-10-07) and the monthly invoice limit counts "this month" on the host's clock.
    // A fixed clock in the same month keeps them together, whatever the real date and even when a run crosses midnight.
    private readonly HostHarness _host = new(
        fixture.ConnectionString,
        services => services.AddSingleton<IClock>(new FakeClock { UtcNow = new DateTimeOffset(2026, 10, 15, 9, 30, 0, TimeSpan.Zero) }));

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task Issuing_numbers_the_invoice_snapshots_tax_and_takes_the_stock_out_at_average_cost()
    {
        var s = await Setup();
        var id = (await Create(s, [
            Line(s, 4m),
            new SalesInvoiceLine(null, "Delivery", null, 1m, 5m, 0m, s.ZeroRated, null)])).Value;

        (await Issue(s, id)).IsSuccess.ShouldBeTrue();

        var view = (await Get(s, id)).Value;
        (view.Status, view.DisplayNumber).ShouldBe((SalesInvoiceStatus.Issued, "INV-000001"));
        (view.Subtotal, view.TaxableTotal, view.ZeroRatedTotal, view.TaxTotal, view.Total, view.Balance).ShouldBe((65m, 60m, 5m, 3m, 68m, 68m)); // list price 15 × 4
        view.CustomerName.ShouldBe("Zed");
        var product = view.Lines.First();
        (product.Description, product.UnitPrice, product.NetAmount, product.TaxType, product.TaxRate).ShouldBe(("Item", 15m, 60m, TaxType.Standard, 5m));

        (await Balance(s)).ShouldBe(96m);
        await using var db = fixture.Create(s.Activity).Db;
        var movement = await db.Set<StockMovement>().SingleAsync(m => m.ReferenceId == id);
        (movement.MovementType, movement.Quantity.Value, movement.UnitCost.Value, movement.TotalCost.Amount, movement.ReferenceType)
            .ShouldBe((StockMovementType.Sale, 4m, 10m, 40m, StockReferenceType.Invoice));
        (await db.Set<SalesInvoiceItem>().SingleAsync(i => i.SalesInvoiceId == id && i.ProductId != null)).SaleUnitCost!.Value.Value.ShouldBe(10m);
        (await Drift(s)).ShouldBeEmpty();
    }

    [Fact]
    public async Task TAX_3_an_exempt_line_needs_an_active_reason_and_the_issued_line_keeps_its_wording()
    {
        var s = await Setup();
        var reason = (await _host.Run<CreateExemptionReasonCommand, Result<Guid>>(s.Owner, new CreateExemptionReasonCommand("EXPORT", "Export of goods", "تصدير بضائع"), s.Activity)).Value;
        var exempt = Line(s, 1m) with { TaxId = s.Exempt };

        var bare = (await Create(s, exempt)).Value;
        var refused = await Issue(s, bare);
        refused.Error!.Code.ShouldBe("TAX-3");
        refused.Error.Details!.Keys.ShouldContain("Lines[1].ExemptionReason");
        (await Get(s, bare)).Value.Status.ShouldBe(SalesInvoiceStatus.Draft);
        (await Balance(s)).ShouldBe(100m); // nothing left the shelf and no number was kept

        (await Create(s, exempt with { TaxExemptionReasonId = Guid.NewGuid() })).Error!.Code.ShouldBe("TAX-3"); // not one of this business's reasons

        var good = (await Create(s, exempt with { TaxExemptionReasonId = reason })).Value;
        (await Issue(s, good)).IsSuccess.ShouldBeTrue();
        (await Get(s, good)).Value.DisplayNumber.ShouldBe("INV-000001");

        // Editing the reason afterwards does not rewrite the issued invoice (INV-7), and a switched-off reason takes no new invoice.
        (await _host.Run<SetExemptionReasonStatusCommand, Result>(s.Owner, new SetExemptionReasonStatusCommand(reason, false), s.Activity)).IsSuccess.ShouldBeTrue();
        var line = (await Get(s, good)).Value.Lines.Single();
        (line.TaxExemptionReasonId, line.TaxExemptionReasonText, line.TaxExemptionReasonTextAr).ShouldBe((reason, "Export of goods", "تصدير بضائع"));
        (await Create(s, exempt with { TaxExemptionReasonId = reason })).Error!.Code.ShouldBe("TAX-3");
    }

    [Fact]
    public async Task The_first_issued_invoice_locks_whether_prices_include_tax()
    {
        var s = await Setup();
        (await Settings(s)).PricesIncludeTaxLocked.ShouldBeFalse();
        var id = (await Create(s, Line(s, 1m))).Value;

        await Issue(s, id);

        (await Settings(s)).PricesIncludeTaxLocked.ShouldBeTrue();
        var flip = await _host.Run<UpdateActivitySettingsCommand, Result>(
            s.Owner, new UpdateActivitySettingsCommand(new ActivitySettingsValues(true, false, false, StockCountMode.Recompute, null, 0, null, null)), s.Activity);
        flip.Error!.Code.ShouldBe("TAX-4");
    }

    [Fact]
    public async Task Tax_inclusive_prices_come_from_the_Activity_setting_at_issue_time()
    {
        var s = await Setup();
        await _host.Run<UpdateActivitySettingsCommand, Result>(
            s.Owner, new UpdateActivitySettingsCommand(new ActivitySettingsValues(true, false, false, StockCountMode.Recompute, null, 0, null, null)), s.Activity);
        var id = (await Create(s, Line(s, 1m) with { UnitPrice = 105m })).Value;

        await Issue(s, id);

        var view = (await Get(s, id)).Value;
        (view.PricesIncludeTax, view.TaxableTotal, view.TaxTotal, view.Total).ShouldBe((true, 100m, 5m, 105m));
    }

    [Fact]
    public async Task Numbers_are_gapless_and_a_refused_issue_consumes_none()
    {
        var s = await Setup();
        var tooMuch = (await Create(s, Line(s, 500m))).Value;
        (await Issue(s, tooMuch)).Error!.Code.ShouldBe("STK-10"); // 500 against 100 on hand: found after the number was taken

        (await Get(s, tooMuch)).Value.Status.ShouldBe(SalesInvoiceStatus.Draft);
        (await Balance(s)).ShouldBe(100m);

        var first = (await Create(s, Line(s, 1m))).Value;
        var second = (await Create(s, Line(s, 1m))).Value;
        await Issue(s, first);
        await Issue(s, second);

        (await Get(s, first)).Value.DisplayNumber.ShouldBe("INV-000001"); // the failed attempt left no gap
        (await Get(s, second)).Value.DisplayNumber.ShouldBe("INV-000002");
        (await Settings(s)).PricesIncludeTaxLocked.ShouldBeTrue();
    }

    [Fact]
    public async Task The_monthly_invoice_limit_counts_issued_invoices_and_blocks_the_next_issue()
    {
        // PLN-9: drafts do not count; the limit is judged before a number is spent.
        var s = await Setup();
        await using (var db = fixture.Create(s.Activity).Db)
        {
            db.Add(ActivityLimitOverride.Create(LimitKeys.MaxInvoicesMonth, 1, "Agreed with the customer", null));
            await db.SaveChangesAsync();
        }

        var first = (await Create(s, Line(s, 1m))).Value;
        var second = (await Create(s, Line(s, 1m))).Value;
        var third = (await Create(s, Line(s, 1m))).Value;

        (await Issue(s, first)).IsSuccess.ShouldBeTrue();
        var refused = await Issue(s, second);

        refused.Error!.Code.ShouldBe("PLN-8");
        refused.Error.Details!["Limit"].ShouldBe([LimitKeys.MaxInvoicesMonth]);
        (await Get(s, second)).Value.Status.ShouldBe(SalesInvoiceStatus.Draft);
        (await Get(s, third)).Value.Status.ShouldBe(SalesInvoiceStatus.Draft); // drafts were not counted

        // cancelling the issued one does not give the slot back: it was issued in the month
        (await _host.Run<CancelSalesInvoiceCommand, Result>(s.Owner, new CancelSalesInvoiceCommand(first, "Test"), s.Activity)).IsSuccess.ShouldBeTrue();
        (await Issue(s, third)).Error!.Code.ShouldBe("PLN-8");
    }

    [Fact]
    public async Task A_stocked_line_needs_a_warehouse_and_a_refused_issue_leaves_the_draft_alone()
    {
        var s = await Setup();
        var id = (await Create(s, [Line(s, 1m)], warehouse: false)).Value;

        (await Issue(s, id)).Error!.Code.ShouldBe("INV-9");

        (await Get(s, id)).Value.Status.ShouldBe(SalesInvoiceStatus.Draft);
        (await Settings(s)).PricesIncludeTaxLocked.ShouldBeFalse(); // a refused issue does not lock TAX-4
    }

    [Fact]
    public async Task A_discount_needs_the_discount_permission_and_a_changed_price_needs_the_edit_price_permission()
    {
        var s = await Setup();

        (await Create(s, Line(s, 1m) with { DiscountAmount = 1m }, seller: s.Sales)).Error!.Code.ShouldBe("INV-8");
        (await Create(s, Line(s, 1m) with { DiscountAmount = 1m }, seller: s.Manager)).IsSuccess.ShouldBeTrue();
        (await Create(s, Line(s, 1m) with { UnitPrice = 12m }, seller: s.Cashier)).Error!.Code.ShouldBe("INV-8");
        (await Create(s, Line(s, 1m) with { UnitPrice = 12m }, seller: s.Sales)).IsSuccess.ShouldBeTrue();
        (await Create(s, Line(s, 1m) with { UnitPrice = 15m }, seller: s.Cashier)).IsSuccess.ShouldBeTrue(); // the list price itself is not a change
        (await Create(s, Line(s, 1m) with { DiscountAmount = 100m }, seller: s.Manager)).Error!.Type.ShouldBe(ErrorType.Validation); // INV-8: not more than the line
    }

    [Fact]
    public async Task A_product_without_a_list_price_needs_one_typed_and_a_line_without_tax_is_refused_at_issue()
    {
        var s = await Setup();
        var unpriced = await NewProduct(s, price: null);

        (await Create(s, new SalesInvoiceLine(unpriced, null, await Pcs(s), 1m, null, 0m, s.Vat, null))).Error!.Type.ShouldBe(ErrorType.Validation);

        var noTax = (await Create(s, new SalesInvoiceLine(null, "Delivery", null, 1m, 5m, 0m, null, null))).Value;
        (await Issue(s, noTax)).Error!.Code.ShouldBe("TAX-1");
        (await Get(s, noTax)).Value.Status.ShouldBe(SalesInvoiceStatus.Draft);
    }

    [Fact]
    public async Task The_credit_limit_blocks_an_issue_unless_the_member_may_override_it()
    {
        var s = await Setup(creditLimit: 100m);
        var first = (await Create(s, Line(s, 6m))).Value; // 90 + 4.5 = 94.5, inside the limit
        (await Issue(s, first, s.Sales)).IsSuccess.ShouldBeTrue();

        var second = (await Create(s, Line(s, 1m))).Value; // 94.5 + 15.75 = 110.25, over
        (await Issue(s, second, s.Sales)).Error!.Code.ShouldBe("MST-2");
        (await Get(s, second)).Value.Status.ShouldBe(SalesInvoiceStatus.Draft);
        (await Balance(s)).ShouldBe(94m);

        (await Issue(s, second, s.Manager)).IsSuccess.ShouldBeTrue(); // Invoices.OverrideCreditLimit
    }

    [Fact]
    public async Task Cancelling_needs_a_reason_keeps_the_number_and_puts_the_stock_back_at_its_own_cost()
    {
        var s = await Setup();
        var id = (await Create(s, Line(s, 10m))).Value;
        await Issue(s, id);
        (await Balance(s)).ShouldBe(90m);

        (await Cancel(s, id, null)).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Cancel(s, id, "  ")).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Cancel(s, id, "Wrong customer", s.Cashier)).Error!.Code.ShouldBe("ROL-6");
        (await Cancel(s, id, "Wrong customer", s.Accountant)).IsSuccess.ShouldBeTrue();

        var view = (await Get(s, id)).Value;
        (view.Status, view.DisplayNumber, view.CancelReason).ShouldBe((SalesInvoiceStatus.Cancelled, "INV-000001", "Wrong customer"));
        (await Balance(s)).ShouldBe(100m);
        await using var db = fixture.Create(s.Activity).Db;
        var movements = await db.Set<StockMovement>().Where(m => m.ReferenceId == id).ToListAsync();
        movements.Count.ShouldBe(2);
        movements.Single(m => m.ReversalOfMovementId != null).UnitCost.Value.ShouldBe(10m);
        (await Drift(s)).ShouldBeEmpty();

        (await Cancel(s, id, "Again")).Error!.Code.ShouldBe("INV-6"); // already cancelled
        (await Issue(s, id)).Error!.Code.ShouldBe("INV-4");
    }

    [Fact]
    public async Task An_invoice_with_a_return_or_payment_against_it_cannot_be_cancelled()
    {
        var s = await Setup();
        var id = (await Create(s, Line(s, 10m))).Value;
        await Issue(s, id);

        await using (var db = fixture.Create(s.Activity).Db)
        {
            var invoice = await db.Set<SalesInvoice>().Include(i => i.Items).SingleAsync(i => i.Id == id);
            var returned = typeof(SalesInvoice).GetProperty(nameof(SalesInvoice.PaidAmount))!;
            returned.SetValue(invoice, Money.Of(10m)); // what payment posting will do in Phase 7
            await db.SaveChangesAsync();
        }

        (await Cancel(s, id, "Mistake")).Error!.Code.ShouldBe("INV-6");
        (await Get(s, id)).Value.Status.ShouldBe(SalesInvoiceStatus.Issued);
        (await Balance(s)).ShouldBe(90m);
    }

    [Fact]
    public async Task An_issued_invoice_is_final_except_for_its_notes()
    {
        var s = await Setup();
        var id = (await Create(s, Line(s, 1m))).Value;
        await Issue(s, id);

        (await Revise(s, id)).Error!.Code.ShouldBe("INV-4");
        (await Issue(s, id)).Error!.Code.ShouldBe("INV-4");
        (await _host.Run<DeleteSalesInvoiceCommand, Result>(s.Manager, new DeleteSalesInvoiceCommand(id), s.Activity)).Error!.Code.ShouldBe("INV-4");
        (await _host.Run<UpdateSalesInvoiceNotesCommand, Result>(s.Manager, new UpdateSalesInvoiceNotesCommand(id, "Collected by courier"), s.Activity)).IsSuccess.ShouldBeTrue();
        (await Get(s, id)).Value.Notes.ShouldBe("Collected by courier");
    }

    [Fact]
    public async Task A_draft_can_be_revised_and_deleted_and_has_no_number_or_stock_effect()
    {
        var s = await Setup();
        var id = (await Create(s, Line(s, 1m))).Value;

        (await Get(s, id)).Value.DisplayNumber.ShouldBeNull();
        (await Revise(s, id)).IsSuccess.ShouldBeTrue();
        (await Balance(s)).ShouldBe(100m);
        (await _host.Run<DeleteSalesInvoiceCommand, Result>(s.Manager, new DeleteSalesInvoiceCommand(id), s.Activity)).IsSuccess.ShouldBeTrue();
        (await Get(s, id)).Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    [Fact]
    public async Task The_due_date_defaults_from_the_customer_terms_cannot_precede_the_invoice_and_overdue_is_derived()
    {
        var s = await Setup(terms: 45);
        var id = (await Create(s, Line(s, 1m))).Value;

        var view = (await Get(s, id)).Value;
        view.DueDate.ShouldBe(view.InvoiceDate.AddDays(45));
        (await _host.Run<CreateSalesInvoiceCommand, Result<Guid>>(
            s.Manager, new CreateSalesInvoiceCommand(s.Branch, s.Customer, Today, Today.AddDays(-1), s.Warehouse, null, [Line(s, 1m)]), s.Activity))
            .Error!.Type.ShouldBe(ErrorType.Validation);

        var past = (await _host.Run<CreateSalesInvoiceCommand, Result<Guid>>(
            s.Manager, new CreateSalesInvoiceCommand(s.Branch, s.Customer, Today.AddDays(-40), Today.AddDays(-10), s.Warehouse, null, [Line(s, 1m)]), s.Activity)).Value;
        (await Get(s, past)).Value.IsOverdue.ShouldBeFalse(); // a draft is never overdue
        await Issue(s, past);
        (await Get(s, past)).Value.IsOverdue.ShouldBeTrue();
        (await _host.Run<ListSalesInvoicesQuery, Result<IReadOnlyList<SalesInvoiceSummary>>>(s.Manager, new ListSalesInvoicesQuery(SalesInvoiceStatus.Issued), s.Activity))
            .Value.Single().IsOverdue.ShouldBeTrue();
    }

    [Fact]
    public async Task A_switched_off_customer_takes_no_new_invoices_and_roles_and_Activities_limit_access()
    {
        var s = await Setup();
        var other = await Setup();
        var id = (await Create(s, Line(s, 1m))).Value;

        (await _host.Run<GetSalesInvoiceQuery, Result<SalesInvoiceView>>(s.Storekeeper, new GetSalesInvoiceQuery(id), s.Activity)).Error!.Code.ShouldBe("ROL-6");
        (await _host.Run<IssueSalesInvoiceCommand, Result>(s.Storekeeper, new IssueSalesInvoiceCommand(id), s.Activity)).Error!.Code.ShouldBe("ROL-6");
        (await _host.Run<GetSalesInvoiceQuery, Result<SalesInvoiceView>>(other.Owner, new GetSalesInvoiceQuery(id), other.Activity)).Error!.Type.ShouldBe(ErrorType.NotFound);

        await _host.Run<SetCustomerStatusCommand, Result>(s.Owner, new SetCustomerStatusCommand(s.Customer, false), s.Activity);
        (await Create(s, Line(s, 1m))).Error!.Code.ShouldBe("MST-1");
        (await Issue(s, id)).Error!.Code.ShouldBe("MST-1");
    }

    // ---------------------------------------------------------------------------------------------------------------

    private sealed record Scene(
        Guid Activity, Guid Owner, Guid Manager, Guid Sales, Guid Cashier, Guid Accountant, Guid Storekeeper, Guid Branch, Guid Warehouse, Guid Customer,
        Guid Product, Guid Vat, Guid ZeroRated, Guid Exempt);

    /// <summary>An Activity with 100 pieces of "Item" at cost 10.000 in stock, sold at a list price of 15.000 with 5% VAT.</summary>
    private async Task<Scene> Setup(decimal? creditLimit = null, int? terms = null)
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Sales Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        var warehouse = (await _host.Run<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(owner, new ListWarehousesQuery(), activity)).Value.Single();
        var customer = (await _host.Run<CreateCustomerCommand, Result<Guid>>(
            owner, new CreateCustomerCommand(new PartyInput("CUS1", "Zed", null, "OM999", null, null, "Main St", "Muscat", null, terms), CustomerType.Business, creditLimit), activity)).Value;
        var taxes = (await _host.Run<ListTaxesQuery, Result<IReadOnlyList<TaxView>>>(owner, new ListTaxesQuery(), activity)).Value;
        var scene = new Scene(
            activity, owner, await AddMember(activity, SystemRoles.Manager), await AddMember(activity, SystemRoles.Sales), await AddMember(activity, SystemRoles.Cashier),
            await AddMember(activity, SystemRoles.Accountant), await AddMember(activity, SystemRoles.Storekeeper), warehouse.BranchId, warehouse.Id, customer, Guid.Empty,
            taxes.Single(t => t.Code == "VAT-STD").Id, taxes.Single(t => t.Code == "VAT-ZERO").Id, taxes.Single(t => t.Code == "VAT-EXEMPT").Id);
        scene = scene with { Product = await NewProduct(scene, price: 15m) };

        var pcs = await Pcs(scene);
        var supplier = (await _host.Run<CreateSupplierCommand, Result<Guid>>(
            owner, new CreateSupplierCommand(new PartyInput("SUP1", "Acme", null, null, null, null, null, null, null, null), null), activity)).Value;
        var purchase = (await _host.Run<CreatePurchaseInvoiceCommand, Result<Guid>>(
            scene.Manager, new CreatePurchaseInvoiceCommand(
                scene.Branch, supplier, "SI-1", Today, Today, null, scene.Warehouse, null, null,
                [new PurchaseInvoiceLine(scene.Product, null, pcs, 100m, 10m, 0m, scene.Vat, null, null)]), activity)).Value;
        (await _host.Run<PostPurchaseInvoiceCommand, Result>(scene.Manager, new PostPurchaseInvoiceCommand(purchase), activity)).IsSuccess.ShouldBeTrue();
        return scene;
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, Guid> _pcs = new();

    private async Task<Guid> Pcs(Scene s) =>
        _pcs.TryGetValue(s.Activity, out var id)
            ? id
            : _pcs[s.Activity] = (await _host.Run<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(s.Owner, new ListUnitsQuery(), s.Activity)).Value.Single(u => u.Code == "PCS").Id;

    private async Task<Guid> NewProduct(Scene s, decimal? price)
    {
        var input = new ProductInput(null, "Item", null, ProductType.Goods, null, await Pcs(s), null, true, null);
        return (await _host.Run<CreateProductCommand, Result<Guid>>(s.Owner, new CreateProductCommand(input, null, price, null), s.Activity)).Value;
    }

    private SalesInvoiceLine Line(Scene s, decimal quantity) =>
        new(s.Product, null, _pcs[s.Activity], quantity, null, 0m, s.Vat, null);

    private Task<Result<Guid>> Create(Scene s, SalesInvoiceLine line, Guid? seller = null) => Create(s, [line], seller: seller);

    private Task<Result<Guid>> Create(Scene s, IReadOnlyList<SalesInvoiceLine> lines, bool warehouse = true, Guid? seller = null) =>
        _host.Run<CreateSalesInvoiceCommand, Result<Guid>>(
            seller ?? s.Manager, new CreateSalesInvoiceCommand(s.Branch, s.Customer, Today, null, warehouse ? s.Warehouse : null, null, lines), s.Activity);

    private Task<Result> Revise(Scene s, Guid id) =>
        _host.Run<ReviseSalesInvoiceCommand, Result>(s.Manager, new ReviseSalesInvoiceCommand(id, Today, Today.AddDays(30), s.Warehouse, "revised", [Line(s, 2m)]), s.Activity);

    private Task<Result> Issue(Scene s, Guid id, Guid? by = null) => _host.Run<IssueSalesInvoiceCommand, Result>(by ?? s.Manager, new IssueSalesInvoiceCommand(id), s.Activity);

    private Task<Result> Cancel(Scene s, Guid id, string? reason, Guid? by = null) =>
        _host.Run<CancelSalesInvoiceCommand, Result>(by ?? s.Manager, new CancelSalesInvoiceCommand(id, reason), s.Activity);

    private Task<Result<SalesInvoiceView>> Get(Scene s, Guid id) =>
        _host.Run<GetSalesInvoiceQuery, Result<SalesInvoiceView>>(s.Manager, new GetSalesInvoiceQuery(id), s.Activity);

    private async Task<ActivitySettingsView> Settings(Scene s) =>
        (await _host.Run<GetActivitySettingsQuery, Result<ActivitySettingsView>>(s.Owner, new GetActivitySettingsQuery(), s.Activity)).Value;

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
