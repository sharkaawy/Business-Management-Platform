using Bmp.Application.Abstractions;
using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Branches;
using Bmp.Application.Catalog;
using Bmp.Application.Inventory;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Inventory;
using Bmp.Domain.Platform;
using Bmp.Integration.Tests.Infrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Bmp.Integration.Tests.Persistence;

/// <summary>RSV-1, STK-13, P-4, R7: reservations, the stock reports and the ledger reconciliation.</summary>
public sealed class StockReportingTests(DbFixture fixture) : IClassFixture<DbFixture>, IDisposable
{
    private readonly HostHarness _host = new(fixture.ConnectionString);

    public void Dispose() => _host.Dispose();

    // ----- reservations --------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_reservation_holds_stock_back_and_cannot_exceed_what_is_on_hand()
    {
        var s = await Setup();
        await Opening(s, 10, 2m);

        var held = await Reserve(s, s.Product, 6m);
        held.IsSuccess.ShouldBeTrue();

        var row = (await OnHand(s)).Single();
        (row.Quantity, row.Reserved, row.Available).ShouldBe((10m, 6m, 4m));

        (await Reserve(s, s.Product, 5m)).Error!.Code.ShouldBe("RSV-1"); // only 4 left to hold
        (await Reserve(s, s.Product, 4m)).IsSuccess.ShouldBeTrue();
        (await OnHand(s)).Single().Available.ShouldBe(0m);
    }

    [Fact]
    public async Task Negative_stock_policy_lets_a_hold_exceed_stock_only_for_a_caller_who_may()
    {
        var s = await Setup();
        await Opening(s, 2, 1m);
        await SetNegativeAllowed(s, true);
        var storekeeper = await AddMember(s.Activity, SystemRoles.Storekeeper); // lacks Inventory.AllowNegative

        (await Reserve(s, s.Product, 5m, user: storekeeper)).Error!.Code.ShouldBe("RSV-1");
        (await Reserve(s, s.Product, 5m)).IsSuccess.ShouldBeTrue();
    }

    [Fact]
    public async Task Fulfilling_or_releasing_a_reservation_gives_the_hold_up_exactly_once()
    {
        var s = await Setup();
        await Opening(s, 10, 1m);
        var a = (await Reserve(s, s.Product, 3m)).Value.Single();
        var b = (await Reserve(s, s.Product, 2m)).Value.Single();

        (await Close(s, ReservationStatus.Fulfilled, a)).IsSuccess.ShouldBeTrue();
        (await OnHand(s)).Single().Reserved.ShouldBe(2m);
        (await Close(s, ReservationStatus.Released, a, b)).IsSuccess.ShouldBeTrue(); // a is already closed and is skipped
        (await OnHand(s)).Single().Reserved.ShouldBe(0m);

        await using var db = fixture.Create(s.Activity).Db;
        (await db.Set<StockReservation>().ToListAsync()).Select(r => r.Status).ShouldBe([ReservationStatus.Fulfilled, ReservationStatus.Released], ignoreOrder: true);
    }

    [Fact]
    public async Task Reservations_are_all_or_nothing_and_only_for_tracked_stock_in_this_Activity()
    {
        var s = await Setup();
        var other = await NewProduct(s);
        await Opening(s, 5, 1m);

        var result = await Reserve(s, s.Product, 2m, second: (other, 1m)); // nothing of the second product
        result.Error!.Code.ShouldBe("RSV-1");
        (await OnHand(s)).Single().Reserved.ShouldBe(0m);

        (await Reserve(s, await NewProduct(s, track: false), 1m)).Error!.Code.ShouldBe("MST-3");
        (await Reserve(s, Guid.NewGuid(), 1m)).Error!.Type.ShouldBe(ErrorType.NotFound);
        (await Reserve(s, s.Product, 0m)).Error!.Type.ShouldBe(ErrorType.Validation);
    }

