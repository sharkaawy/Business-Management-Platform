using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Authorization;
using Bmp.Application.Limits;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Branches;

public sealed record ListWarehousesQuery : IQuery<Result<IReadOnlyList<WarehouseView>>>;

public sealed record WarehouseView(
    Guid Id, Guid BranchId, string BranchName, string Code, string Name, string? NameAr, RecordStatus Status,
    bool? AllowNegativeStock, bool IsFrozen, IReadOnlyList<LocationView> Locations);

public sealed record LocationView(Guid Id, string Code, string Name, RecordStatus Status);

public sealed record CreateWarehouseCommand(Guid BranchId, string Code, string Name, string? NameAr, bool? AllowNegativeStock) : ICommand<Result<Guid>>;

public sealed record UpdateWarehouseCommand(Guid Id, string Name, string? NameAr, bool? AllowNegativeStock) : ICommand<Result>;

public sealed record DeactivateWarehouseCommand(Guid Id) : ICommand<Result>;

public sealed record ActivateWarehouseCommand(Guid Id) : ICommand<Result>;

public sealed record AddLocationCommand(Guid WarehouseId, string Code, string Name) : ICommand<Result<Guid>>;

public sealed record SetLocationStatusCommand(Guid WarehouseId, Guid LocationId, bool Active) : ICommand<Result>;

/// <summary>MAX_WAREHOUSES counts active warehouses (PLN-8).</summary>
internal sealed class WarehouseLimitCounter(IAppDbContext db) : ILimitCounter
{
    public string LimitKey => LimitKeys.MaxWarehouses;

    public Task<long> CountAsync(CancellationToken cancellationToken) =>
        db.Set<Warehouse>().LongCountAsync(w => w.Status == RecordStatus.Active, cancellationToken);
}

[RequiresPermission(Permissions.Warehouses.View)]
[RequiresModule(ModuleCodes.Branches)]
public sealed class ListWarehousesHandler(IAppDbContext db) : IHandler<ListWarehousesQuery, Result<IReadOnlyList<WarehouseView>>>
{
    public async Task<Result<IReadOnlyList<WarehouseView>>> HandleAsync(ListWarehousesQuery request, CancellationToken cancellationToken = default)
    {
        var branches = await db.Set<Branch>().AsNoTracking().ToDictionaryAsync(b => b.Id, b => b.Name, cancellationToken);
        var warehouses = await db.Set<Warehouse>().AsNoTracking().Include(w => w.Locations).OrderBy(w => w.Code).ToListAsync(cancellationToken);

        IReadOnlyList<WarehouseView> views =
        [
            .. warehouses.Select(w => new WarehouseView(
                w.Id, w.BranchId, branches.GetValueOrDefault(w.BranchId, string.Empty), w.Code, w.Name, w.NameAr, w.Status,
                w.AllowNegativeStock, w.IsFrozen,
                [.. w.Locations.OrderBy(l => l.Code).Select(l => new LocationView(l.Id, l.Code, l.Name, l.Status))])),
        ];
        return Result.Success(views);
    }
}

[RequiresPermission(Permissions.Warehouses.Manage)]
[RequiresModule(ModuleCodes.Branches)]
public sealed class CreateWarehouseHandler(IAppDbContext db, ILimitGuard limits, IAuditWriter audit) : IHandler<CreateWarehouseCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreateWarehouseCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invalid = BranchRules.ValidateCode(request.Code) ?? BranchRules.ValidateName(request.Name);
        if (invalid is not null)
        {
            return invalid;
        }

        var branch = await db.Set<Branch>().SingleOrDefaultAsync(b => b.Id == request.BranchId, cancellationToken);
        if (branch is null)
        {
            return Error.NotFound("BRN-6", "Errors.Branches.NotFound");
        }

        if (!branch.IsActive)
        {
            return Error.BusinessRule("BRN-8", "Errors.Branches.Inactive");
        }

        var code = Branch.NormalizeCode(request.Code);
        if (await db.Set<Warehouse>().AnyAsync(w => w.Code == code, cancellationToken))
        {
            return Error.Conflict("WRH-1", "Errors.Warehouses.CodeTaken");
        }

        var room = await limits.EnsureCanAddAsync(LimitKeys.MaxWarehouses, 1, cancellationToken);
        if (room.IsFailure)
        {
            return room.Error;
        }

        var warehouse = Warehouse.Create(branch.Id, code, request.Name, request.NameAr, request.AllowNegativeStock);
        db.Set<Warehouse>().Add(warehouse);
        audit.Record("Warehouse.Created", nameof(Warehouse), warehouse.Id.ToString(), newValues: new { warehouse.Code, Branch = branch.Code });
        await db.SaveChangesAsync(cancellationToken);
        return warehouse.Id;
    }
}

