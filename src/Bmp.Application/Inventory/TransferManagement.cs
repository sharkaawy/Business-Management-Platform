using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Inventory;
using Bmp.Domain.Numbering;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Inventory;

public sealed record TransferLine(Guid ProductId, Guid UnitId, decimal Quantity, Guid? SourceLocationId, Guid? DestinationLocationId);

public sealed record ListTransfersQuery(TransferStatus? Status = null) : IQuery<Result<IReadOnlyList<TransferSummary>>>;

public sealed record GetTransferQuery(Guid Id) : IQuery<Result<TransferView>>;

public sealed record TransferSummary(
    Guid Id, string Number, string SourceName, string DestinationName, TransferStatus Status, DateOnly TransferDate, int Lines);

public sealed record TransferView(
    Guid Id, string Number, Guid SourceWarehouseId, string SourceName, Guid DestinationWarehouseId, string DestinationName, TransferStatus Status,
    DateOnly TransferDate, string? Notes, Guid? ReversalOfTransferId, Guid CreatedBy, Guid? ApprovedBy, DateTime? PostedAtUtc,
    IReadOnlyList<TransferLineView> Lines);

/// <summary><c>UnitCost</c> is null without <c>Inventory.ViewValuation</c> (P-4).</summary>
public sealed record TransferLineView(
    int LineNo, Guid ProductId, string ProductName, Guid UnitId, string UnitCode, decimal Quantity, decimal BaseQuantity,
    Guid? SourceLocationId, Guid? DestinationLocationId, decimal? UnitCost);

/// <summary>TRF-1: source and destination differ and the member works in the source branch. <c>Date</c> defaults to today.</summary>
public sealed record CreateTransferCommand(Guid SourceWarehouseId, Guid DestinationWarehouseId, DateOnly? Date, string? Notes, IReadOnlyList<TransferLine> Lines)
    : ICommand<Result<Guid>>;

public sealed record ReviseTransferCommand(Guid Id, DateOnly Date, string? Notes, IReadOnlyList<TransferLine> Lines) : ICommand<Result>;

public sealed record ApproveTransferCommand(Guid Id) : ICommand<Result>;

/// <summary>TRF-2: posts the TransferOut and TransferIn movements in one transaction.</summary>
public sealed record PostTransferCommand(Guid Id) : ICommand<Result>;

public sealed record CancelTransferCommand(Guid Id) : ICommand<Result>;

/// <summary>TRF-4: a mistaken Posted transfer is undone by a new Draft transfer that moves the same stock back.</summary>
public sealed record ReverseTransferCommand(Guid Id) : ICommand<Result<Guid>>;

internal static class TransferRules
{
    public static async Task<Result<IReadOnlyList<TransferLineInput>>> ToLinesAsync(
        IAppDbContext db, IReadOnlyList<TransferLine> lines, CancellationToken cancellationToken)
    {
        if (lines is null || lines.Count == 0)
        {
            return Error.Validation("TRF-1", "Errors.Validation", new Dictionary<string, string[]> { ["Lines"] = ["Errors.Transfers.NoLines"] });
        }

        var factors = await InventorySupport.ResolveFactorsAsync(
            db, lines.Select(l => new StockLineInput(l.ProductId, null, l.UnitId, l.Quantity, null, null)), cancellationToken);
        if (factors.IsFailure)
        {
            return factors.Error;
        }

        return Result.Success<IReadOnlyList<TransferLineInput>>(
            [.. lines.Select(l => new TransferLineInput(l.ProductId, l.UnitId, factors.Value[(l.ProductId, l.UnitId)], l.Quantity, l.SourceLocationId, l.DestinationLocationId))]);
    }

    public static async Task<Result<(Warehouse Source, Warehouse Destination)>> OpenWarehousesAsync(
        IAppDbContext db, IBranchAccess branches, Guid sourceId, Guid destinationId, CancellationToken cancellationToken)
    {
        var source = await AdjustmentRules.OpenWarehouseAsync(db, branches, sourceId, cancellationToken);
        if (source.IsFailure)
        {
            return source.Error;
        }

        var destination = await db.Set<Warehouse>().AsNoTracking().SingleOrDefaultAsync(w => w.Id == destinationId, cancellationToken);
        if (destination is null)
        {
            return Error.NotFound("WRH-1", "Errors.Warehouses.NotFound");
        }

        return destination.IsActive ? (source.Value, destination) : Error.BusinessRule("WRH-3", "Errors.Stock.WarehouseInactive");
    }
}

