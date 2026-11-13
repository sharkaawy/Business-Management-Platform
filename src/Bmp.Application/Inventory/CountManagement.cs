using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Querying;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Inventory;
using Bmp.Domain.Numbering;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Inventory;

public sealed record ListCountsQuery(StockCountStatus? Status = null, PageRequest? Page = null) : IQuery<Result<IReadOnlyList<CountSummary>>>;

public sealed record GetCountQuery(Guid Id) : IQuery<Result<CountView>>;

public sealed record CountSummary(Guid Id, string Number, Guid WarehouseId, string WarehouseName, StockCountMode Mode, StockCountStatus Status, DateTime? StartedAtUtc, int Lines, int Counted);

public sealed record CountView(
    Guid Id, string Number, Guid WarehouseId, string WarehouseName, StockCountMode Mode, StockCountStatus Status, DateTime? StartedAtUtc,
    DateTime? SubmittedAtUtc, DateTime? ApprovedAtUtc, Guid? AdjustmentId, IReadOnlyList<CountLineView> Lines);

/// <summary>All quantities are in the base unit.</summary>
public sealed record CountLineView(
    Guid ProductId, string ProductName, string? Sku, Guid? LocationId, decimal SystemAtStart, decimal? Counted, decimal? SystemAtApproval, decimal? FinalDifference);

public sealed record CountedLine(Guid ProductId, Guid? LocationId, decimal Counted);

/// <summary>CNT-4: one open count per warehouse. The mode (recompute or freeze) is the Activity setting at this moment.</summary>
public sealed record CreateCountCommand(Guid WarehouseId) : ICommand<Result<Guid>>;

/// <summary>CNT-1: takes the snapshot of every balance in the warehouse. In Freeze mode the warehouse stops moving stock until the count ends.</summary>
public sealed record StartCountCommand(Guid Id) : ICommand<Result>;

public sealed record RecordCountCommand(Guid Id, IReadOnlyList<CountedLine> Lines) : ICommand<Result>;

public sealed record SubmitCountCommand(Guid Id) : ICommand<Result>;

/// <summary>CNT-2 / CNT-3: recomputes the differences against the live balances, posts the corrections and records them in an adjustment.</summary>
public sealed record ApproveCountCommand(Guid Id) : ICommand<Result>;

public sealed record CancelCountCommand(Guid Id) : ICommand<Result>;

