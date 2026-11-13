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

public sealed record ListAdjustmentsQuery(AdjustmentStatus? Status = null, PageRequest? Page = null) : IQuery<Result<IReadOnlyList<AdjustmentSummary>>>;

public sealed record GetAdjustmentQuery(Guid Id) : IQuery<Result<AdjustmentView>>;

public sealed record AdjustmentSummary(
    Guid Id, string Number, Guid WarehouseId, string WarehouseName, AdjustmentKind Kind, AdjustmentReason Reason, AdjustmentStatus Status,
    DateTime CreatedAtUtc, int Lines);

public sealed record AdjustmentView(
    Guid Id, string Number, Guid WarehouseId, string WarehouseName, AdjustmentKind Kind, AdjustmentReason Reason, string? ReasonNote,
    AdjustmentStatus Status, Guid CreatedBy, DateTime CreatedAtUtc, DateTime? SubmittedAtUtc, DateTime? ApprovedAtUtc, Guid? ApprovedBy,
    string? RejectedReason, DateTime? PostedAtUtc, IReadOnlyList<AdjustmentLineView> Lines);

/// <summary><c>UnitCost</c> is null without <c>Inventory.ViewValuation</c> (P-4).</summary>
public sealed record AdjustmentLineView(
    int LineNo, Guid ProductId, string ProductName, Guid? LocationId, Guid UnitId, string UnitCode, decimal Quantity, decimal BaseQuantity,
    decimal? UnitCost, string? Notes);

/// <summary>ADJ-1: creates a Draft. Lines carry a signed quantity in the chosen unit; an increase needs a cost (STK-7).</summary>
public sealed record CreateAdjustmentCommand(Guid WarehouseId, AdjustmentReason Reason, string? ReasonNote, IReadOnlyList<StockLineInput> Lines)
    : ICommand<Result<Guid>>;

public sealed record ReviseAdjustmentCommand(Guid Id, AdjustmentReason Reason, string? ReasonNote, IReadOnlyList<StockLineInput> Lines) : ICommand<Result>;

public sealed record SubmitAdjustmentCommand(Guid Id) : ICommand<Result>;

/// <summary>ADJ-2 / ADJ-3: approves and posts the movements in one transaction.</summary>
public sealed record ApproveAdjustmentCommand(Guid Id) : ICommand<Result>;

public sealed record RejectAdjustmentCommand(Guid Id, string? Reason) : ICommand<Result>;

/// <summary>STK-9: opening stock for a warehouse. Needs <c>Inventory.OpeningBalance</c> and posts at once; the permission is the control.</summary>
public sealed record PostOpeningBalanceCommand(Guid WarehouseId, IReadOnlyList<StockLineInput> Lines) : ICommand<Result<Guid>>;

internal static class AdjustmentRules
{
    public static async Task<Result<IReadOnlyList<AdjustmentLineInput>>> ToLinesAsync(
        IAppDbContext db, IReadOnlyList<StockLineInput> lines, CancellationToken cancellationToken)
    {
        if (lines is null || lines.Count == 0)
        {
            return Error.Validation("ADJ-1", "Errors.Validation", new Dictionary<string, string[]> { ["Lines"] = ["Errors.Adjustments.NoLines"] });
        }

        var factors = await InventorySupport.ResolveFactorsAsync(db, lines, cancellationToken);
        if (factors.IsFailure)
        {
            return factors.Error;
        }

        return Result.Success<IReadOnlyList<AdjustmentLineInput>>(
            [.. lines.Select(l => new AdjustmentLineInput(l.ProductId, l.LocationId, l.UnitId, factors.Value[(l.ProductId, l.UnitId)], l.Quantity, l.UnitCost, l.Notes))]);
    }