[RequiresPermission(Permissions.Warehouses.Manage)]
[RequiresModule(ModuleCodes.Branches)]
public sealed class UpdateWarehouseHandler(IAppDbContext db, IAuditWriter audit) : IHandler<UpdateWarehouseCommand, Result>
{
    public async Task<Result> HandleAsync(UpdateWarehouseCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (BranchRules.ValidateName(request.Name) is { } invalid)
        {
            return invalid;
        }

        var warehouse = await db.Set<Warehouse>().SingleOrDefaultAsync(w => w.Id == request.Id, cancellationToken);
        if (warehouse is null)
        {
            return Error.NotFound("WRH-1", "Errors.Warehouses.NotFound");
        }

        warehouse.Update(request.Name, request.NameAr, request.AllowNegativeStock);
        audit.Record("Warehouse.Updated", nameof(Warehouse), warehouse.Id.ToString(), newValues: new { warehouse.Name, warehouse.AllowNegativeStock });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Warehouses.Manage)]
[RequiresModule(ModuleCodes.Branches)]
public sealed class DeactivateWarehouseHandler(IAppDbContext db, IAuditWriter audit) : IHandler<DeactivateWarehouseCommand, Result>
{
    public async Task<Result> HandleAsync(DeactivateWarehouseCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var warehouse = await db.Set<Warehouse>().SingleOrDefaultAsync(w => w.Id == request.Id, cancellationToken);
        if (warehouse is null)
        {
            return Error.NotFound("WRH-1", "Errors.Warehouses.NotFound");
        }

        // The last active warehouse of an Activity stays: documents need somewhere to post stock.
        if (warehouse.IsActive && !await db.Set<Warehouse>().AnyAsync(w => w.Id != warehouse.Id && w.Status == RecordStatus.Active, cancellationToken))
        {
            return Error.BusinessRule("WRH-3", "Errors.Warehouses.LastActive");
        }

        warehouse.Deactivate();
        audit.Record("Warehouse.Deactivated", nameof(Warehouse), warehouse.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Warehouses.Manage)]
[RequiresModule(ModuleCodes.Branches)]
public sealed class ActivateWarehouseHandler(IAppDbContext db, ILimitGuard limits, IAuditWriter audit) : IHandler<ActivateWarehouseCommand, Result>
{
    public async Task<Result> HandleAsync(ActivateWarehouseCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var warehouse = await db.Set<Warehouse>().SingleOrDefaultAsync(w => w.Id == request.Id, cancellationToken);
        if (warehouse is null)
        {
            return Error.NotFound("WRH-1", "Errors.Warehouses.NotFound");
        }

        if (warehouse.IsActive)
        {
            return Result.Success();
        }

        if (!await db.Set<Branch>().AnyAsync(b => b.Id == warehouse.BranchId && b.Status == RecordStatus.Active, cancellationToken))
        {
            return Error.BusinessRule("BRN-8", "Errors.Branches.Inactive");
        }

        var room = await limits.EnsureCanAddAsync(LimitKeys.MaxWarehouses, 1, cancellationToken);
        if (room.IsFailure)
        {
            return room;
        }

        warehouse.Activate();
        audit.Record("Warehouse.Activated", nameof(Warehouse), warehouse.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Warehouses.Manage)]
[RequiresModule(ModuleCodes.Branches)]
public sealed class AddLocationHandler(IAppDbContext db, IAuditWriter audit) : IHandler<AddLocationCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(AddLocationCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invalid = BranchRules.ValidateCode(request.Code) ?? BranchRules.ValidateName(request.Name);
        if (invalid is not null)
        {
            return invalid;
        }

        var warehouse = await db.Set<Warehouse>().Include(w => w.Locations).SingleOrDefaultAsync(w => w.Id == request.WarehouseId, cancellationToken);
        if (warehouse is null)
        {
            return Error.NotFound("WRH-1", "Errors.Warehouses.NotFound");
        }

        var added = warehouse.AddLocation(request.Code, request.Name);
        if (added.IsFailure)
        {
            return added.Error;
        }

        await db.SaveChangesAsync(cancellationToken);
        var location = warehouse.Locations.Single(l => l.Code == Branch.NormalizeCode(request.Code));
        audit.Record("Location.Created", nameof(WarehouseLocation), location.Id.ToString(), newValues: new { Warehouse = warehouse.Code, Location = location.Code });
        await db.SaveChangesAsync(cancellationToken);
        return location.Id;
    }
}

[RequiresPermission(Permissions.Warehouses.Manage)]
[RequiresModule(ModuleCodes.Branches)]
public sealed class SetLocationStatusHandler(IAppDbContext db, IAuditWriter audit) : IHandler<SetLocationStatusCommand, Result>
{
    public async Task<Result> HandleAsync(SetLocationStatusCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var location = await db.Set<WarehouseLocation>().SingleOrDefaultAsync(
            l => l.Id == request.LocationId && l.WarehouseId == request.WarehouseId, cancellationToken);
        if (location is null)
        {
            return Error.NotFound("WRH-2", "Errors.Warehouses.LocationNotFound");
        }

        if (request.Active)
        {
            location.Activate();
        }
        else
        {
            location.Deactivate();
        }

        audit.Record(request.Active ? "WarehouseLocation.Activated" : "WarehouseLocation.Deactivated", nameof(WarehouseLocation), location.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