[RequiresPermission(Permissions.Inventory.View)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class ListTransfersHandler(IAppDbContext db) : IHandler<ListTransfersQuery, Result<IReadOnlyList<TransferSummary>>>
{
    public async Task<Result<IReadOnlyList<TransferSummary>>> HandleAsync(ListTransfersQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var status = request.Status;
        var names = await db.Set<Warehouse>().AsNoTracking().ToDictionaryAsync(w => w.Id, w => w.Name, cancellationToken);
        var rows = await db.Set<StockTransfer>().AsNoTracking()
            .Where(t => status == null || t.Status == status)
            .OrderByDescending(t => t.CreatedAtUtc)
            .Select(t => new { t.Id, t.Number, t.SourceWarehouseId, t.DestinationWarehouseId, t.Status, t.TransferDate, Lines = t.Items.Count })
            .ToListAsync(cancellationToken);
        return Result.Success<IReadOnlyList<TransferSummary>>(
            [.. rows.Select(t => new TransferSummary(t.Id, t.Number, names.GetValueOrDefault(t.SourceWarehouseId, string.Empty), names.GetValueOrDefault(t.DestinationWarehouseId, string.Empty), t.Status, t.TransferDate, t.Lines))]);
    }
}

[RequiresPermission(Permissions.Inventory.View)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class GetTransferHandler(IAppDbContext db, IPermissionService permissions) : IHandler<GetTransferQuery, Result<TransferView>>
{
    public async Task<Result<TransferView>> HandleAsync(GetTransferQuery request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var transfer = await db.Set<StockTransfer>().AsNoTracking().Include(t => t.Items).SingleOrDefaultAsync(t => t.Id == request.Id, cancellationToken);
        if (transfer is null)
        {
            return Error.NotFound("TRF-1", "Errors.Transfers.NotFound");
        }

        var names = await db.Set<Warehouse>().AsNoTracking().ToDictionaryAsync(w => w.Id, w => w.Name, cancellationToken);
        var productIds = transfer.Items.Select(i => i.ProductId).ToList();
        var products = await db.Set<Product>().AsNoTracking().Where(p => productIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);
        var units = await db.Set<Unit>().AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Code, cancellationToken);
        var seeCost = await InventorySupport.CanSeeCostAsync(permissions, cancellationToken);

        return new TransferView(
            transfer.Id, transfer.Number, transfer.SourceWarehouseId, names.GetValueOrDefault(transfer.SourceWarehouseId, string.Empty),
            transfer.DestinationWarehouseId, names.GetValueOrDefault(transfer.DestinationWarehouseId, string.Empty), transfer.Status, transfer.TransferDate,
            transfer.Notes, transfer.ReversalOfTransferId, transfer.CreatedBy, transfer.ApprovedBy, transfer.PostedAtUtc,
            [.. transfer.Items.OrderBy(i => i.LineNo).Select(i => new TransferLineView(
                i.LineNo, i.ProductId, products.GetValueOrDefault(i.ProductId, string.Empty), i.UnitId, units.GetValueOrDefault(i.UnitId, string.Empty),
                i.Quantity.Value, i.BaseQuantity.Value, i.SourceLocationId, i.DestinationLocationId, seeCost ? i.UnitCost?.Value : null))]);
    }
}

[RequiresPermission(Permissions.Inventory.Transfer)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class CreateTransferHandler(
    IAppDbContext db, IBranchAccess branches, IDocumentNumbers numbers, ITenantContext tenant, IClock clock, IAuditWriter audit)
    : IHandler<CreateTransferCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreateTransferCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var warehouses = await TransferRules.OpenWarehousesAsync(db, branches, request.SourceWarehouseId, request.DestinationWarehouseId, cancellationToken);
        if (warehouses.IsFailure)
        {
            return warehouses.Error;
        }

        var lines = await TransferRules.ToLinesAsync(db, request.Lines, cancellationToken);
        if (lines.IsFailure)
        {
            return lines.Error;
        }

        var date = request.Date ?? await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken);
        var number = await numbers.NextAsync(DocumentType.Transfer, warehouses.Value.Source.BranchId, cancellationToken: cancellationToken);
        var created = StockTransfer.Create(
            number, warehouses.Value.Source.BranchId, request.SourceWarehouseId, request.DestinationWarehouseId, date, request.Notes, lines.Value);
        if (created.IsFailure)
        {
            return created.Error;
        }

        db.Set<StockTransfer>().Add(created.Value);
        audit.Record("StockTransfer.Created", nameof(StockTransfer), created.Value.Id.ToString(),
            newValues: new { number, request.SourceWarehouseId, request.DestinationWarehouseId });
        await db.SaveChangesAsync(cancellationToken);
        return created.Value.Id;
    }
}