    /// <summary>The warehouse must exist, be active, and sit in a branch the member may use (TRF-1, BRN-3).</summary>
    public static async Task<Result<Warehouse>> OpenWarehouseAsync(IAppDbContext db, IBranchAccess branches, Guid warehouseId, CancellationToken cancellationToken)
    {
        var warehouse = await db.Set<Warehouse>().AsNoTracking().SingleOrDefaultAsync(w => w.Id == warehouseId, cancellationToken);
        if (warehouse is null)
        {
            return Error.NotFound("WRH-1", "Errors.Warehouses.NotFound");
        }

        if (!warehouse.IsActive)
        {
            return Error.BusinessRule("WRH-3", "Errors.Stock.WarehouseInactive");
        }

        return await branches.CanAccessAsync(warehouse.BranchId, cancellationToken)
            ? warehouse
            : Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
    }

    /// <summary>The movements an adjustment produces: an increase is Stock In at its cost, a decrease Stock Out at the average (ADJ-3).</summary>
    public static IReadOnlyList<StockPostingLine> ToPostingLines(StockAdjustment adjustment, DateOnly date)
    {
        var (increase, decrease) = adjustment.Kind switch
        {
            AdjustmentKind.OpeningBalance => (StockMovementType.OpeningBalance, StockMovementType.AdjustmentOut),
            AdjustmentKind.Count => (StockMovementType.StockCountIn, StockMovementType.StockCountOut),
            _ => (StockMovementType.AdjustmentIn, StockMovementType.AdjustmentOut),
        };

        return
        [
            .. adjustment.Items.OrderBy(i => i.LineNo).Select(i => new StockPostingLine(
                adjustment.WarehouseId, i.ProductId, i.LocationId,
                i.BaseQuantityDifference.IsPositive ? increase : decrease,
                i.BaseQuantityDifference.IsNegative ? -i.BaseQuantityDifference : i.BaseQuantityDifference,
                i.BaseQuantityDifference.IsPositive ? i.UnitCost : null,
                StockReferenceType.StockAdjustment, adjustment.Id, i.Id, date,
                IgnoreFreeze: adjustment.Kind == AdjustmentKind.Count)),
        ];
    }
}

[RequiresPermission(Permissions.Inventory.View)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class ListAdjustmentsHandler(IAppDbContext db) : IHandler<ListAdjustmentsQuery, Result<IReadOnlyList<AdjustmentSummary>>>
{
    public async Task<Result<IReadOnlyList<AdjustmentSummary>>> HandleAsync(ListAdjustmentsQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var status = request.Status;
        var rows = await (
            from a in db.Set<StockAdjustment>().AsNoTracking()
            join w in db.Set<Warehouse>().AsNoTracking() on a.WarehouseId equals w.Id
            where status == null || a.Status == status
            select new { a, w })
            .OrderByDescending(x => x.a.CreatedAtUtc).ThenByDescending(x => x.a.Id)
            .SliceAsync(
                x => new AdjustmentSummary(x.a.Id, x.a.Number, x.a.WarehouseId, x.w.Name, x.a.Kind, x.a.Reason, x.a.Status, x.a.CreatedAtUtc, x.a.Items.Count),
                request.Page, cancellationToken);
        return Result.Success(rows.Map(r => r));
    }
}

[RequiresPermission(Permissions.Inventory.View)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class GetAdjustmentHandler(IAppDbContext db, IPermissionService permissions) : IHandler<GetAdjustmentQuery, Result<AdjustmentView>>
{
    public async Task<Result<AdjustmentView>> HandleAsync(GetAdjustmentQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var adjustment = await db.Set<StockAdjustment>().AsNoTracking().Include(a => a.Items).SingleOrDefaultAsync(a => a.Id == request.Id, cancellationToken);
        if (adjustment is null)
        {
            return Error.NotFound("ADJ-1", "Errors.Adjustments.NotFound");
        }

        var warehouse = await db.Set<Warehouse>().AsNoTracking().Where(w => w.Id == adjustment.WarehouseId).Select(w => w.Name).SingleAsync(cancellationToken);
        var productIds = adjustment.Items.Select(i => i.ProductId).ToList();
        var products = await db.Set<Product>().AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);
        var units = await db.Set<Unit>().AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Code, cancellationToken);
        var seeCost = await InventorySupport.CanSeeCostAsync(permissions, cancellationToken);

        return new AdjustmentView(
            adjustment.Id, adjustment.Number, adjustment.WarehouseId, warehouse, adjustment.Kind, adjustment.Reason, adjustment.ReasonNote,
            adjustment.Status, adjustment.CreatedBy, adjustment.CreatedAtUtc, adjustment.SubmittedAtUtc, adjustment.ApprovedAtUtc, adjustment.ApprovedBy,
            adjustment.RejectedReason, adjustment.PostedAtUtc,
            [.. adjustment.Items.OrderBy(i => i.LineNo).Select(i => new AdjustmentLineView(
                i.LineNo, i.ProductId, products.GetValueOrDefault(i.ProductId, string.Empty), i.LocationId, i.UnitId, units.GetValueOrDefault(i.UnitId, string.Empty),
                i.QuantityDifference.Value, i.BaseQuantityDifference.Value, seeCost ? i.UnitCost?.Value : null, i.Notes))]);
    }
}