[RequiresPermission(Permissions.Inventory.View)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class ListCountsHandler(IAppDbContext db) : IHandler<ListCountsQuery, Result<IReadOnlyList<CountSummary>>>
{
    public async Task<Result<IReadOnlyList<CountSummary>>> HandleAsync(ListCountsQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var status = request.Status;
        var names = await db.Set<Warehouse>().AsNoTracking().ToDictionaryAsync(w => w.Id, w => w.Name, cancellationToken);
        var rows = await db.Set<StockCount>().AsNoTracking()
            .Where(c => status == null || c.Status == status)
            .OrderByDescending(c => c.CreatedAtUtc).ThenByDescending(c => c.Id)
            .SliceAsync(
                c => new { c.Id, c.Number, c.WarehouseId, c.Mode, c.Status, c.StartedAtUtc, Lines = c.Items.Count, Counted = c.Items.Count(i => i.CountedQuantity != null) },
                request.Page, cancellationToken);
        return Result.Success(rows.Map(c => new CountSummary(c.Id, c.Number, c.WarehouseId, names.GetValueOrDefault(c.WarehouseId, string.Empty), c.Mode, c.Status, c.StartedAtUtc, c.Lines, c.Counted)));
    }
}

[RequiresPermission(Permissions.Inventory.View)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class GetCountHandler(IAppDbContext db) : IHandler<GetCountQuery, Result<CountView>>
{
    public async Task<Result<CountView>> HandleAsync(GetCountQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var count = await db.Set<StockCount>().AsNoTracking().Include(c => c.Items).SingleOrDefaultAsync(c => c.Id == request.Id, cancellationToken);
        if (count is null)
        {
            return Error.NotFound("CNT-1", "Errors.Counts.NotFound");
        }

        var warehouse = await db.Set<Warehouse>().AsNoTracking().Where(w => w.Id == count.WarehouseId).Select(w => w.Name).SingleAsync(cancellationToken);
        var productIds = count.Items.Select(i => i.ProductId).ToList();
        var products = await db.Set<Product>().AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => new { p.Name, p.Sku }, cancellationToken);

        return new CountView(
            count.Id, count.Number, count.WarehouseId, warehouse, count.Mode, count.Status, count.StartedAtUtc, count.SubmittedAtUtc, count.ApprovedAtUtc,
            count.AdjustmentId,
            [.. count.Items.OrderBy(i => products[i.ProductId].Name).ThenBy(i => i.LocationId).Select(i => new CountLineView(
                i.ProductId, products[i.ProductId].Name, products[i.ProductId].Sku, i.LocationId, i.SystemQuantityAtStart.Value, i.CountedQuantity?.Value,
                i.SystemQuantityAtApproval?.Value, i.FinalDifference?.Value))]);
    }
}

[RequiresPermission(Permissions.Inventory.Count)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class CreateCountHandler(IAppDbContext db, IBranchAccess branches, IDocumentNumbers numbers, IAuditWriter audit) : IHandler<CreateCountCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreateCountCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var warehouse = await AdjustmentRules.OpenWarehouseAsync(db, branches, request.WarehouseId, cancellationToken);
        if (warehouse.IsFailure)
        {
            return warehouse.Error;
        }

        if (await db.Set<StockCount>().AnyAsync(
                c => c.WarehouseId == request.WarehouseId && (c.Status == StockCountStatus.Draft || c.Status == StockCountStatus.InProgress || c.Status == StockCountStatus.Submitted),
                cancellationToken))
        {
            return Error.Conflict("CNT-4", "Errors.Counts.AlreadyOpen");
        }

        var mode = await db.Set<ActivitySettings>().AsNoTracking().Select(s => s.StockCountMode).SingleOrDefaultAsync(cancellationToken);
        var number = await numbers.NextAsync(DocumentType.Count, branchId: null, cancellationToken: cancellationToken);
        var count = StockCount.Create(number, warehouse.Value.BranchId, warehouse.Value.Id, mode);

        db.Set<StockCount>().Add(count);
        audit.Record("StockCount.Created", nameof(StockCount), count.Id.ToString(), newValues: new { number, request.WarehouseId, mode });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            return Error.Conflict("CNT-4", "Errors.Counts.AlreadyOpen"); // lost the race for the one open count (R9b): the filtered unique index is the guarantee
        }

        return count.Id;
    }
}