[RequiresPermission(Permissions.Inventory.Transfer)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class ReviseTransferHandler(IAppDbContext db, IAuditWriter audit) : IHandler<ReviseTransferCommand, Result>
{
    public async Task<Result> HandleAsync(ReviseTransferCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var transfer = await db.Set<StockTransfer>().Include(t => t.Items).SingleOrDefaultAsync(t => t.Id == request.Id, cancellationToken);
        if (transfer is null)
        {
            return Error.NotFound("TRF-1", "Errors.Transfers.NotFound");
        }

        var lines = await TransferRules.ToLinesAsync(db, request.Lines, cancellationToken);
        if (lines.IsFailure)
        {
            return lines.Error;
        }

        var revised = transfer.Revise(request.Date, request.Notes, lines.Value);
        if (revised.IsFailure)
        {
            return revised;
        }

        audit.Record("StockTransfer.Revised", nameof(StockTransfer), transfer.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Inventory.Approve)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class ApproveTransferHandler(IAppDbContext db, ICurrentUser user, IClock clock, IBranchAccess branches, IAuditWriter audit)
    : IHandler<ApproveTransferCommand, Result>
{
    public async Task<Result> HandleAsync(ApproveTransferCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var transfer = await db.Set<StockTransfer>().Include(t => t.Items).SingleOrDefaultAsync(t => t.Id == request.Id, cancellationToken);
        if (transfer is null)
        {
            return Error.NotFound("TRF-1", "Errors.Transfers.NotFound");
        }

        if (!await branches.CanAccessAsync(transfer.BranchId, cancellationToken))
        {
            return Error.Forbidden("BRN-3", "Errors.Branches.NoAccess");
        }

        var approved = transfer.Approve(user.UserId, transfer.CreatedBy, await InventorySupport.AllowSelfApprovalAsync(db, cancellationToken), clock.UtcNow.UtcDateTime);
        if (approved.IsFailure)
        {
            return approved;
        }

        audit.Record("StockTransfer.Approved", nameof(StockTransfer), transfer.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Inventory.Transfer)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class PostTransferHandler(
    IAppDbContext db, ICurrentUser user, IClock clock, IBranchAccess branches, IStockPostingService stock, IAuditWriter audit)
    : IHandler<PostTransferCommand, Result>
{
    public async Task<Result> HandleAsync(PostTransferCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var transfer = await db.Set<StockTransfer>().Include(t => t.Items).SingleOrDefaultAsync(t => t.Id == request.Id, cancellationToken);
        if (transfer is null)
        {
            return Error.NotFound("TRF-1", "Errors.Transfers.NotFound");
        }

        if (transfer.Status != TransferStatus.Approved)
        {
            return Error.BusinessRule("TRF-4", "Errors.Transfers.NotApproved");
        }

        var warehouses = await TransferRules.OpenWarehousesAsync(db, branches, transfer.SourceWarehouseId, transfer.DestinationWarehouseId, cancellationToken);
        if (warehouses.IsFailure)
        {
            return warehouses.Error;
        }

        var items = transfer.Items.OrderBy(i => i.LineNo).ToList();

        // TRF-2: out first, at the source's average cost; that exact cost is what the destination receives (STK-15).
        var outs = await stock.PostAsync(
            [.. items.Select(i => new StockPostingLine(
                transfer.SourceWarehouseId, i.ProductId, i.SourceLocationId, StockMovementType.TransferOut, i.BaseQuantity, null,
                StockReferenceType.StockTransfer, transfer.Id, i.Id, transfer.TransferDate))],
            cancellationToken);
        if (outs.IsFailure)
        {
            return outs.Error;
        }

        var ins = await stock.PostAsync(
            [.. items.Select((i, n) => new StockPostingLine(
                transfer.DestinationWarehouseId, i.ProductId, i.DestinationLocationId, StockMovementType.TransferIn, i.BaseQuantity, outs.Value[n].UnitCost,
                StockReferenceType.StockTransfer, transfer.Id, i.Id, transfer.TransferDate))],
            cancellationToken);
        if (ins.IsFailure)
        {
            return ins.Error;
        }

        var costs = items.Select((i, n) => (i.Id, outs.Value[n].UnitCost)).ToDictionary(x => x.Id, x => x.UnitCost);
        var posted = transfer.MarkPosted(user.UserId, clock.UtcNow.UtcDateTime, costs);
        if (posted.IsFailure)
        {
            return posted;
        }

        audit.Record("StockTransfer.Posted", nameof(StockTransfer), transfer.Id.ToString(), newValues: new { transfer.Number, Lines = items.Count });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Inventory.Transfer)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class CancelTransferHandler(IAppDbContext db, IAuditWriter audit) : IHandler<CancelTransferCommand, Result>
{
    public async Task<Result> HandleAsync(CancelTransferCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var transfer = await db.Set<StockTransfer>().SingleOrDefaultAsync(t => t.Id == request.Id, cancellationToken);
        if (transfer is null)
        {
            return Error.NotFound("TRF-1", "Errors.Transfers.NotFound");
        }

        var cancelled = transfer.Cancel();
        if (cancelled.IsFailure)
        {
            return cancelled;
        }

        audit.Record("StockTransfer.Cancelled", nameof(StockTransfer), transfer.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Inventory.Transfer)]
[RequiresModule(ModuleCodes.Inventory)]
public sealed class ReverseTransferHandler(
    IAppDbContext db, IBranchAccess branches, IDocumentNumbers numbers, ITenantContext tenant, IClock clock, IAuditWriter audit)
    : IHandler<ReverseTransferCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(ReverseTransferCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var original = await db.Set<StockTransfer>().AsNoTracking().Include(t => t.Items).SingleOrDefaultAsync(t => t.Id == request.Id, cancellationToken);
        if (original is null)
        {
            return Error.NotFound("TRF-1", "Errors.Transfers.NotFound");
        }

        if (original.Status != TransferStatus.Posted)
        {
            return Error.BusinessRule("TRF-4", "Errors.Transfers.OnlyPostedCanBeReversed");
        }

        if (await db.Set<StockTransfer>().AnyAsync(t => t.ReversalOfTransferId == original.Id && t.Status != TransferStatus.Cancelled, cancellationToken))
        {
            return Error.Conflict("TRF-4", "Errors.Transfers.AlreadyReversed");
        }

        // The goods are now in the old destination, so that is where the reverse transfer starts (and where the member must work).
        var warehouses = await TransferRules.OpenWarehousesAsync(db, branches, original.DestinationWarehouseId, original.SourceWarehouseId, cancellationToken);
        if (warehouses.IsFailure)
        {
            return warehouses.Error;
        }

        var lines = original.Items.OrderBy(i => i.LineNo)
            .Select(i => new TransferLineInput(i.ProductId, i.UnitId, i.ConversionFactor, i.Quantity.Value, i.DestinationLocationId, i.SourceLocationId))
            .ToList();
        var number = await numbers.NextAsync(DocumentType.Transfer, warehouses.Value.Source.BranchId, cancellationToken: cancellationToken);
        var created = StockTransfer.Create(
            number, warehouses.Value.Source.BranchId, original.DestinationWarehouseId, original.SourceWarehouseId,
            await InventorySupport.TodayAsync(db, tenant, clock, cancellationToken), $"Reverses {original.Number}", lines, original.Id);
        if (created.IsFailure)
        {
            return created.Error;
        }

        db.Set<StockTransfer>().Add(created.Value);
        audit.Record("StockTransfer.ReverseCreated", nameof(StockTransfer), created.Value.Id.ToString(), newValues: new { Reverses = original.Number, number });
        await db.SaveChangesAsync(cancellationToken);
        return created.Value.Id;
    }
}
