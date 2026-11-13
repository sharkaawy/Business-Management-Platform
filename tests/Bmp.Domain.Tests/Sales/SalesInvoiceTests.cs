using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Bmp.Domain.Purchasing;
using Bmp.Domain.Sales;

namespace Bmp.Domain.Tests.Sales;

/// <summary>INV-1..8, INV-11, TAX-5..7: the sales invoice aggregate and its arithmetic.</summary>
public sealed class SalesInvoiceTests
{
    private static readonly DateOnly Day = new(2026, 10, 7);
    private static readonly Guid Vat = Guid.NewGuid();
    private static readonly Guid Zero = Guid.NewGuid();
    private static readonly Guid Exempt = Guid.NewGuid();
    private static readonly Guid User = Guid.NewGuid();
    private static readonly DateTime Now = new(2026, 10, 7, 8, 0, 0, DateTimeKind.Utc);

    private static SalesInvoiceLineInput Product(decimal quantity, decimal price, decimal discount = 0m, Guid? tax = null, decimal factor = 1m) =>
        new(Guid.NewGuid(), null, Guid.NewGuid(), factor, quantity, price, discount, tax ?? Vat, null);

    private static SalesInvoice NewInvoice(params SalesInvoiceLineInput[] lines) =>
        SalesInvoice.Create(Guid.NewGuid(), Guid.NewGuid(), Day, Day.AddDays(30), null, null, lines.Length == 0 ? [Product(1m, 1m)] : lines).Value;

    private static readonly Guid ExportReason = Guid.NewGuid();

    private static SalesInvoiceIssueContext Context(bool inclusive = false) => new(
        42, "INV-000042", "Zed Trading", "OM7654321", "Muscat", inclusive,
        new Dictionary<Guid, ResolvedTaxRate>
        {
            [Vat] = new(TaxType.Standard, 5m),
            [Zero] = new(TaxType.ZeroRated, 0m),
            [Exempt] = new(TaxType.Exempt, 0m),
        },
        new Dictionary<Guid, ExemptionWording> { [ExportReason] = new("Export of goods", "تصدير بضائع") });

    private static SalesInvoiceLineInput Exempted(Guid? reason) =>
        new(Guid.NewGuid(), null, Guid.NewGuid(), 1m, 2m, 4m, 0m, Exempt, null, reason);

    [Fact]
    public void A_new_invoice_is_a_draft_without_a_number_or_totals()
    {
        var invoice = NewInvoice();

        invoice.Status.ShouldBe(SalesInvoiceStatus.Draft);
        (invoice.Number, invoice.DisplayNumber, invoice.Total).ShouldBe((null, null, Money.Zero));
    }

    [Fact]
    public void Issuing_works_tax_out_per_line_and_snapshots_the_customer()
    {
        var invoice = NewInvoice(Product(3m, 10m, discount: 2m), Product(1m, 7.5m, tax: Zero), Exempted(ExportReason));

        invoice.Issue(Context(), User, Now).IsSuccess.ShouldBeTrue();

        (invoice.Status, invoice.Number, invoice.DisplayNumber, invoice.CustomerName, invoice.CustomerTaxNumber).ShouldBe((SalesInvoiceStatus.Issued, 42L, "INV-000042", "Zed Trading", "OM7654321"));
        (invoice.Subtotal, invoice.DiscountTotal, invoice.TaxableTotal, invoice.ZeroRatedTotal, invoice.ExemptTotal, invoice.TaxTotal, invoice.Total)
            .ShouldBe((Money.Of(45.5m), Money.Of(2m), Money.Of(28m), Money.Of(7.5m), Money.Of(8m), Money.Of(1.4m), Money.Of(44.9m)));
        invoice.Items.First().TaxRate.ShouldBe(5m);
        invoice.Balance.ShouldBe(invoice.Total);
    }

    [Fact]
    public void TAX_3_an_exempt_line_without_a_reason_is_refused_and_the_draft_stays_a_draft()
    {
        var invoice = NewInvoice(Product(1m, 10m), Exempted(null));

        var issued = invoice.Issue(Context(), User, Now);

        issued.Error!.Code.ShouldBe("TAX-3");
        issued.Error.Type.ShouldBe(ErrorType.Validation);
        issued.Error.Details!.Keys.ShouldContain("Lines[2].ExemptionReason");
        invoice.Status.ShouldBe(SalesInvoiceStatus.Draft);
    }

    [Fact]
    public void TAX_3_a_reason_the_context_does_not_know_is_refused()
    {
        var invoice = NewInvoice(Exempted(Guid.NewGuid()));

        invoice.Issue(Context(), User, Now).Error!.Code.ShouldBe("TAX-3");
    }

