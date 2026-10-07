using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Purchasing;
using Bmp.Application.Sales;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Platform;
using Bmp.Domain.Sales;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>RET-4..6: credit notes, price adjustments and customer credit.</summary>
public sealed class CreditNoteTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private static readonly DateOnly Today = new(2026, 10, 7);

    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task Posting_a_return_issues_a_gapless_credit_note_with_the_returns_own_totals()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 10m);

        await Return(s, invoice, 4m);
        await Return(s, invoice, 1m);

        var notes = (await _host.Run<ListCreditNotesQuery, Result<IReadOnlyList<CreditNoteSummary>>>(s.Manager, new ListCreditNotesQuery(), s.Activity)).Value;
        notes.Select(n => n.DisplayNumber).Order().ShouldBe(["CN-000001", "CN-000002"]);
        var first = (await _host.Run<GetCreditNoteQuery, Result<CreditNoteView>>(s.Manager, new GetCreditNoteQuery(notes.Single(n => n.DisplayNumber == "CN-000001").Id), s.Activity)).Value;
        (first.Kind, first.Subtotal, first.TaxTotal, first.Total, first.CreditApplied, first.CreditUnapplied, first.SalesReturnId is not null).ShouldBe((CreditNoteKind.Return, 60m, 3m, 63m, 63m, 0m, true));
        (await Credit(s)).Balance.ShouldBe(0m);
    }

    [Fact]
    public async Task What_a_paid_invoice_cannot_absorb_becomes_customer_credit()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 10m);
        await MarkPaid(s, invoice.Id);

        await Return(s, invoice, 4m);

        var credit = await Credit(s);
        credit.Balance.ShouldBe(63m);
        (credit.Entries.Single().Type, credit.Entries.Single().CreditNoteNumber).ShouldBe((CustomerCreditEntryType.Earned, "CN-000001"));
    }

    [Fact]
    public async Task A_price_adjustment_needs_a_reason_takes_the_lines_tax_and_reduces_the_balance()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 10m); // 157.500

        (await Adjust(s, invoice, 10m, null)).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Adjust(s, invoice, 10m, "  ")).Error!.Type.ShouldBe(ErrorType.Validation);
        (await Adjust(s, invoice, 0m, "Goodwill")).Error!.Type.ShouldBe(ErrorType.Validation);
        var id = (await Adjust(s, invoice, 10m, "Price match")).Value;

        var note = (await _host.Run<GetCreditNoteQuery, Result<CreditNoteView>>(s.Manager, new GetCreditNoteQuery(id), s.Activity)).Value;
        (note.DisplayNumber, note.Kind, note.Subtotal, note.TaxTotal, note.Total, note.Reason).ShouldBe(("CN-000001", CreditNoteKind.PriceAdjustment, 10m, 0.5m, 10.5m, "Price match"));
        var sale = (await Invoice(s, invoice.Id)).Value;
        (sale.CreditedAmount, sale.Balance).ShouldBe((10.5m, 147m));
    }

    [Fact]
    public async Task Credits_together_can_never_exceed_what_the_invoice_was_worth()
    {
        var s = await Setup();
        var invoice = await IssuedInvoice(s, 10m); // 157.500

        (await Adjust(s, invoice, 200m, "Too much")).Error!.Code.ShouldBe("RET-4");
        (await Adjust(s, invoice, 100m, "Big discount")).IsSuccess.ShouldBeTrue(); // 105.000

        var all = (await Create(s, invoice, 10m)).Value;
        (await Post(s, all)).Error!.Code.ShouldBe("RET-4"); // 157.5 more would pass the invoice's total
        var some = (await Create(s, invoice, 3m)).Value;
        (await Post(s, some)).IsSuccess.ShouldBeTrue(); // 47.250 brings it to 152.250
        (await Balance(s)).ShouldBe(93m);
    }

    [Fact]
    public async Task Customer_credit_settles_another_invoice_but_never_more_than_the_credit_or_the_balance()
    {
        var s = await Setup();
        var paid = await IssuedInvoice(s, 10m);
        await MarkPaid(s, paid.Id);
        await Return(s, paid, 4m); // 63.000 of credit
        var next = await IssuedInvoice(s, 2m); // 31.500

        (await Apply(s, next.Id, 70m)).Error!.Code.ShouldBe("RET-5"); // more than the credit
        (await Apply(s, next.Id, 40m)).Error!.Code.ShouldBe("RET-5"); // more than the invoice owes
        (await Apply(s, next.Id, 0m)).Error!.Code.ShouldBe("RET-5");
        (await Apply(s, next.Id, 30m)).IsSuccess.ShouldBeTrue();

        (await Invoice(s, next.Id)).Value.Balance.ShouldBe(1.5m);
        var credit = await Credit(s);
        credit.Balance.ShouldBe(33m);
        credit.Entries.Select(e => e.Type).ShouldBe([CustomerCreditEntryType.Earned, CustomerCreditEntryType.Applied]);

        var third = await IssuedInvoice(s, 4m); // 63.000
        (await Apply(s, third.Id, 40m)).Error!.Code.ShouldBe("RET-5"); // only 33 left
        (await Apply(s, third.Id, 33m)).IsSuccess.ShouldBeTrue();
        (await Credit(s)).Balance.ShouldBe(0m);
    }

    [Fact]
    public async Task Parallel_applications_of_the_same_credit_let_only_one_through()
    {
        var s = await Setup();
        var paid = await IssuedInvoice(s, 10m);
        await MarkPaid(s, paid.Id);
        await Return(s, paid, 4m); // 63.000
        var first = await IssuedInvoice(s, 4m);
        var second = await IssuedInvoice(s, 4m);

        var results = await Task.WhenAll(Apply(s, first.Id, 40m), Apply(s, second.Id, 40m));

        results.Count(r => r.IsSuccess).ShouldBe(1);
        (await Credit(s)).Balance.ShouldBe(23m);
    }

    [Fact]
    public async Task Roles_and_Activities_limit_credit_notes()
    {
        var s = await Setup();
        var other = await Setup();
        var invoice = await IssuedInvoice(s, 2m);

        (await _host.Run<IssuePriceAdjustmentCommand, Result<Guid>>(s.Cashier, new IssuePriceAdjustmentCommand(invoice.Id, invoice.ItemId, 1m, "x", Today), s.Activity)).Error!.Code.ShouldBe("ROL-6");
        (await _host.Run<ApplyCustomerCreditCommand, Result>(s.Storekeeper, new ApplyCustomerCreditCommand(invoice.Id, 1m), s.Activity)).Error!.Code.ShouldBe("ROL-6");
        var id = (await Adjust(s, invoice, 1m, "Goodwill")).Value;
        (await _host.Run<GetCreditNoteQuery, Result<CreditNoteView>>(other.Owner, new GetCreditNoteQuery(id), other.Activity)).Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    // ---------------------------------------------------------------------------------------------------------------

    private sealed record Scene(Guid Activity, Guid Owner, Guid Manager, Guid Cashier, Guid Storekeeper, Guid Branch, Guid Warehouse, Guid Customer, Guid Product, Guid Vat);

    private sealed record Sold(Guid Id, Guid ItemId);

    /// <summary>An Activity with 100 pieces of "Item" at cost 10.000, sold at a list price of 15.000 with 5% VAT.</summary>
    private async Task<Scene> Setup()
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Credit Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        var warehouse = (await _host.Run<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(owner, new ListWarehousesQuery(), activity)).Value.Single();
        var customer = (await _host.Run<CreateCustomerCommand, Result<Guid>>(
            owner, new CreateCustomerCommand(new PartyInput("CUS1", "Zed", null, "OM999", null, null, null, "Muscat", null, null), CustomerType.Business, null), activity)).Value;
        var taxes = (await _host.Run<ListTaxesQuery, Result<IReadOnlyList<TaxView>>>(owner, new ListTaxesQuery(), activity)).Value;
        var scene = new Scene(
            activity, owner, await AddMember(activity, SystemRoles.Manager), await AddMember(activity, SystemRoles.Cashier), await AddMember(activity, SystemRoles.Storekeeper),
            warehouse.BranchId, warehouse.Id, customer, Guid.Empty, taxes.Single(t => t.Code == "VAT-STD").Id);
        var pcs = await Pcs(scene);
        var product = (await _host.Run<CreateProductCommand, Result<Guid>>(
            owner, new CreateProductCommand(new ProductInput(null, "Item", null, ProductType.Goods, null, pcs, null, true, null), null, 15m, null), activity)).Value;
        scene = scene with { Product = product };

        var supplier = (await _host.Run<CreateSupplierCommand, Result<Guid>>(
            owner, new CreateSupplierCommand(new PartyInput("SUP1", "Acme", null, null, null, null, null, null, null, null), null), activity)).Value;
        var purchase = (await _host.Run<CreatePurchaseInvoiceCommand, Result<Guid>>(
            scene.Manager, new CreatePurchaseInvoiceCommand(
                scene.Branch, supplier, "SI-1", Today, Today, null, scene.Warehouse, null, null,
                [new PurchaseInvoiceLine(product, null, pcs, 1000m, 10m, 0m, scene.Vat, null, null)]), activity)).Value;
        (await _host.Run<PostPurchaseInvoiceCommand, Result>(scene.Manager, new PostPurchaseInvoiceCommand(purchase), activity)).IsSuccess.ShouldBeTrue();
        return scene;
    }

    private async Task<Guid> Pcs(Scene s) =>
        (await _host.Run<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(s.Owner, new ListUnitsQuery(), s.Activity)).Value.Single(u => u.Code == "PCS").Id;

    private async Task<Sold> IssuedInvoice(Scene s, decimal quantity)
    {
        var id = (await _host.Run<CreateSalesInvoiceCommand, Result<Guid>>(
            s.Manager, new CreateSalesInvoiceCommand(s.Branch, s.Customer, Today, null, s.Warehouse, null, [new SalesInvoiceLine(s.Product, null, await Pcs(s), quantity, null, 0m, s.Vat, null)]), s.Activity)).Value;
        (await _host.Run<IssueSalesInvoiceCommand, Result>(s.Manager, new IssueSalesInvoiceCommand(id), s.Activity)).IsSuccess.ShouldBeTrue();
        return new Sold(id, (await Invoice(s, id)).Value.Lines.Single().Id);
    }

    private Task<Result<Guid>> Create(Scene s, Sold invoice, decimal quantity) =>
        _host.Run<CreateSalesReturnCommand, Result<Guid>>(
            s.Manager, new CreateSalesReturnCommand(invoice.Id, s.Warehouse, Today, null, [new SalesReturnLine(invoice.ItemId, quantity, true, null)]), s.Activity);

    private Task<Result> Post(Scene s, Guid id) => _host.Run<PostSalesReturnCommand, Result>(s.Manager, new PostSalesReturnCommand(id), s.Activity);

    private async Task Return(Scene s, Sold invoice, decimal quantity) => (await Post(s, (await Create(s, invoice, quantity)).Value)).IsSuccess.ShouldBeTrue();

    private Task<Result<Guid>> Adjust(Scene s, Sold invoice, decimal amount, string? reason) =>
        _host.Run<IssuePriceAdjustmentCommand, Result<Guid>>(s.Manager, new IssuePriceAdjustmentCommand(invoice.Id, invoice.ItemId, amount, reason, Today), s.Activity);

    private Task<Result> Apply(Scene s, Guid invoice, decimal amount) =>
        _host.Run<ApplyCustomerCreditCommand, Result>(s.Manager, new ApplyCustomerCreditCommand(invoice, amount), s.Activity);

    private async Task<CustomerCreditView> Credit(Scene s) =>
        (await _host.Run<GetCustomerCreditQuery, Result<CustomerCreditView>>(s.Manager, new GetCustomerCreditQuery(s.Customer), s.Activity)).Value;

    private Task<Result<SalesInvoiceView>> Invoice(Scene s, Guid id) =>
        _host.Run<GetSalesInvoiceQuery, Result<SalesInvoiceView>>(s.Manager, new GetSalesInvoiceQuery(id), s.Activity);

    /// <summary>What payment posting will do in Phase 7.</summary>
    private async Task MarkPaid(Scene s, Guid invoice)
    {
        await using var db = fixture.Create(s.Activity).Db;
        var row = await db.Set<SalesInvoice>().SingleAsync(i => i.Id == invoice);
        typeof(SalesInvoice).GetProperty(nameof(SalesInvoice.PaidAmount))!.SetValue(row, row.Total);
        await db.SaveChangesAsync();
    }

    private async Task<decimal> Balance(Scene s)
    {
        await using var db = fixture.Create(s.Activity).Db;
        return (await db.Set<Bmp.Domain.Inventory.StockBalance>().Where(b => b.ProductId == s.Product).ToListAsync()).Sum(b => b.Quantity.Value) - 900m;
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
