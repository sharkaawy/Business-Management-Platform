using Bmp.Application.Abstractions;
using Bmp.Application.Activities;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Inventory;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Inventory;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>
/// Exit gate G3 (R6, R7): stock stays correct while many requests hit it at once. Every test ends by proving the books
/// still agree with the ledger. The gate asks for 20 consecutive green runs: <c>scripts/Run-GateG3.ps1</c> does that.
/// </summary>
[Trait("Gate", "G3")]
public sealed class StockConcurrencyTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private static readonly DateOnly Today = new(2026, 10, 6);

    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Theory]
    [InlineData(2, 1)]
    [InlineData(10, 1)]
    [InlineData(12, 5)]
    public async Task Parallel_sales_never_sell_more_than_exists(int sellers, int stock)
    {
        var s = await Setup(products: 1);
        await Receive(s, 0, s.Main, stock, 3m);

        var results = await Task.WhenAll(Enumerable.Range(0, sellers).Select(_ => InTx(s, ct => Sell(s, 0, s.Main, 1, ct))));

        results.Count(r => r.IsSuccess).ShouldBe(Math.Min(sellers, stock));
        results.Where(r => r.IsFailure).ShouldAllBe(r => r.Error!.Code == "STK-10");
        await AssertBooksAgree(s);
        (await Balance(s, 0, s.Main)).ShouldBe(Math.Max(0, stock - sellers));
    }

    [Fact]
    public async Task Parallel_receipts_add_up_exactly_in_quantity_and_value()
    {
        var s = await Setup(products: 1);
        var costs = Enumerable.Range(1, 40).Select(i => i * 0.137m).ToList();

        var results = await Task.WhenAll(costs.Select(cost => InTx(s, async ct => Plain(await Receive(s, 0, s.Main, 3m, cost, ct)))));

        results.ShouldAllBe(r => r.IsSuccess);
        (await Balance(s, 0, s.Main)).ShouldBe(120m);
        await using var db = fixture.Create(s.Activity).Db;
        var valuation = await db.Set<StockValuation>().SingleAsync(v => v.ProductId == s.Products[0]);
        valuation.TotalValue.ShouldBe(Money.Sum(costs.Select(c => Cost.Of(c).Total(Quantity.Of(3m)))));
        await AssertBooksAgree(s);
    }

    [Fact]
    public async Task Two_opening_balances_posted_at_once_let_one_through()
    {
        var s = await Setup(products: 1);

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => InTx(s, ct => Post(s, new StockPostingLine(
            s.Main, s.Products[0], null, StockMovementType.OpeningBalance, Quantity.Of(5m), Cost.Of(1m), StockReferenceType.OpeningBalance, Guid.NewGuid(), null, Today), ct))));

        results.Count(r => r.IsSuccess).ShouldBe(1);
        results.Where(r => r.IsFailure).ShouldAllBe(r => r.Error!.Code == "STK-9");
        (await Balance(s, 0, s.Main)).ShouldBe(5m);
        await AssertBooksAgree(s);
    }

    [Fact]
    public async Task The_same_movement_is_reversed_by_exactly_one_of_many_parallel_requests()
    {
        var s = await Setup(products: 1);
        var movement = (await Receive(s, 0, s.Main, 10, 2m)).Value;

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => InTx(s, async ct =>
        {
            var stock = Stock;
            return (Result)await stock.ReverseAsync(movement, StockReferenceType.StockAdjustment, Guid.NewGuid(), Today, ct);
        })));

        results.Count(r => r.IsSuccess).ShouldBe(1);
        (await Balance(s, 0, s.Main)).ShouldBe(0m);
        await AssertBooksAgree(s);
    }

    [Fact]
    public async Task Reservations_made_at_once_never_hold_more_than_is_on_hand()
    {
        var s = await Setup(products: 1);
        await Receive(s, 0, s.Main, 10, 1m);

        var results = await Task.WhenAll(Enumerable.Range(0, 25).Select(_ => InTx(s, async ct =>
            (Result)await Stock.ReserveAsync([new ReservationRequest(Guid.NewGuid(), s.Main, null, s.Products[0], Quantity.Of(1m))], ct))));

        results.Count(r => r.IsSuccess).ShouldBe(10);
        results.Where(r => r.IsFailure).ShouldAllBe(r => r.Error!.Code == "RSV-1");
        await using var db = fixture.Create(s.Activity).Db;
        (await db.Set<StockBalance>().SingleAsync(b => b.ProductId == s.Products[0])).ReservedQuantity.Value.ShouldBe(10m);
        await AssertBooksAgree(s);
    }

    [Fact]
    public async Task Transfers_in_opposite_directions_at_once_finish_without_a_lost_unit()
    {
        var s = await Setup(products: 2);
        foreach (var p in new[] { 0, 1 })
        {
            await Receive(s, p, s.Main, 40, 2m);
            await Receive(s, p, s.Second, 40, 4m);
        }

        var work = Enumerable.Range(0, 24).Select(i => InTx(s, ct => Transfer(
            s, i % 2, from: i % 3 == 0 ? s.Main : s.Second, to: i % 3 == 0 ? s.Second : s.Main, 1m, ct)));
        // plus the opposite direction for the same products, started together
        var opposite = Enumerable.Range(0, 24).Select(i => InTx(s, ct => Transfer(
            s, i % 2, from: i % 3 == 0 ? s.Second : s.Main, to: i % 3 == 0 ? s.Main : s.Second, 1m, ct)));
        var results = await Task.WhenAll(work.Concat(opposite));

        results.ShouldAllBe(r => r.IsSuccess);
        foreach (var p in new[] { 0, 1 })
        {
            ((await Balance(s, p, s.Main)) + (await Balance(s, p, s.Second))).ShouldBe(80m); // nothing created or lost
        }

        await AssertBooksAgree(s);
    }

    [Fact]
    public async Task A_count_approved_while_the_warehouse_trades_still_leaves_consistent_books()
    {
        var s = await Setup(products: 1);
        await Receive(s, 0, s.Main, 100, 2m);

        var sales = Enumerable.Range(0, 30).Select(_ => InTx(s, ct => Sell(s, 0, s.Main, 1, ct))).ToList();
        var count = InTx(s, async ct =>
        {
            var outcome = await Stock.PostCountAsync(
                [new StockCountTarget(s.Main, s.Products[0], null, Quantity.Of(60m), StockReferenceType.StockCount, Guid.NewGuid(), Today)], ct);
            return (Result)outcome;
        });
        var results = await Task.WhenAll(sales.Append(count));

        results.ShouldAllBe(r => r.IsSuccess);
        await AssertBooksAgree(s);
        // The count set the balance to 60 at one instant; sales that came after it took stock below 60, those before it did not matter.
        (await Balance(s, 0, s.Main)).ShouldBeLessThanOrEqualTo(60m);
        (await Balance(s, 0, s.Main)).ShouldBeGreaterThanOrEqualTo(30m);
    }

    [Theory]
    [InlineData(20261001)]
    [InlineData(20261002)]
    [InlineData(20261003)]
    public async Task Random_mixes_of_receipts_sales_and_transfers_keep_the_ledger_equal_to_the_balances(int seed)
    {
        var s = await Setup(products: 3);
        var expected = new Dictionary<(int Product, Guid Warehouse), decimal>();
        foreach (var p in Enumerable.Range(0, 3))
        {
            foreach (var w in new[] { s.Main, s.Second })
            {
                await Receive(s, p, w, 25, 1m + p);
                expected[(p, w)] = 25m;
            }
        }

        var gate = new object();
        var failures = new List<string>();

        async Task Worker(int worker)
        {
            var random = new Random(seed + worker);
            for (var step = 0; step < 25; step++)
            {
                var product = random.Next(3);
                var warehouse = random.Next(2) == 0 ? s.Main : s.Second;
                var other = warehouse == s.Main ? s.Second : s.Main;
                var quantity = random.Next(1, 7);
                var kind = random.Next(3);

                var result = await InTx(s, ct => kind switch
                {
                    0 => ReceiveAsResult(s, product, warehouse, quantity, random.Next(1, 90) / 10m, ct),
                    1 => Sell(s, product, warehouse, quantity, ct),
                    _ => Transfer(s, product, warehouse, other, quantity, ct),
                });

                lock (gate)
                {
                    if (result.IsFailure && result.Error!.Code != "STK-10")
                    {
                        failures.Add($"{result.Error.Code}: {result.Error.Message}");
                    }
                    else if (result.IsSuccess)
                    {
                        switch (kind)
                        {
                            case 0: expected[(product, warehouse)] += quantity; break;
                            case 1: expected[(product, warehouse)] -= quantity; break;
                            default: expected[(product, warehouse)] -= quantity; expected[(product, other)] += quantity; break;
                        }
                    }
                }
            }
        }

        await Task.WhenAll(Enumerable.Range(0, 8).Select(Worker));

        failures.ShouldBeEmpty();
        foreach (var ((product, warehouse), quantity) in expected)
        {
            (await Balance(s, product, warehouse)).ShouldBe(quantity, $"product {product}");
            quantity.ShouldBeGreaterThanOrEqualTo(0m);
        }

        await AssertBooksAgree(s);
    }

    // ---------------------------------------------------------------------------------------------------------------

    private sealed record Scene(Guid Activity, Guid Owner, Guid Main, Guid Second, IReadOnlyList<Guid> Products);

    /// <summary>The service of the scope the current <see cref="InTx"/> call opened. One per logical call chain, so parallel calls do not share it.</summary>
    private readonly AsyncLocal<IStockPostingService?> _current = new();

    private async Task<Scene> Setup(int products)
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Race Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        await Override(activity, Bmp.Application.Authorization.LimitKeys.MaxProducts, 100);
        var main = (await _host.Run<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(owner, new ListWarehousesQuery(), activity)).Value.Single();
        var second = (await _host.Run<CreateWarehouseCommand, Result<Guid>>(owner, new CreateWarehouseCommand(main.BranchId, "SECOND", "Second", null, null), activity)).Value;

        var pcs = (await _host.Run<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(owner, new ListUnitsQuery(), activity)).Value.Single(u => u.Code == "PCS").Id;
        var ids = new List<Guid>();
        for (var i = 0; i < products; i++)
        {
            var input = new ProductInput(null, $"Race {i} {Guid.NewGuid():N}", null, ProductType.Goods, null, pcs, null, true, null);
            ids.Add((await _host.Run<CreateProductCommand, Result<Guid>>(owner, new CreateProductCommand(input, null, null, null), activity)).Value);
        }

        return new Scene(activity, owner, main.Id, second, ids);
    }

    private async Task Override(Guid activity, string key, long value) =>
        (await _host.Run<Bmp.Application.Subscriptions.SetLimitOverrideCommand, Result>(
            Guid.NewGuid(), new Bmp.Application.Subscriptions.SetLimitOverrideCommand(activity, key, value, "Test room", null), platformAdmin: true)).IsSuccess.ShouldBeTrue();

    /// <summary>One request: its own scope (and so its own connection and transaction), as a real request would have.</summary>
    private async Task<Result> InTx(Scene s, Func<CancellationToken, Task<Result>> work)
    {
        using var scope = _host.Scope(s.Owner, s.Activity);
        _current.Value = scope.ServiceProvider.GetRequiredService<IStockPostingService>();
        var runner = scope.ServiceProvider.GetRequiredService<ITransactionRunner>();
        return await runner.RunAsync(work, r => r.IsSuccess);
    }

    private IStockPostingService Stock => _current.Value ?? throw new InvalidOperationException("Not inside InTx.");

    private async Task<Result<Guid>> Receive(Scene s, int product, Guid warehouse, decimal quantity, decimal cost, CancellationToken ct = default)
    {
        // used both inside InTx (the ambient service) and on its own (setup): setup opens its own transaction
        if (_current.Value is not null)
        {
            var posted = await Stock.PostAsync([ReceiptLine(s, product, warehouse, quantity, cost)], ct);
            return posted.IsFailure ? posted.Error : posted.Value[0].MovementId;
        }

        Result<Guid>? outcome = null;
        var result = await InTx(s, async token =>
        {
            var posted = await Stock.PostAsync([ReceiptLine(s, product, warehouse, quantity, cost)], token);
            outcome = posted.IsFailure ? posted.Error : posted.Value[0].MovementId;
            return posted.IsFailure ? posted.Error : Result.Success();
        });
        return result.IsFailure ? result.Error : outcome!.Value;
    }

    private static Result Plain(Result<Guid> result) => result.IsFailure ? result.Error : Result.Success();

    private async Task<Result> ReceiveAsResult(Scene s, int product, Guid warehouse, decimal quantity, decimal cost, CancellationToken ct) =>
        Plain(await Receive(s, product, warehouse, quantity, cost, ct));

    private static StockPostingLine ReceiptLine(Scene s, int product, Guid warehouse, decimal quantity, decimal cost) => new(
        warehouse, s.Products[product], null, StockMovementType.PurchaseReceipt, Quantity.Of(quantity), Cost.Of(cost),
        StockReferenceType.PurchaseInvoice, Guid.NewGuid(), null, Today);

    private async Task<Result> Sell(Scene s, int product, Guid warehouse, decimal quantity, CancellationToken ct)
    {
        var posted = await Stock.PostAsync(
            [new StockPostingLine(warehouse, s.Products[product], null, StockMovementType.Sale, Quantity.Of(quantity), null, StockReferenceType.Invoice, Guid.NewGuid(), null, Today)], ct);
        return posted.IsFailure ? posted.Error : Result.Success();
    }

    private async Task<Result> Post(Scene s, StockPostingLine line, CancellationToken ct)
    {
        var posted = await Stock.PostAsync([line], ct);
        return posted.IsFailure ? posted.Error : Result.Success();
    }

    /// <summary>Out at the source's average, then In at the destination with that exact cost: what a posted transfer does (TRF-2, STK-15).</summary>
    private async Task<Result> Transfer(Scene s, int product, Guid from, Guid to, decimal quantity, CancellationToken ct)
    {
        var id = Guid.NewGuid();
        var outs = await Stock.PostAsync(
            [new StockPostingLine(from, s.Products[product], null, StockMovementType.TransferOut, Quantity.Of(quantity), null, StockReferenceType.StockTransfer, id, null, Today)], ct);
        if (outs.IsFailure)
        {
            return outs.Error;
        }

        var ins = await Stock.PostAsync(
            [new StockPostingLine(to, s.Products[product], null, StockMovementType.TransferIn, Quantity.Of(quantity), outs.Value[0].UnitCost, StockReferenceType.StockTransfer, id, null, Today)], ct);
        return ins.IsFailure ? ins.Error : Result.Success();
    }

    private async Task<decimal> Balance(Scene s, int product, Guid warehouse)
    {
        await using var db = fixture.Create(s.Activity).Db;
        return (await db.Set<StockBalance>().Where(b => b.ProductId == s.Products[product] && b.WarehouseId == warehouse).ToListAsync()).Sum(b => b.Quantity.Value);
    }

    /// <summary>R7: Σ movements == balance, value == Σ movement costs, reserved == Σ reservations, and nothing is negative.</summary>
    private async Task AssertBooksAgree(Scene s)
    {
        var drift = (await _host.Run<ReconcileStockQuery, Result<IReadOnlyList<StockDrift>>>(s.Owner, new ReconcileStockQuery(), s.Activity)).Value;
        drift.ShouldBeEmpty(string.Join("; ", drift.Select(d => $"{d.Kind} expected {d.Expected} actual {d.Actual}")));

        await using var db = fixture.Create(s.Activity).Db;
        (await db.Set<StockBalance>().ToListAsync()).Where(b => b.Quantity.IsNegative).ShouldBeEmpty();
    }
}
