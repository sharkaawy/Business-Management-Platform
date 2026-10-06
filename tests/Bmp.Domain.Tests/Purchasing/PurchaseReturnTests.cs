using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Bmp.Domain.Purchasing;

namespace Bmp.Domain.Tests.Purchasing;

/// <summary>PUR-4, TAX-9, RET-2: returning goods against a posted purchase invoice.</summary>
public sealed class PurchaseReturnTests
{
    private static readonly DateOnly Day = new(2026, 10, 6);
    private static readonly Guid Vat = Guid.NewGuid();

    /// <summary>A posted invoice of 10 pieces at 3.333 (net 33.330, VAT 1.667, total 34.997), with ids as EF would have assigned them.</summary>
    private static PurchaseInvoice PostedInvoice(decimal quantity = 10m, decimal cost = 3.333m)
    {
        var invoice = PurchaseInvoice.Create(
            Guid.NewGuid(), Guid.NewGuid(), "SUP-1", Day, Day, Day.AddDays(30), null, null, null,
            [new(Guid.NewGuid(), null, Guid.NewGuid(), 1m, quantity, cost, 0m, Vat, null, null)]).Value;
        var idProperty = typeof(Entity).GetProperty(nameof(Entity.Id))!;
        idProperty.SetValue(invoice, Guid.NewGuid());
        foreach (var item in invoice.Items)
        {
            idProperty.SetValue(item, Guid.NewGuid());
        }

        invoice.Post(
            new PurchaseInvoicePostContext(1, "PINV-000001", "Acme", null, null, false, new Dictionary<Guid, ResolvedTaxRate> { [Vat] = new(TaxType.Standard, 5m) }),
            Guid.NewGuid(), DateTime.UtcNow).IsSuccess.ShouldBeTrue();
        return invoice;
    }

    private static Quantity Q(decimal v) => Quantity.Of(v);

    [Fact]
    public void A_partial_return_takes_its_share_of_the_original_lines_net_and_tax()
    {
        var item = PostedInvoice().Items.Single();

        var (net, tax) = item.ProportionOf(Q(4m), Money.Zero, Money.Zero);

        (net, tax).ShouldBe((Money.Of(13.332m), Money.Of(0.667m))); // 33.330 x 4/10 and 1.667 x 4/10 (0.6668)
    }

    [Fact]
    public void The_final_unit_takes_whatever_is_left_so_no_fils_is_lost_or_given_back_twice()
    {
        var invoice = PostedInvoice();
        var item = invoice.Items.Single();
        var thirds = new[] { 3m, 3m, 4m };
        Money net = Money.Zero, tax = Money.Zero;

        foreach (var q in thirds)
        {
            var (n, t) = item.ProportionOf(Q(q), net, tax);
            invoice.RegisterReturn([(item.Id, Q(q))], n + t).IsSuccess.ShouldBeTrue();
            net += n;
            tax += t;
        }

        (net, tax).ShouldBe((item.NetAmount, item.TaxAmount)); // all three returns add up to the original line, exactly
        item.Returnable.ShouldBe(Quantity.Zero);
    }