    // ----- reports -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task On_hand_sums_locations_flags_negative_and_low_stock_and_hides_costs_without_permission()
    {
        var s = await Setup();
        var shelf = await AddLocation(s, "A1");
        await Opening(s, 6, 3m);
        await Adjust(s, shelf, 4m, 3m);

        var low = await NewProduct(s, reorderLevel: 20m);
        await Opening(s, 5, 1m, low);

        var all = await OnHand(s, new StockOnHandQuery());
        var main = all.Single(r => r.ProductId == s.Product);
        (main.Quantity, main.AverageCost, main.Value, main.IsNegative, main.IsBelowReorder).ShouldBe((10m, 3m, 30m, false, false));
        all.Single(r => r.ProductId == low).IsBelowReorder.ShouldBeTrue();

        (await OnHand(s, new StockOnHandQuery(OnlyBelowReorder: true))).Select(r => r.ProductId).ShouldBe([low]);
        (await OnHand(s, new StockOnHandQuery(Search: "zzz-none"))).ShouldBeEmpty();

        var storekeeper = await AddMember(s.Activity, SystemRoles.Storekeeper);
        var hidden = (await _host.Run<StockOnHandQuery, Result<IReadOnlyList<StockOnHandRow>>>(storekeeper, new StockOnHandQuery(), s.Activity)).Value.First();
        (hidden.AverageCost, hidden.Value).ShouldBe((null, null));
    }

    [Fact]
    public async Task A_negative_balance_is_flagged()
    {
        var s = await Setup();
        await Opening(s, 1, 1m);
        await SetNegativeAllowed(s, true);
        await Adjust(s, null, -3m, null, approver: s.Owner); // the owner holds Inventory.AllowNegative

        var row = (await OnHand(s, new StockOnHandQuery(OnlyNegative: true))).Single();
        (row.Quantity, row.IsNegative).ShouldBe((-2m, true));
    }

    [Fact]
    public async Task The_ledger_lists_a_products_movements_in_order_with_signed_quantities_and_running_balance()
    {
        var s = await Setup();
        await Opening(s, 10, 2m);
        await Adjust(s, null, -4m, null);
        await Adjust(s, null, 1m, 5m);

        var page = (await _host.Run<StockLedgerQuery, Result<StockLedgerPage>>(s.Owner, new StockLedgerQuery(s.Warehouse, s.Product), s.Activity)).Value;

        page.Total.ShouldBe(3);
        page.Rows.Select(r => (r.Type, r.Quantity, r.BalanceBefore, r.BalanceAfter)).ShouldBe(
            [(StockMovementType.OpeningBalance, 10m, 0m, 10m), (StockMovementType.AdjustmentOut, -4m, 10m, 6m), (StockMovementType.AdjustmentIn, 1m, 6m, 7m)]);

        var paged = (await _host.Run<StockLedgerQuery, Result<StockLedgerPage>>(s.Owner, new StockLedgerQuery(s.Warehouse, s.Product, Skip: 1, Take: 1), s.Activity)).Value;
        (paged.Total, paged.Rows.Single().Type).ShouldBe((3, StockMovementType.AdjustmentOut));
        (await _host.Run<StockLedgerQuery, Result<StockLedgerPage>>(
            s.Owner, new StockLedgerQuery(s.Warehouse, s.Product, From: new DateOnly(2100, 1, 1)), s.Activity)).Value.Rows.ShouldBeEmpty();
    }

    [Fact]
    public async Task The_valuation_report_totals_the_value_and_needs_the_valuation_permission()
    {
        var s = await Setup();
        var other = await NewProduct(s);
        await Opening(s, 10, 2m);
        await Opening(s, 4, 5m, other);

        var report = (await _host.Run<StockValuationQuery, Result<StockValuationReport>>(s.Owner, new StockValuationQuery(), s.Activity)).Value;
        (report.Rows.Count, report.TotalValue).ShouldBe((2, 40m)); // 20 + 20

        var storekeeper = await AddMember(s.Activity, SystemRoles.Storekeeper);
        (await _host.Run<StockValuationQuery, Result<StockValuationReport>>(storekeeper, new StockValuationQuery(), s.Activity)).Error!.Code.ShouldBe("ROL-6");
    }

    // ----- reconciliation (R7) -------------------------------------------------------------------------------------

