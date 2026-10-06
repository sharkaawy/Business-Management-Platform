using Bmp.Application.Abstractions;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Inventory;
using Bmp.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Infrastructure.Inventory;

/// <summary>
/// The only writer of stock (D3, AR-13, Architecture §7). Raw SQL is deliberate and allowlisted: a balance must be
/// read and changed in one atomic, guarded statement, which the change tracker cannot do (STK-10, R6). Every statement
/// names the tenant explicitly (ISO-1), and decimals are sent with their exact precision so 0.001 is never rounded away.
/// </summary>
internal sealed class StockPostingService(
    AppDbContext db,
    ITenantContext tenant,
    ICurrentUser user,
    IClock clock,
    IPermissionService permissions) : IStockPostingService
{
    private const string EmptyGuid = "00000000-0000-0000-0000-000000000000";

    public async Task<Result<IReadOnlyList<PostedMovement>>> PostAsync(IReadOnlyList<StockPostingLine> lines, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(lines);
        RequireTransaction();

        var context = new PostingContext();
        var posted = new List<(StockPostingLine Line, PostedMovement Movement)>();

        // Fixed lock order (warehouse, product, location) so concurrent documents queue instead of deadlocking.
        foreach (var line in lines.OrderBy(l => l.WarehouseId).ThenBy(l => l.ProductId).ThenBy(l => l.LocationId))
        {
            var result = await PostLineAsync(line, reversalOf: null, costOverride: line.UnitCost, context, cancellationToken);
            if (result.IsFailure)
            {
                return result.Error;
            }

            posted.Add((line, result.Value));
        }

        await db.SaveChangesAsync(cancellationToken);

        // The caller sees the movements in the order it sent the lines.
        var byLine = posted.ToDictionary(p => p.Line, p => p.Movement);
        return Result.Success<IReadOnlyList<PostedMovement>>([.. lines.Select(l => byLine[l])]);
    }

    public async Task<Result<PostedMovement>> ReverseAsync(
        Guid movementId, StockReferenceType referenceType, Guid referenceId, DateOnly documentDate, CancellationToken cancellationToken = default)
    {
        RequireTransaction();

        var original = await db.Set<StockMovement>().AsNoTracking().SingleOrDefaultAsync(m => m.Id == movementId, cancellationToken);
        if (original is null)
        {
            return Error.NotFound("STK-3", "Errors.Stock.MovementNotFound");
        }

        if (await db.Set<StockMovement>().AnyAsync(m => m.ReversalOfMovementId == movementId, cancellationToken))
        {
            return Error.Conflict("STK-3", "Errors.Stock.AlreadyReversed");
        }

        if (original.ReversalOfMovementId is not null)
        {
            return Error.BusinessRule("STK-3", "Errors.Stock.CannotReverseAReversal");
        }

        var line = new StockPostingLine(
            original.WarehouseId, original.ProductId, original.LocationId, original.MovementType.Opposite(), original.Quantity,
            original.UnitCost, referenceType, referenceId, null, documentDate, IgnoreFreeze: false);

        var result = await PostLineAsync(line, original.Id, original.UnitCost, new PostingContext(), cancellationToken);
        if (result.IsFailure)
        {
            return result.Error;
        }

        await db.SaveChangesAsync(cancellationToken);
        return result.Value;
    }

    private async Task<Result<PostedMovement>> PostLineAsync(
        StockPostingLine line, Guid? reversalOf, Cost? costOverride, PostingContext context, CancellationToken cancellationToken)
    {
        if (!line.Quantity.IsPositive)
        {
            return Error.Validation("STK-4", "Errors.Validation", new Dictionary<string, string[]> { ["Quantity"] = ["Errors.Stock.QuantityPositive"] });
        }

        var isIn = line.Type.IsIn();
        if (isIn && line.UnitCost is null)
        {
            return Error.Validation("STK-7", "Errors.Validation", new Dictionary<string, string[]> { ["UnitCost"] = ["Errors.Required"] });
        }

        var checkedLine = await ValidateAsync(line, context, cancellationToken);
        if (checkedLine.IsFailure)
        {
            return checkedLine.Error;
        }

        var (warehouse, _) = checkedLine.Value;
        var activityId = tenant.ActivityId;

        // 1. Valuation row, locked until commit: it serialises every posting for this warehouse and product.
        var before = await LockValuationAsync(activityId, line.WarehouseId, line.ProductId, cancellationToken);

        // STK-9, checked under the valuation lock: two opening balances posted together would both pass a check made before it.
        if (line.Type == StockMovementType.OpeningBalance
            && await db.Set<StockMovement>().AnyAsync(m => m.WarehouseId == line.WarehouseId && m.ProductId == line.ProductId, cancellationToken))
        {
            return Error.BusinessRule("STK-9", "Errors.Stock.OpeningBalanceTooLate");
        }

        // 2. The balance, in one guarded statement.
        var allowNegative = !isIn && await AllowNegativeAsync(warehouse, context, cancellationToken);
        var delta = isIn ? line.Quantity.Value : -line.Quantity.Value;
        var balance = await ApplyToBalanceAsync(activityId, line, delta, allowNegative, cancellationToken);
        if (balance is null)
        {
            return Error.BusinessRule("STK-10", "Errors.Stock.InsufficientStock");
        }

        // 3. Cost.
        var outcome = isIn
            ? AverageCostCalculator.ApplyIn(before, line.Quantity, line.UnitCost!.Value)
            : AverageCostCalculator.ApplyOut(before, line.Quantity, costOverride);
        await SaveValuationAsync(activityId, line, outcome.After, cancellationToken);

        // 4. The ledger row, saved by the caller's SaveChanges in the same transaction (STK-2).
        var movement = new StockMovement(
            warehouse.BranchId, line.WarehouseId, line.LocationId, line.ProductId, line.Type, line.Quantity,
            outcome.UnitCost, outcome.TotalCost, Quantity.Of(balance.Value.Before), Quantity.Of(balance.Value.After),
            before.AverageCost, outcome.After.AverageCost, line.ReferenceType, line.ReferenceId, line.ReferenceLineId, reversalOf,
            line.DocumentDate, clock.UtcNow.UtcDateTime);
        db.Set<StockMovement>().Add(movement);

        context.Wrote.Add((line.WarehouseId, line.ProductId));
        return new PostedMovement(
            movement.Id, line.WarehouseId, line.ProductId, line.Type, line.Quantity, outcome.UnitCost, outcome.TotalCost,
            movement.BalanceBefore, movement.BalanceAfter);
    }

    /// <summary>MST-3, BRN-6, CNT-2, STK-9: the line must make sense before anything is locked.</summary>
    private async Task<Result<(Warehouse Warehouse, Product Product)>> ValidateAsync(StockPostingLine line, PostingContext context, CancellationToken cancellationToken)
    {
        if (!context.Warehouses.TryGetValue(line.WarehouseId, out var warehouse))
        {
            warehouse = await db.Set<Warehouse>().AsNoTracking().SingleOrDefaultAsync(w => w.Id == line.WarehouseId, cancellationToken);
            if (warehouse is not null)
            {
                context.Warehouses[line.WarehouseId] = warehouse;
            }
        }

        if (warehouse is null)
        {
            return Error.NotFound("WRH-1", "Errors.Warehouses.NotFound");
        }

        if (!warehouse.IsActive)
        {
            return Error.BusinessRule("WRH-3", "Errors.Stock.WarehouseInactive");
        }

        if (warehouse.IsFrozen && !line.IgnoreFreeze)
        {
            return Error.BusinessRule("CNT-2", "Errors.Stock.WarehouseFrozen");
        }

        if (!context.Products.TryGetValue(line.ProductId, out var product))
        {
            product = await db.Set<Product>().AsNoTracking().SingleOrDefaultAsync(p => p.Id == line.ProductId, cancellationToken);
            if (product is not null)
            {
                context.Products[line.ProductId] = product;
            }
        }

        if (product is null)
        {
            return Error.NotFound("MST-3", "Errors.Products.NotFound");
        }

        if (!product.TrackInventory)
        {
            return Error.BusinessRule("MST-3", "Errors.Stock.ProductNotTracked"); // services and non-tracked goods never create stock movements
        }

        if (line.LocationId is { } locationId
            && !await db.Set<WarehouseLocation>().AnyAsync(l => l.Id == locationId && l.WarehouseId == line.WarehouseId && l.Status == RecordStatus.Active, cancellationToken))
        {
            return Error.NotFound("WRH-2", "Errors.Warehouses.LocationNotFound");
        }

        return (warehouse, product);
    }

    /// <summary>STK-11: the warehouse overrides the Activity; using the allowance also needs <c>Inventory.AllowNegative</c>.</summary>
    private async Task<bool> AllowNegativeAsync(Warehouse warehouse, PostingContext context, CancellationToken cancellationToken)
    {
        context.AllowNegative ??= warehouse.AllowNegativeStock
            ?? await db.Set<ActivitySettings>().AsNoTracking().Select(s => s.AllowNegativeStock).SingleOrDefaultAsync(cancellationToken);
        if (context.AllowNegative != true)
        {
            return false;
        }

        context.CallerMayGoNegative ??= (await permissions.GetAccessAsync(cancellationToken))?.Has(Permissions.Inventory.AllowNegative) == true;
        return context.CallerMayGoNegative.Value;
    }

    private async Task<StockValue> LockValuationAsync(Guid activityId, Guid warehouseId, Guid productId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        var actor = user.UserId;

        // Create on first use. Two first-ever postings race on the unique index; the loser's insert fails and it goes on
        // to the locking SELECT, which waits for the winner (same pattern as the document numbers).
        try
        {
            await db.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO [inventory].[StockValuation]
                    ([Id], [ActivityId], [WarehouseId], [ProductId], [Quantity], [TotalValue], [AverageCost], [LastInCost], [CreatedAtUtc], [CreatedBy])
                SELECT NEWID(), @activity, @warehouse, @product, 0, 0, 0, NULL, @now, @actor
                WHERE NOT EXISTS (
                    SELECT 1 FROM [inventory].[StockValuation] WITH (UPDLOCK)
                    WHERE [ActivityId] = @activity AND [WarehouseId] = @warehouse AND [ProductId] = @product)
                """,
                [new SqlParameter("@activity", activityId), new SqlParameter("@warehouse", warehouseId), new SqlParameter("@product", productId),
                 new SqlParameter("@now", now), new SqlParameter("@actor", actor)],
                cancellationToken);
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
        }

        var rows = await db.Database.SqlQueryRaw<ValuationRow>(
                """
                SELECT [Quantity], [TotalValue], [AverageCost], [LastInCost]
                FROM [inventory].[StockValuation] WITH (UPDLOCK, ROWLOCK)
                WHERE [ActivityId] = @activity AND [WarehouseId] = @warehouse AND [ProductId] = @product
                """,
                new SqlParameter("@activity", activityId), new SqlParameter("@warehouse", warehouseId), new SqlParameter("@product", productId))
            .ToListAsync(cancellationToken);

        var row = rows.Single();
        return new StockValue(
            Quantity.Of(row.Quantity), Money.Of(row.TotalValue), Cost.Of(row.AverageCost), row.LastInCost is { } last ? Cost.Of(last) : null);
    }

    private async Task SaveValuationAsync(Guid activityId, StockPostingLine line, StockValue value, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlRawAsync(
            """
            UPDATE [inventory].[StockValuation]
            SET [Quantity] = @qty, [TotalValue] = @value, [AverageCost] = @avg, [LastInCost] = @last, [UpdatedAtUtc] = @now, [UpdatedBy] = @actor
            WHERE [ActivityId] = @activity AND [WarehouseId] = @warehouse AND [ProductId] = @product
            """,
            [Decimal("@qty", value.Quantity.Value, 3), Decimal("@value", value.TotalValue.Amount, 3), Decimal("@avg", value.AverageCost.Value, 6),
             Decimal("@last", value.LastInCost?.Value, 6), new SqlParameter("@now", clock.UtcNow.UtcDateTime), new SqlParameter("@actor", user.UserId),
             new SqlParameter("@activity", activityId), new SqlParameter("@warehouse", line.WarehouseId), new SqlParameter("@product", line.ProductId)],
            cancellationToken);

    public async Task<Result<IReadOnlyList<Guid>>> ReserveAsync(IReadOnlyList<ReservationRequest> requests, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requests);
        RequireTransaction();

        var context = new PostingContext();
        var activityId = tenant.ActivityId;
        var created = new Dictionary<ReservationRequest, StockReservation>();

        foreach (var request in requests.OrderBy(r => r.WarehouseId).ThenBy(r => r.ProductId).ThenBy(r => r.LocationId))
        {
            if (!request.Quantity.IsPositive)
            {
                return Error.Validation("RSV-1", "Errors.Validation", new Dictionary<string, string[]> { ["Quantity"] = ["Errors.Stock.QuantityPositive"] });
            }

            var probe = new StockPostingLine(
                request.WarehouseId, request.ProductId, request.LocationId, StockMovementType.Sale, request.Quantity, null,
                StockReferenceType.Invoice, request.SalesOrderItemId, null, DateOnly.FromDateTime(clock.UtcNow.UtcDateTime), IgnoreFreeze: true);
            var valid = await ValidateAsync(probe, context, cancellationToken);
            if (valid.IsFailure)
            {
                return valid.Error;
            }

            await EnsureBalanceRowAsync(activityId, request.WarehouseId, request.ProductId, request.LocationId, cancellationToken);
            var allowNegative = await AllowNegativeAsync(valid.Value.Warehouse, context, cancellationToken);

            var rows = await db.Database.SqlQueryRaw<BalanceRow>(
                    $"""
                    UPDATE [inventory].[StockBalance] WITH (UPDLOCK, ROWLOCK)
                    SET [ReservedQuantity] = [ReservedQuantity] + @qty, [UpdatedAtUtc] = @now, [UpdatedBy] = @actor
                    OUTPUT inserted.[ReservedQuantity] AS [Value]
                    WHERE [ActivityId] = @activity AND [WarehouseId] = @warehouse AND [ProductId] = @product
                      AND [LocationKey] = ISNULL(@location, '{EmptyGuid}')
                      AND ([ReservedQuantity] + @qty <= [Quantity] OR @allowNegative = 1)
                    """,
                    Decimal("@qty", request.Quantity.Value, 3), new SqlParameter("@now", clock.UtcNow.UtcDateTime), new SqlParameter("@actor", user.UserId),
                    new SqlParameter("@activity", activityId), new SqlParameter("@warehouse", request.WarehouseId), new SqlParameter("@product", request.ProductId),
                    NullableGuid("@location", request.LocationId), new SqlParameter("@allowNegative", allowNegative))
                .ToListAsync(cancellationToken);
            if (rows.Count == 0)
            {
                return Error.BusinessRule("RSV-1", "Errors.Stock.ReservationExceedsStock");
            }

            var reservation = new StockReservation(request.SalesOrderItemId, request.WarehouseId, request.LocationId, request.ProductId, request.Quantity);
            db.Set<StockReservation>().Add(reservation);
            created[request] = reservation;
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result.Success<IReadOnlyList<Guid>>([.. requests.Select(r => created[r].Id)]);
    }

    public async Task<Result> CloseReservationsAsync(IReadOnlyList<Guid> reservationIds, ReservationStatus outcome, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(reservationIds);
        RequireTransaction();
        if (outcome == ReservationStatus.Active)
        {
            throw new ArgumentException("A reservation is closed as Fulfilled or Released.", nameof(outcome));
        }

        var activityId = tenant.ActivityId;
        var open = await db.Set<StockReservation>()
            .Where(r => reservationIds.Contains(r.Id) && r.Status == ReservationStatus.Active)
            .OrderBy(r => r.WarehouseId).ThenBy(r => r.ProductId).ThenBy(r => r.LocationId)
            .ToListAsync(cancellationToken);
        var now = clock.UtcNow.UtcDateTime;

        foreach (var reservation in open)
        {
            var rows = await db.Database.SqlQueryRaw<BalanceRow>(
                    $"""
                    UPDATE [inventory].[StockBalance] WITH (UPDLOCK, ROWLOCK)
                    SET [ReservedQuantity] = [ReservedQuantity] - @qty, [UpdatedAtUtc] = @now, [UpdatedBy] = @actor
                    OUTPUT inserted.[ReservedQuantity] AS [Value]
                    WHERE [ActivityId] = @activity AND [WarehouseId] = @warehouse AND [ProductId] = @product
                      AND [LocationKey] = ISNULL(@location, '{EmptyGuid}') AND [ReservedQuantity] - @qty >= 0
                    """,
                    Decimal("@qty", reservation.Quantity.Value, 3), new SqlParameter("@now", now), new SqlParameter("@actor", user.UserId),
                    new SqlParameter("@activity", activityId), new SqlParameter("@warehouse", reservation.WarehouseId), new SqlParameter("@product", reservation.ProductId),
                    NullableGuid("@location", reservation.LocationId))
                .ToListAsync(cancellationToken);
            if (rows.Count == 0)
            {
                // The hold and the balance disagree: that is drift (R7), not a user error, so it must not pass silently.
                throw new InvalidOperationException($"Reservation {reservation.Id} holds more than the balance's reserved quantity.");
            }

            reservation.Close(outcome, now);
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    /// <summary>Creates the balance row on first use. A first-ever race loses on the unique index and carries on to the locking statement.</summary>
    private async Task EnsureBalanceRowAsync(Guid activityId, Guid warehouseId, Guid productId, Guid? locationId, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        try
        {
            await db.Database.ExecuteSqlRawAsync(
                $"""
                INSERT INTO [inventory].[StockBalance]
                    ([Id], [ActivityId], [WarehouseId], [ProductId], [LocationId], [Quantity], [ReservedQuantity], [LastMovementAtUtc], [CreatedAtUtc], [CreatedBy])
                SELECT NEWID(), @activity, @warehouse, @product, @location, 0, 0, @now, @now, @actor
                WHERE NOT EXISTS (
                    SELECT 1 FROM [inventory].[StockBalance] WITH (UPDLOCK)
                    WHERE [ActivityId] = @activity AND [WarehouseId] = @warehouse AND [ProductId] = @product
                      AND [LocationKey] = ISNULL(@location, '{EmptyGuid}'))
                """,
                [new SqlParameter("@activity", activityId), new SqlParameter("@warehouse", warehouseId), new SqlParameter("@product", productId),
                 NullableGuid("@location", locationId), new SqlParameter("@now", now), new SqlParameter("@actor", user.UserId)],
                cancellationToken);
        }
        catch (SqlException ex) when (ex.Number is 2601 or 2627)
        {
        }
    }

    /// <summary>The balance row, locked until commit, so nothing can change it between this read and the correcting movement.</summary>
    private async Task<decimal> ReadBalanceLockedAsync(Guid activityId, Guid warehouseId, Guid productId, Guid? locationId, CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQueryRaw<BalanceRow>(
                $"""
                SELECT [Quantity] AS [Value]
                FROM [inventory].[StockBalance] WITH (UPDLOCK, ROWLOCK)
                WHERE [ActivityId] = @activity AND [WarehouseId] = @warehouse AND [ProductId] = @product
                  AND [LocationKey] = ISNULL(@location, '{EmptyGuid}')
                """,
                new SqlParameter("@activity", activityId), new SqlParameter("@warehouse", warehouseId), new SqlParameter("@product", productId),
                NullableGuid("@location", locationId))
            .ToListAsync(cancellationToken);
        return rows.Single().Value;
    }

    public async Task<Result<IReadOnlyList<CountOutcome>>> PostCountAsync(IReadOnlyList<StockCountTarget> targets, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(targets);
        RequireTransaction();

        var context = new PostingContext();
        var outcomes = new Dictionary<StockCountTarget, CountOutcome>();
        var activityId = tenant.ActivityId;

        foreach (var target in targets.OrderBy(t => t.WarehouseId).ThenBy(t => t.ProductId).ThenBy(t => t.LocationId))
        {
            if (target.Counted.IsNegative)
            {
                return Error.Validation("CNT-1", "Errors.Validation", new Dictionary<string, string[]> { ["Counted"] = ["Errors.Stock.CountedNegative"] });
            }

            var probe = new StockPostingLine(
                target.WarehouseId, target.ProductId, target.LocationId, StockMovementType.StockCountIn, Quantity.Of(1m), Cost.Zero,
                target.ReferenceType, target.ReferenceId, null, target.DocumentDate, IgnoreFreeze: true);
            var valid = await ValidateAsync(probe, context, cancellationToken);
            if (valid.IsFailure)
            {
                return valid.Error;
            }

            var valuation = await LockValuationAsync(activityId, target.WarehouseId, target.ProductId, cancellationToken);
            await EnsureBalanceRowAsync(activityId, target.WarehouseId, target.ProductId, target.LocationId, cancellationToken);
            var system = Quantity.Of(await ReadBalanceLockedAsync(activityId, target.WarehouseId, target.ProductId, target.LocationId, cancellationToken));
            var difference = target.Counted - system;

            if (difference == Quantity.Zero)
            {
                outcomes[target] = new CountOutcome(target, system, difference, null);
                continue;
            }

            var increase = difference.IsPositive;
            var cost = increase ? (valuation.AverageCost > Cost.Zero ? valuation.AverageCost : valuation.LastInCost ?? Cost.Zero) : (Cost?)null;
            var line = probe with
            {
                Type = increase ? StockMovementType.StockCountIn : StockMovementType.StockCountOut,
                Quantity = increase ? difference : -difference,
                UnitCost = cost,
            };
            var posted = await PostLineAsync(line, reversalOf: null, costOverride: cost, context, cancellationToken);
            if (posted.IsFailure)
            {
                return posted.Error;
            }

            outcomes[target] = new CountOutcome(target, system, difference, posted.Value);
        }

        await db.SaveChangesAsync(cancellationToken);
        return Result.Success<IReadOnlyList<CountOutcome>>([.. targets.Select(t => outcomes[t])]);
    }

    /// <summary>STK-10: the UPDATE itself refuses to go below zero, so two concurrent sales of the last unit cannot both succeed.</summary>
    private async Task<(decimal Before, decimal After)?> ApplyToBalanceAsync(
        Guid activityId, StockPostingLine line, decimal delta, bool allowNegative, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow.UtcDateTime;
        await EnsureBalanceRowAsync(activityId, line.WarehouseId, line.ProductId, line.LocationId, cancellationToken);

        var rows = await db.Database.SqlQueryRaw<BalanceChange>(
                $"""
                UPDATE [inventory].[StockBalance] WITH (UPDLOCK, ROWLOCK)
                SET [Quantity] = [Quantity] + @delta, [LastMovementAtUtc] = @now, [UpdatedAtUtc] = @now, [UpdatedBy] = @actor
                OUTPUT deleted.[Quantity] AS [Before], inserted.[Quantity] AS [After]
                WHERE [ActivityId] = @activity AND [WarehouseId] = @warehouse AND [ProductId] = @product
                  AND [LocationKey] = ISNULL(@location, '{EmptyGuid}')
                  AND ([Quantity] + @delta >= 0 OR @allowNegative = 1)
                """,
                Decimal("@delta", delta, 3), new SqlParameter("@now", now), new SqlParameter("@actor", user.UserId),
                new SqlParameter("@activity", activityId), new SqlParameter("@warehouse", line.WarehouseId), new SqlParameter("@product", line.ProductId),
                NullableGuid("@location", line.LocationId), new SqlParameter("@allowNegative", allowNegative))
            .ToListAsync(cancellationToken);

        return rows.Count == 0 ? null : (rows[0].Before, rows[0].After);
    }

    private void RequireTransaction()
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("Stock must be posted inside the document's transaction (STK-2); none is open.");
        }
    }

    private static SqlParameter Decimal(string name, decimal? value, byte scale) =>
        new(name, System.Data.SqlDbType.Decimal) { Precision = 18, Scale = scale, Value = value is null ? DBNull.Value : value.Value };

    private static SqlParameter NullableGuid(string name, Guid? value) =>
        new(name, System.Data.SqlDbType.UniqueIdentifier) { Value = value is null ? DBNull.Value : value.Value };

    private sealed class PostingContext
    {
        public Dictionary<Guid, Warehouse> Warehouses { get; } = [];

        public Dictionary<Guid, Product> Products { get; } = [];

        public HashSet<(Guid Warehouse, Guid Product)> Wrote { get; } = [];

        public bool? AllowNegative { get; set; }

        public bool? CallerMayGoNegative { get; set; }
    }

    private sealed record ValuationRow(decimal Quantity, decimal TotalValue, decimal AverageCost, decimal? LastInCost);

    private sealed record BalanceChange(decimal Before, decimal After);

    private sealed record BalanceRow(decimal Value);
}