    [Fact]
    public void A_line_cannot_go_back_more_than_was_bought_less_what_already_went()
    {
        var invoice = PostedInvoice();
        var item = invoice.Items.Single();

        invoice.RegisterReturn([(item.Id, Q(7m))], Money.Of(1m)).IsSuccess.ShouldBeTrue();

        invoice.RegisterReturn([(item.Id, Q(3.001m))], Money.Of(1m)).Error!.Code.ShouldBe("PUR-4");
        invoice.RegisterReturn([(item.Id, Q(3m))], Money.Of(1m)).IsSuccess.ShouldBeTrue();
        invoice.RegisterReturn([(item.Id, Q(0.001m))], Money.Of(1m)).Error!.Code.ShouldBe("PUR-4");
        invoice.RegisterReturn([(item.Id, Quantity.Zero)], Money.Of(1m)).Error!.Type.ShouldBe(ErrorType.Validation);
        invoice.RegisterReturn([(Guid.NewGuid(), Q(1m))], Money.Of(1m)).Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    [Fact]
    public void A_return_first_reduces_what_is_owed_and_reports_the_rest_as_unapplied_credit()
    {
        var invoice = PostedInvoice(); // owes 34.997

        var unapplied = invoice.RegisterReturn([(invoice.Items.Single().Id, Q(10m))], Money.Of(34.997m));

        unapplied.Value.ShouldBe(Money.Zero);
        (invoice.CreditedAmount, invoice.Balance, invoice.ReturnedTotal, invoice.ReturnCount).ShouldBe((Money.Of(34.997m), Money.Zero, Money.Of(34.997m), 1));
    }

    [Fact]
    public void A_return_on_an_invoice_with_less_owing_leaves_the_remainder_as_credit()
    {
        var invoice = PostedInvoice();
        // 30 of the 34.997 is settled elsewhere (payments arrive in a later phase; here the credit stands in for them)
        invoice.RegisterReturn([(invoice.Items.Single().Id, Q(1m))], Money.Of(30m)).IsSuccess.ShouldBeTrue();

        var unapplied = invoice.RegisterReturn([(invoice.Items.Single().Id, Q(1m))], Money.Of(10m));

        unapplied.Value.ShouldBe(Money.Of(5.003m)); // only 4.997 was still owed
        invoice.Balance.ShouldBe(Money.Zero);
    }

    [Fact]
    public void Only_a_posted_invoice_can_be_returned_against()
    {
        var draft = PurchaseInvoice.Create(Guid.NewGuid(), Guid.NewGuid(), "X", Day, Day, Day, null, null, null, [new(Guid.NewGuid(), null, Guid.NewGuid(), 1m, 1m, 1m, 0m, Vat, null, null)]).Value;

        draft.RegisterReturn([(Guid.NewGuid(), Q(1m))], Money.Of(1m)).Error!.Code.ShouldBe("PUR-4");
    }

    private static PurchaseReturnLineInput Line(Guid item, decimal quantity) => new(item, Guid.NewGuid(), "Pen", 1m, quantity, null);

    [Fact]
    public void A_return_needs_lines_without_repeats_and_with_positive_quantities()
    {
        var item = Guid.NewGuid();

        PurchaseReturn.Create("PR-1", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, Day, null, []).Error!.Type.ShouldBe(ErrorType.Validation);
        PurchaseReturn.Create("PR-1", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, Day, null, [Line(item, 1m), Line(item, 2m)]).Error!.Type.ShouldBe(ErrorType.Validation);
        PurchaseReturn.Create("PR-1", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, Day, null, [Line(item, 0m)]).Error!.Type.ShouldBe(ErrorType.Validation);
        PurchaseReturn.Create("PR-1", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, Day, null, [Line(item, 1.0005m)]).Error!.Type.ShouldBe(ErrorType.Validation);
    }

    [Fact]
    public void Posting_freezes_the_amounts_and_a_posted_return_is_final()
    {
        var item = Guid.NewGuid();
        var created = PurchaseReturn.Create("PR-1", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null, Day, "damaged", [Line(item, 4m)]).Value;

        created.Post([new PurchaseReturnLineAmounts(item, TaxType.Standard, 5m, Money.Of(13.332m), Money.Of(0.667m))], Money.Of(13.999m), Money.Zero, Guid.NewGuid(), DateTime.UtcNow)
            .IsSuccess.ShouldBeTrue();

        (created.Status, created.Subtotal, created.TaxTotal, created.Total).ShouldBe((PurchaseReturnStatus.Posted, Money.Of(13.332m), Money.Of(0.667m), Money.Of(13.999m)));
        created.Items.Single().TaxType.ShouldBe(TaxType.Standard);
        created.Revise(null, Day, null, [Line(item, 1m)]).Error!.Code.ShouldBe("PUR-2");
        created.CanDelete().Error!.Code.ShouldBe("PUR-2");
    }
}
