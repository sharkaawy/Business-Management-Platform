using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Inventory;
using Bmp.Application.Purchasing;
using Bmp.Application.Sales;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Sales;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>
/// Exit gate G4 (R9, NUM-2, INV-3, RET-6): many documents issued at the same moment in one branch still get gapless numbers,
/// nothing deadlocks, and stock still agrees with the ledger afterwards.
/// <para>
/// Retry policy: <c>TransactionRunner</c> runs each command in one transaction under SQL Server's retrying execution strategy
/// (transient errors only). The number is taken with a row lock on the sequence inside that transaction, so contention queues
/// instead of failing; a deadlock victim is retried as a whole, and a refused document rolls its number back (no gaps).
/// </para>
/// </summary>
[Trait("Gate", "G4")]
public sealed class NumberingLoadTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private static readonly DateOnly Today = new(2026, 10, 7);

    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task Fifty_concurrent_issues_in_one_branch_are_gapless_and_deadlock_free()
    {
        var s = await Setup(stock: 1000m);
        var drafts = new List<Guid>();
        for (var n = 0; n < 50; n++)
        {
            drafts.Add(await Draft(s, 1m));
        }

        var results = await Task.WhenAll(drafts.Select(d => _host.Run<IssueSalesInvoiceCommand, Result>(s.Manager, new IssueSalesInvoiceCommand(d), s.Activity)));

        results.Where(r => r.IsFailure).Select(r => r.Error!.Code).ShouldBeEmpty();
        var numbers = await Numbers(s);
        numbers.ShouldBe(Enumerable.Range(1, 50).Select(n => (long)n)); // 1..50, no gap, no duplicate
        (await Balance(s)).ShouldBe(950m);
        (await Drift(s)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Refused_issues_in_the_middle_of_the_crowd_leave_no_gap()
    {
        var s = await Setup(stock: 30m);
        var drafts = new List<Guid>();
        for (var n = 0; n < 40; n++)
        {
            drafts.Add(await Draft(s, 1m)); // 40 sales of 1 against 30 in stock
        }

        var results = await Task.WhenAll(drafts.Select(d => _host.Run<IssueSalesInvoiceCommand, Result>(s.Manager, new IssueSalesInvoiceCommand(d), s.Activity)));

        results.Count(r => r.IsSuccess).ShouldBe(30);
        results.Where(r => r.IsFailure).ShouldAllBe(r => r.Error!.Code == "STK-10");
        (await Numbers(s)).ShouldBe(Enumerable.Range(1, 30).Select(n => (long)n)); // the ten refused took no number
        (await Balance(s)).ShouldBe(0m);
        (await Drift(s)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Concurrent_returns_issue_gapless_credit_notes()
    {
        var s = await Setup(stock: 100m);
        var invoices = new List<(Guid Id, Guid Item)>();
        for (var n = 0; n < 20; n++)
        {
            var id = await Draft(s, 2m);
            (await _host.Run<IssueSalesInvoiceCommand, Result>(s.Manager, new IssueSalesInvoiceCommand(id), s.Activity)).IsSuccess.ShouldBeTrue();
            invoices.Add((id, (await Invoice(s, id)).Lines.Single().Id));
        }

        var returns = new List<Guid>();
        foreach (var (id, item) in invoices)
        {
            returns.Add((await _host.Run<CreateSalesReturnCommand, Result<Guid>>(
                s.Manager, new CreateSalesReturnCommand(id, s.Warehouse, Today, null, [new SalesReturnLine(item, 1m, true, null)]), s.Activity)).Value);
        }

        var results = await Task.WhenAll(returns.Select(r => _host.Run<PostSalesReturnCommand, Result>(s.Manager, new PostSalesReturnCommand(r), s.Activity)));

        results.Where(r => r.IsFailure).Select(r => r.Error!.Code).ShouldBeEmpty();
        await using var db = fixture.Create(s.Activity).Db;
        (await db.Set<CreditNote>().Select(n => n.Number).ToListAsync()).Order().ShouldBe(Enumerable.Range(1, 20).Select(n => (long)n));
        (await Drift(s)).ShouldBeEmpty();
    }

    // ---------------------------------------------------------------------------------------------------------------

    private sealed record Scene(Guid Activity, Guid Owner, Guid Manager, Guid Branch, Guid Warehouse, Guid Customer, Guid Product, Guid Vat, Guid Pcs);

    private async Task<Scene> Setup(decimal stock)
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Load Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        var warehouse = (await _host.Run<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(owner, new ListWarehousesQuery(), activity)).Value.Single();
        var customer = (await _host.Run<CreateCustomerCommand, Result<Guid>>(
            owner, new CreateCustomerCommand(new PartyInput("CUS1", "Zed", null, null, null, null, null, null, null, null), CustomerType.Business, null), activity)).Value;
        var taxes = (await _host.Run<ListTaxesQuery, Result<IReadOnlyList<TaxView>>>(owner, new ListTaxesQuery(), activity)).Value;
        var pcs = (await _host.Run<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(owner, new ListUnitsQuery(), activity)).Value.Single(u => u.Code == "PCS").Id;
        var manager = await AddMember(activity, SystemRoles.Manager);
        var product = (await _host.Run<CreateProductCommand, Result<Guid>>(
            owner, new CreateProductCommand(new ProductInput(null, "Item", null, ProductType.Goods, null, pcs, null, true, null), null, 15m, null), activity)).Value;
        var vat = taxes.Single(t => t.Code == "VAT-STD").Id;

        var supplier = (await _host.Run<CreateSupplierCommand, Result<Guid>>(
            owner, new CreateSupplierCommand(new PartyInput("SUP1", "Acme", null, null, null, null, null, null, null, null), null), activity)).Value;
        var purchase = (await _host.Run<CreatePurchaseInvoiceCommand, Result<Guid>>(
            manager, new CreatePurchaseInvoiceCommand(
                warehouse.BranchId, supplier, "SI-1", Today, Today, null, warehouse.Id, null, null,
                [new PurchaseInvoiceLine(product, null, pcs, stock, 10m, 0m, vat, null, null)]), activity)).Value;
        (await _host.Run<PostPurchaseInvoiceCommand, Result>(manager, new PostPurchaseInvoiceCommand(purchase), activity)).IsSuccess.ShouldBeTrue();
        return new Scene(activity, owner, manager, warehouse.BranchId, warehouse.Id, customer, product, vat, pcs);
    }

    private async Task<Guid> Draft(Scene s, decimal quantity) =>
        (await _host.Run<CreateSalesInvoiceCommand, Result<Guid>>(
            s.Manager, new CreateSalesInvoiceCommand(s.Branch, s.Customer, Today, null, s.Warehouse, null, [new SalesInvoiceLine(s.Product, null, s.Pcs, quantity, null, 0m, s.Vat, null)]), s.Activity)).Value;

    private async Task<SalesInvoiceView> Invoice(Scene s, Guid id) =>
        (await _host.Run<GetSalesInvoiceQuery, Result<SalesInvoiceView>>(s.Manager, new GetSalesInvoiceQuery(id), s.Activity)).Value;

    private async Task<IReadOnlyList<long>> Numbers(Scene s)
    {
        await using var db = fixture.Create(s.Activity).Db;
        return [.. (await db.Set<SalesInvoice>().Where(i => i.Number != null).Select(i => i.Number!.Value).ToListAsync()).Order()];
    }

    private async Task<decimal> Balance(Scene s)
    {
        await using var db = fixture.Create(s.Activity).Db;
        return (await db.Set<Bmp.Domain.Inventory.StockBalance>().Where(b => b.ProductId == s.Product).ToListAsync()).Sum(b => b.Quantity.Value);
    }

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
