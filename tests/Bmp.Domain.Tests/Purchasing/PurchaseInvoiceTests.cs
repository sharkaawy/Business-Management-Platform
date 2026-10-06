using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Bmp.Domain.Purchasing;

namespace Bmp.Domain.Tests.Purchasing;

/// <summary>PUR-2, PUR-3, PUR-5, TAX-5, TAX-6, INV-8, INV-11: the purchase invoice aggregate and its arithmetic.</summary>
public sealed class PurchaseInvoiceTests
{
    private static readonly DateOnly Day = new(2026, 10, 6);
    private static readonly Guid Vat = Guid.NewGuid();
    private static readonly Guid Zero = Guid.NewGuid();
    private static readonly Guid Exempt = Guid.NewGuid();

    private static PurchaseInvoiceLineInput Product(decimal quantity, decimal cost, decimal discount = 0m, Guid? tax = null, decimal factor = 1m) =>
        new(Guid.NewGuid(), null, Guid.NewGuid(), factor, quantity, cost, discount, tax ?? Vat, null, null);

    private static PurchaseInvoice NewInvoice(params PurchaseInvoiceLineInput[] lines) =>
        PurchaseInvoice.Create(Guid.NewGuid(), Guid.NewGuid(), "SUP-001", Day, Day, Day.AddDays(30), null, null, null, lines.Length == 0 ? [Product(1m, 1m)] : lines).Value;

    private static PurchaseInvoicePostContext Context(bool inclusive = false) => new(
        42, "PINV-000042", "Acme Trading", "OM1234567", "Muscat",
        inclusive,
        new Dictionary<Guid, ResolvedTaxRate>
        {
            [Vat] = new(TaxType.Standard, 5m),
            [Zero] = new(TaxType.ZeroRated, 0m),
            [Exempt] = new(TaxType.Exempt, 0m),
        });

    [Fact]
    public void A_new_invoice_is_a_draft_without_a_number_or_totals()
    {
        var invoice = NewInvoice();

        invoice.Status.ShouldBe(PurchaseInvoiceStatus.Draft);
        (invoice.Number, invoice.DisplayNumber, invoice.Total).ShouldBe((null, null, Money.Zero));
        invoice.SupplierInvoiceNumber.ShouldBe("SUP-001");
    }

    [Fact]
    public void Header_and_lines_are_validated_together()
    {
        PurchaseInvoice.Create(Guid.NewGuid(), Guid.NewGuid(), " ", Day, Day, Day, null, null, null, [Product(1m, 1m)]).Error!.Type.ShouldBe(ErrorType.Validation);
        PurchaseInvoice.Create(Guid.NewGuid(), Guid.NewGuid(), "X", Day, Day, Day.AddDays(-1), null, null, null, [Product(1m, 1m)]).Error!.Type.ShouldBe(ErrorType.Validation); // due before invoice
        PurchaseInvoice.Create(Guid.NewGuid(), Guid.NewGuid(), "X", Day, Day, Day, null, null, null, []).Error!.Type.ShouldBe(ErrorType.Validation);
        PurchaseInvoice.Create(Guid.NewGuid(), Guid.NewGuid(), "X", Day, Day, Day, null, null, null, [Product(0m, 1m)]).Error!.Type.ShouldBe(ErrorType.Validation);
        PurchaseInvoice.Create(Guid.NewGuid(), Guid.NewGuid(), "X", Day, Day, Day, null, null, null, [Product(1m, -1m)]).Error!.Type.ShouldBe(ErrorType.Validation);
        PurchaseInvoice.Create(Guid.NewGuid(), Guid.NewGuid(), "X", Day, Day, Day, null, null, null, [Product(2m, 5m, discount: 10.001m)]).Error!.Code.ShouldBe("INV-8");
        PurchaseInvoice.Create(Guid.NewGuid(), Guid.NewGuid(), "X", Day, Day, Day, null, null, null,
            [new(null, null, null, 1m, 1m, 1m, 0m, Vat, null, null)]).Error!.Type.ShouldBe(ErrorType.Validation); // a line with no product needs a description
        PurchaseInvoice.Create(Guid.NewGuid(), Guid.NewGuid(), "X", Day, Day, Day, null, null, null,
            [new(Guid.NewGuid(), null, null, 1m, 1m, 1m, 0m, Vat, null, null)]).Error!.Type.ShouldBe(ErrorType.Validation); // a product line needs a unit
    }