[RequiresPermission(Permissions.Inventory.Count)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class StartCountHandler(IAppDbContext db, IClock clock, IBranchAccess branches, IAuditWriter audit) : IHandler<StartCountCommand, Result>
{
    public async Task<Result> HandleAsync(StartCountCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var count = await db.Set<StockCount>().Include(c => c.Items).SingleOrDefaultAsync(c => c.Id == request.Id, cancellationToken);
        if (count is null)
        {
            return Error.NotFound("CNT-1", "Errors.Counts.NotFound");
        }

        if (!await branches.CanAccessAsync(count.BranchId, cancellationToken))
        {
            return Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
        }

        // CNT-1: every balance in the warehouse, as it is now. A product with no row yet can still be added when it is counted.
        var rows = await db.Set<StockBalance>().AsNoTracking().Where(b => b.WarehouseId == count.WarehouseId)
            .Select(b => new { b.ProductId, b.LocationId, b.Quantity })
            .ToListAsync(cancellationToken);
        var started = count.Start([.. rows.Select(r => new CountSnapshotLine(r.ProductId, r.LocationId, r.Quantity))], clock.UtcNow.UtcDateTime);
        if (started.IsFailure)
        {
            return started;
        }

        if (count.Mode == StockCountMode.Freeze)
        {
            var warehouse = await db.Set<Warehouse>().SingleAsync(w => w.Id == count.WarehouseId, cancellationToken);
            warehouse.Freeze();
        }

        audit.Record("StockCount.Started", nameof(StockCount), count.Id.ToString(), newValues: new { Lines = rows.Count, count.Mode });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Inventory.Count)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class RecordCountHandler(IAppDbContext db, IAuditWriter audit) : IHandler<RecordCountCommand, Result>
{
    public async Task<Result> HandleAsync(RecordCountCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var count = await db.Set<StockCount>().Include(c => c.Items).SingleOrDefaultAsync(c => c.Id == request.Id, cancellationToken);
        if (count is null)
        {
            return Error.NotFound("CNT-1", "Errors.Counts.NotFound");
        }

        if (request.Lines is null || request.Lines.Count == 0 || request.Lines.GroupBy(l => (l.ProductId, l.LocationId)).Any(g => g.Count() > 1))
        {
            return Error.Validation("CNT-1", "Errors.Validation", new Dictionary<string, string[]> { ["Lines"] = ["Errors.Counts.LinesInvalid"] });
        }

        // Only products that exist and track stock can be counted (MST-3); a snapshot line already proves it.
        var known = count.Items.Select(i => i.ProductId).ToHashSet();
        var newIds = request.Lines.Select(l => l.ProductId).Where(id => !known.Contains(id)).Distinct().ToList();
        if (newIds.Count > 0)
        {
            var tracked = await db.Set<Product>().AsNoTracking().Where(p => newIds.Contains(p.Id) && p.TrackInventory).Select(p => p.Id).ToListAsync(cancellationToken);
            if (tracked.Count != newIds.Count)
            {
                return Error.BusinessRule("MST-3", "Errors.Stock.ProductNotTracked");
            }
        }

        foreach (var line in request.Lines)
        {
            var recorded = count.Record(line.ProductId, line.LocationId, line.Counted);
            if (recorded.IsFailure)
            {
                return recorded;
            }
        }

        audit.Record("StockCount.Recorded", nameof(StockCount), count.Id.ToString(), newValues: new { Lines = request.Lines.Count });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Inventory.Count)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class SubmitCountHandler(IAppDbContext db, IClock clock, IAuditWriter audit) : IHandler<SubmitCountCommand, Result>
{
    public async Task<Result> HandleAsync(SubmitCountCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var count = await db.Set<StockCount>().Include(c => c.Items).SingleOrDefaultAsync(c => c.Id == request.Id, cancellationToken);
        if (count is null)
        {
            return Error.NotFound("CNT-1", "Errors.Counts.NotFound");
        }

        var submitted = count.Submit(clock.UtcNow.UtcDateTime);
        if (submitted.IsFailure)
        {
            return submitted;
        }

        audit.Record("StockCount.Submitted", nameof(StockCount), count.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Inventory.Approve)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class ApproveCountHandler(
    IAppDbContext db, ICurrentUser user, IClock clock, ITenantContext tenant, IBranchAccess branches, IDocumentNumbers numbers,
    IStockPostingService stock, IAuditWriter audit) : IHandler<ApproveCountCommand, Result>
{
    public async Task<Result> HandleAsync(ApproveCountCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var count = await db.Set<StockCount>().Include(c => c.Items).SingleOrDefaultAsync(c => c.Id == request.Id, cancellationToken);
        if (count is null)
        {
            return Error.NotFound("CNT-1", "Errors.Counts.NotFound");
        }

        if (!await branches.CanAccessAsync(count.BranchId, cancellationToken))
        {
            return Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
        }

        var allowed = count.CanApprove(user.UserId, count.CreatedBy, await InventorySupport.AllowSelfApprovalAsync(db, cancellationToken));
        if (allowed.IsFailure)
        {
            return allowed;
        }

        var date = await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        var counted = count.Items.Where(i => i.CountedQuantity is not null).OrderBy(i => i.ProductId).ThenBy(i => i.LocationId).ToList();

        // CNT-2: the difference is taken against the live balance, read under the row lock the correction is posted under.
        var posted = await stock.PostCountAsync(
            [.. counted.Select(i => new StockCountTarget(count.WarehouseId, i.ProductId, i.LocationId, i.CountedQuantity!.Value, StockReferenceType.StockCount, count.Id, date))],
            cancellationToken);
        if (posted.IsFailure)
        {
            return posted.Error;
        }

        var outcomes = posted.Value;
        var now = clock.UtcNow.UtcDateTime;
        var adjustmentId = await RecordAdjustmentAsync(count, outcomes, numbers, now, cancellationToken);

        count.Complete(
            user.UserId, now,
            [.. outcomes.Select(o => new CountApprovalLine(o.Target.ProductId, o.Target.LocationId, o.SystemQuantity, o.Difference))],
            adjustmentId);

        if (count.Mode == StockCountMode.Freeze)
        {
            (await db.Set<Warehouse>().SingleAsync(w => w.Id == count.WarehouseId, cancellationToken)).Unfreeze();
        }

        audit.Record("StockCount.Approved", nameof(StockCount), count.Id.ToString(),
            newValues: new { count.Number, Differences = outcomes.Count(o => o.Movement is not null) });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    /// <summary>CNT-3: the result is also written as a posted Count adjustment, so it appears with the other adjustments. Null when nothing differed.</summary>
    private async Task<Guid?> RecordAdjustmentAsync(
        StockCount count, IReadOnlyList<CountOutcome> outcomes, IDocumentNumbers numbers, DateTime now, CancellationToken cancellationToken)
    {
        var differences = outcomes.Where(o => o.Movement is not null).ToList();
        if (differences.Count == 0)
        {
            return null;
        }

        var productIds = differences.Select(o => o.Target.ProductId).Distinct().ToList();
        var baseUnits = await db.Set<Product>().AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.BaseUnitId, cancellationToken);
        var lines = differences.Select(o => new AdjustmentLineInput(
            o.Target.ProductId, o.Target.LocationId, baseUnits[o.Target.ProductId], 1m, o.Difference.Value,
            o.Difference.IsPositive ? o.Movement!.UnitCost.Value : null, null)).ToList();

        var number = await numbers.NextAsync(DocumentType.Adjustment, branchId: null, cancellationToken: cancellationToken);
        var adjustment = StockAdjustment.Create(number, count.BranchId, count.WarehouseId, AdjustmentKind.Count, AdjustmentReason.Count, $"Count {count.Number}", lines, count.Id).Value;
        adjustment.MarkPosted(now);
        db.Set<StockAdjustment>().Add(adjustment);
        await db.SaveChangesAsync(cancellationToken);
        return adjustment.Id;
    }
}

[RequiresPermission(Permissions.Inventory.Count)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class CancelCountHandler(IAppDbContext db, IAuditWriter audit) : IHandler<CancelCountCommand, Result>
{
    public async Task<Result> HandleAsync(CancelCountCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var count = await db.Set<StockCount>().SingleOrDefaultAsync(c => c.Id == request.Id, cancellationToken);
        if (count is null)
        {
            return Error.NotFound("CNT-1", "Errors.Counts.NotFound");
        }

        var wasFrozen = count.Mode == StockCountMode.Freeze && count.Status is StockCountStatus.InProgress or StockCountStatus.Submitted;
        var cancelled = count.Cancel();
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        if (wasFrozen)
        {
            (await db.Set<Warehouse>().SingleAsync(w => w.Id == count.WarehouseId, cancellationToken)).Unfreeze();
        }

        audit.Record("StockCount.Cancelled", nameof(StockCount), count.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