    [Fact]
    public async Task After_every_kind_of_operation_the_books_agree_with_the_ledger()
    {
        var s = await Setup();
        var second = (await _host.Run<CreateWarehouseCommand, Result<Guid>>(
            s.Owner, new CreateWarehouseCommand((await MainBranch(s)), "WH2", "Second", null, null), s.Activity)).Value;
        var shelf = await AddLocation(s, "A1");

        await Opening(s, 20, 4m);
        await Adjust(s, shelf, 5m, 6m);
        await Adjust(s, null, -3m, null);
        await Transfer(s, second, 7m);
        await CountTo(s, 12m);
        await Reserve(s, s.Product, 5m);

        (await Drift(s)).ShouldBeEmpty();
    }

    [Fact]
    public async Task Reconciliation_finds_a_tampered_balance_value_or_reservation()
    {
        var s = await Setup();
        await Opening(s, 10, 2m);
        await Reserve(s, s.Product, 2m);
        (await Drift(s)).ShouldBeEmpty();

        await Sql(s, "UPDATE [inventory].[StockBalance] SET [Quantity] = [Quantity] + 1 WHERE [ActivityId] = {0}", s.Activity);
        await Sql(s, "UPDATE [inventory].[StockValuation] SET [TotalValue] = [TotalValue] + 0.001 WHERE [ActivityId] = {0}", s.Activity);
        await Sql(s, "UPDATE [inventory].[StockBalance] SET [ReservedQuantity] = 0 WHERE [ActivityId] = {0}", s.Activity);

        var drift = await Drift(s);
        drift.Select(d => d.Kind).ShouldBe(
            [StockDriftKind.BalanceVsLedger, StockDriftKind.ValuationQuantityVsBalances, StockDriftKind.ValuationValueVsLedger, StockDriftKind.ReservedVsReservations], ignoreOrder: true);
        var balance = drift.Single(d => d.Kind == StockDriftKind.BalanceVsLedger);
        (balance.Expected, balance.Actual, balance.Difference).ShouldBe((10m, 11m, 1m));
        var value = drift.Single(d => d.Kind == StockDriftKind.ValuationValueVsLedger);
        (value.Expected, value.Actual).ShouldBe((20m, 20.001m));
        var reserved = drift.Single(d => d.Kind == StockDriftKind.ReservedVsReservations);
        (reserved.Expected, reserved.Actual).ShouldBe((2m, 0m));
    }

    [Fact]
    public async Task A_balance_with_no_movements_behind_it_is_drift()
    {
        var s = await Setup();
        await Opening(s, 1, 1m);
        await Sql(s, "DELETE FROM [inventory].[StockMovement] WHERE [ActivityId] = {0}", s.Activity); // the test database has no append-only trigger

        (await Drift(s)).Select(d => d.Kind).ShouldContain(StockDriftKind.BalanceVsLedger);
    }

    [Fact]
    public async Task The_nightly_job_checks_every_Activity_and_raises_an_alert_only_for_the_one_that_drifted()
    {
        var clean = await Setup();
        var drifted = await Setup();
        await Opening(clean, 5, 1m);
        await Opening(drifted, 5, 1m);
        await Sql(drifted, "UPDATE [inventory].[StockBalance] SET [Quantity] = 99 WHERE [ActivityId] = {0}", drifted.Activity);

        var result = await RunJob();

        result.ActivitiesWithDrift.ShouldBeGreaterThanOrEqualTo(1);
        result.IsClean.ShouldBeFalse();
        await using var cleanDb = fixture.Create(clean.Activity).Db;
        (await cleanDb.Set<Bmp.Domain.Audit.AuditLog>().AnyAsync(a => a.ActivityId == clean.Activity && a.Action == "Stock.ReconciliationDrift")).ShouldBeFalse();
        await using var driftDb = fixture.Create(drifted.Activity).Db;
        var alert = await driftDb.Set<Bmp.Domain.Audit.AuditLog>().SingleAsync(a => a.ActivityId == drifted.Activity && a.Action == "Stock.ReconciliationDrift");
        alert.NewValues!.ShouldContain("BalanceVsLedger");

        await Sql(drifted, "UPDATE [inventory].[StockBalance] SET [Quantity] = 5 WHERE [ActivityId] = {0}", drifted.Activity); // repair
        var again = await RunJob();
        again.ActivitiesWithDrift.ShouldBe(0);
    }

