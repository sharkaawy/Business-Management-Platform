using Bmp.Application.Abstractions;
using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Inventory;
using Bmp.Domain.Platform;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>STK-1..4, STK-7..12, STK-14, R6, R7, R12: the posting service, the ledger and the balances.</summary>
public sealed class StockPostingTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private static readonly DateOnly Today = new(2026, 10, 6);

    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    [Fact]
    public async Task A_receipt_and_an_issue_update_balance_ledger_and_valuation_together()
    {
        var s = await Setup();

        var receipt = (await Post(s, In(s, 10, 4m))).Value.Single();
        var issue = (await Post(s, Out(s, 3))).Value.Single();

        (receipt.BalanceBefore.Value, receipt.BalanceAfter.Value, receipt.TotalCost.Amount).ShouldBe((0m, 10m, 40m));
        (issue.BalanceBefore.Value, issue.BalanceAfter.Value, issue.UnitCost.Value, issue.TotalCost.Amount).ShouldBe((10m, 7m, 4m, 12m));

        await using var db = fixture.Create(s.Activity).Db;
        var balance = await db.Set<StockBalance>().SingleAsync(b => b.ProductId == s.Product);
        balance.Quantity.Value.ShouldBe(7m);
        var valuation = await db.Set<StockValuation>().SingleAsync(v => v.ProductId == s.Product);
        (valuation.Quantity.Value, valuation.TotalValue.Amount, valuation.AverageCost.Value).ShouldBe((7m, 28m, 4m));
        var ledger = await db.Set<StockMovement>().Where(m => m.ProductId == s.Product).OrderBy(m => m.OccurredAtUtc).ToListAsync();
        ledger.Select(m => (m.MovementType, m.Direction, m.Quantity.Value)).ShouldBe([(StockMovementType.PurchaseReceipt, (short)1, 10m), (StockMovementType.Sale, (short)-1, 3m)]);
        ledger.Sum(m => m.Direction * m.TotalCost.Amount).ShouldBe(valuation.TotalValue.Amount); // R7: Σ movements == value
        ledger.Sum(m => m.Direction * m.Quantity.Value).ShouldBe(balance.Quantity.Value);
    }

    [Fact]
    public async Task Weighted_average_blends_receipts_and_the_ledger_records_the_cost_change()
    {
        var s = await Setup();
        await Post(s, In(s, 10, 10m));
        var second = (await Post(s, In(s, 30, 20m))).Value.Single();

        await using var db = fixture.Create(s.Activity).Db;
        var movement = await db.Set<StockMovement>().SingleAsync(m => m.Id == second.MovementId);
        (movement.AverageCostBefore.Value, movement.AverageCostAfter.Value).ShouldBe((10m, 17.5m));
    }

    [Fact]
    public async Task Stock_cannot_go_below_zero_by_default_and_a_rejected_issue_changes_nothing()
    {
        var s = await Setup();
        await Post(s, In(s, 5, 2m));

        var result = await Post(s, Out(s, 6));

        result.Error!.Code.ShouldBe("STK-10");
        (await Balance(s)).ShouldBe(5m);
        (await LedgerCount(s)).ShouldBe(1);
    }

    [Fact]
    public async Task Quantities_keep_their_three_decimals()
    {
        var s = await Setup();

        await Post(s, In(s, 0.001m, 1m));
        await Post(s, In(s, 2.345m, 1m));

        (await Balance(s)).ShouldBe(2.346m);
    }

    [Fact]
    public async Task Ten_parallel_sales_of_the_last_unit_let_exactly_one_through()
    {
        var s = await Setup();
        await Post(s, In(s, 1, 5m));

        var results = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Post(s, Out(s, 1))));

        results.Count(r => r.IsSuccess).ShouldBe(1);
        results.Where(r => r.IsFailure).ShouldAllBe(r => r.Error!.Code == "STK-10");
        (await Balance(s)).ShouldBe(0m);
        (await LedgerCount(s)).ShouldBe(2);
    }

    [Fact]
    public async Task Negative_stock_needs_the_policy_and_the_permission_and_values_the_issue_at_the_last_average()
    {
        var s = await Setup();
        await Post(s, In(s, 5, 10m));
        await SetNegativeAllowed(s, true);
        var cashier = await AddMember(s.Activity, SystemRoles.Cashier); // no Inventory.AllowNegative

        (await Post(s with { User = cashier }, Out(s, 8))).Error!.Code.ShouldBe("STK-10"); // policy on, permission missing (STK-11)

        var issue = (await Post(s, Out(s, 8))).Value.Single(); // owner holds it
        (issue.BalanceAfter.Value, issue.UnitCost.Value, issue.TotalCost.Amount).ShouldBe((-3m, 10m, 80m));

        var refill = (await Post(s, In(s, 15, 12m))).Value.Single();
        refill.BalanceAfter.Value.ShouldBe(12m);
        await using var db = fixture.Create(s.Activity).Db;
        (await db.Set<StockValuation>().SingleAsync(v => v.ProductId == s.Product)).AverageCost.Value.ShouldBe(12m); // STK-12
    }

    [Fact]
    public async Task A_warehouse_setting_overrides_the_Activity_setting()
    {
        var s = await Setup();
        await SetNegativeAllowed(s, true);
        await SetWarehouseNegative(s, false);

        (await Post(s, Out(s, 1))).Error!.Code.ShouldBe("STK-10");

        await SetWarehouseNegative(s, true);
        (await Post(s, Out(s, 1))).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Only_tracked_goods_in_active_unfrozen_warehouses_of_this_Activity_can_move()
    {
        var s = await Setup();
        var (other, otherOwner) = await NewActivity();
        var foreign = await Setup(other, otherOwner);

        (await Post(s, In(s, 1, 1m) with { ProductId = await NewProduct(s, track: false) })).Error!.Code.ShouldBe("MST-3");
        (await Post(s, In(s, 1, 1m) with { WarehouseId = foreign.Warehouse })).Error!.Type.ShouldBe(ErrorType.NotFound);
        (await Post(s, In(s, 1, 1m) with { ProductId = foreign.Product })).Error!.Type.ShouldBe(ErrorType.NotFound);

        await Sql(s, "UPDATE [core].[Warehouse] SET [IsFrozen] = 1 WHERE [Id] = {0}", s.Warehouse);
        (await Post(s, In(s, 1, 1m))).Error!.Code.ShouldBe("CNT-2");
        (await Post(s, In(s, 1, 1m) with { IgnoreFreeze = true })).IsSuccess.ShouldBeTrue(); // a count may post
    }

    [Fact]
    public async Task Quantity_must_be_positive_and_a_receipt_needs_a_cost()
    {
        var s = await Setup();

        (await Post(s, In(s, 1, 1m) with { Quantity = Quantity.Zero })).Error!.Code.ShouldBe("STK-4");
        (await Post(s, In(s, 1, 1m) with { UnitCost = null })).Error!.Code.ShouldBe("STK-7");
    }

    [Fact]
    public async Task An_opening_balance_is_only_possible_before_any_other_movement()
    {
        var s = await Setup();
        var other = await NewProduct(s);

        (await Post(s, In(s, 4, 3m) with { Type = StockMovementType.OpeningBalance, ReferenceType = StockReferenceType.OpeningBalance })).IsSuccess.ShouldBeTrue();
        (await Post(s, In(s, 4, 3m) with { Type = StockMovementType.OpeningBalance, ReferenceType = StockReferenceType.OpeningBalance })).Error!.Code.ShouldBe("STK-9");

        await Post(s, In(s, 1, 1m) with { ProductId = other });
        (await Post(s, In(s, 4, 3m) with { ProductId = other, Type = StockMovementType.OpeningBalance, ReferenceType = StockReferenceType.OpeningBalance })).Error!.Code.ShouldBe("STK-9");
    }

    [Fact]
    public async Task A_reversal_undoes_quantity_and_value_exactly_and_can_happen_once()
    {
        var s = await Setup();
        await Post(s, In(s, 10, 10m));
        var second = (await Post(s, In(s, 10, 12m))).Value.Single(); // average is now 11

        var reversal = await Reverse(s, second.MovementId);

        reversal.IsSuccess.ShouldBeTrue();
        (reversal.Value.Type, reversal.Value.UnitCost.Value, reversal.Value.TotalCost.Amount).ShouldBe((StockMovementType.PurchaseReturn, 12m, 120m));
        await using var db = fixture.Create(s.Activity).Db;
        var valuation = await db.Set<StockValuation>().SingleAsync(v => v.ProductId == s.Product);
        (valuation.Quantity.Value, valuation.TotalValue.Amount).ShouldBe((10m, 100m)); // back to the first receipt, to the fils
        (await db.Set<StockMovement>().SingleAsync(m => m.Id == reversal.Value.MovementId)).ReversalOfMovementId.ShouldBe(second.MovementId);

        (await Reverse(s, second.MovementId)).Error!.Code.ShouldBe("STK-3");            // already reversed
        (await Reverse(s, reversal.Value.MovementId)).Error!.Code.ShouldBe("STK-3");     // a reversal is not reversed
        (await Reverse(s, Guid.NewGuid())).Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    [Fact]
    public async Task Reversing_an_issue_returns_the_goods_at_the_cost_they_left_with()
    {
        var s = await Setup();
        await Post(s, In(s, 10, 6m));
        var sale = (await Post(s, Out(s, 4))).Value.Single();

        var back = (await Reverse(s, sale.MovementId)).Value;

        (back.Type, back.UnitCost.Value, back.BalanceAfter.Value).ShouldBe((StockMovementType.SalesReturn, 6m, 10m));
    }

    [Fact]
    public async Task A_null_location_is_one_balance_row_and_a_named_location_is_another()
    {
        var s = await Setup();
        var location = await AddLocation(s, "A1");

        await Post(s, In(s, 2, 1m));
        await Post(s, In(s, 3, 1m));
        await Post(s, In(s, 5, 1m) with { LocationId = location });
        await Post(s, In(s, 1, 1m) with { LocationId = location });

        await using var db = fixture.Create(s.Activity).Db;
        var balances = await db.Set<StockBalance>().Where(b => b.ProductId == s.Product).ToListAsync();
        balances.Select(b => (b.LocationId, b.Quantity.Value)).OrderBy(b => b.Item2).ShouldBe([(null, 5m), (location, 6m)]);
        (await db.Set<StockValuation>().SingleAsync(v => v.ProductId == s.Product)).Quantity.Value.ShouldBe(11m); // cost is per warehouse, not per location (E-10)

        // R12: the database itself refuses a second row for the same null location
        await Should.ThrowAsync<Exception>(() => Sql(s,
            "INSERT INTO [inventory].[StockBalance] ([Id],[ActivityId],[WarehouseId],[ProductId],[LocationId],[Quantity],[ReservedQuantity],[LastMovementAtUtc],[CreatedAtUtc],[CreatedBy]) " +
            "VALUES (NEWID(), {0}, {1}, {2}, NULL, 0, 0, SYSUTCDATETIME(), SYSUTCDATETIME(), {3})", s.Activity, s.Warehouse, s.Product, Guid.NewGuid()));
    }

    [Fact]
    public async Task A_location_from_another_warehouse_or_a_switched_off_one_is_refused()
    {
        var s = await Setup();
        var location = await AddLocation(s, "B1");

        (await Post(s, In(s, 1, 1m) with { LocationId = Guid.NewGuid() })).Error!.Type.ShouldBe(ErrorType.NotFound);

        await _host.Run<SetLocationStatusCommand, Result>(s.User, new SetLocationStatusCommand(s.Warehouse, location, false), s.Activity);
        (await Post(s, In(s, 1, 1m) with { LocationId = location })).Error!.Type.ShouldBe(ErrorType.NotFound);
    }

    [Fact]
    public async Task All_lines_post_or_none_when_one_fails()
    {
        var s = await Setup();
        var second = await NewProduct(s);

        var result = await Post(s, In(s, 5, 1m), Out(s, 1) with { ProductId = second }); // nothing of the second product to issue

        result.Error!.Code.ShouldBe("STK-10");
        (await LedgerCount(s)).ShouldBe(0);
        (await Balance(s)).ShouldBe(0m);
    }

    [Fact]
    public async Task Posting_outside_a_transaction_is_a_programming_error()
    {
        var s = await Setup();
        using var scope = _host.Scope(s.User, s.Activity);
        var stock = scope.ServiceProvider.GetRequiredService<IStockPostingService>();

        await Should.ThrowAsync<InvalidOperationException>(() => stock.PostAsync([In(s, 1, 1m)]));
    }

    [Fact]
    public async Task Stock_movements_of_one_Activity_are_invisible_to_another()
    {
        var s = await Setup();
        await Post(s, In(s, 1, 1m));
        var (other, _) = await NewActivity();

        await using var db = fixture.Create(other).Db;
        (await db.Set<StockMovement>().AnyAsync()).ShouldBeFalse();
        (await db.Set<StockBalance>().AnyAsync()).ShouldBeFalse();
        (await db.Set<StockValuation>().AnyAsync()).ShouldBeFalse();
    }

    // ---------------------------------------------------------------------------------------------------------------

    private sealed record Scene(Guid Activity, Guid User, Guid Warehouse, Guid Product);

    private static StockPostingLine In(Scene s, decimal quantity, decimal cost) => new(
        s.Warehouse, s.Product, null, StockMovementType.PurchaseReceipt, Quantity.Of(quantity), Cost.Of(cost),
        StockReferenceType.PurchaseInvoice, Guid.NewGuid(), null, Today);

    private static StockPostingLine Out(Scene s, decimal quantity) => new(
        s.Warehouse, s.Product, null, StockMovementType.Sale, Quantity.Of(quantity), null,
        StockReferenceType.Invoice, Guid.NewGuid(), null, Today);

    private async Task<Result<IReadOnlyList<PostedMovement>>> Post(Scene s, params StockPostingLine[] lines)
    {
        using var scope = _host.Scope(s.User, s.Activity);
        var runner = scope.ServiceProvider.GetRequiredService<ITransactionRunner>();
        var stock = scope.ServiceProvider.GetRequiredService<IStockPostingService>();
        return await runner.RunAsync(ct => stock.PostAsync(lines, ct), r => r.IsSuccess);
    }

    private async Task<Result<PostedMovement>> Reverse(Scene s, Guid movementId)
    {
        using var scope = _host.Scope(s.User, s.Activity);
        var runner = scope.ServiceProvider.GetRequiredService<ITransactionRunner>();
        var stock = scope.ServiceProvider.GetRequiredService<IStockPostingService>();
        return await runner.RunAsync(ct => stock.ReverseAsync(movementId, StockReferenceType.StockAdjustment, Guid.NewGuid(), Today, ct), r => r.IsSuccess);
    }

    private async Task<Scene> Setup(Guid? activity = null, Guid? owner = null)
    {
        if (activity is null)
        {
            (activity, owner) = await NewActivity();
        }

        var warehouse = (await _host.Run<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(owner!.Value, new ListWarehousesQuery(), activity)).Value.Single().Id;
        var scene = new Scene(activity.Value, owner.Value, warehouse, Guid.Empty);
        return scene with { Product = await NewProduct(scene) };
    }

    private async Task<Guid> NewProduct(Scene s, bool track = true)
    {
        var pcs = (await _host.Run<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(s.User, new ListUnitsQuery(), s.Activity)).Value.Single(u => u.Code == "PCS").Id;
        var input = new ProductInput(null, $"Item {Guid.NewGuid():N}", null, ProductType.Goods, null, pcs, null, track, null);
        return (await _host.Run<CreateProductCommand, Result<Guid>>(s.User, new CreateProductCommand(input, null, null, null), s.Activity)).Value;
    }

    private async Task<Guid> AddLocation(Scene s, string code) =>
        (await _host.Run<AddLocationCommand, Result<Guid>>(s.User, new AddLocationCommand(s.Warehouse, code, code), s.Activity)).Value;

    private async Task SetNegativeAllowed(Scene s, bool allowed) =>
        (await _host.Run<UpdateActivitySettingsCommand, Result>(
            s.User, new UpdateActivitySettingsCommand(new ActivitySettingsValues(false, allowed, false, StockCountMode.Recompute, null, 0, null, null)), s.Activity))
        .IsSuccess.ShouldBeTrue();

    private async Task SetWarehouseNegative(Scene s, bool? allowed) =>
        (await _host.Run<UpdateWarehouseCommand, Result>(s.User, new UpdateWarehouseCommand(s.Warehouse, "Main", null, allowed), s.Activity)).IsSuccess.ShouldBeTrue();

    private async Task<decimal> Balance(Scene s)
    {
        await using var db = fixture.Create(s.Activity).Db;
        return (await db.Set<StockBalance>().Where(b => b.ProductId == s.Product).ToListAsync()).Sum(b => b.Quantity.Value);
    }

    private async Task<int> LedgerCount(Scene s)
    {
        await using var db = fixture.Create(s.Activity).Db;
        return await db.Set<StockMovement>().CountAsync(m => m.ProductId == s.Product);
    }

    private async Task Sql(Scene s, string sql, params object[] args)
    {
        await using var db = fixture.Create(s.Activity).Db;
        await db.Database.ExecuteSqlRawAsync(sql, args);
    }

    private async Task Override(Guid activity, string key, long value) =>
        (await _host.Run<Bmp.Application.Subscriptions.SetLimitOverrideCommand, Result>(
            Guid.NewGuid(), new Bmp.Application.Subscriptions.SetLimitOverrideCommand(activity, key, value, "Test room", null), platformAdmin: true))
        .IsSuccess.ShouldBeTrue();

    private async Task<(Guid Activity, Guid Owner)> NewActivity()
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Stock Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        await Override(activity, LimitKeys.MaxProducts, 100);
        return (activity, owner);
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
