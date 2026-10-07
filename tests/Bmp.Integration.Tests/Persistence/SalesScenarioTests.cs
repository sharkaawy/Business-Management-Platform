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
using Bmp.Domain.Sales;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>
/// Exit gate G4: a randomized run of issue, return, price adjustment, credit application and cancel. After every step the books
/// must agree: stock with the ledger, each invoice's balance with its credits, customer credit with its entries, tax and money
/// returned never above what was invoiced, and credit note numbers without a gap. A refused step must be refused for a
/// business reason, never by accident. The seeds are fixed so a failure can be replayed.
/// </summary>
[Trait("Gate", "G4")]
public sealed class SalesScenarioTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private static readonly DateOnly Today = new(2026, 10, 7);

    private static readonly HashSet<string> BusinessRefusals = ["RET-2", "RET-4", "RET-5", "RET-1", "INV-6", "INV-4", "STK-10", "MST-2"];

    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Theory]
    [InlineData(11)]
    [InlineData(2026)]
    [InlineData(70707)]
    [InlineData(424242)]
    public async Task Random_sales_keep_stock_tax_and_balances_consistent(int seed)
    {
        var random = new Random(seed);
        var s = await Setup();
        var invoices = new List<Guid>();
        var returns = new List<Guid>();

        for (var step = 1; step <= 60; step++)
        {
            var result = await RandomStep(s, random, invoices, returns);
            if (result is { IsFailure: true })
            {
                BusinessRefusals.ShouldContain(result.Error!.Code, $"seed {seed}, step {step}: {result.Error.Code}");
            }

            if (step % 10 == 0)
            {
                await AssertConsistent(s, $"seed {seed}, step {step}");
            }
        }

        await AssertConsistent(s, $"seed {seed}, end");

        // The run must have exercised the paths, not just refused everything.
        await using var db = fixture.Create(s.Activity).Db;
        (await db.Set<SalesReturn>().CountAsync(r => r.Status == SalesReturnStatus.Posted)).ShouldBeGreaterThan(0);
        (await db.Set<CreditNote>().CountAsync(n => n.Kind == CreditNoteKind.PriceAdjustment)).ShouldBeGreaterThan(0);
    }

    private async Task<Result?> RandomStep(Scene s, Random random, List<Guid> invoices, List<Guid> returns)
    {
        var pick = random.Next(100);
        if (invoices.Count < 3 || pick < 25)
        {
            var product = random.Next(2) == 0 ? s.Plain : s.Odd;
            var quantity = random.Next(1, 6);
            var created = await _host.Run<CreateSalesInvoiceCommand, Result<Guid>>(
                s.Manager, new CreateSalesInvoiceCommand(s.Branch, s.Customer, Today, null, s.Warehouse, null,
                    [new SalesInvoiceLine(product, null, s.Pcs, quantity, null, random.Next(3) == 0 ? 1m : 0m, s.Vat, null)]), s.Activity);
            created.IsSuccess.ShouldBeTrue();
            var issued = await _host.Run<IssueSalesInvoiceCommand, Result>(s.Manager, new IssueSalesInvoiceCommand(created.Value), s.Activity);
            if (issued.IsSuccess)
            {
                invoices.Add(created.Value);
            }

            return issued;
        }

        var invoice = invoices[random.Next(invoices.Count)];
        var view = (await _host.Run<GetSalesInvoiceQuery, Result<SalesInvoiceView>>(s.Manager, new GetSalesInvoiceQuery(invoice), s.Activity)).Value;
        var line = view.Lines[0];

        if (pick < 60)
        {
            var quantity = (decimal)random.Next(1, (int)line.Quantity + 2);
            var draft = await _host.Run<CreateSalesReturnCommand, Result<Guid>>(
                s.Manager, new CreateSalesReturnCommand(invoice, s.Warehouse, Today, null, [new SalesReturnLine(line.Id, quantity, random.Next(4) != 0, null)]), s.Activity);
            if (draft.IsFailure)
            {
                return draft;
            }

            returns.Add(draft.Value);
            return await _host.Run<PostSalesReturnCommand, Result>(s.Manager, new PostSalesReturnCommand(draft.Value), s.Activity);
        }

        if (pick < 75)
        {
            var amount = random.Next(1, 40) / 4m;
            return await _host.Run<IssuePriceAdjustmentCommand, Result<Guid>>(s.Manager, new IssuePriceAdjustmentCommand(invoice, line.Id, amount, "Scenario", Today), s.Activity) is { IsFailure: true } failed
                ? failed.Error!
                : Result.Success();
        }

        if (pick < 90)
        {
            var credit = (await _host.Run<GetCustomerCreditQuery, Result<CustomerCreditView>>(s.Manager, new GetCustomerCreditQuery(s.Customer), s.Activity)).Value.Balance;
            var amount = Math.Min(credit, view.Balance) * (random.Next(1, 5) / 4m);
            return await _host.Run<ApplyCustomerCreditCommand, Result>(s.Manager, new ApplyCustomerCreditCommand(invoice, Money.Of(amount).Amount), s.Activity);
        }

        return await _host.Run<CancelSalesInvoiceCommand, Result>(s.Manager, new CancelSalesInvoiceCommand(invoice, "Scenario"), s.Activity);
    }

    private async Task AssertConsistent(Scene s, string at)
    {
        await using var db = fixture.Create(s.Activity).Db;
        var invoices = await db.Set<SalesInvoice>().Include(i => i.Items).ToListAsync();
        var returns = await db.Set<SalesReturn>().Include(r => r.Items).Where(r => r.Status == SalesReturnStatus.Posted).ToListAsync();
        var notes = await db.Set<CreditNote>().ToListAsync();
        var entries = await db.Set<CustomerCreditEntry>().ToListAsync();

        // Stock: 1000 received, less what open invoices sold, plus what restocked returns brought back. A cancelled invoice sold nothing.
        var live = invoices.Where(i => i.Status == SalesInvoiceStatus.Issued).ToList();
        var restocked = returns.SelectMany(r => r.Items).Where(i => i.Restock).Sum(i => i.BaseQuantity.Value);
        var onHand = (await db.Set<StockBalance>().ToListAsync()).Sum(b => b.Quantity.Value);
        onHand.ShouldBe(2000m - live.SelectMany(i => i.Items).Sum(i => i.BaseQuantity.Value) + restocked, at);
        (await Drift(s)).ShouldBeEmpty(at);

        foreach (var invoice in invoices.Where(i => i.Status != SalesInvoiceStatus.Draft))
        {
            var mine = returns.Where(r => r.SalesInvoiceId == invoice.Id).ToList();
            var myNotes = notes.Where(n => n.SalesInvoiceId == invoice.Id).ToList();
            var applied = entries.Where(e => e.SalesInvoiceId == invoice.Id && e.Type == CustomerCreditEntryType.Applied).Sum(e => e.Amount.Amount);

            invoice.Balance.ShouldBe(invoice.Total - invoice.PaidAmount - invoice.CreditedAmount, at);
            invoice.CreditedAmount.Amount.ShouldBe(myNotes.Sum(n => n.CreditApplied.Amount) + applied, $"{at}: credits of {invoice.DisplayNumber}");
            invoice.Balance.Amount.ShouldBeGreaterThanOrEqualTo(0m, at);
            invoice.ReturnedTotal.Amount.ShouldBe(mine.Sum(r => r.Total.Amount), at);
            (invoice.ReturnedTotal + invoice.AdjustedTotal).Amount.ShouldBeLessThanOrEqualTo(invoice.Total.Amount, at);
            mine.Sum(r => r.TaxTotal.Amount).ShouldBeLessThanOrEqualTo(invoice.TaxTotal.Amount, at);
            foreach (var item in invoice.Items)
            {
                var back = mine.SelectMany(r => r.Items).Where(i => i.SalesInvoiceItemId == item.Id).ToList();
                item.ReturnedQuantity.Value.ShouldBe(back.Sum(i => i.BaseQuantity.Value), at);
                back.Sum(i => i.NetAmount.Amount).ShouldBeLessThanOrEqualTo(item.NetAmount.Amount, at);
                if (item.Returnable.Value == 0m && back.Count > 0)
                {
                    (back.Sum(i => i.NetAmount.Amount), back.Sum(i => i.TaxAmount.Amount)).ShouldBe((item.NetAmount.Amount, item.TaxAmount.Amount), $"{at}: the last unit settles the line");
                }
            }
        }

        // Customer credit: what notes could not absorb, less what was applied.
        var credit = notes.Sum(n => n.CreditUnapplied.Amount) - entries.Where(e => e.Type == CustomerCreditEntryType.Applied).Sum(e => e.Amount.Amount);
        entries.Sum(e => e.Signed.Amount).ShouldBe(credit, at);
        credit.ShouldBeGreaterThanOrEqualTo(0m, at);

        notes.Select(n => n.Number).Order().ShouldBe(Enumerable.Range(1, notes.Count).Select(n => (long)n), $"{at}: credit note numbers");
        invoices.Where(i => i.Number != null).Select(i => i.Number!.Value).Order()
            .ShouldBe(Enumerable.Range(1, invoices.Count(i => i.Number != null)).Select(n => (long)n), $"{at}: invoice numbers");
    }

    // ---------------------------------------------------------------------------------------------------------------

    private sealed record Scene(Guid Activity, Guid Owner, Guid Manager, Guid Branch, Guid Warehouse, Guid Customer, Guid Plain, Guid Odd, Guid Vat, Guid Pcs);

    /// <summary>1000 pieces each of two products: one priced at 15.000, one at 3.337 (rounding shows up).</summary>
    private async Task<Scene> Setup()
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Scenario Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        var warehouse = (await _host.Run<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(owner, new ListWarehousesQuery(), activity)).Value.Single();
        var customer = (await _host.Run<CreateCustomerCommand, Result<Guid>>(
            owner, new CreateCustomerCommand(new PartyInput("CUS1", "Zed", null, null, null, null, null, null, null, null), CustomerType.Business, null), activity)).Value;
        var taxes = (await _host.Run<ListTaxesQuery, Result<IReadOnlyList<TaxView>>>(owner, new ListTaxesQuery(), activity)).Value;
        var pcs = (await _host.Run<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(owner, new ListUnitsQuery(), activity)).Value.Single(u => u.Code == "PCS").Id;
        var manager = await AddMember(activity, SystemRoles.Manager);
        var vat = taxes.Single(t => t.Code == "VAT-STD").Id;
        var plain = await Product(owner, activity, pcs, "Plain", 15m);
        var odd = await Product(owner, activity, pcs, "Odd", 3.337m);

        var supplier = (await _host.Run<CreateSupplierCommand, Result<Guid>>(
            owner, new CreateSupplierCommand(new PartyInput("SUP1", "Acme", null, null, null, null, null, null, null, null), null), activity)).Value;
        var purchase = (await _host.Run<CreatePurchaseInvoiceCommand, Result<Guid>>(
            manager, new CreatePurchaseInvoiceCommand(
                warehouse.BranchId, supplier, "SI-1", Today, Today, null, warehouse.Id, null, null,
                [new PurchaseInvoiceLine(plain, null, pcs, 1000m, 10m, 0m, vat, null, null), new PurchaseInvoiceLine(odd, null, pcs, 1000m, 2m, 0m, vat, null, null)]), activity)).Value;
        (await _host.Run<PostPurchaseInvoiceCommand, Result>(manager, new PostPurchaseInvoiceCommand(purchase), activity)).IsSuccess.ShouldBeTrue();
        return new Scene(activity, owner, manager, warehouse.BranchId, warehouse.Id, customer, plain, odd, vat, pcs);
    }

    private async Task<Guid> Product(Guid owner, Guid activity, Guid pcs, string name, decimal price) =>
        (await _host.Run<CreateProductCommand, Result<Guid>>(
            owner, new CreateProductCommand(new ProductInput(null, name, null, ProductType.Goods, null, pcs, null, true, null), null, price, null), activity)).Value;

    private async Task<IReadOnlyList<StockDrift>> Drift(Scene s) =>
        (await _host.Run<ReconcileStockQuery, Result<IReadOnlyList<StockDrift>>>(s.Owner, new ReconcileStockQuery(), s.Activity)).Value;

    private async Task<Guid> AddMember(Guid activity, string systemRole)
    {
        var user = await fixture.NewUser();
        await using var db = fixture.Create(activity).Db;
        var role = await db.Set<Bmp.Domain.Platform.Role>().SingleAsync(r => r.SystemRoleKey == systemRole);
        var membership = Bmp.Domain.Platform.ActivityMembership.Member(user, Bmp.Domain.Platform.BranchScope.All);
        db.Add(membership);
        membership.AssignRole(role.Id, fixture.Clock.UtcNow.UtcDateTime, fixture.User.UserId);
        await db.SaveChangesAsync();
        return user;
    }
}