    [Fact]
    public async Task Only_the_valuation_permission_may_run_a_reconciliation_and_other_Activities_are_not_seen()
    {
        var s = await Setup();
        var other = await Setup();
        await Opening(other, 5, 1m);
        await Sql(other, "UPDATE [inventory].[StockBalance] SET [Quantity] = 99 WHERE [ActivityId] = {0}", other.Activity);
        var storekeeper = await AddMember(s.Activity, SystemRoles.Storekeeper);

        (await _host.Run<ReconcileStockQuery, Result<IReadOnlyList<StockDrift>>>(storekeeper, new ReconcileStockQuery(), s.Activity)).Error!.Code.ShouldBe("ROL-6");
        (await Drift(s)).ShouldBeEmpty(); // the other Activity's drift is not ours
    }

    // ---------------------------------------------------------------------------------------------------------------

    private sealed record Scene(Guid Activity, Guid Owner, Guid Accountant, Guid Storekeeper, Guid Warehouse, Guid Product);

    private async Task<Scene> Setup()
    {
        var owner = await fixture.NewUser();
        var activity = (await _host.Run<RegisterActivityCommand, Result<Guid>>(owner, new RegisterActivityCommand("Report Shop", null, $"REG-{Guid.NewGuid():N}", null, "OM"))).Value;
        (await _host.Run<ApproveActivityCommand, Result>(Guid.NewGuid(), new ApproveActivityCommand(activity), platformAdmin: true)).IsSuccess.ShouldBeTrue();
        var accountant = await AddMember(activity, SystemRoles.Accountant);
        var storekeeper = await AddMember(activity, SystemRoles.Storekeeper);
        var warehouse = (await _host.Run<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>(owner, new ListWarehousesQuery(), activity)).Value.Single().Id;
        var scene = new Scene(activity, owner, accountant, storekeeper, warehouse, Guid.Empty);
        return scene with { Product = await NewProduct(scene) };
    }

    private async Task<Guid> PcsId(Scene s) =>
        (await _host.Run<ListUnitsQuery, Result<IReadOnlyList<UnitView>>>(s.Owner, new ListUnitsQuery(), s.Activity)).Value.Single(u => u.Code == "PCS").Id;

    private async Task<Guid> NewProduct(Scene s, bool track = true, decimal? reorderLevel = null)
    {
        var input = new ProductInput(null, $"Item {Guid.NewGuid():N}", null, ProductType.Goods, null, await PcsId(s), null, track, reorderLevel);
        return (await _host.Run<CreateProductCommand, Result<Guid>>(s.Owner, new CreateProductCommand(input, null, null, null), s.Activity)).Value;
    }

    private async Task<Guid> AddLocation(Scene s, string code) =>
        (await _host.Run<AddLocationCommand, Result<Guid>>(s.Owner, new AddLocationCommand(s.Warehouse, code, code), s.Activity)).Value;

    private async Task<Guid> MainBranch(Scene s)
    {
        await using var db = fixture.Create(s.Activity).Db;
        return await db.Set<Branch>().Where(b => b.IsMain).Select(b => b.Id).SingleAsync();
    }

    private async Task Opening(Scene s, decimal quantity, decimal cost, Guid? product = null) =>
        (await _host.Run<PostOpeningBalanceCommand, Result<Guid>>(
            s.Owner, new PostOpeningBalanceCommand(s.Warehouse, [new StockLineInput(product ?? s.Product, null, await PcsId(s), quantity, cost, null)]), s.Activity))
        .IsSuccess.ShouldBeTrue();

    /// <summary>A storekeeper-proposed, accountant-approved adjustment of the main product.</summary>
    private async Task Adjust(Scene s, Guid? location, decimal difference, decimal? cost, Guid? approver = null)
    {
        var id = (await _host.Run<CreateAdjustmentCommand, Result<Guid>>(
            s.Storekeeper, new CreateAdjustmentCommand(s.Warehouse, AdjustmentReason.Correction, "test", [new StockLineInput(s.Product, location, await PcsId(s), difference, cost, null)]), s.Activity)).Value;
        await _host.Run<SubmitAdjustmentCommand, Result>(s.Storekeeper, new SubmitAdjustmentCommand(id), s.Activity);
        (await _host.Run<ApproveAdjustmentCommand, Result>(approver ?? s.Accountant, new ApproveAdjustmentCommand(id), s.Activity)).IsSuccess.ShouldBeTrue();
    }