    [Fact]
    public void Posting_works_out_each_lines_tax_snapshots_it_and_sums_the_totals()
    {
        // 12 at 3.450 less 4.140 = 37.260, tax 1.863 | 4 at 2.5 = 10.000 zero-rated | one freight line 5.000 exempt
        var invoice = NewInvoice(
            Product(12m, 3.45m, discount: 4.14m),
            Product(4m, 2.5m, tax: Zero),
            new(null, "Freight", null, 1m, 1m, 5m, 0m, Exempt, null, null));

        invoice.Post(Context(), Guid.NewGuid(), DateTime.UtcNow).IsSuccess.ShouldBeTrue();

        invoice.Status.ShouldBe(PurchaseInvoiceStatus.Posted);
        (invoice.Number, invoice.DisplayNumber, invoice.SupplierName, invoice.SupplierTaxNumber).ShouldBe((42L, "PINV-000042", "Acme Trading", "OM1234567"));
        (invoice.Subtotal, invoice.DiscountTotal).ShouldBe((Money.Of(56.4m), Money.Of(4.14m)));
        (invoice.TaxableTotal, invoice.ZeroRatedTotal, invoice.ExemptTotal).ShouldBe((Money.Of(37.26m), Money.Of(10m), Money.Of(5m)));
        (invoice.TaxTotal, invoice.Total).ShouldBe((Money.Of(1.863m), Money.Of(54.123m)));

        var first = invoice.Items.First();
        (first.TaxType, first.TaxRate, first.NetAmount, first.TaxAmount, first.LineTotal).ShouldBe((TaxType.Standard, 5m, Money.Of(37.26m), Money.Of(1.863m), Money.Of(39.123m)));
        invoice.Items.Last().TaxType.ShouldBe(TaxType.Exempt);
    }

    [Fact]
    public void Tax_inclusive_prices_take_the_tax_out_of_the_line()
    {
        var invoice = NewInvoice(Product(1m, 105m));

        invoice.Post(Context(inclusive: true), Guid.NewGuid(), DateTime.UtcNow).IsSuccess.ShouldBeTrue();

        (invoice.TaxableTotal, invoice.TaxTotal, invoice.Total, invoice.PricesIncludeTax).ShouldBe((Money.Of(100m), Money.Of(5m), Money.Of(105m), true));
    }

    [Fact]
    public void A_stocked_line_gets_the_cost_of_one_base_unit_net_of_discount_and_tax()
    {
        // 2 boxes of 12 at 30.000 a box, 6.000 off: net 54.000 over 24 pieces = 2.250 a piece
        var invoice = NewInvoice(Product(2m, 30m, discount: 6m, factor: 12m));

        invoice.Post(Context(), Guid.NewGuid(), DateTime.UtcNow);

        var item = invoice.Items.Single();
        (item.BaseQuantity.Value, item.NetAmount, item.StockUnitCost).ShouldBe((24m, Money.Of(54m), Cost.Of(2.25m)));
    }

    [Fact]
    public void Every_line_needs_a_tax_the_rate_set_knows()
    {
        var invoice = NewInvoice(new PurchaseInvoiceLineInput(Guid.NewGuid(), null, Guid.NewGuid(), 1m, 1m, 1m, 0m, null, null, null));

        invoice.Post(Context(), Guid.NewGuid(), DateTime.UtcNow).Error!.Code.ShouldBe("TAX-1");
        invoice.Status.ShouldBe(PurchaseInvoiceStatus.Draft);
    }

    [Fact]
    public void A_posted_invoice_cannot_be_edited_posted_again_or_deleted()
    {
        var invoice = NewInvoice();
        invoice.Post(Context(), Guid.NewGuid(), DateTime.UtcNow);

        invoice.Revise("OTHER", Day, Day, Day, null, null, null, [Product(1m, 1m)]).Error!.Code.ShouldBe("PUR-2");
        invoice.Post(Context(), Guid.NewGuid(), DateTime.UtcNow).Error!.Code.ShouldBe("PUR-2");
        invoice.CanDelete().Error!.Code.ShouldBe("PUR-2");
        invoice.SupplierInvoiceNumber.ShouldBe("SUP-001");
    }

    [Fact]
    public void A_draft_can_be_revised_and_deleted()
    {
        var invoice = NewInvoice();

        invoice.Revise(" SUP-002 ", Day, Day, Day.AddDays(10), null, null, "note", [Product(3m, 2m)]).IsSuccess.ShouldBeTrue();

        (invoice.SupplierInvoiceNumber, invoice.Notes, invoice.Items.Count).ShouldBe(("SUP-002", "note", 1));
        invoice.CanDelete().IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void The_balance_is_the_total_less_what_was_paid_and_credited()
    {
        var invoice = NewInvoice(Product(1m, 100m));
        invoice.Post(Context(), Guid.NewGuid(), DateTime.UtcNow);

        invoice.Balance.ShouldBe(Money.Of(105m)); // nothing paid yet
    }
}