[RequiresPermission(Permissions.Inventory.Adjust)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class CreateAdjustmentHandler(IAppDbContext db, IBranchAccess branches, IDocumentNumbers numbers, IAuditWriter audit)
    : IHandler<CreateAdjustmentCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreateAdjustmentCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var warehouse = await AdjustmentRules.OpenWarehouseAsync(db, branches, request.WarehouseId, cancellationToken);
        if (warehouse.IsFailure)
        {
            return warehouse.Error;
        }

        var lines = await AdjustmentRules.ToLinesAsync(db, request.Lines, cancellationToken);
        if (lines.IsFailure)
        {
            return lines.Error;
        }

        var number = await numbers.NextAsync(DocumentType.Adjustment, branchId: null, cancellationToken: cancellationToken);
        var created = StockAdjustment.Create(number, warehouse.Value.BranchId, warehouse.Value.Id, AdjustmentKind.Adjustment, request.Reason, request.ReasonNote, lines.Value);
        if (created.IsFailure)
        {
            return created.Error;
        }

        db.Set<StockAdjustment>().Add(created.Value);
        audit.Record("StockAdjustment.Created", nameof(StockAdjustment), created.Value.Id.ToString(), newValues: new { number, request.WarehouseId, request.Reason });
        await db.SaveChangesAsync(cancellationToken);
        return created.Value.Id;
    }
}