    private async Task Transfer(Scene s, Guid destination, decimal quantity)
    {
        var id = (await _host.Run<CreateTransferCommand, Result<Guid>>(
            s.Storekeeper, new CreateTransferCommand(s.Warehouse, destination, null, null, [new TransferLine(s.Product, await PcsId(s), quantity, null, null)]), s.Activity)).Value;
        await _host.Run<ApproveTransferCommand, Result>(s.Accountant, new ApproveTransferCommand(id), s.Activity);
        (await _host.Run<PostTransferCommand, Result>(s.Storekeeper, new PostTransferCommand(id), s.Activity)).IsSuccess.ShouldBeTrue();
    }

    private async Task CountTo(Scene s, decimal counted)
    {
        var id = (await _host.Run<CreateCountCommand, Result<Guid>>(s.Storekeeper, new CreateCountCommand(s.Warehouse), s.Activity)).Value;
        await _host.Run<StartCountCommand, Result>(s.Storekeeper, new StartCountCommand(id), s.Activity);
        await _host.Run<RecordCountCommand, Result>(s.Storekeeper, new RecordCountCommand(id, [new CountedLine(s.Product, null, counted)]), s.Activity);
        await _host.Run<SubmitCountCommand, Result>(s.Storekeeper, new SubmitCountCommand(id), s.Activity);
        (await _host.Run<ApproveCountCommand, Result>(s.Accountant, new ApproveCountCommand(id), s.Activity)).IsSuccess.ShouldBeTrue();
    }

    private async Task<Result<IReadOnlyList<Guid>>> Reserve(Scene s, Guid product, decimal quantity, Guid? user = null, (Guid Product, decimal Quantity)? second = null)
    {
        using var scope = _host.Scope(user ?? s.Owner, s.Activity);
        var runner = scope.ServiceProvider.GetRequiredService<ITransactionRunner>();
        var stock = scope.ServiceProvider.GetRequiredService<IStockPostingService>();
        List<ReservationRequest> requests = [new(Guid.NewGuid(), s.Warehouse, null, product, Quantity.Of(quantity))];
        if (second is { } extra)
        {
            requests.Add(new(Guid.NewGuid(), s.Warehouse, null, extra.Product, Quantity.Of(extra.Quantity)));
        }

        return await runner.RunAsync(ct => stock.ReserveAsync(requests, ct), r => r.IsSuccess);
    }

    private async Task<Result> Close(Scene s, ReservationStatus outcome, params Guid[] ids)
    {
        using var scope = _host.Scope(s.Owner, s.Activity);
        var runner = scope.ServiceProvider.GetRequiredService<ITransactionRunner>();
        var stock = scope.ServiceProvider.GetRequiredService<IStockPostingService>();
        return await runner.RunAsync(ct => stock.CloseReservationsAsync(ids, outcome, ct), r => r.IsSuccess);
    }

    private async Task<IReadOnlyList<StockOnHandRow>> OnHand(Scene s, StockOnHandQuery? query = null) =>
        (await _host.Run<StockOnHandQuery, Result<IReadOnlyList<StockOnHandRow>>>(s.Owner, query ?? new StockOnHandQuery(ProductId: s.Product), s.Activity)).Value;

    private async Task<IReadOnlyList<StockDrift>> Drift(Scene s) =>
        (await _host.Run<ReconcileStockQuery, Result<IReadOnlyList<StockDrift>>>(s.Owner, new ReconcileStockQuery(), s.Activity)).Value;

    private async Task<StockReconciliationJobResult> RunJob()
    {
        using var scope = _host.Scope(Guid.NewGuid());
        return await scope.ServiceProvider.GetRequiredService<StockReconciliationJob>().RunAsync();
    }

    private async Task SetNegativeAllowed(Scene s, bool allowed) =>
        (await _host.Run<UpdateActivitySettingsCommand, Result>(
            s.Owner, new UpdateActivitySettingsCommand(new ActivitySettingsValues(false, allowed, false, StockCountMode.Recompute, null, 0, null, null)), s.Activity)).IsSuccess.ShouldBeTrue();

    private async Task Sql(Scene s, string sql, params object[] args)
    {
        await using var db = fixture.Create(s.Activity).Db;
        await db.Database.ExecuteSqlRawAsync(sql, args);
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
