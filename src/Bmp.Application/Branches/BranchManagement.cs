using Bmp.Application.Abstractions;
using Bmp.Application.Abstractions.Messaging;
using Bmp.Application.Activities;
using Bmp.Application.Authorization;
using Bmp.Application.Limits;
using Bmp.Domain.Common;
using Bmp.Domain.Core;
using Bmp.Domain.Platform;
using Microsoft.EntityFrameworkCore;

namespace Bmp.Application.Branches;

public sealed record ListBranchesQuery : IQuery<Result<IReadOnlyList<BranchView>>>;

public sealed record BranchView(
    Guid Id, string Code, string Name, string? NameAr, bool IsMain, RecordStatus Status,
    string? Phone, string? AddressLine, string? City, int ActiveWarehouses);

public sealed record CreateBranchCommand(string Code, string Name, string? NameAr, string? Phone, string? AddressLine, string? City) : ICommand<Result<Guid>>;

public sealed record UpdateBranchCommand(Guid Id, string Name, string? NameAr, string? Phone, string? AddressLine, string? City) : ICommand<Result>;

public sealed record DeactivateBranchCommand(Guid Id) : ICommand<Result>;

public sealed record ActivateBranchCommand(Guid Id) : ICommand<Result>;

/// <summary>BRN-1: moves the single main flag to this branch.</summary>
public sealed record SetMainBranchCommand(Guid Id) : ICommand<Result>;

/// <summary>MAX_BRANCHES counts active branches (PLN-8).</summary>
internal sealed class BranchLimitCounter(IAppDbContext db) : ILimitCounter
{
    public string LimitKey => LimitKeys.MaxBranches;

    public Task<long> CountAsync(CancellationToken cancellationToken) =>
        db.Set<Branch>().LongCountAsync(b => b.Status == RecordStatus.Active, cancellationToken);
}

/// <summary>ACT-2: every Activity starts with its main branch and a default warehouse in it.</summary>
internal sealed class DefaultBranchSeeder(IAppDbContext db) : IActivitySeeder
{
    public const string MainBranchCode = "MAIN";
    public const string MainWarehouseCode = "MAIN-WH";

    public Task SeedAsync(Activity activity, CancellationToken cancellationToken)
    {
        var branch = Branch.Create(MainBranchCode, "Main Branch", "الفرع الرئيسي", null, null, null, isMain: true);
        db.Set<Branch>().Add(branch);
        db.Set<Warehouse>().Add(Warehouse.Create(branch.Id, MainWarehouseCode, "Main Warehouse", "المخزن الرئيسي"));
        return Task.CompletedTask;
    }
}

internal static class BranchRules
{
    public static Error? ValidateCode(string? code) =>
        !string.IsNullOrWhiteSpace(code) && System.Text.RegularExpressions.Regex.IsMatch(code.Trim(), "^[A-Za-z0-9][A-Za-z0-9_-]{0,29}$")
            ? null
            : Error.Validation("BRN-2", "Errors.Validation", new Dictionary<string, string[]> { ["Code"] = ["Errors.Codes.Invalid"] });

    public static Error? ValidateName(string? name) =>
        string.IsNullOrWhiteSpace(name)
            ? Error.Validation("MST-1", "Errors.Validation", new Dictionary<string, string[]> { ["Name"] = ["Errors.Required"] })
            : null;
}

[RequiresPermission(Permissions.Branches.View)]
[RequiresModule(ModuleCodes.Branches)]
public sealed class ListBranchesHandler(IAppDbContext db) : IHandler<ListBranchesQuery, Result<IReadOnlyList<BranchView>>>
{
    public async Task<Result<IReadOnlyList<BranchView>>> HandleAsync(ListBranchesQuery request, CancellationToken cancellationToken = default)
    {
        var branches = await db.Set<Branch>().AsNoTracking().OrderByDescending(b => b.IsMain).ThenBy(b => b.Name).ToListAsync(cancellationToken);
        var counts = await db.Set<Warehouse>().AsNoTracking().Where(w => w.Status == RecordStatus.Active)
            .GroupBy(w => w.BranchId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);

        IReadOnlyList<BranchView> views =
        [
            .. branches.Select(b => new BranchView(
                b.Id, b.Code, b.Name, b.NameAr, b.IsMain, b.Status, b.Phone, b.AddressLine, b.City, counts.GetValueOrDefault(b.Id))),
        ];
        return Result.Success(views);
    }
}