[RequiresPermission(Permissions.Inventory.Adjust)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class ReviseAdjustmentHandler(IAppDbContext db, IAuditWriter audit) : IHandler<ReviseAdjustmentCommand, Result>
{
    public async Task<Result> HandleAsync(ReviseAdjustmentCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var adjustment = await db.Set<StockAdjustment>().Include(a => a.Items).SingleOrDefaultAsync(a => a.Id == request.Id, cancellationToken);
        if (adjustment is null)
        {
            return Error.NotFound("ADJ-1", "Errors.Adjustments.NotFound");
        }

        var lines = await AdjustmentRules.ToLinesAsync(db, request.Lines, cancellationToken);
        if (lines.IsFailure)
        {
            return lines.Error;
        }

        var revised = adjustment.Revise(request.Reason, request.ReasonNote, lines.Value);
        if (revised.IsFailure)
        {
            return revised;
        }

        audit.Record("StockAdjustment.Revised", nameof(StockAdjustment), adjustment.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Inventory.Adjust)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class SubmitAdjustmentHandler(IAppDbContext db, ICurrentUser user, IClock clock, IAuditWriter audit) : IHandler<SubmitAdjustmentCommand, Result>
{
    public async Task<Result> HandleAsync(SubmitAdjustmentCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var adjustment = await db.Set<StockAdjustment>().Include(a => a.Items).SingleOrDefaultAsync(a => a.Id == request.Id, cancellationToken);
        if (adjustment is null)
        {
            return Error.NotFound("ADJ-1", "Errors.Adjustments.NotFound");
        }

        var submitted = adjustment.Submit(user.UserId, clock.UtcNow.UtcDateTime);
        if (submitted.IsFailure)
        {
            return submitted;
        }

        audit.Record("StockAdjustment.Submitted", nameof(StockAdjustment), adjustment.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Inventory.Approve)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class ApproveAdjustmentHandler(
    IAppDbContext db, ICurrentUser user, IClock clock, ITenantContext tenant, IBranchAccess branches, IStockPostingService stock, IAuditWriter audit)
    : IHandler<ApproveAdjustmentCommand, Result>
{
    public async Task<Result> HandleAsync(ApproveAdjustmentCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var adjustment = await db.Set<StockAdjustment>().Include(a => a.Items).SingleOrDefaultAsync(a => a.Id == request.Id, cancellationToken);
        if (adjustment is null)
        {
            return Error.NotFound("ADJ-1", "Errors.Adjustments.NotFound");
        }

        if (!await branches.CanAccessAsync(adjustment.BranchId, cancellationToken))
        {
            return Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
        }

        var now = clock.UtcNow.UtcDateTime;
        var approved = adjustment.Approve(user.UserId, adjustment.CreatedBy, await InventorySupport.AllowSelfApprovalAsync(db, cancellationToken), now);
        if (approved.IsFailure)
        {
            return approved;
        }

        var date = await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        var posted = await stock.PostAsync(AdjustmentRules.ToPostingLines(adjustment, date), cancellationToken);
        if (posted.IsFailure)
        {
            return posted.Error; // the pipeline rolls the approval back with the failed posting
        }

        adjustment.MarkPosted(now);
        audit.Record("StockAdjustment.Approved", nameof(StockAdjustment), adjustment.Id.ToString(), newValues: new { adjustment.Number, Movements = posted.Value.Count });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Inventory.Approve)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class RejectAdjustmentHandler(IAppDbContext db, ICurrentUser user, IClock clock, IAuditWriter audit) : IHandler<RejectAdjustmentCommand, Result>
{
    public async Task<Result> HandleAsync(RejectAdjustmentCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var adjustment = await db.Set<StockAdjustment>().Include(a => a.Items).SingleOrDefaultAsync(a => a.Id == request.Id, cancellationToken);
        if (adjustment is null)
        {
            return Error.NotFound("ADJ-1", "Errors.Adjustments.NotFound");
        }

        var rejected = adjustment.Reject(user.UserId, request.Reason, clock.UtcNow.UtcDateTime);
        if (rejected.IsFailure)
        {
            return rejected;
        }

        audit.Record("StockAdjustment.Rejected", nameof(StockAdjustment), adjustment.Id.ToString(), newValues: new { request.Reason });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Inventory.OpeningBalance)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class PostOpeningBalanceHandler(
    IAppDbContext db, IBranchAccess branches, IDocumentNumbers numbers, IStockPostingService stock, ITenantContext tenant, IClock clock, IAuditWriter audit)
    : IHandler<PostOpeningBalanceCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(PostOpeningBalanceCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var warehouse = await AdjustmentRules.OpenWarehouseAsync(db, branches, request.WarehouseId, cancellationToken);
        if (warehouse.IsFailure)
        {
            return warehouse.Error;
        }

        var lines = await AdjustmentRules.ToLinesAsync(db, request.Lines, cancellationToken);
        if (lines.IsFailure)
        {
            return lines.Error;
        }

        var number = await numbers.NextAsync(DocumentType.Adjustment, branchId: null, cancellationToken: cancellationToken);
        var created = StockAdjustment.Create(number, warehouse.Value.BranchId, warehouse.Value.Id, AdjustmentKind.OpeningBalance, AdjustmentReason.Opening, null, lines.Value);
        if (created.IsFailure)
        {
            return created.Error;
        }

        var adjustment = created.Value;
        db.Set<StockAdjustment>().Add(adjustment);
        await db.SaveChangesAsync(cancellationToken); // the ids the movements point at

        var date = await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        var posted = await stock.PostAsync(AdjustmentRules.ToPostingLines(adjustment, date), cancellationToken);
        if (posted.IsFailure)
        {
            return posted.Error;
        }

        adjustment.MarkPosted(clock.UtcNow.UtcDateTime);
        audit.Record("StockAdjustment.OpeningBalancePosted", nameof(StockAdjustment), adjustment.Id.ToString(), newValues: new { number, Lines = request.Lines.Count });
        await db.SaveChangesAsync(cancellationToken);
        return adjustment.Id;
    }
}
