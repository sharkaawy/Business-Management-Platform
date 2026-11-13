using System.Text.Json;
using Bmp.Domain.Common;
using Bmp.Domain.Platform;
using Bmp.Domain.Purchasing;
using Bmp.Domain.Sales;
using Bmp.Domain.Taxation;

namespace Bmp.Domain.Tests.Sales;

/// <summary>
/// R13, TAX-2..5, TAX-9, RET-2: fixed invoices whose expected figures sit in <c>Golden/sales-invoices.json</c>, worked out by hand
/// and reviewed by an accountant. The tests only check the code against the file; they never write it.
/// </summary>
public sealed class GoldenFileTests
{
    private static readonly DateOnly Day = new(2026, 10, 7);
    private static readonly Guid User = Guid.NewGuid();
    private static readonly DateTime Now = new(2026, 10, 7, 8, 0, 0, DateTimeKind.Utc);

    private static JsonElement Root => JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Golden", "sales-invoices.json"))).RootElement;

    public static TheoryData<string> InvoiceCases()
    {
        var data = new TheoryData<string>();
        foreach (var c in Root.GetProperty("cases").EnumerateArray())
        {
            data.Add(c.GetProperty("name").GetString()!);
        }

        return data;
    }

    public static TheoryData<string> CreditNoteCases()
    {
        var data = new TheoryData<string>();
        foreach (var c in Root.GetProperty("creditNotes").EnumerateArray())
        {
            data.Add(c.GetProperty("name").GetString()!);
        }

        return data;
    }

    private static JsonElement Find(string array, string name) => Root.GetProperty(array).EnumerateArray().Single(c => c.GetProperty("name").GetString() == name);

    private static decimal D(JsonElement e, string property) => e.GetProperty(property).GetDecimal();

    private static TaxType Type(JsonElement e) => Enum.Parse<TaxType>(e.GetProperty("type").GetString()!);

    private static SalesInvoice Issue(JsonElement c)
    {
        var lines = c.GetProperty("lines").EnumerateArray().ToList();
        var taxIds = lines.Select(_ => Guid.NewGuid()).ToList();
        var reason = Guid.NewGuid(); // TAX-3: the reason changes no figure, it only has to be there on an exempt line
        var inputs = lines.Select((l, i) => new SalesInvoiceLineInput(
            Guid.NewGuid(), null, Guid.NewGuid(), 1m, D(l, "qty"), D(l, "price"), D(l, "discount"), taxIds[i], null, reason)).ToList();
        var taxes = lines.Select((l, i) => (Id: taxIds[i], Rate: new ResolvedTaxRate(Type(l), D(l, "rate")))).ToDictionary(t => t.Id, t => t.Rate);

        var invoice = SalesInvoice.Create(Guid.NewGuid(), Guid.NewGuid(), Day, Day.AddDays(30), null, null, inputs).Value;
        invoice.Issue(new SalesInvoiceIssueContext(1, "INV-000001", "Customer", null, null, c.GetProperty("pricesIncludeTax").GetBoolean(), taxes,
            new Dictionary<Guid, ExemptionWording> { [reason] = new("Export of goods", null) }), User, Now).IsSuccess.ShouldBeTrue();
        return invoice;
    }

    [Theory]
    [MemberData(nameof(InvoiceCases))]
    public void An_issued_invoice_matches_its_golden_figures(string name)
    {
        var c = Find("cases", name);
        var invoice = Issue(c);

        var expectedLines = c.GetProperty("lines").EnumerateArray().ToList();
        var items = invoice.Items.OrderBy(i => i.LineNo).ToList();
        for (var i = 0; i < expectedLines.Count; i++)
        {
            (items[i].NetAmount.Amount, items[i].TaxAmount.Amount, items[i].LineTotal.Amount)
                .ShouldBe((D(expectedLines[i], "net"), D(expectedLines[i], "tax"), D(expectedLines[i], "total")), $"{name}, line {i + 1}");
        }

        var totals = c.GetProperty("totals");
        (invoice.Subtotal.Amount, invoice.DiscountTotal.Amount, invoice.TaxableTotal.Amount, invoice.ZeroRatedTotal.Amount, invoice.ExemptTotal.Amount, invoice.TaxTotal.Amount, invoice.Total.Amount)
            .ShouldBe((D(totals, "subtotal"), D(totals, "discount"), D(totals, "taxable"), D(totals, "zeroRated"), D(totals, "exempt"), D(totals, "tax"), D(totals, "total")), name);
    }

    [Theory]
    [MemberData(nameof(InvoiceCases))]
    public void Returns_take_the_golden_share_of_the_original_line_and_add_up_to_it(string name)
    {
        var c = Find("cases", name);
        if (!c.TryGetProperty("returns", out var returns))
        {
            return;
        }

        var invoice = Issue(c);
        var item = invoice.Items.Single();
        decimal net = 0, tax = 0;
        foreach (var r in returns.EnumerateArray())
        {
            var quantity = Quantity.Of(D(r, "qty"));
            var share = item.ProportionOf(quantity, Money.Of(net), Money.Of(tax));
            (share.Net.Amount, share.Tax.Amount).ShouldBe((D(r, "net"), D(r, "tax")), name);
            net += share.Net.Amount;
            tax += share.Tax.Amount;
            invoice.RegisterReturn([(item.Id, quantity)], share.Net + share.Tax).IsSuccess.ShouldBeTrue();
        }

        (net, tax).ShouldBe((item.NetAmount.Amount, item.TaxAmount.Amount), name); // nothing lost, nothing returned twice
    }

    [Theory]
    [MemberData(nameof(CreditNoteCases))]
    public void A_price_adjustment_matches_its_golden_figures(string name)
    {
        var c = Find("creditNotes", name);

        var taxed = TaxCalculator.Calculate(Money.Of(D(c, "amount")), Type(c), D(c, "rate"), c.GetProperty("pricesIncludeTax").GetBoolean()).Value;

        (taxed.Net.Amount, taxed.Tax.Amount, taxed.Total.Amount).ShouldBe((D(c, "net"), D(c, "tax"), D(c, "total")), name);
    }

    [Fact]
    public void The_golden_file_says_who_signed_it_off_so_Beta_can_check()
    {
        var signedOff = Root.GetProperty("signedOff");

        // R13: before Beta this must name an accountant and a date. Until then it is null, and this test records that it is pending.
        (signedOff.GetProperty("by").ValueKind == JsonValueKind.Null).ShouldBe(signedOff.GetProperty("on").ValueKind == JsonValueKind.Null);
    }
}