[RequiresPermission(Permissions.Branches.Manage)]
[RequiresModule(ModuleCodes.Branches)]
public sealed class CreateBranchHandler(IAppDbContext db, ILimitGuard limits, IAuditWriter audit) : IHandler<CreateBranchCommand, Result<Guid>>
{
    public async Task<Result<Guid>> HandleAsync(CreateBranchCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var invalid = BranchRules.ValidateCode(request.Code) ?? BranchRules.ValidateName(request.Name);
        if (invalid is not null)
        {
            return invalid;
        }

        var code = Branch.NormalizeCode(request.Code);
        if (await db.Set<Branch>().AnyAsync(b => b.Code == code, cancellationToken))
        {
            return Error.Conflict("BRN-2", "Errors.Branches.CodeTaken");
        }

        var room = await limits.EnsureCanAddAsync(LimitKeys.MaxBranches, 1, cancellationToken);
        if (room.IsFailure)
        {
            return room.Error;
        }

        var branch = Branch.Create(code, request.Name, request.NameAr, request.Phone, request.AddressLine, request.City);
        db.Set<Branch>().Add(branch);
        audit.Record("Branch.Created", nameof(Branch), branch.Id.ToString(), newValues: new { branch.Code, branch.Name });
        await db.SaveChangesAsync(cancellationToken);
        return branch.Id;
    }
}

[RequiresPermission(Permissions.Branches.Manage)]
[RequiresModule(ModuleCodes.Branches)]
public sealed class UpdateBranchHandler(IAppDbContext db, IAuditWriter audit) : IHandler<UpdateBranchCommand, Result>
{
    public async Task<Result> HandleAsync(UpdateBranchCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (BranchRules.ValidateName(request.Name) is { } invalid)
        {
            return invalid;
        }

        var branch = await db.Set<Branch>().SingleOrDefaultAsync(b => b.Id == request.Id, cancellationToken);
        if (branch is null)
        {
            return Error.NotFound("BRN-2", "Errors.Branches.NotFound");
        }

        branch.Update(request.Name, request.NameAr, request.Phone, request.AddressLine, request.City);
        audit.Record("Branch.Updated", nameof(Branch), branch.Id.ToString(), newValues: new { branch.Name });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Branches.Manage)]
[RequiresModule(ModuleCodes.Branches)]
public sealed class DeactivateBranchHandler(IAppDbContext db, IAuditWriter audit) : IHandler<DeactivateBranchCommand, Result>
{
    public async Task<Result> HandleAsync(DeactivateBranchCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var branch = await db.Set<Branch>().SingleOrDefaultAsync(b => b.Id == request.Id, cancellationToken);
        if (branch is null)
        {
            return Error.NotFound("BRN-2", "Errors.Branches.NotFound");
        }

        if (!branch.IsActive)
        {
            return Result.Success();
        }

        // BRN-8: a branch is switched off only once nothing in it is still in use. Open documents join this check as
        // their modules arrive (each registers its own rule); active warehouses are the first.
        if (await db.Set<Warehouse>().AnyAsync(w => w.BranchId == branch.Id && w.Status == RecordStatus.Active, cancellationToken))
        {
            return Error.BusinessRule("BRN-8", "Errors.Branches.HasActiveWarehouses");
        }

        var result = branch.Deactivate();
        if (result.IsFailure)
        {
            return result;
        }

        audit.Record("Branch.Deactivated", nameof(Branch), branch.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return result;
    }
}

[RequiresPermission(Permissions.Branches.Manage)]
[RequiresModule(ModuleCodes.Branches)]
public sealed class ActivateBranchHandler(IAppDbContext db, ILimitGuard limits, IAuditWriter audit) : IHandler<ActivateBranchCommand, Result>
{
    public async Task<Result> HandleAsync(ActivateBranchCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var branch = await db.Set<Branch>().SingleOrDefaultAsync(b => b.Id == request.Id, cancellationToken);
        if (branch is null)
        {
            return Error.NotFound("BRN-2", "Errors.Branches.NotFound");
        }

        if (branch.IsActive)
        {
            return Result.Success();
        }

        var room = await limits.EnsureCanAddAsync(LimitKeys.MaxBranches, 1, cancellationToken);
        if (room.IsFailure)
        {
            return room;
        }

        branch.Activate();
        audit.Record("Branch.Activated", nameof(Branch), branch.Id.ToString());
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}

[RequiresPermission(Permissions.Branches.Manage)]
[RequiresModule(ModuleCodes.Branches)]
public sealed class SetMainBranchHandler(IAppDbContext db, IAuditWriter audit) : IHandler<SetMainBranchCommand, Result>
{
    public async Task<Result> HandleAsync(SetMainBranchCommand request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var target = await db.Set<Branch>().SingleOrDefaultAsync(b => b.Id == request.Id, cancellationToken);
        if (target is null)
        {
            return Error.NotFound("BRN-2", "Errors.Branches.NotFound");
        }

        if (!target.IsActive)
        {
            return Error.BusinessRule("BRN-1", "Errors.Branches.MainMustBeActive");
        }

        if (target.IsMain)
        {
            return Result.Success();
        }

        // The unique index allows one main branch at a time, so the old flag is cleared (and saved) before the new one is set.
        var current = await db.Set<Branch>().SingleOrDefaultAsync(b => b.IsMain, cancellationToken);
        current?.SetMain(false);
        await db.SaveChangesAsync(cancellationToken);

        target.SetMain(true);
        audit.Record("Branch.MainChanged", nameof(Branch), target.Id.ToString(), new { Previous = current?.Code }, new { target.Code });
        await db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }
}