    [Fact]
    public void TAX_3_an_exempt_line_keeps_the_wording_of_its_reason_and_other_lines_keep_none()
    {
        // A reason typed on a standard-rated line means nothing: it is dropped, not stored.
        var invoice = NewInvoice(
            new SalesInvoiceLineInput(Guid.NewGuid(), null, Guid.NewGuid(), 1m, 1m, 10m, 0m, Vat, null, ExportReason),
            Exempted(ExportReason));

        invoice.Issue(Context(), User, Now).IsSuccess.ShouldBeTrue();

        var items = invoice.Items.OrderBy(i => i.LineNo).ToList();
        (items[0].TaxExemptionReasonId, items[0].TaxExemptionReasonText, items[0].TaxExemptionReasonTextAr).ShouldBe((null, null, null));
        (items[1].TaxExemptionReasonId, items[1].TaxExemptionReasonText, items[1].TaxExemptionReasonTextAr).ShouldBe((ExportReason, "Export of goods", "تصدير بضائع"));
    }

    [Fact]
    public void Tax_inclusive_prices_extract_the_tax_from_the_entered_price()
    {
        var invoice = NewInvoice(Product(1m, 105m));

        invoice.Issue(Context(inclusive: true), User, Now).IsSuccess.ShouldBeTrue();

        (invoice.PricesIncludeTax, invoice.TaxableTotal, invoice.TaxTotal, invoice.Total).ShouldBe((true, Money.Of(100m), Money.Of(5m), Money.Of(105m)));
    }

    [Fact]
    public void A_line_whose_tax_was_not_resolved_is_refused()
    {
        var invoice = NewInvoice(Product(1m, 10m), Product(1m, 10m, tax: Guid.NewGuid()));

        invoice.Issue(Context(), User, Now).Error!.Code.ShouldBe("TAX-1");
    }

    [Fact]
    public void An_issued_invoice_cannot_be_revised_issued_again_or_deleted()
    {
        var invoice = NewInvoice();
        invoice.Issue(Context(), User, Now);

        invoice.Revise(Day, Day, null, null, [Product(1m, 1m)]).Error!.Code.ShouldBe("INV-4");
        invoice.Issue(Context(), User, Now).Error!.Code.ShouldBe("INV-4");
        invoice.CanDelete().Error!.Code.ShouldBe("INV-4");
        invoice.UpdateNotes("note").IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public void Lines_are_validated_when_entered()
    {
        SalesInvoice.Create(Guid.NewGuid(), Guid.NewGuid(), Day, Day, null, null, []).Error!.Type.ShouldBe(ErrorType.Validation);
        SalesInvoice.Create(Guid.NewGuid(), Guid.NewGuid(), Day, Day.AddDays(-1), null, null, [Product(1m, 1m)]).Error!.Type.ShouldBe(ErrorType.Validation); // INV-11
        SalesInvoice.Create(Guid.NewGuid(), Guid.NewGuid(), Day, Day, null, null, [Product(0m, 1m)]).Error!.Type.ShouldBe(ErrorType.Validation);
        SalesInvoice.Create(Guid.NewGuid(), Guid.NewGuid(), Day, Day, null, null, [Product(1m, -1m)]).Error!.Type.ShouldBe(ErrorType.Validation);
        SalesInvoice.Create(Guid.NewGuid(), Guid.NewGuid(), Day, Day, null, null, [Product(1m, 5m, discount: 6m)]).Error!.Code.ShouldBe("INV-8");
        SalesInvoice.Create(Guid.NewGuid(), Guid.NewGuid(), Day, Day, null, null, [new SalesInvoiceLineInput(null, " ", null, 1m, 1m, 1m, 0m, Vat, null)]).Error!.Type.ShouldBe(ErrorType.Validation);
    }

    [Fact]
    public void Cancel_needs_an_issued_invoice_and_a_reason()
    {
        NewInvoice().Cancel("x", User, Now).Error!.Code.ShouldBe("INV-6");

        var invoice = NewInvoice();
        invoice.Issue(Context(), User, Now);
        invoice.Cancel(" ", User, Now).Error!.Type.ShouldBe(ErrorType.Validation);
        invoice.Cancel("Wrong customer", User, Now).IsSuccess.ShouldBeTrue();

        (invoice.Status, invoice.CancelReason, invoice.DisplayNumber).ShouldBe((SalesInvoiceStatus.Cancelled, "Wrong customer", "INV-000042"));
        invoice.Cancel("Again", User, Now).Error!.Code.ShouldBe("INV-6");
        invoice.UpdateNotes("late").Error!.Code.ShouldBe("INV-4");
    }

    [Fact]
    public void A_proportional_return_takes_the_original_net_and_tax_and_a_whole_line_takes_all_of_it()
    {
        var invoice = NewInvoice(Product(3m, 10.01m));
        invoice.Issue(Context(), User, Now);
        var item = invoice.Items.Single();

        var (net, tax) = item.ProportionOf(Quantity.Of(1m), Money.Zero, Money.Zero);
        (net, tax).ShouldBe((item.NetAmount.Multiply(1m / 3m), item.TaxAmount.Multiply(1m / 3m)));

        item.ProportionOf(Quantity.Of(3m), Money.Zero, Money.Zero).ShouldBe((item.NetAmount, item.TaxAmount));
        item.Returnable.ShouldBe(Quantity.Of(3m));
    }
}
